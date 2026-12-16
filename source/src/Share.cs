using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace IdleMafiaBot
{

    public static class ShareShots
    {
        public const string Url = "https://afkmacro.com/api/shot";
        public const int PerDay = 50;

        public static Func<bool> On = () => false;

        public static Func<string> TaskNow = () => null;
        public static Action<string> Log = s => { };

        public static string Dir;

        public static string UrlOverride;

        sealed class Item { public string Reason, File, Task; public bool First; public string[] Log; }
        static readonly Queue<Item> queue = new Queue<Item>();
        static readonly object gate = new object();
        static Thread thread;
        static HashSet<string> vocab;

        public static void Offer(string reason, string file, bool firstSeen)
        {
            try
            {
                if (!On() || string.IsNullOrEmpty(file) || string.IsNullOrEmpty(Dir)) return;
                lock (gate)
                {
                    if (queue.Count >= 20) return;
                    queue.Enqueue(new Item { Reason = reason ?? "", File = file, First = firstSeen, Task = TaskNow(), Log = Recent() });
                    if (thread == null)
                    {
                        thread = new Thread(Work) { IsBackground = true, Name = "share", Priority = ThreadPriority.BelowNormal };
                        thread.Start();
                    }
                    Monitor.Pulse(gate);
                }
            }
            catch (Exception) { }
        }

        static void Work()
        {
            while (true)
            {
                Item it;
                lock (gate)
                {
                    while (queue.Count == 0) Monitor.Wait(gate);
                    it = queue.Dequeue();
                }
                try { Thread.Sleep(5000); if (On()) One(it); }
                catch (Exception e) { Log("Shared pictures: not sent (" + e.GetType().Name + ")"); }
            }
        }

        static List<string[]> Sent()
        {
            var list = new List<string[]>();
            try
            {
                string f = Path.Combine(Dir, "shared.txt");
                if (File.Exists(f))
                    foreach (var l in File.ReadAllLines(f))
                    {
                        var p = l.Split(' ');
                        if (p.Length == 4) list.Add(p);
                    }
            }
            catch (Exception) { }
            return list;
        }

        static void Remember(string kind, string size, string hash)
        {
            try
            {
                var keep = Sent().Where(p => Recent(p[0], 60))
                    .Select(p => string.Join(" ", p)).ToList();
                keep.Add(DateTime.UtcNow.ToString("yyyy-MM-dd") + " " + kind + " " + size + " " + hash);
                File.WriteAllLines(Path.Combine(Dir, "shared.txt"), keep.Skip(Math.Max(0, keep.Count - 1000)));
            }
            catch (Exception) { }
        }

        static bool Recent(string day, int days)
        {
            DateTime d;
            return DateTime.TryParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out d)
                && d > DateTime.UtcNow.Date.AddDays(-days);
        }

        static void One(Item it)
        {
            if (!File.Exists(it.File)) return;
            string kind = Regex.Replace(it.Reason.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
            if (kind.Length == 0) kind = "problem";
            if (kind.Length > 60) kind = kind.Substring(0, 60);
            string today = DateTime.UtcNow.ToString("yyyy-MM-dd");
            var sent = Sent();
            if (sent.Count(p => p[0] == today) >= PerDay) return;
            using (var raw = Load(it.File))
            {
                if (raw == null) return;
                string size = raw.Width + "x" + raw.Height;

                if (sent.Any(p => p[1] == kind && p[2] == size && p[0] == today)) return;
                string hash = Look(raw);
                if (sent.Any(p => p[3] == hash)) return;
                byte[] jpg;
                int hidden;
                using (var clean = Clean(raw, out hidden))
                {
                    if (clean == null) { Remember(kind, size, hash); return; }
                    jpg = Jpg(clean);
                }
                if (jpg == null) return;
                string info = Info(it, raw.Width, raw.Height, hidden);
                string why = Post(jpg, info, Extra(it.Log));
                Remember(kind, size, hash);
                Log(why == null ? "Shared pictures: sent the \"" + it.Reason + "\" picture (" + hidden + " words blacked out)" : "Shared pictures: not sent - " + why);
            }
        }

        public static string SendNow(string file, string reason)
        {
            using (var raw = Load(file))
            {
                int hidden;
                using (var clean = Clean(raw, out hidden))
                    return clean == null ? "unread" : Post(Jpg(clean), Info(reason, "test", false, raw.Width, raw.Height, hidden), Extra(Recent()));
            }
        }

        static Bitmap Load(string file)
        {
            try
            {
                using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var b = new Bitmap(fs))
                {
                    var copy = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(copy)) g.DrawImage(b, 0, 0, b.Width, b.Height);
                    return copy;
                }
            }
            catch (Exception) { return null; }
        }

        static string Look(Bitmap b)
        {
            using (var s = new Bitmap(16, 16, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(s)) g.DrawImage(b, 0, 0, 16, 16);
                var v = new int[256];
                for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) { var c = s.GetPixel(x, y); v[y * 16 + x] = c.R + c.G + c.B; }
                double mean = v.Average();
                var sb = new StringBuilder();
                for (int i = 0; i < 256; i += 4)
                    sb.Append(((v[i] > mean ? 8 : 0) | (v[i + 1] > mean ? 4 : 0) | (v[i + 2] > mean ? 2 : 0) | (v[i + 3] > mean ? 1 : 0)).ToString("x"));
                return sb.ToString();
            }
        }

        public static bool Allowed(string word)
        {
            string w = (word ?? "").Trim();
            if (w.Length == 0) return true;
            if (Regex.IsMatch(w, @"^[\d$.,:%+\-/xX~()\[\]#*]*\d[\d$.,:%+\-/xXkKmMbBtTsShHdD()\[\]~]*$")) return true;
            if (!Regex.IsMatch(w, "[A-Za-z]")) return w.Length <= 3;

            if (w.IndexOf('_') >= 0 || Regex.IsMatch(w, "[A-Za-z][0-9]|[0-9][A-Za-z]{2,}")) return false;
            var v = Vocab();
            foreach (var part in Regex.Split(w.ToLowerInvariant(), "[^a-z]+"))
                if (part.Length >= 2 && !v.Contains(part)) return false;

            return true;
        }

        static HashSet<string> Vocab()
        {
            var v = vocab;
            if (v != null) return v;
            v = new HashSet<string>(ShareWords.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            return vocab = v;
        }

        public static List<string> Seen;

        public static Bitmap Clean(Bitmap b, out int hidden)
        {
            hidden = 0;
            var boxes = new List<Rectangle>();
            var read = new List<KeyValuePair<Rectangle, bool>>();
            var good = new List<Rectangle>();
            int words = 0;
            using (var f = new Frame(new Bitmap(b)))
            {

                int tile = 1200, over = Math.Max(260, Math.Min(f.Width, f.Height) / 4);
                for (int y = 0; y < f.Height; y += tile - over)
                {
                    for (int x = 0; x < f.Width; x += tile - over)
                    {
                        var area = new Rectangle(x, y, Math.Min(tile, f.Width - x), Math.Min(tile, f.Height - y));
                        if (area.Width >= 20 && area.Height >= 20)
                            foreach (var prep in new[] { Prep.None, Prep.WhiteText, Prep.DarkText })
                                foreach (var w in Ocr.ReadWords(f, area, 2, prep))
                                {
                                    words++;
                                    var r = w.Box;
                                    bool cut = (area.X > 0 && r.Left <= area.Left + 4) || (area.Right < f.Width && r.Right >= area.Right - 4)
                                        || (area.Y > 0 && r.Top <= area.Top + 4) || (area.Bottom < f.Height && r.Bottom >= area.Bottom - 4);
                                    bool ok = Allowed(w.Text);
                                    if (ok && !cut) good.Add(r);
                                    if (!ok) read.Add(new KeyValuePair<Rectangle, bool>(r, cut));
                                    if (Seen != null) Seen.Add((ok ? "+ " : "- ") + w.Text);
                                }
                        if (x + tile >= f.Width) break;
                    }
                    if (y + tile >= f.Height) break;
                }
            }

            foreach (var kv in read)
            {
                var r = kv.Key;
                if (kv.Value && good.Any(g => { var i = Rectangle.Intersect(g, r); return i.Width * i.Height * 10 >= r.Width * r.Height * 8; })) continue;
                boxes.Add(r);
            }
            if (words == 0) return null;
            var copy = new Bitmap(b);
            foreach (var r0 in boxes)
            {

                int m = Math.Max(3, r0.Height / 3);
                var r = Rectangle.Intersect(new Rectangle(r0.X - m, r0.Y - m, r0.Width + 2 * m, r0.Height + 2 * m), new Rectangle(0, 0, copy.Width, copy.Height));
                if (r.Width < 1 || r.Height < 1) continue;
                Fill(copy, r);
                hidden++;
            }
            return copy;
        }

        static void Fill(Bitmap b, Rectangle r)
        {

            var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[r.Width * 4];
                for (int i = 0; i < row.Length; i += 4) { row[i] = 40; row[i + 1] = 36; row[i + 2] = 34; row[i + 3] = 255; }
                for (int y = r.Y; y < r.Bottom; y++) Marshal.Copy(row, 0, data.Scan0 + y * data.Stride + r.X * 4, row.Length);
            }
            finally { b.UnlockBits(data); }
        }

        static byte[] Jpg(Bitmap b)
        {
            var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
            foreach (var q in new[] { 85L, 70L, 55L })
                using (var ps = new EncoderParameters(1))
                using (var ms = new MemoryStream())
                {
                    ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, q);
                    b.Save(ms, codec, ps);
                    if (ms.Length <= 1900000) return ms.ToArray();
                }
            return null;
        }

        static readonly Queue<string> recent = new Queue<string>();

        internal static Func<Settings> SettingsNow = () => null;

        public static Func<string> SystemNow = () => "";

        public static void Note(string line)
        {
            lock (recent)
            {
                recent.Enqueue(line);
                while (recent.Count > 60) recent.Dequeue();
            }
        }

        static string[] Recent() { lock (recent) return recent.ToArray(); }

        internal static string[] RecentLines() { return Recent(); }

        public static string Filter(string line) { return Filter(line, null, 300); }

        public static string Filter(string line, Func<string, bool> alsoKept, int max)
        {
            if (string.IsNullOrEmpty(line)) return "";
            string s = Regex.Replace(line, @"https?://\S+", "<link>");

            s = Regex.Replace(s, @"[A-Za-z]:[\\/]\S*|(?<![\w$])(?:%\w+%|~)?[\\/]?(?=[\w.\-\\/%]*[A-Za-z])[\w.\-%]+(?:[\\/][\w.\-]+)*[\\][\w.\-\\]*", "<path>");
            var sb = new StringBuilder();
            foreach (Match m in Regex.Matches(s, @"\S+|\s+"))
            {
                string tok = m.Value;
                if (char.IsWhiteSpace(tok[0]) || tok == "<link>" || tok == "<path>") { sb.Append(tok); continue; }
                var core = Regex.Match(tok, @"^([^A-Za-z0-9$]*)(.*?)([^A-Za-z0-9%)$]*)$");
                string word = core.Groups[2].Value;
                sb.Append(core.Groups[1].Value).Append(Allowed(word) || (alsoKept != null && alsoKept(word)) ? word : "?").Append(core.Groups[3].Value);
            }
            string r = sb.ToString();
            return r.Length > max ? r.Substring(0, max) : r;
        }

        static readonly string[] Private = { "Account", "NeverAttack", "AttackFirst", "NeverDefend", "OnlyHelp", "RobloxUsers", "DiscordUserId",
            "DiscordLink", "StatsLink", "PhoneKey", "StatsMessage", "RemoteMessage", "AutoRollMine",
            "BoardSecret", "RecruitFamily", "RecruitText", "RecruitInvite", "RecruitPosted", "RecruitSent" };

        internal static string SettingsText(Settings s)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            foreach (var f in typeof(Settings).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (Array.IndexOf(Private, f.Name) >= 0 || Array.IndexOf(Settings.LinkFields, f.Name) >= 0) continue;
                if (Regex.IsMatch(f.Name, "Link|Key|Message|User|Name|Token|Secret")) continue;
                var t = f.FieldType;
                object v;
                try { v = f.GetValue(s); } catch (Exception) { continue; }
                string val;
                if (t == typeof(bool) || t == typeof(int) || t == typeof(long) || t == typeof(double) || t.IsEnum)
                    val = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
                else if (t == typeof(string))
                {
                    string x = (string)v ?? "";

                    bool ok = x.Length <= 400 && x.IndexOfAny(new[] { '\\', '@' }) < 0 && x.IndexOf("http", StringComparison.OrdinalIgnoreCase) < 0
                        && Regex.Split(x, @"[;,=|/\s]+").All(w => w.Length == 0 || Regex.IsMatch(w, @"^[\d:\-T.Z+]+$") || Allowed(w));
                    val = ok ? x : "(left out)";
                }
                else continue;
                sb.Append(f.Name).Append('=').Append(val).Append('\n');
            }
            return sb.ToString();
        }

        static string Json(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c < 32) sb.Append(' ');
                else if (c > 126) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        public static string Extra(string[] log) { return Extra(log, null, null); }

        internal static string Extra(string[] log, string crash, Settings settings)
        {
            string lines = string.Join("\n", (log ?? new string[0]).Select(Filter));
            string set = "", sys = "";
            try { set = SettingsText(settings ?? SettingsNow()); } catch (Exception) { }
            try { sys = string.Join("\n", (SystemNow() ?? "").Split('\n').Select(Filter)); } catch (Exception) { }
            return "{\"log\":" + Json(lines) + ",\"settings\":" + Json(set) + ",\"system\":" + Json(sys) + (crash != null ? ",\"crash\":" + Json(crash) : "") + "}";
        }

        internal static string Platform()
        {
#if ANDROID
            return "android";
#elif MAC
            return "mac";
#elif LINUX
            return "linux";
#else
            return "windows";
#endif
        }

        public static string Info(string reason, string task, bool first, int w, int h, int hidden)
        {
            string r = string.Join(" ", (reason ?? "").Split(' ').Select(x => Allowed(x) ? x : "?"));
            if (r.Length > 120) r = r.Substring(0, 120);
            string t = Regex.Replace(task ?? "", "[^A-Za-z ]", "");
            if (t.Length > 30) t = t.Substring(0, 30);
            return "{\"v\":\"" + Esc(Program.Version) + "\",\"os\":\"" + Platform() + "\",\"w\":" + w + ",\"h\":" + h
                + ",\"reason\":\"" + Esc(r) + "\",\"task\":\"" + Esc(t) + "\",\"first\":" + (first ? "true" : "false")
                + ",\"hidden\":" + hidden + ",\"ocr\":\"" + Esc(Regex.Replace(Ocr.Language ?? "", "[^A-Za-z ()]", "")) + "\"}";
        }

        static string Info(Item it, int w, int h, int hidden) { return Info(it.Reason, it.Task, it.First, w, h, hidden); }

        static string Esc(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "")
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 32 || c > 126) sb.Append(' ');
                else sb.Append(c);
            }
            return sb.ToString();
        }

        static string Post(byte[] jpg, string info, string extra)
        {
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                var req = (HttpWebRequest)WebRequest.Create(UrlOverride ?? Url);
                req.Method = "POST";
                req.UserAgent = "IdleMafiaBot/" + Program.Version;
                req.ContentType = "application/x-imb-shot";
                req.Timeout = 30000;
                req.ReadWriteTimeout = 30000;
                req.AllowAutoRedirect = false;
                req.Headers["X-Shot"] = Convert.ToBase64String(Encoding.ASCII.GetBytes(info));

                var text = Encoding.UTF8.GetBytes(extra ?? "{}");
                var body = new MemoryStream();
                body.Write(Encoding.ASCII.GetBytes("IMB1"), 0, 4);
                body.Write(BitConverter.GetBytes(text.Length), 0, 4);
                body.Write(text, 0, text.Length);
                body.Write(jpg, 0, jpg.Length);
                var all = body.ToArray();
                req.ContentLength = all.Length;
                using (var s = req.GetRequestStream()) s.Write(all, 0, all.Length);
                using (var resp = (HttpWebResponse)req.GetResponse()) return (int)resp.StatusCode / 100 == 2 ? null : "the site answered " + (int)resp.StatusCode;
            }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                if (r != null) { int code = (int)r.StatusCode; r.Close(); return code == 429 ? "enough for today" : "the site answered " + code; }
                return "no connection";
            }
        }
    }
}
