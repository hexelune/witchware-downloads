// Hex3lune's WitchWare. AGPL-3.0 with the terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    static string RemovalCommand(string args) {
        return "-I -B -u -X utf8 "+Q(Path.Combine(Tools,"uninstall.py"))+" "+args;
    }

    // Only the two read-only requests can run before the user confirms.
    static async Task<string> RemovalPreview(string source) {
        string request=source==null?"estimate":"inspect-nup --nup "+Q(source);
        using(var p=new Process()) {
            p.StartInfo=new ProcessStartInfo(Py,RemovalCommand(request)) {
                WorkingDirectory=Kit,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            p.Start();
            var output=p.StandardOutput.ReadToEndAsync();
            var errors=p.StandardError.ReadToEndAsync();
            await Task.Run((Action)p.WaitForExit);
            string result=(await output).Trim();
            await errors;
            if(p.ExitCode!=0)
                throw new IOException(result.Length>0?result:"Не удалось проверить файлы. Откройте «Сервис» → «Файлы и ремонт» → «Проверить файлы».");
            return result;
        }
    }

    static string RemovalSize(long bytes) {
        return bytes>=1073741824L?(bytes/1073741824.0).ToString("0.#")+" ГиБ":
               Math.Max(1L,(bytes+1048575)/1048576)+" МиБ";
    }

    sealed class KeepItem : CheckBox {
        readonly string help;
        readonly Font small;
        internal KeepItem(string name,string hint,int y) {
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            Text=AccessibleName=name;
            help=AccessibleDescription=hint;
            Font=new Font("Segoe UI",17,FontStyle.Bold,GraphicsUnit.Pixel);
            small=new Font("Segoe UI",14,GraphicsUnit.Pixel);
            Bounds=new Rectangle(26,y,568,66);
            Checked=true;
            Cursor=Cursors.Hand;
            ForeColor=Pale;BackColor=Ink;
            CheckedChanged+=delegate{Invalidate();};
            GotFocus+=delegate{Invalidate();};
            LostFocus+=delegate{Invalidate();};
        }
        protected override void Dispose(bool disposing) {
            if(disposing)small.Dispose();
            base.Dispose(disposing);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            var accent=!Enabled?InactiveInk:Checked?Lilac:Blush;
            Tile(g,Focused?accent:Edge,0,0,Width,Height,6);
            Tile(g,!Enabled?InactiveFace:Checked?PanelColor:H(0x331d35),1,1,Width-2,Height-2,5);
            Fill(g,accent,16,22,22,22);
            if(Checked)BitmapGlyph(g,"......#/.....#./#...#../.#.#.../..#....",27,33,2,Ink);
            else Fill(g,Ink,18,24,18,18);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(53,5,Width-68,27),!Enabled?InactiveInk:Checked?Pale:Blush,Mid);
            TextRenderer.DrawText(g,help,small,new Rectangle(53,32,Width-64,26),Muted,Mid);
        }
    }

    sealed class RemovalDialog : Form {
        readonly KeepItem saves, settings, nup;
        readonly Label size, note;
        readonly Key next, back, exit;
        bool validating;
        internal string Arguments;
        internal bool KeepSaves {get{return saves.Checked;}}

        internal RemovalDialog(OrbitalsPC app) {
            Text="Удаление Orbitals";
            FormBorderStyle=FormBorderStyle.None;
            AutoScaleMode=AutoScaleMode.None;
            ClientSize=new Size(620,498);
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            BackColor=Ink;
            DoubleBuffered=true;
            app.TextAt(this,Text,25,15,380,40,26,Pale,true);
            app.TextAt(this,"Версия 1.0.5",415,19,135,29,15,Lilac,true).TextAlign=ContentAlignment.MiddleRight;
            exit=app.DialogClose(this,"Отменить удаление",Close);
            size=app.TextAt(this,"Подсчитываю размер игры, модов и кэша…",27,59,566,30,15,Muted);
            saves=new KeepItem("Оставить сохранения","Прогресс, история приключений и все резервные копии.",99);
            settings=new KeepItem("Оставить настройки игры","Графика, звук, управление, калибровка и профиль ПК.",174);
            nup=new KeepItem("Оставить исходный файл игры","Для повторной установки понадобится ваша копия игры.",249);
            Controls.AddRange(new Control[]{saves,settings,nup});
            note=app.TextAt(this,"",27,333,565,88,15,Lilac);
            note.AutoEllipsis=true;
            var bar=DialogBar(this);
            back=app.Btn(bar,"Отмена",25,11,214,42,Ice,Close,"back");
            next=app.Btn(bar,"Продолжить…",251,11,342,42,H(0x482039),Review);
            next.AccessibleDescription="Проверить выбранные действия перед окончательным подтверждением.";
            CancelButton=back;
            ActiveControl=back;
            foreach(var item in new[]{saves,settings,nup})item.CheckedChanged+=delegate{Explain();};
            FormClosing+=delegate(object s,FormClosingEventArgs e){if(validating)e.Cancel=true;};
            Explain();
            Shown+=async delegate {
                if(app.preview)return;
                try {
                    long count;
                    var value=await RemovalPreview(null);
                    if(!IsDisposed && long.TryParse(value,out count))
                        size.Text="Игра и кэш занимают около "+RemovalSize(count)+" без исходного файла.";
                } catch(Exception ex) {
                    if(!IsDisposed && !validating) {size.Text="Размер игры определить не удалось.";note.Text=ex.Message;note.ForeColor=Blush;}
                }
            };
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            using(var pen=new Pen(Edge))e.Graphics.DrawRectangle(pen,0,0,Width-1,Height-1);
        }
        void Explain() {
            note.ForeColor=nup.Checked && saves.Checked && settings.Checked?Lilac:Gold;
            string line=saves.Checked && settings.Checked
                ?"Прогресс и настройки вернутся при установке в ту же папку."
                :!saves.Checked?"Прогресс, история и все копии будут удалены безвозвратно."
                :"Активные настройки сбросятся. В резервных копиях они останутся.";
            note.Text="Удалятся файлы игры, сборка, моды, шейдеры и тестовые копии.\n"+line+"\n"+(nup.Checked?"WitchWare и общие инструменты останутся на компьютере.":
                    "Удаление исходного файла нужно подтвердить отдельно.");
            next.Text=nup.Checked?"Продолжить…":"Выбрать файл для удаления…";
        }
        void SetBusy(bool value) {
            validating=value;
            saves.Enabled=settings.Enabled=nup.Enabled=back.Enabled=next.Enabled=exit.Enabled=!value;
        }
        async void Review() {
            if(validating)return;
            string path=null, token=null;
            long bytes=0;
            if(!nup.Checked){
                using(var d=new OpenFileDialog{Title="Выберите исходный файл игры для удаления",
                      Filter="Файлы игры|*.nup",CheckFileExists=true,Multiselect=false,
                      RestoreDirectory=true,DereferenceLinks=false,InitialDirectory=Root}){
                    if(d.ShowDialog(this)!=DialogResult.OK)return;
                    path=d.FileName;
                }
                SetBusy(true);
                note.Text="Проверяю, что выбранный файл соответствует установленной игре…";
                try {
                    var fields=(await RemovalPreview(path)).Split(' ');
                    if(fields.Length!=2 || !Regex.IsMatch(fields[0],@"\A[0-9a-f]{64}\z") ||
                       !long.TryParse(fields[1],out bytes) || bytes<=0)throw new IOException("Не удалось проверить исходный файл.");
                    token=fields[0];
                } catch(Exception ex) {
                    AtelierPrompt.Ask(this,ex.Message,"Удаление отменено",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    return;
                } finally { SetBusy(false); Explain(); }
            }
            string summary="Удалить Orbitals, сборку, шейдеры, установленные моды и тестовые копии с этого ПК?\n\n"+
                (saves.Checked?"Оставить прогресс, историю и копии.":"Удалить прогресс, историю и все резервные копии.")+"\n"+
                (settings.Checked?"Оставить настройки игры.":"Удалить активные настройки игры.")+"\n"+
                (nup.Checked?"Оставить все исходные файлы игры.":"Удаление исходного файла нужно подтвердить отдельно.")+
                "\n\nУдаление без корзины. Отменить его после начала нельзя.";
            if(AtelierPrompt.Ask(this,summary,"Удаление Orbitals",MessageBoxButtons.YesNo,
                            MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            if(path!=null && AtelierPrompt.Ask(this,
                    "Навсегда удалить и этот исходный файл?\n\n"+path+"\n"+RemovalSize(bytes)+
                    "\n\nБез него переустановить игру не получится. «Нет» отменит всю операцию.",
                    "Удаление исходного файла",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            Arguments="remove-orbitals"+(saves.Checked?"":" --discard-saves")+
                (settings.Checked?"":" --discard-settings")+
                (path==null?"":" --nup "+Q(path)+" --confirm-nup "+token);
            DialogResult=DialogResult.OK;
        }
    }

    void ReloadGameChoices() {
        preset.SelectedIndex=ReadProfileIndex();
        buttons.SelectedIndex=Math.Max(0,Array.IndexOf(Layouts,ReadSettings().ButtonLayout));
        lastMode=ReadAtelier(ModeFile);
        probeNext=false;
    }

    async void UninstallGame(){
        if(working || preview || trackedGame!=null)return;
        if(InsideManagedFolder(System.Reflection.Assembly.GetExecutingAssembly().Location,Root)){
            AtelierPrompt.Ask(this,"Переместите Witchware.exe из служебной папки игры в отдельную папку, затем откройте его снова.",Brand);
            return;
        }
        if(!Installed() || !File.Exists(Py) || !File.Exists(Path.Combine(Tools,"uninstall.py"))){
            AtelierPrompt.Ask(this,"Сначала восстановите компоненты в разделе «Сервис».",Brand);return;
        }
        using(var d=new RemovalDialog(this)){
            if(d.ShowDialog(this)!=DialogResult.OK || String.IsNullOrEmpty(d.Arguments))return;
            Work("uninstall");
            title.Text="Удаляю Orbitals";
            hint.Text="Сначала проверяю файлы и сохраняю выбранные данные. Оставьте окно открытым.";
            bool ok=false;
            try {ok=await Child(Py,RemovalCommand(d.Arguments))==0;}
            catch(Exception ex){Line(ex.Message);}
            finally {
                working=false;
                bar.Visible=cancel.Visible=submit.Visible=answer.Visible=copy.Visible=false;
                pair.Text=request.Text="";
                bool removed=!CanService();
                if(removed){
                    if(!d.KeepSaves){adventures.Clear();bookLoaded=bookUnsaved=bookReadOnly=false;}
                    ReloadGameChoices();
                }
                title.Text=ok?"Orbitals удалена":removed?"Проверьте результат":"Удаление отменено";
                hint.Text=ok?(Directory.Exists(Path.Combine(Root,"Orbitals_saved"))?
                    "Оставленные данные вернутся при повторной установке игры в эту папку.":
                    "Установить Orbitals снова можно из библиотеки с помощью вашей лицензионной копии."):
                    "Подробности ниже. Проверьте файлы перед повторной попыткой.";
                back.Text="В библиотеку";back.Visible=true;
                portraitResult=ok?6:7;RefreshPortrait();Status("idle");
                AcceptButton=null;
            }
        }
    }
}
