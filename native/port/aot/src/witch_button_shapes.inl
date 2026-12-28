// WitchWare / Army of Two. Geometry in local, device-independent units.
// Coordinates are evaluated at texel centres. The plate, inset shadows,
// machining, paint and ink are separate layers. Never filter a tiny glyph
// into an enlarged version of itself, or trace over the rest of the HUD.
namespace ww_buttons {
constexpr Color ink{.034f,.046f,.064f}, black{.008f,.013f,.024f};
constexpr Color white{1.f,1.f,1.f}, steel{.48f,.55f,.61f}, edge{.76f,.81f,.86f};
constexpr Color orange{1.f,.67f,.10f};
constexpr Color psInk[]={{.42f,.74f,1.f},{1.f,.32f,.38f},{1.f,.56f,.83f},{.16f,1.f,.90f}};
constexpr Color xboxPaint[]={{.27f,.76f,.12f},{.91f,.13f,.095f},{.10f,.45f,.99f},{1.f,.69f,.035f}};
inline float sat(float x){return std::clamp(x,0.f,1.f);}
inline float sq(float x){return x*x;}
inline float length(float x,float y){return std::sqrt(x*x+y*y);}
inline float ramp(float lo,float hi,float x){
  float t=sat((x-lo)/(hi-lo));
  return t*t*(3-2*t);
}
inline float capsule(float x,float y,float a,float b,float c,float d){
  const float dx=c-a,dy=d-b;
  const float t=sat(((x-a)*dx+(y-b)*dy)/(dx*dx+dy*dy));
  return length(x-a-t*dx,y-b-t*dy);
}
inline float rect(float x,float y,float w,float h,float r){
  float dx=std::abs(x)-w+r,dy=std::abs(y)-h+r;
  return length(std::max(dx,0.f),std::max(dy,0.f))+std::min(std::max(dx,dy),0.f)-r;
}
inline float letterB(float x,float y){
  // Two lobes with independent radii, flat terminals and open counters.
  const float a=length(std::max(x-.01f,0.f),y+.232f);
  const float b=length(std::max(x-.025f,0.f),y-.218f);
  const float shell=std::max(-.318f-x,std::min(a-.283f,b-.299f));
  const float holes=std::max(-.106f-x,std::min(a-.096f,b-.109f));
  return std::max(shell,-holes);
}
float signDistance(bool ps,int button,float x,float y){
  if(ps){
    switch(button){
      case 0:return capsule(std::abs(x),std::abs(y),0,0,.356f,.356f)-.091f;
      case 1:return std::abs(length(x,y)-.457f)-.084f;
      case 2:return std::abs(rect(x,y,.398f,.398f,.043f))-.079f;
      default:{
        const float u=std::abs(x);
        return std::min(capsule(u,y,0,-.528f,.505f,.366f),
                        capsule(u,y,0,.366f,.505f,.366f))-.079f;
      }
    }
  }
  switch(button){
    case 0:{
      const float stripe=.938f*(std::abs(x)-.299f-.353f*y);
      float legs=std::max(std::max(stripe-.113f,std::min(-stripe-.113f,y+.282f)),std::abs(y)-.513f);
      return std::min(legs,rect(x,y-.162f,.307f,.087f,.008f));
    }
    case 1:return letterB(x,y);
    case 2:return std::max(.843f*std::abs(std::abs(x)-.637f*std::abs(y))-.112f,std::abs(y)-.506f);
    default:{
      float fork=std::max(.863f*std::abs(std::abs(x)+.59f*(y-.055f))-.111f,
                          std::max(-.5f-y,y-.11f));
      return std::min(fork,rect(x,y-.257f,.115f,.245f,.004f));
    }
  }
}

// A shadow underneath a dark steel barrel and a radially lit, machined lip.
// Cold cyan, rose and blue are printed on smoked graphite. The Xbox set has
// white inset type on enamel. Its original 360 colours stay visible at 720p.
void face(Canvas &c,Box box,bool ps,int button){
  const float r=std::min(box.W(),box.H())*.479f;
  if(r<=1.f) return;
  const float cx=(box.x0+box.x1)*.5f,cy=(box.y0+box.y1)*.5f-.048f*r;
  const Color paint=ps?psInk[button]:xboxPaint[button];
  for(int j=int(std::floor(box.y0));j<int(std::ceil(box.y1));++j){
    for(int i=int(std::floor(box.x0));i<int(std::ceil(box.x1));++i){
      const float x=(i+.5f-cx)/r,y=(j+.5f-cy)/r,rad=length(x,y);
      const float base=length(x,y-.077f);
      if(std::min(rad,base)>1.035f) continue;
      const auto aa=[r](float d){return sat(.5f-r*d);};
      const float shell=std::min(rad,base);
      Color color=black;
      const auto over=[&](Color src,float a){color=Lerp(color,src,sat(a));};
      const float light=-.39f*x-.91f*y;
      over(Lerp(ink,steel,.24f+.19f*light),aa(base-.948f));
      over(black,aa(rad-.979f));
      // The brushed edge catches two strip lights and a narrower lower glint.
      const float lobe=ramp(.43f,.90f,std::abs(light));
      const float key=sat(.65f+.33f*lobe+.19f*light-.27f*ramp(.28f,.61f,x+y));
      const Color rim=Lerp(steel,white,key);
      over(rim,aa(rad-.93f));
      over(Lerp(steel,ink,sat(.47f+.44f*light)),aa(rad-.88f));
      over(black,aa(rad-.853f));
      const float shade=sat((y+.82f)*.60f);
      Color field=ps?Lerp(Color{.19f,.208f,.24f},Color{.052f,.055f,.077f},shade)
                    :Lerp(Lerp(paint,white,.09f),Lerp(paint,black,.33f),shade);
      field=Lerp(field,black,(ps?.47f:.38f)*ramp(.64f,.855f,rad));
      // Softbox reflection above, bounce from the ground across the low bevel.
      const float falloff=sat(1.f-sq((x+.26f)/.99f)-sq((y+.70f)/.52f));
      field=Lerp(field,white,(ps?.18f:.22f)*falloff*falloff);
      const float bounce=ramp(.31f,.78f,y)*ramp(.855f,.72f,rad);
      field=Lerp(field,ps?steel:paint,ps?.12f*bounce:.74f*bounce);
      over(field,aa(rad-.823f));
      const float shine=ramp(.09f,.71f,light)*ramp(.93f,.68f,rad);
      over(white,.40f*shine*aa(std::abs(rad-.784f)-.011f));
      over(ps?edge:paint,.42f*ramp(.2f,.77f,-light)*aa(std::abs(rad-.792f)-.014f));
      // Optically centre the outlined triangle and the high fork of Y.
      if(rad<.77f){
        const float d=signDistance(ps,button,x,y);
        const float recess=signDistance(ps,button,x,y-.031f);
        over(black,(ps?.63f:.45f)*ramp(.080f,-.015f,recess));
        over(black,(ps?.8f:.48f)*aa(d-.024f));
        const auto pigment=ps?Lerp(paint,white,.135f*(1.f-shade)):white;
        over(pigment,aa(d));
      }
      c.Blend(i,j,color,aa(shell-.991f));
    }
  }
}

Box cap(Canvas &c,const Box &b,float round=.18f){
  const float h=b.H(),r=h*round;
  FillRoundBox(c,b,r,black);
  Box skirt=b.Inset(h*.045f,h*.042f,h*.045f,h*.052f);
  FillRoundBox(c,skirt,r*.78f,[](float t){return Lerp(white,steel,ramp(.33f,.92f,t));});
  Box bevel=skirt.Inset(h*.023f,h*.023f,h*.023f,h*.044f);
  FillRoundBox(c,bevel,r*.68f,[](float t){return Lerp(edge,ink,ramp(.55f,1.f,t));});
  Box panel=bevel.Inset(.009f*h,.009f*h,.009f*h,.06f*h);
  FillRoundBox(c,panel,r*.65f,[](float t){
    return Lerp(white,Color{.758f,.797f,.829f},.07f+.89f*ramp(0,1,t));
  });
  return panel;
}

} // namespace ww_buttons

namespace ww_buttons {
Box fit(Box b,float aspect,float factor=1.f){
  const float h=std::min(b.W()/aspect,b.H())*factor;
  float dx=(b.W()-h*aspect)*.5f,dy=(b.H()-h)*.5f;
  return b.Inset(dx,dy,dx,dy);
}

void mouse(Canvas &c,const Box &cell,int lit){
  Box b=fit(cell,.666f);
  const float h=b.H(),cx=(b.x0+b.x1)*.5f;
  auto part=[=](float x,float y,float w,float v){
    return Box{cx+h*(x-w*.5f),b.y0+h*y,cx+h*(x+w*.5f),b.y0+h*(y+v)};
  };
  auto amber=[](float t){return Lerp(Color{1.f,.82f,.19f},Color{.99f,.47f,.035f},t);};
  FillRoundBox(c,b,h*.315f,black);
  const auto body=b.Inset(h*.045f,h*.041f,h*.045f,h*.05f);
  FillRoundBox(c,body,h*.272f,[](float t){return Lerp(white,steel,ramp(.44f,1.f,t));});
  const auto inset=body.Inset(.012f*h,.009f*h,.012f*h,.035f*h);
  FillRoundBox(c,inset,h*.26f,[](float t){return Lerp(white,edge,ramp(.38f,1.f,t));});
  const float split=b.y0+.452f*h,seam=.023f*h;
  if(lit==1 || lit==2){
    Box side=lit==1?Box{inset.x0,b.y0,cx,split}:Box{cx,b.y0,inset.x1,split};
    FillRoundBox(c,inset,h*.26f,amber,&side);
  }
  FillRoundBox(c,Box{body.x0-.005f*h,split-seam,body.x1+.005f*h,split+seam},seam*.5f,ink);
  FillRoundBox(c,Box{cx-seam,b.y0+.02f*h,cx+seam,split},seam*.3f,ink);
  FillRoundBox(c,part(0,.12f,.204f,.259f),h*.093f,ink);
  if(lit==3)FillRoundBox(c,part(0,.15f,.133f,.195f),h*.065f,amber);
  else FillRoundBox(c,part(0,.16f,.115f,.174f),h*.052f,steel);
  for(int j=0;j<2;j++)FillRoundBox(c,part(0,.213f+j*.055f,.101f,.017f),.006f*h,ink);
  if(lit<4){
    FillRoundBox(c,part(0,.623f,.05f,.148f),.02f*h,steel);
    FillRoundBox(c,part(0,.624f,.022f,.105f),.01f*h,white);
  }
}

// A long shoulder key and a shorter trigger have different proportions.
// The outside corner follows the curved grip, mirrored for left and right.
void shoulder(Canvas &c,TextRenderer &text,Box cell,bool ps,int button){
  const bool right=button&1,trigger=button<=5;
  static const char *names[]={"LT","RT","LB","RB","L2","R2","L1","R1"};
  const Box b=fit(cell,trigger?1.06f:1.47f,.982f);
  const float h=b.H(),w=b.W(),cx=(b.x0+b.x1)*.5f,cy=(b.y0+b.y1)*.5f;
  for(int j=int(b.y0);j<int(std::ceil(b.y1));++j)for(int i=int(b.x0);i<int(std::ceil(b.x1));++i){
    float x=(i+.5f-cx)*(right?-1.f:1.f),y=j+.5f-cy;
    float r=ps?(trigger?.218f:.229f):trigger?.184f:.17f;
    if(!ps && !trigger && x<0 && y<0)r=.478f;
    if(!ps && trigger && x>0 && y>0)r=.425f;
    if(!ps && trigger)x+=.095f*y;
    float d=rect(x,y,w*(trigger&&!ps?.443f:.493f),h*.492f,r*h);
    auto aa=[&](float v){return sat(.5f-d-h*v);};
    Color color=Lerp(white,steel,ramp(-.32f,.48f,y/h));
    color=Lerp(black,color,aa(.047f));
    color=Lerp(color,ink,aa(.078f)*ramp(.16f,.42f,y/h));
    color=Lerp(color,Lerp(white,edge,ramp(-.27f,.32f,y/h)),aa(.085f+.058f*ramp(.10f,.40f,y/h)));
    c.Blend(i,j,color,aa(0));
  }
  const float m=trigger?.054f*w:.031f*w;
  const auto face=b.Inset(m,.018f*h,m,.09f*h);
  DrawText(c,text,face,names[button-4+(ps?4:0)],int(h*(trigger?.965f:1.235f)));
}
void system(Canvas &c,Box cell,bool ps,bool next){
  const auto b=fit(cell,ps?1.51f:1.29f,.92f);
  const float cx=(b.x0+b.x1)*.5f;
  const Box top=cap(c,b,ps?.27f:.50f);
  const float cy=(top.y0+top.y1)*.5f,h=top.H();
  if(ps && !next)FillRoundBox(c,Box{cx-.366f*h,cy-.230f*h,cx+.366f*h,cy+.230f*h},h*.045f,ink);
  else FillArrow(c,cx+(next?.05f:-.05f)*h,cy,.517f*h,next?1:3,ink);
}

constexpr float dx[]={0,.707107f,1,.707107f,0,-.707107f,-1,-.707107f};
constexpr float dy[]={-1,-.707107f,0,.707107f,1,.707107f,0,-.707107f};
void direction(Canvas &c,Box cell,bool ps,int dir){
  Box box=fit(cell,1.f,.995f);
  const float r=box.W()*.5f,cx=box.x0+r,cy=box.y0+r;
  // Four separate keys on the PS pad, one continuous hat on Xbox.
  for(int j=int(box.y0);j<int(std::ceil(box.y1));++j)for(int i=int(box.x0);i<int(std::ceil(box.x1));++i){
    float x=(i+.5f-cx)/r,y=(j+.5f-cy)/r,rad=length(x,y);
    float a=std::max(std::abs(x),std::abs(y)),b=std::min(std::abs(x),std::abs(y));
    const auto aa=[&](float d){return sat(.5f-r*d);};
    if(!ps){
      float weight=aa(rad-.975f);
      Color rim=Lerp(edge,ink,ramp(-.75f,.91f,y));
      rim=Lerp(rim,black,aa(rad-.89f));
      rim=Lerp(rim,black,aa(.938f-rad));
      c.Blend(i,j,rim,weight);
    }
    const float d=ps?std::max(rect(b,a-.618f,.327f,.348f,.092f),.707f*(b+.15f-a))
                    :std::min(rect(x,y,.328f,.85f,.074f),rect(x,y,.85f,.328f,.074f));
    if(d>.15f)continue;
    int side=std::abs(x)>std::abs(y)?(x<0?6:2):(y<0?0:4);
    int delta=std::abs(side-dir);
    const bool lit=dir>=0 && (delta<=1||delta==7);
    Color key=Lerp(white,lit||dir<0?edge:steel,ramp(-.88f,.95f,y));
    if(dir>=0 && !lit)key=Lerp(ink,steel,.67f+.2f*sat(-y));
    const float top=aa(d+.051f);
    Color paint=Lerp(black,key,top);
    if(lit){
      float zone=ps?1.f:aa(.343f-a);
      paint=Lerp(paint,Lerp(white,orange,.20f),zone*top);
      float p=ps?.735f:.593f;
      float arrow=std::max(p-.129f-a,.77f*(b+.76f*(a-p)-.112f));
      paint=Lerp(paint,ink,aa(arrow)*top);
    }
    c.Blend(i,j,paint,aa(d));
  }
}

// A stick with a motion cue is distinct from a press. The arrow remains
// in the character's original cell, including all four diagonal directions.
void stick(Canvas &c,TextRenderer &text,Box cell,bool ps,bool right,bool press,int dir){
  const float unit=std::min(cell.W(),cell.H());
  const float xdir=dir<0?0:dx[dir],ydir=dir<0?0:dy[dir];
  const float s=unit*(dir<0?.952f:.758f),cx=(cell.x0+cell.x1)*.5f-xdir*unit*.112f,
              cy=(cell.y0+cell.y1)*.5f-ydir*unit*.112f+unit*(press?.096f:0);
  const float d=s*(press?.407f:.491f);
  Box body{cx-d,cy-d,cx+d,cy+d};
  FillRoundBox(c,body,d,black);
  float inset=d*.105f;
  Box ring=body.Inset(inset,inset,inset,inset);
  FillRoundBox(c,ring,d,[](float v){return Lerp(white,steel,ramp(0,1,v));});
  auto b=body.Inset(d*.19f,d*.139f,d*.19f,d*.235f);
  FillRoundBox(c,b,d,[](float v){return Lerp(white,edge,ramp(0,1,v));});
  const auto label=ps?(right?(press?"R3":"R"):(press?"L3":"L")):(right?"RS":"LS");
  DrawText(c,text,b,label,int(d*(ps&&!press?1.94f:1.98f)));
  if(press){
    FillArrow(c,cx,cell.y0+.144f*unit,.262f*unit,2,black);
    FillArrow(c,cx,cell.y0+.132f*unit,.152f*unit,2,white);
  }
  if(dir>=0){
    // Position in the whole cell so a diagonal cannot escape it.
    const float x=(cell.x0+cell.x1)*.5f+xdir*unit*.343f,
                y=(cell.y0+cell.y1)*.5f+ydir*unit*.343f;
    for(int j=int(cell.y0);j<int(std::ceil(cell.y1));++j)for(int i=int(cell.x0);i<int(std::ceil(cell.x1));++i){
      float u=(i+.5f-x)/unit,v=(j+.5f-y)/unit;
      float a=u*xdir+v*ydir,b=std::abs(u*ydir-v*xdir);
      float dist=std::max(-.094f-a,.707f*(b+a-.145f));
      c.Blend(i,j,black,sat(.5f-unit*dist));
      c.Blend(i,j,white,sat(.5f-unit*(dist+.031f)));
    }
  }
}

void button(Canvas &c,TextRenderer &text,Box cell,bool ps,int button){
  if(button<4) face(c,cell,ps,button);
  else if(button<8) shoulder(c,text,cell,ps,button);
  else if(button<10)system(c,cell,ps,button==9);
  else if(button<12)stick(c,text,cell,ps,button==11,true,-1);
  else direction(c,cell,ps,2*(button-12));
}

} // namespace ww_buttons
