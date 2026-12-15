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

    static bool KnownInstall(ZipArchive kit) {
        // The manifest is committed last. An interrupted update can instead be
        // recognized by matching one bundled file from each of the two trees.
        Func<string,bool> matches=delegate(string name) {
            string path=Path.Combine(Root,name);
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
        // Check the whole tree, including modules, DLLs and startup hooks. Even -B can read cached bytecode.
        var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending=new Stack<string>();
        pending.Push(directory);
        while(pending.Count>0) {
            foreach(var path in Directory.EnumerateFileSystemEntries(pending.Pop())) {
                var attr=File.GetAttributes(path);
                if((attr&FileAttributes.ReparsePoint)!=0) return false;
                if((attr&FileAttributes.Directory)!=0) pending.Push(path);
                else files.Add(path);
            }
        }
        foreach(var entry in zip.Entries) {
            if(!entry.FullName.StartsWith("tools/",StringComparison.Ordinal) || entry.Name=="")continue;
            string path=Path.Combine(directory,entry.FullName.Substring(6).Replace('/','\\'));
            if(!files.Remove(path) || !MatchesEntry(path,entry))return false;
        }
        return files.Count==0;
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
        using(var package=new MemoryStream()) {
            using(var src=kit.GetEntry("OrbTools/redist/python.nupkg").Open())src.CopyTo(package);
            package.Position=0;
            using(var sha=SHA256.Create())
                if(BitConverter.ToString(sha.ComputeHash(package)).Replace("-","").ToLowerInvariant()!=PythonPackageSha)
                    throw new IOException("Не совпадает SHA-256 встроенного Python. Проверьте файл лаунчера.");
            package.Position=0;
            using(var zip=new ZipArchive(package,ZipArchiveMode.Read)) {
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
                Directory.CreateDirectory(stage);
                foreach(var entry in zip.Entries) {
                    if(!entry.FullName.StartsWith("tools/",StringComparison.Ordinal) || entry.Name=="")continue;
                    string path=Path.Combine(stage,entry.FullName.Substring(6));
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using(var src=entry.Open())
                    using(var dst=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))src.CopyTo(dst);
                }
                if(!MatchesPython(stage,zip))throw new IOException("Не удалось проверить распакованные файлы Python.");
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
