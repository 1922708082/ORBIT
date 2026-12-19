using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Orbit;

internal record LyricCue(string Text,string Next,double Start,double End)
{
    public double Progress(double position)=>Math.Clamp((position-Start)/Math.Max(.05,End-Start),0,1);
}

internal sealed class LyricSheet
{
    readonly record struct Line(double At,string Text);
    readonly Line[] lines;
    LyricSheet(Line[] rows)=>lines=rows;
    static readonly Regex stamp=new(@"\[(\d{1,3}):([0-5]\d)(?:[.:](\d{1,3}))?\]",RegexOptions.NonBacktracking);
    static readonly Regex offset=new(@"\[offset:\s*([+-]?\d{1,6})\s*\]",RegexOptions.IgnoreCase|RegexOptions.NonBacktracking);
    static readonly Regex word=new(@"<\d{1,3}:[0-5]\d(?:[.:]\d{1,3})?>",RegexOptions.NonBacktracking);
    public bool Fits(int duration)=>lines.Length>=3&&(duration<=0||lines[^1].At<=duration+6);
    public static LyricSheet? Parse(string data){
        if(data.Length>524288)return null;
        var delta=offset.Match(data);
        double shift=delta.Success?int.Parse(delta.Groups[1].Value,CultureInfo.InvariantCulture)/1000d:0;
        var result=new List<Line>();
        using var reader=new StringReader(data);
        while(reader.ReadLine() is {} raw){
            if(raw.Length>4096||!raw.Contains('['))continue;
            var tags=stamp.Matches(raw);
            if(tags.Count==0)continue;
            string text=word.Replace(stamp.Replace(raw,""),"").Trim();
            if(text.Length>256)text=new StringInfo(text).SubstringByTextElements(0,Math.Min(180,new StringInfo(text).LengthInTextElements))+"…";
            foreach(Match tag in tags){
                var g=tag.Groups;
                int m=int.Parse(g[1].Value,CultureInfo.InvariantCulture),s=int.Parse(g[2].Value,CultureInfo.InvariantCulture);
                int ms=int.Parse(g[3].Value.PadRight(3,'0'),CultureInfo.InvariantCulture);
                result.Add(new(m*60+s+ms/1000d-shift,text));
                if(result.Count>6000)return null;
            }
        }
        if(!result.Any(x=>x.Text.Length>0))return null;
        var lines=result.OrderBy(x=>x.At).GroupBy(x=>x.At).Select(g=>g.FirstOrDefault(x=>x.Text.Length>0,g.First())).ToArray();
        return new(lines);
    }
    public LyricCue Cue(double position,double duration,int offsetMs){
        double shift=offsetMs/1000d;
        int lo=0,hi=lines.Length;
        while(lo<hi){
            int mid=(lo+hi)/2;
            if(lines[mid].At<=position+shift)lo=mid+1;else hi=mid;
        }
        double start=lo>0?lines[lo-1].At-shift:0;
        double end=lo<lines.Length?lines[lo].At-shift:duration>start?duration:start+6;
        var text=lo>0?lines[lo-1].Text:"";
        var next=lo<lines.Length?lines[lo].Text:"";
        return new(text,next,start,end);
    }
    public static LyricSheet Read(string file){
        if(!Path.GetExtension(file).Equals(".lrc",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("请选择 LRC 歌词文件。");
        using var stream=File.OpenRead(file);
        if(stream.Length is <=0 or >524288)throw new InvalidDataException("歌词文件应小于 512 KB 且不能为空。");
        string text;
        try{
            using var reader=new StreamReader(stream,new UTF8Encoding(false,true),true,4096,true);
            text=reader.ReadToEnd();
        }catch(DecoderFallbackException){
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            stream.Position=0;
            using var fallback=new StreamReader(stream,Encoding.GetEncoding(54936));
            text=fallback.ReadToEnd();
        }
        return Parse(text)??throw new InvalidDataException("没有识别到 [分:秒.毫秒] 时间标签。");
    }
}

// 只分发当前和下一句。换歌、关闭功能、切换来源时都取消旧查询。
internal sealed class Lyrics : IDisposable
{
    readonly Dictionary<(string,string,int),(LyricSheet Sheet,string Label)> matched=new();
    readonly DispatcherTimer tick=new(){Interval=TimeSpan.FromMilliseconds(85)};
    readonly Dictionary<(string,string),LyricSheet> attached=new();
    TrackInfo? track;
    Preferences prefs=new();
    LyricSheet? sheet;
    string status="";
    LyricCue? previous;
    CancellationTokenSource? lookup;
    public event Action<TrackInfo?,string>? Changed;
    public Lyrics(){tick.Tick+=(_,_)=>Publish(false);}
    public void Configure(Preferences p){
        bool reload=p.Folder!=prefs.Folder||p.Online!=prefs.Online||p.Lyrics!=prefs.Lyrics;
        prefs=p;
        if(reload)Reload();else Publish(true);
    }
    public void Update(TrackInfo? item){
        bool reload=track?.Title!=item?.Title||track?.Artist!=item?.Artist||track?.Player!=item?.Player||track?.Timed!=item?.Timed||
            (track?.Duration==0&&item?.Duration>0)||
            (track?.Playing!=true&&item?.Playing==true&&sheet==null);
        track=item;
        if(reload)Reload();else Publish(true);
    }
    void StopLookup(){lookup?.Cancel();lookup?.Dispose();lookup=null;}
    public void Reload(){
        StopLookup();sheet=null;previous=null;status="";
        if(track==null||!prefs.Lyrics){Publish(true);return;}
        var t=track;
        if(!t.Timed){status="播放器未提供时间轴";Publish(true);return;}
        if(attached.TryGetValue((t.Title,t.Artist),out sheet)){status="本次导入的 LRC";Publish(true);return;}
        status="正在匹配歌词";Publish(true);
        lookup=new();
        _=Find(t,prefs,lookup.Token);
    }
    void Publish(bool force){
        var t=track;
        if(t!=null&&t.Playing&&sheet!=null)tick.Start();else tick.Stop();
        var cue=t==null?null:sheet?.Cue(t.At(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),t.Duration,prefs.Offset);
        if(!force&&previous==cue)return;
        previous=cue;
        Changed?.Invoke(t==null?null:t with{Lyric=cue},status);
    }
    public void Attach(TrackInfo song,LyricSheet file){
        if(track?.Title!=song.Title||track.Artist!=song.Artist)throw new InvalidOperationException("曲目已变更，请重新选择歌词。");
        if(attached.Count>=20)attached.Remove(attached.Keys.First());
        attached[(song.Title,song.Artist)]=file;
        Reload();
    }
    static string Clean(string text)=>string.Concat(text.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
    internal static LyricSheet? Local(TrackInfo song,string folder){
        string title=Clean(song.Title),artist=Clean(song.Artist);
        if(title.Length is 0 or >220||artist.Length>220)return null;
        string music=Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        string[] dirs=folder.Length>0?[folder]:music.Length>0?[Path.Combine(music,"Lyrics"),music]:[];
        foreach(var dir in dirs){
            foreach(var label in new[]{artist+" - "+title,title+" - "+artist,title,artist+" - "+Clean(LyricSources.ShortTitle(title)),Clean(LyricSources.ShortTitle(title))}.Distinct()){
                var file=Path.Combine(dir,label+".lrc");
                if(File.Exists(file))return LyricSheet.Read(file);
            }
        }
        return null;
    }
    async Task Find(TrackInfo t,Preferences settings,CancellationToken cancel){
        LyricSheet? found=null;
        string note="没找到同名 LRC，可手动导入";
        try{
            try{found=await Task.Run(()=>Local(t,settings.Folder),cancel);}
            catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException){note="本地 LRC 不可用";}
            cancel.ThrowIfCancellationRequested();
            var key=(t.Title,t.Artist,t.Duration);
            if(found!=null)note="本地 LRC";
            else if(settings.Online&&matched.TryGetValue(key,out var saved)){
                found=saved.Sheet;note=saved.Label;
            }else if(settings.Online&&t.Title.Length is >0 and <=200&&t.Artist.Length is >0 and <=200){
                await Task.Delay(420,cancel);
                (found,note)=await Task.Run(()=>LyricSources.Match(t,cancel),cancel);
                cancel.ThrowIfCancellationRequested();
                if(found!=null){
                    if(matched.Count>=32)matched.Remove(matched.Keys.First());
                    matched[key]=(found,note);
                }
            }else if(settings.Online)note="未提供歌手信息，可手动导入 LRC";
        }catch(OperationCanceledException)when(cancel.IsCancellationRequested){return;}
        catch(Exception){note="暂时无法获取歌词";}
        if(cancel.IsCancellationRequested)return;
        sheet=found;status=note;Publish(true);
    }
    public void Dispose(){tick.Stop();StopLookup();}
}
