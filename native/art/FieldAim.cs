using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Collections.Generic;

internal sealed partial class Field : WitchCanvas {
    static void Reticle(){
        // Only the artwork changes. The game places the centre, independently
        // rotates the four spread wedges and selects the target response.
        if(name=="reticules_main_arrow"){
            const string wedge="M3.55 6.03 L11.45 6.03 7.5 15.18 Z";
            Stroke(wedge,"8f666e73",.27f);
            Fill(wedge,"010206");
            Fill("M6.93 7.85 L7.5 7.3 8.07 7.85 7.5 12.26 Z","f9fbff");
            Stroke("M3.84 6.13 L11.16 6.13","56595b",.095f);
            return;
        }
        if(name=="reticules_main_arrow_02"){
            const string mark="M1.32 9.91 Q8 3.95 14.68 9.91";
            Stroke(mark,"b303060b",3.56f);
            Stroke(mark,"effbfbfb",1.56f);return;
        }
        if(name=="reticulesa_arrow"){
            const string aim="M13.68 14.54 L36 22.67 46.14 16.25 Q48.8 15 50.72 20.89 L37.19 31 30.13 29.63 32.67 35.54 21.81 50.62 Q17.02 49.98 16.79 48.26 L22.52 36.49 Z";
            Stroke(aim,"dd060910",1.75f);
            Metal(aim,21,15,32,38,"708ca5 90b4c6 e8eff2 9aadb8");
            Edge("M22.23 23.45 L35.7 27 47.86 18.17 49.18 20.6 36.84 30.28 29.3 29.05 31.52 35.09 21.62 49.82 18.14 48.28 27.01 35.4 Z","d2e3eb","080b12",1.17f);
            Line(37.8f,27.88f,47.41f,20.06f,"ffffff",1.39f,true);
            return;
        }
        bool red=name.EndsWith("_red"),green=name.EndsWith("_green");
        if(name.Contains("_circle_")){
            Ring(64,64,55.55f,red||green?"ff000001":"a0000000",4.88f);
            Ring(64,64,48.47f,red?"35de0000":green?"3045ec00":"46000000",9.09f);
            return;
        }
        if(name.Contains("_arrow_")){
            bool b=name.StartsWith("reticulesb");
            const string small="M24.59 31.31 L31.38 24.52 33.83 33.77 Z";
            const string big="M21.11 31.87 L31.9 21.09 31.9 31.87 Z";
            string edge=b?big:small;
            if(green||red){
                Fill(edge,red?"de0000":"45ec00");
            }else{
                Fill(edge,"010308");
                Fill(b?"M25.96 30.11 L30.16 25.9 30.16 30.11 Z":"M28.12 30.45 L30.43 28.1 31.16 31.15 Z",b?"888a8d":"6a6b6d");
            }
            return;
        }
        char model=name[9];
        if(model=='c'){
            Disc(16,16,6.03f,"2003060c");
            Ring(16,16,5.48f,"88f3f6f7",.9f);
            Ring(16,16,5.98f,"4e0a0c12",.31f);
            Disc(16,16,2.1f,"020409");Disc(16,16,1.34f,"e5eaec");
            return;
        }
        if(model!='a')Disc(16,16,7.12f,"3a01050b");
        else Disc(16,16,2.64f,"f1000206");
        for(int i=0;i<4;i++)Transform(16,16,1,1,90*i,delegate{
            if(model=='a'){
                Metal("M-1 -9.93 L1 -9.93 1 -3.1 1.81 -1.74 1.16 0 -1.17 0 -1.81 -1.74 -1 -3.1 Z",0,-9.93f,0,-3.15f,"474b4d 1b2024 010206 000000");
                Rect(-1,-12.97f,2,1.96f,"606265");
                Rect(-.95f,-12.97f,1.9f,.38f,"87898b");
            }else if(model=='b'){
                Metal("M-1 -6.94 L1 -6.94 1 -2 1.33 -1.49 1.33 0 -1.33 0 -1.33 -1.49 -1 -2 Z",0,-6.95f,0,-3.65f,"f3f4f4 a3a6a6 414549 010308");
            }else if(model=='d'){
                Rect(-1,-9.97f,2,9.97f,"03050a");
                Metal("M-1 -9 L1 -9 1 -3.04 -1 -3.04 Z",0,-9,0,-3.04f,"ffffff f9f9f9 6d7377 010409");
            }else if(model=='e'){
                Rect(-1,-5,2,5,"010206");
                Rect(-4.97f,-4.97f,1.09f,1.09f,"f9faf9");
            }else throw new FormatException(name);
        });
        Disc(16,16,model=='a'?1.98f:1.75f,"020409");
        if(model=='a'){
            Disc(16,16,1.25f,"858a8d");
            Disc(16,16,1.05f,"ffffff");
        }else Rect(15,15,2,2,"ffffff");
    }
    static void Scope() {
        switch(name){
            case "cross_middle":
                // This atlas has its centre at (16.5, 16.5), unlike the
                // other 32 px crosses whose intersection is (16, 16).
                for(int i=0;i<4;i++)Transform(16.5f,16.5f,1,1,i*90,delegate{
                    const string arm="M-.72 0 L-.72 -13.49 -.5 -14.94 .5 -14.94 .72 -13.49 .72 0 Z";
                    Stroke(arm,"7101050a",1.24f);
                    Fill(arm,"03050a");
                    Metal("M-.43 -13.99 L.43 -13.99 .43 -8.91 0 -7.58 -.43 -8.91 Z",0,-13.99f,0,-7.59f,"cccccd ffffff ffffff ffffff 7b8086");
                });
                Rect(15.8f,15.8f,1.4f,1.4f,"020409");break;
            case "cross02_c":
                // The four rotating quarter arcs meet at fixed UV cuts.
                string d="M9.07 56 C16.98 34.58 34.64 16.95 56 9.1";
                Stroke(d,"6c050910",4.07f);
                Stroke(d,"06080b",3.42f);
                Stroke(d,"42454a",1.47f);
                Stroke(d,"606268",.39f);
                break;
            case "cross04_c":
                const string target="M2.96 2.96 L41.15 41.15 61 41.15 M41.15 41.15 L41.15 61";
                Stroke(target,"070708",3.55f);
                Stroke(target,"e2e2e2",1.08f);break;
            case "add_counterx":
                // Blue LCD. The game places the number and unit separately.
                Rect(53,4,154,1,"040810");Rect(53,57,154,1,"040810");
                Rect(53,5,2,52,"040810");Rect(206,5,1,52,"030609");
                const string face="M55 5 L206 5 206 57 55 57 Z";
                Metal(face,107,5,107,57,"ae304e85 .085:ae497ecc .34:ae60a9f3 .53:ae61b3ff .73:ae579ef2 .93:ae447ecc ae365495");
                Metal(face,55,26,206,26,"e10b1326 .041:483868a9 .16:03368bfa .65:00174992 .87:2d163776 80020a2c");
                ClipTo(face,delegate{
                    Glow(63,31,26,26,"98a6eaff");
                    Glow(98,12,72,8,"3053ccff");
                });
                Line(56,5.62f,205,5.62f,"3a98ddff",.52f);
                Line(55.5f,56.58f,205.56f,56.58f,"ad122546",.67f);
                break;
            default: throw new FormatException(name);
        }
    }

    // Seven-segment scope LCD. Digit, unit, decimal and comma are independent
    // UV windows with different heights and a shared slant.
    const string LCD="c90080ff";
    static void Segment(bool upper){
        string path=upper
            ?"M0 1.53 L4.75 6.27 4.75 19.13 2.64 21.3 0 19.68 Z"
            :"M0 26.65 L2.14 24.48 4.75 26.1 4.75 39.73 0 44.47 Z";
        Fill(path,LCD);
    }
    static void LCDText(){
        if(name=="font_metrics"){
            Fill("M54 2 L57.43 2 65.49 19.88 64.93 23.79 61.62 23.79 53.57 6.2 Z M77.86 2 L81.6 2 81.15 6.49 69.85 23.79 66.48 23.79 67.07 19.88 Z M61.34 26.09 L64.64 26.09 64.03 30.1 53.32 47.8 49.74 47.8 50.1 43.86 Z M66.33 26.09 L69.51 26.09 77.14 43.85 76.78 47.8 73.24 47.8 65.74 30.1 Z",LCD);
            for(int i=0;i<2;++i)Transform(i==0?52.48f:68.68f,i==0?53:106,1,1,0,delegate{
                using(var m=new Matrix(1,0,-.091f,1,0,0))g.MultiplyTransform(m);
                Fill("M1.12 0 L26.5 0 21.58 4.8 5.94 4.8 Z M11.4 8.82 L13.83 6.14 16.18 8.82 16.18 19.81 13.83 21.8 11.4 19.81 Z",LCD);
                Segment(true);Segment(false);
                Transform(27.5f,0,-1,1,0,delegate{Segment(true);Segment(false);});
            });
            Transform(32.75f,106,1,1,0,delegate{
                using(var m=new Matrix(1,0,-.091f,1,0,0))g.MultiplyTransform(m);
                Segment(true);Segment(false);
                Fill("M5.2 19.3 L21.8 1.7 25.3 1.7 25.3 5.28 10 20.45 5.2 20.45 Z M3.1 23.2 L6.2 20.72 21.62 20.72 24.31 23.19 21.62 25.46 6.2 25.46 Z",LCD);
                Transform(27.5f,0,-1,1,0,delegate{Segment(false);});
            });
            Fill("M62.45 195 L67.2 195 66.7 200.22 61.95 200.22 Z M62.85 240 L67.66 240 66.92 248.37 63.18 252.17 61.8 252.17 Z",LCD);
            return;
        }
        int[] tops={3,54,105,156,207,261,312,363,414,466};
        string[] lit={"abcefg","cf","acdeg","acdfg","bcdf","abdfg","abdefg","acf","abcdefg","abcdfg"};
        for(int i=0;i<10;i++)At(21,tops[i],delegate{
            using(var m=new Matrix(1,0,-.091f,1,0,0))g.MultiplyTransform(m);
            string z=lit[i];
            if(z.Contains("a"))Fill("M.94 0 L26.37 0 21.54 4.84 5.79 4.84 Z",LCD);
            if(z.Contains("b"))Segment(true);
            if(z.Contains("e"))Segment(false);
            if(z.Contains("d"))Fill("M2.89 23 L5.55 20.61 21.63 20.61 24.34 23 21.63 25.42 5.55 25.42 Z",LCD);
            if(z.Contains("g"))Fill("M1.08 45.94 L5.91 41.07 21.65 41.07 26.46 45.94 Z",LCD);
            Transform(27.35f,0,-1,1,0,delegate{
                if(z.Contains("c"))Segment(true);
                if(z.Contains("f"))Segment(false);
            });
        });
    }
}
