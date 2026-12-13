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

internal readonly record struct DamageCredit(Guid Account, Guid Character, int Damage);

internal readonly record struct RewardResult(Progress State, int Gain, int Levels, bool Duplicate, double CalculationMs);

internal sealed partial class SqlitePersistenceStore
{
    public RewardResult CommitReward(KillReward reward) =>
        CommitShares(reward, [new(reward.Account, reward.Character, 1)])[reward.Character];

    public IReadOnlyDictionary<Guid, RewardResult> CommitShares(KillReward reward, IReadOnlyList<DamageCredit> credits)
    {
        if (!credits.Any(c => c.Character == reward.Character && c.Account == reward.Account) ||
            credits.Any(c => c.Damage <= 0) || credits.Select(c => c.Character).Distinct().Count() != credits.Count)
            throw new PersistenceException("Invalid contribution list");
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
                long total = credits.Sum(c => (long)c.Damage);
                long product(DamageCredit c) => (long)c.Damage * reward.Amount;
                var amounts = credits.ToDictionary(c => c.Character, c => (int)(product(c) / total));
                int remaining = reward.Amount - amounts.Values.Sum();
                foreach (var c in credits.OrderByDescending(c => product(c) % total).Take(remaining))
                    amounts[c.Character]++;

                cmd.CommandText = "INSERT INTO reward_receipts(run_id,outcome_id,character_id,definition,entity,generation,amount) VALUES($run,$event,$char,$def,$entity,$gen,$amount) ON CONFLICT(run_id,outcome_id) DO NOTHING";
                bool duplicate = cmd.ExecuteNonQuery() == 0;
                if (duplicate)
                {
                    cmd.CommandText = "SELECT 1 FROM reward_receipts WHERE run_id=$run AND outcome_id=$event AND character_id=$char AND definition=$def AND entity=$entity AND generation=$gen AND amount=$amount";
                    if (cmd.ExecuteScalar() == null) throw new PersistenceException("Conflicting reward receipt");
                    cmd.CommandText = "SELECT count(*) FROM reward_shares WHERE run_id=$run AND outcome_id=$event";
                    if ((long)cmd.ExecuteScalar()! != credits.Count) throw new PersistenceException("Conflicting allocation");
                }

                var results = new Dictionary<Guid, RewardResult>();
                foreach (var credit in credits)
                {
                    cmd.Parameters["$char"].Value = credit.Character.ToString("N");
                    cmd.Parameters["$owner"].Value = credit.Account.ToString("N");
                    cmd.Parameters["$amount"].Value = amounts[credit.Character];
                    cmd.Parameters.AddWithValue("$damage", credit.Damage);
                    cmd.CommandText = duplicate
                        ? "SELECT 1 FROM reward_shares WHERE run_id=$run AND outcome_id=$event AND character_id=$char AND amount=$amount AND (damage=$damage OR damage=0)"
                        : "INSERT INTO reward_shares VALUES($run,$event,$char,$damage,$amount) RETURNING 1";
                    if (cmd.ExecuteScalar() == null) throw new PersistenceException("Conflicting share");
                    cmd.Parameters.RemoveAt("$damage");

                    cmd.CommandText = "SELECT level,exp,class_id,stat_str,stat_agi,stat_vit,stat_int,stat_dex,stat_luk FROM character_stats JOIN characters USING(character_id) WHERE character_id=$char AND account_id=$owner";
                    Progress before;
                    string classId;
                    BaseStats stats;
                    using (var r = cmd.ExecuteReader())
                    {
                        if (!r.Read()) throw new PersistenceException("Reward ownership mismatch");
                        before = new(r.GetInt32(0), r.GetInt64(1));
                        classId = r.GetString(2);
                        stats = new(r.GetInt32(3), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8));
                    }

                    int gain = duplicate || before.Level == StatCalculator.MaxLevel ? 0 : amounts[credit.Character];
                    long start = Stopwatch.GetTimestamp();
                    var after = gain == 0 ? before : before.Gain(gain);
                    var max = StatCalculator.Compute(classId, after.Level, stats);
                    results.Add(credit.Character, new(after, gain, after.Level - before.Level, duplicate,
                        Stopwatch.GetElapsedTime(start).TotalMilliseconds));
                    if (gain == 0) continue;
                    using var update = conn.CreateCommand();
                    update.Transaction = tx;
                    update.CommandText = """
                        UPDATE character_stats SET level=$level, exp=$exp, updated_utc=$now,
                            current_hp=CASE WHEN level<$level AND current_hp>0 THEN $hp ELSE current_hp END,
                            current_sp=CASE WHEN level<$level AND current_hp>0 THEN $sp ELSE current_sp END
                        WHERE character_id=$char
                        """;
                    update.Parameters.AddWithValue("$level", after.Level);
                    update.Parameters.AddWithValue("$exp", after.Exp);
                    update.Parameters.AddWithValue("$hp", max.MaxHp);
                    update.Parameters.AddWithValue("$sp", max.MaxSp);
                    update.Parameters.AddWithValue("$char", credit.Character.ToString("N"));
                    update.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
                    if (update.ExecuteNonQuery() != 1) throw new PersistenceException("Reward update failed");
                }
                tx.Commit();
                return results;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or OverflowException or ArgumentOutOfRangeException)
            {
                throw new PersistenceException("Reward transaction failed", inner: ex);
            }
        }
    }
}
