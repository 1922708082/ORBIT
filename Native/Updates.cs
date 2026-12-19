using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Orbit;

internal record Release(string Product,string Platform,string Version,long Size,string Sha256,string[] Urls,string Notes);
internal record DownloadStatus(string Source,int Connections,long Received,long Total);
internal sealed class Updates(HttpClient client)
{
    static readonly string[] feeds=[
        "https://gitee.com/muya0/ORBIT/raw/main/stable.json",
        "https://api.gitcode.com/api/v5/repos/m0_60328862/ORBIT/contents/stable.json?ref=main",
        "https://raw.githubusercontent.com/1922708082/ORBIT/main/stable.json"
    ];
    static readonly JsonSerializerOptions json=new(JsonSerializerDefaults.Web);
    public static string Version=>typeof(Updates).Assembly.GetName().Version!.ToString(3);
    public static HttpClient Client(){
        var http=new HttpClient(new HttpClientHandler{UseCookies=false,MaxAutomaticRedirections=6}){
            Timeout=TimeSpan.FromMinutes(3),MaxResponseContentBufferSize=32768
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ORBIT/"+Version);
        return http;
    }
    internal static Release Verify(byte[] envelope,string? testKey=null){
        if(envelope.Length>32768)throw new InvalidDataException("清单过大");
        using var doc=JsonDocument.Parse(envelope);
        var data=doc.RootElement.GetProperty("payload").GetBytesFromBase64();
        var signature=doc.RootElement.GetProperty("signature").GetBytesFromBase64();
        using var verifier=ECDsa.Create();
        using var stream=typeof(Updates).Assembly.GetManifestResourceStream("Orbit.Update.pub")!;
        using var reader=new StreamReader(stream);
        verifier.ImportSubjectPublicKeyInfo(Convert.FromBase64String(testKey??reader.ReadToEnd().Trim()),out _);
        if(!verifier.VerifyData(data,signature,HashAlgorithmName.SHA256))throw new InvalidDataException("更新签名无效");
        var release=JsonSerializer.Deserialize<Release>(data,json)!;
        if(release is not {Product:"ORBIT",Platform:"win-x64",Size:>0 and <=536870912,Urls.Length:>0 and <=3,Sha256.Length:64}
            ||!release.Sha256.All(Uri.IsHexDigit)||!System.Version.TryParse(release.Version,out var v)||v.Build<0||v.Revision>=0
            ||release.Urls.Any(u=>!Uri.TryCreate(u,UriKind.Absolute,out var addr)||addr.Scheme!="https"||addr.UserInfo!=""))
            throw new InvalidDataException("更新清单格式不正确");
        return release;
    }
    // GitCode 原始预览可能会拒绝 JSON。公开内容接口返回的文件也要通过同一签名校验。
    internal static Release FromFeed(string host,byte[] bytes,string? testKey=null){
        if(host=="api.gitcode.com"){
            using var document=JsonDocument.Parse(bytes);
            var entry=document.RootElement;
            if(entry.GetProperty("encoding").GetString()!="base64"||
               entry.GetProperty("name").GetString()!="stable.json")
                throw new InvalidDataException("GitCode 未返回更新清单");
            bytes=Convert.FromBase64String(entry.GetProperty("content").GetString()??"");
        }
        return Verify(bytes,testKey);
    }
    public async Task<Release> Check(CancellationToken cancel,Action<string>? onVerified=null){
        async Task<Release?> One(string uri){
            using var timer=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timer.CancelAfter(TimeSpan.FromSeconds(9));
            try{
                using var req=new HttpRequestMessage(HttpMethod.Get,uri);
                req.Headers.CacheControl=new(){NoCache=true};
                using var resp=await client.SendAsync(req,timer.Token).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                var host=new Uri(uri).Host;
                var release=FromFeed(host,await resp.Content.ReadAsByteArrayAsync(timer.Token).ConfigureAwait(false));
                onVerified?.Invoke(host);
                return release;
            }catch(Exception)when(!cancel.IsCancellationRequested){return null;}
        }
        var results=await Task.WhenAll(feeds.Select(One)).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        return results.OfType<Release>().MaxBy(r=>System.Version.Parse(r.Version))
            ??throw new InvalidOperationException("三个更新源都未返回有效签名，请稍后重试。");
    }
    internal static async Task VerifyFile(string path,Release release,CancellationToken ct){
        await using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true);
        if(input.Length!=release.Size||!CryptographicOperations.FixedTimeEquals(
            await SHA256.HashDataAsync(input,ct).ConfigureAwait(false),Convert.FromHexString(release.Sha256)))
            throw new InvalidDataException("更新包完整性校验失败");
    }
    public async Task<string> Download(Release release,string directory,Action<DownloadStatus> notify,CancellationToken ct){
        Directory.CreateDirectory(directory);
        string final=Path.Combine(directory,"ORBIT-"+release.Version+"-win-x64.exe");
        string part=final+"."+Guid.NewGuid().ToString("N")+".part";
        try{
            foreach(var uri in release.Urls){
                var parallel=release.Size>=1024*1024;
                foreach(int count in parallel?new[]{4,1}:new[]{1}){
                    ct.ThrowIfCancellationRequested();
                    try{
                        await Transfer(uri,part,release.Size,count,notify,ct).ConfigureAwait(false);
                        await VerifyFile(part,release,ct).ConfigureAwait(false);
                        File.Move(part,final,true);
                        return final;
                    }catch(Exception e)when(e is HttpRequestException or IOException or OperationCanceledException or InvalidDataException){
                        ct.ThrowIfCancellationRequested();
                        if(e is HttpRequestException {StatusCode:HttpStatusCode.NotFound or HttpStatusCode.Forbidden})break;
                    }
                }
            }
            throw new IOException("下载未完成或完整性校验未通过。已保留现有版本，请稍后重试。");
        }finally{if(File.Exists(part))File.Delete(part);}
    }
    async Task Transfer(string uri,string path,long size,int count,Action<DownloadStatus> notify,CancellationToken ct){
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(ct);
        var name=new Uri(uri).Host;
        long total=0,last=Environment.TickCount64;
        notify(new(name,count,0,size));
        using var file=File.OpenHandle(path,FileMode.Create,FileAccess.Write,FileShare.None,FileOptions.Asynchronous);
        RandomAccess.SetLength(file,size);
        async Task Piece(int index){
            long start=size*index/count,end=size*(index+1)/count-1;
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
            var token=limit.Token;
            try{
                using var request=new HttpRequestMessage(HttpMethod.Get,uri);
                request.Headers.AcceptEncoding.Add(new("identity"));
                if(count>1)request.Headers.Range=new RangeHeaderValue(start,end);
                limit.CancelAfter(TimeSpan.FromSeconds(18));
                using var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var headers=response.Content.Headers;
                var range=headers.ContentRange;
                if(response.RequestMessage?.RequestUri?.Scheme!="https"||
                    count>1&&(response.StatusCode!=HttpStatusCode.PartialContent||range?.Unit!="bytes"||range.From!=start||range.To!=end||range.Length!=size)||
                    count==1&&response.StatusCode!=HttpStatusCode.OK||
                    headers.ContentLength is {} length&&length!=end-start+1)
                    throw new InvalidDataException("服务器返回了不匹配的文件范围");
                await using var source=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                var buffer=new byte[65536];
                long pos=start;
                while(pos<=end){
                    limit.CancelAfter(TimeSpan.FromSeconds(20));
                    int n=await source.ReadAsync(buffer.AsMemory(0,(int)Math.Min(buffer.Length,end-pos+1)),token).ConfigureAwait(false);
                    if(n==0)throw new EndOfStreamException();
                    await RandomAccess.WriteAsync(file,buffer.AsMemory(0,n),pos,token).ConfigureAwait(false);
                    pos+=n;
                    long bytes=Interlocked.Add(ref total,n),clock=Environment.TickCount64,previous=Interlocked.Read(ref last);
                    if(clock-previous>=125&&Interlocked.CompareExchange(ref last,clock,previous)==previous)
                        notify(new(name,count,bytes,size));
                }
                if(await source.ReadAsync(buffer.AsMemory(0,1),token).ConfigureAwait(false)>0)throw new InvalidDataException("响应长度超出范围");
            }catch{cancel.Cancel();throw;}
        }
        await Task.WhenAll(Enumerable.Range(0,count).Select(Piece)).ConfigureAwait(false);
        notify(new(name,count,total,size));
    }
}

