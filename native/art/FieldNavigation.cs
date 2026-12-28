using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Collections.Generic;

internal sealed partial class Field : WitchCanvas {
    static string Round(float l,float t,float r,float b,float a){
        return "M"+Pair(l+a,t)+" L"+Pair(r-a,t)+" Q"+Pair(r,t)+" "+Pair(r,t+a)+
        " L"+Pair(r,b-a)+" Q"+Pair(r,b)+" "+Pair(r-a,b)+" L"+Pair(l+a,b)+
        " Q"+Pair(l,b)+" "+Pair(l,b-a)+" L"+Pair(l,t+a)+" Q"+Pair(l,t)+" "+Pair(l+a,t)+" Z";
    }
    static void PartnerCamera(){
        // Opaque matte and narrow frame only. The partner's video feed,
        // interlacing, distortion and animated reflections are independent.
        float z=canvasW/256f;
        Transform(0,0,z,z,0,delegate{
            string outside=Round(18.05f,40.05f,237.95f,215.95f,10.64f);
            for(int i=14;i>0;i--)
                At(2.4f,5.25f,delegate{Stroke(outside,i>8?"0a030408":"15030408",i);});
            Stroke(outside,"ac020304",.71f);
            Metal(outside,102,38,139,220,"727479 .09:4d5153 .23:27282c .49:151619 .68:333437 .87:0e1012 454749");
            string rim=Round(19.47f,41.47f,236.53f,214.53f,9.43f);
            Metal(rim,129,40,130,216,"868b8b .11:35373a .46:383b40 .64:49494c .95:161618 68696a");
            Stroke(rim,"430d1119",.56f);
            Stroke("M19.47 79.35 L19.47 50.86 Q19.47 41.47 28.9 41.47 L227.1 41.47 Q236.53 41.47 236.53 50.86 L236.53 62.22","abafb4b2",.57f);
            Stroke("M19.29 207 Q19.29 214.43 28.9 214.49 L227.1 214.49 Q236.53 214.49 236.53 206.08","6c797e87",.43f);
            string flat=Round(21.05f,43.04f,234.94f,212.97f,8.05f);
            Edge(flat,"000000","080909",.6f);
        });
    }
    static void GpsSignal(){
        if(name=="gps_arrow"){
            Rect(0,11,512,11,"353535");
            const string mark="M169.54 16.61 L185.74 1.1 185.74 11.55 207.52 11.55 207.52 21.76 185.74 21.76 185.74 31.32 Z";
            Metal(mark,180,4,180,29,"d2d2d2 909090 818181 989898 d1d1d1");
            Stroke(mark,"e6e6e6",1.24f);return;
        }
        bool glass=name=="gps_locator_d";
        const string border="M31.92 1.5 C48.88 1.5 62.5 15.07 62.5 32 C62.5 48.93 48.88 62.5 31.92 62.5 C15.06 62.5 1.5 48.93 1.5 32 C1.5 15.07 15.06 1.5 31.92 1.5 Z";
        string outline=border+" "+PathCircle(32,32,24.68f);
        if(glass){
            var field=PathCircle(32,32,25.19f);
            Metal(field,44,12,17,52,"ae47a8da .28:a01d86c4 .54:ac126bb5 .81:9e0854a5 a718488e");
            ClipTo(field,delegate{
                // Subtle wear is part of the blue radio marker.
                const string cracks="M9.21 30.14 L13.83 27.01 14.51 24.36 20.25 21.39 18.33 18.06 19.03 15.08 16.79 11.91 M18.27 18.07 L15.04 19.25 14.4 22.88 10 24.14 M19.51 15.17 L22.15 16.31 25.11 14.33 M46.57 53.53 L47.65 48.63 51.6 43.86 49.96 42.07 52.22 37.61 55.74 35.22 M51.49 43.79 L53.85 44.72";
                At(.42f,.46f,delegate{Stroke(cracks,"6580b6d2",.86f);});
                Stroke(cracks,"84253656",.67f);
                Glow(42,14,16,16,"5852bcdc");
            });
            string arrows="M22.43 19.21 L26.26 19.21 32 28.16 37.74 19.21 41.57 19.21 32 35.25 Z M19.33 31.04 L24.15 31.04 32 43.62 39.85 31.04 44.67 31.04 32 51.78 Z";
            At(0,.54f,delegate{Stroke(arrows,"74456889",.79f);});
            Metal(arrows,23,19.21f,39,50.89f,"fffdfa e2e4e6 f8f7f6 d6dcdd");
            Stroke(arrows,"70ffffff",.32f);
        }
        Stroke(outline,"000207",1.92f);
        Metal(outline,11,9,54,55,"939697 .18:d5dadc .36:f1efeb .56:bcbfc2 .83:c0c2c6 e4e4e5");
        Ring(32,32,29.89f,"494e58",.54f);
        Ring(32,32,25.22f,"686d73",.79f);
        Arc(32,32,29.14f,194,88,"edffffff",.7f,true);
        Arc(32,32,25.96f,26,74,"b9ffffff",.46f,true);
    }
    static void Waypoint(){
        var type=name.Substring("gpsicons_".Length).Split('_')[0];
        bool large=name.Contains("_large"),orange=name.EndsWith("_orange");
        bool green=name.EndsWith("_green")||(type=="pai"&&!large);
        bool inBlack=type=="assassinate"||type=="defend"||type=="destination"||type=="destroy"||
                     type=="extraction"||type=="hostage"||type=="pai";
        float scale=large?2.54f:1;
        float center=large?63.9f:inBlack?31.66f:32.55f;
        Transform(center,center,scale,scale,0,delegate{
            string dark="25465c",light="7cbbd6";
            if(large){dark="1b3146";light="82a4c6";}
            if(orange){dark="5e300a";light="ff960d";}
            if(green){dark="134316";light="67c15e";}
            if(type=="mmg"){dark="513a0d";light="ceb255";}
            if(type=="objectives"){dark="0b4536";light="46d5ad";}
            if(type=="switch"){dark="601f22";light="dc888b";}
            if(type=="dockvolume"){dark="45301c";light="c39974";}
            if(type=="vehicules"||type=="riotshield"){dark="101c45";light="5f95d7";}
            if(!large){
                Glow(0,.61f,30,30,inBlack?"524d7ab2":"9a080e14");
                Glow(0,0,26.61f,26.61f,"9b"+dark);
            }
            Disc(0,0,21.14f,"040810");
            Metal(PathCircle(0,0,20.49f),-5,-20,6,20,
                  dark+" .08:"+light+" .19:ffffff .31:"+light+" .48:"+dark+" .58:"+light+" .84:"+light+" "+dark);
            Ring(0,0,19.81f,dark,.53f);
            Arc(0,0,19.33f,191,103,"d9ffffff",.75f,true);
            Arc(0,0,19.33f,302,40,"84ffffff",.61f,true);
            Arc(0,0,19.33f,45,79,"7cfdf8c4",.41f,true);
            for(int i=0;i<4;i++)Transform(0,0,1,1,i*90,delegate{
                Line(0,-20.71f,0,-15.86f,"101519",.71f);
                Line(.53f,-19.79f,.53f,-16.11f,"74ffffff",.36f);
            });
            string face=PathCircle(0,0,16.58f);
            Metal(face,-4,-16,4,16,large?"dcdcdc .22:ffffff .53:f2f2f2 .82:c0bfc0 a0a0a0":
                                               "aac4cc .23:fdffff .46:dddfdb .71:afb6bc 859094");
            Ring(0,0,16.84f,dark,1.04f);
            Arc(0,0,15.77f,195,103,"edffffff",.75f);
            ClipTo(face,delegate{MapMark(type);});
            if(type=="pai"&&!large){
                Disc(0,0,16.61f,"7731db27");Ring(0,0,18.75f,"9140e545",1.58f);
            }
        });
    }
    static void MapInk(string d){
        At(.18f,.55f,delegate{Stroke(d,"b6ffffff",1.21f);});
        Stroke(d,"1a1b1f",1.16f);
        Metal(d,-5,-11,5,12,"868788 .29:787a7a .72:4d5153 303337");
    }
    static void MapMark(string type){
        switch(type){
            case "assassinate":
                Ring(0,0,11.74f,"15171a",2.43f);
                Ring(0,.32f,11.67f,"474b4d",1.86f);
                Disc(0,0,3.54f,"2d3233");
                Metal(PathCircle(0,.17f,3.16f),0,-2.61f,0,3.18f,"383838 777b7b 56595b");break;
            case "defend":
                MapInk("M0 -12.06 C-3.57 -9.83 -6.13 -10.29 -10.48 -10.11 L-10.63 -4.46 Q-10.44 9.02 0 13.42 Q10.44 9.02 10.63 -4.46 L10.48 -10.11 C6.13 -10.29 3.57 -9.83 0 -12.06 Z");
                Fill("M0 -11.3 L0 12.62 Q9.85 8.29 10.05 -4.14 L9.96 -9.37 Q4.24 -9.21 0 -11.3 Z","19141416");break;
            case "destination":
                MapInk("M-9.83 16.71 L-9.83 -9.42 C-4.1 -13.49 .82 -3.32 9.26 -8.67 L9.26 2.26 C2.76 6.43 -3.72 -1.68 -7.33 1.77 L-7.33 16.72 Z");
                Stroke("M-7.77 -7.97 C-2.52 -10.08 1.15 -3.23 7.72 -5.93","609c9e9d",.61f);
                Line(-9.18f,-9,-9.18f,13,"828887",.62f);break;
            case "destroy":
                Fill("M-14.34 6.55 L-8.58 8.42 -14.26 -3.81 -6.37 5.34 -10.17 -12.37 -4 5.79 -2.29 -16.49 -1.92 4 5.13 -17.91 .29 2.72 13.46 -14.65 2.68 4.12 17.14 -7.13 5.9 5.15 19.04 .41 5.73 7.02 18.65 8.24 4.39 9.39 13.25 14.19 2.65 11.57 6.47 18.37 -1.33 11.48 -3.06 16.41 -5.61 11.94 -13.08 14.99 -9.27 10.7 Z","222227");
                Fill("M-9.32 6.08 L-5.73 7.86 -6.53 3.41 -4.25 7.4 -1.21 2.61 -1.05 6.78 4.56 5.49 .85 8.39 7.17 9.18 -.55 9.27 -2.16 12.62 -3.78 9.46 -9 11.21 -6.16 8.55 Z","9d9ba0");
                Disc(8,-9.21f,1.01f,"38383d");Disc(10.49f,3.31f,.91f,"171820");Disc(-7.48f,-8.41f,.84f,"282a30");break;
            case "hostage":
                MapInk("M-3.46 -12 L3.46 -12 3.46 -3.5 12 -3.5 12 3.5 3.46 3.5 3.46 12 -3.46 12 -3.46 3.5 -12 3.5 -12 -3.5 -3.46 -3.5 Z");break;
            case "extraction":
                MapInk("M-13 3 C-12.31 -.34 -9.08 -2.24 -4.21 -2.24 L-4.21 -5.82 -1.81 -5.82 -1.81 -2.25 2.55 -.66 10.22 -1.45 11.07 -4.13 12.36 -4.13 12.36 1.92 10.93 1.92 10.17 .22 3.68 .15 Q4.4 4.02 .29 5.19 L-10.06 5.2 Z");
                Stroke("M-3.06 -5.42 L-3.06 -8.06 M-16.2 -8.06 L12.88 -8.06 M-7.91 5.16 L-7.91 7.63 M-.92 4.83 L-.92 7.66 M-11.11 7.68 L2.15 7.68","282a2d",1.08f);
                Fill("M-11.37 2.01 Q-10.08 -.73 -6.36 -1.08 L-7.04 1.93 Z","a3e6e8e8");
                break;
            case "coopsnipe":
                Ring(0,0,9.98f,"20252a",1.49f);
                for(int i=0;i<4;++i)Transform(0,0,1,1,90*i,delegate{Line(0,-16,0,-4,"20252a",1.42f);});
                Disc(0,0,.91f,"262a30");break;
            case "objectives":
                Stroke("M1.11 -13.66 L1.11 13.75 M-1.42 -13.66 L-1.42 13.75","5d6164",1.05f);
                MapInk("M7.72 -6.14 L4.84 -3.87 Q1.68 -8.51 -3.37 -5.9 Q-5.09 -4.25 -2.38 -2.99 L3.42 -1.03 C10.71 1.3 8.09 10.31 .45 10.27 Q-5.23 10.78 -8.19 6.68 L-5.16 3.67 Q-1.43 7.67 2.91 5.96 Q6.33 3.87 1.53 2.26 L-3.03 .79 C-12.58 -2.34 -6.78 -11.52 1.31 -10.03 Q5.51 -9.58 7.72 -6.14 Z");break;
            case "dockvolume":
                Ring(0,-10.51f,2.52f,"393639",1.23f);
                Stroke("M0 -8.29 L0 11.17 M-4.5 -6.42 L4.5 -6.42 M-10.83 5.43 Q0 16.4 10.83 5.43","2a3036",1.96f);
                Fill("M-11.68 3.06 L-6.46 4.07 -10.85 8.55 Z M11.68 3.06 L6.46 4.07 10.85 8.55 Z","343439");break;
            case "mmg":
                for(int i=-1;i<=1;i++)At(i*6,0,delegate{
                    MapInk("M-2.07 16 L-2.07 -1.76 -1.45 -3 -1.4 -8.22 Q-1.06 -12.36 0 -13.24 Q1.06 -12.36 1.4 -8.22 L1.45 -3 2.07 -1.76 2.07 16 Z");
                    Line(-1.11f,-2.1f,-1.11f,14.2f,"8bdbd9cd",.56f);
                });break;
            case "riotshield":
                MapInk("M-7.21 -9.69 L7.24 -9.69 7.24 1.49 Q7.21 7 0 12 Q-7.14 7.04 -7.21 1.49 Z");
                Stroke("M-5.81 -.36 L5.86 -.36 M.11 -.38 L.11 10.59","6648404a",.8f);
                Rect(-5.28f,-7.42f,10.48f,1.36f,"272c36");break;
            case "stepjump":
                MapInk("M-9.44 -10 L-1.58 -10 -1.58 -.19 Q2.46 5.43 7.16 6.76 L8.61 9.67 -3.74 9.67 -5.53 7.69 -5.53 9.67 -9.44 9.67 Z");
                Fill("M3.08 2.51 L3.08 -3.49 .93 -3.49 5.12 -10.58 9.55 -3.49 7.19 -3.49 7.19 2.51 Z","575b63");break;
            case "vehicules":
                Ring(0,0,10.86f,"343439",2.47f);
                for(int i=0;i<5;i++)Transform(0,0,1,1,72*i,delegate{Stroke("M0 -9.77 L0 -2","434750",3.17f);Disc(0,-7.11f,1.19f,"d5d9de");});
                Disc(0,0,4.59f,"686d73");Disc(0,0,2.91f,"d0d5d9");break;
            case "switch":
                MapInk("M-7.32 -8.42 L-1.68 -8.42 C-4.88 -16.65 5.01 -16.65 2.32 -8.42 L8.54 -8.42 8.54 -3.64 C1.33 -6.44 1.33 4.27 8.54 1.61 L8.54 8.24 2.12 8.24 C5.29 15.26 -4.18 15.26 -1.76 8.24 L-7.32 8.24 -7.32 1.5 C-14.27 4.13 -14.27 -5.62 -7.32 -3.77 Z");break;
            case "pai":
                MapMask();break;
            default:throw new FormatException(name);
        }
    }
    static void MapMask(){
        string bone="M0 -16.88 C12.64 -16.88 16.54 -9.93 14.19 6.84 L9.8 9.79 7.09 15.23 0 17.28 -7.09 15.23 -9.8 9.79 -14.19 6.84 C-16.54 -9.93 -12.64 -16.88 0 -16.88 Z";
        Metal(bone,-15,-4,15,2,"524e4a a9a8a2 e1dfd7 fbfaf3 a3a29f 686864");
        Stroke(bone,"28282b",.73f);
        for(int i=0;i<2;++i)Transform(0,0,i==0?1:-1,1,0,delegate{
            string socket="M-1.11 -1.12 Q-2.02 -4.69 -11.37 -4.45 Q-15.06 -2.37 -12.72 3.13 Q-11.12 5.84 -7.49 5.16 Q-2.12 4.33 -1.11 -1.12 Z";
            Metal(socket,-8,-4,-8,5,"060608 161618 343437 171619");
            Stroke(socket,"171616",.4f);
            Stroke("M-12.65 -4.28 Q-7.44 -6.03 -2.65 -3.09 M-11.91 5.48 L-7.04 6.32 -4.22 4.81","d8dad7",.61f);
            Fill("M-14.54 1.99 L-11.24 6.46 -6.33 7.13 -4.08 11.46 -6.16 14.46 -8.45 10.64 -10.33 9.38 -12.92 8.53 Z","7a2c2d30");
            Stroke("M-3.13 15.44 L-3.47 9.29 -4.97 7.47 -3.43 5.74 M-8.61 -14.52 L-6.64 -10.55 -7.26 -9.45 -4.42 -6.13 M-12.84 -11.4 L-11.21 -6.53","7d414140",.48f);
            Fill("M-3.7 -16 L-1.15 -10.94 -2.04 -5.84 -.22 -3.18 0 -16.6 Z","4d555355");
        });
        Fill("M0 3.01 L2.21 7.63 1.41 8.83 0 8.09 -1.41 8.83 -2.21 7.63 Z","242226");
        Stroke("M-.15 -16 L.2 -5.12 M0 10.88 L0 16.1","b8656060",.39f);
    }
    static void MapSkull(){
        // Monochrome additive GPS overlay.
        Transform(-40.35f,-38.76f,1.63f,1.61f,0,delegate{
            string shape=Cranium+" "+Sockets;
            Metal(shape,37,48,92,55,"2b3031 9a9a9a f1f1f1 ffffff ffffff eaeaea a5a5a5 676767");
            ClipTo(shape,delegate{
                Stroke("M39.88 60.16 Q47.44 50.11 58.55 58.16 L60.98 60.77 Q64.66 55.68 68.47 60.28 Q75.38 52.22 86.14 58.04 M42.38 73.06 L55.56 77.55 57.51 87.41 M72.67 87.92 L76.15 79 87.35 74.16","929292",1.3f);
                Stroke("M40.33 73.75 L46.15 83.19 51.72 86.21 56.52 91.25 72.71 91.25 81.1 83.22 88.62 77.71","676767",1.21f);
                for(int i=0;i<5;i++)Line(56+i*4.62f,89,57+i*4.62f,100,"353535",.97f);
                Stroke(Sockets,"757575",1.84f);
            });
        });
    }
}
