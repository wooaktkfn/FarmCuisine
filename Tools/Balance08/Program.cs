using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using FarmCuisine;

var culture=CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture=culture;
var ruleFile=args.Length>0?args[0]:"Assets/Resources/Crop07/Rules.json";
var options=new JsonSerializerOptions{IncludeFields=true,WriteIndented=true};
var ruleBytes=File.ReadAllBytes(ruleFile);
var ruleSha=Convert.ToHexString(SHA256.HashData(ruleBytes)).ToLowerInvariant();
using var ruleReader=new StreamReader(new MemoryStream(ruleBytes));
var rules=JsonSerializer.Deserialize<CropRules>(ruleReader.ReadToEnd(),options);
var policies=args.Length>2?args[2].Split(','):new[]{"wide","line","rush","focus","adapt","carrot","wheat","empty"};
var results=new List<object>();
using var raw=args.Length>3?File.CreateText(args[3]):null;
int match=0;
foreach(var name in policies)
for(int variant=0;variant<(name=="empty"?1:3);variant++)
{
    var plots=new CropPlots(rules);
    plots.Start();
    var policy=new CropPolicy(name=="adapt-emergency"?"adapt":name,variant);
    var investments=new List<object>();
    var samples=new List<object>();
    var clock=new List<double>();
    var cueCounts=new Dictionary<string,int>();
    var rewarded=new HashSet<int>();
    var starts=new double[rules.waves.Length];
    var ends=new double[rules.waves.Length];
    int produced=0,waiting=0;
    double firstDeploy=-1,next=variant*.04,firstMature=-1,emergencyAt=275;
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
    int due=-1;
    for(int step=0;step<60*460 && !combat.Won && !combat.Lost;step++)
    {
        if(step==due)
        {
            var (cell,order)=pending;
            var before=plots.Cells[cell];
            int prior=before.Kind,startLeaf=plots.Leaf;
            bool ok=order switch{4=>plots.Grow(cell),5=>plots.TogglePriority(cell),6=>plots.TogglePause(cell),
                >=10=>plots.TryReplace(cell,order-10,out _),_=>plots.Plant(cell,order)};
            if(ok)
            {
                policy.Did(cell,order,combat.Time);clock.Add(combat.Time);
                investments.Add(new{t=Math.Round(combat.Time,2),cell,order,prior,kind=before.Kind,tier=before.Tier+1, delta=plots.Leaf-startLeaf});
                if(before.Tier==2 && firstMature<0)firstMature=combat.Time;
            }
            due=-1;
        }
        else if(due<0 && combat.Time>=next && name!="empty")
        {
            next=combat.Time+policy.Interval;
            pending=policy.Plan(rules,plots,combat.Wave,combat.Time);
            telemetry?.Decision(pending.cell,pending.order);
            if(pending.cell>=0)due=step+(pending.order>=10?47:3);
        }
        if(name=="adapt-emergency" && combat.Time>=emergencyAt && combat.AliveAllies<rules.cap &&
           !(combat.Won || combat.Lost))
        {
            for(int c=0;c<plots.ActiveCount;c++)
            {
                var cell=plots.Cells[c];
                if(cell.Progress<.48 || cell.Progress>.92 || !plots.ProbeExpedite(c,14))continue;
                emergencyAt=combat.Time+25;clock.Add(combat.Time);
                investments.Add(new{t=Math.Round(combat.Time,2),cell=c,order=20,kind=cell.Kind,tier=cell.Tier+1,delta=-14});
                break;
            }
        }
        combat.Tick(1f/60);
        if(!combat.Won && !combat.Lost)
            plots.Tick(1f/60,(i,type,tier)=>{
                if(!combat.Deploy(type,tier)){waiting++;return false;}
                produced++;if(firstDeploy<0)firstDeploy=combat.Time;return true;
            },blockReason);
        if(!combat.Won && !combat.Lost)telemetry?.Sample();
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
        longestOrderGap=Math.Round(idle,2),longestQuietWaveGap=Math.Round(quiet,2),starts,ends, investments,samples,cueCounts});
    Console.WriteLine($"{name,-7} {variant} {status,-7} t={combat.Time:F2} hp={combat.Hp:F0} kills={combat.Kills} leaf={plots.Leaf} idle={idle:F1} quiet={quiet:F1} ops={string.Join("/",regions)} layout={layout}");
}
if(args.Length>1)
{
    File.WriteAllText(args[1],JsonSerializer.Serialize(results,options));
}
