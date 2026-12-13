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

    private void Start()
    {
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
                while (online && !stop.IsCancellationRequested)
                {
                    Send(stream, Eternal.Shared.Protocol.Ping);
                    if (Read(stream, HandshakeMs) != Pong) throw new FormatException();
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
            stop.Token.WaitHandle.WaitOne(1000);
        }
    }

    private void Update() { if (finished) Application.Quit(); }
    private void OnApplicationQuit() => stop.Cancel();

    private void OnGUI()
    {
        GUI.Label(new Rect(16, 16, 520, 28), status);
        if (GUI.Button(new Rect(16, 48, 130, 32), online ? "Disconnect" : "Reconnect"))
            online = !online;
    }
}
