using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;

namespace IdleMafiaBot
{
    sealed class PlayerStats
    {
        public int Level = -1;
        public int PlaytimeSecs = -1;
        public string PlaytimeText = "";
        public long Respect = -1;
        public long FightWins = -1, FightLosses = -1, Defenses = -1, BossesBeaten = -1;
        public long JobsDone = -1, JobsMastered = -1, OpsDone = -1, Properties = -1;
        public double IncomePerHour = -1, CashBanked = -1;
        public long HeistsDone = -1, HeistAssists = -1, HeistSabotages = -1, CleanRuns = -1;
        public long UpgradeTries = -1, UpgradeWins = -1;
        public int Found;
        public DateTime At;

        public List<string> Lines()
        {
            var lines = new List<string>();
            if (Level > 0 || Respect >= 0 || PlaytimeSecs >= 0)
                lines.Add("Player: level " + (Level > 0 ? Level.ToString() : "?")
                    + (Respect >= 0 ? ", respect " + Respect.ToString("N0") : "")
                    + (PlaytimeSecs >= 0 ? ", playtime " + PlaytimeText : ""));

            if (FightWins >= 0 || FightLosses >= 0 || Defenses >= 0 || BossesBeaten >= 0)
                lines.Add("Combat: " + Parts(Part(FightWins, " fight wins"), Part(FightLosses, " fight losses"), Part(Defenses, " defenses"), Part(BossesBeaten, " bosses beaten")));
            if (JobsDone >= 0 || OpsDone >= 0 || Properties >= 0)
                lines.Add("Empire: " + Parts(JobsDone >= 0 ? JobsDone + " jobs" + (JobsMastered >= 0 ? " (" + JobsMastered + " mastered)" : "") : null,
                                             Part(OpsDone, " operations"), Part(Properties, " properties"),
                                             IncomePerHour >= 0 ? SafehouseInfo.Money(IncomePerHour) + "/hr" : null,
                                             CashBanked >= 0 ? SafehouseInfo.Money(CashBanked) + " banked" : null));
            if (HeistsDone >= 0 || HeistAssists >= 0)
                lines.Add("Heists: " + Parts(Part(HeistsDone, " done"), Part(HeistAssists, " assists"), Part(HeistSabotages, " sabotages"), Part(CleanRuns, " clean runs")));
            if (UpgradeTries >= 0)
                lines.Add("Upgrades: " + (UpgradeWins >= 0 ? UpgradeWins + " of " + UpgradeTries + " tries worked" : UpgradeTries + " tries"));
            return lines;
        }

        static string Part(long v, string label) { return v >= 0 ? v + label : null; }
        static string Parts(params string[] parts) { return string.Join(", ", parts.Where(p => p != null)); }
    }

    sealed partial class Game
    {
        public PlayerStats ReadPlayerStats()
        {
            var s = new PlayerStats();
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Check();
                bool slow = attempt > 0 || DateTime.UtcNow < slowUntil;
                using (var f = Capture())
                {
                    if (StatsTitle(f) != null) break;
                    if (DropdownLines(f) != null) { CloseMenu(f); continue; }
                    var at = FindMenuButton(f);

                    if (at.IsEmpty)
                    {

                        var dw = ReadDistrictWindow(f);
                        if (dw != null) { CloseDistrict(dw); continue; }

                        if (ReadAnimalsWindow(f) != null) { CloseAnimals(); continue; }
                        CloseTerritoryToasts(); Wait(1500); continue;
                    }

                    if (slow) { Check(); NoteLateFrame(); Win.SlowClick(at.X, at.Y); Wait(1200 + (FrameLag() > 0 ? 800 : 0)); }
                    else Click(at.X, at.Y, 900);
                }
                using (var f = Capture())
                {
                    var stats = DropdownStats(f);
                    if (stats == null) continue;
                    if (slow) PressSlow(stats.Text, stats.CenterX, stats.CenterY, 1200);
                    else Press(stats, 1200);
                }

                for (int look = 0; look < 2; look++)
                {
                    using (var f = Capture()) if (StatsTitle(f) != null || DropdownLines(f) == null) break;
                    Wait(1000);
                }
            }
            OcrLine title;
            using (var f = Capture()) title = StatsTitle(f);

            for (int look = 0; look < 2 && title == null; look++)
            {
                Wait(1000);
                using (var f = Capture()) title = StatsTitle(f);
            }
            if (title == null)
            {
                NoteFailure("the STATS panel didn't open");

                bool toasts;
                using (var f = Capture()) toasts = ToastsOver(f);
                if (toasts) log("(The game's notifications kept coming over the ☰ - the STATS panel is read again in 30 minutes.)");
                else Snapshot("stats not opened", 60);

                using (var f = Capture()) CloseOpenMenu(f);
                return s;
            }
            var seen = new HashSet<string>();
            for (int pass = 0; pass < 5; pass++)
            {
                Check();
                int before = s.Found;
                using (var f = Capture()) ReadStatsRows(f, s, seen, title);
                if (s.Found == before) break;
                using (var f = Capture())
                {
                    var v = ViewOf(f);
                    var p = v != null && v.Problem == null ? v.PagePoint(0.5, 0.5) : new Point(f.Width / 2, f.Height / 2);
                    Scroll(p.X, p.Y, -4);
                }
                Wait(600);
            }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Check();
                using (var f = Capture())
                {
                    title = StatsTitle(f);
                    if (title == null) break;
                    var close = StatsClose(f, title);

                    if (close.IsEmpty && attempt < 2 && CloseTerritoryToasts()) { Wait(1200); continue; }

                    if (close.IsEmpty && attempt < 2 && CloseTerritoryToast(f)) { Wait(1200); continue; }

                    if (close.IsEmpty && attempt < 2) { Wait(2000); continue; }

                    if (close.IsEmpty) { if (!ToastsOver(f)) Snapshot("stats no close mark", 60); break; }
                    Click(close.X, close.Y, 900);
                }
            }
            using (var f = Capture())
                if (StatsTitle(f) != null)
                {
                    NoteFailure("the STATS panel didn't close");
                    if (ToastsOver(f)) log("(The game's notifications kept coming over the STATS panel's close mark.)");
                    else Snapshot("stats not closed", 60);
                }
            if (s.Found > 0) s.At = DateTime.UtcNow;
            return s;
        }

        bool ToastsOver(Frame f) { string t; Rectangle b; return !TerritoryToastX(f, out t, out b, k => k.Length > 0).IsEmpty; }

        void CloseMenu(Frame f)
        {
            var v = ViewOf(f);
            double hs = v != null && v.Problem == null ? v.HeaderScale : Math.Max(0.6, f.Height / 1009.0);
            var at = FindMenuButton(f);
            if (!at.IsEmpty) Click(at.X, at.Y, 700);
        }

        internal static bool MenuOpen(Frame f) { return DropdownLines(f) != null; }

        internal bool CloseOpenMenu(Frame f)
        {
            if (!MenuOpen(f)) return false;
            var at = FindMenuButton(f);
            if (at.IsEmpty) return false;
            log("Closing the game's menu - it lay over the page");
            Click(at.X, at.Y, 700);
            return true;
        }

        static List<OcrLine> DropdownLines(Frame f)
        {
            var area = new Rectangle(f.Width / 2, 0, f.Width - f.Width / 2, f.Height);
            int scale = Math.Max(2, Math.Min(4, (int)Math.Ceiling(1100.0 / Math.Max(300, area.Height / 4))));
            var lines = Ocr.Read(f, area, scale, Prep.None);
            var want = new[] { "MAIL", "SETTINGS", "PLAYERS", "STATS", "UPDATES" };
            var found = lines.Where(l => want.Any(w => Parse.Key(l.Text) == Parse.Key(w))).ToList();
            return found.Count >= 3 ? found : null;
        }

        static OcrLine DropdownStats(Frame f)
        {
            var lines = DropdownLines(f);
            if (lines == null) return null;
            var stats = lines.FirstOrDefault(l => Parse.Key(l.Text) == Parse.Key("STATS"))
                ?? lines.FirstOrDefault(l => Parse.Key(l.Text).Contains(Parse.Key("STAT")));
            if (stats != null) return stats;

            int x0 = lines.Min(l => l.Box.X), x1 = lines.Max(l => l.Box.Right), h = lines.Max(l => l.Box.Height);
            var col = Rectangle.Intersect(Rectangle.FromLTRB(x0 - 2 * h, Math.Max(0, lines.Min(l => l.Box.Y) - h), x1 + 2 * h, lines.Max(l => l.Box.Bottom) + 4 * h),
                                          new Rectangle(0, 0, f.Width, f.Height));
            for (int scale = 3; scale >= 2 && stats == null; scale--)
                stats = Ocr.Read(f, col, scale, Prep.None).FirstOrDefault(l => Parse.Key(l.Text) == Parse.Key("STATS"));
            return stats;
        }

        static readonly string[] PanelRows = { "COMBAT", "Jobs fully", "Operations completed", "Properties owned", "Property income", "Total cash banked", "Heists completed", "Heist assists", "Clean runs", "Upgrade attempts" };

        internal static OcrLine StatsTitle(Frame f)
        {
            int scale = Math.Max(2, Math.Min(4, (int)Math.Ceiling(1000.0 / Math.Max(300, f.Height / 3))));
            var lines = Ocr.Read(f, new Rectangle(0, 0, f.Width, f.Height), scale, Prep.None);

            var upgrades = lines.Where(l => Parse.Has(l.Text, "YOUR UPGRADES")).ToList();

            var title = lines.OrderByDescending(l => l.Box.Height).FirstOrDefault(l => Parse.Has(l.Text, "YOUR STATS")
                                             && !upgrades.Any(u => Math.Abs(u.CenterY - l.CenterY) <= Math.Max(8, l.Box.Height) && u.Box.X > l.Box.Right));
            if (title != null) return title;

            return lines.OrderByDescending(l => l.Box.Height).FirstOrDefault(l => Regex.IsMatch(l.Text.Trim(), @"^YOUR\s*S[^\s]{0,4}$", RegexOptions.IgnoreCase)
                                             && PanelRows.Count(r => lines.Any(x => x.Box.Y > l.Box.Bottom && x.Box.Height < l.Box.Height && x.Box.X >= l.Box.X - l.Box.Height && Parse.Has(x.Text, r))) >= 3);
        }

        internal Point FindMenuButton(Frame f)
        {
            var v = ViewOf(f);
            double hs = v != null && v.Problem == null ? v.HeaderScale : Math.Max(0.6, f.Height / 1009.0);
            int top = 0, bottom = v != null && v.Problem == null ? v.Header.Bottom : (int)(100 * hs);
            int x0 = Math.Max(0, f.Width - (int)(100 * hs)), x1 = f.Width - 2;
            if (bottom <= top + 4 || x1 <= x0 + 4) return Point.Empty;

            var glyph = MenuGlyph(f, top, bottom, hs);
            return glyph;
        }

        static Point MenuGlyph(Frame f, int top, int bottom, double hs)
        {
            int x0 = Math.Max(0, f.Width - (int)(110 * hs)), x1 = f.Width - 2;
            int minRun = Math.Max(6, (int)(14 * hs)), maxRun = Math.Max(minRun + 4, (int)(40 * hs));
            var bands = new List<int[]>();
            for (int y = Math.Max(0, top); y < Math.Min(bottom, f.Height); y++)
            {
                int best = 0, bestAt = -1, run = 0;
                for (int x = x0; x <= x1; x++)
                {
                    var c = f.Pixel(x, y);
                    bool grey = c.R >= 150 && c.G >= 150 && c.B >= 150
                        && Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) <= 40;
                    bool gold = c.R >= 160 && c.G >= 120 && c.B <= 130 && c.R - c.B >= 70 && c.R >= c.G || EventOrange(c);
                    if (grey || gold) { if (++run > best) { best = run; bestAt = x; } }
                    else run = 0;
                }
                bool bar = best >= minRun && best <= maxRun;
                var last = bands.Count > 0 ? bands[bands.Count - 1] : null;
                if (bar && last != null && last[1] == y - 1 && Math.Abs(last[3] - bestAt) <= 3) last[1] = y;
                else if (bar) bands.Add(new[] { y, y, bestAt - best + 1, bestAt });
            }
            int maxThick = Math.Max(3, (int)(9 * hs));
            var bars = bands.Where(b => b[1] - b[0] + 1 <= maxThick).ToList();

            for (int i = 0; i + 2 < bars.Count; i++)
            {
                var a = bars[i];
                var row = bars.Skip(i).Where(b => Math.Abs(b[2] - a[2]) <= 3 && Math.Abs(b[3] - a[3]) <= 3).ToList();
                if (row.Count < 3) continue;
                var m = row[1]; var z = row[2];
                int g1 = (m[0] + m[1]) / 2 - (a[0] + a[1]) / 2, g2 = (z[0] + z[1]) / 2 - (m[0] + m[1]) / 2;

                if (g1 < Math.Max(4, (int)(6 * hs)) || g1 > (int)(15 * hs) + 2 || Math.Abs(g1 - g2) > 2) continue;
                int t1 = a[1] - a[0], t2 = m[1] - m[0], t3 = z[1] - z[0];
                if (Math.Max(t1, Math.Max(t2, t3)) - Math.Min(t1, Math.Min(t2, t3)) > Math.Max(2, (int)hs)) continue;

                if (!DarkBetween(f, a, m) || !DarkBetween(f, m, z)) continue;
                if (Math.Abs(a[2] - m[2]) > 3 || Math.Abs(m[2] - z[2]) > 3 || Math.Abs(a[3] - z[3]) > 3) continue;
                return new Point((m[2] + m[3]) / 2, (m[0] + m[1]) / 2);
            }
            return Point.Empty;
        }

        static bool DarkBetween(Frame f, int[] upper, int[] lower)
        {
            int dark = 0, all = 0;
            for (int y = upper[1] + 1; y < lower[0]; y++)
                for (int x = upper[2]; x <= upper[3]; x++)
                {
                    var c = f.Pixel(x, y);
                    all++;
                    bool grey = c.R >= 150 && c.G >= 150 && c.B >= 150 && Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) <= 40;
                    bool gold = c.R >= 160 && c.G >= 120 && c.B <= 130 && c.R - c.B >= 70 && c.R >= c.G || EventOrange(c);
                    if (!grey && !gold) dark++;
                }
            return all > 0 && dark * 4 >= all * 3;
        }

        internal static Point StatsClose(Frame f, OcrLine title)
        {
            int th = Math.Max(8, title.Box.Height);
            int x0 = title.Box.Right + 2 * th, y0 = Math.Max(0, title.Box.Y - th), y1 = Math.Min(f.Height, title.Box.Bottom + th);

            if (Bridge.On) { y0 = Math.Max(0, title.CenterY - th * 4 / 5); y1 = Math.Min(f.Height, title.CenterY + th * 4 / 5); }

            Func<Color, bool> light = c => c.R >= 130 && c.G >= 130 && c.B >= 130 && Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) <= 34;
            int minX = -1, maxX = -1;
            for (int x = Math.Max(x0, f.Width / 2); x < f.Width; x++)
            {
                bool any = false;
                for (int y = y0; y < y1 && !any; y++) any = light(f.Pixel(x, y));
                if (any) { if (minX < 0) minX = x; maxX = x; }
                else if (minX >= 0 && x - maxX > th / 2)
                {

                    if (maxX - minX < th / 3) { minX = maxX = -1; continue; }
                    break;
                }
            }
            if (maxX < 0 || maxX - minX > 4 * th || maxX - minX < th / 3) return Point.Empty;
            int minY = int.MaxValue, maxY = -1;
            for (int y = y0; y < y1; y++)
                for (int x = minX; x <= maxX; x++)
                    if (light(f.Pixel(x, y))) { minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }
            if (maxY < 0) return Point.Empty;
            return new Point((minX + maxX) / 2, (minY + maxY) / 2);
        }

        static readonly Tuple<string, string>[] StatLabels =
        {
            Tuple.Create("Level", "int"), Tuple.Create("Total playtime", "time"), Tuple.Create("Current respect", "int"),
            Tuple.Create("Fight wins", "int"), Tuple.Create("Fight losses", "int"), Tuple.Create("Successful defenses", "int"), Tuple.Create("Bosses defeated", "int"),
            Tuple.Create("Jobs completed", "int"), Tuple.Create("Jobs fully mastered", "int"), Tuple.Create("Operations completed", "int"),
            Tuple.Create("Properties owned", "int"), Tuple.Create("Property income per hour", "money"), Tuple.Create("Total cash banked", "money"),
            Tuple.Create("Heists completed", "int"), Tuple.Create("Heist assists", "int"), Tuple.Create("Heist sabotages", "int"), Tuple.Create("Clean runs", "int"),
            Tuple.Create("Upgrade attempts", "int"), Tuple.Create("Successful upgrades", "int"),
        };

        void ReadStatsRows(Frame f, PlayerStats s, HashSet<string> seen, OcrLine title)
        {

            int th = Math.Max(8, title.Box.Height);
            var close = StatsClose(f, title);
            int left = Math.Max(0, title.Box.X - 2 * th), edge = close.IsEmpty ? f.Width : Math.Min(f.Width, close.X + th);
            var area = new Rectangle(left, title.Box.Y, edge - left, f.Height - title.Box.Y);
            var lines = new List<OcrLine>();
            foreach (var t in new[] { Tuple.Create(2, Prep.None), Tuple.Create(3, Prep.None), Tuple.Create(2, Prep.WhiteText) })
                lines.AddRange(Ocr.Read(f, area, t.Item1, t.Item2));
            foreach (var kv in StatLabels)
            {
                string key = Parse.Key(kv.Item1);
                if (!seen.Add(key)) continue;
                var label = lines.Where(l => l.Box.X < left + (edge - left) * 62 / 100)
                    .OrderBy(l => l.Box.Y)
                    .FirstOrDefault(l => Parse.Key(l.Text) == key || Parse.Key(l.Text).StartsWith(key) || (key.Length > 8 && Parse.Key(l.Text).Contains(key)));
                if (label == null) { seen.Remove(key); continue; }
                int h = Math.Max(8, label.Box.Height);
                string row = label.Text;
                var right = lines.Where(l => l != label && Math.Abs(l.CenterY - label.CenterY) <= h && l.Box.X > label.Box.X)
                    .OrderByDescending(l => l.CenterX).FirstOrDefault();
                if (right != null) row += " " + right.Text;
                if (SetStat(s, kv.Item1, kv.Item2, row)) s.Found++;
                else seen.Remove(key);
            }
        }

        static bool SetStat(PlayerStats s, string label, string type, string row)
        {
            if (type == "money")
            {
                double v;
                if (!Parse.Money(row, out v)) return false;
                if (label == "Property income per hour") s.IncomePerHour = v;
                else s.CashBanked = v;
                return true;
            }
            if (type == "time")
            {
                int secs = PlaytimeSecs(row);
                if (secs < 0) return false;
                s.PlaytimeSecs = secs;
                s.PlaytimeText = ShortPlaytime(secs);
                return true;
            }
            var m = Regex.Match(row, @"([0-9][0-9,\.]*)\s*[^0-9]*$");
            if (!m.Success) m = Regex.Match(row, @"([0-9][0-9,\.]*)");
            if (!m.Success) return false;
            long n;
            if (!long.TryParse(m.Groups[1].Value.Replace(",", "").Replace(".", ""), out n)) return false;
            switch (label)
            {
                case "Level": if (n <= 0 || n > 10000) return false; s.Level = (int)n; return true;
                case "Current respect": s.Respect = n; return true;
                case "Fight wins": s.FightWins = n; return true;
                case "Fight losses": s.FightLosses = n; return true;
                case "Successful defenses": s.Defenses = n; return true;
                case "Bosses defeated": s.BossesBeaten = n; return true;
                case "Jobs completed": s.JobsDone = n; return true;
                case "Jobs fully mastered": s.JobsMastered = n; return true;
                case "Operations completed": s.OpsDone = n; return true;
                case "Properties owned": s.Properties = n; return true;
                case "Heists completed": s.HeistsDone = n; return true;
                case "Heist assists": s.HeistAssists = n; return true;
                case "Heist sabotages": s.HeistSabotages = n; return true;
                case "Clean runs": s.CleanRuns = n; return true;
                case "Upgrade attempts": s.UpgradeTries = n; return true;
                case "Successful upgrades": s.UpgradeWins = n; return true;
                default: return false;
            }
        }

        static int PlaytimeSecs(string row)
        {
            int total = 0;
            bool any = false;
            foreach (Match m in Regex.Matches(row ?? "", @"([0-9OoIlS]{1,4})\s*([dhmsDHMS])\b"))
            {
                int n;
                if (!int.TryParse(Parse.Digits(m.Groups[1].Value), out n)) continue;
                switch (m.Groups[2].Value.ToLowerInvariant())
                {
                    case "d": total += n * 86400; break;
                    case "h": total += n * 3600; break;
                    case "m": total += n * 60; break;
                    default: total += n; break;
                }
                any = true;
            }
            return any ? total : -1;
        }

        static string ShortPlaytime(int secs)
        {
            int d = secs / 86400, h = secs % 86400 / 3600, m = secs % 3600 / 60;
            return (d > 0 ? d + "d " : "") + (h > 0 || d > 0 ? h + "h " : "") + m + "m";
        }
    }
}
