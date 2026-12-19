using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Media;
using Windows.Media.Control;
using Windows.Media.Playback;

namespace Orbit;

internal static class AutomationChecks
{
    // 用自己的无音频系统媒体会话验证系统通知、时间线和本地歌词，不发送任何播放控制命令。
    internal static async Task Media(string dir){
        var manager=await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        if(manager.GetSessions().Any(x=>x.GetPlaybackInfo()?.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing))
            throw new InvalidOperationException("有播放器正在播放，跳过系统媒体自检。");
        string title="ORBIT-自检-"+Guid.NewGuid().ToString("N")[..6];
        var file=Path.Combine(dir,title+".lrc");
        File.WriteAllText(file,"[00:00.00]晨光\n[00:30.00]星辰\n[00:50.00]夜空");
        using var active=new Activities();
        var prefs=new Preferences{Folder=dir,Online=false,ReadClock=false};
        active.Configure(prefs);
        await Task.Delay(300);
        using var player=new MediaPlayer();
        player.CommandManager.IsEnabled=false;
        var smtc=player.SystemMediaTransportControls;
        smtc.IsEnabled=true;
        smtc.IsPauseEnabled=smtc.IsPlayEnabled=true;
        void Signal(string song,int pos,bool play){
            var display=smtc.DisplayUpdater;
            display.Type=MediaPlaybackType.Music;
            display.MusicProperties.Title=song;display.MusicProperties.Artist="ORBIT";
            display.Update();
            smtc.PlaybackStatus=play?MediaPlaybackStatus.Playing:MediaPlaybackStatus.Paused;
            var end=TimeSpan.FromSeconds(120);
            smtc.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties{
                StartTime=TimeSpan.Zero,EndTime=end,MinSeekTime=TimeSpan.Zero,MaxSeekTime=end,Position=TimeSpan.FromSeconds(pos)});
        }
        async Task Wait(Func<TrackInfo?,bool> ok,string label){
            for(int i=0;i<65;i++){
                if(ok(active.State.Track))return;
                await Task.Delay(100);
            }
            throw new Exception("系统会话自检未通过 "+label);
        }
        try{
            Signal(title,12,true);
            await Wait(t=>t?.Title==title&&t.Playing&&t.Lyric?.Text=="晨光","自动开始和本地歌词");
            Signal(title,38,false);
            await Wait(t=>t?.Title==title&&!t.Playing&&t.Lyric?.Text=="星辰","暂停并拖动时间");
            Signal(title,56,true);
            await Wait(t=>t?.Title==title&&t.Playing&&t.Lyric?.Text=="夜空","恢复播放");
            Signal(title+"-下一首",0,true);
            await Wait(t=>t?.Title==title+"-下一首"&&t.Lyric==null,"换歌清除");
            active.Configure(prefs with{Media=false});
            await Wait(t=>t==null,"关闭识别");
            File.WriteAllText(Path.Combine(dir,"passed.json"),JsonSerializer.Serialize(new{
                automatic=true,lyrics=true,pause=true,seek=true,resume=true,changed=true,disabled=true
            }));
        }finally{
            smtc.PlaybackStatus=MediaPlaybackStatus.Closed;
            smtc.IsEnabled=false;
        }
    }
    public static async Task Sources(string dir,bool cloudOnly){
        var cases=new[]{
            (LyricSources.QQ,"稻香","周杰伦",223),
            (LyricSources.Cloud,"起风了","买辣椒也用券",326),
            (LyricSources.Kugou,"稻香","周杰伦",223),
            (LyricSources.Library,"I Want to Live","Borislav Slavov",233)
        };
        var results=new System.Collections.Generic.Dictionary<string,string>();
        foreach(var (source,title,artist,duration) in cases){
            if(cloudOnly&&source!=LyricSources.Cloud)continue;
            try{
                var t=new TrackInfo(title,artist,true,true,true,true,0,duration,null);
                var sheet=await LyricSources.Fetch(source,t,default);
                results[source]=sheet==null?"未命中":"已匹配";
            }catch(Exception e){results[source]=e.GetType().Name;}
        }
        File.WriteAllText(Path.Combine(dir,cloudOnly?"cloud-sample.json":"sources.json"),JsonSerializer.Serialize(results));
        if(results.Any(e=>e.Value!="已匹配"))throw new Exception("部分渠道未通过验证。");
    }
    public static void Run(string dir){
        static void Assert(bool ok,string title){if(!ok)throw new InvalidOperationException(title);}
        var options=new Preferences{Online=false};
        var example=options.Rule("MyGame",1).Rule("cs2",-1) with{Media=false,Offset=-400};
        string file=Path.Combine(dir,"preferences-test.json");
        example.Save(file);
        var saved=Preferences.Load(file);
        foreach(var action in new[]{"exit","tray","ask","invalid"}){
            (saved with{CloseAction=action}).Save(file);
            Assert(Preferences.Load(file).CloseAction==(action=="invalid"?"ask":action),"关闭偏好未保存或异常值未复位");
        }
        Assert(saved.Offset==-400&&!saved.Media&&!saved.Online&&saved.AutoGame,"自定义选项未保留");
        File.WriteAllText(file,"{\"Desktop\":true,\"Media\":true,\"Online\":true}");
        var migrated=Preferences.Load(file);
        Assert(!migrated.Desktop&&migrated.Online,"旧版误开的悬浮未重置");
        (migrated with{Desktop=true,Online=false}).Save(file);
        var chosen=Preferences.Load(file);
        Assert(chosen.Desktop&&!chosen.Online,"用户设置未保留");
        Assert(WindowsClock.Seconds("11 分钟 57 秒")==717&&WindowsClock.Seconds("01:30:00")==5400&&
            WindowsClock.Seconds("1 hour 2 minutes 3 seconds")==3723,"系统计时器格式识别失败");
        Assert(GameDetection.Match("cs2","","",options)&&!GameDetection.Match("CS2","","",saved),"忽略规则异常");
        Assert(GameDetection.Match("mygame","","",saved)&&!GameDetection.Match("mygame","","",saved.Rule("MyGame",0)),"自定义游戏异常");
        Assert(!GameDetection.Match("chrome","UnityWndClass","",options)&&!GameDetection.Match("gameLauncher","",@"D:\Steam\steamapps\common\launcher.exe",options),"浏览器或启动器误识别");
        Assert(GameDetection.Match("example","UnityWndClass","",options)&&GameDetection.Match("example","",@"D:\Steam\steamapps\common\demo\play.exe",options),"游戏规则异常");
        foreach(var helper in new[]{"LosslessScaling","LosslessScaling.exe","NVIDIA Overlay","FrameView","ORBIT","RTSS"})
            Assert(!GameDetection.Match(helper,"UnityWndClass",@"D:\Steam\steamapps\common\Lossless Scaling\tool.exe",options),"监控或插帧进程被识别为游戏");
        var detect=new GameDetection();
        var game=new GameApp(123,1000,"game");
        Assert(detect.Observe(game)==null&&detect.Observe(game)==game,"识别没有去抖");
        detect.Suppress(game);
        Assert(detect.Observe(game)==null&&detect.Observe(game)==null,"手动停止后重复采集");
        var restarted=game with{Start=2000};
        Assert(detect.Observe(restarted)==null&&detect.Observe(restarted)==restarted,"复用 PID 后未重新识别");
        Assert(SystemMedia.Rank(true,MediaPlaybackType.Music,false)>SystemMedia.Rank(false,MediaPlaybackType.Music,true)
            &&SystemMedia.Rank(true,MediaPlaybackType.Video,true)<0,"播放状态优先级异常");
        var t=new TrackInfo("听见微光","ORBIT",true,true,true,true,10,100,null,1000,1.5);
        Assert(LyricSources.Score(t with{Title="起风了",Artist="买辣椒也用券",Duration=326},
            "起风了","冯沁苑(买辣椒也用券)",325.868)>0,"网易云歌手别名没有命中");
        Assert(LyricSources.Score(t with{Title="听见微光（影视剧插曲）",Artist="ORBIT / 合唱"},
            "听见微光","ORBIT",101)>0&&LyricSources.Score(t,"听见微光 (Live)","ORBIT",101)<0,
            "版本和合作歌手校验失败");
        Assert(t.At(2000)==11.5&&(t with{Playing=false}).At(2000)==10,"倍速或暂停时钟异常");
        t=t with{ObservedAt=0}; // 固定自检时间，避免与实际系统时钟混用。
        var song="[offset:200]\n[00:01.20][00:09.2]重复句\n[00:04.200]第二行\n[00:08.2]\n[00:11]尾声";
        var folder=Directory.CreateDirectory(Path.Combine(dir,"LyricTest")).FullName;
        File.WriteAllText(Path.Combine(folder,"ORBIT - 听见微光.lrc"),song);
        var lines=Lyrics.Local(t,folder)!;
        Assert(lines.Cue(0,100,0).Text==""&&lines.Cue(1,100,0).Next=="第二行"&&lines.Cue(4,100,0).Text=="第二行"&&
            lines.Cue(8.5,100,0).Text==""&&lines.Cue(8.5,100,600).Text=="重复句"&&lines.Cue(11,100,0).Text=="尾声","多时间戳、空行、校准或拖动异常");
        var json=JsonSerializer.Serialize(new[]{
            new{trackName=t.Title,artistName=t.Artist,duration=130,syncedLyrics="[00:01]错误版本"},
            new{trackName=t.Title,artistName="另一个人",duration=100,syncedLyrics="[00:01]另一首"},
            new{trackName=t.Title,artistName=t.Artist,duration=101,syncedLyrics=song}});
        Assert(LyricSources.Choose(json,t)?.Cue(9,100,0).Text=="重复句"&&LyricSources.Choose(json,t with{Duration=200})==null,"在线歌词候选校验异常");
        using var lyrics=new Lyrics();
        TrackInfo? last=null;
        lyrics.Changed+=(track,_)=>last=track;
        lyrics.Configure(new(){Folder=folder,Online=false});
        lyrics.Update(t);lyrics.Attach(t,lines);
        Assert(last?.Lyric?.Text=="重复句","导入歌词未联动");
        lyrics.Update(t with{Position=5,Playing=false});
        Assert(last?.Lyric?.Text=="第二行","暂停或拖动时没有正确切换歌词");
        Assert((LiveState.Empty with{Track=last}).Active,"暂停后活动消失");
        lyrics.Update(t with{Title="下一首",Playing=false});
        Assert(last?.Lyric==null,"切换歌曲后保留了旧歌词");
        using var meter=new GameMeter();
        for(int i=0;i<8;i++)meter.Import(new("片段"+i,"CSV",[new(1,10+i)]));
        var history=meter.History();
        Assert(history.Length==4,"最近记录上限异常");
        var previous=JsonSerializer.SerializeToElement(history[0]).GetProperty("Id").GetString()!;
        Assert(meter.Recall(previous).Target=="片段6"&&meter.Export().Single().Ms==16,"切换记录后导出不匹配");
    }
}

internal sealed partial class Shell
{
    // 在另一个进程里运行自己的隐藏 D3D11 渲染器。仅前台候选由测试注入，采集、退出与复位走正式逻辑。
    async Task CheckAutoGame(){
        var info=new ProcessStartInfo(Environment.ProcessPath!,"--render-probe"){
            UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
        using var child=Process.Start(info)!;
        var app=new GameApp(child.Id,child.StartTime.Ticks,child.ProcessName);
        activities.Focus("12");
        TryAutomatic(app);TryAutomatic(app);
        bool shown=false;
        for(int i=0;i<150;i++){
            await Task.Delay(100);
            if(island!=null)throw new Exception("关闭桌面岛时不应自动浮出");
            if(games.Report?.Current>0&&automatic&&await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('#dock').dataset.face==='game'")=="true")shown=true;
            if(child.HasExited&&!games.Running)break;
        }
        var result=games.Report;
        bool restored=false;
        for(int i=0;i<15&&!restored;i++){
            await Task.Delay(80);
            restored=await web.CoreWebView2.ExecuteScriptAsync("document.querySelector('#dock').dataset.face==='timer'")=="true";
        }
        File.WriteAllText(Path.Combine(checkDir,"auto-game.json"),JsonSerializer.Serialize(new{
            shown,restored,desktopOff=island==null,focus=activities.State.Focus!=null,result?.Count,result?.Lost,result?.Running,reason
        },Json));
        if(!child.HasExited||child.ExitCode!=0||!shown||!restored||games.Running||island!=null||result?.Count<80||activities.State.Focus==null)
            throw new Exception("自动帧率联动或出岛复位失败。"+reason);
        activities.Focus("stop");
    }
}
