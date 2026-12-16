using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;

namespace IdleMafiaBot
{

    public sealed class HeistOffer
    {
        public string Name = "";
        public int Level = -1, Energy = -1, Helps = -1, Minutes = -1;
        public double Stake = -1;
        public OcrLine Start;
        public bool Short;
        public override string ToString()
        {
            return Name + " (stake " + SafehouseInfo.Money(Stake) + ", " + Energy + " energy, needs " + Helps + " helps" + (Minutes > 0 ? " in " + Minutes + " min" : "") + ")";
        }
    }

    sealed partial class Game
    {

        public static readonly string[] HeistNames = { "Corner Store Smash", "Armored Truck Ambush", "Museum After Dark", "Grand Vault of Caldera",
                                                       "The Sterling Bullion Run", "The Vault of the First Oath", "The Cistern Vault" };

        public static readonly double[] HeistStakes = { 1e4, 5e4, 4e5, 5e6, 6e7, 4e8, 1.5e9 };

        public static readonly int[] HeistEnergies = { 25, 35, 50, 70, 90, 110, 130 };

        static readonly Regex StakeWordRx = new Regex(@"\bSTAKE\b", RegexOptions.IgnoreCase);
        static readonly Regex StakeRx = new Regex(@"STAKE\s*\$\s?([0-9OoIl][0-9OoIl,.]*\s?[KMBT]?)", RegexOptions.IgnoreCase);
        static readonly Regex OfferEnergyRx = new Regex(@"([0-9OoIl]{1,3})\s*ENERGY", RegexOptions.IgnoreCase);
        static readonly Regex OfferHelpsRx = new Regex(@"NEEDS\s*([0-9OoIl]{1,3})\s*HELPS?", RegexOptions.IgnoreCase);
        static readonly Regex OfferLevelRx = new Regex(@"^\s*LEVEL\s*([0-9OoIl]{1,3})\s*$", RegexOptions.IgnoreCase);
        static readonly Regex NeedsStakeRx = new Regex(@"^\s*NEEDS\s*[$S]\s?[0-9]", RegexOptions.IgnoreCase);

        public OcrLine NoActiveHeist(Frame f)
        {
            var area = PageArea(f);
            var lines = Ocr.Read(f, area, PageScale(f), Prep.None);
            if (!lines.Any(l => Parse.Has(l.Text, "NO ACTIVE HEIST"))) return null;
            return lines.FirstOrDefault(l => Parse.Key(l.Text) == "STARTAHEIST" && l.CenterX > area.Left + area.Width * 0.6 && l.CenterY < area.Top + area.Height * 0.4);
        }

        public string OwnHeistWords(Frame f)
        {
            return string.Join(" | ", OwnHeistPanel(f).Select(l => l.Text.Trim()));
        }

        static OcrLine HeistBoardLine(List<OcrLine> lines, Rectangle area)
        {
            return lines.FirstOrDefault(l => Parse.Has(l.Text, "HEIST BOARD"))
                ?? lines.FirstOrDefault(l => Parse.Key(l.Text).EndsWith("BOARD") && Parse.Key(l.Text).Length <= 9 && l.Box.X < area.Left + area.Width / 8);
        }

        List<OcrLine> OwnHeistPanel(Frame f)
        {
            var area = PageArea(f);
            var lines = Ocr.Read(f, area, PageScale(f), Prep.None);
            var board = HeistBoardLine(lines, area);
            int bottom = board != null ? board.Box.Y : area.Top + (int)(area.Height * 0.4);
            return lines.Where(l => l.CenterY < bottom && l.CenterY > area.Top + area.Height * 0.08).OrderBy(l => l.Box.Y).ThenBy(l => l.Box.X).ToList();
        }

        public OcrLine CollectTheTake(Frame f, out string heist, out string haul)
        {
            heist = haul = "";
            var area = PageArea(f);
            var lines = Ocr.Read(f, area, PageScale(f), Prep.None);
            var board = HeistBoardLine(lines, area);
            int bottom = board != null ? board.Box.Y : area.Top + (int)(area.Height * 0.4);
            var panel = lines.Where(l => l.CenterY < bottom).ToList();
            var paid = panel.FirstOrDefault(l => Parse.Has(l.Text, "PAID OFF"));
            if (paid == null) return null;
            int h = Math.Max(8, paid.Box.Height);

            foreach (var top in panel.Where(l => Parse.Key(l.Text) == Parse.Key("COLLECT THE")).ToList())
            {
                int th = Math.Max(8, top.Box.Height);
                var under = panel.FirstOrDefault(u => Parse.Key(u.Text) == Parse.Key("TAKE") && u.Box.Y > top.Box.Bottom - 2 && u.Box.Y - top.Box.Bottom < th && Math.Abs(u.CenterX - top.CenterX) < 2 * th);
                if (under != null) panel.Add(new OcrLine { Text = "COLLECT THE TAKE", Box = Rectangle.Union(top.Box, under.Box) });
            }
            var button = panel.FirstOrDefault(l => Parse.Key(l.Text) == Parse.Key("COLLECT THE TAKE") && l.Box.X > paid.Box.Right && Math.Abs(l.CenterY - paid.CenterY) < 6 * h
                                                   && GoldIsh(f, l.Box.X - Math.Max(4, h / 2), l.CenterY));
            if (button == null) return null;
            var name = panel.Where(l => l.Box.Bottom <= paid.Box.Y + h / 3 && paid.Box.Y - l.Box.Bottom < 3 * h && Math.Abs(l.Box.X - paid.Box.X) < 3 * h).OrderByDescending(l => l.Box.Bottom).FirstOrDefault();
            if (name != null) heist = name.Text.Trim();
            haul = string.Join(", ", panel.Where(l => l.Box.Y > paid.Box.Bottom && l.Box.Right < button.Box.X && (l.Text.TrimStart().StartsWith("+") || Parse.Has(l.Text, "DUFFEL") || Parse.Has(l.Text, "GOLD BAR")))
                                         .OrderBy(l => l.Box.X).Select(l => l.Text.Trim()));
            return button;
        }

        public void PressCollectTheTake(OcrLine button)
        {
            if (button == null || Parse.Key(button.Text) != Parse.Key("COLLECT THE TAKE")) throw new NeverPressException(button == null ? "" : button.Text, "not a paid-off heist's COLLECT THE TAKE");
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(button.Text);
            Click(button.CenterX, button.CenterY, 1500);
        }

        public OcrLine HeistFailedDismiss(Frame f, out string heist, out string how)
        {
            heist = how = "";
            var area = PageArea(f);
            var lines = Ocr.Read(f, area, PageScale(f), Prep.None);
            var board = HeistBoardLine(lines, area);
            if (board == null) return null;
            var panel = lines.Where(l => l.CenterY < board.Box.Y).ToList();
            var failed = panel.FirstOrDefault(l => Regex.IsMatch(l.Text, @"^\s*FAILED\b", RegexOptions.IgnoreCase));
            var lost = panel.FirstOrDefault(l => Parse.Has(l.Text, "STAKE IS LOST"));
            if (failed == null || lost == null) return null;
            int h = Math.Max(8, failed.Box.Height);

            var button = panel.FirstOrDefault(l => Parse.Key(l.Text) == "DISMISS" && l.Box.X > Math.Max(failed.Box.Right, lost.Box.Right) && Math.Abs(l.CenterY - failed.CenterY) < 6 * h
                                                   && l.Box.X > area.Left + area.Width / 2 && RedInk(f, l.Box));
            if (button == null) return null;
            var name = panel.Where(l => l.Box.Bottom <= failed.Box.Y + h / 3 && failed.Box.Y - l.Box.Bottom < 4 * h && Math.Abs(l.Box.X - failed.Box.X) < 3 * h).OrderByDescending(l => l.Box.Bottom).FirstOrDefault();
            if (name != null) heist = name.Text.Trim();

            how = Regex.Replace(failed.Text.Trim(), @"\b[0-9OoIl]{1,3}\b", m => m.Value.Replace('O', '0').Replace('o', '0').Replace('I', '1').Replace('l', '1')).ToLowerInvariant();
            return button;
        }

        static bool RedInk(Frame f, Rectangle box)
        {
            int n = 0;
            for (int y = Math.Max(0, box.Y); y < Math.Min(f.Height, box.Bottom); y += 2)
                for (int x = Math.Max(0, box.X); x < Math.Min(f.Width, box.Right); x += 2)
                {
                    var c = f.Pixel(x, y);
                    if (c.R >= 150 && c.R - c.G >= 70 && c.R - c.B >= 70 && !EventOrange(c) && ++n >= 8) return true;
                }
            return false;
        }

        public void PressHeistDismiss(OcrLine button)
        {
            if (button == null || Parse.Key(button.Text) != "DISMISS") throw new NeverPressException(button == null ? "" : button.Text, "not a failed heist's DISMISS");
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(button.Text);
            Click(button.CenterX, button.CenterY, 1500);
        }

        public void PressStartAHeist(OcrLine button)
        {
            if (button == null || Parse.Key(button.Text) != "STARTAHEIST") throw new NeverPressException(button == null ? "" : button.Text, "not the Heists page's START A HEIST");
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(button.Text);
            Click(button.CenterX, button.CenterY, 1200);
        }

        public List<HeistOffer> ReadHeistOffers(Frame f, out OcrLine close)
        {

            var lines = Ocr.Read(f, BigPopupArea(f), PopupScale(f), Prep.None);
            CheckForPurchasePrompt(lines);
            var o = ReadHeistOffers(f, lines, out close);

            if (o == null) { var a = BigPopupArea(f); o = ReadHeistOffers(f, Ocr.Read(f, new Rectangle(f.Width * 5 / 100, a.Y, f.Width * 90 / 100, a.Height), PopupScale(f), Prep.None), out close); }
            return o;
        }

        internal static List<HeistOffer> ReadHeistOffers(Frame f, List<OcrLine> lines, out OcrLine close)
        {
            close = null;
            var title = lines.FirstOrDefault(l => Parse.Key(l.Text) == "STARTAHEIST");
            if (title == null || !lines.Any(l => Parse.Has(l.Text, "ONE HEIST AT A TIME") || Parse.Has(l.Text, "STAKE COMES BACK") || Parse.Has(l.Text, "THE PAYOUT") || OfferHelpsRx.IsMatch(l.Text))) return null;
            int th = Math.Max(8, title.Box.Height);
            close = lines.Where(l => Regex.IsMatch(l.Text.Trim(), "^[xX×]$") && l.CenterX > title.Box.Right && Math.Abs(l.CenterY - title.CenterY) < 2 * th).OrderByDescending(l => l.CenterX).FirstOrDefault();
            if (close == null)
            {

                int x0 = title.Box.Right + 4 * th, y0 = Math.Max(0, title.Box.Y - th), y1 = Math.Min(f.Height, title.Box.Bottom + th);

                var top = new int[Math.Max(0, f.Width - x0)];
                var bottom = new int[top.Length];
                for (int i = 0; i < top.Length; i++) { top[i] = int.MaxValue; bottom[i] = -1; }
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < f.Width; x++)
                    {
                        var c = f.Pixel(x, y);
                        if (c.R < 120 || c.G < 120 || c.B < 120 || Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) > 30) continue;
                        top[x - x0] = Math.Min(top[x - x0], y); bottom[x - x0] = Math.Max(bottom[x - x0], y);
                    }
                int split = Math.Max(4, th / 4);
                for (int end = top.Length - 1; end >= 0 && close == null; )
                {
                    if (bottom[end] < 0) { end--; continue; }
                    int start = end, minY = top[end], maxY = bottom[end];
                    for (int x = end - 1; x >= 0 && start - x <= split; x--)
                        if (bottom[x] >= 0) { start = x; minY = Math.Min(minY, top[x]); maxY = Math.Max(maxY, bottom[x]); }

                    int w = end - start, hh = maxY - minY;
                    if (w > th / 2 && hh > th / 2 && w < 4 * th && Math.Abs(w - hh) <= Math.Max(4, Math.Min(w, hh) / 3))
                        close = new OcrLine { Text = "X", Box = Rectangle.FromLTRB(x0 + start, minY, x0 + end + 1, maxY + 1) };
                    end = start - 1;
                }
            }
            var offers = new List<HeistOffer>();

            foreach (var stake in lines.Where(l => StakeWordRx.IsMatch(l.Text) && !Parse.Has(l.Text, "COMES BACK")).OrderBy(l => l.Box.Y))
            {
                int h = Math.Max(8, stake.Box.Height);
                var o = new HeistOffer();
                double v;
                var sm = StakeRx.Match(stake.Text);
                if (sm.Success && Parse.Money("$" + sm.Groups[1].Value, out v)) o.Stake = v;

                var row = lines.Where(l => Math.Abs(l.CenterY - stake.CenterY) < h && l.Box.X >= stake.Box.X - h).ToList();
                string rowText = string.Join("  ", row.OrderBy(l => l.Box.X).Select(l => l.Text));
                int n;
                var em = OfferEnergyRx.Match(rowText);
                if (em.Success && int.TryParse(Parse.Digits(em.Groups[1].Value), out n)) o.Energy = n;
                var hm = OfferHelpsRx.Match(rowText);
                if (hm.Success && int.TryParse(Parse.Digits(hm.Groups[1].Value), out n)) o.Helps = n;
                var tm = Regex.Match(rowText, @"([0-9]{1,2})\s*hr(?:\s*([0-9]{1,2})\s*min)?|([0-9]{1,2})\s*min", RegexOptions.IgnoreCase);
                if (tm.Success) o.Minutes = tm.Groups[1].Success ? int.Parse(tm.Groups[1].Value) * 60 + (tm.Groups[2].Success ? int.Parse(tm.Groups[2].Value) : 0) : int.Parse(tm.Groups[3].Value);

                var above = lines.Where(l => l.Box.Bottom <= stake.Box.Y + h / 3 && stake.Box.Y - l.Box.Bottom < 2 * h).ToList();
                var name = above.Where(l => Math.Abs(l.Box.X - stake.Box.X) < 3 * h && Regex.Matches(l.Text, "[a-z]").Count >= 3).OrderByDescending(l => l.Box.Bottom).FirstOrDefault();
                if (name != null) o.Name = name.Text.Trim();

                if (o.Stake < 1000)
                {
                    int known = Array.FindIndex(HeistNames, n2 => SameHeist(o.Name, n2));
                    if (known >= 0) o.Stake = HeistStakes[known];
                }
                if (o.Energy <= 0)
                {
                    int known = Array.FindIndex(HeistNames, n2 => SameHeist(o.Name, n2));
                    if (known >= 0) o.Energy = HeistEnergies[known];
                }
                var lv = above.Select(l => OfferLevelRx.Match(l.Text)).FirstOrDefault(m => m.Success);
                if (lv != null && int.TryParse(Parse.Digits(lv.Groups[1].Value), out n)) o.Level = n;

                int top = name != null ? name.Box.Y - h : stake.Box.Y - 2 * h, bottom = stake.Box.Bottom + 2 * h;
                o.Start = lines.FirstOrDefault(l => Parse.Key(l.Text) == "START" && l.Box.X > stake.Box.Right + 4 * h && l.CenterY > top && l.CenterY < bottom
                                                    && GoldIsh(f, l.Box.X - Math.Max(4, h / 2), l.CenterY));

                if (o.Start == null)
                    o.Short = lines.Any(l => NeedsStakeRx.IsMatch(l.Text) && l.Box.X > stake.Box.Right + 4 * h && l.CenterY > top && l.CenterY < bottom);
                if (o.Name.Length > 0 && o.Stake > 0) offers.Add(o);
            }
            return offers;
        }

        public static bool SameHeist(string read, string want)
        {
            string a = Parse.Key(read), b = Parse.Key(want);
            if (a.Length < 5 || b.Length < 5) return false;
            return a == b || View.Distance(a, b) <= Math.Max(1, Math.Min(a.Length, b.Length) / 8);
        }

        public void PressHeistStart(HeistOffer o)
        {
            if (o == null || o.Start == null || Parse.Key(o.Start.Text) != "START") throw new NeverPressException(o == null || o.Start == null ? "" : o.Start.Text, "not a heist's START in the START A HEIST window");
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(o.Start.Text);
            Click(o.Start.CenterX, o.Start.CenterY, 1500);
        }

        public void CloseHeistOffers(OcrLine close)
        {
            if (close != null) Press(close, 800);
        }
    }
}
