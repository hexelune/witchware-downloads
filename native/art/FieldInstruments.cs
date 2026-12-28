using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Collections.Generic;

internal sealed partial class Field : WitchCanvas {
    // Material inputs, not final on-screen colours. The game samples one
    // red channel from the sniper overlays. Never swap in a finished reticle.
    const string ChannelRed="ff0000";
    static void Rule(float x1,float y1,float x2,float y2) {
        Rect(x1,y1,x2-x1,y2-y1,ChannelRed);
    }
    static void GlassMark(){
        int variant=name[7]-'0';
        if(name.EndsWith("midcross")){
            if(variant==3){
                for(int i=0;i<4;i++)Transform(32,32,1,1,i*90,delegate{
                    Rule(-1,-23,1,-5);Rule(-3,-23,3,-21);
                });
            } else if(variant==1){Rule(31,5,33,59);Rule(5,31,59,33);}
            else {Rule(15,9,17,23);Rule(9,15,23,17);}
        }else if(name.EndsWith("x_bot")){
            // The curve meets the calibrated range lines at their left ends.
            Stroke("M189 122 C220 151 255.91 190.4 274.87 224 C307.92 274.2 341.64 333.28 359.87 428",ChannelRed,2.1f);
            Rule(30,121,510,123);Rule(234,171,510,173);Rule(276,223,510,225);
            Rule(306,273,510,275);Rule(326,323,510,325);Rule(346,375,510,377);
            Rule(239,427,510,429);
            Fill("M235.5 425 L420 425 420 431 243.5 431 Z",ChannelRed);
            for(int i=442;i<=490;i+=24)Rule(i,425,i+2,431);
        }else if(name.EndsWith("cross_x")||variant==1||variant==3){
            Action horizontal=delegate{
                switch(variant){
                    case 1:
                        Rule(53,13,433,19);Rule(433,15,457,17);Rule(455,13,457,19);break;
                    case 2:
                        Rule(31,13,227,19);Rule(225,7,227,25);Rule(227,15,481,17);
                        Rule(275,13,327,19);Rule(325,11,327,21);Rule(479,13,481,19);break;
                    case 3:
                        Rule(10,13,401,19);Rule(401,15,489,17);
                        for(int i=423;i<473;i+=24)Rule(i,13,i+2,19);
                        break;
                    case 4:
                        Rule(17,13,227,19);Rule(227,15,489,17);Rule(393,13,419,19);
                        for(int i=249;i<468;i+=24)Rule(i,13,i+2,19);
                        break;
                }
            };
            if(name.EndsWith("cross_y"))Transform(0,512,1,1,-90,horizontal);else horizontal();
        }else if(variant==2){
            Rule(127,32,129,480);Rule(125,32,131,34);
            Rule(125,152,131,236);Rule(125,450,131,480);
            Rule(57,56,119,58);Rule(123,56,133,58);Rule(137,56,199,58);
            Rule(85,104,119,106);Rule(123,104,133,106);Rule(137,104,171,106);
        }else{
            Rule(31,23,33,495);Rule(29,93,35,119);Rule(29,285,35,495);
            Rule(9,17,11,23);Rule(9,21,15,23);Rule(53,17,55,23);Rule(49,21,55,23);
            Rule(29,45,35,47);Rule(29,69,35,71);
            for(int k=141;k<=285;k+=12)Rule(29,k,35,k+2);
            for(int i=0;i<4;i++)Rule(5+6*i,141+24*i,59-6*i,143+24*i);
        }
    }
    static void GlassExtras(){
        const string white="ffffff";
        if(name=="add_4d"){
            for(int i=0;i<4;i++)Line(28.46f+i*17.4f,50.05f+i*16.6f,49.71f+i*17.4f,28.8f+i*16.6f,white,1.4f);
        }else if(name=="cross01_yt"){
            Rect(3,75,1,361,white);
            for(int i=0;i<4;i++)Rect(4,375+20*i,25,1,white);
        }else if(name=="cross04_targetquality"){
            Rect(5,21,245,1,"000000");Rect(5,22,1,85,"000000");Rect(6,106,244,1,"000000");
            for(int j=0;j<7;j++)Stroke(Round(15.5f+j*34,68.5f,41.5f+j*34,94.5f,.64f),"000000",1);
        }else{
            Action bar=delegate{
                if(name.StartsWith("add_bar"))Rect(47,2,162,12,white);
                else for(int i=0;i<4;i++)Rect(27+24*i,2,1,11,white);
            };
            if(name.EndsWith("y"))Transform(0,0,1,-1,90,bar);else bar();
        }
    }
    // Mirrored panel corners meet seamless straight edges in original UV units.
    static void BriefingFrame(){
        bool round=name.EndsWith("corner");
        if(round){
            Disc(16,16,12,"4f000000");Ring(16,16,11.44f,"48000000",1.24f);Ring(16,16,10.38f,"21000000",1.14f);
            Ring(16,16,14,"5bd0d1d0",2.18f);
            Ring(16,16,15.48f,"fad0d1d0",1.03f);Ring(16,16,12.5f,"fad0d1d0",1.02f);
        }else{
            Action border=delegate{
                Rect(0,0,16,1,"fad0d1d0");Rect(0,1,16,2,"5bd0d1d0");Rect(0,3,16,1,"fad0d1d0");
                Rect(0,4,16,1,"80000000");Rect(0,5,16,1,"64000000");Rect(0,6,16,10,"4f000000");
            };
            if(name.EndsWith("side"))Transform(0,0,1,-1,90,border);else border();
        }
    }
}
