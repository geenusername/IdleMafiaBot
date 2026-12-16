using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace IdleMafiaBot
{

    sealed class Leaderboard
    {
        public const string Site = "https://afkmacro.com";

        internal static string SiteOverride;
        static readonly TimeSpan Every = TimeSpan.FromHours(1), CardEvery = TimeSpan.FromDays(7);

        readonly Bot bot;
        readonly Settings s;
        readonly Action<string> log;
        readonly Action save;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly object gate = new object();
        Thread thread;
        volatile bool ended;

        readonly Dictionary<string, DateTime> sentAt = new Dictionary<string, DateTime>(), holdUntil = new Dictionary<string, DateTime>();
        DateTime removeAfter = DateTime.MinValue, cardAfter = DateTime.MinValue;
        string cardRefused;
        volatile string boardSays, cardSays;

        public event Action Changed;

        public Leaderboard(Bot bot, Settings settings, Action<string> log, Action save)
        {
            this.bot = bot;
            s = settings;
            this.log = log;
            this.save = save;

            bot.AccountChanged += a => wake.Set();
        }

        public string BoardSays { get { return boardSays ?? (s.Leaderboard ? "On. Your account shows up once its level is read." : ""); } }

        public string CardSays { get { return cardSays ?? (s.RecruitOn ? "Posting your card." : PostedFamily.Length > 0 ? "Taking your card down." : "Not posted."); } }

        public void Begin()
        {
            lock (gate)
            {
                if (thread != null || ended) return;
                thread = new Thread(Loop) { IsBackground = true, Name = "leaderboard", Priority = ThreadPriority.BelowNormal };
                thread.Start();
            }
        }

        public void Wake() { cardAfter = DateTime.MinValue; removeAfter = DateTime.MinValue; lock (holdUntil) holdUntil.Clear(); wake.Set(); }

        public void End() { ended = true; wake.Set(); }

        void Loop()
        {

            wake.WaitOne(60000);
            while (!ended)
            {
                try { Tick(); } catch (Exception e) { log("Leaderboard: " + e.GetType().Name); }
                wake.WaitOne(30000);
            }
        }

        void Say(string text, bool board)
        {
            if ((board ? boardSays : cardSays) == text) return;
            if (board) boardSays = text; else cardSays = text;
            var h = Changed;
            if (h != null) h();
        }

        void Tick()
        {
            var now = DateTime.UtcNow;

            if (s.Leaderboard) SendDue(now);
            else if (s.BoardPosted && now >= removeAfter)
            {
                int code;
                string answer = Post("/api/board", "{\"secret\":" + StatsCard.Q(Secret()) + ",\"remove\":true}", out code);
                if (code == 200)
                {
                    s.BoardPosted = false;
                    save();
                    lock (sentAt) sentAt.Clear();
                    log("Leaderboard: off, your accounts are taken off afkmacro.com");
                    Say("Off. Your accounts were taken off the leaderboard.", true);
                }
                else
                {
                    removeAfter = now.AddMinutes(10);
                    Say("Off, but the leaderboard couldn't be reached to take you off. It tries again in 10 minutes.", true);
                }
            }
            else if (!s.Leaderboard && !s.BoardPosted && boardSays != null && boardSays.StartsWith("On")) Say(null, true);

            SyncCard(now);
        }

        void SendDue(DateTime now)
        {
            string account = (s.Account ?? "").Trim();
            if (!Regex.IsMatch(account, "^[A-Za-z0-9_]{3,20}$") || !Accounts.Plausible(account)) return;
            string key = account.ToLowerInvariant();
            DateTime last, hold;
            lock (sentAt) if (sentAt.TryGetValue(key, out last) && now - last < Every) return;
            lock (holdUntil) if (holdUntil.TryGetValue(key, out hold) && now < hold) return;
            int level;
            string family;
            double income;
            if (!bot.Stats.BoardNumbers(out level, out family, out income) || level <= 0) return;
            var t = bot.AllTime;
            string json = "{\"secret\":" + StatsCard.Q(Secret()) + ",\"account\":" + StatsCard.Q(account) + ",\"level\":" + level
                + ",\"prestige\":" + Math.Max(0, Math.Min(20, s.LastPrestige)) + ",\"family\":" + StatsCard.Q(family ?? "")
                + ",\"wins\":" + Math.Max(0, t.Wins) + (income >= 0 ? ",\"income\":" + Math.Round(income).ToString("0", CultureInfo.InvariantCulture) : "") + "}";
            int code;
            string answer = Post("/api/board", json, out code);
            string error = StatsCard.TopLevel(answer, "error");
            if (code == 200)
            {
                lock (sentAt) sentAt[key] = now;
                if (!s.BoardPosted) { s.BoardPosted = true; save(); }
                log("Leaderboard: " + account + " sent (level " + level + ")");
                Say("On. " + account + " is on the leaderboard, sent at " + DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture) + ".", true);
                return;
            }

            lock (holdUntil) holdUntil[key] = now.AddMinutes(code == 429 ? 20 : code < 0 || code >= 500 ? 10 : 60);
            string why = error == "taken" ? account + " is on the leaderboard from another PC. Ask in our Discord if that isn't you."
                : error == "too many accounts" ? "This PC has 10 accounts on the leaderboard already."
                : error == "level" || error == "prestige" ? "The leaderboard didn't take " + account + "'s level yet. It tries again in an hour."
                : code == 429 ? "The leaderboard asked to slow down. It tries again shortly."
                : code < 0 ? "The leaderboard couldn't be reached. It tries again shortly."
                : "The leaderboard refused it (" + code + "). It tries again in an hour.";
            if (boardSays != why) log("Leaderboard: " + account + " not sent (" + (error ?? code.ToString(CultureInfo.InvariantCulture)) + ")");
            Say(why, true);
        }

        string PostedFamily { get { return (s.RecruitPosted ?? "").Trim(); } }

        string CardText() { return RecruitFamily() + "|" + Math.Max(1, s.RecruitMin) + "|" + (s.RecruitText ?? "").Trim() + "|" + (s.RecruitInvite ?? "").Trim(); }

        string RecruitFamily() { return Regex.Replace((s.RecruitFamily ?? "").Trim(), @"\s+", " "); }

        void SyncCard(DateTime now)
        {
            if (now < cardAfter) return;
            bool want = s.RecruitOn && RecruitFamily().Length >= 2;
            string posted = PostedFamily, content = CardText(), hash = Hash(content);
            int code;
            string answer;

            if (posted.Length > 0 && (!want || !Same(posted, RecruitFamily())))
            {
                answer = Post("/api/families", "{\"secret\":" + StatsCard.Q(Secret()) + ",\"remove\":true,\"family\":" + StatsCard.Q(posted) + "}", out code);
                if (code != 200) { cardAfter = now.AddMinutes(10); Say("Couldn't reach afkmacro.com to take the card down. It tries again in 10 minutes.", false); return; }
                s.RecruitPosted = "";
                s.RecruitSent = "";
                save();
                log("Recruiting card: the card for " + posted + " taken down");
                if (!want) { Say("Not posted.", false); return; }
            }
            if (!want) { if (s.RecruitOn) Say("Type your family's name first.", false); return; }
            if (content == cardRefused) return;

            string sent = s.RecruitSent ?? "";
            int bar = sent.IndexOf('|');
            DateTime at;
            if (bar > 0 && sent.Substring(bar + 1) == hash && DateTime.TryParse(sent.Substring(0, bar), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out at)
                && now - at < CardEvery)
            {
                if (cardSays == null) Say("Posted. It shows on afkmacro.com/idlemafia/families.", false);
                return;
            }
            string json = "{\"secret\":" + StatsCard.Q(Secret()) + ",\"family\":" + StatsCard.Q(RecruitFamily()) + ",\"min\":" + Math.Max(1, Math.Min(5000, s.RecruitMin))
                + ",\"text\":" + StatsCard.Q((s.RecruitText ?? "").Trim()) + ",\"invite\":" + StatsCard.Q((s.RecruitInvite ?? "").Trim()) + "}";
            answer = Post("/api/families", json, out code);
            string error = StatsCard.TopLevel(answer, "error");
            if (code == 200)
            {
                s.RecruitPosted = RecruitFamily();
                s.RecruitSent = now.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) + "|" + hash;
                save();
                log("Recruiting card: the card for " + RecruitFamily() + " posted");

                string kept = StatsCard.TopLevel(answer, "text");
                Say("Posted. It shows on afkmacro.com/idlemafia/families." + (kept != null && kept != (s.RecruitText ?? "").Trim() ? " Links in the text were taken out." : ""), false);
                return;
            }
            string why;
            if (error == "taken") why = "Another PC posted a card for " + RecruitFamily() + " already. Ask in our Discord if that isn't yours.";
            else if (error == "words") why = "The card has words that aren't allowed. Change it and post it again.";
            else if (error == "invite") why = "That isn't a Discord invite. Use one like discord.gg/abc123, or leave it empty.";
            else if (error == "family") why = "That family name can't be used.";
            else if (error == "too many cards") why = "This PC has 3 family cards up already.";
            else why = null;
            if (why != null) { cardRefused = content; log("Recruiting card: refused (" + error + ")"); Say(why, false); return; }
            cardAfter = now.AddMinutes(code == 429 ? 60 : 10);
            Say(code < 0 ? "Couldn't reach afkmacro.com. It tries again in 10 minutes." : "Not posted yet (" + code + "). It tries again later.", false);
        }

        static bool Same(string a, string b) { return string.Equals(Regex.Replace(a ?? "", @"[^\p{L}\p{N}]", ""), Regex.Replace(b ?? "", @"[^\p{L}\p{N}]", ""), StringComparison.OrdinalIgnoreCase); }

        static string Hash(string text)
        {
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(text)).Take(8).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
        }

        string Secret()
        {
            string k = (s.BoardSecret ?? "").Trim();
            if (Regex.IsMatch(k, "^[0-9a-f]{64}$")) return k;
            var b = new byte[32];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            s.BoardSecret = string.Concat(b.Select(x => x.ToString("x2", CultureInfo.InvariantCulture)));
            save();
            return s.BoardSecret;
        }

        static string Post(string path, string json, out int code)
        {
            code = -1;
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                var req = (HttpWebRequest)WebRequest.Create((SiteOverride ?? Site) + path);
                req.Method = "POST";
                req.AllowAutoRedirect = false;
                req.ContentType = "application/json";
                req.UserAgent = "IdleMafiaBot/" + Program.Version;
                req.Timeout = 20000;
                req.ReadWriteTimeout = 20000;
                var data = Encoding.UTF8.GetBytes(json);
                req.ContentLength = data.Length;
                using (var st = req.GetRequestStream()) st.Write(data, 0, data.Length);
                HttpWebResponse resp;
                try { resp = (HttpWebResponse)req.GetResponse(); }
                catch (WebException e) { resp = e.Response as HttpWebResponse; if (resp == null) return ""; }
                using (resp) { code = (int)resp.StatusCode; return Read(resp, 65536); }
            }
            catch (Exception) { code = -1; return ""; }
        }

        static string Read(HttpWebResponse r, int max)
        {
            using (var st = r.GetResponseStream())
            using (var ms = new MemoryStream())
            {
                var buf = new byte[8192];
                int n;
                while (ms.Length < max && (n = st.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        static string[] supporters;
        static DateTime supportersAt = DateTime.MinValue;
        static readonly object supportersGate = new object();

        public static void Supporters(Action<string[]> done)
        {
            lock (supportersGate)
                if (supporters != null && DateTime.UtcNow - supportersAt < TimeSpan.FromHours(1)) { var have = supporters; ThreadPool.QueueUserWorkItem(_ => done(have)); return; }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string[] names = null;
                try
                {
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                    var req = (HttpWebRequest)WebRequest.Create((SiteOverride ?? Site) + "/api/supporters");
                    req.UserAgent = "IdleMafiaBot/" + Program.Version;
                    req.AllowAutoRedirect = false;
                    req.Timeout = 15000;
                    req.ReadWriteTimeout = 15000;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                        if ((int)resp.StatusCode == 200) names = Names(Read(resp, 262144));
                }
                catch (Exception) { }
                if (names != null) lock (supportersGate) { supporters = names; supportersAt = DateTime.UtcNow; }
                done(names);
            });
        }

        internal static string[] Names(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            var m = Regex.Match(json, "\"names\"\\s*:\\s*\\[");
            if (!m.Success) return null;
            var list = new List<string>();
            int i = m.Index + m.Length;
            while (i < json.Length && list.Count < 500)
            {
                while (i < json.Length && (char.IsWhiteSpace(json[i]) || json[i] == ',')) i++;
                if (i >= json.Length || json[i] == ']') break;
                if (json[i] != '"') return null;
                var sb = new StringBuilder();
                for (i++; i < json.Length && json[i] != '"'; i++)
                {
                    char c = json[i];
                    if (c == '\\' && i + 1 < json.Length)
                    {
                        char e = json[++i];
                        int u;
                        if (e == 'u' && i + 4 < json.Length && int.TryParse(json.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out u)) { c = (char)u; i += 4; }
                        else c = e;
                    }
                    if (!char.IsControl(c)) sb.Append(c);
                }
                i++;
                string name = sb.ToString().Trim();
                if (name.Length > 40) name = name.Substring(0, 40);
                if (name.Length > 0) list.Add(name);
            }
            return list.ToArray();
        }
    }
}
