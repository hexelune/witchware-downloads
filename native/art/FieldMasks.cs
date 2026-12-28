using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Collections.Generic;

internal sealed partial class Field : WitchCanvas {
    static double Sat(double x){return Math.Max(0,Math.Min(1,x));}
    static byte Byte(double c){return (byte)Math.Round(255*Sat(c/255));}
    static double Ramp(double x,double from,double to){
        double u=Sat((x-from)/(to-from));return u*u*(3-2*u);
    }
    static double Tent(double x,double r){return Sat(1-Math.Abs(x)/r);}
    static double Span(double x,double from,double to,double edge=.35){
        return Ramp(x,from-edge,from+edge)*Ramp(x,to+edge,to-edge);
    }
    static double Sample(double t,double[] a){
        t=Math.Max(0,Math.Min(a.Length-1,t));int j=(int)t;
        return a[j]+(a[Math.Min(j+1,a.Length-1)]-a[j])*(t-j);
    }
    static bool IndependentChannels(string id){
        if(id.StartsWith("action_menu_timing_"))return true;
        switch(id){
            case "wheel_bg_name_black":case "wheel_outline":case "wheel_highlight":
            case "wheel_orders_contour_blue":case "wheel_gray_bg":case "wheel_glow":
            case "heathbar":case "heathbar_background":case "time_wheel":case "energy_red_bg":
            case "cross01_x":case "cross01_yb":case "cross_middle_circle":
            case "hud_damage_bardanger":return true;
            default:return false;
        }
    }
    static byte[] Masks(string id,int w,int h,int z) {
        if(id.StartsWith("action_menu_timing_"))return ActionRing(id,w,h,z);
        byte[] raw=new byte[w*h*4];
        bool dial=id.StartsWith("wheel_");
        bool bar=id.StartsWith("heathbar");
        bool back=id=="heathbar_background";
        bool timer=id=="time_wheel";
        bool energy=id=="energy_red_bg";
        bool sight=id=="cross01_x"||id=="cross01_yb";
        bool halo=id=="cross_middle_circle";
        double[] density={255,255,254,253,251,246,241,233,218,202,183,159,132,108,85,62,44,29,17,9,5,3,0};
        double[] tip={0,6.6,13,18,23,27,30,33,36,38.5,40.5,42.5,44.5,46};
        double[] glass={0,4.1,8.4,11.87,14.7,17.1,19.5,21.8};
        double[] pin={0,119,150,201,229,231,204,151,99,68,0};
        double[] field={26,99,148,177,188,197,196,184,158,107,39};
        double[] frame={49,49,63,77,87,90,90,85,74,60,37};
        double[] clock={0,0,0,6,12,25,48,70,94,123,148,155,156,162,168,0,0};
        double[] edge={0,230,226,169,165,165,165,166,168,170,170,173,176,178,180,182,183,187,190,195,205,221,186,148,143,141,139,135,133,130,126,122,118,114,110,107,103,99,92,76,15,0};
        for(int j=0;j<h;++j)for(int i=0;i<w;++i){
            double x=(i+.5)/z,y=(j+.5)/z,r=0,b=0,c=0,a=0;
            if(dial)DialLayer(id,x,y,out r,out c,out b,out a);
            else if(sight){
                // The purple mask in the cooked resources is NOT premultiplied
                // colour artwork. R/B form the silhouette, G the inset, A the
                // wear. Scaling its RGB as a function of A punctures the bars.
                bool lower=id=="cross01_yb";
                double u=lower?512-y:x, v=lower?x:y;
                double t=Math.Abs(v-15.53);
                double l=lower?76:49.52;
                double p=lower?448:434;
                double stop=p-Sample(t,tip);
                double body=Span(u,l,stop,.61)*Span(v,3,28,.32);
                double blade=Span(u,p-45,p-23.9-Sample(Math.Abs(v-15.81),glass),.83)*Span(v,9.52,21.87,.45);
                r=b=body*255;
                c=218*blade;
                double patina=2.2*Math.Sin(1.63*u+2.7*v)+2.35*Math.Cos(.812*u-1.42*v)+1.2*Math.Cos(u*4.6-.81*v);
                a=body*(5.32+patina+2.85*Tent(t-11.78,1.31));
                a+=blade*(69+13*Tent(t,6.8)+36*Tent(u-p+43,2.4));
                if(!lower)a+=body*50*Span(v,3,4.42,.51);
            }else if(halo){
                double dx=Math.Abs(x-64),dy=Math.Abs(y-64),q=Math.Sqrt(dx*dx+dy*dy);
                double l=Math.Max(dx,dy),s=Math.Min(dx,dy);
                a=Sample((q-.5)/3,density);
                r=b=c=Math.Max(0,104-2.73*l)*Ramp(s,1.24,.76);
                r=b=c=r*(1-Ramp(q,2.53,1.41))+17*Ramp(q,1.57,.82)+119*Tent(q-1.92,.89);
            }
            else if(bar){
                double cover=Span(x,8.35,248.65,.53);
                double luma=Ramp(Math.Abs(x-124),8,147);
                if(back){
                    double s=Sample(y-15.5,frame)*Span(y,12.86,27.82)*cover*(1-luma*.48);
                    r=s;c=s*(1+.14*Span(y,16,24));b=s*(1+.29*Span(y,16,24));
                    a=254*cover*(Span(y,14.06,15.98)+Span(y,25.02,26.94));
                }else{
                    // A nine-pixel strip and a one-pixel leading edge. The
                    // shader uses green for fill and alpha only for its edge.
                    b=255*Span(x,1,257);
                    c=255*cover*Span(y,16,25);
                    r=Sample(y-15.5,field)*Span(y,13.16,27.65)*(1-.68*Math.Pow(Math.Abs(x-120.0)/130,2.4));
                    a=Sample(y-15.5,pin)*Span(x,9,10,.23);
                }
            }else if(timer){
                double dx=x-32,dy=y-32,rad=Math.Sqrt(dx*dx+dy*dy);
                double angle=Math.Atan2(dy,dx);
                double step=angle*8/Math.PI;
                double f=step<0?16+step:step;
                r=Sample(f,clock)*Ramp(rad,31,26)*Ramp(f,14.32,14.22);
                r+=142*Ramp(rad,3.8,.4);
                double local=(step-Math.Round(step))*Math.PI/8;
                double u=rad*Math.Cos(local),v=rad*Math.Sin(local);
                double segment=Span(u,23.32,27.97,.2)*Span(v,-3.22,3.22,.19);
                c=12+109*Ramp(rad,32,1);
                c+=segment*(254-c);
                a=255;
            }else if(energy){
                double dx=x-65.4,dy=y-63.69,rad=Math.Sqrt(dx*dx+dy*dy);
                r=(112-.73*dy+45*Tent(rad-29.1,.94))*Ramp(rad,31.42,30.53);
                a=255*Ramp(y+.644*x,104.71,105.6);
            }else{
                // Danger is additive on a black field. Do not expand the
                // pulsing warning to the full extent of the damage arc.
                double dx=x-128.25,dy=y-128;
                double rad=Math.Sqrt(dx*dx+dy*dy);
                double t=128-rad;
                double mask=Ramp(Math.Abs(Math.Atan2(dx,-dy)),.452,.095);
                r=Sample(t-.39,edge)*mask;
                c=r*.024;a=255;
            }
            int o=4*(j*w+i);
            raw[o]=Byte(r);raw[o+1]=Byte(c);raw[o+2]=Byte(b);raw[o+3]=Byte(a);
        }
        return raw;
    }
    static void DialLayer(string id,double x,double y,out double r,out double g0,out double b,out double a){
        r=g0=b=0;a=0;
        if(id=="wheel_bg_name_black"){
            double d=Math.Abs(62.03-x);
            double frame=Span(y,12,14,.32)+Span(y,115,117,.32);
            double live=Span(y,13,116,.4);
            r=g0=b=255*Sat(frame*1.25);
            a=161*live*Ramp(d,36,2);
            a+=(255*Ramp(d,40,7)-a)*frame;
            return;
        }
        double x0=x-64,y0=y-64;
        double rad=Math.Sqrt(x0*x0+y0*y0);
        double tx=Math.Abs(x0),ty=Math.Abs(y0);
        double near=Math.Min(tx,ty),far=Math.Max(tx,ty);
        double gap=(far-near)*.70710678;
        double d1=Math.Min(Math.Min(46.43-rad,rad-10.63),gap-3.66);
        double t=Math.Exp(-((far-31.12)*(far-31.12)+near*near)*.00268);
        double circle=Math.Sqrt((x-65.32)*(x-65.32)+(y-63.95)*(y-63.95));
        double outer=Ramp(circle,58.74,58.06);
        double haze=Ramp(circle,64,58.1);
        switch(id){
            case "wheel_highlight":
                // This sprite is rotated for each possible selection.
                r=g0=b=255*Ramp(-y0-tx,-.32,.32);
                a=255*(outer+(1-outer)*.23*haze);return;
            case "wheel_outline":
                double shine=Ramp(d1,-.38,1.66);
                r=g0=b=(125+123*t)*shine;
                a=(255-shine*Ramp(d1,1.66,6.21)*108*t)*(outer+(1-outer)*.22*haze)*Ramp(rad,6.74,7.53);
                return;
            case "wheel_orders_contour_blue":
                double edge=Ramp(d1,-.27,.4);
                r=edge*(22+43*t);g0=edge*(29+48*t);b=edge*(39+54*t);a=255;return;
            case "wheel_gray_bg":
                double e=Math.Min(Math.Min(48.11-rad,rad-10.8),gap-1.48);
                double l=Ramp(e,.54,3.54);
                double glint=Tent(e-.56,.6)*Ramp(-y0,-40,42);
                r=g0=b=4+l*(41+37*t)+glint*173;
                a=255*Ramp(e,-.42,.25)+94*Ramp(e,-10.25,-.29)*Ramp(e,.22,-.5);
                return;
            case "wheel_glow":
                r=g0=b=255*Ramp(rad,63,16);a=255;return;
            default:throw new FormatException(id);
        }
    }
    // The animation is driven by the game. Only rebuild coverage, penumbra
    // and the independent left / centre / right selector channels.
    static byte[] ActionRing(string id,int width,int height,int z){
        bool inner=id.Contains("_fill");
        bool codes=id.Contains("_alpha");
        bool glow=id.EndsWith("_glow");
        bool empty=id.Contains("_empty");
        bool outside=id=="action_menu_timing_glow";
        byte[] raw=new byte[width*height*4];
        for(int j=0;j<height;j++)for(int i=0;i<width;i++){
            int p=(j*width+i)*4;
            double u=(i+.5)/z,v=(j+.5)/z;
            double x=u-(inner?64.47:64.73),y=v-(inner?46.16:56.15);
            double radius=Math.Sqrt(x*x+y*y),angle=Math.Atan2(x,-y)*180/Math.PI;
            double d=radius-((codes||outside)?(inner?24.66:41.61):(inner?(empty?24.92:25.13):(empty?41.93:42.47)));
            double off=Math.Abs(d);
            double green=0,red=0,blue=0,alpha=255;
            double soft=Ramp(Math.Abs(angle),inner?97:99,inner?82:83);
            if(codes||outside){
                double bar=Ramp(off,inner?3.47:5.67,inner?2.36:4.39);
                if(codes && inner){
                    red=bar*255*soft;
                    green=223*(1-bar)*Math.Exp(-Math.Pow((off-3.13)/3.12,2))*soft;
                    blue=u>=64?255:0;
                }else {
                    double shadow=(1-bar)*Math.Exp(-Math.Pow((off-5.03)/5.61,2))*soft;
                    if(codes){
                        double mask=bar*255*soft;
                        red=mask*Ramp(angle,-30.31,-31.49);
                        green=mask*Ramp(angle,37.22,35.42);
                        blue=mask;
                        alpha=229*shadow;
                    }else green=226*shadow;
                }
            }else{
                double fill=Ramp(off,inner?2.47:3.41,inner?1.07:2.06);
                double notch=inner?1:Ramp(Math.Abs(Math.Abs(angle)-32.82),.25,1.67);
                double bevel=Tent(d-(inner?.98:1.55),inner?.78:1.09);
                double lit=fill*notch*Ramp(Math.Abs(angle),inner?85.73:84.88,inner?83.31:83.97);
                double stripe=(4+23*Tent(d+(inner?1.98:2.92),1.01))*Ramp(off,inner?3:5,1.26)*soft;
                double light=lit*(empty?243+10*bevel:205+34*bevel)+stripe;
                green=light;
                red=blue=light*(glow?.021:(empty?.98:.78));
            }
            raw[p]=Byte(red);raw[p+1]=Byte(green);raw[p+2]=Byte(blue);raw[p+3]=Byte(alpha);
        }
        return raw;
    }
}
