using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace IdleMafiaBot
{

    sealed class VaultCard
    {
        public OcrLine Title, CashTab, GoldTab, Donate, Total;
        public bool CashChosen, GoldChosen;
        public bool GoldButton;
        public Rectangle Box;
        public Point BoxAt;
        public string Placeholder = "";
        public double TotalCash = -1;
        public long TotalGold = -1;

        public bool Whole { get { return Title != null && CashTab != null && GoldTab != null && Donate != null && !Box.IsEmpty; } }

        public bool Shows(bool gold) { return gold ? GoldChosen && !CashChosen && GoldButton : CashChosen && !GoldChosen && !GoldButton; }

        public string Missing()
        {
            var m = new List<string>();
            if (Title == null) m.Add("FAMILY VAULT");
            if (Donate == null) m.Add("DONATE");
            if (CashTab == null || GoldTab == null) m.Add("the CASH and GOLD BARS tabs");
            if (Donate != null && Box.IsEmpty) m.Add("the box");
            return m.Count == 0 ? "" : string.Join(", ", m) + " not read";
        }
    }

    sealed class VaultResult
    {
        public bool Pressed;
        public bool Confirmed;
        public bool Refused;
        public bool NotTaken;
        public string Why = "";
        public string Toast;
        public string Proof = "";
    }

    sealed partial class Game
    {
        const string VaultGoldRx = "^DONATE[GC]O[IO][DO]$";

        const string VaultGoldTabRx = "^[GC]O[IO][DO]([BO]ARS)?$";

        static readonly Regex VaultTotalRx = new Regex(@"(?:nated|have)\s*(\$\s?[0-9OoIlS][0-9OoIlS.,]*\s?[KMBT]?)\s*and\s*([0-9OoIlS][0-9OoIlS,]*)\s*[GC][a-z0-9|]{1,3}\s*Bars", RegexOptions.IgnoreCase);
        static readonly Regex VaultToastCashRx = new Regex(@"donated\s*(\$\s?[0-9OoIlS][0-9OoIlS.,]*\s?[KMBT]?)", RegexOptions.IgnoreCase);
        static readonly Regex VaultToastGoldRx = new Regex(@"donated\s*([0-9OoIlS][0-9OoIlS,]*)\s*[GC]o[lI1|]d", RegexOptions.IgnoreCase);

        internal static bool VaultTotals(string text, out double cash, out long gold)
        {
            cash = -1;
            gold = -1;
            var m = VaultTotalRx.Match(text ?? "");
            double c;
            long g;
            if (!m.Success || !Parse.Money(Regex.Replace(m.Groups[1].Value, @"\s", ""), out c) || !long.TryParse(Parse.Digits(m.Groups[2].Value), out g)) return false;
            cash = c;
            gold = g;
            return true;
        }

        internal static bool VaultToast(string text, out double cash, out long gold)
        {
            cash = -1;
            gold = -1;
            if (text == null || !Parse.Has(text, "DONATED") || !Parse.Has(text, "VAULT") || Parse.Has(text, "IN TOTAL")) return false;
            var m = VaultToastCashRx.Match(text);
            double c;
            if (m.Success && Parse.Money(Regex.Replace(m.Groups[1].Value, @"\s", ""), out c)) { cash = c; return true; }
            m = VaultToastGoldRx.Match(text);
            long g;
            if (m.Success && long.TryParse(Parse.Digits(m.Groups[1].Value), out g)) gold = g;
            return true;
        }

        internal static bool VaultCashSays(double shown, long amount) { return shown > 0 && amount > 0 && Math.Abs(shown - amount) <= amount * 0.006 + 1; }

        internal static bool VaultRefused(string toast)
        {
            return toast != null && Refused(toast) && !Parse.Has(toast, "DONATED")
                && (Parse.Has(toast, "CASH") || Parse.Has(toast, "GOLD") || Parse.Has(toast, "DONAT") || Parse.Has(toast, "VAULT") || Parse.Has(toast, "AFFORD") || Parse.Has(toast, "AMOUNT"));
        }

        internal VaultCard ReadVaultCard(Frame f)
        {
            var p = PageArea(f);
            int s = PageScale(f);
            VaultCard best = null;
            foreach (int z in new[] { s, s + 1 })
            {
                var c = VaultCardIn(f, Ocr.Read(f, p, z, Prep.None));
                if (c == null) continue;
                int score = (c.Whole ? 10 : 0) + (c.Total != null ? 1 : 0) + (c.CashChosen || c.GoldChosen ? 1 : 0);
                int bestScore = best == null ? -1 : (best.Whole ? 10 : 0) + (best.Total != null ? 1 : 0) + (best.CashChosen || best.GoldChosen ? 1 : 0);
                if (score > bestScore) best = c;
                if (score >= 12) break;
            }

            if (best != null && best.Whole && best.Total == null)
            {
                int h = Math.Max(8, best.Donate.Box.Height);
                var under = Rectangle.Intersect(Rectangle.FromLTRB(best.Box.X - 2 * h, best.Donate.Box.Bottom + h / 2, best.Donate.Box.Right + 2 * h, best.Donate.Box.Bottom + 5 * h), new Rectangle(0, 0, f.Width, f.Height));
                if (under.Width > 20 && under.Height > 8)
                    foreach (var t in new[] { Tuple.Create(s + 1, Prep.None), Tuple.Create(s + 1, Prep.Contrast), Tuple.Create(s + 2, Prep.Contrast), Tuple.Create(s + 2, Prep.None) })
                    {
                        var line = Ocr.Read(f, under, t.Item1, t.Item2).FirstOrDefault(l => VaultTotals(l.Text, out best.TotalCash, out best.TotalGold));
                        if (line != null) { best.Total = line; break; }
                    }
            }
            return best;
        }

        internal static VaultCard VaultCardIn(Frame f, List<OcrLine> lines)
        {
            string tk = Parse.Key("FAMILY VAULT");
            var title = lines.Where(l => { string k = Parse.Key(l.Text); return k.StartsWith(tk) && k.Length <= tk.Length + 2; }).OrderBy(l => l.Box.Y).FirstOrDefault();
            if (title == null) return null;
            var c = new VaultCard { Title = title };
            int h = Math.Max(8, title.Box.Height);

            Func<OcrLine, bool> inCard = l => l.Box.X >= title.Box.X - 2 * h && l.Box.Y > title.Box.Bottom && l.Box.Y < title.Box.Bottom + 20 * h;
            c.Donate = lines.Where(l => inCard(l) && (Parse.Key(l.Text) == "DONATE" || Regex.IsMatch(Parse.Key(l.Text), VaultGoldRx))).OrderBy(l => l.Box.Y).FirstOrDefault();
            if (c.Donate == null) return c;
            c.GoldButton = Regex.IsMatch(Parse.Key(c.Donate.Text), VaultGoldRx);
            int dh = Math.Max(8, c.Donate.Box.Height);

            Func<OcrLine, bool> tabRow = l => inCard(l) && l.CenterY < c.Donate.CenterY - dh / 2 && l.CenterY > c.Donate.CenterY - 6 * dh;
            c.CashTab = lines.Where(l => tabRow(l) && Parse.Key(l.Text) == "CASH").OrderByDescending(l => l.CenterY).FirstOrDefault();
            c.GoldTab = lines.Where(l => tabRow(l) && Regex.IsMatch(Parse.Key(l.Text), VaultGoldTabRx)).OrderByDescending(l => l.CenterY).FirstOrDefault();
            if (c.CashTab != null && c.GoldTab != null && (Math.Abs(c.CashTab.CenterY - c.GoldTab.CenterY) > dh || c.GoldTab.Box.X <= c.CashTab.Box.Right))
                c.CashTab = c.GoldTab = null;
            if (c.CashTab != null && c.GoldTab != null)
            {
                c.CashChosen = TabChosen(f, c.CashTab, dh, 1, c.GoldTab.Box.X);
                c.GoldChosen = TabChosen(f, c.GoldTab, dh, -1, c.CashTab.Box.Right);
            }

            int edge = GoldLeftEdge(f, c.Donate, dh);
            if (edge > 0 && c.CashTab != null)
            {
                var box = Rectangle.FromLTRB(c.CashTab.Box.X - 2 * dh, c.Donate.CenterY - dh * 13 / 10, edge - dh, c.Donate.CenterY + dh * 13 / 10);
                var at = new Point(box.Right - dh, c.Donate.CenterY);

                if (box.Width > 6 * dh && BoxFace(f, at.X, at.Y) && BoxFace(f, at.X - dh / 2, at.Y) && BoxFace(f, at.X, at.Y - dh / 2) && BoxFace(f, at.X, at.Y + dh / 2))
                {

                    int left = at.X;
                    while (left - 1 > box.Left - 3 * dh && BoxFace(f, left - 1, box.Top + 1)) left--;
                    if (left < box.Left) box = Rectangle.FromLTRB(left + 1, box.Top, box.Right, box.Bottom);
                    c.Box = box;
                    c.BoxAt = at;
                    c.Placeholder = string.Join(" ", lines.Where(l => box.Contains(l.CenterX, l.CenterY)).OrderBy(l => l.Box.X).Select(l => l.Text)).Trim();
                }
            }

            if (Parse.Has(c.Placeholder, "TO DONATE"))
            {
                bool goldWords = Regex.IsMatch(Parse.Key(c.Placeholder), "^[GC]O[IO][DO]");
                if (goldWords) c.CashChosen = false; else c.GoldChosen = false;
            }
            c.Total = lines.Where(l => l.Box.Y > c.Donate.Box.Bottom && l.Box.Y < c.Donate.Box.Bottom + 5 * dh && l.Box.X >= title.Box.X - 2 * h && VaultTotals(l.Text, out c.TotalCash, out c.TotalGold)).FirstOrDefault();
            return c;
        }

        static bool TabChosen(Frame f, OcrLine label, int h, int dir, int stop)
        {
            int y = label.CenterY;
            int x0 = dir > 0 ? label.Box.Right + 1 : label.Box.X - 1;
            for (int i = 0; i < 4 * h; i++)
            {
                int x = x0 + dir * i;
                if (x < 1 || x >= f.Width - 1 || (dir > 0 ? x >= stop : x <= stop)) break;
                if (GoldIsh(f, x, y)) return true;
                if (FrameGrey(f.Pixel(x, y)) && FrameGrey(f.Pixel(x, Math.Max(0, y - h / 2)))) return false;
            }
            return false;
        }

        static bool FrameGrey(Color c) { return c.R >= 48 && c.R <= 66 && Math.Abs(c.R - c.G) <= 4 && Math.Abs(c.B - c.R) <= 6 || EventEdge(c); }

        static bool BoxFace(Frame f, int x, int y)
        {
            if (x < 0 || y < 0 || x >= f.Width || y >= f.Height) return false;
            var c = f.Pixel(x, y);
            return Math.Max(c.R, Math.Max(c.G, c.B)) <= 30 && Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) <= 8;
        }

        static int GoldLeftEdge(Frame f, OcrLine label, int h)
        {

            int y = label.CenterY, lastGold = -1, miss = 0;
            for (int x = label.Box.X - 1; x > Math.Max(0, label.Box.X - 8 * h); x--)
            {
                if (GoldIsh(f, x, y) || GoldIsh(f, x, y - h / 2)) { lastGold = x; miss = 0; }
                else if (lastGold > 0 && ++miss >= 3) break;
            }
            return lastGold;
        }

        VaultCard FindVaultCard(out bool rolled)
        {
            rolled = false;
            VaultCard c;
            using (var f = Capture()) c = ReadVaultCard(f);

            for (int go = 0; go < 4 && (c == null || !c.Whole) && (go < 2 || c == null); go++)
            {

                if (c != null) Scroll(c.Title.CenterX, c.Title.CenterY, -2); else ScrollPage(0.3, -ListNotches(4));
                rolled = true;
                Wait(600);
                using (var f = Capture()) c = ReadVaultCard(f);
            }
            return c;
        }

        public VaultResult DonateVault(bool gold, long amount, Action beforePress)
        {
            var r = new VaultResult();
            if (amount < 1) { r.Why = "no amount"; return r; }
            bool rolled;
            var c = FindVaultCard(out rolled);
            try
            {
                if (c == null || !c.Whole)
                {
                    r.Why = c == null ? "the FAMILY VAULT card wasn't found on OVERVIEW" : "the FAMILY VAULT card didn't read (" + c.Missing() + ")";
                    Snapshot("family vault card not read", 60);
                    return r;
                }

                for (int go = 0; go < 2 && !c.Shows(gold); go++)
                {
                    PressVault(gold ? c.GoldTab : c.CashTab, gold ? VaultGoldTabRx : "^CASH$", 900);
                    using (var f = Capture()) c = ReadVaultCard(f);
                    if (c == null || !c.Whole) { r.Why = "the FAMILY VAULT card didn't read after its " + (gold ? "GOLD BARS" : "CASH") + " tab"; Snapshot("family vault card not read", 60); return r; }
                }
                if (!c.Shows(gold))
                {
                    r.Why = "the " + (gold ? "GOLD BARS" : "CASH") + " tab didn't open (the button reads \"" + c.Donate.Text + "\")";
                    Snapshot("family vault tab not chosen", 60);
                    return r;
                }
                double totalCash = c.TotalCash;
                long totalGold = c.TotalGold;
                Header before;
                List<string> reads;
                using (var f = Capture())
                {
                    before = ReadHeader(f);
                    reads = AmountBoxReads(f, c.Box);
                }

                Func<string, bool> boxOk = t => Parse.Has(t, "DONAT") || Parse.Has(t, "NATE") || AmountNumber(t) >= 0 || AmountShort(t);
                if (reads.Count > 0 && !reads.Any(boxOk))
                {
                    r.Why = "the box held \"" + reads[0] + "\"";
                    Snapshot("family vault box", 60);
                    return r;
                }
                if (OnlyNavigate) RefuseInCheck("to donate");
                CheckForPurchaseWindow();
                NotDisconnected();

                Click(c.BoxAt.X, c.BoxAt.Y, 300);
                Check();
                string digits = amount.ToString(CultureInfo.InvariantCulture);
                Win.TypeKeys(new string('\b', 20) + digits);
                Wait(400);

                VaultCard again;
                using (var f = Capture())
                {
                    again = ReadVaultCard(f);
                    reads = again != null && again.Whole ? AmountBoxReads(f, again.Box) : new List<string>();
                }
                int h = Math.Max(8, c.Donate.Box.Height);
                string why = again == null || !again.Whole ? "the card didn't read again after typing"
                           : !again.Shows(gold) ? "the " + (gold ? "GOLD BARS" : "CASH") + " tab wasn't chosen any more"
                           : Math.Abs(again.Donate.CenterX - c.Donate.CenterX) > h || Math.Abs(again.Donate.CenterY - c.Donate.CenterY) > h ? "DONATE moved after typing"
                           : !AmountShows(reads, amount) ? "the box read " + (reads.Count > 0 ? "\"" + string.Join("\" / \"", reads.Distinct().Take(3)) + "\"" : "nothing") + ", not " + digits
                           : null;
                if (why != null)
                {
                    r.Why = why;
                    Snapshot("family vault amount not typed", 60);

                    if (again != null && again.Whole) { Click(again.BoxAt.X, again.BoxAt.Y, 200); Win.TypeKeys(new string('\b', 20)); }
                    return r;
                }
                if (again.Donate.Box.X < again.Title.Box.X - 2 * h || again.Donate.Box.Y <= again.Title.Box.Bottom) throw new NeverPressException(again.Donate.Text, "not inside the family vault's card");
                if (beforePress != null) beforePress();
                r.Pressed = true;
                PressVault(again.Donate, gold ? VaultGoldRx : "^DONATE$", 300);

                string toast = ReadToast(3000, t => Parse.Has(t, "DONATED") || VaultRefused(t), true);
                r.Toast = toast == null ? null : toast.Trim();
                double tc;
                long tg;
                if (VaultToast(toast, out tc, out tg))
                {
                    if (gold ? tg == amount : VaultCashSays(tc, amount)) { r.Confirmed = true; r.Proof = "the game said \"" + r.Toast + "\""; }
                    else if (gold ? tg < 0 : tc < 0) { r.Confirmed = true; r.Proof = "the game said \"" + r.Toast + "\" (its amount not read)"; }
                    else r.Proof = "the game said \"" + r.Toast + "\", not " + (gold ? digits + " gold bars" : SafehouseInfo.Money(amount));
                }

                if (!r.Confirmed)
                {
                    Wait(800);
                    VaultCard after;
                    Header now;
                    using (var f = Capture()) { after = ReadVaultCard(f); now = ReadHeader(f); }
                    if (after != null && gold && totalGold >= 0 && after.TotalGold >= totalGold + amount) { r.Confirmed = true; r.Proof = "the total went from " + totalGold + " to " + after.TotalGold + " gold bars"; }
                    else if (after != null && !gold && totalCash >= 0 && after.TotalCash > totalCash) { r.Confirmed = true; r.Proof = "the total went from " + SafehouseInfo.Money(totalCash) + " to " + SafehouseInfo.Money(after.TotalCash); }
                    else if (!gold && before.Cash >= 0 && now.Cash >= 0 && before.Cash - now.Cash >= amount * 0.5) { r.Confirmed = true; r.Proof = "the cash on hand went from " + SafehouseInfo.Money(before.Cash) + " to " + SafehouseInfo.Money(now.Cash); }
                    else if (VaultRefused(toast) && after != null && (gold ? totalGold >= 0 && after.TotalGold == totalGold : totalCash >= 0 && after.TotalCash == totalCash)) r.Refused = true;

                    else if (!gold && toast == null && before.Cash >= 0 && now.Cash >= 0 && amount >= before.Cash * 0.2 && before.Cash - now.Cash < amount * 0.5)
                    {
                        Wait(2500);
                        Header later;
                        using (var f = Capture()) later = ReadHeader(f);
                        if (later.Cash >= 0 && before.Cash - later.Cash >= amount * 0.5) { r.Confirmed = true; r.Proof = "the cash on hand went from " + SafehouseInfo.Money(before.Cash) + " to " + SafehouseInfo.Money(later.Cash); }
                        else if (later.Cash >= 0 && (after == null || totalCash < 0 || after.TotalCash <= totalCash)) { r.NotTaken = true; r.Proof = "the cash on hand still " + SafehouseInfo.Money(later.Cash); }
                    }
                }
                return r;
            }
            finally
            {
                if (rolled && c != null && c.Title != null) { Scroll(c.Title.CenterX, c.Title.CenterY, 10); Wait(300); }
            }
        }

        void PressVault(OcrLine b, string keyRx, int waitMs)
        {
            if (b == null || !Regex.IsMatch(Parse.Key(b.Text), keyRx)) throw new NeverPressException(b == null ? "" : b.Text, "not the family vault's own button");
            if (OnlyNavigate) RefuseInCheck(b.Text);
            CheckForPurchaseWindow();
            NotDisconnected();
            Click(b.CenterX, b.CenterY, waitMs);
        }
    }
}
