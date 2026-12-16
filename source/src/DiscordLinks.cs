using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace IdleMafiaBot
{

    static partial class License
    {

        internal sealed class SignedLinks
        {
            public string Session = "", Name = "", Id = "", Stats = "", Alerts = "";
            public bool? Member;
            public bool Same(SignedLinks o) { return o != null && o.Session == Session && o.Name == Name && o.Id == Id && o.Stats == Stats && o.Alerts == Alerts && o.Member == Member; }
        }

        static volatile SignedLinks links = new SignedLinks();
        static readonly object linksGate = new object();
        static readonly AutoResetEvent linksWake = new AutoResetEvent(false);
        static Thread linksThread;
        static string linksDir;
        static DateTime linksDue = DateTime.MinValue, linksSoonUntil = DateTime.MinValue;
        static readonly HashSet<string> linksDead = new HashSet<string>();

        internal static TimeSpan LinksSoonEvery = TimeSpan.FromMinutes(2);

        internal static event Action LinksChanged;

        internal static string DiscordId { get { return links.Id; } }

        internal static bool LinksSignedIn { get { return links.Session.Length > 0; } }

        internal static string LinksName { get { var l = links; return l.Session.Length == 0 ? "" : l.Name.Length > 0 ? l.Name : "Discord"; } }

        static string CleanName(string n)
        {
            n = Regex.Replace(n ?? "", @"[\u0000-\u001f<>]", "").Trim();
            return n.Length == 0 ? null : n.Length > 40 ? n.Substring(0, 40) : n;
        }

        internal static void LinksForTest(SignedLinks l) { SetLinks(l ?? new SignedLinks()); }

        internal static bool? DiscordMember { get { return links.Member; } }

        internal static string SignedStatsLink { get { return links.Stats; } }

        internal static string SignedAlertsLink { get { return links.Alerts; } }

        static string LinksFile(string dir) { return Path.Combine(SessionFolder(dir), "discord.txt"); }

        static string SessionTag(string secret) { return Hex(Sha256(Encoding.UTF8.GetBytes("afk-links|" + secret))).Substring(0, 16); }

        static void SetLinks(SignedLinks l)
        {
            var was = links;
            links = l;
            if (was.Same(l)) return;
            var c = LinksChanged;
            if (c != null) try { c(); } catch (Exception) { }
        }

        internal static void LinksStart(string dir)
        {
            lock (linksGate)
            {
                linksDir = dir;
                if (linksThread != null) return;
                try { LinksTick(dir, DateTime.UtcNow, false); } catch (Exception) { }

                ProChanged += () => { if (Pro && LinksSignedIn && links.Alerts.Length == 0) LinksSoon(); };
                linksThread = new Thread(() =>
                {
                    while (true)
                    {
                        try { LinksTick(linksDir, DateTime.UtcNow, true); } catch (Exception) { }

                        linksWake.WaitOne(LinksSignedIn ? 30000 : 5000);
                    }
                }) { IsBackground = true, Name = "discord links" };
                linksThread.Start();
            }
        }

        internal static void LinksTick(string dir, DateTime now, bool online)
        {
            var s = ReadSession(dir);
            if (s == null)
            {
                if (LinksSignedIn) ForgetLinks(dir);
                return;
            }
            string tag = SessionTag(s.Item1);
            if (links.Session != tag)
            {
                var kept = LinksLoad(dir, tag, s.Item2);
                SetLinks(kept ?? new SignedLinks { Session = tag, Name = CleanName(s.Item2) ?? "" });
                lock (linksDead) linksDead.Clear();
                linksDue = now;

                if (kept == null) linksSoonUntil = now.AddMinutes(30);
            }
            if (online && now >= linksDue) LinksAsk(dir, s.Item1, s.Item2, tag, now);
        }

        static SignedLinks LinksLoad(string dir, string tag, string name)
        {
            try
            {
                var l = File.ReadAllLines(LinksFile(dir));
                if (l.Length < 5 || l[0].Trim() != tag) return null;
                return new SignedLinks
                {
                    Session = tag, Name = CleanName(name) ?? "",
                    Id = Regex.IsMatch(l[1].Trim(), @"^\d{15,22}$") ? l[1].Trim() : "",
                    Member = l[2].Trim() == "1" ? true : l[2].Trim() == "0" ? (bool?)false : null,
                    Stats = Discord.IsLink(l[3]) ? l[3].Trim() : "",
                    Alerts = Discord.IsLink(l[4]) ? l[4].Trim() : "",
                };
            }
            catch (Exception) { return null; }
        }

        static void LinksSave(string dir, SignedLinks l)
        {
            try
            {
                Directory.CreateDirectory(SessionFolder(dir));
                File.WriteAllLines(LinksFile(dir), new[] { l.Session, l.Id, l.Member == true ? "1" : l.Member == false ? "0" : "?", l.Stats, l.Alerts });
            }
            catch (Exception) { }
        }

        static void ForgetLinks(string dir)
        {
            try { File.Delete(LinksFile(dir)); } catch (Exception) { }
            lock (linksDead) linksDead.Clear();
            linksDue = DateTime.MinValue;
            SetLinks(new SignedLinks());
        }

        static bool LinksAsk(string dir, string secret, string name, string tag, DateTime now)
        {
            string dead;
            lock (linksDead) dead = string.Join(",", linksDead.Select(k => "\"" + k + "\""));
            int code;
            string body;
            try { body = AskSite("/api/session", "{\"do\":\"links\",\"session\":\"" + secret + "\",\"pc\":\"" + PcHash() + "\"" + (dead.Length > 0 ? ",\"dead\":[" + dead + "]" : "") + "}", out code); }
            catch (Exception) { linksDue = now.AddMinutes(5); return false; }
            if (!Regex.IsMatch(body, "\"ok\"\\s*:\\s*true"))
            {
                string why = Field(body, "why");
                if (why == "signed out" || why == "other pc") { ForgetSession(dir); return true; }
                linksDue = now.AddMinutes(10);
                return false;
            }
            lock (linksDead) linksDead.Clear();
            var m = Regex.Match(body, "\"member\"\\s*:\\s*(true|false|null)");
            string id = Field(body, "id") ?? "", stats = Field(body, "stats") ?? "", alerts = Field(body, "alerts") ?? "";
            var l = new SignedLinks
            {
                Session = tag, Name = CleanName(Field(body, "name")) ?? CleanName(name) ?? "",
                Id = Regex.IsMatch(id, @"^\d{15,22}$") ? id : "",
                Member = m.Success && m.Groups[1].Value == "true" ? true : m.Success && m.Groups[1].Value == "false" ? (bool?)false : null,
                Stats = Discord.IsLink(stats) ? stats : "",
                Alerts = Discord.IsLink(alerts) ? alerts : "",
            };
            if (ReadSession(dir) == null) return true;
            LinksSave(dir, l);
            SetLinks(l);
            bool waiting = l.Member != true || l.Stats.Length == 0 || (Pro && l.Alerts.Length == 0);
            linksDue = now < linksSoonUntil && waiting ? now + LinksSoonEvery : now.AddHours(6);
            return true;
        }

        internal static void LinksSoon()
        {
            var now = DateTime.UtcNow;
            linksSoonUntil = now.AddMinutes(30);
            linksDue = now.AddSeconds(20);
            linksWake.Set();
        }

        internal static void LinksDead(string link)
        {
            link = (link ?? "").Trim();
            if (link.Length == 0) return;
            var l = links;
            string kind = link == l.Stats ? "stats" : link == l.Alerts ? "alerts" : null;
            if (kind == null) return;
            lock (linksDead) { if (!linksDead.Add(kind)) return; }
            var now = DateTime.UtcNow;
            linksSoonUntil = now.AddMinutes(30);
            linksDue = now.AddSeconds(30);
            linksWake.Set();
        }

        internal static void LinksReset()
        {
            links = new SignedLinks();
            lock (linksDead) linksDead.Clear();
            linksDue = linksSoonUntil = DateTime.MinValue;
        }
    }
}
