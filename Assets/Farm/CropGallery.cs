using UnityEngine;

namespace FarmCuisine
{
    public sealed partial class CropStage
    {
        void DrawGallery()
        {
            Card(17,15,925,508);
            Label(29,20,650,"작물 아트 검증 · 실제 사용 중인 아틀라스",2);
            Label(652,28,273,"진단 모드 · 16 PPU / 같은 배율",0,Green);
            int beat=Mathf.FloorToInt(Time.time*8);
            string animation=((beat/24)%5) switch {0=>"move",1=>"attack",2=>"hit",3=>"death",_=>"spawn"};
            string move=animation switch{"attack"=>"공격","hit"=>"피격","death"=>"퇴장","spawn"=>"출격",_=>"이동"};
            Label(33,55,560,"윗줄 경작지 · 아랫줄 출격 유닛   /   "+move,1);
            for(int kind=0;kind<4;kind++)
            {
                for(int tier=0;tier<3;tier++)
                {
                    int x=33+(kind*3+tier)*75;
                    ColorRect(x,88,70,282,tier%2==0?new Color32(224,226,178,255):new Color32(230,222,177,255));
                    Label(x+4,92,62,Rules.crops[kind].name+" "+Tiers[tier],0,Green);
                    GalleryCell(sprites.Plant(kind,tier,(beat/24)%5==4?beat%4:0),x+35,185,2);
                    int count=animation=="attack"?5:animation=="hit"?2:4;
                    GalleryCell(sprites.Unit(kind*3+tier,animation,beat%count),x+35,318,2);
                }
            }
            Label(33,377,590,"해충 4종 · 보스",0,Green);
            for(int i=0;i<5;i++)
            {
                int x=99+i*174;
                GalleryCell(sprites.Unit(12+i,animation,beat%(animation=="attack"?5:animation=="hit"?2:4)),x,462,2);
                Label(x-47,475,100,Rules.enemies[i].name,0,Green);
            }
        }

        static void GalleryCell(Sprite sprite,float pivotX,float pivotY,float scale)
        {
            Rect r=sprite.rect;
            var tex=sprite.texture;
            GUI.DrawTextureWithTexCoords(new Rect(pivotX-32*scale,pivotY-47*scale,64*scale,64*scale),tex,
                new Rect(r.x/tex.width,r.y/tex.height,r.width/tex.width,r.height/tex.height));
        }
    }
}