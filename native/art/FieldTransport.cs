using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Collections.Generic;

internal sealed partial class Field : WitchCanvas {
    static void MagazineChain(bool magazine){
        float x=magazine?45.45f:64.52f,y=magazine?64.04f:64.27f,r=magazine?39.39f:49.07f;
        int n=magazine?15:16;
        float start=magazine?83.23f:-32.6f,dt=magazine?12.68f:11.2f;
        Arc(x,y,r-1.11f,start,n*dt,"bb07080e",magazine?4.7f:6.48f);
        Arc(x,y,r,start,n*dt,"090b0e",5.66f);
        Arc(x,y,r+.02f,start,n*dt,"373940",4.58f);
        Arc(x,y,r-2.67f,start,n*dt,"b8555e66",.58f);
        for(int i=0;i<n;++i){
            Transform(x,y,1,1,start+dt*(i+.5f),delegate{
                float l=(float)Math.Sin((dt-1.81)*Math.PI/360)*r;
                string d=Round(r-1.83f,-l,r+1.79f,l,.55f);
                Stroke(d,"111319",1.04f);
                Metal(d,r-2,0,r+2,0,"71777d d4d8da ffffff ffffff e4e4e0 8d8e92");
                Line(r-1.28f,-l+.92f,r+1.34f,-l+.62f,"feffffff",.48f);
            });
        }
    }
    static void Steering(){
        bool red=name.EndsWith("red");
        string rim="M33.65 80.89 C37.21 50.97 90.36 49.76 94.24 80.84 L91.42 86.38 84.29 84.21 C83.95 62.73 44.37 62.16 43.42 84.41 L36.32 86.81 Z";
        Shadow(rim,.12f,2,2.52f);Stroke(rim,"0c101a",1.82f);
        Metal(rim,64,57,64,84,red?"9e8e91 .18:703738 .39:300a0d 731a18 4d0909 290607":
                                      "8398b3 .18:405676 .39:0f1629 203052 111832 090d17");
        Stroke("M36.2 76 Q40.65 60.96 61.1 59.15 Q80.52 57.96 90.52 72.62",red?"bd6a68":"9cbade",.83f);
        Stroke("M43.04 76.38 C49.65 61.58 78.05 64.23 84.6 77.56","100e15",1.57f);
        for(int i=0;i<2;i++)Transform(64,0,i==0?1:-1,1,0,delegate{
            Metal("M-29.54 80.33 L-23.34 68.15 -19.28 72.64 -21.89 82.4 -25.29 85.94 Z",-30,79,-22,83,red?"340906 872023 360e10":"1b2b45 414d6c 131631");
            Stroke("M-24.12 68.36 L-19.07 72.24 M-29.06 80.31 L-25.24 84.74","0a101a",1.41f);
            Disc(-22.07f,69.65f,.7f,"f2f4ff");
        });
        string basePlate="M34.94 85.41 L42.81 82.03 Q54.41 79.44 63.53 79.51 L84.58 82.31 92.15 84.51 Q83.41 97 76.42 91.25 L71.82 98.48 56.74 99.46 51.36 91.6 Q42.77 97.7 34.94 85.41 Z";
        Shadow(basePlate,0,2.1f,2.32f);Stroke(basePlate,Carbon,1.64f);Metal(basePlate,51,80,54,94,red?"510405 8b1d1b 460d0b 18030b":"222b3d 455377 202739 0a0c15");
        string inner="M50.14 83.88 Q64.5 76.07 78.33 83.58 L77.06 88.99 Q68.28 90.09 67.46 99.6 L60.53 99.6 Q59.75 90.91 50.6 88.95 Z";
        Stroke(inner,"111b27",1.45f);Metal(inner,63,80,63,99,red?"a19993 ffffff bab6b2 f7f5ed":"8696b2 f9fdff a0c2e5 edf8ff");
        Disc(64,85.44f,6.42f,red?"48393d":"273852");Ring(64,85.44f,6.17f,"e9eeef",.71f);
        Metal(PathCircle(64,85.44f,4.78f),61,82,66,88,red?"898b93 f8f7ed e6e2df":"8ba2b6 ffffff d3ecfd");
    }
    static void AmmoGlass(){
        Glow(32.4f,38.04f,30,26,"da01040a");Glow(32.4f,38.04f,26,26,"ec010307");
        Disc(32.27f,32.52f,23.93f,"030912");
        Metal(PathCircle(32.27f,31.12f,21.76f),11,22,51,36,"81c6ec cdeafe 234769 70a9d2 396486");
        Ring(32.27f,31.12f,19.83f,"0e2842",2.4f);
        Ring(32.27f,31.12f,18.03f,"88b4d7",.56f);
        Metal(PathCircle(32.27f,29.24f,16.98f),23,14,39,44,"d2f3ff 8dbbd7 123753 102e47 436f8f a0ccee");
        Glow(34.56f,26.8f,15.77f,14.55f,"d9144058");
        Arc(32.27f,29.44f,16.33f,39,106,"e1d8f8ff",.76f,true);
        Arc(32.27f,29.44f,14.97f,213,82,"b5e3fcff",1.16f,true);
        Arc(32.27f,31.12f,21.28f,240,94,"a7ceefff",.67f,true);
        ClipTo(PathCircle(32.27f,29.24f,16.98f),delegate{Glow(24.61f,19.22f,8.4f,9.76f,"b9eaf8ff");});
        Line(20.76f,18.71f,25.99f,14.94f,"b5e9fbff",.82f,true);
    }
    static void TranslucentBadge(){
        Disc(65.54f,64.12f,30.99f,"504c5359");
        Ring(65.54f,64.12f,30.47f,"8e03050a",1.14f);
        Ring(65.54f,64.12f,28.46f,"77282c31",2.67f);
        Arc(65.54f,64.12f,30.23f,197,95,"abc4c3bf",.91f);
        Arc(65.54f,64.12f,29.89f,43,91,"b9c9c7c1",.98f);
        Glow(65.44f,39.46f,23.69f,8.78f,"afe7e4e2");
        Glow(65.54f,85.3f,27.28f,10.18f,"a4222327");
        Stroke("M37.65 66.61 L41.15 65.12 M90.69 62.63 L94.19 62.62 M48.55 41.56 L52.5 44.58 M80.36 42.12 L76.43 47.91","71626466",1.08f);
    }
    static void TransportMeters() {
        for(int i=0;i<3;i++){
            int y=19+i*41;
            Edge(Round(57.34f,y-3.27f,114.6f,y+3.26f,.81f),"090e1b","060914",.71f);
            for(int j=0;j<8;j++){
                float x=59.01f+6.85f*j;
                string d=Round(x,y-2.03f,x+5.88f,y+2.03f,.42f);
                Metal(d,x,y-2,x,y+2,j<3?"fbfeff .3:9dbdde .66:5079b0 b4e4ff":j<6?
                    "ffffff .23:b1cfef .69:82a9e3 c4eaff":"fbffff a3d4ff bde3ff ffffff");
                Line(x+.51f,y-1.42f,x+5.36f,y-1.42f,"ceffffff",.48f);
            }
            At(30.57f,22.26f+40.42f*i,delegate{
                Shadow(PathCircle(0,0,14.61f),-.44f,1.53f,2.77f);
                Disc(0,0,14.64f,"040b16");
                Metal(PathCircle(0,0,13.43f),4,-13,-5,13,"81aee2 .26:c8e9ff .48:142555 .77:4276b2 83b4f1");
                Ring(0,0,12.77f,"172138",.83f);Ring(0,0,11.38f,"0e1122",1.17f);
                Arc(0,0,13.28f,205,126,"eff6ff",.7f,true);
                Arc(0,0,11.88f,35,108,"aec4e4",.55f,true);
                Metal(PathCircle(0,0,10.48f),-5,-9,4,10,i==0?
                    "070d1d 373d41 090f19":"d6dbdb ffffff cccfd0 818994");
                if(i==0){
                    Disc(0,0,7.77f,"0a0c12");Ring(0,0,7.83f,"e5e6e3",1.18f);
                    for(int j=0;j<5;j++)Transform(0,0,1,1,j*72+36,delegate{
                        Metal("M-1.01 .41 L-1.68 -7.51 1.68 -7.51 1.01 .41 Z",-1,0,1,0,Steel);
                    });
                    Ring(0,0,4.27f,"bec1c5",.95f);Disc(0,0,1.98f,"3f4650");
                    Rivet(0,0,1.32f);
                }else if(i==1){
                    string crest="M-5.69 -6.71 L5.69 -6.71 Q6.38 3.75 0 8.84 Q-6.38 3.75 -5.69 -6.71 Z";
                    Stroke(crest,"081121",1.81f);Metal(crest,-6,-2,6,1,"242c33 6a6e71 6a6f74 aab0b5");
                    Fill("M.04 -6.71 L5.61 -6.71 Q6.09 2.71 .04 8.54 Z","88212b35");
                    Stroke("M-4.51 -5.59 L4.82 -5.59 M-4.46 -4.01 Q-4.71 1.26 -1.05 5.79","9feffaff",.61f);
                }else{
                    const string cross="M-2.41 -7.5 L2.41 -7.5 2.41 -2.41 7.5 -2.41 7.5 2.41 2.41 2.41 2.41 7.5 -2.41 7.5 -2.41 2.41 -7.5 2.41 -7.5 -2.41 -2.41 -2.41 Z";
                    Stroke(cross,"090f1a",1.2f);Metal(cross,0,-8,0,8,"626a71 252a2d 6e7478 2c3437");
                    Stroke("M-6.93 -1.84 L-1.79 -1.84 -1.79 -6.89 1.93 -6.89 M3.01 -1.84 L6.98 -1.84","abbfc1c3",.62f);
                }
            });
        }
    }
    static void TargetLock(){
        for(int i=0;i<2;i++)At(32.5f+i*70.01f,31.43f,delegate{
            string rim=PathCircle(0,0,25.44f)+" "+PathCircle(0,0,12.7f);
            Metal(rim,15,-18,-17,24,i==0?"ffe58369 ffffaf94 ffa292 fd9576":"79a3be .26:9ecbe1 .56:b1d2e6 83b5d3");
            Ring(0,0,24.8f,i==0?"ccae4a37":"b4789bb5",1);
            Ring(0,0,13.31f,i==0?"d9de7459":"d88badc2",1.08f);
            Line(-6.43f,0,6.43f,0,i==0?"ff967c":"95bad2",1.06f);
            Line(0,-6.43f,0,6.43f,i==0?"ff967c":"95bad2",1.06f);
        });
        At(184.43f,38.52f,delegate{
            for(int i=0;i<4;i++)Transform(0,0,1,1,90*i,delegate{
                Fill("M-34.41 -34.34 L-20.96 -34.34 Q-29.33 -29.47 -34.41 -20.72 Z","b9942c1f");
            });
            Ring(0,0,19.01f,"ceb2210b",12.73f);Ring(0,0,24.42f,"6ea32c19",.94f);
        });
        At(85.51f,151.52f,delegate{
            const string color="e126292a";
            Ring(0,0,25.37f,color,1.23f);Ring(0,0,12.53f,color,1.19f);
            for(int i=0;i<4;i++)Transform(0,0,1,1,90*i,delegate{
                Line(25.22f,0,(i%2==0?64:63.56f),0,color,1);
                Line(3.88f,0,7.56f,0,"9a111419",2.69f);
                Line(0,0,7.16f,0,"ece3db",.61f);
                if(i%2==0){
                    foreach(int s in new[]{1,-1})Transform(0,0,1,s,0,delegate{
                        const string piece="M38.61 2.72 L46.06 2.72 46.06 25.89 30.14 25.89 30.14 23.47 Q37.7 14.22 38.61 2.72 Z";
                        Edge(piece,"50232629","af2d3034",1.12f);
                    });
                }
            });
            Disc(0,0,3.8f,"4e0c0d0e");Ring(0,0,3.67f,"ac121618",1.08f);
        });
        Arc(311.46f,152.02f,28.76f,205.7f,38.98f,"d5f73f15",6.12f);
    }
    static void ReloadBase(){
        string basePlate="M6.07 48.51 C6 141.46 122 141.46 121.5 48.51 Z";
        Metal(basePlate,64,49,64,118,"0003050a .19:33132034 .45:9b223556 .82:dc243052 .94:ee52618a 0b0e1a");
        Arc(63.62f,60.87f,54.86f,9,162,"be070912",4.91f);
        Arc(63.62f,60.87f,53.01f,16,148,"b191909f",2.24f);
        Arc(63.62f,60.87f,52.92f,46,87,"b4d2c8ce",1.29f);
        Arc(63.62f,60.87f,49.52f,39,103,"94263058",2.17f);
        Glow(65.43f,103,30.09f,12.69f,"69647797");
    }
}
