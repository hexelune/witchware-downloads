using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Collections.Generic;

// Common path primitives used only by the two offline HUD compilers.
internal abstract class WitchCanvas {
    protected static Graphics g;
    protected static Color C(string value) {
        uint v=UInt32.Parse(value,NumberStyles.HexNumber,CultureInfo.InvariantCulture);
        return Color.FromArgb(unchecked((int)(v|(value.Length==6?0xff000000u:0u))));
    }
    protected static GraphicsPath PathOf(string d) {
        var path=new GraphicsPath();
        var a=System.Text.RegularExpressions.Regex.Replace(d,@"([MLCQZ])(?=[-0-9.])","$1 ").Split(new[]{' ',',','\r','\n','\t'},StringSplitOptions.RemoveEmptyEntries);
        int i=0;
        Func<float> f=()=>float.Parse(a[i++],CultureInfo.InvariantCulture);
        Func<PointF> point=()=>new PointF(f(),f());
        PointF p=new PointF(),start=p;
        string op="M";
        while(i<a.Length){
            if(Char.IsLetter(a[i][0]))op=a[i++];
            PointF end;
            switch(op) {
                case "M": path.StartFigure();p=start=point();op="L";break;
                case "L": end=point();path.AddLine(p,end);p=end;break;
                case "C": var u=point();var v=point();end=point();path.AddBezier(p,u,v,end);p=end;break;
                case "Q": var q=point();end=point();
                    path.AddBezier(p,new PointF((p.X+2*q.X)/3,(p.Y+2*q.Y)/3),
                        new PointF((end.X+2*q.X)/3,(end.Y+2*q.Y)/3),end);p=end;break;
                case "Z": path.CloseFigure();p=start;op="M";break;
                default:throw new FormatException("Invalid path command "+op);
            }
        }
        return path;
    }
    protected static void Fill(string d,string c) {
        using(var path=PathOf(d))using(var b=new SolidBrush(C(c)))g.FillPath(b,path);
    }
    protected static void Stroke(string d,string c,float width=1) {
        using(var path=PathOf(d))using(var p=new Pen(C(c),width)){
            p.StartCap=p.EndCap=LineCap.Round;
            p.LineJoin=LineJoin.Round;
            g.DrawPath(p,path);
        }
    }
    protected static void Oval(float x,float y,float w,float h,string c){
        using(var brush=new SolidBrush(C(c)))g.FillEllipse(brush,x,y,w,h);
    }
    protected static void Metal(string d,float x,float y,float u,float v,string ramp) {
        string[] vals=ramp.Split(' ');
        int n=vals.Length;
        var colors=new Color[n];var stops=new float[n];
        for(int i=0;i<n;++i){
            string[] bits=vals[i].Split(':');
            stops[i]=bits.Length==1?i/(float)(n-1):float.Parse(bits[0],CultureInfo.InvariantCulture);
            colors[i]=C(bits[bits.Length-1]);
        }
        using(var b=new LinearGradientBrush(new PointF(x,y),new PointF(u,v),colors[0],colors[n-1]))
        using(var path=PathOf(d)){
            b.WrapMode=WrapMode.TileFlipXY;
            b.InterpolationColors=new ColorBlend(n){Colors=colors,Positions=stops};
            g.FillPath(b,path);
        }
    }
}
