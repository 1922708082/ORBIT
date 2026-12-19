#version 330
// 从半浮点合成缓冲直接生成 10 bit BT.709 限幅 YUV。交错 UV 使用 2×2 像素的平均色。
uniform sampler2D scene;
layout(location=0) out uint code;
float luma(vec3 rgb){ return dot(rgb,vec3(.2126,.7152,.0722)); }
vec3 pixel(ivec2 xy) {
    return clamp(texelFetch(scene,xy,0).rgb,0.,1.);
}
void main(){
    ivec2 p=ivec2(gl_FragCoord.xy);
    int h=textureSize(scene,0).y;
    float v;
    if(p.y<h){
        v=64.+876.*luma(pixel(ivec2(p.x,h-1-p.y)));
    }else{
        ivec2 s=ivec2(p.x&~1,h-2-2*(p.y-h));
        vec3 rgb=.25*(pixel(s)+pixel(s+ivec2(1,0))+pixel(s+ivec2(0,1))+pixel(s+ivec2(1,1)));
        float y=luma(rgb);
        v=512.+896.*((p.x&1)==0 ? (rgb.b-y)/1.8556 : (rgb.r-y)/1.5748);
    }
    code=uint(round(v))<<6;
}
