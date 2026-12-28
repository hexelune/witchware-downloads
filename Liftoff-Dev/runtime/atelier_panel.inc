/* Orbitals PC Recomp. GNU AGPL v3.0 with the additional terms of NOTICE.txt.
   Hex3lune's WitchWare. Shared F1 proportions, art, palette and tab masks.
   Render into a physical-size DIB. Only the pixel-art sky is scaled as a bitmap. */
#include <stdint.h>
#include <wchar.h>
#define WW_COUNT(a) ((int)(sizeof(a)/sizeof((a)[0])))
enum { WW_SCREEN, WW_EFFECTS, WW_CONTROLS, WW_SOUND, WW_HOTKEYS, WW_BINDINGS, WW_PAGES };
enum { WW_SIDE, WW_TAB, WW_ROW, WW_PICK, WW_SLIDER, WW_LIST, WW_BACK, WW_SAVE, WW_CANCEL };
static const char *const ww_titles[]={"Графика","Управление","Звук","Справка"};
static const int ww_sections[]={0,0,1,2,3,3};
static const int ww_home[]={WW_SCREEN,WW_CONTROLS,WW_SOUND,WW_HOTKEYS};
static const char *const ww_pages[]={"Экран","Эффекты","Управление","Звук","Сочетания","Раскладка"};
static const int ww_rows[][10]={
  {SET_DISPLAY,SET_SIZE,SET_TV,SET_FPS,SET_VSYNC,SET_FPS_COUNTER,SET_FPS_CORNER,SET_ZOOM,-1},
  {SET_SCENE,SET_UPSCALE,SET_FOV,-1},
  {SET_KEYBOARD,SET_MOUSE,SET_MOUSE_SENSITIVITY,SET_INVERT,SET_VIBRATION,-1},
  {SET_VOLUME,SET_SLOW_AUDIO,-1},{-1},{-1}
};
static const unsigned short ww_icons[][11]={
  {0x180,0x180,0x7ff,0x180,0x00c,0x7ff,0x00c,0x0c0,0x7ff,0x0c0,0x000},
  {0x000,0x000,0x3fe,0x401,0x50d,0x781,0x531,0x401,0x38e,0x000,0x000},
  {0x020,0x068,0x0a4,0x724,0x522,0x52a,0x522,0x724,0x0a4,0x068,0x020},
  {0x1f0,0x318,0x60c,0x00c,0x018,0x030,0x060,0x060,0x000,0x060,0x060}
};
static const COLORREF ink=RGB(21,17,36),cream=RGB(255,243,229),lilac=RGB(200,173,255),
  pink=RGB(255,96,158),blush=RGB(255,152,194),gold=RGB(255,220,148),
  panel=RGB(30,24,47),plum=RGB(42,35,62),edge=RGB(73,57,87),muted=RGB(188,178,206);
typedef struct {int x,y,w,h,kind,item,value;} WWHit;
typedef struct {HDC dc; int w,h; double fit,z; HFONT fonts[5];} WWCanvas;
static WWHit ww_hits[116];
static int ww_hit_count, ww_hover=-1, ww_drag=-1, ww_focus=0,ww_last[WW_PAGES];
static int ww_art_state;
static WinPadKind ww_device=WIN_PAD_KEYBOARD;
static unsigned char *ww_picture;
static void settings_key(WPARAM key);
static void settings_close(void);
static void settings_input_device(WinPadKind kind){
  if(ww_device!=kind){ww_device=kind;if(settings_window)InvalidateRect(settings_window,NULL,FALSE);}
}
static int ww_max(int a,int b){return a>b?a:b;}
static int ww_min(int a,int b){return a<b?a:b;}
static int ww_round(double v){return (int)(v+.5);}
static int ww_rows_count(void){
  int i=0;
  while(ww_rows[settings_tab][i]>=0)++i;
  return i;
}
static void ww_focus_row(int row){
  for(int i=0;i<ww_rows_count();++i)if(ww_rows[settings_tab][i]==row){
    ww_last[settings_tab]=i;
    settings_row=row;
    return;
  }
}
static void settings_select_tab(int tab){
  settings_tab=(tab+WW_PAGES)%WW_PAGES;
  settings_row=ww_rows_count()?ww_rows[settings_tab][ww_last[settings_tab]]:SET_DISPLAY;
  ww_focus=0; ww_hover=-1;
  settings_choice=ww_drag=-1;
  if(settings_window)InvalidateRect(settings_window,NULL,FALSE);
}
static void settings_position(void){
  if(!settings_window)return;
  RECT r;
  if(!GetClientRect(g_hwnd,&r)||r.right<=0||r.bottom<=0)return;
  double s=fmin(r.bottom/1080.0,r.right/1720.0);
  int w=ww_max(1,ww_round((1620+2.5*(settings_zoom-100))*s));
  int h=ww_max(1,ww_round(1004*s));
  SetWindowPos(settings_window,HWND_TOP,(r.right-w)/2,(r.bottom-h)/2,w,h,SWP_NOACTIVATE);
  InvalidateRect(settings_window,NULL,FALSE);
}
static void ww_load_picture(void){
  if(ww_art_state)return;
  ww_art_state=-1;
  wchar_t file[32768];
  DWORD n=GetEnvironmentVariableW(L"WITCHWARE_ORBITALS_ART",file,WW_COUNT(file));
  if(!n || n>=WW_COUNT(file)){
    n=GetModuleFileNameW(NULL,file,WW_COUNT(file));
    if(!n || n>=WW_COUNT(file)-64)return;
    wchar_t *tail=wcsrchr(file,'\\');
    if(!tail)return;
    wcscpy(tail,L"\\..\\..\\..\\OrbTools\\art\\atelier.bgra");
  }
  const char *theme=getenv("WITCHWARE_ORBITALS_THEME");
  int frame=theme?atoi(theme):0;
  if(frame<0||frame>14)frame=0;
  FILE *fp=_wfopen(file,L"rb");
  if(!fp)return;
  const size_t bytes=394*518*4;
  if(!fseek(fp,0,SEEK_END) && ftell(fp)==(long)(15*bytes) && !fseek(fp,(long)(frame*bytes),SEEK_SET)){
    unsigned char *image=malloc(bytes);
    if(image && fread(image,1,bytes,fp)==bytes){ww_picture=image;ww_art_state=1;}else free(image);
  }
  fclose(fp);
}
/* All interactive geometry uses the same design units as the draw calls. */
static int ww_px(const WWCanvas *c,int n){return ww_round(c->fit*n);}
static int ww_on(int kind,int item,int value){
  if(ww_hover<0 || ww_hover>=ww_hit_count)return 0;
  const WWHit *h=&ww_hits[ww_hover];
  return h->kind==kind && h->item==item && h->value==value;
}
static void ww_hit(int x,int y,int w,int h,int kind,int item,int value){
  if(ww_hit_count<WW_COUNT(ww_hits))ww_hits[ww_hit_count++]=(WWHit){x,y,w,h,kind,item,value};
}
static int ww_hit_at(HWND window,LPARAM coords){
  RECT r;
  if(!GetClientRect(window,&r)||!r.right||!r.bottom)return -1;
  int x=MulDiv(GET_X_LPARAM(coords),1004,r.bottom),y=MulDiv(GET_Y_LPARAM(coords),1004,r.bottom);
  for(int i=ww_hit_count-1;i>=0;i--){
    WWHit h=ww_hits[i];
    if(x>=h.x && x<h.x+h.w && y>=h.y && y<h.y+h.h)return i;
  }
  return -1;
}
static void ww_rect(WWCanvas *c,int x,int y,int w,int h,COLORREF color){
  RECT r={ww_px(c,x),ww_px(c,y),ww_px(c,x+w),ww_px(c,y+h)};
  if(r.right<=r.left)r.right=r.left+1;
  if(r.bottom<=r.top)r.bottom=r.top+1;
  SetDCBrushColor(c->dc,color);FillRect(c->dc,&r,(HBRUSH)GetStockObject(DC_BRUSH));
}
static void ww_tile(WWCanvas*c,int x,int y,int w,int h,COLORREF fill){
  int p=ww_min(ww_max(1,ww_round(2*c->z)),ww_min(h,w)/8);
  if(p<1){ww_rect(c,x,y,w,h,fill);return;}
  ww_rect(c,x+3*p,y,w-6*p,p,fill);
  ww_rect(c,x+p,y+p,w-2*p,2*p,fill);
  ww_rect(c,x,y+3*p,w,h-6*p,fill);
  ww_rect(c,x+p,y+h-3*p,w-2*p,2*p,fill);
  ww_rect(c,x+3*p,y+h-p,w-6*p,p,fill);
}
static void ww_box(WWCanvas*c,int x,int y,int w,int h,COLORREF bg,COLORREF line){
  ww_tile(c,x,y,w,h,line);
  int p=c->fit<.8?2:1;
  ww_tile(c,x+p,y+p,w-2*p,h-2*p,bg);
}
static void ww_spark(WWCanvas*c,int x,int y,COLORREF fill){
  ww_rect(c,x-2,y-9,4,18,fill);ww_rect(c,x-4,y-5,8,10,fill);ww_rect(c,x-7,y-2,14,4,fill);
}
static void ww_icon(WWCanvas*c,int icon,int x,int y,COLORREF color){
  int p=ww_max(1,ww_px(c,2)), x0=ww_px(c,x)-11*p/2,y0=ww_px(c,y)-11*p/2;
  SetDCBrushColor(c->dc,color);
  for(int j=0;j<11;j++)for(int i=0;i<11;i++)if(ww_icons[icon][j]&(1<<(10-i))){
    RECT r={x0+i*p,y0+j*p,x0+(i+1)*p,y0+(j+1)*p};
    FillRect(c->dc,&r,(HBRUSH)GetStockObject(DC_BRUSH));
  }
}
enum {WW_TITLE,WW_HEAD,WW_BODY,WW_SMALL,WW_LABEL};
static HFONT ww_font(int n,int px){
  return CreateFontW(-px,0,0,0,FW_NORMAL,0,0,0,DEFAULT_CHARSET,OUT_DEFAULT_PRECIS,
    CLIP_DEFAULT_PRECIS,ANTIALIASED_QUALITY,DEFAULT_PITCH,n==WW_SMALL?L"Segoe UI":L"Segoe UI Semibold");
}
static int ww_text_width(WWCanvas*c,int n,const char *label){
  wchar_t s[512];SIZE sz={0};
  int len=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,label,-1,s,WW_COUNT(s));
  if(len<=1)return 0;
  SelectObject(c->dc,c->fonts[n]);GetTextExtentPoint32W(c->dc,s,len-1,&sz);
  return (int)ceil(sz.cx/c->fit);
}
static void ww_text(WWCanvas*c,int n,int x,int y,int w,int h,const char *label,UINT align,COLORREF color){
  wchar_t s[512];SIZE sz={0};
  int len=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,label,-1,s,WW_COUNT(s));
  if(len<=1 || w<1 || h<1)return;
  RECT r={ww_px(c,x),ww_px(c,y),ww_px(c,x+w),ww_px(c,y+h)};
  const int width=r.right-r.left, height=r.bottom-r.top;
  HFONT fitted=NULL;
  SelectObject(c->dc,c->fonts[n]);
  GetTextExtentPoint32W(c->dc,s,len-1,&sz);
  if(sz.cx>width || sz.cy>height){
    LOGFONTW spec;
    GetObjectW(c->fonts[n],sizeof spec,&spec);
    int target=ww_max(7,(int)(-spec.lfHeight*fmin((double)width/sz.cx,(double)height/sz.cy)));
    while(target>=7){
      fitted=ww_font(n,target--);
      if(!fitted)break;
      SelectObject(c->dc,fitted);
      GetTextExtentPoint32W(c->dc,s,len-1,&sz);
      if((sz.cx<=width && sz.cy<=height)||target<7)break;
      SelectObject(c->dc,c->fonts[n]);DeleteObject(fitted);fitted=NULL;
    }
  }
#ifdef WITCHWARE_LAYOUT_TEST
  ww_check_text(c,label,&r,&sz);
#endif
  SetTextColor(c->dc,color);
  DrawTextW(c->dc,s,len-1,&r,DT_SINGLELINE|DT_VCENTER|DT_NOPREFIX|DT_END_ELLIPSIS|align);
  if(fitted){SelectObject(c->dc,c->fonts[n]);DeleteObject(fitted);}
}
static void ww_chip(WWCanvas*c,int x,int y,int w,int h,const char *label,int chosen,int kind,int item,int value){
  ww_hit(x,y,w,h,kind,item,value);
  int hot=ww_on(kind,item,value);
  if(chosen)ww_tile(c,x,y,w,h,hot?blush:pink);
  else if(kind==WW_PICK)ww_tile(c,x,y,w,h,hot?edge:ink);
  else ww_box(c,x,y,w,h,plum,hot?lilac:edge);
  ww_text(c,WW_LABEL,x+8,y,w-16,h,label,DT_CENTER,chosen?ink:cream);
}
static int ww_caps(WWCanvas*c,int x,int cy,const char *name,int align){
  int w=ww_max(37,ww_text_width(c,WW_LABEL,name)+24);
  if(align==DT_RIGHT)x-=w;
  ww_box(c,x,cy-17,w,34,plum,edge);
  ww_text(c,WW_LABEL,x+6,cy-17,w-12,34,name,DT_CENTER,cream);
  return w;
}
static void ww_rules(WWCanvas*c,int x,int y,int w,const char* label){
  int width=ww_min(w-80,ww_text_width(c,WW_LABEL,label)+8);
  ww_spark(c,x+12,y+17,gold);
  ww_text(c,WW_LABEL,x+30,y,width,34,label,DT_LEFT,lilac);
  ww_rect(c,x+width+43,y+17,w-width-43,1,edge);
}
static void ww_sky(WWCanvas*c){
  ww_load_picture();
  if(ww_picture){
    BITMAPINFO b={0};b.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);
    b.bmiHeader.biWidth=394;b.bmiHeader.biHeight=-518;b.bmiHeader.biPlanes=1;
    b.bmiHeader.biBitCount=32;b.bmiHeader.biCompression=BI_RGB;
    SetStretchBltMode(c->dc,COLORONCOLOR);
    StretchDIBits(c->dc,0,0,ww_px(c,394),ww_px(c,518),0,0,394,518,ww_picture,&b,DIB_RGB_COLORS,SRCCOPY);
  }else{
    ww_spark(c,197,174,gold);
    ww_text(c,WW_HEAD,24,201,346,45,"HEX3LUNE’S WitchWare",DT_CENTER,lilac);
    ww_text(c,WW_TITLE,24,248,346,52,"ORBITALS",DT_CENTER,cream);
  }
}
static void ww_layout(WWCanvas*c){
  ww_rect(c,0,0,c->w,1004,panel);
  ww_rect(c,394,0,c->w-394,948,ink);
  ww_sky(c);
  ww_rect(c,394,0,1,948,edge);
  ww_rect(c,0,948,c->w,1,edge);
  const int section=ww_sections[settings_tab];
  for(int i=0;i<4;i++){
    int y=536+58*i,active=i==section,hot;
    ww_hit(18,y,358,51,WW_SIDE,i,0);
    hot=ww_on(WW_SIDE,i,0);
    ww_tile(c,18,y+3,358,51,active?RGB(159,47,105):edge);
    if(active)ww_tile(c,18,y,358,51,hot?blush:pink);
    else ww_box(c,18,y,358,51,plum,hot?lilac:edge);
    ww_icon(c,i,46,y+26,active?ink:lilac);
    ww_text(c,WW_BODY,72,y,288,51,ww_titles[i],DT_LEFT,active?ink:cream);
  }
  const int pad=ww_device!=WIN_PAD_KEYBOARD && ww_device!=WIN_PAD_NONE;
  int ps=ww_device==WIN_PAD_DUALSHOCK || ww_device==WIN_PAD_DUALSENSE, nin=ww_device==WIN_PAD_NINTENDO;
  ww_rect(c,30,797,334,1,edge);
  ww_chip(c,18,825,358,55,"Вернуться в игру",0,WW_BACK,0,0);
  ww_text(c,WW_SMALL,18,890,358,46,"SwitchRecomp by MZ Labs",DT_CENTER,muted);
  int x=32;
  if(!pad)x+=ww_caps(c,x,976,"1–4",DT_LEFT)+8;
  x+=ww_caps(c,x,976,pad?(ps?"L1 / R1":nin?"L / R":"LB / RB"):"TAB",DT_LEFT)+10;
  ww_text(c,WW_LABEL,x,955,132,42,"Разделы",DT_LEFT,cream);
  int right=c->w-32;
  const char* close=settings_choice>=0?"Назад":"Закрыть";
  int labelw=ww_text_width(c,WW_LABEL,close)+4;
  right-=labelw;
  ww_text(c,WW_LABEL,right,955,labelw,42,close,DT_RIGHT,cream);
  right-=10+ww_caps(c,right-10,976,pad?(ps?"○":nin?"A":"B"):"ESC",DT_RIGHT);
  ww_hit(right-9,950,c->w-right-14,51,WW_BACK,0,0);
  if(pad){
    int len=ww_text_width(c,WW_LABEL,"Выбрать")+4;
    ww_text(c,WW_LABEL,right-32-len,955,len,42,"Выбрать",DT_RIGHT,cream);
    ww_caps(c,right-42-len,976,ps?"×":nin?"B":"A",DT_RIGHT);
  }
  ww_text(c,WW_TITLE,426,24,c->w-458,64,ww_titles[section],DT_LEFT,cream);
  if(section==0 || section==3){
    int page=ww_home[section];
    for(int i=0;i<2;++i){
      int w=ww_max(154,ww_round(156*c->z));
      ww_chip(c,426+i*(w+12),108,w,51,ww_pages[page+i],settings_tab==page+i,WW_TAB,page+i,0);
    }
  }
}
static const char* ww_context(enum SettingsRow row){
  if(row==SET_SIZE && !settings_enabled(row))return "Верните окну обычный размер или выйдите из полноэкранного режима.";
  if(row==SET_FPS_CORNER && !settings_fps_counter)return "Включите счётчик FPS, чтобы выбрать его положение.";
  if((row==SET_MOUSE_SENSITIVITY || row==SET_INVERT) && !g_mouse_mode)return "Выберите мышь для управления правым стиком.";
  if(row==SET_VOLUME && settings_audio_muted)return "При запуске игры звук был отключён.";
  if(row==SET_MOUSE_SENSITIVITY)return "Стрелки меняют чувствительность. Клавиша R возвращает значение 100 %.";
  return settings_details[row];
}
static int ww_options(int row,const char** names,int* current){
  static const char *const toggles[]={"Выкл.","Вкл."};
  static const char *const display[]={"Окно","Окно без рамки"};
  static const char *const fps[]={"30","30 · Асинхр.","60 · Тест"};
  static const char *const players[]={"Игрок 1","Игрок 2"};
  static const char *const mouse[]={"Клавиши","Мышь и клавиши"};
  static const char *const scene[]={"При запуске","540p","720p","900p","1080p"};
  static const char *const size[]={"540p","720p","900p","1080p"};
  static const char *const corners[]={"Вверху слева","Вверху справа","Внизу слева","Внизу справа"};
  const char *const *items=toggles;
  int count=2;
  switch(row){
    case SET_VSYNC:*current=settings_vsync;break;
    case SET_FPS_COUNTER:*current=settings_fps_counter;break;
    case SET_VIBRATION:*current=__atomic_load_n(&g_vibration,__ATOMIC_RELAXED);break;
    case SET_SLOW_AUDIO:*current=!!g_opt_audio_slowdown;break;
    case SET_DISPLAY:items=display;*current=!!g_fullscreen;break;
    case SET_MOUSE:items=mouse;*current=!!g_mouse_mode;break;
    case SET_KEYBOARD:items=players;*current=__atomic_load_n(&g_kb_player,__ATOMIC_RELAXED)-1;break;
    case SET_FPS:items=fps;count=3;*current=settings_fps==60?2:settings_fps==30?1:0;break;
    case SET_UPSCALE:items=settings_upscale_names;count=UPSCALE_COUNT;*current=nvn_upscale_get();break;
    case SET_SIZE:items=size;count=WW_COUNT(size);*current=settings_current_choice(row);break;
    case SET_SCENE:items=scene;count=WW_COUNT(scene);*current=settings_current_choice(row);break;
    case SET_FPS_CORNER:items=corners;count=4;*current=settings_fps_corner;break;
    case SET_INVERT:items=ww_invert_names;count=4;*current=(int)g_mouse_invert&3;break;
    default:return 0;
  }
  for(int i=0;i<count;i++)names[i]=items[i];
  return count;
}
static int ww_slider(int row,int* minval,int* maxval,int* step){
  switch(row){
    case SET_MOUSE_SENSITIVITY:*minval=10;*maxval=500;*step=10;return g_mouse_sensitivity;
    case SET_FOV:*minval=70;*maxval=150;*step=5;return orbitals_camera_fov_get();
    case SET_VOLUME:*minval=0;*maxval=100;*step=5;return swr_audio_volume();
    case SET_ZOOM:*minval=90;*maxval=130;*step=10;return settings_zoom;
    default:return -1;
  }
}
static void ww_line(WWCanvas*c,int x,int y,int w,int h,int row){
  int available=settings_enabled(row), chosen=(settings_row==row), hot=0;
  ww_hit(x+2,y,w-4,h,WW_ROW,row,0);
  if(ww_hover>=0 && ww_hover<ww_hit_count){
    WWHit hit=ww_hits[ww_hover];hot=hit.kind==WW_ROW && hit.item==row;
  }
  if(chosen && (ww_focus || hot)){
    ww_tile(c,x+3,y+3,w-6,h-6,plum);
    ww_rect(c,x+3,y+10,4,h-20,available?pink:edge);
  }
  char value[192]={0};
  settings_value(row,value,sizeof(value));
  int label=ww_max(296,ww_text_width(c,WW_BODY,settings_names[row])+38);
  int cy=y+h/2;
  ww_text(c,WW_BODY,x+20,y,label-32,h,settings_names[row],DT_LEFT,available?cream:muted);
  int current=0; const char *names[8]; int count=ww_options(row,names,&current);
  int left=x+label,right=x+w-16,space=right-left;
  int low=0,high=0,step=0,slide=ww_slider(row,&low,&high,&step);
  if(!available){
    ww_text(c,WW_SMALL,left,y,space-12,h,value,DT_RIGHT,muted);
  }else if(slide>=0){
    int length=space-122,b=left+22,filled=ww_max(0,ww_min(length,MulDiv(slide-low,length,high-low)));
    ww_rect(c,b,cy-3,length,7,edge);
    if(filled)ww_rect(c,b,cy-3,filled,7,pink);
    ww_tile(c,b+filled-9,cy-12,18,25,cream);
    ww_rect(c,b+filled-1,cy-6,3,13,ink);
    ww_text(c,WW_BODY,b+length+12,y,76,h,value,DT_RIGHT,cream);
    ww_hit(b-10,y+6,length+20,h-12,WW_SLIDER,row,0);
  }else if(!count || (row==SET_SIZE && current<0)){
    char link[212];snprintf(link,sizeof link,"%s     ›",value);
    int tw=ww_min(space,ww_max(260,ww_text_width(c,WW_LABEL,link)+38));
    ww_chip(c,right-tw,cy-21,tw,42,link,0,WW_ROW,row,1);
  }else{
    int widths[8],total=0;
    for(int i=0;i<count;i++){widths[i]=ww_max(78,ww_text_width(c,WW_LABEL,names[i])+35);total+=widths[i];}
    int usable=ww_min(space-2*(count-1)-8,total);
    int pos=right-usable-2*(count-1)-4,orig=pos;
    int ch=ww_min(h-12,ww_round(38*c->z));
    ww_box(c,pos-4,cy-ch/2-4,right-pos+4,ch+8,ink,edge);
    int accum=0;
    for(int i=0;i<count;i++){
      accum+=widths[i];
      int end=orig+MulDiv(usable,accum,total)+2*i;
      ww_chip(c,pos,cy-ch/2,end-pos,ch,names[i],current==i,WW_PICK,row,i);
      pos=end+2;
    }
  }
}
static void ww_help(WWCanvas*c,int x,int y,int w){
  static const char *const keys[]={"F1","F2","F3","F4","F7","F8","F11","Alt + F4"};
  static const char *const effects[]={"Открыть или закрыть меню WitchWare","Захватить или отпустить мышь","Сделать снимок экрана",
    "Переключить ограничитель FPS","Начать или остановить запись видео","Сохранить кадр в полном разрешении","Сменить режим экрана","Выйти из игры"};
  static const char *const buttons[]={"Крестовина","Левый стик","Правый стик","A    B    X    Y","L    R    ZL    ZR","+    −","L3    R3","Дополнительно для A и B"};
  const int shortcuts=settings_tab==WW_HOTKEYS,row=ww_min(72,ww_round(60*c->z)),h=8*row;
  ww_box(c,x,y,w,h,panel,edge);
  for(int i=0;i<8;i++){
    int top=y+i*row,cy=top+row/2;
    if(i)ww_rect(c,x+20,top,w-40,1,RGB(49,40,67));
    if(shortcuts){
      ww_text(c,WW_BODY,x+20,top,w-285,row,effects[i],DT_LEFT,cream);
      ww_caps(c,x+w-20,cy,keys[i],DT_RIGHT);
    }else{
      ww_text(c,WW_BODY,x+20,top,375,row,buttons[i],DT_LEFT,cream);
      int pos=x+w-20;
      for(int j=(i<5?4:2)-1;j>=0;j--){
        char key[32];key_caption(key,sizeof key,bindings[atelier_order[i][j]]);
        pos-=ww_caps(c,pos,cy,key,DT_RIGHT)+9;
      }
    }
  }
  y+=h+24;
  if(shortcuts){
    ww_rules(c,x,y,w,"Геймпад");y+=41;
    const int ps=ww_device==WIN_PAD_DUALSHOCK || ww_device==WIN_PAD_DUALSENSE;
    const char* combination=ps?"L1  +  R1  +  OPTIONS":ww_device==WIN_PAD_NINTENDO?"L  +  R  +  Плюс":"LB  +  RB  +  Menu";
    int size=ww_caps(c,x+2,y+22,combination,DT_LEFT);
    ww_text(c,WW_BODY,x+24+size,y,w-size-30,44,"Открыть настройки во время игры",DT_LEFT,cream);
    ww_text(c,WW_SMALL,x+2,y+48,w-6,43,"Бамперы листают страницы. Стик и крестовина меняют выбор.",DT_LEFT,muted);
  }else{
    ww_rules(c,x,y,w,"Мышь");y+=40;
    static const char *const mouse[]={"ЛКМ","ПКМ","СКМ","М4","М5"};
    static const char *const pad[]={"—","A","B","X","Y","L3","R3","L","R","ZL","ZR","+","−","←","↑","→","↓"};
    int xx=x;
    for(int i=0;i<5;i++){
      xx+=ww_caps(c,xx,y+19,mouse[i],DT_LEFT)+8;
      const unsigned id=bindings[26+i];
      ww_text(c,WW_BODY,xx,y,66,38,pad[id<WW_COUNT(pad)?id:0],DT_LEFT,cream);
      xx+=92;
    }
    ww_text(c,WW_SMALL,x+2,y+42,w-8,43,"Направления указаны в порядке ↑ ← ↓ →. Изменить назначения можно в лаунчере по F9.",DT_LEFT,muted);
  }
}
static void ww_content(WWCanvas*c){
  const int x=426,w=c->w-458;
  int y=185;
  if(settings_tab>=WW_HOTKEYS){ww_help(c,x,y,w);return;}
  if(settings_tab==WW_CONTROLS || settings_tab==WW_SOUND)y=103;
  int count=ww_rows_count();
  int h=ww_max(56,ww_round(60*c->z));
  int item=0;
  while(item<count){
    const char *group=NULL;int end=count;
    if(settings_tab==WW_CONTROLS){
      if(item==0){group="Игроки";end=1;}
      else if(item==1){group="Мышь";end=4;}
      else group="Геймпад";
    }else if(settings_tab==WW_SCREEN){
      if(item==0)end=7;
      else group="Меню";
    }else if(settings_tab==WW_SOUND)group="Звук в игре";
    if(group){ww_rules(c,x,y,w,group);y+=43;}
    ww_box(c,x,y,w,h*(end-item),panel,edge);
    for(int i=item;i<end;i++){
      if(i!=item)ww_rect(c,x+20,y,w-40,1,RGB(49,40,67));
      ww_line(c,x,y,w,h,ww_rows[settings_tab][i]);
      y+=h;
    }
    item=end;y+=20;
  }
  if(y<=856){
    ww_rules(c,x,y,w,settings_names[settings_row]);y+=37;
    ww_text(c,WW_SMALL,x+3,y,w-6,ww_min(45,938-y),ww_context(settings_row),DT_LEFT,muted);
  }
  if(settings_tab==WW_SOUND){
    int alt=settings_row==SET_SLOW_AUDIO?SET_VOLUME:SET_SLOW_AUDIO;
    ww_rules(c,x,y+75,w,settings_names[alt]);
    ww_text(c,WW_SMALL,x+3,y+116,w-6,38,ww_context(alt),DT_LEFT,muted);
  }
  if(settings_tab==WW_EFFECTS){
    ww_rules(c,x,y+76,w,"Фильтр масштабирования");
    ww_text(c,WW_SMALL,x+3,y+116,w-6,40,"FSR 1 (EASU) восстанавливает детали при выводе в разрешении выше исходного.",DT_LEFT,muted);
    ww_text(c,WW_SMALL,x+3,y+158,w-6,40,"Чтобы использовать разрешение из лаунчера, выберите «При запуске».",DT_LEFT,muted);
  }
}
static void ww_dialog(WWCanvas*c){
  const int w=ww_min(c->w-120,1010),x=(c->w-w)/2;
  int confirm=settings_display.deadline!=0;
  const int height=confirm?366:704,y=(948-height)/2;
  ww_hit_count=0;
  ww_tile(c,x-9,y+8,w+18,height+9,ink);
  ww_box(c,x-2,y-2,w+4,height+4,lilac,lilac);
  ww_box(c,x,y,w,height,panel,edge);
  ww_spark(c,x+42,y+55,gold);
  ww_text(c,WW_HEAD,x+69,y+25,w-257,60,confirm?"Сохранить изменения?":settings_names[settings_row],DT_LEFT,cream);
  if(confirm){
    char label[200];
    ULONGLONG now=GetTickCount64();
    unsigned seconds=now<settings_display.deadline?(unsigned)((settings_display.deadline-now+999)/1000):0;
    snprintf(label,sizeof label,"Через %u с игра вернёт прежние настройки экрана.",seconds);
    ww_text(c,WW_BODY,x+36,y+111,w-72,47,label,DT_LEFT,cream);
    ww_text(c,WW_SMALL,x+36,y+166,w-72,43,"Enter сохраняет выбранный режим. Esc отменяет изменения.",DT_LEFT,muted);
    int cw=(w-92)/2;
    ww_chip(c,x+36,y+252,cw,65,"Сохранить",1,WW_SAVE,0,0);
    ww_chip(c,x+w-cw-36,y+252,cw,65,"Отменить",0,WW_CANCEL,0,0);
    return;
  }
  ww_chip(c,x+w-187,y+27,157,53,"Назад",0,WW_BACK,1,0);
  int count=settings_choice_count(settings_row),columns=count>7?2:1,rows=(count+columns-1)/columns;
  int active=settings_current_choice(settings_row);
  int width=(w-54)/columns-12,step=ww_min(80,515/rows);
  for(int i=0;i<count;i++){
    char line[128];
    settings_choice_label(settings_row,i,line,sizeof line);
    ww_chip(c,x+33+(i/rows)*(width+12),y+105+(i%rows)*step,width,step-10,line,i==settings_choice,WW_LIST,settings_row,i);
  }
  char active_label[192]="";
  if(active>=0)settings_choice_label(settings_row,active,active_label,sizeof active_label);
  else settings_value(settings_row,active_label,sizeof active_label);
  char info[250];snprintf(info,sizeof info,"Сейчас   %s",active_label);
  ww_text(c,WW_SMALL,x+36,y+height-78,w-72,53,info,DT_LEFT,muted);
}
static void settings_paint(HWND window,HDC output){
  RECT rect;
  if(!GetClientRect(window,&rect)||rect.right<2 || rect.bottom<2)return;
  HDC dc=CreateCompatibleDC(output);if(!dc)return;
  // GDI uses hard-edged monochrome glyphs at small sizes on some systems.
  // Average a 2x grayscale raster before compositing the unfiltered pixel art.
  const int ss=rect.bottom<=1190?2:1,sw=rect.right*ss,sh=rect.bottom*ss;
  BITMAPINFO dib={0};dib.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);
  dib.bmiHeader.biWidth=sw;dib.bmiHeader.biHeight=-sh;
  dib.bmiHeader.biPlanes=1;dib.bmiHeader.biBitCount=32;dib.bmiHeader.biCompression=BI_RGB;
  uint32_t *pixels=NULL;
  HBITMAP buf=CreateDIBSection(output,&dib,DIB_RGB_COLORS,(void**)&pixels,NULL,0);
  if(!buf){DeleteDC(dc);return;}
  HGDIOBJ original=SelectObject(dc,buf);
  int old=SaveDC(dc);
  SetBkMode(dc,TRANSPARENT);
  WWCanvas canvas={dc,ww_round(rect.right*1004.0/rect.bottom),1004,sh/1004.0,settings_zoom*.01,{0}};
  const int sizes[]={36,24,20,18,17};
  for(int i=0;i<5;i++)canvas.fonts[i]=ww_font(i,ww_max(i>1?10:13,ww_round(sizes[i]*canvas.fit*canvas.z)));
  ww_hit_count=0;
  ww_layout(&canvas);
  ww_content(&canvas);
  int modal=settings_choice>=0 || settings_display.deadline;
  if(modal){
    GdiFlush();
    for(size_t i=0;i<(size_t)sw*sh;++i)pixels[i]=((pixels[i]&0xfefefeu)>>1)+0x080613u;
    ww_dialog(&canvas);
  }
  if(ss==2){
    GdiFlush();
    for(int y=0;y<rect.bottom;y++){
      uint32_t *out=pixels+(size_t)y*sw;
      const uint32_t *src=pixels+(size_t)y*sw*2;
      for(int x=0;x<rect.right;x++,src+=2){
        uint32_t a=src[0],b=src[1],d=src[sw],e=src[sw+1];
        uint32_t rb=((a&0xff00ff)+(b&0xff00ff)+(d&0xff00ff)+(e&0xff00ff)+0x20002)>>2;
        uint32_t g=((a&0xff00)+(b&0xff00)+(d&0xff00)+(e&0xff00)+0x200)>>2;
        out[x]=(rb&0xff00ff)|(g&0xff00);
      }
    }
    canvas.fit=rect.bottom/1004.0;
    if(!modal && ww_picture)ww_sky(&canvas);
  }
  RECT rim={0,0,rect.right,rect.bottom};
  SetDCBrushColor(dc,edge);
  FrameRect(dc,&rim,(HBRUSH)GetStockObject(DC_BRUSH));
  if(output)BitBlt(output,0,0,rect.right,rect.bottom,dc,0,0,SRCCOPY);
  else if(g_offscreen_session && !IsWindowVisible(g_hwnd)){
    // Windows can return an empty PrintWindow result for an invisible child.
    // In a muted offscreen session only, export this menu's private DIB.
    GdiFlush();
    FILE *f=fopen("WitchWare.f1.bmp","wb");
    if(f){
      BITMAPFILEHEADER hdr={0};
      dib.bmiHeader.biWidth=rect.right;
      dib.bmiHeader.biHeight=-rect.bottom;
      hdr.bfType=0x4D42;
      hdr.bfOffBits=sizeof hdr+sizeof dib.bmiHeader;
      hdr.bfSize=hdr.bfOffBits+rect.right*rect.bottom*4;
      fwrite(&hdr,sizeof hdr,1,f);
      fwrite(&dib.bmiHeader,sizeof dib.bmiHeader,1,f);
      for(int y=0;y<rect.bottom;y++)fwrite(pixels+(size_t)y*sw,4,rect.right,f);
      fclose(f);
    }
  }
  RestoreDC(dc,old);
  for(int i=0;i<5;i++)DeleteObject(canvas.fonts[i]);
  SelectObject(dc,original);DeleteObject(buf);DeleteDC(dc);
}
static void ww_release_slider(void){
  ww_drag=-1;
  if(GetCapture()==settings_window)ReleaseCapture();
}
static void settings_close(void){
  if(!settings_window)return;
  ww_release_slider();
  settings_display_finish(0);
  HWND panel_window=settings_window;
  settings_window=NULL;
  settings_choice=ww_hover=-1;
  DestroyWindow(panel_window);
  InterlockedExchange(&g_settings_open,0);
  if(g_fullscreen)ShowCursor(FALSE);
  release_keys();
  InterlockedExchange(&g_mouse_dx,0);
  InterlockedExchange(&g_mouse_dy,0);
  InterlockedExchange(&g_mouse_buttons,0);
  if(GetForegroundWindow()==g_hwnd)SetFocus(g_hwnd);
  mouse_capture();
  InvalidateRect(g_hwnd,NULL,FALSE);
}
static void settings_key(WPARAM key){
  if(key==VK_F1 || key==VK_F10){settings_close();return;}
  if(settings_display.deadline){
    if(key==VK_RETURN)settings_display_finish(1);
    else if(key==VK_ESCAPE || key==VK_BACK)settings_display_finish(0);
    return;
  }
  ww_hover=-1;
  if(settings_choice>=0){
    int count=settings_choice_count(settings_row),delta=count>7?(count+1)/2:1;
    if(count<=0){settings_choice=-1;return;}
    switch(key){
      case VK_RETURN: case VK_SPACE:settings_apply_choice(settings_row,settings_choice);return;
      case VK_ESCAPE: case VK_BACK:settings_choice=-1;break;
      case VK_UP:settings_choice=(settings_choice+count-1)%count;break;
      case VK_DOWN:settings_choice=(settings_choice+1)%count;break;
      case VK_LEFT:settings_choice=(settings_choice+count-delta)%count;break;
      case VK_RIGHT:settings_choice=(settings_choice+delta)%count;break;
      case VK_HOME:settings_choice=0;break;
      case VK_END:settings_choice=count-1;break;
      default:return;
    }
  }else{
    int count=ww_rows_count();
    if(key>=VK_NUMPAD1 && key<=VK_NUMPAD4)key=key-VK_NUMPAD1+'1';
    if(key>='1' && key<='4'){settings_select_tab(ww_home[key-'1']);return;}
    switch(key){
      case VK_ESCAPE: case VK_BACK:settings_close();return;
      case VK_TAB:settings_select_tab(settings_tab+((GetForegroundWindow()==g_hwnd && (GetKeyState(VK_SHIFT)&0x8000))?-1:1));return;
      case VK_NEXT:settings_select_tab(settings_tab+1);return;
      case VK_PRIOR:settings_select_tab(settings_tab-1);return;
      case VK_UP:case VK_DOWN:case 'W':case 'S':
        if(count){
          int d=key==VK_UP||key=='W'?-1:1;
          int index=(ww_last[settings_tab]+d+count)%count;
          ww_focus_row(ww_rows[settings_tab][index]);ww_focus=1;
        }
        break;
      case 'R':
        if(settings_row==SET_MOUSE_SENSITIVITY && settings_enabled(settings_row)){
          InterlockedExchange(&g_mouse_sensitivity,100);
          settings_save(SET_MOUSE_SENSITIVITY,100);
        }
        break;
      case VK_LEFT:case VK_RIGHT:case 'A':case 'D':
        if(!count){settings_select_tab(settings_tab==WW_HOTKEYS?WW_BINDINGS:WW_HOTKEYS);return;}
        ww_focus=1;settings_change(settings_row,(key==VK_LEFT||key=='A')?-1:1);break;
      case VK_RETURN:case VK_SPACE:
        if(!count){settings_select_tab(settings_tab==WW_HOTKEYS?WW_BINDINGS:WW_HOTKEYS);return;}
        if(!settings_enabled(settings_row))return;
        ww_focus=1;
        if(settings_choice_count(settings_row))settings_open_choices();
        else settings_change(settings_row,1);
        break;
    }
  }
  InvalidateRect(settings_window,NULL,FALSE);
}
static void ww_slider_move(HWND window,LPARAM coords){
  RECT rect;
  if(ww_drag<0 || !GetClientRect(window,&rect) || rect.bottom<2)return;
  int row=ww_drag;
  if(!settings_enabled(row) || settings_choice>=0 || settings_display.deadline)return;
  for(int i=0;i<ww_hit_count;i++){
    WWHit hit=ww_hits[i];
    if(hit.kind!=WW_SLIDER || hit.item!=row)continue;
    int x=MulDiv(GET_X_LPARAM(coords),1004,rect.bottom)-hit.x-10;
    int lo,hi,step;
    int old=ww_slider(row,&lo,&hi,&step);
    if(old<0 || hit.w<=20)return;
    int target=lo+step*MulDiv(ww_max(0,ww_min(hit.w-20,x)),(hi-lo)/step,hit.w-20);
    if(target==old)return;
    if(row==SET_VOLUME)swr_audio_volume_set(target);
    else if(row==SET_FOV)orbitals_camera_fov(target);
    else if(row==SET_MOUSE_SENSITIVITY)InterlockedExchange(&g_mouse_sensitivity,target);
    else if(row==SET_ZOOM){settings_zoom=target;settings_position();}
    else return;
    settings_save(row,target);
    InvalidateRect(window,NULL,FALSE);
    return;
  }
}
static void ww_click(HWND window,int i){
  if(i<0||i>=ww_hit_count)return;
  WWHit h=ww_hits[i];
  if(settings_display.deadline){
    if(h.kind==WW_SAVE || h.kind==WW_CANCEL)settings_display_finish(h.kind==WW_SAVE);
    return;
  }
  if(h.kind==WW_BACK){settings_key(VK_ESCAPE);return;}
  if(settings_choice>=0){
    if(h.kind==WW_LIST && h.item==settings_row && h.value>=0 && h.value<settings_choice_count(settings_row))
      settings_apply_choice(settings_row,h.value);
    return;
  }
  if(h.kind==WW_SIDE){settings_select_tab(ww_home[h.item]);return;}
  if(h.kind==WW_TAB){settings_select_tab(h.item);return;}
  if(h.kind!=WW_ROW && h.kind!=WW_PICK)return;
  ww_focus_row(h.item);ww_focus=1;
  if(!settings_enabled(h.item)){InvalidateRect(window,NULL,FALSE);return;}
  if(h.kind==WW_PICK){
    int now=-1;const char *names[8];int count=ww_options(h.item,names,&now);
    if(h.value>=count||now==h.value)return;
    if(settings_choice_count(h.item))settings_apply_choice(h.item,h.value);
    else if(h.item==SET_FPS){
      settings_fps=settings_frame_rates[h.value];settings_save(h.item,settings_fps);
    }else if(h.item==SET_INVERT)settings_change(h.item,h.value-now);
    else settings_change(h.item,h.value>now?1:-1);
  }else if(settings_choice_count(h.item))settings_open_choices();
  InvalidateRect(window,NULL,FALSE);
}
static LRESULT CALLBACK settings_proc(HWND window,UINT message,WPARAM key,LPARAM data){
  switch(message){
  case WM_PAINT:{
    PAINTSTRUCT paint;HDC dc=BeginPaint(window,&paint);
    if(dc)settings_paint(window,dc);
    EndPaint(window,&paint);return 0;
  }
  case WM_PRINT:if(key && (data&PRF_CLIENT))settings_paint(window,(HDC)key);return 0;
  case WM_PRINTCLIENT:if(key || g_offscreen_session)settings_paint(window,(HDC)key);return 0;
  case WM_ERASEBKGND:return 1;
  case WM_CLOSE:settings_close();return 0;
  case WM_SETCURSOR:SetCursor(LoadCursor(NULL,ww_hover>=0?IDC_HAND:IDC_ARROW));return TRUE;
  case WM_TIMER:
    if(key==SETTINGS_REVERT_TIMER && settings_display.deadline){
      if(GetTickCount64()>=settings_display.deadline)settings_display_finish(0);
      else InvalidateRect(window,NULL,FALSE);
      return 0;
    }
    break;
  case WM_KEYDOWN:case WM_SYSKEYDOWN:
    if(key==VK_F4 && message==WM_SYSKEYDOWN){PostMessageA(g_hwnd,WM_CLOSE,0,0);return 0;}
    if((data&(1L<<30)) && key!=VK_UP && key!=VK_DOWN && key!=VK_LEFT && key!=VK_RIGHT)return 0;
    settings_input_device(WIN_PAD_KEYBOARD);settings_key(key);return 0;
  case WM_CAPTURECHANGED:ww_drag=-1;return 0;
  case WM_MOUSEWHEEL:
    settings_input_device(WIN_PAD_KEYBOARD);
    settings_key(GET_WHEEL_DELTA_WPARAM(key)>0?VK_UP:VK_DOWN);return 0;
  case WM_MOUSELEAVE:
    if(ww_hover>=0){ww_hover=-1;InvalidateRect(window,NULL,FALSE);}return 0;
  case WM_MOUSEMOVE:{
    if(ww_drag>=0){ww_slider_move(window,data);return 0;}
    int i=ww_hit_at(window,data);
    if(i!=ww_hover){
      ww_hover=i;
      if(i>=0 && !settings_display.deadline && settings_choice<0){
        WWHit h=ww_hits[i];
        if(h.kind==WW_ROW || h.kind==WW_SLIDER || h.kind==WW_PICK){
          ww_focus_row(h.item);ww_focus=1;
        }
      }
      TRACKMOUSEEVENT t={sizeof t,TME_LEAVE,window,0};
      TrackMouseEvent(&t);
      InvalidateRect(window,NULL,FALSE);
    }
    return 0;
  }
  case WM_LBUTTONDOWN:{
    settings_input_device(WIN_PAD_KEYBOARD);
    int i=ww_hit_at(window,data);
    if(i>=0 && ww_hits[i].kind==WW_SLIDER && !settings_display.deadline && settings_choice<0){
      ww_drag=ww_hits[i].item;ww_focus_row(ww_drag);ww_focus=1;SetCapture(window);ww_slider_move(window,data);
    }
    return 0;
  }
  case WM_LBUTTONUP:
    if(ww_drag>=0){ww_slider_move(window,data);ww_release_slider();return 0;}
    ww_click(window,ww_hit_at(window,data));return 0;
  case WM_RBUTTONUP:settings_key(VK_ESCAPE);return 0;
  }
  return DefWindowProcW(window,message,key,data);
}
static void settings_toggle(void){
  if(settings_window){settings_close();return;}
  if(!g_hwnd||IsIconic(g_hwnd))return;
  settings_window=CreateWindowExW(0,L"OrbitalsPCSettings",L"WitchWare  /  Orbitals",WS_CHILD|WS_CLIPSIBLINGS,
                                  0,0,1,1,g_hwnd,NULL,GetModuleHandleW(NULL),NULL);
  if(!settings_window){WARN("settings panel: window creation failed (%lu)\n",(unsigned long)GetLastError());return;}
  settings_select_tab(settings_tab);
  InterlockedExchange(&g_settings_open,1);
  release_keys();
  InterlockedExchange(&g_mouse_dx,0);
  InterlockedExchange(&g_mouse_dy,0);
  InterlockedExchange(&g_mouse_buttons,0);
  if(g_fullscreen)ShowCursor(TRUE);
  mouse_capture();
  settings_position();
  if(IsWindowVisible(g_hwnd))ShowWindow(settings_window,SW_SHOWNOACTIVATE);
  if(GetForegroundWindow()==g_hwnd)SetFocus(settings_window);
  LOG("settings panel: WitchWare F1 opened\n");
}
void backend_game_settings_show(void){
  if(g_hwnd)PostMessageA(g_hwnd,SETTINGS_MESSAGE,SETTINGS_FROM_GAME,0);
}
