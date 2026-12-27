// Hex3lune's WitchWare. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    DesktopMap draftMap=DesktopMap.Default;
    void EditBindings() {
        if(!CanShowControlGuide())return;
        var tile=selectedGame;
        bool draft=options.Visible;
        var input=DisplayedInput();
        using(var pane=new BindingDesk(this,tile,input,draft)) {
            if(pane.ShowDialog(this)!=DialogResult.OK || working || tile!=selectedGame)return;
            if(draft) {
                draftMap=pane.Map;
                SyncKeyNames();
            } else UpdatePadLabel();
        }
    }

    // Only the active modal sees key presses. Game input uses the saved profile
    // directly. Do not install system hooks or change Windows key assignments.
    sealed class BindingDesk : Form {
        readonly OrbitalsPC app;
        readonly InputProfile profile;
        readonly bool draft;
        readonly DesktopMap started;
        internal DesktopMap Map {get; private set;}
        readonly Panel[] pages=new Panel[3];
        readonly Tab[] categories=new Tab[3];
        readonly Key[] caps=new Key[DesktopMap.KeyCount];
        readonly ComboBox[] mouse=new ComboBox[5];
        readonly Label note;
        readonly Key save,swap,discard,defaults;
        readonly bool mouseActive;
        bool sync;
        int target=-1, other=-1, proposed=-1, pendingMouse=-1;
        static readonly int[][] rows={
            new[]{17,16,19,18,4,1,3,0,9,8,2,6,7,5},
            new[]{21,20,23,22,10,11,13,12,15,14,24,25}
        };
        internal BindingDesk(OrbitalsPC owner,GameTile tile,InputValues input,bool inSettings) {
            app=owner;profile=tile.Input;draft=inSettings;Map=started=input.Bindings;mouseActive=input.MouseCamera;
            Text=tile.Caption+"  ·  Назначение клавиш";
            AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(810,552);
            BackColor=Ink;DoubleBuffered=true;ShowInTaskbar=false;KeyPreview=true;
            app.DialogClose(this,"Закрыть без сохранения",Close);
            app.TextAt(this,Text,24,12,735,41,25,Pale,true);
            string[] names={"Персонаж","Камера и меню","Мышь"};
            for(int i=0;i<3;i++){
                int index=i;
                var tab=new Tab{Text=names[i],Cursor=Cursors.Hand,BackColor=Ink,ForeColor=Pale,
                    Bounds=new Rectangle(24+i*257,61,248,39),Font=new Font("Segoe UI Semibold",15,GraphicsUnit.Pixel)};
                Controls.Add(tab);categories[i]=tab;
                var page=new Panel {Bounds=new Rectangle(24,113,762,299),BackColor=Ink,Visible=false};
                pages[i]=page;Controls.Add(page);
                if(i<2) BuildKeys(page,i); else BuildMouse(page);
                tab.CheckedChanged+=delegate{if(tab.Checked)SelectPage(index);};
            }
            note=app.TextAt(this,"",24,419,762,56,15,Muted);
            note.TextAlign=ContentAlignment.MiddleLeft;
            var bar=DialogBar(this);
            defaults=app.Btn(bar,"По умолчанию",24,10,184,43,PanelColor,Reset);
            swap=app.Btn(bar,"Поменять местами",24,10,221,43,PanelColor,Swap);
            discard=app.Btn(bar,"Отмена",404,10,160,43,PanelColor,Cancel);
            save=app.Btn(bar,draft?"Применить":"Сохранить",576,10,210,43,Ice,Commit);
            categories[0].Checked=true;
            ActiveControl=caps[17];
        }
        void BuildKeys(Panel parent,int page) {
            int[] ids=rows[page];
            for(int i=0;i<ids.Length;i++){
                int index=ids[i], x=i/(ids.Length/2)*388,y=i%(ids.Length/2)*42;
                var label=app.TextAt(parent,profile.Actions[index],x+4,y,223,38,15,Pale);
                label.TextAlign=ContentAlignment.MiddleLeft;
                var b=app.Btn(parent,"",x+231,y,140,37,PanelColor,delegate{Start(index);});
                caps[index]=b;
            }
        }
        void BuildMouse(Panel p){
            string[] actions=new string[17];actions[0]="Без действия";
            Array.Copy(profile.Actions,0,actions,1,16);
            for(int i=0;i<5;i++){
                int index=i;
                var combo=app.Choice(p,DesktopMap.MouseNames[i],i*48,117,actions);
                combo.Width=311;combo.MaxDropDownItems=7;
                mouse[i]=combo;
                combo.SelectionChangeCommitted+=delegate{
                    if(!sync)Choose(DesktopMap.KeyCount+index,combo.SelectedIndex);
                };
            }
            var head=app.TextAt(p,mouseActive?"Мышь включена":"Мышь выключена",457,0,302,40,17,mouseActive?Gold:Blush,true);
            head.TextAlign=ContentAlignment.MiddleLeft;
            var info=app.TextAt(p,"F2 в игре включает мышь или освобождает курсор.\n\nКнопки мыши дублируют действия клавиш. Сами клавиши продолжат работать.",457,47,300,157,15,Pale);
            info.TextAlign=ContentAlignment.TopLeft;
        }
        void SelectPage(int n) {
            for(int i=0;i<pages.Length;i++)pages[i].Visible=i==n;
            ClearChoice();
        }
        void Hint(string text,Color color){note.ForeColor=color;note.Text=text;}
        void Redraw(){
            sync=true;
            try {
                for(int i=0;i<caps.Length;i++) {
                    var b=caps[i];
                    b.Text=i==target?"Нажмите…":Map.Show(i);
                    b.BackColor=i==target?Gold:i==other?H(0x532541):PanelColor;
                    b.ForeColor=i==target?Ink:i==other?Blush:Pale;
                    b.AccessibleName=profile.Actions[i]+" · "+b.Text;b.Invalidate();
                }
                for(int i=0;i<5;i++)mouse[i].SelectedIndex=Map[DesktopMap.KeyCount+i];
                swap.Visible=other>=0;defaults.Visible=!swap.Visible;
                save.Enabled=target<0 && other<0;
                discard.Text=target>=0||other>=0?"Отменить ввод":"Отмена";
            }finally{sync=false;}
        }
        void ClearChoice(){
            target=other=proposed=pendingMouse=-1;
            Redraw();
            if(categories[2].Checked)Hint("Выберите действие для каждой кнопки. Боковые кнопки можно оставить свободными.",Muted);
            else Hint("Нажмите на клавишу и задайте новую. Буквы работают и в русской раскладке."+
                (draft?"\nПосле применения сохраните настройки игры.":""),Muted);
        }
        void Start(int index){
            if(index==target){ClearChoice();return;}
            other=proposed=pendingMouse=-1;target=index;
            Redraw();
            Hint("Нажмите новую клавишу для действия «"+profile.Actions[index]+"»."+
                (index>=24?" Delete снимает дополнительное назначение.":"")+"\nПодойдут буквы, цифры, стрелки, Ctrl, Shift, пробел, Esc, Enter, Tab и Backspace.",Gold);
        }
        string ActionName(int index){
            return index<DesktopMap.KeyCount?profile.Actions[index]:DesktopMap.MouseNames[index-DesktopMap.KeyCount];
        }
        void Choose(int index,int value){
            int used=Map.Conflict(index,value);
            if(used>=0) {
                if(Map[index]==0 && used<24){
                    Hint("Клавиша занята. Сначала переназначьте «"+ActionName(used)+"».",Blush);return;
                }
                other=used;proposed=value;
                target=index<DesktopMap.KeyCount?index:-1; pendingMouse=target<0?index:-1;
                Redraw();
                string reason=index<DesktopMap.KeyCount?
                    "Клавиша "+DesktopMap.Name(value)+" уже занята. Действие — «"+ActionName(used)+"».":
                    "Действие «"+profile.Actions[value-1]+"» уже назначено на "+ActionName(used)+".";
                Hint(reason+"\nПоменяйте назначения местами или выберите другое.",Blush);
                return;
            }
            Apply(index,value,false);
        }
        void Swap(){if(other>=0)Apply(target>=0?target:pendingMouse,proposed,true);}
        void Apply(int index,int value,bool exchange) {
            Map=Map.Assign(index,value,exchange);
            ClearChoice();
            Hint(ActionName(index)+"  ·  "+(index<DesktopMap.KeyCount?Map.Show(index):mouse[index-DesktopMap.KeyCount].Text)+
                (exchange?"  ·  Назначения поменялись местами":"")+
                (draft?"\nНажмите «Применить», затем сохраните настройки.":"\nНажмите «Сохранить», чтобы использовать раскладку в игре."),Gold);
        }
        void Reset(){
            Map=profile.Defaults;ClearChoice();
            Hint("Возвращены исходные назначения клавиш и мыши. Можно отменить, пока изменения не сохранены.",Gold);
        }
        void Cancel(){
            if(target>=0 || other>=0)ClearChoice();
            else {DialogResult=DialogResult.Cancel;Close();}
        }
        void Commit(){
            if(target>=0 || other>=0)return;
            try {
                if(!draft && Map.Data!=started.Data)profile.SaveBindings(Map);
                DialogResult=DialogResult.OK;Close();
            }catch(Exception e){Hint("Раскладку не удалось сохранить. "+e.Message,Blush);}
        }
        int lastPressed=-1;
        bool CaptureKey(ref Message msg) {
            if(msg.Msg!=0x100 && msg.Msg!=0x104)return false;
            int k=DesktopMap.Normalize((int)msg.WParam.ToInt64());
            if(msg.Msg==0x104 && k==(int)Keys.F4)return false;
            bool repeat=(msg.LParam.ToInt64()&(1L<<30))!=0;
            if(repeat && k==lastPressed)return true;
            if(target<0)return false;
            if(repeat)return true;
            lastPressed=k;
            // Another key supersedes the pending swap even when the new key
            // is reserved or would leave a required action without a key.
            if(other>=0){other=proposed=-1;Redraw();}
            if(target>=24 && k==(int)Keys.Delete)k=0;
            else if(!DesktopMap.Allowed(k) || msg.Msg==0x104) {
                Hint("Эта клавиша зарезервирована. Выберите другую или нажмите «Отменить ввод».",Blush);return true;
            }
            Choose(target,k);return true;
        }
        protected override bool ProcessKeyPreview(ref Message msg) {
            if(CaptureKey(ref msg))return true;
            return base.ProcessKeyPreview(ref msg);
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key) {
            if(CaptureKey(ref msg))return true;
            if(key==Keys.Escape && !ContainsOpenList(this)){Cancel();return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            using(var line=new Pen(Edge))e.Graphics.DrawRectangle(line,0,0,Width-1,Height-1);
            Fill(e.Graphics,Edge,24,413,762,1);
        }
    }
}
