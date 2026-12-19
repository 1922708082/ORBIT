#version 330
// 由相机射线与球体、环平面求交，光源、轨道和星场独立运动。
uniform vec2 res;
uniform float time,impact;
uniform vec3 tint;
uniform vec2 center;
uniform float size;
out vec4 frag;
float hash(vec2 p) {
 vec3 p3=fract(vec3(p.xyx)*vec3(.1031,.11369,.13787));
 p3+=dot(p3,p3.yzx+19.19);
 return fract((p3.x+p3.y)*p3.z);
}
float noise(vec2 p) {
 vec2 i=floor(p),u=fract(p);u=u*u*(3.-2.*u);
 return mix(mix(hash(i),hash(i+vec2(1,0)),u.x),mix(hash(i+vec2(0,1)),hash(i+vec2(1,1)),u.x),u.y);
}
float stars(vec2 p,float cell,float t) {
 vec2 k=p*cell+vec2(2.*t,.71*t);
 vec2 i=floor(k);
 float j=hash(i);
 vec2 f=fract(k)-.2-.6*vec2(hash(i+5.),hash(i+39.));
 return pow(j,11.)*exp(-length(f)*28.)*(.65+.35*sin(j*28.+time*1.73));
}
void main() {
 vec2 uv=gl_FragCoord.xy/res;
 vec2 p=(uv-.5)*vec2(1.77778,1.);
 vec2 v=p-center;
 float t=time*.074;
 vec3 col=vec3(.019,.026,.058)+.045*tint;
 float cloud=noise(p*3.+vec2(.34*t,-.12*t))*.63+noise(p*7.3+vec2(.1*t,.11*t))*.26+noise(p*14.-vec2(t*.1,0))*.11;
 col+=tint*.25*pow(cloud,2.)*(.35+.65*exp(-2.*abs(v.y+.32*v.x)));
 col+=vec3(.78,.87,1.)*(stars(p,47.,t)+stars(p,102.,t*.53)*.72+stars(p,180.,t*.28)*.53);
 float dist=length(v)/size;
 vec3 accent=mix(vec3(.17,.73,1.),tint,.62);
 vec3 light=normalize(vec3(-.71+.42*sin(t),.92,-.26));
 float tilt=.29+.13*sin(t*.53);
 vec3 axis=normalize(vec3(-tilt,1.,.31+.082*cos(t)));
 vec3 right=normalize(cross(axis,vec3(0.,0.,1.)));
 vec3 across=cross(right,axis);
 col+=accent*(.24*exp(-abs(dist-1.)*4.)+.051*exp(-abs(dist-1.)*1.8));
 vec3 ro=vec3(0,0,4.8);
 vec3 rd=normalize(vec3(v/size,-4.6947));
 float b=dot(ro,rd),det=b*b-22.04,hit=10000.;
 if(det>0.){
  hit=-b-sqrt(det);
  vec3 n=normalize(ro+hit*rd);
  float lum=max(0.,dot(light,n));
  float lat=dot(n,axis);
  float x=n.x*2.-t*.65;
  float curl=noise(vec2(x*1.7,lat*7.))*.042+noise(vec2(x*4.,lat*16.))*.007;
  float grain=noise(vec2(x,(lat+curl)*26.))*.14+noise(vec2(x*2.,(lat+curl)*81.))*.08;
  grain+=.026*noise(vec2(x*5.,(lat+curl)*270.));
  float shadowT=-lat/dot(light,axis);
  float shadowR=length(n+light*shadowT);
  if(shadowT>0.)lum*=1.-.48*exp(-43.*pow(abs(shadowR-1.58),2.));
  float rim=pow(1.-max(dot(n,-rd),0.),2.7);
  col=.014+vec3(.009,.014,.032)+tint*(.035+lum*(.24+grain)+rim*.62);
  col+=vec3(.49,.78,1.)*rim*(.15+lum*2.6)+tint*pow(lum,5.)*.28;
  col+=.22*pow(lum,9.)*accent;
 }
 float d=-dot(axis,ro)/dot(rd,axis);
 vec3 at=ro+d*rd;float radius=length(at);
 if(d>0.&&d<hit&&radius>1.09&&radius<2.7){
   float a=atan(dot(at,across),dot(at,right));
   float band=exp(-23.04*(radius-1.59)*(radius-1.59));
   float dust=.06+.39*noise(vec2(radius*81.,a*.4-t))+.55*noise(vec2(radius*189.,a*1.35-t*1.7));
   float dashes=pow(.5+.5*cos(a+time*.86),23.);
   float tr=abs(radius-2.11),tr2=abs(radius-1.35);
   float aa=clamp(fwidth(radius)*res.y/1080.,.001,.08);
   float tail=(.10+1.7*dashes)*exp(-tr/(aa*1.2));
   float core=exp(-tr2/(aa*1.4));
   vec3 icy=mix(accent,vec3(.86,.86,1.),.47+.38*sin(a*2.-t));
   float sunlight=dot(at,light)>0.?1.:smoothstep(.88,1.12,length(cross(at,light)));
   col+=icy*(tail+.32*core+(.48+impact*.14)*band*dust+exp(-tr*40.)*dashes*.33)*(.26+.74*sunlight);
   col+=vec3(.89,.80,1.)*exp(-tr*38.-(1.-cos(a+time*.86))*1800.);
   col+=tint*exp(-abs(radius-2.45)/aa)*.115;
 }
 // 倾斜轨道上的小卫星与主星共享光源和深度，掠过背面时被球体遮挡。
 float theta=1.22+time*.22;
 vec3 moon=1.91*(cos(theta)*right+sin(theta)*across);
 moon.z+=.41*axis.z*cos(theta);
 vec3 cam=ro-moon;
 float foot=dot(cam,rd);
 vec3 off=cam-rd*foot;
 float edge=length(off),radiusMoon=.047;
 if(-foot<hit+radiusMoon && edge<radiusMoon+.003){
   vec3 mn=normalize(off-rd*sqrt(max(0.,radiusMoon*radiusMoon-edge*edge)));
   float day=max(0.,dot(mn,light));
   float rim=pow(1.-max(0.,dot(mn,-rd)),3.);
   vec3 satellite=.035*tint+day*mix(accent,vec3(.79,.91,1.),.67)+rim*(.08+.62*day);
   col=mix(col,satellite,1.-smoothstep(radiusMoon-.002,radiusMoon+.002,edge));
 }
 col+=vec3(.55,.75,1.)*exp(-abs(dist-1.)*168.)*(.07+.82*max(0.,dot(normalize(v),light.xy)));
 col*=1.03-.26*dot(p,p);
 col+=(hash(gl_FragCoord.xy)-.5)*(res.y>1080.?.004:.009);
 frag=vec4(clamp(col,0.,1.),1.);
}
