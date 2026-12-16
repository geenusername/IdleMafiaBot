using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;

namespace IdleMafiaBot
{

    enum SafeMark { Unknown, Low, High, Right }

    sealed class SafeColours
    {
        public double Low = -1, High = -1, Right = -1;

        public static SafeColours Seen() { return new SafeColours { Low = 206, High = 30 }; }
        public override string ToString() { return "low " + (int)Low + ", high " + (int)High + ", right " + (Right < 0 ? "green" : ((int)Right).ToString()); }
    }

    sealed partial class Game
    {
        public sealed class SafePage
        {
            public bool Page;
            public int SafesLeft = -1, Guesses = -1, NextSeconds = -1, EndsSeconds = -1;
            public int GuessNo = -1;
            public string Code = "";
            public Rectangle[] Keys;
            public Rectangle Clear, Try;
            public readonly Rectangle[] Cells = new Rectangle[40];
            public readonly int[] Digit = Enumerable.Repeat(-1, 40).ToArray();
            public readonly double[] Hue = Enumerable.Repeat(-1.0, 40).ToArray();
            public int RowsRead;
            public bool Done;
            public Rectangle Next;
            public bool Last;
            public string Result = "", Prize = "";

            public int Made
            {
                get
                {
                    if (GuessNo >= 1 && GuessNo <= 11) return GuessNo - 1;
                    int n = 0;
                    for (int r = 0; r < 10; r++) if (Enumerable.Range(0, 4).Any(c => Hue[r * 4 + c] >= 0)) n = r + 1;
                    return n;
                }
            }
        }

        static readonly Regex SafesLeftRx = new Regex(@"SAFES?\s*[L1I]EFT\s*([0-9OIl]{1,3})\b", RegexOptions.IgnoreCase);
        static readonly Regex SafeGuessesRx = new Regex(@"GUESSES\s*([0-9OIl]{1,3})\b");
        static readonly Regex SafeNextRx = new Regex(@"NEXT\s*[I1l]N\s*([0-9OIl][0-9OIl:hms ]*)", RegexOptions.IgnoreCase);
        static readonly Regex SafeEndsRx = new Regex(@"ENDS\s*[I1l]N\s*(.+)$", RegexOptions.IgnoreCase);
        static readonly Regex SafeOfRx = new Regex(@"^\s*([0-9OIl]{1,2})\s*OF\s*([0-9OIl]{1,2})\s*$", RegexOptions.IgnoreCase);

        static int SafeNumber(string s) { int n; return int.TryParse(s.Replace('O', '0').Replace('o', '0').Replace('I', '1').Replace('l', '1'), out n) ? n : -1; }

        internal static bool IsSafeTitle(string text) { string k = Parse.Key(text); return k.Contains("CRACK") && k.Contains("SAFE"); }

        public SafePage ReadSafe(Frame f) { return ReadSafe(f, PageArea(f), PageScale(f)); }

        internal SafePage ReadSafe(Frame f, Rectangle area, int scale)
        {
            var page = new SafePage();
            var lines = Ocr.Read(f, area, scale, Prep.None);

            lines = JoinWrapped(lines, t => Parse.Key(t) == "NEXT", t => Parse.Key(t) == "SAFE");
            lines = JoinWrapped(lines, t => Regex.IsMatch(t, @"SAFE\s*IN\s*$", RegexOptions.IgnoreCase), t => Regex.IsMatch(t, @"^\s*\d+\s*GUESS", RegexOptions.IgnoreCase));
            var title = lines.Where(l => IsSafeTitle(l.Text) && l.Box.Y < area.Y + area.Height / 4).OrderBy(l => l.Box.Y).FirstOrDefault();

            var pick = lines.FirstOrDefault(l => { string k = Parse.Key(l.Text); return k.StartsWith("PICK") || (k.Contains("PICK") && k.Contains("DIGIT")) || (k.Contains("READY") && k.Contains("PRESS")) || k.StartsWith("NOGUESSES"); });
            var tryLine = lines.FirstOrDefault(l => { string k = Parse.Key(l.Text); return k.EndsWith("TRYCODE") && k.Length <= 9; });
            var clearLine = lines.FirstOrDefault(l => Parse.Key(l.Text) == "CIEAR");

            var next = lines.FirstOrDefault(l => Parse.Key(l.Text) == "NEXTSAFE");

            if (next == null && pick == null && tryLine == null && title != null)
            {
                next = lines.FirstOrDefault(l => Parse.Key(l.Text) == "DONE" && l.Box.Y > title.Box.Bottom);
                page.Last = next != null;
            }
            page.Page = title != null && (pick != null || tryLine != null || next != null);

            if (title != null && lines.Any(l => Parse.Key(l.Text).Contains(Parse.Key("OPENED EVERY SAFE"))))
            {
                page.Page = true;
                page.SafesLeft = 0;
                return page;
            }
            if (!page.Page) return page;
            if (next != null && pick == null)
            {
                page.Done = true;
                page.Next = Rectangle.Inflate(next.Box, 4, 4);
                var res = lines.FirstOrDefault(l => Regex.IsMatch(l.Text, @"SAFE\s*IN\s*\d+\s*GUESS", RegexOptions.IgnoreCase));
                if (res != null) page.Result = res.Text.Trim();
                var got = lines.FirstOrDefault(l => l.Text.TrimStart().StartsWith("You got", StringComparison.OrdinalIgnoreCase));
                if (got != null)
                    page.Prize = string.Join(" ", lines.Where(l => l.Box.Y >= got.Box.Y && l.Box.Bottom < next.Box.Y && l.Box.X >= got.Box.X - got.Box.Height * 3 && l.Box.Right <= got.Box.Right + got.Box.Height * 3)
                                                       .OrderBy(l => l.Box.Y).Select(l => l.Text.Trim()));
                ReadSafeCounts(page, lines, area, title);
                return page;
            }
            ReadSafeCounts(page, lines, area, title);

            if (page.Guesses < 0 || page.SafesLeft < 0)
            {
                int th = Math.Max(10, title.Box.Height);
                var band = Rectangle.Intersect(Rectangle.FromLTRB(title.Box.Right, title.Box.Y - th, area.Right, title.Box.Bottom + th), area);

                var chips = lines.Where(o => OnChipRow(o, title)).ToList();
                foreach (var t in new[] { Tuple.Create(scale + 1, Prep.None), Tuple.Create(scale, Prep.WhiteText) })
                {
                    if (band.Width < 10 || band.Height < 5) break;
                    var bl = Ocr.Read(f, band, t.Item1, t.Item2);
                    if (SafeDebug != null) Dbg("chips " + t.Item1 + "/" + t.Item2 + ": " + string.Join(" | ", bl.Select(o => o.Text)));
                    chips.AddRange(bl.Where(o => OnChipRow(o, title)));
                    string row = ChipRow(chips);
                    if (SafeDebug != null) Dbg("chip row: " + row);
                    SafeChips(page, row);
                    if (page.Guesses >= 0 && page.SafesLeft >= 0) break;
                }
            }
            if (pick != null) FindSafeKeypad(f, area, page, pick, tryLine, clearLine, title.Box.Bottom + title.Box.Height);
            if (page.Keys == null) return page;

            int rows = Math.Min(10, page.GuessNo >= 1 ? page.GuessNo : 10);
            page.RowsRead = rows;
            var keys = KeyGlyphs(f, page);
            for (int i = 0; i < rows * 4; i++)
            {
                var cell = page.Cells[i];
                page.Hue[i] = CellHue(f, cell);
                page.Digit[i] = CellDigit(f, cell, keys);
            }
            return page;
        }

        void ReadSafeCounts(SafePage page, List<OcrLine> lines, Rectangle area, OcrLine title)
        {
            int top = title.Box.Bottom + Math.Max(10, title.Box.Height) * 2;
            for (int i = 0; i < lines.Count; i++)
            {
                var l = lines[i];
                string t = l.Text.Trim();
                Match m;
                if (l.Box.Y < top) SafeChips(page, t);
                if (page.GuessNo < 0 && (m = SafeOfRx.Match(t)).Success && SafeNumber(m.Groups[2].Value) == 10) page.GuessNo = SafeNumber(m.Groups[1].Value);

                string tk = Parse.Key(t);
                if (tk.EndsWith("CODE") && tk.Length <= 8 && !tk.Contains("TRY"))
                {
                    var under = lines.Where(o => o != l && o.Box.Y > l.Box.Bottom && o.Box.Y < l.Box.Bottom + l.Box.Height * 6 && Math.Abs(o.Box.X - l.Box.X) < l.Box.Height * 3)
                                     .OrderBy(o => o.Box.Y).FirstOrDefault();
                    if (under != null) page.Code = Regex.Replace(under.Text, @"\s+", "");
                }
            }

            SafeChips(page, ChipRow(lines.Where(o => OnChipRow(o, title))));
        }

        static bool OnChipRow(OcrLine o, OcrLine title)
        {
            return o.Box.X > title.Box.X + title.Box.Width / 2 && Math.Abs(o.Box.Y + o.Box.Height / 2 - (title.Box.Y + title.Box.Height / 2)) <= Math.Max(8, title.Box.Height);
        }

        static string ChipRow(IEnumerable<OcrLine> lines)
        {
            var kept = new List<OcrLine>();
            foreach (var l in lines)
                if (!kept.Any(k => Math.Min(k.Box.Right, l.Box.Right) - Math.Max(k.Box.X, l.Box.X) > Math.Min(k.Box.Width, l.Box.Width) / 2)) kept.Add(l);
            return string.Join(" ", kept.OrderBy(k => k.Box.X).Select(k => k.Text.Trim()));
        }

        static void SafeChips(SafePage page, string t)
        {
            Match m;
            if (page.SafesLeft < 0 && (m = SafesLeftRx.Match(t)).Success) page.SafesLeft = SafeNumber(m.Groups[1].Value);
            if (page.Guesses < 0 && (m = SafeGuessesRx.Match(t)).Success) page.Guesses = SafeNumber(m.Groups[1].Value);

            if (page.Guesses < 0 && (m = SafeGuessesBareRx.Match(t)).Success) page.Guesses = SafeNumber(m.Groups[1].Value.Replace('S', '5').Replace('s', '5'));
            if (page.NextSeconds < 0 && (m = SafeNextRx.Match(t)).Success) page.NextSeconds = Parse.Countdown(m.Groups[1].Value.Trim());
            if (page.EndsSeconds < 0 && (m = SafeEndsRx.Match(t)).Success) page.EndsSeconds = Parse.Countdown(m.Groups[1].Value.Trim());
        }

        static readonly Regex SafeGuessesBareRx = new Regex(@"(?<!LEFT\s{0,3})(?:^|\s)([0-9OIlSs]{1,2})\s*(?:NEXT\s*[I1l]N|FULL)\b", RegexOptions.IgnoreCase);

        static bool SafeBorder(Color c)
        {
            int mx = Math.Max(c.R, Math.Max(c.G, c.B)), mn = Math.Min(c.R, Math.Min(c.G, c.B));
            return mx >= 48 && mx - mn < 40;
        }

        static List<Tuple<int, int>> Runs(int from, int to, Func<int, bool> on)
        {
            var runs = new List<Tuple<int, int>>();
            for (int i = from; i < to; )
            {
                if (!on(i)) { i++; continue; }
                int s = i;
                while (i < to && on(i)) i++;
                runs.Add(Tuple.Create(s, i - 1));
            }
            return runs;
        }

        internal static Action<string> SafeDebug;
        static void Dbg(string s) { if (SafeDebug != null) SafeDebug(s); }

        static int Brightest(Color c) { return Math.Max(c.R, Math.Max(c.G, c.B)); }

        static void FindSafeKeypad(Frame f, Rectangle area, SafePage page, OcrLine pick, OcrLine tryLine, OcrLine clearLine, int boardTop)
        {
            int h = Math.Max(6, pick.Box.Height);
            int x = pick.Box.X + Math.Max(3, h / 2);
            if (x >= f.Width) return;
            var down = Runs(pick.Box.Bottom + 1, Math.Min(f.Height, area.Bottom), y => SafeBorder(f.Pixel(x, y)));
            if (down.Count < 4) return;
            int top1 = down[0].Item1, bot1 = down[1].Item2, top2 = down[2].Item1, bot2 = down[3].Item2;
            int h1 = bot1 - top1, h2 = bot2 - top2;
            if (h1 < h || Math.Abs(h1 - h2) > h1 / 5 || top2 - bot1 > h1 / 2) return;
            int ym = top1 + Math.Max(4, h1 / 8);
            var across = Runs(Math.Max(area.X, pick.Box.X - 3 * h), Math.Min(f.Width, area.Right), xx => SafeBorder(f.Pixel(xx, ym)));
            if (across.Count < 10) return;
            var keys = new Rectangle[10];
            for (int i = 0; i < 5; i++)
            {
                int l = across[2 * i].Item1, r = across[2 * i + 1].Item2;
                if (r - l < h1 / 2 || r - l > h1 * 3) return;
                keys[i] = Rectangle.FromLTRB(l, top1, r + 1, bot1 + 1);
                keys[i + 5] = Rectangle.FromLTRB(l, top2, r + 1, bot2 + 1);
            }
            int L = keys[0].X, R = keys[4].Right - 1, W = R - L;

            var under = Runs(bot2 + 1, Math.Min(f.Height, area.Bottom), y => SafeBorder(f.Pixel(x, y)));
            int cTop = under.Count >= 2 ? under[0].Item1 : -1, cBot = under.Count >= 2 ? under[1].Item2 : -1;
            if (clearLine != null && clearLine.Box.Y > bot2) page.Clear = Rectangle.Inflate(clearLine.Box, 4, 4);
            else if (cTop > 0 && cBot - cTop >= h) page.Clear = Rectangle.FromLTRB(L + W / 40, cTop + 2, L + W / 5, cBot - 1);
            if (tryLine != null && tryLine.Box.Y > bot2) page.Try = Rectangle.Inflate(tryLine.Box, 4, 4);
            else if (cTop > 0 && cBot - cTop >= h) page.Try = Rectangle.FromLTRB(L + W * 2 / 5, cTop + 2, R - W / 20, cBot - 1);
            if (page.Clear.IsEmpty || page.Try.IsEmpty) { Dbg("clear/try"); return; }

            int px = L + 3, bh = bot1 - top1;
            var panels = Runs(Math.Max(area.Y, boardTop), Math.Max(area.Y, pick.Box.Y - 2), y => { int b = Brightest(f.Pixel(px, y)); return b >= 26 && b <= 120; })
                         .Where(t => t.Item2 - t.Item1 >= bh * 6 / 10 && t.Item2 - t.Item1 <= bh * 14 / 10).ToList();
            if (SafeDebug != null) Dbg("panels " + string.Join(" ", panels.Select(q => q.Item1 + "-" + q.Item2)));
            if (panels.Count < 3) return;
            int ph = panels.Select(t => t.Item2 - t.Item1).OrderBy(v => v).ElementAt(panels.Count / 2);
            int pitch = Enumerable.Range(1, panels.Count - 1).Select(i => panels[i].Item1 - panels[i - 1].Item1).Min();
            if (pitch < ph || pitch > ph * 3 / 2) return;
            int last = panels[panels.Count - 1].Item1;
            var rowTop = Enumerable.Range(0, 5).Select(k => last - (4 - k) * pitch).ToArray();
            foreach (var p in panels) if (Enumerable.Range(0, 5).All(k => Math.Abs(rowTop[k] - p.Item1) > ph / 8)) return;

            List<Tuple<int, int>> cols = null;
            int refTop = -1;
            for (int k = 4; k >= 0 && cols == null; k--)
            {
                int y = rowTop[k] + Math.Max(2, ph * 15 / 100);
                var dark = Runs(L, R + 1, xx => CellBody(f.Pixel(xx, y))).Where(t => t.Item2 - t.Item1 >= ph / 3).ToList();
                if (dark.Count == 8) { cols = dark; refTop = rowTop[k]; }
            }
            if (cols == null) { Dbg("cols"); return; }

            var cellRun = new[] { (cols[0].Item1 + cols[0].Item2) / 2, cols[0].Item1 + 2, cols[0].Item2 - 2 }
                .SelectMany(cx => Runs(refTop, refTop + ph + 1, y => CellBody(f.Pixel(cx, y))))
                .OrderByDescending(t => t.Item2 - t.Item1).FirstOrDefault();
            if (cellRun == null || cellRun.Item2 - cellRun.Item1 < ph / 2) return;
            int dy = cellRun.Item1 - refTop, ch = cellRun.Item2 - cellRun.Item1 + 1;
            page.Keys = keys;
            for (int r = 0; r < 10; r++)
                for (int c = 0; c < 4; c++)
                {
                    var col = cols[(r / 5) * 4 + c];
                    page.Cells[r * 4 + c] = new Rectangle(col.Item1, rowTop[r % 5] + dy, col.Item2 - col.Item1 + 1, ch);
                }
        }

        static bool CellBody(Color c) { return Brightest(c) < 25 || CellColoured(c); }

        static bool CellColoured(Color c) { int mx = Brightest(c), mn = Math.Min(c.R, Math.Min(c.G, c.B)); return mx >= 70 && mx - mn >= 45; }

        static double HueOf(Color c)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)), d = mx - mn;
            if (d <= 0) return 0;
            double h = mx == r ? (g - b) / d % 6 : mx == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h *= 60;
            return h < 0 ? h + 360 : h;
        }

        internal static double HueGap(double a, double b) { double d = Math.Abs(a - b) % 360; return Math.Min(d, 360 - d); }

        static double CellHue(Frame f, Rectangle cell)
        {
            var inner = Rectangle.Inflate(cell, -cell.Width / 8, -cell.Height / 8);
            inner.Intersect(new Rectangle(0, 0, f.Width, f.Height));
            if (inner.Width < 4 || inner.Height < 4) return -1;

            var hues = new List<double>();
            var bins = new int[36];
            for (int y = inner.Y; y < inner.Bottom; y++)
                for (int x = inner.X; x < inner.Right; x++)
                {
                    var c = f.Pixel(x, y);
                    if (!CellColoured(c)) continue;
                    double hh = HueOf(c);
                    hues.Add(hh);
                    bins[(int)(hh / 10) % 36]++;
                }
            if (hues.Count < inner.Width * inner.Height / 50) return -1;
            int top = Array.IndexOf(bins, bins.Max());
            double centre = top * 10 + 5, sx = 0, sy = 0;
            foreach (double hh in hues.Where(v => HueGap(v, centre) <= 20))
            {
                double a = hh * Math.PI / 180;
                sx += Math.Cos(a); sy += Math.Sin(a);
            }
            double h = Math.Atan2(sy, sx) * 180 / Math.PI;
            return h < 0 ? h + 360 : h;
        }

        const int GlyphW = 10, GlyphH = 14;

        sealed class Glyph { public bool[] Grid; public double Aspect; }

        static Glyph GlyphIn(Frame f, Rectangle box, bool firstRun = false)
        {
            box.Intersect(new Rectangle(0, 0, f.Width, f.Height));
            if (box.Width < 8 || box.Height < 8) return null;
            var ring = new List<Color>();
            for (int x = box.X + 2; x < box.Right - 2; x += 2) { ring.Add(f.Pixel(x, box.Y + 2)); ring.Add(f.Pixel(x, box.Bottom - 3)); }
            for (int y = box.Y + 2; y < box.Bottom - 2; y += 2) { ring.Add(f.Pixel(box.X + 2, y)); ring.Add(f.Pixel(box.Right - 3, y)); }
            var bg = ring.GroupBy(c => (c.R / 16) * 256 + (c.G / 16) * 16 + c.B / 16).OrderByDescending(g => g.Count()).First().First();
            Func<int, int, bool> on = (x, y) => { var c = f.Pixel(x, y); return Math.Abs(c.R - bg.R) + Math.Abs(c.G - bg.G) + Math.Abs(c.B - bg.B) > 120; };
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            for (int y = box.Y + 3; y < box.Bottom - 3; y++)
                for (int x = box.X + 3; x < box.Right - 3; x++)
                    if (on(x, y)) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            if (x1 < 0 || y1 - y0 + 1 < box.Height / 5) return null;

            if (firstRun)
            {
                Func<int, bool> rowOn = y => { for (int x = box.X + 3; x < box.Right - 3; x++) if (on(x, y)) return true; return false; };
                int ys = y0, ye = -1;
                while (ys <= y1)
                {
                    if (!rowOn(ys)) { ys++; continue; }
                    int e = ys;
                    while (e + 1 <= y1 && rowOn(e + 1)) e++;
                    if (e - ys + 1 >= box.Height / 5) { ye = e; break; }
                    ys = e + 1;
                }
                if (ye < 0) return null;

                Func<int, int> rowCount = y => { int n = 0; for (int x = box.X + 3; x < box.Right - 3; x++) if (on(x, y)) n++; return n; };
                int widest = Enumerable.Range(ys, ye - ys + 1).Max(rowCount);
                while (ye - ys > box.Height / 5 && rowCount(ys) <= Math.Max(2, widest / 6)) ys++;
                y0 = ys; y1 = ye; x0 = int.MaxValue; x1 = -1;
                for (int y = y0; y <= y1; y++)
                    for (int x = box.X + 3; x < box.Right - 3; x++)
                        if (on(x, y)) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); }
            }
            int w = x1 - x0 + 1, h = y1 - y0 + 1;
            var g2 = new Glyph { Grid = new bool[GlyphW * GlyphH], Aspect = (double)w / h };
            for (int gy = 0; gy < GlyphH; gy++)
                for (int gx = 0; gx < GlyphW; gx++)
                {
                    int sx = x0 + gx * w / GlyphW, ex = Math.Max(sx + 1, x0 + (gx + 1) * w / GlyphW), sy = y0 + gy * h / GlyphH, ey = Math.Max(sy + 1, y0 + (gy + 1) * h / GlyphH);
                    int n = 0, all = 0;
                    for (int y = sy; y < ey; y++) for (int x = sx; x < ex; x++) { all++; if (on(x, y)) n++; }
                    g2.Grid[gy * GlyphW + gx] = n * 3 >= all;
                }
            return g2;
        }

        static double GlyphScore(Glyph a, Glyph b)
        {
            int same = 0;
            for (int i = 0; i < a.Grid.Length; i++) if (a.Grid[i] == b.Grid[i]) same++;
            return (double)same / a.Grid.Length - Math.Abs(Math.Log(a.Aspect / b.Aspect)) / 2;
        }

        static Glyph[] KeyGlyphs(Frame f, SafePage page)
        {
            var keys = new Glyph[10];
            for (int i = 0; i < 10; i++)
            {
                var k = page.Keys[i];
                keys[i] = GlyphIn(f, Rectangle.Inflate(k, -Math.Max(3, k.Height / 12), -Math.Max(3, k.Height / 12)));
                if (keys[i] == null) return null;
            }
            return keys;
        }

        static int CellDigit(Frame f, Rectangle cell, Glyph[] keys)
        {
            if (keys == null) return -1;

            var g = GlyphIn(f, new Rectangle(cell.X, cell.Y, cell.Width, cell.Height * 64 / 100), true);
            if (g == null) return -1;
            var scores = keys.Select((k, i) => Tuple.Create(GlyphScore(g, k), i)).OrderByDescending(t => t.Item1).ToList();
            if (SafeDebug != null) Dbg("cell " + cell.X + ": " + string.Join(" ", scores.Take(3).Select(q => q.Item2 + "=" + q.Item1.ToString("0.00"))) + " aspect " + g.Aspect.ToString("0.00"));
            return scores[0].Item1 >= 0.65 && scores[0].Item1 - scores[1].Item1 >= 0.04 ? scores[0].Item2 : -1;
        }

        internal static bool SafeGreen(double hue) { return hue >= 75 && hue <= 170; }

        internal static SafeMark MarkOf(double hue, SafeColours k)
        {
            if (hue < 0) return SafeMark.Unknown;
            if (k.Right >= 0 ? HueGap(hue, k.Right) <= 20 : SafeGreen(hue)) return SafeMark.Right;
            bool lo = k.Low >= 0 && HueGap(hue, k.Low) <= 20, hi = k.High >= 0 && HueGap(hue, k.High) <= 20;
            if (lo && !hi) return SafeMark.Low;
            if (hi && !lo) return SafeMark.High;
            return SafeMark.Unknown;
        }

        internal static string LearnSafeColours(int rows, int[] digits, double[] hues, SafeColours k)
        {
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < rows * 4; i++)
                {
                    int d = digits[i];
                    double h = hues[i];
                    if (d < 0 || h < 0 || MarkOf(h, k) == SafeMark.Right) continue;
                    if (d == 0 && k.Low < 0 && !(k.High >= 0 && HueGap(h, k.High) <= 20)) k.Low = h;
                    if (d == 9 && k.High < 0 && !(k.Low >= 0 && HueGap(h, k.Low) <= 20)) k.High = h;
                    if (pass == 1 && (k.Low >= 0) != (k.High >= 0))
                    {
                        double known = k.Low >= 0 ? k.Low : k.High;
                        if (HueGap(h, known) > 40) { if (k.Low < 0) k.Low = h; else k.High = h; }
                    }
                }
            for (int i = 0; i < rows * 4; i++)
            {
                var m = MarkOf(hues[i], k);
                if (digits[i] == 0 && m == SafeMark.High) return "a 0 was marked too high";
                if (digits[i] == 9 && m == SafeMark.Low) return "a 9 was marked too low";
            }
            if (k.Low >= 0 && k.High >= 0 && HueGap(k.Low, k.High) <= 20) return "too low and too high read as the same colour";
            return null;
        }

        internal static int[] NextSafeGuess(int rows, int[] digits, double[] hues, SafeColours k, out string why)
        {
            why = null;
            int[] lo = { 0, 0, 0, 0 }, hi = { 9, 9, 9, 9 }, right = { -1, -1, -1, -1 };
            bool known = k.Low >= 0 && k.High >= 0;
            for (int r = 0; r < rows; r++)
            {
                if (Enumerable.Range(0, 4).All(c => digits[r * 4 + c] < 0)) { why = "guess " + (r + 1) + "'s digits didn't read"; return null; }
                for (int c = 0; c < 4; c++)
                {
                    int i = r * 4 + c, d = digits[i];
                    if (d < 0) continue;
                    if (hues[i] < 0) { why = "guess " + (r + 1) + "'s marks didn't read (no colour)"; return null; }
                    switch (MarkOf(hues[i], k))
                    {
                        case SafeMark.Right:
                            if (right[c] >= 0 && right[c] != d) { why = "two different digits marked right in place " + (c + 1); return null; }
                            right[c] = d; break;
                        case SafeMark.Low: lo[c] = Math.Max(lo[c], d + 1); break;
                        case SafeMark.High: hi[c] = Math.Min(hi[c], d - 1); break;
                        default:
                            if (known) { why = "guess " + (r + 1) + " has a mark of an unknown colour"; return null; }
                            break;
                    }
                }
            }
            var guess = new int[4];
            var open = new List<int>();
            for (int c = 0; c < 4; c++)
            {
                if (right[c] >= 0)
                {
                    if (right[c] < lo[c] || right[c] > hi[c]) { why = "place " + (c + 1) + "'s marks contradict each other"; return null; }
                    guess[c] = right[c];
                    continue;
                }
                if (lo[c] > hi[c]) { why = "place " + (c + 1) + "'s marks contradict each other"; return null; }
                guess[c] = lo[c] + (hi[c] - lo[c]) / 2;
                if (lo[c] < hi[c]) open.Add(c);
            }

            int pl = -1;
            if (k.Low < 0)
            {
                pl = open.Where(c => lo[c] == 0).OrderBy(c => hi[c]).DefaultIfEmpty(-1).First();
                if (pl >= 0) guess[pl] = 0;
            }
            if (k.High < 0)
            {
                int ph = open.Where(c => hi[c] == 9 && c != pl).OrderByDescending(c => lo[c]).DefaultIfEmpty(-1).First();
                if (ph >= 0) guess[ph] = 9;
            }
            return guess;
        }

        public bool PressNextSafe(SafePage page)
        {
            if (!page.Done || page.Next.IsEmpty) return false;
            Press("NEXT SAFE", page.Next.X + page.Next.Width / 2, page.Next.Y + page.Next.Height / 2, 1200);
            for (int look = 0; look < 4; look++)
            {
                using (var f = Capture())
                {
                    if (look == 0) CheckForPurchasePrompt(Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None));
                    var now = ReadSafe(f);
                    if (now.Page && !now.Done) return true;
                }
                Wait(700);
            }
            return false;
        }

        public bool OpenSafe() { return OpenEventPage(k => k.Contains("CRACK") && k.Contains("SAFE"), f => ReadSafe(f).Page); }

        public bool TrySafeCode(SafePage page, int[] code, out SafePage after, out string why)
        {
            after = null;
            why = null;
            int row = page.Made;

            bool again = false;
            for (int i = 0; i < 6 && row < 10; i++)
            {
                SafePage now;
                using (var f = Capture()) now = ReadSafe(f);

                if ((!now.Page || now.Keys == null) && !again) { again = true; CloseTerritoryToasts(); Wait(700); i--; continue; }
                if (!now.Page || now.Keys == null) { why = "the page didn't read before typing"; return false; }
                if (Enumerable.Range(0, 4).All(c => now.Hue[row * 4 + c] < 0 && now.Digit[row * 4 + c] < 0)) break;
                if (i == 5) { why = "row " + (row + 1) + " didn't empty with CLEAR"; return false; }
                Press("CLEAR", now.Clear.X + now.Clear.Width / 2, now.Clear.Y + now.Clear.Height / 2, 500);
            }
            foreach (int d in code)
            {
                var key = page.Keys[d];
                Press("safe key " + d, key.X + key.Width / 2, key.Y + key.Height / 2, 400);
            }
            using (var f = Capture())
            {
                var typed = ReadSafe(f);
                if (!typed.Page || typed.Keys == null) { why = "the page didn't read after typing"; return false; }
                if (row < 10)
                    for (int c = 0; c < 4; c++)
                    {
                        int d = typed.Digit[row * 4 + c];
                        if (d >= 0 && d != code[c])
                        {
                            why = "row " + (row + 1) + " showed " + string.Join("", Enumerable.Range(0, 4).Select(i => typed.Digit[row * 4 + i] < 0 ? "?" : typed.Digit[row * 4 + i].ToString())) + " after typing " + string.Join("", code);
                            Press("CLEAR", page.Clear.X + page.Clear.Width / 2, page.Clear.Y + page.Clear.Height / 2, 400);
                            return false;
                        }
                    }
            }
            Press("TRY CODE", page.Try.X + page.Try.Width / 2, page.Try.Y + page.Try.Height / 2, 1200);
            for (int look = 0; look < 5; look++)
            {
                using (var f = Capture())
                {
                    if (look == 0) CheckForPurchasePrompt(Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None));
                    after = ReadSafe(f);

                    if (!after.Page && look < 4 && CloseTerritoryToasts()) { Wait(500); continue; }
                    if (after.Page && (after.Done || after.GuessNo != page.GuessNo && after.GuessNo >= 0 || after.SafesLeft >= 0 && page.SafesLeft >= 0 && after.SafesLeft < page.SafesLeft
                                       || after.Guesses >= 0 && page.Guesses >= 0 && after.Guesses < page.Guesses))
                        return true;
                }
                Wait(700);
            }
            if (after != null && !after.Page) { after = null; return true; }
            why = "TRY CODE changed nothing on the page";
            return false;
        }
    }
}
