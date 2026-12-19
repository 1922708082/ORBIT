using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Orbit;

// 以屏幕顶边中心为锚点。外轮廓使用保留速度的弹簧，反向操作不重启动画。
internal sealed class Spring(double value,double decay=18.5,double frequency=15)
{
    public double Value=value,Target=value;
    double speed;
    public bool Step(double dt,bool motion){
        if(!motion){Value=Target;speed=0;return false;}
        // 欠阻尼弹簧的解析解。屏幕刷新率不改变时序，转向时保留当前速度。
        var t=Math.Clamp(dt,0,.15);
        var offset=Value-Target;
        var b=(speed+decay*offset)/frequency;
        var cos=Math.Cos(frequency*t);var sin=Math.Sin(frequency*t);
        var next=offset*cos+b*sin;
        var atten=Math.Exp(-decay*t);
        Value=Target+atten*next;
        speed=atten*(frequency*(b*cos-offset*sin)-decay*next);
        if(Math.Abs(Target-Value)<.025&&Math.Abs(speed)<.4){Value=Target;speed=0;return false;}
        return true;
    }
}

internal enum Face { System, Timer, Music, Work, Notice, Drop, Game, Focus }
internal sealed class IslandScene:FrameworkElement
{
    public const double Span=374,Depth=212;
    public const double RestWidth=116,RestHeight=34;
    public bool Expanded,Dragging;
    public bool Motion {get;set{dirty|=field!=value;field=value;}}=true;
    public bool Pinned {get;set{dirty|=field!=value;field=value;}}
    public string Hover {get;set{dirty|=field!=value;field=value;}}="";
    public FrameReport? Game {
        get;
        set{
            dirty|=field?.Fresh!=value?.Fresh||field?.Current!=value?.Current||
                Expanded&&(field?.Low!=value?.Low||field?.Stutters!=value?.Stutters);
            field=value;
        }
    }
    public LiveState State=LiveState.Empty;
    public Feedback? Message;
    public Face? Chosen;
    public double? Scrub {get;set{dirty|=field.HasValue!=value.HasValue;field=value;}}
    public double Fraction(Point pt)=>Math.Clamp((pt.X-(Span-W.Value)/2-23)/(W.Value-46),0,1);
    public bool HasActivity=>Game!=null||State.Active||Expanded&&Chosen==Face.Music&&State.Track!=null;
    public readonly Spring W=new(RestWidth),H=new(RestHeight,15.8,12.2),Bubble=new(0,15,14);
    readonly ScaleTransform[] bars=[new(),new(),new(),new(),new()];
    readonly record struct View(Face Face,bool Open,Face? Extra,string? Variant=null,bool Lyrics=false);
    View current=new(Face.System,false,null);
    Face? bubbleFace;
    FocusState? bubbleFocus;
    DrawingGroup? previous;
    DrawingGroup? foreground,artwork;
    bool sharedArt;
    double mix=1,seconds=0;
    bool dirty=true,wasMoving;
    DrawingGroup? page;
    readonly List<(Rect Area,string Key)> targets=new();
    readonly List<(Rect Area,string Key)> buttons=new();
    readonly Dictionary<string,Geometry> icons=new();
    readonly Dictionary<string,Brush> colors=new();
    readonly Dictionary<(string,double,string,double,bool),FormattedText> textCache=new();
    DrawingContext dc=null!;
    const string White="#F8F8FA",Gray="#A2A2AB",Green="#45E49C",Blue="#70BCFF",Amber="#FFAC32",Pink="#FF6996";
    readonly Dictionary<(string,double),Pen> pens=new();
    readonly Pen edge=new(new LinearGradientBrush(Color.FromArgb(38,255,255,255),Color.FromArgb(17,255,255,255),90),.75);
    static readonly Typeface Regular=new(new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI"),FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
    static readonly Typeface Bold=new(new FontFamily("Segoe UI Variable Display, Microsoft YaHei UI"),FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal);
    string? art;
    BitmapImage? thumb;
    public IslandScene(){
        Width=Span;Height=Depth;SnapsToDevicePixels=false;edge.Freeze();light.Freeze();glow.Freeze();
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Ideal);
        foreach(var (name,path) in new Dictionary<string,string>{
            ["timer"]="M9 2H15 M12 2V5 M19 5L17 7 M12 9V14L15 16 M20 13A8 8 0 1 1 4 13A8 8 0 1 1 20 13",
            ["pause"]="M8 5V19M16 5V19",["play"]="M7 4L20 12L7 20Z",["stop"]="M6 6H18V18H6Z",
            ["music"]="M9 17V5L20 3V15M9 9L20 7M9 17A3.3 3 0 1 1 2.4 17A3.3 3 0 1 1 9 17M20 15A3.3 3 0 1 1 13.4 15A3.3 3 0 1 1 20 15",
            ["next"]="M4 5L15 12L4 19Z M19 5V19",["prev"]="M20 5L9 12L20 19Z M5 5V19",
            ["check"]="M4 12L9.5 17.5L20 6.5",["close"]="M6 6L18 18M6 18L18 6",
            ["back"]="M15 5L8 12L15 19",["up"]="M5 15L12 8L19 15",["focus"]="M12 3A9 9 0 1 0 21 12A7.5 7.5 0 0 1 12 3Z",
            ["camera"]="M8 6L10 3H14L16 6H20Q22 6 22 8V18Q22 20 20 20H4Q2 20 2 18V8Q2 6 4 6Z M16 13A4 4 0 1 1 8 13A4 4 0 1 1 16 13",
            ["file"]="M3 18V6Q3 4 5 4H10L12 7H19Q21 7 21 9V18Q21 20 19 20H5Q3 20 3 18ZM3 11H21",
            ["home"]="M4 4H20V20H4ZM4 10H20M10 10V20",
            ["down"]="M12 3V16L6 10M12 16L18 10M4 17V21H20V17"
        }){var g=Geometry.Parse(path);g.Freeze();icons[name]=g;}
    }

    View Resolve(){
        if(!HasActivity){Expanded=Pinned=false;Chosen=null;}
        var tab=Game!=null?Face.Game:State.Timer!=null?Face.Timer:State.Work!=null?Face.Work:
            State.Track!=null?Face.Music:State.WindowsFocus?Face.Focus:Face.System;
        Face? secondary=tab==Face.Game&&State.Timer!=null?Face.Timer:
            tab is Face.Game or Face.Timer&&State.Work!=null?Face.Work:
            tab is Face.Game or Face.Timer or Face.Work && State.Track!=null?Face.Music:null;
        if(Dragging)return new(Face.Drop,false,null);
        if(Message!=null)return new(Face.Notice,false,tab==Face.System?null:tab,Message.Title+Message.Detail);
        if(Expanded){
            var face=Chosen??tab;
            return new(face,true,null,face switch {
                Face.Timer=>State.Timer==null?"preset":"running",
                Face.Music=>State.Track?.Title,
                _=>null
            },face==Face.Music&&State.Track?.Lyric!=null);
        }
        return new(tab,false,secondary,tab==Face.Music&&State.Track?.Lyric!=null?"词":null);
    }
    (double Width,double Height) Dimensions(){
        if(current.Open)return current.Face switch{
            Face.Timer=>(284,86),Face.Focus=>(220,68),
            Face.Music=>State.Track?.Lyric==null?(316,126):(334,186),
            Face.Work=>(310,124),Face.Game=>(300,114),
            _=>(312,122)
        };
        return current.Face switch{
            Face.Notice=>(260,57),Face.Drop=>(234,56),Face.Work=>(174,38),
            Face.Game=>(119,35),Face.Timer=>(134,37),Face.Focus=>(116,35),
            Face.Music=>State.Track?.Lyric==null?(142,37):(250,37),
            _=>(RestWidth,RestHeight)
        };
    }
    public bool Advance(double dt){
        seconds+=dt;
        var next=Resolve();
        var changed=next!=current;
        if(changed&&(next with {Extra=current.Extra})!=current){
            // 同一首歌展开或收起时，封面和波形保持一份，跟随轮廓平移。
            sharedArt=artwork!=null&&next.Face==Face.Music&&State.Track!=null;
            previous=foreground;
            if(!sharedArt&&artwork!=null){
                var outgoing=new DrawingGroup();
                if(previous!=null)outgoing.Children.Add(previous);
                outgoing.Children.Add(artwork);previous=outgoing;
            }
            mix=0;Hover="";dirty=true;
        }
        current=next;
        (W.Target,H.Target)=Dimensions();
        Bubble.Target=current.Extra!=null?1:0;
        if(current.Extra!=null)bubbleFace=current.Extra;
        if(current.Extra==Face.Timer)bubbleFocus=State.Timer;
        bool mixing=mix<1;
        mix=Motion?Math.Min(1,mix+dt/.30):1;
        var moving=W.Step(dt,Motion)|H.Step(dt,Motion)|Bubble.Step(dt,Motion);
        bool wave=State.Track?.Playing==true&&(current.Face==Face.Music||current.Extra==Face.Music);
        bool scan=current.Open&&current.Face==Face.Work&&State.Work?.Total==0;
        if(wave||dirty||dt==0)for(int i=0;i<bars.Length;i++)
            bars[i].ScaleY=wave&&Motion ? .67+.23*Math.Sin(seconds*8-i*1.38)+.10*Math.Cos(seconds*13+i):.4;
        // 文字、按钮和封面可以保留。逐帧只推动音柱、歌词裁剪、进度与扫描光条。
        if(current.Face==Face.Music&&State.Track is {} track)UpdateMusic(track);
        if(scan&&sweep!=null)sweep.X=Motion?97*Math.Sin(seconds*4):0;
        if(dirty||moving||wasMoving||mixing||changed)InvalidateVisual();
        wasMoving=moving;
        bool entering=current.Face==Face.Music&&State.Track?.Lyric!=null&&seconds-lineSince<.35;
        return Motion&&(moving||mix<1||wave||scan||entering);
    }
    public string Hit(Point p){
        for(int i=buttons.Count-1;i>=0;i--)if(buttons[i].Area.Contains(p))return buttons[i].Key;
        return "";
    }
    public void SetState(LiveState state){
        if(state.Track?.Lyric!=State.Track?.Lyric)lineSince=seconds;
        if(Expanded&&Chosen==null&&current.Face==Face.Music&&state.Track!=null&&State.Track?.Playing==true&&!state.Track.Playing)Chosen=Face.Music;
        var before=State.Track;var after=state.Track;
        // 系统播放器反复上报同一首歌的时间，不应触发整块重画。
        dirty|=state.Timer!=State.Timer||state.Work!=State.Work||state.WindowsFocus!=State.WindowsFocus||
            before?.Playing!=after?.Playing||before?.Token!=after?.Token||before?.Title!=after?.Title||
            before?.Artist!=after?.Artist||before?.Duration!=after?.Duration||before?.Lyric!=after?.Lyric||
            before?.Cover!=after?.Cover||before?.CanSeek!=after?.CanSeek||before?.CanPlay!=after?.CanPlay||
            before?.Prev!=after?.Prev||before?.Next!=after?.Next;
        State=state;
        if(Chosen==Face.Work&&state.Work==null)Chosen=null;
        if(Chosen==Face.Music&&state.Track==null||Chosen==Face.Timer&&state.Timer==null)Chosen=null;
        if(art==state.Track?.Cover)return;
        art=state.Track?.Cover;thumb=null;
        if(art==null)return;
        try{
            var bytes=Convert.FromBase64String(art[(art.IndexOf(',')+1)..]);
            using var input=new MemoryStream(bytes);
            var bmp=new BitmapImage();
            bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;bmp.DecodePixelWidth=96;bmp.StreamSource=input;bmp.EndInit();bmp.Freeze();thumb=bmp;
        }catch(FormatException){}catch(IOException){}catch(NotSupportedException){}
    }
    Brush ColorOf(string code){
        if(!colors.TryGetValue(code,out var b)){b=(Brush)new BrushConverter().ConvertFromString(code)!;b.Freeze();colors[code]=b;}
        return b;
    }
    Pen Line(string c,double w){
        if(!pens.TryGetValue((c,w),out var pen)){
            pen=new Pen(ColorOf(c),w){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
            pen.Freeze();pens.Add((c,w),pen);
        }
        return pen;
    }
    void Box(double x,double y,double w,double h,double r,string c)=>dc.DrawRoundedRectangle(ColorOf(c),null,new Rect(x,y,w,h),r,r);
    void Text(string s,double x,double y,double font,string c=White,bool bold=false,double max=0,bool center=false){
        var key=(s,font,c,max,bold);
        if(!textCache.TryGetValue(key,out var ft)){
            if(textCache.Count>=420)textCache.Clear();
            ft=new FormattedText(s.Replace('\n',' ').Replace('\r',' '),CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
                bold?Bold:Regular,font,ColorOf(c),VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if(max>0){ft.MaxTextWidth=max;ft.MaxLineCount=1;ft.Trimming=TextTrimming.CharacterEllipsis;}
            textCache.Add(key,ft);
        }
        dc.DrawText(ft,new Point(x-(center?ft.Width/2:0),y-ft.Height/2));
    }
    void Icon(string key,double x,double y,double size,string c=White){
        if(!icons.TryGetValue(key,out var geo))geo=icons["check"];
        dc.PushTransform(new TranslateTransform(x-size/2,y-size/2));
        dc.PushTransform(new ScaleTransform(size/24,size/24));
        dc.DrawGeometry(key is "play" or "stop"?ColorOf(c):null,Line(c,key=="pause"?4:2),geo);
        dc.Pop();dc.Pop();
    }
    void Ring(double x,double y,double r,double f,string c,double weight=3){
        dc.DrawEllipse(null,Line("#323238",weight),new Point(x,y),r,r);
        if(f<=0)return;
        var a=2*Math.PI*Math.Min(.99999,f);
        var segment=new StreamGeometry();
        using(var ctx=segment.Open()){
            ctx.BeginFigure(new Point(x,y-r),false,false);
            ctx.ArcTo(new Point(x+r*Math.Sin(a),y-r*Math.Cos(a)),new Size(r,r),0,f>.5,SweepDirection.Clockwise,true,false);
        }
        dc.DrawGeometry(null,Line(c,weight),segment);
    }
    void Wave(double x,double y,string color){
        dc.PushTransform(new TranslateTransform(x,y));
        for(int i=0;i<bars.Length;i++){
            var height=i switch{0=>9,1=>16,2=>22,3=>14,_=>8};
            dc.PushTransform(bars[i]);Box(i*4.1,-height*.5,2.5,height,1.25,color);dc.Pop();
        }
        dc.Pop();
    }
    void Glyph(string key,string icon,double x,double y,string color=Gray){
        buttons.Add((new Rect(x-17,y-17,34,34),key));
        if(Hover==key)Box(x-16,y-16,32,32,16,"#222225");
        Icon(icon,x,y,18,Hover==key?White:color);
    }
    void Button(string key,string icon,string label,double x,double y,double w,double h,string color=White,bool filled=false,bool disabled=false){
        var hit=new Rect(x,y,w,h);
        if(!disabled)buttons.Add((hit,key));
        if(disabled)dc.PushOpacity(.3);
        Box(x,y,w,h,h/2,filled?color:Hover==key?"#333336":"#1C1C1E");
        var ink=filled?"#09090C":color;var cy=y+h/2;
        if(label.Length==0)Icon(icon,x+w/2,cy,19,ink);
        else if(icon.Length==0)Text(label,x+w/2,cy,13,ink,true,0,true);
        else{var center=x+w/2;Icon(icon,center-label.Length*6.5-3,cy,16,ink);Text(label,center-label.Length*6.5+10,cy,12.5,ink,true);}
        if(disabled)dc.Pop();
    }
    static string Clock(int sec)=>sec>=3600?$"{sec/3600}:{sec/60%60:00}:{sec%60:00}":$"{sec/60:00}:{sec%60:00}";
    void TimerCircle(double x,double y,double r,FocusState f){
        Ring(x,y,r,(double)f.Left/f.Total,Amber,r>18?4:2.5);
        Icon(f.Paused?"pause":"timer",x,y,r*1.16,Amber);
    }
    void Cover(double x,double y,double side){
        if(thumb==null){Box(x,y,side,side,side*.25,"#472039");Icon("music",x+side/2,y+side/2,side*.58,Pink);return;}
        var bounds=new Rect(x,y,side,side);
        dc.PushClip(new RectangleGeometry(bounds,side*.22,side*.22));dc.DrawImage(thumb,bounds);dc.Pop();
    }

    void Small(Face face,double width,double h){
        var mid=h/2;
        if(face==Face.Notice && Message is {} msg){
            var c=msg.Icon=="timer"?Amber:msg.Icon=="close"?Pink:Green;
            Icon(msg.Icon,28,mid,22,c);
            Text(msg.Title,52,mid-9,13.5,White,true,width-68);
            Text(msg.Detail,52,mid+10,11.5,Gray,false,width-68);
        }else if(face==Face.Drop){
            Icon("down",36,mid,22,Blue);Text("松开以添加到文件工坊",60,mid,14,White,true);
        }else if(face==Face.Timer&&State.Timer is {} f){
            TimerCircle(20,mid,9,f);
            Text(Clock(f.Left),width-47,mid,f.Left>=3600?14:16,Amber,true,0,true);
        }else if(face==Face.Game&&Game is {} fps){
            dc.DrawEllipse(ColorOf(fps.Fresh?Green:Gray),null,new Point(17,mid),3.1,3.1);
            Text(fps.Current?.ToString("0")??"—",52,mid,16,White,true,0,true);
            Text("FPS",79,mid,11.5,Gray,true);
        }else if(face==Face.Music&&State.Track is {} song){
            if(song.Lyric!=null)Sing(song,width/2,mid,width-84,13);
        }else if(face==Face.Focus){
            Icon("focus",22,mid,17,"#BEA8FF");Text("专注中",47,mid,13,White,true);
        }else if(face==Face.Work&&State.Work is {} work){
            var val=work.Kind=="scan"?work.Done+" 项":work.Total>0?Math.Min(99,work.Done*100/work.Total)+"%":"准备中";
            Icon("file",21,mid,17,Blue);
            Text(WorkName(work),38,mid,12.5,White,true);
            Text(val,width-44,mid,13,Blue,true,0,true);
        }
    }
    static string WorkName(WorkStatus w)=>w.Kind switch{"scan"=>"统计目录","image"=>"图片转换",_=>"压缩文件"};
    void Big(Face page){
        if(page==Face.Timer)TimerView();
        else if(page==Face.Music)MusicView();
        else if(page==Face.Focus){
            Icon("focus",32,34,22,"#BEA8FF");Text("Windows 专注中",53,34,14,White,true);Glyph("fold","up",193,34);
        }
        else if(page==Face.Game&&Game is {} game){
            Glyph("fold","up",25,35);
            Text("当前 FPS",86,21,11,Gray,false,0,true);Text(game.Current?.ToString("0")??"—",86,44,19,Green,true,0,true);
            Text("1% Low",166,21,11,Gray,false,0,true);
            Text(game.Low?.ToString("0.0")??$"{game.Count}/100",166,44,game.Low==null?13:17,White,true,0,true);
            Text("慢帧",243,21,11,Gray,false,0,true);Text(game.Stutters.ToString(),243,44,19,White,true,0,true);
            Button("frameStop","","停止采集",18,66,126,33);
            Button("game","","查看分析",153,66,129,33,Blue);
        }
        else if(page==Face.Work&&State.Work is {} job){
            Glyph("fold","up",26,29);
            Text(WorkName(job),51,29,15,White,true);
            Text(job.Kind=="scan"?job.Done+" 个文件":job.Total>0?Math.Min(99,job.Done*100/job.Total)+"%":"准备中",249,29,13,Blue,true,0,true);
            Box(23,52,264,4,2,"#26262B");
            if(job.Total>0)Box(23,52,264*Math.Min(1,(double)job.Done/job.Total),4,2,Blue);
            else{
                sweep=new TranslateTransform(Motion?97*Math.Sin(seconds*4):0,0);
                dc.PushTransform(sweep);Box(120,52,70,4,2,Blue);dc.Pop();
            }
            Button("cancel","","取消",21,72,128,34);Button(job.Kind=="scan"?"disk":"files","","查看详情",159,72,130,34,Blue);
        }
        if(Pinned)Box(W.Target/2-9,5,18,2,1,"#8E8E93");
    }
    void TimerView(){
        if(State.Timer is {} f){
            Glyph("fold","up",24,43);
            TimerCircle(61,43,14,f);
            Text(Clock(f.Left),84,43,f.Left>=3600?21:26,Amber,true);
            if(f.SystemTimer){
                Button("openClock","","系统时钟",184,24,84,38,Amber);return;
            }
            Button("toggle",f.Paused?"play":"pause","",183,23,40,40,Amber,true);
            Button("stop","stop","",229,23,40,40);
        }
    }
    readonly LinearGradientBrush light=new(new GradientStopCollection{
        new(Color.FromRgb(122,242,255),0),new(Color.FromRgb(197,178,255),.48),new(Color.FromRgb(255,151,199),1)
    },0);
    readonly RadialGradientBrush glow=new(Color.FromArgb(64,131,79,225),Color.FromArgb(0,85,53,184));
    double lineSince;
    TranslateTransform? sweep;
    sealed class LyricLayer(double width,double max,double height){
        public readonly TranslateTransform Slide=new(),Halo=new();
        public readonly RectangleGeometry Reveal=new();
        public readonly DrawingGroup Words=new();
        public void Update(double part,double shift){
            Slide.X=-Math.Max(0,width-max)*Math.Clamp((part-.08)/.84,0,1);
            Slide.Y=shift*7;
            Halo.X=(part-.5)*max*.46;
            Words.Opacity=1-shift*.7;
            Reveal.Rect=new Rect(-1,0,width*part+1,height);
        }
    }
    LyricLayer? line;
    RectangleGeometry? progressFill;
    EllipseGeometry? progressKnob;
    int elapsedSeconds=-1;
    double played,highlight,entry;
    void UpdateMusic(TrackInfo track){
        var position=track.At(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        if(track.Lyric is {} cue){
            highlight=Motion?cue.Progress(position):1;
            entry=Motion?Math.Pow(1-Math.Clamp((seconds-lineSince)/.35,0,1),3):0;
            if(!dirty)line?.Update(highlight,entry);
        }
        if(!current.Open||track.Duration<=0)return;
        played=Scrub??position/track.Duration;
        int now=(int)(played*track.Duration);
        if(now!=elapsedSeconds){elapsedSeconds=now;dirty=true;}
        if(!dirty&&progressFill!=null){
            double y=H.Target-64,width=(W.Target-46)*played;
            progressFill.Rect=new Rect(23,y,width,3);
            if(progressKnob!=null)progressKnob.Center=new Point(23+width,y+1.5);
        }
    }
    (string Text,double Font,bool Motion) lyricKey;
    FormattedText? dimLine,brightLine;
    void Sing(TrackInfo t,double x,double y,double max,double font){
        var cue=t.Lyric!;
        var text=cue.Text.Length>0?cue.Text:"♪  ·  ·  ·";
        if(lyricKey!=(text,font,Motion)){
            lyricKey=(text,font,Motion);
            FormattedText Make(Brush brush){
                var label=new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,Bold,font,brush,VisualTreeHelper.GetDpi(this).PixelsPerDip);
                if(!Motion){label.MaxTextWidth=max;label.MaxLineCount=1;label.Trimming=TextTrimming.CharacterEllipsis;}
                return label;
            }
            dimLine=Make(ColorOf("#C0BDCD"));brightLine=Make(light);
        }
        var width=dimLine!.Width;
        line=new LyricLayer(width,max,2*font);
        line.Update(highlight,entry);
        dc.PushTransform(line.Halo);
        dc.DrawEllipse(glow,null,new Point(x,y),max*.6,font*2.4);
        dc.Pop();
        dc.PushClip(new RectangleGeometry(new Rect(x-max/2,y-font,max,2*font)));
        dc.PushTransform(new TranslateTransform(x-Math.Min(max,width)/2,y-font));
        dc.PushTransform(line.Slide);
        using(var words=line.Words.Open()){
            var point=new Point(0,font-dimLine.Height/2);
            words.DrawText(dimLine,point);
            words.PushClip(line.Reveal);
            words.DrawText(brightLine,point);
            words.Pop();
        }
        dc.DrawDrawing(line.Words);dc.Pop();dc.Pop();dc.Pop();
    }
    void MusicView(){
        if(State.Track is not {} t)return;
        Glyph("fold","up",24,31);
        double w=W.Target,mid=w/2,seek=H.Target-64;
        Text(t.Title,95,22,14.5,White,true,w-150);
        Text(t.Artist.Length>0?t.Artist:t.Playing?"正在播放":"已暂停",95,42,11.5,Gray,false,w-150);
        if(t.Lyric is {} cue){
            Sing(t,mid,77,w-48,17);
            Text(cue.Next,mid,102,12,Gray,false,w-52,true);
        }
        if(t.Duration>0){
            Box(23,seek,w-46,3,1.5,"#333338");
            if(t.CanSeek)buttons.Add((new Rect(18,seek-9,w-36,20),"seek"));
            progressFill=new RectangleGeometry(new Rect(23,seek,(w-46)*played,3),1.5,1.5);
            dc.DrawGeometry(light,null,progressFill);
            if(t.CanSeek){
                double radius=Scrub!=null||Hover=="seek"?5:3.1;
                progressKnob=new EllipseGeometry(new Point(23+(w-46)*played,seek+1.5),radius,radius);
                dc.DrawGeometry(Brushes.White,null,progressKnob);
            }
            Text(Clock(elapsedSeconds),38,seek+30,t.Duration>=3600?9:10.5,Scrub!=null?White:Gray,false,0,true);
        }
        Button("prev","prev","",mid-80,seek+14,34,34,White,false,!t.Prev);
        Button("media",t.Playing?"pause":"play","",mid-19,seek+12,38,38,White,true,!t.CanPlay);
        Button("next","next","",mid+46,seek+14,34,34,White,false,!t.Next);
        Button("lyrics","","词",w-54,seek+16,32,30,t.Lyric==null?Gray:"#BAACFF");
    }
    // 次要活动从右端拉出。颈部逐渐收细，直到两个圆角自然分离。
    static void Join(DrawingContext dc,double right,double mid,double offset,double amount){
        if(amount<=.03||amount>=.925)return;
        double left=right-9,end=right+offset;
        double arch=Math.Min(13,amount*26),far=14.8*amount;
        double pinch=Math.Min(arch,Math.Min(far,(.925-amount)*31));
        double neck=right+Math.Max(0,(offset-18.5*amount)*.5);
        var link=new StreamGeometry();
        using(var ctx=link.Open()){
            ctx.BeginFigure(new Point(left,mid-arch),true,true);
            ctx.BezierTo(new(left+5,mid-arch),new(neck-4,mid-pinch),new(neck,mid-pinch),true,false);
            ctx.BezierTo(new(neck+4,mid-pinch),new(end-6,mid-far),new(end,mid-far),true,false);
            ctx.LineTo(new(end,mid+far),true,false);
            ctx.BezierTo(new(end-6,mid+far),new(neck+4,mid+pinch),new(neck,mid+pinch),true,false);
            ctx.BezierTo(new(neck-4,mid+pinch),new(left+5,mid+arch),new(left,mid+arch),true,false);
        }
        dc.DrawGeometry(Brushes.Black,null,link);
    }
    internal int RenderCount {get;private set;}
    protected override void OnRender(DrawingContext context){
        RenderCount++;
        buttons.Clear();
        // 布局使用目标尺寸，弹簧只影响外部变换。保留局部命中框，避免缩放累计误差。
        if(dirty||page==null){
            page=new DrawingGroup();
            line=null;sweep=null;progressFill=null;progressKnob=null;
            using(var content=page.Open()){
                dc=content;
                if(current.Open)Big(current.Face);else Small(current.Face,W.Target,H.Target);
            }
            targets.Clear();targets.AddRange(buttons);
            dirty=false;
        }else buttons.AddRange(targets);
        var w=W.Value;var h=H.Value;
        var x=(Span-w)/2-21*Bubble.Value;const double y=8;
        var center=new Point(x+w/2,y+h/2);
        double radius=Math.Min(h/2,18+Math.Max(0,h-34)*.158);
        var bounds=new Rect(x,y,w,h);
        var surface=new RectangleGeometry(bounds,radius,radius);
        context.DrawRoundedRectangle(ColorOf("#19000000"),null,new Rect(x-1,y+2,w+2,h+1),radius+1,radius+1);
        context.DrawGeometry(Brushes.Black,edge,surface);

        // 所有内容以同一中心对齐。保留屏幕上真正显示的合成层，允许在淡入前再次转向。
        var card=new DrawingGroup();
        var progress=Math.Clamp((mix-.12)/.88,0,1);
        var ease=1-Math.Pow(1-progress,3);
        var scale=.88+.12*ease;
        using(var content=card.Open()){
            if(previous!=null&&mix<.48){
                content.PushOpacity(1-Math.Pow(mix/.48,.82));
                content.PushTransform(new ScaleTransform(1-mix*.18,1-mix*.18));
                content.DrawDrawing(previous);content.Pop();content.Pop();
            }else previous=null;
            content.PushOpacity(ease);
            content.PushTransform(new ScaleTransform(scale,scale));
            content.PushTransform(new TranslateTransform(-W.Target/2,-H.Target/2));
            content.DrawDrawing(page);
            content.Pop();content.Pop();content.Pop();
        }
        foreground=card;
        if(ease<.52)buttons.Clear();
        for(int i=0;i<buttons.Count;i++){
            var (box,key)=buttons[i];box.Scale(scale,scale);
            box.Offset(center.X-W.Target/2*scale,center.Y-H.Target/2*scale);box.Intersect(bounds);
            buttons[i]=(box,key);
        }
        context.PushClip(surface);
        context.PushTransform(new TranslateTransform(center.X,center.Y));
        context.DrawDrawing(card);
        artwork=null;
        if(current.Face==Face.Music&&State.Track!=null){
            double amount=Math.Clamp((h-37)/89,0,1);
            var layer=new DrawingGroup();
            using(var content=layer.Open()){
                dc=content;dc.PushOpacity(sharedArt?1:ease);
                Cover(-w/2+7+38*amount,-h/2+6.5+6.5*amount,24+14*amount);
                if(State.Track.Playing||current.Open)Wave(w/2-32-11*amount,-h/2+18.5+12.5*amount,Pink);
                else{
                    Icon("play",w/2-21-12*amount,-h/2+18.5+12.5*amount,16,Pink);
                    if(State.Track.CanPlay)buttons.Add((new Rect(center.X+w/2-39-12*amount,center.Y-h/2+3+12.5*amount,34,32),"media"));
                }
                dc.Pop();
            }
            artwork=layer;context.DrawDrawing(layer);
        }
        context.Pop();context.Pop();
        if(Bubble.Value>.01&&bubbleFace is {} extra){
            var b=Bubble.Value;var offset=24*b*b;var mx=x+w+offset;
            dc=context;dc.DrawEllipse(Brushes.Black,edge,new Point(mx,26.5),18.5*b,18.5*b);
            Join(dc,x+w,26.5,offset,b);
            dc.PushTransform(new ScaleTransform(b,b,mx,26.5));
            dc.PushOpacity(Math.Clamp((b-.38)*2,0,1));
            if(extra==Face.Timer&&bubbleFocus is {} f)TimerCircle(mx,26.5,10,f);
            else if(extra==Face.Music&&State.Track?.Playing!=true)Icon("play",mx,26.5,17,Pink);
            else if(extra==Face.Music)Wave(mx-9,26.5,Pink);
            else if(extra==Face.Game)Text("FPS",mx,26.5,10,Green,true,0,true);
            else Icon("file",mx,26.5,17,Blue);
            dc.Pop();dc.Pop();
            if(current.Extra!=null&&b>.6)buttons.Add((new Rect(mx-19,8,38,37),extra==Face.Timer?"timer":extra==Face.Music?"music":extra==Face.Game?"gameView":"job"));
        }
    }
}
