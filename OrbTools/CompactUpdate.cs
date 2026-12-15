// Hex3lune's WitchWare. AGPL-3.0 with the terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

internal sealed partial class OrbitalsPC {
    internal sealed partial class Release {
        // Only a hint for choosing byte ranges. Authenticity is always checked
        // against the SHA-256 of the entire release before staging a new EXE.
        const int PackNoteSize=94, TailBytes=4*1024*1024;
        internal delegate void Part(long start,long count,Stream output,Action<int> progress);

        sealed class Pack {
            internal long Start,Size;
            internal string Hash;
        }
        static Pack Locate(byte[] bytes,int end,long offset) {
            int p=end-PackNoteSize;
            if(p<22 || bytes[p-2]!=PackNoteSize || bytes[p-1]!=0 ||
               BitConverter.ToUInt32(bytes,p-22)!=0x06054b50)return null;
            var mark=Regex.Match(Encoding.ASCII.GetString(bytes,p,PackNoteSize),
                @"\AWWPACK1:([0-9]{10}):([0-9]{10}):([a-f0-9]{64})\z");
            if(!mark.Success)return null;
            long local=Int64.Parse(mark.Groups[1].Value),size=Int64.Parse(mark.Groups[2].Value);
            long directory=BitConverter.ToUInt32(bytes,p-22+16);
            long basePos=offset+p-22-directory-BitConverter.ToUInt32(bytes,p-22+12);
            if(basePos<0 || size<TailBytes*2 || local+size>directory)return null;
            return new Pack{Start=basePos+local,Size=size,Hash=mark.Groups[3].Value};
        }

        static void CopyBytes(Stream input,Stream output,long left,CancellationToken stop) {
            byte[] buffer=new byte[128*1024];
            while(left>0) {
                stop.ThrowIfCancellationRequested();
                int n=input.Read(buffer,0,(int)Math.Min(buffer.Length,left));
                if(n<=0)throw new EndOfStreamException();
                output.Write(buffer,0,n);
                left-=n;
            }
        }

        // Fetch the tail first. It contains the ZIP comment and the small PE
        // resources following Kit.zip. Reuse only the common, contiguous block.
        internal static bool TryCompact(Stream local,Stream output,long size,string sha,Part read,
                                        CancellationToken stop,Action<int> progress) {
            if(local==null || !local.CanSeek || local.Length<116 || size>MaxExe ||
               size<3*TailBytes || output.Length!=0)return false;
            stop.ThrowIfCancellationRequested();
            var end=new byte[116];
            local.Position=local.Length-end.Length;
            using(var buf=new MemoryStream(end))CopyBytes(local,buf,end.Length,stop);
            var own=Locate(end,end.Length,local.Length-end.Length);
            if(own==null)return false;
            long split=size-TailBytes;
            using(var tail=new MemoryStream(TailBytes)) {
                read(split,TailBytes,tail,null);
                if(tail.Length!=TailBytes)return false;
                byte[] data=tail.GetBuffer();
                Pack next=null;
                for(int p=TailBytes-PackNoteSize;p>=22;p--) {
                    if(data[p]!='W' || data[p+1]!='W')continue;
                    var candidate=Locate(data,p+PackNoteSize,split);
                    if(candidate==null || candidate.Size!=own.Size || candidate.Hash!=own.Hash ||
                       candidate.Start<2 || candidate.Start>=split || candidate.Start+candidate.Size<split)continue;
                    next=candidate;
                    break;
                }
                if(next==null)return false;
                stop.ThrowIfCancellationRequested();
                read(0,next.Start,output,progress==null?null:(Action<int>)(n=>progress(n*90/100)));
                if(output.Length!=next.Start)return false;
                local.Position=own.Start;
                CopyBytes(local,output,split-next.Start,stop);
                tail.Position=0;
                CopyBytes(tail,output,TailBytes,stop);
                stop.ThrowIfCancellationRequested();
                if(output.Length!=size || Fingerprint(output)!=sha)return false;
                if(progress!=null)progress(100);
                return true;
            }
        }

        void FetchLauncher(Fetch fetch,Stream output,string sha,CancellationToken stop,Action<int> progress) {
            if(fetch==GitHub) {
                try {
                    using(var kit=Assembly.GetExecutingAssembly().GetManifestResourceStream("Kit.zip")) {
                        Part read=(at,count,dst,report)=>GitHubRequest(exe.browser_download_url,count,dst,stop,report,at,exe.size);
                        if(TryCompact(kit,output,exe.size,sha,read,stop,progress))return;
                    }
                } catch(WebException) { }
                  catch(InvalidDataException) { }
                  catch(IOException) { }
                // One ordinary full download on missing Range support, a different
                // compiler set, or a corrupt local block. Cancellation never retries.
                stop.ThrowIfCancellationRequested();
                output.SetLength(0);
                output.Position=0;
                if(progress!=null)progress(0);
            }
            fetch(exe.browser_download_url,exe.size,output,stop,progress);
        }
    }
}
