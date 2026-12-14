using System;
using UnityEngine;
using UnityEngine.Rendering;

// Adventure_Male_001 v2 South neutral review only. Keep the delivered layers and
// the baked animation files untouched. Register the visible surface to Idle 0,
// retaining underlying art from each source for the visibility controls.
internal sealed class SouthPaperdoll : MonoBehaviour
{
    const int Body=0, Face=1, Hair=2, Clothes=3, Trim=4;
    static readonly int[] BackToFront = {Body, Clothes, Face, Hair, Trim};
    readonly Color32[][] layers = new Color32[5][];
    readonly Color32[][] replacements = new Color32[5][];
    readonly Sprite[] bound = new Sprite[5];
    Color32[] result;
    Texture2D texture;
    Sprite sprite;
    int shown = -1;

    // F8 is a local review tool. Only read on first use or tier change.
    // Keep normal gameplay textures non-readable and avoid per-frame readbacks.
    static Color32[] Read(AsyncGPUReadbackRequest request)
    {
        request.WaitForCompletion();
        if (request.hasError) throw new InvalidOperationException("South layer readback failed");
        return request.GetData<Color32>().ToArray();
    }

    // V2 source landmarks in 512 canvas coordinates (top left). The five masks
    // were drawn independently, most visibly at the fringe, pouch and bracelet.
    int Surface(int x, int y, int n)
    {
        int scale = 512/n;
        int u = x*scale + scale/2, v = y*scale + scale/2;
        bool Covered(int slot, int dx=0, int dy=0)
        {
            int col = (u+dx)/scale, row = (v+dy)/scale;
            return (uint)col<n && (uint)row<n && layers[slot][(n-1-row)*n+col].a>=108;
        }
        if (v<193)
        {
            if (v<164 && Covered(Hair, 0, -2)) return Hair;
            if (Covered(Face, -4) || v>=164) return Face;
            return Hair;
        }
        if (v<261 && Covered(Trim, 3, 4)) return Trim;
        if (v>=289 && (u<250 ? Covered(Trim,-5,2) : Covered(Trim,-12,6))) return Trim;
        if (v<205 && Covered(Body,-4) && !Covered(Clothes,-4,4)) return Body;
        if ((u<209 || u>310) && v>=284 && v<365 &&
            Covered(Body,-4) && !Covered(Clothes,-4,3)) return Body;
        return Clothes;
    }

    void Register(AdventureActor.Rig rig)
    {
        Release();
        int n = rig.frameSize;
        var frame = AsyncGPUReadback.Request(rig.animations[0].frames[0].texture,0);
        var requests = new AsyncGPUReadbackRequest[5];
        for (int i=0; i<5; i++) requests[i]=AsyncGPUReadback.Request(rig.parts[i].texture,0);
        var idle = Read(frame);
        for (int i=0; i<5; i++)
        {
            replacements[i] = null;
            bound[i] = rig.parts[i];
            layers[i] = Read(requests[i]);
        }
        // Resolve masks before modifying any samples. One owner per texel
        // preserves coverage at soft edges. Keep RGB bleed under zero alpha.
        var owners = new byte[idle.Length];
        for (int p=0; p<owners.Length; p++)
            if (idle[p].a!=0) owners[p]=(byte)Surface(p%n,n-1-p/n,n);
        for (int p=0; p<owners.Length; p++)
        {
            bool covered=false;
            foreach (int slot in BackToFront)
            {
                if (covered) layers[slot][p]=default;
                if (slot!=owners[p]) continue;
                layers[slot][p]=idle[p];
                covered=true;
            }
        }
        result = new Color32[idle.Length];
        texture = new Texture2D(n,n,TextureFormat.RGBA32,false,false) { wrapMode=TextureWrapMode.Clamp };
        sprite = Sprite.Create(texture,new Rect(0,0,n,n),new Vector2(.5f,0),rig.ppu,0,SpriteMeshType.FullRect);
        sprite.name = "South_Neutral_Registered";
        shown = -1;
    }

    internal Sprite Compose(AdventureActor.Rig rig, SpriteRenderer[] parts)
    {
        if (!texture || texture.width!=rig.frameSize) Register(rig);
        texture.filterMode = AdventureActor.Sampling;
        int mask=0;
        for (int i=0; i<5; i++)
        {
            var part=parts[i];
            if (part.sprite && part.gameObject.activeSelf) mask |= 1<<i;
            if (bound[i]==part.sprite) continue;
            replacements[i]=null;
            if (part.sprite && part.sprite!=rig.parts[i])
            {
                var src=part.sprite.texture;
                if (src.width!=rig.frameSize || src.height!=rig.frameSize || src.format!=TextureFormat.RGBA32)
                    throw new ArgumentException("Expected a full South RGBA32 layer");
                replacements[i]=Read(AsyncGPUReadback.Request(src,0));
            }
            bound[i]=part.sprite;
            shown=-1;
        }
        if (shown==mask) return sprite;
        // Resolve coverage before filtering, sharpening and casting the shadow.
        // Filtering five independent alpha-clipped quads produces visible seams.
        Array.Clear(result,0,result.Length);
        foreach (int slot in BackToFront)
        {
            if ((mask & (1<<slot))==0) continue;
            var pixels=replacements[slot] ?? layers[slot];
            for (int p=0; p<result.Length; p++)
                if (slot==Body || pixels[p].a!=0) result[p]=pixels[p];
        }
        texture.SetPixels32(result);
        texture.Apply(false,false);
        shown=mask;
        return sprite;
    }

    void Release()
    {
        if (sprite) Destroy(sprite);
        if (texture) Destroy(texture);
    }
    void OnDestroy() => Release();
}
