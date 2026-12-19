using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Orbit;

// 只有用户主动选择的节目源选项和游戏规则写入本地。窗口标题、曲名和采样都不落盘。
internal sealed record Preferences
{
    public bool AutoGame {get;init;}=true;
    public bool Media {get;init;}=true;
    public bool Lyrics {get;init;}=true;
    public bool ReadClock {get;init;}=true;
    public bool Online {get;init;}=true;
    public int Format {get;init;}=6;
    public bool Desktop {get;init;}
    public string CloseAction {get;init;}="ask";
    public int Offset {get;init;}
    public string Folder {get;init;}="";
    public string[] Include {get;init;}=[];
    public string[] Exclude {get;init;}=[];
    public static Preferences Load(string file){
        try{
            if(File.Exists(file)&&new FileInfo(file).Length<131072){
                using var doc=JsonDocument.Parse(File.ReadAllText(file));
                if(doc.Deserialize<Preferences>() is {} p){
                    // 0.5 即使关闭开关也有临时悬浮。首次升级时默认不悬浮，之后尊重桌面岛开关。
                    bool legacy=!doc.RootElement.TryGetProperty(nameof(Format),out _);
                    return p with{Format=6,Desktop=!legacy&&p.Desktop,
                        CloseAction=p.CloseAction is "tray" or "exit"?p.CloseAction:"ask",
                        Offset=Math.Clamp(p.Offset,-5000,5000),Include=p.Include??[],Exclude=p.Exclude??[],Folder=p.Folder??""};
                }
            }
        }catch(Exception e)when(e is IOException or JsonException or UnauthorizedAccessException){}
        return new();
    }
    public void Save(string file){
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(temp,JsonSerializer.Serialize(this));
        File.Move(temp,file,true);
    }
    public Preferences Rule(string name,int rule){
        string[] Update(string[] items,int value){
            var next=items.Where(n=>!string.Equals(n,name,StringComparison.OrdinalIgnoreCase));
            return (rule==value?next.Prepend(name):next).Take(128).ToArray();
        }
        return this with{Include=Update(Include,1),Exclude=Update(Exclude,-1)};
    }
}

internal record GameApp(int Pid,long Start,string Name);
internal sealed class GameDetection
{
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder name,int size);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr handle,int flags,StringBuilder path,ref int size);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access,bool inherit,int id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    static readonly HashSet<string> names=new(StringComparer.OrdinalIgnoreCase){
        "cs2","csgo","hl2","dota2","League of Legends","VALORANT-Win64-Shipping","Overwatch","TslGame",
        "FortniteClient-Win64-Shipping","r5apex","r5apex_dx12","RainbowSix","RainbowSix_Vulkan","GTA5","GTA5_Enhanced",
        "RDR2","Cyberpunk2077","eldenring","bg3","bg3_dx11","ForzaHorizon5","ForzaHorizon4","Minecraft.Windows","RobloxPlayerBeta",
        "GenshinImpact","YuanShen","StarRail","ZenlessZoneZero","HonkaiImpact3","BH3","NarakaBladepoint","GTAIV","witcher3",
        "GZWClientSteam-Win64-Shipping","cod","ModernWarfare","bf2042","DNF","DNFchina","crossfire","QQSpeed","DeltaForceClient-Win64-Shipping",
        "WorldOfWarcraft","Wow","WowClassic","ffxiv_dx11","ffxiv","Hearthstone","SC2_x64","Warcraft III","Destiny2",
        "Warframe.x64","Terraria","Stardew Valley","Hades","Hades2","MonsterHunterWorld","MonsterHunterWilds","b1-Win64-Shipping"
    };
    static readonly HashSet<string> ignored=new(StringComparer.OrdinalIgnoreCase){
        "explorer","dwm","ApplicationFrameHost","ShellExperienceHost","SearchHost","StartMenuExperienceHost",
        "msedge","msedgewebview2","chrome","firefox","brave","opera","steam","steamwebhelper","EpicGamesLauncher",
        "LeagueClientUx","RiotClientUx","WeGame","Battle.net","Unity","UnrealEditor","UE4Editor","wallpaper32",
        "wallpaper64","ui32","obs64","GameOverlayUI","GameBar","GameBarFTServer","devenv","Code","ORBIT"
    };
    // 插帧工具也经常装在 Steam 游戏目录。按进程名精确匹配，避免按路径误认。
    static readonly HashSet<string> overlays=new(StringComparer.OrdinalIgnoreCase){
        "ORBIT","LosslessScaling","LosslessScalingHelper","LosslessScaling64","LosslessScaling32","LSFG",
        "NVIDIA Overlay","NVIDIA Share","NVIDIA app","nvsphelper64","nvcontainer","FrameView","FrameViewService",
        "RTSS","RTSSHooksLoader","RTSSHooksLoader64","MSIAfterburner","CapFrameX","PresentMon","PresentMonService",
        "GameOverlayUI","GameBar","GameBarFTServer","GameBarPresenceWriter","msedgewebview2"
    };
    internal static bool IsOverlay(string name)=>overlays.Contains(name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?name[..^4]:name);
    static readonly string[] roots=[@"\steamapps\common\",@"\Epic Games\",@"\XboxGames\",@"\GOG Galaxy\Games\",@"\GOG Games\"];
    internal static bool Match(string name,string kind,string path,Preferences prefs){
        var c=StringComparer.OrdinalIgnoreCase;
        if(IsOverlay(name)||prefs.Exclude.Contains(name,c))return false;
        if(prefs.Include.Contains(name,c))return true;
        if(ignored.Contains(name)||name.Contains("launcher",StringComparison.OrdinalIgnoreCase)
            ||name.Contains("crashreport",StringComparison.OrdinalIgnoreCase)||name.Contains("anticheat",StringComparison.OrdinalIgnoreCase))return false;
        return names.Contains(name)||kind is "UnityWndClass" or "UnrealWindow" or "Valve001" or "SDL_app_GD"
            ||name.EndsWith("-Win64-Shipping",StringComparison.OrdinalIgnoreCase)
            ||roots.Any(r=>path.Contains(r,StringComparison.OrdinalIgnoreCase));
    }
    public static GameApp? Foreground(Preferences prefs){
        var window=GetForegroundWindow();
        if(window==IntPtr.Zero||IsIconic(window))return null;
        GetWindowThreadProcessId(window,out int pid);
        if(pid<=0||pid==Environment.ProcessId)return null;
        try{
            using var p=Process.GetProcessById(pid);
            var name=p.ProcessName;
            var kind=new StringBuilder(256);
            GetClassName(window,kind,kind.Capacity);
            string path="";
            if(!ignored.Contains(name)){
                var handle=OpenProcess(0x1000,false,pid);
                if(handle!=IntPtr.Zero)try{
                    int size=1024;var file=new StringBuilder(size);
                    if(QueryFullProcessImageName(handle,0,file,ref size))path=file.ToString();
                }finally{CloseHandle(handle);}
            }
            return Match(name,kind.ToString(),path,prefs)?new GameApp(pid,p.StartTime.Ticks,name):null;
        }catch(Exception e)when(e is Win32Exception or ArgumentException or InvalidOperationException or NotSupportedException){return null;}
    }

    GameApp? previous;
    readonly HashSet<GameApp> suppressed=new();
    // 连续两次匹配才触发。手动停止只对这次运行生效，避免切回游戏立刻重新采集。
    public GameApp? Observe(GameApp? item){
        bool stable=previous==item;previous=item;
        return stable&&item!=null&&!suppressed.Contains(item)?item:null;
    }
    public void Suppress(GameApp item){
        if(suppressed.Count>=128)suppressed.Clear();
        suppressed.Add(item);previous=null;
    }
    public void Reset(){previous=null;suppressed.Clear();}
}
