using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace Orbit;

// QQ 音乐的部分版本提供系统时间轴，但没有注册进度控制。只在用户提交跳转时测量播放栏。
// 限于可见的标准播放器，要求轨道长宽、位置、上下反差和已播放比例同时吻合。无法确认时不发送点击。
internal static class QQProgress
{
    [DllImport("user32.dll")]static extern bool PrintWindow(IntPtr hwnd,IntPtr dc,uint flags);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]static extern int GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool GetClientRect(IntPtr hwnd,out Bounds rect);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr hwnd,StringBuilder name,int length);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr key,IntPtr pos);
    [DllImport("gdi32.dll")]static extern int IntersectClipRect(IntPtr dc,int left,int top,int right,int bottom);
    [StructLayout(LayoutKind.Sequential)]struct Bounds{public int X,Y,W,H;}
    internal record Rail(IntPtr Window,int Process,int Width,int Height,int Left,int Right,int Y);
    static bool Valid(IntPtr window,int pid,out Bounds bounds){
        var name=new StringBuilder(64);
        GetWindowThreadProcessId(window,out int owner);
        GetClassName(window,name,name.Capacity);
        return GetClientRect(window,out bounds)&&owner==pid&&name.ToString()=="TXGuiFoundation"&&IsWindowVisible(window)&&!IsIconic(window)
            &&bounds.W>=720&&bounds.H>=420&&(long)bounds.W*bounds.H<18000000;
    }
    internal static Rail? Locate(TrackInfo track){
        if(!track.QQ||track.Duration<=0)return null;
        IntPtr window=IntPtr.Zero;int pid=0;
        foreach(var app in Process.GetProcessesByName("QQMusic")){
            using(app){
                if(!Valid(app.MainWindowHandle,app.Id,out _))continue;
                if(window!=IntPtr.Zero)return null;
                window=app.MainWindowHandle;pid=app.Id;
            }
        }
        if(window==IntPtr.Zero||!Valid(window,pid,out var rect))return null;
        int w=rect.W,h=rect.H;
        double scale=Math.Max(1,GetDpiForWindow(window)/96d);
        using var bitmap=new Bitmap(w,h,PixelFormat.Format32bppRgb);
        using(var graphics=Graphics.FromImage(bitmap)){
            var dc=graphics.GetHdc();
            try{
                if(IntersectClipRect(dc,0,h-(int)(116*scale),w,h)==0||!PrintWindow(window,dc,3))return null;
            }finally{graphics.ReleaseHdc(dc);}
        }
        var position=track.At(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())/track.Duration;
        var px=Find(bitmap,scale,position);
        return px==null?null:new(window,pid,w,h,px.Value.Left,px.Value.Right,px.Value.Y);
    }
    internal static (int Left,int Right,int Y)? Find(Bitmap image,double scale,double fraction){
        int w=image.Width,h=image.Height,step=(int)Math.Round(6*scale);
        int min=(int)(140*scale);
        int Diff(int x,int y){
            Color a=image.GetPixel(x,y-step),b=image.GetPixel(x,y+step),c=image.GetPixel(x,y);
            return (Math.Abs(2*c.R-a.R-b.R)+Math.Abs(2*c.G-a.G-b.G)+Math.Abs(2*c.B-a.B-b.B))/2;
        }
        (int Left,int Right,int Y)? candidate=null;
        for(int y=h-(int)(95*scale);y<h-15*scale;y++){
            int begin=0;
            for(int x=0;x<=w;x++){
                if(x<w&&Diff(x,y)>42)continue;
                int width=x-begin,left=begin;begin=x+1;
                if(width<min||left<8||x>w-8||left>w*.64||x<w*.52)continue;
                if(Math.Abs(y-(h-30*scale))>6*scale&&width<w*.65)continue;
                int center=left+width/2,above=y,below=y;
                while(above>y-step&&Diff(center,above-1)>42)above--;
                while(below<y+step&&Diff(center,below+1)>42)below++;
                if(below-above<1||below-above>=step-1)continue;
                int cy=(above+below)/2;
                if(Diff(center,cy)<=Math.Max(Diff(center,cy-step),Diff(center,cy+step)))continue;
                // 根据颜色转折再用系统时间轴校验，避免把音量条或皮肤装饰条误作进度。
                var bar=new int[width];
                for(int i=0;i<width;i++)bar[i]=Diff(left+i,cy);
                if(!Matches(bar,fraction))continue;
                if(candidate is {} previous&&(Math.Abs(previous.Y-cy)>2||Math.Abs(previous.Left-left)>3||Math.Abs(previous.Right-x+1)>3))return null;
                candidate=(left,x-1,cy);
            }
        }
        return candidate;
    }
    static bool Matches(int[] bar,double fraction){
        int boundary=(int)Math.Round(fraction*bar.Length);
        if(boundary<3||boundary>bar.Length-3)return false;
        double left=0,right=0;
        int mid=Math.Min(boundary,bar.Length-boundary);
        for(int i=0;i<mid;i++){left+=bar[boundary-mid+i];right+=bar[boundary+i];}
        left/=mid;right/=mid;
        if(left<right+70)return false;
        int actual=0;
        for(int i=0;i<bar.Length;i++)if(bar[i]>(left+right)/2)actual++;
        return Math.Abs(actual-boundary)<=Math.Max(4,bar.Length*.024);
    }
    public static bool Apply(Rail rail,double fraction){
        if(!Valid(rail.Window,rail.Process,out var bounds)||bounds.W!=rail.Width||bounds.H!=rail.Height)return false;
        int x=(int)Math.Round(rail.Left+(rail.Right-rail.Left)*Math.Clamp(fraction,0,1));
        IntPtr point=(rail.Y<<16)|x;
        return PostMessage(rail.Window,0x200,0,point)&&PostMessage(rail.Window,0x201,1,point)&&PostMessage(rail.Window,0x202,0,point);
    }
}
