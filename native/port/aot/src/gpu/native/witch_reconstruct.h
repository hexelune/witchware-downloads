// WitchWare / Army of Two. Compiled once, dispatched only for recognised original
// colour and interface textures. No pass over normal maps, shadow buffers or movies.
#pragma once
namespace ao2::gpu
{
static const char kWitchReconstruct[] = R"shader(
cbuffer Shape : register(b0)
{
  uint2 srcExtent;
  uint2 outExtent;
  uint srcMip;
  uint category;
  uint enlargement;
  uint detail;
};
Texture2D<float4> src : register(t0);
ByteAddressBuffer materialBands : register(t1);
RWTexture2D<unorm float4> dest : register(u0);

// The generated detail is attached to the original UV coordinates. The artist's
// original mip chain takes over as an object recedes. No screen-space noise.
float WWGrain(uint2 coord,uint surface){
  uint side=surface==1u?128u:(surface==3u?256u:512u);
  uint start=surface==1u?0u:(surface==2u?16384u:(surface==3u?278528u:344064u));
  uint2 q=coord&((2u*side-1u).xx);
  q=min(q,(2u*side-1u).xx-q);
  uint index=start+q.x+q.y*side;
  uint word=materialBands.Load(index&0xfffffffcu);
  return (float((word>>((index&3u)*8u))&255u)-128.0)*(1.0/44.0);
}
float3 WWSurface(float3 rgb,float3 span,uint2 texel,uint surface){
  float coverage=1.0;
  [branch] if(surface>4u) {
    // All ten maps share a normalized UV grid. A texel stores a band
    // and seam weight. Blank marks preserve the source reconstruction.
    uint2 uv=min((texel*128u)/outExtent,uint2(127,127));
    uint index=606208u+(surface-5u)*16384u+uv.y*128u+uv.x;
    uint sampleBits=materialBands.Load(index&0xfffffffcu);
    uint mark=(sampleBits>>((index&3u)*8u))&255u;
    coverage=float(mark&63u)*(1.0/63.0)*(surface>=13u?0.68:1.0);
    // Unpainted regions have zero coverage. Keep the subsequent read
    // inside a real band even when the compiler flattens the condition.
    surface=max(1u,mark>>6u);
  }
  float l=dot(rgb,float3(.25,.65,.10));
  float edge=max(span.x,max(span.y,span.z));
  float protection=(1.0-smoothstep(.058,.245,edge)) * smoothstep(.018,.135,l) *
                   (1.0-smoothstep(.69,.96,l));
  // Preserve printed markings, paint boundaries and densely engraved areas.
  float gain=surface==1u?.032:(surface==2u?.020:(surface==3u?.026:.034));
  float pulse=clamp(WWGrain(texel,surface)*gain,-.088,.088);
  float3 reflectance=lerp(l.xxx,rgb,.70);
  float3 amount=clamp(.19+reflectance*1.72,.24,1.08);
  return clamp(rgb+amount*protection*pulse*coverage,0.0,1.0);
}
float4 Fetch(int2 xy) {
  // Wrap repeating diffuse surfaces at the seam. Clamp menu / actor atlases.
  xy = category == 4 ? (xy + int2(srcExtent)) & (int2(srcExtent) - 1) :
                       clamp(xy, int2(0,0), int2(srcExtent) - 1);
  return src.Load(int3(xy, int(srcMip)));
}
float4 Weights(float x) {
  float d = x * (1.0-x);
  // Cubic reconstruction. Negative lobes are limited by the nearest four
  // samples below to keep fine dark outlines from acquiring white fringes.
  float a = -0.62 * d;
  return float4(a*(1-x), 1.0 - 2.38*x*x + 1.38*x*x*x,
                1.0 - 2.38*(1-x)*(1-x) + 1.38*(1-x)*(1-x)*(1-x), a*x);
}
float Y(float4 c) {
  return dot(c.rgb,float3(0.25,0.65,0.1)) + (category < 3 ? c.a*0.65 : 0.0);
}
// A small discontinuity where adjacent 4x4 BC blocks chose different
// endpoints can look like a grid when enlarged. Estimate the jump above
// the slope on both sides. Strong edges and busy surfaces keep their colour.
float3 WWSeam(float3 ll,float3 l,float3 r,float3 rr,float t) {
  float3 delta=r-l;
  float3 residual=delta-0.5*((l-ll)+(rr-r));
  float3 dist=abs(delta);
  float largest=max(dist.r,max(dist.g,dist.b));
  float3 busy=abs(l-ll)+abs(rr-r);
  float weight=(1.0-smoothstep(0.028,0.10,largest))*
               (1.0-smoothstep(0.022,0.13,max(busy.r,max(busy.g,busy.b))));
  return clamp(residual,-0.05.xxx,0.05.xxx)*weight*(0.5-t)*0.78;
}
float WWFine(float4 center,float4 left,float4 right,float4 top,float4 bottom) {
  float v=Y(center), l=Y(left), r=Y(right), u=Y(top), b=Y(bottom);
  float2 g=abs(float2(r-l,b-u));
  // Restore texture detail along edges. Do not ring across silhouettes.
  float2 sn=1-smoothstep(0.042.xx,0.26.xx,g);
  float2 hi=float2(v,v)-0.5*float2(l+r,u+b);
  return dot(hi,sn)*0.5;
}
)shader"
#include "witch_hud.h"
R"shader(
[numthreads(8,8,1)]
void Build(uint3 tid : SV_DispatchThreadID, uint3 lane : SV_GroupThreadID)
{
  bool validPixel=all(tid.xy<outExtent);
  if(enlargement==1) {
    // All original lower mip levels keep the game's filtering, with no
    // repeated contrast boost or re-encoding back into a block format.
    if(validPixel)dest[tid.xy]=Fetch(int2(tid.xy));
    return;
  }
  float2 coord=(float2(tid.xy)+0.5)/float(enlargement)-0.5;
  int2 p=int2(floor(coord));
  float2 f=frac(coord);
  float4 kx=Weights(f.x),ky=Weights(f.y);
  kx/=dot(kx,1.0.xxxx);
  ky/=dot(ky,1.0.xxxx);
  float4 s[16];
  float4 bicubic=0;
  [unroll] for(int j=0;j<4;j++) {
    float4 row=0;
    [unroll] for(int i=0;i<4;i++) {
      float4 tap=Fetch(p+int2(i-1,j-1));
      if(category < 3)tap.rgb*=tap.a;
      row+=tap*kx[i];
      s[4*j+i]=tap;
    }
    bicubic+=row*ky[j];
  }
  [branch] if(category==1) {
    float4 hudResult=WWHud(s,f,bicubic,lane.xy);
    if(validPixel)dest[tid.xy]=hudResult;
    return;
  }
  if(!validPixel)return;
  float4 a=s[5],b=s[6],c=s[9],d=s[10];
  float4 lo=min(min(a,b),min(c,d));
  float4 hi=max(max(a,b),max(c,d));
  float4 span=hi-lo;
  float4 linearValue=lerp(lerp(a,b,f.x),lerp(c,d,f.x),f.y);
  // Contrast-directed interpolation across a diagonal. Favour the diagonal
  // with the smoother continuation, while maintaining subpixel alignment.
  float ad=abs(Y(a)-Y(d)),bc=abs(Y(b)-Y(c));
  float4 diag0=linearValue + (a+d-b-c)*min(f.x*(1-f.y),f.y*(1-f.x));
  float4 diag1=linearValue - (a+d-b-c)*min(f.x*f.y,(1-f.x)*(1-f.y));
  float w=saturate((abs(bc-ad)-0.025)/(bc+ad+0.08));
  bicubic=lerp(bicubic,ad<bc?diag0:diag1,w*(category<=2 ? 0.68 : 0.50));
  float4 outside=(s[1]+s[2]+s[4]+s[7]+s[8]+s[11]+s[13]+s[14])*0.125;
  float local=Y(0.25*(a+b+c+d))-Y(outside);
  bool quality=category>=3 && (detail&255u)>=2;
  float amount=category<=2 ? 0.15 : (quality ? 0.38 : 0.24);
  float limit=category<=2 ? 0.025 : 0.048;
  [branch] if(quality){
    // Use the same 16 taps. Keeping the signed residual local avoids
    // synthesising noise on skin, hardening masks or touching material alpha.
    float2 aa=float2(WWFine(a,s[4],b,s[1],c),WWFine(b,a,s[7],s[2],d));
    float2 bb=float2(WWFine(c,s[8],d,a,s[13]),WWFine(d,c,s[11],b,s[14]));
    float2 band=lerp(aa,bb,f.y);
    float reconstruction=lerp(band.x,band.y,f.x);
    float strength=category==3 ? 0.65 : 0.51;
    float3 correction=0.0.xxx;
    if((p.x&3)==3) correction+=lerp(WWSeam(s[4].rgb,a.rgb,b.rgb,s[7].rgb,f.x),
                                     WWSeam(s[8].rgb,c.rgb,d.rgb,s[11].rgb,f.x),f.y);
    if((p.y&3)==3) correction+=lerp(WWSeam(s[1].rgb,a.rgb,c.rgb,s[13].rgb,f.y),
                                     WWSeam(s[2].rgb,b.rgb,d.rgb,s[14].rgb,f.y),f.x);
    bicubic.rgb+=correction;
    float flat=1.0-smoothstep(0.002,0.019,max(abs(correction.r),max(abs(correction.g),abs(correction.b))));
    local=lerp(local,reconstruction,0.68)*flat;
    amount=strength;
    limit=0.041;
  }
  bicubic.rgb+=clamp(local*amount, -limit, limit)*(category<=2?bicubic.a:1.0);
  float3 shoulder=span.rgb*0.08 + (category<3 ? 0.0 : 0.006);
  bicubic.rgb=clamp(bicubic.rgb,lo.rgb-shoulder,hi.rgb+shoulder);
  // In the game the alpha of a material can carry another signal.
  // Never apply illumination or contrast to that channel.
  bicubic.a=category<3 ? clamp(bicubic.a,lo.a,hi.a) : linearValue.a;
  if(category<3) {
    bicubic.rgb= bicubic.a>0.004 ? saturate(bicubic.rgb/bicubic.a) : 0.0.xxx;
  }
  uint material=detail>>16;
  [branch] if(quality && material>0u && material<=14u)
    bicubic.rgb=WWSurface(bicubic.rgb,span.rgb,tid.xy,material);
  dest[tid.xy]=saturate(bicubic);
}
)shader";
}
