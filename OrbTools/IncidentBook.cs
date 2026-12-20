// Hex3lune's WitchWare. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

internal sealed partial class OrbitalsPC {
    void ShowIncidents() {
        if(working)return;
        using(var book=new IncidentBook(this))book.ShowDialog(this);
    }

    internal sealed class IncidentBook : Form {
        const int Limit=256*1024;
        const string Off="WitchWare · Orbitals · Off";
        const string Header="\ufeffWitchWare · Orbitals · Журнал неполадок\r\n\r\n";
        const string FooterTag="\r\nWitchWare 1 · SHA-256  ";
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        static readonly Regex NamePattern=new Regex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}_[0-9]{2}-[0-9]{2}-[0-9]{2}-[0-9]{6}_[0-9a-f]{12}\.txt\z");
        readonly OrbitalsPC app;
        readonly string folder,offPath;
        readonly ThemeCheck automatic;
        readonly Label note,heading;
        readonly ListBox rows;
        readonly TextBox report;
        readonly Key copyIncident;
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
            if(keyData==(Keys.Control|Keys.Shift|Keys.C) && copyIncident!=null && copyIncident.Enabled) {
                if((msg.LParam.ToInt64() & (1L<<30))==0)copyIncident.PerformClick();
                return true;
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
        bool updating;

        sealed class Entry {
            internal string Date,Body;
            internal int Count;
            public override string ToString(){return Date;}
        }

        internal IncidentBook(OrbitalsPC owner) {
            app=owner;
            string directory=Path.Combine(Root,@"Orbitals_components\Diagnostics");
            folder=Path.Combine(directory,"Incidents");
            offPath=Path.Combine(directory,"Incidents.off");
            Text="Orbitals  ·  Журнал событий";
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            DoubleBuffered=true;
            ClientSize=new Size(810,574);
            BackColor=Ink;
            app.TextAt(this,"Журнал событий",27,15,470,42,26,Pale,true);
            var x=app.Btn(this,"",756,12,42,36,Ink,Close,"exit");
            x.Caption=true;x.TabStop=false;x.AccessibleName="Закрыть журнал";
            automatic=new ThemeCheck{Bounds=new Rectangle(535,16,204,36),Text="Автозапись",
                ForeColor=Pale,BackColor=Ink,Font=new Font("Segoe UI",16,FontStyle.Bold,GraphicsUnit.Pixel)};
            Controls.Add(automatic);
            var about=new Panel{Bounds=new Rectangle(28,66,754,68),BackColor=PanelColor};
            Controls.Add(about);
            app.TextAt(about,"Просадки FPS, долгие кадры, затемнения и перебои связи",15,9,724,25,17,Lilac,true);
            note=app.TextAt(about,"",15,36,723,24,14,Pale);
            LoadSetting();
            automatic.CheckedChanged+=delegate{ChangeSetting();};

            rows=new ListBox {Bounds=new Rectangle(28,150,210,342),BackColor=Footer,ForeColor=Pale,
                DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=57,BorderStyle=BorderStyle.None,
                IntegralHeight=false,AccessibleName="Журналы по дате",Font=new Font("Segoe UI",15,GraphicsUnit.Pixel)};
            rows.DrawItem+=DrawRow;
            Controls.Add(rows);
            bool available=false,skipped=false;
            try {
                CheckRecoveryPath(folder);
                available=Directory.Exists(folder);
                if(available) {
                    var names=Directory.EnumerateFiles(folder,"*.txt").Select(p=>Path.GetFileName(p))
                        .Where(n=>NamePattern.IsMatch(n)).OrderByDescending(n=>n,StringComparer.Ordinal).Take(10);
                    foreach(var name in names) {
                        try {rows.Items.Add(ReadEntry(Path.Combine(folder,name),name));}
                        catch(Exception ex){if(!FileError(ex))throw;skipped=true;}
                    }
                }
            } catch(Exception ex){if(!FileError(ex))throw;skipped=true;}
            var detail=new Panel{Bounds=new Rectangle(250,150,532,342),BackColor=Footer};
            Controls.Add(detail);
            heading=app.TextAt(detail,"",15,11,502,31,18,Gold,true);
            report=new TextBox{Bounds=new Rectangle(17,52,500,274),Multiline=true,ReadOnly=true,
                ScrollBars=ScrollBars.Vertical,WordWrap=true,BorderStyle=BorderStyle.None,MaxLength=Limit,
                BackColor=Footer,ForeColor=Pale,Font=new Font("Segoe UI",15,GraphicsUnit.Pixel),
                AccessibleName="События выбранного сеанса"};
            detail.Controls.Add(report);
            rows.SelectedIndexChanged+=delegate {
                var entry=rows.SelectedItem as Entry;
                if(entry==null)return;
                heading.Text="Orbitals   ·   "+entry.Date;
                report.Text=entry.Body;
                report.Select(0,0);
                if(report.IsHandleCreated)report.ScrollToCaret();
            };
            if(rows.Items.Count>0)rows.SelectedIndex=0;
            else {
                rows.Visible=detail.Visible=false;
                var empty=new Panel{Bounds=new Rectangle(28,150,754,342),BackColor=Footer};
                Controls.Add(empty);
                empty.Paint+=delegate(object sender,PaintEventArgs e){Mark(e.Graphics,"guide",377,99,Lilac);};
                var title=app.TextAt(empty,skipped?"Не удалось прочитать журналы":"Пока нет записей",20,126,714,39,22,Pale,true);
                title.TextAlign=ContentAlignment.MiddleCenter;
                var tip=app.TextAt(empty,skipped?"Проверьте доступ к папке и целостность файлов.":
                    "При включённой автозаписи здесь появится отчёт,\nесли во время игры возникнут неполадки.",22,169,710,64,16,Muted);
                tip.TextAlign=ContentAlignment.MiddleCenter;
            }
            var bar=new Panel{Bounds=new Rectangle(1,509,808,64),BackColor=Footer};
            Controls.Add(bar);
            app.tips.SetToolTip(about,"При смене сцен возможны ложные срабатывания.");
            copyIncident=app.ReportButton(bar,27,11,186,delegate{
                return report.TextLength==0?"":heading.Text+"\r\n"+CleanLog(report.Text);
            });
            copyIncident.Enabled=rows.Items.Count>0;
            rows.SelectedIndexChanged+=delegate{
                copyIncident.Enabled=rows.SelectedItem!=null;
                copyIncident.Text="Копировать текст";copyIncident.Glyph="copyreport";
            };
            var fileButton=app.FriendButton(bar,225,11,232);
            rows.SelectedIndexChanged+=delegate{
                fileButton.Text=fileButton.AccessibleName;fileButton.Glyph="file";fileButton.Invalidate();
            };
            var open=app.Btn(bar,"Открыть папку",469,11,172,42,PanelColor,OpenFolder,"folder");
            open.Enabled=available;
            CancelButton=app.Btn(bar,"Готово",653,11,128,42,PanelColor,Close);
            if(skipped && rows.Items.Count>0)note.Text="Часть журналов недоступна или не прошла проверку.";
        }

        void DrawRow(object sender,DrawItemEventArgs e) {
            if(e.Index<0 || e.Index>=rows.Items.Count)return;
            var entry=(Entry)rows.Items[e.Index];
            bool active=(e.State&DrawItemState.Selected)!=0;
            var b=e.Bounds;
            Fill(e.Graphics,active?PanelColor:Footer,b.X,b.Y,b.Width,b.Height);
            if(active)Fill(e.Graphics,Ice,b.X,b.Y+2,3,b.Height-4);
            TextRenderer.DrawText(e.Graphics,entry.Date,rows.Font,new Rectangle(13,b.Y+3,b.Width-18,24),active?Blush:Pale,Mid);
            TextRenderer.DrawText(e.Graphics,"Событий  ·  "+entry.Count,rows.Font,new Rectangle(13,b.Y+26,b.Width-18,24),Muted,Mid);
            Fill(e.Graphics,Edge,b.X+12,b.Bottom-1,b.Width-23,1);
        }

        void OpenFolder() {
            if(app.preview)return;
            try {
                CheckRecoveryPath(folder);
                if(!Directory.Exists(folder))throw new DirectoryNotFoundException();
                app.Open(folder+Path.DirectorySeparatorChar);
            } catch(Exception ex){if(!FileError(ex))throw;note.Text="Не удалось открыть папку журналов.";}
        }

        void LoadSetting() {
            updating=true;
            try {
                CheckRecoveryPath(offPath);
                automatic.Enabled=!app.preview;
                try {
                    File.GetAttributes(offPath);
                    automatic.Checked=false;
                    using(var file=OpenRegular(offPath,false))VerifyOff(file);
                    note.Text="Запись выключена. Прежние журналы остаются на этом ПК.";
                } catch(FileNotFoundException){DefaultSetting();}
                  catch(DirectoryNotFoundException){DefaultSetting();}
            } catch(Exception ex) {
                if(!FileError(ex))throw;
                automatic.Enabled=automatic.Checked=false;
                note.Text="Автозапись недоступна. Проверьте папку диагностики и файл Incidents.off.";
            } finally {updating=false;}
        }
        void DefaultSetting() {
            automatic.Checked=true;
            note.Text="Храним на этом ПК до 10 журналов. Запись начинается при первой неполадке.";
        }
        void ChangeSetting() {
            if(updating)return;
            if(app.preview || !automatic.Enabled){LoadSetting();return;}
            try {
                CheckRecoveryPath(offPath);
                if(automatic.Checked) {
                    // Verify and delete the very same file. Never unlink an arbitrary replacement by name.
                    using(var file=OpenRegular(offPath,true)) {
                        VerifyOff(file);
                        byte remove=1;
                        if(!SetFileInformationByHandle(file.SafeFileHandle,4,ref remove,1))throw new IOException();
                    }
                } else {
                    if(!Directory.Exists(Root))throw new DirectoryNotFoundException();
                    Directory.CreateDirectory(Path.GetDirectoryName(offPath));
                    CheckRecoveryPath(offPath);
                    using(var file=new FileStream(offPath,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                        byte[] bytes=Utf8.GetBytes(Off);
                        file.Write(bytes,0,bytes.Length);
                        file.Flush(true);
                    }
                }
                LoadSetting();
            } catch(Exception ex) {
                if(!FileError(ex))throw;
                LoadSetting();
                note.Text="Не удалось сохранить настройку. Проверьте доступ к папке диагностики.";
            }
        }

        // The on-disk checksum detects corruption, not user-supplied content. Accept
        // only the complete numeric event grammar written by incident_watch.py.
        static readonly Regex ShareEvent=new Regex(
            @"\A(?:Комната )?[0-9]{2,8}:[0-5][0-9],[0-9]{3}  ·  (?:"+
            @"Долгий кадр  ·  [0-9]{1,8} мс  ·  кадр [0-9]{1,12}|"+
            @"Просадка  ·  [0-9]{1,4},[0-9] FPS за [0-9]{1,5},[0-9] с  ·  макс\. [0-9]{1,8} мс  ·  кадр [0-9]{1,12}|"+
            @"(?:Затемнение половины экрана|Локальное затемнение) (?:слева|справа)  ·  кадров подряд [0-9]{1,4}(?:  ·  участков [0-9]{1,4})?  ·  кадр [0-9]{1,12}|"+
            @"На этом ПК отброшено пакетов  ·  к напарнику [0-9]{1,12}  ·  к игре [0-9]{1,12}  ·  в очереди WebRTC [0-9]{1,12}|"+
            @"(?:Связь нестабильна|Связь восстановилась|Связь завершена|Напарник перестал отвечать на пробы)"+
            @"(?:  ·  Пинг [0-9]{1,5} мс)?(?:  ·  Джиттер [0-9]{1,5} мс)?(?:  ·  Потери проб (?:[0-9]{1,2}|100)%)?"+
            @")(?:  ·  Глава (?:[1-9]|1[0-2]))?(?:  ·  (?:Локально|По сети)  ·  (?:Мощный|Слабый) ПК)?\z",
            RegexOptions.CultureInvariant);

        internal static void ShareIncidents(StringBuilder text,IncidentBook book) {
            var entry=book==null?null:book.rows.SelectedItem as Entry;
            text.AppendLine(entry==null?"Последний журнал неполадок":"Выбранный журнал неполадок");
            if(entry==null) {
                var directory=Path.Combine(Root,@"Orbitals_components\Diagnostics\Incidents");
                CheckRecoveryPath(directory);
                if(Directory.Exists(directory)) {
                    var names=Directory.EnumerateFiles(directory,"*.txt").Select(p=>Path.GetFileName(p))
                        .Where(n=>NamePattern.IsMatch(n)).OrderByDescending(n=>n,StringComparer.Ordinal).Take(10);
                    foreach(var name in names) {
                        try {entry=ReadEntry(Path.Combine(directory,name),name);break;}
                        catch(Exception ex){if(!FileError(ex))throw;}
                    }
                }
            }
            if(entry==null){text.AppendLine("Нет доступных записей.");return;}
            var events=entry.Body.Split(new[]{"\r\n"},StringSplitOptions.RemoveEmptyEntries)
                .Where(s=>s.Length<=300 && ShareEvent.IsMatch(s)).ToArray();
            text.AppendLine(entry.Date+"  ·  Распознано событий "+events.Length+" из "+entry.Count);
            foreach(string item in events)text.AppendLine(item);
            if(events.Any(s=>s.Contains("Затемнение") || s.Contains("затемнение")))
                text.AppendLine("Изменения яркости возможны и при движении камеры.");
        }

        internal static bool FileError(Exception ex) {
            return ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException;
        }

        // Match incident_store.py. Reject hard links as well as symlinks and directory junctions.
        [StructLayout(LayoutKind.Sequential)] struct FileInfoByHandle {
            public uint Attributes,CtimeLo,CtimeHi,AtimeLo,AtimeHi,MtimeLo,MtimeHi,Volume,SizeHi,SizeLo,Links,IndexHi,IndexLo;
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
        static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,
                                                 uint disposition,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileInfoByHandle info);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle file,int kind,ref byte value,uint size);
        internal static FileStream OpenRegular(string path,bool remove) {
            CheckRecoveryPath(path);
            const uint read=0x80000000,delete=0x10000,openReparse=0x00200000;
            var handle=CreateFileW(path,remove?read|delete:read,(uint)FileShare.Read,IntPtr.Zero,3,openReparse,IntPtr.Zero);
            try {
                FileInfoByHandle info;
                if(handle.IsInvalid || !GetFileInformationByHandle(handle,out info) || info.Links!=1 ||
                    ((FileAttributes)info.Attributes&(FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Device))!=0)
                    throw new IOException();
                CheckRecoveryPath(path);
                return new FileStream(handle,FileAccess.Read);
            } catch {handle.Dispose();throw;}
        }
        static byte[] ReadBytes(FileStream file,int max) {
            if(file.Length>max)throw new InvalidDataException();
            byte[] data=new byte[(int)file.Length];
            for(int i=0,n;i<data.Length;i+=n) {
                n=file.Read(data,i,data.Length-i);
                if(n<=0)throw new InvalidDataException();
            }
            return data;
        }
        static void VerifyOff(FileStream file) {
            var bytes=Utf8.GetBytes(Off);
            if(!ReadBytes(file,bytes.Length).SequenceEqual(bytes))throw new InvalidDataException();
        }
        static Entry ReadEntry(string path,string name) {
            DateTime date;
            if(!DateTime.TryParseExact(name.Substring(0,26),"yyyy-MM-dd_HH-mm-ss-ffffff",CultureInfo.InvariantCulture,
                DateTimeStyles.None,out date))throw new InvalidDataException();
            byte[] raw;
            using(var file=OpenRegular(path,false))raw=ReadBytes(file,Limit);
            string text=Utf8.GetString(raw);
            int marker=text.Length-FooterTag.Length-66;
            if(!text.StartsWith(Header,StringComparison.Ordinal) || marker<=Header.Length+2 ||
               !text.EndsWith("\r\n",StringComparison.Ordinal) || text.LastIndexOf(FooterTag,StringComparison.Ordinal)!=marker ||
               text.Substring(marker-2,2)!="\r\n")throw new InvalidDataException();
            int size=raw.Length-Utf8.GetByteCount(FooterTag)-66;
            byte[] prefix=Encoding.ASCII.GetBytes(name+"\0"),signed=new byte[prefix.Length+size];
            Buffer.BlockCopy(prefix,0,signed,0,prefix.Length);
            Buffer.BlockCopy(raw,0,signed,prefix.Length,size);
            using(var hash=SHA256.Create()) {
                string expected=BitConverter.ToString(hash.ComputeHash(signed)).Replace("-","").ToLowerInvariant();
                if(text.Substring(marker+FooterTag.Length,64)!=expected)throw new InvalidDataException();
            }
            string body=text.Substring(Header.Length,marker-Header.Length-2);
            string[] lines=body.Split(new[]{"\r\n"},StringSplitOptions.None);
            if(lines.Any(s=>String.IsNullOrWhiteSpace(s)||Regex.IsMatch(s,@"[\x00-\x08\x0a-\x1f\x7f-\x9f\u2028\u2029\ufeff]")))
                throw new InvalidDataException();
            return new Entry{Date=date.ToString("dd.MM.yyyy   HH:mm:ss",CultureInfo.InvariantCulture),Body=String.Join("\r\n\r\n",lines),Count=lines.Length};
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            using(var p=new Pen(Edge))e.Graphics.DrawRectangle(p,0,0,Width-1,Height-1);
        }
    }

    internal string FriendReportPath {get; private set;}
    internal string FriendReportStatus {get; private set;}

    internal bool CopyFriendReport(IWin32Window owner) {
        return AttachFriendReport(owner,Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    }

    bool AttachFriendReport(IWin32Window owner,string local) {
        FriendReportPath=null;
        if(preview){FriendReportStatus="Режим просмотра";return false;}
        try {
            if(String.IsNullOrEmpty(local))throw new DirectoryNotFoundException();
            var folder=Path.Combine(local,@"Hex3lune\WitchWare\Reports");
            FriendReportPath=SaveFriendReport(folder,MakeFriendReport(owner as IncidentBook));
            Clipboard.SetDataObject(FriendAttachment(FriendReportPath),true,4,50);
            FriendReportStatus="Файл скопирован";
            return true;
        } catch(Exception ex) {
            if(!IncidentBook.FileError(ex) && !(ex is ExternalException) &&
               !(ex is System.Threading.ThreadStateException) && !(ex is InvalidOperationException))throw;
            FriendReportStatus=FriendReportPath==null?"Проверьте свободное место и доступ к локальной папке отчётов WitchWare.":"Буфер занят";
            return false;
        }
    }

    static string SaveFriendReport(string folder,string text) {
        if(!Regex.IsMatch(folder,@"\A[A-Za-z]:\\"))throw new IOException();
        CheckRecoveryPath(folder);
        Directory.CreateDirectory(folder);
        CheckRecoveryPath(folder);
        string name="WitchWare-Orbitals-"+DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+
            "-"+Guid.NewGuid().ToString("N").Substring(0,8)+".txt";
        string path=Path.Combine(folder,name);
        using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        using(var writer=new StreamWriter(file,new UTF8Encoding(true,true)))writer.Write(text);
        return path;
    }

    static DataObject FriendAttachment(string path) {
        // CF_HDROP only. A paste in a messenger attaches one document.
        using(IncidentBook.OpenRegular(path,false)) {
            var data=new DataObject();
            data.SetFileDropList(new System.Collections.Specialized.StringCollection {path});
            return data;
        }
    }

    string MakeFriendReport(IncidentBook book) {
        var text=new StringBuilder("WitchWare  ·  "+LocalReleaseTag+"  ·  Orbitals\r\n");
        text.AppendLine(DateTime.Now.ToString("dd.MM.yyyy   HH:mm",CultureInfo.InvariantCulture)+
            "  ·  Логических процессоров "+Environment.ProcessorCount);
        var memory=new Ram{Length=(uint)Marshal.SizeOf(typeof(Ram))};
        if(GlobalMemoryStatusEx(ref memory))text.AppendLine("Оперативная память  ·  ≈ "+Math.Round(memory.Total/1073741824.0)+" ГБ");
        text.AppendLine("Операция, список сеансов и журнал неполадок могут относиться к разным запускам.");
        text.AppendLine();
        ReportOperation(text);
        // Keep a useful report even when installation failed or a diagnostic
        // source is corrupt, locked, too large or redirected by a link.
        foreach(Action section in new Action[]{
            delegate{ReportOptions(text);},delegate{ReportHistory(text);},
            delegate{IncidentBook.ShareIncidents(text,book);},delegate{ReportGameLog(text);},delegate{ReportHealth(text);}
        }) {
            text.AppendLine();
            try {section();}
            catch(Exception ex){
                if(!IncidentBook.FileError(ex))throw;
                text.AppendLine("Данные недоступны.");
            }
        }
        return text.ToString().TrimEnd()+"\r\n";
    }

    static string ReportAction(string kind) {
        switch(kind) {
            case "install": return "Установка";
            case "prepare": return "Подготовка шейдеров";
            case "update": return "Обновление";
            case "offline": return "Локальная игра";
            case "host": return "LAN  ·  Ведущий";
            case "join": return "LAN  ·  Напарник";
            case "web-host": return "Интернет  ·  Ведущий";
            case "web-join": return "Интернет  ·  Напарник";
            case "fps": return "Отчёт FPS";
            case "check": return "Проверка файлов";
            case "repair": return "Восстановление файлов";
            case "backup": return "Копирование сохранений";
            case "restore": return "Восстановление сохранений";
            default: return "Лаунчер";
        }
    }

    // Only fixed descriptions may be derived from arbitrary launcher output.
    static readonly string[,] ReportMarkers={
        {"Компоненты для сборки","Подготовка компонентов"},
        {"Проверяю и распаковываю игру","Распаковка игры"},
        {"Запускаю сборку","Подготовка сборки"},{"Устанавливаю GCC","Установка GCC"},
        {"Готовлю инструменты для Vulkan","Подготовка Vulkan"},
        {"Подготовка исходного кода","Генерация кода"},{"Компиляция ","Компиляция"},
        {"Проверяю готовые файлы","Проверка сборки"},{"Обрабатываю шейдеры","Обработка шейдеров"},
        {"Подготовленные шейдеры загружены","Загружен кэш шейдеров"},
        {"Сверяю версии игры и сетевого","Подготовка сетевой игры"},
        {"Открываю комнату","Открытие комнаты"},{"Подготовка прямого соединения","Прямое соединение"},
        {"Напарник подключён через ретранслятор","Вход через ретранслятор"},
        {"Напарник подключён напрямую","Прямое подключение"},
        {"Версии совпадают. Orbitals 1.0.5","Версии совпали  ·  Orbitals 1.0.5"},
        {"готовность напарника к сверке","Ожидание готовности к сверке"},
        {"Включаю виртуальную LAN","Подготовка виртуальной LAN"},
        {"Включена синхронизация загрузок","Включена синхронизация загрузок"},
        {"Проверка UDP пройдена","UDP работает"},
        {"Соединение после проверки UDP — напрямую","После проверки UDP установлен прямой канал"},
        {"Получены игровые пакеты в обе стороны","Подтверждён обмен игровыми пакетами"},
        {"visible present submitted","Показан первый кадр сцены"},
        {"Нет ответа за","Истёк срок ожидания ответа"},
        {"Не удалось войти в комнату","Ошибка входа в комнату"},
        {"Не удалось назначить адрес виртуальной LAN","Ошибка адреса виртуальной LAN"},
        {"канал не открылся","Канал не открылся"},
        {"Не удалось восстановить связь","Восстановление связи не удалось"},
        {"session ended by host exit","Ведущий вышел"},
        {"Не удалось подготовить Zig","Ошибка подготовки Zig"},
        {"IncompleteRead","Загрузка оборвалась"},{"Не удалось загрузить компонент","Ошибка загрузки компонента"},
        {"недостаточно места","Нехватка места на диске"},{"отказано в доступе","Отказано в доступе"},
        {"Ошибка запуска или установки","Ошибка запуска или установки"},
        {"Операция остановлена","Операция остановлена"}
    };

    void ReportOperation(StringBuilder text) {
        text.AppendLine("Последняя операция в окне  ·  "+ReportAction(action));
        if((action=="install" || action=="prepare") && setupProgress!=null) {
            text.AppendLine("Этап  ·  "+setupProgress.StageRatio+"  ·  Всего  "+setupProgress.OverallLabel);
            if(setupProgress.Total>0 && setupProgress.Total<=10000000 && setupProgress.Done>=0 &&
               setupProgress.Done<=setupProgress.Total)
                text.AppendLine("На этапе выполнено "+setupProgress.Done+" из "+setupProgress.Total);
        }
        if(action=="fps" && fpsData!=null && fpsData.Valid()) {
            var ru=CultureInfo.GetCultureInfo("ru-RU");
            text.AppendLine("Замер "+(fpsData.end_s-fpsData.start_s).ToString("0.#",ru)+" с  ·  "+
                (fpsData.source=="frames.csv"?"":"Оценка ")+fpsData.average_fps.ToString("0.00",ru)+" FPS  ·  "+
                "Макс. интервал "+fpsData.max_ms.ToString("0.00",ru)+" мс");
            if(fpsData.source=="frames.csv")text.AppendLine("1% low "+fpsData.low_1pct_fps.Value.ToString("0.00",ru)+
                " FPS  ·  Кадров от 50 мс "+fpsData.at_least_50ms.Value);
            if(fpsData.fps_series.Length>0)text.AppendLine("FPS по секундам  ·  "+String.Join(" ",fpsData.fps_series));
        }
        var log=output==null?"":output.Text;
        if(log.Length>262144)log=log.Substring(log.Length-262144);
        var steps=Enumerable.Range(0,ReportMarkers.GetLength(0))
            .Select(i=>new {Position=log.LastIndexOf(ReportMarkers[i,0],StringComparison.OrdinalIgnoreCase),
                            Label=ReportMarkers[i,1]}).Where(item=>item.Position>=0).OrderBy(item=>item.Position);
        foreach(var step in steps)text.AppendLine("  ·  "+step.Label);
        Match status=Regex.Match(log,@"(?:\A|\n)Код завершения +(-?[0-9]{1,3})\r?(?=\n|\z)",RegexOptions.RightToLeft);
        if(status.Success)text.AppendLine("Результат процесса  ·  "+status.Groups[1].Value);
        Match packets=Regex.Match(log,@"(?:\A|\n)Пакеты игры +отправлено +([0-9]{1,12}) +принято +([0-9]{1,12}) +"+
            @"локально отброшено +([0-9]{1,12}) \(к напарнику [0-9]{1,12}, к игре [0-9]{1,12}\)\. "+
            @"Переполнения входной очереди (iroh|WebRTC) +([0-9]{1,12})\r?(?=\n|\z)");
        if(packets.Success)text.AppendLine("Пакеты "+packets.Groups[4].Value+"  ·  отправлено "+packets.Groups[1].Value+
            "  ·  принято "+packets.Groups[2].Value+"  ·  отброшено локально "+packets.Groups[3].Value+
            "  ·  переполнений "+packets.Groups[5].Value);
    }

    static FileStream OpenReportIni(string name) {
        string path=Path.Combine(Game,name);
        CheckRecoveryPath(path);
        if(!File.Exists(path))return null;
        var stream=IncidentBook.OpenRegular(path,false);
        if(stream.Length<=256*1024)return stream;
        stream.Dispose();
        throw new InvalidDataException();
    }

    void ReportOptions(StringBuilder text) {
        text.AppendLine("Текущая установка");
        CheckRecoveryPath(Game);
        text.AppendLine(Installed()?"Основные файлы игры найдены.":"Найдены не все основные файлы игры.");
        text.AppendLine(File.Exists(Py)?"Среда Python найдена.":"Среда Python не найдена.");
        if(preset!=null)text.AppendLine(preset.SelectedIndex==1?"Выбран профиль «Слабый ПК»":"Выбран профиль «Мощный ПК»");
        using(var main=OpenReportIni("Orbitals.ini"))
        using(var pc=OpenReportIni("orbitals-pc-settings.ini")) {
            if(main==null && pc==null){text.AppendLine("Нет сохранённых настроек.");return;}
            var settings=GameOptions.Load(Game);
            text.AppendLine((settings.Fullscreen?"Полный экран":"Окно")+"  ·  "+
                (settings.Resolution==0?"Разрешение по умолчанию":settings.Resolution+"p")+
                "  ·  Тени "+(settings.Shadows?"вкл.":"выкл.")+
                "  ·  VSync "+(settings.VSyncMode<0?"по профилю":settings.VSync?"вкл.":"выкл.")+
                "  ·  FPS "+(settings.FpsOverride<0?"по профилю":settings.FpsOverride.ToString(CultureInfo.InvariantCulture)));
            text.AppendLine("Громкость "+settings.Volume+"%  ·  Подсказки "+
                (Layouts.Contains(settings.ButtonLayout)?settings.ButtonLayout:"auto")+
                "  ·  Мёртвые зоны "+settings.LeftZone+"% / "+settings.RightZone+"%"+
                "  ·  Вибрация "+(settings.Vibration?settings.RumblePercent+"%":"выкл.")+
                (settings.XboxOnly?"  ·  Только XInput":""));
        }
    }

    void ReportHistory(StringBuilder text) {
        text.AppendLine("Последние сеансы  ·  До трёх записей");
        ReadAdventures();
        if(adventures.Count==0){text.AppendLine("История недоступна или пока пуста.");return;}
        var ru=CultureInfo.GetCultureInfo("ru-RU");
        foreach(var entry in adventures.Take(3)) {
            var f=entry.Frames;
            text.AppendLine(entry.DateText+"  ·  "+entry.ModeText+"  ·  "+entry.Seconds+" с  ·  "+
                (entry.Chapter==0?"Глава не определена":"Глава "+entry.Chapter));
            if((entry.Tag==null || Regex.IsMatch(entry.Tag,@"\Av[0-9]{1,3}\.[0-9]{1,3}\.[0-9]{1,3}(?:-beta\.[0-9]{1,4})?\z")) &&
                (f.Geometry==null || FrameReport.ValidGeometry(f.Geometry)))text.AppendLine(entry.Setup());
            if(f.Source==0){text.AppendLine("Замеров FPS нет.");continue;}
            text.AppendLine("Последние "+(f.Span/1000.0).ToString("0.#",ru)+" с  ·  "+
                (f.Source==1?"":"Оценка ")+(f.Average/1000.0).ToString("0.00",ru)+" FPS"+
                (f.Source==1?"  ·  1% low "+(f.Low/1000.0).ToString("0.00",ru)+" FPS  ·  Кадров от 50 мс "+f.Stalls:"")+
                (f.Minimized?"  ·  Окно сворачивали":""));
        }
        text.AppendLine("В замер могут входить меню, паузы и загрузки.");
    }

    static void ReportHealth(StringBuilder text) {
        string path=SessionNote;
        CheckRecoveryPath(path);
        if(!File.Exists(path))return;
        using(var file=IncidentBook.OpenRegular(path,false))
        using(var input=new StreamReader(file,new UTF8Encoding(false,true))) {
            if(file.Length>4096 || input.ReadLine()!="WitchWare · Orbitals · Диагностика")return;
            string label=input.ReadLine();
            switch(label) {
                case "Аварийный выход до первых кадров.":
                case "Игра завершилась с ошибкой.":
                case "Сеанс завершён. Была пауза в записи кадров.":
                case "Данные о кадрах не обновлялись. Возможна долгая загрузка или пауза.": break;
                default: return;
            }
            text.AppendLine("Последняя ошибка или пауза  ·  "+
                File.GetLastWriteTime(path).ToString("dd.MM.yyyy   HH:mm",CultureInfo.InvariantCulture));
            text.AppendLine(label);
            string line;
            while((line=input.ReadLine())!=null) {
                if(Regex.IsMatch(line,@"\A(?:Самая долгая пауза в записи кадров|С начала запуска) · [0-9]{1,6} с\z"))
                    text.AppendLine(line);
            }
        }
    }

    static void ReportGameLog(StringBuilder text) {
        text.AppendLine("Последний доступный журнал игры");
        var path=Path.Combine(Game,"Orbitals.log");
        CheckRecoveryPath(path);
        if(!File.Exists(path)){text.AppendLine("Журнал ещё не создан.");return;}
        string log;
        using(var file=IncidentBook.OpenRegular(path,false))
        using(var reader=new BinaryReader(file)) {
            const int limit=1024*1024,head=128*1024;
            if(file.Length<=limit)log=Encoding.UTF8.GetString(reader.ReadBytes((int)file.Length));
            else {
                string start=Encoding.UTF8.GetString(reader.ReadBytes(head));
                file.Seek(head-limit,SeekOrigin.End);
                string end=Encoding.UTF8.GetString(reader.ReadBytes(limit-head));
                log=start.Substring(0,start.LastIndexOf('\n')+1)+end.Substring(end.IndexOf('\n')+1);
                text.AppendLine("Учтены только начало и конец журнала. Счётчики могут быть неполными.");
            }
        }
        int before=text.Length;
        var warm=Regex.Match(log,@"pipeline prewarm done: ([0-9]{1,7}) of ([0-9]{1,7}) listed made ahead");
        if(warm.Success)text.AppendLine("Прогрев Vulkan  ·  "+warm.Groups[1].Value+" из "+warm.Groups[2].Value);
        var skips=Regex.Matches(log,@"replay up to frame [0-9]{1,12}, per frame: [0-9.]{1,10} draws \(([0-9]{1,7}(?:\.[0-9]{1,4})?) skipped: ");
        if(skips.Count>0) {
            var peak=skips.Cast<Match>().Max(m=>Double.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture));
            text.AppendLine("Пропусков отрисовки на кадр  ·  максимум "+peak.ToString("0.0###",CultureInfo.GetCultureInfo("ru-RU"))+" в среднем по блоку");
        }
        var shaders=Regex.Match(log,@"shaders \(([0-9]{1,7}) unusable\)",RegexOptions.RightToLeft);
        if(shaders.Success)text.AppendLine("Непригодных шейдеров  ·  "+shaders.Groups[1].Value);
        var dips=Regex.Match(log,@"short dips L=([0-9]{1,9}) R=([0-9]{1,9}); local dips L=([0-9]{1,9}) R=([0-9]{1,9})",RegexOptions.RightToLeft);
        if(dips.Success) {
            text.AppendLine("Краткие затемнения  ·  слева "+dips.Groups[1].Value+"  ·  справа "+dips.Groups[2].Value);
            text.AppendLine("Локальные затемнения  ·  слева "+dips.Groups[3].Value+"  ·  справа "+dips.Groups[4].Value);
            text.AppendLine("Переходы между сценами тоже могут вызвать затемнения.");
        }
        if(log.Contains("] audio: ")) {
            int lost=Regex.Matches(log,@"\] audio: waveOut(?: stopped consuming output|Write failed)").Count;
            int failed=Regex.Matches(log,@"\] audio: waveOutOpen failed").Count;
            int reopened=Regex.Matches(log,@"\] audio: default output reopened").Count;
            text.AppendLine("Аудиовыход  ·  ошибок открытия "+failed+"  ·  сбоев вывода "+lost+"  ·  восстановлений "+reopened);
            var buffer=Regex.Match(log,@"silence skipped, ([0-9]{1,15}) underrun frames,",RegexOptions.RightToLeft);
            if(buffer.Success)text.AppendLine("Нехватка данных в буфере  ·  последний счётчик аудиокадров "+buffer.Groups[1].Value);
        }
        var queue=Regex.Match(log,@"LAN: queue peak ([0-9]{1,5})/([0-9]{1,5}), full ([0-9]{1,12}),",RegexOptions.RightToLeft);
        if(queue.Success)text.AppendLine("Очередь LAN  ·  пик "+queue.Groups[1].Value+" из "+queue.Groups[2].Value+
            "  ·  переполнений "+queue.Groups[3].Value);
        if(text.Length==before)text.AppendLine("Нет доступных показателей.");
    }
}
