using System.Collections.Generic;
using UnityEngine;

namespace FarmCuisine
{
    // A small reusable grid bounds proximity work even while large groups are active.
    internal sealed class CropSpace
    {
        const float Size=1.4f;
        const int Width=30, Height=12;
        readonly List<CropPawn>[] grid=new List<CropPawn>[Width*Height];

        public CropSpace()
        {
            for(int i=0;i<grid.Length;i++)grid[i]=new List<CropPawn>();
        }

        static int Col(float x)=>Mathf.Clamp(Mathf.FloorToInt((x-CropCombat.VaultX+1)/Size),0,Width-1);
        static int Row(float y)=>Mathf.Clamp(Mathf.FloorToInt((y-CropCombat.LaneY+6)/Size),0,Height-1);

        public void Fill(List<CropPawn> pawns,bool next)
        {
            foreach(var bucket in grid)bucket.Clear();
            foreach(var pawn in pawns)
            {
                if(pawn.Hp<=0)continue;
                var at=next?pawn.Next:pawn.At;
                grid[Row(at.y)*Width+Col(at.x)].Add(pawn);
            }
        }

        public Neighborhood Around(Vector2 at,float radius)=>
            new(grid,Col(at.x-radius),Col(at.x+radius),Row(at.y-radius),Row(at.y+radius));

        public struct Neighborhood
        {
            readonly List<CropPawn>[] cells;
            readonly int fromX,toX,toY;
            int x,y,position;

            public Neighborhood(List<CropPawn>[] cells,int fromX,int toX,int fromY,int toY)
            {
                this.cells=cells;this.fromX=fromX;this.toX=toX;this.toY=toY;
                x=fromX;y=fromY;position=-1;
            }
            public Neighborhood GetEnumerator()=>this;
            public CropPawn Current=>cells[y*Width+x][position];
            public bool MoveNext()
            {
                if(y>toY)return false;
                while(++position>=cells[y*Width+x].Count)
                {
                    position=-1;
                    if(++x<=toX)continue;
                    x=fromX;
                    if(++y>toY)return false;
                }
                return true;
            }
        }
    }
}