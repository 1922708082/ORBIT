using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.Json;

namespace Orbit;

internal static class ToolChecks
{
    // 只使用本次自检创建的文件，覆盖透明通道、缩放、取消、重名和空值。
    public static string[] Batch(string folder){
        var first=Path.Combine(folder,"夜空.png");
        var second=Path.Combine(folder,"副本","夜空.png");
        var invalid=Path.Combine(folder,"损坏.png");
        var source=new byte[1600*800*4];
        for(int i=source.Length/2;i<source.Length;i+=4){source[i]=255;source[i+3]=255;}
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1600,800,96,96,PixelFormats.Bgra32,null,source,6400)));
        using(var output=File.Create(first))png.Save(output);
        File.Copy(first,second);
        File.WriteAllText(invalid,"ORBIT");
        string[] paths=[first,second,invalid,Path.Combine(folder,"示例.txt")];
        var result=ImageBatch.Run(paths,folder,new("jpg",1280,88),default);
        if(result.Count!=2||result.Errors.Length!=1||result.Ignored!=1||!File.Exists(Path.Combine(result.Folder!,"夜空 (2).jpg")))
            throw new InvalidOperationException("批量转换结果异常 "+JsonSerializer.Serialize(result));
        static byte[] Read(string path,int width,int height){
            using var file=File.OpenRead(path);
            var frame=BitmapDecoder.Create(file,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
            if(frame.PixelWidth!=width||frame.PixelHeight!=height)throw new InvalidOperationException("图片尺寸异常");
            var pixels=new byte[width*height*4];
            new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0).CopyPixels(pixels,width*4,0);
            return pixels;
        }
        var jpg=Read(Path.Combine(result.Folder!,"夜空.jpg"),1280,640);
        if(jpg[0]<249||jpg[1]<249||jpg[2]<249||jpg[^4]<248||jpg[^3]>5)throw new InvalidOperationException("JPG 白色背景或色彩转换异常");
        var outputPng=ImageBatch.Run([first],folder,new("png",0,95),default);
        var rgba=Read(Path.Combine(outputPng.Folder!,"夜空.png"),1600,800);
        if(!source.SequenceEqual(rgba)||!source.SequenceEqual(Read(first,1600,800)))throw new InvalidOperationException("透明通道或原图发生变化");
        var roundTrip=ImageBatch.Run([Path.Combine(result.Folder!,"夜空.jpg")],folder,new("png",1920,90),default);
        if(roundTrip.Count!=1)throw new InvalidOperationException("JPG 读取失败 "+JsonSerializer.Serialize(roundTrip));
        Read(Path.Combine(roundTrip.Folder!,"夜空.png"),1280,640);
        var bmp=Path.Combine(folder,"位图.bmp");
        var bitmap=new BmpBitmapEncoder();bitmap.Frames.Add(png.Frames[0]);
        using(var output=File.Create(bmp))bitmap.Save(output);
        var fromBmp=ImageBatch.Run([bmp],folder,new("png",1280,90),default);
        if(fromBmp.Count!=1)throw new InvalidOperationException("BMP 读取失败");
        Read(Path.Combine(fromBmp.Folder!,"位图.png"),1280,640);
        var canceled=ImageBatch.Run(paths,folder,new("jpg",0,80),new CancellationToken(true));
        if(!canceled.Canceled||canceled.Folder!=null||canceled.Count!=0)throw new InvalidOperationException("取消图片任务失败");
        return [first,second];
    }
    public static void Changes(string folder,ScanResult first){
        var second=LocalTools.Measure(folder,default);
        var delta=LocalTools.Compare(first,second);
        if(delta==null||delta.Files!=1||delta.Size!=new FileInfo(Path.Combine(folder,"示例.zip")).Length||delta.Changes.Length!=1)
            throw new InvalidOperationException("目录占用变化错误");
        if(LocalTools.Compare(first,second with {Limited=true})!=null||LocalTools.Compare(first with {Skipped=1},second)!=null)
            throw new InvalidOperationException("统计不完整时误报变化");
        var reversed=LocalTools.Compare(second,first);
        if(reversed?.Size != -delta.Size||reversed.Files!=-1)throw new InvalidOperationException("文件减少时差值错误");
    }
    public static void Export(string folder,CaptureRecord[] sets){
        if(sets.Length!=2)throw new InvalidOperationException("未选择对比组。");
        var path=Path.Combine(folder,"性能.csv");
        sets[1].Samples[0]=sets[1].Samples[0] with {Gpu=null};
        SnapshotExport.Save(path,sets);
        var rows=File.ReadAllLines(path);
        if(rows.Length!=sets.Sum(s=>s.Samples.Length)+1||rows[1].Split(',').Length!=8||
            rows[1+sets[0].Samples.Length].Split(',')[4]!="")throw new InvalidOperationException("CSV 行数、列数或空白读数错误");
        try{SnapshotExport.Save(path,sets);throw new InvalidOperationException("覆盖了同名 CSV");}catch(IOException){}
    }
}
