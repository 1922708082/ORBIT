"""ORBIT 发布片。自绘三维星球、轨道、数据和摄影机，直接合成自检控件帧及离线界面。"""
import argparse, math, os, subprocess, sys
import qrcode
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
p.add_argument('--encode',default='libx264',choices=['libx264','h264_nvenc','hevc_nvenc'])
p.add_argument('--audio',type=Path,default=out/'score.wav')
p.add_argument('--mix',action='store_true')
p.add_argument('--beat-cut',action='store_true',help='使用《苹果进行曲》发行片时间轴，需自备授权配乐和对应控件帧')
a=p.parse_args()
master=a.encode=='hevc_nvenc'
video=out/('ORBIT-Launch-4K.mp4' if master else 'ORBIT-Launch.mp4')
picture=out/('picture-4K.mp4' if master else 'picture.mp4')
singdir=out/'sing4k'
ff=imageio_ffmpeg.get_ffmpeg_exe()
B=60/85.6 if a.beat_cut else .625
# 以实际落鼓时间校准全片。保留 32 拍连续人声，歌词和原音都从片头计时。
origin=.676 if a.beat_cut else 0.
cuts=([0]+[origin+j*B for j in (8,16,32,64,80,88,100,112,128,144,160)]+[121.490667]
      if a.beat_cut else [10.*i for i in range(13)])
if a.beat_cut and a.fps!=60:raise ValueError('发行时间轴和原生歌词帧使用 60 fps')
duration=round(cuts[-1]*a.fps)/a.fps
audio_env=None
if a.beat_cut and not a.mix:
    raw=np.frombuffer(subprocess.check_output([ff,'-loglevel','error','-i',str(a.audio),'-ac','1','-ar','12000','-f','f32le','-']),dtype='<f4')
    if abs(len(raw)/12000-duration)>.05:raise ValueError('所选音频与发行片时间轴不符')
    windows=np.lib.stride_tricks.sliding_window_view(np.pad(raw,(512,512)),1024)[::120]
    spectrum=np.abs(np.fft.rfft(windows*np.hanning(1024),axis=1))[:,2:302]
    audio_env=np.log1p(spectrum.reshape(-1,75,4).mean(axis=2))
    audio_env=np.clip(audio_env/(np.percentile(audio_env,98,axis=0)+.01),0,1)
    padded=np.pad(audio_env,((4,0),(0,0)),mode='edge')
    audio_env=(padded[4:]+2*padded[2:-2]+padded[:-4])/4
def mix():
    # 可单独替换经授权的本地音频。源音频不会复制到仓库。
    subprocess.run([ff,'-hide_banner','-loglevel','error','-y','-i',str(picture),'-i',str(a.audio),
        '-map','0:v','-map','1:a','-map_metadata','-1','-af',f'aresample=48000,apad,atrim=duration={duration},afade=t=in:d=0.04,afade=t=out:st={duration-1.3}:d=1.3,loudnorm=I=-15:TP=-1.9:LRA=9',
        '-c:v','copy','-c:a','aac','-ar','48000','-b:a','320k','-metadata','title=ORBIT 桌面助手 · Windows x64',
        '-t',str(duration),'-movflags','+faststart',str(video)],check=True)
if a.mix:
    mix();sys.exit()
ctx=gl.create_standalone_context(require=330)
ctx.enable(gl.BLEND)
ctx.blend_func=gl.SRC_ALPHA,gl.ONE_MINUS_SRC_ALPHA
W,H=(3840,2160) if master else (1920,1080)
scene=ctx.texture((W,H),4,dtype='f2' if master else 'f1')
fb=ctx.framebuffer(color_attachments=[scene])
fb.use()
screen="""#version 330
void main(){vec2 xy=vec2((gl_VertexID<<1)&2,gl_VertexID&2);gl_Position=vec4(xy*2.-1.,0.,1.);}
"""
if master:
    plane=ctx.texture((W,H*3//2),1,dtype='u2')
    encoded=ctx.framebuffer(color_attachments=[plane])
    pack=ctx.program(vertex_shader=screen,fragment_shader=(base/'promo/p010.frag').read_text('utf8'))
    packer=ctx.vertex_array(pack,[])
sky=ctx.program(vertex_shader=screen,fragment_shader=(base/'promo/sky.frag').read_text('utf8'))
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
 float edge=max(.12,.6*fwidth(sd));
 frag=vec4(v.rgb,v.a*alpha*(1.-smoothstep(-edge,edge,sd)));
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
@lru_cache(1)
def repo_code():
    code=qrcode.QRCode(error_correction=qrcode.constants.ERROR_CORRECT_Q,border=4,box_size=12)
    code.add_data('https://github.com/1922708082/ORBIT')
    return make(code.make_image(fill_color='#080F23',back_color='white').convert('RGBA'))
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
if a.beat_cut:
    vocals=ctx.texture((374*7,212*7),4)
    vocals.filter=(gl.LINEAR,gl.LINEAR)
    with Image.open(singdir/'cover.jpg') as im:label=make(im)
    record=ctx.program(vertex_shader="""#version 330
    uniform vec3 place;
    out vec2 pos;
    void main(){
        pos=2.*vec2(gl_VertexID&1,gl_VertexID>>1)-1.;
        gl_Position=vec4((place.xy-vec2(960,540)+pos*place.z)/vec2(960.,-540.),0,1);
    }""",fragment_shader=(base/'promo/vinyl.frag').read_text('utf8'))
    player=ctx.vertex_array(record,[])
def sing(t,local,op,col,amp,beat):
    # 从原生控件读取这一绝对帧。镜头可以推拉，歌词、进度和控制键不变速。
    with Image.open(singdir/f'{round(t*a.fps):05}.png') as im:
        vocals.write(im.tobytes('raw','RGBA'))
    slide=smooth((local-15.5*B)/B)
    zoom=smooth((local-4*B)/(10*B))
    x=960+291*slide
    y=689-53*slide
    w=1130+110*zoom-126*slide
    for i in range(75):
        ampl=float(amp[i])
        h=(12+205*ampl)*(1+beat*.20)
        for width,glow in ((15,.12),(5,1)):
            rect(108+i*23.,623,width,h,col,glow*(.35-.19*slide)*op,width/2)
    if slide>0:
        label.use(0)
        record['place'].value=(440-540*(1-slide),620,312+3*beat)
        record['time'].value=local
        record['power'].value=float(amp[:5].mean())
        record['opacity'].value=slide
        player.render(gl.TRIANGLE_STRIP,vertices=4)
    sprite_at(vocals,x,y,w,w*212/374,1)
def poly(points,color,linewidth=4):
    im=Image.new('RGBA',(1880*2,550*2))
    d=ImageDraw.Draw(im)
    points=[(x*2,y*2) for x,y in points]
    d.polygon(points+[(3759,1099),(0,1099)],fill='#83F4CA17')
    for width,alpha in ((48,'0C'),(26,'21'),(linewidth*2,'FF')):
        d.line(points,fill=color+alpha,width=width,joint='curve')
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
    fb.use()
    n=min(11,max(0,np.searchsorted(cuts,t+.5/a.fps,side='right')-1))
    local=max(0,t-cuts[n])
    s=10*local/(cuts[n+1]-cuts[n])
    col=colors[n];accent=rgba(col)[:3];u=s/10
    phase=(t-origin+.5/a.fps)%B
    beat=math.exp(-10*phase)
    amp=audio_env[min(round(t*100),len(audio_env)-1)] if audio_env is not None else None
    if amp is not None:beat*=.16+.84*float(amp[:3].mean())
    reveal=ease(s/1.28);fade=1-smooth((s-9.2)/.8)
    center=(.61-.13*u,.19-.18*u);size=.34+.032*u
    if n in (0,11):center=(.437-.07*u,.078-.06*u);size=(.82-.47*ease(s/4.7) if not n else .349+.016*u)
    elif n in (1,4,9):center=(.08*math.cos(t*.21),(-1.16+u*.08 if n==4 else -.92+u*.18));size=.62
    elif n in (2,3,8):
        center=(-.48,.28);size=.56
        if a.beat_cut and n in (2,3):
            phase_color=smooth((t-cuts[3]+.65)/1.3)
            accent=tuple(v*(1-phase_color)+j*phase_color for v,j in zip(rgba(colors[2])[:3],rgba(colors[3])[:3]))
    sky['center'].value=center;sky['size'].value=size*(1+.002*beat);sky['time'].value=t;sky['impact'].value=beat;sky['tint'].value=accent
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
        txt('桌面助手',134,672,70,col,ease((t-origin-2*B)/.6),True,spacing=10,scale=1+beat*.02)
        txt('音乐、计时、帧率，一眼看见。',138,796,36,white,ease((t-origin-3*B)/.59))
        if t>origin+5*B:
            for j,label in enumerate(['计时','音乐','帧率']):
                f=1 if a.preview else ease((t-origin-(5+j)*B)/.34)
                x=221+j*210
                rect(x,940,178*f,67,'#BAC3FF',.13*f,33)
                txt(label,x,940,29,white,f,align='mid')
    elif n==1:
        txt('从一张桌面开始',960,156+40*(1-reveal),65,white,reveal,True,align='mid')
        z=smooth((local-(4 if a.beat_cut else 8)*B)/1.7)
        card('home',960+38*z,598+131*z+240*(1-reveal),1110+376*z+42*u,reveal,-.18*(1-u),.075*(1-u))
    elif n==3 and a.beat_cut:
        f=ease(local/.52)
        txt('这一句，跟着旋律走',960,179+47*(1-f),71,white,f,True,align='mid')
        txt('正在播放    ·    Gody《苹果进行曲》',960,279,32,col,ease((local-.32)/.56),align='mid')
        sing(t,local,f,col,amp,beat)
    elif n in (2,3,8):
        title,subtitle,anchor,advance={
            2:('只在有事时展开','空闲时，一枚安静的黑色胶囊。',0,52),
            3:('这一句，跟着旋律走','暂停留在岛上，拖动就能跳转。',621,55),
            8:('倒计时，不用来回切','Windows 时钟和内置计时器都能上岛。',1080,45)
        }[n]
        hold=1-smooth((t-cuts[3]+.5)/.5) if n==2 and a.beat_cut else 1.
        txt(title,960,194+47*(1-reveal)-24*(1-hold),71,white,reveal*hold,True,align='mid')
        txt(subtitle,960,302,32,col,ease((s-.39)/.82)*hold,align='mid')
        if n==3:
            for i in range(75):
                ampl=amp[i] if amp is not None else (.34+.66*math.sin(i*.52+t*2.6)**2)*(.67+.33*math.sin(i*.21-t*6))
                rect(151+i*21.9,700,5,(22+152*ampl)*(1+beat*.23),col,.27*reveal,2.4)
        w=1240+math.sin(t*.88)*38
        f=anchor+advance*s
        if n==8 and not a.beat_cut:
            f=111+(local/6.7)*166 if local<6.7 else 1205+min(49,max(0,(local-6.7)*15))
            reveal*=1-.98*math.exp(-((local-6.7)/.2)**2)
        if n==2 and a.beat_cut:
            w=1200+38*math.sin(local*.59)-70*smooth((local-13.5*B)/(2.5*B))
        if n==2 and s<2.1:f=15
        if n==2 and s>=2.1:f=56+(s-2.1)*39
        y=741+(1-reveal)*154
        if n==2 and a.beat_cut:y-=52*smooth((local-13.5*B)/(2.5*B))
        if n==2 and s<2.1:
            for pad in (12,28,44):
                rect(960,y-81*w/374,116*w/374+pad,34*w/374+pad,
                     '#AAA9EB',.038*reveal*(1+beat)*(1-smooth((s-1.83)/.27)),(34*w/374+pad)/2)
        if n in (2,8) and a.beat_cut:
            folder,stamp=(singdir/'timer',local) if n==8 else (singdir,t)
            with Image.open(folder/f'{round(stamp*a.fps):05}.png') as im:vocals.write(im.tobytes('raw','RGBA'))
            sprite_at(vocals,960,y,w,w*212/374,reveal)
            if n==2:
                for j,(at,stop,label_text) in enumerate([(0,4,'空闲'),(4,6,'系统专注'),(6,14,'开始计时'),(14,16,'空闲')]):
                    k=ease((local-at*B)/.34)*(1-smooth((local-stop*B+.23)/.23))
                    txt(label_text,960,851+(1-k)*14,28,col,k*.9,align='mid',spacing=4)
        else:island(f,960,y,w,reveal)
        if n==8:
            txt('计时器卡片首次识别时需保持可见',960,931,23,soft,.9*reveal,align='mid')
    elif n==4:
        txt('哪一帧，卡了一下？',960,186,73,white,reveal,True,align='mid')
        txt('游戏帧率   /   自建样本',960,294,29,col,reveal,align='mid')
        for i,(v,cap) in enumerate([('79.0','平均 FPS'),('39.6','1% LOW'),('15.0','P99  ·  ms')]):
            k=ease((local-(2+2*i)*B)/.58)
            txt(v,530+430*i,462+(1-k)*65,87,col if i==1 else white,k,False,True,align='mid')
            txt(cap,530+430*i,550,26,soft,k,align='mid')
        for j in range(4):
            rect(960,695+j*74,1540,1,soft,.18*reveal)
            txt(str((3-j)*25),158,695+j*74,21,soft,.74*reveal,en=True,align='right')
        txt('ms',158,612,19,soft,.74*reveal,en=True,align='right')
        for j in range(5):
            x=190+j*1540/4
            rect(x,791,1,252,soft,.11*reveal)
            txt(f'{7.6*j:.1f} s',x,954,21,soft,.76*reveal,en=True,align='mid')
        progress=smooth((s-.93)/6.39)
        sprite_at(plot,960,771,1540,305,1,clip=progress)
        if 0<progress<1:
            x=190+progress*1540
            y=771+(265-float(np.interp(progress*154,np.arange(155),peaks))*5.35)*305/550
            rect(x,791,2,252,col,.38,1)
            rect(x,y,27,27,col,.22,14)
            rect(x,y,10,10,'#F1FFF9',1,5)
        for i in [14,37,92,119,139]:
            if i/154<progress:
                x=190+i/154*1540;y=771+(265-peaks[i]*5.35)*305/550
                rect(x,y,20+beat*8,20+beat*8,'#FFA763',.24,14);rect(x,y,11,11,'#FFB977',1,6)
        if s>7.3:
            f=ease((s-7.3)/.42)
            rect(1380,592,140*f,55,'#FFAD6B',f*.17,27)
            txt('94 ms',1380,592,32,'#FFBD85',f,en=True,align='mid')
    elif n==5:
        lines('点开慢帧，/查看线索','对照帧时间曲线和当时的系统负载。',s,col,y=335)
        f=ease((s-1.4)/1.2)
        txt('94',120,754,130,col,f,en=True)
        txt('ms',295,777,54,col,f,en=True)
        txt('线索仅供排查',124,866,26,soft,f)
        card('spike' if local>6*B else 'chart',1310+380*(1-reveal),348+22*math.sin(t*.52),970+40*u,reveal,-.17+.11*u)
        card('detail',1300+300*(1-f),755-24*u,938,f,-.15+.12*u)
    elif n in [6,7]:
        title,small,one,two=('按下 F8/留下这一刻','回放最近 60 秒，对比两次负载。','performance','compare') if n==6 else ('批量处理/少点几次','转换图片、打包文件，复查磁盘变化。','files','disk')
        lines(title,small,s,col,y=390)
        switch=smooth((local-(6 if a.beat_cut else 8 if n==6 else 10)*B+.32)/.64)
        card(one,1308+(1-reveal)*410-switch*210,557-switch*185,1010+52*u,reveal*(1-switch),-.23+.08*u,.06)
        card(two,1306+(1-switch)*266,565+190*(1-switch),1024+24*u,switch,-.17+.11*u,.04)
        f=ease((s-1.48)/1.12)
        tag(('F8    /    60 SEC' if n==6 else 'JPG     PNG     ZIP'),120,760,col,f)
    elif n==9:
        txt('白天，入夜。',960,162,70,white,reveal,True,align='mid')
        txt('深浅主题与四种强调色，随你切换。',960,261,32,soft,reveal,align='mid')
        sw=smooth((local-(8 if a.beat_cut else 9)*B+.47)/.94)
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
        ok=smooth((s-7.25)/.48)
        txt('分段示意',1341,848-16*ok,34,white,reveal*(1-ok),True,align='mid')
        txt('完整性校验通过',1341,848+16*(1-ok),34,col,ok,True,align='mid')
    elif n==11:
        sprite_at(mark(),187,245,120,120,reveal)
        txt('ORBIT',114,465+45*(1-reveal),197,white,reveal,True,True,10)
        txt('开源桌面助手',132,638,65,col,ease((s-.4)/1.06),True)
        txt('Windows x64     /     GPL-3.0',135,745,39,white,ease((s-.95)/1.17),en=True)
        txt('GitHub     ·     Gitee     ·     GitCode',136,848,33,soft,ease((s-1.38)/1.26),en=True)
        txt('github.com/1922708082/ORBIT',136,947,30,col,ease((s-1.87)/1.23),en=True)
        f=ease((s-1.7)/1.02)
        sprite_at(repo_code(),960,808+(1-f)*48,246,246,f,r=16)
        txt('扫码查看项目',960,963,23,soft,f,align='mid',spacing=3)
        if a.beat_cut:txt('配乐    Gody《苹果进行曲》',1788,950,26,soft,ease((s-2.3)/1.12),align='right')
    if n==0:rect(960,540,1930,1090,'#030510',1-smooth(s/1.12))
    if n==11:rect(960,540,1930,1090,'#030510',smooth((s-8.33)/1.67))
    elif not (n==2 and a.beat_cut):
        transition=.13 if n==3 and a.beat_cut else .41
        k=smooth((t-cuts[n+1]+transition)/transition)
        rect(960,540,1920,1080,'#080B18',k*.94)
        if k>0:rect(-226+2380*k,540,326,1250,col,math.sin(k*math.pi)*.12,43)
    if n>0 and local<.32 and not (n==3 and a.beat_cut):rect(960,540,1920,1080,col,.095*math.exp(-local*14))
    if 0<n<11:
        rect(960,1076,1920,3,'#AAB0F0',.19)
        rect(960*t/duration,1076,1920*t/duration,3,col,.7)
        for j in range(4):
            which=round((t-phase-origin)/B)%4
            rect(1600+24*j,1018,9,9+beat*14*(j==which),col,.85 if j==which else .29,4)
    if master and not a.preview:
        ctx.disable(gl.BLEND)
        encoded.use()
        scene.use(0)
        packer.render(gl.TRIANGLES,vertices=3)
        ctx.enable(gl.BLEND)
        return encoded.read(components=1,alignment=1,dtype='u2')
    return fb.read(components=3,alignment=1)
if a.preview:
    page=Image.new('RGB',(3*552,4*311),'#080A12')
    for i in range(12):
        im=Image.frombytes('RGB',(W,H),frame(cuts[i]*.402+cuts[i+1]*.598)).transpose(Image.Transpose.FLIP_TOP_BOTTOM)
        if i==0:
            poster=Image.frombytes('RGB',(W,H),frame(cuts[1]-.52)).transpose(Image.Transpose.FLIP_TOP_BOTTOM)
            poster.save(out/'ORBIT-cover.jpg',quality=96,subsampling=0)
        page.paste(im.resize((548,308),Image.Resampling.LANCZOS),(552*(i%3),311*(i//3)))
    page.save(out/'story.jpg',quality=93)
else:
    codec=['-preset','fast','-crf','15','-threads','7'] if a.encode=='libx264' else ['-preset','p6','-rc','vbr','-cq','13','-b:v','17M','-maxrate','36M','-bufsize','48M']
    fmt=['-vf','vflip,scale=out_color_matrix=bt709,format=yuv420p']
    if master:
        codec=['-profile:v','main10','-tag:v','hvc1','-preset','p6','-tune','hq','-rc','vbr','-cq','12','-b:v','44M',
               '-maxrate','76M','-bufsize','100M','-spatial-aq','1','-aq-strength','6','-rc-lookahead','24','-bf','3']
        fmt=[]
    keyframes=','.join(f'{round(x*a.fps)/a.fps:.6f}' for x in cuts[:-1])
    cmd=[ff,'-hide_banner','-loglevel','error','-y','-f','rawvideo','-pix_fmt','p010le' if master else 'rgb24','-s',f'{W}x{H}','-r',str(a.fps),'-i','-',*fmt,
         '-an','-c:v',a.encode,*codec,'-g',str(a.fps*2),'-force_key_frames',keyframes,'-colorspace','bt709','-color_primaries','bt709','-color_trc','bt709',
         '-color_range','tv','-movflags','+faststart',str(picture)]
    enc=subprocess.Popen(cmd,stdin=subprocess.PIPE)
    try:
        for i in range(round(duration*a.fps)):
            if i in [round(at*a.fps) for at in cuts]:print('转场帧',i,flush=True)
            enc.stdin.write(frame(i/a.fps))
    finally:
        enc.stdin.close()
        if enc.wait():raise RuntimeError('视频编码失败')
    mix()

