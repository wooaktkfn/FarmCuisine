using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using FarmCuisine;
using UnityEngine;

var culture=CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture=culture;
var ruleFile=args.Length>0?args[0]:"Assets/Resources/Crop07/Rules.json";
var options=new JsonSerializerOptions{IncludeFields=true,WriteIndented=true};
var ruleBytes=File.ReadAllBytes(ruleFile);
var ruleSha=Convert.ToHexString(SHA256.HashData(ruleBytes)).ToLowerInvariant();
using var ruleReader=new StreamReader(new MemoryStream(ruleBytes));
var rules=JsonSerializer.Deserialize<CropRules>(ruleReader.ReadToEnd(),options);
var policies=args.Length>2?args[2].Split(','):
    new[]{"wide","line","rush","focus","adapt","adapt-static","novice","novice2","novice-static","carrot","wheat","empty"};
if(policies.Any(IsWardTrial)) VerifyWardTransactions(rules);
VerifyGroupPressure(rules);
VerifyAttackProbe(rules);
VerifyRearRecovery(rules);
var results=new List<object>();
using var raw=args.Length>3?File.CreateText(args[3]):null;
int match=0;
foreach(var name in policies)
for(int variant=0;variant<(name=="empty"?1:3);variant++)
{
    var plots=new CropPlots(rules);
    plots.Start();
    bool wardTrial=IsWardTrial(name);
    var policy=new CropPolicy(wardTrial?"wide":name,variant);
    var investments=new List<object>();
    var samples=new List<object>();
    var clock=new List<double>();
    var cueCounts=new Dictionary<string,int>();
    var rewarded=new HashSet<int>();
    var starts=new double[rules.waves.Length];
    var ends=new double[rules.waves.Length];
    int produced=0,waiting=0,peakEnemy=0,capRun=0,maxCapRun=0,lateCap=0,lateActive=0;
    int[] capTicks=new int[rules.waves.Length+1],activeTicks=new int[rules.waves.Length+1];
    double firstDeploy=-1,next=policy.FirstDecision,firstMature=-1;
    double wardObservedAt=-1, wardDecisionAt=-1;
    int wardWarning=0, wardLeaf=0;
    CropCombat combat=null;
    CropTelemetry telemetry=null;
    combat=new CropCombat(rules,cue=>{
        cueCounts.TryGetValue(cue.Key,out int n);
        cueCounts[cue.Key]=n+1;
        if(cue.Key=="wave"){plots.UnlockForWave(combat.Wave);starts[combat.Wave-1]=combat.Time;}
        if(cue.Key=="wave_end")ends[cue.Amount-1]=combat.Time;
        if(cue.Key=="reward")
        {
            if(!rewarded.Add(cue.UnitId))throw new Exception("duplicate reward "+cue.UnitId);
            plots.Reward(cue.Amount);
        }
        telemetry?.Cue(cue);
    });
    match++;
    if(raw!=null)
    {
        telemetry=new CropTelemetry(rules,plots,combat,raw.WriteLine);
        telemetry.Start(match,ruleSha);
    }
    Func<string> blockReason=telemetry==null?null:()=>telemetry.DeploymentBlockReason;
    (int cell,int order) pending=(-1,-1);
    int due=-1,saleDue=-1,soldKind=-1,saleRefund=0;
    for(int step=0;step<60*460 && !combat.Won && !combat.Lost;step++)
    {
        if(step==saleDue)
        {
            if(!plots.TrySell(pending.cell,out var sale))
                throw new InvalidOperationException("The observed sale could not be confirmed.");
            soldKind=sale.Kind;
            saleRefund=sale.Refund;
            saleDue=-1;
        }
        if(step==due)
        {
            var (cell,order)=pending;
            var before=plots.Cells[cell];
            int prior=order>=10?soldKind:before.Kind,startLeaf=plots.Leaf;
            bool ok=order==4?plots.Grow(cell):plots.Plant(cell,order>=10?order-10:order);
            if(ok)
            {
                policy.Did(cell,order,combat.Time+1f/60);
                clock.Add(combat.Time);
                int delta=plots.Leaf-startLeaf+(order>=10?saleRefund:0);
                investments.Add(new{t=Math.Round(combat.Time,2),cell,order,prior,kind=before.Kind,tier=before.Tier+1,delta});
                if(before.Tier==2 && firstMature<0)firstMature=combat.Time;
            }
            else if(order>=10)throw new InvalidOperationException("The observed new seed could not be planted after a confirmed sale.");
            due=-1;
        }
        else if(step>0 && due<0 && combat.Time>=next && name!="empty")
        {
            next=combat.Time+policy.Interval;
            pending=policy.Plan(rules,plots,combat.Wave,combat.Time);
            telemetry?.Decision(pending.cell,pending.order);
            if(pending.cell>=0)
            {
                // Match the observed capture gesture timing while invoking the domain methods directly.
                due=step+(pending.order>=10?7:pending.order==4?2:4);
                if(pending.order>=10)saleDue=step+3;
            }
        }
        if(wardTrial && wardDecisionAt<0 && combat.TryGetBossWarning(out var warning))
        {
            if(wardWarning!=warning.ActionId)
            {
                wardObservedAt=combat.Time;
                wardWarning=warning.ActionId;
            }
            if(combat.Time-wardObservedAt>=.8 && warning.Duration>.1f && plots.Leaf>=rules.wardCost)
            {
                wardDecisionAt=combat.Time;
                wardLeaf=plots.Leaf;
                var aim=name=="ward-miss"?new Vector2(-9,CropCombat.LaneY):warning.At;
                if(name!="ward-none" && !combat.TryPlaceWard(aim,plots))
                    throw new InvalidOperationException("A matched tactical decision did not deploy.");
            }
        }
        combat.Tick(1f/60);
        if(!combat.Won && !combat.Lost)
            plots.Tick(1f/60,(i,type,tier)=>{
                if(!combat.Deploy(type,tier)){waiting++;return false;}
                produced++;if(firstDeploy<0)firstDeploy=combat.Time;return true;
            },blockReason);
        if(!combat.Won && !combat.Lost)
        {
            bool capped=combat.AliveAllies>=rules.cap;
            activeTicks[combat.Wave]++;
            if(capped)capTicks[combat.Wave]++;
            if(combat.Time>=130)
            {
                lateActive++;
                if(capped)lateCap++;
            }
            capRun=capped?capRun+1:0;
            maxCapRun=Math.Max(maxCapRun,capRun);
            peakEnemy=Math.Max(peakEnemy,combat.AliveEnemies);
            telemetry?.Sample();
        }
        if(step%600==0)
        {
            var front=combat.Pawns.Where(p=>p.Hp>0 && !p.Enemy).Select(p=>p.At.x).DefaultIfEmpty(0).Max();
            samples.Add(new{t=Math.Round(combat.Time,2),hp=combat.Hp,leaf=plots.Leaf,front=Math.Round(front,2),allies=combat.AliveAllies,enemies=combat.AliveEnemies});
        }
    }
    if(plots.Leaf!=rules.initial+plots.Earned+plots.Refunded-plots.Spent || combat.Kills!=rewarded.Count)
        throw new Exception("battle ledger mismatch");
    var layout=string.Join(",",plots.Cells.Select(p=>p.Kind<0?"-":$"{p.Kind}:{p.Tier+1}"));
    var regions=new[]{clock.Count(t=>t<130),clock.Count(t=>t>=130 && t<250),clock.Count(t=>t>=250)};
    double idle=clock.Append(combat.Time).Zip(clock.Prepend(0),(a,b)=>a-b).DefaultIfEmpty(0).Max();
    var intervals=starts.Skip(1).Zip(ends).Where(p=>p.First>0 && p.Second>0).Select(p=>p.First-p.Second);
    double quiet=Math.Max(0,intervals.DefaultIfEmpty(0).Max());
    string status=combat.Won?"WIN":combat.Lost?"LOSS":"TIMEOUT";
    plots.Finish(status=="TIMEOUT"?"TIMEOUT":"MATCH_RESULT");
    telemetry?.End(status);
    results.Add(new{match,name,variant,rules_sha256=ruleSha,status,seconds=Math.Round(combat.Time,2),layout,hp=combat.Hp,kills=combat.Kills,
        earned=plots.Earned,spent=plots.Spent,refunded=plots.Refunded,leaf=plots.Leaf,produced,waiting,
        peak=combat.PeakAllies,mean=Math.Round(combat.MeanAllies,2),firstDeploy=Math.Round(firstDeploy,2),
        firstContact=Math.Round(combat.FirstContact,2),firstMature=Math.Round(firstMature,2),regions,
        longestOrderGap=Math.Round(idle,2),longestQuietWaveGap=Math.Round(quiet,2),starts,ends, investments,samples,cueCounts,
        counts=new{peakEnemy,capTicks,activeTicks,lateCap,lateActive,maxCapRun},
        ward=new{used=combat.WardUses,prevented=combat.WardPrevented,decision=wardDecisionAt,warning=wardWarning,leaf=wardLeaf}});
    Console.WriteLine($"{name,-7} {variant} {status,-7} t={combat.Time:F2} hp={combat.Hp:F0} kills={combat.Kills} leaf={plots.Leaf} idle={idle:F1} quiet={quiet:F1} ops={string.Join("/",regions)} layout={layout}");
}
if(args.Length>1)
{
    File.WriteAllText(args[1],JsonSerializer.Serialize(results,options));
}

static void VerifyWardTransactions(CropRules rules)
{
    var plots=new CropPlots(rules);
    var cues=new List<BattleCue>();
    var combat=new CropCombat(rules,cue=>cues.Add(cue));
    var at=new Vector2(0,CropCombat.LaneY);
    Check(!combat.TryPlaceWard(at,plots),"Preparation cannot spend or enter cooldown.");
    plots.Start();
    Check(!combat.TryPlaceWard(new Vector2(float.NaN,at.y),plots) &&
        !combat.TryPlaceWard(new Vector2(at.x,at.y+combat.Depth+1),plots) &&
        plots.Leaf==rules.initial && combat.WardCooldownRemaining==0,"Invalid targets are atomic.");
    Check(combat.TryPlaceWard(at,plots) && !combat.TryPlaceWard(at,plots) &&
        plots.Leaf==rules.initial-rules.wardCost && combat.WardUses==1,"One cast debits once.");
    for(int step=0;step<60*(rules.wardDuration+.1f);step++)combat.Tick(1f/60);
    var cast=cues.Single(c=>c.Key=="ward_start");
    var ended=cues.Single(c=>c.Key=="ward_end");
    Check(cast.ActionId==ended.ActionId && combat.WardRemaining==0 &&
        combat.WardCooldownRemaining>0 && !combat.TryPlaceWard(at,plots),"Expiry preserves cooldown.");
    combat.Reset();
    plots.Reset();
    Check(combat.WardRemaining==0 && combat.WardCooldownRemaining==0 && combat.WardUses==0 &&
        combat.WardPrevented==0 && plots.Leaf==0,"Reset clears ward, cooldown and spending.");
    plots.Start();
    for(int i=0;i<plots.ActiveCount && plots.Leaf>=rules.wardCost;i++)plots.Plant(i,0);
    int remaining=plots.Leaf;
    Check(remaining<rules.wardCost && !combat.TryPlaceWard(at,plots) &&
        plots.Leaf==remaining && combat.WardCooldownRemaining==0,"Insufficient leaves do not advance cooldown.");
    plots.Finish();
    Check(!combat.TryPlaceWard(at,plots),"Ended production cannot buy tactical support.");
}

static bool IsWardTrial(string name)=>name is "ward" or "ward-good" or "ward-none" or "ward-miss";

static void VerifyAttackProbe(CropRules rules)
{
    var cues=new List<BattleCue>();
    var combat=new CropCombat(rules,cues.Add);
    for(int crop=0;crop<rules.crops.Length;crop++)
    for(int tier=0;tier<rules.crops[crop].stages.Length;tier++)
    {
        var (ally,enemy)=combat.StartAttackProbe(crop,tier);
        cues.Clear();
        Check(ally.Kind==crop*3+tier && ally.MaxHp==rules.crops[crop].stages[tier].hp &&
              ally.Id!=enemy.Id && !ally.Enemy && enemy.Enemy,"Attack probe uses the real crop and enemy profiles.");
        for(int i=0;i<300 && combat.DamageDealt[crop]<=0;i++)combat.Tick(1f/60);
        Check(combat.DamageDealt[crop]>0,
              $"No real hit for crop {crop}, tier {tier}: ally {ally.At}/{ally.State}, enemy {enemy.At}/{enemy.State}, attempts {combat.AttackStarts}.");
        var hit=cues.FirstOrDefault(c=>c.Key=="attack_hit" && c.UnitId==ally.Id);
        int start=cues.FindIndex(c=>c.Key=="attack_start" && c.ActionId==hit.ActionId);
        int release=cues.FindIndex(c=>c.Key=="attack_release" && c.ActionId==hit.ActionId);
        Check(hit.ActionId>0 && hit.TargetId>0 && hit.Value>0 && start>=0 && release>start,
              $"Missing linked windup, release or hit for crop {crop}, tier {tier}.");
    }
}

static void VerifyRearRecovery(CropRules rules)
{
    var combat=new CropCombat(rules,null);
    var (ally,enemy)=combat.StartAttackProbe(1,2);
    ally.At=ally.Next=ally.MoveGoal=new Vector2(CropCombat.FriendlyX,CropCombat.LaneY);
    enemy.At=enemy.Next=enemy.MoveGoal=new Vector2(CropCombat.FriendlyX-5.4f,CropCombat.LaneY);
    for(int tick=0;tick<480 && combat.DamageDealt[1]<=0;tick++)combat.Tick(1f/60);
    Check(combat.DamageDealt[1]>0 && ally.At.x<CropCombat.FriendlyX,
        "A newly deployed reserve pursues and hits a live intruder behind the rally.");
}

static void VerifyGroupPressure(CropRules source)
{
    var wave=new CropWave{at=0,name="Pressure",groups=new[]{
        new CropGroup{enemy=3,count=1,offset=0,attackScale=1.35f,splashRadius=1.4f},
        new CropGroup{enemy=3,count=1,offset=1}
    }};
    var combat=new CropCombat(new CropRules{baseHP=source.baseHP,enemies=source.enemies,waves=new[]{wave}},null);
    combat.Tick(1f/60);
    Check(combat.Pawns.Count==1 && Math.Abs(combat.Pawns[0].Damage-source.enemies[3].damage*1.35f)<.001 &&
        combat.Pawns[0].Splash==1.4f,
        "Only a configured enemy group receives its late-wave pressure.");
    combat.Tick(1);
    Check(combat.Pawns.Count==2 && combat.Pawns[1].Damage==source.enemies[3].damage &&
        combat.Pawns[1].Splash==source.enemies[3].splash,
        "A neighboring group of the same enemy uses ordinary pressure.");
}

static void Check(bool condition,string reason)
{
    if(!condition)throw new InvalidOperationException(reason);
}
