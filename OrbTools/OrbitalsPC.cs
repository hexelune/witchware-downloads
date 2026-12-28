// Personal Windows launcher for Liftoff, based on SwitchRecomp by MZ Labs.
// AGPL-3.0 with the additional terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.IO;
using System.IO.Compression;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Hex3lune's WitchWare")]
[assembly: AssemblyDescription("Liftoff 14ef48e • SwitchRecomp by MZ Labs • Windows x64")]
[assembly: AssemblyVersion("1.0.5.0")]

internal sealed partial class OrbitalsPC : Form, IMessageFilter {
    // Accept a launcher dropped into an existing Witchware game directory.
    // Never scan drives or infer a kit from the executable name alone.
    static string ResolveRoot(string directory) {
        var game=new DirectoryInfo(directory);
        var games=game.Parent;
        var kit=games==null?null:games.Parent;
        var root=kit==null?null:kit.Parent;
        if(root!=null && game.Name.Equals("Orbitals",StringComparison.OrdinalIgnoreCase) &&
           games.Name.Equals("games",StringComparison.OrdinalIgnoreCase) &&
           kit.Name.Equals("Liftoff-Dev",StringComparison.OrdinalIgnoreCase) &&
           File.Exists(Path.Combine(root.FullName,@"OrbTools\kit.manifest.json")) &&
           File.Exists(Path.Combine(kit.FullName,@"python\python.exe")) &&
           File.Exists(Path.Combine(game.FullName,"Orbitals.exe")) &&
           File.Exists(Path.Combine(game.FullName,"Orbitals_code.dll")) &&
           File.Exists(Path.Combine(game.FullName,@"Orbitals_data\exefs\main")) &&
           new[]{game,games,kit,root,new DirectoryInfo(Path.Combine(root.FullName,"OrbTools")),
                 new DirectoryInfo(Path.Combine(kit.FullName,"python"))}.All(
                     p=>(p.Attributes & FileAttributes.ReparsePoint)==0))
            return root.FullName.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        return game.FullName.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
    }
    static readonly string LauncherDirectory = ResolveRoot(AppDomain.CurrentDomain.BaseDirectory);
    static string Root = LauncherDirectory;
    static string Kit {get{return Path.Combine(Root,"Liftoff-Dev");}}
    static string Tools {get{return Path.Combine(Root,"OrbTools");}}
    static string Game {get{return Path.Combine(Kit,@"games\Orbitals");}}
    static string Py {get{return Path.Combine(Kit,@"python\python.exe");}}
    static string LevelRoot {get{return Path.Combine(Kit,@"build\level-test");}}
    static string LevelScript {get{return Path.Combine(Tools,"level.py");}}
    // Keep the command arguments independent from the display names and folder contents.
    static readonly string[] LevelKeys = { "Music", "Gravity", "Asteroids", "Colour", "Garden", "Pump" };
    static readonly string[] LevelNames = {
        "Пещеры у ядра астероида", "Гравитация", "Поле астероидов", "Цвет", "Тайный сад", "Ледяные глубины"
    };
    static readonly string[] LevelFiles = { "AutoSave", "ProfileSave", "SharedGameSettings", "OrbInputUserSettings" };
    Label title, hint, footer, pair, request;
    Panel home, busy;
    Button submit, cancel, back, copy, roomFallback;
    bool webRouteFailed, pairingFailed;
    string pendingRoomNode="",roomNode="",avoidRelay="";
    void FinishRoomNode(bool failed){
        if(!working || !RelayRoom)return;
        if(!failed)avoidRelay="";
        else if(action=="web-host" && roomNode!="")avoidRelay=roomNode;
        roomNode=pendingRoomNode="";
    }
    Key discord;
    RadioButton roomNet, online, directNet, localNet;
    bool virtualLanSession;
    bool VirtualRoom { get {return working && virtualLanSession && RelayRoom;} }
    bool RelayRoom { get {return roomNet.Checked && (action=="web-host" || action=="web-join");} }
    bool DirectRoom { get {return directNet.Checked && (action=="web-host" || action=="web-join");} }
    ComboBox preset, buttons;
    static readonly string[] Layouts = InputValues.Layouts;
    TextBox answer, output;
    TransferMeter bar;
    bool working, confirming, preview;
    Process proc;
    DiscordRpc presence;
    Process trackedGame;
    const string Brand = "Hex3lune's WitchWare";
    string presenceMode = "idle";
    string atelierKey = "idle";
    int phasePercent = -1;
    readonly Stopwatch atelierClock = new Stopwatch();
    System.Windows.Forms.Timer atelierTimer;
    int currentChapter;
    string transfer;
    string shareCode;
    bool vpnCopySeen,roomCancelled;
    // Public Discord application identifier. No OAuth secrets or user credentials.
    const string DiscordApplicationId = "1582103444842348687";
    const string GameCredits = "Orbitals     ·     Liftoff     ·     SwitchRecomp by MZ Labs";
    string action;
    bool revertedKit;

    [STAThread] static int Main(string[] args) {
        if(args.Length>0 && args[0]==ArmyLanHost.Mode)return ArmyLanHost.Run(args);
        if(args.Length>0 && args[0]==VirtualLanHost.Mode)return VirtualLanHost.Run(args);
        if(args.Length==1 && args[0]==Release.ApplyMode)return Release.ApplyUpdate();
        if(args.Length>0 && args[0]==Release.RestartMode && !Release.ValidRestart(args))return 2;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool owner;
        using (var gate = new Mutex(true, @"Local\OrbitalsPC_14ef48e_Win", out owner)) {
            if (!owner) {
                AtelierPrompt.Ask("Окно Hex3lune's WitchWare уже открыто.", Brand);
                return 1;
            }
            if (Root.Equals(AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase) &&
                !File.Exists(Path.Combine(Tools,"kit.manifest.json")) &&
                (File.Exists(Path.Combine(Root,"Orbitals.exe")) || File.Exists(Path.Combine(Root,@"Orbitals_data\exefs\main")))) {
                AtelierPrompt.Ask("Не удалось найти комплект WitchWare. Перенесите лаунчер в папку, где находятся OrbTools и Liftoff-Dev, и запустите его оттуда.",Brand);
                return 1;
            }
            if (args.Length == 1 && args[0] == "--unpack") { Unpack(); return 0; }
            if (args.Length == 1 && args[0] == "--preview") {
                using (var f = new OrbitalsPC()) {
                    f.preview = true;
                    f.Opacity = 0;
                    f.ShowInTaskbar = false;
                    f.Show();
                    Application.DoEvents();
                    f.Library();
                    f.Snapshot("library");
                    f.PreviewArmy();
                    f.UpdateAtelier(true); f.Snapshot("sleep"); f.UpdateAtelier(false);
                    f.InstallPage();
                    f.Snapshot("first-run");
                    f.Library();
                    f.orbitalsTile.PerformClick();
                    f.Snapshot("menu");
                    f.lastMode="web-join"; f.ShowHub(); f.Snapshot("quick"); f.lastMode=""; f.ShowHub();
                    f.PreviewAtelier();
                    f.NetworkPage();
                    f.roomNet.Checked=true;
                    f.Snapshot("room");
                    f.localNet.Checked=true;
                    f.Snapshot("lan");
                    f.online.Checked=true;
                    f.OpenOptions();
                    f.Snapshot("video");
                    f.inputTab.Checked=true;
                    f.Snapshot("input");
                    f.soundTab.Checked=true; f.Snapshot("sound");
                    f.systemTab.Checked=true; f.Snapshot("system");
                    f.Home();
                    f.NetworkPage();
                    f.SetLevelEntry(true);
                    f.Snapshot("local-tests");
                    f.ShowService(); f.Snapshot("service");
                    f.Home(); f.SetLevelEntry(true);
                    f.OpenLevels();
                    f.Snapshot("levels");
                    f.Work("web-join");
                    f.Line("@compat ok 1.0.5 9bd06f5334ee 2 1.0.5 9bd06f5334ee 2");
                    f.Line("@net direct 26 3 0 ok");
                    f.Snapshot("network");
                    f.Status("join_wait");
                    f.Line("Both players joined");
                    f.Line("Game packets exchanged.");
                    f.Line("@chapter 10");
                    f.Snapshot("discord");
                    f.Status("idle");
                    f.Home();
                    f.Work("web-host");
                    f.Line("Ожидаю ответ второго игрока…");
                    f.Line("@copy preview");
                    f.Line("@response");
                    f.Snapshot("web");
                    f.Work("host");
                    f.Line("Открыта комната   Orbitals-3BCD91");
                    f.Line("Жду второго игрока. На его ПК выберите «Присоединиться».");
                    f.Line("@pair 384068");
                    f.Line("@confirm");
                    f.Snapshot("pair");
                    f.Work("install");
                    f.Line("@cancellable");
                    f.Line("@install compile 42 440 1046");
                    f.Snapshot("setup");
                    f.Line("@install controls");
                    f.Snapshot("setup-pads");
                    f.Line("@install shaders 42 9840 23427");
                    f.Snapshot("setup-shaders");
                    f.Line("@install shader_save");
                    f.Snapshot("setup-save");
                    f.Line("@install shader_verify 80 18742 23427");
                    f.Snapshot("setup-verify");
                    f.Line("Не удалось загрузить компонент. Download failed.");
                    f.FinishSetupView(false,false);
                    f.working=false; f.portraitResult=7; f.cancel.Visible=false; f.back.Visible=true;
                    f.back.Text="Продолжить"; f.ShowRetryOptions(); f.Snapshot("error");
                    f.Status("idle");
                    f.Work("web-join");
                    f.Line("@invite");
                    f.Snapshot("invite");
                }
                return 0;
            }
            SelectGameRoot();
            using(var app=new OrbitalsPC()) {
                app.Shown+=delegate {
                    app.BeginInvoke((Action)(()=>{
                        if(Release.ValidRestart(args) && !Release.ConfirmRestart(args))return;
                        if(Directory.Exists(Path.Combine(LauncherDirectory,Release.DirectoryName)))
                            Task.Run(()=>Release.CleanUpdates(LauncherDirectory,LauncherFile));
                    }));
                };
                Application.Run(app);
            }
        }
        return 0;
    }

    void Snapshot(string page) {
        Application.DoEvents();
        using (var bm = new Bitmap(Width, Height)) {
            DrawToBitmap(bm, new Rectangle(0, 0, Width, Height));
            bm.Save(Path.Combine(Root, page + ".png"));
        }
    }

    static bool HasGameData() {
        return File.Exists(Path.Combine(Game,"Orbitals_code.dll")) &&
               File.Exists(Path.Combine(Game,@"Orbitals_data\exefs\main"));
    }
    static bool CanService() { return HasGameData() && File.Exists(Py); }
    static bool Installed() {
        return HasGameData() && File.Exists(Path.Combine(Game,"Orbitals.exe")) &&
               File.Exists(Path.Combine(Game,"SDL3.dll"));
    }

    static bool HasLevelTests() {
        return File.Exists(LevelScript) && LevelKeys.All(key => LevelFiles.All(file =>
            File.Exists(Path.Combine(LevelRoot, "profiles", key, "user", file))));
    }

    static string Hash(Stream stream) {
        using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(stream));
    }

    static void Unpack() {
        using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("Kit.zip"))
        using (var zip = new ZipArchive(resource, ZipArchiveMode.Read)) {
            foreach (var item in zip.Entries) {
                string path = Path.GetFullPath(Path.Combine(Root, item.FullName));
                if (!path.StartsWith(Root, StringComparison.OrdinalIgnoreCase) || item.Name == "")
                    throw new InvalidDataException("Недопустимый путь в архиве.");
                var dir = new DirectoryInfo(Path.GetDirectoryName(path));
                for (var p = dir; p != null && p.FullName.Length >= Root.Length; p = p.Parent)
                    if (p.Exists && (p.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("Выберите отдельную папку без ссылок. " + p.Name);
                if (File.Exists(path)) {
                    using (var local = File.OpenRead(path))
                    using (var inside = item.Open())
                        if (local.Length != item.Length || Hash(local) != Hash(inside))
                            throw new IOException("Файл отличается от комплекта. Для новой установки выберите пустую папку. " + item.FullName);
                    continue;
                }
                dir.Create();
                string tmp = path + "." + Guid.NewGuid().ToString("N") + ".part";
                try {
                    using (var dest = File.Open(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var inside = item.Open()) inside.CopyTo(dest);
                    File.Move(tmp, path);
                } finally { if (File.Exists(tmp)) File.Delete(tmp); }
            }
        }
    }

    static string Q(string value) {
        if (value.Contains("\"")) throw new ArgumentException("Недопустимое имя файла.");
        return "\"" + value + "\"";
    }

    string PickSource() {
        using(var d=new OpenFileDialog { Filter="Файлы игры|*.nup",
               InitialDirectory=Directory.Exists(Root)?Root:LauncherDirectory,CheckFileExists=true,
               RestoreDirectory=true,DereferenceLinks=false,Title="Выберите вашу лицензионную копию игры" }) {
            return d.ShowDialog(this)==DialogResult.OK?d.FileName:null;
        }
    }

    Label TextAt(Control parent, string txt, int x, int y, int w, int h, float size, Color color, bool bold = false) {
        var label = new Label { Text = txt, ForeColor = color, BackColor = Color.Transparent,
            Location = new Point(x,y), Size = new Size(w,h), UseMnemonic = false,
            Font = new Font("Segoe UI",size,bold ? FontStyle.Bold : FontStyle.Regular,GraphicsUnit.Pixel) };
        parent.Controls.Add(label);
        return label;
    }

    OrbitalsPC() {
        pendingSource=ReadPending();
        BuildScreen();
        LoadActivities();
        Library();
        // Pages hide the previous panel before showing the next. Publishing on
        // hide would leave Discord joins disabled until the next idle change.
        foreach(Control page in new Control[]{library,home,options,service,levels,setup})
            page.VisibleChanged+=delegate(object sender,EventArgs e) {
                if(presence!=null && !working && ((Control)sender).Visible)PublishPresence();
            };
        Shown += delegate {
            if (preview) return;
            RefreshLauncherPath();
            StartAtelierInput();
            SyncAtmosphere();
            StartPresence();
            if(pendingSource==null)CheckReleaseOnStart(delegate(string tag){
                releaseButton.Text="Доступна "+tag;
                tips.SetToolTip(releaseButton,"Открыть обновления WitchWare");
            });
            if(pendingSource!=null)BeginInvoke((Action)ResumeOnOpen);
        };
        FormClosed += delegate { StopAtelierInput(); EndPresence(); };
        FormClosing += delegate(object sender, FormClosingEventArgs e) {
            if(ArmyVisible && working && e.CloseReason!=CloseReason.WindowsShutDown){
                e.Cancel=true; ArmyCancel(true); return;
            }
            if (!working || e.CloseReason == CloseReason.WindowsShutDown) return;
            e.Cancel = true;
            if(action=="install" && pendingSource!=null){ PauseInstall(true); return; }
            if(action=="uninstall"){
                AtelierPrompt.Ask(this,"Дождитесь окончания удаления. Не закрывайте лаунчер во время записи файлов.",Brand);return;
            }
            if (cancel.Visible && cancel.Enabled) { CancelOperation(); return; }
            AtelierPrompt.Ask(this, action == "install" || action == "prepare" || preparingForPlay
                ? "Идёт подготовка файлов. Дождитесь завершения, чтобы сохранить результат."
                : "Сначала закройте игру через Alt+F4 или дождитесь завершения операции.", Brand);
        };
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
        if(ArmyVisible && !ContainsOpenList(armyPage)){
            if(keyData==Keys.Escape){
                if((msg.LParam.ToInt64() & (1L<<30))==0){if(working)ArmyCancel(false);else ArmyBack();}
                return true;
            }
            if(keyData==Keys.Enter && (msg.LParam.ToInt64() & (1L<<30))!=0)return true;
        }
        if(keyData==(Keys.Control|Keys.Shift|Keys.C) && copyReport!=null && copyReport.Visible) {
            if((msg.LParam.ToInt64() & (1L<<30))==0)copyReport.PerformClick();
            return true;
        }
        if(keyData==Keys.F9 && CanShowControlGuide()){
            if((msg.LParam.ToInt64() & (1L<<30))==0) ShowControlGuide();
            return true;
        }
        if(keyData==Keys.F8 && !working){if((msg.LParam.ToInt64() & (1L<<30))==0) ShowAtelierPadTest(); return true;}
        if (keyData==Keys.F1) {
            if ((msg.LParam.ToInt64() & (1L<<30))==0) OpenGuide();
            return true;
        }
        if ((library.Visible || home.Visible || setup.Visible) && keyData==Keys.Enter && (msg.LParam.ToInt64() & (1L<<30))!=0) return true;
        if (levels.Visible && keyData==Keys.Enter && (msg.LParam.ToInt64() & (1L<<30))!=0) return true;
        if(keyData==Keys.Escape && working && roomPhase!=""){
            if(roomDetails)ToggleRoomLog();
            else if(cancel.Visible && cancel.Enabled)CancelOperation();
            return true;
        }
        if (keyData==Keys.Escape && !working) {
            if(home.Visible && (codePane.Visible || netPane.Visible) && !ContainsOpenList(home)){NetworkPage(); return true;}
            if(home.Visible && roomStart.Visible){Home();return true;}
            if(action=="install" && busy.Visible && pendingSource!=null){Library();return true;}
            if (setup.Visible || (home.Visible && !ContainsOpenList(home))) {Library();return true;}
            if (service.Visible) {Home();return true;}
            if (levels.Visible) { CloseLevels(); return true; }
            if (busy.Visible && back.Visible) {
                if(action=="fps" && fpsLog) TogglePerformanceDetails();
                else BackFromWork();
                return true;
            }
        }
        if (keyData==Keys.Escape && options.Visible && !ContainsOpenList(options)) { Home();return true; }
        return base.ProcessCmdKey(ref msg,keyData);
    }
    static bool ContainsOpenList(Control p) {
        foreach(Control c in p.Controls){
            ComboBox combo=c as ComboBox;
            if((combo!=null && combo.DroppedDown) || ContainsOpenList(c)) return true;
        }
        return false;
    }
    void Open(string path) {
        try { Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true }); }
        catch (Exception ex) { AtelierPrompt.Ask(this,ex.Message); }
    }
    // The catalog is generated by build.py from the same allowlist as the IPC tests.
    readonly Dictionary<string,string[]> activities=new Dictionary<string,string[]>();
    void LoadActivities() {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Activities.tsv"))
        using(var reader=new StreamReader(stream,Encoding.UTF8)) {
            while(!reader.EndOfStream) {
                var fields=reader.ReadLine().Split('\t');
                activities.Add(fields[0],fields);
            }
        }
    }
    void OnUi(Action callback) {
        try {
            if(!IsDisposed && IsHandleCreated) BeginInvoke((Action)delegate {
                if(!IsDisposed && presence!=null) callback();
            });
        } catch(InvalidOperationException) {}
    }
    void StartPresence() {
        if(preview || String.IsNullOrEmpty(DiscordApplicationId))return;
        try{DiscordLaunch.Refresh(DiscordApplicationId,LauncherFile);}catch(Exception){}
        presence=new DiscordRpc(DiscordApplicationId,
            value=>OnUi(delegate {DiscordState(value);ArmyDiscordState(value);}),
            code=>OnUi(delegate {
                if(Army.Kind(code)=="room")ArmyDiscordJoin(code,presence!=null && presence.TryClaimJoin(code));
                else DiscordInvitation(code,presence!=null && presence.TryClaimJoin(code));
            }));
        Status("idle");
        // Measure interaction with this launcher only. Never poll system-wide input.
        Application.AddMessageFilter(this);
        atelierTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        atelierTimer.Tick += delegate {
            if(!working && presence!=null && (library.Visible || home.Visible))RefreshDiscordJoin();
            if(countsChanged && working)PublishPresence();
            if (!working && deskKey==null && presenceMode=="idle" && atelierClock.ElapsedMilliseconds >= 60000)
                UpdateAtelier(true);
        };
        atelierTimer.Start();
    }
    void EndPresence() {
        if (atelierTimer != null) {
            Application.RemoveMessageFilter(this);
            atelierTimer.Dispose();
            atelierTimer = null;
        }
        ReleaseGame();
        var old=presence;
        presence=null;
        if(old!=null)old.Dispose();
    }
    bool IMessageFilter.PreFilterMessage(ref Message message) {
        if (!working && presenceMode=="idle" && (message.Msg==0x100 || message.Msg==0x104 ||
            (message.Msg>=0x200 && message.Msg<=0x20e) || message.Msg==0x246)) {
            var control=Control.FromChildHandle(message.HWnd);
            if(control!=null && control.FindForm()==this) {
                // Keep the sleeping cat under the pointer until OnMouseDown handles it.
                if(atelierKey=="familiar" && message.HWnd==Handle &&
                   (message.Msg==0x200 || message.Msg==0x201 || message.Msg==0x246)) {
                    var point=new Point(unchecked((int)message.LParam.ToInt64()));
                    if(message.Msg==0x246)point=PointToClient(point);
                    if(CatAt(point))return false;
                }
                UpdateAtelier(false);
            }
        }
        return false;
    }
    void UpdateAtelier(bool isIdle) {
        if (working || presenceMode!="idle") return;
        if (!isIdle) atelierClock.Restart();
        string key=isIdle?"familiar":"idle";
        if (atelierKey==key) return;
        atelierKey=key;
        phasePercent=-1;
        PublishPresence();
    }
    void ActivityProgress(string phase,int percent=-1,long done=0,long total=0) {
        if (!working || (action!="install" && action!="prepare" && !preparingForPlay) ||
            (!preparingForPlay && presenceMode!="idle") ||
            (action!="install" && !phase.StartsWith("shader",StringComparison.Ordinal) &&
             !(preparingForPlay && phase=="controls")) || percent < -1 || percent > 100 ||
            done<0 || total<done || (total>0 && Decimal.Floor(100m*done/total)!=percent)) return;
        string key="install_"+phase;
        if(!activities.ContainsKey(key) || !setupProgress.CanAdvance(phase) || (atelierKey==key && percent<phasePercent)) return;
        if(atelierKey==key && percent==phasePercent) {
            if(total>0 && (setupProgress.Total==0 || (total==setupProgress.Total && done>setupProgress.Done))) {
                string previous=setupProgress.OverallLabel;
                setupProgress.SetPhase(phase,percent,done,total);
                if(previous!=setupProgress.OverallLabel){Text=setupProgress.WindowTitle;countsChanged=true;}
                if(phase=="shaders" || phase=="shader_verify" || phase=="components")countsChanged=true;
            }
            return;
        }
        setupProgress.SetPhase(phase,percent,done,total);
        Text=setupProgress.WindowTitle;
        if(!pauseRequested) {
            if(phase=="compile" || phase=="link")
                hint.Text="После сборки останутся проверка игры и подготовка шейдеров. Последний этап может занять больше часа.";
            if(phase=="verify" && action=="install")
                hint.Text="Игра собрана. После проверки останется подготовить шейдеры.";
            if(phase.StartsWith("shader",StringComparison.Ordinal) && action=="install")
                hint.Text="Игра собрана и проверена. После обработки шейдеров останется сохранить и проверить кэш.";
            if(phase=="shader_save")
                hint.Text="Обработка завершена. Осталось сохранить и проверить кэш. Окно можно свернуть.";
            if(phase=="shader_verify")
                hint.Text="Проверяю кэш шейдеров. Это последняя операция. Дождитесь сообщения о готовности.";
        }
        atelierKey=key;
        phasePercent=percent;
        PublishPresence();
    }
    void ReleaseGame() {
        var old=trackedGame;
        trackedGame=null;
        currentChapter=0;
        if(old!=null){old.Dispose(); AdventureFinish();}
    }
    void WatchGame(int pid) {
        if(!working || preview || pid<=0 || presenceMode=="idle" || trackedGame!=null)return;
        Process started=null;
        try {
            started=Process.GetProcessById(pid);
            if(!String.Equals(started.ProcessName,"Orbitals",StringComparison.OrdinalIgnoreCase))return;
            var observed=started;
            observed.Exited+=delegate { OnUi(delegate {
                if(trackedGame==observed)Status("idle");
            }); };
            observed.EnableRaisingEvents=true;
            if(observed.HasExited)return;
            trackedGame=observed;
            started=null;
            bar.Visible=false;
            SetInGame(true);
            AdventureStart(action);
            AdventureChapter(currentChapter);
            if(presenceMode=="host" || presenceMode=="join")AdventureNetworkReady();
            RememberMode();
            PublishPresence();
        } catch(ArgumentException){} catch(InvalidOperationException){} catch(System.ComponentModel.Win32Exception){}
        finally { if(started!=null)started.Dispose(); }
    }
    void Status(string status) {
        if(status=="idle"){ ReleaseGame(); lobbyReady=false; }
        atelierKey="idle";
        phasePercent=-1;
        atelierClock.Restart();
        if (status!="host" && status!="join") currentChapter=0;
        presenceMode=status;
        PublishPresence();
    }
    void HomeHint() {
        if(playHub!=null && playHub.Visible)return;
        hint.Text = roomNet.Checked ?
            "Одно приглашение, без ответа. Узел n0 и напарник видят IP.\nВозможен временный проброс порта через UPnP." :
            directNet.Checked ?
            "У ведущего нужен публичный IPv4 и порт 47017 TCP и UDP.\nЗа CGNAT вернитесь назад и создайте обычную комнату." :
            online.Checked ?
            "Ведущий отправляет код, напарник — ответ.\nВ кодах есть IP. STUN Google или Twilio." :
            "В разных сетях? Соедините ПК через Radmin VPN или Tailscale.\nВведите IPv4 ведущего из VPN. Инструкция по F1.";
    }
    void Home() {
        GamePage();
        service.Visible=serviceBack.Visible=telemetry.Visible=false;
        busy.Visible = options.Visible = levels.Visible = levelBack.Visible = footer.Visible = false;
        SetLevelEntry(!preview && HasLevelTests());
        home.Visible = toolsBar.Visible = settingsButton.Visible = hint.Visible = true;
        title.Width = 292;
        title.Text = "Начать игру";
        hint.Parent=home;
        ShowHub();
        AcceptButton = null;
        Invalidate();
    }
    void ShowRoomFallback() {
        roomFallback.Visible=false;
        if(!webRouteFailed || working || roomCancelled || !online.Checked ||
           (action!="web-host" && action!="web-join"))return;
        title.Text="Нет соединения";
        hint.Text="Не удалось соединиться напрямую. Попробуйте обычную комнату с одним кодом.";
        LayoutLog(false);
        request.Visible=true;
        request.SetBounds(0,177,AreaW,83);
        request.Text=action=="web-host"
            ? "Выберите «Создать комнату» и отправьте новое приглашение напарнику. Ответный код не нужен."
            : "Выберите «Войти по коду» и вставьте новое приглашение от ведущего.";
        roomFallback.Visible=true;
        roomFallback.BringToFront();
        roomFallback.Select();
    }
    void OpenRoomFallback() {
        if(working || !webRouteFailed || !roomFallback.Visible)return;
        webRouteFailed=roomFallback.Visible=false;
        Home();
        roomNet.Checked=true;
        NetworkPage(); // Keep the IP / UPnP warning visible. No connection until the next click.
    }
    void BackFromWork() {
        if (working) return;
        if(action=="uninstall"){Library();return;}
        if(RelayRoom && (roomCancelled || pairingFailed) && Installed()){Home();NetworkPage();return;}
        if(action=="install" && pendingSource!=null) { Run("install"); return; }
        if ((action=="level" || action=="series") && HasLevelTests()) OpenLevels();
        else if(new[]{"backup","restore","check","repair"}.Contains(action) || (action=="update" && CanService()))ShowService();
        else if (Installed()) Home();
        else InstallPage();
    }
    void Work(string what,bool virtualLan=false) {
        EndRoomSheet();
        ClearCodeForm();
        ResetPerformanceReport();
        revertedKit=false;
        GamePage();
        service.Visible=serviceBack.Visible=telemetry.Visible=false;
        home.Visible = options.Visible = levels.Visible = levelBack.Visible = settingsButton.Visible = toolsBar.Visible = false;
        title.Width = AreaW;
        busy.Visible = footer.Visible = hint.Visible = true;
        hint.Parent=this;
        hint.SetBounds(AreaX-2,87,AreaW+4,77);
        Invalidate();
        savedFiles=saveTotal=0;
        lobbyReady=false;
        action = what;
        virtualLanSession=virtualLan && RelayRoom;
        pauseRequested=canPauseChild=closeAfterPause=false;
        cancel.Text=what=="install"?"Пауза":"Отмена";
        preparingForPlay=false;
        skippedShaders=0;
        shareCode = transfer = "";
        vpnCopySeen=roomCancelled=false;
        roomNode=pendingRoomNode="";
        pairingFailed=webRouteFailed=roomFallback.Visible=false;
        confirming = false;
        copy.Visible = false;
        request.Visible=pair.Visible = true;
        request.SetBounds(144,181,AreaW-144,57);
        what = what.Replace("web-", "");
        working = true;
        portraitResult=-1;
        if(!RelayRoom && (what=="level" || what=="series" || what=="offline" || what=="join" || what=="host"))SetInGame(true);
        RefreshPortrait();
        if (atelierKey=="familiar") Status("idle");
        output.Clear();
        request.Text = pair.Text = "";
        submit.Visible = answer.Visible = back.Visible = false;
        cancel.Enabled = cancel.Visible = what == "host" || what == "join";
        bar.Visible = true;
        AcceptButton = null;
        title.Text = what == "host" ? "Создание комнаты" : what == "join" ? "Подключение к комнате" :
            what == "level" ? "Тест уровней" :
            what == "offline" ? "Локальная игра" : what == "fps" ? "Отчёт FPS" :
            what == "prepare" ? "Подготовка шейдеров" : "Установка на этот ПК";
        if(what=="check")title.Text="Проверка файлов";
        if(what=="repair")title.Text="Восстановление файлов";
        if(what=="update")title.Text="Обновление компонентов";
        if(what=="backup")title.Text="Копия сохранения";
        if(what=="restore")title.Text="Возврат прогресса";
        if(what=="series")title.Text="Автотест FPS";
        hint.Text = what == "series" ? "Готовлю отдельные сеансы для двух игроков. Не сворачивайте игру до завершения." :
            what=="check"||what=="update"||what=="repair" ? "Сверяю файлы с локальным комплектом. Сохранения и данные игры не изменятся." :
            what=="backup"||what=="restore" ? "Резервные копии хранятся на этом компьютере в папке Orbitals_backups." :
            what == "install" ? "Используется ваша копия игры. Инструменты для сборки уже в лаунчере. Первая сборка может занять больше часа. Оставьте окно открытым." :
            what == "prepare" ? "Готовые шейдеры сохранятся для следующих запусков." :
            what == "fps" ? "Собираю данные за последнюю минуту игры…" :
            what == "level" ? "В локальной игре подключите обоих игроков и нажмите «Продолжить». Для выхода нажмите Alt+F4." :
            what == "offline" ? "Настройки открываются по F1. Нажмите F11 для смены режима окна или Alt+F4 для выхода." :
            OrbitalsControlStep;
        if (action=="host") hint.Text="Для игры через VPN отправьте напарнику свой IPv4 из Radmin VPN или Tailscale. Для домашней сети достаточно названия комнаты.";
        if (action=="join") hint.Text="Выберите комнату из списка или введите IPv4 ведущего из общей сети. Для Radmin VPN адрес обычно начинается с 26.";
        if (action == "web-host") hint.Text = RelayRoom
            ? "Готовлю код для напарника. Подключение может пройти напрямую или через публичный ретранслятор n0."
            : DirectRoom
            ? "Укажите свой публичный IPv4. На вашем ПК порт 47017 должен быть доступен извне по TCP и UDP. Настройки роутера и Windows лаунчер не меняет."
            : "Скопируйте приглашение и отправьте его напарнику лично. Получив код ответа, вставьте его в поле ниже. Не публикуйте коды.";
        if (action == "web-join") hint.Text = RelayRoom
            ? "Вставьте приглашение и нажмите «Подключиться». Отправлять ответ не нужно. Дождитесь шести цифр для сверки."
            : DirectRoom
            ? "Вставьте код комнаты от ведущего. Ответ отправится автоматически. Дождитесь шести цифр для сверки."
            : "Вставьте приглашение и нажмите «Подключиться». Сразу отправьте ответ ведущему. Ему нужно вставить его примерно за 25 секунд.";
        if(VirtualRoom){
            title.Text=action=="web-host"?"Создание виртуальной LAN":"Вход в виртуальную LAN";
            hint.Text=action=="web-host"
                ? "Готовлю приглашение WWL1-. На втором ПК тоже выберите «Виртуальная LAN»."
                : "Вставьте приглашение WWL1- от ведущего. Виртуальная LAN должна быть выбрана на обоих ПК.";
        }
        SetSetupView(what);
        if (what=="install") ActivityProgress("kit");
        else if (what=="prepare") ActivityProgress("shader_scan");
        else PublishPresence();
        if(RelayRoom)RoomStep("search");
    }
    static bool IPv4(string text, bool vpnOnly=false) {
        System.Net.IPAddress address;
        if(!System.Text.RegularExpressions.Regex.IsMatch(text,@"\A[0-9]{1,3}(\.[0-9]{1,3}){3}\z") ||
           !System.Net.IPAddress.TryParse(text,out address) || address.ToString()!=text)return false;
        var bytes=address.GetAddressBytes();
        return !vpnOnly || bytes[0]==26 || (bytes[0]==100 && bytes[1]>=64 && bytes[1]<=127);
    }
    static string RoomInputError(string prompt,string text,bool virtualLan=false) {
        if(prompt=="@publicip") {
            if(!IPv4(text))
                return "Введите свой внешний IPv4 без номера порта.";
            return null;
        }
        if(text.StartsWith("WWL1-",StringComparison.Ordinal) && (!virtualLan || prompt!="@iroh-invite"))
            return "Выберите «Войти по коду» или «Другие способы» → «Виртуальная LAN».";
        if(text.StartsWith("WWQ1-",StringComparison.Ordinal) && (virtualLan || prompt!="@iroh-invite"))
            return "На экране «Игра по сети» выберите «Войти по коду».";
        if(prompt=="@iroh-invite") {
            if(text.StartsWith("ORB",StringComparison.Ordinal))
                return "Вернитесь в «Играть по сети» → «Войти по коду».";
            if(text.StartsWith("IP1-",StringComparison.Ordinal))
                return "Для этого кода выберите режим «По IP».";
            string prefix=virtualLan?"WWL1-":"WWQ1-";
            return text.Length<=128 && System.Text.RegularExpressions.Regex.IsMatch(text,@"\A"+prefix+@"[A-Za-z0-9_-]+\z")
                ? null : "Вставьте приглашение целиком. Оно начинается с "+prefix+".";
        }
        if(prompt=="@directinvite") {
            if(text.StartsWith("ORB",StringComparison.Ordinal))
                return "Вернитесь в «Играть по сети» → «Войти по коду».";
            return System.Text.RegularExpressions.Regex.IsMatch(text,@"\AIP1-[A-Za-z0-9_-]{32}\z")
                ? null : "Вставьте код комнаты целиком. Он начинается с IP1- и содержит 36 символов.";
        }
        if(text.StartsWith("IP1-",StringComparison.Ordinal))
            return "Для этого кода выберите режим «По IP».";
        bool invite=prompt=="@invite";
        string role=invite?"-H-":"-J-";
        return System.Text.RegularExpressions.Regex.IsMatch(text,@"\AORB[12]"+role+@"[A-Za-z0-9_-]+\z")
            ? null : "Вставьте "+(invite?"приглашение":"ответ")+" целиком. Начало кода — ORB2"+role+" или ORB1"+role;
    }
    void Send() {
        string text = confirming ? "!approve" : answer.Text.Trim();
        if (!confirming && transfer.Length > 0) {
            string error=RoomInputError(transfer,text,VirtualRoom);
            if(error!=null){request.Text=error;return;}
        } else if (!confirming && !System.Text.RegularExpressions.Regex.IsMatch(text, @"^([0-9.]{1,15}|[rR])$")) {
            request.Text = "Введите номер комнаты, адрес IPv4 или R для повторного поиска.";
            return;
        }
        bool manual=!confirming && transfer=="@iroh-invite" && RelayRoom && action=="web-join";
        Reply(text);
        if(manual && !answer.Visible)RoomStep("search");
    }
    void CancelOperation() {
        if(action=="install"){PauseInstall(false);return;}
        if ((action == "prepare" || preparingForPlay) && AtelierPrompt.Ask(this,
                "Остановить подготовку? Часть работы может понадобиться повторить.", Brand,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        Reply("!cancel");
    }
    void Reply(string reply) {
        if (!working || proc == null || proc.HasExited) return;
        try {
            proc.StandardInput.WriteLine(reply);
            proc.StandardInput.Flush();
            if(reply=="!shown"){pairReceiptSent=true;return;}
            if(transfer=="@iroh-invite" && RelayRoom && action=="web-join" && IsRoomCode(reply))
                joiningPrint=RoomPrint(reply);
            submit.Visible = answer.Visible = false;
            answer.Clear();
            AcceptButton = null;
            if(reply=="!approve" && RelayRoom){
                FinishRoomNode(false);
                confirming=false;
                RoomStep("check");
            }
            if (reply == "!cancel") {
                FinishRoomNode(true);
                if(RelayRoom){EndRoomSheet();output.Visible=true;}
                cancel.Enabled=false; telemetry.Visible=false;
                if((action.EndsWith("host") || action.EndsWith("join")) && !preparingForPlay) {
                    roomCancelled=true;
                    copy.Visible=pair.Visible=confirming=false;
                    shareCode=transfer=pair.Text="";
                    request.SetBounds(0,181,AreaW,57);
                }
                if(action=="install" || action=="prepare" || preparingForPlay)setupProgress.Cancelling();
                else request.Visible=true;
            }
            request.Text = reply == "!cancel" ? "Останавливаю операцию. Дождитесь завершения текущего шага…" : "Жду ответа…";
        } catch (IOException) {}
    }
    void Line(string line) {
        if (string.IsNullOrWhiteSpace(line)) return;
        if(line.StartsWith("@pair-view",StringComparison.Ordinal)){
            // One atomic presentation request. A retry can repair a hidden card,
            // but must never confirm, re-send or leak digits to the log.
            if(!working || action!="web-join" || !RelayRoom || roomCancelled || pairingFailed ||
               preparingForPlay || lobbyReady || pairReceiptSent || confirming ||
               !line.StartsWith("@pair-view ",StringComparison.Ordinal) || !RegexDigits(line.Substring(11)) ||
               (roomPhase!="search" && roomPhase!="reply" && roomPhase!="versions" && roomPhase!="digits"))return;
            string value=line.Substring(11);
            if(pair.Text.Length!=0 && pair.Text!=value)return;
            Line("@pair "+value);
            AcknowledgePairScreen();
            return;
        }
        if(line.StartsWith("@room-",StringComparison.Ordinal)){
            if(!working || !RelayRoom || roomCancelled || pairingFailed || preparingForPlay)return;
            bool host=action=="web-host";
            // Associate a single relay index with the next invitation. Never parse or log its code.
            if(line.StartsWith("@room-node ",StringComparison.Ordinal)){
                if(host && !lobbyReady && (roomPhase=="search" || roomPhase=="invite"))
                    pendingRoomNode=line.Length==12 && line[11]>='0' && line[11]<='3'?line.Substring(11):"";
                return;
            }
            if(line=="@room-resume" || line=="@room-restored"){
                if(!RoomRecovery(line=="@room-resume"))return;
                line=roomResuming?"Восстанавливаю связь с напарником. Повторно вводить код не нужно.":"Связь с напарником восстановлена.";
            } else if(lobbyReady)return;
            else if(line=="@room-relay" && roomPhase=="search"){
                line="Выбираю доступный ретранслятор для комнаты.";
            } else if(line=="@room-reply" && !host && roomPhase=="search"){
                RoomStep("reply");
                line="Запрос на вход отправлен. Жду ответа ведущего.";
            } else if(line=="@room-contact" && host && roomPhase=="invite"){
                shareCode="";
                RoomStep("contact");
                line="Запрос напарника проверен. Проверяю доставку ответа.";
            } else if(line=="@room-retry" && (roomPhase=="reply" || roomPhase=="contact" ||
                      roomPhase=="retry" || (!host && roomPhase=="search"))){
                RoomStep("retry");
                line=host?"Повторное подключение. Проверяю доставку нового ответа.":"Повторное подключение. Снова запрашиваю ответ ведущего.";
            } else return;
        }
        if(line=="@pair-wait" || line=="@pair-ui"){
            if(!working || !RelayRoom || roomCancelled || pairingFailed || preparingForPlay || lobbyReady)return;
            if(line=="@pair-ui"){AcknowledgePairScreen();return;}
            if(action!="web-host" || (roomPhase!="invite" && roomPhase!="versions" && roomPhase!="search"))return;
            shareCode="";
            RoomStep("peer");
            line="Жду сигнала от лаунчера напарника о готовности к сверке цифр.";
        }
        if(working && RelayRoom && !roomCancelled && line.StartsWith("Напарник подключён ",StringComparison.Ordinal)
           && (roomPhase=="invite" || roomPhase=="search" || roomPhase=="reply" || roomPhase=="contact" || roomPhase=="retry")) {
            shareCode="";
            RoomStep("versions");
        }
        if(line=="@pair-failed"){
            FinishRoomNode(true);
            EndRoomSheet();
            output.Visible=true;
            if(working && !roomCancelled && (action=="web-host" || action=="web-join"))pairingFailed=true;
            return;
        }
        if(line=="@route-failed"){
            if(working && !roomCancelled && online.Checked && (action=="web-host" || action=="web-join"))
                webRouteFailed=true;
            return;
        }
        if(line.StartsWith("@vpncopy",StringComparison.Ordinal)) {
            if(!working || action!="host" || roomCancelled || pair.Text.Length!=0 || lobbyReady)return;
            string address=line.StartsWith("@vpncopy ",StringComparison.Ordinal)?line.Substring(9):"";
            if(vpnCopySeen || !IPv4(address,true)){
                shareCode="";
                copy.Visible=false;
                request.Text="";
                hint.Text="Откройте Radmin VPN или Tailscale. Отправьте напарнику свой IPv4 из общей сети.";
            } else {
                shareCode=address;
                telemetry.Visible=pair.Visible=false;
                request.Visible=copy.Visible=true;
                copy.Text="Копировать IP";
                request.SetBounds(180,181,AreaW-180,57);
                request.Text="Отправьте этот адрес из VPN только напарнику.";
            }
            vpnCopySeen=true;
            return;
        }
        if(roomCancelled && line.StartsWith("@",StringComparison.Ordinal))return;
        if (action=="fps" && working && line=="@fps-empty") { fpsEmpty=true; return; }
        if (action=="fps" && working && line.StartsWith("@fps ",StringComparison.Ordinal)) {
            ReadPerformanceSample(line.Substring(5));
            return;
        }
        if (line=="@preparing" || line=="@prepared") {
            if(line=="@preparing" && RelayRoom){roomSheet.Visible=roomLog.Visible=false;roomTimer.Stop();}
            PrepareForPlay(line=="@preparing");
            if(line=="@prepared" && RelayRoom)RoomStep("search");
            return;
        }
        if (line.StartsWith("@shader-skipped ",StringComparison.Ordinal)) {
            int count;
            if(working && (action=="install" || action=="prepare" || preparingForPlay) &&
               Int32.TryParse(line.Substring(16),out count) && count>0)skippedShaders=count;
            return;
        }
        if(line.StartsWith("@save-count ",StringComparison.Ordinal)){SaveCount(line);return;}
        // Only a catalog key and a bounded integer may cross into Rich Presence.
        if(line.StartsWith("@install ",StringComparison.Ordinal)) {
            string[] parts=line.Split(' ');
            int percent;
            if(parts.Length==2) ActivityProgress(parts[1]);
            else if((parts.Length==3 || parts.Length==5) && Int32.TryParse(parts[2],System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,out percent)) {
                long done,total;
                if(parts.Length==3)ActivityProgress(parts[1],percent);
                else if(Int64.TryParse(parts[3],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out done) &&
                        Int64.TryParse(parts[4],System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out total) &&
                        total>0) ActivityProgress(parts[1],percent,done,total);
            }
            return;
        }
        if(line.StartsWith("@game-started ")) {
            int pid;
            if(Int32.TryParse(line.Substring(14),out pid))WatchGame(pid);
            return;
        }
        if(line=="@kit-reverted" && working){revertedKit=usingPreviousKit=true;return;}
        if(line=="@game-ended") { Status("idle"); return; }
        if (line.StartsWith("@chapter ")) {
            int n;
            if (working && presenceMode!="idle" && Int32.TryParse(line.Substring(9),out n) &&
                n>=0 && n<=12 && n!=currentChapter) {
                currentChapter=n;
                if(n>0 && roomPhase=="start"){sheetMain.Text="Вы в игре";sheetTime.Text="2 из 2"; }
                AdventureChapter(n);
                PublishPresence();
            }
            return;
        }
        if (line.StartsWith("@compat ",StringComparison.Ordinal)){
            if(line.StartsWith("@compat different ") || line.StartsWith("@compat unknown "))roomWarning=true;
            CompatibilityLine(line);return;
        }
        if (line.StartsWith("@net ")){
            bool wasVisible=telemetry.Visible;
            NetworkLine(line);
            if(roomPhase!="" && !roomDetails){
                telemetry.Visible=false;
                if(roomPhase=="start" && !String.IsNullOrEmpty(telemetry.Text)){
                    sheetNote.Text=telemetry.Text;
                    sheetNote.ForeColor=line.EndsWith(" lost")?Blush:Muted;
                }
                return;
            }
            if(!wasVisible && telemetry.Visible && !lobbyReady && working &&
               (action=="host"||action=="join"||action=="web-host"||action=="web-join") &&
               !hint.Text.StartsWith("Сборки или моды") && !hint.Text.StartsWith("Связь остановлена") &&
               !hint.Text.StartsWith(OrbitalsControlStep))
                hint.Text=OrbitalsNetworkHint(action.EndsWith("host"));
            return;
        }
        if (line.StartsWith("@scene ")){
            var v=line.Split(new[]{' '},4);
            if(v.Length==4)hint.Text="Участок "+v[1]+" из "+v[2]+"   ·   "+v[3]+"\nНе сворачивайте окно игры во время замера.";
            return;
        }
        bool roomPrompt=line=="@invite" || line=="@response" || line=="@publicip" ||
            line=="@directinvite" || line=="@iroh-invite";
        if(RelayRoom && line.StartsWith("@copy ") && roomPhase!="search" && roomPhase!="invite")return;
        if(line.StartsWith("@copy ") || line.StartsWith("@pair ") || roomPrompt || line=="@confirm" || line=="@join"){
            telemetry.Visible=false; request.Visible=true;
        }
        if (line == "@cancellable") {
            canPauseChild=true;
            if(pauseRequested)Reply("!cancel");
            else cancel.Visible = cancel.Enabled = true;
            return;
        }
        if (line.StartsWith("@copy ")) {
            if(RelayRoom && action=="web-host"){roomNode=pendingRoomNode;pendingRoomNode="";}
            shareCode = line.Substring(6);
            if(action=="web-host")Status("web_invite");
            if(VirtualRoom)hint.Text="Приглашение WWL1- действует 3 минуты. Отправьте его только напарнику. На втором ПК выберите «Виртуальная LAN» → «Присоединиться».";
            else if(RelayRoom)hint.Text="Приглашение WWQ1- действует 3 минуты. Отправьте его только напарнику. На втором ПК выберите «Играть по сети» → «Войти по коду».";
            else if(DirectRoom)hint.Text="Отправьте этот код комнаты только напарнику. В коде есть ваш IP-адрес. На втором ПК выберите «По IP» → «Присоединиться».";
            copy.Text = action == "web-host" ? "Копировать код" : "Копировать ответ";
            pair.Visible = false;
            copy.Visible = true;
            request.SetBounds(180,181,AreaW-180,57);
            if(RelayRoom){ RoomStep("invite");return; }
            request.Text = (RelayRoom || DirectRoom) ? "Жду напарника. Вводить ответ не нужно." : "Скопируйте код и передайте его только напарнику.";
            return;
        }
        if (roomPrompt) {
            transfer = line;
            if(queuedCode!=null) {
                var code=queuedCode;
                queuedCode=null;
                if((line=="@iroh-invite" || line=="@directinvite" || line=="@invite") &&
                        RoomInputError(line,code,VirtualRoom)==null && action=="web-join" && !preview) {
                    Reply(code);
                    if(RelayRoom)RoomStep("search");
                    return;
                }
            }
            if(RelayRoom){EndRoomSheet();output.Visible=true;}
            confirming = false;
            answer.Visible = submit.Visible = true;
            answer.Clear();
            answer.Focus();
            submit.Text = line=="@publicip"?"Получить код":"Подключиться";
            if (!copy.Visible) request.SetBounds(0,181,AreaW,57);
            request.Text = line=="@publicip" ? "Введите свой внешний IPv4 без номера порта." :
                line=="@iroh-invite" ? (VirtualRoom?"Вставьте приглашение WWL1- от ведущего.":"Вставьте приглашение WWQ1- от ведущего.") :
                line=="@directinvite" ? "Вставьте код комнаты IP1- от ведущего." :
                line=="@invite" ? "Вставьте приглашение ведущего в поле ниже." : "Вставьте ответ напарника в поле ниже.";
            answer.AccessibleName=request.Text;
            AcceptButton = submit;
            return;
        }
        if (line.StartsWith("@pair ")) {
            if(RelayRoom && (!working || roomCancelled || pairingFailed || !RegexDigits(line.Substring(6))))return;
            RevokeInvite();
            if(action=="web-host")Status("host_wait");
            copy.Visible = false;
            pair.Visible = true;
            shareCode = transfer = "";
            request.SetBounds(144,181,AreaW-144,57);
            pair.Text = line.Substring(6);
            if(RelayRoom && RegexDigits(pair.Text)){ RoomStep("digits"); return; }
            request.Text = action=="web-join"
                ? "Сверьте цифры голосом. Подключение подтверждает ведущий."
                : "Сверьте шесть цифр с напарником. Код должен совпадать.";
            hint.Text=VirtualRoom
                ? "Если цифры различаются, отмените подключение. После сверки Windows может запросить права администратора на каждом ПК."
                : "Если цифры разные, отмените подключение.\nПосле подтверждения игра запустится у обоих.\n"+OrbitalsControlStep;
            return;
        }
        if (line == "@confirm" || line == "@choose") {
            if(line=="@confirm" && RelayRoom && (!working || roomCancelled || pairingFailed ||
               roomPhase!="digits" || action!="web-host" || !RegexDigits(pair.Text)))return;
            confirming = line == "@confirm";
            if(confirming && RelayRoom && roomPhase=="digits" && action=="web-host"){
                RoomStep("digits");return;
            }
            submit.Text = confirming ? "Код совпадает" : "Подключиться";
            submit.Visible = true;
            answer.Visible = !confirming;
            if (!confirming) {
                request.SetBounds(0,181,AreaW,57);
                request.Text = "Введите номер комнаты, IPv4 ведущего или R для повторного поиска.";
                answer.AccessibleName=request.Text;
                answer.Clear();
                answer.Focus();
                AcceptButton = submit;
            }
            return;
        }
        if (line.Contains("Both players joined")) {
            FinishRoomNode(false);
            if(working && (presenceMode=="join_wait" || presenceMode=="web_invite" || presenceMode=="host_wait")){
                lobbyReady=true;
                PublishPresence();
            }
            cancel.Visible = copy.Visible = false;
            shareCode = pair.Text = request.Text = "";
            hint.Text = OrbitalsNetworkHint(action.EndsWith("host"));
            if(RelayRoom)RoomStep("check");
            line = "Оба игрока подключены. Проверяю обмен пакетами через UDP…";
        }
        if (line.Contains("Game packets exchanged.")) {
            if(working && !roomCancelled && RelayRoom && action=="web-join" && joiningPrint!=null)
                finishedPrint=joiningPrint;
            cancel.Visible=false;
            bar.Visible=false;
            if(RelayRoom)RoomStep("start");
            Status(action.EndsWith("host") ? "host" : "join");
            AdventureNetworkReady();
            line = "Связь проверена. Выбирать режим игры не нужно.";
        }
        if (line.Contains("Key accepted.")) line = "Ключ принят. Ожидаю игровые пакеты…";
        if (line.StartsWith("Using ") && line.Contains("pretranslated shaders.")) line = "Подготовленные шейдеры загружены.";
        if (line.StartsWith("World wait enabled.")) line = "Включена синхронизация загрузок и сюжетных роликов.";
        if (line.StartsWith("Native 60 FPS target")) return; // the selected profile already shows the target
        if (line.StartsWith("Using Windows CPU") || line.StartsWith("Requested interactive timing")) return;
        if (line.StartsWith("Wait for A Start") || line.StartsWith("Press Space, then") ||
            line.StartsWith("The lobby should say")) return;
        if (line.Contains("Host is listening.")) line = "Ведущий ждёт напарника.";
        if (line.Contains("Translating shaders ")) line = line.Replace("Translating shaders ", "Подготовка шейдеров   ");
        if (line.Contains("Lobby closed.")) line = "Комната закрыта.";
        if (line.Contains("No such file") && action == "fps") line = "Сначала проведите игровую сессию.";
        output.AppendText(line + Environment.NewLine);
        if(output.Visible) {
            output.SelectionStart = output.TextLength;
            output.ScrollToCaret();
        }
    }
    async Task<int> Child(string exe, string arguments) {
        using (var p = new Process()) {
            p.StartInfo = new ProcessStartInfo(exe, arguments) {
                UseShellExecute = false, WorkingDirectory = Kit, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            p.StartInfo.EnvironmentVariables["PYTHONUTF8"] = "1";
            p.StartInfo.EnvironmentVariables["WITCHWARE_OFFLINE"] = "1";
            p.StartInfo.EnvironmentVariables["WITCHWARE_FX_DIR"] = LauncherDirectory;
            p.StartInfo.EnvironmentVariables["WITCHWARE_ORBITALS_THEME"] = skyTheme.ToString(System.Globalization.CultureInfo.InvariantCulture);
            p.StartInfo.EnvironmentVariables["WITCHWARE_ORBITALS_ART"] = Path.Combine(Tools,@"art\atelier.bgra");
            p.StartInfo.EnvironmentVariables["WITCHWARE_ROOM"] = RelayRoom?"1":"0";
            bool hosting=RelayRoom && action=="web-host";
            p.StartInfo.EnvironmentVariables["WITCHWARE_AVOID_RELAY"] = hosting?avoidRelay:"";
            p.StartInfo.EnvironmentVariables["WITCHWARE_PAIR_UI"] = RelayRoom?"1":"0";
            p.StartInfo.EnvironmentVariables["WITCHWARE_PAIR_VIEW"] = RelayRoom?"1":"0";
            p.StartInfo.EnvironmentVariables["WITCHWARE_VLAN"] = VirtualRoom?"1":"0";
            if(VirtualRoom)p.StartInfo.EnvironmentVariables["WITCHWARE_LAUNCHER"]=LauncherFile;
            else p.StartInfo.EnvironmentVariables.Remove("WITCHWARE_LAUNCHER");
            p.StartInfo.EnvironmentVariables["WITCHWARE_DIRECT"] = DirectRoom?"1":"0";
            DataReceivedEventHandler write = delegate(object s, DataReceivedEventArgs e) {
                if (e.Data != null && !IsDisposed) BeginInvoke(new Action<string>(Line), e.Data);
            };
            p.OutputDataReceived += write;
            p.ErrorDataReceived += write;
            p.Start();
            if(hosting)avoidRelay="";
            proc = p;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            await Task.Run((Action)p.WaitForExit);
            proc = null;
            return p.ExitCode;
        }
    }
    async void Run(string what, string levelKey = null, string selectedNup = null, bool virtualLan=false, string invitation=null) {
        if (working) return;
        if((what=="install" || what=="repair") && !EnsureActivation(what=="repair")){
            if(what=="install" && pendingSource!=null && Installed() && File.Exists(Py) &&
               File.Exists(Path.Combine(Tools,"bridge.py"))){
                Home();hint.Text="Установка отложена. Доступна установленная версия игры.";
            }
            return;
        }
        bool level = what == "level";
        int levelIndex = level ? Array.IndexOf(LevelKeys, levelKey) : -1;
        if (level && (preview || !levels.Visible || levelIndex < 0)) return;
        Work(what,virtualLan);
        queuedCode=invitation;
        invitation=null;
        bool ok = false;
        bool cancelled = false;
        try {
            if(what=="repair"||what=="check"){
                int resultCode=await Repair(what);
                if(resultCode==3 && what=="check"){
                    Line("Найдены отличия. Откройте «Сервис» → «Файлы и ремонт» → «Исправить файлы» для восстановления.");
                } else ok=resultCode==0;
                return;
            }
            string source = null;
            if (what == "install") {
                source=selectedNup;
                if (source==null && pendingSource!=null && File.Exists(pendingSource)) source=pendingSource;
                if (source==null && !HasGameData()) {
                    source = PickSource();
                    if (source == null) { cancelled=true; Line("Файл игры не выбран."); return; }
                }
                if(source!=null)Line("Исходный файл выбран.");
                if(shortcutWarning)Line("Не удалось создать ярлык. Его можно добавить через «Сервис» → «Расположение».");
                Line("Папка игры   "+Root);
                bool resuming=pendingSource!=null;
                RememberInstall(source);
                cancel.Visible=cancel.Enabled=true;
                if(resuming) {
                    title.Text="Продолжаю установку";
                    hint.Text="Проверяю сохранённые файлы. Готовые части сборки пройдут проверку перед повторным использованием.";
                    Line("Продолжаю установку после остановки.");
                    ActivityProgress("resume");
                }
                await RecoverInstallKit();
                if(pauseRequested){cancelled=true;return;}
            }
            if (what == "fps" && !File.Exists(Path.Combine(Game,"frames.csv")) && !File.Exists(Path.Combine(Game,"Orbitals.log"))) {
                fpsEmpty=true; ok = true; return;
            }
            string cmd = "-I -X utf8 -B -u ";
            if (what == "fps") cmd += Q(Path.Combine(Tools,"fps.py")) + " " + Q(Game) + " --last 60" + (File.Exists(Path.Combine(Tools,"FpsView.cs"))?" --launcher":"");
            else if(what=="backup" || what=="restore"){
                cmd+=Q(Path.Combine(Tools,"maintenance.py"))+" "+what+" --root "+Q(Path.Combine(Root,"."));
                if(what=="restore")cmd+=" --source "+Q(levelKey);
            }
            else if(what=="series"){
                if(!HasLevelTests())throw new IOException("Сначала подготовьте локальные тестовые сохранения.");
                cmd+=Q(Path.Combine(Tools,"six_levels.py"))+" --profile "+ProfileKeys[preset.SelectedIndex];
            }
            else if (level) {
                if (!HasLevelTests()) throw new IOException("Не найдены файлы тестовых уровней.");
                Line(LevelNames[levelIndex]);
                Line("Для этого запуска используется отдельная копия сохранения.");
                cmd += Q(LevelScript) + " " + LevelKeys[levelIndex];
            }
            else {
                cmd += Q(Path.Combine(Tools,"bridge.py")) + " " + what;
                if (source != null) cmd += " --source " + Q(source);
                if (what.StartsWith("web-") && !RelayRoom && !File.Exists(Path.Combine(Environment.SystemDirectory,"msvcp140.dll"))) {
                    string redist = Path.Combine(Tools,@"redist\vc_redist.x64.exe");
                    if (AtelierPrompt.Ask(this, "Для WebRTC нужен Microsoft Visual C++ x64. Открыть официальный установщик из комплекта?",
                                        Brand, MessageBoxButtons.YesNo) == DialogResult.Yes) Open(redist);
                    Line("После установки Microsoft Visual C++ x64 запустите подключение ещё раз.");
                    return;
                }
            }
            if (level || what.EndsWith("host") || what.EndsWith("join") || what == "offline") {
                Line(ProfileNames[preset.SelectedIndex]);
                cmd += " --profile " + ProfileKeys[preset.SelectedIndex];
                cmd += " --buttons " + Layouts[buttons.SelectedIndex];
                cmd+=" --presence";
                if(probeNext) {cmd+=" --flicker";probeNext=false;}
                Status(level || what == "offline" ? "offline" : what.EndsWith("host") ? "host_wait" : "join_wait");
            }
            var result = await Child(Py, cmd);
            if (result == 2 && what=="series") { cancelled=true;Line("Сохранены завершённые замеры.");return; }
            if (roomCancelled) {
                cancelled=true; Line("Подключение отменено.");return;
            }
            if (result == 2 && !cancel.Enabled && (what == "prepare" || what == "install" || what=="series" || preparingForPlay)) {
                cancelled=true;
                Line(what=="install"?"Установка приостановлена.":"Операция отменена.");
            } else if (result != 0) {
                if(!pairingFailed)Line("Код завершения   " + result);
                if (level) Line(@"Папка тестовых сеансов   Liftoff-Dev\build\level-test\runs");
                else if (!pairingFailed && !webRouteFailed && what != "install" && what != "fps") Line("Журнал игры   Liftoff-Dev\\games\\Orbitals\\Orbitals.log");
            } else {
                ok = true;
                if(what=="install")ForgetInstall();
            }
        } catch (Exception ex) { Line(ex.Message); }
        finally {
            bool preparing=preparingForPlay;
            EndRoomSheet();
            output.Visible=true;
            preparingForPlay=false;
            virtualLanSession=false;
            working = false;
            portraitResult=cancelled?-1:!ok?7:(what=="install" || what=="prepare")?6:-1;
            SetInGame(false);
            Status("idle");
            copy.Visible = false;
            answer.Clear();
            shareCode = transfer = "";
            bar.Visible = answer.Visible = submit.Visible = cancel.Visible = false;
            pair.Text = request.Text = "";
            AcceptButton = null;
            if (!ok) title.Text = cancelled?"Операция отменена":"Операция не завершена";
            else if (what != "fps") title.Text = what == "install" ? "Установка завершена" : what == "prepare" ? "Шейдеры проверены" : "Сеанс завершён";
            telemetry.Visible=false;
            if(ok && what=="series")title.Text="Автотест завершён";
            if(ok && what=="backup")title.Text="Копия сохранена";
            if(ok && what=="restore")title.Text="Прогресс восстановлен";
            if(ok && what=="check")title.Text="Проверка пройдена";
            if(ok && what=="repair")title.Text="Файлы проверены";
            back.Text = (level||what=="series") && HasLevelTests() ? "К уровням" : new[]{"backup","restore","check","repair"}.Contains(what) ? "К сервису" : Installed() ? "В меню" : "К установке";
            back.Visible = true;
            if(what!="install" && what!="prepare" && what!="fps" && !preparing)FinishSessionLog(ok,cancelled);
            // VirtualRoom depends on working, so use the mode passed to this run.
            if(!ok && !cancelled && pairingFailed)ShowPairingFailure(virtualLan);
            if(!ok && !cancelled && webRouteFailed)ShowRoomFallback();
            if((cancelled || (!ok && pairingFailed)) && RelayRoom && !preparing)
                back.Text="К подключению";
            if (what=="fps") FinishPerformanceReport(ok);
            if (what=="repair" && ok) usingPreviousKit=false;
            if (revertedKit) {
                title.Text="Обновление отменено";
                hint.Text="Игра не запустилась. Вернул прежние компоненты. Сохранения на месте. Запустите игру ещё раз.";
            }
            if (what=="install" || what=="prepare" || preparing) FinishSetupView(ok,cancelled);
            if(what=="install" && !ok && pendingSource!=null) {
                back.Text="Продолжить";
                ShowRetryOptions();
                if(cancelled) {
                    title.Text="Установка на паузе";
                    hint.Text="Нажмите «Продолжить» или закройте окно. При следующем запуске лаунчер проверит файлы и продолжит установку.";
                }
            }
            if (ok && what == "install") {ReloadGameChoices(); LoadLocalCover(); Home(); hint.Text=shortcutWarning?"Игра установлена. Создайте ярлык через «Сервис» → «Расположение».":skippedShaders>0?ShaderNotice():"Установка завершена. Выберите локальную игру или подключитесь к напарнику.";}
            if(closeAfterPause)BeginInvoke((Action)Close);
            else if(what=="install" || what=="prepare" || preparing)NotifySetupResult(ok);
        }
    }
}
