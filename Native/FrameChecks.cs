using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Interop;

namespace Orbit;

// 自检用 CPU 软件渲染器向隐藏的本进程窗口提交帧，绝不操作其他应用。
internal static class FrameChecks
{
    [StructLayout(LayoutKind.Sequential)]
    struct ChainDesc {
        public uint Width,Height,Refresh,Divisor,Format,Scanline,Scaling,Samples,Quality,Usage,Count;
        public IntPtr Output;
        public uint Windowed,Effect,Flags;
    }
    [DllImport("d3d11.dll")]
    static extern int D3D11CreateDeviceAndSwapChain(IntPtr adapter,int type,IntPtr module,uint flags,IntPtr levels,
        uint count,uint sdk,ref ChainDesc desc,out IntPtr chain,out IntPtr device,out int feature,out IntPtr context);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int Present(IntPtr self,uint interval,uint flags);
    public static FrameRecording Sample(string dir){
        var input=Path.Combine(dir,"样例帧.csv");
        var csv=new StringBuilder("Application,ProcessID,SwapChainAddress,MsBetweenPresents,MsInPresentAPI,MsCPUBusy,MsGPUBusy\n");
        for(int i=1;i<=2400;i++){
            int ms=i switch{227=>51,570=>74,1425=>43,1842=>94,2143=>59,_=>11+(i*31%4)+(int)(1.8*Math.Sin(i*.017))};
            csv.AppendLine($"轨道演示.exe,42,0x123,{ms},{(i==1424?35:1)},{(i==570?65:7)},{(i is 1842 or 2143?ms-4:8)}");
            if(i%4==0)csv.AppendLine("\"次要,窗口.exe\",84,0x456,18,0,3,NA");
        }
        File.WriteAllText(input,csv.ToString());
        return FrameCsv.Read(input);
    }
    public static void Run(string dir,bool dxgi){
        var path=Directory.CreateDirectory(Path.Combine(dir,Guid.NewGuid().ToString("N"))).FullName;
        var set=Sample(path);
        VerifyLow(path);
        var report=FrameAnalysis.Analyze(set);
        if(report.Count!=2400||report.Stutters!=5||report.Low==null||report.Average<=report.Low||report.Spikes[0].Ms!=94||
            !report.Spikes.Any(s=>s.Signal.Contains("提交")))throw new Exception("主交换链、慢帧或 1% Low 统计异常");
        var rows=Enumerable.Range(1,100).Select(i=>new Frame(i*10,10)).Append(new Frame(4000,3000)).ToArray();
        var regular=FrameAnalysis.Analyze(new("模拟","自检",rows));
        if(regular.Pauses!=1||regular.Count!=100||regular.Low!=100||regular.P99!=10||regular.Average!=100)throw new Exception("恒定帧率与暂停分离异常");
        var gap=FrameAnalysis.Analyze(new("模拟","自检",rows),true,5600);
        if(gap.Fresh||gap.Current!=null)throw new Exception("暂停后仍显示实时读数");
        var pressure=new FrameRecording("测试","DXGI",[new(10,10),new(20,10),new(120,100)]);
        var clue=FrameAnalysis.Analyze(pressure,samples:[new(100,20,50,98,2,0)]);
        if(clue.Spikes.Length!=1||!clue.Spikes[0].Detail.Contains("GPU")||clue.Peaks[clue.Spikes[0].Segment]!=100)
            throw new Exception("同期系统负载或慢帧定位异常");
        if(FrameAnalysis.Analyze(pressure,samples:[new(6400,20,50,98,2,0)]).Spikes[0].Signal!="原因未确定")
            throw new Exception("错误关联非同期负载");
        var output=Path.Combine(path,"导出.csv");
        FrameCsv.Save(output,set.Frames);
        if(!FrameCsv.Read(output).Frames.SequenceEqual(set.Frames))throw new Exception("逐帧 CSV 回读失败");
        try{FrameCsv.Save(output,set.Frames);throw new Exception("覆盖了已有文件");}catch(IOException){}
        var alt=Path.Combine(path,"时间戳.csv");
        File.WriteAllText(alt,"CPUStartTime,ProcessID,SwapChainAddress\n0,1,1\n2,1,2\n10,1,1\n30,1,1");
        if(!FrameCsv.Read(alt).Frames.Select(f=>f.Ms).SequenceEqual([10d,20d]))throw new Exception("时间戳组内差分错误");
        File.WriteAllText(Path.Combine(dir,"analyzed.json"),JsonSerializer.Serialize(report));
        if(!dxgi)return;
        using var capture=new FrameCapture(Environment.ProcessId,"ORBIT · 软件渲染自检");
        using var observer=new FrameCapture(Environment.ProcessId,"ORBIT · 第二路并行对照");
        Render();
        capture.Flush();observer.Flush();Thread.Sleep(450);
        capture.Dispose();observer.Dispose();
        var live=FrameAnalysis.Analyze(capture.Snapshot(),lost:capture.Lost);
        var other=FrameAnalysis.Analyze(observer.Snapshot(),lost:observer.Lost);
        File.WriteAllText(Path.Combine(dir,"dxgi.json"),JsonSerializer.Serialize(live));
        File.WriteAllText(Path.Combine(dir,"dual.json"),JsonSerializer.Serialize(new[]{live,other}.Select(r=>new{r.Count,r.Low,r.Lost})));
        if(live.Count<148||live.Count>155||live.Stutters==0||live.Lost>0)throw new Exception("实际 DXGI 提交数量或慢帧检查未通过，记录 "+live.Count);
        if(other.Count!=live.Count||other.Lost!=0||other.Low==null||live.Low==null||Math.Abs(other.Low.Value-live.Low.Value)>.05)
            throw new Exception("两路采集的有效帧数或 1% Low 不一致");
    }
    static void VerifyLow(string path){
        static FrameRecording Make(int count){
            var rows=Enumerable.Range(1,count).Select(i=>new Frame(90+i*10,i==1?100:10)).ToArray();
            return new("游戏样本","DXGI",rows);
        }
        foreach(var (count,expected) in new (int,double?)[]{(99,null),(100,10),(101,10.09),(150,14.29),(200,18.18),(201,18.26)}){
            var set=Make(count);
            var live=FrameAnalysis.Analyze(set,true,set.Frames[^1].End);
            if(live.Low!=expected||FrameAnalysis.Analyze(set).Low!=expected)
                throw new Exception($"1% Low 边界异常，{count} 个间隔应为 {expected}，实际为 {live.Low}");
        }
        var mixed=Path.Combine(path,"混合进程.csv");
        var csv=new StringBuilder("Application,ProcessID,SwapChainAddress,MsBetweenPresents\n");
        for(int i=0;i<500;i++){
            csv.AppendLine("LosslessScaling.exe,2,0x2,5");
            csv.AppendLine("NVIDIA Overlay.exe,3,0x3,8");
            csv.AppendLine("ORBIT.exe,4,0x4,11");
            if(i<150)csv.AppendLine("Game.exe,1,0x1,"+(i==0?"100":"10"));
        }
        File.WriteAllText(mixed,csv.ToString());
        using var meter=new GameMeter();
        var initial=meter.Import(FrameCsv.Read(mixed));
        if(initial.Target!="Game.exe · 1"||initial.Low!=14.29||initial.Count!=150)
            throw new Exception("混合进程选错游戏或 1% Low 异常");
        meter.Import(Make(101));
        var previous=JsonSerializer.SerializeToElement(meter.History()[0]);
        if(previous.GetProperty("Low").GetDouble()!=14.29||meter.Recall(previous.GetProperty("Id").GetString()!).Low!=14.29)
            throw new Exception("历史回看不一致");
        var exported=Path.Combine(path,"复核.csv");
        FrameCsv.Save(exported,meter.Export());
        if(FrameAnalysis.Analyze(FrameCsv.Read(exported)).Low!=initial.Low)throw new Exception("导出重读改变了 1% Low");
    }
    internal static void Render(){
        var win=new Window{Width=96,Height=96,ShowActivated=false,ShowInTaskbar=false};
        var desc=new ChainDesc{Width=96,Height=96,Refresh=60,Divisor=1,Format=28,Samples=1,Usage=32,Count=2,
            Output=new WindowInteropHelper(win).EnsureHandle(),Windowed=1,Effect=4};
        Marshal.ThrowExceptionForHR(D3D11CreateDeviceAndSwapChain(IntPtr.Zero,5,IntPtr.Zero,0,IntPtr.Zero,0,7,ref desc,out var chain,out var dev,out _,out var ctx));
        try{
            var present=Marshal.GetDelegateForFunctionPointer<Present>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(chain),8*IntPtr.Size));
            for(int i=0;i<156;i++){
                Thread.Sleep(i==91?90:9);
                var result=present(chain,0,0);
                if(result!=0)throw new InvalidOperationException("软件渲染提交失败 "+result.ToString("X8"));
                present(chain,0,1); // 测试提交不得被统计
            }
        }finally{
            Marshal.Release(ctx);Marshal.Release(chain);Marshal.Release(dev);win.Close();
        }
    }
}
