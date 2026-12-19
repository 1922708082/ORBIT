using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Media;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace Orbit;

internal static class Program
{
    [STAThread] public static int Main(string[] args)
    {
        bool test=args.Contains("--smoke-test");
        if(args.Contains("--check-update")){
            var dir=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"update-check")).FullName;
            try{UpdateChecks.Run(dir,args.Contains("--online")).GetAwaiter().GetResult();return 0;}
            catch(Exception ex){File.WriteAllText(Path.Combine(dir,"failure.txt"),ex.ToString());return 2;}
        }
        var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
        if(args.Contains("--check-overlay")){
            var dir=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"check")).FullName;
            app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            app.Dispatcher.InvokeAsync(async ()=>{
                try{await IslandChecks.Overlay(dir);app.Shutdown(0);}
                catch(Exception ex){File.WriteAllText(Path.Combine(dir,"failure.txt"),ex.ToString());app.Shutdown(2);}
            });
            return app.Run();
        }
        if(args.Contains("--check-sources")){
            var dir=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"media-check")).FullName;
            try{Task.Run(()=>AutomationChecks.Sources(dir,args.Contains("--cloud-only"))).GetAwaiter().GetResult();return 0;}catch(Exception){return 2;}
        }
        if(args.Contains("--check-clock")){
            var dir=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"clock-check")).FullName;
            var result=Task.Run(WindowsClock.Inspect).GetAwaiter().GetResult();
            File.WriteAllText(Path.Combine(dir,"read.json"),JsonSerializer.Serialize(new{result.Found,result.State}));
            return result.Found?0:2;
        }
        if(args.Contains("--check-media")){
            var dir=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"media-check")).FullName;
            app.Dispatcher.InvokeAsync(async ()=>{
                try{await AutomationChecks.Media(dir);app.Shutdown(0);}
                catch(Exception ex){File.WriteAllText(Path.Combine(dir,"failure.txt"),ex.ToString());app.Shutdown(2);}
            });
            return app.Run();
        }
        if(args.Contains("--render-probe")){
            try{Thread.Sleep(1300);FrameChecks.Render();Thread.Sleep(750);return 0;}
            catch(Exception){return 2;}
        }
        if(args.Contains("--check-frames")){
            var dir=Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory,"frame-check")).FullName;
            try{FrameChecks.Run(dir,args.Contains("--dxgi-test"));return 0;}
            catch(Exception ex){File.WriteAllText(Path.Combine(dir,"failure.txt"),ex.ToString());return 2;}
        }
        if(args.Contains("--check-island")){
            var dir=Path.Combine(AppContext.BaseDirectory,"check");
            try{
                if(args.Contains("--benchmark"))IslandChecks.Benchmark(dir);
                else IslandChecks.Run(dir,args.Contains("--frames"));
                return 0;
            }
            catch(Exception ex){File.WriteAllText(Path.Combine(dir,"failure.txt"),ex.ToString());return 2;}
        }
        using var instance=new SingleInstance(test?Guid.NewGuid().ToString("N"):"Desktop",args.Contains("--restart-updated"));
        if(!instance.First)return 0;
        var shell=new Shell(test);
        instance.Listen(app.Dispatcher,shell.ShowExisting);
        return app.Run(shell);
    }
}

internal sealed partial class Shell : Window
{
    private const string Origin="https://orbit.local/";
    private readonly WebView2 web=new();
    private readonly LocalTools tools=new();
    private readonly Layouts layouts=new();
    private readonly GameMeter games=new();
    private readonly System.Windows.Threading.DispatcherTimer frameTick=new(){Interval=TimeSpan.FromMilliseconds(650)};
    private readonly CancellationTokenSource closing=new();
    private readonly bool test;
    private readonly string checkDir=Path.Combine(AppContext.BaseDirectory,"check");
    private bool ready,globalKey;
    private Island? island;
    private readonly Activities activities=new();
    private bool motion=true;
    private Sample? last;
    private bool inDialog;
    private CancellationTokenSource? operation;
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    private static readonly Dictionary<string,string> Mime=new(){
        [".html"]="text/html; charset=utf-8",[".css"]="text/css; charset=utf-8",[".js"]="text/javascript; charset=utf-8",
        [".png"]="image/png",[".ico"]="image/x-icon"
    };
    [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr hwnd,int id);
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int code,ref int value,int size);
    private IntPtr Handle=>new WindowInteropHelper(this).Handle;

    public Shell(bool check)
    {
        test=check;
        optionsFile=Path.Combine(test?checkDir:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ORBIT"),"preferences.json");
        prefs=test?new():Preferences.Load(optionsFile);
        Title="ORBIT · 桌面助手";
        Width=test?1280:Math.Min(1280,SystemParameters.WorkArea.Width*.91);
        Height=test?820:Math.Min(842,SystemParameters.WorkArea.Height*.91);
        MinWidth=780;MinHeight=555;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Background=new SolidColorBrush(Color.FromRgb(13,16,26));
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=0,ResizeBorderThickness=new Thickness(6),CornerRadius=new CornerRadius(10),GlassFrameThickness=new Thickness(1),UseAeroCaptionButtons=false});
        if(test){ShowActivated=false;ShowInTaskbar=false;Left=-20000;Top=-20000;WindowStartupLocation=WindowStartupLocation.Manual;}
        web.DefaultBackgroundColor=System.Drawing.Color.FromArgb(13,16,26);
        Content=web;
        frameTick.Tick+=async (_,_)=>{
            if(!games.Running){frameTick.Stop();return;}
            try{if(await games.Poll() is {} result)PublishFrames(result);}
            catch(Exception ex){CaptureError(ex);}
        };
        detectionTick.Tick+=(_,_)=>DetectGame();
        activities.Changed+=state=>{island?.Update(state);Emit("activity",state);};
        activities.Notified+=message=>{island?.Notify(message);Emit("feedback",message);};
        SourceInitialized+=(_,_)=>{
            int dark=1,round=2; DwmSetWindowAttribute(Handle,20,ref dark,4);DwmSetWindowAttribute(Handle,33,ref round,4);
            HwndSource.FromHwnd(Handle)?.AddHook(WindowProc);
        };
        Loaded+=async (_,_)=>await Start();
        StateChanged+=(_,_)=>{Emit("maximized",WindowState==WindowState.Maximized);RefreshDesktop();};
        Closing+=(_,e)=>{
            if(!test&&!quitting&&ready&&!Dispatcher.HasShutdownStarted){
                e.Cancel=true;
                // 等本次 Closing 完成后再隐藏窗口或按已保存的选择退出。
                Dispatcher.InvokeAsync(RequestClose);return;
            }
            if(operation!=null&&!test){e.Cancel=true;Emit("notice","请等待任务完成，或先取消任务。");return;}
            ready=false;closing.Cancel();updateClient.Dispose();if(globalKey)UnregisterHotKey(Handle,81);
            frameTick.Stop();detectionTick.Stop();DisposeTray();games.Dispose();island?.Close();activities.Dispose();web.Dispose();
        };
    }

    private IntPtr WindowProc(IntPtr hwnd,int msg,IntPtr wParam,IntPtr lParam,ref bool handled)
    {
        if(msg==0x312 && wParam==81 && globalKey){Emit("capture",true);handled=true;}
        return IntPtr.Zero;
    }
    private async Task Start()
    {
        try {
            if(test)Directory.CreateDirectory(checkDir);
            string profile=test?Path.Combine(checkDir,"Profile"):Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ORBIT","WebView");
            var env=await CoreWebView2Environment.CreateAsync(null,profile);
            await web.EnsureCoreWebView2Async(env);
            var core=web.CoreWebView2;
            var s=core.Settings;
            s.AreDevToolsEnabled=false;s.AreDefaultContextMenusEnabled=false;s.IsZoomControlEnabled=false;
            s.IsStatusBarEnabled=false;s.IsNonClientRegionSupportEnabled=true;s.AreHostObjectsAllowed=false;
            s.IsGeneralAutofillEnabled=false;s.IsPasswordAutosaveEnabled=false;s.AreBrowserAcceleratorKeysEnabled=false;
            core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            core.NavigationStarting+=(_,e)=>{if(e.Uri!=Origin+"index.html")e.Cancel=true;};
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested+=(_,e)=>{
                var url=new Uri(e.Request.Uri);
                string name=url.AbsolutePath.TrimStart('/');
                if(url.GetLeftPart(UriPartial.Authority)+"/"==Origin && !name.Contains('/') && Mime.TryGetValue(Path.GetExtension(name),out var type)){
                    var data=typeof(Shell).Assembly.GetManifestResourceStream("web/"+name);
                    if(data!=null){
                        e.Response=env.CreateWebResourceResponse(data,200,"OK","Content-Type: "+type+"\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
                        return;
                    }
                }
                e.Response=env.CreateWebResourceResponse(null,404,"Not found","");
            };
            core.WebMessageReceived+=OnMessage;
            core.Navigate(Origin+"index.html");
            _=Task.Run(MonitorLoop);
            if(test)await Verify();
        } catch(Exception ex){
            if(test){File.WriteAllText(Path.Combine(checkDir,"failure.txt"),ex.ToString());Application.Current.Shutdown(2);}
            else if(!closing.IsCancellationRequested){
                MessageBox.Show("启动失败，请确认 Microsoft Edge WebView2 运行时可用。\n"+ex.Message,"ORBIT",MessageBoxButton.OK,MessageBoxImage.Error);Close();
            }
        }
    }
    private async Task MonitorLoop()
    {
        try {
            using var m=new Metrics();
            using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
            int i=0;
            do {
                Sample sample=m.Read();
                var drives=i++%20==0?Metrics.Drives():null;
                await Dispatcher.InvokeAsync(()=>{
                    last=sample;games.Sample(sample);Emit("sample",sample);
                    if(drives!=null)Emit("drives",drives);
                });
            } while(await timer.WaitForNextTickAsync(closing.Token));
        }catch(OperationCanceledException){}
        catch(Exception){if(!closing.IsCancellationRequested)await Dispatcher.InvokeAsync(()=>Emit("notice","部分性能计数器不可用。"));}
    }
    private void Send(object message){
        if(!closing.IsCancellationRequested && web.CoreWebView2!=null) web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message,Json));
    }
    private void Emit(string kind,object? data){if(ready)Send(new {kind,data});}
    private void ShowPage(string page){
        RestoreFromTray();Emit("page",page);
    }
    private void PublishFrames(FrameReport report){
        if(!report.Running){
            frameTick.Stop();
            if(capturing!=null)detector.Suppress(capturing);
            capturing=null;automatic=false;
        }
        bool visible=report.Running&&(!automatic||report.Count>0);
        island?.SetGame(visible?report:null);
        RefreshDesktop();
        Emit("frames",report);
        if(!report.Running)EmitGameSettings();
    }
    private bool Float(bool on)
    {
        if(!on){
            island=null;
            foreach(var floating in Application.Current.Windows.OfType<Island>().ToArray()){
                floating.Hide();floating.Close();
            }
            Emit("floating",false);
            return false;
        }
        if(island==null){
            island=new Island(IslandCommand,async (token,fraction)=>{
                try{await activities.Seek(token,fraction);}
                catch(Exception ex){activities.Notice("close","未能调整进度",ex.Message);}
            },paths=>{
                try {
                    int before=tools.Queue.Length;
                    var result=tools.AddFiles(paths);
                    Emit("islandQueue",result);
                    if(result.Length>before)activities.Notice("file","已收下 "+(result.Length-before)+" 个文件","文件工坊共 "+result.Length+" 项");
                    else activities.Notice("file","未添加新文件","请拖入未添加过的普通文件");
                }
                catch(Exception e){activities.Notice("close","添加失败",e.Message);}
            });
            island.SetMotion(motion);
            island.Update(activities.State);
            if(games.Running&&(!automatic||games.Report?.Count>0))island.SetGame(games.Report);
            island.Closed+=(sender,_)=>{
                if(sender==island){
                    island=null;
                    if(!closing.IsCancellationRequested){
                        Emit("floating",false);
                        if(prefs.Desktop)Save(prefs with{Desktop=false});
                    }
                }
            };
            if(test){island.Left=-20000;island.Top=-20000;island.Topmost=false;}
            try{island.Show();}
            catch{Float(false);throw;}
            Emit("floating",true);
        }
        return true;
    }
    private async void IslandCommand(string key){
        try{
            switch(key){
            case "off":UserFloat(false);break;
            case "save":Emit("capture",true);break;
            case "home":case "files":case "disk":case "performance":case "game":ShowPage(key);break;
            case "frameStop":if(games.Running)PublishFrames(games.Update(true));break;
            case "toggle":case "stop":activities.Focus(key);break;
            case "lyrics":ShowPage("settings");Emit("showLyrics",true);break;
            case "openClock":WindowsClock.Open();break;
            case "media":case "next":case "prev":await activities.Control(key=="media"?"toggle":key);break;
            case "cancel":operation?.Cancel();break;
            default:if(key.StartsWith("min",StringComparison.Ordinal))activities.Focus(key[3..]);break;
            }
        }catch(Exception ex){activities.Notice("close","操作未完成",ex.Message);}
    }
    private async void OnMessage(object? sender,CoreWebView2WebMessageReceivedEventArgs e)
    {
        if(e.Source!=Origin+"index.html")return;
        int id=-1;
        try {
            using var request=JsonDocument.Parse(e.WebMessageAsJson);
            var msg=request.RootElement;id=msg.GetProperty("id").GetInt32();
            string op=msg.GetProperty("op").GetString()??"";
            string value=msg.TryGetProperty("value",out var arg)?arg.GetString()??"":"";
            object? result=null;
            switch(op){
            case "init":
                ready=true;
                if(!configured){
                    configured=true;
                    activities.Configure(prefs,test);
                    if(!test){activities.WatchFocus();if(prefs.AutoGame)detectionTick.Start();}
                    RefreshDesktop();
                }
                result=new{device=Environment.MachineName,system=Environment.OSVersion.Version.Build>=22000?"Windows 11":"Windows 10",
                    drives=await Task.Run(Metrics.Drives),sample=last,floating=island!=null,hotkey=globalKey,queue=tools.Queue,layouts=layouts.List(),activity=activities.State,
                    version=typeof(Shell).Assembly.GetName().Version?.ToString(3),prefs,gameSettings=GameSettings(),frames=games.Report};
                break;
            case "min":WindowState=WindowState.Minimized;break;
            case "max":WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;break;
            case "requestClose":Send(new{id,data=true});RequestClose();return;
            case "closeAction":SetCloseAction(value);break;
            case "license":
                using(var own=new StreamReader(typeof(Shell).Assembly.GetManifestResourceStream("Orbit.License")!))
                using(var others=new StreamReader(typeof(Shell).Assembly.GetManifestResourceStream("Orbit.Notices")!))
                    result=own.ReadToEnd()+"\n\n"+others.ReadToEnd();
                break;
            case "updateCheck":case "updateDownload":case "updateCancel":case "updateInstall":case "updateFolder":
                result=await UpdateAction(op);break;
            case "tray":
                if(value=="remember")SetCloseAction("tray");
                MinimizeToTray();break;
            case "close":
                if(value=="remember"&&operation==null)SetCloseAction("exit");
                Send(new{id,data=true});ExitApplication();return;
            case "float":result=UserFloat(value=="on");break;
            case "desktopTimer":island?.OpenTimer();break;
            case "motion":motion=value=="on";island?.SetMotion(motion);break;
            case "focus":activities.Focus(value);break;
            case "mediaOn":Save(prefs with{Media=value=="on"});break;
            case "readClock":Save(prefs with{ReadClock=value=="on"});break;
            case "openClock":WindowsClock.Open();break;
            case "lyricsOn":Save(prefs with{Lyrics=value=="on"});break;
            case "onlineLyrics":Save(prefs with{Online=value=="on"});break;
            case "lyricReset":Save(prefs with{Folder=""});break;
            case "lyricOffset":Save(prefs with{Offset=Math.Clamp(int.Parse(value),-5000,5000)});break;
            case "lyricRetry":activities.ReloadLyrics();break;
            case "media":await activities.Control(value);break;
            case "seek":
                using(var seek=JsonDocument.Parse(value))await activities.Seek(seek.RootElement.GetProperty("token").GetInt32(),seek.RootElement.GetProperty("fraction").GetDouble());
                break;
            case "snapAck":
                if(int.TryParse(value,out int n)&&n>0)activities.Notice("check","性能快照已保存",n+" 个采样点 · 可在性能中心回放");
                else activities.Notice("timer","正在采样","请稍后再试");
                break;
            case "key":
                if(value=="on"&&!globalKey){
                    if(!RegisterHotKey(Handle,81,0x4000,0x77))throw new InvalidOperationException("F8 正被其他程序使用。");
                    globalKey=true;
                }else if(value!="on"&&globalKey){UnregisterHotKey(Handle,81);globalKey=false;}
                result=globalKey;break;
            case "drives":result=await Task.Run(Metrics.Drives);break;
            case "frameTargets":result=test?Array.Empty<GameMeter.Target>():games.Targets();break;
            case "frameAuto":Save(prefs with{AutoGame=value=="on"});break;
            case "frameAllow":case "frameDeny":case "frameReset":Rule(op,value);break;
            case "frameHistory":PublishFrames(games.Recall(value));break;
            case "frameStart":StartGame(games.Resolve(value),false);break;
            case "frameStop":if(games.Running)PublishFrames(games.Update(true));break;
            case "frameOpen":
            case "frameSave":
            case "lyricOpen":
            case "lyricFolder":
            case "pick":
            case "report":
            case "image":
            case "rescan":
            case "scan":
            case "zip":
                if(inDialog||operation!=null)throw new InvalidOperationException("已有任务正在进行。");
                inDialog=true;
                try{result=await DialogAction(op,value);}finally{inDialog=false;RefreshDesktop();}
                break;
            case "cancel":operation?.Cancel();break;
            case "drop":result=tools.AddFiles(e.AdditionalObjects.OfType<CoreWebView2File>().Select(file=>file.Path).ToArray());break;
            case "remove":tools.Remove(value);result=tools.Queue;break;
            case "clear":tools.Clear();result=tools.Queue;break;
            case "captureLayout":result=layouts.Capture();activities.Notice("home","窗口布局已保存","可在工作空间恢复位置");break;
            case "restoreLayout":result=layouts.Restore(value);break;
            case "forgetLayout":result=layouts.Forget(value);break;
            case "paste":
                result=Clipboard.ContainsText()?Clipboard.GetText():"";break;
            case "copy":
                if(value.Length>100000)throw new InvalidOperationException("文本过长。");
                Clipboard.SetText(value);result=true;break;
            default:throw new InvalidOperationException("未知操作。");
            }
            Send(new{id,data=result});
        }catch(OperationCanceledException){activities.Notice("close","任务已取消","原文件未改动");Send(new{id,data=(object?)null});}
        catch(Exception ex){Send(new{id,error=ex.Message});}
    }
    private async Task<object> WithProgress(string name,Func<CancellationToken,IProgress<WorkStatus>,Task<object>> work){
        using var source=new CancellationTokenSource();
        operation=source;
        var progress=new Progress<WorkStatus>(p=>{if(operation==source)activities.Work(p);});
        activities.Work(new(name,0,0));
        try{return await Task.Run(()=>work(source.Token,progress));}
        finally{operation=null;activities.Work(null);}
    }
    private async Task<object?> DialogAction(string op,string value){
        if(op=="lyricFolder"){
            var dialog=new OpenFolderDialog{Title="选择本地 LRC 歌词目录"};
            if(dialog.ShowDialog(this)==true)Save(prefs with{Folder=dialog.FolderName,Lyrics=true});
            return null;
        }
        if(op=="lyricOpen"){
            var song=activities.State.Track??throw new InvalidOperationException("请先播放一首歌。");
            var dialog=new OpenFileDialog{Title="为当前曲目导入歌词",Filter="同步歌词|*.lrc",CheckFileExists=true};
            if(dialog.ShowDialog(this)!=true)return null;
            string file=dialog.FileName;
            var sheet=await Task.Run(()=>LyricSheet.Read(file));
            if(!prefs.Lyrics)Save(prefs with{Lyrics=true});
            activities.Attach(song,sheet);
            return true;
        }
        if(op=="frameOpen"){
            if(games.Running)throw new InvalidOperationException("请先停止采集。");
            var dialog=new OpenFileDialog{Title="选择 PresentMon 或 ORBIT 帧记录",Filter="帧记录 CSV|*.csv",CheckFileExists=true};
            if(dialog.ShowDialog(this)!=true)return null;
            var selected=dialog.FileName;
            var data=await Task.Run(()=>FrameCsv.Read(selected));
            PublishFrames(games.Import(data));
            return true;
        }
        if(op=="frameSave"){
            var rows=games.Export();
            var dialog=new SaveFileDialog{Title="导出当前逐帧数据",FileName="ORBIT-帧时间-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".csv",Filter="帧记录 CSV|*.csv",DefaultExt=".csv",OverwritePrompt=false};
            if(dialog.ShowDialog(this)!=true)return null;
            var file=dialog.FileName;
            if(File.Exists(file))throw new IOException("同名文件已存在，请换一个名称。");
            await Task.Run(()=>FrameCsv.Save(file,rows));
            activities.Notice("check","帧记录已导出",rows.Length+" 个帧间隔");
            return true;
        }
        if(op=="pick"){
            var open=new OpenFileDialog{Multiselect=true,Title="添加到文件工坊",CheckFileExists=true};
            return open.ShowDialog(this)==true?tools.AddFiles(open.FileNames):tools.Queue;
        }
        if(op=="report"){
            var sets=JsonSerializer.Deserialize<CaptureRecord[]>(value,Json)??throw new InvalidDataException("请选择快照。");
            var dialog=new SaveFileDialog{Title="导出性能采样",FileName="ORBIT-性能-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".csv",Filter="CSV 表格|*.csv",DefaultExt=".csv",OverwritePrompt=false};
            if(dialog.ShowDialog(this)!=true)return null;
            if(File.Exists(dialog.FileName))throw new IOException("同名文件已存在，请换一个名称。");
            SnapshotExport.Save(dialog.FileName,sets);
            activities.Notice("check","快照已导出",Path.GetFileName(dialog.FileName));
            return true;
        }
        if(op=="image"){
            var options=JsonSerializer.Deserialize<ImageOptions>(value,Json)??throw new InvalidDataException("请选择转换格式。");
            var sourceImages=tools.SelectedPaths();
            var dialog=new OpenFolderDialog{Title="选择保存位置，将在其中新建 ORBIT 图片文件夹"};
            if(dialog.ShowDialog(this)!=true)return null;
            var folder=dialog.FolderName;
            var output=(ImageResult)await WithProgress(op,(token,progress)=>Task.FromResult<object>(ImageBatch.Run(sourceImages,folder,options,token,progress)));
            activities.Notice(output.Count>0?"check":"close",output.Canceled?"已停止转换":output.Count>0?"图片转换完成":"未生成图片",
                "已保存 "+output.Count+" 张 · 失败 "+output.Errors.Length+" 张");
            return output;
        }
        if(op is "scan" or "rescan"){
            string path;
            if(op=="rescan")path=tools.LastFolder;
            else{
                var dialog=new OpenFolderDialog{Title="选择要统计的文件夹"};
                if(dialog.ShowDialog(this)!=true)return null;
                path=dialog.FolderName;
            }
            var scan=await WithProgress("scan",(token,progress)=>{
                var raw=LocalTools.Measure(path,token,progress);
                token.ThrowIfCancellationRequested();
                return Task.FromResult(tools.Summarize(raw));
            });
            activities.Notice("check","文件夹分析完成","在磁盘空间中查看统计结果");
            return scan;
        }
        var save=new SaveFileDialog{Title="另存为新压缩包",FileName="ORBIT-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".zip",Filter="ZIP 压缩包|*.zip",DefaultExt=".zip",OverwritePrompt=false};
        if(save.ShowDialog(this)!=true)return null;
        if(File.Exists(save.FileName))throw new IOException("同名文件已存在，请换一个名称。");
        string[] source=tools.SelectedPaths();
        var destination=save.FileName;
        var result=await WithProgress(op,(token,progress)=>LocalTools.Archive(source,destination,token,progress));
        activities.Notice("check","ZIP 压缩完成","已打包 "+source.Length+" 个文件");
        return result;
    }

    private async Task Verify()
    {
        var core=web.CoreWebView2;
        for(int i=0;i<100 && !ready;i++)await Task.Delay(150);
        if(!ready)throw new InvalidOperationException("页面未发出就绪信号");
        await Task.Delay(12500);
        var result=await core.ExecuteScriptAsync("document.body.dataset.mode+' | '+document.querySelector('#main').innerText");
        File.WriteAllText(Path.Combine(checkDir,"home.txt"),result);
        if(!result.Contains("native")||last?.Cpu==null)throw new InvalidOperationException("原生数据不可用");
        using(var stream=File.Create(Path.Combine(checkDir,"home.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        IslandChecks.Run(checkDir,Environment.GetCommandLineArgs().Contains("--frames"));
        await core.ExecuteScriptAsync("document.querySelector('#theme').click()");
        await Task.Delay(850);
        using(var stream=File.Create(Path.Combine(checkDir,"light.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        await core.ExecuteScriptAsync("document.querySelector('#theme').click()");
        await Task.Delay(700);
        if(await core.ExecuteScriptAsync("document.querySelector('#island').click();!Dock.opened&&document.querySelector('#island').innerHTML===''&&Dock.mediaOn")!="true")
            throw new InvalidOperationException("空闲时有内容或未自动启用音乐");
        await core.ExecuteScriptAsync("document.querySelector('[data-act=close]').click()");
        await Task.Delay(400);
        if(await core.ExecuteScriptAsync("document.querySelector('#closePicker').open&&!document.querySelector('#rememberClose').checked")!="true")
            throw new InvalidOperationException("未显示关闭选项或默认记住了选择");
        using(var stream=File.Create(Path.Combine(checkDir,"close-tray.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        await core.ExecuteScriptAsync("document.querySelector('#rememberClose').click();document.querySelector('[data-act=tray]').click()");
        await Task.Delay(300);
        if(IsVisible||tray?.Visible!=true||island!=null||Preferences.Load(optionsFile).CloseAction!="tray")
            throw new InvalidOperationException("记住托盘选择或桌面悬浮状态错误");
        RestoreFromTray();
        if(!IsVisible||tray.Visible)throw new InvalidOperationException("托盘还原异常");
        await core.ExecuteScriptAsync("document.querySelector('[data-act=close]').click()");
        await Task.Delay(300);
        if(IsVisible||tray.Visible!=true||await core.ExecuteScriptAsync("document.querySelector('#closePicker').open")!="false")
            throw new InvalidOperationException("再次关闭没有直接进入托盘");
        RestoreFromTray();
        await core.ExecuteScriptAsync("document.querySelector('aside [data-page=settings]').click()");
        await Task.Delay(540);
        if(await core.ExecuteScriptAsync("document.querySelector('#closeAction').value==='tray'")!="true")
            throw new InvalidOperationException("个性化未显示已记住的关闭行为");
        using(var stream=File.Create(Path.Combine(checkDir,"close-settings.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        await core.ExecuteScriptAsync("(()=>{const el=document.querySelector('#closeAction');el.value='ask';el.dispatchEvent(new Event('change',{bubbles:true}))})()");
        await Task.Delay(240);
        if(prefs.CloseAction!="ask"||Preferences.Load(optionsFile).CloseAction!="ask")
            throw new InvalidOperationException("无法从个性化恢复每次询问");
        await core.ExecuteScriptAsync("document.querySelector('aside [data-page=home]').click()");
        await Task.Delay(360);
        await core.ExecuteScriptAsync("document.querySelector('[data-act=timer]').click()");
        await Task.Delay(360);
        using(var stream=File.Create(Path.Combine(checkDir,"timer-picker.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        await core.ExecuteScriptAsync("document.querySelector('#timerStart').click()");
        await Task.Delay(650);
        using(var stream=File.Create(Path.Combine(checkDir,"expanded.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        await core.ExecuteScriptAsync("document.querySelector('#island').click()");
        await Task.Delay(550);
        if(activities.State.Focus?.Total!=1500)throw new InvalidOperationException("专注计时未同步");
        using(var stream=File.Create(Path.Combine(checkDir,"focus.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        await core.ExecuteScriptAsync("document.querySelector('[data-act=float]').click()");
        await Task.Delay(440);
        if(island?.SurfaceReady!=true||await core.ExecuteScriptAsync("document.querySelector('#dock').getClientRects().length===0 && !Dock.opened")!="true")
            throw new InvalidOperationException("桌面岛与窗口岛未互斥");
        using(var stream=File.Create(Path.Combine(checkDir,"detached.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        await core.ExecuteScriptAsync("document.querySelector('[data-act=timer]').click()");
        await Task.Delay(450);
        if(!island.TimerVisible)throw new InvalidOperationException("窗口未能唤出桌面专注面板");
        IslandCommand("toggle");
        await Task.Delay(180);
        if(activities.State.Focus?.Paused!=true||await core.ExecuteScriptAsync("document.querySelector('#focusLabel').innerText.includes('已暂停')")!="true")
            throw new InvalidOperationException("暂停状态未同步");
        IslandCommand("off");
        await Task.Delay(430);
        if(island!=null||await core.ExecuteScriptAsync("document.querySelector('#dock').getClientRects().length===1 && document.querySelector('#island [data-read=clock]')!=null && !Dock.opened")!="true")
            throw new InvalidOperationException("桌面岛关闭后未还原窗口计时");
        for(int i=0;i<5;i++){
            UserFloat(true);
            if(Application.Current.Windows.OfType<Island>().Count()!=1)throw new Exception("重复创建桌面岛");
            UserFloat(false);
            if(Application.Current.Windows.OfType<Island>().Any())throw new Exception("残留桌面岛");
        }
        MinimizeToTray();
        using(var first=new SingleInstance("Check-"+Environment.ProcessId)){
            first.Listen(Dispatcher,ShowExisting);
            if(await Task.Run(()=>{using var next=new SingleInstance("Check-"+Environment.ProcessId);return next.First;}))
                throw new Exception("重复启动没有被拦截");
            for(int i=0;i<30&&!IsVisible;i++)await Task.Delay(50);
            if(!IsVisible||tray.Visible||island!=null||await core.ExecuteScriptAsync("document.querySelector('#dock').hidden")!="false")
                throw new Exception("重复启动没有恢复主窗口或悬浮岛重现");
        }
        IslandCommand("stop");
        if(Environment.GetCommandLineArgs().Contains("--test-auto"))await CheckAutoGame();
        await core.ExecuteScriptAsync("document.querySelector('aside [data-page=settings]').click();showLyrics()");
        await Task.Delay(860);
        if(await core.ExecuteScriptAsync("document.querySelector('#main').innerText.includes('"+typeof(Shell).Assembly.GetName().Version?.ToString(3)+"')")!="true")
            throw new InvalidOperationException("界面版本号与程序版本不一致");
        if(await core.ExecuteScriptAsync("['mediaOn','lyricsOn','onlineLyrics'].map(k=>document.querySelector('[data-act='+k+']').getAttribute('aria-checked')).join()")!="\"true,true,true\"")
            throw new InvalidOperationException("自动播放器与歌词的默认设置异常");
        using(var stream=File.Create(Path.Combine(checkDir,"music-settings.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        await core.ExecuteScriptAsync("document.querySelector('#updatePanel').scrollIntoView({block:'end',behavior:'instant'})");
        await Task.Delay(200);
        using(var stream=File.Create(Path.Combine(checkDir,"updates.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        await core.ExecuteScriptAsync("document.querySelector('[data-act=license]').click()");
        await Task.Delay(390);
        if(await core.ExecuteScriptAsync("document.querySelector('#licenses').open&&document.querySelector('#licenses pre').textContent.includes('GENERAL PUBLIC LICENSE')&&document.querySelector('#licenses pre').textContent.includes('Third-party notices')")!="true")
            throw new Exception("许可声明未嵌入");
        await core.ExecuteScriptAsync("document.querySelector('#licenses').close()");
        await core.ExecuteScriptAsync("document.querySelector('[data-act=mediaOn]').click()");
        await Task.Delay(200);
        if(activities.State.MediaOn||Preferences.Load(optionsFile).Media)throw new InvalidOperationException("关闭识别未保存");
        await core.ExecuteScriptAsync("document.querySelector('[data-act=mediaOn]').click()");
        await Task.Delay(200);
        if(!activities.State.MediaOn)throw new InvalidOperationException("恢复识别失败");
        var folder=Directory.CreateDirectory(Path.Combine(checkDir,Guid.NewGuid().ToString("N"))).FullName;
        var file=Path.Combine(folder,"示例.txt");File.WriteAllText(file,"ORBIT");
        var file2=Path.Combine(Directory.CreateDirectory(Path.Combine(folder,"副本")).FullName,"示例.txt");File.WriteAllText(file2,"second");
        var scan=(ScanResult)await WithProgress("scan",(token,progress)=>Task.FromResult<object>(LocalTools.Measure(folder,token,progress)));
        if(scan.Files!=2||scan.Size!=11)throw new InvalidDataException("目录统计异常");
        tools.AddFiles([file,file2]);
        string zip=Path.Combine(folder,"示例.zip");
        var selectedFiles=tools.SelectedPaths();
        await WithProgress("zip",(token,progress)=>LocalTools.Archive(selectedFiles,zip,token,progress));
        using(var archive=System.IO.Compression.ZipFile.OpenRead(zip)){
            if(archive.Entries.Count!=2||archive.GetEntry("示例 (2).txt")==null)throw new InvalidDataException("压缩包异常");
        }
        bool prevented=false;
        try{await LocalTools.Archive([file],zip,default);}catch(IOException){prevented=true;}
        if(!prevented)throw new InvalidOperationException("未阻止同名覆盖");
        ToolChecks.Changes(folder,scan);
        tools.AddFiles(await Task.Run(()=>ToolChecks.Batch(folder)));
        Emit("queue",tools.Queue);Emit("page","files");
        await Task.Delay(240);
        string names=await core.ExecuteScriptAsync("document.querySelector('#main').innerText.includes('示例.txt')");
        if(names!="true")throw new InvalidOperationException("文件列表未联动");
        await Task.Delay(420);
        using(var stream=File.Create(Path.Combine(checkDir,"workshop.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        Emit("page","performance");Emit("capture",true);
        await Task.Delay(200);
        string peak=await core.ExecuteScriptAsync("document.querySelector('[data-act=peak]').click();document.querySelector('[data-stat=cpu]').innerText===document.querySelector('#detail div:last-child b').innerText");
        if(peak!="true")throw new InvalidOperationException("回放峰值定位异常");
        await Task.Delay(2350);
        using(var stream=File.Create(Path.Combine(checkDir,"performance.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        Emit("capture",true);
        await Task.Delay(300);
        var sets=await core.ExecuteScriptAsync("(()=>{const el=document.querySelector('#compare');el.selectedIndex=1;el.dispatchEvent(new Event('change',{bubbles:true}));return snapshotPayload()})()");
        // 与正式导出一致，跨 WebView 边界传递字符串，保留 64 位整数的 JSON 拼写。
        var payload=JsonSerializer.Deserialize<string>(sets,Json)!;
        ToolChecks.Export(folder,JsonSerializer.Deserialize<CaptureRecord[]>(payload,Json)!);
        await Task.Delay(2150);
        await core.ExecuteScriptAsync("document.querySelector('.compare-block').scrollIntoView({block:'nearest'})");
        await Task.Delay(470);
        using(var stream=File.Create(Path.Combine(checkDir,"comparison.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        var fixture=FrameChecks.Sample(folder) with {Name="星环航程 · 测试样本"};
        PublishFrames(games.Import(fixture));
        Emit("page","game");await Task.Delay(830);
        if(await core.ExecuteScriptAsync("document.querySelectorAll('.spike').length===5&&document.querySelector('.frame-plot svg')!=null")!="true")
            throw new InvalidOperationException("游戏慢帧面板异常");
        if(await core.ExecuteScriptAsync("document.querySelector('[data-act=frameAuto]').getAttribute('aria-checked')==='true'")!="true")
            throw new InvalidOperationException("游戏默认识别异常");
        using(var stream=File.Create(Path.Combine(checkDir,"game.png")))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        await core.ExecuteScriptAsync("document.querySelector('[data-act=frameMode][data-id=fps]').click()");
        await Task.Delay(220);
        if(await core.ExecuteScriptAsync("document.querySelector('.frame-plot svg').getAttribute('aria-label').includes('帧率')")!="true")
            throw new InvalidOperationException("帧率曲线切换失败");
        await core.ExecuteScriptAsync("document.querySelector('.spike').click()");
        await Task.Delay(360);
        if(await core.ExecuteScriptAsync("document.querySelector('#frameCursor').hidden")!="false")throw new InvalidOperationException("慢帧定位失败");
        if(Environment.GetCommandLineArgs().Contains("--record-ui"))await CaptureMotion(core);
        File.WriteAllText(Path.Combine(checkDir,"passed.json"),JsonSerializer.Serialize(new{last,scan.Files,scan.Size,prevented,exclusiveIsland=true,singleInstance=true,images=true,folderChanges=true,comparedCsv=true,framePanel=true,idle=true,lyrics=true,gameRules=true,paused=true,tray=true,rememberClose=true,seek=true,clock=true},Json));
        // 用隐藏的测试窗口实际走一次“记住退出”。落盘与真正触发 Closed 缺一不可。
        Closed+=(_,_)=>{
            if(quitting&&Preferences.Load(optionsFile).CloseAction=="exit")
                File.WriteAllText(Path.Combine(checkDir,"close-exit.json"),"{\"remembered\":true,\"closed\":true}");
        };
        RequestClose();
        await Task.Delay(250);
        await core.ExecuteScriptAsync("document.querySelector('#rememberClose').click();document.querySelector('[data-act=quit]').click()");
        await Task.Delay(1500);
        if(!quitting)throw new InvalidOperationException("记住退出未关闭测试程序");
    }

    // 仅在显式自检中录制本程序的界面，不采集桌面或任何其他窗口。
    private async Task CaptureMotion(CoreWebView2 core)
    {
        var output=Directory.CreateDirectory(Path.Combine(checkDir,"timeline")).FullName;
        var events=new Queue<(int At,string Selector)>([
            (100,"aside [data-page=home]"),(2050,"#theme"),(4100,"aside [data-page=settings]"),
            (5020,"[data-accent=mint]"),(5770,"aside [data-page=home]"),(7050,"#theme"),
            (8720,"aside [data-page=game]"),(10700,"[data-id=fps]"),(12200,".spike"),
            (13900,"aside [data-page=settings]"),(14650,"[data-accent=iris]"),
            (15250,"aside [data-page=home]"),(16200,"[data-act=timer]"),(17500,"#timerStart"),
            (18500,"#island"),(19800,"fold")
        ]);
        var clock=System.Diagnostics.Stopwatch.StartNew();
        var times=new List<string>();
        long previous=0;int index=0;
        while(clock.ElapsedMilliseconds<20700){
            long t=clock.ElapsedMilliseconds;
            if(events.TryPeek(out var next)&&t>=next.At){
                events.Dequeue();
                if(next.Selector=="snapshot")Emit("capture",true);
                else if(next.Selector=="fold")await core.ExecuteScriptAsync("Dock.setOpen(false)");
                else{
                    var ok=await core.ExecuteScriptAsync("(()=>{const el=document.querySelector('"+next.Selector+"');if(!el)return false;el.click();return true})()");
                    if(ok!="true")throw new InvalidOperationException("演示缺少控件 "+next.Selector);
                }
            }
            string frame=(index++).ToString("D4")+".jpg";
            using(var stream=File.Create(Path.Combine(output,frame)))await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg,stream);
            if(index>1)times.Add("duration "+(t-previous)+"ms");
            times.Add("file '"+frame+"'");previous=t;
            int wait=32-(int)(clock.ElapsedMilliseconds-t);
            if(wait>0)await Task.Delay(wait);
        }
        File.WriteAllLines(Path.Combine(output,"timeline.txt"),times);
    }
}
