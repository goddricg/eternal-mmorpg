using System.Numerics;

namespace Eternal.Server.Combat;

// Minimal ADR-003 server-side combat actor contract unifying Player and MonsterInstance.
internal interface ICombatActor
{
    int EntityId { get; }
    int CombatGeneration { get; }
    bool IsPlayer { get; }
    string MapId { get; }
    Vector2 CurrentPosition { get; }
    int CurrentHp { get; }
    int MaxHp { get; }
    int AttackPower { get; }
    int DefensePower { get; }
    bool IsDead { get; }
    bool IsAlive { get; }

    // Atomically reduces HP strictly once per live hit; returns false if actor is already dead.
    bool TryApplyDamage(int amount, out int appliedDamage, out bool killedNow);
}
