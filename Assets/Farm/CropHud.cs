using UnityEngine;

namespace FarmCuisine
{
    public sealed partial class CropStage
    {
        static readonly Color32 Soil=new(111,84,55,255), Moss=new(72,123,70,255), Alert=new(147,65,49,255),
            Parchment=new(232,215,174,255), Divider=new(180,151,102,255), Quiet=new(95,95,68,255);
        static readonly string[] Roles={"전열 방패","돌격 근접","후열 발사","군집 견제"};
        static readonly string[] Rank={"I","II","III"};
        static readonly string[] CropDescriptions={
            "앞에서 해충의 공격을 받습니다. 성체는 처음 받는 피해를 줄입니다.",
            "앞으로 빠르게 나아가 찌릅니다. 성체는 첫 타격에 돌진합니다.",
            "전열 뒤에서 밀알을 발사합니다. 성체의 밀알은 한 기를 더 관통합니다.",
            "가까이 모인 해충을 함께 타격합니다. 성체는 실제 명중한 해충에 화상을 남깁니다."
        };
        const int DockY=472;
        bool forecastOpen, hintDismissed;
        int earnedSeen, spentSeen, refundedSeen, leafChange;
        float leafChangeUntil, toastUntil;
        string leafChangeCause, toast;
        static Texture2D leafIcon, shieldIcon, armyIcon, lockIcon, flagIcon;

        void OnGUI()
        {
            if(Plots==null || Event.current.type!=EventType.Repaint)return;
            BeginUi();
            if(CropCapture.Gallery){DrawGallery();EndUi();return;}
            ReadLeafChanges();
            if(toast!=notice){toast=notice;toastUntil=Time.unscaledTime+2.8f;}
            if(!Overview)DrawWorldHud();
            DrawInterface();
            if(WardTargeting)DrawWardPreview();
            if(seedDrag>=0)DrawSeedCursor();
            EndUi();
        }

        protected override void DrawInterface()
        {
            if(Plots==null || CropCapture.Gallery)return;
            DrawLedger();
            DrawSeedPalette();
            if(Overview && !ModalInput)
            {
                Card(330,421,300,42);
                Label(343,428,275,"살펴볼 곳을 클릭하세요 · [M] 복귀",0);
            }
            else if(State==Phase.Preparation)DrawPreparation();
            else if(!ModalInput)
            {
                DrawWard();
                DrawBossLedger();
                if(forecastOpen)DrawWaveDetails();
                else if(plotPopup>=0)DrawPlotPopup();
                else if(seedDrag<0 && Time.unscaledTime<toastUntil && !string.IsNullOrEmpty(toast) && !toast.StartsWith("카드를"))
                {
                    Card(692,138,256,34);
                    Label(705,143,227,toast,0,Quiet);
                }
                else if(!hintDismissed && seedDrag<0 && !WardTargeting && Combat.Time<35)DrawFirstHint();
            }
            if(!ModalInput)return;
            ColorRect(0,0,960,540,new Color(.13f,.16f,.10f,.58f));
            if(Paused)DrawPause();
            else DrawResult();
        }

        protected override bool DismissInterface()
        {
            bool closed=ClosePlotPopup();
            bool open=closed || forecastOpen;
            forecastOpen=false;
            return open;
        }

        void ReadLeafChanges()
        {
            int earned=Plots.Earned-earnedSeen,spent=Plots.Spent-spentSeen,refund=Plots.Refunded-refundedSeen;
            earnedSeen=Plots.Earned;spentSeen=Plots.Spent;refundedSeen=Plots.Refunded;
            if(State==Phase.Preparation){leafChangeUntil=0;leafChange=0;return;}
            if(earned<=0 && spent<=0 && refund<=0)return;
            string cause=refund>0?"판매":spent>0?"사용":"해충 처치";
            int change=earned+refund-spent;
            bool accumulate=leafChangeCause==cause && cause=="해충 처치" && Time.time<leafChangeUntil;
            leafChange=accumulate?leafChange+change:change;
            leafChangeCause=cause;
            leafChangeUntil=Time.time+1.5f;
        }

        void DrawLedger()
        {
            Card(12,8,453,48);
            Card(474,8,267,48);
            Card(748,8,200,48);
            ColorRect(157,15,1,33,Divider);
            ColorRect(318,15,1,33,Divider);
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
            ClosePlotPopup();
        }

        void DrawPreparation()
        {
            Card(212,344,536,110);
            ColorRect(224,355,4,44,Moss);
            Label(239,350,349,"작물 방어전",2);
            Label(239,390,350,"카드를 빈 밭에 끌고, 심은 작물은 클릭하세요.",1);
            Label(239,415,350,"감자·당근·밀·고추를 빈 밭 한 칸씩 심어 보세요.",0,Quiet);
            ActionButton("start",604,368,124,50,"전투 시작",StartBattle,!Overview);
        }

        void DrawFirstHint()
        {
            Card(365,67,342,60);
            Label(378,72,279,"카드를 빈 밭에 끌어서 파종",1,Green);
            Label(378,99,281,"감자·당근·밀·고추를 한 칸씩 심으세요.",0,Quiet);
            ActionButton("hintClose",669,75,25,25,"×",()=>hintDismissed=true,true,false,"안내 닫기",true);
        }

        void DrawSeedPalette()
        {
            Card(42,DockY,876,59);
            for(int k=0;k<4;k++)
            {
                var crop=Rules.crops[k];
                bool enabled=State==Phase.Battle && !Paused && !Overview && Plots.Leaf>=crop.cost[0];
                int x=50+k*216;
                string detail=CropDescriptions[k] + (State==Phase.Battle && !enabled?" · 현재 파종할 수 없습니다.":"");
                ActionButton("crop"+k,x,479,212,44,null,null,enabled,seedDrag==k,detail,true);
                ColorRect(x+2,482,3,37,enabled?CropColors[k]:Divider);
                ColorRect(x+6,486,29,29,new Color32(185,159,108,120));
                DrawCropIcon(sprites.Plant(k,1,0),x+5,483,32);
                Label(x+43,481,77,crop.name,1);
                string price=State==Phase.Battle && !Paused && !Overview && !enabled?$"{crop.cost[0]} 잎 · 부족":$"{crop.cost[0]} 잎";
                Label(x+112,482,94,price,0,enabled?Soil:Quiet);
                Label(x+43,502,163,$"{Roles[k]} · 첫 출격 {crop.stages[0].produceSeconds:0.#}초",0,Quiet);
            }
        }

        void DrawPlotPopup()
        {
            int i=plotPopup;
            if(!Plots.TryQuoteSale(i,out var sale))return;
            var cell=Plots.Cells[i];
            var crop=Rules.crops[cell.Kind];
            var anchor=WorldHud(Bed(i));
            if(!WorldViewport.Contains(WorldToScreen(Bed(i))))return;
            const int width=264;
            int height=saleConfirm?132:116;
            float rightOfField=WorldHud(Bed(3)+Vector2.right*1.5f).x+8;
            float leftOfField=WorldHud(Bed(0)+Vector2.left*1.5f).x-width-8;
            float x=rightOfField+width<=946?rightOfField:leftOfField>=13?leftOfField:anchor.x+43;
            if(x+width>946)x=anchor.x-width-43;
            x=Mathf.Round(Mathf.Clamp(x,13,947-width));
            float y=Mathf.Round(Mathf.Clamp(anchor.y-43,62,DockY-height-9));
            if(x+width>463 && x<949 && y<139 && Combat.TryGetBossWarning(out _))y=140;
            ColorRect(anchor.x-4,anchor.y-2,8,4,CropColors[cell.Kind]);
            Card(x,y,width,height);
            ColorRect(x+3,y+5,3,34,CropColors[cell.Kind]);
            DrawCropIcon(sprites.Plant(cell.Kind,cell.Tier,0),x+11,y+11,35);
            Label(x+55,y+5,width-69,$"{crop.name} · {Tiers[cell.Tier]}",2);
            string next=cell.Waiting?"출격 대기 · 전선 자리 확인":
                $"다음 출격 {crop.stages[cell.Tier].produceSeconds*(1-cell.Progress):0.0}초";
            Label(x+55,y+34,width-69,next,0,Quiet);
            Meter(x+17,y+51,width-34,4,(float)cell.Progress,CropColors[cell.Kind]);
            if(saleConfirm)
            {
                Label(x+17,y+60,width-34,$"{sale.Refund} 잎 환급 · 진행 소멸 · 출격 병력 유지",0,Alert);
                int after=Plots.Leaf+sale.Refund;
                int minimum=Rules.crops[0].cost[0];
                foreach(var seed in Rules.crops)minimum=Mathf.Min(minimum,seed.cost[0]);
                string warning=after<minimum?$"판매 뒤 {after} 잎 · 새 파종은 최소 {minimum} 잎":
                    $"판매 뒤 {after} 잎 · 같은 씨앗 {crop.cost[0]} 잎";
                Label(x+17,y+78,width-34,warning,0,after<crop.cost[0]?Alert:Quiet);
                ActionButton("plantSellConfirm",x+17,y+100,114,23,"판매 확정",()=>ConfirmSale(i));
                ActionButton("plantSellCancel",x+137,y+100,110,23,"취소",()=>saleConfirm=false,true,false,null,true);
                return;
            }
            bool max=cell.Tier==2;
            int cost=max?0:crop.cost[cell.Tier+1];
            bool afford=Plots.Leaf>=cost;
            string benefit=max?AbilityName(cell.Kind):$"강화 후 HP {crop.stages[cell.Tier+1].hp:0} · 피해 {crop.stages[cell.Tier+1].damage:0}";
            Label(x+17,y+60,width-34,benefit,0,Quiet);
            ActionButton("plantSell",x+17,y+83,97,24,$"판매  +{sale.Refund}",()=>saleConfirm=true,true,false,
                "판매하면 이 밭의 진행과 대기만 취소됩니다.",true);
            ActionButton("plantGrow",x+120,y+83,127,24,max?"최대 단계":!afford?$"잎새 {cost} 필요":$"강화 · {cost} 잎",()=>Grow(i),
                !max && afford,false,"강화는 기존의 생산 진행률을 유지합니다.");
        }

        void DrawSeedCursor()
        {
            var cursor=InterfacePointer;
            int cell=BedNumber(PointerTarget);
            string reason=BlockedDrop(cell);
            if(reason==null)OutlineTarget("bed"+cell,new Color32(255,235,154,255));
            else if(cell>=0)OutlineTarget("bed"+cell,new Color32(211,111,82,255));
            float x=Mathf.Clamp(cursor.x+13,11,806),y=Mathf.Clamp(cursor.y-46,64,DockY-44);
            ColorRect(x+2,y+3,137,42,new Color32(48,43,31,105));
            ColorRect(x,y,137,42,new Color32(74,60,40,255));
            ColorRect(x+1,y+1,135,38,new Color32(251,236,196,255));
            DrawCropIcon(sprites.Plant(seedDrag,0,0),x+5,y+3,29);
            Label(x+39,y+2,91,$"{Rules.crops[seedDrag].name} · {Rules.crops[seedDrag].cost[0]} 잎",0);
            Label(x+39,y+21,93,reason==null?"✓ 파종 가능":DropHint(reason),0,reason==null?Moss:Alert);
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
                    $"다음 공세 {Mathf.CeilToInt(Combat.NextWaveIn)}초 후 · 세부 예보는 35초 전",0,Quiet);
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
            int total=0,loss=0;
            for(int k=0;k<4;k++)
            {
                total+=CropProduction(k);
                loss+=Combat.CropDeaths[k];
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
                string lesson=total==0?"출격한 아군이 없습니다. 첫 공세 전에 빈 밭에 씨앗을 심어 보세요.":
                    firstVaultHit>=0?$"{firstVaultHitWave}공세 {FormatClock(firstVaultHit)}에 저장고가 처음 타격받았습니다. 공세 예고와 전열 출격 시간을 확인해 보세요.":
                    $"저장고 피해 없음 · 아군 {Combat.AliveAllies}기가 살아남았습니다.";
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

        string Clock()=>FormatClock(Combat.Time);
        static string FormatClock(double time)=>$"{(int)time/60}:{(int)time%60:00}";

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
                Meter(p.x-13,p.y,26,3,(float)cell.Progress,cell.Waiting?Cream:CropColors[cell.Kind]);
                for(int j=0;j<=cell.Tier;j++)ColorRect(p.x-4+j*4,p.y+5,2,2,CropColors[cell.Kind]);
                if(cell.Waiting)
                {
                    ColorRect(p.x-18,p.y-1,2,6,Cream);
                    ColorRect(p.x-22,p.y,2,4,Cream);
                }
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
