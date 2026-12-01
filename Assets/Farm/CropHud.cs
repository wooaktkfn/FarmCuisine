using UnityEngine;

namespace FarmCuisine
{
    public sealed partial class CropStage
    {
        static readonly Color32[] RoleColors={new(140,91,51,255),new(147,70,49,255),new(119,89,35,255),new(139,65,67,255)};
        static readonly Color32 FieldDark=new(101,72,51,255);
        static readonly Color32 LeafGreen=new(83,134,79,255);
        static readonly string[] RoleNames={"방패","돌격","원거리","범위"};
        static readonly string[] RankNames={"I","II","III"};

        void OnGUI()
        {
            if(Plots==null)return;
            BeginUi();
            if(CropCapture.Gallery){DrawGallery();EndUi();return;}
            DrawWorldHud();
            Card(17,11,180,52);
            Label(27,11,156,"잎새 "+Plots.Leaf,1);
            bool atCap=Combat.AliveAllies>=Rules.cap;
            Label(28,35,160,$"아군 {Combat.AliveAllies} / {Rules.cap}{(atCap?" · 상한":"")}",0,atCap?RoleColors[3]:Green);
            Card(206,11,219,52);
            Label(217,11,194,$"저장고   {Mathf.CeilToInt(Combat.Hp)} / {Rules.baseHP:0} HP",1);
            ColorRect(218,46,194,7,new Color32(157,99,89,255));
            ColorRect(218,46,194*Combat.Hp/Rules.baseHP,7,LeafGreen);
            Card(434,11,368,52);
            string threat=State==Phase.Preparation?$"준비 · 첫 공세 {Rules.waves[0].at:0}초 후":$"공세 {Combat.Wave} / {Rules.waves.Length}   ·   {Clock()}";
            Label(445,11,338,threat,1);
            string next=Combat.NextWaveIn>=0?$"다음 {Mathf.CeilToInt(Combat.NextWaveIn)}초 · {Combat.NextWaveName}":"마지막 공세 · 남은 적 "+Combat.AliveEnemies;
            Label(445,35,259,State==Phase.Preparation?$"시작 잎새 {Rules.initial} · 4 → 6 → 8칸":next,0,Green);
            DrawForecast();
            ActionButton("pause",811,11,131,29,"일시정지 [P]",Pause,State==Phase.Battle&&!Paused);
            Label(812,38,127,$"활성 밭 {Plots.ActiveCount} / 8",0,Green);
            DrawBoss();

            if(State==Phase.Preparation)
            {
                Card(17,416,926,107);
                Label(29,418,690,"작물 방어전",2);
                Label(29,448,680,notice,1);
                for(int i=0;i<4;i++)
                {
                    int x=29+i*169;
                    DrawCropIcon(sprites.Plant(i,0,0),x,478,22);
                    Label(x+26,477,144,Rules.crops[i].name+" · "+RoleNames[i],0,RoleColors[i]);
                }
                ActionButton("start",740,440,185,50,"전투 시작",StartBattle);
            }
            else DrawCommands();

            if(Paused || State==Phase.Result)
            {
                ColorRect(0,0,960,540,new Color(.09f,.16f,.13f,.38f));
                if(Paused)
                {
                    Card(246,115,468,304);
                    Label(267,135,420,"일시정지",2);
                    Label(267,168,420,"시간과 병력 생산을 멈췄습니다.",1);
                    VolumeRow("volMaster","전체",205,Audio.Master,x=>Audio.Master=x);
                    VolumeRow("volMusic","음악",240,Audio.Music,x=>Audio.Music=x);
                    VolumeRow("volSfx","효과",275,Audio.Sfx,x=>Audio.Sfx=x);
                    if(restartConfirm)
                    {
                        Label(267,309,422,"현재 전투를 포기하고 빈 밭으로 돌아갈까요?",1);
                        ActionButton("volBack",266,348,200,44,"취소",()=>restartConfirm=false);
                        ActionButton("retry",478,348,213,44,"전투 포기",Prepare);
                    }
                    else
                    {
                        ActionButton("volMute",267,312,129,25,Audio.Muted?"소리 켜기":"음소거",()=>Audio.Muted=!Audio.Muted);
                        ActionButton("volEffects",407,312,146,25,effects.Strength<.9f?"시각 효과 · 약함":"시각 효과 · 기본",
                            ()=>{effects.Strength=effects.Strength<.9f?1f:.5f;Debug.Log($"VFX strength={effects.Strength:F1}");});
                        ActionButton("volShake",563,312,126,25,shake?"충격 흔들림 켬":"충격 흔들림 끔",
                            ()=>{shake=!shake;Debug.Log($"VFX shake={shake}");});
                        ActionButton("resume",266,348,200,44,"계속 [P]",Pause);
                        ActionButton("volConfirm",478,348,213,44,"새 전투 준비",()=>restartConfirm=true);
                    }
                }
                else DrawResult();
            }
            EndUi();
        }

        void VolumeRow(string id,string title,int y,float value,System.Action<float> apply)
        {
            Label(267,y,100,title+" "+Mathf.RoundToInt(value*100)+"%",1);
            ColorRect(377,y+11,170,5,FieldDark);
            ColorRect(377,y+11,170*value,5,LeafGreen);
            ActionButton(id+"Down",559,y,62,24,"−",()=>apply(Mathf.Max(0,value-.1f)));
            ActionButton(id+"Up",627,y,62,24,"+",()=>apply(Mathf.Min(1,value+.1f)));
        }

        void DrawCommands()
        {
            Card(17,431,926,96);
            DrawPlotRoster();
            int i=Picked;
            var cell=i<0?null:Plots.Cells[i];
            bool locked=i>=0&&!Plots.IsAvailable(i);
            if(replacementBed>=0)
            {
                DrawReplacement();
                return;
            }
            if(cell==null || cell.Kind<0)
            {
                Label(28,465,222,i<0?"빈 밭 선택":locked?$"{i+1}번 밭 · 잠김":$"{i+1}번 밭 · 비어 있음",1);
                Label(246,466,412,locked?LockedReason(i):notice,0,Green);
                Label(675,466,246,"WASD 이동 · 휠 확대 · M 지도 · Home 복귀",0,Green);
                for(int k=0;k<4;k++)
                {
                    int kind=k;
                    var crop=Rules.crops[k];
                    ActionButton("crop"+k,28+k*159,494,150,24,$"{k+1}  {crop.name}   {crop.cost[0]} 잎",()=>Choose(kind),
                        !locked && Plots.Leaf>=crop.cost[0],seedMode==k);
                }
                Label(675,490,245,seedMode<0?"1–4 파종 · P 일시정지":Rules.crops[seedMode].name+" 연속 파종 · 우클릭 취소",0,Green);
                return;
            }

            var current=Rules.crops[cell.Kind];
            var stage=current.stages[cell.Tier];
            Label(28,463,220,$"{i+1}번 · {current.name} {Tiers[cell.Tier]}",1);
            string stats=$"HP {stage.hp:0} · 피해 {stage.damage:0.#} · 생산 {stage.produceSeconds:0.#}초";
            if(cell.Tier<2)
            {
                var nextTier=current.stages[cell.Tier+1];
                stats=$"HP {stage.hp:0}→{nextTier.hp:0} · 피해 {stage.damage:0.#}→{nextTier.damage:0.#} · 생산 {stage.produceSeconds:0.#}→{nextTier.produceSeconds:0.#}초";
                int price=current.cost[cell.Tier+1];
                bool can=Plots.Leaf>=price;
                ActionButton("grow",28,494,164,24,can?$"성장 [E] · {price} 잎":$"잎새 부족 · {price} 잎 필요",()=>Grow(i),can);
            }
            else Label(28,489,164,"최대 단계 · 성체",0,Green);
            Label(249,466,401,stats,0);
            Label(650,466,276,cell.Tier==0?current.role:"성체 · "+AbilityName(cell.Kind),0,Green);
            ActionButton("replace",199,494,113,24,"교체 [R]",BeginReplacement);
            ActionButton("production",319,494,143,24,cell.Paused?"생산 재개 [T]":"생산 정지 [T]",ToggleProduction,true,cell.Paused);
            ActionButton("priority",469,494,141,24,cell.Priority?"출격 우선 [Q]":"출격 일반 [Q]",TogglePriority,true,cell.Priority);
            Label(620,489,305,notice,0,Green);
        }

        void DrawPlotRoster()
        {
            for(int i=0;i<8;i++)
            {
                int plot=i;
                int x=28+i*113;
                var cell=Plots.Cells[i];
                bool locked=!Plots.IsAvailable(i);
                string title;
                if(locked)title=$"{i+1} · {Plots.AvailableFromWave(i)}공세";
                else if(cell.Kind<0)title=$"{i+1} · 빈 밭";
                else
                {
                    var crop=Rules.crops[cell.Kind];
                    float eta=Mathf.Max(0f,(float)(1d-cell.Progress)*crop.stages[cell.Tier].produceSeconds);
                    string status=cell.Paused?(cell.Waiting?"완료·정지":"정지"):cell.Waiting?
                        (Combat.AliveAllies>=Rules.cap?"상한":"출격 대기"):$"{eta:0.#}초";
                    title=$"{i+1} {crop.name}{RankNames[cell.Tier]} {status}{(cell.Priority?" ↑":"")}";
                }
                ActionButton("bed"+i,x,437,108,24,title,()=>SelectBed(plot),true,Picked==i);
                if(locked)ColorRect(x+2,458,104,2,new Color32(140,107,79,255));
                else if(cell.Kind>=0)
                {
                    ColorRect(x+2,458,104,2,Ink);
                    ColorRect(x+2,458,104*(float)cell.Progress,2,cell.Paused?Cream:CropColors[cell.Kind]);
                }
            }
        }

        void DrawReplacement()
        {
            var old=Plots.Cells[replacementBed];
            bool quoted=Plots.TryQuote(replacementBed,replacementKind,out var deal);
            Label(28,463,211,$"{replacementBed+1}번 교체 · {Rules.crops[old.Kind].name} {Tiers[old.Tier]}",1);
            string plan=quoted
                ?$"{Rules.crops[replacementKind].name} 씨앗 · 환급 {deal.Refund} / {(deal.Net<0?"순환급":"순비용")} {Mathf.Abs(deal.Net)} 잎 · {(deal.WasWaiting?"출격 대기 취소":$"진행 {deal.LostProgress:P0} 소멸")}"
                :"다른 작물을 선택하세요 · 새 씨앗은 처음부터 생산합니다.";
            Label(247,466,682,plan,0,Green);
            for(int k=0;k<4;k++)
            {
                int candidate=k;
                ActionButton("replace"+k,28+k*139,494,132,24,$"{k+1}  {Rules.crops[k].name}",()=>QuoteReplacement(candidate),k!=old.Kind,k==replacementKind);
            }
            bool can=quoted && Plots.Leaf>=deal.Net;
            ActionButton("replaceConfirm",591,494,191,24,quoted&&!can?"잎새 부족":"교체 확정 [R]",ConfirmReplacement,can);
            ActionButton("replaceCancel",789,494,140,24,"취소 [Esc]",()=>CancelManagement());
        }

        string Clock()=>$"{(int)Combat.Time/60}:{(int)Combat.Time%60:00}";

        string AbilityName(int crop)=>crop switch
        {
            0=>$"첫 피해 {(1f-Rules.shieldMultiplier):P0} 보호",
            1=>$"첫 타격 {Rules.chargeMultiplier:0.##}배 돌진",
            2=>$"두 번째 적 {Rules.pierceMultiplier:P0} 관통",
            _=>$"화상 {Rules.burnSeconds:0.#}초 · 초당 {Rules.burnDps:0.#}"
        };

        void DrawForecast()
        {
            if(State!=Phase.Battle)return;
            var forecast=CropPolicy.VisibleForecast(Rules,Combat.Wave,Combat.Time);
            if(forecast==null)return;
            int mask=0,j=0;
            foreach(var group in forecast.groups)
            {
                int kind=group.enemy;
                if((mask&(1<<kind))!=0)continue;
                mask|=1<<kind;
                DrawCropIcon(sprites.Unit(12+kind,"idle",0),709+j*17,36,17);
                if(++j==5)break;
            }
            if(Combat.Wave<2)return;
            string advice=CropPolicy.PackThreat(forecast)?"군집 예보 · 범위 타격과 후속 충원":
                (mask&(1<<4))!=0?"왕갑각 예보 · 전열과 후열 모두 예고에 주의":
                (mask&(1<<1))!=0?"빠른 적 예보 · 전열이 비면 후방이 노출됩니다":"갑각 예보 · 지속 타격과 전열 유지";
            Card(434,66,366,22);
            Label(446,65,344,advice,0,RoleColors[3]);
        }

        int CropProduction(int crop)=>produced[crop,0]+produced[crop,1]+produced[crop,2];

        void DrawResult()
        {
            Card(151,105,655,333);
            Label(172,113,611,Combat.Won?"승리 · 저장고 방어":"패배 · 저장고 파괴",2);
            Label(172,154,609,$"{Clock()}   ·   저장고 {Mathf.CeilToInt(Combat.Hp)} HP   ·   적 {Combat.Kills}기 처치   ·   아군 {Combat.AliveAllies}기 생존",1);
            Label(172,183,620,$"잎새  획득 {Plots.Earned} / 지출 {Plots.Spent} / 환급 {Plots.Refunded} / 잔액 {Plots.Leaf}",1);
            if(resultDetails)
            {
                Label(173,218,600,"작물             출격        준 피해       받은 피해       사망       능력 발동 / 기여",0,Green);
                for(int k=0;k<4;k++)
                {
                    int y=242+k*25;
                    Label(173,y,99,Rules.crops[k].name,0);
                    Label(270,y,82,CropProduction(k).ToString(),0);
                    Label(351,y,89,Combat.DamageDealt[k].ToString("0"),0);
                    Label(440,y,101,Combat.DamageTaken[k].ToString("0"),0);
                    Label(541,y,62,Combat.CropDeaths[k].ToString(),0);
                    Label(603,y,177,$"{Combat.AbilityUses[k]}회 / {Combat.AbilityContribution[k]:0.#} {(k==0?"보호":"HP")}",0,RoleColors[k]);
                }
            }
            else
            {
                Label(172,222,618,$"출격 {CropProduction(0)+CropProduction(1)+CropProduction(2)+CropProduction(3)}기 · 최대 동시 {Combat.PeakAllies}기 · 최종 경작지",1);
                for(int i=0;i<8;i++)
                {
                    int x=173+(i%4)*152,y=252+(i/4)*32;
                    var cell=Plots.Cells[i];
                    Label(x,y,143,cell.Kind<0?$"{i+1} · {(Plots.IsAvailable(i)?"빈 밭":"잠김")}":$"{i+1} · {Rules.crops[cell.Kind].name} {Tiers[cell.Tier]}",0,cell.Kind<0?Green:RoleColors[cell.Kind]);
                }
            }
            ActionButton("resultDetails",172,379,298,40,resultDetails?"요약 / 최종 밭":"작물별 전투 요약",()=>resultDetails=!resultDetails);
            ActionButton("retry",483,379,298,40,"다시 준비",Prepare);
        }

        void DrawBoss()
        {
            foreach(var unit in Combat.Pawns)
            {
                if(unit.Kind!=16 || unit.Hp<=0)continue;
                Card(589,91,353,42);
                Label(599,90,332,$"왕갑각   {Mathf.CeilToInt(unit.Hp)} / {unit.MaxHp:0}",0);
                ColorRect(602,116,325,5,FieldDark);
                ColorRect(602,116,325*unit.Hp/unit.MaxHp,5,new Color32(192,99,77,255));
                break;
            }
        }
        void DrawCropIcon(Sprite sprite,float x,float y,float size)
        {
            var r=sprite.rect;
            var tex=sprite.texture;
            GUI.DrawTextureWithTexCoords(new Rect(x,y,size,size),tex,
                new Rect((r.x+19)/tex.width,(r.y+13)/tex.height,26/((float)tex.width),26/((float)tex.height)));
        }
        void DrawWorldHud()
        {
            for(int i=0;i<8;i++)
            {
                Vector2 at=Bed(i)+new Vector2(0,-.55f);
                if(!WorldViewport.Contains(WorldToScreen(at)))continue;
                Vector2 p=WorldHud(at);
                var cell=Plots.Cells[i];
                if(!Plots.IsAvailable(i))
                {
                    ColorRect(p.x-18,p.y-8,36,15,new Color32(96,69,51,205));
                    Label(p.x-17,p.y-13,34,Plots.AvailableFromWave(i)+"공세",0,Cream);
                    continue;
                }
                if(cell.Kind<0)
                {
                    ColorRect(p.x-3,p.y,6,2,FieldDark);
                    continue;
                }
                ColorRect(p.x-15,p.y,30,4,FieldDark);
                ColorRect(p.x-14,p.y+1,28*(float)cell.Progress,2,cell.Waiting||cell.Paused?Cream:CropColors[cell.Kind]);
                for(int j=0;j<=cell.Tier;j++)ColorRect(p.x-5+j*5,p.y+6,3,3,CropColors[cell.Kind]);
                if(cell.Paused)
                {
                    ColorRect(p.x-18,p.y-1,1,6,Cream);
                    ColorRect(p.x-16,p.y-1,1,6,Cream);
                }
                if(cell.Waiting)ColorRect(p.x-(cell.Paused?25:19),p.y,4,4,Cream);
                if(cell.Priority)
                {
                    ColorRect(p.x+16,p.y-1,3,2,Cream);
                    ColorRect(p.x+15,p.y+1,5,2,Cream);
                }
            }
            WorldLabel(new(Depot.x+1.8f,1.95f),"저장고");
            WorldLabel(new(Rally.x,1.95f),"출격 →");
            WorldLabel(new(20.5f,1.95f),"← 해충 침입");
            for(int i=floating.Count-1;i>=0;i--)
            {
                var popup=floating[i];
                float left=popup.expires-presentationTime;
                if(left<=0){floating.RemoveAt(i);continue;}
                Vector2 p=WorldHud(popup.at+(1-left)*.31f*Vector2.up);
                if(p.x<24 || p.x>887 || p.y<72 || p.y>413)continue;
                ColorRect(p.x-8,p.y-1,48,18,new Color(.14f,.21f,.17f,.84f));
                Label(p.x-7,p.y-3,46,popup.text,0,popup.shade);
            }
        }
    }
}
