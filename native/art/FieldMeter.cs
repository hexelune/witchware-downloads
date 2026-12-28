using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Collections.Generic;

internal sealed partial class Field : WitchCanvas {
    static void AggroGauge() {
        // Both independently cropped halves share a common circle centre.
        // Radii are in guest UV units. Leave the original 2 px gap for the pin.
        const float ox=128,oy=153.62f;
        bool fill=name.EndsWith("_red");
        float a=fill?-125.72f:-126.57f;
        float sweep=2*(-90-a);
        GraphicsState st=g.Save();
        if(fill){
            g.ExcludeClip(new Rectangle(127,0,2,64));
            Arc(ox,oy,133.12f,a,sweep,"500100",10.88f);
            Arc(ox,oy,133.12f,a+.15f,sweep-.3f,"8d0101",9.43f);
            Arc(ox,oy,133.29f,a+.28f,sweep-.56f,"b30000",8);
            Arc(ox,oy,133.15f,a+.4f,sweep-.8f,"d30202",6.55f);
            Arc(ox,oy,133.1f,a+.46f,sweep-.92f,"ee0404",4.66f);
            Arc(ox,oy,133.21f,a+.5f,sweep-1,"fa0907",2.69f);
            Arc(ox,oy,135.42f,a+.6f,sweep-1.2f,"d2ff3424",.7f);
            Arc(ox,oy,137.53f,a+.45f,sweep-.9f,"cffa1007",.55f);
        }else{
            Arc(ox,oy+.59f,133.25f,a-.19f,sweep+.38f,"4304070e",17.98f);
            Arc(ox,oy+.31f,133.21f,a-.15f,sweep+.3f,"9a04070a",17.13f);
            Arc(ox,oy,133.16f,a,sweep,"0e1219",16.77f);
            Arc(ox,oy,133.16f,a+.16f,sweep-.32f,"44474e",15.6f);
            Arc(ox,oy,133.28f,a+.42f,sweep-.84f,"24262c",14.12f);
            Arc(ox,oy,133.02f,a+.56f,sweep-1.12f,"0e131e",12.75f);
            Arc(ox,oy,140.32f,a+.26f,sweep-.52f,"8a9197",.55f);
            Arc(ox,oy,125.82f,a+.36f,sweep-.72f,"474b53",.66f);
            Arc(ox,oy,133.16f,a+.79f,sweep-1.58f,"333e50",11.45f);
            Arc(ox,oy,133.02f,a+.86f,sweep-1.72f,"465569",9.97f);
            Arc(ox,oy,133.01f,a+.94f,sweep-1.88f,"536177",7.31f);
            Arc(ox,oy,133.61f,a+1,sweep-2,"5b697e",5.27f);
            Arc(ox,oy,134.56f,a+1,sweep-2,"606e82",2.76f);
            Arc(ox,oy,137.72f,a+1.01f,sweep-2.02f,"828497af",.59f);
            Arc(ox,oy,128.17f,a+1.2f,sweep-2.4f,"79677e9c",.47f);
            Arc(ox,oy,140.4f,-104,28,"aec1c8cc",.64f,true);
            Arc(ox,oy,137.72f,-99,18,"59b8c2c9",.52f,true);
            Arc(ox,oy,133.08f,-90,1,"7175808b",10);
            // Engraved ends are outside the travelling edge of the red fill.
            for(int j=0;j<2;j++){
                float angle=j==0?-35.68f:35.68f;
                Transform(ox,oy,1,1,angle,delegate{
                    float d=j==0?1:-1;
                    Line(0,-140.29f,0,-126.09f,"181a20",.75f);
                    Line(.51f*d,-139.84f,.51f*d,-126.83f,"b28a8b8b",.45f);
                });
            }
        }
        g.Restore(st);
    }
    static void AggroPin(){
        const string bar="M62.08 7.73 L62.76 7.04 65.24 7.04 65.92 7.73 65.92 89 62.08 89 Z";
        Metal(bar,64,7,64,89,"ff030508 .39:ff030509 .59:bd06070a .78:5502070b 00030609");
        Metal("M63.01 7.55 L65.03 7.55 65.03 85 63.01 85 Z",64,7.55f,64,85,"b3d2d7d9 .06:ffbac2c8 .39:ff9da5ae .56:a9687279 .81:2d393e44 0014151c");
        Metal("M63.06 7.62 L63.84 7.62 63.84 77 63.06 77 Z",63,7.62f,63,77,"c9ffffff .35:9bfcfcfc .62:5ca9b5b5 00596b70");
        Line(64.93f,7.78f,64.93f,35.42f,"7a2a3346",.33f);
        Line(62.88f,7.55f,65.11f,7.55f,"f2efe9",.38f);
    }
    static void AggroBadge(){
        bool lightning=name.EndsWith("overkill");
        Glow(32,32,31.7f,31.7f,lightning?"8d550a0c":"87243760");
        Glow(32,32,17,17,lightning?"bd47080c":"c60c1c46");
        Disc(32,32,11.06f,lightning?"5a0e13":"0f1b3c");
        Metal(PathCircle(32,32,10.36f),29,22,35,42,lightning?
            "e3b2b1 fffaf7 8e494c ffdbd5 784250":"7e8eb7 f9fbff 516589 b8cfea 344475");
        Ring(32,32,8.94f,lightning?"751a24":"25375f",.88f);
        Metal(PathCircle(32,32,8.39f),31,24,33,40,lightning?
            "ffc0c1 ffe9df edacab c06464 874348":"afc4ef c0daef 92aace 587396 3e5273");
        Arc(32,32,9.98f,196,74,"edffffff",.48f,true);
        Arc(32,32,9.98f,19,58,"bffffffa",.4f,true);
        if(lightning){
            Fill("M36.21 22.16 L39.25 24.5 32.98 30.43 36.11 30.61 25.02 41.32 29.61 33.67 26.65 33.4 Z","180609");
            Stroke("M27.35 33.6 L29.74 33.79 26.06 39.9","6f04070a",.37f);
        }else{
            Fill("M26.82 24.28 L31.72 30.24 36.94 24.47 34.58 30.22 39.86 30.22 39.86 33.91 34.58 33.91 36.94 39.68 31.72 33.91 26.82 39.76 29.1 33.91 23.88 33.91 23.88 30.22 29.1 30.22 Z","081526");
            Disc(31.87f,32.04f,1.77f,"192633");
        }
    }
    // The energy badge is cut from bone, including true holes for the game
    // tint. The overkill flash uses a different, inverted monochrome stencil.
    const string Cranium="M39 50.84 C39.82 40.64 51.27 28.78 63.18 29.05 Q76.09 29.15 84.29 38.83 Q91.12 45.7 90.19 57.87 L89.08 60.21 90.22 62.55 89.91 70.53 91.59 76.12 Q91.94 82.79 88.67 83.44 L86.67 81.19 83.67 85 81.26 88.11 79.32 92.42 78.9 98.98 74.4 99 72.62 97.85 71.9 99 66.6 99.22 64.95 97.27 64.08 99.27 59.42 99.07 58.35 97.68 57.7 99.05 53.75 98.72 52.13 91.12 47.29 86.71 44.06 81.03 40.49 80.69 39.75 82.88 37.41 79.31 37.81 71.78 39.57 67.45 39.93 60.8 42.21 54.23 Z";
    const string Sockets="M41.89 63.07 Q42.23 58.59 47.43 57.34 Q53.18 54.75 57.24 58.46 Q59.61 61.15 58.61 67.59 Q57.48 72.01 50.09 73.49 Q44.28 73.38 43.88 69.32 Z M69.62 62.86 Q71.62 54.33 80.43 57.16 Q86.24 58 86.31 63.94 L84.61 70.21 Q83.62 73.33 79.99 73.12 L79.31 75.54 78.34 72.44 Q68.06 70.48 69.62 62.86 Z M58.05 80.98 Q58.85 73.74 63.47 68.05 Q64.41 66.67 65.76 68.88 L69.14 74.61 70.62 81.9 Q70.61 84.32 67.21 84.9 L64.98 83.81 64.75 81.07 63.11 84.79 59.78 84.36 Z";
    static void EnergySkull(){
        const string bone=Cranium+" "+Sockets;
        Stroke(bone,"820f1011",1.3f);
        Metal(bone,42,49,86,75,"998f7d .19:d0c9b9 .37:e4e1d7 .74:d8d4c9 .89:c9c3b4 8f8576");
        ClipTo(bone,delegate{
            Metal("M41.06 52.7 C42.4 34.11 61.93 24.7 76.08 33.83 C83.49 38.25 90.66 41.98 89.15 58.62 Q75.45 50.04 68.9 58.72 L64.49 56.53 60.03 59.07 Q53.02 51.95 44.12 56.53 Z",64,30,64,60,"dad5c7 d9d5ca d2cfc7 dbd7cf c5bcaa");
            Fill("M37 46 L49.69 34.74 42.42 47.94 42.37 51.01 46.21 56.11 41.92 53.68 Z M43.38 74.29 L53.05 76.04 57.46 79.14 54.42 83.74 54.3 91.16 47.84 85.16 Z M62.47 68.64 L64.12 63.12 70.18 58.55 68.58 69.69 Z M65.83 84.86 L66.1 95.08 63.54 89.38 59.4 86.61 61.17 84 Z","897e705c");
            Fill("M38.61 74.04 L48.99 76.36 55.82 81.04 47.88 79.1 45.93 83.13 41.91 80.74 Z M73.98 79.22 L82.7 75.77 89.12 79.23 84.63 78.83 82.05 84.25 78.68 86.86 80.32 80.59 Z","a2766c5a");
            Stroke("M41.39 61.9 Q46.18 54.04 56.32 56.68 L60.4 60.86 Q64.59 55.97 68.28 60.23 L72.11 56.77 Q81.6 53.43 87.6 61.7","795f564e",1.41f);
            Stroke("M44.91 73.57 L50.13 75.05 56.51 72.23 M72.03 71.78 L78.23 74.28 M46.68 39.45 Q57.35 27.01 72.3 32.39 M59.46 62.06 L62.42 65.77","9cfff6db",.85f);
            Stroke("M76.57 33.08 L77.38 37.31 75.53 39.33 78.52 41.55 77.86 43.06 M77.38 37.31 L80.52 37.37 M45.48 51.08 L49.37 53.74 48.61 49.05 M86.97 51.82 L85.97 55.19 88.52 58.63","8872675c",.7f);
            Stroke("M51.47 91.76 L56.33 91.07 63.97 92.55 72.6 92.82 78.37 91.99 81.08 94.24","766b5d",.75f);
            for(int i=0;i<5;i++){
                float x=55.5f+4.81f*i;
                Stroke("M"+Pair(x,89.07+(i%2))+" L"+Pair(x+1.23,92.89)+" "+Pair(x+.66,99.1),"806e6151",.81f);
                Line(x+1.78f,93.08f,x+1.36f,97.72f,"a7fff5da",.66f);
            }
            Fill("M51.45 92.43 L54.73 95.57 56.02 99.59 59.27 98.26 64.25 99.31 66.64 96.67 71.42 99.17 80.14 96.25 81.12 102.13 51.12 101.11 Z","69433730");
        });
        Stroke(Sockets,"92524a41",.89f);
        Stroke(Cranium,"9361584e",.82f);
    }
    static void MeterSkull(){
        // Opaque white is the neutral value of the multiply blend. The game
        // may stream a half-resolution top level in the middle of combat.
        float z=canvasW/128f;
        Transform(0,0,z,z,0,delegate{
            Rect(0,0,128,128,"ffffff");
            Transform(35.22f,59.98f,.504f,.55f,0,delegate{
                Stroke(Cranium,"5fc2c2c2",3.42f);
                Metal(Cranium,38,61,91,61,"cecece 868686 333333 131313 3d3d3d 8d8d8d e8e8e8");
                ClipTo(Cranium,delegate{
                    Glow(62.14f,55.8f,26,43,"e4070707");
                    Fill("M37 30 L90 30 88.13 48.09 81.33 42.71 72.19 36.06 67.15 33.75 58.64 35.76 47.36 43.63 40.62 55.3 Z","37ffffff");
                    Metal("M38.1 70.74 L58.13 70.39 65.08 85.15 69.23 70.25 89.03 67.55 92.95 86.04 77.44 101.42 51.93 101.14 44.13 85.54 Z",45,74,79,84,"a2cccccc b7737373 9f545454 907b7b7b");
                    Stroke("M39.72 62.3 Q47.37 50.32 60 59.73 M68.7 59.41 Q80.41 50.12 87.21 61.3","a7ededed",1.88f);
                    Stroke("M44 76 L55.22 79.55 58.53 88.9 M73.81 86.75 L77.19 78.62 87.9 74.9 M53.59 92.11 L65.11 93.03 77.3 91.6","6f303030",1.2f);
                    for(int i=0;i<5;++i)Line(56+4.44f*i,90.88f,56.99f+4.51f*i,98.61f,"9f1d1d1d",1.03f);
                });
                Stroke(Sockets,"941d1d1d",3.11f);Fill(Sockets,"020202");
            });
        });
    }
}
