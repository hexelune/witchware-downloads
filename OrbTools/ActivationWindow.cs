// Hex3lune's WitchWare. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    internal sealed class ActivationWindow : Form {
        readonly OrbitalsPC app;
        readonly TextBox code;
        readonly Label error,format;
        readonly Key submit,cancel;

        internal ActivationWindow(OrbitalsPC owner,bool update) {
            app=owner;
            Text="Активация WitchWare";
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            DoubleBuffered=true;
            ClientSize=new Size(572,350);
            BackColor=Ink;

            app.TextAt(this,Text,86,13,425,36,25,Pale,true);
            app.TextAt(this,update?"Обновление лаунчера":"Установка Orbitals",87,49,421,24,15,Lilac,true);
            var x=app.Btn(this,"",518,12,42,36,Ink,Cancel,"exit");
            x.Caption=true;
            x.TabStop=false;
            x.AccessibleName="Закрыть окно активации";

            app.TextAt(this,"WitchWare проверит ключ офлайн. Для вашей учётной записи Windows активация нужна только один раз.",
                28,90,516,46,16,Muted);
            app.TextAt(this,"Личный ключ",28,144,260,25,16,Pale,true);
            var paste=app.TextAt(this,"Вставить  ·  Ctrl+V",312,142,232,25,14,Lilac);
            paste.TextAlign=ContentAlignment.MiddleRight;
            code=new TextBox {
                Bounds=new Rectangle(42,185,488,26),BorderStyle=BorderStyle.None,
                Font=new Font("Segoe UI",18,GraphicsUnit.Pixel),BackColor=PanelColor,ForeColor=Pale,
                UseSystemPasswordChar=true,ShortcutsEnabled=true,Multiline=false,MaxLength=128,
                TabIndex=0,AccessibleName="Личный ключ активации WitchWare"
            };
            Controls.Add(code);
            format=app.TextAt(this,"После WW1 идут шесть групп по шесть символов.",28,229,516,40,14,Muted);
            error=app.TextAt(this,"",28,229,516,42,15,Blush,true);
            error.Visible=false;
            code.Enter+=delegate{Invalidate();};
            code.Leave+=delegate{Invalidate();};
            code.TextChanged+=delegate {
                if(!error.Visible)return;
                error.Text="";
                error.Visible=false;
                format.Visible=true;
                Invalidate();
            };

            var bar=new Panel{Bounds=new Rectangle(1,277,570,72),BackColor=Footer,TabIndex=1};
            Controls.Add(bar);
            submit=app.Btn(bar,"Активировать и продолжить",225,14,318,44,Ice,Confirm);
            submit.TabIndex=0;
            cancel=app.Btn(bar,"Отмена",27,14,184,44,PanelColor,Cancel);
            cancel.TabIndex=1;
            AcceptButton=submit;
            CancelButton=cancel;
            Shown+=delegate{code.Focus();};
            FormClosed+=delegate{code.Clear();code.ClearUndo();};
        }

        void Confirm() {
            if(code.TextLength==0) {
                ShowError("Введите личный ключ или вставьте его с помощью Ctrl+V.");
                return;
            }
            if(app.preview) {
                ShowError("В режиме просмотра активация отключена.");
                return;
            }
            bool accepted;
            try {accepted=OrbitalsPC.AcceptActivation(code.Text);}
            catch {accepted=false;}
            if(accepted)DialogResult=DialogResult.OK;
            else ShowError("Не удалось активировать WitchWare. Проверьте ключ и повторите попытку.");
        }

        void ShowError(string message) {
            format.Visible=false;
            error.Text=message;
            error.Visible=true;
            code.Focus();
            code.SelectAll();
            Invalidate();
        }

        void Cancel() {DialogResult=DialogResult.Cancel;}

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var g=e.Graphics;
            using(var pen=new Pen(Edge))g.DrawRectangle(pen,0,0,Width-1,Height-1);
            BitmapGlyph(g,"..#####.........../.#######........../###...###........./##.....##########./##.....##########./###...###...##.##./.#######....##.##./..#####...........",49,43,2,Gold);
            BitmapGlyph(g,"..#../..#../#####/..#../..#..",63,26,2,Blush);
            BitmapGlyph(g,".#./###/.#.",32,60,2,Lilac);
            Fill(g,Edge,28,78,516,1);
            Tile(g,error.Visible?Blush:code.Focused?Lilac:Edge,28,173,516,48,5);
            Tile(g,PanelColor,30,175,512,44,4);
        }
    }
}
