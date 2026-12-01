using System;

namespace FarmCuisine
{
    // Observation-only policy shared by the replay input driver and the standalone balance probe.
    public sealed class CropPolicy
    {
        public readonly string Name;
        public readonly int Variant;
        public readonly double Interval;
        readonly int[] scheme;
        readonly double[] touched=new double[8];
        bool rotated, priority;
        int responseBed=-1;

        public CropPolicy(string name,int variant=0)
        {
            Name=name;Variant=variant;
            Interval=variant==0?.47:variant==1?.78:1.23;
            scheme=name switch {
                "line"=>new[]{0,2,0,2,0,2,2,3},
                "rush"=>new[]{1,1,3,2,1,3,2,3},
                "focus"=>new[]{0,1,2,3,3,3,0,1},
                "adapt" or "adapt-only" or "adapt-static"=>new[]{0,1,2,3,0,2,3,1},
                "carrot"=>new[]{1,1,1,1,1,1,1,1},
                "wheat"=>new[]{2,2,2,2,2,2,2,2},
                _=>new[]{0,1,2,3,0,1,2,3}
            };
            Reset();
        }
        public void Reset()
        {
            Array.Fill(touched,-100d);
            rotated=priority=false;
            responseBed=-1;
        }
        public void Did(int cell,int order,double now)
        {
            if(order>=0 && order<=4 || order>=10)touched[cell]=now;
            if(order>=10){rotated=true;responseBed=cell;}
            if(order==5)priority=true;
        }

        // The UI and replay both use this public 25-second warning window.
        public static CropWave VisibleForecast(CropRules rules,int wave,double now)
        {
            if(wave<0 || wave>=rules.waves.Length)return null;
            var next=rules.waves[wave];
            double seconds=next.at-now;
            return seconds>=0 && seconds<=25?next:null;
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
            return packs>=12 && packs*5>=total*2;
        }

        public (int cell,int order) Plan(CropRules rules,CropPlots plots,int wave,double now)
        {
            var cells=plots.Cells;
            int leaf=plots.Leaf;
            // Order 0..3 = sow, 4 = grow, 5 = priority, 6 = pause/resume, 10..13 = replace.
            if(Name=="focus" && cells[0].Kind==0 && cells[0].Tier==0 && leaf>=rules.crops[0].cost[1])
                return (0,4);

            if((Name=="adapt" || Name=="adapt-only") && wave>=3 && !rotated && PackThreat(VisibleForecast(rules,wave,now)))
            {
                int chosen=-1;
                for(int i=0;i<plots.ActiveCount;i++)
                {
                    var p=cells[i];
                    if(p.Kind!=1 || p.Paused || p.Waiting || p.Progress>.68 ||
                       !plots.TryQuote(i,3,out var quote) ||
                       leaf<quote.Net+(quote.NewTier==0?rules.crops[3].cost[1]:0))continue;
                    if(chosen<0 || p.Tier<cells[chosen].Tier ||
                       p.Tier==cells[chosen].Tier && p.Progress<cells[chosen].Progress)chosen=i;
                }
                if(chosen>=0)return (chosen,13);
            }
            if(Name=="adapt" && responseBed>=0 && !priority && cells[responseBed].Waiting)return (responseBed,5);

            if(Name=="focus" && now>42 && wave<=2 && cells[0].Tier==1 &&
               now-touched[0]>=11 && leaf>=rules.crops[0].cost[2]+(Variant==2?10:0))
                return (0,4);

            for(int i=0;i<8;i++)
            {
                if(!plots.IsAvailable(i) || cells[i].Kind>=0)continue;
                int crop=scheme[i];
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
                if(p.Kind<0 || p.Tier>=2 || p.Paused)continue;
                var crop=rules.crops[p.Kind];
                if(now-touched[i]<crop.stages[p.Tier].produceSeconds+1 || leaf<crop.cost[p.Tier+1])continue;
                float score=(1-p.Tier)*5f-j*.22f;
                if(Name=="line" && p.Kind==2 || Name=="rush" && p.Kind==3 || Name=="focus" && i==0)score+=3.2f;
                if(i==responseBed)score+=3;
                if(score>rank){rank=score;cell=i;}
            }
            return (cell,cell<0?-1:4);
        }
    }
}
