using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;

namespace IdleMafiaBot
{

    sealed class FortifyResult
    {
        public int Energy, Gold;
        public bool NotOurs;
        public bool Failed;
        public bool EnergyFull, GoldFull;
    }

    sealed partial class Game
    {

        public static readonly string[] FortifyNames = { "Barricade", "Guard Posts", "Back-Alley Clinic", "Apartment Block" };

        const string GoldKeyRx = "^DONATE[GC]O[IO]?[DO][BO][AR]{1,2}S?$";

        static bool IsDonateGold(string text) { return Regex.IsMatch(Parse.Key(text), GoldKeyRx); }

        static readonly Regex DonateEnergyRx = new Regex(@"^\s*DONATE\s*([0-9OoIl|,.]+)\s*ENERGY\s*$", RegexOptions.IgnoreCase);
        static readonly Regex DonateGoldRx = new Regex(@"^\s*DONATE\s*([0-9OoIl|,.]+)\s*[GC]O[LI1|][DOo]\s*[BO]ARS?\s*$", RegexOptions.IgnoreCase);
        static readonly Regex DonateHaveRx = new Regex(@"You\s*have\s*([0-9OoIl|,.]+)\s*(energy|[GC]o[lI1|]d)", RegexOptions.IgnoreCase);
        static readonly Regex DonateNeededRx = new Regex(@"([0-9OoIl|,.]+)\s*more\s*(energy|[GC]o[lI1|]d)", RegexOptions.IgnoreCase);

        static int FortifyNumber(string s)
        {
            string d = Parse.Digits(s ?? "");
            int n;
            return d.Length > 0 && d.Length <= 7 && int.TryParse(d, out n) ? n : -1;
        }

        public FortifyResult Fortify(string city, string district, string first, int energy, bool gold)
        {
            var r = new FortifyResult();
            string[] names;
            int number = Districts.ByCity.TryGetValue(city ?? "", out names) ? Array.IndexOf(names, district) + 1 : 0;
            if (!OpenDistrict(city, number, district))
            {
                if (LastDistrictGone) r.NotOurs = true; else r.Failed = true;
                return r;
            }
            try
            {
                if (!OpenFortifyTab()) { r.Failed = true; return r; }
                var order = new[] { first }.Concat(FortifyNames.Where(n => n != first)).Where(n => FortifyNames.Contains(n)).ToList();
                if (energy > 0)
                {
                    bool roomSeen = false;
                    foreach (var n in order)
                    {
                        if (energy <= 0) break;
                        int gave = DonateTo(n, false, energy, ref roomSeen, r);
                        if (gave < 0) break;
                        energy -= gave;
                        r.Energy += gave;
                    }
                    r.EnergyFull = !roomSeen && !r.Failed;
                }
                if (gold)
                {
                    bool roomSeen = false;
                    LastHaveLeft = -1;
                    foreach (var n in order)
                    {
                        int gave = DonateTo(n, true, int.MaxValue, ref roomSeen, r);
                        if (gave < 0) break;
                        r.Gold += gave;

                        if (LastHaveLeft == 0) break;
                    }
                    r.GoldFull = !roomSeen && !r.Failed && LastHaveLeft != 0;
                }
                return r;
            }
            finally
            {
                CloseDonateWindow();
                CloseDistrict();
            }
        }

        int LastHaveLeft = -1;

        bool OpenFortifyTab()
        {
            for (int go = 0; go < 3; go++)
            {
                List<OcrLine> lines;
                using (var f = Capture()) lines = FortifyLines(f);
                if (lines.Count(l => Parse.Has(l.Text, "DONATE")) >= 2) return true;
                var tab = lines.Where(l => View.Distance(Parse.Key(l.Text), Parse.Key("FORTIFY")) <= 1).OrderBy(l => l.Box.Y).FirstOrDefault();
                if (tab == null) { Wait(700); continue; }
                Press(tab, 1500);
            }
            log("Fortify: the district's FORTIFY tab didn't open");
            Snapshot("fortify tab not open", 60);
            return false;
        }

        internal static List<OcrLine> FortifyLines(Frame f)
        {
            List<OcrLine> best = null;
            int bestScore = -1;
            for (int more = 0; more <= 2; more++)
            {
                var lines = Ocr.Read(f, BigPopupArea(f), PopupScale(f) + more, Prep.None);

                int score = lines.Count(l => Parse.Has(l.Text, "DONATE")) + FortifyNames.Count(n => lines.Any(l => View.Distance(Parse.Key(l.Text), Parse.Key(n)) <= 2));
                if (score > bestScore) { best = lines; bestScore = score; }
                if (bestScore >= 12) break;
            }
            return best;
        }

        internal bool FortifyCard(List<OcrLine> lines, string name, out OcrLine donateGold, out OcrLine donateEnergy)
        {
            bool gf, ef;
            return FortifyCard(lines, name, out donateGold, out donateEnergy, out gf, out ef);
        }

        static bool IsEnergyFull(string text) { return View.Distance(Parse.Key(text), Parse.Key("ENERGY FULL")) <= 2; }
        static bool IsGoldFull(string text) { return Regex.IsMatch(Parse.Key(text), "^[GC]O[IO]?[DO][BO][AR]{1,2}S?F[UV]I{2}$"); }

        internal bool FortifyCard(List<OcrLine> lines, string name, out OcrLine donateGold, out OcrLine donateEnergy, out bool goldFull, out bool energyFull)
        {
            donateGold = donateEnergy = null;
            goldFull = energyFull = false;
            var title = CardTitle(lines, name);
            if (title == null) return false;
            var titles = FortifyNames.Select(n => CardTitle(lines, n)).Where(t => t != null).ToList();
            int th = Math.Max(8, title.Box.Height);
            Func<OcrLine, bool> below = l => l.Box.Y > title.Box.Bottom && l.Box.Y - title.Box.Bottom < 16 * th && Math.Abs(l.CenterX - title.Box.X) <= 12 * th
                                             && NearestCardTitle(titles, l) == title;

            donateGold = lines.Where(l => below(l) && IsDonateGold(l.Text))
                              .OrderBy(l => Math.Abs(l.CenterX - title.Box.X)).FirstOrDefault();
            donateEnergy = lines.Where(l => below(l) && Parse.Key(l.Text) == Parse.Key("DONATE ENERGY"))
                                .OrderBy(l => Math.Abs(l.CenterX - title.Box.X)).FirstOrDefault();

            energyFull = donateEnergy == null && lines.Any(l => below(l) && IsEnergyFull(l.Text));
            goldFull = donateGold == null && lines.Any(l => below(l) && IsGoldFull(l.Text));
            return true;
        }

        static OcrLine CardTitle(List<OcrLine> lines, string name)
        {
            string k = Parse.Key(name), last = Parse.Key(name.Split(' ', '-').Last());
            return lines.Where(l => View.Distance(Parse.Key(l.Text), k) <= 2 || (last.Length >= 5 && Parse.Key(l.Text).EndsWith(last) && Parse.Key(l.Text).Length <= k.Length + 3))
                        .Where(l => !Parse.Has(l.Text, "LEVEL")).OrderBy(l => View.Distance(Parse.Key(l.Text), k)).FirstOrDefault();
        }

        static OcrLine NearestCardTitle(List<OcrLine> titles, OcrLine button)
        {
            OcrLine best = null;
            double bestD = double.MaxValue;
            foreach (var t in titles)
            {
                if (t.Box.Bottom >= button.Box.Y) continue;
                double d = Math.Abs(button.CenterX - t.Box.X) * 0.5 + (button.Box.Y - t.Box.Bottom);
                if (d < bestD) { bestD = d; best = t; }
            }
            return best;
        }

        internal sealed class DonateWindow
        {
            public OcrLine Title, Button, Minus10, Minus1, Plus1, Plus10;
            public int Amount = -1, Have = -1, Needed = -1;
            public bool Full;
        }

        internal DonateWindow ReadDonateWindow(Frame f, bool gold)
        {
            var lines = Ocr.Read(f, BigPopupArea(f), PopupScale(f), Prep.None);
            var w = new DonateWindow();
            string kind = "DONATEENERGY";

            w.Title = lines.Where(l => gold ? IsDonateGold(l.Text) : Parse.Key(l.Text) == kind).OrderByDescending(l => l.Box.Height).FirstOrDefault();
            var rx = gold ? DonateGoldRx : DonateEnergyRx;
            foreach (var l in lines)
            {
                var m = rx.Match(l.Text);
                if (m.Success) { w.Button = l; w.Amount = FortifyNumber(m.Groups[1].Value); }
                var h = DonateHaveRx.Match(l.Text);
                if (h.Success) w.Have = FortifyNumber(h.Groups[1].Value);
                var n = DonateNeededRx.Match(l.Text);
                if (n.Success) w.Needed = FortifyNumber(n.Groups[1].Value);
            }

            if (w.Title == null || !(w.Have >= 0 || w.Button != null || lines.Any(l => Parse.Has(l.Text, "taken back")))) return null;
            if (w.Button == null) return w;

            var max = lines.FirstOrDefault(l => Parse.Key(l.Text) == "MAX" && l.Box.Y < w.Button.Box.Y);
            if (max != null)
            {
                var row = lines.Where(l => Math.Abs(l.CenterY - max.CenterY) < max.Box.Height && l.Box.Right < max.Box.X).OrderBy(l => l.Box.X).ToList();
                Func<string, string> t = s => Regex.Replace(s ?? "", @"\s", "").Replace('\u2212', '-').Replace('\u2013', '-').Replace("I", "1").Replace("l", "1").Replace("O", "0").Replace("o", "0");
                foreach (var l in row)
                {
                    string s = t(l.Text);
                    if (s == "-10") w.Minus10 = l; else if (s == "-1") w.Minus1 = l; else if (s == "+1") w.Plus1 = l; else if (s == "+10") w.Plus10 = l;
                }

                if (row.Count == 5)
                {
                    w.Minus10 = w.Minus10 ?? row[0]; w.Minus1 = w.Minus1 ?? row[1]; w.Plus1 = w.Plus1 ?? row[3]; w.Plus10 = w.Plus10 ?? row[4];
                }
            }
            return w;
        }

        int DonateTo(string name, bool gold, int most, ref bool roomSeen, FortifyResult r)
        {
            string what = gold ? "gold bars" : "energy";
            List<OcrLine> lines;
            using (var f = Capture()) lines = FortifyLines(f);
            OcrLine bGold, bEnergy;
            bool goldFull, energyFull;
            if (!FortifyCard(lines, name, out bGold, out bEnergy, out goldFull, out energyFull))
            {
                log("Fortify: " + name + "'s card not found on the FORTIFY tab");
                Snapshot("fortify card not found", 60);
                return 0;
            }
            var b = gold ? bGold : bEnergy;

            if (b == null && (gold ? goldFull : energyFull)) return 0;
            if (b == null) { log("Fortify: " + name + "'s DONATE " + what.ToUpperInvariant() + " not found"); Snapshot("fortify card not found", 60); return 0; }
            PressFortify(b, gold ? GoldKeyRx : "^DONATEENERGY$", 1500);

            DonateWindow w = null;
            for (int look = 0; look < 4 && (w == null || w.Button == null || w.Needed < 0 || w.Have < 0); look++)
            {
                if (look > 0) Wait(600);
                DonateWindow seen;
                using (var f = Capture()) seen = ReadDonateWindow(f, gold);
                if (seen == null) continue;

                if (w != null)
                {
                    var older = seen.Button != null || w.Button == null ? w : seen;
                    var newer = older == w ? seen : w;
                    if (newer.Have < 0) newer.Have = older.Have;
                    if (newer.Needed < 0) newer.Needed = older.Needed;
                    seen = newer;
                }
                w = seen;
            }
            if (w == null) { log("Fortify: " + name + "'s DONATE " + what.ToUpperInvariant() + " window didn't open"); Snapshot("fortify donate window", 60); r.Failed = true; return -1; }
            LastHaveLeft = w.Have;
            if (w.Needed == 0 || w.Button == null && w.Have != 0)
            {

                if (w.Needed != 0) roomSeen = true;
                if (w.Button == null && w.Needed != 0) Snapshot("fortify donate window no button", 0, true);
                CloseDonateWindow();
                return 0;
            }
            if (w.Needed > 0) roomSeen = true;
            if (w.Have == 0 || w.Amount == 0) { CloseDonateWindow(); return 0; }
            if (w.Needed < 0)
            {

                log("Fortify: " + name + "'s \"more " + what + " needed\" didn't read - nothing given to it");
                Snapshot("fortify donate needed unread", 60);
                roomSeen = true;
                CloseDonateWindow();
                return 0;
            }

            int have = w.Have, needed = w.Needed;
            int target = Math.Min(Math.Min(most, have >= 0 ? have : w.Amount), needed);
            if (target <= 0 || w.Amount < 0) { CloseDonateWindow(); return 0; }

            for (int go = 0; go < 3 && w.Amount != target; go++)
            {
                int diff = w.Amount - target;
                if (diff > 0 && w.Minus10 != null && (w.Minus1 != null || w.Plus1 != null))
                {
                    if (w.Minus1 != null)
                    {

                        for (int i = 0; i < Math.Min(diff / 10, 200); i++) Press(w.Minus10, 120);
                        for (int i = 0; i < diff % 10; i++) Press(w.Minus1, 120);
                    }
                    else
                    {

                        int tens = (diff + 9) / 10, ones = tens * 10 - diff;
                        bool underLeast = w.Amount - tens * 10 < 1;
                        if (underLeast) tens = (w.Amount + 9) / 10;
                        for (int i = 0; i < Math.Min(tens, 200); i++) Press(w.Minus10, 120);
                        if (!underLeast) for (int i = 0; i < ones; i++) Press(w.Plus1, 120);
                    }
                }
                else if (diff < 0 && w.Plus1 != null)
                {
                    int up = -diff;
                    if (w.Plus10 != null) { for (int i = 0; i < Math.Min(up / 10, 200); i++) Press(w.Plus10, 120); up %= 10; }
                    for (int i = 0; i < Math.Min(up, 200); i++) Press(w.Plus1, 120);
                }
                else break;
                Wait(500);
                DonateWindow again;
                using (var f = Capture()) again = ReadDonateWindow(f, gold);
                if (again == null || again.Button == null) break;
                w = again;
            }
            if (w.Amount != target)
            {
                log("Fortify: " + name + "'s amount stayed at " + w.Amount + " " + what + " (wanted " + target + ") - nothing given");
                Snapshot("fortify amount not set", 60);
                CloseDonateWindow();
                r.Failed = true;
                return -1;
            }
            PressFortify(w.Button, gold ? "^DONATE[0-9OIS]+[GC]O[IO][DO][BO][AR]{1,2}S?$" : "^DONATE[0-9OIS]+ENERGY$", 2000);
            Snapshot("fortify after donate", 0, true);

            DonateWindow after = null;
            bool took = false;
            for (int look = 0; look < 2 && !took; look++)
            {
                if (look > 0) Wait(1500);
                int bar = -1;
                using (var f = Capture())
                {
                    after = ReadDonateWindow(f, gold);
                    if (!gold && after != null) bar = EnergyUnderWindow(f);
                }
                took = DonateTook(have, needed, target, after, bar);
            }
            if (!took && have >= 0 && after != null && after.Have >= 0)
            {
                log("Fortify: DONATE " + target + " " + what + " to " + name + " didn't take (you have " + after.Have + ")");
                Snapshot("fortify donate didn't take", 60);
                CloseDonateWindow();
                r.Failed = true;
                return -1;
            }
            LastHaveLeft = have >= 0 ? have - target : after != null && after.Have >= 0 ? after.Have : -1;
            log("Fortify: gave " + target + " " + what + " to " + name + " (" + Math.Max(0, needed - target) + " more needed for its next level)");
            CloseDonateWindow();
            return target;
        }

        internal int EnergyUnderWindow(Frame f)
        {
            var v = ViewOf(f);
            if (v.Problem != null || v.Energy == null) return -1;
            int cur, max;
            string raw;
            bool lost;
            if (!ReadBar(f, BarRow(v, v.Energy), View.ScaleFor(20 * v.HeaderScale), 10, -1, barMax[0], false, out cur, out max, out raw, out lost)) return -1;
            if (barMax[0] > 0 && max != barMax[0]) return -1;
            return Parse.Has(raw, "FULL") ? max : cur;
        }

        internal static bool DonateTook(int have, int needed, int target, DonateWindow after, int bar)
        {
            if (after == null || after.Have < 0 || have < 0) return true;
            if (after.Have <= have - target) return true;
            if (needed >= 0 && after.Needed >= 0 && after.Needed <= needed - target) return true;
            return bar >= 0 && bar <= have - target + 3;
        }

        void PressFortify(OcrLine b, string keyRx, int waitMs)
        {
            string k = Parse.Key(b.Text);
            if (!Regex.IsMatch(k, keyRx)) throw new NeverPressException(b.Text, "not a fortification's DONATE");
            if (OnlyNavigate) RefuseInCheck(b.Text);
            NotDisconnected();
            Click(b.CenterX, b.CenterY, waitMs);
        }

        internal static Point CloseMarkFor(Frame f, OcrLine title) { return CloseMark(f, title); }

        void CloseDonateWindow()
        {
            for (int go = 0; go < 2; go++)
            {
                DonateWindow w = null;
                using (var f = Capture())
                {
                    w = ReadDonateWindow(f, false) ?? ReadDonateWindow(f, true);
                    if (w == null || w.Title == null) return;
                    var x = CloseMark(f, w.Title);
                    if (x.IsEmpty) { Snapshot("fortify donate window no close", 60); return; }
                    Click(x.X, x.Y, 900);
                }
            }
        }
    }
}
