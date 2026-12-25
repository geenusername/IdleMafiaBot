using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
#if !LINUX
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
#endif

namespace IdleMafiaBot
{

    static partial class License
    {
        internal const string Site = "https://afkmacro.com";

        internal const string KofiWhale = "https://ko-fi.com/jonesdev/tiers";
        internal const string NewKeyPage = "afkmacro.com/keys";
        const int OfflineDays = 3;

        internal const string PublicKey = "<RSAKeyValue><Modulus>upS1zX3QjuIt0GmFtxayOSO+chZrzOPWQEAiJ93YXgrks28hYKzUNRFpC/sv4eYeJkoeu43AAzLSNWKN3Fg6JdNEP62HQ667Ns1GMTNjebJt5+hSdQCEKJcuYIXsxLA7IuuKWeykC7P7zEHsl3EfUBfC0kv4oNQgrmb6X+U7lL+KoCFt716UQwp4dYmv2r3iZbMN0WQpT08nV9HrYECmFTWBqGV47d2Lp8h7AzfP0ZlcqVCx4oMV+YGbWY+XqcXAhn4thXq/BgC6y2QAuPrdHHy9eIPbHAhGcCSiNYe1m9Y6AEMKiTAJ90Y4+FwCOjtRITWlRLCvdrFEH5NYKIi1d15uBEdodjR60r7X9Q4VDrBMFN5THa8Uq7yzQvlB3KaCbAf4T3fJ3e8FxZUKW3fxfj/B1XVzW7Or7Wb9mg0yWEy6RvwOyKMnPjOcBq0TZBwaUX1dZN0XlkqGV1DYQqBTdfuBwqJgqUq9lFkdlpSVQELurCDaA0Jc2rVt3oSfxVK9</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

        internal static readonly Regex KeyRx = new Regex(@"^AFK-[2-9A-HJ-NP-Z]{5}(-[2-9A-HJ-NP-Z]{5}){3}$");

        internal enum Outcome { Ok, Refused, Offline }

        internal sealed class Paid
        {
            public string Product, Name, Exe, Folder;
        }

        internal static readonly Paid Whale = new Paid { Product = "whale", Name = "Whale Hunter", Exe = "Whale Hunter.exe", Folder = "Whale Hunter" };

        internal static readonly Paid ProPlan = new Paid { Product = "pro", Name = "Pro", Exe = null, Folder = "Pro" };

        internal const string KofiPro = "https://ko-fi.com/jonesdev/tiers";

        internal static string PcHash()
        {
            string id = null;
            try
            {
                using (var k = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64)
                                   .OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
                    if (k != null) id = k.GetValue("MachineGuid") as string;
            }
            catch (Exception) { }
            if (string.IsNullOrEmpty(id)) id = Environment.MachineName + "|" + Environment.UserName;
            return Hex(Sha256(Encoding.UTF8.GetBytes("afk-pc|" + id.Trim().ToLowerInvariant())));
        }

        static byte[] Sha256(byte[] b) { using (var h = SHA256.Create()) return h.ComputeHash(b); }
        static string Hex(byte[] b) { return string.Concat(b.Select(x => x.ToString("x2", CultureInfo.InvariantCulture))); }

        internal static string CleanKey(string k) { return (k ?? "").Trim().ToUpperInvariant().Replace(" ", ""); }

        internal static string Why(string why)
        {
            switch (why)
            {
                case "unknown": return "That key doesn't exist. Check it, or get a new one at " + NewKeyPage + ".";
                case "revoked": return "That key was replaced by a newer one. Check your email for the new key.";
                case "other pc": return "That key is used on another PC. Get a new key for this PC at " + NewKeyPage + ".";
                case "other product": return "That key is for another macro.";
                case "expired": return "Your membership ran out. Renew it on Ko-fi and start again.";
                case "bad": return "That isn't a key. A key looks like AFK-XXXXX-XXXXX-XXXXX-XXXXX.";
                default: return "The key server said no (" + why + ").";
            }
        }

        internal static Outcome Check(Paid p, string key, string folder, out string message)
        {
            string why;
            return Check(p, p.Product, key, folder, out message, out why);
        }

        static Outcome Check(Paid p, string product, string key, string folder, out string message, out string why)
        {
            message = null; why = null;
            key = CleanKey(key);
            if (!KeyRx.IsMatch(key)) { message = Why("bad"); why = "bad"; return Outcome.Refused; }
            string pc = PcHash(), nonce = Nonce();
            int code;
            string body;
            WebHeaderCollection head;
            try
            {
                var o = PostOverride;
                if (o != null) { body = o("/api/key", Json(key, product, pc, nonce)); code = body == null ? 0 : 200; if (body == null) throw new Exception("offline"); }
                else body = Encoding.UTF8.GetString(Post("/api/key", Json(key, product, pc, nonce), out code, out head));
            }
            catch (Exception e) { message = Unreached(e); return Outcome.Offline; }
            if (Regex.IsMatch(body, "\"ok\"\\s*:\\s*true"))
            {
                string time = Field(body, "time"), sig = Field(body, "sig");
                if (time != null && sig != null && Verify(product, pc, nonce, time, sig))
                {
                    Keep(folder, key, nonce, time, sig, product);
                    return Outcome.Ok;
                }
                message = "The key server's answer wasn't signed right. Nothing was unlocked.";
                return Outcome.Refused;
            }
            why = Field(body, "why");
            if (why == null) { message = "afkmacro.com answered " + code + "."; return code >= 500 ? Outcome.Offline : Outcome.Refused; }
            message = Why(why);
            return Outcome.Refused;
        }

        internal static bool KeptYes(Paid p, string folder, string key)
        {
            try
            {
                var lines = File.ReadAllLines(Path.Combine(folder, "key-check.txt"));
                if (lines.Length < 4 || CleanKey(lines[0]) != CleanKey(key)) return false;
                string product = lines.Length >= 5 && lines[4].Trim().Length > 0 ? lines[4].Trim() : p.Product;
                if (product != p.Product && !(p == ProPlan && product == Whale.Product)) return false;
                long ms;
                if (!long.TryParse(lines[2], NumberStyles.None, CultureInfo.InvariantCulture, out ms)) return false;
                var at = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms);
                if (DateTime.UtcNow - at > TimeSpan.FromDays(OfflineDays) || at > DateTime.UtcNow.AddHours(1)) return false;
                return Verify(product, PcHash(), lines[1], lines[2], lines[3]);
            }
            catch (Exception) { return false; }
        }

        static void Keep(string folder, string key, string nonce, string time, string sig, string product)
        {
            try { Directory.CreateDirectory(folder); File.WriteAllLines(Path.Combine(folder, "key-check.txt"), new[] { key, nonce, time, sig, product }); }
            catch (Exception) { }
        }

        static volatile bool proYes;
        static volatile bool proBySession;
        static volatile string proVia = "";
        static string proDir;
        static Thread proThread;
        static readonly object proGate = new object();

        internal static bool? ProOverride;

        internal static string PublicKeyOverride;

        internal static Func<string, string, string> PostOverride;

        internal static bool Pro
        {
            get
            {
                var o = ProOverride;
                if (o.HasValue) return o.Value;
                return proYes || Program.Whale || Program.Reroller;
            }
        }

        internal static string ProVia { get { return Pro ? (proVia.Length > 0 ? proVia : Program.Whale ? "whale" : "pro") : ""; } }

        internal static event Action ProChanged;

        static void SetPro(bool yes, string via, bool bySession = false)
        {
            bool was = proYes;
            proVia = yes ? via ?? "" : "";
            proBySession = yes && bySession;
            proYes = yes;
            if (was != yes)
            {
                var c = ProChanged;
                if (c != null) try { c(); } catch (Exception) { }
            }
        }

        internal static void ProRaise()
        {
            var c = ProChanged;
            if (c != null) try { c(); } catch (Exception) { }
        }

        static string ProFolder(string dir) { return Path.Combine(dir, ProPlan.Folder); }
        static string WhaleFolder(string dir) { return Path.Combine(dir, Whale.Folder); }

        internal static Outcome CheckPro(string key, string folder, out string message, out string via)
        {
            string why;
            via = "";
            var o = Check(ProPlan, ProPlan.Product, key, folder, out message, out why);
            if (o == Outcome.Ok) { via = ProPlan.Product; return o; }
            if (o == Outcome.Refused && (why == "other product" || why == "bad") && KeyRx.IsMatch(CleanKey(key)))
            {
                string m2, why2;
                var o2 = Check(ProPlan, Whale.Product, key, folder, out m2, out why2);
                if (o2 == Outcome.Ok) { via = Whale.Product; message = null; return o2; }
                if (o2 == Outcome.Offline) { message = m2; return o2; }

                if (why == "bad" && why2 != "other product") message = m2;
                else if (why == "bad") message = "That key can't be checked for Pro yet. Try again later.";
            }
            return o;
        }

        internal static void ProStart(string dir, Action<string> log)
        {
            lock (proGate)
            {
                proDir = dir;
                if (proThread != null) return;

                try { ProLook(true, log, false); } catch (Exception) { }
                proThread = new Thread(() => ProLoop(log)) { IsBackground = true, Name = "pro" };
                proThread.Start();
            }
        }

        static void ProLoop(Action<string> log)
        {
            while (true)
            {
                try { ProLook(false, log); } catch (Exception) { }
                Thread.Sleep(TimeSpan.FromHours(6));
            }
        }

        internal static void ProLook(bool first, Action<string> log, bool online = true)
        {
            string dir = proDir;
            if (dir == null) return;
            var keys = new List<Tuple<string, string>>();
            string pk = SavedKey(ProFolder(dir)), wk = SavedKey(WhaleFolder(dir));
            if (pk.Length > 0) keys.Add(Tuple.Create(pk, ProFolder(dir)));
            if (wk.Length > 0 && wk != pk) keys.Add(Tuple.Create(wk, WhaleFolder(dir)));
            bool session = ReadSession(dir) != null;
            if (keys.Count == 0 && !session) { SetPro(false, ""); return; }

            string kp;
            if (first && !proYes && session && KeptSession(dir, out kp) && Has(kp, "pro")) SetPro(true, Has(kp, "whale") ? "whale" : "pro", true);
            if (first && !proYes)
                foreach (var k in keys)
                    if (KeptYes(ProPlan, ProFolder(dir), k.Item1) || (k.Item2 != ProFolder(dir) && KeptYes(Whale, k.Item2, k.Item1)))
                    { SetPro(true, k.Item2 == ProFolder(dir) ? "pro" : "whale"); break; }
            if (!online) return;
            bool offline = false;
            string said = null;

            if (session)
            {
                string products, msg;
                var o = CheckSession(dir, out products, out msg);
                if (o == Outcome.Ok && Has(products, "pro"))
                {
                    if (!proYes && log != null) log("Pro: unlocked (signed in with Discord as " + SignedInAs(dir) + ")");
                    SetPro(true, Has(products, "whale") ? "whale" : "pro", true);

                    if (wk.Length > 0 && !Has(products, "whale")) try { LinkKey(dir, wk, log); } catch (Exception) { }
                    return;
                }
                if (o == Outcome.Offline) offline = true;
                else if (o == Outcome.Refused) said = msg;
            }
            foreach (var k in keys)
            {
                string msg, via;

                var o = CheckPro(k.Item1, ProFolder(dir), out msg, out via);
                if (o == Outcome.Ok)
                {
                    if (!proYes && log != null) log("Pro: unlocked (" + (via == "whale" ? "a Whale Hunter key" : "a Pro key") + ")");
                    SetPro(true, via);

                    if (session) try { LinkKey(dir, k.Item1, log); } catch (Exception) { }
                    return;
                }
                if (o == Outcome.Offline) offline = true;
                else said = msg;
            }
            if (offline)
            {

                bool bySession = session && KeptSession(dir, out kp) && Has(kp, "pro");
                bool kept = bySession || keys.Any(k => KeptYes(ProPlan, ProFolder(dir), k.Item1) || (k.Item2 != ProFolder(dir) && KeptYes(Whale, k.Item2, k.Item1)));
                if (!kept && proYes && log != null) log("Pro: afkmacro.com didn't answer for 3 days - locked until it does");
                SetPro(kept, kept ? proVia : "", bySession);
                return;
            }
            if (proYes && log != null) log("Pro: locked" + (said != null ? " - " + said.TrimEnd('.') : ""));
            SetPro(false, "");
        }

        internal static string ProUnlock(string dir, string key)
        {
            dir = dir ?? proDir;
            if (dir == null) return "The macro isn't ready yet. Try again in a moment.";
            lock (proGate) if (proDir == null) proDir = dir;
            key = CleanKey(key);
            string msg, via;
            var o = CheckPro(key, ProFolder(dir), out msg, out via);
            if (o != Outcome.Ok) return msg ?? "That didn't work.";
            try { SaveKey(ProFolder(dir), key); } catch (Exception e) { return "Couldn't save the key (" + e.Message + ")."; }
            SetPro(true, via);

            if (ReadSession(dir) != null) { string d = dir; ThreadPool.QueueUserWorkItem(_ => { try { LinkKey(d, key, null); } catch (Exception) { } }); }
            return null;
        }

        internal static string ProSavedKey(string dir)
        {
            dir = dir ?? proDir;
            if (dir == null) return "";
            string k = SavedKey(ProFolder(dir));
            return k.Length > 0 ? k : SavedKey(WhaleFolder(dir));
        }

        internal static readonly string[] ProGives =
        {
            "The Statistics tab",
            "The phone remote",
            "Messages in your own Discord channel, with a daily graph",
            "Play hours",
            "More than 2 Roblox accounts at once",
            "The Big payers download",
        };

        internal const string ProPrice = "Pro is $5 a month on Ko-fi. Pro + Whale Hunter is $10 a month.";
        internal const string ProWhaleLine = "Already have Whale Hunter? Your key unlocks Pro too.";
        internal const string NeedsPro = "Needs Pro";

        internal sealed class SignIn
        {
            public string Code, Poll, Match, Url;
            public DateTime Until;
            public volatile bool Cancelled;
        }

        internal enum SignInState { Waiting, Done, Expired, Offline }

        internal static int SignInPollMs = 2500;

        static volatile string sessionProducts = "";

        static string SessionFolder(string dir) { return ProFolder(dir ?? proDir ?? AppDomain.CurrentDomain.BaseDirectory); }

        static bool Has(string products, string p) { return ("," + (products ?? "") + ",").Contains("," + p + ","); }

        static Tuple<string, string> ReadSession(string dir)
        {
            try
            {
                var lines = File.ReadAllLines(Path.Combine(SessionFolder(dir), "session.txt"));
                if (lines.Length < 1 || !Regex.IsMatch(lines[0].Trim(), "^[0-9a-f]{64}$")) return null;
                return Tuple.Create(lines[0].Trim(), lines.Length > 1 ? lines[1].Trim() : "");
            }
            catch (Exception) { return null; }
        }

        internal static string SignedInAs(string dir)
        {
            var s = ReadSession(dir);
            return s == null ? "" : s.Item2.Length > 0 ? s.Item2 : "Discord";
        }

        internal static bool SessionHas(string dir, string product)
        {
            if (ReadSession(dir) == null) return false;
            string kept;
            return Has(sessionProducts, product) || (KeptSession(dir, out kept) && Has(kept, product));
        }

        static void ForgetSession(string dir)
        {
            foreach (var f in new[] { "session.txt", "session-check.txt" })
                try { File.Delete(Path.Combine(SessionFolder(dir), f)); } catch (Exception) { }
            sessionProducts = "";
            ForgetLinks(dir);
        }

        internal static string MatchWord(string code)
        {
            const string letters = "ABCDEFGHJKMNPQRSTUVWXYZ", digits = "23456789";
            var h = Sha256(Encoding.UTF8.GetBytes("afk-match|" + code));
            var w = new StringBuilder();
            for (int i = 0; i < 4; i++) w.Append(letters[h[i] % letters.Length]);
            for (int i = 4; i < 6; i++) w.Append(digits[h[i] % digits.Length]);
            return w.ToString();
        }

        static string AskSite(string path, string json, out int code)
        {
            var o = PostOverride;
            if (o != null)
            {
                string got = o(path, json);
                if (got == null) throw new Exception("offline");
                code = 200;
                return got;
            }
            WebHeaderCollection head;
            return Encoding.UTF8.GetString(Post(path, json, out code, out head));
        }

        internal static SignIn SignInStart(string dir, out string message)
        {
            message = null;
            var si = new SignIn { Code = Nonce(), Poll = Nonce(), Until = DateTime.UtcNow.AddMinutes(10) };
            si.Match = MatchWord(si.Code);
            si.Url = Site + "/signin/?c=" + si.Code;
            int code;
            string body;
            try { body = AskSite("/api/signin", "{\"do\":\"start\",\"code\":\"" + si.Code + "\",\"poll\":\"" + si.Poll + "\",\"pc\":\"" + PcHash() + "\"}", out code); }
            catch (Exception e) { message = Unreached(e); return null; }
            if (Regex.IsMatch(body, "\"ok\"\\s*:\\s*true")) return si;
            message = Field(body, "why") == "busy" ? "Too many sign-ins from here. Try again in an hour." : "afkmacro.com didn't take the sign-in (" + code + "). Try again later.";
            return null;
        }

        internal static SignInState SignInPoll(SignIn si, string dir, out string message)
        {
            message = null;
            int code;
            string body;
            try { body = AskSite("/api/signin", "{\"do\":\"poll\",\"code\":\"" + si.Code + "\",\"poll\":\"" + si.Poll + "\"}", out code); }
            catch (Exception e) { message = Unreached(e); return SignInState.Offline; }
            string state = Field(body, "state");
            if (state == "pending") return SignInState.Waiting;
            if (state == "done")
            {
                string secret = Field(body, "session") ?? "", name = (Field(body, "name") ?? "").Replace("\r", "").Replace("\n", "");
                if (!Regex.IsMatch(secret, "^[0-9a-f]{64}$")) { message = "afkmacro.com's answer wasn't right. Try again."; return SignInState.Expired; }
                try
                {
                    Directory.CreateDirectory(SessionFolder(dir));
                    File.WriteAllLines(Path.Combine(SessionFolder(dir), "session.txt"), new[] { secret, name });
                    try { File.Delete(Path.Combine(SessionFolder(dir), "session-check.txt")); } catch (Exception) { }
                }
                catch (Exception e) { message = "Couldn't save the sign-in (" + e.Message.TrimEnd('.') + ")."; return SignInState.Expired; }
                sessionProducts = "";
                string products, msg;
                if (CheckSession(dir, out products, out msg) == Outcome.Ok && Has(products, "pro")) SetPro(true, Has(products, "whale") ? "whale" : "pro", true);

                else if (proDir != null && (SavedKey(ProFolder(dir)).Length > 0 || SavedKey(WhaleFolder(dir)).Length > 0)) ThreadPool.QueueUserWorkItem(_ => { try { ProLook(false, null); } catch (Exception) { } });
                return SignInState.Done;
            }
            if (code == 429) return SignInState.Waiting;
            message = "The sign-in ran out of time or was used already. Press Sign In With Discord again.";
            return SignInState.Expired;
        }

        internal static string SignInWait(SignIn si, string dir)
        {
            while (true)
            {
                if (si.Cancelled) return "Sign-in cancelled.";
                if (DateTime.UtcNow > si.Until) return "The sign-in ran out of time. Press Sign In With Discord again.";
                string msg;
                var st = SignInPoll(si, dir, out msg);
                if (st == SignInState.Done) return null;
                if (st == SignInState.Expired) return msg;
                for (int t = 0; t < SignInPollMs && !si.Cancelled; t += 100) Thread.Sleep(Math.Min(100, SignInPollMs));
            }
        }

        internal static Outcome CheckSession(string dir, out string products, out string message)
        {
            products = ""; message = null;
            var s = ReadSession(dir);
            if (s == null) { message = "Not signed in."; return Outcome.Refused; }
            string pc = PcHash(), nonce = Nonce();
            int code;
            string body;
            try { body = AskSite("/api/session", "{\"do\":\"check\",\"session\":\"" + s.Item1 + "\",\"pc\":\"" + pc + "\",\"nonce\":\"" + nonce + "\"}", out code); }
            catch (Exception e) { message = Unreached(e); return Outcome.Offline; }
            if (Regex.IsMatch(body, "\"ok\"\\s*:\\s*true"))
            {
                string p = Field(body, "products") ?? "", time = Field(body, "time"), sig = Field(body, "sig");
                if (time != null && sig != null && VerifySession(p, pc, nonce, time, sig))
                {
                    try { File.WriteAllLines(Path.Combine(SessionFolder(dir), "session-check.txt"), new[] { p, nonce, time, sig }); } catch (Exception) { }
                    string name = Field(body, "name");
                    if (!string.IsNullOrEmpty(name) && name != s.Item2)
                        try { File.WriteAllLines(Path.Combine(SessionFolder(dir), "session.txt"), new[] { s.Item1, name.Replace("\r", "").Replace("\n", "") }); } catch (Exception) { }
                    products = p;
                    sessionProducts = p;
                    return Outcome.Ok;
                }
                message = "The key server's answer wasn't signed right. Nothing was unlocked.";
                return Outcome.Refused;
            }
            string why = Field(body, "why");
            if (why == null || why == "busy") { message = "afkmacro.com answered " + code + "."; return Outcome.Offline; }
            if (why == "signed out" || why == "other pc")
            {
                ForgetSession(dir);
                message = why == "other pc" ? "This sign-in belongs to another PC. Sign in again on this one." : "You were signed out. Sign in again.";
            }
            else message = "The key server said no (" + why + ").";
            return Outcome.Refused;
        }

        static bool KeptSession(string dir, out string products)
        {
            products = "";
            try
            {
                var lines = File.ReadAllLines(Path.Combine(SessionFolder(dir), "session-check.txt"));
                if (lines.Length < 4 || ReadSession(dir) == null) return false;
                long ms;
                if (!long.TryParse(lines[2], NumberStyles.None, CultureInfo.InvariantCulture, out ms)) return false;
                var at = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms);
                if (DateTime.UtcNow - at > TimeSpan.FromDays(OfflineDays) || at > DateTime.UtcNow.AddHours(1)) return false;
                if (!VerifySession(lines[0].Trim(), PcHash(), lines[1], lines[2], lines[3])) return false;
                products = lines[0].Trim();
                return true;
            }
            catch (Exception) { return false; }
        }

        static bool VerifySession(string products, string pc, string nonce, string time, string sig)
        {
            byte[] s;
            try { s = Convert.FromBase64String(sig); } catch (Exception) { return false; }
            return Updater.Signed(Encoding.UTF8.GetBytes(string.Join("|", "afk-session", products, pc, nonce, time)), s, PublicKeyOverride ?? PublicKey);
        }

        internal static void SignOut(string dir, Action<string> log)
        {
            var s = ReadSession(dir);
            ForgetSession(dir);
            if (s == null) return;
            if (log != null) log("Pro: signed out of Discord (" + (s.Item2.Length > 0 ? s.Item2 : "?") + ")");
            if (proBySession) SetPro(false, "");
            int code;
            try { AskSite("/api/session", "{\"do\":\"signout\",\"session\":\"" + s.Item1 + "\"}", out code); } catch (Exception) { }
            if (proDir != null) try { ProLook(false, log); } catch (Exception) { }
        }

        internal static string LinkKey(string dir, string key, Action<string> log)
        {
            var s = ReadSession(dir);
            if (s == null) return "Not signed in.";
            int code;
            string body;
            try { body = AskSite("/api/session", "{\"do\":\"link\",\"session\":\"" + s.Item1 + "\",\"pc\":\"" + PcHash() + "\",\"key\":\"" + CleanKey(key) + "\"}", out code); }
            catch (Exception e) { return Unreached(e); }
            if (Regex.IsMatch(body, "\"ok\"\\s*:\\s*true"))
            {
                if (log != null) log("Pro: the key now goes with the Discord account " + s.Item2);
                return null;
            }
            string why = Field(body, "why");
            return why == "other account" ? "That key belongs to another Discord account." : "The key wasn't linked (" + (why ?? code.ToString(CultureInfo.InvariantCulture)) + ").";
        }

        internal static string AskPhoneSite(string what, string rest, out int code)
        {
            code = 0;
            var s = ReadSession(null);
            if (s == null) return null;
            return AskSite("/api/phone", "{\"do\":\"" + what + "\",\"session\":\"" + s.Item1 + "\",\"pc\":\"" + PcHash() + "\"" + (string.IsNullOrEmpty(rest) ? "" : "," + rest) + "}", out code);
        }

        internal static string SavedKey(string folder)
        {
            try { return CleanKey(File.ReadAllText(Path.Combine(folder, "key.txt"))); } catch (Exception) { return ""; }
        }

        internal static void SaveKey(string folder, string key)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "key.txt"), CleanKey(key));
        }

        static bool Verify(string product, string pc, string nonce, string time, string sig)
        {
            byte[] s;
            try { s = Convert.FromBase64String(sig); } catch (Exception) { return false; }
            return Updater.Signed(Encoding.UTF8.GetBytes(string.Join("|", "afk-key", product, pc, nonce, time)), s, PublicKeyOverride ?? PublicKey);
        }

        internal static string Download(Paid p, string key, string folder)
        {
            byte[] exe;
            int code;
            WebHeaderCollection head;
            try { exe = Post("/api/paid", Json(CleanKey(key), p.Product, PcHash(), Nonce()), out code, out head); }
            catch (Exception e) { return "Couldn't download " + p.Name + " (" + e.Message + ")."; }
            if (code != 200)
            {
                string why = Field(Encoding.UTF8.GetString(exe), "why");
                return why == "not ready" ? p.Name + " isn't on the server yet. Try again later." : why != null ? Why(why) : "afkmacro.com answered " + code + ".";
            }
            byte[] sig;
            try { sig = Convert.FromBase64String(head["x-afk-sig"] ?? ""); } catch (Exception) { sig = null; }
            if (!Updater.Signed(exe, sig, Updater.PublicKey)) return "The download isn't signed by the macro's maker. Nothing was changed.";
            try
            {
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, p.Exe), part = path + ".part";
                File.WriteAllBytes(part, exe);
                if (File.Exists(path)) File.Delete(path);
                File.Move(part, path);
                return null;
            }
            catch (Exception e) { return "Couldn't save " + p.Name + " (" + e.Message + ")."; }
        }

        static string Nonce()
        {
            var b = new byte[16];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return Hex(b);
        }

        static string Json(string key, string product, string pc, string nonce)
        {
            return "{\"key\":\"" + key + "\",\"product\":\"" + product + "\",\"pc\":\"" + pc + "\",\"nonce\":\"" + nonce + "\"}";
        }

        static string Field(string json, string name)
        {
            var m = Regex.Match(json ?? "", "\"" + name + "\"\\s*:\\s*\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : null;
        }

        internal static string Unreached(Exception e)
        {

            for (var x = e; x != null; x = x.InnerException)
            {
                var web = x as WebException;
                if (web != null && (web.Status == WebExceptionStatus.SecureChannelFailure || web.Status == WebExceptionStatus.TrustFailure)) return SiteBlocked() ? BlockedWords : InsecureWords;
            }
            return SiteBlocked() ? BlockedWords : "Couldn't reach afkmacro.com (" + e.Message.TrimEnd('.') + ").";
        }

        internal const string BlockedWords = "Something on this PC or its internet blocks afkmacro.com. Allow it in your VPN, ad blocker or antivirus, "
            + "or set the DNS server in Windows to 8.8.8.8, then try again.";

        internal const string InsecureWords = "Something on this PC or its internet breaks the secure connection to afkmacro.com. It's often an antivirus, "
            + "a VPN or the internet provider. Check that the PC's date and time are right, allow afkmacro.com there or try another network, then try again.";

        internal static Func<string, IPAddress[]> LookupOverride;

        internal static bool SiteBlocked()
        {
            var a = Lookup("afkmacro.com");
            if (a != null && a.Length > 0) return a.All(x => x.Equals(IPAddress.Any) || x.Equals(IPAddress.IPv6Any) || IPAddress.IsLoopback(x) || x.ToString() == "94.140.14.33");
            var other = Lookup("github.com");
            return other != null && other.Length > 0;
        }

        static IPAddress[] Lookup(string name)
        {
            var o = LookupOverride;
            if (o != null) return o(name);
            try { return Dns.GetHostAddresses(name); }
            catch (Exception) { return null; }
        }

        static byte[] Post(string path, string json, out int code, out WebHeaderCollection headers)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var req = (HttpWebRequest)WebRequest.Create(Site + path);
            req.Method = "POST";
            req.AllowAutoRedirect = false;
            req.ContentType = "application/json";
            req.UserAgent = "IdleMafiaBot/" + Program.Version;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 60000;
            var data = Encoding.UTF8.GetBytes(json);
            using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            HttpWebResponse resp;
            try { resp = (HttpWebResponse)req.GetResponse(); }
            catch (WebException e)
            {
                resp = e.Response as HttpWebResponse;
                if (resp == null) throw new Exception(e.Message);
            }
            using (resp)
            using (var s = resp.GetResponseStream())
            using (var m = new MemoryStream())
            {
                s.CopyTo(m);
                if (m.Length > 50 * 1024 * 1024) throw new Exception("the answer is too big");
                code = (int)resp.StatusCode;
                headers = resp.Headers;
                return m.ToArray();
            }
        }

#if !LINUX

        internal static bool Gate(Paid p, string folder)
        {
            bool ok;
            string key = SavedKey(folder);

            string products = "", said;
            Outcome so = p == Whale && ReadSession(null) != null ? CheckSession(null, out products, out said) : Outcome.Refused;
            if (p == Whale && (so == Outcome.Ok && Has(products, "whale") || so == Outcome.Offline && KeptSession(null, out products) && Has(products, "whale")))
                ok = true;
            else if (key.Length > 0)
            {
                string msg;
                var o = Check(p, key, folder, out msg);
                ok = o == Outcome.Ok || (o == Outcome.Offline && KeptYes(p, folder, key)) || KeyBox.Ask(p, folder, null, msg) != null;
            }
            else ok = KeyBox.Ask(p, folder, null, null) != null;

            if (ok && p == Whale && proDir != null) ThreadPool.QueueUserWorkItem(_ => { try { ProLook(false, null); } catch (Exception) { } });
            return ok;
        }

        internal sealed class KeyBox : Window
        {
            readonly Paid p;
            readonly string folder;
            readonly bool download;
            readonly TextBox box;
            readonly TextBlock said;
            readonly Button unlock;
            string good;

            readonly Button signBtn, signOut, again, stop;
            readonly TextBlock signHint, signedText, matchText;
            readonly FrameworkElement signedRow, waitPanel;
            volatile SignIn signing;
            Action openKey;

            string BaseDir { get { return p == ProPlan ? folder : null; } }

            KeyBox(Paid p, string folder, bool download, string message)
            {
                this.p = p; this.folder = folder; this.download = download;
                Title = p.Name;
                Width = 520; SizeToContent = SizeToContent.Height;
                ResizeMode = ResizeMode.NoResize;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                Background = Res("Bg") as Brush ?? Brushes.Black;
                var stack = new StackPanel { Margin = new Thickness(28, 24, 28, 24) };
                bool pro = p == ProPlan;

                bool whaleTier = p == Whale;
                stack.Children.Add(new TextBlock { Text = whaleTier ? "Pro + Whale Hunter" : p.Name, FontSize = 26, FontWeight = FontWeights.Bold, Foreground = Res("GoldHi") as Brush ?? Brushes.Gold });
                if (whaleTier)
                    stack.Children.Add(new TextBlock
                    {
                        Text = "All of Pro, plus Whale Hunter. $10 a month on Ko-fi.", TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 6, 0, 4), FontSize = 14, Foreground = Res("Gold") as Brush ?? Brushes.Gold,
                    });
                if (pro)
                {

                    stack.Children.Add(new TextBlock
                    {
                        Text = "Extras that make the macro easier to use. The playing itself stays free.",
                        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 8), FontSize = 14, Foreground = Res("Text") as Brush ?? Brushes.White,
                    });
                    foreach (var g in ProGives)
                        stack.Children.Add(new TextBlock
                        {
                            Text = "•  " + g, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 1, 0, 1), FontSize = 14,
                            Foreground = Res("Text2") as Brush ?? Brushes.White,
                        });
                    stack.Children.Add(new TextBlock
                    {
                        Text = ProPrice + "\n" + ProWhaleLine, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 14), FontSize = 14,
                        Foreground = Res("Gold") as Brush ?? Brushes.Gold,
                    });
                }

                signBtn = Btn("Sign In With Discord", "Btn");
                signBtn.Background = new SolidColorBrush(Color.FromRgb(0x58, 0x65, 0xF2));
                signBtn.Foreground = Brushes.White;
                signBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
                signBtn.Margin = new Thickness(0, pro ? 0 : 8, 0, 0);
                signBtn.Click += (a, e) => SignInGo();
                stack.Children.Add(signBtn);
                signHint = new TextBlock
                {
                    Text = "Pay on Ko-fi with your Discord connected, then sign in here. No key to copy.",
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), FontSize = 13, Foreground = Res("Text2") as Brush ?? Brushes.White,
                };
                stack.Children.Add(signHint);
                var signed = new DockPanel { Margin = new Thickness(0, pro ? 0 : 8, 0, 0), LastChildFill = true };
                signOut = Btn("Sign Out", "GhostBtn");
                signOut.MinWidth = 0;
                signOut.Click += (a, e) => SignOutGo();
                DockPanel.SetDock(signOut, Dock.Right);
                signed.Children.Add(signOut);
                signedText = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 15, Foreground = Res("Text") as Brush ?? Brushes.White };
                signed.Children.Add(signedText);
                signedRow = signed;
                stack.Children.Add(signed);
                var wait = new StackPanel { Margin = new Thickness(0, pro ? 0 : 8, 0, 0) };
                wait.Children.Add(new TextBlock { Text = "Your sign-in word", FontSize = 14, Foreground = Res("Text2") as Brush ?? Brushes.White });
                matchText = new TextBlock
                {
                    FontSize = 34, FontWeight = FontWeights.Bold, Foreground = Res("GoldHi") as Brush ?? Brushes.Gold, Margin = new Thickness(0, 2, 0, 2),
                    FontFamily = Res("Deco") as FontFamily ?? new FontFamily("Segoe UI"),
                };
                wait.Children.Add(matchText);
                wait.Children.Add(new TextBlock
                {
                    Text = "Check that the page in your browser shows the same word, then sign in with Discord there.",
                    TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = Res("Text") as Brush ?? Brushes.White,
                });
                var waitRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                again = Btn("Open The Page Again", "GhostBtn");
                again.Click += (a, e) => { var s = signing; if (s != null) Open(s.Url); };
                stop = Btn("Cancel", "GhostBtn");
                stop.Click += (a, e) => { var s = signing; if (s != null) s.Cancelled = true; };
                waitRow.Children.Add(again); waitRow.Children.Add(stop);
                wait.Children.Add(waitRow);
                waitPanel = wait;
                stack.Children.Add(wait);
                Closed += (a, e) => { var s = signing; if (s != null) s.Cancelled = true; };
                ShowSigned();

                var keyLink = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("I have a key"))
                {
                    Foreground = Res("Gold") as Brush ?? Brushes.Gold, Cursor = Cursors.Hand,
                };
                var keyLinkText = new TextBlock(keyLink) { FontSize = 14, Margin = new Thickness(0, 14, 0, 0) };
                stack.Children.Add(keyLinkText);
                var keyPanel = new StackPanel();
                stack.Children.Add(keyPanel);
                var keyStack = stack;
                stack = keyPanel;
                stack.Children.Add(new TextBlock
                {
                    Text = pro ? "Paste the key from your email. It's checked at afkmacro.com now and every few hours, nothing else goes online."
                                : "Paste the key from your email. It works on this PC from now on. It's checked at afkmacro.com now and each time the macro starts, nothing else goes online.",
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 14), FontSize = 14, Foreground = Res("Text") as Brush ?? Brushes.White,
                });
                box = new TextBox
                {
                    Text = pro ? ProSavedKey(folder) : SavedKey(folder), FontSize = 17, Padding = new Thickness(10, 7, 10, 7), CharacterCasing = CharacterCasing.Upper,
                    FontFamily = new FontFamily("Consolas"), Background = Res("Panel") as Brush ?? Brushes.Black,
                    Foreground = Res("Text") as Brush ?? Brushes.White, BorderBrush = Res("Line") as Brush ?? Brushes.Gray,
                };
                box.KeyDown += (a, e) => { if (e.Key == Key.Enter) Go(); };
                stack.Children.Add(box);
                var keyRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
                var lost = Btn("Lost Your Key?", "GhostBtn"); lost.Click += (a, e) => Open(Site + "/keys/");
                unlock = Btn("Unlock", "PrimaryBtn"); unlock.Click += (a, e) => Go();
                lost.Margin = new Thickness(0, 0, 8, 0);
                keyRow.Children.Add(lost); keyRow.Children.Add(unlock);
                stack.Children.Add(keyRow);
                stack = keyStack;
                bool keyOpen = box.Text.Length > 0 || !string.IsNullOrEmpty(message);
                keyPanel.Visibility = keyOpen ? Visibility.Visible : Visibility.Collapsed;
                keyLinkText.Visibility = keyOpen ? Visibility.Collapsed : Visibility.Visible;
                openKey = () =>
                {
                    keyPanel.Visibility = Visibility.Visible;
                    keyLinkText.Visibility = Visibility.Collapsed;
                    box.Focus();
                };
                keyLink.Click += (a, e) => openKey();
                said = new TextBlock { Text = message ?? "", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), FontSize = 14, Foreground = Res("GoldHi") as Brush ?? Brushes.Gold };
                stack.Children.Add(said);
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
                var buy = Btn("Buy On Ko-fi", "GhostBtn"); buy.Click += (a, e) => Open(pro ? KofiPro : KofiWhale);
                row.Children.Add(buy);
                stack.Children.Add(row);
                Content = stack;
                Loaded += (a, e) => { if (keyPanel.Visibility == Visibility.Visible) { box.Focus(); box.SelectAll(); } };
            }

            static object Res(string k) { return Application.Current != null ? Application.Current.TryFindResource(k) : null; }

            static Button Btn(string text, string style)
            {
                var b = new Button { Content = new TextBlock { Text = text, FontSize = 15 }, Padding = new Thickness(16, 7, 16, 7), MinWidth = 110 };
                var st = Res(style) as Style;
                if (st != null) b.Style = st;
                return b;
            }

            static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception) { } }

            void ShowSigned()
            {
                string name = SignedInAs(BaseDir);
                bool waiting = signing != null;
                signBtn.Visibility = name.Length == 0 && !waiting ? Visibility.Visible : Visibility.Collapsed;
                signHint.Visibility = signBtn.Visibility;
                signedRow.Visibility = name.Length > 0 && !waiting ? Visibility.Visible : Visibility.Collapsed;
                signedText.Text = "Signed in with Discord as " + name;
                waitPanel.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
                if (waiting) matchText.Text = signing.Match;
            }

            void SignInGo()
            {
                signBtn.IsEnabled = false;
                said.Text = "Starting the sign-in...";
                string dir = BaseDir;
                new Thread(() =>
                {
                    string msg;
                    var si = SignInStart(dir, out msg);
                    if (si == null) { Dispatcher.Invoke(() => { said.Text = msg; signBtn.IsEnabled = true; }); return; }
                    signing = si;
                    Dispatcher.Invoke(() => { ShowSigned(); said.Text = "Waiting for Discord..."; Open(si.Url); });
                    string why = SignInWait(si, dir);
                    signing = null;
                    bool has = why == null && (p == ProPlan ? Pro : SessionHas(dir, Whale.Product));
                    try
                    {
                        Dispatcher.Invoke(() =>
                        {
                            signBtn.IsEnabled = true;
                            ShowSigned();
                            if (has) { good = "discord"; DialogResult = true; return; }
                            said.Text = why ?? "Signed in as " + SignedInAs(dir) + ". This Discord account has no " + p.Name + " yet. Pay on Ko-fi with it connected, or paste your key.";
                            if (why == null && openKey != null) openKey();
                        });
                    }
                    catch (Exception) { }
                }) { IsBackground = true, Name = "discord sign-in" }.Start();
            }

            void SignOutGo()
            {
                signOut.IsEnabled = false;
                string dir = BaseDir;
                new Thread(() =>
                {
                    SignOut(dir, null);
                    try { Dispatcher.Invoke(() => { signOut.IsEnabled = true; ShowSigned(); said.Text = "Signed out."; }); } catch (Exception) { }
                }) { IsBackground = true, Name = "discord sign-out" }.Start();
            }

            void Go()
            {
                string key = CleanKey(box.Text);
                unlock.IsEnabled = false;
                said.Text = "Checking your key...";
                new System.Threading.Thread(() =>
                {
                    string msg;
                    Outcome o;
                    if (p == ProPlan)
                    {

                        msg = ProUnlock(folder, key);
                        o = msg == null ? Outcome.Ok : Outcome.Refused;
                        if (o == Outcome.Ok) { Dispatcher.Invoke(() => { good = key; DialogResult = true; }); return; }
                    }
                    else
                    {
                        o = Check(p, key, folder, out msg);

                        if (o == Outcome.Ok && ReadSession(BaseDir) != null) { try { LinkKey(BaseDir, key, null); } catch (Exception) { } }
                    }
                    if (o == Outcome.Ok && download)
                    {
                        Dispatcher.Invoke(() => said.Text = "Downloading " + p.Name + "...");
                        msg = Download(p, key, folder);
                        if (msg != null) o = Outcome.Refused;
                    }
                    Dispatcher.Invoke(() =>
                    {
                        if (o == Outcome.Ok)
                        {
                            try { SaveKey(folder, key); } catch (Exception) { }
                            good = key;
                            DialogResult = true;
                            return;
                        }
                        said.Text = msg ?? "That didn't work.";
                        unlock.IsEnabled = true;
                    });
                }) { IsBackground = true, Name = "key check" }.Start();
            }

            internal static string Ask(Paid p, string folder, Window owner, string message, bool download = false)
            {
                var w = new KeyBox(p, folder, download, message);
                if (owner != null && owner.IsVisible) { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
                return w.ShowDialog() == true ? w.good : null;
            }
        }
#endif
    }
}
