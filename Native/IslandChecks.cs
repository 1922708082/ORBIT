using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Orbit;

// 直接渲染桌面岛用到的 WPF 控件，逐帧检查中途转向和静止位置，不操作外部播放器。
internal static class IslandChecks
{
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]
    static extern nint ReadStyle(nint hwnd,int index);
    [DllImport("user32.dll",EntryPoint="SendMessageW")]
    static extern nint Message(nint hwnd,uint message,nint w,nint l);
    // 只观察本进程。先让岛独立动起来，再用同一采集器验证能收到自建渲染器的真实提交。
    public static async Task Overlay(string dir){
        using var capture=new FrameCapture(Environment.ProcessId,"自建浮层自检");
        var overlay=new Island(_=>{},(_,_)=>{},_=>{}){Left=-20000,Top=-20000};
        try{
            overlay.Show();
            var handle=new WindowInteropHelper(overlay).Handle;
            var style=ReadStyle(handle,-20);
            bool tool=(style&0x80)!=0&&(style&0x40000)==0&&string.IsNullOrEmpty(overlay.Title);
            bool inactive=(style&0x08000000)!=0&&Message(handle,0x21,handle,0x02010001)==3&&!overlay.IsActive;
            bool software=HwndSource.FromHwnd(handle)!.CompositionTarget.RenderMode==RenderMode.SoftwareOnly;
            var scene=(IslandScene)overlay.Content;
            var song=new TrackInfo("流星","ORBIT",true,true,true,true,11,120,null,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Lyric:new("月光和星星","萤火",10,16));
            overlay.Update(new(null,null,true,song));
            await Task.Delay(390);
            overlay.Update(new(new(600,521,false),null,true,song));
            overlay.OpenTimer();
            await Task.Delay(650);
            var drawn=scene.RenderCount;
            capture.Flush();await Task.Delay(350);
            long islandPresents=capture.Presents;
            overlay.Close();
            FrameChecks.Render();capture.Flush();await Task.Delay(450);
            capture.Dispose();
            long control=capture.Presents-islandPresents;
            File.WriteAllText(Path.Combine(dir,"overlay.json"),JsonSerializer.Serialize(new{tool,inactive,software,drawn,islandPresents,control,capture.Lost}));
            if(!tool||!inactive||!software||drawn<2||islandPresents!=0||control<148||capture.Lost>0)
                throw new Exception("浮层样式、焦点或图形提交检查异常，详见 overlay.json");
        }finally{if(overlay.IsVisible)overlay.Close();}
    }
    // 固定时间步，仅计入 UI 线程的控件更新、布局和绘制命令，不含显示器刷新和截图。
    public static void Benchmark(string dir){
        Directory.CreateDirectory(dir);
        var scene=new IslandScene{Expanded=true};
        var size=new Size(IslandScene.Span,IslandScene.Depth);
        var song=new TrackInfo("星环","ORBIT",true,true,true,true,10,180,null,
            Lyric:new("把清晨的第一缕微光留给远方的星星","暮色航行",10,17),CanSeek:true);
        scene.SetState(new(null,null,true,song));
        scene.Measure(size);scene.Arrange(new Rect(size));
        const int hz=120,steps=hz*6;
        object Measure(bool toggle){
            scene.Expanded=true;
            for(int i=0;i<hz;i++){scene.Advance(1d/hz);scene.UpdateLayout();}
            var times=new double[steps];
            var before=scene.RenderCount;
            var bytes=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<steps;i++){
                var start=Stopwatch.GetTimestamp();
                if(toggle&&i%36==0){scene.Expanded=!scene.Expanded;scene.Advance(0);}
                if(i%30==0){
                    scene.SetState(scene.State with{Track=song with{Position=10+i/(double)hz}});
                    scene.Advance(0);
                }
                scene.Advance(1d/hz);
                scene.UpdateLayout();
                times[i]=Stopwatch.GetElapsedTime(start).TotalMicroseconds;
            }
            long allocated=GC.GetAllocatedBytesForCurrentThread()-bytes;
            Array.Sort(times);
            return new{steps,redraws=scene.RenderCount-before,allocated,medianUs=times[steps/2],p95Us=times[steps*95/100]};
        }
        Measure(true);
        var result=new{lyrics=Measure(false),reversals=Measure(true)};
        File.WriteAllText(Path.Combine(dir,"island-cost.json"),JsonSerializer.Serialize(result));
    }
    public static void Run(string dir,bool frames){
        Directory.CreateDirectory(dir);
        long time=0;
        using var clock=new Activities(()=>time);
        bool done=false;clock.Notified+=_=>done=true;
        clock.Focus("1");time+=5123;clock.Focus("toggle");
        time+=8500;clock.RefreshTime();
        if(clock.State.Focus?.Left!=55||clock.State.Focus.Paused==false)throw new InvalidOperationException("暂停误差");
        clock.Focus("toggle");time+=54877;clock.RefreshTime();
        if(!done||clock.State.Focus!=null)throw new InvalidOperationException("倒计时未结束");
        var v=new IslandScene();
        var size=new Size(IslandScene.Span,IslandScene.Depth);
        v.Measure(size);v.Arrange(new Rect(size));
        var output=Path.Combine(dir,"frames");
        if(frames)Directory.CreateDirectory(output);
        int frame=0;
        void Save(string path) {
            var bmp=new RenderTargetBitmap((int)size.Width*2,(int)size.Height*2,192,192,PixelFormats.Pbgra32);
            bmp.Render(v);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
            using var stream=File.Create(path);enc.Save(stream);
        }
        void Step(int count){
            for(int i=0;i<count*2;i++){
                v.Advance(1d/60);v.UpdateLayout();
                if(frames)Save(Path.Combine(output,(frame++).ToString("D4")+".png"));
            }
        }
        void Shot(string name)=>Save(Path.Combine(dir,name+".png"));
        Step(21);Shot("compact");
        v.Expanded=true;Step(16);
        if(v.Expanded||v.W.Value!=116||v.Hit(new Point(187,26))!="")throw new Exception("空闲岛不应展开或有按钮");
        v.SetState(LiveState.Empty with{WindowsFocus=true});Step(18);Shot("system-focus");
        v.SetState(new(new(1500,1500,false),null,false,null));Step(20);Shot("timer-start");
        v.Expanded=true;Step(4);
        if(v.W.Value<180||v.W.Value>=312)throw new Exception("展开过程未通过");
        Step(31);Shot("island");
        if(v.H.Value!=86||v.Hit(new Point(248,51))!="toggle")throw new Exception("展开热区异常");
        v.SetState(new(new(1500,1499,false),null,false,null));Step(24);Shot("timer");
        v.Expanded=false;v.Chosen=null;Step(21);
        v.Message=new("check","性能快照已保存","60 个采样点 · 可在性能中心回放");
        Step(31);Shot("notice");
        if(v.Hit(new Point(320,27))!="timer")throw new Exception("通知旁的专注活动不可点击");
        v.Message=null;v.SetState(v.State with {Focus=new(1500,1498,false)});Step(14);
        v.Dragging=true;Step(21);Shot("drop");
        v.Dragging=false;
        for(int i=0;i<32;i++){v.SetState(v.State with {Work=new WorkStatus("zip",i,32)});Step(1);}
        Shot("split");
        v.SetState(v.State with{Work=null});v.Message=new("check","ZIP 压缩完成","已打包 3 个文件");Step(25);
        v.Message=null;v.SetState(LiveState.Empty);Step(23);
        // 用项目自己的星球图测试播放器封面，不读取外部播放器。
        using var resource=typeof(IslandChecks).Assembly.GetManifestResourceStream("web/orbit.png")!;
        var planet=new PngBitmapDecoder(resource,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
        var square=new CroppedBitmap(planet,new Int32Rect(1880,0,480,480));
        var cover=new JpegBitmapEncoder{QualityLevel=90};cover.Frames.Add(BitmapFrame.Create(square));
        using var data=new MemoryStream();cover.Save(data);
        var track=new TrackInfo("暮色航行","ORBIT · 测试曲目",true,true,true,true,87,223,
            "data:image/jpeg;base64,"+Convert.ToBase64String(data.ToArray()),CanSeek:true,Token:17);
        v.SetState(new(null,null,true,track));Step(23);Shot("playing");
        v.Expanded=true;Step(38);Shot("media");
        v.Expanded=false;Step(18);
        var words=LyricSheet.Parse("[00:85.00]无效时间\n[01:25.00]在星环的背面等日出\n[01:30.00]把夜色折成一张地图\n[01:33.99]等一道光落在肩上")!;
        void Sing(int count){
            for(int i=0;i<count;i++){
                double position=track.Position+i/30d;
                v.SetState(new(null,null,true,track with{Position=position,Lyric=words.Cue(position,223,0)}));
                Step(1);
            }
            track=track with{Position=track.Position+count/30d};
        }
        Sing(27);Shot("lyric-small");
        v.Expanded=true;Sing(37);Shot("lyrics");
        if(v.H.Value!=186||v.Hit(new Point(316,161))!="lyrics")throw new Exception("歌词面板热区异常");
        Sing(62);
        if(v.Hit(new Point(187,131))!="seek"||Math.Abs(v.Fraction(new Point(187,131))-.5)>.001)
            throw new Exception("桌面进度条命中或比例异常");
        v.Scrub=.7;Step(10);Shot("scrubbing");v.Scrub=null;
        v.Expanded=false;Sing(27);
        var beforePause=v.State;
        v.SetState(beforePause with{Track=beforePause.Track! with{Playing=false}});
        Step(26);Shot("paused");
        if(!v.HasActivity||v.W.Value!=250||v.Hit(new Point(290,26))!="media")throw new Exception("音乐暂停后没有保留播放键");
        v.SetState(beforePause);Step(18);
        v.SetState(v.State with{Clock=new(720,714,false,true)});
        Step(18);v.Expanded=true;Step(23);Shot("windows-timer");
        if(v.Hit(new Point(270,50))!="openClock")throw new Exception("系统时钟入口丢失");
        v.Expanded=false;v.SetState(beforePause);Step(19);
        v.SetState(v.State with{Focus=new(300,298,false)});Step(24);Shot("dual");
        if(v.Hit(new Point(257,27))!="music")throw new Exception("次要活动热区异常");
        v.SetState(v.State with{Focus=null});Step(18);
        v.Expanded=false;Step(26);
        var frameset=new Frame[240];
        for(int i=0;i<frameset.Length;i++)frameset[i]=new Frame(i*8.333,8.333);
        v.Game=FrameAnalysis.Analyze(new("自检","DXGI",frameset),true,2000);
        Step(23);Shot("fps-music");
        if(v.W.Value!=119||v.Bubble.Value!=1)throw new Exception("游戏未优先上岛");
        v.SetState(LiveState.Empty);Step(22);Shot("fps-small");v.Expanded=true;Step(30);Shot("fps-panel");
        if(v.Hit(new Point(259,89))!="game"||v.Hit(new Point(130,89))!="frameStop")throw new Exception("游戏帧率岛操作区异常");
        v.SetState(new(null,null,true,track));v.Game=null;v.Expanded=false;Step(24);
        if(v.W.Value!=142)throw new Exception("退出游戏后未恢复音乐");
        v.SetState(LiveState.Empty);Step(24);
        frames=false;
        v.SetState(new(new(300,234,false),null,false,null));Step(24);
        v.Expanded=true;Step(2);
        double before=v.W.Value;v.Expanded=false;v.Advance(0);
        if(v.W.Value!=before)throw new Exception("转向时轮廓发生跳变");
        v.Advance(.001);if(v.W.Value<=before)throw new Exception("转向时丢失速度");
        Step(2);v.Expanded=true;Step(3);v.Expanded=false;Step(30);
        if(Math.Abs(v.W.Value-134)>.15||Math.Abs(v.H.Value-37)>.15)throw new Exception("快速收放未复位");
        v.Motion=false;v.Expanded=true;v.Advance(.001);
        if(v.H.Value!=86)throw new Exception("减少动画设置无效");
        v.SetState(LiveState.Empty);v.Advance(0);
        if(v.Expanded||v.W.Value!=IslandScene.RestWidth||v.H.Value!=IslandScene.RestHeight)throw new Exception("未恢复纯净岛");
        AutomationChecks.Run(dir);
    }
}
