using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace IdleMafiaBot
{

    public static class CrashReports
    {
        public const int PerDay = 5;

        static Func<bool> on = () => false;
        static Func<Settings> settings = () => null;
        static Action<string> log = s => { };
        static string dir;
        static Thread thread;
        static readonly object gate = new object();
        static readonly AutoResetEvent wake = new AutoResetEvent(false);

        public static string UrlOverride;

        internal static void Init(string problemsDir, Func<Settings> now, Action<string> logTo)
        {
            try
            {
                dir = problemsDir;
                settings = now ?? (() => null);
                on = () => { var s = settings(); return s != null && s.ShareShots; };
                log = logTo ?? (s => { });
                lock (gate)
                {
                    if (thread != null) return;
                    thread = new Thread(Work) { IsBackground = true, Name = "crash reports", Priority = ThreadPriority.BelowNormal };
                    thread.Start();
                }
            }
            catch (Exception) { }
        }

        public static void Record(Exception e, string where, bool dying)
        {
            try
            {
                if (e == null || string.IsNullOrEmpty(dir) || !on()) return;
                string trace = CleanTrace(e.ToString());
                string sig = Signature(e);
                if (SentToday(sig)) return;
                string info = Info(e, where);
                string extra = ShareShots.Extra(ShareShots.RecentLines(), trace, settings());
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "crash-" + sig + ".pending"), Convert.ToBase64String(Encoding.UTF8.GetBytes(info)) + "\n" + extra, Encoding.UTF8);
                if (!dying) wake.Set();
            }
            catch (Exception) { }
        }

        internal static string Signature(Exception e)
        {
            var sb = new StringBuilder();
            for (var x = e; x != null; x = x.InnerException)
            {
                sb.Append(x.GetType().FullName).Append('|');
                foreach (var l in (x.StackTrace ?? "").Split('\n').Take(4)) sb.Append(Regex.Replace(l, @"\s+in\s+.*$", "").Trim()).Append('|');
            }
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())).Take(8).Select(b => b.ToString("x2")));
        }

        static string Info(Exception e, string where)
        {
            var inner = e;
            while (inner.InnerException != null) inner = inner.InnerException;
            string at = "";
            var m = Regex.Match(inner.StackTrace ?? "", @"at\s+([\w.`<>+]+)");
            if (m.Success) at = m.Groups[1].Value;
            string reason = Regex.Replace(inner.GetType().Name + (at.Length > 0 ? " in " + at : ""), "[^A-Za-z0-9 ._<>`+]", "");
            if (reason.Length > 120) reason = reason.Substring(0, 120);
            string task = "";
            try { task = Regex.Replace(ShareShots.TaskNow() ?? "", "[^A-Za-z ]", ""); } catch (Exception) { }
            if (task.Length > 30) task = task.Substring(0, 30);
            return "{\"v\":\"" + Program.Version + "\",\"os\":\"" + ShareShots.Platform() + "\",\"kind\":\"crash\",\"where\":\"" + Regex.Replace(where ?? "", "[^a-z]", "")
                + "\",\"reason\":\"" + reason + "\",\"task\":\"" + task + "\"}";
        }

        static readonly HashSet<string> ErrorWords = new HashSet<string>(("object reference not set to an instance of index was outside the bounds array value cannot be "
            + "null parameter name input string correct format sequence contains no elements matching element specified argument out range must non "
            + "negative less than size collection given key present in dictionary operation is valid due current state thread being aborted access "
            + "denied path could find file part memory insufficient execute program attempt divide by zero arithmetic overflow resulted cast from "
            + "unable type disposed safe handle has been closed timed out remote server returned error connection underlying generic gdi occurred "
            + "bitmap invalid exception unknown method method's implemented enumeration modified may collection was after enumerator instantiated "
            + "destination short enough capacity specified does exist directory network other process used another because it is the a an and or "
            + "with for on at this that too many requests stream read write seek support supported calling thread can't cannot access since "
            + "different owns ui dispatcher processing suspended application domain unloaded task canceled failed graphics render rendering "
            + "external component thrown com hresult win32 handle desktop composition disabled stack empty queue nullable required").Split(' '));

        static bool ErrorWord(string w)
        {
            if (ShareShots.Allowed(w)) return true;
            foreach (var part in Regex.Split(w.ToLowerInvariant(), "[^a-z]+"))
                if (part.Length >= 1 && !ErrorWords.Contains(part)) return false;
            return true;
        }

        public static string CleanTrace(string text)
        {
            var lines = new List<string>();
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                string l = raw.TrimEnd();
                if (l.Trim().Length == 0) continue;

                var f = Regex.Match(l, @"^\s*at\s+(.+?)(?:\s+\[0x[0-9a-fA-F]+\])?(?:\s+in\s+.*?:(?:line\s+)?(\d+))?\s*$");
                if (f.Success)
                {
                    string code = Regex.Replace(f.Groups[1].Value, @"[^\w.`<>\[\],()+&* ]", "");
                    if (code.Length > 200) code = code.Substring(0, 200);
                    lines.Add("   at " + code + (f.Groups[2].Success && f.Groups[2].Value != "0" ? " line " + f.Groups[2].Value : ""));
                    continue;
                }
                if (l.Trim().StartsWith("---"))
                {
                    lines.Add(Regex.IsMatch(l, @"^\s*--- End of inner exception stack trace ---\s*$") ? "--- End of inner exception stack trace ---" : "---");
                    continue;
                }

                var pieces = Regex.Split(l, @"\s*--->\s*");
                lines.Add(string.Join(" ---> ", pieces.Select(p =>
                {

                    var h = Regex.Match(p.Trim(), @"^((?:[A-Za-z_][\w`]*\.)*[\w`]*(?:Exception|Error|Failure)):?\s*(.*)$");
                    bool type = h.Success && (h.Groups[1].Value.Contains(".") || h.Groups[1].Value.EndsWith("Exception"));
                    return type ? h.Groups[1].Value + (h.Groups[2].Value.Length > 0 ? ": " + ShareShots.Filter(h.Groups[2].Value, ErrorWord, 400) : "")
                                     : ShareShots.Filter(p.Trim(), ErrorWord, 400);
                })));
                if (lines.Count >= 150) break;
            }
            string all = string.Join("\n", lines);
            return all.Length > 15000 ? all.Substring(0, 15000) : all;
        }

        static List<string[]> Sent()
        {
            var list = new List<string[]>();
            try
            {
                string f = Path.Combine(dir, "crashes.txt");
                if (File.Exists(f))
                    foreach (var l in File.ReadAllLines(f)) { var p = l.Split(' '); if (p.Length == 2) list.Add(p); }
            }
            catch (Exception) { }
            return list;
        }

        static string Today { get { return DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture); } }

        static bool SentToday(string sig)
        {
            var sent = Sent();
            string today = Today;
            return sent.Any(p => p[0] == today && p[1] == sig) || sent.Count(p => p[0] == today) >= PerDay;
        }

        static void Remember(string sig)
        {
            try
            {
                string cut = DateTime.UtcNow.AddDays(-30).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                var keep = Sent().Where(p => string.CompareOrdinal(p[0], cut) >= 0).Select(p => p[0] + " " + p[1]).ToList();
                keep.Add(Today + " " + sig);
                File.WriteAllLines(Path.Combine(dir, "crashes.txt"), keep.Skip(Math.Max(0, keep.Count - 300)));
            }
            catch (Exception) { }
        }

        static void Work()
        {

            wake.WaitOne(60000);
            while (true)
            {
                try { Thread.Sleep(5000); SendPending(); }
                catch (Exception) { }
                wake.WaitOne(30 * 60000);
            }
        }

        static void SendPending()
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            foreach (var file in Directory.GetFiles(dir, "crash-*.pending").OrderBy(File.GetLastWriteTimeUtc).Take(PerDay))
            {
                string sig = Path.GetFileNameWithoutExtension(file).Substring(6);

                if (!on() || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(7)) { TryDelete(file); continue; }
                if (Sent().Any(p => p[0] == Today && p[1] == sig)) { TryDelete(file); continue; }
                string text = File.ReadAllText(file, Encoding.UTF8);
                int nl = text.IndexOf('\n');
                if (nl < 0) { TryDelete(file); continue; }
                bool retry;
                string why = Post(text.Substring(0, nl).Trim(), text.Substring(nl + 1), out retry);
                if (why != null && retry) { log("Crash report: not sent yet - " + why); return; }
                TryDelete(file);
                Remember(sig);
                log(why == null ? "Crash report: sent (names, paths and links left out)" : "Crash report: not sent - " + why);
            }
        }

        internal static void SendPendingNow() { SendPending(); }

        static void TryDelete(string f) { try { File.Delete(f); } catch (Exception) { } }

        static string Post(string info64, string extra, out bool retry)
        {
            retry = false;
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                var req = (HttpWebRequest)WebRequest.Create(UrlOverride ?? ShareShots.Url);
                req.Method = "POST";
                req.UserAgent = "IdleMafiaBot/" + Program.Version;
                req.ContentType = "application/x-imb-crash";
                req.Timeout = 30000;
                req.ReadWriteTimeout = 30000;
                req.AllowAutoRedirect = false;
                req.Headers["X-Shot"] = info64;
                var body = Encoding.UTF8.GetBytes(extra ?? "{}");
                req.ContentLength = body.Length;
                using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                using (var resp = (HttpWebResponse)req.GetResponse()) return (int)resp.StatusCode / 100 == 2 ? null : "the site answered " + (int)resp.StatusCode;
            }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                if (r != null) { int code = (int)r.StatusCode; r.Close(); retry = code >= 500; return code == 429 ? "enough for today" : "the site answered " + code; }
                retry = true;
                return "no connection";
            }
        }
    }
}
