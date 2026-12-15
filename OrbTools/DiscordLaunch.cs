// Hex3lune's WitchWare. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
// The protocol only starts the normal launcher. Discord sends ACTIVITY_JOIN
// separately over IPC. Never append a URL, room secret, switch or %1 here.
using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
#if DISCORD_LAUNCH_TEST
using Entry = FakeDiscordRegistry.Key;
using Store = FakeDiscordRegistry;
#else
using Entry = Microsoft.Win32.RegistryKey;
#endif

internal static class DiscordLaunch {
    const string ApplicationId = "1582103444842348687";
    const string Description = "URL:Hex3lune's WitchWare (Discord)";
    const string Owner = "WitchWare.DiscordLaunch.v1";
    const string Url = "URL Protocol";
    static readonly byte[] Purpose = Encoding.UTF8.GetBytes(Owner);
    static readonly object Gate = new object();

    enum Action { Query, Enable, Disable, Refresh }

    static bool Same(string a, string b) {
        return String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    static bool Safe(string path) {
        if(String.IsNullOrEmpty(path) || path.Length < 8 || path.Length >= 260 ||
           !((path[0]>='A' && path[0]<='Z') || (path[0]>='a' && path[0]<='z')) ||
           path[1]!=':' || path[2]!='\\' || path.IndexOf(':',2)>=0 ||
           path.IndexOfAny(new[]{'/', '%', '"', '|', '*', '?', '<', '>'})>=0 ||
           !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
        foreach(char c in path) if(Char.IsControl(c)) return false;
        foreach(string part in path.Substring(3).Split('\\')) {
            if(part.Length==0 || part.EndsWith(" ", StringComparison.Ordinal) ||
               part.EndsWith(".", StringComparison.Ordinal)) return false;
            string device = part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
            if(device=="CON" || device=="NUL" || device=="AUX" || device=="PRN" ||
               (device.Length==4 && (device.StartsWith("LPT") || device.StartsWith("COM")) &&
                "0123456789¹²³".IndexOf(device[3])>=0)) return false;
        }
        return Same(Path.GetFullPath(path), path);
    }

    // Only a missing file/directory on an online local volume counts as a move.
    // Access errors, offline disks, links and unrelated existing copies do not.
    static bool IsFile(string path) {
#if DISCORD_LAUNCH_TEST
        return Store.IsFile(path);
#else
        string dir=Path.GetPathRoot(path);
        var drive=new DriveInfo(dir);
        if((drive.DriveType!=DriveType.Fixed && drive.DriveType!=DriveType.Removable) || !drive.IsReady)
            throw new IOException("Недоступен локальный диск лаунчера.");
        try {
            foreach(string part in path.Substring(3).Split('\\')) {
                dir=Path.Combine(dir,part);
                var attr=File.GetAttributes(dir);
                if((attr & FileAttributes.ReparsePoint)!=0 ||
                   ((attr & FileAttributes.Directory)!=0)==Same(dir,path))
                    throw new IOException("Нужен прямой путь к файлу лаунчера.");
            }
            return true;
        } catch(FileNotFoundException) { return false; }
          catch(DirectoryNotFoundException) { return false; }
#endif
    }

    static byte[] Proof(string id, string command) {
        using(var sha=SHA256.Create()) return sha.ComputeHash(Encoding.UTF8.GetBytes(id+"\n"+command));
    }

    static byte[] Protect(byte[] bytes, bool seal) {
#if DISCORD_LAUNCH_TEST
        return Store.Protect(bytes, Purpose, seal);
#else
        return seal ? ProtectedData.Protect(bytes, Purpose, DataProtectionScope.CurrentUser)
                    : ProtectedData.Unprotect(bytes, Purpose, DataProtectionScope.CurrentUser);
#endif
    }

    static InvalidOperationException Foreign() {
        return new InvalidOperationException("Этот способ запуска Discord уже занят или изменён. Запись сохранена без изменений.");
    }

    static string Value(Entry key, string name) {
        if(key.GetValueKind(name)!=RegistryValueKind.String) throw Foreign();
        return key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    static string Owned(Store store, string id, Entry root, out Entry command) {
        if(root.ValueCount!=3 || root.SubKeyCount!=1 || Value(root,"")!=Description ||
           Value(root,Url)!="" || root.GetValueKind(Owner)!=RegistryValueKind.Binary) throw Foreign();
        var tag=root.GetValue(Owner,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as byte[];
        if(tag==null || tag.Length<32 || tag.Length>4096) throw Foreign();
        for(int i=1;i<=2;++i) {
            var branch=store.Open(i,false);
            if(branch==null || branch.SubKeyCount!=1 || branch.ValueCount!=0) throw Foreign();
        }
        command=store.Open(3,false);
        if(command==null || command.SubKeyCount!=0 || command.ValueCount!=1) throw Foreign();
        string text=Value(command,"");
        if(String.IsNullOrEmpty(text) || text.Length<3 || text[0]!='"' || text[text.Length-1]!='"') throw Foreign();
        string target=text.Substring(1,text.Length-2);
        if(!Safe(target)) throw Foreign();
        byte[] expected=Proof(id,text), actual;
        try { actual=Protect(tag,false); }
        catch(CryptographicException) { throw Foreign(); }
        if(actual.Length!=expected.Length) throw Foreign();
        for(int i=0;i<actual.Length;++i) if(actual[i]!=expected[i]) throw Foreign();
        return target;
    }

    static bool Apply(string id, string file, Action action) {
#if DISCORD_LAUNCH_TEST
        string running=Store.Running;
#else
        string running=typeof(DiscordLaunch).Assembly.Location;
#endif
        if(id!=ApplicationId || !Safe(file) || !String.Equals(file,running,StringComparison.Ordinal) || !IsFile(file))
            throw new ArgumentException("Для запуска из Discord нужен исходный EXE WitchWare на локальном диске.");
        lock(Gate) using(var store=new Store("discord-"+id, action!=Action.Query)) {
            Entry root=store.Open(0,false), command;
            if(root==null) {
                if(action!=Action.Enable) return false;
                root=store.Open(0,true);
                store.Open(1,true);
                store.Open(2,true);
                command=store.Open(3,true);
                root.SetValue("",Description,RegistryValueKind.String);
                root.SetValue(Url,"",RegistryValueKind.String);
            } else {
                string previous=Owned(store,id,root,out command);
                bool same=Same(previous,file);
                if(action==Action.Query) return same;
                if(!same && IsFile(previous)) throw Foreign();
                if(action==Action.Disable) {
                    store.Remove();
                    store.Commit();
                    return false;
                }
                if(same) return true;
            }
            string text="\""+file+"\"";
            root.SetValue(Owner,Protect(Proof(id,text),true),RegistryValueKind.Binary);
            command.SetValue("",text,RegistryValueKind.String);
            store.Commit();
            return true;
        }
    }

    internal static bool Enabled(string appId,string launcher) {
        try { return Apply(appId,launcher,Action.Query); } catch { return false; }
    }

    internal static void Set(string appId,string launcher,bool enabled) {
        Apply(appId,launcher,enabled ? Action.Enable : Action.Disable);
    }

    internal static void Refresh(string appId,string launcher) {
        try { Apply(appId,launcher,Action.Refresh); } catch { /* Optional, never block startup. */ }
    }

#if !DISCORD_LAUNCH_TEST
    // A single transaction covers the proof and *each* exact key. Concurrent
    // edits/conflicts fail closed. No recursive deletion, HKLM or merged HKCR.
    sealed class Store : IDisposable {
        static readonly IntPtr User = new IntPtr(unchecked((int)0x80000001)); // HKEY_CURRENT_USER
        readonly SafeFileHandle transaction;
        readonly string[] paths;
        readonly Entry[] entries=new Entry[4];
        readonly int rights;

        [DllImport("KtmW32.dll",ExactSpelling=true,SetLastError=true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern SafeFileHandle CreateTransaction(IntPtr security,IntPtr unit,int flags,int level,
                                                       int isolation,int timeout,IntPtr description);
        [DllImport("KtmW32.dll",ExactSpelling=true,SetLastError=true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern bool CommitTransaction(SafeFileHandle tx);
        [DllImport("advapi32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
        static extern int RegOpenKeyTransactedW(IntPtr user,string path,int options,int rights,
                                                out SafeRegistryHandle result,SafeFileHandle tx,IntPtr reserved);
        [DllImport("advapi32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
        static extern int RegCreateKeyTransactedW(IntPtr user,string path,int reserved,IntPtr cls,int options,
            int rights,IntPtr security,out SafeRegistryHandle result,out int disposition,SafeFileHandle tx,IntPtr extra);
        [DllImport("advapi32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
        static extern int RegDeleteKeyTransactedW(IntPtr user,string path,int view,int reserved,SafeFileHandle tx,IntPtr extra);

        internal Store(string scheme,bool write) {
            string root=@"Software\Classes\"+scheme;
            paths=new[]{root,root+@"\shell",root+@"\shell\open",root+@"\shell\open\command"};
            rights=0x20019 | 0x100 | (write ? 2 : 0); // KEY_READ | WOW64_64KEY | optional SET_VALUE
            transaction=CreateTransaction(IntPtr.Zero,IntPtr.Zero,0,0,0,0,IntPtr.Zero);
            if(transaction.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        internal Entry Open(int index,bool create) {
            SafeRegistryHandle handle;
            int mode=0;
            int error=create
                ? RegCreateKeyTransactedW(User,paths[index],0,IntPtr.Zero,0,rights,IntPtr.Zero,
                                          out handle,out mode,transaction,IntPtr.Zero)
                : RegOpenKeyTransactedW(User,paths[index],0,rights,out handle,transaction,IntPtr.Zero);
            if(!create && error==2) return null;
            if(error!=0) throw new Win32Exception(error);
            if(create && mode!=1) { handle.Dispose(); throw Foreign(); } // REG_CREATED_NEW_KEY only
            return entries[index]=Entry.FromHandle(handle,RegistryView.Registry64);
        }

        internal void Remove() {
            for(int i=paths.Length-1;i>=0;--i) {
                entries[i].Dispose();
                entries[i]=null;
                int error=RegDeleteKeyTransactedW(User,paths[i],0x100,0,transaction,IntPtr.Zero);
                if(error!=0) throw new Win32Exception(error);
            }
        }

        internal void Commit() {
            if(!CommitTransaction(transaction)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public void Dispose() {
            foreach(var key in entries) if(key!=null) key.Dispose();
            transaction.Dispose(); // closes last handle and abandons uncommitted changes
        }
    }
#endif
}
