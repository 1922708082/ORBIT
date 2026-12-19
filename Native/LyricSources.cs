using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Orbit;

internal static class LyricSources
{
    internal const string QQ="QQ 音乐",Cloud="网易云音乐",Kugou="酷狗音乐",Library="LRCLIB";
    static readonly HttpClient client=new(new HttpClientHandler{
        AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.All
    }){Timeout=TimeSpan.FromSeconds(6),MaxResponseContentBufferSize=4*1024*1024};
    static readonly Regex brackets=new(@"[\(（【\[][^\)）】\]]{1,100}[\)）】\]]",RegexOptions.NonBacktracking);
    static readonly Regex versions=new(@"伴奏|翻唱|纯音乐|现场|加速|降调|升调|翻弹|慢速|铃声|remix|live\b|instrumental|acoustic|cover|demo\b|sped up|slowed|karaoke",RegexOptions.IgnoreCase|RegexOptions.NonBacktracking);
    static readonly Regex separators=new(@"\s*(?:[、/／&,，;；|]|\s+(?:feat\.?|ft\.?|x)\s+)\s*",RegexOptions.IgnoreCase|RegexOptions.NonBacktracking);
    static string Key(string value)=>string.Concat(WebUtility.HtmlDecode(value).Normalize(NormalizationForm.FormKC).Where(char.IsLetterOrDigit)).ToLowerInvariant();
    static string[] Artists(string value)=>separators.Split(value).Where(n=>n.Trim().Length!=0).Select(n=>n.Trim()).ToArray();
    static IEnumerable<string> Names(string artist){
        foreach(var name in Artists(artist)){
            yield return Key(name);
            yield return Key(ShortTitle(name));
            foreach(Match alias in brackets.Matches(name))yield return Key(alias.Value);
        }
    }
    internal static string ShortTitle(string value){
        string result=brackets.Replace(value,m=>versions.IsMatch(m.Value)?m.Value:"").Trim();
        return result.Length==0?value.Trim():result;
    }
    internal static int Score(TrackInfo t,string title,string artist,double seconds){
        var exact=Key(t.Title)==Key(title);
        if(!exact&&Key(ShortTitle(t.Title))!=Key(ShortTitle(title)))return -1;
        var same=Key(t.Artist)==Key(artist);
        if(!same&&!Names(t.Artist).Intersect(Names(artist)).Any(a=>a.Length>0))return -1;
        double delta=t.Duration>0&&seconds>0?Math.Abs(t.Duration-seconds):0;
        if(delta>(exact?5:3)||seconds<=0&&!exact&&(!same||versions.IsMatch(t.Title)))return -1;
        return (exact?40:25)+(same?20:10)-(int)Math.Round(2*delta);
    }
    static string Field(JsonElement row,string field)=>row.TryGetProperty(field,out var v)?v.ToString():"";
    static double Number(JsonElement row,string field)=>double.TryParse(Field(row,field),NumberStyles.Float,CultureInfo.InvariantCulture,out var n)?n:0;
    static string Encode(string s)=>Uri.EscapeDataString(s);
    static async Task<string> Get(string url,string? origin,CancellationToken cancel){
        using var request=new HttpRequestMessage(HttpMethod.Get,url);
        request.Headers.UserAgent.ParseAdd("ORBIT/0.6.0");
        if(origin!=null)request.Headers.Referrer=new Uri(origin);
        using var response=await client.SendAsync(request,cancel).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
    }
    static LyricSheet? Decode(string value){
        if(string.IsNullOrWhiteSpace(value)||value.Length>750000)return null;
        if(!value.Contains('['))try{value=Encoding.UTF8.GetString(Convert.FromBase64String(value));}
        catch(FormatException){return null;}
        return LyricSheet.Parse(WebUtility.HtmlDecode(value));
    }
    static async Task<LyricSheet?> FetchQQ(TrackInfo t,string keyword,CancellationToken cancel){
        const string origin="https://y.qq.com/";
        var url="https://c.y.qq.com/splcloud/fcgi-bin/smartbox_new.fcg?format=json&key="+keyword;
        using var doc=JsonDocument.Parse(await Get(url,origin,cancel));
        var songs=doc.RootElement.GetProperty("data").GetProperty("song").GetProperty("itemlist");
        var items=songs.EnumerateArray().Take(12).Select(x=>new{Mid=Field(x,"mid"),Score=Score(t,Field(x,"name"),Field(x,"singer"),0)})
            .Where(x=>x.Score>=0&&Regex.IsMatch(x.Mid,"^[a-zA-Z0-9]{5,32}$")).OrderByDescending(x=>x.Score);
        foreach(var item in items.Take(2)){
            var link="https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?format=json&nobase64=1&songmid="+item.Mid;
            using var response=JsonDocument.Parse(await Get(link,origin,cancel));
            if(Decode(Field(response.RootElement,"lyric")) is {} words&&words.Fits(t.Duration))return words;
        }
        return null;
    }
    static async Task<LyricSheet?> FetchCloud(TrackInfo t,string keyword,CancellationToken cancel){
        const string origin="https://music.163.com/";
        using var doc=JsonDocument.Parse(await Get(origin+"api/search/get/?s="+keyword+"&type=1&offset=0&limit=12",origin,cancel));
        var songs=doc.RootElement.GetProperty("result").GetProperty("songs");
        var items=songs.EnumerateArray().Take(12).Select(x=>new{
            Id=Field(x,"id"),Score=Score(t,Field(x,"name"),string.Join("/",x.GetProperty("artists").EnumerateArray().Select(a=>Field(a,"name"))),Number(x,"duration")/1000)
        }).Where(x=>x.Score>=0&&long.TryParse(x.Id,out _)).OrderByDescending(x=>x.Score);
        foreach(var item in items.Take(2)){
            using var response=JsonDocument.Parse(await Get(origin+"api/song/lyric?id="+item.Id+"&lv=-1&tv=-1",origin,cancel));
            if(response.RootElement.TryGetProperty("lrc",out var lyric)&&Decode(Field(lyric,"lyric")) is {} words&&words.Fits(t.Duration))return words;
        }
        return null;
    }
    static async Task<LyricSheet?> FetchKugou(TrackInfo t,string keyword,CancellationToken cancel){
        const string origin="https://www.kugou.com/",host="https://lyrics.kugou.com/";
        using var doc=JsonDocument.Parse(await Get(host+"search?ver=1&man=yes&client=pc&keyword="+keyword+"&duration="+t.Duration*1000,origin,cancel));
        var items=doc.RootElement.GetProperty("candidates").EnumerateArray().Take(20).Select(x=>new{
            Id=Field(x,"id"),Access=Field(x,"accesskey"),Score=Score(t,Field(x,"song"),Field(x,"singer"),Number(x,"duration")/1000)
        }).Where(x=>x.Score>=0&&x.Access.Length is >0 and <512&&long.TryParse(x.Id,out _)).OrderByDescending(x=>x.Score);
        foreach(var item in items.Take(2)){
            var link=host+"download?ver=1&client=pc&fmt=lrc&charset=utf8&id="+item.Id+"&accesskey="+Encode(item.Access);
            using var response=JsonDocument.Parse(await Get(link,origin,cancel));
            if(Decode(Field(response.RootElement,"content")) is {} words&&words.Fits(t.Duration))return words;
        }
        return null;
    }
    internal static LyricSheet? Choose(string json,TrackInfo t){
        using var doc=JsonDocument.Parse(json);
        var items=doc.RootElement.EnumerateArray().Take(20).Select(row=>new{
            Raw=Field(row,"syncedLyrics"),Score=Score(t,Field(row,"trackName"),Field(row,"artistName"),Number(row,"duration"))
        }).Where(x=>x.Score>=0).OrderByDescending(x=>x.Score);
        foreach(var item in items)if(Decode(item.Raw) is {} words)return words;
        return null;
    }
    internal static async Task<LyricSheet?> Fetch(string channel,TrackInfo track,CancellationToken cancel){
        var artist=Artists(track.Artist).FirstOrDefault()??track.Artist.Trim();
        var title=ShortTitle(track.Title);
        var keyword=Encode(title+" "+artist);
        return channel switch{
            QQ=>await FetchQQ(track,keyword,cancel),
            Cloud=>await FetchCloud(track,keyword,cancel),
            Kugou=>await FetchKugou(track,keyword,cancel),
            _=>Choose(await Get("https://lrclib.net/api/search?track_name="+Encode(title)+"&artist_name="+Encode(artist),null,cancel),track)
        };
    }
    public static async Task<(LyricSheet? Sheet,string Note)> Match(TrackInfo t,CancellationToken cancel){
        string[] order=t.Player switch{
            Cloud=>[Cloud,Kugou,QQ,Library],Kugou=>[Kugou,QQ,Cloud,Library],
            "Spotify" or "Apple Music"=>[Library,QQ,Cloud,Kugou],_=>[QQ,Kugou,Cloud,Library]
        };
        bool responded=false;
        foreach(var source in order){
            cancel.ThrowIfCancellationRequested();
            using var shortTimeout=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            shortTimeout.CancelAfter(TimeSpan.FromSeconds(7));
            try{
                var sheet=await Fetch(source,t,shortTimeout.Token).ConfigureAwait(false);
                responded=true;
                if(sheet!=null)return (sheet,source+" · 同步歌词");
            }catch(OperationCanceledException)when(cancel.IsCancellationRequested){throw;}
            catch(Exception e)when(e is HttpRequestException or JsonException or OperationCanceledException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException){}
        }
        return (null,responded?"四个来源未找到匹配版本，可导入 LRC":"歌词服务暂不可用，请稍后重试");
    }
}
