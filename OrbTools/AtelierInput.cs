// Hex3lune's Witchware. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    AtelierInputController atelierInput;
    internal event Action AtelierInputChanged;

    void StartAtelierInput() {
        if(preview || IsDisposed || atelierInput!=null)return;
        atelierInput=new AtelierInputController(this);
    }
    void StopAtelierInput() {
        var old=atelierInput;
        atelierInput=null;
        if(old!=null)old.Dispose();
    }
    void PauseAtelierInput(bool pause) {
        if(atelierInput!=null)atelierInput.Pause(pause);
    }
    string AtelierPadBrand() {
        return atelierInput==null ? "" : atelierInput.Brand;
    }
    bool AtelierPadActive() {
        return atelierInput!=null && atelierInput.Active;
    }
    void AtelierInputRefresh() {
        if(IsDisposed || Disposing)return;
        var callback=AtelierInputChanged;
        if(callback!=null)callback();
        Invalidate(true);
    }
    void ShowAtelierPadTest() {
        if(working || trackedGame!=null || preview || atelierInput==null || atelierInput.Paused ||
           atelierInput.Test!=null || !atelierInput.HasFocus(this))return;
        var input=atelierInput;
        using(var form=new PadInspector(this,input)) {
            input.Test=form;
            try { form.ShowDialog(this); }
            finally { xboxPulse.Stop(); input.Test=null; input.Unarm(); }
        }
    }

    static ushort TestMotorLevel(int percent) {
        if(percent<1 || percent>100)return 0;
        return (ushort)((65535*percent+50)/100);
    }

    enum PadCommand { None, Up, Down, Left, Right, Confirm, Back, Inspect, Vibrate }

    sealed class PadDevice {
        internal readonly uint Id;
        internal readonly IntPtr Handle;
        internal readonly string Brand;
        internal readonly short[] Axes=new short[6];
        internal int Buttons;
        internal string Battery="";
        internal long BatteryDue;
        internal bool Armed;
        bool extraAxis;
        int previous;
        PadCommand direction;
        long repeat;

        internal PadDevice(uint id,IntPtr handle,string brand) {
            Id=id; Handle=handle; Brand=brand;
        }
        internal static string Family(int type) {
            if(type==2 || type==3)return "xbox";
            if(type>=4 && type<=6)return "playstation";
            if(type>=7 && type<=11)return "nintendo";
            return "";
        }
        // Same SDL 3.4 family/VID/label fallback as runtime/gamepad_win32.c.
        internal static string Identify(int real,int mapped,int vid,int south) {
            string kind=Family(real);
            if(kind!="")return kind;
            if(vid==0x054c)return "playstation";
            if(vid==0x057e)return "nintendo";
            if(vid==0x045e)return "xbox";
            kind=Family(mapped);
            if(kind!="")return kind;
            return south==5?"playstation":south==2?"nintendo":"";
        }
        internal bool Down(int index) { return (Buttons&(1<<index))!=0; }
        PadCommand Move() {
            if(Down(11)!=Down(12))return Down(11)?PadCommand.Up:PadCommand.Down;
            if(Down(13)!=Down(14))return Down(13)?PadCommand.Left:PadCommand.Right;
            int x=Axes[0],y=Axes[1];
            int threshold=direction==PadCommand.None?17500:10500;
            if(Math.Abs(x)>=Math.Abs(y) && Math.Abs(x)>=threshold)
                return x<0?PadCommand.Left:PadCommand.Right;
            if(Math.Abs(y)>=threshold)return y<0?PadCommand.Up:PadCommand.Down;
            return PadCommand.None;
        }
        internal PadCommand Read(long now,bool testing,out bool used) {
            used=false;
            int press=Buttons&~previous;
            previous=Buttons;
            bool aux=testing && (Math.Abs((int)Axes[2])>=17500 || Math.Abs((int)Axes[3])>=17500 ||
                                Axes[4]>=17500 || Axes[5]>=17500);
            bool newAxis=aux && !extraAxis;
            extraAxis=aux;
            var move=Move();
            if(!Armed) {
                direction=PadCommand.None;
                if(Buttons==0 && move==PadCommand.None)Armed=true;
                return PadCommand.None;
            }
            bool newDirection=move!=direction;
            direction=move;
            used=press!=0 || newAxis || (newDirection && move!=PadCommand.None);
            if((press&(1<<6))!=0)return PadCommand.Inspect;
            if(testing) {
                if((press&0x600)!=0 && (Buttons&0x600)==0x600)return PadCommand.Vibrate;
                return PadCommand.None;
            }
            // SDL names face buttons by position. Nintendo's A is on the right.
            if((press&(Brand=="nintendo"?1:2))!=0)return PadCommand.Back;
            if((press&(Brand=="nintendo"?2:1))!=0)return PadCommand.Confirm;
            if(move==PadCommand.None || (!newDirection && now<repeat))return PadCommand.None;
            repeat=now+(newDirection?390:115);
            return move;
        }
    }

    // Nothing is resolved through the application's DLL search path. The exact SDL binary is
    // pinned even for an installed game. The first-run fallback is a resource in the launcher.
    sealed class PadSdl : IDisposable {
        const string Expected="1f98969319302a100931f4385e5918a0bd53ab07773040682d22e7edb54858c0";
        const int DllSize=2844160;
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern IntPtr LoadLibraryExW(string file,IntPtr reserved,uint flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern uint GetModuleFileNameW(IntPtr lib,StringBuilder name,int size);
        [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Ansi)]
        static extern IntPtr GetProcAddress(IntPtr lib,string name);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr lib);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte Init(uint flags);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Events(byte yes);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void VoidFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr ListIds(out int count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr Open(uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Release(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte Connected(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte ButtonState(IntPtr handle,int index);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate short Axis(IntPtr handle,int index);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int RealType(uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Mapped(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate ushort Vendor(IntPtr handle);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int LabelFn(IntPtr handle,int index);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate byte Pulse(IntPtr handle,ushort low,ushort high,uint ms);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Power(IntPtr handle,out int percent);
        IntPtr module;
        string temporary;
        bool started;
        Init init;
        VoidFn update,quit;
        ListIds ids;
        Release close,free;
        Open open;
        Connected connected;
        ButtonState button;
        Axis axis;
        RealType real;
        Mapped mapped;
        Vendor vendor;
        LabelFn label;
        Pulse rumble;
        Power power;
        long nextScan;
        internal readonly List<PadDevice> Devices=new List<PadDevice>();

        T Bind<T>(string name) where T:class {
            IntPtr fn=GetProcAddress(module,"SDL_"+name);
            if(fn==IntPtr.Zero)throw new EntryPointNotFoundException(name);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(fn,typeof(T));
        }
        static byte[] ReadLibrary(Stream source) {
            byte[] data=new byte[DllSize];
            for(int offset=0;offset<data.Length;) {
                int n=source.Read(data,offset,data.Length-offset);
                if(n==0)return null;
                offset+=n;
            }
            if(source.ReadByte()!=-1)return null;
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant()==Expected ? data : null;
        }
        static byte[] LibraryBytes() {
            // Use installed bytes when possible. Never execute a local DLL in place.
            string candidate=Path.Combine(Game,"SDL3.dll");
            try {
                if(File.Exists(candidate) && new FileInfo(candidate).Length==DllSize) {
                    using(var file=File.OpenRead(candidate)) {
                        byte[] trusted=ReadLibrary(file);
                        if(trusted!=null)return trusted;
                    }
                }
            } catch(IOException){} catch(UnauthorizedAccessException){}
            using(var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("Kit.zip")) {
                if(resource==null)return null;
                using(var archive=new ZipArchive(resource,ZipArchiveMode.Read)) {
                    var item=archive.GetEntry("OrbTools/redist/SDL3-3.4.16-win32-x64.zip");
                    if(item==null || item.Length>4194304)return null;
                    using(var nested=new MemoryStream()) {
                        using(var src=item.Open())src.CopyTo(nested);
                        nested.Position=0;
                        using(var bundle=new ZipArchive(nested,ZipArchiveMode.Read)) {
                            var dll=bundle.GetEntry("SDL3.dll");
                            if(dll==null || dll.Length!=DllSize)return null;
                            using(var stream=dll.Open())return ReadLibrary(stream);
                        }
                    }
                }
            }
        }
        internal void Load() {
            byte[] data=LibraryBytes();
            if(data==null)throw new InvalidDataException("SDL3");
            var path=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"Witchware-SDL-"+Guid.NewGuid().ToString("N")+".dll"));
            if(path.StartsWith(@"\\",StringComparison.Ordinal) || IntPtr.Size!=8)throw new IOException("SDL location");
            using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                temporary=path;
                file.Write(data,0,data.Length);
            }
            // Lock bytes and path against replacement throughout verification and loading.
            using(var locked=File.OpenRead(path)) {
                if(ReadLibrary(locked)==null)throw new InvalidDataException("SDL3");
                module=LoadLibraryExW(path,IntPtr.Zero,0x800); // LOAD_LIBRARY_SEARCH_SYSTEM32
                if(module==IntPtr.Zero)throw new DllNotFoundException("SDL3");
                var name=new StringBuilder(32768);
                if(GetModuleFileNameW(module,name,name.Capacity)==0 ||
                   !path.Equals(name.ToString(),StringComparison.OrdinalIgnoreCase))throw new IOException("SDL location");
            }
            init=Bind<Init>("Init"); quit=Bind<VoidFn>("Quit");
            update=Bind<VoidFn>("UpdateGamepads"); ids=Bind<ListIds>("GetGamepads");
            open=Bind<Open>("OpenGamepad"); close=Bind<Release>("CloseGamepad"); free=Bind<Release>("free");
            connected=Bind<Connected>("GamepadConnected"); button=Bind<ButtonState>("GetGamepadButton");
            axis=Bind<Axis>("GetGamepadAxis"); real=Bind<RealType>("GetRealGamepadTypeForID");
            mapped=Bind<Mapped>("GetGamepadType"); vendor=Bind<Vendor>("GetGamepadVendor");
            label=Bind<LabelFn>("GetGamepadButtonLabel"); rumble=Bind<Pulse>("RumbleGamepad");
            power=Bind<Power>("GetGamepadPowerInfo");
        }
        internal void Start() {
            if(module==IntPtr.Zero)Load();
            if(init(0x2000)==0) {quit();throw new IOException("SDL_INIT_GAMEPAD");}
            started=true;
            Bind<Events>("SetGamepadEventsEnabled")(0);
            Bind<Events>("SetJoystickEventsEnabled")(0);
            nextScan=0;
        }
        internal void Stop() {
            foreach(var d in Devices)close(d.Handle);
            Devices.Clear();
            if(started)quit();
            started=false;
        }
        public void Dispose() {
            Stop();
            if(module!=IntPtr.Zero)FreeLibrary(module);
            module=IntPtr.Zero;
            if(temporary==null)return;
            try {File.Delete(temporary);} catch(IOException){} catch(UnauthorizedAccessException){}
            temporary=null;
        }
        void Scan() {
            int count;
            IntPtr data=ids(out count);
            if(data==IntPtr.Zero)return;
            try {
                for(int i=0;i<count && Devices.Count<8;i++) {
                    uint id=unchecked((uint)Marshal.ReadInt32(data,4*i));
                    if(id==0 || Devices.Exists(d=>d.Id==id))continue;
                    IntPtr h=open(id);
                    if(h!=IntPtr.Zero)Devices.Add(new PadDevice(id,h,
                        PadDevice.Identify(real(id),mapped(h),vendor(h),label(h,0))));
                }
            } finally {free(data);}
        }
        internal void Sample(long now,bool testing) {
            update();
            for(int i=Devices.Count-1;i>=0;i--) {
                if(connected(Devices[i].Handle)!=0)continue;
                close(Devices[i].Handle);
                Devices.RemoveAt(i);
                nextScan=0;
            }
            if(now>=nextScan) {Scan();nextScan=now+650;}
            foreach(var d in Devices) {
                d.Buttons=0;
                for(int i=0;i<(testing?21:15);i++)
                    if(button(d.Handle,i)!=0)d.Buttons|=1<<i;
                for(int i=0;i<(testing?6:2);i++)d.Axes[i]=axis(d.Handle,i);
                if(testing && now>=d.BatteryDue) {
                    int pct;
                    int value=power(d.Handle,out pct);
                    d.BatteryDue=now+1200;
                    string suffix=pct>=0 && pct<=100?"   "+pct+" %":"";
                    d.Battery=value==1?"Батарея"+suffix:value==2?"Питание по кабелю":
                              value==3?"Заряжается"+suffix:value==4?"Заряжен":"Заряд неизвестен";
                }
            }
        }
        internal bool Buzz(PadDevice d,int strength) {
            ushort level=TestMotorLevel(strength);
            return level>0 && d!=null && Devices.Contains(d) && rumble(d.Handle,level,level,270)!=0;
        }
    }

    // XInput has no duration parameter. Stop the pulse independently of the UI
    // message pump and synchronously on loss of focus or closing the page.
    sealed class XboxPulse {
        [StructLayout(LayoutKind.Sequential,Size=16)] struct State {}
        [StructLayout(LayoutKind.Sequential)] internal struct Motors { internal ushort Low,High; }
        [DllImport("XInput1_4.dll",ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern uint XInputGetState(int slot,out State state);
        [DllImport("XInput1_4.dll",ExactSpelling=true),DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern uint XInputSetState(int slot,ref Motors motors);
        readonly object gate=new object();
        readonly Func<int,bool> connected;
        readonly Func<int,Motors,bool> send;
        System.Threading.Timer stop;
        int active=-1;

        internal XboxPulse():this(i=>{State state;return XInputGetState(i,out state)==0;},
                                  (i,m)=>XInputSetState(i,ref m)==0) {}
        internal XboxPulse(Func<int,bool> check,Func<int,Motors,bool> write) {connected=check;send=write;}

        internal string Run(int strength) {
            lock(gate) {
                if(active>=0)return "Идёт проверка вибрации…";
                if(strength<=0 || strength>100)return "Увеличьте силу вибрации.";
                int slot=-1;
                for(int i=0;i<4;i++)if(connected(i)) {
                    if(slot>=0)return "Для проверки оставьте один геймпад Xbox.";
                    slot=i;
                }
                if(slot<0)return "Геймпад XInput не найден. Проверьте подключение.";
                ushort level=TestMotorLevel(strength);
                var motors=new Motors {Low=level,High=level};
                if(!send(slot,motors))return "XInput не принял команду вибрации.";
                active=slot;
                try {
                    var token=new object();
                    pulseId=token;
                    stop=new System.Threading.Timer(id=>{lock(gate)if(id==pulseId)Stop();},token,270,-1);
                } catch {Stop();throw;}
                return "XInput принял команду  ·  "+strength+" %";
            }
        }
        object pulseId;
        internal void Stop(){
            lock(gate) {
                pulseId=null;
                if(stop!=null)stop.Dispose();
                stop=null;
                if(active>=0)send(active,new Motors());
                active=-1;
            }
        }
    }

    // Same UI thread as the form. Never synthesise keyboard or mouse events.
    sealed class AtelierInputController : IMessageFilter, IDisposable {
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr hwnd,int message,IntPtr wp,IntPtr lp);
        readonly OrbitalsPC owner;
        readonly PadSdl sdl=new PadSdl();
        readonly Timer timer=new Timer();
        readonly Stopwatch clock=Stopwatch.StartNew();
        bool started,disposed;
        Point lastMouse;
        Form target;
        ComboBox opened;
        int priorIndex;
        internal PadInspector Test;
        internal PadDevice Current;
        internal bool Active,Paused,Unavailable;
        internal string Brand { get {return Current==null?"":Current.Brand;} }
        bool Blocked {
            get {return disposed || Paused || owner.Disposing || owner.IsDisposed || owner.preview ||
                        (owner.working && (owner.roomPhase=="" || owner.preparingForPlay || owner.inGame)) || owner.trackedGame!=null;}
        }
        internal AtelierInputController(OrbitalsPC form) {
            owner=form;
            owner.Deactivate+=LeaveForm;
            owner.Disposed+=Closed;
            Application.AddMessageFilter(this);
            timer.Tick+=Tick;
            timer.Interval=50;
            timer.Start();
        }
        void Closed(object sender,EventArgs e) { Dispose(); }
        void LeaveForm(object sender,EventArgs e) { Unarm(); }
        internal void Unarm() {
            target=null;
            foreach(var d in sdl.Devices)d.Armed=false;
        }
        void Release() {
            if(started)sdl.Stop();
            started=false;
            target=null;
            opened=null;
            bool changed=Active || Current!=null;
            Current=null;
            Active=false;
            if(changed && !disposed)owner.AtelierInputRefresh();
        }
        internal void Pause(bool pause) {
            if(disposed || Paused==pause)return;
            Paused=pause;
            if(pause) {
                timer.Stop();
                Release();
            } else if(!Unavailable)timer.Start();
        }
        public void Dispose() {
            if(disposed)return;
            disposed=true;
            timer.Stop();
            owner.Deactivate-=LeaveForm;
            owner.Disposed-=Closed;
            Application.RemoveMessageFilter(this);
            timer.Dispose();
            Release();
            sdl.Dispose();
        }
        internal bool HasFocus(Form form) {
            return !Blocked && form!=null && !form.IsDisposed && form.IsHandleCreated &&
                (form==owner || form==Test || ((form is VirtualLanChoice || form is QuickGuide || form is ControlGuide || form is BindingDesk || form is AdventureBook || form is IncidentBook || form is ActivationWindow || form is ReleaseWindow ||
                 form is SaveDesk || form is ModDesk || form is RemovalDialog) && form.Owner==owner)) &&
                Form.ActiveForm==form && form.Visible && form.Enabled && GetForegroundWindow()==form.Handle;
        }
        public bool PreFilterMessage(ref Message msg) {
            bool key=msg.Msg==0x100 || msg.Msg==0x104;
            bool move=msg.Msg==0x200;
            if(Blocked || !(key || move || msg.Msg==0x201 || msg.Msg==0x204 || msg.Msg==0x207 ||
                            msg.Msg==0x20a || msg.Msg==0x20b || msg.Msg==0x246))return false;
            if(!Active && !key)return false;
            Control c=Control.FromChildHandle(msg.HWnd);
            if(c==null)return false;
            Form form=c.FindForm();
            if(!HasFocus(form) || (move && Control.MousePosition==lastMouse))return false;
            if(Active) {
                Active=false;
                Unarm();
                if(!key)SendMessageW(form.Handle,0x127,(IntPtr)0x10001,IntPtr.Zero);
                owner.AtelierInputRefresh();
            }
            if(key && form==Test && (Keys)msg.WParam.ToInt32()==Keys.F8 && Control.ModifierKeys==Keys.None) {
                if((msg.LParam.ToInt64()&(1L<<30))==0)Test.Close();
                return true;
            }
            return false;
        }
        void Tick(object sender,EventArgs e) {
            if(disposed)return;
            if(Blocked) { Release();timer.Interval=250;return; }
            Form form=Form.ActiveForm;
            if(!HasFocus(form)) {Unarm();timer.Interval=180;return;}
            if(target!=form) {Unarm();target=form;}
            long now=clock.ElapsedMilliseconds;
            try {
                if(!started){sdl.Start();started=true;}
                sdl.Sample(now,form==Test);
            } catch(Exception ex) {
                // Optional feature. An absent, corrupt or incompatible SDL must not prevent launch.
                Trace.WriteLine("SDL3: "+ex.GetType().Name);
                Unavailable=true;
                timer.Stop();
                Release();
                sdl.Dispose();
                if(Test!=null)Test.Invalidate();
                return;
            }
            timer.Interval=sdl.Devices.Count==0?240:30;
            var command=ReadDevices(sdl.Devices,now,form==Test);
            if(!HasFocus(form))return;
            if(form==Test) {
                if(command==PadCommand.Inspect)Test.Close();
                else {
                    if(command==PadCommand.Vibrate)Test.Buzz();
                    Test.RefreshState();
                }
                return;
            }
            if(command==PadCommand.None)return;
            if(command==PadCommand.Confirm || command==PadCommand.Back || command==PadCommand.Inspect)
                Unarm();
            // WM_CHANGEUISTATE, UIS_CLEAR / UISF_HIDEFOCUS, only for this form.
            SendMessageW(form.Handle,0x127,(IntPtr)0x10002,IntPtr.Zero);
            Navigate(form,command);
        }
        internal PadCommand ReadDevices(List<PadDevice> pads,long now,bool testing) {
            var was=Current;
            bool prior=Active;
            if(!pads.Contains(Current)) {
                Current=pads.Count==0?null:pads[0];
                Active=false;
            }
            PadCommand command=PadCommand.None;
            bool newInput=false;
            foreach(var d in pads) {
                bool used;
                PadCommand sample=d.Read(now,testing,out used);
                if(used && !newInput) {
                    newInput=true;
                    Current=d;
                    command=sample;
                    Active=true;
                    lastMouse=Control.MousePosition;
                } else if(!newInput && d==Current && Active)command=sample;
            }
            if(newInput || command!=PadCommand.None)owner.UpdateAtelier(false);
            if(prior!=Active || was!=Current)owner.AtelierInputRefresh();
            return command;
        }
        internal bool TestStrength(int strength) {
            return (Test!=null?HasFocus(Test):HasFocus(owner)) && started && sdl.Buzz(Current,strength);
        }
        static void FindControls(Control root,List<Control> list) {
            foreach(Control c in root.Controls) {
                if(!c.Visible || !c.Enabled)continue;
                if(c.CanSelect && (c.TabStop || c is RadioButton) &&
                   (c is ButtonBase || c is ComboBox || c is PadSlider || c is ListBox ||
                    (c is TextBox && !((TextBox)c).ReadOnly)))list.Add(c);
                else if(c.HasChildren)FindControls(c,list);
            }
        }
        // Prefer a neighbour in the same row/column, then use a diagonal. No wrap onto actions.
        internal static Control Nearest(List<Control> list,Control current,PadCommand dir) {
            Rectangle a=current.RectangleToScreen(current.ClientRectangle);
            int best=Int32.MaxValue;
            Control found=null;
            foreach(Control c in list) {
                if(c==current)continue;
                Rectangle b=c.RectangleToScreen(c.ClientRectangle);
                int dx=b.Left+b.Right-a.Left-a.Right, dy=b.Top+b.Bottom-a.Top-a.Bottom;
                bool horiz=dir==PadCommand.Left || dir==PadCommand.Right;
                int along=dir==PadCommand.Up?-dy:dir==PadCommand.Down?dy:dir==PadCommand.Left?-dx:dx;
                int span=horiz?a.Width+b.Width:a.Height+b.Height;
                if(along<span-8)continue;
                int across=Math.Abs(horiz?dy:dx);
                int gap=Math.Max(0,across-(horiz?a.Height+b.Height:a.Width+b.Width));
                int cost=(along-span)*3+across+gap*6;
                if(cost>=best)continue;
                best=cost;found=c;
            }
            return found;
        }
        void Choose(ComboBox combo,int index,bool remember) {
            combo.SelectedIndex=Math.Max(0,Math.Min(combo.Items.Count-1,index));
            if(remember && combo==owner.preset)owner.RememberProfile();
        }
        internal void Navigate(Form form,PadCommand command) {
            if(command==PadCommand.Inspect) {
                if(form==owner)owner.ShowAtelierPadTest();
                return;
            }
            var controls=new List<Control>();
            FindControls(form,controls);
            var current=controls.Find(c=>c.Focused);
            if(current==null && controls.Contains(form.ActiveControl))current=form.ActiveControl;
            var combo=current as ComboBox;
            if(combo!=null && combo.DroppedDown) {
                if(command==PadCommand.Back || command==PadCommand.Confirm) {
                    if(command==PadCommand.Back && combo==opened)Choose(combo,priorIndex,false);
                    combo.DroppedDown=false;
                    opened=null;
                    if(command==PadCommand.Confirm && combo==owner.preset)owner.RememberProfile();
                } else Choose(combo,combo.SelectedIndex+(command==PadCommand.Down || command==PadCommand.Right?1:-1),false);
                return;
            }
            if(command==PadCommand.Back) {
                if(form!=owner)form.Close();
                else {
                    var message=Message.Create(owner.Handle,0x100,(IntPtr)Keys.Escape,IntPtr.Zero);
                    owner.ProcessCmdKey(ref message,Keys.Escape);
                }
                return;
            }
            if(current==null) {
                if(form==owner && owner.library.Visible)(owner.selectedGame??owner.orbitalsTile).Select();
                else if(controls.Count!=0)controls[0].Select();
                return;
            }
            if(command==PadCommand.Confirm) {
                if(current is Button)((Button)current).PerformClick();
                else if(current is CheckBox)((CheckBox)current).Checked=!((CheckBox)current).Checked;
                else if(current is RadioButton)((RadioButton)current).Checked=true;
                else if(combo!=null) {
                    opened=combo;
                    priorIndex=combo.SelectedIndex;
                    combo.DroppedDown=true;
                }
                return;
            }
            var history=current as ListBox;
            if(history!=null && (command==PadCommand.Up || command==PadCommand.Down)) {
                int nextRow=history.SelectedIndex+(command==PadCommand.Down?1:-1);
                if(nextRow>=0 && nextRow<history.Items.Count) {
                    history.SelectedIndex=nextRow;
                    return;
                }
            }
            if(command==PadCommand.Left || command==PadCommand.Right) {
                int sign=command==PadCommand.Left?-1:1;
                if(combo!=null) {Choose(combo,combo.SelectedIndex+sign,true);return;}
                PadSlider slider=current as PadSlider;
                if(slider!=null) {
                    slider.Value=Math.Max(slider.Minimum,Math.Min(slider.Maximum,slider.Value+sign*slider.LargeChange));
                    return;
                }
            }
            Control next=Nearest(controls,current,command);
            if(next==null)return;
            next.Select();
            if(next is RadioButton)((RadioButton)next).Checked=true;
        }
    }

    sealed class PadInspector : Form {
        readonly AtelierInputController input;
        readonly Key pulse;
        readonly Font titleFont=new Font("Segoe UI",25,FontStyle.Bold,GraphicsUnit.Pixel);
        readonly Font textFont=new Font("Segoe UI Semibold",15,GraphicsUnit.Pixel);
        readonly Font symbolFont=new Font("Segoe UI Symbol",21,GraphicsUnit.Pixel);
        readonly short[] drawnAxes=new short[6];
        readonly int[] zones=new int[2];
        readonly Func<int,int,int,int[]> filter;
        string feedback="",drawnBattery;
        int drawnButtons;
        PadDevice drawn;
        readonly OrbitalsPC app;
        internal PadInspector(OrbitalsPC owner,AtelierInputController source) {
            app=owner;
            input=source;
            if(owner.selectedGame!=null && owner.selectedGame.Input!=null &&
               (owner.options.Visible || owner.home.Visible || owner.service.Visible)) {
                var values=owner.DisplayedInput();
                zones[0]=values.LeftZone;zones[1]=values.RightZone;
                filter=owner.selectedGame.Input.PreviewStick;
            }
            Text="Проверка геймпада";
            ClientSize=new Size(680,440);
            AutoScaleMode=AutoScaleMode.None;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.CenterParent;
            BackColor=Ink;
            ShowInTaskbar=false;
            DoubleBuffered=true;
            pulse=owner.Btn(this,"Вибрация",24,374,143,43,PanelColor,Buzz);
            pulse.Enabled=input.Current!=null;
            CancelButton=owner.Btn(this,"Готово",539,374,117,43,Ice,Close);
            Deactivate+=delegate {owner.xboxPulse.Stop();input.Unarm();};
        }
        protected override void Dispose(bool disposing) {
            if(disposing) {
                titleFont.Dispose();
                textFont.Dispose();
                symbolFont.Dispose();
            }
            base.Dispose(disposing);
        }
        internal void RefreshState() {
            PadDevice d=input.Current;
            bool changed=d!=drawn;
            if(changed)feedback="";
            drawn=d;
            if(d!=null) {
                changed|=drawnButtons!=d.Buttons || drawnBattery!=d.Battery;
                drawnButtons=d.Buttons;
                drawnBattery=d.Battery;
                for(int i=0;i<6;i++) {
                    if(drawnAxes[i]!=d.Axes[i])changed=true;
                    drawnAxes[i]=d.Axes[i];
                }
            }
            if(!changed)return;
            pulse.Enabled=d!=null;
            Invalidate();
        }
        internal void Buzz() {
            if(!input.HasFocus(this))return;
            feedback=app.PulseForInspector();
            Invalidate();
        }
        void Write(Graphics g,string value,int x,int y,int w,int h,Color color,Font font=null,
                   TextFormatFlags align=TextFormatFlags.HorizontalCenter) {
            TextRenderer.DrawText(g,value,font??textFont,new Rectangle(x,y,w,h),color,Mid|align);
        }
        void Keycap(Graphics g,PadDevice d,int index,string label,int x,int y,int w=42,bool symbol=false) {
            bool pressed=d!=null && d.Down(index);
            Tile(g,pressed?Ice:Edge,x-w/2,y-19,w,38,7);
            Tile(g,pressed?Blush:PanelColor,x-w/2+1,y-18,w-2,36,6);
            Write(g,label,x-w/2,y-19,w,37,pressed?Ink:Pale,symbol?symbolFont:textFont);
        }
        void Stick(Graphics g,PadDevice d,int at,int x,int y,string caption) {
            bool down=d!=null && d.Down(7+at);
            using(var rim=new Pen(down?Ice:Edge,2))g.DrawEllipse(rim,x-43,y-43,86,86);
            Fill(g,PanelColor,x-37,y,75,1);
            Fill(g,PanelColor,x,y-37,1,75);
            int ax=d==null?0:d.Axes[2*at], ay=d==null?0:d.Axes[2*at+1];
            int[] v=filter==null?new[]{ax,ay}:filter(ax,ay,zones[at]);
            int radius=(int)Math.Round(zones[at]*.4);
            if(radius>0)using(var area=new SolidBrush(H(0x59203e)))
                g.FillEllipse(area,x-radius,y-radius,radius*2,radius*2);
            int dx=(int)Math.Round(v[0]*36.0/32767), dy=(int)Math.Round(v[1]*36.0/32767);
            using(var thumb=new SolidBrush(down?Ice:Lilac))g.FillEllipse(thumb,x+dx-7,y+dy-7,14,14);
            if(filter!=null && d!=null) {
                int px=(int)Math.Round(ax*36.0/32767), py=(int)Math.Round(ay*36.0/32767);
                using(var raw=new SolidBrush(Gold))g.FillEllipse(raw,x+px-2,y+py-2,5,5);
                Write(g,caption+"  ·  "+zones[at]+" %",x-56,y+46,112,23,down?Blush:Muted);
                Write(g,Travel(ax,ay)+" → "+Travel(v[0],v[1]),x-61,y+69,122,24,Lilac);
            } else Write(g,caption,x-45,y+46,90,25,down?Blush:Muted);
        }
        static string Travel(int x,int y) {
            double length=Math.Sqrt((double)x*x+(double)y*y)*100/32767;
            return Math.Min(100,(int)Math.Round(length))+"%";
        }
        void Trigger(Graphics g,PadDevice d,int side,int x,string label) {
            int value=d==null?0:Math.Max(0,(int)d.Axes[4+side]);
            Write(g,label,x,80,33,26,value>0?Blush:Muted);
            Tile(g,Edge,x+42,87,121,12,4);
            int width=value*121/32767;
            if(width>0)Fill(g,Blush,x+42,87,width,12);
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(Edge))g.DrawRectangle(pen,0,0,Width-1,Height-1);
            var d=input.Current;
            bool ps=d!=null && d.Brand=="playstation", n=d!=null && d.Brand=="nintendo";
            string kind=d==null?"":ps?"PlayStation":n?"Nintendo":d.Brand=="xbox"?"Xbox":"Геймпад";
            Write(g,Text,24,12,344,39,Pale,titleFont,TextFormatFlags.Left);
            Write(g,kind,371,14,285,30,Blush,null,TextFormatFlags.Right);
            Write(g,d==null?"":d.Battery,371,42,285,24,Muted,null,TextFormatFlags.Right);
            Write(g,d==null?(input.Unavailable?"Библиотека SDL3 недоступна":"Подключите геймпад и нажмите кнопку"):
                  "Для вибрации нажмите оба бампера",24,48,342,23,Muted,null,TextFormatFlags.Left);
            Tile(g,Footer,24,76,632,276,9);
            Trigger(g,d,0,46,ps?"L2":n?"ZL":"LT");
            Trigger(g,d,1,468,ps?"R2":n?"ZR":"RT");
            Keycap(g,d,9,ps?"L1":n?"L":"LB",126,133,158);
            Keycap(g,d,10,ps?"R1":n?"R":"RB",554,133,158);
            Keycap(g,d,4,ps?"Create":n?"−":"View",292,128,80);
            Keycap(g,d,5,ps?"PS":n?"Home":"Guide",388,128,80);
            Keycap(g,d,11,"↑",125,199,42,true);
            Keycap(g,d,12,"↓",125,293,42,true);
            Keycap(g,d,13,"←",76,246,42,true);
            Keycap(g,d,14,"→",174,246,42,true);
            Stick(g,d,0,277,236,ps||n?"L3":"LS");
            Stick(g,d,1,403,236,ps||n?"R3":"RS");
            Keycap(g,d,3,ps?"△":n?"X":"Y",555,199,42,ps);
            Keycap(g,d,2,ps?"□":n?"Y":"X",506,246,42,ps);
            Keycap(g,d,1,ps?"○":n?"A":"B",604,246,42,ps);
            Keycap(g,d,0,ps?"×":n?"B":"A",555,293,42,ps);
            if(filter!=null && d!=null)Write(g,"До → после фильтра",222,329,236,21,Muted);
            Write(g,feedback==""?(filter!=null && d!=null?"Предпросмотр  ·  SDL":"Нажатые кнопки подсвечиваются"):feedback,170,369,367,24,Lilac);
            Write(g,"Закрыть  ·  "+(ps?"Options":n?"+":"Start")+" / F8 / Esc",170,395,367,24,Muted);
        }
    }
}
