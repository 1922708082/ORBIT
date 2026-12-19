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

internal static class UpdateChecks
{
    sealed class Fixture(byte[] data):HttpMessageHandler
    {
        public int concurrent,peak,full,ranges;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
            var part=req.Headers.Range?.Ranges.Single();
            string type=req.RequestUri!.AbsolutePath;
            var now=Interlocked.Increment(ref concurrent);
            peak=Math.Max(now,peak);
            try{
                await Task.Delay(35,ct);
                if(part==null||type=="/whole"){
                    Interlocked.Increment(ref full);
                    var copy=(byte[])data.Clone();
                    if(type=="/corrupt")copy[2]^=1;
                    return new(HttpStatusCode.OK){RequestMessage=req,Content=new ByteArrayContent(copy)};
                }
                Interlocked.Increment(ref ranges);
                int start=(int)part.From!.Value,end=(int)part.To!.Value;
                var bytes=data[start..(end+1)];
                if(type=="/corrupt")bytes[0]^=1;
                var res=new HttpResponseMessage(HttpStatusCode.PartialContent){RequestMessage=req,Content=new ByteArrayContent(bytes)};
                res.Content.Headers.ContentRange=new ContentRangeHeaderValue(type=="/bad"&&start>0?start-1:start,end,data.Length);
                return res;
            }finally{Interlocked.Decrement(ref concurrent);}
        }
    }
    public static async Task Run(string dir,bool online){
        Directory.CreateDirectory(dir);
        if(online){
            using var client=Updates.Client();
            var update=new Updates(client);
            var verified=new System.Collections.Concurrent.ConcurrentBag<string>();
            var info=await update.Check(default,verified.Add);
            if(info.Version!=Updates.Version)throw new Exception("线上清单版本未同步");
            int connections=0;
            var file=await update.Download(info,dir,d=>connections=d.Connections,default);
            await Updates.VerifyFile(file,info,default);
            File.WriteAllText(Path.Combine(dir,"online.json"),JsonSerializer.Serialize(new{info.Version,info.Size,info.Sha256,connections,verified}));
            return;
        }
        byte[] data=new byte[2*1024*1024+53];
        new Random(41).NextBytes(data);
        const string origin="https://example.invalid/";
        var release=new Release("ORBIT","win-x64","1.0.1",data.LongLength,Convert.ToHexString(SHA256.HashData(data)),[origin+"range"],"自检");
        using var signer=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pub=Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var payload=JsonSerializer.SerializeToUtf8Bytes(release);
        byte[] signature=signer.SignData(payload,HashAlgorithmName.SHA256);
        byte[] Envelope()=>JsonSerializer.SerializeToUtf8Bytes(new{payload,signature});
        byte[] ContentApi()=>JsonSerializer.SerializeToUtf8Bytes(new{name="stable.json",encoding="base64",content=Envelope()});
        if(Updates.Verify(Envelope(),pub).Version!=release.Version)throw new Exception("签名校验错误");
        if(Updates.FromFeed("api.gitcode.com",ContentApi(),pub).Version!=release.Version)throw new Exception("未能解析公开内容接口");
        signature[8]^=4;
        try{Updates.FromFeed("api.gitcode.com",ContentApi(),pub);throw new Exception("接受了无效签名的内容接口数据");}catch(InvalidDataException){}
        try{Updates.Verify(Envelope(),pub);throw new Exception("接受了无效签名");}catch(InvalidDataException){}
        var fixture=new Fixture(data);
        using var client2=new HttpClient(fixture);
        var downloader=new Updates(client2);
        async Task<string> Try(params string[] urls)=>await downloader.Download(release with{Urls=urls.Select(i=>origin+i).ToArray()},dir,_=>{},default);
        var file2=await Try("range");
        if(fixture.ranges!=4||fixture.peak!=4||fixture.full>0)throw new Exception("分段未并行");
        await Try("whole");
        await Try("bad");
        await Try("corrupt","range");
        try{await Try("corrupt");throw new Exception("损坏文件未拒绝");}catch(IOException){}
        using var cts=new CancellationTokenSource(10);
        try{await downloader.Download(release,dir,_=>{},cts.Token);throw new Exception("未取消");}catch(OperationCanceledException){}
        if(Directory.EnumerateFiles(dir,"*.part").Any()||fixture.full<2)throw new Exception("分段回退或清理异常");
        await Updates.VerifyFile(file2,release,default);
        var fake=Path.Combine(dir,"old.bin");
        var next=Path.Combine(dir,"new.bin");
        File.WriteAllText(fake,"old");File.WriteAllText(next,"new");
        try{UpdateSwap.Replace(fake,next,()=>false);throw new Exception("未回退");}catch(IOException){}
        if(File.ReadAllText(fake)!="old")throw new Exception("回退结果不正确");
        UpdateSwap.Replace(fake,next,()=>true);
        if(File.ReadAllText(fake)!="new"||File.ReadAllText(fake+".previous")!="old")throw new Exception("更新替换失败");
        File.Delete(file2);
        File.WriteAllText(Path.Combine(dir,"passed.json"),JsonSerializer.Serialize(new{fixture.peak,fixture.ranges,fixture.full,invalidSignature=true,corruption=true,rollback=true,cancel=true}));
    }
}

