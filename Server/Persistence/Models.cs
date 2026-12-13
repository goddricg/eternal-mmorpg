namespace Eternal.Server.Persistence;

internal sealed record AccountRecord(
    Guid AccountId,
    string Username,
    string PasswordHash,
    DateTime CreatedUtc,
    DateTime? LastLoginUtc);

internal sealed record CharacterRecord(
    Guid CharacterId,
    Guid AccountId,
    string Name,
    DateTime CreatedUtc,
    DateTime? LastLoginUtc,
    string MapId,
    float PosX,
    float PosZ);

internal enum PersistenceConflict
{
    None,
    DuplicateUsername,
    DuplicateCharacterName,
    SlotLimitReached
}

internal sealed class PersistenceException : Exception
{
    public PersistenceConflict Conflict { get; }

    public PersistenceException(string message, PersistenceConflict conflict = PersistenceConflict.None, Exception? inner = null)
        : base(message, inner)
    {
        Conflict = conflict;
    }
}
