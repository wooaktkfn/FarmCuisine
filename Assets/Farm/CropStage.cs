using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using UnityEngine;

namespace FarmCuisine
{
    public sealed partial class CropStage : MapStage
    {
        public enum Phase { Preparation, Battle, Result }
        static readonly Vector2 HomeAt=new(4.35f,.75f);
        static readonly Vector2 Depot=new(CropCombat.VaultX,CropCombat.LaneY), Rally=new(CropCombat.FriendlyX,CropCombat.LaneY);
        static readonly Color32[] CropColors={new(220,165,82,255),new(237,133,68,255),new(239,205,106,255),new(212,87,72,255)};
        static readonly string[] Tiers={"씨앗","새싹","성체"};
        public CropCombat Combat {get;private set;}
        public CropPlots Plots {get;private set;}
        public CropRules Rules {get;private set;}
        public Phase State {get;private set;}
        public bool Paused {get;private set;}
        public bool WardTargeting {get;private set;}
        public bool CanTargetWard=>WardUnavailableReason==null;
        public string WardUnavailableReason=>
            State!=Phase.Battle?"전투 중 사용":
            Paused?"일시정지":
            Overview?"지도 보기":
            replacementBed>=0?"교체 중":
            Combat.WardCooldownRemaining>0 || Combat.WardRemaining>0?"재사용 대기":
            Plots.Leaf<Rules.wardCost?"잎새 부족":null;
        public int MatchNumber {get;private set;}
        public CropAudio Audio {get;private set;}
        protected override Vector2 HomePosition=>HomeAt;
        protected override bool ModalInput=>Paused || State==Phase.Result;
        protected override bool ShowWorldTargetHover=>!WardTargeting;
        protected override bool ModalControl(string id)=>id=="resume" || id=="retry" || id=="resultDetails" || id.StartsWith("vol",StringComparison.Ordinal);
        readonly SpriteRenderer[] bedViews=new SpriteRenderer[8];
        readonly bool[] capWaiting=new bool[8];
        readonly float[] bedFx=new float[8], bedHarvest=new float[8];
        readonly double[] lastGrow=new double[8];
        readonly Dictionary<int,(SpriteRenderer body,SpriteRenderer shadow)> visuals=new();
        readonly Dictionary<int,SpriteRenderer> shots=new();
        readonly HashSet<int> seen=new();
        readonly List<int> stale=new();
        readonly List<(Vector2 at,string text,float expires,Color shade)> floating=new();
        readonly int[,] produced=new int[4,3];
        CropSprites sprites;
        CropEffects effects;
        CropTelemetry telemetry;
        TextAsset rulesSource;
        string observedRulesSha;
        Func<string> deploymentBlockReason;
        SpriteRenderer warehouse;
        float accumulator, depotFlash, presentationTime;
        bool restartConfirm,shake=true;
        int pendingLeaves,stressLaunched,stressPeak;
        float leafAt;
        Vector2 leafPosition;
        double capReport;
        int seedMode=-1;
        Sprite shotSprite;

        static Vector2 Bed(int i)=>new(-12+(i%4)*3,8-(i/4)*3);
        int Picked=>Selected!=null && Selected.StartsWith("bed",StringComparison.Ordinal)?Selected[3]-'0':-1;
        public int SelectedCell=>Picked;
        internal void ObservePolicyDecision(int cell,int order)=>telemetry?.Decision(cell,order);

        void Awake()
        {
            Initialize("Integrated",HomeAt);
            sceneCamera.gameObject.AddComponent<AudioListener>();
            Audio=gameObject.AddComponent<CropAudio>();
            sprites=new CropSprites();
            effects=new CropEffects(CreateView);
            shotSprite=Sprite.Create(Texture2D.whiteTexture,new Rect(0,0,1,1),new(.5f,.5f),16);
            rulesSource=Resources.Load<TextAsset>("Crop07/Rules");
            Rules=JsonUtility.FromJson<CropRules>(rulesSource.text);
            int diagnostic=CropCapture.DiagnosticCount;
            if(diagnostic>0)
            {
                Rules.waves=new[]{new CropWave{at=8,name="스트레스 진단",groups=new[]{
                    new CropGroup{enemy=0,count=diagnostic,offset=0,interval=.05f}
                }}};
                Debug.Log($"STRESS_DIAGNOSTIC allies={diagnostic} enemies={diagnostic} not_normal_play=true");
            }
            Plots=new CropPlots(Rules);
            Combat=new CropCombat(Rules,OnCue);
            warehouse=Prop("Vault",Depot);
            Prop("Crate",Depot+new Vector2(.98f,-.48f),1);
            Prop("Fence",new(-13,10.0f));
            Prop("Fence",new(-11.6f,10.0f));
            Prop("Fence",new(-3.1f,10.0f));
            Prop("Apple",new(-17.75f,6.9f));
            Prop("Birch",new(-17.75f,-5.4f));
            Prop("Rock",new(10,-7.2f));
            Prop("Birch",new(22.8f,6.7f));
            Prop("Flowers",new(17,5.4f));
            Prop("Apple",new(28.1f,4.9f));
            Prop("Flowers",new(-2.8f,10.1f));
            for(int i=0;i<8;i++)
            {
                var center=Bed(i);
                Pick("bed"+i,center,new(3,3));
                bedViews[i]=CreateView("Crop plot "+(i+1));
                bedViews[i].transform.position=CozyArt.Snap(center);
                bedViews[i].sortingOrder=CozyArt.Order(center.y);
            }
            Prepare();
            Debug.Log($"CROP_MAP scene={gameObject.scene.name} id={gameObject.scene.handle} native=960x540 ppu=16 view={ViewWidth} plots=8 rally={Rally} enemyX={CropCombat.HostileX}");
        }

        void Prepare()
        {
            CancelWardTargeting("reset");
            Combat.StopWard();
            EndTelemetry("RESTART");
            ClearCombatVisuals();
            ResetManagement();
            pendingLeaves=0;leafAt=0;stressLaunched=0;stressPeak=0;
            Plots.Reset();
            Combat.Reset();
            State=Phase.Preparation;Paused=false;restartConfirm=false;seedMode=-1;accumulator=0;depotFlash=0;capReport=0;
            Audio.StopEffects();Audio.SetTension(0);
            SetSelection(null);
            Array.Clear(produced,0,produced.Length);
            Array.Clear(capWaiting,0,capWaiting.Length);
            Array.Clear(bedFx,0,bedFx.Length);
            Array.Clear(bedHarvest,0,bedHarvest.Length);
            Array.Fill(lastGrow,-100);
            notice="전투를 시작하면 잎새로 밭에 작물을 심을 수 있습니다.";
            Debug.Log($"PREP scene={gameObject.scene.handle} next={MatchNumber+1} leaf={Plots.Leaf} plots=8_empty hp={Combat.Hp:F0} units={Combat.AliveAllies} shots={Combat.Shots.Count} t={Combat.Time:F2}");
        }

        void StartBattle()
        {
            if(State!=Phase.Preparation)return;
            MatchNumber++;
            Plots.Start();
            State=Phase.Battle;
            var args=Environment.GetCommandLineArgs();
            if(telemetry==null && (Array.IndexOf(args,"-cropTelemetry")>=0 ||
                CropCapture.Active && Array.IndexOf(args,"-cropRealtime")<0))
            {
                using var hash=SHA256.Create();
                observedRulesSha=BitConverter.ToString(hash.ComputeHash(rulesSource.bytes)).Replace("-","").ToLowerInvariant();
                telemetry=new CropTelemetry(Rules,Plots,Combat,line=>Debug.Log(line));
                deploymentBlockReason=()=>telemetry.DeploymentBlockReason;
            }
            telemetry?.Start(MatchNumber,observedRulesSha,CropCapture.DiagnosticCount>0);
            notice="빈 밭을 선택한 뒤 작물을 심으세요. 첫 침입은 오른쪽에서 옵니다.";
            Audio.Play("start");
            effects.Ring(Rally,.9f,new(235,199,111,255),.58f);
            Debug.Log($"START match={MatchNumber} scene={gameObject.scene.handle} leaf={Plots.Leaf} hp={Combat.Hp:F0} t={Combat.Time:F2}");
        }

        void Pause()
        {
            if(State!=Phase.Battle)return;
            CancelWardTargeting("pause");
            Paused=!Paused;restartConfirm=false;Audio.Play("ui");
            telemetry?.Pause(Paused);
            Debug.Log($"PAUSE {Paused} t={Combat.Time:F2} leaf={Plots.Leaf}");
        }

        protected override bool CancelMode()
        {
            if(CancelWardTargeting("cancel"))
            {
                notice="긴급 방호 조준을 취소했습니다.";
                return true;
            }
            if(CancelManagement())return true;
            if(restartConfirm){restartConfirm=false;return true;}
            if(Paused){Pause();return true;}
            if(seedMode<0)return false;
            seedMode=-1;notice="연속 파종을 취소했습니다.";return true;
        }
        protected override void ExitRequested(){ if(State==Phase.Battle)Pause(); }
        protected override void SelectionChanged(string id)
        {
            ManagementSelectionChanged(id);
            if(id!=null)Audio.Play("select");
        }
        protected override void WorldClicked(string id)
        {
            if(State!=Phase.Battle || Paused || seedMode<0 || Picked<0)return;
            if(Plots.Cells[Picked].Kind<0)Plant(Picked,seedMode);
        }

        protected override bool TargetWorld(Vector2 at)
        {
            if(!WardTargeting)return false;
            TryPlaceWard(at);
            return true;
        }

        protected override void NavigationChanged()
        {
            CancelWardTargeting("camera");
            CancelManagement();
            seedMode=-1;
        }

        protected override void Shortcut(KeyCode key)
        {
            if(key==KeyCode.P){Pause();return;}
            if(key==KeyCode.F){ToggleWardTargeting();return;}
            if(State!=Phase.Battle || Paused)return;
            if(WardTargeting)return;
            if(ManagementShortcut(key))return;
            if(key>=KeyCode.Alpha1 && key<=KeyCode.Alpha4)Choose((int)key-(int)KeyCode.Alpha1);
            if((key==KeyCode.E || key==KeyCode.Space) && Picked>=0)Grow(Picked);
        }

        void Choose(int kind)
        {
            if(State!=Phase.Battle || Paused)return;
            CancelWardTargeting("sow");
            int i=Picked;
            if(i>=0 && !Plots.IsAvailable(i)){Reject(LockedReason(i));return;}
            seedMode=kind;
            notice=Rules.crops[kind].name+" 연속 파종 · 빈 밭을 클릭하세요.";
            if(i>=0 && Plots.Cells[i].Kind<0)Plant(i,kind);
            else Audio.Play("ui");
        }

        void ToggleWardTargeting()
        {
            if(WardTargeting){CancelMode();return;}
            if(!CanTargetWard){WardRejected(WardUnavailableReason);return;}
            seedMode=-1;
            WardTargeting=true;
            Audio.Play("ui");
            Debug.Log($"WARD_TARGETING active=True reason=aim leaf={Plots.Leaf} t={Combat.Time:F2}");
        }

        bool CancelWardTargeting(string reason)
        {
            if(!WardTargeting)return false;
            WardTargeting=false;
            Debug.Log($"WARD_TARGETING active=False reason={reason} leaf={Plots.Leaf} t={Combat.Time:F2}");
            return true;
        }

        void WardRejected(string reason)
        {
            Reject(reason);
            Debug.Log($"WARD_REJECT reason={reason} leaf={Plots.Leaf} cooldown={Combat.WardCooldownRemaining:F3} t={Combat.Time:F2}");
        }

        public bool TryPlaceWard(Vector2 at)
        {
            if(!WardTargeting)return false;
            if(!CanTargetWard){WardRejected(WardUnavailableReason);return false;}
            if(!Combat.IsWardPosition(at)){WardRejected("전투로 안쪽을 선택하세요.");return false;}
            if(!Combat.TryPlaceWard(at,Plots))return false;
            CancelWardTargeting("cast");
            notice="긴급 방호 발동";
            return true;
        }

        void Reject(string label)
        {
            notice=label;Audio.Play("reject");
            Debug.Log($"REJECT {label} t={Combat.Time:F2} leaf={Plots.Leaf}");
        }
        void Plant(int i,int kind)
        {
            if(!Plots.IsAvailable(i)){Reject(LockedReason(i));return;}
            if(!Plots.Plant(i,kind))
            {
                Reject(Plots.Cells[i].Kind>=0?"이미 작물이 있는 밭입니다.":"잎새가 부족합니다.");
                return;
            }
            bedFx[i]=.33f;
            notice=Rules.crops[kind].name+" 씨앗을 심었습니다.";
            Audio.Play("plant");
            effects.Spray(Bed(i),new(154,107,77,255),10,.36f,2.4f);
            Debug.Log($"PLANT match={MatchNumber} slot={i} crop={kind} tier=1 cost={Rules.crops[kind].cost[0]} leaf={Plots.Leaf} t={Combat.Time:F2}");
        }
        void Grow(int i)
        {
            CancelWardTargeting("grow");
            seedMode=-1;
            if(!Plots.IsAvailable(i)){Reject(LockedReason(i));return;}
            var cell=Plots.Cells[i];
            if(Combat.Time-lastGrow[i]<.28){Reject("성장 동작이 끝난 뒤 다시 시도하세요.");return;}
            double progress=cell.Progress;
            if(!Plots.Grow(i))
            {
                Reject(cell.Kind<0?"먼저 씨앗을 심으세요.":cell.Tier>=2?"이미 성체입니다.":"잎새가 부족합니다.");
                return;
            }
            lastGrow[i]=Combat.Time;
            bedFx[i]=.48f;
            var kind=Rules.crops[cell.Kind];
            notice=kind.name+" "+Tiers[cell.Tier]+" 성장 완료";
            Audio.Play(cell.Tier==1?"grow2":"grow3");
            effects.Spray(Bed(i),cell.Tier==1?new(157,192,89,255):CropColors[cell.Kind],cell.Tier==1?14:23,.46f,2.5f);
            Debug.Log($"GROW match={MatchNumber} slot={i} crop={cell.Kind} tier={cell.Tier+1} cost={kind.cost[cell.Tier]} leaf={Plots.Leaf} progress={progress:F5}->{cell.Progress:F5} t={Combat.Time:F2}");
        }

        bool Deploy(int slot,int crop,int tier)
        {
            if(!Combat.Deploy(crop,tier))
            {
                capWaiting[slot]=true;
                if(Combat.Time>=capReport)
                {
                    Debug.Log($"CAP_WAIT slot={slot} allies={Combat.AliveAllies} t={Combat.Time:F2}");capReport=Combat.Time+5;
                }
                return false;
            }
            if(capWaiting[slot]){Debug.Log($"CAP_RESUME slot={slot} allies={Combat.AliveAllies} t={Combat.Time:F2}");capWaiting[slot]=false;}
            produced[crop,tier]++;
            bedHarvest[slot]=.36f;
            Audio.Play("harvest");
            effects.Spray(Bed(slot),CropColors[crop],5,.30f,1.35f);
            effects.Spray(Rally,CropColors[crop],7,.39f,2.2f);
            Float(Bed(slot)+Vector2.up*.65f,"출격",Cream,.65f);
            Debug.Log($"PRODUCE match={MatchNumber} slot={slot} crop={crop} tier={tier+1} hp={Rules.crops[crop].stages[tier].hp} t={Combat.Time:F2} allies={Combat.AliveAllies}");
            return true;
        }

        void Float(Vector2 at,string text,Color shade,float length)
        {
            if(floating.Count>=26)floating.RemoveAt(0);
            floating.Add((at,text,presentationTime+length,shade));
        }

        void OnCue(BattleCue cue)
        {
            effects.Actors=Combat.AliveAllies+Combat.AliveEnemies;
            var at=cue.At;
            switch(cue.Key)
            {
                case "reward":
                    Plots.Reward(cue.Amount);
                    if(pendingLeaves==0){leafPosition=at;leafAt=presentationTime+.14f;}
                    pendingLeaves+=cue.Amount;
                    break;
                case "shield": case "charge": case "pierce": case "burn": case "impact":
                    effects.Ability(cue.Key,at,cue.Origin,cue.Radius);break;
                case "melee": effects.Spray(at+Vector2.up*.42f,new(246,228,173,255),4,.17f,2.05f);break;
                case "splash":
                    effects.ClearWarning(cue.ActionId);
                    effects.Ring(at,Mathf.Max(.78f,cue.Radius),new(246,135,72,255),.28f);
                    effects.Spray(at,new(188,75,68,255),12,.34f,2.35f);break;
                case "splash_rear":
                    effects.ClearWarning(cue.ActionId);
                    effects.Ring(at,cue.Radius,new(218,135,213,255),.25f,true);
                    effects.Spray(at,new(172,104,195,255),12,.36f,1.8f);break;
                case "shell_splash":
                    effects.Ring(at,cue.Radius,new(186,139,81,235),.31f);
                    effects.Spray(at,new(143,106,77,255),8,.29f,1.75f);break;
                case "telegraph": case "telegraph_rear":
                    effects.BossWarning(cue);
                    break;
                case "telegraph_cancel":
                    effects.ClearWarning(cue.ActionId);break;
                case "ward_start":
                    effects.WardArea(cue);break;
                case "ward_block":
                    effects.Ability("ward_block",at,cue.Origin);break;
                case "ward_end":
                    effects.ClearWarning(cue.ActionId);break;
                case "hit": effects.Ability("hit",at,cue.Origin);break;
                case "charge_ready": effects.Spray(at,new(237,133,68,255),3,.18f,1.35f);break;
                case "death":
                    effects.Spray(at,cue.Kind<12?CropColors[Mathf.Clamp(cue.Kind/3,0,3)]:new(171,104,117,255),7,.34f,2.1f);break;
                case "base":
                    depotFlash=.29f;effects.Spray(Depot,new(217,137,82,255),14,.44f,2.45f);
                    Float(Depot+Vector2.up,"-"+cue.Amount+" HP",new Color32(255,173,148,255),.8f);break;
                case "enemy": effects.Spray(at,new(171,114,98,255),5,.36f,1.5f);break;
                case "wave":
                    notice=$"제 {Combat.Wave} 공세 · 오른쪽에서 {Rules.waves[Mathf.Clamp(Combat.Wave-1,0,5)].name}";
                    Float(new Vector2(23,-.60f),"← 침입",Cream,1.3f);
                    Audio.SetTension(Combat.Wave/6f);
                    UnlockPlots(Combat.Wave);break;
            }
            telemetry?.Cue(cue);
            string sound=cue.Key switch{
                "hit" when cue.Kind==14 || cue.Kind==16=>"shell",
                "telegraph"=>"boss","telegraph_rear"=>"wave","splash_rear" or "shell_splash"=>"shell",
                "enemy" or "wave_end" or "reward" or "ignite" or "charge_ready" or "spawn_wait" or "telegraph_cancel" or "boss_hit"=>null,
                "ward_block" or "ward_end"=>null,
                "miss"=>"whiff",_=>cue.Key
            };
            if(sound!=null)Audio.Play(sound,at);
            if(CropCapture.Active && (cue.Key!="hit" || cue.UnitId%5==0))
                Debug.Log($"CUE match={MatchNumber} key={cue.Key} id={cue.UnitId} kind={cue.Kind} amount={cue.Amount} x={at.x:F2} y={at.y:F2} leaf={Plots.Leaf} wave={Combat.Wave} t={Combat.Time:F2} action_id={cue.ActionId} value={cue.Value:F4} related_action_id={cue.RelatedActionId}");
        }

        void Resolve()
        {
            CancelWardTargeting("result");
            Plots.Finish();
            State=Phase.Result;seedMode=-1;SetSelection(null);
            telemetry?.End(Combat.Won?"WIN":"LOSS");
            notice=Combat.Won?"저장고를 지켰습니다.":"저장고가 무너졌습니다.";
            Debug.Log($"RESULT match={MatchNumber} win={Combat.Won} scene={gameObject.scene.handle} t={Combat.Time:F2} hp={Combat.Hp:F1} kills={Combat.Kills} earned={Plots.Earned} spent={Plots.Spent} refunded={Plots.Refunded} leaf={Plots.Leaf} peak={Combat.PeakAllies} mean={Combat.MeanAllies:F2} contact={Combat.FirstContact:F2}");
            LogManagementResult();
            Debug.Log($"WARD_RESULT match={MatchNumber} used={Combat.WardUses} prevented={Combat.WardPrevented:F4}");
            if(CropCapture.DiagnosticCount>0)Debug.Log($"STRESS_RESULT simultaneous={stressPeak} deployed={stressLaunched} allies={Combat.AliveAllies} enemies={Combat.AliveEnemies}");
            for(int k=0;k<4;k++)Debug.Log($"PRODUCTION_TOTAL crop={k} seed={produced[k,0]} sprout={produced[k,1]} mature={produced[k,2]}");
        }

        void Update()
        {
            PollControls();
            float dt=Mathf.Min(Time.deltaTime,.25f);
            if(State==Phase.Battle && !Paused)
            {
                accumulator+=dt;
                const float tick=1f/60;
                while(accumulator>=tick && State==Phase.Battle)
                {
                    accumulator-=tick;
                    if(stressLaunched<CropCapture.DiagnosticCount && Combat.Deploy(stressLaunched%4,2))stressLaunched++;
                    Combat.Tick(tick);
                    if(CropCapture.DiagnosticCount>0)stressPeak=Math.Max(stressPeak,Combat.AliveAllies+Combat.AliveEnemies);
                    if(Combat.Won || Combat.Lost)Resolve();
                    else
                    {
                        Plots.Tick(tick,Deploy,deploymentBlockReason);
                        telemetry?.Sample();
                    }
                }
            }
            if(!Paused)
            {
                presentationTime+=dt;
                effects.Update(dt);
                if(pendingLeaves>0 && leafAt<=presentationTime)
                {
                    Float(leafPosition+Vector2.up*.55f,"+"+pendingLeaves+" 잎",new Color32(255,231,128,255),.75f);
                    effects.Spray(leafPosition,new(247,209,96,255),4,.28f,1.3f);
                    Audio.Play("reward",leafPosition);
                    pendingLeaves=0;
                }
                depotFlash=Mathf.Max(0,depotFlash-dt);
                warehouse.color=depotFlash>0?new Color(1,.68f,.60f):Color.white;
                warehouse.transform.position=CozyArt.Snap(Depot+(shake && depotFlash>0?new Vector2(Mathf.Sin(depotFlash*68)*.10f,0):Vector2.zero));
                for(int i=0;i<8;i++)
                {
                    bedFx[i]=Mathf.Max(0,bedFx[i]-dt);
                    bedHarvest[i]=Mathf.Max(0,bedHarvest[i]-dt);
                    var cell=Plots.Cells[i];
                    int pose=bedFx[i]<=0?0:Mathf.Clamp(3-Mathf.FloorToInt(bedFx[i]*8),1,3);
                    bedViews[i].sprite=cell.Kind<0?null:sprites.Plant(cell.Kind,cell.Tier,pose);
                    bedViews[i].transform.position=CozyArt.Snap(Bed(i)+Vector2.up*Mathf.Sin(bedHarvest[i]*8)*.20f);
                }
                if(State==Phase.Result)Combat.SettleVisuals(dt);
                PresentCombat();
            }
        }

        void EndTelemetry(string outcome)
        {
            if(telemetry==null || State!=Phase.Battle)return;
            Plots.Finish(outcome);
            telemetry.End(outcome);
        }

        void OnDestroy()=>EndTelemetry("CAPTURE_STOPPED");

        void PresentCombat()
        {
            seen.Clear();
            foreach(var pawn in Combat.Pawns)
            {
                seen.Add(pawn.Id);
                if(!visuals.TryGetValue(pawn.Id,out var views))
                {
                    var body=CreateView("Unit "+pawn.Id);
                    var shadow=GroundShadow(pawn.At,pawn.Radius*2.25f,.62f);
                    visuals.Add(pawn.Id,views=(body,shadow));
                }
                views.body.sprite=sprites.Unit(pawn.Kind,pawn.State,pawn.Pose,pawn.Kind<12 && pawn.Kind%3==2 && pawn.State=="attack");
                views.body.transform.position=CozyArt.Snap(pawn.At);
                views.body.sortingOrder=CozyArt.Order(pawn.At.y)+50;
                views.body.flipX=pawn.Enemy?!pawn.FacingLeft:pawn.FacingLeft;
                views.body.color=pawn.State=="hit"?new Color(1,.79f,.73f):
                    pawn.Kind==14 && pawn.Splash>0?new Color(1,.84f,.67f):Color.white;
                views.shadow.transform.position=CozyArt.Snap(pawn.At+new Vector2(.06f,-.08f));
                views.shadow.enabled=pawn.State!="death";
            }
            stale.Clear();
            foreach(var item in visuals)if(!seen.Contains(item.Key))stale.Add(item.Key);
            foreach(int id in stale){Destroy(visuals[id].body.gameObject);Destroy(visuals[id].shadow.gameObject);visuals.Remove(id);}
            seen.Clear();
            foreach(var ball in Combat.Shots)
            {
                seen.Add(ball.Id);
                if(!shots.TryGetValue(ball.Id,out var picture))
                {
                    picture=CreateView("Wheat kernel "+ball.Id);picture.sprite=shotSprite;
                    picture.color=new Color32(255,219,111,255);picture.sortingOrder=230;
                    picture.transform.localScale=new Vector3(5,3,1);shots.Add(ball.Id,picture);
                }
                picture.transform.position=CozyArt.Snap(ball.At);
            }
            stale.Clear();
            foreach(var item in shots)if(!seen.Contains(item.Key))stale.Add(item.Key);
            foreach(int id in stale){Destroy(shots[id].gameObject);shots.Remove(id);}
        }

        void ClearCombatVisuals()
        {
            foreach(var v in visuals.Values){Destroy(v.body.gameObject);Destroy(v.shadow.gameObject);}
            foreach(var v in shots.Values)Destroy(v.gameObject);
            visuals.Clear();shots.Clear();floating.Clear();effects.Clear();
        }
    }
}
