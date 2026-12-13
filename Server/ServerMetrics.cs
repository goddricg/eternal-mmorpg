using System.Diagnostics;
using System.Globalization;

namespace Eternal.Server;

// Lightweight server performance baseline telemetry (Phase 007-B & 007-C Section 16).
internal sealed class ServerMetrics
{
    private readonly object gate = new();
    private readonly Stopwatch uptime = Stopwatch.StartNew();
    private readonly Process currentProcess = Process.GetCurrentProcess();
    private readonly TimeSpan startCpuTime;
    private readonly long startAllocBytes;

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

    public string FormatSummary(int activePlayers, int activeMonsters)
    {
        long ticks;
        double avgMs;
        double maxMs;
        long netMsgs;
        long monMsgs;
        int maxQ;
        long drops;
        long combatEvts;
        double atkAvgMs;
        double atkMaxMs;

        lock (gate)
        {
            ticks = tickCount;
            avgMs = tickCount > 0 ? totalTickMs / tickCount : 0d;
            maxMs = maxTickMs;
            netMsgs = totalOutboundMessages;
            monMsgs = monsterOutboundMessages;
            maxQ = maxOutboundQueueDepth;
            drops = slowPeerDrops;
            combatEvts = combatEventCount;
            atkAvgMs = attackProcCount > 0 ? totalAttackProcMs / attackProcCount : 0d;
            atkMaxMs = maxAttackProcMs;
        }

        double elapsedMs = Math.Max(1d, uptime.Elapsed.TotalMilliseconds);
        double elapsedSec = elapsedMs / 1000d;
        currentProcess.Refresh();
        double cpuMs = Math.Max(0d, (currentProcess.TotalProcessorTime - startCpuTime).TotalMilliseconds);
        double cpuPct = (cpuMs / (elapsedMs * Math.Max(1, Environment.ProcessorCount))) * 100d;
        double combatEps = combatEvts / elapsedSec;
        double allocKb = Math.Max(0L, GC.GetTotalAllocatedBytes(precise: false) - startAllocBytes) / 1024d;
        int entities = activePlayers + activeMonsters;

        return string.Format(
            CultureInfo.InvariantCulture,
            "METRICS ticks={0} tick_avg_ms={1:F4} tick_max_ms={2:F4} monsters={3} players={4} entities={5} cpu_ms={6:F2} cpu_pct={7:F2} net_msgs={8} monster_msgs={9} max_queue_depth={10} slow_drops={11} combat_events={12} combat_eps={13:F2} attack_avg_ms={14:F4} attack_max_ms={15:F4} gc_alloc_kb={16:F1}",
            ticks, avgMs, maxMs, activeMonsters, activePlayers, entities, cpuMs, cpuPct, netMsgs, monMsgs, maxQ, drops,
            combatEvts, combatEps, atkAvgMs, atkMaxMs, allocKb);
    }
}
