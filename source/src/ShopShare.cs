using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace IdleMafiaBot
{

    static class ShopShare
    {
        public const string Url = "https://afkmacro.com/api/shop";

        public static Func<bool> On = () => false;
        public static Action<string> Log = s => { };

        public static string UrlOverride = null;

        public static readonly string Id = Guid.NewGuid().ToString("N");

        static readonly object gate = new object();
        static readonly Random rnd = new Random();
        static DateTime asked = DateTime.MinValue;
        static DateTime go = DateTime.MinValue;
        static DateTime done = DateTime.MinValue;
        static byte[] keptBody;
        static DateTime keptFor = DateTime.MinValue;
        static DateTime lastSaid = DateTime.MinValue;
        static DateTime lastSent = DateTime.MinValue;
        static int sentSince;

        static bool Same(DateTime a, DateTime b) { return a != DateTime.MinValue && b != DateTime.MinValue && Math.Abs((a - b).TotalSeconds) < 60; }

        public static bool Enabled()
        {
#if ANDROID || MAC
            return false;
#else
            try { return On(); } catch (Exception) { return false; }
#endif
        }

        public static void Saw(DateTime stockEnd)
        {
            if (!Enabled() || stockEnd == DateTime.MinValue || stockEnd < DateTime.UtcNow.AddSeconds(40)) return;
            int wait;
            lock (gate)
            {
                if (Same(asked, stockEnd) || Same(done, stockEnd)) return;
                asked = stockEnd;
                wait = rnd.Next(5, 61);
            }
            var t = new Thread(() =>
            {
                try
                {
                    Thread.Sleep(wait * 1000);
                    if (!Enabled() || DateTime.UtcNow > stockEnd.AddSeconds(-30)) return;
                    bool yes = Ask(stockEnd);
                    byte[] body = null;
                    lock (gate)
                    {
                        if (!yes || Same(done, stockEnd)) return;
                        if (keptBody != null && Same(keptFor, stockEnd)) { body = keptBody; done = stockEnd; keptBody = null; }
                        else go = stockEnd;
                    }
                    if (body != null) Send(body);
                }
                catch (Exception e) { Quiet("Shop feed sharing: not asked (" + e.GetType().Name + ")"); }
            }) { IsBackground = true, Name = "shop share ask", Priority = ThreadPriority.BelowNormal };
            t.Start();
        }

        public static DateTime Due(DateTime now)
        {
            lock (gate)
            {
                if (go == DateTime.MinValue || Same(done, go)) return DateTime.MinValue;
                if (go < now.AddSeconds(25)) { go = DateTime.MinValue; return DateTime.MinValue; }
                return go;
            }
        }

        public static void Done(DateTime stockEnd)
        {
            lock (gate) { done = stockEnd; if (Same(go, stockEnd)) go = DateTime.MinValue; }
        }

        public static void Offer(Game.ShopFeedShot shot, DateTime utc)
        {
            if (!Enabled() || shot == null || shot.Picture == null || shot.StockSeconds < 0) return;
            var end = utc.AddSeconds(shot.StockSeconds);
            bool now, keep;
            lock (gate)
            {
                if (Same(done, end)) return;
                now = Same(go, end);
                keep = !now && Same(asked, end);
                if (!now && !keep) return;
            }
            byte[] body = Body(shot, utc);
            lock (gate)
            {
                if (body == null) { done = end; go = DateTime.MinValue; return; }
                if (now) { done = end; go = DateTime.MinValue; }
                else { keptBody = body; keptFor = end; return; }
            }
            var t = new Thread(() => { try { Send(body); } catch (Exception e) { Quiet("Shop feed sharing: not sent (" + e.GetType().Name + ")"); } })
                { IsBackground = true, Name = "shop share send", Priority = ThreadPriority.BelowNormal };
            t.Start();
        }

        public static void SendNow(Game.ShopFeedShot shot, DateTime utc)
        {
            if (!Enabled() || shot == null || shot.Picture == null || shot.StockSeconds < 0) return;
            byte[] body = Body(shot, utc);
            if (body == null) return;
            var t = new Thread(() => { try { Send(body); } catch (Exception e) { Quiet("Shop feed sharing: not sent (" + e.GetType().Name + ")"); } })
                { IsBackground = true, Name = "shop share send", Priority = ThreadPriority.BelowNormal };
            t.Start();
        }

        internal static byte[] Body(Game.ShopFeedShot shot, DateTime utc)
        {
            if (shot.Items.Count < 1 || shot.Items.Count > 60) return null;
            byte[] jpg = Jpg(shot.Picture);
            if (jpg == null) return null;
            string json = Game.ShopFeedJson(shot, utc);
            json = "{\"id\":\"" + Id + "\"," + json.Substring(1);
            var text = Encoding.UTF8.GetBytes(json);
            var ms = new MemoryStream();
            ms.Write(Encoding.ASCII.GetBytes("IMB2"), 0, 4);
            ms.Write(BitConverter.GetBytes(text.Length), 0, 4);
            ms.Write(text, 0, text.Length);
            ms.Write(jpg, 0, jpg.Length);
            return ms.ToArray();
        }

        internal static byte[] Jpg(Bitmap b)
        {
            Bitmap small = null;
            try
            {
                var use = b;
                if (b.Width > 800)
                {
                    int h = Math.Max(1, (int)Math.Round(b.Height * 800.0 / b.Width));
                    small = new Bitmap(800, h, PixelFormat.Format24bppRgb);
                    using (var g = Graphics.FromImage(small))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(b, 0, 0, 800, h);
                    }
                    use = small;
                }
                var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                foreach (var q in new[] { 85L, 70L, 55L })
                    using (var ps = new EncoderParameters(1))
                    using (var ms = new MemoryStream())
                    {
                        ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, q);
                        use.Save(ms, codec, ps);
                        if (ms.Length <= 1400000) return ms.ToArray();
                    }
                return null;
            }
            finally { if (small != null) small.Dispose(); }
        }

        static string Base() { return (UrlOverride ?? Url).TrimEnd('/'); }

        static HttpWebRequest Request(string url, string method)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.UserAgent = "IdleMafiaBot/" + Program.Version;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 30000;
            req.AllowAutoRedirect = false;
            return req;
        }

        static bool Ask(DateTime stockEnd)
        {
            string url = Base() + "/need?next=" + Uri.EscapeDataString(stockEnd.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)) + "&id=" + Id;
            try
            {
                var req = Request(url, "GET");
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return (int)resp.StatusCode == 200 && Regex.IsMatch(r.ReadToEnd(), "\"go\"\\s*:\\s*true");
            }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                Quiet("Shop feed sharing: not asked - " + (r != null ? "the site answered " + (int)r.StatusCode : "no connection"));
                if (r != null) r.Close();
                return false;
            }
        }

        static void Send(byte[] body)
        {
            try
            {
                var req = Request(Base(), "POST");
                req.ContentType = "application/x-imb-shop";
                req.ContentLength = body.Length;
                using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                using (var resp = (HttpWebResponse)req.GetResponse())
                    if ((int)resp.StatusCode / 100 == 2)
                    {
                        int n;
                        lock (gate) { n = ++sentSince; if (DateTime.UtcNow < lastSent.AddHours(1)) return; lastSent = DateTime.UtcNow; sentSince = 0; }
                        Log("Shop feed sharing: sent the shop's stock (" + n + " since the last line)");
                    }
            }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                Quiet("Shop feed sharing: not sent - " + (r != null ? "the site answered " + (int)r.StatusCode : "no connection"));
                if (r != null) r.Close();
            }
        }

        static void Quiet(string line)
        {
            lock (gate)
            {
                if (DateTime.UtcNow < lastSaid.AddHours(1)) return;
                lastSaid = DateTime.UtcNow;
            }
            Log(line);
        }
    }
}
