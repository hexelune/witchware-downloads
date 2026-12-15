// Hex3lune's WitchWare. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using System.Web.Script.Serialization;

internal sealed partial class OrbitalsPC {
    PerformanceCard fpsCard;
    Key fpsDetails;
    bool fpsLog,fpsEmpty;
    PerformanceSample fpsData;
    const string FpsDetailsHelp="График и подробный отчёт по последней сессии.";

    void BuildPerformanceReport() {
        fpsCard=new PerformanceCard {Bounds=new Rectangle(0,0,AreaW,262),Visible=false};
        busy.Controls.Add(fpsCard);
        fpsDetails=Btn(busy,"Подробности",0,283,248,45,PanelColor,TogglePerformanceDetails,"guide");
        fpsDetails.Visible=false;
        tips.SetToolTip(fpsDetails,FpsDetailsHelp);
    }
    void ResetPerformanceReport() {
        fpsCard.Visible=fpsDetails.Visible=fpsLog=fpsEmpty=false;
        fpsCard.ResetSelection();
        fpsCard.Sample=fpsData=null;
        fpsDetails.Text="Подробности";
        fpsDetails.AccessibleDescription=null;
        tips.SetToolTip(fpsDetails,FpsDetailsHelp);
    }
    void TogglePerformanceDetails() {
        if(working || action!="fps" || fpsData==null)return;
        fpsLog=!fpsLog;
        output.Visible=fpsLog;
        fpsCard.Visible=!fpsLog;
        fpsDetails.Text=fpsLog?"К сводке":"Подробности";
        fpsDetails.Glyph=fpsLog?"fps":"guide";
        busy.Invalidate();
        if(fpsLog) {
            output.BringToFront();
            output.SelectionStart=output.SelectionLength=0;
            output.ScrollToCaret();
        }
    }

    // Unknown or older command-line tools can still display their plain text.
    void ReadPerformanceSample(string message) {
        if(message.Length>8192)return;
        try {
            var parser=new JavaScriptSerializer {MaxJsonLength=8192,RecursionLimit=6};
            var sample=parser.Deserialize<PerformanceSample>(message);
            if(sample!=null && sample.Valid())fpsData=sample;
        } catch(ArgumentException){} catch(InvalidOperationException){} catch(FormatException){} catch(OverflowException){}
    }
    void FinishPerformanceReport(bool ok) {
        title.Text="Отчёт FPS";
        pair.Visible=request.Visible=bar.Visible=false;
        output.Height=240;
        busy.Invalidate();
        if(ok && fpsEmpty && fpsData==null) {
            hint.Text="Здесь появится график за последнюю минуту игры.";
            output.Visible=false;
            fpsCard.AccessibleName="Пока нет замера. Поиграйте минуту без пауз, выйдите из игры и откройте отчёт.";
            fpsCard.Visible=true;
            fpsCard.BringToFront();
            fpsCard.Invalidate();
            return;
        }
        if(!ok || fpsData==null) {
            hint.Text=ok?"Для первого отчёта запустите игру и завершите сеанс.":
                "Не удалось прочитать замер. Проверьте сообщение ниже.";
            if(ok && output.TextLength>0 && !output.Text.StartsWith("Пока нет записанных кадров"))
                hint.Text="Замер включает меню, загрузки и паузы.";
            output.SelectionStart=output.SelectionLength=0;
            output.ScrollToCaret();
            return;
        }
        hint.Text=fpsData.Heading();
        output.Visible=false;
        fpsDetails.Glyph="guide";
        string details=fpsData.GraphicsDetails();
        fpsDetails.AccessibleDescription=details;
        tips.SetToolTip(fpsDetails,details??FpsDetailsHelp);
        fpsCard.Sample=fpsData;
        fpsCard.AccessibleName="Отчёт FPS. "+fpsData.Description();
        fpsCard.Help=tips;
        fpsCard.Visible=fpsDetails.Visible=true;
        fpsCard.BringToFront();
        fpsCard.Invalidate();
    }

    // Wire format of fps.py --launcher. No capture, timing or polling during play.
    sealed class PerformanceSample {
        public string source {get;set;}
        public double start_s {get;set;}
        public double end_s {get;set;}
        public double average_fps {get;set;}
        public double? low_1pct_fps {get;set;}
        public double max_ms {get;set;}
        public int? at_least_50ms {get;set;}
        public int? prewarmed {get;set;}
        public int? listed {get;set;}
        public int? created {get;set;}
        public string source_size {get;set;}
        public string viewport {get;set;}
        public bool minimized {get;set;}
        public bool log_matched {get;set;}
        public bool? command_skips {get;set;}
        public int[] half_dips {get;set;}
        public int[] local_dips {get;set;}
        public int[] fps_series {get;set;}
        public double[] peak_ms_series {get;set;}
        internal bool Valid() {
            if(source!="frames.csv" && source!="Orbitals.log")return false;
            if(!(average_fps>0 && average_fps<100000 && end_s>start_s && start_s>=0 && end_s<1e10 &&
                 max_ms>=0 && max_ms<1e10))return false;
            if(fps_series==null || fps_series.Length>60 || Array.Exists(fps_series,n=>n<0 || n>=100000))return false;
            if(peak_ms_series!=null && (peak_ms_series.Length!=fps_series.Length ||
               Array.Exists(peak_ms_series,n=>!(n>=0 && n<=max_ms))))return false;
            if(source=="frames.csv" && (!low_1pct_fps.HasValue || !(low_1pct_fps>0 && low_1pct_fps<100000) ||
                !at_least_50ms.HasValue || at_least_50ms<0))return false;
            return true;
        }
        static readonly CultureInfo Ru=CultureInfo.GetCultureInfo("ru-RU");
        internal static string Number(double n) {return n.ToString("0.#",Ru);}
        internal static string Count(int? n) {return n.HasValue && n.Value>=0?n.Value.ToString("N0",Ru):"—";}
        static bool Dips(int[] pair) {
            return pair!=null && pair.Length==2 && pair[0]>=0 && pair[1]>=0 && (pair[0]>0 || pair[1]>0);
        }
        string GraphicsNotice() {
            if(!log_matched)return "";
            bool half=Dips(half_dips),local=Dips(local_dips);
            if(command_skips==true)return half || local?"За сеанс  ·  пропуски отрисовки и краткие затемнения":
                "За сеанс  ·  пропуски команд отрисовки";
            if(half && local)return "За сеанс  ·  затемнения половины экрана и отдельных зон";
            if(half)return "За сеанс  ·  краткие затемнения половины экрана";
            return local?"За сеанс  ·  краткие локальные затемнения":"";
        }
        internal string GraphicsDetails() {
            if(GraphicsNotice()=="")return null;
            string text="За весь сеанс";
            if(command_skips==true)text+="\nВ журнале Vulkan есть пропуски команд отрисовки.";
            if(Dips(half_dips) || Dips(local_dips)) {
                text+="\nПадения яркости на 1–3 кадра";
                if(Dips(half_dips))text+="\nПоловина экрана   ·   слева "+Count(half_dips[0])+", справа "+Count(half_dips[1]);
                if(Dips(local_dips))text+="\nОтдельные участки   ·   слева "+Count(local_dips[0])+", справа "+Count(local_dips[1]);
                text+="\nПри движении и смене сцен возможны ложные срабатывания."+
                    "\nПо яркости нельзя установить, исчезал ли объект.";
            }
            return text;
        }
        internal string Heading() {
            string first=source=="Orbitals.log"?"Оценка по журналу":"Последний отрезок";
            first+="  ·  "+(end_s-start_s<0.1?"менее 0,1 с":Number(end_s-start_s)+" с");
            string notice=minimized?"":GraphicsNotice();
            if(log_matched && !String.IsNullOrEmpty(source_size)) {
                if(!String.IsNullOrEmpty(viewport) && source_size!=viewport && notice!="")
                    first+="  ·  "+source_size.Replace('x','×')+" → "+viewport.Replace('x','×');
                else if(!String.IsNullOrEmpty(viewport) && source_size!=viewport)
                    first+="\nКадр "+source_size.Replace("x"," × ")+"  ·  Вывод "+viewport.Replace("x"," × ");
                else first+="  ·  "+source_size.Replace("x"," × ");
            }
            return first+"\n"+(log_matched && minimized?"Окно сворачивалось. Замер может быть неточным.":
                "В замер входят меню, загрузки и паузы.")+(notice==""?"":"\n"+notice);
        }
        internal string Warmup() {
            return log_matched && listed>0 && prewarmed>=0 && prewarmed<=listed?
                Count(prewarmed)+" из "+Count(listed):"нет данных";
        }
        internal static string Interval(double ms) {
            return ms>=1000?Number(ms/1000)+" с":Number(ms)+" мс";
        }
        internal string Peak() {return Interval(max_ms);}
        internal string Description() {
            return Heading()+". Средняя частота "+Number(average_fps)+" FPS. 1% low "+
                (low_1pct_fps.HasValue?Number(low_1pct_fps.Value):"нет данных")+
                ". Максимум "+Peak()+". Кадров от 50 мс — "+Count(at_least_50ms)+". Прогрев Vulkan — "+Warmup()+".";
        }
    }

    sealed class PerformanceCard : Control {
        internal PerformanceSample Sample;
        internal ToolTip Help;
        int selected=-1;
        const int PlotX=54, PlotWidth=386;
        internal void ResetSelection() {
            selected=-1;
            if(Help!=null)Help.SetToolTip(this,null);
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if(Sample==null)return;
            int n=Sample.fps_series.Length;
            bool inside=e.X>=PlotX && e.X<PlotX+PlotWidth && e.Y>=105 && e.Y<=176;
            int i=n==0 || !inside?-1:((e.X-PlotX+1)*n-1)/PlotWidth;
            if(i!=selected) {selected=i; Invalidate(new Rectangle(0,77,Width,107));}
            string tip=e.Y<72?"1% low — частота по 1% самых медленных кадров.":
                e.Y>225?"Сколько графических конвейеров Vulkan подготовлено заранее за весь сеанс.":"";
            if(Help!=null && Help.GetToolTip(this)!=tip)Help.SetToolTip(this,tip);
        }
        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e);
            ResetSelection();
            Invalidate();
        }
        internal PerformanceCard() {
            DoubleBuffered=true;
            BackColor=Ink;
            TabStop=false;
            AccessibleRole=AccessibleRole.Graphic;
        }
        static void Print(Graphics g,string value,int x,int y,int w,int h,int size,Color color,bool bold=false,bool right=false) {
            using(var font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
                TextRenderer.DrawText(g,value,font,new Rectangle(x,y,w,h),color,Mid|(right?TextFormatFlags.Right:0));
        }
        static void Metric(Graphics g,int x,int width,string name,string value,Color color) {
            Print(g,name,x,11,width,20,14,Muted);
            Print(g,value,x,31,width,36,value.Length>8?22:27,color,true);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var d=Sample;
            Graphics g=e.Graphics;
            if(d==null) {
                Tile(g,PanelColor,0,0,AreaW,262,6);
                Mark(g,"fps",30,33,Lilac);
                Print(g,"Пока нет замера",54,15,380,35,20,Pale,true);
                Fill(g,Edge,18,63,420,1);
                string[] steps={"Начните игру и доберитесь до нужной сцены.",
                    "Поиграйте минуту без пауз и сворачивания окна.",
                    "Выйдите из игры и откройте «Отчёт FPS»."};
                for(int i=0;i<steps.Length;i++){
                    int y=79+i*48;
                    Print(g,(i+1).ToString(),21,y,24,34,17,Blush,true);
                    Print(g,steps[i],51,y,392,34,15,Pale);
                }
                return;
            }
            Tile(g,PanelColor,0,0,AreaW,184,6);
            Metric(g,16,128,"Средний FPS",(d.source=="Orbitals.log"?"≈ ":"")+PerformanceSample.Number(d.average_fps),Pale);
            Metric(g,160,103,"1% low",d.low_1pct_fps.HasValue?PerformanceSample.Number(d.low_1pct_fps.Value):"—",Lilac);
            Metric(g,280,161,"Макс. время кадра",d.Peak(),d.max_ms>=50?Gold:Pale);
            Fill(g,Edge,142,18,1,39);
            Fill(g,Edge,263,18,1,39);
            Fill(g,Edge,16,75,424,1);
            if(d.fps_series.Length==0) {
                Print(g,d.source=="Orbitals.log"?"Для графика нужна запись отдельных кадров.":"Для графика нужна хотя бы секунда записи.",
                    16,91,424,26,15,Pale,true);
                Print(g,"Подробности доступны в текстовом отчёте.",16,119,420,26,14,Muted);
            } else {
                Bars(g,d.fps_series);
            }
            Print(g,"Долгие кадры  ·  от 50 мс",2,194,233,24,15,Muted);
            Print(g,PerformanceSample.Count(d.at_least_50ms),238,194,216,24,16,d.at_least_50ms>0?Gold:Pale,true,true);
            Fill(g,Edge,2,225,452,1);
            Print(g,"Прогрев Vulkan за сеанс",2,232,225,24,15,Muted);
            Print(g,d.Warmup(),228,232,226,24,16,d.log_matched && d.prewarmed<d.listed?Gold:Lilac,true,true);
        }
        void Bars(Graphics g,int[] values) {
            if(selected>=0 && selected<values.Length) {
                double from=Sample.end_s-values.Length+selected;
                string period=PerformanceSample.Number(from)+"–"+PerformanceSample.Number(from+1)+" с";
                Print(g,period,16,79,166,25,14,Pale,true);
                string metric=values[selected]+" FPS";
                if(Sample.peak_ms_series!=null && values[selected]>0)
                    metric+="  ·  Макс. "+PerformanceSample.Interval(Sample.peak_ms_series[selected]);
                Print(g,metric,184,79,256,25,14,Gold,true,true);
            } else {
                Print(g,"FPS по секундам",16,79,204,25,14,Pale,true);
                Fill(g,Blush,334,88,7,7);
                Print(g,"Ниже 50 FPS",347,79,96,25,14,Muted);
            }
            int peak=60;
            foreach(int n in values)peak=Math.Max(peak,n);
            int scale=((peak+9)/10)*10;
            const int left=PlotX, width=PlotWidth, bottom=168, height=54;
            for(int j=0;j<=2;j++) {
                int y=bottom-j*height/2;
                Print(g,(scale*j/2).ToString(),5,y-9,41,18,12,Muted,false,true);
                Fill(g,Edge,left,y,width,1);
            }
            for(int i=0;i<values.Length;i++) {
                int x=left+i*width/values.Length;
                int next=left+(i+1)*width/values.Length;
                int h=(values[i]*height+scale/2)/scale;
                var color=i==selected?Gold:values[i]<50?Blush:Lilac;
                if(values[i]==0)Fill(g,color,x,bottom,Math.Max(1,next-x-2),1);
                else Fill(g,color,x,bottom-Math.Max(h,1),Math.Max(1,next-x-2),Math.Max(h,1));
            }
        }
    }
}
