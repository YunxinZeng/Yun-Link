// LinkDesk SDR projection adapter. The source is already decoded video.
// Neither game depth nor engine motion vectors exist in a screen mirror.
cbuffer Frame : register(b0) {
    uint width,height,fullRange,bt709;
    uint viewW,viewH,bgra,strength;
}
ByteAddressBuffer packed : register(t0);
RWTexture2D<float4> source : register(u0);
RWTexture2D<float> depth : register(u1);
RWTexture2D<float2> motion : register(u2);
RWTexture2D<float4> result : register(u3);
RWByteAddressBuffer display : register(u4);
float sampleByte(uint pos) {
    return (packed.Load(pos & ~3u) >> ((pos & 3u)*8u)) & 255u;
}
float3 inputRgb(uint2 at) {
    uint i = at.y*width + at.x;
    if(bgra){
        uint rgba = packed.Load(i*4);
        return float3((rgba>>16)&255,(rgba>>8)&255,rgba&255)/255.0;
    }
    uint chroma = width*height + (at.y/2)*(width/2) + at.x/2;
    float y = (sampleByte(i)-(fullRange?0.0:16.0))/(fullRange?255.0:219.0);
    float u = (sampleByte(chroma)-128.0)/(fullRange?255.0:224.0);
    float v = (sampleByte(chroma+width*height/4)-128.0)/(fullRange?255.0:224.0);
    return saturate(y.xxx+(bt709?float3(1.5748*v,-.187324*u-.468124*v,1.8556*u):
                               float3(1.402*v,-.344136*u-.714136*v,1.772*u)));
}
[numthreads(8,8,1)]
void Prepare(uint3 pos : SV_DispatchThreadID) {
    uint2 xy=pos.xy;
    if(xy.x>=viewW||xy.y>=viewH)return;
    uint2 p=min(uint2(width-1,height-1),xy);
    source[xy]=float4(inputRgb(p),1.0);
    depth[xy]=0.5;
    motion[xy]=0;
}
float luma(float3 c){return dot(c,float3(.2126,.7152,.0722));}
[numthreads(8,8,1)]
void Resolve(uint3 pos : SV_DispatchThreadID) {
    uint2 xy=pos.xy;
    if(xy.x>=width||xy.y>=height)return;
    float3 original=source[xy].rgb;
    float3 nr=result[xy].rgb;
    if(any(isnan(nr))||any(isinf(nr)))nr=original;
    // Back off near sharp glyphs, device chrome and flat interface areas.
    float l=luma(original);
    float4 d=abs(l-float4(
        luma(source[uint2(max(xy.x,1)-1,xy.y)].rgb),
        luma(source[uint2(min(xy.x+1,width-1),xy.y)].rgb),
        luma(source[uint2(xy.x,max(xy.y,1)-1)].rgb),
        luma(source[uint2(xy.x,min(xy.y+1,height-1))].rgb)));
    float contrast=max(max(d.x,d.y),max(d.z,d.w));
    float amount=(strength/100.0)*(.20+.80*smoothstep(.001,.018,contrast))*(1.0-.90*smoothstep(.14,.4,contrast));
    float3 c=saturate(original+clamp(nr-original,-.19,.19)*amount);
    uint3 b=uint3((bgra?c.bgr:c.rgb)*255+.5);
    display.Store((xy.y*width+xy.x)*4,b.x|(b.y<<8)|(b.z<<16)|0xff000000u);
}
