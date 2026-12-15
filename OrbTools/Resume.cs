// Hex3lune's Witchware. AGPL-3.0 with the terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    // Keep only the selected source. Never replay a command, progress percentage
    // or a claim that some step was complete from a file in the install directory.
    static readonly byte[] ResumeContext=Encoding.UTF8.GetBytes("Hex3lune.Witchware.Orbitals.1");
    static string ResumeFile { get {return Path.Combine(Root,".witchware-install");} }
    bool pauseRequested,closeAfterPause,canPauseChild;
    string pendingSource;
    static string ReadPending() {
        try {
            var file=new FileInfo(ResumeFile);
            if(!file.Exists || file.Length<32 || file.Length>32768 ||
               (file.Attributes&FileAttributes.ReparsePoint)!=0)return null;
            byte[] data=ProtectedData.Unprotect(File.ReadAllBytes(file.FullName),ResumeContext,DataProtectionScope.CurrentUser);
            var path=new UTF8Encoding(false,true).GetString(data);
            if(path=="")return "";
            if(path.Length>4096 || path.IndexOfAny(Path.GetInvalidPathChars())>=0 ||
               !Path.IsPathRooted(path) || path.StartsWith(@"\\",StringComparison.Ordinal) ||
               !Path.GetExtension(path).Equals(".nup",StringComparison.OrdinalIgnoreCase))return null;
            return Path.GetFullPath(path);
        } catch(Exception ex) {
            if(ex is IOException || ex is CryptographicException || ex is ArgumentException ||
               ex is UnauthorizedAccessException || ex is NotSupportedException)return null;
            throw;
        }
    }

    void RememberInstall(string source) {
        string path=ResumeFile;
        CheckRecoveryPath(path);
        byte[] bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(source??""),ResumeContext,DataProtectionScope.CurrentUser);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".part";
        try {
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                f.Write(bytes,0,bytes.Length);
                f.Flush(true);
            }
            if(File.Exists(path))File.Replace(tmp,path,null);
            else File.Move(tmp,path);
            pendingSource=source??"";
        } finally { if(File.Exists(tmp))File.Delete(tmp); }
    }

    void ForgetInstall() {
        pendingSource=null;
        try {
            CheckRecoveryPath(ResumeFile);
            File.Delete(ResumeFile);
        } catch(IOException ex) { Line(ex.Message); }
          catch(UnauthorizedAccessException ex) { Line(ex.Message); }
    }

    void ResumeOnOpen() {
        if(preview || working || pendingSource==null || IsDisposed)return;
        if(HasGameData() || File.Exists(pendingSource))Run("install");
        else InstallPage();
    }

    void PauseInstall(bool closing) {
        if(!working || action!="install")return;
        closeAfterPause|=closing;
        if(!pauseRequested){
            pauseRequested=true;
            cancel.Enabled=false;
            setupProgress.Cancelling();
            if(canPauseChild)Reply("!cancel");
        }
        title.Text="Ставлю на паузу";
        hint.Text=closing?"Завершаю безопасную запись файлов. Окно закроется само. При следующем запуске продолжу установку.":
            "Дождитесь остановки. Лаунчер проверит сохранённые файлы при продолжении установки.";
    }
}
