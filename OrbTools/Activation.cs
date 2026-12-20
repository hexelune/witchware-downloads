// Hex3lune's WitchWare. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    // Offline, per Windows user. No universal password, private signing key or
    // GitHub credential. Only hashes of independent high-entropy grants are public.
    const string ActivationSetting="ActivationV1";
    static readonly byte[] ActivationContext=Encoding.ASCII.GetBytes("Hex3lune/WitchWare/activate/v1");
    static readonly string[] Grants={
        "RcA7q37/ui4R7FsLSxfW/TfNYuC310LcFvyZA9UdmhY=",
        "PJBWWXV6LsYkqvmMq+ei4qcr9G7CIeIrPOO4QkPJ660=",
        "FXmgd0fP3v7q6QWxA2drwN4b893eve3e+bgcA6dE/FM=",
        "MMDgc+OJPsC1PSYVK6mojtUP+7DAj94H6BfCVm1UTKo="
    };

    static bool MatchesGrant(byte[] data) {
        if(data==null || data.Length!=39)return false;
        using(var sha=SHA256.Create()){
            byte[] fingerprint=sha.ComputeHash(data);
            int found=0;
            foreach(string encoded in Grants){
                byte[] allowed=Convert.FromBase64String(encoded);
                if(allowed.Length!=fingerprint.Length)return false;
                int mismatch=0;
                for(int i=0;i<fingerprint.Length;i++)mismatch|=allowed[i]^fingerprint[i];
                found|=(mismatch-1)>>31;
            }
            return found!=0;
        }
    }

    static bool IsActivated() {
        byte[] data=null;
        try {
            string saved=Stored("",ActivationSetting);
            if(String.IsNullOrEmpty(saved) || saved.Length>8192)return false;
            data=ProtectedData.Unprotect(Convert.FromBase64String(saved),ActivationContext,DataProtectionScope.CurrentUser);
            return MatchesGrant(data);
        } catch {return false;}
        finally {if(data!=null)Array.Clear(data,0,data.Length);}
    }
    static bool AcceptActivation(string raw) {
        if(String.IsNullOrWhiteSpace(raw) || raw.Length>128)return false;
        string value=raw.Trim().Replace("-","").Replace(" ","").ToUpperInvariant();
        if(!Regex.IsMatch(value,@"\AWW1[A-HJ-NP-Z2-9]{36}\z"))return false;
        var data=Encoding.ASCII.GetBytes(value);
        try {
            if(!MatchesGrant(data))return false;
            var blob=ProtectedData.Protect(data,ActivationContext,DataProtectionScope.CurrentUser);
            Store("",ActivationSetting,Convert.ToBase64String(blob));
            return IsActivated();
        } catch {return false;}
        finally {Array.Clear(data,0,data.Length);}
    }
    bool EnsureActivation(bool update,Form parent=null) {
        if(preview || working)return false;
        if(IsActivated())return true;
        using(var prompt=new ActivationWindow(this,update)){
            return prompt.ShowDialog(parent??this)==DialogResult.OK && IsActivated();
        }
    }
}
