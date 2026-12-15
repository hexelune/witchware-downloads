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
            var warn=app.TextAt(bar,"При смене сцен возможны\nложные срабатывания.",27,8,208,48,14,Muted);
            warn.TextAlign=ContentAlignment.MiddleLeft;
            copyIncident=app.ReportButton(bar,242,11,208,delegate{
                return report.TextLength==0?"":heading.Text+"\r\n"+CleanLog(report.Text);
            });
            copyIncident.Enabled=rows.Items.Count>0;
            rows.SelectedIndexChanged+=delegate{
                copyIncident.Enabled=rows.SelectedItem!=null;
                copyIncident.Text="Копировать отчёт";copyIncident.Glyph="copyreport";
            };
            var open=app.Btn(bar,"Открыть папку",462,11,174,42,PanelColor,OpenFolder,"folder");
            open.Enabled=available;
            CancelButton=app.Btn(bar,"Готово",648,11,132,42,Ice,Close);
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

        static bool FileError(Exception ex) {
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
        static FileStream OpenRegular(string path,bool remove) {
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
}
