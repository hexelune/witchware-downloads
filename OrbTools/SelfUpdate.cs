// Hex3lune's WitchWare. AGPL-3.0 with the terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    bool ReadyForUpdate() {
        return !working && !preparingForPlay && trackedGame==null && proc==null &&
               pendingSource==null && !preview && !IsDisposed && !Disposing;
    }

    internal sealed partial class Release {
        internal const string ApplyMode="--witchware-apply";
        internal const string RestartMode="--witchware-restarted";
        const string EventPrefix=@"Local\WitchWare.Update.";
        string stagedPath, stagedHash, originalHash;

        // Only the verified copy of this exact launcher can act as the helper.
        // No executable path, command or download URL is accepted from a command line.
        static FileStream Verified(string path,string hash,FileShare share) {
            var file=new FileInfo(path);
            if(!file.Exists || file.Length>MaxExe || (file.Attributes&FileAttributes.ReparsePoint)!=0)
                throw new InvalidDataException();
            var stream=new FileStream(path,FileMode.Open,FileAccess.Read,share);
            try {
                if(Fingerprint(stream)!=hash)throw new InvalidDataException();
                return stream;
            } catch {stream.Dispose();throw;}
        }
        static bool SafeTree(string path) {
            for(var p=new DirectoryInfo(path);p!=null;p=p.Parent)
                if(!SafeFolder(p.FullName))return false;
            return true;
        }
        static bool Same(string a,string b) {
            return String.Equals(Path.GetFullPath(a).TrimEnd('\\'),Path.GetFullPath(b).TrimEnd('\\'),
                                 StringComparison.OrdinalIgnoreCase);
        }
        static Process StartVerified(string exe,string hash,string args,bool helper) {
            using(Verified(exe,hash,FileShare.Read)) {
                var info=new ProcessStartInfo(exe,args) {
                    UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(exe),
                    RedirectStandardInput=helper,CreateNoWindow=helper
                };
                var p=Process.Start(info);
                if(p==null)throw new IOException();
                return p;
            }
        }

        // Disposing without Commit closes stdin. The helper then exits without touching the live EXE.
        internal sealed class Handoff : IDisposable {
            readonly Process child;
            internal Handoff(Process p){child=p;}
            internal void Commit() {
                if(child.HasExited)throw new IOException();
                child.StandardInput.WriteLine("commit");
                child.StandardInput.Flush();
            }
            public void Dispose(){try{child.StandardInput.Close();}catch{}child.Dispose();}
        }

        internal Handoff PrepareRestart(CancellationToken token) {
            token.ThrowIfCancellationRequested();
            string current=Assembly.GetExecutingAssembly().Location;
            if(stagedPath==null || !SafeTree(stagedPath) || !SafeTree(Path.GetDirectoryName(current)))
                throw new IOException();
            string backup=Path.Combine(stagedPath,"previous",FileName);
            if(!SafeFolder(Path.GetDirectoryName(backup)))throw new IOException();
            string ticket=Guid.NewGuid().ToString("N");
            bool created;
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,EventPrefix+ticket,out created))
            using(var parent=Process.GetCurrentProcess()) {
                if(!created || !Same(current,parent.MainModule.FileName))throw new IOException();
                var child=StartVerified(backup,originalHash,ApplyMode,true);
                var handoff=new Handoff(child);
                try {
                    // Inherited anonymous pipe, fixed fields. Nothing is evaluated by a shell.
                    child.StandardInput.WriteLine(String.Join(" ",new[]{
                        ticket,parent.Id.ToString(CultureInfo.InvariantCulture),
                        parent.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture),
                        Tag,originalHash,stagedHash}));
                    child.StandardInput.Flush();
                    var watch=Stopwatch.StartNew();
                    while(!ready.WaitOne(75)) {
                        token.ThrowIfCancellationRequested();
                        if(child.HasExited || watch.ElapsedMilliseconds>30000)throw new IOException();
                    }
                    token.ThrowIfCancellationRequested();
                    return handoff;
                } catch {handoff.Dispose();throw;}
            }
        }

        internal static bool ValidRestart(string[] args) {
            return args.Length==3 && args[0]==RestartMode && args[2]==LocalReleaseTag &&
                   Regex.IsMatch(args[1],@"\A[0-9a-f]{32}\z");
        }
        internal static bool ConfirmRestart(string[] args) {
            if(!ValidRestart(args))return false;
            try {using(var e=EventWaitHandle.OpenExisting(EventPrefix+args[1]))return e.Set();}
            catch(WaitHandleCannotBeOpenedException){return false;} catch(UnauthorizedAccessException){return false;}
        }

        // A successful ReplaceFile consumed the new EXE. A failed or pending
        // handoff still has that file and must keep its recovery copy.
        // Request DELETE access up front and keep the verified file handle until
        // deletion. A name cannot be swapped out between hashing and removal.
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)]
        static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,
                                                 uint disposition,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool SetFileInformationByHandle(SafeFileHandle file,int kind,ref byte value,uint size);
        static FileStream ForRemoval(string path,int limit) {
            const uint readDelete=0x80010000, openReparsePoint=0x00200000;
            var handle=CreateFileW(path,readDelete,(uint)FileShare.Read,IntPtr.Zero,3,openReparsePoint,IntPtr.Zero);
            try {
                if(handle.IsInvalid)throw new IOException();
                var info=new FileInfo(path);
                if(!info.Exists || info.Length>limit || (info.Attributes&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidDataException();
                return new FileStream(handle,FileAccess.Read);
            } catch {handle.Dispose();throw;}
        }
        static void RemoveVerified(FileStream file) {
            const int dispositionInfo=4;
            byte remove=1;
            if(!SetFileInformationByHandle(file.SafeFileHandle,dispositionInfo,ref remove,1))
                throw new IOException();
        }
        static FileStream OpenReceipt(string path,out string contents) {
            var stream=ForRemoval(path,2048);
            try {
                using(var r=new StreamReader(stream,new System.Text.UTF8Encoding(false,true),false,1024,true))
                    contents=r.ReadToEnd();
                return stream;
            } catch {stream.Dispose();throw;}
        }
        static bool KnownInstallation(string tag,string installed,string old,string current,ref string running) {
            if(tag==LocalReleaseTag) {
                if(running==null)using(var f=File.OpenRead(current))running=Fingerprint(f);
                return running==installed;
            }
            // Only 8 -> 9 could leave a completed, pre-cleanup automatic update.
            // Also handle a manually copied later launcher without trusting arbitrary older receipts.
            return tag=="v0.1.0-beta.9" &&
                installed=="fcc844537097431dae95994acfa0684201cdb7de9308872233c123952d84cb06" &&
                old=="231324ce44a3c7b471e4c985193be284044a581538451765b2538d6fbfb4e128";
        }
        // After cancellation, discard only this exact in-memory transaction.
        // On startup, only a completed swap (no staged EXE) is eligible.
        internal void DiscardCancelled(string root,string current) {
            try {
                if(stagedPath==null || !Same(root,ResolveRoot(Path.GetDirectoryName(current))) ||
                   !Same(Path.GetDirectoryName(stagedPath),Path.Combine(root,DirectoryName)))return;
                string running=null;
                using(Verified(current,originalHash,FileShare.Read))
                    CleanStage(stagedPath,Tag,current,ref running,this);
                DropEmpty(Path.Combine(root,DirectoryName));
            } catch { /* Keep recovery data if any check fails. */ }
        }
        static void CleanStage(string path,string tag,string current,ref string running,Release cancelled) {
            string previous=Path.Combine(path,"previous"),copy=Path.Combine(previous,FileName);
            string sums=Path.Combine(path,"SHA256SUMS.txt"),guide=Path.Combine(path,"README-RU.txt");
            string staged=Path.Combine(path,FileName);
            if(!SafeTree(previous) || File.Exists(staged)!=(cancelled!=null))return;
            string receipt,text;
            using(var checksum=OpenReceipt(sums,out receipt))
            using(var instructions=OpenReceipt(guide,out text)) {
                var hashes=Regex.Match(receipt,@"\A([a-f0-9]{64})  Witchware\.exe\r\n([a-f0-9]{64})  previous/Witchware\.exe\r\n\z");
                if(!hashes.Success)return;
                string installed=hashes.Groups[1].Value,old=hashes.Groups[2].Value;
                string prefix="\ufeffWitchWare "+tag+"  ·  предыдущая версия ";
                int end=text.IndexOf("\r\n",StringComparison.Ordinal);
                if(!text.StartsWith(prefix,StringComparison.Ordinal) || end<=prefix.Length)return;
                var prior=Order(text.Substring(prefix.Length,end-prefix.Length));
                if(prior==null || prior>=Order(tag))return;
                string tail=text.Substring(end+2);
                if(tail!=GuideTail(Instructions) && tail!=GuideTail(LegacyInstructions))return;
                if(cancelled!=null) {
                    if(installed!=cancelled.stagedHash || old!=cancelled.originalHash)return;
                } else if(!KnownInstallation(tag,installed,old,current,ref running))return;
                // The old helper is itself previous\Witchware.exe. Give it time to
                // remove its transient original-*.part and exit after the signal.
                for(int attempt=0;;attempt++) {
                    if(attempt>=14)return;
                    if(attempt!=0)Thread.Sleep(150);
                    if(!SafeTree(previous) || !File.Exists(copy) || File.Exists(staged)!=(cancelled!=null))return;
                    if(Directory.GetFileSystemEntries(previous).Length!=1)return;
                    int count=Directory.GetFileSystemEntries(path).Length;
                    if(count!=(cancelled==null?3:4)) {
                        if(cancelled==null && count==4 && Directory.GetFiles(path,"original-*.part").Length==1)continue;
                        return;
                    }
                    try {
                        using(var backup=ForRemoval(copy,MaxExe))
                        using(var download=cancelled==null?null:ForRemoval(staged,MaxExe)) {
                            if(Fingerprint(backup)!=old || (download!=null && Fingerprint(download)!=installed))return;
                            // While the helper exits, Windows can still refuse to
                            // remove its image. Keep the staged download until then.
                            RemoveVerified(backup);
                            if(download!=null)RemoveVerified(download);
                        }
                        break;
                    } catch(IOException) {} catch(UnauthorizedAccessException) {}
                }
                if(!SafeTree(path))return;
                DropEmpty(previous);
                if(Directory.Exists(previous))return;
                RemoveVerified(instructions);
                RemoveVerified(checksum);
            }
            DropEmpty(path);
        }
        internal static void CleanUpdates(string root,string current) {
            try {
                string dir=Path.Combine(root,DirectoryName),running=null;
                if(!SafeTree(dir) || !Same(root,ResolveRoot(Path.GetDirectoryName(current))))return;
                MigrateConsent(dir);
                if(!SafeTree(dir))return;
                foreach(var path in Directory.EnumerateDirectories(dir,"v*")) {
                    var match=Regex.Match(Path.GetFileName(path),@"\A(v[0-9.]+(?:-beta\.[0-9]+)?)-[a-f0-9]{8}\z");
                    if(!match.Success || Order(match.Groups[1].Value)==null)continue;
                    try {CleanStage(path,match.Groups[1].Value,current,ref running,null);}
                    catch(Exception) { /* Busy, changed or foreign data stays untouched. */ }
                }
                DropEmpty(dir);
            } catch { /* A locked folder must never block startup. Retry at the next launch. */ }
        }

        internal static int ApplyUpdate() {
            try {
                string[] fields=(Console.ReadLine()??"").Split(' ');
                if(fields.Length!=6 || !Regex.IsMatch(fields[0],@"\A[0-9a-f]{32}\z") ||
                   Order(fields[3])==null || Order(fields[3])<=Order(LocalReleaseTag) ||
                   !Regex.IsMatch(fields[4],@"\A[0-9a-f]{64}\z") || !Regex.IsMatch(fields[5],@"\A[0-9a-f]{64}\z") ||
                   fields[4]==fields[5])return 2;
                string tag=fields[3], prior=fields[4], expected=fields[5];
                var self=new FileInfo(Assembly.GetExecutingAssembly().Location);
                var folder=self.Directory.Parent;
                if(folder==null || folder.Parent==null || folder.Parent.Parent==null ||
                   self.Name!=FileName || self.Directory.Name!="previous" ||
                   !Regex.IsMatch(folder.Name,@"\A"+Regex.Escape(tag)+@"-[a-f0-9]{8}\z") ||
                   folder.Parent.Name!=DirectoryName || !SafeTree(self.DirectoryName))return 2;
                string update=Path.Combine(folder.FullName,FileName),target;
                using(var parent=Process.GetProcessById(Int32.Parse(fields[1],CultureInfo.InvariantCulture)))
                using(var ready=EventWaitHandle.OpenExisting(EventPrefix+fields[0])) {
                    if(parent.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture)!=fields[2])
                        return 2;
                    target=parent.MainModule.FileName;
                    string path=Path.GetDirectoryName(target);
                    if(!Same(ResolveRoot(path),folder.Parent.Parent.FullName) || !SafeTree(path) ||
                       !Path.GetExtension(target).Equals(".exe",StringComparison.OrdinalIgnoreCase))return 2;
                    using(Verified(self.FullName,prior,FileShare.Read))
                    using(Verified(target,prior,FileShare.Read))
                    using(Verified(update,expected,FileShare.Read))ready.Set();
                    if(Console.ReadLine()!="commit" || !parent.WaitForExit(45000))return 2;
                }
                return ReplaceAndStart(target,prior,update,expected,tag);
            } catch {return 2;}
        }

        static int ReplaceAndStart(string target,string prior,string update,string expected,string tag) {
            // ReplaceFile keeps the normal launch path intact across the swap. previous/ is never consumed.
            const FileShare movable=FileShare.Read|FileShare.Delete;
            var saved=Path.Combine(Path.GetDirectoryName(update),"original-"+Guid.NewGuid().ToString("N")+".part");
            bool swapped=false,started=false;
            try {
                if(!SafeTree(Path.GetDirectoryName(update)) || !SafeTree(Path.GetDirectoryName(target)))throw new IOException();
                for(int attempt=0;;attempt++) {
                    try {
                        // ReplaceFileW needs exclusive access to the replacement. The launch path
                        // remains guarded. StartVerified rechecks the installed bytes before execution.
                        using(Verified(target,prior,movable)) {
                            using(Verified(update,expected,movable)){}
                            File.Replace(update,target,saved,true);
                        }
                        swapped=true;
                        break;
                    } catch(IOException ex) {
                        int code=ex.HResult & 65535;
                        if(attempt>=9 || (code!=32 && code!=33) || File.Exists(saved))throw;
                        Thread.Sleep(250);
                    }
                }
                string id=Guid.NewGuid().ToString("N");
                bool created;
                using(var shown=new EventWaitHandle(false,EventResetMode.ManualReset,EventPrefix+id,out created)) {
                    if(!created)throw new IOException();
                    using(var fresh=StartVerified(target,expected,RestartMode+" "+id+" "+tag,false)) {
                        started=true;
                        var watch=Stopwatch.StartNew();
                        while(!shown.WaitOne(100)) {
                            if(fresh.HasExited) {
                                if(shown.WaitOne(0))break;
                                started=false;
                                throw new IOException();
                            }
                            if(watch.ElapsedMilliseconds>=45000) {
                                // Never terminate a slow application or swap its file while it is running.
                                Notice("Не удалось подтвердить запуск. Если лаунчер не открылся, закройте его и верните копию из папки previous.");
                                return 3;
                            }
                        }
                    }
                }
                try {using(Verified(saved,prior,movable))File.Delete(saved);}catch(IOException){}catch(UnauthorizedAccessException){}
                return 0;
            } catch {
                if(!started) {
                    try {
                        if(swapped) {
                            if(File.Exists(update))throw new IOException();
                            using(Verified(target,expected,movable)) {
                                using(Verified(saved,prior,movable)){}
                                File.Replace(saved,target,update,true);
                            }
                        }
                        using(StartVerified(target,prior,"",false)){}
                        Notice("Обновление не применено. Открыта прежняя версия WitchWare. Повторите попытку после закрытия других копий лаунчера.");
                        return 4;
                    } catch {}
                }
                Notice("Не удалось завершить обновление. Закройте лаунчер и верните резервную копию из папки\r\n"+Path.Combine(Path.GetDirectoryName(update),"previous"));
                return 5;
            }
        }
        static void Notice(string text) {
            AtelierPrompt.Ask(text,"Обновления WitchWare",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
    }
}
