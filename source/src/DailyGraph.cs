using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
#if !ANDROID
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
#endif

namespace IdleMafiaBot
{

    static class DailyGraph
    {
        public const int W = 800, H = 400;

        public sealed class Day
        {
            public string Date;
            public double Cash;
            public int Level = -1;
            public int Wins, Fights;
        }

        public static List<Day> From(List<KeyValuePair<StatDay, int>> parts, string day)
        {
            DateTime end;
            if (!DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out end)) return new List<Day>();
            var byDay = new Dictionary<string, StatDay>();
            foreach (var kv in parts ?? new List<KeyValuePair<StatDay, int>>())
                if (kv.Key != null && !byDay.ContainsKey(kv.Key.Day)) byDay[kv.Key.Day] = kv.Key;
            var list = new List<Day>();
            for (int i = 13; i >= 0; i--)
            {
                string d = end.AddDays(-i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                StatDay s;
                if (byDay.TryGetValue(d, out s))
                    list.Add(new Day { Date = d, Cash = s.Totals.FightCash, Level = s.Level, Wins = s.Totals.Wins, Fights = s.Totals.Fights });
                else list.Add(new Day { Date = d });
            }
            int first = list.FindIndex(x => x.Cash > 0 || x.Fights > 0 || x.Level > 0);
            if (first < 0) return new List<Day>();
            return list.Skip(Math.Min(first, list.Count - 7)).ToList();
        }

        public static byte[] Png(List<Day> days, string title)
        {
#if ANDROID
            return null;
#else
            try
            {
                if (days == null || days.Count == 0) return null;
                using (var b = Draw(days, title))
                using (var ms = new MemoryStream())
                {
                    b.Save(ms, ImageFormat.Png);
                    return ms.ToArray();
                }
            }
            catch (Exception) { return null; }
#endif
        }

#if !ANDROID

        static readonly Color Bg = Color.FromArgb(14, 12, 10), Card = Color.FromArgb(26, 22, 17), Edge = Color.FromArgb(58, 48, 30),
            Gold = Color.FromArgb(232, 186, 74), GoldDim = Color.FromArgb(110, 90, 44), Text = Color.FromArgb(243, 233, 210),
            Text2 = Color.FromArgb(160, 148, 124), Grid = Color.FromArgb(44, 38, 29);

        static FontFamily Family(bool bold)
        {
            foreach (var name in bold ? new[] { "Segoe UI Black", "Segoe UI", "DejaVu Sans", "Liberation Sans", "Noto Sans", "Arial" }
                                      : new[] { "Segoe UI", "DejaVu Sans", "Liberation Sans", "Noto Sans", "Arial" })
                try { var f = new FontFamily(name); if (f.Name.Length > 0) return f; } catch (Exception) { }
            return FontFamily.GenericSansSerif;
        }

        internal static Bitmap Draw(List<Day> days, string title)
        {
            var b = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b))
            using (var big = new Font(Family(true), 30, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var head = new Font(Family(true), 20, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var label = new Font(Family(false), 15, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var small = new Font(Family(false), 13, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Bg);
                var last = days[days.Count - 1];
                using (var gold = new SolidBrush(Gold)) g.DrawString(title ?? "", head, gold, 22, 16);
                string span = "Last " + days.Count + " days";
                using (var dim = new SolidBrush(Text2))
                {
                    var sz = g.MeasureString(span, label);
                    g.DrawString(span, label, dim, W - 22 - sz.Width, 20);
                }
                int top = 58, gap = 14, pw = (W - 2 * 18 - 2 * gap) / 3, ph = H - top - 18;
                Panel(g, new Rectangle(18, top, pw, ph), "Cash won", SafehouseInfo.Money(last.Cash),
                    days.Select(d => d.Cash).ToList(), false, big, label, small, days);
                int lv = last.Level > 0 ? last.Level : days.Where(d => d.Level > 0).Select(d => d.Level).LastOrDefault();
                Panel(g, new Rectangle(18 + pw + gap, top, pw, ph), "Level", lv > 0 ? lv.ToString(CultureInfo.InvariantCulture) : "-",
                    days.Select(d => (double)d.Level).ToList(), true, big, label, small, days);
                Panel(g, new Rectangle(18 + 2 * (pw + gap), top, pw, ph), "Fights won", last.Wins.ToString("N0", CultureInfo.InvariantCulture)
                    + (last.Fights > 0 ? " of " + last.Fights.ToString("N0", CultureInfo.InvariantCulture) : ""),
                    days.Select(d => (double)d.Wins).ToList(), false, big, label, small, days);
            }
            return b;
        }

        static string Short(string date)
        {
            DateTime d;
            return DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d.ToString("d MMM", CultureInfo.InvariantCulture) : date;
        }

        static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static void Panel(Graphics g, Rectangle r, string name, string now, List<double> values, bool line, Font big, Font label, Font small, List<Day> days)
        {
            using (var path = Round(r, 14))
            using (var fill = new SolidBrush(Card))
            using (var edge = new Pen(Edge, 2))
            {
                g.FillPath(fill, path);
                g.DrawPath(edge, path);
            }
            using (var dim = new SolidBrush(Text2))
            using (var text = new SolidBrush(Text))
            {
                g.DrawString(name.ToUpperInvariant(), label, dim, r.X + 16, r.Y + 14);

                float size = big.Size;
                Font f = big;
                while (g.MeasureString(now, f).Width > r.Width - 28 && size > 14)
                {
                    if (f != big) f.Dispose();
                    size -= 2;
                    f = new Font(big.FontFamily, size, FontStyle.Bold, GraphicsUnit.Pixel);
                }
                g.DrawString(now, f, text, r.X + 14, r.Y + 36);
                if (f != big) f.Dispose();
            }

            var c = new Rectangle(r.X + 16, r.Y + 92, r.Width - 32, r.Height - 92 - 34);
            var known = values.Where(v => v > 0).ToList();
            double max = known.Count > 0 ? known.Max() : 0, min = line && known.Count > 0 ? known.Min() : 0;
            if (line && max - min < 2) { min = Math.Max(0, min - 1); max = min + 2; }
            using (var grid = new Pen(Grid, 1))
                for (int i = 0; i <= 2; i++) { int y = c.Y + c.Height * i / 2; g.DrawLine(grid, c.X, y, c.Right, y); }
            int n = values.Count;
            float step = (float)c.Width / n;
            if (max > 0)
            {
                if (!line)
                {
                    using (var dimGold = new SolidBrush(GoldDim))
                    using (var gold = new SolidBrush(Gold))
                        for (int i = 0; i < n; i++)
                        {
                            if (values[i] <= 0) continue;
                            float h = (float)(values[i] / max * c.Height);
                            float bw = Math.Max(3, step * 0.62f);
                            float x = c.X + step * i + (step - bw) / 2;
                            g.FillRectangle(i == n - 1 ? gold : dimGold, x, c.Bottom - Math.Max(2, h), bw, Math.Max(2, h));
                        }
                }
                else
                {
                    var pts = new List<PointF>();
                    for (int i = 0; i < n; i++)
                        if (values[i] > 0) pts.Add(new PointF(c.X + step * i + step / 2, (float)(c.Bottom - (values[i] - min) / (max - min) * c.Height)));
                    using (var pen = new Pen(Gold, 3) { LineJoin = LineJoin.Round })
                        if (pts.Count >= 2) g.DrawLines(pen, pts.ToArray());
                    using (var dot = new SolidBrush(GoldDim))
                    using (var gold = new SolidBrush(Gold))
                        for (int i = 0; i < pts.Count; i++)
                        {
                            bool lastOne = i == pts.Count - 1 && values[n - 1] > 0;
                            float rad = lastOne ? 6 : 3.5f;
                            g.FillEllipse(lastOne ? gold : dot, pts[i].X - rad, pts[i].Y - rad, rad * 2, rad * 2);
                        }
                }
            }
            else
                using (var dim = new SolidBrush(Text2))
                {
                    var sz = g.MeasureString("Nothing yet", small);
                    g.DrawString("Nothing yet", small, dim, c.X + (c.Width - sz.Width) / 2, c.Y + (c.Height - sz.Height) / 2);
                }

            using (var dim = new SolidBrush(Text2))
            {
                string a = Short(days[0].Date), z = Short(days[n - 1].Date);
                g.DrawString(a, small, dim, c.X - 2, c.Bottom + 10);
                var sz = g.MeasureString(z, small);
                g.DrawString(z, small, dim, c.Right - sz.Width + 2, c.Bottom + 10);
            }
        }
#endif
    }
}
