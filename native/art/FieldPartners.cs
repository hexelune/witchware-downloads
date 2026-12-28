using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Collections.Generic;

internal sealed partial class Field : WitchCanvas {
    const string Steel="252b34 a3a6a6 f3f1ed d0d0cf 6b6d72 353842";
    const string Leather="151822 .16:4e5053 .31:363535 .53:1f1f22 .78:101116 2e3135";
    static void Briefcase(){
        const string body="M37.92 37.12 L54.19 35.59 54.83 32.89 84 30.87 86.21 33.74 93.41 34.04 93.41 75.95 70.34 79.64 68.39 77.95 58.22 79.29 56.53 81.68 42.64 84.9 37.87 82.4 Z";
        Shadow(body,.63f,.99f,1.3f);
        Stroke(body,Carbon,1.52f);
        Metal(body,38,51,93,45,"53555a .059:1c1b22 .125:3c3b3c .205:76777b .84:9a9998 b5b3b0");
        Stroke("M42.67 84.08 L42.67 39.09 93 34.68 M38.23 37.8 L42.67 39.09","303139",1.33f);
        Stroke("M43.74 83.44 L43.74 40.13 92.5 35.57 M39.09 37.53 L54.1 36.22","e3e3df",.82f);
        Stroke("M49.08 43.26 L88.79 39.46 88.79 72.62 49.08 78.81 Z","5a4a4b4c",.7f);
        Stroke("M51.58 48.51 L82.3 44.67 82.3 68.44 51.58 72.93 Z","a3c6c5c6",.58f);
        Fill("M54.37 35.82 L83.01 33.91 81.59 41.03 57.96 43.29 Z","161922");
        Stroke("M54.22 40.26 L54.22 34.69 Q54.44 32.85 56.32 32.67 L81.19 30.93 Q84.31 30.75 84.31 33.09 L84.31 38.12","12151a",3.42f);
        Stroke("M54.22 40.26 L54.22 34.69 Q54.44 32.85 56.32 32.67 L81.19 30.93 Q84.31 30.75 84.31 33.09 L84.31 38.12","dbdbd8",1.86f);
        Line(59,34.41f,78.64f,33.02f,"7a858e",.82f);
        const string cross="M63.34 51.87 L69.44 51.04 69.44 56.08 74.38 55.26 74.38 61.14 69.44 61.83 69.44 67.23 63.34 68.12 63.34 62.68 58.34 63.28 58.34 57.43 63.34 56.84 Z";
        Shadow(cross,.65f,.73f,.98f);Metal(cross,61,51,68,67,"e6e5e3 ffffff ececeb");
        Stroke(cross,"f8fbff",.52f);
        Rivet(46.43f,43.53f,1.09f);Rivet(90.16f,39.27f,1.09f);
    }
    static void BuddyMasks(){
        const string front="M38.56 57.5 Q39.97 39.82 56.18 39.72 Q65.92 40.39 65.12 54.27 L63.96 68.24 Q60.43 81.09 42.11 82.14 Q39.26 75.8 38.56 57.5 Z M40.33 60.23 Q42.53 57.77 45.08 59.16 L44.82 63.81 41.6 64.23 Z M50.58 58.13 Q56.12 55.74 59.61 57.74 Q60.09 63.27 53 63.18 Q49 62.32 50.58 58.13 Z";
        const string rear="M61.2 50.12 Q65.3 27.77 84.24 31.52 Q98.86 35.61 97.08 58.18 Q93.89 73.24 67.52 76.31 Q62.31 73.38 61.2 50.12 Z M62.85 51.38 L68.15 50.29 66.86 54.87 62.94 55.18 Z M71.88 50.72 Q79.89 45.46 82.68 52.48 Q80.34 56.51 73.86 55.11 Z";
        foreach(string d in new[]{front,rear}){
            Shadow(d,.2f,.94f,.99f);Stroke(d,"121419",1.62f);
            Metal(d,53,39,62,81,"989ba2 .24:d7d8d8 .54:fefffa .79:c0bebd 71737a");
            Stroke(d,"bfbec3",.39f);
        }
        Stroke("M42.18 77.93 Q55.85 77.45 61.37 71.53 M65.29 70.21 Q85.09 70.63 94.84 58.37 M42.96 48.49 Q50.12 38.82 60.34 42.18 M70.34 35.69 Q82.39 27.98 91.25 37.66","deffffff",.86f);
        Stroke("M47.61 56.54 L45.66 66.3 49.16 66.84 M68.94 49.12 L67.63 57.74 71.26 58.32","793e434a",.64f);
    }
    static void RiotShield() {
        const string shield="M40.47 23.88 L42.64 18.39 45.97 17.68 79.18 17.68 82.8 20.48 86.37 87.37 Q76.43 72.57 63.37 76.12 Q54.87 78.04 50.23 84.31 L43.78 84.31 Z";
        Shadow(shield,-1.23f,1.54f,2.77f);
        Stroke(shield,"111218",1.38f);
        Metal(shield,42,55,84,53,"31373f .12:0b1014 .35:14161a .56:1d1f24 .87:434850 848b90");
        Stroke("M80.44 19.47 L82.26 22.31 85.88 86.62 M49.8 18.52 L76.94 18.52","a1d9e2e8",.86f);
        Stroke("M45.74 81.23 L42.24 22.78 44.52 18.63 M77.54 21.74 L79.61 48.19 M80.42 51 L81.91 73.29","68616a75",.71f);
        string glass="M52.86 31.06 L78.87 30.11 79.47 38.42 53.38 39.52 Z";
        Stroke(glass,"060b11",2.86f);Metal(glass,52,35,79,34,"a2a3a8 f4f6fb eae8e6 999aa3");
        Stroke("M53.08 32.19 L78.24 31.38 M68.19 38.01 L71 32.14","c5ffffff",.79f);
        for(int i=0;i<2;i++)At(60.79f+i*6.28f,46.6f,delegate{
            Stroke("M4.6 .1 L.8 .27 0 .99 1.03 1.94 3.78 1.86 4.65 2.71 3.93 3.91 .11 4.13","ebeae7",.92f);
        });
        Stroke("M78.38 47.15 Q77.99 45.66 75.3 46.69 Q73.22 47.5 74.31 49.29 Q75.09 50.61 78.31 49.43","ebeae7",1);
        Stroke("M60.75 65.46 L57.18 57.83 53.88 56.07 56.49 52.6 M56.91 57.63 L59.41 55.33 M47.81 24.3 L50.27 28.77 M79.13 62.29 L80.06 58.74","69677481",.41f);
        foreach(float x in new[]{48.34f,78.49f}){Rivet(x,24.09f,.99f);Rivet(x+2.01f,71.45f,.99f);}
    }
    static void Chute(){
        const string canopy="M35.4 52.25 C33.82 23.04 83.19 13.86 91.36 39.97 Q87.13 38.44 83.88 41.8 Q78.01 40.11 74.54 44.74 Q69.07 43.07 65.52 46.82 Q59.54 45.23 55.25 49.33 Q49.07 47.58 45.24 51.81 Q39.63 49.12 35.4 52.25 Z";
        Shadow(canopy,0,.49f,1.17f);
        for(int i=0;i<7;i++){
            float x=35.75f+9.26f*i;
            Line(x,50.96f-i*2.08f,58.74f+2.38f*i,76.95f,"10171b",1.75f);
            Line(x+.58f,50.96f-i*2.08f,59.22f+2.38f*i,76.95f,"d8e7ec",.56f);
        }
        Stroke(canopy,"0d131b",2.55f);
        Metal(canopy,37,48,88,31,"9da9b3 ffffff d1d7de fbfcfb 8797a6");
        ClipTo(canopy,delegate{
            for(int i=0;i<5;i++){
                float x=45.09f+9.48f*i;
                string seam="M61.09 25.72 Q"+Pair(42.12+i*9.01,30.23-i)+" "+Pair(x,52-i*2.53);
                Stroke(seam,"0d1d2c",1.37f);At(.8f,0,delegate{Stroke(seam,"ddfcfbff",.57f);});
            }
            Stroke("M39.34 39.72 Q56.41 19.7 78.66 28.51","f0fafbfd",.85f);
        });
        Stroke("M35.78 51.96 Q40.71 48.86 45.28 51.61 Q49.03 47.79 55.3 49.31 Q59.55 45.27 65.41 46.66 Q69.56 43.41 74.83 44.51 Q78.18 40.39 83.91 41.65 Q87.46 38.41 91.41 40.03","09111c",1.02f);
    }

    static void PushHands(){
        const string palm="M42 74.4 Q57 73.48 65.49 68.5 Q68.28 65.7 68.79 60.75 L68.29 53.55 Q68.04 49.96 72.07 43.38 L79.69 30.05 C83.38 24.36 86.31 27.01 85.65 30.22 Q90.96 27.12 90.82 34.18 Q92.74 35.82 90.23 42.39 C93 43.17 92.15 46.96 90.19 51 Q88.47 55.74 88.25 60.57 L87.07 74.11 84.9 80.4 Q71.77 73.15 59.87 77.52 L53.04 82.79 Z";
        const string far="M38.17 55.94 L51 53.14 Q56.1 51.79 57.96 48.51 L60.39 35.04 Q61.46 28.95 68.76 17.48 C69.63 16.38 71.51 16.31 72.08 17.55 Q75.27 14.99 74.73 21.23 L69.94 36.24 Q74.66 36.56 70.7 42.4 Q65.58 48.95 68.65 57.91 Q69.47 61.5 63.18 64.19 Q51.43 71.29 40.55 70.09 Q35.64 68.64 38.17 55.94 Z";
        Shadow(far);Stroke(far,Carbon,1.96f);
        Metal(far,53,43,69,55,"9b9fa5 eff1f3 fefdfb b3b5b8 575d68");
        Stroke("M71.73 18.06 L65.18 32.87 M70.26 34.87 Q62.2 46.65 57.95 48.51 M61.86 48.25 Q67.48 36.69 70.93 37.5","6b6c71",.92f);
        Stroke("M39.54 57.16 L54.27 53.4 M62.82 33.14 L69.09 20.52","ffffff",1.01f);
        Shadow(palm);Stroke(palm,"080e16",2.25f);
        Metal(palm,67,48,91,62,"888d91 d3d7dd fafbfe ffffff ecebed a2a4ad");
        Stroke("M85.97 29.45 Q86 33.26 79.12 43.05 L74.36 53.69 M90.77 33.88 C88.15 35.3 83.96 43.94 80.81 52.51 M90.56 42.25 Q88.79 43.27 85.45 51.21 L83.29 57.54 M46.23 75.58 Q59.41 75.72 65.61 71.51","85888f",.98f);
        Stroke("M70.01 53.62 Q69.45 50.13 74.06 43.21 L82.03 29.61 M51.79 77.77 Q68.89 76.49 73.42 65.55","deffffff",1.06f);
    }
    static void UpArrow(float x,float y,float s) {
        Transform(x,y,s,s,0,delegate{
            const string d="M0 -7.33 L5.3 -1.05 2.44 -1.05 2.44 7.07 -2.44 7.07 -2.44 -1.05 -5.3 -1.05 Z";
            Shadow(d,.47f,.97f,1.42f);Edge(d,"ffffff",Carbon,.7f);
        });
    }
    static void JoinHands(){
        const string wrist="M64.68 26.79 Q72.61 25.97 77.07 28.37 L77.92 50.17 Q79.13 53.71 76.24 56.06 L72.37 60.18 74.59 68.05 Q75 72.11 71.28 73.97 L65.1 76.3 Q63.07 71.3 60.92 65.62 L58.67 51.55 Q63.77 38.98 64.68 26.79 Z";
        const string lower="M39.62 45.42 L46.99 33.86 Q49.51 40.11 57.08 46.85 L60.76 55.52 65.51 49.29 C67.92 46.21 71 48.42 69 52.5 L65.51 60.29 Q65.42 63.83 69.06 65.32 L75.46 64.47 Q81.84 70.84 77.73 76.54 L74.66 75.14 Q73.37 70.18 66.64 72.19 Q64.25 74.52 61.53 71 L54.84 60.69 Z";
        Shadow(wrist);Stroke(wrist,Carbon,1.58f);
        Metal(wrist,61,44,78,45,"e3e3e1 ffffff 8a9297 434950 71777c");
        Stroke("M66.36 27.72 L76.11 29.34 M65.83 36.45 Q65.18 44.11 61.62 50.1","c8ffffff",.8f);
        Shadow(lower);Stroke(lower,"0e151c",1.52f);
        Metal(lower,48,49,56.5f,42.85f,"414950 ccd2d6 ffffff ececeb b4b6bb");
        Stroke("M46.82 37.32 Q49.81 42.34 56.06 47.09 L59.23 55.95 M50.4 54.74 L60.42 64.54 M61.55 60.01 L67.84 49.6","cbffffff",.94f);
        for(int i=0;i<4;i++)Transform(75.31f+i*.41f,57.8f+i*2.35f,1,1,29,delegate{
            var d=Round(-3.92f,-1.23f,2.52f,1.52f,1.34f);
            Stroke(d,"11171d",1.36f);Metal(d,-4,0,3,0,"f6f7f5 a6aab1 353d4c");
        });
        Stroke("M62.56 68.32 Q65.62 68.92 68.36 66.12 M71.91 70.18 L75.16 69.27","484b52",.76f);
        UpArrow(88.16f,54.64f,.95f);
    }
    static void ClimbBoot(){
        const string sole="M37.18 76.72 Q40.26 82.91 55.33 80.3 C63.99 79.89 74.78 66.78 84.74 60.92 L86.39 62.78 98.6 55.39 97.31 60.84 84.8 68.36 83.06 66.76 Q74.06 71.86 67.23 78.29 Q62.06 84.01 51.3 84.21 C43.99 84.23 35.47 82.44 37.18 76.72 Z";
        const string boot="M37.61 76.9 C37.21 70.61 41.56 68.88 48.77 68.07 Q56.38 66.97 58.04 56.6 L55.48 42.29 51.23 31.72 74.98 18.03 Q79.17 16.22 83.08 19.8 L84.84 23.92 83.24 25.68 Q86.8 36.73 90.52 41.64 Q96.73 46.84 98.34 55.08 L85.72 63.88 83.49 62.1 Q74.11 67.9 64.3 77.01 Q53.02 85.4 37.61 76.9 Z";
        Shadow(sole,1.1f,1.87f,2.52f);Edge(sole,"101317",Carbon,1.14f);
        for(int i=0;i<6;i++)Line(39+i*3.86f,79.18f,39+i*3.91f,82.01f,"747676",.48f);
        Shadow(boot);Stroke(boot,Carbon,1.8f);Metal(boot,58,43,77,69,Leather);
        Metal("M52 32.51 L74.81 18.89 Q77.96 17.43 82.09 20.64 L82.01 23.78 55.18 38.62 Z",69,20,73,28,"12151a 565961 202329 11131a");
        Metal("M38.43 75.9 Q39.53 69.45 47.65 69.38 Q53.34 69.88 56.64 74.76 Q55.94 79.62 38.43 75.9 Z",39,73,56,71,"14181c b7bfc3 f6f2ec 878688 272529");
        Metal("M86.33 44.3 L90.32 42.84 96.72 54.84 87.37 60.07 Z",87,52,96,46,"23262b 4d4e50 c2c3c4");
        Stroke("M64.67 50.9 L72.91 47.65 Q82.74 48.62 85.61 58.7 M62.09 36.56 Q65.55 41.51 78.75 42.46 M38.62 76.45 Q53.23 83.12 65.57 74.21 L82.98 60.37 96.69 54.9","ad6c7278",.86f);
        for(int i=0;i<6;i++) {
            float x=59.03f+(float)Math.Sin(.64*i)*4.41f-i*.62f,y=42.04f+i*4.77f;
            Rivet(x,y,1.44f);Rivet(x+5.23f,y-1.42f,1.32f);
            Line(x,y,x+4.09f,y+2.56f,"838688",1.01f,true);
            Line(x+4.93f,y-1.27f,x,y+3,"b4b1b2",.7f,true);
        }
        UpArrow(46.43f,51.57f,1.05f);
    }
    static void LifeKnot() {
        string[] joins={"M45.14 72.32 L55.53 61.99 Q66.94 56.15 62.04 47.76","M50.52 76 L60.87 66.53","M60.9 59.43 C53.44 54.61 56.79 40.09 65.67 42.88 Q71.96 44.25 67.44 53.64 L62.76 58.62","M64.58 53.09 L81.51 36.24","M69.22 57.62 L86.05 40.81","M68.37 54.87 Q75.47 57.75 66.44 64.02 C54.96 71.9 44.32 59.81 55.97 53.1","M56.13 51.72 Q55.25 53.7 60.45 59.32"};
        foreach(string d in joins){
            At(.97f,1.35f,delegate{Stroke(d,"65040810",10.05f);});
            Stroke(d,"080f17",8.6f);Stroke(d,"9298a2",5.91f);
            At(-.27f,-.79f,delegate{Stroke(d,"e3e3e2",4.22f);});
            At(-.56f,-1.36f,delegate{Stroke(d,"ffffff",1.1f);});
        }
        for(int i=0;i<4;i++){
            Line(71.93f+i*3,42.91f-i*3,74.77f+i*3,49.19f-i*3,"51313641",.65f);
            Line(75.1f+i*3,47.79f-i*3,78.79f+i*3,53.35f-i*3,"51313641",.65f);
        }
    }

    static void FiveSpokes(){
        // Lower section is covered by the on-screen button socket.
        ClipTo("M23 15 L110 15 110 89 89 89 Q80.75 72.68 67.58 77.51 L48.37 80.32 23 80.32 Z",delegate{
            At(65.24f,55.58f,delegate{
                Disc(.72f,1.58f,32.2f,"ae070915");Ring(0,0,31.42f,Carbon,2.1f);
                Ring(0,0,28.76f,"1c222d",5.9f);
                string rim=PathCircle(0,0,31.51f)+" "+PathCircle(0,0,26.8f);
                Metal(rim,15,-26,-13,28,"8a9099 ffffff 8a9097 d8dade fefdfd a9abb1");
                Ring(0,0,29.8f,"8dfdffff",.81f);Ring(0,0,26.86f,"d5faff",.57f);
                for(int i=0;i<5;i++)Transform(0,0,1,1,36+72*i,delegate{
                    string spoke="M-11.04 -5 Q-2.27 -12 -6.86 -26.65 L-6.7 -28.49 6.7 -28.49 6.86 -26.65 Q2.27 -12 11.04 -5 L8.6 2 -8.6 2 Z";
                    Stroke(spoke,"282e36",1.17f);
                    Metal(spoke,-7,-13,6,-14,"858e99 e8ebf0 fffefb d9d9d7 a0a1a8");
                    Stroke("M-5.86 -27 Q-.09 -12.21 -6.94 -5 M5.76 -27 Q1 -13.1 7.55 -5","c3c4c6",.69f);
                });
                Metal(PathCircle(0,0,12.51f),-10,-9,11,10,"c3c7c9 f7f7f5 babcc0");
                Disc(0,0,5.17f,"292b30");Ring(0,0,5.03f,"6c747c",.92f);
                Arc(0,0,5.81f,35,102,"ffffff",1.22f);
                for(int j=0;j<5;j++)Transform(0,0,1,1,36+72*j,delegate{
                    Disc(0,-9.6f,2.34f,"5c656e");Disc(.22f,-9.05f,1.63f,"d7dce0");
                    Disc(.41f,-8.84f,1.14f,"fefefc");
                });
                Arc(0,0,30.73f,210,107,"ffffff",.84f);
            });
        });
    }
    static void Exchange(bool small){
        if(!small)Transform(151.28f,-67.12f,-.986f,.946f,0,Pistol);
        else Transform(56.24f,13.43f,-.864f,.989f,-15,delegate{At(-56,-110,Pistol);});
        string arrow="M0 0 L6.19 -3.64 6.19 -1.12 28.56 -1.12 28.56 1.12 6.19 1.12 6.19 3.64 Z";
        Transform(small?9.47f:59.07f,small?14.16f:70.82f,small?.94f:1,small?.9f:1,small?-14:0,delegate{
            for(int i=0;i<2;i++)Transform(i*36.46f,i*(small?5.66f:-5.59f),1,1,i*180,delegate{
                Shadow(arrow,.3f,.6f,1);Stroke(arrow,"0c1018",small?2.54f:.96f);Fill(arrow,"ffffff");
            });
        });
    }
    static void ZoomGlass(bool mount){
        if(mount){
            const string baseplate="M53.02 66.36 L75.45 57.8 94.21 48.33 94.54 66.44 64.16 91.66 59.14 80.98 54.45 77.08 Z";
            Shadow(baseplate);Stroke(baseplate,Carbon,1.59f);
            Metal(baseplate,59,59,69,87,"505a65 d9dedf 6e7781 343842 f5f5f1 707782");
            Stroke("M60.34 79.9 L92.94 59.66 M60.29 77.13 L92.42 57.1","070e1a",1.3f);
            Stroke("M61.94 80.09 L92.84 61.55 M63.32 85.88 L89 66.39","f5f6f7",.93f);
            Transform(104.03f,45.46f,-1.55f,1.57f,-16.03f,delegate{At(-142,-127,Optic);});
            Metal("M52.92 53.73 L60.89 51.08 60.89 66.65 53.22 69.86 Z M72 49.6 L80.31 47.15 80.56 58.22 72.23 61.49 Z",58,48,62,69,Steel);
            Metal("M60.66 46.66 L61.26 40.12 67.87 35.82 74.26 37.89 76.59 42.11 76.05 48.61 Z",62,41,75,41,Gunmetal);
            Stroke("M60.78 45.94 L61.69 39.98 67.95 36.08 74.04 38.29 76.47 42.2","080910",2);
            Stroke("M62.58 42.84 L63.07 40.36 67.67 37.77 M53.28 58.05 L60.08 55.01 M72.78 53.79 L79.82 51.67","ebeae7",1);
            Rivet(56.74f,62.12f,2.05f);Rivet(76.01f,56.04f,1.87f);
        } else Transform(100.03f,52.46f,-1.46f,.935f,1.21f,delegate{At(-142,-127,Optic);});
    }
    static void PartnerCall() {
        Disc(64.93f,55.19f,32.18f,"080913");
        Disc(64.93f,55.19f,30.41f,"1e2939");
        Glow(64.94f,54.76f,31.49f,31.49f,"b869788f");
        Ring(64.93f,55.19f,30.11f,"414f617b",.73f);
        Arc(64.93f,55.19f,30.49f,214,106,"665c738d",.6f);
        Disc(49.02f,94.08f,12.61f,"020409");Disc(69.71f,93.3f,17.41f,"010206");
        Ring(69.71f,93.3f,15.51f,"151821",1.19f);
        Disc(69.71f,93.3f,12.26f,"120309");
        Ring(69.71f,93.3f,11.02f,"ff1714",2.01f);Line(61.91f,85.44f,77.57f,101.06f,"ff1714",2.15f,true);
        Arc(69.71f,93.3f,11.45f,185,132,"ffff8381",.5f);
        Line(62.23f,85.27f,77.91f,100.51f,"d5ff8275",.42f);
    }
    static void BuddyBackLight(){
        if(name.EndsWith("glow")){
            Glow(63.62f,63.81f,53.91f,53.91f,"ed0879bd");
            Glow(63.62f,63.81f,47.15f,47.15f,"fa0879bd");
            Glow(63.62f,63.81f,39,39,"fd0879bd");
            return;
        }
        const string cap="M22.33 62.31 C22.78 117.41 104.29 119.57 105 60.39 Q74 24.44 22.33 62.31 Z";
        Metal(cap,61,44,61,104,"00010000 .14:21172217 .35:b84e704f .58:e65a795a .78:e7496844 .91:e02e532c .99:ff0b0d0a 090a0d");
        Arc(63.63f,62.2f,39.2f,2,176,"0b0c0c",3.41f);
        Arc(63.63f,62.2f,37.18f,11,158,"818882",2.21f);
        Arc(63.63f,62.2f,36.73f,29,122,"dce0da",1.43f);
        Arc(63.63f,62.2f,34.49f,32,115,"6182937b",1);
    }

    static void AirBoat(){
        const string skirt="M30.06 50.97 Q27.91 45.01 36.58 38.41 Q47.29 31.1 64.19 38.14 L85.47 44.65 Q101.57 48.16 104.35 62.78 Q103.21 70.34 90.11 73.22 Q78.31 76.31 65.49 71.24 Q40.63 61.6 30.06 50.97 Z";
        const string deck="M30.82 46.32 C41.44 27.42 57.87 35.05 69.22 39.24 Q99.84 46.31 101.91 59.79 Q101.02 66.31 84.92 66.23 Q67.06 66.16 30.82 46.32 Z";
        Shadow(skirt,1,2.12f,3.32f);Stroke(skirt,Carbon,1.12f);
        Metal(skirt,32,49,100,61,"161c21 484c47 2a2e2f 494f4d 1a1f22");
        Stroke("M30.16 49.8 Q83.03 85.94 103.13 62.8","111a1e",1.33f);
        Stroke("M33.22 52.56 Q76.07 80.16 95.59 70.04","858781",.75f);
        Stroke(deck,"070e0c",1.87f);Metal(deck,42,30,95,67,"454c40 9ca286 585e48 898e75 c6cdb5 44483b");
        Metal("M61.36 49.55 L70.74 40.55 Q94.68 45.33 97.08 56.53 Q91.62 63.53 77.72 57.93 Z",74,56,81,42,"494e43 939f83 cbd4be 666954");
        Stroke("M43.4 50.1 Q89.43 74.12 98.96 59.94 M68.59 53.42 L93.14 58.16 M69.42 50.61 L93.55 55.47","252d24",.91f);
        Stroke("M71.73 44.4 L86.42 49.35 M72.58 49.38 L92.72 53.96 M73.59 62.29 L84.03 63.42","d2ebf5de",.97f);
        for(int i=0;i<2;i++)Transform(56.56f-i*13.49f,34.41f+i*2.7f,.76f,1,18,delegate{
            Metal(PathCircle(2,0,9.82f),0,-9,0,10,"99a490 293229 737959 191c18");
            Disc(5,0,8.31f,"1c221f");Ring(5,0,8.6f,"0e1515",1.72f);
            Arc(5,0,9,175,148,"b0b694",1.29f);
            for(int j=0;j<4;j++)Transform(5,0,1,1,45*j,delegate{Line(-8,0,8,0,"687359",.54f);});
            Disc(5,0,2.37f,"959a7b");
        });
        const string seat="M48.93 44.58 L50.46 35.07 58.45 33.25 63.22 25.71 67.42 26.73 68.92 37.41 78.29 42.24 69.96 45.49 67.26 54.59 Z";
        Stroke(seat,"191f1a",1.15f);Metal(seat,51,46,74,40,"515b46 222820 49523b 222722 6a7154");
        Stroke("M62.54 50.98 L62.54 33.91 68.87 34.93 68.87 43.1 M65.64 35.01 L64.11 26.31 M52.52 42.31 L55.19 32.39 62.59 32.93 M66.17 32.03 L75.46 27.93 79.66 29.61","191d19",1.88f);
        Stroke("M61.31 49.91 L61.31 34.7 67.81 35.16 M64.71 30.57 L64 26.45 M71.71 30.48 L75.76 28.39","d4dec3",.84f);
        Disc(66.11f,40.46f,1.4f,"f0e2b9");Rivet(80.41f,60.9f,1.08f);
    }
    static void Turret(){
        string hull="M30.44 50.43 L38.33 50.43 32.53 40.14 22.56 36.22 22.99 25.51 50.81 24.03 50.32 19.65 55.32 20.86 62.68 43.84 53.12 46.61 53.62 81.87 Q36.96 79.83 35.02 94.2 L19.13 92.15 Q11.59 82.49 31.85 73.02 Z";
        Shadow(hull,1.22f,1.56f,2.73f);
        Stroke("M2.19 101.09 L8.13 99.29 20.4 90.83","0d1117",1.99f);
        Stroke(hull,"0d131b",1.46f);Metal(hull,31,53,60,44,"171b1f 373737 66593d 876531 f9e493 ffffbe");
        ClipTo(hull,delegate{
            Metal("M25.24 51.49 L55.14 49.87 55.17 89.46 35.63 91.14 Z",29,45,54,42,"1e2221 5d573c b69356 756339");
            Metal("M31.16 72.62 L33.06 94.61 13 95.02 13 74.85 Z",23,73,25,91,"0e1219 2c3435 161a1e");
            Stroke("M30.58 51 L50.86 50.05 M24.05 26.61 L50.71 25.08 57 42.6 M40.69 48.21 L32.09 28.99","99fff7cb",.73f);
            Stroke("M34.12 53.78 L35.86 83.77 M51.47 50.62 L51.98 79.65 M47.49 24.05 L51.37 37.15","801a1b1a",.86f);
            for(int i=0;i<5;i++){
                Line(38.33f,56.31f+i*3.13f,48.88f,55.55f+i*3.13f,"943f3b2b",1.28f);
                Line(38.33f,56.99f+i*3.13f,48.88f,56.15f+i*3.13f,"75fdf2d2",.58f);
            }
            Fill("M50.83 31.94 L55.92 31.06 56.99 34 51.27 35.05 Z","0c0f13");
        });
        Glow(57.28f,42.68f,31,29,"98ffdd77");
        Metal("M56.53 38.14 L64.56 38.69 66.11 39.69 71.32 40.04 71.32 42.59 65.94 42.59 64.18 44.71 56.74 43.75 Z",60,38,60,44,"11120c 77682c f9e574 26231c 131511");
        Disc(57.04f,40.92f,3.36f,"25221d");
        Glow(93.5f,45.55f,34,17,"f9ffb94b");
        string flare="M70.57 41.18 L79.61 39.15 74.78 37.17 84.72 37.77 90 34.77 90.03 37.19 100.39 36.96 95.41 39.09 114.2 42.69 108.92 43.78 122.26 51.48 111.05 52.16 114.72 55.24 98.45 52.04 101.51 55.08 86.26 51.75 80.04 49.83 80.19 48.32 Z";
        Metal(flare,77,38,120,51,"e9fff0cb fffff2 fff8d8 ddfed885 54ffc249");
        Fill("M70.57 41.18 L88.56 39.15 96.34 42.23 91.28 42.75 110.15 49.56 80.44 45.59 Z","fffffe");
    }

    // A compact three-quarter view. The deep eye wells and bright plate edge
    // survive the smallest wheel slot without replacing the figures by symbols.
    static void OperativeHead() {
        string back="M1.26 6.27 Q3.09 .78 9.18 .36 Q14.94 .73 16.91 7.64 L16.55 14.45 13.53 19.55 11.59 19.65 8.84 18.39 3.15 16.88 1.21 14.12 Z";
        Shadow(back,.22f,.54f,.78f);Stroke(back,"060a0e",1.33f);Metal(back,1,7,10,5,Leather);
        Stroke("M1.89 7.23 Q5.13 6.89 9.79 9.78 M3.1 14.44 L8.49 12.41","757a82",1.77f);
        Stroke("M1.89 7.23 Q5.13 6.89 9.79 9.78 M3.1 14.44 L8.49 12.41","151820",.91f);
        string mask="M6.21 3.64 Q7.81 .23 11.58 1.01 Q16.82 2.26 17.12 8.18 L16.77 10.77 17.56 12.99 15.92 18.81 12.12 19.43 7.94 16.99 6.68 13 5.12 10.37 Z";
        Stroke(mask,Carbon,1.31f);
        Metal(mask,6,9,17,5,"4d5562 9a9fa5 fafbfa ffffff e7e8e7 adb0b3");
        Fill("M11.41 1.06 Q7.83 2.72 8.3 7.14 L9.61 8.47 6.71 10.14 8.32 15.29 6.96 12.77 5.38 10.15 6.48 3.76 Z","b4363e4c");
        Fill("M8.68 7.71 L13.13 9.01 13.16 10.43 11.92 11.31 8.86 10.58 7.66 9.06 Z M15.1 9.04 L16.98 8.05 16.95 10.3 15.31 10.41 Z","060b11");
        Stroke("M10.26 10.02 L11.38 10.4 M8.05 6.88 L12.88 8.55","ffffff",.48f);
        Fill("M13.54 9.78 L14.63 12.58 12.62 12.39 Z M8.35 11.08 L11.89 12.45 10.56 14.24 8.69 13.77 Z","747781");
        Stroke("M9.97 14.61 L11.82 16.61 15.74 16.84 16.94 14.57 M12.13 14.43 L15.48 14.55","252c33",.62f);
        for(int i=0;i<3;i++)Line(12.23f+i*1.35f,14.2f,12.61f+i*1.3f,16.53f,Carbon,.55f);
        Stroke("M7.54 4.12 Q10.68 -1.11 15.01 4.16 M16.07 6.06 L16.32 7.44 M11.68 17.97 L15.38 18.46","ffffff",.64f);
        Rivet(6.76f,6.51f,.72f);Rivet(9.27f,14.35f,.59f);Rivet(15.09f,5.11f,.48f);
    }
    static void Glove(float x,float y,float angle,float scaleHand){
        Transform(x,y,scaleHand,scaleHand,angle,delegate{
            string palm="M-5.48 .34 L-4.9 -2.52 -2.46 -3.1 -.47 -4.43 3.8 -4.47 5.24 -2.8 4.46 2.17 2.1 4.48 -2.69 4.02 Z";
            Stroke(palm,"000208",1.22f);Metal(palm,-3,-4,-1,4,Leather);
            for(int i=0;i<4;i++){
                float h=-2.64f+i*1.42f;
                Line(.01f,h-.13f,4.52f-.32f*i,h+.13f,Carbon,1.53f,true);
                Line(.12f,h-.44f,4.33f-.29f*i,h+.21f,"b7bcc2",.74f,true);
            }
            Fill("M-4.69 -1.29 L-2.67 -2.64 1.84 -2.9 1.87 -1.59 -.91 -.41 -2.75 1.23 Z","dddede");
        });
    }
    static void MagazinePouch(float x,float y,float tilt){
        Transform(x,y,1,1,tilt,delegate{
            string pouch=Round(-3.92f,0,3.92f,11.44f,1.01f);
            Stroke(pouch,Carbon,1.6f);Metal(pouch,-3.85f,4,4,3,"272b35 888a89 e6e6e2 676a6a 161c24");
            Fill("M-3.63 .43 L3.57 .43 3.57 4.46 .3 5.73 -3.7 4.46 Z","444951");
            Stroke("M-3.32 .51 L3.45 .51 M-3.49 4.54 L.02 5.94 3.51 4.52 M-2.45 6.52 L-2.45 10.42","b6c0c6",.61f);
            Disc(0,4,.79f,"ededeb");
        });
    }
    static void TacticalVest(){
        string top="M-11.9 3.86 L-15 -.39 -13 -3.45 -8.73 -4.79 -2.03 -.5 8.71 -4.29 13.22 -.44 15.79 9.68 11.58 18.18 12.26 28.63 8.35 32.47 -10.26 32.06 -13.07 29.69 -12.07 24.11 -16.18 11.43 Z";
        Shadow(top,.39f,.64f,1.46f);Stroke(top,"060a0f",1.74f);Metal(top,-13,15,12,10,"15191f 535963 3e4348 1e252c 37393d");
        Stroke("M-12.31 -2.58 L-3.24 6.3 7.32 -2.57 M-9.83 18.22 L-11.64 9.37 -8.29 4.41 M10.87 2.45 L9.56 12.77 M-12.47 28.84 L9.64 30.15","b4baca",1.21f);
        Stroke("M-12.01 2.05 L5.87 23.99 M8.06 -.79 L-8.62 23.47","0a1018",4.22f);
        Stroke("M-10.83 1.44 L7.05 23.38 M8.9 -.04 L-7.78 24.23","ccd0d1",.88f);
        Stroke("M-10.78 6.42 L-6.02 12.12 M3.18 8.68 L-4.04 17.11 M-2.29 14.08 L2.37 19.3","656972",2.01f);
        for(int i=0;i<3;i++)MagazinePouch(-8.41f+i*8.15f,18.16f+i*.26f,-7+i*2.7f);
        Rect(-4.81f,6.36f,8.94f,3.27f,"22262f");Line(-3.72f,7.99f,3.04f,7.99f,"cecdc9",1.43f);
    }

    static void BracedLeg(float dx,float dy,float sx,float roll) {
        Transform(dx,dy,sx,1,roll,delegate{
            const string leg="M-6.24 -5.66 L4.76 -7.06 8.17 4.1 15.26 15.41 15.97 20.52 13.66 22.12 14.91 29.37 13.73 32.23 15.03 38.12 19.87 41.56 19.51 43.94 10.64 43.94 5.31 41.07 5.9 36.82 4.1 25.8 4.98 23.65 -.68 17.79 -7.04 7.77 Z";
            Shadow(leg,.43f,.55f,1.21f);Stroke(leg,"070b12",1.77f);
            Metal(leg,-5,18,14,12,"191d24 787b7c 43464b 282a2d 939495");
            Stroke("M.74 6.87 L7.23 11.76 1.28 10.62 M.18 14.64 L4.2 15.24 M6.91 39.9 L14.12 41.84 19.35 42.12","111821",1.02f);
            Stroke("M4.36 -.87 L5.87 4.25 14.32 16.91 M6.14 24.36 L7.93 34.58 M.64 7.44 L5.36 11.07 M8.14 37.12 L13.17 36.7 16.41 40.09","dddddc",.83f);
            var pad="M6.16 16.69 L13.41 13.86 16.06 16.8 15.93 21.75 8.72 23.62 6.32 20.6 Z";
            Stroke(pad,Carbon,1.18f);Metal(pad,8,15,12,22,Steel);
            Stroke("M8.37 18.49 L13.67 16.56 M9.34 20.42 L14.94 18.72","3b4147",1);
            Line(6.32f,26.99f,14.33f,25.81f,Carbon,2.1f);Line(7.31f,32.66f,14.28f,31.1f,Carbon,2.18f);
            for(int i=0;i<3;i++)Line(9.71f,33.48f+i*1.52f,13.43f,32.85f+i*1.52f,"abadaf",.59f);
        });
    }
    static void LinkedFigure(bool front){
        BracedLeg(4.09f,25.05f,.89f,1);
        BracedLeg(-5.27f,25.03f,-.79f,front?-3:-11.74f);
        if(!front)Transform(10.49f,26.56f,.9f,.93f,-23,delegate{
            var plate=Round(-5.22f,0,4.27f,13.83f,.83f);
            Stroke(plate,Carbon,1.36f);Metal(plate,-5,7,5,7,Steel);
            Stroke("M-5 5 L4 5 M-5 11 L4 11","21262b",2);
        });
        Transform(-.7f,-3.56f,.87f,.88f,1,TacticalVest);
        Transform(-6.34f,-17.38f,.9f,.94f,front?2:-5,OperativeHead);
        // Longarm and both hands stay in front of the tactical vest.
        Transform(front?42.63f:26.87f,front?3.55f:-2.36f,front?-.61f:-.53f,.52f,front?2:-5,Rifle);
        string grip="M-11.74 -.94 Q-14.58 -3.27 -15.96 1.25 Q-18.22 6.38 -15.49 11.47 L-11.43 16.39 -7.54 15.02 2.71 10.14 .64 5.56 -7.32 8.07 Z";
        Stroke(grip,Carbon,1.74f);Metal(grip,-14,-2,-7,14,front?"ffffff a4a7aa 4b4d51 272b33 838588":"a7aaad f4f3ef 636771 e3e3df 565960");
        Stroke("M-13.31 .45 L-9.16 -.34 M-14.78 4.48 L-9.34 4.16 M-11.11 11.67 L-1.42 7.52","efedeb",1.04f);
        Glove(1.54f,6.45f,-24,.72f);
        string arm="M10.38 9.65 L15.62 11.56 20.47 5.76 24.22 6.56 Q24.11 14.49 18.77 16.68 L10.76 15.42 Z";
        Transform(.73f,front?0:-4,front?1:.76f,1,0,delegate{
            Stroke(arm,Carbon,1.42f);Metal(arm,15,8,18,16,Steel);
            Stroke("M12.69 11.45 L13.91 15.27 M18.15 11.44 L20.33 13.88","424752",.92f);
            Glove(21.54f,6.31f,-37,.74f);
        });
    }
    static void BackToBack(){
        const float x=65.61f,y=68.66f;
        ClipTo("M9 10 L124 10 124 120 94 120 Q84 88 64.23 98.64 L45.61 108.27 37 114 9 114 Z",delegate{
            Disc(x,y,52.64f,"08101a");
            Disc(x,y,49.12f,"182f3f");Disc(x,y,44.72f,"080c13");
            Glow(x,y,45,47,"f3445364");
            for(int j=0;j<2;j++) {
                float start=j==0?125:269;
                Arc(x,y,51.58f,start,131,"0b0e13",6.45f);
                Arc(x,y,49.99f,start,131,"697078",3.42f);
                Arc(x,y,44.79f,start,131,"435e7c",2.01f);
                Arc(x,y,42.22f,start+4,123,"91bed3",.58f);
                for(int i=0;i<13;i++){
                    Arc(x,y,51.11f,start+i*10.14f,7.88f,i%2==0?"d7dce0":"a6aeb8",3.88f);
                    Arc(x,y,52.43f,start+i*10.14f,7.88f,"fcfcfb",1.16f);
                }
            }
        });
        Transform(50.04f,32.01f,-.977f,1.021f,5,delegate{LinkedFigure(false);});
        ClipTo("M48 9 L125 9 125 110 88 110 Q76 92 64 94.04 L48 102.66 Z",delegate{
            Transform(74.01f,32.64f,1.05f,1.023f,-2,delegate{LinkedFigure(true);});
        });
    }

    static void SupportGunner(){
        Transform(48.88f,50.69f,1.04f,1.08f,-6,TacticalVest);
        Edge("M35.51 47.23 L42.09 43.04 52.22 44.16 59.63 55.74 49.12 68.15 38.41 59.3 Z","222831",Carbon,.8f);
        Stroke("M41.66 59.41 L52.41 60.84 M47.17 65.09 L56.46 65.23 M58.57 56.74 L58.29 65.92","8b909b",1);
        Stroke("M44.36 57.42 L48.03 68.8 M53.17 53.26 L55.78 60.17","0a0c11",1.3f);
        Transform(29.48f,32.96f,.99f,1,6,OperativeHead);
        const string arm="M29.63 54.83 Q24.82 53.26 18.39 64.87 Q8.51 77.84 14.13 83.21 C18.35 87.49 27.01 83.45 35.05 76.98 L40.59 72.36 37.27 66.61 23.88 72.41 Q30.41 65.26 34.58 59.16 Z";
        Stroke(arm,Carbon,1.87f);Metal(arm,21,58,32,82,"535a63 eeeeed b5b8be e7e9e9 72777b 303740");
        Stroke("M29.8 56.96 Q26.21 56.96 20.86 65.83 M26.14 74.27 L36.42 68.77 M15.78 81.68 L23.47 81.64","ffffff",1.3f);
        Stroke("M28.51 59.66 L22.21 70.24 24.86 68.42 22.87 73.47 M28.91 70.85 L31.38 78.72","3b424d",1.18f);
        Fill("M20.91 76.81 L25.14 72.17 51.01 48.21 59.06 39.89 62.78 42.55 56.12 53.68 30.87 73.64 Z","070d13");
        Stroke("M24.37 73.45 L51.36 50.07 58.86 41.53","bcbec2",1.25f);
        Glove(36.53f,66.84f,-42,.81f);
        string butt="M54.39 55.97 Q54.76 48.48 50.71 45.33 L54.19 40.63 Q61.69 39.66 66.14 49.05 L69.46 59.07 76.84 67.21 74.65 74.54 Q64.57 74.15 62.32 69.85 Z";
        Shadow(butt);Stroke(butt,Carbon,2);Metal(butt,60,55,70,50,"2d333d dfe4e6 969a9d 3e4348 25282a");
        Stroke("M58.43 48.25 L63.74 45.82 M61.1 53.87 L65.38 51.49 M62.82 57.21 L66.09 55.53","252a36",1.57f);
        Stroke("M57.21 42.08 Q64.64 44.12 66.49 58.04 M65.56 49.02 L59.98 50.66 M64.14 61.31 L65.38 65.13","f1f0eb",1.1f);
        const string bipod="M100.24 62.21 L104.56 62.43 111.45 81.56 114.13 82.02 113.79 85.22 108.99 85.01 102.26 67.52 98.48 80.69 100.11 83.01 93.03 83.01 94.06 79.52 Z";
        Stroke(bipod,Carbon,1.66f);Metal(bipod,94,80,112,81,Gunmetal);
        Stroke("M95.21 80.1 L101.24 64.55 M105.07 65.94 L111.64 82.31","d7d9de",1);
        Transform(115.84f,55.86f,-.707f,.66f,-10,Rifle);
        Line(99.91f,60.06f,105.97f,60.11f,Carbon,2.38f);Rivet(102.67f,61.1f,2.1f);
        Glove(73.23f,69.18f,-19,.98f);
    }
    static void ShieldOperative() {
        ClipTo("M6 32 L53 32 53 62 22 92 6 92 Z",delegate{Transform(-27.08f,23.04f,.858f,.901f,-4,RiotShield);});
        ClipTo("M65 31 L124 31 124 63 87 85 65 74 Z",delegate{
            Transform(120.69f,36.69f,-.925f,1,-14,delegate{At(-56,-110,Pistol);});
        });
        string body="M34.94 98.51 Q35.93 88.55 48.86 84.28 L49.92 77.96 60.07 77.69 66.65 84.44 67.61 94.13 76.26 91.9 86.06 89.16 86.54 107.75 80.76 115.29 74.55 107.4 63.18 119.66 46.96 119.02 35.31 116.12 31.7 109.14 Z";
        Shadow(body);Stroke(body,Carbon,1.84f);Metal(body,45,95,85,91,"424957 0d111a 303137 0d1017 1c242c");
        Stroke("M43.19 87.6 L51.77 82.76 65.54 90.19 M39.02 116.96 L34.09 108.21 M51.41 86.56 L67.71 98.44 M85.33 94.65 L85.76 105.63 81.44 112.69","c7cad0",1.43f);
        Transform(50.01f,63.85f,1.02f,1.16f,1,OperativeHead);
        Transform(96.59f,81.01f,-.43f,.48f,-33,Rifle);
        Glove(76.13f,91.16f,-28,1.03f);
        const string sleeve="M47.06 85.11 Q35.68 87.92 32.65 97.76 Q27.84 108.35 38.75 113.42 L52.56 118.36 Q59.2 123.61 67.36 118.59 L82.48 102.24 79.18 96.31 59.61 106.47 50.43 101.45 56.19 94.13 Z";
        Stroke(sleeve,Carbon,1.84f);Metal(sleeve,47,90,40,113,"606672 eff0ef b7b9b9 fefefc ced2d5 636669");
        Stroke("M34.22 99.61 L41.62 96.89 48.3 97.74 52.33 100.66 M43.29 108.1 L56.24 113.37 65.6 108.16 M59.01 109.46 L59.75 114.66","6f747b",1.04f);
        Stroke("M42.72 89.84 L47.25 90.64 53.36 94.93 M51.13 103.58 L56.96 106.73 M63.17 106.1 L77.73 98.69","ffffff",1.48f);
        Glove(82.54f,97.14f,-39,1.01f);
        Rivet(59.49f,96.38f,2.18f);Rivet(63.85f,94.08f,1.95f);
    }

    static void Cooperation(){
        switch(name){
            case "coop_call_icon_generic": BuddyMasks();return;
            case "coop_call_icon_heal": Briefcase();return;
            case "coop_call_icon_parachute": Transform(.12f,2.97f,.993f,.96f,0,Chute);return;
            case "coop_call_icon_cpr": Transform(65.24f,58,.92f,.918f,0,delegate{At(-65.5f,-58,Rescue);});return;
            case "coop_call_icon_riotshield": RiotShield();return;
            case "coop_call_icon_push": PushHands();return;
            case "coop_call_icon_pullup": JoinHands();return;
            case "coop_call_icon_rope": Transform(4.01f,3.51f,.924f,.94f,0,LifeKnot);return;
            case "coop_call_icon_stepjump": ClimbBoot();return;
            case "coop_call_icon_vehicule": FiveSpokes();return;
            case "coop_call_icon_swap": Exchange(false);return;
            case "wheel_coop_icons02": Exchange(true);return;
            case "coop_call_icon_sniper": ZoomGlass(false);return;
            case "wheel_coop_icons01": ZoomGlass(true);return;
            case "coop_call_bg": PartnerCall();return;
            case "coop_call_icon_backtoback_btn_bg": BuddyBackLight();return;
            case "coop_call_icon_backtoback_glow": BuddyBackLight();return;
            case "coop_call_icon_hover": Transform(0,1.13f,1,.957f,0,AirBoat);return;
            case "coop_call_icon_mmg": Turret();return;
            case "coop_call_icon_backtoback": BackToBack();return;
            case "wheel_coop_icons": ShieldOperative();return;
            case "wheel_coop_icons03": SupportGunner();return;
            default: throw new FormatException("Invalid action "+name);
        }
    }
}
