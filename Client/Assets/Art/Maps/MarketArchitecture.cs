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
    const int Oak=0x71402a, Wood=0xb5733e, Cream=0xffdfa9, Teal=0x476e6a, Red=0x9c3e43, Gold=0xe4b969;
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
    // Smooth elliptical volumes cover the canopy core, fruit, flowers and timber.
    void Oval(Vector3 center,Vector3 radii,int rgb,int sides=10,Quaternion? rotation=null)
    {
        var q=rotation??Quaternion.identity;
        int rows=sides/2;
        var baseColor=Paint(rgb)*R(.92f,1.05f);
        int start=points.Count;
        for(int row=0;row<=rows;row++)
        {
            float pitch=Mathf.PI*(row/(float)rows-.5f);
            for(int i=0;i<sides;i++)
            {
                float a=i*2*Mathf.PI/sides;
                var unit=new Vector3(Mathf.Cos(pitch)*Mathf.Cos(a),Mathf.Sin(pitch),Mathf.Cos(pitch)*Mathf.Sin(a));
                points.Add(center+q*Vector3.Scale(unit,radii));
                normals.Add(q*new Vector3(unit.x/radii.x,unit.y/radii.y,unit.z/radii.z).normalized);
                colors.Add(baseColor*(.91f+.15f*unit.y));
                if(row==0)continue;
                int u=start+(row-1)*sides+i,v=start+(row-1)*sides+(i+1)%sides;
                if(row>1){indices.Add(u);indices.Add(u+sides);indices.Add(v);}
                if(row<rows){indices.Add(v);indices.Add(u+sides);indices.Add(v+sides);}
            }
        }
    }
    void Branch(Vector3 from,Vector3 to,float radius)
    {
        var delta=to-from;
        Oval((from+to)*.5f,new Vector3(radius,delta.magnitude*.62f,radius),Oak,12,
            Quaternion.FromToRotation(Vector3.up,delta));
    }
    // Curved, tapered leaves with a light-facing fold.
    void Leaf(Vector3 p,float length,float width,int color)
    {
        var rot=Quaternion.Euler(R(-50,45),R(0,360),R(-38,38));
        var forward=rot*Vector3.forward*length;
        var side=rot*Vector3.right*width;
        var up=rot*Vector3.up;
        int i=points.Count;
        var tint=Paint(color)*R(.82f,1.14f);
        points.Add(p);points.Add(p+forward*.44f-side);
        points.Add(p+forward+Vector3.down*length*.18f);points.Add(p+forward*.44f+side);
        points.Add(p+forward*.45f+up*(width*.32f));
        for(int j=0;j<5;j++)
        {
            normals.Add(up);
            colors.Add(tint*(j==0?.66f:j==2?1.24f:j==4?1.12f:.96f));
            if(j<4){indices.Add(i+4);indices.Add(i+j);indices.Add(i+(j+1)%4);}
        }
    }
    void Crown(float x,float z)
    {
        for(int k=0;k<19;k++)
        {
            float angle=k*2.4f;
            float radius=Mathf.Sqrt(k/18f)*1.32f;
            float size=R(.48f,.78f);
            var center=new Vector3(x+Mathf.Cos(angle)*radius,4.25f-radius*.87f+R(-.19f,.19f),z+Mathf.Sin(angle)*radius);
            int shade=k<5?0x85a451:k<12?0x598544:0x416e43;
            Oval(center,new Vector3(size,size*.83f,size),shade,12);
            for(int j=0;j<160;j++)
            {
                float a=j*2.4f, h=R(-.88f,1), r=Mathf.Sqrt(1-h*h);
                var d=new Vector3(Mathf.Cos(a)*r,.83f*h,Mathf.Sin(a)*r);
                var pos=center+d*size*R(.92f,1.1f);
                Leaf(pos,R(.15f,.33f),R(.056f,.108f),h>.46f?(k<6?0xb3c96b:0x85a854):h<-.28f?0x356240:shade);
            }
        }
        for(int j=0;j<170;j++)
        {
            float a=R(0,6.28f),r=R(.14f,.45f);
            var p=new Vector3(x+Mathf.Cos(a)*r,.59f+R(0,.16f),z+Mathf.Sin(a)*r);
            Leaf(p,R(.18f,.32f),.055f,j%2==0?0x627f39:0x9caa48);
            if(j%7==0) Oval(p+Vector3.up*.14f,Vector3.one*.05f,j%3==0?0xf2be72:0xffeed0,8);
        }
    }
    // A slim bevel and clipped corners catch the light without a heavy grout grid.
    void Paver(float x,float z,float width,float depth,int color)
    {
        int first=points.Count;
        float hw=width*.5f, hd=depth*.5f, cut=R(.026f,.059f);
        var tint=Paint(color)*R(.955f,1.035f);
        for(int ring=0;ring<2;ring++)
        {
            float w=hw-ring*.009f,d=hd-ring*.009f;
            float y=ring==0?-.024f:-.003f;
            for(int k=0;k<8;k++)
            {
                float sx=k<4?-1:1,sz=k<2||k>=6?-1:1;
                float px=sx*(w-((k%4==0||k%4==3)?cut:0));
                float pz=sz*(d-((k%4==1||k%4==2)?cut:0));
                points.Add(new Vector3(x+px,y,z+pz));
                normals.Add(ring==1?Vector3.up:new Vector3(sx,2,sz).normalized);
                colors.Add(tint*(ring==0?.78f:1));
            }
        }
        for(int k=0;k<8;k++)
        {
            int a=first+k,b=first+(k+1)%8;
            indices.Add(a);indices.Add(b);indices.Add(a+8);
            indices.Add(a+8);indices.Add(b);indices.Add(b+8);
        }
        for(int k=1;k<7;k++)
        {
            indices.Add(first+8);indices.Add(first+8+k);indices.Add(first+9+k);
        }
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
                        rng.Next(3)==0?0xb05b41:(z>2?0xc36445:0xc87249),0,-side*33);
            }
            Box(x,2,z+side*2.5f,.19f,4,.15f,Oak);
            float gable=z+side*2.51f;
            Box(x,2,gable,4,.16f,.15f,Oak);
            // The freestanding end walls have diagonal braces and a framed loft window.
            if(z<-5 || z<0 && side<0 || z>8 && side>0)
            {
                Box(x,3.44f,gable,4,.15f,.14f,Oak);
                foreach(int sign in new[]{-1,1})
                {
                    Box(x+sign*1.28f,2.78f,gable,1.8f,.12f,.13f,Oak,0,sign*41);
                    Box(x+sign*.95f,4.17f,gable,2.34f,.14f,.16f,Oak,0,-sign*33);
                }
                Box(x,2.74f,gable+side*.08f,.86f,1.08f,.14f,Oak);
                Box(x,2.74f,gable+side*.16f,.67f,.88f,.06f,0x685046);
                Box(x,2.74f,gable+side*.21f,.06f,.88f,.05f,Gold);
                Box(x,2.74f,gable+side*.21f,.67f,.06f,.05f,Gold);
            }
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
            for(int i=0;i<24;i++) Oval(new Vector3(x+R(.3f,.76f),R(1.17f,1.35f),z+j*1.04f+R(-.35f,.35f)),
                Vector3.one*.094f,j<0?0xc24b37:j==0?0xe7a344:0x9ba44e,8);
        }
    }
    void Canopy(float x,float z)
    {
        for(int i=-4;i<=4;i++)
        {
            float u=z+i*.38f;
            Box(x,2.52f,u,2.26f,.085f,.385f,i%2==0?Red:0xba5753,0,-17);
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
        Box(-29,-.12f,0,70,.17f,132,0x8a9445);
        Box(-5.25f,-.12f,0,22.5f,.19f,42,0x95745c);
        int[] stones={0xc6b5a2,0xcebeac,0xbcae9c,0xd1bdac,0xbeb0a3,0xc3b29b};
        for(int j=-51;j<=51;j++)
        {
            float left=-16.5f;
            while(left<5.5f)
            {
                float width=R(.48f,.86f);
                if(left+width>5.24f)width=5.5f-left;
                Paver(left+width*.5f,j*.4f,width-.008f,.392f,stones[rng.Next(stones.Length)]);
                left+=width;
            }
        }
        Bake("Paving",scene.environment);
        foreach(var r in grid.regions)
        {
            var b=r.bounds;
            float x=(b[0]+b[2])/2,z=(b[1]+b[3])/2;
            if(r.kind=="water")
            {
                Box(x+25,-.42f,z,b[2]-b[0]+50,.1f,132,0xffffff);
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
                var foot=new Vector3(x,0,z);
                Branch(foot,foot+new Vector3(.13f,2.98f,.04f),.23f);
                Box(x,.24f,z,.94f,.48f,.94f,0x9c6847);
                Box(x,.49f,z,1,.1f,1,0xd29c6a);
                root.AddFade(Bake("Tree trunk",scene.environment),b,2.8f);
                for(int j=0;j<7;j++)
                {
                    float a=j*2.4f;
                    Branch(foot+Vector3.up*R(1.6f,2.14f),foot+new Vector3(Mathf.Cos(a)*1.25f,3.22f,Mathf.Sin(a)*1.25f),.104f);
                }
                root.AddCrownFade(Bake("Tree branches",scene.environment),x,z);
            }
            else root.AddFade(Bake(r.kind,scene.environment),b,r.kind=="house"?5:2.8f);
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
                Crown(x,z);
            }
            if(points.Count>0)
            {
                var fabric=Bake(r.kind+" Wind",scene.wind);
                if(r.kind=="tree")root.AddCrownFade(fabric,x,z);
                else root.AddFade(fabric,b,r.kind=="house"?5:4.5f);
            }
        }
    }
}
