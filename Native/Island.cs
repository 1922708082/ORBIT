using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Orbit;

internal sealed class Island : Window
{
    readonly IslandScene scene=new();
    readonly Action<string> command;
    readonly DispatcherTimer enter=new(){Interval=TimeSpan.FromMilliseconds(75)};
    readonly DispatcherTimer leave=new(){Interval=TimeSpan.FromMilliseconds(190)};
    readonly DispatcherTimer notice=new(){Interval=TimeSpan.FromMilliseconds(1900)};
    readonly Stopwatch elapsed=new();
    TimeSpan? lastFrame;
    bool ticking,closed;
    string? pressed;
    int dragToken;
    public Island(Action<string> action,Action<int,double> seek,Action<string[]> files){
        Focusable=false;Cursor=Cursors.Arrow;
        command=action;
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;ShowActivated=false;
        AllowsTransparency=true;Topmost=true;Background=Brushes.Transparent;AllowDrop=true;
        Width=IslandScene.Span;Height=IslandScene.Depth;
        Content=scene;Center();
        Loaded+=(_,_)=>Wake();
        enter.Tick+=(_,_)=>{
            enter.Stop();
            if(IsMouseOver&&!scene.Dragging&&scene.Message==null&&scene.Hit(Mouse.GetPosition(scene))=="")Open();
        };
        leave.Tick+=(_,_)=>{
            leave.Stop();
            if(!IsMouseOver&&!scene.Pinned&&scene.Scrub==null)Fold();
        };
        notice.Tick+=(_,_)=>{
            notice.Stop();scene.Message=null;
            if(!scene.Pinned&&!IsMouseOver)Fold();
            else Wake();
        };
        MouseEnter+=(_,_)=>{leave.Stop();if(!scene.Expanded&&scene.HasActivity){Cursor=Cursors.Hand;enter.Start();}};
        MouseLeave+=(_,_)=>{enter.Stop();leave.Start();Hover("");Wake();};
        MouseMove+=(_,e)=>{
            if(scene.Scrub!=null){scene.Scrub=scene.Fraction(e.GetPosition(scene));Wake();}
            else Hover(scene.Hit(e.GetPosition(scene)));
        };
        MouseLeftButtonDown+=(_,e)=>{
            pressed=scene.Hit(e.GetPosition(scene));e.Handled=true;
            if(pressed=="seek"&&scene.State.Track is {CanSeek:true} song&&CaptureMouse()){
                dragToken=song.Token;scene.Scrub=scene.Fraction(e.GetPosition(scene));leave.Stop();Wake();
            }
        };
        LostMouseCapture+=(_,_)=>{if(scene.Scrub!=null){scene.Scrub=null;pressed=null;Wake();}};
        MouseLeftButtonUp+=(_,e)=>{
            if(scene.Scrub!=null){
                var fraction=scene.Fraction(e.GetPosition(scene));
                scene.Scrub=null;pressed=null;ReleaseMouseCapture();Wake();
                if(!IsMouseOver)leave.Start();
                seek(dragToken,fraction);e.Handled=true;return;
            }
            var key=scene.Hit(e.GetPosition(scene));
            if(pressed!=null && pressed==key)Click(key);
            pressed=null;
        };
        MouseRightButtonUp+=(_,_)=>{if(!scene.HasActivity)return;scene.Pinned=!scene.Pinned;if(scene.Pinned)Open();else Fold();};
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){if(scene.Scrub!=null)ReleaseMouseCapture();scene.Pinned=false;Fold();}};
        DragOver+=(_,e)=>{
            bool accepted=e.Data.GetDataPresent(DataFormats.FileDrop);
            e.Effects=accepted?DragDropEffects.Copy:DragDropEffects.None;
            if(accepted&&!scene.Dragging){enter.Stop();scene.Dragging=true;Wake();}e.Handled=true;
        };
        DragLeave+=(_,_)=>{scene.Dragging=false;Wake();};
        Drop+=(_,e)=>{
            scene.Dragging=false;
            if(e.Data.GetData(DataFormats.FileDrop) is string[] paths)files(paths);
            Wake();e.Handled=true;
        };
        SystemParameters.StaticPropertyChanged+=SystemChanged;
        Closed+=(_,_)=>{
            closed=true;enter.Stop();leave.Stop();notice.Stop();Stop();
            SystemParameters.StaticPropertyChanged-=SystemChanged;
        };
    }
    // 桌面岛是无标题工具浮层。鼠标消息仍可操作控件，点击时焦点留在游戏。
    const int ExStyle=-20,ToolWindow=0x80,NoActivate=0x08000000,AppWindow=0x40000;
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW",SetLastError=true)]
    static extern nint GetStyle(nint hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW",SetLastError=true)]
    static extern nint SetStyle(nint hwnd,int index,nint value);
    protected override void OnSourceInitialized(EventArgs e){
        base.OnSourceInitialized(e);
        var handle=new WindowInteropHelper(this).Handle;
        var source=HwndSource.FromHwnd(handle)!;
        var style=(GetStyle(handle,ExStyle)|ToolWindow|NoActivate)&~AppWindow;
        if(SetStyle(handle,ExStyle,style)==0&&Marshal.GetLastWin32Error()!=0)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        source.AddHook(OverlayMessage);
        // 只改变这个小型透明表面的渲染路径，避免游戏监控器看到它的 D3D 帧流。
        source.CompositionTarget.RenderMode=RenderMode.SoftwareOnly;
    }
    static nint OverlayMessage(nint hwnd,int msg,nint w,nint l,ref bool handled){
        if(msg!=0x21)return 0; // WM_MOUSEACTIVATE
        handled=true;return 3; // MA_NOACTIVATE，保留这次点击
    }
    void SystemChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e){
        if(e.PropertyName==nameof(SystemParameters.WorkArea))Center();
    }
    void Center(){
        var area=SystemParameters.WorkArea;
        Left=area.Left+(area.Width-Width)/2;Top=area.Top+2;
    }
    void Hover(string key){
        if(scene.Hover==key)return;
        scene.Hover=key;
        Cursor=key.Length>0||!scene.Expanded&&scene.HasActivity?Cursors.Hand:Cursors.Arrow;
        scene.InvalidateVisual();
    }
    void Open(){
        if(!scene.HasActivity)return;
        enter.Stop();notice.Stop();scene.Message=null;scene.Expanded=true;Wake();
    }
    void Fold(){
        enter.Stop();scene.Expanded=false;scene.Chosen=null;scene.Hover="";Wake();
    }
    void Click(string key){
        if(scene.Message!=null&&key==""){
            var icon=scene.Message.Icon;notice.Stop();scene.Message=null;
            if(icon=="file"){scene.Pinned=false;Fold();command("files");}else Open();
            return;
        }
        switch(key){
            case "timer":scene.Chosen=Face.Timer;Open();break;
            case "music":scene.Chosen=Face.Music;Open();break;
            case "job":scene.Chosen=Face.Work;Open();break;
            case "gameView":scene.Chosen=Face.Game;Open();break;
            case "fold":scene.Pinned=false;Fold();break;
            case "":if(scene.Expanded){scene.Pinned=false;Fold();}else Open();break;
            default:
                if(key is "home" or "files" or "disk" or "performance" or "game" or "lyrics"){scene.Pinned=false;Fold();}
                command(key);break;
        }
    }
    void Wake(){
        if(closed)return;
        scene.Advance(0);
        if(!scene.Motion){Stop();return;}
        if(ticking)return;
        elapsed.Restart();lastFrame=null;ticking=true;
        CompositionTarget.Rendering+=Frame;
    }
    void Stop(){
        if(!ticking)return;
        CompositionTarget.Rendering-=Frame;ticking=false;elapsed.Stop();
    }
    void Frame(object? sender,EventArgs args){
        var current=((RenderingEventArgs)args).RenderingTime;
        if(current==lastFrame)return;
        var dt=lastFrame is {} before&&current>before?(current-before).TotalSeconds:elapsed.Elapsed.TotalSeconds;
        lastFrame=current;elapsed.Restart();
        if(!scene.Advance(dt))Stop();
    }
    public void SetMotion(bool value){scene.Motion=value&&SystemParameters.ClientAreaAnimation;Wake();}
    internal void OpenTimer(){if(scene.State.Timer!=null){scene.Chosen=Face.Timer;Open();}}
    internal bool TimerVisible=>scene.Expanded&&scene.Chosen==Face.Timer;
    internal bool SurfaceReady=>scene.IsLoaded&&scene.ActualWidth>=IslandScene.Span;
    public void SetGame(FrameReport? value){
        if(value!=null&&scene.Game==null)scene.Chosen=null;
        scene.Game=value;
        if(value==null&&scene.Chosen==Face.Game)scene.Chosen=null;
        Wake();
    }
    public void Update(LiveState state){
        if(scene.Scrub!=null&&state.Track?.Token!=dragToken)ReleaseMouseCapture();
        scene.SetState(state);Wake();
    }
    public void Notify(Feedback feedback){
        notice.Stop();scene.Message=feedback;notice.Start();Wake();
    }
}
