using System;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    // Copy only the text of the current view, never stdin, an invite field,
    // a file from disk or the raw session log. Redaction leaves the UI intact.
    static readonly System.Text.RegularExpressions.Regex PrivateLogValue =
        new System.Text.RegularExpressions.Regex(
            @"(?ix)(?: (?:WW[QL]1|IP1|ORB[12]-[HJ])-[a-z0-9_-]+ | WW1(?:[\s-]*[A-Z2-9]){36} " +
            @"| \b(?:gh[pousr]_|github_pat_)[a-z0-9_]+ | \b(?:https?|wss?|file)://\S+ " +
            @"| (?<![\w.])(?:\d{1,3}\.){3}\d{1,3}(?::\d+)?(?![\w.]) " +
            @"| (?<![\w:])(?=[a-f0-9:]*::|(?:[a-f0-9]{1,4}:){7})[a-f0-9:]+(?:%[\w.-]+)?(?![\w:]) " +
            @"| (?<!\w)(?:[a-z]:[\\/]|\\\\|//)[^\r\n]* " +
            @"| [\w.+-]+@[\w.-]+\.[a-z]{2,} | (?<!\w)[a-z0-9_+/=-]{48,}(?!\w) )",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(60));
    static readonly System.Text.RegularExpressions.Regex PrivateLogLine =
        new System.Text.RegularExpressions.Regex(
            @"(?i)^\s*(?:@|файл игры\b|исходный файл\b|report id\b|путь к вашей|код приглашения|(?:[0-9] *){6}$)" +
            @"|(?:\.nup\b|\.nca\b|\.xci\b|\.nsp\b|(?:пароль|password|token|secret|authorization|ключ активации|код комнаты)\s*[:=])",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(60));

    static string CleanLog(string source) {
        if(String.IsNullOrWhiteSpace(source))return "";
        var text=new StringBuilder();
        bool hidden=false;
        using(var reader=new StringReader(source)){
            string row;
            while((row=reader.ReadLine())!=null) {
                if(row.Length>4096 || PrivateLogLine.IsMatch(row)){hidden=true;continue;}
                var clean=PrivateLogValue.Replace(row,"[скрыто]");
                if(clean!=row)hidden=true;
                text.AppendLine(clean);
            }
        }
        if(hidden)text.AppendLine("Часть данных скрыта при копировании.");
        return text.ToString().Trim();
    }

    Key ReportButton(Control parent,int x,int y,int width,Func<string> read){
        Key button=null;
        const string caption="Копировать текст";
        var feedback=new System.Windows.Forms.Timer{Interval=2300};
        Action reset=delegate{
            feedback.Stop();
            button.Text=caption;
            button.Glyph="copyreport";
            button.Invalidate();
        };
        button=Btn(parent,caption,x,y,width,42,PanelColor,delegate{
            string result;
            try {
                string body=read();
                if(String.IsNullOrWhiteSpace(body))result="Отчёт пуст";
                else {
                    Clipboard.SetText("WitchWare  ·  "+LocalReleaseTag+"  ·  Orbitals\r\n"+body.Trim());
                    result="Скопировано";
                }
            } catch(ExternalException){result="Буфер занят";}
              catch(System.Text.RegularExpressions.RegexMatchTimeoutException){result="Проверьте журнал";}
              catch(IOException){result="Ошибка чтения";}
              catch(UnauthorizedAccessException){result="Нет доступа";}
            feedback.Stop();
            button.Glyph=result=="Скопировано"?"done":"copyreport";
            button.Text=result;
            button.Invalidate();
            feedback.Start();
        },"copyreport");
        button.AccessibleName=caption;
        button.AccessibleDescription="Копирует текст в буфер обмена. Ctrl+Shift+C";
        feedback.Tick+=delegate{reset();};
        button.VisibleChanged+=delegate{if(!button.Visible && !button.IsDisposed)reset();};
        button.Disposed+=delegate{feedback.Dispose();};
        tips.SetToolTip(button,"Ctrl+Shift+C  ·  Копировать текст отчёта. Перед отправкой проверьте его содержимое.");
        return button;
    }

    Key FriendButton(Control parent,int x,int y,int width){
        const string caption="Скопировать журнал";
        Key button=null;
        var feedback=new System.Windows.Forms.Timer{Interval=3600};
        Action reset=delegate{
            feedback.Stop();
            button.Text=caption;
            button.Glyph="file";
            button.Invalidate();
        };
        button=Btn(parent,caption,x,y,width,42,Ice,delegate{
            reset();
            var owner=button.FindForm();
            if(CopyFriendReport(owner)){
                button.Glyph="done";
                button.Text="Файл готов  ·  Ctrl+V";
                feedback.Start();
            } else if(!String.IsNullOrEmpty(FriendReportPath)){
                if(AtelierPrompt.Ask(owner,"Файл сохранён, но буфер обмена занят. Открыть папку с журналом?",
                    "Журнал готов",MessageBoxButtons.YesNo)==DialogResult.Yes)
                    Open(Path.GetDirectoryName(FriendReportPath));
            } else AtelierPrompt.Ask(owner,FriendReportStatus,"Не удалось создать журнал",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        },"file");
        button.AccessibleName=caption;
        button.AccessibleDescription="Создать файл TXT без личных данных и скопировать для вставки в чат.";
        tips.SetToolTip(button,"Файл TXT для отправки через Ctrl+V. Лаунчер ничего не отправляет сам.\nПапка  ·  %LOCALAPPDATA%\\Hex3lune\\WitchWare\\Reports");
        feedback.Tick+=delegate{reset();};
        button.VisibleChanged+=delegate{if(!button.Visible && !button.IsDisposed)reset();};
        button.Disposed+=delegate{feedback.Dispose();};
        return button;
    }

    void LayoutLog(bool full){
        output.SetBounds(full?14:10,full?54:9,AreaW-(full?28:19),full?194:141);
        busy.Invalidate();
    }
    void FinishSessionLog(bool ok,bool cancelled){
        pair.Visible=request.Visible=false;
        LayoutLog(true);
        if(output.TextLength>0){
            output.SelectionStart=output.TextLength;
            output.ScrollToCaret();
        }
        bool played=action=="offline" || action=="host" || action=="join" || action=="web-join" || action=="web-host";
        if(cancelled)hint.Text="Операция остановлена. Можно вернуться в меню.";
        else if(!ok)hint.Text="Нажмите «Скопировать журнал» и вставьте файл в чат через Ctrl+V.";
        else if(played)hint.Text="Замеры в «Отчёте FPS». Чтобы поделиться файлом, нажмите «Скопировать журнал», затем Ctrl+V в чате.";
    }
    Key copyReport,fileReport;
    void BuildReportTools(){
        copyReport=ReportButton(footer,435,10,206,delegate{
            if(service.Visible)return ServiceReport();
            if(!busy.Visible || !(output.Visible || fpsCard.Visible))return "";
            string body=CleanLog(output.Text);
            if(body.Length==0)return "";
            string context=action=="fps"?"Отчёт FPS":action=="install"?"Установка":
                           action=="prepare"?"Шейдеры":action=="web-host" || action=="host"?"Сетевая игра · Ведущий":
                           action=="web-join" || action=="join"?"Сетевая игра · Напарник":"Журнал";
            return context+"\r\n\r\n"+body;
        });
        fileReport=FriendButton(footer,653,10,238);
        fileReport.Visible=copyReport.Visible=false;
        EventHandler update=delegate{
            bool active=service.Visible || (busy.Visible && (output.Visible || fpsCard.Visible) && output.TextLength>0);
            if(copyReport.Visible!=active)copyReport.Visible=active;
            if(fileReport.Visible!=active)fileReport.Visible=active;
            int right=active?510:0;
            if(footer.Padding.Right!=right)footer.Padding=new Padding(0,0,right,0);
        };
        service.VisibleChanged+=update;
        output.VisibleChanged+=update;
        output.TextChanged+=update;
        fpsCard.VisibleChanged+=update;
        footer.VisibleChanged+=update;
    }

    static string SeriesDir {get{return Path.Combine(LevelRoot,"results");}}
    Panel service;
    Key serviceBack;
    Key serviceHistory, serviceLevels, serviceSummary;
    Label serviceNote;
    Label hardware, telemetry;
    static int detected=-1;
    static string hardwareText;
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Card {
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Name;
        public uint Vendor, Device, Subsystem, Revision;
        public UIntPtr Dedicated, System, Shared;
        public long Id;
        public uint Flags;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Ram {
        public uint Length, Usage;
        public ulong Total, Available, Swap, FreeSwap, Virtual, FreeVirtual, Ext;
    }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Ram r);
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid guid,out IntPtr factory);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int NextCard(IntPtr factory,uint i,out IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int Info(IntPtr device,out Card description);
    static T Method<T>(IntPtr obj,int slot) where T:class {
        var address=Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*IntPtr.Size);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(address,typeof(T));
    }
    static int Suggest(int threads,ulong ram,ulong vram,bool gpuKnown) {
        const ulong gb=1073741824;
        return threads<8 || (ram>0 && ram<15*gb) || (gpuKnown && vram<6*gb) ? 1:0;
    }
    static int Detect() {
        if(detected>=0) return detected;
        var mem=new Ram{Length=(uint)Marshal.SizeOf(typeof(Ram))};
        GlobalMemoryStatusEx(ref mem);
        ulong best=0;
        string model=null;
        IntPtr dx=IntPtr.Zero;
        try {
            var id=new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
            if(CreateDXGIFactory1(ref id,out dx)==0) {
                var next=Method<NextCard>(dx,12);
                for(uint i=0;i<32;i++){
                    IntPtr dev;
                    if(next(dx,i,out dev)!=0 || dev==IntPtr.Zero) break;
                    try {
                        Card gpu;
                        if(Method<Info>(dev,10)(dev,out gpu)!=0 || (gpu.Flags&2)!=0)continue;
                        ulong capacity=gpu.Dedicated.ToUInt64();
                        if(model==null || capacity>best){best=capacity;model=gpu.Name;}
                    } finally {Marshal.Release(dev);}
                }
            }
        } catch(DllNotFoundException){} catch(EntryPointNotFoundException){}
        finally { if(dx!=IntPtr.Zero)Marshal.Release(dx); }
        int count=Environment.ProcessorCount;
        detected=Suggest(count,mem.Total,best,model!=null);
        hardwareText=(model??"Видеокарта не определена")+
            (model==null?"":"  ·  "+(best/1073741824.0).ToString("0.#")+" ГБ")+
            "\n"+count+" потоков CPU  ·  "+(mem.Total/1073741824.0).ToString("0")+" ГБ ОЗУ";
        return detected;
    }
    static void WriteProfile(int index) {
        Directory.CreateDirectory(Tools);
        File.WriteAllText(FrameFile,ProfileKeys[index]);
    }
    void RememberProfile(){
        if(preview)return;
        try {
            int idx=preset.SelectedIndex;
            if(idx!=ReadProfileIndex()){
                var o=ReadSettings(); o.ResetFpsOverride=true;
                GameOptions.Save(Game,o);
            }
            WriteProfile(idx);
        } catch(Exception e){AtelierPrompt.Ask(this,e.Message,"Не удалось запомнить профиль");}
    }
    Tab serviceGame,serviceFiles;
    Tab ServiceTab(string text,string glyph,int x) {
        var tab=new Tab{Text=text,Glyph=glyph,Bounds=new Rectangle(x,0,222,43),Cursor=Cursors.Hand,
            Font=new Font("Segoe UI Semibold",15,GraphicsUnit.Pixel),BackColor=Ink,ForeColor=Pale};
        service.Controls.Add(tab);
        return tab;
    }
    void BuildService(){
        service=new Panel {Bounds=new Rectangle(AreaX,100,AreaW,410),BackColor=Ink,Visible=false};
        Controls.Add(service);
        serviceBack=Btn(this,"Назад",AreaX+AreaW-148,41,148,42,PanelColor,Home,"back");
        serviceBack.Visible=false;
        serviceGame=ServiceTab("Игра и сеансы","offline",0);
        serviceFiles=ServiceTab("Файлы и ремонт","folder",234);
        var game=new Panel{Bounds=new Rectangle(0,55,AreaW,325),BackColor=Ink};
        var files=new Panel{Bounds=game.Bounds,BackColor=Ink,Visible=false};
        service.Controls.AddRange(new Control[]{game,files});
        serviceGame.CheckedChanged+=delegate{game.Visible=serviceGame.Checked;};
        serviceFiles.CheckedChanged+=delegate{files.Visible=serviceFiles.Checked;};
        serviceGame.Checked=true;

        TextAt(game,"Данные игры",0,4,AreaW,25,17,Blush,true);
        Btn(game,"Сохранения",0,36,222,46,PanelColor,ShowSaves,"folder");
        Btn(game,"Моды",234,36,222,46,PanelColor,ShowMods,"levels");
        TextAt(game,"Сеансы",0,99,AreaW,25,17,Blush,true);
        serviceHistory=Btn(game,"История",0,131,222,46,PanelColor,ShowAdventures,"guide");
        tips.SetToolTip(serviceHistory,"Время в игре, частота кадров и рекомендации по сеансам.");
        var events=Btn(game,"Журнал событий",234,131,222,46,PanelColor,ShowIncidents,"fps");
        tips.SetToolTip(events,"Автозапись просадок FPS, затемнений и проблем со связью. Только текст на этом ПК.");
        var card=new Panel{Bounds=new Rectangle(0,194,AreaW,131),BackColor=Footer};
        game.Controls.Add(card);
        TextAt(card,"Этот компьютер",15,12,415,24,16,Lilac,true);
        hardware=TextAt(card,"",15,36,424,42,15,Pale);
        var profileKey=Btn(card,"Подобрать профиль",14,83,211,38,PanelColor,delegate{
            if(preview)return;
            preset.SelectedIndex=SuggestedProfile(); RememberProfile(); Home();
        },"screen");
        tips.SetToolTip(profileKey,"Выбрать профиль по характеристикам этого ПК.");
        Btn(card,"Расположение",235,83,207,38,PanelColor,ShowStorage,"folder");

        TextAt(files,"Компоненты",0,4,AreaW,25,17,Blush,true);
        TextAt(files,"Для ремонта используются файлы из лаунчера.",0,33,AreaW,25,15,Muted);
        Btn(files,"Проверить файлы",0,66,222,45,PanelColor,()=>Run("check"),"done");
        Btn(files,"Исправить файлы",234,66,222,45,PanelColor,delegate{
            if(AtelierPrompt.Ask(this,"Заменить отличающиеся компоненты файлами из этого комплекта? Текущие версии будут сохранены отдельно. Сохранения и данные игры останутся на месте.","Восстановление компонентов",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes) Run("repair");
        },"shaders");
        TextAt(files,"Диагностика",0,131,AreaW,25,17,Blush,true);
        serviceSummary=Btn(files,"Сохранить сводку",0,162,222,44,PanelColor,ExportServiceReport,"file");
        serviceLevels=Btn(files,"Тест уровней",234,162,222,44,PanelColor,delegate{
            if(working)return;
            service.Visible=serviceBack.Visible=false;
            OpenLevels();
        },"levels");
        // The second click would otherwise start the level directly under this button.
        serviceLevels.MouseDown+=delegate(object sender,MouseEventArgs e) {
            if(e.Button!=MouseButtons.Left)return;
            var p=serviceLevels.PointToScreen(e.Location);
            var size=SystemInformation.DoubleClickSize;
            levelClickArea=new Rectangle(p.X-size.Width/2,p.Y-size.Height/2,size.Width,size.Height);
            levelClickAt=Environment.TickCount;
        };
        var danger=new Panel{Bounds=new Rectangle(0,231,AreaW,89),BackColor=Footer};
        files.Controls.Add(danger);
        TextAt(danger,"Можно оставить прогресс, настройки и исходный файл.",12,13,243,66,15,Muted);
        var remove=Btn(danger,"Удалить игру…",259,22,184,45,H(0x482039),UninstallGame);
        tips.SetToolTip(remove,"Выбрать, что оставить при удалении Orbitals. По умолчанию исходный файл, сохранения и настройки защищены.");
        tips.SetToolTip(serviceSummary,"Текстовый файл со статусом компонентов и показателями FPS. Журналы и пути не включаются.");
        serviceNote=TextAt(service,"",0,385,AreaW,24,14,Muted);
        serviceNote.TextAlign=ContentAlignment.MiddleCenter;
        serviceNote.Click+=delegate {
            if(!working && !preview && HasSessionNote())Open(SessionNote);
        };
    }
    void ShowService(){
        if(working)return;
        home.Visible=options.Visible=busy.Visible=levels.Visible=hint.Visible=settingsButton.Visible=toolsBar.Visible=levelBack.Visible=false;
        title.Width=284; title.Text="Сервис"; serviceGame.Checked=true;
        Detect(); hardware.Text=hardwareText;
        bool available=preview?localPlay.Width<AreaW:HasLevelTests();
        serviceLevels.Visible=available;
        serviceSummary.Width=available?222:AreaW;
        hardware.AutoEllipsis=true;
        tips.SetToolTip(hardware,hardware.Text);
        bool note=!preview && HasSessionNote();
        serviceNote.Text=note?"Открыть отчёт о последней ошибке или паузе в записи →":
            "«Скопировать журнал» создаст файл для отправки в чат.";
        serviceNote.ForeColor=note?Lilac:Muted;
        service.Visible=serviceBack.Visible=footer.Visible=true;
        serviceBack.BringToFront(); AcceptButton=null;
    }

    // Export only fixed labels, flags and bounded counters from the local history.
    // Never concatenate UI text, filenames, hardware identifiers or raw log lines.
    string ServiceReport(){
        var text=new StringBuilder("WitchWare · Orbitals 1.0.5\r\nДиагностика\r\n\r\n");
        text.AppendLine(Installed()?"Основные файлы игры найдены":"Найдены не все основные файлы игры");
        text.AppendLine(File.Exists(Py)?"Среда Python найдена":"Среда Python не найдена");
        text.AppendLine(HasLevelTests()?"Тесты уровней доступны":"Тесты уровней недоступны");
        text.AppendLine(preset.SelectedIndex==1?"Выбран профиль «Слабый ПК»":"Выбран профиль «Мощный ПК»");
        ReadAdventures();
        var entry=adventures.FirstOrDefault(e=>e.Frames.Source==1 || e.Frames.Source==2);
        if(entry==null)return text.AppendLine("Нет завершённых замеров FPS.").ToString();
        var f=entry.Frames;
        var culture=System.Globalization.CultureInfo.InvariantCulture;
        text.AppendLine().AppendLine("Последний сеанс с измерениями");
        if(f.Profile!=0)text.AppendLine(f.Profile==2?"Профиль сеанса · Слабый ПК":"Профиль сеанса · Мощный ПК");
        text.AppendLine("Длительность замера · "+(f.Span/1000.0).ToString("0.0",culture)+" с");
        text.AppendLine((f.Source==1?"Средний FPS · ":"Оценка среднего FPS · ")+(f.Average/1000.0).ToString("0.0",culture));
        if(f.Source==1){
            text.AppendLine("1% low · "+(f.Low/1000.0).ToString("0.0",culture)+" FPS");
            text.AppendLine("Кадров от 50 мс · "+f.Stalls.ToString(culture));
        }
        if(f.Minimized)text.AppendLine("Во время сеанса окно игры сворачивалось.");
        return text.AppendLine("В замер могут входить меню, паузы и загрузки.").ToString();
    }

    static void WriteServiceReport(string destination,string report){
        string path=Path.GetFullPath(destination);
        if(path.Length<4 || path[1]!=':' || path.IndexOf(':',2)>=0 ||
           !String.Equals(Path.GetExtension(path),".txt",StringComparison.OrdinalIgnoreCase))
            throw new IOException();
        var drive=new DriveInfo(Path.GetPathRoot(path)).DriveType;
        if(drive!=DriveType.Fixed && drive!=DriveType.Removable && drive!=DriveType.Ram)throw new IOException();
        CheckRecoveryPath(path);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".part";
        try {
            using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var writer=new StreamWriter(file,new UTF8Encoding(true)))writer.Write(report);
            if(File.Exists(path))File.Replace(tmp,path,null);
            else File.Move(tmp,path);
        } finally {
            try {File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    void ExportServiceReport(){
        if(working || preview)return;
        using(var dialog=new SaveFileDialog {Title="Сохранить отчёт на этом ПК",FileName="Witchware-report.txt",
              Filter="Текстовый отчёт (*.txt)|*.txt",DefaultExt="txt",AddExtension=true,OverwritePrompt=true,
              RestoreDirectory=true,DereferenceLinks=false,CheckPathExists=true}){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            try {
                WriteServiceReport(dialog.FileName,ServiceReport());
                serviceNote.Text="Отчёт сохранён. Ничего не отправлено.";
            } catch(Exception e) {
                if(!(e is IOException || e is UnauthorizedAccessException || e is ArgumentException ||
                     e is NotSupportedException || e is System.Security.SecurityException))throw;
                serviceNote.Text="Не удалось записать файл. Выберите локальную папку и имя .txt.";
            }
        }
    }
    void StartSeries(){
        if(!HasLevelTests()||working||preview)return;
        if(AtelierPrompt.Ask(this,"Шесть участков, два виртуальных геймпада, около 15 минут. Не сворачивайте окна игры. Ваше сохранение останется на месте.\n\n"+ProfileNames[preset.SelectedIndex]+"\n\nНачать замеры?","Автотест FPS",MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes)Run("series");
    }
    static bool usingPreviousKit;
    static string SessionNote {
        get { return Path.Combine(Root,@"Orbitals_components\Diagnostics\last-session.txt"); }
    }
    static bool HasSessionNote() {
        try {
            string file=SessionNote;
            CheckRecoveryPath(file);
            if(!File.Exists(file) || new FileInfo(file).Length>4096)return false;
            using(var sr=File.OpenText(file))return sr.ReadLine()=="WitchWare · Orbitals · Диагностика";
        } catch(Exception){return false;}
    }
    static bool BlockedUpdate(string installed,string candidate) {
        try {
            string marker=Path.Combine(Root,@"Orbitals_components\.witchware-update.json");
            if(!File.Exists(marker))return false;
            CheckRecoveryPath(marker);
            if(new FileInfo(marker).Length>1024)return false;
            var parser=new System.Web.Script.Serialization.JavaScriptSerializer{MaxJsonLength=1024,RecursionLimit=4};
            var m=parser.Deserialize<System.Collections.Generic.Dictionary<string,object>>(File.ReadAllText(marker));
            return m!=null && m.Count==6 && Object.Equals(m["schema"],1) &&
                Object.Equals(m["state"],"blocked") && Object.Equals(m["previous"],installed) &&
                Object.Equals(m["candidate"],candidate);
        } catch(Exception){return false;}
    }
    static string ManifestDigest(Stream s) {
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(s)).Replace("-","").ToLowerInvariant();
    }
    static bool KitChanged(){
        usingPreviousKit=false;
        string file=Path.Combine(Tools,"kit.manifest.json");
        if(!File.Exists(file))return true;
        using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("Kit.zip"))
        using(var zip=new ZipArchive(resource,ZipArchiveMode.Read))
        using(var inside=zip.GetEntry("OrbTools/kit.manifest.json").Open())
        using(var local=File.OpenRead(file))
        {
            string installed=ManifestDigest(local),candidate=ManifestDigest(inside);
            if(installed==candidate)return false;
            usingPreviousKit=BlockedUpdate(installed,candidate);
            return !usingPreviousKit;
        }
    }
    static bool NeedsKit(){
        return !Installed() || !File.Exists(Path.Combine(Tools,"maintenance.py")) ||
               !File.Exists(Path.Combine(Tools,"bridge.py")) || KitChanged();
    }
    async Task<int> Repair(string action) {
        string work=Path.Combine(Path.GetTempPath(),"Orbitals-"+Guid.NewGuid().ToString("N"));
        string kit=Path.Combine(work,"Kit.zip"),script=Path.Combine(work,"maintenance.py");
        Directory.CreateDirectory(work);
        try {
            string sha=await Task.Run(delegate{
                using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("Kit.zip")){
                    string checksum;
                    using(var digest=SHA256.Create())checksum=BitConverter.ToString(digest.ComputeHash(resource)).Replace("-","").ToLowerInvariant();
                    resource.Position=0;
                    using(var f=new FileStream(kit,FileMode.CreateNew,FileAccess.Write,FileShare.None))resource.CopyTo(f);
                    resource.Position=0;
                    using(var zip=new ZipArchive(resource,ZipArchiveMode.Read))
                    using(var ins=zip.GetEntry("OrbTools/maintenance.py").Open())
                    using(var dst=new FileStream(script,FileMode.CreateNew,FileAccess.Write,FileShare.None))ins.CopyTo(dst);
                    return checksum;
                }
            });
            return await Child(Py,"-I -B -X utf8 -u "+Q(script)+" "+action+" --root "+Q(Path.Combine(Root,"."))+" --kit "+Q(kit)+" --sha256 "+sha);
        } finally {
            try {File.Delete(script);File.Delete(kit);Directory.Delete(work,false);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
    void NetworkLine(string line){
        string[] v=line.Split(' ');
        int ping,jitter,loss;
        if(v.Length!=6||!Int32.TryParse(v[2],out ping)||!Int32.TryParse(v[3],out jitter)||!Int32.TryParse(v[4],out loss)
           ||ping< -1||ping>2000||jitter< -1||jitter>2000||loss< -1||loss>100)return;
        string route=v[1]=="direct"?"Напрямую":v[1]=="relay"?"Через ретранслятор":v[1]=="lan"?"Локальная сеть":"Интернет";
        string state,advice;
        switch(v[5]){
            case "lost":
                state="Связь прервалась";advice="Проверьте сеть и создайте комнату заново.";break;
            case "legacy":
                state="Замер недоступен";advice="Проверьте версии лаунчера на обоих ПК.";break;
            case "waiting":
                state="Нет ответа на пробы";advice="Проверьте, на связи ли напарник.";break;
            case "checking":
                state="Проверяем связь";advice="Ждём первые ответы от напарника.";break;
            case "unstable":
                state=loss>=10?"Теряются пробы":jitter>=40?"Пинг скачет":"Высокий пинг";
                advice=v[1]=="relay"&&ping>=150?"Если доступно, попробуйте прямое соединение.":"Приостановите загрузки или подключите кабель.";
                break;
            case "ok":
                state=loss<0?"Первые ответы":"Оценка связи";
                advice=loss<0?"Потери появятся после 5 замеров.":loss>0?"Если есть рывки, приостановите загрузки.":"Все измеренные пробы получили ответ.";
                break;
            default:return;
        }
        string detail="Пинг — медианное время до напарника и обратно.\nДжиттер — средняя разница соседних замеров.\n"+
            "Потери — доля проб без ответа за 2 с. Нужно хотя бы 5 таких замеров.\n"+
            "Окно до 24 проб. Прочерк означает, что данных пока нет.\n"+
            (v[1]=="lan"?"В LAN проверяется отдельный служебный порт UDP.":"В интернете пробы идут по каналу игры.")+
            "\nПо пробам нельзя точно определить потери игровых пакетов.";
        string metrics="Пинг "+(ping<0?"—":ping==0?"<1 мс":ping+" мс")+"   Джиттер "+(jitter<0?"—":jitter+" мс")+"   Потери "+(loss<0?"—":loss+"%");
        telemetry.SetBounds(0,177,AreaW,98);
        telemetry.Text=route+"  ·  "+state+"\n"+metrics+"\n"+advice+"\nПотери — доля проб без ответа за 2 с.";
        telemetry.AccessibleDescription=detail;
        if(tips.GetToolTip(telemetry)!=detail)tips.SetToolTip(telemetry,detail);
        telemetry.Visible=!answer.Visible&&!submit.Visible&&!copy.Visible;
        if(telemetry.Visible){pair.Visible=request.Visible=false;telemetry.BringToFront();}
    }
}
