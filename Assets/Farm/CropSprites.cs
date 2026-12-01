using System;
using UnityEngine;

namespace FarmCuisine
{
    public sealed class CropSprites
    {
        readonly Sprite[,] plants=new Sprite[12,4], units=new Sprite[17,20];
        readonly Sprite[,] matureAttacks=new Sprite[4,5];

        public CropSprites()
        {
            Load(plants,"Crop07/Crop");
            Load(units,"Crop07/Units");
            Load(matureAttacks,"Crop08/MatureAccents");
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
        public Sprite Unit(int kind,string state,int pose,bool abilityAccent=false)
        {
            int start=state switch{"move"=>1,"attack"=>5,"hit"=>10,"death"=>12,"spawn"=>16,_=>0};
            int count=state switch{"move" or "death" or "spawn"=>4,"attack"=>5,"hit"=>2,_=>1};
            if(abilityAccent && state=="attack" && kind<12 && kind%3==2)
                return matureAttacks[kind/3,Mathf.Clamp(pose,0,count-1)];
            return units[kind,start+Mathf.Clamp(pose,0,count-1)];
        }
    }

    public sealed class CropEffects
    {
        const int NormalPool=192;
        const int WarningPool=144;
        static readonly Color32 ShieldGold=new(253,228,146,255), ShieldDark=new(139,114,75,255);
        static readonly Color32 PepperOrange=new(226,111,62,255), BossRed=new(177,71,52,255);
        static readonly Color32 FarmGreen=new(113,163,84,255), WindYellow=new(255,231,169,255);

        sealed class Speck
        {
            public SpriteRenderer View;
            public Vector2 Position,Velocity;
            public float Life,Total,Opacity;
            public bool Fixed;
            public int WarningId;
        }

        readonly Speck[] pool=new Speck[NormalPool+WarningPool];
        readonly Sprite pixel;
        readonly Func<string,SpriteRenderer> makeView;
        int cursor,warningCursor,seed=37,frame=-1,normalSpent;
        float strength=1f;
        public float Strength {get=>strength;set=>strength=Mathf.Clamp01(value);}
        public int LowDetailWhen {get;set;}=48;
        public int Actors {get;set;}

        public CropEffects(Func<string,SpriteRenderer> makeView)
        {
            this.makeView=makeView;
            pixel=Sprite.Create(Texture2D.whiteTexture,new Rect(0,0,1,1),new Vector2(.5f,.5f),16);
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

        void Put(Vector2 at,Vector2 velocity,Color32 color,float life,bool stationary,int width,int height,bool critical=false,int warningId=0)
        {
            int index=critical?NormalPool+warningCursor:cursor;
            if(critical)warningCursor=(warningCursor+1)%WarningPool;
            else cursor=(cursor+1)%NormalPool;
            var bit=pool[index]??=new Speck{View=makeView(critical?"Warning pixel":"Effect pixel")};
            bit.View.sprite=pixel;bit.View.color=color;bit.View.enabled=true;
            bit.View.sortingOrder=critical?610:210;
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
            for(int i=NormalPool;i<pool.Length;i++)
                if(pool[i]?.WarningId==actionId)pool[i].View.enabled=false;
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
            cursor=warningCursor=0;
            frame=-1;normalSpent=0;
        }
    }
}
