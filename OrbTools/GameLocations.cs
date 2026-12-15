// Hex3lune's WitchWare. AGPL-3.0 with the terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed partial class OrbitalsPC {
    // Only locations are stored per Windows user. Game data and the encrypted resume
    // checkpoint stay with the selected installation. Neither path depends on the EXE.
    const string LibraryKey=@"Software\Hex3lune\WitchWare";
    const string GameId="Orbitals";
    static string Stored(string key,string name) {
        try {
            using(var k=Registry.CurrentUser.OpenSubKey(LibraryKey+key))
                return k==null?"":k.GetValue(name,"",RegistryValueOptions.DoNotExpandEnvironmentNames) as string??"";
        } catch {return "";}
    }
    static void Store(string key,string name,string value) {
        using(var k=Registry.CurrentUser.CreateSubKey(LibraryKey+key))
            k.SetValue(name,value,RegistryValueKind.String);
    }
    static string SavedFolder(string game) {return Stored(@"\Games\"+game,"InstallDir");}
    static void RememberFolder(string game,string dir) {
        Store(@"\Games\"+game,"InstallDir",new DirectoryInfo(dir).FullName.TrimEnd('\\'));
    }
    static string LauncherFile {get{return Assembly.GetExecutingAssembly().Location;}}
    static string DesktopPath {get{return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);}}
    static bool At(string x,string y) {
        return !String.IsNullOrEmpty(x) && !String.IsNullOrEmpty(y) &&
            String.Equals(Path.GetFullPath(x).TrimEnd('\\'),Path.GetFullPath(y).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);
    }
    static bool InsideManagedFolder(string path,string folder) {
        return new[]{"Liftoff-Dev","OrbTools","Orbitals_components","Orbitals_saved"}.Any(
            name=>Path.GetFullPath(path).StartsWith(Path.Combine(folder,name)+"\\",StringComparison.OrdinalIgnoreCase));
    }
    static string LocalPath(string raw,bool folder) {
        string s=raw.Trim().Trim('"');
        if(s.Length<3 || s[1]!=':' || !Char.IsLetter(s[0]) || (s[2]!='\\' && s[2]!='/') ||
           s.IndexOf(':',2)>=0 || s.IndexOfAny(new[]{'*','?','"','<','>','|'})>=0)
            throw new IOException("Укажите полный путь на локальном диске.");
        if(s.Replace('/','\\').Split('\\').Any(v=>v.EndsWith(".") || v.EndsWith(" ")))
            throw new IOException("Проверьте путь. Имена папок не должны оканчиваться точкой или пробелом.");
        string path=Path.GetFullPath(s).TrimEnd('\\');
        if(path.Length<4)throw new IOException("Выберите отдельную папку, а не корень диска.");
        var drive=new DriveInfo(Path.GetPathRoot(path));
        if(!drive.IsReady || (drive.DriveType!=DriveType.Fixed && drive.DriveType!=DriveType.Removable))
            throw new IOException("Выберите доступный локальный диск.");
        if(folder && !String.Equals(drive.DriveFormat,"NTFS",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Для игры нужна папка на диске NTFS.");
        CheckRecoveryPath(path);
        return path;
    }
    static bool Recognized(string path) {
        return File.Exists(Path.Combine(path,@"OrbTools\kit.manifest.json")) &&
            Directory.Exists(Path.Combine(path,"Liftoff-Dev"));
    }
    static bool HasInstall(string path) {
        return Recognized(path) || File.Exists(Path.Combine(path,".witchware-install")) ||
            Directory.Exists(Path.Combine(path,"Orbitals_saved"));
    }
    static void SelectGameRoot() {
        // Compatibility with portable installs. Test modes never consult or change the profile.
        string saved=SavedFolder(GameId);
        try {
            if(saved!="") {
                string p=LocalPath(saved,true);
                if(HasInstall(p)) {Root=p+"\\";return;}
            }
            if(HasInstall(LauncherDirectory))RememberFolder(GameId,LauncherDirectory);
        } catch { /* An offline disk can be reconnected on the installation page. */ }
    }
    void RefreshLauncherPath() {
        if(preview)return;
        try {
            string before=Stored("","ShortcutTarget");
            if(before.Length==0 || At(before,LauncherFile))return;
            DesktopShortcut.Refresh(LauncherFile,DesktopPath,before);
            if(!File.Exists(before))Store("","ShortcutTarget",LauncherFile);
        } catch { /* A read-only desktop must not prevent startup. */ }
    }
    static void EnsureShortcut() {
        DesktopShortcut.Create(LauncherFile,DesktopPath);
        Store("","ShortcutTarget",LauncherFile);
    }
    static void ActivateFolder(string path) {
        RememberFolder(GameId,path);
        Root=path.TrimEnd('\\')+"\\";
    }

    TextBox installNup,installDir;
    Label installNote;
    Key chooseDir,installButton;
    static TextBox PathBox(Control host,string caption,int x,int y,int width) {
        var box=new TextBox {Bounds=new Rectangle(x,y,width,32),MaxLength=4096,
            Font=new Font("Segoe UI",16,GraphicsUnit.Pixel),BackColor=PanelColor,ForeColor=Pale,
            BorderStyle=BorderStyle.FixedSingle,AccessibleName=caption};
        host.Controls.Add(box);
        return box;
    }
    string PickLocation(IWin32Window owner,string prompt,string initial,bool create) {
        using(var d=new FolderBrowserDialog{Description=prompt,ShowNewFolderButton=create}) {
            if(Directory.Exists(initial))d.SelectedPath=initial;
            return d.ShowDialog(owner)==DialogResult.OK?d.SelectedPath:null;
        }
    }
    void BuildInstallChoices() {
        TextAt(setup,"1    Путь к вашей лицензионной копии игры",0,2,AreaW,26,16,Blush,true);
        installNup=PathBox(setup,"Путь к вашей лицензионной копии игры",0,38,327);
        Btn(setup,"Выбрать",338,31,118,40,PanelColor,delegate{
            string s=PickSource();
            if(s!=null){installNup.Text=s;installNup.SelectionStart=s.Length;installNup.ScrollToCaret();}
        },"folder");
        TextAt(setup,"2    Папка установки",0,85,AreaW,26,16,Blush,true);
        installDir=PathBox(setup,"Папка игры",0,121,327);
        chooseDir=Btn(setup,"Обзор",338,114,118,40,PanelColor,delegate{
            string s=PickLocation(this,"Пустая папка для Orbitals",installDir.Text,true);
            if(s!=null)installDir.Text=s;
        },"folder");
        installNote=TextAt(setup,"",0,170,AreaW,82,15,Muted);
        Btn(setup,"Найти игру",0,254,214,41,PanelColor,()=>ShowLocation(false),"folder");
        Btn(setup,"Справка  ·  F1",226,254,230,41,PanelColor,OpenGuide,"guide");
        Btn(setup,"В библиотеку",0,313,202,48,PanelColor,Library,"back");
        installButton=Btn(setup,"Установить",214,313,242,48,Ice,BeginInstall);
        installNup.TextChanged+=delegate{ShowChoiceStatus();};
        installDir.TextChanged+=delegate{ShowChoiceStatus();};
    }
    const int InstallSpaceGiB=35;
    static void CheckInstallSpace(string drive,long bytes) {
        const long gib=1024L*1024*1024;
        if(bytes>=InstallSpaceGiB*gib)return;
        // Round down so a volume just below the minimum never reads as sufficient.
        string free=(Math.Floor(bytes*10d/gib)/10).ToString("0.0",System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
        throw new IOException("На диске "+drive+" свободно "+free+" ГиБ. Нужно "+InstallSpaceGiB+
            " ГиБ. Освободите место или выберите другой диск.");
    }
    static bool SameInstallFolder(string text) {
        try {
            string value=text.Trim().Trim('"');
            return Path.IsPathRooted(value) && At(value,Root) && HasInstall(Root);
        } catch(Exception e) {
            if(e is ArgumentException || e is IOException || e is NotSupportedException || e is UnauthorizedAccessException)return false;
            throw;
        }
    }
    void ShowChoiceStatus() {
        installButton.Enabled=installNup.Text.Trim().Length>0 && installDir.Text.Trim().Length>0;
        installNote.ForeColor=Muted;
        installNote.Text=!preview && SameInstallFolder(installDir.Text)
            ? "Продолжу в этой папке. Для новой установки выберите другую пустую папку. Старые файлы останутся на месте."
            : "Установка без интернета. Нужно "+InstallSpaceGiB+" ГиБ на диске NTFS.\nИсходный файл останется на месте. На рабочем столе появится ярлык WitchWare.";
    }
    void ShowInstallChoices() {
        bool existing=!preview && HasInstall(Root);
        installDir.ReadOnly=false;
        chooseDir.Enabled=true;
        if(existing && String.IsNullOrWhiteSpace(installDir.Text))installDir.Text=Root.TrimEnd('\\');
        if(!preview && String.IsNullOrWhiteSpace(installNup.Text) && !String.IsNullOrEmpty(pendingSource) &&
           File.Exists(pendingSource))installNup.Text=pendingSource;
        ShowChoiceStatus();
        if(!existing && !preview && installDir.Text.Length==0 && SavedFolder(GameId)!="")
            installNote.Text="Старая папка недоступна. Подключите диск или нажмите «Найти игру» и укажите папку с OrbTools и Liftoff-Dev.";
    }
    static string InstallDestination(string text,string source) {
        string selected=LocalPath(text,true);
        return At(selected,Root) && HasInstall(Root) ? selected : NewFolder(selected,source,true);
    }
    static string ValidateNup(string text) {
        string p=LocalPath(text,false);
        if(!File.Exists(p) || !Path.GetExtension(p).Equals(".nup",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Выберите файл игры кнопкой «Выбрать». Требования к копии указаны в справке (F1).");
        using(var f=new BinaryReader(File.OpenRead(p))) {
            if(f.BaseStream.Length<128 || f.ReadUInt32()!=0x0150554e || f.ReadUInt16()!=128 || f.ReadUInt16()!=1)
                throw new IOException("Не удалось распознать игру. Проверьте совместимость в справке (F1).");
            f.BaseStream.Position=64;
            if(f.ReadInt64()!=f.BaseStream.Length)throw new IOException("Размер файла не совпадает с ожидаемым. Проверьте, завершено ли копирование.");
        }
        return p;
    }
    static string NewFolder(string value,string source,bool install) {
        string dest=LocalPath(value,true);
        if(dest.Length>120)throw new IOException("Выберите более короткий путь, чтобы поместились файлы сборки.");
        if(File.Exists(dest))throw new IOException("Вместо файла выберите папку для установки.");
        for(var p=Directory.GetParent(dest);p!=null;p=p.Parent)
            if(Recognized(p.FullName))throw new IOException("Выберите папку за пределами другой установки.");
        if(!install && (At(dest,source) || dest.StartsWith(source.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Выберите папку за пределами текущей установки.");
        if(Directory.Exists(dest))foreach(var path in Directory.EnumerateFileSystemEntries(dest)) {
            if(install && (At(path,source) || At(path,LauncherFile)))continue;
            if(install && At(dest,LauncherDirectory) &&
              (Path.GetFileName(path)==".witchware-atelier.txt" || Path.GetFileName(path)==Release.DirectoryName))continue;
            throw new IOException("В этой папке есть другие файлы. Выберите пустую папку или создайте новую.");
        }
        if(install)CheckInstallSpace(dest.Substring(0,2),new DriveInfo(Path.GetPathRoot(dest)).AvailableFreeSpace);
        Directory.CreateDirectory(dest);
        CheckRecoveryPath(dest);
        string test=Path.Combine(dest,".witchware-write-"+Guid.NewGuid().ToString("N"));
        using(new FileStream(test,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}
        return dest;
    }
    void BeginInstall() {
        if(preview || working)return;
        try {
            string source=ValidateNup(installNup.Text);
            if(!EnsureActivation(false))return;
            string dest=InstallDestination(installDir.Text,source);
            bool switched=!At(dest,Root);
            ActivateFolder(dest);
            // The old folder keeps its own checkpoint. Never resume its job under a new root.
            if(switched)pendingSource=null;
            try {EnsureShortcut();shortcutWarning=false;}catch {shortcutWarning=true;}
            Run("install",null,source);
        } catch(Exception e) {
            installNote.ForeColor=Blush;
            installNote.Text=e.Message;
        }
    }
    bool shortcutWarning;

    static string ValidateGameFolder(string text) {
        string path=LocalPath(text,true);
        if(!Recognized(path)) {
            string upper=ResolveRoot(path).TrimEnd('\\');
            if(!Recognized(upper))throw new IOException("Выберите папку с OrbTools и Liftoff-Dev.");
            path=upper;
        }
        foreach(string name in new[]{@"OrbTools\kit.manifest.json",@"Liftoff-Dev\python\python.exe",
            @"Liftoff-Dev\games\Orbitals\Orbitals.exe",@"Liftoff-Dev\games\Orbitals\Orbitals_code.dll",
            @"Liftoff-Dev\games\Orbitals\Orbitals_data\exefs\main"}) {
            string item=Path.Combine(path,name);
            CheckRecoveryPath(item);
            if(!File.Exists(item))throw new IOException("Установка неполная. Не найден "+Path.GetFileName(item)+".");
        }
        return path;
    }

    // Never use a manually chosen folder as a code source. The active folder
    // alone may have its Python tree rebuilt, preserving the old one in full.
    static bool CheckMovePython(string folder,ZipArchive kit,ZipArchive zip,bool active) {
        string home=Path.Combine(folder,"Liftoff-Dev");
        string py=Path.Combine(home,"python");
        CheckRecoveryPath(py);
        string config=Path.Combine(home,"pyvenv.cfg");
        CheckRecoveryPath(config);
        if(File.Exists(config) || Directory.Exists(config))throw new IOException("Обнаружена сторонняя среда Python.");
        if(!KnownInstallAt(folder,kit))throw new IOException("Не удалось подтвердить, что это установка WitchWare.");
        var extras=PythonExtras(py,zip);
        if(extras!=null && extras.Count==0)return false;
        // Bytecode is never whitelisted for execution. It can only trigger a
        // backed-up replacement after the original package files all match.
        if(active && At(folder,Root) && extras!=null && extras.All(path=>
                path.EndsWith(".pyc",StringComparison.OrdinalIgnoreCase) &&
                String.Equals(Path.GetFileName(Path.GetDirectoryName(path)),"__pycache__",StringComparison.OrdinalIgnoreCase)))
            return true;
        throw new IOException("Python отличается от комплекта. Проверьте файлы установки.");
    }
    static bool MoveRequiresRecovery(string source) {
        using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("Kit.zip"))
        using(var kit=new ZipArchive(resource,ZipArchiveMode.Read))
        using(var zip=BundledPython(kit))
            return CheckMovePython(source,kit,zip,true);
    }
    static string MoverDirectory(string from,string to) {
        string temp=LocalPath(Path.GetTempPath(),true);
        if(new[]{from,to}.Any(path=>At(temp,path) ||
            temp.StartsWith(path.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Временная папка Windows не должна находиться внутри папки игры.");
        string work=Path.Combine(temp,"ww-"+Guid.NewGuid().ToString("N"));
        if(File.Exists(work) || Directory.Exists(work))throw new IOException("Не удалось создать временную папку.");
        var access=new DirectorySecurity();
        access.SetAccessRuleProtection(true,false);
        using(var current=WindowsIdentity.GetCurrent())
            access.AddAccessRule(new FileSystemAccessRule(current.User,FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        Directory.CreateDirectory(work,access);
        CheckRecoveryPath(work);
        return work;
    }
    static void ReleaseMover(string work,ZipArchive zip) {
        // Only remove the pinned files we extracted. Never recurse into an
        // unexpected tree, replacement junction or directory outside the stage.
        try {
            string stage=Path.Combine(work,"python");
            var dirs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var entry in zip.Entries) {
                if(!entry.FullName.StartsWith("tools/",StringComparison.Ordinal) || entry.Name=="")continue;
                string path=Path.GetFullPath(Path.Combine(stage,entry.FullName.Substring(6)));
                if(!path.StartsWith(stage+"\\",StringComparison.OrdinalIgnoreCase))return;
                CheckRecoveryPath(path);
                if(MatchesEntry(path,entry))File.Delete(path);
                for(string d=Path.GetDirectoryName(path);d.Length>stage.Length;d=Path.GetDirectoryName(d))dirs.Add(d);
            }
            foreach(string d in dirs.OrderByDescending(x=>x.Length))
                if(Directory.Exists(d))Directory.Delete(d,false);
            CheckRecoveryPath(stage);
            if(Directory.Exists(stage))Directory.Delete(stage,false);
            Directory.Delete(work,false);
        } catch(IOException){} catch(UnauthorizedAccessException){}
    }
    static void MoveFiles(string from,string to,string mode,IProgress<int> meter) {
        if(mode!="copy" && mode!="cleanup" && mode!="relink")throw new ArgumentException("Недопустимая операция.");
        using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("Kit.zip"))
        using(var kit=new ZipArchive(resource,ZipArchiveMode.Read))
        using(var zip=BundledPython(kit)) {
            CheckMovePython(mode=="copy"?from:to,kit,zip,false);
            byte[] code;
            using(var output=new MemoryStream()) {
                using(var src=kit.GetEntry("OrbTools/relocate.py").Open())src.CopyTo(output);
                code=output.ToArray();
            }
            string work=MoverDirectory(from,to);
            try {
                string stage=Path.Combine(work,"python");
                ExtractInterpreter(stage,zip);
                RunMover(stage,code,from,to,mode,meter);
            } finally {ReleaseMover(work,zip);}
            if(mode!="cleanup")CheckMovePython(to,kit,zip,false);
        }
    }
    static void RunMover(string stage,byte[] code,string from,string to,string mode,IProgress<int> meter) {
        var info=new ProcessStartInfo(Path.Combine(stage,"python.exe"),
            "-I -B -S -X utf8 -u - --mode "+mode+" --source "+Q(from.TrimEnd('\\'))+" --target "+Q(to.TrimEnd('\\'))) {
            WorkingDirectory=stage,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,
            StandardErrorEncoding=Encoding.UTF8
        };
        info.EnvironmentVariables["PATH"]=Environment.SystemDirectory;
        using(var child=Process.Start(info)) {
            Task<string> errors=child.StandardError.ReadToEndAsync();
            using(var input=child.StandardInput.BaseStream)input.Write(code,0,code.Length);
            string line,last="";
            while((line=child.StandardOutput.ReadLine())!=null) {
                int n;
                if(line.StartsWith("@move ") && Int32.TryParse(line.Substring(6),out n) && n>=0 && n<=100)
                    meter.Report(n);
                else if(line.Trim()!="")last=line;
            }
            child.WaitForExit();
            string error=errors.Result.Trim();
            if(child.ExitCode!=0)
                throw new IOException(last.Length>0?last:error.Length>0?error:"Не удалось проверить файлы.");
        }
    }

    void ShowStorage(){ShowLocation(true);}
    void ShowLocation(bool move) {
        if(working || trackedGame!=null || pendingSource!=null || preview)return;
        using(var panel=new StorageWindow(this,move)) {
            if(panel.ShowDialog(this)!=DialogResult.OK)return;
        }
        adventures.Clear();bookLoaded=bookUnsaved=bookReadOnly=false;
        ReloadGameChoices();
        if(!move){
            if(gameBadge.Image!=null){var prior=gameBadge.Image;gameBadge.Image=null;prior.Dispose();}
            if(gameIcon!=null){gameIcon.Dispose();gameIcon=null;}
            LoadLocalCover();
        }
        if(move)ShowService();else Library();
    }

    sealed class StorageWindow : Form {
        sealed class TransferMeter : ProgressBar {
            public TransferMeter() {
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
            }
            protected override void OnPaint(PaintEventArgs e) {
                Fill(e.Graphics,PanelColor,0,0,Width,Height);
                Fill(e.Graphics,Ice,0,0,Width*Value/Maximum,Height);
            }
        }
        readonly OrbitalsPC app;
        readonly bool moving;
        readonly TextBox location;
        readonly Label note,status;
        readonly ProgressBar meter;
        readonly Key browse,apply,close,open,shortcut,exit;
        readonly TextBox current;
        bool active,done;
        internal StorageWindow(OrbitalsPC owner,bool move) {
            app=owner;moving=move;
            Text=move?"Расположение Orbitals":"Найти Orbitals";
            AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
            ClientSize=new Size(648,move?446:403);BackColor=Ink;
            DoubleBuffered=true;
            app.TextAt(this,Text,25,15,549,42,26,Pale,true);
            exit=app.DialogClose(this,"Закрыть окно расположения",Close);
            int extra=0;
            if(move) {
                // A long path remains selectable and scrollable with the keyboard.
                current=PathBox(this,"Текущая папка Orbitals",26,61,596);
                current.ReadOnly=true;
                current.ForeColor=Lilac;
                current.Text=Root.TrimEnd('\\');
                if(TextRenderer.MeasureText(current.Text,current.Font).Width>current.Width-8) {
                    current.Multiline=true;
                    current.WordWrap=true;
                    current.Height=52;
                    extra=23;
                    Height+=extra;
                }
                app.tips.SetToolTip(current,current.Text);
                open=app.Btn(this,"Папка игры",26,102+extra,267,41,PanelColor,()=>app.Open(Game),"folder");
                shortcut=app.Btn(this,"Создать ярлык на рабочем столе",305,102+extra,317,41,PanelColor,delegate{
                    if(active)return;
                    try {EnsureShortcut();app.shortcutWarning=false;status.Text="Ярлык на рабочем столе готов.";}
                    catch {status.Text="Проверьте доступ к рабочему столу.";}
                });
            } else {
                app.TextAt(this,"Если вы переместили игру или лаунчер, укажите папку установки.\nWitchWare проверит файлы и запомнит новый путь.",26,61,596,54,16,Lilac);
            }
            int y=move?163+extra:120;
            string caption=move?"Куда перенести игру":"Папка установленной игры";
            app.TextAt(this,caption,26,y,596,27,16,Blush,true);
            location=PathBox(this,caption,26,y+38,454);
            browse=app.Btn(this,"Обзор",492,y+32,130,41,PanelColor,delegate{
                string p=app.PickLocation(this,move?"Пустая папка для переноса":"Папка с OrbTools и Liftoff-Dev",location.Text,move);
                if(p!=null)location.Text=p;
            },"folder");
            note=app.TextAt(this,move?
                "Выберите пустую папку на диске NTFS. Игра, моды, сохранения и настройки переедут вместе. Прежние файлы удалятся только после проверки копии. Лаунчер и исходный файл останутся на месте.":
                "В нужной папке должны быть две подпапки — OrbTools и Liftoff-Dev.\nПовторная установка игры не понадобится.",26,y+87,596,65,15,Muted);
            note.AutoEllipsis=true;
            meter=new TransferMeter{Bounds=new Rectangle(26,y+155,596,7),Visible=false,AccessibleName="Проверка файлов Orbitals"};
            Controls.Add(meter);
            status=app.TextAt(this,"",26,y+169,596,44,15,Gold,true);
            var bar=DialogBar(this);
            close=app.Btn(bar,"Назад",25,11,220,42,PanelColor,Close,"back");
            apply=app.Btn(bar,move?"Перенести игру":"Подключить игру",257,11,364,42,Ice,Apply);
            apply.Enabled=false;
            location.TextChanged+=delegate{apply.Enabled=location.Text.Trim().Length>0;};
            CancelButton=close;
            ActiveControl=location;
            FormClosing+=delegate(object sender,FormClosingEventArgs e) {
                if(active && e.CloseReason!=CloseReason.WindowsShutDown)e.Cancel=true;
                if(done)DialogResult=DialogResult.OK;
            };
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            using(var pen=new Pen(Edge))e.Graphics.DrawRectangle(pen,0,0,Width-1,Height-1);
        }
        async void Apply() {
            if(active)return;
            if(done){DialogResult=DialogResult.OK;return;}
            active=true;
            apply.Enabled=close.Enabled=browse.Enabled=exit.Enabled=false;
            location.ReadOnly=true;
            if(open!=null)open.Enabled=shortcut.Enabled=false;
            meter.Visible=true;meter.Value=0;
            note.ForeColor=Muted;
            status.Text="Проверяю папки…";
            try {
                string source=moving?ValidateGameFolder(Root):SavedFolder(GameId);
                if(moving && InsideManagedFolder(LauncherFile,source))
                    throw new IOException("Сначала перенесите сам EXE за пределы служебных папок.");
                if(moving && !At(LauncherDirectory,source) && LauncherDirectory.StartsWith(source.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Вынесите лаунчер из вложенной папки игры.");
                string dest=moving?NewFolder(location.Text,source,false):ValidateGameFolder(location.Text);
                if(String.IsNullOrEmpty(source))source=dest;
                string step=moving?"Перенос и проверка":"Проверка установки";
                IProgress<int> progress=new Progress<int>(n=>{
                    if(IsDisposed || !active)return;
                    meter.Value=n;meter.Invalidate();status.Text=step+"   ·   "+n+"%";
                });
                if(moving && await Task.Run(()=>MoveRequiresRecovery(source))) {
                    if(!app.EnsureActivation(true,this)){
                        status.Text="Перенос отменён. Путь к игре не изменён.";
                        meter.Visible=false;
                        return;
                    }
                    status.Text="Восстанавливаю Python из лаунчера…";
                    string saved=await Task.Run((Func<string>)PrepareInterpreter);
                    if(saved!=null)note.Text="Прежние файлы Python сохранены в Orbitals_components.";
                }
                status.Text=step+"…";
                await Task.Run(()=>MoveFiles(source,dest,moving?"copy":"relink",progress));
                ValidateGameFolder(dest);
                ActivateFolder(dest);
                done=true;
                if(current!=null) {
                    current.Text=dest;
                    app.tips.SetToolTip(current,dest);
                }
                if(moving) {
                    step="Освобождаю прежнюю папку";
                    status.Text=step+"…";
                    await Task.Run(()=>MoveFiles(source,dest,"cleanup",progress));
                }
                meter.Value=100;meter.Invalidate();
                note.Text=dest;
                status.Text=moving?"Игра перенесена. Новый путь сохранён.":"Игра подключена.";
                if(!moving && Stored("","ShortcutTarget")=="") {
                    try {EnsureShortcut();}catch {note.Text="Игра доступна. Не удалось создать ярлык на рабочем столе.";}
                }
            } catch(Exception e) {
                meter.Visible=false;
                note.ForeColor=Blush;note.Text=e.Message;
                status.Text=done?"Новый путь сохранён. Остались файлы в старой папке.":"Путь к игре не изменён.";
            } finally {
                active=false;
                if(!IsDisposed) {
                    exit.Enabled=apply.Enabled=true;
                    if(done) {apply.Text="Готово";close.Visible=false;apply.Select();}
                    else {location.ReadOnly=false;browse.Enabled=close.Enabled=true;}
                    if(open!=null)open.Enabled=shortcut.Enabled=true;
                }
            }
        }
    }
}
