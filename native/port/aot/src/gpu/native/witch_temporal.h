// Runtime HDR temporal antialiasing. Part of kPostShader in post_effects.h.
// History is pre-grade and pre-HUD. Its fourth channel belongs to the history
// only (log view depth). The actual scene alpha returns unchanged in resolve.
R"shader(
// A reversible highlight compression bounds the contribution of bright dust
// and specular highlights. Use a separate chroma box for coloured silhouettes.
float3 WwEncode(float3 c) {
    c=min(max(c,0.0.xxx),900.0.xxx);
    float y=dot(c,float3(0.25,0.5,0.25));
    return float3(y,0.5*(c.r-c.b),c.g-y)/(y+0.15);
}
float3 WwDecode(float3 c) {
    float a=c.x-c.z;
    return clamp(float3(a+c.y,c.x+c.z,a-c.y)*(0.15/max(1.0-c.x,0.00015)),0.0,900.0);
}
float3 WwClip(float3 sample0,float3 lo,float3 hi) {
    float3 mid=0.5*(lo+hi);
    float3 extent=0.5*(hi-lo)+0.0003;
    float3 delta=sample0-mid;
    float3 v=abs(delta)/extent;
    return mid+delta/max(1.0,max(v.x,max(v.y,v.z)));
}
float4 ps_ww_taa(VO i) : SV_Target {
    int2 p=int2(i.pos.xy);
    float w=clamp(t1.Load(int3(p,0)).r,0.1,kSky);
    float logZ=log2(w);
    float3 current=WwEncode(ColorLoad(p).rgb);
    float3 lo=current,hi=current;
    float3 m1=0.0.xxx,m2=0.0.xxx,weighted=0.0.xxx;
    float sum=0.0;
    // The sample grid was displaced by +p0.xy host pixels. The projection
    // constants and the accumulation buffer always use the undisplaced grid.
    [unroll] for(int y=-1;y<=1;++y){
        [unroll] for(int x=-1;x<=1;++x){
            int2 v=int2(x,y);
            float3 tap=WwEncode(ColorLoad(p+v).rgb);
            float2 o=float2(v)-p0.xy;
            float weight=exp2(-3.92*dot(o,o));
            lo=min(lo,tap);hi=max(hi,tap);
            m1+=tap;
            m2+=tap*tap;
            weighted+=tap*weight;
            sum+=weight;
        }
    }
    float3 nearColor=weighted/max(0.001,sum);
    float3 mean=m1/9.0;
    float3 dev=sqrt(max(0.0.xxx,m2/9.0-mean*mean));
    // Retain full detail on quiet surfaces and resolve sub-pixel coverage
    // near wires and foliage. A cut/resize starts a clean accumulation.
    float variation=hi.x-lo.x;
    float edge=smoothstep(0.013,0.095,variation);
    float3 present=lerp(current,nearColor,0.33+0.54*edge);
    float3 P=RayOf(i.uv)*min(w,1.0e6);
    float4 prev=P.x*prev_vp[0]+P.y*prev_vp[1]+P.z*prev_vp[2]+prev_vp[3];
    float2 prevUv=prev.xy/max(prev.w,0.0001)*float2(0.5,-0.5)+0.5;
    [branch] if(i0.x==0u || prev.w<=0.01 || any(prevUv<=0.0) || any(prevUv>=1.0))
        return float4(WwDecode(present),logZ);
    float speed=length((prevUv-i.uv)*view_size.xy);
    float motion=smoothstep(0.1,7.0,speed);
    float4 last=t2.SampleLevel(linear_clamp,prevUv,0);
    float prevZ=t2.SampleLevel(point_clamp,prevUv,0).a;
    float depthError=abs(prevZ-(w>5.0e6?logZ:log2(max(prev.w,0.1))));
    float visible=1.0-smoothstep(0.012,0.064,depthError);
    float3 history=WwEncode(last.rgb);
    float3 sigma=dev*(1.28-0.34*motion)+float3(0.0040,0.0030,0.0030);
    float3 limitLo=max(lo-0.001,mean-sigma);
    float3 limitHi=min(hi+0.001,mean+sigma);
    float3 old=WwClip(history,limitLo,limitHi);
    float lumaError=abs(history.x-present.x)/(0.032+variation);
    float3 diff=abs(history-old);
    float react=saturate(length(diff)*5.5+smoothstep(0.14,0.70,lumaError)*0.63);
    // UE3 supplies camera motion, not per-object vectors. Limit the history
    // near moving actors, at disocclusions and on changes of lighting.
    float confidence=lerp(0.81,0.88,edge);
    confidence-=motion*lerp(0.25,0.11,edge);
    confidence*=1.0-0.75*react;
    confidence*=lerp(0.16*(1.0-motion),1.0,visible);
    confidence*=1.0-0.49*motion*(1.0-smoothstep(120.0,420.0,w));
    float3 resolved=lerp(present,old,saturate(confidence));
    return float4(WwDecode(resolved),logZ);
}
float4 ps_ww_resolve(VO i) : SV_Target {
    int2 p=int2(i.pos.xy);
    float4 scene=ColorLoad(p);
    float3 stable=t1.Load(int3(p,0)).rgb;
    // Do not feed any high-frequency gain into the next frame. The dedicated
    // scene pass handles sharpness for every AA mode after this resolve.
    return float4(max(0.0.xxx,stable),scene.a);
}
)shader"
