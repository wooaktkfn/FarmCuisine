using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace FarmCuisine
{
    public struct DirectInput
    {
        public Vector2 point, pan, drag;
        public bool click, cancel;
        public float wheel;
        public KeyCode key;

        public static DirectInput Read()
        {
            if(CropCapture.Active) return CropCapture.Input;
            KeyCode pressed=KeyCode.None;
            foreach(var key in Keys)
                if(UnityEngine.Input.GetKeyDown(key)){pressed=key;break;}
            return new DirectInput {
                point=UnityEngine.Input.mousePosition,
                click=UnityEngine.Input.GetMouseButtonDown(0),
                cancel=UnityEngine.Input.GetMouseButtonDown(1),
                pan=new Vector2(Held(KeyCode.D,KeyCode.RightArrow)-Held(KeyCode.A,KeyCode.LeftArrow),
                                Held(KeyCode.W,KeyCode.UpArrow)-Held(KeyCode.S,KeyCode.DownArrow)),
                drag=UnityEngine.Input.GetMouseButton(2)?
                    new Vector2(UnityEngine.Input.GetAxisRaw("Mouse X"),UnityEngine.Input.GetAxisRaw("Mouse Y"))*8:
                    Vector2.zero,
                wheel=UnityEngine.Input.mouseScrollDelta.y,
                key=pressed
            };
        }

        static int Held(KeyCode a,KeyCode b)=>UnityEngine.Input.GetKey(a)||UnityEngine.Input.GetKey(b)?1:0;
        static readonly KeyCode[] Keys={KeyCode.Escape,KeyCode.Home,KeyCode.M,KeyCode.Space,KeyCode.Alpha1,
                                       KeyCode.Alpha2,KeyCode.Alpha3,KeyCode.Alpha4,KeyCode.E,KeyCode.P,KeyCode.R,KeyCode.T,KeyCode.Q};
    }

    public abstract class MapStage : MonoBehaviour
    {
        public Material spriteMaterial;
        protected CozyArt art;
        protected Camera sceneCamera;
        protected float elapsed;
        protected string notice;
        protected static readonly Color Ink=new Color32(41,59,58,255);
        protected static readonly Color Green=new Color32(47,101,80,255);
        protected static readonly Color Cream=new Color32(255,243,211,255);
        protected static readonly Color Gold=new Color32(153,76,48,255);
        readonly Dictionary<string,Rect> targets=new();
        readonly List<Rect> panels=new();
        readonly List<(string id,Rect rect,Action handler,bool enabled)> controls=new();
        GUIStyle major,normal,small,button;
        Font korean;
        int mapWidth,mapHeight,viewWidth,viewHeight;
        bool overview,hasUi;
        int previousWidth;
        Vector2 overviewCenter,viewCenter,pointer;
        PixelPerfectCamera pixels;
        Matrix4x4 savedMatrix;
        public string Selected {get;private set;}
        public Vector2 CameraPosition=>(Vector2)sceneCamera.transform.position;
        public int ViewWidth=>viewWidth;
        public bool Overview=>overview;
        protected virtual bool ModalInput=>false;
        protected virtual Vector2 HomePosition=>Vector2.zero;
        protected virtual int HomeWidth=>640;
        static readonly int[] ZoomWidths={320,480,640};
        protected virtual void SelectionChanged(string id) {}
        protected virtual void WorldClicked(string id) {}
        protected virtual bool CancelMode()=>false;
        protected virtual bool ModalControl(string id)=>false;
        public IReadOnlyDictionary<string,Rect> Targets=>targets;

        protected void Initialize(string ground,Vector2 center,int cameraWidth=0)
        {
            art=new CozyArt();
            var tex=Resources.Load<Texture2D>("Cozy/"+ground);
            mapWidth=tex.width;mapHeight=tex.height;
            viewWidth=cameraWidth>0?cameraWidth:HomeWidth;
            viewHeight=viewWidth*9/16;
            overview=viewWidth==mapWidth;
            previousWidth=HomeWidth;
            sceneCamera=CozyArt.SceneCamera(viewWidth,viewHeight);
            pixels=sceneCamera.GetComponent<PixelPerfectCamera>();
            var bg=CreateView("Terrain");
            bg.sprite=Sprite.Create(tex,new Rect(0,0,mapWidth,mapHeight),new Vector2(.5f,.5f),CozyArt.Ppu,0,SpriteMeshType.FullRect);
            bg.sortingOrder=-3000;
            PlaceCamera(center);
            Debug.Log($"DIRECT_VIEW map={ground} native={mapWidth}x{mapHeight} view={viewWidth}x{viewHeight} scale={PixelScale} camera={CameraPosition}");
        }

        float UiScale=>Mathf.Min(Screen.safeArea.width/960f,Screen.safeArea.height/540f);
        Vector2 UiOrigin=>Screen.safeArea.center-new Vector2(960,540)*UiScale*.5f;
        public int PixelScale=>IntegerScale(viewWidth,viewHeight);
        static int IntegerScale(int width,int height)=>Mathf.Max(1,Mathf.Min(Screen.width/width,Screen.height/height));
        public Rect WorldViewport
        {
            get
            {
                int width=viewWidth*PixelScale,height=viewHeight*PixelScale;
                return new Rect((Screen.width-width)/2,(Screen.height-height)/2,width,height);
            }
        }

        public Vector2 WorldToScreen(Vector2 p)=>WorldViewport.center+(p-CameraPosition)*(CozyArt.Ppu*PixelScale);
        public Vector2 ScreenToWorld(Vector2 p)=>CameraPosition+(p-WorldViewport.center)/(CozyArt.Ppu*PixelScale);
        protected Vector2 ScreenToUi(Vector2 screen)
        {
            var p=(screen-UiOrigin)/UiScale;
            return new Vector2(p.x,540-p.y);
        }
        Vector2 UiToScreen(Vector2 gui)=>UiOrigin+new Vector2(gui.x,540-gui.y)*UiScale;

        public bool TryControl(string id,out Vector2 screen)
        {
            foreach(var h in controls)
                if(h.id==id){screen=UiToScreen(h.rect.center);return true;}
            screen=default;
            return false;
        }

        public bool TryTarget(string id,out Vector2 screen)
        {
            if(!targets.TryGetValue(id,out var area)){screen=default;return false;}
            screen=WorldToScreen(area.center);
            return WorldViewport.Contains(screen) && !OverUi(ScreenToUi(screen));
        }

        protected void Pick(string id,Vector2 anchor,Vector2 size)=>targets.Add(id,new Rect(anchor-size*.5f,size));

        string Hit(Vector2 world)
        {
            float closest=float.PositiveInfinity;
            string result=null;
            float minimum=18f/(CozyArt.Ppu*PixelScale);
            foreach(var (id,bounds) in targets)
            {
                Vector2 size=Vector2.Max(bounds.size,Vector2.one*minimum);
                if(!new Rect(bounds.center-size*.5f,size).Contains(world))continue;
                float distance=(bounds.center-world).sqrMagnitude;
                if(distance<closest || (distance==closest && string.CompareOrdinal(id,result)<0))
                {closest=distance;result=id;}
            }
            return result;
        }

        protected void SetSelection(string id)
        {
            if(id!=null && !targets.ContainsKey(id))return;
            if(Selected==id)return;
            Selected=id;
            SelectionChanged(id);
            Debug.Log($"SELECT {id??"none"}");
        }

        protected virtual void Shortcut(KeyCode key){}
        protected virtual void ExitRequested(){}

        bool OverUi(Vector2 point)=>panels.Exists(rect=>rect.Contains(point));

        protected void PollControls()
        {
            var input=DirectInput.Read();
            pointer=input.point;
            var ui=ScreenToUi(pointer);
            if(input.cancel || input.key==KeyCode.Escape)
            {
                if(overview)ToggleOverview();
                else if(CancelMode()){}
                else if(Selected!=null)SetSelection(null);
                else if(!input.cancel && !ModalInput)ExitRequested();
                return;
            }
            if(input.click && hasUi)
            {
                for(int i=controls.Count-1;i>=0;i--)
                {
                    var h=controls[i];
                    if(!h.rect.Contains(ui))continue;
                    Debug.Log($"POINTER route=ui id={h.id} enabled={h.enabled}");
                    if(h.enabled && (!ModalInput || ModalControl(h.id)))h.handler();
                    return;
                }
                if(OverUi(ui)){Debug.Log("POINTER route=blocked-ui");return;}
                if(ModalInput){Debug.Log("POINTER route=blocked-modal");return;}
                if(!WorldViewport.Contains(pointer)){Debug.Log("POINTER route=letterbox");return;}
                var world=ScreenToWorld(pointer);
                if(overview)
                {
                    ToggleOverview();
                    PlaceCamera(world);
                    Debug.Log($"POINTER route=overview camera={CameraPosition}");
                    return;
                }
                var id=Hit(world);
                Debug.Log($"POINTER route=world target={id??"none"} world={world}");
                SetSelection(id);
                WorldClicked(id);
            }
            if(ModalInput){if(input.key!=KeyCode.None)Shortcut(input.key);return;}
            if(input.key==KeyCode.M)
            {
                ToggleOverview();
                return;
            }
            if(input.key==KeyCode.Home)
            {
                if(overview)ToggleOverview();
                SetView(HomeWidth,HomePosition,"home");
                Debug.Log($"CAM_HOME {CameraPosition}");
                return;
            }
            if(input.wheel!=0)
            {
                if(OverUi(ui)){Debug.Log("WHEEL route=blocked-ui");return;}
                if(!WorldViewport.Contains(pointer) || overview)return;
                int direction=input.wheel>0?-1:1;
                int index=Array.IndexOf(ZoomWidths,viewWidth);
                int next=ZoomWidths[Mathf.Clamp(index+direction,0,ZoomWidths.Length-1)];
                if(next==viewWidth)return;
                int nextHeight=next*9/16;
                int nextScale=IntegerScale(next,nextHeight);
                var at=ScreenToWorld(pointer);
                int nextWidthOnScreen=next*nextScale,nextHeightOnScreen=nextHeight*nextScale;
                Vector2 nextScreenCenter=new((Screen.width-nextWidthOnScreen)/2+nextWidthOnScreen*.5f,
                                             (Screen.height-nextHeightOnScreen)/2+nextHeightOnScreen*.5f);
                var nextCenter=at-(pointer-nextScreenCenter)/(CozyArt.Ppu*nextScale);
                SetView(next,nextCenter,"wheel");
                return;
            }
            if(!overview && (input.pan!=Vector2.zero || input.drag!=Vector2.zero))
            {
                // Keep an unsnapped center so low speeds don't get lost to pixel rounding.
                Vector2 delta=input.pan.normalized*(13f*Time.deltaTime)-input.drag/(CozyArt.Ppu*PixelScale);
                if(input.drag==Vector2.zero || !OverUi(ui))PlaceCamera(viewCenter+delta);
            }
            if(!overview && input.key!=KeyCode.None)Shortcut(input.key);
        }

        void ToggleOverview()
        {
            overview=!overview;
            if(overview)
            {
                previousWidth=viewWidth;
                overviewCenter=CameraPosition;
                SetView(mapWidth,Vector2.zero,"map");
            }
            else SetView(previousWidth,overviewCenter,"map return");
        }

        void SetView(int width,Vector2 center,string reason)
        {
            viewWidth=width;viewHeight=viewWidth*9/16;
            pixels.refResolutionX=viewWidth;pixels.refResolutionY=viewHeight;
            sceneCamera.orthographicSize=viewHeight/(2f*CozyArt.Ppu);
            PlaceCamera(center);
            Debug.Log($"CAM_VIEW {reason} native={viewWidth}x{viewHeight} scale={PixelScale} center={CameraPosition}");
        }

        void PlaceCamera(Vector2 at)
        {
            var limit=new Vector2((mapWidth-viewWidth)/32f,(mapHeight-viewHeight)/32f);
            viewCenter=new Vector2(Mathf.Clamp(at.x,-limit.x,limit.x),Mathf.Clamp(at.y,-limit.y,limit.y));
            Vector2 p=CozyArt.Snap(viewCenter);
            sceneCamera.transform.position=new Vector3(p.x,p.y,-10);
        }

        protected bool InvokeHud(string id)
        {
            foreach(var h in controls)
                if(h.id==id)
                {
                    Debug.Log($"KEY route=ui id={id} enabled={h.enabled}");
                    if(h.enabled && (!ModalInput || ModalControl(h.id)))h.handler();
                    return h.enabled;
                }
            return false;
        }

        protected SpriteRenderer CreateView(string name)
        {
            var node=new GameObject(name);
            node.transform.SetParent(transform,false);
            var view=node.AddComponent<SpriteRenderer>();
            view.sharedMaterial=spriteMaterial;
            return view;
        }

        protected SpriteRenderer GroundShadow(Vector2 at,float width=1,float height=1)
        {
            var shadow=CreateView("Contact shadow");
            shadow.sprite=art.Prop("Plate");
            shadow.color=new Color(1,1,1,.72f);
            shadow.sortingOrder=-2500;
            shadow.transform.position=CozyArt.Snap(at+new Vector2(.125f,-.0625f));
            shadow.transform.localScale=new Vector3(width/1.1875f,height,1);
            return shadow;
        }

        protected SpriteRenderer Prop(string name,Vector2 at,int orderOffset=0,bool shadow=true)
        {
            var picture=CreateView(name);
            picture.sprite=art.Prop(name);
            picture.transform.position=CozyArt.Snap(at);
            picture.sortingOrder=CozyArt.Order(at.y)+orderOffset;
            if(shadow && name!="Plate")
            {
                float width=name switch {"Cottage" or "Vault"=>2.65f,"Apple" or "Birch" or "Counter"=>1.65f,
                                          "Stove" or "Fence"=>1.3f,_=>.8f};
                GroundShadow(at,width);
            }
            return picture;
        }

        protected void BeginUi()
        {
            savedMatrix=GUI.matrix;
            GUI.matrix=Matrix4x4.TRS(new Vector3(UiOrigin.x,Screen.height-UiOrigin.y-540*UiScale),Quaternion.identity,
                                    new Vector3(UiScale,UiScale,1));
            if(major==null)
            {
                korean=Font.CreateDynamicFontFromOSFont(new[]{"Malgun Gothic","맑은 고딕","Arial"},16);
                major=new GUIStyle(GUI.skin.label){font=korean,fontSize=27,fontStyle=FontStyle.Bold,wordWrap=false};
                normal=new GUIStyle(GUI.skin.label){font=korean,fontSize=16,wordWrap=false};
                small=new GUIStyle(GUI.skin.label){font=korean,fontSize=13,fontStyle=FontStyle.Bold,wordWrap=false};
                button=new GUIStyle(small){alignment=TextAnchor.MiddleCenter};
            }
            if(Event.current.type!=EventType.Repaint)return;
            controls.Clear();panels.Clear();hasUi=true;
            if(overview || ModalInput)return;
            if(Selected!=null)OutlineTarget(Selected,new Color32(232,165,68,255));
            if(WorldViewport.Contains(pointer))
            {
                var hover=Hit(ScreenToWorld(pointer));
                if(hover!=null && hover!=Selected)OutlineTarget(hover,new Color32(255,237,173,192));
            }
        }

        protected void EndUi()
        {
            if(CropCapture.Active && Event.current.type==EventType.Repaint && hasUi)
            {
                var at=ScreenToUi(pointer);
                ColorRect(at.x-1,at.y-1,8,3,Ink);
                ColorRect(at.x-1,at.y-1,3,8,Ink);
                ColorRect(at.x,at.y,6,1,Color.white);
                ColorRect(at.x,at.y,1,6,Color.white);
            }
            GUI.matrix=savedMatrix;
        }

        void OutlineTarget(string id,Color color)
        {
            if(!targets.TryGetValue(id,out var world))return;
            var area=WorldViewport;
            Vector2 top=WorldToScreen(new Vector2(world.xMin,world.yMax));
            Vector2 bottom=WorldToScreen(new Vector2(world.xMax,world.yMin));
            if(bottom.x<area.xMin || top.x>area.xMax || top.y<area.yMin || bottom.y>area.yMax)return;
            var a=ScreenToUi(new Vector2(Mathf.Clamp(top.x,area.xMin,area.xMax),Mathf.Clamp(top.y,area.yMin,area.yMax)));
            var b=ScreenToUi(new Vector2(Mathf.Clamp(bottom.x,area.xMin,area.xMax),Mathf.Clamp(bottom.y,area.yMin,area.yMax)));
            foreach(var x in new[]{a.x,b.x-2})
                foreach(var y in new[]{a.y,b.y-2})
                {
                    ColorRect(x==a.x?x:x-7,y,9,2,color);
                    ColorRect(x,y==a.y?y:y-7,2,9,color);
                }
        }

        protected void BlockUi(float x,float y,float w,float h)
        {
            if(Event.current.type==EventType.Repaint)panels.Add(new Rect(x,y,w,h));
        }

        protected void ColorRect(float x,float y,float w,float h,Color color)
        {
            if(w<=0 || h<=0)return;
            var old=GUI.color;GUI.color=color;
            GUI.DrawTexture(new Rect(x,y,w,h),Texture2D.whiteTexture);
            GUI.color=old;
        }

        protected void Card(float x,float y,float w,float h)
        {
            BlockUi(x,y,w,h);
            ColorRect(x+3,y+4,w,h,new Color(.16f,.23f,.23f,.55f));
            ColorRect(x,y,w,h,Ink);
            ColorRect(x+2,y+2,w-4,h-4,Cream);
        }

        protected void Label(float x,float y,float w,string s,int level=1,Color? c=null)
        {
            if(string.IsNullOrEmpty(s))return;
            var style=level==0?small:level==2?major:normal;
            style.normal.textColor=c??Ink;
            var text=new GUIContent(s);
            int font=style.fontSize;
            var usable=Mathf.Min(w,945-x);
            if(usable<=0)return;
            var measured=style.CalcSize(text);
            if(measured.x>usable)style.fontSize=Mathf.Max(10,Mathf.FloorToInt(font*(usable-5)/measured.x));
            GUI.Label(new Rect(x,y,usable,Mathf.Min(32,530-y)),text,style);
            style.fontSize=font;
        }

        protected void ActionButton(string id,float x,float y,float w,float h,string label,Action handler,
                                    bool enabled=true,bool active=false)
        {
            var rect=new Rect(x,y,w,h);
            if(Event.current.type==EventType.Repaint)
            {
                controls.Add((id,rect,handler,enabled));panels.Add(rect);
            }
            var hover=enabled && rect.Contains(ScreenToUi(pointer));
            ColorRect(x,y,w,h,!enabled?new Color32(160,159,133,255):active?Gold:hover?new Color32(79,130,92,255):Green);
            button.normal.textColor=Cream;
            var content=new GUIContent(label);
            int baseSize=button.fontSize;
            float measure=button.CalcSize(content).x;
            if(measure>w-4)button.fontSize=Mathf.Max(10,Mathf.FloorToInt(baseSize*(w-6)/measure));
            GUI.Label(rect,content,button);
            button.fontSize=baseSize;
        }

        protected Vector2 WorldHud(Vector2 at)=>ScreenToUi(WorldToScreen(at));

        protected void WorldLabel(Vector2 at,string title)
        {
            Vector2 point=WorldToScreen(at);
            var port=WorldViewport;
            if(!port.Contains(point))return;
            Vector2 label=ScreenToUi(point);
            if(label.y<65 || label.y>435)return;
            float left=Mathf.Max(12,ScreenToUi(new Vector2(port.xMin,0)).x+6);
            float right=Mathf.Min(948,ScreenToUi(new Vector2(port.xMax,0)).x-6);
            float width=Mathf.Clamp(title.Length*12+16,54,110);
            if(right-left<width)return;
            float x=Mathf.Clamp(label.x-width*.5f,left,right-width);
            ColorRect(x,label.y-1,width,19,new Color(.16f,.23f,.23f,.84f));
            Label(x+4,label.y-1,width-8,title,0,Cream);
        }
    }
}
