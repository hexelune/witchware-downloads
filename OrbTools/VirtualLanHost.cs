// Hex3lune's WitchWare. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Security.Principal;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// Separate privileged process: no Internet sockets, game directory, configuration
// files, session keys or general-purpose commands. The user approves it via UAC.
// The pipe can pass only the active profile's UDP payload, never an IP packet.
internal static class VirtualLanHost {
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint id);
    public const string Mode="--witchware-game-adapter";

    // Keep the one-byte handshake compatible with installed launchers. Only the
    // fixed stage and an allowlisted Windows result cross the privilege boundary.
    // Never pass a system message, address, interface name or file path.
    internal enum Stage : byte {
        Tables=5, AdapterExists=6, LocalAddress=7, SpecificRoute=8, CoveringRoute=9,
        Interface=10, WrongInterface=11, SetMtu=12, ReadMtu=13, AddAddress=14,
        AddressExists=15, ReadAddress=16, Duplicate=17, DadPending=18,
        FindRoute=19, WrongRoute=20, CreateAdapter=21, StartSession=22,
        MtuTimeout=23, AddressTimeout=24
    }
    internal sealed class SetupFailure : InvalidOperationException {
        internal readonly Stage Step;
        internal readonly uint Status;
        internal SetupFailure(Stage step, uint status=0) { Step=step; Status=status; }
    }
    internal static byte FailureCode(Exception e) {
        var failure=e as SetupFailure;
        var native=e as Win32Exception;
        uint status=failure!=null ? failure.Status : native!=null ? unchecked((uint)native.NativeErrorCode) : 0u;
        if(e is UnauthorizedAccessException || status==5) return 2;
        if(failure==null) return 4;
        // Low five bits: stage. Upper bits: index into the fixed status list
        // mirrored by _WINDOWS_CODES in virtual_lan.py.
        uint[] codes={0,2,21,50,87,1168,1231,1237};
        int index=Array.IndexOf(codes,status);
        return (byte)((int)failure.Step | (Math.Max(0,index)<<5));
    }

    public static int Run(string[] args) {
        uint pid;
        int role,subnet;
        Guid id;
        if(args.Length!=6 || args[0]!=Mode || !uint.TryParse(args[1],out pid) || pid==0 ||
           !Guid.TryParseExact(args[2],"N",out id) || args[3]!="orbitals" ||
           !int.TryParse(args[4],out role) || !int.TryParse(args[5],out subnet))return 2;
        try {
            var profile=new VirtualLanPackets(args[3],role,subnet);
            using(var identity=WindowsIdentity.GetCurrent())
                if(!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))return 3;
            return Connect(pid,id,profile);
        } catch {return 4;}
    }

    internal static int Connect(uint pid,Guid id,VirtualLanPackets profile) {
        using(var stream=new NamedPipeClientStream(".","WitchWare.Game."+id.ToString("N"),
                PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous)) {
            stream.Connect(5000);
            uint owner;
            if(!GetNamedPipeServerProcessId(stream.SafePipeHandle,out owner)||owner!=pid)return 5;
            stream.ReadMode=PipeTransmissionMode.Message;
            // Do not touch the adapter until the launcher has checked this process ID.
            var hello=new byte[1];
            var handshake=stream.BeginRead(hello,0,1,null,null);
            if(!handshake.AsyncWaitHandle.WaitOne(6000) || stream.EndRead(handshake)!=1 ||
               hello[0]!=1 || !stream.IsMessageComplete)return 6;
            bool started=false;
            try {
                using(var device=new VirtualLanAdapter(profile.Local,profile.Remote)) {
                    var ready=new byte[]{1};
                    stream.Write(ready,0,1);
                    started=true;
                    return Forward(stream,profile,device);
                }
            } catch(Exception e) {
                if(!started) {
                    try {stream.Write(new byte[]{FailureCode(e)},0,1);} catch(IOException) {}
                }
                return 7;
            }
        }
    }

    static int Forward(NamedPipeClientStream stream,VirtualLanPackets profile,VirtualLanAdapter device) {
        // Queue one overlapped read. A closed pipe always releases the local adapter.
        var buffer=new byte[4164];
        IAsyncResult pending=null;
        try {
            while(stream.IsConnected) {
                if(pending==null)pending=stream.BeginRead(buffer,0,buffer.Length,null,null);
                if(pending.IsCompleted) {
                    int n=stream.EndRead(pending);
                    pending=null;
                    if(n<1||!stream.IsMessageComplete)return 0;
                    var payload=new byte[n];
                    Buffer.BlockCopy(buffer,0,payload,0,n);
                    byte[] frame=profile.Inbound(payload);
                    if(frame!=null)device.Write(frame);
                }
                // Wake on either the Wintun event or a pipe message. A polling
                // timeout can otherwise add a Windows timer tick to each input.
                byte[] raw=pending==null?device.Read(0):device.Read(250,pending.AsyncWaitHandle);
                if(raw==null)continue;
                byte[] outgoing=profile.Outbound(raw);
                if(outgoing==null)continue;
                var writing=stream.BeginWrite(outgoing,0,outgoing.Length,null,null);
                if(!writing.IsCompleted && !writing.AsyncWaitHandle.WaitOne(2500))return 8;
                stream.EndWrite(writing);
            }
        } catch(IOException) {return 0;}
        return 0;
    }
}
