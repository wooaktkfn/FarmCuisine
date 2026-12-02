using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using FarmCuisine;
using UnityEngine;

const float dt=1f/60;

if(args.Length<2)
    throw new ArgumentException("Pass the rules JSON and a source label.");
var options=new JsonSerializerOptions{IncludeFields=true,PropertyNameCaseInsensitive=true,WriteIndented=true};
string ruleText=File.ReadAllText(args[0]);
string rulesSha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(args[0]))).ToLowerInvariant();
using var trace=args.Length>2?File.CreateText(args[2]):null;

var records=new List<object>();
foreach(int count in new[]{16,20,40})
{
    var rule=JsonSerializer.Deserialize<CropRules>(ruleText,options);
    rule.cap=count;
    rule.waves=new[]{new CropWave {at=1.5f,name="Density diagnostic",
        groups=new[]{
            new CropGroup {enemy=0,count=count/2,interval=.08f},
            new CropGroup {enemy=1,count=count/4,interval=.13f},
            new CropGroup {enemy=2,count=count/4,interval=.18f}
        }}};
    foreach(var crop in rule.crops)
        foreach(var s in crop.stages)
            s.hp*=2;
    foreach(var opponent in rule.enemies)opponent.hp*=2;
    int[] starts=new int[2];
    float[] xMin={float.PositiveInfinity,float.PositiveInfinity}, xMax={float.NegativeInfinity,float.NegativeInfinity};
    int attacks=0;
    int[] powerUses=new int[4];
    var dead=new HashSet<int>();
    var paid=new HashSet<int>();
    int sampleTick=0;
#if !BASELINE07
    var shields=new HashSet<int>();
    var charges=new HashSet<int>();
    var launches=new HashSet<int>();
    var firstHit=new Dictionary<int,int>();
    var laterHits=new HashSet<int>();
    var lastBurn=new Dictionary<int,int>();
    var begun=new HashSet<int>();
    var released=new HashSet<int>();
    var closed=new HashSet<int>();
    var attackVictims=new HashSet<(int action,int target)>();
#endif
    var sim=new CropCombat(rule,cue=>{
        switch(cue.Key)
        {
            case "spawn": case "enemy":
                int i=cue.Key=="spawn"?0:1;
                starts[i]++;xMin[i]=Math.Min(xMin[i],cue.At.x);xMax[i]=Math.Max(xMax[i],cue.At.x);
                break;
            case "melee": case "splash": case "impact": case "charge": attacks++;break;
            case "shield":powerUses[0]++;break;
            case "pierce":powerUses[2]++;break;
            case "burn":powerUses[3]++;break;
        }
        if(cue.Key=="charge")powerUses[1]++;
#if !BASELINE07
        switch(cue.Key)
        {
            case "attack_start":
                if(cue.ActionId<=0 || cue.Duration<=0 || !begun.Add(cue.ActionId))
                    throw new InvalidOperationException("Invalid or repeated attack windup.");
                break;
            case "attack_release":
                if(!begun.Contains(cue.ActionId) || closed.Contains(cue.ActionId) || !released.Add(cue.ActionId))
                    throw new InvalidOperationException("Attack released without one live windup.");
                break;
            case "attack_hit":
                if(!released.Contains(cue.ActionId) || closed.Contains(cue.ActionId) || cue.Value<=0 ||
                   !attackVictims.Add((cue.ActionId,cue.TargetId)))
                    throw new InvalidOperationException("Attack damaged the same target twice or hit before release.");
                break;
            case "attack_cancel":
            case "attack_miss":
                if(!begun.Contains(cue.ActionId) || !closed.Add(cue.ActionId) ||
                   cue.Key=="attack_miss" && !released.Contains(cue.ActionId))
                    throw new InvalidOperationException("Attack ended without its matching action.");
                break;
            case "shield":
                if(!shields.Add(cue.UnitId))throw new InvalidOperationException("Repeated one-use shield");
                break;
            case "charge":
                if(!charges.Add(cue.UnitId))throw new InvalidOperationException("Repeated one-use charge");
                break;
            case "ranged":
                if(cue.ActionId<=0 || !launches.Add(cue.ActionId))throw new InvalidOperationException("Invalid shot action Id");
                break;
            case "impact":
                if(!launches.Contains(cue.ActionId) || !firstHit.TryAdd(cue.ActionId,cue.TargetId))
                    throw new InvalidOperationException("Invalid first impact");
                break;
            case "pierce":
                if(!firstHit.TryGetValue(cue.ActionId,out var first) || cue.TargetId==first || !laterHits.Add(cue.ActionId))
                    throw new InvalidOperationException("Shot pierced without distinct target and first impact, or pierced twice");
                break;
            case "burn":
                if(lastBurn.TryGetValue(cue.TargetId,out var previous) && sampleTick-previous<59)
                    throw new InvalidOperationException("Burn timer stacked");
                lastBurn[cue.TargetId]=sampleTick;
                break;
        }
#endif
        if(cue.Key=="death" && !dead.Add(cue.UnitId))throw new InvalidOperationException("duplicate death");
        if(cue.Key=="reward" && (!dead.Contains(cue.UnitId) || !paid.Add(cue.UnitId)))
            throw new InvalidOperationException("reward without one death");
    });

    var streaks=new Dictionary<(int,int),(int last,int length)>();
    long severe=0,persistent=0,contacts=0,enemySevere=0,enemyPersistent=0,enemyContacts=0;
    long engagedObservations=0,unitObservations=0,attackPoseSamples=0,stationaryPressured=0,reversals=0;
    int longestStall=0;
    var motion=new Dictionary<int,(Vector2 at,Vector2 delta,int still)>();
    var observedMotion=new Dictionary<int,ApproachObservation>();
    int facingJitterEpisodes=0,blockedApproachEpisodes=0,maxBlockedTicks=0,targetChanges=0,slotChanges=0;
    int targetAttackStarts=-1,targetAttackHits=-1,slotWait=-1,spawnWait=-1;
    float widest=0,furthestAlly=0;
    int peak=0,maxStreak=0,deploy=0;
    for(int tick=0;tick<2700 && !sim.Won && !sim.Lost;tick++)
    {
        sampleTick=tick;
        while(deploy<count && sim.Deploy(deploy%4,2))deploy++;
        sim.Tick(dt);
        peak=Math.Max(peak,sim.AliveAllies+sim.AliveEnemies);
        var live=sim.Pawns.Where(pawn=>pawn.Hp>0).ToArray();
        if(live.Length==0)continue;
        widest=Math.Max(widest,live.Max(x=>x.At.y)-live.Min(x=>x.At.y));
        foreach(var a in live)
        {
            if(!a.Enemy)furthestAlly=Math.Max(furthestAlly,a.At.x);
            bool engaged=live.Any(b=>a.Enemy!=b.Enemy && (a.At-b.At).sqrMagnitude<=9);
            if(engaged)engagedObservations++;
            bool hasPrior=motion.TryGetValue(a.Id,out var old);
            Vector2 delta=hasPrior?a.At-old.at:Vector2.zero;
            bool idlePressure=hasPrior && engaged && a.State!="attack" && a.State!="hit" && a.State!="spawn" &&
                              delta.sqrMagnitude<.010f*.010f;
            int still=idlePressure?old.still+1:0;
            if(still>=60)stationaryPressured++;
            longestStall=Math.Max(longestStall,still);
            if(engaged && a.State=="attack")attackPoseSamples++;
            if(engaged && old.delta.sqrMagnitude>.01f*.01f && delta.sqrMagnitude>.01f*.01f &&
               Vector2.Dot(delta,old.delta)<-.70f*delta.magnitude*old.delta.magnitude)reversals++;
            motion[a.Id]=(a.At,delta,still);
#if !BASELINE07
            if(!observedMotion.TryGetValue(a.Id,out var observed))
            {
                observed=new ApproachObservation {FacingLeft=a.FacingLeft};
                observedMotion.Add(a.Id,observed);
            }
            int target=a.Target?.Id??0;
            if(target!=observed.Target)targetChanges++;
            if(a.Slot!=observed.Slot)slotChanges++;
            observed.Target=target;observed.Slot=a.Slot;
            bool freeMove=a.State is "move" or "idle";
            if(!freeMove)
            {
                observed.Flips.Clear();
                observed.Jitter=false;
            }
            else if(observed.FreeMove && observed.FacingLeft!=a.FacingLeft)
            {
                observed.Flips.Enqueue((tick,a.At.x));
                while(observed.Flips.Count>0 && tick-observed.Flips.Peek().tick>60)observed.Flips.Dequeue();
                bool jitter=observed.Flips.Count>=3 && Math.Abs(a.At.x-observed.Flips.Peek().x)<.15f;
                if(jitter && !observed.Jitter)
                {
                    facingJitterEpisodes++;
                    trace?.WriteLine($"JITTER team={count} tick={tick} id={a.Id} target={target} slot={a.Slot} x={a.At.x:R} dx={delta.x:R}");
                }
                observed.Jitter=jitter;
            }
            observed.FreeMove=freeMove;
            observed.FacingLeft=a.FacingLeft;
            bool approaching=engaged && freeMove && target!=0 && (a.MoveGoal-a.At).sqrMagnitude>.09f;
            if(!approaching || observed.BlockedAt<0 || (a.At-observed.Anchor).sqrMagnitude>=.0256f)
            {
                observed.Anchor=a.At;
                observed.BlockedAt=approaching?tick:-1;
            }
            if(observed.BlockedAt>=0)
            {
                int blocked=tick-observed.BlockedAt;
                maxBlockedTicks=Math.Max(maxBlockedTicks,blocked);
                if(blocked==120)
                {
                    blockedApproachEpisodes++;
                    trace?.WriteLine($"BLOCKED team={count} tick={tick} id={a.Id} target={target} slot={a.Slot} at={a.At.x:R}/{a.At.y:R} goal={a.MoveGoal.x:R}/{a.MoveGoal.y:R} dx={delta.x:R} dy={delta.y:R}");
                }
            }
#endif
            unitObservations++;
        }
        for(int a=0;a<live.Length;a++)
            for(int b=a+1;b<live.Length;b++)
            {
                var x=live[a];var y=live[b];
                if(x.Enemy!=y.Enemy)continue;
                float sum=x.Radius+y.Radius;
                float d2=(x.At-y.At).sqrMagnitude;
                if(d2>sum*sum*1.25f*1.25f)continue;
                if(x.Enemy)enemyContacts++;else contacts++;
                if(d2>=sum*sum*.65f*.65f)continue;
                if(x.Enemy)enemySevere++;else severe++;
                var key=(x.Id,y.Id);
                streaks.TryGetValue(key,out var prior);
                int streak=prior.last==tick-1?prior.length+1:1;
                streaks[key]=(tick,streak);
                maxStreak=Math.Max(maxStreak,streak);
                if(streak<18)continue;
                if(x.Enemy)enemyPersistent++;else persistent++;
            }
    }

    if(starts[0]!=count || starts[1]!=count)
        throw new InvalidOperationException($"Unfulfilled spawns {starts[0]} {starts[1]}");
    if(attacks==0 || engagedObservations==0 || paid.Count!=sim.Kills)
        throw new InvalidOperationException("Stress scenario never reached its state invariants");
#if !BASELINE07
    if(powerUses.Any(x=>x<=0))throw new InvalidOperationException("A mature ability never fired");
    if(furthestAlly>CropCombat.ForwardStop+.001f)throw new InvalidOperationException("Ally entered enemy spawn reserve");
    targetAttackStarts=sim.AttackStarts;targetAttackHits=sim.AttackHits;
    slotWait=sim.SlotWaitTicks;spawnWait=sim.BlockedSpawnTicks;
    if(sim.DamageDealt.Any(x=>x<=0) || sim.AbilityContribution.Any(x=>x<=0))
        throw new InvalidOperationException("A mature skill failed to have a real outcome");
#endif
    object record=new {
        source=args[1], rulesSha256, tickHz=60, teamSize=count,
        maxConcurrent=peak, durationSeconds=Math.Round(sim.Time,3),
        actualFrontX=Math.Round(furthestAlly,3), spreadY=Math.Round(widest,3),
        severeThreshold=.65,nearDistanceThreshold=1.25,persistentTicks=18,
        longestOverlapTicks=maxStreak,
        ally=new {contacts,severe,persistent,severePct=Percent(severe,contacts),persistentPct=Percent(persistent,contacts)},
        enemy=new {contacts=enemyContacts,severe=enemySevere,persistent=enemyPersistent,
            severePct=Percent(enemySevere,enemyContacts),persistentPct=Percent(enemyPersistent,enemyContacts)},
        attacks,engagedObservations,attackPosePct=Percent(attackPoseSamples,engagedObservations),
        stationaryUnderPressurePct=Percent(stationaryPressured,engagedObservations),longestStallSeconds=longestStall/60.0,
        abruptReversalObservations=reversals,slotWait,spawnWait,targetAttackStarts,targetAttackHits,
        facingJitterEpisodes,blockedApproachEpisodes,maxBlockedSeconds=maxBlockedTicks/60.0,targetChanges,slotChanges,
        pressureProximityPct=Percent(engagedObservations,unitObservations),
        uniqueRewards=paid.Count, abilities=powerUses, spawnXs=new{min=xMin,max=xMax}
    };
    records.Add(record);
}

Console.WriteLine(JsonSerializer.Serialize(records,options));

static double Percent(long total,long samples)=>samples==0?0:Math.Round(total*100.0/samples,3);

sealed class ApproachObservation
{
    public readonly Queue<(int tick,float x)> Flips=new();
    public Vector2 Anchor;
    public bool FacingLeft,FreeMove,Jitter;
    public int Target,Slot=-1,BlockedAt=-1;
}


