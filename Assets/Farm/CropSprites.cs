using System;
using System.Collections.Generic;
using UnityEngine;

namespace FarmCuisine
{
    public sealed class CropSprites
    {
        readonly Sprite[,] plants=new Sprite[12,4], units=new Sprite[17,20];
        readonly Sprite[,] attacks=new Sprite[12,5];
        readonly Sprite[] kernels=new Sprite[3];

        public CropSprites()
        {
            Load(plants,"Crop07/Crop");
            Load(units,"Crop07/Units");
            Load(attacks,"Crop07/AttackPoses");
            for(int tier=0;tier<kernels.Length;tier++)kernels[tier]=AttackIcon(tier);
        }

        static void Load(Sprite[,] table,string path)
        {
            var texture=Resources.Load<Texture2D>(path);
            if(texture==null)throw new InvalidOperationException("Missing "+path);
            for(int row=0;row<table.GetLength(0);row++)
                for(int col=0;col<table.GetLength(1);col++)
                    table[row,col]=Sprite.Create(texture,new Rect(col*64,texture.height-(row+1)*64,64,64),
                        new Vector2(.5f,17f/64),16,0,SpriteMeshType.FullRect);
        }

        public Sprite Plant(int crop,int tier,int pose)=>plants[crop*3+tier,pose];
        public Sprite WheatKernel(int tier)=>kernels[tier];

        internal static Sprite AttackIcon(int index)
        {
            var texture=Resources.Load<Texture2D>("Crop07/AttackIcons");
            if(texture==null)throw new InvalidOperationException("Missing Crop07/AttackIcons");
            return Sprite.Create(texture,new Rect(index*16,0,16,16),new Vector2(.5f,.5f),16,0,SpriteMeshType.FullRect);
        }

        public Sprite Unit(int kind,string state,int pose,bool abilityAccent=false)
        {
            int start=state switch{"move"=>1,"attack"=>5,"hit"=>10,"death"=>12,"spawn"=>16,_=>0};
            int count=state switch{"move" or "death" or "spawn"=>4,"attack"=>5,"hit"=>2,_=>1};
            if(state=="attack" && kind<12)return attacks[kind,Mathf.Clamp(pose,0,count-1)];
            return units[kind,start+Mathf.Clamp(pose,0,count-1)];
        }
    }

    public sealed class CropEffects
    {
        const int NormalPool=192;
        const int WarningPool=144;
        const int AttackPool=320;
        const int AttackStart=NormalPool+WarningPool;
        static readonly Color32 ShieldGold=new(253,228,146,255), ShieldDark=new(139,114,75,255);
        static readonly Color32 PepperOrange=new(226,111,62,255), BossRed=new(177,71,52,255);
        static readonly Color32 FarmGreen=new(113,163,84,255), WindYellow=new(255,231,169,255);
        static readonly Color32 DustInk=new(113,76,52,255), HotInk=new(150,53,42,255),
            FireOrange=new(255,128,58,255), FireCream=new(255,219,126,255),
            CarrotInk=new(173,83,49,255), WheatInk=new(120,104,55,255), PestInk=new(112,68,102,255);

        sealed class Speck
        {
            public SpriteRenderer View;
            public Vector2 Position,Velocity;
            public float Life,Total,Opacity;
            public bool Fixed;
            public int WarningId;
        }

        sealed class BurnMark
        {
            public SpriteRenderer View;
            public float Remaining;
        }

        readonly Speck[] pool=new Speck[AttackStart+AttackPool];
        readonly Dictionary<int,BurnMark> burns=new();
        readonly Stack<BurnMark> freeBurns=new();
        readonly List<int> endedBurns=new();
        readonly Sprite pixel,ember;
        readonly Func<string,SpriteRenderer> makeView;
        int cursor,warningCursor,attackCursor,seed=37,frame=-1,normalSpent;
        float strength=1f;
        public float Strength {get=>strength;set=>strength=Mathf.Clamp01(value);}
        public int LowDetailWhen {get;set;}=48;
        public int Actors {get;set;}

        public CropEffects(Func<string,SpriteRenderer> makeView)
        {
            this.makeView=makeView;
            pixel=Sprite.Create(Texture2D.whiteTexture,new Rect(0,0,1,1),new Vector2(.5f,.5f),16);
            ember=CropSprites.AttackIcon(3);
        }

        float Next()
        {
            seed=unchecked(seed*1664525+1013904223);
            return (seed&65535)/65535f;
        }

        int Accept(int count)
        {
            if(frame!=Time.frameCount){frame=Time.frameCount;normalSpent=0;}
            bool dense=Actors>=LowDetailWhen;
            int limit=dense?27:46;
            int approved=Mathf.Min(Mathf.RoundToInt(count*strength*(dense?.64f:1f)),limit-normalSpent);
            normalSpent+=Mathf.Max(0,approved);
            return approved;
        }

        void Put(Vector2 at,Vector2 velocity,Color32 color,float life,bool stationary,int width,int height,
                 bool critical=false,int warningId=0,bool attack=false)
        {
            int index=attack?AttackStart+attackCursor:critical?NormalPool+warningCursor:cursor;
            if(attack)attackCursor=(attackCursor+1)%AttackPool;
            else if(critical)warningCursor=(warningCursor+1)%WarningPool;
            else cursor=(cursor+1)%NormalPool;
            var bit=pool[index]??=new Speck{View=makeView(attack?"Attack pixel":critical?"Warning pixel":"Effect pixel")};
            bit.View.sprite=pixel;bit.View.color=color;bit.View.enabled=true;
            bit.View.sortingOrder=attack?520:critical?610:210;
            bit.View.transform.localScale=new Vector3(width,height,1);
            bit.Position=at;bit.Velocity=velocity;bit.Fixed=stationary;
            bit.Life=bit.Total=life;
            bit.Opacity=color.a/255f;
            bit.WarningId=warningId;
            bit.View.transform.position=CozyArt.Snap(at);
        }

        public void Spray(Vector2 at,Color32 color,int count,float life,float speed)
        {
            int accepted=Accept(count);
            for(int i=0;i<accepted;i++)
            {
                int size=Next()>.86f?3:2;
                Vector2 offset=new((Next()-.5f)*.38f,Next()*.18f);
                Vector2 velocity=new((Next()-.5f)*speed,Next()*speed*.70f);
                Put(at+offset,velocity,color,life*(.76f+Next()*.4f),false,size,size);
            }
        }

        public void Ring(Vector2 at,float radius,Color32 color,float life,bool critical=false,int warningId=0)
        {
            int count=critical?34:Accept(18);
            if(count<2)return;
            for(int i=0;i<count;i++)
            {
                float angle=i*Mathf.PI*2/count;
                var point=at+new Vector2(Mathf.Cos(angle)*radius,Mathf.Sin(angle)*radius);
                Put(point,Vector2.zero,color,life,true,critical?3:2,2,critical,warningId);
            }
        }

        public void BossWarning(BattleCue cue)
        {
            bool rear=cue.Key=="telegraph_rear";
            float lifetime=cue.Duration+.08f;
            if(!rear)
            {
                Ring(cue.At,cue.Radius,BossRed,lifetime,true,cue.ActionId);
                Ring(cue.At,Mathf.Max(.2f,cue.Radius-.14f),WindYellow,lifetime,true,cue.ActionId);
                return;
            }
            for(int i=0;i<32;i++)
            {
                int segment=i%8;
                if(segment>=5)continue;
                float angle=Mathf.PI*2*i/32;
                var ray=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
                Put(cue.At+ray*cue.Radius,Vector2.zero,new(155,74,178,255),
                    lifetime,true,4,4,true,cue.ActionId);
                if(segment==0 || segment==4)
                    Put(cue.At+ray*(cue.Radius-.23f),Vector2.zero,new(251,197,235,245),
                        lifetime,true,3,3,true,cue.ActionId);
            }
        }

        public void WardArea(BattleCue cue)
        {
            for(int i=0;i<36;i++)
            {
                float angle=Mathf.PI*2*i/36;
                var at=cue.At+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*cue.Radius;
                bool anchor=i%9==0;
                Put(at,Vector2.zero,anchor?new(244,225,150,255):new(43,136,103,235),
                    cue.Duration+.12f,true,anchor?5:3,anchor?5:2,true,cue.ActionId);
            }
        }

        public void ClearWarning(int actionId)
        {
            if(actionId<=0)return;
            for(int i=NormalPool;i<AttackStart;i++)
                if(pool[i]?.WarningId==actionId)pool[i].View.enabled=false;
        }

        void AttackPixel(Vector2 at,Color32 shade,float life,int width=3,int height=3,int mark=0)
        {
            Put(at,Vector2.zero,shade,life,true,width,height,warningId:mark,attack:true);
        }

        void ClearAim(int actionId)
        {
            if(actionId<=0)return;
            for(int i=AttackStart;i<pool.Length;i++)
                if(pool[i]?.WarningId==actionId)pool[i].View.enabled=false;
        }

        static Vector2 Direction(Vector2 from,Vector2 to)
        {
            var delta=to-from;
            return delta.sqrMagnitude>.0001f?delta.normalized:Vector2.right;
        }

        void Aim(BattleCue cue)
        {
            var direction=Direction(cue.At,cue.Origin);
            var mouth=cue.At+direction*.35f+Vector2.up*.65f;
            float life=Mathf.Max(.075f,cue.Duration);
            int type=cue.Kind/3, tier=cue.Kind%3;
            if(cue.Kind>=12)
            {
                if(cue.Kind!=16)AttackPixel(mouth,PestInk,life,3,3,cue.ActionId);
                return;
            }

            switch(type)
            {
                case 0:
                    AttackPixel(mouth-direction*.20f,DustInk,life,3+tier,2,cue.ActionId);
                    AttackPixel(mouth-direction*.06f,ShieldGold,life,2,2,cue.ActionId);
                    break;
                case 1:
                    AttackPixel(mouth+Vector2.up*.12f,CarrotInk,life,3+tier,2,cue.ActionId);
                    AttackPixel(mouth+Vector2.up*.21f,ShieldGold,life,2,2,cue.ActionId);
                    break;
                case 2:
                    AttackPixel(mouth,WheatInk,life,4,3,cue.ActionId);
                    AttackPixel(mouth+Vector2.up*.036f,WindYellow,life,2+tier,2,cue.ActionId);
                    break;
                case 3:
                    AttackPixel(mouth,HotInk,life,5+tier,4,cue.ActionId);
                    AttackPixel(mouth+direction*.09f,FireOrange,life,3+tier,3,cue.ActionId);
                    int dots=Accept(3+tier);
                    for(int i=0;i<dots;i++)
                    {
                        var point=Vector2.Lerp(mouth,cue.Origin+Vector2.up*.20f,(i+1f)/(dots+2));
                        AttackPixel(point,new Color32(188,97,57,220),life,2,2,cue.ActionId);
                    }
                    break;
            }
        }

        void PepperBurst(BattleCue cue,int tier)
        {
            var impact=cue.At;
            var direction=Direction(cue.Origin,impact);
            var mouth=cue.Origin+direction*.37f+Vector2.up*.58f;
            var end=impact+Vector2.up*.38f;
            var across=new Vector2(-direction.y,direction.x);
            // Instantaneous spread starts at the real release anchor and ends at the real impact.
            int pieces=Mathf.Max(4,Accept(9+2*tier));
            for(int i=0;i<pieces;i++)
            {
                float t=(i+.5f)/pieces;
                var point=Vector2.Lerp(mouth,end,t)+across*((i%3)-1)*.083f*(1+tier*.3f);
                AttackPixel(point,HotInk,.20f+t*.07f,6+tier,5+tier);
                AttackPixel(point+Vector2.up*.044f,i%3==0?FireCream:FireOrange,.18f+t*.065f,4+tier,3+tier);
            }

            if(cue.Radius<=0)return;
            int segments=Mathf.Max(10,Accept(19+tier*4));
            for(int i=0;i<segments;i++)
            {
                float angle=Mathf.PI*2*i/segments;
                var ray=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
                var edge=impact+ray*cue.Radius;
                AttackPixel(edge,i%2==0?HotInk:FireOrange,.31f+tier*.024f,3+tier,2+tier);
                if(tier>=1 && i%3==0)
                    AttackPixel(edge-ray*.14f,FireCream,.25f,3,2);
                if(tier==2 && i%4==0)
                    AttackPixel(impact+ray*cue.Radius*.52f,FireOrange,.22f,4,2);
            }
        }

        void AttackContact(BattleCue cue)
        {
            var target=cue.At+Vector2.up*.40f;
            var direction=Direction(cue.Origin,cue.At);
            var across=new Vector2(-direction.y,direction.x);
            var life=.19f;
            if(cue.Kind>=12)
            {
                AttackPixel(target,PestInk,life,5,4);
                AttackPixel(target+across*.10f,WindYellow,.15f,3,3);
                return;
            }

            int type=cue.Kind/3, tier=cue.Kind%3;
            switch(type)
            {
                case 0:
                    // Put the shove between feet, rising above the point where both bodies overlap.
                    var shove=Vector2.Lerp(cue.Origin,cue.At,.76f)+Vector2.up*.57f;
                    float linger=.24f+tier*.018f;
                    AttackPixel(shove,DustInk,linger,8+tier,5);
                    AttackPixel(shove+direction*.12f+Vector2.up*.20f,DustInk,linger,5+tier,8+tier);
                    AttackPixel(shove+direction*.12f+Vector2.up*.27f,ShieldGold,linger,3+tier,5+tier);
                    AttackPixel(shove-direction*.14f,ShieldGold,.19f,3,2);
                    AttackPixel(shove+direction*.32f+Vector2.up*.39f,new Color32(216,158,88,255),.18f,3,2);
                    if(tier>=1)AttackPixel(shove-direction*.13f+Vector2.up*.26f,DustInk,.20f,3,4);
                    if(tier==2)AttackPixel(shove+direction*.10f+Vector2.up*.49f,WindYellow,.19f,5,2);
                    if(tier>0)Spray(cue.At,DustInk,4+tier,.22f,1.35f);
                    break;
                case 1:
                    var root=Vector2.Lerp(cue.Origin,cue.At,.24f)+Vector2.up*.55f;
                    var tip=Vector2.Lerp(cue.Origin,cue.At,.96f)+Vector2.up*.68f;
                    if((tip-root).sqrMagnitude<.09f)root=tip-direction*.38f;
                    for(int j=0;j<5+tier;j++)
                    {
                        var at=Vector2.Lerp(root,tip,j/(4f+tier));
                        AttackPixel(at,CarrotInk,.23f,6,4+tier);
                        AttackPixel(at+Vector2.up*.041f,j==0?FireOrange:WindYellow,.22f,4,2+tier);
                    }
                    AttackPixel(tip+Vector2.up*.14f,CarrotInk,.21f,3,5);
                    AttackPixel(tip+direction*.14f+Vector2.up*.12f,WindYellow,.19f,3,2);
                    if(tier>=1)AttackPixel(tip-direction*.25f+Vector2.up*.22f,ShieldGold,.20f,5,2);
                    if(tier==2)AttackPixel(root-direction*.17f-Vector2.up*.17f,FireOrange,.20f,7,2);
                    break;
                case 2:
                    AttackPixel(target,WheatInk,life,5+tier*2,3+tier);
                    AttackPixel(target,WindYellow,.16f,3+tier,2);
                    for(int j=-tier;j<=tier;j+=2)
                        AttackPixel(target+across*j*.18f+direction*.10f,ShieldGold,.19f,2,2);
                    break;
                case 3:
                    AttackPixel(target,HotInk,.20f,5+tier,5+tier);
                    AttackPixel(target,FireCream,.16f,3+tier,3);
                    if(tier>=1)
                    {
                        AttackPixel(target+across*.21f,FireOrange,.23f,tier+1,3);
                        AttackPixel(target-across*.21f,FireOrange,.23f,tier+1,3);
                    }
                    break;
            }
        }

        void ShowBurn(BattleCue cue)
        {
            if(cue.TargetId<=0 || cue.Duration<=0)return;
            if(!burns.TryGetValue(cue.TargetId,out var mark))
            {
                mark=freeBurns.Count>0?freeBurns.Pop():new BurnMark{View=makeView("Burning crop target")};
                mark.View.sprite=ember;
                mark.View.sortingOrder=575;
                burns.Add(cue.TargetId,mark);
            }
            mark.View.enabled=true;
            mark.View.color=Color.white;
            mark.Remaining=cue.Duration+.12f;
            mark.View.transform.position=CozyArt.Snap(cue.At+new Vector2(.49f,.84f));
        }

        void EndBurn(int victim)
        {
            if(!burns.Remove(victim,out var mark))return;
            mark.View.enabled=false;
            freeBurns.Push(mark);
        }

        public void FollowBurn(CropPawn pawn)
        {
            if(!burns.TryGetValue(pawn.Id,out var mark))return;
            if(pawn.Hp<=0){EndBurn(pawn.Id);return;}
            mark.View.transform.position=CozyArt.Snap(pawn.At+new Vector2(.49f,.84f));
        }

        public void AttackCue(BattleCue cue)
        {
            switch(cue.Key)
            {
                case "attack_start":
                    Aim(cue);
                    break;
                case "attack_release":
                    ClearAim(cue.ActionId);
                    if(cue.Kind>=9 && cue.Kind<12)PepperBurst(cue,cue.Kind%3);
                    break;
                case "attack_cancel":
                case "attack_miss":
                    ClearAim(cue.ActionId);
                    break;
                case "attack_hit":
                    AttackContact(cue);
                    break;
                case "ignite":
                case "burn_refresh":
                    ShowBurn(cue);
                    break;
                case "burn_end":
                    EndBurn(cue.TargetId);
                    break;
                case "death":
                    EndBurn(cue.UnitId);
                    break;
            }
        }

        void Trace(Vector2 from,Vector2 to,Color32 outer,Color32 tip,int count,float life)
        {
            count=Accept(count);
            for(int i=0;i<count;i++)
            {
                float t=(i+1f)/count;
                var at=Vector2.Lerp(from,to,t);
                Put(at,Vector2.zero,t>.8f?tip:outer,life*(.55f+.45f*t),true,i%2==0?4:2,2);
            }
        }

        public void Ability(string key,Vector2 at,Vector2 origin,float radius=0)
        {
            switch(key)
            {
                case "ward_block":
                    Spray(at+Vector2.up*.27f,new(115,204,145,240),5,.24f,.95f);
                    break;
                case "shield":
                    int pieces=Accept(12);
                    for(int i=0;i<pieces;i++)
                    {
                        float a=Mathf.PI*i/Mathf.Max(pieces-1,1);
                        float face=Mathf.Sign(origin.x-at.x);
                        var p=at+new Vector2(.42f*face+.16f*Mathf.Sin(a)*face,.43f+Mathf.Cos(a)*.40f);
                        Put(p,Vector2.zero,i%3==0?ShieldDark:ShieldGold,.30f,true,3,3);
                    }
                    break;
                case "charge":
                    Trace(origin+Vector2.up*.27f,at+Vector2.up*.27f,PepperOrange,WindYellow,13,.20f);
                    Spray(origin,new(177,147,104,255),5,.24f,1.7f);
                    break;
                case "pierce":
                    Vector2 delta=at-origin;
                    Vector2 start=at-delta.normalized*Mathf.Min(1.65f,delta.magnitude);
                    Trace(start+Vector2.up*.30f,at+Vector2.up*.30f,new(170,170,77,255),WindYellow,14,.23f);
                    break;
                case "burn":
                    Spray(at+Vector2.up*.29f,PepperOrange,4,.19f,.83f);
                    break;
                case "replace":
                    Spray(at,new(169,111,72,255),12,.36f,2.15f);
                    break;
                case "unlock":
                    Ring(at,.82f,FarmGreen,.42f);
                    Spray(at,ShieldGold,7,.36f,1.38f);
                    break;
                case "hold":
                    Trace(at+new Vector2(-.35f,.55f),at+new Vector2(.35f,.55f),ShieldDark,ShieldGold,5,.24f);
                    break;
                case "priority":
                    Spray(at+Vector2.up*.45f,FarmGreen,8,.28f,1.8f);
                    break;
                case "impact":
                    Spray(at+Vector2.up*.34f,WindYellow,4,.15f,1.15f);
                    break;
                case "hit":
                    var nudge=(at-origin).normalized;
                    Vector2 contact=at+Vector2.up*.35f;
                    Trace(contact,contact+nudge*.34f,new(213,153,112,220),WindYellow,5,.16f);
                    break;
            }
        }

        public void Update(float dt)
        {
            endedBurns.Clear();
            foreach(var burn in burns)
            {
                burn.Value.Remaining-=dt;
                if(burn.Value.Remaining<=0)endedBurns.Add(burn.Key);
            }
            foreach(int victim in endedBurns)EndBurn(victim);
            foreach(var bit in pool)
            {
                if(bit==null || !bit.View.enabled)continue;
                bit.Life-=dt;
                if(bit.Life<=0){bit.View.enabled=false;continue;}
                if(!bit.Fixed)
                {
                    bit.Position+=bit.Velocity*dt;
                    bit.Velocity.y-=5*dt;
                    bit.View.transform.position=CozyArt.Snap(bit.Position);
                }
                var shade=bit.View.color;
                shade.a=bit.Opacity*Mathf.Min(1,bit.Life/bit.Total*2);
                bit.View.color=shade;
            }
        }

        public void Clear()
        {
            foreach(var bit in pool)if(bit!=null)bit.View.enabled=false;
            foreach(var mark in burns.Values)
            {
                mark.View.enabled=false;
                freeBurns.Push(mark);
            }
            burns.Clear();
            cursor=warningCursor=attackCursor=0;
            frame=-1;normalSpent=0;
        }
    }
}
