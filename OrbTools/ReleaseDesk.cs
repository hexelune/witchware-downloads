// Hex3lune's WitchWare. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    const string LocalReleaseTag = "v0.1.0-beta.24";
    Release latestRelease;

    // Both prereleases and stable releases are visible on this endpoint.
    // No browser, account, API token, machine ID or local paths are involved.
    internal sealed partial class Release {
        const string Api = "https://api.github.com/repos/hexelune/witchware-downloads/releases?per_page=30";
        const string Assets = "https://github.com/hexelune/witchware-downloads/releases/download/";
        const string FileName = "Witchware.exe";
        internal const string DirectoryName = "Witchware_updates";
        internal const string Instructions = "После успешного запуска временная копия удалится. Если обновление сорвалось, закройте лаунчер и верните Witchware.exe из подпапки previous на место лаунчера.";
        static string GuideTail(string instructions) {
            return instructions+"\r\nПапки OrbTools и Liftoff-Dev оставьте на месте.\r\n";
        }
        const string LegacyInstructions = "Лаунчер перезапускается автоматически. Для ручного отката закройте его и верните Witchware.exe из подпапки previous на место лаунчера.";
        const string Consent = "Check public Witchware release metadata on startup";
        const string Setting = "check-on-start.txt";
        const int MaxExe = 256*1024*1024, MaxJson = 2*1024*1024;
        const string Number = @"(0|[1-9][0-9]{0,4})";
        static readonly Regex TagPattern = new Regex(@"\Av"+Number+@"\."+Number+@"\."+Number+@"(?:-beta\.([1-9][0-9]{0,4}))?\z");
        sealed class NoTypes : JavaScriptTypeResolver {
            public override Type ResolveType(string id) { throw new InvalidDataException(); }
            public override string ResolveTypeId(Type type) { throw new NotSupportedException(); }
        }
        sealed class Entry {
            public string tag_name { get; set; }
            public bool? draft { get; set; }
            public Asset[] assets { get; set; }
        }
        sealed class Asset {
            public string name { get; set; }
            public string state { get; set; }
            public long size { get; set; }
            public string digest { get; set; }
            public string browser_download_url { get; set; }
        }
        Asset exe, sums;
        string digest;
        internal string Tag { get; private set; }
        internal bool Newer { get {return Order(Tag)>Order(LocalReleaseTag);} }
        internal bool Downloadable { get {return Newer && exe!=null && (digest!=null || sums!=null);} }
        internal string Size { get {return exe==null ? "" : (exe.size/1048576.0).ToString("0.#")+" МБ";} }
        internal delegate void Fetch(string url, long limit, Stream output, CancellationToken stop, Action<int> report);

        static Version Order(string tag) {
            var m=TagPattern.Match(tag??"");
            if(!m.Success)return null;
            return new Version(Int32.Parse(m.Groups[1].Value),Int32.Parse(m.Groups[2].Value),
                Int32.Parse(m.Groups[3].Value),m.Groups[4].Success ? Int32.Parse(m.Groups[4].Value) : Int32.MaxValue);
        }
        static Asset Find(Entry release,string name,long limit) {
            var found=(release.assets??new Asset[0]).Where(a=>a!=null && a.name==name).ToArray();
            if(found.Length!=1)return null;
            var asset=found[0];
            return asset.state=="uploaded" && asset.size>0 && asset.size<=limit &&
                asset.browser_download_url==Assets+release.tag_name+"/"+name ? asset : null;
        }
        static string Read(Fetch fetch,string url,int limit,CancellationToken stop) {
            using(var data=new MemoryStream()) {
                fetch(url,limit,data,stop,null);
                if(data.Length>limit)throw new InvalidDataException();
                return new UTF8Encoding(false,true).GetString(data.ToArray()).TrimStart('\ufeff');
            }
        }
        internal static Release Check(Fetch fetch,CancellationToken stop) {
            var json=new JavaScriptSerializer(new NoTypes()){MaxJsonLength=MaxJson,RecursionLimit=20};
            var records=json.Deserialize<Entry[]>(Read(fetch,Api,MaxJson,stop));
            if(records==null)throw new InvalidDataException();
            var entry=records.Where(x=>x!=null && x.draft==false && Order(x.tag_name)!=null)
                .OrderByDescending(x=>Order(x.tag_name)).FirstOrDefault();
            if(entry==null)throw new InvalidDataException("Нет опубликованных выпусков WitchWare.");
            var r=new Release{Tag=entry.tag_name,exe=Find(entry,FileName,MaxExe)};
            if(r.exe!=null) {
                var hash=r.exe.digest;
                if(String.IsNullOrEmpty(hash))
                    r.sums=Find(entry,"SHA256SUMS.txt",65536)??Find(entry,"SHA256SUMS",65536);
                else if(Regex.IsMatch(hash,@"\Asha256:[0-9a-fA-F]{64}\z"))
                    r.digest=hash.Substring(7).ToLowerInvariant();
            }
            return r;
        }

        internal static bool AssetRedirect(Uri u) {
            return u!=null && u.IsAbsoluteUri && u.Scheme=="https" && u.IsDefaultPort &&
                u.UserInfo.Length==0 && u.Fragment.Length==0 &&
                (u.Host=="release-assets.githubusercontent.com" || u.Host=="objects.githubusercontent.com" ||
                 u.Host=="github-releases.githubusercontent.com");
        }
        internal static void GitHub(string url,long limit,Stream output,CancellationToken stop,Action<int> report) {
            GitHubRequest(url,limit,output,stop,report,-1,0);
        }
        static void GitHubRequest(string url,long limit,Stream output,CancellationToken stop,Action<int> report,long offset,long fileSize) {
            // Only exact canonical asset URLs from Find() may follow GitHub's HTTPS storage redirects.
            if(url!=Api && !url.StartsWith(Assets,StringComparison.Ordinal))throw new InvalidDataException();
            var uri=new Uri(url);
            // Legacy .NET Framework executables sometimes default to TLS 1.0.
            // Leave OS defaults and more recent protocol selections alone.
            if((int)ServicePointManager.SecurityProtocol>0 &&
               (int)ServicePointManager.SecurityProtocol<(int)SecurityProtocolType.Tls12)
                ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            for(int hop=0;hop<4;hop++) {
                stop.ThrowIfCancellationRequested();
                var req=(HttpWebRequest)WebRequest.Create(uri);
                req.UserAgent="Witchware/"+LocalReleaseTag;
                req.Accept=url==Api?"application/vnd.github+json":"application/octet-stream";
                req.AllowAutoRedirect=false;
                if(offset>=0)req.AddRange(offset,offset+limit-1);
                req.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                req.Timeout=15000;
                req.ReadWriteTimeout=20000;
                using(stop.Register(req.Abort))
                using(var reply=(HttpWebResponse)req.GetResponse()) {
                    if((int)reply.StatusCode>=300 && (int)reply.StatusCode<400) {
                        if(url==Api || !Uri.TryCreate(reply.Headers["Location"],UriKind.Absolute,out uri) ||
                           !AssetRedirect(uri))throw new InvalidDataException();
                        continue;
                    }
                    if(offset>=0) {
                        var range=String.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "bytes {0}-{1}/{2}",offset,offset+limit-1,fileSize);
                        if(reply.StatusCode!=HttpStatusCode.PartialContent || reply.ContentLength!=limit ||
                           reply.Headers["Content-Range"]!=range)throw new InvalidDataException();
                    } else if(reply.StatusCode!=HttpStatusCode.OK || reply.ContentLength>limit)throw new InvalidDataException();
                    using(var body=reply.GetResponseStream()) {
                        byte[] buffer=new byte[65536];
                        long total=0;
                        int n,last=-1;
                        while((n=body.Read(buffer,0,buffer.Length))>0) {
                            stop.ThrowIfCancellationRequested();
                            if((total+=n)>limit)throw new InvalidDataException();
                            output.Write(buffer,0,n);
                            int percent=(int)(total*100/limit);
                            if(report!=null && percent!=last)report(last=percent);
                        }
                        if(reply.ContentLength>=0 && total!=reply.ContentLength)throw new InvalidDataException();
                    }
                    return;
                }
            }
            throw new InvalidDataException();
        }

        internal static bool SafeFolder(string path) {
            return Directory.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
        }
        static string Folder(string root) {
            if(!SafeTree(root))throw new IOException();
            var dir=Path.Combine(root,DirectoryName);
            Directory.CreateDirectory(dir);
            if(!SafeFolder(dir))throw new IOException();
            return dir;
        }
        // Keep consent with the user's library, independent of temporary update files.
        const string Preference="CheckForUpdates";
        static readonly object PreferenceLock=new object();
        static bool LegacyConsent(string dir) {
            var path=Path.Combine(dir,Setting);
            return SafeTree(dir) && File.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0 &&
                   new FileInfo(path).Length==Consent.Length && File.ReadAllText(path,Encoding.ASCII)==Consent;
        }
        internal static bool OptedIn(string root) {
            lock(PreferenceLock) {
                var value=Stored("",Preference);
                if(value!="")return value=="1";
                try {return LegacyConsent(Path.Combine(root,DirectoryName));}
                catch {return false;}
            }
        }
        internal static void OptIn(string root,bool enabled) {
            lock(PreferenceLock) {
                Store("",Preference,enabled?"1":"0");
                MigrateConsent(Path.Combine(root,DirectoryName));
            }
        }
        static void MigrateConsent(string dir) {
            lock(PreferenceLock) {
                try {
                    if(!LegacyConsent(dir))return;
                    string contents;
                    using(var flag=OpenReceipt(Path.Combine(dir,Setting),out contents)) {
                        if(contents!=Consent)return;
                        if(Stored("",Preference)=="")Store("",Preference,"1");
                        if(Stored("",Preference)!="")RemoveVerified(flag);
                    }
                    DropEmpty(dir);
                } catch { /* Leave the legacy flag in place if migration fails. */ }
            }
        }
        static void DropEmpty(string path) {
            try {if(SafeTree(path))Directory.Delete(path,false);}
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        static string Fingerprint(Stream data) {
            data.Position=0;
            if(data.ReadByte()!='M' || data.ReadByte()!='Z')throw new InvalidDataException();
            data.Position=0;
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();
        }
        string Expected(Fetch fetch,CancellationToken stop) {
            if(digest!=null)return digest;
            var text=Read(fetch,sums.browser_download_url,(int)sums.size,stop);
            var lines=Regex.Matches(text,@"(?m)^([a-fA-F0-9]{64})[ \t]+\*?Witchware\.exe[ \t]*\r?$");
            if(lines.Count!=1)throw new InvalidDataException();
            return lines[0].Groups[1].Value.ToLowerInvariant();
        }
        internal string Stage(string root,string current,Fetch fetch,CancellationToken stop,Action<int> report) {
            if(!Downloadable)throw new InvalidOperationException();
            stop.ThrowIfCancellationRequested();
            var expected=Expected(fetch,stop);
            string dir=Folder(root),id=Guid.NewGuid().ToString("N");
            string pending=Path.Combine(dir,".pending-"+id),dest=Path.Combine(dir,Tag+"-"+id.Substring(0,8));
            string fresh=Path.Combine(pending,"new.part"),old=Path.Combine(pending,"old.part");
            bool createdFresh=false,createdOld=false,movedOld=false,movedFresh=false;
            bool createdSums=false,createdGuide=false,createdPending=false;
            var previous=Path.Combine(pending,"previous");
            try {
                if(Directory.Exists(pending))throw new IOException();
                Directory.CreateDirectory(pending);
                if(!SafeTree(pending))throw new IOException();
                createdPending=true;
                using(var f=new FileStream(fresh,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)) {
                    createdFresh=true;
                    FetchLauncher(fetch,f,expected,stop,report);
                    f.Flush(true);
                    if(f.Length!=exe.size || Fingerprint(f)!=expected)throw new InvalidDataException();
                }
                stop.ThrowIfCancellationRequested();
                string before;
                using(var source=File.OpenRead(current))
                using(var copy=new FileStream(old,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)) {
                    createdOld=true;
                    before=Fingerprint(source);
                    source.Position=0;
                    source.CopyTo(copy);
                    copy.Flush(true);
                    if(copy.Length!=source.Length || Fingerprint(copy)!=before)throw new InvalidDataException();
                }
                stop.ThrowIfCancellationRequested();
                Directory.CreateDirectory(previous);
                if(!SafeFolder(previous))throw new IOException();
                using(var receipt=new FileStream(Path.Combine(pending,"SHA256SUMS.txt"),FileMode.CreateNew))
                using(var writer=new StreamWriter(receipt,Encoding.ASCII)) {
                    createdSums=true;
                    writer.WriteLine(expected+"  "+FileName);
                    writer.WriteLine(before+"  previous/"+FileName);
                }
                using(var guide=new FileStream(Path.Combine(pending,"README-RU.txt"),FileMode.CreateNew))
                using(var writer=new StreamWriter(guide,Encoding.UTF8)) {
                    createdGuide=true;
                    writer.WriteLine("WitchWare "+Tag+"  ·  предыдущая версия "+LocalReleaseTag);
                    writer.Write(GuideTail(Instructions));
                }
                File.Move(old,Path.Combine(previous,FileName));
                movedOld=true;
                File.Move(fresh,Path.Combine(pending,FileName));
                movedFresh=true;
                Directory.Move(pending,dest);
                stagedPath=dest;
                stagedHash=expected;
                originalHash=before;
                return dest;
            } finally {
                // Never overwrite or remove another download, a user's file or the live launcher.
                try {
                    if(stagedPath!=dest && createdPending && SafeTree(pending)) {
                        if(createdFresh)File.Delete(movedFresh?Path.Combine(pending,FileName):fresh);
                        if(createdOld && !movedOld)File.Delete(old);
                        if(movedOld && SafeFolder(previous))File.Delete(Path.Combine(previous,FileName));
                        if(createdSums)File.Delete(Path.Combine(pending,"SHA256SUMS.txt"));
                        if(createdGuide)File.Delete(Path.Combine(pending,"README-RU.txt"));
                        DropEmpty(previous);
                        DropEmpty(pending);
                    }
                } catch(IOException){} catch(UnauthorizedAccessException){}
                if(stagedPath!=dest)DropEmpty(dir);
            }
        }
    }

    async void CheckReleaseOnStart(Action<string> available=null) {
        if(preview || working || !Release.OptedIn(LauncherDirectory))return;
        try {
            var info=await Task.Run(()=>Release.Check(Release.GitHub,CancellationToken.None));
            if(IsDisposed || !Release.OptedIn(LauncherDirectory))return;
            latestRelease=info;
            if(info.Newer && available!=null)available(info.Tag);
        } catch { /* Optional metadata refresh. Manual checks give a visible error. */ }
    }
    void ShowReleaseDesk() {
        if(working || preview)return;
        using(var pane=new ReleaseWindow(this)) {
            pane.ShowDialog(this);
            if(pane.RestartRequested)Close();
        }
    }

    sealed class ReleaseWindow : Form {
        readonly OrbitalsPC app;
        readonly Label result, instructions;
        readonly TransferMeter progress;
        readonly Key check,download,folder,close;
        CancellationTokenSource active;
        Release current;
        internal bool RestartRequested;
        bool preparingRestart;
        string location;
        internal ReleaseWindow(OrbitalsPC owner) {
            app=owner;
            Text="Обновления WitchWare";
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            ClientSize=new Size(604,455);
            BackColor=Ink;DoubleBuffered=true;
            app.TextAt(this,Text,24,15,505,40,25,Pale,true);
            app.DialogClose(this,"Закрыть окно обновлений",Close);
            var card=new Panel{Bounds=new Rectangle(24,62,556,66),BackColor=Footer};
            Controls.Add(card);
            app.TextAt(card,"Установлена   "+LocalReleaseTag,12,6,523,27,17,Gold,true);
            app.TextAt(card,"Источник   github.com/hexelune/witchware-downloads",12,34,523,25,15,Muted);
            result=app.TextAt(this,"",24,136,556,47,16,Blush,true);
            progress=new TransferMeter{Bounds=new Rectangle(24,186,556,8),Visible=false,AccessibleName="Загрузка WitchWare"};
            Controls.Add(progress);
            check=app.Btn(this,"Проверить версию",24,204,267,45,PanelColor,()=>Run(false));
            download=app.Btn(this,"Обновить и открыть",303,204,277,45,Ice,()=>Run(true));
            var agree=new ThemeCheck{Bounds=new Rectangle(26,259,550,34),FlatStyle=FlatStyle.Flat,
                Font=new Font("Segoe UI",15,GraphicsUnit.Pixel),ForeColor=Pale,Checked=Release.OptedIn(LauncherDirectory),
                Text="При запуске только проверять наличие обновлений"};
            Controls.Add(agree);
            agree.Click+=delegate {
                try {Release.OptIn(LauncherDirectory,agree.Checked);}
                catch {agree.Checked=Release.OptedIn(LauncherDirectory);AtelierPrompt.Ask(this,"Не удалось сохранить выбор.",Text);}
            };
            instructions=app.TextAt(this,"",26,300,550,81,15,Muted);
            location=Path.Combine(LauncherDirectory,Release.DirectoryName);
            var footer=new Panel{Bounds=new Rectangle(1,390,602,64),BackColor=Footer};
            Controls.Add(footer);
            folder=app.Btn(footer,"Папка обновлений",23,11,266,42,PanelColor,OpenFolder,"folder");
            close=app.Btn(footer,"Готово",425,11,154,42,PanelColor,Close);
            Paint+=delegate(object sender,PaintEventArgs e){
                using(var line=new Pen(Edge))e.Graphics.DrawRectangle(line,0,0,Width-1,Height-1);
            };
            CancelButton=close;
            current=app.latestRelease;
            ShowResult();
            FormClosing+=delegate(object sender,FormClosingEventArgs e) {
                if(active!=null) {
                    active.Cancel();
                    e.Cancel=e.CloseReason==CloseReason.UserClosing;
                }
            };
        }
        void OpenFolder() {
            if(Release.SafeFolder(Path.Combine(LauncherDirectory,Release.DirectoryName)) && Release.SafeFolder(location))
                app.Open(location+Path.DirectorySeparatorChar);
            else if(folder.Text=="Все выпуски")app.Open("https://github.com/hexelune/witchware-downloads/releases");
            else ShowResult();
        }
        void ShowResult() {
            check.Enabled=true;
            folder.Enabled=true;
            folder.Text=Release.SafeFolder(location)?"Папка обновлений":"Все выпуски";
            folder.AccessibleName=folder.Text;
            download.Enabled=current!=null && current.Downloadable && app.ReadyForUpdate();
            instructions.Text=app.ReadyForUpdate()
                ? "WitchWare проверит файл и перезапустится. После запуска временные файлы удалятся. При сбое лаунчер попробует вернуть прежнюю версию."
                : "Завершите установку или закройте игру перед обновлением лаунчера.";
            result.Text=current==null?"Проверьте, вышла ли новая версия.":
                !current.Newer?(current.Tag==LocalReleaseTag?"Установлена последняя версия   "+current.Tag:"На этом ПК версия новее опубликованной "+current.Tag+"."):
                current.Downloadable?"Доступна "+current.Tag+"   ·   "+current.Size:
                "Вышла "+current.Tag+". Нет подходящего файла с контрольной суммой.";
        }
        async void Run(bool save) {
            if(active!=null || (save && (current==null || !current.Downloadable || !app.ReadyForUpdate())))return;
            if(save && (!app.EnsureActivation(true,this) || !app.ReadyForUpdate()))return;
            check.Enabled=folder.Enabled=download.Enabled=false;
            close.Text="Отменить";
            result.Text=save?"Скачиваю "+current.Tag+"…":"Проверяю выпуски на GitHub…";
            progress.Value=0;
            progress.Visible=save;
            active=new CancellationTokenSource();
            var token=active.Token;
            app.BeginDeskActivity("update");
            try {
                Exception error=null;
                bool staged=false,committing=false;
                try {
                    if(!save) {
                        current=await Task.Run(()=>Release.Check(Release.GitHub,token));
                        if(IsDisposed)return;
                        app.latestRelease=current;
                        ShowResult();
                    } else {
                        IProgress<int> meter=new Progress<int>(n=>{
                            if(IsDisposed || preparingRestart || active==null || token!=active.Token)return;
                            progress.Value=n;
                            app.DeskProgress("update",n==100?"Проверка":n+"%");
                            result.Text=n==100?"Проверяю SHA-256 и резервную копию…":"Обновляю "+current.Tag+"   "+n+"%";
                        });
                        var exe=Assembly.GetExecutingAssembly().Location;
                        location=await Task.Run(()=>current.Stage(LauncherDirectory,exe,Release.GitHub,token,meter.Report));
                        staged=true;
                        token.ThrowIfCancellationRequested();
                        if(IsDisposed)throw new OperationCanceledException();
                        preparingRestart=true;
                        progress.Value=100;
                        result.Text="Файлы проверены. Перезапускаю WitchWare…";
                        app.DeskProgress("update","Перезапуск");
                        using(var launch=await Task.Run(()=>current.PrepareRestart(token))) {
                            token.ThrowIfCancellationRequested();
                            if(IsDisposed || !app.ReadyForUpdate())throw new IOException();
                            committing=true;
                            launch.Commit();
                            RestartRequested=true;
                        }
                    }
                } catch(Exception caught) {error=caught;}
                if(error==null)return;
                if(staged && !committing && (token.IsCancellationRequested || error is OperationCanceledException)) {
                    var abandoned=current;
                    if(!IsDisposed)result.Text="Отменяю обновление…";
                    await Task.Run(()=>abandoned.DiscardCancelled(LauncherDirectory,LauncherFile));
                    location=Path.Combine(LauncherDirectory,Release.DirectoryName);
                }
                if(IsDisposed)return;
                ShowResult();
                result.Text=token.IsCancellationRequested?"Операция отменена.":
                    error is WebException?"Не удалось подключиться к GitHub. Повторите позже.":
                    !save?"Не удалось проверить список выпусков.":
                    preparingRestart?"Не удалось начать перезапуск. Текущая версия сохранена. Проверьте папку обновлений.":
                    error is InvalidDataException?"Проверка файла или SHA-256 не пройдена. Обновление отклонено.":
                    "Не удалось сохранить файлы. Проверьте свободное место и права на папку.";
            } finally {
                app.EndDeskActivity("update");
                active.Dispose();active=null;
                preparingRestart=false;
                if(!IsDisposed) {
                    close.Text="Готово";progress.Visible=false;
                    if(RestartRequested)Close();
                }
            }
        }
    }
}
