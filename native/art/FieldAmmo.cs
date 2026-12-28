using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Collections.Generic;

internal sealed partial class Field : WitchCanvas {
    // Thin single-line figures on a 25 texel pitch. Keep the one on the
    // right bearing so that leading zeros and changing counts never jump.
    static readonly string[] Figures={
        "M15.35 4.5 L17.65 4.5 Q18.1 4.5 18.45 4.85 L20.15 6.55 Q20.5 6.9 20.5 7.35 L20.5 16.65 Q20.5 17.1 20.15 17.45 L18.45 19.15 Q18.1 19.5 17.65 19.5 L15.35 19.5 Q14.9 19.5 14.55 19.15 L12.85 17.45 Q12.5 17.1 12.5 16.65 L12.5 7.35 Q12.5 6.9 12.85 6.55 L14.55 4.85 Q14.9 4.5 15.35 4.5 Z",
        "M20.5 4.55 L20.5 19.45",
        "M13.25 4.5 L17.95 4.5 Q18.35 4.5 18.7 4.85 L20.15 6.3 Q20.5 6.65 20.5 7.05 L20.5 9.02 Q20.5 9.4 20.2 9.7 L18.72 11.18 Q18.4 11.5 18 11.5 L15.18 11.5 Q14.7 11.5 14.38 11.82 L12.85 13.35 Q12.5 13.7 12.5 14.08 L12.5 17 Q12.5 17.4 12.8 17.7 L14.3 19.2 Q14.6 19.5 15 19.5 L19.78 19.5",
        "M13.25 4.5 L17.93 4.5 Q18.4 4.5 18.75 4.85 L20.18 6.28 Q20.5 6.6 20.5 7.05 L20.5 16.72 Q20.5 17.14 20.18 17.46 L18.45 19.18 Q18.13 19.5 17.7 19.5 L13.25 19.5 M13.5 11.55 L20.5 11.55",
        "M12.5 5 L12.5 9.63 Q12.5 10 12.82 10.32 L14.65 12.15 Q15 12.5 15.51 12.5 L20.5 12.5 M20.5 5 L20.5 19.3",
        "M19.75 4.5 L15 4.5 Q14.6 4.5 14.25 4.85 L12.84 6.26 Q12.5 6.6 12.5 7 L12.5 9.02 Q12.5 9.4 12.82 9.72 L14.3 11.2 Q14.6 11.5 15 11.5 L17.9 11.5 Q18.3 11.5 18.65 11.85 L20.15 13.35 Q20.5 13.7 20.5 14.08 L20.5 17 Q20.5 17.4 20.2 17.7 L18.7 19.2 Q18.4 19.5 18 19.5 L13.25 19.5",
        "M19.7 4.5 L15.2 4.5 Q14.8 4.5 14.45 4.85 L12.85 6.45 Q12.5 6.8 12.5 7.25 L12.5 16.94 Q12.5 17.4 12.82 17.72 L14.3 19.2 Q14.6 19.5 15.1 19.5 L17.9 19.5 Q18.4 19.5 18.72 19.18 L20.18 17.72 Q20.5 17.4 20.5 16.94 L20.5 14.15 Q20.5 13.7 20.18 13.38 L18.62 11.82 Q18.3 11.5 17.9 11.5 L12.5 11.5",
        "M13.25 4.8 L17.55 4.8 Q18 4.8 18.35 5.15 L20.15 6.95 Q20.5 7.3 20.5 7.7 L20.5 19.25",
        null,
        "M13.25 19.5 L17.8 19.5 Q18.2 19.5 18.55 19.15 L20.15 17.55 Q20.5 17.2 20.5 16.75 L20.5 7.06 Q20.5 6.6 20.18 6.28 L18.7 4.8 Q18.4 4.5 17.9 4.5 L15.1 4.5 Q14.6 4.5 14.28 4.82 L12.82 6.28 Q12.5 6.6 12.5 7.06 L12.5 9.85 Q12.5 10.3 12.82 10.62 L14.38 12.18 Q14.7 12.5 15.1 12.5 L20.5 12.5"
    };
    static void AmmoDigits(){
        for(int i=0;i<10;i++){
            string d=i==8?Figures[0]+" M12.5 11.55 L20.5 11.55":Figures[i];
            At(0,25*i,delegate{
                At(.42f,.66f,delegate{
                    Stroke(d,"18000308",4.4f);
                    Stroke(d,"5003060b",3.1f);
                    Stroke(d,"e2010407",2.05f);
                });
                Stroke(d,"d0020610",2.12f);
                Stroke(d,"ffffff",1.24f);
            });
        }
    }

    // Brass cases with a crimp, extractor groove, shoulder and a separate ogive.
    static void Cartridge(float x,float y,float zoom,float angle) {
        Transform(x,y,zoom,zoom,angle,delegate{
            const string casing="M0 -3.08 L.95 -3.08 1.25 -2.5 1.83 -2.5 2.28 -3.05 24.9 -2.69 27.1 -1.88 29.6 -1.85 29.6 1.85 27.1 1.88 24.9 2.69 2.28 3.05 1.83 2.5 1.25 2.5 .95 3.08 0 3.08 Z";
            const string tip="M28.7 -1.64 L34.9 -1.6 Q38.6 -1.56 43 -.11 L43 .11 Q38.6 1.47 34.9 1.6 L28.7 1.64 Z";
            Shadow(casing,.34f,1.3f,1.7f);
            Shadow(tip,.45f,1.25f,1.5f);
            Stroke(tip,"130d0a",.78f);
            Metal(tip,34,-1.62f,34,1.62f,"71472d .18:e5b891 .32:fff2da .46:f7d6a5 .61:c48759 .81:774933 38221e");
            Stroke("M30.2 -.63 L35.7 -.62 Q39.3 -.5 41.1 -.13","cefffbec",.28f);
            Stroke(casing,"100f11",.87f);
            Metal(casing,13,-3.04f,13,3.04f,"605044 .14:d8b681 .24:faf0c8 .34:fff7e2 .40:edd6a3 .6:ad895b .71:755333 .83:483426 .95:b7a177 4e3424");
            Metal("M24.7 -2.69 L27 -1.9 27 1.94 24.7 2.69 Z",25,-2.4f,25,2.52f,"836544 f9e8bf fff9e7 e5bb80 977148 52402d 786753");
            Metal("M27 -1.89 L29.63 -1.84 29.63 1.87 27 1.91 Z",27,-1.89f,27,1.89f,"725938 fff8d8 d7b981 443020 c8a877");
            Rect(1.05f,-2.54f,.8f,5.08f,"ae28170e");
            Rect(2.06f,-2.62f,.35f,5.15f,"70ffecd6");
            Line(.42f,-2.87f,.42f,2.86f,"c8fff3ce",.37f);
            Line(29.6f,-1.8f,29.6f,1.8f,"ff302319",.34f);
            Stroke("M3 -2.67 L23.9 -2.35 M4 -1.1 L21.65 -.83","a6fff6dd",.28f);
            Stroke("M3.3 1.7 L18.4 1.58 M24.7 -2.34 L24.7 2.08 M27 -1.6 L27 1.54","6337210c",.27f);
        });
    }
    static void Ammo(){
        int n=name[name.Length-1]-'0';
        string rim=PathCircle(32,32,23.64f);
        Shadow(rim,.35f,.86f,1.48f);
        Metal(rim,24,8,40,56,"796f5c .15:171923 .26:060810 .66:020306 .8:252528 .94:736c65 17171d");
        Disc(32,32,22.72f,"050810");
        var glass=PathCircle(32,32,21.92f);
        Metal(glass,32,10,32,54,"0e1420 233143 263444 101a27 070d15");
        Glow(30,31,24,23,"9363798b");
        ClipTo(glass,delegate{
            if(n==3){
                Cartridge(22,5,.93f,29);
                Cartridge(10,16,.91f,17);
                Cartridge(1,43,.81f,17);
                Cartridge(21,57,.83f,-12);
            }
            if(n>=2)Cartridge(7.7f,35,.93f,14.8f);
            Cartridge(11.45f,25.9f,1.01f,15.2f);
        });
        Ring(32,32,22.2f,"d5040609",.87f);
        Ring(32,32,23.86f,"0b0b0d",.59f);
        Arc(32,32,23.42f,215,73,"97e5dfc9",.37f,true);
        Arc(32,32,23.38f,19,66,"989e9f9e",.38f,true);
        Arc(32,32,22.71f,297,38,"50455c6e",.3f,true);
    }
}
