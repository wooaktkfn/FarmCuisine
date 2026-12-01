using UnityEngine;

namespace FarmCuisine
{
    public sealed partial class CropStage
    {
        static readonly Color32 Soil=new(111,84,55,255), Moss=new(72,123,70,255), Alert=new(147,65,49,255),
            Parchment=new(232,215,174,255), Divider=new(180,151,102,255), Quiet=new(95,95,68,255);
        static readonly string[] Roles={"방패","돌격","원거리","범위"};
        static readonly string[] Rank={"I","II","III"};
        const int DockY=435;
        const int CommandY=478;
        bool forecastOpen, inspectOpen;
        int inspectPlot=-1, earnedSeen, spentSeen, refundedSeen, leafChange;
        float leafChangeUntil;
        string leafChangeCause;
        static Texture2D leafIcon, shieldIcon, armyIcon, lockIcon, flagIcon;

        void OnGUI()
        {
            if(Plots==null || Event.current.type!=EventType.Repaint)return;
            BeginUi();
            if(CropCapture.Gallery){DrawGallery();EndUi();return;}
            ReadLeafChanges();
            if(ModalInput || replacementBed>=0 || WardTargeting)DismissInterface();
            if(!Overview)DrawWorldHud();
            DrawInterface();
            if(WardTargeting)DrawWardPreview();
            EndUi();
        }

        protected override void DrawInterface()
        {
            if(Plots==null || CropCapture.Gallery)return;
            DrawLedger();
            if(Overview && !ModalInput)
            {
                Card(315,483,330,45);
                Label(329,483,302,"전체 지도",1);
                Label(329,504,302,"살펴볼 곳을 클릭하거나 [M]으로 돌아오세요.",0,Quiet);
            }
            else if(State==Phase.Preparation)DrawPreparation();
            else
            {
                DrawDock();
                DrawWard();
                DrawBossLedger();
                if(!ModalInput && replacementBed<0 && !WardTargeting)
                {
                    if(forecastOpen)DrawWaveDetails();
                    else if(inspectOpen && Picked==inspectPlot && Plots.Cells[inspectPlot].Kind>=0)DrawCropDetails();
                }
            }
            if(!ModalInput)return;
            ColorRect(0,0,960,540,new Color(.13f,.16f,.10f,.58f));
            if(Paused)DrawPause();
            else DrawResult();
        }

        protected override bool DismissInterface()
        {
            bool open=forecastOpen || inspectOpen;
            forecastOpen=inspectOpen=false;
            return open;
        }

        void ReadLeafChanges()
        {
            int earned=Plots.Earned-earnedSeen,spent=Plots.Spent-spentSeen,refund=Plots.Refunded-refundedSeen;
            earnedSeen=Plots.Earned;spentSeen=Plots.Spent;refundedSeen=Plots.Refunded;
            if(State==Phase.Preparation){leafChangeUntil=0;leafChange=0;DismissInterface();return;}
            if(earned<=0 && spent<=0 && refund<=0)return;
            string cause=refund>0?"교체":spent>0?"사용":"해충 처치";
            int change=earned+refund-spent;
            bool accumulate=leafChangeCause==cause && cause=="해충 처치" && Time.time<leafChangeUntil;
            leafChange=accumulate?leafChange+change:change;
            leafChangeCause=cause;
            leafChangeUntil=Time.time+1.5f;
        }

        void DrawLedger()
        {
            Card(12,8,936,48);
            ColorRect(157,15,1,33,Divider);
            ColorRect(318,15,1,33,Divider);
            ColorRect(469,15,1,33,Divider);
            ColorRect(741,15,1,33,Divider);
            Stamp("leaf",22,18,21,Moss);
            Label(49,10,102,"잎새",0,Quiet);
            Label(49,23,102,(State==Phase.Preparation?Rules.initial:Plots.Leaf).ToString(),3);
            if(Time.time<leafChangeUntil && !ModalInput && leafChange!=0)
            {
                Label(87,12,67,leafChangeCause,0,Quiet);
                Label(91,29,58,leafChange>0?$"+{leafChange}":leafChange.ToString(),0,leafChange>0?Moss:Alert);
            }

            Stamp("shield",167,18,20,Soil);
            Label(195,10,114,"저장고",0,Quiet);
            Label(195,24,116,$"{Mathf.CeilToInt(Combat.Hp)} / {Rules.baseHP:0}",3);
            Meter(253,19,56,4,Combat.Hp/Rules.baseHP,Combat.Hp<=Rules.baseHP*.30f?Alert:Moss);

            bool capped=Combat.AliveAllies>=Rules.cap;
            int waiting=0;
            foreach(var cell in Plots.Cells)if(cell.Waiting && !cell.Paused)waiting++;
            Stamp("army",328,18,19,Soil);
            Label(353,10,111,capped?$"상한 · {waiting} 대기":waiting>0?$"아군 · {waiting} 대기":"아군",0,capped?Alert:Quiet);
            Label(353,24,112,$"{Combat.AliveAllies} / {Rules.cap}",3,capped?Alert:Ink);

            int next=Mathf.CeilToInt(Combat.NextWaveIn);
            var visible=CropPolicy.VisibleForecast(Rules,Combat.Wave,Combat.Time);
            bool warning=next>=0 && next<=8 && State==Phase.Battle;
            Stamp("flag",479,18,17,warning?Alert:Soil);
            Label(503,11,142,State==Phase.Preparation?"공세 준비":$"공세 {Combat.Wave}/{Rules.waves.Length}  ·  {Clock()}",1);
            string preview=State==Phase.Preparation?$"첫 공세 {Rules.waves[0].at:0}초 후":
                next<0?$"남은 해충 {Combat.AliveEnemies}기":$"{next}초 후 · "+(visible!=null?visible.name:"다음 공세");
            Label(503,32,visible!=null?140:167,preview,0,warning?Alert:Quiet);
            if(visible!=null && visible.groups.Length>0)
                DrawCropIcon(sprites.Unit(12+visible.groups[0].enemy,"idle",0),647,26,24);
            ActionButton("forecast",674,16,60,31,"공세",ToggleForecast,State==Phase.Battle&&!Overview,forecastOpen,
                "현재 공세와 다음 공세의 해충 종류 및 대응 단서를 펼칩니다.",true);
            ActionButton("map",751,16,54,31,Overview?"복귀":"지도",ToggleMap,true,Overview,"전체 지도 [M]",true);
            ActionButton("home",811,16,54,31,"기본",ReturnHome,true,false,"기본 시야로 복귀 [Home]",true);
            ActionButton("pause",871,16,67,31,"일시정지",Pause,State==Phase.Battle&&!Paused&&!Overview,false,"일시정지 및 소리 설정 [P]");
        }

        void ToggleForecast()
        {
            forecastOpen=!forecastOpen;
            inspectOpen=false;
        }

        void DrawPreparation()
        {
            Card(12,435,936,97);
            ColorRect(15,439,4,88,Moss);
            Label(27,439,350,"작물 방어전",2);
            Label(28,477,388,"작물을 심고 길러 여섯 공세에서 저장고를 지키세요.",1);
            Label(28,505,825,"밭 클릭으로 관리 · 1–4 파종 · WASD 이동 · 휠 확대",0,Quiet);
            for(int k=0;k<4;k++)
            {
                int x=423+k*82;
                DrawCropIcon(sprites.Plant(k,1,0),x,449,29);
                Label(x+26,452,56,Rules.crops[k].name,0);
                Label(x+26,470,56,Roles[k],0,Quiet);
            }
            ActionButton("start",769,453,169,58,"전투 시작",StartBattle,!Overview,false,"초기 잎새로 첫 작물을 심습니다.");
        }

        void DrawDock()
        {
            DrawPlotStrip();
            Card(12,CommandY,936,55);
            int picked=Picked;
            var cell=picked<0?null:Plots.Cells[picked];
            if(replacementBed>=0){DrawReplacement();return;}
            if(cell==null || cell.Kind<0){DrawSeedPalette(picked);return;}
            DrawCropCommands(picked,cell);
        }

        void DrawPlotStrip()
        {
            for(int i=0;i<Plots.Cells.Length;i++)
            {
                int plot=i,x=12+i*118;
                var cell=Plots.Cells[i];
                bool open=Plots.IsAvailable(i),selected=Picked==i;
                string hint=!open?LockedReason(i):cell.Kind<0?"빈 밭입니다. 파종할 작물을 고르세요.":
                    $"{Rules.crops[cell.Kind].name} {Tiers[cell.Tier]} · {ProductionState(cell)}"+(cell.Priority?" · 우선 출격":"");
                ActionButton("bed"+i,x,DockY,110,39,null,()=>ActivateBed(plot),true,selected,hint,true);
                Label(x+4,DockY+3,19,(i+1).ToString(),0,Quiet);
                if(!open)
                {
                    Stamp("lock",x+24,DockY+10,16,Soil);
                    Label(x+47,DockY+3,60,"잠김",0,Quiet);
                    Label(x+47,DockY+18,60,$"{Plots.AvailableFromWave(i)}공세",0,Soil);
                    continue;
                }
                if(cell.Kind<0)
                {
                    ColorRect(x+23,DockY+19,16,6,Divider);
                    ColorRect(x+26,DockY+16,11,3,Soil);
                    Label(x+45,DockY+10,62,"빈 밭",0,Quiet);
                    continue;
                }
                DrawCropIcon(sprites.Plant(cell.Kind,cell.Tier,0),x+18,DockY+2,31);
                Label(x+51,DockY+1,57,$"{Rules.crops[cell.Kind].name} {Rank[cell.Tier]}",0);
                Label(x+51,DockY+17,57,ProductionState(cell),0,cell.Paused||cell.Waiting?Alert:Quiet);
                Meter(x+3,DockY+34,104,3,(float)cell.Progress,cell.Paused?Soil:CropColors[cell.Kind]);
                if(cell.Priority)Stamp("flag",x+5,DockY+20,9,Soil);
            }
        }

        string ProductionState(CropPlot cell)
        {
            if(cell.Paused)return "정지";
            if(cell.Waiting)return Combat.AliveAllies>=Rules.cap?"상한 대기":"출격 대기";
            float eta=Mathf.Max(0,(float)(1-cell.Progress)*Rules.crops[cell.Kind].stages[cell.Tier].produceSeconds);
            return $"{eta:0.0}초";
        }

        void DrawSeedPalette(int picked)
        {
            bool locked=picked>=0 && !Plots.IsAvailable(picked);
            Label(23,481,224,picked<0?"파종할 작물 고르기":locked?$"{picked+1}번 밭 · 잠김":$"{picked+1}번 밭 · 파종",1);
            string message=locked?LockedReason(picked):seedMode>=0?$"{Rules.crops[seedMode].name} 파종 중 · 우클릭 취소":notice;
            Paragraph(23,503,223,27,message,locked?Alert:Quiet);
            for(int k=0;k<4;k++)
            {
                int kind=k,x=254+k*171;
                var crop=Rules.crops[k];
                bool affordable=Plots.Leaf>=crop.cost[0];
                string hint=locked?LockedReason(picked):!affordable?$"잎새 {crop.cost[0]-Plots.Leaf}개 부족 · {crop.role}":crop.role;
                ActionButton("crop"+k,x,483,166,45,null,()=>Choose(kind),!locked&&affordable,seedMode==k,hint,true);
                DrawCropIcon(sprites.Plant(k,0,0),x+7,486,35);
                Label(x+46,485,113,$"{crop.name} [{k+1}] · {crop.cost[0]} 잎",0);
                Label(x+46,503,113,affordable?$"{Roles[k]} · {crop.stages[0].produceSeconds:0.#}초":"잎새 부족",0,affordable?Quiet:Alert);
            }
        }

        void DrawCropCommands(int i,CropPlot cell)
        {
            var crop=Rules.crops[cell.Kind];
            var stage=crop.stages[cell.Tier];
            bool grow=cell.Tier<2;
            int price=grow?crop.cost[cell.Tier+1]:0;
            string status=cell.Paused || cell.Waiting?ProductionState(cell):"출격 "+ProductionState(cell);
            Label(23,479,380,$"{i+1}번 · {crop.name} {Tiers[cell.Tier]}   /   {Roles[cell.Kind]} · {status}",1);
            string stats=$"체력 {stage.hp:0}  ·  공격 {stage.damage:0.#}  ·  {stage.attackSeconds:0.#}초마다";
            string detail=seedMode>=0?$"{Rules.crops[seedMode].name} 연속 파종 · 빈 밭 클릭 / 우클릭 취소":
                grow?stats:$"{stats}  ·  {AbilityName(cell.Kind)}";
            Label(23,501,385,detail,0,seedMode>=0?Moss:Quiet);
            string growHint=grow?GrowthChange(crop,cell.Tier):"이미 성체입니다. 이후 출격부터 성체 능력이 적용됩니다.";
            bool affordable=Plots.Leaf>=price;
            if(grow && !affordable)growHint=$"잎새 {price-Plots.Leaf}개 부족. "+growHint;
            string growLabel=!grow?"성체 · 성장 완료":affordable?$"성장 [E] · {price} 잎":$"잎새 부족 · {price} 필요";
            ActionButton("grow",422,481,132,25,growLabel,()=>Grow(i),grow&&affordable,false,growHint);
            ActionButton("replace",560,481,82,25,"교체 [R]",BeginReplacement,true,false,"다른 작물과 교체 비용을 먼저 확인합니다.");
            ActionButton("production",648,481,103,25,cell.Paused?"생산 재개 [T]":"생산 정지 [T]",
                ToggleProduction,true,cell.Paused,"생산 진행률을 유지합니다.");
            ActionButton("priority",757,481,96,25,cell.Priority?"우선 해제 [Q]":"우선 출격 [Q]",
                TogglePriority,true,cell.Priority,"완료된 생산 작업의 출격 순서를 조정합니다.");
            ActionButton("inspect",859,481,82,25,inspectOpen&&inspectPlot==i?"상세 닫기":"작물 상세",
                ()=>{inspectOpen=!inspectOpen||inspectPlot!=i;inspectPlot=i;forecastOpen=false;},true,inspectOpen&&inspectPlot==i,null,true);
            Label(422,510,514,notice,0,Quiet);
        }

        static string GrowthChange(CropType crop,int tier)
        {
            var now=crop.stages[tier];
            var next=crop.stages[tier+1];
            return $"체력 {now.hp:0} → {next.hp:0}, 공격 {now.damage:0.#} → {next.damage:0.#}, 생산 {now.produceSeconds:0.#} → {next.produceSeconds:0.#}초";
        }

        void DrawCropDetails()
        {
            var cell=Plots.Cells[inspectPlot];
            var crop=Rules.crops[cell.Kind];
            var stage=crop.stages[cell.Tier];
            Card(363,132,358,116);
            DrawCropIcon(sprites.Plant(cell.Kind,cell.Tier,0),370,137,38);
            Label(413,135,296,$"{crop.name} {Tiers[cell.Tier]} · {Roles[cell.Kind]}",1);
            Label(413,158,296,$"사거리 {crop.range:0.#} · 생산 주기 {stage.produceSeconds:0.#}초 · {ProductionState(cell)}",0,Quiet);
            Paragraph(374,178,334,29,crop.role);
            Label(374,205,334,cell.Tier<2?GrowthChange(crop,cell.Tier):"최대 성장 단계",0,Quiet);
            Label(374,224,334,"성체 능력 · "+AbilityName(cell.Kind),0,Moss);
        }

        void DrawReplacement()
        {
            var old=Plots.Cells[replacementBed];
            bool quoted=Plots.TryQuote(replacementBed,replacementKind,out var deal);
            string before=$"{Rules.crops[old.Kind].name} {Tiers[old.Tier]}";
            string after=quoted?$" → {Rules.crops[replacementKind].name} {Tiers[deal.NewTier]}":" → 새 작물 선택";
            Label(23,480,424,$"{replacementBed+1}번 · "+before+after,1);
            for(int k=0;k<4;k++)
            {
                int kind=k;
                ActionButton("replace"+k,23+k*112,504,106,25,$"{Rules.crops[k].name} [{k+1}]",
                    ()=>QuoteReplacement(kind),k!=old.Kind,replacementKind==k,k==old.Kind?"이미 심긴 작물입니다.":null,true);
            }
            bool can=quoted && Plots.Leaf>=deal.Net;
            if(quoted)
            {
                Label(458,479,481,$"비용 {deal.Cost} · 환급 {deal.Refund} · 순지출 {deal.Net} · 잔액 {Plots.Leaf-deal.Net}",0,can?Ink:Alert);
                Label(458,499,237,deal.WasWaiting?"대기 취소 · 기존 병력 유지":$"진행 {deal.LostProgress:P0} 소멸 · 기존 병력 유지",0,Alert);
                Label(458,514,233,$"첫 출격 {deal.FirstDeploymentSeconds:0.#}초 후",0,Quiet);
            }
            else Label(458,481,479,"기존 출격 병력 유지 · 선택하면 다음 성장 단계와 비용을 표시",0,Quiet);
            ActionButton("replaceConfirm",696,505,130,25,quoted&&!can?"잎새 부족":"교체 확정 [R]",
                ConfirmReplacement,can,false,"기존 생산 진행률을 잃고 교체 비용이 반영됩니다.");
            ActionButton("replaceCancel",832,505,107,25,"취소 [Esc]",()=>CancelManagement(),true,false,"비용 없이 견적을 닫습니다.",true);
        }

        void DrawWard()
        {
            if(Overview)return;
            Card(733,65,215,75);
            string reason=WardUnavailableReason;
            float cooldown=Combat.WardCooldownRemaining;
            if(WardTargeting)
            {
                ActionButton("supportCancel",741,72,198,28,"방호 조준 취소 [Esc]",()=>CancelWardFromHud(),true,true);
                bool outside=WorldPointer is Vector2 at && !Combat.IsWardPosition(at);
                Label(744,102,196,outside?"전투로 안쪽을 선택하세요":$"전장 클릭 · 반경 {Rules.wardRadius:0.#}",
                    0,outside?Alert:Quiet);
            }
            else
            {
                ActionButton("support",741,72,198,28,$"긴급 방호 [F] · {Rules.wardCost} 잎",ToggleWardTargeting,CanTargetWard,false,
                    $"{Rules.wardDuration:0.#}초 동안 범위 안 아군이 받는 피해 {Rules.wardReduction:P0} 감소. 반경 {Rules.wardRadius:0.#}.");
                Label(744,102,196,Combat.WardRemaining>0?$"방호 유지 · {Combat.WardRemaining:0.0}초":
                    cooldown>0?$"재사용 {Mathf.CeilToInt(cooldown)}초":CanTargetWard?"전장 한 곳을 단시간 보호":reason,0,CanTargetWard?Moss:Quiet);
            }
            Meter(744,125,192,4,1-cooldown/Rules.wardCooldown,Moss);
        }

        void CancelWardFromHud()=>CancelMode();

        void DrawWardPreview()
        {
            if(WorldPointer is not Vector2 world)return;
            bool valid=Combat.IsWardPosition(world);
            Vector2 center=WorldHud(world);
            float radius=Mathf.Abs(WorldHud(world+Vector2.right*Rules.wardRadius).x-center.x);
            Color shade=valid?new Color32(255,235,157,255):new Color32(166,69,44,255);
            const int marks=42;
            for(int i=0;i<marks;i++)
            {
                float turn=i*(Mathf.PI*2/marks);
                Vector2 sample=center+new Vector2(Mathf.Cos(turn),Mathf.Sin(turn))*radius;
                if(sample.y>=DockY || sample.y<58 || !InterfacePointInWorld(sample) || IsOverInterface(sample))continue;
                ColorRect(sample.x-2,sample.y-2,4,4,Soil);
                ColorRect(sample.x-1,sample.y-1,2,2,shade);
            }
        }

        void DrawWaveDetails()
        {
            Card(405,146,316,131);
            var forecast=CropPolicy.VisibleForecast(Rules,Combat.Wave,Combat.Time);
            Label(416,150,293,Combat.Wave==0?"첫 공세 전":$"{Combat.Wave}공세 · {Rules.waves[Combat.Wave-1].name}",1);
            if(forecast==null)
            {
                Label(416,179,293,Combat.NextWaveIn<0?"마지막 공세 · 남은 해충 "+Combat.AliveEnemies:
                    $"다음 공세 {Mathf.CeilToInt(Combat.NextWaveIn)}초 후 · 세부 예보는 25초 전",0,Quiet);
                return;
            }
            int mask=0,shown=0;
            Label(416,173,293,$"다음 {Mathf.CeilToInt(Combat.NextWaveIn)}초 · {forecast.name}",0,Alert);
            foreach(var group in forecast.groups)
            {
                int kind=group.enemy;
                if((mask&(1<<kind))!=0)continue;
                mask|=1<<kind;
                int count=0;
                foreach(var other in forecast.groups)if(other.enemy==kind)count+=other.count;
                int x=417+shown*58;
                DrawCropIcon(sprites.Unit(12+kind,"idle",0),x,198,25);
                Label(x+23,201,33,count.ToString(),0);
                shown++;
            }
            string advice=(mask&(1<<4))!=0?"전열 강타와 후열 포격의 범위를 확인하세요.":
                CropPolicy.PackThreat(forecast)?"밀집한 적에게 범위 공격과 빠른 충원이 유리합니다.":
                (mask&(1<<1))!=0?"빠른 해충이 들어옵니다. 전열이 비면 후방이 노출됩니다.":"전열을 유지하며 연속 타격으로 갑각에 대응하세요.";
            Paragraph(416,233,293,39,advice,Quiet);
        }

        void DrawBossLedger()
        {
            foreach(var boss in Combat.Pawns)
            {
                if(boss.Kind!=16 || boss.Hp<=0)continue;
                Card(463,65,258,59);
                DrawCropIcon(sprites.Unit(16,"idle",0),469,71,33);
                Label(507,68,205,$"왕갑각   {Mathf.CeilToInt(boss.Hp)} / {boss.MaxHp:0}",1);
                Meter(507,91,202,4,boss.Hp/boss.MaxHp,Alert);
                if(Combat.TryGetBossWarning(out var warning))
                {
                    bool rear=warning.Key=="telegraph_rear";
                    Stamp(rear?"flag":"shield",472,104,11,Alert);
                    Label(487,102,222,$"{(rear?"후열 포격":"전열 강타")} · {warning.Duration:0.0}초",0,Alert);
                }
                break;
            }
        }

        void DrawPause()
        {
            Card(247,105,466,329);
            Label(268,117,417,"일시정지",2);
            Label(269,154,412,"전투와 밭의 생산을 멈췄습니다.",1,Quiet);
            VolumeRow("volMaster","전체",190,Audio.Master,x=>Audio.Master=x);
            VolumeRow("volMusic","음악",224,Audio.Music,x=>Audio.Music=x);
            VolumeRow("volSfx","효과",258,Audio.Sfx,x=>Audio.Sfx=x);
            if(restartConfirm)
            {
                Label(267,302,422,"현재 전투를 포기하고 새로 준비할까요?",1,Alert);
                ActionButton("volBack",267,363,199,42,"취소",()=>restartConfirm=false,true,false,null,true);
                ActionButton("retry",478,363,212,42,"전투 포기",Prepare);
                return;
            }
            ActionButton("volMute",267,304,128,31,Audio.Muted?"소리 켜기":"음소거",()=>Audio.Muted=!Audio.Muted,true,Audio.Muted,null,true);
            ActionButton("volEffects",402,304,146,31,effects.Strength<.9f?"시각 효과 · 약함":"시각 효과 · 기본",
                ()=>{effects.Strength=effects.Strength<.9f?1f:.5f;Debug.Log($"VFX strength={effects.Strength:F1}");},true,false,null,true);
            ActionButton("volShake",555,304,135,31,shake?"흔들림 켬":"흔들림 끔",
                ()=>{shake=!shake;Debug.Log($"VFX shake={shake}");},true,false,null,true);
            ActionButton("resume",267,363,199,42,"전투 계속 [P]",Pause);
            ActionButton("volConfirm",478,363,212,42,"새 전투 준비",()=>restartConfirm=true,true,false,null,true);
        }

        void VolumeRow(string id,string name,int y,float value,System.Action<float> apply)
        {
            Label(269,y+3,120,name+" "+Mathf.RoundToInt(value*100)+"%",1);
            Meter(377,y+13,170,5,value,Moss);
            ActionButton(id+"Down",558,y,63,27,"−",()=>apply(Mathf.Max(0,value-.1f)),true,false,null,true);
            ActionButton(id+"Up",628,y,62,27,"+",()=>apply(Mathf.Min(1,value+.1f)),true,false,null,true);
        }

        int CropProduction(int crop)=>produced[crop,0]+produced[crop,1]+produced[crop,2];

        void DrawResult()
        {
            Card(147,81,666,370);
            ColorRect(151,86,658,4,Combat.Won?Moss:Alert);
            Label(170,101,620,Combat.Won?"저장고를 지켰습니다":"저장고가 무너졌습니다",2,Combat.Won?Green:Alert);
            Label(171,139,616,$"{(Combat.Won?"승리":"패배")}   ·   {Clock()}   ·   {Combat.Wave}/{Rules.waves.Length}공세",1,Quiet);
            int total=0,loss=0,highestLoss=0;
            for(int k=0;k<4;k++)
            {
                total+=CropProduction(k);
                loss+=Combat.CropDeaths[k];
                if(Combat.CropDeaths[k]>Combat.CropDeaths[highestLoss])highestLoss=k;
            }
            SummaryNumber(170,"저장고",$"{Mathf.CeilToInt(Combat.Hp)} HP");
            SummaryNumber(328,"출격 / 손실",$"{total} / {loss}기");
            SummaryNumber(486,"해충 퇴치",$"{Combat.Kills}기");
            SummaryNumber(644,"남은 잎새",$"{Plots.Leaf}");
            if(resultDetails)DrawResultCrops();
            else
            {
                Label(171,241,611,$"잎새  획득 {Plots.Earned} · 지출 {Plots.Spent} · 환급 {Plots.Refunded}",1);
                Label(171,270,611,$"긴급 방호 {Combat.WardUses}회 · 막은 피해 {Combat.WardPrevented:0.#}    /    최대 동시 아군 {Combat.PeakAllies}기",0,Quiet);
                string lesson=total==0?"출격한 아군이 없습니다. 다음 경기에는 첫 공세 전에 빈 밭을 심어 보세요.":
                    loss>0?$"손실이 가장 컸던 작물은 {Rules.crops[highestLoss].name}입니다 · {Combat.CropDeaths[highestLoss]}기":
                    $"아군 {Combat.AliveAllies}기가 전투 종료까지 살아남았습니다.";
                Label(171,302,611,lesson,0,Quiet);
                for(int i=0;i<Plots.Cells.Length;i++)
                {
                    int x=172+i*76;
                    var cell=Plots.Cells[i];
                    if(cell.Kind>=0)DrawCropIcon(sprites.Plant(cell.Kind,cell.Tier,0),x,329,24);
                    Label(x+25,333,49,cell.Kind>=0?$"{i+1} {Rank[cell.Tier]}":$"{i+1} · —",0,Quiet);
                }
            }
            ActionButton("resultDetails",170,391,303,39,resultDetails?"경기 요약":"작물별 기여",()=>resultDetails=!resultDetails,true,false,null,true);
            ActionButton("retry",487,391,303,39,"다시 준비",Prepare);
        }

        void SummaryNumber(int x,string title,string value)
        {
            ColorRect(x,170,146,58,Parchment);
            Label(x+8,174,131,title,0,Quiet);
            Label(x+8,190,131,value,3);
        }

        void DrawResultCrops()
        {
            Label(174,235,104,"작물",0,Quiet);
            Label(285,235,70,"출격",0,Quiet);
            Label(370,235,80,"준 피해",0,Quiet);
            Label(471,235,85,"받은 피해",0,Quiet);
            Label(585,235,68,"손실",0,Quiet);
            Label(665,235,115,"능력 발동 / 기여",0,Quiet);
            for(int k=0;k<4;k++)
            {
                int y=257+k*28;
                ColorRect(171,y,618,26,k%2==0?Parchment:new Color32(240,223,186,255));
                DrawCropIcon(sprites.Plant(k,1,0),174,y,25);
                Label(204,y+3,77,Rules.crops[k].name,0);
                Label(285,y+3,70,CropProduction(k).ToString(),0);
                Label(370,y+3,80,Combat.DamageDealt[k].ToString("0"),0);
                Label(471,y+3,85,Combat.DamageTaken[k].ToString("0"),0);
                Label(585,y+3,68,Combat.CropDeaths[k].ToString(),0);
                Label(665,y+3,115,$"{Combat.AbilityUses[k]}회 / {Combat.AbilityContribution[k]:0.#}",0);
            }
        }

        string Clock()=>$"{(int)Combat.Time/60}:{(int)Combat.Time%60:00}";

        string AbilityName(int crop)=>crop switch
        {
            0=>$"첫 피해 {(1-Rules.shieldMultiplier):P0} 감소",
            1=>$"첫 타격 {Rules.chargeMultiplier:0.##}배 돌진",
            2=>$"두 번째 적 {Rules.pierceMultiplier:P0} 관통",
            _=>$"화상 {Rules.burnSeconds:0.#}초 · 초당 {Rules.burnDps:0.#}"
        };

        void Meter(float x,float y,float width,float height,float progress,Color fill)
        {
            ColorRect(x,y,width,height,Soil);
            ColorRect(x,y,width*Mathf.Clamp01(progress),height,fill);
        }

        void DrawCropIcon(Sprite sprite,float x,float y,float size)
        {
            if(!Painting)return;
            var r=sprite.rect;
            var tex=sprite.texture;
            GUI.DrawTextureWithTexCoords(new Rect(x,y,size,size),tex,
                new Rect((r.x+15)/tex.width,(r.y+11)/tex.height,34f/tex.width,34f/tex.height));
        }

        void Stamp(string name,float x,float y,float size,Color tint)
        {
            if(!Painting)return;
            var icon=name switch
            {
                "leaf"=>leafIcon??=MakeStamp(".....##","...####","..##.##",".##.##.",".#####.","..###..",".##...."),
                "shield"=>shieldIcon??=MakeStamp(".#####.","#######","###.###","##...##",".##.##.",".#####.","..###.."),
                "army"=>armyIcon??=MakeStamp(".##.##.",".##.##.",".......","###.###","#######","###.###","......."),
                "lock"=>lockIcon??=MakeStamp("..###..",".#...#.",".#...#.","#######","###.###","###.###","#######"),
                _=>flagIcon??=MakeStamp(".######",".#####.",".######",".#.....",".#.....",".#.....","###....")
            };
            var previous=GUI.color;
            GUI.color=tint;
            GUI.DrawTexture(new Rect(x,y,size,size),icon);
            GUI.color=previous;
        }

        static Texture2D MakeStamp(params string[] rows)
        {
            const int size=7;
            var texture=new Texture2D(size,size,TextureFormat.RGBA32,false){filterMode=FilterMode.Point,hideFlags=HideFlags.HideAndDontSave};
            var data=new Color32[size*size];
            for(int y=0;y<size;y++)
                for(int x=0;x<size;x++)
                    if(rows[y][x]=='#')data[(size-1-y)*size+x]=new Color32(255,255,255,255);
            texture.SetPixels32(data);
            texture.Apply(false,true);
            return texture;
        }

        void DrawWorldHud()
        {
            for(int i=0;i<Plots.Cells.Length;i++)
            {
                Vector2 at=Bed(i)+new Vector2(0,-.55f);
                if(!WorldViewport.Contains(WorldToScreen(at)))continue;
                Vector2 p=WorldHud(at);
                if(p.y<62 || p.y>DockY-10 || p.x<5 || p.x>955)continue;
                var cell=Plots.Cells[i];
                if(!Plots.IsAvailable(i))
                {
                    Stamp("lock",p.x-5,p.y-5,10,Soil);
                    continue;
                }
                if(cell.Kind<0)continue;
                Meter(p.x-13,p.y,26,3,(float)cell.Progress,cell.Paused||cell.Waiting?Cream:CropColors[cell.Kind]);
                for(int j=0;j<=cell.Tier;j++)ColorRect(p.x-4+j*4,p.y+5,2,2,CropColors[cell.Kind]);
                if(cell.Paused)
                {
                    ColorRect(p.x-17,p.y-1,1,5,Cream);
                    ColorRect(p.x-15,p.y-1,1,5,Cream);
                }
                if(cell.Priority)Stamp("flag",p.x+14,p.y-4,7,Cream);
            }
            if(Combat.Time<12)
            {
                WorldLabel(new(Depot.x+1.8f,1.95f),"저장고");
                WorldLabel(new(Rally.x,1.95f),"출격 →");
                WorldLabel(new(20.5f,1.95f),"← 해충 침입");
            }
            int counted=0;
            for(int i=floating.Count-1;i>=0;i--)
            {
                var popup=floating[i];
                float left=popup.expires-presentationTime;
                if(left<=0){floating.RemoveAt(i);continue;}
                if(counted>=2 || popup.text.StartsWith("+",System.StringComparison.Ordinal) || popup.text=="출격" || popup.text=="해금")continue;
                Vector2 p=WorldHud(popup.at+(1-left)*.31f*Vector2.up);
                if(p.x<16 || p.x>887 || p.y<65 || p.y>DockY-19)continue;
                ColorRect(p.x-8,p.y-1,48,18,new Color(.17f,.22f,.15f,.84f));
                Label(p.x-7,p.y-3,47,popup.text,0,popup.shade);
                counted++;
            }
        }
    }
}
