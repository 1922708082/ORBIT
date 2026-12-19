using System;
using System.Security.Principal;
using System.Threading;
using System.Windows.Threading;

namespace Orbit;

// 同一用户的同一 Windows 会话只有一个主窗口。第二次启动仅发送“显示”信号。
internal sealed class SingleInstance:IDisposable
{
    readonly Mutex guard;
    readonly EventWaitHandle show;
    readonly bool owner;
    RegisteredWaitHandle? listener;
    public bool First=>owner;
    public SingleInstance(string scope="Desktop",bool restarting=false){
        var name=@"Local\ORBIT."+WindowsIdentity.GetCurrent().User!.Value+"."+scope;
        guard=new Mutex(false,name+".Owner");
        show=new EventWaitHandle(false,EventResetMode.AutoReset,name+".Show");
        try{owner=guard.WaitOne(restarting?15000:0);}catch(AbandonedMutexException){owner=true;}
        if(!owner)show.Set();
    }
    public void Listen(Dispatcher ui,Action activate){
        listener=ThreadPool.RegisterWaitForSingleObject(show,(_,_)=>{
            if(!ui.HasShutdownStarted)ui.InvokeAsync(activate);
        },null,Timeout.Infinite,false);
    }
    public void Dispose(){
        listener?.Unregister(null);
        if(owner)guard.ReleaseMutex();
        show.Dispose();guard.Dispose();
    }
}

