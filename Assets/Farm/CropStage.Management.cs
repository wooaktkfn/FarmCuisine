using System;
using UnityEngine;

namespace FarmCuisine
{
    public sealed partial class CropStage
    {
        int replacementBed=-1, replacementKind=-1;
        bool resultDetails;

        void ResetManagement()
        {
            replacementBed=replacementKind=-1;
            resultDetails=false;
        }

        string LockedReason(int i)=>$"{Plots.AvailableFromWave(i)}공세 시작에 열리는 밭입니다.";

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

        void ActivateBed(int i)
        {
            CancelWardTargeting("bed");
            SetSelection("bed"+i);
            WorldClicked("bed"+i);
        }

        bool CancelManagement()
        {
            if(replacementBed<0)return false;
            replacementBed=replacementKind=-1;
            notice="작물 교체를 취소했습니다.";
            return true;
        }

        void ManagementSelectionChanged(string id)
        {
            if(replacementBed>=0 && id!="bed"+replacementBed)
                replacementBed=replacementKind=-1;
            if(State!=Phase.Battle)return;
            int i=Picked;
            if(i<0)notice="활성 밭을 선택하거나 1–4로 파종 모드를 고르세요.";
            else if(!Plots.IsAvailable(i))notice=LockedReason(i);
            else if(Plots.Cells[i].Kind<0)notice="1–4 또는 버튼으로 씨앗을 심으세요.";
            else notice=$"{i+1}번 밭의 성장, 교체, 생산 설정을 변경할 수 있습니다.";
        }

        bool ManagementShortcut(KeyCode key)
        {
            if(key==KeyCode.R)
            {
                if(replacementBed<0)BeginReplacement();
                else if(replacementKind>=0)ConfirmReplacement();
                return true;
            }
            if(replacementBed>=0)
            {
                if(key>=KeyCode.Alpha1 && key<=KeyCode.Alpha4)
                    QuoteReplacement((int)key-(int)KeyCode.Alpha1);
                return true;
            }
            if(key==KeyCode.T){ToggleProduction();return true;}
            if(key==KeyCode.Q){TogglePriority();return true;}
            return false;
        }

        void BeginReplacement()
        {
            int i=Picked;
            if(State!=Phase.Battle || Paused)return;
            if(i<0 || Plots.Cells[i].Kind<0){Reject("심은 밭을 선택한 뒤 작물을 바꿀 수 있습니다.");return;}
            CancelWardTargeting("replace");
            seedMode=-1;
            replacementBed=i;
            replacementKind=-1;
            Audio.Play("ui");
        }

        void QuoteReplacement(int kind)
        {
            if(!Plots.TryQuote(replacementBed,kind,out _))
            {
                Reject("지금과 다른 작물을 선택하세요.");
                return;
            }
            replacementKind=kind;
            Audio.Play("select");
        }

        void ConfirmReplacement()
        {
            int i=replacementBed,k=replacementKind;
            if(State!=Phase.Battle || Paused || i<0 || i!=Picked || k<0)return;
            if(!Plots.TryReplace(i,k,out var receipt))
            {
                Reject("교체에 필요한 잎새가 부족합니다.");
                return;
            }
            replacementBed=replacementKind=-1;
            bedFx[i]=.32f;
            bedHarvest[i]=0;
            capWaiting[i]=false;
            lastGrow[i]=Combat.Time;
            string queued=Plots.Cells[i].Paused?"생산 정지 유지":"새 생산 시작";
            notice=$"{Rules.crops[k].name} {Tiers[receipt.NewTier]}으로 교체 · {queued}";
            effects.Ability("replace",Bed(i),Bed(i));
            Audio.Play("replace",Bed(i));
            Debug.Log($"REPLACE match={MatchNumber} slot={i} from={receipt.PreviousKind} tier={receipt.PreviousTier+1} crop={k} new_tier={receipt.NewTier+1} cost={receipt.Cost} refund={receipt.Refund} net={receipt.Net} progress={receipt.LostProgress:F5} waiting={receipt.WasWaiting} leaf={Plots.Leaf} t={Combat.Time:F2}");
        }

        void ToggleProduction()
        {
            int i=Picked;
            if(State!=Phase.Battle || Paused)return;
            CancelWardTargeting("production");
            if(!Plots.TogglePause(i)){Reject("생산 중인 밭을 선택하세요.");return;}
            var cell=Plots.Cells[i];
            notice=$"{i+1}번 밭 생산 {(cell.Paused?"정지":"재개")} · 진행률 유지";
            effects.Ability("hold",Bed(i),Bed(i));
            Audio.Play("hold",Bed(i));
            Debug.Log($"PRODUCTION_MODE match={MatchNumber} slot={i} paused={cell.Paused} progress={cell.Progress:F5} waiting={cell.Waiting} t={Combat.Time:F2}");
        }

        void TogglePriority()
        {
            int i=Picked;
            if(State!=Phase.Battle || Paused)return;
            CancelWardTargeting("priority");
            if(!Plots.TogglePriority(i)){Reject("심은 밭을 선택하세요.");return;}
            var cell=Plots.Cells[i];
            notice=$"{i+1}번 밭 · {(cell.Priority?"우선 출격":"일반 출격")}";
            effects.Ability("priority",Bed(i),Bed(i));
            Audio.Play("priority",Bed(i));
            Debug.Log($"PRIORITY match={MatchNumber} slot={i} priority={cell.Priority} t={Combat.Time:F2}");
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
