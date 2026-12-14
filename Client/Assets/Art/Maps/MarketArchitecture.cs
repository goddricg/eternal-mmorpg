using UnityEngine;
using System.Collections.Generic;
using Eternal.Shared;

// One combined vertex-painted mesh per independently fading module.
public sealed class MarketArchitecture
{
    readonly List<Vector3> points=new List<Vector3>(), normals=new List<Vector3>();
    readonly List<int> indices=new List<int>();
    readonly List<Color> colors=new List<Color>();
    readonly System.Random rng=new System.Random(802);
    readonly MarketView scene;
    const int Oak=0x71402a, Wood=0xb5733e, Cream=0xffdfa9, Teal=0x367979, Red=0xb43245, Gold=0xffbe53;
    float R(float a,float b)=>a+(float)rng.NextDouble()*(b-a);
    static Color Paint(int rgb)=>((Color)new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255)).linear;

    void Box(float x,float y,float z,float w,float h,float d,int rgb,float angle=0,float roll=0)
    {
        var q=Quaternion.Euler(angle,0,roll);
        var c=new Vector3(x,y,z);
        var a=q*Vector3.right*w*.5f;
        var b=q*Vector3.up*h*.5f;
        var e=q*Vector3.forward*d*.5f;
        var paint=Paint(rgb)*R(.88f,1.08f);
        void Face(Vector3 n,Vector3 u,Vector3 v)
        {
            int i=points.Count;
            var p=c+n;
            points.Add(p-u-v);points.Add(p+u-v);points.Add(p+u+v);points.Add(p-u+v);
            for(int k=0;k<4;k++){normals.Add(n.normalized);colors.Add(paint);}
            indices.Add(i);indices.Add(i+1);indices.Add(i+2);
            indices.Add(i);indices.Add(i+2);indices.Add(i+3);
        }
        Face(a,b,e); Face(-a,e,b); Face(b,e,a); Face(-b,a,e); Face(e,a,b); Face(-e,b,a);
    }

    GameObject Bake(string name,Material material)
    {
        var mesh=new Mesh{name=name,indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
        mesh.SetVertices(points);mesh.SetNormals(normals);mesh.SetColors(colors);mesh.SetTriangles(indices,0);
        points.Clear();normals.Clear();colors.Clear();indices.Clear();
        var go=new GameObject(name);
        go.transform.SetParent(scene.transform,false);
        go.AddComponent<MeshFilter>().sharedMesh=mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial=material;
        return go;
    }
    void House(float x,float z)
    {
        Box(x,1.74f,z,4,3.48f,5,Cream);
        for(int side=-1;side<=1;side+=2)
        {
            float f=x+side*2;
            for(int j=-2;j<=2;j++) Box(f,1.72f,z+j*1.19f,.18f,3.52f,.15f,Oak);
            foreach(float y in new[]{.55f,2.25f,3.44f}) Box(f,y,z,.19f,.15f,5,Oak);
            for(int row=0;row<2;row++)
            for(int i=0;i<9;i++) Box(f,.13f+.26f*row,z-2.22f+i*.55f,.23f,.25f,.535f,i%3==0?0xb5876e:0xd4b499);
            for(int i=-1;i<=1;i++)
            {
                float u=z+i*1.55f;
                bool door=i==0;
                float y=door?1:1.42f;
                Box(f+side*.14f,y,u,.12f,door?2:1.28f,1.04f,Oak);
                Box(f+side*.21f,y,u,.06f,door?1.87f:1.08f,.88f,door?Teal:0x47303a);
                for(int j=-1;j<=1;j++)
                    Box(f+side*.25f,y,u+j*.26f,.045f,1,.045f,door?0x295b55:Gold);
                Box(f+side*.26f,y,u,.05f,.045f,.85f,Wood);
                if(door){Box(f+side*.29f,.91f,u+.27f,.08f,.08f,.08f,Gold);continue;}
                foreach(int s in new[]{-1,1}) Box(f+side*.18f,y,u+s*.62f,.13f,1.16f,.25f,Teal);
                Box(f+side*.24f,.8f,u,.35f,.24f,1,Wood);
                for(int j=0;j<22;j++) Box(f+side*.41f,R(.87f,1.08f),u+R(-.5f,.5f),.13f,.12f,.13f,j%4==0?0xff5849:0x769629,23,R(-50,50));
            }
            for(int j=-1;j<=1;j++)
            {
                Box(f+side*.05f,2.85f,z+j*1.55f,.15f,.84f,.76f,Oak);
                Box(f+side*.14f,2.85f,z+j*1.55f,.08f,.67f,.57f,0xffbc62);
                Box(f+side*.19f,2.85f,z+j*1.55f,.05f,.75f,.065f,Oak);
            }
            for(int i=0;i<9;i++)
            {
                Box(x,3.57f+i*.15f,z+side*2.49f,4-i*.43f,.16f,.09f,Cream);
                for(int j=0;j<14;j++)
                    Box(x+side*(.14f+.264f*i),4.96f-i*.17f,z-2.6f+.4f*j,.354f,.135f,.393f,
                        rng.Next(3)==0?0xcd532e:0xe9763d,0,-side*33);
            }
            Box(x,2,z+side*2.5f,.19f,4,.15f,Oak);
            Box(x,2,z+side*2.51f,4,.16f,.15f,Oak);
        }
        Box(x,5.07f,z,.31f,.21f,5.68f,0xad4028);
        Box(x-.88f,4.58f,z+1.2f,.58f,1.85f,.55f,0xad7660);
        Box(x-.88f,5.5f,z+1.2f,.72f,.18f,.72f,Oak);
    }
    void Stall(float x,float z)
    {
        for(int i=-1;i<=1;i+=2)
        {
            Box(x+.89f,1.13f,z+i*1.62f,.095f,2.26f,.095f,Oak);
            Box(x-.89f,1.35f,z+i*1.62f,.11f,2.7f,.11f,Oak);
        }
        for(int i=0;i<14;i++) Box(x+.52f,.48f,z-1.56f+i*.24f,.78f,.96f,.23f,Wood);
        Box(x+.52f,.99f,z,.88f,.12f,3.45f,Oak);
        for(int j=-1;j<=1;j++)
        {
            Box(x+.53f,1.1f,z+j*1.04f,.69f,.15f,.93f,0xdf9651);
            for(int i=0;i<24;i++) Box(x+R(.3f,.76f),R(1.17f,1.35f),z+j*1.04f+R(-.35f,.35f),
                .145f,.145f,.145f,j<0?0xf53a24:j==0?0xffb612:0x9ec534,R(-50,50),32);
        }
    }
    void Canopy(float x,float z)
    {
        for(int i=-4;i<=4;i++)
        {
            float u=z+i*.38f;
            Box(x,2.52f,u,2.26f,.085f,.385f,i%2==0?Red:0xd14449,0,-17);
            Box(x+1.07f,2.09f,u,.08f,.26f,.38f,Red);
            Box(x+1.07f,1.95f,u,.087f,.055f,.38f,Gold);
            Box(x+1.08f,1.92f,u,.08f,.19f,.19f,Gold,45);
        }
    }
    public MarketArchitecture(MarketView root)
    {
        scene=root;
        var grid=Map.All[MarketGrid.Name].Grid;
        // Beyond the preview bounds the banks continue as scenery only.
        Box(-13,-.12f,0,38,.17f,74,0x8a9445);
        Box(-5.25f,-.12f,0,22.5f,.19f,42,0x95745c);
        int[] stones={0xd4b493,0xdab997,0xbe9982,0xe6c7a1,0xbda698,0xc59a76};
        for(int j=-51;j<=51;j++)
        for(int i=-24;i<=8;i++)
            Box(i*.66f+(j%2)*.16f-.16f,-.053f,j*.4f,.648f,.10f,.387f,stones[rng.Next(stones.Length)]);
        Bake("Paving",scene.environment);
        foreach(var r in grid.regions)
        {
            var b=r.bounds;
            float x=(b[0]+b[2])/2,z=(b[1]+b[3])/2;
            if(r.kind=="water")
            {
                Box(x+10,-.42f,z,b[2]-b[0]+20,.1f,74,0xffffff);
                Bake("River",scene.water);continue;
            }
            if(r.kind=="quay")
            {
                for(int i=-20;i<20;i++)
                {
                    Box(x,-.29f,i+.5f,.5f,1.38f,.99f,0xb25b48);
                    Box(x,.44f,i+.5f,.54f,.13f,.99f,0xdf8760);
                    Box(x,.81f,i+.5f,.07f,.07f,1,Oak);
                    Box(x,.6f,i+.5f,.06f,.48f,.06f,Oak);
                    if(i%4==0)
                    {
                        Box(x,.5f,i,.49f,1.2f,.49f,0xb45639);
                        Box(x,1.1f,i,.52f,.15f,.54f,0xffb178);
                    }
                }
                Bake("Quay",scene.environment);continue;
            }
            if(r.kind=="house") House(x,z);
            if(r.kind=="stall") Stall(x,z);
            if(r.kind=="tree")
            {
                Box(x,1.37f,z,.41f,2.74f,.42f,Oak);
                Box(x,.26f,z,1,.52f,1,0xb46c42);
            }
            var module=Bake(r.kind,scene.environment);
            root.AddFade(module,b,r.kind=="house"?5:2.8f);
            if(r.kind=="house")
            {
                // Bracket and swallow-tail pennant by the upper windows.
                Box(x+2.55f,3.33f,z-1.06f,1.1f,.075f,.07f,Oak);
                Box(x+3.1f,3.33f,z-1.06f,.12f,.12f,.12f,Gold);
                Bake("Sign bracket",scene.environment);
                for(int k=-5;k<=5;k++)
                {
                    float length=.76f+.05f*Mathf.Abs(k);
                    Box(x+2.67f+k*.067f,3.31f-length*.5f,z-1.06f,.068f,length,.035f,
                        Mathf.Abs(k)==5?Gold:Red);
                }
                Box(x+2.67f,2.92f,z-1.06f,.26f,.26f,.055f,Gold,0,45);
            }
            if(r.kind=="stall") Canopy(x,z);
            if(r.kind=="tree")
            {
                for(int j=0;j<320;j++)
                {
                    float a=R(0,6.28f), t=R(0,1.5f);
                    Box(x+Mathf.Cos(a)*t,3.9f-t*.59f+R(-.45f,.45f),z+Mathf.Sin(a)*t,
                        .46f,.52f,.42f,t<.6f?0xbaca38:j%2==0?0x73a12c:0x498136,R(-55,55),R(-50,50));
                }
                for(int j=0;j<55;j++) Box(x+R(-.46f,.46f),.68f,z+R(-.46f,.46f),.09f,R(.3f,.58f),.1f,j%4==0?Cream:0x759a2c,12,34);
            }
            if(points.Count>0) root.AddFade(Bake(r.kind+" Wind",scene.wind),b,r.kind=="house"?5:4.5f);
        }
    }
}
