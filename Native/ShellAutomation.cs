using System;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace Orbit;

internal sealed partial class Shell
{
    readonly string optionsFile;
    Preferences prefs;
    readonly DispatcherTimer detectionTick=new(){Interval=TimeSpan.FromMilliseconds(850)};
    readonly GameDetection detector=new();
    GameApp? capturing;
    bool automatic,configured;
    string reason="";

    object GameSettings()=>new{automatic,reason,history=games.History()};
    void EmitGameSettings()=>Emit("gameSettings",GameSettings());
    void Save(Preferences next){
        bool change=prefs.AutoGame!=next.AutoGame;
        prefs=next;
        // 即使在只读配置目录里，关闭监听也必须立即生效。
        Emit("prefs",prefs);
        activities.Configure(prefs,test);
        if(change){
            detector.Reset();reason="";
            if(!prefs.AutoGame){
                detectionTick.Stop();
                if(automatic&&games.Running)PublishFrames(games.Update(true));
            }else if(!test)detectionTick.Start();
            EmitGameSettings();
        }
        RefreshDesktop();
        try{prefs.Save(optionsFile);}
        catch(Exception){Emit("notice","偏好已生效，无法写入本机，下次启动将恢复原设置。");}
    }
    bool UserFloat(bool on){
        if(!on&&island==null)Float(false);
        Save(prefs with{Desktop=on});
        return island!=null;
    }
    void RefreshDesktop(){
        if(!configured||closing.IsCancellationRequested)return;
        // 活动只影响当前岛的内容，不改变桌面悬浮偏好。
        bool want=prefs.Desktop;
        if(want==(island!=null))return;
        try{Float(want);}
        catch(Exception e){prefs=prefs with{Desktop=false};Emit("prefs",prefs);Emit("notice","桌面灵动岛暂不可用。"+e.Message);}
    }
    void Rule(string action,string key){
        string name;
        if(action=="frameReset"){
            name=prefs.Include.Concat(prefs.Exclude).FirstOrDefault(n=>n==key)??throw new InvalidOperationException("该规则已移除。");
        }else name=key=="active"&&capturing!=null?capturing.Name:games.Resolve(key).Name;
        var rule=action=="frameAllow"?1:action=="frameDeny"?-1:0;
        Save(prefs.Rule(name,rule));
        detector.Reset();reason="";
        if(rule<0&&automatic&&capturing?.Name==name&&games.Running)PublishFrames(games.Update(true));
        EmitGameSettings();
    }
    void DetectGame(){
        if(!ready||!prefs.AutoGame||inDialog||closing.IsCancellationRequested)return;
        // 部分启动器也在游戏目录中；在收到第一帧之前允许真正的游戏窗口接替它。
        if(games.Running&&(!automatic||games.Report?.Count>0))return;
        var app=GameDetection.Foreground(prefs);
        TryAutomatic(app==capturing?null:app);
    }
    void TryAutomatic(GameApp? app){
        if(detector.Observe(app) is not {} candidate)return;
        try{
            if(automatic&&games.Running)PublishFrames(games.Update(true));
            StartGame(candidate,true);
        }
        catch(Exception e){
            detector.Suppress(candidate);
            reason="识别到 "+candidate.Name+"，未能开始采集。"+e.Message;
            EmitGameSettings();Emit("notice",reason);
        }
    }
    void StartGame(GameApp app,bool detected){
        var report=games.Start(app);
        capturing=app;automatic=detected;reason="";
        EmitGameSettings();PublishFrames(report);
        if(games.Running)frameTick.Start();
    }
    void CaptureError(Exception error){
        frameTick.Stop();
        try{games.Dispose();}catch(Exception){}
        reason="帧率采集已停止。"+error.Message;
        if(games.Report is {} report)PublishFrames(report with{Running=false,Fresh=false,Current=null,Note=reason});
        Emit("notice",reason);
    }
}
