using System;
using System.Text;

namespace FarmCuisine
{
    internal sealed class CropTelemetry
    {
        const string Marker="CROP09_TELEMETRY ";
        readonly CropRules rules;
        readonly CropPlots plots;
        readonly CropCombat combat;
        readonly Action<string> write;
        readonly StringBuilder details=new();
        int match, previousAllies, lastTick=-1;
        string phase="ACTIVE";
        bool active;

        internal CropTelemetry(CropRules rules,CropPlots plots,CropCombat combat,Action<string> write)
        {
            this.rules=rules; this.plots=plots; this.combat=combat; this.write=write;
            plots.JobObserved+=Job;
            plots.EconomyObserved+=Economy;
        }

        // All callers drive combat at 60 Hz. Recover the integer tick from float dt accumulation.
        int TickIndex=>(int)Math.Round(combat.Time*60);

        internal string DeploymentBlockReason=>combat.AliveAllies>=rules.cap?"ALLY_CAP":"SPAWN_BLOCKED";

        internal void Start(int number,string rulesSha,bool rulesOverride=false)
        {
            match=number;
            phase="ACTIVE";
            lastTick=-1;
            active=true;
            Record("START",FormattableString.Invariant($",\"captured_at\":\"{DateTime.UtcNow:O}\",\"initial_leaf\":{plots.Leaf},\"rules_sha256\":\"{rulesSha}\",\"rules_override\":{(rulesOverride?"true":"false")}"));
            Sample(true);
        }

        internal void Pause(bool paused)
        {
            if(!active)return;
            phase=paused?"PAUSED":"ACTIVE";
            Record("PHASE",FormattableString.Invariant($",\"phase\":\"{phase}\",\"wall_at\":\"{DateTime.UtcNow:O}\""));
            CapSample();
        }

        internal void End(string outcome)
        {
            if(!active)return;
            phase=outcome=="WIN" || outcome=="LOSS"?"RESULT":"STOPPED";
            Sample(true);
            Record("END",FormattableString.Invariant($",\"outcome\":\"{outcome}\""));
            active=false;
        }

        internal void Sample(bool force=false)
        {
            if(!active)return;
            int tick=TickIndex;
            bool periodic=tick%30==0 && tick!=lastTick;
            if(force || periodic || previousAllies!=combat.AliveAllies)CapSample();
            if(!force && !periodic)return;
            lastTick=tick;
            details.Clear();
            details.Append(FormattableString.Invariant($",\"wave\":{combat.Wave},\"hp\":{combat.Hp:R},\"leaf\":{plots.Leaf},\"enemies\":{combat.AliveEnemies},\"forward_stop\":{CropCombat.ForwardStop:R},\"lane_y\":{CropCombat.LaneY:R},\"depth\":{combat.Depth:R},\"kills\":{combat.Kills},\"earned\":{plots.Earned},\"spent\":{plots.Spent},\"refunded\":{plots.Refunded},\"beds\":["));
            for(int i=0;i<plots.Cells.Length;i++)
            {
                if(i>0)details.Append(',');
                var bed=plots.Cells[i];
                bool open=plots.IsAvailable(i);
                int choices=0;
                if(open && plots.Live)
                {
                    int available=plots.Leaf;
                    if(plots.TryQuoteSale(i,out var sale))available+=sale.Refund;
                    for(int k=0;k<rules.crops.Length;k++)
                    {
                        if(bed.Kind!=k && available>=rules.crops[k].cost[0])
                            choices|=1<<k;
                    }
                }
                bool grow=open && plots.Live && bed.Kind>=0 && bed.Tier<2 && plots.Leaf>=rules.crops[bed.Kind].cost[bed.Tier+1];
                details.Append(FormattableString.Invariant($@"[{bed.Kind},{bed.Tier+1},{bed.Progress:R},{Bit(open)},{Bit(bed.Waiting)},{Bit(bed.Paused)},{Bit(bed.Priority)},{choices},{Bit(grow)}]"));
            }
            details.Append("],\"pawns\":[");
            bool first=true;
            foreach(var pawn in combat.Pawns)
            {
                if(!first)details.Append(',');
                first=false;
                details.Append(FormattableString.Invariant($@"[{pawn.Id},{pawn.Kind},{Bit(pawn.Enemy)},{pawn.At.x:R},{pawn.At.y:R},{pawn.Hp:R},{pawn.Radius:R},""{pawn.State}"",{pawn.Target?.Id??0},{pawn.Aim?.Id??0},{pawn.Slot},{pawn.Next.x:R},{pawn.Next.y:R},{pawn.RallyX:R},{pawn.HomeY:R},{pawn.Wave},{Bit(pawn.AimingAtBase)},{Bit(pawn.FacingLeft)},{pawn.MoveGoal.x:R},{pawn.MoveGoal.y:R},{Bit(pawn.Charging)}]"));
            }
            details.Append("],\"crop_impact\":[");
            for(int k=0;k<combat.DamageDealt.Length;k++)
            {
                if(k>0)details.Append(',');
                details.Append(FormattableString.Invariant($@"[{combat.DamageDealt[k]:R},{combat.DamageTaken[k]:R},{combat.AbilityContribution[k]:R},{combat.AbilityUses[k]},{combat.CropDeaths[k]}]"));
            }
            details.Append("],\"crop_role_impact\":[");
            for(int k=0;k<combat.CropKills.Length;k++)
            {
                if(k>0)details.Append(',');
                details.Append(FormattableString.Invariant($@"[{combat.CropKills[k]},{combat.EngagedCrops[k]},{combat.CropEngagementDelays[k]:R},{combat.CropDeathLifetimes[k]:R}]"));
            }
            bool wardReady=phase=="ACTIVE" && plots.Live && combat.WardCooldownRemaining==0 &&
                combat.WardRemaining==0 && plots.Leaf>=rules.wardCost;
            details.Append(FormattableString.Invariant($"],\"carrot_raider_kills\":{combat.CarrotRaiderKills},\"carrot_raider_damage\":{combat.CarrotRaiderDamage:R},\"pepper_multi_attacks\":{combat.PepperMultiHits},\"pepper_multi_damage\":{combat.PepperMultiDamage:R},\"ward_uses\":{combat.WardUses},\"ward_prevented\":{combat.WardPrevented:R},\"ward_active_seconds\":{combat.WardRemaining:R},\"ward_cooldown_seconds\":{combat.WardCooldownRemaining:R},\"ward_ready\":{Bit(wardReady)}"));
            if(combat.TryGetBossWarning(out var warning))
                details.Append(FormattableString.Invariant($",\"warning_action_id\":{warning.ActionId},\"warning_remaining\":{warning.Duration:R}"));
            Record("FRAME",details.ToString());
        }

        internal void Cue(BattleCue cue)
        {
            if(!active)return;
            if(previousAllies!=combat.AliveAllies)CapSample();
            if(cue.Key=="melee" || cue.Key=="miss")return;
            Record("CUE",FormattableString.Invariant($",\"key\":\"{cue.Key}\",\"id\":{cue.UnitId},\"kind\":{cue.Kind},\"amount\":{cue.Amount},\"action_id\":{cue.ActionId},\"target_id\":{cue.TargetId},\"x\":{cue.At.x:R},\"y\":{cue.At.y:R},\"origin_x\":{cue.Origin.x:R},\"origin_y\":{cue.Origin.y:R},\"radius\":{cue.Radius:R},\"duration\":{cue.Duration:R},\"value\":{cue.Value:R},\"related_action_id\":{cue.RelatedActionId},\"wave\":{combat.Wave}"));
        }

        internal void Decision(int cell,int order)
        {
            if(!active)return;
            Record("DECISION",FormattableString.Invariant($",\"slot\":{cell},\"order\":{order},\"leaf\":{plots.Leaf}"));
        }

        void CapSample()
        {
            previousAllies=combat.AliveAllies;
            Record("CAP",FormattableString.Invariant($",\"phase\":\"{phase}\",\"allies\":{previousAllies},\"cap\":{rules.cap}"));
        }

        void Job(string action,int slot,CropPlot plot,string reason)
        {
            if(!active)return;
            Record("JOB",FormattableString.Invariant($",\"event\":\"{action}\",\"job_id\":\"{match}:{plot.ReadyOrder}\",\"slot\":{slot},\"crop\":{plot.Kind},\"tier\":{plot.Tier+1},\"reason\":\"{reason}\""));
        }

        void Economy(string action,int slot,int cost,int returned,double lostProgress)
        {
            if(!active)return;
            var plot=slot>=0?plots.Cells[slot]:null;
            Record("ECONOMY",FormattableString.Invariant($",\"event\":\"{action}\",\"slot\":{slot},\"crop\":{plot?.Kind??-1},\"tier\":{(plot?.Tier??-1)+1},\"cost\":{cost},\"credit\":{returned},\"lost_progress\":{lostProgress:R},\"leaf\":{plots.Leaf},\"active_beds\":{plots.ActiveCount}"));
        }

        void Record(string kind,string payload)
        {
            double time=TickIndex/60d;
            write(FormattableString.Invariant($@"{Marker}{{""type"":""{kind}"",""match"":{match},""tick"":{TickIndex},""t"":{time:R}{payload}}}"));
        }

        static int Bit(bool value)=>value?1:0;
    }
}
