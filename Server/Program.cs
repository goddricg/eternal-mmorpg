using System.Collections.Concurrent;
using System.Net.Sockets;
using static Eternal.Shared.Protocol;

var endpoint = Endpoint(args);
using var listener = new TcpListener(endpoint) { ExclusiveAddressUse = true };
using var shutdown = new CancellationTokenSource();
var sessions = new ConcurrentDictionary<Guid, TcpClient>();
var workers = new List<Task>();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; shutdown.Cancel(); };
try { listener.Start(); }
catch (SocketException e) { Console.Error.WriteLine($"BIND_FAILED {e.SocketErrorCode}"); return 1; }
Log($"LISTEN {endpoint}");
if (Console.IsInputRedirected)
    _ = Task.Run(() => { if (Console.ReadLine() == "stop") shutdown.Cancel(); });
try
{
    while (!shutdown.IsCancellationRequested)
    {
        var peer = await listener.AcceptTcpClientAsync(shutdown.Token);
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
    Log($"STOP active={sessions.Count}");
}
return 0;

void Serve(TcpClient peer)
{
    using var connection = peer;
    using var cancellation = shutdown.Token.Register(peer.Dispose);
    Guid id = Guid.NewGuid();
    try
    {
        var stream = peer.GetStream();
        void Reject(string error)
        {
            Log($"REJECT {error}");
            Send(stream, error);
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
            if (!sessions.TryAdd(id, peer)) throw new InvalidOperationException();
            Send(stream, Welcome + id.ToString("N"));
            Log($"CONNECTED {id:N} active={sessions.Count}");
            var player = new Player();
            while (true)
            {
                string message = Read(stream, IdleMs);
                if (message == Bye) { Send(stream, Bye); return; }
                if (message == "STATE" || message.StartsWith("MOVE ", StringComparison.Ordinal))
                {
                    Send(stream, player.Respond(message, id));
                    continue;
                }
                if (message != Ping) { Reject(Invalid); return; }
                Send(stream, Pong);
                Log($"PONG {id:N}");
            }
        }
        catch (InvalidDataException e) { Reject(e.Message); }
        catch (TimeoutException) { Reject(Eternal.Shared.Protocol.Timeout); }
    }
    catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException ||
                               shutdown.IsCancellationRequested) { Log($"CLOSED {id:N} {e.GetType().Name}"); }
    finally
    {
        if (sessions.TryRemove(id, out _)) Log($"DISCONNECTED {id:N} active={sessions.Count}");
    }
}

static void Log(string message) => Console.WriteLine($"{DateTime.UtcNow:O} {message}");
