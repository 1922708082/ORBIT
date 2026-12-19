using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Orbit;

internal record QueuedFile(string Id,string Name,long Size);
internal record FolderSize(string Name,long Size,int Files);
internal record ScanResult(string Folder,FolderSize[] Rows,long Size,int Files,int Skipped,bool Limited,long At);
internal record FolderChange(string Name,long Difference);
internal record ScanDifference(long At,long Size,int Files,FolderChange[] Changes);

internal sealed class LocalTools
{
    private readonly Dictionary<string,string> paths=new();
    private readonly Dictionary<string,QueuedFile> files=new(StringComparer.OrdinalIgnoreCase);

    public QueuedFile[] Queue=>files.Values.ToArray();
    public QueuedFile[] AddFiles(IEnumerable<string> input)
    {
        var pending=new List<(string path,QueuedFile file)>();
        foreach(var path in input.Distinct(StringComparer.OrdinalIgnoreCase)) {
            if(files.ContainsKey(path) || !File.Exists(path))continue;
            if(files.Count+pending.Count>=500)throw new InvalidOperationException("一次最多添加 500 个文件。");
            var info=new FileInfo(path);
            var file=new QueuedFile(Guid.NewGuid().ToString("N"),info.Name,info.Length);
            pending.Add((path,file));
        }
        foreach(var (path,file) in pending) {
            paths[file.Id]=path;files[path]=file;
        }
        return Queue;
    }
    public void Remove(string id) {
        if(paths.Remove(id,out string? path))files.Remove(path);
    }
    public void Clear(){paths.Clear();files.Clear();}
    public string[] SelectedPaths()=>paths.Values.ToArray();

    public static async Task<object> Archive(string[] source,string destination,CancellationToken cancel,IProgress<WorkStatus>? progress=null)
    {
        if (source.Length==0) throw new InvalidOperationException("请先添加文件。");
        // 始终新建独立的临时压缩包，成功后再提交，不覆盖已有文件。
        string part=destination+"."+Guid.NewGuid().ToString("N")+".part";
        long total=source.Sum(p=>new FileInfo(p).Length),read=0,next=0;
        var buffer=new byte[131072];
        bool created=false;
        try {
            await using(var stream=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true)) {
                created=true;
                using var zip=new ZipArchive(stream,ZipArchiveMode.Create);
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var path in source){
                    cancel.ThrowIfCancellationRequested();
                    var name=Path.GetFileName(path);
                    for(int n=2;!seen.Add(name);n++)name=Path.GetFileNameWithoutExtension(path)+" ("+n+")"+Path.GetExtension(path);
                    await using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
                    var entry=zip.CreateEntry(name,CompressionLevel.Fastest);
                    var date=File.GetLastWriteTime(path);
                    if(date.Year>=1980 && date.Year<=2107)entry.LastWriteTime=date;
                    await using var output=entry.Open();
                    int nRead;
                    while((nRead=await input.ReadAsync(buffer,cancel))!=0){
                        await output.WriteAsync(buffer.AsMemory(0,nRead),cancel);
                        read+=nRead;
                        if(Environment.TickCount64>=next){
                            progress?.Report(new("zip",read,total));next=Environment.TickCount64+100;
                        }
                    }
                }
            }
            cancel.ThrowIfCancellationRequested();
            File.Move(part,destination,false);
            created=false;
            return new { name=Path.GetFileName(destination), size=new FileInfo(destination).Length, count=source.Length };
        } finally {
            if(created)try { File.Delete(part); } catch(IOException) {}
        }
    }

    public static ScanResult Measure(string root,CancellationToken cancel,IProgress<WorkStatus>? progress=null)
    {
        var stack=new Stack<(DirectoryInfo dir,string? group)>();
        stack.Push((new DirectoryInfo(root),null));
        int count=0,skipped=0,visited=0;
        long bytes=0,next=0; bool limited=false;
        var totals=new Dictionary<string,(long size,int files)>(StringComparer.OrdinalIgnoreCase);
        while(stack.TryPop(out var item) && !limited){
            cancel.ThrowIfCancellationRequested();
            try {
                foreach(var fs in item.dir.EnumerateFileSystemInfos()) {
                    cancel.ThrowIfCancellationRequested();
                    if(Environment.TickCount64>=next){
                        progress?.Report(new("scan",count,0));next=Environment.TickCount64+150;
                    }
                    if(++visited>250000){limited=true;break;}
                    try {
                        if((fs.Attributes & FileAttributes.ReparsePoint)!=0){skipped++;continue;}
                        if(fs is DirectoryInfo sub)stack.Push((sub,item.group??sub.Name));
                        else if(fs is FileInfo file){
                            var group=item.group??"";
                            var tally=totals.GetValueOrDefault(group);
                            var size=file.Length;bytes+=size;count++;
                            totals[group]=(tally.size+size,tally.files+1);
                        }
                    } catch(Exception e) when(e is IOException or UnauthorizedAccessException){skipped++;}
                }
            } catch(Exception e) when(e is IOException or UnauthorizedAccessException){skipped++;}
        }
        var sorted=totals.Select(p=>new FolderSize(p.Key,p.Value.size,p.Value.files)).OrderByDescending(row=>row.Size).ToArray();
        return new ScanResult(root,sorted,bytes,count,skipped,limited,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    // 保存完整的上次分组，先比较再截取界面前 24 名，避免目录进出榜单产生假增量。
    ScanResult? previousScan;
    public string LastFolder=>previousScan?.Folder??throw new InvalidOperationException("请先选择一个文件夹。");
    public object Summarize(ScanResult current){
        var rows=current.Rows;
        var last=previousScan;
        var same=last!=null&&StringComparer.Ordinal.Equals(current.Folder,last.Folder);
        var delta=same?Compare(last!,current):null;
        previousScan=current;
        if(rows.Length>24)rows=rows.Take(24).Append(new FolderSize("其他目录（合计）",rows.Skip(24).Sum(x=>x.Size),rows.Skip(24).Sum(x=>x.Files))).ToArray();
        return new{current.Folder,current.Size,current.Files,current.Limited,current.Skipped,current.At,rows,delta,same};
    }
    internal static ScanDifference? Compare(ScanResult last,ScanResult current){
        if(current.Limited||last.Limited||current.Skipped!=0||last.Skipped!=0||current.Folder!=last.Folder)return null;
        var totals=last.Rows.ToDictionary(r=>r.Name,r=>-r.Size,StringComparer.OrdinalIgnoreCase);
        foreach(var r in current.Rows)totals[r.Name]=totals.GetValueOrDefault(r.Name)+r.Size;
        var changes=totals.Where(x=>x.Value!=0).OrderByDescending(x=>Math.Abs(x.Value)).Take(5)
            .Select(x=>new FolderChange(x.Key,x.Value)).ToArray();
        return new ScanDifference(last.At,current.Size-last.Size,current.Files-last.Files,changes);
    }
}
