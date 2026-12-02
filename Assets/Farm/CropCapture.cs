using System;
using System.Collections;
using System.IO;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace FarmCuisine
{
    [DefaultExecutionOrder(-600)]
    public sealed class CropCapture : MonoBehaviour
    {
        public static bool Active {get;private set;}
        public static bool Gallery {get;private set;}
        public static int CurrentFrame {get;private set;}
        public static DirectInput Input {get;private set;}
        CropStage stage;
        string mode, path;
        int duration, stride, frame, closing=-1, armedAt=-1;
        double nextCommand;
        bool dry, realtime;
        string frameLog, performanceLog;
        readonly List<(int from,int through)> ranges=new();
        readonly Queue<Action> events=new();
        readonly List<(float ms,int allies,int enemies)> frameTimes=new();
        Vector2 pointer, wardPoint;
        CropPolicy policy;
        int resultAt=-1, wardFrame=-1, wardStep;
        bool inputHeld, lossDrag;
        bool readySale, maxTier;
        int noviceFailurePlants;
        public static bool AttackDiagnostic {get;private set;}
        public static int DiagnosticCount {get;}=ReadDiagnosticCount();
        static int ReadDiagnosticCount()
        {
            var args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"-cropCapture");
            if(i<0 || i+1>=args.Length)return 0;
            return args[i+1] switch {"stress16"=>16,"stress20"=>20,"stress40"=>40,_=>0};
        }

        static string OutputPath(string[] args,string option)
        {
            int index=Array.IndexOf(args,option);
            return index>=0 && index+1<args.Length?args[index+1]:null;
        }

        void Start()
        {
            var args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"-cropCapture");
            if(i<0)return;
            mode=args[i+1];path=args[i+2];duration=int.Parse(args[i+3]);stride=int.Parse(args[i+4]);
            dry=Array.IndexOf(args,"-cropDry")>=0;
            realtime=Array.IndexOf(args,"-cropRealtime")>=0;
            frameLog=OutputPath(args,"-cropFrameLog");
            performanceLog=OutputPath(args,"-cropPerformanceLog");
            int rangeArg=Array.IndexOf(args,"-cropRanges");
            if(rangeArg>=0)
            {
                foreach(string spec in args[rangeArg+1].Split(','))
                {
                    string[] bounds=spec.Split('-');
                    ranges.Add((int.Parse(bounds[0]),int.Parse(bounds[1])));
                }
            }
            QualitySettings.vSyncCount=0;
            Application.targetFrameRate=realtime?60:-1;
            Application.runInBackground=true;
            if(!realtime)Time.captureFramerate=60;
            stage=GetComponent<CropStage>();
            pointer=new(Screen.width*.49f,Screen.height*.51f);
            Active=true;
            Gallery=mode=="gallery";
            AttackDiagnostic=mode=="attack";
            int variant=Array.IndexOf(args,"-cropVariant");
            string policyName=mode switch {"novice2"=>"novice2","novice-static"=>"novice-static",
                "novice"=>"novice","guided"=>"guided","line"=>"line","adapt"=>"adapt","adapt-static"=>"adapt-static",
                "carrot"=>"carrot","wheat"=>"wheat","focus"=>"focus","rush"=>"rush",_=>"wide"};
            policy=new CropPolicy(policyName,variant>=0?int.Parse(args[variant+1]):0);
            nextCommand=policy.FirstDecision;
            Directory.CreateDirectory(path);
            Debug.Log($"GPU_CROP {SystemInfo.graphicsDeviceType} {SystemInfo.graphicsDeviceName} mode={mode} screen={Screen.width}x{Screen.height} realtime={realtime} variant={policy.Variant}");
            StartCoroutine(Record());
        }

        void OnDestroy()=>Active=false;

        IEnumerator Record()
        {
            using var observations=frameLog==null?null:new StreamWriter(frameLog);
            observations?.WriteLine("frame,gameTime,match,phase,allies,enemies,width,height,view,scale");
            var end=new WaitForEndOfFrame();
            var watch=System.Diagnostics.Stopwatch.StartNew();
            for(int last=-1;frame<duration*60 && (closing<0 || frame<closing);)
            {
                yield return end;
                if(frame!=last)
                {
                    last=frame;
                    stage.Audio.CaptureFrame();
                    if(!dry && frame%stride==0 && CaptureThisFrame())
                    {
                        ScreenCapture.CaptureScreenshot(Path.Combine(path,$"frame_{frame:D05}.png"));
                        observations?.WriteLine(FormattableString.Invariant($"{frame},{stage.Combat.Time:F4},{stage.MatchNumber},{stage.State},{stage.Combat.AliveAllies},{stage.Combat.AliveEnemies},{Screen.width},{Screen.height},{stage.ViewWidth},{stage.PixelScale}"));
                    }
                }
                yield return null;
            }
            for(int i=0;i<6;i++)yield return null;
            stage.Audio.FinishCapture();
            if(frameTimes.Count>0)
            {
                if(performanceLog!=null)
                {
                    using var raw=new StreamWriter(performanceLog);
                    raw.WriteLine("unscaledDeltaTimeMs,allies,enemies");
                    foreach(var sample in frameTimes)raw.WriteLine(FormattableString.Invariant($"{sample.ms:R},{sample.allies},{sample.enemies}"));
                }
                frameTimes.Sort((a,b)=>a.ms.CompareTo(b.ms));double sum=0;
                foreach(var sample in frameTimes)sum+=sample.ms;
                Debug.Log($"PERFORMANCE denseFrames={frameTimes.Count} fps={frameTimes.Count*1000d/sum:F2} medianMs={frameTimes[frameTimes.Count/2].ms:F2} p95Ms={frameTimes[(int)((frameTimes.Count-1)*.95)].ms:F2} p99Ms={frameTimes[(int)((frameTimes.Count-1)*.99)].ms:F2}");
            }
            observations?.Flush();
            Debug.Log($"CAPTURE_CROP_DONE mode={mode} frames={frame} wall={watch.Elapsed.TotalSeconds:F3} stage={stage.State} match={stage.MatchNumber} clock={stage.Combat.Time:F2} scene={gameObject.scene.handle}");
            Application.Quit();
        }

        bool CaptureThisFrame()
        {
            if(ranges.Count==0)return true;
            foreach(var r in ranges)
                if(frame>=r.from && frame<=r.through)return true;
            return false;
        }

        void Update()
        {
            if(!Active)return;
            CurrentFrame=++frame;
            int allies=stage.Combat.AliveAllies;
            if(realtime && stage.State==CropStage.Phase.Battle && allies>=10 && allies<=20)
                frameTimes.Add((Time.unscaledDeltaTime*1000,allies,stage.Combat.AliveEnemies));
            Input=new DirectInput{point=pointer,primaryHeld=inputHeld};
            if(mode=="smoke" || Gallery)return;
            if(frame==72){Hud("start");return;}
            if(AttackDiagnostic)
            {
                const int first=105, span=252;
                int index=(frame-first)/span;
                if(frame>=first && index<12 && (frame-first)%span==0)
                {
                    stage.BeginAttackProbe(index/3,index%3);
                    Mark("attack-"+index);
                }
                return;
            }
            if(mode=="close" && CloseCamera())return;
            if(events.Count>0){events.Dequeue()();return;}
            if(mode=="close" && frame>=2090 && frame<2280)return;
            if(mode=="ui" || mode=="ui-resize" || mode=="camera"){Ui();return;}
            if(stage.State==CropStage.Phase.Result)
            {
                if(resultAt<0)
                {
                    resultAt=frame;
                    Mark(stage.Combat.Won?"win":"defeat");
                    inputHeld=false;
                }
                int elapsed=frame-resultAt;
                if(elapsed==18)Hud("resultDetails");
                if(elapsed==36)Hud("resultDetails");
                if((mode=="defeat" || mode=="novice-fail") && stage.MatchNumber==1)
                {
                    if(elapsed==68)Hud("retry");
                    return;
                }
                if(elapsed>=110)closing=frame+2;
                return;
            }
            if(resultAt>=0 && stage.State==CropStage.Phase.Preparation)
            {
                if(frame>resultAt+100)
                {
                    policy.Reset();
                    nextCommand=policy.FirstDecision;
                    Hud("start");
                    Mark("retry");
                    resultAt=-1;
                }
                return;
            }
            if(stage.State!=CropStage.Phase.Battle || DiagnosticCount>0)return;
            if((mode=="defeat" || mode=="novice-fail") && stage.MatchNumber==1)
            {
                if(mode=="novice-fail" && noviceFailurePlants<2 && stage.Combat.Time>=8+noviceFailurePlants*7)
                {
                    QueuePlant(noviceFailurePlants++,1);
                    return;
                }
                if(!lossDrag && stage.Combat.Hp<=15)
                {
                    lossDrag=true;
                    Down(Control("crop3"));
                    Mark("result-held");
                }
                return;
            }
            if((mode=="ward" || mode=="ward-miss") && Ward())return;
            if(mode=="sale-ready" && ExerciseReadySale())return;
            if(stage.Combat.Time<nextCommand)return;
            nextCommand=stage.Combat.Time+policy.Interval;
            var action=policy.Plan(stage.Rules,stage.Plots,stage.Combat.Wave,stage.Combat.Time);
            stage.ObservePolicyDecision(action.cell,action.order);
            if(action.cell<0)return;
            if(action.order<4)
            {
                QueuePlant(action.cell,action.order);
                events.Enqueue(() => {if(stage.Plots.Cells[action.cell].Kind==action.order)policy.Did(action.cell,action.order,stage.Combat.Time);});
            }
            else if(action.order==4)
            {
                int before=stage.Plots.Cells[action.cell].Tier;
                events.Enqueue(()=>World(action.cell));
                events.Enqueue(()=>Hud("plantGrow"));
                events.Enqueue(() => {if(stage.Plots.Cells[action.cell].Tier>before)policy.Did(action.cell,4,stage.Combat.Time);});
                events.Enqueue(()=>Key(KeyCode.Escape));
            }
            else if(action.order>=10)
            {
                events.Enqueue(()=>World(action.cell));
                events.Enqueue(()=>Hud("plantSell"));
                events.Enqueue(()=>Hud("plantSellConfirm"));
                QueuePlant(action.cell,action.order-10);
                events.Enqueue(() => {if(stage.Plots.Cells[action.cell].Kind==action.order-10)policy.Did(action.cell,action.order,stage.Combat.Time);});
            }
        }

        bool ExerciseReadySale()
        {
            if(!maxTier)
            {
                for(int i=0;i<stage.Plots.ActiveCount;i++)
                {
                    if(stage.Plots.Cells[i].Tier!=2)continue;
                    int slot=i;
                    maxTier=true;
                    events.Enqueue(()=>World(slot));
                    events.Enqueue(()=>Hud("plantGrow"));
                    events.Enqueue(()=>Mark("max-stage-disabled"));
                    events.Enqueue(()=>Key(KeyCode.Escape));
                    return true;
                }
            }
            if(!readySale && stage.Combat.AliveAllies>=stage.Rules.cap)
            {
                for(int i=0;i<stage.Plots.ActiveCount;i++)
                {
                    if(!stage.Plots.Cells[i].Waiting)continue;
                    int slot=i;
                    readySale=true;
                    events.Enqueue(()=>World(slot));
                    events.Enqueue(()=>Hud("plantSell"));
                    events.Enqueue(()=>Hud("plantSellConfirm"));
                    events.Enqueue(()=>Mark("ready-sale"));
                    return true;
                }
            }
            if(readySale && maxTier && closing<0)closing=frame+55;
            return false;
        }

        bool CloseCamera()
        {
            if(events.Count>0)return false;
            if(frame==2100 || frame==2120 || frame==2250)
            {
                Wheel(new Vector2(Screen.width*.5f,Screen.height*.44f),1);
                return true;
            }
            if(frame>=2130 && frame<2242){Set(new DirectInput{pan=Vector2.right});return true;}
            if(frame>=2255 && frame<2274){Set(new DirectInput{pan=new Vector2(1,-.85f)});return true;}
            if(frame==2350){Mark("camera-close");return true;}
            if(frame==2860){Key(KeyCode.Home);return true;}
            return false;
        }

        bool Ward()
        {
            if(wardStep==0 && stage.Combat.TryGetBossWarning(out var warning) &&
                warning.Key=="telegraph_rear" && warning.Duration>1.45f && stage.CanTargetWard)
            {
                wardStep=1;
                wardFrame=frame;
                wardPoint=mode=="ward"?warning.At:new Vector2(-14f,CropCombat.LaneY);
                Debug.Log(FormattableString.Invariant($"CAPTURE_WARD warning={warning.ActionId} mode={mode} frame={frame} t={stage.Combat.Time:F4}"));
                Key(KeyCode.F);
                return true;
            }
            if(wardStep==2 && frame==wardFrame+23){Key(KeyCode.F);return true;}
            if(wardStep!=1)return false;
            if(frame==wardFrame+7){Move(stage.WorldToScreen(wardPoint));Mark("ward-aim");}
            if(frame==wardFrame+12 && mode=="ward-miss")Click(stage.WorldToScreen(new Vector2(-10,7)));
            if(frame==wardFrame+20){Click(stage.WorldToScreen(wardPoint));Mark("ward-place");wardStep=2;}
            return true;
        }

        void Ui()
        {
            switch(frame)
            {
                case 88: Hud("hintClose"); break;
                case 95: Key(KeyCode.P); Mark("pause"); break;
                case 105: Click(UiPoint(75,278)); break;
                case 110: Hud("volMute"); break;
                case 114: Debug.Log($"CAPTURE_UI audio-muted={stage.Audio.Muted}"); break;
                case 118: Hud("volMute"); break;
                case 121: Debug.Log($"CAPTURE_UI audio-restored={!stage.Audio.Muted}"); break;
                case 125: Hud("resume"); break;
                case 155: Key(KeyCode.M); Mark("map"); break;
                case 170: Key(KeyCode.Home); break;
                case 177: Set(new DirectInput{pan=new Vector2(1,-1)}); Mark("keyboard-pan"); break;
                case 185: Key(KeyCode.Home); break;
                case 194: Hud("crop0"); Mark("short-click"); break;
                case 208: Key(KeyCode.Alpha4); break;
                case 210: World(0); Mark("legacy-key"); break;
                case 220: Key(KeyCode.F); break;
                case 230: Down(Control("crop0")); Mark("drag-start"); break;
                case 232: Move(Control("crop3")); break;
                case 240: Move(Target(0)); Mark("drag-valid"); break;
                case 244: Up(Target(0)); break;
                case 246: Mark("drag-commit"); break;
                case 265: Down(Control("crop1")); break;
                case 274: Move(Target(4)); Mark("drop-invalid"); break;
                case 280: Up(Target(4)); break;
                case 300: Down(Control("crop2")); break;
                case 311: Up(Target(0)); break;
                case 330: Down(Control("crop3")); break;
                case 341: Up(UiPoint(451,332)); break;
                case 356: Down(Control("crop1")); break;
                case 369: Up(UiPoint(480,28)); break;
                case 384: Down(Control("crop2")); break;
                case 395: Up(new Vector2(-40,Screen.height*.5f)); break;
                case 413: Down(Control("crop1")); break;
                case 420: Key(KeyCode.Escape); break;
                case 425: Up(Target(1)); break;
                case 442: Down(Control("crop2")); break;
                case 449: Cancel(); break;
                case 455: Up(Target(1)); break;
                case 465: Down(Control("crop2")); break;
                case 472: SimulateFocusLoss(); break;
                case 480: Up(Target(1)); break;
                case 490: Down(Control("crop2")); break;
                case 497: Key(KeyCode.P); break;
                case 504: Up(Target(1)); break;
                case 520: Hud("resume"); break;
                case 529: SetPoint(UiPoint(486,318)); Set(new DirectInput{dragHeld=true,drag=new Vector2(15,0)}); Mark("middle-pan"); break;
                case 535: Key(KeyCode.Home); break;
                case 539:
                    if(mode=="ui-resize")Down(Control("crop1"));
                    break;
                case 543:
                    if(mode=="ui-resize")Screen.SetResolution(1600,900,FullScreenMode.Windowed);
                    break;
                case 573:
                    if(mode=="ui-resize"){Up(Target(1));Mark("resize");}
                    break;
                case 578:
                    if(mode=="ui-resize")Down(Control("crop1"));
                    break;
                case 582:
                    if(mode=="ui-resize"){Up(new Vector2(7,Screen.height*.5f));Mark("letterbox");}
                    break;
                case 590: Wheel(Target(1),1); Mark("zoom"); break;
                case 612: QueuePlant(1,1); break;
                case 630: Key(KeyCode.Home); break;
                case 651: QueuePlant(2,2); break;
                case 682: QueuePlant(3,3); break;
                case 710: World(3); break;
                case 712: Mark("popup"); break;
                case 720: Hud("plantGrow"); Mark("grow-disabled"); break;
                case 737: Hud("plantSell"); Mark("sell-quote"); break;
                case 746: Hud("plantSellCancel"); Mark("sell-cancel"); break;
                case 760: Hud("plantSell"); break;
                case 772: Hud("plantSellConfirm"); break;
                case 774: Mark("sell"); break;
                case 785:
                    if(stage.Plots.Leaf>=stage.Rules.crops[3].cost[0] && stage.Plots.Leaf>=stage.Rules.crops[0].cost[1])World(0);
                    break;
                case 789:
                    if(stage.SelectedCell==0)Hud("plantGrow");
                    break;
                case 798: QueuePlant(3,3); break;
                case 820: Key(KeyCode.F); Mark("ward-mode"); break;
                case 840: Down(Control("crop2")); break;
                case 849: Up(UiPoint(510,333)); break;
                case 865: World(2); break;
                case 873: Key(KeyCode.R); break;
                case 890: Key(KeyCode.T); break;
                case 903: Key(KeyCode.Q); break;
                case 914: Key(KeyCode.E); break;
                case 928: Click(UiPoint(435,290)); break;
            }
            if(frame>2850 && frame<3400 && frame%60==0)
            {
                if(stage.Plots.Cells[3].Kind<0 && stage.Plots.Leaf>=stage.Rules.crops[3].cost[0])
                {
                    QueuePlant(3,3);
                    events.Enqueue(()=>Mark("replant"));
                }
                else
                {
                    var cell=stage.Plots.Cells[0];
                    if(cell.Kind>=0 && cell.Tier<2 && stage.Plots.Leaf>=stage.Rules.crops[cell.Kind].cost[cell.Tier+1])
                    {
                        events.Enqueue(()=>World(0));
                        events.Enqueue(()=>Hud("plantGrow"));
                        events.Enqueue(()=>Mark("grow"));
                    }
                }
            }
        }

        void QueuePlant(int slot,int crop)
        {
            events.Enqueue(()=>Down(Control("crop"+crop)));
            events.Enqueue(()=>Move(Vector2.Lerp(Control("crop"+crop),Target(slot),.45f)));
            events.Enqueue(()=>Move(Target(slot)));
            events.Enqueue(()=>Up(Target(slot)));
        }

        Vector2 UiPoint(float x,float y)
        {
            float scale=Mathf.Min(Screen.safeArea.width/960f,Screen.safeArea.height/540f);
            return Screen.safeArea.center+new Vector2(x-480,270-y)*scale;
        }

        Vector2 Control(string name)=>stage.TryControl(name,out var at)?at:new Vector2(-20,-20);
        Vector2 Target(int slot)=>stage.WorldToScreen(stage.Targets["bed"+slot].center);
        void Hud(string name)=>Click(Control(name));
        void World(int slot)=>Click(Target(slot));
        void Down(Vector2 at){SetPoint(at);inputHeld=true;Set(new DirectInput{primaryDown=true,primaryHeld=true});}
        void Up(Vector2 at){SetPoint(at);inputHeld=false;Set(new DirectInput{primaryUp=true});}
        void Click(Vector2 at){SetPoint(at);inputHeld=false;Set(new DirectInput{primaryDown=true,primaryUp=true});}
        void Move(Vector2 at){SetPoint(at);Set(new DirectInput{primaryHeld=inputHeld});}
        void Wheel(Vector2 at,float dir){SetPoint(at);Set(new DirectInput{wheel=dir});}
        void Key(KeyCode key){Set(new DirectInput{key=key,primaryHeld=inputHeld});if(key==KeyCode.Escape || key==KeyCode.P)inputHeld=false;}
        void Cancel(){Set(new DirectInput{cancel=true,primaryHeld=inputHeld});inputHeld=false;}
        void SimulateFocusLoss(){Set(new DirectInput{focusLost=true,primaryHeld=inputHeld});inputHeld=false;}
        void SetPoint(Vector2 at)=>pointer=at;
        void Set(DirectInput input){input.point=pointer;Input=input;}
        void Mark(string id)=>
            Debug.Log(FormattableString.Invariant($"CAPTURE_CASE id={id} frame={frame} width={Screen.width} height={Screen.height} view={stage.ViewWidth} scale={stage.PixelScale} t={stage.Combat.Time:F4}"));
    }
}
