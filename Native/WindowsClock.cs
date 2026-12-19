using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Threading;

namespace Orbit;

// 只读 Windows 时钟的计时器卡片。没有系统范围倒计时 API，不扫描其他应用的控件树。
internal sealed class WindowsClock : IDisposable
{
    delegate bool WindowCallback(IntPtr window,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumWindows(WindowCallback cb,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumChildWindows(IntPtr parent,WindowCallback cb,IntPtr data);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
    [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(int access,bool inherit,int pid);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern int GetPackageFamilyName(IntPtr process,ref uint length,StringBuilder name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr w,StringBuilder name,int length);
    readonly Dispatcher ui=Dispatcher.CurrentDispatcher;
    CancellationTokenSource? source;
    public event Action<FocusState?>? Changed;
    static readonly Regex units=new(@"(\d{1,3})\s*(小时|小時|钟头|分鐘|分钟|分|秒钟|秒|hours?|hrs?|minutes?|mins?|seconds?|secs?|[hms])",RegexOptions.IgnoreCase|RegexOptions.NonBacktracking);
    static readonly Regex digital=new(@"^(?:(\d{1,3}):)?(\d{1,2}):(\d\d)$");
    public static int Seconds(string text){
        text=text.Replace("\u200e","").Replace("\u200f","").Trim();
        var match=digital.Match(text);
        if(match.Success)return (int.TryParse(match.Groups[1].Value,out int hours)?hours:0)*3600+int.Parse(match.Groups[2].Value)*60+int.Parse(match.Groups[3].Value);
        int result=0;
        foreach(Match part in units.Matches(text)){
            var type=part.Groups[2].Value.ToLowerInvariant()[0];
            result+=int.Parse(part.Groups[1].Value)*(type is '小' or '钟' or 'h'?3600:type is '分' or 'm'?60:1);
        }
        return result;
    }
    static bool IsClock(int pid){
        var h=OpenProcess(0x1000,false,pid);
        if(h==IntPtr.Zero)return false;
        try{
            uint count=256;var name=new StringBuilder((int)count);
            return GetPackageFamilyName(h,ref count,name)==0&&name.ToString().Equals("Microsoft.WindowsAlarms_8wekyb3d8bbwe",StringComparison.OrdinalIgnoreCase);
        }finally{CloseHandle(h);}
    }
    static IEnumerable<IntPtr> Windows(){
        var ids=new HashSet<int>();
        foreach(string name in new[]{"Time","WindowsAlarms","Clock"}){
            foreach(var p in Process.GetProcessesByName(name))using(p){if(IsClock(p.Id))ids.Add(p.Id);}
        }
        var windows=new HashSet<IntPtr>();
        if(ids.Count==0)return windows;
        EnumWindows((hwnd,_)=>{
            GetWindowThreadProcessId(hwnd,out int pid);
            if(ids.Contains(pid))windows.Add(hwnd);
            else{
                var cls=new StringBuilder(64);GetClassName(hwnd,cls,64);
                if(cls.ToString()=="ApplicationFrameWindow")EnumChildWindows(hwnd,(child,_)=>{
                    GetWindowThreadProcessId(child,out int owner);
                    if(!ids.Contains(owner))return true;
                    windows.Add(hwnd);return false;
                },IntPtr.Zero);
            }
            return true;
        },IntPtr.Zero);
        return windows;
    }
    static PropertyCondition Id(string id)=>new(AutomationElement.AutomationIdProperty,id);
    internal static (bool Found,FocusState? State) Inspect(){
        var active=new List<FocusState>();
        bool found=false;
        foreach(var hwnd in Windows()){
            try{
                var root=AutomationElement.FromHandle(hwnd);
                var controls=root.FindAll(TreeScope.Descendants,Id("TimerViewGrid"));
                foreach(AutomationElement card in controls){
                    var button=card.FindFirst(TreeScope.Descendants,Id("TimerPlayPauseButton"));
                    var value=card.FindFirst(TreeScope.Descendants,Id("TimerValueText"));
                    if(button==null||value==null)continue;
                    found=true;
                    var status=button.Current.Name;
                    bool paused=Regex.IsMatch(status,@"已暂停|已暫停|继续|繼續|paused|resume",RegexOptions.IgnoreCase);
                    if(!paused&&!Regex.IsMatch(status,@"运行|運行|暂停|暫停|running|pause",RegexOptions.IgnoreCase))continue;
                    int left=Seconds(value.Current.Name);
                    if(left<=0)continue;
                    // 卡片说明可能包含自定义名称，不把它发给界面或写入文件。
                    var pieces=Regex.Split(card.Current.Name,@"剩余[，, ]*|剩餘[，, ]*|remaining[，, ]*",RegexOptions.IgnoreCase);
                    int total=pieces.Length>1?Seconds(pieces[^1]):left;
                    if(paused&&left==total)continue;
                    active.Add(new FocusState(Math.Max(total,left),left,paused,true));
                }
            }catch(Exception){}
        }
        return (found,active.OrderBy(t=>t.Paused).ThenBy(t=>t.Left).FirstOrDefault());
    }
    public void Enable(bool enabled){
        if(enabled==(source!=null))return;
        if(!enabled){Dispose();Changed?.Invoke(null);return;}
        source=new();
        var cancel=source.Token;
        _=Task.Run(()=>Watch(cancel),cancel);
    }
    async Task Watch(CancellationToken cancel){
        FocusState? last=null;
        long due=0;
        int lastReading=-1;
        try{
            while(!cancel.IsCancellationRequested){
                var read=(Found:false,State:(FocusState?)null);
                try{read=Inspect();}catch(Exception){}
                long now=Environment.TickCount64;
                var current=read.State;
                // 缩到后台时，时钟可能停止刷新或移除控件。已看到运行状态后用单调时钟继续倒计时。
                if((last is {Paused:false}&&!read.Found)||(current is {Paused:false}&&current.Left==lastReading&&due>0)){
                    int left=(int)Math.Ceiling((due-now)/1000d);
                    current=left>0?(last??current!) with{Left=left}:null;
                }else if(current!=null){
                    lastReading=current.Paused?-1:current.Left;
                    due=now+current.Left*1000L;
                }else if(read.Found){lastReading=-1;due=0;}
                if(last!=current){
                    last=current;
                    var next=current;
                    await ui.InvokeAsync(()=>{if(!cancel.IsCancellationRequested)Changed?.Invoke(next);});
                }
                await Task.Delay(current==null?1150:520,cancel);
            }
        }catch(OperationCanceledException){}
    }
    public static void Open()=>Process.Start(new ProcessStartInfo("ms-clock:timer"){UseShellExecute=true});
    public void Dispose(){source?.Cancel();source?.Dispose();source=null;}
}
