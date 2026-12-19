using System;
using System.Windows;
using Forms=System.Windows.Forms;
using Icon=System.Drawing.Icon;

namespace Orbit;

internal sealed partial class Shell
{
    Forms.NotifyIcon? tray;
    bool quitting;
    internal void ShowExisting(){
        if(!quitting&&!closing.IsCancellationRequested)RestoreFromTray();
    }
    void SetCloseAction(string action){
        if(action is not ("ask" or "tray" or "exit"))throw new ArgumentException("无效的关闭选项。");
        var next=prefs with{CloseAction=action};
        next.Save(optionsFile);
        prefs=next;Emit("prefs",prefs);
    }
    void RequestClose(){
        if(quitting||closing.IsCancellationRequested)return;
        if(prefs.CloseAction=="tray")MinimizeToTray();
        else if(prefs.CloseAction=="exit")ExitApplication();
        else{RestoreFromTray();Emit("confirmClose",true);}
    }
    void MinimizeToTray(){
        if(tray==null){
            using var stream=typeof(Shell).Assembly.GetManifestResourceStream("web/orbit.ico")!;
            var menu=new Forms.ContextMenuStrip();
            menu.ShowImageMargin=false;
            menu.Items.Add("打开 ORBIT",null,(_,_)=>RestoreFromTray());
            menu.Items.Add("退出应用",null,(_,_)=>ExitApplication());
            tray=new Forms.NotifyIcon{Icon=new Icon(stream,32,32),Text="ORBIT · 桌面助手",ContextMenuStrip=menu};
            tray.MouseClick+=(_,args)=>{if(args.Button==Forms.MouseButtons.Left)RestoreFromTray();};
        }
        tray.Visible=true;
        Hide();
    }
    void RestoreFromTray(){
        if(!IsVisible)Show();
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        if(tray!=null)tray.Visible=false;
        if(!test)Activate();
    }
    void ExitApplication(){
        if(operation!=null){
            RestoreFromTray();Emit("notice","请等待任务完成，或先取消任务。");return;
        }
        quitting=true;
        Close();
    }
    void DisposeTray(){
        if(tray==null)return;
        tray.Visible=false;tray.ContextMenuStrip?.Dispose();tray.Icon?.Dispose();tray.Dispose();tray=null;
    }
}
