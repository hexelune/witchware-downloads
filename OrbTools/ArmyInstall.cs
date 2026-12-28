// Hex3lune's WitchWare. Army of Two EU (2008) only. No path in the disc is trusted.
// Install and verify by a reviewed, bundled list of logical SVOD extents and SHA-256s.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

internal sealed partial class OrbitalsPC {
    internal static partial class Army {
        internal const string Id = "ArmyOfTwo", Title = "Army of Two", Version = "TU2";
        internal const string Collection = "Army of Two 1-3 (2008-2013)1";
        internal const string Header = "244A6120C8108CE5211F";
        internal const string Update = "TU_12K222C_0000004000000.00000000000G1";
        internal const string Exe = "ArmyOfTwo.exe";
        internal const string Folder = "Army of Two";
        const string DiscHash = "11b992e7e2062471995bae698a3d4a4c942c52d6e98f33f8ef8468771053b955";
        const string UpdateHash = "2fa93113f524c975ec79d1674c4cdf34600bcaacf6f78b98cb7a290f42c727c9";
        const string PatchHash = "3a75c4cca7d641a0f43077af51c78cc71499cf5b91e45af3aeb15fb3a483a424";
        const string TorrentHash = "eb73cc34b5cecc2d96f1ea5778b45ea4f66765d126ce0725d430de69482bc303";
        const string State = ".witchware-army", Savepoint = ".witchware-army-install";
        const string Schema = "WitchWare/ArmyOfTwo/4541084C/7E3E9BEA/TU2/1";
        const int Block = 4096, Page = Block * 204, Segment = Page * 203;
        internal const long DiscBytes = 5760809583L;
        internal static Stream Resource(string name) {
            var stream=typeof(Army).Assembly.GetManifestResourceStream(name);
            if(stream==null)throw new IOException("В лаунчере нет компонента "+name+".");
            return stream;
        }
        internal static string Digest(Stream s) {
            using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(s)).Replace("-","").ToLowerInvariant();
        }
        internal static string Digest(string path) {
            CheckRecoveryPath(path);
            using(var s=File.OpenRead(path))return Digest(s);
        }
        internal static string Child(string dir,string rel) {
            string full=Path.GetFullPath(Path.Combine(dir,rel.Replace('/','\\')));
            if(!full.StartsWith(dir.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase) || rel.Contains(":"))
                throw new IOException("Проверьте папку Army of Two.");
            CheckRecoveryPath(full);
            return full;
        }
        static bool Match(string file,long size,string hash) {
            return File.Exists(file) && new FileInfo(file).Length==size && Digest(file)==hash;
        }
        internal static string FindDisc(string source) {
            if(String.IsNullOrWhiteSpace(source))throw new IOException("Выберите скачанную папку трилогии Army of Two.");
            source=LocalPath(source,false);
            if(File.Exists(source)) {
                if(source.EndsWith(".torrent",StringComparison.OrdinalIgnoreCase)) {
                    if(!Match(source,119529,TorrentHash))throw new IOException("Укажите папку трилогии. Отдельная раздача с портом не подходит.");
                    source=Path.GetDirectoryName(source);
                } else if(Path.GetFileName(source).Equals(Header,StringComparison.OrdinalIgnoreCase))
                    source=Path.GetDirectoryName(source);
                else throw new IOException("Нужна папка трилогии с первой игрой 4541084C.");
            }
            const string tail=@"4541084C\00007000";
            foreach(string sub in new[]{Path.Combine(Collection,Folder,tail),Path.Combine(Folder,tail),tail,"00007000",""}) {
                string file=Child(source,Path.Combine(sub,Header));
                if(!File.Exists(file))continue;
                if(!Match(file,45056,DiscHash))throw new IOException("Не совпадает заголовок Army of Two (EU). Проверьте копию трилогии.");
                for(int i=0;i<35;i++){
                    string f=SegmentName(file,i);
                    if(!File.Exists(f) || new FileInfo(f).Length!=(i==34?1245184:170459136))
                        throw new IOException("Не хватает полного файла "+Path.GetFileName(f)+". Дождитесь окончания загрузки первой части.");
                }
                return file;
            }
            throw new IOException("Первая часть не найдена. Выберите папку скачанной трилогии или Army of Two внутри неё.");
        }
        static string SegmentName(string file,int n) {
            return Child(file+".data","Data"+n.ToString("D4",CultureInfo.InvariantCulture));
        }
        internal static string FindUpdate(string explicitFile,string disc,string launcher) {
            var candidates=new List<string>();
            if(!String.IsNullOrWhiteSpace(explicitFile))candidates.Add(LocalPath(explicitFile,false));
            else {
                var place=String.IsNullOrEmpty(disc)?null:new DirectoryInfo(Path.GetDirectoryName(disc));
                var folders=new List<string>{launcher};
                for(int i=0;i<5 && place!=null && place.Parent!=null;i++,place=place.Parent)folders.Add(place.FullName);
                foreach(var dir in folders.Distinct(StringComparer.OrdinalIgnoreCase)) {
                    candidates.Add(Path.Combine(dir,Update));
                    candidates.Add(Path.Combine(dir,"TU TU_12K222C",Update));
                    candidates.Add(Path.Combine(dir,"000B0000",Update));
                }
            }
            foreach(string file in candidates)if(Match(file,2191360,UpdateHash))return file;
            throw new IOException("Нужен Title Update 2 для европейской Army of Two. Нажмите «Выбрать TU2» и укажите TU_12K222C…G1.");
        }
        // Repair can reuse a verified TU2 without the original TU container.
        internal static string UpdateFor(string selected,string disc,string launcher,string root){
            if(Managed(root) && Match(Child(root,Patch.Name),Patch.Size,Patch.Hash))return "";
            return FindUpdate(selected,disc,launcher);
        }
        internal sealed class Entry {
            internal string Name,Hash;
            internal long Offset,Size;
            internal bool User { get {return Name.StartsWith(@"settings\",StringComparison.OrdinalIgnoreCase) && Name.EndsWith(".toml");} }
        }
        static Entry[] Entries(string resource,bool assets) {
            var list=new List<Entry>();
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using(var f=new StreamReader(Resource(resource),Encoding.UTF8)){
                string line;
                while((line=f.ReadLine())!=null) {
                    var fields=line.Split('\t');
                    if(fields.Length!=4)throw new InvalidDataException(resource);
                    var item=new Entry {Offset=Int64.Parse(fields[0],CultureInfo.InvariantCulture),
                        Size=Int64.Parse(fields[1],CultureInfo.InvariantCulture),Hash=fields[2],
                        Name=(assets?@"assets\":"")+fields[3].Replace('/','\\')};
                    if(!names.Add(item.Name) || item.Size<0 || item.Offset<0 || item.Hash.Length!=64 ||
                        (assets && item.Offset+item.Size>35L*Segment))throw new InvalidDataException(resource);
                    list.Add(item);
                }
            }
            if(assets && (list.Count!=1958 || list.Sum(i=>i.Size)!=DiscBytes))throw new InvalidDataException(resource);
            return list.ToArray();
        }
        static readonly Lazy<Entry[]> Media=new Lazy<Entry[]>(()=>Entries("ArmyOfTwo.files",true));
        static readonly Lazy<Entry[]> Module=new Lazy<Entry[]>(()=>Entries("ArmyRuntime.files",false));
        internal static readonly Entry Patch=new Entry{ Name=@"assets\default.xexp", Hash=PatchHash, Size=2119680 };
        internal static string BuildId {
            get {
                using(var f=Resource("ArmyRuntime.files"))return Digest(f).Substring(0,20);
            }
        }
        internal static bool Marker(string root,string name) {
            if(String.IsNullOrWhiteSpace(root))return false;
            string marker=Child(root,name);
            return File.Exists(marker) && new FileInfo(marker).Length<=150 &&
                File.ReadAllText(marker,Encoding.ASCII).StartsWith(Schema+"\n",StringComparison.Ordinal);
        }
        internal static bool Managed(string root) {
            try {return Marker(root,State) || Marker(root,Savepoint);}catch{return false;}
        }
        internal static bool Paused(string root) {
            try {return Marker(root,Savepoint);}catch{return false;}
        }
        internal static bool Ready(string root) {
            return !Paused(root) && HasFiles(root);
        }
        static bool HasFiles(string root) {
            try {
                if(!Marker(root,State) || !File.ReadAllText(Child(root,State),Encoding.ASCII).Equals(Schema+"\n"+BuildId))return false;
                var cache=new FileInfo(Seed(root));
                if(!cache.Exists || cache.Length!=ShaderBytes)return false;
                return Module.Value.Concat(new[]{Patch,Media.Value[0],Media.Value[1],Media.Value[Media.Value.Length-1]}).All(i=>{
                    var f=new FileInfo(Child(root,i.Name));
                    return f.Exists && (i.User?f.Length>0:f.Length==i.Size);
                });
            }catch{return false;}
        }
        internal static bool Overlap(string x,string y) {
            if(String.IsNullOrWhiteSpace(x) || String.IsNullOrWhiteSpace(y))return false;
            x=Path.GetFullPath(x).TrimEnd('\\')+"\\"; y=Path.GetFullPath(y).TrimEnd('\\')+"\\";
            return x.StartsWith(y,StringComparison.OrdinalIgnoreCase) || y.StartsWith(x,StringComparison.OrdinalIgnoreCase);
        }
        internal static string Destination(string path,string disc,string orbitals) {
            string dest=LocalPath(path,true);
            if(dest.Length>133)throw new IOException("Выберите более короткий путь к игре, до 133 символов.");
            var source=new FileInfo(disc).Directory;
            if(source.Name=="00007000" && source.Parent!=null && source.Parent.Name.Equals("4541084C",StringComparison.OrdinalIgnoreCase))
                source=source.Parent;
            if(source.Parent!=null && source.Parent.Name.Equals(Folder,StringComparison.OrdinalIgnoreCase))source=source.Parent;
            if(source.Parent!=null && (source.Parent.Name.StartsWith("Army of Two 1-3",StringComparison.OrdinalIgnoreCase)
                || Directory.Exists(Path.Combine(source.Parent.FullName,"Army of Two 40 Day"))
                || Directory.Exists(Path.Combine(source.Parent.FullName,"Army of Two Devil's Cartel"))))source=source.Parent;
            if(Overlap(dest,orbitals) || Overlap(dest,source.FullName) || Overlap(dest,LauncherFile))
                throw new IOException("Выберите отдельную папку вне файлов трилогии, Orbitals и лаунчера.");
            if(File.Exists(dest) || (Directory.Exists(dest) && Directory.EnumerateFileSystemEntries(dest).Any() &&
                !Marker(dest,State) && !Marker(dest,Savepoint)))
                throw new IOException("Для Army of Two выберите пустую папку. Чужие файлы останутся на месте.");
            long available=new DriveInfo(Path.GetPathRoot(dest)).AvailableFreeSpace;
            long need=Media.Value.Concat(Module.Value).Where(i=>!File.Exists(Child(dest,i.Name))).Sum(i=>i.Size);
            if(available<need+512L*1024*1024)throw new IOException("Недостаточно места. Для новой установки освободите 6,5 ГБ.");
            return dest;
        }

        // Reading by logical sector never modifies or moves the collection. After each 204 data
        // blocks there is a table block. Another table starts each segment of 203 such pages.
        sealed class DiscReader : IDisposable {
            readonly string file;
            readonly byte[] buffer=new byte[Page];
            FileStream src;
            int current=-1;
            internal DiscReader(string f) {file=f;}
            public void Dispose(){if(src!=null)src.Dispose();}
            internal void Copy(Entry item,Stream dest,CancellationToken cancel,Action<long> tick) {
                long pos=item.Offset,left=item.Size;
                while(left>0) {
                    cancel.ThrowIfCancellationRequested();
                    int seg=(int)(pos/Segment), within=(int)(pos%Segment);
                    if(seg!=current) {
                        Dispose();
                        src=new FileStream(SegmentName(file,seg),FileMode.Open,FileAccess.Read,FileShare.Read,65536);
                        current=seg;
                    }
                    int page=within/Page,span=within%Page;
                    src.Position=within+(page+2L)*Block;
                    int count=(int)Math.Min(left,Page-span);
                    int n=src.Read(buffer,0,count);
                    if(n==0)throw new EndOfStreamException("Не удалось прочитать "+Path.GetFileName(src.Name)+".");
                    dest.Write(buffer,0,n);left-=n;pos+=n;tick(item.Size-left);
                }
            }
        }

        internal static void Commit(string tmp,string output) {
            CheckRecoveryPath(output);
            if(!File.Exists(output)) File.Move(tmp,output);
            else File.Replace(tmp,output,output+".old-"+Guid.NewGuid().ToString("N"));
        }
        internal static void TextFile(string path,string value) {
            CheckRecoveryPath(path);
            string tmp=path+".writing-"+Guid.NewGuid().ToString("N");
            try {
                using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer=new StreamWriter(file,new UTF8Encoding(false)))writer.Write(value);
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        static void WriteEntry(string root,Entry i,Action<Stream> write,CancellationToken cancel) {
            string path=Child(root,i.Name);
            if(Match(path,i.Size,i.Hash) || (i.User && File.Exists(path) && new FileInfo(path).Length>0))return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".part";
            try {
                using(var s=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None,262144))write(s);
                cancel.ThrowIfCancellationRequested();
                if(!Match(tmp,i.Size,i.Hash))throw new IOException("Не совпала контрольная сумма "+i.Name+". Проверьте скачанные файлы трилогии.");
                Commit(tmp,path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
        static void InstallUpdate(string dest,string tu,CancellationToken cancel) {
            string patch=Child(dest,Patch.Name);
            if(Match(patch,Patch.Size,Patch.Hash))return;
            if(String.IsNullOrEmpty(tu) || !Match(tu,2191360,UpdateHash))
                throw new IOException("Для восстановления обновления нужен исходный файл TU2.");
            var stage=Child(dest,".tu-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            string part=Child(stage,"default.xexp");
            try {
                var start=new ProcessStartInfo(Child(dest,"ww_media.exe"),"extract "+Q(tu)+" "+Q(stage)+" --only=default.xexp") {
                    WorkingDirectory=dest,CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true
                };
                using(var proc=Process.Start(start)) {
                    proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit();
                    if(proc.ExitCode!=0 || !Match(part,Patch.Size,Patch.Hash))throw new IOException("Не удалось подготовить Title Update 2.");
                }
                cancel.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.GetDirectoryName(patch));
                Commit(part,patch);
            }finally{
                if(File.Exists(part))File.Delete(part);
                if(!Directory.EnumerateFileSystemEntries(stage).Any())Directory.Delete(stage,false);
            }
        }
        // The helper and the manifest are checked just before this step. It reads
        // only signed-off byte ranges of the EU disc, verified with SHA-256, then
        // compiles locally. No executable shader is supplied in the launcher.
        internal const int ShaderVariants=4471;
        const int ShaderBytes=3405224;
        const string ShaderHash="1e82b263d85b1eee3f63181a6cfc032bcb33010b6b4fa51a5471d9e906c3991e";
        static string Seed(string root){return Child(root,@"shader_cache\ww_prepared.bin");}
        static void PrepareShaders(string root,int first,Action<string,int> progress,Counters counts,CancellationToken cancel){
            cancel.ThrowIfCancellationRequested();
            var seed=Seed(root);
            if(counts!=null)counts.Set(0,ShaderVariants);
            progress(Work.Shaders,first);
            cancel.ThrowIfCancellationRequested();
            var info=new ProcessStartInfo(Child(root,"ww_shaders.exe"),"--prepare"){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=root,RedirectStandardOutput=true
            };
            int completed=0;
            using(var p=Process.Start(info)){
                if(p==null)throw new IOException("Не удалось запустить подготовку графики.");
                try{
                    using(cancel.Register(()=>{try{if(!p.HasExited)p.Kill();}catch{}})){
                        string line;
                        while((line=p.StandardOutput.ReadLine())!=null){
                            cancel.ThrowIfCancellationRequested();
                            var pair=line.Split(' ');
                            int n,all;
                            if(pair.Length!=2 || !Int32.TryParse(pair[0],out n) || !Int32.TryParse(pair[1],out all)
                               || all!=ShaderVariants || n<=completed || n>all)continue;
                            completed=n;
                            if(counts!=null)counts.Set(n,all);
                            progress(Work.Shaders,first+(98-first)*n/all);
                        }
                        p.WaitForExit();
                    }
                    cancel.ThrowIfCancellationRequested();
                    if(p.ExitCode!=0 || completed!=ShaderVariants || !Match(seed,ShaderBytes,ShaderHash))
                        throw new IOException("Не удалось подготовить графику. Проверьте место на диске и восстановите игру из трилогии.");
                }finally{
                    if(!p.HasExited){try{p.Kill();p.WaitForExit(5000);}catch{}}
                    // Only the helper's own, incomplete seed, never a pre-existing cache.
                    if(p.HasExited)try{
                        var tmp=Child(root,@"shader_cache\ww_prepared."+p.Id+".tmp");
                        if(File.Exists(tmp))File.Delete(tmp);
                    }catch{}
                }
            }
        }

        internal static void CheckRuntime(string dest) {
            CheckModule(dest,null,null,CancellationToken.None);
            if(!Match(Seed(dest),ShaderBytes,ShaderHash))throw new IOException("Обновите компоненты игры для восстановления кэша графики.");
        }
        static void CheckModule(string dest,Action<int> notify,Counters counts,CancellationToken cancel) {
            var entries=Module.Value.Concat(new[]{Patch,Media.Value[0]}).ToArray();
            long size=entries.Sum(i=>i.Size),done=0;
            int number=0;
            if(counts!=null)counts.Set(0,entries.Length,0,size);
            if(notify!=null)notify(0);
            foreach(var item in entries) {
                cancel.ThrowIfCancellationRequested();
                var file=Child(dest,item.Name);
                if(item.User?(!File.Exists(file)||new FileInfo(file).Length==0):!Match(file,item.Size,item.Hash))
                    throw new IOException("Файл изменён или отсутствует — "+item.Name+". Восстановите игру из коллекции.");
                done+=item.Size;number++;
                if(counts!=null)counts.Set(number,entries.Length,done,size);
                if(notify!=null)notify((int)(done*100/size));
            }
        }
        // Per-operation counters. They never share state with an Orbitals install.
        internal sealed class Counters {
            internal int Count,Total;
            internal long Bytes,Size;
            internal void Set(int n=0,int total=0,long bytes=0,long size=0){
                Count=n;Total=total;Bytes=bytes;Size=size;
            }
        }
        static void WriteModule(string dest,CancellationToken cancel,Action<string,int> progress,Counters counts){
            long total=Module.Value.Sum(i=>i.Size),done=0;
            int number=0;
            if(counts!=null)counts.Set(0,Module.Value.Length,0,total);
            progress(Work.Upgrade,0);
            using(var zip=new ZipArchive(Resource("ArmyRuntime.zip"),ZipArchiveMode.Read)) {
                foreach(var item in Module.Value) {
                    cancel.ThrowIfCancellationRequested();
                    var entry=zip.GetEntry(item.Name.Replace('\\','/'));
                    if(entry==null || entry.Length!=item.Size)throw new InvalidDataException(item.Name);
                    WriteEntry(dest,item,s=>{using(var input=entry.Open())input.CopyTo(s);},cancel);
                    done+=item.Size;number++;
                    if(counts!=null)counts.Set(number,Module.Value.Length,done,total);
                    progress(Work.Upgrade,(int)(done*100/total));
                }
            }
        }
        internal static bool CanRefresh(string root){
            try{
                if(Paused(root) || !Marker(root,State))return false;
                return new[]{Patch,Media.Value[0],Media.Value[1],Media.Value[Media.Value.Length-1]}.All(i=>{
                    var f=new FileInfo(Child(root,i.Name));
                    return f.Exists && f.Length==i.Size;
                });
            }catch{return false;}
        }
        // Keep original assets, profile and settings in place across launcher updates.
        // Old state is replaced only after the new module has been verified.
        internal static void Refresh(string root,string orbitals,Action<string,int> progress,CancellationToken cancel,Counters counts=null){
            var dest=LocalPath(root,true);
            if(!CanRefresh(dest) || Overlap(dest,orbitals) || Overlap(dest,LauncherFile))
                throw new IOException("Проверьте папку установленной Army of Two.");
            if(counts!=null)counts.Set(0,2);
            progress(Work.Source,0);
            if(!Match(Child(dest,Patch.Name),Patch.Size,Patch.Hash)
                || !Match(Child(dest,Media.Value[0].Name),Media.Value[0].Size,Media.Value[0].Hash))
                throw new IOException("Восстановите игру и обновление TU2.");
            if(new DriveInfo(Path.GetPathRoot(dest)).AvailableFreeSpace<Module.Value.Sum(i=>i.Size)+167772160L)
                throw new IOException("Недостаточно места для обновления. Освободите 300 МБ.");
            if(counts!=null)counts.Set(2,2);
            progress(Work.Source,3);
            WriteModule(dest,cancel,(label,n)=>progress(label,3+n*13/100),counts);
            cancel.ThrowIfCancellationRequested();
            CheckModule(dest,n=>progress(Work.Runtime,16+n*6/100),counts,cancel);
            PrepareShaders(dest,22,progress,counts,cancel);
            cancel.ThrowIfCancellationRequested();
            if(counts!=null)counts.Set();
            progress(Work.Finish,99);
            TextFile(Child(dest,State),Schema+"\n"+BuildId);
            if(!Ready(dest))throw new IOException("Не удалось проверить компоненты игры.");
            progress(Work.Done,100);
        }
        internal static void Verify(string dest,Action<string,int> progress,CancellationToken cancel,Counters counts=null) {
            CheckModule(dest,n=>progress(Work.Runtime,n*2/100),counts,cancel);
            long count=0;int number=0;
            if(counts!=null)counts.Set(0,Media.Value.Length,0,DiscBytes);
            progress(Work.Files,2);
            foreach(var i in Media.Value) {
                cancel.ThrowIfCancellationRequested();
                if(!Match(Child(dest,i.Name),i.Size,i.Hash))throw new IOException("Нужна повторная установка из трилогии. Файл — "+i.Name);
                count+=i.Size;number++;
                if(counts!=null)counts.Set(number,Media.Value.Length,count,DiscBytes);
                progress(Work.Files,2+(int)(count*97/DiscBytes));
            }
            cancel.ThrowIfCancellationRequested();
            if(!Ready(dest) || !Match(Seed(dest),ShaderBytes,ShaderHash))throw new IOException("Проверьте установку и кэш графики Army of Two.");
            progress(Work.Done,100);
        }
        internal static void Install(string disc,string dest,string tu,CancellationToken cancel,
                                     Action<string,int> progress,Action checkpoint,Counters counts=null) {
            Directory.CreateDirectory(dest);
            string staging=Child(dest,Savepoint);
            TextFile(staging,Schema+"\n"+BuildId);
            checkpoint();
            WriteModule(dest,cancel,(label,n)=>progress(Work.Components,n*3/100),counts);
            cancel.ThrowIfCancellationRequested();
            string update=String.IsNullOrEmpty(tu)?Work.Reuse:Work.Apply;
            if(counts!=null)counts.Set(0,1,0,Patch.Size);
            progress(update,3);
            InstallUpdate(dest,tu,cancel);
            if(counts!=null)counts.Set(1,1,Patch.Size,Patch.Size);
            progress(update,4);
            if(counts!=null)counts.Set(0,Media.Value.Length,0,DiscBytes);
            progress(Work.Extract,4);
            long done=0;
            int shown=-1,number=0,previous=-1;
            using(var reader=new DiscReader(disc)) {
                foreach(var item in Media.Value) {
                    ++number;cancel.ThrowIfCancellationRequested();
                    Action<long> tick=n=>{
                        int percent=4+(int)((done+n)*36/DiscBytes);
                        int complete=n==item.Size?number:number-1;
                        if(shown!=percent || complete/10!=previous/10 || complete==Media.Value.Length){
                            shown=percent;previous=complete;
                            if(counts!=null)counts.Set(complete,Media.Value.Length,done+n,DiscBytes);
                            progress(Work.Extract,percent);
                        }
                    };
                    WriteEntry(dest,item,s=>reader.Copy(item,s,cancel,n=>{if(n<item.Size)tick(n);}),cancel);
                    tick(item.Size);done+=item.Size;
                }
            }
            cancel.ThrowIfCancellationRequested();
            CheckModule(dest,n=>progress(Work.Runtime,40+n*2/100),counts,cancel);
            PrepareShaders(dest,42,progress,counts,cancel);
            cancel.ThrowIfCancellationRequested();
            if(counts!=null)counts.Set();
            progress(Work.Finish,99);
            TextFile(Child(dest,State),Schema+"\n"+BuildId);
            if(!HasFiles(dest))throw new IOException("Не удалось подтвердить установку Army of Two.");
            File.Delete(staging);
            if(counts!=null)counts.Set(Media.Value.Length,Media.Value.Length,done,DiscBytes);
            progress(Work.Done,100);
        }
    }
}
