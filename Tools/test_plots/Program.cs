using System;
using FarmCuisine;
class PlotChecks
{
    static void Check(bool result, string label) { if (!result) throw new Exception(label); }
    static void Main()
    {
        var rules = new CropRules { initial=80, crops=new [] {new CropType {cost=new[]{24,32,52},
            stages=new[]{new CropTier{produceSeconds=12},new CropTier{produceSeconds=9},new CropTier{produceSeconds=7}}}}};
        var plots = new CropPlots(rules);
        Check(!plots.Plant(0,0) && plots.Leaf==0, "preparation has no planting");
        plots.Start();
        Check(plots.Plant(0,0) && plots.Leaf==56 && plots.Cells[0].Tier==0,"seed must cost 24 and begin at stage one");
        Check(!plots.Plant(0,0) && plots.Leaf==56, "same cell cannot debit twice");
        int launched=0;
        bool Launch(int i,int crop,int stage) { launched++;return true; }
        plots.Tick(6,Launch);
        Check(plots.Grow(0) && plots.Leaf==24 && Math.Abs(plots.Cells[0].Progress-.5)<.001, "growth preserves progress");
        Check(!plots.Grow(0) && plots.Leaf==24, "cannot spend unavailable leaves");
        plots.Tick(4.49f,Launch);
        Check(launched==0,"early production");
        plots.Tick(.02f,Launch);
        Check(launched==1,"stage two deploys once");
        plots.Tick(18,(a,b,c)=>false);
        Check(plots.Cells[0].Waiting,"cap waiting");
        plots.Tick(.01f,Launch);
        Check(launched==2,"one completion kept while saturated");
        plots.Reset();
        Check(plots.Leaf==0 && plots.Cells[0].Kind==-1,"reset");
        plots.Start();
        Check(plots.Plant(0,0) && plots.Plant(1,0),"prepare two equal completion times");
        plots.Tick(12,(a,b,c)=>false);
        Check(plots.Cells[0].Waiting && plots.Cells[1].Waiting,"two same-step completions");
        var order=new System.Collections.Generic.List<int>();
        plots.Tick(.01f,(a,b,c)=>{if(order.Count==1)return false;order.Add(a);return true;});
        plots.Tick(.01f,(a,b,c)=>{order.Add(a);return true;});
        Check(order.Count==2 && order[0]==0 && order[1]==1,"FIFO at capacity");
        plots.Reward(100);
        Check(plots.Grow(0) && plots.Grow(0) && !plots.Grow(0),"three stages only");
        plots.Finish();
        Check(!plots.Plant(2,0),"results stop planting");
        VerifyManagement();
        VerifyJobObservations();
        VerifySale();
        Console.WriteLine("Plot economy, proportional growth, locks, exact sale and fair deployment pass");
    }

    static void VerifySale()
    {
        var rules=new CropRules{initial=100,saleRefundPercent=40,crops=new[]{new CropType{cost=new[]{24,31,43},stages=Stages()}}};
        var plots=new CropPlots(rules);
        var jobs=new System.Collections.Generic.List<string>();
        plots.JobObserved+=(action,slot,cell,reason)=>jobs.Add($"{action}:{slot}:{cell.ReadyOrder}:{reason}");
        Check(!plots.TrySell(0,out _),"preparation cannot sell");
        plots.Start();
        Check(!plots.TrySell(4,out _) && !plots.TrySell(0,out _),"locked and empty sale rejected");
        Check(plots.Plant(0,0) && plots.Grow(0),"55 leaves invested");
        plots.Tick(10,(i,c,t)=>false,()=>"ALLY_CAP");
        Check(plots.TryQuoteSale(0,out var quote) && quote.Refund==22 && quote.WasWaiting && quote.Investment==55 && plots.Leaf==45,
            "quote is exact and read only");
        Check(plots.TrySell(0,out var sale) && sale.Refund==22 && plots.Leaf==67,"exact refund");
        Check(jobs.Count==3 && jobs[2]=="CANCELLED:0:1:SOLD","ready job ends once");
        Check(!plots.TrySell(0,out _) && plots.Refunded==22,"repeated sale cannot create leaves");
        Check(plots.Plant(0,0) && !plots.Cells[0].Waiting && plots.Cells[0].Progress==0 && plots.Cells[0].Tier==0,
            "replant starts a fresh seed and job");
        Check(plots.Leaf==rules.initial+plots.Earned+plots.Refunded-plots.Spent,"sale/replant ledger balances");
        plots.Finish();
        Check(!plots.TrySell(0,out _),"result cannot sell");
    }

    static void VerifyJobObservations()
    {
        var rules=new CropRules{initial=80,crops=new[]{new CropType{cost=new[]{20,28,60},stages=Stages()}}};
        var plots=new CropPlots(rules);
        var observed=new System.Collections.Generic.List<string>();
        plots.JobObserved+=(action,i,cell,reason)=>observed.Add($"{action}/{i}/{cell.ReadyOrder}/{cell.Tier}/{reason}");
        plots.Start();
        Check(plots.Plant(0,0) && plots.Plant(1,0),"telemetry plants two beds");
        plots.Tick(10,(i,c,t)=>false,()=>"ALLY_CAP");
        Check(plots.Grow(0) && plots.TogglePause(1),"growth and pause while ready");
        plots.Tick(1,(i,c,t)=>false,()=>"SPAWN_BLOCKED");
        plots.Tick(1,(i,c,t)=>true);
        plots.Finish();
        var expected=new[]{
            "READY/0/1/0/", "READY/1/2/0/",
            "BLOCKED/0/1/0/ALLY_CAP", "BLOCKED/1/2/0/ALLY_CAP",
            "REASON_CHANGED/1/2/0/PLOT_PAUSED", "REASON_CHANGED/0/1/1/SPAWN_BLOCKED",
            "DEPLOYED/0/1/1/", "CANCELLED/1/2/0/MATCH_RESULT"
        };
        Check(string.Join("|",observed)==string.Join("|",expected),string.Join("|",observed));
    }

    static void VerifyManagement()
    {
        var rules = new CropRules
        {
            initial=80,
            crops=new []
            {
                new CropType {cost=new[]{24,32,62},stages=Stages()},
                new CropType {cost=new[]{20,28,60},stages=Stages()},
                new CropType {cost=new[]{30,36,70},stages=Stages()},
            }
        };
        var plots=new CropPlots(rules);
        plots.Start();
        Check(plots.ActiveCount==4 && !plots.Plant(4,0) && plots.Leaf==80,"initial locks cost nothing");
        plots.UnlockForWave(3);
        Check(plots.ActiveCount==6 && plots.IsAvailable(5) && !plots.IsAvailable(6),"third wave unlocks middle cells");
        plots.UnlockForWave(5);
        plots.UnlockForWave(1);
        Check(plots.ActiveCount==8,"late unlocks are monotone");
        Check(plots.Plant(0,0) && plots.Plant(1,1) && plots.Plant(2,2),"plant fixtures");
        plots.Tick(4,(i,c,s)=>true);
        double partial=plots.Cells[0].Progress;
        Check(plots.TryQuote(0,2,out var quote) && quote.Refund==6 && quote.Net==24,"replacement quote");
        Check(!plots.TryReplace(0,2,out _) && plots.Leaf==6 && plots.Cells[0].Kind==0 &&
            plots.Cells[0].Progress==partial && plots.Refunded==0,"unaffordable quote is atomic");
        Check(!plots.TryReplace(0,0,out _),"cannot reset a crop by replacing it with itself");
        plots.Reward(150);
        Check(plots.Grow(0) && plots.Grow(0),"grow crop before replacing");
        plots.Tick(20,(i,c,s)=>false);
        Check(plots.Cells[0].Waiting,"old crop has a completed production");
        Check(plots.TryReplace(0,1,out var receipt) && receipt.Refund==36 && receipt.Net==12 && receipt.WasWaiting &&
            receipt.NewTier==1 && receipt.FirstDeploymentSeconds==9 &&
            plots.Cells[0].Kind==1 && plots.Cells[0].Tier==1 && plots.Cells[0].Progress==0 && !plots.Cells[0].Waiting,
            "mature exchange transfers a sprout, consumes old completion and charges at least 12");
        Check(plots.Leaf==rules.initial+plots.Earned-plots.Spent+plots.Refunded &&
            plots.Refunded==36,"refund is accounted once");
        Check(!plots.TryReplace(0,1,out _),"repeated confirmation does not issue a refund");
        Check(plots.TryQuote(0,0,out var second) && second.Refund==12 && second.NewTier==0,
            "new crop carries its own purchase cost only");

        plots.Start();
        Check(plots.Plant(0,1) && plots.Plant(1,1) && plots.Plant(2,1) && plots.Plant(3,1),"fairness fixtures");
        plots.Tick(10,(i,c,s)=>false);
        Check(plots.TogglePause(1) && plots.TogglePriority(1) && plots.TogglePriority(2) &&
            plots.TogglePriority(3),"pause and rank chosen beds");
        var sequence=new System.Collections.Generic.List<int>();
        plots.Tick(.1f,(i,c,s)=>{sequence.Add(i);return true;});
        Check(sequence.Count==3 && sequence[0]==2 && sequence[1]==3 && sequence[2]==0,
            "two preferred deployments then a normal one");
        Check(plots.Cells[1].Waiting && plots.Cells[1].Progress==1,"pause retains one completed crop");
        Check(plots.TogglePause(1),"resume keeps waiting position");
        plots.Tick(.1f,(i,c,s)=>{sequence.Add(i);return true;});
        Check(sequence.Count==4 && sequence[3]==1 && !plots.Cells[1].Waiting,"resumed crop deploys once");
        Check(plots.TogglePause(1),"pause ongoing production");
        var progress=plots.Cells[1].Progress;
        plots.Tick(25,(i,c,s)=>true);
        Check(plots.Cells[1].Progress==progress && !plots.Cells[1].Waiting,
            "paused production accumulates neither progress nor escrow");
        plots.Reset();
        Check(plots.ActiveCount==4 && plots.Leaf==0 && plots.Refunded==0 &&
            !plots.Cells[1].Paused && !plots.Cells[1].Priority,"reset management and ledger");
    }

    static CropTier[] Stages()=>new[]{new CropTier{produceSeconds=10},
        new CropTier{produceSeconds=9},new CropTier{produceSeconds=8}};
}
