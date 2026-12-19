#version 330
// 固定光源掠过唱片，中心标签取自岛上同一张封面，低频改变外圈的辉光。
uniform sampler2D cover;
uniform float time, power, opacity;
in vec2 pos;
out vec4 frag;
void main(){
    float r=length(pos);
    float a=atan(pos.y,pos.x);
    float angle=time*3.490659;
    vec2 p=mat2(cos(angle),-sin(angle),sin(angle),cos(angle))*pos;
    float sweep=pow(abs(cos(a+.96+.07*sin(time*.8))),9.);
    float groove=.5+.5*sin(515.*r+1.8*cos(r*47.)+.3*sin(4.*a-4.*angle));
    vec3 c=vec3(.039,.048,.09)+.038*groove;
    c+=sweep*(.21+.12*groove)*(.63+.37*cos(vec3(0.,2.,4.)+4.*r+2.*a));
    float prism=pow(abs(cos(a+.95+.1*sin(.8*time))),44.);
    c+=prism*vec3(.23,.19,.33)*(.38+.62*groove);
    c+=vec3(.11,.09,.15)*pow(.5+.5*cos(43.*r),42.);
    c+=vec3(.14,.35,.49)*smoothstep(.95,.968,r)*(.42+.58*cos(2.*a+time*.8));
    c+=vec3(.54,.56,.69)*(.7+.3*power)*smoothstep(.963,.971,r);
    c+=vec3(.22,.16,.28)*(1.-smoothstep(.001,.008,abs(r-.495)));
    float m=1.-smoothstep(.971,.976,r);
    vec3 art=texture(cover,clamp(p/.94+.5,0.,1.)).rgb;
    c=mix(art,c,smoothstep(.467,.471,r));
    c=mix(c,vec3(1.,.71,.82),1.-smoothstep(.001,.006,abs(r-.055)));
    frag=vec4(c,opacity*m*smoothstep(.025,.032,r));
}
