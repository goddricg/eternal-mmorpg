using UnityEngine;

public sealed class BuildingOcclusionFade
{
    readonly Collider box;
    readonly Renderer renderer;
    readonly MaterialPropertyBlock block=new MaterialPropertyBlock();
    public float coverage {get;private set;}=1;
    float hold;
    public BuildingOcclusionFade(Collider box, Renderer renderer)
    {
        this.box=box;
        this.renderer=renderer;
    }
    public void Probe(Vector3 eye,Vector3 focus,float fade)
    {
        var v=focus-eye;
        var bounds=box.bounds;
        bounds.Expand(.24f);
        bool blocked;
        if(box is SphereCollider crown)
        {
            var nearest=eye+v*Mathf.Clamp01(Vector3.Dot(bounds.center-eye,v)/v.sqrMagnitude);
            blocked=(bounds.center-nearest).sqrMagnitude<crown.radius*crown.radius;
        }
        else blocked=bounds.IntersectRay(new Ray(eye,v),out float distance) && distance<v.magnitude;
        if(blocked)hold=Time.unscaledTime+.12f;
        float target=Time.unscaledTime<hold?fade:1;
        if(target==coverage)return;
        coverage=Mathf.MoveTowards(coverage,target,Time.unscaledDeltaTime*3.4f);
        block.SetFloat("_Fade",coverage);
        renderer.SetPropertyBlock(block);
    }
}
