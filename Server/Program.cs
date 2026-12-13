using System.Net.Sockets;
using Eternal.Shared;
using static Eternal.Shared.Protocol;

var endpoint = Endpoint(args);
using var listener = new TcpListener(endpoint) { ExclusiveAddressUse = true };
using var shutdown = new CancellationTokenSource();
var world = new WorldState(Log);
var workers = new List<Task>();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; shutdown.Cancel(); };
try { listener.Start(); }
catch (SocketException e) { Console.Error.WriteLine($"BIND_FAILED {e.SocketErrorCode}"); return 1; }
Log($"LISTEN {endpoint}");
if (Console.IsInputRedirected)
    _ = Task.Run(() => { if (Console.ReadLine() == "stop") shutdown.Cancel(); });

var tickLoop = Task.Run(async () =>
{
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(TickIntervalMs));
    try
    {
        while (await timer.WaitForNextTickAsync(shutdown.Token))
            world.StepTick();
    }
    catch (OperationCanceledException) { }
});

try
{
    while (!shutdown.IsCancellationRequested)
    {
        var peer = await listener.AcceptTcpClientAsync(shutdown.Token);
        peer.NoDelay = true;
        workers.RemoveAll(t => t.IsCompleted);
        if (workers.Count >= 16) { peer.Dispose(); continue; }
        workers.Add(Task.Run(() => Serve(peer)));
    }
}
catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { }
finally
{
    listener.Stop();
    await Task.WhenAll(workers);
    await tickLoop;
    Log($"STOP active={world.ActiveCount}");
}
return 0;

async Task Serve(TcpClient peer)
{
    using var connection = peer;
    using var sessionStop = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
    using var cancellation = sessionStop.Token.Register(peer.Dispose);
    Guid id = Guid.NewGuid();
    Player? player = null;
    Task? writerTask = null;
    string disconnectReason = WorldProtocol.ReasonLost;

    try
    {
        var stream = peer.GetStream();

        void SendLine(string line)
        {
            if (player != null && player.SyncEnabled) player.Enqueue(line);
            else Send(stream, line);
        }

        void Reject(string error)
        {
            Log($"REJECT {error}");
            SendLine(error);
        }

        try
        {
            string hello = Read(stream, HandshakeMs);
            if (hello != Hello)
            {
                Reject(hello.StartsWith("HELLO ", StringComparison.Ordinal) &&
                    uint.TryParse(hello.AsSpan(6), System.Globalization.NumberStyles.None, null, out _)
                    ? WrongVersion : Invalid);
                return;
            }

            player = world.AddSession(id, () => sessionStop.Cancel(), out int active);
            Send(stream, Welcome + id.ToString("N"));
            Log($"CONNECTED {id:N} entity={player.EntityId} active={active}");

            while (!sessionStop.IsCancellationRequested)
            {
                string message = Read(stream, IdleMs);

                if (message == Bye)
                {
                    disconnectReason = WorldProtocol.ReasonDisconnect;
                    SendLine(Bye);
                    return;
                }

                if (message == Ping)
                {
                    SendLine(Pong);
                    Log($"PONG {id:N}");
                    continue;
                }

                if (message == Sync)
                {
                    if (writerTask == null)
                    {
                        var channelReader = player.Outbound.Reader;
                        writerTask = Task.Run(() => WriteLoopAsync(stream, channelReader, sessionStop.Token));
                    }
                    world.EnableSync(id);
                    Log($"SYNC {id:N} entity={player.EntityId}");
                    continue;
                }

                if (message.StartsWith("SYNC ", StringComparison.Ordinal))
                {
                    disconnectReason = WorldProtocol.ReasonInvalid;
                    Reject(uint.TryParse(message.AsSpan(5), System.Globalization.NumberStyles.None, null, out _)
                        ? WrongVersion : Invalid);
                    return;
                }

                if (message == Snapshot)
                {
                    if (!player.SyncEnabled)
                    {
                        disconnectReason = WorldProtocol.ReasonInvalid;
                        Reject(Invalid);
                        return;
                    }
                    world.SendSnapshot(id);
                    continue;
                }

                if (message == State)
                {
                    if (player.SyncEnabled)
                    {
                        var pos = world.GetPosLine(id);
                        if (pos != null) player.Enqueue(pos);
                    }
                    else
                    {
                        Send(stream, world.HandleBaseStateOrMove(id, message));
                    }
                    continue;
                }

                if (message.StartsWith("MOVE ", StringComparison.Ordinal))
                {
                    if (player.SyncEnabled)
                    {
                        world.HandleSyncMove(id, message);
                    }
                    else
                    {
                        Send(stream, world.HandleBaseStateOrMove(id, message));
                    }
                    continue;
                }

                disconnectReason = WorldProtocol.ReasonInvalid;
                Reject(Invalid);
                return;
            }
        }
        catch (InvalidDataException e)
        {
            disconnectReason = WorldProtocol.ReasonInvalid;
            Reject(e.Message);
        }
        catch (TimeoutException)
        {
            disconnectReason = WorldProtocol.ReasonTimeout;
            Reject(Eternal.Shared.Protocol.Timeout);
        }
    }
    catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException or EndOfStreamException ||
                              shutdown.IsCancellationRequested)
    {
        Log($"CLOSED {id:N} {e.GetType().Name}");
    }
    finally
    {
        if (player != null && world.RemoveSession(id, disconnectReason, out int entityId, out string mapId, out int active))
        {
            Log($"DISCONNECTED {id:N} entity={entityId} map={mapId} reason={disconnectReason} active={active}");
        }
        if (writerTask != null)
        {
            try { await writerTask; }
            catch { }
        }
    }
}

static async Task WriteLoopAsync(NetworkStream stream, System.Threading.Channels.ChannelReader<string> reader, CancellationToken token)
{
    try
    {
        while (await reader.WaitToReadAsync(token))
        {
            while (reader.TryRead(out string? line))
                Send(stream, line);
        }
    }
    catch (Exception) when (token.IsCancellationRequested) { }
    catch (IOException) { }
    catch (ObjectDisposedException) { }
}

static void Log(string message) => Console.WriteLine($"{DateTime.UtcNow:O} {message}");
