using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Orbit;

internal sealed partial class Shell
{
    readonly System.Net.Http.HttpClient updateClient=Updates.Client();
    Release? available;
    string? staged;
    CancellationTokenSource? transfer;
    bool installing;
    async Task<object?> UpdateAction(string op){
        if(op=="updateCancel"){transfer?.Cancel();return null;}
        if(transfer!=null||installing)throw new InvalidOperationException("更新任务正在进行。");
        using var work=CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        transfer=work;
        try{
            var updates=new Updates(updateClient);
            if(op=="updateCheck"){
                if(test)throw new InvalidOperationException("离线验收不会联系发布服务器。");
                var next=await updates.Check(work.Token);
                bool newer=Version.Parse(next.Version)>Version.Parse(Updates.Version);
                available=newer?next:null;staged=null;
                return new{newer,next.Version,next.Size,next.Notes};
            }
            if(available is not {} release)throw new InvalidOperationException("请先检查更新。");
            if(op=="updateDownload"){
                var folder=Path.Combine(Path.GetDirectoryName(optionsFile)!,"Updates");
                staged=await updates.Download(release,folder,status=>Dispatcher.InvokeAsync(()=>{
                    if(transfer==work)Emit("updateProgress",status);
                },DispatcherPriority.Background),work.Token);
                return new{ready=true};
            }
            if(staged==null)throw new InvalidOperationException("请先完成下载。");
            if(op=="updateFolder"){
                Process.Start(new ProcessStartInfo("explorer.exe"){UseShellExecute=false,ArgumentList={Path.GetDirectoryName(staged)!}});
                return null;
            }
            if(op!="updateInstall")throw new InvalidOperationException("未知更新操作。");
            if(operation!=null||inDialog||games.Running)throw new InvalidOperationException("请先结束文件任务和游戏采集。");
            var dest=Environment.ProcessPath!;
            if(File.Exists(Path.Combine(AppContext.BaseDirectory,"ORBIT.dll"))||!Path.GetFileName(dest).EndsWith(".exe",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("开发版请从下载目录手动更新。");
            installing=true;
            var temp=dest+"."+Guid.NewGuid().ToString("N")+".new";
            try{
                await using(var source=new FileStream(staged,FileMode.Open,FileAccess.Read,FileShare.Read,131072,true))
                await using(var target=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
                    await source.CopyToAsync(target,work.Token);
                await Updates.VerifyFile(temp,release,work.Token);
                work.Token.ThrowIfCancellationRequested();
                if(operation!=null||inDialog||games.Running)throw new InvalidOperationException("请先结束文件任务和游戏采集。");
                if(FileVersionInfo.GetVersionInfo(temp).ProductVersion!=release.Version)throw new InvalidDataException("版本号不匹配");
                UpdateSwap.Replace(dest,temp,()=>Process.Start(new ProcessStartInfo(dest){
                    WorkingDirectory=Path.GetDirectoryName(dest)!,UseShellExecute=false,ArgumentList={"--restart-updated"}
                })!=null);
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception){
                throw new InvalidOperationException("无法在当前目录替换。请打开下载目录，退出旧版后手动更新。");
            }finally{
                installing=false;
                if(File.Exists(temp))try{File.Delete(temp);}catch(IOException){}
            }
            ExitApplication();return null;
        }catch(OperationCanceledException){throw new InvalidOperationException("已取消更新。");}
        finally{transfer=null;}
    }
}
internal static class UpdateSwap
{
    internal static void Replace(string dest,string staged,Func<bool> start){
        string backup=dest+".previous";
        File.Move(dest,backup,true);
        bool replaced=false;
        try{
            File.Move(staged,dest);replaced=true;
            if(!start())throw new IOException("无法重启程序");
        }catch{
            if(replaced)File.Move(dest,staged);
            File.Move(backup,dest);
            throw;
        }
    }
}

