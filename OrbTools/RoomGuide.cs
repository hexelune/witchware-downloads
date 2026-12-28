// Hex3lune's WitchWare. AGPL-3.0 with the terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    Panel roomStart,codePane,roomSheet;
    Key hostRoom,joinRoom,moreWays,enterRoom,roomPaste,roomCopy,roomDiscord,roomOK,roomLog;
    TextBox roomCode;
    Label codeFeedback,codeIntro,codeHint,codeCaption,discordCard;
    Key leaveEntry,roomSettings;
    Panel roomFooter;
    string queuedCode;
    bool viaDiscord,inviteOptIn;

    Key RouteCard(Control p,string caption,string sub,int y,string glyph,bool primary,Action go) {
        var b=Btn(p,caption,0,y,AreaW,83,primary?Ice:PanelColor,go,glyph);
        b.Subtitle=sub;
        b.AccessibleName=caption;
        b.AccessibleDescription=sub;
        return b;
    }
    const string RoomPrivacy="Напарник и узел связи n0 видят ваш IP.\nРоутер может временно открыть порт через UPnP.";
    // Only the text shown by the launcher. Every transport uses the same in-game sequence.
    const string OrbitalsControlStep="Игра сразу откроет выбор управления.";
    static string OrbitalsNetworkHint(bool host) {
        return OrbitalsControlStep+"\nВыберите разных героев и подтвердите готовность.\n"+
            (host?"Когда оба готовы, запустите уровень.":"Дождитесь, пока ведущий запустит уровень.");
    }
    void BuildRoomScreens() {
        BuildRoomFooter();
        roomStart=new Panel {Bounds=home.ClientRectangle,BackColor=Ink,Visible=false};
        codePane=new Panel {Bounds=home.ClientRectangle,BackColor=Ink,Visible=false};
        home.Controls.Add(roomStart);home.Controls.Add(codePane);
        TextAt(roomStart,OrbitalsControlStep,0,0,AreaW,29,17,Lilac,true);
        hostRoom=RouteCard(roomStart,"Создать комнату","Отправлю код и запущу уровень",43,"host",true,
            delegate { if(!preview && roomStart.Visible && !working){roomNet.Checked=true;Run("web-host");} });
        joinRoom=RouteCard(roomStart,"Войти по коду","Введу код и выберу героя",138,"join",false,()=>EnterRoom());
        TextAt(roomStart,RoomPrivacy,0,245,AreaW,61,15,Muted);
        roomStart.Paint+=delegate(object s,PaintEventArgs e){Fill(e.Graphics,Edge,0,313,AreaW,1);};
        Btn(roomStart,"К игре",0,342,153,49,PanelColor,Home,"back");
        moreWays=Btn(roomStart,"Другие способы",166,342,290,49,PanelColor,MoreWays,"lan");
        tips.SetToolTip(moreWays,"Виртуальная LAN, общая сеть, прямой IP и два кода");
        codeIntro=TextAt(codePane,"",0,0,AreaW,53,16,Pale);
        codeCaption=TextAt(codePane,"Приглашение",0,79,AreaW,26,15,Lilac,true);
        roomCode=new TextBox {Bounds=new Rectangle(0,118,300,38),MaxLength=8192,Font=new Font("Segoe UI",18,GraphicsUnit.Pixel),
            BackColor=PanelColor,ForeColor=Pale,BorderStyle=BorderStyle.FixedSingle,UseSystemPasswordChar=true,
            AccessibleName="Код приглашения",TabIndex=0};
        codePane.Controls.Add(roomCode);
        roomCode.TextChanged+=delegate{ValidateRoomCode();};
        roomPaste=Btn(codePane,"Вставить",312,111,144,46,PanelColor,delegate{
            try {
                roomCode.Clear();
                string text=Clipboard.GetText().Trim();
                if(text.Length<1 || text.Length>8192) {
                    codeFeedback.Text="Скопируйте одно приглашение целиком.";
                    codeFeedback.ForeColor=Gold;return;
                }
                roomCode.Text=text;
                ValidateRoomCode();
                if(enterRoom.Enabled)enterRoom.Select();else roomCode.SelectAll();
            } catch(System.Runtime.InteropServices.ExternalException) {
                codeFeedback.Text="Буфер обмена занят. Попробуйте ещё раз.";
            }
        });
        codeFeedback=TextAt(codePane,"",0,174,AreaW,58,15,Gold,true);
        codeHint=TextAt(codePane,RoomPrivacy,0,242,AreaW,85,15,Muted);
        leaveEntry=Btn(codePane,"Назад",0,342,153,49,PanelColor,NetworkPage,"back");
        enterRoom=Btn(codePane,"Подключиться",166,342,290,49,Ice,JoinByCode,"join");
        discordCard=TextAt(codePane,"Orbitals   ·   Комната для двоих",0,78,AreaW,82,19,Pale,true);
        discordCard.BackColor=PanelColor;discordCard.TextAlign=ContentAlignment.MiddleCenter;
        discordCard.Visible=false;
        BuildRoomSheet();
    }

    void ClearCodeForm(){
        StopQuickJoin();
        if(codePane==null)return;
        codePane.Visible=false;
        roomCode.Clear();
        viaDiscord=false;
        AcceptButton=null;
    }
    void MoreWays() {
        if(working || !home.Visible)return;
        ClearCodeForm();roomStart.Visible=playHub.Visible=false;
        netPane.Visible=true;
        title.Text="Другие способы";
        hint.Parent=netPane;
        hint.SetBounds(0,57,AreaW,56);
        hint.Visible=true; hint.BringToFront();
        if(roomNet.Checked)online.Checked=true;
        HomeHint();
        (online.Checked?online:directNet.Checked?directNet:localNet).Select();
    }
    void EnterRoom(string code=null,bool fromDiscord=false) {
        if(working || !home.Visible)return;
        RoomNavigation(true);
        playHub.Visible=netPane.Visible=roomStart.Visible=hint.Visible=false;
        codePane.Visible=true;
        codePane.BringToFront();
        title.Text=fromDiscord?"Вход из Discord":"Войти по коду";
        codeIntro.Text=fromDiscord?"Получено приглашение в Orbitals. Подключайтесь,\nтолько если вы знаете ведущего.":
            "Вставьте код ведущего. Способ выберет лаунчер.\n"+OrbitalsControlStep;
        viaDiscord=fromDiscord;
        discordCard.Visible=fromDiscord;
        codeCaption.Visible=roomCode.Visible=roomPaste.Visible=!fromDiscord;
        leaveEntry.Text=fromDiscord?"Отклонить":"Назад";
        roomCode.Text=code??"";
        ValidateRoomCode();
        if(fromDiscord){
            codeFeedback.Text="Приглашение получено. Код вводить не нужно.";
            leaveEntry.Select();
        } else roomCode.Select();
    }
    static bool IsRoomCode(string s) {
        return s!=null && s.Length==75 && Regex.IsMatch(s,@"\AWWQ1-[A-Za-z0-9_-]{69}[AQgw]\z");
    }
    // Only the most recent successfully connected room is remembered. The
    // fingerprint stays in this process, never in the journal or settings.
    string joiningPrint,finishedPrint;
    static string RoomPrint(string value){
        if(!IsRoomCode(value))return null;
        using(var hash=System.Security.Cryptography.SHA256.Create())
            return Convert.ToBase64String(hash.ComputeHash(System.Text.Encoding.ASCII.GetBytes(value)));
    }
    bool PreviousRoom(string value){
        return finishedPrint!=null && RoomPrint(value)==finishedPrint;
    }
    const string UsedInvite="Это приглашение из прошлой игры. Попросите ведущего создать новую комнату.";
    void ValidateRoomCode(){
        if(enterRoom==null || !codePane.Visible)return;
        string s=roomCode.Text.Trim(),warning=RoomPrivacy,mode=null;
        if(IsRoomCode(s))mode="Комната";
        else if(s.Length==75 && s.StartsWith("WWL1-",StringComparison.Ordinal) &&
                IsRoomCode("WWQ1-"+s.Substring(5))) {
            mode="Виртуальная LAN";
            warning="Wintun создаст адаптер. Нужны права администратора.\nДрайвер может остаться. Напарник и n0 видят ваш IP.\nВозможен временный проброс порта через UPnP.";
        } else if(Regex.IsMatch(s,@"\AIP1-[A-Za-z0-9_-]{32}\z")){
            mode="По IP";warning="Соединение с ПК ведущего напрямую.\nВедущий увидит ваш IP.";
        } else if(Regex.IsMatch(s,@"\AORB[12]-H-[A-Za-z0-9_-]+\z")){
            mode="Два кода";warning="После входа отправьте ответ ведущему лично.\nВ кодах есть IP. Используются STUN Google или Twilio.";
        }
        enterRoom.Enabled=mode!=null;
        codeHint.Text=warning;
        codeFeedback.ForeColor=mode!=null?H(0x95ead2):s.Length==0?Muted:Gold;
        codeFeedback.Text=mode!=null?mode+"  ·  Код распознан":s.Length==0?"Можно вставить код сочетанием Ctrl+V.":
            Regex.IsMatch(s,@"\AORB[12]-J-")?"Это ответ для ведущего. Попросите приглашение.":
            Regex.IsMatch(s,@"\A[0-9 ]{6,7}\z")?"Шесть цифр нужны для сверки. Вставьте приглашение из сообщения ведущего.":
            "Код не распознан. Скопируйте приглашение целиком, без текста сообщения.";
        bool used=PreviousRoom(s);
        if(used){
            codeFeedback.ForeColor=Gold;
            codeFeedback.Text=UsedInvite;
        }
        AcceptButton=mode!=null && !viaDiscord && !used?enterRoom:null;
    }
    void JoinByCode(){
        if(working || !codePane.Visible || !enterRoom.Enabled || preview)return;
        string code=roomCode.Text.Trim();
        bool vlan=code.StartsWith("WWL1-",StringComparison.Ordinal);
        if(code.StartsWith("IP1-",StringComparison.Ordinal))directNet.Checked=true;
        else if(code.StartsWith("ORB",StringComparison.Ordinal))online.Checked=true;
        else roomNet.Checked=true;
        ClearCodeForm();
        Run("web-join",virtualLan:vlan,invitation:code);
    }

    Label sheetStep,sheetTime,sheetMain,sheetNote;
    bool roomDetails,roomWarning,pairReceiptSent,roomResuming;
    System.Windows.Forms.Timer roomTimer;
    System.Diagnostics.Stopwatch roomAge=new System.Diagnostics.Stopwatch();
    string roomPhase="";
    void BuildRoomSheet(){
        roomSheet=new Panel {Bounds=new Rectangle(0,0,AreaW,277),BackColor=Ink,Visible=false};
        busy.Controls.Add(roomSheet);
        roomSheet.Paint+=delegate(object sender,PaintEventArgs e) {
            Tile(e.Graphics,PanelColor,0,0,AreaW,142,7);
            int step=roomPhase=="start"?3:roomPhase=="search" || roomPhase=="invite" ||
                roomPhase=="reply" || roomPhase=="contact" || roomPhase=="retry"?1:2;
            for(int i=1;i<=3;i++)Fill(e.Graphics,i<=step?Ice:Edge,19+(i-1)*142,24,134,4);
        };
        sheetStep=TextAt(roomSheet,"",16,42,255,28,15,Lilac,true);
        sheetTime=TextAt(roomSheet,"",261,42,177,28,15,Gold,true);
        sheetTime.TextAlign=ContentAlignment.TopRight;
        sheetMain=TextAt(roomSheet,"",15,69,AreaW-30,62,23,Pale,true);
        sheetStep.BackColor=sheetTime.BackColor=sheetMain.BackColor=PanelColor;
        roomCopy=Btn(roomSheet,"Копировать код",0,155,220,48,Ice,delegate{
            if(!CanShare)return;
            try {Clipboard.SetText(shareCode);roomCopy.Text="Скопировано";sheetNote.Text="Отправьте код лично напарнику. В ответ ничего копировать не нужно.";}
            catch(System.Runtime.InteropServices.ExternalException){sheetNote.Text="Буфер обмена занят. Повторите копирование.";}
        },"room");
        roomDiscord=Btn(roomSheet,"Открыть в Discord",232,155,224,48,PanelColor,ToggleInvite,"discord");
        roomOK=Btn(roomSheet,"Цифры совпадают",0,155,AreaW,48,Ice,delegate{
            if(working && confirming && roomPhase=="digits" && action=="web-host" && !preview) Send();
        });
        sheetNote=TextAt(roomSheet,"",0,217,AreaW,59,15,Muted);
        roomLog=Btn(busy,"Журнал",0,283,248,45,PanelColor,ToggleRoomLog,"guide");
        roomLog.Visible=false;
        roomTimer=new System.Windows.Forms.Timer {Interval=500};
        roomTimer.Tick+=delegate{TickRoom();};
        Disposed+=delegate{roomTimer.Dispose();if(joinTimer!=null)joinTimer.Dispose();};
    }
    bool CanShare {get{return working && !roomCancelled && roomPhase=="invite" && action=="web-host" &&
        roomAge.IsRunning && roomAge.Elapsed.TotalSeconds<180 && !String.IsNullOrEmpty(shareCode);}}
    void TickRoom(){
        if(!CanShare){
            roomTimer.Stop();
            if(roomPhase=="invite"){
                roomCopy.Enabled=roomDiscord.Enabled=false;
                title.Text="Время вышло";
                hint.Text="Это приглашение больше не действует. Вернитесь к подключению и создайте новую комнату.";
                sheetMain.Text="Приглашение истекло";
                sheetTime.Text="0:00";
                sheetNote.Text="Если напарник не вошёл, создайте новую комнату.";
                RevokeInvite();
            }
            return;
        }
        int secs=180-(int)roomAge.Elapsed.TotalSeconds;
        sheetTime.Text="Осталось  "+(secs/60)+":"+(secs%60).ToString("00");
    }
    void ToggleInvite(){
        if(!CanShare || VirtualRoom || !IsRoomCode(shareCode))return;
        if(inviteOptIn){RevokeInvite();hint.Text="Отправьте код напарнику лично. Ответный код не нужен.";sheetNote.Text="Приглашение убрано из Discord. Код комнаты всё ещё действует.";return;}
        if(!preview && (presence==null || !discordLive)){sheetNote.Text="Откройте Discord на ПК и дождитесь подключения. Или нажмите «Копировать код».";return;}
        inviteOptIn=true;
        roomDiscord.Text="Убрать из Discord";
        hint.Text="Discord может показать «Играет». Войти смогут те, кто видит вашу активность. Сообщения не отправляются автоматически.";
        sheetNote.Text="Жду подтверждения Discord. Если вход недоступен, отправьте код лично.";
        PublishPresence();
    }
    void RevokeInvite(){
        if(!inviteOptIn)return;
        inviteOptIn=false;roomDiscord.Text="Открыть в Discord";
        if(presence!=null)PublishPresence();
    }
    void EndRoomSheet(){
        roomTimer.Stop();roomAge.Reset();
        RevokeInvite();
        if(roomDetails)LayoutLog(false);
        roomDetails=roomWarning=pairReceiptSent=roomResuming=false;
        roomLog.Width=248;
        roomSheet.Visible=roomLog.Visible=false;
        roomPhase="";
        queuedCode=null;
        joiningPrint=null;
    }
    void ShowPairingFailure(bool virtualLan){
        title.Text="Нет соединения";
        hint.Text=!RelayRoom?"Проверьте выбранный режим на обоих ПК. Для новой попытки понадобится новый код.":
            virtualLan?"Подробности в журнале. Можно подключиться через обычную комнату без адаптера.":
            "Подробности в журнале. Создайте новую комнату и отправьте новое приглашение.";
    }
    void ToggleRoomLog(){
        if(!working || roomPhase=="")return;
        roomDetails=!roomDetails;
        roomLog.Text=roomDetails?"К подключению":"Журнал";
        roomSheet.Visible=!roomDetails;
        LayoutLog(roomDetails && roomPhase!="start");
        output.Visible=roomDetails;
        if(roomDetails){output.SelectionStart=output.TextLength;output.ScrollToCaret();}
        else roomSheet.BringToFront();
        telemetry.Visible=roomDetails && roomPhase=="start" && telemetry.Text.Length>0;
    }
    string VerificationStep {get{return roomResuming?"2 из 3   ·   Восстановление":"2 из 3   ·   Проверка";}}
    bool RoomRecovery(bool pending) {
        // The same room and digits remain valid. Preserve the open log and consent controls.
        if(roomResuming==pending || (roomPhase!="versions" && roomPhase!="peer" &&
            roomPhase!="digits" && roomPhase!="check"))return false;
        roomResuming=pending;
        sheetStep.Text=VerificationStep;
        return true;
    }
    void RoomStep(string phase) {
        if(!working || !RelayRoom || preparingForPlay || roomCancelled)return;
        bool host=action=="web-host";
        if(phase!="invite"){roomTimer.Stop();roomAge.Reset();RevokeInvite();}
        roomPhase=phase;
        // Keep the log open through automatic handshakes. The actual digits
        // still take priority so the guest can see what the host must verify.
        bool keepLog=roomDetails && (phase=="reply" || phase=="contact" || phase=="retry" || phase=="versions" || phase=="peer");
        if(roomDetails && !keepLog)LayoutLog(false);
        roomDetails=output.Visible=keepLog;
        roomLog.Text=keepLog?"К подключению":"Журнал";roomLog.Visible=true;
        telemetry.Visible=bar.Visible=copy.Visible=pair.Visible=request.Visible=submit.Visible=answer.Visible=false;
        roomSheet.Visible=!keepLog;
        if(!keepLog)roomSheet.BringToFront();
        roomSheet.Invalidate();
        roomLog.BringToFront();
        roomCopy.Visible=roomDiscord.Visible=roomOK.Visible=false;
        if(phase=="search"){telemetry.Text="";roomResuming=false;}
        AcceptButton=null;
        sheetMain.Font=phase=="digits"?pair.Font:title.Font;
        sheetMain.ForeColor=phase=="digits"?Gold:Pale;
        sheetTime.Text="";
        sheetNote.SetBounds(0,165,AreaW,107);
        sheetNote.ForeColor=Muted;
        sheetStep.Text="1 из 3   ·   Приглашение";
        if(phase=="invite") {
            title.Text=VirtualRoom?"Виртуальная LAN":"Комната готова";
            hint.Text=VirtualRoom?"Отправьте код напарнику. Он выбирает «Играть по сети» → «Войти по коду».":
                "Откройте вход через Discord или отправьте код лично напарнику. Достаточно одного способа.";
            sheetMain.Text="Ждём напарника";
            roomCopy.Text="Копировать код";roomCopy.Visible=roomCopy.Enabled=true;
            roomDiscord.Visible=roomDiscord.Enabled=!VirtualRoom && IsRoomCode(shareCode);
            roomCopy.Width=roomDiscord.Visible?220:AreaW;
            sheetNote.SetBounds(0,216,AreaW,60);
            sheetNote.Text=roomDiscord.Visible?"Если открыть комнату в Discord, войти смогут те, кто видит ваш статус. Запуск подтвердите вы.":"Оставьте окно открытым. Ответный код не нужен.";
            roomAge.Restart();TickRoom();roomTimer.Start();roomCopy.Select();
        } else if(phase=="reply"){
            title.Text="Вход в комнату";
            hint.Text="Запрос отправлен. Дождитесь ответа ведущего.\nПовторно вводить код не нужно.";
            sheetMain.Text="Ждём ответа ведущего";
            sheetNote.Text="Если оба лаунчера обновлены, при задержке ответа мы попробуем ещё раз.";
        } else if(phase=="contact"){
            title.Text="Запрос получен";
            hint.Text="Напарник нашёл комнату. Проверяем, дошёл ли до него ответ.";
            sheetMain.Text="Проверяем доставку";
            sheetNote.Text="Повторно приглашать напарника не нужно. После проверки версий вы сможете сверить шесть цифр.";
        } else if(phase=="retry"){
            title.Text="Повторная попытка";
            hint.Text=host?"Напарник повторил запрос. Проверяем доставку ответа ещё раз.":"Пробуем снова связаться с ведущим.";
            sheetMain.Text="Восстанавливаем связь";
            sheetNote.Text=host?"Оставьте комнату открытой. Новое приглашение не нужно.":"Дождитесь ответа. Вводить код ещё раз не нужно.";
        } else if(phase=="peer"){
            title.Text="Напарник найден";
            hint.Text="Жду сигнала от лаунчера напарника, что у него появились цифры.";
            sheetStep.Text=VerificationStep;
            sheetMain.Text="Ждём напарника";
            sheetNote.Text="Когда увидите цифры, сверьте их голосом. Если все шесть совпадают, нажмите «Цифры совпадают».";
        } else if(phase=="versions"){
            title.Text="Напарник найден";
            hint.Text="Сверяем версии игры и моды. Это может занять до 30 секунд. Повторно отправлять приглашение не нужно.";
            sheetStep.Text=VerificationStep;
            sheetMain.Text="Сверяем версии…";
            sheetNote.Text="После проверки сверьте шесть цифр по голосовой связи.";
        } else if(phase=="digits") {
            title.Text="Сверьте цифры";
            hint.Text="Сверьте шесть цифр голосом. Если они разные,\nотмените подключение и создайте новую комнату.\n"+OrbitalsControlStep;
            sheetStep.Text=VerificationStep;
            sheetTime.Text=host?"Вы ведущий":"Вы напарник";
            sheetMain.Text=pair.Text.Length==6?pair.Text.Insert(3,"  "):pair.Text;
            roomOK.Visible=host && confirming;
            if(host)sheetNote.SetBounds(0,213,AreaW,64);
            sheetNote.Text=roomWarning?"Сборки или моды различаются. Сверьте изменения с напарником перед запуском.":
                VirtualRoom?"После сверки каждый подтверждает запрос Windows на своём ПК.":
                host?"Если цифры совпали, подтвердите вход.\nПосле выбора героев вы запустите уровень.":"Назовите цифры ведущему. Он подтвердит вход.\nПосле выбора героев дождитесь начала игры.";
            if(roomWarning)sheetNote.ForeColor=Gold;
            if(cancel.Visible)cancel.Select();
        } else if(phase=="check"){
            SetInGame(true);
            title.Text="Проверка связи";
            hint.Text=VirtualRoom?"Если Windows запрашивает права для Wintun, подтвердите запрос на обоих ПК.":
                host?"Вы подтвердили совпадение. Проверяю связь с напарником.":"Ведущий подтвердил совпадение. Проверяю связь с ведущим.";
            sheetStep.Text=VerificationStep;
            sheetMain.Text="Проверяем связь…";
            sheetNote.Text="Игра запустится сама. Не закрывайте лаунчер.\nВыбирать режим игры не нужно.";
        } else if(phase=="start"){
            title.Text="Запуск Orbitals";
            hint.Text=OrbitalsNetworkHint(host);
            sheetStep.Text="3 из 3   ·   Старт игры";
            sheetTime.Text=host?"Вы ведущий":"Вы напарник";
            sheetMain.Text="Вы в одной комнате";
            roomLog.Width=cancel.Visible?248:AreaW;
            sheetNote.Text="Для связи с напарником оставьте лаунчер открытым.";
        } else {
            title.Text=host?"Создание комнаты":"Вход в комнату";
            hint.Text=host?"Подготавливаю одно приглашение для двоих.":"Проверяю связь с ведущим. Новый код не нужен.";
            sheetMain.Text=host?"Готовим приглашение…":"Ищем комнату…";
            sheetNote.Text="Когда напарник подключится, у вас обоих появятся шесть цифр для сверки.";
        }
    }
    // Only the guest can acknowledge presentation. Never send !approve here.
    void AcknowledgePairScreen() {
        if(preview || !working || !RelayRoom || action!="web-join" || roomCancelled ||
           preparingForPlay || confirming || pairingFailed || pairReceiptSent ||
           roomPhase!="digits" || !RegexDigits(pair.Text) ||
           sheetMain.Text!=pair.Text.Insert(3,"  "))return;
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        if(roomDetails)ToggleRoomLog();
        if(!Visible)Show();
        if(!busy.Visible || !roomSheet.Visible || !sheetMain.Visible)return;
        roomSheet.BringToFront();
        roomSheet.Refresh();
        Reply("!shown");
    }
    static bool RegexDigits(string value){return Regex.IsMatch(value,@"\A[0-9]{6}\z");}
    bool discordLive;
    string lastInviteResult;
    string InviteReadiness() {
        if(presence==null || !presence.JoinSubscribed)
            return "Приём приглашений пока недоступен. Можно войти по коду.";
        if(!presence.JoinReady)return "Приём приглашений временно приостановлен.";
        return "Приём приглашений включён.";
    }
    void RefreshDiscordJoin(){
        if(!discordLive || presence==null)return;
        string label=!presence.JoinSubscribed?"Discord · только статус":
            presence.JoinReady?"Discord · вход готов":"Discord подключён";
        if(discord.Text!=label)discord.Text=label;
        if(roomSettings.Text!=label)roomSettings.Text=label;
    }
    void DiscordState(string value) {
        bool ready=value=="invite_ready";
        discordLive=value=="active" || ready || value=="invite_error";
        discord.Text=discordLive?"Discord подключён":value=="rejected"?"Discord отклонил статус":"Ожидание Discord";
        roomSettings.Text=discord.Text;
        roomSettings.AccessibleDescription=discord.AccessibleDescription;
        RefreshDiscordJoin();
        if(!inviteOptIn || !CanShare)return;
        if(ready)sheetNote.Text="Напарник нажимает «Войти» в Discord. Можно также отправить приглашение через «+» в личном чате.";
        else if(value=="invite_error" || !discordLive){
            RevokeInvite();
            hint.Text="Для входа по коду выберите «Играть по сети» → «Войти по коду».";
            sheetNote.Text="Discord не подтвердил приглашение. Скопируйте код и отправьте его напарнику в личный чат.";
        }
    }
    void DiscordInvitation(string code) {DiscordInvitation(code,false);}
    void DiscordInvitation(string code,bool quickJoin) {
        if(!IsRoomCode(code))return;
        if(working || !Enabled || deskKey!=null || !(home.Visible || library.Visible)){
            lastInviteResult="Лаунчер был занят. Примите приглашение ещё раз.";
            return;
        }
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Activate();
        if(codePane.Visible && roomCode.Text.Length>0) {
            StopQuickJoin();
            bool same=String.Equals(roomCode.Text.Trim(),code,StringComparison.Ordinal);
            codeFeedback.ForeColor=same?H(0x95ead2):Gold;
            codeFeedback.Text=same?"Приглашение уже открыто. Нажмите «Подключиться».":
                viaDiscord?"Открыто другое приглашение. Отклоните его и повторите вход из Discord.":
                "В поле другой код. Очистите его и повторите вход из Discord.";
            lastInviteResult=codeFeedback.Text;
            if(viaDiscord)leaveEntry.Select();
            return;
        }
        lastInviteResult="Приглашение получено.";
        if(!preview && (pendingSource!=null || !CanService() || !Installed())) {
            AtelierPrompt.Ask(this,"Завершите установку Orbitals и попросите новое приглашение.","Вход из Discord");
            return;
        }
        // Only a live, verified desktop Join action may start the countdown.
        // No network before consent. Python verifies BLAKE2s before connecting.
        if(library.Visible && !preview) {
            try {
                if(NeedsKit()){
                    AtelierPrompt.Ask(this,"Откройте Orbitals в библиотеке, чтобы обновить компоненты. Затем примите приглашение ещё раз.","Вход из Discord");
                    return;
                }
            } catch(Exception){AtelierPrompt.Ask(this,"Откройте Orbitals в библиотеке и проверьте файлы игры.","Вход из Discord");return;}
        }
        Home();
        if(PreviousRoom(code)){
            // Do not automatically enter the old activity from a chat.
            EnterRoom();
            codeFeedback.ForeColor=Gold;
            lastInviteResult=codeFeedback.Text=UsedInvite;
            return;
        }
        EnterRoom(code,true);
        if(quickJoin && viaDiscord && enterRoom.Enabled && !preview) BeginQuickJoin();
    }
    System.Windows.Forms.Timer joinTimer;
    void StopQuickJoin(){
        if(joinTimer==null)return;
        joinTimer.Stop();joinTimer.Dispose();joinTimer=null;
    }
    void BeginQuickJoin(){
        StopQuickJoin();
        string expected=roomCode.Text;
        int remaining=3;
        codeFeedback.Text="Вход из Discord через 3 с. Можно отклонить.";
        joinTimer=new System.Windows.Forms.Timer{Interval=1000};
        joinTimer.Tick+=delegate{
            if(working || !Enabled || !viaDiscord || !codePane.Visible || !enterRoom.Enabled ||
               !IsRoomCode(expected) || roomCode.Text!=expected || WindowState==FormWindowState.Minimized ||
               deskKey!=null || Form.ActiveForm!=this || presence==null || !presence.JoinSubscribed){
                StopQuickJoin();
                if(viaDiscord)codeFeedback.Text="Для входа нажмите «Подключиться».";
                return;
            }
            if(--remaining>0){
                codeFeedback.Text="Вход из Discord через "+remaining+" с. Можно отклонить.";
                return;
            }
            StopQuickJoin();
            JoinByCode();
        };
        joinTimer.Start();
    }
    void BuildRoomFooter(){
        roomFooter=new Panel{Bounds=toolsBar.ClientRectangle,BackColor=Footer,Visible=false};
        toolsBar.Controls.Add(roomFooter);
        roomFooter.BringToFront();
        roomSettings=Btn(roomFooter,"Ожидание Discord",18,10,277,43,PanelColor,DiscordOptions,"discord");
        tips.SetToolTip(roomSettings,"Открывать WitchWare при входе из Discord");
        TextAt(roomFooter,"Orbitals   ·   Сетевая игра",322,21,266,28,15,Muted).TextAlign=ContentAlignment.TopCenter;
        Btn(roomFooter,"Справка  ·  F1",620,10,157,43,PanelColor,OpenGuide,"guide");
        Btn(roomFooter,"Библиотека",784,10,144,43,Footer,Library,"back").Utility=true;
    }
    void RoomNavigation(bool enabled){
        roomFooter.Visible=enabled;
        foreach(Control item in toolsBar.Controls)if(item!=roomFooter)item.Visible=!enabled;
    }
    void DiscordOptions() {
        if(preview || working || !(library.Visible || home.Visible))return;
        try {
            bool open=DiscordLaunch.Enabled(DiscordApplicationId,LauncherFile);
            string msg=open?"Отключить открытие WitchWare из Discord? Уже открытый лаунчер продолжит принимать приглашения.":
                "Разрешить Discord открывать WitchWare при принятии приглашения? Для этого лаунчер зарегистрирует в Windows команду запуска для вашей учётной записи.\n\nНажатие «Войти» в Discord может начать подключение через 3 секунды. За это время можно отказаться. Без регистрации заранее откройте лаунчер.";
            msg=InviteReadiness()+"\n"+(lastInviteResult??"С момента запуска приглашений не было.")+"\n\n"+msg;
            if(AtelierPrompt.Ask(this,msg,"Приглашения Discord",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            DiscordLaunch.Set(DiscordApplicationId,LauncherFile,!open);
            AtelierPrompt.Ask(this,open?"Открытие из Discord отключено.":"Открытие из Discord включено.","Приглашения Discord");
        } catch(Exception){AtelierPrompt.Ask(this,"Не удалось изменить команду запуска в Windows. Откройте WitchWare до принятия приглашения.","Приглашения Discord");}
    }
}
