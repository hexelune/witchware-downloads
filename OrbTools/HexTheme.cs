// Hex3lune edition. SwitchRecomp by MZ Labs. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    static Color H(int hex) { return Color.FromArgb(unchecked((int)0xff000000)|hex); }
    static readonly Color Ink=H(0x151124), PanelColor=H(0x2a233e), Pale=H(0xfff3e5),
        Muted=H(0xbcb2ce), Ice=H(0xff609e), Gold=H(0xffdc94), Lilac=H(0xc8adff),
        Edge=H(0x493957), Blush=H(0xff98c2), Footer=H(0x1e182f);
    // Disabled controls use their own foreground/background pair, even on accent buttons.
    static readonly Color InactiveFace=H(0x201a30), InactiveInk=H(0xb9adc9), InactiveLine=H(0x423753),
        InactiveRose=H(0x40243d), InactiveRoseInk=H(0xf4bfd9), InactiveRoseLine=H(0x88516f),
        InactiveAmber=H(0x3c2c32), InactiveAmberInk=H(0xf8d9ae), InactiveAmberLine=H(0x886653);
    const int Split=394, BottomY=518, AreaX=436, AreaW=456;
    readonly ToolTip tips=new ToolTip { InitialDelay=420, ReshowDelay=120, AutoPopDelay=9000 };
    Bitmap scene;
    Panel toolsBar;
    static readonly TextFormatFlags Mid = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;

    static void Fill(Graphics g, Color color, int x, int y, int w, int h) {
        using (var b=new SolidBrush(color)) g.FillRectangle(b,x,y,w,h);
    }
    static void Tile(Graphics g, Color color, int x, int y, int w, int h, int r) {
        Fill(g,color,x+r,y,w-2*r,h);
        Fill(g,color,x,y+r,r,h-2*r);
        Fill(g,color,x+w-r,y+r,r,h-2*r);
        if (r>2) {
            Fill(g,color,x+2,y+2,r-2,h-4);
            Fill(g,color,x+w-r,y+2,r-2,h-4);
        }
    }
    static void BitmapGlyph(Graphics g, string data, int cx, int cy, int zoom, Color color) {
        string[] rows=data.Split('/');
        int y=cy-rows.Length*zoom/2;
        foreach (string row in rows) {
            int x=cx-row.Length*zoom/2;
            for (int i=0;i<row.Length;i++) if (row[i]=='#') Fill(g,color,x+i*zoom,y,zoom,zoom);
            y+=zoom;
        }
    }
    static void Mark(Graphics g, string kind, int x, int y, Color color) {
        string cells;
        switch(kind) {
            case "desktop":
                BitmapGlyph(g,"###########/#.........#/#.#.#.#.#.#/#.........#/#.#.#.#.#.#/#.........#/#..#####..#/###########",x-6,y,2,color);
                BitmapGlyph(g,".###./#.#.#/#.#.#/#####/#...#/#...#/#...#/.###.",x+12,y,2,color);return;
            case "keyboard": cells="#############/#...........#/#.#.#.#.#.#.#/#...........#/#.#.#.#.#.#.#/#...........#/#..#######..#/#...........#/#############";break;
            case "gear": cells="....###..../.##.###.##./.#########./..##...##../###.....###/###..#..###/###.....###/..##...##../.#########./.##.###.##./....###....";break;
            case "screen": cells="###########/#.........#/#.........#/#.........#/#.........#/#.........#/###########/.....#...../...#####...";break;
            case "host": cells="...##.../...##.../...##.../########/########/...##.../...##.../...##..."; break;
            case "join": cells="....#..../....##.../.....##../######.#./#########/......##./.....##../....##.../....#...."; break;
            case "back": cells="....#..../...##..../..##...../.##....../#########/.##....../..##...../...##..../....#...."; break;
            case "levels": cells="#######..../#.....#####/#.....#...#/#.....#...#/#######...#/#.....#####/#........../#........../#........../###........"; break;
            case "offline": cells="..#######../.#.......#./#..#....#.#/#.###..#..#/#..#......#/#...###...#/#..#...#..#/.##.....##."; break;
            case "room": cells=".....#...../....#.#..../...#...#.../..#.....#../.#.......#./###########/.#.......#./.#..###..#./.#..#.#..#./.#..#.#..#./.#########."; break;
            case "web": cells="...#####.../..#..#..#../.#..#.#..#./#..#...#..#/###########/#..#...#..#/###########/#..#...#..#/.#..#.#..#./..#..#..#../...#####..."; break;
            case "direct": cells=".......####/.......#..#/.......####/......#..../.....#...../....#....../...#......./####......./#..#......./####......."; break;
            case "lan": cells="...#####.../...#...#.../...#####.../.....#...../.#########./.#.......#./####...####/#..#...#..#/####...####"; break;
            case "file": cells="########../#.....##../#.....###./#.....###./#.......#./#.#####.#./#.......#./#.###...#./#.......#./#########."; break;
            case "copyreport": cells="...#######/...#.....#/#######..#/#..#..#..#/#..#..#..#/#..#######/#.....#.../#.....#.../#######..."; break;
            case "done": cells=".........#/........##/.......##./......##../#....##.../##..##..../.####...../..##......"; break;
            case "sound": cells="....#..#../...##...#./..###.#..#/#####..#.#/#####..#.#/..###.#..#/...##...#./....#..#.."; break;
            case "fps": cells=".......##./.......##./....##.##./....##.##./.##.##.##./.##.##.##./.##.##.##./........../##########"; break;
            case "shaders": cells=".....#...../....#.#..#./...#...#.../..#.....#../.#########./..#..#..#../...#.#.#.../...#.#.#.../....#.#..../.....#....."; break;
            case "folder": cells=".####....../#....#####./#.........#/###########/#.........#/#.........#/#.........#/#.........#/.#########."; break;
            case "guide": cells=".###...###./#...#.#...#/.....#...../#....#....#/#....#....#/#....#....#/#....#....#/#.###.###.#/.....#....."; break;
            case "discord": cells="..###...###../.###########./.###########./#############/###..###..###/###..###..###/#############/.####...####./..##.....##.."; break;
            case "down": cells="##.....##/.##...##./..##.##../...###.../....#...."; break;
            case "min": cells="#######"; break;
            case "exit": cells="#.....#/.#...#./..#.#../...#.../..#.#../.#...#./#.....#"; break;
            default:return;
        }
        BitmapGlyph(g,cells,x,y,2,color);
    }

    sealed class Key : Button {
        internal string Glyph;
        internal int LevelNumber;
        internal bool Utility, Caption, Grimoire;
        internal string Subtitle;
        bool hover,held;
        public Key() {
            FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0;
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=held=false;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);held=e.Button==MouseButtons.Left;Invalidate();}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);held=false;Invalidate();}
        protected override void OnKeyDown(KeyEventArgs e){base.OnKeyDown(e);if(e.KeyCode==Keys.Space){held=true;Invalidate();}}
        protected override void OnKeyUp(KeyEventArgs e){base.OnKeyUp(e);held=false;Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);held=false;Invalidate();}
        protected override void OnEnabledChanged(EventArgs e){
            base.OnEnabledChanged(e);
            if(!Enabled)hover=held=false;
            Invalidate();
        }
        void PaintGrimoire(Graphics g,int dy) {
            bool lit=hover || (Focused && ShowFocusCues);
            Color rim=lit?Blush:H(0x805995), glint=lit?Gold:Lilac;
            int w=Width, h=Height-2;
            Tile(g,H(0x100b1f),0,3,w,h-1,8);
            Tile(g,rim,0,dy,w,h,8);
            Tile(g,lit?H(0x462342):H(0x2d1f45),2,dy+2,w-4,h-4,6);
            Fill(g,lit?Ice:H(0x564071),9,dy+2,w-18,2);
            int cy=dy+h/2;
            // Layer the cover, binding, page edges, ribbon and a four-point star.
            if(!lit) {
                Tile(g,Lilac,17,cy-11,19,23,2);
                Fill(g,Gold,19,cy+8,15,2);
                Fill(g,H(0x66356f),19,cy-9,15,16);
                Fill(g,Blush,20,cy-9,2,16);
                Fill(g,Ice,29,cy+8,3,7);
                BitmapGlyph(g,"..#../.###./#####/.###./..#..",28,cy-1,2,Gold);
                BitmapGlyph(g,".#./###/.#.",39,cy-9,1,Blush);
            } else {
                BitmapGlyph(g,"##.........##/####..#..####/#############/#############/#############/#############/#############/.#####.#####./....#####....",27,cy+4,2,Ice);
                BitmapGlyph(g,"###.....###/#####.#####/#####.#####/#####.#####/#####.#####/####...####",27,cy+2,2,Pale);
                Fill(g,Lilac,18,cy+1,7,2);
                Fill(g,Lilac,29,cy+1,7,2);
                BitmapGlyph(g,"..#../..#../#####/..#../..#..",27,cy-10,2,Gold);
                BitmapGlyph(g,".#./###/.#.",17,cy-8,1,Blush);
                BitmapGlyph(g,".#./###/.#.",36,cy-12,1,Blush);
            }
            TextRenderer.DrawText(g,Text,Font,new Rectangle(47,dy,w-115,h),lit?Pale:H(0xf0dcff),Mid);
            Tile(g,lit?Gold:Blush,w-65,cy-10,38,21,4);
            using(var badge=new Font("Segoe UI",12,FontStyle.Bold,GraphicsUnit.Pixel))
                TextRenderer.DrawText(g,"DTF",badge,new Rectangle(w-65,cy-10,38,20),Ink,Mid|TextFormatFlags.HorizontalCenter);
            BitmapGlyph(g,".#####/....##/...#.#/..#..#/.#...#/#.....",w-16,cy,2,glint);
            if(Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g,new Rectangle(5,dy+5,w-10,h-10),Pale,PanelColor);
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if(!Capture && held){held=false;Invalidate();}
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics; int w=Width,h=Height,dy=Enabled && held?2:0;
            Fill(g,Parent.BackColor,0,0,Width,Height);
            if(Grimoire && Enabled){PaintGrimoire(g,dy);return;}
            if(Subtitle!=null) {
                bool lit=hover || (Focused && ShowFocusCues), rose=BackColor==Ice;
                Color face=rose?(lit?Blush:Ice):(lit?H(0x382c51):PanelColor), text=rose?Ink:Pale;
                Tile(g,rose?H(0xac386b):lit?Lilac:Edge,0,dy,w,h-dy,7);
                Tile(g,face,1,1+dy,w-2,h-4,6);
                Tile(g,rose?H(0xff9dc1):H(0x443463),16,dy+18,44,44,5);
                Mark(g,Glyph,38,40+dy,rose?Ink:Lilac);
                using(var bold=new Font("Segoe UI",18,FontStyle.Bold,GraphicsUnit.Pixel))
                using(var small=new Font("Segoe UI",15,GraphicsUnit.Pixel)){
                    TextRenderer.DrawText(g,Text,bold,new Rectangle(75,dy+12,w-120,29),text,Mid);
                    TextRenderer.DrawText(g,Subtitle,small,new Rectangle(75,dy+40,w-106,26),rose?H(0x441533):Muted,Mid);
                }
                BitmapGlyph(g,"#.../##../.##./..##/.##./##../#...",w-25,40+dy,2,text);
                if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(6,dy+5,w-12,h-14),text,face);
                return;
            }
            Color fg=Pale, accent=Lilac;
            if(Caption) {
                if(Enabled && hover) Fill(g,Glyph=="exit"?H(0xab295a):PanelColor,0,0,w,h);
                Mark(g,Glyph,w/2,h/2+dy,!Enabled?InactiveInk:hover?Pale:Muted); return;
            }
            if(!Enabled) {
                bool rose=BackColor==Ice, amber=BackColor==Gold;
                fg=accent=rose?InactiveRoseInk:amber?InactiveAmberInk:InactiveInk;
                if(!Utility) {
                    var line=rose?InactiveRoseLine:amber?InactiveAmberLine:InactiveLine;
                    var face=rose?InactiveRose:amber?InactiveAmber:InactiveFace;
                    Tile(g,line,0,0,w,h-1,6);
                    Tile(g,face,1,1,w-2,h-3,5);
                }
            } else if(Utility) {
                fg=hover?Pale:Muted; accent=hover?Blush:Lilac;
                if(hover) Tile(g,PanelColor,0,dy,w,h-dy,5);
            } else {
                bool light=BackColor==Ice||BackColor==Gold;
                Color surface=hover?(light?(BackColor==Gold?H(0xffe6bc):H(0xff83b6)):H(0x39304f)):BackColor;
                Color border=light?(BackColor==Gold?H(0xbd854d):H(0xaf336e)):hover?H(0x8c719c):Edge;
                Tile(g,border,0,dy,w,h-dy,6);
                if(light) {
                    Tile(g,surface,0,dy,w,h-3,6);
                    Fill(g,BackColor==Ice?H(0xff90bc):Pale,6,dy,w-12,2);
                    fg=accent=H(0x270f25);
                } else {
                    Tile(g,surface,1,1+dy,w-2,h-3-dy,5);
                }
            }
            if(LevelNumber>0) {
                var tone=Enabled && hover?Blush:accent;
                TextRenderer.DrawText(g,LevelNumber.ToString("00"),Font,new Rectangle(0,dy-1,52,h),tone,Mid|TextFormatFlags.HorizontalCenter);
                Fill(g,Edge,52,10+dy,1,h-21);
                TextRenderer.DrawText(g,Text,Font,new Rectangle(69,dy-1,w-112,h),fg,Mid|TextFormatFlags.Left);
                Mark(g,"join",w-24,h/2+dy,tone);
                if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,new Rectangle(5,5,w-10,h-11),fg,BackColor);
                return;
            }
            bool symbol=!String.IsNullOrEmpty(Glyph);
            int pad=symbol?32:0;
            int tw=Math.Min(w-pad-6,TextRenderer.MeasureText(g,Text,Font,new Size(2000,200),TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width);
            int xx=(w-tw-pad)/2;
            if(symbol) Mark(g,Glyph,xx+11,h/2-1+dy,accent);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(xx+pad,dy-1,tw+3,h),fg,Mid|TextFormatFlags.Left);
            if(Enabled && Focused && ShowFocusCues) {
                var rim=BackColor==Ice||BackColor==Gold?Ink:Gold;
                foreach(int sx in new[]{5,w-11})foreach(int sy in new[]{5,h-8}){
                    Fill(g,rim,sx,sy,6,2);
                    Fill(g,rim,sx==5?5:w-7,sy==5?5:h-12,2,6);
                }
            }
        }
    }
    sealed class ThemeCheck : CheckBox {
        bool highlighted;
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);highlighted=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);highlighted=false;Invalidate();}
        internal ThemeCheck() {
            Cursor=Cursors.Hand;
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            g.Clear(BackColor);
            Color mark=!Enabled?InactiveInk:highlighted || (Focused && ShowFocusCues)?Blush:Lilac;
            int y=(Height-18)/2;
            Tile(g,mark,1,y,18,18,2);
            if(Checked)BitmapGlyph(g,"......#/.....#./#...#../.#.#.../..#....",10,y+9,2,Ink);
            else Fill(g,PanelColor,3,y+2,14,14);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(29,0,Width-32,Height),Enabled?ForeColor:InactiveInk,Mid);
            if(Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g,new Rectangle(25,2,Width-26,Height-4),Pale,BackColor);
        }
    }
    sealed class Tab : RadioButton {
        bool hover;
        internal string Glyph;
        public Tab(){
            SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            Appearance=Appearance.Button; FlatStyle=FlatStyle.Flat;
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
        protected override void OnCheckedChanged(EventArgs e){base.OnCheckedChanged(e);Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;Fill(g,Ink,0,0,Width,Height);
            Tile(g,Checked?Ice:hover?Lilac:Edge,0,0,Width,Height,6);
            Tile(g,Checked?H(0x411e3a):hover?PanelColor:H(0x1d172e),1,1,Width-2,Height-2,5);
            if(Checked)Fill(g,Ice,Width/2-13,Height-3,26,2);
            var col=Checked?Blush:hover?Pale:Muted;
            int tw=TextRenderer.MeasureText(g,Text,Font,new Size(2000,200),TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width;
            int pad=String.IsNullOrEmpty(Glyph)?0:34;
            int xx=(Width-tw-pad)/2;
            if(pad!=0)Mark(g,Glyph,xx+11,Height/2,col);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(xx+pad,-1,tw+4,Height),col,Mid);
            if(Focused&&ShowFocusCues) ControlPaint.DrawFocusRectangle(g,new Rectangle(4,4,Width-8,Height-8),col,Ink);
        }
    }
    sealed class ChoiceBox : ComboBox {
        internal bool Devices;
        int Icon(Graphics g,int index,int x,int y,Color color){
            if(!Devices || index<0)return 0;
            Mark(g,index==4?"desktop":index==0?"gear":"offline",x+21,y,color);return 36;
        }
        bool hover;
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
        protected override void OnSelectedIndexChanged(EventArgs e){base.OnSelectedIndexChanged(e);Invalidate();}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override void OnDrawItem(DrawItemEventArgs e){
            if(e.Index<0)return;
            bool sel=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(sel?H(0x522341):PanelColor)) e.Graphics.FillRectangle(b,e.Bounds);
            int icon=Icon(e.Graphics,e.Index,e.Bounds.X+5,e.Bounds.Y+e.Bounds.Height/2,sel?Blush:Lilac);
            TextRenderer.DrawText(e.Graphics,Items[e.Index].ToString(),Font,
                new Rectangle(e.Bounds.X+12+icon,e.Bounds.Y,e.Bounds.Width-18-icon,e.Bounds.Height),sel?Blush:Pale,Mid);
        }
        void PaintValue(Graphics g) {
            Fill(g,Ink,0,0,Width,Height);
            Tile(g,Focused||hover?Lilac:Edge,0,0,Width,Height,5);
            Tile(g,H(0x211b32),1,1,Width-2,Height-2,4);
            int icon=Icon(g,SelectedIndex,5,Height/2,Lilac);
            TextRenderer.DrawText(g,Text,Font,new Rectangle(14+icon,-1,Width-54-icon,Height),Pale,Mid);
            Mark(g,"down",Width-23,Height/2,hover?Blush:Lilac);
        }
        protected override void WndProc(ref Message m){
            base.WndProc(ref m);
            if(m.Msg==0xf && IsHandleCreated && !IsDisposed) using(var g=CreateGraphics()) PaintValue(g);
            else if((m.Msg==0x317||m.Msg==0x318)&&m.WParam!=IntPtr.Zero)
                using(var g=Graphics.FromHdc(m.WParam)) PaintValue(g);
        }
    }

    static void Star(Graphics g,int x,int y,int r,Color color) {
        Fill(g,color,x-1,y-r,2,r*2+2); Fill(g,color,x-r+1,y-1,r*2,2);
        if(r>=5) Fill(g,color,x-2,y-2,5,5);
        if(r>=8) { Fill(g,color,x-2,y-4,5,9); Fill(g,color,x-4,y-2,9,5); }
    }
    void Sky(Graphics g) {
        using(var starscape=WitchPixels.Background(skyTheme%3,Split/2))g.DrawImageUnscaled(starscape,0,0);
    }
    static void Wordmark(Graphics g, bool shelf,bool army=false) {
        string[] letters = shelf ? new[] {
            "##.....##/##.....##/##.....##/##..#..##/##..#..##/##.###.##/##.###.##/.###.###./.##...##.",
            ".##./..../###./###./.##./.##./.##./.###/..##",
            "...../.##../.##../#####/#####/.##../.##../.####/..###",
            "....../....../.#####/######/##..../##..../##..../######/.#####",
            "##..../##..../#####./######/##..##/##..##/##..##/##..##/##..##",
            "##.....##/##.....##/##.....##/##..#..##/##..#..##/##.###.##/##.###.##/.###.###./.##...##.",
            "....../....../.####./....##/.#####/##..##/##..##/######/.#####",
            "...../...../##.##/#####/###../##.../##.../##.../##...",
            "....../....../.####./##..##/##..##/######/##..../##..../.#####"
        } : new[] {
            ".#####./#######/##...##/##...##/##...##/##...##/##...##/#######/.#####.",
            "######./#######/##...##/##...##/######./#####../##.###./##..###/##...##",
            "######./#######/##...##/##...##/######./##...##/##...##/#######/######.",
            "####/####/.##./.##./.##./.##./.##./####/####",
            "########/########/...##.../...##.../...##.../...##.../...##.../...##.../...##...",
            "..###../.#####./###.###/##...##/##...##/#######/#######/##...##/##...##",
            "##..../##..../##..../##..../##..../##..../##..../######/######",
            ".#####./#######/##...##/##...../.#####./.....##/##...##/#######/.#####."
        };
        if(army)letters=ArmyLetters;
        int cell=army?4:5;
        for(int shadow=2;shadow>=0;shadow--) {
            int x=army?23:shelf?34:44;
            for(int n=0;n<letters.Length;n++){
                string[] rows=letters[n].Split('/');
                // The two W capitals stay legible at the native pixel size.
                bool ware=shelf && n>=5;
                for(int j=0;j<9;j++) {
                    Color ink=ware ? (shadow==2?H(0x271336):shadow==1?H(0x8454bb):j<7?H(0xe4d4ff):Lilac)
                                   : (shadow==2?H(0x351436):shadow==1?H(0xbe376c):j<7?Pale:H(0xffddbc));
                    if(army && (n==4 || n==5))ink=shadow==2?H(0x301532):shadow==1?H(0x80324f):j<7?Blush:H(0xee5965);
                    if(shelf && n==1 && j==0) {
                        if(shadow!=0)continue;
                        ink=Blush;
                    }
                    for(int i=0;i<rows[j].Length;i++) if(rows[j][i]=='#')
                        Fill(g,ink,x+i*cell+((8-j)/3)*2,66+j*5+4*shadow,cell,5);
                }
                x+=rows[0].Length*cell+6+(army && (n==3 || n==5)?12:0);
            }
        }
        // Small personal signature in the same grid as the title.
        string[] tag={
            "#...#/#...#/#...#/#####/#...#/#...#/#...#",
            "#####/#..../#..../####./#..../#..../#####",
            "#...#/#...#/.#.#./..#../.#.#./#...#/#...#",
            "####./....#/....#/.###./....#/....#/####.",
            "#..../#..../#..../#..../#..../#..../#####",
            "#...#/#...#/#...#/#...#/#...#/#...#/.###.",
            "#...#/##..#/##..#/#.#.#/#..##/#..##/#...#",
            "#####/#..../#..../####./#..../#..../#####",
            "##/##/#./../../../../..",
            ".####/#..../#..../.###./....#/....#/####.",
            "...../...../...../...../...../...../.....",
            "#...#/#...#/#...#/#.#.#/#.#.#/##.##/#...#",
            "...../..#../...../.##../..#../..#../.###.",
            "...../.#.../.#.../####./.#.../.#.../..##.",
            "...../...../...../.####/#..../#..../.####",
            "#..../#..../#..../####./#...#/#...#/#...#",
            "#...#/#...#/#...#/#.#.#/#.#.#/##.##/#...#",
            "...../...../.###./....#/.####/#...#/.####",
            "...../...../...../#.##./##..#/#..../#....",
            "...../...../.###./#...#/#####/#..../.####"
        };
        for(int i=0;i<(shelf?10:tag.Length);i++)
            BitmapGlyph(g,tag[i],(shelf?125:67)+(shelf?17:14)*i-(i==8?3:i==9?6:0),37,2,i<10?Blush:i<16?Pale:Lilac);
        Star(g,shelf?104:44,37,5,Gold); Star(g,shelf?296:350,37,5,Gold);
        if(shelf){Fill(g,Edge,56,37,34,1);Fill(g,Edge,310,37,34,1);}
    }
    Bitmap Scene(bool shelf=false,bool army=false) {
        Bitmap bg=new Bitmap(Split,BottomY);
        using(var g=Graphics.FromImage(bg)) {
            Sky(g); Wordmark(g,shelf,army);
            Season(g,skyTheme/3);
        }
        return bg;
    }
    protected override void OnPaint(PaintEventArgs e) {
        base.OnPaint(e);
        var g=e.Graphics;
        if(scene!=null) g.DrawImageUnscaled(ArmyVisible?ArmySky():library!=null && library.Visible?libraryScene:scene,0,0);
        if(scene!=null && e.ClipRectangle.Left<Split)DrawPortrait(g);
        Fill(g,Edge,Split,0,1,BottomY);
        Fill(g,Edge,0,BottomY-1,ClientSize.Width,1);
        using(var pen=new Pen(H(0x473960)))g.DrawRectangle(pen,0,0,ClientSize.Width-1,ClientSize.Height-1);
    }
    protected override void WndProc(ref Message m) {
        base.WndProc(ref m);
        // Keep standard Windows drag and snap behaviour on the art and top margin.
        if(m.Msg==0x84 && m.Result==(IntPtr)1) {
            var p=PointToClient(new Point(unchecked((short)m.LParam.ToInt64()),unchecked((short)(m.LParam.ToInt64()>>16))));
            if((p.Y<35||p.X<Split&&p.Y<BottomY) && !CatAt(p)) m.Result=(IntPtr)2;
        }
    }
    // The local snapshot renderer must never take keyboard focus. Normal
    // launcher windows retain the standard Windows activation behaviour.
    protected override bool ShowWithoutActivation { get { return preview || base.ShowWithoutActivation; } }
    protected override CreateParams CreateParams {
        get { var p=base.CreateParams; p.Style|=0x20000; if(preview)p.ExStyle|=0x08000000; return p; }
    }
    protected override void Dispose(bool disposing) {
        if(disposing) {
            DisposeAtelier();
            if(brandArt!=null)brandArt.Dispose();
            if(gameBadge!=null && gameBadge.Image!=null)gameBadge.Image.Dispose();
            if(gameIcon!=null)gameIcon.Dispose();
            if(launcherIcon!=null)launcherIcon.Dispose();
        }
        if(disposing) { if(scene!=null) scene.Dispose(); if(libraryScene!=null) libraryScene.Dispose(); tips.Dispose(); }
        base.Dispose(disposing);
    }

    Key Btn(Control parent,string caption,int x,int y,int w,int h,Color background,Action onClick,string glyph=null) {
        // All of our modal forms build their buttons here. File pickers and
        // other system windows never participate in the launcher cursor theme.
        if(parent is Form && parent!=this)WatchCursor(parent);
        var b=new Key { Text=caption,Glyph=glyph,Bounds=new Rectangle(x,y,w,h),BackColor=background,
            ForeColor=background==Ice||background==Gold?Ink:Pale,
            Cursor=glyph=="exit"||glyph=="min"?Cursors.Default:Cursors.Hand,UseMnemonic=false,
            Font=new Font("Segoe UI",15,FontStyle.Bold,GraphicsUnit.Pixel) };
        b.Click+=delegate {onClick();};
        parent.Controls.Add(b);return b;
    }
    void Chrome(int x, string glyph, string tip, Action act) {
        var b=Btn(this,"",x,1,42,36,Ink,act,glyph);
        b.Caption=true;b.TabStop=false;b.AccessibleName=tip;tips.SetToolTip(b,tip);
    }
    Key Tool(string name, string glyph, int x, int w,Action action) {
        var b=Btn(toolsBar,name,x,11,w,42,Footer,action,glyph);
        b.Font=new Font("Segoe UI Semibold",15,GraphicsUnit.Pixel);
        b.Utility=true;return b;
    }
    Tab NetworkOption(string name, int x, int width, string glyph) {
        var b=new Tab { Text=name,Glyph=glyph,Cursor=Cursors.Hand,Bounds=new Rectangle(x,0,width,45),
            BackColor=Ink, ForeColor=Pale,Font=new Font("Segoe UI Semibold",15,GraphicsUnit.Pixel) };
        netPane.Controls.Add(b);return b;
    }
    ComboBox Choice(Control parent,string label,int y,int offset,params string[] items){
        var name=TextAt(parent,label,0,y,offset-6,40,15,Muted,true);
        name.TextAlign=ContentAlignment.MiddleLeft;
        var combo=new ChoiceBox { Bounds=new Rectangle(offset,y,AreaW-offset,40), BackColor=PanelColor,
            ForeColor=Pale, DrawMode=DrawMode.OwnerDrawFixed, ItemHeight=32, MaxDropDownItems=9,
            Cursor=Cursors.Hand,DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,
            AccessibleName=label,Font=new Font("Segoe UI Semibold",15,GraphicsUnit.Pixel) };
        combo.Devices=Object.ReferenceEquals(items,PadModes);
        combo.Items.AddRange(items);combo.SelectedIndex=0;
        parent.Controls.Add(combo);return combo;
    }

    Key settingsButton, localPlay, levelEntry, levelBack, firstLevel, virtualEntry, roomBack;
    Panel options, videoPage, controlPage, levels;
    Rectangle levelClickArea;
    int levelClickAt;
    Tab videoTab,inputTab,padTab;
    Panel padPage;
    PadSlider leftZone,rightZone,rumblePercent;
    CheckBox padVibration,padXbox;
    Key padTest;
    Label padHint;
    readonly XboxPulse xboxPulse=new XboxPulse();
    ComboBox resolution,windowMode,vsync,frameMeter,keyPlayer,lang,optButtons,optPreset;
    CheckBox checkFlashes;
    bool probeNext;
    PadSlider volume;
    Label volumeValue,profileHint,lightResolution,levelProfile;
    GameOptions.Values editing;
    static readonly string[] ProfileKeys={"smooth","light"};
    static readonly string[] ProfileNames={"Мощный ПК  ·  цель 60 FPS","Слабый ПК  ·  цель 60 FPS"};
    const string ProfileTip="Мощный ПК использует выбранное разрешение (по умолчанию 1440p).\nСлабый ПК запускает игру в 1080p, сохраняя ваш выбор разрешения.\nЧастота кадров зависит от сцены и мощности ПК.";
    static readonly string[] PadModes={"Авто  ·  по устройству","Xbox","PlayStation","Nintendo Switch","Клавиатура и мышь"};
    static readonly int[] Heights={1440,1620,1800,2160,0};
    static readonly int[] Languages={10,1,0,2,3,4,5,14,9,7,6,11,12,13,8};
    // A real percentage for file operations and an indeterminate strip for other work.
    sealed class TransferMeter : Control {
        int percent;
        internal bool Pending;
        internal int Value {
            get{return percent;}
            set{percent=Math.Max(0,Math.Min(100,value));Invalidate();}
        }
        internal TransferMeter(){
            AccessibleRole=AccessibleRole.ProgressBar;
            TabStop=false;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            Fill(g,PanelColor,0,0,Width,Height);
            if(Pending){
                int phase=(Environment.TickCount & 0x7fffffff)/28%72;
                for(int x=phase-72;x<Width;x+=72)Fill(g,Lilac,x,0,36,Height);
                return;
            }
            int n=Width*percent/100;
            if(n>0)Fill(g,Ice,0,0,n,Height);
            if(n>=4)Fill(g,Gold,n-4,0,4,Height);
        }
    }

    // One skin for launcher-owned dialogs. OS file pickers keep their native UI.
    [DllImport("uxtheme.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SetWindowTheme(IntPtr hwnd,string app,string id);
    static void ThemeScroll(Control c){
        if(!SystemInformation.HighContrast)SetWindowTheme(c.Handle,"DarkMode_Explorer",null);
    }
    static void PaintDialogTrim(object sender,PaintEventArgs e){
        int w=((Form)sender).ClientSize.Width;
        var g=e.Graphics;
        Fill(g,Edge,1,1,w-2,1);
        Fill(g,Lilac,23,1,34,2);Fill(g,Ice,60,1,12,2);Fill(g,Gold,75,1,4,2);
    }
    void ThemeTips(){
        tips.OwnerDraw=true;
        tips.BackColor=PanelColor;tips.ForeColor=Pale;
        tips.Popup+=delegate(object sender,PopupEventArgs e){
            string text=tips.GetToolTip(e.AssociatedControl);
            if(String.IsNullOrEmpty(text))return;
            var size=TextRenderer.MeasureText(text,Font,new Size(368,1200),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
            e.ToolTipSize=new Size(size.Width+28,size.Height+20);
        };
        tips.Draw+=delegate(object sender,DrawToolTipEventArgs e){
            var b=e.Bounds;
            Fill(e.Graphics,PanelColor,0,0,b.Width,b.Height);
            using(var line=new Pen(Edge))e.Graphics.DrawRectangle(line,0,0,b.Width-1,b.Height-1);
            Fill(e.Graphics,Lilac,0,1,3,b.Height-2);
            TextRenderer.DrawText(e.Graphics,e.ToolTipText,Font,new Rectangle(14,9,b.Width-24,b.Height-16),
                Pale,TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
        };
    }

    sealed class AtelierPrompt : Form {
        internal static DialogResult Ask(string message,string caption=Brand,MessageBoxButtons buttons=MessageBoxButtons.OK,
                MessageBoxIcon icon=MessageBoxIcon.None,MessageBoxDefaultButton initial=MessageBoxDefaultButton.Button1){
            return Ask(null,message,caption,buttons,icon,initial);
        }
        internal static DialogResult Ask(IWin32Window owner,string message,string caption=Brand,MessageBoxButtons buttons=MessageBoxButtons.OK,
                MessageBoxIcon icon=MessageBoxIcon.None,MessageBoxDefaultButton initial=MessageBoxDefaultButton.Button1){
            using(var pane=new AtelierPrompt(message,caption,buttons,icon,initial)){
                var parent=owner as Form;
                while(parent!=null && !(parent is OrbitalsPC))parent=parent.Owner;
                if(parent!=null)((OrbitalsPC)parent).WatchCursor(pane);
                if(owner!=null)return pane.ShowDialog(owner);
                pane.StartPosition=FormStartPosition.CenterScreen;
                pane.ShowInTaskbar=true;
                return pane.ShowDialog();
            }
        }
        static string ConfirmText(string caption,string message){
            if(caption.StartsWith("Удаление") || caption.StartsWith("Подтверждение удаления"))return "Удалить";
            if(caption.StartsWith("Восстановление"))return "Восстановить";
            if(caption=="Автотест FPS")return "Начать тест";
            if(caption=="Журнал готов")return "Открыть папку";
            if(message.StartsWith("Остановить подготовку"))return "Остановить";
            if(message.Contains("Открыть официальный установщик"))return "Открыть";
            return "Да";
        }
        Key ActionKey(string label,int x,int y,int w,Color color,DialogResult result){
            var key=new Key {Text=label,Bounds=new Rectangle(x,y,w,44),BackColor=color,ForeColor=color==Ice?Ink:Pale,
                Font=new Font("Segoe UI",15,FontStyle.Bold,GraphicsUnit.Pixel),UseMnemonic=false,
                Cursor=Cursors.Hand,DialogResult=result};
            Controls.Add(key);
            return key;
        }
        internal AtelierPrompt(string message,string caption,MessageBoxButtons buttons,MessageBoxIcon icon,MessageBoxDefaultButton initial){
            bool ask=buttons==MessageBoxButtons.YesNo;
            if(!ask && buttons!=MessageBoxButtons.OK)throw new ArgumentOutOfRangeException("buttons");
            Text=caption;AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;DoubleBuffered=true;
            BackColor=Ink;ForeColor=Pale;Font=new Font("Segoe UI",16,GraphicsUnit.Pixel);
            const int w=560;
            var title=new Label{Text=caption,UseMnemonic=false,Font=new Font("Segoe UI",21,FontStyle.Bold,GraphicsUnit.Pixel),
                TextAlign=ContentAlignment.MiddleLeft,Bounds=new Rectangle(78,8,w-142,66),ForeColor=Pale};
            Controls.Add(title);
            var body=new TextBox{Multiline=true,ReadOnly=true,TabStop=false,WordWrap=true,BorderStyle=BorderStyle.None,
                ScrollBars=ScrollBars.None,BackColor=Ink,ForeColor=Pale,Font=Font,AccessibleName=caption,
                Text=(message??"").Replace("\r\n","\n").Replace("\n","\r\n"),Bounds=new Rectangle(28,85,w-56,340)};
            Controls.Add(body);
            // Use the edit control's actual line breaks including long paths with no spaces.
            body.CreateControl();
            int rows=body.GetLineFromCharIndex(body.TextLength)+1;
            int lines=Math.Min(16,Math.Max(2,rows));
            body.Height=lines*body.Font.Height+8;
            if(rows>lines){body.ScrollBars=ScrollBars.Vertical;body.TabStop=true;}
            int y=body.Bottom+30;
            ClientSize=new Size(w,y+62);
            var close=ActionKey("",w-54,12,42,Ink,ask?DialogResult.No:DialogResult.OK);
            close.Caption=true;close.Height=36;close.Glyph="exit";close.TabStop=false;close.Cursor=Cursors.Default;close.AccessibleName="Закрыть";
            Key yes=ActionKey(ask?ConfirmText(caption,message):"Понятно",w-222,y,194,Ice,ask?DialogResult.Yes:DialogResult.OK);
            Key no=ask?ActionKey("Нет",w-390,y,156,PanelColor,DialogResult.No):yes;
            CancelButton=no;AcceptButton=initial==MessageBoxDefaultButton.Button2?no:yes;
            ActiveControl=(Control)AcceptButton;
            Paint+=delegate(object sender,PaintEventArgs e){
                var g=e.Graphics;
                Fill(g,Footer,1,y-14,w-2,75);Fill(g,Edge,1,y-14,w-2,1);
                using(var line=new Pen(Edge))g.DrawRectangle(line,0,0,w-1,Height-1);
                Tile(g,PanelColor,28,21,40,40,5);
                Mark(g,icon==MessageBoxIcon.Warning?"shaders":ask?"guide":"done",48,41,icon==MessageBoxIcon.Warning?Gold:Lilac);
            };
        }
    }

    void BuildScreen() {
        Text=Brand+"  ·  Orbitals";
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleMode=AutoScaleMode.None;
        ClientSize=new Size(936,582);
        Font=new Font("Segoe UI",15,GraphicsUnit.Pixel);
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=FormBorderStyle.None;
        MaximizeBox=false;
        BackColor=Ink;DoubleBuffered=true;
        ThemeTips();
        LoadAtelier();
        scene=Scene();
        Chrome(850,"min","Свернуть",()=>WindowState=FormWindowState.Minimized);
        Chrome(892,"exit","Закрыть",Close);
        title=TextAt(this,"",AreaX-3,40,AreaW,46,29,Pale,true);
        title.Font=new Font("Segoe UI Semibold",30,GraphicsUnit.Pixel);
        settingsButton=Btn(this,"Настройки",AreaX+AreaW-148,41,148,42,PanelColor,OpenOptions,"gear");
        settingsButton.BringToFront();
        home=new Panel { Bounds=new Rectangle(AreaX,100,AreaW,405), BackColor=Ink };
        Controls.Add(home);
        netPane=new Panel{Bounds=home.ClientRectangle,BackColor=Ink};
        home.Controls.Add(netPane);
        roomNet=NetworkOption("Комната",0,110,"room");
        roomNet.Visible=false;
        online=NetworkOption("Два кода",0,156,"web");
        directNet=NetworkOption("По IP",166,126,"direct");
        localNet=NetworkOption("LAN / VPN",302,154,"lan");
        roomNet.Checked=true;
        foreach(var mode in new[]{roomNet,online,directNet,localNet})
            mode.CheckedChanged+=delegate { if(mode.Checked){LayoutRoomActions();HomeHint();} };
        hint=TextAt(this,"",AreaX-2,159,AreaW+4,53,15,Muted);
        hint.BringToFront();
        Btn(netPane,"Создать комнату",0,117,222,55,Ice,()=>Run(localNet.Checked?"host":"web-host"),"host");
        Btn(netPane,"Присоединиться",234,117,222,55,PanelColor,()=>Run(localNet.Checked?"join":"web-join"),"join");
        localPlay=Btn(netPane,"К игре",0,186,AreaW,51,PanelColor,Home,"back");
        levelEntry=Btn(netPane,"Тест уровней",234,186,222,51,PanelColor,OpenLevels,"levels");
        levelEntry.Visible=false;
        roomBack=Btn(netPane,"Назад",0,186,222,51,PanelColor,NetworkPage,"back");
        virtualEntry=Btn(netPane,"Виртуальная LAN",234,186,222,51,PanelColor,OpenVirtualLan,"lan");
        tips.SetToolTip(virtualEntry,"Для двух ПК с Wintun. Перед запуском выберите роль.");
        LayoutRoomActions();
        // The second click of a double-click can hit a row on the new page.
        levelEntry.MouseDown+=delegate(object sender,MouseEventArgs e) {
            if(e.Button!=MouseButtons.Left) return;
            var p=levelEntry.PointToScreen(e.Location);
            var size=SystemInformation.DoubleClickSize;
            levelClickArea=new Rectangle(p.X-size.Width/2,p.Y-size.Height/2,size.Width,size.Height);
            levelClickAt=Environment.TickCount;
        };
        netPane.Paint+=delegate(object sender,PaintEventArgs e){Fill(e.Graphics,Edge,0,258,AreaW,1);};
        preset=Choice(netPane,"Профиль",271,161,ProfileNames);
        profileHint=TextAt(netPane,"",0,317,AreaW,23,14,Muted);
        buttons=Choice(netPane,"Подсказки",350,161,PadModes);
        tips.SetToolTip(preset,ProfileTip);
        tips.SetToolTip(profileHint,ProfileTip);
        tips.SetToolTip(buttons,"Авто определяет тип контроллера через SDL. Если драйвер скрывает модель, выберите её вручную.");
        var saved=ReadSettings();
        buttons.SelectedIndex=Math.Max(0,Array.IndexOf(Layouts,saved.ButtonLayout));
        preset.SelectedIndex=ReadProfileIndex();
        preset.SelectedIndexChanged+=delegate{UpdateProfileHint();};
        preset.SelectionChangeCommitted+=delegate{RememberProfile();};
        UpdateProfileHint();
        busy=new Panel {Bounds=new Rectangle(AreaX,166,AreaW,339),BackColor=Ink};
        Controls.Add(busy);
        output=new TextBox { Multiline=true,ReadOnly=true,BackColor=PanelColor,ForeColor=Pale,
            BorderStyle=BorderStyle.None,ScrollBars=ScrollBars.Vertical,WordWrap=true,
            Bounds=new Rectangle(10,9,AreaW-19,141),Font=new Font("Segoe UI",14,GraphicsUnit.Pixel) };
        busy.Controls.Add(output);
        output.AccessibleName="Журнал текущей операции";
        busy.Paint+=delegate(object sender,PaintEventArgs e){
            var g=e.Graphics;
            Tile(g,PanelColor,0,0,AreaW,output.Height>150?262:160,6);
            if(output.Visible && output.Top>30){
                Mark(g,"guide",25,22,Lilac);
                string name=action=="install"?"Журнал установки":action=="prepare"?"Журнал шейдеров":
                    action=="fps"?"Замеры FPS":roomDetails?"Журнал комнаты":
                    action=="check" || action=="repair" || action=="backup" || action=="restore"?"Журнал операции":"Журнал сеанса";
                TextRenderer.DrawText(g,name,Font,new Rectangle(46,5,270,33),Pale,Mid);
                TextRenderer.DrawText(g,"Ctrl+Shift+C",output.Font,new Rectangle(310,5,130,33),Muted,Mid|TextFormatFlags.Right);
                Fill(g,Edge,14,42,AreaW-28,1);
            }
        };
        bar=new TransferMeter {Bounds=new Rectangle(0,163,AreaW,4),Pending=true,AccessibleName="Выполняется операция"};
        busy.Controls.Add(bar);
        pair=TextAt(busy,"",0,180,136,51,33,Gold,true);
        request=TextAt(busy,"",144,181,AreaW-144,53,14,Muted);
        answer=new TextBox {Bounds=new Rectangle(1,240,AreaW-2,31),MaxLength=8192,
            Font=new Font("Segoe UI",17,GraphicsUnit.Pixel),BackColor=PanelColor,ForeColor=Pale,
            BorderStyle=BorderStyle.FixedSingle,AccessibleName="Код приглашения или адрес напарника"};
        busy.Controls.Add(answer);
        copy=Btn(busy,"Копировать",0,181,168,42,Gold,delegate {
            try {
                if(!String.IsNullOrEmpty(shareCode)) {Clipboard.SetText(shareCode); copy.Text="Скопировано";}
            } catch(Exception) {Line("Буфер обмена занят. Повторите копирование.");}
        });
        submit=Btn(busy,"",0,283,248,45,Ice,Send);
        cancel=Btn(busy,"Отмена",260,283,196,45,PanelColor,CancelOperation);
        back=Btn(busy,"В меню",260,283,196,45,Ice,BackFromWork);
        roomFallback=Btn(busy,"Перейти в комнату",0,283,248,45,Gold,OpenRoomFallback,"room");
        roomFallback.Visible=false;
        toolsBar=new Panel {Bounds=new Rectangle(1,BottomY,934,63),BackColor=Footer};
        Controls.Add(toolsBar);
        Tool("Отчёт FPS","fps",13,160,()=>Run("fps"));
        Tool("Шейдеры","shaders",184,152,()=>Run("prepare"));
        Tool("Сервис","folder",349,167,ShowService);
        Btn(toolsBar,"Справка  ·  F1",526,11,166,42,PanelColor,OpenGuide,"guide");
        Tool("Библиотека","back",700,222,Library);
        footer=TextAt(this,GameCredits,1,BottomY,934,63,14,Muted);
        footer.TextAlign=ContentAlignment.MiddleCenter;
        footer.BackColor=Footer;
        toolsBar.Visible=home.Visible=busy.Visible=false;
        BuildOptions();
        BuildLevels();
        BuildService();
        telemetry=TextAt(busy,"",0,187,AreaW,70,15,Blush,true);
        telemetry.Visible=false;
        BuildSetupProgress();
        BuildPerformanceReport();
        BuildLibrary();
        BuildHub();
        BuildRoomScreens();
        BuildReportTools();
    }
    void SetLevelEntry(bool available) {
        localPlay.Width=available?222:AreaW;
        levelEntry.Visible=available;
        LayoutRoomActions();
    }
    void LayoutRoomActions() {
        // Keep localPlay.Width as the existing level availability signal for the hub.
        bool compact=localPlay.Width<AreaW;
        localPlay.Visible=false;
        roomBack.Visible=virtualEntry.Visible=true;
        roomBack.Width=compact?104:222;
        virtualEntry.SetBounds(compact?114:234,186,compact?180:222,51);
        levelEntry.SetBounds(compact?304:234,186,compact?152:222,51);
    }
    void BuildLevels() {
        levelBack=Btn(this,"Назад",AreaX+AreaW-148,41,148,42,PanelColor,CloseLevels,"back");
        levelBack.Visible=false;
        levelBack.BringToFront();
        tips.SetToolTip(levelBack,"Вернуться в меню (Esc)");
        levels=new Panel {Bounds=new Rectangle(AreaX,100,AreaW,405),BackColor=Ink,Visible=false};
        Controls.Add(levels);
        TextAt(levels,"Каждый запуск создаёт копию сохранения для двух игроков. Основной прогресс останется без изменений.",
            0,0,AreaW,50,15,Muted);
        for(int i=0;i<LevelKeys.Length;i++) {
            string key=LevelKeys[i];
            var row=Btn(levels,LevelNames[i],0,55+48*i,AreaW,41,PanelColor,delegate {
                if(levelClickArea.Contains(MousePosition) &&
                   unchecked((uint)(Environment.TickCount-levelClickAt))<(uint)SystemInformation.DoubleClickTime) return;
                Run("level",key);
            });
            row.LevelNumber=i+1;
            if(i==0) firstLevel=row;
        }
        levelProfile=TextAt(levels,"",0,345,AreaW,21,14,Blush,true);
        Btn(levels,"Автотест · 6 сцен",0,368,222,37,Ice,StartSeries);
        Btn(levels,"Результаты",234,368,222,37,PanelColor,delegate{
            if(Directory.Exists(SeriesDir))Open(SeriesDir);
            else AtelierPrompt.Ask(this,"Здесь появятся отчёты после первого автотеста.");
        });
    }
    void OpenLevels() {
        if(working || levels.Visible) return;
        if(!preview && !HasLevelTests()) {Home();return;}
        home.Visible=busy.Visible=options.Visible=hint.Visible=settingsButton.Visible=toolsBar.Visible=false;
        title.Width=292;
        title.Text="Тест уровней";
        levelProfile.Text=ProfileNames[preset.SelectedIndex];
        levels.Visible=levelBack.Visible=footer.Visible=true;
        AcceptButton=null;
        firstLevel.Select();
        Invalidate();
    }
    void CloseLevels() {
        if(working || !levels.Visible) return;
        Home();
        if(levelEntry.Visible) levelEntry.Select();
    }
    static string FrameFile { get { return Path.Combine(Tools,"frame-mode.txt"); } }
    void UpdateProfileHint() {
        profileHint.Text=preset.SelectedIndex==1
            ? "1080p на время игры. Сохранённое разрешение не изменится."
            : "Выбранное разрешение экрана. По умолчанию 1440p.";
    }
    static int ReadProfileIndex() {
        // Older numeric modes do not represent hardware tiers.
        try {
            if(File.Exists(FrameFile)){
                int i=Array.IndexOf(ProfileKeys,File.ReadAllText(FrameFile).Trim());
                if(i>=0)return i;
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return Detect();
    }
    static GameOptions.Values ReadSettings() {
        try {return GameOptions.Load(Game);}
        catch(Exception) {return new GameOptions.Values();}
    }
    void ShowProfileResolution() {
        bool light=optPreset.SelectedIndex==1;
        resolution.Visible=!light;
        lightResolution.Visible=light;
    }
    void OptionNote(Control page,int top,int height,string glyph,string label,string note) {
        var card=new Panel{Bounds=new Rectangle(0,top,AreaW,height),BackColor=Footer};
        page.Controls.Add(card);
        card.Paint+=delegate(object sender,PaintEventArgs e) {
            var g=e.Graphics;g.Clear(Ink);Tile(g,Footer,0,0,card.Width,card.Height,6);
            Mark(g,glyph,27,25,Lilac);
        };
        TextAt(card,label,48,11,AreaW-62,26,16,Pale,true).BackColor=Footer;
        TextAt(card,note,16,43,AreaW-32,height-48,15,Muted).BackColor=Footer;
    }
    void BuildOptions() {
        options=new Panel {Bounds=new Rectangle(AreaX,98,AreaW,404),BackColor=Ink,Visible=false};
        Controls.Add(options);
        videoTab=OptionTab("Экран",0,75);
        inputTab=OptionTab("Управление",81,114);
        padTab=OptionTab("Геймпад",201,90);
        soundTab=OptionTab("Звук",297,63);
        systemTab=OptionTab("Система",366,90);
        videoPage=new Panel {Bounds=new Rectangle(0,57,AreaW,276),BackColor=Ink};
        controlPage=new Panel {Bounds=videoPage.Bounds,BackColor=Ink,Visible=false};
        options.Controls.Add(videoPage);options.Controls.Add(controlPage);
        soundPage=new Panel {Bounds=videoPage.Bounds,BackColor=Ink,Visible=false};
        systemPage=new Panel {Bounds=videoPage.Bounds,BackColor=Ink,Visible=false};
        options.Controls.Add(soundPage);options.Controls.Add(systemPage);
        BuildPadOptions();
        const int col=175;
        optPreset=Choice(videoPage,"Профиль",0,col,ProfileNames);
        resolution=Choice(videoPage,"Разрешение",48,col,"2560 × 1440  ·  QHD","2880 × 1620","3200 × 1800","3840 × 2160  ·  4K","1920 × 1080  ·  Full HD");
        lightResolution=TextAt(videoPage,"1080p  ·  только на время игры",col,48,AreaW-col,40,15,Blush,true);
        lightResolution.TextAlign=ContentAlignment.MiddleLeft;
        tips.SetToolTip(optPreset,ProfileTip);
        tips.SetToolTip(lightResolution,ProfileTip);
        optPreset.SelectedIndexChanged+=delegate{ShowProfileResolution();};
        ShowProfileResolution();
        windowMode=Choice(videoPage,"Режим окна",96,col,"На весь экран","В окне");
        vsync=Choice(videoPage,"Верт. синхронизация",144,col,"По профилю","Выключена","Включена");
        frameMeter=Choice(videoPage,"Счётчик FPS",192,col,"Скрыть","Слева вверху","Справа вверху","Слева внизу","Справа внизу");
        checkFlashes=new ThemeCheck { Text="Проверить мерцание и ввод при запуске",
            Bounds=new Rectangle(4,239,445,33), ForeColor=Muted,BackColor=Ink,
            Cursor=Cursors.Hand,FlatStyle=FlatStyle.Flat };
        tips.SetToolTip(checkFlashes,"На один запуск измеряет яркость и интервалы опроса ввода. Результат в «Отчёте FPS» → «Подробности». Возможна небольшая нагрузка на GPU.");
        videoPage.Controls.Add(checkFlashes);
        BuildDesktopOptions(col);
        lang=Choice(systemPage,"Язык игры",0,col,"Русский","English","日本語","Français","Deutsch","Italiano","Español","Español (Latinoamérica)","Português","한국어","简体中文","繁體中文","English (UK)","Français (Canada)","Nederlands");
        atmosphereCheck=new ThemeCheck {Text="Атмосфера ателье",Bounds=new Rectangle(3,62,440,40),ForeColor=Pale,BackColor=Ink,Cursor=Cursors.Hand,FlatStyle=FlatStyle.Flat};
        systemPage.Controls.Add(atmosphereCheck);
        OptionNote(systemPage,125,133,"shaders","Магия ателье",
            "Нажмите на небо, чтобы зажечь созвездие. Нажмите на кота, чтобы он замурчал. Во время игры эффекты приостанавливаются.");
        TextAt(soundPage,"Громкость игры",0,10,164,30,15,Muted,true).TextAlign=ContentAlignment.MiddleLeft;
        volume=new PadSlider(100,1,5) {Bounds=new Rectangle(166,9,228,33),AccessibleName="Громкость"};
        soundPage.Controls.Add(volume);
        volumeValue=TextAt(soundPage,"",396,10,60,30,15,Pale,true);
        var mute=Btn(soundPage,"Без звука",0,66,AreaW,45,PanelColor,ToggleGameMute,"sound");
        volume.ValueChanged+=delegate{mute.Text=volume.Value==0?"Вернуть звук":"Без звука";};
        soundPage.VisibleChanged+=delegate{if(soundPage.Visible)mute.Text=volume.Value==0?"Вернуть звук":"Без звука";};
        OptionNote(soundPage,134,124,"gear","Звук в игре",
            "Меняется только громкость Orbitals. Чтобы отключить звуки ателье вместе с эффектами, откройте «Система» и снимите флажок «Атмосфера ателье».");
        volumeValue.TextAlign=ContentAlignment.MiddleRight;
        volume.ValueChanged+=delegate{volumeValue.Text=volume.Value+" %";};
        videoTab.CheckedChanged+=delegate{videoPage.Visible=videoTab.Checked;};
        inputTab.CheckedChanged+=delegate{controlPage.Visible=inputTab.Checked;};
        soundTab.CheckedChanged+=delegate{soundPage.Visible=soundTab.Checked;};
        systemTab.CheckedChanged+=delegate{systemPage.Visible=systemTab.Checked;};
        videoTab.Checked=true;
        Btn(options,"Отмена",0,346,180,47,PanelColor,Home);
        Btn(options,"Сохранить",192,346,264,47,Ice,SaveOptions);
    }
    // Native TrackBar invalidates its own thumb rectangle. With a custom thumb
    // this leaves trails and gives the pointer a different range from the paint.
    sealed class PadSlider : Control {
        internal readonly int Minimum,Maximum,SmallChange,LargeChange;
        int current,grabOffset,wheel;
        bool dragging;
        internal event EventHandler ValueChanged;
        internal PadSlider(int maximum,int step,int pageStep,int minimum=0) {
            if(maximum<=minimum || step<=0 || pageStep<=0)throw new ArgumentOutOfRangeException();
            Minimum=current=minimum; Maximum=maximum; SmallChange=step; LargeChange=pageStep;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.Opaque|
                     ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
            TabStop=true;BackColor=Ink;Cursor=Cursors.Hand;
            AccessibleRole=AccessibleRole.Slider;
        }
        internal int Value {
            get{return current;}
            set{
                int next=Math.Max(Minimum,Math.Min(Maximum,value));
                if(current==next)return;
                current=next;
                Invalidate();
                if(ValueChanged!=null)ValueChanged(this,EventArgs.Empty);
                if(IsHandleCreated)AccessibilityNotifyClients(AccessibleEvents.ValueChange,-1);
            }
        }
        sealed class SliderInfo : ControlAccessibleObject {
            readonly PadSlider owner;
            internal SliderInfo(PadSlider slider):base(slider){owner=slider;}
            public override string Value {
                get{return owner.Value+" %";}
                set{int n;if(owner.Enabled && value!=null && int.TryParse(value.TrimEnd(' ','%'),out n))owner.Value=n;}
            }
        }
        protected override AccessibleObject CreateAccessibilityInstance(){return new SliderInfo(this);}
        // Both directions use client pixels. The window can be scaled by
        // Windows, so do not apply the monitor's DPI a second time.
        int Px(int units){return Math.Max(1,(units*ClientSize.Height+17)/34);}
        int Inset {get{return Math.Min(Px(11),ClientSize.Width/2);}}
        int Travel {get{return Math.Max(1,ClientSize.Width-2*Inset);}}
        int Range {get{return Maximum-Minimum;}}
        int Thumb {get{return Inset+(Travel*(Value-Minimum)+Range/2)/Range;}}
        void SetFromMouse(int x) {
            int position=Math.Max(0,Math.Min(Travel,x-grabOffset-Inset));
            Value=Minimum+(position*Range+Travel/2)/Travel;
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            g.Clear(BackColor);
            int y=ClientSize.Height/2,x=Thumb,half=Px(6),tall=Px(9),edge=Inset-half,h=Px(3);
            if(edge>=0 && ClientSize.Width>2*Inset) {
                Tile(g,Edge,edge,y-h,ClientSize.Width-2*edge,2*h,Px(2));
                if(Value>Minimum)Tile(g,Enabled?Lilac:InactiveLine,edge,y-h,x-edge,2*h,Px(2));
                Tile(g,Enabled?(Focused?Gold:Ice):InactiveInk,x-half,y-tall,2*half,2*tall,h);
                if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(1,1,Width-2,Height-2),Pale,Ink);
            }
            base.OnPaint(e);
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if(e.Button!=MouseButtons.Left || !Enabled || !Visible)return;
            Focus();
            grabOffset=Math.Abs(e.X-Thumb)<=Px(6)?e.X-Thumb:0;
            Capture=true;dragging=Capture;
            if(dragging)SetFromMouse(e.X);
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            if(dragging && Capture)SetFromMouse(e.X);
            base.OnMouseMove(e);
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            if(e.Button==MouseButtons.Left && dragging){SetFromMouse(e.X);StopDrag();}
            base.OnMouseUp(e);
        }
        void StopDrag(){dragging=false;wheel=0;if(Capture)Capture=false;}
        protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture)dragging=false;base.OnMouseCaptureChanged(e);}
        protected override void OnVisibleChanged(EventArgs e){if(!Visible)StopDrag();base.OnVisibleChanged(e);}
        protected override void OnEnabledChanged(EventArgs e){if(!Enabled)StopDrag();base.OnEnabledChanged(e);Invalidate();}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){StopDrag();base.OnLostFocus(e);Invalidate();}
        protected override bool IsInputKey(Keys key) {
            return key==Keys.Left || key==Keys.Right || key==Keys.Up || key==Keys.Down ||
                   key==Keys.Home || key==Keys.End || key==Keys.PageUp || key==Keys.PageDown || base.IsInputKey(key);
        }
        protected override void OnKeyDown(KeyEventArgs e) {
            base.OnKeyDown(e);
            if(e.Handled || !Enabled || !Visible)return;
            switch(e.KeyData){
                case Keys.Left:case Keys.Down:Value-=SmallChange;break;
                case Keys.Right:case Keys.Up:Value+=SmallChange;break;
                case Keys.PageDown:Value-=LargeChange;break;
                case Keys.PageUp:Value+=LargeChange;break;
                case Keys.Home:Value=Minimum;break;
                case Keys.End:Value=Maximum;break;
                default:return;
            }
            e.Handled=e.SuppressKeyPress=true;
        }
        protected override void OnMouseWheel(MouseEventArgs e) {
            if(Enabled && Focused) {
                int unit=SystemInformation.MouseWheelScrollDelta;
                wheel+=e.Delta;
                Value+=SmallChange*(wheel/unit);
                wheel%=unit;
                var handled=e as HandledMouseEventArgs;
                if(handled!=null)handled.Handled=true;
            }
            base.OnMouseWheel(e);
        }
    }
    PadSlider PadPercent(string caption,int y,int maximum,int step) {
        var slider=new PadSlider(maximum,step,step) {Bounds=new Rectangle(152,y,236,34),AccessibleName=caption};
        padPage.Controls.Add(slider);
        var percent=TextAt(padPage,"0 %",390,y,66,34,16,Pale,true);
        percent.TextAlign=ContentAlignment.MiddleRight;
        slider.ValueChanged+=delegate{percent.Text=slider.Value+" %";};
        return slider;
    }
    void BuildPadOptions() {
        padPage=new Panel {Bounds=videoPage.Bounds,BackColor=Ink,Visible=false};
        options.Controls.Add(padPage);
        padTab.CheckedChanged+=delegate{padPage.Visible=padTab.Checked;};
        TextAt(padPage,"Мёртвые зоны",0,0,144,24,16,Blush,true);
        TextAt(padPage,"При дрейфе стика увеличьте значение.",150,1,306,23,14,Muted);
        TextAt(padPage,"Левый стик",0,27,146,34,15,Pale,true).TextAlign=ContentAlignment.MiddleLeft;
        leftZone=PadPercent("Мёртвая зона левого стика",27,30,1);
        TextAt(padPage,"Правый стик",0,65,146,34,15,Pale,true).TextAlign=ContentAlignment.MiddleLeft;
        rightZone=PadPercent("Мёртвая зона правого стика",65,30,1);
        padVibration=new ThemeCheck {Text="Вибрация",Bounds=new Rectangle(3,110,147,34),ForeColor=Pale,BackColor=Ink};
        padPage.Controls.Add(padVibration);
        rumblePercent=PadPercent("Сила вибрации",110,100,5);
        padXbox=new ThemeCheck {Text="Только Xbox (XInput)",Bounds=new Rectangle(3,150,201,34),ForeColor=Pale,BackColor=Ink};
        padPage.Controls.Add(padXbox);
        TextAt(padPage,"Если Xbox не вибрирует в игре",208,150,248,34,14,Muted).TextAlign=ContentAlignment.MiddleLeft;
        tips.SetToolTip(padVibration,"Этот же переключатель доступен в игре по F1. При силе 0 % вибрации нет.");
        tips.SetToolTip(padXbox,"Игра будет видеть только контроллеры XInput. На навигацию по лаунчеру это не влияет.");
        padHint=TextAt(padPage,"",0,186,AreaW,30,14,Muted);
        padHint.TextAlign=ContentAlignment.MiddleLeft;
        padTest=Btn(padPage,"Вибрация",0,225,150,45,PanelColor,TestPadOptions,"offline");
        tips.SetToolTip(padTest,"Отправить геймпаду короткий импульс с выбранной силой.");
        Btn(padPage,"Стики  ·  F8",160,225,149,45,PanelColor,ShowAtelierPadTest);
        Btn(padPage,"Сбросить",319,225,137,45,PanelColor,delegate {LoadPadOptions(new GameOptions.Values());});
        padPage.Paint+=delegate(object sender,PaintEventArgs e){Fill(e.Graphics,Edge,0,104,AreaW,1);};
        padVibration.CheckedChanged+=delegate {RefreshPadOptions();};
        rumblePercent.ValueChanged+=delegate {RefreshPadOptions();};
        padXbox.CheckedChanged+=delegate {RefreshPadOptions();};
        padPage.VisibleChanged+=delegate {RefreshPadOptions();};
        Deactivate+=delegate{xboxPulse.Stop();};
        Disposed+=delegate{xboxPulse.Stop();};
    }
    void LoadPadOptions(InputValues o) {
        leftZone.Value=o.LeftZone;
        rightZone.Value=o.RightZone;
        rumblePercent.Value=o.RumblePercent;
        padVibration.Checked=o.Vibration;
        padXbox.Checked=o.XboxOnly;
        RefreshPadOptions();
    }
    void RefreshPadOptions() {
        xboxPulse.Stop();
        rumblePercent.Enabled=padVibration.Checked;
        padTest.Enabled=padVibration.Checked && rumblePercent.Value>0;
        padHint.Text=!padVibration.Checked?"Вибрация выключена. Включите здесь или в игре по F1.":
            rumblePercent.Value==0?"При 0 % вибрация отключена. Увеличьте силу для проверки.":
            padXbox.Checked?"Для проверки оставьте подключённым один геймпад Xbox.":
            "F8  ·  Сравнить отклонение стиков до и после фильтра.";
    }
    void TestPadOptions() {
        if(!padPage.Visible || !padTest.Enabled || working || trackedGame!=null || preview || Form.ActiveForm!=this)return;
        padHint.Text=PulseAtStrength(padXbox.Checked,padVibration.Checked,rumblePercent.Value);
    }
    string PulseForInspector() {
        if(options.Visible)return PulseAtStrength(padXbox.Checked,padVibration.Checked,rumblePercent.Value);
        try {
            var values=GameOptions.Load(Game);
            return PulseAtStrength(values.XboxOnly,values.Vibration,values.RumblePercent);
        } catch(Exception){return "Проверьте настройки геймпада.";}
    }
    string PulseAtStrength(bool xbox,bool enabled,int strength) {
        if(working || trackedGame!=null || preview)return "Проверка недоступна.";
        if(!enabled || TestMotorLevel(strength)==0)return "Вибрация выключена.";
        try {
            if(xbox)return xboxPulse.Run(strength);
            if(atelierInput==null || atelierInput.Current==null)return "Подключите геймпад и нажмите кнопку.";
            return atelierInput.TestStrength(strength)?"SDL принял команду  ·  "+strength+" %":
                "Нет отклика. Для Xbox попробуйте XInput.";
        } catch(DllNotFoundException){return "На этом ПК нет XInput 1.4.";}
        catch(EntryPointNotFoundException){return "Версия XInput не поддерживается.";}
    }
    int lastAudibleVolume=75;
    void ToggleGameMute() {
        if(volume.Value==0)volume.Value=lastAudibleVolume;
        else {lastAudibleVolume=volume.Value;volume.Value=0;}
    }
    void OpenOptions() {
        if(working) return;
        try { editing=GameOptions.Load(Game); }
        catch(Exception ex){ AtelierPrompt.Ask(this,ex.Message,"Настройки");return; }
        home.Visible=busy.Visible=hint.Visible=settingsButton.Visible=false;
        options.Visible=true;toolsBar.Visible=false;footer.Visible=true;
        title.Width=251;title.Text="Настройки игры";
        var o=editing;
        resolution.SelectedIndex=Math.Max(0,Array.IndexOf(Heights,o.Resolution));
        windowMode.SelectedIndex=o.Fullscreen?0:1;
        optPreset.SelectedIndex=preset.SelectedIndex;
        checkFlashes.Checked=probeNext;
        atmosphereCheck.Checked=atmosphere;
        vsync.SelectedIndex=o.VSyncMode+1;
        frameMeter.SelectedIndex=o.FpsCounter?1+o.FpsCorner:0;
        LoadDesktopOptions(o,buttons.SelectedIndex);
        LoadPadOptions(o);
        lang.SelectedIndex=Math.Max(0,Array.IndexOf(Languages,o.Language));
        volume.Value=o.Volume; volumeValue.Text=o.Volume+" %";
        videoTab.Checked=true;
        ShowProfileAdvice();
        Invalidate();
    }
    void SaveOptions() {
        try {
            var o=editing;
            // The light profile's 1080p override exists only in the game process.
            if(optPreset.SelectedIndex!=1)o.Resolution=Heights[resolution.SelectedIndex];
            o.Fullscreen=windowMode.SelectedIndex==0;
            o.VSyncMode=vsync.SelectedIndex-1;
            o.FpsCounter=frameMeter.SelectedIndex!=0;
            if(o.FpsCounter)o.FpsCorner=frameMeter.SelectedIndex-1;
            ReadInputOptions(o);
            o.Language=Languages[lang.SelectedIndex];
            o.Volume=volume.Value;
            bool profileChanged=optPreset.SelectedIndex!=ReadProfileIndex();
            o.ResetFpsOverride=profileChanged;
            GameOptions.Save(Game,o);
            SetAtmosphere(atmosphereCheck.Checked);
            probeNext=checkFlashes.Checked;
            WriteProfile(optPreset.SelectedIndex);
            preset.SelectedIndex=optPreset.SelectedIndex;
            buttons.SelectedIndex=optButtons.SelectedIndex;
            Home();
        } catch(Exception ex){ AtelierPrompt.Ask(this,ex.Message,"Не удалось сохранить настройки"); }
    }
}

