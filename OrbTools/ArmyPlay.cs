// Hex3lune's WitchWare. The process lifetime and room protocol belong only to Army of Two.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    internal static partial class Army {
        const string Wheel="iroh-1.2.0-py3-none-win_amd64.whl";
        internal static string PrepareRoom(string root){
            string room=Child(root,"room"),python=Child(room,"python");
            using(var kit=new ZipArchive(Resource("Kit.zip"),ZipArchiveMode.Read))
            using(var zip=BundledPython(kit)){
                if(!Directory.Exists(python) || !MatchesPython(python,zip)){
                    string stage=Child(room,"staging-"+Guid.NewGuid().ToString("N"));
                    ExtractInterpreter(stage,zip);
                    CheckRecoveryPath(python);
                    if(Directory.Exists(python))Directory.Move(python,Child(room,"previous-"+Guid.NewGuid().ToString("N")));
                    Directory.Move(stage,python);
                }
                foreach(var resource in new[]{"redist/"+Wheel,"rtc/bin/datachannel.dll"}){
                string target=Child(room,resource);
                var item=kit.GetEntry("OrbTools/"+resource);
                if(item==null)throw new IOException("Не найден сетевой компонент WitchWare.");
                if(!MatchesEntry(target,item)){
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    string tmp=target+"."+Guid.NewGuid().ToString("N");
                    try{
                        using(var dst=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        using(var src=item.Open())src.CopyTo(dst);
                        if(!MatchesEntry(tmp,item))throw new IOException("Не удалось проверить сетевой компонент.");
                        Commit(tmp,target);
                    }finally{if(File.Exists(tmp))File.Delete(tmp);}
                }
                }
            }
            return Child(python,"python.exe");
        }
        internal static ProcessStartInfo GameInfo(string root,string mode,Video v){
            if(mode!="solo" && mode!="host" && mode!="guest")throw new ArgumentException("Проверьте режим игры.");
            bool host=mode=="host",guest=mode=="guest",net=host||guest;
            string[] args={
                "--user_data_root="+Child(root,"profile"),"--cache_root="+Child(root,"cache"),
                "--ao2_game_language=ru","--ao2_fps_target="+v.Fps,
                "--ao2_native_gpu_resolution_scale="+Scales[v.Scale],"--ao2_fps_unlock=true",
                "--fullscreen="+Modes[v.Display==0?0:1],"--ww_borderless="+OnOff[v.Display==2?1:0],
                "--window_width="+Sizes[v.Scale].Split('x')[0],"--window_height="+Sizes[v.Scale].Split('x')[1],
                "--ao2_decouple=true","--ao2_fps_unlock_mode=1","--ao2_steam=false","--ao2_net_mode=lan",
                "--ww_room="+(net?"true":"false"),"--ao2_coop_server="+(host?"true":"false"),
                "--ao2_invites="+(net?"true":"false"),"--ao2_invite_port=18491",
                "--net_bind_ip="+(guest?"127.18.6.4":"127.18.6.1"),"--max_local_users="+(net?"1":"2"),
                "--ao2_coop_debug=false","--ao2_coop_sync_trace=false","--log_to_files=false",
                "--net_gamertag="+(guest?"Salem":"Rios")
            };
            string flags=String.Join(" ",args.Select(Q))+(guest?" --ao2_coop_host=127.18.6.3 --ww_wait_host=true":"");
            return new ProcessStartInfo(Child(root,Exe),flags){WorkingDirectory=root,UseShellExecute=false};
        }
        internal static ProcessStartInfo RoomInfo(string root,string python,string mode,Video v,string kind="room"){
            if(mode!="host" && mode!="guest")throw new ArgumentException("Выберите роль в комнате.");
            if(!new[]{"room","codes","lan","ip","vlan","find"}.Contains(kind))throw new ArgumentException("Способ связи не выбран.");
            string args=kind=="find"?"find":mode+" "+BuildId+" "+v.Fps+" "+kind;
            var info=new ProcessStartInfo(python,"-I -S -B -X utf8 -u "+Q(Child(root,@"room\army_room.py"))+" "+args) {
                WorkingDirectory=Child(root,"room"),UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            info.EnvironmentVariables["WITCHWARE_PAIR_UI"]="1";
            if(kind=="vlan")info.EnvironmentVariables["WITCHWARE_LAUNCHER"]=LauncherFile;
            return info;
        }
        internal static bool Invite(string code){
            return Kind(code)!=null;
        }
        internal static string Kind(string code){
            if(String.IsNullOrEmpty(code) || code.Length>8192)return null;
            if(code.Length==75 && Regex.IsMatch(code,@"\A(WWA1|WAL1)-[A-Za-z0-9_-]{69}[AQgw]\z"))
                return code.StartsWith("WAL1-",StringComparison.Ordinal)?"vlan":"room";
            if(Regex.IsMatch(code,@"\AWAI1-[A-Za-z0-9_-]{32}\z"))return "ip";
            return Regex.IsMatch(code,@"\AWWA2-H-[A-Za-z0-9_-]{16,8185}\z")?"codes":null;
        }
        internal static bool Reply(string code){
            return code!=null && code.Length<=8192 && Regex.IsMatch(code,@"\AWWA2-J-[A-Za-z0-9_-]{16,8185}\z");
        }
        internal static string Mission(int n){
            switch(n){
                case 1:return "Сомали";
                case 4:return "Афганистан";
                case 5:return "Ирак";
                case 6:return "Авианосец";
                case 7:return "Китай";
                case 8:return "Майами";
                default:return "";
            }
        }
        // No strings from the process or a peer enter the Discord payload.
        internal static string[] Card(string mode,bool playing,int stage,bool disconnected){
            if(!playing){
                string activity=mode=="install"?"Установка игры":mode=="verify"?"Проверка файлов":mode=="refresh"?"Обновление компонентов":
                    mode=="preferences"?"Настройки игры":mode=="service"?"Файлы игры":mode=="setup"?"Подготовка установки":
                    mode=="host"?"Ждёт напарника · 1/2":mode=="guest"?"Подключается к ведущему":
                    mode=="network"||mode=="entry"||mode=="address"||mode=="more"?"Кампания по сети":"В библиотеке";
                return new[]{Title,activity};
            }
            bool duo=mode=="host" || mode=="guest";
            bool split=stage>=17 && stage<=24 && Mission(stage-16)!="";
            string level=Mission(split?stage-16:stage);
            string details=level!=""?"Кампания · "+level:stage==100?"Главное меню":stage==101?"Лобби":
                stage==102?"Противостояние":stage==103?"Выбор миссии":"Загрузка";
            string role=duo?(disconnected?"Комната закрыта":
                (mode=="host"?"Кооператив · Ведущий · 2/2":"Кооператив · Напарник · 2/2")):
                split?"Разделённый экран · 2 игрока":level!=""?"Одиночная игра":"На одном ПК";
            return new[]{details,role};
        }
        internal sealed class Activity : IDisposable {
            MemoryMappedFile file;
            MemoryMappedViewAccessor view;
            internal void Open(ProcessStartInfo launch){
                try{
                    string name=@"Local\WWArmy_"+Guid.NewGuid().ToString("N");
                    file=MemoryMappedFile.CreateNew(name,4,MemoryMappedFileAccess.ReadWrite);
                    view=file.CreateViewAccessor(0,4,MemoryMappedFileAccess.ReadWrite);
                    view.Write(0,0);
                    launch.EnvironmentVariables["WITCHWARE_ARMY_STATUS"]=name;
                }catch(IOException){Dispose();}
                catch(UnauthorizedAccessException){Dispose();}
            }
            internal int Scene {
                get {
                    if(view==null)return 0;
                    var n=view.ReadInt32(0);
                    return Mission(n)!="" || (n>=17 && n<=24 && Mission(n-16)!="") || (n>=100 && n<=103)?n:0;
                }
            }
            public void Dispose(){
                if(view!=null){view.Dispose();view=null;}
                if(file!=null){file.Dispose();file=null;}
            }
        }
        internal static string Reason(string reason){
            if(reason.StartsWith("fps ") && Rates.Contains(reason.Substring(4)))
                return "У напарника выбран лимит "+reason.Substring(4)+" FPS. Выберите одинаковый лимит и создайте комнату заново.";
            switch(reason){
                case "version":return "Разные сборки Army of Two. Обновите игру на обоих ПК.";
                case "invite":return "Скопируйте код Army of Two целиком. Для входа нужен код ведущего, для ответа — код напарника.";
                case "lan":return "Нет связи по LAN. Проверьте адрес ведущего, общую сеть или VPN и доступ через брандмауэр.";
                case "ip":return "Нет связи по IP. Проверьте публичный IPv4 и порт 47017 TCP и UDP у ведущего.";
                case "rtc":return "Прямое соединение не удалось. Создайте новые коды или попробуйте обычную комнату.";
                case "adapter":return "Адаптер Wintun не запущен. Для виртуальной LAN подтвердите запрос Windows на обоих ПК или используйте обычную комнату.";
                case "busy":return "Сетевые порты Army of Two заняты. Закройте другую копию игры или комнаты.";
                case "module":return "Не удалось загрузить сетевой компонент. Проверьте файлы игры.";
                case "timeout":case "expired":return "Время ожидания истекло. Создайте комнату заново.";
                case "declined":return "Ведущий отменил вход в комнату.";
                case "lost":return "Связь с напарником прервалась. Создайте комнату заново.";
                case "offline":return "Нет связи с комнатой. Проверьте интернет и запросите новый код.";
                default:return "Не удалось запустить комнату Army of Two. Проверьте установку и соединение.";
            }
        }
    }

    CancellationTokenSource armyStop;
    Process armyProcess,armyRoom;
    bool armyClosePending,armyPlaying,armyApproved;
    long armyActivityTime;
    string armyActivity="";
    int armyScene;
    bool armyDisconnected;
    static string ArmyHints(string mode){
        bool guest=mode=="guest",net=guest || mode=="host";
        return net?(guest?"Останьтесь в главном меню. Когда ведущий\nвыберет миссию, игра сама перенесёт вас в лобби.\nНажимать «Найти игру» не нужно.":"«Кампания» → «Создать игру» → «Новая миссия».\nВыберите карту и сложность. Дождитесь напарника.\nКогда увидите оба имени в лобби, начните игру."):"Кампания доступна в одиночку и на разделённом\nэкране. F1 открывает настройки в игре.";
    }
    void ArmyWatch(Army.Activity activity){
        if(!armyPlaying || armyProcess==null || armyProcess.HasExited)return;
        int now=activity.Scene;
        if(armyScene==now)return;
        armyScene=now;
        if(!armyDisconnected){
            armyStatus.Text=Army.Card(armySection,true,now,false)[0];
            bool online=armySection=="host" || armySection=="guest";
            if(online && now==101)armyInstructions.Text=armySection=="host"?
                "Дождитесь обоих имён в лобби и начните игру.":
                "Вы в лобби. Миссию запустит ведущий.";
            else if(now>0 && now<25)armyInstructions.Text=online?
                "Комната открыта. Не закрывайте лаунчер во время\nигры. F1 открывает настройки в игре.":
                "F1 открывает настройки в игре. После выхода\nвы вернётесь на страницу Army of Two.";
            else if(now==100 || now==103)armyInstructions.Text=ArmyHints(armySection);
        }
        ArmyPresenceChanged();
    }
    void ArmyPresenceChanged(){
        if(!preview && ArmyVisible)PublishArmy();
    }
    void PublishArmy(){
        if(!ArmyVisible || preview)return;
        string mode=armyPlaying?"game":armySection;
        if(armyActivity!=mode){
            armyActivity=mode;
            armyActivityTime=(DateTime.UtcNow.Ticks-621355968000000000L)/TimeSpan.TicksPerSecond;
        }
        if(presence==null)return;
        if(!armyPlaying && armyWork!=null){ArmyProgressCard(armyWork);return;}
        string[] card=Army.Card(armySection,armyPlaying,armyScene,armyDisconnected);
        // Only a live, ordinary invitation is shareable, after the player's opt-in.
        bool invite=!armyPlaying && working && armySection=="host" && armyOptIn && armyKind=="room" &&
            armyInvite!=null && armyInvite.Visible && Army.Kind(armyInvite.Text)=="room";
        bool accept=!working && deskKey==null && (armySection=="home" || armySection=="network");
        string details=invite?"Army of Two · Ждёт напарника":card[0];
        string fallback=armyPlaying?Army.Title+" · "+details:invite?details:Army.Title+" · "+card[1];
        presence.Set(invite?"Комната Army of Two":armyPlaying?Army.Title:Brand,details,card[1],invite,accept,
            armyPlaying?armyTile.AssetKey:"witchware",armyPlaying?Army.Title:Brand,!armyPlaying && !invite,
            armyActivityTime,fallback,invite?armyInvite.Text:null);
    }
    void ArmyBegin(string mode){
        working=true;
        armyStop=new CancellationTokenSource();
        armyClosePending=false;armyApproved=false;armyOptIn=false;
        ArmyWorkStart(mode);
        ArmyWaiting(mode);
    }
    bool ArmyEnd(){
        ArmyDisconnectInvite();
        working=false;armyPlaying=false;
        armyWork=null;armyJob="";
        Text=Brand+"  ·  "+Army.Title;
        armyStop.Dispose();armyStop=null;
        if(armyClosePending){Close();return true;}
        UpdateArmyTile();
        return false;
    }
    void ArmyCancel(bool close){
        if(!working || armyStop==null)return;
        if(armyPlaying){
            if(close)AtelierPrompt.Ask(this,"Сначала выйдите из Army of Two. Во время игры лаунчер поддерживает комнату.",Army.Title);
            return;
        }
        armyClosePending|=close;
        ArmyDisconnectInvite();
        if(armySendAnswer!=null)armySendAnswer.Enabled=false;
        if(armyDiscord!=null)armyDiscord.Enabled=false;
        armySubmit.Enabled=armyCancel.Enabled=false;
        armyStatus.Text=armySection=="install"?"Сохранение хода установки…":"Завершение…";
        if(armyWork!=null){
            armyWork=new Army.Work(armyJob,armySection=="install"?Army.Work.Pausing:Army.Work.Stop,armyWork.All);
            Text=armyWork.Details+"  ·  "+Brand;
            ArmyPresenceChanged();
        }
        armyStop.Cancel();
        if(armyRoom!=null)try{armyRoom.StandardInput.WriteLine("close");}catch{}
    }
    static string ArmyAmount(long bytes,long total){
        return total>=1073741824L?(bytes/1073741824.0).ToString("0.00")+" ГБ":
                                  (bytes/1048576.0).ToString("0.0")+" МБ";
    }
    Action<string,int> ArmyReporter(CancellationTokenSource operation,Army.Counters counts){
        string last="";
        int pct=-1,n=-1;
        var clock=Stopwatch.StartNew();
        return (stage,percent)=>{
            if(stage==last && pct==percent &&
                (n==counts.Count || (clock.ElapsedMilliseconds<80 && counts.Count!=counts.Total)))return;
            last=stage;pct=percent;n=counts.Count;
            clock.Restart();
            int number=counts.Count,total=counts.Total;
            long bytes=counts.Bytes,size=counts.Size;
            BeginInvoke((Action)delegate{
                if(operation!=armyStop || operation.IsCancellationRequested)return;
                ArmyReport(stage,percent,number,total,bytes,size);
            });
        };
    }
    async void ArmyUpgrade(){
        if(working || preview)return;
        if(!EnsureActivation(false)){Library();return;}
        string folder=armyRoot,other=HasInstall(Root)?Root:SavedFolder(GameId);
        ArmyBegin("refresh");
        var operation=armyStop;
        Exception error=null;
        bool paused=false;
        try{
            var counts=new Army.Counters();
            var report=ArmyReporter(operation,counts);
            await Task.Run(()=>Army.Refresh(folder,other,report,operation.Token,counts));
        }catch(OperationCanceledException){paused=true;}
        catch(Exception e){error=e;}
        if(ArmyEnd())return;
        if(paused){Library();return;}
        if(error!=null){ArmySetup(error.Message);return;}
        ArmyHome();
    }
    async void ArmyFiles(bool verify){
        if(working || preview)return;
        string disc="",target=armyRoot,tu="";
        try{
            if(!verify){
                armySource=armyPath.Text.Trim();armyTarget=armyInstallTo.Text.Trim();
                disc=Army.FindDisc(armySource);
                string orbitals=HasInstall(Root)?Root:SavedFolder(GameId);
                target=Army.Destination(armyTarget,disc,orbitals);
                tu=Army.UpdateFor(armyTu,disc,LauncherDirectory,target);
                if(!EnsureActivation(false))return;
            }
        }catch(Exception e){ArmyProblem(e);return;}
        ArmyBegin(verify?"verify":"install");
        var operation=armyStop;
        var token=operation.Token;
        Exception error=null;
        bool paused=false;
        var counts=new Army.Counters();
        var progress=ArmyReporter(operation,counts);
        try{
            await Task.Run(delegate {
                if(verify)Army.Verify(target,progress,token,counts);
                else Army.Install(disc,target,tu,token,progress,()=>{
                    Store(ArmyKey,"Source",armySource);Store(ArmyKey,"Destination",target);
                },counts);
            });
            if(!verify){
                RememberFolder(Army.Id,target);
                armyRoot=target;armyTarget=target;
            }
        }catch(OperationCanceledException){paused=true;}
        catch(Exception e){error=e;}
        if(ArmyEnd())return;
        if(paused){if(verify)ArmyService();else ArmySetup();return;}
        if(error!=null){
            if(verify){ArmyService();ArmyProblem(error);}
            else ArmySetup(error.Message);
            return;
        }
        ArmyHome();
        if(verify)AtelierPrompt.Ask(this,"Все файлы Army of Two и обновление TU2 прошли проверку.",Army.Title);
    }
    void ArmySubmit(){
        if(armyInvite.Visible){
            try{
                if(Army.Invite(armyInvite.Text) || Army.Reply(armyInvite.Text) ||
                    (armyKind=="lan" && ArmyPrivateIp(armyInvite.Text))){
                    Clipboard.SetText(armyInvite.Text);armySubmit.Text=armyKind=="lan"?"IP скопирован":"Код скопирован";
                }
            }catch{armyInvite.SelectAll();armyInvite.Focus();}
            return;
        }
        if(armyRoom==null || armySection!="host" || armyApproved)return;
        armyApproved=true;armySubmit.Enabled=false;
        try{armyRoom.StandardInput.WriteLine("approve");}
        catch{ArmyCancel(false);}
    }
    async Task MonitorArmyRoom(Process child,bool host,bool opening,CancellationToken cancelToken){
        for(;;){
            string row=await child.StandardOutput.ReadLineAsync();
            cancelToken.ThrowIfCancellationRequested();
            if(row==null)throw new IOException(Army.Reason(opening?"offline":"lost"));
            if(row.StartsWith("@error "))throw new IOException(Army.Reason(row.Substring(7)));
            if(!opening && row=="@ended")return;
            if(opening && row=="@ready"){
                if(host && !armyApproved)throw new IOException("Комната не подтверждена.");
                ArmyHideCodes();
                armyProgress.Visible=false;
                armyProgress.Font=new System.Drawing.Font("Segoe UI",20,System.Drawing.FontStyle.Bold,System.Drawing.GraphicsUnit.Pixel);
                return;
            }
            if(opening && row.StartsWith("@copy ")){
                var code=row.Substring(6);
                if(host?Army.Kind(code)!=armyKind:armyKind!="codes" || !Army.Reply(code))
                    throw new IOException(Army.Reason("invite"));
                ArmyInvitation(code);
            }else if(opening && row.StartsWith("@lan ") && host && armyKind=="lan"){
                var ips=row.Substring(5).Split(' ').Where(ArmyPrivateIp).ToArray();
                if(ips.Length==0)throw new IOException(Army.Reason("lan"));
                ArmyInvitation(ips[0]);
                if(ips.Length>1)armyInstructions.Text="Другие адреса этого ПК\n"+String.Join("   ·   ",ips.Skip(1).Take(4));
            }else if(opening && row.StartsWith("@stun ")){
                armyFoot.Text=row=="@stun google"?"Два кода   ·   WebRTC   ·   Google STUN":
                    row=="@stun twilio"?"Два кода   ·   WebRTC   ·   Twilio STUN":
                    "STUN не ответил   ·   Проверяем прямую связь";
            }else if(opening && row=="@adapter"){
                armyProgress.Visible=false;
                armyStatus.Text="Подготовка виртуальной LAN";
                armyInstructions.Text="Подтвердите запуск Wintun в окне Windows.\nДождитесь подключения обоих ПК.";
            }
            else if(opening && Regex.IsMatch(row,@"^@digits [0-9]{6}$"))ArmyDigits(row.Substring(8),host);
            else if(!opening && (row=="@route direct" || row=="@route relay" || row=="@route unknown")){
                string transport=armyKind=="room" || armyKind=="vlan"?"iroh":"WebRTC";
                string route=row=="@route direct"?"Прямая связь":row=="@route relay"?"Ретранслятор n0":"Подключено";
                armyFoot.Text=ArmyMethod(armyKind)+"   ·   "+transport+"   ·   "+route;
            }else if(row=="@room-resume")armyFoot.Text="Восстанавливаем соединение с напарником…";
            else if(row=="@room-restored")armyFoot.Text="Связь с напарником восстановлена";
        }
    }
    static void StopArmyRoom(Process child){
        if(child==null)return;
        try{
            if(!child.HasExited){
                try{child.StandardInput.WriteLine("close");child.StandardInput.Close();}catch{}
                if(!child.WaitForExit(5500) && !child.HasExited){child.Kill();child.WaitForExit(2000);}
            }
        }catch(InvalidOperationException){}
    }
    async void ArmyLaunch(string mode,string code,string kind="room"){
        if(preview || working || !armyTile.Ready)return;
        bool net=mode!="solo",guest=mode=="guest";
        if(guest && (kind=="lan"?!ArmyPrivateIp(code):Army.Kind(code)!=kind)){
            AtelierPrompt.Ask(this,Army.Reason("invite"),Army.Title);return;
        }
        if(!EnsureActivation(false))return;
        armyKind=kind;
        armyOpeningCode=guest && kind!="lan"?ArmyFingerprint(code):"";
        ArmyBegin(mode);
        var token=armyStop.Token;
        Exception error=null;
        Task monitor=null;
        bool started=false;
        var activity=new Army.Activity();
        var watcher=new System.Windows.Forms.Timer{Interval=1200};
        watcher.Tick+=delegate{ArmyWatch(activity);};
        try{
            var video=new Army.Video(armyRoot);
            string python=await Task.Run(()=>{
                Army.CheckRuntime(armyRoot);
                token.ThrowIfCancellationRequested();
                return net?Army.PrepareRoom(armyRoot):"";
            });
            token.ThrowIfCancellationRequested();
            if(net){
                armyStatus.Text=guest?"Подключение к ведущему…":"Создание приватной комнаты…";
                armyRoom=Process.Start(Army.RoomInfo(armyRoot,python,mode,video,kind));
                armyRoom.ErrorDataReceived+=delegate{};
                armyRoom.BeginErrorReadLine();
                if(guest || kind=="ip")armyRoom.StandardInput.WriteLine(code);
                code="";
                await MonitorArmyRoom(armyRoom,!guest,true,token);
                if(armyOpeningCode!="")armyLastCode=armyOpeningCode;
                token.ThrowIfCancellationRequested();
            }
            armyStatus.Text=net?"Напарник подключён":"Игра запущена";
            armyProgress.Text=video.Size+"   ·   "+video.Fps+" FPS";armyProgress.Visible=true;
            armyInstructions.Text=ArmyHints(mode);
            armyCancel.Visible=false;
            var command=Army.GameInfo(armyRoot,mode,video);
            armyScene=0;armyDisconnected=false;
            // The same sky and season as the launcher, local to this process.
            command.EnvironmentVariables["WITCHWARE_ARMY_THEME"]=skyTheme.ToString(System.Globalization.CultureInfo.InvariantCulture);
            // Display the selected method in F1. No room code, address or credential crosses this boundary.
            command.EnvironmentVariables["WITCHWARE_ARMY_METHOD"]=net?kind:"solo";
            activity.Open(command);
            armyProcess=Process.Start(command);
            started=true;
            armyPlaying=true;SetInGame(true);ArmyPresenceChanged();watcher.Start();
            var gameWait=Task.Run(()=>armyProcess.WaitForExit());
            if(net){
                monitor=MonitorArmyRoom(armyRoom,!guest,false,token);
                if(await Task.WhenAny(gameWait,monitor)==monitor){
                    armyDisconnected=true;ArmyPresenceChanged();
                    armyStatus.Text="Комната закрыта";
                    armyFoot.Text=monitor.Status==TaskStatus.RanToCompletion?"Напарник вышел из игры":"Соединение с напарником прервалось";
                    armyInstructions.Text="Выйдите из игры и создайте новую комнату.";
                }
            }
            await gameWait;
            watcher.Stop();
            if(armyProcess.ExitCode!=0)
                throw new IOException("Игра завершилась с кодом "+armyProcess.ExitCode+". Проверьте файлы и настройки графики.");
        }catch(OperationCanceledException){}
        catch(Exception e){error=e;}
        ArmyDisconnectInvite();
        try{
            if(armyRoom!=null){
                armyStop.Cancel();
                var child=armyRoom;
                await Task.Run(()=>StopArmyRoom(child));
                if(monitor!=null)try{await monitor;}catch{}
                child.Dispose();armyRoom=null;
            }
        }catch(Exception e){if(error==null)error=e;}
        finally{
            watcher.Dispose();activity.Dispose();
            if(armyProcess!=null){armyProcess.Dispose();armyProcess=null;}
            if(started)SetInGame(false);
        }
        if(ArmyEnd())return;
        if(!armyTile.Ready)ArmySetup();
        else if(net && !started && kind!="room")ArmyMore();
        else if(net && !started)ArmyNetwork();
        else ArmyHome();
        if(error!=null)ArmyProblem(error);
    }
}
