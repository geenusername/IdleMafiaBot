using System;
using System.IO;
using System.Text.RegularExpressions;

namespace IdleMafiaBot
{

    static class Accounts
    {
        public static string Folder(string dir, string name) { return Path.Combine(Path.Combine(dir, "accounts"), Profile.Key(name)); }
        public static string Ini(string dir, string name) { return Path.Combine(Folder(dir, name), "IdleMafiaBot.ini"); }
        public static string Jobs(string dir, string name) { return Path.Combine(Folder(dir, name), "jobs.txt"); }
        public static string Fights(string dir, string name) { return Path.Combine(Folder(dir, name), "fight memory.txt"); }

        public static bool Plausible(string name) { return name != null && Regex.IsMatch(name.Trim(), @"^[A-Za-z0-9_]{3,20}$"); }

        public static bool Same(string a, string b)
        {
            string x = Parse.Key(a ?? ""), y = Parse.Key(b ?? "");
            if (x.Length == 0 || y.Length == 0) return false;
            if (x == y) return true;
            if (Math.Min(x.Length, y.Length) < 8 || View.Distance(x, y) > 1) return false;
            if (x.Length != y.Length) return !(x.StartsWith(y) || y.StartsWith(x));

            string p = Plain(a), q = Plain(b);
            int i = 0;
            while (i < x.Length && x[i] == y[i]) i++;
            if (p.Length == x.Length && q.Length == y.Length) return !char.IsDigit(p[i]) && !char.IsDigit(q[i]);
            return !char.IsDigit(x[i]) && !char.IsDigit(y[i]);
        }

        public static string Tidy(string name) { return name == null ? null : name.Trim().Replace('-', '_'); }

        public static bool Alike(string a, string b)
        {
            a = Tidy(a); b = Tidy(b);
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i] && !("Il".IndexOf(a[i]) >= 0 && "Il".IndexOf(b[i]) >= 0)) return false;
            return true;
        }

        public static bool Slip(string a, string b)
        {
            a = Tidy(a); b = Tidy(b);
            if (a == null || b == null) return false;
            if (a.Length < b.Length) { var t = a; a = b; b = t; }
            if (a.Length < 4 || a.Length > 7 || b.Length < 3 || a.Length - b.Length > 2) return false;
            if (a.Length == b.Length)
            {
                int off = 0;
                for (int i = 0; i < a.Length; i++)
                    if (a[i] != b[i]) { off++; if (char.IsDigit(a[i]) || char.IsDigit(b[i])) return false; }
                return off == 1;
            }
            if (a[0] != b[0] || a[a.Length - 1] != b[b.Length - 1]) return false;
            int k = 0;
            foreach (char c in a)
                if (k < b.Length && c == b[k]) k++;
                else if (char.IsDigit(c)) return false;
            return k == b.Length;
        }

        public static bool AnyCase(string a, string b)
        {
            a = Tidy(a); b = Tidy(b);
            if (a == null || b == null || a.Length != b.Length) return false;
            return a.ToUpperInvariant().Replace('L', 'I') == b.ToUpperInvariant().Replace('L', 'I');
        }

        public static bool ZeroSpelling(string old, string read)
        {
            old = Tidy(old); read = Tidy(read);
            if (old == null || read == null || old.Length != read.Length || old == read) return false;
            for (int i = 0; i < old.Length; i++)
                if (old[i] != read[i] && !(old[i] == '0' && read[i] == 'o') && !((old[i] == 'l' || old[i] == 'I') && read[i] == '1')) return false;
            return true;
        }

        public static bool Part(string whole, string part)
        {
            if (whole == null || part == null || part.Trim().Length < 3 || !whole.Contains("_")) return false;
            string p = Profile.Key(part.Trim());
            return !string.Equals(Profile.Key(whole.Trim()), p, StringComparison.OrdinalIgnoreCase)
                   && Array.Exists(whole.Trim().Split('_'), w => w.Length > 0 && string.Equals(Profile.Key(w), p, StringComparison.OrdinalIgnoreCase));
        }

        public static string Known(string dir, string name)
        {
            if (name == null || dir == null) return name;
            string n = name.Trim();
            try
            {
                string root = Path.Combine(dir, "accounts");
                if (n.Length < 3 || !Directory.Exists(root)) return n;
                string under = BadgeTwin(dir, n);
                if (under != null) return OneOfTwins(root, under);
                if (Directory.Exists(Folder(dir, n))) return OneOfTwins(root, n);
                string cut = n.Length > 3 && "0Oo".IndexOf(n[n.Length - 1]) >= 0 ? Parse.Key(n.Substring(0, n.Length - 1)) : null;
                string whole = Parse.Key(n), badged = null;
                foreach (var d in Directory.GetDirectories(root))
                {
                    string a = Path.GetFileName(d);
                    if (!Plausible(a)) continue;
                    if (Parse.Key(a) == whole) return a;
                    if (cut != null && Parse.Key(a) == cut) badged = a;
                }
                return badged ?? n;
            }
            catch (Exception) { return n; }
        }

        static string BadgeTwin(string dir, string n)
        {
            if (n.Length < 4 || "0OoQ".IndexOf(n[n.Length - 1]) < 0) return null;
            string cut = n.Substring(0, n.Length - 1), ini = Ini(dir, cut), own = Ini(dir, n);
            if (!Directory.Exists(Folder(dir, n)) || !File.Exists(ini) || !File.Exists(own)) return null;
            if (File.GetLastWriteTimeUtc(ini) <= File.GetLastWriteTimeUtc(own)) return null;
            var s = Settings.Load(ini);
            return s.Unreadable == null && s.LastPrestige >= 1 ? cut : null;
        }

        static string OneOfTwins(string root, string n)
        {

            string first = n;
            var firstAt = DateTime.MaxValue;
            foreach (var d in Directory.GetDirectories(root))
            {
                string a = Path.GetFileName(d);
                if (!Plausible(a) || !AnyCase(a, n)) continue;
                var made = Directory.GetCreationTimeUtc(d);
                if (made < firstAt) { first = a; firstAt = made; }
            }
            n = first;
            string best = n;
            var bestAt = DateTime.MinValue;
            foreach (var d in Directory.GetDirectories(root))
            {
                string a = Path.GetFileName(d);
                if (!Plausible(a) || !Alike(a, n)) continue;
                string ini = Path.Combine(d, "IdleMafiaBot.ini");
                var at = File.Exists(ini) ? File.GetLastWriteTimeUtc(ini) : DateTime.MinValue;
                if (at > bestAt || (at == bestAt && a == n)) { best = a; bestAt = at; }
            }
            return best;
        }

        static readonly string[] LevelPicks = { "PropertySeen", "JobMode", "OneJob", "OperationOnly", "PropertyOnly" };

        public static Settings NewFrom(Settings from)
        {
            var s = new Settings();
            foreach (var f in Preset.Fields())
                if (Array.IndexOf(LevelPicks, f.Name) < 0) f.SetValue(s, f.GetValue(from));

            if (from.JobMode != JobMode.OneJob) s.JobMode = from.JobMode;

            s.GroupsOff = from.GroupsOff;
            return s;
        }

        static string Plain(string s)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char ch in (s ?? "").ToUpperInvariant()) if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            return sb.ToString();
        }

        public static void ForgetLink(string dir, string playing)
        {
            try
            {
                string root = Path.Combine(dir, "accounts");
                if (!Directory.Exists(root)) return;
                foreach (var ini in Directory.GetFiles(root, "IdleMafiaBot.ini", SearchOption.AllDirectories))
                {
                    if (!string.IsNullOrEmpty(playing) && string.Equals(ini, Ini(dir, playing), StringComparison.OrdinalIgnoreCase)) continue;
                    var o = Settings.Load(ini);
                    if (o.Unreadable == null && (o.DiscordLink ?? "").Trim().Length > 0) o.Save(ini, true);
                }
            }
            catch (Exception) { }
        }

        public static string OwnerHint(string dir)
        {
            try
            {
                var files = Directory.GetFiles(dir, "profile-*.txt");
                if (files.Length != 1) return null;
                var p = Profile.Load(files[0]);
                return p != null && Plausible(p.Name) ? p.Name.Trim() : null;
            }
            catch (Exception) { return null; }
        }
    }
}
