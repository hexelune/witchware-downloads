/* Run with gcc -Iruntime tests/test_settings_x11.c -lX11 and xvfb-run -a ./a.out. */
#include <assert.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>
#include <X11/Xlib.h>
#include <X11/cursorfont.h>
#include <X11/keysym.h>

typedef uint64_t u64;
typedef struct { u64 buttons; int lx,ly,rx,ry; } PadState;
static Display* dpy;
static Window win;
static int g_ww=960,g_wh=540,g_fullscreen,g_want_fs,mouse_focused=1,volume=50;
static int g_display_w=1920,g_display_h=1080,scene_height,fov=100;
static u64 clock_ns=1000000000ull;
int g_gpu_nvn=1;
static u64 keys_held;
static char g_exedir[1024];
static void nvn_vsync_set(int enabled){ (void)enabled; }
static int upscale_mode=1;
static int nvn_upscale_get(void){ return upscale_mode; }
static void nvn_upscale_set(int mode){ upscale_mode=mode; }
static void nvn_fps_counter_set(int enabled,int corner){ (void)enabled; (void)corner; }
static int orbitals_scene_available(void){ return 1; }
static int orbitals_scene_requested(void){ return scene_height; }
static void orbitals_scene_request(int height){ scene_height=height; }
void orbitals_camera_fov(int value){ fov=value; }
int orbitals_camera_fov_get(void){ return fov; }
int orbitals_camera_available(void){ return 1; }
int orbitals_camera_fov_from_ini(void){ return 0; }
int orbitals_display_available(void){ return 1; }
void orbitals_display_request(int w,int h){ g_display_w=w; g_display_h=h; }
static int swr_audio_volume(void){ return volume; }
static void swr_audio_volume_set(int value){ volume=value; }
static void set_fullscreen(int fullscreen){ g_fullscreen=fullscreen; }
static void mouse_capture_update(void){}
static int key_once(KeySym symbol,int down){ (void)symbol; return down; }
static u64 plat_ns(void){ return clock_ns; }
#define LOG(...) ((void)0)
#define WARN(...) ((void)0)

#include "settings_x11.inc"

static void click(int x,int y){
  XEvent event={0};
  event.xbutton.type=ButtonRelease;
  event.xbutton.button=Button1;
  event.xbutton.x=x;
  event.xbutton.y=y;
  pc_event(&event);
}

int main(void){
  char temp[]="/tmp/orbitals-pc-settings-XXXXXX";
  assert(mkdtemp(temp));
  snprintf(g_exedir,sizeof g_exedir,"%s/",temp);
  dpy=XOpenDisplay(NULL);
  assert(dpy);
  win=XCreateSimpleWindow(dpy,DefaultRootWindow(dpy),0,0,g_ww,g_wh,0,0,0);
  /* Keep the fixture's geometry independent of the desktop window manager. */
  XSetWindowAttributes independent={.override_redirect=True};
  XChangeWindowAttributes(dpy,win,CWOverrideRedirect,&independent);
  pc_load(&g_ww,&g_wh);

  const u64 chord=(1ull<<6)|(1ull<<7)|(1ull<<10);
  PadState pads[2]={{chord}};
  pc_controller(pads);
  assert(pc_window && pads[0].buttons==0);
  /* A controller may open settings before the window manager maps the game. */
  XSync(dpy,False);
  XMapWindow(dpy,win);
  XSync(dpy,False);

  pc_row=PC_SIZE;
  pc_change(1);
  assert(pc_display.deadline && pc_saved[PC_SIZE]<0);
  pc_key(XK_Escape);
  XWindowAttributes attrs;
  assert(XGetWindowAttributes(dpy,win,&attrs));
  assert(attrs.width==960 && attrs.height==540 && !pc_display.deadline);
  assert(access(pc_path,F_OK)!=0);

  pc_change(1);
  pc_key(XK_Return);
  assert(pc_saved[PC_SIZE]==720);

  click(24,pc_row_y(PC_TV)+4);
  assert(pc_choice==0 && pc_choice_count(PC_TV)==9 && !pc_display.deadline);
  click(24,pc_row_y(2)+4);
  assert(pc_choice<0 && pc_display.deadline && g_display_w==2880 && g_display_h==1620);
  click(pc_width/2,pc_height/2+20);
  assert(pc_display.deadline);
  click(pc_width-26,pc_height/2+20);
  assert(!pc_display.deadline && g_display_w==1920 && g_display_h==1080);

  pc_key(XK_Return);
  pc_key(XK_Down); pc_key(XK_Down); pc_key(XK_Down);
  pc_key(XK_Return);
  assert(pc_display.deadline && g_display_w==3200 && g_display_h==1800);
  click(26,pc_height/2+20);
  assert(!pc_display.deadline && g_display_w==3200 && g_display_h==1800 && pc_saved[PC_TV]<0);

  pc_key(XK_Return);
  pc_key(XK_End);
  pc_key(XK_Return);
  assert(pc_display.deadline && g_display_w==5120 && g_display_h==1440);
  clock_ns=pc_display.deadline;
  pc_tick();
  assert(!pc_display.deadline && g_display_w==3200 && g_display_h==1800);

  pc_row=PC_SCENE;
  pc_key(XK_Return);
  pc_key(XK_Down); pc_key(XK_Down);
  pc_key(XK_Return);
  assert(!pc_display.deadline && scene_height==720 && pc_saved[PC_SCENE]==720);
  pc_row=PC_UPSCALE;
  pc_key(XK_Return);
  assert(pc_choice==UPSCALE_SHARP && pc_choice_count(PC_UPSCALE)==UPSCALE_COUNT);
  pc_key(XK_End);
  pc_key(XK_Return);
  assert(upscale_mode==UPSCALE_FSR1 && !pc_display.deadline && pc_saved[PC_UPSCALE]==UPSCALE_FSR1);
  pc_change(1);
  assert(upscale_mode==UPSCALE_STANDARD && !pc_display.deadline && pc_saved[PC_UPSCALE]==UPSCALE_STANDARD);
  pc_row=PC_VOLUME;
  pc_change(1);
  assert(volume==55 && pc_saved[PC_VOLUME]==55);

  pads[0].buttons=1;
  pc_controller(pads);
  assert(!pc_window && pads[0].buttons==0);
  pads[0].buttons=1;
  pc_controller(pads);
  assert(pads[0].buttons==0);
  pc_controller(pads);
  pads[0].buttons=1;
  pc_controller(pads);
  assert(pads[0].buttons==1);
  XSync(dpy,False);

  FILE* f=fopen(pc_path,"r");
  assert(f);
  char saved[128]={0};
  assert(fread(saved,1,sizeof saved-1,f)>0);
  fclose(f);
  assert(strstr(saved,"window_height=720\n") && strstr(saved,"upscale=0\n") && strstr(saved,"volume=55\n"));
  unlink(pc_path);
  rmdir(temp);
  XDestroyWindow(dpy,win);
  XCloseDisplay(dpy);
  puts("X11 PC settings input, rollback and persistence: ok");
  return 0;
}
