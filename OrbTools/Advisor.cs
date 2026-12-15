// Hex3lune's WitchWare. AGPL-3.0 with the terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    Label profileAdvice;

    // Two recent, comparable runs can refine the hardware estimate. A light
    // run cannot tell us whether this PC will keep up at a higher resolution.
    static int MeasuredProfile(IEnumerable<Adventure> history,int height,long now) {
        if(height<=1080)return -1;
        var samples=history.Where(e=>e.Tag==LocalReleaseTag && e.Comparable &&
            e.Frames.Profile==1 && e.Frames.FrameSize.EndsWith("x"+height,StringComparison.Ordinal) &&
            e.Utc<=now && now-e.Utc<=TimeSpan.TicksPerDay*30).OrderByDescending(e=>e.Utc).ToList();
        if(samples.Count<2)return -1;
        var current=samples[0];
        var previous=current.Previous(samples);
        if(previous==null)return -1;
        var pair=new[]{current.Frames,previous.Frames};
        if(pair.All(f=>f.Average>=59000 && f.Low>=55000 && f.Stalls==0))return 0;
        // Avoid mistaking a 30 FPS cap for limited hardware.
        if(pair.All(f=>f.Average<55000 && Math.Abs(f.Average-30000)>1000))return 1;
        return -1;
    }

    int SuggestedProfile(){
        var settings=ReadSettings();
        bool measured;
        return SuggestedProfile(settings,settings.Resolution,out measured);
    }
    int SuggestedProfile(GameOptions.Values settings,int height,out bool fromHistory){
        ReadAdventures();
        int measured=settings.FpsOverride==30?-1:MeasuredProfile(adventures,height,DateTime.UtcNow.Ticks);
        fromHistory=measured>=0;
        return fromHistory?measured:Detect();
    }

    // Invoked only when the user opens Settings. No profile or file writes.
    void ShowProfileAdvice(){
        if(profileAdvice==null){
            profileAdvice=TextAt(this,"",AreaX+252,41,AreaW-252,43,14,Lilac,true);
            profileAdvice.TextAlign=ContentAlignment.MiddleRight;
            options.VisibleChanged+=delegate{profileAdvice.Visible=options.Visible && videoTab.Checked;};
            videoTab.CheckedChanged+=delegate{profileAdvice.Visible=options.Visible && videoTab.Checked;};
            resolution.SelectedIndexChanged+=delegate{
                if(options.Visible && editing!=null)RefreshProfileAdvice();
            };
        }
        RefreshProfileAdvice();
        profileAdvice.Visible=videoTab.Checked;
        profileAdvice.BringToFront();
    }
    void RefreshProfileAdvice(){
        if(resolution.SelectedIndex<0)return;
        int height=Heights[resolution.SelectedIndex];
        bool measured;
        int index=SuggestedProfile(editing,height,out measured);
        string name=index==1?"«Слабый ПК»":"«Мощный ПК»";
        profileAdvice.Text=(measured?"По замерам FPS":"По характеристикам ПК")+"\nСоветуем "+name;
        profileAdvice.AccessibleName="Рекомендуемый профиль "+name;
        string reason=!measured?hardwareText:
            "Два сеанса в одной главе на профиле «Мощный ПК» при "+height+"p.\n"+
            (index==0?"Среднее от 59 FPS, 1% low от 55 FPS, без кадров от 50 мс.":
                "Оба раза в среднем меньше 55 FPS. Попробуйте 1080p.");
        profileAdvice.AccessibleDescription=reason+"\nПрофиль изменится только после вашего выбора.";
        tips.SetToolTip(profileAdvice,profileAdvice.AccessibleDescription);
    }
}
