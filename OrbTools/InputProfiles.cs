// Hex3lune's WitchWare. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.Globalization;

// The common input panel deals only in percentages and player slots. A title
// owns the conversion to native settings and the descriptions of its bindings.
// Read-only value. Saving or cancelling a dialog never mutates the original.
internal sealed class DesktopMap {
    internal const int KeyCount=26, Size=31;
    internal static readonly DesktopMap Default = new DesktopMap(new int[] {
        69,32,70,17,16,67,81,82,49,51,27,9,37,38,39,40,65,87,68,83,74,73,76,75,13,8,10,9,0,0,0
    });
    readonly int[] keys;
    internal readonly string Data;
    DesktopMap(int[] map) {
        keys=map;
        Data=String.Join(",",Array.ConvertAll(map,n=>n.ToString(CultureInfo.InvariantCulture)));
    }
    internal int this[int index] { get{return keys[index];} }
    internal static int Normalize(int code) {
        switch(code){case 160:case 161:return 16;case 162:case 163:return 17;default:return code;}
    }
    internal static bool Allowed(int v) {
        return v>=65&&v<=90 || v>=48&&v<=57 || v>=37&&v<=40 ||
               v==8 || v==9 || v==13 || v==16 || v==17 || v==27 || v==32;
    }
    internal static DesktopMap Parse(string text,DesktopMap fallback) {
        if(String.IsNullOrEmpty(text)||text.Length>124)return fallback;
        string[] fields=text.Split(',');
        if(fields.Length!=Size)return fallback;
        var list=new int[Size];
        for(int i=0;i<Size;i++){
            int n;
            if(fields[i].Length>3 || !Int32.TryParse(fields[i],NumberStyles.None,CultureInfo.InvariantCulture,out n))return fallback;
            if(n==0 && i>=24)continue;
            if(i<KeyCount ? (!Allowed(n)||Array.IndexOf(list,n,0,i)>=0) :
                (n<1||n>16||Array.IndexOf(list,n,KeyCount,i-KeyCount)>=0))return fallback;
            list[i]=n;
        }
        return new DesktopMap(list);
    }
    internal static string Name(int code) {
        switch(code){
            case 8:return "Backspace";case 9:return "Tab";case 13:return "Enter";
            case 16:return "Shift";case 17:return "Ctrl";case 27:return "Esc";
            case 32:return "Пробел";case 37:return "←";case 38:return "↑";case 39:return "→";case 40:return "↓";
            default:return Allowed(code)?((char)code).ToString():"—";
        }
    }
    internal int Conflict(int index,int value){
        if(value==0)return -1;
        int other=index<KeyCount?Array.IndexOf(keys,value,0,KeyCount):Array.IndexOf(keys,value,KeyCount);
        return other==index?-1:other;
    }
    internal DesktopMap Assign(int index,int value,bool swap) {
        if(index<0||index>=Size)throw new ArgumentOutOfRangeException("index");
        int found=Conflict(index,value);
        if(found>=0 && !swap)throw new InvalidOperationException("Назначение занято.");
        int[] next=(int[])keys.Clone();
        if(found>=0){
            if(found<24 && keys[index]==0)throw new ArgumentException("Сначала выберите другую основную клавишу.");
            next[found]=keys[index];
        }
        next[index]=value;
        var result=Parse(new DesktopMap(next).Data,null);
        if(result==null)throw new ArgumentException("Проверьте назначение клавиш.");
        return result;
    }
    internal string Show(int index){return Name(keys[index]);}
    internal string Group(params int[] indices){
        return Combined(" ",indices);
    }
    internal string Combined(string separator,params int[] indices) {
        return String.Join(separator,Array.ConvertAll(indices, i=>Show(i)));
    }
    internal string MouseLine(){
        string text="";
        for(int i=KeyCount;i<Size;i++){
            int action=keys[i];
            if(action==0)continue;
            if(text!="")text+="    ·    ";
            text+=MouseNames[i-KeyCount]+" = "+Show(action-1);
        }
        return text;
    }
    internal bool MouseMatches(DesktopMap preset){
        for(int i=KeyCount;i<Size;i++)if(keys[i]!=preset[i])return false;
        return true;
    }
    internal static readonly string[] MouseNames={"ЛКМ","ПКМ","СКМ","Мышь 4","Мышь 5"};
    internal string Both(int index) {
        int n=Array.IndexOf(keys,index+1,KeyCount);
        return (n>=0 ? MouseNames[n-KeyCount]+" / " : "")+Show(index);
    }
    internal string Primary(int index,bool mouse) {
        int n=Array.IndexOf(keys,index+1,KeyCount);
        return mouse && n>=0?MouseNames[n-KeyCount]:Show(index);
    }
}

internal class InputValues {
    internal DesktopMap Bindings=DesktopMap.Default;
    internal static readonly string[] Layouts={"auto","xbox","playstation","nintendo","keyboard"};
    internal int KeyboardPlayer = 1, MouseSensitivity = 100, MouseInvert;
    internal bool MouseCamera;
    internal int LeftZone = 10, RightZone = 10, RumblePercent = 100;
    internal bool Vibration = true, XboxOnly;
    internal string ButtonLayout = "auto";

    internal bool ValidInput() {
        return Bindings!=null && KeyboardPlayer >= 1 && KeyboardPlayer <= 2 && MouseSensitivity >= 10 && MouseSensitivity <= 500
            && MouseInvert >= 0 && MouseInvert <= 3 && LeftZone >= 0 && LeftZone <= 30
            && RightZone >= 0 && RightZone <= 30 && RumblePercent >= 0 && RumblePercent <= 100;
    }
}

internal sealed class Binding {
    internal readonly Func<DesktopMap,string> Keys;
    internal readonly string Action, Xbox, PS, Nintendo;
    internal Binding(Func<DesktopMap,string> keys, string action, string nintendo = "", string xbox = "", string ps = "") {
        Keys = keys; Action = action; Nintendo = nintendo; Xbox = xbox; PS = ps;
    }
    internal string WithPrompt(string layout) {
        if(layout=="keyboard")return Action;
        string prompt = layout == "xbox" ? Xbox : layout == "playstation" ? PS : Nintendo;
        if (prompt == "") return Action;
        return Action.Length == 0 ? prompt : Action + "  ·  " + prompt;
    }
}

internal sealed class InputProfile {
    internal readonly Binding[] Left, Right;
    internal readonly string FirstTitle, SecondTitle, MouseHint, SlotHint;
    internal readonly Func<InputValues> Read;
    internal readonly Action OpenSettings;
    internal readonly Func<int,int,int,int[]> PreviewStick;
    internal readonly DesktopMap Defaults;
    internal readonly string[] Actions;
    internal readonly Action<DesktopMap> SaveBindings;
    internal InputProfile(string first, Binding[] left, string second, Binding[] right, string mouseHint, string slotHint,
                          Func<InputValues> read, Action openSettings, Func<int,int,int,int[]> previewStick,
                          string[] actions, DesktopMap defaults, Action<DesktopMap> saveBindings) {
        if (left == null || right == null || left.Length > 7 || right.Length > 7 || read == null || openSettings == null
            || actions==null || actions.Length!=DesktopMap.KeyCount || defaults==null || saveBindings==null || previewStick==null)
            throw new ArgumentException("Проверьте раскладку управления игры.");
        FirstTitle = first; Left = left; SecondTitle = second; Right = right;
        MouseHint = mouseHint; SlotHint = slotHint; Read = read; OpenSettings = openSettings;
        PreviewStick = previewStick; Actions=(string[])actions.Clone(); Defaults=defaults;SaveBindings=saveBindings;
    }
}

// INI conventions and stick curve shared by games using this Win32 backend.
// The live game owns input polling. The launcher never intercepts keystrokes.
internal static class LiftoffInput {
    internal interface ISettings {
        string Get(string key);
        int Number(string key, int fallback, int low, int high);
        void Set(string key, object data, string section = "Settings");
    }

    static int Sensitivity(string text) {
        // desktop_input.h uses a multiplier, F10 uses integer percentages.
        double n;
        if (!Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out n) || !(n > 0)) return 100;
        return (int)(Math.Min(5, Math.Max(.1, n)) * 100 + .5);
    }
    internal static void Load(ISettings main, ISettings pc, InputValues v, DesktopMap defaults=null) {
        v.Bindings=DesktopMap.Parse(main.Get("desktop_keys"),defaults??DesktopMap.Default);
        var layout=main.Get("button_layout");
        if(Array.IndexOf(InputValues.Layouts,layout)>=0)v.ButtonLayout=layout;
        v.KeyboardPlayer = pc.Number("keyboard", main.Number("keyboard_player", 1, 1, 2), 1, 2);
        v.MouseCamera = pc.Number("mouse", main.Number("mouse_right_stick", 0, 0, 1), 0, 1) != 0;
        v.MouseSensitivity = pc.Number("mouse_sensitivity", Sensitivity(main.Get("mouse_sensitivity")), 10, 500);
        v.MouseInvert = main.Number("mouse_invert", 0, 0, 3);
        v.LeftZone = main.Number("pad_deadzone_left", 10, 0, 30);
        v.RightZone = main.Number("pad_deadzone_right", 10, 0, 30);
        v.RumblePercent = main.Number("pad_rumble_percent", 100, 0, 100);
        v.XboxOnly = main.Number("pad_xinput", 0, 0, 1) != 0;
        v.Vibration = pc.Number("vibration", main.Number("vibration", 1, 0, 1), 0, 1) != 0;
    }
    internal static void Save(ISettings main, ISettings pc, InputValues old, InputValues v) {
        if (!v.ValidInput()) throw new ArgumentException("Проверьте настройки управления.");
        if (old.Bindings.Data!=v.Bindings.Data)main.Set("desktop_keys",v.Bindings.Data,"Controls");
        if (old.KeyboardPlayer != v.KeyboardPlayer) {
            main.Set("keyboard_player", v.KeyboardPlayer, "Controls");
            if (pc.Get("keyboard") != null) pc.Set("keyboard", v.KeyboardPlayer);
        }
        if (old.MouseCamera != v.MouseCamera) {
            main.Set("mouse_right_stick", v.MouseCamera, "Controls");
            if (pc.Get("mouse") != null) pc.Set("mouse", v.MouseCamera);
        }
        if (old.MouseSensitivity != v.MouseSensitivity) {
            main.Set("mouse_sensitivity", (v.MouseSensitivity / 100.0).ToString("0.00", CultureInfo.InvariantCulture), "Controls");
            if (pc.Get("mouse_sensitivity") != null) pc.Set("mouse_sensitivity", v.MouseSensitivity);
        }
        if (old.MouseInvert != v.MouseInvert) main.Set("mouse_invert", v.MouseInvert, "Controls");
        if (old.ButtonLayout != v.ButtonLayout) main.Set("button_layout", v.ButtonLayout, "Controls");
        if (old.LeftZone != v.LeftZone) main.Set("pad_deadzone_left", v.LeftZone, "Controls");
        if (old.RightZone != v.RightZone) main.Set("pad_deadzone_right", v.RightZone, "Controls");
        if (old.RumblePercent != v.RumblePercent) main.Set("pad_rumble_percent", v.RumblePercent, "Controls");
        if (old.XboxOnly != v.XboxOnly) main.Set("pad_xinput", v.XboxOnly, "Controls");
        if (old.Vibration != v.Vibration) {
            main.Set("vibration", v.Vibration, "Controls");
            if (pc.Get("vibration") != null) pc.Set("vibration", v.Vibration);
        }
    }

    // Mirrors runtime/gamepad_win32.c::stick_filter, for the F8 preview only.
    // The device test uses SDL's screen Y direction and displays percentages.
    internal static int[] Filter(int x, int y, int zone) {
        const float edge=16000f;
        float cut=32767f*zone/100f, r2=(float)x*x+(float)y*y;
        if (zone<=0 || r2>=edge*edge) return new[]{x,y};
        if (r2<=cut*cut) return new[]{0,0};
        float r=(float)Math.Sqrt(r2), gain=(r-cut)*edge/((edge-cut)*r);
        return new[]{(int)Math.Round(x*gain,MidpointRounding.AwayFromZero),
                     (int)Math.Round(y*gain,MidpointRounding.AwayFromZero)};
    }
}

internal sealed partial class OrbitalsPC {
    InputProfile OrbitalsInput() {
        var actions=new[]{
            "Выбор / бросить предмет","Прыжок / назад","Доп. действие","Уклонение / действие",
            "Бег","Нажать правый стик","Эмоции / левый бампер","Правый бампер","Прицел","Выстрел / предмет",
            "Пауза","Доп. меню","Крестовина влево","Крестовина вверх","Крестовина вправо","Крестовина вниз",
            "Влево","Вперёд","Вправо","Назад","Камера влево","Камера вверх","Камера вправо","Камера вниз",
            "Доп. подтверждение","Доп. возврат"
        };
        return new InputProfile("Персонаж и меню", new[] {
            new Binding(k=>k.Group(17,16,19,18),"Движение"),
            new Binding(k=>k.Both(4),"Бег","L3","LS","L3"),
            new Binding(k=>k.Both(1),"Прыжок / назад","B","A","×"),
            new Binding(k=>k.Both(3),"Уклонение / действие","Y","X","□"),
            new Binding(k=>k.Both(0),"Выбор / бросить предмет","A","B","○"),
            new Binding(k=>k.Combined(" / ",10,11),"Пауза / меню","+ / −","Menu / View","Options / Create"),
            new Binding(k=>k.Combined(" ",12,13,14,15),"Крестовина")
        }, "Камера и действия", new[] {
            new Binding(k=>k.Group(21,20,23,22),"Камера без мыши"),
            new Binding(k=>k.Both(9),"Выстрел / предмет","ZR","RT","R2"),
            new Binding(k=>k.Both(8),"Прицел","ZL","LT","L2"),
            new Binding(k=>k.Combined(" / ",6,7),"Бамперы","L / R","LB / RB","L1 / R1"),
            new Binding(k=>k.Both(2),"Доп. действие","X","Y","△"),
            new Binding(k=>k.Both(5),"Нажать правый стик","R3","RS","R3"),
            new Binding(k=>k.Show(24)+" / "+k.Show(25),"Подтвердить / назад")
        }, "F2 в игре включает мышь или освобождает курсор. F10 открывает настройки.",
           "На одном ПК клавиатуру можно отдать игроку 2. По сети вы всегда игрок 1.",
           () => ReadSettings(), OpenControlOptions, LiftoffInput.Filter,actions,DesktopMap.Default,
           delegate(DesktopMap next) {
               var value=GameOptions.Load(Game);
               value.Bindings=next;
               GameOptions.Save(Game,value);
           });
    }
}
