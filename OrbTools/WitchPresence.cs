// Hex3lune's WitchWare. AGPL-3.0 with the terms of Liftoff-Dev/NOTICE.txt.
using System;
using System.Globalization;

internal sealed partial class OrbitalsPC {
    // All values are derived from the embedded catalog and numeric counters.
    // Public fields never carry codes. An opt-in invite is sent only in the RPC join secret.
    string deskKey, deskMetric, timedActivity;
    long savedFiles, saveTotal, activityStarted;
    bool lobbyReady, countsChanged;

    void BeginDeskActivity(string key) {
        if(working || trackedGame!=null || !activities.ContainsKey(key))return;
        deskKey=key;
        deskMetric="";
        UpdateAtelier(false);
        PublishPresence();
    }
    void DeskProgress(string key,string metric) {
        if(deskKey!=key || deskMetric==metric || working)return;
        deskMetric=metric;
        PublishPresence();
    }
    void EndDeskActivity(string key) {
        if(deskKey!=key)return;
        deskMetric=deskKey=null;
        if(!IsDisposed && !working) {
            UpdateAtelier(false);
            PublishPresence();
        }
    }
    void SaveCount(string line) {
        if(!working || (action!="backup" && action!="restore"))return;
        var v=line.Split(' ');
        int n,total;
        if(v.Length!=3 || !Int32.TryParse(v[1],NumberStyles.None,CultureInfo.InvariantCulture,out n) ||
           !Int32.TryParse(v[2],NumberStyles.None,CultureInfo.InvariantCulture,out total) ||
           total<1 || total>4096 || n>total || n<savedFiles ||
           (saveTotal!=0 && (saveTotal!=total || n==savedFiles)))return;
        savedFiles=n;
        saveTotal=total;
        PublishPresence();
    }
    string PresenceKey() {
        if(preparingForPlay)return atelierKey;
        if(presenceMode=="idle") {
            if(working) {
                switch(action) {
                    case "backup":case "restore":case "update":return action;
                    case "uninstall":return "remove";
                    case "check":return "install_verify";
                    case "repair":return "install_resume";
                }
            } else {
                if(deskKey!=null)return deskKey;
                if(options!=null && options.Visible && atelierKey!="familiar")return "settings";
            }
            return atelierKey;
        }
        // A room is not a running game. Never trust a chapter alone to switch to Playing.
        if(!preview && trackedGame!=null && trackedGame.HasExited)return "idle";
        bool launched=preview || trackedGame!=null;
        if(currentChapter>0 && launched && (presenceMode=="offline" || presenceMode=="host" || presenceMode=="join"))
            return presenceMode+":"+currentChapter.ToString(CultureInfo.InvariantCulture);
        if(lobbyReady && (presenceMode=="host_wait" || presenceMode=="web_invite" || presenceMode=="join_wait"))
            return "connected";
        if(presenceMode=="offline" && !launched)return "launch";
        if(!launched && (presenceMode=="host" || presenceMode=="join"))return "connected";
        return presenceMode;
    }
    static string Ratio(long n,long total) {
        return n.ToString(CultureInfo.InvariantCulture)+"/"+total.ToString(CultureInfo.InvariantCulture);
    }
    string CardState(string key,string label) {
        if(key=="web_invite" || key=="host_wait")return label+" · 1/2";
        if(key=="connected")return label+" · 2/2";
        if(!working && key==deskKey && !String.IsNullOrEmpty(deskMetric))return label+" · "+deskMetric;
        if((key=="backup" || key=="restore") && saveTotal>0)return label+" · "+Ratio(savedFiles,saveTotal);
        if(!key.StartsWith("install_",StringComparison.Ordinal) || atelierKey!=key)return label;
        if(setupProgress.Total>0 && (key=="install_components" || key=="install_shaders" || key=="install_shader_verify"))
            label+=" · "+Ratio(setupProgress.Done,setupProgress.Total);
        else if(phasePercent>=0)
            label+=" "+phasePercent.ToString(CultureInfo.InvariantCulture)+"%";
        if(publishedEstimate.Length>0)label+=" ("+publishedEstimate+")";
        return label;
    }
    void PublishPresence() {
        RefreshPortrait();
        string key=PresenceKey();
        string[] fields;
        if(!activities.TryGetValue(key,out fields))return;
        bool installing=key.StartsWith("install_",StringComparison.Ordinal) && key==atelierKey;
        publishedEstimate=installing?setupProgress.Estimate:"";
        countsChanged=false;
        bool inLobby=key=="host_wait" || key=="web_invite" || key=="join_wait" || key=="connected";
        bool playing=fields[4]=="0" || (inLobby && trackedGame!=null && !trackedGame.HasExited);
        bool invite=key=="web_invite" && inviteOptIn && CanShare && !VirtualRoom && !lobbyReady && IsRoomCode(shareCode);
        string timeKey=playing?"playing":key=="web_invite"?"host_wait":key;
        if(timedActivity!=timeKey) {
            timedActivity=timeKey;
            activityStarted=(DateTime.UtcNow.Ticks-621355968000000000L)/TimeSpan.TicksPerSecond;
        }
        gameBadge.Visible=playing && gameBadge.Image!=null;
        Icon=!playing || gameIcon==null?launcherIcon:gameIcon;
        if(presence!=null) {
            string details=fields[1];
            if(installing && (action=="install" || action=="prepare" || preparingForPlay))
                details=action=="install"?"Установка Orbitals "+setupProgress.OverallLabel+" · этап "+setupProgress.StageRatio:
                    "Подготовка шейдеров "+setupProgress.OverallLabel;
            string state=CardState(key,fields[2]);
            string fallback=playing?"Orbitals · "+details:"Смотрит "+fields[3];
            if(invite){details="Orbitals · Ждёт напарника";fallback=details;}
            presence.Set(invite?"Комната Orbitals":playing?"Orbitals":fields[3], details, state, invite,
                         !working && deskKey==null && !playing && (home.Visible || library.Visible),
                         playing?orbitalsTile.AssetKey:"witchware",playing?orbitalsTile.Caption:Brand,
                         !playing && !invite,activityStarted,fallback,invite?shareCode:null);
        }
        footer.Text=key.Contains(":")?fields[5]+"\n"+fields[6]:GameCredits;
        footer.ForeColor=key.Contains(":")?Lilac:Muted;
        if(working && (presenceMode=="host" || presenceMode=="join")) {
            title.Text="Orbitals  ·  Игра по сети";
            hint.Text=currentChapter>0?"Настройки открываются по F10. Нажмите F11 для смены режима окна или Alt+F4 для выхода.":
                "Когда оба увидят стартовый экран, нажмите пробел и выберите локальную игру (Play Local). Уровень запускает ведущий.";
        }
    }
}
