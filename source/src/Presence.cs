using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace IdleMafiaBot
{

    static class DiscordPresence
    {

        public const string AppId = "1522473810190798978";

        public const string Logo = "https://afkmacro.com/logo.png";
        public const string SiteLink = "https://afkmacro.com/idlemafia/";

        internal static string AppIdOverride, PipeName = "discord-ipc-";
        static string App { get { return AppIdOverride ?? AppId; } }

        public static Func<bool> On = () => false;

        public static Func<string> Line = () => null;
        public static Action<string> Log = s => { };

        public static Action Changed = null;

        static Thread thread;
        static readonly object gate = new object();
        static readonly AutoResetEvent wake = new AutoResetEvent(false);
        static volatile string state = "off";

        public static string State { get { return state; } }

        public static void Begin()
        {
#if !ANDROID
            lock (gate)
            {
                if (thread == null)
                {
                    thread = new Thread(Work) { IsBackground = true, Name = "discord status", Priority = ThreadPriority.BelowNormal };
                    thread.Start();
                }
            }
#endif
            wake.Set();
        }

        public static void Wake() { wake.Set(); }

        static void Say(string s)
        {
            if (state == s) return;
            state = s;
            var c = Changed;
            if (c != null) try { c(); } catch (Exception) { }
        }

#if !ANDROID
        static Stream pipe;
        static readonly object writeLock = new object();
        static string shown;
        static DateTime started, lastTry = DateTime.MinValue, lastSent;
        static volatile bool ready, refused;

        static void Work()
        {
            while (true)
            {
                try { Turn(); }
                catch (Exception) { Drop(); }
                wake.WaitOne(15000);
            }
        }

        static void Turn()
        {
            bool on = false;
            try { on = On(); } catch (Exception) { }
            if (!on) { Drop(); Say("off"); return; }
            if (App.Length == 0) { Say("no app id"); return; }
            string line = null;
            try { line = Line(); } catch (Exception) { }
            if (line == null)
            {

                if (pipe != null && shown != null) { Send(1, Activity(null)); shown = null; }
                started = DateTime.MinValue;
                Say(pipe != null && ready ? "connected" : "waiting for discord");
                return;
            }
            if (started == DateTime.MinValue) started = DateTime.UtcNow;
            if (pipe == null || !ready)
            {
                if (pipe == null && DateTime.UtcNow - lastTry < TimeSpan.FromSeconds(60)) { Say("waiting for discord"); return; }
                if (pipe == null) Connect();
                if (pipe == null || !ready) { Say("waiting for discord"); return; }
            }

            if (line != shown || DateTime.UtcNow - lastSent > TimeSpan.FromMinutes(5))
            {
                Send(1, Activity(line));
                shown = line;
                lastSent = DateTime.UtcNow;
            }
            Say("shown");
        }

        static string Activity(string line)
        {
            int pid = 0;
            try { pid = Process.GetCurrentProcess().Id; } catch (Exception) { }
            var sb = new StringBuilder("{\"cmd\":\"SET_ACTIVITY\",\"args\":{\"pid\":").Append(pid);
            if (line != null)
            {
                long start = (long)(started - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                sb.Append(",\"activity\":{\"details\":").Append(Json(line))
                  .Append(",\"timestamps\":{\"start\":").Append(start).Append('}')
                  .Append(",\"assets\":{\"large_image\":").Append(Json(Logo)).Append(",\"large_text\":\"Idle Mafia Macro\"}")
                  .Append(",\"buttons\":[{\"label\":\"Get the macro\",\"url\":").Append(Json(SiteLink)).Append("}]}");
            }
            return sb.Append("},\"nonce\":\"").Append(Guid.NewGuid().ToString("N")).Append("\"}").ToString();
        }

        static string Json(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 32) sb.Append(' ');
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        static void Connect()
        {
            lastTry = DateTime.UtcNow;
            ready = refused = false;
            Stream s = null;
            for (int i = 0; i < 10 && s == null; i++) s = Open(i);
            if (s == null) return;
            pipe = s;
            var reader = new Thread(() => Read(s)) { IsBackground = true, Name = "discord status read" };
            reader.Start();
            if (!Send(0, "{\"v\":1,\"client_id\":" + Json(App) + "}")) return;

            for (int i = 0; i < 50 && !ready && pipe == s; i++) Thread.Sleep(100);
            if (!ready) Drop();
            else Log("Discord status: connected to the Discord app");
        }

        static Stream Open(int n)
        {
#if LINUX
            foreach (var root in new[] { Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR"), Environment.GetEnvironmentVariable("TMPDIR"),
                                         Environment.GetEnvironmentVariable("TMP"), Environment.GetEnvironmentVariable("TEMP"), "/tmp" })
            {
                if (string.IsNullOrEmpty(root)) continue;
                foreach (var sub in new[] { "", "app/com.discordapp.Discord/", "snap.discord/", "app/com.discordapp.DiscordCanary/" })
                {
                    string path = root.TrimEnd('/') + "/" + sub + PipeName + n;
                    if (!File.Exists(path)) continue;
                    Socket sock = null;
                    try
                    {
                        sock = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                        sock.Connect(new UnixPath(path));
                        return new NetworkStream(sock, true);
                    }
                    catch (Exception) { if (sock != null) try { sock.Close(); } catch (Exception) { } }
                }
            }
            return null;
#else
            if (n == 0) pipes = PipeNames();
            if (pipes != null && Array.IndexOf(pipes, PipeName + n) < 0) return null;
            System.IO.Pipes.NamedPipeClientStream p = null;
            try
            {

                p = new System.IO.Pipes.NamedPipeClientStream(".", PipeName + n, System.IO.Pipes.PipeDirection.InOut, System.IO.Pipes.PipeOptions.Asynchronous);
                p.Connect(pipes != null ? 1000 : 60);
                return p;
            }
            catch (Exception) { if (p != null) try { p.Dispose(); } catch (Exception) { } return null; }
#endif
        }

#if !LINUX
        static string[] pipes;

        static string[] PipeNames()
        {
            try
            {
                var all = Directory.GetFiles(@"\\.\pipe\");
                var names = new string[all.Length];
                for (int i = 0; i < all.Length; i++) names[i] = all[i].Substring(all[i].LastIndexOf('\\') + 1);
                return names;
            }
            catch (Exception) { return null; }
        }
#endif

        static bool Send(int op, string json)
        {
            var s = pipe;
            if (s == null) return false;
            try
            {
                var body = Encoding.UTF8.GetBytes(json);
                var frame = new byte[8 + body.Length];
                BitConverter.GetBytes(op).CopyTo(frame, 0);
                BitConverter.GetBytes(body.Length).CopyTo(frame, 4);
                body.CopyTo(frame, 8);
                lock (writeLock) { s.Write(frame, 0, frame.Length); s.Flush(); }
                return true;
            }
            catch (Exception) { Drop(); return false; }
        }

        static void Read(Stream s)
        {
            try
            {
                var head = new byte[8];
                while (pipe == s)
                {
                    if (!Fill(s, head, 8)) break;
                    int op = BitConverter.ToInt32(head, 0), len = BitConverter.ToInt32(head, 4);
                    if (len < 0 || len > 1 << 20) break;
                    var body = new byte[len];
                    if (!Fill(s, body, len)) break;
                    string text = Encoding.UTF8.GetString(body);
                    if (op == 1 && text.Contains("\"READY\"")) ready = true;
                    else if (op == 1 && text.Contains("\"ERROR\"") && !refused)
                    {
                        refused = true;
                        var m = Regex.Match(text, "\"message\"\\s*:\\s*\"([^\"]{0,200})\"");
                        Log("Discord status: Discord said no (" + (m.Success ? m.Groups[1].Value : "an error") + ")");
                    }
                    else if (op == 3) Send(4, text);
                    else if (op == 2)
                    {
                        var m = Regex.Match(text, "\"message\"\\s*:\\s*\"([^\"]{0,200})\"");
                        Log("Discord status: Discord closed it (" + (m.Success ? m.Groups[1].Value : "no reason") + ")");
                        break;
                    }
                }
            }
            catch (Exception) { }
            if (pipe == s) Drop();
        }

        static bool Fill(Stream s, byte[] buf, int n)
        {
            int got = 0;
            while (got < n)
            {
                int r = s.Read(buf, got, n - got);
                if (r <= 0) return false;
                got += r;
            }
            return true;
        }

        static void Drop()
        {
            var s = pipe;
            pipe = null;
            ready = false;
            shown = null;
            if (s != null) try { s.Close(); } catch (Exception) { }
        }

#if LINUX

        sealed class UnixPath : EndPoint
        {
            readonly string path;
            public UnixPath(string p) { path = p; }
            public override AddressFamily AddressFamily { get { return AddressFamily.Unix; } }
            public override SocketAddress Serialize()
            {
                var bytes = Encoding.UTF8.GetBytes(path);
                var sa = new SocketAddress(AddressFamily.Unix, 2 + bytes.Length + 1);
                for (int i = 0; i < bytes.Length; i++) sa[2 + i] = bytes[i];
                sa[2 + bytes.Length] = 0;
                return sa;
            }
            public override EndPoint Create(SocketAddress sa)
            {
                var b = new byte[sa.Size - 2];
                for (int i = 0; i < b.Length; i++) b[i] = sa[2 + i];
                return new UnixPath(Encoding.UTF8.GetString(b).TrimEnd('\0'));
            }
            public override string ToString() { return path; }
        }
#endif
#endif
    }
}
