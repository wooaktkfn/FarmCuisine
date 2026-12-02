using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace FarmCuisine
{
    public struct DirectInput
    {
        public Vector2 point, pan, drag;
        public bool primaryDown, primaryHeld, primaryUp, cancel, dragHeld, focusLost;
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
                primaryDown=UnityEngine.Input.GetMouseButtonDown(0),
                primaryHeld=UnityEngine.Input.GetMouseButton(0),
                primaryUp=UnityEngine.Input.GetMouseButtonUp(0),
                cancel=UnityEngine.Input.GetMouseButtonDown(1),
                dragHeld=UnityEngine.Input.GetMouseButton(2),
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
        static readonly KeyCode[] Keys={KeyCode.Escape,KeyCode.Home,KeyCode.M,KeyCode.P,KeyCode.F};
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
        readonly List<(string id,Rect rect,Action handler,bool enabled,string hint)> controls=new();
        int routingFrame=-1;
        Rect routedArea;
        bool routingOnly,dragHeld,dragBlocked;
        bool primaryPressed, primaryCaptured, lostFocus;
        bool pressInWorld;
        string pressControl, pressTarget;
        Rect pressArea;
        Vector2 pressPoint;
        string hoveredControl,pressedControl;
        float hoveredAt,pressedAt;
        GUIStyle major,normal,small,button,number,paragraph;
        Font korean;
        int mapWidth,mapHeight,viewWidth,viewHeight;
        bool overview;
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
        protected virtual void DrawInterface(){}
        protected virtual bool TargetWorld(Vector2 world)=>false;
        protected virtual void NavigationChanged(){}
        protected virtual bool ShowWorldTargetHover=>true;
        protected virtual bool DismissInterface()=>false;
        protected virtual bool CapturePrimary(string id,Vector2 screen)=>false;
        protected virtual void ReleaseCapturedPrimary(string target,string blockedReason,Vector2 screen){}
        protected virtual void CancelCapturedPrimary(string reason){}
        protected virtual void InterfaceBackdropClicked(){}
        protected bool Painting=>!routingOnly;
        protected Vector2 InterfacePointer=>ScreenToUi(pointer);
        protected bool IsOverInterface(Vector2 point)=>OverUi(point);
        protected bool InterfacePointInWorld(Vector2 point)=>InWorld(UiToScreen(point));
        protected Vector2? WorldPointer=>!overview && !ModalInput && InWorld(pointer) && !OverUi(InterfacePointer)
            ?ScreenToWorld(pointer):null;
        protected string PointerTarget=>WorldPointer is Vector2 world?Hit(world):null;
        bool InScreen(Vector2 at)=>new Rect(0,0,Screen.width,Screen.height).Contains(at);
        bool InWorld(Vector2 at)=>InScreen(at) && WorldViewport.Contains(at);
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
            RefreshRouting();
            foreach(var h in controls)
                if(h.id==id){screen=UiToScreen(h.rect.center);return true;}
            screen=default;
            return false;
        }

        public bool TryTarget(string id,out Vector2 screen)
        {
            if(!targets.TryGetValue(id,out var area)){screen=default;return false;}
            screen=WorldToScreen(area.center);
            RefreshRouting();
            return !ModalInput && InWorld(screen) && !OverUi(ScreenToUi(screen));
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

        void RefreshRouting()
        {
            if(routingFrame==Time.frameCount && routedArea==Screen.safeArea)return;
            controls.Clear();
            panels.Clear();
            routingOnly=true;
            try
            {
                DrawInterface();
                DrawTooltip();
            }
            finally{routingOnly=false;}
            StampRouting();
        }

        void StampRouting()
        {
            routingFrame=Time.frameCount;
            routedArea=Screen.safeArea;
        }

        void TrackPointer(Vector2 ui)
        {
            string id=null;
            for(int i=controls.Count-1;i>=0;i--)
            {
                if(!controls[i].rect.Contains(ui))continue;
                id=controls[i].id;
                break;
            }
            if(id==hoveredControl)return;
            hoveredControl=id;
            hoveredAt=Time.time;
        }

        void OnApplicationFocus(bool focused)
        {
            if(!focused && !CropCapture.Active)lostFocus=true;
        }

        int ControlAt(Vector2 ui)
        {
            for(int i=controls.Count-1;i>=0;i--)
                if(controls[i].rect.Contains(ui))return i;
            return -1;
        }

        void StartPrimary(Vector2 ui)
        {
            if(primaryPressed)CancelPrimary("new-press");
            if(!InScreen(pointer))return;
            primaryPressed=true;
            pressPoint=pointer;
            pressArea=Screen.safeArea;
            int index=ControlAt(ui);
            pressControl=index<0?null:controls[index].id;
            primaryCaptured=pressControl!=null && CapturePrimary(pressControl,pointer);
            pressInWorld=!ModalInput && !OverUi(ui) && InWorld(pointer);
            pressTarget=pressInWorld && !overview?Hit(ScreenToWorld(pointer)):null;
            routingFrame=-1;
        }

        void EndPrimary(Vector2 ui)
        {
            if(!primaryPressed)return;
            RefreshRouting();
            string initialControl=pressControl, initialTarget=pressTarget;
            bool captured=primaryCaptured, worldPress=pressInWorld;
            Vector2 began=pressPoint;
            ClearPrimary();
            if(captured)
            {
                string blocked=!InScreen(pointer)?"outside":OverUi(ui)?"ui":
                    !InWorld(pointer)?"letterbox":overview || ModalInput?"mode":null;
                ReleaseCapturedPrimary(blocked==null?Hit(ScreenToWorld(pointer)):null,blocked,pointer);
                return;
            }
            int index=ControlAt(ui);
            if(index>=0)
            {
                var h=controls[index];
                if(h.id!=initialControl)return;
                Debug.Log($"POINTER route=ui id={h.id} enabled={h.enabled}");
                if(h.enabled && h.handler!=null)
                {
                    pressedControl=h.id;
                    pressedAt=Time.time;
                    h.handler();
                }
                return;
            }
            if(ModalInput){Debug.Log("POINTER route=blocked-modal");return;}
            if(OverUi(ui)){Debug.Log("POINTER route=blocked-ui");InterfaceBackdropClicked();return;}
            if(!InScreen(pointer)){Debug.Log("POINTER route=outside");return;}
            if(!InWorld(pointer)){Debug.Log("POINTER route=letterbox");return;}
            if(!worldPress || (pointer-began).sqrMagnitude>Mathf.Pow(12*UiScale,2))return;
            var world=ScreenToWorld(pointer);
            if(overview)
            {
                ToggleMap();
                PlaceCamera(world);
                Debug.Log($"POINTER route=overview camera={CameraPosition}");
                return;
            }
            if(TargetWorld(world))
            {
                Debug.Log($"POINTER route=targeting world={world}");
                return;
            }
            var id=Hit(world);
            if(initialTarget!=id)return;
            Debug.Log($"POINTER route=world target={id??"none"} world={world}");
            SetSelection(id);
            WorldClicked(id);
        }

        void ClearPrimary()
        {
            routingFrame=-1;
            primaryPressed=primaryCaptured=pressInWorld=false;
            pressControl=pressTarget=null;
        }

        protected void CancelPrimary(string reason)
        {
            bool captured=primaryCaptured;
            ClearPrimary();
            if(captured)CancelCapturedPrimary(reason);
        }

        protected void PollControls()
        {
            var input=DirectInput.Read();
            pointer=input.point;
            Vector2 ui=InterfacePointer;
            bool holding=input.dragHeld || input.drag!=Vector2.zero;
            if(input.primaryDown || input.primaryUp || input.cancel || input.wheel!=0 ||
                holding&&!dragHeld || routedArea!=Screen.safeArea)RefreshRouting();
            TrackPointer(ui);
            if(holding && !dragHeld)dragBlocked=!InWorld(pointer) || OverUi(ui) || ModalInput || overview || primaryPressed;
            dragHeld=holding;
            if(lostFocus || input.focusLost)
            {
                lostFocus=false;
                CancelPrimary("focus");
                return;
            }
            if(primaryPressed && pressArea!=Screen.safeArea)
            {
                CancelPrimary("resize");
                return;
            }
            if(input.cancel || input.key==KeyCode.Escape)
            {
                if(primaryPressed){CancelPrimary(input.cancel?"right":"escape");return;}
                if(input.key!=KeyCode.Escape && (!InScreen(pointer) || !InWorld(pointer) && !OverUi(ui)))return;
                routingFrame=-1;
                if(CancelMode() || DismissInterface())return;
                if(overview)ToggleMap();
                else if(ModalInput)return;
                else if(Selected!=null)SetSelection(null);
                else if(!input.cancel)ExitRequested();
                return;
            }
            if(primaryPressed && input.key==KeyCode.P)
            {
                CancelPrimary("pause");
                Shortcut(input.key);
                return;
            }
            if(input.primaryDown)StartPrimary(ui);
            if(input.primaryUp)EndPrimary(ui);
            if(input.primaryUp || input.primaryDown)return;
            if(primaryPressed)
            {
                if(!input.primaryHeld)CancelPrimary("lost-release");
                return;
            }
            if(input.key!=KeyCode.None)
            {
                routingFrame=-1;
                if(ModalInput){Shortcut(input.key);return;}
                if(input.key==KeyCode.M){ToggleMap();return;}
                if(input.key==KeyCode.Home){ReturnHome();return;}
                if(!overview)Shortcut(input.key);
                return;
            }
            if(ModalInput || overview)return;
            if(input.wheel!=0)
            {
                if(OverUi(ui)){Debug.Log("WHEEL route=blocked-ui");return;}
                if(!InWorld(pointer))return;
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
                NavigationChanged();
                SetView(next,nextCenter,"wheel");
                return;
            }
            bool dragAllowed=holding && !dragBlocked && InWorld(pointer) && !OverUi(ui);
            if(input.drag!=Vector2.zero && !dragAllowed)Debug.Log("DRAG route=blocked-ui");
            Vector2 delta=input.pan.normalized*(13f*Time.deltaTime);
            if(dragAllowed)delta-=input.drag/(CozyArt.Ppu*PixelScale);
            if(delta!=Vector2.zero)
            {
                NavigationChanged();
                PlaceCamera(viewCenter+delta);
            }
        }

        protected void ToggleMap()
        {
            DismissInterface();
            NavigationChanged();
            ToggleOverview();
        }

        protected void ReturnHome()
        {
            DismissInterface();
            NavigationChanged();
            if(overview)ToggleOverview();
            SetView(HomeWidth,HomePosition,"home");
            Debug.Log($"CAM_HOME {CameraPosition}");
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
                number=new GUIStyle(major){fontSize=20};
                paragraph=new GUIStyle(small){wordWrap=true,fontStyle=FontStyle.Normal};
            }
            if(!overview && !ModalInput && ShowWorldTargetHover)
            {
                if(Selected!=null)OutlineTarget(Selected,new Color32(232,165,68,255));
                string hover=hoveredControl!=null && targets.ContainsKey(hoveredControl)?hoveredControl:
                    WorldPointer is Vector2 world?Hit(world):null;
                if(hover!=null && hover!=Selected)OutlineTarget(hover,new Color32(255,237,173,192));
            }
            controls.Clear();
            panels.Clear();
        }

        protected void EndUi()
        {
            DrawTooltip();
            StampRouting();
            if(CropCapture.Active)
            {
                var at=InterfacePointer;
                ColorRect(at.x-1,at.y-1,8,3,Ink);
                ColorRect(at.x-1,at.y-1,3,8,Ink);
                ColorRect(at.x,at.y,6,1,Color.white);
                ColorRect(at.x,at.y,1,6,Color.white);
            }
            GUI.matrix=savedMatrix;
        }

        void DrawTooltip()
        {
            if(hoveredControl==null || Time.time-hoveredAt<.42f)return;
            foreach(var h in controls)
            {
                if(h.id!=hoveredControl || string.IsNullOrEmpty(h.hint) || !h.rect.Contains(InterfacePointer))continue;
                const int width=260,height=58;
                float x=Mathf.Clamp(h.rect.x,12,948-width);
                float y=h.rect.y>=80?h.rect.y-height-5:h.rect.yMax+5;
                if(h.rect.y>=420)
                {
                    x=354;
                    y=66;
                    // Leave the warning and any open forecast or crop details visible.
                    while(y<238 && panels.Exists(panel=>panel.Overlaps(new Rect(x,y,width,height))))y+=59;
                    if(y>=238)return;
                }
                else if(h.rect.y<125 && h.rect.x>700)y=143;
                Card(x,y,width,height);
                Paragraph(x+9,y+5,width-18,height-10,h.hint);
                break;
            }
        }

        protected void OutlineTarget(string id,Color color)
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
            panels.Add(new Rect(x,y,w,h));
        }

        protected void ColorRect(float x,float y,float w,float h,Color color)
        {
            if(routingOnly || w<=0 || h<=0)return;
            var old=GUI.color;GUI.color=color;
            GUI.DrawTexture(new Rect(x,y,w,h),Texture2D.whiteTexture);
            GUI.color=old;
        }

        protected void Card(float x,float y,float w,float h)
        {
            BlockUi(x,y,w,h);
            ColorRect(x+2,y+4,w,h,new Color32(42,44,28,96));
            ColorRect(x+2,y,w-4,h,new Color32(82,61,41,255));
            ColorRect(x,y+2,w,h-4,new Color32(82,61,41,255));
            ColorRect(x+2,y+2,w-4,h-4,new Color32(244,229,192,255));
            ColorRect(x+3,y+2,w-6,2,new Color32(255,247,219,255));
            ColorRect(x+2,y+h-5,w-4,3,new Color32(208,180,129,255));
        }

        protected void Paragraph(float x,float y,float w,float h,string value,Color? shade=null)
        {
            if(routingOnly || string.IsNullOrEmpty(value))return;
            paragraph.normal.textColor=shade??Ink;
            GUI.Label(new Rect(x,y,w,h),value,paragraph);
        }

        protected void Label(float x,float y,float w,string s,int level=1,Color? c=null)
        {
            if(routingOnly || string.IsNullOrEmpty(s))return;
            var style=level switch{0=>small,2=>major,3=>number,_=>normal};
            style.normal.textColor=c??Ink;
            var text=new GUIContent(s);
            int font=style.fontSize;
            var usable=Mathf.Min(w,948-x);
            if(usable<=0)return;
            var measured=style.CalcSize(text);
            if(measured.x>usable)style.fontSize=Mathf.Max(12,Mathf.FloorToInt(font*(usable-5)/measured.x));
            GUI.Label(new Rect(x,y,usable,Mathf.Min(40,539-y)),text,style);
            style.fontSize=font;
        }

        protected void ActionButton(string id,float x,float y,float w,float h,string label,Action handler,
                                    bool enabled=true,bool active=false,string hint=null,bool tile=false)
        {
            var rect=new Rect(x,y,w,h);
            if(!ModalInput || ModalControl(id))
            {
                controls.Add((id,rect,handler,enabled,hint));
                panels.Add(rect);
            }
            if(routingOnly)return;
            bool hover=(!ModalInput || ModalControl(id)) && rect.Contains(InterfacePointer);
            bool pressed=enabled && (id==pressControl && primaryPressed && hover ||
                                      id==pressedControl && Time.time-pressedAt<.10f);
            var edge=active?new Color32(153,101,40,255):new Color32(79,78,55,255);
            Color fill=tile
                ?!enabled?new Color32(220,207,178,255):active?new Color32(250,222,158,255):hover?new Color32(255,241,201,255):new Color32(236,221,186,255)
                :!enabled?new Color32(218,205,172,255):active?new Color32(133,81,37,255):pressed?new Color32(35,66,52,255):
                    hover?new Color32(76,128,87,255):new Color32(47,95,68,255);
            ColorRect(x+1,y+(pressed?1:2),w,h,new Color32(50,48,30,88));
            ColorRect(x,y+(pressed?1:0),w,h,edge);
            ColorRect(x+1,y+(pressed?2:1),w-2,h-3,fill);
            ColorRect(x+2,y+(pressed?2:1),w-4,1,new Color(1,1,.79f,pressed?.06f:active?.52f:.30f));
            ColorRect(x+1,y+h-3,w-2,2,new Color(.17f,.15f,.08f,pressed?.08f:.19f));
            if(string.IsNullOrEmpty(label))return;
            button.normal.textColor=tile || !enabled?Ink:Cream;
            var content=new GUIContent(label);
            GUI.Label(new Rect(rect.x,rect.y+(pressed?1:-1),rect.width,rect.height),content,button);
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
