// Hex3lune's Witchware. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    Bitmap libraryScene;
    Bitmap brandArt;
    Icon launcherIcon, gameIcon;
    PictureBox gameBadge;
    Panel library, libraryBar, setup;
    FlowLayoutPanel games;
    GameTile orbitalsTile, selectedGame;
    const string AuthorUrl="https://dtf.ru/hex3lune";

    // The destination is fixed. Merely showing or focusing the book never opens a browser.
    void AddGrimoire(Control parent,int x,int y) {
        var link=Btn(parent,"Гримуар Hex3lune",x,y,264,44,PanelColor,()=>Open(AuthorUrl));
        link.Grimoire=true;
        link.AccessibleRole=AccessibleRole.Link;
        link.AccessibleName="Гримуар Hex3lune на DTF";
        link.AccessibleDescription="Открыть профиль автора в браузере · "+AuthorUrl;
        tips.SetToolTip(link,"Записи техноведьмы · Hex3lune на DTF\n"+AuthorUrl);
    }

    sealed class GameTile : Button {
        internal Bitmap Art;
        internal string Caption, Description, Version, AssetKey;
        internal InputProfile Input;
        internal bool Ready,Paused,Refreshable;
        bool hover;
        internal GameTile() {
            Cursor=Cursors.Hand; FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;
            Size=new Size(AreaW,188); Margin=new Padding(0,0,0,9);
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override void Dispose(bool disposing) {
            if(disposing && Art!=null) Art.Dispose();
            base.Dispose(disposing);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            bool focus=hover||(Focused && ShowFocusCues);
            g.Clear(Ink);
            Tile(g,focus?Blush:H(0x584571),0,0,Width,Height,8);
            Tile(g,PanelColor,2,2,Width-4,Height-4,7);
            int y=119;
            var src=new Rectangle(0,(Art.Height-115)/2+(AssetKey=="orbitals"?8:0),448,115);
            g.DrawImage(Art,new Rectangle(4,4,448,115),src,GraphicsUnit.Pixel);
            using(var h=new Font("Segoe UI",22,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var small=new Font("Segoe UI Semibold",14,GraphicsUnit.Pixel))
            using(var btn=new Font("Segoe UI",15,FontStyle.Bold,GraphicsUnit.Pixel)) {
                TextRenderer.DrawText(g,Caption,h,new Rectangle(16,y+5,275,31),Pale,Mid);
                Color status=Ready?H(0x95ead2):Gold;
                Tile(g,status,20,y+46,7,7,2);
                string info=Paused?"Установка приостановлена":Refreshable?"Обновить компоненты":Ready?"Установлена  ·  "+Version:"Доступна установка";
                TextRenderer.DrawText(g,info,small,new Rectangle(32,y+37,240,23),status,Mid);
                int x=Width-164;
                Tile(g,H(0xac386b),x,y+12,146,46,6);
                Tile(g,focus?Blush:Ice,x,y+12,146,43,6);
                TextRenderer.DrawText(g,Paused?"Продолжить":"Открыть",btn,new Rectangle(x+(Paused?10:21),y+12,103,43),Ink,Mid);
                Mark(g,"join",x+123,y+34,Ink);
            }
        }
    }

    // The library always uses the publisher's wide promotional artwork.
    // The optional square icon from a local installation belongs in the game badge.
    static Bitmap OrbitalsCover() {
        using(var stream=typeof(OrbitalsPC).Assembly.GetManifestResourceStream("OrbitalsCover.png"))
        using(var cover=Image.FromStream(stream)) {
            var art=new Bitmap(448,(int)Math.Round(448.0*cover.Height/cover.Width,MidpointRounding.AwayFromZero));
            using(var g=Graphics.FromImage(art))
            using(var edges=new System.Drawing.Imaging.ImageAttributes()) {
                edges.SetWrapMode(WrapMode.TileFlipXY);
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.DrawImage(cover,new Rectangle(0,0,art.Width,art.Height),0,0,cover.Width,cover.Height,GraphicsUnit.Pixel,edges);
            }
            return art;
        }
    }

    void LoadLocalCover() {
        if(gameBadge.Image!=null)return;
        var local=Path.Combine(Tools,"art","discord");
        string path=Path.Combine(local,"orbitals.jpg");
        try {
            var info=new FileInfo(path);
            if(!info.Exists || info.Length<100 || info.Length>1048576)return;
            using(var img=Image.FromFile(path)) {
                if(img.Width!=256 || img.Height!=256)return;
                gameBadge.Image=new Bitmap(img);
            }
            path=Path.Combine(local,"orbitals.ico");
            if(File.Exists(path))gameIcon=new Icon(path,32,32);
        } catch(IOException){} catch(ArgumentException){} catch(UnauthorizedAccessException){}
        catch(OutOfMemoryException){} // GDI+ uses this for invalid image formats.
    }

    GameTile AddGame(string name, string version, string description, Bitmap art, string assetKey, InputProfile input, Action open) {
        var tile=new GameTile {Art=art,Caption=name,Version=version,Description=description,AssetKey=assetKey,
                               Input=input,AccessibleDescription=description,AccessibleName="Открыть "+name};
        tile.Click+=delegate {if(!working && library.Visible){selectedGame=tile;open();}};
        games.Controls.Add(tile);
        return tile;
    }

    void BuildLibrary() {
        launcherIcon=Icon;
        using(var stream=typeof(OrbitalsPC).Assembly.GetManifestResourceStream("Witchware.png"))
        using(var source=Image.FromStream(stream))brandArt=new Bitmap(source);
        gameBadge=new PictureBox{Bounds=new Rectangle(20,8,47,47),SizeMode=PictureBoxSizeMode.Zoom,
            BackColor=Footer,Visible=false,AccessibleName="Orbitals"};
        footer.Controls.Add(gameBadge);
        LoadLocalCover();
        libraryScene=Scene(true);
        library=new Panel {Bounds=new Rectangle(AreaX,39,AreaW+24,469), BackColor=Ink, Visible=false};
        Controls.Add(library);
        TextAt(library,"Библиотека",0,6,AreaW-165,46,30,Pale,true);
        Btn(library,"Справка  ·  F1",AreaW-156,7,156,42,PanelColor,OpenGuide,"guide");
        games=new FlowLayoutPanel {Bounds=new Rectangle(0,66,AreaW+24,395),AutoScroll=true,
            WrapContents=false, FlowDirection=FlowDirection.TopDown, BackColor=Ink };
        library.Controls.Add(games);
        selectedGame=orbitalsTile=AddGame("Orbitals","1.0.5","Для двоих  ·  Локально и по сети",OrbitalsCover(),"orbitals",OrbitalsInput(),()=>OpenOrbitals());
        armyTile=AddGame(Army.Title,"2008  ·  TU2","Кампания  ·  Один или вдвоём",ArmyCover(),"army_of_two",ArmyInput(),OpenArmy);
        BuildArmy();
        libraryBar=new Panel {Bounds=new Rectangle(1,BottomY,934,63),BackColor=Footer,Visible=false};
        Controls.Add(libraryBar);
        libraryBar.Paint+=delegate(object sender,PaintEventArgs e) {
            e.Graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(brandArt,new Rectangle(20,6,51,51),0,0,brandArt.Width,brandArt.Height,GraphicsUnit.Pixel);
        };
        TextAt(libraryBar,Brand,83,17,250,28,16,Lilac,true).TextAlign=ContentAlignment.MiddleLeft;
        AddGrimoire(libraryBar,335,9);
        discord=Btn(libraryBar,"Ожидание Discord",632,9,282,44,PanelColor,DiscordOptions,"discord");
        discord.AccessibleDescription="Приглашения и открытие лаунчера из Discord";
        discord.TextChanged+=delegate{if(!armyFooterDiscord.IsDisposed)armyFooterDiscord.Text=discord.Text;};
        discord.MouseEnter+=delegate {
            string last=presence==null?null:presence.LastDetails;
            tips.SetToolTip(discord,"Нажмите, чтобы настроить открытие WitchWare из Discord."+(last==null?"":"\n"+Brand+"  ·  "+last));
        };
        setup=new Panel {Bounds=new Rectangle(AreaX,102,AreaW,390),BackColor=Ink,Visible=false};
        Controls.Add(setup);
        BuildInstallChoices();
    }

    void OpenVirtualLan() {
        if(working || !netPane.Visible)return;
        using(var choice=new VirtualLanChoice(this)) {
            if(choice.ShowDialog(this)!=DialogResult.OK || preview)return;
            roomNet.Checked=true;
            if(choice.Operation=="web-host" || choice.Operation=="web-join")
                Run(choice.Operation,virtualLan:true);
        }
    }

    sealed class VirtualLanChoice : Form {
        internal string Operation {get;private set;}
        internal VirtualLanChoice(OrbitalsPC owner,string prefix="WWL1-") {
            Text="Виртуальная LAN";
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            DoubleBuffered=true;
            ClientSize=new Size(628,372);
            BackColor=Ink;
            owner.TextAt(this,Text,26,15,508,42,26,Pale,true);
            owner.DialogClose(this,"Закрыть виртуальную LAN",Close);
            owner.TextAt(this,"На обоих ПК выберите «Виртуальная LAN».",26,64,578,29,17,Blush,true);
            owner.TextAt(this,"Ведущий отправляет код "+prefix+" лично напарнику. Комната\nиспользует те же узлы связи, что и обычный режим.",26,96,578,48,16,Pale);
            owner.TextAt(this,"После сверки цифр Windows может запросить права администратора\nдля адаптера Wintun. Драйвер может остаться после игры.",26,158,578,54,16,Gold);
            owner.TextAt(this,"Напарник и ретранслятор n0 видят ваш IP. Роутер может\nвременно открыть порт через UPnP.",26,222,578,51,16,Muted);
            var bar=DialogBar(this);
            var cancel=owner.Btn(bar,"Назад",25,11,128,42,PanelColor,Close,"back");
            CancelButton=cancel;
            ActiveControl=cancel;
            owner.Btn(bar,"Создать комнату",165,11,209,42,Ice,()=>Choose("web-host"),"host");
            owner.Btn(bar,"Присоединиться",386,11,215,42,PanelColor,()=>Choose("web-join"),"join");
        }

        void Choose(string operation) {
            Operation=operation;
            DialogResult=DialogResult.OK;
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            using(var pen=new Pen(Edge))e.Graphics.DrawRectangle(pen,0,0,Width-1,Height-1);
        }
    }

    void OpenGuide() {
        if(ArmyVisible || (library.Visible && armyTile.Focused)){ArmyGuide();return;}
        bool install=setup.Visible || (library.Visible && !orbitalsTile.Ready) || (busy.Visible && action=="install");
        using(var guide=new QuickGuide(this,install,localNet.Checked))
            guide.ShowDialog(this);
    }

    sealed class QuickGuide : Form {
        const string Source="https://github.com/hexelune/witchware-downloads";
        readonly Label[] headings=new Label[5], details=new Label[5];
        readonly Tab installTab, roomTab, internetTab, directTab, lanTab;

        internal QuickGuide(OrbitalsPC owner, bool install, bool lan) {
            Text="Orbitals  ·  Справка";
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(810,574);
            BackColor=Ink;
            ShowInTaskbar=false;
            DoubleBuffered=true;
            owner.TextAt(this,Text,27,15,448,42,26,Pale,true);
            owner.AddGrimoire(this,476,9);
            owner.DialogClose(this,"Закрыть справку",Close);

            installTab=Topic("Установка",28,"folder");
            roomTab=Topic("Комната",180,"room");
            internetTab=Topic("Два кода",332,"web");
            directTab=Topic("По IP",484,"direct");
            lanTab=Topic("LAN / VPN",636,"lan");
            for(int i=0;i<5;i++) {
                int y=122+i*76;
                var number=owner.TextAt(this,(i+1).ToString(),28,y+4,36,36,18,Lilac,true);
                number.BackColor=PanelColor;
                number.TextAlign=ContentAlignment.MiddleCenter;
                headings[i]=owner.TextAt(this,"",82,y,701,23,17,Blush,true);
                details[i]=owner.TextAt(this,"",82,y+24,701,47,15,Pale);
            }
            var bar=DialogBar(this);
            owner.TextAt(bar,"SwitchRecomp by MZ Labs",27,18,219,26,15,Muted)
                .TextAlign=ContentAlignment.MiddleLeft;
            var source=owner.Btn(bar,"Исходный код",247,11,166,42,PanelColor,()=>owner.Open(Source),"join");
            source.AccessibleDescription=Source;
            string readme=Path.Combine(Tools,"README-RU.txt");
            if(File.Exists(readme))
                owner.Btn(bar,"Подробная инструкция",425,11,222,42,PanelColor,()=>owner.Open(readme),"guide");
            CancelButton=owner.Btn(bar,"Готово",659,11,122,42,Ice,Close);
            var topic=install?installTab:lan?lanTab:owner.roomNet.Checked?roomTab:owner.directNet.Checked?directTab:internetTab;
            topic.Checked=true;
            ActiveControl=topic;
        }

        Tab Topic(string name,int x,string glyph) {
            var t=new Tab {Text=name,Glyph=glyph,Cursor=Cursors.Hand,Bounds=new Rectangle(x,61,146,43),
                BackColor=Ink, ForeColor=Pale,Font=new Font("Segoe UI Semibold",16,GraphicsUnit.Pixel)};
            t.CheckedChanged+=delegate { if(t.Checked) ShowSteps(); };
            Controls.Add(t);
            return t;
        }

        void Step(int n,string heading,string body) {
            headings[n-1].Text=heading;
            headings[n-1].AccessibleName="Шаг "+n+". "+heading;
            details[n-1].Text=body;
        }

        void ShowSteps() {
            if(installTab.Checked) {
                Step(1,"Выберите свою лицензионную копию игры",
                    "Откройте Orbitals в библиотеке и нажмите «Выбрать». Укажите файл игры.\nИгра в комплект WitchWare не входит.");
                Step(2,"Укажите папку установки",
                    "Нажмите «Обзор» и выберите пустую папку на диске NTFS. Нужно "+InstallSpaceGiB+" ГиБ.\nЛаунчер и исходный файл останутся на месте.");
                Step(3,"Нажмите «Установить»",
                    "При первой установке введите личный ключ WitchWare. Проверка ключа\nи сборка игры работают без интернета.");
                Step(4,"Дождитесь окончания установки",
                    "Первая установка может занять больше часа. Чтобы сделать перерыв,\nнажмите «Пауза». Установка продолжится при следующем запуске.");
                Step(5,"Выберите способ игры",
                    "За одним ПК нажмите «На одном ПК». Для двух ПК откройте «Играть по сети»\nи выберите одинаковый режим. Инструкции есть на соседних вкладках.");
                return;
            }
            if(roomTab.Checked) {
                Step(1,"Ведущий открывает «Играть по сети» → «Создать комнату»",
                    "Публичный IP не нужен. Напарник и узел n0 видят ваш IP. Роутер может\nвременно открыть порт через UPnP. Для нового сеанса нужен новый код.");
                Step(2,"Ведущий отправляет приглашение",
                    "Выберите «Открыть в Discord», чтобы напарник мог нажать «Войти».\nИли нажмите «Копировать код» и отправьте его лично напарнику.");
                Step(3,"Напарник входит в комнату",
                    "После «Войти» в Discord дождитесь входа или нажмите «Подключиться».\nДля кода выберите «Войти по коду» → «Вставить» → «Подключиться».");
            } else if(directTab.Checked) {
                Step(1,"Проверьте доступ к ПК ведущего",
                    "У ведущего должен быть публичный IPv4 и доступный извне порт 47017 по TCP и UDP.\nЗа роутером может понадобиться проброс порта. При CGNAT создайте обычную комнату.");
                Step(2,"Ведущий создаёт комнату",
                    "Выберите «Другие способы» → «По IP» → «Создать комнату» и введите свой внешний IPv4.\nНажмите «Копировать код» и отправьте его лично напарнику. В коде есть ваш адрес.");
                Step(3,"Напарник вводит код комнаты",
                    "Выберите «По IP» → «Присоединиться». Вставьте код IP1- и нажмите «Подключиться».\nОтвет отправится автоматически. В этом режиме сервер STUN не используется.");
            } else if(lanTab.Checked) {
                Step(1,"Подключите оба ПК к одной сети",
                    "Если ПК в разных сетях, в Radmin VPN ведущий выбирает «Создать сеть», напарник —\n«Подключиться к сети» и вводит её название и пароль. Подойдёт и общая сеть Tailscale.");
                Step(2,"Ведущий открывает комнату",
                    "На обоих ПК откройте «Другие способы» → «LAN / VPN». Нажмите «Создать комнату».\nОтправьте напарнику свой IPv4 через «Копировать IP» или возьмите его в VPN.");
                Step(3,"Второй игрок подключается",
                    "Нажмите «Присоединиться». Введите номер комнаты из списка или IPv4 ведущего,\nзатем нажмите «Подключиться». Чтобы повторить поиск, введите R.");
            } else {
                Step(1,"Ведущий отправляет приглашение",
                    "Откройте «Другие способы» → «Два кода». Нажмите «Создать комнату» → «Копировать код».\nОтправьте код лично напарнику. В нём есть IP-адреса. По умолчанию STUN подбирается сам.");
                Step(2,"Второй игрок отвечает",
                    "Нажмите «Присоединиться», вставьте приглашение и нажмите «Подключиться».\nВыберите «Копировать ответ» и сразу перешлите код ведущему.");
                Step(3,"Ведущий сразу вводит ответ",
                    "Вставьте ответ напарника в своё поле и нажмите «Подключиться».\nЕсли время вышло, создайте новую комнату.");
            }
            Step(4,"Сверьте шесть цифр по голосовой связи",
                "Сравните цифры на обоих ПК. Только при совпадении ведущий подтверждает вход.\nЕсли цифры разные, отмените подключение и создайте новую комнату.");
            Step(5,"Выберите управление на каждом ПК",
                "Игра пропустит выбор режима. Оставьте лаунчеры открытыми. Выберите разных\nгероев и подтвердите готовность. Уровень запускает ведущий.");
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var g=e.Graphics;
            Fill(g,Edge,0,508,Width,1);
            for(int i=0;i<4;i++) Fill(g,Edge,45,162+i*76,2,40);
            using(var pen=new Pen(Edge)) g.DrawRectangle(pen,0,0,Width-1,Height-1);
        }
    }

    void Library() {
        if(working)return;
        HideArmy();
        ClearCodeForm();
        portraitResult=-1;
        LoadLocalCover();
        Text=Brand;
        setup.Visible=title.Visible=home.Visible=hint.Visible=toolsBar.Visible=settingsButton.Visible=false;
        busy.Visible=footer.Visible=service.Visible=serviceBack.Visible=levels.Visible=levelBack.Visible=options.Visible=false;
        orbitalsTile.Paused=!preview && pendingSource!=null;
        orbitalsTile.Ready=preview || (!orbitalsTile.Paused && CanService() && Installed());
        UpdateArmyTile();
        library.Visible=libraryBar.Visible=true;
        orbitalsTile.Invalidate();
        AcceptButton=null;
        (selectedGame??orbitalsTile).Select();
        Invalidate();
    }

    void GamePage() {
        HideArmy();
        Text=Brand+"  ·  Orbitals";
        library.Visible=libraryBar.Visible=setup.Visible=false;
        title.Visible=true;
        Invalidate();
    }

    void InstallPage() {
        GamePage();
        busy.Visible=hint.Visible=home.Visible=toolsBar.Visible=settingsButton.Visible=false;
        title.Text="Установка игры";
        title.Width=AreaW;
        ShowInstallChoices();
        setup.Visible=footer.Visible=true;
        AcceptButton=null;
    }

    async void OpenOrbitals() {
        if(working)return;
        selectedGame=orbitalsTile;
        if(!preview && pendingSource!=null) { Run("install");return; }
        bool updated=false;
        if(!preview && !CanService()){InstallPage();return;}
        if(!preview) {
            bool update;
            try {update=NeedsKit();}
            catch(Exception e){AtelierPrompt.Ask(this,e.Message,"Ошибка проверки комплекта");return;}
            if(update){
                if(!EnsureActivation(true)){
                    if(Installed() && File.Exists(Py) && File.Exists(Path.Combine(Tools,"bridge.py")) &&
                       File.Exists(Path.Combine(Tools,"maintenance.py"))){
                        Home();
                        hint.Text="Обновление пропущено. Доступна установленная версия игры.";
                    } else ShowService();
                    return;
                }
                Work("update");
                bool success=false;
                try {success=await Repair("update")==0;}
                catch(Exception e){Line(e.Message);}
                finally {working=false;bar.Visible=false;portraitResult=success?-1:7;Status("idle");}
                if(!success || !Installed()){
                    title.Text="Проверьте файлы";
                    hint.Text="Не удалось обновить компоненты. В меню «Сервис» можно проверить и восстановить файлы.";
                    back.Text="К сервису";back.Visible=true;return;
                }
                updated=true;
            }
        }
        Home();
        if(!preview && usingPreviousKit)
            hint.Text="После сбоя оставлены прежние компоненты. Повторить обновление можно в «Сервисе» через «Исправить файлы».";
        else if(updated)hint.Text="Компоненты обновлены. Сохранения и настройки на месте. Можно играть.";
    }
}
