/* Build with MinGW gcc -Iruntime tests/test_settings_win32.c -luser32 -lgdi32. */
#include <assert.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <windows.h>

typedef uint64_t u64;
typedef struct { u64 buttons; int lx,ly; } PadState;
typedef struct { PadState pad; } WinGamepad;
enum { WIN_GAMEPAD_SLOTS=2 };
static HWND g_hwnd;
static LONG g_settings_open,g_mouse_sensitivity=100;
static int g_controls_open,g_ww=960,g_wh=540,g_want_fs,g_fullscreen,g_requested_outer_w,g_requested_outer_h;
static int g_display_w=1920,g_display_h=1080,g_kb_player=1,g_mouse_mode,g_vibration=1;
static int scene_height,fov=100,volume=50;
int g_gpu_nvn=1;
static u64 keys_held;
static char g_exedir[MAX_PATH];
static void nvn_vsync_set(int value){ (void)value; }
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
static void mouse_capture(void){}
static int settings_open(void){ return g_settings_open!=0; }
static HFONT cw_font(int px,int weight){
  return CreateFontA(-px,0,0,0,weight,0,0,0,DEFAULT_CHARSET,0,0,0,0,"Segoe UI");
}
static void cw_rect(HDC dc,int x,int y,int w,int h,COLORREF color){
  RECT rect={x,y,x+w,y+h};
  HBRUSH brush=CreateSolidBrush(color);
  FillRect(dc,&rect,brush);
  DeleteObject(brush);
}
static void cw_text(HDC dc,HFONT font,const char* text,int x,int y,int w,int h,UINT align,COLORREF color){
  RECT rect={x,y,x+w,y+h};
  SelectObject(dc,font);
  SetTextColor(dc,color);
  DrawTextA(dc,text,-1,&rect,align|DT_SINGLELINE|DT_VCENTER);
}
static void adjust_client_rect(RECT* rect,DWORD style){ AdjustWindowRect(rect,style,FALSE); }
#define LOG(...) ((void)0)
#define WARN(...) ((void)0)

#include "settings_win32.inc"

static void click(int x,int y){
  RECT rect;
  assert(GetClientRect(settings_window,&rect));
  SendMessageA(settings_window,WM_LBUTTONUP,0,MAKELPARAM(x*rect.right/SETTINGS_WIDTH,y*rect.bottom/SETTINGS_HEIGHT));
}
static void press(WPARAM key){ SendMessageA(settings_window,WM_KEYDOWN,key,0); }

static void check_confirmation_buttons(void){
  HDC dc=CreateCompatibleDC(NULL);
  BITMAPINFO info={.bmiHeader={.biSize=sizeof(BITMAPINFOHEADER),.biWidth=SETTINGS_WIDTH,
                            .biHeight=-SETTINGS_HEIGHT,.biPlanes=1,.biBitCount=32}};
  void* pixels;
  HBITMAP image=CreateDIBSection(dc,&info,DIB_RGB_COLORS,&pixels,NULL,0);
  assert(dc && image && pixels);
  HGDIOBJ old_image=SelectObject(dc,image);
  SetBkMode(dc,TRANSPARENT);
  HFONT font=(HFONT)GetStockObject(DEFAULT_GUI_FONT);
  settings_paint_confirmation(dc,font,font,font);
  assert(GetPixel(dc,SETTINGS_KEEP_X+2,SETTINGS_CONFIRM_Y+2)==settings_accent);
  assert(GetPixel(dc,SETTINGS_REVERT_X+2,SETTINGS_CONFIRM_Y+2)==RGB(68,87,107));
  SelectObject(dc,old_image);
  DeleteObject(image);
  DeleteDC(dc);
}

int main(void){
  char temp[MAX_PATH];
  DWORD length=GetTempPathA(sizeof temp,temp);
  assert(length && length<sizeof temp);
  assert(GetTempFileNameA(temp,"orb",0,settings_path));
  WNDCLASSA wc={.lpfnWndProc=settings_proc,.hInstance=GetModuleHandleA(NULL),.lpszClassName="OrbitalsPCSettings"};
  assert(RegisterClassA(&wc));
  g_hwnd=CreateWindowExA(0,"STATIC","F10 test",WS_OVERLAPPEDWINDOW,0,0,1000,700,NULL,NULL,wc.hInstance,NULL);
  assert(g_hwnd);
  settings_toggle();
  assert(settings_window);

  click(46,SETTINGS_ROWS_Y+SET_TV*SETTINGS_ROW_STEP+20);
  assert(settings_choice==0 && settings_choice_count(SET_TV)==9 && !settings_display.deadline);
  SendMessageA(settings_window,WM_KEYDOWN,VK_RETURN,1L<<30);
  assert(settings_choice==0);
  click(46,SETTINGS_LIST_Y+2*SETTINGS_LIST_STEP+20);
  assert(settings_choice<0 && settings_display.deadline && g_display_w==2880 && g_display_h==1620);
  check_confirmation_buttons();
  click(SETTINGS_WIDTH/2,SETTINGS_CONFIRM_Y+20);
  assert(settings_display.deadline);
  click(SETTINGS_REVERT_X+20,SETTINGS_CONFIRM_Y+20);
  assert(!settings_display.deadline && g_display_w==1920 && g_display_h==1080);

  press(VK_RETURN);
  press(VK_DOWN); press(VK_DOWN); press(VK_DOWN);
  press(VK_RETURN);
  assert(settings_display.deadline && g_display_w==3200 && g_display_h==1800);
  click(SETTINGS_KEEP_X+20,SETTINGS_CONFIRM_Y+20);
  assert(!settings_display.deadline && g_display_h==1800);
  assert(GetPrivateProfileIntA("Settings","tv_resolution",-1,settings_path)==(UINT)-1);

  press(VK_RETURN);
  press(VK_END);
  press(VK_RETURN);
  assert(settings_display.deadline && g_display_w==5120 && g_display_h==1440);
  settings_display.deadline=GetTickCount64();
  SendMessageA(settings_window,WM_TIMER,SETTINGS_REVERT_TIMER,0);
  assert(!settings_display.deadline && g_display_w==3200 && g_display_h==1800);

  settings_row=SET_SIZE;
  press(VK_RETURN);
  assert(settings_choice==0 && settings_choice_count(SET_SIZE)==4);
  press(VK_DOWN);
  press(VK_RETURN);
  RECT resized;
  assert(settings_display.deadline && GetClientRect(g_hwnd,&resized) && resized.right==1280 && resized.bottom==720);
  press(VK_RETURN);
  assert(!settings_display.deadline && GetPrivateProfileIntA("Settings","window_height",-1,settings_path)==720);

  settings_select_tab(1);
  press(VK_RETURN);
  press(VK_DOWN); press(VK_DOWN);
  press(VK_RETURN);
  assert(!settings_display.deadline && scene_height==720);
  assert(GetPrivateProfileIntA("Settings","scene_height",-1,settings_path)==720);

  settings_row=SET_UPSCALE;
  press(VK_RETURN);
  assert(settings_choice==UPSCALE_SHARP && settings_choice_count(SET_UPSCALE)==UPSCALE_COUNT);
  press(VK_END);
  press(VK_RETURN);
  assert(upscale_mode==UPSCALE_FSR1 && !settings_display.deadline);
  assert(GetPrivateProfileIntA("Settings","upscale",-1,settings_path)==UPSCALE_FSR1);
  press(VK_RIGHT);
  assert(upscale_mode==UPSCALE_STANDARD);

  settings_close();
  DestroyWindow(g_hwnd);
  DeleteFileA(settings_path);
  puts("Win32 F10 lists, confirmation, timeout and persistence: ok");
  return 0;
}
