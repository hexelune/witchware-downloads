// Hex3lune's WitchWare. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
// Used only by the isolated, elevated x64 helper. No shell, external DLL path,
// existing adapter handle or persistent route is accepted from a caller.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using Stage = VirtualLanHost.Stage;
using SetupFailure = VirtualLanHost.SetupFailure;

internal sealed partial class VirtualLanAdapter : IDisposable {
    const string Name = "WitchWare LAN";
    const string Resource = "WitchWare.Wintun.dll";
    const string Hash = "E5DA8447DC2C320EDC0FC52FA01885C103DE8C118481F683643CACC3220DAFCE";
    const int DllSize = 427552, Mtu = 4300;
    const ushort Inet = 2;
    const uint System32Only = 0x800;
    readonly object reads = new object(), writes = new object(), cleanup = new object();
    readonly ManualResetEvent stopping = new ManualResetEvent(false);
    readonly IntPtr[] waits = new IntPtr[2];
    volatile bool disposed;
    SafeFileHandle tempLock, directoryLock;
    FileStream dllLock;
    string folder, library;
    IntPtr module, ipHelper, adapter, session;
    End end, close;
    Receive receive;
    Transfer release, send;
    Allocate allocate;

    // Exact x64 layouts from netioapi.h. Keep unused bytes intact when changing
    // the MTU. All address fields are in network byte order, unlike the LUID.
    [StructLayout(LayoutKind.Explicit, Size=28)]
    struct Address {
        [FieldOffset(0)] public ushort Family;
        [FieldOffset(4)] public uint IPv4;
    }
    [StructLayout(LayoutKind.Explicit, Size=168)]
    struct Interface {
        [FieldOffset(0)] public ushort Family;
        [FieldOffset(8)] public ulong Luid;
        [FieldOffset(144)] public uint SitePrefixLength;
        [FieldOffset(152)] public uint NlMtu;
    }
    [StructLayout(LayoutKind.Explicit, Size=80)]
    struct Unicast {
        [FieldOffset(0)] public Address Address;
        [FieldOffset(32)] public ulong Luid;
        [FieldOffset(60)] public byte Prefix;
        [FieldOffset(64)] public int DadState;
    }
    [StructLayout(LayoutKind.Explicit, Size=104)]
    struct Route {
        [FieldOffset(0)] public ulong Luid;
        [FieldOffset(12)] public Address Destination;
        [FieldOffset(40)] public byte Prefix;
    }

    [DllImport("kernel32.dll", ExactSpelling=true, SetLastError=true)]
    static extern bool SetDefaultDllDirectories(uint paths);
    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode, SetLastError=true)]
    static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);
    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode, SetLastError=true)]
    static extern uint GetModuleFileNameW(IntPtr handle, StringBuilder name, int capacity);
    [DllImport("kernel32.dll", ExactSpelling=true, SetLastError=true)]
    static extern IntPtr GetProcAddress(IntPtr handle, string name);
    [DllImport("kernel32.dll", ExactSpelling=true)]
    static extern bool FreeLibrary(IntPtr handle);
    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode, SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security,
                                              uint disposition, uint flags, IntPtr file);
    [DllImport("kernel32.dll", ExactSpelling=true, SetLastError=true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle h, out FileInfoNative info);
    [StructLayout(LayoutKind.Explicit, Size=52)]
    struct FileInfoNative {
        [FieldOffset(0)] public uint Attributes;
        [FieldOffset(40)] public uint Links;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct SecurityAttributes {
        public uint Size;
        public IntPtr Descriptor;
        public int Inherit;
    }
    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool CreateDirectoryW(string path, ref SecurityAttributes attributes);
    [DllImport("kernel32.dll", ExactSpelling=true, SetLastError=true)]
    static extern uint WaitForMultipleObjects(uint count, IntPtr[] handles, bool all, uint timeout);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet=CharSet.Unicode, SetLastError=true)]
    delegate IntPtr Create(string name, string tunnelType, IntPtr requestedGuid);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError=true)]
    delegate IntPtr Start(IntPtr handle, uint capacity);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError=true)]
    delegate IntPtr ReadEvent(IntPtr handle);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError=true)]
    delegate IntPtr Receive(IntPtr handle, out uint size);
    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError=true)]
    delegate IntPtr Allocate(IntPtr handle, uint size);
    delegate void Transfer(IntPtr handle, IntPtr packet);
    delegate void End(IntPtr handle);
    delegate void GetLuid(IntPtr handle, out ulong luid);
    delegate uint IfTable(out IntPtr table);
    delegate uint IpTable(ushort family, out IntPtr table);
    delegate uint IpInterface(ref Interface row);
    delegate void InitAddress(ref Unicast row);
    delegate uint IpAddress(ref Unicast row);
    delegate uint BestRoute(IntPtr luid, uint index, IntPtr source, ref Address destination,
                            uint options, out Route route, out Address bestSource);

    static T Api<T>(IntPtr handle, string name) where T:class {
        IntPtr proc = GetProcAddress(handle, name);
        if(proc == IntPtr.Zero) throw new EntryPointNotFoundException(name);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(proc, typeof(T));
    }
    T Ip<T>(string name) where T:class { return Api<T>(ipHelper, name); }
    static void Check(uint status, Stage step=Stage.Tables) {
        if(status!=0) throw new SetupFailure(step,status);
    }
    static Exception NativeError() { return new Win32Exception(Marshal.GetLastWin32Error()); }

    static IntPtr Load(string path) {
        IntPtr handle = LoadLibraryExW(path, IntPtr.Zero, System32Only);
        if(handle == IntPtr.Zero) throw NativeError();
        StringBuilder loaded = new StringBuilder(512);
        uint n = GetModuleFileNameW(handle, loaded, loaded.Capacity);
        if(n > 0 && n < loaded.Capacity && String.Equals(loaded.ToString(), path, StringComparison.OrdinalIgnoreCase))
            return handle;
        FreeLibrary(handle);
        throw new IOException("Windows выбрала другую библиотеку виртуальной сети.");
    }

    static void CheckHandle(SafeFileHandle handle, bool directory) {
        FileInfoNative info;
        if(!GetFileInformationByHandle(handle, out info)) throw NativeError();
        if((info.Attributes & 0x410) != (directory ? 0x10 : 0) || (!directory && info.Links != 1))
            throw new IOException("Нельзя использовать ссылки для компонентов виртуальной сети.");
    }

    // Open the directory itself, never follow a junction, deny delete/rename.
    static SafeFileHandle PinFolder(string path) {
        SafeFileHandle h = CreateFileW(path, 0x80, 3, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        if(h.IsInvalid) throw NativeError();
        try { CheckHandle(h, true); return h; }
        catch { h.Dispose(); throw; }
    }

    static void MakePrivate(string path) {
        var acl = new DirectorySecurity();
        // Both ownership and inheritance restricted to Administrators / SYSTEM.
        acl.SetSecurityDescriptorSddlForm("O:BAG:BAD:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)");
        var pin = GCHandle.Alloc(acl.GetSecurityDescriptorBinaryForm(), GCHandleType.Pinned);
        try {
            var sa = new SecurityAttributes { Size=(uint)Marshal.SizeOf(typeof(SecurityAttributes)),
                                              Descriptor=pin.AddrOfPinnedObject() };
            // Unlike CreateDirectory in System.IO this fails on an existing path.
            if(!CreateDirectoryW(path, ref sa)) throw NativeError();
        } finally { pin.Free(); }
    }

    static void CheckPrivate(string path) {
        // Even a parent granting DELETE_CHILD must not enable a directory swap
        // between creating the private directory and taking its no-delete lock.
        var acl = Directory.GetAccessControl(path, AccessControlSections.Owner | AccessControlSections.Access);
        var admin = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        if(!admin.Equals(acl.GetOwner(typeof(SecurityIdentifier))) || !acl.AreAccessRulesProtected)
            throw new UnauthorizedAccessException();
        foreach(FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if(!admin.Equals(rule.IdentityReference) && !system.Equals(rule.IdentityReference))
                throw new UnauthorizedAccessException();
    }

    static void Verify(Stream stream) {
        if(stream == null || stream.Length != DllSize) throw new InvalidDataException(Resource);
        using(var sha = SHA256.Create()) {
            if(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") != Hash)
                throw new InvalidDataException("Проверка Wintun не пройдена.");
        }
    }

    void Extract(string system) {
        // Never trust user TEMP/TMP, the current directory or a command-line path.
        string temp = Path.Combine(Path.GetDirectoryName(system), "Temp");
        tempLock = PinFolder(temp);
        string dir = Path.Combine(temp, "WitchWare-" + Guid.NewGuid().ToString("N"));
        MakePrivate(dir);
        folder = dir;
        directoryLock = PinFolder(folder);
        CheckPrivate(folder);
        string path = Path.Combine(folder, "wintun.dll");
        using(Stream src = typeof(VirtualLanAdapter).Assembly.GetManifestResourceStream(Resource)) {
            Verify(src);
            src.Position = 0;
            using(var dst = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                library = path;
                src.CopyTo(dst);
            }
        }
        // Pin the verified image against writes, renames and deletion through unload.
        dllLock = new FileStream(library, FileMode.Open, FileAccess.Read, FileShare.Read);
        CheckHandle(dllLock.SafeFileHandle, false);
        Verify(dllLock);
        module = Load(library);
    }

    static void CheckPair(byte[] a, byte[] b) {
        if(a == null || b == null || a.Length != 4 || b.Length != 4 ||
           a[0] != 10 || b[0] != 10 || a[1] != 221 || b[1] != 221 ||
           a[2] != b[2] || (a[3] ^ b[3]) != 3 || ((a[3] & 3) != 1 && (a[3] & 3) != 2))
            throw new ArgumentException("Некорректная пара адресов WitchWare LAN.");
    }

    // A route conflicts if any part of our /30 overlaps a specific existing
    // network. The ordinary default route never reserves a private subnet.
    static bool Overlap(uint local, uint address, int prefix) {
        if(prefix == 0) return false;
        if(prefix < 0 || prefix > 32) throw new InvalidDataException();
        int difference = System.Net.IPAddress.NetworkToHostOrder(unchecked((int)(local ^ address)));
        return (unchecked((uint)difference) >> (32 - Math.Min(30, prefix))) == 0;
    }
    void CheckFree(uint local) {
        CheckTables(local,Ip<IfTable>("GetIfTable2"),Ip<IpTable>("GetUnicastIpAddressTable"),
                    Ip<IpTable>("GetIpForwardTable2"),Ip<End>("FreeMibTable"));
    }
    static void CheckTables(uint local, IfTable interfaces, IpTable addresses, IpTable routes, End free) {
        IntPtr table;
        Check(interfaces(out table));
        try {
            // MIB_IF_TABLE2.Table starts at offset 8, alias is WCHAR[257].
            int count = Marshal.ReadInt32(table);
            for(int i = 0; i < count; ++i) {
                IntPtr alias = IntPtr.Add(table, checked(8 + i * 1352 + 28));
                if(String.Equals(Name, Marshal.PtrToStringUni(alias, 257).Split('\0')[0], StringComparison.OrdinalIgnoreCase))
                    throw new SetupFailure(Stage.AdapterExists);
            }
        } finally { free(table); }
        Check(addresses(Inet,out table));
        try {
            int count = Marshal.ReadInt32(table);
            for(int i = 0; i < count; ++i) {
                IntPtr p = IntPtr.Add(table, checked(8 + i * 80));
                var row = (Unicast)Marshal.PtrToStructure(p, typeof(Unicast));
                if(Overlap(local,row.Address.IPv4,32)) throw new SetupFailure(Stage.LocalAddress);
            }
        } finally { free(table); }
        Check(routes(Inet,out table));
        try {
            int count = Marshal.ReadInt32(table);
            bool specific=false;
            for(int i = 0; i < count; ++i) {
                IntPtr p = IntPtr.Add(table, checked(8 + i * 104));
                var row = (Route)Marshal.PtrToStructure(p, typeof(Route));
                if(!Overlap(local,row.Destination.IPv4,row.Prefix)) continue;
                // Every possible room lives in the same /16. A new code will
                // never help with a covering route, including a split default.
                if(row.Prefix<=16) throw new SetupFailure(Stage.CoveringRoute);
                specific=true;
            }
            if(specific) throw new SetupFailure(Stage.SpecificRoute);
        } finally { free(table); }
    }

    void Configure(ulong luid, uint local, uint remote) {
        ConfigureIPv4(luid,local,remote,Ip<IpInterface>("GetIpInterfaceEntry"),
            Ip<IpInterface>("SetIpInterfaceEntry"),Ip<InitAddress>("InitializeUnicastIpAddressEntry"),
            Ip<IpAddress>("CreateUnicastIpAddressEntry"),Ip<IpAddress>("GetUnicastIpAddressEntry"),
            Ip<BestRoute>("GetBestRoute2"),Thread.Sleep);
    }

    static bool Pending(uint status) {
        // ERROR_FILE_NOT_FOUND, ERROR_NOT_READY, ERROR_NOT_FOUND, ERROR_RETRY.
        return status==2 || status==21 || status==1168 || status==1237;
    }

    static void ConfigureIPv4(ulong luid,uint local,uint remote,IpInterface get,IpInterface set,
                              InitAddress init,IpAddress create,IpAddress read,BestRoute best,Action<int> sleep) {
        if(luid==0) throw new SetupFailure(Stage.WrongInterface);
        // Wintun can exist before its IPv4 row is queryable. Always use a new
        // lookup key and never write a row obtained for another interface.
        bool mtuSet=false;
        for(int attempt=0;;attempt++) {
            var nic=new Interface {Family=Inet,Luid=luid};
            uint result=get(ref nic);
            Stage stage=mtuSet ? Stage.ReadMtu : Stage.Interface;
            if(result==0) {
                if(nic.Luid!=luid || nic.Family!=Inet) throw new SetupFailure(Stage.WrongInterface);
                if(nic.NlMtu==Mtu) break;
                if(!mtuSet) {
                    nic.SitePrefixLength=0; // required by SetIpInterfaceEntry for IPv4
                    nic.NlMtu=Mtu;
                    stage=Stage.SetMtu;
                    result=set(ref nic);
                    if(result==0) { mtuSet=true; continue; }
                }
            }
            if(attempt>=50 || (result!=0 && !Pending(result)))
                throw new SetupFailure(result==0 ? Stage.MtuTimeout : stage,result);
            sleep(100);
        }

        var addr = new Unicast();
        init(ref addr);
        addr.Luid = luid;
        addr.Address = new Address { Family=Inet, IPv4=local };
        addr.Prefix = 30;
        for(int attempt=0;;attempt++) {
            var request=addr;
            uint status=create(ref request);
            if(status==0) break;
            if(status==5010 || status==183) throw new SetupFailure(Stage.AddressExists);
            if(!Pending(status)) throw new SetupFailure(Stage.AddAddress,status);
            if(attempt>=20) throw new SetupFailure(Stage.AddressTimeout,status);
            sleep(100);
        }

        // DAD and connected-route creation are asynchronous. Verify the actual
        // source and LUID without sending traffic or installing another route.
        for(int attempt=0;;attempt++) {
            var row = addr;
            uint status = read(ref row);
            Stage stage=Stage.ReadAddress;
            if(status==0) {
                if(row.Luid!=luid || row.Address.Family!=Inet || row.Address.IPv4!=local || row.Prefix!=30)
                    throw new SetupFailure(Stage.ReadAddress);
                if(row.DadState==2) throw new SetupFailure(Stage.Duplicate); // IpDadStateDuplicate
                stage=row.DadState==1 ? Stage.DadPending : Stage.ReadAddress;
            }
            if(status==0 && row.DadState==4) { // IpDadStatePreferred
                Route route;
                Address source;
                Address dest=new Address {Family=Inet,IPv4=remote};
                // Ask for the OS-selected route, not a result constrained to
                // our adapter. Otherwise a conflicting route could go unnoticed.
                status=best(IntPtr.Zero,0,IntPtr.Zero,ref dest,0,out route,out source);
                if(status==0 && route.Luid==luid && route.Prefix==30 && route.Destination.Family==Inet &&
                   route.Destination.IPv4==(local & 0xfcffffffu) && source.Family==Inet && source.IPv4==local)
                    return;
                stage=status==0 ? Stage.WrongRoute : Stage.FindRoute;
            }
            // ERROR_NETWORK_UNREACHABLE can precede the connected /30 route.
            if(status!=0 && !Pending(status) && !(stage==Stage.FindRoute && status==1231))
                throw new SetupFailure(stage,status);
            if(attempt>=80)
                throw new SetupFailure(status!=0 && stage==Stage.ReadAddress ? Stage.AddressTimeout : stage,status);
            sleep(100);
        }
    }

    public VirtualLanAdapter(byte[] local, byte[] remote) {
        CheckPair(local, remote);
        uint self = BitConverter.ToUInt32(local, 0), peer = BitConverter.ToUInt32(remote, 0);
        if(!Environment.Is64BitProcess || Environment.OSVersion.Platform != PlatformID.Win32NT)
            throw new PlatformNotSupportedException("Для WitchWare LAN нужна Windows x64.");
        using(WindowsIdentity identity = WindowsIdentity.GetCurrent()) {
            if(!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                throw new UnauthorizedAccessException("Для создания адаптера WitchWare LAN нужны права администратора.");
        }
        try {
            // This process is dedicated to the adapter. Restrict even delayed
            // native dependency loads to System32, excluding CWD and PATH.
            if(!SetDefaultDllDirectories(System32Only)) throw NativeError();
            string system = Environment.SystemDirectory;
            ipHelper = Load(Path.Combine(system, "iphlpapi.dll"));
            CheckFree(self);
            Extract(system);
            close = Api<End>(module, "WintunCloseAdapter");
            end = Api<End>(module, "WintunEndSession");
            receive = Api<Receive>(module, "WintunReceivePacket");
            release = Api<Transfer>(module, "WintunReleaseReceivePacket");
            allocate = Api<Allocate>(module, "WintunAllocateSendPacket");
            send = Api<Transfer>(module, "WintunSendPacket");
            adapter = Api<Create>(module, "WintunCreateAdapter")(Name, "WitchWare", IntPtr.Zero);
            if(adapter == IntPtr.Zero) throw new SetupFailure(Stage.CreateAdapter,(uint)Marshal.GetLastWin32Error());
            ulong luid;
            Api<GetLuid>(module, "WintunGetAdapterLUID")(adapter, out luid);
            session = Api<Start>(module, "WintunStartSession")(adapter, 0x400000);
            if(session == IntPtr.Zero) throw new SetupFailure(Stage.StartSession,(uint)Marshal.GetLastWin32Error());
            waits[0] = stopping.SafeWaitHandle.DangerousGetHandle();
            waits[1] = Api<ReadEvent>(module, "WintunGetReadWaitEvent")(session);
            if(waits[1] == IntPtr.Zero) throw new SetupFailure(Stage.StartSession,(uint)Marshal.GetLastWin32Error());
            Configure(luid, self, peer);
        } catch { Dispose(); throw; }
    }

    static bool IPv4(byte[] data) {
        return data != null && data.Length >= 20 && data.Length <= Mtu &&
            data[0] >= 0x45 && data[0] <= 0x4f && (data[0] & 15) * 4 <= data.Length &&
            (data[2] << 8 | data[3]) == data.Length;
    }

    public byte[] Read(int timeoutMs, WaitHandle interrupt = null) {
        if(timeoutMs < -1) throw new ArgumentOutOfRangeException("timeoutMs");
        lock(reads) {
            var elapsed = Stopwatch.StartNew();
            var events = waits;
            if(interrupt != null)
                events = new IntPtr[]{waits[0], waits[1], interrupt.SafeWaitHandle.DangerousGetHandle()};
            while(!disposed) {
                uint n;
                IntPtr buffer = receive(session, out n);
                if(buffer != IntPtr.Zero) {
                    try {
                        if(n >= 20 && n <= Mtu && (Marshal.ReadByte(buffer) >> 4) == 4) {
                            byte[] bytes = new byte[n];
                            Marshal.Copy(buffer, bytes, 0, (int)n);
                            if(IPv4(bytes)) return bytes;
                        }
                    } finally { release(session, buffer); }
                    if(timeoutMs >= 0 && elapsed.ElapsedMilliseconds >= timeoutMs) return null;
                    continue;
                }
                int error = Marshal.GetLastWin32Error();
                if(error != 259) throw new Win32Exception(error); // ERROR_NO_MORE_ITEMS
                long remaining = timeoutMs - elapsed.ElapsedMilliseconds;
                if(timeoutMs >= 0 && remaining <= 0) return null;
                uint wait = WaitForMultipleObjects((uint)events.Length, events, false, timeoutMs < 0 ? uint.MaxValue : (uint)remaining);
                GC.KeepAlive(interrupt);
                if(wait == 0 || wait == 2 || wait == 258) return null; // stop, pipe or timeout
                if(wait != 1) throw NativeError();
            }
            return null;
        }
    }

    public void Write(byte[] ipv4) {
        if(!IPv4(ipv4)) throw new ArgumentException("Ожидается IPv4-пакет.", "ipv4");
        lock(writes) {
            if(disposed) throw new ObjectDisposedException("VirtualLanAdapter");
            IntPtr buffer = allocate(session, (uint)ipv4.Length);
            if(buffer == IntPtr.Zero) {
                int error = Marshal.GetLastWin32Error();
                if(error == 111) return; // transient ring overflow, drop this datagram
                throw new Win32Exception(error);
            }
            Marshal.Copy(ipv4, 0, buffer, ipv4.Length);
            send(session, buffer);
        }
    }

    public void Dispose() {
        lock(cleanup) {
            if(disposed) return;
            disposed = true;
            stopping.Set();
            lock(reads) lock(writes) {
                if(session != IntPtr.Zero) end(session); // also owns waits[1]
                if(adapter != IntPtr.Zero) close(adapter); // removes only our new adapter
                if(module != IntPtr.Zero) FreeLibrary(module);
                if(ipHelper != IntPtr.Zero) FreeLibrary(ipHelper);
                stopping.Dispose();
                if(dllLock != null) dllLock.Dispose();
                if(library != null) {
                    try { File.Delete(library); }
                    catch(IOException) {} catch(UnauthorizedAccessException) {}
                }
                if(directoryLock != null) directoryLock.Dispose();
                if(folder != null) {
                    try { Directory.Delete(folder, false); }
                    catch(IOException) {} catch(UnauthorizedAccessException) {}
                }
                if(tempLock != null) tempLock.Dispose();
            }
        }
    }
}
