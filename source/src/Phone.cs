using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace IdleMafiaBot
{

    static class RemoteTap
    {
        static long until;
        [ThreadStatic] public static bool Mine;
        public static void Hold() { Interlocked.Exchange(ref until, DateTime.UtcNow.AddSeconds(30).Ticks); }

        public static void Release() { Interlocked.Exchange(ref until, 0); }
        public static bool Held { get { return DateTime.UtcNow.Ticks < Interlocked.Read(ref until); } }

        public static void Check() { if (!Mine && Held) throw new UserBusyException(); }
    }

    sealed partial class PhoneRemote
    {
        public const string Relay = "wss://relay.afkmacro.com";
        public const string PageUrl = "https://afkmacro.com/phone/";
        static readonly TimeSpan TooOld = TimeSpan.FromMinutes(2);
        static readonly string[] Commands = { "start", "stop", "status", "preset", "hello", "web", "log", "problems", "problem", "screenshot", "report", "notify", "live", "tap", "botcheck" };

        static readonly string[] Kinds = { "problem", "rarity", "globalboss", "shop", "level", "boss", "property", "shipment" };

        readonly Bot bot;
        readonly Settings s;
        readonly Action<string> log;
        readonly Action save;
        readonly string dir;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly object gate = new object(), sendGate = new object();

        readonly Dictionary<string, DateTime> seen = new Dictionary<string, DateTime>();
        const int SeenMax = 5000;

        readonly DateTime born = DateTime.UtcNow;
        bool listening;
        Thread thread;
        ClientWebSocket ws;
        volatile int phones;
        volatile bool pushNow;
        Header last;
        DateTime lastPush = DateTime.MinValue;

        public event Action Changed;

        public Action<Dictionary<string, string>, Action<string>> ApplySettings;
        public Action<string, string, Action<string>> Ask;
        public Func<string> PageState;

        public static string RelayOverride;

        public PhoneRemote(Bot bot, Settings settings, Action<string> log, Action save, string dir)
        {
            this.bot = bot;
            s = settings;
            this.log = log;
            this.save = save;
            this.dir = dir;
            bot.HeaderRead += h => { if (h != null) { last = h; pushNow = true; } };

        }

        readonly Dictionary<string, DateTime> notified = new Dictionary<string, DateTime>();
        readonly List<DateTime> notifyTimes = new List<DateTime>();

        void Notify(Ping kind, string title, string text, string account)
        {
            if (!On || !Connected || kind == Ping.Test || kind == Ping.Summary) return;
            if (Array.IndexOf((s.PhoneNotify ?? "").Split(','), kind.ToString().ToLowerInvariant()) < 0) return;
            var now = DateTime.UtcNow;
            lock (notified)
            {
                DateTime at;
                string seenKey = (account ?? "") + "\n" + (title ?? "");
                if (notified.TryGetValue(seenKey, out at) && now - at < TimeSpan.FromMinutes(10)) return;
                notifyTimes.RemoveAll(t => now - t > TimeSpan.FromHours(1));
                if (notifyTimes.Count >= 20) return;
                notified[seenKey] = now;
                notifyTimes.Add(now);
                if (notified.Count > 200) notified.Clear();
            }
            byte[] k = Key(s.PhoneKey);
            if (k == null) return;
            string name = kind.ToString().ToLowerInvariant();
            string body = "{\"from\":\"bot\",\"at\":" + Now() + ",\"notify\":{\"kind\":" + StatsCard.Q(name) + ",\"title\":" + StatsCard.Q(Trim(title, 80))
                          + ",\"text\":" + StatsCard.Q(Trim(text, 300)) + ",\"account\":" + StatsCard.Q(account ?? "") + "}}";
            ThreadPool.QueueUserWorkItem(_ => Send("n1." + Seal(k, body).Substring(3)));
        }

        static string Trim(string t, int max) { t = t ?? ""; return t.Length > max ? t.Substring(0, max - 1) + "\u2026" : t; }

        public bool On { get { return !ended && s.PhoneRemote && License.Pro && Key(s.PhoneKey) != null; } }

        volatile bool ended;

        public void End()
        {
            ended = true;
            lock (gate) { if (listening) { Discord.Any -= Notify; listening = false; } }
            var w = ws;
            if (w != null) try { w.Abort(); } catch (Exception) { }
            wake.Set();
        }
        public bool Connected { get { var w = ws; return w != null && w.State == WebSocketState.Open; } }
        public int Phones { get { return Connected ? phones : 0; } }

        const string B32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

        public static string NewCode()
        {
            var b = new byte[16];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            var sb = new StringBuilder();
            int acc = 0, n = 0;
            foreach (byte x in b)
            {
                acc = (acc << 8) | x; n += 8;
                while (n >= 5) { sb.Append(B32[(acc >> (n - 5)) & 31]); n -= 5; }
            }
            if (n > 0) sb.Append(B32[(acc << (5 - n)) & 31]);
            return sb.ToString();
        }

        public static byte[] Key(string code)
        {
            string c = Regex.Replace((code ?? "").ToUpperInvariant(), @"[\s-]", "");
            if (c.Length != 26) return null;
            var o = new List<byte>();
            int acc = 0, n = 0;
            foreach (char ch in c)
            {
                int v = B32.IndexOf(ch);
                if (v < 0) return null;
                acc = (acc << 5) | v; n += 5;
                if (n >= 8) { o.Add((byte)(acc >> (n - 8))); n -= 8; acc &= (1 << n) - 1; }
            }
            return o.Count == 16 ? o.ToArray() : null;
        }

        public static string Pretty(string code)
        {
            string c = Regex.Replace((code ?? "").ToUpperInvariant(), @"[\s-]", "");
            var parts = new List<string>();
            for (int i = 0; i < c.Length; i += 4) parts.Add(c.Substring(i, Math.Min(4, c.Length - i)));
            return string.Join("-", parts);
        }

        public static string PairLink(string code) { return PageUrl + "#" + Regex.Replace((code ?? "").ToUpperInvariant(), @"[\s-]", ""); }

        static byte[] Hmac(byte[] key, byte[] data) { using (var h = new HMACSHA256(key)) return h.ComputeHash(data); }
        static byte[] Hmac(byte[] key, string label) { return Hmac(key, Encoding.UTF8.GetBytes(label)); }

        internal static string Room(byte[] k)
        {
            var h = Hmac(k, "imb phone room");
            var sb = new StringBuilder();
            for (int i = 0; i < 16; i++) sb.Append(h[i].ToString("x2"));
            return sb.ToString();
        }

        internal static string Seal(byte[] k, string plain)
        {
            byte[] enc = Hmac(k, "imb phone enc"), mac = Hmac(k, "imb phone mac");
            using (var aes = Aes.Create())
            {
                aes.Key = enc; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7;
                aes.GenerateIV();
                byte[] p = Encoding.UTF8.GetBytes(plain), ct;
                using (var e = aes.CreateEncryptor()) ct = e.TransformFinalBlock(p, 0, p.Length);
                var body = new byte[16 + ct.Length];
                Array.Copy(aes.IV, body, 16);
                Array.Copy(ct, 0, body, 16, ct.Length);
                var tag = Hmac(mac, body);
                var all = new byte[body.Length + 32];
                Array.Copy(body, all, body.Length);
                Array.Copy(tag, 0, all, body.Length, 32);
                return "e1." + Convert.ToBase64String(all);
            }
        }

        internal static string Open(byte[] k, string msg)
        {
            if (msg == null || !msg.StartsWith("e1.", StringComparison.Ordinal)) return null;
            byte[] all;
            try { all = Convert.FromBase64String(msg.Substring(3)); } catch (FormatException) { return null; }
            if (all.Length < 16 + 16 + 32 || (all.Length - 48) % 16 != 0) return null;
            byte[] enc = Hmac(k, "imb phone enc"), mac = Hmac(k, "imb phone mac");
            var body = new byte[all.Length - 32];
            Array.Copy(all, body, body.Length);
            var tag = Hmac(mac, body);
            int diff = 0;
            for (int i = 0; i < 32; i++) diff |= tag[i] ^ all[body.Length + i];
            if (diff != 0) return null;
            try
            {
                using (var aes = Aes.Create())
                {
                    aes.Key = enc; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7;
                    var iv = new byte[16];
                    Array.Copy(body, iv, 16);
                    aes.IV = iv;
                    using (var d = aes.CreateDecryptor()) return Encoding.UTF8.GetString(d.TransformFinalBlock(body, 16, body.Length - 16));
                }
            }
            catch (CryptographicException) { return null; }
        }

        public void Wake()
        {
            if (ended) return;
            lock (gate)
            {
                if (!listening) { Discord.Any += Notify; listening = true; }
                if (thread == null && On)
                {
                    thread = new Thread(Loop) { IsBackground = true, Name = "phone" };
                    thread.Start();
                }
            }
            var w = ws;
            if (w != null && (!On || connectedKey != s.PhoneKey)) try { w.Abort(); } catch (Exception) { }
            wake.Set();
        }

        string connectedKey;

        void Loop()
        {

            while (!ended)
            {
                try { Run(); }
                catch (Exception e) { try { log("Phone remote: something went wrong (" + Short(e) + "), it tries again in a minute"); } catch (Exception) { } }
                if (!ended) Thread.Sleep(60000);
            }
        }

        void Run()
        {
            int fails = 0;
            bool said = false;
            while (!ended)
            {
                if (!On) { wake.WaitOne(TimeSpan.FromMinutes(1)); continue; }
                string code = s.PhoneKey;
                byte[] k = Key(code);
                string url = (RelayOverride ?? Relay) + "/r/" + Room(k) + "?as=bot";
                var w = new ClientWebSocket();
                w.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
                try
                {
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                    if (!w.ConnectAsync(new Uri(url), CancellationToken.None).Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException("no answer");
                    ws = w; connectedKey = code; phones = 0;
                    if ((fails > 0 && !droppedQuietly) || !said) log("Phone remote: connected to afkmacro.com's relay");
                    said = true; fails = 0;
                    connectedAt = DateTime.UtcNow;
                    Fire();
                    SignInLook(true);
                    Session(w, k);

                    if (On && w.CloseStatus.HasValue) SayClosed("the relay closed it, code " + (int)w.CloseStatus.Value + (string.IsNullOrEmpty(w.CloseStatusDescription) ? "" : " \"" + w.CloseStatusDescription + "\""));
                }
                catch (Exception e)
                {
                    if (connectedAt != DateTime.MinValue && On) SayClosed("dropped without a close (" + Short(e) + (w.CloseStatus.HasValue ? ", code " + (int)w.CloseStatus.Value : "") + ")");
                    else if (fails == 0 && On) log("Phone remote: couldn't reach afkmacro.com's relay (" + Short(e) + "), it tries again");
                    fails++;
                }
                finally
                {
                    connectedAt = DateTime.MinValue;
                    ws = null; phones = 0;
                    try { w.Abort(); w.Dispose(); } catch (Exception) { }
                    Fire();
                }
                if (!On) { if (said) log("Phone remote: off"); said = false; fails = 0; continue; }

                int wait = fails <= 1 ? 5 : fails == 2 ? 15 : fails == 3 ? 60 : 300;
                wake.WaitOne(TimeSpan.FromSeconds(wait));
            }
        }

        DateTime connectedAt = DateTime.MinValue;
        string closedSaid;
        DateTime closedSaidAt;
        int closedSame;
        bool droppedQuietly;

        void SayClosed(string why)
        {
            int secs = (int)(DateTime.UtcNow - connectedAt).TotalSeconds;
            var now = DateTime.UtcNow;
            if (why == closedSaid && now - closedSaidAt < TimeSpan.FromMinutes(10)) { closedSame++; droppedQuietly = true; return; }
            log("Phone remote: the connection ended after " + secs + " s - " + why + (closedSame > 0 && why == closedSaid ? " (" + closedSame + " more like it in the last 10 minutes)" : "") + ", it connects again");
            closedSaid = why; closedSaidAt = now; closedSame = 0; droppedQuietly = false;
        }

        static string Short(Exception e)
        {
            while (e.InnerException != null) e = e.InnerException;
            string m = e.Message;
            return m.Length > 120 ? m.Substring(0, 120) : m;
        }

        void Fire() { var c = Changed; if (c != null) try { c(); } catch (Exception) { } }

        void Session(ClientWebSocket w, byte[] k)
        {
            var buf = new byte[64 * 1024];
            var text = new MemoryStream();
            System.Threading.Tasks.Task<WebSocketReceiveResult> pending = null;
            DateTime nextPing = DateTime.UtcNow.AddSeconds(30);
            while (w.State == WebSocketState.Open && On && s.PhoneKey == connectedKey)
            {
                if (pending == null) pending = w.ReceiveAsync(new ArraySegment<byte>(buf), CancellationToken.None);
                if (pending.Wait(1000))
                {
                    var r = pending.Result;
                    pending = null;
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    text.Write(buf, 0, r.Count);
                    if (text.Length > 256 * 1024) break;
                    if (r.EndOfMessage)
                    {
                        string msg = Encoding.UTF8.GetString(text.ToArray());
                        text.SetLength(0);
                        Got(k, msg);
                    }
                }
                var now = DateTime.UtcNow;
                if (now >= nextPing) { Send("ping"); nextPing = now.AddSeconds(30); }
                SignInTick(now);

                if (phones > 0 && ((pushNow && now - lastPush > TimeSpan.FromSeconds(2)) || now - lastPush > TimeSpan.FromSeconds(5)))
                {
                    pushNow = false; lastPush = now;
                    Send(Seal(k, Status()));
                }
            }
        }

        void Send(string text)
        {
            var w = ws;
            if (w == null) return;
            lock (sendGate)
            {
                try { w.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(text)), WebSocketMessageType.Text, true, CancellationToken.None).Wait(15000); }
                catch (Exception) { }
            }
        }

        void Got(byte[] k, string msg)
        {
            if (msg == "pong") return;
            if (msg.StartsWith("{", StringComparison.Ordinal))
            {

                string relay = StatsCard.TopLevel(msg, "relay"), n = relay != null ? StatsCard.TopLevel(relay, "phones") : null;
                int count;
                if (n != null && int.TryParse(n, NumberStyles.Integer, CultureInfo.InvariantCulture, out count))
                {
                    if (count > phones) { pushNow = true; Knocked(); }
                    if (count != phones) { phones = count; Fire(); }
                }
                return;
            }
            string plain = Open(k, msg);
            if (plain == null || StatsCard.TopLevel(plain, "from") != "phone") return;
            string id = StatsCard.TopLevel(plain, "id"), what = StatsCard.TopLevel(plain, "do"), arg = StatsCard.TopLevel(plain, "arg") ?? "", at = StatsCard.TopLevel(plain, "at");
            long ms;
            if (id == null || !Regex.IsMatch(id, @"^[A-Za-z0-9_-]{4,40}$") || Array.IndexOf(Commands, what) < 0
                || !long.TryParse(at, NumberStyles.Integer, CultureInfo.InvariantCulture, out ms)) return;
            if (arg.Length > 60) arg = arg.Substring(0, 60);
            var now = DateTime.UtcNow;
            var when = ms >= 0 && ms < 253402300799999L ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms) : DateTime.MinValue;

            bool late = Math.Abs((now - when).TotalMinutes) > TooOld.TotalMinutes || when < born.AddSeconds(-30);
            if (!late)
                lock (seen)
                {
                    if (seen.ContainsKey(id)) return;
                    if (seen.Count >= 500)
                    {

                        foreach (var gone in seen.Where(e => now - e.Value > TooOld + TimeSpan.FromMinutes(1)).Select(e => e.Key).ToList()) seen.Remove(gone);

                        if (seen.Count >= SeenMax) return;
                    }
                    seen.Add(id, when);
                }
            if (what == "hello") HelloHeard();
            if (what == "hello" || what == "status") { pushNow = true; lastPush = DateTime.MinValue; if (what == "hello") return; }
            if (late)
            {
                Answer(k, id, false, "That came in too late (or your phone's clock is off), so it wasn't done. Try again.");
                return;
            }
            if (what == "status") { Answer(k, id, true, ""); return; }
            if (what == "notify")
            {

                var pickedKinds = (StatsCard.TopLevel(plain, "arg") ?? "").Split(',').Where(x => Array.IndexOf(Kinds, x) >= 0).Distinct().ToArray();
                s.PhoneNotify = string.Join(",", pickedKinds);
                save();
                log("Phone remote: notifications for " + (pickedKinds.Length == 0 ? "nothing" : s.PhoneNotify));
                Answer(k, id, true, "");
                pushNow = true;
                return;
            }

            if (what == "botcheck") { log("Phone remote: Do the bot check"); bot.AskCheck((ok, t) => { Answer(k, id, ok, t); pushNow = true; }); return; }
            if (what == "web") { string web = StatsCard.TopLevel(plain, "web"); ThreadPool.QueueUserWorkItem(_ => Web(k, id, web)); return; }
            if (what == "log" || what == "problems" || what == "problem" || what == "screenshot" || what == "live" || what == "tap")
            {
                string full = StatsCard.TopLevel(plain, "arg") ?? "";
                ThreadPool.QueueUserWorkItem(_ => Look(k, id, what, full.Length > 200 ? "" : full));
                return;
            }
            log("Phone remote: " + what + (arg.Length > 0 ? " " + arg : ""));

            var h = bot.Remote.Handler;
            if (h == null) { Answer(k, id, false, "The bot's window isn't ready yet. Try again in a minute."); return; }

            h(what, arg, (ok, t) => { Answer(k, id, ok, t); pushNow = true; });
        }

        void Web(byte[] k, string id, string web)
        {
            string m = web != null ? StatsCard.TopLevel(web, "m") ?? "GET" : "GET", p = web != null ? StatsCard.TopLevel(web, "p") ?? "" : "", b = web != null ? StatsCard.TopLevel(web, "b") ?? "" : "";

            Action<int, string> reply = (status, body) => ThreadPool.QueueUserWorkItem(_ =>
                Send(Seal(k, "{\"from\":\"bot\",\"at\":" + Now() + ",\"web\":{\"id\":" + StatsCard.Q(id) + ",\"status\":" + status + ",\"body\":" + StatsCard.Q(body ?? "") + "}}")));
            try
            {
                if (b.Length > 16000) { reply(413, "Too much at once."); return; }
                p = p.Split('?')[0];
                if (m == "GET" && p == "/config") { reply(200, PhoneWeb.Config(s, dir)); return; }
                if (m == "POST" && p == "/config")
                {
                    Dictionary<string, string> changes;
                    string why = PhoneWeb.Changes(b, out changes);
                    if (why != null) { reply(400, why); return; }
                    var apply = ApplySettings;
                    if (apply == null) { reply(503, "Not saved. The macro's window isn't ready yet. Try again in a moment."); return; }
                    log("Phone remote: settings saved (" + string.Join(", ", changes.Keys.Take(12)) + (changes.Count > 12 ? ", ..." : "") + ")");
                    apply(changes, err => { reply(err == null ? 200 : 400, err ?? "ok"); pushNow = true; });
                    return;
                }
                if (m == "GET" && p == "/config/state")
                {
                    int n = 0;
                    try { var a = Path.Combine(dir, "problems", "active"); if (Directory.Exists(a)) n = Directory.GetFiles(a, "*.png").Length; } catch (Exception) { }
                    reply(200, "{\"busy\":false,\"state\":" + StatsCard.Q(bot.Running ? "bot on" : "bot stopped") + ",\"note\":\"\",\"version\":" + StatsCard.Q(Program.Version)
                               + ",\"problems\":" + n + ",\"links\":{}}");
                    return;
                }
                if (m == "GET" && p == "/page") { var ps = PageState; reply(200, ps != null ? ps() ?? "{}" : "{}"); return; }
                if (m == "GET" && p == "/stats") { reply(200, bot.StatsJson()); return; }
                if (m == "POST" && (p == "/cmd/start" || p == "/cmd/stop"))
                {
                    var h = bot.Remote.Handler;
                    if (h == null) { reply(503, "not ready"); return; }
                    log("Phone remote: " + p.Substring(5));
                    h(p.Substring(5), "", (ok, t) => { reply(200, "ok"); pushNow = true; });
                    return;
                }
                if (m == "POST" && p == "/ask")
                {
                    string what = StatsCard.TopLevel(b, "what") ?? "", arg = StatsCard.TopLevel(b, "arg") ?? "";
                    var ask = Ask;
                    if (ask == null) { reply(200, "{\"ok\":false,\"say\":\"The macro's window isn't ready yet.\"}"); return; }
                    ask(what, arg, json => { reply(200, "{" + json + "}"); pushNow = true; });
                    return;
                }
                reply(404, "Not on the phone.");
            }
            catch (Exception e) { reply(500, "Something went wrong. " + e.Message); }
        }

        void Look(byte[] k, string id, string what, string arg)
        {
            Action<bool, string, string> done = (ok, text, data) => Send(Seal(k, "{\"from\":\"bot\",\"at\":" + Now() + ",\"done\":{\"id\":" + StatsCard.Q(id) + ",\"ok\":" + (ok ? "true" : "false")
                + ",\"text\":" + StatsCard.Q(text ?? "") + (data != null ? ",\"data\":" + data : "") + "}}"));
            try
            {
                string active = Path.Combine(Path.Combine(dir, "problems"), "active");
                switch (what)
                {
                    case "log":
                        done(true, "", "{\"lines\":[" + string.Join(",", Tail(Path.Combine(dir, "IdleMafiaBot.log"), 120).Select(StatsCard.Q)) + "]}");
                        return;
                    case "problems":
                    {
                        var files = Directory.Exists(active) ? new DirectoryInfo(active).GetFiles("*.png").OrderByDescending(f => f.LastWriteTimeUtc).Take(40).ToList() : new List<FileInfo>();
                        done(true, "", "{\"items\":[" + string.Join(",", files.Select(f => "{\"n\":" + StatsCard.Q(f.Name) + ",\"t\":" + StatsCard.Q(f.LastWriteTime.ToString("dd-MM HH:mm", CultureInfo.InvariantCulture)) + "}")) + "]}");
                        return;
                    }
                    case "problem":
                    {
                        string name = Path.GetFileName(arg ?? "");
                        string file = Path.Combine(active, name);
                        if (name.Length == 0 || name != arg || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) { done(false, "That picture isn't there any more.", null); return; }
                        byte[] jpg = Discord.JpgOf(file);
                        done(jpg != null, jpg != null ? name : "That picture couldn't be read.", jpg != null ? "{\"jpg\":" + StatsCard.Q(Convert.ToBase64String(jpg)) + "}" : null);
                        return;
                    }
                    case "live":
                    {

                        string why;
                        byte[] jpg = LiveFrame(out why);
                        done(jpg != null, jpg != null ? "" : why, jpg != null ? "{\"jpg\":" + StatsCard.Q(Convert.ToBase64String(jpg)) + "}" : null);
                        return;
                    }
                    case "tap":
                    {
                        string said = Tap(arg);
                        Thread.Sleep(450);
                        string why;
                        byte[] jpg = said == null ? LiveFrame(out why) : null;
                        done(said == null, said ?? "", jpg != null ? "{\"jpg\":" + StatsCard.Q(Convert.ToBase64String(jpg)) + "}" : null);
                        return;
                    }
                    case "screenshot":
                    {
                        string why = "The macro's window isn't ready yet. Try again in a minute.";
                        byte[] jpg = null;
                        var shot = bot.Remote.Shot;
                        if (shot != null) jpg = shot(out why);
                        if (jpg != null) log("Phone remote: screenshot");
                        done(jpg != null, jpg != null ? "Your game right now." : why, jpg != null ? "{\"jpg\":" + StatsCard.Q(Convert.ToBase64String(jpg)) + "}" : null);
                        return;
                    }
                }
            }
            catch (Exception e) { done(false, "Something went wrong. " + e.Message, null); }
        }

        byte[] LiveFrame(out string why)
        {
            why = "The macro's window isn't ready yet. Try again in a minute.";
            var shot = bot.Remote.Shot;
            byte[] jpg = shot != null ? shot(out why) : null;
            if (jpg == null) return null;
            try
            {
                using (var ms = new MemoryStream(jpg))
                using (var big = new System.Drawing.Bitmap(ms))
                {
                    if (big.Width <= 800) return jpg;
                    int w = 800, h = Math.Max(1, big.Height * 800 / big.Width);
                    using (var small = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
                    {
                        using (var g = System.Drawing.Graphics.FromImage(small))
                        {
                            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                            g.DrawImage(big, 0, 0, w, h);
                        }
                        var codec = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);
                        using (var ps = new System.Drawing.Imaging.EncoderParameters(1))
                        using (var outp = new MemoryStream())
                        {
                            ps.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 65L);
                            small.Save(outp, codec, ps);
                            return outp.ToArray();
                        }
                    }
                }
            }
            catch (Exception) { return jpg; }
        }

        DateTime tapSaid = DateTime.MinValue;

        string Tap(string arg)
        {
            var parts = (arg ?? "").Split(',');
            double fx, fy;
            if (parts.Length != 2 || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out fx) || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out fy)
                || fx < 0 || fx > 1 || fy < 0 || fy > 1) return "That tap didn't come through right. Try again.";
            RemoteTap.Hold();
            if (DateTime.UtcNow - tapSaid > TimeSpan.FromMinutes(1)) log("Phone remote: you're pressing in the game from your phone - the macro waits until you're done");
            tapSaid = DateTime.UtcNow;
            Thread.Sleep(400);
            var before = Native.RealPixels();
            RemoteTap.Mine = true;
            try
            {
                var w = new RobloxWindow { Pinned = bot.Pinned };
                if (!w.Find()) return "Roblox isn't open on the PC.";
                if (w.Minimized) return "Roblox is minimized on the PC.";
                if (!w.BeginAct()) return "Roblox couldn't be brought to the front. Try again.";
                try { w.Click((int)Math.Round(fx * (w.Width - 1)), (int)Math.Round(fy * (w.Height - 1))); }
                finally { w.EndAct(true); }
                RemoteTap.Hold();
                return null;
            }
            catch (UserBusyException) { return "Someone is using the mouse on the PC, so it wasn't pressed."; }
            catch (WindowChangedException e) { return "It wasn't pressed, " + e.Message + "."; }
            catch (Exception e) { return "It wasn't pressed. " + e.Message; }
            finally { RemoteTap.Mine = false; Native.RestorePixels(before); }
        }

        static List<string> Tail(string file, int n)
        {
            try
            {
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long from = Math.Max(0, fs.Length - 65536);
                    fs.Seek(from, SeekOrigin.Begin);
                    using (var r = new StreamReader(fs, Encoding.UTF8))
                    {
                        var lines = r.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
                        if (from > 0 && lines.Count > 0) lines.RemoveAt(0);
                        return lines.Skip(Math.Max(0, lines.Count - n)).ToList();
                    }
                }
            }
            catch (Exception) { return new List<string>(); }
        }

        void Answer(byte[] k, string id, bool ok, string text)
        {

            ThreadPool.QueueUserWorkItem(_ => Send(Seal(k, "{\"from\":\"bot\",\"at\":" + Now() + ",\"done\":{\"id\":" + StatsCard.Q(id) + ",\"ok\":" + (ok ? "true" : "false") + ",\"text\":" + StatsCard.Q(text ?? "") + "}}")));
        }

        static string Now() { return ((long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds).ToString(CultureInfo.InvariantCulture); }

        static string N(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }

        internal string Status()
        {
            var h = last;
            var sb = new StringBuilder("{\"from\":\"bot\",\"at\":" + Now() + ",\"status\":{");
            string state = !bot.Running ? "stopped" : bot.OutOfGame ? "offline" : "playing";
            sb.Append("\"state\":" + StatsCard.Q(state) + ",\"version\":" + StatsCard.Q(Program.Version));
            string name = h != null && !string.IsNullOrWhiteSpace(h.Name) ? h.Name : s.Account;
            if (!string.IsNullOrWhiteSpace(name)) sb.Append(",\"account\":" + StatsCard.Q(name.Trim()));
            if (h != null)
            {
                Action<string, int> add = (key, v) => { if (v >= 0) sb.Append(",\"" + key + "\":" + v.ToString(CultureInfo.InvariantCulture)); };
                add("level", h.Level); add("xp", h.Xp); add("xpNext", h.XpNext);
                add("energy", h.Energy); add("energyMax", h.EnergyMax);
                add("stamina", h.Stamina); add("staminaMax", h.StaminaMax);
                add("health", h.Health); add("healthMax", h.HealthMax);
                if (h.Cash >= 0) sb.Append(",\"cash\":" + N(h.Cash));
                if (h.Banked >= 0) sb.Append(",\"bank\":" + N(h.Banked));
            }
            else if (s.LastLevel > 0) sb.Append(",\"level\":" + s.LastLevel.ToString(CultureInfo.InvariantCulture));
            var pn = bot.Remote.PresetNames;
            var names = pn != null ? pn() : new List<string>();
            sb.Append(",\"presets\":[" + string.Join(",", names.Take(25).Select(n => StatsCard.Q(n.Length > 60 ? n.Substring(0, 60) : n))) + "]");
            if (!string.IsNullOrEmpty(s.PresetInUse)) sb.Append(",\"preset\":" + StatsCard.Q(s.PresetInUse));
            int problems = 0;
            try { var p = Path.Combine(dir, "problems", "active"); if (Directory.Exists(p)) problems = Directory.GetFiles(p, "*.png").Length; } catch (Exception) { }
            sb.Append(",\"problems\":" + problems.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"notify\":" + StatsCard.Q(s.PhoneNotify ?? ""));
            sb.Append(",\"check\":" + StatsCard.Q(bot.CheckWaiting));
            return sb.Append("}}").ToString();
        }
    }
}
