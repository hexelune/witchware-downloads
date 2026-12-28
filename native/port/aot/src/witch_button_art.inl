// Loaded from the player's first EU disc at game startup. The launcher
// contains coordinates, checksums and optional vector drawing functions.
// The PS3 and Xbox 360 font pages have identical character cells on that disc.
struct WWControlSource {
  uint32_t offset,stored,bytes,side;
  bool bc1;
  uint64_t hash;
};
constexpr WWControlSource kWWControlArt[]={
  {972284,32051,65536,256,false,0x10fa680c36ed3518ULL}, // Texture2D_0
  {1214928,34524,65536,256,false,0x6423cae6484b0d52ULL}, // Texture2D_2
  {3308214,2767,16384,128,false,0x0ec9684c22517c90ULL}, // button_ps3_x
  {3298874,2696,16384,128,false,0xb7e86d491a90ce54ULL}, // button_ps3_circle
  {3301977,2706,16384,128,false,0x348d3288c1a1a429ULL}, // button_ps3_square
  {3305092,2720,16384,128,false,0x3ef4b72aecbedddfULL}, // button_ps3_triangle
  {1821670,4363,8192,128,true,0x3a436ba1fcdec663ULL}, // minigame_button_ps3_x_top
  {1807924,4129,8192,128,true,0xf2d7ade739d02a68ULL}, // minigame_button_ps3_c_top
  {1812470,4197,8192,128,true,0x7ebb62839bfc4184ULL}, // minigame_button_ps3_s_top
  {1817084,4169,8192,128,true,0xb94ce222c704936fULL}, // minigame_button_ps3_t_top
  {2773629,2589,16384,64,false,0x92834df8ffe270e0ULL}, // mp_button_ps3_x_small
  {2764291,2598,16384,64,false,0xc07f507b77ca3a4fULL}, // mp_button_ps3_circle_small
  {2767302,3018,16384,64,false,0xa19f7544ad81eb23ULL}, // mp_button_ps3_square_small
  {2770735,2486,16384,64,false,0xf8fe628a5a0d3a66ULL}, // mp_button_ps3_triangle_small
  {1201523,556,8192,32,true,0xf28df46f8dac3f9bULL}, // coop_call_ps3
  {1202484,563,8192,32,true,0x4830a601b4b73c97ULL}, // coop_call_x_ps3
  {1133383,1875,8192,64,true,0x4a2029c130149a73ULL}, // coop_call_icon_backtoback_btn_ps
};
struct WWRect {int x,y,w,h;};
struct WWControlBank {
  std::array<std::vector<uint8_t>,std::size(kWWControlArt)> image;
  std::array<WWRect,128> cells{};
  std::array<std::vector<uint8_t>,2> mapped;
  std::array<int,16> binding{};
  bool ready=false;
};
WWControlBank g_art;

std::vector<uint8_t> WWBytes(const std::vector<float>& src){
  std::vector<uint8_t> result(src.size());
  for(size_t i=0;i<result.size();++i)
    result[i]=uint8_t(std::clamp(src[i],0.0f,1.0f)*255.f+.5f);
  return result;
}

// Keep the aspect of a different-sized button, including a wide shoulder
// bound to a round face button. Do not mix in the neighbouring character.
void WWCopyCell(const std::vector<uint8_t> &src,int pitch,WWRect from,
                std::vector<uint8_t> &dest,int side,WWRect to) {
  if(src.empty() || !from.w || !from.h || !to.w || !to.h)return;
  float factor=std::min(float(to.w)/from.w,float(to.h)/from.h);
  int width=std::max(1,int(std::lround(from.w*factor)));
  int height=std::max(1,int(std::lround(from.h*factor)));
  int left=to.x+(to.w-width)/2,top=to.y+(to.h-height)/2;
  for(int j=0;j<to.h;j++)
    std::memset(dest.data()+size_t((to.y+j)*side+to.x)*4,0,size_t(to.w)*4);
  for(int y=0;y<height;y++)for(int x=0;x<width;x++){
    auto out=dest.data()+size_t((top+y)*side+left+x)*4;
    if(width==from.w && height==from.h){
      std::memcpy(out,src.data()+size_t((from.y+y)*pitch+from.x+x)*4,4);
      continue;
    }
    const float sx=std::clamp((x+.5f)*from.w/width-.5f,0.f,float(from.w-1));
    const float sy=std::clamp((y+.5f)*from.h/height-.5f,0.f,float(from.h-1));
    int x0=int(sx),y0=int(sy);
    float v[4]={};
    for(int j=0;j<2;j++)for(int i=0;i<2;i++){
      const int xx=from.x+std::min(from.w-1,x0+i),yy=from.y+std::min(from.h-1,y0+j);
      auto px=src.data()+size_t(yy*pitch+xx)*4;
      float w=(i?sx-x0:1-(sx-x0))*(j?sy-y0:1-(sy-y0))*px[3];
      v[3]+=w;
      for(int k=0;k<3;++k)v[k]+=px[k]*w;
    }
    if(v[3]>=.5f){
      for(int k=0;k<3;++k)out[k]=uint8_t(std::clamp(v[k]/v[3],0.f,255.f)+.5f);
      out[3]=uint8_t(std::min(v[3],255.f)+.5f);
    }
  }
}

bool WWLoadControlBank(const fs::path& cooked) {
  const auto font=cooked/"00_fonts.xxx";
  const auto hud=cooked/"00_hud.xxx";
  auto &bank=g_art;
  for(size_t i=0;i<std::size(kWWControlArt);++i){
    const auto &s=kWWControlArt[i];
    std::vector<uint8_t> raw;
    if(!ao2::cyrillic::ReadButtonTile(i<2?font:hud,s.offset,s.stored,s.bytes,s.hash,raw)){
      if(i<2)return false;
      continue; // optional contextual sprite: the corresponding font cell is always available
    }
    bank.image[i]=WWBytes(DecodeDxt(raw.data(),s.bc1,s.side));
  }
  std::ifstream file(font,std::ios::binary);
  // Serialized FFontCharacter has four big-endian integers and a page number.
  std::string symbols=std::string(kLeftStick)+kRightStick+kDpad+"nprt";
  for(const auto& item:kButtons)symbols+=item.chars;
  for(auto ch:symbols){
      const auto code=uint8_t(ch);
      std::array<uint8_t,17> cell{},xbox{};
      if(!file.seekg(417388+(int(code)-65)*17) || !file.read(reinterpret_cast<char*>(cell.data()),17) ||
         !file.seekg(625284+(int(code)-65)*17) || !file.read(reinterpret_cast<char*>(xbox.data()),17) ||
         cell!=xbox || cell[16]!=0)return false;
      auto word=[&](size_t o){uint32_t v;std::memcpy(&v,cell.data()+o,4);return std::byteswap(v);};
      if(word(0)>=256 || word(4)>=256 || !word(8) || word(8)>256-word(0) ||
         word(12)!=26 || word(12)>256-word(4))return false;
      bank.cells[code]={int(word(0)),int(word(4)),int(word(8)),int(word(12))};
  }
  // Match physical labels after applying the user's padbind_* layout. Start
  // with an untouched page so swaps cannot depend on the order of the binds.
  constexpr const char *names[]={"A","B","X","Y","LT","RT","LB","RB","Back","Start",
                                 "L3","R3","Up","Right","Down","Left"};
  static_assert(std::size(kButtons)==std::size(names));
  for(int j=0;j<16;j++){
    const std::string flag="padbind_"+std::string(kButtons[j].cvar+8);
    auto src=FirstToken(flag.c_str());
    bank.binding[j]=j;
    for(int i=0;i<16;i++)if(src==names[i])bank.binding[j]=i;
  }
  for(unsigned p=0;p<2;p++){
    auto &dst=bank.mapped[p];
    const auto &src=bank.image[p];
    dst=src;
    auto remap=[&](const char* from,const char* to){
      for(size_t i=0;to[i];i++){
        const auto key=uint8_t(from[std::min(i,std::strlen(from)-1)]);
        WWCopyCell(src,256,bank.cells[key],dst,256,bank.cells[uint8_t(to[i])]);
      }
    };
    for(int j=0;j<16;j++)if(j!=bank.binding[j])
      remap(kButtons[bank.binding[j]].chars,kButtons[j].chars);
    if(FirstToken("padbind_left_stick")=="RS")remap(kRightStick,kLeftStick);
    if(FirstToken("padbind_right_stick")=="LS")remap(kLeftStick,kRightStick);
  }
  return true;
}

// Every destination is taken from the verified EU font. Leave icons such as
// mail, speech and the spinner on the same page entirely outside our draw list.
void WWRedrawPage(unsigned family,std::vector<uint8_t>& out,uint32_t& size,bool prepare=false){
  const bool ps=family==3;
  const unsigned p=ps?0:1;
  const int scale=WWScale();
  size=256*scale;
  static std::mutex guard;
  static std::array<std::vector<uint8_t>,2> cache;
  std::lock_guard<std::mutex> lock(guard);
  std::vector<uint8_t> initial;
  auto &ready=prepare?initial:cache[p];
  if(ready.size()!=size_t(size)*size*4){
    Canvas canvas(size);
    TextRenderer text;
    const auto &raw=g_art.mapped[p];
    std::vector<float> page(raw.size());
    std::transform(raw.begin(),raw.end(),page.begin(),[](uint8_t v){return v/255.f;});
    for(auto cell:g_art.cells)if(cell.w>0)
      for(int y=cell.y;y<cell.y+cell.h;y++)
        std::fill_n(page.data()+(y*256+cell.x)*4,4*cell.w,0.f);
    Upscale(page,canvas,scale);
    auto box=[&](char ch){
      const WWRect b=g_art.cells[uint8_t(ch)];
      // Vertical registration: the EU face buttons sit above the baseline.
      return Box{(b.x+.25f)*scale,(b.y+.10f)*scale,(b.x+b.w-.25f)*scale,(b.y+b.h-2.1f)*scale};
    };
    for(int j=0;j<16;++j)
      for(const char *ch=kButtons[j].chars;*ch;++ch)
        ww_buttons::button(canvas,text,box(*ch),ps,g_art.binding[j]);
    for(int s=0;s<2;s++){
      auto chars=s?kRightStick:kLeftStick;
      const bool right=s?FirstToken("padbind_right_stick")!="LS":FirstToken("padbind_left_stick")=="RS";
      for(int i=0;chars[i];++i)
        ww_buttons::stick(canvas,text,box(chars[i]),ps,right,false,i-2);
    }
    ww_buttons::direction(canvas,box(*kDpad),ps,-1);
    for(int d=1;d<8;d+=2)ww_buttons::direction(canvas,box(char('m'+d)),ps,d);
    ready=WWBytes(canvas.px);
    if(REXCVAR_GET(ao2_keyboard_prompts_dump))
      WriteDump(ps?"page_redrawn_ps":"page_redrawn_xbox",canvas.px.data(),size,size);
  }
  if(prepare)out=std::move(initial);
  else out=ready;
}

bool WWPadPage(unsigned family,const uint8_t* guest,std::vector<uint8_t>& out,uint32_t& size){
  if(g_art.ready && g_redrawn.load(std::memory_order_acquire)){
    WWRedrawPage(family,out,size);
    return true;
  }
  size=256;
  if(g_art.ready)out=g_art.mapped[family==3?0:1];
  else out=WWBytes(DecodeOriginalPage(guest));
  return true;
}

bool WWPadButton(unsigned family,int index,const uint8_t* guest,
                 std::vector<uint8_t>& out,uint32_t &width,uint32_t &height) {
  const auto &t=kButtonTextures[index];
  const int logical=t.button;
  const int button=g_art.ready?g_art.binding[logical]:logical;
  if(g_art.ready && g_redrawn.load(std::memory_order_acquire)){
    // Standalone prompts in the HUD, weapon shop and menus. The reload
    // rectangle in kButtonTextures is deliberately smaller for keyboard text.
    const int scale=std::max(4,int(256/t.size));
    width=height=t.size*scale;
    Canvas canvas(width);
    TextRenderer text;
    const float cx=(t.x0+t.x1)*.5f*scale,cy=(t.y0+t.y1)*.5f*scale;
    const float extent=(index==1?.75f:.50f)*scale;
    const float halfw=(t.x1-t.x0)*extent,halfh=(t.y1-t.y0)*extent;
    ww_buttons::button(canvas,text,Box{cx-halfw,cy-halfh,cx+halfw,cy+halfh},family==3,button);
    out=WWBytes(canvas.px);
    return true;
  }
  width=height=t.size;
  if(!g_art.ready || (family==2 && logical==button)){
    if(!guest)return false;
    out=WWBytes(DecodeDxt(guest,t.format==kDxt1,int(t.size)));
    return true;
  }
  const int n=int(t.size);
  int exact=-1;
  // Match the style and the physical action. The square-with-a-shaking-
  // controller diagram is for Sixaxis, not this game's reload button.
  if(family==3 && button<4){
    if(index<=1)exact=2+button;
    else if(index==2 && (button==1 || button==0))exact=button==1?14:15;
    else if(index==3 && button==0)exact=16;
    else if(index>=4 && index<=7)exact=6+button;
    else if(index>=8 && index<=11)exact=10+button;
  }
  if(exact>=0 && kWWControlArt[exact].side==t.size && !g_art.image[exact].empty()){
    out=g_art.image[exact];
    return true;
  }
  // The shop uses Xbox-specific textures on this disc. Get each physical
  // symbol from the corresponding original page instead of inventing one.
  out.assign(size_t(n)*n*4,0);
  WWRect dst{t.x0,t.y0,t.x1-t.x0,t.y1-t.y0};
  if(family==3 && button<4 && !g_art.image[10+button].empty()){
    // Include the complete original fringe, even its very faint shadow.
    WWCopyCell(g_art.image[10+button],64,{0,0,64,64},out,n,{0,0,n,n});
  } else {
    auto cell=g_art.cells[uint8_t(kButtons[button].chars[0])];
    WWCopyCell(g_art.image[family==3?0:1],256,cell,out,n,dst);
  }
  return true;
}
