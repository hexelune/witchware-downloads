// Hex3lune's WitchWare. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    Key hubKeys;
    ComboBox mouseCamera, mouseInvert;
    PadSlider mouseSpeed;
    Label mousePercent, slotHint;
    bool loadingControls;
    void SyncKeyNames(){
        string label="Клавиши "+draftMap.Group(21,20,23,22);
        mouseCamera.Items[0]=label.Length>20?"Только клавиши":label;
    }

    void BuildDesktopOptions(int col) {
        optButtons=Choice(controlPage,"Подсказки кнопок",0,col,PadModes);
        keyPlayer=Choice(controlPage,"Клавиатура и мышь",45,col,"Игрок 1","Игрок 2");
        mouseCamera=Choice(controlPage,"Камера",90,col,"Клавиши I J K L","Мышь и клавиши");
        tips.SetToolTip(keyPlayer,"На одном ПК подключите геймпад игроку 1 и отдайте клавиатуру игроку 2. Для сетевой игры используется первый слот.");
        tips.SetToolTip(optButtons,"В режиме «Авто» значки меняются, когда вы переходите с геймпада на клавиатуру или обратно.");
        tips.SetToolTip(mouseCamera,"Выберите, захватывать ли мышь при запуске. В игре режим можно временно сменить.");
        var fine=new Panel{Bounds=new Rectangle(0,134,AreaW,86),BackColor=Ink};
        controlPage.Controls.Add(fine);
        TextAt(fine,"Чувствительность",0,0,col-6,39,15,Muted,true).TextAlign=ContentAlignment.MiddleLeft;
        mouseSpeed=new PadSlider(500,1,10,10) {Bounds=new Rectangle(col-6,3,220,34),AccessibleName="Чувствительность мыши"};
        fine.Controls.Add(mouseSpeed);
        mousePercent=TextAt(fine,"100 %",AreaW-66,0,66,39,16,Pale,true);
        mousePercent.TextAlign=ContentAlignment.MiddleRight;
        mouseSpeed.ValueChanged+=delegate{mousePercent.Text=mouseSpeed.Value+" %";};
        tips.SetToolTip(mouseSpeed,"От 10 до 500 %. Стандартное значение — 100 %. Стрелки меняют на 1 %, Page Up и Page Down — на 10 %.");
        mouseInvert=Choice(fine,"Инверсия мыши",44,col,"Нет","По горизонтали","По вертикали","По обеим осям");
        slotHint=TextAt(controlPage,"",0,136,AreaW,80,15,Muted);
        slotHint.TextAlign=ContentAlignment.MiddleLeft;
        Action sync=delegate{
            bool active=mouseCamera.SelectedIndex==1;
            fine.Visible=active;
            slotHint.Visible=!active;
            InputProfile map=selectedGame==null?null:selectedGame.Input;
            if(map!=null){
                slotHint.Text=map.MouseHint+"\n"+map.SlotHint;
                tips.SetToolTip(keyPlayer,map.SlotHint);
                tips.SetToolTip(mouseCamera,map.MouseHint);
            }
        };
        optButtons.SelectedIndexChanged+=delegate{
            if(!loadingControls && optButtons.SelectedIndex==4)mouseCamera.SelectedIndex=1;
        };
        mouseCamera.SelectedIndexChanged+=delegate{sync();};
        controlPage.VisibleChanged+=delegate{if(controlPage.Visible)sync();};
        Btn(controlPage,"Назначить клавиши",0,226,232,44,PanelColor,EditBindings,"keyboard");
        Btn(controlPage,"Памятка  ·  F9",244,226,212,44,PanelColor,ShowControlGuide,"guide");
        sync();
    }
    void LoadDesktopOptions(InputValues values,int layout) {
        loadingControls=true;
        try{optButtons.SelectedIndex=layout;}finally{loadingControls=false;}
        draftMap=values.Bindings;
        SyncKeyNames();
        keyPlayer.SelectedIndex=values.KeyboardPlayer-1;
        mouseCamera.SelectedIndex=values.MouseCamera?1:0;
        mouseSpeed.Value=values.MouseSensitivity;
        mousePercent.Text=mouseSpeed.Value+" %";
        mouseInvert.SelectedIndex=values.MouseInvert;
    }
    void ReadInputOptions(InputValues values) {
        values.Bindings=draftMap;
        values.ButtonLayout=Layouts[optButtons.SelectedIndex];
        values.KeyboardPlayer=keyPlayer.SelectedIndex+1;
        values.MouseCamera=mouseCamera.SelectedIndex==1;
        values.MouseSensitivity=mouseSpeed.Value;
        values.MouseInvert=mouseInvert.SelectedIndex;
        values.LeftZone=leftZone.Value;
        values.RightZone=rightZone.Value;
        values.RumblePercent=rumblePercent.Value;
        values.Vibration=padVibration.Checked;
        values.XboxOnly=padXbox.Checked;
    }
    // Never save or reload a pending edit just to open a reference card.
    InputValues DisplayedInput() {
        if(!options.Visible)return selectedGame.Input.Read();
        var values=new InputValues();
        ReadInputOptions(values);
        return values;
    }
    void OpenControlOptions() {
        if(!options.Visible)OpenOptions();
        if(options.Visible){inputTab.Checked=true;mouseCamera.Select();}
    }
    bool CanShowControlGuide() {
        return !working && trackedGame==null && selectedGame!=null && selectedGame.Input!=null &&
               ((home.Visible && playHub.Visible) || (options.Visible && !ContainsOpenList(options)) ||
                (ArmyVisible && armySection=="home" && selectedGame==armyTile));
    }
    void ShowControlGuide() {
        if(!CanShowControlGuide())return;
        var tile=selectedGame;
        using(var pane=new ControlGuide(this,tile,DisplayedInput(),AtelierPadBrand())) {
            var result=pane.ShowDialog(this);
            if(working || selectedGame!=tile)return;
            if(result==DialogResult.OK)tile.Input.OpenSettings();
            else if(result==DialogResult.Retry)EditBindings();
        }
    }

    sealed class ControlGuide : Form {
        readonly Bitmap face;
        readonly ToolTip details=new ToolTip();
        readonly Label[] entries;
        readonly Binding[] bindings;
        readonly Tab[] symbols=new Tab[4];
        readonly DesktopMap keys;
        internal ControlGuide(OrbitalsPC app,GameTile tile,InputValues values,string pad) {
            var profile=tile.Input;keys=values.Bindings;
            Text=tile.Caption+"  ·  Клавиатура и мышь";
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(810,552);
            BackColor=Ink;
            ShowInTaskbar=false;
            DoubleBuffered=true;
            app.DialogClose(this,"Закрыть подсказку",Close);
            app.TextAt(this,Text,24,16,738,38,26,Pale,true);
            string mode=values.MouseCamera?"Мышь  ·  "+values.MouseSensitivity+" %":"Мышь по F2";
            app.TextAt(this,"Игрок "+values.KeyboardPlayer+"  ·  "+mode,24,58,320,36,15,Lilac,true).TextAlign=ContentAlignment.MiddleLeft;
            bindings=new Binding[profile.Left.Length+profile.Right.Length];
            entries=new Label[bindings.Length];
            Column(app,profile.FirstTitle,profile.Left,24,0);
            Column(app,profile.SecondTitle,profile.Right,412,profile.Left.Length);
            var prompt=values.ButtonLayout=="auto"?pad:values.ButtonLayout;
            var captions=new[]{"Клавиши","Nintendo","Xbox","PlayStation"};
            var layouts=new[]{"keyboard","nintendo","xbox","playstation"};
            for(int i=0;i<layouts.Length;i++) {
                int index=i;
                var tab=new Tab{Text=captions[i],AccessibleName="Показать значки "+captions[i],
                    Bounds=new Rectangle(344+112*i,55,106,38),BackColor=Ink,ForeColor=Pale,
                    Cursor=Cursors.Hand,Font=new Font("Segoe UI Semibold",14,GraphicsUnit.Pixel)};
                Controls.Add(tab);
                symbols[i]=tab;
                tab.CheckedChanged+=delegate{
                    if(tab.Checked)for(int j=0;j<bindings.Length;j++)entries[j].Text=bindings[j].WithPrompt(layouts[index]);
                };
                tab.AccessibleDescription="Сравнить с раскладкой "+captions[i]+". Настройки игры не изменятся.";
            }
            symbols[Math.Max(0,Array.IndexOf(layouts,prompt))].Checked=true;
            face=WitchPixels.GuideFace(values.MouseCamera);
            var note=profile.MouseHint+"\n"+profile.SlotHint;
            if(!keys.MouseMatches(profile.Defaults))
                note+="\n"+(keys.MouseLine()==""?"Кнопки мыши свободны.":keys.MouseLine());
            var hint=app.TextAt(this,note,120,401,666,76,15,Pale);
            hint.TextAlign=ContentAlignment.MiddleLeft;
            var bar=DialogBar(this);
            app.TextAt(bar,"Esc  ·  Закрыть",24,13,201,36,15,Muted).TextAlign=ContentAlignment.MiddleLeft;
            app.Btn(bar,"Назначить клавиши",215,10,224,43,PanelColor,
                delegate {DialogResult=DialogResult.Retry;Close();},"keyboard");
            app.Btn(bar,"Настройки",450,10,168,43,PanelColor,
                delegate {DialogResult=DialogResult.OK;Close();},"gear");
            CancelButton=app.Btn(bar,"Готово",629,10,157,43,Ice,Close);
            ActiveControl=(Control)CancelButton;
        }
        void Column(OrbitalsPC app,string name,Binding[] values,int x,int start) {
            app.TextAt(this,name,x,108,370,28,17,Blush,true);
            for(int n=0;n<values.Length;n++) {
                int i=start+n,y=141+n*36;
                bindings[i]=values[n];
                var binding=values[n].Keys(this.keys);
                string cap=binding;
                float size=15;
                // Keep all four directions legible after assigning long names.
                for(;;){
                    using(var f=new Font("Segoe UI",size,FontStyle.Bold,GraphicsUnit.Pixel))
                        if(TextRenderer.MeasureText(cap,f).Width<=108)break;
                    if(size>12){size--;continue;}
                    var compact=cap.Replace("Backspace","Bksp").Replace("Пробел","Spc")
                        .Replace("Enter","Ent").Replace("Shift","⇧").Replace("Мышь ","М");
                    if(compact==cap)break;
                    cap=compact;
                }
                var keys=app.TextAt(this,cap,x+4,y,109,29,size,Gold,true);
                keys.AccessibleName=binding;
                if(cap!=binding)details.SetToolTip(keys,binding);
                keys.TextAlign=ContentAlignment.MiddleCenter;
                keys.BackColor=PanelColor;
                entries[i]=app.TextAt(this,"",x+123,y,251,29,15,Pale);
                entries[i].TextAlign=ContentAlignment.MiddleLeft;
            }
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key) {
            if(key==Keys.F9){
                if((msg.LParam.ToInt64() & (1L<<30))==0)Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var g=e.Graphics;
            using(var line=new Pen(Edge))g.DrawRectangle(line,0,0,Width-1,Height-1);
            Fill(g,Edge,24,396,762,1);
            if(face!=null)g.DrawImageUnscaled(face,17,405);
            for(int i=0;i<bindings.Length;i++){
                var label=entries[i];
                Tile(g,Edge,label.Left-123,label.Top,117,31,4);
                Tile(g,PanelColor,label.Left-123,label.Top,117,29,4);
            }
        }
        protected override void Dispose(bool disposing) {
            if(disposing){details.Dispose();if(face!=null)face.Dispose();}
            base.Dispose(disposing);
        }
    }
}
