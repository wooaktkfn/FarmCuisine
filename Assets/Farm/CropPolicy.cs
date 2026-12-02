using System;

namespace FarmCuisine
{
    // Observes play state and proposes actions, leaving validation to the receiving input path.
    public sealed class CropPolicy
    {
        public readonly string Name;
        public readonly int Variant;
        public readonly double Interval, FirstDecision;
        readonly int[] scheme;
        readonly double[] touched=new double[8];
        bool rotated;
        int responseBed=-1, growthCount;
        bool Novice=>Name.StartsWith("novice",StringComparison.Ordinal) || Name=="guided";

        public CropPolicy(string name,int variant=0)
        {
            Name=name;
            Variant=variant;
            Interval=Novice ? variant==0?3.25:variant==1?5:7.5 : variant==0?.47:variant==1?.78:1.23;
            FirstDecision=Novice?6+variant*1.75:0;
            scheme=name switch {
                "line"=>new[]{0,2,0,2,0,2,2,3},
                "rush"=>new[]{1,1,3,2,1,3,2,3},
                "focus"=>new[]{0,1,2,3,3,3,0,1},
                "adapt" or "adapt-only" or "adapt-static"=>new[]{0,1,2,3,0,2,3,1},
                "novice" or "novice-static"=>new[]{0,1,2,0,3,2,0,3},
                "novice2"=>new[]{1,0,1,2,3,0,2,3},
                "carrot"=>new[]{1,1,1,1,1,1,1,1},
                "wheat"=>new[]{2,2,2,2,2,2,2,2},
                _=>new[]{0,1,2,3,0,1,2,3}
            };
            Reset();
        }

        public void Reset()
        {
            Array.Fill(touched,-100d);
            rotated=false;
            responseBed=-1;
            growthCount=0;
        }

        public void Did(int cell,int order,double now)
        {
            if(order>=0 && order<=4 || order>=10)touched[cell]=now;
            if(order>=10){rotated=true;responseBed=cell;}
            if(order==4)growthCount++;
        }

        public static CropWave VisibleForecast(CropRules rules,int wave,double now)
        {
            if(wave<0 || wave>=rules.waves.Length)return null;
            var next=rules.waves[wave];
            double seconds=next.at-now;
            return seconds>=0 && seconds<=35?next:null;
        }

        public static bool PackThreat(CropWave next)
        {
            if(next==null)return false;
            int packs=0,total=0;
            foreach(var group in next.groups)
            {
                total+=group.count;
                if(group.enemy==3)packs+=group.count;
            }
            return packs>=6 && packs*5>=total*2;
        }

        public (int cell,int order) Plan(CropRules rules,CropPlots plots,int wave,double now)
        {
            if(now<FirstDecision)return (-1,-1);
            var cells=plots.Cells;
            int leaf=plots.Leaf;
            if(Name=="focus" && cells[0].Kind==0 && cells[0].Tier==0 && leaf>=rules.crops[0].cost[1])
                return (0,4);

            // Orders 10–13 identify a sale followed by a fresh sow of that crop.
            bool react=Name=="novice" && now>=76 && wave>=2 ||
                (Name=="adapt" || Name=="adapt-only") && wave>=3 && PackThreat(VisibleForecast(rules,wave,now));
            if(!rotated && react)
            {
                int chosen=-1;
                for(int i=0;i<plots.ActiveCount;i++)
                {
                    var p=cells[i];
                    bool responsePlot=Name=="novice"?i==3 && p.Kind==0:p.Kind==1;
                    if(!responsePlot || p.Progress>.70 || !plots.TryQuoteSale(i,out var quote) ||
                        leaf+quote.Refund<rules.crops[3].cost[0])continue;
                    if(chosen<0 || p.Tier<cells[chosen].Tier ||
                        p.Tier==cells[chosen].Tier && p.Progress<cells[chosen].Progress)chosen=i;
                }
                if(chosen>=0)return (chosen,13);
            }

            for(int i=0;i<plots.ActiveCount;i++)
            {
                if(cells[i].Kind>=0)continue;
                int crop=responseBed==i?3:scheme[i];
                if(leaf>=rules.crops[crop].cost[0])return (i,crop);
                break;
            }

            int start=(Name=="focus"?0:2+Variant)%8;
            int cell=-1;
            float rank=float.MinValue;
            for(int j=0;j<8;j++)
            {
                int i=(j+start)%8;
                var p=cells[i];
                if(p.Kind<0 || p.Tier>=2)continue;
                var crop=rules.crops[p.Kind];
                double delay=Novice && growthCount==0?10+Variant*4:0;
                if(now-touched[i]<crop.stages[p.Tier].produceSeconds+1+delay || leaf<crop.cost[p.Tier+1])continue;
                float score=(1-p.Tier)*5f-j*.22f;
                if(Name=="line" && p.Kind==2 || Name=="rush" && p.Kind==3 || Name=="focus" && i==0)score+=3.2f;
                if(i==responseBed)score+=3;
                if(score>rank){rank=score;cell=i;}
            }
            return (cell,cell<0?-1:4);
        }
    }
}
