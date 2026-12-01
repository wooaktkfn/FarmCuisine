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
        public static DirectInput Input {get;private set;}
        CropStage stage;
        string mode, path;
        int duration, stride, frame, closing=-1, armedAt=-1;
        double nextCommand;
        bool dry, realtime;
        string frameLog, performanceLog;
        readonly List<(int from,int through)> ranges=new();
        Vector2 pointer;
        int pending=-1,pendingCell=-1, resetAt=-1;
        CropPolicy policy;
        int orderStep,confirmFrame;
        int wardTestFrame=-1;
        Vector2 wardTestTarget,dragStartCamera;
        bool wardTestDone;
        readonly List<float> frameTimes=new();
        public static int DiagnosticCount {get;}=ReadDiagnosticCount();
        static int ReadDiagnosticCount()
        {
                var args=Environment.GetCommandLineArgs();
                int i=Array.IndexOf(args,"-cropCapture");
                if(i<0 || i+1>=args.Length)return 0;
            return args[i+1]=="stress16"?16:args[i+1]=="stress40"?40:0;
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
            int variant=Array.IndexOf(args,"-cropVariant");
            policy=new CropPolicy(mode,variant>=0?int.Parse(args[variant+1]):0);
            Directory.CreateDirectory(path);
            Debug.Log($"GPU_CROP {SystemInfo.graphicsDeviceType} {SystemInfo.graphicsDeviceName} mode={mode} screen={Screen.width}x{Screen.height} realtime={realtime} variant={policy.Variant}");
            StartCoroutine(Record());
        }

        void OnDestroy()=>Active=false;

        IEnumerator Record()
        {
            using var observations=frameLog==null?null:new StreamWriter(frameLog);
            observations?.WriteLine("frame,gameTime,match,phase,allies,enemies");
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
                        observations?.WriteLine(FormattableString.Invariant($"{frame},{stage.Combat.Time:F4},{stage.MatchNumber},{stage.State},{stage.Combat.AliveAllies},{stage.Combat.AliveEnemies}"));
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
                    raw.WriteLine("unscaledDeltaTimeMs");
                    foreach(float ms in frameTimes)raw.WriteLine(ms.ToString("R",CultureInfo.InvariantCulture));
                }
                frameTimes.Sort();double sum=0;
                foreach(float ms in frameTimes)sum+=ms;
                Debug.Log($"PERFORMANCE denseFrames={frameTimes.Count} fps={frameTimes.Count*1000d/sum:F2} medianMs={frameTimes[frameTimes.Count/2]:F2} p95Ms={frameTimes[(int)((frameTimes.Count-1)*.95)]:F2} p99Ms={frameTimes[(int)((frameTimes.Count-1)*.99)]:F2}");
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
            if(realtime && stage.State==CropStage.Phase.Battle && stage.Combat.AliveAllies>=20)
                frameTimes.Add(Time.unscaledDeltaTime*1000);
            Input=new DirectInput{point=pointer};
            if(mode=="smoke" || Gallery){frame++;return;}
            if(frame==35)
            {
                if(Target("bed5"))Click(pointer);
            }
            if(frame==72)Hud("start");
            if(mode=="camera")
            {
                if(frame==95)Hud("pause");
                if(frame==103)Click(UiPoint(75,276));
                if(frame==111)Key(KeyCode.F);
                if(frame==112)Debug.Log($"CAPTURE_UI pause retained={stage.Paused} leaf={stage.Plots.Leaf} selected={stage.SelectedCell}");
                if(frame==116)Hud("volMute");
                if(frame==117)Debug.Log($"CAPTURE_UI audio-muted={stage.Audio.Muted}");
                if(frame==121)Hud("volMute");
                if(frame==122)Debug.Log($"CAPTURE_UI audio-restored={!stage.Audio.Muted}");
                if(frame==145)Hud("resume");
                if(frame>=160 && frame<219)Pan(Vector2.right);
                if(frame==242)Key(KeyCode.Home);
                if(frame==265)Key(KeyCode.M);
                if(frame==285 && Target("bed0"))Click(pointer);
                if(frame==310)Key(KeyCode.Home);
                if(frame==330)SetWheel(1);
                if(frame==340 && Target("bed0"))Click(pointer);
                if(frame==360)Key(KeyCode.Home);
                if(frame==382 && Screen.width!=1920)Key(KeyCode.M);
                if(frame==390 && Screen.width!=1920)Click(new Vector2(8,Screen.height*.48f));
                if(frame==400 && Screen.width!=1920)Key(KeyCode.M);
                if(frame==410)Click(UiPoint(15,529));
                if(frame==422)Click(UiPoint(480,260));
                if(frame==432)Key(KeyCode.Alpha1);
                if(frame==453 && Target("bed0"))Click(pointer);
                if(frame==471 && Target("bed1"))Click(pointer);
                if(frame==489 && Target("bed1"))Click(pointer);
                if(frame==495)Key(KeyCode.E);
                if(frame==501 && Target("bed6"))Click(pointer);
                if(frame==507)Key(KeyCode.E);
                if(frame==515)Hud("bed0");
                if(frame==522)Key(KeyCode.T);
                if(frame==530)Hud("production");
                if(frame==538)Hud("priority");
                if(frame==545){Hud("priority");Key(KeyCode.T);}
                if(frame==546)Debug.Log($"CAPTURE_UI simultaneous selected={stage.SelectedCell} paused={stage.Plots.Cells[0].Paused} priority={stage.Plots.Cells[0].Priority}");
                if(frame==550)Hud("replace");
                if(frame==555)Hud("replace1");
                if(frame==560)Key(KeyCode.Escape);
                if(frame==568){if(stage.TryControl("bed0",out var plot))pointer=plot;SetWheel(1);}
                if(frame==578)
                {
                    dragStartCamera=stage.CameraPosition;
                    if(stage.TryControl("bed0",out var plot))pointer=plot;
                    SetDrag(new Vector2(120,0));
                }
                if(frame==579){pointer=UiPoint(480,260);SetDrag(new Vector2(120,0));}
                if(frame==580)Debug.Log($"CAPTURE_UI drag-crossing-stable={(dragStartCamera-stage.CameraPosition).sqrMagnitude<.0001f}");
                if(frame==585)Key(KeyCode.F);
                if(frame==590 && stage.TryControl("grow",out var disabledGrow))Click(disabledGrow);
                if(frame==597)Key(KeyCode.Q);
                if(frame>=606 && frame<650 && stage.TryControl("replace",out var tip))
                    Input=new DirectInput{point=tip};
                if(frame==658)Hud("map");
                if(frame==669)Hud("home");
                if(frame==675)Click(new Vector2(-20,Screen.height*.4f));
            }

            if(mode=="camera-resize")
            {
                if(frame==95)Screen.SetResolution(1600,900,FullScreenMode.Windowed);
                if(frame>95 && frame<190 && Screen.width==1600 && armedAt<0)
                {
                    armedAt=frame;
                    Hud("bed0");
                    Debug.Log($"CAPTURE_RESIZE_REQUEST width={Screen.width} height={Screen.height} scale={stage.PixelScale}");
                }
                if(armedAt>=0 && frame==armedAt+1)
                    Debug.Log($"CAPTURE_RESIZE_RESULT selected={stage.SelectedCell} width={Screen.width} height={Screen.height}");
                if(frame==200)Key(KeyCode.Alpha2);
            }

            if(mode=="close")
            {
                if(frame==2100 || frame==2120 || frame==2250)
                {
                    pointer=new(Screen.width*.5f,Screen.height*.44f);
                    var sample=Input;sample.point=pointer;Input=sample;SetWheel(1);
                }
                if(frame>=2130 && frame<2242)Pan(Vector2.right);
                if(frame>=2255 && frame<2274)Pan(new Vector2(1,-.85f));
                if(frame==2860)Key(KeyCode.Home);
            }
            if(stage.State==CropStage.Phase.Result)
            {
                if(armedAt<0)armedAt=frame;
                if(mode=="defeat" && stage.MatchNumber==1 && frame==armedAt+150)
                {
                    Hud("retry");
                    resetAt=frame+55;
                    armedAt=-1;
                }
                else if(mode!="defeat" && closing<0)closing=frame+220;
                if(mode!="defeat" && frame==armedAt+118 && stage.TryControl("resultDetails",out var detail))
                    Click(detail);
            }
            else if(resetAt==frame)
            {
                Hud("start");nextCommand=0;pending=-1;
                policy.Reset();
            }
            bool wardInput=(mode=="ward" || mode=="ward-miss") && WardInput();
            if(!wardInput && mode!="camera-resize" && DiagnosticCount==0 && stage.State==CropStage.Phase.Battle && !stage.Paused &&
                (mode!="defeat" || stage.MatchNumber>1) && (mode!="camera" || frame>=680) && (mode!="close" || frame<2100 || frame>2860))
                Orders();
            frame++;
        }

        bool WardInput()
        {
            if(wardTestDone || stage.State!=CropStage.Phase.Battle || stage.Paused)return false;
            if(wardTestFrame<0)
            {
                if(armedSelection>=0 || pending>=0 || !stage.CanTargetWard ||
                   !stage.Combat.TryGetBossWarning(out var alert) || alert.Duration>1.45f ||
                   alert.Duration<.72f)return false;
                wardTestFrame=frame;
                wardTestTarget=mode=="ward"?alert.At:new Vector2(alert.At.x>0?-9f:13f,CropCombat.LaneY);
                pointer=stage.WorldToScreen(wardTestTarget);
                Input=new DirectInput{point=pointer};
                OpenWard();
                Debug.Log($"CAPTURE_WARD aim={mode} action={alert.ActionId} targetX={wardTestTarget.x:F2} targetY={wardTestTarget.y:F2} t={stage.Combat.Time:F2} frame={frame}");
                return true;
            }
            int elapsedFrames=frame-wardTestFrame;
            if(elapsedFrames==3){Key(KeyCode.Escape);return true;}
            if(elapsedFrames==4){OpenWard();return true;}
            if(elapsedFrames==5 && stage.WardTargeting)
            {
                Click(stage.WorldToScreen(new Vector2(3,3)));
                return true;
            }
            if(elapsedFrames<15)
            {
                pointer=stage.WorldToScreen(wardTestTarget);
                Input=new DirectInput{point=pointer};
                return true;
            }
            if(elapsedFrames==15){Click(stage.WorldToScreen(wardTestTarget));return true;}
            if(elapsedFrames==16){Key(KeyCode.F);return true;}
            wardTestDone=true;
            return false;
        }

        void OpenWard()
        {
            if(mode=="ward-miss")Hud("support");
            else Key(KeyCode.F);
        }

        static Vector2 UiPoint(float x,float y)
        {
            var area=Screen.safeArea;
            float scale=Mathf.Min(area.width/960f,area.height/540f);
            return area.center+new Vector2(x-480f,270f-y)*scale;
        }

        void Orders()
        {
            double now=stage.Combat.Time;
            if(armedSelection==frame)
            {
                Click(pointer); pending=orderedKind; armedSelection=-1; orderStep=0; return;
            }
            if(pending>=0)
            {
                if(stage.SelectedCell!=pendingCell)
                    throw new InvalidOperationException("Capture selection failed for "+pendingCell);
                if(pending>=10)
                {
                    if(orderStep==0){Hud("replace");orderStep++;return;}
                    if(orderStep==1){Hud("replace"+(pending-10));orderStep++;confirmFrame=frame+42;return;}
                    if(frame<confirmFrame)return;
                    Hud("replaceConfirm");
                }
                else if(pending==6)Key(KeyCode.T);
                else if(pending==5)Hud("priority");
                else if(pending==4)
                {
                    if(pendingCell%2==0 && stage.TryControl("grow",out var change))Click(change);
                    else Key(KeyCode.E);
                }
                else if(pendingCell%2==0 && stage.TryControl("crop"+pending,out var plant))Click(plant);
                else Key((KeyCode)((int)KeyCode.Alpha1+pending));
                policy.Did(pendingCell,pending,now);
                Debug.Log($"INPUT_ORDER slot={pendingCell} command={pending} t={now:F2}");
                pending=-1;
                return;
            }
            if(now<nextCommand)return;
            nextCommand=now+policy.Interval;
            var plan=policy.Plan(stage.Rules,stage.Plots,stage.Combat.Wave,now);
            stage.ObservePolicyDecision(plan.cell,plan.order);
            if(plan.cell<0)return;
            if(!Target("bed"+plan.cell))
            {
                if(!stage.TryControl("bed"+plan.cell,out var at)){Key(KeyCode.Home);return;}
                pointer=at;
            }
            Input=new DirectInput{point=pointer,cancel=true};
            pendingCell=plan.cell;
            armedSelection=frame+1;
            orderedKind=plan.order;
        }

        int armedSelection=-1,orderedKind;

        void Pan(Vector2 direction){var i=Input;i.pan=direction;Input=i;}
        void Key(KeyCode key){var i=Input;i.key=key;Input=i;}
        void SetWheel(float value){var i=Input;i.point=pointer;i.wheel=value;Input=i;}
        void SetDrag(Vector2 value){var i=Input;i.point=pointer;i.drag=value;i.dragHeld=true;Input=i;}
        void Click(Vector2 at){pointer=at;var i=Input;i.point=at;i.click=true;Input=i;}
        void Hud(string id)
        {
            if(!stage.TryControl(id,out var at))throw new InvalidOperationException("Capture missing control "+id);
            Click(at);
        }
        bool Target(string id)
        {
            if(!stage.TryTarget(id,out var at))return false;
            pointer=at;return true;
        }
    }
}
