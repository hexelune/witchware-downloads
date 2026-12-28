using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Collections.Generic;

internal sealed partial class Field : WitchCanvas {
    static void SignalArc(float radius,float half,float width,string color,float cut) {
        float s=radius*(float)Math.Sin(half*Math.PI/180);
        var c=C(color);var off=Color.FromArgb(0,c);
        var mid=Color.FromArgb(c.A*62/100,c);
        using(var brush=new LinearGradientBrush(new PointF(128-s-width/2,0),new PointF(128+s+width/2,0),off,off)){
            brush.InterpolationColors=new ColorBlend(7){
                Positions=new[]{0f,cut*.4f,cut,.5f,1-cut,1-cut*.4f,1f},
                Colors=new[]{off,mid,c,c,c,mid,off}
            };
            using(var p=new Pen(brush,width))g.DrawArc(p,128-radius,128-radius,2*radius,2*radius,-90-half,2*half);
        }
    }
    static void Damage(){
        if(name=="hud_damage_bar"){
            SignalArc(118.24f,24.34f,6.91f,"46656b71",.37f);
            SignalArc(119.1f,23.41f,3.54f,"dae3e5e9",.4f);
            SignalArc(120.47f,22.64f,.66f,"edffffff",.33f);
            SignalArc(114.1f,22.3f,1.52f,"82848788",.38f);
            Fill("M121.59 5.84 L125.38 2 130.79 2 134.48 5.84 Z","fbfdfc");
            return;
        }
        bool red=name=="dmgind_red";
        // Separate soft falloff and bright signal. The game still rotates
        // this texture and drives its alpha and duration.
        string bloom=red?"5c0000":"56555a",edge=red?"361015":"4d515b",lit=red?"e20806":"fcfafa";
        SignalArc(101.6f,55.25f,12.4f,"12"+bloom,.36f);
        SignalArc(103.84f,53.79f,8.64f,"29"+bloom,.31f);
        SignalArc(105.41f,52.07f,6.47f,"45"+bloom,.26f);
        SignalArc(106.26f,50.34f,3.65f,"ad"+edge,.17f);
        SignalArc(106.49f,49.57f,2.29f,"f2"+lit,.17f);
        SignalArc(107.38f,45.28f,.53f,red?"f5ff513a":"ffffffff",.23f);
        SignalArc(104.01f,49.77f,1.09f,red?"78440904":"82868a8e",.22f);
        SignalArc(115.84f,20.2f,6.77f,"48"+bloom,.37f);
        SignalArc(115.98f,18.55f,3.62f,"c5"+edge,.27f);
        SignalArc(116.12f,17.92f,2.08f,"f8"+lit,.27f);
        SignalArc(116.8f,16.51f,.52f,red?"fcff5652":"fbffffff",.24f);
        const string tip="M123.23 9.83 L128 4.65 132.77 9.83 Z";
        Fill(tip,lit);
        Stroke("M123.83 9.59 L128 5.05 132.17 9.59",red?"eeff6151":"f1ffffff",.53f);
    }
    static void Rescue() {
        string hand="M33.52 59.14 Q35.64 54.83 44.12 50.85 Q45.23 46.98 51.13 44.35 Q55.7 41.11 68.84 41.89 L81.04 42.12 85.01 31.52 C94.7 36.43 101 49.84 98.05 60.08 L97.81 66.64 Q97 69.15 91.47 70.31 L82.7 74.4 75.69 81.51 Q72.46 86.47 69.61 84.28 Q65.46 81.19 69.87 75.27 L74.6 70.57 Q68.59 69.68 63.53 73.74 Q60.69 76.95 56.71 74.12 L48.04 80.25 Q44.41 82.24 41.79 79.1 Q39.59 76.48 43.68 72.88 L49.69 67.85 47.15 66.09 39.03 73 Q35.81 75.38 34.04 72.12 Q32.29 69.88 35.67 66.31 L43.64 58.79 43.36 57.31 37.38 62.36 Q34.78 63.52 33.52 59.14 Z";
        Shadow(hand,.18f,.91f,1.12f);
        Stroke(hand,"0f141f",2.5f);
        Metal(hand,61,44,74,78,"f6f7f8 .32:ffffff .63:e3e5e6 .84:9b9fa6 f0f1f3");
        ClipTo(hand,delegate{
            Stroke("M33.74 61.06 L43.36 54.76 Q47.03 51.28 54.65 52.28 M39.44 66.07 L46.33 60.65 Q48.86 59.12 55.59 60.59 M45.54 71.53 Q52.61 65.39 62.84 65.85 M54.87 74.39 Q58.99 67.92 62.33 67.25 M71.57 71.98 L81.54 68.66 Q92.73 65.8 98.52 55.71","aa555e6d",1.82f);
            Stroke("M35.17 57.8 L43.99 51.9 50.07 50.91 M42.06 64.28 L48.17 61.37 55.48 61.71 M68.11 77.74 L79.82 69.9 M86.01 33.22 Q96.55 40.2 97.08 51.89","f9ffffff",1.13f);
            Stroke("M67.08 52.21 Q72.64 54.23 78.81 60.79 M74 47.83 Q69.61 56.25 62.07 59.99","3e9b9fa2",.7f);
        });
    }
    static void Energy(){
        if(name=="energy_contour"){
            string ring=PathCircle(64.5f,64,38.44f)+" "+PathCircle(64.5f,64,30.52f);
            Metal(ring,49,26,80,103,"101013 .16:a7a8a5 .33:413d3e .53:1e1a19 .77:08090e 343539");
            Ring(64.5f,64,36.64f,"130e11",1.47f);
            Ring(64.5f,64,34.27f,"d5c7c3",1.66f);
            Ring(64.5f,64,33.58f,"77696a",.8f);
            Ring(64.5f,64,30.97f,"130f13",.73f);
            Arc(64.5f,64,34.72f,186,133,"edfffdf1",.81f,true);
            Arc(64.5f,64,31.72f,15,114,"97858284",.63f,true);
        }else if(name=="energy_blue_bg"){
            Metal(PathCircle(65.43f,64,31.05f),65,33,65,95,"53636b .16:232d35 .47:101b22 .65:13222b .86:0b1821 27333b");
            Ring(65.43f,64,29.88f,"132731",.99f);
            Arc(65.43f,64,28,192,132,"707c8fa1",.58f);
            Glow(65.43f,64,31,31,"ff000000");
            Glow(65.43f,64,25,25,"ff000000");
        }else if(name=="energy_font_percentage"){
            const string sign="M4.6 12.63 L10.65 4.61 M4.02 5.56 C4.02 3.17 7.14 3.17 7.14 5.56 C7.14 7.95 4.02 7.95 4.02 5.56 M8.1 11.39 C8.1 9.06 11.21 9.06 11.21 11.39 C11.21 13.72 8.1 13.72 8.1 11.39";
            At(.36f,.42f,delegate{Stroke(sign,"b4010305",2.45f);});
            Stroke(sign,"f3171a22",1.91f);Stroke(sign,"f6f7fb",.87f);
        }else if(name=="energy_cpr")Rescue();
        else throw new FormatException(name);
    }
    static void GrenadeWarning(){
        if(name=="grenade_dot"){
            Glow(8,8,7.53f,7.53f,"4521628f");
            Disc(8,8,5.79f,"4921628f");return;
        }
        // Blue-white warning glyph. Keep separate from the olive inventory icon.
        const string body="M10.06 22.83 L11.38 17.68 20.86 16.09 24.05 20.48 25.89 25.48 29.36 27.1 Q32.75 37.38 29.07 47.09 L22.91 58.03 21.01 60.42 13.77 60.42 6.62 49.8 Q2.29 42.11 4.07 32.63 L6.38 26.43 Z";
        Stroke(body,"85132330",1.24f);Fill(body,"051321");
        const string bridge="M1.49 46.99 L1.49 29.14 9.84 7.07 22.99 7.07 24.46 9.27 21.11 10.77 21.27 16.8 12.02 17.23 11.83 13.04 4.24 29.66 3.17 46.94 Z";
        Edge(bridge,"647e90","06111c",1.13f);
        Metal(bridge,1.98f,11.44f,19,17.92f,"214055 c6e4f2 ffffff 627c90 d6edf7 1c3548");
        Stroke("M1.89 34.21 L1.89 29.83 10.58 7.64 21.88 7.64 M6.03 22.04 L10.18 12.43","f0fbff",.52f);
        Ring(12.54f,10.36f,1.98f,"162c44",.93f);
        const string top="M8.54 25.49 L11.36 18.06 20.75 17.31 24.93 25.37 Z";
        Metal(top,8.9f,22,25,22,"081723 344f67 8aabbd 162f46 94b7cc 20384c");
        Stroke("M11.18 25.12 L13.06 18.4 20.78 18.05 M18.17 19.87 L19.36 24.31","95e8f4ff",.77f);
        var bounds=new float[,]{{5.73f,12.41f,21.6f,28.92f},{4.25f,12,22.07f,30.41f},{4.28f,11.78f,22.1f,30.02f},{6.04f,12.11f,21.93f,28.11f},{9.24f,13.43f,21.45f,25.16f},{13.52f,15.8f,19.84f,21.77f}};
        float[] h={27,34.77f,42.85f,49.12f,54.44f,59.51f};
        for(int i=0;i<5;i++)for(int j=0;j<3;j++){
            float l=bounds[i,j]+.74f,r=bounds[i,j+1]-.74f,l2=bounds[i+1,j]+.74f,r2=bounds[i+1,j+1]-.74f;
            float y=h[i]+.76f,y2=h[i+1]-.68f;
            string face="M"+Pair(l,y)+" L"+Pair(r,y)+" "+Pair(r2,y2)+" "+Pair(l2,y2)+" Z";
            string colors=i==4?"4d6c86 2e455b 122941":j==0?"678597 213647 071725":i==3?"b4d2e6 738fa2 334e66":"f2fcff acc6d7 49667d";
            Metal(face,l,y,r2,y2,colors);
            Line(l,y,r,y,j==0?"869fafbf":"f2ffffff",.37f);
            Line(l,y,l2,y2,"9a99cddd",.3f);
            if(j==2&&i<3)Line(r-.59f,y+.39f,r2-.61f,y2-.32f,"fff5fcff",.86f,true);
        }
        Line(22.91f,30.43f,27.88f,30.43f,"f2ffffff",1.02f,true);
    }
    static readonly string[] RankDark={"152345","5b5509","4b1818","153719","413e48"};
    static readonly string[] RankColor={"80a4f5","e1e035","e5a099","99df8c","eae6e4"};
    static readonly string[] RankLight={"e1ecff","fffbc1","fff1de","c1ffd2","fffdf2"};
    static void RankShield(int kind,int stripes) {
        string dark=RankDark[kind],color=RankColor[kind],hi=RankLight[kind];
        Glow(0,.5f,31,31,"f5030608");
        Glow(0,0,26,26,"cd04050b");
        Disc(0,0,21.82f,"050810");
        Metal(PathCircle(0,0,21.05f),-12,-18,12,17,dark+" .18:"+color+" .27:"+hi+" .52:"+dark+" .8:"+color+" "+dark);
        Ring(0,0,20.02f,"e6212630",.56f);
        Ring(0,0,18.65f,color,1.99f);
        Arc(0,0,19.36f,185,132,"eff6f6eb",.86f,true);
        Arc(0,0,19.36f,19,66,"cffbf4ee",.51f,true);
        Ring(0,0,16.75f,dark,1.47f);
        Metal(PathCircle(0,0,16.03f),0,-16,0,16,"a9b5b8 .12:f5f7ef .27:e2e3da .47:919798 .58:6d7575 .81:4b5459 696f73");
        Arc(0,0,15.43f,188,121,"ffffff",.78f,true);
        for(int i=0;i<4;i++)Transform(0,0,1,1,90*i,delegate{
            Line(0,-20.56f,0,-17.71f,dark,1);
            Line(.61f,-20.37f,.61f,-17.71f,"77fff9df",.3f);
        });
        if(stripes==0) {
            Stroke("M-9.62 3.12 L9.63 10 M-9.63 10 L9.62 3.12",dark,2.14f);
            for(int i=0;i<4;i++)Disc(i%2==0?10:-10,i/2==0?2.77f:10.15f,1.65f,dark);
            const string head="M-7.9 -6.31 C-7.9 -14.94 7.9 -14.94 7.9 -6.31 L7.02 -.14 4.93 .95 3.68 3.57 -3.68 3.57 -4.93 .95 -7.02 -.14 Z M-6.02 -6.39 L-1.11 -4.55 -2.13 -2.54 -4.71 -2.34 Z M6.02 -6.39 L1.11 -4.55 2.13 -2.54 4.71 -2.34 Z M-1.64 .21 L0 -2.52 1.64 .21 Z";
            Edge(head,dark,"231419",.4f);
            Stroke("M-6.32 -8.97 Q-2.54 -13.46 4.47 -10.73","8debaca2",.7f);
            Line(0,2.01f,0,3.83f,color,.59f);Line(-2,1.44f,-2,3.62f,color,.58f);Line(2,1.44f,2,3.62f,color,.58f);
        }else{
            for(int i=0;i<stripes;i++){
                float top=(stripes==1?-8.76f:stripes==2?-10:-11.36f)+i*7.51f;
                float rx=12.9f-i*2.59f;
                string path="M"+Pair(-rx,top+15)+" L-1.34 "+S(top+.61)+" Q0 "+S(top-1.03)+" 1.34 "+S(top+.61)+" L"+Pair(rx,top+15)+" "+Pair(rx,top+19.54)+" 0 "+S(top+5.25)+" "+Pair(-rx,top+19.54)+" Z";
                ClipTo(PathCircle(0,0,16.05f),delegate{
                    Stroke(path,"4407040b",1.24f);Fill(path,dark);
                    Stroke("M"+Pair(-rx,top+15)+" L0 "+S(top)+" "+Pair(rx,top+15),hi,.71f);
                    Stroke("M"+Pair(-rx+.31,top+19.1)+" L0 "+S(top+4.77)+" "+Pair(rx-.31,top+19.1),color,.52f);
                });
            }
        }
    }
    static void Segments(float x,float y,int count,int color,bool high) {
        At(x,y,delegate{
            float wt=7*count;
            string baseColor=RankColor[color],light=RankLight[color];
            Rect(-.95f,-.41f,wt+1.92f,6.37f,"ad000308");
            Rect(-.68f,0,wt+.83f,5.63f,"070910");
            for(int i=0;i<count;i++)At(i*7,0,delegate{
                var segment=high?"M0 .83 L6 .83 6 4.74 0 4.74 Z":"M.05 .91 L5.94 .91 5.94 4.57 .05 4.57 Z";
                Metal(segment,3,.78f,3,4.76f,light+" .34:"+baseColor+" .73:"+baseColor+" "+RankDark[color]);
                Line(.46f,1.25f,5.49f,1.25f,light,.37f);
                Line(.42f,1.55f,.42f,4.11f,"74ffffff",.32f);
            });
        });
    }
    static void Ranks(){
        if(name=="archetypes_large"){
            int[] n={6,8,11,11};float[] y={32.05f,96.13f,159.53f,223.56f};
            for(int i=0;i<4;i++){
                Transform(31.87f,y[i],1,1,0,delegate{RankShield(Math.Min(i,2),i==3?0:i+1);});
                Segments(65,i==0?1.18f:64*i+.33f,n[i],Math.Min(2,i),true);
            }
            Segments(65,204.3f,6,4,true);
        }else{
            float[] x={30.53f,31.39f,32.28f}, y={22.22f,62.15f,103.11f};
            for(int i=0;i<3;i++){
                int k=i==1?3:i;
                Transform(x[i],y[i],.657f,.657f,0,delegate{RankShield(k,i+1);});
                Segments(58,16.45f+41*i,8,k,false);
            }
        }
    }
}
