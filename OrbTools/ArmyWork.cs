// Hex3lune's WitchWare. The same immutable snapshot drives the window,
// its title and Discord. Never relay an installer's diagnostic text to RPC.
using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
internal sealed partial class OrbitalsPC {
    internal static partial class Army {
        internal sealed class Work {
            internal const string Components="Подготовка игрового модуля", Upgrade="Обновление компонентов",
                Apply="Установка TU2", Reuse="Проверка TU2", Extract="Файлы первой части",
                Runtime="Проверка игрового модуля", Shaders="Подготовка шейдеров", Files="Проверка файлов игры",
                Source="Проверка установленной версии", Finish="Завершение установки", Done="Готово",
                Pausing="Приостановка установки", Paused="Установка на паузе", Stop="Отмена операции";
            internal readonly string Mode,Operation,Caption,Catalog,Overall,Details,State,StageRatio,PhaseLabel;
            internal readonly int Stage,Stages,All,Percent,Count,Total;
            internal readonly long Bytes,Size;
            internal readonly bool Hold,Complete;
            internal static string First(string mode){
                return mode=="verify"?Runtime:mode=="refresh"?Source:Components;
            }
            static string Format(int n){return n.ToString(CultureInfo.InvariantCulture);}
            internal Work(string mode,string operation,int progress,int count=0,int total=0,long bytes=0,long size=0){
                Mode=mode;
                bool verify=mode=="verify",refresh=mode=="refresh";
                Caption=verify?"Проверка":refresh?"Обновление":mode=="repair"?"Восстановление":
                    mode=="resume"?"Продолжение установки":"Установка";
                Stages=verify?2:refresh?5:6;
                Count=Math.Min(Math.Max(0,count),Math.Max(0,total));Total=Math.Max(0,total);
                Bytes=Math.Min(Math.Max(0L,bytes),Math.Max(0L,size));Size=Math.Max(0L,size);
                Hold=operation==Paused || operation==Pausing || operation==Stop;
                Complete=operation==Done && progress==100;
                All=Complete?100:Math.Min(99,Math.Max(0,progress));
                Overall=Complete?"100%":"≈ "+Format(All)+"%";
                // Catalog IDs match the already bundled WitchWare activity names.
                switch(operation){
                    case Source:Catalog="install_analysis";Stage=1;break;
                    case Components:Catalog="install_components";Stage=1;break;
                    case Upgrade:Catalog="update";Stage=2;break;
                    case Apply:case Reuse:Catalog="update";Stage=2;break;
                    case Extract:Catalog="install_extract";Stage=3;break;
                    case Runtime:Catalog="install_verify";Stage=verify?1:refresh?3:4;break;
                    case Shaders:Catalog="install_components";Stage=refresh?4:5;break;
                    case Files:Catalog="install_verify";Stage=2;break;
                    case Finish:Catalog="install_link";Stage=Stages;break;
                    case Done:Catalog="install_verify";Stage=Stages;operation=Complete?Done:Finish;break;
                    case Paused:case Pausing:case Stop:Catalog="install_resume";Stage=0;break;
                    default:Catalog="install_kit";Stage=1;operation="Подготовка файлов";break;
                }
                Operation=operation;
                StageRatio=Stage>0?Format(Stage)+"/"+Format(Stages):"";
                Percent=Complete?100:Size>0?(int)(100.0*Bytes/Size):Total>0?100*Count/Total:-1;
                PhaseLabel=Percent<0?"":Format(Percent)+"%";
                string title=Caption+" "+Title;
                Details=Hold?Title+" · "+operation:title+" "+Overall+" · этап "+StageRatio;
                State=Hold?(operation==Paused?"Можно продолжить установку":"Сохранение изменений"):
                      Complete?(verify?"Все файлы проверены":"Игра готова к запуску"):
                      Operation+(Percent>=0?" "+PhaseLabel:"")+(Total>1?" · "+Format(Count)+"/"+Format(Total):"");
            }
            internal void Publish(DiscordRpc rpc,string name,long start){
                // Watch with the launcher's artwork, deny joins and clear any previous room.
                if(rpc==null)return;
                rpc.Set(name,Details,State,false,false,"witchware",Brand,true,start,Details,null);
            }
        }
    }

    sealed class ArmyPhaseMeter:Control{
        int percent;
        internal int Value {get{return percent;}set{percent=Math.Max(-1,Math.Min(100,value));Invalidate();}}
        internal ArmyPhaseMeter(){
            AccessibleRole=AccessibleRole.ProgressBar;
            TabStop=false;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        }
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            Fill(g,PanelColor,0,0,Width,Height);
            if(percent<0){
                int phase=(Environment.TickCount&0x7fffffff)/28%72;
                for(int x=phase-72;x<Width;x+=72)Fill(g,Lilac,x,0,36,Height);
                return;
            }
            int n=Width*percent/100;
            if(n>0)Fill(g,Lilac,0,0,n,Height);
            if(n>=4)Fill(g,Pale,n-4,0,4,Height);
        }
    }

    Army.Work armyWork;
    string armyJob="";
    void ArmyWorkStart(string mode){
        armyJob=mode=="install"?(armyTile.Paused?"resume":armyTile.Ready?"repair":"install"):mode;
        armyWork=mode=="verify" || mode=="install" || mode=="refresh"?
            new Army.Work(armyJob,Army.Work.First(armyJob),0):null;
    }
    void ArmyProgressCard(Army.Work info){
        string[] fields;
        string name=activities.TryGetValue(info.Catalog,out fields)?fields[3]:Brand;
        info.Publish(presence,name,armyActivityTime);
    }
    void ArmyReport(string stage,int progress,int count,int total,long bytes,long size){
        var info=new Army.Work(armyJob,stage,progress,count,total,bytes,size);
        armyWork=info;
        armyStatus.Text=info.Operation+(info.Hold || info.Complete || info.Percent<0?"":"    ·    "+info.PhaseLabel);
        armyMeter.Value=info.All;
        armyProgress.Text="Всего "+info.Overall+(info.Stage>0?"    ·    Этап "+info.StageRatio:"");
        armyMeter.AccessibleDescription=armyProgress.Text;
        armyFilesMeter.Value=info.Percent;
        armyFilesMeter.AccessibleDescription=armyStatus.Text;
        armyFileCount.Text=info.Complete?info.State:info.Total==0?"Подготовка…":
            (info.Total==1?"Обновление TU2":info.Count+" из "+info.Total+(info.Operation==Army.Work.Shaders?" шейдеров":" файлов"))+
            (info.Size>0?"     ·     "+ArmyAmount(info.Bytes,info.Size)+" из "+ArmyAmount(info.Size,info.Size):"");
        Text=info.Details+"  ·  "+info.State+"  ·  "+Brand;
        ArmyPresenceChanged();
    }
}
