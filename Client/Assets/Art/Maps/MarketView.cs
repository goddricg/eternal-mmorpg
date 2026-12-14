using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Unity.Profiling;
using Eternal.Shared;
using Map = Eternal.Shared.Map;

public sealed partial class MarketView : MonoBehaviour
{
    [Range(22,25)] public float fov=24;
    [Range(34,38)] public float pitch=36;
    [Range(20,24)] public float distance=22;
    [Range(.2f,.6f)] public float fade=.30f;
    [Range(.6f,1.3f)] public float scale=1f;
    public Vector3 sunDirection=new Vector3(49,-46,0);
    public Color key=new Color(1,.88f,.72f), ambient=new Color(.71f,.78f,.96f),
        shadow=new Color(.59f,.58f,.79f), river=new Color(.14f,.79f,.78f), fog=new Color(.85f,.88f,.98f);
    public float lightPower=1.2f, windStrength=.052f, fogDensity=.011f;
    public Material environment, water, wind, sprite;
    public VolumeProfile profile;
    public Sprite[] frames;
    readonly List<BuildingOcclusionFade> walls=new List<BuildingOcclusionFade>();
    readonly Dictionary<int,DirectionalSpriteController> actors=new Dictionary<int,DirectionalSpriteController>();
    Camera cam;
    Light sun;
    LocalConnection link;
    DirectionalSpriteController self;
    [Range(.05f,.6f)] public float dragDegreesPerPixel=.25f;
    float orbit=-70;
    bool dragging;
    Mouse qaMouse;
    bool neutralReview;
    public Shader pulseShader;
    GameObject pulse;
    Material pulseMaterial;
    const float PulseSeconds=.56f;
    float pulseStart;
    int zoomStep;
    float zoomRatio=1;
    string zoomLabel="100%";

    void SetZoom(int step)
    {
        zoomStep=Mathf.Clamp(step,-8,5);
        zoomLabel=zoomStep==0?"100%":(zoomStep>0?"IN ":"OUT ")+(100+10*Mathf.Abs(zoomStep))+"%";
    }

    void ClickGround(Vector2 cursor)
    {
        Vector3 point=Pick(cursor);
        var goal=new System.Numerics.Vector2(point.x,point.z);
        if(!Map.All[grid.id].Contains(goal))return;
        // Feedback acknowledges the click. Only the server accepts the path.
        link.Walk(grid.id,0,point);
        pulse.transform.position=point+Vector3.up*.023f;
        pulseStart=Time.unscaledTime;
        pulse.SetActive(true);
    }

    void OnDestroy()
    {
        if(pulseMaterial)Destroy(pulseMaterial);
    }

    void UpdateOrbit(bool pressed,bool held,float dx,bool overMap)
    {
        if(!held) dragging=false;
        else if(pressed) dragging=!overMap;
        else if(dragging) orbit=Mathf.Clamp(orbit+dx*dragDegreesPerPixel,-90,90);
    }
    void OnApplicationFocus(bool focused)
    {
        if(!focused) dragging=false;
    }
    Texture2D mini;
    readonly MarketGrid grid=Map.All[MarketGrid.Name].Grid;
    public void AddFade(GameObject go,float[] bounds,float height)
    {
        var box=go.AddComponent<BoxCollider>();
        box.center=new Vector3((bounds[0]+bounds[2])/2,height*.5f,(bounds[1]+bounds[3])/2);
        box.size=new Vector3(bounds[2]-bounds[0],height,bounds[3]-bounds[1]);
        walls.Add(new BuildingOcclusionFade(box,go.GetComponent<Renderer>()));
    }

    public void AddCrownFade(GameObject go,float x,float z)
    {
        var sphere=go.AddComponent<SphereCollider>();
        sphere.center=new Vector3(x,3.48f,z);
        sphere.radius=1.86f;
        walls.Add(new BuildingOcclusionFade(sphere,go.GetComponent<Renderer>()));
    }

    void Start()
    {
        cam=new GameObject("Market Orbit").AddComponent<Camera>();
        cam.allowHDR=true;
        cam.nearClipPlane=.15f;
        cam.farClipPlane=90;
        cam.clearFlags=CameraClearFlags.SolidColor;
        cam.backgroundColor=fog;
        cam.GetUniversalAdditionalCameraData().renderPostProcessing=true;
        var volume=gameObject.AddComponent<Volume>();
        volume.isGlobal=true;
        volume.sharedProfile=profile;
        sun=new GameObject("Afternoon").AddComponent<Light>();
        sun.type=LightType.Directional;
        sun.shadows=LightShadows.Soft;
        sun.shadowBias=.03f;
        sun.shadowNormalBias=.25f;
        RenderSettings.sun=sun;
        RenderSettings.ambientMode=AmbientMode.Flat;
        RenderSettings.fog=true;
        RenderSettings.fogMode=FogMode.ExponentialSquared;
        new MarketArchitecture(this);
        pulse=GameObject.CreatePrimitive(PrimitiveType.Quad);
        pulse.name="Walk destination";
        pulse.transform.SetParent(transform,false);
        pulse.transform.rotation=Quaternion.Euler(90,0,0);
        Destroy(pulse.GetComponent<Collider>());
        var ring=pulse.GetComponent<Renderer>();
        ring.shadowCastingMode=ShadowCastingMode.Off;
        pulseMaterial=new Material(pulseShader);
        ring.sharedMaterial=pulseMaterial;
        pulse.SetActive(false);
        mini=new Texture2D((int)(grid.width/grid.cellSize),(int)(grid.depth/grid.cellSize));
        mini.filterMode=FilterMode.Point;
        for(int i=0;i<mini.width;i++)
        for(int j=0;j<mini.height;j++)
        {
            var cell=grid.At(i,j);
            mini.SetPixel(i,j,cell==MarketGrid.Cell.Water?new Color(.15f,.56f,.6f):
                cell==MarketGrid.Cell.Blocked?new Color(.56f,.26f,.16f):new Color(.9f,.78f,.59f));
            if(cell==MarketGrid.Cell.Water)
                mini.SetPixel(i,j,Color.Lerp(new Color(.36f,.85f,.83f),new Color(.08f,.39f,.5f), (i-44)/13f));
            if(cell!=MarketGrid.Cell.Blocked) continue;
            foreach(var region in grid.regions)
            {
                var b=region.bounds;
                float x=(i+.5f)*grid.cellSize-grid.width*.5f,z=(j+.5f)*grid.cellSize-grid.depth*.5f;
                if(x<b[0] || x>b[2] || z<b[1] || z>b[3]) continue;
                Color ink=region.kind=="tree"?new Color(.22f,.43f,.19f):
                    region.kind=="quay"?new Color(.54f,.31f,.27f):
                    region.kind=="stall"?new Color(.73f,.14f,.21f):
                    x<(b[0]+b[2])*.5f?new Color(.57f,.25f,.19f):new Color(.79f,.4f,.22f);
                mini.SetPixel(i,j,ink);
            }
        }
        mini.Apply();
        var args=Environment.GetCommandLineArgs();
        if(Array.IndexOf(args,"--market-qa")>=0) StartCoroutine(Inspect());
        else if(Array.IndexOf(args,"--sprite-f8")>=0) StartCoroutine(InspectPaperdoll());
        else if(Array.IndexOf(args,"--sprite-bench")>=0) StartCoroutine(InspectSprites());
        else if(Array.IndexOf(args,"--sprite-lead")>=0) StartCoroutine(InspectPair(true));
        else if(Array.IndexOf(args,"--sprite-observe")>=0) StartCoroutine(InspectPair(false));
    }

    Vector3 Pick(Vector2 point)
    {
        var ray=cam.ScreenPointToRay(point);
        var plane=new Plane(Vector3.up,0);
        return plane.Raycast(ray,out float t)?ray.GetPoint(t):Vector3.positiveInfinity;
    }
    Rect Panel=>new Rect(Screen.width-166,18,148,194);
    void Update()
    {
        if(!link) link=FindAnyObjectByType<LocalConnection>();
        if(!link)return;
        while(link.TryDequeueEvent(out var e))
        {
            switch(e.Kind)
            {
                case NetworkEventKind.Disconnected:
                    foreach(var actor in actors.Values) Destroy(actor.gameObject);
                    actors.Clear(); self=null; pulse.SetActive(false); break;
                case NetworkEventKind.Despawn:
                    if(actors.Remove(e.Despawn.EntityId,out var old)) Destroy(old.gameObject);
                    break;
                case NetworkEventKind.Self:
                case NetworkEventKind.Spawn:
                case NetworkEventKind.Update:
                    var s=e.Entity;
                    if(s.MapId!=MarketGrid.Name) break;
                    var p=new Vector3(s.X,0,s.Z);
                    if(!actors.TryGetValue(s.EntityId,out var a))
                    {
                        a=new GameObject("Adventure "+s.EntityId).AddComponent<DirectionalSpriteController>();
                        a.Init(this,p);
                        actors.Add(s.EntityId,a);
                        Debug.Log("MARKET_ACTORS "+actors.Count);
                    }
                    a.Receive(s);
                    if(e.Kind==NetworkEventKind.Self)self=a;
                    break;
            }
        }
        if(self && qaMouse==null && Keyboard.current!=null) ReviewKeys(Keyboard.current);
        var reviewKeyboard = qaMouse==null ? Keyboard.current : qaKeyboard;
        if(self && reviewKeyboard!=null && reviewKeyboard.f8Key.wasPressedThisFrame)
        {
            neutralReview=!neutralReview;
            self.Actor.ShowNeutral(neutralReview);
        }
        var m=qaMouse??Mouse.current;
        if(!self || m==null)return;
        var cursor=m.position.ReadValue();
        bool overMap=Panel.Contains(new Vector2(cursor.x,Screen.height-cursor.y));
        UpdateOrbit(m.rightButton.wasPressedThisFrame,m.rightButton.isPressed,m.delta.ReadValue().x,overMap);
        if(overMap)return;
        float wheel=m.scroll.ReadValue().y;
        if(m.middleButton.wasPressedThisFrame)SetZoom(0);
        else if(wheel!=0)
        {
            // Input System may deliver normalized values or Windows wheel units.
            int ticks=Mathf.Max(1,Mathf.RoundToInt(Mathf.Abs(wheel)/120f));
            SetZoom(zoomStep+(wheel>0?ticks:-ticks));
        }
        if(!m.rightButton.isPressed && m.leftButton.wasPressedThisFrame)ClickGround(cursor);
    }
    void LateUpdate()
    {
        // Advance first so actor and camera use the same frame's pose.
        foreach(var actor in actors.Values)actor.Advance(Time.deltaTime);
        var focus=self?self.transform.position:Vector3.zero;
        focus.y=.8f;
        cam.fieldOfView=fov;
        cam.transform.rotation=Quaternion.Euler(pitch,35+orbit,0);
        // At fixed FOV, projected size varies inversely with distance.
        float requested=zoomStep>0?1f/(1f+.1f*zoomStep):1f-.1f*zoomStep;
        zoomRatio=Mathf.MoveTowards(zoomRatio,requested,Time.unscaledDeltaTime*2.6f);
        cam.transform.position=focus-cam.transform.forward*(distance*zoomRatio);
        if(pulse.activeSelf)
        {
            float age=(Time.unscaledTime-pulseStart)/PulseSeconds;
            if(age>=1)pulse.SetActive(false);
            else
            {
                pulse.transform.localScale=Vector3.one*(1.55f*Mathf.Sqrt(zoomRatio));
                pulseMaterial.SetFloat("_Progress",age);
            }
        }
        sun.transform.rotation=Quaternion.Euler(sunDirection);
        sun.color=key;sun.intensity=lightPower;
        RenderSettings.ambientLight=ambient;
        RenderSettings.fogColor=fog;
        RenderSettings.fogDensity=fogDensity/zoomRatio;
        Shader.SetGlobalColor("_ShadowTint",shadow.linear);
        Shader.SetGlobalColor("_WaterColor",river.linear);
        Shader.SetGlobalFloat("_WindStrength",windStrength);
        Shader.SetGlobalFloat("_MarketSpriteDetail",Mathf.Clamp01((1.1f-zoomRatio)*10f)*.22f);
        foreach(var a in actors.Values)a.Face(cam,scale);
        foreach(var w in walls) w.Probe(cam.transform.position,focus,fade);
    }
    void OnGUI()
    {
        if(!mini)return;
        if(self && qaMouse==null)
            GUI.Box(new Rect(18,Screen.height-86,465,30),
                $"{AdventureActor.Data.frameSize}px  {AdventureActor.Sampling}    |    F6 128    F7 256    F9 512    F10 Filter    F8 Layers");
        if(neutralReview && self)
            GUI.Box(new Rect(18,18,310,30),self.Actor.Layered ? "South neutral layers   |   F8 resume" :
                "F8 layers armed   |   stand still facing camera");
        var box=Panel;
        void Fill(Rect r,Color c){GUI.color=c;GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=Color.white;}
        var dark=new Color(.115f,.09f,.12f,.94f);
        var gold=new Color(1,.8f,.48f);
        Fill(box,gold);Fill(new Rect(box.x+2,box.y+2,144,190),dark);
        GUI.Label(new Rect(box.x+11,box.y+4,138,22),"REDWEIR          N ^");
        var area=new Rect(box.x+10,box.y+24,128,160);
        GUI.DrawTexture(area,mini);
        foreach(var a in actors.Values)
        {
            var p=a.transform.position;
            float x=area.x+area.width*(.5f+p.x/grid.width),y=area.y+area.height*(.5f-p.z/grid.depth);
            if(a==self)
            {
                var pivot=new Vector2(x,y);
                var saved=GUI.matrix;
                GUIUtility.RotateAroundPivot(cam.transform.eulerAngles.y,pivot);
                Fill(new Rect(x-2,y-12,4,9),dark);
                Fill(new Rect(x-1,y-11,2,8),gold);
                GUI.matrix=saved;
            }
            Fill(new Rect(x-5,y-5,10,10),dark);
            Fill(new Rect(x-3,y-3,6,6),a==self?Color.yellow:Color.white);
        }
        var hint=new Rect(18,Screen.height-50,Mathf.Min(550,Screen.width-36),32);
        Fill(hint,dark);
        GUI.Label(new Rect(30,hint.y+6,hint.width-92,24),self?
            "Left click walk   |   Right drag orbit   |   Wheel zoom   |   Middle reset":"Connecting to Redweir...");
        GUI.color=gold;
        GUI.Label(new Rect(hint.xMax-76,hint.y+6,74,24),zoomLabel);
        GUI.color=Color.white;
    }

    IEnumerator InspectZoom()
    {
        Vector2 center=new Vector2(Screen.width*.5f,Screen.height*.5f);
        var wait=new WaitForSecondsRealtime(.6f);
        var neutral=new MouseState{position=center};
        var over=new MouseState{position=new Vector2(Panel.center.x,Screen.height-Panel.center.y),scroll=Vector2.up*120};
        InputSystem.QueueStateEvent(qaMouse,over.WithButton(MouseButton.Left));
        yield return null;
        Debug.Assert(!pulse.activeSelf && zoomStep==0,"Minimap zoom/click mismatch");
        InputSystem.QueueStateEvent(qaMouse,neutral);
        yield return null;
        float baseline=0;
        foreach(var test in new (string name,int ticks,float ratio)[]{
            ("normal",0,1),("zoom-in",7,1.5f),("zoom-out",-16,1f/1.8f),("reset",0,1)})
        {
            for(int tick=0;tick<Mathf.Abs(test.ticks);tick++)
            {
                var wheel=new MouseState{position=center,scroll=Vector2.up*Mathf.Sign(test.ticks)*120};
                InputSystem.QueueStateEvent(qaMouse,wheel);
                yield return null;
            }
            if(test.name=="reset")
            {
                var click=new MouseState{position=center};
                InputSystem.QueueStateEvent(qaMouse,click.WithButton(MouseButton.Middle));
                yield return null;
            }
            InputSystem.QueueStateEvent(qaMouse,neutral);
            yield return wait;
            Vector3 focus=self.transform.position+Vector3.up*.8f;
            float px=Vector3.Distance(cam.WorldToScreenPoint(focus),cam.WorldToScreenPoint(focus+cam.transform.right));
            if(test.name=="normal")baseline=px;
            Debug.Assert(Mathf.Abs(px/baseline-test.ratio)<.002f,"Zoom scale mismatch");
            Debug.Log($"SHOT {test.name} pxPerUnit={px:F2} scale={px/baseline:F4} label={zoomLabel}");
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(Application.dataPath,"..",test.name+".png"));
            yield return wait;
            var target=new Vector3(1,0,2);
            Debug.Assert(Vector3.Distance(Pick(cam.WorldToScreenPoint(target)),target)<.002f,"Zoom pick mismatch");
        }
        Debug.Assert(zoomStep==0 && !pulse.activeSelf,"Reset mismatch");
        Debug.Log("MARKET_ZOOM PASS");
    }

    IEnumerator InspectDiagonals()
    {
        SetZoom(-4);
        yield return new WaitForSecondsRealtime(.5f);
        foreach (int side in new[]{-1,1})
        {
            // Stop short of the foreground tree on the river side.
            var goal=new Vector3(side,0,-1)*(side<0?3f:1.5f);
            string label=side<0?"sw":"se";
            int sector=side<0?7:1;
            link.Walk(grid.id,0,goal);
            float deadline=Time.realtimeSinceStartup+5;
            bool captured=false, started=false;
            while (Vector3.Distance(self.transform.position,goal)>.005f && Time.realtimeSinceStartup<deadline)
            {
                yield return new WaitForEndOfFrame();
                if (!self.Actor.Walking) continue;
                Debug.Assert(self.Actor.Sector==sector,"Diagonal walk mismatch");
                if (!captured && self.Actor.Frame==0 && !started)
                {
                    AdventureChecks.Capture(label+"-start");
                    started=true;
                }
                if (!captured && self.Actor.Frame==1)
                {
                    AdventureChecks.Capture(label+"-walk");
                    captured=true;
                }
            }
            yield return new WaitForSecondsRealtime(.3f);
            Debug.Assert(started && captured && Vector3.Distance(self.transform.position,goal)<.005f &&
                self.Actor.Sector==sector && !self.Actor.Walking && self.Actor.Frame==0,"Diagonal stop mismatch");
            AdventureChecks.Capture(label+"-idle");
            yield return new WaitForSecondsRealtime(.3f);
            link.Walk(grid.id,0,Vector3.zero);
            deadline=Time.realtimeSinceStartup+5;
            while (self.transform.position.magnitude>.005f && Time.realtimeSinceStartup<deadline) yield return null;
            Debug.Assert(self.transform.position.magnitude<.005f,"Diagonal return mismatch");
        }
        SetZoom(0);
        yield return new WaitForSecondsRealtime(.5f);
        Debug.Log("ADVENTURE_DIAGONALS PASS SW SE OUT 140%");
    }

    IEnumerator Inspect()
    {
        // Isolate the entire QA route, including startup, from physical mouse input.
        qaMouse=InputSystem.AddDevice<Mouse>();
        yield return new WaitUntil(()=>self);
        yield return null;
        bool adventureQA=Array.IndexOf(Environment.GetCommandLineArgs(),"--adventure-qa")>=0;
        if(adventureQA)
        {
            float savedOrbit=orbit;
            orbit=-35;
            // Keep the startup fade out of the South reference capture.
            yield return new WaitForSecondsRealtime(1.5f);
            yield return AdventureChecks.Run(self, actors, cam);
            orbit=savedOrbit;
        }
        float original=orbit;
        UpdateOrbit(true,true,0,true);
        UpdateOrbit(false,true,900,false);
        Debug.Assert(orbit==original,"Minimap input mismatch");
        UpdateOrbit(true,true,0,false);
        UpdateOrbit(false,true,10000,false);
        Debug.Assert(orbit==90,"Right clamp mismatch");
        UpdateOrbit(false,true,-10000,false);
        UpdateOrbit(false,false,0,false);
        UpdateOrbit(false,false,900,false);
        Debug.Assert(orbit==-90,"Release or left clamp mismatch");
        orbit=original;
        // Run actual Input System frames against a virtual device, including release.
        var pointer=new MouseState{position=new Vector2(Screen.width*.5f,Screen.height*.5f)};
        InputSystem.QueueStateEvent(qaMouse,pointer.WithButton(MouseButton.Right));
        yield return null;
        pointer.delta=new Vector2(100,0);
        InputSystem.QueueStateEvent(qaMouse,pointer.WithButton(MouseButton.Right));
        yield return null;
        float dragged=Mathf.Clamp(original+100*dragDegreesPerPixel,-90,90);
        Debug.Assert(Mathf.Abs(orbit-dragged)<.01f,"Mouse drag mismatch");
        pointer=pointer.WithButton(MouseButton.Right,false);
        pointer.delta=Vector2.zero;
        InputSystem.QueueStateEvent(qaMouse,pointer);
        yield return null;
        pointer.delta=new Vector2(-50,0);
        InputSystem.QueueStateEvent(qaMouse,pointer);
        yield return null;
        Debug.Assert(Mathf.Abs(orbit-dragged)<.01f && !dragging,"Mouse release mismatch");
        Debug.Log("MARKET_ORBIT PASS");
        orbit=adventureQA?-35:original;
        yield return InspectZoom();
        if(adventureQA)
        {
            yield return InspectDiagonals();
            orbit=original;
        }
        using var draws=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
        using var batches=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Total Batches Count");
        var wait=new WaitForSecondsRealtime(.65f);
        var timing=new FrameTiming[1];
        int walkFrames=0;
        foreach(var step in new (string name,float x,float z,float yaw)[]{
            ("arrival",0,0,-70),("center",0,0,0),("left",0,0,-90),("right",0,0,90),("front",-3,0,-90),
            ("behind",-3,0,55),("diagonal",-3,0,0),("sprite",-3,0,-70),
            ("overview",0,3,-77),("river",4,2,-65),
            ("crossing",0,-4,-70),("lane",-9,-4,-70),("west",-9,0,-90)})
        {
            orbit=step.yaw;
            distance=step.name=="sprite"?20:step.name=="overview"?24:22;
            yield return null;
            self.CheckAngles(cam);
            var goal=new Vector3(step.x,0,step.z);
            var picked=Pick(cam.WorldToScreenPoint(goal));
            Debug.Assert(Vector3.Distance(goal,picked)<.002f,"Pick mismatch");
            // Use the actual mouse handler for the first walk after orbiting.
            if(step.name=="front")
            {
                pointer=new MouseState{position=cam.WorldToScreenPoint(goal)};
                InputSystem.QueueStateEvent(qaMouse,pointer.WithButton(MouseButton.Left));
                yield return null;
                InputSystem.QueueStateEvent(qaMouse,pointer.WithButton(MouseButton.Left,false));
            }
            else link.Walk(grid.id,0,picked);
            float deadline=Time.realtimeSinceStartup+5;
            bool captured=false;
            var from=self.transform.position;
            var previous=from;
            var legacy=from;
            int framesMoving=0, stalls=0, oldStalls=0;
            float error=0, oldError=0;
            while(Vector3.Distance(self.transform.position,goal)>.05f && Time.realtimeSinceStartup<deadline)
            {
                yield return new WaitForEndOfFrame();
                if(step.name=="front" && !captured && Time.unscaledTime-pulseStart>.16f)
                {
                    Debug.Assert(pulse.activeSelf && Vector3.Distance(pulse.transform.position,goal)<.03f,"Pulse position mismatch");
                    Debug.Log("SHOT click "+pulse.transform.position);
                    ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(Application.dataPath,"..","click.png"));
                    captured=true;
                }
                if(self.Actor.Walking) walkFrames|=1<<self.Actor.Frame;
                var current=self.transform.position;
                var old=Vector3.MoveTowards(legacy,self.Confirmed,6*Time.deltaTime);
                if(Vector3.Distance(from,current)>.5f && Vector3.Distance(goal,current)>.5f && Time.deltaTime>0)
                {
                    float speed=Vector3.Distance(current,previous)/Time.deltaTime;
                    float oldSpeed=Vector3.Distance(old,legacy)/Time.deltaTime;
                    if(speed<.1f)stalls++;
                    if(oldSpeed<.1f)oldStalls++;
                    error+=Mathf.Abs(speed-Protocol.MoveSpeed);
                    oldError+=Mathf.Abs(oldSpeed-Protocol.MoveSpeed);
                    framesMoving++;
                    var screen=cam.WorldToViewportPoint(current+Vector3.up*.8f);
                    Debug.Assert(Mathf.Abs(screen.x-.5f)<.001f && Mathf.Abs(screen.y-.5f)<.001f,"Follow mismatch");
                }
                previous=current;
                legacy=old;
            }
            if(framesMoving>0)
                Debug.Log($"MOTION {step.name} frames={framesMoving} stops={stalls} oldStops={oldStalls} mae={error/framesMoving:F4} oldMae={oldError/framesMoving:F4}");
            yield return wait;
            Debug.Assert(Vector3.Distance(self.transform.position,goal)<.05f,"Did not arrive");
            Debug.Assert(!pulse.activeSelf,"Pulse lifetime mismatch");
            float start=Time.realtimeSinceStartup;
            int count=0;
            double cpu=0,gpu=0;
            for(int k=0;k<45;k++){
                FrameTimingManager.CaptureFrameTimings();
                yield return null;
                if(FrameTimingManager.GetLatestTimings(1,timing)>0){cpu+=timing[0].cpuFrameTime;gpu+=timing[0].gpuFrameTime;count++;}
            }
            float coverage=1;
            foreach(var wall in walls)coverage=Mathf.Min(coverage,wall.coverage);
            var center=cam.WorldToViewportPoint(self.transform.position+Vector3.up*.8f);
            Debug.Assert(Mathf.Abs(center.x-.5f)<.005f && Mathf.Abs(center.y-.5f)<.005f &&
                center.z>cam.nearClipPlane && center.z<cam.farClipPlane,"Camera mismatch");
            Debug.Log($"SHOT {step.name} pos={self.transform.position} yaw={35+orbit} dist={distance} alpha={coverage} fps={45/(Time.realtimeSinceStartup-start):F2} cpu={cpu/Math.Max(1,count):F2} gpu={gpu/Math.Max(1,count):F2} draws={draws.LastValue} batches={batches.LastValue} MB={UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()/1048576} size={Screen.width}x{Screen.height} quality={QualitySettings.names[QualitySettings.GetQualityLevel()]} device={SystemInfo.graphicsDeviceName}");
            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(Application.dataPath,"..",step.name+".png"));
            yield return wait;
        }
        Debug.Assert(walkFrames==63 && !self.Actor.Walking,"Adventure walk cycle mismatch");
        Debug.Log("ADVENTURE_LOCAL frames="+walkFrames+" idle="+!self.Actor.Walking);
        InputSystem.RemoveDevice(qaMouse);
        qaMouse=null;
        Application.Quit();
    }
}
