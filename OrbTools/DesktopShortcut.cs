// Hex3lune's WitchWare. AGPL-3.0 with the terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

internal sealed partial class OrbitalsPC {
    internal static class DesktopShortcut {
        const string Title="Hex3lune's WitchWare";
        const string Marker=Title+" · Ярлык лаунчера";
        const int Capacity=32768;

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink {}

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW {
            void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int count,IntPtr data,uint flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder text,int count);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir,int count);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder args,int count);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short key);
            void SetHotkey(short key);
            void GetShowCmd(out int command);
            void SetShowCmd(int command);
            void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int count,out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path,int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path,uint reserved);
            void Resolve(IntPtr window,uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
        }

        static bool Same(string a,string b) {
            return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);
        }

        // Inspect the stored fields only. Windows may already have tracked the moved
        // EXE but left the icon or working directory pointing at the old location.
        static bool Matches(string path,string exe,string previous=null) {
            var link=(IShellLinkW)new ShellLink();
            try {
                var file=new FileInfo(path);
                if(!file.Exists || (file.Attributes&FileAttributes.ReparsePoint)!=0 ||
                   file.Length<76 || file.Length>1024*1024)return false;
                ((IPersistFile)link).Load(path,0);
                var field=new StringBuilder(Capacity);
                link.GetPath(field,Capacity,IntPtr.Zero,4); // SLGP_RAWPATH
                string target=field.ToString();
                link.GetArguments(field.Clear(),Capacity);
                if(field.Length!=0)return false;
                link.GetWorkingDirectory(field.Clear(),Capacity);
                string work=field.ToString(),dir=Path.GetDirectoryName(exe);
                int index;
                link.GetIconLocation(field.Clear(),Capacity,out index);
                string icon=field.ToString();
                if(index!=0)return false;
                bool current=Same(target,exe) && Same(icon,exe) && Same(work,dir);
                if(previous==null)return current;
                if(current || (!Same(target,exe) && !Same(target,previous)) ||
                   (!Same(icon,exe) && !Same(icon,previous)) ||
                   (!Same(work,dir) && !Same(work,Path.GetDirectoryName(previous))))return false;
                // Reusing an equivalent link is safe. Changing one additionally
                // requires our marker and the unmodified default launch settings.
                link.GetDescription(field.Clear(),Capacity);
                short key;
                int show;
                link.GetHotkey(out key);
                link.GetShowCmd(out show);
                return field.ToString()==Marker && key==0 && show==1;
            } catch(COMException) { return false; }
              catch(IOException) { return false; }
              catch(UnauthorizedAccessException) { return false; }
            finally { Marshal.FinalReleaseComObject(link); }
        }

        static string Find(string desktop,string exe,string previous,out string candidate) {
            // Check all our numbered names before reusing a gap. A foreign, broken or
            // outdated shortcut may belong to another installation. Leave it intact.
            var names=new HashSet<string>(Directory.GetFileSystemEntries(desktop,Title+"*.lnk"),
                                          StringComparer.OrdinalIgnoreCase);
            candidate=null;
            for(int i=1;i<=100;i++) {
                string path=Path.Combine(desktop,Title+(i==1?"":" ("+i+")")+".lnk");
                if(names.Contains(path)) {
                    if(Matches(path,exe))return path;
                    if(previous!=null && candidate==null && Matches(path,exe,previous))candidate=path;
                } else if(previous==null && candidate==null)candidate=path;
            }
            return null;
        }

        static void Save(string path,string exe,string previous) {
            string temp=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+".lnk");
            using(File.Open(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {}
            try {
                var link=(IShellLinkW)new ShellLink();
                try {
                    link.SetPath(exe);
                    link.SetWorkingDirectory(Path.GetDirectoryName(exe));
                    link.SetIconLocation(exe,0);
                    link.SetDescription(Marker);
                    ((IPersistFile)link).Save(temp,true);
                } finally { Marshal.FinalReleaseComObject(link); }
                if(!Matches(temp,exe))throw new IOException("Не удалось проверить ярлык.");
                if(previous==null)File.Move(temp,path); // No overwrite on a concurrent creation.
                else {
                    // Revalidate after saving. Replace cannot recreate a deleted link.
                    if(!Missing(previous) || !Matches(path,exe,previous))return;
                    File.Replace(temp,path,null);
                }
                temp=null;
            } finally { if(temp!=null && File.Exists(temp))File.Delete(temp); }
        }

        internal static string Create(string exe,string desktop) {
            if(String.IsNullOrWhiteSpace(desktop) || !Directory.Exists(desktop))
                throw new DirectoryNotFoundException("Не найдена папка рабочего стола.");
            desktop=Path.GetFullPath(desktop);
            exe=Path.GetFullPath(exe);
            if(!File.Exists(exe) || !Same(Path.GetExtension(exe),".exe"))
                throw new FileNotFoundException("Не найден файл лаунчера.",exe);
            string free;
            string existing=Find(desktop,exe,null,out free);
            if(existing!=null)return existing;
            if(free==null)throw new IOException("Все имена ярлыков заняты.");
            Save(free,exe,null);
            return free;
        }

        // A disconnected drive or denied access is not evidence that the EXE moved.
        static bool Missing(string path) {
            var drive=new DriveInfo(Path.GetPathRoot(path));
            if((drive.DriveType!=DriveType.Fixed && drive.DriveType!=DriveType.Removable) || !drive.IsReady)
                return false;
            try {File.GetAttributes(path);return false;}
            catch(FileNotFoundException) {return true;}
            catch(DirectoryNotFoundException) {return true;}
            catch(UnauthorizedAccessException) {return false;}
            catch(IOException) {return false;}
        }

        internal static void Refresh(string exe,string desktop,string previousExe) {
            if(String.IsNullOrWhiteSpace(previousExe) || Same(exe,previousExe) ||
               previousExe.Length<4 || previousExe[1]!=':' || previousExe[2]!='\\' ||
               !Same(Path.GetExtension(previousExe),".exe") || !Directory.Exists(desktop) ||
               !File.Exists(exe) || !Same(Path.GetExtension(exe),".exe"))return;
            exe=Path.GetFullPath(exe);
            previousExe=Path.GetFullPath(previousExe);
            if(Same(exe,previousExe) || !Missing(previousExe))return;
            string stale;
            if(Find(Path.GetFullPath(desktop),exe,previousExe,out stale)==null && stale!=null)
                Save(stale,exe,previousExe);
        }
    }
}
