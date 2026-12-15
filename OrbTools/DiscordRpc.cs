// Local Discord Desktop IPC for the Windows launcher. No SDK, token or network.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;
using Fields = System.Collections.Generic.Dictionary<string, object>;

internal sealed class DiscordRpc : IDisposable
{
    const int MaxBody = 65536;
    const int Handshake = 0, Frame = 1, Close = 2, Ping = 3, Pong = 4;
    const string JoinAction = "orbitals-open-private-code";
#if DISCORD_RPC_MOCK
    // The test binary can only connect to a fresh, private server in its own test.
    internal static readonly string MockName = "Orbitals-CSharp-Mock-" + Guid.NewGuid().ToString("N");
    const int PollMs = 5, UpdateMs = 15, RetryMs = 80, RejectMs = 120, TimeoutMs = 1000;
#else
    const int PollMs = 200, UpdateMs = 3000, RetryMs = 8000, RejectMs = 60000, TimeoutMs = 12000;
#endif
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
    readonly object gate = new object();
    readonly string id;
    readonly Action<string> result;
    readonly Action join;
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
    volatile bool stopping;
    string reported;
    internal volatile string LastDetails;
    long nextJoin;

    // No managed type names from an IPC peer are allowed in incoming JSON.
    sealed class NoTypes : JavaScriptTypeResolver
    {
        public override Type ResolveType(string id) { throw new InvalidDataException(); }
        public override string ResolveTypeId(Type type) { return null; }
    }

    sealed class Activity
    {
        internal readonly string Name, Details, State, ImageKey, ImageText, FallbackDetails;
        internal readonly long StartedAt;
        internal readonly bool Invite, AllowJoin, Watching;
        internal Activity(string name, string details, string state, bool invite, bool allowJoin,
                          string imageKey, string imageText, bool watching, long startedAt, string fallbackDetails)
        {
            Name = Limit(name);
            Details = Limit(details);
            State = Limit(state);
            Invite = invite;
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
                State == other.State && Invite == other.Invite && AllowJoin == other.AllowJoin &&
                ImageKey == other.ImageKey && ImageText == other.ImageText && Watching == other.Watching;
        }
        static string Limit(string text)
        {
            if (String.IsNullOrEmpty(text)) return "";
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

    public DiscordRpc(string applicationId, Action<string> result, Action join)
    {
        id = (applicationId ?? "").Trim();
        this.result = result;
        this.join = join;
        using (Process process = Process.GetCurrentProcess()) pid = process.Id;
    }

    // Both callbacks run on the worker. The UI can marshal them with BeginInvoke.
    public void Set(string name, string details, string state, bool invite, bool allowJoin,
                    string imageKey = null, string imageText = null, bool watching = false,
                    long startedAt = 0, string fallbackDetails = null)
    {
        if (stopping || id.Length == 0) return;
        Queue(new Activity(name, details, state, invite, allowJoin, imageKey, imageText, watching,
                           startedAt, fallbackDetails));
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
        if (stopping || reported == state) return;
        if (state != "active") LastDetails = null;
        reported = state;
        try { if (result != null) result(state); } catch (Exception) { }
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
                using (SafeFileHandle handle = Open()) Session(handle);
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

    string Publish(SafeFileHandle pipe, Activity current, bool named, bool invitation, bool assets)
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
                // Display-only UUID. The public verb opens the launcher's code entry form.
                activity.Add("party", new { id = Guid.NewGuid().ToString("N"), size = new int[] { 1, 2 } });
                activity.Add("secrets", new { join = JoinAction });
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
        bool ready = false, named = true, subscribed = false, attempted = false;
        bool invitation = false, invitesSupported = true, published = false, assets = true;
        string pending = null, subscription = null;
        // A client rejecting Watching should still get all supported game fields.
        bool watchAssets = true, watchName = true;
        Activity sent = null, suppressedWatch = null;
        long deadline = clock.ElapsedMilliseconds + TimeoutMs, nextUpdate = 0;
        int burst = 0;
        for (;;)
        {
            if (stopping && (!ready || !published || (sent == Menu && pending == null) ||
                             clock.ElapsedMilliseconds >= shutdownDeadline)) return;
            int op;
            byte[] body;
            bool received = reader.Poll(pipe, clock.ElapsedMilliseconds, out op, out body);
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
                if (evt == "ERROR")
                {
                    if (subscription != null && nonce == subscription) subscription = null;
                    else if (pending != null && nonce == pending)
                    {
                        if (sent == Menu) throw new Rejected();
                        // Retry without a custom name first, preserving artwork and invitation.
                        if (sent.Watching && watchName && sent.Name.Length != 0) watchName = false;
                        else if (!sent.Watching && named && sent.Name.Length != 0) named = false;
                        else if (sent.Watching && watchAssets && sent.ImageKey.Length != 0) watchAssets = false;
                        else if (!sent.Watching && assets && sent.ImageKey.Length != 0) assets = false;
                        else if (invitation) invitesSupported = false;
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
                else if (subscription != null && cmd == "SUBSCRIBE" && nonce == subscription && kind == null)
                {
                    subscribed = true;
                    subscription = null;
                }
                else if (subscribed && cmd == "DISPATCH" && evt == "ACTIVITY_JOIN" &&
                         (Get(Get(message, "data") as Fields, "secret") as string) == JoinAction)
                {
                    bool allow;
                    lock (gate) allow = wanted.AllowJoin;
                    if (allow && join != null && !stopping && clock.ElapsedMilliseconds >= nextJoin)
                    {
                        nextJoin = clock.ElapsedMilliseconds + 5000;
                        try { join(); } catch (Exception) { }
                    }
                }
                else if (pending != null && cmd == "SET_ACTIVITY" && nonce == pending && kind == null)
                {
                    pending = null;
                    // Some clients accept SET_ACTIVITY, but replace a requested
                    // name with the application name. Retry once with the phrase
                    // in details. Never echo untrusted client text into a card.
                    string actualName = Get(Get(message, "data") as Fields, "name") as string;
                    bool requested = sent.Watching ? watchName : named;
                    if (sent != Menu && requested && sent.FallbackDetails.Length != 0 &&
                        !String.IsNullOrEmpty(actualName) && actualName != sent.Name)
                    {
                        if (sent.Watching) watchName = false;
                        else named = false;
                        sent = null;
                    }
                    else LastDetails = sent == Menu ? null : sent.DisplayDetails(requested);
                    Report("active");
                }
            }
            else if (received && op != Pong) throw new InvalidDataException();

            long now = clock.ElapsedMilliseconds;
            Activity current;
            lock (gate)
            {
                if (sent == Menu && pending == null) clearRequired = false;
                current = clearRequired || wanted == suppressedWatch ? Menu : wanted;
            }
            // A clear supersedes an unacknowledged game update. Its new nonce
            // makes late replies to the superseded command harmless.
            bool clearing = current == Menu && sent != Menu;
            if ((!ready || (pending != null && !clearing)) && now >= deadline) throw new TimeoutException();
            if (ready && !attempted && (join != null || current.Invite) && !stopping)
            {
                attempted = true;
                subscription = Guid.NewGuid().ToString("N");
                Send(pipe, Frame, new { cmd = "SUBSCRIBE", evt = "ACTIVITY_JOIN",
                                        args = new Fields(), nonce = subscription });
            }
            bool invite = current.Invite && subscribed && invitesSupported;
            if (ready && (clearing || (!stopping && pending == null &&
                (current != sent || invite != invitation) && now >= nextUpdate)))
            {
                pending = Publish(pipe, current, current.Watching ? watchName : named, invite,
                                  current.Watching ? watchAssets : assets);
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
