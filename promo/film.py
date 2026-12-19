"""ORBIT 发布片。自绘三维星球、轨道、数据和摄影机，直接合成自检控件帧及离线界面。"""
import argparse, math, os, subprocess, sys
from pathlib import Path
from functools import lru_cache
import numpy as np
from PIL import Image,ImageDraw,ImageFont
import moderngl as gl
import imageio_ffmpeg
base=Path(__file__).resolve().parents[1]
out=base/'artifacts/film'
ui=out/'ui'
p=argparse.ArgumentParser()
p.add_argument('--frames',type=Path,default=base/'bin/Portable/check/frames')
p.add_argument('--preview',action='store_true')
p.add_argument('--fps',type=int,default=60)
p.add_argument('--encode',default='libx264',choices=['libx264','h264_nvenc'])
p.add_argument('--audio',type=Path,default=out/'score.wav')
p.add_argument('--mix',action='store_true')
p.add_argument('--beat-cut',action='store_true',help='按发行片两段 132 BPM 的实测节拍对齐，需自备授权配乐')
a=p.parse_args()
ff=imageio_ffmpeg.get_ffmpeg_exe()
B=60/132
# 两次主鼓间隔并非整数拍，中间的人声再入处重设时间轴。
first,second=10.043,70.563
cuts=[0,first,first+16*B,first+32*B,first+64*B,first+80*B,first+96*B,60.503,
      second,second+32*B,second+64*B,second+88*B,121.6827] if a.beat_cut else [10.*i for i in range(13)]
duration=round(cuts[-1]*a.fps)/a.fps
audio_env=None
if a.beat_cut and not a.mix:
    raw=np.frombuffer(subprocess.check_output([ff,'-loglevel','error','-i',str(a.audio),'-ac','1','-ar','12000','-f','f32le','-']),dtype='<f4')
    if len(raw)/12000<duration-.05:raise ValueError('所选音频短于剪辑时间轴')
    windows=np.lib.stride_tricks.sliding_window_view(np.pad(raw,(512,512)),1024)[::120]
    spectrum=np.abs(np.fft.rfft(windows*np.hanning(1024),axis=1))[:,2:302]
    audio_env=np.log1p(spectrum.reshape(-1,75,4).mean(axis=2))
    audio_env=np.clip(audio_env/(np.percentile(audio_env,98,axis=0)+.01),0,1)
    audio_env=(audio_env+2*np.roll(audio_env,2,0)+np.roll(audio_env,4,0))/4
def mix():
    # 可单独替换经授权的本地音频。源音频不会复制到仓库。
    subprocess.run([ff,'-hide_banner','-loglevel','error','-y','-i',str(out/'picture.mp4'),'-i',str(a.audio),
        '-map','0:v','-map','1:a','-map_metadata','-1','-af',f'aresample=48000,apad,atrim=duration={duration},afade=t=in:d=0.08,afade=t=out:st={duration-1.3}:d=1.3,loudnorm=I=-15:TP=-1.9:LRA=9',
        '-c:v','copy','-c:a','aac','-ar','48000','-b:a','256k','-t',str(duration),'-movflags','+faststart',str(out/'ORBIT-Launch.mp4')],check=True)
if a.mix:
    mix();sys.exit()
ctx=gl.create_standalone_context(require=330)
ctx.enable(gl.BLEND)
ctx.blend_func=gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA
W,H=1920,1080
fb=ctx.simple_framebuffer((W,H),components=4)
fb.use()
sky=ctx.program(vertex_shader="""#version 330
void main(){vec2 xy=vec2((gl_VertexID<<1)&2,gl_VertexID&2);gl_Position=vec4(xy*2.-1.,0.,1.);}
""",fragment_shader=(base/'promo/sky.frag').read_text('utf8'))
world=ctx.vertex_array(sky,[])
sky['res'].value=(W,H)
sprite=ctx.program(vertex_shader="""#version 330
uniform vec4 place;
uniform vec2 rot;
out vec2 uv;
void main(){
 uv=vec2(gl_VertexID&1, gl_VertexID>>1);
 vec2 v=(uv-.5)*place.zw;
 float z=v.x*sin(rot.x)+v.y*sin(rot.y);
 v*=cos(rot);
 float w=1.+z/2100.;
 vec2 pos=(place.xy-vec2(960,540))*w+v;
 gl_Position=vec4(pos/vec2(960.,-540.),0,w);
}""",fragment_shader="""#version 330
in vec2 uv;
uniform sampler2D tex;
uniform float alpha,rad,clipX;
uniform vec2 dims;
uniform vec4 color;
out vec4 frag;
void main(){
 if(uv.x>clipX)discard;
 vec2 b=abs(uv-.5)*dims-.5*dims+rad;
 float sd=length(max(b,0.))+min(max(b.x,b.y),0.)-rad;
 vec4 v=color.a<0.?texture(tex,uv):color;
 frag=vec4(v.rgb,v.a*alpha*(1.-smoothstep(-1.,.3,sd)));
}""")
quad=ctx.vertex_array(sprite,[])
fontdir=Path(os.environ.get('WINDIR','C:/Windows'))/'Fonts'
@lru_cache(None)
def font(size,bold,en):
    return ImageFont.truetype(str(fontdir/('bahnschrift.ttf' if en else 'msyhbd.ttc' if bold else 'msyh.ttc')),size)
def make(im):
    tex=ctx.texture(im.size,4,im.convert('RGBA').tobytes())
    tex.build_mipmaps()
    tex.repeat_x=tex.repeat_y=False
    return tex
@lru_cache(36)
def photo(name):
    with Image.open(ui/(name+'.png') if name!='mark' else base/'Web/mark.png') as im:return make(im)
@lru_cache(216)
def words(label,size,c,bold,en,spacing):
    f=font(size*2,bold,en)
    img=Image.new('RGBA',(int(f.getlength(label)+spacing*2*len(label)+50),size*4+60))
    d=ImageDraw.Draw(img)
    if not spacing:d.text((16,12),label,font=f,fill=c)
    else:
        x=16
        for ch in label:
            d.text((x,12),ch,font=f,fill=c);x+=f.getlength(ch)+spacing*2
    return make(img.crop(img.getbbox()))
white='#F5F7FF';soft='#CFD5EE'
colors=['#B0B6FF','#90E1FF','#94BFFF','#FA98C2','#77EEBB','#FFAD6B','#9EA9FF','#82D7FF','#FFC08A','#C6B4FF','#70F1D6','#B3BBFF']
def rgba(code):return tuple(bytes.fromhex(code[1:])[i]/255 for i in range(3))+(1.,)
def clamp(x):return max(0,min(x,1))
def ease(x):return 1-(1-clamp(x))**4
def smooth(x):
    x=clamp(x);return x*x*(3-2*x)
def sprite_at(tex,x,y,w,h,opacity=1,rot=0,tilt=0,r=0,col=None,clip=1):
    if opacity<=0 or w<.2 or h<.2:return
    if tex:tex.use(0)
    sprite['place'].value=(x,y,w,h);sprite['rot'].value=(rot,tilt)
    sprite['alpha'].value=opacity;sprite['rad'].value=r;sprite['dims'].value=(w,h)
    sprite['color'].value=rgba(col) if col else (1.,1.,1.,-1.)
    sprite['clipX'].value=clip
    quad.render(gl.TRIANGLE_STRIP,vertices=4)
def rect(x,y,w,h,color,op=1,r=0):
    sprite_at(None,x,y,w,h,op,r=r,col=color)
def txt(label,x,y,size,color=white,op=1,bold=False,en=False,spacing=0,align='left',scale=1,clip=1):
    if op<.001:return
    pic=words(label,size,color,bold,en,spacing)
    w,h=pic.width*.5*scale,pic.height*.5*scale
    sprite_at(pic,x+w*({'left':.5,'mid':0,'right':-.5}[align]),y,w,h,op,clip=clip)
def card(name,x,y,w,op=1,rot=0,tilt=0):
    pic=photo(name)
    h=w*pic.height/pic.width
    for i in (38,22,9):
        sprite_at(None,x,y+i*.65,w+i,h+i,.13*op,rot,tilt,22+i*.5,'#030519')
    sprite_at(None,x,y,w+3,h+3,.48*op,rot,tilt,23,'#BDC6FF')
    sprite_at(pic,x,y,w,h,op,rot,tilt,22)
native=ctx.texture((748,424),4)
native.filter=(gl.LINEAR,gl.LINEAR)
last=-1
def island(frame,x,y,w,op):
    global last
    idx=int(max(0,min(1675,frame)))
    if last!=idx:
        with Image.open(a.frames/f'{idx:04}.png') as im:native.write(im.convert('RGBA').tobytes())
        last=idx
    sprite_at(native,x,y,w,w*424/748,op)
def poly(points,color,linewidth=4):
    im=Image.new('RGBA',(1880,550))
    d=ImageDraw.Draw(im)
    d.line(points,fill=color,width=linewidth,joint='curve')
    return make(im)
peaks=[float(14+math.sin(i*.29)+math.cos(i*.97)) for i in range(155)]
for i,v in [(119,94),(37,74),(139,59),(14,51),(92,43)]:peaks[i]=v
plot=poly([(int(i*1878/154),int(540-p*5.35)) for i,p in enumerate(peaks)],'#81FFD6',6)
def tag(label,x,y,color,op):
    rect(x+24,y,48,4,color,op,2)
    txt(label,x+69,y,25,color,op,True,True,3)
def lines(title,body,s,col,left=120,y=391):
    for n,part in enumerate(title.split('/')):
        f=ease((s-.3-n*.16)/.95)
        txt(part,left,y+n*106+(1-f)*61,79,white if n==0 else col,f,True)
    txt(body,left,y+len(title.split('/'))*106+31,31,soft,ease((s-1.12)/1.04))
chapters=['PROLOGUE','DESKTOP','DYNAMIC ISLAND','MUSIC','GAME FPS','FRAME TIME','PERFORMANCE','FILE TOOLS','COUNTDOWN','PERSONALIZE','UPDATE','OPEN SOURCE']
@lru_cache(1)
def mark():return photo('mark')
def frame(t):
    n=min(11,max(0,np.searchsorted(cuts,t+.5/a.fps,side='right')-1))
    local=max(0,t-cuts[n])
    s=10*local/(cuts[n+1]-cuts[n])
    col=colors[n];accent=rgba(col)[:3];u=s/10
    phase=((t-(first if t<60.503 else second)+.5/a.fps)%B) if a.beat_cut else t%.625
    beat=math.exp(-10*phase)
    amp=audio_env[min(round(t*100),len(audio_env)-1)] if audio_env is not None else None
    if amp is not None:beat*=.16+.84*float(amp[:3].mean())
    reveal=ease(s/1.28);fade=1-smooth((s-9.2)/.8)
    center=(.61-.13*u,.19-.18*u);size=.34+.032*u
    if n in (0,11):center=(.437-.07*u,.078-.06*u);size=(.82-.47*ease(s/4.7) if not n else .349+.016*u)
    elif n in (1,4,9):center=(.08*math.cos(t*.21),-.92+u*.18);size=.62
    elif n in (2,3,8):center=(-.48,.28);size=.56
    sky['center'].value=center;sky['size'].value=size*(1+.013*beat);sky['time'].value=t;sky['impact'].value=beat;sky['tint'].value=accent
    world.render(gl.TRIANGLES,vertices=3)
    if 0<n<11:
        rect(960,540,1922,1082,'#05071B',.47)
        txt('O R B I T',95,65,24,white,.92,True,True,2)
        rect(279,65,2,23,'#E6EBFF',.4)
        txt('%02d   /   %s'%(n,chapters[n]),308,65,21,col,.96,False,True,2)
        txt('Windows x64     ·     界面演示',1821,66,21,soft,.85,align='right')
        for j in range(10):
            rect(103+j*33,1017,23,4,col if j+1<=n else '#E1E6FF',1 if j+1==n else .32,2)
        txt('%02d : %02d'%(int(t)//60,int(t%60)),1818,1015,21,soft,.78,en=True,spacing=2,align='right')
    if n==0:
        f=ease((s-.7)/1.58)
        sprite_at(mark(),185,286,104,104,f)
        tag('WINDOWS   /   DESKTOP',276,286,col,f)
        txt('ORBIT',118,488+(1-f)*55,215,white,f,True,True,12,scale=1+.028*u)
        txt('桌面助手',134,672,70,col,ease((t-2.768)/.65),True,spacing=10,scale=1+beat*.02)
        txt('计时、音乐和游戏，一眼看见。',138,797,38,soft,ease((t-4.583)/.72))
        if t>6.4:
            for j,label in enumerate(['计时','音乐','帧率']):
                f=ease((t-6.403-j*B)/.38)
                x=221+j*210
                rect(x,940,178*f,67,'#BAC3FF',.13*f,33)
                txt(label,x,940,29,white,f,align='mid')
    elif n==1:
        txt('从一张桌面开始',960,156+40*(1-reveal),65,white,reveal,True,align='mid')
        z=smooth((local-8*B)/1.7)
        card('home',960+80*z,603+139*z+265*(1-reveal),1110+404*z+60*u,reveal,-.18*(1-u),.075*(1-u))
    elif n in (2,3,8):
        title,subtitle,anchor,advance={
            2:('只在有事时展开','空闲时，一枚安静的黑色胶囊。',0,52),
            3:('这一句，跟着旋律走','暂停留在岛上，拖动就能跳转。',621,55),
            8:('倒计时，不用来回切','Windows 时钟和内置计时器都能上岛。',1080,45)
        }[n]
        txt(title,960,194+47*(1-reveal),71,white,reveal,True,align='mid')
        txt(subtitle,960,302,32,col,ease((s-.39)/.82),align='mid')
        if n==3:
            for i in range(75):
                ampl=amp[i] if amp is not None else (.34+.66*math.sin(i*.52+t*2.6)**2)*(.67+.33*math.sin(i*.21-t*6))
                rect(151+i*21.9,700,5,(22+152*ampl)*(1+beat*.23),col,.27*reveal,2.4)
        w=1240+math.sin(t*.88)*38
        f=anchor+advance*s
        if n==8:
            f=111+(local/6.7)*166 if local<6.7 else 1175+min(79,max(0,(local-7.14)*13.7))
            reveal*=1-.98*math.exp(-((local-6.7)/.2)**2)
        if n==3 and a.beat_cut:
            f=float(np.interp(local,[0,4*B,8*B,12*B,22*B,24*B,28*B,32*B],[610,648,760,814,1009,1033,1087,1172]))
        if n==2 and s<2.1:f=15
        if n==2 and s>=2.1:f=56+(s-2.1)*39
        if n==2 and s<2.1:rect(960,559,425,130,'#AAA9EB',.1*(1+beat),65)
        island(f,960,741+(1-reveal)*154,w,reveal)
        if n==8:
            txt('计时器卡片首次识别时需保持可见',960,931,23,soft,.9*reveal,align='mid')
    elif n==4:
        txt('流畅，看每一帧。',960,186,73,white,reveal,True,align='mid')
        txt('游戏帧率   /   自建样本',960,294,29,col,reveal,align='mid')
        for i,(v,cap) in enumerate([('79.0','平均 FPS'),('39.6','1% LOW'),('15.0','P99  ·  ms')]):
            k=ease((local-(2+2*i)*B)/.58)
            txt(v,530+430*i,462+(1-k)*65,87,col if i==1 else white,k,False,True,align='mid')
            txt(cap,530+430*i,550,26,soft,k,align='mid')
        for j in range(4):rect(960,670+j*78,1540,1,soft,.18)
        progress=smooth((s-.93)/6.39)
        sprite_at(plot,960,771,1540,305,1,clip=progress)
        for i in [14,37,92,119,139]:
            if i/154<progress:
                x=190+i/154*1540;y=771+(265-peaks[i]*5.35)*305/550
                rect(x,y,20+beat*8,20+beat*8,'#FFA763',.24,14);rect(x,y,11,11,'#FFB977',1,6)
        if s>7.3:txt('94 ms',1379,601,33,'#FFBD85',ease((s-7.3)/.42),en=True,align='mid')
    elif n==5:
        lines('这一帧，/慢在哪里？','点击慢帧，回到曲线上的那一刻。',s,col,y=335)
        f=ease((s-1.4)/1.2)
        txt('94',120,754,130,col,f,en=True)
        txt('ms',295,777,54,col,f,en=True)
        txt('线索仅供排查',124,866,26,soft,f)
        card('spike' if local>6*B else 'chart',1310+380*(1-reveal),348+22*math.sin(t*.52),970+40*u,reveal,-.17+.11*u)
        card('detail',1300+300*(1-f),755-24*u,938,f,-.15+.12*u)
    elif n in [6,7]:
        title,small,one,two=('按下 F8/留下这一刻','回放最近 60 秒，对比两次负载。','performance','compare') if n==6 else ('批量处理/少点几次','转换图片、打包文件，复查磁盘变化。','files','disk')
        lines(title,small,s,col,y=390)
        switch=smooth((local-(8 if n==6 else 10)*B+.32)/.64)
        card(one,1308+(1-reveal)*410-switch*210,557-switch*185,1010+52*u,reveal*(1-switch),-.23+.08*u,.06)
        card(two,1306+(1-switch)*266,565+190*(1-switch),1024+24*u,switch,-.17+.11*u,.04)
        f=ease((s-1.48)/1.12)
        tag(('F8    /    60 SEC' if n==6 else 'JPG     PNG     ZIP'),120,760,col,f)
    elif n==9:
        txt('白天，入夜。',960,162,70,white,reveal,True,align='mid')
        txt('深浅主题与四种强调色，随你切换。',960,261,32,soft,reveal,align='mid')
        sw=smooth((local-(16 if a.beat_cut else 9)*B+.47)/.94)
        card('home',1030+sw*232,640-68*sw,1020-202*sw,reveal*(1-.25*sw),-.17,-.05)
        card('day',604+sw*160-(1-reveal)*590,620+43*(1-sw),720+242*sw,reveal,.20-.10*sw,.02)
        for j,c in enumerate(['#A39BFF','#6BEACB','#FB98C8','#76BFFF']):
            rect(857+69*j,966,41+beat*4,41+beat*4,c,ease((s-5.42-j*.18)/.78),25)
    elif n==10:
        lines('更新，也能/多路并行','分段下载，校验通过后再安装。',s,col,y=397)
        tag('SHA-256    +    ECDSA',124,777,col,ease((s-1)/.89))
        for j in range(4):
            pp=clamp((s-.91-.34*j)/(4.8+.24*(3-j)))
            x=1341;y=350+119*j
            rect(x,y,842,89,'#171F3A',reveal*.94,24)
            txt('0'+str(j+1),960,y,31,white,reveal,en=True)
            rect(1313,y,547,14,'#373F58',reveal,7)
            rect(1039+274*pp,y,548*pp,14,col if j%2==0 else '#A9BBFF',reveal,7)
            txt(str(int(pp*100))+'%',1720,y,31,col,reveal,en=True,align='right')
        txt('分段示意' if s<7.25 else '完整性校验通过',1341,848,34,white,reveal,True,align='mid')
    elif n==11:
        sprite_at(mark(),187,245,120,120,reveal)
        txt('ORBIT',114,465+45*(1-reveal),197,white,reveal,True,True,10)
        txt('开源桌面助手',132,638,65,col,ease((s-.4)/1.06),True)
        txt('Windows x64     /     GPL-3.0',135,745,39,white,ease((s-.95)/1.17),en=True)
        txt('GitHub     ·     Gitee     ·     GitCode',136,848,33,soft,ease((s-1.38)/1.26),en=True)
        txt('github.com/1922708082/ORBIT',136,947,30,col,ease((s-1.87)/1.23),en=True)
    if n==0:rect(960,540,1930,1090,'#030510',1-smooth(s/1.12))
    if n==11:rect(960,540,1930,1090,'#030510',smooth((s-8.33)/1.67))
    else:
        k=smooth((t-cuts[n+1]+.41)/.41)
        rect(960,540,1920,1080,'#080B18',k*.94)
        if k>0:rect(-226+2380*k,540,326,1250,col,math.sin(k*math.pi)*.12,43)
    if n>0 and local<.32:rect(960,540,1920,1080,col,.135*math.exp(-local*14))
    if 0<n<11:
        rect(960,1076,1920,3,'#AAB0F0',.19)
        rect(960*t/duration,1076,1920*t/duration,3,col,.7)
        for j in range(4):
            which=round((t-phase-(first if t<60.503 else second))/B)%4
            rect(1600+24*j,1018,9,9+beat*14*(j==which),col,.85 if j==which else .29,4)
    return fb.read(components=3,alignment=1)
if a.preview:
    page=Image.new('RGB',(3*552,4*311),'#080A12')
    for i in range(12):
        im=Image.frombytes('RGB',(W,H),frame(cuts[i]*.402+cuts[i+1]*.598)).transpose(Image.Transpose.FLIP_TOP_BOTTOM)
        if i==0:im.save(out/'ORBIT-cover.jpg',quality=96,subsampling=0)
        page.paste(im.resize((548,308),Image.Resampling.LANCZOS),(552*(i%3),311*(i//3)))
    page.save(out/'story.jpg',quality=93)
else:
    codec=['-preset','fast','-crf','17','-threads','7'] if a.encode=='libx264' else ['-preset','p5','-rc','vbr','-cq','17','-b:v','7M','-maxrate','14M','-bufsize','21M']
    cmd=[ff,'-hide_banner','-loglevel','error','-y','-f','rawvideo','-pix_fmt','rgb24','-s',f'{W}x{H}','-r',str(a.fps),'-i','-','-vf','vflip,format=yuv420p','-an','-c:v',a.encode,*codec,'-movflags','+faststart',str(out/'picture.mp4')]
    enc=subprocess.Popen(cmd,stdin=subprocess.PIPE)
    try:
        for i in range(round(duration*a.fps)):
            if i in [round(at*a.fps) for at in cuts]:print('转场帧',i,flush=True)
            enc.stdin.write(frame(i/a.fps))
    finally:
        enc.stdin.close()
        if enc.wait():raise RuntimeError('视频编码失败')
    mix()

