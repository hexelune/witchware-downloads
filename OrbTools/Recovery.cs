// Hex3lune's WitchWare. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;

internal sealed partial class OrbitalsPC {
    // Same pinned NuGet package as tools/bootstrap-python.ps1. Never run a partially installed interpreter.
    const string PythonPackageSha="7cd9d07aec975212344dc6f7e45019378cf6775dd564181e269010a1eddaaec7";

    static void CheckRecoveryPath(string path) {
        for(string p=path;p!=null;p=Path.GetDirectoryName(p)) {
            try {
                if((File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("В папке установки обнаружена ссылка. Проверьте путь "+p);
            } catch(FileNotFoundException){} catch(DirectoryNotFoundException){}
        }
    }

    static bool MatchesEntry(string path,ZipArchiveEntry entry) {
        if(entry==null || !File.Exists(path))return false;
        using(var file=File.OpenRead(path))
        using(var inside=entry.Open())
            return file.Length==entry.Length && Hash(file)==Hash(inside);
    }

    static bool KnownInstall(ZipArchive kit) { return KnownInstallAt(Root,kit); }

    static bool KnownInstallAt(string folder,ZipArchive kit) {
        // The manifest is committed last. An interrupted update can instead be
        // recognized by matching one bundled file from each of the two trees.
        Func<string,bool> matches=delegate(string name) {
            string path=Path.Combine(folder,name);
            CheckRecoveryPath(path);
            return MatchesEntry(path,kit.GetEntry(name));
        };
        return matches("OrbTools/kit.manifest.json") ||
            ((matches("Liftoff-Dev/tools/bootstrap-python.ps1") || matches("Liftoff-Dev/NOTICE.txt") ||
              matches("Liftoff-Dev/bin/runtime_win64_win32.exe")) &&
             (matches("OrbTools/art/hex3lune.png") || matches("OrbTools/redist/python.nupkg") ||
              matches("OrbTools/maintenance.py") || matches("OrbTools/kit-files.txt")));
    }

    static bool MatchesPython(string directory,ZipArchive zip) {
        var extras=PythonExtras(directory,zip);
        return extras!=null && extras.Count==0;
    }

    // A nonempty set is NOT a valid interpreter. Even -B can read cached bytecode.
    // Only the active installation can be rebuilt after classifying the extras.
    static HashSet<string> PythonExtras(string directory,ZipArchive zip) {
        CheckRecoveryPath(directory);
        var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending=new Stack<string>();
        pending.Push(directory);
        while(pending.Count>0) {
            foreach(var path in Directory.EnumerateFileSystemEntries(pending.Pop())) {
                var attr=File.GetAttributes(path);
                if((attr&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("В папке Python обнаружена ссылка. Проверьте файлы установки.");
                if((attr&FileAttributes.Directory)!=0) pending.Push(path);
                else if(!files.Add(path))return null;
            }
        }
        foreach(var entry in zip.Entries) {
            if(!entry.FullName.StartsWith("tools/",StringComparison.Ordinal) || entry.Name=="")continue;
            string path=Path.Combine(directory,entry.FullName.Substring(6).Replace('/','\\'));
            if(!files.Remove(path) || !MatchesEntry(path,entry))return null;
        }
        return files;
    }

    static ZipArchive BundledPython(ZipArchive kit) {
        var package=new MemoryStream();
        try {
            using(var src=kit.GetEntry("OrbTools/redist/python.nupkg").Open())src.CopyTo(package);
            package.Position=0;
            using(var sha=SHA256.Create())
                if(BitConverter.ToString(sha.ComputeHash(package)).Replace("-","").ToLowerInvariant()!=PythonPackageSha)
                    throw new IOException("Не совпадает SHA-256 встроенного Python. Проверьте файл лаунчера.");
            package.Position=0;
            return new ZipArchive(package,ZipArchiveMode.Read,false);
        } catch {package.Dispose();throw;}
    }

    static void ExtractInterpreter(string stage,ZipArchive zip) {
        CheckRecoveryPath(stage);
        Directory.CreateDirectory(stage);
        foreach(var entry in zip.Entries) {
            if(!entry.FullName.StartsWith("tools/",StringComparison.Ordinal) || entry.Name=="")continue;
            string path=Path.GetFullPath(Path.Combine(stage,entry.FullName.Substring(6)));
            if(!path.StartsWith(stage+"\\",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Недопустимый путь в комплекте Python.");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using(var src=entry.Open())
            using(var dst=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))src.CopyTo(dst);
        }
        if(!MatchesPython(stage,zip))throw new IOException("Не удалось проверить распакованные файлы Python.");
    }

    static string PrepareInterpreter() {
        string directory=Path.GetDirectoryName(Py);
        string backupRoot=Path.Combine(Root,"Orbitals_components");
        CheckRecoveryPath(directory);
        CheckRecoveryPath(Tools);
        CheckRecoveryPath(backupRoot);
        if(File.Exists(Path.Combine(Kit,"pyvenv.cfg")))
            throw new IOException("Обнаружена сторонняя среда Python. Сохраните Liftoff-Dev\\pyvenv.cfg отдельно и повторите установку.");
        Directory.CreateDirectory(Kit);
        using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("Kit.zip"))
        using(var kit=new ZipArchive(resource,ZipArchiveMode.Read))
        using(var zip=BundledPython(kit)) {
                string backup=null;
                if(Directory.Exists(directory)) {
                    if(MatchesPython(directory,zip))return null;
                    // A standalone Python folder may belong to another application.
                    if(Directory.EnumerateFileSystemEntries(directory).Any() && !KnownInstall(kit))
                        throw new IOException("Не удалось подтвердить, что папка Liftoff-Dev\\python относится к WitchWare. Сохраните её отдельно и повторите установку.");
                    backup=Path.Combine(backupRoot,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-python-"+Guid.NewGuid().ToString("N"));
                }
                // Publish only a complete tree. An interruption leaves either the original or its backup intact.
                string stage=Path.Combine(Kit,".py-"+Guid.NewGuid().ToString("N"));
                ExtractInterpreter(stage,zip);
                if(backup!=null) {
                    Directory.CreateDirectory(backupRoot);
                    Directory.Move(directory,backup);
                }
                try { Directory.Move(stage,directory); }
                catch {
                    if(backup!=null && !Directory.Exists(directory))Directory.Move(backup,directory);
                    throw;
                }
                return backup;
        }
    }

    async Task RecoverInstallKit() {
        ActivityProgress("python");
        Line("Проверяю Python из комплекта лаунчера…");
        string previous=await Task.Run((Func<string>)PrepareInterpreter);
        if(previous!=null)Line("Предыдущая папка Python сохранена в "+previous);
        ActivityProgress("kit");
        Line("Проверяю и восстанавливаю файлы установки…");
        if(await Repair("recover")!=0)
            throw new IOException("Проверка комплекта не завершена. Установка приостановлена.");
    }
}
