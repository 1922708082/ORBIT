#if PROMO_CAPTURE
using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Globalization;

namespace Orbit;

// 仅在制作宣传片的独立构建中启用。逐帧输入本地 LRC 和绝对时间，不控制系统播放器。
internal static class IslandFilm
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length != 8) throw new ArgumentException("需要 LRC、输出目录、曲名、歌手、总秒数、起始帧、结束帧和帧率");
        var sheet = LyricSheet.Parse(File.ReadAllText(args[0])) ?? throw new InvalidDataException("缺少同步歌词");
        var dir = Directory.CreateDirectory(args[1]).FullName;
        var duration = int.Parse(args[4],CultureInfo.InvariantCulture);
        var start = int.Parse(args[5],CultureInfo.InvariantCulture);
        var end = int.Parse(args[6],CultureInfo.InvariantCulture);
        var fps = int.Parse(args[7],CultureInfo.InvariantCulture);
        if (fps is < 24 or > 120 || start < 0 || end <= start || end > duration*fps+fps) throw new ArgumentOutOfRangeException();
        using var resource=typeof(IslandFilm).Assembly.GetManifestResourceStream("web/orbit.png")!;
        var planet=new PngBitmapDecoder(resource,BitmapCreateOptions.None,BitmapCacheOption.OnLoad).Frames[0];
        var square=new CroppedBitmap(planet,new Int32Rect(1880,0,480,480));
        var jpeg=new JpegBitmapEncoder{QualityLevel=96};
        jpeg.Frames.Add(BitmapFrame.Create(square));
        using var data=new MemoryStream();
        jpeg.Save(data);
        File.WriteAllBytes(Path.Combine(dir,"cover.jpg"),data.ToArray());
        var song=new TrackInfo(args[2],args[3],true,true,true,true,0,duration,
            "data:image/jpeg;base64,"+Convert.ToBase64String(data.ToArray()),CanSeek:true,Token:17);
        var island = new IslandScene();
        var size = new Size(IslandScene.Span,IslandScene.Depth);
        island.Measure(size);
        island.Arrange(new Rect(size));
        // 4K 分镜里最宽的原生控件帧为 2556 像素。直接在 672 dpi 栅格化文字和圆角。
        const int scale = 7;
        var bmp = new RenderTargetBitmap((int)size.Width*scale,(int)size.Height*scale,96*scale,96*scale,PixelFormats.Pbgra32);
        void Save(string folder,int frame) {
            island.Advance(1d/fps);
            island.UpdateLayout();
            bmp.Clear();
            bmp.Render(island);
            var enc=new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var stream=File.Create(Path.Combine(folder,$"{frame:D5}.png"));
            enc.Save(stream);
        }
        // 空闲、专注、倒计时、收起、音乐共享一个弹簧状态，跨镜头保持衔接。
        const double beat=60/85.6;
        int intro=start-(int)Math.Round(16*beat*fps);
        for (int i=intro; i<start; i++) {
            double t=(double)(i-intro)/fps;
            if (t<4*beat || t>=14*beat) island.SetState(LiveState.Empty);
            else if (t<6*beat) island.SetState(LiveState.Empty with {WindowsFocus=true});
            else island.SetState(new(new(1500,1500-(int)(t-6*beat),false),null,false,null));
            island.Expanded=t>=8*beat && t<12*beat;
            Save(dir,i);
        }
        for (int i=start; i<end; i++) {
            double t=(double)i/fps;
            island.SetState(new(null,null,true,song with {Position=t,Lyric=sheet.Cue(t,duration,0)}));
            island.Expanded = (double)(i-start)/fps >= 2*beat;
            Save(dir,i);
        }
        // 计时器分镜全程保留正在播放的音乐小岛，避免混入自检曲目。
        var timers = Directory.CreateDirectory(Path.Combine(dir,"timer")).FullName;
        island = new IslandScene();
        island.Measure(size);
        island.Arrange(new Rect(size));
        for(int i=0; i<12*fps; i++) {
            double t=(double)i/fps;
            island.SetState(new(null,null,true,song with{Position=79.18+t},Clock:new(720,720-i/fps,false,true)));
            island.Expanded=t>=3*beat && t<14*beat;
            Save(timers,i);
        }
    }
}
#endif
