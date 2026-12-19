using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Orbit;

// 仅当用户明确保存时枚举普通窗口。只记录位置和进程身份，不读取窗口标题或屏幕内容。
internal sealed class Layouts
{
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X,Y; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct Placement {
        public int Size,Flags,Show; public Point Min,Max; public Rect Normal;
    }
    record WindowInfo(IntPtr Hwnd, uint Pid, long Started,string Name,Placement Position,Rect Bounds);
    record Layout(long Time,List<WindowInfo> Windows,object Preview);
    private readonly Dictionary<string,Layout> items=new();
    private delegate bool EnumProc(IntPtr hwnd,IntPtr arg);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback,IntPtr arg);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,int command);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")] static extern IntPtr GetStyle(IntPtr hwnd,int index);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder buf,int len);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr hwnd,ref Placement pos);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Rect bounds);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int kind);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr hwnd,ref Placement pos);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attr,out int value,int size);

    public object Capture()
    {
        var windows=new List<WindowInfo>();
        EnumWindows((hwnd,_)=>{
            if(!IsWindowVisible(hwnd)||IsIconic(hwnd)||GetWindow(hwnd,4)!=IntPtr.Zero||(GetStyle(hwnd,-20).ToInt64()&0x80)!=0)return true;
            if(DwmGetWindowAttribute(hwnd,14,out var cloaked,4)==0 && cloaked!=0)return true;
            GetWindowThreadProcessId(hwnd,out uint pid);
            if(pid==Environment.ProcessId || pid==0)return true;
            var cls=new StringBuilder(128);GetClassName(hwnd,cls,128);
            if(cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow")return true;
            Placement p=new(){Size=Marshal.SizeOf<Placement>()};
            if(!GetWindowPlacement(hwnd,ref p)||p.Normal.Right-p.Normal.Left<120||p.Normal.Bottom-p.Normal.Top<80)return true;
            try {
                using var process=Process.GetProcessById((int)pid);
                if(!GetWindowRect(hwnd,out var rect))rect=p.Normal;
                windows.Add(new WindowInfo(hwnd,pid,process.StartTime.Ticks,process.ProcessName,p,rect));
            }catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException){}
            return true;
        },0);
        if(windows.Count==0)throw new InvalidOperationException("没有可保存的普通窗口。请先打开其他应用并取消最小化。");
        if(items.Count>=20)items.Remove(items.MinBy(p=>p.Value.Time).Key);
        var id=Guid.NewGuid().ToString("N");
        // 用虚拟桌面坐标绘制示意图，不保存任何屏幕像素。
        int left=GetSystemMetrics(76),top=GetSystemMetrics(77);
        var preview=new{width=Math.Max(1,GetSystemMetrics(78)),height=Math.Max(1,GetSystemMetrics(79)),
            rects=windows.Take(48).Reverse().Select(w=>new[]{w.Bounds.Left-left,w.Bounds.Top-top,
                w.Bounds.Right-w.Bounds.Left,w.Bounds.Bottom-w.Bounds.Top}).ToArray()};
        items[id]=new Layout(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),windows,preview);
        return List();
    }
    public object List()=>items.OrderByDescending(i=>i.Value.Time).Select(i=>new {
        id=i.Key, at=i.Value.Time,count=i.Value.Windows.Count, apps=i.Value.Windows.Select(w=>w.Name).Distinct().ToArray(),preview=i.Value.Preview
    }).ToArray();
    public object Forget(string id){items.Remove(id);return List();}
    public object Restore(string id)
    {
        if(!items.TryGetValue(id,out var layout)) throw new InvalidOperationException("布局已失效。");
        int count=0;
        foreach(var w in layout.Windows){
            GetWindowThreadProcessId(w.Hwnd,out uint pid);
            if(pid!=w.Pid)continue;
            try {
                using var process=Process.GetProcessById((int)pid);
                if(process.StartTime.Ticks!=w.Started)continue;
                var place=w.Position;
                place.Flags=4; // 异步恢复，不阻塞主窗口
                if(SetWindowPlacement(w.Hwnd,ref place))count++;
            } catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException){}
        }
        return new { count, total=layout.Windows.Count };
    }
}
