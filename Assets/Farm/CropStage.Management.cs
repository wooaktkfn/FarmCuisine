using System;
using UnityEngine;

namespace FarmCuisine
{
    public sealed partial class CropStage
    {
        int seedDrag=-1, gestureSerial, plotPopup=-1;
        Vector2 gestureOrigin;
        bool saleConfirm, resultDetails;

        void ResetManagement()
        {
            CancelPrimary("reset");
            plotPopup=-1;
            saleConfirm=resultDetails=false;
        }

        string LockedReason(int i)=>$"{Plots.AvailableFromWave(i)}공세 시작에 열리는 밭입니다.";

        protected override bool CapturePrimary(string id,Vector2 screen)
        {
            if(id.Length!=5 || !id.StartsWith("crop",StringComparison.Ordinal) || id[4]<'0' || id[4]>'3')return false;
            if(State!=Phase.Battle || Paused || Overview)return true;
            ClosePlotPopup();
            SetSelection(null);
            forecastOpen=false;
            CancelWardTargeting("sow");
            seedDrag=id[4]-'0';
            gestureSerial++;
            gestureOrigin=screen;
            LogGesture("start",null,"palette",Plots.Leaf,Plots.Leaf);
            return true;
        }

        static int BedNumber(string id)=>id!=null && id.Length==4 && id.StartsWith("bed",StringComparison.Ordinal)?id[3]-'0':-1;

        string BlockedDrop(int slot)
        {
            if(State!=Phase.Battle || Paused || Overview)return "mode";
            if(slot<0)return "not-field";
            if(!Plots.IsAvailable(slot))return "locked";
            if(Plots.Cells[slot].Kind>=0)return "occupied";
            if(Plots.Leaf<Rules.crops[seedDrag].cost[0])return "funds";
            return null;
        }

        static string DropHint(string reason)=>reason switch
        {
            "not-field"=>"빈 밭 위에 놓으세요.",
            "locked"=>"아직 잠긴 밭입니다.",
            "occupied"=>"이미 작물이 있는 밭입니다.",
            "funds"=>"파종할 잎새가 부족합니다.",
            "ui"=>"작물은 빈 밭에 놓으세요.",
            _=>"파종을 취소했습니다."
        };

        protected override void ReleaseCapturedPrimary(string target,string blockedReason,Vector2 screen)
        {
            if(seedDrag<0)return;
            int before=Plots.Leaf;
            float minimum=Screen.height/90f;
            if((gestureOrigin-screen).sqrMagnitude<minimum*minimum)
            {
                LogGesture("cancel",target,"short",before,before);
                seedDrag=-1;
                return;
            }
            int slot=BedNumber(target);
            string reason=blockedReason??BlockedDrop(slot);
            if(reason==null && Plant(slot,seedDrag))
                LogGesture("commit",target,"plant",before,Plots.Leaf);
            else
            {
                reason??="denied";
                LogGesture("reject",target,reason,before,Plots.Leaf);
                Reject(DropHint(reason));
            }
            seedDrag=-1;
        }

        protected override void CancelCapturedPrimary(string reason)
        {
            if(seedDrag<0)return;
            LogGesture("cancel",null,reason,Plots.Leaf,Plots.Leaf);
            seedDrag=-1;
            if(reason=="right" || reason=="escape")Audio.Play("cancel");
        }

        protected override void InterfaceBackdropClicked()=>ClosePlotPopup();

        void LogGesture(string stage,string target,string reason,int before,int after)
        {
            Debug.Log(FormattableString.Invariant($"GESTURE match={MatchNumber} id={gestureSerial} crop={seedDrag} target={target??"none"} stage={stage} reason={reason} before={before} after={after} t={Combat.Time:F4}"));
        }

        bool ClosePlotPopup()
        {
            if(plotPopup<0)return false;
            Debug.Log($"PLOT_POPUP state=closed slot={plotPopup}");
            plotPopup=-1;
            saleConfirm=false;
            SetSelection(null);
            return true;
        }

        void OpenPlotPopup(string id)
        {
            int slot=BedNumber(id);
            if(State!=Phase.Battle || Paused || !Plots.IsAvailable(slot) || Plots.Cells[slot].Kind<0)
            {
                ClosePlotPopup();
                if(slot>=0 && !Plots.IsAvailable(slot))notice=LockedReason(slot);
                return;
            }
            forecastOpen=false;
            plotPopup=slot;
            saleConfirm=false;
            Audio.Play("select");
            Debug.Log($"PLOT_POPUP state=open slot={slot} crop={Plots.Cells[slot].Kind} tier={Plots.Cells[slot].Tier+1}");
        }

        void ConfirmSale(int i)
        {
            if(State!=Phase.Battle || Paused || i!=plotPopup || !saleConfirm)return;
            int before=Plots.Leaf;
            if(!Plots.TrySell(i,out var sale))return;
            bedFx[i]=bedHarvest[i]=0;
            capWaiting[i]=false;
            lastGrow[i]=-100;
            ClosePlotPopup();
            notice=$"{Rules.crops[sale.Kind].name} 판매 · {sale.Refund} 잎 환급";
            Audio.Play("sell",Bed(i));
            effects.Spray(Bed(i),new Color32(205,167,103,255),6,.3f,1.6f);
            Debug.Log(FormattableString.Invariant($"SELL match={MatchNumber} slot={i} crop={sale.Kind} tier={sale.Tier+1} investment={sale.Investment} refund={sale.Refund} progress={sale.LostProgress:F5} waiting={sale.WasWaiting} before={before} leaf={Plots.Leaf} t={Combat.Time:F4}"));
        }

        void UnlockPlots(int wave)
        {
            int old=Plots.ActiveCount;
            Plots.UnlockForWave(wave);
            if(old==Plots.ActiveCount)return;
            for(int i=old;i<Plots.ActiveCount;i++)
            {
                effects.Ability("unlock",Bed(i),Bed(i));
                Float(Bed(i)+Vector2.up*.54f,"해금",Cream,.85f);
            }
            Audio.Play("unlock");
            notice=$"밭 {Plots.ActiveCount}칸 해금 · 잠긴 밭이 열렸습니다.";
            Debug.Log($"UNLOCK match={MatchNumber} wave={wave} active={Plots.ActiveCount} from={old} t={Combat.Time:F2}");
        }

        void LogManagementResult()
        {
            var fields=Array.ConvertAll(Plots.Cells,cell=>cell.Kind<0?"empty":$"{cell.Kind}:{cell.Tier+1}");
            Debug.Log($"FIELD_RESULT match={MatchNumber} final={string.Join(",",fields)} refunded={Plots.Refunded} active={Plots.ActiveCount}");
            for(int k=0;k<Rules.crops.Length;k++)
                Debug.Log($"CROP_IMPACT match={MatchNumber} crop={k} dealt={Combat.DamageDealt[k]:F2} received={Combat.DamageTaken[k]:F2} deaths={Combat.CropDeaths[k]} uses={Combat.AbilityUses[k]} contribution={Combat.AbilityContribution[k]:F2}");
        }
    }
}
