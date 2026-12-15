/* Win32 gamepads. SDL handles HID and XInput as one inventory. XInput alone
   remains available on installations without the optional SDL3 DLL. */
#include "gamepad_win32.h"
#include <windows.h>
#include <xinput.h>
#include <stdbool.h>
#include <math.h>
#include <stdlib.h>

typedef struct SDL_Gamepad SDL_Gamepad;
static struct {
  bool (*Init)(u32);
  u32* (*GetGamepads)(int*);
  u32* (*GetJoysticks)(int*);
  bool (*IsGamepad)(u32);
  const char* (*GetJoystickNameForID)(u32);
  u16 (*GetJoystickVendorForID)(u32);
  u16 (*GetJoystickProductForID)(u32);
  SDL_Gamepad* (*OpenGamepad)(u32);
  void (*CloseGamepad)(SDL_Gamepad*);
  bool (*GamepadConnected)(SDL_Gamepad*);
  bool (*GetGamepadButton)(SDL_Gamepad*,int);
  i16 (*GetGamepadAxis)(SDL_Gamepad*,int);
  bool (*RumbleGamepad)(SDL_Gamepad*,u16,u16,u32);
  void (*SetJoystickEventsEnabled)(bool);
  void (*SetGamepadEventsEnabled)(bool);
  void (*UpdateGamepads)(void);
  void (*free)(void*);
  /* Optional SDL3 device metadata for prompts, never used to remap input. */
  int (*GetRealGamepadTypeForID)(u32);
  int (*GetGamepadType)(SDL_Gamepad*);
  int (*GetGamepadButtonLabel)(SDL_Gamepad*,int);
  /* optional (motion): */
  bool (*GamepadHasSensor)(SDL_Gamepad*,int);
  bool (*SetGamepadSensorEnabled)(SDL_Gamepad*,int,bool);
  bool (*GetGamepadSensorData)(SDL_Gamepad*,int,float*,int);
  void (*SetEventEnabled)(u32,bool);
  int (*PeepEvents)(void*,int,int,u32,u32);
} sdl;
/* SDL3 constants: SDL_SENSOR_ACCEL / GYRO, SDL_EVENT_GAMEPAD_SENSOR_UPDATE, SDL_GETEVENT */
enum { SDL_ACCEL=1, SDL_GYRO=2, SDL_EV_SENSOR=0x659, SDL_GET=2 };
/* SDL_GamepadSensorEvent inside the 128 byte SDL_Event */
typedef struct { u32 type, reserved; u64 timestamp; u32 which; i32 sensor; float data[3]; u32 pad_; u64 sensor_timestamp; u8 rest[128-48]; } SdlSensorEvent;
static int motion_on, motion_events;
enum { MOTION_RING=256 };
static struct { PadMotion s[MOTION_RING]; int head, n; float accel[3]; int sensors, events; u64 last_event_ns; } motion[WIN_GAMEPAD_SLOTS];
static bool sdl_active;
static struct { u32 id; SDL_Gamepad* handle; } sdl_slots[WIN_GAMEPAD_SLOTS];
/* #34: a 2.4 GHz receiver, a virtual pad (Steam Input, DS4Windows) or a dead interface can be listed before the real
   gamepad and take player 1 while sending nothing. The other listed gamepads stay open here, and the first one that
   is used takes the slot of a device that has never sent any input. */
enum { SDL_SPARES=8 };
static struct { u32 id; SDL_Gamepad* handle; } sdl_spare[SDL_SPARES];
static int slot_used[WIN_GAMEPAD_SLOTS];
static ULONGLONG slot_since[WIN_GAMEPAD_SLOTS];   /* when the slot got its device */
/* A device that has sent nothing for 30 s since it got its slot gives the slot to a controller that is used, once a session.
   A receiver's empty interface never sends anything; two real players have both pressed something by then, so a second
   player who presses first does not take player 1 (5 s did). An empty slot is still taken at once */
enum { SLOT_SILENT_MS=30000 };
static int slot_taken_over;
static int slot_silent(int i, ULONGLONG now){ return !slot_used[i] && !slot_taken_over && now-slot_since[i]>=SLOT_SILENT_MS; }
static ULONGLONG next_scan;
static DWORD (WINAPI *xinput_get)(DWORD, XINPUT_STATE*);
static DWORD (WINAPI *xinput_set)(DWORD, XINPUT_VIBRATION*);
static u32 xinput_slots[WIN_GAMEPAD_SLOTS];

static bool load_sdl(void){
  HMODULE lib=LoadLibraryExW(L"SDL3.dll",NULL,LOAD_LIBRARY_SEARCH_APPLICATION_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
  if(!lib) return false;
#define SDL_BIND(name) do { \
    sdl.name=(__typeof__(sdl.name))GetProcAddress(lib,"SDL_" #name); \
    if(!sdl.name){ FreeLibrary(lib); return false; } \
  } while(0)
  SDL_BIND(Init);
  SDL_BIND(GetGamepads);
  SDL_BIND(GetJoysticks);
  SDL_BIND(IsGamepad);
  SDL_BIND(GetJoystickNameForID);
  SDL_BIND(GetJoystickVendorForID);
  SDL_BIND(GetJoystickProductForID);
  SDL_BIND(OpenGamepad);
  SDL_BIND(CloseGamepad);
  SDL_BIND(GamepadConnected);
  SDL_BIND(GetGamepadButton);
  SDL_BIND(GetGamepadAxis);
  SDL_BIND(SetJoystickEventsEnabled);
  SDL_BIND(SetGamepadEventsEnabled);
  SDL_BIND(UpdateGamepads);
  SDL_BIND(free);
#undef SDL_BIND
  sdl.RumbleGamepad=(__typeof__(sdl.RumbleGamepad))GetProcAddress(lib,"SDL_RumbleGamepad");
#define SDL_OPT(name) sdl.name=(__typeof__(sdl.name))GetProcAddress(lib,"SDL_" #name)
  SDL_OPT(GetRealGamepadTypeForID); SDL_OPT(GetGamepadType); SDL_OPT(GetGamepadButtonLabel);
  SDL_OPT(GamepadHasSensor); SDL_OPT(SetGamepadSensorEnabled); SDL_OPT(GetGamepadSensorData); SDL_OPT(SetEventEnabled); SDL_OPT(PeepEvents);
#undef SDL_OPT
  if(!sdl.Init(0x2000)){ FreeLibrary(lib); return false; } /* SDL_INIT_GAMEPAD */
  sdl.SetGamepadEventsEnabled(false);
  sdl.SetJoystickEventsEnabled(false);
  return true;
}

/* ini_load and all controller polling run on the frontend thread. */
static unsigned stick_zone[2]={10,10}, motor_percent=100, xbox_only;
static unsigned pad_setting(const char* s,unsigned limit,unsigned def){
  char* end;
  long n=strtol(s,&end,10);
  if(s==end || n<0 || n>(long)limit) return def;
  while(*end==' ' || *end=='\t') end++;
  return *end && *end!=';' && *end!='#' ? def : (unsigned)n;
}
void win_gamepads_ini(const char* key,const char* value){
  if(!strcmp(key,"pad_deadzone_left")) stick_zone[0]=pad_setting(value,30,10);
  else if(!strcmp(key,"pad_deadzone_right")) stick_zone[1]=pad_setting(value,30,10);
  else if(!strcmp(key,"pad_rumble_percent")) motor_percent=pad_setting(value,100,100);
  else if(!strcmp(key,"pad_xinput")) xbox_only=pad_setting(value,1,0);
}
int win_gamepads_rumble_enabled(void){ return motor_percent!=0; }

void win_gamepads_init(void){
  const wchar_t* libraries[]={L"xinput1_4.dll", L"xinput1_3.dll", L"xinput9_1_0.dll"};
  for(unsigned i=0;i<sizeof libraries/sizeof libraries[0] && !xinput_get;i++){
    HMODULE lib=LoadLibraryExW(libraries[i],NULL,LOAD_LIBRARY_SEARCH_SYSTEM32);
    if(lib){
      xinput_get=(__typeof__(xinput_get))GetProcAddress(lib,"XInputGetState");
      if(xinput_get) xinput_set=(__typeof__(xinput_set))GetProcAddress(lib,"XInputSetState");
    }
  }
  const char* backend=getenv("SWR_GAMEPAD_BACKEND");
  /* Never send a second motor command to a guessed XInput slot. In Xbox
     mode both input and output use the same physical device index. */
  int use_xbox=backend ? !strcmp(backend,"xinput") : xbox_only;
  if(!use_xbox || !xinput_get || !xinput_set) sdl_active=load_sdl();
  LOG("gamepad: radial zones %u/%u percent, rumble %u percent\n",stick_zone[0],stick_zone[1],motor_percent);
}

const char* win_gamepads_backend(void){
  return sdl_active ? "SDL3" : xinput_get ? "XInput" : "unavailable";
}

static i32 sdl_vertical(i16 value){ return value==INT16_MIN ? INT16_MAX : -value; }

/* Remove only the centre, preserving angle. Blend back to the original
   curve at the digital direction threshold, keeping full travel and all
   existing stick-as-button thresholds. No smoothing across frames. */
static void stick_filter(i32* x,i32* y,unsigned zone){
  if(!zone) return;
  const float edge=16000.f, cut=32767.f*(float)zone/100.f;
  const float a=(float)*x, b=(float)*y, r2=a*a+b*b;
  if(r2>=edge*edge) return;
  if(r2<=cut*cut){ *x=*y=0; return; }
  const float r=sqrtf(r2);
  const float gain=(r-cut)*edge/((edge-cut)*r);
  *x=(i32)lroundf(a*gain);
  *y=(i32)lroundf(b*gain);
}

static void sdl_scan(void){
  for(int i=0;i<WIN_GAMEPAD_SLOTS;i++){
    if(!sdl_slots[i].handle || sdl.GamepadConnected(sdl_slots[i].handle)) continue;
    sdl.CloseGamepad(sdl_slots[i].handle);
    sdl_slots[i].handle=NULL;
    sdl_slots[i].id=0;
    slot_used[i]=0;
    memset(&motion[i],0,sizeof motion[i]);
  }
  for(int k=0;k<SDL_SPARES;k++){
    if(!sdl_spare[k].handle || sdl.GamepadConnected(sdl_spare[k].handle)) continue;
    sdl.CloseGamepad(sdl_spare[k].handle);
    sdl_spare[k].handle=NULL; sdl_spare[k].id=0;
  }
  u32* ids=sdl.GetGamepads(NULL);
  if(!ids) return;
  { /* every gamepad SDL offers, once per change of the list: a 2.4 GHz receiver can add an interface that reports
       nothing, and the slots take the first ones in this order (#34) */
    static u32 seen[16]; static int nseen=-1; u32 now[16]; int n=0;
    for(const u32* id=ids;*id && n<16;id++) now[n++]=*id;
    if(n!=nseen || memcmp(now,seen,sizeof(u32)*(size_t)n)){
      nseen=n; memcpy(seen,now,sizeof(u32)*(size_t)n);
      LOG("gamepads: SDL lists %d\n",n);
      for(int k=0;k<n;k++){ const char* name=sdl.GetJoystickNameForID(now[k]);
        LOG("gamepads:   %d. id=%u %s VID:PID=%04x:%04x\n",k+1,now[k],name? name : "(no name)",
            (unsigned)sdl.GetJoystickVendorForID(now[k]),(unsigned)sdl.GetJoystickProductForID(now[k])); } } }
  for(int i=0;i<WIN_GAMEPAD_SLOTS;i++){
    if(sdl_slots[i].id) continue;
    for(const u32* id=ids;*id;id++){
      if(*id==sdl_slots[1-i].id) continue;
      SDL_Gamepad* handle=NULL;
      for(int k=0;k<SDL_SPARES && !handle;k++) if(sdl_spare[k].id==*id){ handle=sdl_spare[k].handle; sdl_spare[k].id=0; sdl_spare[k].handle=NULL; }
      if(!handle) handle=sdl.OpenGamepad(*id);
      if(!handle) continue;
      sdl_slots[i].id=*id;
      sdl_slots[i].handle=handle;
      slot_used[i]=0; slot_since[i]=GetTickCount64();
      memset(&motion[i],0,sizeof motion[i]);
      break;
    }
  }
  for(const u32* id=ids;*id;id++){   /* the others stay open as spares */
    int known=*id==sdl_slots[0].id || *id==sdl_slots[1].id;
    for(int k=0;k<SDL_SPARES && !known;k++) known=sdl_spare[k].id==*id;
    if(known) continue;
    for(int k=0;k<SDL_SPARES;k++) if(!sdl_spare[k].id){
      SDL_Gamepad* handle=sdl.OpenGamepad(*id);
      if(handle){ sdl_spare[k].id=*id; sdl_spare[k].handle=handle; }
      break;
    }
  }
  sdl.free(ids);
}

static int sdl_in_use(SDL_Gamepad* pad){
  for(int b=0;b<15;b++) if(sdl.GetGamepadButton(pad,b)) return 1;
  for(int a=0;a<6;a++){ int v=sdl.GetGamepadAxis(pad,a); if(v>16000 || v<-16000) return 1; }
  return 0;
}
static void sdl_promote(void){
  ULONGLONG now=GetTickCount64();
  for(int i=0;i<WIN_GAMEPAD_SLOTS;i++){
    if(!sdl_slots[i].id) slot_since[i]=now;
    if(sdl_slots[i].handle && !slot_used[i] && sdl_in_use(sdl_slots[i].handle)) slot_used[i]=1;
  }
  for(int j=1;j<WIN_GAMEPAD_SLOTS;j++) for(int i=0;i<j;i++)
    if(sdl_slots[j].id && slot_used[j] && sdl_slots[i].id && slot_silent(i,now)){
      const char* name=sdl.GetJoystickNameForID(sdl_slots[j].id);
      LOG("gamepad: %s moves from P%d to P%d: the P%d device has sent no input\n",name? name : "SDL gamepad",j+1,i+1,i+1);
      for(int q=0;q<2;q++){ int r=q? j : i; SDL_Gamepad* h=sdl_slots[r].handle;
        if(h && motion[r].sensors==1 && sdl.SetGamepadSensorEnabled){ sdl.SetGamepadSensorEnabled(h,SDL_GYRO,false); sdl.SetGamepadSensorEnabled(h,SDL_ACCEL,false); }
        memset(&motion[r],0,sizeof motion[r]); }
      u32 id=sdl_slots[i].id; SDL_Gamepad* h=sdl_slots[i].handle;
      sdl_slots[i]=sdl_slots[j]; sdl_slots[j].id=id; sdl_slots[j].handle=h;
      slot_used[i]=1; slot_used[j]=0; slot_since[j]=now; slot_taken_over=1;
    }
  for(int k=0;k<SDL_SPARES;k++){
    if(!sdl_spare[k].handle || !sdl_in_use(sdl_spare[k].handle)) continue;
    int i=0; while(i<WIN_GAMEPAD_SLOTS && sdl_slots[i].id && !slot_silent(i,now)) i++;
    if(i==WIN_GAMEPAD_SLOTS) continue;
    const char* name=sdl.GetJoystickNameForID(sdl_spare[k].id);
    const char* old=sdl_slots[i].id? sdl.GetJoystickNameForID(sdl_slots[i].id) : NULL;
    LOG("gamepad: %s (id=%u) is used, it takes P%d%s%s%s\n",name? name : "SDL gamepad",sdl_spare[k].id,i+1,
        old? " from " : "",old? old : "",old? ", which has sent no input" : "");
    if(sdl_slots[i].handle && motion[i].sensors==1 && sdl.SetGamepadSensorEnabled){
      sdl.SetGamepadSensorEnabled(sdl_slots[i].handle,SDL_GYRO,false); sdl.SetGamepadSensorEnabled(sdl_slots[i].handle,SDL_ACCEL,false); }
    u32 id=sdl_slots[i].id; SDL_Gamepad* h=sdl_slots[i].handle;
    sdl_slots[i].id=sdl_spare[k].id; sdl_slots[i].handle=sdl_spare[k].handle;
    sdl_spare[k].id=id; sdl_spare[k].handle=h;
    if(id) slot_taken_over=1;
    slot_used[i]=1; slot_since[i]=now;
    memset(&motion[i],0,sizeof motion[i]);
  }
}

/* SDL_gamepad.h (3.4). The real type can carry the original device behind
   Steam Input. A controller mapping can supply a type for an unknown device. */
static WinPadKind sdl_family(int type){
  enum { SDL_TYPE_X360=2, SDL_TYPE_XONE, SDL_TYPE_PS3, SDL_TYPE_PS4, SDL_TYPE_PS5,
         SDL_TYPE_SWITCH_PRO, SDL_TYPE_JOY_LEFT, SDL_TYPE_JOY_RIGHT, SDL_TYPE_JOY_PAIR, SDL_TYPE_GAMECUBE };
  switch(type){
    case SDL_TYPE_X360: case SDL_TYPE_XONE: return WIN_PAD_XBOX;
    case SDL_TYPE_PS3: case SDL_TYPE_PS4: return WIN_PAD_DUALSHOCK;
    case SDL_TYPE_PS5: return WIN_PAD_DUALSENSE;
    case SDL_TYPE_SWITCH_PRO: case SDL_TYPE_JOY_LEFT: case SDL_TYPE_JOY_RIGHT:
    case SDL_TYPE_JOY_PAIR: case SDL_TYPE_GAMECUBE: return WIN_PAD_NINTENDO;
    default: return WIN_PAD_GENERIC;
  }
}

static WinPadKind sdl_kind(SDL_Gamepad* pad, const WinGamepad* device){
  WinPadKind kind=WIN_PAD_GENERIC;
  if(sdl.GetRealGamepadTypeForID) kind=sdl_family(sdl.GetRealGamepadTypeForID(device->id));
  if(kind==WIN_PAD_GENERIC && sdl.GetGamepadType) kind=sdl_family(sdl.GetGamepadType(pad));
  if(kind!=WIN_PAD_GENERIC) return kind;
  if(device->vendor==0x057e) return WIN_PAD_NINTENDO;
  if(device->vendor==0x045e) return WIN_PAD_XBOX;
  if(device->vendor==0x054c){
    if(device->product==0x0ce6 || device->product==0x0df2) return WIN_PAD_DUALSENSE;
    return WIN_PAD_DUALSHOCK;
  }
  if(sdl.GetGamepadButtonLabel){
    enum { SOUTH=0, LABEL_B=2, LABEL_CROSS=5 };
    int south=sdl.GetGamepadButtonLabel(pad,SOUTH);
    if(south==LABEL_B) return WIN_PAD_NINTENDO;
    if(south==LABEL_CROSS) return WIN_PAD_DUALSHOCK;
  }
  return WIN_PAD_GENERIC;
}

static void sdl_pad(int i, WinGamepad* out, int rescan){
  SDL_Gamepad* pad=sdl_slots[i].handle;
  if(!pad || !sdl.GamepadConnected(pad)) return;
  out->id=sdl_slots[i].id;
  if(rescan>=0){
    const char* name=sdl.GetJoystickNameForID(out->id);
    snprintf(out->name,sizeof out->name,"%s",name ? name : "SDL gamepad");
    out->vendor=sdl.GetJoystickVendorForID(out->id);
    out->product=sdl.GetJoystickProductForID(out->id);
    /* Only the polling thread touches this cache. A promoted spare can change
       slots between scans. Recheck unchanged IDs for live mapping updates too. */
    static u32 ids[WIN_GAMEPAD_SLOTS];
    static WinPadKind kinds[WIN_GAMEPAD_SLOTS];
    if(rescan || ids[i]!=out->id){
      ids[i]=out->id;
      kinds[i]=sdl_kind(pad,out);
    }
    out->kind=kinds[i];
  }
  /* Switch button bits indexed by SDL's positional button enum. */
  static const int bits[]={1,0,3,2,11,-1,10,4,5,6,7,13,15,12,14};
  for(unsigned b=0;b<sizeof bits/sizeof bits[0];b++)
    if(bits[b]>=0 && sdl.GetGamepadButton(pad,(int)b)) out->pad.buttons|=1ull<<bits[b];
  if(motion_on && rescan>=0){
    for(int b=0;b<21;b++) if(sdl.GetGamepadButton(pad,b)) out->sdl_buttons|=1u<<b;
    out->has_gyro=motion[i].sensors;
  }
  out->pad.lx=sdl.GetGamepadAxis(pad,0);
  out->pad.ly=sdl_vertical(sdl.GetGamepadAxis(pad,1));
  out->pad.rx=sdl.GetGamepadAxis(pad,2);
  out->pad.ry=sdl_vertical(sdl.GetGamepadAxis(pad,3));
  out->zl=(u16)sdl.GetGamepadAxis(pad,4);
  out->zr=(u16)sdl.GetGamepadAxis(pad,5);
}

static void xinput_map(WinGamepad* out,u32 id,const XINPUT_GAMEPAD* pad){
    static const WORD buttons[]={
      XINPUT_GAMEPAD_B, XINPUT_GAMEPAD_A, XINPUT_GAMEPAD_Y, XINPUT_GAMEPAD_X,
      XINPUT_GAMEPAD_LEFT_THUMB, XINPUT_GAMEPAD_RIGHT_THUMB, XINPUT_GAMEPAD_LEFT_SHOULDER,
      XINPUT_GAMEPAD_RIGHT_SHOULDER, 0, 0, XINPUT_GAMEPAD_START, XINPUT_GAMEPAD_BACK,
      XINPUT_GAMEPAD_DPAD_LEFT, XINPUT_GAMEPAD_DPAD_UP, XINPUT_GAMEPAD_DPAD_RIGHT, XINPUT_GAMEPAD_DPAD_DOWN
    };
    for(unsigned b=0;b<sizeof buttons/sizeof buttons[0];b++)
      if(pad->wButtons&buttons[b]) out->pad.buttons|=1ull<<b;
    out->id=id;
    out->kind=WIN_PAD_XBOX;
    snprintf(out->name,sizeof out->name,"XInput %u",id-1);
    out->pad.lx=pad->sThumbLX; out->pad.ly=pad->sThumbLY;
    out->pad.rx=pad->sThumbRX; out->pad.ry=pad->sThumbRY;
    out->zl=(u16)(pad->bLeftTrigger*32767u/255u); out->zr=(u16)(pad->bRightTrigger*32767u/255u);
}

static void xinput_poll(WinGamepad pads[WIN_GAMEPAD_SLOTS]){
  if(!xinput_get) return;
  u32* slots=xinput_slots;
  XINPUT_STATE states[XUSER_MAX_COUNT];
  bool connected[XUSER_MAX_COUNT];
  for(DWORD i=0;i<XUSER_MAX_COUNT;i++) connected[i]=xinput_get(i,&states[i])==ERROR_SUCCESS;
  for(int i=0;i<WIN_GAMEPAD_SLOTS;i++)
    if(slots[i] && !connected[slots[i]-1]){ slots[i]=0; slot_used[i]=0; }
  /* #34: a used controller takes the slot of one that has sent nothing */
  for(u32 id=1;id<=XUSER_MAX_COUNT;id++){
    if(!connected[id-1]) continue;
    const XINPUT_GAMEPAD* g=&states[id-1].Gamepad;
    int used=g->wButtons || g->bLeftTrigger>64 || g->bRightTrigger>64 || g->sThumbLX>16000 || g->sThumbLX<-16000 ||
             g->sThumbLY>16000 || g->sThumbLY<-16000 || g->sThumbRX>16000 || g->sThumbRX<-16000 || g->sThumbRY>16000 || g->sThumbRY<-16000;
    if(!used) continue;
    int at=-1; for(int i=0;i<WIN_GAMEPAD_SLOTS;i++) if(slots[i]==id) at=i;
    ULONGLONG now=GetTickCount64();
    if(at>=0){
      slot_used[at]=1;
      for(int i=0;i<at;i++) if(slots[i] && slot_silent(i,now)){
        LOG("gamepad: XInput %u moves from P%d to P%d: the P%d controller has sent no input\n",id-1,at+1,i+1,i+1);
        slots[at]=slots[i]; slot_used[at]=0; slot_since[at]=now; slots[i]=id; slot_used[i]=1; slot_taken_over=1; break; }
      continue;
    }
    for(int i=0;i<WIN_GAMEPAD_SLOTS;i++) if(!slots[i] || slot_silent(i,now)){
      LOG("gamepad: XInput %u is used, it takes P%d%s\n",id-1,i+1,slots[i]? " from a controller that has sent no input" : "");
      if(slots[i]) slot_taken_over=1;
      slots[i]=id; slot_used[i]=1; slot_since[i]=now; break; }
  }
  for(int i=0;i<WIN_GAMEPAD_SLOTS;i++){
    if(!slots[i]){
      for(u32 id=1;id<=XUSER_MAX_COUNT;id++)
        if(connected[id-1] && id!=slots[1-i]){ slots[i]=id; slot_used[i]=0; slot_since[i]=GetTickCount64(); break; }
    }
    if(!slots[i]) continue;
    xinput_map(&pads[i],slots[i],&states[slots[i]-1].Gamepad);
  }
}

static void motion_push(int i, u64 t, const float* gyro){
  PadMotion* m=&motion[i].s[(motion[i].head+motion[i].n)%MOTION_RING];
  m->t_ns=t; memcpy(m->gyro,gyro,sizeof m->gyro); memcpy(m->accel,motion[i].accel,sizeof m->accel);
  if(motion[i].n<MOTION_RING) motion[i].n++; else motion[i].head=(motion[i].head+1)%MOTION_RING;
}

/* every sensor sample arrives as an SDL event with its own timestamp; without events (an older SDL3) the latest reading,
   timed by this poll */
static void motion_poll(void){
  if(!sdl.GamepadHasSensor || !sdl.SetGamepadSensorEnabled || !sdl.GetGamepadSensorData) return;
  if(!motion_events && sdl.SetEventEnabled && sdl.PeepEvents){ sdl.SetEventEnabled(SDL_EV_SENSOR,true); motion_events=1; }
  for(int i=0;i<WIN_GAMEPAD_SLOTS;i++){
    SDL_Gamepad* pad=sdl_slots[i].handle;
    if(!pad || motion[i].sensors) continue;
    if(sdl.GamepadHasSensor(pad,SDL_GYRO) && sdl.SetGamepadSensorEnabled(pad,SDL_GYRO,true)){
      if(sdl.GamepadHasSensor(pad,SDL_ACCEL)) sdl.SetGamepadSensorEnabled(pad,SDL_ACCEL,true);
      motion[i].sensors=1;
    } else motion[i].sensors=-1;   /* no gyro: not asked again until it reconnects */
  }
  u64 now=plat_ns();
  if(motion_events){
    SdlSensorEvent ev[64]; int n;
    while((n=sdl.PeepEvents(ev,64,SDL_GET,SDL_EV_SENSOR,SDL_EV_SENSOR))>0){
      for(int k=0;k<n;k++) for(int i=0;i<WIN_GAMEPAD_SLOTS;i++){
        if(!sdl_slots[i].id || ev[k].which!=sdl_slots[i].id) continue;
        motion[i].events=1; motion[i].last_event_ns=now;
        if(ev[k].sensor==SDL_ACCEL) memcpy(motion[i].accel,ev[k].data,sizeof motion[i].accel);
        else if(ev[k].sensor==SDL_GYRO) motion_push(i,ev[k].sensor_timestamp? ev[k].sensor_timestamp : ev[k].timestamp,ev[k].data);
      }
      if(n<64) break;
    }
  }
  for(int i=0;i<WIN_GAMEPAD_SLOTS;i++){
    SDL_Gamepad* pad=sdl_slots[i].handle;
    if(!pad || motion[i].sensors!=1 || motion[i].events) continue;
    /* Once events have worked, silence means stale data; do not resurrect a cached rate with a fresh host timestamp. */
    float g[3];
    sdl.GetGamepadSensorData(pad,SDL_ACCEL,motion[i].accel,3);
    if(sdl.GetGamepadSensorData(pad,SDL_GYRO,g,3)) motion_push(i,now,g);
  }
}

void win_gamepads_motion_enable(int on){
  if(!sdl_active || motion_on==!!on) return;
  motion_on=!!on;
  for(int i=0;i<WIN_GAMEPAD_SLOTS;i++){
    SDL_Gamepad* pad=sdl_slots[i].handle;
    if(!on && pad && motion[i].sensors==1 && sdl.SetGamepadSensorEnabled){ sdl.SetGamepadSensorEnabled(pad,SDL_GYRO,false); sdl.SetGamepadSensorEnabled(pad,SDL_ACCEL,false); }
    memset(&motion[i],0,sizeof motion[i]);
  }
  if(!on && motion_events && sdl.SetEventEnabled){ sdl.SetEventEnabled(SDL_EV_SENSOR,false); motion_events=0; }
}

int win_gamepads_motion(int slot, PadMotion* out, int max){
  if(slot<0 || slot>=WIN_GAMEPAD_SLOTS) return 0;
  int n=motion[slot].n<max? motion[slot].n : max;
  for(int k=0;k<n;k++) out[k]=motion[slot].s[(motion[slot].head+k)%MOTION_RING];
  motion[slot].head=(motion[slot].head+n)%MOTION_RING; motion[slot].n-=n;
  return n;
}

static void apply_triggers(WinGamepad pads[WIN_GAMEPAD_SLOTS]){
  for(int i=0;i<WIN_GAMEPAD_SLOTS;i++){
    if(!pads[i].id) continue;
    PadState* p=&pads[i].pad;
    stick_filter(&p->lx,&p->ly,stick_zone[0]);
    stick_filter(&p->rx,&p->ry,stick_zone[1]);
    if(pads[i].zl>7710) pads[i].pad.buttons|=1ull<<8;
    if(pads[i].zr>7710) pads[i].pad.buttons|=1ull<<9;
  }
}

/* Frontend thread only. Keep hotplug, slot promotion, gyro data, rumble
   and controller identity on the regular tick. Only read assigned devices. */
void win_gamepads_refresh(WinGamepad pads[WIN_GAMEPAD_SLOTS]){
  memset(pads,0,sizeof *pads*WIN_GAMEPAD_SLOTS);
  if(sdl_active){
    sdl.UpdateGamepads();
    for(int i=0;i<WIN_GAMEPAD_SLOTS;i++) sdl_pad(i,&pads[i],-1);
  }else if(xinput_get){
    for(int i=0;i<WIN_GAMEPAD_SLOTS;i++){
      u32 id=xinput_slots[i]; XINPUT_STATE state;
      if(id && xinput_get(id-1,&state)==ERROR_SUCCESS) xinput_map(&pads[i],id,&state.Gamepad);
    }
  }
  apply_triggers(pads);
}

void win_gamepads_poll(WinGamepad pads[WIN_GAMEPAD_SLOTS]){
  memset(pads,0,sizeof *pads*WIN_GAMEPAD_SLOTS);
  if(sdl_active){
    sdl.UpdateGamepads();
    ULONGLONG now=GetTickCount64();
    int rescan=now>=next_scan;
    if(rescan){ sdl_scan(); next_scan=now+250; }
    sdl_promote();
    if(motion_on) motion_poll();
    for(int i=0;i<WIN_GAMEPAD_SLOTS;i++) sdl_pad(i,&pads[i],rescan);
  }else xinput_poll(pads);
  apply_triggers(pads);
}

/* Double quiet effects relative to the previous square-root response. A
   quadratic bend at 40..45% joins the two straight segments with matching
   slopes. This leaves headroom for distinct heavy hits up to full scale.
   Apply the user's linear output limit last, independently per motor. */
static u16 motor_level(u16 amplitude, unsigned percent){
  if(!amplitude || !percent) return 0;
  const float full=65535.0f, start=0.40f*full, end=0.45f*full;
  const float cross=(start+end)*0.5f;
  const float slope=(full-2*cross)/(full-cross);
  const float base=floorf(sqrtf((float)amplitude*full)+0.5f);
  float output=2*base;
  if(base>=end) output=full-(full-base)*slope;
  else if(base>start){
    float d=base-start;
    output-=(2-slope)*d*d/(2*(end-start));
  }
  u32 boosted=(u32)(output+0.5f);
  if(boosted>65535u) boosted=65535u;
  return (u16)((boosted*percent+50u)/100u);
}

int win_gamepads_rumble(int player, u16 low, u16 high, u32 duration_ms){
  if((unsigned)player>=WIN_GAMEPAD_SLOTS) return 0;
  low=motor_level(low,motor_percent);
  high=motor_level(high,motor_percent);
  if(!(low|high)) duration_ms=0;
  if(sdl_active){
    SDL_Gamepad* pad=sdl_slots[player].handle;
    return pad && sdl.RumbleGamepad && sdl.RumbleGamepad(pad,low,high,duration_ms);
  }
  u32 id=xinput_slots[player];
  XINPUT_VIBRATION motors={low,high};
  return id && xinput_set && xinput_set(id-1,&motors)==ERROR_SUCCESS;
}

void win_gamepads_inventory(void){
  printf("backend\t%s\n",win_gamepads_backend());
  if(sdl_active){
    u32* ids=sdl.GetJoysticks(NULL);
    if(ids){
      for(const u32* id=ids;*id;id++){
        gamepad_report(sdl.GetJoystickNameForID(*id),sdl.IsGamepad(*id));
      }
      sdl.free(ids);
    }
    return;
  }
  if(xinput_get) for(DWORD i=0;i<XUSER_MAX_COUNT;i++){
    XINPUT_STATE state;
    if(xinput_get(i,&state)==ERROR_SUCCESS){
      char name[32];
      snprintf(name,sizeof name,"XInput controller %lu",(unsigned long)i+1);
      gamepad_report(name,1);
    }
  }
}
