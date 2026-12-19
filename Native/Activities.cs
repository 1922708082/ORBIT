using System;
using System.Windows.Threading;
using Windows.Foundation.Metadata;
using Windows.UI.Shell;

namespace Orbit;

internal record FocusState(int Total,int Left,bool Paused,bool SystemTimer=false);
internal record WorkStatus(string Kind,long Done,long Total);
internal record Feedback(string Icon,string Title,string Detail);
internal record LiveState(FocusState? Focus,WorkStatus? Work,bool MediaOn,TrackInfo? Track,string LyricStatus="",bool WindowsFocus=false,FocusState? Clock=null)
{
    public static readonly LiveState Empty=new(null,null,false,null);
    public FocusState? Timer=>Clock??Focus;
    public bool Active=>Timer!=null||Work!=null||Track!=null||WindowsFocus;
}

// 计时独立于界面线程刷新频率。最小化、睡眠唤醒后按实际经过的时间重新计算。
internal sealed class Activities : IDisposable
{
    readonly DispatcherTimer tick=new(){Interval=TimeSpan.FromMilliseconds(200)};
    readonly SystemMedia media=new();
    readonly Lyrics lyrics=new();
    readonly WindowsClock windowsClock=new();
    FocusSessionManager? systemFocus;
    readonly Dispatcher ui=Dispatcher.CurrentDispatcher;
    readonly Func<long> milliseconds;
    long due,remaining;
    int duration;
    bool paused;
    public LiveState State {get;private set;}=LiveState.Empty;
    public event Action<LiveState>? Changed;
    public event Action<Feedback>? Notified;

    public Activities(Func<long>? clock=null){
        milliseconds=clock??(()=>Environment.TickCount64);
        tick.Tick+=(_,_)=>RefreshTime();
        media.Changed+=lyrics.Update;
        windowsClock.Changed+=time=>Publish(State with{Clock=time});
        lyrics.Changed+=(track,status)=>Publish(State with{Track=track,LyricStatus=status});
    }
    public void WatchFocus(){
        try{
            if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22621)||!ApiInformation.IsTypePresent("Windows.UI.Shell.FocusSessionManager")||!FocusSessionManager.IsSupported)return;
            systemFocus=FocusSessionManager.GetDefault();
            systemFocus.IsFocusActiveChanged+=FocusChanged;
            ReadFocus();
        }catch(Exception){}
    }
    void FocusChanged(FocusSessionManager sender,object args)=>ui.InvokeAsync(ReadFocus);
    void ReadFocus(){
        try{if(OperatingSystem.IsWindowsVersionAtLeast(10,0,22621)&&systemFocus!=null)Publish(State with{WindowsFocus=systemFocus.IsFocusActive});}
        catch(Exception){}
    }
    public void Configure(Preferences prefs,bool test=false){
        SetMedia(prefs.Media,test);lyrics.Configure(prefs);
        if(!test)windowsClock.Enable(prefs.ReadClock);
    }
    public void Attach(TrackInfo track,LyricSheet file)=>lyrics.Attach(track,file);
    public void ReloadLyrics()=>lyrics.Reload();
    void Publish(LiveState state){
        if(State==state)return;
        State=state;
        Changed?.Invoke(state);
    }
    public void Notice(string icon,string title,string detail)=>Notified?.Invoke(new(icon,title,detail));
    public void Work(WorkStatus? status)=>Publish(State with {Work=status});
    public void Focus(string command){
        if(command=="stop"){
            tick.Stop();duration=0;Publish(State with {Focus=null});return;
        }
        if(command=="toggle"){
            if(duration==0)return;
            if(paused){due=milliseconds()+remaining;paused=false;tick.Start();}
            else{remaining=due-milliseconds();paused=true;tick.Stop();}
        }else{
            if(!int.TryParse(command,out int min)||min is <1 or >180)
                throw new ArgumentException("计时范围为 1 至 180 分钟。");
            duration=min*60;due=milliseconds()+duration*1000L;paused=false;tick.Start();
        }
        RefreshTime();
    }
    internal void RefreshTime(){
        if(duration==0)return;
        var left=(int)Math.Ceiling((paused?remaining:due-milliseconds())/1000d);
        if(left<=0){
            int minutes=duration/60;
            Notice("timer","计时结束",minutes+" 分钟已到。");Focus("stop");
        }else Publish(State with{Focus=new(duration,left,paused)});
    }
    void SetMedia(bool enabled,bool test){
        if(enabled==State.MediaOn)return;
        Publish(State with{MediaOn=enabled,Track=null,LyricStatus=""});
        if(!enabled)lyrics.Update(null);
        if(!test)media.Enable(enabled);
    }
    public System.Threading.Tasks.Task Control(string command)=>media.Control(command);
    public System.Threading.Tasks.Task Seek(int token,double fraction)=>media.Seek(token,fraction);
    public void Dispose(){
        tick.Stop();media.Dispose();lyrics.Dispose();windowsClock.Dispose();
        if(OperatingSystem.IsWindowsVersionAtLeast(10,0,22621)&&systemFocus!=null)try{systemFocus.IsFocusActiveChanged-=FocusChanged;}catch(Exception){}
        systemFocus=null;
    }
}
