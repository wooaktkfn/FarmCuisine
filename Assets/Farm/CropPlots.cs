using System;

namespace FarmCuisine
{
    public sealed class CropPlot
    {
        public int Kind=-1, Tier;
        public double Progress;
        public bool Waiting, Paused, Priority;
        public int Investment {get;internal set;}
        internal long ReadyOrder;
        internal string BlockReason;
    }

    public readonly struct CropSale
    {
        public readonly int Kind, Tier, Investment, Refund;
        public readonly double LostProgress;
        public readonly bool WasWaiting;

        internal CropSale(CropPlot cell,int refundPercent)
        {
            Kind=cell.Kind; Tier=cell.Tier; Investment=cell.Investment;
            Refund=Investment*Math.Clamp(refundPercent,0,100)/100;
            LostProgress=cell.Progress; WasWaiting=cell.Waiting;
        }
    }

    public readonly struct CropReplacement
    {
        public readonly int PreviousKind, PreviousTier, NewTier, Cost, Refund;
        public readonly float FirstDeploymentSeconds;
        public readonly double LostProgress;
        public readonly bool WasWaiting;
        public int Net=>Cost-Refund;

        internal CropReplacement(CropPlot crop,CropType replacement,CropRules rules)
        {
            PreviousKind=crop.Kind;
            PreviousTier=crop.Tier;
            NewTier=crop.Tier==2?1:0;
            FirstDeploymentSeconds=replacement.stages[NewTier].produceSeconds;
            Cost=replacement.cost[0]+(NewTier==1?replacement.cost[1]:0);
            Refund=NewTier==1
                ?Math.Min(crop.Investment*rules.matureReplacementCreditPercent/100,Math.Max(0,Cost-rules.matureReplacementMinCost))
                :crop.Investment/4;
            LostProgress=crop.Progress;
            WasWaiting=crop.Waiting;
        }
    }

    public sealed class CropPlots
    {
        readonly CropRules rules;
        const int PriorityLimit=2;
        long nextReadyOrder;
        int priorityStreak;
        public readonly CropPlot[] Cells = new CropPlot[8];
        public int Leaf {get;private set;}
        public int Earned {get;private set;}
        public int Spent {get;private set;}
        public int Refunded {get;private set;}
        public int ActiveCount {get;private set;}=4;
        public bool Live {get;private set;}
        internal event Action<string,int,CropPlot,string> JobObserved;
        internal event Action<string,int,int,int,double> EconomyObserved;

        public CropPlots(CropRules rules)
        {
            this.rules=rules;
            for(int i=0;i<Cells.Length;i++)Cells[i]=new CropPlot();
        }

        public void Reset()
        {
            Finish("RESET");
            nextReadyOrder=0;
            priorityStreak=0;
            Live=false; Leaf=0; Earned=0; Spent=0; Refunded=0; ActiveCount=4;
            foreach(var cell in Cells)
            {
                cell.Kind=-1; cell.Tier=0; cell.Investment=0;
                ResetProduction(cell);
                cell.Paused=false; cell.Priority=false;
            }
        }

        public void Start(){Reset(); Live=true; Leaf=rules.initial;}
        public void Finish(string reason="MATCH_RESULT")
        {
            if(Live && JobObserved!=null)
                for(int i=0;i<ActiveCount;i++)
                    if(Cells[i].Waiting)JobObserved("CANCELLED",i,Cells[i],reason);
            Live=false;
        }
        public bool IsAvailable(int i)=>i>=0 && i<ActiveCount;
        public int AvailableFromWave(int i)=>i<4?1:i<6?3:5;
        public void UnlockForWave(int wave)
        {
            if(!Live)return;
            int open=wave>=5?8:wave>=3?6:4;
            int previous=ActiveCount;
            ActiveCount=Math.Max(ActiveCount,open);
            if(ActiveCount!=previous)EconomyObserved?.Invoke("UNLOCK",-1,0,0,0);
        }

        public void Reward(int value)
        {
            if(!Live || value<=0)return;
            Leaf+=value; Earned+=value;
            EconomyObserved?.Invoke("REWARD",-1,0,value,0);
        }

        public bool Plant(int i,int crop)
        {
            if(!Live || !IsAvailable(i) || (uint)crop>=rules.crops.Length || Cells[i].Kind>=0)return false;
            int cost=rules.crops[crop].cost[0];
            if(!Debit(cost))return false;
            Cells[i].Kind=crop;
            Cells[i].Investment=cost;
            EconomyObserved?.Invoke("PLANT",i,cost,0,0);
            return true;
        }

        public bool Grow(int i)
        {
            if(!CanManage(i))return false;
            var cell=Cells[i];
            if(cell.Tier>=2)return false;
            int cost=rules.crops[cell.Kind].cost[cell.Tier+1];
            if(!Debit(cost))return false;
            cell.Tier++;
            cell.Investment+=cost;
            EconomyObserved?.Invoke("GROW",i,cost,0,0);
            return true;
        }

        public bool TryQuoteSale(int i,out CropSale sale)
        {
            sale=default;
            if(!CanManage(i))return false;
            sale=new CropSale(Cells[i],rules.saleRefundPercent);
            return true;
        }

        public bool TrySell(int i,out CropSale sale)
        {
            if(!TryQuoteSale(i,out sale))return false;
            var cell=Cells[i];
            if(cell.Waiting)JobObserved?.Invoke("CANCELLED",i,cell,"SOLD");
            cell.Kind=-1; cell.Tier=0; cell.Investment=0;
            cell.Paused=false; cell.Priority=false;
            ResetProduction(cell);
            Leaf+=sale.Refund; Refunded+=sale.Refund;
            EconomyObserved?.Invoke("SELL",i,0,sale.Refund,sale.LostProgress);
            return true;
        }

        public bool TryQuote(int i,int replacement,out CropReplacement quote)
        {
            quote=default;
            if(!CanManage(i) || (uint)replacement>=rules.crops.Length || Cells[i].Kind==replacement)return false;
            quote=new CropReplacement(Cells[i],rules.crops[replacement],rules);
            return true;
        }

        public bool TryReplace(int i,int replacement,out CropReplacement receipt)
        {
            if(!TryQuote(i,replacement,out receipt) || Leaf<receipt.Net)return false;
            Leaf-=receipt.Net; Spent+=receipt.Cost; Refunded+=receipt.Refund;
            var cell=Cells[i];
            if(cell.Waiting)JobObserved?.Invoke("CANCELLED",i,cell,"REPLACED");
            cell.Kind=replacement; cell.Tier=receipt.NewTier; cell.Investment=receipt.Cost;
            ResetProduction(cell);
            EconomyObserved?.Invoke("REPLACE",i,receipt.Cost,receipt.Refund,receipt.LostProgress);
            return true;
        }

        public bool TogglePause(int i)
        {
            if(!CanManage(i))return false;
            Cells[i].Paused=!Cells[i].Paused;
            if(Cells[i].Paused && Cells[i].Waiting && JobObserved!=null)
                ObserveBlock(i,"PLOT_PAUSED");
            EconomyObserved?.Invoke(Cells[i].Paused?"PAUSE_PLOT":"RESUME_PLOT",i,0,0,0);
            return true;
        }

        public bool TogglePriority(int i)
        {
            if(!CanManage(i))return false;
            Cells[i].Priority=!Cells[i].Priority;
            EconomyObserved?.Invoke(Cells[i].Priority?"PRIORITY_ON":"PRIORITY_OFF",i,0,0,0);
            return true;
        }

        bool CanManage(int i)=>Live && IsAvailable(i) && Cells[i].Kind>=0;

        internal bool TrySpendWard()
        {
            if(!Live || !Debit(rules.wardCost))return false;
            EconomyObserved?.Invoke("WARD",-1,rules.wardCost,0,0);
            return true;
        }

        static void ResetProduction(CropPlot cell)
        {
            cell.Progress=0;
            cell.Waiting=false;
            cell.ReadyOrder=0;
            cell.BlockReason=null;
        }

        bool Debit(int cost)
        {
            if(Leaf<cost)return false;
            Leaf-=cost; Spent+=cost;
            return true;
        }

#if CROP_ECONOMY_PROBE
        internal bool ProbeExpedite(int i,int price)
        {
            if(!Live || !IsAvailable(i))return false;
            var cell=Cells[i];
            if(cell.Kind<0 || cell.Paused || cell.Waiting || !Debit(price))return false;
            cell.Progress=1;
            EconomyObserved?.Invoke("EXPEDITE",i,price,0,0);
            return true;
        }
#endif

        public void Tick(float dt,Func<int,int,int,bool> deploy,Func<string> deploymentBlockReason=null)
        {
            if(!Live)return;
            for(int i=0;i<ActiveCount;i++)
            {
                var cell=Cells[i];
                if(cell.Kind<0 || cell.Waiting || cell.Paused)continue;
                cell.Progress+=dt/rules.crops[cell.Kind].stages[cell.Tier].produceSeconds;
                if(cell.Progress<1)continue;
                cell.Waiting=true; cell.Progress=1; cell.ReadyOrder=++nextReadyOrder;
                JobObserved?.Invoke("READY",i,cell,null);
            }
            for(int i=NextReady();i>=0;i=NextReady())
            {
                var cell=Cells[i];
                if(!deploy(i,cell.Kind,cell.Tier))
                {
                    if(JobObserved!=null)
                    {
                        // A failed head deployment holds the remaining eligible queue for this tick.
                        string reason=deploymentBlockReason?.Invoke()??"DEPLOYMENT_DENIED";
                        for(int j=0;j<ActiveCount;j++)
                            if(Cells[j].Waiting && !Cells[j].Paused)ObserveBlock(j,reason);
                    }
                    break;
                }
                JobObserved?.Invoke("DEPLOYED",i,cell,null);
                priorityStreak=cell.Priority?Math.Min(PriorityLimit,priorityStreak+1):0;
                ResetProduction(cell);
            }
        }

        void ObserveBlock(int i,string reason)
        {
            var cell=Cells[i];
            if(cell.BlockReason==reason)return;
            JobObserved(cell.BlockReason==null?"BLOCKED":"REASON_CHANGED",i,cell,reason);
            cell.BlockReason=reason;
        }

        int NextReady()
        {
            int preferred=-1, regular=-1;
            for(int i=0;i<ActiveCount;i++)
            {
                var cell=Cells[i];
                if(!cell.Waiting || cell.Paused)continue;
                if(cell.Priority)
                {
                    if(preferred<0 || cell.ReadyOrder<Cells[preferred].ReadyOrder)preferred=i;
                }
                else if(regular<0 || cell.ReadyOrder<Cells[regular].ReadyOrder)regular=i;
            }
            return preferred>=0 && (regular<0 || priorityStreak<PriorityLimit)?preferred:regular;
        }
    }
}
