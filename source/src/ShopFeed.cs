using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace IdleMafiaBot
{

    sealed partial class Game
    {
        public sealed class ShopFeedShot
        {
            public Bitmap Picture;
            public List<ShopItem> Items = new List<ShopItem>();
            public int StockSeconds = -1;
        }

        public ShopFeedShot ShotShop(DateTime lastStockEnd)
        {
            if (!OpenTab(Tab.Shop, true)) return null;
            ShopPage page = null;
            for (int look = 0; look < 5 && page == null; look++)
            {
                if (look > 0) Wait(700);
                using (var f = Capture()) page = ReadShop(f, true);
            }
            if (page == null) return null;
            var shot = new ShopFeedShot { StockSeconds = page.StockSeconds };

            if (page.StockSeconds >= 0 && Math.Abs((DateTime.UtcNow.AddSeconds(page.StockSeconds) - lastStockEnd).TotalSeconds) < 60) return shot;
            int x =page.Cash.X + page.Cash.Width / 2, y = page.Cash.Y + page.Cash.Height / 2;
            Scroll(x, y, 15);
            Wait(500);
            var cuts = new List<Bitmap>();
            var seen = new HashSet<string>();
            string before = null;
            bool end = false;
            try
            {
                for (int look = 0; look < 12; look++)
                {
                    using (var f = Capture())
                    {
                        if (!f.Sendable) return null;
                        page = ReadShop(f, true);
                        if (page == null) return null;
                        if (before != null && page.Signature == before) { end = true; break; }
                        before = page.Signature;
                        var r = Rectangle.Intersect(page.Cash, new Rectangle(0, 0, f.Width, f.Height));
                        if (r.Width < 20 || r.Height < 20) return null;
                        cuts.Add(f.Bitmap.Clone(r, PixelFormat.Format32bppArgb));
                        foreach (var i in page.Items)
                        {
                            string key = i.Name != null ? Parse.Key(i.Name) : "?" + i.Price + "/" + i.Rarity;
                            if (seen.Add(key)) shot.Items.Add(i);
                            else if (i.Name != null)
                            {

                                var had = shot.Items.First(o => o.Name != null && Parse.Key(o.Name) == key);
                                if (had.Rarity < 0 && i.Rarity >= 0) had.Rarity = i.Rarity;
                                if (had.Price < 0 && i.Price >= 0) { had.Price = i.Price; had.PriceText = i.PriceText; }
                            }
                        }
                    }
                    Scroll(x, y, -Math.Max(1, Math.Min(4, (page.Cash.Height - 150) / 98)));
                    Wait(500);
                }

                if (cuts.Count == 0 || !end) return null;

                if (!WholeList(cuts)) return null;
                bool joined;
                var stitched = Stitch(cuts, out joined);
                if (!joined) { stitched.Dispose(); return null; }
                shot.Picture = stitched;
                return shot;
            }
            finally
            {
                foreach (var c in cuts) c.Dispose();

                Scroll(x, y, 15);
                Wait(300);
            }
        }

        public int ShopStockSeconds()
        {
            if (!OpenTab(Tab.Shop, true)) return -1;
            for (int look = 0; look < 3; look++)
            {
                if (look > 0) Wait(700);
                using (var f = Capture())
                {
                    var page = ReadShop(f);
                    if (page != null) return page.StockSeconds;
                }
            }
            return -1;
        }

        internal static Bitmap Stitch(List<Bitmap> cuts)
        {
            bool joined;
            return Stitch(cuts, out joined);
        }

        internal static Bitmap Stitch(List<Bitmap> cuts, out bool joined)
        {
            joined = true;
            int w = cuts.Min(c => c.Width);
            var rows = new List<int[]>();
            Func<Bitmap, List<int[]>> rowsOf = b =>
            {
                var list = new List<int[]>();
                var data = b.LockBits(new Rectangle(0, 0, w, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    for (int yy = 0; yy < b.Height; yy++)
                    {
                        var row = new int[w];
                        System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + yy * data.Stride, row, 0, w);
                        list.Add(row);
                    }
                }
                finally { b.UnlockBits(data); }
                return list;
            };
            List<int[]> last = null;

            int band = 0;
            if (cuts.Count >= 2)
            {
                var r0 = rowsOf(cuts[0]);
                var r1 = rowsOf(cuts[1]);
                if (!Same(r0, r1, w)) band = FixedTop(r0, r1, w);
            }
            foreach (var c in cuts)
            {
                var now = rowsOf(c);
                if (last == null)
                {

                    int from = band;
                    if (band > 0)
                    {
                        int top = from;
                        while (top < now.Count - 1 && DarkPlain(now[top], w)) top++;
                        from = Math.Max(band, top - 4);
                    }
                    rows.AddRange(now.GetRange(from, now.Count - from));
                    last = now;
                    continue;
                }

                int head = FixedTop(last, now, w);
                if (head >= Math.Min(last.Count, now.Count) / 3 && Same(last, now, w)) continue;
                var a = last.GetRange(head, last.Count - head);
                var b = now.GetRange(head, now.Count - head);
                int d = ShiftOf(a, b, w);
                if (d < 0) { joined = false; for (int i = head; i < now.Count; i++) rows.Add(now[i]); last = now; continue; }

                int overlap = Math.Min(a.Count - d, b.Count);
                int m = overlap / 2;
                int drop = last.Count - (head + d + m);
                if (drop > 0 && drop <= rows.Count) rows.RemoveRange(rows.Count - drop, drop);
                for (int i = head + m; i < now.Count; i++) rows.Add(now[i]);
                last = now;
            }

            var bar = FindScrollBar(cuts[0]);
            if (bar != null && rows.Count > 8)
            {
                for (int yy = 0; yy < rows.Count; yy++)
                {
                    var row = (int[])rows[yy].Clone();
                    bool edge = yy < 3 || yy >= rows.Count - 3;
                    for (int xx = bar.X0; xx <= bar.X1 && xx < w; xx++)
                    {

                        bool corner = (xx == bar.X0 || xx == bar.X1) && (yy < 4 || yy >= rows.Count - 4);
                        row[xx] = edge || corner ? bar.TrackArgb : bar.ThumbArgb;
                    }
                    rows[yy] = row;
                }
            }
            int ow = w;
            var bmp = new Bitmap(ow, Math.Max(1, rows.Count), PixelFormat.Format32bppArgb);
            var outData = bmp.LockBits(new Rectangle(0, 0, ow, bmp.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int yy = 0; yy < rows.Count; yy++)
                    System.Runtime.InteropServices.Marshal.Copy(rows[yy], 0, outData.Scan0 + yy * outData.Stride, ow);
            }
            finally { bmp.UnlockBits(outData); }
            return bmp;
        }

        static bool DarkPlain(int[] row, int w)
        {
            int lo = 255, hi = 0;
            for (int xx = 2; xx < w * 94 / 100; xx += 3)
            {
                int p = row[xx];
                int l = (((p >> 16) & 255) + ((p >> 8) & 255) + (p & 255)) / 3;
                if (l < lo) lo = l;
                if (l > hi) hi = l;
            }
            return hi < 45 && hi - lo <= 8;
        }

        internal sealed class ScrollBar
        {
            public int X0, X1, TrackTop, TrackBottom, ThumbTop, ThumbBottom, TrackArgb, ThumbArgb;

            public int Slack { get { return Math.Max(8, (TrackBottom - TrackTop) / 40); } }
            public bool AtTop { get { return ThumbTop - TrackTop <= Slack; } }
            public bool AtBottom { get { return TrackBottom - ThumbBottom <= Slack; } }
        }

        static int Lum(int p) { return (((p >> 16) & 255) + ((p >> 8) & 255) + (p & 255)) / 3; }

        static bool Grey(int p)
        {
            int r = (p >> 16) & 255, g = (p >> 8) & 255, b = p & 255;
            return Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) <= 14;
        }

        internal static ScrollBar FindScrollBar(Bitmap b)
        {
            int w = b.Width, h = b.Height;
            if (w < 40 || h < 60) return null;
            int x0 = w * 90 / 100;
            var cols = new int[w - x0][];

            var data = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var line = new int[w];
                for (int i = 0; i < cols.Length; i++) cols[i] = new int[h];
                for (int yy = 0; yy < h; yy++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + yy * data.Stride, line, 0, w);
                    for (int i = 0; i < cols.Length; i++) cols[i][yy] = line[x0 + i];
                }
            }
            finally { b.UnlockBits(data); }

            var runTop = new int[cols.Length];
            var runLen = new int[cols.Length];
            int best = -1;
            for (int i = 0; i < cols.Length; i++)
            {
                int start = -1;
                for (int yy = 0; yy <= h; yy++)
                {
                    bool on = yy < h && Lum(cols[i][yy]) >= 44 && Grey(cols[i][yy]);
                    if (on && start < 0) start = yy;
                    else if (!on && start >= 0)
                    {
                        if (yy - start > runLen[i]) { runLen[i] = yy - start; runTop[i] = start; }
                        start = -1;
                    }
                }
                if (runLen[i] >= h / 10 && runLen[i] <= h * 97 / 100 && (best < 0 || runLen[i] > runLen[best])) best = i;
            }
            if (best < 0) return null;

            int a = best, z = best;
            Func<int, bool> alike = i => runLen[i] >= runLen[best] * 8 / 10 && Math.Abs(runTop[i] - runTop[best]) <= Math.Max(4, runLen[best] / 10);
            while (a > 0 && alike(a - 1)) a--;
            while (z < cols.Length - 1 && alike(z + 1)) z++;

            if (z - a + 1 > Math.Max(4, w * 5 / 100) || z - a + 1 < Math.Max(4, w / 150) || z >= cols.Length - 1) return null;
            int mid = (a + z) / 2;
            var c = cols[mid];
            int top = runTop[best], bottom = runTop[best] + runLen[best] - 1;

            int ym = (top + bottom) / 2;
            for (int i = a; i <= z; i++) if (Math.Abs(Lum(cols[i][ym]) - Lum(c[ym])) > 8) return null;

            while (top > 0 && Lum(c[top - 1]) >= 44 && Grey(c[top - 1])) top--;
            while (bottom < h - 1 && Lum(c[bottom + 1]) >= 44 && Grey(c[bottom + 1])) bottom++;
            int thumbLum = Lum(c[(top + bottom) / 2]);

            int gapUp = top, gapDown = h - 1 - bottom;
            int trackAt = gapUp >= gapDown ? top / 2 : (bottom + h) / 2;
            int trackLum = Lum(c[trackAt]);
            int trackTop = top, trackBottom = bottom;
            if (Math.Max(gapUp, gapDown) >= 3 && trackLum < thumbLum - 10)
            {

                Func<int, bool> track = yy => Grey(c[yy]) && Lum(c[yy]) >= trackLum - 3 && Lum(c[yy]) <= thumbLum + 3;
                while (trackTop > 0 && track(trackTop - 1)) trackTop--;
                while (trackBottom < h - 1 && track(trackBottom + 1)) trackBottom++;
            }
            return new ScrollBar
            {
                X0 = x0 + a, X1 = x0 + z, TrackTop = trackTop, TrackBottom = trackBottom, ThumbTop = top, ThumbBottom = bottom,
                TrackArgb = c[trackAt] | unchecked((int)0xFF000000), ThumbArgb = c[(top + bottom) / 2] | unchecked((int)0xFF000000),
            };
        }

        internal static bool WholeList(List<Bitmap> cuts)
        {
            if (cuts.Count == 0) return false;
            var first = FindScrollBar(cuts[0]);
            var last = FindScrollBar(cuts[cuts.Count - 1]);
            if (first == null && last == null) return true;
            return first != null && last != null && first.AtTop && last.AtBottom;
        }

        internal static int FixedTop(List<int[]> prev, List<int[]> next, int w)
        {
            int h = Math.Min(prev.Count, next.Count), top = 0;
            while (top < h / 3 && RowDiff(prev[top], next[top], w) <= 6) top++;
            return top;
        }

        static bool Same(List<int[]> a, List<int[]> b, int w)
        {
            int h = Math.Min(a.Count, b.Count);
            for (int i = 0; i < h; i += 4) if (RowDiff(a[i], b[i], w) > 6) return false;
            return true;
        }

        internal static int ShiftOf(List<int[]> prev, List<int[]> next, int w)
        {
            int h = Math.Min(prev.Count, next.Count);
            int minOverlap = Math.Max(20, h / 5);
            double best = 0;
            int bestD = -1;
            for (int d = 1; d <= prev.Count - minOverlap; d++)
            {
                int overlap = Math.Min(prev.Count - d, next.Count);
                int alike = 0, n = 0, total = (overlap + 1) / 2;
                for (int i = 0; i < overlap; i += 2)
                {
                    n++;
                    if (RowDiff(prev[i + d], next[i], w) <= 10) alike++;
                    else if ((double)(alike + total - n) / total <= best) break;
                }
                double score = total > 0 ? (double)alike / total : 0;
                if (score > best + 1e-9) { best = score; bestD = d; }
            }
            return best >= 0.7 ? bestD : -1;
        }

        static double RowDiff(int[] a, int[] b, int w)
        {
            double diff = 0;
            int n = 0;
            for (int xx = 2; xx < w * 94 / 100; xx += 7)
            {
                int p = a[xx], q = b[xx];
                diff += Math.Abs(((p >> 16) & 255) - ((q >> 16) & 255)) + Math.Abs(((p >> 8) & 255) - ((q >> 8) & 255)) + Math.Abs((p & 255) - (q & 255));
                n++;
            }
            return n > 0 ? diff / n : 0;
        }

        internal static int NewRowsFrom(List<int[]> prev, List<int[]> next, int w)
        {
            int h = Math.Min(prev.Count, next.Count);
            int minOverlap = Math.Max(20, h / 5);
            double best = double.MaxValue;
            int bestD = -1;
            for (int d = 1; d <= h - minOverlap; d++)
            {
                int overlap = h - d;
                double diff = 0;
                int n = 0;
                for (int i = 0; i < overlap; i += 3)
                {
                    var a = prev[i + d];
                    var b = next[i];
                    for (int xx = 2; xx < w * 94 / 100; xx += 7)
                    {
                        int p = a[xx], q = b[xx];
                        diff += Math.Abs(((p >> 16) & 255) - ((q >> 16) & 255)) + Math.Abs(((p >> 8) & 255) - ((q >> 8) & 255)) + Math.Abs((p & 255) - (q & 255));
                        n++;
                    }
                    if (n > 0 && diff / n > best) break;
                }
                double mean = n > 0 ? diff / n : double.MaxValue;
                if (mean < best) { best = mean; bestD = d; }
            }

            return best <= 12 && bestD > 0 ? h - bestD : -1;
        }

        public static string WriteShopFeed(ShopFeedShot shot, string dir, DateTime utc)
        {
            Directory.CreateDirectory(dir);
            string stamp = "shop-" + utc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string png = Path.Combine(dir, stamp + ".png"), json = Path.Combine(dir, stamp + ".json");
            shot.Picture.Save(png + ".part", ImageFormat.Png);
            if (File.Exists(png)) File.Delete(png);
            File.Move(png + ".part", png);
            File.WriteAllText(json + ".part", ShopFeedJson(shot, utc), new UTF8Encoding(false));
            if (File.Exists(json)) File.Delete(json);
            File.Move(json + ".part", json);
            return json;
        }

        public static string ShopFeedJson(ShopFeedShot shot, DateTime utc)
        {
            var sb = new StringBuilder();
            sb.Append("{\"at\":\"").Append(utc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)).Append('"');
            if (shot.StockSeconds >= 0)
                sb.Append(",\"nextStock\":\"").Append(utc.AddSeconds(shot.StockSeconds).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)).Append('"');
            sb.Append(",\"items\":[");
            for (int i = 0; i < shot.Items.Count; i++)
            {
                var it = shot.Items[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"name\":").Append(it.Name == null ? "null" : JsonText(it.Name));
                sb.Append(",\"rarity\":").Append(it.Rarity >= 0 && it.Rarity < Rarities.Length ? JsonText(Rarities[it.Rarity]) : "null");
                sb.Append(",\"rarityIndex\":").Append(it.Rarity.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"price\":").Append(it.Price < 0 ? "null" : JsonText(it.Gold ? it.Price.ToString(CultureInfo.InvariantCulture) + " gold" : SafehouseInfo.Money(it.Price)));
                sb.Append(",\"gold\":").Append(it.Gold ? "true" : "false").Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        static string JsonText(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char ch in s)
            {
                if (ch == '"' || ch == '\\') sb.Append('\\').Append(ch);
                else if (ch < 32) sb.Append("\\u").Append(((int)ch).ToString("x4"));
                else sb.Append(ch);
            }
            return sb.Append('"').ToString();
        }
    }
}
