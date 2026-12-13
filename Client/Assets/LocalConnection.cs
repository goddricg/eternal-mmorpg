using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using static Eternal.Shared.Protocol;

public sealed class LocalConnection : MonoBehaviour
{
    private readonly CancellationTokenSource stop = new CancellationTokenSource();
    private volatile string status = "Starting";
    private volatile bool online = true;
    private volatile bool finished;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void StartClient()
    {
        var host = new GameObject("Local connection");
        DontDestroyOnLoad(host);
        host.AddComponent<LocalConnection>();
    }

    private volatile string snapshot;
    private string pending;
    public string Status => status;
    public string Snapshot => snapshot;
    public void Walk(string map, int generation, Vector3 point) =>
        Interlocked.Exchange(ref pending, FormattableString.Invariant($"MOVE {map} {generation} {point.x:F4} {point.z:F4}"));

    private void Start()
    {
        Application.targetFrameRate = 60;
        gameObject.AddComponent<PrototypeWorld>();
        Application.runInBackground = true;
        var args = Environment.GetCommandLineArgs();
        try
        {
            var endpoint = Endpoint(args);
            bool test = Array.IndexOf(args, "--session-test") >= 0;
            Task.Run(() => Run(endpoint, test));
        }
        catch (ArgumentException e) { Report(e.Message); }
    }

    private void Report(string value)
    {
        status = value;
        Debug.Log("Network " + value);
    }

    private void Run(IPEndPoint endpoint, bool test)
    {
        int completed = 0;
        while (!stop.IsCancellationRequested)
        {
            if (!online) { Thread.Sleep(100); continue; }
            try
            {
                Report("Connecting " + endpoint);
                using var socket = new TcpClient(endpoint.AddressFamily);
                var connect = socket.ConnectAsync(endpoint.Address, endpoint.Port);
                if (!connect.Wait(HandshakeMs)) throw new TimeoutException();
                using var stream = socket.GetStream();
                Send(stream, Hello);
                string reply = Read(stream, HandshakeMs);
                if (!reply.StartsWith(Welcome, StringComparison.Ordinal) ||
                    !Guid.TryParseExact(reply.Substring(Welcome.Length), "N", out var id))
                    throw new FormatException();
                Report("Connected " + id.ToString("N"));
                var ping = System.Diagnostics.Stopwatch.StartNew();
                while (online && !stop.IsCancellationRequested)
                {
                    if (!test)
                    {
                        Send(stream, Interlocked.Exchange(ref pending, null) ?? "STATE");
                        string state = Read(stream, HandshakeMs);
                        if (state.StartsWith("POS ", StringComparison.Ordinal)) snapshot = state;
                        else if (state != "ERROR MOVE") throw new FormatException();
                        Thread.Sleep(25);
                        if (ping.ElapsedMilliseconds < 2000) continue;
                        ping.Restart();
                    }
                    Send(stream, Eternal.Shared.Protocol.Ping);
                    if (Read(stream, HandshakeMs) != Pong) throw new FormatException();
                    if (!test) continue;
                    Report("PONG " + id.ToString("N"));
                    for (int i = 0; i < 20 && online && !stop.IsCancellationRequested; i++)
                        Thread.Sleep(100);
                    if (test) break;
                }
                Send(stream, Bye);
                if (Read(stream, HandshakeMs) != Bye) throw new FormatException();
                Report("Disconnected " + id.ToString("N"));
                if (test && ++completed == 2) { finished = true; return; }
            }
            catch (Exception e)
            {
                Report("Connection lost " + e.GetType().Name);
            }
            finally
            {
                snapshot = null;
                Interlocked.Exchange(ref pending, null);
            }
            stop.Token.WaitHandle.WaitOne(1000);
        }
    }

    private void Update() { if (finished) Application.Quit(); }
    private void OnApplicationQuit() => stop.Cancel();

    public void Toggle() => online = !online;
    public bool Online => online;
}
