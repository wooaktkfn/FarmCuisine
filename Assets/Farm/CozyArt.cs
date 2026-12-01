using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace FarmCuisine
{
    [Serializable] public sealed class CozyCatalog
    {
        public int version,cell,ppu,pivotX,pivotY;
        public string[] props;
    }

    public sealed class CozyArt
    {
        public const int Ppu=16;
        public readonly CozyCatalog catalog;
        public readonly Texture2D props;
        readonly Dictionary<string,Sprite> bank=new();
        public CozyArt()
        {
            props=Resources.Load<Texture2D>("Cozy/Props");
            catalog=JsonUtility.FromJson<CozyCatalog>(Resources.Load<TextAsset>("Cozy/Catalog").text);
        }

        public Sprite Prop(string name)=>Cell(name,props,Array.IndexOf(catalog.props,name));

        Sprite Cell(string key,Texture2D atlas,int index)
        {
            key+=":"+index;
            if(bank.TryGetValue(key,out var s))return s;
            int cell=catalog.cell,cols=atlas.width/cell;
            if(index<0) throw new ArgumentOutOfRangeException(key);
            s=Sprite.Create(atlas,new Rect(index%cols*cell,atlas.height-(index/cols+1)*cell,cell,cell),
                new Vector2((float)catalog.pivotX/cell,1f-(float)catalog.pivotY/cell),Ppu,0,SpriteMeshType.FullRect);
            bank.Add(key,s);
            return s;
        }

        public static Vector2 Snap(Vector2 v)=>new(Mathf.Round(v.x*Ppu)/Ppu,Mathf.Round(v.y*Ppu)/Ppu);
        public static int Order(float y)=>-Mathf.RoundToInt(y*Ppu)*5;
        public static Camera SceneCamera(int width,int height)
        {
            var go=new GameObject("16 PPU · integer viewport");
            go.transform.position=new Vector3(0,0,-10);
            var c=go.AddComponent<Camera>();
            c.orthographic=true;
            c.orthographicSize=height/(2f*Ppu);
            c.backgroundColor=new Color32(29,45,41,255);
            c.clearFlags=CameraClearFlags.SolidColor;
            var p=go.AddComponent<PixelPerfectCamera>();
            p.assetsPPU=Ppu;
            p.refResolutionX=width; p.refResolutionY=height;
            p.cropFrame=PixelPerfectCamera.CropFrame.Windowbox;
            p.gridSnapping=PixelPerfectCamera.GridSnapping.UpscaleRenderTexture;
            return c;
        }
    }

}
