using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Orbit;

internal record Sample(long At, double? Cpu, double? Ram, double? Gpu, double? Disk, long TotalRam);

internal sealed class Metrics : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Memory {
        public uint Size, Load;
        public ulong Total, Available, Swap, AvailableSwap, Virtual, AvailableVirtual, Extended;
    }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory m);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("pdh.dll")] static extern uint PdhOpenQueryW(IntPtr source, IntPtr data, out IntPtr query);
    [DllImport("pdh.dll", CharSet=CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query, string counter, IntPtr data, out IntPtr handle);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterArrayW(IntPtr handle, uint mode, ref uint size, out uint count, IntPtr data);
    [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr handle, uint mode, IntPtr type, out Formatted data);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
    [StructLayout(LayoutKind.Sequential)] struct Formatted { public uint Status; public double Value; }
    [StructLayout(LayoutKind.Sequential)] struct Instance { public IntPtr Name; public Formatted Data; }

    private IntPtr query, gpu, idleDisk;
    private ulong prevTotal, prevIdle;
    private bool primed;
    private const uint DoubleFormat=0x200;

    public Metrics()
    {
        if (PdhOpenQueryW(0,0,out query)==0) {
            if (PdhAddEnglishCounterW(query,@"\GPU Engine(*)\Utilization Percentage",0,out gpu)!=0) gpu=0;
            if (PdhAddEnglishCounterW(query,@"\PhysicalDisk(_Total)\% Idle Time",0,out idleDisk)!=0) idleDisk=0;
        }
    }

    private static double? Percent(double v) => double.IsFinite(v) ? Math.Round(Math.Clamp(v,0,100),1) : null;

    private double? GpuLoad()
    {
        // 按物理 GPU 和引擎合并各进程读数，显示最忙引擎。缺失数据不计为零。
        if (gpu==0) return null;
        uint size=0;
        if(PdhGetFormattedCounterArrayW(gpu,DoubleFormat,ref size,out _,0)!=0x800007D2 || size==0 || size>16_777_216) return null;
        var ptr=Marshal.AllocHGlobal((int)size);
        try {
            if(PdhGetFormattedCounterArrayW(gpu,DoubleFormat,ref size,out var count,ptr)!=0) return null;
            var totals=new Dictionary<string,double>();
            var stride=Marshal.SizeOf<Instance>();
            for(int i=0;i<count && (i+1)*stride<=size;i++) {
                var item=Marshal.PtrToStructure<Instance>(ptr+i*stride);
                if(item.Data.Status>1 || item.Name==0) continue;
                string name=Marshal.PtrToStringUni(item.Name)??"";
                int p=name.IndexOf("luid_",StringComparison.OrdinalIgnoreCase);
                if (p<0) continue;
                string engine=name[p..].Split('#')[0];
                totals[engine]=totals.GetValueOrDefault(engine)+item.Data.Value;
            }
            return totals.Count==0?null:Percent(totals.Values.Max());
        } finally { Marshal.FreeHGlobal(ptr); }
    }

    public Sample Read()
    {
        double? cpu=null, ram=null, disk=null, gpuValue=null;
        if(GetSystemTimes(out var idle,out var kernel,out var user)){
            ulong total=kernel+user;
            if (prevTotal>0 && total>prevTotal && idle>=prevIdle)
                cpu=Percent(100d*(1d-(double)(idle-prevIdle)/(total-prevTotal)));
            prevIdle=idle;prevTotal=total;
        }
        Memory memory=new(){Size=(uint)Marshal.SizeOf<Memory>()};
        if(GlobalMemoryStatusEx(ref memory)&&memory.Total>0)
            ram=Percent(100d*(memory.Total-memory.Available)/memory.Total);
        if(query!=0 && PdhCollectQueryData(query)==0) {
            if(primed) {
                if (idleDisk!=0 && PdhGetFormattedCounterValue(idleDisk,DoubleFormat,0,out var v)==0 && v.Status<=1) disk=Percent(100-v.Value);
                gpuValue=GpuLoad();
            }
            primed=true;
        }
        return new Sample(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),cpu,ram,gpuValue,disk,(long)memory.Total);
    }

    public static object[] Drives()
    {
        var list = new List<object>();
        foreach(var drive in DriveInfo.GetDrives()) {
            try {
                if(drive.DriveType!=DriveType.Fixed || !drive.IsReady || drive.TotalSize<=0) continue;
                list.Add(new { name=drive.Name.TrimEnd('\\'), title=drive.VolumeLabel, total=drive.TotalSize, free=drive.TotalFreeSpace,
                    system=drive.Name.Equals(Path.GetPathRoot(Environment.SystemDirectory),StringComparison.OrdinalIgnoreCase) });
            } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) {}
        }
        return list.ToArray();
    }
    public void Dispose(){if(query!=0){PdhCloseQuery(query);query=0;}}
}
