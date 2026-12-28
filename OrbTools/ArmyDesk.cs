// Hex3lune's WitchWare. Independent library entry. AGPL-3.0.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    GameTile armyTile;
    Icon armyIcon;
    Bitmap armyBackdrop;
    int armyTheme=-1;
    // Banner on the same nine-row grid and baseline as the Orbitals page.
    static readonly string[] ArmyLetters={
        "..###../.#####./###.###/##...##/##...##/#######/#######/##...##/##...##",
        "######./#######/##...##/##...##/######./#####../##.###./##..###/##...##",
        "##.....##/###...###/####.####/#########/##.###.##/##..#..##/##.....##/##.....##/##.....##",
        "##....##/##....##/.##..##./.######./..####../...##.../...##.../...##.../...##...",
        ".#####./#######/##...##/##...##/##...##/##...##/##...##/#######/.#####.",
        "######/######/##..../##..../#####./#####./##..../##..../##....",
        "########/########/...##.../...##.../...##.../...##.../...##.../...##.../...##...",
        "##.....##/##.....##/##.....##/##..#..##/##..#..##/##.###.##/##.###.##/.###.###./.##...##.",
        ".#####./#######/##...##/##...##/##...##/##...##/##...##/#######/.#####."
    };
    Bitmap ArmySky(){
        if(armyBackdrop==null || armyTheme!=skyTheme){
            if(armyBackdrop!=null)armyBackdrop.Dispose();
            armyTheme=skyTheme;
            armyBackdrop=Scene(false,true);
        }
        return armyBackdrop;
    }
    Panel armyPage,armyBar;
    Key armyReturn,armyHelp,armyFooterDiscord;
    Label armyFoot;
    string armySection="",armyRoot="",armySource="",armyTarget="",armyTu="";
    const string ArmyKey=@"\Games\ArmyOfTwo";
    bool ArmyVisible {get{return armyPage!=null && armyPage.Visible;}}
    static Bitmap ArmyCover(){
        using(var bg=Army.Resource("ArmyCover.jpg"))
        using(var fg=Army.Resource("ArmyLogo.png"))
        using(var photo=Image.FromStream(bg))
        using(var logo=Image.FromStream(fg)){
            var art=new Bitmap(448,180);
            using(var g=Graphics.FromImage(art)){
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.DrawImage(photo,new Rectangle(0,0,448,180),0,0,photo.Width,photo.Height,GraphicsUnit.Pixel);
                // The card is named after the game. Keep only the title in the central band.
                g.DrawImage(logo,new Rectangle(168,67,112,46),0,0,logo.Width,(int)(logo.Height*.804),GraphicsUnit.Pixel);
            }
            return art;
        }
    }
    void BuildArmy(){
        using(var stream=Army.Resource("ArmyOfTwo.ico"))
        using(var icon=new Icon(stream,32,32))armyIcon=(Icon)icon.Clone();
        FormClosed+=delegate{if(armyIcon!=null)armyIcon.Dispose();if(armyBackdrop!=null)armyBackdrop.Dispose();};
        armyPage=new Panel{Bounds=new Rectangle(AreaX,39,AreaW,469),BackColor=Ink,Visible=false};
        armyBar=new Panel{Bounds=new Rectangle(1,BottomY,934,63),BackColor=Footer,Visible=false};
        Controls.Add(armyPage);Controls.Add(armyBar);
        armyReturn=Btn(armyBar,"В библиотеку",21,9,175,44,PanelColor,()=>{
            if(working)return;
            if(armySection=="network" || armySection=="more" || armySection=="address" || armySection=="entry")Library();
            else ArmyBack();
        },"back");
        armyFoot=TextAt(armyBar,"",206,13,518,37,14,Muted);
        armyFoot.TextAlign=ContentAlignment.MiddleCenter;
        armyHelp=Btn(armyBar,"Справка  ·  F1",734,9,180,44,PanelColor,ArmyGuide,"guide");
        armyFooterDiscord=Btn(armyBar,"Ожидание Discord",18,10,277,43,PanelColor,DiscordOptions,"discord");
        armyFooterDiscord.Visible=false;
        armyFooterDiscord.AccessibleDescription="Приглашения и открытие лаунчера из Discord";
        tips.SetToolTip(armyFooterDiscord,"Открывать WitchWare при входе из Discord");
    }
    void HideArmy(){
        if(armyPage==null)return;
        armyBar.Visible=armyPage.Visible=false;
        if(Icon==armyIcon)Icon=launcherIcon;
        armySection="";armyWork=null;armyJob="";
    }
    static string ArmyLocation(){
        var portable=Path.Combine(LauncherDirectory,Army.Folder);
        var pending=Stored(ArmyKey,"Destination");
        foreach(var p in new[]{Army.Paused(pending)?pending:"",SavedFolder(Army.Id),portable,pending}){
            if(String.IsNullOrEmpty(p))continue;
            try{var dir=LocalPath(p,true); if(Army.Managed(dir))return dir;}catch{}
        }
        return "";
    }
    void UpdateArmyTile(){
        if(!preview)armyRoot=ArmyLocation();
        armyTile.Ready=preview || Army.Ready(armyRoot);
        armyTile.Paused=!preview && Army.Paused(armyRoot);
        armyTile.Refreshable=!preview && !armyTile.Ready && Army.CanRefresh(armyRoot);
        armyTile.Invalidate();
    }
    void OpenArmy(){
        if(working)return;
        selectedGame=armyTile;
        UpdateArmyTile();
        library.Visible=libraryBar.Visible=false;
        title.Visible=setup.Visible=home.Visible=footer.Visible=toolsBar.Visible=settingsButton.Visible=hint.Visible=false;
        Text=Brand+"  ·  "+Army.Title;
        armyPage.Visible=armyBar.Visible=true;
        armyBar.BringToFront();armyPage.BringToFront();
        Icon=armyIcon??launcherIcon;
        gameBadge.Visible=false;
        if(armyTile.Ready)ArmyHome();
        else if(armyTile.Refreshable)ArmyUpgrade();
        else ArmySetup();
        Invalidate();
    }
    void ArmyBack(){
        if(working)return;
        if(armySection=="more" || (armySection=="entry" && armyOrigin=="network"))ArmyNetwork();
        else if(armySection=="address" || armySection=="entry")ArmyMore();
        else if(armySection=="preferences")ArmyAfterSettings();
        else if(armySection=="home" || (armySection=="setup" && !armyTile.Ready))Library();
        else if(armyTile.Ready)ArmyHome();else ArmySetup();
    }
    void ArmyClear(string page,string heading,string note="Army of Two   ·   2008   ·   TU2   ·   OpenPortroid / ReXGlue"){
        AcceptButton=null;
        armySection=page;
        if(!working){
            armyWork=null;armyJob="";
            Text=Brand+"  ·  "+Army.Title;
        }
        armyPage.SuspendLayout();
        while(armyPage.Controls.Count>0)armyPage.Controls[0].Dispose();
        armyFoot.Text=note;
        armyReturn.Text=page=="home" || page=="network" || page=="more" || page=="entry" ||
            page=="address" || (page=="setup" && !armyTile.Ready)?"В библиотеку":"К игре";
        armyReturn.Enabled=armyReturn.Visible=!working;
        bool network=page=="network" || page=="more" || page=="entry" || page=="address";
        armyFooterDiscord.Visible=network;
        armyReturn.Utility=network;
        if(network){
            armyReturn.Text="Библиотека";
            armyReturn.SetBounds(784,10,144,43);
            armyHelp.SetBounds(620,10,157,43);
            armyFoot.SetBounds(299,13,317,37);
            armyFooterDiscord.Text=discord.Text;
        }else{
            armyReturn.SetBounds(21,9,175,44);
            armyHelp.SetBounds(734,9,180,44);
            armyFoot.SetBounds(206,13,518,37);
        }
        armyHelp.Enabled=true;
        if(page=="home" && armyIcon!=null){
            var emblem=new PictureBox{Bounds=new Rectangle(3,6,36,36),TabStop=false,BackColor=Ink};
            emblem.Paint+=delegate(object s,PaintEventArgs e){e.Graphics.DrawIcon(armyIcon,new Rectangle(2,2,32,32));};
            armyPage.Controls.Add(emblem);
            ArmyText(heading,44,0,AreaW-202,47,28,Pale,true);
        }else ArmyText(heading,0,0,AreaW,47,heading.Length>27?24:28,Pale,true);
    }
    Label ArmyText(string text,int x,int y,int w,int h,float size,Color color,bool bold=false){
        var label=TextAt(armyPage,text,x,y,w,h,size,color,bold);
        label.TextAlign=ContentAlignment.MiddleLeft;
        return label;
    }
    void ArmyFinish(Control focus){
        armyPage.ResumeLayout(true);
        if(focus!=null)focus.Select();
        ArmyPresenceChanged();
    }
    void ArmyArt(int top,int height){
        var panel=new PictureBox{Bounds=new Rectangle(4,top,448,height),BackColor=Ink,TabStop=false};
        panel.Paint+=delegate(object sender,PaintEventArgs e) {
            var g=e.Graphics;
            g.DrawImage(armyTile.Art,new Rectangle(0,0,448,height),0,(180-height)/2,448,height,GraphicsUnit.Pixel);
            for(int i=0;i<3;i++){
                int w=9-3*i;
                Fill(g,Ink,0,i*3,w,3);Fill(g,Ink,448-w,i*3,w,3);
                Fill(g,Ink,0,height-i*3-3,w,3);Fill(g,Ink,448-w,height-i*3-3,w,3);
            }
        };
        armyPage.Controls.Add(panel);
    }
    void ArmyHome(){
        if(working)return;
        Army.Video v;
        try{v=new Army.Video(preview?null:armyRoot);}
        catch(Exception e){ArmySetup(e.Message);return;}
        ArmyClear("home",Army.Title);
        Btn(armyPage,"Настройки",AreaW-148,3,148,42,PanelColor,()=>ArmyPreferences(0),"gear");
        ArmyArt(57,162);
        var mode=ArmyText(v.Size+"    ·    "+v.Fps+" FPS    ·    Русский",0,226,AreaW,30,16,Lilac,true);
        mode.TextAlign=ContentAlignment.MiddleCenter;
        var play=Btn(armyPage,"На одном ПК",0,269,222,54,Ice,()=>ArmyLaunch("solo",""),"offline");
        Btn(armyPage,"Играть по сети",234,269,222,54,PanelColor,ArmyNetwork,"web");
        ArmyText("Кампания в одиночку, на разделённом экране\nили вдвоём по коду комнаты.",1,332,AreaW-1,53,16,Muted);
        Btn(armyPage,"Клавиши  ·  F9",0,404,166,45,PanelColor,ShowControlGuide,"keyboard");
        Btn(armyPage,"Файлы",176,404,128,45,PanelColor,ArmyService,"folder");
        Btn(armyPage,"Профиль",314,404,142,45,PanelColor,ArmyProfile,"file");
        ArmyFinish(play);
    }
    void ArmyProfile(){
        if(preview || working)return;
        try {
            string path=Army.Child(armyRoot,"profile");
            if(Directory.Exists(path))Open(path);
            else AtelierPrompt.Ask(this,"Профиль появится после первого запуска Army of Two.",Army.Title);
        } catch(Exception e){ArmyProblem(e);}
    }
    void ArmyService(){
        ArmyClear("service","Файлы игры");
        ArmyText("Папка Army of Two",0,68,AreaW,26,17,Blush,true);
        var field=PathBox(armyPage,"Путь к установленной игре",0,102,AreaW);
        field.Text=preview?@"D:\Games\Army of Two":armyRoot;
        field.ReadOnly=true;
        var open=Btn(armyPage,"Открыть папку",0,150,222,47,PanelColor,()=>{if(!preview)Open(armyRoot);},"folder");
        Btn(armyPage,"Проверить файлы",234,150,222,47,Ice,()=>ArmyFiles(true),"done");
        ArmyText("Проверка сверит игровые файлы, обновление TU2\nи модуль запуска. Настройки и сохранения останутся\nбез изменений.",0,212,AreaW,83,16,Muted);
        ArmyText("Восстановление",0,311,AreaW,27,17,Blush,true);
        ArmyText("Выберите скачанную трилогию. Лаунчер заменит\nтолько повреждённые или устаревшие файлы.",0,344,AreaW,47,15,Muted);
        Btn(armyPage,"Восстановить из трилогии",0,403,AreaW,46,PanelColor,()=>ArmySetup(),"gear");
        ArmyFinish(open);
    }
    TextBox armyPath,armyInstallTo;
    Label armySetupStatus,armyUpdateStatus;
    Key armyChooseTu;
    string DefaultArmyTarget(){
        if(!String.IsNullOrEmpty(armyRoot))return armyRoot;
        string folder=LauncherDirectory.TrimEnd('\\');
        if(HasInstall(Root) && Army.Overlap(folder,Root)){
            var parent=Directory.GetParent(Root.TrimEnd('\\'));
            if(parent!=null)folder=parent.FullName;
        }
        return Path.Combine(folder,Army.Folder);
    }
    void ArmySetup(string reason=""){
        bool paused=armyTile.Paused,installed=armyTile.Ready;
        string heading=installed?"Восстановление":paused?"Продолжить установку":"Установка";
        ArmyClear("setup",heading+"  ·  Army of Two","2008   ·   Европа   ·   4541084C   ·   6,5 ГБ свободного места");
        ArmyText("1   Папка скачанной трилогии",0,61,AreaW,27,17,Blush,true);
        armyPath=PathBox(armyPage,"Путь к трилогии",1,100,329);
        armyPath.Text=preview?@"D:\Games\Army of Two 1-3 (2008-2013)1":armySource!=""?armySource:Stored(ArmyKey,"Source");
        var source=Btn(armyPage,"Обзор",341,91,115,41,PanelColor,()=>{
            var path=PickLocation(this,"Папка Army of Two 1-3 или первая часть в ней",armyPath.Text,false);
            if(path!=null){armyPath.Text=path;ArmyCheckSource();}
        },"folder");
        ArmyText("2   Куда установить первую часть",0,146,AreaW,27,17,Blush,true);
        armyInstallTo=PathBox(armyPage,"Папка установки",1,186,329);
        armyInstallTo.Text=preview?@"D:\WitchWare\Army of Two":armyTarget!=""?armyTarget:DefaultArmyTarget();
        var dest=Btn(armyPage,"Обзор",341,177,115,41,PanelColor,()=>{
            var path=PickLocation(this,"Выберите отдельную папку для установки Army of Two",armyInstallTo.Text,true);
            if(path!=null)armyInstallTo.Text=path;
        },"folder");
        if(installed || paused){armyInstallTo.ReadOnly=true;dest.Enabled=false;}
        armyUpdateStatus=ArmyText("Обновление TU2",0,238,AreaW,30,17,Blush,true);
        armyChooseTu=Btn(armyPage,"Выбрать TU2",281,231,175,42,PanelColor,()=>{
            using(var d=new OpenFileDialog{Title="Обновление TU2 для Army of Two (EU)",CheckFileExists=true,
                Filter="Обновление EU|TU_12K222C*|Все файлы|*.*",RestoreDirectory=true,DereferenceLinks=false}){
                if(d.ShowDialog(this)!=DialogResult.OK)return;
                armyTu=d.FileName;
                ArmyCheckSource();
            }
        },"folder");
        armySetupStatus=ArmyText("",1,276,455,106,15,Muted);
        armyPath.AllowDrop=true;
        armyPath.DragEnter+=delegate(object sender,DragEventArgs e){
            if(e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;
        };
        armyPath.DragDrop+=delegate(object sender,DragEventArgs e){
            var paths=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(paths!=null && paths.Length==1){armyPath.Text=paths[0];ArmyCheckSource();}
        };
        armyPath.Leave+=delegate{ArmyCheckSource();};
        armyInstallTo.Leave+=delegate{ArmyCheckSource();};
        armyPath.TextChanged+=delegate{armySetupStatus.Text="";};
        ArmyCheckSource();
        if(reason.Length>0){armySetupStatus.Text=reason;armySetupStatus.ForeColor=Gold;}
        var install=Btn(armyPage,installed?"Восстановить игру":paused?"Продолжить установку":"Установить Army of Two",0,397,AreaW,55,Ice,()=>ArmyFiles(false),"down");
        if(paused && reason==""){
            armyWork=new Army.Work("resume",Army.Work.Paused,0);
            Text=armyWork.Details+"  ·  "+Brand;
        }
        ArmyFinish(armyPath.TextLength==0?source:install);
    }
    void ArmyCheckSource(bool showMissing=false){
        if(working || armySection!="setup")return;
        bool found=false;
        string disc="",problem="";
        if(!preview && !String.IsNullOrWhiteSpace(armyPath.Text)){
            try{disc=Army.FindDisc(armyPath.Text.Trim());}
            catch(Exception e){problem=e.Message;}
        }
        try{
            if(!preview)Army.UpdateFor(armyTu,disc,LauncherDirectory,armyInstallTo.Text.Trim());
            found=!showMissing;
        }catch(Exception e){if(armyTu!="")problem=e.Message;}
        armyChooseTu.Visible=!found;
        armyUpdateStatus.Width=found?AreaW:270;
        armyUpdateStatus.ForeColor=found?H(0x95ead2):Blush;
        armyUpdateStatus.Text=found?(armyTu==""?"Обновление TU2 найдено автоматически":"Обновление TU2 проверено"):"Обновление TU2";
        armySetupStatus.ForeColor=problem.Length>0?Gold:Muted;
        armySetupStatus.Text=problem.Length>0?problem:!found?
            "Лаунчер ищет TU2 рядом с трилогией и своим EXE.\nЕсли обновление хранится в другом месте,\nнажмите «Выбрать TU2».":
            (preview || disc!=""?"Первая часть найдена. Лаунчер проверит каждый файл\nи соберёт версию для ПК в отдельной папке.":
            "Перетащите сюда папку Army of Two 1-3 или выберите\nеё кнопкой «Обзор». Лаунчер соберёт версию для ПК.")+
            "\nФайлы трилогии останутся без изменений.";
    }

    void ArmyGuide(){
        string text;
        if(armySection=="preferences")
            text="Чёткое изображение\nДля 2К и 4К попробуйте TAA и резкость 60 %. Если за движущимися объектами остаётся след, выберите SMAA. FXAA подойдёт для слабых видеокарт.\n\nРезкость применяется после сглаживания. Значение 0 отключает фильтр. На вкладке «Экран» выберите «Меню и текст» → «Авто» или укажите масштаб. В тесных полях игра ограничит увеличение. Значки подстраиваются под устройство. F9 показывает раскладку.\n\nКампания вдвоём\nЛимит FPS должен совпадать у обоих игроков. Разрешение, сглаживание и резкость каждый может выбрать сам.";
        else if(armySection=="setup" || armySection=="service" || armySection=="install")
            text="Установка из трилогии\nВыберите скачанную папку Army of Two 1-3 или папку первой части внутри неё. Лаунчер прочитает данные европейского издания и подготовит игру для Windows. Выберите отдельную пустую папку на диске с 6,5 ГБ свободного места.\n\nОбновление TU2\nЕсли лаунчер не нашёл его рядом с собой или с трилогией, укажите файл TU_12K222C…G1 через «Выбрать TU2».\n\nУстановку можно приостановить. Для продолжения снова выберите Army of Two в библиотеке.";
        else if(armySection=="more" || armySection=="address" || armySection=="entry" ||
                ((armySection=="host" || armySection=="guest") && armyKind!="room"))
            text="Два кода\nВедущий выбирает «Создать комнату» и отправляет первый код напарнику. Напарник выбирает «Присоединиться», вставляет код и отправляет ответ. Ведущий вставляет ответ и нажимает «Подключиться». Сверьте шесть цифр. Передавайте коды только лично.\n\nПо IP\nНужен публичный IPv4 ведущего и доступ к порту 47017 по TCP и UDP.\n\nLAN / VPN\nВ общей сети найдите комнату или введите IPv4 ведущего. Виртуальная LAN потребует прав администратора для Wintun.";
        else
            text="Кампания вдвоём\nНа обоих ПК нужны одинаковые сборка и лимит FPS. Ведущий создаёт комнату и передаёт код лично. Сверьте шесть цифр. Ведущий подтверждает совпадение. Игра запускается на обоих ПК.\n\nВедущий выбирает «Кампания» → «Создать игру» → «Новая миссия». Напарник остаётся в главном меню. Игра подключит его автоматически. Ведущий начинает игру, когда видит оба имени.\n\nЕсли войти автоматически не удалось, оба по очереди выбирают «Кампания» → «Найти игру» с одной картой и сложностью. Ведущий идёт первым.\n\nF9 в лаунчере показывает управление. В игре нажмите F1 или зажмите оба бампера и кнопку паузы на одном геймпаде.";
        AtelierPrompt.Ask(this,text,Army.Title+"   ·   Справка");
    }
    void ArmyProblem(Exception e){
        AtelierPrompt.Ask(this,e.Message,Army.Title,MessageBoxButtons.OK,MessageBoxIcon.Warning);
    }

    Army.Video armyDraft;
    int armySensitivity,armyReverse,armyAim,armyPrompts,armyKeyboard;
    ComboBox ArmyOption(string label,int line,string[] names,int index,Action<int> change){
        ComboBox box=Choice(armyPage,label,111+line*42,188,names);
        box.SelectedIndex=index;
        box.SelectedIndexChanged+=delegate{if(box.SelectedIndex>=0)change(box.SelectedIndex);};
        return box;
    }
    void ArmyAfterSettings(){
        if(armySettingsOrigin=="network")ArmyNetwork();
        else if(armySettingsOrigin=="more")ArmyMore();
        else ArmyHome();
    }
    void ArmyPreferences(int page){
        if(working)return;
        if(armySection!="preferences"){
            armySettingsOrigin=armySection;
            try{
                armyDraft=new Army.Video(preview?null:armyRoot);
                var input=new Army.Config(preview?null:armyRoot,"mapping");
                armySensitivity=input.Index("ao2_mouse_sensitivity",Army.Sense,3);
                armyReverse=input.Index("ao2_mouse_invert_y",Army.OnOff,0);
                armyAim=input.Index("ao2_toggle_aim",Army.OnOff,0);
                armyPrompts=Army.PromptMode(input);
                armyKeyboard=input.Index("keyboard_own_player",Army.OnOff,0);
            }catch(Exception e){ArmyProblem(e);return;}
        }
        ArmyClear("preferences","Настройки  ·  Army of Two","Esc   ·   Вернуться без сохранения");
        var v=armyDraft;
        string[] tabs={"Экран","Графика","Стиль","Ввод"};
        for(int i=0;i<tabs.Length;i++){
            int next=i;
            var tab=Btn(armyPage,tabs[i],i*116,56,108,40,i==page?Ice:PanelColor,()=>{if(page!=next)ArmyPreferences(next);});
            tab.AccessibleDescription=i==page?"Текущий раздел":"Открыть раздел";
        }
        string[] toggle={"Выкл.","Вкл."};
        ComboBox first;
        if(page==0){
            first=ArmyOption("Разрешение",0,new[]{"1280 × 720  ·  HD","1600 × 900","1920 × 1080  ·  Full HD","2560 × 1440  ·  2K / QHD",
                "3200 × 1800","3840 × 2160  ·  4K UHD"},v.Scale,n=>v.Scale=n);
            var rate=ArmyOption("Лимит FPS",1,new[]{"60  ·  Стандарт","120  ·  Плавно","144","200","240"},v.Rate,n=>v.Rate=n);
            tips.SetToolTip(rate,"В сетевой игре лимит FPS должен совпадать у обоих игроков.");
            ArmyOption("Режим экрана",2,new[]{"Полноэкранный","В окне","Окно без рамки"},v.Display,n=>v.Display=n);
            ArmyOption("Верт. синхронизация",3,toggle,v.Sync,n=>v.Sync=n);
            ArmyOption("Счётчик FPS",4,new[]{"Выкл.","Только FPS","Подробный"},v.Meter,n=>v.Meter=n);
            ArmyOption("Контур текста",5,new[]{"Исходный","Мягкий","Контрастный"},v.Contrast,n=>v.Contrast=n);
            var size=ArmyOption("Меню и текст",6,new[]{"Авто  ·  По разрешению","90 %","100 %  ·  Исходный","110 %","120 %","130 %"},v.UiSize,n=>v.UiSize=n);
            tips.SetToolTip(size,"Учитывает размер окна и разрешение. Длинные надписи увеличиваются только до границ панели.");
        }else if(page==1){
            first=ArmyOption("Фильтрация",0,new[]{"Обычная","Анизотропная 16×"},v.Filter,n=>v.Filter=n);
            var anti=ArmyOption("Сглаживание",1,new[]{"Выкл.","FXAA","SMAA","TAA  ·  Темпоральное"},v.Anti,n=>v.Anti=n);
            tips.SetToolTip(anti,"TAA уменьшает мерцание тонких линий в движении. SMAA обрабатывает один кадр за раз.");
            ArmyText("Резкость",0,195,180,40,15,Muted,true);
            var sharp=new PadSlider(100,1,10){Bounds=new Rectangle(187,198,201,34),
                AccessibleName="Резкость изображения",AccessibleDescription="От 0 до 100. После сглаживания, до интерфейса.",
                Value=v.Sharpness};
            var valueLabel=ArmyText(v.Sharpness+" %",388,195,68,40,16,Lilac,true);
            valueLabel.TextAlign=ContentAlignment.MiddleRight;
            sharp.ValueChanged+=delegate{v.Sharpness=sharp.Value;valueLabel.Text=v.Sharpness+" %";};
            tips.SetToolTip(sharp,"Резкость после сглаживания. 0 отключает фильтр. Текст и значки остаются без изменений.");
            armyPage.Controls.Add(sharp);
            ArmyOption("Затенение",3,new[]{"Выкл.","SSAO","HBAO","GTAO"},v.Shade,n=>v.Shade=n);
            ArmyOption("Разрешение теней",4,new[]{"Авто","1024","2048","4096"},v.Shadow,n=>v.Shadow=n);
            ArmyOption("Размытие движения",5,new[]{"Выкл.","Слабое","Сильное"},v.Blur,n=>v.Blur=n);
        }else if(page==2){
            first=ArmyOption("Цвет и свет",0,new[]{"Исходные","Чёткая картинка","Кинематографично"},v.Grade,n=>v.Grade=n);
            ArmyOption("Глубина резкости",1,toggle,v.Dof,n=>v.Dof=n);
            ArmyText("Готовые настройки",0,211,AreaW,30,17,Blush,true);
            string[] presets={"Скорость","Баланс","Ультра"};
            for(int i=0;i<3;i++){
                int value=i;
                bool selected=v.Filter==1 && v.Blur==0 && v.Dof==0 && v.Shadow==i+1 &&
                    v.Shade==(i==2?3:i) && v.Anti==(i==0?1:i==2?3:2) &&
                    v.Grade==(i==2?2:1);
                Btn(armyPage,presets[i],i*155,249,146,42,selected?Ice:PanelColor,()=>{
                    v.Preset(value);ArmyPreferences(2);
                });
            }
            ArmyText("«Ультра» включает TAA, GTAO и тени 4096.\nРезкость, разрешение и лимит FPS сохранятся.",0,307,AreaW,65,15,Muted);
        }else{
            first=ArmyOption("Скорость мыши",0,new[]{"25 %","50 %","75 %","100 %","125 %","150 %","200 %","250 %"},armySensitivity,n=>armySensitivity=n);
            ArmyOption("Инверсия по Y",1,toggle,armyReverse,n=>armyReverse=n);
            ArmyOption("Прицел",2,new[]{"Удерживать","Переключать"},armyAim,n=>armyAim=n);
            ArmyOption("Подсказки",3,new[]{"Авто  ·  По устройству","Клавиатура и мышь","Xbox","PlayStation"},armyPrompts,n=>armyPrompts=n);
            ArmyOption("Клавиатура",4,new[]{"Вместе с геймпадом","Отдельный игрок"},armyKeyboard,n=>armyKeyboard=n);
            ArmyText("«Авто» меняет значки при смене устройства.\nF1 — настройки в игре. F9 — раскладка.",0,334,AreaW,50,15,Muted);
        }
        Btn(armyPage,"Отмена",0,415,187,45,PanelColor,ArmyAfterSettings,"back");
        Btn(armyPage,"Сохранить",199,415,257,45,Ice,()=>{
            if(!preview)try{
                var map=new Army.Config(armyRoot,"mapping");
                map.Set("ao2_mouse_sensitivity",Army.Sense[armySensitivity]);
                map.Set("ao2_mouse_invert_y",Army.OnOff[armyReverse]);
                map.Set("ao2_toggle_aim",Army.OnOff[armyAim]);
                Army.SavePromptMode(map,armyPrompts);
                map.Set("keyboard_own_player",Army.OnOff[armyKeyboard]);
                map.Save();v.Save(armyRoot);
            }catch(Exception e){ArmyProblem(e);return;}
            ArmyAfterSettings();
        },"done");
        ArmyFinish(first);
    }
    Label armyStatus,armyProgress,armyInstructions;
    Key armyCancel,armySubmit;
    TextBox armyInvite;
    TransferMeter armyMeter;
    ArmyPhaseMeter armyFilesMeter;
    Label armyFileCount,armyTime;
    void ArmyWaiting(string mode){
        bool files=mode=="install" || mode=="verify" || mode=="refresh",net=mode=="host" || mode=="guest";
        ArmyClear(mode,files?(mode=="install"?"Установка":mode=="refresh"?"Обновление":"Проверка файлов"):net?"Комната Army of Two":Army.Title);
        if(net)armyFoot.Text=Army.Title+"    ·    "+ArmyMethod(armyKind);
        ArmyArt(59,files?88:109);
        armyStatus=ArmyText(files?"Подготовка файлов":"Проверка игрового модуля…",0,180,AreaW,42,18,Blush,true);
        armyProgress=ArmyText("",0,221,AreaW,41,20,Gold,true);
        armyMeter=new TransferMeter{Bounds=new Rectangle(0,272,AreaW,12),Visible=files};
        armyPage.Controls.Add(armyMeter);
        armyInvite=PathBox(armyPage,"Личное приглашение",1,233,AreaW-2);
        armyInvite.ReadOnly=true;armyInvite.Visible=false;
        armyInstructions=ArmyText(files?(mode=="install"?"Установку можно приостановить и продолжить\nпозже из библиотеки.":"Настройки и прогресс останутся без изменений."):"",
            0,296,AreaW,92,16,Muted);
        if(files){
            armyStatus.SetBounds(0,157,AreaW,36);
            armyProgress.SetBounds(0,194,327,35);
            armyTime=ArmyText("00:00",331,194,125,35,16,Muted,true);
            armyTime.TextAlign=ContentAlignment.MiddleRight;
            armyMeter.SetBounds(0,237,AreaW,12);
            armyMeter.AccessibleName="Общий ход";
            armyFileCount=ArmyText("Подготовка списка файлов…",0,259,AreaW,35,16,Lilac,true);
            armyFilesMeter=new ArmyPhaseMeter{Bounds=new Rectangle(0,302,AreaW,10),AccessibleName="Проверено файлов на этом этапе"};
            armyPage.Controls.Add(armyFilesMeter);
            armyInstructions.SetBounds(0,328,AreaW,62);
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var timer=new System.Windows.Forms.Timer{Interval=500};
            var label=armyTime;
            timer.Tick+=delegate{
                var t=clock.Elapsed;
                if(armyFilesMeter!=null && !armyFilesMeter.IsDisposed && armyFilesMeter.Value<0)armyFilesMeter.Invalidate();
                label.Text=((int)t.TotalMinutes).ToString("00")+":"+t.Seconds.ToString("00");
            };
            label.Disposed+=delegate{timer.Stop();timer.Dispose();};
            if(!preview)timer.Start();
        }
        armySubmit=Btn(armyPage,"Скопировать код",0,407,244,48,Ice,ArmySubmit,"copyreport");
        armySubmit.Visible=false;
        armyAnswer=PathBox(armyPage,"Ответ напарника",1,315,309);
        armyAnswer.MaxLength=8192;armyAnswer.Visible=false;armyAnswer.ShortcutsEnabled=true;
        armyPasteAnswer=Btn(armyPage,"Вставить",320,305,136,44,PanelColor,()=>ArmyPaste(armyAnswer),"copyreport");
        armyPasteAnswer.Visible=false;
        armyReplyHint=ArmyText("",0,352,AreaW,46,15,Muted);
        armyReplyHint.Visible=false;
        armySendAnswer=Btn(armyPage,"Подключиться",0,407,244,48,Ice,ArmySendReply,"join");
        armySendAnswer.Visible=false;
        armyAnswer.TextChanged+=delegate{if(!armyAnswer.Visible)return;
            armySendAnswer.Enabled=Army.Reply(armyAnswer.Text.Trim());
            armyReplyHint.Text=armyAnswer.TextLength==0?"Отправьте код напарнику и дождитесь его ответа.":
                armySendAnswer.Enabled?"Ответ напарника получен.":"Нужен ответ WWA2-J-. Вставьте код целиком.";
            armyReplyHint.ForeColor=armySendAnswer.Enabled?H(0x95ead2):Muted;
            AcceptButton=armySendAnswer.Enabled?armySendAnswer:null;
        };
        armyDiscord=Btn(armyPage,"Открыть в Discord",235,258,221,45,PanelColor,ArmyToggleInvite,"discord");
        armyDiscord.Visible=false;
        armyCancel=Btn(armyPage,mode=="install"?"Пауза":"Отмена",256,407,200,48,PanelColor,()=>ArmyCancel(false),"back");
        if(files && armyWork!=null)ArmyReport(armyWork.Operation,armyWork.All,0,0,0,0);
        ArmyFinish(armyCancel);
    }
    void ArmyInvitation(string code){
        bool answer=Army.Reply(code),two=armyKind=="codes";
        armyStatus.Text=answer?"Отправьте ответ ведущему лично":armyKind=="lan"?"Адрес для подключения":"Передайте код только напарнику";
        armyProgress.Visible=false;
        armyInvite.SetBounds(1,222,AreaW-2,30);
        armyInvite.Visible=true;armyInvite.Text=code;armyInvite.SelectionStart=0;
        armySubmit.Text=armyKind=="lan"?"Копировать IP":"Копировать код";
        armySubmit.Glyph="copyreport";armySubmit.Visible=true;
        if(two && !answer){
            armyStatus.Text="Отправьте код и дождитесь ответа";
            armyInstructions.Visible=false;
            armySubmit.SetBounds(0,258,221,43);
            armyReplyHint.Text="Вставьте ответ напарника и нажмите «Подключиться».";
            armyReplyHint.Visible=armyAnswer.Visible=armyPasteAnswer.Visible=armySendAnswer.Visible=true;
            armySendAnswer.Enabled=false;
        }else if(armyKind=="room"){
            armySubmit.SetBounds(0,258,221,45);
            armyDiscord.Visible=true;
            armyInstructions.SetBounds(0,310,AreaW,83);
            armyInstructions.Text="Напарник выбирает «Войти по коду». У него 3 минуты.\nОтветный код не нужен. Сверьте шесть цифр.";
        }else if(answer){
            armyInstructions.Text="Ведущий вставит ответ и нажмёт «Подключиться».\nЗатем сверьте шесть цифр по голосовой связи.";
        }else if(armyKind=="lan"){
            armyInstructions.Text="Напарник выбирает «LAN / VPN» → «Присоединиться»\nи вводит ваш IPv4 или ищет комнату в общей сети.";
        }else armyInstructions.Text="Код действует 3 минуты. Напарник выбирает\n«Войти по коду». Затем сверьте шесть цифр.";
        armySubmit.Select();
    }
    void ArmySendReply(){
        if(armyRoom==null || !armyAnswer.Visible || !Army.Reply(armyAnswer.Text.Trim()))return;
        try{
            armyRoom.StandardInput.WriteLine(armyAnswer.Text.Trim());
            ArmyHideCodes();
            armyStatus.Text="Подключаемся к напарнику…";
            armyInstructions.Text="Дождитесь шести цифр для сверки.";
        }catch{ArmyCancel(false);}
    }
    void ArmyHideCodes(){
        AcceptButton=null;
        ArmyDisconnectInvite();
        armyAnswer.Visible=armyInvite.Visible=armyPasteAnswer.Visible=armyReplyHint.Visible=false;
        armySendAnswer.Visible=armyDiscord.Visible=armySubmit.Visible=false;
        armyInvite.Clear();armyAnswer.Clear();
        armyInstructions.Visible=true;
        armyInstructions.SetBounds(0,296,AreaW,92);
        armySubmit.SetBounds(0,407,244,48);
    }
    void ArmyDigits(string digits,bool host){
        ArmyHideCodes();
        armyStatus.Text="Сверьте шесть цифр голосом";
        armyProgress.Font=new Font("Segoe UI",28,FontStyle.Bold,GraphicsUnit.Pixel);
        armyProgress.Text=digits.Substring(0,3)+"  "+digits.Substring(3);armyProgress.Visible=true;
        armyInstructions.Text=host?"Если цифры совпали, подтвердите вход.\nЕсли нет, нажмите «Отмена».\nИгра откроется сама. Создайте миссию в «Кампании».":
            "Если цифры разные, нажмите «Отмена».\nВход подтвердит ведущий. Ждите в главном меню.\nИгра сама подключит вас к миссии.";
        armySubmit.Text="Код совпадает";armySubmit.Glyph="done";armySubmit.Visible=host;
        if(host)armySubmit.Select();
    }
    void PreviewArmy(){
        if(!preview)return;
        armyTile.PerformClick();
        Snapshot("army-home");
        ArmySetup();Snapshot("army-repair");
        armyTile.Ready=false;ArmySetup();Snapshot("army-setup");ArmyCheckSource(true);Snapshot("army-tu");
        ArmyWaiting("install");
        armyJob="install";
        ArmyReport(Army.Work.Extract,56,721,1958,3226053366L,Army.DiscBytes);
        armyTime.Text="00:18";Snapshot("army-install");armyTile.Ready=true;
        ArmyHome();ArmyPreferences(0);
        armyDraft.Scale=3;armyDraft.Rate=1;ArmyPreferences(0);Snapshot("army-screen");
        armyDraft.Preset(2);armyDraft.Sharpness=60;
        ArmyPreferences(1);Snapshot("army-graphics");
        var sharp=armyPage.Controls.OfType<PadSlider>().Single();
        sharp.Value=0;if(armyDraft.Sharpness!=0)throw new Exception("Sharpness minimum");
        sharp.Value=100;if(armyDraft.Sharpness!=100)throw new Exception("Sharpness maximum");
        sharp.Value=60;
        ArmyPreferences(2);Snapshot("army-style");
        ArmyPreferences(3);Snapshot("army-input");
        ArmyNetwork();Snapshot("army-network");
        ArmyEntry();Snapshot("army-entry");ArmyEntry("WWA1-"+new string('A',70),true);Snapshot("army-discord");
        ArmyMore();Snapshot("army-other");
        armyOther="ip";ArmyMore();Snapshot("army-ip");
        armyOther="lan";ArmyMore();Snapshot("army-lan");
        ArmyAddress(true);Snapshot("army-ip-host");ArmyAddress(false);Snapshot("army-lan-join");
        ArmyService();Snapshot("army-service");
        armyKind="codes";ArmyWaiting("host");ArmyInvitation("WWA2-H-"+new string('A',41));Snapshot("army-offer");
        ArmyWaiting("guest");ArmyInvitation("WWA2-J-"+new string('B',41));Snapshot("army-answer");
        armyKind="room";ArmyWaiting("host");ArmyInvitation("WWA1-"+new string('A',70));Snapshot("army-share");
        ArmyDigits("008024",true);Snapshot("army-confirm");
        ArmyHideCodes();armyCancel.Visible=false;
        armyStatus.Text="Кампания · Сомали";armyProgress.Text="2560 × 1440  ·  120 FPS";
        armyInstructions.Text=ArmyHints("host");
        Snapshot("army-playing");
        ArmyHome();
        using(var pane=new ControlGuide(this,armyTile,ArmyInputs(),"xbox")){
            pane.Opacity=0;pane.Show(this);Application.DoEvents();
            using(var bm=new Bitmap(pane.Width,pane.Height)){
                pane.DrawToBitmap(bm,new Rectangle(0,0,bm.Width,bm.Height));
                bm.Save(Path.Combine(Root,"army-keys.png"));
            }
            pane.Close();
        }
        Library();
    }
}
