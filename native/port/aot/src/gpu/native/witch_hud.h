// HUD reconstruction uses the original atlas at every setting. This filter has no
// icon ID, absolute position, predefined silhouettes, palette or tint. All 16 taps
// are linear texture reads with premultiplied alpha. UE3 applies the command state.
R"shader(
float WWHudDelta(float4 u, float4 v) {
  float4 e=abs(u-v);
  return max(e.a,dot(e.rgb,float3(.25,.65,.10)));
}
// The source is premultiplied. Keep the transparency of the fine red contour
// and the little metal reflections on the wheel, even at their middle mip.
// A group's 8x8 output always covers whole 2x2 or 4x4 source footprints.
groupshared float3 WWHudOpacity[64];
float WWCoverage(float filtered, float target, float lower, float upper, uint2 lane){
  WWHudOpacity[lane.y*8u+lane.x]=float3(filtered,lower,upper);
  GroupMemoryBarrierWithGroupSync();
  uint2 anchor=lane & ~(enlargement-1u).xx;
  uint addr=anchor.y*8u+anchor.x;
  float3 area=0.0;
  [branch] if(enlargement==4u) {
    [unroll] for(uint j=0;j<4u;++j)
       [unroll] for(uint i=0;i<4u;++i) area+=WWHudOpacity[addr+j*8u+i];
    area*=1.0/16.0;
  } else {
    area=0.25*(WWHudOpacity[addr]+WWHudOpacity[addr+1]+WWHudOpacity[addr+8]+WWHudOpacity[addr+9]);
  }
  // Recover the source area in partly covered pixels. Each subpixel only
  // contributes as far as the neighbouring taps permit, so clamping at the
  // upper or lower bound cannot undo the correction for a thin contour.
  float diff=target-area.x;
  float room=diff>0.0 ? area.z-area.x : area.x-area.y;
  float localRoom=diff>0.0 ? upper-filtered : filtered-lower;
  // A high-resolution contour may legitimately have a smoother tangent.
  // Never move it across the original half-opacity threshold when reduced.
  float mixWeight=lerp(.12,.38,smoothstep(.03,.27,min(target,1-target)));
  if(target>.50 && area.x<.504)mixWeight=max(mixWeight,saturate((.506-area.x)/max(.000001,diff)));
  if(target<.50 && area.x>.496)mixWeight=max(mixWeight,saturate((area.x-.494)/max(.000001,-diff)));
  return filtered+mixWeight*clamp(diff/max(room,1e-6),-1.,1.)*localRoom;
}
// Estimate edge tangent and anisotropy from both opacity and the
// premultiplied colours. A curve can have a bright outer edge and a
// dark inner one. Opposite gradients describe the same orientation.
float4 WWFollow(float4 s[16],float2 uv,float4 regular,float4 lo,float4 hi){
  float3 m=0.0;
  [unroll] for(int j=0;j<3;j++){
    [unroll] for(int i=0;i<3;i++){
      int t=i+j*4;
      float4 nx=s[t+1]+s[t+5]-s[t]-s[t+4];
      float4 ny=s[t+4]+s[t+5]-s[t]-s[t+1];
      float2 off=float2(i,j)-uv-.5;
      float w=exp2(-.84*dot(off,off));
      m+=w*float3(dot(nx,nx),dot(ny,ny),dot(nx,ny));
    }
  }
  float2 orientation=float2(m.x-m.y,2*m.z);
  float span=length(orientation);
  float confidence=saturate(span/(m.x+m.y+.003));
  float2 normal=sqrt(saturate(.5+.5*float2(1,-1)*orientation.x/max(.000001,span)));
  normal.y*=orientation.y<0?-1:1;
  float2 along=float2(-normal.y,normal.x);
  float4 sum=0;
  float weights=0;
  float k=lerp(2.05,.59,smoothstep(.09,.75,confidence));
  [unroll] for(int y=0;y<4;y++) {
    [unroll] for(int x=0;x<4;x++) {
      float2 off=float2(x-1,y-1)-uv;
      float r=dot(off,normal),t=dot(off,along);
      float w=exp2(-2.64*r*r-k*t*t)*(1.0-1.505*r*r);
      sum+=w*s[x+4*y];
      weights+=w;
    }
  }
  float4 guided=clamp(sum/max(.0001,weights),lo,hi);
  float4 range=max(hi-lo,.001.xxxx);
  float4 f=saturate((guided-lo)/range);
  float4 smooth=f*f*(3-2*f);
  float4 strength=smoothstep(.051.xxxx,.36.xxxx,range);
  guided=lo+range*lerp(lerp(f,smooth,.25),lerp(smooth,smooth*smooth*(3-2*smooth),.43),strength);
  return lerp(regular,guided,.998*smoothstep(.03,.54,confidence));
}
float4 WWHud(float4 s[16], float2 uv, float4 cubic, uint2 lane) {
  float4 a=s[5],b=s[6],c=s[9],d=s[10];
  float4 lo=min(min(a,b),min(c,d));
  float4 hi=max(max(a,b),max(c,d));
  // Estimate two possible continuations across this cell. A single bright
  // pixel should not turn into a stroke unless adjacent samples agree.
  float ad=WWHudDelta(a,d);
  float bc=WWHudDelta(b,c);
  float pathAD=ad+.32*(WWHudDelta(s[1],b)+WWHudDelta(s[4],c)+
                        WWHudDelta(b,s[11])+WWHudDelta(c,s[14]));
  float pathBC=bc+.32*(WWHudDelta(s[2],a)+WWHudDelta(s[7],d)+
                        WWHudDelta(a,s[8])+WWHudDelta(d,s[13]));
  float confidence=saturate(abs(pathAD-pathBC)/(pathAD+pathBC+.025));
  float2 f=lerp(uv, uv*uv*(3.0-2.0*uv), .28);
  float4 base=lerp(lerp(a,b,f.x),lerp(c,d,f.x),f.y);
  float offset=pathAD<pathBC ? min(f.x*(1-f.y),f.y*(1-f.x)) :
                             -min(f.x*f.y,(1-f.x)*(1-f.y));
  float4 diagonal=base+(a+d-b-c)*offset;
  // Limit cubic sharpening to the immediate cell, including the alpha channel.
  // This also keeps an empty region empty, even next to another packed icon.
  float4 linearTap=lerp(lerp(a,b,uv.x),lerp(c,d,uv.x),uv.y);
  float4 sharp=clamp(base+1.23*(cubic-linearTap),lo,hi);
  float4 result=lerp(sharp,diagonal,smoothstep(.03,.78,confidence)*.81);
  result=WWFollow(s,uv,result,lo,hi);
  float4 w=float4(a.a,b.a,c.a,d.a);
  float4 valid=step((.5/255.0).xxxx,w);
  float4 invA=rcp(max(w,(.5/255.0).xxxx));
  float3 ca=a.rgb*invA.x,cb=b.rgb*invA.y,cc=c.rgb*invA.z,cd=d.rgb*invA.w;
  float3 minC=min(min(ca+1.0-valid.x,cb+1.0-valid.y),min(cc+1.0-valid.z,cd+1.0-valid.w));
  float3 maxC=max(max(ca,cb),max(cc,cd));
  float opacity=clamp(result.a,lo.a,hi.a);
  // Near a transparent edge, keep the visible colour from the nearest
  // covered samples. Black RGB in the unused part of an atlas is padding.
  float3 colour=result.rgb/max(opacity,.5/255.0);
  float3 safe=base.rgb/max(base.a,.5/255.0);
  colour=lerp(safe,colour,smoothstep(.03,.27,opacity));
  float covering=uv.y<.5?(uv.x<.5?w.x:w.y):(uv.x<.5?w.z:w.w);
  opacity=clamp(WWCoverage(opacity,covering,lo.a,hi.a,lane),lo.a,hi.a);
  return opacity<.5/255.0 ? 0.0.xxxx : float4(clamp(colour,minC,maxC),opacity);
}
)shader"
