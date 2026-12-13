using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Eternal.Shared
{
    public static class Protocol
    {
        public const int Version = 1;
        public const int SyncVersion = 1;
        public const int MaxBytes = 256;
        public const int HandshakeMs = 5000;
        public const int IdleMs = 15000;
        public const int TickRateHz = 20;
        public const int TickIntervalMs = 50;
        public const float MoveSpeed = 5f;
        public const float MaxSubstep = 0.1f;
        public const string Hello = "HELLO 1";
        public const string Welcome = "WELCOME ";
        public const string Sync = "SYNC 1";
        public const string Snapshot = "SNAPSHOT";
        public const string State = "STATE";
        public const string Ping = "PING", Pong = "PONG", Bye = "BYE";
        public const string Invalid = "ERROR INVALID", WrongVersion = "ERROR VERSION";
        public const string Oversize = "ERROR SIZE", Timeout = "ERROR TIMEOUT";
        public const string InvalidMove = "ERROR MOVE";
        public const string AuthRequired = "ERROR AUTH";
        public const string NotInWorld = "ERROR NOT_IN_WORLD";
        public const string StorageError = "ERROR STORAGE";
        public const string Unauthorized = "ERROR UNAUTHORIZED";

        public static IPEndPoint Endpoint(string[] args)
        {
            string Option(string key, string fallback)
            {
                int i = Array.IndexOf(args, key);
                if (i < 0) return fallback;
                if (i + 1 >= args.Length) throw new ArgumentException(key);
                return args[i + 1];
            }
            if (!IPAddress.TryParse(Option("--ip", "127.0.0.1"), out var ip) ||
                !IPAddress.IsLoopback(ip) ||
                !int.TryParse(Option("--port", "47777"), out int port) ||
                port < 1 || port > 65535 || port == 8080)
                throw new ArgumentException("Expected loopback and port 1-65535 excluding 8080.");
            return new IPEndPoint(ip, port);
        }

        public static void Send(NetworkStream stream, string line)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(line + "\n");
            stream.WriteTimeout = HandshakeMs;
            stream.Write(bytes, 0, bytes.Length);
        }

        // Bound the whole frame even when a peer sends only one byte at a time.
        public static string Read(NetworkStream stream, int timeoutMs)
        {
            var clock = Stopwatch.StartNew();
            var buffer = new byte[MaxBytes];
            int count = 0;
            while (true)
            {
                int remaining = timeoutMs - (int)clock.ElapsedMilliseconds;
                if (remaining <= 0) throw new TimeoutException();
                stream.ReadTimeout = remaining;
                int b;
                try { b = stream.ReadByte(); }
                catch (IOException e) when (e.InnerException is SocketException se &&
                    se.SocketErrorCode == SocketError.TimedOut) { throw new TimeoutException(); }
                if (b < 0) throw new EndOfStreamException();
                if (b == 10 && count > 0) return Encoding.ASCII.GetString(buffer, 0, count);
                if (b < 32 || b > 126) throw new InvalidDataException(Invalid);
                if (count == MaxBytes) throw new InvalidDataException(Oversize);
                buffer[count++] = (byte)b;
            }
        }
    }
}
