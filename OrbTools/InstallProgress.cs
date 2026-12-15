// Hex3lune's Witchware. AGPL-3.0 with the terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    SetupView setupProgress;
    Key setupJournal,setupChoice;
    bool showSetupLog,preparingForPlay;
    string playTitle,playHint;
    int skippedShaders;
    string publishedEstimate="";

    [StructLayout(LayoutKind.Sequential)]
    struct FlashInfo {
        internal uint Size;
        internal IntPtr Window;
        internal uint Flags,Count,Timeout;
    }
    [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FlashInfo info);
    void NotifySetupResult(bool ok) {
        Text=(ok?(action=="install"?"Установка завершена":"Шейдеры проверены"):"Подготовка прервана")+"  ·  Orbitals";
        if(preview || !IsHandleCreated || ContainsFocus)return;
        // Flash the taskbar button three times. Do not steal focus or play a sound.
        var flash=new FlashInfo {Size=(uint)Marshal.SizeOf(typeof(FlashInfo)),Window=Handle,Flags=2,Count=3};
        FlashWindowEx(ref flash);
    }

    string ShaderNotice() {
        return setupProgress.ShaderNotice(skippedShaders);
    }

    // Missing cache on Play. Restore the original network / local screen
    // before invitations and role selection arrive from the same process.
    void PrepareForPlay(bool start) {
        if(!working || start==preparingForPlay || trackedGame!=null ||
           (action!="offline" && action!="host" && action!="join" && action!="web-host" && action!="web-join"))return;
        preparingForPlay=start;
        if(start) {
            playTitle=title.Text;
            playHint=hint.Text;
            cancel.Visible=cancel.Enabled=false;
            SetSetupView("prepare");
            ActivityProgress("controls");
        } else {
            setupProgress.Finish(true,false);
            SetSetupView(action);
            Text=Brand+"  ·  Orbitals";
            title.Text=playTitle;
            hint.Text=playHint;
            output.Clear();
            if(skippedShaders>0)Line(ShaderNotice());
            request.Visible=pair.Visible=bar.Visible=true;
            cancel.Enabled=cancel.Visible=action!="offline";
            Status(presenceMode);
        }
    }

    void BuildSetupProgress() {
        setupProgress=new SetupView { Bounds=new Rectangle(0,0,AreaW,262), Visible=false };
        setupProgress.EstimateChanged=delegate {
            if(working && atelierKey.StartsWith("install_",StringComparison.Ordinal) &&
               publishedEstimate!=setupProgress.Estimate)PublishPresence();
        };
        busy.Controls.Add(setupProgress);
        setupJournal=Btn(busy,"Журнал",0,283,248,45,PanelColor,ToggleSetupLog,"guide");
        setupChoice=Btn(busy,"Изменить",132,283,150,45,PanelColor,delegate {
            if(working)return;
            if(CanService()){ShowService();return;}
            InstallPage();
        });
        setupChoice.Visible=false;
        setupJournal.Visible=false;
    }

    void ShowRetryOptions() {
        setupJournal.Width=124;
        setupJournal.Text="Журнал";
        setupChoice.Text=CanService()?"Сервис":"Изменить";
        setupChoice.Visible=true;
        back.SetBounds(290,283,166,45);
    }

    void SetSetupView(string job) {
        bool setupJob=job=="install" || job=="prepare";
        showSetupLog=false;
        setupChoice.Visible=false;
        setupJournal.Width=248;
        back.SetBounds(260,283,196,45);
        busy.Invalidate();
        setupJournal.Visible=setupProgress.Visible=setupJob;
        output.Visible=!setupJob;
        output.Height=setupJob?240:141;
        if(!setupJob)return;
        setupJournal.Text="Открыть журнал";
        request.Visible=pair.Visible=bar.Visible=false;
        setupProgress.BringToFront();
        setupProgress.Begin(job=="prepare");
        title.Text=job=="install"?"Установка Orbitals":"Подготовка шейдеров";
        hint.Text=job=="install"?"Первая установка может занять больше часа. Общая оценка учитывает сборку, проверку и подготовку шейдеров.":
            "Общая оценка учитывает поиск, обработку, сохранение и проверку шейдеров. Окно можно свернуть.";
    }

    void ToggleSetupLog() {
        showSetupLog=!showSetupLog;
        busy.Invalidate();
        setupProgress.Visible=!showSetupLog;
        output.Visible=showSetupLog;
        setupJournal.Text=setupChoice.Visible?(showSetupLog?"Прогресс":"Журнал"):(showSetupLog?"Показать прогресс":"Открыть журнал");
        if (showSetupLog) {
            output.BringToFront();
            output.SelectionStart=output.TextLength;
            output.ScrollToCaret();
        }
    }

    void FinishSetupView(bool ok,bool cancelled) {
        if(showSetupLog)ToggleSetupLog();
        setupProgress.Finish(ok,cancelled,cancelled && action=="install" && pendingSource!=null);
        if (ok) {
            hint.Text=skippedShaders>0?ShaderNotice():action=="install"?"Всё готово. Выберите локальную или сетевую игру.":"Шейдеры готовы к следующему запуску.";
            return;
        }
        title.Text=cancelled?"Подготовка отменена":"Не удалось завершить";
        string log=output.Text.ToLowerInvariant();
        if(cancelled)hint.Text="Можно повторить подготовку позднее. Встроенные компоненты будут проверены заново.";
        else if(log.Contains("неполный") || log.Contains("truncated") || log.Contains("nup archive") || log.Contains("полную orbitals"))
            hint.Text="Убедитесь, что файл скопирован полностью. Проверьте совместимость в справке (F1).";
        else if(log.Contains("не удалось подготовить шейдеры"))
            hint.Text="Откройте журнал для подробностей. Подготовку можно повторить из меню игры кнопкой «Шейдеры».";
        else if(log.Contains("встроенный компонент") || log.Contains("download failed") || log.Contains("offline component"))
            hint.Text="Замените лаунчер исправной копией и продолжите установку в той же папке.";
        else if(log.Contains("disk space") || log.Contains("no space left") || log.Contains("недостаточно места"))
            hint.Text="На диске не хватает места. Освободите место и повторите установку.";
        else if(log.Contains("access denied") || log.Contains("permission denied") || log.Contains("отказано в доступе"))
            hint.Text="Нет доступа к файлам. Закройте игру и проверьте, что в эту папку можно записывать файлы.";
        else if(log.Contains("файл отличается от комплекта"))
            hint.Text="Файлы отличаются от комплекта. В журнале указано имя файла. Для новой установки выберите пустую папку.";
        else hint.Text="Откройте журнал, чтобы увидеть причину. Если нужна помощь, скопируйте последние строки.";
    }

    // The upper estimate covers the entire job. Only the lower bar uses a phase counter.
    sealed class SetupView : Control {
        static readonly string[] Steps={"Файлы","Распаковка","Среда","Сборка","Проверка","Шейдеры"};
        static readonly CultureInfo Ru=CultureInfo.GetCultureInfo("ru-RU");
        readonly Stopwatch clock=new Stopwatch();
        readonly Timer timer=new Timer();
        // Seconds from one clean QA run (excluding pauses and repeated setup).
        // These are relative costs, never a countdown. Hold at the last
        // milestone when an operation has no actual counter. Jump on cache hits.
        static readonly string[] Order={"kit","components","extract","gcc","analysis","generate",
            "compile","link","verify","controls","shader_scan","shader_decode","shaders","shader_save","shader_verify"};
        static readonly int[] Cost={17,26,9,14,161,437,1207,27,1,4,2,24,1178,55,117};
        static readonly int[] Offsets=BuildOffsets();
        static int[] BuildOffsets() {
            int[] offsets=new int[Order.Length+1];
            for(int i=0;i<Cost.Length;i++)offsets[i+1]=offsets[i]+Cost[i];
            return offsets;
        }
        internal static int Rank(string key) {
            switch(key) {
                case "resume": case "python":key="kit";break;
                case "vulkan": case "runtime":key="gcc";break;
            }
            return Array.IndexOf(Order,key);
        }
        internal bool CanAdvance(string key) {
            int rank=Rank(key);
            return !finished && rank>=0 && (phase==null || rank>=Rank(phase) ||
                    (single && phase=="shader_scan" && key=="controls" && Total==0));
        }
        int overall;
        internal string OverallLabel {
            get {
                if(success)return "100%";
                if(overall==0)return phase=="kit"||phase=="resume"||phase=="python"?"0%":"< 1%";
                return "≈ "+overall+"%";
            }
        }
        void Measure(string key,int value,long done,long total) {
            int index=Rank(key);
            int start=single?Offsets[Rank("shader_scan")]:0;
            double part=total>0?(double)done/total:Math.Max(0,value)/100.0;
            double work=Offsets[index]-start+part*Cost[index];
            double ratio=work/(Offsets[Cost.Length]-start);
            // Completion is acknowledged by the installer, never by the last counter.
            overall=Math.Max(overall,Math.Min(99,(int)Math.Round(100*ratio)));
        }

        // Derive an operation ETA only from forward movement. Store at most
        // one sample per second, dropping cache head starts and stale windows.
        struct Sample {
            internal double At;
            internal long Count;
            internal Sample(double at,long count) {At=at; Count=count;}
        }
        readonly System.Collections.Generic.Queue<Sample> samples=new System.Collections.Generic.Queue<Sample>();
        double lastAdvance,lastSample;
        void Observe(double now,string key,int value,long done,long total) {
            bool reset=phase!=key || total!=Total || done<Done;
            if(!reset && done==Done && value==percent)return;
            // The compiler reports batches of ten. A cached burst can advance
            // hundreds of files in a second. Treat its end as a fresh baseline.
            bool compile=key=="compile";
            if(reset || now-lastAdvance>(compile?90:30) || (compile && now-lastAdvance<1))
                samples.Clear();
            lastAdvance=now;
            if(total<=0)return;
            while(samples.Count>0 && now-samples.Peek().At>(compile?180:90))samples.Dequeue();
            if(samples.Count==0 || now-lastSample>=1) {
                samples.Enqueue(new Sample(now,done));
                lastSample=now;
            }
        }
        internal Action EstimateChanged;
        internal string Estimate {
            get {return Remaining(clock.Elapsed.TotalSeconds);}
        }
        internal string WindowTitle {
            get {return (single?"Подготовка ":"Установка ")+OverallLabel+"  ·  "+caption+
                (percent<0?"":" "+percent+"%")+"  ·  Orbitals";}
        }
        internal long Done,Total;
        internal string ShaderNotice(int skipped) {
            // Verification counts every inspected key. Older kits only count
            // successfully prepared shaders in their final "shaders" message.
            bool verified=phase=="shader_verify" && Done==Total;
            bool legacy=phase=="shaders" && Done==Total-skipped;
            string result="Подготовка шейдеров завершена.";
            if(Total>skipped && (verified || legacy)) {
                string noun=Total%10==1 && Total%100!=11?"шейдера":"шейдеров";
                result="Готово "+(Total-skipped).ToString("N0",Ru)+" из "+Total.ToString("N0",Ru)+" "+noun+".";
            }
            return result+Environment.NewLine+"Пропущено "+skipped.ToString("N0",Ru)+". Переустановка игры не нужна.";
        }
        int step,percent;
        internal string StageRatio {get {return Ratio(step+1,Steps.Length);}}
        bool single,finished,success,cancelled,stopping,paused;
        string phase,caption,explanation;
        internal SetupView() {
            BackColor=Ink;
            DoubleBuffered=true;
            AccessibleRole=AccessibleRole.ProgressBar;
            timer.Tick+=delegate {
                UpdateWait(clock.Elapsed.TotalSeconds);
                if(Visible)Invalidate();
                if(Total>0 && EstimateChanged!=null)EstimateChanged();
            };
        }
        protected override void Dispose(bool disposing) {
            if(disposing)timer.Dispose();
            base.Dispose(disposing);
        }
        internal void Begin(bool shadersOnly) {
            single=shadersOnly;
            paused=finished=success=cancelled=stopping=false;
            phase=null;
            overall=0;
            clock.Restart();
            SetPhase(single?"shader_scan":"kit",-1,0,0);
            timer.Start();
        }
        internal void Cancelling() {
            stopping=true;
            UpdateWait(clock.Elapsed.TotalSeconds);
            Invalidate();
        }
        internal void Finish(bool ok,bool stopped,bool onHold=false) {
            clock.Stop();
            timer.Stop();
            finished=true;
            success=ok;
            cancelled=stopped;
            paused=onHold;
            waitNote="";
            AccessibleName=ok?"Готово":(paused?"На паузе":stopped?"Отменено":"Ошибка")+" · "+caption;
            Invalidate();
        }
        internal void SetPhase(string key,int value,long done,long total) {
            if(!CanAdvance(key))return;
            int current;
            string text,reason;
            switch(key) {
                case "resume":current=0;text="Возобновление";reason="Сверяю файлы после остановки установки.";break;
                case "kit":current=0;text="Подготовка файлов";reason="Проверяю комплект лаунчера и вашу копию игры.";break;
                case "python":current=0;text="Установка Python";reason="Распаковываю инструменты в папку лаунчера.";break;
                case "components":current=0;text="Проверка компонентов";reason="Все компоненты для сборки уже в лаунчере.";break;
                case "extract":current=1;text="Распаковка игры";reason="Проверяю данные вашей копии Orbitals.";break;
                case "gcc":current=2;text="Установка компилятора";reason="Готовлю инструменты для сборки игры.";break;
                case "vulkan":current=2;text="Настройка графики";reason="Устанавливаю компоненты для работы Vulkan.";break;
                case "runtime":current=2;text="Подготовка среды";reason="Настраиваю запуск игры на этом ПК.";break;
                case "analysis":current=3;text="Анализ кода игры";reason="Изучаю структуру игры. Это займёт несколько минут.";break;
                case "generate":current=3;text="Подготовка кода";reason="Перевожу инструкции игры в исходный код для ПК.";break;
                case "compile":current=3;text="Компиляция игры";reason="Собираю игру для Windows.";break;
                case "link":current=3;text="Сборка модуля игры";reason="Объединяю готовые файлы в один модуль.";break;
                case "verify":current=4;text="Проверка игры";reason="Проверяю модуль игры и поддержку локальной сети.";break;
                case "controls":current=4;text="Подсказки геймпадов";reason="Готовлю декодер, значки кнопок и рисунки геймпадов.";break;
                case "shader_scan":current=5;text="Поиск шейдеров";reason="Ищу графические эффекты в файлах игры.";break;
                case "shader_decode":current=5;text="Распаковка шейдеров";reason="Извлекаю данные и сверяю их с готовым кэшем.";break;
                case "shaders":current=5;text="Обработка шейдеров";reason="Готовлю графические эффекты для игры.";break;
                case "shader_save":current=5;text="Сохранение кэша";reason="Записываю файлы на диск. Это займёт несколько минут.";break;
                case "shader_verify":current=5;text="Проверка кэша";reason="Проверяю сохранённые шейдеры перед запуском.";break;
                default:return;
            }
            double now=clock.Elapsed.TotalSeconds;
            Observe(now,key,value,done,total);
            Measure(key,value,done,total);
            phase=key; step=current; caption=text; explanation=reason;
            percent=value; Done=done; Total=total;
            int interval=percent<0?100:1000;
            if(timer.Interval!=interval)timer.Interval=interval;
            waitNote=WaitNote(now);
            DescribeProgress();
            Invalidate();
        }
        // A quiet compiler can still be working. Only report the age of
        // the latest progress signal. Never cancel or restart an operation.
        string waitNote="";
        string WaitNote(double now) {
            if(finished || stopping || phase==null)return "";
            int minutes=(int)((now-lastAdvance)/60);
            bool measured=percent>=0 && percent<100;
            if(minutes<(measured?2:5))return "";
            return (measured?"Счётчик без изменений ":"Нет новых данных ")+minutes+" мин. Подробности в журнале.";
        }
        void UpdateWait(double now) {
            string note=WaitNote(now);
            if(note==waitNote)return;
            waitNote=note;
            DescribeProgress();
        }
        void DescribeProgress() {
            AccessibleName=(single?"Вся подготовка ":"Общий прогресс ")+OverallLabel+" · "+Stage()+" · "+caption+
                (percent>=0?" · "+percent+"%":"")+" · "+Summary()+(waitNote==""?"":" · "+waitNote);
        }
        string Stage() {
            return single?(phase=="controls"?"ПЕРЕД ЗАПУСКОМ":"ШЕЙДЕРЫ"):"ЭТАП "+(step+1)+" ИЗ "+Steps.Length;
        }
        string Summary() {
            if(paused)return "При продолжении проверю уже записанные файлы.";
            if(finished)return success?"Подготовка завершена.":cancelled?"Операция отменена.":"Подробности доступны в журнале.";
            if(stopping)return "Завершаю текущую операцию перед остановкой…";
            if(Total<=0)return explanation;
            if(phase=="extract")
                return "Распаковано "+(Done/1073741824d).ToString("0.00",Ru)+" из "+(Total/1073741824d).ToString("0.00",Ru)+" ГиБ";
            if(phase=="compile") {
                string noun=Total%10==1 && Total%100!=11?"файла":"файлов";
                return Done.ToString("N0",Ru)+" из "+Total.ToString("N0",Ru)+" "+noun;
            }
            string units=phase=="generate"?"Фрагменты кода":
                phase=="shaders"?"Обработано":phase=="shader_verify"?"Проверено":"Компоненты";
            return units+"   "+Done.ToString("N0",Ru)+" из "+Total.ToString("N0",Ru);
        }
        string Remaining(double now) {
            if(finished || stopping || Total<=0 || Done>=Total || phase=="components" ||
               samples.Count<3)return "";
            var first=samples.Peek();
            double elapsed=lastAdvance-first.At;
            if(elapsed<15 || Done<=first.Count)return "";
            // On slower PCs one batch can take over 30 s. Allow two
            // measured batch intervals before hiding a stale estimate.
            double stale=phase=="compile"?Math.Min(90,Math.Max(30,2*elapsed/(samples.Count-1))):30;
            if(now-lastAdvance>stale)return "";
            double left=(Total-Done)*elapsed/(Done-first.Count);
            if(left>86400)return "";
            if(left<60)return "< 1 мин";
            int minutes=(int)Math.Ceiling(left/60);
            return "≈ "+(minutes<60?minutes+" мин":minutes/60+" ч"+(minutes%60==0?"":" "+(minutes%60)+" мин"));
        }
        string TimeLabel() {
            string eta=Estimate;
            if(eta=="")return "";
            string task=phase=="compile"?"компиляции":phase=="generate"?"генерации":
                phase=="extract"?"распаковки":phase=="shaders"?"обработки":
                phase=="shader_verify"?"проверки":"операции";
            return "До конца "+task+" "+eta;
        }
        static void Write(Graphics g,string value,int x,int y,int w,int h,int size,Color color,
                          bool bold=false,TextFormatFlags align=TextFormatFlags.Left) {
            using(var font=new Font("Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
                TextRenderer.DrawText(g,value,font,new Rectangle(x,y,w,h),color,Mid|align);
        }
        protected override void OnPaint(PaintEventArgs e) {
            if(phase==null)return;
            var g=e.Graphics;
            int w=Width;
            bool failed=finished&&!success;
            Color tone=failed?Blush:Gold;
            string heading="Общий прогресс";
            Write(g,heading,0,0,w-135,34,20,Pale,true);
            Write(g,OverallLabel,w-136,-1,134,35,26,Blush,true,TextFormatFlags.Right);
            int length=w-8;
            Tile(g,PanelColor,4,43,length,10,3);
            int amount=length*(success?100:overall)/100;
            if(amount>0)Fill(g,Ice,4,43,amount,10);
            if(!failed && !stopping)Star(g,Math.Min(w-9,Math.Max(9,4+amount)),48,8,Gold);
            if(!single) {
                int stride=w/Steps.Length;
                for(int i=0;i<Steps.Length;i++) {
                    int x=i*stride+stride/2;
                    bool done=success||i<step;
                    if(i+1<Steps.Length)Fill(g,done?Lilac:Edge,x+12,77,stride-24,2);
                    if(done)BitmapGlyph(g,"......./......#/.....##/#...##./##.##../.###.../..#....",x,78,2,Lilac);
                    else if(i==step)Star(g,x,78,8,tone);
                    else Tile(g,Edge,x-4,74,8,8,2);
                    Write(g,Steps[i],i*stride,89,stride,22,12,done?Lilac:i==step?tone:Muted,
                          i==step,TextFormatFlags.HorizontalCenter);
                }
            }
            int y=single?81:121;
            Tile(g,PanelColor,0,y,w,141,8);
            Write(g,success?"ГОТОВО":Stage(),16,y+9,196,22,13,tone,true);
            var duration=clock.Elapsed;
            string elapsed=(duration.TotalHours>=1?(int)duration.TotalHours+":":"")+duration.Minutes.ToString("00")+":"+duration.Seconds.ToString("00");
            Write(g,(single?"С начала подготовки  ":"С начала установки  ")+elapsed,182,y+9,w-199,22,14,Muted,false,TextFormatFlags.Right);
            int level=success?100:percent;
            string label=success?(single?"Шейдеры проверены":"Игра готова"):caption;
            Write(g,label,15,y+32,w-122,34,20,Pale,true);
            int track=y+77;
            length=w-36;
            Tile(g,Ink,18,track,length,6,2);
            if(failed || stopping) {
                Write(g,stopping&&!finished?"Остановка":paused?"На паузе":cancelled?"Отменено":"Ошибка",w-112,y+32,95,34,15,Blush,true,TextFormatFlags.Right);
                if(level>0)Fill(g,Muted,18,track,length*level/100,6);
            } else if(level<0) {
                int lead=(int)((length-72)*(1-Math.Cos(clock.Elapsed.TotalSeconds*2.7))/2);
                Tile(g,Lilac,18+lead,track,72,6,2);
                Star(g,54+lead,track+3,7,Pale);
            } else {
                Write(g,level+"%",w-104,y+32,87,34,20,Lilac,true,TextFormatFlags.Right);
                if(level>0)Fill(g,Lilac,18,track,length*level/100,6);
            }
            string eta=TimeLabel(),summary=Summary();
            int available=w-32;
            if(waitNote!="") {
                Write(g,summary,16,y+89,available,22,14,Pale);
                Write(g,waitNote,16,y+110,available,21,14,Gold);
                return;
            }
            using(var font=new Font("Segoe UI",14,GraphicsUnit.Pixel)) {
                int right=eta.Length==0?0:TextRenderer.MeasureText(g,eta,font,new Size(1000,30),Mid).Width+6;
                int left=TextRenderer.MeasureText(g,summary,font,new Size(1000,30),Mid).Width+6;
                if(left+right+8>available) {
                    Write(g,summary,16,y+89,available,22,14,Pale);
                    if(eta!="")Write(g,eta,16,y+110,available,21,14,Lilac);
                } else {
                    Write(g,summary,16,y+94,available-right,30,14,Pale);
                    if(eta!="")Write(g,eta,w-right-16,y+94,right,30,14,Lilac,false,TextFormatFlags.Right);
                }
            }
        }
    }
}
