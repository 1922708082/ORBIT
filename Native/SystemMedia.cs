using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Media;
using Windows.Storage.Streams;
using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace Orbit;

internal record TrackInfo(string Title,string Artist,bool Playing,bool CanPlay,bool Prev,bool Next,
    double Position,int Duration,string? Cover,long ObservedAt=0,double Rate=1,LyricCue? Lyric=null,bool Timed=true,
    string Player="",bool CanSeek=false,int Token=0)
{
    public bool QQ=>Player=="QQ 音乐";
    public double At(long now){
        var pos=Position+(Playing&&ObservedAt>0?Math.Max(0,now-ObservedAt)*Rate/1000:0);
        return Math.Clamp(pos,0,Duration>0?Duration:864000);
    }
}

// 订阅系统播放器状态，不采集声音。低频轮询兜底，避免遗漏播放器未发出的事件。
internal sealed class SystemMedia : IDisposable
{
    readonly DispatcherTimer refresh=new(){Interval=TimeSpan.FromMilliseconds(1500)};
    readonly Dispatcher ui=Dispatcher.CurrentDispatcher;
    Manager? manager;
    Session? session;
    TrackInfo? current;
    bool busy,again;
    long lastTimelineCheck;
    int generation,queued,songToken;
    bool seeking;
    public event Action<TrackInfo?>? Changed;
    public SystemMedia(){refresh.Tick+=async (_,_)=>await Read();}
    void Request(){
        if(ui.HasShutdownStarted||Interlocked.Exchange(ref queued,1)!=0)return;
        ui.InvokeAsync(()=>{Interlocked.Exchange(ref queued,0);_=Read();},DispatcherPriority.Background);
    }
    void CurrentChanged(Manager _,CurrentSessionChangedEventArgs e)=>Request();
    void SessionsChanged(Manager _,SessionsChangedEventArgs e)=>Request();
    void InfoChanged(Session _,PlaybackInfoChangedEventArgs e)=>Request();
    void SongChanged(Session _,MediaPropertiesChangedEventArgs e)=>Request();
    void TimeChanged(Session _,TimelinePropertiesChangedEventArgs e){
        long now=Environment.TickCount64;
        if(now-Interlocked.Read(ref lastTimelineCheck)<220)return;
        Interlocked.Exchange(ref lastTimelineCheck,now);Request();
    }
    void Watch(Session? next){
        if(session==next)return;
        var old=session;session=next;
        if(old!=null)try{
            old.PlaybackInfoChanged-=InfoChanged;old.MediaPropertiesChanged-=SongChanged;old.TimelinePropertiesChanged-=TimeChanged;
        }catch(Exception){}
        if(next!=null)try{
            next.PlaybackInfoChanged+=InfoChanged;next.MediaPropertiesChanged+=SongChanged;next.TimelinePropertiesChanged+=TimeChanged;
        }catch(Exception){}
    }
    void Disconnect(){
        if(manager!=null)try{
            manager.CurrentSessionChanged-=CurrentChanged;manager.SessionsChanged-=SessionsChanged;
        }catch(Exception){}
        manager=null;Watch(null);
    }
    public void Enable(bool enabled){
        generation++;refresh.Stop();Disconnect();current=null;
        if(enabled){refresh.Start();_=Read();}
    }
    internal static int Rank(bool playing,MediaPlaybackType? type,bool primary)=>type is MediaPlaybackType.Video or MediaPlaybackType.Image?-1:
        (playing?8:0)+(type==MediaPlaybackType.Music?4:0)+(primary?1:0);
    internal static string PlayerName(string id){
        string app=id.ToLowerInvariant();
        if(app.Contains("qqmusic")||app.Contains("qq.music")||app.Contains("tencent.music"))return "QQ 音乐";
        if(app.Contains("cloudmusic")||app.Contains("netease"))return "网易云音乐";
        if(app.Contains("kugou"))return "酷狗音乐";
        if(app.Contains("kuwo"))return "酷我音乐";
        if(app.Contains("spotify"))return "Spotify";
        if(app.Contains("applemusic"))return "Apple Music";
        if(app.Contains("sodamusic")||app.Contains("soda_music"))return "汽水音乐";
        if(app.Contains("aimp"))return "AIMP";
        if(app.Contains("foobar2000"))return "foobar2000";
        if(app.Contains("musicbee"))return "MusicBee";
        if(app.Contains("zunemusic"))return "Windows 媒体播放器";
        return "";
    }
    static Session? Find(Manager source){
        var primary=source.GetCurrentSession();
        Session? best=null;int score=-1;
        IEnumerable<Session> list=source.GetSessions();
        if(primary!=null)list=list.Prepend(primary);
        foreach(var candidate in list){
            try{
                var info=candidate.GetPlaybackInfo();
                if(info?.PlaybackStatus is not (GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused))continue;
                bool music=PlayerName(candidate.SourceAppUserModelId)!="";
                int points=Rank(info.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                    music&&info.PlaybackType==null?MediaPlaybackType.Music:info.PlaybackType,candidate==primary);
                if(points>=0&&music)points+=2;
                if(points>score){score=points;best=candidate;}
            }catch(Exception){}
        }
        return best;
    }
    private async Task Read(){
        if(!refresh.IsEnabled)return;
        if(busy){again=true;return;}
        int version=generation;
        busy=true;
        try{
            var source=manager??await Manager.RequestAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            if(version!=generation)return;
            if(manager==null){
                manager=source;
                manager.CurrentSessionChanged+=CurrentChanged;manager.SessionsChanged+=SessionsChanged;
            }
            var item=Find(source);
            if(item==null){Clear();return;}
            var status=item.GetPlaybackInfo();
            if(status==null||status.PlaybackStatus is GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed
                or GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped){Clear();return;}
            var props=await item.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            if(version!=generation)return;
            if(props==null||string.IsNullOrWhiteSpace(props.Title)){Clear();return;}
            if(props.PlaybackType is MediaPlaybackType.Video or MediaPlaybackType.Image){Clear();return;}
            bool playing=status.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var time=item.GetTimelineProperties();
            var now=DateTimeOffset.UtcNow;
            int duration=(int)Math.Clamp(Math.Round((time.EndTime-time.StartTime).TotalSeconds),0,864000);
            var elapsed=(time.Position-time.StartTime).TotalSeconds;
            var age=(now-time.LastUpdatedTime).TotalSeconds;
            double rate=status.PlaybackRate is >0 and <=8?status.PlaybackRate.Value:1;
            bool timed=duration>0||elapsed>0;
            if(playing&&timed&&age>=0&&age<7200)elapsed+=age*rate;
            var caps=status.Controls;
            var artist=(string.IsNullOrWhiteSpace(props.Artist)?props.AlbumArtist:props.Artist)??"";
            string player=PlayerName(item.SourceAppUserModelId);
            var title=props.Title.Trim();
            if(string.IsNullOrWhiteSpace(artist)&&player!=""&&title.LastIndexOf(" - ",StringComparison.Ordinal) is >0 and var divider){
                artist=title[(divider+3)..].Trim();
                title=title[..divider].Trim();
            }
            artist=artist.Trim();
            if(current?.Title!=title||current.Artist!=artist||current.Player!=player)songToken++;
            string? cover=current?.Title==title&&current.Artist==artist&&current.Cover!=null?current.Cover:await Cover(props.Thumbnail);
            if(version!=generation)return;
            Watch(item);
            current=new TrackInfo(title,artist,playing,
                caps.IsPlayPauseToggleEnabled||(playing?caps.IsPauseEnabled:caps.IsPlayEnabled),
                caps.IsPreviousEnabled,caps.IsNextEnabled,Math.Clamp(elapsed,0,duration>0?duration:864000),duration,cover,
                now.ToUnixTimeMilliseconds(),rate,null,timed,player,
                duration>0&&(caps.IsPlaybackPositionEnabled||player=="QQ 音乐"),songToken);
            Changed?.Invoke(current);
        }catch(Exception){if(version==generation){Disconnect();Clear();}}
        finally{busy=false;if(again){again=false;Request();}}
    }
    void Clear(){Watch(null);if(current!=null){current=null;Changed?.Invoke(null);}}
    static async Task<string?> Cover(IRandomAccessStreamReference? thumb){
        if(thumb==null)return null;
        try{
            using var image=await thumb.OpenReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            if(image.Size is 0 or > 4194304)return null;
            using var input=image.AsStreamForRead();
            var bmp=new BitmapImage();
            bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;bmp.DecodePixelWidth=128;bmp.StreamSource=input;bmp.EndInit();
            if(bmp.PixelHeight>512)return null;
            var codec=new JpegBitmapEncoder{QualityLevel=86};
            codec.Frames.Add(BitmapFrame.Create(bmp));
            using var output=new MemoryStream();codec.Save(output);
            return "data:image/jpeg;base64,"+Convert.ToBase64String(output.ToArray());
        }catch(Exception){return null;}
    }
    public async Task Control(string action){
        var item=session;
        if(item==null)throw new InvalidOperationException("请先在播放器里开始播放。");
        bool accepted=action switch {
            "prev"=>await item.TrySkipPreviousAsync(),
            "next"=>await item.TrySkipNextAsync(),
            "toggle" when item.GetPlaybackInfo().Controls.IsPlayPauseToggleEnabled=>await item.TryTogglePlayPauseAsync(),
            "toggle" when current?.Playing==true=>await item.TryPauseAsync(),
            "toggle"=>await item.TryPlayAsync(),
            _=>false
        };
        if(!accepted)throw new InvalidOperationException("当前播放器不支持此操作。");
        await Read();
    }
    public async Task Seek(int token,double fraction){
        if(seeking)throw new InvalidOperationException("正在调整播放进度。");
        if(session is not {} item||current is not {Duration:>0} t||t.Token!=token||!double.IsFinite(fraction))
            throw new InvalidOperationException("当前曲目已改变，请重新拖动。");
        seeking=true;
        try{
            fraction=Math.Clamp(fraction,0,1);
            bool native=item.GetPlaybackInfo().Controls.IsPlaybackPositionEnabled;
            QQProgress.Rail? rail=null;
            if(!native&&t.QQ)rail=await Task.Run(()=>QQProgress.Locate(t)).WaitAsync(TimeSpan.FromSeconds(2));
            var meta=await item.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            if(current?.Token!=token||meta==null||meta.Title.Trim()!=t.Title&&meta.Title.Trim()!=t.Title+" - "+t.Artist||session!=item)
                throw new InvalidOperationException("播放器或曲目已改变，请重新拖动。");
            if(native){
                var time=item.GetTimelineProperties();
                var target=time.StartTime.Ticks+(long)((time.EndTime-time.StartTime).Ticks*fraction);
                if(!await item.TryChangePlaybackPositionAsync(target).AsTask().WaitAsync(TimeSpan.FromSeconds(3)))
                    throw new InvalidOperationException("播放器没有接受跳转请求。");
            }else if(t.QQ){
                if(rail==null||!QQProgress.Apply(rail,fraction))throw new InvalidOperationException("未识别到 QQ 音乐进度条，请展开 QQ 音乐主窗口后重试。");
                await Task.Delay(470);
                var time=item.GetTimelineProperties();
                if(Math.Abs((time.Position-time.StartTime).TotalSeconds-fraction*t.Duration)>Math.Max(3.5,t.Duration*.015))
                    throw new InvalidOperationException("QQ 音乐尚未确认跳转，请确认主窗口处于标准播放界面。");
            }else throw new InvalidOperationException("当前播放器不支持系统进度跳转。");
            await Read();
        }finally{seeking=false;}
    }
    public void Dispose()=>Enable(false);
}
