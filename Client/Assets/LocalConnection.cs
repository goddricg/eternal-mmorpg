using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Eternal.Shared;
using UnityEngine;
using static Eternal.Shared.Protocol;

public enum NetworkEventKind
{
    Disconnected,
    Self,
    MapChange,
    SnapBegin,
    Spawn,
    SnapEnd,
    Update,
    Despawn,
    LegacyPos,
    MoveRejected
}

public sealed class NetworkEvent
{
    public NetworkEventKind Kind { get; }
    public EntitySnapshot Entity { get; }
    public MapChangeNotice MapChange { get; }
    public SnapshotHeader SnapHeader { get; }
    public DespawnNotice Despawn { get; }
    public string RawLine { get; }

    private NetworkEvent(
        NetworkEventKind kind,
        EntitySnapshot entity = null,
        MapChangeNotice mapChange = null,
        SnapshotHeader snapHeader = null,
        DespawnNotice despawn = null,
        string rawLine = null)
    {
        Kind = kind;
        Entity = entity;
        MapChange = mapChange;
        SnapHeader = snapHeader;
        Despawn = despawn;
        RawLine = rawLine;
    }

    public static NetworkEvent CreateDisconnected() => new NetworkEvent(NetworkEventKind.Disconnected);
    public static NetworkEvent CreateSelf(EntitySnapshot entity) => new NetworkEvent(NetworkEventKind.Self, entity: entity);
    public static NetworkEvent CreateMap(MapChangeNotice notice) => new NetworkEvent(NetworkEventKind.MapChange, mapChange: notice);
    public static NetworkEvent CreateSnapBegin(SnapshotHeader header) => new NetworkEvent(NetworkEventKind.SnapBegin, snapHeader: header);
    public static NetworkEvent CreateSpawn(EntitySnapshot entity) => new NetworkEvent(NetworkEventKind.Spawn, entity: entity);
    public static NetworkEvent CreateSnapEnd(SnapshotHeader header) => new NetworkEvent(NetworkEventKind.SnapEnd, snapHeader: header);
    public static NetworkEvent CreateUpdate(EntitySnapshot entity) => new NetworkEvent(NetworkEventKind.Update, entity: entity);
    public static NetworkEvent CreateDespawn(DespawnNotice notice) => new NetworkEvent(NetworkEventKind.Despawn, despawn: notice);
    public static NetworkEvent CreateLegacyPos(string line) => new NetworkEvent(NetworkEventKind.LegacyPos, rawLine: line);
    public static NetworkEvent CreateMoveRejected() => new NetworkEvent(NetworkEventKind.MoveRejected);
}

public sealed class LocalConnection : MonoBehaviour
{
    private readonly CancellationTokenSource stop = new CancellationTokenSource();
    private readonly ConcurrentQueue<NetworkEvent> inbox = new ConcurrentQueue<NetworkEvent>();
    private readonly AutoResetEvent outboundSignal = new AutoResetEvent(false);
    private volatile string status = "Starting";
    private volatile bool online = true;
    private volatile bool finished;
    private volatile string snapshot;
    private string pendingMove;
    private int snapshotRequested;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void StartClient()
    {
        var host = new GameObject("Local connection");
        DontDestroyOnLoad(host);
        host.AddComponent<LocalConnection>();
    }

    public string Status => status;
    public string Snapshot => snapshot;
    public bool Online => online;

    public bool TryDequeueEvent(out NetworkEvent evt) => inbox.TryDequeue(out evt);

    public void Walk(string map, int generation, Vector3 point)
    {
        Interlocked.Exchange(ref pendingMove,
            FormattableString.Invariant($"MOVE {map} {generation} {point.x:F4} {point.z:F4}"));
        outboundSignal.Set();
    }

    public void RequestSnapshot()
    {
        Interlocked.Exchange(ref snapshotRequested, 1);
        outboundSignal.Set();
    }

    public void Toggle()
    {
        online = !online;
        outboundSignal.Set();
    }

    private void Start()
    {
        Application.targetFrameRate = 60;
        gameObject.AddComponent<PrototypeWorld>();
        Application.runInBackground = true;
        var args = Environment.GetCommandLineArgs();
        try
        {
            var endpoint = Endpoint(args);
            bool sessionTest = Array.IndexOf(args, "--session-test") >= 0;
            Task.Run(() => Run(endpoint, sessionTest));
        }
        catch (ArgumentException e) { Report(e.Message); }
    }

    private void Report(string value)
    {
        status = value;
        Debug.Log("Network " + value);
    }

    private void Run(IPEndPoint endpoint, bool sessionTest)
    {
        int completed = 0;
        while (!stop.IsCancellationRequested)
        {
            if (!online)
            {
                outboundSignal.WaitOne(100);
                continue;
            }

            if (sessionTest)
            {
                if (RunSessionTestCycle(endpoint, ref completed))
                    return;
                stop.Token.WaitHandle.WaitOne(1000);
                continue;
            }

            RunMultiplayerCycle(endpoint);
            stop.Token.WaitHandle.WaitOne(1000);
        }
    }

    // Preserves exact Phase 003 --session-test lifecycle behavior.
    private bool RunSessionTestCycle(IPEndPoint endpoint, ref int completed)
    {
        try
        {
            Report("Connecting " + endpoint);
            using var socket = new TcpClient(endpoint.AddressFamily) { NoDelay = true };
            var connect = socket.ConnectAsync(endpoint.Address, endpoint.Port);
            if (!connect.Wait(HandshakeMs)) throw new TimeoutException();
            using var stream = socket.GetStream();
            Send(stream, Hello);
            string reply = Read(stream, HandshakeMs);
            if (!reply.StartsWith(Welcome, StringComparison.Ordinal) ||
                !Guid.TryParseExact(reply.Substring(Welcome.Length), "N", out var id))
                throw new FormatException();
            Report("Connected " + id.ToString("N"));
            Send(stream, Eternal.Shared.Protocol.Ping);
            if (Read(stream, HandshakeMs) != Pong) throw new FormatException();
            Report("PONG " + id.ToString("N"));
            for (int i = 0; i < 20 && online && !stop.IsCancellationRequested; i++)
                Thread.Sleep(100);
            Send(stream, Bye);
            if (Read(stream, HandshakeMs) != Bye) throw new FormatException();
            Report("Disconnected " + id.ToString("N"));
            if (++completed == 2) { finished = true; return true; }
        }
        catch (Exception e)
        {
            Report("Connection lost " + e.GetType().Name);
        }
        finally
        {
            snapshot = null;
            Interlocked.Exchange(ref pendingMove, null);
        }
        return false;
    }

    private void RunMultiplayerCycle(IPEndPoint endpoint)
    {
        using var connStop = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        Task writerTask = null;
        try
        {
            Report("Connecting " + endpoint);
            using var socket = new TcpClient(endpoint.AddressFamily) { NoDelay = true };
            var connect = socket.ConnectAsync(endpoint.Address, endpoint.Port);
            if (!connect.Wait(HandshakeMs)) throw new TimeoutException();
            using var stream = socket.GetStream();
            var writeLock = new object();

            void SafeSend(string line)
            {
                lock (writeLock) Send(stream, line);
            }

            SafeSend(Hello);
            string reply = Read(stream, HandshakeMs);
            if (!reply.StartsWith(Welcome, StringComparison.Ordinal) ||
                !Guid.TryParseExact(reply.Substring(Welcome.Length), "N", out var id))
                throw new FormatException();
            Report("Connected " + id.ToString("N"));
            SafeSend(Sync);

            writerTask = Task.Run(() =>
            {
                var pingClock = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    while (online && !connStop.IsCancellationRequested)
                    {
                        string move = Interlocked.Exchange(ref pendingMove, null);
                        if (move != null) SafeSend(move);

                        if (Interlocked.Exchange(ref snapshotRequested, 0) != 0)
                            SafeSend(Eternal.Shared.Protocol.Snapshot);

                        if (pingClock.ElapsedMilliseconds >= 2000)
                        {
                            pingClock.Restart();
                            SafeSend(Eternal.Shared.Protocol.Ping);
                        }

                        outboundSignal.WaitOne(25);
                    }

                    if (!connStop.IsCancellationRequested)
                        SafeSend(Bye);
                }
                catch (Exception) { }
            });

            while (!connStop.IsCancellationRequested)
            {
                string line = Read(stream, IdleMs);
                if (line == Bye)
                {
                    Report("Disconnected " + id.ToString("N"));
                    break;
                }
                if (line == Pong) continue;
                if (line == InvalidMove)
                {
                    inbox.Enqueue(NetworkEvent.CreateMoveRejected());
                    continue;
                }
                if (WorldProtocol.TryParseSelf(line, out var self))
                {
                    snapshot = WorldProtocol.FormatPos(self.MapId, self.Generation, self.X, self.Z);
                    inbox.Enqueue(NetworkEvent.CreateSelf(self));
                    continue;
                }
                if (WorldProtocol.TryParseMap(line, out var mapNotice))
                {
                    snapshot = WorldProtocol.FormatPos(mapNotice.MapId, mapNotice.Generation, mapNotice.X, mapNotice.Z);
                    inbox.Enqueue(NetworkEvent.CreateMap(mapNotice));
                    continue;
                }
                if (WorldProtocol.TryParseSnapBegin(line, out var snapBegin))
                {
                    inbox.Enqueue(NetworkEvent.CreateSnapBegin(snapBegin));
                    continue;
                }
                if (WorldProtocol.TryParseSpawn(line, out var spawn))
                {
                    inbox.Enqueue(NetworkEvent.CreateSpawn(spawn));
                    continue;
                }
                if (WorldProtocol.TryParseSnapEnd(line, out var snapEnd))
                {
                    inbox.Enqueue(NetworkEvent.CreateSnapEnd(snapEnd));
                    continue;
                }
                if (WorldProtocol.TryParseUpdate(line, out var update))
                {
                    inbox.Enqueue(NetworkEvent.CreateUpdate(update));
                    continue;
                }
                if (WorldProtocol.TryParseDespawn(line, out var despawn))
                {
                    inbox.Enqueue(NetworkEvent.CreateDespawn(despawn));
                    continue;
                }
                if (line.StartsWith("POS ", StringComparison.Ordinal))
                {
                    snapshot = line;
                    inbox.Enqueue(NetworkEvent.CreateLegacyPos(line));
                    continue;
                }
                throw new FormatException("Unexpected message: " + line);
            }
        }
        catch (Exception e)
        {
            if (!stop.IsCancellationRequested)
                Report("Connection lost " + e.GetType().Name);
        }
        finally
        {
            connStop.Cancel();
            outboundSignal.Set();
            if (writerTask != null)
            {
                try { writerTask.Wait(1000); }
                catch { }
            }
            snapshot = null;
            Interlocked.Exchange(ref pendingMove, null);
            Interlocked.Exchange(ref snapshotRequested, 0);
            inbox.Enqueue(NetworkEvent.CreateDisconnected());
        }
    }

    private void Update() { if (finished) Application.Quit(); }

    private void OnApplicationQuit()
    {
        stop.Cancel();
        outboundSignal.Set();
    }
}
