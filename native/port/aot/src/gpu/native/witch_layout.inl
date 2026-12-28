// UI text in this version of UE3 is submitted in many partial batches (even
// the two Russian letters of one word may use different font pages). Match
// stable runs from the preceding frame and scale the whole line or wrapped
// paragraph, including icons. Never edit guest memory, hit rects or scene FOV.
struct WitchLine {
  float l,t,r,b,w,h;
  int family=0;
  bool key=false, caption=false;
  // A large tutorial plate can have just text, or inline controls. The
  // separate subtitles at the bottom, small labels and split-screen views
  // are not part of this block. Only match the stock logical canvas.
  bool wideTutorial() const {
    return w==1280 && h==720 && caption && t>405 && b<680 && l>=110 &&
           r-l>600 && (key || (t<560 && b-t>=44));
  }
  bool same(const WitchLine &a) const {
    return w==a.w && h==a.h && family==a.family;
  }
  bool contains(const WitchLine &a) const {
    return same(a) && l<=a.l+.5f && t<=a.t+.5f && r>=a.r-.5f && b>=a.b-.5f;
  }
  // While the activation prompt settles it can be batched together
  // with the word under the A button for a couple of frames. This
  // separate control must never become part of the tutorial paragraph.
  bool hasActionBelow(const WitchLine &a) const {
    return wideTutorial() && !key && a.caption && !a.key && a.b>=600 &&
           a.b>b+24 && a.t>b-25 && a.r-a.l<260 && a.l>l && a.r<r;
  }
  bool joins(const WitchLine &a) const {
    if(!same(a)) return false;
    if(hasActionBelow(a) || a.hasActionBelow(*this))return false;
    float dx=std::max(l,a.l)-std::min(r,a.r);
    float dy=std::max(t,a.t)-std::min(b,a.b);
    // Horizontal runs of glyphs, inline key caps and vertically wrapped text.
    if(dy < -0.46f*std::min(b-t,a.b-a.t) && dx <= (key||a.key?20.0f:11.0f))return true;
    return dy<=3.0f && dx<=-3.0f && w>=1200 && family!=2 && family!=3;
  }
  void expand(const WitchLine &a) {
    l=std::min(l,a.l);r=std::max(r,a.r);t=std::min(t,a.t);b=std::max(b,a.b);
    key=key||a.key;caption=caption||a.caption;
  }
};
struct WitchLines {
  uint64_t frame=~uint64_t(0);
  std::vector<WitchLine> current,last;
  float requested=1;
  void prepare() {
    if(frame==g.frame_number)return;
    last.clear();
    if(frame+1==g.frame_number)last.swap(current);
    current.clear();
    frame=g.frame_number;
    const int size=REXCVAR_GET(ww_ui_size);
    const unsigned render_h=180u*g.scale4;
    unsigned output_h=std::min(g.swapchain_height,g.swapchain_width*9/16);
    unsigned height=output_h?std::min(render_h,output_h):render_h;
    // Maintain the 720-line virtual canvas. Allow small glyphs slightly more
    // of the frame where a stem would otherwise be just one physical pixel.
    requested=size>0 ? std::clamp(size,90,130)*.01f
                     : (height<=720?1.20f:height<=900?1.16f:height<=1080?1.12f:
                        height<=1440?1.09f:height<=1800?1.07f:1.06f);
  }
  void remember(WitchLine item) {
    if(current.size()>=256)return;
    for(size_t i=0;i<current.size();){
      if(!current[i].joins(item)){++i;continue;}
      item.expand(current[i]);
      current[i]=current.back();
      current.pop_back();
      i=0;
    }
    current.push_back(item);
  }
  // Give adjacent labels half the free space each. Leave the outside margins,
  // the dialog's keys, and the original frame for split-screen intact.
  float fit(const WitchLine &line,float &x,float &y) const {
    float z=requested;
    const auto &a=line;
    const float width=a.r-a.l,height=a.b-a.t;
    x=(a.l+a.r)*.5f;y=(a.t+a.b)*.5f;
    if(a.family==1 || a.family==2) {
      // Text on the Shell's oblique slabs. Keep the centre of each clickable
      // row and its projected rotation. Long options have little free space.
      z=std::min(z,width>310?1.045f:width>220?1.085f:1.115f);
      if(a.w==600)x=a.l+std::min(width*.5f,76.0f);
    }else if(a.family==3) {
      z=std::min(z,1.055f);
    }else if(a.family==4) {
      z=std::min(z,1.06f);
    }else{
      if(a.key && x>.6f*a.w)x=a.r;
      if(a.key && x<.4f*a.w)x=a.l;
      if(width>a.w*.66f)z=std::min(z,1.095f);
      if(height>45 && !a.caption)z=std::min(z,1.18f);
      if(a.t>470 && !a.key && x>a.w*.3f && x<a.w*.7f) y=a.b;
    }
    // Even at the largest requested size the tutorial has to fit to the
    // left of the command wheel. Never force it below its original size.
    if(a.wideTutorial())z=std::min(z,std::max(1.0f,(1005.0f-82.0f)/width));
    auto bound=[&](float margin,float extent) {
      if(extent>.01f)z=std::min(z,1.0f+std::max(0.0f,margin)/extent);
    };
    bound(a.l-4,x-a.l);bound(a.w-4-a.r,a.r-x);
    bound(a.t-3,y-a.t);bound(a.h-3-a.b,a.b-y);
    for(const auto &q:last) {
      if(q.w!=a.w || q.h!=a.h || &q==&line)continue;
      if(a.t<q.b && a.b>q.t) {
        if(a.r<=q.l)bound((q.l-a.r-1)*.49f,a.r-x);
        if(q.r<=a.l)bound((a.l-q.r-1)*.49f,x-a.l);
      }
      if(a.l<q.r && a.r>q.l) {
        if(a.b<=q.t)bound((q.t-a.b-1)*.49f,a.b-y);
        if(q.b<=a.t)bound((a.t-q.b-1)*.49f,y-a.t);
      }
    }
    return z;
  }
};

// Placed inside renderer.cpp; submitted text always keeps the game's original
// metrics and inputs. Only the host's draw constants may change.
void WitchLayout(const RegisterFile &r, const DrawPacket &d, const CompiledShader *vs,
                 const Viewport &vp, const TextureTable &table, uint32_t scale4, XeSystemConstants &sys)
{
  static WitchLines lines;
  lines.prepare();
  if (ao2::prompts::SplitActive())return;
  const bool panel=table.ww_plate && table.ww_page<0 && !table.ww_button;
  const char *face = panel ? "PromptPanel" : table.ww_button ? "Key" : ao2::cyrillic::PageFace(table.ww_page);
  // A tutorial near the command wheel may need horizontal clearance even
  // at 100%. Keep the original cheap exit for other menu faces.
  if (!g_trace && std::abs(lines.requested-1.0f)<.001f && !panel && !table.ww_button &&
      std::strcmp(face,"hud_action_font_z"))return;
  auto key = vs->shader->ucode_data_hash();
  Trace("    ww_face %s %016llX %ux%u %u\n", face, (unsigned long long)key,
        unsigned(vp.viewport.Width), unsigned(vp.viewport.Height), scale4);
  if (key!=0x143FB6EAC04EA4C6ULL)return;
  if (!d.index_count || d.index_count > 8192) return;
  const auto &bindings = vs->shader->vertex_bindings();
  if (bindings.empty() || bindings[0].attributes.empty()) return;
  auto &bind = bindings[0];
  const auto *pos = &bind.attributes[0].fetch_instr.attributes;
  for (const auto &a : bind.attributes)
    if (a.fetch_instr.attributes.offset < pos->offset) pos=&a.fetch_instr.attributes;
  if (pos->offset || (pos->data_format != xenos::VertexFormat::k_32_32_32_32_FLOAT &&
                      pos->data_format != xenos::VertexFormat::k_32_32_32_FLOAT &&
                      pos->data_format != xenos::VertexFormat::k_32_32_FLOAT)) return;
  xenos::xe_gpu_vertex_fetch_t f;
  std::memcpy(&f,&r.v[0x4800+bind.fetch_constant*2],sizeof(f));
  uint32_t first=r.v[XE_GPU_REG_VGT_INDX_OFFSET];
  uint32_t base=(f.address<<2)&0x1FFFFFFF;
  uint32_t stride=bind.stride_words*4;
  if (stride<8 || stride>128 || first>1048576) return;
  static thread_local std::vector<uint32_t> list;
  if (d.indexed) {
    uint32_t n=d.index_count*(d.index_format==xenos::IndexFormat::kInt32?4u:2u);
    if ((d.index_base & 0x1FFFFFFF)!=d.index_base || !IsGuestPhysicalReadable(d.index_base,n))return;
    bool rect=false;
    BuildIndices(d,list,rect);
    if(list.empty() || rect)return;
  }
  float l=8192,t=8192,h=-8192,b=-8192;
  for(uint32_t i=0;i<(d.indexed?uint32_t(list.size()):d.index_count);++i){
    const auto index=d.indexed?list[i]:i;
    if(index>1048576)return;
    const auto offset=(first+index)*stride;
    if(offset+8>f.size*4 || base+offset+8>0x20000000u || !IsGuestPhysicalReadable(base+offset,8))return;
    uint32_t v[2];
    std::memcpy(v,Mem()->TranslatePhysical(base+offset),8);
    float x=std::bit_cast<float>(SwapEndian(v[0],f.endian));
    float y=std::bit_cast<float>(SwapEndian(v[1],f.endian));
    if(!(std::abs(x)<8192.0f && std::abs(y)<8192.0f))return;
    l=std::min(l,x);h=std::max(h,x);t=std::min(t,y);b=std::max(b,y);
  }
  Trace("    ww_box %s %.1f %.1f %.1f %.1f stride=%u index=%u sc=%d,%d,%d,%d\n",
         face,l,t,h,b,stride,unsigned(d.indexed),vp.scissor.left,vp.scissor.top,vp.scissor.right,vp.scissor.bottom);
  const float vw=vp.viewport.Width,vh=vp.viewport.Height;
  if (!((vw==600 && vh==400) || (vw==1280 && vh==720)) ||
      vp.viewport.TopLeftX!=0 || vp.viewport.TopLeftY!=0 || l<0 || h>vw || t<0 || b>vh ||
      h<=l || b<=t || b-t>150 || vp.scissor.left || vp.scissor.top ||
      vp.scissor.right<vw || vp.scissor.bottom<vh) return;
  const uint32_t cb=0x4000+std::min(r.v[XE_GPU_REG_SQ_VS_CONST]&0x1FFu,252u)*4;
  auto c=[&](unsigned row,unsigned k){return std::bit_cast<float>(r.v[cb+row*4+k]);};
  // This specific SimpleElement shader carries the canvas matrix in c5..c8.
  // Leave perspective meshes and custom canvas effects alone.
  if(std::abs(c(5,3))>1.e-5f || std::abs(c(6,3))>1.e-5f ||
     !(c(8,3)>.001f) || !std::isfinite(c(8,3)))return;
  int family=0;
  if(vw==600)family=1;
  else if(std::abs(c(5,1))>.00001f || std::abs(c(6,0))>.00001f)family=2;
  else if(!std::strcmp(face,"mp_small"))family=3;
  else if(t<100 && l>400 && h<880)family=4; // aggro labels on a fixed gauge
  WitchLine item{l,t,h,b,vw,vh,family,table.ww_button,!std::strcmp(face,"hud_action_font_z")};
  if (!panel) lines.remember(item);
  for(const auto &q:lines.last) {
    if (panel) {
      // The tutorial's translucent 16x16 tile is submitted just before the
      // letters. A match needs four edges and the known caption face, so
      // generic page backgrounds or fading full-screen quads never move.
      if(!q.caption || !q.same(item) || (!q.key && !q.wideTutorial()) || std::abs(l+4-q.l)>2 ||
         std::abs(h-4-q.r)>2 || std::abs(t+3-q.t)>3 || std::abs(b-q.b)>8)continue;
    } else if(!q.contains(item))continue;
    float x,y;
    float k=lines.fit(q,x,y);
    // Keep text for inline key prompts and the icons on the same transform,
    // without magnifying one- or two-frame animation intermediates.
    float px=(x*c(5,0)+y*c(6,0)+c(8,0))/c(8,3);
    float py=(x*c(5,1)+y*c(6,1)+c(8,1))/c(8,3);
    if(!(std::abs(px)<=1.05f && std::abs(py)<=1.05f))return;
    if(std::abs(k-1.0f)>.001f) {
      sys.ndc_offset[0]+=(1.0f-k)*px*sys.ndc_scale[0];
      sys.ndc_offset[1]+=(1.0f-k)*py*sys.ndc_scale[1];
      sys.ndc_scale[0]*=k;
      sys.ndc_scale[1]*=k;
    }
    // The full-size command wheel starts just beyond logical x=1020. Align
    // a wide tutorial as one block, including its keys and translucent plate.
    // The original type size and the central aim remain unchanged.
    if(q.wideTutorial()) {
      const float right=x+(q.r-x)*k, left=x+(q.l-x)*k;
      const float dx=std::max(std::min(0.0f,1005.0f-right),std::min(0.0f,82.0f-left));
      sys.ndc_offset[0]+=dx*(2.0f/vw)*sys.ndc_scale[0]/k;
    }
    Trace("    ww_size %s %.4f %.4f at %.1f %.1f block %.1f %.1f %.1f %.1f logical %.2f %.2f %.2f %.2f area %.0f %.0f\n",
       face,lines.requested,k,x,y,q.l,q.t,q.r,q.b,x+(q.l-x)*k,y+(q.t-y)*k,x+(q.r-x)*k,y+(q.b-y)*k,vw,vh);
    return;
  }
}
