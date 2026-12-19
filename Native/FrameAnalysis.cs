using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace Orbit;

internal readonly record struct Frame(double End,double Ms,double? Present=null,double? CpuBusy=null,double? GpuBusy=null);
internal record Spike(double Second,double Ms,int Segment,string Signal,string Detail);
internal record FrameReport(string Target,string Source,bool Running,bool Fresh,int Count,int Pauses,int Lost,
    double Seconds,double? Current,double? Average,double? Low,double? P99,double? Threshold,
    int Stutters,double[] Peaks,double[] Rates,Spike[] Spikes,string Note);
internal record FrameRecording(string Name,string Source,Frame[] Frames,string Note="");

internal static class FrameAnalysis
{
    const int Bars=155;
    static double Round(double n)=>Math.Round(n,2,MidpointRounding.AwayFromZero);
    static double? OnePercentLow(double[] sorted){
        if(sorted.Length<100)return null;
        // 尾部严格占帧数的 1%。101 帧时只计入第二慢帧的 1%，避免每过百帧多算整整一帧。
        int full=sorted.Length/100,remainder=sorted.Length%100;
        double total=0;
        for(int i=1;i<=full;i++)total+=sorted[^i];
        if(remainder!=0)total+=sorted[^(full+1)]*(remainder/100d);
        return Round(10d*sorted.Length/total);
    }
    internal static FrameReport Analyze(FrameRecording set,bool running=false,double? now=null,int lost=0,Sample[]? samples=null){
        // 不把切出窗口、加载时的长时间中断换算成低帧率。间断数量独立显示。
        var all=set.Frames;
        var rows=Array.TrueForAll(all,f=>f.Ms is >0 and <=2000)?all:all.Where(f=>f.Ms is >0 and <=2000).ToArray();
        int pauses=all.Length-rows.Length;
        var fresh=rows.Length>0&&(!running||now-rows[^1].End<=2200);
        var note=set.Note;
        if(running&&!fresh)note=all.Length==0?"等待游戏提交画面。请切回游戏，确认所选进程正在渲染。":"近期没有新帧，保留上段数据。";
        if(lost>0)note+=" 有事件丢失，本次结果可能有偏差。";
        if(rows.Length==0)return new(set.Name,set.Source,running,false,0,pauses,lost,0,null,null,null,null,null,0,[],[],[],note);
        var sorted=Array.ConvertAll(rows,f=>f.Ms);
        Array.Sort(sorted);
        var median=(sorted[(sorted.Length-1)/2]+sorted[sorted.Length/2])/2;
        var threshold=Math.Max(1000d/30,median*2);
        double? low=OnePercentLow(sorted);
        var last=rows[^1].End;
        var start=rows[0].End-rows[0].Ms;
        double span=Math.Max(.001,last-start);
        var recent=rows.Where(f=>last-f.End<1000).ToArray();
        double? current=fresh&&recent.Length>=2?Round(1000/recent.Average(f=>f.Ms)):null;
        var peaks=new double[Math.Min(Bars,rows.Length)];
        var times=new double[peaks.Length];var counts=new int[peaks.Length];
        var slow=new List<(Frame Row,int Segment)>();
        foreach(var f in rows){
            int index=(int)Math.Clamp((f.End-start)/span*peaks.Length,0,peaks.Length-1);
            times[index]+=f.Ms;counts[index]++;
            peaks[index]=Math.Max(peaks[index],Round(f.Ms));
            if(f.Ms>=threshold)slow.Add((f,index));
        }
        var rates=times.Select((t,i)=>t>0?Round(1000*counts[i]/t):0).ToArray();
        var spikes=slow.OrderByDescending(f=>f.Row.Ms).Take(5).Select(f=>Explain(f.Row,f.Segment,start,samples)).ToArray();
        return new(set.Name,set.Source,running,fresh,rows.Length,pauses,lost,Round(span/1000),current,
            Round(1000/sorted.Average()),low,Round(sorted[(int)Math.Ceiling(sorted.Length*.99)-1]),
            Round(threshold),slow.Count,peaks,rates,spikes,note);
    }

    static Spike Explain(Frame row,int segment,double start,Sample[]? samples){
        Spike Mark(string cause,string text)=>new(Round((row.End-start)/1000),Round(row.Ms),segment,cause,text);
        if(row.Present>=row.Ms*.55)
            return Mark("提交调用耗时较长",$"上一帧的 Present 调用占用 {row.Present:0.0} ms。可对比垂直同步和帧率上限设置。");
        if(row.GpuBusy>=row.Ms*.8)
            return Mark("GPU 忙碌时间较长",$"记录中的 GPU 忙碌时间为 {row.GpuBusy:0.0} ms。可降低渲染分辨率再对比。");
        if(row.CpuBusy>=row.Ms*.8)
            return Mark("CPU 忙碌时间较长",$"记录中的 CPU 忙碌时间为 {row.CpuBusy:0.0} ms。可对比场景复杂度或后台任务的影响。");
        var nearest=samples?.MinBy(p=>Math.Abs(p.At-row.End));
        if(nearest!=null&&Math.Abs(nearest.At-row.End)<=1200){
            var signals=new List<string>();
            if(nearest.Gpu>=95)signals.Add($"GPU {nearest.Gpu:0}%");
            if(nearest.Cpu>=90)signals.Add($"CPU {nearest.Cpu:0}%");
            if(nearest.Disk>=90)signals.Add($"磁盘 {nearest.Disk:0}%");
            if(nearest.Ram>=94)signals.Add($"内存 {nearest.Ram:0}%");
            if(signals.Count>0)return Mark("同期系统负载偏高",string.Join("、",signals)+"。这是整机采样，可关闭后台负载后复测。");
        }
        return Mark("原因未确定","可对比相同场景的第二次运行，观察是否只在首次加载时出现。");
    }
}

internal static class FrameCsv
{
    static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    public static FrameRecording Read(string path){
        using var stream=File.OpenRead(path);
        if(stream.Length>64*1024*1024)throw new InvalidDataException("请选择不超过 64 MB 的帧时间 CSV。");
        using var csv=new TextFieldParser(stream,Encoding.UTF8,true);
        csv.SetDelimiters(",");csv.HasFieldsEnclosedInQuotes=true;
        var header=csv.ReadFields()??throw new InvalidDataException("CSV 文件为空。");
        int Index(params string[] keys)=>Array.FindIndex(header,h=>keys.Contains(h.Trim(),StringComparer.OrdinalIgnoreCase));
        int ms=Index("MsBetweenPresents");
        if(ms<0)ms=Index("FrameTime","CPUFrameTime","FrameTimeMs");
        int clock=Index("CPUStartTime","CPUStartQPCTime");
        if(ms<0&&clock<0)throw new InvalidDataException("找不到帧间隔列。请使用含 MsBetweenPresents、FrameTime 或 CPUStartTime 的 PresentMon CSV。");
        int application=Index("Application"),pid=Index("ProcessID"),chain=Index("SwapChainAddress");
        int present=Index("MsInPresentAPI"),wait=Index("PrevPresentMs"),gpu=Index("MsGPUBusy","GPUBusy"),cpu=Index("MsCPUBusy","CPUBusy");
        var groups=new Dictionary<(string,string,string),Track>();
        int total=0;
        while(!csv.EndOfData){
            if(++total>250000)throw new InvalidDataException("单次最多分析 25 万行帧记录。");
            var cells=csv.ReadFields();
            if(cells==null)continue;
            string Field(int i)=>i>=0&&i<cells.Length?cells[i].Trim():"";
            double? Number(int i)=>double.TryParse(Field(i),NumberStyles.Float,Invariant,out double n)&&double.IsFinite(n)&&n>=0?n:null;
            string name=Path.GetFileName(Field(application));
            var key=(name,Field(pid),Field(chain));
            if(!groups.TryGetValue(key,out var track)){
                if(groups.Count>=4096)throw new InvalidDataException("数据中包含过多交换链，请选择单个进程的记录。");
                groups.Add(key,track=new());
            }
            var at=Number(clock);
            double? delta=ms>=0?Number(ms):at-track.Last;
            var previous=track.Present;
            track.Last=at;track.Present=Number(present);
            if(delta is not (>=0.001 and <=86400000))continue;
            track.Time+=delta.Value;
            track.Frames.Add(new(track.Time,delta.Value,Number(wait)??previous,Number(cpu),Number(gpu)));
        }
        var candidates=groups.Where(p=>p.Value.Frames.Any(f=>f.Ms<=2000)).ToArray();
        if(candidates.Length==0)throw new InvalidDataException("文件中没有有效帧间隔。");
        var games=candidates.Where(p=>!GameDetection.IsOverlay(p.Key.Item1)).ToArray();
        var best=(games.Length>0?games:candidates).MaxBy(p=>p.Value.Frames.Count(f=>f.Ms<=2000));
        bool skipped=games.Length>0&&games.Length<candidates.Length;
        var label=best.Key.Item1.Length==0?Path.GetFileName(path):best.Key.Item1;
        if(int.TryParse(best.Key.Item2,out var id))label+=" · "+id;
        return new(label,"CSV",best.Value.Frames.ToArray(),
            (skipped?"已排除插帧、监控或悬浮窗进程。":"")+
            (games.Length==0?"仅找到辅助工具的帧记录，请确认导出的游戏进程。":"")+
            (groups.Count>1?"已选择有效帧间隔最多的候选进程与交换链。":"")+
            (ms<0?"按 CPU 帧起始时间差计算。":"按 "+header[ms].Trim()+" 计算。"));
    }
    sealed class Track{
        internal double Time;
        internal double? Last,Present;
        internal List<Frame> Frames=new();
    }
    public static void Save(string path,Frame[] rows){
        using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        using var writer=new StreamWriter(file,new UTF8Encoding(true));
        writer.WriteLine("ElapsedMs,MsBetweenPresents,PrevPresentMs,MsCPUBusy,MsGPUBusy");
        static string N(double? n)=>n?.ToString("0.######",Invariant)??"";
        double begin=rows[0].End-rows[0].Ms;
        foreach(var f in rows)writer.WriteLine(string.Join(",",N(f.End-begin),N(f.Ms),N(f.Present),N(f.CpuBusy),N(f.GpuBusy)));
    }
}
