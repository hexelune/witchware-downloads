// Hex3lune's Witchware. AGPL-3.0 with the terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

internal sealed partial class OrbitalsPC {
    // Nothing polls the game here. Only the existing process and chapter events
    // touch this state while Orbitals runs. No addresses, codes or log text persist.
    const int AdventureLimit=200;
    const string BookHeader="Witchware Orbitals 1";
    static string BookFile {get{return Path.Combine(Root,".witchware-adventures.tsv");}}
    readonly Stopwatch adventureClock=new Stopwatch();
    readonly List<Adventure> adventures=new List<Adventure>();
    Adventure currentAdventure,analyzing;
    long chapterSince;
    AdventureBook openBook;
    bool bookLoaded,bookReadOnly,bookUnsaved;
    string loadedBookPath;
    byte[] loadedBookBytes;

    internal sealed partial class Release {
        internal static bool IsHistoryTag(string tag){return Order(tag)!=null;}
    }

    sealed class Adventure {
        internal long Utc;
        internal int Seconds,Mode,Chapter; // local, waiting for peer, connected
        internal string Tag;
        internal bool LastMinuteInChapter;
        internal FrameReport Frames=new FrameReport();
        internal string ModeText {get{return Mode==0?"Локально":Mode==2?"С напарником":"Без подключения";}}
        internal string DateText {get{return new DateTime(Utc,DateTimeKind.Utc).ToLocalTime().ToString("dd.MM.yyyy   HH:mm");}}
        internal string Pack(){
            var f=Frames;
            var row=String.Join("\t",new long[]{Utc,Seconds,Mode,Chapter,f.Source,f.Span,f.Average,
                f.Low,f.Stalls,f.Profile,f.Minimized?1:0}.Select(x=>x.ToString(CultureInfo.InvariantCulture)));
            // Pre-beta.13 rows keep their 11 fields. Never guess a past version or resolution.
            if(Tag==null)return row;
            return row+"\t"+Tag+"\t"+(LastMinuteInChapter?"1":"0")+"\t"+(f.Geometry??"")+"\t"+(f.SteadySize?"1":"0");
        }
        internal static Adventure Read(string line) {
            var fields=line.Split('\t');
            var v=new long[11];
            bool extended=fields.Length==15;
            if(!extended && fields.Length!=v.Length)return null;
            for(int i=0;i<v.Length;i++)
                if(!Int64.TryParse(fields[i],NumberStyles.None,CultureInfo.InvariantCulture,out v[i]))return null;
            if(v[0]<new DateTime(2000,1,1).Ticks || v[0]>=new DateTime(9999,1,1).Ticks ||
               v[1]>Int32.MaxValue || v[2]>2 || v[3]>12 || v[4]>2 || v[5]>60000 ||
               v[6]>1000000 || v[7]>1000000 || v[8]>1200 || v[9]>2 || v[10]>1)return null;
            if(extended && (!Release.IsHistoryTag(fields[11]) || (fields[12]!="0" && fields[12]!="1") ||
               (fields[13]!="" && !FrameReport.ValidGeometry(fields[13])) ||
               (fields[14]!="0" && (fields[14]!="1" || fields[13]==""))))return null;
            return new Adventure{Utc=v[0],Seconds=(int)v[1],Mode=(int)v[2],Chapter=(int)v[3],
                Tag=extended?fields[11]:null,LastMinuteInChapter=extended && fields[12]=="1",
                Frames=new FrameReport{Source=(int)v[4],Span=(int)v[5],Average=(int)v[6],
                    Low=(int)v[7],Stalls=(int)v[8],Profile=(int)v[9],Minimized=v[10]!=0,
                    Geometry=extended && fields[13]!=""?fields[13]:null,SteadySize=extended && fields[14]=="1"}};
        }
        internal bool Comparable {
            get {
                var f=Frames;
                return Tag!=null && Seconds>=60 && Mode!=1 && Chapter>0 && LastMinuteInChapter &&
                    f.Source==1 && f.Span>=59000 && f.Low>0 && f.Average>=f.Low &&
                    !f.Minimized && f.Profile!=0 && f.Geometry!=null && f.SteadySize;
            }
        }
        internal Adventure Previous(IEnumerable<Adventure> entries) {
            if(!Comparable)return null;
            return entries.Where(e=>e.Utc<Utc && e.Comparable && e.Mode==Mode && e.Chapter==Chapter &&
                e.Frames.Profile==Frames.Profile && e.Frames.Geometry==Frames.Geometry)
                .OrderByDescending(e=>e.Utc).FirstOrDefault();
        }
        string VersionLabel {
            get {return Tag==null?"без версии":Tag.StartsWith("v0.1.0-beta.",StringComparison.Ordinal)?Tag.Substring(7):Tag;}
        }
        internal string Setup() {
            var f=Frames;
            if(VersionLabel.Length>20)
                return "WitchWare "+VersionLabel+(f.Geometry==null?"":"   ·   "+f.FrameSize.Replace('x','×'));
            return "WitchWare "+VersionLabel+(f.Profile==0?"":f.Profile==1?"   ·   Мощный ПК":"   ·   Слабый ПК")+
                (f.Geometry==null?"":"   ·   кадр "+f.FrameSize.Replace('x','×'));
        }
        static string Delta(int rate,int baseline){
            return ((rate-baseline)/1000.0).ToString("+0.0;−0.0;0.0")+" FPS";
        }
        internal string Comparison(IEnumerable<Adventure> entries) {
            if(Tag==null)return "В старой записи нет данных для сравнения.";
            if(!Comparable)return "Для сравнения нужна минута в одной главе\nс точным замером FPS и без сворачивания окна.";
            var last=Previous(entries);
            if(last==null)return "Пока нет замера в этой главе с тем же режимом,\nпрофилем и разрешением.";
            return "К сеансу "+last.DateText+"   ·   "+last.VersionLabel+
                "\nСреднее "+Delta(Frames.Average,last.Frames.Average)+"    ·    1% low "+Delta(Frames.Low,last.Frames.Low);
        }
    }

    // Keep an exact snapshot of the displayed history, including old-format rows.
    // Never delete a replacement, a link, or another installation's book.
    static class HistoryFile {
        [StructLayout(LayoutKind.Sequential)] struct FileDetails {
            public uint Attributes,CtimeLo,CtimeHi,AtimeLo,AtimeHi,MtimeLo,MtimeHi,Volume,SizeHi,SizeLo,Links,IndexHi,IndexLo;
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
        static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,
                                                 uint disposition,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileDetails info);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
        static extern uint GetFinalPathNameByHandleW(SafeFileHandle file,StringBuilder path,uint size,uint flags);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle file,int kind,ref byte value,uint size);

        internal static bool Failure(Exception ex) {
            return ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                ex is NotSupportedException || ex is System.Security.SecurityException;
        }
        internal static byte[] Read(byte[] removeIfMatching=null) {
            string path=BookFile;
            CheckRecoveryPath(path);
            const uint read=0x80000000,delete=0x10000,openReparse=0x00200000;
            using(var h=CreateFileW(path,removeIfMatching==null?read:read|delete,(uint)FileShare.Read,
                                    IntPtr.Zero,3,openReparse,IntPtr.Zero)) {
                FileDetails info;
                var name=new StringBuilder(32768);
                if(h.IsInvalid || !GetFileInformationByHandle(h,out info) || info.Links!=1 ||
                   ((FileAttributes)info.Attributes&(FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Device))!=0 ||
                   GetFinalPathNameByHandleW(h,name,(uint)name.Capacity,0)==0 ||
                   !String.Equals(name.ToString(),@"\\?\"+Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase))
                    throw new IOException();
                using(var file=new FileStream(h,FileAccess.Read)) {
                    if(file.Length>32768)throw new IOException();
                    byte[] data=new byte[(int)file.Length];
                    for(int i=0,n;i<data.Length;i+=n) {
                        n=file.Read(data,i,data.Length-i);
                        if(n<=0)throw new IOException();
                    }
                    if(removeIfMatching!=null) {
                        CheckRecoveryPath(path);
                        if(!data.SequenceEqual(removeIfMatching))throw new IOException();
                        byte remove=1;
                        if(!SetFileInformationByHandle(h,4,ref remove,1))throw new IOException();
                    }
                    return data;
                }
            }
        }
    }

    void ReadAdventures() {
        if(bookLoaded)return;
        bookLoaded=true;
        loadedBookPath=BookFile;
        loadedBookBytes=null;
        try {
            CheckRecoveryPath(BookFile);
            var file=new FileInfo(BookFile);
            if(!file.Exists)return;
            loadedBookBytes=HistoryFile.Read();
            string[] lines;
            using(var reader=new StreamReader(new MemoryStream(loadedBookBytes),new UTF8Encoding(false,true))) {
                var parsed=new List<string>();
                string line;
                while((line=reader.ReadLine())!=null)parsed.Add(line);
                lines=parsed.ToArray();
            }
            if(lines.Length==0 || lines[0]!=BookHeader || lines.Length>AdventureLimit+1){bookReadOnly=true;return;}
            foreach(var line in lines.Skip(1)){
                var entry=Adventure.Read(line);
                if(entry==null){bookReadOnly=true;continue;}
                adventures.Add(entry);
            }
        } catch(Exception ex){if(!HistoryFile.Failure(ex))throw;bookReadOnly=true;}
    }

    void SaveAdventures() {
        if(bookReadOnly || preview)return;
        string tmp=BookFile+"."+Guid.NewGuid().ToString("N")+".part";
        try {
            CheckRecoveryPath(BookFile);
            if(!At(loadedBookPath,BookFile))throw new IOException();
            var data=Encoding.UTF8.GetBytes(BookHeader+Environment.NewLine+
                String.Concat(adventures.Select(entry=>entry.Pack()+Environment.NewLine)));
            using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                file.Write(data,0,data.Length);
            if(File.Exists(BookFile))File.Replace(tmp,BookFile,null);
            else File.Move(tmp,BookFile);
            loadedBookBytes=data;
            bookUnsaved=false;
        } catch(IOException){bookUnsaved=true;} catch(UnauthorizedAccessException){bookUnsaved=true;}
        finally {
            try{File.Delete(tmp);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    bool CanClearHistory {
        get {return !preview && !working && proc==null && trackedGame==null && currentAdventure==null &&
            !adventureClock.IsRunning && bookLoaded && !bookReadOnly && !bookUnsaved &&
            adventures.Count>0 && loadedBookBytes!=null;}
    }
    bool ClearHistory() {
        if(!CanClearHistory)return false;
        try {
            string folder=LocalPath(Root,true);
            if(!At(loadedBookPath,BookFile) || !At(Path.GetDirectoryName(BookFile),folder) || !HasInstall(folder))return false;
            HistoryFile.Read(loadedBookBytes);
        } catch(Exception ex){if(!HistoryFile.Failure(ex))throw;return false;}
        analyzing=null; // A late frame report must not bring a cleared entry back.
        adventures.Clear();
        loadedBookBytes=null;
        if(hubHistory!=null)hubHistory.Text="История приключений";
        return true;
    }

    void AdventureStart(string mode) {
        if(preview || currentAdventure!=null)return;
        if(mode!="offline" && mode!="host" && mode!="join" && mode!="web-host" && mode!="web-join")return;
        analyzing=null; // An earlier report may no longer own the files on disk.
        currentAdventure=new Adventure{Utc=DateTime.UtcNow.Ticks,Mode=mode=="offline"?0:1,Tag=LocalReleaseTag};
        chapterSince=-1;
        adventureClock.Restart();
    }
    void AdventureNetworkReady() {
        if(currentAdventure!=null && currentAdventure.Mode==1){
            currentAdventure.Mode=2;
            if(chapterSince>=0)chapterSince=adventureClock.ElapsedMilliseconds;
        }
    }
    void AdventureChapter(int chapter) {
        // A return to the menu (zero) must not erase the last confirmed chapter.
        if(currentAdventure==null)return;
        if(chapter<=0 || chapter>12){chapterSince=-1;return;}
        if(currentAdventure.Chapter!=chapter || chapterSince<0)chapterSince=adventureClock.ElapsedMilliseconds;
        currentAdventure.Chapter=chapter;
    }
    void AdventureFinish() {
        var ended=currentAdventure;
        if(ended==null)return;
        currentAdventure=null;
        adventureClock.Stop();
        ended.Seconds=(int)adventureClock.Elapsed.TotalSeconds;
        ended.LastMinuteInChapter=chapterSince>=0 && adventureClock.ElapsedMilliseconds-chapterSince>=60000;
        ReadAdventures();
        adventures.Insert(0,ended);
        if(adventures.Count>AdventureLimit)adventures.RemoveAt(AdventureLimit);
        SaveAdventures(); // Keep the session even if the player immediately closes Witchware.
        if(IsDisposed || Disposing || !IsHandleCreated)return;
        analyzing=ended;
        string game=Game;
        Task.Run(delegate {
            var frames=FrameReport.Measure(game,ended.Utc);
            try {BeginInvoke((Action)delegate{ShowFrameReport(ended,frames);});}
            catch(InvalidOperationException){} // the launcher has already closed
        });
    }
    void ShowFrameReport(Adventure ended,FrameReport frames) {
        if(IsDisposed || Disposing || analyzing!=ended || !adventures.Contains(ended))return;
        analyzing=null;
        ended.Frames=frames;
        SaveAdventures();
        if(openBook!=null && !openBook.IsDisposed)openBook.ShowSelection();
        if(action=="offline" || action=="host" || action=="join" || action=="web-host" || action=="web-join"){
            Line(frames.Summary());
            Line(frames.Advice());
        }
    }

    static string AdventureTime(long seconds) {
        if(seconds<60)return seconds+" с";
        if(seconds<3600)return seconds/60+" мин";
        return seconds/3600+" ч"+(seconds/60%60==0?"":" "+(seconds/60%60)+" мин");
    }
    string ChapterText(int n) {
        string[] fields;
        if(n==0)return "Глава не определена";
        if(activities.TryGetValue("offline:"+n,out fields) && fields.Length>=6){
            const string prefix="Orbitals · ";
            return fields[5].StartsWith(prefix,StringComparison.Ordinal)?fields[5].Substring(prefix.Length):fields[5];
        }
        return n==12?"Тусовка":"Глава "+n;
    }
    string AdventureSummary() {
        ReadAdventures();
        if(adventures.Count==0)return "История появится после игры";
        var last=adventures.FirstOrDefault(e=>e.Chapter>0);
        string text=last==null?"В игре":ChapterText(last.Chapter);
        if(text.Length>25)text="Глава "+last.Chapter;
        return text+"   ·   "+AdventureTime(adventures.Sum(e=>(long)e.Seconds));
    }

    sealed class FrameReport {
        // Source 1 is the game's frame stream. Source 2 is a coarser estimate
        // from complete groups of 300 presents. Rates are stored in thousandths.
        internal int Source,Span,Average,Low,Stalls,Profile;
        internal bool Minimized,SteadySize;
        internal string Geometry; // Source, viewport and window from one Vulkan present.
        internal string FrameSize {get{return Geometry.Split(' ')[0];}}
        int lastFrame;
        static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        static readonly Regex Block=new Regex(@"^\[\s*([0-9.]+)\]\s+\[nvn\] frame pacing up to frame ([0-9]+): ([0-9.]+) presents/s;");
        const string Pair=@"[1-9][0-9]{0,4}x[1-9][0-9]{0,4}";
        static readonly Regex SizeLine=new Regex(@"^\[\s*([0-9.]+)\]\s+\[vk\] present geometry: source ("+Pair+
            "), viewport ("+Pair+"), window ("+Pair+@")(?: \(stretched\))?\s*$");
        internal static bool ValidGeometry(string value){
            return Regex.IsMatch(value,@"\A"+Pair+" "+Pair+" "+Pair+@"\z");
        }

        // The size is logged only when it changes. On a long playthrough it can
        // be many megabytes before the last minute of frame timings.
        static string CompactLog(StreamReader reader) {
            string profile=null,geometry=null,minimized=null,line;
            var blocks=new Queue<string>();
            while((line=reader.ReadLine())!=null){
                if(line.Contains("PC profile "))profile=line;
                else if(line.Contains("present geometry: source "))geometry=line;
                else if(line.Contains("minimized, presents dropped") || line.Contains("present: presenting again at present "))minimized=line;
                else if(line.Contains("frame pacing up to frame ")){
                    blocks.Enqueue(line);
                    if(blocks.Count>201)blocks.Dequeue(); // max 1,000 FPS, 300 presents per block
                }
            }
            return profile+"\n"+geometry+"\n"+minimized+"\n"+String.Join("\n",blocks);
        }

        static string ReadRecent(string path,long start,bool csv) {
            try {
                CheckRecoveryPath(path);
                var info=new FileInfo(path);
                if(!info.Exists || info.LastWriteTimeUtc.Ticks<start || info.Length==0)return "";
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(file,Encoding.UTF8)){
                    const int cap=1024*1024;
                    if(!csv && file.Length>cap && file.Length<=32L*cap)return CompactLog(reader);
                    string prefix="";
                    if(file.Length>cap) {
                        // A profile is logged at startup. The final minute is at the other end.
                        var head=new char[4096];
                        prefix=new string(head,0,reader.ReadBlock(head,0,head.Length));
                        if(csv) {
                            int end=prefix.IndexOf('\n');
                            if(end<0)return "";
                            prefix=prefix.Substring(0,end);
                        }
                        reader.DiscardBufferedData();
                        file.Seek(-cap,SeekOrigin.End);
                        reader.ReadLine();
                        prefix+="\n";
                    }
                    return prefix+reader.ReadToEnd();
                }
            } catch(IOException){return "";} catch(UnauthorizedAccessException){return "";}
        }

        static bool Number(string field,out double value) {
            return Double.TryParse(field,NumberStyles.AllowDecimalPoint,Inv,out value) && value>=0 && value<1e12;
        }
        bool FromFrames(string text) {
            // Same trailing window and slowest 1% definition as fps.py.
            string[] lines=text.TrimEnd('\r','\n').Split('\n');
            string[] header=lines[0].TrimEnd('\r').Split(',');
            int ms=Array.IndexOf(header,"ms"),seq=Array.IndexOf(header,"n");
            if(ms<0 || seq<0)return false;
            long end=-1,previous=0;
            int next=0;
            var times=new List<long>();
            for(int i=lines.Length-1;i>0;i--){
                var row=lines[i].TrimEnd('\r').Split(',');
                if(row.Length<header.Length && i==lines.Length-1)continue;
                double raw;
                int n;
                if(row.Length!=header.Length || !Number(row[ms],out raw) ||
                   !Int32.TryParse(row[seq],NumberStyles.None,Inv,out n))return false;
                long t=(long)Math.Round(raw*1000);
                if(end<0){end=t;lastFrame=n;}
                else {
                    if(end-t>60000000)break;
                    if(t>previous || n!=next-1)return false;
                    times.Add(previous-t);
                }
                previous=t;
                next=n;
            }
            long span=end-previous;
            if(times.Count<2 || span<1000000 || times.Count*1000000L>span*1000)return false;
            times.Sort();
            int count=(times.Count+99)/100;
            long tail=0;
            for(int i=times.Count-count;i<times.Count;i++)tail+=times[i];
            Source=1;
            Span=(int)(span/1000);
            Average=(int)Math.Round(times.Count*1e9/span);
            Low=(int)Math.Round(count*1e9/tail);
            Stalls=times.Count(x=>x>=50000);
            return true;
        }
        void FromLog(string text,bool estimate) {
            Profile=text.Contains("PC profile smooth, TV size ")?1:text.Contains("PC profile light, TV size ")?2:0;
            // ReadRecent can omit the minimize line but retain the matching restore.
            Minimized=text.Contains("minimized, presents dropped") ||
                      text.Contains("present: presenting again at present ");
            var lines=text.Split('\n');
            double sizeSince=-1;
            for(int i=lines.Length-1;i>=0;i--){
                if(!lines[i].Contains("present geometry: source "))continue;
                var match=SizeLine.Match(lines[i]);
                double stamp;
                if(match.Success && Number(match.Groups[1].Value,out stamp)){
                    Geometry=match.Groups[2].Value+" "+match.Groups[3].Value+" "+match.Groups[4].Value;
                    sizeSince=stamp;
                }
                break;
            }
            int count=0;
            double elapsed=0,stop=-1;
            for(int i=lines.Length-1;i>=0;i--){
                if(!lines[i].Contains("frame pacing up to frame "))continue;
                var match=Block.Match(lines[i]);
                double stamp,rate;
                if(!match.Success || !Number(match.Groups[1].Value,out stamp) ||
                   !Number(match.Groups[3].Value,out rate) || rate<=0 || rate>1000)continue;
                if(!estimate){
                    // Conservative alignment with fps.py. Never use a stale log
                    // or a size changed inside the measured minute as a baseline.
                    int frame;
                    if(!Int32.TryParse(match.Groups[2].Value,NumberStyles.None,Inv,out frame) ||
                        lastFrame-frame < -60 || lastFrame-frame>=360){Geometry=null;Profile=0;return;}
                    SteadySize=sizeSince>=0 && stamp-sizeSince>=60;
                    return;
                }
                if(stop<0)stop=stamp;
                if(stamp-299/rate<stop-60 || elapsed+299/rate>60)break;
                count++;
                elapsed+=299/rate;
            }
            if(count==0)return;
            Source=2;
            Average=(int)Math.Round(count*299000/elapsed);
            Span=(int)Math.Round(elapsed*1000);
        }
        internal static FrameReport Measure(string game,long start) {
            var result=new FrameReport();
            bool exact=result.FromFrames(ReadRecent(Path.Combine(game,"frames.csv"),start,true));
            result.FromLog(ReadRecent(Path.Combine(game,"Orbitals.log"),start,false),!exact);
            return result;
        }
        internal static string Rate(int value){return (value/1000.0).ToString("0.0");}
        internal string Summary() {
            if(Source==0)return "Для оценки FPS не хватило кадров этого сеанса.";
            string summary=(Source==1?"Последние ":"По журналу за ")+Math.Round(Span/1000.0)+" с   ·   "+
                (Source==2?"≈ ":"")+Rate(Average)+" FPS";
            return Source==1?summary+"   ·   1% low "+Rate(Low)+" FPS":summary;
        }
        internal string Advice() {
            if(Minimized)return "Игра сворачивалась. Повторите замер с открытым окном.";
            if(Source==0 || Span<15000)return "Для оценки плавности поиграйте минуту без пауз и выйдите из игры на уровне.";
            if(Average<55000) {
                if(Profile==1)return "Попробуйте профиль «Слабый ПК» и сравните тот же участок в 1080p.";
                if(Profile==2)return "Уже выбран профиль 1080p. Закройте запись экрана и другие тяжёлые программы, если они работают.";
                return "Повторите тот же участок в 1080p. Сравните результаты в истории.";
            }
            if(Source==2)return "По журналу видно только среднее значение. Оценить рывки по нему нельзя.";
            // A single 50 ms interval can be hidden even in the slowest 1% average.
            if(Stalls>0)return "Были кадры от 50 мс. Повторите участок без загрузок и сравните 1% low.";
            if(Low<55000)return "Возможны рывки. Сравните 1% low на том же участке без пауз и загрузок.";
            if(Average<59000)return "Если заметны рывки, сравните тот же участок в другом профиле.";
            if(Low<59000)return "Среднее может скрывать просадки. Сравните 1% low в движении.";
            return "На этом отрезке средняя частота и 1% low не ниже 59 FPS.";
        }
    }

    void ShowAdventures() {
        if(working || openBook!=null)return;
        ReadAdventures();
        using(var book=new AdventureBook(this)) {
            openBook=book;
            try {book.ShowDialog(this);}
            finally {openBook=null;}
        }
    }

    // Keep the action row on the same baseline in the secondary windows.
    static Panel DialogBar(Form dialog) {
        var bar=new Panel {Bounds=new Rectangle(1,dialog.ClientSize.Height-65,dialog.ClientSize.Width-2,64),
                           BackColor=Footer};
        dialog.Controls.Add(bar);
        return bar;
    }
    Key DialogClose(Form dialog,string description,Action close) {
        var x=Btn(dialog,"",dialog.ClientSize.Width-54,12,42,36,Ink,close,"exit");
        x.Caption=true;
        x.TabStop=false;
        x.AccessibleName=description;
        return x;
    }

    sealed class AdventureBook : Form {
        readonly OrbitalsPC app;
        readonly ListBox rows;
        readonly Label chapter,info,setup,metrics,comparison,note,privacy,total,count,online;
        readonly Panel detail,empty,question;
        readonly Key done,clear,keep,remove;
        bool asking;
        internal AdventureBook(OrbitalsPC owner) {
            app=owner;
            Text="Orbitals  ·  История приключений";
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            DoubleBuffered=true;
            ClientSize=new Size(810,574);
            BackColor=Ink;
            app.TextAt(this,"История приключений",27,15,630,42,26,Pale,true);
            app.DialogClose(this,"Закрыть историю",Close);
            var entries=app.adventures;
            total=Counter(28,"Время в игре",Gold);
            count=Counter(284,"Сеансов",Lilac);
            online=Counter(540,"С напарником по сети",Blush);
            rows=new ListBox {Bounds=new Rectangle(28,159,248,332),BackColor=Footer,ForeColor=Pale,
                DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=55,BorderStyle=BorderStyle.None,
                IntegralHeight=false,AccessibleName="Сеансы по дате",Font=new Font("Segoe UI",15,GraphicsUnit.Pixel)};
            rows.DrawItem+=DrawRow;
            Controls.Add(rows);
            detail=new Panel{Bounds=new Rectangle(288,159,494,332),BackColor=Footer};
            Controls.Add(detail);
            info=app.TextAt(detail,"",19,11,458,24,15,Muted);
            chapter=app.TextAt(detail,"",18,36,458,54,20,Pale,true);
            setup=app.TextAt(detail,"",19,91,458,22,14,Lilac);
            metrics=app.TextAt(detail,"",19,118,458,47,16,Gold,true);
            comparison=app.TextAt(detail,"",19,171,458,42,14,Ice);
            note=app.TextAt(detail,"",19,222,456,74,16,Pale);
            app.TextAt(detail,"В замер могут попасть меню, паузы и загрузки.",19,300,451,24,14,Muted);
            var bar=DialogBar(this);
            privacy=app.TextAt(bar,"",27,10,434,44,14,Muted);
            privacy.TextAlign=ContentAlignment.MiddleLeft;
            clear=app.Btn(bar,"Очистить",474,11,162,42,H(0x482039),AskClear);
            clear.AccessibleName="Очистить историю сеансов";
            done=app.Btn(bar,"Готово",648,11,132,42,Ice,Close);

            empty=new Panel{Bounds=new Rectangle(28,159,754,332),BackColor=Footer};
            Controls.Add(empty);
            app.TextAt(empty,"История пуста",18,108,718,40,23,Pale,true).TextAlign=ContentAlignment.MiddleCenter;
            app.TextAt(empty,"После игры здесь появятся время сеанса,\nпоследняя глава и статистика FPS.",
                18,154,718,55,16,Muted).TextAlign=ContentAlignment.MiddleCenter;
            question=new Panel{Bounds=empty.Bounds,BackColor=Footer,Visible=false};
            Controls.Add(question);
            app.TextAt(question,"Очистить историю сеансов?",68,38,620,48,23,Pale,true);
            app.TextAt(question,"Все записи исчезнут. Счётчики сеансов и времени в игре\nобнулятся. Отменить очистку нельзя.",
                69,99,625,64,17,Pale);
            app.TextAt(question,"Сохранения, настройки и журналы игры останутся на месте.",
                69,171,625,46,16,Gold,true);
            keep=app.Btn(question,"Отмена",69,238,299,49,Ice,CancelClear);
            remove=app.Btn(question,"Очистить историю",384,238,300,49,H(0x482039),ConfirmClear);
            foreach(var entry in entries)rows.Items.Add(entry.DateText+"  "+entry.ModeText);
            rows.SelectedIndexChanged+=delegate{ShowSelection();};
            if(entries.Count>0)rows.SelectedIndex=0;
            RefreshBook();
        }
        Label Counter(int x,string label,Color color) {
            var panel=new Panel{Bounds=new Rectangle(x,65,242,80),BackColor=PanelColor};
            Controls.Add(panel);
            app.TextAt(panel,label,14,8,219,24,15,Muted);
            return app.TextAt(panel,"",13,31,220,43,24,color,true);
        }
        void RefreshBook() {
            var entries=app.adventures;
            total.Text=AdventureTime(entries.Sum(e=>(long)e.Seconds));
            count.Text=entries.Count.ToString();
            online.Text=entries.Count(e=>e.Mode==2).ToString();
            asking=false;
            question.Visible=false;
            rows.Visible=detail.Visible=entries.Count>0;
            empty.Visible=entries.Count==0;
            clear.Visible=done.Visible=true;
            clear.Enabled=app.CanClearHistory;
            CancelButton=done;
            AcceptButton=null;
            ShowSelection();
        }
        void AskClear() {
            if(asking || !app.CanClearHistory)return;
            asking=true;
            rows.Visible=detail.Visible=clear.Visible=done.Visible=false;
            CancelButton=null;
            question.Visible=true;
            question.BringToFront();
            AcceptButton=keep;
            ActiveControl=keep;
            keep.Select();
        }
        void CancelClear() {
            RefreshBook();
            done.Select();
        }
        void ConfirmClear() {
            if(!asking)return;
            bool ok=app.ClearHistory();
            if(ok)rows.Items.Clear();
            CancelClear();
            privacy.Text=ok?"История очищена. Сохранения на месте.":
                "Не удалось очистить историю. Закройте игру и проверьте доступ к файлу.";
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
            if(asking && keyData==Keys.Escape){CancelClear();return true;}
            return base.ProcessCmdKey(ref msg,keyData);
        }
        void DrawRow(object sender,DrawItemEventArgs e) {
            if(e.Index<0 || e.Index>=app.adventures.Count)return;
            var entry=app.adventures[e.Index];
            bool active=(e.State&DrawItemState.Selected)!=0;
            var b=e.Bounds;
            Fill(e.Graphics,active?PanelColor:Footer,b.X,b.Y,b.Width,b.Height);
            if(active)Fill(e.Graphics,Ice,b.X,b.Y+2,3,b.Height-4);
            TextRenderer.DrawText(e.Graphics,entry.DateText,rows.Font,new Rectangle(13,b.Y+3,b.Width-18,24),active?Blush:Pale,Mid);
            TextRenderer.DrawText(e.Graphics,entry.ModeText+"  ·  "+AdventureTime(entry.Seconds),rows.Font,
                new Rectangle(13,b.Y+26,b.Width-18,24),Muted,Mid);
            Fill(e.Graphics,Edge,b.X+12,b.Bottom-1,b.Width-23,1);
        }
        internal void ShowSelection() {
            setup.Text=metrics.Text=comparison.Text="";
            privacy.Text=app.bookReadOnly || app.bookUnsaved?
                "История недоступна для записи. Сохранения игры хранятся отдельно.":
                "Только на этом ПК  ·  до "+AdventureLimit+" сеансов\nБез имён, адресов и кодов";
            if(rows.SelectedIndex<0 || rows.SelectedIndex>=app.adventures.Count) {
                info.Text="Orbitals";
                chapter.Text="История появится после игры";
                note.Text="После выхода из игры здесь появятся время сеанса, последняя известная глава и оценка плавности.";
                return;
            }
            var entry=app.adventures[rows.SelectedIndex];
            var report=entry.Frames;
            info.Text=entry.DateText+"   ·   "+entry.ModeText+"   ·   "+AdventureTime(entry.Seconds);
            chapter.Text=app.ChapterText(entry.Chapter);
            setup.Text=entry.Setup();
            if(app.analyzing==entry){
                metrics.Text="Проверяю последние кадры…";
                note.Text="";
                return;
            }
            metrics.Text=report.Summary();
            if(report.Source==1)metrics.Text+="\nКадров от 50 мс  ·  "+report.Stalls;
            comparison.Text=entry.Comparison(app.adventures);
            note.Text=report.Advice();
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            using(var p=new Pen(Edge))e.Graphics.DrawRectangle(p,0,0,Width-1,Height-1);
        }
    }
}
