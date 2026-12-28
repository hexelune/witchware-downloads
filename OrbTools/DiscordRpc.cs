// Local Discord Desktop IPC for the Windows launcher. No SDK, token or network.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;
using Fields = System.Collections.Generic.Dictionary<string, object>;

internal sealed class DiscordRpc : IDisposable
{
    const int MaxBody = 65536;
    const int SubscribeAttempts = 3;
    const int Handshake = 0, Frame = 1, Close = 2, Ping = 3, Pong = 4;
    const string RoomPrefix = "WWQ1-";
    const string ArmyPrefix = "WWA1-";
#if DISCORD_RPC_MOCK
    // The test binary can only connect to a fresh, private server in its own test.
    internal static readonly string MockName = "Orbitals-CSharp-Mock-" + Guid.NewGuid().ToString("N");
    internal bool MockSignedServer = true;
    internal int ClaimMs = 5000;
    const int PollMs = 5, UpdateMs = 15, RetryMs = 80, RejectMs = 120, TimeoutMs = 1000;
    const int SubscribeRetryMs = 100;
#else
    const int ClaimMs = 5000;
    const int PollMs = 200, UpdateMs = 3000, RetryMs = 8000, RejectMs = 60000, TimeoutMs = 12000;
    const int SubscribeRetryMs = 2000;
#endif
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    readonly object gate = new object();
    readonly string id;
    readonly Action<string> result;
    readonly Action<string> join;
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly JavaScriptSerializer json = new JavaScriptSerializer(new NoTypes()) {
        MaxJsonLength = MaxBody, RecursionLimit = 24
    };
    readonly int pid;
    Thread worker;
    static readonly Activity Menu = new Activity(null, null, null, false, true, null, null, false, 0, null);
    Activity wanted;
    bool clearRequired;
    long shutdownDeadline;
    volatile bool stopping, subscribed;
    string reported, inviteStatus;
    internal volatile string LastDetails;
    long nextJoin, joinEpoch;
    string pendingJoin;
    long claimUntil;

    // Publishing a card and receiving invitations are independent RPC operations.
    // Do not infer either of these from an "active" activity acknowledgement.
    internal bool JoinSubscribed { get { return subscribed && !stopping; } }
    internal bool JoinReady
    {
        get
        {
            lock (gate) return JoinSubscribed && join != null && wanted != null &&
                               wanted.AllowJoin && clock.ElapsedMilliseconds >= nextJoin;
        }
    }

    // No managed type names from an IPC peer are allowed in incoming JSON.
    sealed class NoTypes : JavaScriptTypeResolver
    {
        public override Type ResolveType(string id) { throw new InvalidDataException(); }
        public override string ResolveTypeId(Type type) { return null; }
    }

    // The room bridge still verifies BLAKE2s before any connection attempt.
    // IPC accepts only the 52-byte unpadded public-room layout, never a URL,
    // launch argument, alternative transport or loopback test invitation.
    static bool IsRoom(string value)
    {
        if (value == null || value.Length != 75 || !(value.StartsWith(RoomPrefix, StringComparison.Ordinal)
                || value.StartsWith(ArmyPrefix, StringComparison.Ordinal)))
            return false;
        string token = value.Substring(RoomPrefix.Length);
        try
        {
            byte[] raw = Convert.FromBase64String(token.Replace('-', '+').Replace('_', '/') + "==");
            return raw.Length == 52 && raw[48] < 4 &&
                   Convert.ToBase64String(raw).TrimEnd('=').Replace('+', '-').Replace('/', '_') == token;
        }
        catch (FormatException) { return false; }
    }

    static string PartyId(string code)
    {
        // A one-way identifier, stable across status refreshes and IPC reconnects.
        // Never put a prefix, substring or the raw capability in the party ID.
        using (var sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(Utf8.GetBytes("WitchWare party v1/" + code));
            return BitConverter.ToString(hash, 0, 16).Replace("-", "");
        }
    }

    sealed class Activity
    {
        internal readonly string Name, Details, State, ImageKey, ImageText, FallbackDetails;
        internal readonly string JoinCode, Party;
        internal readonly long StartedAt;
        internal readonly bool Invite, AllowJoin, Watching;
        internal Activity(string name, string details, string state, bool invite, bool allowJoin,
                          string imageKey, string imageText, bool watching, long startedAt, string fallbackDetails,
                          string joinCode = null)
        {
            Name = Limit(name);
            Details = Limit(details);
            State = Limit(state);
            Invite = invite && IsRoom(joinCode);
            JoinCode = Invite ? joinCode : null;
            Party = Invite ? PartyId(JoinCode) : null;
            AllowJoin = allowJoin && !invite;
            ImageKey = Limit(imageKey);
            ImageText = ImageKey.Length > 0 ? Limit(imageText) : "";
            Watching = watching;
            StartedAt = Math.Max(0L, startedAt);
            FallbackDetails = Limit(fallbackDetails);
        }
        internal string DisplayDetails(bool named)
        {
            return !named && FallbackDetails.Length != 0 ? FallbackDetails : Details;
        }
        internal bool Same(Activity other)
        {
            if (this == Menu || other == Menu) return this == other;
            return other != null && Name == other.Name && Details == other.Details &&
                StartedAt == other.StartedAt && FallbackDetails == other.FallbackDetails &&
                State == other.State && JoinCode == other.JoinCode && AllowJoin == other.AllowJoin &&
                ImageKey == other.ImageKey && ImageText == other.ImageText && Watching == other.Watching;
        }
        static string Limit(string text)
        {
            if (String.IsNullOrEmpty(text) || text.IndexOf(RoomPrefix, StringComparison.Ordinal) >= 0 ||
                text.IndexOf(ArmyPrefix, StringComparison.Ordinal)>=0 || text.IndexOf("WWA2-",StringComparison.Ordinal)>=0 ||
                text.IndexOf("WAL1-",StringComparison.Ordinal)>=0 || text.IndexOf("WAI1-",StringComparison.Ordinal)>=0) return "";
            int n = 0, bytes = 0;
            while (n < text.Length)
            {
                char c = text[n];
                int length = c < 128 ? 1 : c < 2048 ? 2 : 3;
                if (Char.IsSurrogate(c))
                {
                    if (!Char.IsSurrogatePair(text, n)) break;
                    length = 4;
                }
                if (bytes + length > 128 || Char.IsControl(c)) break;
                bytes += length;
                n += length == 4 ? 2 : 1;
            }
            return text.Substring(0, n);
        }
    }

    public DiscordRpc(string applicationId, Action<string> result, Action<string> join)
    {
        id = (applicationId ?? "").Trim();
        this.result = result;
        this.join = join;
        using (Process process = Process.GetCurrentProcess()) pid = process.Id;
    }

    // Both callbacks run on the worker. The UI can marshal them with BeginInvoke.
    public void Set(string name, string details, string state, bool invite, bool allowJoin,
                    string imageKey = null, string imageText = null, bool watching = false,
                    long startedAt = 0, string fallbackDetails = null, string joinCode = null)
    {
        if (stopping || id.Length == 0) return;
        Queue(new Activity(name, details, state, invite, allowJoin, imageKey, imageText, watching,
                           startedAt, fallbackDetails, joinCode));
    }

    // Keep the IPC subscription alive in the menu without publishing a game.
    public void Clear()
    {
        if (!stopping && id.Length != 0) Queue(Menu);
    }

    void Queue(Activity update)
    {
        lock (gate)
        {
            if (stopping || update.Same(wanted)) return;
            if (!update.AllowJoin || update == Menu) { ++joinEpoch; pendingJoin = null; }
            if (wanted != null && wanted.JoinCode != update.JoinCode)
            {
                inviteStatus = null;
                // Revoke first, even if a SET_ACTIVITY is still waiting for its ACK.
                if (wanted.Invite) clearRequired = true;
            }
            // Reset the old type and await its ACK before switching Playing/Watching.
            if (update == Menu || (wanted != null && wanted != Menu && wanted.Watching != update.Watching))
                clearRequired = true;
            wanted = update;
            if (worker == null)
            {
                worker = new Thread(Run) { IsBackground = true, Name = "Orbitals Discord IPC" };
                worker.Start();
            }
            Monitor.Pulse(gate);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (stopping) return;
            shutdownDeadline = clock.ElapsedMilliseconds + 290;
            pendingJoin = null;
            wanted = Menu;
            clearRequired = true;
            stopping = true;
            Monitor.Pulse(gate);
        }
        // The last form can close the process immediately. Give the worker
        // a bounded opportunity to clear the activity before the CLR exits.
        if (worker != null && worker != Thread.CurrentThread) worker.Join(300);
    }

    void Report(string state)
    {
        if (state != "active") lock (gate) inviteStatus = null;
        if (stopping || reported == state) return;
        if (state != "active") LastDetails = null;
        reported = state;
        try { if (result != null) result(state); } catch (Exception) { }
    }

    void ReportInvite(Activity activity, bool accepted)
    {
        string status = accepted ? "invite_ready" : "invite_error";
        lock (gate)
        {
            if (stopping || activity == null || !activity.Invite || wanted != activity ||
                inviteStatus == status || (accepted && clearRequired)) return;
            inviteStatus = status;
            // Separate from the normal RPC status. Do not clear the lobby tooltip.
            try { if (result != null) result(status); } catch (Exception) { }
        }
    }

    // The UI can consume only the object from this specific dispatch. A pasted
    // string, a launch argument or a previous callback with identical text
    // cannot spend the one-shot permission. The UI also checks its live state.
    internal bool TryClaimJoin(string code)
    {
        lock (gate)
        {
            if (code == null || !Object.ReferenceEquals(code, pendingJoin)) return false;
            pendingJoin = null;
            return subscribed && !stopping && wanted.AllowJoin && clock.ElapsedMilliseconds < claimUntil;
        }
    }

    void DeliverJoin(SafeFileHandle pipe, string code, long epoch, long receivedAt)
    {
        lock (gate)
        {
            long now = clock.ElapsedMilliseconds;
            if (stopping || !subscribed || !wanted.AllowJoin || epoch != joinEpoch || now < nextJoin || join == null) return;
            nextJoin = now + 5000;
            pendingJoin = null;
        }
        // Verify off the UI thread, without holding the gate. If verification
        // fails, still offer the existing manual confirmation dialog.
        bool trusted = TrustedDesktop(pipe);
        lock (gate)
        {
            if (stopping || !subscribed || !wanted.AllowJoin || epoch != joinEpoch) return;
            claimUntil = receivedAt + ClaimMs;
            if (trusted && clock.ElapsedMilliseconds < claimUntil) pendingJoin = code;
        }
        try { join(code); } catch (Exception) { lock (gate) pendingJoin = null; }
    }

    void Run()
    {
        ulong value;
        if (id.Length < 17 || id.Length > 20 || id[0] == '0' ||
            !UInt64.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out value) ||
            value.ToString(CultureInfo.InvariantCulture) != id)
        {
            Report("rejected");
            return;
        }
        Report("waiting");
        while (!stopping)
        {
            int retry = RetryMs;
            try
            {
                using (SafeFileHandle handle = Open())
                {
                    try { Session(handle); }
                    finally { lock (gate) { subscribed = false; pendingJoin = null; ++joinEpoch; } }
                }
            }
            catch (Rejected) { Report("rejected"); retry = RejectMs; }
            catch (Exception) { Report("waiting"); }
            long until = clock.ElapsedMilliseconds + retry;
            lock (gate)
            {
                while (!stopping)
                {
                    long delay = until - clock.ElapsedMilliseconds;
                    if (delay <= 0) break;
                    Monitor.Wait(gate, (int)delay);
                }
            }
        }
    }

    sealed class Rejected : Exception { }

    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeServerProcessId(SafeFileHandle pipe, out uint processId);

    internal static bool DesktopIdentity(string file, string publisher)
    {
        return (String.Equals(file,"Discord.exe",StringComparison.OrdinalIgnoreCase) ||
                String.Equals(file,"DiscordPTB.exe",StringComparison.OrdinalIgnoreCase) ||
                String.Equals(file,"DiscordCanary.exe",StringComparison.OrdinalIgnoreCase)) &&
               (publisher=="Discord Inc." || publisher=="Discord, Inc." || publisher=="Discord Inc");
    }

    bool TrustedDesktop(SafeFileHandle pipe)
    {
        try
        {
            uint owner;
            if (!GetNamedPipeServerProcessId(pipe,out owner) || owner==0 || owner>Int32.MaxValue) return false;
#if DISCORD_RPC_MOCK
            // The test pipe is private to this process and never looks up Discord.
            return owner==pid && MockSignedServer;
#else
            using (var app=Process.GetCurrentProcess())
            using (var server=Process.GetProcessById((int)owner))
            {
                if (server.SessionId!=app.SessionId || server.HasExited) return false;
                string path=server.MainModule.FileName;
                if (path.Length<4 || path[1]!=':' || path[2]!='\\' ||
                    new DriveInfo(path.Substring(0,3)).DriveType!=DriveType.Fixed) return false;
                string signer=VerifiedPublisher(path);
                uint after,available;
                return DesktopIdentity(Path.GetFileName(path),signer) && !server.HasExited &&
                       GetNamedPipeServerProcessId(pipe,out after) && owner==after &&
                       PeekNamedPipe(pipe,IntPtr.Zero,0,IntPtr.Zero,out available,IntPtr.Zero);
            }
#endif
        }
        catch (Exception) { return false; }
    }

#if !DISCORD_RPC_MOCK
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct TrustFile {
        internal uint Size;
        [MarshalAs(UnmanagedType.LPWStr)] internal string Path;
        internal IntPtr File, Subject;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct TrustData {
        internal uint Size;
        internal IntPtr Policy,Sip;
        internal uint UI,Revocation,Choice;
        internal IntPtr File;
        internal uint Action;
        internal IntPtr State,Url;
        internal uint Flags,Context;
        internal IntPtr Signatures;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ProviderCertHeader { internal uint Size; internal IntPtr Certificate; }
    [DllImport("wintrust.dll",ExactSpelling=true)]
    static extern int WinVerifyTrust(IntPtr window,ref Guid action,ref TrustData data);
    [DllImport("wintrust.dll",ExactSpelling=true)]
    static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DllImport("wintrust.dll",ExactSpelling=true)]
    static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr data,uint index,bool counter,uint counterIndex);
    [DllImport("wintrust.dll",ExactSpelling=true)]
    static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer,uint index);

    // Use the leaf of the chain Windows actually validated. Check only
    // local Authenticode data, without prompts, downloads or online revocation.
    static string VerifiedPublisher(string path)
    {
        var verify=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        var file=new TrustFile {Size=(uint)Marshal.SizeOf(typeof(TrustFile)),Path=path};
        const uint NoUI=2, FileChoice=1, Verify=1, CloseState=2, CacheOnly=0x1000, NoRevocation=0x10;
        var data=new TrustData { Size=(uint)Marshal.SizeOf(typeof(TrustData)), UI=NoUI, Choice=FileChoice,
                                  Action=Verify, Flags=CacheOnly|NoRevocation };
        data.File=Marshal.AllocHGlobal((int)file.Size);
        try
        {
            Marshal.StructureToPtr(file,data.File,false);
            try
            {
                if (WinVerifyTrust(new IntPtr(-1),ref verify,ref data)!=0 || data.State==IntPtr.Zero) return null;
                IntPtr provider=WTHelperProvDataFromStateData(data.State);
                if (provider==IntPtr.Zero) return null;
                IntPtr signer=WTHelperGetProvSignerFromChain(provider,0,false,0);
                if (signer==IntPtr.Zero) return null;
                IntPtr leaf=WTHelperGetProvCertFromChain(signer,0);
                if (leaf==IntPtr.Zero) return null;
                var cert=(ProviderCertHeader)Marshal.PtrToStructure(leaf,typeof(ProviderCertHeader));
                if (cert.Certificate==IntPtr.Zero) return null;
                using (var x509=new X509Certificate2(cert.Certificate))
                    return x509.GetNameInfo(X509NameType.SimpleName,false);
            }
            finally
            {
                data.Action=CloseState;
                if (data.State!=IntPtr.Zero) WinVerifyTrust(new IntPtr(-1),ref verify,ref data);
                Marshal.DestroyStructure(data.File,typeof(TrustFile));
            }
        }
        finally { Marshal.FreeHGlobal(data.File); }
    }
#endif

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
                                           uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll")]
    static extern bool SetNamedPipeHandleState(SafeFileHandle handle, ref uint mode, IntPtr max, IntPtr timeout);
    [DllImport("kernel32.dll")]
    static extern bool PeekNamedPipe(SafeFileHandle handle, IntPtr buffer, int size, IntPtr read,
                                     out uint available, IntPtr left);
    [DllImport("kernel32.dll")]
    static extern bool ReadFile(SafeFileHandle handle, [Out] byte[] data, int length, out int read, IntPtr ov);
    [DllImport("kernel32.dll")]
    static extern bool WriteFile(SafeFileHandle handle, byte[] data, int length, out int written, IntPtr ov);

    static SafeFileHandle Open()
    {
#if DISCORD_RPC_MOCK
        foreach (string name in new string[] { MockName })
#else
        for (int i = 0; i < 10; ++i)
#endif
        {
#if !DISCORD_RPC_MOCK
            string name = "discord-ipc-" + i.ToString(CultureInfo.InvariantCulture);
#endif
            // OPEN_EXISTING, SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION.
            SafeFileHandle handle = CreateFile(@"\\.\pipe\" + name, 0xC0000000, 0, IntPtr.Zero,
                                               3, 0x00110000, IntPtr.Zero);
            uint mode = 1; // Byte mode, PIPE_NOWAIT for bounded reads and writes.
            if (!handle.IsInvalid && SetNamedPipeHandleState(handle, ref mode, IntPtr.Zero, IntPtr.Zero))
                return handle;
            handle.Dispose();
        }
        throw new IOException();
    }

    static void Write(SafeFileHandle handle, int op, byte[] body)
    {
        if (body.Length > MaxBody) throw new InvalidDataException();
        byte[] buffer = new byte[8 + body.Length];
        Buffer.BlockCopy(BitConverter.GetBytes(op), 0, buffer, 0, 4);
        Buffer.BlockCopy(BitConverter.GetBytes(body.Length), 0, buffer, 4, 4);
        Buffer.BlockCopy(body, 0, buffer, 8, body.Length);
        int written;
        if (!WriteFile(handle, buffer, buffer.Length, out written, IntPtr.Zero) || written != buffer.Length)
            throw new IOException();
    }

    void Send(SafeFileHandle handle, int op, object command)
    {
        Write(handle, op, Utf8.GetBytes(json.Serialize(command)));
    }

    // Keep at most one maximum-size frame, regardless of fragmented or coalesced reads.
    sealed class Reader
    {
        readonly byte[] buffer = new byte[8 + MaxBody], chunk = new byte[8192];
        int used;
        long partialUntil;
        internal bool Poll(SafeFileHandle handle, long now, out int op, out byte[] body)
        {
            op = -1;
            body = null;
            for (;;)
            {
                if (used >= 8)
                {
                    int size = BitConverter.ToInt32(buffer, 4);
                    if (size < 0 || size > MaxBody) throw new InvalidDataException();
                    if (used >= size + 8)
                    {
                        op = BitConverter.ToInt32(buffer, 0);
                        body = new byte[size];
                        Buffer.BlockCopy(buffer, 8, body, 0, size);
                        used -= size + 8;
                        if (used > 0) Buffer.BlockCopy(buffer, 8 + size, buffer, 0, used);
                        partialUntil = now + TimeoutMs;
                        return true;
                    }
                }
                if (used > 0 && now >= partialUntil) throw new TimeoutException();
                uint available;
                if (!PeekNamedPipe(handle, IntPtr.Zero, 0, IntPtr.Zero, out available, IntPtr.Zero))
                    throw new IOException();
                if (available == 0) return false;
                int n, count = Math.Min(buffer.Length - used, chunk.Length);
                if (!ReadFile(handle, chunk, (int)Math.Min((uint)count, available), out n, IntPtr.Zero) || n <= 0)
                    throw new IOException();
                if (used == 0) partialUntil = now + TimeoutMs;
                Buffer.BlockCopy(chunk, 0, buffer, used, n);
                used += n;
            }
        }
    }

    static object Get(Fields obj, string key)
    {
        object item;
        return obj != null && obj.TryGetValue(key, out item) ? item : null;
    }

    string Publish(SafeFileHandle pipe, Activity current, bool named, bool invitation, bool assets, bool extended)
    {
        Fields args = new Fields { { "pid", pid } };
        if (current == Menu) args.Add("activity", null);
        else
        {
            Fields activity = new Fields { { "type", current.Watching ? 3 : 0 },
                                           { "details", current.DisplayDetails(named) } };
            if (named && current.Name.Length != 0) activity.Add("name", current.Name);
            if (current.StartedAt > 0) activity.Add("timestamps", new { start = current.StartedAt });
            if (current.State.Length != 0) activity.Add("state", current.State);
            if (assets && current.ImageKey.Length != 0)
            {
                Fields image = new Fields { { "large_image", current.ImageKey } };
                if (current.ImageText.Length != 0) image.Add("large_text", current.ImageText);
                activity.Add("assets", image);
            }
            if (invitation)
            {
                var party = new Fields { { "id", current.Party }, { "size", new int[] { 1, 2 } } };
                if (extended)
                {
                    // Social SDK hints. Legacy desktop RPC may reject them.
                    party.Add("privacy", 1); // Public, only for this opted-in room
                    activity.Add("supported_platforms", 1); // Desktop
                }
                activity.Add("party", party);
                activity.Add("secrets", new { join = current.JoinCode });
                activity.Add("instance", true);
            }
            args.Add("activity", activity);
        }
        string nonce = Guid.NewGuid().ToString("N");
        Send(pipe, Frame, new { cmd = "SET_ACTIVITY", args = args, nonce = nonce });
        return nonce;
    }

    void Session(SafeFileHandle pipe)
    {
        Reader reader = new Reader();
        Send(pipe, Handshake, new { v = 1, client_id = id });
        bool ready = false, named = true;
        bool invitation = false, invitesSupported = true, published = false, assets = true, extended = true;
        string pending = null, subscription = null, earlyJoin = null;
        long earlyEpoch = 0, earlyTime = 0;
        // A client rejecting Watching should still get all supported game fields.
        bool watchAssets = true, watchName = true;
        Activity sent = null, suppressedWatch = null;
        long deadline = clock.ElapsedMilliseconds + TimeoutMs, nextUpdate = 0, subscribeUntil = 0;
        int burst = 0, subscribeAttempts = 0;
        long nextSubscribe = 0;
        for (;;)
        {
            if (stopping && (!ready || !published || (sent == Menu && pending == null) ||
                             clock.ElapsedMilliseconds >= shutdownDeadline)) return;
            int op;
            byte[] body;
            bool received = reader.Poll(pipe, clock.ElapsedMilliseconds, out op, out body);
            bool subscriptionFailed = subscription != null && clock.ElapsedMilliseconds >= subscribeUntil;
            if (received && op == Ping) Write(pipe, Pong, body);
            else if (received && (op == Frame || op == Close))
            {
                Fields message = body.Length == 0 ? null : json.DeserializeObject(Utf8.GetString(body)) as Fields;
                if (op == Close)
                {
                    object code = Get(message, "code");
                    if (code is int && (int)code >= 4000 && (int)code <= 4005) throw new Rejected();
                    throw new IOException();
                }
                if (message == null) throw new InvalidDataException();
                string cmd = Get(message, "cmd") as string, nonce = Get(message, "nonce") as string;
                object kind = Get(message, "evt");
                string evt = kind as string;
                // A late response cannot confirm or disable a superseding room.
                if (pending != null && pending == nonce && sent != Menu)
                {
                    lock (gate) if (clearRequired) pending = null;
                }
                if (evt == "ERROR")
                {
                    if (subscription != null && nonce == subscription)
                    {
                        subscriptionFailed = true;
                    }
                    else if (pending != null && nonce == pending)
                    {
                        if (sent == Menu) throw new Rejected();
                        // Older RPC clients should get the standard invitation
                        // before removing names or artwork, with the same party ID.
                        if (invitation && extended)
                        {
                            extended = false;
                            nextUpdate = 0;
                        }
                        else if (sent.Watching && watchName && sent.Name.Length != 0) watchName = false;
                        else if (!sent.Watching && named && sent.Name.Length != 0) named = false;
                        else if (sent.Watching && watchAssets && sent.ImageKey.Length != 0) watchAssets = false;
                        else if (!sent.Watching && assets && sent.ImageKey.Length != 0) assets = false;
                        else if (invitation)
                        {
                            invitesSupported = false;
                            lock (gate) clearRequired = true;
                            ReportInvite(sent, false);
                        }
                        else if (sent.Watching)
                        {
                            // Never retry library presence as a Playing activity.
                            suppressedWatch = sent;
                            lock (gate) clearRequired = true;
                        }
                        else throw new Rejected();
                        pending = null;
                        sent = null;
                    }
                    else if (nonce == null || !ready) throw new Rejected();
                }
                else if (cmd == "DISPATCH" && evt == "READY") ready = true;
                else if (subscription != null && cmd == "SUBSCRIBE" && nonce == subscription && !subscriptionFailed)
                {
                    // A matching nonce alone is not proof of an event subscription.
                    string acknowledged = Get(Get(message, "data") as Fields, "evt") as string;
                    if (acknowledged == "ACTIVITY_JOIN" && (kind == null || evt == acknowledged))
                    {
                        subscription = null;
                        subscribed = true;
                        if (earlyJoin != null) DeliverJoin(pipe, earlyJoin, earlyEpoch, earlyTime);
                        earlyJoin = null;
                    }
                    else subscriptionFailed = true;
                }
                else if (ready && (subscribed || subscription != null) && Get(message, "nonce")==null &&
                         cmd == "DISPATCH" && evt == "ACTIVITY_JOIN")
                {
                    string code = Get(Get(message, "data") as Fields, "secret") as string;
                    if (IsRoom(code))
                    {
                        long epoch;
                        lock (gate) epoch = wanted.AllowJoin ? joinEpoch : -1;
                        if (subscribed) DeliverJoin(pipe, code, epoch, clock.ElapsedMilliseconds);
                        else if (earlyJoin == null && epoch >= 0)
                        {
                            // Cold-start dispatch can precede the subscription ACK.
                            // Keep at most one for this IPC session and UI state.
                            earlyJoin = code;
                            earlyEpoch = epoch;
                            earlyTime = clock.ElapsedMilliseconds;
                        }
                    }
                }
                else if (pending != null && cmd == "SET_ACTIVITY" && nonce == pending && kind == null)
                {
                    pending = null;
                    // Some clients accept SET_ACTIVITY, but replace a requested
                    // name with the application name. Retry once with the phrase
                    // in details. Never echo untrusted client text into a card.
                    Fields response = Get(message, "data") as Fields;
                    string actualName = Get(response, "name") as string;
                    bool requested = sent.Watching ? watchName : named;
                    bool reportInvitation = false;
                    // Some clients omit the secrets in the ACK. Never require
                    // them echoed, but do not accept a mismatched party or secret.
                    string echo = Get(Get(response, "secrets") as Fields, "join") as string;
                    if (invitation && response != null &&
                        ((response.ContainsKey("party") && (Get(Get(response, "party") as Fields, "id") as string) != sent.Party)
                         || (echo != null && echo != sent.JoinCode)))
                    {
                        invitesSupported = false;
                        lock (gate) clearRequired = true;
                        ReportInvite(sent, false);
                    }
                    else if (sent != Menu && requested && sent.FallbackDetails.Length != 0 &&
                        !String.IsNullOrEmpty(actualName) && actualName != sent.Name)
                    {
                        if (sent.Watching) watchName = false;
                        else named = false;
                        sent = null;
                    }
                    else
                    {
                        LastDetails = sent == Menu ? null : sent.DisplayDetails(requested);
                        reportInvitation = invitation || !invitesSupported;
                    }
                    Report("active");
                    if (reportInvitation) ReportInvite(sent, invitation);
                }
            }
            else if (received && op != Pong) throw new InvalidDataException();

            long now = clock.ElapsedMilliseconds;
            Activity current;
            lock (gate)
            {
                if (pendingJoin != null && now >= claimUntil) pendingJoin = null;
                if (sent == Menu && pending == null) clearRequired = false;
                current = clearRequired || wanted == suppressedWatch ? Menu : wanted;
            }
            // A clear supersedes an unacknowledged game update. Its new nonce
            // makes late replies to the superseded command harmless.
            bool clearing = current == Menu && sent != Menu;
            if ((!ready || (pending != null && !clearing)) && now >= deadline)
            {
                if (invitation && pending != null) ReportInvite(sent, false);
                throw new TimeoutException();
            }
            if (subscriptionFailed)
            {
                // Discard the failed attempt's nonce and any unconfirmed dispatch.
                // The next attempt is independent and never replays an old invite.
                subscription = null;
                earlyJoin = null;
                if (subscribeAttempts >= SubscribeAttempts) invitesSupported = false;
                else nextSubscribe = now + SubscribeRetryMs * subscribeAttempts;
            }
            if (ready && !subscribed && subscription == null && subscribeAttempts < SubscribeAttempts &&
                now >= nextSubscribe && (join != null || current.Invite) && !stopping)
            {
                ++subscribeAttempts;
                subscription = Guid.NewGuid().ToString("N");
                subscribeUntil = now + TimeoutMs;
                Send(pipe, Frame, new { cmd = "SUBSCRIBE", evt = "ACTIVITY_JOIN",
                                        args = new Fields(), nonce = subscription });
            }
            bool invite = current.Invite && subscribed && invitesSupported;
            if (ready && (clearing || (!stopping && pending == null && (!current.Invite || invite || !invitesSupported) &&
                (current != sent || invite != invitation) && now >= nextUpdate)))
            {
                lock (gate)
                {
                    // An opt-out between polling the pipe and sending must win.
                    if (current != Menu && (stopping || wanted != current || clearRequired)) continue;
                    pending = Publish(pipe, current, current.Watching ? watchName : named, invite,
                                      current.Watching ? watchAssets : assets, extended);
                }
                bool leavingGame = clearing && sent != null && !sent.Watching;
                sent = current;
                published = true;
                invitation = invite;
                deadline = now + TimeoutMs;
                // Clear Playing immediately, then let a quick launcher exit cancel
                // the library update instead of briefly republishing an activity.
                nextUpdate = clearing && !leavingGame ? now : now + UpdateMs;
            }
            if (!received || ++burst >= 32)
            {
                lock (gate)
                {
                    if (stopping)
                    {
                        if (sent == Menu && pending != null) Monitor.Wait(gate, 5);
                    }
                    else if (current == wanted || wanted == suppressedWatch || (sent == Menu && pending != null) || !ready)
                        Monitor.Wait(gate, burst >= 32 ? 10 : PollMs);
                }
                burst = 0;
            }
        }
    }
}
