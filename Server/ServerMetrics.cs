using System.Diagnostics;
using System.Globalization;

namespace Eternal.Server;

// Lightweight server performance baseline telemetry (Phase 007-B Section 13).
internal sealed class ServerMetrics
{
    private readonly object gate = new();
    private readonly Stopwatch uptime = Stopwatch.StartNew();
    private readonly Process currentProcess = Process.GetCurrentProcess();
    private readonly TimeSpan startCpuTime;

    private long tickCount;
    private double totalTickMs;
    private double maxTickMs;
    private long totalOutboundMessages;
    private long monsterOutboundMessages;
    private int maxOutboundQueueDepth;
    private long slowPeerDrops;

    public ServerMetrics()
    {
        startCpuTime = currentProcess.TotalProcessorTime;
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

    public string FormatSummary(int activePlayers, int activeMonsters)
    {
        long ticks;
        double avgMs;
        double maxMs;
        long netMsgs;
        long monMsgs;
        int maxQ;
        long drops;

        lock (gate)
        {
            ticks = tickCount;
            avgMs = tickCount > 0 ? totalTickMs / tickCount : 0d;
            maxMs = maxTickMs;
            netMsgs = totalOutboundMessages;
            monMsgs = monsterOutboundMessages;
            maxQ = maxOutboundQueueDepth;
            drops = slowPeerDrops;
        }

        double elapsedMs = Math.Max(1d, uptime.Elapsed.TotalMilliseconds);
        currentProcess.Refresh();
        double cpuMs = Math.Max(0d, (currentProcess.TotalProcessorTime - startCpuTime).TotalMilliseconds);
        double cpuPct = (cpuMs / (elapsedMs * Math.Max(1, Environment.ProcessorCount))) * 100d;
        int entities = activePlayers + activeMonsters;

        return string.Format(
            CultureInfo.InvariantCulture,
            "METRICS ticks={0} tick_avg_ms={1:F4} tick_max_ms={2:F4} monsters={3} players={4} entities={5} cpu_ms={6:F2} cpu_pct={7:F2} net_msgs={8} monster_msgs={9} max_queue_depth={10} slow_drops={11}",
            ticks, avgMs, maxMs, activeMonsters, activePlayers, entities, cpuMs, cpuPct, netMsgs, monMsgs, maxQ, drops);
    }
}
