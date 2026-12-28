using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Collections.Generic;

internal sealed partial class Field : WitchCanvas {
    static void ChuteWheel(){
        for(int i=0;i<3;i++){
            int count=i==0?3:2;
            Transform(64,62,1,1,i==0?0:i==1?-90:90,delegate{
                for(int j=0;j<count;j++){
                    float y=i==0?-46.42f+8.28f*j:-40.53f+8.31f*j;
                    At(0,y,delegate{
                        const string v="M-11.21 10.01 L0 -.53 11.21 10.01 9.56 14.19 0 5.29 -9.56 14.19 Z";
                        Shadow(v,.64f,1.58f,2.38f);Stroke(v,"37373b",1.3f);
                        Metal(v,-4,.64f,2,13.41f,"b7b7b7 ffffff e0e0df 90918c");
                        Fill("M0 .11 L10.86 10.27 9.46 13.77 0 5.23 Z","2a2f3445");
                        Stroke("M-10.23 10.23 L0 .87 10.28 10.23","fffef6",.81f);
                    });
                }
            });
        }
        foreach(float x in new[]{58.14f,69.61f}){
            string d=Round(x-2.27f,86.6f,x+2.27f,100.63f,1.25f);
            Shadow(d,.55f,1.4f,2.26f);Stroke(d,"27282d",1.12f);
            Metal(d,x,86.6f,x,100.63f,"fafafa d6d6d3 868789");
            Line(x-1,87.66f,x-1,99.64f,"acfffdf7",.61f);
        }
    }
    static void RopeWheel(){
        for(int i=0;i<2;++i)Transform(65.93f,i==0?7.34f:117.66f,1,i==0?1:-1,0,delegate{
            const string d="M0 .26 L17.15 17.76 9.23 17.76 9.23 30.96 -9.23 30.96 -9.23 17.76 -17.15 17.76 Z";
            Shadow(d,0,.68f,1.19f);Stroke(d,"0d1017",2.63f);
            Metal(d,-7,4,4,30,"ffffff eeece9 c0c1c0 f5f5f2");
            Fill("M0 2.71 L13.07 16.03 7.72 16.03 7.72 26.95 0 19.66 Z","a3a4a3");
            Stroke("M-14.28 16.29 L.07 1.94 14.33 16.29 7.67 16.29 7.67 29.42 -7.67 29.42 -7.67 16.29 Z","ffffff",1.18f);
        });
    }
    static void RetainOrder(){
        if(name=="wheel_needle01"){
            Disc(16,16,14.01f,"101518");
            Metal(PathCircle(16,16,13.43f),4,7,26,25,"e5fcf9 d6e6e5 4f6467 929f9f fdfffc 889399");
            Ring(16,16,11.31f,"51615f",.59f);
            Metal(PathCircle(16,16,10.94f),12,5,21,26,"617679 94a3a4 abbab7 d1e5df");
            Arc(16,16,10.2f,286,136,"87818d8f",.54f,true);
            Arc(16,16,12.67f,194,81,"deffffff",.57f,true);return;
        }
        if(name=="wheel_orders_contour_red"){
            Ring(65.06f,63.79f,56.39f,"040508",3.13f);
            Ring(64.46f,63.9f,49.12f,"b8050406",.94f);
            for(int i=0;i<4;i++)Transform(64.54f,63.77f,1,1,90*i,delegate{
                Fill("M-3.32 -49.45 L4.05 -49.45 .46 -55.55 Z","050508");
                Stroke("M-31.45 -33.54 L-7.57 -9.93 M7.57 -9.93 L31.45 -33.54","bd21060b",.95f);
                Arc(0,0,46.24f,226.98f,86.04f,"630f090a",.85f);
                Arc(0,0,44.38f,231.37f,71.25f,i==0?"70720306":"1b720306",1.07f);
                Arc(0,0,42.96f,233.14f,66.94f,i==0?"62870505":"1d870505",.99f);
                Arc(0,0,14.49f,239.34f,61.32f,"ab670405",1.16f);
            });
            return;
        }
        if(name=="wheel_bg_name"){
            string visor="M67.2 45.31 C70.12 83.44 92.92 103.22 131.69 103.22 C169.88 103.22 190.26 82.4 194.69 45.31 Z";
            Metal(visor,79,45,79,104,"00041021 .26:10000b1c .52:83000e2d .71:e5000f30 .83:f839455c fb15151d");
            ClipTo(visor,delegate{
                const string curve="M70.01 58.22 C76.65 84.28 99.03 98.55 131.69 98.55 C165.05 98.55 186.66 79.69 191.12 58.22";
                Stroke(curve,"d1000209",8.44f);
                At(0,-3.15f,delegate{Stroke(curve,"c5c6c3c8",3.54f);});
                At(0,-6.76f,delegate{Stroke(curve,"a1525b73",2.4f);});
                At(0,-1.62f,delegate{Stroke(curve,"bc696574",.89f);});
                At(0,.66f,delegate{Stroke(curve,"fb010309",1.63f);});
            });
            return;
        }
        // Partner order marker uses a blue or a red mask over the same skull.
        bool blue=name.EndsWith("blue");
        string dark=blue?"0b1d2c":"260a0c",lit=blue?"82c9ec":"e45b5b";
        const string collar="M7.68 42.97 L14.84 40.12 22.56 41.33 38.41 40.93 50.35 37.05 53.09 41.35 49.76 45.36 31.32 49.86 17.01 47.15 Z";
        Shadow(collar,.44f,.67f,1.12f);
        Edge(collar,dark,"040710",.62f);
        Stroke("M10.26 43.01 L16.24 41.9 24.7 47.13 M40.43 47.11 L48.73 40.69 49.8 38.46",lit,1.18f);
        At(30.47f,32.14f,delegate{
            const string skull="M-12.31 7.72 L-14.59 .33 C-14.69 -11.18 -8.13 -16.32 .43 -16.36 Q13.26 -15.95 14.02 -1.05 L12.41 7.21 9.72 11.77 4.63 15.78 -.18 16.66 -6.99 15.54 -9.08 9.48 Z";
            Stroke(skull,"090b0e",1.67f);Fill(skull,lit);
            ClipTo(skull,delegate{
                for(int i=0;i<2;i++)Transform(0,0,i==0?1:-1,1,0,delegate{
                    Fill("M.4 -.43 L5.25 -2.05 11.98 -3.72 10.38 2.41 7.47 4.37 3.42 3.42 Z M4.14 -13.49 L11.32 -8.76 12.06 -5.34 6.31 -8.44 2.85 -6.32 1.97 -7.64 Z M5.32 5.58 L9.78 4.96 13.37 2.13 10.09 8.29 6.9 9.09 Z M6.12 10.23 L9.32 10.16 7.37 15.94 5.1 16.32 Z",dark);
                    Stroke("M.51 -14.72 L4.18 -10.99 8.11 -11.1 M2.19 -6.01 L6.19 -3.8 10.26 -5.06 M11.44 1.84 L12.63 -.56 12.26 -3.39",dark,.84f);
                    Stroke("M.88 -7.61 L3.21 -5.94 6.73 -6.19 9.14 -5.57 M5 1.78 L9.16 .3","98ffffff",.58f);
                    for(int j=0;j<3;j++)Line(1.11f+1.79f*j,10.42f,1.5f+1.46f*j,15.77f,dark,.72f);
                });
                Fill("M0 .73 L3.4 7.92 .92 7.67 .03 6.12 -.83 7.82 -3.48 8.07 Z",dark);
                Stroke("M-5.73 13.31 L0 13.71 5.71 13.36",dark,.77f);
                Stroke("M-10.13 -12 C-4.99 -16.02 4.51 -16.76 8.75 -12.37","81ffffff",.67f);
            });
        });
    }
    static void Attachment(bool mounted){
        if(mounted){
            const string baseplate="M1.79 34.93 Q51.81 -14.48 126.18 34.9 L101.02 59.53 C83.42 41.52 44.37 41.52 26.83 59.53 Z";
            Stroke(baseplate,"060a0d",3.41f);
            Metal(baseplate,64,10,64,60,"475468 8d98a9 d4e0ea f8fafd dee7ed 65707c");
            ClipTo(baseplate,delegate{
                Stroke("M6 35.05 Q56 -10.87 121.72 35.05 L101.21 55.26 Q64 31.32 26.1 55.26 Z","788392a5",1.33f);
                Glow(40,38,33,23,"f9ffffff");Glow(92,35,29,25,"bcffffff");
            });
            Transform(22.18f,21.88f,1,1,10.32f,delegate{
                const string part="M0 -5.5 L4.17 -5.5 4.17 -7.08 17.12 -7.08 18.37 -8.97 26.8 -8.97 26.8 -7.6 68.5 -7.6 71.06 -5.99 81.55 -5.99 83.05 -3.64 83.05 5.52 80.67 6.86 73.11 6.86 70.34 10.36 4.47 9.94 3.02 7.07 0 7.07 Z";
                Shadow(part,1,1.9f,2.1f);Stroke(part,Carbon,1.76f);
                Metal(part,30,-8.12f,30,10.19f,"0d1318 3b424d 101319 060810 292e33 5a5d60 1a1e23");
                Stroke("M11.07 -6.12 L62.42 -6.12 M22.67 -4.43 L70.11 -4.43","a6b0bd",.84f);
                for(int j=0;j<12;j++){
                    float x=17.36f+4.32f*j;
                    At(x,0,delegate{
                        Stroke("M0 -4.48 Q5.02 .69 1.17 8.29","060a11",2.63f);
                        Stroke("M0 -4.48 Q4.69 .69 .82 8.29","42464b",1.23f);
                        Stroke("M0 -4.48 Q2.61 -1.86 2.21 1.29","bec2c4",.5f);
                    });
                }
                Line(71.11f,-5.34f,71.11f,7.23f,"121721",1.37f);
                Rivet(75.31f,4.52f,3.55f);
                Line(6.76f,-6.99f,6.76f,8.51f,"79838f",1.08f);
                Line(11.02f,-8.13f,11.02f,7.58f,"1e2228",1.06f);
            });
        }else Transform(40.61f,15.46f,1,1,22.94f,delegate{
            const string part="M0 -1.43 L28 -2.04 30 -3.74 40.12 -4.08 42.07 -7.1 71 -7.1 74.4 -8.76 82.96 -8.76 Q90.1 .43 83.73 8.65 L74.39 8.65 71.12 7.05 41.48 7.05 39.91 4.16 29.27 4.16 27 2.35 0 1.61 Z";
            Shadow(part,.54f,1.37f,2.26f);Stroke(part,"31241a",1.56f);
            Metal(part,10,-7.41f,10,8.65f,"996744 fcf4d7 f5d8a2 b8905f 795832 312115 b08e63");
            Stroke("M1.29 -.81 L25.74 -.94 M30.14 -2.7 L40.99 -2.7 M45 -5.96 L79.86 -5.96","fff1cd",.95f);
            for(int j=0;j<10;j++){
                At(44.39f+j*3.13f,0,delegate{
                    Stroke("M0 -6.46 Q-4.77 -.17 0 6.46","5a4025",1.7f);
                    Stroke("M.57 -6 Q-2.03 -2.59 -1.42 .9","edffebcc",.87f);
                });
            }
            Oval(79.9f,-8.1f,6.63f,16.26f,"422819");Oval(81.25f,-6.57f,4.41f,13.07f,"ab814e");
            Stroke("M85.19 -6.79 Q80.43 0 84.9 6.89","ffe7c2",1.32f);
        });
    }
    static void SelectedWheel() {
        // This alternate sheet has different artwork and extents from the
        // four main slots, including the bundled charge and long projectile.
        Transform(68.64f,69.64f,1.24f,1.02f,19.96f,Rifle);
        Transform(54.42f,111.18f,.94f,1.02f,14.48f,delegate{At(-56.01f,-110.23f,Pistol);});
        Transform(135.34f,132.54f,1,1,-17.32f,delegate{
            const string upper="M0 -4.63 L2.37 -5.29 6.35 -3.97 8.13 -7.19 40.62 -7.19 41.81 6.36 9.3 6.36 8.07 5.08 .48 4.89 Z";
            Shadow(upper);Stroke(upper,Carbon,1.81f);
            Metal(upper,3,-7.21f,3,6.53f,Nickel);
            Line(11.17f,-6.32f,11.17f,5.51f,"30333a",2.13f);
            Stroke("M10 -4.73 L38.91 -4.73","f5f4ed",1.07f);
            const string rocket="M-.2 9.16 L20.92 9.16 22.45 7.27 43.55 7.27 63.53 14.43 43.55 21.01 22.45 21.01 20.92 19.42 -.2 19.42 Z";
            Shadow(rocket);Stroke(rocket,Carbon,1.94f);
            Metal(rocket,3,7.26f,3,21.4f,Nickel);
            Stroke("M2.71 11.27 L44.9 11.27 54.83 13.51","f3f5ef",1.19f);
            Stroke("M20.87 9.21 L20.87 19.34 M42.99 7.41 L42.99 20.27","393944",1.08f);
        });
        Transform(89.82f,159.95f,1,1,-6,delegate{
            for(int i=0;i<3;i++)At(1.23f*i,i*8,delegate{
                const string tube="M0 0 L54 0 Q64 4.82 54 9 L0 9 Z";
                Shadow(tube,.46f,.66f,1.07f);Stroke(tube,Carbon,1.91f);Metal(tube,1,0,1,9,Nickel);
                Disc(0,4.46f,5.15f,"1c2226");Disc(0,4.46f,4.28f,"b7b7b5");Ring(0,4.46f,2.7f,"35373a",1.18f);
            });
            foreach(float x in new[]{24f,42.22f})At(x,0,delegate{
                const string wrap="M0 -.57 L5.86 -.57 Q10.91 10.98 7.58 25.85 L1.56 25.85 Q4.73 12.48 0 -.57 Z";
                Stroke(wrap,"181521",1.36f);Metal(wrap,0,0,0,25.79f,"b7bab9 f8faf6 86878a dbdee2");
            });
        });
    }
}
