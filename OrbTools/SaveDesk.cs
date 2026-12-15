// Hex3lune's WitchWare. AGPL-3.0 with the terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    void ShowSaves() {
        if(working || preview || trackedGame!=null)return;
        string source;
        using(var pane=new SaveDesk(this)) {
            if(pane.ShowDialog(this)!=DialogResult.OK)return;
            source=pane.Source;
        }
        if(source==null)Run("backup");
        else Run("restore",source);
    }

    internal sealed class SaveDesk : Form {
        static string Saves {get{return Path.Combine(Game,@"Orbitals_data\save");}}
        static string UserSaves {get{return Path.Combine(Saves,"user");}}
        static string Copies {get{return Path.Combine(Game,"Orbitals_backups");}}
        static readonly Regex Snapshot=new Regex(@"\A([0-9]{4}-[0-9]{2}-[0-9]{2}_[0-9]{2}-[0-9]{2}-[0-9]{2}-[0-9]{6})_(auto|manual|before-restore)\.zip\z");
        static readonly Regex Digest=new Regex(@"\A[0-9a-f]{64}\z");
        readonly OrbitalsPC app;
        readonly Key restore,folder;
        readonly ListBox rows;
        readonly Label count,empty,help;
        internal string Source;

        sealed class SnapshotItem {
            internal string FileName,Stamp,Kind,Size;
            internal Color Tone;
            public override string ToString(){return Stamp+"  ·  "+Kind+"  ·  "+Size;}
        }

        internal SaveDesk(OrbitalsPC app) {
            this.app=app;
            Text="Orbitals  ·  Сохранения";
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            ClientSize=new Size(744,518);
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            DoubleBuffered=true;
            BackColor=Ink;
            app.TextAt(this,"Сохранения",25,15,470,39,26,Pale,true);
            var back=app.Btn(this,"Назад",580,17,138,39,PanelColor,Close,"back");
            CancelButton=back;
            app.TextAt(this,CurrentStatus(),27,57,689,26,15,Muted);
            app.Btn(this,"Папка сохранений",26,91,340,44,PanelColor,OpenSaves,"folder");
            var make=app.Btn(this,"Создать копию",378,91,340,44,Ice,
                delegate{DialogResult=DialogResult.OK;},"host");
            make.Enabled=FolderExists(Saves);
            app.TextAt(this,"Резервные копии",26,154,319,32,19,Pale,true);
            count=app.TextAt(this,"",344,154,372,31,14,Muted);
            count.TextAlign=ContentAlignment.MiddleRight;
            var shelf=new Panel {Bounds=new Rectangle(26,193,692,190),BackColor=Footer};
            Controls.Add(shelf);
            empty=app.TextAt(shelf,"Ищу копии на этом ПК…",20,46,652,42,18,Lilac,true);
            help=app.TextAt(shelf,"",16,90,660,61,15,Muted);
            empty.TextAlign=ContentAlignment.MiddleCenter;
            help.TextAlign=ContentAlignment.TopCenter;
            rows=new ListBox {Dock=DockStyle.Fill,BackColor=Footer,ForeColor=Pale,Visible=false,
                IntegralHeight=false,BorderStyle=BorderStyle.None,ItemHeight=38,DrawMode=DrawMode.OwnerDrawFixed,
                Font=new Font("Segoe UI",15,GraphicsUnit.Pixel),AccessibleName="Копии по дате, типу и размеру"};
            rows.DrawItem+=DrawRow;
            shelf.Controls.Add(rows);
            app.TextAt(this,"WitchWare копирует сохранения перед запуском игры и обновлением компонентов.\nХранятся 20 последних автокопий и все ручные копии.",27,393,690,49,15,Muted);
            folder=app.Btn(this,"Папка копий",26,452,204,44,PanelColor,OpenCopies,"folder");
            folder.Enabled=FolderExists(Copies);
            app.Btn(this,"Выбрать ZIP…",242,452,201,44,PanelColor,ChooseFile);
            restore=app.Btn(this,"Восстановить",455,452,263,44,PanelColor,RestoreSelected);
            restore.Enabled=false;
            rows.SelectedIndexChanged+=delegate{restore.Enabled=rows.SelectedIndex>=0;};
            Shown+=delegate{LoadCopies();};
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            using(var pen=new Pen(Edge))e.Graphics.DrawRectangle(pen,0,0,Width-1,Height-1);
        }

        static bool Local(string path) {
            try {
                if(path.Length<4 || path[1]!=':' || path[2]!='\\' || path.IndexOf(':',2)>=0)return false;
                var drive=new DriveInfo(Path.GetPathRoot(path)).DriveType;
                if(drive!=DriveType.Fixed && drive!=DriveType.Removable && drive!=DriveType.Ram)return false;
                CheckRecoveryPath(path);
                return true;
            } catch {return false;}
        }
        static bool FolderExists(string path) {return Local(path) && Directory.Exists(path);}
        static string CurrentStatus() {
            try {
                string path=Path.Combine(UserSaves,"AutoSave");
                if(Local(path) && File.Exists(path))
                    return "Последняя контрольная точка   ·   "+File.GetLastWriteTime(path).ToString("dd.MM.yyyy   HH:mm");
                if(FolderExists(UserSaves))
                    return "Контрольной точки пока нет. В копию войдут доступные файлы профиля и настроек.";
                if(FolderExists(Saves))return "Копия сохранит все доступные игровые профили и настройки.";
            } catch {return "Не удалось прочитать сведения о текущем сохранении.";}
            return "Папка сохранений появится после первого запуска игры.";
        }
        void OpenSaves() {
            string path=FolderExists(UserSaves)?UserSaves:Saves;
            if(FolderExists(path))app.Open(path+Path.DirectorySeparatorChar);
            else MessageBox.Show(this,"Папка сохранений недоступна. Если вы ещё не играли, сначала запустите Orbitals.",Text);
        }
        void OpenCopies() {
            if(FolderExists(Copies))app.Open(Copies+Path.DirectorySeparatorChar);
            else {folder.Enabled=false;LoadCopies();}
        }

        sealed class NoTypes : JavaScriptTypeResolver {
            public override Type ResolveType(string id){throw new InvalidDataException();}
            public override string ResolveTypeId(Type type){throw new NotSupportedException();}
        }

        // Inspect only the bounded inventory. maintenance.py verifies all contents again
        // under its lock, stages restoration and backs up the replaced progress.
        static string ReadKind(string path,out long size) {
            const int limit=4*1024*1024;
            size=0;
            if(!Local(path) || !String.Equals(Path.GetExtension(path),".zip",StringComparison.OrdinalIgnoreCase))return null;
            using(var file=File.OpenRead(path)) {
                size=file.Length;
                if(size<22 || size>544L*1024*1024)return null;
                using(var zip=new ZipArchive(file,ZipArchiveMode.Read)) {
                    var index=zip.GetEntry("orbitals-save.json");
                    if(index==null || index.Length<2 || index.Length>limit || zip.Entries.Count>4097)return null;
                    byte[] data=new byte[(int)index.Length];
                    using(var input=index.Open()) {
                        for(int offset=0;offset<data.Length;) {
                            int n=input.Read(data,offset,data.Length-offset);
                            if(n==0)return null;
                            offset+=n;
                        }
                        if(input.ReadByte()!=-1)return null;
                    }
                    var json=new JavaScriptSerializer(new NoTypes()){MaxJsonLength=limit,RecursionLimit=10};
                    var meta=json.DeserializeObject(new UTF8Encoding(false,true).GetString(data)) as Dictionary<string,object>;
                    if(meta==null || !Object.Equals(meta["schema"],1) || !Object.Equals(meta["game"],"Orbitals"))return null;
                    var kind=meta["kind"] as string;
                    if(kind!="manual" && kind!="auto" && kind!="before-restore")return null;
                    var files=meta["files"] as Dictionary<string,object>;
                    if(files==null || files.Count==0 || files.Count+1!=zip.Entries.Count)return null;
                    long total=0;
                    var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach(var item in files) {
                        var signature=item.Value as System.Collections.IList;
                        var entry=zip.GetEntry(item.Key);
                        if(entry==null || !names.Add(item.Key) || signature==null || signature.Count!=2 ||
                           !Regex.IsMatch(item.Key,@"\A(user|system|device|bcat|cache|temp)/[^\\:]+\z") ||
                           item.Key.Contains("/../") || !(signature[0] is int) || (int)signature[0]!=entry.Length ||
                           !Digest.IsMatch(signature[1] as string ?? "") || (total+=entry.Length)>512L*1024*1024)return null;
                    }
                    return kind;
                }
            }
        }
        static List<SnapshotItem> Collect() {
            var result=new List<SnapshotItem>();
            if(!Local(Copies))throw new IOException();
            if(!Directory.Exists(Copies))return result;
            var paths=Directory.GetFiles(Copies,"*.zip");
            Array.Sort(paths,StringComparer.Ordinal);
            for(int i=paths.Length-1;i>=0;i--) {
                string path=paths[i];
                var match=Snapshot.Match(Path.GetFileName(path));
                DateTime date;
                if(!match.Success || !DateTime.TryParseExact(match.Groups[1].Value,"yyyy-MM-dd_HH-mm-ss-ffffff",
                           CultureInfo.InvariantCulture,DateTimeStyles.None,out date))continue;
                try {
                    long bytes;
                    string kind=ReadKind(path,out bytes);
                    if(kind!=match.Groups[2].Value)continue;
                    result.Add(new SnapshotItem{FileName=path,Stamp=date.ToString("dd.MM.yyyy    HH:mm:ss"),
                        Kind=kind=="manual"?"Вручную":kind=="auto"?"Автокопия":"Перед восстановлением",
                        Tone=kind=="manual"?Gold:kind=="auto"?Lilac:Blush,
                        Size=bytes<1048576?Math.Ceiling(bytes/1024.0)+" КБ":(bytes/1048576.0).ToString("0.#")+" МБ"});
                } catch {continue;}
            }
            return result;
        }
        async void LoadCopies() {
            List<SnapshotItem> items;
            try {items=await Task.Run((Func<List<SnapshotItem>>)Collect);}
            catch {items=null;}
            if(IsDisposed || Disposing)return;
            rows.Items.Clear();
            folder.Enabled=FolderExists(Copies);
            bool any=items!=null && items.Count>0;
            count.Text=any?"Всего  "+items.Count+"    ·    Сначала новые":"";
            empty.Visible=help.Visible=!any;
            rows.Visible=any;
            if(any) {
                rows.Items.AddRange(items.ToArray());
                rows.SelectedIndex=0;
            } else {
                empty.Text=items==null?"Папка копий недоступна":"Копий Orbitals пока нет";
                help.Text=items==null?"Проверьте доступ к папке или выберите локальный архив.":
                    "Создайте первую копию или нажмите «Выбрать ZIP…»,\nесли сохранили архив WitchWare в другой папке.";
            }
        }
        void DrawRow(object sender,DrawItemEventArgs e) {
            if(e.Index<0 || e.Index>=rows.Items.Count)return;
            var item=(SnapshotItem)rows.Items[e.Index];
            var b=e.Bounds;
            bool active=(e.State&DrawItemState.Selected)!=0;
            Fill(e.Graphics,active?PanelColor:Footer,b.X,b.Y,b.Width,b.Height);
            if(active)Fill(e.Graphics,Ice,b.X,b.Y+2,3,b.Height-4);
            TextRenderer.DrawText(e.Graphics,item.Stamp,rows.Font,new Rectangle(17,b.Y,212,b.Height),Pale,Mid);
            Fill(e.Graphics,item.Tone,237,b.Y+16,6,6);
            TextRenderer.DrawText(e.Graphics,item.Kind,rows.Font,new Rectangle(255,b.Y,262,b.Height),item.Tone,Mid);
            TextRenderer.DrawText(e.Graphics,item.Size,rows.Font,new Rectangle(b.Width-139,b.Y,120,b.Height),Muted,Mid|TextFormatFlags.Right);
            Fill(e.Graphics,Edge,14,b.Bottom-1,b.Width-28,1);
        }
        void RestoreSelected() {
            var item=rows.SelectedItem as SnapshotItem;
            if(item!=null)Confirm(item.FileName,item.Stamp+"  ·  "+item.Kind);
        }
        void ChooseFile() {
            using(var d=new OpenFileDialog{Title="Выберите резервную копию Orbitals",
                    InitialDirectory=FolderExists(Copies)?Copies:Root,Filter="Копии WitchWare (*.zip)|*.zip",
                    CheckFileExists=true,Multiselect=false,RestoreDirectory=true,DereferenceLinks=false}) {
                if(d.ShowDialog(this)==DialogResult.OK)Confirm(Path.GetFullPath(d.FileName),Path.GetFileName(d.FileName));
            }
        }
        void Confirm(string path,string description) {
            try {
                long bytes;
                if(ReadKind(path,out bytes)==null)throw new InvalidDataException();
            } catch {
                MessageBox.Show(this,"Выберите локальный ZIP с резервной копией Orbitals, созданной в WitchWare. Проверьте доступ к файлу.",
                    "Не удалось открыть копию",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                LoadCopies();
                return;
            }
            if(MessageBox.Show(this,"Восстановить эту копию?\n\n"+description+
                    "\n\nПрогресс и настройки из сохранения заменят текущие. Перед заменой WitchWare проверит архив и создаст копию текущих сохранений, если они есть.",
                    "Восстановление сохранений",MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            Source=path;
            DialogResult=DialogResult.OK;
        }
    }
}
