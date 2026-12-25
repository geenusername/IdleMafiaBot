using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;

namespace IdleMafiaBot
{

    sealed partial class Game
    {
        public sealed class Present
        {
            public string Size = "";
            public OcrLine Label;
            public Point Box;
            public bool Growing;
            public int Seconds = -1;
        }

        public sealed class PresentsPage
        {
            public bool Page;
            public bool Own;
            public string Owner = "";
            public OcrLine Back, Visit;
            public List<Present> Presents = new List<Present>();
            public int StealsLeft = -1, StealsMax = -1;
            public int Silver = -1, Golden = -1, Gain = -1;
            public string Next = "";
            public string Lines = "";
            public bool Covered;
        }

        public sealed class PresentWindow
        {
            public bool Up;
            public string Size = "";
            public bool Grown;
            public bool Robbed;
            public bool Shut;
            public OcrLine Open, Steal;
            public string Lines = "";
        }

        public sealed class TreeRow
        {
            public string Name = "";
            public int Count = -1, Large;
            public bool Protected;
            public OcrLine View;
        }

        public sealed class TreeList
        {
            public bool Up;
            public OcrLine Close;
            public List<TreeRow> Rows = new List<TreeRow>();
        }

        public bool OpenPresents() { return OpenEventPage(k => k.Contains("PRESENTS") && k.Length <= 12, f => ReadPresents(f).Page); }

        static string SizeOf(string k)
        {
            if (k == "IARGE" || k == "IARCE" || k == "IARQE") return "large";
            if (k == "MEDIUM" || k == "MEDIUN" || k == "MEDlUM") return "medium";
            if (k == "SMAII" || k == "SMAI" || k == "SMAIL") return "small";
            return null;
        }

        internal static string GrowingSize(string text, out int seconds)
        {
            seconds = -1;
            var m = Regex.Match(text ?? "", @"^\s*([A-Za-z]{4,7})\s+(\S.*)$");
            if (!m.Success) return null;
            string size = SizeOf(Parse.Key(m.Groups[1].Value)), rest = m.Groups[2].Value.Trim();
            if (size == null) return null;
            var t = Regex.Match(rest, @"^([0-9OIl]{1,2})\s*[^0-9A-Za-z]{1,3}\s*([0-9OIl]{2})$");
            if (t.Success) { seconds = PresentNum(t.Groups[1].Value) * 60 + PresentNum(t.Groups[2].Value); return size; }
            t = Regex.Match(rest, @"^([0-9OIl]{1,2})\s*h(?:\s*([0-9OIl]{1,2})\s*m?)?$", RegexOptions.IgnoreCase);
            if (t.Success) { seconds = PresentNum(t.Groups[1].Value) * 3600 + (t.Groups[2].Success ? PresentNum(t.Groups[2].Value) * 60 : 0); return size; }
            t = Regex.Match(rest, @"^([0-9OIl]{1,2})\s*([ms])$", RegexOptions.IgnoreCase);
            if (t.Success) { seconds = PresentNum(t.Groups[1].Value) * (t.Groups[2].Value.ToLowerInvariant() == "m" ? 60 : 1); return size; }
            return Regex.IsMatch(rest, "^[^A-Za-z]*[0-9]") ? size : null;
        }

        static readonly Regex Fraction = new Regex(@"([0-9OIl]{1,2})\s*[/l|]\s*([0-9OIl]{1,2})");
        static readonly Regex SilverRx = new Regex(@"([0-9][0-9,]*)\s*SI[LI]VER", RegexOptions.IgnoreCase);
        static readonly Regex GoldenRx = new Regex(@"([0-9O][0-9,]*)\s*[GC]O[LI]DEN", RegexOptions.IgnoreCase);

        static int PresentNum(string s) { int n; return int.TryParse(Parse.Digits(s ?? ""), out n) ? n : -1; }

        public PresentsPage ReadPresents(Frame f) { return ReadPresents(f, PageArea(f), PageScale(f)); }

        internal PresentsPage ReadPresents(Frame f, Rectangle area, int scale)
        {
            var page = new PresentsPage();
            var lines = Ocr.Read(f, area, scale, Prep.None);
            var keys = lines.Select(l => Parse.Key(l.Text)).ToList();
            int topBand = area.Y + area.Height / 4;
            bool title = lines.Any(l => l.Box.Y < topBand && Parse.Key(l.Text).Contains("THEPRESENTS"));
            var nextLabel = lines.FirstOrDefault(l => Parse.Key(l.Text) == "NEXTPRESENT");
            var stealsLabel = lines.FirstOrDefault(l => Parse.Key(l.Text) == "STEAISIEFT");
            page.Visit = lines.FirstOrDefault(l => Parse.Key(l.Text) == "VISITTREES");
            if (!title && !(page.Visit != null && (nextLabel != null || stealsLabel != null))) return page;
            if (!title && nextLabel == null && stealsLabel == null) return page;
            page.Page = true;
            page.Lines = string.Join(" | ", lines.OrderBy(l => l.Box.Y).ThenBy(l => l.Box.X).Select(l => l.Text.Trim()).Take(40));
            page.Back = lines.FirstOrDefault(l => Parse.Key(l.Text) == "BACKTOYOURTREE" || Parse.Key(l.Text).StartsWith("BACKTOYOUR"));
            page.Own = page.Back == null && lines.Any(l => Parse.Key(l.Text) == "YOURTREE");

            page.Covered = !page.Own && page.Back == null;
            if (page.Back != null)
            {
                var whose = lines.FirstOrDefault(l => l.Box.Y < topBand + area.Height / 8 && Regex.IsMatch(l.Text, @"['’`]?\s*S\s+TREE\s*$", RegexOptions.IgnoreCase)
                                                      && !Parse.Key(l.Text).Contains("YOURTREE") && !Parse.Key(l.Text).Contains("VISIT"));
                if (whose != null) page.Owner = Regex.Replace(whose.Text.Trim(), @"\s*['’`]?\s*S\s+TREE\s*$", "", RegexOptions.IgnoreCase).Trim();
            }
            foreach (var l in lines.Where(l => l.Box.Y < topBand))
            {

                var gain = Regex.Match(l.Text, @"^\W*\+\s*([0-9OIl]{1,3})\s*(SI[LI]VER|[GC]O[LI]DEN)\s*BE[LI]", RegexOptions.IgnoreCase);
                if (gain.Success) { page.Gain = PresentNum(gain.Groups[1].Value); continue; }
                var m = SilverRx.Match(l.Text);
                if (m.Success && page.Silver < 0) page.Silver = PresentNum(m.Groups[1].Value);
                m = GoldenRx.Match(l.Text);
                if (m.Success && page.Golden < 0) page.Golden = PresentNum((m.Groups[1].Value));
            }

            Func<OcrLine, OcrLine> under = lab => lab == null ? null : lines.Where(l => l != lab && l.Box.Y > lab.Box.Bottom - 2 && l.Box.Y < lab.Box.Bottom + 4 * lab.Box.Height
                                                                                    && Math.Abs(l.CenterX - lab.CenterX) < Math.Max(lab.Box.Width, 6 * lab.Box.Height) / 2)
                                                                      .OrderBy(l => l.Box.Y).FirstOrDefault();
            var steals = under(stealsLabel);
            if (steals != null)
            {
                var m = Fraction.Match(steals.Text);
                if (m.Success) { page.StealsLeft = PresentNum((m.Groups[1].Value)); page.StealsMax = PresentNum((m.Groups[2].Value)); }
            }
            var next = under(nextLabel);
            if (next != null) page.Next = next.Text.Trim();

            int footTop = nextLabel != null ? nextLabel.Box.Y : stealsLabel != null ? stealsLabel.Box.Y : area.Bottom;
            foreach (var l in lines.Where(l => l.Box.Bottom < footTop && l.Box.Y > area.Y + area.Height / 2).OrderBy(l => l.Box.X))
            {
                string size = SizeOf(Parse.Key(l.Text));
                int left = -1;
                bool growing = false;
                if (size == null) { size = GrowingSize(l.Text, out left); growing = size != null; }
                if (size == null) continue;

                int dy = nextLabel != null ? nextLabel.CenterY - l.CenterY : (int)(0.077 * f.Height);
                if (dy < 2 * l.Box.Height) dy = (int)(0.077 * f.Height);
                page.Presents.Add(new Present { Size = size, Growing = growing, Seconds = left, Label = l, Box = new Point(l.CenterX, l.CenterY - (int)(1.5 * dy)) });
            }
            return page;
        }

        public PresentWindow ReadPresentWindow(Frame f)
        {
            var w = new PresentWindow();
            var area = PageArea(f);
            var lines = Ocr.Read(f, area, PageScale(f), Prep.None);
            var title = lines.Where(l => Regex.IsMatch(Parse.Key(l.Text), "^(IARGE|IARCE|MEDIUM|SMAII)PRESENT$")).OrderBy(l => l.Box.Y).FirstOrDefault();
            if (title == null) return w;
            w.Up = true;
            string k = Parse.Key(title.Text);
            w.Size = k.StartsWith("IAR") ? "large" : k.StartsWith("MED") ? "medium" : "small";
            int h = Math.Max(8, title.Box.Height);
            var inside = lines.Where(l => l.Box.Y >= title.Box.Y && l.Box.Y < title.Box.Y + 14 * h && Math.Abs(l.CenterX - title.CenterX) < 22 * h).ToList();
            w.Lines = string.Join(" | ", inside.OrderBy(l => l.Box.Y).ThenBy(l => l.Box.X).Select(l => l.Text.Trim()));

            w.Grown = inside.Any(l => Regex.IsMatch(Parse.Key(l.Text), "GROWN$") || Parse.Key(l.Text).Contains("YGROWN"));
            w.Open = inside.FirstOrDefault(l => Parse.Key(l.Text) == "OPEN");
            w.Robbed = inside.Any(l => Parse.Key(l.Text).Contains("AIREADYROBBED") || Parse.Key(l.Text).Contains("ROBBEDTHISPIAYER"));

            w.Shut = inside.Any(l => { string t = Parse.Key(l.Text); return t.Contains("TREEPROTECTED") || t.Contains("ENOUGHFORTODAY") || t.Contains("STOIENFROM"); });
            w.Steal = w.Robbed || w.Shut ? null : inside.FirstOrDefault(l => Parse.Key(l.Text) == "STEAI");
            return w;
        }

        public TreeList ReadTrees(Frame f)
        {
            var t = new TreeList();
            var area = PageArea(f);
            var lines = Ocr.Read(f, area, PageScale(f), Prep.None);
            var head = lines.FirstOrDefault(l => Parse.Key(l.Text).Contains("TREESINTHIS"));
            if (head == null) return t;
            t.Up = true;
            t.Close = lines.FirstOrDefault(l => Parse.Key(l.Text) == "CIOSE" && Math.Abs(l.CenterY - head.CenterY) < 3 * head.Box.Height);
            var views = lines.Where(l => Parse.Key(l.Text) == "VIEW" && l.Box.Y > head.Box.Bottom).OrderBy(l => l.Box.Y).ToList();
            for (int i = 0; i < views.Count; i++)
            {
                var v = views[i];
                int gap = views.Count > 1 ? (i + 1 < views.Count ? views[i + 1].CenterY - v.CenterY : v.CenterY - views[i - 1].CenterY) : 5 * v.Box.Height;
                int top = v.CenterY - gap / 2, bottom = v.CenterY + gap / 2;
                var row = lines.Where(l => l != v && l.CenterY > top && l.CenterY < bottom && l.Box.Right < v.Box.X && l.Box.X > head.Box.X - 4 * head.Box.Height).OrderBy(l => l.Box.Y).ToList();
                var r = new TreeRow { View = v };
                r.Protected = row.Any(l => Parse.Key(l.Text).StartsWith("PROTECTED"));
                var count = row.FirstOrDefault(l => Regex.IsMatch(l.Text, @"[0-9OIl]+\s*presents?", RegexOptions.IgnoreCase));
                if (count != null)
                {
                    var m = Regex.Match(count.Text, @"([0-9OIl]+)\s*presents?(?:\s*[,.]\s*([0-9OIl]+)\s*large)?", RegexOptions.IgnoreCase);
                    r.Count = PresentNum((m.Groups[1].Value));
                    if (m.Groups[2].Success) r.Large = PresentNum((m.Groups[2].Value));
                }
                var name = row.FirstOrDefault(l => l != count && !Parse.Key(l.Text).StartsWith("PROTECTED") && (count == null || l.Box.Y < count.Box.Y));
                if (name != null) r.Name = name.Text.Trim();
                t.Rows.Add(r);
            }
            return t;
        }

        public void PressPresent(Present p) { Press("present " + p.Size, p.Box.X, p.Box.Y, 900); }

        public void PressPresentOpen(PresentWindow w, PresentsPage page)
        {
            if (w == null || !w.Up || !w.Grown || w.Open == null || Parse.Key(w.Open.Text) != "OPEN" || page == null || !page.Own)
                throw new NeverPressException(w == null || w.Open == null ? "" : w.Open.Text, "not a grown present's OPEN on your own tree");
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(w.Open.Text);
            Click(w.Open.CenterX, w.Open.CenterY, 1500);
        }

        public void PressSteal(PresentWindow w, PresentsPage page)
        {
            if (w == null || !w.Up || w.Steal == null || page == null || page.Own)
                throw new NeverPressException(w == null || w.Steal == null ? "" : w.Steal.Text, "not a present's STEAL on another tree");
            Press(w.Steal, 2500);
        }

        public void PressLine(OcrLine l, int waitMs) { Press(l, waitMs); }

        public string StealResult(Frame f)
        {
            var area = Rectangle.Intersect(new Rectangle(f.Width / 2, 0, f.Width / 2, f.Height / 6), new Rectangle(0, 0, f.Width, f.Height));
            var lines = Ocr.Read(f, area, PopupScale(f), Prep.None);
            var l = lines.FirstOrDefault(x => Regex.IsMatch(x.Text, @"\b(fight|present|steal|stole|took)\b", RegexOptions.IgnoreCase));
            return l == null ? "" : l.Text.Trim();
        }
    }
}
