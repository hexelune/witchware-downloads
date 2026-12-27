// Hex3lune's Witchware. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.Linq;
using System.Drawing;

using System.IO;
using System.Media;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    Panel playHub,netPane,systemPage,soundPage;
    Key hubProfile,hubPad,hubHistory,hubLaunch,hubRepeat,hubLevels,atmosphereButton,releaseButton;
    Tab soundTab,systemTab;
    CheckBox atmosphereCheck;
    bool atmosphere=true,inGame;
    static readonly string[] allowedModes={"offline","web-host","web-join","host","join","ip-host","ip-join","room-host","room-join"};
    static readonly string[] modeNames={"Локально","Ведущий в интернете","Вход через интернет","Ведущий в LAN","Вход по LAN","Ведущий по IP","Вход по IP","Создать комнату","Войти в комнату"};
    string lastMode="";
    int portraitResult=-1,forcedPose=-1,lastPose=-1,skyTheme,glow,catTicks;
    readonly Bitmap[] portraits=new Bitmap[10];
    const int PortraitLeft=0, PortraitTop=0;
    Timer stars;
    enum Spell { None,Comet,Constellation,Heart }
    Spell spell;
    int spellFrame,starPhase,cometDelay=20;
    Point spellPoint;
    bool battery;
    const int MagicStep=90;
    // Exclude the title, border, grimoire and all launcher controls.
    static readonly Rectangle SkyArea=new Rectangle(2,122,Split-4,BottomY-124);
    static readonly Rectangle FirstStar=new Rectangle(119,140,36,37),SecondStar=new Rectangle(329,173,42,45);
    SoundPlayer purr;
    MemoryStream sound;
    Cursor wand;
    IntPtr wandHandle;
    const string StyleFile=".witchware-atelier.txt";
    const string ModeFile=".witchware-play.txt";

    static string ReadAtelier(string name) {
        try {
            string path=Path.Combine(name==StyleFile?LauncherDirectory:Root,name);
            CheckRecoveryPath(path);
            if(File.Exists(path) && new FileInfo(path).Length<80)return File.ReadAllText(path).Trim();
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return "";
    }
    bool WriteAtelier(string name,string value) {
        if(preview)return true;
        string path=Path.Combine(name==StyleFile?LauncherDirectory:Root,name),temp=path+"."+Guid.NewGuid().ToString("N");
        try {
            CheckRecoveryPath(path);
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var w=new StreamWriter(file))w.Write(value);
            if(File.Exists(path))File.Replace(temp,path,null);
            else File.Move(temp,path);
            return true;
        }catch(IOException){}catch(UnauthorizedAccessException){}
        try { File.Delete(temp); }catch(IOException){}catch(UnauthorizedAccessException){}
        return false;
    }
    void RememberMode(){
        string mode=RelayRoom ? (action=="web-host"?"room-host":"room-join") :
            DirectRoom ? (action=="web-host"?"ip-host":"ip-join") : action;
        if(Array.IndexOf(allowedModes,mode)<0 || mode==lastMode)return;
        lastMode=mode;
        WriteAtelier(ModeFile,lastMode);
    }
    void RepeatMode(){
        if(working || !home.Visible || !playHub.Visible || Array.IndexOf(allowedModes,lastMode)<0)return;
        // Re-opening this tab keeps the n0 / UPnP notice visible before connecting.
        if(lastMode.StartsWith("room-",StringComparison.Ordinal)){
            roomNet.Checked=true;
            NetworkPage();
            return;
        }
        bool direct=lastMode.StartsWith("ip-",StringComparison.Ordinal);
        if(direct)directNet.Checked=true;
        else if(lastMode.StartsWith("web-",StringComparison.Ordinal))online.Checked=true;
        else if(lastMode!="offline")localNet.Checked=true;
        Run(direct?"web-"+lastMode.Substring(3):lastMode);
    }
    void BuildHub() {
        atmosphereButton=Btn(this,"",AreaX,3,155,32,Ink,()=>SetAtmosphere(!atmosphere),"shaders");
        atmosphereButton.Utility=true;
        atmosphereButton.Font=new Font("Segoe UI Semibold",13,GraphicsUnit.Pixel);
        tips.SetToolTip(atmosphereButton,"Переключить оформление, волшебный курсор и звуки ателье");
        atmosphereButton.Text=atmosphere?"Атмосфера  ·  вкл":"Атмосфера  ·  выкл";
        string versionLabel=LocalReleaseTag.Substring(LocalReleaseTag.LastIndexOf('-')+1);
        releaseButton=Btn(this,"Обновления   ·   "+versionLabel,AreaX+219,3,179,32,Ink,ShowReleaseDesk);
        releaseButton.Font=atmosphereButton.Font;
        releaseButton.Utility=true;
        tips.SetToolTip(releaseButton,"Проверить выпуски WitchWare на GitHub");
        library.VisibleChanged+=delegate{releaseButton.Visible=atmosphereButton.Visible=library.Visible;};
        releaseButton.Visible=atmosphereButton.Visible=library.Visible;
        playHub=new Panel {Bounds=home.ClientRectangle,BackColor=Ink,Visible=false};
        home.Controls.Add(playHub);
        playHub.Paint+=delegate(object sender,PaintEventArgs e) {
            var g=e.Graphics;
            var art=orbitalsTile.Art;
            if(art!=null){
                int h=Math.Min(170,art.Height);
                g.DrawImage(art,new Rectangle(4,0,448,h),0,(art.Height-h)/2,448,h,GraphicsUnit.Pixel);
                for(int i=0;i<3;i++){
                    int w=9-3*i;
                    Fill(g,Ink,4,i*3,w,3); Fill(g,Ink,452-w,i*3,w,3);
                    Fill(g,Ink,4,h-3-i*3,w,3); Fill(g,Ink,452-w,h-3-i*3,w,3);
                }
            }
            Fill(g,Edge,0,315,AreaW,1);
        };
        hubLaunch=Btn(playHub,"На одном ПК",0,226,222,53,Ice,()=>Run("offline"),"offline");
        Btn(playHub,"Играть по сети",234,226,222,53,PanelColor,NetworkPage,"web");
        hubHistory=Btn(playHub,"История",0,175,152,42,Ink,ShowAdventures,"guide");
        var saves=Btn(playHub,"Сохранения",155,175,144,42,Ink,ShowSaves,"folder");
        hubKeys=Btn(playHub,"Клавиши  ·  F9",303,175,153,42,Ink,ShowControlGuide,"keyboard");
        hubKeys.Utility=true;
        hubKeys.Font=new Font("Segoe UI Semibold",14,GraphicsUnit.Pixel);
        tips.SetToolTip(hubKeys,"Раскладка клавиатуры и мыши для выбранной игры");
        saves.Utility=true;
        saves.Font=new Font("Segoe UI Semibold",14,GraphicsUnit.Pixel);
        tips.SetToolTip(saves,"Создать резервную копию прогресса или восстановить сохранения.");
        hubHistory.Utility=true;
        hubHistory.Font=new Font("Segoe UI Semibold",14,GraphicsUnit.Pixel);
        tips.SetToolTip(hubHistory,"История приключений, время в игре и разбор производительности");
        hubProfile=Btn(playHub,"",0,320,222,40,Ink,OpenOptions,"screen");
        hubPad=Btn(playHub,"",234,320,222,40,Ink,delegate {
            if(DesktopSelected()){OpenControlOptions();return;}
            OpenOptions();if(options.Visible){padTab.Checked=true;padTab.Select();}
        },"offline");
        hubProfile.Utility=hubPad.Utility=true;
        hubRepeat=Btn(playHub,"",0,280,AreaW,33,Ink,RepeatMode,"join");
        hubRepeat.Utility=true;
        hubRepeat.Font=new Font("Segoe UI Semibold",14,GraphicsUnit.Pixel);
        hubLevels=Btn(playHub,"Тест уровней",299,280,157,33,Ink,OpenLevels,"levels");
        hubLevels.MouseDown+=delegate(object sender,MouseEventArgs e) {
            if(e.Button!=MouseButtons.Left)return;
            var p=hubLevels.PointToScreen(e.Location);
            var size=SystemInformation.DoubleClickSize;
            levelClickArea=new Rectangle(p.X-size.Width/2,p.Y-size.Height/2,size.Width,size.Height);
            levelClickAt=Environment.TickCount;
        };
        hubLevels.Font=hubRepeat.Font;
        hubLevels.Utility=true;
        tips.SetToolTip(hubRepeat,"Запустить последний режим заново. Коды и адреса не сохраняются.");
        tips.SetToolTip(hubPad,"Клавиатура, мышь и подсказки — в разделе «Управление». Мёртвые зоны и вибрация — в разделе «Геймпад».");
        AtelierInputChanged+=delegate{RefreshPortrait();UpdatePadLabel();};
    }
    Tab OptionTab(string text,int x,int width){
        var b=new Tab{Text=text,Bounds=new Rectangle(x,0,width,43),BackColor=Ink,Cursor=Cursors.Hand,
            Font=new Font("Segoe UI Semibold",15,GraphicsUnit.Pixel)};
        options.Controls.Add(b);
        return b;
    }
    void ShowHub(){
        ClearCodeForm();
        RoomNavigation(false);
        roomStart.Visible=netPane.Visible=false;
        hint.Visible=true;
        playHub.Visible=true;
        hint.Parent=home;
        hint.SetBounds(0,362,AreaW,43);
        hint.Text="";
        hint.BringToFront();
        hubLevels.Visible=localPlay.Width<AreaW;
        int idx=Array.IndexOf(allowedModes,lastMode);
        hubRepeat.Visible=idx>=0;
        hubRepeat.Width=hubLevels.Visible?292:AreaW;
        hubRepeat.Text=idx>=0?"Снова  ·  "+modeNames[idx]:"";
        string summary=AdventureSummary();
        hubHistory.Text="История";
        hubHistory.AccessibleName="История приключений";
        hubKeys.Visible=selectedGame!=null && selectedGame.Input!=null;
        tips.SetToolTip(hubHistory,summary);
        hubProfile.Text=(preset.SelectedIndex==1?"Слабый ПК  ·  1080p":"Мощный ПК  ·  "+ReadSettings().Resolution+"p");
        title.Text=selectedGame.Caption;
        UpdatePadLabel();
        if(portraitResult==7)portraitResult=-1;
        RefreshPortrait();
        hubLaunch.Select();
    }
    bool DesktopSelected(){
        return buttons.SelectedIndex==4 || (buttons.SelectedIndex<=0 && String.IsNullOrEmpty(AtelierPadBrand()));
    }
    void UpdatePadLabel(){
        if(playHub==null)return;
        string brand=AtelierPadBrand();
        string pad=brand=="playstation"?"DualSense / PS":brand=="xbox"?"Xbox":brand=="nintendo"?"Nintendo":"Геймпад";
        bool desktop=DesktopSelected();
        string glyph=desktop?"desktop":"offline";
        if(hubPad.Glyph!=glyph){hubPad.Glyph=glyph;hubPad.Invalidate();}
        hubPad.Text=buttons.SelectedIndex<=0?(desktop?"Клавиши":pad)+"  ·  Авто":PadModes[buttons.SelectedIndex];
        if(!playHub.Visible || !home.Visible || (hint.Text!="" && hint.Tag as string!=hint.Text))return;
        hint.Text=!AtelierPadActive()?"":(brand=="playstation"?"×  Выбрать     ○  Назад     ·     Options  Проверка":
             "A  Выбрать     B  Назад     ·     "+(brand=="nintendo"?"+":"Start")+"  Проверка");
        hint.Tag=hint.Text;
    }
    void NetworkPage(){
        if(working || !home.Visible)return;
        ClearCodeForm();
        RoomNavigation(true);
        playHub.Visible=netPane.Visible=hint.Visible=false;
        roomNet.Checked=true;
        title.Text="Игра по сети";
        roomStart.Visible=true;
        roomStart.BringToFront();
        hostRoom.Select();
    }
    void CompatibilityLine(string raw){
        if(!working || action==null || !(action.EndsWith("host") || action.EndsWith("join")) || raw.Length>140)return;
        var a=raw.Split(' ');
        if(a.Length!=8)return;
        for(int i=2;i<8;i++){
            if(a[i]=="-")continue;
            string pattern=i%3==2?@"\A[0-9]{1,4}(\.[0-9]{1,4}){1,3}\z":i%3==0?@"\A[0-9a-f]{12}\z":@"\A[0-9]{1,5}\z";
            if(!System.Text.RegularExpressions.Regex.IsMatch(a[i],pattern))return;
        }
        string msg;
        switch(a[1]){
            case "checking":msg="Сверяю версии игры и сетевого протокола…";break;
            case "ok":msg="Версии совпадают. Orbitals "+a[2]+"  ·  ORB/"+a[4];break;
            case "different":msg="Сборки или моды различаются. Перед игрой сверьте версии и включённые моды.";break;
            case "unknown":msg="Не удалось сверить версии. Проверьте, что у обоих установлена одна версия игры.";break;
            case "conflict":msg="Несовместимые версии. У вас "+a[2]+" (ORB/"+a[4]+"), у напарника "+a[5]+" (ORB/"+a[7]+"). Обновите игру и лаунчер.";break;
            default:return;
        }
        Line(msg);
        if(a[1]=="different")hint.Text=msg;
        if(a[1]=="conflict")hint.Text="Связь остановлена до запуска игры. Сравните версии в журнале и обновите отстающий компьютер.";
        else if(a[1]=="ok" && !answer.Visible && !copy.Visible && !submit.Visible)
            hint.Text="Версии игры и протокола совпадают. Дождитесь шести цифр для сверки с напарником.";
    }

    static int SkyTheme(DateTime now){
        int light=now.Hour<7 || now.Hour>=22?0:now.Hour<17?1:2;
        int season=now.Month==12 || now.Month==1?1:now.Month==10?2:
                   now.Month==4 || now.Month==5?3:now.Month>=6 && now.Month<=8?4:0;
        return season*3+light;
    }
    static void Season(Graphics g,int season){
        if(season==0)return;
        var random=new Random(371);
        for(int i=0;i<12;i++){
            int x=(i%2==0?12:330)+random.Next(46),y=125+i*22+random.Next(17);
            if(season==1)BitmapGlyph(g,"..#../#.#.#/.###./#####/.###./#.#.#/..#..",x,y,1,H(0xbab9ec));
            if(season==2)BitmapGlyph(g,".#.....#./.##...##./#########/.#######./..#####../....#....",x,y,2,H(0xe38d68));
            if(season==3)BitmapGlyph(g,".##./####/####/.##.",x,y,2,Blush);
            if(season==4)Star(g,x,y,4,Gold);
        }
    }
    void LoadAtelier(){
        atmosphere=ReadAtelier(StyleFile)!="off";
        WatchCursor(this);
        lastMode=ReadAtelier(ModeFile);
        skyTheme=atmosphere?SkyTheme(DateTime.Now):0;
        // Render each planet palette once on first use, then reuse it.
        stars=new Timer {Interval=MagicStep*4};
        stars.Tick+=delegate{
            if(!EffectsActive()){SyncAtmosphere();return;}
            AdvanceMagic(stars.Interval/MagicStep);
            if(bar!=null && bar.Visible)bar.Invalidate();
        };
        Activated+=delegate{SyncAtmosphere();};
        Deactivate+=delegate{StopEffects();};
        Resize+=delegate{SyncAtmosphere();};
        VisibleChanged+=delegate{SyncAtmosphere();};
    }

    // Keep a single timer. Only the small active sprite gets a faster refresh.
    void MagicInterval(){
        stars.Interval=MagicStep*(spell==Spell.None?4:battery || working?2:1);
    }
    Rectangle SpellBounds(){
        if(spell==Spell.None)return Rectangle.Empty;
        if(spell==Spell.Comet)return new Rectangle(96,122,226,66);
        if(spell==Spell.Heart)return new Rectangle(209,338,68,88);
        return Rectangle.Intersect(SkyArea,new Rectangle(spellPoint.X-44,spellPoint.Y-44,88,88));
    }
    void BeginSpell(Spell next,Point point){
        if(spell!=Spell.None)Invalidate(SpellBounds());
        spell=next;spellPoint=point;spellFrame=0;
        if(spell!=Spell.None)Invalidate(SpellBounds());
        MagicInterval();
    }
    void AdvanceMagic(int steps){
        starPhase+=steps;
        if(starPhase>=4){
            starPhase-=4;
            glow=(glow+1)%12;
            if(catTicks>0 && --catTicks==0)Invalidate(new Rectangle(0,112,Split,48));
            if(glow==0 && !preview) {
                UpdateSky();
                battery=SystemInformation.PowerStatus.PowerLineStatus==PowerLineStatus.Offline;
            }
            Invalidate(FirstStar);Invalidate(SecondStar);
        }
        if(spell!=Spell.None){
            spellFrame+=steps;
            if(spellFrame>=(spell==Spell.Comet?28:spell==Spell.Heart?21:17) ||
               (spell==Spell.Comet && (working || battery)))BeginSpell(Spell.None,Point.Empty);
            else Invalidate(SpellBounds());
        } else if(!working && !battery && catTicks==0 && (cometDelay-=steps)<=0) {
            cometDelay=232;
            BeginSpell(Spell.Comet,Point.Empty);
        }
    }

    // Hand-drawn cells on the same 197 × 259 grid as WitchPixels.
    static void Glint(Graphics g,int x,int y,int r,Color color){
        if(r<0)return;
        if(r>0){
            Fill(g,color,x-r,y,2*r+1,1);
            Fill(g,color,x,y-r,1,2*r+1);
            if(r>=3)Fill(g,color,x-1,y-1,3,3);
        }
        Fill(g,r==0?color:Pale,x,y,1,1);
    }
    static void Comet(Graphics g,int t){
        // The streak lands exactly on a star in the night plate.
        int x=143-4*Math.Min(t,22),y=64+Math.Min(t,22);
        int tail=Math.Min(19,Math.Min(3+t*4,(27-t)*4));
        for(int i=1;i<tail;i++) {
            if(i>12 && (i+t)%3==0)continue;
            Fill(g,i<5?Gold:i<10?Blush:Lilac,x+i,y-i/4,1,1);
            if(i<7)Fill(g,i<3?Pale:Ice,x+i,y-i/4+1,1,1);
        }
        if(t>3 && t<23) {
            Glint(g,x+10,y+1,0,Blush);
            Glint(g,x+15,y-6,0,Lilac);
        }
        Glint(g,x,y,t<22?Math.Min(t+1,2):27-t,Gold);
    }
    static readonly Point[] Ears={
        new Point(-12,-9),new Point(-4,-5),new Point(4,-5),new Point(12,-9),
        new Point(12,3),new Point(6,8),new Point(-6,8),new Point(-12,3)
    };
    static void Constellation(Graphics g,Point at,int t){
        int x=at.X/2,y=at.Y/2;
        if(t<4)Glint(g,x,y,3-t,Gold);
        int span=Math.Min(6,t+1)+Math.Max(0,t-12);
        for(int i=0;i<Ears.Length;i++){
            Point a=Ears[i],b=Ears[(i+1)%Ears.Length];
            int sx=x+a.X*span/6,sy=y+a.Y*span/6;
            if(t>=3 && t<=12) {
                int dx=x+b.X*span/6-sx,dy=y+b.Y*span/6-sy;
                int n=Math.Max(Math.Abs(dx),Math.Abs(dy));
                for(int u=2;u<n-1;u+=2)Fill(g,Lilac,sx+dx*u/n,sy+dy*u/n,1,1);
            }
            int ray=t<3?0:t<13?((t+i)%5==0?2:1):15-t+(i%2);
            Glint(g,sx,sy,ray,i%3==0?Gold:Blush);
        }
        if(t>=5 && t<=12) {
            Fill(g,Gold,x-5,y,2,2);
            Fill(g,Gold,x+4,y+(t==9?1:0),2,t==9?1:2);
            Fill(g,Ice,x,y+2,1,1);
        }
    }
    static void Heart(Graphics g,int t){
        int x=122+(t<9?-t/3:(t-9)/2-3),y=204-t;
        if(t<3 || t>=17)Glint(g,x,y,t<3?t+1:20-t,Blush);
        else {
            BitmapGlyph(g,".###...###./#####.#####/###########/###########/.#########./..#######../...#####.../....###..../.....#.....",x,y,1,H(0x581650));
            BitmapGlyph(g,".##...##./####.####/#########/.#######./..#####../...###.../....#....",x,y,1,Ice);
            Fill(g,Pale,x-3,y-2,2,1);
            Fill(g,Blush,x-3,y-1,1,1);
        }
        Glint(g,x-9,y+3,2-Math.Abs(t-7)/3,Gold);
        Glint(g,x+8,y-4,2-Math.Abs(t-13)/3,Lilac);
    }
    void DrawMagic(Graphics g){
        if(spell==Spell.None)return;
        var saved=g.Save();
        try {
            g.SetClip(SpellBounds(),System.Drawing.Drawing2D.CombineMode.Intersect);
            g.ScaleTransform(2,2);
            if(spell==Spell.Comet)Comet(g,spellFrame);
            else if(spell==Spell.Heart)Heart(g,spellFrame);
            else Constellation(g,spellPoint,spellFrame);
        } finally {g.Restore(saved);}
    }
    void SkyClick(Point p){
        if(!SkyArea.Contains(p) || CatAt(p) || !EffectsActive())return;
        UpdateAtelier(false);
        if(!stars.Enabled)SyncAtmosphere();
        if(stars.Enabled)BeginSpell(Spell.Constellation,p);
    }
    void UpdateSky(){
        int key=atmosphere?SkyTheme(DateTime.Now):0;
        if(key==skyTheme || libraryScene==null)return;
        skyTheme=key;
        scene.Dispose();libraryScene.Dispose();
        scene=Scene();libraryScene=Scene(true);
        Invalidate(new Rectangle(0,0,Split,BottomY));
    }
    int Pose(){
        if(preview && forcedPose>=0)return forcedPose;
        if(working){
            if(action=="prepare" || ((action=="install" || preparingForPlay) &&
                (atelierKey=="install_compile" || atelierKey.StartsWith("install_shader",StringComparison.Ordinal))))return 4;
            if(action=="install" || preparingForPlay || action=="repair" || action=="update")return 3;
            if(presenceMode=="host" || presenceMode=="join")return 6;
            if(action!=null && (action.EndsWith("host") || action.EndsWith("join")))return 5;
        }
        if(!working && atelierKey=="familiar")return 8;
        if(portraitResult>=0)return portraitResult;
        if(setup!=null && setup.Visible)return 3;
        string pad=AtelierPadBrand();
        return pad=="playstation"?1:pad=="nintendo"?2:pad=="xbox"?0:9;
    }
    void RefreshPortrait(){
        int next=Pose();
        if(next==lastPose)return;
        lastPose=next;
        Invalidate(new Rectangle(0,112,Split,BottomY-112));
    }
    void DrawPortrait(Graphics g){
        int state=Pose();
        var portrait=portraits[state] ?? (portraits[state]=WitchPixels.Draw(state));
        // Explicit pixel bounds keep the cat and its hit area aligned even
        // if the backing bitmap and the display report different DPIs.
        g.DrawImage(portrait,new Rectangle(PortraitLeft,PortraitTop,portrait.Width,portrait.Height),
                    0,0,portrait.Width,portrait.Height,GraphicsUnit.Pixel);
        if(stars!=null && stars.Enabled){
            Star(g,136,157,4+Math.Abs(glow-6),Pale);
            Star(g,350,196,8-Math.Abs(glow-6),Gold);
            DrawMagic(g);
        }
        if(catTicks>0){
            Tile(g,Edge,77,118,240,35,6);Tile(g,Footer,78,119,238,33,5);
            TextRenderer.DrawText(g,"Мур-р-р… С тобой уютнее.",Font,new Rectangle(78,119,238,32),Gold,Mid|TextFormatFlags.HorizontalCenter);
        }
    }
    void SetAtmosphere(bool enabled){
        if(atmosphere==enabled)return;
        atmosphere=enabled;
        atmosphereButton.Text=enabled?"Атмосфера  ·  вкл":"Атмосфера  ·  выкл";
        if(!WriteAtelier(StyleFile,enabled?"on":"off"))
            AtelierPrompt.Ask(this,"Параметр ателье изменён до закрытия окна. Не удалось сохранить его в папке лаунчера.",Brand);
        UpdateSky();
        SyncAtmosphere();
        RefreshPointer();
    }
    void SetInGame(bool value){
        inGame=value;
        if(atelierTimer!=null)atelierTimer.Enabled=!value;
        PauseAtelierInput(value);
        SyncAtmosphere();
    }
    bool EffectsActive(){
        return atmosphere && !preview && !inGame && !IsDisposed && !Disposing && Visible && ContainsFocus && WindowState!=FormWindowState.Minimized;
    }
    void SyncAtmosphere(){
        if(stars==null)return;
        if(!EffectsActive()){StopEffects();return;}
        UpdateSky();
        battery=SystemInformation.PowerStatus.PowerLineStatus==PowerLineStatus.Offline;
        MagicInterval();
        stars.Start();
    }
    void StopEffects(){
        if(stars!=null && stars.Enabled){
            stars.Stop();
            BeginSpell(Spell.None,Point.Empty);
            Invalidate(FirstStar);Invalidate(SecondStar);
        }
        if(catTicks>0){
            catTicks=0;
            if(purr!=null)purr.Stop();
            Invalidate(new Rectangle(0,112,Split,48));
        }
    }
    bool CatAt(Point p){
        if(!atmosphere || inGame)return false;
        var bounds=WitchPixels.CatBounds(Pose());
        bounds.Offset(PortraitLeft,PortraitTop);
        return bounds.Contains(p);
    }
    protected override void OnMouseDown(MouseEventArgs e){
        base.OnMouseDown(e);
        if(e.Button!=MouseButtons.Left || !CatAt(e.Location))return;
        if(atelierKey=="familiar")UpdateAtelier(false);
        if(preview || catTicks>5)return;
        SyncAtmosphere();
        if(!stars.Enabled)return;
        catTicks=7;
        BeginSpell(Spell.Heart,e.Location);
        Invalidate(new Rectangle(0,112,Split,48));
        try{
            if(purr==null){sound=PurrClip();purr=new SoundPlayer(sound);}
            purr.Play();
        }catch(InvalidOperationException){}catch(IOException){}catch(TimeoutException){}
    }
    static MemoryStream PurrClip(){
        const int sr=16000,n=12320;
        var data=new MemoryStream();
        using(var w=new BinaryWriter(data,Encoding.ASCII,true)){
            w.Write(Encoding.ASCII.GetBytes("RIFF"));w.Write(36+n*2);
            w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));w.Write(16);w.Write((short)1);
            w.Write((short)1);w.Write(sr);w.Write(sr*2);w.Write((short)2);w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data"));w.Write(n*2);
            var rnd=new Random(18);
            double f=0,air=0;
            for(int i=0;i<n;i++){
                double t=(double)i/sr;
                f+=2*Math.PI*(24.5+2.2*Math.Sin(8*t))/sr;
                air=.84*air+.16*(rnd.NextDouble()*2-1);
                double env=Math.Sin(Math.PI*i/n)*(.58+.42*Math.Cos(f));
                w.Write((short)(env*(1800*Math.Sin(5*f)+900*Math.Sin(7*f)+2700*air)));
            }
        }
        data.Position=0;return data;
    }
    [StructLayout(LayoutKind.Sequential)]struct IconInfo { public int Icon,X,Y; public IntPtr Mask,Color; }
    [DllImport("user32.dll")]static extern bool GetIconInfo(IntPtr icon,out IconInfo info);
    [DllImport("user32.dll")]static extern IntPtr CreateIconIndirect(ref IconInfo info);
    [DllImport("user32.dll")]static extern bool DestroyCursor(IntPtr cursor);
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);

    // The parent loses focus to its own modal forms. Stop the animations then,
    // but choose the pointer for each launcher HWND independently of focus.
    readonly ConditionalWeakTable<Control,WandWindow> wandWindows=new ConditionalWeakTable<Control,WandWindow>();
    void WatchCursor(Control c) {
        WandWindow existing;
        if(wandWindows.TryGetValue(c,out existing))return;
        wandWindows.Add(c,new WandWindow(this,c));
        if(c is Form && c!=this)c.Paint+=PaintDialogTrim;
        if(c is ListBox || c is ComboBox || (c is TextBox && ((TextBox)c).Multiline)){
            c.HandleCreated+=delegate{ThemeScroll(c);};
            if(c.IsHandleCreated)ThemeScroll(c);
        }
        c.ControlAdded+=delegate(object sender,ControlEventArgs e){WatchCursor(e.Control);};
        foreach(Control child in c.Controls)WatchCursor(child);
    }
    Cursor PointerFor(Control c) {
        // inGame also covers room setup and shader preparation. The game
        // window itself never registers a WandWindow.
        if(!atmosphere || preview || IsDisposed || Disposing)return null;
        var key=c as Key;
        if(key!=null && key.Caption)return Cursors.Default;
        if(wand==null)MakeWand();
        return wand;
    }
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    void RefreshPointer() {
        // A click can toggle the setting without moving the mouse. Do not
        // change another window's pointer if focus already passed to the game.
        if(preview || !ContainsFocus || !Visible)return;
        var c=Control.FromHandle(WindowFromPoint(Control.MousePosition));
        if(c!=null && c.FindForm()==this)Cursor.Current=PointerFor(c)??c.Cursor;
    }
    sealed class WandWindow : NativeWindow {
        readonly OrbitalsPC app;
        readonly Control control;
        WandWindow popup;
        [StructLayout(LayoutKind.Sequential)] struct ComboInfo {
            public int Size;
            public Rectangle Item,Button;
            public int State;
            public IntPtr Combo,Edit,List;
        }
        [DllImport("user32.dll")] static extern bool GetComboBoxInfo(IntPtr combo,ref ComboInfo info);
        internal WandWindow(OrbitalsPC owner,Control target,bool list=false) {
            app=owner;control=target;
            if(list)return;
            control.HandleCreated+=delegate{Attach();};
            control.HandleDestroyed+=delegate{
                if(popup!=null && popup.Handle!=IntPtr.Zero)popup.ReleaseHandle();
                if(Handle!=IntPtr.Zero)ReleaseHandle();
            };
            if(control is ComboBox)((ComboBox)control).DropDown+=delegate{AttachList();};
            if(control.IsHandleCreated)Attach();
        }
        void Attach() {
            AssignHandle(control.Handle);
            if(control is ComboBox)AttachList();
        }
        void AttachList() {
            // A dropdown list is a separate native popup, outside Controls.
            var info=new ComboInfo{Size=Marshal.SizeOf(typeof(ComboInfo))};
            if(!GetComboBoxInfo(Handle,ref info) || info.List==IntPtr.Zero || info.List==Handle)return;
            if(popup==null)popup=new WandWindow(app,control,true);
            if(popup.Handle==info.List)return;
            if(popup.Handle!=IntPtr.Zero)popup.ReleaseHandle();
            popup.AssignHandle(info.List);
        }
        protected override void WndProc(ref Message m) {
            // The artwork is a caption for native drag/snap. Keep that handling
            // intact and cast only when Windows returns without moving the form.
            if(control==app && m.Msg==0xA1 && m.WParam==(IntPtr)2 && !app.preview && app.atmosphere && !app.inGame){
                Point p=app.PointToClient(new Point(unchecked((int)m.LParam.ToInt64())));
                Rectangle before=app.Bounds;
                base.WndProc(ref m);
                if(!app.IsDisposed && app.Bounds==before)app.SkyClick(p);
                return;
            }
            // WM_SETCURSOR is sent directly, bypassing WinForms message filters.
            // Include the draggable artwork, but never handle a foreign HWND.
            if(m.Msg==0x20 && m.WParam==Handle) {
                var cursor=app.PointerFor(control);
                if(cursor!=null) {
                    Cursor.Current=cursor;
                    m.Result=(IntPtr)1;
                    return;
                }
            }
            base.WndProc(ref m);
        }
    }

    void MakeWand(){
        using(var b=new Bitmap(32,32)){
            using(var g=Graphics.FromImage(b)){
                for(int i=0;i<10;i++)Fill(g,Ink,7+i*2,7+i*2,6,6);
                for(int i=0;i<10;i++)Fill(g,i%3==0?Ice:Lilac,8+i*2,8+i*2,3,3);
                Star(g,7,7,7,Ink);Star(g,7,7,6,Gold);Star(g,7,7,3,Pale);
                Star(g,21,5,3,Blush);
            }
            IntPtr h=b.GetHicon();
            try{
                IconInfo info;
                if(!GetIconInfo(h,out info))return;
                try{
                    info.Icon=0;info.X=info.Y=6;
                    wandHandle=CreateIconIndirect(ref info);
                    if(wandHandle!=IntPtr.Zero)wand=new Cursor(wandHandle);
                } finally {DeleteObject(info.Mask);DeleteObject(info.Color);}
            } finally {DestroyIcon(h);}
        }
    }
    void DisposeAtelier(){
        StopAtelierInput();
        StopEffects();
        if(stars!=null){stars.Dispose();stars=null;}
        if(purr!=null){purr.Dispose();purr=null;}
        if(sound!=null){sound.Dispose();sound=null;}
        if(wand!=null){
            var active=Cursor.Current;
            if(active!=null && active.Handle==wandHandle)Cursor.Current=Cursors.Default;
            wand.Dispose();wand=null;
        }
        if(wandHandle!=IntPtr.Zero){DestroyCursor(wandHandle);wandHandle=IntPtr.Zero;}
        for(int i=0;i<portraits.Length;i++)if(portraits[i]!=null){portraits[i].Dispose();portraits[i]=null;}
    }
    void PreviewAtelier(){
        if(!preview)return;
        for(int i=0;i<portraits.Length;i++){forcedPose=i;Snapshot("pose-"+i);}
        forcedPose=-1;
    }
}
