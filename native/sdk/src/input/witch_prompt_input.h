#pragma once
// Local UI only. Never modify a packet, an ordinal or the game's dead zones.
// Observations come from InputSystem while it owns its device lock. Rendering
// only needs the result, independently for each assigned local user.
#include <algorithm>
#include <array>
#include <atomic>
#include <cstdint>
#include <cstdlib>
#include <vector>

namespace rex::input::prompts {
constexpr unsigned Xbox=2, PlayStation=3;
struct Activity {
  uint16_t buttons{};
  int trigger[2]{},axis[4]{};
  // A held button, an axis returning to neutral, and noisy centred sticks
  // should not take the prompts back after a real keyboard or mouse event.
  static bool motion(int v,int &last,int enter,int exit,int delta){
    if(std::abs(v)<=exit){last=0;return false;}
    if(std::abs(v)<enter)return false;
    if(last && std::abs(last-v)<delta)return false;
    bool push=!last || (last<0)!=(v<0) || std::abs(v)>std::abs(last);
    last=v;
    return push;
  }
  template<class Pad> bool changed(const Pad& p){
    const auto now=uint16_t(p.buttons);
    bool pressed=(now & ~buttons)!=0;
    buttons=now;
    pressed|=motion(int(p.left_trigger),trigger[0],32,20,14);
    pressed|=motion(int(p.right_trigger),trigger[1],32,20,14);
    const int v[]={int16_t(p.thumb_lx),int16_t(p.thumb_ly),int16_t(p.thumb_rx),int16_t(p.thumb_ry)};
    for(int i=0;i<4;i++)pressed|=motion(v[i],axis[i],9000,6400,3000);
    return pressed;
  }
};
struct Assigned {
  uint64_t id;
  unsigned user,type;
  Activity state{};
};
struct Selector {
  std::array<std::atomic<unsigned>,4> family{};
  std::array<uint64_t,4> active{};
  // The shared F1 panel follows the last physical pad, even when it is
  // assigned to player two. A shortcut must be held on ONE device.
  static constexpr uint16_t menu_buttons=0x0310; // LB, RB and Start
  std::atomic<unsigned> last_menu_pad{}, menu_held{};
  void refresh_menu(){
    unsigned held=0;
    for(const auto& d:devices)if(d.user<4 && (d.state.buttons&menu_buttons)==menu_buttons)
       held|=1u<<d.user;
    menu_held.store(held,std::memory_order_release);
  }
  unsigned menu()const{
    const unsigned last=last_menu_pad.load(std::memory_order_acquire);
    if(last)return last;
    for(unsigned u=0;u<family.size();u++)if(auto f=get(u))return f;
    return 0;
  }
  bool chord(unsigned user)const{
    auto held=menu_held.load(std::memory_order_acquire);
    return user<4?(held&(1u<<user))!=0:user==4&&held!=0;
  }
  std::vector<Assigned> devices;
  unsigned get(unsigned user)const {
    return user<family.size()?family[user].load(std::memory_order_acquire):0;
  }
  // Returns an input change for the legacy player-one indicator. If another
  // pad still belongs to that player, retain the last keyboard/pad choice.
  unsigned assign(std::vector<Assigned> found){
    for(auto &d:found){
      auto it=std::find_if(devices.begin(),devices.end(),[&](const auto& old){
          return old.id==d.id && old.user==d.user;});
      if(it!=devices.end())d.state=it->state;
    }
    const bool hadPad=active[0]!=0;
    for(unsigned u=0;u<family.size();u++){
      const Assigned *pick=nullptr;
      for(const auto &d:found)if(d.user==u){
        if(!pick)pick=&d;
        if(d.id==active[u]){pick=&d;break;}
      }
      active[u]=pick?pick->id:0;
      family[u].store(pick?pick->type:0,std::memory_order_release);
    }
    devices=std::move(found);
    if(std::none_of(devices.begin(),devices.end(),[&](const auto &d){
        return d.type==last_menu_pad.load(std::memory_order_relaxed);}))
       last_menu_pad.store(0,std::memory_order_release);
    refresh_menu();
    return hadPad==bool(active[0])?0:(active[0]?2:1);
  }
  template<class Pad> bool observe(uint64_t id,const Pad &p){
    for(auto &d:devices){
      if(d.id!=id || d.user>=family.size())continue;
      auto before=d.state.buttons;
      bool changed=d.state.changed(p);
      if((before^d.state.buttons)&menu_buttons)refresh_menu();
      if(!changed)return false;
      last_menu_pad.store(d.type,std::memory_order_release);
      active[d.user]=d.id;
      family[d.user].store(d.type,std::memory_order_release);
      return d.user==0;
    }
    return false;
  }
};
}  // namespace rex::input::prompts
