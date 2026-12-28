/* Orbitals PC Recomp. GNU AGPL v3.0 with the additional terms of NOTICE.txt. */
/* Included by backend_win32.c. The panel and its preferences belong to the window thread. */
#include <windowsx.h>
#include "settings_choices.h"

enum { SETTINGS_MESSAGE=WM_APP+9, SETTINGS_MENU=0x1C10, SETTINGS_REVERT_TIMER=0x1C11, SETTINGS_FROM_GAME=0x10000 };
enum SettingsRow { SET_DISPLAY, SET_SIZE, SET_TV, SET_VSYNC, SET_FPS, SET_SCENE, SET_UPSCALE, SET_FOV, SET_FPS_COUNTER, SET_FPS_CORNER, SET_VOLUME, SET_KEYBOARD, SET_MOUSE, SET_MOUSE_SENSITIVITY, SET_VIBRATION, SET_INVERT, SET_SLOW_AUDIO, SET_ZOOM, SET_ROW_COUNT };

static HWND settings_window;
static int settings_tab, settings_row, settings_saved_size, settings_vsync, settings_fps, settings_audio_muted;
static int settings_choice=-1;
static int settings_zoom=100;
static void settings_position(void);
static const char *const ww_invert_names[]={"Нет","По горизонтали","По вертикали","Обе оси"};
static int settings_fps_counter, settings_fps_corner;   /* the FPS counter: shown or not, and its corner (FpsCorner) */
static char settings_path[MAX_PATH];
static struct {
  ULONGLONG deadline;
  RECT previous_rect;
  int previous_fullscreen;
  int previous_tv_width, previous_tv_height;
  enum SettingsRow row;
  int value;
} settings_display;
static const char* const settings_keys[]={"borderless","window_height","tv_resolution","vsync","fps","scene_height","upscale","fov","fps_counter","fps_counter_corner","volume","keyboard","mouse","mouse_sensitivity","vibration","mouse_invert","audio_slowdown","menu_zoom"};
static const char* const settings_names[]={
  "Режим экрана","Разрешение окна","Разрешение игры","Вертикальная синхронизация","Частота кадров",
  "Разрешение 3D-сцены","Фильтр масштабирования","Поле зрения","Счётчик FPS","Положение счётчика",
  "Общая громкость","Клавиатура и мышь","Правый стик","Чувствительность мыши","Вибрация",
  "Инверсия мыши","Плавное замедление","Масштаб меню F1"
};
static const char* const settings_details[]={
  "Играйте в окне с изменяемым размером или на весь экран без рамки.",
  "Размер игровой области окна в пикселях.",
  "При следующем запуске игра возьмёт разрешение из лаунчера.",
  "Согласует вывод кадров Vulkan с частотой обновления экрана.",
  "Режим 60 FPS экспериментальный. После изменения перезапустите игру.",
  "Разрешение трёхмерной сцены без изменения размера интерфейса.",
  "Фильтр для увеличения изображения до размера окна.",
  "Угол обзора камеры в процентах от исходного значения.",
  "Показывает, сколько кадров в секунду выводит игра.",
  "Выберите угол экрана для счётчика FPS.",
  "Громкость всех звуков игры.",
  "Выберите, кто играет с клавиатурой и мышью.",
  "Выберите, чем управлять правым стиком. Текущие назначения указаны в справке.",
  "Скорость отклонения правого стика при движении мыши.",
  "Включает вибрацию на совместимых геймпадах.",
  "Меняет направление движения камеры по выбранной оси.",
  "При снижении частоты кадров звук замедляется вместе с игрой.",
  "Меняет размер текста и элементов меню WitchWare."
};
int orbitals_display_available(void);
void orbitals_display_request(int w,int h);
static const int settings_frame_rates[]={0,30,60};
enum FpsCorner { FPS_TOP_LEFT, FPS_TOP_RIGHT, FPS_BOTTOM_LEFT, FPS_BOTTOM_RIGHT };
static void fps_counter_apply(void);
void orbitals_camera_fov(int pct);
int orbitals_camera_fov_get(void);
int orbitals_camera_available(void);
int orbitals_camera_fov_from_ini(void);

static void adjust_client_rect(RECT* r, DWORD style);

static void settings_load(void){
  const char* present=getenv("NXRT_VK_PRESENT"), *interval=getenv("SWR_PRESENT_INTERVAL"), *async=getenv("SWR_ASYNC_SUBMIT");
  const char* mute=getenv("SWR_AUDIO_MUTE");
  settings_vsync=!present || strcmp(present,"immediate")!=0;
  settings_fps=interval && atoi(interval)==1?60:async && atoi(async)>0?30:0;
  settings_audio_muted=mute && *mute=='1';
  const char* counter=getenv("SWR_FPS_COUNTER"), *corner=getenv("SWR_FPS_COUNTER_CORNER");   /* the launcher's FPS counter rows */
  settings_fps_counter=counter && *counter=='1';
  if(corner && corner[0]>='0' && corner[0]<='3' && !corner[1]) settings_fps_corner=corner[0]-'0';
  char path[sizeof g_exedir+32];
  snprintf(path,sizeof path,"%sorbitals-pc-settings.ini",g_exedir);
  DWORD length=GetFullPathNameA(path,sizeof settings_path,settings_path,NULL);
  if(!length || length>=sizeof settings_path){ settings_path[0]=0; return; }
  int value=(int)GetPrivateProfileIntA("Settings","borderless",-1,settings_path);
  if(value==0 || value==1) g_want_fs=value;
  value=(int)GetPrivateProfileIntA("Settings","window_height",-1,settings_path);
  for(unsigned i=0;i<sizeof settings_window_sizes/sizeof *settings_window_sizes;i++)
    if(value==settings_window_sizes[i]) settings_saved_size=value;
  value=(int)GetPrivateProfileIntA("Settings","vsync",-1,settings_path);
  if(value==0 || value==1){
    settings_vsync=value;
    _putenv(value?"NXRT_VK_PRESENT=fifo":"NXRT_VK_PRESENT=immediate");
  }
  value=(int)GetPrivateProfileIntA("Settings","fps",-1,settings_path);
  if(value==0 || value==30 || value==60){
    settings_fps=value;
    _putenv(value==60?"SWR_PRESENT_INTERVAL=1":"SWR_PRESENT_INTERVAL=0");
    _putenv(value?"SWR_ASYNC_SUBMIT=1":"SWR_ASYNC_SUBMIT=0");
  }
  value=(int)GetPrivateProfileIntA("Settings","scene_height",-1,settings_path);
  const char* pc_profile=getenv("SWR_PC_PROFILE");
  if(pc_profile && !strcmp(pc_profile,"light")) orbitals_scene_request(0);
  else if(value==0 || value==540 || value==720 || value==900 || value==1080) orbitals_scene_request(value);
  value=(int)GetPrivateProfileIntA("Settings","upscale",-1,settings_path);
  if(settings_upscale_valid(value)) nvn_upscale_set(value);
  value=(int)GetPrivateProfileIntA("Settings","fov",-1,settings_path);
  if(value>=70 && value<=150 && !orbitals_camera_fov_from_ini()) orbitals_camera_fov(value);
  value=(int)GetPrivateProfileIntA("Settings","fps_counter",-1,settings_path);
  if(value==0 || value==1) settings_fps_counter=value;
  value=(int)GetPrivateProfileIntA("Settings","fps_counter_corner",-1,settings_path);
  if(value>=FPS_TOP_LEFT && value<=FPS_BOTTOM_RIGHT) settings_fps_corner=value;
  swr_audio_volume_set((int)GetPrivateProfileIntA("Settings","volume",-1,settings_path));
  value=(int)GetPrivateProfileIntA("Settings","keyboard",-1,settings_path);
  if(value==1 || value==2) __atomic_store_n(&g_kb_player,value,__ATOMIC_RELAXED);
  value=(int)GetPrivateProfileIntA("Settings","mouse",-1,settings_path);
  if(value==0 || value==1) g_mouse_mode=value;
  value=(int)GetPrivateProfileIntA("Settings","mouse_sensitivity",-1,settings_path);
  if(value>=10 && value<=500) InterlockedExchange(&g_mouse_sensitivity,value);
  value=(int)GetPrivateProfileIntA("Settings","menu_zoom",100,settings_path);
  settings_zoom=value>=90 && value<=130 && !(value%10)?value:100;
  value=(int)GetPrivateProfileIntA("Settings","vibration",-1,settings_path);
  if(value==0 || value==1) __atomic_store_n(&g_vibration,value,__ATOMIC_RELAXED);
}

static void settings_save(enum SettingsRow row, int value){
  char text[16];
  snprintf(text,sizeof text,"%d",value);
  if(!settings_path[0] || !WritePrivateProfileStringA("Settings",settings_keys[row],text,settings_path))
    WARN("settings panel: could not save %s\n",settings_keys[row]);
  else LOG("settings panel: saved %s=%d\n",settings_keys[row],value);
}

static int settings_cycle(const int* choices, int count, int current, int direction){
  for(int i=0;i<count;i++)
    if(current==choices[i]) return choices[(i+direction+count)%count];
  return choices[direction<0?count-1:0];
}

static int settings_enabled(enum SettingsRow row){
  if(row==SET_SIZE) return !g_fullscreen && !IsZoomed(g_hwnd);
  if(row==SET_SCENE) return orbitals_scene_available();
  if(row==SET_TV) return orbitals_display_available();
  if(row==SET_FOV) return orbitals_camera_available();
  if(row==SET_VOLUME) return !settings_audio_muted;
  if(row==SET_MOUSE_SENSITIVITY || row==SET_INVERT) return g_mouse_mode;
  if(row==SET_FPS_CORNER) return settings_fps_counter;
  if(row==SET_FPS || row==SET_VSYNC || row==SET_UPSCALE){ extern int g_gpu_nvn; return g_gpu_nvn; }
  return 1;
}

static int settings_choice_count(enum SettingsRow row){
  switch(row){
  case SET_SIZE: return sizeof settings_window_sizes/sizeof *settings_window_sizes;
  case SET_TV: return sizeof settings_tv_sizes/sizeof *settings_tv_sizes;
  case SET_SCENE: return sizeof settings_scene_sizes/sizeof *settings_scene_sizes;
  case SET_UPSCALE: return UPSCALE_COUNT;
  case SET_FPS_CORNER: return sizeof settings_corner_names/sizeof *settings_corner_names;
  default: return 0;
  }
}
static int settings_current_choice(enum SettingsRow row){
  switch(row){
  case SET_SIZE: return g_ww==g_wh*16/9?settings_size_index(settings_window_sizes,settings_choice_count(row),g_wh):-1;
  case SET_TV: return settings_tv_index(g_display_w?g_display_w:1920,g_display_h?g_display_h:1080);
  case SET_SCENE: return settings_size_index(settings_scene_sizes,settings_choice_count(row),orbitals_scene_requested());
  case SET_UPSCALE: return nvn_upscale_get();
  case SET_FPS_CORNER: return settings_fps_corner;
  default: return -1;
  }
}
static void settings_choice_label(enum SettingsRow row,int index,char* text,size_t size){
  if(row==SET_TV){
    int w=settings_tv_sizes[index][0], h=settings_tv_sizes[index][1];
    snprintf(text,size,"%d × %d   %s",w,h,settings_tv_aspect(w,h));
  }else if(row==SET_FPS_CORNER) snprintf(text,size,"%s",settings_corner_names[index]);
  else if(row==SET_UPSCALE) snprintf(text,size,"%s",settings_upscale_names[index]);
  else if(row==SET_SCENE && !index) snprintf(text,size,"Как при запуске");
  else{
    int h=row==SET_SCENE?settings_scene_sizes[index]:settings_window_sizes[index];
    snprintf(text,size,"%d × %d",h*16/9,h);
  }
}

static void settings_value(enum SettingsRow row, char* text, size_t size){
  switch(row){
  case SET_INVERT: snprintf(text,size,"%s",ww_invert_names[g_mouse_invert&3]); break;
  case SET_SLOW_AUDIO: snprintf(text,size,"%s",g_opt_audio_slowdown?"Вкл.":"Выкл."); break;
  case SET_ZOOM: snprintf(text,size,"%d%%",settings_zoom); break;
  case SET_ROW_COUNT: break;
  case SET_DISPLAY: snprintf(text,size,"%s",g_fullscreen?"На весь экран":"В окне"); break;
  case SET_SIZE: snprintf(text,size,"%d × %d",g_ww,g_wh); break;
  case SET_TV: {
    int w=g_display_w?g_display_w:1920, h=g_display_h?g_display_h:1080;
    if(!orbitals_display_available()) snprintf(text,size,"Недоступно");
    else if(w*9>h*16) snprintf(text,size,"%d × %d   %s",w,h,settings_tv_aspect(w,h));
    else snprintf(text,size,"%d × %d",w,h);
    break;
  }
  case SET_VSYNC: snprintf(text,size,"%s",settings_enabled(row)?(settings_vsync?"Вкл.":"Выкл."):"Недоступно"); break;
  case SET_FPS:
    snprintf(text,size,"%s",!settings_enabled(row)?"Недоступно":settings_fps==60?"60 FPS (тестовый)":
                            settings_fps==30?"30 FPS (асинхр.)":"30 FPS (обычный)");
    break;
  case SET_SCENE: {
    int height=orbitals_scene_requested();
    if(!orbitals_scene_available()) snprintf(text,size,"Недоступно");
    else if(!height) snprintf(text,size,"Как при запуске");
    else snprintf(text,size,"%d × %d",height*16/9,height);
    break;
  }
  case SET_FOV:
    if(!orbitals_camera_available()) snprintf(text,size,"Недоступно");
    else snprintf(text,size,"%d%%",orbitals_camera_fov_get());
    break;
  case SET_UPSCALE:
    snprintf(text,size,"%s",settings_enabled(row)?settings_upscale_names[nvn_upscale_get()]:"Недоступно");
    break;
  case SET_FPS_COUNTER: snprintf(text,size,"%s",settings_fps_counter?"Вкл.":"Выкл."); break;
  case SET_FPS_CORNER: snprintf(text,size,"%s",settings_corner_names[settings_fps_corner&3]); break;
  case SET_VOLUME:
    if(settings_audio_muted) snprintf(text,size,"Звук отключён");
    else snprintf(text,size,"%d%%",swr_audio_volume());
    break;
  case SET_KEYBOARD: snprintf(text,size,"Игрок %d",__atomic_load_n(&g_kb_player,__ATOMIC_RELAXED)); break;
  case SET_MOUSE: if(g_mouse_mode)snprintf(text,size,"Мышь и клавиши");else control_row(2,text,size); break;
  case SET_MOUSE_SENSITIVITY: snprintf(text,size,"%ld%%",g_mouse_sensitivity); break;
  case SET_VIBRATION: snprintf(text,size,"%s",__atomic_load_n(&g_vibration,__ATOMIC_RELAXED)?"Вкл.":"Выкл."); break;
  }
}

static void settings_display_finish(int keep){
  if(!settings_display.deadline) return;
  settings_display.deadline=0;
  KillTimer(settings_window,SETTINGS_REVERT_TIMER);
  if(settings_display.row==SET_TV){
    if(!keep) orbitals_display_request(settings_display.previous_tv_width,settings_display.previous_tv_height);
  }else if(keep) settings_save(settings_display.row,settings_display.value);
  else{
    if(g_fullscreen!=settings_display.previous_fullscreen){
      if(g_fullscreen) ShowCursor(FALSE);
      set_fullscreen(settings_display.previous_fullscreen);
      if(g_fullscreen) ShowCursor(TRUE);
    }
    if(!g_fullscreen){
      RECT r=settings_display.previous_rect;
      g_requested_outer_w=r.right-r.left;
      g_requested_outer_h=r.bottom-r.top;
      SetWindowPos(g_hwnd,NULL,r.left,r.top,g_requested_outer_w,g_requested_outer_h,SWP_NOZORDER|SWP_NOACTIVATE);
    }
  }
  InvalidateRect(settings_window,NULL,FALSE);
}

static void settings_preview_display(enum SettingsRow row,int value){
  if(row==SET_TV){
    settings_display.previous_tv_width=g_display_w?g_display_w:1920;
    settings_display.previous_tv_height=g_display_h?g_display_h:1080;
    orbitals_display_request(settings_tv_sizes[value][0],settings_tv_sizes[value][1]);
  }else{
    if(!GetWindowRect(g_hwnd,&settings_display.previous_rect)) return;
    settings_display.previous_fullscreen=g_fullscreen;
    if(row==SET_DISPLAY){
      if(g_fullscreen) ShowCursor(FALSE);
      set_fullscreen(value);
      if(g_fullscreen) ShowCursor(TRUE);
    }else{
      RECT rect={0,0,value*16/9,value};
      adjust_client_rect(&rect,(DWORD)GetWindowLongA(g_hwnd,GWL_STYLE));
      g_requested_outer_w=rect.right-rect.left;
      g_requested_outer_h=rect.bottom-rect.top;
      if(!SetWindowPos(g_hwnd,NULL,0,0,g_requested_outer_w,g_requested_outer_h,SWP_NOMOVE|SWP_NOZORDER|SWP_NOACTIVATE)) return;
    }
  }
  settings_display.row=row;
  settings_display.value=value;
  settings_display.deadline=GetTickCount64()+SETTINGS_PREVIEW_SECONDS*1000ull;
  if(!SetTimer(settings_window,SETTINGS_REVERT_TIMER,250,NULL)) settings_display_finish(0);
}

static void settings_apply_choice(enum SettingsRow row,int index){
  settings_choice=-1;
  if(settings_enabled(row) && index!=settings_current_choice(row)){
    switch(row){
    case SET_SIZE: settings_preview_display(row,settings_window_sizes[index]); break;
    case SET_TV: settings_preview_display(row,index); break;
    case SET_SCENE:
      orbitals_scene_request(settings_scene_sizes[index]);
      settings_save(row,settings_scene_sizes[index]);
      break;
    case SET_UPSCALE:
      nvn_upscale_set(index);
      settings_save(row,index);
      break;
    case SET_FPS_CORNER:
      settings_fps_corner=index;
      fps_counter_apply();
      settings_save(row,index);
      break;
    default: break;
    }
  }
  InvalidateRect(settings_window,NULL,FALSE);
}
static void settings_open_choices(void){
  int index=settings_current_choice(settings_row);
  settings_choice=index<0?0:index;
  InvalidateRect(settings_window,NULL,FALSE);
}

static void settings_change(enum SettingsRow row, int direction){
  if(!settings_enabled(row) || settings_display.deadline) return;
  int count=settings_choice_count(row);
  if(count){
    int current=settings_current_choice(row);
    settings_apply_choice(row,current<0?(direction>0?0:count-1):(current+direction+count)%count);
    return;
  }
  if(row==SET_DISPLAY){
    settings_preview_display(row,!g_fullscreen);
    InvalidateRect(settings_window,NULL,FALSE);
    return;
  }
  int value;
  switch(row){
  case SET_INVERT: {
    extern void ini_set(const char*,const char*);
    char digit[2];
    value=(g_mouse_invert+direction+4)&3;
    InterlockedExchange(&g_mouse_invert,value);
    digit[0]=(char)('0'+value); digit[1]=0;
    ini_set("mouse_invert",digit);
    InvalidateRect(settings_window,NULL,FALSE);
    return;
  }
  case SET_SLOW_AUDIO: {
    extern void ini_set(const char*,const char*);
    g_opt_audio_slowdown=!g_opt_audio_slowdown;
    ini_set("audio_slowdown",g_opt_audio_slowdown?"1":"0");
    InvalidateRect(settings_window,NULL,FALSE);
    return;
  }
  case SET_ZOOM:
    value=settings_zoom+direction*10;
    if(value<90)value=90;
    if(value>130)value=130;
    settings_zoom=value;
    settings_position();
    break;
  case SET_VSYNC: value=settings_vsync=!settings_vsync; nvn_vsync_set(value); break;
  case SET_FPS:
    value=settings_fps=settings_cycle(settings_frame_rates,3,settings_fps,direction);
    break;
  case SET_FOV:
    value=orbitals_camera_fov_get()+direction*5;
    orbitals_camera_fov(value);
    value=orbitals_camera_fov_get();
    break;
  case SET_FPS_COUNTER: value=settings_fps_counter=!settings_fps_counter; fps_counter_apply(); break;
  case SET_VOLUME:
    value=swr_audio_volume()+direction*5;
    if(value<0) value=0;
    if(value>100) value=100;
    swr_audio_volume_set(value);
    break;
  case SET_KEYBOARD: value=3-__atomic_load_n(&g_kb_player,__ATOMIC_RELAXED); __atomic_store_n(&g_kb_player,value,__ATOMIC_RELAXED); break;
  case SET_MOUSE: value=!g_mouse_mode; g_mouse_mode=value; break;
  case SET_MOUSE_SENSITIVITY:
    value=g_mouse_sensitivity+direction*10;
    if(value<10) value=10;
    if(value>500) value=500;
    InterlockedExchange(&g_mouse_sensitivity,value);
    break;
  case SET_VIBRATION:
    value=!__atomic_load_n(&g_vibration,__ATOMIC_RELAXED);
    __atomic_store_n(&g_vibration,value,__ATOMIC_RELAXED);
    break;
  default: return;
  }
  settings_save(row,value);
  InvalidateRect(settings_window,NULL,FALSE);
}

#include "atelier_panel.inc"

static int settings_controller(const WinGamepad* devices, const u64* scripted, int focused){
  enum { EAST=1<<0, SOUTH=1<<1, L=1<<6, R=1<<7, PLUS=1<<10, LEFT=1<<12, UP=1<<13, RIGHT=1<<14, DOWN=1<<15 };
  static const struct { unsigned button; WPARAM key; } commands[]={
    {EAST,VK_ESCAPE},{L,VK_PRIOR},{R,VK_NEXT},{LEFT,VK_LEFT},{UP,VK_UP},{RIGHT,VK_RIGHT},{DOWN,VK_DOWN},{SOUTH,VK_RETURN}
  };
  static unsigned held[WIN_GAMEPAD_SLOTS];
  static int drain;
  int open=settings_open(), consume=open;
  for(int i=0;i<WIN_GAMEPAD_SLOTS;i++){
    const PadState* pad=&devices[i].pad;
    unsigned buttons=(pad->buttons|scripted[i])&0xffff, chord=L|R|PLUS;
    if(pad->lx<-16000) buttons|=LEFT;
    if(pad->lx>16000) buttons|=RIGHT;
    if(pad->ly<-16000) buttons|=DOWN;
    if(pad->ly>16000) buttons|=UP;
    unsigned rising=buttons&~held[i], old=held[i];
    held[i]=buttons;
    if(!focused && !scripted[i]) continue;   /* a test script's buttons (--script_file) reach the panel without focus; real pads only with it */
    if(!open && !consume && (buttons&chord)==chord && (old&chord)!=chord){
      PostMessageA(g_hwnd,SETTINGS_MESSAGE,0,devices[i].kind?devices[i].kind:WIN_PAD_GENERIC);
      consume=1;
    }else if(open){
      for(unsigned j=0;j<sizeof commands/sizeof *commands;j++){
        if(rising&commands[j].button){ PostMessageA(g_hwnd,SETTINGS_MESSAGE,commands[j].key,devices[i].kind?devices[i].kind:WIN_PAD_GENERIC); break; }
      }
    }
  }
  if(consume) drain=1;
  else if(drain && !(held[0]|held[1])) drain=0;
  return consume || drain;
}

static void fps_counter_apply(void){
  nvn_fps_counter_set(settings_fps_counter,settings_fps_corner);
}
