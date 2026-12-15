/* Compile with gcc -O2 -ffunction-sections -fdata-sections -Iruntime
   tests/test_scene_resolution.c -Wl,--gc-sections -o test_scene_resolution. */
#include <assert.h>
#include "orbitals_settings.c"

u8* g_mem;
int g_frames;
const SwrModule* g_mod;
GuestFn* g_disp;
u64 g_code_lo,g_code_hi;
int g_opt_docked,g_opt_display_w,g_opt_display_h,g_display_w,g_display_h;
static unsigned changes;

int guest_span_readable(u64 a,u64 len,u64 align){ return guest_span_writable(a,len,align); }
int code_dynamic_call(u64 pc){ (void)pc; return 0; }
void orbitals_input_install(const SwrModInfo* mod){ (void)mod; }
#ifdef _WIN32
/* MinGW retains references from other entry points in orbitals_settings.c. */
GuestFn swr_interp_entry;
void svc_display_changed(void){}
uint64_t nxrt_nvn_presents(void){ return 0; }
u64 hle_symbol(const char* name){ (void)name; return 0; }
void backend_game_settings_show(void){}
#endif

int guest_span_writable(u64 a,u64 len,u64 align){
  return a>=8 && a<=64 && len<=64-a && a%align==0;
}

void logf_(int level,const char* fmt,...){
  (void)level;
  (void)fmt;
  changes++;
}

static void set_percent(u64 address,float value){ memcpy(GP(address),&value,sizeof value); }
static float percent(u64 address){ float value; memcpy(&value,GP(address),sizeof value); return value; }
static void point_to(u64 value){ memcpy(GP(scene_slot),&value,sizeof value); }

int main(void){
  _Alignas(8) u8 guest[64]={0};
  g_mem=guest;
  const u32 load[]={0xf00375c8,0xf9452908,0xbd400100};
  memcpy(GP(32),load,sizeof load);
  OrbitalsSceneLayout layout=scene_layouts[1];
  layout.load=32;
  layout.slot=8;
  SwrModInfo mod={0};
  mod.text_off=32;
  mod.text_size=12;
  mod.size=sizeof guest;
  assert(orbitals_scene_slot(&mod,&layout)==8);
  mod.text_size=8;
  assert(orbitals_scene_slot(&mod,&layout)==0);
  mod.text_size=12;
  layout.ldr=scene_layouts[0].ldr;
  assert(orbitals_scene_slot(&mod,&layout)==0);
  scene_slot=8;
  point_to(16);
  set_percent(16,89.0f);
  orbitals_scene_request(540);
  orbitals_scene_poll();
  assert(percent(16)==89.0f && changes==0);
  g_frames=1;
  orbitals_scene_poll();
  assert(percent(16)==50.0f && changes==1);
  orbitals_scene_poll();
  assert(changes==1);

  point_to(0);
  orbitals_scene_poll();
  assert(changes==1);
  set_percent(24,91.0f);
  point_to(24);
  orbitals_scene_poll();
  assert(percent(24)==50.0f && changes==2);
  orbitals_scene_request(0);
  orbitals_scene_poll();
  assert(percent(24)==91.0f && changes==3);

  set_percent(32,92.0f);
  point_to(32);
  orbitals_scene_poll();
  assert(percent(32)==92.0f && changes==3);
  set_percent(32,87.0f);
  orbitals_scene_request(900);
  orbitals_scene_poll();
  assert(percent(32)>83.3f && percent(32)<83.4f);
  orbitals_scene_request(0);
  orbitals_scene_poll();
  assert(percent(32)==87.0f && changes==5);
  puts("Live 3D scaling follows the viewport variable and restores its own default");
  return 0;
}
