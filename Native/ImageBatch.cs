using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Orbit;

internal record ImageOptions(string Format,int Edge,int Quality);
internal record ImageResult(string? Folder,int Count,long Size,int Ignored,string[] Errors,bool Canceled);

internal static class ImageBatch
{
    static bool Accepted(string file)=>Path.GetExtension(file).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp";
    public static ImageResult Run(string[] paths,string destination,ImageOptions options,CancellationToken cancel,IProgress<WorkStatus>? progress=null){
        if(options.Format is not ("jpg" or "png")||options.Edge is not (0 or 1280 or 1920 or 2560 or 3840)||options.Quality is <40 or >100)
            throw new ArgumentException("请检查图片格式、尺寸和质量。");
        var images=paths.Where(Accepted).ToArray();
        if(images.Length==0)throw new InvalidOperationException("请添加 JPG、PNG 或 BMP 图片。");
        var suffix=Guid.NewGuid().ToString("N")[..6];
        var folder=Path.Combine(destination,"ORBIT-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+suffix);
        var errors=new List<string>();
        int count=0;long size=0,nextUpdate=0;
        progress?.Report(new("image",0,images.Length));
        for(int i=0;i<images.Length;i++){
            if(cancel.IsCancellationRequested)break;
            var path=images[i];
            try{
                var encoder=Prepare(path,options);
                cancel.ThrowIfCancellationRequested();
                Directory.CreateDirectory(folder);
                var stem=Path.GetFileNameWithoutExtension(path);
                var output=Path.Combine(folder,stem+"."+options.Format);
                for(int k=2;File.Exists(output);k++)output=Path.Combine(folder,stem+" ("+k+")."+options.Format);
                var part=Path.Combine(folder,Guid.NewGuid().ToString("N")+".part");
                bool created=false;
                try{
                    long length;
                    using(var file=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        created=true;encoder.Save(file);length=file.Length;
                    }
                    cancel.ThrowIfCancellationRequested();
                    File.Move(part,output,false);created=false;size+=length;count++;
                }finally{
                    if(created)try{File.Delete(part);}catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }catch(OperationCanceledException)when(cancel.IsCancellationRequested){break;}
            catch(Exception ex)when(ex is IOException or InvalidDataException or NotSupportedException or InvalidOperationException or ArgumentException
                or UnauthorizedAccessException or FormatException or System.Runtime.InteropServices.COMException){
                errors.Add(Path.GetFileName(path)+" · "+ex.Message);
            }
            if(i+1==images.Length||Environment.TickCount64>=nextUpdate){
                progress?.Report(new("image",i+1,images.Length));nextUpdate=Environment.TickCount64+80;
            }
        }
        return new(count>0?folder:null,count,size,paths.Length-images.Length,errors.ToArray(),cancel.IsCancellationRequested);
    }

    static BitmapEncoder Prepare(string path,ImageOptions options){
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        BitmapDecoder decoder=Path.GetExtension(path).ToLowerInvariant() switch{
            ".png"=>new PngBitmapDecoder(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.None),
            ".bmp"=>new BmpBitmapDecoder(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.None),
            _=>new JpegBitmapDecoder(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.None)
        };
        if(decoder.Frames.Count!=1)throw new InvalidDataException("仅支持单幅图片。");
        var frame=decoder.Frames[0];
        var longest=Math.Max(frame.PixelWidth,frame.PixelHeight);
        if(longest>32768||(long)frame.PixelWidth*frame.PixelHeight>36000000)
            throw new NotSupportedException("图片超过 3600 万像素或长边超过 32768 像素。");
        var scale=options.Edge==0?1:Math.Min(1,options.Edge/(double)longest);
        // 先按相机方向旋转，再将像素写入新图片，避免把原始定位等元数据带到副本上。
        int orientation=1;
        if(decoder is JpegBitmapDecoder && frame.Metadata is BitmapMetadata meta &&
            meta.GetQuery("/app1/ifd/{ushort=274}") is ushort value)orientation=value;
        var transforms=new TransformGroup();
        transforms.Children.Add(new ScaleTransform(orientation is 2 or 5 or 7?-scale:scale,orientation==4?-scale:scale));
        var angle=orientation switch{3=>180,5 or 8=>270,6 or 7=>90,_=>0};
        if(angle!=0)transforms.Children.Add(new RotateTransform(angle));
        BitmapSource source=transforms.Value.IsIdentity?frame:new TransformedBitmap(frame,transforms);
        var jpg=options.Format=="jpg";
        var format=jpg?PixelFormats.Pbgra32:PixelFormats.Bgra32;
        if(source.Format!=format)source=new FormatConvertedBitmap(source,format,null,0);
        int w=source.PixelWidth,h=source.PixelHeight,stride=w*4;
        var pixels=new byte[stride*h];
        source.CopyPixels(pixels,stride,0);
        if(jpg){
            // 预乘透明度的颜色叠加到白底，避免透明像素转为黑色。
            for(int i=0;i<pixels.Length;i+=4){
                int white=255-pixels[i+3];
                if(white==0)continue;
                for(int c=i;c<i+3;c++)pixels[c]=(byte)Math.Min(255,pixels[c]+white);
                pixels[i+3]=255;
            }
        }
        var output=BitmapSource.Create(w,h,96,96,jpg?PixelFormats.Bgr32:PixelFormats.Bgra32,null,pixels,stride);
        BitmapEncoder encoder=jpg?new JpegBitmapEncoder{QualityLevel=options.Quality}:new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(output));
        return encoder;
    }
}
