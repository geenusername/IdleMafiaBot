using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace IdleMafiaBot
{

    sealed partial class Bot
    {
        internal static string MinVersionUrl = "https://afkmacro.com/min-version.json";
        internal static string MinVersionGitHubUrl = "https://raw.githubusercontent.com/geenusername/IdleMafiaBot/main/min-version.json";
        const int MinVersionGraceDays = 3;
        DateTime nextVersionGate;

        static readonly Regex MinRx = new Regex("\"min\"\\s*:\\s*\"v?([0-9]+(?:\\.[0-9]+){1,3})\"");

        internal static Version MinVersionIn(string json)
        {
            var m = MinRx.Match(json ?? "");
            Version v;
            return m.Success && Version.TryParse(m.Groups[1].Value, out v) ? v : null;
        }

        internal static string VersionHeld(string answer, DateTime lastOk, DateTime now, Version mine)
        {
            if (answer != null)
            {
                var min = MinVersionIn(answer);
                if (min == null || mine >= min) return null;
                return "This version (" + Updater.Short(mine) + ") is too old to play. Update to " + Updater.Short(min) + " or newer with Settings, Check for updates, or from afkmacro.com";
            }
            if (lastOk == DateTime.MinValue || now - lastOk <= TimeSpan.FromDays(MinVersionGraceDays)) return null;
            return "The macro couldn't reach afkmacro.com or GitHub for " + MinVersionGraceDays + " days to check its version. Check your internet, or turn off the VPN, ad blocker or DNS filter that blocks them, and press Start again";
        }

        internal static string MinVersionAnswer(Func<string, string> get)
        {
            foreach (string url in new[] { MinVersionUrl, MinVersionGitHubUrl })
            {
                try { return get(url) ?? ""; }
                catch (Exception e) { if (e.Message.Contains("answered 404")) return ""; }
            }
            return null;
        }

        string VersionGate()
        {
            var now = DateTime.UtcNow;
            nextVersionGate = now.AddHours(6);
            string answer = MinVersionAnswer(u => Encoding.UTF8.GetString(Updater.Get(u, 1 << 16, false)));
            DateTime lastOk;
            if (!DateTime.TryParse(S.VersionOkAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out lastOk)) lastOk = DateTime.MinValue;
            if (answer != null) { S.VersionOkAt = now.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture); SaveSettings(); }

            else if (lastOk == DateTime.MinValue) { S.VersionOkAt = now.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture); SaveSettings(); lastOk = now; }
            return VersionHeld(answer, lastOk, now, Version.Parse(Program.Version));
        }
    }
}
