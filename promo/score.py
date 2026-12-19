"""《绕行》· 96 BPM，四小节一镜，120 秒。全部声部与过门用 NumPy 合成。"""
from pathlib import Path
import wave
import numpy as np

out=Path(__file__).resolve().parents[1]/'artifacts/film'
out.mkdir(exist_ok=True,parents=True)
R=48000
B=.625
N=R*120
rng=np.random.default_rng(4239)
bus=np.zeros((N,2),np.float32)
dry=bus.copy()
tau=np.pi*2
def freq(midi):return 440*2**((midi-69)/12)
def put(start,y,amp,pan=0,wet=True):
    pos=round(R*start)
    n=min(N-pos,len(y))
    if n<1:return
    arr=bus if wet else dry
    arr[pos:pos+n]+=np.outer(y[:n]*amp,np.sqrt([1-pan,1+pan])).astype('f')
def times(length):return np.arange(int(length*R))/R
def tone(at,note,length,amp,kind='bell',pan=0):
    t=times(length);f=freq(note);a=t*tau*f
    if kind=='pad':
        v=.42*np.sin(a*1.0018+.24*np.sin(t*3))+.4*np.sin(a*.997)+.17*np.sin(a*2.002)+.08*np.sin(3*a)
        env=(1-np.exp(-4*t))*np.minimum(1,(length-t)*1.4)*(.82+.18*np.sin(2*t+note))
    elif kind=='bass':
        v=np.sin(a+.14*np.sin(2*a))+.2*np.sin(2*a)+.07*np.sin(3*a)
        env=(1-np.exp(-30*t))*np.minimum(1,(length-t)*9)*np.exp(-t*.64)
    else:
        v=np.sin(a+np.sin(a*3)*.75*np.exp(-t*10))+.34*np.sin(2.005*a)+.09*np.sin(3*a)+.05*np.sin(5*a)
        env=(1-np.exp(-120*t))*np.exp(-t*(3.5 if kind=='pluck' else 1.78))*np.minimum(1,(length-t)*12)
    put(at,v*env,amp,pan,kind!='bass')
def hit(at,kind,amp):
    t=times(.52)
    if kind=='kick':
        v=np.sin(tau*(49*t+2.25*(1-np.exp(-39*t))))*np.exp(-t*10)+rng.normal(size=t.size)*.055*np.exp(-t*167)
    elif kind=='snare':
        v=rng.normal(size=t.size)*np.exp(-t*19)*.5+np.sin(tau*185*t)*np.exp(-t*25)*.68
    else:v=np.diff(rng.normal(size=t.size+1))*np.exp(-t*55)
    put(at,v*(1-np.exp(-t*1400)),amp,.23 if kind=='hat' else 0,False)
def air(at):
    t=times(2.2)
    raw=rng.normal(size=t.size)
    v=np.convolve(raw,np.hanning(24)/5,'same')*np.exp(-np.abs(t-1.46)*3.6)
    put(at-1.46,v,.05,-.27)
    put(at-1.438,v,.04,.47)
# F#m9 / Dmaj9 / Aadd9 / E6
chords=[[42,57,61,64,68],[38,54,57,61,64],[45,52,59,61,64],[40,56,59,61,66]]
theme=[[73,76,80,78],[76,73,69,73],[76,81,80,76],[71,73,76,71]]
energy=[.1,.45,.55,.68,1,.86,.5,.9,.48,.68,.85,.26]
for bar in range(48):
    scene=bar//4;idx=bar%4;start=bar*4*B
    root,*ch=chords[idx]
    e=energy[scene]
    if bar==47:root,*ch=chords[0]
    for j,n in enumerate(ch):tone(start+.015*j,n,3.36,.038+e*.013,'pad',(j-1.5)*.38)
    tone(start,root-12 if root>41 else root,2.45,.074+e*.076,'bass')
    if e>=.45:
        for j,n in enumerate([0,2,1,3,2,0,1,3]):
            if e<.65 and j%2:continue
            tone(start+j*.5*B,ch[n]+12,1.36,.034*e+.009,'pluck',.45*np.sin(j*1.1))
        for j in ([0,2] if e<.8 else [0,1,2,3]):
            hit(start+j*B,'kick',.25*e)
        if e>=.65:
            for j in [1,3]:hit(start+j*B,'snare',.109*e)
            for j in range(8):hit(start+(j*.5+.25)*B,'hat',(.013 if j%2 else .021)*e)
            tone(start+2.5*B,root,.72,.074,'bass')
    if scene in [0,1,3,5,7,9,11]:
        for j,beat in enumerate([0,1.5,2,3.25]):
            if scene in [0,11] and j%2:continue
            if bar==47 and j:continue
            tone(start+beat*B,theme[idx][j] if bar!=47 else 73,2.48,.056 if j==0 else .037,'bell',(-1)**j*.25)
    if idx==0:
        if bar:air(start)
        tone(start,85,2.36,.027,'bell',-.27)
        tone(start+.08,92,2.36,.013,'bell',.32)
# 双声道短延时和扩散尾音
mix=bus+dry
for i,d in enumerate([.106,.167,.223,.31,.469,.625,.938,1.25,1.875]):
    k=int(R*d)
    mix[k:]+=bus[:-k,::(-1 if i%2 else 1)]*(.13*np.exp(-d*1.55))
mix[:R]*=np.linspace(0,1,R)[:,None]
mix[-2*R:]*=np.linspace(1,0,2*R)[:,None]**1.7
mix=np.tanh(mix*1.72)
mix*=.82/max(abs(mix.min()),abs(mix.max()))
with wave.open(str(out/'score.wav'),'wb') as w:
    w.setnchannels(2);w.setsampwidth(2);w.setframerate(R)
    w.writeframes((mix*32767).astype('<i2').tobytes())
print('配乐已合成，立体声 48 kHz / 120 秒。')

