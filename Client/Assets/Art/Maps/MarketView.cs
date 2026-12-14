using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Unity.Profiling;
using Eternal.Shared;
using Map = Eternal.Shared.Map;

public sealed class MarketView : MonoBehaviour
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
    float orbit=-70;
    Texture2D mini;
    readonly MarketGrid grid=Map.All[MarketGrid.Name].Grid;
    public void AddFade(GameObject go,float[] bounds,float height)
    {
        var box=go.AddComponent<BoxCollider>();
        box.center=new Vector3((bounds[0]+bounds[2])/2,height*.5f,(bounds[1]+bounds[3])/2);
        box.size=new Vector3(bounds[2]-bounds[0],height,bounds[3]-bounds[1]);
        walls.Add(new BuildingOcclusionFade(box,go.GetComponent<Renderer>()));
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
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"--market-qa")>=0) StartCoroutine(Inspect());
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
                    actors.Clear(); self=null; break;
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
                    a.Receive(p);
                    if(e.Kind==NetworkEventKind.Self)self=a;
                    break;
            }
        }
        var kb=Keyboard.current;
        if(kb!=null) orbit=Mathf.Clamp(orbit+((kb.eKey.isPressed?1:0)-(kb.qKey.isPressed?1:0))*95*Time.deltaTime,-90,90);
        var m=Mouse.current;
        if(self && m!=null && m.leftButton.wasPressedThisFrame)
        {
            var click=m.position.ReadValue();
            if(!Panel.Contains(new Vector2(click.x,Screen.height-click.y))) link.Walk(grid.id,0,Pick(click));
        }
    }
    void LateUpdate()
    {
        var focus=self?self.transform.position:Vector3.zero;
        focus.y=.8f;
        cam.fieldOfView=fov;
        cam.transform.rotation=Quaternion.Euler(pitch,35+orbit,0);
        cam.transform.position=focus-cam.transform.forward*distance;
        sun.transform.rotation=Quaternion.Euler(sunDirection);
        sun.color=key;sun.intensity=lightPower;
        RenderSettings.ambientLight=ambient;
        RenderSettings.fogColor=fog;
        RenderSettings.fogDensity=fogDensity;
        Shader.SetGlobalColor("_ShadowTint",shadow.linear);
        Shader.SetGlobalColor("_WaterColor",river.linear);
        Shader.SetGlobalFloat("_WindStrength",windStrength);
        foreach(var a in actors.Values)a.Face(cam,scale);
        foreach(var w in walls) w.Probe(cam.transform.position,focus,fade);
    }
    void OnGUI()
    {
        if(!mini)return;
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
        var hint=new Rect(18,Screen.height-50,318,32);
        Fill(hint,dark);
        GUI.Label(new Rect(30,hint.y+6,300,24),self?"Riverside Market    |    Click to walk    Q / E orbit":"Connecting to Redweir...");
    }

    IEnumerator Inspect()
    {
        yield return new WaitUntil(()=>self);
        using var draws=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Draw Calls Count");
        using var batches=ProfilerRecorder.StartNew(ProfilerCategory.Render,"Total Batches Count");
        var wait=new WaitForSecondsRealtime(.65f);
        var timing=new FrameTiming[1];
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
            link.Walk(grid.id,0,picked);
            float deadline=Time.realtimeSinceStartup+5;
            while(Vector3.Distance(self.transform.position,goal)>.05f && Time.realtimeSinceStartup<deadline)yield return null;
            yield return wait;
            Debug.Assert(Vector3.Distance(self.transform.position,goal)<.05f,"Did not arrive");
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
        Application.Quit();
    }
}
