using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace Orbit;

internal sealed class FrameCapture:IDisposable
{
    internal static readonly Guid Dxgi=new("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9");
    internal static readonly Guid D3D9=new("783aca0a-790e-4d7f-8451-aa850511c6b9");
    readonly record struct Start(ulong Chain,double Time,int Id);
    readonly Dictionary<(int Thread,bool Legacy),Start> pending=new();
    readonly Dictionary<(bool Legacy,ulong Chain),Stream> streams=new();
    readonly byte[] payload=new byte[12];
    readonly TraceEventSession session;
    readonly object lifetime=new();
    readonly Task reader;
    readonly int pid;
    readonly string name;
    int lost;
    bool closed;
    sealed class Stream{
        public readonly Queue<Frame> Frames=new();
        public double Last,Wait;
    }
    public bool Finished=>reader.IsCompleted;
    public int Lost=>lost;
    long presents;
    internal long Presents=>Interlocked.Read(ref presents);
    public FrameCapture(int processId,string target){
        pid=processId;name=target;
        session=new TraceEventSession("ORBIT-FPS-"+Environment.ProcessId+"-"+Guid.NewGuid().ToString("N")){StopOnDispose=true,BufferSizeMB=8};
        try{
            // 仅启用所选 PID 的 Present 起止事件。回调中再次校验进程与事件来源。
            var source=session.Source;
            source.AllEvents+=Receive;
            session.EnableProvider(Dxgi,TraceEventLevel.Verbose,2,new TraceEventProviderOptions{ProcessIDFilter=[pid],EventIDsToEnable=[42,43,55,56]});
            session.EnableProvider(D3D9,TraceEventLevel.Verbose,2,new TraceEventProviderOptions{ProcessIDFilter=[pid],EventIDsToEnable=[1,2]});
            reader=Task.Factory.StartNew(()=>source.Process(),CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        }catch(Exception ex){
            session.Dispose();
            if(ex is UnauthorizedAccessException or Win32Exception{NativeErrorCode:5}||ex.HResult==unchecked((int)0x80070005))
                throw new UnauthorizedAccessException("Windows 未授予性能跟踪权限。可以用管理员身份启动 ORBIT，或导入 PresentMon CSV。",ex);
            throw;
        }
    }
    void Receive(TraceEvent item){
        if(item.ProcessID!=pid)return;
        bool legacy=item.ProviderGuid==D3D9;
        if(!legacy&&item.ProviderGuid!=Dxgi)return;
        int id=(int)item.ID;
        bool begin=legacy?id==1:id is 42 or 55;
        if(!begin&&!(legacy?id==2:id is 43 or 56))return;
        int size=item.PointerSize;
        int length=begin?size+4:4;
        if(size is not (4 or 8)||item.EventDataLength<length)return;
        item.EventData(payload,0,0,length);
        double time=(item.TimeStamp.ToUniversalTime().Ticks-DateTime.UnixEpoch.Ticks)/10000d;
        var key=(item.ThreadID,legacy);
        if(begin){
            pending.Remove(key);
            uint flags=BitConverter.ToUInt32(payload,size);
            if(!legacy&&(flags&1)!=0)return; // DXGI_PRESENT_TEST 只探测可见性。
            ulong chain=size==4?BitConverter.ToUInt32(payload,0):BitConverter.ToUInt64(payload,0);
            if(chain!=0)pending[key]=new(chain,time,id);
            return;
        }
        if(!pending.Remove(key,out var call)||call.Id+1!=id||BitConverter.ToUInt32(payload,0)!=0)return;
        Interlocked.Increment(ref presents);
        lock(streams){
            var streamKey=(legacy,call.Chain);
            if(!streams.TryGetValue(streamKey,out var s)){
                if(streams.Count>=32)streams.Remove(streams.MinBy(x=>x.Value.Last).Key);
                streams.Add(streamKey,s=new Stream());
            }
            if(s.Last>=call.Time)return;
            if(s.Last>0)s.Frames.Enqueue(new(call.Time,call.Time-s.Last,s.Wait));
            s.Last=call.Time;s.Wait=Math.Max(0,time-call.Time);
            while(s.Frames.Count>60000||s.Frames.TryPeek(out var f)&&s.Last-f.End>60000)s.Frames.Dequeue();
        }
    }
    public void Flush(){
        lock(lifetime){
            if(closed)return;
            session.Flush();
            lost=session.EventsLost;
        }
    }
    public FrameRecording Snapshot(){
        lock(streams){
            if(streams.Count==0)return new(name,"DXGI / D3D9",[]);
            double newest=streams.Values.Max(s=>s.Last);
            var active=streams.Where(s=>newest-s.Value.Last<=1600).MaxBy(s=>s.Value.Frames.Count);
            // 加载、退出时可能只剩辅助交换链在提交。短片段不覆盖已有的有效记录。
            if(active.Value.Frames.Count<100&&streams.Count>1){
                var complete=streams.Where(s=>s.Value.Frames.Count>=100).OrderByDescending(s=>s.Value.Last).FirstOrDefault();
                if(complete.Value!=null)active=complete;
            }
            return new(name,active.Key.Legacy?"D3D9":"DXGI",active.Value.Frames.ToArray(),
                streams.Count>1?"已选择近期活跃且记录最多的交换链。":"");
        }
    }
    public void Dispose(){
        lock(lifetime){
            if(closed)return;
            closed=true;
            try{session.Stop(true);reader.Wait(1600);}
            catch(AggregateException){}
            finally{session.Dispose();}
        }
    }
}

internal sealed class GameMeter:IDisposable
{
    internal record Target(string Key,string Name,int Pid);
    readonly Dictionary<string,(Target Item,long Start)> targets=new();
    readonly Queue<Sample> context=new();
    Process? process;
    FrameCapture? capture;
    FrameCapture? polling;
    FrameRecording? recording;
    // 后续自动采集不会立刻抹掉上一次测试或导入的 CSV。
    readonly List<(string Id,string Time,FrameRecording Rows,FrameReport Result)> recent=new();
    public object[] History()=>recent.Select(x=>(object)new{x.Id,x.Time,x.Result.Target,x.Result.Average,x.Result.Low}).ToArray();
    void Remember(){
        if(recording==null||Report is not {Running:false,Count:>0})return;
        recent.Insert(0,(Guid.NewGuid().ToString("N"),DateTime.Now.ToString("HH:mm:ss"),recording,Report));
        if(recent.Count>4)recent.RemoveAt(4);
    }
    public FrameReport Recall(string id){
        if(Running)throw new InvalidOperationException("请先停止采集。");
        var index=recent.FindIndex(x=>x.Id==id);
        if(index<0)throw new InvalidOperationException("该记录已不在最近列表中。");
        var entry=recent[index];recent.RemoveAt(index);
        Remember();recording=entry.Rows;
        return Report=entry.Result;
    }
    public FrameReport? Report {get;private set;}
    public bool Running=>capture!=null;
    public Target[] Targets(){
        targets.Clear();
        foreach(var p in Process.GetProcesses()){
            using(p)try{
                if(p.Id==Environment.ProcessId||p.MainWindowHandle==IntPtr.Zero||p.HasExited||GameDetection.IsOverlay(p.ProcessName))continue;
                var item=new Target(Guid.NewGuid().ToString("N"),p.ProcessName,p.Id);
                targets[item.Key]=(item,p.StartTime.Ticks);
            }catch(Exception e)when(e is Win32Exception or InvalidOperationException or NotSupportedException){}
        }
        return targets.Values.Select(x=>x.Item).OrderBy(t=>t.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
    public GameApp Resolve(string key){
        if(!targets.TryGetValue(key,out var t))throw new InvalidOperationException("请刷新并选择游戏窗口。");
        return new(t.Item.Pid,t.Start,t.Item.Name);
    }
    public FrameReport Start(GameApp app){
        if(Running)throw new InvalidOperationException("请先停止正在进行的采集。");
        var p=Process.GetProcessById(app.Pid);
        try{
            if(p.HasExited||p.StartTime.Ticks!=app.Start||p.ProcessName!=app.Name)throw new InvalidOperationException("窗口已关闭或重新启动，请刷新列表。");
            capture=new FrameCapture(p.Id,app.Name+" · "+p.Id);process=p;
        }catch{p.Dispose();throw;}
        Remember();
        return Update();
    }
    public void Sample(Sample sample){
        context.Enqueue(sample);
        while(context.Count>68)context.Dequeue();
    }
    // 事件刷新和最长 60 秒的帧时间排序放到后台。手动停止或换进程后，旧任务不再回写界面。
    public async Task<FrameReport?> Poll(){
        if(capture is not {} current||polling==current)return null;
        if(process!.HasExited||current.Finished)return Update(true);
        polling=current;
        var samples=context.ToArray();
        try{
            var (set,report)=await Task.Run(()=>{
                current.Flush();
                var set=current.Snapshot();
                return (set,FrameAnalysis.Analyze(set,true,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),current.Lost,samples));
            });
            if(capture!=current)return null;
            recording=set;
            return Report=report;
        }catch(Exception)when(capture!=current){return null;}
        finally{if(polling==current)polling=null;}
    }
    public FrameReport Update(bool stop=false){
        if(capture==null)return Report??throw new InvalidOperationException("尚未开始采集。");
        string end="";
        try{
            if(process!.HasExited){stop=true;end="目标进程已退出。";}
            if(capture.Finished){stop=true;end="图形事件流已结束。";}
            else capture.Flush();
        }catch(Exception){stop=true;end="无法继续读取图形事件，已停止采集。";}
        var current=capture;
        if(stop)Dispose();
        recording=current.Snapshot();
        if(stop)recording=recording with{Note=end+(recording.Frames.Length==0?"未收到有效帧。请确认游戏进程及图形接口。":recording.Note)};
        return Report=FrameAnalysis.Analyze(recording,!stop,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),current.Lost,context.ToArray());
    }
    public FrameReport Import(FrameRecording data){
        if(Running)throw new InvalidOperationException("请先停止采集。");
        Remember();
        recording=data;
        return Report=FrameAnalysis.Analyze(data);
    }
    public Frame[] Export()=>recording?.Frames is {Length:>0} rows?rows:throw new InvalidOperationException("没有可导出的帧记录。");
    public void Dispose(){
        var current=capture;capture=null;
        process?.Dispose();process=null;
        current?.Dispose();
    }
}
