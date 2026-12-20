// Hex3lune's Witchware. AGPL-3.0 with the terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    void ShowMods() {
        if(preview || working || trackedGame!=null)return;
        BeginDeskActivity("mods");
        try {
            using(var pane=new ModDesk(this))pane.ShowDialog(this);
        } finally { EndDeskActivity("mods"); }
    }

    sealed class ModDesk : Form {
        sealed class Item {
            public string id {get;set;}
            public string name {get;set;}
            public long? size {get;set;}
            public bool? enabled {get;set;}
            public override string ToString() {return name+"  ·  "+(enabled==true?"Включён":"Отключён")+"  ·  "+SizeText(size.GetValueOrDefault());}
        }

        readonly OrbitalsPC app;
        readonly Label count,notice,empty;
        readonly Key addFile,addFolder,folder,toggle,remove,done,exit;
        readonly ListBox rows;
        bool pending;
        string catalogMetric="";
        Item Selected {get {return rows.SelectedItem as Item;}}
        const string Hint="Новые моды включаются автоматически. Запустите игру, чтобы применить изменения.";

        internal ModDesk(OrbitalsPC owner) {
            app=owner;
            Text="Моды Orbitals";
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            DoubleBuffered=true;
            ClientSize=new Size(788,540);
            BackColor=Ink;
            app.TextAt(this,Text,24,15,348,40,26,Pale,true);
            count=app.TextAt(this,"Установлено  0     ·     Включено  0",377,17,343,30,15,Lilac,true);
            count.TextAlign=ContentAlignment.MiddleRight;
            exit=app.DialogClose(this,"Закрыть окно модов",Close);
            app.TextAt(this,"Выберите локальный мод RomFS для Orbitals 1.0.5 из доверенного источника.",
                       25,55,740,23,15,Muted);
            app.TextAt(this,"Перед игрой по сети включите одинаковые версии модов на обоих ПК.",
                       25,79,740,23,15,Gold);
            addFile=app.Btn(this,"Установить ZIP или PAK…",24,115,262,44,Ice,ChooseFile,"host");
            addFolder=app.Btn(this,"Установить из папки…",298,115,223,44,PanelColor,ChooseFolder);
            folder=app.Btn(this,"Открыть папку модов",533,115,231,44,PanelColor,()=>Run("folder"),"folder");

            var header=new Panel{Bounds=new Rectangle(24,175,740,34),BackColor=PanelColor};
            Controls.Add(header);
            app.TextAt(header,"Название",16,1,440,32,14,Lilac,true).TextAlign=ContentAlignment.MiddleLeft;
            app.TextAt(header,"Размер",468,1,120,32,14,Lilac,true).TextAlign=ContentAlignment.MiddleRight;
            app.TextAt(header,"Состояние",608,1,104,32,14,Lilac,true).TextAlign=ContentAlignment.MiddleCenter;
            rows=new ListBox {Bounds=new Rectangle(24,209,740,200),BackColor=Footer,ForeColor=Pale,
                DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=40,IntegralHeight=false,BorderStyle=BorderStyle.None,
                AccessibleName="Установленные моды",Font=new Font("Segoe UI Semibold",15,GraphicsUnit.Pixel)};
            rows.DrawItem+=DrawRow;
            rows.SelectedIndexChanged+=delegate{UpdateButtons();};
            rows.MouseMove+=delegate(object sender,MouseEventArgs e) {
                int index=rows.IndexFromPoint(e.Location);
                string text=index<0 || index>=rows.Items.Count?"":((Item)rows.Items[index]).name;
                if(app.tips.GetToolTip(rows)!=text)app.tips.SetToolTip(rows,text);
            };
            rows.MouseLeave+=delegate{app.tips.SetToolTip(rows,"");};
            Controls.Add(rows);
            empty=app.TextAt(this,"Модов пока нет.\nВыберите архив ZIP, файл PAK или папку с модом.",
                             24,209,740,200,16,Muted);
            empty.TextAlign=ContentAlignment.MiddleCenter;
            empty.BackColor=Footer;
            empty.BringToFront();
            notice=app.TextAt(this,Hint,25,418,738,48,15,Muted);
            notice.TextAlign=ContentAlignment.MiddleLeft;
            notice.AutoEllipsis=true;
            var bar=DialogBar(this);
            toggle=app.Btn(bar,"Включить",23,11,190,42,PanelColor,Toggle);
            remove=app.Btn(bar,"Удалить…",225,11,156,42,H(0x482039),RemoveSelected);
            done=app.Btn(bar,"Готово",599,11,164,42,Ice,Close);
            CancelButton=done;
            ActiveControl=addFile;
            UpdateButtons();
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(pending)e.Cancel=true;};
            Shown+=delegate{if(!app.preview)Run("list");};
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            using(var pen=new Pen(Edge))e.Graphics.DrawRectangle(pen,0,0,Width-1,Height-1);
        }
        static string SizeText(long bytes) {
            if(bytes<1024)return bytes+" Б";
            if(bytes<1048576)return (bytes/1024.0).ToString("0.#")+" КиБ";
            if(bytes<1073741824)return (bytes/1048576.0).ToString("0.#")+" МиБ";
            return (bytes/1073741824.0).ToString("0.##")+" ГиБ";
        }
        void DrawRow(object sender,DrawItemEventArgs e) {
            if(e.Index<0 || e.Index>=rows.Items.Count)return;
            var item=(Item)rows.Items[e.Index];
            var b=e.Bounds;
            var g=e.Graphics;
            bool selected=(e.State&DrawItemState.Selected)!=0, on=item.enabled==true;
            Fill(g,selected?H(0x392c51):Footer,b.X,b.Y,b.Width,b.Height);
            if(selected)Fill(g,Ice,b.X,b.Y+2,4,b.Height-4);
            TextRenderer.DrawText(g,item.name,rows.Font,new Rectangle(16,b.Y,440,b.Height),selected?Pale:Muted,Mid);
            TextRenderer.DrawText(g,SizeText(item.size.Value),rows.Font,new Rectangle(468,b.Y,120,b.Height),
                                  Muted,Mid|TextFormatFlags.Right);
            Tile(g,on?H(0x23403e):PanelColor,617,b.Y+6,86,28,5);
            TextRenderer.DrawText(g,on?"Вкл":"Выкл",rows.Font,new Rectangle(617,b.Y,86,b.Height),
                                  on?H(0x95ead2):Muted,Mid|TextFormatFlags.HorizontalCenter);
            Fill(g,Edge,b.X+12,b.Bottom-1,b.Width-24,1);
        }
        void UpdateButtons() {
            var choice=Selected;
            toggle.Text=choice!=null && choice.enabled==true?"Отключить":"Включить";
            toggle.AccessibleDescription=choice==null?"Выберите мод в списке.":choice.name;
            remove.AccessibleDescription=choice==null?"Выберите мод в списке.":"Удалить установленную копию «"+choice.name+"».";
            toggle.Enabled=remove.Enabled=!pending && choice!=null;
            addFile.Enabled=addFolder.Enabled=folder.Enabled=done.Enabled=exit.Enabled=!pending;
            rows.Enabled=!pending;
            rows.Visible=rows.Items.Count>0;
            empty.Visible=rows.Items.Count==0;
        }
        void ChooseFile() {
            if(app.preview || pending)return;
            using(var dialog=new OpenFileDialog{Title="Выберите мод для Orbitals 1.0.5",
                Filter="Моды Orbitals (*.zip;*.pak)|*.zip;*.pak|Архив ZIP (*.zip)|*.zip|Пакет PAK (*.pak)|*.pak",
                RestoreDirectory=true,DereferenceLinks=false,CheckFileExists=true,Multiselect=false}) {
                if(dialog.ShowDialog(this)==DialogResult.OK)Run("add",dialog.FileName);
            }
        }
        void ChooseFolder() {
            if(app.preview || pending)return;
            using(var dialog=new FolderBrowserDialog{Description="Выберите папку мода со структурой RomFS",
                                                     ShowNewFolderButton=false}) {
                if(dialog.ShowDialog(this)==DialogResult.OK)Run("add",dialog.SelectedPath);
            }
        }
        void Toggle() {
            var choice=Selected;
            if(choice!=null)Run(choice.enabled==true?"disable":"enable");
        }
        void RemoveSelected() {
            var choice=Selected;
            if(choice==null || pending || app.preview)return;
            string question="Удалить установленную копию мода «"+choice.name+"»?\n\n"+
                            "Исходный файл или папка останутся на месте.";
            if(AtelierPrompt.Ask(this,question,"Удаление мода",MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes)Run("remove");
        }

        // Called from Run on the UI thread. Drain stderr before displaying the
        // catalog so delayed progress cannot overwrite the final mod count.
        async Task ReadProgress(StreamReader reader) {
            int previous=0;
            string unit=null,line;
            while((line=await reader.ReadLineAsync())!=null) {
                if(IsDisposed || line.Length>18)continue;
                var match=Regex.Match(line,@"\A@mod (percent|files) ([1-9][0-9]{0,3})\z");
                if(!match.Success)continue;
                string kind=match.Groups[1].Value;
                int value=Int32.Parse(match.Groups[2].Value,System.Globalization.CultureInfo.InvariantCulture);
                bool percent=kind=="percent";
                if((unit!=null && unit!=kind) || value<=previous || value>(percent?99:8192))continue;
                previous=value;
                unit=kind;
                app.DeskProgress("mods",percent?"Установка "+value+"%":"Установка · Файлов "+value);
            }
        }
        async Task<Item[]> Request(string arguments,bool installing) {
            string cmd="-I -B -X utf8 "+Q(Path.Combine(Tools,"mods.py"))+" "+arguments;
            using(var p=new Process()) {
                p.StartInfo=new ProcessStartInfo(Py,cmd) {
                    WorkingDirectory=Kit,UseShellExecute=false,CreateNoWindow=true,
                    RedirectStandardOutput=true,RedirectStandardError=true,
                    StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
                };
                p.Start();
                var output=p.StandardOutput.ReadToEndAsync();
                Task errors=installing?ReadProgress(p.StandardError):p.StandardError.ReadToEndAsync();
                await Task.Run((Action)p.WaitForExit);
                string text=(await output).Trim();
                await errors;
                if(p.ExitCode!=0)
                    throw new IOException(text.Length>0?text:"Не удалось выполнить операцию. Проверьте файлы в разделе «Сервис».");
                var parser=new JavaScriptSerializer{RecursionLimit=6};
                var items=parser.Deserialize<Item[]>(text);
                var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if(items==null)throw new InvalidDataException("Не удалось прочитать список модов.");
                foreach(var item in items) {
                    if(item==null || !Regex.IsMatch(item.id??"",@"\A[0-9a-fA-F]{32}\z") || !ids.Add(item.id)
                       || String.IsNullOrWhiteSpace(item.name) || !item.size.HasValue || item.size.Value<0
                       || !item.enabled.HasValue)throw new InvalidDataException("Неверные данные в списке модов.");
                }
                return items;
            }
        }
        void Display(Item[] items,bool added) {
            var choice=Selected;
            int previous=rows.SelectedIndex;
            var existing=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(Item item in rows.Items)existing.Add(item.id);
            int index=added?Array.FindIndex(items,i=>!existing.Contains(i.id)):-1;
            if(index<0 && choice!=null)index=Array.FindIndex(items,i=>i.id==choice.id);
            if(index<0)index=Math.Min(Math.Max(previous,0),items.Length-1);
            int enabled=0;
            rows.BeginUpdate();
            try {
                rows.Items.Clear();
                foreach(var item in items) {
                    rows.Items.Add(item);
                    if(item.enabled==true)enabled++;
                }
                rows.SelectedIndex=index;
            } finally {rows.EndUpdate();}
            count.Text="Установлено  "+items.Length+"     ·     Включено  "+enabled;
            catalogMetric=items.Length==0?"Нет модов":"Включено "+enabled+"/"+items.Length;
            app.DeskProgress("mods",catalogMetric);
            UpdateButtons();
        }
        async void Run(string verb,string source=null) {
            if(app.preview || pending || app.working || app.trackedGame!=null)return;
            var choice=Selected;
            if(verb!="list" && verb!="add" && verb!="folder" && choice==null)return;
            pending=true;
            UpdateButtons();
            notice.ForeColor=Lilac;
            notice.Text=verb=="list"?"Читаю список модов…":verb=="add"?"Проверяю и устанавливаю мод…":
                        verb=="folder"?"Открываю папку модов…":"Обновляю список модов…";
            try {
                string command=verb;
                if(verb=="add") {
                    if(String.IsNullOrEmpty(source) || source.StartsWith(@"\\",StringComparison.Ordinal)
                       || String.Equals(source,Path.GetPathRoot(source),StringComparison.OrdinalIgnoreCase))
                        throw new IOException("Выберите локальный файл или папку мода.");
                    command+=" "+Q(source);
                    app.DeskProgress("mods","Установка");
                } else if(verb=="enable" || verb=="disable" || verb=="remove")
                    command+=" "+choice.id;
                var items=await Request(command,verb=="add");
                if(IsDisposed)return;
                Display(items,verb=="add");
                if(verb=="folder") {
                    string path=Path.Combine(Game,"Witchware_mods");
                    CheckRecoveryPath(path);
                    if(!Directory.Exists(path))throw new IOException("Папка модов недоступна.");
                    app.Open(path);
                }
                notice.ForeColor=Muted;
                notice.Text=verb=="add"?"Мод установлен и включён. Изменения применятся при следующем запуске игры.":
                    verb=="remove"?"Установленная копия удалена. Исходные файлы сохранены.":
                    verb=="enable"?"Мод включён. Изменения применятся при следующем запуске игры.":
                    verb=="disable"?"Мод отключён. Его файлы остались в папке модов.":Hint;
            } catch(Exception ex) {
                if(IsDisposed)return;
                if(verb=="add")app.DeskProgress("mods",catalogMetric);
                notice.ForeColor=Blush;
                notice.Text=ex.Message;
                if(ex.Message.Length>145 || ex.Message.Contains("\n"))
                    AtelierPrompt.Ask(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            } finally {
                pending=false;
                if(!IsDisposed) {
                    UpdateButtons();
                    if(rows.Items.Count>0)rows.Select(); else addFile.Select();
                }
            }
        }
    }
}
