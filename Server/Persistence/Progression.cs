using System.Diagnostics;
using Eternal.Shared;
using Microsoft.Data.Sqlite;

namespace Eternal.Server.Persistence;

// Prototype thresholds are costs within each level, not cumulative experience.
internal readonly record struct Progress(int Level, long Exp)
{
    public static int Required(int level) => level switch
    {
        < StatCalculator.MinLevel or > StatCalculator.MaxLevel => throw new ArgumentOutOfRangeException(nameof(level)),
        StatCalculator.MaxLevel => 0,
        _ => 100 * level
    };

    public Progress Gain(long amount)
    {
        if (amount <= 0 || Exp < 0 || Exp >= Math.Max(1, Required(Level)))
            throw new ArgumentOutOfRangeException(nameof(amount));
        long remaining = checked(Exp + amount);
        int level = Level;
        while (level < StatCalculator.MaxLevel && remaining >= Required(level))
            remaining -= Required(level++);
        return new(level, level == StatCalculator.MaxLevel ? 0 : remaining);
    }
}

internal sealed record KillReward(Guid Run, long Outcome, Guid Account, Guid Character,
    string Definition, int Entity, int Generation)
{
    public int Amount => Definition == MonsterCatalog.TestMonster001Id ? 25 : 0;
}

internal readonly record struct RewardResult(Progress State, int Gain, int Levels, bool Duplicate, double CalculationMs);

internal sealed partial class SqlitePersistenceStore
{
    public RewardResult CommitReward(KillReward reward)
    {
        if (reward.Run == Guid.Empty || reward.Outcome <= 0 || reward.Generation <= 0 ||
            !MonsterProtocol.IsMonsterEntityId(reward.Entity) || reward.Amount <= 0)
            throw new PersistenceException("Invalid kill identity or definition");

        lock (dbLock)
        {
            try
            {
                using var conn = OpenConfiguredConnection();
                using var tx = BeginImmediate(conn);
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.Parameters.AddWithValue("$char", reward.Character.ToString("N"));
                cmd.Parameters.AddWithValue("$owner", reward.Account.ToString("N"));
                cmd.Parameters.AddWithValue("$run", reward.Run.ToString("N"));
                cmd.Parameters.AddWithValue("$event", reward.Outcome);
                cmd.Parameters.AddWithValue("$def", reward.Definition);
                cmd.Parameters.AddWithValue("$entity", reward.Entity);
                cmd.Parameters.AddWithValue("$gen", reward.Generation);
                cmd.Parameters.AddWithValue("$amount", reward.Amount);
                cmd.CommandText = "SELECT level,exp FROM character_stats JOIN characters USING(character_id) WHERE character_id=$char AND account_id=$owner";
                Progress before;
                using (var reader = cmd.ExecuteReader())
                {
                    if (!reader.Read()) throw new PersistenceException("Reward ownership mismatch");
                    before = new(reader.GetInt32(0), reader.GetInt64(1));
                }

                cmd.CommandText = "INSERT INTO reward_receipts(run_id,outcome_id,character_id,definition,entity,generation,amount) VALUES($run,$event,$char,$def,$entity,$gen,$amount) ON CONFLICT(run_id,outcome_id) DO NOTHING";
                if (cmd.ExecuteNonQuery() == 0)
                {
                    cmd.CommandText = "SELECT 1 FROM reward_receipts WHERE run_id=$run AND outcome_id=$event AND character_id=$char AND definition=$def AND entity=$entity AND generation=$gen AND amount=$amount";
                    if (cmd.ExecuteScalar() == null) throw new PersistenceException("Conflicting reward receipt");
                    tx.Commit();
                    return new(before, 0, 0, true, 0);
                }

                long start = Stopwatch.GetTimestamp();
                var after = before.Gain(reward.Amount);
                double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                cmd.CommandText = "UPDATE character_stats SET level=$level, exp=$exp, updated_utc=$now WHERE character_id=$char";
                cmd.Parameters.AddWithValue("$level", after.Level);
                cmd.Parameters.AddWithValue("$exp", after.Exp);
                cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
                if (cmd.ExecuteNonQuery() != 1) throw new PersistenceException("Reward update failed");
                tx.Commit();
                return new(after, before.Level == StatCalculator.MaxLevel ? 0 : reward.Amount, after.Level - before.Level, false, elapsed);
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or OverflowException or ArgumentOutOfRangeException)
            {
                throw new PersistenceException("Reward transaction failed", inner: ex);
            }
        }
    }
}
