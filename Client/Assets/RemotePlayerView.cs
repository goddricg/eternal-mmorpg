using System;
using Eternal.Shared;
using UnityEngine;

// Visual representation and smooth movement interpolator for a single remote player.
// Strictly server-driven: never receives local input or colliders.
internal sealed class RemotePlayerView : IDisposable
{
    private const float SmoothingRate = 18f;
    private const float MaxExtrapolationSeconds = 0.15f;
    private const float SnapDistance = 2.5f;

    public int EntityId { get; }
    public int PaletteIndex { get; }
    public string Tag { get; private set; }
    public string MapId { get; }
    public long LastTick { get; private set; }
    public Vector3 ServerPosition { get; private set; }
    public Vector3 ServerTarget { get; private set; }
    public bool ServerMoving { get; private set; }
    public int CurrentHp { get; private set; } = -1;
    public int MaxHp { get; private set; }
    public bool IsDead { get; private set; }
    public Vector3 VisualPosition => renderer != null ? renderer.transform.position : ServerPosition;
    public bool IsVisualVisible => renderer != null && renderer.enabled;
    public float TotalVisualTravel { get; private set; }

    private readonly SpriteRenderer renderer;
    private readonly AdventureActor adventure;
    private readonly Transform shadow;
    private readonly City citySurface;
    private Vector3 facing = Vector3.back;
    private float lastUpdateTime;
    private float hitFlashTimer;
    private float attackPulseTimer;
    private bool disposed;

    public RemotePlayerView(EntitySnapshot initial, Material shadowMaterial, City citySurface = null)
    {
        this.citySurface = citySurface;
        EntityId = initial.EntityId;
        PaletteIndex = Traveler.PaletteForIdentity(initial.Tag, initial.EntityId);
        Tag = initial.Tag;
        MapId = initial.MapId;
        LastTick = initial.Tick;
        ServerPosition = new Vector3(initial.X, 0f, initial.Z);
        ServerTarget = new Vector3(initial.TargetX, 0f, initial.TargetZ);
        ServerMoving = initial.Moving;
        lastUpdateTime = Time.unscaledTime;

        var obj = new GameObject($"RemoteTraveler_{EntityId}");
        renderer = obj.AddComponent<SpriteRenderer>();
        adventure = new AdventureActor(renderer);
        renderer.transform.position = ServerPosition;

        var shadowObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        shadowObj.name = $"RemoteShadow_{EntityId}";
        shadowObj.transform.localScale = new Vector3(0.8f, 0.012f, 0.55f);
        shadowObj.GetComponent<Renderer>().sharedMaterial = shadowMaterial;
        shadowObj.GetComponent<Collider>().enabled = false;
        shadow = shadowObj.transform;
        Traveler.MarkIdentity(shadow, PaletteIndex);
        if (RedweirGameplayPresentation.TryProject(citySurface, ServerPosition, out var planted))
        {
            renderer.transform.position = planted;
            shadow.position = planted;
        }
        else
        {
            renderer.enabled = false;
            shadow.gameObject.SetActive(false);
        }

        if (ServerMoving)
        {
            Vector3 dir = ServerTarget - ServerPosition;
            if (dir.sqrMagnitude > 0.0001f) facing = dir.normalized;
        }
    }

    public void ApplyState(EntitySnapshot state)
    {
        if (disposed || state.EntityId != EntityId || state.MapId != MapId || state.Tick < LastTick)
            return;

        if (!string.IsNullOrEmpty(state.Tag))
            Tag = state.Tag;

        Vector3 nextPos = new Vector3(state.X, 0f, state.Z);
        Vector3 nextTarget = new Vector3(state.TargetX, 0f, state.TargetZ);
        Vector3 step = nextPos - ServerPosition;

        if (state.Moving)
        {
            Vector3 aim = nextTarget - nextPos;
            if (aim.sqrMagnitude > 0.0001f) facing = aim.normalized;
            else if (step.sqrMagnitude > 0.0001f) facing = step.normalized;
        }
        else if (step.sqrMagnitude > 0.0001f)
        {
            facing = step.normalized;
        }

        LastTick = state.Tick;
        ServerPosition = nextPos;
        ServerTarget = nextTarget;
        ServerMoving = state.Moving;
        lastUpdateTime = Time.unscaledTime;
    }

    public void ApplyHpState(int currentHp, int maxHp, bool isDead)
    {
        if (disposed) return;
        CurrentHp = currentHp;
        MaxHp = maxHp;
        IsDead = isDead;
    }

    public void TriggerHitFlash()
    {
        if (disposed) return;
        adventure.NoteCombat(Time.timeAsDouble);
        hitFlashTimer = 0.18f;
    }

    public void TriggerAttackVisual()
    {
        if (disposed) return;
        adventure.NoteCombat(Time.timeAsDouble);
        attackPulseTimer = 0.14f;
    }

    public void TickVisual(float dt, Camera view)
    {
        if (disposed || renderer == null || view == null) return;

        Vector3 estimated = ServerPosition;
        if (ServerMoving && !IsDead)
        {
            float extrap = Mathf.Clamp(Time.unscaledTime - lastUpdateTime, 0f, MaxExtrapolationSeconds);
            estimated = Vector3.MoveTowards(ServerPosition, ServerTarget, Protocol.MoveSpeed * extrap);
        }

        Vector3 current = renderer.transform.position;
        if (citySurface != null) current.y = 0f;
        Vector3 next;
        float error = Vector3.Distance(current, estimated);
        if (error > SnapDistance)
        {
            next = estimated;
        }
        else if (!ServerMoving && error < 0.004f)
        {
            next = ServerPosition;
        }
        else
        {
            float alpha = 1f - Mathf.Exp(-SmoothingRate * Mathf.Max(dt, 0f));
            next = Vector3.Lerp(current, estimated, alpha);
        }

        TotalVisualTravel += Vector3.Distance(current, next);
        hitFlashTimer = Mathf.Max(0f, hitFlashTimer - dt);
        attackPulseTimer = Mathf.Max(0f, attackPulseTimer - dt);

        if (citySurface != null)
        {
            if (!RedweirGameplayPresentation.TryProject(citySurface, next, out var planted) &&
                !RedweirGameplayPresentation.TryProject(citySurface, ServerPosition, out planted))
            {
                if (renderer.enabled) Debug.LogWarning("REDWEIR_VISUAL_SURFACE_MISS remote=" + EntityId);
                renderer.enabled = false;
                if (shadow != null) shadow.gameObject.SetActive(false);
                return;
            }
            renderer.enabled = true;
            if (shadow != null) shadow.gameObject.SetActive(true);
            next = planted;
        }
        renderer.transform.position = next;
        renderer.transform.localScale = attackPulseTimer > 0f ? Vector3.one * 1.1f : Vector3.one;
        if (shadow != null) shadow.position = next;

        renderer.transform.rotation = view.transform.rotation;
        if (IsDead) adventure.ClearCombat();
        adventure.Draw(DirectionalSpriteController.Sector(facing, view.transform.forward, view.transform.right),
            ServerMoving && !IsDead, Time.timeAsDouble);

        if (IsDead)
            renderer.color = new Color(0.45f, 0.45f, 0.48f, 0.72f);
        else if (hitFlashTimer > 0f)
            renderer.color = Color.Lerp(Color.white, new Color(1f, 0.35f, 0.35f, 1f), hitFlashTimer / 0.18f);
        else
            renderer.color = Color.white;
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
