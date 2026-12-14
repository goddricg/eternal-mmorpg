using UnityEngine;
using Eternal.Shared;

public sealed class DirectionalSpriteController : MonoBehaviour
{
    SpriteRenderer body;
    Sprite[] frames;
    Vector3 facing=Vector3.back, target, confirmed;
    public Vector3 Confirmed => confirmed;
    public void Init(MarketView view,Vector3 pos)
    {
        transform.position=target=confirmed=pos;
        frames=view.frames;
        body=new GameObject("Base").AddComponent<SpriteRenderer>();
        body.transform.SetParent(transform,false);
        body.sharedMaterial=view.sprite;
        body.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.TwoSided;
        var ground=GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(ground.GetComponent<Collider>());
        ground.transform.SetParent(transform,false);
        ground.transform.localPosition=Vector3.up*.009f;
        ground.transform.localScale=new Vector3(.74f,.014f,.46f);
        ground.GetComponent<Renderer>().sharedMaterial=view.environment;
        var props=new MaterialPropertyBlock();
        props.SetFloat("_ContactShadow",1);
        ground.GetComponent<Renderer>().SetPropertyBlock(props);
    }
    public void Receive(EntitySnapshot snapshot)
    {
        var p=new Vector3(snapshot.X,0,snapshot.Z);
        var goal=new Vector3(snapshot.TargetX,0,snapshot.TargetZ);
        // Only follow a segment already accepted by the server. Bound the
        // visual lead to two ticks if the connection stalls.
        if(snapshot.Moving && (goal-p).sqrMagnitude>.00001f)
        {
            facing=(goal-p).normalized;
            target=Vector3.MoveTowards(p,goal,2f*Protocol.MoveSpeed/Protocol.TickRateHz);
        }
        else
        {
            if((p-confirmed).sqrMagnitude>.00001f) facing=(p-confirmed).normalized;
            target=p;
        }
        confirmed=p;
    }
    public void Advance(float dt)
    {
        transform.position=Vector3.MoveTowards(transform.position,target,dt*Protocol.MoveSpeed);
    }
    public static int Sector(Vector3 dir,Vector3 forward,Vector3 right)
    {
        forward.y=0;
        float angle=Mathf.Atan2(Vector3.Dot(dir,right),-Vector3.Dot(dir,forward.normalized));
        return (Mathf.RoundToInt(angle*4/Mathf.PI)+8)%8;
    }
    public void CheckAngles(Camera cam)
    {
        var old=facing;
        var flat=Vector3.ProjectOnPlane(cam.transform.forward,Vector3.up).normalized;
        for(int i=0;i<8;i++)
        {
            facing=Quaternion.AngleAxis(-45*i,Vector3.up)*-flat;
            Face(cam,1);
            Debug.Assert(body.sprite==frames[Mathf.Min(i,8-i)],"Frame mismatch");
            Debug.Assert((body.transform.localScale.x<0)==(i>=1 && i<=3),"Mirror mismatch");
            Debug.Assert(Mathf.Abs(body.transform.TransformPoint(Vector3.zero).y)<.001f,"Sole mismatch");
        }
        facing=old;
        Face(cam,1);
    }
    public void Face(Camera cam,float scale)
    {
        var t=cam.transform;
        int s=Sector(facing,t.forward,t.right);
        body.sprite=frames[s<=4?s:8-s];
        bool mirror=s>0 && s<4;
        body.transform.rotation=t.rotation;
        body.transform.localScale=new Vector3(mirror?-scale:scale,scale,scale);
    }
}
