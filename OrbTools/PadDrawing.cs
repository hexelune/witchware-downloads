// Original two-frame controller diagram for Orbitals PC, AGPL-3.0.
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class PadDrawing {
    static Color C(int rgb) { return Color.FromArgb(unchecked((int)0xff000000) | rgb); }
    static void Disc(Graphics g, float x, float y, float r, int color, int edge, float w) {
        using (var b=new SolidBrush(C(color))) g.FillEllipse(b,x-r,y-r,2*r,2*r);
        using (var p=new Pen(C(edge),w)) g.DrawEllipse(p,x-r,y-r,2*r,2*r);
    }
    static void Line(Graphics g, int color, float w, params PointF[] path) {
        using (var p=new Pen(C(color),w)) {
            p.StartCap=p.EndCap=LineCap.Round;
            p.LineJoin=LineJoin.Round;
            g.DrawLines(p,path);
        }
    }
    static void Stick(Graphics g, int x, int y) {
        Disc(g,x,y,45,0x151a21,0x242830,4);
        Disc(g,x,y,39,0x44484f,0x0d1117,3);
        Disc(g,x,y-3,35,0x292c33,0x60656c,2);
        Disc(g,x,y-6,32,0x393e47,0x11151e,4);
        Disc(g,x,y-6,25,0x20232b,0x484e59,3);
        using(var p=new Pen(C(0x747b83),3)) g.DrawArc(p,x-31,y-37,62,62,195,132);
        using(var p=new Pen(C(0x383d44),2)) g.DrawArc(p,x-24,y-30,48,48,20,124);
    }
    static void Face(Graphics g, int x, int y, string letter, int color) {
        Disc(g,x,y+2,22,0x191b21,0x282c33,3);
        Disc(g,x,y-2,20,0x14161b,0x0a0c12,3);
        using(var p=new Pen(C(0x626972),2)) g.DrawArc(p,x-18,y-20,36,36,191,143);
        using (var f=new Font("Arial",28,FontStyle.Bold,GraphicsUnit.Pixel))
        using (var b=new SolidBrush(C(color)))
        using (var fmt=new StringFormat { Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center })
            g.DrawString(letter,f,b,x,y-1,fmt);
    }
    static void Controller(Graphics g, int dir) {
        var save=g.Save();
        g.TranslateTransform(256,256);
        if(dir!=0) {g.RotateTransform(dir*16); g.ScaleTransform(0.94f,1.04f);}
        g.TranslateTransform(-256,-256);
        using(var p=new GraphicsPath()) {
            p.AddBezier(60,186,75,126,97,96,151,94);
            p.AddBezier(151,94,221,104,291,104,361,94);
            p.AddBezier(361,94,415,96,437,126,452,186);
            p.AddBezier(452,186,475,254,505,391,461,415);
            p.AddBezier(461,415,417,440,384,324,356,316);
            p.AddBezier(356,316,329,309,183,309,156,316);
            p.AddBezier(156,316,128,324,95,440,51,415);
            p.AddBezier(51,415,7,391,37,254,60,186);
            p.CloseFigure();
            using(var b=new SolidBrush(C(0x191d24))) {
                g.FillEllipse(b,84,86,116,76); g.FillEllipse(b,312,86,116,76);
                g.FillPath(b,p);
            }
            using(var pen=new Pen(C(0x10141b),7)) g.DrawPath(pen,p);
            var layer=g.Save(); g.SetClip(p);
            using(var b=new LinearGradientBrush(new Point(212,64),new Point(239,448),C(0x535961),C(0x22252c))) g.FillPath(b,p);
            using(var pen=new Pen(C(0x747981),6)) g.DrawBezier(pen,80,153,124,44,388,44,432,153);
            using(var pen=new Pen(C(0x22272e),5)) {
                g.DrawBezier(pen,30,360,61,267,71,266,77,205);
                g.DrawBezier(pen,482,360,451,267,441,266,435,205);
            }
            using(var pen=new Pen(C(0x70767e),5)) {
                g.DrawBezier(pen,35,329,47,215,71,156,92,134);
                g.DrawBezier(pen,477,329,465,215,441,156,420,134);
            }
            using(var pen=new Pen(C(0x262930),12)) g.DrawPath(pen,p);
            g.Restore(layer);
        }
        Stick(g,134,182); Stick(g,321,254);
        Disc(g,191,254,42,0x22252c,0x13181f,4);
        Disc(g,191,254,34,0x353b46,0x50555c,2);
        Line(g,0x14181e,24,new PointF(191,224),new PointF(191,284));
        Line(g,0x14181e,24,new PointF(161,254),new PointF(221,254));
        using(var b=new SolidBrush(C(0x474d57))) {
            g.FillRectangle(b,181,218,20,72); g.FillRectangle(b,155,244,72,20);
        }
        Line(g,0x848991,3,new PointF(182,219),new PointF(200,219));
        Line(g,0x848991,3,new PointF(156,245),new PointF(180,245));
        Disc(g,256,140,26,0x12171d,0x343941,4);
        Disc(g,256,138,20,0xe9f0e9,0xaab4c1,2);
        using(var pen=new Pen(C(0x242932),5)) {
            g.DrawBezier(pen,240,149,247,133,259,125,268,123);
            g.DrawBezier(pen,272,149,265,133,253,125,244,123);
        }
        Disc(g,214,186,13,0x20252d,0x14171d,2);
        Disc(g,298,186,13,0x20252d,0x14171d,2);
        using(var pen=new Pen(C(0xc9d1da),1.8f)) {
            g.DrawRectangle(pen,208,181,8,7); g.DrawRectangle(pen,212,184,8,7);
            for(int y=182;y<=190;y+=4) g.DrawLine(pen,292,y,304,y);
        }
        Face(g,379,135,"Y",0xffd351); Face(g,423,179,"B",0xff6558);
        Face(g,379,223,"A",0x8be874); Face(g,335,179,"X",0x59baff);
        g.Restore(save);
    }
    public static void Main(string[] args) {
        Directory.CreateDirectory(args[0]);
        Keycaps.Export(args[0],args.Length>1);
        foreach(string side in new []{"l","r"}) {
            using(var bmp=new Bitmap(2048,1024,PixelFormat.Format32bppArgb)) {
                using(var g=Graphics.FromImage(bmp)) {
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.ScaleTransform(2,2);
                    Controller(g,0);
                    g.TranslateTransform(512,0);
                    Controller(g,side=="l"?1:-1);
                }
                string dest=Path.Combine(args[0],"xbox_"+side);
                if (args.Length>1) bmp.Save(dest+".png",ImageFormat.Png);
                BitmapData data=bmp.LockBits(new Rectangle(0,0,bmp.Width,bmp.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                try {
                    byte[] pixels=new byte[2048*1024*4];
                    Marshal.Copy(data.Scan0,pixels,0,pixels.Length);
                    File.WriteAllBytes(dest+".bgra",pixels);
                } finally { bmp.UnlockBits(data); }
            }
        }
    }
}
