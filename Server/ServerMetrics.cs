using System.Diagnostics;
using System.Globalization;

namespace Eternal.Server;

// Lightweight server performance baseline telemetry (Phase 007-B & 007-C Section 16).
internal sealed class ServerMetrics
{
    private const int TickWindowCap = 8192;
    private readonly object gate = new();
    private readonly Stopwatch uptime = Stopwatch.StartNew();
    private readonly Process currentProcess = Process.GetCurrentProcess();
    private readonly TimeSpan startCpuTime;
    private readonly long startAllocBytes;
    private readonly double[] tickSamples = new double[TickWindowCap];
    private int tickSampleCount;
    private int tickSampleCursor;
    private long tickBudgetOverruns;

    private long tickCount;
    private double totalTickMs;
    private double maxTickMs;
    private long totalOutboundMessages;
    private long monsterOutboundMessages;
    private int maxOutboundQueueDepth;
    private long slowPeerDrops;
    private long combatEventCount;
    private long attackProcCount;
    private double totalAttackProcMs;
    private double maxAttackProcMs;
    private long lootResolutionCount;
    private double totalLootResMs;
    private double maxLootResMs;
    private long rewardTxCount;
    private double totalRewardTxMs;
    private double maxRewardTxMs;
    private int maxRewardQueueDepth;
    private long pickupCount;
    private double totalPickupProcMs;
    private double maxPickupProcMs;
    private long invTxCount;
    private double totalInvTxMs;
    private double maxInvTxMs;
    private int maxInvQueueDepth;

    public ServerMetrics()
    {
        startCpuTime = currentProcess.TotalProcessorTime;
        startAllocBytes = GC.GetTotalAllocatedBytes(precise: false);
    }

    public void RecordTick(double durationMs)
    {
        lock (gate)
        {
            tickCount++;
            totalTickMs += durationMs;
            if (durationMs > maxTickMs) maxTickMs = durationMs;
            if (durationMs > 50d) tickBudgetOverruns++;
            tickSamples[tickSampleCursor] = durationMs;
            tickSampleCursor = (tickSampleCursor + 1) % TickWindowCap;
            if (tickSampleCount < TickWindowCap) tickSampleCount++;
        }
    }

    public void RecordOutbound(bool isMonster, int queueDepth)
    {
        lock (gate)
        {
            totalOutboundMessages++;
            if (isMonster) monsterOutboundMessages++;
            if (queueDepth > maxOutboundQueueDepth) maxOutboundQueueDepth = queueDepth;
        }
    }

    public void RecordSlowPeerDrop()
    {
        lock (gate)
        {
            slowPeerDrops++;
        }
    }

    public void RecordCombatEvent(int count = 1)
    {
        lock (gate)
        {
            combatEventCount += count;
        }
    }

    public void RecordAttackProcessing(double durationMs)
    {
        lock (gate)
        {
            attackProcCount++;
            totalAttackProcMs += durationMs;
            if (durationMs > maxAttackProcMs) maxAttackProcMs = durationMs;
        }
    }

    public void RecordLootResolution(double durationMs)
    {
        lock (gate)
        {
            lootResolutionCount++;
            totalLootResMs += durationMs;
            if (durationMs > maxLootResMs) maxLootResMs = durationMs;
        }
    }

    public void RecordRewardTransaction(double durationMs, int queueDepth)
    {
        lock (gate)
        {
            rewardTxCount++;
            totalRewardTxMs += durationMs;
            if (durationMs > maxRewardTxMs) maxRewardTxMs = durationMs;
            if (queueDepth > maxRewardQueueDepth) maxRewardQueueDepth = queueDepth;
        }
    }

    public void RecordPickupProcessing(double procMs)
    {
        lock (gate)
        {
            pickupCount++;
            totalPickupProcMs += procMs;
            if (procMs > maxPickupProcMs) maxPickupProcMs = procMs;
        }
    }

    public void RecordInventoryTransaction(double txMs, int queueDepth)
    {
        lock (gate)
        {
            invTxCount++;
            totalInvTxMs += txMs;
            if (txMs > maxInvTxMs) maxInvTxMs = txMs;
            if (queueDepth > maxInvQueueDepth) maxInvQueueDepth = queueDepth;
        }
    }

    public string FormatSummary(int activePlayers, int activeMonsters, int activeLoot = 0)
    {
        long ticks;
        double avgMs;
        double maxMs;
        double p95Ms = 0d;
        double p99Ms = 0d;
        long overruns;
        long netMsgs;
        long monMsgs;
        int maxQ;
        long drops;
        long combatEvts;
        double atkAvgMs;
        double atkMaxMs;
        double lootAvgMs;
        double lootMaxMs;
        double rewardTxAvgMs;
        double rewardTxMaxMs;
        int rewardQMax;
        long pickups;
        double pickupAvgMs;
        double pickupMaxMs;
        double invTxAvgMs;
        double invTxMaxMs;
        int invQMax;
        double[]? sampleCopy = null;

        lock (gate)
        {
            ticks = tickCount;
            avgMs = tickCount > 0 ? totalTickMs / tickCount : 0d;
            maxMs = maxTickMs;
            overruns = tickBudgetOverruns;
            if (tickSampleCount > 0)
            {
                sampleCopy = new double[tickSampleCount];
                Array.Copy(tickSamples, sampleCopy, tickSampleCount);
            }
            netMsgs = totalOutboundMessages;
            monMsgs = monsterOutboundMessages;
            maxQ = maxOutboundQueueDepth;
            drops = slowPeerDrops;
            combatEvts = combatEventCount;
            atkAvgMs = attackProcCount > 0 ? totalAttackProcMs / attackProcCount : 0d;
            atkMaxMs = maxAttackProcMs;
            lootAvgMs = lootResolutionCount > 0 ? totalLootResMs / lootResolutionCount : 0d;
            lootMaxMs = maxLootResMs;
            rewardTxAvgMs = rewardTxCount > 0 ? totalRewardTxMs / rewardTxCount : 0d;
            rewardTxMaxMs = maxRewardTxMs;
            rewardQMax = maxRewardQueueDepth;
            pickups = pickupCount;
            pickupAvgMs = pickupCount > 0 ? totalPickupProcMs / pickupCount : 0d;
            pickupMaxMs = maxPickupProcMs;
            invTxAvgMs = invTxCount > 0 ? totalInvTxMs / invTxCount : 0d;
            invTxMaxMs = maxInvTxMs;
            invQMax = maxInvQueueDepth;
        }

        if (sampleCopy != null && sampleCopy.Length > 0)
        {
            Array.Sort(sampleCopy);
            int idx95 = Math.Clamp((int)Math.Ceiling(sampleCopy.Length * 0.95) - 1, 0, sampleCopy.Length - 1);
            int idx99 = Math.Clamp((int)Math.Ceiling(sampleCopy.Length * 0.99) - 1, 0, sampleCopy.Length - 1);
            p95Ms = sampleCopy[idx95];
            p99Ms = sampleCopy[idx99];
        }

        double elapsedMs = Math.Max(1d, uptime.Elapsed.TotalMilliseconds);
        double elapsedSec = elapsedMs / 1000d;
        currentProcess.Refresh();
        double cpuMs = Math.Max(0d, (currentProcess.TotalProcessorTime - startCpuTime).TotalMilliseconds);
        double cpuPct = (cpuMs / (elapsedMs * Math.Max(1, Environment.ProcessorCount))) * 100d;
        double memMb = currentProcess.WorkingSet64 / (1024d * 1024d);
        double combatEps = combatEvts / elapsedSec;
        double allocKb = Math.Max(0L, GC.GetTotalAllocatedBytes(precise: false) - startAllocBytes) / 1024d;
        int entities = activePlayers + activeMonsters;

        return string.Format(
            CultureInfo.InvariantCulture,
            "METRICS ticks={0} tick_avg_ms={1:F4} tick_p95_ms={29:F4} tick_p99_ms={30:F4} tick_max_ms={2:F4} tick_overruns={31} mem_mb={32:F2} monsters={3} players={4} entities={5} cpu_ms={6:F2} cpu_pct={7:F2} net_msgs={8} monster_msgs={9} max_queue_depth={10} slow_drops={11} combat_events={12} combat_eps={13:F2} attack_avg_ms={14:F4} attack_max_ms={15:F4} gc_alloc_kb={16:F1} loot={17} loot_res_avg_ms={18:F4} loot_res_max_ms={19:F4} reward_tx_avg_ms={20:F4} reward_tx_max_ms={21:F4} reward_queue_max={22} pickups={23} pickup_avg_ms={24:F4} pickup_max_ms={25:F4} inv_tx_avg_ms={26:F4} inv_tx_max_ms={27:F4} inv_queue_max={28}",
            ticks, avgMs, maxMs, activeMonsters, activePlayers, entities, cpuMs, cpuPct, netMsgs, monMsgs, maxQ, drops,
            combatEvts, combatEps, atkAvgMs, atkMaxMs, allocKb, activeLoot, lootAvgMs, lootMaxMs, rewardTxAvgMs, rewardTxMaxMs, rewardQMax,
            pickups, pickupAvgMs, pickupMaxMs, invTxAvgMs, invTxMaxMs, invQMax, p95Ms, p99Ms, overruns, memMb);
    }
}
