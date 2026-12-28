// Hex3lune's WitchWare. Uses the same route cards and workflow as Orbitals.
// Army's fields live only on armyPage. A route change never toggles Orbitals' radios.
using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class OrbitalsPC {
    string armyKind="room",armyOther="codes",armyOrigin="home",armySettingsOrigin="";
    bool armyOptIn;
    string armyLastCode="",armyOpeningCode="";
    TextBox armyAnswer;
    Key armySendAnswer,armyPasteAnswer,armyDiscord;
    Label armyReplyHint;
    static string ArmyMethod(string kind){
        switch(kind){
            case "room":return "Комната";
            case "vlan":return "Виртуальная LAN";
            case "ip":return "По IP";
            case "lan":return "LAN / VPN";
            case "codes":return "Два кода";
            default:return "Игра по сети";
        }
    }
    static string ArmyPrivacy(string kind){
        switch(kind){
            case "room":return RoomPrivacy;
            case "codes":return "Ведущий отправляет код, напарник — ответ.\nВ кодах есть IP. STUN Google или Twilio.";
            case "ip":return "У ведущего нужен публичный IPv4 и открытый порт\n47017 TCP и UDP. За CGNAT выберите обычную комнату.";
            case "lan":return "В разных сетях? Соедините ПК через Radmin VPN\nили Tailscale. Для входа нужен IPv4 ведущего.";
            case "vlan":return "Wintun запросит права администратора. Драйвер\nможет остаться. Напарник и n0 видят ваш IP.\nВозможен временный проброс порта через UPnP.";
            default:return "Передавайте коды только своему напарнику.";
        }
    }
    static bool ArmyPrivateIp(string s){
        if(!IPv4(s))return false;
        var a=System.Net.IPAddress.Parse(s).GetAddressBytes();
        return a[0]==10 || a[0]==26 || (a[0]==192 && a[1]==168) ||
            (a[0]==172 && a[1]>=16 && a[1]<32) || (a[0]==100 && a[1]>=64 && a[1]<128)
            || (a[0]==169 && a[1]==254);
    }
    static string ArmyFingerprint(string s){
        if(String.IsNullOrEmpty(s))return "";
        using(var stream=new MemoryStream(System.Text.Encoding.ASCII.GetBytes(s)))return Army.Digest(stream);
    }
    static void ArmyPaste(TextBox box){
        try{if(Clipboard.ContainsText())box.Text=Clipboard.GetText().Trim();}
        catch(System.Runtime.InteropServices.ExternalException){box.Focus();}
    }
    string ArmyRateNote(){
        try{return new Army.Video(preview?null:armyRoot).Fps+" FPS   ·   Один лимит на обоих ПК";}
        catch{return "Выберите одинаковый лимит FPS на обоих ПК";}
    }
    void ArmyNetwork(){
        if(working)return;
        armyOrigin="home";armyKind="room";
        ArmyClear("network","Игра по сети",ArmyRateNote());
        Btn(armyPage,"Настройки",AreaW-148,3,148,42,PanelColor,()=>ArmyPreferences(0),"gear");
        ArmyText("Игра подключит напарника автоматически.",0,59,AreaW,29,17,Lilac,true);
        var host=RouteCard(armyPage,"Создать комнату","Отправлю код и выберу миссию",104,"host",true,
            ()=>ArmyLaunch("host","","room"));
        RouteCard(armyPage,"Войти по коду","Введу код и подожду в главном меню",199,"join",false,()=>ArmyEntry());
        ArmyText(RoomPrivacy,0,294,AreaW,61,15,Muted);
        armyPage.Controls.Add(new Panel{BackColor=Edge,Bounds=new Rectangle(0,373,AreaW,1)});
        Btn(armyPage,"К игре",0,403,153,49,PanelColor,ArmyHome,"back");
        Btn(armyPage,"Другие способы",166,403,290,49,PanelColor,ArmyMore,"lan");
        ArmyFinish(host);
    }
    Tab ArmyNetTab(string label,int x,int width,string glyph){
        var b=new Tab{Text=label,Glyph=glyph,Cursor=Cursors.Hand,Bounds=new Rectangle(x,61,width,45),
            BackColor=Ink, ForeColor=Pale,Font=new Font("Segoe UI Semibold",15,GraphicsUnit.Pixel)};
        armyPage.Controls.Add(b);return b;
    }
    void ArmyMore(){
        if(working)return;
        armyOrigin="network";
        ArmyClear("more","Другие способы",ArmyRateNote());
        Btn(armyPage,"Настройки",AreaW-148,3,148,42,PanelColor,()=>ArmyPreferences(0),"gear");
        var web=ArmyNetTab("Два кода",0,156,"web");
        var ip=ArmyNetTab("По IP",166,126,"direct");
        var lan=ArmyNetTab("LAN / VPN",302,154,"lan");
        var note=ArmyText("",0,115,AreaW,59,15,Muted);
        foreach(var mode in new[]{web,ip,lan}){
            Tab b=mode;
            b.CheckedChanged+=delegate{if(b.Checked){
                armyOther=b==ip?"ip":b==lan?"lan":"codes";
                note.Text=ArmyPrivacy(armyOther);
            }};
        }
        var active=armyOther=="lan"?lan:armyOther=="ip"?ip:web;
        active.Checked=true;
        Btn(armyPage,"Создать комнату",0,178,222,55,Ice,()=>{
            if(armyOther=="ip")ArmyAddress(true);else ArmyLaunch("host","",armyOther);
        },"host");
        Btn(armyPage,"Присоединиться",234,178,222,55,PanelColor,()=>{
            if(armyOther=="lan")ArmyAddress(false);else ArmyEntry();
        },"join");
        Btn(armyPage,"Назад",0,247,222,51,PanelColor,ArmyNetwork,"back");
        Btn(armyPage,"Виртуальная LAN",234,247,222,51,PanelColor,ArmyVirtual,"lan");
        armyPage.Controls.Add(new Panel{BackColor=Edge,Bounds=new Rectangle(0,318,AreaW,1)});
        ArmyText("Управление",0,332,AreaW,33,17,Lilac,true);
        Btn(armyPage,"Клавиши  ·  F9",0,377,222,49,PanelColor,ShowControlGuide,"keyboard");
        Btn(armyPage,"Подсказки",234,377,222,49,PanelColor,()=>ArmyPreferences(3),"gear");
        ArmyFinish(active);
    }
    void ArmyVirtual(){
        if(working)return;
        using(var dialog=new VirtualLanChoice(this,"WAL1-")){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            if(dialog.Operation=="web-host")ArmyLaunch("host","","vlan");
            else ArmyEntry();
        }
    }
    void ArmyEntry(string value="",bool fromDiscord=false,bool verified=false){
        if(working)return;
        armyOrigin=armySection=="more"?"more":"network";
        ArmyClear("entry",fromDiscord?"Вход из Discord":"Войти по коду",ArmyRateNote());
        ArmyText(fromDiscord?"Получено приглашение в Army of Two. Входите,\nтолько если вы знаете ведущего.":
            "Вставьте код ведущего. Способ выберет лаунчер.\nПосле запуска останьтесь в главном меню.",0,61,AreaW,59,16,Pale);
        var caption=ArmyText("Приглашение",0,138,AreaW,31,17,Blush,true);
        var box=PathBox(armyPage,"Приглашение Army of Two",1,188,306);
        box.MaxLength=8192;box.ShortcutsEnabled=true;
        var paste=Btn(armyPage,"Вставить",318,178,138,46,PanelColor,()=>ArmyPaste(box),"copyreport");
        if(fromDiscord){
            caption.Visible=paste.Visible=box.Visible=false;
            var card=ArmyText(Army.Title+"   ·   Комната для двоих",0,141,AreaW,85,19,Pale,true);
            card.BackColor=PanelColor;card.TextAlign=ContentAlignment.MiddleCenter;
        }
        var feedback=ArmyText("",0,235,AreaW,69,15,Muted,true);
        var privacy=ArmyText("",0,303,AreaW,83,15,Muted);
        var back=Btn(armyPage,fromDiscord?"Отклонить":"Назад",0,403,153,49,PanelColor,ArmyBack,"back");
        var join=Btn(armyPage,"Подключиться",166,403,290,49,Ice,()=>{
            string code=box.Text.Trim(),kind=Army.Kind(code);
            if(kind!=null && ArmyFingerprint(code)!=armyLastCode)ArmyLaunch("guest",code,kind);
        },"join");
        Action update=delegate{
            string s=box.Text.Trim(),kind=Army.Kind(s);
            bool used=kind!=null && ArmyFingerprint(s)==armyLastCode;
            join.Enabled=kind!=null && !used;
            privacy.Text=ArmyPrivacy(kind);
            feedback.ForeColor=join.Enabled?H(0x95ead2):s.Length==0?Muted:Gold;
            feedback.Text=used?UsedInvite:kind!=null?ArmyMethod(kind)+"  ·  Код распознан":
                s.Length==0?"Можно вставить код сочетанием Ctrl+V.":
                Army.Reply(s)?"Это ответ для ведущего. Попросите приглашение.":
                s.StartsWith("WWQ1-") || s.StartsWith("WWL1-") || s.StartsWith("IP1-") || s.StartsWith("ORB")?
                    "Это приглашение в Orbitals. Перейдите в библиотеку и откройте Orbitals.":
                "Нужен код ведущего для Army of Two. Скопируйте приглашение целиком.";
            AcceptButton=join.Enabled && !fromDiscord?join:null;
        };
        box.TextChanged+=delegate{update();};
        box.Text=value;update();
        ArmyFinish(fromDiscord?(Control)back:box);
        if(verified && fromDiscord && join.Enabled && !preview)ArmyCountdown(box,feedback,join);
    }
    void ArmyAddress(bool host){
        ArmyClear("address",host?"По IP":"LAN / VPN",ArmyRateNote());
        ArmyText(host?"Введите свой внешний IPv4 без номера порта.\nКод с адресом отправьте только напарнику.":
            "Введите IPv4 ведущего из общей сети или VPN.\nВ домашней сети можно найти комнату автоматически.",0,63,AreaW,60,15,Pale);
        ArmyText(host?"Ваш публичный IPv4":"IPv4 ведущего",0,142,AreaW,32,17,Blush,true);
        var box=PathBox(armyPage,"IPv4",1,190,306);
        box.MaxLength=15;box.ShortcutsEnabled=true;
        Btn(armyPage,"Вставить",318,181,138,46,PanelColor,()=>ArmyPaste(box),"copyreport");
        var text=ArmyText(ArmyPrivacy(host?"ip":"lan"),0,302,AreaW,81,15,Muted);
        if(!host)Btn(armyPage,"Найти комнату в локальной сети",0,241,AreaW,45,PanelColor,()=>ArmyFind(box,text),"lan");
        Btn(armyPage,"Назад",0,403,153,49,PanelColor,ArmyMore,"back");
        var go=Btn(armyPage,host?"Создать комнату":"Подключиться",166,403,290,49,Ice,()=>{
            string ip=box.Text.Trim();
            if(host?(!IPv4(ip)||ArmyPrivateIp(ip)):!ArmyPrivateIp(ip)){
                text.Text=host?"Ведущему нужен внешний IPv4. Для частного адреса выберите LAN / VPN.":
                    "Проверьте IPv4 из локальной сети, Radmin VPN или Tailscale.";
                text.ForeColor=Gold;return;
            }
            ArmyLaunch(host?"host":"guest",ip,host?"ip":"lan");
        },host?"host":"join");
        AcceptButton=go;
        ArmyFinish(box);
    }
    bool armyFinding;
    async void ArmyFind(TextBox box,Label text){
        if(armyFinding || working || preview)return;
        armyFinding=true;
        text.Text="Ищем комнаты Army of Two…";
        text.ForeColor=Muted;
        string folder=armyRoot;
        try{
            var results=await Task.Run(()=>{
                Army.CheckRuntime(folder);
                var info=Army.RoomInfo(folder,Army.PrepareRoom(folder),"guest",new Army.Video(folder),"find");
                using(var p=Process.Start(info)){
                    if(!p.WaitForExit(8500)){p.Kill();throw new IOException("Поиск не завершился.");}
                    if(p.ExitCode!=0)throw new IOException("Не удалось выполнить поиск в этой сети.");
                    return p.StandardOutput.ReadToEnd().Split('\n').Where(x=>x.StartsWith("@found "))
                        .Select(x=>x.Substring(7).Trim()).Where(ArmyPrivateIp).Distinct().Take(16).ToArray();
                }
            });
            if(box.IsDisposed || !box.Visible)return;
            if(results.Length==0){text.Text="Комнаты не найдены. Проверьте общую сеть или введите IPv4 ведущего.";return;}
            if(results.Length==1)box.Text=results[0];
            else{
                var menu=new ContextMenuStrip();
                foreach(string ip in results){string address=ip;menu.Items.Add(Army.Title+"   ·   "+address,null,(s,e)=>box.Text=address);}
                menu.Closed+=delegate{menu.Dispose();};menu.Show(box,0,box.Height);
            }
            text.Text="Найдено комнат — "+results.Length+". Проверьте адрес и нажмите «Подключиться».";
            text.ForeColor=H(0x95ead2);
        }catch(Exception e){if(!text.IsDisposed){text.Text=e.Message;text.ForeColor=Gold;}}
        finally{armyFinding=false;}
    }
    void ArmyDisconnectInvite(){
        if(!armyOptIn)return;
        armyOptIn=false;ArmyPresenceChanged();
    }
    void ArmyToggleInvite(){
        if(armyKind!="room" || armySection!="host" || !armyInvite.Visible || Army.Kind(armyInvite.Text)!="room")return;
        if(!armyOptIn && !preview && (presence==null || !discordLive)){
            armyInstructions.Text="Откройте Discord на ПК или передайте код лично.";return;
        }
        armyOptIn=!armyOptIn;
        armyDiscord.Text=armyOptIn?"Убрать из Discord":"Открыть в Discord";
        armyInstructions.Text=armyOptIn?"Жду подтверждения Discord. Войти смогут те,\nкто видит вашу активность. Сверьте шесть цифр.":
            "Приглашение убрано из Discord. Отправьте код\nнапарнику лично.";
        ArmyPresenceChanged();
    }
    // Only the desktop client's verified, live, single-use action may start a countdown.
    // Leaving the page disposes the controls and the timer. Focus loss disarms it.
    void ArmyCountdown(TextBox box,Label feedback,Key join){
        string expected=box.Text;
        if(Army.Kind(expected)!="room")return;
        int remaining=3;
        var timer=new System.Windows.Forms.Timer{Interval=1000};
        bool armed=true;
        Action stop=delegate{if(armed){armed=false;timer.Stop();timer.Dispose();}};
        join.Disposed+=delegate{stop();};
        Action show=delegate{feedback.Text="Вход из Discord через "+remaining+" с. Можно отклонить.";};
        timer.Tick+=delegate{
            if(!armed)return;
            if(working || !Enabled || !ArmyVisible || armySection!="entry" || !join.Enabled ||
               box.Text!=expected || WindowState==FormWindowState.Minimized || deskKey!=null ||
               Form.ActiveForm!=this || presence==null || !presence.JoinSubscribed){
                stop();
                if(!feedback.IsDisposed)feedback.Text="Для входа нажмите «Подключиться».";
                return;
            }
            if(--remaining>0){show();return;}
            stop();
            join.PerformClick();
        };
        show();timer.Start();
    }
    void ArmyDiscordState(string value){
        if(!armyOptIn || !ArmyVisible || armySection!="host" || armyKind!="room" ||
           armyInvite==null || !armyInvite.Visible)return;
        if(value=="invite_ready"){
            armyInstructions.Text="Напарник может нажать «Войти» в Discord.\nПеред запуском сверьте шесть цифр.";
        }else if(value=="invite_error" || !discordLive){
            ArmyDisconnectInvite();
            armyDiscord.Text="Открыть в Discord";
            armyInstructions.Text="Discord не подтвердил приглашение.\nСкопируйте код и отправьте его напарнику лично.";
        }
    }
    void ArmyDiscordJoin(string code,bool verified=false){
        if(Army.Kind(code)!="room")return;
        if(working || !Enabled || deskKey!=null || !(library.Visible || home.Visible || ArmyVisible)){
            lastInviteResult="Лаунчер занят. Примите приглашение ещё раз.";return;
        }
        UpdateArmyTile();
        if(!armyTile.Ready){
            AtelierPrompt.Ask(this,"Откройте Army of Two в библиотеке и завершите установку игры.","Вход из Discord");return;
        }
        if(ArmyVisible && armySection!="home" && armySection!="network"){
            lastInviteResult="Вернитесь в меню игры и примите приглашение ещё раз.";return;
        }
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        Activate();
        if(!ArmyVisible){if(!library.Visible)Library();OpenArmy();}
        ArmyEntry(code,true,verified);
    }
}
