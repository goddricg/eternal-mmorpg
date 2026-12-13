using System;
using Eternal.Shared;
using UnityEngine;

// Visual representation of a single server-authoritative ground loot item.
// Strictly read-only presentation: zero colliders, zero local input, never blocks click-to-move or combat targeting.
internal sealed class LootView : IDisposable
{
    public string LootId { get; }
    public string ItemDefinitionId { get; }
    public string DisplayName { get; }
    public int Quantity { get; }
    public string MapId { get; }
    public string OwnerCharacterId { get; }
    public string OwnerName { get; }
    public bool IsPublic { get; private set; }
    public long LastEventSeq { get; private set; }
    public Vector3 GroundPosition { get; }
    public Vector3 VisualPosition => renderer != null ? renderer.transform.position : GroundPosition;

    private readonly SpriteRenderer renderer;
    private readonly Transform shadow;
    private readonly float bobPhase;
    private float age;
    private float protectRemainingSec;
    private float totalRemainingSec;
    private float publicPulseTimer;
    private bool disposed;

    public LootView(WorldLootSnapshot snapshot, Sprite sprite, Material shadowMaterial)
    {
        LootId = snapshot.LootId;
        ItemDefinitionId = snapshot.ItemDefinitionId;
        DisplayName = snapshot.DisplayName;
        Quantity = snapshot.Quantity;
        MapId = snapshot.MapId;
        OwnerCharacterId = snapshot.OwnerCharacterId;
        OwnerName = snapshot.OwnerName;
        IsPublic = snapshot.IsPublic || snapshot.ProtectRemainingMs <= 0;
        protectRemainingSec = snapshot.ProtectRemainingMs / 1000f;
        totalRemainingSec = snapshot.RemainingMs / 1000f;
        LastEventSeq = snapshot.EventSeq;
        GroundPosition = new Vector3(snapshot.X, 0f, snapshot.Z);
        bobPhase = (snapshot.LootId.GetHashCode() & 0xFF) * 0.04f;

        var obj = new GameObject($"Loot_{LootId}");
        renderer = obj.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.sortingOrder = 2;
        renderer.transform.position = GroundPosition;

        var shadowObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        shadowObj.name = $"LootShadow_{LootId}";
        shadowObj.transform.localScale = new Vector3(0.42f, 0.008f, 0.32f);
        shadowObj.GetComponent<Renderer>().sharedMaterial = shadowMaterial;
        shadowObj.GetComponent<Collider>().enabled = false;
        shadow = shadowObj.transform;
        shadow.position = GroundPosition;
    }

    public int RemainingProtectSecondsCeil => IsPublic ? 0 : Mathf.Max(0, Mathf.CeilToInt(protectRemainingSec));
    public int RemainingTotalSecondsCeil => Mathf.Max(0, Mathf.CeilToInt(totalRemainingSec));

    public bool TryGetClickDistance(Camera view, Vector2 screenPos, out float pixelDist)
    {
        pixelDist = float.MaxValue;
        if (disposed || view == null || renderer == null) return false;
        Vector3 screen = view.WorldToScreenPoint(VisualPosition + Vector3.up * 0.25f);
        if (screen.z <= 0f) return false;
        pixelDist = Vector2.Distance(new Vector2(screen.x, screen.y), screenPos);
        return pixelDist <= 34f;
    }

    public void ApplySnapshotTiming(WorldLootSnapshot snapshot)
    {
        if (disposed || snapshot.EventSeq < LastEventSeq) return;
        LastEventSeq = snapshot.EventSeq;
        bool wasPublic = IsPublic;
        IsPublic = snapshot.IsPublic || snapshot.ProtectRemainingMs <= 0;
        protectRemainingSec = snapshot.ProtectRemainingMs / 1000f;
        totalRemainingSec = snapshot.RemainingMs / 1000f;
        if (!wasPublic && IsPublic)
            publicPulseTimer = 0.45f;
    }

    public void MarkPublic(int remainingMs, long eventSeq)
    {
        if (disposed || eventSeq < LastEventSeq) return;
        LastEventSeq = eventSeq;
        IsPublic = true;
        protectRemainingSec = 0f;
        totalRemainingSec = Mathf.Max(0f, remainingMs / 1000f);
        publicPulseTimer = 0.45f;
    }

    public void TickVisual(float dt, Camera view, string localCharacterId)
    {
        if (disposed || renderer == null || view == null) return;
        float stepDt = Mathf.Max(0f, dt);
        age += stepDt;
        totalRemainingSec = Mathf.Max(0f, totalRemainingSec - stepDt);
        if (!IsPublic)
            protectRemainingSec = Mathf.Max(0f, protectRemainingSec - stepDt);
        if (publicPulseTimer > 0f)
            publicPulseTimer = Mathf.Max(0f, publicPulseTimer - stepDt);

        float pop = age < 0.25f ? Mathf.Sin((age / 0.25f) * Mathf.PI) * 0.26f : 0f;
        float unlockPop = publicPulseTimer > 0f ? Mathf.Sin((publicPulseTimer / 0.45f) * Mathf.PI) * 0.16f : 0f;
        float bob = 0.06f + Mathf.Sin(age * 3.2f + bobPhase) * 0.035f;
        float scale = age < 0.20f ? Mathf.Lerp(0.55f, 1.0f, age / 0.20f) : 1.0f;

        renderer.transform.position = new Vector3(GroundPosition.x, pop + unlockPop + bob, GroundPosition.z);
        renderer.transform.localScale = Vector3.one * scale;
        renderer.transform.rotation = view.transform.rotation;

        bool isOwnedByLocal = string.Equals(OwnerCharacterId, localCharacterId, StringComparison.OrdinalIgnoreCase);
        if (IsPublic)
            renderer.color = Color.white;
        else if (isOwnedByLocal)
            renderer.color = Color.white;
        else
            renderer.color = new Color(0.76f, 0.80f, 0.88f, 0.88f);

        if (shadow != null)
            shadow.position = new Vector3(GroundPosition.x, 0f, GroundPosition.z);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (renderer != null)
        {
            renderer.enabled = false;
            renderer.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(renderer.gameObject);
        }
        if (shadow != null)
        {
            shadow.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(shadow.gameObject);
        }
    }
}
