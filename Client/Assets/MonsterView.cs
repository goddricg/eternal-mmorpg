using System;
using Eternal.Shared;
using UnityEngine;

// Visual representation and smooth movement interpolator for a single server-authoritative monster.
// Strictly server-driven: never receives local player input or physics colliders.
internal sealed class MonsterView : IDisposable
{
    private const float SmoothingRate = 16f;
    private const float MaxExtrapolationSeconds = 0.15f;
    private const float SnapDistance = 2.5f;

    public int EntityId { get; }
    public string DefinitionId { get; }
    public string DisplayName { get; }
    public string MapId { get; }
    public int PaletteIndex { get; }
    public int SpawnGeneration { get; }
    public long LastTick { get; private set; }
    public int CurrentHp { get; private set; }
    public int MaxHp { get; private set; }
    public bool IsDead => AiState == MonsterAiState.Dead || CurrentHp <= 0;
    public MonsterAiState AiState { get; private set; }
    public Vector3 ServerPosition { get; private set; }
    public Vector3 ServerTarget { get; private set; }
    public Vector3 VisualPosition => renderer != null ? renderer.transform.position : ServerPosition;
    public float TotalVisualTravel { get; private set; }

    private readonly float moveSpeed;
    private readonly SpriteRenderer renderer;
    private readonly Transform shadow;
    private Vector3 facing = Vector3.back;
    private float lastUpdateTime;
    private float hitFlashTimer;
    private float attackPulseTimer;
    private bool disposed;

    public MonsterView(MonsterSnapshot initial, Sprite front, Material shadowMaterial)
    {
        EntityId = initial.EntityId;
        DefinitionId = initial.DefinitionId;
        DisplayName = initial.DisplayName;
        MapId = initial.MapId;
        PaletteIndex = MonsterSprite.PaletteForMonster(initial.DefinitionId, initial.EntityId);
        SpawnGeneration = initial.SpawnGeneration;
        LastTick = initial.Tick;
        CurrentHp = initial.CurrentHp;
        MaxHp = initial.MaxHp;
        AiState = initial.AiState;
        ServerPosition = new Vector3(initial.X, 0f, initial.Z);
        ServerTarget = new Vector3(initial.TargetX, 0f, initial.TargetZ);
        moveSpeed = MonsterCatalog.TryGet(initial.DefinitionId, out var def) ? def.MoveSpeed : 2.2f;
        lastUpdateTime = Time.unscaledTime;

        var obj = new GameObject($"Monster_{EntityId}");
        renderer = obj.AddComponent<SpriteRenderer>();
        renderer.sprite = front;
        renderer.transform.position = ServerPosition;

        var shadowObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        shadowObj.name = $"MonsterShadow_{EntityId}";
        shadowObj.transform.localScale = new Vector3(0.75f, 0.012f, 0.52f);
        shadowObj.GetComponent<Renderer>().sharedMaterial = shadowMaterial;
        shadowObj.GetComponent<Collider>().enabled = false;
        shadow = shadowObj.transform;
        shadow.position = ServerPosition;

        Vector3 dir = ServerTarget - ServerPosition;
        if (dir.sqrMagnitude > 0.0001f)
            facing = dir.normalized;
    }

    public void ApplyState(MonsterSnapshot state)
    {
        if (disposed || state.EntityId != EntityId || state.MapId != MapId ||
            state.SpawnGeneration < SpawnGeneration || state.Tick < LastTick)
            return;

        Vector3 nextPos = new Vector3(state.X, 0f, state.Z);
        Vector3 nextTarget = new Vector3(state.TargetX, 0f, state.TargetZ);
        Vector3 step = nextPos - ServerPosition;

        if (state.AiState != MonsterAiState.Idle)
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
        CurrentHp = state.CurrentHp;
        MaxHp = state.MaxHp;
        AiState = state.AiState;
        ServerPosition = nextPos;
        ServerTarget = nextTarget;
        lastUpdateTime = Time.unscaledTime;
    }

    public void ApplyAuthoritativeDamage(int currentHp, int maxHp, long tick)
    {
        if (disposed || tick < LastTick) return;
        LastTick = tick;
        CurrentHp = Mathf.Clamp(currentHp, 0, Mathf.Max(1, maxHp));
        MaxHp = Mathf.Max(1, maxHp);
        hitFlashTimer = 0.18f;
        if (CurrentHp == 0)
            AiState = MonsterAiState.Dead;
    }

    public void TriggerAttackVisual()
    {
        if (!disposed) attackPulseTimer = 0.14f;
    }

    public void MarkDead()
    {
        if (disposed) return;
        CurrentHp = 0;
        AiState = MonsterAiState.Dead;
        hitFlashTimer = 0.2f;
    }

    public bool TryGetClickDistance(Camera view, Vector2 screenPos, out float pixelDist)
    {
        pixelDist = float.MaxValue;
        if (disposed || IsDead || view == null || renderer == null) return false;
        Vector3 screen = view.WorldToScreenPoint(VisualPosition + Vector3.up * 0.55f);
        if (screen.z <= 0f) return false;
        pixelDist = Vector2.Distance(new Vector2(screen.x, screen.y), screenPos);
        return pixelDist <= 44f;
    }

    public void TickVisual(float dt, Camera view, Sprite front, Sprite back)
    {
        if (disposed || renderer == null || view == null) return;

        bool moving = !IsDead && AiState != MonsterAiState.Idle && AiState != MonsterAiState.Attack && Vector3.Distance(ServerPosition, ServerTarget) > 0.02f;
        Vector3 estimated = ServerPosition;
        if (moving)
        {
            float extrap = Mathf.Clamp(Time.unscaledTime - lastUpdateTime, 0f, MaxExtrapolationSeconds);
            estimated = Vector3.MoveTowards(ServerPosition, ServerTarget, moveSpeed * extrap);
        }

        Vector3 current = renderer.transform.position;
        Vector3 next;
        float error = Vector3.Distance(current, estimated);
        if (error > SnapDistance)
        {
            next = estimated;
        }
        else if (!moving && error < 0.004f)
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

        float hopY = hitFlashTimer > 0f ? Mathf.Sin((hitFlashTimer / 0.18f) * Mathf.PI) * 0.12f : 0f;
        renderer.transform.position = new Vector3(next.x, hopY, next.z);
        renderer.transform.localScale = attackPulseTimer > 0f ? Vector3.one * 1.12f : Vector3.one;
        if (shadow != null) shadow.position = new Vector3(next.x, 0f, next.z);

        renderer.transform.rotation = view.transform.rotation;
        renderer.flipX = Vector3.Dot(facing, view.transform.right) < 0f;
        renderer.sprite = Vector3.Dot(facing, view.transform.forward) > 0.2f ? back : front;

        if (IsDead)
            renderer.color = new Color(0.45f, 0.45f, 0.48f, 0.7f);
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
