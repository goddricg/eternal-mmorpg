using System;
using UnityEngine;
using UnityEngine.Rendering;

// All characters share immutable frame references. Phase, facing and equipment belong to one actor.
internal sealed class AdventureActor
{
    const string Root = "Adventure_Male_001/";
    [Serializable] internal sealed class Clip
    {
        public string name;
        public int count, fps;
        [NonSerialized] public Sprite[] frames;
    }
    [Serializable] internal sealed class Layer
    {
        public string name;
        public int order;
        public bool empty;
    }
    [Serializable] internal sealed class Rig
    {
        public string[] sourceRows, socketNames;
        public int frameSize, ppu;
        public bool diagonal_head_correction_baked;
        public string assetVersion;
        public long TextureBytes { get; private set; }
        public long AllocatedBytes { get; private set; }
        string Folder => frameSize == 128 ? Root : Root + frameSize + "/";
        public int[] sectorRows;
        public bool[] sectorFlip;
        public Vector2[] anchors;
        public Clip[] animations;
        public Layer[] layers;
        [NonSerialized] public Sprite[] parts;

        public static Rig Load(int size)
        {
            string path = size == 128 ? Root : Root + size + "/";
            var rig = JsonUtility.FromJson<Rig>(Resources.Load<TextAsset>(path + "Runtime").text);
            if (rig.assetVersion != "2.0.0" || !rig.diagonal_head_correction_baked ||
                rig.frameSize != size || rig.ppu * 2 != size)
                throw new InvalidOperationException("Expected a baked Adventure v2 index at " + path);
            foreach (var clip in rig.animations)
            {
                clip.frames = new Sprite[5 * clip.count];
                for (int row = 0; row < 5; row++)
                    for (int i = 0; i < clip.count; i++)
                        clip.frames[row * clip.count + i] = rig.Get($"{clip.name}_{rig.sourceRows[row]}_{i:00}");
            }
            rig.parts = Array.ConvertAll(rig.layers, l => rig.Get(l.name));
            return rig;
        }

        Sprite Get(string name)
        {
            var sprite = Resources.Load<Sprite>(Folder + name);
            if (!sprite || sprite.pivot != new Vector2(ppu,0) || sprite.pixelsPerUnit != ppu ||
                sprite.rect.size != new Vector2(frameSize,frameSize) ||
                sprite.texture.mipmapCount != 1 || sprite.texture.format != TextureFormat.RGBA32)
                throw new InvalidOperationException("Adventure import mismatch: " + name);
            TextureBytes += (long)frameSize * frameSize * 4;
            AllocatedBytes += UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(sprite.texture);
            return sprite;
        }

        public void Filter(FilterMode mode)
        {
            foreach (var clip in animations)
                foreach (var sprite in clip.frames) sprite.texture.filterMode = mode;
            foreach (var sprite in parts) sprite.texture.filterMode = mode;
        }
    }

    static Rig cache;
    static int InitialSize => Environment.GetEnvironmentVariable("ETERNAL_SPRITE_SIZE") switch
    {
        "128" => 128, "256" => 256, _ => 512
    };
    internal static Rig Data => cache ??= Rig.Load(InitialSize);
    internal static FilterMode Sampling { get; private set; } = FilterMode.Bilinear;

    internal static void Select(int size, FilterMode mode)
    {
        if (size != 128 && size != 256 && size != 512) throw new ArgumentOutOfRangeException(nameof(size));
        if (cache == null || cache.frameSize != size) cache = Rig.Load(size);
        cache.Filter(mode);
        Sampling = mode;
    }
    int boundSize;
    readonly SpriteRenderer body;
    readonly Transform plane;
    readonly bool market;
    readonly Transform[] sockets = new Transform[6];
    readonly SpriteRenderer[] parts = new SpriteRenderer[7];
    double startTime, combatUntil;
    bool combatIdle;
    int sector = -1;
    bool neutral;
    SouthPaperdoll south;
    public bool Walking { get; private set; }
    public bool Layered => neutral && !Walking && !combatIdle && sector == 0;
    public int Sector => sector;
    public int Frame { get; private set; }
    public Sprite Current => body.sprite;
    public Transform Socket(int i) => sockets[i];
    public SpriteRenderer Part(int i) => parts[i];
    public bool Mirrored => market ? body.transform.localScale.x < 0 : body.flipX;

    public AdventureActor(SpriteRenderer renderer, Transform billboard = null)
    {
        body = renderer;
        market = billboard != null;
        plane = market ? billboard : renderer.transform;
        plane.gameObject.AddComponent<SortingGroup>();
        for (int i = 0; i < sockets.Length; i++)
        {
            sockets[i] = new GameObject(Data.socketNames[i]).transform;
            sockets[i].SetParent(plane,false);
        }
        for (int i = 0; i < parts.Length; i++)
        {
            var slot = Data.layers[i];
            var sr = parts[i] = new GameObject(slot.name).AddComponent<SpriteRenderer>();
            sr.transform.SetParent(slot.empty ? sockets[i == 5 ? 3 : 4] : plane,false);
            sr.sharedMaterial = body.sharedMaterial;
            sr.shadowCastingMode = body.shadowCastingMode;
            sr.sortingOrder = slot.order;
            sr.sprite = slot.empty ? null : Data.parts[i];
            sr.enabled = false;
        }
        body.sprite = Data.animations[0].frames[0];
        startTime = Time.timeAsDouble;
    }

    public void ShowNeutral(bool show) => neutral = show;
    public void SetLayerVisible(int index, bool visible) => parts[index].gameObject.SetActive(visible);
    public void ReplaceLayer(int index, Sprite sprite) => parts[index].sprite = sprite;

    // Visual feedback only. Repeated server damage events extend the same loop.
    public void NoteCombat(double now) => combatUntil = now + 2;
    public void ClearCombat() => combatUntil = 0;

    public void Draw(int direction, bool moving, double now)
    {
        bool breathing = !moving && now < combatUntil;
        if (moving != Walking || combatIdle != breathing)
        {
            Walking = moving;
            combatIdle = breathing;
            startTime = now;
        }
        var rig = Data;
        int row = rig.sectorRows[direction];
        if (boundSize != rig.frameSize)
        {
            for (int i = 0; i < parts.Length; i++)
                if (!rig.layers[i].empty) parts[i].sprite = rig.parts[i];
            if (south)
            {
                UnityEngine.Object.Destroy(south);
                south = null;
            }
            boundSize = rig.frameSize;
            sector = -1;
        }
        if (sector != direction)
        {
            sector = direction;
            bool flip = rig.sectorFlip[sector];
            // Custom market shader uses object coordinates. Flip only the baked leaf.
            if (market) body.transform.localScale = new Vector3(flip ? -1 : 1,1,1);
            else body.flipX = flip;
            for (int i = 0; i < sockets.Length; i++)
            {
                Vector2 xy = rig.anchors[row * sockets.Length + i];
                if (flip) xy.x = rig.frameSize - xy.x;
                sockets[i].localPosition = new Vector3(xy.x - rig.ppu,rig.frameSize - xy.y,0) / rig.ppu;
            }
        }
        var clip = rig.animations[Walking ? 1 : 0];
        Frame = Walking || combatIdle
            ? (int)Math.Floor(Math.Max(0, now - startTime) * clip.fps) % clip.count
            : 0;
        var sprite = clip.frames[row * clip.count + Frame];
        if (Layered)
        {
            if (!south) south = body.gameObject.AddComponent<SouthPaperdoll>();
            sprite = south.Compose(rig, parts);
        }
        if (body.sprite != sprite) body.sprite = sprite;
        // Only the hand sockets render independently of the registered canvas.
        for (int i = 5; i < parts.Length; i++)
        {
            var sr = parts[i];
            bool show = Layered && sr.sprite != null;
            if (sr.enabled != show) sr.enabled = show;
        }
    }
}
