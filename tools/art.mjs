// ORBIT 离线主题绘制。用三维噪声给球体、光晕和行星环着色，不依赖外部图片。
import {writeFileSync, mkdirSync} from 'node:fs'
import {deflateSync} from 'node:zlib'
const dir = new URL('../Web/',import.meta.url)
mkdirSync(dir,{recursive:true})
const {sin,cos,exp,abs,sqrt,floor,round,min,max,hypot,pow} = Math
const sat = x=>max(0,min(1,x)), mix=(a,b,t)=>a+(b-a)*t
const fade = x=>x*x*(3-2*x), gauss=x=>exp(-x*x)
let seed=12557
const rand=()=>((seed=Math.imul(1664525,seed)+1013904223>>>0)/4294967296)
const grid=Float32Array.from({length:128*128*128},()=>rand()-.5)
function noise(x,y,z){
  const u=floor(x),v=floor(y),w=floor(z),a=fade(x-u),b=fade(y-v),c=fade(z-w)
  const s=u&127,t=(u+1)&127,i=(v&127)<<7,j=((v+1)&127)<<7,k=(w&127)<<14,l=((w+1)&127)<<14
  return mix(mix(mix(grid[s+i+k],grid[t+i+k],a),mix(grid[s+j+k],grid[t+j+k],a),b),
    mix(mix(grid[s+i+l],grid[t+i+l],a),mix(grid[s+j+l],grid[t+j+l],a),b),c)
}
function cloud(x,y,z,count=6,decay=.53){
  let sum=0,amp=1
  for(let i=0;i<count;i++){sum+=amp*noise(x,y,z);x=x*2.05+7;y=y*2.04+13;z=z*2.07+5;amp*=decay}
  return sum
}
const crcTable=Array.from({length:256},(_,x)=>{for(let i=0;i<8;i++)x=x&1?0xedb88320^(x>>>1):x>>>1;return x})
function dword(x){let b=Buffer.alloc(4);b.writeUInt32BE(x>>>0);return b}
function chunk(tag,data){
  let body=Buffer.concat([Buffer.from(tag),data]),crc=0xffffffff
  for(const b of body)crc=crcTable[(crc^b)&255]^(crc>>>8)
  return Buffer.concat([dword(data.length),body,dword(~crc)])
}
function png(width,height,buf,c=3){
  let scan=Buffer.alloc((width*c+1)*height)
  for(let y=0;y<height;y++) {
    let to=y*(width*c+1);scan[to++]=1
    for(let x=0;x<width*c;x++){
      const i=y*width*c+x
      scan[to+x]=buf[i]-(x<c?0:buf[i-c])
    }
  }
  return Buffer.concat([Buffer.from([137,80,78,71,13,10,26,10]),chunk('IHDR',Buffer.concat([dword(width),dword(height),Buffer.from([8,c===3?2:6,0,0,0])])),chunk('IDAT',deflateSync(scan,{level:9})),chunk('IEND',Buffer.alloc(0))])
}
// 先在归一化坐标中构造玻璃底板、星体和前后两段光环，再对每个目标尺寸独立采样。
function icon(n){
  const data=Buffer.alloc(n*n*4),steps=n<=48?8:4
  const small=n<=24,edge=n<32?.994:.973
  const blend=(a,b,t)=>a.map((c,i)=>mix(c,b[i],sat(t)))
  const glow=(color,power,tint)=>color.map((c,i)=>c+tint[i]*power)
  function shade(x,y){
    const z=pow(pow(abs(x),4.35)+pow(abs(y),4.35),1/4.35)
    if(z>edge)return
    const u=x*.839-y*.544, v=x*.544+y*.839
    const d=hypot(x,y),rad=small?.61:.586
    const q=hypot(u/(small?.889:.895),v/(small?.304:.288))
    let c=blend([8,13,43],[47,53,136],.36-.45*y-.29*x)
    c=glow(c,gauss((x-.63)*2.1)*gauss((y-.76)*2.5),[39,9,95])
    c=glow(c,gauss((x+.71)*2.2)*gauss((y+.78)*2.3),[7,57,77])
    c=glow(c,gauss((z-edge+.014)*77)*(.55-.32*y-.12*x),[98,126,133])
    const band=small?.17:.112
    const outside=abs(q-1)
    if(v<0&&outside<band*.80)c=blend([54,119,244],[163,217,255],(u+1)*.5)
    if(d<rad){
      const nx=x/rad,ny=y/rad,nz=sqrt(max(0,1-nx*nx-ny*ny))
      const light=sat(.55-.56*nx-.60*ny-.34*nz)
      c=blend([39,23,133],[40,120,252],light*1.9)
      c=blend(c,[104,249,255],(light-.43)*1.65)
      c=blend(c,[170,95,253],sat(.51*nx+.87*ny+.06))
      c=glow(c,gauss((v+.31)*5.3)*gauss((u+.27)*2.2),[52,43,14])
      c=glow(c,(.8-.34*ny-.21*nx)*exp(-nz*6.2),[145,154,139])
      c=glow(c,gauss((nx+.56)*4.9)*gauss((ny+.68)*6.5),[89,65,33])
      c=blend(c,[7,8,70],gauss((q-1.18)*6)*sat(v*10)*.77)
    }else c=glow(c,gauss((d-rad)*9)*sat(-x-y),[28,74,92])
    if(v>=0){
      const wide=band*(1.16-.40*abs(u))
      c=glow(c,gauss((q-1)*4.6)*.44*sat(v*14),[87,139,255])
      if(outside<wide){
        c=blend([73,198,255],[206,179,255],(u+1)*.5)
        c=blend(c,[255,255,255],.78-.16*u-((q-1)/wide)*.32)
        c=blend(blend([54,119,244],[163,217,255],(u+1)*.5),c,v*10)
      }
    }
    if(!small){
      const dx=(x-.332),dy=(y+.656)
      c=glow(c,gauss(hypot(dx,dy)*8),[45,69,112])
      if(hypot(dx,dy)<.067)c=[234,252,255]
      const fx=x+.385,fy=y+.429
      c=glow(c,gauss(hypot(fx,fy)*11),[68,68,70])
      if(sqrt(abs(fx)/.129)+sqrt(abs(fy)/.153)<1)c=[255,255,255]
    }
    return c
  }
  for(let j=0;j<n;j++)for(let i=0;i<n;i++){
    const total=[0,0,0];let count=0
    for(let sy=0;sy<steps;sy++)for(let sx=0;sx<steps;sx++){
      const pixel=shade(2*(i+(sx+.5)/steps)/n-1,2*(j+(sy+.5)/steps)/n-1)
      if(!pixel)continue
      count++
      for(let k=0;k<3;k++)total[k]+=min(255,pixel[k])
    }
    const t=4*(i+j*n)
    if(count)for(let k=0;k<3;k++)data[t+k]=round(total[k]/count)
    data[t+3]=round(255*count/(steps*steps))
  }
  return png(n,n,data,4)
}
const sizes=[16,20,24,32,40,48,64,96,128,256], icons=sizes.map(icon),head=Buffer.alloc(6+16*sizes.length)
head[2]=1;head[4]=sizes.length
let off=head.length
sizes.forEach((n,i)=>{let p=6+16*i;head[p]=head[p+1]=n&255;head[p+4]=1;head[p+6]=32;head.writeUInt32LE(icons[i].length,p+8);head.writeUInt32LE(off,p+12);off+=icons[i].length})
writeFileSync(new URL('orbit.ico',dir),Buffer.concat([head,...icons]))
writeFileSync(new URL('mark.png',dir),icons.at(-1))
if(process.argv.includes('--icons')){
  const previews=new URL('../artifacts/icon-check/',import.meta.url)
  mkdirSync(previews,{recursive:true})
  sizes.forEach((n,i)=>writeFileSync(new URL(n+'.png',previews),icons[i]))
  console.log('已生成并检查尺寸',sizes)
  process.exit(0)
}
const H=480,W=H*6, pixels=new Float32Array(W*H*3)
const C=W-H*1.56,D=H*.685,R=H*.572
const angle=.276, ca=cos(angle),sa=sin(angle)
function add(x,y,r,g,b){
  if(x<0||y<0||x>=W||y>=H)return
  const i=3*(y*W+x)
  pixels[i]+=r;pixels[i+1]+=g;pixels[i+2]+=b
}
for(let j=0;j<H;j++)for(let i=0;i<W;i++){
  const x=(i-C)/H,y=(j-D)/H, d=hypot(x,y)
  let w=cloud(x*1.4,y*2.6,6.1,6),s=cloud(3*x+w,y*6+w,1.1,7,.62)
  const band=y+.29*x+.32+.21*w+.06*s
  const halo=exp(-d*1.5), fog=gauss(band/.39)*gauss(x/1.9)*(.86+w*.76+.33*s)
  const haze=gauss((band+.12)/.09)*gauss((x-.2)/1.36)*max(0,.36+w+s*.52)
  const violet=gauss((y+x*.2-.04)/.55)*gauss((x-.82)/.8)*(.86+s*.4)
  const cyan=gauss((x+.53)/.55)*gauss((y+.25)/.36)
  const fadeIn=fade(sat((x+3.35)/2.4))
  let r=14+fadeIn*(26*halo+35*fog+65*haze+82*violet+22*cyan)
  let g=20+fadeIn*(48*halo+54*fog+70*haze+36*violet+75*cyan)
  let b=42+fadeIn*(102*halo+105*fog+95*haze+108*violet+88*cyan)
  const dust=(rand()-.5)*(2+fadeIn*3)
  add(i,j,r+dust,g+dust,b+dust)
}
for(let k=0;k<2300;k++){
  let xx=rand()*W, yy=rand()*H, v=pow(rand(),6), a=(.08+.89*v)*(.4+.6*fade(sat((xx-C+H*3)/(H*2)))),sz=.36+.56*v
  for(let x=floor(xx)-3;x<=xx+3;x++)for(let y=floor(yy)-3;y<=yy+3;y++){
    const q=a*gauss(hypot(x-xx,y-yy)/sz)
    add(x,y,227*q,240*q,255*q)
  }
}
function light(x,y,size,p){
  const m=size*7
  for(let u=floor(x-m);u<=x+m;u++)for(let v=floor(y-m);v<=y+m;v++){
    let dx=(u-x)/size,dy=(v-y)/size,l=hypot(dx,dy)
    const f=(.25*gauss(l/3)+1.3*gauss(l/.63)+.48*gauss(dx/.13)*gauss(dy/2.5)+.64*gauss(dy/.13)*gauss(dx/3.8))*p
    add(u,v,208*f,234*f,255*f)
  }
}
for(const [x,y,z] of [[-1.9,-.48,3],[-1.46,.03,2],[-.93,-.52,2.5],[.95,-.41,3],[.83,.045,1.8],[-2.63,-.02,2.4],[-.46,-.49,2.3]])light(C+x*H,D+y*H,z,.96)
function ring(front){
  for(let j=0;j<H;j++)for(let i=max(0,C-2.45*H|0);i<W;i++){
    let x=(i-C)/R,y=(j-D)/R,u=x*ca-y*sa,v=y*ca+x*sa
    if((v>0)!==front)continue
    let q=hypot(u,(v+.042)/.19)
    const speck=.72+.23*noise(22*q,0,0)+.44*noise(197*q,21,0)+.25*noise(639*q,2,0)
    const lit=front?1:.56, radial=gauss((q-2.08)/.41)*.17+gauss((q-1.9)/.078)*.24
    const edge=gauss((q-1.77)/.009)*.65+gauss((q-1.806)/.02)*.53+gauss((q-2.31)/.013)*.89+gauss((q-2.335)/.007)*.58+gauss((q-2.64)/.008)*.56+gauss((q-3.3)/.008)*.32
    const f=(radial*speck+(q>1.76&&q<2.32?.49:0)*speck*speck+edge)*lit*(.62+.38*gauss((u+1.69)/1.1))
    const hue=sat((u+.9)/2.2)
    add(i,j,f*(139+93*hue),f*(199-55*hue),f*255)
  }
}
function sphere(cx,cy,r,moon=false){
  for(let y=max(0,floor(cy-1.33*r));y<min(H,cy+1.33*r);y++)for(let x=max(0,floor(cx-1.33*r));x<min(W,cx+1.33*r);x++){
    const u=(x-cx)/r,v=(y-cy)/r,l=hypot(u,v),z=sqrt(max(0,1-l*l))
    const a=moon?.8*u-.6*v:-.625*u-.78*v
    const br=sat((a+.21)/1.2),rim=exp(-abs(l-1)*55)*br
    if(l>1){const halo=(.29*exp(-(l-1)*13)+.68*exp(-(l-1)*91))*br;add(x,y,112*halo,194*halo,255*halo);continue}
    const n=cloud(u*4,v*4,z*4,7,.56)
    const swirl=v*.82+u*.36-.28*z+.065*n
    const s=cloud(u*5+n,swirl*26,z*4,8,.62)
    const t=cloud(u*15+s,v*17+s,z*15,6,.64)
    const cloudiness=sat((s+t*.83+n*.34+.045)*1.5)
    const daylight=sat(.75*a-.82*z+.26), dusk=.05+1.28*daylight
    const grain=(rand()-.5)*6, detail=(.44*cloudiness+.16*t+.17*s+.1*n)*dusk
    const rime=pow(1-z,2.88)*(.2+br*.89)
    const blue=pow(daylight,1.7), ref=gauss((l-.993)/.021)
    const redRim=sat(u+.16)*ref
    const d=3*(x+y*W)
    const top=gauss((v+.7)/.52)*gauss((u-.07)/.7)
    pixels[d]=11+16*daylight+42*blue+detail*103+grain+104*rim+92*rime+60*redRim+19*top
    pixels[d+1]=14+56*daylight+55*blue+detail*115+grain+144*rim+110*rime+40*redRim+9*top
    pixels[d+2]=39+118*daylight+60*blue+detail*129+grain+167*rim+137*rime+140*redRim+29*top
  }
}
ring(false)
sphere(C,D,R)
ring(true)
sphere(C-1.03*H,D-.31*H,26,true)
light(C-.42*H,D-.392*H,14,1.16)
light(C+.587*H,D+.042*H,7,.86)
light(C-1.27*H,D+.235*H,6,.78)
const rgb=Buffer.from(pixels.map(v=>round(min(255,max(0,v)))))
writeFileSync(new URL('orbit.png',dir),png(W,H,rgb))
console.log('轨道主题已生成',W,H)
