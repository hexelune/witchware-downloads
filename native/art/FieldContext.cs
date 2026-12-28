using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Collections.Generic;

internal sealed partial class Field : WitchCanvas {
    static void ActionBase(){
        string basePlate="M6.21 38.47 C5.46 144.44 121.59 144.62 121.52 38.47 Z";
        Metal(basePlate,64,37,64,117,"000b100d .21:65202c22 .39:d956724d .72:f5607959 .92:d9284027 171917");
        Glow(64,85,41,21,"60418051");
        Arc(63.62f,60.87f,54.86f,7,166,"e8070912",5.22f);
        Arc(63.62f,60.87f,53.01f,12,156,"c38d9591",2.69f);
        Arc(63.62f,60.87f,52.92f,46,87,"b4dedacf",1.56f);
        Arc(63.62f,60.87f,49.52f,29,121,"ad263829",2.17f);
    }
    static void Tap(){
        if(name.EndsWith("press")){
            Arc(62.98f,59.42f,44.01f,9,162,"b8070c12",4.64f);
            Arc(62.98f,59.42f,45.21f,13,154,"ae98a3a1",1.7f);
            Arc(62.98f,59.42f,43.84f,9,162,"f017191b",1.12f);
            Arc(62.98f,59.42f,42.92f,86,74,"768c9a99",.91f);return;
        }
        const string arrow="M18.43 6.01 L45.41 6.01 45.51 31.12 52.56 31.09 53.42 32.67 32.1 57.76 10.77 32.52 11.39 30.98 18.41 30.93 Z";
        Shadow(arrow,.31f,1.49f,3.55f);
        Stroke(arrow,"070b14",2.8f);Metal(arrow,32,5,32,56,"e0ebef bcced8 c2d2dc 99b3c3");
        Stroke(arrow,"3b4852",1.1f);
        Stroke("M21.19 9.02 L42.98 9.02 42.96 33.52 48.17 33.52 M31.8 53.65 L13.92 33.59 20.86 33.59 20.86 9.36","dfffffff",1.19f);
    }
    static void MissionButton(){
        Glow(60.52f,68.14f,40.86f,39.76f,"ea020507");
        Glow(58.78f,68.14f,34.49f,33.02f,"e405080b");
        Disc(63.61f,63.83f,30.78f,"060b15");
        Arc(62.11f,63.74f,30.44f,-84,175,"8eb6da",1.36f);
        Metal(PathCircle(63.58f,63.61f,26.67f),43,58,87,73,"6795ba f2fbff b6cbd6 729dc5 dff6fc 82a6c1");
        Ring(63.58f,63.61f,23.42f,"0e2536",3.17f);
        Ring(63.58f,63.61f,22.17f,"3c6887",.91f);
        Metal(PathCircle(63.58f,63.61f,20.78f),51,46,75,82,"213650 738ba3 163042 193747 31607a 9fbcd0");
        Ring(63.58f,63.61f,18.42f,"b9d1e4",.88f);
        Arc(63.58f,63.61f,17.1f,281,85,"bb87c7e9",2.11f,true);
        Arc(63.58f,63.61f,21.6f,124,103,"d9f4fb",1.17f,true);
        Glow(74.29f,52.1f,12.42f,8.35f,"b3d4edff");
        const string gt="M57.19 52.98 L74.93 61.17 74.93 66.09 57.19 74.27 57.19 69.08 69.45 63.53 57.19 58.22 Z";
        Shadow(gt,.41f,.59f,1);Edge(gt,"f5ffff","ecfaff",.27f);
        Line(62.71f,36.73f,62.71f,40.21f,"142236",1.1f);
        Line(62.71f,86.75f,62.71f,90.13f,"142236",1.1f);
    }
    static void Medal(){
        const string rim="6b4c14 b49633 f9e68c bea447 9c761e dec348 916d20";
        Metal(PathCircle(16.03f,15.77f,15.04f),3,18,28,8,rim);
        Ring(16,15.79f,14.18f,"705d18",.51f);
        Ring(16,15.79f,12.74f,"fde47b",.48f);
        Metal(PathCircle(16,15.79f,12.27f),4,9,25,23,"ac8e29 ddc659 a28b2b ccb859 cfaa41");
        for(int i=0;i<42;i++)Transform(16,15.81f,1,1,i*360f/42,delegate{Line(0,12.99f,0,13.89f,"85743809",.46f);});
        Transform(-.93f,-.41f,.265f,.267f,0,delegate{
            Stroke(Cranium+" "+Sockets,"735313",4.1f);
            Metal(Cranium+" "+Sockets,39,48,81,66,"695116 efd566 fceab2 997422 b18d2a ffe787");
        });
        Arc(16,15.79f,14.34f,207,82,"fff398",.63f);
        Arc(16,15.79f,11.93f,61,72,"f5d862",.61f);
    }
    static void Takedowns(){
        const float x=112.69f,y=64.49f;
        Shadow(PathCircle(x,y,27.56f),1.86f,1.93f,2.4f);
        Metal(PathCircle(x,y,27.52f),106,36,119,90,"faede5 2f3035 130d14 e1cec9 181017");
        Ring(x,y,26.35f,"11060a",1.58f);Ring(x,y,24.47f,"eddbd0",1.77f);
        Metal(PathCircle(x,y,23.36f),106,40,114,84,"a19792 c05659 4a3c3e 222730 a1121a");
        Glow(124,48,18,14,"dfe8dfd7");
        Fill("M77 67.71 L87.47 65.49 91.2 69.34 99.29 67.8 95.57 72.62 96.72 80.71 89.04 74.41 78.17 73 83.16 71.51 Z M119.72 35.33 L126.42 33.65 130.55 29.78 131.69 35.38 135.3 34.68 137.74 38.75 142.37 37.4 134.28 42.07 133 47.11 Z","bc8f0004");
        for(int i=1;i<30;i++){
            int t=i*937%111;float xx=i%2==0?71.71f+21.94f*t/111:111.09f+(i*29%33);
            float yy=i%2==0?49.17f+i*61%32:24.51f+t*.19f;
            Disc(xx,yy,.29f+(i*23%9)*.082f,"93960606");
        }
        Arc(x,y,24.46f,200,125,"dcfaf1df",.76f);
        Transform(86.51f,33.52f,.331f,.366f,0,EnergySkull);
        Transform(110.51f,53.42f,.269f,.268f,0,EnergySkull);
    }
    static void ObjectiveStroke(){
        // A quick double pencil stroke with feathered ends. The mission text
        // beneath it is drawn by the game and can change language or length.
        const string first="M.09 16.11 C75.12 14.45 145.42 16.04 235.14 16.29 C308.26 16.52 347.26 17.45 402.13 17.07";
        const string second="M52.85 11.76 C137.44 12.26 202.74 15.43 279.21 13.97 Q327.11 10.77 404.46 13.28 L470.56 13.76";
        Stroke(first,"a7ffffff",1.28f);
        Stroke(second,"61ffffff",1.44f);
        Stroke("M27.3 15.83 L95.66 16.83 169.22 15.49 245.51 17.04 M65.16 13.94 Q164.6 14.77 205.11 13.06 M224.99 15.1 Q290.76 18.17 384.44 16.43 M248.56 12.92 Q338.38 9.35 429.67 13.34","57ffffff",2.02f);
        Stroke("M34.12 17.34 Q97.99 16.22 157.98 16.79 M122.3 13.02 L197.42 13.92 M291.53 18.01 L413.67 17.26 M410.36 12.09 L422.06 11.97 426.8 13.72 M443.19 14.16 L467.25 13.46","9bffffff",.62f);
        for(int i=0;i<47;i++){
            float x=51.11f+i*7.54f,y=11.11f+(i*139)%71*.09f;
            Line(x,y,x+8.41f+i%9,y+.21f,"4cffffff",.47f,true);
        }
    }
}
