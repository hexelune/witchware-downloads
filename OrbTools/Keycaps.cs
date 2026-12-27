// Original WitchWare prompts. No game images are embedded in this atlas.
// Two 1024x512 lobby sprites and 112 128x128 tiles, then two 512x256 glow strips, BGRA8.
// The table in the renderer binds each game to this shared physical layout.
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal static class Keycaps {
    const int Ink=0x211c22, Shell=0xffefe0, Shadow=0x928e8b, Dark=0x302d46, Light=0xfff2e3;
    static Color C(int rgb) { return Color.FromArgb(unchecked((int)0xff000000)|rgb); }
    static void Round(Graphics g,float x,float y,float w,float h,float r,int rgb,float border=0,int edge=Ink,int opacity=255) {
        using(var path=new GraphicsPath()){
            float d=2*r;
            path.AddArc(x,y,d,d,180,90); path.AddArc(x+w-d,y,d,d,270,90);
            path.AddArc(x+w-d,y+h-d,d,d,0,90); path.AddArc(x,y+h-d,d,d,90,90);
            path.CloseFigure();
            using(var color=new SolidBrush(Color.FromArgb(opacity,C(rgb))))g.FillPath(color,path);
            if(border>0)using(var pen=new Pen(C(edge),border))g.DrawPath(pen,path);
        }
    }
    static void Stroke(Graphics g,int rgb,int w,params PointF[] dots) {
        using(var p=new Pen(C(rgb),w)){
            p.StartCap=p.EndCap=LineCap.Round;p.LineJoin=LineJoin.Round;
            g.DrawLines(p,dots);
        }
    }
    static void Text(Graphics g,string s,float x,float y,int size,int rgb) {
        using(var family=new FontFamily("Arial"))
        using(var shape=new GraphicsPath())
        using(var brush=new SolidBrush(C(rgb))){
            shape.AddString(s,family,(int)FontStyle.Bold,size,PointF.Empty,StringFormat.GenericTypographic);
            var bb=shape.GetBounds();
            using(var translate=new Matrix()){
                translate.Translate(x-bb.Left-bb.Width/2,y-bb.Top-bb.Height/2);
                shape.Transform(translate);g.FillPath(brush,shape);
            }
        }
    }
    static void Arrow(Graphics g,float x,float y,int angle,float scale) {
        var t=g.Save();g.TranslateTransform(x,y);g.RotateTransform(angle);g.ScaleTransform(scale,scale);
        Stroke(g,Ink,10,new PointF(0,27),new PointF(0,-26));
        Stroke(g,Ink,10,new PointF(-24,-3),new PointF(0,-27),new PointF(24,-3));
        g.Restore(t);
    }
    static void Mouse(Graphics g,float x,float y,float scale,int mark,int accent) {
        var t=g.Save();g.TranslateTransform(x,y);g.ScaleTransform(scale,scale);g.TranslateTransform(-64,-64);
        Round(g,26,6,76,116,35,Shadow,6);
        Round(g,26,6,76,109,35,Shell,5);
        if(mark==28 || mark==29){
            bool right=mark==29;
            using(var path=new GraphicsPath()){
                path.AddArc(26,6,76,72,right?270:180,90);
                path.AddLine(right?102:64,42,right?102:64,58);
                path.AddLine(right?102:64,58,right?64:26,58);
                path.AddLine(right?64:26,58,right?64:26,right?6:42);
                path.CloseFigure();
                using(var b=new SolidBrush(C(Ink)))g.FillPath(b,path);
            }
            Stroke(g,Light,5,new PointF(right?83:45,30),new PointF(right?83:45,43));
            Stroke(g,Light,5,new PointF(right?77:39,38),new PointF(right?83:45,44),new PointF(right?89:51,38));
        }
        Stroke(g,Ink,5,new PointF(26,58),new PointF(102,58));
        Stroke(g,Ink,5,new PointF(64,7),new PointF(64,57));
        Round(g,57,20,14,27,6,accent,4);
        if(mark==30 || mark==31){
            bool horizontal=mark==30;
            Arrow(g,horizontal?51:64,horizontal?83:73,horizontal?-90:0,.35f);
            Arrow(g,horizontal?77:64,horizontal?83:95,horizontal?90:180,.35f);
        } else if(mark==0){
            Round(g,53,90,22,6,3,accent,2);
        }
        g.Restore(t);
    }
    static void Tile(Graphics g,int id) {
        bool wide=id==1 || id==10;
        int left=wide?5:12;
        Round(g,left,14,128-left*2,101,15,Shadow,6);
        Round(g,left,10,128-left*2,93,15,Light,6);
        if(id>=11 && id<=14)Arrow(g,64,56,(id-12)*90,1);
        else if(id==1){
            Text(g,"Space",64,47,32,Ink);
            Stroke(g,Ink,6,new PointF(33,69),new PointF(33,78),new PointF(95,78),new PointF(95,69));
        }else if(id==9){
            Stroke(g,Ink,10,new PointF(90,31),new PointF(90,63),new PointF(36,63));
            Stroke(g,Ink,10,new PointF(53,45),new PointF(35,63),new PointF(53,81));
        }else if(id==10){
            Stroke(g,Ink,7,new PointF(27,56),new PointF(47,32),new PointF(100,32),new PointF(100,80),new PointF(47,80),new PointF(27,56));
            Stroke(g,Ink,7,new PointF(61,46),new PointF(81,66));
            Stroke(g,Ink,7,new PointF(61,66),new PointF(81,46));
        }else{
            string s=id>=2&&id<=8?"ZCVQE13".Substring(id-2,1):id>=18&&id<=23?"AWDSFG".Substring(id-18,1):"X";
            Text(g,s,64,56,74,Ink);
        }
    }
    static void Physical(Graphics g,int key) {
        if(key==1 || key==2 || key==4 || key>=97&&key<=99){
            int mark=key==1?28:key==2?29:key==4?32:key==97?27:key==98?30:31;
            Mouse(g,64,64,1,mark,mark==32?Ink:Light);return;
        }
        if(key==8 || key==13 || key==32 || key>=37&&key<=40){
            Tile(g,key==8?10:key==13?9:key==32?1:key-26);return;
        }
        string s=key==5?"M4":key==6?"M5":key==9?"Tab":key==16?"Shift":key==17?"Ctrl":key==27?"Esc":
            (key>=48&&key<=57 || key>=65&&key<=90)?((char)key).ToString():"";
        if(s=="")return;
        int left=s.Length>1?5:12;
        Round(g,left,14,128-left*2,101,15,0x928e8b,6);
        Round(g,left,10,128-left*2,93,15,0xfff2e3,6);
        Text(g,s,64,56,s.Length==1?74:s.Length==2?51:s.Length==3?43:36,Ink);
    }
    static void Desk(Graphics g,int side,int pose,bool mask=false) {
        var t=g.Save(); g.TranslateTransform(256,256);
        g.RotateTransform(pose==0?-5:side*12);g.ScaleTransform(pose==0?.975f:.945f,pose==0?1:1.04f);
        g.TranslateTransform(-256,-256);
        int warm=side==1?0xf88168:0x72a3fb,cap=side==1?0xffbe86:0xa9d2fa;
        if(mask){
            // Exact pose and silhouette of our own devices, with a soft rim.
            // The lobby shader supplies the seat color and the pulse.
            for(int i=14;i>=0;i--){
                int alpha=i==0?255:Math.Min(120,(15-i)*(15-i)/2);
                float k=i+24;
                Round(g,17-k,141-k,337+2*k,237+2*k,25+k,0xffffff,0,Ink,alpha);
                var mouse=g.Save();
                g.TranslateTransform(428,277);g.RotateTransform(pose==0?13:-12);g.ScaleTransform(1.48f,1.52f);
                k*=.67f;
                Round(g,-38-k,-58-k,76+2*k,121+2*k,38+k,0xffffff,0,Ink,alpha);
                g.Restore(mouse);
            }
            g.Restore(t);return;
        }
        // A charcoal shell, slight depth, bright edge facing the light.
        Round(g,17,144,337,234,25,0x1d2126,8,0x10121a);
        Round(g,17,141,337,221,24,0x3c4041,6,0x151920);
        Round(g,23,145,325,206,21,0x484d50);
        Round(g,31,168,309,178,15,0x171b23,3,0x282e34);
        Stroke(g,0x889292,4,new PointF(35,149),new PointF(62,146),new PointF(126,146));
        Stroke(g,0x63696b,3,new PointF(37,355),new PointF(231,355));
        for(int r=0;r<4;r++){
            int y=176+41*r,x=39;
            int[] widths=r==0?new[]{36,36,36,36,36,36,43}:r==1?new[]{51,36,36,36,36,36,28}:
                r==2?new[]{60,36,36,36,36,36,19}:new[]{42,31,131,32,31};
            for(int j=0;j<widths.Length;j++){
                int w=widths[j];
                bool hot=(r==0&&j==2)||(r==1&&j>=1&&j<=3);
                Round(g,x,y,w,35,6,hot?warm:0x282b30);
                Round(g,x+1,y,w-2,30,5,hot?cap:0x45484b);
                Stroke(g,hot?0xffe6c6:0x67696a,2,new PointF(x+5,y+2),new PointF(x+w-6,y+2));
                if(hot)Arrow(g,x+w/2,y+15,r==0?0:(j==1?-90:j==2?180:90),.30f);
                else if(r==3&&j==2)Round(g,x+35,y+18,w-70,4,2,0xa4a09a);
                else if(w>=29)Round(g,x+6,y+7,7,3,1,0x979994);
                x+=w+5;
            }
        }
        for(int i=0;i<3;i++)Round(g,280+i*15,154,10,5,2,i==0?warm:0x282c30);
        g.TranslateTransform(428,277);g.RotateTransform(pose==0?13:-12);g.ScaleTransform(1.48f,1.52f);
        Round(g,-38,-58,76,121,35,0x212327,5,0x11151c);
        Round(g,-36,-58,72,112,34,0x424649,3,0x191c21);
        Stroke(g,0x676665,3,new PointF(-31,5),new PointF(-30,25),new PointF(-21,39));
        Stroke(g,0x272a31,4,new PointF(-34,-6),new PointF(0,0),new PointF(34,-6));
        Stroke(g,0x20232b,4,new PointF(0,-56),new PointF(0,0));
        Stroke(g,0x9ca5a3,3,new PointF(-27,-41),new PointF(-20,-49),new PointF(-9,-54));
        Round(g,-7,-43,14,28,6,0x171b21,2);
        Round(g,-4,-41,8,17,4,warm);
        Round(g,-9,30,18,4,2,warm);
        g.Restore(t);
    }
    static void Write(FileStream stream,Bitmap b){
        var pixels=b.LockBits(new Rectangle(0,0,b.Width,b.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{
            byte[] data=new byte[b.Width*b.Height*4];
            Marshal.Copy(pixels.Scan0,data,0,data.Length);stream.Write(data,0,data.Length);
        }finally{b.UnlockBits(pixels);}
    }
    internal static void Export(string folder,bool preview){
        using(var stream=File.Create(Path.Combine(folder,"desktop.bgra"))){
            for(int i=0;i<2;i++)using(var b=new Bitmap(1024,512,PixelFormat.Format32bppArgb)){
                using(var g=Graphics.FromImage(b)){
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    Desk(g,i==0?1:-1,0);g.TranslateTransform(512,0);Desk(g,i==0?1:-1,1);
                }
                Write(stream,b);
                if(preview)b.Save(Path.Combine(folder,"desk"+i+".png"),ImageFormat.Png);
            }
            using(var sheet=new Bitmap(1024,2048))
            using(var output=Graphics.FromImage(sheet)){
                output.Clear(C(Dark));
                for(int id=1;id<=112;id++)using(var b=new Bitmap(128,128,PixelFormat.Format32bppArgb)){
                    using(var g=Graphics.FromImage(b)){
                        g.SmoothingMode=SmoothingMode.AntiAlias;
                        Physical(g,id);
                    }
                    Write(stream,b);
                    if(preview)output.DrawImageUnscaled(b,(id-1)%8*128,(id-1)/8*128);
                }
                if(preview)sheet.Save(Path.Combine(folder,"tiles.png"),ImageFormat.Png);
            }
            // The right player's material mirrors the glow atlas, but not the devices.
            for(int i=0;i<2;i++)using(var strip=new Bitmap(512,256,PixelFormat.Format32bppArgb)){
                using(var g=Graphics.FromImage(strip)){
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    for(int pose=0;pose<2;pose++){
                        var save=g.Save();g.SetClip(new Rectangle(256*pose,0,256,256));
                        g.TranslateTransform(256*pose+128,128);
                        g.ScaleTransform(i==0?.454f:-.454f,.474f);
                        g.TranslateTransform(-256,-256);Desk(g,i==0?1:-1,pose,true);
                        g.Restore(save);
                    }
                }
                Write(stream,strip);
                if(preview)strip.Save(Path.Combine(folder,"light"+i+".png"),ImageFormat.Png);
            }
            if(stream.Length!=12*1024*1024)throw new IOException("Invalid desktop atlas.");
        }
    }
}
