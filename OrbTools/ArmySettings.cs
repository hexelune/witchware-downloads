// Hex3lune's WitchWare. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    internal static partial class Army {
        // The formats are flat TOML files written by the game. Only touch the
        // known scalars. Never put a room, nonce or launcher identity in TOML.
        internal sealed class Config {
            readonly string file;
            readonly List<string> lines=new List<string>();
            readonly Dictionary<string,int> where=new Dictionary<string,int>(StringComparer.Ordinal);
            internal Config(string root,string name) {
                if(String.IsNullOrEmpty(root))return;
                file=Child(root,@"settings\"+name+".toml");
                if(!File.Exists(file) || new FileInfo(file).Length>524288)throw new IOException("Проверьте "+name+".toml.");
                foreach(var line in File.ReadAllLines(file,Encoding.UTF8)) {
                    int eq=line.IndexOf('=');
                    if(eq>0 && !line.TrimStart().StartsWith("#"))where[line.Substring(0,eq).Trim()]=lines.Count;
                    lines.Add(line);
                }
            }
            internal string Get(string key,string fallback="") {
                int n;
                if(!where.TryGetValue(key,out n))return fallback;
                string row=lines[n];
                string text=row.Substring(row.IndexOf('=')+1).Split('#')[0].Trim();
                return text.Trim('\"','\'');
            }
            internal int Index(string key,string[] options,int fallback) {
                string s=Get(key);
                int i=Array.IndexOf(options,s);
                double number;
                if(i<0 && double.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out number))
                    i=Array.IndexOf(options,number.ToString(CultureInfo.InvariantCulture));
                return i<0?fallback:i;
            }
            internal void Set(string key,string value,bool quote=false) {
                int n;
                string row=key+" = "+(quote?Q(value):value);
                if(where.TryGetValue(key,out n)){
                    int comment=lines[n].IndexOf('#');
                    if(comment>=0)row+="  "+lines[n].Substring(comment);
                    lines[n]=row;
                }else{where[key]=lines.Count;lines.Add(row);}
            }
            internal void Save() {
                if(file!=null)TextFile(file,String.Join("\r\n",lines)+"\r\n");
            }
        }

        internal static readonly string[] Rates={"60","120","144","200","240"};
        internal static readonly string[] Scales={"1","1.25","1.5","2","2.5","3"};
        internal static readonly string[] Sizes={"1280x720","1600x900","1920x1080","2560x1440","3200x1800","3840x2160"};
        internal static readonly string[] Modes={"true","false"}, OnOff={"false","true"};
        internal static readonly string[] PromptLayout={"auto","keyboard","xbox","playstation"}, PromptValues={"0","1","2","3"};
        internal static void SavePromptMode(Config c,int mode){
            if(mode<0 || mode>=PromptValues.Length)throw new ArgumentOutOfRangeException("mode");
            c.Set("ao2_keyboard_prompts",mode==2?"false":"true");
            c.Set("ww_prompt_style",PromptValues[mode]);
        }
        internal static int PromptMode(Config c) {
            return c.Index("ww_prompt_style", PromptValues,c.Get("ao2_keyboard_prompts")=="false"?2:0);
        }
        internal static readonly string[] AA={"off","fxaa","smaa","taa"}, AO={"off","ssao","hbao","gtao"};
        internal static readonly string[] Shadows={"0","1024","2048","4096"};
        internal static readonly string[] Three={"0","1","2"};
        internal static readonly string[] UiSizes={"0","90","100","110","120","130"};
        internal static readonly string[] Sense={"0.5","1","1.5","2","2.5","3","4","5"};
        internal sealed class Video {
            internal int Scale,Rate,Display,Sync,Meter,Contrast,Shadow,Anti,Shade,Blur,Dof,Filter,Grade,Sharpness,UiSize;
            internal Video(string root) {
                var c=new Config(root,"hardware");
                Scale=c.Index("ao2_native_gpu_resolution_scale",Scales,2);
                Rate=c.Index("ao2_fps_target",Rates,0);
                Display=c.Index("ww_borderless",OnOff,0)==1?2:c.Index("fullscreen",Modes,0);
                Sync=c.Index("ao2_native_gpu_vsync",OnOff,0);
                Meter=c.Index("ao2_fps_overlay",Three,0);
                Contrast=c.Index("ww_text_contrast",Three,1);
                UiSize=c.Index("ww_ui_size",UiSizes,0);
                int sharp;
                Sharpness=Int32.TryParse(c.Get("ww_sharpness"),NumberStyles.Integer,CultureInfo.InvariantCulture,out sharp)?
                    Math.Max(0,Math.Min(100,sharp)):45;
                Grade=c.Index("ww_grade",Three,1);
                Shadow=c.Index("ao2_shadow_resolution",Shadows,2);
                Anti=c.Index("ao2_anti_aliasing",AA,2);
                Shade=c.Index("ao2_ambient_occlusion",AO,1);
                Blur=c.Index("ao2_motion_blur",Three,0);
                Dof=c.Index("ao2_depth_of_field",new[]{"0","1"},0);
                Filter=c.Index("ao2_anisotropic_16x",OnOff,1);
            }
            internal string Size {get{return Sizes[Scale].Replace("x"," × ");}}
            internal string Fps {get{return Rates[Rate];}}
            internal void Preset(int n) {
                // Leave display, language, key map, sharpness, FPS target and text contrast alone.
                if(n<0 || n>2)throw new ArgumentOutOfRangeException();
                Filter=1;Dof=0;Blur=0;Anti=n==0?1:n==2?3:2;
                Grade=n==2?2:1;
                Shade=n==0?0:n==1?1:3;Shadow=n+1;
            }
            internal void Save(string root) {
                var c=new Config(root,"hardware");
                c.Set("ao2_native_gpu_resolution_scale",Scales[Scale]);
                c.Set("ao2_fps_target",Fps);
                c.Set("ao2_fps_unlock","true");
                c.Set("ao2_decouple","true");
                c.Set("ao2_fps_unlock_mode","1");
                c.Set("fullscreen",Modes[Display==0?0:1]);
                c.Set("ww_borderless",OnOff[Display==2?1:0]);
                c.Set("resolution",Sizes[Scale],true);
                c.Set("window_width",Sizes[Scale].Split('x')[0]);
                c.Set("window_height",Sizes[Scale].Split('x')[1]);
                c.Set("ao2_native_gpu_vsync",OnOff[Sync]);
                c.Set("ao2_fps_overlay",Three[Meter]);
                c.Set("ao2_game_language","ru",true);
                c.Set("ww_text_contrast",Three[Contrast]);
                c.Set("ww_ui_size",UiSizes[UiSize]);
                c.Set("ww_sharpness",Sharpness.ToString(CultureInfo.InvariantCulture));
                c.Set("ww_grade",Three[Grade]);
                c.Set("ao2_shadow_resolution",Shadows[Shadow]);
                c.Set("ao2_anti_aliasing",AA[Anti],true);
                c.Set("ao2_ambient_occlusion",AO[Shade],true);
                c.Set("ao2_motion_blur",Three[Blur]);
                c.Set("ao2_depth_of_field",Three[Dof]);
                c.Set("ao2_anisotropic_16x",OnOff[Filter]);
                c.Save();
            }
        }
        internal static readonly DesktopMap Defaults=DesktopMap.Parse(
            "69,81,82,32,17,86,90,70,88,84,27,9,37,38,39,40,65,87,68,83,74,73,76,75,13,8,10,9,6,0,0",null);
        internal static readonly string[] Names={"a","b","x","y","lstick_press","rstick_press","left_shoulder",
            "right_shoulder","left_trigger","right_trigger","start","back","dpad_left","dpad_up","dpad_right",
            "dpad_down","lstick_left","lstick_up","lstick_right","lstick_down","rstick_left","rstick_up","rstick_right","rstick_down"};
        static readonly string[] Mouse={"LMB","RMB","MMB","MB4","MB5"};
        static string Vk(int k) {
            switch(k){
                case 8:return "Backspace";case 9:return "Tab";case 13:return "Return";case 16:return "Shift";
                case 17:return "Control";case 27:return "Escape";case 32:return "Space";case 37:return "Left";
                case 38:return "Up";case 39:return "Right";case 40:return "Down";
                default:return DesktopMap.Allowed(k)?((char)k).ToString():"";
            }
        }
        internal static DesktopMap ReadKeys(string root) {
            if(String.IsNullOrEmpty(root))return Defaults;
            var c=new Config(root,"mapping");
            var list=new int[DesktopMap.Size];
            for(int i=0;i<Names.Length;i++){
                string[] tokens=c.Get("keybind_"+Names[i]).Split(',');
                foreach(string word in tokens){
                    string text=word.Trim();
                    if(text.Length==0)continue;
                    int mouse=Array.IndexOf(Mouse,text);
                    if(mouse>=0){list[DesktopMap.KeyCount+mouse]=i+1;continue;}
                    int code=Enumerable.Range(8,83).FirstOrDefault(n=>text==Vk(n));
                    if(code==0)continue;
                    if(list[i]==0)list[i]=code;
                    else if(i<2)list[24+i]=code;
                }
                if(list[i]==0)list[i]=Defaults[i];
            }
            return DesktopMap.Parse(String.Join(",",list),Defaults);
        }
        internal static void SaveKeys(string root,DesktopMap map) {
            var c=new Config(root,"mapping");
            var assigned=new HashSet<string>();
            for(int n=0;n<DesktopMap.KeyCount;n++)assigned.Add(Vk(map[n]));
            for(int i=0;i<Names.Length;i++){
                var tokens=new List<string>();
                for(int n=0;n<5;n++)if(map[26+n]==i+1)tokens.Add(Mouse[n]);
                tokens.Add(Vk(map[i]));
                if(i<2 && map[24+i]!=0)tokens.Add(Vk(map[24+i]));
                // Preserve original quick weapon selection when the shortcut is free.
                string extra=i==4?"C":i==6?"1234G":i==12?"2":i==13?"1":i==14?"3":i==15?"4G":"";
                foreach(var ch in extra)if(!assigned.Contains(ch.ToString()))tokens.Add(ch.ToString());
                c.Set("keybind_"+Names[i],String.Join(",",tokens),true);
            }
            c.Save();
        }
    }

    InputValues ArmyInputs() {
        var input=new InputValues{Bindings=Army.Defaults,MouseCamera=true,ButtonLayout="auto"};
        if(!preview)try {
            var c=new Army.Config(armyRoot,"mapping");
            input.Bindings=Army.ReadKeys(armyRoot);
            input.MouseSensitivity=(int)(Double.Parse(Army.Sense[c.Index("ao2_mouse_sensitivity",Army.Sense,3)],CultureInfo.InvariantCulture)*50);
            input.ButtonLayout=Army.PromptLayout[Army.PromptMode(c)];
        }catch(IOException){}
        return input;
    }
    InputProfile ArmyInput() {
        string[] actions={"Действие / помощь","Отмена / назад","Перезарядка","Перекат / укрытие",
            "Присесть","Нажать правый стик","Выбор оружия","Приказы напарнику","Прицел","Огонь",
            "Пауза","GPS","Крестовина влево","Крестовина вверх","Крестовина вправо","Крестовина вниз",
            "Влево","Вперёд","Вправо","Назад","Камера влево","Камера вверх","Камера вправо","Камера вниз",
            "Доп. подтверждение","Доп. возврат"};
        return new InputProfile("Персонаж и меню",new[]{
            new Binding(k=>k.Group(17,16,19,18),"Движение"),
            new Binding(k=>k.Both(0),"Действие / помощь","B","A","×"),
            new Binding(k=>k.Both(1),"Отмена / назад","A","B","○"),
            new Binding(k=>k.Both(3),"Перекат / укрытие","X","Y","△"),
            new Binding(k=>k.Both(4),"Присесть","L3","LS","L3"),
            new Binding(k=>k.Combined(" / ",10,11),"Пауза / GPS","+ / −","Menu / View","Options / Create"),
            new Binding(k=>k.Combined(" / ",24,25),"Выбор / назад")
        },"Оружие и напарник",new[]{
            new Binding(k=>k.Both(9),"Огонь","ZR","RT","R2"),
            new Binding(k=>k.Both(8),"Прицел","ZL","LT","L2"),
            new Binding(k=>k.Both(2),"Перезарядить","Y","X","□"),
            new Binding(k=>k.Both(6),"Выбор оружия","L","LB","L1"),
            new Binding(k=>k.Both(7),"Приказы","R","RB","R1"),
            new Binding(k=>k.Group(12,13,14,15),"Выбор команды"),
            new Binding(k=>k.Group(21,20,23,22),"Камера без мыши")
        },"Удерживайте кнопку приказов и выберите команду стрелками.",
          "F1 в игре открывает настройки. Здесь можно переназначить клавиши.",
          ArmyInputs,()=>ArmyPreferences(3),LiftoffInput.Filter,actions,Army.Defaults,
          next=>{if(!preview)Army.SaveKeys(armyRoot,next);});
    }
}
