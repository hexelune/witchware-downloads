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
    GameTile orbitalsTile;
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
        internal bool Ready,Paused;
        bool hover;
        internal GameTile() {
            Cursor=Cursors.Hand; FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;
            Size=new Size(AreaW,384); Margin=new Padding(0,0,0,8);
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
            g.DrawImageUnscaled(Art,4,4);
            using(var h=new Font("Segoe UI",26,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var small=new Font("Segoe UI",15,GraphicsUnit.Pixel))
            using(var btn=new Font("Segoe UI",16,FontStyle.Bold,GraphicsUnit.Pixel)) {
                int y=Art.Height+4;
                TextRenderer.DrawText(g,Caption,h,new Rectangle(24,y+10,248,39),Pale,Mid);
                TextRenderer.DrawText(g,Description,small,new Rectangle(24,y+48,265,24),Muted,Mid);
                Color status=Ready?H(0x95ead2):Gold;
                Tile(g,status,25,y+90,8,8,2);
                TextRenderer.DrawText(g,Paused?"Установка приостановлена":Ready?"Установлена  ·  "+Version:"Доступна установка",small,
                    new Rectangle(43,y+81,240,26),status,Mid);
                int x=Width-169;
                Tile(g,H(0xac386b),x,y+39,145,49,6);
                Tile(g,focus?Blush:Ice,x,y+39,145,46,6);
                TextRenderer.DrawText(g,Paused?"Продолжить":"Открыть",btn,new Rectangle(x+(Paused?10:23),y+39,Paused?102:83,46),Ink,Mid);
                Mark(g,"join",x+113,y+62,Ink);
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

    GameTile AddGame(string name, string version, string description, Bitmap art, string assetKey, Action open) {
        var tile=new GameTile {Art=art,Caption=name,Version=version,Description=description,AssetKey=assetKey,
                               AccessibleName="Открыть "+name};
        tile.Click+=delegate {if(!working && library.Visible)open();};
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
        orbitalsTile=AddGame("Orbitals","1.0.5","Для двоих  ·  Локально и по сети",OrbitalsCover(),"orbitals",()=>OpenOrbitals());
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
        internal VirtualLanChoice(OrbitalsPC owner) {
            Text="Виртуальная LAN";
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            DoubleBuffered=true;
            ClientSize=new Size(628,372);
            BackColor=Ink;
            owner.TextAt(this,Text,26,15,508,42,26,Pale,true);
            var x=owner.Btn(this,"",574,12,42,36,Ink,Close,"exit");
            x.Caption=true;
            x.TabStop=false;
            x.AccessibleName="Закрыть";
            owner.TextAt(this,"На обоих ПК выберите этот режим и используйте код WWL1-.",26,66,578,29,16,Blush,true);
            owner.TextAt(this,"На время игры WitchWare создаст в Windows сетевой адаптер Wintun.\nПосле сеанса драйвер может остаться в системе.",26,105,578,48,16,Pale);
            owner.TextAt(this,"После сверки шести цифр Windows может запросить права\nадминистратора (UAC). Каждый решает это на своём ПК.",26,160,578,48,16,Gold);
            owner.TextAt(this,"Публичный ретранслятор n0 и напарник видят ваш IP.\nВозможен временный проброс порта через UPnP.",26,217,578,48,16,Muted);
            var cancel=owner.Btn(this,"Назад",26,299,128,47,PanelColor,Close,"back");
            CancelButton=cancel;
            ActiveControl=cancel;
            owner.Btn(this,"Создать комнату",166,299,209,47,Ice,()=>Choose("web-host"),"host");
            owner.Btn(this,"Присоединиться",387,299,215,47,PanelColor,()=>Choose("web-join"),"join");
        }

        void Choose(string operation) {
            Operation=operation;
            DialogResult=DialogResult.OK;
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            Fill(e.Graphics,Edge,26,278,Width-52,1);
            using(var pen=new Pen(Edge))e.Graphics.DrawRectangle(pen,0,0,Width-1,Height-1);
        }
    }

    void OpenGuide() {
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
            owner.TextAt(this,Text,27,12,448,42,26,Pale,true);
            owner.AddGrimoire(this,476,9);
            var x=owner.Btn(this,"",756,12,42,36,Ink,Close,"exit");
            x.Caption=true;
            x.TabStop=false;
            x.AccessibleName="Закрыть справку";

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
            var bar=new Panel {Bounds=new Rectangle(1,509,808,64),BackColor=Footer};
            Controls.Add(bar);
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
            details[n-1].Text=body;
        }

        void ShowSteps() {
            if(installTab.Checked) {
                Step(1,"Выберите свою лицензионную копию игры",
                    "Откройте Orbitals в библиотеке и нажмите «Выбрать». Укажите файл игры.\nИгра в комплект WitchWare не входит.");
                Step(2,"Укажите папку установки",
                    "Выберите пустую папку на локальном диске NTFS. Понадобится около 35 ГБ.\nЛаунчер и исходный файл останутся на месте.");
                Step(3,"Проверьте совместимость",
                    "Выберите свою копию игры и введите личный ключ WitchWare.\nДля обновления откройте «Библиотека» → «Обновления».");
                Step(4,"Нажмите «Установить»",
                    "Всё для сборки уже в лаунчере. Первая установка может занять больше часа.\nДля перерыва нажмите «Пауза». При следующем запуске установка продолжится.");
                Step(5,"Выберите способ игры",
                    "За одним ПК нажмите «На одном ПК». Для двух ПК откройте «Играть по сети»\nи выберите одинаковый режим. Инструкции есть на соседних вкладках.");
                return;
            }
            if(roomTab.Checked) {
                Step(1,"Откройте «Играть по сети» на обоих ПК",
                    "Ведущий нажимает «Создать комнату». Напарник и узел n0 видят ваш IP.\nРоутер может временно открыть порт через UPnP. Белый IP не требуется.");
                Step(2,"Передайте приглашение одним способом",
                    "Отправьте код лично или нажмите «Через Discord». В приватном чате откройте «+».\nЕсли приглашения нет, используйте «Копировать код». Комната ждёт три минуты.");
                Step(3,"Напарник принимает приглашение",
                    "Выберите «Войти по коду» → «Вставить» → «Подключиться». При входе из Discord\nкод уже заполнен. Для запуска из Discord нажмите кнопку Discord в библиотеке.");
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
                Step(3,"У ведущего около 25 секунд на подключение",
                    "Вставьте ответ напарника в своё поле и нажмите «Подключиться».\nЕсли время вышло, создайте новую комнату.");
            }
            Step(4,"Сверьте шесть цифр по голосовой связи",
                "Если цифры различаются, отмените подключение. Если они совпали, ведущий\nподтверждает совпадение. После проверки игра запустится на обоих ПК.");
            Step(5,"На обоих ПК выберите Play Local",
                "Не закрывайте лаунчеры. На стартовом экране нажмите пробел и выберите Play Local.\nВыберите разных героев и подтвердите готовность. Уровень запускает ведущий.");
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
        ClearCodeForm();
        portraitResult=-1;
        LoadLocalCover();
        Text=Brand;
        setup.Visible=title.Visible=home.Visible=hint.Visible=toolsBar.Visible=settingsButton.Visible=false;
        busy.Visible=footer.Visible=service.Visible=serviceBack.Visible=levels.Visible=levelBack.Visible=options.Visible=false;
        orbitalsTile.Paused=!preview && pendingSource!=null;
        orbitalsTile.Ready=preview || (!orbitalsTile.Paused && CanService() && Installed());
        library.Visible=libraryBar.Visible=true;
        orbitalsTile.Invalidate();
        AcceptButton=null;
        orbitalsTile.Select();
        Invalidate();
    }

    void GamePage() {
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
        if(!preview && pendingSource!=null) { Run("install");return; }
        bool updated=false;
        if(!preview && !CanService()){InstallPage();return;}
        if(!preview) {
            bool update;
            try {update=NeedsKit();}
            catch(Exception e){MessageBox.Show(this,e.Message,"Ошибка проверки комплекта");return;}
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
