// Compile only with the launcher's own sources. This is a build tool, not a game dependency.
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
internal sealed partial class OrbitalsPC {
    internal static class AtelierFrames {
        static void Main(string[] args) {
            var bytes = new byte[Split*BottomY*4];
            bool army=args.Length<2 || args[1]!="orbitals";
            using(var output = new FileStream(args[0], FileMode.Create, FileAccess.Write))
            using(var character = WitchPixels.Draw(9)) {
                for(int sky=0;sky<15;++sky)using(var frame=WitchPixels.Background(sky%3,Split/2)){
                    using(var g=Graphics.FromImage(frame)){
                        Wordmark(g,false,army);
                        Season(g,sky/3);
                        g.DrawImageUnscaled(character,0,0);
                    }
                    var bits=frame.LockBits(new Rectangle(0,0,Split,BottomY),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                    try {
                        if(bits.Stride!=4*Split)throw new IOException();
                        Marshal.Copy(bits.Scan0,bytes,0,bytes.Length);
                    } finally {frame.UnlockBits(bits);}
                    if(army)for(int i=0;i<bytes.Length;i+=4) {
                        byte red=bytes[i+2];bytes[i+2]=bytes[i];bytes[i]=red;
                    }
                    output.Write(bytes,0,bytes.Length);
                }
            }
        }
    }
}
