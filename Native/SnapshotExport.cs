using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Orbit;

internal record CaptureRecord(long At,Sample[] Samples);

internal static class SnapshotExport
{
    public static void Save(string path,CaptureRecord[] snapshots){
        if(snapshots.Length is <1 or >2)throw new InvalidDataException("请选择一份或两份快照。");
        static string Time(long at)=>DateTimeOffset.FromUnixTimeMilliseconds(at).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff zzz",CultureInfo.InvariantCulture);
        static string Percent(double? value)=>value==null?"":value.Value.ToString("0.###",CultureInfo.InvariantCulture);
        var output=new StringBuilder("组别,保存时间,采样时间,CPU (%),GPU (%),内存 (%),磁盘活动 (%),物理内存 (字节)\r\n");
        for(int i=0;i<snapshots.Length;i++){
            var set=snapshots[i];
            if(set?.Samples==null||set.Samples.Length is <1 or >61)throw new InvalidDataException("采样点数量异常。");
            foreach(var s in set.Samples){
                output.AppendLine(string.Join(",",i==0?"当前":"基准",Time(set.At),Time(s.At),Percent(s.Cpu),
                    Percent(s.Gpu),Percent(s.Ram),Percent(s.Disk),s.TotalRam.ToString(CultureInfo.InvariantCulture)));
            }
        }
        using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        using var writer=new StreamWriter(file,new UTF8Encoding(true));
        writer.Write(output);
    }
}
