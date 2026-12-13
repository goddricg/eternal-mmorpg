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
    public long LastEventSeq { get; private set; }
    public Vector3 GroundPosition { get; }
    public Vector3 VisualPosition => renderer != null ? renderer.transform.position : GroundPosition;

    private readonly SpriteRenderer renderer;
    private readonly Transform shadow;
    private readonly float bobPhase;
    private float age;
    private bool disposed;

    public LootView(WorldLootSnapshot snapshot, Sprite sprite, Material shadowMaterial)
    {
        LootId = snapshot.LootId;
        ItemDefinitionId = snapshot.ItemDefinitionId;
        DisplayName = snapshot.DisplayName;
        Quantity = snapshot.Quantity;
        MapId = snapshot.MapId;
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

    public void RefreshSeq(long eventSeq)
    {
        if (!disposed && eventSeq > LastEventSeq)
            LastEventSeq = eventSeq;
    }

    public void TickVisual(float dt, Camera view)
    {
        if (disposed || renderer == null || view == null) return;
        age += Mathf.Max(0f, dt);

        // Gentle spawn pop-in during first 0.25s, followed by subtle floating bob on the ground.
        float pop = age < 0.25f ? Mathf.Sin((age / 0.25f) * Mathf.PI) * 0.26f : 0f;
        float bob = 0.06f + Mathf.Sin(age * 3.2f + bobPhase) * 0.035f;
        float scale = age < 0.20f ? Mathf.Lerp(0.55f, 1.0f, age / 0.20f) : 1.0f;

        renderer.transform.position = new Vector3(GroundPosition.x, pop + bob, GroundPosition.z);
        renderer.transform.localScale = Vector3.one * scale;
        renderer.transform.rotation = view.transform.rotation;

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
