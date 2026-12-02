using System;
using System.Collections.Generic;
using UnityEngine;

namespace FarmCuisine
{
    public readonly struct BattleCue
    {
        public readonly string Key;
        public readonly Vector2 At,Origin;
        public readonly int Kind,Amount,UnitId,ActionId,TargetId;
        public readonly float Radius,Duration,Value;
        public readonly int RelatedActionId;

        public BattleCue(string key,Vector2 at,int kind=-1,int amount=0,int unitId=0,float radius=0,Vector2? origin=null,
                         int actionId=0,int targetId=0,float duration=0,float value=0,int relatedActionId=0)
        {
            Key=key;
            At=at;
            Origin=origin??at;
            Kind=kind;
            Amount=amount;
            UnitId=unitId;
            ActionId=actionId;
            TargetId=targetId;
            Radius=radius;
            Duration=duration;
            Value=value;
            RelatedActionId=relatedActionId;
        }
    }

    public sealed class CropPawn
    {
        public int Id,Kind,Reward;
        public bool Enemy,FacingLeft;
        public Vector2 At;
        public float Hp,MaxHp,Radius;
        public string State="spawn";
        public int Pose;

        internal float Damage,Speed,Range,Windup,AttackSeconds,ProjectileSpeed,Splash,Armor,HomeY,RallyX;
        internal float SpawnAt,AttackAt=-1000,HitAt=-1000,DeathAt=-1000,ReadyAt,PlanAt,WalkTime,SettleAt;
        internal float ActiveWindup,StandbyY,WarningRadius,AvoidUntil,AvoidSide;
        internal int Wave,Slot=-1,StandbySlot=-1,BossAttacks,WarningId,AttackActionId,BurnActionId;
        internal CropPawn[] Slots;
        internal float BurnUntil,BurnTick,ChargeTravel;
        internal bool Charging,SpecialReady;
        internal bool InflictedDamage;
        internal bool Pending,AimingAtBase;
        internal bool RearAttack;
        internal CropPawn Target,Aim,BurnOwner;
        internal Vector2 Next,Nudge,MoveGoal,WarningPoint,ChargeOrigin;
        internal Vector2 ProgressAnchor,BypassGoal,Intent;
        internal float ProgressAt,BypassUntil,TurnTime;
        internal int ProgressTarget;
    }

    public sealed class CropShot
    {
        public int Id;
        internal int ActionId,AimId;
        public Vector2 At;
        internal float Remaining,Damage;
        internal Vector2 Direction,Origin;
        internal CropPawn Owner,FirstHit;
        internal bool Piercing;
    }

    public sealed class CropCombat
    {
        public const float LaneY=-2.5f, FriendlyX=0f, HostileX=23.3f, VaultX=-14f, ForwardStop=17.25f;
        const float Recovery=.255f, DeathDuration=.44f, SpawnDuration=.27f;
        const float ApproachX=18.85f;
        const int StandbyRows=7, StandbyColumns=7;
        static readonly float[] SlotAngles={0,-.62f,.62f,-1.18f,1.18f};
        readonly float depth;
        readonly CropSpace index=new();
        CropPawn rearThreat;
        public readonly float[] DamageDealt=new float[4],DamageTaken=new float[4],AbilityContribution=new float[4];
        public readonly int[] CropDeaths=new int[4],AbilityUses=new int[4];
        public readonly int[] CropKills=new int[4],EngagedCrops=new int[4];
        public readonly double[] CropDeathLifetimes=new double[4],CropEngagementDelays=new double[4];
        public int CarrotRaiderKills {get;private set;}
        public float CarrotRaiderDamage {get;private set;}
        public int PepperMultiHits {get;private set;}
        public float PepperMultiDamage {get;private set;}
        public int SlotWaitTicks {get;private set;}
        public int BlockedSpawnTicks {get;private set;}
        public int AttackStarts {get;private set;}
        public int AttackHits {get;private set;}
        public int SampledAttacks=>AttackStarts;
        public float FrontX {get;private set;}
        public float MeanFrontX=>Time>0?(float)(frontIntegral/Time):0;
        public float Depth=>depth;
        double frontIntegral;
        float lastSpawnBlock=-100;
        readonly CropRules rules;
        readonly Action<BattleCue> cue;
        readonly List<(float at,int wave,int type,float entryY,float attackScale,float splashRadius)> schedule=new();
        readonly CropPawn[] standby=new CropPawn[StandbyRows*StandbyColumns];
        readonly int[] outstanding;
        readonly bool[] cleared;
        int spawnIndex,nextId,allySerial,enemySerial,attackSerial;
        float deathTail;
        double allyIntegral;
        public readonly List<CropPawn> Pawns=new();
        public readonly List<CropShot> Shots=new();
        public float Hp {get;private set;}
        public int Wave {get;private set;}
        public int Kills {get;private set;}
        public double Time {get;private set;}
        public bool Won {get;private set;}
        public bool Lost {get;private set;}
        public int AliveAllies {get;private set;}
        public int AliveEnemies {get;private set;}
        public int PeakAllies {get;private set;}
        public int BaseHits {get;private set;}
        public double FirstContact {get;private set;}=-1;
        public float MeanAllies=>Time>0?(float)(allyIntegral/Time):0;
        public float NextWaveIn=>Wave<rules.waves.Length?Mathf.Max(0,rules.waves[Wave].at-(float)Time):-1;
        public string NextWaveName=>Wave<rules.waves.Length?rules.waves[Wave].name:"";
        int wardId;
        double wardUntil,wardCooldownUntil;
        public Vector2 WardCenter {get;private set;}
        public int WardUses {get;private set;}
        public float WardPrevented {get;private set;}
        public float WardRemaining=>wardId==0?0:Mathf.Max(0,(float)(wardUntil-Time));
        public float WardCooldownRemaining=>Mathf.Max(0,(float)(wardCooldownUntil-Time));

        public CropCombat(CropRules rules,Action<BattleCue> cue)
        {
            this.rules=rules;
            this.cue=cue;
            depth=Mathf.Clamp(rules.arenaDepth,2.1f,4.9f);
            outstanding=new int[rules.waves.Length];
            cleared=new bool[rules.waves.Length];
            for(int w=0;w<rules.waves.Length;w++)
            {
                var wave=rules.waves[w];
                for(int g=0;g<wave.groups.Length;g++)
                {
                    var group=wave.groups[g];
                    float center=LaneY+((w*3+g*2)%5-2)*depth*.29f;
                    for(int i=0;i<group.count;i++)
                    {
                        float entryY=group.enemy==3
                            ?center+((i*3)%5-2)*depth*.13f
                            :group.enemy==1
                                ?LaneY+((i+g)%2==0?1:-1)*depth*.72f
                                :group.enemy==4?LaneY:float.NaN;
                        schedule.Add((wave.at+group.offset+group.interval*i,w,group.enemy,entryY,
                            group.attackScale>0?group.attackScale:1,group.splashRadius));
                    }
                }
            }
            schedule.Sort((a,b)=>a.at!=b.at?a.at.CompareTo(b.at):
                a.wave!=b.wave?a.wave.CompareTo(b.wave):a.type.CompareTo(b.type));
            Reset();
        }

        public void Reset()
        {
            Pawns.Clear();
            Shots.Clear();
            rearThreat=null;
            for(int i=0;i<outstanding.Length;i++)outstanding[i]=0;
            foreach(var entry in schedule)outstanding[entry.wave]++;
            Array.Clear(cleared,0,cleared.Length);
            Array.Clear(standby,0,standby.Length);
            spawnIndex=nextId=allySerial=enemySerial=attackSerial=0;
            Hp=rules.baseHP;
            Wave=Kills=AliveAllies=AliveEnemies=PeakAllies=BaseHits=0;
            Time=allyIntegral=frontIntegral=deathTail=FrontX=0;
            SlotWaitTicks=BlockedSpawnTicks=AttackStarts=AttackHits=0;
            lastSpawnBlock=-100;
            index.Fill(Pawns,false);
            Array.Clear(DamageDealt,0,4);Array.Clear(DamageTaken,0,4);Array.Clear(AbilityContribution,0,4);
            Array.Clear(CropDeaths,0,4);Array.Clear(AbilityUses,0,4);
            Array.Clear(CropKills,0,4);Array.Clear(EngagedCrops,0,4);
            Array.Clear(CropDeathLifetimes,0,4);Array.Clear(CropEngagementDelays,0,4);
            CarrotRaiderKills=PepperMultiHits=0;
            CarrotRaiderDamage=PepperMultiDamage=0;
            FirstContact=-1;
            Won=Lost=false;
            wardId=WardUses=0;
            wardUntil=wardCooldownUntil=WardPrevented=0;
            WardCenter=Vector2.zero;
        }

        public bool IsWardPosition(Vector2 at)=>
            at.x>=VaultX && at.x<=ForwardStop && at.y>=LaneY-depth && at.y<=LaneY+depth;

        internal bool TryPlaceWard(Vector2 at,CropPlots plots)
        {
            if(Won || Lost || wardId!=0 || WardCooldownRemaining>0 ||
               !IsWardPosition(at) || !plots.TrySpendWard())return false;
            // Tactical clicks must not change pawn IDs used in deterministic movement and target selection.
            wardId=int.MaxValue-++WardUses;
            WardCenter=at;
            wardUntil=Time+rules.wardDuration;
            wardCooldownUntil=Time+rules.wardCooldown;
            cue?.Invoke(new BattleCue("ward_start",at,amount:rules.wardCost,radius:rules.wardRadius,
                actionId:wardId,duration:rules.wardDuration));
            return true;
        }

        internal void StopWard()
        {
            if(wardId==0)return;
            int finished=wardId;
            wardId=0;
            cue?.Invoke(new BattleCue("ward_end",WardCenter,radius:rules.wardRadius,actionId:finished));
        }

        public bool TryGetBossWarning(out BattleCue warning)
        {
            foreach(var boss in Pawns)
            {
                if(boss.WarningId==0 || boss.Hp<=0)continue;
                float remaining=Mathf.Max(0,boss.AttackAt+boss.ActiveWindup-(float)Time);
                warning=new BattleCue(boss.RearAttack?"telegraph_rear":"telegraph",boss.WarningPoint,
                    boss.Kind,unitId:boss.Id,radius:boss.WarningRadius,origin:boss.At,
                    actionId:boss.WarningId,targetId:boss.Aim?.Id??0,duration:remaining);
                return true;
            }
            warning=default;
            return false;
        }

        public bool Deploy(int crop,int stage)
        {
            if(Won || Lost || AliveAllies>=rules.cap || crop<0 || crop>=rules.crops.Length)return false;
            var profile=rules.crops[crop];
            if(stage<0 || stage>=profile.stages.Length)return false;
            var tier=profile.stages[stage];
            var pawn=Spawn(crop*3+stage,false,profile.radius+.035f*stage,tier.hp);
            if(pawn==null){SpawnWait(false);return false;}
            pawn.Damage=tier.damage;
            pawn.SpecialReady=stage==2;
            pawn.Speed=profile.speed;
            pawn.Range=profile.range;
            pawn.Windup=profile.windup;
            pawn.AttackSeconds=tier.attackSeconds;
            pawn.ProjectileSpeed=profile.projectile;
            pawn.Splash=profile.splash;
            ReserveStandby(pawn);
            AliveAllies++;
            PeakAllies=Math.Max(PeakAllies,AliveAllies);
            Emit("spawn",pawn.At,pawn);
            return true;
        }

        internal (CropPawn ally,CropPawn enemy) StartAttackProbe(int crop,int tier)
        {
            Reset();
            if(!Deploy(crop,tier) || !Invade(2,0,LaneY,1,0))
                throw new InvalidOperationException("Attack probe could not deploy its fixtures.");
            var ally=Pawns[0];
            var enemy=Pawns[1];
            var center=new Vector2(5.6f,LaneY);
            ally.At=ally.Next=ally.MoveGoal=center;
            enemy.At=enemy.Next=enemy.MoveGoal=center+Vector2.right*(Reach(ally,enemy)-.08f);
            if(crop==3 || crop==2 && tier==2)
            {
                if(!Invade(2,0,LaneY+.7f,1,0))
                    throw new InvalidOperationException("Attack probe could not deploy its second target.");
                var secondary=Pawns[Pawns.Count-1];
                secondary.At=secondary.Next=secondary.MoveGoal=enemy.At+
                    (crop==3?new Vector2(.78f,.95f):Vector2.right*1.20f);
            }
            return (ally,enemy);
        }

        bool Invade(int kind,int wave,float entryY,float attackScale,float splashRadius)
        {
            var profile=rules.enemies[kind];
            var pawn=Spawn(12+kind,true,profile.radius,profile.hp,entryY);
            if(pawn==null){SpawnWait(true);return false;}
            pawn.Damage=profile.damage*attackScale;
            pawn.Speed=profile.speed;
            pawn.Range=profile.range;
            pawn.Windup=profile.windup;
            pawn.AttackSeconds=profile.attackSeconds;
            pawn.Splash=Mathf.Max(profile.splash,splashRadius);
            pawn.Armor=profile.armor;
            pawn.Reward=profile.reward;
            pawn.Wave=wave;
            AliveEnemies++;
            Emit("enemy",pawn.At,pawn);
            if(kind==4)Emit("boss",pawn.At,pawn);
            return true;
        }

        void SpawnWait(bool enemy)
        {
            BlockedSpawnTicks++;
            if(Time-lastSpawnBlock<.75)return;
            lastSpawnBlock=(float)Time;
            cue?.Invoke(new BattleCue("spawn_wait",new Vector2(enemy?HostileX:FriendlyX,LaneY),amount:BlockedSpawnTicks));
        }

        CropPawn Spawn(int kind,bool enemy,float radius,float hp,float entryY=float.NaN)
        {
            int serial=enemy?enemySerial:allySerial;
            float x=enemy?HostileX:FriendlyX;
            float room=Mathf.Max(.5f,depth-radius*.52f);
            float home=float.IsNaN(entryY)?LaneY+((serial*.618034f)%1*2-1)*room:entryY;
            float best=float.PositiveInfinity;
            Vector2 spot=default;
            const int choices=13;
            for(int i=0;i<choices;i++)
            {
                var at=new Vector2(x,LaneY+Mathf.Lerp(-room,room,i/(choices-1f)));
                float score=Mathf.Abs(at.y-home);
                if(score>=best)continue;
                bool clear=true;
                foreach(var other in Pawns)
                {
                    if(other.Hp<=0 || Mathf.Abs(other.At.x-x)>2.2f)continue;
                    float gap=(radius+other.Radius)*.94f+.07f;
                    if((at-other.At).sqrMagnitude<gap*gap){clear=false;break;}
                }
                if(!clear)continue;
                spot=at;best=score;
            }
            if(float.IsPositiveInfinity(best))return null;
            if(enemy)enemySerial++;else allySerial++;
            var pawn=new CropPawn {
                Id=++nextId,Kind=kind,Enemy=enemy,FacingLeft=enemy,At=spot,Next=spot,MoveGoal=spot,
                Hp=hp,MaxHp=hp,Radius=radius,HomeY=home,StandbyY=home,SpawnAt=(float)Time,WalkTime=(serial%11)*.043f
            };
            Pawns.Add(pawn);
            return pawn;
        }

        void ReserveStandby(CropPawn pawn)
        {
            int preferred=(pawn.Kind/3) switch {0=>0,1=>1,2=>3,_=>2};
            int chosen=pawn.StandbySlot;
            float best=float.PositiveInfinity;
            for(int i=0;i<standby.Length;i++)
            {
                if(standby[i]!=null && standby[i]!=pawn)continue;
                int column=i/StandbyRows;
                var site=StandbyPoint(i);
                float weight=Mathf.Abs(column-preferred)*1.45f+Mathf.Abs(pawn.StandbyY-site.y)*.62f;
                if(i==pawn.StandbySlot)weight-=.65f;
                if(weight>=best)continue;
                best=weight;
                chosen=i;
            }
            if(chosen<0 || chosen==pawn.StandbySlot)return;
            ReleaseStandby(pawn);
            pawn.StandbySlot=chosen;
            standby[chosen]=pawn;
            var point=StandbyPoint(chosen);
            pawn.RallyX=point.x;
            pawn.HomeY=point.y;
        }

        Vector2 StandbyPoint(int slot)
        {
            int row=slot%StandbyRows;
            int column=slot/StandbyRows;
            return new Vector2(14.55f-column*1.27f-(row%2)*.56f,
                LaneY+(row-3)*(depth*.93f/3f));
        }

        void ReleaseStandby(CropPawn pawn)
        {
            if(pawn.StandbySlot<0)return;
            standby[pawn.StandbySlot]=null;
            pawn.StandbySlot=-1;
        }

        public void Tick(float dt)
        {
            if(Won || Lost || dt<=0)return;
            Time+=dt;
            float now=(float)Time;
            if(wardId!=0 && Time>=wardUntil)StopWard();
            allyIntegral+=AliveAllies*dt;
            while(Wave<rules.waves.Length && now+.0001f>=rules.waves[Wave].at)
            {
                Wave++;
                cue?.Invoke(new BattleCue("wave",new Vector2(HostileX,LaneY),Wave,Wave));
            }
            while(spawnIndex<schedule.Count && now+.0001f>=schedule[spawnIndex].at)
            {
                var spawn=schedule[spawnIndex];
                if(!Invade(spawn.type,spawn.wave,spawn.entryY,spawn.attackScale,spawn.splashRadius))break;
                spawnIndex++;
            }

            index.Fill(Pawns,false);
            rearThreat=null;
            foreach(var intruder in Pawns)
                if(IsRearIntruder(intruder) && (rearThreat==null || intruder.At.x<rearThreat.At.x))
                    rearThreat=intruder;
            AdvanceBurn(now);
            AdvanceShots(dt,now);
            foreach(var pawn in Pawns)
            {
                if(pawn.Hp<=0)continue;
                Plan(pawn,now,dt);
                if(Hp==0)
                {
                    Resolve(false);
                    return;
                }
            }
            Separate(dt,now);
            frontIntegral+=FrontX*dt;
            for(int i=0;i<Wave;i++)
            {
                if(cleared[i] || outstanding[i]>0)continue;
                cleared[i]=true;
                cue?.Invoke(new BattleCue("wave_end",new Vector2(HostileX,LaneY),i+1,i+1));
            }
            if(Wave==rules.waves.Length && spawnIndex==schedule.Count && AliveEnemies==0)Resolve(true);
        }

        void Plan(CropPawn pawn,float now,float dt)
        {
            pawn.Next=pawn.At;
            pawn.Intent=Vector2.zero;
            if(now-pawn.SpawnAt<SpawnDuration)return;
            if(pawn.Pending)
            {
                if(now+.0001f>=pawn.AttackAt+pawn.ActiveWindup)
                {
                    pawn.Pending=false;
                    Strike(pawn,now);
                }
                else if(pawn.Charging)PlanCharge(pawn,dt);
            }
            if(pawn.Hp<=0 || now-pawn.AttackAt<pawn.ActiveWindup+Recovery)return;

            if(now>=pawn.PlanAt || (pawn.Target!=null && pawn.Target.Hp<=0))
                PickTarget(pawn,now);
            var target=pawn.Target;
            bool atVault=pawn.Enemy && target==null && CanHitVault(pawn,0);
            if(atVault || (target!=null && InReach(pawn,target)))
            {
                pawn.MoveGoal=pawn.At;
                pawn.ProgressTarget=0;
                pawn.BypassUntil=0;
                if(now+.0001f>=pawn.ReadyAt)BeginAttack(pawn,target,atVault,now);
                return;
            }

            Vector2 goal;
            if(target!=null && target.Hp>0)
                goal=pawn.Slot>=0?ContactPoint(pawn,target,pawn.Slot):RangedPoint(pawn,target);
            else if(pawn.Enemy)
            {
                float near=Mathf.Clamp01((pawn.At.x-VaultX)/6);
                float y=Mathf.Lerp(LaneY+Mathf.Clamp(pawn.HomeY-LaneY,-1.25f,1.25f),pawn.HomeY,near);
                goal=new Vector2(VaultX,y);
            }
            else if(DefendsRear(pawn))
                goal=new Vector2(rearThreat.At.x+1.35f,rearThreat.At.y);
            else
            {
                goal=new Vector2(pawn.RallyX,pawn.HomeY);
                if(now>=pawn.SettleAt && (goal-pawn.At).sqrMagnitude<.20f)
                {
                    pawn.SettleAt=now+1.5f+(pawn.Id%7)*.14f;
                    ReserveStandby(pawn);
                    goal=new Vector2(pawn.RallyX,pawn.HomeY);
                }
            }

            if(target!=null)goal=ApproachGoal(pawn,target,goal,now);
            else pawn.ProgressTarget=0;
            pawn.MoveGoal=Limit(goal,pawn.Enemy);
            var movement=pawn.MoveGoal-pawn.At;
            if(movement.sqrMagnitude<(target==null?.0225f:.0049f))return;
            Vector2 travel=Vector2.ClampMagnitude(movement,pawn.Speed*dt);
            if(Mathf.Abs(travel.x)>.001f && now>=pawn.BypassUntil)
                travel=AvoidAhead(pawn,travel,pawn.MoveGoal,now);
            pawn.Next=Limit(pawn.At+travel,pawn.Enemy);
            pawn.Intent=pawn.Next-pawn.At;
        }

        Vector2 ApproachGoal(CropPawn pawn,CropPawn target,Vector2 goal,float now)
        {
            const float probeInterval=.58f;
            if(pawn.ProgressTarget!=target.Id)
            {
                pawn.ProgressTarget=target.Id;
                pawn.ProgressAnchor=pawn.At;
                pawn.ProgressAt=now+probeInterval;
                pawn.BypassUntil=0;
            }
            if(now<pawn.BypassUntil && (pawn.BypassGoal-pawn.At).sqrMagnitude>.055f)
                return pawn.BypassGoal;
            if(now<pawn.ProgressAt)return goal;
            float progress=(pawn.At-pawn.ProgressAnchor).sqrMagnitude;
            pawn.ProgressAnchor=pawn.At;
            pawn.ProgressAt=now+probeInterval;
            if(progress>=.0484f || (goal-pawn.At).sqrMagnitude<.09f)return goal;
            Vector2 approach=Vector2.right*Mathf.Sign(target.At.x-pawn.At.x)*.38f;
            Vector2 above=Limit(pawn.At+approach+Vector2.up*.60f,pawn.Enemy);
            Vector2 below=Limit(pawn.At+approach-Vector2.up*.60f,pawn.Enemy);
            pawn.BypassGoal=BypassScore(pawn,above,goal)>BypassScore(pawn,below,goal)?above:below;
            pawn.BypassUntil=now+.54f;
            return pawn.BypassGoal;
        }

        float BypassScore(CropPawn pawn,Vector2 point,Vector2 goal)
        {
            float score=(point-pawn.At).sqrMagnitude*.16f-Mathf.Abs(point.y-goal.y)*.08f;
            foreach(var other in index.Around(point,1.50f))
            {
                if(other==pawn || other.Hp<=0)continue;
                float gap=pawn.Radius+other.Radius+.21f;
                score-=Mathf.Max(0,gap-(point-other.At).magnitude);
            }
            return score;
        }

        Vector2 AvoidAhead(CropPawn pawn,Vector2 travel,Vector2 goal,float now)
        {
            float direction=Mathf.Sign(travel.x);
            float best=0;
            CropPawn blocking=null;
            bool standbyTravel=!pawn.Enemy && pawn.Target==null;
            foreach(var other in index.Around(pawn.At,1.76f))
            {
                if(other==pawn || other.Hp<=0 || other.Enemy!=pawn.Enemy)continue;
                Vector2 diff=other.At-pawn.At;
                float forward=direction*diff.x;
                float width=(other.Radius+pawn.Radius)*.92f;
                if(forward<.12f || forward>width+.43f || Mathf.Abs(diff.y)>width*.75f)continue;
                float weight=(1-forward/(width+.43f))*(1-Mathf.Abs(diff.y)/(width*.75f));
                if(weight<=best)continue;
                best=weight;
                blocking=other;
            }
            if(blocking==null || best<.13f)return travel;
            float side=pawn.AvoidSide;
            if(now>=pawn.AvoidUntil)
            {
                float signed=goal.y-pawn.At.y;
                if(Mathf.Abs(signed)<.29f)signed=pawn.At.y-blocking.At.y;
                if(Mathf.Abs(signed)<.15f)signed=pawn.Id%2==0?1:-1;
                side=Mathf.Sign(signed);
                if(Mathf.Abs(pawn.At.y+side*.62f-LaneY)>depth)side=-side;
                pawn.AvoidSide=side;
                pawn.AvoidUntil=now+.40f;
            }
            var detour=new Vector2(travel.x*.38f,side*travel.magnitude*.82f);
            float turn=standbyTravel?Mathf.Min(.84f,best*2.3f):Mathf.Min(.78f,best*1.45f);
            return Vector2.Lerp(travel,detour,turn);
        }

        Vector2 Limit(Vector2 at,bool enemy)=>
            new(Mathf.Clamp(at.x,VaultX,enemy?HostileX:ForwardStop),Mathf.Clamp(at.y,LaneY-depth,LaneY+depth));
        static float Reach(CropPawn pawn,CropPawn target)=>pawn.Range+pawn.Radius+target.Radius;
        static bool InReach(CropPawn pawn,CropPawn target,float allowance=0)
        {
            if(target.Hp<=0)return false;
            float reach=Reach(pawn,target)+allowance;
            return (target.At-pawn.At).sqrMagnitude<=reach*reach;
        }
        static bool UsesSlot(CropPawn pawn)=>pawn.ProjectileSpeed<=0 && (pawn.Splash<=0 || pawn.Enemy);
        static bool CanHitVault(CropPawn pawn,float allowance)
        {
            float reach=pawn.Range+pawn.Radius+.48f+allowance;
            float y=Mathf.Max(0,Mathf.Abs(pawn.At.y-LaneY)-1.25f);
            float x=pawn.At.x-VaultX;
            return x*x+y*y<=reach*reach;
        }

        void ReleaseSlot(CropPawn pawn)
        {
            if(pawn.Slot>=0 && pawn.Target?.Slots!=null && pawn.Target.Slots[pawn.Slot]==pawn)
                pawn.Target.Slots[pawn.Slot]=null;
            pawn.Slot=-1;
            pawn.Target=null;
        }

        static bool IsRearIntruder(CropPawn pawn)=>pawn.Enemy && pawn.Hp>0 && pawn.At.x<FriendlyX-.75f;

        // Keep the right-side formation committed while central reserves cover a breached rally.
        bool DefendsRear(CropPawn pawn)=>!pawn.Enemy && pawn.At.x<=FriendlyX+2 && rearThreat?.Hp>0;

        bool ApproachesFromRight(CropPawn pawn,CropPawn target)=>pawn.Enemy || DefendsRear(pawn) && IsRearIntruder(target);

        void PickTarget(CropPawn pawn,float now)
        {
            float limit=Mathf.Max(pawn.Kind<=2&&!pawn.Enemy?3.55f:4.45f,pawn.Range+2.15f);
            float best=float.PositiveInfinity;
            bool defend=DefendsRear(pawn);
            float forward=pawn.Enemy || defend?-1:1;
            CropPawn previous=pawn.Target,chosen=null;
            int bestSlot=-1;
            bool slot=UsesSlot(pawn);
            bool anySlotBlocked=false;
            pawn.PlanAt=now+.19f+(pawn.Id%7)*.019f;
            foreach(var target in index.Around(pawn.At,limit))
            {
                if(target.Enemy==pawn.Enemy || target.Hp<=0 || defend && !IsRearIntruder(target))continue;
                var diff=target.At-pawn.At;
                if(diff.sqrMagnitude>limit*limit || (!pawn.Enemy && target.At.x>ApproachX))continue;
                bool inReach=InReach(pawn,target);
                if(forward*diff.x<-.72f && !inReach)continue;
                float weight=diff.magnitude+Mathf.Abs(diff.y)*.095f+(inReach?-.47f:0)+(previous==target?-.63f:0);
                if(pawn.Kind==13 && target.Kind>=6 && diff.x<0)weight-=.85f;
                if(pawn.Splash>0 && !pawn.Enemy)
                {
                    int count=0;
                    foreach(var member in index.Around(target.At,pawn.Splash))
                        if(member.Enemy!=pawn.Enemy && member.Hp>0 && (member.At-target.At).sqrMagnitude<pawn.Splash*pawn.Splash)
                            count++;
                    weight-=Mathf.Min(6,count)*.45f;
                }
                if(weight>=best)continue;
                int choice=slot?AvailableSlot(pawn,target): -1;
                if(slot && choice<0){anySlotBlocked=true;continue;}
                best=weight;chosen=target;bestSlot=choice;
            }
            if(chosen==null && anySlotBlocked)SlotWaitTicks++;
            if(previous==chosen && pawn.Slot==bestSlot)return;
            ReleaseSlot(pawn);
            pawn.Target=chosen;
            pawn.Slot=bestSlot;
            if(bestSlot>=0)
            {
                chosen.Slots??=new CropPawn[SlotAngles.Length];
                chosen.Slots[bestSlot]=pawn;
            }
        }

        int AvailableSlot(CropPawn pawn,CropPawn target)
        {
            int chosen=-1;
            float best=float.PositiveInfinity;
            for(int i=0;i<SlotAngles.Length;i++)
            {
                var holder=target.Slots?[i];
                if(holder!=null && holder!=pawn && holder.Hp>0)continue;
                var point=ContactPoint(pawn,target,i);
                float reach=Reach(pawn,target);
                if((target.At-point).sqrMagnitude>reach*reach)continue;
                float weight=(point-pawn.At).sqrMagnitude*.74f+Mathf.Abs(point.y-pawn.HomeY)*.17f;
                foreach(var neighbor in index.Around(point,1.39f))
                {
                    if(neighbor==pawn || neighbor.Hp<=0 || neighbor.Enemy!=pawn.Enemy)continue;
                    float gap=pawn.Radius+neighbor.Radius+.09f;
                    weight+=Mathf.Max(0,gap-(point-neighbor.At).magnitude)*1.55f;
                }
                if(holder==pawn)weight-=.69f;
                if(weight>=best)continue;
                best=weight;chosen=i;
            }
            return chosen;
        }

        Vector2 ContactPoint(CropPawn pawn,CropPawn target,int slot)
        {
            float sign=ApproachesFromRight(pawn,target)?1:-1;
            float reach=pawn.Radius+target.Radius+pawn.Range*.76f;
            float angle=SlotAngles[slot];
            return Limit(target.At+new Vector2(sign*Mathf.Cos(angle),Mathf.Sin(angle))*reach,pawn.Enemy);
        }

        Vector2 RangedPoint(CropPawn pawn,CropPawn target)
        {
            float delta=Mathf.Clamp((pawn.HomeY-target.At.y)*.48f,-1.58f,1.58f);
            float reach=Reach(pawn,target)*.86f;
            float x=Mathf.Sqrt(Mathf.Max(.25f,reach*reach-delta*delta));
            return target.At+new Vector2(ApproachesFromRight(pawn,target)?x:-x,delta);
        }

        void BeginAttack(CropPawn pawn,CropPawn target,bool atVault,float now)
        {
            pawn.FacingLeft=atVault || target.At.x<pawn.At.x;
            pawn.TurnTime=0;
            pawn.Aim=target;
            pawn.AimingAtBase=atVault;
            pawn.Pending=true;
            pawn.AttackAt=now;
            pawn.Pose=0;
            pawn.State="attack";
            pawn.ActiveWindup=pawn.Windup;
            pawn.WarningPoint=atVault?new Vector2(VaultX,pawn.At.y):target.At;
            pawn.Charging=pawn.Kind==5 && pawn.SpecialReady && target!=null && ChargePath(pawn,target);
            pawn.ChargeOrigin=pawn.At;
            pawn.ChargeTravel=0;
            AttackStarts++;
            pawn.AttackActionId=pawn.Kind==16?++nextId:1000000+ ++attackSerial;
            if(pawn.Kind==16)
            {
                pawn.RearAttack=!atVault && pawn.BossAttacks++%2==1;
                if(pawn.RearAttack)
                {
                    pawn.Aim=RearTarget(pawn,target);
                    pawn.WarningPoint=pawn.Aim.At;
                    pawn.ActiveWindup=rules.bossRearWindup;
                }
                pawn.WarningRadius=pawn.RearAttack?rules.bossRearRadius:pawn.Splash;
                pawn.WarningId=pawn.AttackActionId;
                Emit(pawn.RearAttack?"telegraph_rear":"telegraph",pawn.WarningPoint,pawn,
                    radius:pawn.WarningRadius,origin:pawn.At,actionId:pawn.WarningId,
                    targetId:pawn.Aim?.Id??0,duration:pawn.ActiveWindup);
            }
            Emit("attack_start",pawn.At,pawn,radius:pawn.Kind==16?pawn.WarningRadius:pawn.Splash,
                origin:pawn.WarningPoint,actionId:pawn.AttackActionId,targetId:pawn.Aim?.Id??0,duration:pawn.ActiveWindup);
            pawn.ReadyAt=now+Mathf.Max(pawn.AttackSeconds,pawn.ActiveWindup+Recovery);
            if(pawn.Charging)
                Emit("charge_ready",pawn.At,pawn,origin:target.At,targetId:target.Id);
        }

        CropPawn RearTarget(CropPawn boss,CropPawn front)
        {
            CropPawn result=front;
            float best=float.NegativeInfinity;
            float range=rules.bossRearRange;
            foreach(var candidate in index.Around(boss.At,range))
            {
                if(candidate.Enemy || candidate.Hp<=0 || candidate==front)continue;
                Vector2 delta=candidate.At-boss.At;
                if(delta.x>-.28f || delta.sqrMagnitude>range*range)continue;
                float weight=(candidate.Kind>=6?2.4f:0)+
                    Mathf.Min(3.8f,front.At.x-candidate.At.x)-Mathf.Abs(delta.y)*.38f;
                if(weight<=best)continue;
                best=weight;
                result=candidate;
            }
            return result;
        }

        bool ChargePath(CropPawn pawn,CropPawn target)
        {
            Vector2 offset=target.At-pawn.At;
            float distance=offset.magnitude;
            if(distance<=pawn.Radius+target.Radius+.025f)return false;
            var endpoint=pawn.At+offset/distance*Mathf.Min(.27f,distance-pawn.Radius-target.Radius);
            foreach(var blocker in index.Around(pawn.At,1.32f))
            {
                if(blocker==pawn || blocker==target || blocker.Hp<=0)continue;
                float gap=(blocker.Radius+pawn.Radius)*.88f;
                if((blocker.At-endpoint).sqrMagnitude<gap*gap)return false;
            }
            return true;
        }

        void PlanCharge(CropPawn pawn,float dt)
        {
            var target=pawn.Aim;
            if(target==null || !InReach(pawn,target,.22f) || !ChargePath(pawn,target))return;
            Vector2 delta=target.At-pawn.At;
            float length=Mathf.Max(0,Mathf.Min(.34f-pawn.ChargeTravel,delta.magnitude-pawn.Radius-target.Radius-.035f));
            if(length<=0)return;
            var travel=delta.normalized*Mathf.Min(length,pawn.Speed*1.42f*dt);
            var next=Limit(pawn.At+travel,false);
            pawn.ChargeTravel+=(next-pawn.At).magnitude;
            pawn.Next=next;
        }

        void Strike(CropPawn pawn,float now)
        {
            if(pawn.Kind==16)
            {
                string impact=pawn.RearAttack?"splash_rear":"splash";
                AttackRelease(pawn,pawn.WarningPoint,pawn.Aim?.Id??0,pawn.WarningRadius);
                Emit(impact,pawn.WarningPoint,pawn,radius:pawn.WarningRadius,origin:pawn.At,
                    actionId:pawn.WarningId,targetId:pawn.Aim?.Id??0);
                bool hit=ApplyBossSplash(pawn,now);
                pawn.WarningId=0;
                if(!pawn.AimingAtBase)
                {
                    if(hit)AttackHits++;
                    else AttackMiss(pawn,pawn.WarningPoint);
                    return;
                }
            }
            if(pawn.AimingAtBase)
            {
                if(!CanHitVault(pawn,.14f))
                {
                    if(pawn.Kind==16)AttackMiss(pawn,pawn.WarningPoint);
                    else CancelAttack(pawn);
                    return;
                }
                if(pawn.Kind!=16)AttackRelease(pawn,new Vector2(VaultX,LaneY));
                float before=Hp;
                Hp=Mathf.Max(0,Hp-pawn.Damage);
                BaseHits++;AttackHits++;
                Emit("base",new Vector2(VaultX,LaneY),pawn,Mathf.RoundToInt(before-Hp),origin:pawn.At);
                Emit("attack_hit",new Vector2(VaultX,LaneY),pawn,Mathf.RoundToInt(before-Hp),origin:pawn.At,
                    actionId:pawn.AttackActionId,value:before-Hp);
                return;
            }
            var target=pawn.Aim;
            if(target==null || !InReach(pawn,target,.09f))
            {
                Emit("miss",pawn.At,pawn,actionId:pawn.AttackActionId,targetId:target?.Id??0);
                CancelAttack(pawn);
                return;
            }
            if(pawn.ProjectileSpeed>0)
            {
                var start=pawn.At+new Vector2(pawn.FacingLeft?-.29f:.29f,.31f);
                var direction=(target.At+Vector2.up*.31f-start).normalized;
                var shot=new CropShot{Id=++nextId,ActionId=pawn.AttackActionId,AimId=target.Id,At=start,Owner=pawn,Origin=start,Direction=direction,
                    Remaining=Reach(pawn,target)+(pawn.Kind==8?1.32f:.3f),Damage=pawn.Damage,Piercing=pawn.Kind==8};
                Shots.Add(shot);
                AttackRelease(pawn,start,target.Id);
                Emit("ranged",start,pawn,origin:target.At,actionId:shot.ActionId,targetId:target.Id);
            }
            else if(pawn.Splash>0)
            {
                Vector2 point=target.At;
                AttackRelease(pawn,point,target.Id,pawn.Splash);
                Emit(pawn.Enemy?"shell_splash":"splash",point,pawn,radius:pawn.Splash,origin:pawn.At,
                    actionId:pawn.AttackActionId,targetId:target.Id);
                if(ApplySplash(pawn,point,now))AttackHits++;
                else AttackMiss(pawn,point);
            }
            else
            {
                AttackHits++;
                AttackRelease(pawn,target.At,target.Id);
                bool charged=pawn.Kind==5 && pawn.SpecialReady && pawn.Charging && pawn.ChargeTravel>.045f;
                if(charged)
                {
                    pawn.SpecialReady=false;
                    float ordinary=Mathf.Min(target.Hp,Mathf.Max(1,pawn.Damage-target.Armor));
                    float actual=Damage(target,pawn.Damage*rules.chargeMultiplier,pawn,now,actionId:pawn.AttackActionId);
                    AbilityUses[1]++;AbilityContribution[1]+=Mathf.Max(0,actual-ordinary);
                    Emit("charge",target.At,pawn,Mathf.RoundToInt(actual),origin:pawn.ChargeOrigin,
                        actionId:pawn.AttackActionId,targetId:target.Id);
                }
                else
                {
                    Emit("melee",target.At,pawn,origin:pawn.At,actionId:pawn.AttackActionId,targetId:target.Id);
                    Damage(target,pawn.Damage,pawn,now,actionId:pawn.AttackActionId);
                }
            }
        }

        void AttackRelease(CropPawn pawn,Vector2 at,int targetId=0,float radius=0) =>
            Emit("attack_release",at,pawn,radius:radius,origin:pawn.At,actionId:pawn.AttackActionId,targetId:targetId);

        void CancelAttack(CropPawn pawn) =>
            Emit("attack_cancel",pawn.At,pawn,origin:pawn.WarningPoint,actionId:pawn.AttackActionId,targetId:pawn.Aim?.Id??0);

        void AttackMiss(CropPawn pawn,Vector2 at) =>
            Emit("attack_miss",at,pawn,origin:pawn.At,actionId:pawn.AttackActionId,targetId:pawn.Aim?.Id??0);

        bool ApplyBossSplash(CropPawn boss,float now)
        {
            bool hit=false;
            float damage=boss.RearAttack?rules.bossRearDamage:boss.Damage;
            foreach(var victim in index.Around(boss.WarningPoint,boss.WarningRadius))
            {
                if(victim.Enemy || victim.Hp<=0)continue;
                float distance=(victim.At-boss.WarningPoint).magnitude;
                if(distance>boss.WarningRadius)continue;
                float applied=Damage(victim,damage*Mathf.Lerp(1,.72f,distance/boss.WarningRadius),boss,now,actionId:boss.AttackActionId);
                if(applied<=0)continue;
                hit=true;
                Emit("boss_hit",victim.At,boss,Mathf.RoundToInt(applied),radius:boss.WarningRadius,
                    origin:boss.WarningPoint,actionId:boss.WarningId,targetId:victim.Id,value:applied);
            }
            return hit;
        }

        void CancelWarning(CropPawn boss)
        {
            if(boss.WarningId==0)return;
            Emit("telegraph_cancel",boss.WarningPoint,boss,actionId:boss.WarningId);
            boss.WarningId=0;
        }

        bool ApplySplash(CropPawn source,Vector2 point,float now)
        {
            bool hit=false;
            int targets=0;
            float totalDamage=0;
            foreach(var victim in index.Around(point,source.Splash+.3f))
            {
                if(victim.Enemy==source.Enemy || victim.Hp<=0)continue;
                float radius=source.Splash+victim.Radius*.25f;
                float distance=(victim.At-point).magnitude;
                if(distance>radius)continue;
                float mul=Mathf.Lerp(1,.72f,distance/radius);
                float dealt=Damage(victim,source.Damage*mul,source,now,actionId:source.AttackActionId);
                if(dealt>0){hit=true;targets++;totalDamage+=dealt;}
                if(source.Kind!=11 || victim.Hp<=0 || rules.burnSeconds<=0 || rules.burnDps<=0)continue;
                bool ignite=victim.BurnOwner==null;
                if(ignite)
                {
                    victim.BurnTick=now+1;
                    AbilityUses[3]++;
                }
                victim.BurnOwner=source;
                victim.BurnUntil=now+rules.burnSeconds;
                victim.BurnActionId=source.AttackActionId;
                Emit(ignite?"ignite":"burn_refresh",victim.At,source,origin:source.At,actionId:victim.BurnActionId,
                    targetId:victim.Id,duration:rules.burnSeconds);
            }
            if(!source.Enemy && source.Kind/3==3 && targets>1)
            {
                PepperMultiHits++;
                PepperMultiDamage+=totalDamage;
            }
            return hit;
        }

        void AdvanceBurn(float now)
        {
            foreach(var victim in Pawns)
            {
                var source=victim.BurnOwner;
                if(victim.Hp<=0 || source==null)continue;
                if(victim.BurnTick>victim.BurnUntil+.0001f)
                {
                    if(now>victim.BurnUntil)ClearBurn(victim);
                    continue;
                }
                if(now+.0001f<victim.BurnTick)continue;
                victim.BurnTick+=1;
                float actual=Damage(victim,rules.burnDps,source,now,ignoreArmor:true);
                if(actual<=0)continue;
                AbilityContribution[3]+=actual;
                Emit("burn",victim.At,source,Mathf.RoundToInt(actual),origin:source.At,
                    actionId:victim.BurnActionId,targetId:victim.Id,value:actual);
            }
        }

        void ClearBurn(CropPawn victim)
        {
            if(victim.BurnOwner==null)return;
            var owner=victim.BurnOwner;
            victim.BurnOwner=null;
            Emit("burn_end",victim.At,owner,origin:owner.At,actionId:victim.BurnActionId,targetId:victim.Id);
        }

        static float Intercept(Vector2 at,Vector2 heading,Vector2 center,float radius)
        {
            var delta=center-at;
            float forward=Vector2.Dot(delta,heading);
            float inside=radius*radius-(delta.sqrMagnitude-forward*forward);
            if(inside<0)return float.PositiveInfinity;
            float t=Mathf.Sqrt(inside);
            return forward+t<0?float.PositiveInfinity:Mathf.Max(0,forward-t);
        }

        void AdvanceShots(float dt,float now)
        {
            for(int i=Shots.Count-1;i>=0;i--)
            {
                var shot=Shots[i];
                float step=Mathf.Min(shot.Owner.ProjectileSpeed*dt,shot.Remaining);
                CropPawn target=null;
                float distance=step+.0001f;
                foreach(var victim in index.Around(shot.At,step+1.35f))
                {
                    if(victim.Enemy==shot.Owner.Enemy || victim==shot.FirstHit || victim.Hp<=0)continue;
                    float hit=Intercept(shot.At,shot.Direction,victim.At+Vector2.up*.31f,victim.Radius+.065f);
                    if(hit>=distance)continue;
                    target=victim;distance=hit;
                }
                if(target!=null)
                {
                    shot.At+=shot.Direction*distance;
                    shot.Remaining-=distance;
                    if(shot.FirstHit==null)AttackHits++;
                    var key=shot.FirstHit==null?"impact":"pierce";
                    float applied=Damage(target,shot.Damage,shot.Owner,now,actionId:shot.ActionId,attackOrigin:shot.Origin);
                    if(key=="pierce"){AbilityUses[2]++;AbilityContribution[2]+=applied;}
                    Emit(key,shot.At,shot.Owner,Mathf.RoundToInt(applied),origin:shot.Origin,actionId:shot.ActionId,targetId:target.Id);
                    if(shot.Piercing && shot.FirstHit==null && shot.Remaining>.05f)
                    {
                        shot.FirstHit=target;
                        shot.Damage*=rules.pierceMultiplier;
                        continue;
                    }
                    Shots.RemoveAt(i);
                }
                else
                {
                    shot.At+=shot.Direction*step;
                    shot.Remaining-=step;
                    if(shot.Remaining<=.001f)
                    {
                        if(shot.FirstHit==null)Emit("attack_miss",shot.At,shot.Owner,origin:shot.Origin,
                            actionId:shot.ActionId,targetId:shot.AimId);
                        Shots.RemoveAt(i);
                    }
                }
            }
        }

        float Damage(CropPawn victim,float nominal,CropPawn source,float now,bool ignoreArmor=false,
                     int actionId=0,Vector2? attackOrigin=null)
        {
            if(victim.Hp<=0 || nominal<=0)return 0;
            if(FirstContact<0)FirstContact=Time;
            float net=ignoreArmor?nominal:Mathf.Max(1,nominal-victim.Armor);
            float beforeShield=Mathf.Min(victim.Hp,net);
            if(victim.Kind==2 && victim.SpecialReady)
            {
                victim.SpecialReady=false;
                net*=rules.shieldMultiplier;
                float blocked=beforeShield-Mathf.Min(net,victim.Hp);
                AbilityUses[0]++;AbilityContribution[0]+=blocked;
                Emit("shield",victim.At,victim,Mathf.RoundToInt(blocked),origin:source.At,targetId:source.Id);
            }
            float damage=Mathf.Min(victim.Hp,net);
            if(wardId!=0 && !victim.Enemy && source.Enemy &&
               (victim.At-WardCenter).sqrMagnitude<=rules.wardRadius*rules.wardRadius)
            {
                float reduced=Mathf.Min(victim.Hp,net*(1-rules.wardReduction));
                float prevented=damage-reduced;
                damage=reduced;
                if(prevented>0)
                {
                    WardPrevented+=prevented;
                    cue?.Invoke(new BattleCue("ward_block",victim.At,victim.Kind,
                        Mathf.RoundToInt(prevented),victim.Id,rules.wardRadius,WardCenter,wardId,victim.Id,
                        value:prevented,relatedActionId:source.WarningId));
                }
            }
            victim.Hp=Mathf.Max(0,victim.Hp-damage);
            victim.HitAt=now;
            if(!source.Enemy)
            {
                int crop=source.Kind/3;
                DamageDealt[crop]+=damage;
                if(!source.InflictedDamage)
                {
                    source.InflictedDamage=true;
                    EngagedCrops[crop]++;
                    CropEngagementDelays[crop]+=now-source.SpawnAt;
                }
                if(crop==1 && victim.Kind==13)CarrotRaiderDamage+=damage;
            }
            if(!victim.Enemy)DamageTaken[victim.Kind/3]+=damage;
            if(actionId>0)Emit("attack_hit",victim.At,source,Mathf.RoundToInt(damage),origin:attackOrigin??source.At,
                actionId:actionId,targetId:victim.Id,value:damage);
            Emit("hit",victim.At,victim,Mathf.RoundToInt(damage),origin:source.At);
            if(victim.Hp>0)return damage;
            if(victim.Pending)CancelAttack(victim);
            victim.Pending=false;
            ClearBurn(victim);
            victim.DeathAt=now;
            victim.State="death";
            victim.Pose=0;
            ReleaseSlot(victim);
            CancelWarning(victim);
            ReleaseStandby(victim);
            if(victim.Slots!=null)
                for(int i=0;i<victim.Slots.Length;i++)victim.Slots[i]=null;
            Emit("death",victim.At,victim);
            if(victim.Enemy)
            {
                if(!source.Enemy)
                {
                    CropKills[source.Kind/3]++;
                    if(source.Kind/3==1 && victim.Kind==13)CarrotRaiderKills++;
                }
                Kills++;
                AliveEnemies--;
                outstanding[victim.Wave]--;
                Emit("reward",victim.At,victim,victim.Reward);
            }
            else
            {
                AliveAllies--;
                CropDeaths[victim.Kind/3]++;
                CropDeathLifetimes[victim.Kind/3]+=now-victim.SpawnAt;
            }
            return damage;
        }

        void Separate(float dt,float now)
        {
            // Two bounded local corrections avoid deep intersections without snapping actors apart.
            for(int pass=0;pass<2;pass++)
            {
                index.Fill(Pawns,true);
                foreach(var pawn in Pawns)pawn.Nudge=Vector2.zero;
                foreach(var a in Pawns)
                {
                    if(a.Hp<=0)continue;
                    foreach(var b in index.Around(a.Next,a.Radius+1.1f))
                    {
                        if(b.Id<=a.Id || b.Hp<=0)continue;
                        float space=a.Radius+b.Radius+(a.Enemy==b.Enemy?.075f:.022f);
                        var delta=a.Next-b.Next;
                        if(delta.sqrMagnitude>=space*space)continue;
                        float distance=delta.magnitude;
                        var direction=distance>.001f?delta/distance:new Vector2(.34f,(a.Id%2==0?1:-1)*.94f);
                        var push=direction*(space-distance)*.48f;
                        if(now-a.SpawnAt>=SpawnDuration)a.Nudge+=push;
                        if(now-b.SpawnAt>=SpawnDuration)b.Nudge-=push;
                    }
                }
                foreach(var pawn in Pawns)
                {
                    if(pawn.Hp<=0)continue;
                    pawn.Next=Limit(pawn.Next+Vector2.ClampMagnitude(pawn.Nudge,dt*1.75f),pawn.Enemy);
                }
            }
            float front=FriendlyX;
            foreach(var pawn in Pawns)
            {
                if(pawn.Hp<=0)continue;
                Vector2 actual=pawn.Next-pawn.At;
                bool moving=actual.sqrMagnitude>.00005f && pawn.Intent.sqrMagnitude>.00005f &&
                    Vector2.Dot(actual,pawn.Intent)>0;
                UpdateFacing(pawn,actual,moving,now,dt);
                pawn.At=pawn.Next;
                if(!pawn.Enemy)front=Mathf.Max(front,pawn.At.x);
                if(moving)pawn.WalkTime+=dt;
                ChoosePose(pawn,now,moving);
            }
            FrontX=front;
            SettleDead(now);
        }

        static void UpdateFacing(CropPawn pawn,Vector2 actual,bool moving,float now,float dt)
        {
            bool left=actual.x<0;
            if(!moving || now-pawn.AttackAt<pawn.ActiveWindup+Recovery ||
               Mathf.Abs(actual.x)<.30f*dt || actual.x*pawn.Intent.x<=0 || left==pawn.FacingLeft)
            {
                pawn.TurnTime=0;
                return;
            }
            pawn.TurnTime+=dt;
            if(pawn.TurnTime<.10f)return;
            pawn.FacingLeft=left;
            pawn.TurnTime=0;
        }

        static void ChoosePose(CropPawn pawn,float now,bool moving)
        {
            float age=now-pawn.SpawnAt;
            float attack=now-pawn.AttackAt;
            float hit=now-pawn.HitAt;
            if(age<SpawnDuration)
            {
                pawn.State="spawn";
                pawn.Pose=Mathf.Clamp((int)(age/SpawnDuration*4),0,3);
            }
            else if(attack<pawn.ActiveWindup+Recovery)
            {
                pawn.State="attack";
                float sinceImpact=attack-pawn.ActiveWindup;
                pawn.Pose=sinceImpact<0?(attack<pawn.ActiveWindup*.49f?0:1):
                    sinceImpact<.086f?2:sinceImpact<.17f?3:4;
            }
            else if(hit<.12f)
            {
                pawn.State="hit";
                pawn.Pose=hit<.065f?0:1;
            }
            else
            {
                pawn.State=moving?"move":"idle";
                pawn.Pose=moving?Mathf.FloorToInt(pawn.WalkTime*(pawn.Speed>2.05f?13:9))%4:0;
            }
        }

        void SettleDead(float now)
        {
            for(int i=Pawns.Count-1;i>=0;i--)
            {
                var pawn=Pawns[i];
                if(pawn.Hp>0)continue;
                float age=now-pawn.DeathAt;
                if(age>=DeathDuration)Pawns.RemoveAt(i);
                else pawn.Pose=Mathf.Clamp((int)(age/DeathDuration*4),0,3);
            }
        }

        // Result freezes gameplay. Only already-dead sprites may finish their brief fade.
        public void SettleVisuals(float dt)
        {
            if(!Won && !Lost)return;
            deathTail+=dt;
            SettleDead((float)Time+deathTail);
        }

        void Resolve(bool won)
        {
            Won=won;
            Lost=!won;
            foreach(var shot in Shots)
                if(shot.FirstHit==null)Emit("attack_cancel",shot.At,shot.Owner,origin:shot.Origin,
                    actionId:shot.ActionId,targetId:shot.AimId);
            Shots.Clear();
            foreach(var pawn in Pawns)
            {
                if(pawn.Pending)CancelAttack(pawn);
                ClearBurn(pawn);
                CancelWarning(pawn);
            }
            StopWard();
            wardCooldownUntil=0;
            cue?.Invoke(new BattleCue(won?"victory":"defeat",new Vector2(VaultX,LaneY),amount:Kills));
        }

        void Emit(string key,Vector2 at,CropPawn pawn,int amount=0,float radius=0,Vector2? origin=null,
                  int actionId=0,int targetId=0,float duration=0,float value=0) =>
            cue?.Invoke(new BattleCue(key,at,pawn.Kind,amount,pawn.Id,radius,origin,actionId,targetId,duration,value));
    }
}
