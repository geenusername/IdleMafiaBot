using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace IdleMafiaBot
{

    static class LinuxUpdate
    {
        internal static string Url = "https://afkmacro.com/update-linux.json";
        static readonly Regex ShaRx = new Regex(@"SHA-?256\s+of\s+\W{0,3}IdleMafiaBot-linux-[0-9.]+\.zip\W{0,6}([0-9A-Fa-f]{64})(?![0-9A-Fa-f])", RegexOptions.IgnoreCase);

        public static Updater.Release Check()
        {
            return Parse(Encoding.UTF8.GetString(Updater.Get(Url, 1 << 20, false)));
        }

        internal static Updater.Release Parse(string json)
        {
            var r = Updater.Parse(json);
            if (r == null) throw new Exception("afkmacro.com had no version");
            if (r.ZipUrl == null || !Updater.AllowedHost(new Uri(r.ZipUrl))) throw new Exception("afkmacro.com had no Linux download");
            var s = ShaRx.Match(json);
            r.Sha256 = s.Success ? s.Groups[1].Value.ToUpperInvariant() : null;
            r.From = "afkmacro.com";
            return r;
        }

        public static string Install(Updater.Release r, string botDir, bool playing)
        {
            if (r == null || r.ZipUrl == null) return "the release has no download";
            if (r.Sha256 == null) return "the release doesn't say its fingerprint (SHA-256), so the download can't be checked";
            byte[] zip, sig;
            try { zip = Updater.Get(r.ZipUrl, 60 << 20, false); }
            catch (Exception e) { return "couldn't download it (" + e.Message + ")"; }
            try { sig = Updater.Get(r.ZipUrl + ".sig", 4096, false); }
            catch (Exception e) { return "couldn't download its signature (" + e.Message + ")"; }
            string into = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(botDir).TrimEnd('/')), "update");
            string error = Unpack(zip, sig, r.Sha256, Updater.PublicKey, into, r.Version);
            if (error != null) return error;
            try
            {
                var p = new ProcessStartInfo("setsid", "nohup sh \"" + Path.Combine(into, "update.sh") + "\" " + (playing ? "play" : "stopped"))
                    { UseShellExecute = false, WorkingDirectory = into };
                using (Process.Start(p)) { }
            }
            catch (Exception e) { return "couldn't start the update (" + e.Message + ")"; }
            return null;
        }

        internal static string Unpack(byte[] zip, byte[] sig, string sha256, string publicKeyXml, string into, Version want = null)
        {
            if (zip == null || zip.Length == 0) return "the download is empty";
            string got;
            using (var h = SHA256.Create()) got = string.Concat(h.ComputeHash(zip).Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
            if (!got.Equals(sha256 ?? "", StringComparison.OrdinalIgnoreCase)) return "the download isn't the one the release names (its fingerprint differs) - nothing was changed";
            if (!Updater.Signed(zip, sig, publicKeyXml)) return "the download's signature isn't the macro maker's - nothing was changed";
            try
            {
                if (Directory.Exists(into)) Directory.Delete(into, true);
                Directory.CreateDirectory(into);
                string root = Path.GetFullPath(into).TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
                using (var a = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
                {

                    var inst = a.Entries.FirstOrDefault(e =>
                    {
                        string f = e.FullName.Replace('\\', '/');
                        return (f == "install.sh" || f.EndsWith("/install.sh", StringComparison.Ordinal)) && f.Count(c => c == '/') <= 1;
                    });
                    if (inst == null) return "the download has no install.sh in it";
                    string top = inst.FullName.Replace('\\', '/');
                    top = top.Substring(0, top.Length - "install.sh".Length);
                    if (want != null)
                    {
                        var tv = Regex.Match(top, @"^IdleMafiaBot-linux-([0-9]+(?:\.[0-9]+){1,3})/$");
                        Version named;
                        if (!tv.Success || !Version.TryParse(tv.Groups[1].Value, out named) || !Updater.SameVersion(named, want))
                            return "the download is " + (tv.Success ? "version " + tv.Groups[1].Value : "not named for its version") + ", not the " + Updater.Short(want) + " the site names - nothing was changed";
                    }
                    long total = 0;
                    foreach (var e in a.Entries)
                    {
                        string n = e.FullName.Replace('\\', '/');
                        if (!n.StartsWith(top, StringComparison.Ordinal)) continue;
                        n = n.Substring(top.Length);
                        if (n.Length == 0) continue;
                        string to = Path.GetFullPath(Path.Combine(root, n.Replace('/', Path.DirectorySeparatorChar)));
                        if (!to.StartsWith(root, StringComparison.Ordinal)) return "the download has a file outside its folder - nothing was changed";
                        if (n.EndsWith("/", StringComparison.Ordinal)) { Directory.CreateDirectory(to); continue; }
                        total += e.Length;
                        if (total > 300L << 20) return "the download unpacks too big";
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        using (var s = e.Open())
                        using (var f = File.Create(to)) s.CopyTo(f);
                    }
                }
                foreach (var need in new[] { "install.sh", "update.sh", "IdleMafiaBot.exe" })
                    if (!File.Exists(Path.Combine(into, need))) return "the download has no " + need + " in it";
            }
            catch (Exception e)
            {
                try { Directory.Delete(into, true); } catch (Exception) { }
                return "couldn't unpack it (" + e.Message + ")";
            }
            return null;
        }
    }
}
