using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Collections.Generic;

internal sealed partial class Field : WitchCanvas {
    // Art is authored in the original UI's texture-coordinate system.
    // No original bitmaps, game package paths or user settings in this compiler.
    static string name;
    static int canvasW,canvasH,scale,ss;
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    static string S(double d){return d.ToString("0.####",Inv);}
    static string Pair(double x,double y){return S(x)+" "+S(y);}
    static string PathCircle(float x,float y,float r) {
        float s=.552285f*r;
        return "M"+Pair(x+r,y)+" C"+Pair(x+r,y+s)+" "+Pair(x+s,y+r)+" "+Pair(x,y+r)+
               " C"+Pair(x-s,y+r)+" "+Pair(x-r,y+s)+" "+Pair(x-r,y)+
               " C"+Pair(x-r,y-s)+" "+Pair(x-s,y-r)+" "+Pair(x,y-r)+
               " C"+Pair(x+s,y-r)+" "+Pair(x+r,y-s)+" "+Pair(x+r,y)+" Z";
    }
    static void Disc(float x,float y,float r,string c){Oval(x-r,y-r,2*r,2*r,c);}
    static void Ring(float x,float y,float r,string c,float w=1) {
        using(var p=new Pen(C(c),w))g.DrawEllipse(p,x-r,y-r,2*r,2*r);
    }
    static void Arc(float x,float y,float r,float a,float b,string c,float w=1,bool round=false) {
        using(var p=new Pen(C(c),w)){
            if(round)p.StartCap=p.EndCap=LineCap.Round;
            g.DrawArc(p,x-r,y-r,2*r,2*r,a,b);
        }
    }
    static void Line(float x,float y,float a,float b,string c,float w=1,bool round=false) {
        using(var p=new Pen(C(c),w)){
            if(round)p.StartCap=p.EndCap=LineCap.Round;
            g.DrawLine(p,x,y,a,b);
        }
    }
    static void Rect(float x,float y,float w,float h,string c){
        using(var b=new SolidBrush(C(c)))g.FillRectangle(b,x,y,w,h);
    }
    static void Transform(float x,float y,float sx,float sy,float angle,Action paint) {
        var st=g.Save();
        g.TranslateTransform(x,y);
        if(angle!=0)g.RotateTransform(angle);
        g.ScaleTransform(sx,sy);
        paint();g.Restore(st);
    }
    static void At(float x,float y,Action paint){ Transform(x,y,1,1,0,paint); }
    static void ClipTo(string d,Action paint){
        var st=g.Save();
        using(var p=PathOf(d))g.SetClip(p,CombineMode.Intersect);
        paint();g.Restore(st);
    }
    static void Glow(float x,float y,float w,float h,string color) {
        using(var p=new GraphicsPath()){
            p.AddEllipse(x-w,y-h,w*2,h*2);
            using(var b=new PathGradientBrush(p)){
                b.CenterPoint=new PointF(x,y);b.CenterColor=C(color);
                b.SurroundColors=new[]{Color.FromArgb(0,C(color))};
                g.FillPath(b,p);
            }
        }
    }
    static void Shadow(string path,float dx=.65f,float dy=1.1f,float radius=2f) {
        At(dx,dy,delegate{
            Stroke(path,"1300050b",radius*2.7f);
            Stroke(path,"24010509",radius*1.65f);
            Stroke(path,"5501060c",radius*.72f);
            Fill(path,"b0010409");
        });
    }
    static void Edge(string path,string fill,string stroke,float width=1){
        Fill(path,fill);Stroke(path,stroke,width);
    }
    // Tabs separate development labels from the exact game signatures.
    sealed class Sprite {
        public string id;
        public ulong key;
        public ushort w,h;
        public byte format,extra;
        public ushort levels;
        public int offset,length;
        public Sprite(string line) {
            var a=line.Split('\t');
            id=a[0];
            w=ushort.Parse(a[1]);h=ushort.Parse(a[2]);format=byte.Parse(a[3]);
            extra=byte.Parse(a[4]);key=ulong.Parse(a[5],NumberStyles.HexNumber,Inv);
            if(w<16||h<16||w>512||h>512||(format!=7&&format!=5&&format!=2)||
               (w<<extra)>1024||(h<<extra)>1024||extra<1||extra>4)throw new FormatException(line);
        }
        public void Store(BinaryWriter dst) {
            dst.Write(key);dst.Write(w);dst.Write(h);dst.Write(format);dst.Write(extra);
            dst.Write(levels);dst.Write(offset);dst.Write(length);
        }
    }
    // RLE is row-local, bounds checked on upload and needs no scratch buffers.
    static void Encode(BinaryWriter dst,uint[] colors,int w,int h) {
        for(int y=0;y<h;++y) {
            int p=w*y,end=p+w;
            while(p<end) {
                int i=p++;
                if(p+1<end&&colors[i]==colors[p]&&colors[i]==colors[p+1]) {
                    while(p<end&&colors[i]==colors[p])++p;
                    dst.Write((ushort)(0x8000|(p-i)));dst.Write(colors[i]);
                } else {
                    while(p<end&&(p+2>=end||colors[p]!=colors[p+1]||colors[p]!=colors[p+2]))++p;
                    dst.Write((ushort)(p-i));
                    for(;i<p;++i)dst.Write(colors[i]);
                }
            }
        }
    }
    static byte[] Down(byte[] a,int w,int h,int sx,int sy) {
        int n=sx*sy;
        var q=new byte[(w/sx)*(h/sy)*4];
        int i=0;
        for(int y=0;y<h;y+=sy)for(int x=0;x<w;x+=sx) {
            int r=0,gr=0,b=0,alpha=0;
            for(int j=y;j<y+sy;j++){
                int k=(j*w+x)*4;
                for(int u=0;u<sx;++u,k+=4){r+=a[k];gr+=a[k+1];b+=a[k+2];alpha+=a[k+3];}
            }
            q[i++]=(byte)((r+n/2)/n);q[i++]=(byte)((gr+n/2)/n);
            q[i++]=(byte)((b+n/2)/n);q[i++]=(byte)((alpha+n/2)/n);
        }
        return q;
    }
    static uint Unmul(byte v,uint a){ return Math.Min(255u,(v*255u+a/2)/a); }
    static uint[] Straight(byte[] bgra,int w,int h) {
        var dst=new uint[w*h];
        for(int i=0,j=0;i<dst.Length;++i,j+=4){
            uint a=bgra[j+3];
            if(a>0)dst[i]=(a<<24)|(Unmul(bgra[j],a)<<16)|(Unmul(bgra[j+1],a)<<8)|Unmul(bgra[j+2],a);
        }
        // External colour bleed prevents black fringes when filtering bright
        // details. Fully transparent pixels keep their original zero coverage.
        for(int y=0;y<h;y++)for(int x=0;x<w;x++) {
            int i=y*w+x;
            if((dst[i]>>24)>0)continue;
            uint best=0;
            for(int v=Math.Max(0,y-1);v<=Math.Min(y+1,h-1);v++)
                for(int u=Math.Max(0,x-1);u<=Math.Min(x+1,w-1);u++)
                    best=Math.Max(best,dst[v*w+u]);
            if((best>>24)>0)dst[i]=best&0xffffff;
        }
        return dst;
    }
    static void Preview(string file,uint[] colors,int w,int h) {
        using(var img=new Bitmap(w,h,PixelFormat.Format32bppArgb)){
            var lockBits=img.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            var bgra=new int[w*h];
            for(int i=0;i<bgra.Length;i++){
                uint p=colors[i];
                bgra[i]=unchecked((int)((p&0xff00ff00)|((p>>16)&255)|((p&255)<<16)));
            }
            Marshal.Copy(bgra,0,lockBits.Scan0,bgra.Length);
            img.UnlockBits(lockBits);
            img.Save(file,ImageFormat.Png);
        }
    }
    static byte[] Art(Sprite spec,int w,int h) {
        name=spec.id;
        canvasW=spec.w;canvasH=spec.h;
        scale=1<<spec.extra;ss=Math.Max(w,h)>600?3:4;
        using(var bm=new Bitmap(w*ss,h*ss,PixelFormat.Format32bppPArgb)) {
            using(g=Graphics.FromImage(bm)){
                g.Clear(spec.format==5?Color.Black:Color.Transparent);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                g.CompositingQuality=CompositingQuality.HighQuality;
                g.ScaleTransform(ss*scale,ss*scale);
                Draw();
            }
            var bits=bm.LockBits(new Rectangle(0,0,bm.Width,bm.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
            var buf=new byte[bm.Width*bm.Height*4];Marshal.Copy(bits.Scan0,buf,0,buf.Length);
            bm.UnlockBits(bits);
            return Down(buf,bm.Width,bm.Height,ss,ss);
        }
    }
    static void Bake(Sprite spec,BinaryWriter dst,string preview) {
        var w=spec.w<<spec.extra;var h=spec.h<<spec.extra;
        // A mask may have nonzero RGB even in fully transparent pixels.
        // Generate and downsample these components independently.
        bool mask=IndependentChannels(spec.id);
        var a=mask?Masks(spec.id,w,h,1<<spec.extra):Art(spec,w,h);
        if(spec.id.StartsWith("energy_character_")&&spec.id.EndsWith("_blue")&&!mask)FinishPortrait(a);
        spec.offset=(int)dst.BaseStream.Position;
        while(true){
            uint[] rgba;
            if(mask){rgba=new uint[w*h];Buffer.BlockCopy(a,0,rgba,0,a.Length);}
            else rgba=Straight(a,w,h);
            if(spec.id=="wheel_weapons_icons_sel")for(int i=0;i<rgba.Length;i++){
                uint p=rgba[i];double v=((p&255)*.28+((p>>8)&255)*.64+((p>>16)&255)*.08);
                rgba[i]=(p&0xff000000)|Byte(1.38*v+5)|((uint)Byte(1.11*v)<<8)|((uint)Byte(.94*v-9)<<16);
            }
            if(spec.levels==0)Preview(Path.Combine(preview,spec.id+".png"),rgba,w,h);
            // Packed ARGB8 retains its existing guest BGRA sampling swizzle.
            if(spec.format==2)for(int i=0;i<rgba.Length;i++){
                uint p=rgba[i];rgba[i]=(p&0xff00ff00)|((p>>16)&255)|((p&255)<<16);
            }
            Encode(dst,rgba,w,h);
            spec.levels++;
            if(w==1&&h==1)break;
            int sx=w>1?2:1,sy=h>1?2:1;
            a=Down(a,w,h,sx,sy);w/=sx;h/=sy;
        }
        spec.length=(int)dst.BaseStream.Position-spec.offset;
    }
    // When the game streams either of two source levels as its top mip,
    // a consistent UI should produce the exact same high resolution artwork.
    // Share only complete, byte-identical chains, including the alpha channel.
    static bool EqualChains(BinaryWriter dst,Sprite a,Sprite b){
        if(a.length!=b.length||a.format!=b.format||a.levels!=b.levels||
           (a.w<<a.extra)!=(b.w<<b.extra)||(a.h<<a.extra)!=(b.h<<b.extra))return false;
        dst.Flush();
        Stream stream=dst.BaseStream;
        long saved=stream.Position;
        try{
            byte[] x=new byte[16384],y=new byte[16384];
            for(int i=0;i<a.length;i+=x.Length){
                int n=Math.Min(a.length-i,x.Length);
                stream.Position=a.offset+i;if(stream.Read(x,0,n)!=n)throw new EndOfStreamException();
                stream.Position=b.offset+i;if(stream.Read(y,0,n)!=n)throw new EndOfStreamException();
                for(int j=0;j<n;++j)if(x[j]!=y[j])return false;
            }
            return true;
        }finally{stream.Position=saved;}
    }
    public static void Main(string[] args) {
        System.Threading.Thread.CurrentThread.CurrentCulture=Inv;
        var sprites=new List<Sprite>();
        foreach(var line in File.ReadAllLines(args[0])){
            if(line.Trim().Length==0||line[0]=='#')continue;
            var sp=new Sprite(line);
            if(args.Length<4||System.Text.RegularExpressions.Regex.IsMatch(sp.id,args[3]))sprites.Add(sp);
        }
        sprites.Sort((a,b)=>a.key.CompareTo(b.key));
        if(sprites.Count<1||sprites.Count>512)throw new FormatException("Invalid HUD count");
        Directory.CreateDirectory(args[2]);
        using(var dst=new BinaryWriter(File.Create(args[1]))) {
            dst.Seek(16+24*sprites.Count,SeekOrigin.Begin);
            var unique=new List<Sprite>();
            foreach(var sp in sprites){
                Bake(sp,dst,args[2]);
                var earlier=unique.Find(other=>EqualChains(dst,other,sp));
                if(earlier==null)unique.Add(sp);
                else {
                    dst.BaseStream.SetLength(sp.offset);
                    dst.Seek(sp.offset,SeekOrigin.Begin);
                    sp.offset=earlier.offset;
                    Console.WriteLine("Shared chain: {0} and {1}",earlier.id,sp.id);
                }
            }
            int size=checked((int)dst.BaseStream.Length);
            dst.Seek(0,SeekOrigin.Begin);dst.Write(0x33444657);dst.Write(sprites.Count);dst.Write(size);dst.Write(0);
            ulong last=0;
            foreach(var sp in sprites){
                if(sp.key<=last)throw new FormatException("Non-unique key "+sp.id);
                sp.Store(dst);last=sp.key;
            }
            Console.WriteLine("Combat HUD / {0} entries, {1:N0} bytes",sprites.Count,size);
        }
    }
}
