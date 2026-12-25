using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace IdleMafiaBot
{
    enum Tab { Safehouse, Jobs, Properties, Inventory, Collection, Shop, Fight, Bank, Operations, Contracts, Crew, Bosses, Family, Territory, Rankings, Trade, BlackMarket, Heists }
    enum ButtonState { None, Ready, Dim, Locked }

    sealed class Header
    {
        public string Name, Family;
        public Rectangle NameBox;
        public Rectangle BadgeInk;
        public int Level = -1, Xp = -1, XpNext = -1, SkillPoints = -1;
        public int Energy = -1, EnergyMax = -1, EnergyTick = -1;
        public int Stamina = -1, StaminaMax = -1, StaminaTick = -1;
        public int Health = -1, HealthMax = -1;
        public double Cash = -1, Banked = -1;
        public bool HealthAtLeast(int pct) { return Health >= 0 && HealthMax > 0 && Health * 100 >= pct * HealthMax; }
    }

    sealed class JobCard
    {
        public JobInfo Info;
        public string Name, ButtonText = "", Mastery;
        public Rectangle NameBox, MasteryBar;
        public bool BarGuessed;
        public Point ButtonAt;
        public Point StateAt;
        public int Cost = -1, Xp = -1;
        public ButtonState Button;
        public int NameY { get { return NameBox.Y; } }
    }

    sealed class HeistRow { public int Top; public Point HelpAt; public string Name = ""; public string Host = ""; public string HelpText = ""; public int XpPerHelp = -1, Energy = -1; public bool CanHelp, YourFamily; }

    sealed class FightRow { public int Index; public Point AttackAt, NameAt; public string AttackText = "", Name = "", Family = ""; public int Level = -1; public int Respect = -1; public int Steal = -1; public int StaminaCost = 5; public int Prestige = -1; public bool Ready, War, NoFamily, LevelUnsure; }
    sealed class OpSlot { public int Index; public string Name = ""; public int SecondsLeft = -1; public bool Running, Locked, Done, Pass; public OcrLine Collect; }
    sealed class OpRow { public string Name; public int Y; public Point StartAt; public string StartText = ""; public int Seconds = -1; public int Xp = -1; public bool CanStart; public int Page; }
    sealed class CityHeader { public int Index; public int Y; public bool Collapsed; public Point ButtonAt; }

    sealed class StopException : Exception { public StopException() : base("stopped") { } }
    sealed class NeedUserException : Exception { public NeedUserException(string m) : base(m) { } }

    sealed partial class Game
    {
        public const int RED = 0xBA4A3E, BLUE = 0x5B8FB9, HEADER_BG = 0x1A1A1C;
        public readonly RobloxWindow Win = new RobloxWindow();
        readonly Action<string> log;
        readonly Func<bool> stopRequested;
        readonly Dictionary<string, int> jobScroll = new Dictionary<string, int>();

        public Game(Action<string> log, Func<bool> stopRequested)
        {
            this.log = log;
            this.stopRequested = stopRequested;
        }

        public Func<bool> UserBack = () => false;

        public void Check()
        {
            if (stopRequested()) throw new StopException();
            if (UserBack()) throw new UserBusyException();
        }

        public void Wait(int ms)
        {
            int end = Environment.TickCount + ms;
            while (end - Environment.TickCount > 0) { Check(); Thread.Sleep(Math.Min(100, Math.Max(1, end - Environment.TickCount))); }
        }

        public Frame Capture() { Check(); return Win.Capture(); }

        public string ProblemsDir;

        public Action<string, string> Saved;

        public Action<string, bool> Failed;

        public void NoteFailure(string reason) { var h = Failed; if (h != null) h(reason, true); }

        readonly Dictionary<string, DateTime> lastShot = new Dictionary<string, DateTime>();

        public int Shots { get; private set; }

        public const string Covered = "-covered";

        public volatile string Tag;

        public void Snapshot(string reason, int minMinutes = 0, bool keep = false, bool failure = true, Bitmap picture = null)
        {
            var failed = Failed;
            if (failure && !keep && failed != null) failed(reason, false);
            if (string.IsNullOrEmpty(ProblemsDir)) return;
            bool eventUp = false, rulingUp = false, decreesUp = false, checkUp = false;
            try
            {
                string slug = Regex.Replace(reason ?? "problem", @"[^A-Za-z0-9]+", "-").Trim('-');
                if (slug.Length > 60) slug = slug.Substring(0, 60);
                var tag = Tag;
                if (!string.IsNullOrEmpty(tag)) slug += "-" + Regex.Replace(tag, @"[^A-Za-z0-9]+", "");
                DateTime shot;

                if (minMinutes > 0 && !lastShot.ContainsKey(slug)) lastShot[slug] = ShotOnDisk(slug);
                if (minMinutes > 0 && lastShot.TryGetValue(slug, out shot) && DateTime.UtcNow < shot.AddMinutes(minMinutes)) return;
                string active = System.IO.Path.Combine(ProblemsDir, "active");
                if (keep && SeenBefore(slug)) return;
                string dir = keep ? System.IO.Path.Combine(active, "first seen") : active;
                System.IO.Directory.CreateDirectory(dir);
                string file = System.IO.Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + slug + ".png");
                bool sendable;
                using (var f = picture != null ? new Frame(Frame.Marked(picture, new Bitmap(picture))) : Win.Capture())
                {

                    eventUp = picture == null && failure && !keep && !EventPopupX(f).IsEmpty;
                    sendable = f.Sendable;

                    if (!sendable) file = file.Substring(0, file.Length - 4) + Covered + ".png";

                    string rulingText;
                    if (picture == null && failure && !keep && !SeasonX(f).IsEmpty)
                    {
                        rulingUp = true;
                        log("(One of the game's own windows - the season's results, a Tournament match, MAIL or the Takedown's leaderboard - was over the game just then - closed. No picture kept.)");
                        goto done;
                    }
                    if (picture == null && failure && !keep && !RulingFamilyX(f, out rulingText).IsEmpty)
                    {
                        rulingUp = true;
                        log("(The ruling family's window was over the game just then - closed. No picture kept.)");
                        goto done;
                    }

                    if (picture == null && failure && !keep && !MatchWindowX(f).IsEmpty)
                    {
                        rulingUp = true;
                        log("(The Tournament's match window was over the game just then - closed. No picture kept.)");
                        goto done;
                    }

                    if (picture == null && failure && !keep && (reason ?? "").IndexOf("bot check", StringComparison.OrdinalIgnoreCase) < 0 && BotCheckIn(f))
                    {
                        checkUp = true;

                        goto done;
                    }

                    if (picture == null && failure && !keep && (DecreesView(f) != null || !CityDecreesX(f).IsEmpty))
                    {
                        decreesUp = true;
                        log("(The ruling family's decrees were open over the game just then - closed. No picture kept.)");
                        goto done;
                    }

                    if (picture == null && failure && !keep && DisconnectShowing(f))
                    {
                        log("(Roblox disconnected the game just then. No picture kept.)");
                        return;
                    }
                    if (GameLoading(f))
                    {

                        log("(The game was loading just then - after an update, a teleport or a reconnect. No picture kept.)");
                        return;
                    }
                    f.Bitmap.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                }
                lastShot[slug] = DateTime.UtcNow;
                if (!keep) Shots++;

                if (sendable) ShareShots.Offer(reason, file, keep);
                log("Saved a screenshot of this: problems\\active\\" + (keep ? "first seen\\" : "") + System.IO.Path.GetFileName(file));
                var saved = Saved;

                if (!keep && failure && saved != null) saved(reason ?? "problem", sendable ? file : null);

                var reasons = new HashSet<string>();
                int kept = 0, most = keep ? 200 : 80;
                foreach (var o in new System.IO.DirectoryInfo(dir).GetFiles("*.png").OrderByDescending(x => x.Name))
                {
                    bool newest = reasons.Add(o.Name.Length > 16 ? o.Name.Substring(16) : o.Name);
                    if (++kept > most && !newest) o.Delete();
                }
            }
            catch (Exception) { }
            done:

            if (eventUp) using (var f = Win.Capture()) CloseEventPopup(f);
            if (rulingUp) using (var f = Win.Capture()) CloseRulingFamily(f);
            if (decreesUp) using (var f = Win.Capture()) CloseDecrees(f);
            if (checkUp) { var seen = BotCheckSeen; if (seen != null) seen(); }
        }

        public static bool GameLoading(Frame f) { bool updated; return GameLoading(f, out updated); }

        public static bool GameLoading(Frame f, out bool updated)
        {
            updated = false;
            bool loading = false;
            foreach (var l in Ocr.Read(f, new Rectangle(0, 0, f.Width, f.Height), f.Width < 1300 ? 2 : 1, Prep.None))
            {
                string k = Parse.Key(l.Text);

                if (k == "GAMEUPDATED" || k.Contains("JOININGTHEIATESTVERSION") || k.Contains("PIAYINGVERSION")) loading = updated = true;
                else if (k.Contains("IOADINGYOURSAVE") || k.Contains("PREPARINGYOURINTERFACE") || RefreshWords(k)) loading = true;
            }
            return loading || RobloxJoining(f);
        }

        static bool RefreshWords(string k)
        {
            return k.Contains("SESSIONREFRESH") || k.Contains("REFRESHINGYOURSESSION") || k.Contains("SENDINGYOUBACK") || k.Contains("AUTOMATICRETURNFAIIED") || k.Contains("YOUWIIIRETURNTOTHEGAME");
        }

        void WaitRefresh()
        {
            log("The game is refreshing its session - waiting until it's back");
            for (int end = Environment.TickCount + 120000; end - Environment.TickCount > 0; )
            {
                Wait(3000);
                using (var f = Capture())
                {
                    if (ViewOf(f).Problem == null) return;
                    if (DisconnectShowing(f)) return;
                }
                ForgetView();
            }
        }

        internal static bool RobloxJoining(Frame f)
        {
            var area = Rectangle.FromLTRB(f.Width / 4, f.Height * 40 / 100, f.Width * 3 / 4, f.Height * 70 / 100);
            var lines = Ocr.Read(f, area, f.Width < 1300 ? 2 : 1, Prep.None);

            var name = lines.FirstOrDefault(l => Parse.Key(l.Text).StartsWith("IDIEMAFIAGAM"));
            if (name == null) return false;
            int h = Math.Max(6, name.Box.Height);
            return lines.Any(l => l != name && l.Box.Y > name.Box.Bottom && l.Box.Y - name.Box.Bottom < 6 * h
                                  && Math.Abs(l.CenterX - name.CenterX) < name.Box.Width && Parse.Key(l.Text).EndsWith("CASH"));
        }

        static readonly Regex VersionRx = new Regex(@"VERS[I1l]ON\s*([0-9]+(?:\.[0-9]+){1,3})", RegexOptions.IgnoreCase);

        public static string LoadingVersion(Frame f)
        {
            var area = Rectangle.FromLTRB(f.Width * 70 / 100, f.Height * 90 / 100, f.Width, f.Height);
            foreach (int s in new[] { f.Width < 1300 ? 3 : 2, 4 })
            {
                var m = VersionRx.Match(Ocr.ReadText(f, area, s, Prep.None));
                if (m.Success) return m.Groups[1].Value;
            }
            return null;
        }

        DateTime ShotOnDisk(string slug)
        {
            var newest = DateTime.MinValue;
            try
            {
                foreach (var sub in new[] { "active", "reported" })
                {
                    string d = System.IO.Path.Combine(ProblemsDir, sub);
                    if (!System.IO.Directory.Exists(d)) continue;
                    foreach (var file in System.IO.Directory.GetFiles(d, "????????-??????-" + slug + "*.png"))
                    {
                        string n = System.IO.Path.GetFileNameWithoutExtension(file), rest = n.Substring(16);
                        if (rest != slug && rest != slug + Covered) continue;
                        DateTime t;
                        if (DateTime.TryParseExact(n.Substring(0, 15), "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture,
                                                   System.Globalization.DateTimeStyles.AssumeLocal, out t) && t.ToUniversalTime() > newest)
                            newest = t.ToUniversalTime();
                    }
                }
            }
            catch { }
            return newest;
        }

        bool SeenBefore(string slug)
        {

            foreach (var sub in new[] { System.IO.Path.Combine("active", "first seen"), System.IO.Path.Combine("fixed", "first seen"), System.IO.Path.Combine("reported", "first seen"), "first seen" })
            {
                string d = System.IO.Path.Combine(ProblemsDir, sub);

                if (System.IO.Directory.Exists(d) && (System.IO.Directory.GetFiles(d, "????????-??????-" + slug + ".png").Length > 0
                                                      || System.IO.Directory.GetFiles(d, "????????-??????-" + slug + Covered + ".png").Length > 0)) return true;
            }
            return false;
        }

        void Click(int x, int y, int waitMs) { Check(); NoteLateFrame(); Win.Click(x, y); Wait(waitMs + (FrameLag() > 0 ? 800 : 0)); }

        void Scroll(int x, int y, int notches)
        {
            Check();
            byte[] before = NoteLateFrame() ?? PageSample();
            Win.Scroll(x, y, notches);

            byte[] now = PageSample();

            if (FrameLag() > 0 && Moved(before, now) && ++quickRolls >= 10)
            {
                frameLagMs = 0; lateSeen = 0; quickRolls = 0;
                log("Roblox's picture comes right away again - the bot no longer waits for it after a scroll");
            }
            for (int waited = 0; waited < Math.Max(frameLagMs, 0) && !Moved(before, now); waited += 150) { Wait(150); now = PageSample(); }
            lastScrollStill = Moved(before, now) ? null : now;
            stillAt = Win.LastInput;
        }

        int frameLagMs;
        byte[] lastScrollStill;
        DateTime stillAt;
        int lateSeen;
        DateTime lateSeenAt = DateTime.MinValue;
        DateTime tabOpenedAt = DateTime.MinValue;
        int quickRolls;

        static readonly TimeSpan LateWindow = TimeSpan.FromMinutes(15);

        internal static int LateCount(int count, DateTime lastAt, DateTime now) { return count > 0 && now - lastAt <= LateWindow ? count + 1 : 1; }

        internal static bool LateOver(DateTime lastAt, DateTime now) { return now - lastAt > LateWindow; }

        internal static bool RightAfterTab(DateTime rollAt, DateTime tabAt) { return tabAt != DateTime.MinValue && rollAt >= tabAt && rollAt - tabAt < TimeSpan.FromSeconds(3); }

        int FrameLag() { EndLateWait(DateTime.UtcNow); return frameLagMs; }

        internal void EndLateWait(DateTime now)
        {
            if (frameLagMs <= 0 || !LateOver(lateSeenAt, now)) return;
            frameLagMs = 0; lateSeen = 0; quickRolls = 0;
            log("Roblox's picture has come right away for 15 minutes - the bot no longer waits for it");
        }

        byte[] NoteLateFrame()
        {
            if (lastScrollStill == null) return null;
            var now = PageSample();
            if (Win.LastInput != stillAt) { lastScrollStill = null; return now; }
            if (Moved(lastScrollStill, now)) LateSeen();
            lastScrollStill = null;
            return now;
        }

        void LateSeen() { LateSeen(stillAt, DateTime.UtcNow); }

        internal void LateSeen(DateTime rollAt, DateTime now)
        {
            if (RightAfterTab(rollAt, tabOpenedAt)) return;
            EndLateWait(now);
            quickRolls = 0;
            lateSeen = LateCount(lateSeen, lateSeenAt, now);
            lateSeenAt = now;
            if (lateSeen >= 2 && frameLagMs < 2500)
            {

                frameLagMs = 2500;
                log("Roblox's picture came late twice after a scroll (a slow or busy PC or game does this, or a remote desktop that was closed) - "
                    + "the bot waits for it until it has come right away for 15 minutes");
                Snapshot("late picture", 0, true);
            }
            else if (frameLagMs >= 2500 && frameLagMs < 6000 && lateSeen >= 6)
            {

                frameLagMs = 6000;
                log("Roblox's picture comes even later - the bot waits up to 6 s for it after a scroll");
            }
        }

        internal bool WaitLateRoll(int ms)
        {
            var still = lastScrollStill;
            if (still == null) return false;
            for (int waited = 0; waited < ms; waited += 250)
            {
                Wait(250);
                if (Win.LastInput != stillAt) return false;
                if (Moved(still, PageSample())) { lastScrollStill = null; LateSeen(); Wait(300); return true; }
            }
            return false;
        }

        byte[] PageSample()
        {
            if (Win.Minimized) return null;
            using (var f = Capture())
            {
                var a = view != null && view.Problem == null && view.Width == f.Width && view.Height == f.Height ? view.Page
                      : new Rectangle(f.Width / 5, f.Height / 6, f.Width * 3 / 4, f.Height * 3 / 4);
                var s = new byte[32 * 24];
                for (int j = 0; j < 24; j++)
                    for (int i = 0; i < 32; i++)
                    {
                        var c = f.Pixel(a.X + a.Width * (2 * i + 1) / 64, a.Y + a.Height * (2 * j + 1) / 48);
                        s[j * 32 + i] = (byte)((c.R + c.G + c.B) / 3);
                    }
                return s;
            }
        }

        static bool Moved(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int n = 0;
            for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > 24) n++;
            return n * 4 > a.Length;
        }

        internal int ListNotches(int max)
        {
            int h = view != null && view.Problem == null ? view.Page.Height : 891;
            double k = Math.Max(1, notchPx / 98);
            return Math.Max(1, Math.Min(max, (int)((h / k - 150) / 98)));
        }

        double notchPx = 98;
        Size notchFor = Size.Empty;
        int notchTries;
        Size lastNotchTry = Size.Empty;

        void MeasureNotch(List<JobInfo> catalog)
        {
            if (view == null || view.Problem != null) return;
            var size = new Size(view.Width, view.Height);
            if (size == notchFor) return;
            if (notchTries >= 3 && size == lastNotchTry) return;
            if (size != lastNotchTry) { lastNotchTry = size; notchTries = 0; }
            notchTries++;
            List<JobCard> before, after;
            using (var f = Capture()) before = ReadJobCards(f, catalog, false);
            if (before.Count == 0) return;
            ScrollPage(0.54, -1);
            using (var f = Capture()) after = ReadJobCards(f, catalog, false);
            ScrollPage(0.54, 1);
            var shifts = new List<int>();
            foreach (var a in after)
            {
                var b = before.FirstOrDefault(x => a.Info != null ? x.Info == a.Info : x.Name == a.Name);
                if (b != null && b.NameY > a.NameY) shifts.Add(b.NameY - a.NameY);
            }
            if (shifts.Count == 0) return;
            shifts.Sort();
            int px = shifts[shifts.Count / 2];
            if (px < 60) return;
            notchFor = size;
            if (Math.Abs(px - notchPx) < 12) return;
            notchPx = Math.Max(30, px);
            jobScroll.Clear();
            if (notchPx > 120) log("Lists: a mouse-wheel notch moves them " + px + " px on this screen (98 at Windows' 100% scale) - the bot rolls them by less from now on");
        }

        internal void ScrollPage(double fy, int notches)
        {
            var p = view != null && view.Problem == null ? view.PagePoint(0.5, fy) : new Point(1085, 118 + (int)(891 * fy));
            Scroll(p.X, p.Y, notches);
        }

        public static bool IsDim(Frame f, int x, int y)
        {
            var c = f.Pixel(x, y);
            int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
            return max <= 95 && min >= 20 && max - min <= 22;
        }

        public static bool GoldIsh(Frame f, int x, int y)
        {
            var c = f.Pixel(x, y);
            return c.R >= 120 && c.G >= 95 && c.B <= 90 && c.R - c.B >= 70 || EventOrange(c);
        }

        public static bool EventOrange(Color c) { return c.R >= 150 && c.G >= 0.44 * c.R && c.G <= 0.62 * c.R && c.B <= 0.33 * c.R || CurseGreen(c); }

        public static bool CurseGreen(Color c) { return c.G >= 170 && c.R >= 0.55 * c.G && c.R <= 0.72 * c.G && c.B <= 0.45 * c.G; }

        public static bool EventFace(Color c) { return Math.Abs(c.R - 37) <= 6 && Math.Abs(c.G - 31) <= 6 && Math.Abs(c.B - 50) <= 6 || Math.Abs(c.R - 30) <= 6 && Math.Abs(c.G - 44) <= 7 && Math.Abs(c.B - 28) <= 8; }

        public static bool EventEdge(Color c) { return Math.Abs(c.R - 66) <= 8 && Math.Abs(c.G - 56) <= 8 && Math.Abs(c.B - 88) <= 8; }

        View view;
        int viewAt, remeasures;
        readonly int[] barMax = { -1, -1, -1 };
        readonly Dictionary<string, int[]> maxOf = new Dictionary<string, int[]>();
        readonly string[] barLook = { "", "", "" };

        public string BarLook(int i) { return barLook[i]; }

        public int BarMax(int i) { return barMax[i]; }
        readonly int[] barShort = { 0, 0, 0 };
        IntPtr viewWindow;
        View lastGood;
        IntPtr lastGoodWindow;

        public View ViewOf(Frame f)
        {
            bool sameWindow = view != null && view.Width == f.Width && view.Height == f.Height && viewWindow == Win.Handle;

            if (sameWindow && view.Problem != null && Environment.TickCount - viewAt < 10000) return view;
            if (!sameWindow || view.Problem != null)
            {
                view = View.Read(f);
                viewAt = Environment.TickCount; remeasures = 0;
                viewWindow = Win.Handle;
                if (view.Problem == null) { Win.ParkAt = view.ParkPoint; lastGood = view; lastGoodWindow = Win.Handle; }
                else
                {
                    var kept = KeptUnderNotification(f);
                    if (kept != null) view = kept;
                }
            }
            else if ((view.EnergyPlaced || view.Cash == null) && remeasures < 20 && Environment.TickCount - viewAt > 2000)
            {

                remeasures++; viewAt = Environment.TickCount;
                var again = View.Read(f);
                if (again.Problem == null) { view = again; Win.ParkAt = view.ParkPoint; if (again.Cash != null && !again.EnergyPlaced) remeasures = 0; }
            }
            return view;
        }

        public void ForgetView() { view = null; }

        View KeptUnderNotification(Frame f)
        {
            var g = lastGood;
            if (g == null || g.Width != f.Width || g.Height != f.Height || lastGoodWindow != Win.Handle) return null;
            return UnderNotification(g, f) ? g : null;
        }

        public View MenuNow(Frame f)
        {
            var v = View.Read(f);
            return v.Problem == null ? v : KeptUnderNotification(f);
        }

        public static bool UnderNotification(View good, Frame f)
        {
            bool covered = !f.Near(good.ProbeX, good.Energy.CenterY, HEADER_BG, 14) || !f.Near(good.ProbeX, good.Stamina.CenterY, HEADER_BG, 14)
                           || !GoldToastBox(f, good, good.Energy.CenterY).IsEmpty || !GoldToastBox(f, good, good.Stamina.CenterY).IsEmpty;
            return covered && good.ReadMenu(f);
        }

        public Header ReadHeader(Frame f)
        {
            var v = ViewOf(f);
            return v.Problem == null ? ReadHeader(f, v) : new Header();
        }

        public volatile bool RobloxBar;

        internal static bool RobloxBarOver(Frame f)
        {
            foreach (double fy in new[] { 0.014, 0.028 })
            {
                int y = Math.Max(1, (int)(f.Height * fy)), hits = 0;
                for (int i = 0; i < 25; i++)
                    if (f.Near((int)(f.Width * (0.02 + i * 0.04)), y, 0x262930, 10)) hits++;
                if (hits < 23) return false;
            }

            int below = Math.Max(1, (int)(f.Height * 0.12)), same = 0;
            for (int i = 0; i < 25; i++)
                if (f.Near((int)(f.Width * (0.02 + i * 0.04)), below, 0x262930, 10)) same++;
            return same < 20;
        }

        public bool ClearRobloxBar()
        {
            for (int i = 0; i < 2; i++)
            {
                Check();
                Win.SweepFromTop();
                Wait(1500);
                using (var f = Capture()) if (!RobloxBarOver(f)) return true;
            }
            return false;
        }

        public bool ToggleFullscreenClearBar()
        {
            for (int i = 0; i < 2; i++)
            {
                Check();
                Win.PressKey(0x7A);
                Wait(2500);
                using (var f = Capture()) if (!RobloxBarOver(f)) return true;
            }
            return false;
        }

        public Header ReadHeader(Frame f, View v)
        {
            var h = ReadHeaderAt(f, v);
            return v == view ? Remeasured(f, v, h) : h;
        }

        int barsMeasuredAt = Environment.TickCount - 600000, barsMeasureWait = 5000;

        Header Remeasured(Frame f, View v, Header h)
        {
            if (RobloxBar || BarsRead(h) == 3) { if (!RobloxBar) barsMeasureWait = 5000; return h; }
            if (unchecked(Environment.TickCount - barsMeasuredAt) < barsMeasureWait) return h;
            barsMeasuredAt = Environment.TickCount;
            barsMeasureWait = Math.Min(60000, barsMeasureWait * 2);
            var again = View.Read(f);
            if (again.Problem != null) return h;

            var keptMax = (int[])barMax.Clone(); var keptShort = (int[])barShort.Clone(); var keptLook = (string[])barLook.Clone();
            double keptBanked = lastBanked;
            if (Math.Abs(again.Energy.CenterY - v.Energy.CenterY) > 4 || Math.Abs(again.Health.CenterY - v.Health.CenterY) > 4)
            {
                for (int i = 0; i < 3; i++) { barMax[i] = -1; barShort[i] = 0; }
                lastBanked = -1;
            }
            var h2 = ReadHeaderAt(f, again);
            if (BarsRead(h2) <= BarsRead(h))
            {
                keptMax.CopyTo(barMax, 0); keptShort.CopyTo(barShort, 0); keptLook.CopyTo(barLook, 0);
                lastBanked = keptBanked;
                return h;
            }
            log(string.Format(System.Globalization.CultureInfo.InvariantCulture, "Measured the game's top bar again: {0} of 3 bars read now, {1} before (ENERGY's row {2} -> {3}, HEALTH's {4} -> {5}, size {6:0.00} -> {7:0.00})",
                BarsRead(h2), BarsRead(h), v.Energy.CenterY, again.Energy.CenterY, v.Health.CenterY, again.Health.CenterY, v.HeaderScale, again.HeaderScale));
            view = lastGood = again;
            viewAt = Environment.TickCount; remeasures = 0;
            lastGoodWindow = viewWindow;
            Win.ParkAt = again.ParkPoint;
            barsMeasureWait = 5000;
            return h2;
        }

        static int BarsRead(Header h) { return (h.Energy >= 0 ? 1 : 0) + (h.Stamina >= 0 ? 1 : 0) + (h.Health >= 0 ? 1 : 0); }

        internal void KeepView(View v) { view = v; viewWindow = Win.Handle; viewAt = Environment.TickCount; }

        Header ReadHeaderAt(Frame f, View v)
        {
            RobloxBar = RobloxBarOver(f);
            if (RobloxBar) return new Header();
            var h = new Header();
            int a, b;
            double money, row = 34.5 * v.HeaderScale;
            string raw;

            int probeX = ToastProbeX(v);

            bool toast1 = !f.Near(probeX, v.Energy.CenterY, HEADER_BG, 14) || !GoldToastBox(f, v, v.Energy.CenterY).IsEmpty;
            bool toast2 = !f.Near(probeX, v.Stamina.CenterY, HEADER_BG, 14) || !GoldToastBox(f, v, v.Stamina.CenterY).IsEmpty;
            bool toast3 = !f.Near(probeX, v.Health.CenterY, HEADER_BG, 14) || !GoldToastBox(f, v, v.Health.CenterY).IsEmpty;

            for (int i = 0; i < 3; i++) if (i == 0 ? toast1 : i == 1 ? toast2 : toast3) barLook[i] = "something lay over its row, its max known " + (barMax[i] > 0 ? barMax[i].ToString() : "not yet");

            int barScale = View.ScaleFor(20 * v.HeaderScale);

            var bar = BarRow(v, v.Energy);
            if (!toast1 && ReadTopBar(f, bar, barScale, 10, 0, out a, out b, out raw))
            {
                bool full = Parse.Has(raw, "FULL");
                h.Energy = full ? b : a; h.EnergyMax = barMax[0] = b;
                h.EnergyTick = full ? 0 : Parse.RegenTimer(raw);
            }
            bar = BarRow(v, v.Stamina);
            if (!toast2 && ReadTopBar(f, bar, barScale, 5, 1, out a, out b, out raw))
            {
                bool full = Parse.Has(raw, "FULL");
                h.Stamina = full ? b : a; h.StaminaMax = barMax[1] = b;
                h.StaminaTick = full ? 0 : Parse.RegenTimer(raw);
            }
            bar = BarRow(v, v.Health);
            if (!toast3 && ReadTopBar(f, bar, barScale, 10, 2, out a, out b, out raw)) { h.Health = Parse.Has(raw, "FULL") ? b : a; h.HealthMax = barMax[2] = b; }

            if (v.Cash != null)
            {
                h.Cash = ReadCash(f, v);
                string text;
                if (TryRead(f, BankedArea(v), View.ScaleFor(18 * v.HeaderScale), t => Parse.Money(t, out money), out text))
                    { Parse.Money(text, out money); h.Banked = lastBanked = BankedPoint(money, lastBanked); }
            }

            ReadPlayerPanel(f, v, h);
            if (ReadTrace.On) TraceHeader(f, v, h);
            return h;
        }

        void TraceHeader(Frame f, View v, Header h)
        {
            if (h.EnergyMax > 0) ReadTrace.Result(f, BarRow(v, v.Energy), "Energy " + h.Energy + "/" + h.EnergyMax);
            if (h.StaminaMax > 0) ReadTrace.Result(f, BarRow(v, v.Stamina), "Stamina " + h.Stamina + "/" + h.StaminaMax);
            if (h.HealthMax > 0) ReadTrace.Result(f, BarRow(v, v.Health), "Health " + h.Health + "/" + h.HealthMax);
            if (v.Cash != null && h.Cash >= 0) ReadTrace.Result(f, CashArea(v), "Cash " + SafehouseInfo.Money((long)h.Cash));
            if (v.Cash != null && h.Banked >= 0) ReadTrace.Result(f, BankedArea(v), "Banked " + SafehouseInfo.Money((long)h.Banked));
        }

        double lastBanked = -1;

        internal static double BankedPoint(double read, double last)
        {
            if (last > 0 && read >= last * 5)
                foreach (var div in new[] { 100.0, 10.0 })
                    if (Math.Abs(read / div - last) <= last * 0.03) return read / div;
            return read;
        }

        public bool ReadHealthBar(Frame f, out int cur, out int max)
        {
            cur = max = -1;
            var v = ViewOf(f);
            if (v.Problem != null || !f.Near(ToastProbeX(v), v.Health.CenterY, HEADER_BG, 14) || !GoldToastBox(f, v, v.Health.CenterY).IsEmpty) return false;
            int a, b;
            string raw;
            var bar = BarRow(v, v.Health);
            if (!ReadTopBar(f, bar, View.ScaleFor(20 * v.HeaderScale), 10, 2, out a, out b, out raw)) return false;
            cur = Parse.Has(raw, "FULL") ? b : a;
            max = barMax[2] = b;
            return cur >= 0 && max > 0;
        }

        static Rectangle CashArea(View v)
        {
            double row = 34.5 * v.HeaderScale;
            int x = v.Cash.Box.X - 6, right = Math.Min(v.Energy.Box.X - (int)(row / 2), x + (int)(7 * row));
            int y = v.Cash.Box.Bottom, split = y + (int)(1.6 * row);
            return new Rectangle(x, y, right - x, split - y);
        }

        static Rectangle BankedArea(View v)
        {
            var c = CashArea(v);
            return new Rectangle(c.X, c.Bottom, c.Width, v.Header.Bottom - c.Bottom);
        }

        public double ReadCash(Frame f, View v, bool other = false)
        {
            if (v == null || v.Problem != null || v.Cash == null) return -1;
            var area = CashArea(v);
            int scale = View.ScaleFor(26 * v.HeaderScale), lo = Math.Max(1, scale - 1);
            var tries = new List<Tuple<int, Prep>> { Tuple.Create(scale, Prep.None), Tuple.Create(scale + 1, Prep.None), Tuple.Create(scale, Prep.DarkText), Tuple.Create(lo, Prep.None) };
            if (other) tries = new List<Tuple<int, Prep>> { tries[1], tries[3], tries[2], tries[0] };

            tries.AddRange(new[] { Tuple.Create(scale + 1, Prep.DarkText), Tuple.Create(lo, Prep.Contrast), Tuple.Create(scale + 2, Prep.None), Tuple.Create(lo, Prep.DarkText) });
            var reads = new List<Tuple<double, bool, string>>();
            var dollarAs8 = new List<double>();
            for (int i = 0; i < tries.Count; i++)
            {
                if (i == 4 && (reads.Any(r => r.Item2) || !reads.Any(r => Regex.IsMatch(r.Item3.Trim(), "8\\W*$")))) break;
                string text = Ocr.ReadText(f, area, tries[i].Item1, tries[i].Item2);
                double money;
                if (!Parse.Money(text, out money))
                {

                    var eight = Regex.Match((text ?? "").Trim(), @"^8([0-9][0-9.,]*\s?[KMBT])$", RegexOptions.IgnoreCase);
                    if (eight.Success && Parse.Money("$" + eight.Groups[1].Value, out money)) dollarAs8.Add(money);
                    continue;
                }
                bool suffix = MoneySuffix.IsMatch(text);
                reads.Add(Tuple.Create(money, suffix, text));

                if (suffix && !CommaB.IsMatch(text) && reads.Count(r => r.Item2 && Math.Abs(r.Item1 - money) <= money * 0.002) >= 2) return money;
            }
            if (reads.Count == 0) return ReadLoneMoney(f, area);
            return PickCash(reads, dollarAs8);
        }

        static readonly Regex CommaB = new Regex(@"\$\s?\d{1,3},\s?\d{2}\s?B(?![A-Za-z])", RegexOptions.IgnoreCase);

        internal static double PickCash(List<Tuple<double, bool, string>> reads, List<double> votes = null)
        {
            if (reads == null || reads.Count == 0) return -1;
            var plain = reads.Where(r => !r.Item2).Select(r => Regex.Match(r.Item3, @"\$\s?(\d{1,3}),(\d{2})8(?![0-9,.])")).Where(m => m.Success).ToList();
            var lettered = reads.Where(r => r.Item2).ToList();
            if (plain.Count > 0 && lettered.Count > 0
                && lettered.All(r => plain.Any(m => Regex.IsMatch(r.Item3, @"\$\s?" + m.Groups[1].Value + @",\s?" + m.Groups[2].Value + @"\s?B(?![A-Za-z])", RegexOptions.IgnoreCase))))
                lettered.Clear();
            var pool = lettered.Count > 0 ? lettered : reads.Where(r => !r.Item2).ToList();

            return pool.GroupBy(r => r.Item1).OrderByDescending(g => g.Count())
                       .ThenByDescending(g => votes == null ? 0 : votes.Count(v => Math.Abs(v - g.Key) <= g.Key * 0.002)).First().Key;
        }

        static double ReadLoneMoney(Frame f, Rectangle area)
        {
            var r = Rectangle.Intersect(area, new Rectangle(0, 0, f.Width, f.Height));
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            for (int y = r.Top; y < r.Bottom; y++)
                for (int x = r.Left; x < r.Right; x++)
                {
                    var c = f.Pixel(x, y);
                    if (c.G < 110 || c.G - c.B < 35 || c.G - c.R < 15) continue;
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                }
            if (x1 < 0 || y1 - y0 < 6) return -1;
            var crop = Rectangle.Intersect(Rectangle.FromLTRB(x0 - 3, y0 - 3, x1 + 4, y1 + 4), new Rectangle(0, 0, f.Width, f.Height));
            var back = f.Pixel(crop.X, crop.Y);
            int m = Math.Max(6, (y1 - y0) / 2);
            foreach (int copies in new[] { 2, 3 })
            {
                var bmp = new Bitmap(2 * m + copies * crop.Width + (copies - 1) * 2 * m, crop.Height + 2 * m, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(back);
                    for (int k = 0; k < copies; k++)
                        g.DrawImage(f.Bitmap, new Rectangle(m + k * (crop.Width + 2 * m), m, crop.Width, crop.Height), crop, GraphicsUnit.Pixel);
                }
                using (var copy = new Frame(bmp))
                    foreach (var t in new[] { Tuple.Create(1, Prep.None), Tuple.Create(2, Prep.None), Tuple.Create(1, Prep.DarkText), Tuple.Create(2, Prep.Contrast) })
                    {
                        string text = Ocr.ReadText(copy, new Rectangle(0, 0, copy.Width, copy.Height), t.Item1, t.Item2);
                        var found = Regex.Matches(text, @"\$\s?[0-9OoIlS]{1,3}(?:[.,][0-9OoIlS]{1,3})*\s?[KMBT]?(?![A-Za-z])", RegexOptions.IgnoreCase)
                                         .Cast<Match>().Select(x => x.Value.Replace(" ", "").ToUpperInvariant()).ToList();
                        double v;
                        if (found.Count == copies && found.Distinct().Count() == 1 && Parse.Money(found[0], out v)) return v;
                    }
            }
            return LoneMoneyNoDollar(f, r);
        }

        static double LoneMoneyNoDollar(Frame f, Rectangle r)
        {
            Func<Color, int> ink = c => Math.Max(0, Math.Min(255, (c.G - Math.Max(c.R, c.B)) * 3));
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            for (int y = r.Top; y < r.Bottom; y++)
                for (int x = r.Left; x < r.Right; x++)
                    if (ink(f.Pixel(x, y)) >= 90) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            if (x1 < 0 || y1 - y0 < 6) return -1;
            int w = x1 - x0 + 1, hgt = y1 - y0 + 1;
            var lit = new bool[w];
            int dTop = hgt, dBot = -1, sTop = hgt, sBot = -1;
            for (int x = 0; x < w; x++)
                for (int y = 0; y < hgt; y++)
                    if (ink(f.Pixel(x0 + x, y0 + y)) >= 90) lit[x] = true;
            int st = 0;
            while (st < w && lit[st]) st++;
            int dollarEnd = st;
            while (st < w && !lit[st]) st++;
            if (dollarEnd == 0 || st >= w) return -1;
            for (int x = 0; x < w; x++)
                for (int y = 0; y < hgt; y++)
                {
                    if (ink(f.Pixel(x0 + x, y0 + y)) < 90) continue;
                    if (x < dollarEnd) { sTop = Math.Min(sTop, y); sBot = Math.Max(sBot, y); }
                    else if (x >= st) { dTop = Math.Min(dTop, y); dBot = Math.Max(dBot, y); }
                }
            if (sBot - sTop < dBot - dTop) return -1;
            int ww = w - st, m = Math.Max(8, hgt / 2), copies = 3;
            var bmp = new Bitmap(2 * m + copies * ww + (copies - 1) * m, hgt + 2 * m, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp)) g.Clear(Color.White);
            for (int k = 0; k < copies; k++)
                for (int x = 0; x < ww; x++)
                    for (int y = 0; y < hgt; y++)
                    {
                        int v = 255 - ink(f.Pixel(x0 + st + x, y0 + y));
                        bmp.SetPixel(m + k * (ww + m) + x, m + y, Color.FromArgb(v, v, v));
                    }
            using (var copy = new Frame(bmp))
                foreach (int s in new[] { 2, 1, 3 })
                {
                    var words = Regex.Split(Ocr.ReadText(copy, new Rectangle(0, 0, copy.Width, copy.Height), s, Prep.None).Trim(), @"\s+");
                    double v;
                    if (words.Length == copies && words.Distinct().Count() == 1 && Regex.IsMatch(words[0], @"^\d{1,3}(?:\.\d{1,2})?[KMBT]$", RegexOptions.IgnoreCase)
                        && Parse.Money("$" + words[0], out v)) return v;
                }
            return -1;
        }

        internal static double ReadSpacedMoney(Frame f, Rectangle area)
        {
            var r = Rectangle.Intersect(area, new Rectangle(0, 0, f.Width, f.Height));
            Func<Color, int> ink = c => Math.Max(0, Math.Min(255, (c.G - Math.Max(c.R, c.B)) * 3));
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            for (int y = r.Top; y < r.Bottom; y++)
                for (int x = r.Left; x < r.Right; x++)
                {
                    var c = f.Pixel(x, y);
                    if (c.G < 110 || c.G - c.B < 35 || c.G - c.R < 15) continue;
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                }
            if (x1 < 0 || y1 - y0 < 6) return -1;
            int hgt = y1 - y0 + 1;

            var top = new int[x1 - x0 + 1];
            for (int x = x0; x <= x1; x++)
            {
                top[x - x0] = -1;
                for (int y = y0; y <= y1; y++) if (ink(f.Pixel(x, y)) >= 90) { top[x - x0] = y - y0; break; }
            }
            var cuts = new List<int>();
            for (int i = 0; i < top.Length; )
            {
                if (top[i] < 0) { i++; continue; }
                int s = i, high = top[i];
                while (i < top.Length && top[i] >= 0) { high = Math.Min(high, top[i]); i++; }
                if (high > hgt / 2 && i - s <= hgt / 2) cuts.Add(i);
            }

            var bot = new int[top.Length];
            for (int x = x0; x <= x1; x++)
            {
                bot[x - x0] = -1;
                for (int y = y1; y >= y0; y--) if (ink(f.Pixel(x, y)) >= 90) { bot[x - x0] = y - y0; break; }
            }
            var feet = bot.Where(b => b >= 0).GroupBy(b => b).OrderByDescending(g => g.Count()).ToList();
            int foot = feet.Count > 0 ? feet[0].Key : hgt, hang = foot + Math.Max(2, hgt / 8);
            int first = Array.FindIndex(top, t => t >= 0);
            while (first >= 0 && first < top.Length && top[first] >= 0) first++;
            for (int i = Math.Max(0, first); i < bot.Length; )
            {
                if (bot[i] <= hang) { i++; continue; }
                while (i < bot.Length && bot[i] > hang) i++;
                while (i < top.Length && top[i] > hgt / 2) i++;
                int at = i;
                if (!cuts.Any(c => Math.Abs(c - at) <= 2)) cuts.Add(at);
            }
            cuts.Sort();
            if (cuts.Count == 0) return -1;
            int m = Math.Max(8, hgt / 2), gap = Math.Max(6, hgt / 3);
            int w = x1 - x0 + 1;
            var bmp = new Bitmap(w + 2 * m + gap * cuts.Count, hgt + 2 * m, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(bmp)) g.Clear(Color.White);
            for (int x = 0; x < w; x++)
            {
                int shift = cuts.Count(c => c <= x) * gap;
                for (int y = 0; y < hgt; y++)
                {
                    int v = 255 - ink(f.Pixel(x0 + x, y0 + y));
                    bmp.SetPixel(m + x + shift, m + y, Color.FromArgb(v, v, v));
                }
            }
            using (var copy = new Frame(bmp))
                foreach (int s in new[] { 1, 2 })
                {
                    var mt = Regex.Match(Ocr.ReadText(copy, new Rectangle(0, 0, copy.Width, copy.Height), s, Prep.None), @"\$\s?\d{1,3}(?:\s?,\s?\d{3})+(?![\d,.])");
                    double v;
                    if (mt.Success && Parse.Money(Regex.Replace(mt.Value, @"\s", ""), out v)) return v;
                }
            return -1;
        }

        static readonly Regex MoneySuffix =new Regex(@"\$\s?[0-9OoIlS]{1,3}(?:[.,][0-9OoIlS]{1,2})?\s?[KMBT](?![A-Za-z])", RegexOptions.IgnoreCase);

        public double ReadCash(Frame f, bool other = false) { return ReadCash(f, ViewOf(f), other); }

        static int ToastProbeX(View v) { return v.ProbeX; }

        static string ToastText(Frame f, View v)
        {
            double row = 34.5 * v.HeaderScale;
            int x = ToastProbeX(v) - 8;
            string t = Ocr.ReadText(f, new Rectangle(x, (int)(v.Energy.CenterY - row / 2), v.Width - x, (int)row), View.ScaleFor(20 * v.HeaderScale), Prep.None);
            if (!string.IsNullOrWhiteSpace(t)) return t;

            var two = Rectangle.Intersect(new Rectangle(x, (int)(v.Energy.CenterY - row / 2), v.Width - x, (int)(2 * row)), new Rectangle(0, 0, f.Width, f.Height));
            return Ocr.ReadText(f, two, View.ScaleFor(20 * v.HeaderScale), Prep.None);
        }

        static Rectangle GoldToastBox(Frame f, View v, int y)
        {
            double row = 34.5 * v.HeaderScale;
            int probe = ToastProbeX(v), limit = (int)(4 * row), run = (int)(2 * row);
            if (y < 1 || y >= f.Height - 1) return Rectangle.Empty;
            for (int left = Math.Min(f.Width - 2, probe + (int)(row / 3)); left > Math.Max(1, probe - (int)(2 * row)); left--)
            {

                if (!IsToastGold(f.Pixel(left, y)) || IsToastGold(f.Pixel(left - 1, y)) || IsToastGold(f.Pixel(Math.Min(f.Width - 1, left + 4), y))) continue;
                int top = y, bottom = y;
                while (top > 0 && y - top < limit && IsToastGold(f.Pixel(left, top - 1))) top--;
                while (bottom < f.Height - 1 && bottom - y < limit && IsToastGold(f.Pixel(left, bottom + 1))) bottom++;
                if (bottom - top < 0.8 * row || bottom - top >= limit) continue;
                int gold = 0, right = left;
                for (int x = left; x < Math.Min(f.Width, left + run); x++) if (IsToastGold(f.Pixel(x, top))) gold++;
                if (gold < run * 9 / 10) continue;
                for (int x = left, miss = 0; x < f.Width && miss < 3; x++)
                    if (IsToastGold(f.Pixel(x, top))) { right = x; miss = 0; } else miss++;
                return Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
            }
            return Rectangle.Empty;
        }

        static bool IsToastGold(Color c) { return c.R >= 150 && c.G >= 120 && c.B <= 90 && c.R - c.B >= 90 && c.R - c.G <= 60 || c.R >= 200 && EventOrange(c); }

        static string GoldToastText(Frame f, View v, Rectangle box)
        {
            var inside = Rectangle.FromLTRB(box.Left + 3, box.Top + 3, box.Right - 3, box.Bottom - 3);
            return Ocr.ReadText(f, inside, View.ScaleFor(20 * v.HeaderScale), Prep.None);
        }

        internal Rectangle ToastBox(Frame f)
        {
            var v = ViewOf(f);
            return v.Problem != null ? Rectangle.Empty : GoldToastBox(f, v, v.Energy.CenterY);
        }

        static Rectangle BarRow(View v, OcrLine label)
        {
            double row = 34.5 * v.HeaderScale;
            int x = label.Box.Right + 2;
            return new Rectangle(x, (int)(label.CenterY - row * 0.48), v.Width - x - 2, (int)(row * 0.96));
        }

        internal static bool EventChip(string text)
        {

            string t = text.Trim();

            if (Regex.IsMatch(t, @"^[^A-Za-z0-9]*(\d+\s?X)?[^A-Za-z0-9]*[A-Z]{0,2}EEK[EC]ND[\s\-_.·•]+B[UV]")) return true;

            return Regex.IsMatch(t, @"^[^A-Za-z0-9_]*\+") || (t.Contains(" ") && Regex.IsMatch(t, @"(?i)^[^A-Za-z0-9_]*(\d+\s?X|DAILY|WEEKEND|DOUBLE)\b"));
        }

        internal static int FrameShare(Frame f, Rectangle r)
        {
            r = Rectangle.Intersect(r, new Rectangle(0, 0, f.Width, f.Height));
            int own = 0, all = 0;
            for (int y = r.Top; y < r.Bottom; y++)
                for (int x = r.Left; x < r.Right; x++) { all++; var c = f.Pixel(x, y); if (c.R > 150 && c.R - c.B > 70 && c.R - c.G > 40) own++; }
            return all == 0 ? 0 : 100 * own / all;
        }

        internal static int GoldShare(Frame f, Rectangle r)
        {
            r = Rectangle.Intersect(r, new Rectangle(0, 0, f.Width, f.Height));
            int gold = 0, all = 0;
            for (int y = r.Top; y < r.Bottom; y += 2)
                for (int x = r.Left; x < r.Right; x += 2) { all++; if (GoldIsh(f, x, y)) gold++; }
            return all == 0 ? 0 : 100 * gold / all;
        }

#if ANDROID
        internal static bool PhoneLayout = true;
#else
        internal static bool PhoneLayout = false;
#endif

        static Rectangle PhoneBadge(Frame f, Rectangle badge, int left, double side)
        {
            return new Rectangle((int)(left - 0.7 * side), badge.Y, (int)(0.7 * side) - 2, badge.Height);
        }

        void ReadPlayerPanel(Frame f, View v, Header h)
        {
            double row = 34.5 * v.HeaderScale;
            int right = v.Cash != null ? v.Cash.Box.X - 4 : v.Width / 2;
            if (right < 200) return;
            int s = View.ScaleFor(f, 12, 12 * v.HeaderScale);
            var lines = Ocr.Read(f, new Rectangle(168, 0, right - 168, v.Header.Bottom), s, Prep.None);
            if (!lines.Any(l => l.CenterY < row && Regex.Matches(l.Text, "[A-Za-z]").Count >= 2))
                lines = Ocr.Read(f, new Rectangle(168, 0, right - 168, v.Header.Bottom), s + 1, Prep.None);
            var points = lines.FirstOrDefault(l => Parse.Has(l.Text, "POINTS"));
            if (points != null) h.SkillPoints = Math.Max(0, Parse.FirstInt(points.Text));
            var words = lines.Where(l => l != points && Regex.Matches(l.Text, "[A-Za-z]").Count >= 2 && !(Parse.HasXp(l.Text) && Regex.IsMatch(l.Text, "[0-9]"))).OrderBy(l => l.Box.Y).ToList();

            var firstRow = words.Where(l => l.CenterY < row && !EventChip(l.Text) && GoldShare(f, l.Box) < 30).OrderBy(l => l.Box.X).ToList();

            var name = firstRow.FirstOrDefault(l => l == firstRow.Last() || FrameShare(f, l.Box) < 8);
            if (name == null) name = DimmedName(f, v, new Rectangle(168, 0, right - 168, v.Header.Bottom), s, row);
            if (name != null)
            {

                string whole = name.Text.Trim();
                h.Name = OnesByFlag(f, ZerosByHeight(f, GluedBadgeOff(f, NameOnly(whole), whole, name.Box), name.Box), name.Box);
                h.NameBox = h.Name.Length == whole.Length ? name.Box : new Rectangle(name.Box.X, name.Box.Y, Math.Max(1, name.Box.Width * h.Name.Length / whole.Length), name.Box.Height);
            }
            var family = words.FirstOrDefault(l => !EventChip(l.Text) && (name == null || l.Box.Y > name.Box.Bottom));
            if (family != null && family.CenterY < 2 * row) h.Family = family.Text.Trim();

            int left = name != null ? name.Box.X : family != null ? family.Box.X : -1;

            var xpLine = points == null ? lines.FirstOrDefault(l => Parse.Has(l.Text, "XP") && Regex.IsMatch(l.Text, @"\d\s*/")) : null;
            int xpRow = points != null ? points.CenterY : xpLine != null ? xpLine.CenterY
                      : family != null ? family.Box.Bottom + (int)(row * 0.6) : name != null ? name.Box.Bottom + (int)(row * 1.4) : -1;
            Rectangle xpArea = left > 0 && xpRow > 0
                ? new Rectangle(left - 4, (int)(xpRow - row * 0.45), Math.Max(0, right - left + 4), (int)(row * 0.9))
                : Rectangle.Empty;
            var xpTries = new[]
            {
                new { S = s + 1, P = Prep.WhiteText }, new { S = s + 2, P = Prep.None },
                new { S = s, P = Prep.WhiteText }, new { S = s, P = Prep.None }, new { S = s, P = Prep.WhiteBright },
                new { S = Math.Max(1, s - 1), P = Prep.WhiteText }, new { S = Math.Max(1, s - 1), P = Prep.None },
                new { S = s + 1, P = Prep.WhiteBright }, new { S = s + 2, P = Prep.WhiteText }, new { S = s + 1, P = Prep.Contrast },
            };
            if (xpArea.Width > 0)
                foreach (var t in xpTries)
                {
                    int a, b;
                    if (Parse.Fraction(Ocr.ReadText(f, xpArea, t.S, t.P), out a, out b) && b > 0 && a <= b * 2) { h.Xp = a; h.XpNext = b; break; }
                }

            if (left > 0)
            {
                double side = 2.66 * row;
                int top = (int)Math.Max(0, (name ?? family).Box.Y - 0.12 * side - (name == null ? row : 0));
                var badge = new Rectangle((int)(left - 1.2 * side), (int)(top + 0.45 * side), (int)(1.2 * side) - 2, (int)(0.62 * side));

                if (PhoneLayout) badge = PhoneBadge(f, badge, left, side);

                var block = BadgeBlock(Rectangle.Intersect(badge, new Rectangle(0, 0, f.Width, f.Height)), side, BadgeGold(f));
                if (!block.IsEmpty && block.Width >= 0.25 * side)
                    badge = Rectangle.FromLTRB(Math.Max(badge.Left, block.Left - (int)(0.04 * side)), badge.Top, badge.Right, badge.Bottom);

                int bs = View.ScaleFor(20 * v.HeaderScale);
                var seen = new List<int>();
                foreach (var t in new[]
                {
                    new { S = bs, P = Prep.None }, new { S = bs + 1, P = Prep.None }, new { S = bs, P = Prep.DarkText }, new { S = bs + 2, P = Prep.None },
                    new { S = bs + 1, P = Prep.DarkText }, new { S = bs + 3, P = Prep.None }, new { S = Math.Max(2, bs - 1), P = Prep.None }, new { S = bs + 4, P = Prep.None },
                })
                {
                    var m = Regex.Matches(Ocr.ReadText(f, badge, t.S, t.P), @"\d+");
                    if (m.Count == 0) continue;
                    string d = m[m.Count - 1].Value;
                    int lv;
                    if (d.Length > 3) d = d.Substring(d.Length - 3);
                    if (!int.TryParse(d, out lv) || lv <= 0) continue;
                    if (seen.Contains(lv)) { h.Level = lv; break; }
                    seen.Add(lv);
                }

                if (h.Level < 0)
                {
                    var ink = BadgeInk(f, badge, side);

                    int lv = ink.IsEmpty ? -1 : ReadLoneNumber(f, ink, new[] { 2, 3 }, one => one.Length * 0.9 * ink.Height >= ink.Width);
                    if (lv > 0 && lv < 1000) h.Level = lv;
                }

                if (PhoneLayout && GoldShare(f, badge) < 10) { h.Level = -1; h.Name = null; h.NameBox = Rectangle.Empty; }
                h.BadgeInk = BadgeInk(f, badge, side);

                if (h.Level > 0 && !h.BadgeInk.IsEmpty) h.Level = SevensByShape(f, h.BadgeInk, h.Level);
            }

            if (LevelFitsXp(h.Level, h.XpNext) == false) h.Level = -1;

            int byXp = h.Xp >= 0 ? LevelByXp(h.XpNext) : -1;
            if (byXp > 0) h.Level = byXp;

            if (h.Level < 0 && h.XpNext > 0 && h.Xp >= 0 && h.Xp < h.XpNext)
            {
                int lv = Array.IndexOf(XpToNext, h.XpNext) + 1, a, b;
                if (lv > 0 && Parse.Fraction(Ocr.ReadText(f, xpArea, s + 3, Prep.None), out a, out b) && b == h.XpNext) h.Level = lv;
            }
        }

        static OcrLine DimmedName(Frame f, View v, Rectangle panel, int s, double row)
        {
            if (!MenuDimmed(f, v)) return null;
            return Ocr.Read(f, panel, s, Prep.GreyText)
                      .Where(l => l.CenterY < row && Regex.Matches(l.Text, "[A-Za-z]").Count >= 2 && !EventChip(l.Text) && !Parse.Has(l.Text, "POINTS") && !Parse.HasXp(l.Text))
                      .OrderBy(l => l.Box.X).FirstOrDefault();
        }

        internal static string NameOnly(string text)
        {

            string n = NameOnlyAsRead(NoAccents(text));
            if (n == null) return null;
            n = Regex.Replace(n, @"[^A-Za-z0-9_\-]+$", "");
            return Regex.IsMatch(n, @"^[A-Za-z0-9_\-]+$") ? n.Replace('-', '_') : n;
        }

        static string NoAccents(string s)
        {
            if (string.IsNullOrEmpty(s) || s.All(c => c < 128)) return s;
            return new string(s.Normalize(System.Text.NormalizationForm.FormD)
                               .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                               .ToArray()).Normalize(System.Text.NormalizationForm.FormC);
        }

        static string NameOnlyAsRead(string text)
        {
            var parts = Regex.Split(text.Trim(), @"\s+");
            if (parts.Length < 2) return text.Trim();
            string rest = string.Join(" ", parts.Skip(1));

            string name = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                if (NamePiece(parts[i])) name += parts[i];
                else if (Regex.IsMatch(parts[i], "^[Oo0]$") && i + 1 < parts.Length && NamePiece(parts[i + 1])) name += parts[i];
                else break;
            }

            if (name.Length > parts[0].Length || Regex.IsMatch(rest, @"^[A-Za-z]$") || Regex.IsMatch(rest, @"BUFF|BOOST|WEEKEND|\b\dX\b|\d\s*:\s*\d|%|\+\s*\d", RegexOptions.IgnoreCase)) return name;
            int badge;
            return SplitPrestige(text, out badge);
        }

        static bool NamePiece(string piece)
        {
            return Regex.IsMatch(piece, @"^[A-Za-z0-9_]{2,}$") && piece.Any(char.IsLower) && !Regex.IsMatch(piece, @"BUFF|BOOST|WEEKEND|^\dX$", RegexOptions.IgnoreCase);
        }

        public string NameAgain(Frame f)
        {
            var v = ViewOf(f);
            if (v.Problem != null || RobloxBarOver(f)) return null;
            double row = 34.5 * v.HeaderScale;
            int right = v.Cash != null ? v.Cash.Box.X - 4 : v.Width / 2;
            if (right < 200) return null;
            int s = View.ScaleFor(f, 12, 12 * v.HeaderScale);
            var panel = new Rectangle(168, 0, right - 168, v.Header.Bottom);
            OcrLine name = null;
            foreach (int z in new[] { s, s + 1 })
            {
                name = Ocr.Read(f, panel, z, Prep.None).Where(l => !Parse.Has(l.Text, "POINTS") && !(Parse.HasXp(l.Text) && Regex.IsMatch(l.Text, "[0-9]")) && Regex.Matches(l.Text, "[A-Za-z]").Count >= 2)
                          .OrderBy(l => l.Box.Y).FirstOrDefault(l => l.CenterY < row);
                if (name != null) break;
            }
            var prep = Prep.None;
            if (name == null && (name = DimmedName(f, v, panel, s, row)) != null) prep = Prep.GreyText;
            if (name == null) return null;
            int h = Math.Max(8, name.Box.Height);
            var box = Rectangle.Intersect(Rectangle.FromLTRB(name.Box.X - h, name.Box.Y - h / 2, name.Box.Right + h, name.Box.Bottom + h / 2), new Rectangle(0, 0, f.Width, f.Height));
            string read = Ocr.ReadText(f, box, s + 1, prep).Trim();
            string again = OnesByFlag(f, ZerosByHeight(f, GluedBadgeOff(f, NameOnly(read), read, name.Box), name.Box), name.Box);
            return again.Length > 0 ? again : null;
        }

        internal static string ZerosByHeight(Frame f, string name, Rectangle box)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOfAny(new[] { '0', 'o' }) < 0 || box.Width < 4 || box.Height < 6) return name;
            int h = box.Height, top = Math.Max(0, box.Y - h / 3), bottom = Math.Min(f.Height, box.Bottom + h / 3);
            int x0 = Math.Max(0, box.X - 2), x1 = Math.Min(f.Width, box.Right + 2);
            if (x1 - x0 < 4 || bottom - top < 6) return name;

            int brightest = 0;
            for (int x = x0; x < x1; x++)
                for (int y = top; y < bottom; y++) { var c = f.Pixel(x, y); brightest = Math.Max(brightest, Math.Min(c.R, Math.Min(c.G, c.B))); }
            if (brightest < 60) return name;
            int cutAt = brightest * 8 / 10;
            var colTops = new int[x1 - x0 + 1];
            var colLit = new int[x1 - x0 + 1];
            for (int x = x0; x < x1; x++)
            {
                colTops[x - x0] = int.MaxValue;
                for (int y = top; y < bottom; y++)
                {
                    var c = f.Pixel(x, y);
                    if (Math.Min(c.R, Math.Min(c.G, c.B)) > cutAt) { colLit[x - x0]++; colTops[x - x0] = Math.Min(colTops[x - x0], y); }
                }
            }
            colTops[x1 - x0] = int.MaxValue;

            Func<int, List<int>> split = bridge =>
            {
                var g = new List<int[]>();
                int start = -1, glyphTop = int.MaxValue;
                for (int i = 0; i < colLit.Length; i++)
                {
                    if (colLit[i] > bridge) { if (start < 0) start = i; glyphTop = Math.Min(glyphTop, colTops[i]); }
                    else if (start >= 0) { g.Add(new[] { start, i - 1, glyphTop }); start = -1; glyphTop = int.MaxValue; }
                }
                if (g.Count > name.Length && name.Length >= 3)
                {
                    int widest = Enumerable.Range(1, name.Length - 1).Max(i => g[i][0] - g[i - 1][1]);
                    if (g[name.Length][0] - g[name.Length - 1][1] > widest + 1) g =g.Take(name.Length).ToList();
                }
                return g.Select(s => s[2]).ToList();
            };
            var tops = split(0);
            if (tops.Count != name.Length) { var again = split(1); if (again.Count == name.Length) tops = again; }

            string letters = new string(name.Where(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
            if (letters.Length != name.Length || tops.Count != name.Length) return name;
            const string Small = "acemnorsuvwxzgpqy";
            var smallTops = Enumerable.Range(0, name.Length).Where(i => Small.IndexOf(name[i]) >= 0 && name[i] != 'o').Select(i => tops[i]).OrderBy(t => t).ToList();
            var tallTops = Enumerable.Range(0, name.Length).Where(i => char.IsDigit(name[i]) && name[i] != '0' || char.IsUpper(name[i]) || "bdfhklt".IndexOf(name[i]) >= 0).Select(i => tops[i]).OrderBy(t => t).ToList();
            if (smallTops.Count == 0) return name;
            int small = smallTops[smallTops.Count / 2];
            int tall = tallTops.Count > 0 ? tallTops[tallTops.Count / 2] : -1;

            int gap = tall >= 0 ? small - tall : (int)Math.Round(h * 0.25);
            if (gap < 2) return name;
            var sb = new System.Text.StringBuilder(name);
            for (int i = 0; i < name.Length; i++)
            {
                if (name[i] != '0' && name[i] != 'o') continue;
                bool short_ = tops[i] - (small - gap) > gap * 0.6;
                bool tall_ = tops[i] - (small - gap) < gap * 0.4;
                if (name[i] == '0' && short_) sb[i] = 'o';
                else if (name[i] == 'o' && tall_ && tall >= 0) sb[i] = '0';
            }
            return sb.ToString();
        }

        internal static string OnesByFlag(Frame f, string name, Rectangle box)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOfAny(new[] { 'l', 'I' }) < 0 || box.Width < 4 || box.Height < 6) return name;
            int h = box.Height, top = Math.Max(0, box.Y - h / 3), bottom = Math.Min(f.Height, box.Bottom + h / 3);
            int x0 = Math.Max(0, box.X - 2), x1 = Math.Min(f.Width, box.Right + 2);
            if (x1 - x0 < 4 || bottom - top < 6) return name;
            int brightest = 0;
            for (int x = x0; x < x1; x++)
                for (int y = top; y < bottom; y++) { var c = f.Pixel(x, y); brightest = Math.Max(brightest, Math.Min(c.R, Math.Min(c.G, c.B))); }
            if (brightest < 60) return name;
            int cutAt = brightest * 8 / 10;
            Func<int, int, bool> lit = (x, y) => { var c = f.Pixel(x, y); return Math.Min(c.R, Math.Min(c.G, c.B)) > cutAt; };
            var glyphs = new List<int[]>();
            int start = -1;
            for (int x = x0; x <= x1; x++)
            {
                bool any = false;
                if (x < x1) for (int y = top; y < bottom && !any; y++) any = lit(x, y);
                if (any) { if (start < 0) start = x; }
                else if (start >= 0) { glyphs.Add(new[] { start, x - 1 }); start = -1; }
            }
            if (name.Any(c => !char.IsLetterOrDigit(c) && c != '_') || glyphs.Count != name.Length) return name;
            var sb = new System.Text.StringBuilder(name);
            for (int i = 0; i < name.Length; i++)
            {
                if (name[i] != 'l' && name[i] != 'I') continue;
                int g0 = glyphs[i][0], g1 = glyphs[i][1], gTop = -1, gBottom = -1;
                for (int y = top; y < bottom; y++)
                    for (int x = g0; x <= g1; x++) if (lit(x, y)) { if (gTop < 0) gTop = y; gBottom = y; break; }
                if (gTop < 0 || gBottom - gTop < 5) continue;

                int quarter = gTop + (gBottom - gTop) / 4, half = gTop + (gBottom - gTop) / 2;
                int leftTop = int.MaxValue, leftLow = int.MaxValue;
                for (int y = gTop; y <= gBottom; y++)
                    for (int x = g0; x <= g1; x++)
                        if (lit(x, y))
                        {
                            if (y <= quarter) leftTop = Math.Min(leftTop, x);
                            else if (y >= half) leftLow = Math.Min(leftLow, x);
                            break;
                        }
                if (leftTop == int.MaxValue || leftLow == int.MaxValue) continue;
                int stem = g1 - leftLow + 1;
                if (leftLow - leftTop >= Math.Max(2, stem / 2)) sb[i] = '1';
            }
            return sb.ToString();
        }

        internal static string GluedBadgeOff(Frame f, string name, string line, Rectangle lineBox)
        {
            if (name == null || name.Length < 4 || "OoQ0".IndexOf(name[name.Length - 1]) < 0) return name;
            if (Regex.Split((line ?? "").Trim(), @"\s+").Skip(1).Any(w => Regex.IsMatch(w, @"^(?:[OoQ0@©®○◯Ⓞ①-⑥]|\(?[1-6]\)?)$"))) return name;
            return BadgeRight(f, lineBox) ? name.Substring(0, name.Length - 1) : name;
        }

        internal static bool BadgeRight(Frame f, Rectangle lineBox)
        {
            int h = Math.Max(8, lineBox.Height);
            int top = Math.Max(0, lineBox.Y - h / 3), bottom = Math.Min(f.Height, lineBox.Bottom + h / 3);
            int x0 = Math.Max(0, lineBox.X), x1 = Math.Min(f.Width, lineBox.Right + h);
            if (x1 - x0 < 4 || bottom - top < 6) return false;
            var lit = new bool[x1 - x0, bottom - top];
            for (int x = x0; x < x1; x++)
                for (int y = top; y < bottom; y++)
                {
                    var c = f.Pixel(x, y);
                    lit[x - x0, y - top] = (c.R + c.G + c.B) / 3 > 140;
                }
            int W = x1 - x0, H = bottom - top;
            Func<int, bool> col = x => { for (int y = 0; y < H; y++) if (lit[x, y]) return true; return false; };
            for (int x = 0; x < W; )
            {
                if (!col(x)) { x++; continue; }
                int a = x;
                while (x < W && col(x)) x++;
                int b = x - 1, minY = H, maxY = -1;
                for (int i = a; i <= b; i++) for (int y = 0; y < H; y++) if (lit[i, y]) { minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }
                int w = b - a + 1, sh = maxY - minY + 1;
                if (sh < h * 0.6 || w < sh * 0.8 || w > sh * 1.5) continue;
                Func<int, List<int>> runs = y =>
                {
                    var r = new List<int>();
                    for (int i = a; i <= b; i++) if (lit[i, y] && (i == a || !lit[i - 1, y])) r.Add(i);
                    return r;
                };

                if (runs(minY).Count != 1 || runs(maxY).Count > 2) continue;
                for (int y = minY + sh * 3 / 10; y <= minY + sh * 7 / 10; y++)
                {
                    var r = runs(y);
                    if (r.Count == 3 && r[1] > a + w / 4 && r[1] < b - w / 4) return true;
                }
            }
            return false;
        }

        internal static readonly int[] XpToNext = { 10, 18, 30, 45, 50, 70, 120, 155, 195, 240, 284, 333, 384, 439, 497 };

        internal static bool? LevelFitsXp(int lv, int xpNext)
        {
            if (lv < 1 || xpNext <= 0) return null;

            if (lv >= 40 && xpNext >= 100 && xpNext < 3000) return false;
            if (lv > XpToNext.Length) return null;
            return xpNext <= XpToNext[lv - 1] * 3;
        }

        internal static double XpAt(int lv) { return 1.90197 * Math.Pow(lv, 1.8) * Math.Pow(1.02, Math.Min(lv, 150)) * Math.Pow(1.03, Math.Max(0, lv - 150)); }

        internal static int LevelByXp(int xpNext)
        {
            if (xpNext < 3200) return -1;
            for (int lv = 40; lv <= 400; lv++)
            {
                double at = XpAt(lv);
                if (Math.Abs(at - xpNext) <= Math.Max(1.5, at * 0.00006)) return lv;
                if (at > xpNext * 1.01) break;
            }
            return -1;
        }

        static Func<int, int, bool> BadgeGold(Frame f)
        {
            return (x, y) =>
            {
                if (x < 0 || y < 0 || x >= f.Width || y >= f.Height) return false;
                var c = f.Pixel(x, y);
                return Math.Abs(c.R - 212) <= 22 && Math.Abs(c.G - 175) <= 22 && c.B <= 95 || EventOrange(c);
            };
        }

        static Rectangle BadgeInk(Frame f, Rectangle badge, double side)
        {
            var r = Rectangle.Intersect(badge, new Rectangle(0, 0, f.Width, f.Height));
            int reach = Math.Max(3, (int)(0.22 * side));
            var gold = BadgeGold(f);
            Func<int, int, int, int, bool> goldAlong = (x, y, dx, dy) =>
            {
                for (int k = 1; k <= reach; k++) if (gold(x + k * dx, y + k * dy)) return true;
                return false;
            };
            r = BadgeBlock(r, side, gold);
            if (r.IsEmpty) return Rectangle.Empty;
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            for (int y = r.Top; y < r.Bottom; y++)
                for (int x = r.Left; x < r.Right; x++)
                {
                    var c = f.Pixel(x, y);
                    if ((c.R + c.G + c.B) / 3 >= 90) continue;
                    if (!goldAlong(x, y, -1, 0) || !goldAlong(x, y, 1, 0) || !goldAlong(x, y, 0, -1) || !goldAlong(x, y, 0, 1)) continue;
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                }
            if (x1 < 0 || x1 - x0 > 0.42 * side || y1 - y0 > 0.35 * side || y1 - y0 < 0.06 * side) return Rectangle.Empty;
            return Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1);
        }

        internal static int SevensByShape(Frame f, Rectangle ink, int level)
        {
            string d = level.ToString();
            if (d.IndexOfAny(new[] { '1', '7' }) < 0 || ink.Height < 6) return level;
            ink = Rectangle.Intersect(ink, new Rectangle(0, 0, f.Width, f.Height));
            Func<int, int, int> dark = (x, y) => { var c = f.Pixel(x, y); return Math.Max(0, 165 - (c.R + c.G + c.B) / 3); };
            foreach (int cut in new[] { 60, 80, 100 })
            {
                var glyphs = new List<int[]>();
                int start = -1;
                for (int x = ink.Left; x <= ink.Right; x++)
                {
                    bool any = false;
                    if (x < ink.Right) for (int y = ink.Top; y < ink.Bottom && !any; y++) any = dark(x, y) >= cut;
                    if (any) { if (start < 0) start = x; }
                    else if (start >= 0) { glyphs.Add(new[] { start, x - 1 }); start = -1; }
                }
                if (glyphs.Count != d.Length) continue;
                var sb = new System.Text.StringBuilder(d);
                int part = Math.Max(2, ink.Height / 4);
                for (int i = 0; i < d.Length; i++)
                {
                    if (d[i] != '1' && d[i] != '7') continue;

                    Func<int, int, double> right = (y0, y1) =>
                    {
                        double best = -1;
                        for (int x = glyphs[i][0]; x <= glyphs[i][1]; x++)
                        {
                            double sum = 0;
                            for (int y = y0; y < y1; y++) sum += dark(x, y);
                            double share = sum / (y1 - y0) / 130;
                            if (share >= 0.25) best = x + Math.Min(1, share);
                        }
                        return best;
                    };
                    double head = right(ink.Top, ink.Top + part), foot = right(ink.Bottom - part, ink.Bottom);
                    if (head < 0 || foot < 0) continue;
                    double slant = (head - foot) / ink.Height;
                    if (LevelTrace != null) LevelTrace(d + "[" + i + "] slant " + slant.ToString("0.00"));
                    if (d[i] == '7' && slant < 0.10) sb[i] = '1';
                    else if (d[i] == '1' && slant > 0.22) sb[i] = '7';
                }
                return int.Parse(sb.ToString());
            }
            return level;
        }
        internal static Action<string> LevelTrace;

        static Rectangle BadgeBlock(Rectangle r, double side, Func<int, int, bool> gold)
        {
            if (r.Width <= 0 || r.Height <= 0) return Rectangle.Empty;
            int need = Math.Max(3, (int)(0.1 * side)), minRun = Math.Max(4, (int)(0.15 * side));
            var cols = new int[r.Width];
            for (int x = r.Left; x < r.Right; x++)
                for (int y = r.Top; y < r.Bottom; y++) if (gold(x, y)) cols[x - r.Left]++;
            int end = -1, start = -1;
            for (int i = cols.Length - 1; i >= 0; i--)
            {
                if (cols[i] >= need) { if (end < 0) end = i; start = i; }
                else if (end >= 0)
                {
                    if (end - start + 1 >= minRun) break;
                    end = start = -1;
                }
            }
            if (end < 0 || end - start + 1 < minRun) return Rectangle.Empty;
            int left = r.Left + start, right = r.Left + end + 1, top = -1, bottom = -1;
            int rowNeed = Math.Max(2, (right - left) / 4);
            for (int y = r.Top; y < r.Bottom; y++)
            {
                int n = 0;
                for (int x = left; x < right; x++) if (gold(x, y)) n++;
                if (n >= rowNeed) { if (top < 0) top = y; bottom = y + 1; }
            }
            return top < 0 ? Rectangle.Empty : Rectangle.FromLTRB(left, top, right, bottom);
        }

        static bool TryRead(Frame f, Rectangle area, int scale, Func<string, bool> ok, out string text)
        {
            var tries = new[] { new { S = scale, P = Prep.None }, new { S = scale + 1, P = Prep.None }, new { S = scale, P = Prep.DarkText }, new { S = Math.Max(1, scale - 1), P = Prep.None } };
            foreach (var t in tries)
            {
                text = Ocr.ReadText(f, area, t.S, t.P);
                if (ok(text)) return true;
            }
            text = null;
            return false;
        }

        static bool ReadBar(Frame f, Rectangle area, int scale, int minMax, double fill, int knownMax, out int cur, out int max, out string raw)
        {
            bool lost;
            return ReadBar(f, area, scale, minMax, fill, knownMax, false, out cur, out max, out raw, out lost);
        }

        bool ReadTopBar(Frame f, Rectangle bar, int scale, int minMax, int i, out int cur, out int max, out string raw)
        {
            bool lost;
            double fill = BarFill(f, bar);
            barLook[i] = string.Format(System.Globalization.CultureInfo.InvariantCulture, "the bar measured {0}, its max known {1}",
                fill < 0 ? "nothing" : fill.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " full", barMax[i] > 0 ? barMax[i].ToString() : "not yet");
            if (ReadBar(f, bar, scale, minMax, fill, barMax[i], barShort[i] < 3, out cur, out max, out raw, out lost)) { barShort[i] = 0; return true; }
            if (lost) barShort[i]++;

            if (i < 2 && fill >= 0 && !lost && barMax[i] >= minMax)
            {
                max = barMax[i];
                cur = Math.Max(0, Math.Min(max, (int)Math.Floor(fill * max - 0.5)));
                raw = "";
                barLook[i] += " (read from the fill: " + cur + " / " + max + ")";
                return true;
            }
            return false;
        }

        internal static bool DigitLost(int known, int max)
        {
            if (known <= 0 || max <= 0 || max >= known) return false;
            string k = known.ToString(), m = max.ToString();
            if (m.Length != k.Length - 1) return false;
            for (int i = 0; i < k.Length; i++) if (k.Remove(i, 1) == m) return true;
            return false;
        }

        internal static bool LastDigitHidden(int known, int max) { return known >= 100 && max >= 10 && max == known / 10; }

        internal void MaxFromUpgrades(int energy, int stamina, int health)
        {
            var up = new[] { energy, stamina, health };
            for (int i = 0; i < 3; i++)
            {
                if (up[i] <= 0 || barMax[i] <= 0) continue;
                bool hidden = up[i] >= 100 && barMax[i] >= 10 && barMax[i] < 100 && up[i] / 10 <= barMax[i] && up[i] / 10 >= barMax[i] * 6 / 10;
                bool timer = barMax[i] == up[i] * 10 + 1 || barMax[i] == up[i] * 100 + 11;
                if (!hidden && !timer) continue;
                log("Bars: the " + new[] { "energy", "stamina", "health" }[i] + " bar's max read " + barMax[i] + ", your upgrades say " + up[i] + " - that one counts");
                barMax[i] = up[i]; barShort[i] = 0;
            }
        }

        internal static bool MaxJumped(int known, int max) { return known > 0 && max > known * 3 / 2 + 5; }

        internal static bool TimerInMax(int known, int cur, int max, double fill, out int c, out int m)
        {
            c = cur; m = max;
            if (known < 10 || fill < 0 || (max != known * 10 + 1 && max != known * 100 + 11)) return false;
            foreach (int v in new[] { cur, cur / 10 })
                if (v <= known && FitsFill(v, known, fill)) { c = v; m = known; return true; }
            return false;
        }

        internal static bool MaxDropped(int known, int max) { return known > 0 && max > 0 && max * 2 < known; }

        static bool ReadBar(Frame f, Rectangle area, int scale, int minMax, double fill, int knownMax, bool refuseLost, out int cur, out int max, out string raw, out bool lost)
        {
            lost = false;
            int lo = Math.Max(2, scale - 1);

            var left = new Rectangle(area.X, area.Y, area.Width * 45 / 100, area.Height);
            var tries = new[]
            {
                new { R = left, S = scale + 2, P = Prep.Contrast }, new { R = left, S = scale + 2, P = Prep.None }, new { R = left, S = scale + 1, P = Prep.Contrast },
                new { R = area, S = scale, P = Prep.WhiteText }, new { R = area, S = scale, P = Prep.WhiteBright }, new { R = area, S = scale, P = Prep.WhiteSoft },
                new { R = area, S = scale + 1, P = Prep.WhiteText }, new { R = area, S = scale + 1, P = Prep.WhiteBright }, new { R = area, S = lo, P = Prep.WhiteSoft },
                new { R = area, S = lo, P = Prep.WhiteBright }, new { R = area, S = scale, P = Prep.None }, new { R = left, S = scale, P = Prep.Contrast },

                new { R = left, S = scale, P = Prep.WhiteText }, new { R = left, S = scale, P = Prep.WhiteSoft }, new { R = left, S = scale + 1, P = Prep.WhiteBright },

                new { R = area, S = scale + 1, P = Prep.DarkText }, new { R = area, S = scale + 2, P = Prep.DarkText },
            };

            var seen = new List<Tuple<int, int, string>>();
            var split = new List<Tuple<int, int, string>>();
            int maxRead = -1;
            string maxRaw = "", allText = "";

            Func<string, string> withEnd = r => Parse.Has(r, "FULL") || Parse.RegenTimer(r) >= 0 ? r : r + " " + Ocr.ReadText(f, area, scale, Prep.WhiteSoft);
            foreach (var t in tries)
            {
                string text = Ocr.ReadText(f, t.R, t.S, t.P);

                text = Regex.Replace(text ?? "", @"(/\s*)[i{|!\[]\s?(?=[0-9])", "${1}1");
                allText += " " + text;
                int c, m;
                if (!Parse.Fraction(text, out c, out m, true) || m < minMax || c > m)
                {
                    SlashLost(text, minMax, fill, knownMax, refuseLost, split);

                    var only = Regex.Match(text, @"[/|]\s*([0-9OoIlSB]{1,7})(?![0-9])");
                    if (maxRead < 0 && only.Success && int.TryParse(Parse.Digits(only.Groups[1].Value), out m) && LastDigitHidden(knownMax, m)) { maxRead = knownMax; maxRaw = text; }
                    else if (maxRead < 0 && only.Success && int.TryParse(Parse.Digits(only.Groups[1].Value), out m) && m >= minMax && !(refuseLost && (DigitLost(knownMax, m) || MaxJumped(knownMax, m) || MaxDropped(knownMax, m)))) { maxRead = m; maxRaw = text; }
                    continue;
                }

                int tc, tm;
                if (TimerInMax(knownMax, c, m, fill, out tc, out tm)) { c = tc; m = tm; }
                if (LastDigitHidden(knownMax, m)) m = knownMax;
                if (refuseLost && (DigitLost(knownMax, m) || MaxJumped(knownMax, m) || MaxDropped(knownMax, m))) { lost = true; continue; }
                if (maxRead < 0) { maxRead = m; maxRaw = text; }
                if (fill >= 0 && !FitsFill(c, m, fill))
                {
                    string d = c.ToString();
                    if (d.Length > 1 && d[0] == '1' && FitsFill(int.Parse(d.Substring(1)), m, fill)) c = int.Parse(d.Substring(1));
                    else continue;
                }
                var same = seen.FirstOrDefault(s => s.Item1 == c && s.Item2 == m);
                if (same != null) { cur = c; max = m; raw = withEnd(same.Item3); return true; }
                seen.Add(Tuple.Create(c, m, text));
            }
            if (seen.Count > 0) { cur = seen[0].Item1; max = seen[0].Item2; raw = withEnd(seen[0].Item3); return true; }

            var twice = split.GroupBy(s => s.Item1 * 100000L + s.Item2).OrderByDescending(g => g.Count())
                             .FirstOrDefault(g => g.Count() >= 2 || (knownMax > 0 && g.First().Item2 == knownMax));
            if (twice != null) { cur = twice.First().Item1; max = twice.First().Item2; raw = withEnd(twice.First().Item3); return true; }

            if (maxRead < 0 && fill >= 0 && knownMax > 0 && (fill >= 0.99 || Regex.IsMatch(allText, @"(?<![0-9])" + knownMax + @"(?![0-9])"))) maxRead = knownMax;
            if (fill >= 0 && maxRead >= minMax)
            {

                cur = (int)Math.Floor(fill * maxRead + 0.3); max = maxRead; raw = withEnd(maxRaw);
                return true;
            }
            cur = max = -1; raw = "";
            return false;
        }

        static void SlashLost(string text, int minMax, double fill, int knownMax, bool refuseLost, List<Tuple<int, int, string>> split)
        {
            if (fill < 0) return;
            var mt = Regex.Match(text ?? "", @"^\s*([0-9]{1,7})\s*[)(;:!|\]\[]?\s+([0-9]{1,7})(?![0-9])|^\s*([0-9]{1,7})\s+1([0-9]{1,7})(?![0-9])");
            if (!mt.Success) return;
            var picks = new List<Tuple<int, int>>();
            if (mt.Groups[1].Success)
            {
                int a = int.Parse(mt.Groups[1].Value), b = int.Parse(mt.Groups[2].Value);
                picks.Add(Tuple.Create(a, b));
                if (mt.Groups[2].Value.Length > 1 && mt.Groups[2].Value[0] == '1') picks.Add(Tuple.Create(a, int.Parse(mt.Groups[2].Value.Substring(1))));
            }
            else picks.Add(Tuple.Create(int.Parse(mt.Groups[3].Value), int.Parse(mt.Groups[4].Value)));
            foreach (var p in picks)
            {
                int c = p.Item1, m = p.Item2;
                if (LastDigitHidden(knownMax, m)) m = knownMax;
                if (m < minMax || c > m || !FitsFill(c, m, fill)) continue;
                if (refuseLost && (DigitLost(knownMax, m) || MaxJumped(knownMax, m) || MaxDropped(knownMax, m))) continue;
                split.Add(Tuple.Create(c, m, text));
                return;
            }
        }

        static bool FitsFill(int cur, int max, double fill) { return fill <= 0 ? cur == 0 : Math.Abs(cur - fill * max) <= Math.Max(1.5, 0.03 * max); }

        static double BarFill(Frame f, Rectangle row)
        {
            int cy = row.Y + row.Height / 2, x = Math.Max(0, row.Left), end = Math.Min(f.Width, row.Right);
            if (cy < 0 || cy >= f.Height) return -1;
            while (x < end && !IsBarFill(f.Pixel(x, cy)) && !IsBarTrack(f.Pixel(x, cy))) x++;
            if (x + 40 >= end) return -1;

            int top = cy, bottom = cy, col = x + 2;
            while (top > row.Top && (IsBarFill(f.Pixel(col, top - 1)) || IsBarTrack(f.Pixel(col, top - 1)))) top--;
            while (bottom < row.Bottom && (IsBarFill(f.Pixel(col, bottom + 1)) || IsBarTrack(f.Pixel(col, bottom + 1)))) bottom++;
            int h = bottom - top, maxGap = Math.Max(6, row.Height / 4);
            if (h < 8) return -1;
            double a = FillOnRow(f, x - 3, end, top + (int)Math.Round(h * 0.15), maxGap), b = FillOnRow(f, x - 3, end, bottom - (int)Math.Round(h * 0.15), maxGap);

            if (b >= 0 && (a < 0 || Math.Abs(a - b) > 0.02))
            {
                double c = FillOnRow(f, x - 3, end, top + (int)Math.Round(h * 0.7), maxGap);
                return c < 0 || Math.Abs(c - b) > 0.02 ? -1 : (c + b) / 2;
            }
            return a < 0 || b < 0 || Math.Abs(a - b) > 0.02 ? -1 : (a + b) / 2;
        }

        static double FillOnRow(Frame f, int from, int end, int y, int maxGap)
        {
            int x = Math.Max(1, from);
            end = Math.Min(end, f.Width - 2);
            while (x < end && !IsBarFill(f.Pixel(x, y)) && !IsBarTrack(f.Pixel(x, y))) x++;
            int left = x, fillEnd = x, gap = 0;
            if (!FrameLeftOf(f, left, y)) return -1;
            bool track = false;
            for (; x < end && gap <= maxGap && !BarEnds(f, x, y); x++)
            {
                var c = f.Pixel(x, y);
                if (IsBarFill(c)) { if (track) return -1; fillEnd = x + 1; gap = 0; }
                else if (IsBarTrack(c)) { track = true; gap = 0; }
                else gap++;
            }
            if (x >= end || !BarEnds(f, x, y) || x - left < 40) return -1;

            if (!track && fillEnd > left && x - fillEnd <= 2) return 1;
            return (double)(fillEnd - left) / (x - left);
        }

        static bool FrameLeftOf(Frame f, int left, int y)
        {
            for (int k = 1; k <= 3 && left - k >= 0; k++)
            {
                var c = f.Pixel(left - k, y);
                if (IsBarFrame(c) || IsFrameEdge(c)) return true;
                if (IsHeaderBack(c) || IsBarFill(c) || IsBarTrack(c)) return false;
            }
            return false;
        }

        static bool BarEnds(Frame f, int x, int y)
        {
            if (!IsBarFrame(f.Pixel(x, y)) && !IsFrameEdge(f.Pixel(x, y))) return false;
            for (int k = 1; k <= 3; k++)
            {
                var c = f.Pixel(x + k, y);
                if (IsHeaderBack(c)) return IsHeaderBack(f.Pixel(x + k + 1, y));
                if (!IsBarFrame(c) && !IsFrameEdge(c)) return false;
            }
            return false;
        }

        static bool IsFrameEdge(Color c)
        {
            int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
            return max - min <= 9 && max >= 31 && max <= 50 && min >= 24 || EventFace(c)

                || c.G >= 34 && c.G <= 52 && c.G - c.R >= 8 && c.G - c.R <= 22 && c.G >= c.B && c.B > c.R;
        }

        static bool IsBarFrame(Color c) { return Math.Abs(c.R - 38) <= 6 && Math.Abs(c.G - 38) <= 6 && Math.Abs(c.B - 40) <= 6 || EventFace(c) || Math.Abs(c.R - 28) <= 4 && Math.Abs(c.G - 44) <= 4 && Math.Abs(c.B - 37) <= 4; }

        static bool IsHeaderBack(Color c) { return Math.Abs(c.R - 26) <= 5 && Math.Abs(c.G - 26) <= 5 && Math.Abs(c.B - 28) <= 5 || Math.Abs(c.R - 24) <= 3 && Math.Abs(c.G - 20) <= 3 && Math.Abs(c.B - 32) <= 3 || Math.Abs(c.R - 18) <= 3 && Math.Abs(c.G - 30) <= 3 && Math.Abs(c.B - 25) <= 3; }

        static bool IsBarFill(Color c)
        {
            int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
            return max >= 120 && max - min >= 60;
        }

        static bool IsBarTrack(Color c) { return Math.Max(c.R, Math.Max(c.G, c.B)) <= 20; }

        public string ToastIn(Frame f)
        {
            var v = ViewOf(f);
            if (v.Problem != null) return null;
            var gold = GoldToastBox(f, v, v.Energy.CenterY);
            if (!gold.IsEmpty) return GoldToastText(f, v, gold);
            if (f.Near(ToastProbeX(v), v.Energy.CenterY, HEADER_BG, 14)) return null;
            return ToastText(f, v);
        }

        internal string StackedToast(Frame f, Func<string, bool> isMine)
        {
            var v = ViewOf(f);
            if (v.Problem != null || isMine == null) return null;
            double row = 34.5 * v.HeaderScale;
            int x = ToastProbeX(v) - 8, top = Math.Max(0, (int)(v.Energy.CenterY - row / 2));
            var area = Rectangle.Intersect(new Rectangle(x, top, v.Width - x, (int)(5 * row)), new Rectangle(0, 0, f.Width, f.Height));
            if (area.Width < 20 || area.Height < 8) return null;
            int s = View.ScaleFor(20 * v.HeaderScale);
            foreach (int scale in new[] { s, s + 1 })
            {
                var mine = Ocr.Read(f, area, scale, Prep.None).Where(l => isMine(l.Text)).OrderBy(l => l.Box.Y).FirstOrDefault();
                if (mine != null) return mine.Text;
            }
            return null;
        }

        public string ReadToast(int waitForItMs) { return ReadToast(waitForItMs, null); }

        public string ReadToast(int waitForItMs, Func<string, bool> isMine) { return ReadToast(waitForItMs, isMine, false); }

        public string ReadToast(int waitForItMs, Func<string, bool> isMine, bool stacked)
        {
            int end = Environment.TickCount + waitForItMs;
            do
            {
                using (var f = Capture())
                {
                    string t = ToastIn(f);
                    if (!string.IsNullOrWhiteSpace(t) && (isMine == null || isMine(t))) return t;
                    if (stacked && isMine != null && t != null)
                    {
                        string under = StackedToast(f, isMine);
                        if (under != null) return under;
                    }
                }
                Wait(150);
            } while (end - Environment.TickCount > 0);
            return null;
        }

        public bool OnTab(Frame f, Tab t) { var v = ViewOf(f); return v.Problem == null && v.IsSelected(f, t); }

        public Tab? SelectedTab(Frame f) { var v = ViewOf(f); return v.Problem == null ? v.Selected(f) : null; }

        public bool OpenTab(Tab t) { return OpenTab(t, false); }

        public bool OpenTab(Tab t, bool toBuy)
        {
            bool shop = toBuy && (t == Tab.Shop || t == Tab.Properties || t == Tab.BlackMarket);
            if (!shop) Guard(View.TabLabels[t]);
            if (NotInMenu(t)) return false;
            int rolls = 0, rolled = 0;
            Dictionary<Tab, int> before = null;
            bool chatTried = false, lookedAgain = false, foldTried = false, stillRoll = false;
            int pressedNoChange = 0, animalsShut = 0;
            OcrLine fold = null;

            int scan = 0;
            Dictionary<Tab, int> scanFrom = null;
            bool topSeen = false, bottomSeen = false;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                View v, cached = view;
                View.Place place;
                bool roll = false;
                using (var f = Capture())
                {
                    v = ViewOf(f);

                    if (v.Problem != null) { bool cleared = ClearPopupIfAny(f); ForgetView(); if (!cleared) Wait(1000); continue; }

                    if (v == cached && !v.ReadMenu(f)) { ForgetView(); Wait(1000); continue; }
                    if (v.IsSelected(f, t)) return TabOpen();

                    if (!foldTried && v.EventsOpen && v.EventsBar != null && !v.Tabs.ContainsKey(t)) { foldTried = true; fold = v.EventsBar; }
                    place = v.Find(f, t);

                    if (place.Label != null && MenuDimmed(f, v))
                    {
                        var w = ReadDistrictWindow(f);
                        if (w != null) { CloseDistrict(w); ForgetView(); continue; }

                        if (CloseRulingFamily(f)) { ForgetView(); continue; }

                        if (animalsShut < 2 && CloseTraits(f)) { animalsShut++; ForgetView(); continue; }
                        if (animalsShut < 2 && ReadAnimalsWindow(f) != null) { animalsShut++; log("Closing the Animals window left open over the game's menu"); CloseAnimals(); ForgetView(); continue; }
                    }
                    else if (place.Label != null && IsLockedEntry(f, v, place.Label))
                    {
                        MarkNotInMenu(t, null);
                        return false;
                    }
                    if (place.Spot == View.Spot.Up || place.Spot == View.Spot.Down)
                    {

                        int dir = place.Spot == View.Spot.Down ? 1 : -1;
                        var now = v.MenuSignature();
                        stillRoll = rolled == dir && View.SameMenu(before, now);
                        if (stillRoll) place = v.AtEnd(f, t, dir);

                        if (place.Spot == View.Spot.Up || place.Spot == View.Spot.Down) { roll = true; before = now; rolled = dir; }
                    }

                    if (place.Spot == View.Spot.Absent)
                    {
                        var now = v.MenuSignature();
                        if (scan != 0 && View.SameMenu(scanFrom, now)) { if (scan < 0) topSeen = true; else bottomSeen = true; }
                        int dir = !topSeen ? -1 : !bottomSeen ? 1 : 0;
                        if (dir != 0) { roll = true; scan = dir; scanFrom = now; rolled = dir; before = null; }
                    }
                }
                if (fold != null)
                {
                    Press(fold.Text, fold.CenterX, fold.CenterY, 700);
                    fold = null;
                    ForgetView();
                    rolled = 0; before = null;
                    attempt--;
                    continue;
                }
                if (roll)
                {

                    if (!chatTried)
                    {
                        chatTried = true;
                        using (var f = Capture()) if (HideChat(f) || CloseMenuTip(f)) { ForgetView(); rolled = 0; before = null; attempt--; continue; }
                    }

                    if (rolls++ >= 12) break;

                    if (stillRoll) { Win.Hover(v.Menu.X + v.Menu.Width / 2, v.Menu.Y + v.Menu.Height / 2); Wait(500); }
                    Scroll(v.Menu.X + v.Menu.Width / 2, v.Menu.Y + v.Menu.Height / 2, rolled > 0 ? -5 : 5);
                    ForgetView();
                    attempt--;
                    continue;
                }
                if (place.Spot == View.Spot.Absent || place.Spot == View.Spot.Hidden)
                {

                    if (!chatTried)
                    {
                        chatTried = true;
                        using (var f = Capture()) if (HideChat(f) || CloseMenuTip(f)) { ForgetView(); continue; }
                    }
                    if (!lookedAgain) { lookedAgain = true; Wait(700); ForgetView(); continue; }
                    if (place.Spot == View.Spot.Absent) { MarkNotInMenu(t, topSeen && bottomSeen ? "not found from the top of the menu to its bottom" : place.Why); return false; }
                    log("Can't read " + View.TabLabels[t] + " in the game's menu (" + place.Why + ") - not pressing anything there");
                    Snapshot("menu entry unreadable " + t, 60);
                    return false;
                }
                var label = place.Label;
                if (label.CenterY < ChatZoneBottom || attempt > 0)
                    using (var f = Capture()) if (HideChat(f)) { ForgetView(); continue; }

                bool slow = pressedNoChange >= 2 || DateTime.UtcNow < slowUntil;
                if (shop) PressShopEntry(label, t, slow);
                else if (slow) PressSlow(label.Text, label.CenterX, label.CenterY, 650);
                else Press(label.Text, label.CenterX, label.CenterY, 650);
                using (var f = Capture())
                {
                    if (OnTab(f, t))
                    {
                        if (pressedNoChange >= 2) SlowPressWorked(t);
                        return TabOpen();
                    }
                    if (ClearPopupIfAny(f)) continue;

                    if (pressedNoChange >= 1 && (CloseNotifyPrompt(f) || CloseEventPopup(f) || CloseInvite(f))) { Wait(800); ForgetView(); continue; }

                    var dw = ReadDistrictWindow(f);
                    if (dw != null) { CloseDistrict(dw); ForgetView(); continue; }
                }
                if (++pressedNoChange == 2) NoteFrontWindow(t);
                Win.Park();
                Wait(1500);
                ForgetView();
            }

            string language = null;
            using (var f = Capture()) { if (OnTab(f, t)) return TabOpen(); language = ViewOf(f).Language; }

            if (language == null && CloseTerritoryToasts())
            {
                ForgetView();
                using (var f = Capture()) if (OnTab(f, t)) return TabOpen();
            }
            if (language != null) { log("Could not open " + t + ": " + View.InLanguage(language)); Snapshot("game in " + language, 60); return false; }

            if (!openRetrying)
            {
                openRetrying = true;
                try { Wait(3000); ForgetView(); return OpenTab(t, toBuy); }
                finally { openRetrying = false; }
            }

            string over = null;
            try { over = Win.CoverNow(); } catch (Exception) { }
            log("Could not open " + t + (over != null ? " - " + over + " lies over Roblox, minimize it or move it off" : " - is something covering the game?"));
            if (TabFails++ == 0) TabFailsSince = DateTime.UtcNow;
            Snapshot("could not open " + t, 60);
            return false;
        }

        bool openRetrying;

        DateTime frontSaid = DateTime.MinValue;

        void NoteFrontWindow(Tab t)
        {
            if (DateTime.UtcNow - frontSaid < TimeSpan.FromMinutes(30)) return;
            frontSaid = DateTime.UtcNow;
            string front;
            try { front = Win.FrontWindow(); }
            catch (Exception e) { front = "unknown (" + e.GetType().Name + ")"; }
            log("Pressed " + View.TabLabels[t] + " twice and the game didn't change - the window in front: " + front);
        }

        DateTime slowUntil = DateTime.MinValue, slowSaid = DateTime.MinValue;

        void SlowPressWorked(Tab t)
        {
            slowUntil = DateTime.UtcNow.AddMinutes(30);
            if (DateTime.UtcNow - slowSaid < TimeSpan.FromMinutes(30)) return;
            slowSaid = DateTime.UtcNow;
            log("Opened " + View.TabLabels[t] + " with a slower press (the quick one did nothing twice) - menu presses go slower for 30 minutes");
            Snapshot("tab opened by a slow press", 0, true, false);
        }

        void PressSlow(string text, int x, int y, int waitMs)
        {
            Guard(text);
            if (OnlyNavigate && !NavigationPress(text, x, y)) RefuseInCheck(text);
            Check(); NoteLateFrame(); Win.SlowClick(x, y); Wait(waitMs + (FrameLag() > 0 ? 800 : 0));
        }

        bool TabOpen() { tabOpenedAt = DateTime.UtcNow; TabFails = 0; return true; }

        public int TabFails { get; private set; }
        public DateTime TabFailsSince { get; private set; }

        readonly Dictionary<Tab, DateTime> notInMenu = new Dictionary<Tab, DateTime>();
        readonly HashSet<Tab> saidNotInMenu = new HashSet<Tab>();

        public bool NotInMenu(Tab t)
        {
            DateTime until;
            return notInMenu.TryGetValue(t, out until) && DateTime.UtcNow < until;
        }

        void MarkNotInMenu(Tab t, string why)
        {
            notInMenu[t] = DateTime.UtcNow.AddHours(1);
            if (!saidNotInMenu.Add(t)) return;
            if (why == null) { log(View.TabLabels[t] + " is locked in the game's menu: it opens at a higher level. The bot looks again after each level-up."); return; }
            log(View.TabLabels[t] + " isn't in the game's menu (" + why + "). Maybe not open at your level yet. The bot looks again every hour and after a level-up.");
            Snapshot("not in the menu " + t, 0, true);
        }

        internal static bool IsLockedEntry(Frame f, View v, OcrLine label)
        {
            int ink = 0;
            var box = Rectangle.Intersect(label.Box, new Rectangle(0, 0, f.Width, f.Height));
            for (int y = box.Top; y < box.Bottom; y++)
                for (int x = box.Left; x < box.Right; x++) { var c = f.Pixel(x, y); ink = Math.Max(ink, (c.R + c.G + c.B) / 3); }
            if (ink >= 150) return false;
            int x0 = v.Menu.Right - (int)(v.Menu.Width * 0.22), x1 = Math.Min(f.Width, v.Menu.Right - 2);
            int grey = 0, gold = 0, n = 0;
            for (int y = Math.Max(0, label.CenterY - label.Box.Height); y <= Math.Min(f.Height - 1, label.CenterY + label.Box.Height); y++)
                for (int x = Math.Max(0, x0); x < x1; x++)
                {
                    var c = f.Pixel(x, y); n++;
                    int mx = Math.Max(c.R, Math.Max(c.G, c.B)), mn = Math.Min(c.R, Math.Min(c.G, c.B));
                    if (c.R > 150 && c.R - c.B > 80) gold++;
                    else if (mx - mn < 25 && mx >= 90 && mx < 200) grey++;
                }
            return n > 0 && grey * 100 >= 3 * n && gold * 10 < n;
        }

        internal static bool MenuDimmed(Frame f, View v)
        {
            if (v.Tabs.Count < 3) return false;
            foreach (var l in v.Tabs.Values)
            {
                var box = Rectangle.Intersect(l.Box, new Rectangle(0, 0, f.Width, f.Height));
                for (int y = box.Top; y < box.Bottom; y++)
                    for (int x = box.Left; x < box.Right; x++) { var c = f.Pixel(x, y); if ((c.R + c.G + c.B) / 3 >= 150) return false; }
            }
            return true;
        }

        public void MenuChanged() { notInMenu.Clear(); }

        public void MenuChanged(Tab t) { notInMenu.Remove(t); }

        public string KnownMax { get { return string.Join(",", barMax); } }

        public void SeedMax(string kept)
        {
            var parts = (kept ?? "").Split(',');
            int m;
            for (int i = 0; i < 3 && i < parts.Length; i++)
                if (barMax[i] <= 0 && int.TryParse(parts[i].Trim(), out m) && m > 0) barMax[i] = m;
        }

        public void ResetAccount(string from, string to)
        {
            notInMenu.Clear();
            saidNotInMenu.Clear();
            jobScroll.Clear();
            if (!string.IsNullOrEmpty(from)) maxOf[from] = (int[])barMax.Clone();
            int[] known;
            if (!string.IsNullOrEmpty(to) && maxOf.TryGetValue(to, out known)) known.CopyTo(barMax, 0);
            else barMax[0] = barMax[1] = barMax[2] = -1;
            barShort[0] = barShort[1] = barShort[2] = 0;
            PointsCost = 1;
            cratesLeft.Clear();
        }

        const int ChatZoneBottom = 420;

        bool chatHidden;
        DateTime chatPressed = DateTime.MinValue;

        public bool ChatShows(Frame f)
        {

            if (f.Width > 476 && f.Height > 410 && f.FillRatio(16, 476, 410, 0x335FFF, 30) >= 0.6) return true;
            var lines = Ocr.Read(f, new Rectangle(0, 50, Math.Min(520, f.Width / 2), Math.Min(ChatZoneBottom, f.Height) - 50), 2, Prep.None);

            int edge = f.Width * 27 / 200;
            if (lines.Any(l =>
            {
                string k = Parse.Key(l.Text);
                if (k.Contains(Parse.Key("TO EVERYONE")) || k.Contains(Parse.Key("RIGHT NOW")) || (k == Parse.Key("NOW") && l.Text.Contains("!") && l.CenterX > edge * 85 / 100 && l.CenterX < edge * 120 / 100)) return true;
                return (l.CenterY < 150 && (k.EndsWith("GIOBAI") || k == "FRIENDS")) || k.Contains("TOCHATCIICK") || k.Contains("SAYHITO") || k.Contains("JOINEDTHE")
                       || k.Contains("UNIOCKCHAT") || k.Contains("AGECHECK");
            })) return true;

            int column = f.Width * 27 / 200;
            if (lines.Count(l => l.Box.X < column && GameChatRest.Concat(GameChatKeys).Any(k => Parse.Key(l.Text).Contains(k))) >= 2) return true;
            return lines.Count(l => l.Box.X < 60 && (ChatMessage.IsMatch(l.Text.Trim()) || GameChatKeys.Any(k => Parse.Key(l.Text).StartsWith(k)))) >= 2;
        }

        static readonly string[] GameChatKeys = { Parse.Key("TERRITORY ATTACK"), Parse.Key("TERRITORY PROTECTION") };

        static readonly string[] GameChatRest = { Parse.Key("WAS ATTAC"), Parse.Key("NO GARRISON"), Parse.Key("ATTACKED LATEST"), Parse.Key("INTO THE FAMILY"), Parse.Key("VAULT") };

        static readonly Regex ChatMessage = new Regex(@"^[A-Za-z0-9_.\-]{2,24}\s?[:;]\s+\S");

        internal static Point ChatButton(Frame f)
        {
            int w = Math.Min(160, f.Width), h = Math.Min(80, f.Height);
            var scaled = ScaledChatButton(f);
            if (!scaled.IsEmpty) return scaled;
            Func<int, int, bool> white = (x, y) => { var c = f.Pixel(x, y); return c.R >= 215 && c.G >= 215 && c.B >= 215; };
            var cols = new List<Tuple<int, int, int>>();
            int start = -1, gap = 0;
            for (int x = 4; x < w; x++)
            {
                bool any = false;
                for (int y = 8; y < h && !any; y++) any = white(x, y);
                if (any) { if (start < 0) start = x; gap = 0; }
                else if (start >= 0 && ++gap >= 6) { cols.Add(Tuple.Create(start, x - gap, 0)); start = -1; gap = 0; }
            }
            if (start >= 0) cols.Add(Tuple.Create(start, w - 1, 0));
            var icon = cols.Where(c => c.Item2 - c.Item1 >= 10 && c.Item2 - c.Item1 <= 45 && c.Item1 > 60).LastOrDefault();
            if (icon == null) return new Point(138, 34);
            int top = -1, bottom = -1;
            for (int y = 8; y < h; y++)
                for (int x = icon.Item1; x <= icon.Item2; x++)
                    if (white(x, y)) { if (top < 0) top = y; bottom = y; break; }
            return new Point((icon.Item1 + icon.Item2) / 2, (top + bottom) / 2);
        }

        static Point ScaledChatButton(Frame f)
        {
            int w = Math.Min(340, f.Width), h = Math.Min(100, f.Height);
            Func<int, int, bool> white = (x, y) => { var c = f.Pixel(x, y); return c.R >= 215 && c.G >= 215 && c.B >= 215; };
            int logo = -1, logoEnd = -1, second = -1, start = -1, gap = 0;
            for (int x = 4; x < w && second < 0; x++)
            {
                bool any = false;
                for (int y = 8; y < h && !any; y++) any = white(x, y);
                if (any)
                {
                    if (start < 0) start = x;
                    gap = 0;
                    if (logo >= 0 && x - start >= 8) second = start;
                }
                else if (start >= 0 && ++gap >= 6)
                {
                    if (logo < 0 && x - gap - start >= 14) { logo = start; logoEnd = x - gap; }
                    start = -1; gap = 0;
                }
            }
            if (logo < 0 || second < 0 || logo > 70) return Point.Empty;
            double u = logoEnd - logo, at = (second - logo) / u;
            if (u > 48) return Point.Empty;
            if (at >= 2.65 && at <= 3.2) u = (second - logo) / 2.8;
            double left = at >= 2.65 && at <= 3.2 ? logo + 5 * u : at >= 2.15 && at <= 2.5 ? second : -1;
            if (left < 0) return Point.Empty;
            int cx = (int)(left + u / 2), top = -1, bottom = -1;
            for (int y = 8; y < h; y++)
                for (int x = logo; x <= logoEnd; x++)
                    if (white(x, y)) { if (top < 0) top = y; bottom = y; break; }
            int cy = (top + bottom) / 2;
            for (int x = cx - (int)(u / 2); x <= cx + (int)(u / 2); x++)
                for (int y = cy - (int)(u / 2); y <= cy + (int)(u / 2); y++)
                    if (x > 0 && x < f.Width && y > 0 && y < f.Height && white(x, y)) return new Point(cx, cy);
            return Point.Empty;
        }

        public bool HideChat(Frame f)
        {

            if ((DateTime.UtcNow - chatPressed).TotalSeconds < 5 || !ChatShows(f)) return false;
            chatPressed = DateTime.UtcNow;
            if (!chatHidden) log("Hiding Roblox's chat window: it covers the top of the menu. The speech bubble at the top left brings it back.");
            chatHidden = true;
            var b = ChatButton(f);
            Click(b.X, b.Y, 700);
            Win.Park();
            Wait(400);
            return true;
        }

        static readonly HashSet<string> SafeCloseKeys = Keys("DONE", "OK", "OKAY", "CONTINUE", "CLOSE", "COLLECT", "CLAIM", "NICE", "AWESOME", "GOT IT", "COOL");

        static HashSet<string> Keys(params string[] words)
        {
            var set = new HashSet<string>();
            foreach (var w in words) set.Add(Parse.Key(w));
            return set;
        }

        public bool ClearPopup(Frame f)
        {
            if (CloseEventPopup(f)) return true;
            var lines = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None);
            CheckForPurchasePrompt(lines);
            foreach (var l in lines)
            {
                if (!SafeCloseKeys.Contains(Parse.Key(l.Text))) continue;
                log("Closing a popup with \"" + l.Text + "\"");
                Snapshot("popup closed with " + l.Text, 0, false, false);
                Press(l, 800);
                return true;
            }
            return false;
        }

        static readonly string[] EventTitles = { "JOINEVENT", Parse.Key("Unirse a Evento"), Parse.Key("Unirse al evento"), Parse.Key("Participar do evento"),
                                                 Parse.Key("Entrar no evento"), Parse.Key("Rejoindre l'événement"), Parse.Key("Rejoindre l'evenement"), Parse.Key("Event beitreten") };

        internal static Point EventPopupX(Frame f)
        {
            var area = new Rectangle(f.Width * 25 / 100, f.Height * 15 / 100, f.Width * 50 / 100, f.Height * 70 / 100);
            foreach (int s in new[] { 1, 2 })
            {
                var title = Ocr.Read(f, area, s, Prep.None).FirstOrDefault(l => { string k = Parse.Key(l.Text); return EventTitles.Any(t => View.Distance(k, t) <= 2); });
                if (title == null) continue;
                int h = Math.Max(6, title.Box.Height), right = title.Box.X - h / 2, left = Math.Max(0, title.Box.X - 3 * Math.Max(title.Box.Width, 4 * h));
                int x0 = -1, x1 = -1, y0 = int.MaxValue, y1 = -1;
                for (int x = right; x >= left; x--)
                {
                    bool any = false;
                    for (int y = Math.Max(0, title.CenterY - h); y <= Math.Min(f.Height - 1, title.CenterY + h); y++)
                    {
                        var c = f.Pixel(x, y);
                        if (Math.Min(c.R, Math.Min(c.G, c.B)) < 190) continue;
                        any = true; y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                    }
                    if (any) { if (x1 < 0) x1 = x; x0 = x; }
                    else if (x1 >= 0 && x1 - x > h / 3) break;
                }
                if (x1 < 0 || x1 - x0 > 2 * h) return Point.Empty;
                return new Point((x0 + x1) / 2, (y0 + y1) / 2);
            }
            return Point.Empty;
        }

        public bool CloseEventPopup(Frame f)
        {
            var x = EventPopupX(f);
            if (x.IsEmpty) return false;
            log("Closing Roblox's \"Join Event\" window with its X - it was over the game");
            Snapshot("roblox join event window", 0, true, false);
            Click(x.X, x.Y, 800);
            Win.Park();
            return true;
        }

        internal static OcrLine NotifyPromptCancel(Frame f)
        {
            var area = PopupArea(f);
            string titleKey = Parse.Key("Turn on Notifications"), cancelKey = Parse.Key("Cancel"), yesKey = Parse.Key("Yes");
            foreach (int s in new[] { 1, 2 })
            {
                var lines = Ocr.Read(f, area, s, Prep.None);
                var title = lines.FirstOrDefault(l => View.Distance(Parse.Key(l.Text), titleKey) <= 3);
                if (title == null) continue;
                int h = Math.Max(6, title.Box.Height);
                var cancel = lines.FirstOrDefault(l => Parse.Key(l.Text) == cancelKey && l.CenterY > title.Box.Bottom && l.CenterY < title.CenterY + 12 * h
                                                       && l.CenterX < title.CenterX && l.CenterX > title.CenterX - title.Box.Width);
                if (cancel == null) continue;
                if (lines.Any(l => Parse.Key(l.Text) == yesKey && Math.Abs(l.CenterY - cancel.CenterY) < h && l.CenterX > title.CenterX && l.CenterX < title.CenterX + title.Box.Width))
                    return cancel;
            }
            return null;
        }

        public bool CloseNotifyPrompt(Frame f)
        {
            var cancel = NotifyPromptCancel(f);
            if (cancel == null) return false;
            log("Closing Roblox's \"Turn on Notifications\" window with Cancel - it dimmed the game, so the bars didn't read");
            Snapshot("roblox turn on notifications window", 0, true, false);
            Click(cancel.CenterX, cancel.CenterY, 800);
            Win.Park();
            return true;
        }

        static readonly string[] InviteTitles = { Parse.Key("Invite from"), Parse.Key("Invitacion de"), Parse.Key("Invitación de"), Parse.Key("Invitation de"), Parse.Key("Convite de"), Parse.Key("Einladung von") };

        internal static Point InviteIgnore(Frame f)
        {
            var area = new Rectangle(f.Width / 2, 0, f.Width - f.Width / 2, Math.Max(160, f.Height / 4));
            foreach (int s in new[] { 1, 2, 3 })
            {
                var lines = Ocr.Read(f, area, s, Prep.None);
                var title = lines.FirstOrDefault(l => InviteTitles.Any(t => { string k = Parse.Key(l.Text); return k.Length >= t.Length && View.Distance(k.Substring(0, t.Length), t) <= 2; }));

                if (title == null)
                {
                    var dismiss = lines.FirstOrDefault(l => Parse.Key(l.Text) == Parse.Key("Dismiss") && l.Text != l.Text.ToUpperInvariant());
                    if (dismiss != null && BlueRightOf(f, dismiss, area.Right)) return new Point(dismiss.CenterX, dismiss.CenterY);
                    continue;
                }
                int h = Math.Max(6, title.Box.Height);
                int x0 = int.MaxValue, x1 = -1, y0 = int.MaxValue, y1 = -1;
                for (int y = title.Box.Bottom; y < Math.Min(f.Height, title.CenterY + 12 * h); y++)
                    for (int x = area.Left; x < area.Right; x++)
                    {
                        var c = f.Pixel(x, y);
                        if (c.B < 200 || c.R > 90 || c.G < 70 || c.G > 130) continue;
                        x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                    }
                int w = x1 - x0 + 1;
                if (x1 < 0 || w < 8 * h || y1 - y0 + 1 < 2 * h) return Point.Empty;
                return new Point(x0 - w / 2, (y0 + y1) / 2);
            }
            return Point.Empty;
        }

        static bool BlueRightOf(Frame f, OcrLine line, int right)
        {
            int h = Math.Max(6, line.Box.Height), run = 0, best = 0;
            for (int x = line.Box.Right; x < Math.Min(right, f.Width); x++)
            {
                var c = f.Pixel(x, line.CenterY);
                if (c.B >= 200 && c.R <= 90 && c.G >= 70 && c.G <= 130) best = Math.Max(best, ++run); else run = 0;
            }
            return best >= 6 * h;
        }

        public bool CloseInvite(Frame f)
        {
            var ignore = InviteIgnore(f);
            if (ignore.IsEmpty) return false;
            log("Closing Roblox's invite to another game with Ignore - it was over the game");
            Snapshot("roblox invite window", 0, true, false);
            Click(ignore.X, ignore.Y, 800);
            Win.Park();
            return true;
        }

        internal static Point MenuTipX(Frame f)
        {
            var area = new Rectangle(0, 0, Math.Max(300, f.Width / 3), Math.Max(200, f.Height / 3));
            area.Intersect(new Rectangle(0, 0, f.Width, f.Height));
            foreach (int s in new[] { 1, 2 })
            {
                var lines = Ocr.Read(f, area, s, Prep.None);
                var title = lines.FirstOrDefault(l => Parse.Key(l.Text).EndsWith("ARENOWONE"));
                if (title == null || !lines.Any(l => Parse.Key(l.Text).StartsWith("EVERYTHINGYOUNEED") && l.Box.Y > title.Box.Bottom)) continue;
                int h = Math.Max(8, title.Box.Height);
                var x = lines.FirstOrDefault(l => (l.Text.Trim() == "x" || l.Text.Trim() == "X") && Math.Abs(l.CenterY - title.CenterY) < h
                                                  && l.Box.X > title.Box.Right && l.Box.X < title.Box.Right + 8 * h);
                if (x != null) return new Point(x.CenterX, x.CenterY);

                int y0 = Math.Max(0, title.Box.Y - h / 2), y1 = Math.Min(f.Height - 1, title.Box.Bottom + h / 2), end = -1, last = -1, first = -1;
                for (int px = title.Box.Right + h / 2; px < Math.Min(f.Width, title.Box.Right + 12 * h); px++)
                {
                    var c = f.Pixel(px, title.CenterY - h);
                    if (Math.Min(c.R, Math.Min(c.G, c.B)) < 200) { end = px; break; }
                    bool dark = false;
                    for (int py = y0; py <= y1 && !dark; py++) { var d = f.Pixel(px, py); dark = Math.Max(d.R, Math.Max(d.G, d.B)) < 110; }
                    if (dark) { if (last < px - h / 2) first = px; last = px; }
                }
                if (end > 0 && last > 0 && end - last < 3 * h && last - first < 2 * h) return new Point((first + last) / 2, title.CenterY);
            }
            return Point.Empty;
        }

        public bool CloseMenuTip(Frame f)
        {
            var x = MenuTipX(f);
            if (x.IsEmpty) return false;
            log("Closing Roblox's tip about its menu with its x - it was over the game's menu");
            Click(x.X, x.Y, 600);
            Win.Park();
            return true;
        }

        internal static Rectangle PopupArea(Frame f)
        {
            int top = Math.Min(f.Height * 11 / 100, f.Width * 88 / 1000);
            return new Rectangle(f.Width * 20 / 100, top, f.Width * 61 / 100, f.Height * 11 / 100 + f.Height * 87 / 100 - top);
        }

        internal static Rectangle BigPopupArea(Frame f)
        {
            var a = PopupArea(f);
            int half = Math.Min(f.Width * 46 / 100, f.Height * 585 / 1009);
            if (half <= a.Width / 2) return a;
            return new Rectangle(f.Width / 2 - half, a.Y, 2 * half, a.Height);
        }

        internal static int PopupScale(Frame f) { return View.ScaleFor(16.0 * Math.Min(f.Height / 1009.0, f.Width / 1790.0)); }

        internal static List<OcrLine> JoinUpgrade(List<OcrLine> lines)
        {
            if (!Bridge.On) return lines;
            var all = new List<OcrLine>(lines);
            foreach (var a in lines.Where(l => Parse.Key(l.Text) == "UPGRADE"))
            {
                int h = Math.Max(8, a.Box.Height);
                var b = all.Where(l => l != a && l.Box.X >= a.Box.Right - h / 2 && l.Box.X - a.Box.Right < 3 * h && Math.Abs(l.CenterY - a.CenterY) <= h
                                       && Regex.IsMatch(l.Text, @"^\s*\$\s?[0-9OoIlS]")).OrderBy(l => l.Box.X).FirstOrDefault();
                if (b == null || !all.Contains(a)) continue;
                all.Remove(a); all.Remove(b);
                all.Add(new OcrLine { Text = a.Text.Trim() + " " + b.Text.Trim(), Box = Rectangle.Union(a.Box, b.Box) });
            }
            return all;
        }

        internal static List<OcrLine> JoinWrapped(List<OcrLine> lines, Func<string, bool> first, Func<string, bool> second)
        {
            var all = new List<OcrLine>(lines);
            foreach (var a in lines.Where(l => first(l.Text)))
            {
                int h = Math.Max(8, a.Box.Height);
                var b = all.Where(l => l != a && l.Box.Y >= a.Box.Bottom - h / 3 && l.Box.Y - a.Box.Bottom < h
                                       && l.Box.X < a.Box.Right && l.Box.Right > a.Box.X && second(l.Text))
                           .OrderBy(l => l.Box.Y).FirstOrDefault();
                if (b == null || !all.Contains(a)) continue;
                all.Remove(a); all.Remove(b);
                all.Add(new OcrLine { Text = a.Text.Trim() + " " + b.Text.Trim(), Box = Rectangle.Union(a.Box, b.Box) });
            }
            return all;
        }

        internal void CheckForPurchasePrompt(List<OcrLine> lines, bool shopInSight = false)
        {

            if (DisconnectIn(null, lines) != null) throw new WindowChangedException(Disconnected);
            bool robux = false, buy = false, dialog = false, shopPage = shopInSight, buyButton = false, cancel = false;
            foreach (var l in lines)
            {
                string k = Parse.Key(l.Text);
                if (k.Contains("ROBUX") || l.Text.Contains("R$")) robux = true;
                if (k.StartsWith("BUY") || k.Contains("PURCHASE")) buy = true;
                if (k == "BUY" || k == "BUYNOW") buyButton = true;
                if (k == "CANCEI") cancel = true;
                if (k.Contains("WOUIDYOUIIKE") || k.Contains("WANTTOBUY") || k.Contains("YOURBAIANCE") || k.Contains("BAIANCEAFTER") || k == "BUYITEM"
                    || k.Contains("CONFIRMPURCHASE") || k.Contains("BUYROBUX") || k.Contains("INSUFFICIENTROBUX") || k.Contains("ENOUGHROBUX")) dialog = true;

                if (k.Contains("ROBUXSH") || k.Contains("MENTCASH") || k.Contains("GAMEPASSES") || k.Contains("NEWSTOCKIN")) shopPage = true;

                if (k.Contains("ANIMAISHOP") || k.Contains("ANIMAICRATES") || k.Contains("ANIMAIFOOD")) shopPage = true;
            }
            if (dialog || (!shopPage && (buyButton && cancel || robux && buy)))
            {
                Snapshot("robux purchase window");
                throw new NeedUserException("A Robux purchase window seems to be open. The bot stopped and won't touch it - close it yourself.");
            }
        }

        public void CheckForPurchaseWindow()
        {
            using (var f = Capture()) CheckForPurchasePrompt(Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None));
        }

        public void JobsTop()
        {
            string last = null;
            bool hovered = false;
            for (int batch = 0; batch < 5; batch++)
            {
                ScrollPage(0.54, 90);
                using (var f = Capture())
                {
                    var lines = Ocr.Read(f, JobsArea(f), 2, Prep.None);
                    if (lines.Any(l => GameData.CityIndex(l.Text) == 0)) return;
                    string sig = string.Join(",", lines.Select(l => l.Text + "@" + l.Box.Y));

                    if (sig == last)
                    {
                        if (hovered) return;
                        hovered = true;
                        var p = view != null && view.Problem == null ? view.PagePoint(0.5, 0.54) : new Point(1085, 118 + (int)(891 * 0.54));
                        Win.Hover(p.X, p.Y);
                        Wait(500);
                    }
                    last = sig;
                }
            }
        }

        internal Rectangle JobsArea(Frame f)
        {
            var v = ViewOf(f);
            return v.Problem == null ? v.Page : new Rectangle(300, 205, 1560, 785);
        }

        public List<JobCard> ReadJobCards(Frame f, List<JobInfo> catalog, bool readMastery)
        {
            return CardsFromLines(f, Ocr.Read(f, JobsArea(f), 2, Prep.None), catalog, readMastery);
        }

        static bool IsStats(string t) { return t.Contains("$") || Parse.HasXp(t) || Parse.Has(t, "ITEM"); }

        List<JobCard> CardsFromLines(Frame f, List<OcrLine> lines, List<JobInfo> catalog, bool readMastery)
        {
            var area = JobsArea(f);
            var cards = new List<JobCard>();
            foreach (var l in lines)
            {
                string t = l.Text;
                if (IsStats(t) || Parse.Has(t, "TIER") || Parse.Has(t, "MASTERY") || Parse.Key(t) == "DOJOB" || GameData.CityIndex(t) >= 0
                    || Regex.Matches(t, "[A-Za-z]").Count < 6) continue;
                double u = Math.Max(10, l.Box.Height);

                var stats = lines.FirstOrDefault(s => s != l && IsStats(s.Text) && s.Box.Y > l.Box.Y + 0.8 * u && s.Box.Y < l.Box.Y + 2.2 * u
                                                      && Math.Abs(s.Box.X - l.Box.X) < (Bridge.On ? 7 : 5) * u);

                if (stats == null) continue;
                if (l.Box.Y < area.Top + 0.07 * area.Height) continue;
                if (l.Box.Y + 2.4 * u > area.Bottom) continue;

                var card = new JobCard { Name = t.Trim(), NameBox = l.Box };
                ParseJobStats(StatsRow(lines, stats, l), card);
                if (card.Cost < 0) card.Cost = EnergyChip(f, stats, l);
                card.Info = CardJob(t, card.Cost, card.Xp, catalog);
                var button = lines.Where(b => b.Box.X > l.Box.Right && b.CenterY > l.Box.Y && b.CenterY < l.Box.Y + 2.6 * u
                                              && (Parse.Key(b.Text) == "DOJOB" || Parse.Has(b.Text, "LEVEL") || Parse.Has(b.Text, "LOCKED") || Parse.Has(b.Text, "PRESTIGE")))
                                  .OrderBy(b => b.Box.X).LastOrDefault();

                var half = button != null ? null : lines.FirstOrDefault(b => b.CenterX > area.Left + area.Width * 7 / 10 && b.CenterY > l.Box.Y && b.CenterY < l.Box.Y + 2.8 * u
                                                                           && Parse.Key(b.Text).Length <= 5 && Parse.Key(b.Text).EndsWith(Parse.Key("JOB")));
                if (half != null)
                {
                    card.ButtonText = "DO JOB";
                    card.ButtonAt = new Point(half.CenterX, half.CenterY);
                    card.StateAt = new Point(half.CenterX, half.Box.Bottom + Math.Max(4, half.Box.Height * 6 / 10));
                }
                else if (button != null)
                {
                    card.ButtonText = button.Text;
                    card.ButtonAt = new Point(button.CenterX, button.CenterY);

                    card.StateAt = new Point(button.Box.X - (Bridge.On ? 2 * button.Box.Height : Math.Max(4, button.Box.Height / 2)), button.CenterY);
                }
                else
                {

                    card.ButtonAt = new Point(area.Right - (int)(area.Width * 0.16), stats.CenterY - (int)(0.2 * u));
                    card.StateAt = new Point(card.ButtonAt.X - (int)(3 * u), card.ButtonAt.Y);

                    if (!GoldIsh(f, card.StateAt.X, card.StateAt.Y) && GoldIsh(f, card.ButtonAt.X, card.ButtonAt.Y - (int)u) && GoldIsh(f, card.ButtonAt.X, card.ButtonAt.Y + (int)u))
                        card.StateAt = new Point(card.ButtonAt.X, card.ButtonAt.Y + (int)u);
                }
                card.Button = Parse.Has(card.ButtonText, "LEVEL") || Parse.Has(card.ButtonText, "LOCKED") || Parse.Has(card.ButtonText, "PRESTIGE") ? ButtonState.Locked
                            : GoldIsh(f, card.StateAt.X, card.StateAt.Y) ? ButtonState.Ready
                            : IsDim(f, card.StateAt.X, card.StateAt.Y) ? ButtonState.Dim : ButtonState.Locked;
                var label = lines.FirstOrDefault(m => Parse.Has(m.Text, "MASTERY") && m.Box.Y > stats.Box.Y && m.Box.Y < l.Box.Y + 3.8 * u);
                card.MasteryBar = MasteryBarOf(f, card, label, stats, u);
                if (readMastery) card.Mastery = ReadMasteryText(f, card);
                cards.Add(card);
            }
            if (ReadTrace.On)
                foreach (var c in cards)
                    ReadTrace.Result(f, c.NameBox, c.Name + (c.Cost >= 0 ? "  " + c.Cost + " energy" : "") + (c.Button == ButtonState.Ready ? "" : c.Button == ButtonState.Dim ? "  short" : "  locked"));
            return cards;
        }

        static Rectangle MasteryBarOf(Frame f, JobCard c, OcrLine label, OcrLine stats, double u)
        {
            var found = BarByPixels(f, c.NameBox.X, stats.Box.Bottom, u, c.ButtonAt.X > 0 ? c.ButtonAt.X : f.Width);
            if (!found.IsEmpty) return found;
            int left = c.NameBox.X, top = c.NameBox.Y + (int)(2.45 * u), height = (int)Math.Max(8, 0.9 * u);
            if (label != null)
                return new Rectangle(left, label.CenterY - height / 2, Math.Max(10, 2 * (label.CenterX - left)), height);
            int right = c.ButtonAt.X > 0 ? left + (int)(0.55 * (c.ButtonAt.X + 3 * u - left)) : left + (int)(20 * u);
            c.BarGuessed = true;
            return new Rectangle(left, top, right - left, height);
        }

        static Rectangle BarByPixels(Frame f, int left, int fromY, double u, int maxRight)
        {
            int x = left + 6, runTop = -1;
            int minH = (int)Math.Max(6, 0.4 * u), maxH = (int)(2 * u), end = Math.Min(f.Height - 1, fromY + (int)(3 * u));
            for (int y = Math.Max(0, fromY); y <= end; y++)
            {
                bool bar = y < end && IsBarPixel(f.Pixel(x, y));
                if (bar) { if (runTop < 0) runTop = y; continue; }
                if (runTop < 0) continue;
                int h = y - runTop;
                if (h >= minH && h <= maxH)
                {
                    int row = runTop + 1, l = x, r = x, miss = 0;
                    while (l > 1 && IsBarPixel(f.Pixel(l - 1, row))) l--;
                    for (int xx = x; xx < f.Width - 1 && miss < 4; xx++)
                        if (IsBarPixel(f.Pixel(xx, row))) { r = xx; miss = 0; } else miss++;
                    if (r - l >= 10 * u && Math.Abs(l - left) <= u && r < maxRight) return new Rectangle(l, runTop, r - l + 1, h);
                }
                runTop = -1;
            }
            return Rectangle.Empty;
        }

        static bool IsBarPixel(Color c)
        {
            int max = Math.Max(c.R, Math.Max(c.G, c.B));
            return (c.R >= 150 && c.R - c.B >= 100) || max <= 18 || CurseGreen(c);
        }

        public static string ReadMasteryText(Frame f, JobCard c)
        {
            var bar = c.MasteryBar;
            bar.Inflate(0, 3);
            string first = null;
            foreach (var p in new[] { Prep.None, Prep.GreyText })
                foreach (int scale in p == Prep.None ? new[] { 4 } : new[] { 4, 3 })
                {
                    string t = Ocr.ReadText(f, bar, scale, p);
                    if (first == null) first = t;
                    if (IsMasteryLabel(t)) return t;
                }
            return first;
        }

        internal static bool IsMasteryLabel(string t)
        {
            if (string.IsNullOrEmpty(t)) return false;
            int a, b;
            if (MasteryCount(t, out a, out b) && (b == 25 || b == 50 || b == 100) && a <= b) return true;

            return GoldWord(t) && !Regex.IsMatch(Regex.Replace(t, @"\+?\s*[0-9]+\s*%", ""), "[0-9]");
        }

        internal static bool MasteryCount(string t, out int a, out int b)
        {
            a = b = 0;
            if (string.IsNullOrEmpty(t)) return false;
            const string D = "[0-9OoIlSB]";
            var m = Regex.Match(t, @"(?<![0-9])(" + D + @"{1,3})(?:[.,]" + D + @")?\s*[/|]\s*(" + D + @"{1,3})(?![0-9])");
            if (!m.Success) m = Regex.Match(t, @"(?<![0-9.,])([0-9]{1,3})(?:[.,][0-9])?\s+(25|50|100)\s+t[o0]\b", RegexOptions.IgnoreCase);

            if (!m.Success) m = Regex.Match(t, @"(?<![0-9.,])([0-9]{1,3})(?:[.,][0-9]?)?\s+(25|50|100)\s*(?:t[o0]?\b\s*)?(?:Bronze|Si[lI1]ver|G[o0][lI1]d)\b", RegexOptions.IgnoreCase);

            if (!m.Success) m = Regex.Match(t, @"(?<![0-9.,])([0-9]{1,3})[.,][0-9][1lI|](25|50|100)(?![0-9])");
            if (m.Success && int.TryParse(Parse.Digits(m.Groups[1].Value), out a) && int.TryParse(Parse.Digits(m.Groups[2].Value), out b)) return true;
            return Parse.Fraction(t, out a, out b);
        }

        internal static bool GoldWord(string t) { return Regex.IsMatch(Parse.Key(t), "[GC6]OID"); }

        internal static int MedalGoal(string t)
        {
            const string Medal = @"(Br[o0]nze|Si[lI1t]ver|[GC6][o0][lI1]d)\b";
            var m = Regex.Match(t ?? "", @"(?:t[o0]|\bt)\s*" + Medal, RegexOptions.IgnoreCase);

            if (!m.Success) m = Regex.Match(t ?? "", @"\bMast[a-z]*\b.*?\b" + Medal, RegexOptions.IgnoreCase);
            if (!m.Success) return 0;
            char c = char.ToUpperInvariant(m.Groups[1].Value[0]);
            return c == 'B' ? 25 : c == 'S' ? 50 : 100;
        }

        static string StatsRow(List<OcrLine> lines, OcrLine stats, OcrLine name)
        {
            if (!Bridge.On) return stats.Text;
            double u = Math.Max(10, name.Box.Height);
            return string.Join(" ", lines.Where(s => Math.Abs(s.CenterY - stats.CenterY) < 0.7 * u && s.Box.X > name.Box.X - 3 * u && s.Box.Right < stats.Box.Right + 20 * u)
                                         .OrderBy(s => s.Box.X).Select(s => s.Text));
        }

        static int EnergyChip(Frame f, OcrLine stats, OcrLine name)
        {

            var row = stats;
            int h = Math.Max(10, row.Box.Height);
            int dollar = row.Text.IndexOf('$');
            int right = dollar >= 0 ? row.Box.X + dollar * row.Box.Width / Math.Max(1, row.Text.Length) - 2 : row.Box.X - 2;
            var spot = Rectangle.FromLTRB(name.Box.X, row.Box.Y - 2, right, row.Box.Bottom + 2);
            if (spot.Width < h) return -1;
            foreach (var p in new[] { Prep.None, Prep.Contrast })
            {
                var m = Regex.Match(Ocr.ReadText(f, spot, 4, p), @"([0-9]{1,3})\s*$");
                int v;
                if (m.Success && int.TryParse(m.Groups[1].Value, out v) && v > 0 && v < 1000) return v;
            }
            return -1;
        }

        static void ParseJobStats(string s, JobCard c)
        {
            int dollar = s.IndexOf('$');
            int v;
            if (dollar > 0)
            {
                string d = Parse.Digits(s.Substring(0, dollar));
                if (d.Length >= 2 && d[0] == '0') d = d.Substring(1);
                if (int.TryParse(d, out v) && v > 0 && v < 1000) c.Cost = v;
            }

            if (c.Cost < 0)
            {
                var e = Regex.Match(s, @"^[^0-9A-Za-z$]*([0-9]{1,4})\s+(?:[A-Za-z]{1,2}\s+)?[$S5]?[0-9IlOo.,]*[0-9]\s?[KMBT]\b");
                string d = e.Success ? e.Groups[1].Value : "";
                if (d.Length >= 2 && d[0] == '0') d = d.Substring(1);
                if (int.TryParse(d, out v) && v > 0 && v < 1000) c.Cost = v;
            }
            var m = Regex.Match(s, @"([0-9OoIl,]+)\s*[xX][pP]");
            if (m.Success && int.TryParse(Parse.Digits(m.Groups[1].Value), out v)) c.Xp = v;
        }

        public static JobInfo MatchJob(string text, List<JobInfo> catalog) { return MatchJob(text, -1, -1, catalog); }

        internal static JobInfo CardJob(string name, int cost, int xp, List<JobInfo> catalog)
        {
            var j = MatchJob(name, cost, -1, catalog);
            if (j != null || cost <= 0 || xp <= 0) return j;

            var same = catalog.Where(x => x.Cost == cost && x.Xp == xp).ToList();
            return same.Count == 1 ? same[0] : null;
        }

        public static JobInfo MatchJob(string text, int cost, int cityAtLeast, List<JobInfo> catalog)
        {
            string k = Parse.Key(text);
            if (k.Length < 6) return null;
            var near = catalog.Where(j => cityAtLeast < 0 || GameData.CityIndex(j.City) >= cityAtLeast)
                              .Select(j => new { J = j, D = Levenshtein(k, Parse.Key(j.Name)) })
                              .Where(x => x.D <= Math.Max(2, x.J.Name.Length / 7)).OrderBy(x => x.D).ToList();

            var fits = near.FirstOrDefault(x => x.D == 0 && !CostOff(cost, x.J.Cost));
            if (fits != null) return fits.J;
            foreach (var x in near)
                if (x.D == 0 || !CostOff(cost, x.J.Cost)) return x.J;
            return null;
        }

        internal static bool CostOff(int read, int known) { return read > 0 && known > 0 && Math.Abs(read - known) * 10 > known * 3; }

        static int Levenshtein(string a, string b) { return View.Distance(a, b); }

        public static void ApplyMastery(JobInfo j, string text, Frame f = null, JobCard card = null)
        {
            if (j == null) return;
            if (string.IsNullOrEmpty(text)) { CountFromBar(j, f, card); return; }
            string u = text.ToUpperInvariant();
            int a, b;
            bool count = MasteryCount(text, out a, out b);
            if (count && b == 10 && a > 10 && a < 100) b = 100;

            if (!(count && (b == 25 || b == 50 || b == 100) && a <= b) && f != null && card != null && !card.BarGuessed)
            {
                int goal = MedalGoal(text);
                int fromBar = goal > 0 ? MasteryFromBar(f, card.MasteryBar, goal) : -1;

                if (fromBar >= goal) fromBar = goal - 1;
                if (fromBar > 0) { count = true; a = fromBar; b = goal; }
            }
            if (count && (b == 25 || b == 50 || b == 100) && a <= b)
            {
                int rank = b == 25 ? 0 : b == 50 ? 1 : 2;
                if (f != null && card != null && !card.BarGuessed)
                {
                    int fromBar = MasteryFromBar(f, card.MasteryBar, b);

                    if (a < b && fromBar >= b) fromBar = b - 1;

                    if (fromBar > 0 && Math.Abs(fromBar - a) > 2) a = fromBar;
                }

                if (j.MasteryRank >= 3 && !(b == 100 && a >= 100) && (f == null || card == null || card.BarGuessed || MasteryFromBar(f, card.MasteryBar, 100) >= 97)) return;
                if (b == 100 && a >= 100) { j.MasteryRank = 3; j.MasteryCur = j.MasteryGoal = -1; return; }

                if (rank == j.MasteryRank && b == j.MasteryGoal && a < j.MasteryCur) a = j.MasteryCur;
                j.MasteryRank = rank; j.MasteryCur = a; j.MasteryGoal = b;
                return;
            }

            if (GoldWord(text) && !u.Contains("SILVER") && !u.Contains("BRONZE") && MedalGoal(text) == 0
                && (f == null || card == null || (card.BarGuessed ? Regex.IsMatch(Parse.Key(text), "[GC6]OIDMASTERY") : MasteryFromBar(f, card.MasteryBar, 100) >= 97)))
            { j.MasteryRank = 3; j.MasteryCur = j.MasteryGoal = -1; return; }
            CountFromBar(j, f, card);
        }

        static void CountFromBar(JobInfo j, Frame f, JobCard card)
        {
            if (f == null || card == null || card.BarGuessed || j.MasteryRank < 0 || j.MasteryRank >= 3 || j.MasteryGoal <= 0) return;
            int fromBar = MasteryFromBar(f, card.MasteryBar, j.MasteryGoal);
            if (fromBar > j.MasteryCur && fromBar < j.MasteryGoal) j.MasteryCur = fromBar;
        }

        internal static string MasteryWording(string label)
        {
            return string.Join(" ", Regex.Matches(label ?? "", "[A-Za-z]{3,}").Cast<Match>().Select(m => m.Value.ToUpperInvariant()));
        }

        static int MasteryFromBar(Frame f, Rectangle bar, int goal)
        {
            if (bar.Width < 20) return -1;
            double best = 0;
            foreach (int y in new[] { bar.Top + 1, bar.Bottom - 2 })
            {
                int hit = 0, n = 0;
                for (int x = bar.Left + 3; x <= bar.Right - 3; x += 3)
                {
                    var c = f.Pixel(x, y);
                    n++;
                    if (c.R >= 100 && c.R - c.B >= 60) hit++;
                }
                if (n > 0) best = Math.Max(best, (double)hit / n);
            }
            return (int)Math.Round(best * goal);
        }

        public List<CityHeader> ReadCityHeaders(Frame f, List<OcrLine> lines = null)
        {

            Func<Frame, int, int, bool> gold = (g, px, py) =>
            {
                if (GoldIsh(g, px, py)) return true;
                var c = g.Pixel(px, py);
                return c.R >= 170 && c.G >= 130 && c.B <= 135 && c.R - c.B >= 60 && c.R - c.G <= 70;
            };
            var area = JobsArea(f);
            var result = new List<CityHeader>();
            foreach (var l in lines ?? Ocr.Read(f, area, 2, Prep.None))
            {
                int ci = GameData.CityIndex(l.Text);
                if (ci < 0) continue;

                string k = Parse.Key(l.Text);
                int cut = k.IndexOf("IEVEI");
                if (cut > 0) k = k.Substring(0, cut);
                if (k.Length > Parse.Key(GameData.Cities[ci]).Length + 3) continue;
                int y = l.CenterY, bestStart = -1, bestLen = 0, runStart = -1;
                for (int x = area.Right - 2; x > l.Box.Right + 40; x--)
                {
                    if (gold(f, x, y)) { if (runStart < 0) runStart = x; }
                    else if (runStart >= 0)
                    {
                        int len = runStart - x;
                        if (len > bestLen) { bestLen = len; bestStart = runStart; }
                        runStart = -1;
                    }
                }
                if (bestLen < 6) continue;
                int cx = bestStart - bestLen / 2;

                int tall = 0;
                for (int dx = -1; dx <= 1; dx++)
                {
                    int up = 0, down = 0;
                    while (up < 3 * bestLen && gold(f, cx + dx, y - up - 1)) up++;
                    while (down < 3 * bestLen && gold(f, cx + dx, y + down + 1)) down++;
                    tall = Math.Max(tall, up + down + 1);
                }
                bool plus = tall >= Math.Max(6, bestLen * 0.6);
                result.Add(new CityHeader { Index = ci, Y = l.Box.Y, Collapsed = plus, ButtonAt = new Point(cx, y) });
            }
            return result;
        }

        public bool ExpandCity(int cityIndex) { return ExpandCities(new[] { cityIndex }).Contains(cityIndex); }

        public HashSet<int> ExpandCities(IEnumerable<int> cities) { return SetCities(cities, new int[0]); }

        public HashSet<int> SetCities(IEnumerable<int> open, IEnumerable<int> fold)
        {
            var close = new HashSet<int>(fold);
            var want = new HashSet<int>(open.Where(c => !close.Contains(c)));
            var seen = WalkCities(want, close, false);

            var left = want.Where(c => !seen.Contains(c)).ToList();
            if (left.Count == 0 || DateTime.UtcNow < citiesCloser) return seen;
            citiesCloser = DateTime.UtcNow.AddHours(1);
            seen.UnionWith(WalkCities(new HashSet<int>(left), new HashSet<int>(), true));
            return seen;
        }

        DateTime citiesCloser = DateTime.MinValue;

        HashSet<int> WalkCities(HashSet<int> want, HashSet<int> close, bool closer)
        {
            var seen = new HashSet<int>();
            if (want.Count + close.Count == 0) return seen;
            int lastWanted = want.Concat(close).Max();
            JobsTop();
            MeasureNotch(new List<JobInfo>());
            string lastSeen = null;
            int notches = closer ? Math.Max(1, ListNotches(6) / 2) : ListNotches(6), clicks = 0;
            for (int page = 0, pages = 150 / notches + 1; page < pages; page++)
            {
                List<CityHeader> heads;
                Rectangle area;
                string sig;
                using (var f = Capture())
                {
                    area = JobsArea(f);
                    var lines = Ocr.Read(f, area, 2, Prep.None);
                    heads = ReadCityHeaders(f, lines);
                    if (closer && !heads.Any(h => want.Contains(h.Index) && !seen.Contains(h.Index))) heads.AddRange(ReadCityHeaders(f, Ocr.Read(f, area, 3, Prep.Contrast)));
                    sig = string.Join(",", lines.Select(x => x.Text + "@" + x.Box.Y));
                }
                bool clicked = false;
                foreach (var h in heads.OrderBy(x => x.Y))
                {
                    bool shut = close.Contains(h.Index);
                    if (!(want.Contains(h.Index) || shut) || seen.Contains(h.Index) || h.ButtonAt.Y > area.Bottom - 20) continue;
                    seen.Add(h.Index);

                    if (h.Collapsed == shut) continue;
                    log((shut ? "Folding " : "Opening ") + GameData.Cities[h.Index] + " in the Jobs list" + (shut ? " (every job there is Gold)" : ""));
                    Click(h.ButtonAt.X, h.ButtonAt.Y, 900);
                    jobScroll.Clear();
                    clicked = true;
                    break;
                }
                if (seen.Contains(lastWanted)) break;
                if (clicked && ++clicks <= want.Count + close.Count) { lastSeen = null; page--; continue; }
                if (page > 0 && sig == lastSeen) break;
                lastSeen = sig;
                ScrollPage(0.54, -notches);
            }
            return seen;
        }

        public readonly List<string> JobsSeen = new List<string>();

        public JobCard FindJob(JobInfo job, List<JobInfo> catalog)
        {

            using (var f = Capture())
            {
                var area = JobsArea(f);
                foreach (var c in ReadJobCards(f, catalog, false))
                    if (c.Info == job && c.NameY >= area.Top && c.NameY <= area.Top + 0.6 * area.Height) return c;
            }
            int remembered;
            if (jobScroll.TryGetValue(job.Name, out remembered))
            {
                JobsTop();
                if (remembered > 0) ScrollPage(0.54, -remembered);
                using (var f = Capture())
                    foreach (var c in ReadJobCards(f, catalog, false))
                        if (c.Info == job) return c;
            }
            JobsTop();
            MeasureNotch(catalog);
            int pos = 0, lowAt = -1;
            string lastSig = null;
            JobCard low = null;
            JobsSeen.Clear();
            JobCitiesSeen.Clear();
            for (int page = 0; page < 60; page++)
            {
                List<JobCard> cards;
                Rectangle area;
                using (var f = Capture()) { cards = ReadJobCards(f, catalog, false); area = JobsArea(f); }
                foreach (var c in cards)
                {
                    if (!JobsSeen.Contains(c.Name)) JobsSeen.Add(c.Name);
                    if (c.Info != null) JobCitiesSeen.Add(GameData.CityIndex(c.Info.City));
                }
                low = null;
                foreach (var c in cards)
                {
                    if (c.Info != job) continue;
                    if (c.NameY > area.Top + 0.6 * area.Height) { low = c; lowAt = pos; break; }
                    jobScroll[job.Name] = pos;
                    return c;
                }
                string sig = string.Join(",", cards.Select(x => x.Name));
                if (page > 0 && sig == lastSig) break;
                lastSig = sig;
                int step = low != null ? 2 : ListNotches(4);
                ScrollPage(0.54, -step);
                pos += step;
            }
            if (low != null) { jobScroll[job.Name] = pos; return low; }

            for (int more = 0; lowAt >= 0 && more <= 2; more++)
            {
                if (more == 0) { JobsTop(); if (lowAt > 0) ScrollPage(0.54, -lowAt); }
                else ScrollPage(0.54, -1);
                using (var f = Capture())
                    foreach (var c in ReadJobCards(f, catalog, false))
                        if (c.Info == job) { jobScroll[job.Name] = lowAt + more; return c; }
            }
            return null;
        }

        internal readonly HashSet<int> JobCitiesSeen = new HashSet<int>();

        internal bool FlipCity(int city)
        {
            JobsTop();
            MeasureNotch(new List<JobInfo>());
            int notches = ListNotches(6);
            string lastSeen = null;
            for (int page = 0, pages = 150 / notches + 1; page < pages; page++)
            {
                using (var f = Capture())
                {
                    var area = JobsArea(f);
                    var lines = Ocr.Read(f, area, 2, Prep.None);
                    var h = ReadCityHeaders(f, lines).FirstOrDefault(x => x.Index == city && x.ButtonAt.Y <= area.Bottom - 20);
                    if (h != null)
                    {
                        log("Opening " + GameData.Cities[city] + " in the Jobs list (its button read as open, but none of its jobs showed)");
                        Snapshot("job city read as open", 24 * 60);
                        Click(h.ButtonAt.X, h.ButtonAt.Y, 900);
                        jobScroll.Clear();
                        return true;
                    }
                    string sig = string.Join(",", lines.Select(x => x.Text + "@" + x.Box.Y));
                    if (page > 0 && sig == lastSeen) return false;
                    lastSeen = sig;
                }
                ScrollPage(0.54, -notches);
            }
            return false;
        }

        public int DoJob(JobCard card, int maxTimes, List<JobInfo> catalog = null)
        {
            int done = 0;
            bool nudged = false;
            var nameArea = card.NameBox;
            nameArea.Inflate(card.NameBox.Height, card.NameBox.Height / 3);
            for (int i = 0; i < maxTimes; i++)
            {
                bool ready = false, moved = false;
                for (int look = 0; look < 8 && !ready && !moved; look++)
                {
                    using (var f = Capture())
                    {
                        if (GoldIsh(f, card.StateAt.X, card.StateAt.Y))
                        {
                            var name = Ocr.ReadText(f, nameArea, 2, Prep.None);
                            if (card.Info != null && MatchJob(name, new List<JobInfo> { card.Info }) == null) moved = true;
                            else ready = true;
                        }
                        else if (look >= 2 && IsDim(f, card.StateAt.X, card.StateAt.Y)) break;
                    }
                    if (!ready && !moved) Wait(250);
                }
                if (moved && !nudged && catalog != null && card.Info != null)
                {

                    nudged = true;
                    ScrollPage(0.54, 1);
                    Wait(300);
                    JobCard again;
                    using (var f = Capture()) again = ReadJobCards(f, catalog, false).FirstOrDefault(c => c.Info == card.Info);
                    if (again != null)
                    {
                        card = again;
                        nameArea = card.NameBox;
                        nameArea.Inflate(card.NameBox.Height, card.NameBox.Height / 3);
                        jobScroll.Remove(card.Info.Name);
                        i--;
                        continue;
                    }
                }
                if (moved) { log("The job list moved - looking again next time"); NoteFailure("the job list moved under the job"); break; }
                if (!ready) break;
                Press(card.ButtonText, card.ButtonAt.X, card.ButtonAt.Y, 450);
                done++;
            }
            return done;
        }

        public int LearnJobs(List<JobInfo> catalog, int level, bool openNewCities, ICollection<int> fold = null, int prestige = 0)
        {
            if (level > 0)

                SetCities(Enumerable.Range(0, GameData.Cities.Length).Where(ci => GameData.CityLevels[ci] <= level
                    && (ci != GameData.PrestigeCity || prestige >= 1)
                    && (openNewCities || catalog.Any(j => GameData.CityIndex(j.City) == ci))), fold ?? new int[0]);
            JobsTop();
            MeasureNotch(catalog);
            var walk = WalkJobsList(catalog, ListNotches(6), level: level, look: () =>
            {
                var frame = Capture();
                try
                {
                    var area = JobsArea(frame);
                    var lines = Ocr.Read(frame, area, 2, Prep.None);
                    return new JobsListLook { Frame = frame, Area = area, Lines = lines, Cards = CardsFromLines(frame, lines, catalog, true) };
                }
                catch { frame.Dispose(); throw; }
            }, roll: notches => ScrollPage(0.54, notches));
            jobScroll.Clear();
            CountUnseen(catalog, walk);
            return walk.Seen.Count;
        }

        internal sealed class JobsListLook { public Rectangle Area; public List<OcrLine> Lines; public List<JobCard> Cards; public Frame Frame; }

        internal sealed class JobsWalk
        {
            public string City = GameData.Cities[0];
            public int Tier = 1, TierLevel = 1;
            public bool ReachedEnd;
            public readonly HashSet<JobInfo> Seen = new HashSet<JobInfo>();
        }

        internal JobsWalk WalkJobsList(List<JobInfo> catalog, int step, Func<JobsListLook> look, Action<int> roll, int level = 0)
        {
            var walk = new JobsWalk();
            JobsListLook last = null;
            Dictionary<string, int> lastAt = null;
            int rolled = 0;
            double notch = 0;
            bool saidStep = false;
            for (int page = 0; page < 80; page++)
            {
                var p = look();
                try
                {

                    if (last != null && SameLook(p, last)) { walk.ReachedEnd = true; break; }
                    var at = Anchors(p);
                    if (last != null)
                    {
                        double strip = Strip(last, p);
                        int? moved = Moved(lastAt, at);
                        if (moved.HasValue && moved.Value > 0 && rolled > 0) notch = Math.Max(notch, (double)moved.Value / rolled);
                        bool gap = moved.HasValue ? moved.Value > strip : notch <= 0 || rolled * notch > strip;
                        if (gap && rolled > 1)
                        {
                            int back = rolled / 2;
                            roll(back);
                            rolled -= back;
                            continue;
                        }
                        if (notch > 0 && step * notch > strip)
                        {
                            step = Math.Max(1, (int)(strip / notch));
                            if (!saidStep) { saidStep = true; log("Jobs list: a roll moves it further than a look shows - read again higher up where it went past cards, and rolling it by less for the rest of this read"); }
                        }
                    }
                    TakeJobsPage(walk, p.Lines, p.Cards, catalog, p.Frame);
                    if (level > 0 && LockedFromHere(p.Cards, catalog, level)) break;
                    last = p;
                    lastAt = at;
                }
                finally { if (p.Frame != null) p.Frame.Dispose(); }
                roll(-step);
                rolled = step;
            }
            return walk;
        }

        internal static bool LockedFromHere(List<JobCard> cards, List<JobInfo> catalog, int level)
        {
            foreach (var c in cards)
            {
                var m = Regex.Match(c.ButtonText ?? "", @"LEVEL\s*([0-9OIl]+)", RegexOptions.IgnoreCase);
                int need;
                if (c.Info == null || !m.Success || !int.TryParse(Parse.Digits(m.Groups[1].Value), out need) || need <= level) continue;

                if (c.Info.Order < 100000 && catalog.Any(j => j.City == c.Info.City && j.Order > c.Info.Order && j.Order < 100000)) return true;
            }
            return false;
        }

        static double Strip(JobsListLook a, JobsListLook b)
        {
            double u = Math.Max(10, a.Cards.Concat(b.Cards).Select(c => c.NameBox.Height).DefaultIfEmpty(22).Max());
            return 0.93 * b.Area.Height - 2.4 * u - 4;
        }

        static int? Moved(Dictionary<string, int> from, Dictionary<string, int> to)
        {
            var d = from.Where(x => to.ContainsKey(x.Key)).Select(x => x.Value - to[x.Key]).OrderBy(v => v).ToList();
            return d.Count == 0 ? (int?)null : d[d.Count / 2];
        }

        static Dictionary<string, int> Anchors(JobsListLook k)
        {
            var at = new Dictionary<string, int>();
            var twice = new HashSet<string>();
            foreach (var x in k.Cards.Select(c => new KeyValuePair<string, int>("job " + (c.Info != null ? c.Info.Name : c.Name), c.NameY))
                                .Concat(Headings(k).Select(l => new KeyValuePair<string, int>("heading " + l.Text, l.Box.Y))))
            {
                if (at.ContainsKey(x.Key)) twice.Add(x.Key);
                else at[x.Key] = x.Value;
            }
            foreach (var x in twice) at.Remove(x);
            return at;
        }

        static bool SameLook(JobsListLook a, JobsListLook b)
        {
            if (a == null || b == null) return false;
            Func<JobsListLook, List<KeyValuePair<string, int>>> marks = k => k.Cards.Select(c => new KeyValuePair<string, int>(c.Name, c.NameY))
                .Concat(Headings(k).Select(l => new KeyValuePair<string, int>(l.Text, l.Box.Y))).ToList();
            List<KeyValuePair<string, int>> x = marks(a), y = marks(b);
            if (x.Count != y.Count) return false;
            for (int i = 0; i < x.Count; i++)
                if (x[i].Key != y[i].Key || Math.Abs(x[i].Value - y[i].Value) > 3) return false;
            return true;
        }

        static List<OcrLine> Headings(JobsListLook k)
        {
            return k.Lines.Where(l => GameData.CityIndex(l.Text) >= 0 || Parse.Has(l.Text, "TIER")).OrderBy(l => l.Box.Y).ToList();
        }

        internal void TakeJobsPage(JobsWalk w, List<OcrLine> lines, List<JobCard> cards, List<JobInfo> catalog, Frame frame)
        {
            var events = new List<KeyValuePair<int, object>>();
            foreach (var l in lines)
                if (GameData.CityIndex(l.Text) >= 0 || Parse.Has(l.Text, "TIER")) events.Add(new KeyValuePair<int, object>(l.Box.Y, l));
            foreach (var c in cards) events.Add(new KeyValuePair<int, object>(c.NameY, c));

            var first = lines.Where(l => GameData.CityIndex(l.Text) >= 0).OrderBy(l => l.Box.Y).FirstOrDefault();
            int firstCity = first != null ? GameData.CityIndex(first.Text) : -1;
            int keepAbove = first != null && firstCity <= GameData.CityIndex(w.City) ? first.Box.Y : int.MinValue;
            foreach (var e in events.OrderBy(x => x.Key))
            {
                var l = e.Value as OcrLine;
                if (l != null)
                {
                    int ci = GameData.CityIndex(l.Text);
                    if (ci >= 0) { w.City = GameData.Cities[ci]; continue; }
                    var tm = Regex.Match(l.Text, @"TIER\s*([0-9IlO]+).*?LEVEL\s*([0-9IlOS]+)", RegexOptions.IgnoreCase);
                    int t, tl;
                    if (tm.Success && int.TryParse(Parse.Digits(tm.Groups[1].Value), out t) && int.TryParse(Parse.Digits(tm.Groups[2].Value), out tl))
                    {
                        w.Tier = t;
                        w.TierLevel = tl >= 200 ? tl / 10 : tl;
                    }
                    continue;
                }
                var c = (JobCard)e.Value;
                bool above = c.NameY < keepAbove;
                if (above && c.Info != null && GameData.CityIndex(c.Info.City) >= firstCity) c.Info = null;
                if (c.Info != null && !above)
                {

                    int here = GameData.CityIndex(w.City), its = GameData.CityIndex(c.Info.City);
                    if (its < here) c.Info = MatchJob(c.Name, c.Cost, here, catalog);
                    else if (its > here) w.City = GameData.Cities[its];
                }

                if (c.Info == null) continue;

                if (c.Cost > 0) { c.Info.Cost = c.Cost; c.Info.CostSeen = true; }
                if (c.Xp > 0 && (c.Info.Xp <= 0 || Math.Abs(c.Xp - c.Info.Xp) * 10 <= c.Info.Xp * 3)) c.Info.Xp = c.Xp;
                ApplyMastery(c.Info, c.Mastery, frame, c);
                w.Seen.Add(c.Info);
            }
        }

        internal static void CountUnseen(List<JobInfo> catalog, JobsWalk walk)
        {
            var seen = walk.Seen;
            if (seen.Count == 0) return;
            int last = seen.Max(j => GameData.CityIndex(j.City));
            foreach (var j in catalog)
            {
                int c = GameData.CityIndex(j.City);
                if (seen.Contains(j)) j.Unseen = 0;
                else if (seen.Any(x => GameData.CityIndex(x.City) == c) && (c < last || walk.ReachedEnd)) j.Unseen++;
            }
        }

        public Rectangle PageArea(Frame f)
        {
            var v = ViewOf(f);
            return v.Problem == null ? v.Page : new Rectangle(260, 118, f.Width - 260, f.Height - 118);
        }

        int PageScale(Frame f)
        {
            var v = ViewOf(f);
            return v.Problem == null ? View.ScaleFor(14 * v.HeaderScale) : 2;
        }

        public int ReadFavors(Frame f, int zoom = 0)
        {
            var p = PageArea(f);
            var top = new Rectangle(p.Left + p.Width / 2, p.Top, p.Width / 2, Math.Max(40, p.Height / 5));
            int scale = PageScale(f) + zoom;
            string text;
            var line = FavorsLine(Ocr.Read(f, top, scale, Prep.None), out text);

            if (line == null && scale > 1) line = FavorsLine(Ocr.Read(f, top, scale - 1, Prep.None), out text);
            if (line == null) return -1;
            int n = FavorsIn(text);

            if (n < 0 && Regex.IsMatch(text, @"LEFT\W*$", RegexOptions.IgnoreCase))
            {
                int h = Math.Max(6, line.Box.Height);
                var box = Rectangle.Intersect(new Rectangle(line.Box.X - h, line.Box.Y - h, line.Box.Width + 3 * h, 3 * h), new Rectangle(0, 0, f.Width, f.Height));
                var again = Ocr.Read(f, box, scale + 1, Prep.None).FirstOrDefault(l => Parse.Has(l.Text, "LEFT"));
                if (again != null) n = FavorsIn(Parse.Has(again.Text, "FAVOR") ? again.Text : "FAVORS " + again.Text);
            }
            return n;
        }

        static OcrLine FavorsLine(List<OcrLine> lines, out string text)
        {
            var line = lines.FirstOrDefault(l => Parse.Has(l.Text, "FAVOR"));
            text = line == null ? null : line.Text;
            if (line != null) return line;

            var ledger = lines.FirstOrDefault(l => Parse.Has(l.Text, "LEDGER"));
            if (ledger != null)
                line = lines.FirstOrDefault(l => l != ledger && Regex.IsMatch(l.Text, @"^\W*LEFT\b", RegexOptions.IgnoreCase)
                                                 && l.Box.Right < ledger.Box.X && Math.Abs(l.CenterY - ledger.CenterY) < ledger.Box.Height);
            if (line != null) text = "FAVORS " + line.Text;
            return line;
        }

        public bool FavorsLoading(Frame f)
        {
            var p = PageArea(f);
            string text;
            return FavorsLine(Ocr.Read(f, new Rectangle(p.Left + p.Width / 2, p.Top, p.Width / 2, Math.Max(40, p.Height / 5)), PageScale(f), Prep.None), out text) != null
                   && Regex.IsMatch(text, @"LEFT\W*[-\u2013\u2014_]+\W*(LEDGER\W*)?$", RegexOptions.IgnoreCase);
        }

        internal static int FavorsIn(string text)
        {
            text = text ?? "";
            int at = text.IndexOf("FAVOR", StringComparison.OrdinalIgnoreCase);

            if (at < 0) return -1;
            string before = text.Substring(0, at).Trim();
            if (Regex.IsMatch(before, @"^\W*\w{1,2}[.,:;'*]$")) before = "";
            if (Regex.IsMatch(before, @"\d")) return -1;
            var m = Regex.Match(text.Substring(at), @"LEFT\W*([0-9]{1,3})(?![0-9SB])", RegexOptions.IgnoreCase);
            int n;
            if (m.Success && int.TryParse(m.Groups[1].Value, out n)) return n <= 99 ? n : -1;

            if (Regex.IsMatch(text, @"LEFT\W*[OoD](\s|$)", RegexOptions.IgnoreCase)) return 0;

            var io = Regex.Match(text.Substring(at), @"LEFT\W*[Il|]([OoIl|])(?![A-Za-z0-9])");
            if (io.Success) return "Oo".Contains(io.Groups[1].Value) ? 10 : 11;

            var sb = Regex.Match(text.Substring(at), @"LEFT\W*([0-9SB]{1,2})\s*$");
            if (sb.Success && Regex.IsMatch(sb.Groups[1].Value, "[SB]") && int.TryParse(sb.Groups[1].Value.Replace('S', '5').Replace('B', '8'), out n)) return n;
            return -1;
        }

        public List<HeistRow> ReadHeists(Frame f)
        {
            var lines = Ocr.Read(f, PageArea(f), PageScale(f), Prep.None);
            ReadLostHelpButtons(f, lines);
            var rows = new List<HeistRow>();
            foreach (var b in lines.Where(l => Parse.Key(l.Text).Contains("HEIPOUT") || Parse.Key(l.Text).Contains("HEIPED")).OrderBy(l => l.Box.Y))
            {
                int h = Math.Max(8, b.Box.Height);
                var r = new HeistRow { HelpText = b.Text, HelpAt = new Point(b.CenterX, b.CenterY), Top = b.Box.Y };

                var name = lines.Where(l => l.Box.Right < b.Box.X && l.CenterY >= b.Box.Y - 1.5 * h && l.CenterY <= b.CenterY + 0.4 * h
                                            && Regex.Matches(l.Text, "[A-Za-z]").Count >= 6 && !Parse.Has(l.Text, "ENDS") && !Parse.Has(l.Text, "LEVEL"))
                                .OrderByDescending(l => l.Box.X).FirstOrDefault();
                if (name != null) r.Name = name.Text;
                r.Host = HeistHost(lines, b, h, name);

                var xp = lines.Where(l => Parse.Has(l.Text, "XP") && l.CenterY > b.Box.Bottom && l.CenterY < b.Box.Bottom + 8 * h
                                          && l.CenterX > b.Box.X - b.Box.Width && l.CenterX < b.Box.Right + b.Box.Width / 3).OrderBy(l => l.CenterY).FirstOrDefault();

                bool grand = Parse.Has(r.Name, "GRAND VAULT");
                r.XpPerHelp = grand ? 140 : -1;
                var xm = xp != null ? Regex.Match(xp.Text, @"(\d[\d,]*)\s*XP", RegexOptions.IgnoreCase) : Match.Empty;
                int cardXp;
                if (r.XpPerHelp < 0 && xm.Success && int.TryParse(xm.Groups[1].Value.Replace(",", ""), out cardXp)) r.XpPerHelp = cardXp;
                if (r.XpPerHelp < 0) r.XpPerHelp = KnownHeistXp(r.Name);

                var en = lines.Where(l => (Parse.Has(l.Text, "ENERGY") || Regex.IsMatch(l.Text.Trim(), @"^\W{0,2}-\s*[0-9]{1,2}$"))
                                          && l.CenterY > b.Box.Bottom && l.CenterY < b.Box.Bottom + 3.5 * h
                                          && l.Box.Right > b.Box.X - 6 * h && l.Box.X >= b.Box.X - 9 * h && l.Box.X < b.Box.Right).OrderBy(l => l.Box.X).FirstOrDefault();
                var em = en != null ? Regex.Match(en.Text, @"-?\s*([0-9]{1,2})\s*(ENERGY)?\s*$", RegexOptions.IgnoreCase) : Match.Empty;
                if (em.Success) r.Energy = int.Parse(em.Groups[1].Value);

                if (r.Energy < 0)
                {
                    var fav = lines.Where(l => Parse.Has(l.Text, "FAVOR") && l.CenterY > b.Box.Bottom && l.CenterY < b.Box.Bottom + 7 * h
                                               && l.Box.X > b.Box.X - 4 * b.Box.Width && l.Box.X < b.Box.Right).OrderBy(l => l.Box.X).FirstOrDefault();
                    if (fav != null)
                    {
                        int fh = fav.Box.Height;
                        var ink = GreyInk(f, Rectangle.FromLTRB(fav.Box.X - 9 * fh, fav.Box.Y - fh / 2, fav.Box.X - 5 * fh / 2, fav.Box.Bottom + fh / 2));
                        bool fits = ink.Height >= fh / 2 && ink.Height <= 2 * fh;
                        int cost = fits ? ReadLoneNumber(f, ink, new[] { 2, 3 }, one => one.Length <= 2) : -1;
                        if (cost <= 0 && fits) cost = ReadBesideWord(f, ink, one => one.Length <= 2);
                        if (cost > 0 && cost <= 60) r.Energy = cost;
                    }
                }
                string k = Parse.Key(r.HelpText);
                r.CanHelp = k.Contains("HEIPOUT") && !k.Contains("HEIPED") && GoldButton(f, b.Box.X, b.CenterY, h);

                if (en == null && b.Box.Bottom + 2 * h > PageArea(f).Bottom) r.CanHelp = false;

                var n = Regex.Match(k, @"HEIPOUT([0-9IOS]{1,2})OF([0-9IOS]{1,2})");
                if (n.Success && HelpCount(n.Groups[1].Value) >= HelpCount(n.Groups[2].Value) && HelpCount(n.Groups[2].Value) > 0) r.CanHelp = false;

                r.YourFamily = lines.Any(l => l.Box.Right < b.Box.X && l.CenterY > b.Box.Y - h && l.CenterY < b.Box.Bottom + 3.5 * h
                                              && (Parse.Has(l.Text, "YOUR FAMILY") || (l.Text.Contains("[") && GreenText(f, l.Box))));
                rows.Add(r);
            }
            return rows;
        }

        static Rectangle GreyInk(Frame f, Rectangle r)
        {
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            r.Intersect(new Rectangle(0, 0, f.Width, f.Height));
            for (int y = r.Top; y < r.Bottom; y++)
                for (int x = r.Left; x < r.Right; x++)
                {
                    var c = f.Pixel(x, y);
                    int hi = Math.Max(c.R, Math.Max(c.G, c.B)), lo = Math.Min(c.R, Math.Min(c.G, c.B));
                    if (hi - lo > 30 || (c.R + c.G + c.B) / 3 < 110) continue;
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                }
            return x1 < 0 ? Rectangle.Empty : Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1);
        }

        static readonly Regex HostWords = new Regex(@"\b(?:ENDS|HELPS|LEVEL|FAMILY)\b", RegexOptions.IgnoreCase);
        static readonly Regex LevelWord = new Regex(@"\bLEVEL\b", RegexOptions.IgnoreCase);

        static string HeistHost(List<OcrLine> lines, OcrLine b, int h, OcrLine heist)
        {
            var host = lines.Where(l => l != heist && l.Box.Right < b.Box.X && l.CenterY >= b.Box.Y - 1.5 * h && l.CenterY <= b.CenterY + 0.4 * h
                                        && Regex.IsMatch(l.Text, "[A-Za-z0-9]") && !l.Text.Contains("[") && !HostWords.IsMatch(l.Text)
                                        && ((heist != null && l.Box.Right <= heist.Box.X)
                                            || lines.Any(v => LevelWord.IsMatch(v.Text) && v.Box.Y > l.Box.Bottom && v.Box.Y < l.Box.Bottom + 6 * l.Box.Height
                                                              && Math.Abs(v.Box.X - l.Box.X) <= 2 * l.Box.Height)))
                             .OrderBy(l => l.Box.X).FirstOrDefault();
            return host == null ? "" : host.Text.Trim();
        }

        static bool GoldButton(Frame f, int textX, int y, int h)
        {
            for (int x = textX - 2; x >= Math.Max(0, textX - 12 * h); x--)
            {
                var c = f.Pixel(x, y);
                if (Math.Max(c.R, Math.Max(c.G, c.B)) >= 80) return GoldIsh(f, x, y);
            }
            return false;
        }

        static bool GreenText(Frame f, Rectangle box)
        {
            int green = 0;
            for (int y = box.Top; y < box.Bottom; y += 2)
                for (int x = box.Left; x < box.Right; x += 2)
                {
                    var c = f.Pixel(x, y);
                    if (c.G >= 140 && c.G - c.R >= 35 && c.G - c.B >= 60) green++;
                }
            return green >= 6;
        }

        static int HelpCount(string folded)
        {
            int v;
            return int.TryParse(folded.Replace('I', '1').Replace('O', '0').Replace('S', '5'), out v) ? v : -1;
        }

        void ReadLostHelpButtons(Frame f, List<OcrLine> lines)
        {
            var chips = lines.Where(l => Parse.Has(l.Text, "ENERGY")).ToList();
            foreach (var chip in chips)
            {

                if (chips.Any(c => c != chip && Math.Abs(c.CenterY - chip.CenterY) < chip.Box.Height && c.Box.X < chip.Box.X)) continue;
                int ch = Math.Max(8, chip.Box.Height);
                bool button = lines.Any(l => l.CenterY < chip.Box.Y && l.CenterY > chip.Box.Y - 3.5 * ch && Math.Abs(l.Box.X - chip.Box.X) < 6 * ch
                                             && (Parse.Key(l.Text).Contains("HEIPOUT") || Parse.Key(l.Text).Contains("HEIPED") || Parse.Has(l.Text, "LEVEL")));
                if (button) continue;

                var sab = lines.FirstOrDefault(l => Parse.Has(l.Text, "SABOTAGE") && Math.Abs(l.CenterY - (chip.Box.Y - 1.8 * ch)) < 1.5 * ch && l.Box.X > chip.Box.Right);
                int left = chip.Box.X - 2 * ch, right = sab != null ? sab.Box.X - ch : chip.Box.X + 14 * ch;
                var box = Rectangle.Intersect(new Rectangle(left, chip.Box.Y - (int)(3.4 * ch), right - left, (int)(3.1 * ch)), new Rectangle(0, 0, f.Width, f.Height));
                if (box.Width < 4 * ch || box.Height < ch) continue;
                foreach (var prep in new[] { Prep.Contrast, Prep.DarkText })
                {
                    var read = Ocr.Read(f, box, 2, prep).FirstOrDefault(l => Parse.Key(l.Text).Contains("HEIPOUT"));
                    if (read == null) continue;
                    lines.Add(read);
                    break;
                }
            }
        }

        static int KnownHeistXp(string name)
        {
            if (Parse.Has(name, "GRAND VAULT")) return 140;
            if (Parse.Has(name, "MUSEUM") || Parse.Has(name, "AFTERDARK")) return 60;
            if (Parse.Has(name, "TRUCK")) return 25;
            if (Parse.Has(name, "CORNER") || Parse.Has(name, "STORE")) return 12;
            if (Parse.Has(name, "STERLING BULLION")) return 250;
            return -1;
        }

        public void HelpHeist(HeistRow r) { Press(r.HelpText, r.HelpAt.X, r.HelpAt.Y, 1100); CheckForPurchaseWindow(); }
        public void HeistsTop() { ScrollPage(0.71, 10); }

        public void HeistsDown() { ScrollPage(0.71, -ListNotches(3)); }

        public bool Hospitalized(Frame f)
        {
            var p = PageArea(f);

            var right = Rectangle.FromLTRB(p.Left + (int)(p.Width * 0.25), p.Top, p.Right, p.Top + p.Height / 3);

            var lines = Ocr.Read(f, right, PageScale(f), Prep.None).Where(l => !TargetLine(l.Text)).ToList();
            string text = string.Join(" ", lines.Select(l => l.Text));
            return Parse.Has(text, "HOSPITALIZED") || Parse.Has(text, "HEAL BEFORE FIGHTING");
        }

        internal static bool TargetLine(string text)
        {
            string k = Parse.Key(text ?? "");
            return k.Contains("TARGET") || k.Contains("MUSTRECOVER") || k.Contains("THEYMUST");
        }

        public List<FightRow> ReadFightRows(Frame f) { bool war; return ReadFightRows(f, out war); }

        public List<FightRow> ReadFightRows(Frame f, out bool war)
        {
            var p = PageArea(f);
            var list = new Rectangle(p.Left, p.Top, (int)(p.Width * 0.62), p.Height);
            int scale = PageScale(f);
            var lines = Ocr.Read(f, list, scale, Prep.None);

            if (!lines.Any(l => Parse.Key(l.Text) == "ATTACK")) { list = p; lines = Ocr.Read(f, list, scale, Prep.None); }
            var rows = new List<FightRow>();
            war = false;

            if (lines.Any(l => ProfileTitleRx.IsMatch(l.Text))) return rows;
            int i = 0;
            foreach (var b in lines.Where(l => Parse.Key(l.Text) == "ATTACK").OrderBy(l => l.Box.Y))
            {
                int h = Math.Max(8, b.Box.Height);
                var r = new FightRow { Index = i++, AttackAt = new Point(b.CenterX, b.CenterY), AttackText = b.Text, Ready = f.Near(b.Box.X - Math.Max(4, h / 2), b.CenterY, RED, 30) };
                OcrLine nameLine = null;
                bool costRead = false;
                var warLabels = new List<OcrLine>();
                var topLines = new List<OcrLine>();
                foreach (var l in lines)
                {
                    if (l == b || l.Box.Right > b.Box.X || l.CenterY < b.Box.Y - 1.3 * h || l.CenterY > b.Box.Bottom + 1.3 * h) continue;
                    if (Parse.Has(l.Text, "WAR TARGET")) warLabels.Add(l);

                    if (l.CenterY < b.CenterY + 0.3 * h && Parse.Key(l.Text).StartsWith("NOFAMI")) r.NoFamily = true;

                    if (l.CenterY < b.CenterY + 0.3 * h && !Regex.IsMatch(l.Text, @"L\s?eve|Steal|Stamina|WAR\s*TARGET", RegexOptions.IgnoreCase)) topLines.Add(l);

                    bool unsure;
                    int lv = LevelIn(l.Text, out unsure);
                    if (lv > 0) { r.Level = lv; r.LevelUnsure = unsure; }
                    var m = Regex.Match(l.Text, @"Steal\s*([0-9]+)\s*%", RegexOptions.IgnoreCase);
                    if (m.Success) r.Steal = int.Parse(m.Groups[1].Value);

                    m = l.CenterY >= b.CenterY ? Regex.Match(l.Text, @"(?<![0-9,.])([0-9]{1,3},[0-9]{3})(?![0-9,.])") : Match.Empty;
                    if (m.Success) r.Respect = int.Parse(m.Groups[1].Value.Replace(",", ""));
                    m = Regex.Match(l.Text, @"([1-9])\s*Stamina", RegexOptions.IgnoreCase);
                    if (m.Success) { r.StaminaCost = int.Parse(m.Groups[1].Value); costRead = true; }
                }

                var under = lines.Where(l => l.Box.Right <= b.Box.X && l.CenterY >= b.Box.Y && l.CenterY <= b.Box.Bottom + 1.3 * h
                                             && Regex.IsMatch(l.Text, @"L\s?eve|Steal|Stamina|WAR\s*TARGET", RegexOptions.IgnoreCase)).ToList();

                int chipsLeft = under.Count == 0 ? list.Left : Math.Max(list.Left, Math.Min(under.Min(l => l.Box.X) - h, topLines.Count > 0 ? topLines.Min(l => l.Box.X) - h / 3 : int.MaxValue));

                var chip = costRead ? null : under.FirstOrDefault(l => Regex.IsMatch(l.Text, "Stamina", RegexOptions.IgnoreCase));
                if (chip != null)
                {
                    int ch = Math.Max(8, chip.Box.Height);
                    var strip = Rectangle.FromLTRB(chipsLeft, chip.Box.Y - ch / 2, b.Box.X - 2, chip.Box.Bottom + ch / 2);
                    var cost = Ocr.Read(f, strip, scale + 1, Prep.None).Select(l => Regex.Match(l.Text, @"([1-9])\s*Stamina", RegexOptions.IgnoreCase))
                                  .FirstOrDefault(x => x.Success);
                    if (cost != null) r.StaminaCost = int.Parse(cost.Groups[1].Value);
                }

                var info = (r.Level < 0 || r.Steal < 0) ? under.FirstOrDefault(l => Regex.IsMatch(l.Text, @"L\s?eve|Steal", RegexOptions.IgnoreCase)) : null;
                if (info != null)
                {
                    int ih = Math.Max(8, info.Box.Height);
                    var strip = Rectangle.FromLTRB(chipsLeft, info.Box.Y - ih / 2, b.Box.X - 2, info.Box.Bottom + ih / 2);

                    foreach (var t in new[] { Tuple.Create(scale + 1, Prep.None), Tuple.Create(scale, Prep.Contrast), Tuple.Create(scale + 1, Prep.Contrast), Tuple.Create(scale + 1, Prep.GreyText) })
                    foreach (var l in (r.Level < 0 || r.Steal < 0) ? Ocr.Read(f, strip, t.Item1, t.Item2) : new List<OcrLine>())
                    {
                        bool unsure;
                        int lv = LevelIn(l.Text, out unsure);
                        var cut = lv > 0 ? Match.Empty : Regex.Match(l.Text, @"^\W{0,2}e[lI1]\W{0,2}\s?([0-9]{2,3})(?![0-9])");
                        if (cut.Success) { lv = int.Parse(cut.Groups[1].Value); unsure = false; }
                        if (r.Level < 0 && lv > 0) { r.Level = lv; r.LevelUnsure = unsure; }
                        var sm = Regex.Match(l.Text, @"Steal\s*([0-9]+)\s*%", RegexOptions.IgnoreCase);
                        if (r.Steal < 0 && sm.Success) r.Steal = int.Parse(sm.Groups[1].Value);
                    }

                    var lvChip = Rectangle.Intersect(Rectangle.FromLTRB(chipsLeft, strip.Top, chipsLeft + 8 * ih, strip.Bottom), list);
                    foreach (var t in new[] { Tuple.Create(scale + 1, Prep.None), Tuple.Create(scale, Prep.Contrast), Tuple.Create(scale + 1, Prep.GreyText) })
                    foreach (var l in r.Level < 0 && lvChip.Width > 0 ? Ocr.Read(f, lvChip, t.Item1, t.Item2) : new List<OcrLine>())
                    {
                        bool unsure;
                        int lv = LevelIn(l.Text, out unsure);
                        var cut = lv > 0 ? Match.Empty : Regex.Match(l.Text, @"^\W{0,2}e[lI1]\W{0,2}\s?([0-9]{2,3})(?![0-9])");
                        if (cut.Success) { lv = int.Parse(cut.Groups[1].Value); unsure = false; }
                        if (r.Level < 0 && lv > 0) { r.Level = lv; r.LevelUnsure = unsure; }
                    }
                }
                double nameMaxX = under.Count > 0 ? under.Min(l => l.Box.X) + 3 * h : list.Left + 0.45 * (b.Box.X - list.Left);

                nameLine = topLines.Where(l => under.Count == 0 || l.Box.Right > under.Min(u => u.Box.X)).OrderBy(l => l.Box.X).FirstOrDefault();
                if (nameLine != null && nameLine.Box.X > nameMaxX) nameLine = null;
                if (nameLine != null) { r.Name = nameLine.Text.Trim(); r.NameAt = new Point(nameLine.CenterX, nameLine.CenterY); }

                if (nameLine != null && r.Name.IndexOf(' ') > 0 && nameLine.Box.Right > nameLine.Box.X + 0.55 * (b.Box.X - nameLine.Box.X))
                {
                    string first = Regex.Match(r.Name, @"^\S+").Value;
                    if (first.Count(char.IsLetterOrDigit) >= 2) r.Name = first;
                    else
                    {
                        int nh = Math.Max(8, nameLine.Box.Height);
                        var spot = Rectangle.Intersect(Rectangle.FromLTRB(nameLine.Box.X - nh / 2, nameLine.Box.Y - nh / 4, (int)(nameLine.Box.X + 0.55 * (b.Box.X - nameLine.Box.X)), nameLine.Box.Bottom + nh / 4), list);
                        string again = "";
                        foreach (var t in new[] { Tuple.Create(scale, Prep.Contrast), Tuple.Create(scale + 1, Prep.None), Tuple.Create(scale + 1, Prep.Contrast) })
                        {
                            var read = Ocr.Read(f, spot, t.Item1, t.Item2).OrderBy(l => l.Box.X).FirstOrDefault();
                            string w = read != null ? Regex.Match(read.Text.Trim(), @"^\S+").Value : "";
                            if (w.Count(char.IsLetterOrDigit) >= 3) { again = w; break; }
                        }
                        r.Name = again;
                    }
                }

                if (!r.NoFamily)
                {
                    double from = nameLine != null ? nameLine.Box.Right : nameMaxX;
                    r.Family = string.Join(" ", lines.Where(l => l != b && l != nameLine && l.Box.X > from && l.Box.Right <= b.Box.X
                                                               && l.CenterY >= b.Box.Y - 1.3 * h && l.CenterY < b.CenterY + 0.3 * h
                                                               && !Regex.IsMatch(l.Text, @"L\s?eve|Steal|Stamina|WAR\s*TARGET", RegexOptions.IgnoreCase))
                                                     .OrderBy(l => l.Box.X).Select(l => l.Text.Trim())).Trim();
                }

                int badge;
                if (nameLine != null && SplitPrestige(r.Name, out badge) != r.Name)
                    r.Prestige = badge > 0 ? badge : PrestigeCount(f, nameLine.Box, scale);

                if (nameLine != null) r.Name = PlayerName(r.Name);

                double below = (nameLine != null ? nameLine.CenterY : b.Box.Y - 0.5 * h) + 0.5 * h;
                r.War = warLabels.Any(l => l.CenterY > below && l.CenterY >= b.Box.Y);
                rows.Add(r);
            }

            var levels = rows.Where(r => r.Level > 0).Select(r => r.Level).OrderBy(x => x).ToList();
            if (levels.Count >= 3)
            {
                int median = levels[levels.Count / 2];
                foreach (var r in rows) if (r.Level > 0 && r.LevelUnsure && r.Level * 2 < median && median - r.Level >= 30) r.Level = -1;
            }

            war = rows.Any(r => r.War) || lines.Any(l => { string k = Parse.Key(l.Text); return k == "WARTARGETS" || k.StartsWith("WARTARGETSONI"); });
            return rows;
        }

        internal static int LevelIn(string text) { bool unsure; return LevelIn(text, out unsure); }

        internal static int LevelIn(string text, out bool unsure)
        {
            unsure = false;
            string plain = Regex.Replace(text ?? "", @"[^A-Za-z0-9% ]", "");
            var m = Regex.Match(plain, @"L\s?eve(?>([l1I]?))\s?([0-9OoIlSB]{1,3})(?:(?<=[0-9OoIlSB]{3})[0O4])?\b", RegexOptions.IgnoreCase);
            int lv;
            if (!(m.Success && Regex.IsMatch(m.Groups[2].Value, @"\d") && int.TryParse(Parse.Digits(m.Groups[2].Value), out lv))) return -1;
            unsure = m.Groups[1].Value == "1" && m.Groups[2].Index == m.Groups[1].Index + 1;
            return lv;
        }

        public bool Attack(FightRow r) { return Attack(r, false); }

        public bool Attack(FightRow r, bool fresh)
        {
            FightRow now = r;
            if (!fresh || !r.Ready || Parse.Key(r.AttackText) != "ATTACK")
                using (var f = Capture()) now = AttackStillThere(f, r);
            if (now == null) return false;
            Press(now.AttackText, now.AttackAt.X, now.AttackAt.Y, 150);
            return true;
        }

        internal FightRow AttackStillThere(Frame f, FightRow r)
        {
            int tol = Math.Max(4, f.Height / 100);
            return ReadFightRows(f).FirstOrDefault(x => x.Ready && Parse.Key(x.AttackText) == "ATTACK"
                && Math.Abs(x.AttackAt.X - r.AttackAt.X) <= tol && Math.Abs(x.AttackAt.Y - r.AttackAt.Y) <= tol
                && (x.Name.Length == 0 || r.Name.Length == 0 || SameRowName(x.Name, r.Name)));
        }

        static bool SameRowName(string a, string b)
        {
            string ka = Parse.Key(a), kb = Parse.Key(b);
            return ka == kb || (Math.Min(ka.Length, kb.Length) >= 6 && View.Distance(ka, kb) <= 2);
        }

        public bool FightListLoading(Frame f)
        {
            var p = PageArea(f);
            var area = Rectangle.FromLTRB(p.Left, p.Top, p.Right, p.Top + p.Height / 3);
            foreach (int s in new[] { PageScale(f), 1 }.Distinct())
                if (Ocr.Read(f, area, s, Prep.None).Any(l => Parse.Key(l.Text).StartsWith("IOADING"))) return true;
            return false;
        }

        public static bool TargetHospitalized(string toast)
        {
            if (toast == null || YouHospitalized(toast)) return false;
            string k = Parse.Key(toast);
            if (k.Contains("HOSPITAI") || k.Contains("MUSTRECOVER")) return true;

            for (int i = 0; i + 8 <= k.Length; i++)
                if (View.Distance(k.Substring(i, 8), "HOSPITAI") <= 1 && i >= 6
                    && Enumerable.Range(0, i - 5).Any(j => View.Distance(k.Substring(j, 6), "TARGET") <= 2)) return true;
            return false;
        }

        public static bool YouHospitalized(string toast)
        {
            string k = Parse.Key(toast);
            return k.Contains("YOUAREHOSPITAI") || k.Contains("YOUAREINTHEHOSPITAI") || k.Contains("HEAIUPFIRST");
        }

        internal static bool TopRightYouHospitalized(Frame f)
        {
            double row = 34.5 * f.Height / 989.0;
            var area = Rectangle.Intersect(new Rectangle(f.Width / 2, 0, f.Width - f.Width / 2, (int)(8 * row)), new Rectangle(0, 0, f.Width, f.Height));
            if (area.Width < 20 || area.Height < 8) return false;

            return Ocr.Read(f, area, View.ScaleFor(20 * f.Height / 989.0), Prep.None).Any(l => YouHospitalized(l.Text) || HospitalTag(l.Text));
        }

        internal static bool HospitalTag(string text)
        {
            return Regex.IsMatch(text ?? "", @"\(\s*H[O0]SP[I1lT|]{1,2}TA[L1lI|]\s*\)?\s*$", RegexOptions.IgnoreCase);
        }

        const string RefreshArrow = "the Fight page's round arrow";

        static bool Goldish(Color c) { return c.R >= 150 && c.G >= 115 && c.B <= 125 && c.R >= c.G && c.R - c.B >= 80 || EventOrange(c); }

        static bool GoldTinted(Color c) { return c.R >= 90 && (c.G >= 0.6 * c.R && c.G <= c.R + 5 && c.R - c.B >= 40 || c.G >= 0.44 * c.R && c.G <= 0.62 * c.R && c.B <= 0.36 * c.R) || c.G >= 100 && c.R >= 0.5 * c.G && c.R <= 0.75 * c.G && c.B <= 0.5 * c.G; }

        internal static Rectangle FightRefreshBox(Frame f, IEnumerable<OcrLine> words)
        {
            foreach (var s in words.Where(o => Parse.Key(o.Text) == "SEARCH").OrderByDescending(o => o.Box.X))
            {
                var box = RefreshAbove(f, s);
                if (!box.IsEmpty) return box;
            }
            return Rectangle.Empty;
        }

        static Rectangle RefreshAbove(Frame f, OcrLine search)
        {
            int th = Math.Max(6, search.Box.Height), y = search.CenterY;

            int left = -1;
            for (int x = search.Box.Right + 1, run = 0; x < f.Width - 1; x++)
            {
                if (!Goldish(f.Pixel(x, y))) { run = 0; continue; }
                if (++run >= th) { left = x - run + 1; break; }
            }
            if (left < 0) return Rectangle.Empty;

            int col = left + 2, top = y, bottom = y, reach = 4 * th;
            while (y - top < reach && Goldish(f.Pixel(col, top - 1))) top--;
            while (bottom - y < reach && Goldish(f.Pixel(col, bottom + 1))) bottom++;
            int bh = bottom - top + 1;
            if (bh < th || y - top >= reach || bottom - y >= reach) return Rectangle.Empty;
            int row = top + Math.Max(2, bh / 8), right = col;
            while (right + 1 < f.Width && Goldish(f.Pixel(right + 1, row))) right++;
            if (right - left + 1 < 2.5 * bh) return Rectangle.Empty;

            var area = Rectangle.FromLTRB(Math.Max(0, right - 2 * bh), Math.Max(0, top - (int)(1.6 * bh) - 2), Math.Min(f.Width - 1, right + bh / 2), top - 1 - Math.Max(1, bh / 20));
            int l = int.MaxValue, t = int.MaxValue, r = -1, b = -1;
            for (int yy = area.Top; yy <= area.Bottom; yy++)
                for (int xx = area.Left; xx <= area.Right; xx++)
                    if (GoldTinted(f.Pixel(xx, yy))) { l = Math.Min(l, xx); t = Math.Min(t, yy); r = Math.Max(r, xx); b = Math.Max(b, yy); }
            if (r < 0) return Rectangle.Empty;
            var box = Rectangle.FromLTRB(l, t, r + 1, b + 1);
            int w = box.Width, h = box.Height;
            if (w < 0.6 * bh || w > 1.6 * bh || h < 0.6 * bh || h > 1.6 * bh || Math.Abs(w - h) > 0.25 * Math.Max(w, h) + 2) return Rectangle.Empty;
            if (Math.Abs(box.Right - 1 - right) > 0.3 * bh + 3) return Rectangle.Empty;
            return ArrowSquare(f, box) ? box : Rectangle.Empty;
        }

        static bool ArrowSquare(Frame f, Rectangle box)
        {
            int w = box.Width, h = box.Height;
            int hitT = 0, hitB = 0, hitL = 0, hitR = 0;
            for (int xx = box.Left; xx < box.Right; xx++)
            {
                if (GoldInward(f, xx, box.Top, 0, 1)) hitT++;
                if (GoldInward(f, xx, box.Bottom - 1, 0, -1)) hitB++;
            }
            for (int yy = box.Top; yy < box.Bottom; yy++)
            {
                if (GoldInward(f, box.Left, yy, 1, 0)) hitL++;
                if (GoldInward(f, box.Right - 1, yy, -1, 0)) hitR++;
            }
            if (Math.Min(hitT, hitB) * 10 < w * 7 || Math.Min(hitL, hitR) * 10 < h * 7) return false;

            int inset = Math.Max(2, Math.Min(w, h) / 5), dark = 0, goldIn = 0, n = 0;
            for (int yy = box.Top + inset; yy < box.Bottom - inset; yy++)
                for (int xx = box.Left + inset; xx < box.Right - inset; xx++)
                {
                    var c = f.Pixel(xx, yy);
                    n++;
                    if (Goldish(c)) goldIn++;
                    else if ((c.R + c.G + c.B) / 3 < 80) dark++;
                }
            return !(n == 0 || dark * 10 < n * 4 || goldIn * 100 < n * 3 || goldIn * 10 > n * 6);
        }

        internal static Rectangle RefreshInTitle(Frame f, OcrLine title, Rectangle page)
        {
            int y = title.CenterY, th = Math.Max(6, title.Box.Height);
            int x = Math.Min(f.Width - 2, page.Right - 2), stop = Math.Max(title.Box.Right, page.Right - page.Width / 6);

            Func<Color, bool> side = c => Goldish(c) || (GoldTinted(c) && c.R >= 140);
            while (x > stop && !side(f.Pixel(x, y))) x--;
            if (x <= stop) return Rectangle.Empty;
            int right = x, top = y, bottom = y, reach = 3 * th;

            Func<int, bool> sideGold = yy =>
            {
                var c = f.Pixel(right, yy);
                return GoldTinted(c) || (c.R >= 150 && c.G >= 0.85 * c.R && c.G <= c.R + 5 && c.B <= 0.85 * c.R);
            };
            while (y - top < reach && top > 1 && sideGold(top - 1)) top--;
            while (bottom - y < reach && bottom < f.Height - 2 && sideGold(bottom + 1)) bottom++;
            int h = bottom - top + 1;
            if (h < th || y - top >= reach || bottom - y >= reach) return Rectangle.Empty;

            int left = right;
            for (int edge = top; edge <= Math.Min(bottom, top + 2); edge++)
            {
                int l = right;
                while (l - 1 > stop && right - l < 2 * h && GoldTinted(f.Pixel(l - 1, edge))) l--;
                left = Math.Min(left, l);
            }

            Func<int, bool> sideAt = xl => Enumerable.Range(top, h).Count(yy => GoldTinted(f.Pixel(xl, yy))) * 10 >= h * 7;
            if (!sideAt(left))
                for (int xl = Math.Max(stop + 2, right - h * 5 / 4); xl <= right - h * 3 / 4; xl++)
                    if (sideAt(xl)) { left = xl; break; }
            int w = right - left + 1;
            if (left - 1 <= stop || Math.Abs(w - h) > 0.25 * Math.Max(w, h) + 2) return Rectangle.Empty;
            var box = Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
            return ArrowSquare(f, box) ? box : Rectangle.Empty;
        }

        static bool GoldInward(Frame f, int x, int y, int dx, int dy)
        {
            for (int k = 0; k < 3; k++) if (GoldTinted(f.Pixel(x + k * dx, y + k * dy))) return true;
            return false;
        }

        public Rectangle FightRefreshIn(Frame f)
        {
            var p = PageArea(f);
            var top = Rectangle.FromLTRB(p.Left, p.Top, p.Right, p.Top + p.Height / 4);
            var words = Ocr.ReadWords(f, top, PageScale(f), Prep.None);
            var box = FightRefreshBox(f, words);

            if (box.IsEmpty)
                foreach (var t in words.Where(o => Parse.Key(o.Text) == "FIGHT" && o.Box.Y < p.Top + p.Height / 10).OrderBy(o => o.Box.Y))
                {
                    box = RefreshInTitle(f, t, p);
                    if (!box.IsEmpty) break;
                }

            if (box.IsEmpty) box = FightRefreshByButton(f);

            if (box.IsEmpty)
            {
                int th = Math.Max(8, (int)Math.Round(20 * f.Height / 1009.0));
                for (int dy = th; dy <= 5 * th && box.IsEmpty; dy += Math.Max(3, th / 3))
                    box = RefreshInTitle(f, new OcrLine { Text = "FIGHT", Box = new Rectangle(p.Left + 10, p.Top + dy - th / 2, 4 * th, th) }, p);
            }
            return box;
        }

        internal Rectangle FightRefreshByButton(Frame f)
        {
            var p = PageArea(f);
            var top = Rectangle.FromLTRB(p.Left, p.Top, p.Right, p.Top + p.Height / 4);

            foreach (int s in new[] { PageScale(f), 1 }.Distinct())
            foreach (var w in Ocr.ReadWords(f, top, s, Prep.DarkText).Where(o => Parse.Key(o.Text) == "SEARCH").OrderByDescending(o => o.Box.X))
            {

                int x = w.Box.X - 1;
                while (x > 0 && Goldish(f.Pixel(x, w.CenterY))) x--;
                var box = RefreshAbove(f, new OcrLine { Text = w.Text, Box = new Rectangle(Math.Max(0, x - 3), w.Box.Y, 1, w.Box.Height) });
                if (!box.IsEmpty) return box;
            }
            return Rectangle.Empty;
        }

        public bool RefreshFightList()
        {
            Rectangle box;
            using (var f = Capture()) box = FightRefreshIn(f);

            if (box.IsEmpty && CloseTerritoryToasts())
                using (var f = Capture()) box = FightRefreshIn(f);

            if (box.IsEmpty)
            {
                bool closed;
                using (var f = Capture()) closed = CloseOpenMenu(f);
                if (closed) using (var f = Capture()) box = FightRefreshIn(f);
            }

            if (box.IsEmpty)
            {
                bool closed;
                using (var f = Capture()) closed = CloseRulingFamily(f);
                if (closed) { ForgetView(); using (var f = Capture()) box = FightRefreshIn(f); }
            }

            if (box.IsEmpty)
            {
                CloseTerritoryToasts();
                using (var f = Capture()) { if (!CloseOpenMenu(f)) CloseNotifyPrompt(f); }
                ForgetView();
                bool away;
                using (var f = Capture()) { box = FightRefreshIn(f); away = box.IsEmpty && ViewOf(f).Problem == null && !OnTab(f, Tab.Fight); }
                if (away && OpenTab(Tab.Fight)) using (var f = Capture()) box = FightRefreshIn(f);
            }

            if (box.IsEmpty)
            {
                Wait(2500);
                CloseTerritoryToasts();
                using (var f = Capture()) box = FightRefreshIn(f);
            }
            if (box.IsEmpty) return false;
            Press(RefreshArrow, box.X + box.Width / 2, box.Y + box.Height / 2, 900);
            return true;
        }

        public sealed class PlayerProfile
        {
            public string Name = "";
            public string Username = "";
            public int Respect = -1, Attack = -1, Defense = -1, Crew = -1;
            public OcrLine Title, Scout;
            public Point Close;
            public bool Family;
            public string Seen = "";
            public bool Read { get { return Attack >= 0 && Defense >= 0; } }
        }

        internal static string ProfileUsername(string title)
        {
            var m = Regex.Match(title ?? "", @"\(\s*@\s*([A-Za-z0-9_ ]{3,24}?)\s*\)?\s*$");
            if (!m.Success) return "";

            string u = m.Groups[1].Value.Trim();
            u = Regex.Matches(u, @"\s+").Count == 1 && !u.Contains("_") ? Regex.Replace(u, @"\s+", "_") : u.Replace(" ", "");
            return Regex.IsMatch(u, "^[A-Za-z0-9_]{3,20}$") ? u.ToLowerInvariant() : "";
        }

        internal static string SplitPrestige(string name, out int prestige)
        {
            prestige = -1;
            string s = (name ?? "").Trim();
            var m = Regex.Match(s, @"^(.{3,}?)\s+(?:([OoQ0@©®○◯Ⓞ])|([①-⑥])|\(?([1-6])\)?)$");
            if (!m.Success) return s;
            prestige = m.Groups[3].Success ? m.Groups[3].Value[0] - '①' + 1 : m.Groups[4].Success ? m.Groups[4].Value[0] - '0' : 0;
            return m.Groups[1].Value.Trim();
        }

        internal static string PlayerName(string name)
        {
            string s = (name ?? "").Trim();
            for (int i = 0; i < 3; i++)
            {
                int badge;
                string t = SplitPrestige(s, out badge);
                t = Regex.Replace(t, @"^(.{3,}?)\s+[^\p{L}\p{N}\s]{1,2}$", "$1").Trim();
                if (t == s) break;
                s = t;
            }
            string bare = Regex.Replace(Regex.Replace(s, @"^[^\p{L}\p{N}_]+", ""), @"[^\p{L}\p{N}_]+$", "");
            return bare.Count(char.IsLetterOrDigit) >= 3 ? bare : s;
        }

        internal static int PrestigeCount(Frame f, Rectangle nameLine, int scale)
        {
            int h = Math.Max(8, nameLine.Height);
            var words = Ocr.ReadWords(f, Rectangle.Inflate(nameLine, h / 2, h / 3), scale, Prep.None).OrderBy(w => w.Box.X).ToList();
            if (words.Count < 2) return -1;
            var last = words[words.Count - 1];
            int p;
            SplitPrestige("xxx " + last.Text, out p);
            if (p < 0 || last.Box.Width > 2 * h || last.Box.Height < h / 2) return -1;
            return p > 0 ? p : BadgeDigit(f, last.Box);
        }

        static List<double[]> digitShapes;

        internal static int BadgeDigit(Frame f, Rectangle badge)
        {

            var inner = Rectangle.FromLTRB(badge.X + badge.Width * 3 / 10, badge.Y + badge.Height / 5, badge.Right - badge.Width * 3 / 10, badge.Bottom - badge.Height / 5);
            if (inner.Width < 3 || inner.Height < 5) return -1;
            var grey = new double[inner.Width, inner.Height];
            for (int x = 0; x < inner.Width; x++)
                for (int y = 0; y < inner.Height; y++)
                {
                    var c = f.Pixel(inner.X + x, inner.Y + y);
                    grey[x, y] = Math.Max(0, Math.Min(1, ((c.R + c.G + c.B) / 3.0 - 70) / 120));
                }

            var keep = new bool[inner.Width, inner.Height];
            int sx = -1, sy = -1;
            double near = double.MaxValue;
            for (int x = 0; x < inner.Width; x++)
                for (int y = 0; y < inner.Height; y++)
                {
                    double d = Math.Pow(x - inner.Width / 2.0, 2) + Math.Pow(y - inner.Height / 2.0, 2);
                    if (grey[x, y] >= 0.5 && d < near) { near = d; sx = x; sy = y; }
                }
            if (sx < 0) return -1;
            var todo = new Stack<Point>();
            todo.Push(new Point(sx, sy));
            keep[sx, sy] = true;
            while (todo.Count > 0)
            {
                var q = todo.Pop();
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int x = q.X + dx, y = q.Y + dy;

                        if (x < 0 || y < 0 || x >= inner.Width || y >= inner.Height || keep[x, y] || grey[x, y] < 0.2) continue;
                        keep[x, y] = true;
                        todo.Push(new Point(x, y));
                    }
            }
            for (int x = 0; x < inner.Width; x++)
                for (int y = 0; y < inner.Height; y++)
                    if (!keep[x, y]) grey[x, y] = 0;
            var shape = ShapeOf(grey, inner.Width, inner.Height);
            if (shape == null) return -1;

            var cols = new double[inner.Width];
            for (int x = 0; x < inner.Width; x++) for (int y = 0; y < inner.Height; y++) cols[x] += grey[x, y];
            double all = cols.Sum(), two = 0;
            for (int x = 0; x + 1 < inner.Width; x++) two = Math.Max(two, cols[x] + cols[x + 1]);
            if (all > 0 && two >= 0.8 * all) return 1;
            if (digitShapes == null) digitShapes = DigitShapes();
            double best = double.MaxValue, second = double.MaxValue;
            int digit = -1;
            for (int i = 0; i < digitShapes.Count; i++)
            {
                double d = 0;
                for (int k = 0; k < shape.Length; k++) d += (shape[k] - digitShapes[i][k]) * (shape[k] - digitShapes[i][k]);
                int n = i % 6 + 1;
                if (d < best) { if (n != digit) second = best; best = d; digit = n; }
                else if (d < second && n != digit) second = d;
            }
            return best < 4 && second - best > 0.6 ? digit : -1;
        }

        static double[] ShapeOf(double[,] grey, int w, int hgt)
        {
            int x1 = w, y1 = hgt, x2 = -1, y2 = -1;
            for (int x = 0; x < w; x++)
                for (int y = 0; y < hgt; y++)
                    if (grey[x, y] >= 0.5) { x1 = Math.Min(x1, x); y1 = Math.Min(y1, y); x2 = Math.Max(x2, x); y2 = Math.Max(y2, y); }
            if (x2 < 0 || y2 - y1 < 3) return null;
            double gw = x2 - x1 + 1, gh = y2 - y1 + 1;
            var s = new double[4 * 6 + 1];
            for (int cx = 0; cx < 4; cx++)
                for (int cy = 0; cy < 6; cy++)
                {
                    double sum = 0, n = 0;
                    for (double u = 0.125; u < 1; u += 0.25)
                        for (double v = 0.125; v < 1; v += 0.25)
                        {
                            int x = x1 + (int)((cx + u) * gw / 4), y = y1 + (int)((cy + v) * gh / 6);
                            sum += grey[Math.Min(x2, x), Math.Min(y2, y)]; n++;
                        }
                    s[cy * 4 + cx] = sum / n;
                }
            s[24] = 2 * gw / gh;
            return s;
        }

        static List<double[]> DigitShapes()
        {
            var shapes = new List<double[]>();
            foreach (var font in new[] { "Arial", "Segoe UI" })
                for (int d = 1; d <= 6; d++)
                    using (var bmp = new Bitmap(60, 80))
                    using (var g = Graphics.FromImage(bmp))
                    using (var fnt = new Font(font, 40, FontStyle.Bold, GraphicsUnit.Pixel))
                    {
                        g.Clear(Color.Black);
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                        g.DrawString(d.ToString(), fnt, Brushes.White, 5, 5);
                        var grey = new double[60, 80];
                        for (int x = 0; x < 60; x++) for (int y = 0; y < 80; y++) grey[x, y] = bmp.GetPixel(x, y).R / 255.0;
                        shapes.Add(ShapeOf(grey, 60, 80));
                    }
            return shapes;
        }

        static readonly Regex ProfileTitleRx =new Regex(@"^\s*(PLAYER|FAMI[LI1]Y)\s*PROFI[LI1]E\s*[:;.]?\s*(.*)$", RegexOptions.IgnoreCase);

        public PlayerProfile ReadPlayerProfile(Frame f)
        {

            var popup = BigPopupArea(f);
            int scale = PopupScale(f);
            var lines = Ocr.Read(f, popup, scale, Prep.None);
            var title = lines.FirstOrDefault(l => ProfileTitleRx.IsMatch(l.Text));

            if (title == null)
            {
                var statsAt = lines.FirstOrDefault(l => Parse.Key(l.Text) == "STATS");
                if (statsAt != null && lines.Any(l => Parse.Key(l.Text).Contains("DONATED") || Parse.Key(l.Text).Contains("ACTIVE")))
                {
                    var top = Rectangle.FromLTRB(popup.X, popup.Y, f.Width / 2, statsAt.Box.Y);
                    title = Ocr.Read(f, top, scale, Prep.None).FirstOrDefault(l => ProfileTitleRx.IsMatch(l.Text));

                    foreach (var t in new[] { Tuple.Create(scale + 1, Prep.None), Tuple.Create(Math.Max(1, scale - 1), Prep.None), Tuple.Create(scale, Prep.Contrast) })
                        if (title == null) title = Ocr.Read(f, top, t.Item1, t.Item2).FirstOrDefault(l => ProfileTitleRx.IsMatch(l.Text));
                    if (title == null)
                    {
                        int sh = Math.Max(8, statsAt.Box.Height), xh = Math.Max(sh, (int)(21 * Math.Min(f.Height / 1009.0, f.Width / 1790.0)));
                        var cross = CrossIn(f, Rectangle.FromLTRB(f.Width * 58 / 100, Math.Max(0, statsAt.Box.Y - 8 * sh), popup.Right, statsAt.Box.Y - sh), xh, true);
                        if (!cross.IsEmpty)
                            title = new OcrLine { Text = "PLAYER PROFILE:", Box = Rectangle.FromLTRB(f.Width - cross.X - xh * 3 / 4, cross.Y - xh / 2, f.Width / 2, cross.Y + xh / 2) };
                    }
                }
            }
            if (title == null) return null;
            var tm = ProfileTitleRx.Match(title.Text);
            int h = Math.Max(8, title.Box.Height);

            string rest = "";
            var whole = title.Box;
            foreach (var l in lines.Where(l => l != title && l.Box.X > title.Box.Right && Math.Abs(l.CenterY - title.CenterY) <= 0.5 * h
                                               && !Regex.IsMatch(l.Text.Trim(), "^[xX×]$")).OrderBy(l => l.Box.X))
            {
                if (l.Box.X - whole.Right > 2 * h) break;
                rest += " " + l.Text.Trim();
                whole = Rectangle.Union(whole, l.Box);
            }
            if (rest.Length > 0) title = new OcrLine { Text = title.Text + rest, Box = whole };
            var p = new PlayerProfile { Title = title, Family = !tm.Groups[1].Value.ToUpperInvariant().StartsWith("P") };

            p.Name = Regex.Replace(tm.Groups[2].Value + rest, @"\s*\(\s*@.*$", "").Trim();
            p.Username = ProfileUsername(tm.Groups[2].Value + rest);
            var x = lines.Where(l => Regex.IsMatch(l.Text.Trim(), "^[xX×]$") && l.Box.X > title.Box.Right && Math.Abs(l.CenterY - title.CenterY) <= 1.5 * h)
                         .OrderBy(l => l.Box.X).FirstOrDefault();

            int mirrorX = f.Width - title.Box.X, xw = Math.Max(8, (int)(21 * Math.Min(f.Height / 1009.0, f.Width / 1790.0)));
            Func<Point, Point> itsX = c => !c.IsEmpty && Math.Abs(c.X - (mirrorX - xw * 3 / 4)) <= 3 * xw ? c : Point.Empty;
            p.Close = itsX(x != null ? new Point(x.CenterX, x.CenterY) : SkillWindowX(f, title, popup));
            if (p.Close.IsEmpty) p.Close = CrossIn(f, Rectangle.FromLTRB(mirrorX - 3 * xw, title.CenterY - xw * 6 / 5, Math.Min(f.Width, mirrorX + 3 * xw), title.CenterY + xw * 6 / 5), xw, true);

            if (p.Close.IsEmpty)
            {
                int mirror = f.Width - title.Box.X;
                var near = new OcrLine { Text = title.Text, Box = Rectangle.FromLTRB(title.Box.X, title.Box.Y, Math.Max(title.Box.Right, mirror - 4 * h), title.Box.Bottom) };
                p.Close = itsX(SkillWindowX(f, near, popup));
            }

            if (p.Close.IsEmpty) p.Close = itsX(ProfileClose(f, title, popup));
            int left = title.Box.X - 3 * h, right = p.Close.IsEmpty ? Math.Min(popup.Right, mirrorX + 2 * h) : p.Close.X + 2 * h;
            var inside = lines.Where(l => l != title && l.Box.X >= left && l.Box.Right <= right && l.Box.Y > title.Box.Bottom).ToList();

            var stats = inside.FirstOrDefault(l => Parse.Key(l.Text) == "STATS");

            int statsEnd = stats == null ? int.MaxValue : inside.Where(l => l.Box.Y > stats.Box.Bottom && Math.Abs(l.Box.X - stats.Box.X) <= h && (Parse.Key(l.Text) == "FAMIIY" || Parse.Key(l.Text) == "FAMILY" || Parse.Key(l.Text) == "PIAYER" || Parse.Key(l.Text) == "RANKINGS"))
                                                          .Select(l => l.Box.Y).DefaultIfEmpty(int.MaxValue).Min();
            Func<string, string, OcrLine> labelOf = (label, first) => stats == null
                ? inside.FirstOrDefault(l => Parse.Key(l.Text).Contains(label))
                : inside.FirstOrDefault(l => l.Box.X >= stats.Box.X - h && l.Box.Y > stats.Box.Bottom && l.Box.Y < statsEnd && Parse.Key(l.Text).Contains(first));
            var attack = labelOf("ATTACKPOWER", "ATTACK");

            if (stats == null && attack != null)
            {
                var full = labelOf;
                int ah = Math.Max(8, attack.Box.Height);
                labelOf = (label, first) => full(label, first) ?? inside.FirstOrDefault(l => l != attack && Math.Abs(l.Box.X - attack.Box.X) <= 2 * ah
                                                                       && Math.Abs(l.CenterY - attack.CenterY) <= 8 * ah && Parse.Key(l.Text).StartsWith(first));
            }
            var defense = labelOf("DEFENSEPOWER", "DEFENSE");
            var crewSize = labelOf("CREWSIZE", "CREW");

            if (crewSize == null && stats != null)
                crewSize = inside.FirstOrDefault(l => l.Box.Y > stats.Box.Bottom && l.Box.Y < statsEnd && l.Box.X >= stats.Box.X - h && Parse.Key(l.Text).EndsWith("SIZE"));

            if (stats != null && attack == null && defense == null)
            {
                var powers = inside.Where(l => l.Box.X >= stats.Box.X - h && l.Box.Y > stats.Box.Bottom && Parse.Key(l.Text).EndsWith("POWER") && l.Box.Y < statsEnd
                                               && (crewSize == null || l.Box.Y < crewSize.Box.Y)).OrderBy(l => l.Box.Y).ToList();
                if (powers.Count == 2) { attack = powers[0]; defense = powers[1]; }
            }

            if (defense == null && attack != null && crewSize != null && crewSize.Box.Y > attack.Box.Bottom)
                defense = new OcrLine { Text = "Defense", Box = new Rectangle(attack.Box.X, (attack.Box.Y + crewSize.Box.Y) / 2, attack.Box.Width, attack.Box.Height) };

            var respect = labelOf("RESPECT", "RESPECT");
            if (stats != null && (attack == null || defense == null || respect == null))
            {
                double pitch = crewSize != null ? (crewSize.CenterY - stats.CenterY) / 3.96 : statsEnd != int.MaxValue ? (statsEnd + stats.Box.Height / 2 - stats.CenterY) / 5.27 : 0;
                if (pitch > 1.2 * stats.Box.Height && pitch < 6 * stats.Box.Height)
                {
                    Func<double, OcrLine> row = n => new OcrLine { Text = "", Box = new Rectangle(stats.Box.X, (int)(stats.CenterY + n * pitch - stats.Box.Height / 2.0), Math.Max(1, (right - stats.Box.X) / 2), stats.Box.Height) };
                    if (respect == null) respect = row(0.96);
                    if (attack == null) attack = row(1.96);
                    if (defense == null) defense = row(2.96);
                }
            }

            Func<OcrLine, int> value = lab =>
            {
                if (lab == null) return -1;
                int v;
                var own = Regex.Match(lab.Text, @":\s*([0-9][0-9,.]*\s*[KMB]?)\s*$", RegexOptions.IgnoreCase);
                if (own.Success && (v = ProfileNumber(own.Groups[1].Value)) >= 0) return v;
                int lh = Math.Max(8, lab.Box.Height);
                var num = inside.Where(l => l != lab && l.Box.X > lab.Box.Right && Math.Abs(l.CenterY - lab.CenterY) <= 0.7 * lh)
                                .OrderBy(l => l.Box.X).FirstOrDefault();
                if (num == null) return -1;

                int edge = inside.Where(l => l.Box.X > lab.Box.Right && ProfileNumber(l.Text) >= 0).Select(l => l.Box.Right).DefaultIfEmpty(0).Max();
                if (num.Box.Right < edge - 3 * lh / 2) return ZoomedNumber(f, lab, right, scale, true);
                v = ProfileNumber(num.Text);

                if (v >= 100 && v < 1000)
                {
                    int more = ZoomedNumber(f, lab, right, scale, true);
                    if (more > v && more % 1000 == v) return more;
                }
                return v;
            };
            p.Respect = value(respect);
            p.Attack = value(attack);
            p.Defense = value(defense);
            p.Crew = value(crewSize);
            p.Scout = inside.FirstOrDefault(l => Parse.Key(l.Text).StartsWith("SCOUT"));

            if (p.Scout == null && !p.Read && attack != null && defense != null)
            {
                int lh = Math.Max(8, attack.Box.Height);
                var area = Rectangle.FromLTRB(Math.Max(attack.Box.Right, defense.Box.Right) + lh / 2, attack.Box.Y - lh / 2, right, defense.Box.Bottom + lh);
                foreach (var prep in new[] { Prep.None, Prep.DarkText })
                    if ((p.Scout = Ocr.Read(f, area, scale, prep).FirstOrDefault(l => Parse.Key(l.Text).StartsWith("SCOUT"))) != null) break;
            }

            if (p.Scout == null)
            {
                bool loaded = p.Respect >= 0 || p.Attack >= 0 || p.Defense >= 0 || p.Crew >= 0;
                if (p.Attack < 0) p.Attack = ZoomedNumber(f, attack, right, scale, loaded);
                if (p.Defense < 0) p.Defense = ZoomedNumber(f, defense, right, scale, loaded);
            }
            if (!p.Read) p.Seen = string.Join(" | ", inside.Where(l => l.Box.Y < title.Box.Bottom + 12 * h).Select(l => l.Text.Trim()));
            return p;
        }

        internal static int ZoomedNumber(Frame f, OcrLine lab, int right, int scale, bool loaded = false)
        {
            if (lab == null) return -1;
            int lh = Math.Max(8, lab.Box.Height);
            if (right <= lab.Box.Right + lh) return -1;
            var strip = Rectangle.FromLTRB(lab.Box.Right + lh / 2, lab.Box.Y - lh / 2, right, lab.Box.Bottom + lh / 2);
            var seen = new List<int>();
            int empty = 0;
            var tries = new List<Tuple<int, Prep>> { Tuple.Create(Math.Max(3, scale + 1), Prep.None), Tuple.Create(scale, Prep.WhiteBright), Tuple.Create(scale + 1, Prep.WhiteText),
                                                     Tuple.Create(scale + 2, Prep.None), Tuple.Create(scale + 1, Prep.WhiteBright) };

            if (loaded) { tries.Add(Tuple.Create(scale, Prep.WhiteText)); tries.Add(Tuple.Create(scale, Prep.DarkText)); }

            if (loaded) { tries.Add(Tuple.Create(scale + 1, Prep.Contrast)); tries.Add(Tuple.Create(scale + 1, Prep.DarkText)); tries.Add(Tuple.Create(scale + 2, Prep.WhiteText)); }
            var ends = new List<int>();

            int ink = -1;
            for (int x = Math.Min(f.Width - 1, strip.Right - 1); x >= Math.Max(0, strip.X) && ink < 0; x--)
                for (int y = Math.Max(0, lab.Box.Y); y <= Math.Min(f.Height - 1, lab.Box.Bottom) && ink < 0; y++)
                {
                    var c = f.Pixel(x, y);
                    int lo = Math.Min(c.R, Math.Min(c.G, c.B)), hi = Math.Max(c.R, Math.Max(c.G, c.B));
                    if (lo >= 170 && hi - lo <= 50) ink = x;
                }
            foreach (var t in tries)
            {
                var again = Ocr.Read(f, strip, t.Item1, t.Item2);
                if (again.Count == 0) { if (++empty == 2 && !loaded) break; continue; }
                empty = 0;

                var last = again.OrderBy(l => l.Box.Right).Last();
                string said = Regex.Replace(last.Text.Trim(), @"^([0-9]{1,3})\s*,\s*([0-9]{3})$", "$1,$2");
                int v = ProfileNumber(Regex.Replace(said, @"^([0-9]{1,3}) ([0-9]{3})$", "$1,$2"));
                if (v < 0) continue;
                seen.Add(v);
                ends.Add(last.Box.Right);
                int edge = Math.Max(ends.Max(), ink);

                var whole = Enumerable.Range(0, seen.Count).Where(i => ends[i] >= edge - lh).Select(i => seen[i]).ToList();
                var cut = Enumerable.Range(0, seen.Count).Where(i => ends[i] < edge - lh && seen[i] >= 10).Select(i => seen[i].ToString()).ToList();
                foreach (int w in whole.Distinct())
                    if (whole.Count(x => x == w) + cut.Count(c => w.ToString().StartsWith(c) && w.ToString().Length > c.Length) >= 2) return w;
            }
            return -1;
        }

        internal static int ProfileNumber(string text)
        {
            var m = Regex.Match((text ?? "").Trim(), @"^([0-9]{1,3}(?:,[0-9]{3})*|[0-9]+)(?:\.([0-9]+))?\s*([KMB])?$", RegexOptions.IgnoreCase);
            if (!m.Success) return -1;
            double v = double.Parse(m.Groups[1].Value.Replace(",", "") + (m.Groups[2].Success ? "." + m.Groups[2].Value : ""), System.Globalization.CultureInfo.InvariantCulture);
            if (m.Groups[2].Success && !m.Groups[3].Success) return -1;
            switch (m.Groups[3].Success ? char.ToUpperInvariant(m.Groups[3].Value[0]) : ' ')
            {
                case 'K': v *= 1e3; break;
                case 'M': v *= 1e6; break;
                case 'B': v *= 1e9; break;
            }
            return v > int.MaxValue ? int.MaxValue : (int)v;
        }

        internal static bool ProfileNames(string profile, string meant)
        {
            string a = Parse.Key(profile), b = Parse.Key(meant);
            if (a.Length < 3 || b.Length < 3) return false;
            if (Math.Min(a.Length, b.Length) >= 5 && (a.StartsWith(b) || b.StartsWith(a))) return true;
            if (a == b || View.Distance(a, b) <= Math.Max(1, Math.Min(a.Length, b.Length) / 4)) return true;

            string wa = Regex.Replace(a, "VY|YV|UV|VU", "W"), wb = Regex.Replace(b, "VY|YV|UV|VU", "W");
            if ((wa != a || wb != b) && (wa == wb || View.Distance(wa, wb) <= Math.Max(1, Math.Min(wa.Length, wb.Length) / 4))) return true;
            return Math.Min(a.Length, b.Length) >= 5 && (a.Contains(b) || b.Contains(a));
        }

        internal static bool SameRespect(PlayerProfile p, FightRow r) { return !p.Family && p.Respect >= 1000 && p.Respect == r.Respect; }

        PlayerProfile LookAtProfile(int looks, Func<PlayerProfile, bool> done)
        {
            PlayerProfile p = null;
            for (int look = 0; look < looks; look++)
            {
                if (look > 0) Wait(300);
                using (var f = Capture())
                {
                    CheckForPurchasePrompt(Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None));
                    p = ReadPlayerProfile(f);
                }
                if (p != null && done(p)) return p;

                if (look == 5 || look == 12) using (var f = Capture()) CloseRulingFamily(f);
            }
            return p;
        }

        public const string NoStaminaToScout = "no stamina for a scout";

        public const string NoProfile = "no profile - No Family, likely one of the game's computer players";

        public bool ProfileShowing()
        {
            using (var f = Capture()) return ReadPlayerProfile(f) != null;
        }

        internal bool ProfileXCovered(Frame f, PlayerProfile p, Point close)
        {
            if (p == null) return false;
            if (!close.IsEmpty && ToastOver(f, close)) return true;
            if (!p.Close.IsEmpty || p.Title == null) return false;
            return ToastOver(f, new Point(f.Width - p.Title.Box.X - Math.Max(8, p.Title.Box.Height) / 2, p.Title.CenterY));
        }

        public bool CloseProfile()
        {

            int toastsClosed = 0;
            for (int t = 0; t < 5; t++)
            {
                PlayerProfile p;
                int fw, fh;
                bool covered = false;
                Point close = Point.Empty;
                using (var f = Capture())
                {
                    p = ReadPlayerProfile(f); fw = f.Width; fh = f.Height;
                    if (p != null)
                    {
                        close = p.Close;
                        if (close.IsEmpty && p.Title != null)
                        {

                            int h = Math.Max(8, p.Title.Box.Height);
                            close = new Point(Math.Min(fw - 1, fw - p.Title.Box.X - h * 3 / 4), Math.Max(0, Math.Min(fh - 1, p.Title.CenterY)));
                        }
                        covered = toastsClosed < 2 && ProfileXCovered(f, p, close);
                    }
                }
                if (p == null) return true;
                if (covered)
                {
                    toastsClosed++;
                    if (CloseTerritoryToasts()) { t--; continue; }
                    using (var f = Capture()) if (CloseTerritoryToast(f)) { t--; continue; }
                }

                if (t > 0) { bool front; using (var f = Capture()) front = CloseRulingFamily(f); if (front) continue; }
                if (t == 4 || close.IsEmpty) return false;
                Press("x", close.X, close.Y, 700);
            }
            return false;
        }

        public PlayerProfile ScoutPlayer(FightRow r, bool mayScout, out bool paid, out string why)
        {
            paid = false;
            why = null;
            if (r.Name.Length < 3 || r.NameAt.IsEmpty) { why = "its name didn't read"; return null; }
            if (NeverPress.Why(r.Name) != null) { why = "its name has a word the bot never presses"; return null; }
            Press(r.Name, r.NameAt.X, r.NameAt.Y, 600);

            var p = LookAtProfile(12, x => true);

            if (p == null && r.NoFamily) p = LookAtProfile(20, x => true);

            if (p == null)
            {
                bool ruling;

                using (var f = Capture()) ruling = CloseRulingFamily(f) || CloseDecrees(f);
                if (ruling) { ForgetView(); p = LookAtProfile(6, x => true); }
                if (p == null && ruling) { why = "one of the game's own windows came up over the list"; CloseLateProfile(); return null; }
            }
            if (p == null)
            {

                if (r.NoFamily) { why = NoProfile; Snapshot("fight no profile no family", 0, true); }
                else { why = "no profile opened"; Snapshot("fight profile not opened", 60); }
                if (r.NoFamily) CloseProfile(); else CloseLateProfile();
                return null;
            }
            try
            {
                if (p.Family) { why = "a family's profile opened"; Snapshot("fight family profile opened", 60); return null; }

                Func<PlayerProfile, bool> theirs = x => ProfileNames(x.Name, r.Name) || SameRespect(x, r);
                if (!theirs(p)) p = LookAtProfile(20, x => x.Family || theirs(x)) ?? p;
                if (p.Family) { why = "a family's profile opened"; Snapshot("fight family profile opened", 60); return null; }

                if (!theirs(p)) { why = "the profile opened was someone else's: \"" + p.Name + "\" for the row \"" + r.Name + "\""; Snapshot("fight profile not the player", 60); return null; }
                if (!p.Read && p.Scout == null) p = LookAtProfile(15, x => x.Read || x.Scout != null) ?? p;
                if (p.Read) return p;
                if (p.Scout == null) { why = "its numbers didn't load"; Snapshot("fight profile not loaded", 60); return null; }
                if (!mayScout) { why = NoStaminaToScout; return null; }
                Press(p.Scout, 700);
                paid = true;

                Wait(500);
                var after = LookAtProfile(25, x => x.Read);
                if (after == null || !after.Read) { why = "the numbers didn't read after SCOUT"; Snapshot("fight scout unreadable", 60); return null; }
                Snapshot("fight scouted", 0, true, false);
                return after;
            }
            finally
            {

                if (!(why == null || why == NoStaminaToScout ? CloseProfile() : CloseLateProfile())) { Snapshot("fight profile not closed", 60); if (why == null) why = "the profile didn't close"; }
            }
        }

        bool CloseLateProfile()
        {
            for (int look = 0; look < 8; look++)
            {
                if (look > 0) Wait(400);
                if (ProfileShowing()) return CloseProfile();
            }
            return true;
        }

        public PlayerProfile ReadOwnProfile()
        {
            Header h;
            using (var f = Capture()) h = ReadHeader(f);

            if (h == null || string.IsNullOrEmpty(h.Name) || h.NameBox.IsEmpty || NeverPress.Why(h.Name) != null) { Snapshot("own name not read for the profile", 60); return null; }
            Press(h.Name, h.NameBox.X + h.NameBox.Width / 2, h.NameBox.Y + h.NameBox.Height / 2, 600);

            var p = LookAtProfile(20, x => x.Read);

            if (p == null)
            {
                bool ruling;
                using (var f = Capture()) ruling = CloseRulingFamily(f);
                if (ruling) { ForgetView(); p = LookAtProfile(6, x => x.Read); }
            }
            if (p == null) { Snapshot("own profile not opened", 60); return null; }
            bool ok = p.Read && ProfileNames(p.Name, h.Name);
            if (!ok)
            {
                log("Own profile: the window says \"" + p.Name + "\"" + (p.Read ? "" : " (its numbers didn't read)") + ", the top bar \"" + h.Name + "\" - not taken as yours" + (p.Seen.Length > 0 ? " - read: " + p.Seen : ""));
                Snapshot("own profile not ours", 60);
            }
            if (!CloseProfile()) Snapshot("fight profile not closed", 60);
            return ok ? p : null;
        }

        public static bool Refused(string toast)
        {

            if (TargetHospitalized(toast) || YouHospitalized(toast) || StaminaNeeded(toast) >= 0 || AttackWait(toast) >= 0) return true;
            return toast != null && Regex.IsMatch(toast.ToUpperInvariant().Replace('0', 'O'),
                @"\b(NOT|CANNOT|CAN\W?T|ENOUGH|INSUFFICIENT|NO\s+(MORE\s+)?(FAVORS?|ENERGY|STAMINA|HEALTH)|OUT\s+OF\s+(FAVORS?|ENERGY|STAMINA|HEALTH)|COOL\s*DOWN|HOSPITALI[SZ]ED|MUST\s+RECOVER|DAILY\s*LIMIT|LIMIT\s+REACHED|SHIELDED)\b");
        }

        public static int StaminaNeeded(string toast)
        {
            if (toast == null) return -1;
            var m = Regex.Match(toast, @"TAKES\s*([0-9OoSsIl]{1,2})\s*STAMINA", RegexOptions.IgnoreCase);
            if (m.Success) { int n; return int.TryParse(Parse.Digits(m.Groups[1].Value), out n) ? n : 0; }
            return Parse.Has(toast, "FAR BENEATH YOU") ? 0 : -1;
        }

        public static int AttackWait(string toast)
        {
            if (toast == null || !Parse.Has(toast, "BEFORE ATTACKING")) return -1;
            var m = Regex.Match(toast, @"WAIT\s*([0-9OIl]{1,2})\s*S", RegexOptions.IgnoreCase);
            int n;
            return m.Success && int.TryParse(Parse.Digits(m.Groups[1].Value), out n) ? n : 1;
        }

        public static int ShieldSeconds(string toast)
        {
            if (!Parse.Has(toast ?? "", "SHIELDED")) return -1;
            var m = Regex.Match(toast.Replace('O', '0').Replace('o', '0'), @"SHIELDED.*?(\d{1,2})\s?[:.]\s?(\d{2})(?:\s?[:.]\s?(\d{2}))?", RegexOptions.IgnoreCase);
            if (!m.Success) return 0;
            int a = int.Parse(m.Groups[1].Value), b = int.Parse(m.Groups[2].Value);
            return m.Groups[3].Success ? (a * 60 + b) * 60 + int.Parse(m.Groups[3].Value) : a * 60 + b;
        }

        public static bool DailyLimit(string text)
        {
            return text != null && Regex.IsMatch(text.ToUpperInvariant().Replace('1', 'I'), @"DAILY\s*LIMIT|LIMIT\s+REACHED");
        }

        internal static List<string> FightRewards(List<OcrLine> lines, OcrLine done)
        {
            int h = Math.Max(6, done.Box.Height);
            var title = lines.Where(l => l.Box.Bottom < done.Box.Y && l.Box.Y > done.Box.Y - 24 * h
                                         && (Parse.Key(l.Text) == Parse.Key("VICTORY") || Parse.Key(l.Text) == Parse.Key("DEFEAT")))
                             .OrderByDescending(l => l.Box.Y).FirstOrDefault();
            int top = title != null ? title.Box.Bottom : done.Box.Y - 9 * h;
            return lines.Where(l => l.Box.Bottom < done.Box.Y && l.Box.Y > top && (l.Text.Contains("+") || l.Text.Contains("-"))).Select(l => l.Text).ToList();
        }

        static bool RewardRead(string spoils)
        {
            return Regex.IsMatch(spoils ?? "", @"[+-]\s?[0-9OoIlS]{1,4}(?:[,.][0-9OoIlS]{1,3})*\s+[A-Za-z]{2}", RegexOptions.IgnoreCase);
        }

        internal static string TopRightHospitalized(Frame f)
        {
            double row = 34.5 * f.Height / 989.0;

            var area = Rectangle.Intersect(new Rectangle(f.Width / 2, 0, f.Width - f.Width / 2, (int)(7 * row)), new Rectangle(0, 0, f.Width, f.Height));
            if (area.Width < 20 || area.Height < 8) return null;
            var lines = Ocr.Read(f, area, View.ScaleFor(20 * f.Height / 989.0), Prep.None).OrderBy(l => l.Box.Y).ToList();

            Func<string, bool> theirs = t => { string k = Parse.Key(t); return TargetHospitalized(t) && (k.Contains("TAR") || k.Contains("GETHOSP") || k.Contains("MUSTRECOVER")) && !k.Contains("BEFOREFIGHT"); };
            int i = lines.FindIndex(l => theirs(l.Text) || Parse.Has(l.Text, "SHIELDED"));

            if (i < 0) { var st = lines.FirstOrDefault(l => StaminaNeeded(l.Text) >= 0 || AttackWait(l.Text) >= 0); return st != null ? st.Text.Trim() : null; }
            return string.Join(" ", lines.Skip(i).Take(3).Select(l => l.Text.Trim()));
        }

        public string LastFightRefusal;

        public string LastFightToast;

        public Bitmap AfterAttack;

        public void ForgetAfterAttack() { if (AfterAttack != null) { AfterAttack.Dispose(); AfterAttack = null; } }

        public bool FightCalledOff;

        public bool FightWindowStuck;

        public double LastFightCash = -1;

        public bool LastFightPending;

        internal double WinCash(Frame f, List<OcrLine> lines, OcrLine done)
        {
            double v = WindowCash(lines, done);
            var pending = lines.LastOrDefault(l => Parse.Key(l.Text).EndsWith("PENDING") && l.Box.Bottom <= done.Box.Y + 2 && l.Box.Y > done.Box.Y - 8 * done.Box.Height);
            LastFightPending = pending != null;
            if (v >= 0 || pending == null) return v;

            var p = pending.Box;
            int h = Math.Max(8, p.Height);
            var area = Rectangle.Intersect(new Rectangle(p.X - 3 * Math.Max(p.Width, 4 * h), p.Y - h, 3 * Math.Max(p.Width, 4 * h) + h, 3 * h), new Rectangle(0, 0, f.Width, f.Height));
            if (area.Width <= 0 || area.Height <= 0) return -1;
            foreach (var prep in new[] { Prep.None, Prep.Contrast })
                foreach (int up in new[] { 1, 2 })
                {
                    var near = Ocr.Read(f, area, PopupScale(f) + up, prep);
                    foreach (var l in near.OrderByDescending(l => l.Box.Right))
                    {
                        string t = l.Text.Replace(" ", "");
                        double m = LastMoney(t.Replace("S", "$").Replace("O", "0"));

                        bool unit = Regex.IsMatch(t, "[KMBT]$") || m == 0;
                        if ((t.Contains("$") || t.StartsWith("S") || t.StartsWith("~")) && m >= 0 && unit) return m;
                    }
                }
            return -1;
        }

        internal static double WindowCash(List<OcrLine> lines, OcrLine done)
        {
            var cash = lines.Where(l => l.Box.Bottom <= done.Box.Y + 2 && l.Box.Y > done.Box.Y - 8 * done.Box.Height && l.Text.Contains("$"))
                            .OrderByDescending(l => l.Box.Y);
            foreach (var l in cash)
            {
                double v = LastMoney(l.Text);
                if (v >= 0) return v;
            }
            return -1;
        }

        public Bitmap FightGone;

        const int FightWindowMs = 40000;

        internal const int FightGoneMs = 1500;

        internal static bool FightWindowIn(List<OcrLine> lines, int width = 0)
        {

            if (width > 0 && lines.Count > 2)
            {
                var heights = lines.Select(l => l.Box.Height).OrderBy(x => x).ToList();
                int median = heights[heights.Count / 2];
                if (lines.Any(t => Parse.Key(t.Text) == "FIGHT" && Math.Abs(t.CenterX - width / 2) <= width / 16 && t.Box.Height >= 1.6 * median)) return true;
            }
            var crews = lines.Where(l => Parse.Key(l.Text).StartsWith("CREW")).ToList();
            foreach (var a in crews)
                foreach (var b in crews)
                {
                    int h = Math.Max(8, Math.Max(a.Box.Height, b.Box.Height));
                    if (b.Box.X <= a.Box.Right + 3 * h || Math.Abs(a.CenterY - b.CenterY) > h) continue;
                    if (lines.Any(t => Parse.Key(t.Text) == "FIGHT" && t.Box.Bottom < Math.Min(a.Box.Y, b.Box.Y)
                                       && t.CenterX > a.CenterX && t.CenterX < b.CenterX)) return true;
                }

            foreach (var a in crews)
            {
                int h = Math.Max(8, a.Box.Height);
                foreach (var t in lines.Where(t => Parse.Key(t.Text) == "FIGHT" && t.Box.Bottom < a.Box.Y))
                {
                    int mid = t.CenterX, d = Math.Abs(a.CenterX - mid);
                    if (d < 3 * h) continue;
                    int other = 2 * mid - a.CenterX;
                    var between = lines.Where(l => l.Box.Y > t.Box.Bottom && l.Box.Bottom < a.Box.Y).ToList();
                    if (between.Any(p => Math.Abs(p.CenterX - a.CenterX) <= 2 * h
                                         && between.Any(q => Math.Abs(q.CenterX - other) <= 2 * h && Math.Abs(q.CenterY - p.CenterY) <= h)))
                        return true;
                }
            }
            return false;
        }

        internal bool? GameDimmed(Frame f)
        {
            var v = ViewOf(f);
            if (v.Problem != null) return null;
            return MenuDimmed(f, v);
        }

        public int LastOwnRoll = -1, LastOtherRoll = -1, LastOwnAttack = -1, LastOtherDefense = -1;

        public bool CollectFights;

        static readonly Prep[] FightPreps = { Prep.Contrast, Prep.DarkText, Prep.None };
        const int FightReadMs = 500;

        void ReadFightWindow(Frame f, OcrLine done)
        {
            int h = Math.Max(6, done.Box.Height);
            var zooms = new List<int>();
            foreach (int z in new[] { 3, 4, 5, 6, PopupScale(f) })
                if (z >= 2 && z <= 8 && !zooms.Contains(z)) zooms.Add(z);
            var strip = Rectangle.Intersect(Rectangle.FromLTRB(0, done.Box.Y - 30 * h, f.Width, done.Box.Y - 6 * h), new Rectangle(0, 0, f.Width, f.Height));
            if (strip.Width <= 40 || strip.Height <= 20) return;

            int start = Environment.TickCount;
            try
            {
                using (var bmp = Crop(f, strip))
                using (var sf = new Frame(bmp))
                    foreach (var prep in FightPreps)
                        foreach (int zoom in zooms)
                        {
                            if (Environment.TickCount - start >= FightReadMs) return;
                            if (FightWindowIn(sf, new Rectangle(0, 0, sf.Width, sf.Height), zoom, prep)) return;
                        }
            }
            catch (Exception) { }
        }

        bool FightWindowIn(Frame f, Rectangle area, int zoom, Prep prep)
        {
            List<OcrLine> lines;
            try { lines = Ocr.Read(f, area, zoom, prep); }
            catch (Exception) { return false; }
            var bands = new List<OcrLine>();
            var lows = new List<int>();
            var highs = new List<int>();
            foreach (var l in lines)
            {
                int lo, hi;
                if (!BandLine(l.Text, out lo, out hi)) continue;
                bands.Add(l); lows.Add(lo); highs.Add(hi);
            }
            if (bands.Count < 2) return false;
            int left = 0, right = 0;
            for (int i = 1; i < bands.Count; i++)
            {
                if (bands[i].Box.X < bands[left].Box.X) left = i;
                if (bands[i].Box.X > bands[right].Box.X) right = i;
            }

            if (left == right) return false;
            if (bands[left].Box.X + bands[left].Box.Width > bands[right].Box.X + 8) return false;
            if (Math.Abs(bands[left].Box.Y - bands[right].Box.Y) > 2 * bands[left].Box.Height) return false;
            int own = (lows[left] + highs[left]) / 2, other = (lows[right] + highs[right]) / 2;
            if (own < 100 || other < 100) return false;
            LastOwnAttack = own;
            LastOtherDefense = other;
            LastOwnRoll = RollIn(lines, bands[left], lows[left], highs[left]);
            LastOtherRoll = RollIn(lines, bands[right], lows[right], highs[right]);
            return true;
        }

        static bool BandLine(string text, out int lo, out int hi)
        {
            lo = hi = -1;
            var n = FightNumbers(text);
            if (n.Count < 2) return false;
            int bottom = n[0], top = n[n.Count - 1];
            if (bottom < 100 || top <= bottom) return false;
            if ((double)top / bottom < 1.47 || (double)top / bottom > 1.53) return false;
            lo = bottom; hi = top;
            return true;
        }

        static List<int> FightNumbers(string text)
        {
            var got = new List<int>();
            foreach (Match m in Regex.Matches(text ?? "", @"[0-9][0-9,.]*"))
            {
                int v;
                if (int.TryParse(Parse.Digits(m.Value), out v) && v > 0) got.Add(v);
            }
            return got;
        }

        static int RollIn(List<OcrLine> lines, OcrLine band, int lo, int hi)
        {
            int found = -1;
            foreach (var l in lines)
            {
                if (l.Box.Bottom > band.Box.Y + band.Box.Height / 3) continue;
                if (l.Box.Y < band.Box.Y - 5 * band.Box.Height) continue;
                if (l.CenterX < band.Box.Left - band.Box.Width / 10 || l.CenterX > band.Box.Right + band.Box.Width / 10) continue;
                foreach (int v in FightNumbers(l.Text))
                    if (v >= lo && v <= hi && v > found) found = v;
            }
            return found;
        }

        void KeepFightPicture(Frame f, string outcome)
        {
            if (string.IsNullOrEmpty(ProblemsDir)) return;
            try
            {
                string folder = System.IO.Path.Combine(ProblemsDir, "fights");
                System.IO.Directory.CreateDirectory(folder);
                string file = System.IO.Path.Combine(folder, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + outcome + ".png");
                f.Bitmap.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                log("Kept a picture of that fight: problems\\fights\\" + System.IO.Path.GetFileName(file));
            }
            catch (Exception e) { log("Couldn't keep a picture of that fight: " + e.Message); }
        }

        internal static List<OcrLine> FightWindowLines(Frame f, List<OcrLine> lines, OcrLine done)
        {
            var box = FrameAround(f, done.Box);
            if (!box.IsEmpty) return lines.Where(l => l.Box.X >= box.Left - 4 && l.Box.Right <= box.Right + 4).ToList();
            int right = done.CenterX + f.Width * 24 / 100, left = done.CenterX - f.Width * 24 / 100;
            return lines.Where(l => l.Box.X < right && l.Box.Right > left).ToList();
        }

        public bool CloseFightResult()
        {
            using (var f = Capture())
            {
                var lines = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None);
                var done = lines.FirstOrDefault(l => Parse.Key(l.Text) == "DONE");
                if (done == null) return false;
                string all = string.Join(" ", FightWindowLines(f, lines, done).Select(l => l.Text)).ToUpperInvariant();
                if (!all.Contains("VICTORY") && !all.Contains("DEFEAT")) return false;
                log("Fights: a fight's result window was still open over the list - closed with DONE");
                Press(done, 450);
                return true;
            }
        }

        internal static OcrLine NoWarPointsButton(List<OcrLine> lines)
        {
            if (!lines.Any(l => Parse.Key(l.Text).Contains("WARPOINTS") || Parse.Key(l.Text).Contains("WARDEFEAT"))) return null;

            return lines.Where(l => Parse.Key(l.Text) == "ATTACKANYWAY" && !l.Text.Contains("?")).OrderByDescending(l => l.Box.Y).FirstOrDefault();
        }

        public string FinishFight(int timeoutMs)
        {
            int start = Environment.TickCount, end = start + timeoutMs;
            bool skipped = false, sawWindow = false, topRightRead = false;
            int anywayPresses = 0, anywayAt = 0;
            LastFightRefusal = null;
            LastFightToast = null;
            FightCalledOff = FightWindowStuck = false;
            LastFightCash = -1;
            LastFightPending = false;
            LastOwnRoll = LastOtherRoll = LastOwnAttack = LastOtherDefense = -1;
            if (FightGone != null) { FightGone.Dispose(); FightGone = null; }
            bool first = true;
            int spoiled = 0;

            bool windowUp = false, lastUp = false, lateLook = false;
            int goneLooks = 0, goneSince = 0;

            bool doneUp = false;
            while (doneUp || (windowUp ? start + FightWindowMs : end) - Environment.TickCount > 0)
            {
                doneUp = false;
                using (var f = Capture())
                {
                    if (first)
                    {
                        first = false;
                        if (AfterAttack != null) AfterAttack.Dispose();
                        AfterAttack = Frame.Marked(f.Bitmap, new Bitmap(f.Bitmap));
                    }
                    var lines = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None);
                    CheckForPurchasePrompt(lines);

                    var anyway = anywayPresses >= 3 || (anywayPresses > 0 && Environment.TickCount - anywayAt < 1500) ? null : NoWarPointsButton(lines);
                    if (anyway != null)
                    {
                        if (anywayPresses == 0) { log("Fights: the game says this player gives no war points today - attacked anyway"); Wait(250); }
                        else log("Fights: the NO WAR POINTS window is still there - ATTACK ANYWAY pressed again");
                        anywayPresses++;
                        anywayAt = Environment.TickCount;
                        Press(anyway, 300);
                        start = Environment.TickCount;
                        end = start + timeoutMs;
                        continue;
                    }
                    var done = lines.FirstOrDefault(l => Parse.Key(l.Text) == "DONE");
                    if (done != null)
                    {

                        lines = FightWindowLines(f, lines, done);
                        string all = string.Join(" ", lines.Select(l => l.Text)).ToUpperInvariant();

                        var rewards = FightRewards(lines, done);

                        if (!RewardRead(string.Join(" ", rewards)) && spoiled++ < 2) { doneUp = true; Wait(300); continue; }
                        string outcome = all.Contains("VICTORY") ? "VICTORY" : all.Contains("DEFEAT") ? "DEFEAT" : "DONE";
                        if (outcome == "VICTORY") LastFightCash = WinCash(f, lines, done);
                        ReadFightWindow(f, done);
                        if (CollectFights) KeepFightPicture(f, outcome);
                        Press(done, 450);
                        string spoils = string.Join(" ", rewards).Trim();
                        return spoils.Length > 0 ? outcome + " (" + spoils + ")" : outcome;
                    }
                    var skip = lines.FirstOrDefault(l => Parse.Has(l.Text, "TAPTOSKIP"));
                    if (!skipped && skip != null)
                    {
                        sawWindow = windowUp = true;
                        skipped = true;
                        Press(skip.Text, skip.CenterX, skip.CenterY - 3 * skip.Box.Height, 150);
                        continue;
                    }

                    bool up = FightWindowIn(lines, f.Width);
                    bool? dim = up ? true : GameDimmed(f);
                    lastUp = up || dim != false;

                    bool gone = false;
                    if (!up && windowUp && !sawWindow && dim == false)
                    {
                        if (++goneLooks == 1) goneSince = Environment.TickCount;
                        gone = goneLooks >= 2 && Environment.TickCount - goneSince >= FightGoneMs;
                    }

                    if (gone && !lateLook)
                    {
                        lateLook = true;
                        Wait(1000);
                        bool back;
                        using (var g = Capture())
                        {
                            var again = Ocr.Read(g, PopupArea(g), PopupScale(g), Prep.None);
                            back = again.Any(l => Parse.Key(l.Text) == "DONE" || Parse.Has(l.Text, "TAPTOSKIP")) || FightWindowIn(again, g.Width) || GameDimmed(g) != false;
                        }
                        if (back) { goneLooks = 0; windowUp = true; continue; }
                    }
                    if (up) { windowUp = true; goneLooks = 0; }
                    else if (gone)
                    {
                        FightCalledOff = true;
                        FightGone = Frame.Marked(f.Bitmap, new Bitmap(f.Bitmap));
                        LastFightToast = ToastIn(f) ?? ReadToast(1500);

                        if (!Refused(LastFightToast)) LastFightToast = TopRightHospitalized(f) ?? LastFightToast;
                        if (Refused(LastFightToast)) LastFightRefusal = LastFightToast;
                        return null;
                    }
                    else if (dim != false) goneLooks = 0;

                    string toast = sawWindow ? null : ToastIn(f);

                    if (!sawWindow && dim == null && !Refused(toast)) toast = TopRightHospitalized(f) ?? toast;

                    else if (!sawWindow && !windowUp && !topRightRead && toast == null && Environment.TickCount - start > 1000)
                    {
                        topRightRead = true;
                        toast = TopRightHospitalized(f);
                    }
                    if (toast != null && (dim == false || Refused(toast))) LastFightToast = toast;
                    if (Refused(toast)) { LastFightRefusal = toast; return null; }
                }
                Wait(120);
            }
            FightWindowStuck = windowUp && lastUp;
            return null;
        }

        public OcrLine FindDepositAll(Frame f) { OcrLine w; return FindDepositAll(f, out w); }

        public OcrLine FindDepositAll(Frame f, out OcrLine withdraw)
        {
            withdraw = null;
            var area = PageArea(f);
            int s = PageScale(f);
            OcrLine card = null;
            foreach (var prep in new[] { Prep.None, Prep.WhiteText, Prep.DarkText })
            {
                var lines = Ocr.Read(f, area, s, prep);
                card = card ?? BankCard(lines);
                if (card == null) continue;
                foreach (var b in lines.Where(l => Parse.Key(l.Text) == "DEPOSITAII"))
                {
                    int h = Math.Max(8, b.Box.Height);
                    bool inCard = b.Box.Y > card.Box.Bottom && b.Box.X >= card.Box.X - 4 * h && b.Box.X < card.Box.Right;
                    var beside = lines.FirstOrDefault(w => Parse.Key(w.Text) == "WITHDRAWAII" && Math.Abs(w.CenterY - b.CenterY) <= h
                                                           && w.Box.X > b.Box.Right && w.Box.X - b.Box.Right < 2 * b.Box.Width);
                    if (inCard && beside != null) { withdraw = beside; return b; }
                }
            }
            return null;
        }

        static OcrLine BankCard(List<OcrLine> lines)
        {
            var title = BankTitle(lines);
            if (title != null) return title;
            var onHand = lines.FirstOrDefault(l => Parse.Key(l.Text) == "ONHAND");
            if (onHand == null) return null;
            int h = Math.Max(8, onHand.Box.Height);
            return lines.Any(l => Parse.Key(l.Text) == "BANKED" && l.Box.Y > onHand.Box.Bottom && l.Box.Y < onHand.Box.Bottom + 4 * h
                                  && Math.Abs(l.Box.X - onHand.Box.X) < 2 * h) ? onHand : null;
        }

        public double DepositCashBefore = -1;

        public string DepositAll(out int fee)
        {
            fee = -1;
            DepositCashBefore = depositCardBefore = -1;
            if (!OpenTab(Tab.Bank)) return null;
            OcrLine button;
            string feeLine;
            Header before;

            int look = 0;
            bool eventShut = false, onlineShut = false, rulingShut = false;
            while (true)
            {
                bool eventUp;
                using (var f = Capture())
                {
                    button = FindDepositAll(f); fee = ReadBankFee(f, out feeLine); before = ReadHeader(f);

                    if (button != null) depositCardBefore = BankCardAmount(f, true);

                    eventUp = button == null && !eventShut && !EventPopupX(f).IsEmpty;
                }
                if (eventUp)
                {
                    eventShut = true;
                    bool shut;
                    using (var f = Capture()) shut = CloseEventPopup(f);
                    if (shut) { Wait(700); continue; }
                }

                if (button == null && !onlineShut)
                {
                    onlineShut = true;
                    bool shut;
                    using (var f = Capture()) shut = ClosePlayersOnline(f);
                    if (shut) continue;
                }

                if (button == null && !rulingShut)
                {
                    rulingShut = true;
                    bool shut;
                    using (var f = Capture()) shut = CloseRulingFamily(f);
                    if (shut) { Wait(600); continue; }
                }

                if (button != null && (before.Cash < 0 || before.Banked < 0) && look < 4 && CloseTerritoryToasts()) { look++; continue; }
                if (button != null || ++look >= 4) break;
                Wait(600);
            }
            DepositCashBefore = before.Cash;
            double firstCard = depositCardBefore;
            if (button == null) { log("Bank screen not recognised"); Snapshot("bank not recognised", 60); return null; }

            CheckForPurchaseWindow();
            Press(button, 200);
            string said = DepositSeen(before);
            if (said == BankUnchanged || said == BankUnread) said = DepositLate(before) ?? said;
            said = BankCardSays(said);
            if (said != BankUnchanged) return said;

            OcrLine again;
            using (var f = Capture())
            {
                again = FindDepositAll(f); before = ReadHeader(f);

                if (again != null) depositCardBefore = BankCardAmount(f, true);
            }
            if (again == null || (before.Cash >= 0 && before.Cash < 1)) return BankRose(firstCard) ?? said;
            if (before.Cash > 0) DepositCashBefore = before.Cash;
            CheckForPurchaseWindow();
            Press(again, 200);
            said = DepositSeen(before);
            if (said == BankUnchanged || said == BankUnread) said = DepositLate(before) ?? said;
            said = BankCardSays(said);
            return said == BankUnchanged || said == BankUnread ? BankRose(firstCard) ?? said : said + " (pressed twice)";
        }

        string BankRose(double before)
        {
            if (before < 0) return null;
            for (int look = 0; look < 3; look++)
            {
                if (look > 0) Wait(500);
                double after;
                using (var f = Capture()) after = BankCardAmount(f, true);
                if (after >= before + 1000 && after - before <= Math.Max(before, 1e11))
                    return "the notification didn't show, the bank card says " + SafehouseInfo.Money(after) + " banked, " + SafehouseInfo.Money(after - before) + " more";
            }
            return null;
        }

        string BankCardSays(string said)
        {
            if (said != BankUnread) return said;
            double onHand;
            using (var f = Capture()) onHand = BankCardOnHand(f);
            if (onHand < 1000) return said;
            CloseTerritoryToasts();
            return BankUnchanged;
        }

        string DepositLate(Header before)
        {
            string toast = ReadToast(2500, IsBankToast, true);
            if (toast != null && toast.Trim().Length > 0) return toast.Trim() + " (shown late)";
            double onHand, banked = -1;
            double was = before != null ? before.Cash : -1;
            using (var f = Capture())
            {

                toast = DepositedToast(f);
                if (toast != null) return toast + " (shown late)";
                onHand = BankCardOnHand(f);

                if (depositCardBefore >= 0 && was > 0) banked = BankCardAmount(f, true);
            }
            if (DepositShown(depositCardBefore, banked, was))
                return "the notification didn't show, the bank card says " + SafehouseInfo.Money(banked) + " banked, " + SafehouseInfo.Money(banked - depositCardBefore) + " more";
            if (onHand < 0) return null;
            if (onHand < 1000 || (was > 0 && onHand < was / 6))
                return "the notification didn't show, the bank card says " + SafehouseInfo.Money(onHand) + " on hand";
            return null;
        }

        string BankToast() { return ReadToast(2000, IsBankToast, true); }

        internal const string ByCard = "the bank card says ";

        string DepositSeen(Header before)
        {
            int end = Environment.TickCount + 2000;
            bool card = depositCardBefore >= 0 && DepositCashBefore > 0;
            do
            {
                using (var f = Capture())
                {
                    string t = ToastIn(f);
                    if (!string.IsNullOrWhiteSpace(t) && IsBankToast(t)) return t;
                    if (t != null) { string under = StackedToast(f, IsBankToast); if (under != null) return under; }
                    if (card)
                    {
                        double after = BankCardAmount(f, true);

                        if (DepositShown(depositCardBefore, after, DepositCashBefore))
                            return ByCard + SafehouseInfo.Money(after) + " banked, " + SafehouseInfo.Money(after - depositCardBefore) + " more";
                    }
                }
                Wait(150);
            } while (end - Environment.TickCount > 0);
            return BankMoved(before, false);
        }

        public static bool IsBankToast(string t)
        {
            return Regex.IsMatch(t ?? "", @"ba\s?n\s?k|d\s?e\s?p\s?[o0]\s?s|withdr|fee\s*\)", RegexOptions.IgnoreCase);
        }

        public const string BankUnchanged = "(the top bar shows no change)", BankUnread = "(no notification, and the top bar didn't read)";

        public const string BankHidden = "(Roblox's own title bar hides the top bar, so it can't be checked)";

        double BankCardOnHand(Frame f) { return BankCardAmount(f, false); }

        internal double BankCardAmount(Frame f, bool banked)
        {
            var lines = Ocr.Read(f, PageArea(f), PageScale(f), Prep.None);
            var title = BankTitle(lines);
            var label = lines.FirstOrDefault(l => Parse.Key(l.Text) == (banked ? "BANKED" : "ONHAND"));
            if (title == null || label == null) return -1;
            int h = Math.Max(8, label.Box.Height);

            int right = Math.Max(title.Box.X + title.Box.Width * 2 + 2 * h, GreenEnd(f, label, PageArea(f).Right) + h);
            var row = Rectangle.FromLTRB(label.Box.Right + 2 * h, label.Box.Y - 2 * h, Math.Min(f.Width - 1, right), label.Box.Bottom + 2 * h);

            var own = banked ? Rectangle.FromLTRB(label.Box.Right + 2 * h, label.CenterY - h, row.Right, label.CenterY + 2 * h) : row;

            var under = banked ? null : lines.FirstOrDefault(l => Parse.Key(l.Text) == "BANKED" && l.Box.Y > label.CenterY);
            if (under != null && under.Box.Y - 2 < own.Bottom) own = Rectangle.FromLTRB(own.Left, own.Top, own.Right, Math.Max(label.Box.Bottom + 2, under.Box.Y - 2));
            var lone = Rectangle.FromLTRB(label.Box.Right + 2 * h, label.CenterY - h * 8 / 5, row.Right, label.CenterY + h * 8 / 5);
            double read = CardMoney(f, own, lone, banked);

            if (read >= 100000 && !Bridge.On)
            {
                var ink = GreenBox(f, Rectangle.FromLTRB(label.Box.Right + h, label.CenterY - h * 8 / 5, Math.Max(label.Box.Right + 2 * h, right), label.CenterY + h * 8 / 5));
                if (ink.Width > 1.3 * h * ("$" + read.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)).Length) read = -1;
            }
            if (read >= 0 || !Ocr.Big(f)) return read;

            var both = Rectangle.Intersect(Rectangle.Union(own, lone), new Rectangle(0, 0, f.Width, f.Height));
            if (both.Width < 8 || both.Height < 8) return -1;
            foreach (double by in new[] { Ocr.Bigger(f), Ocr.Bigger(f) * 1.5 })
            {
                Func<Rectangle, Rectangle> at = r => new Rectangle((int)((r.X - both.X) / by), (int)((r.Y - both.Y) / by), (int)Math.Ceiling(r.Width / by), (int)Math.Ceiling(r.Height / by));
                using (var small = Shrunk(f, both, by)) read = small == null ? -1 : CardMoney(small, at(own), at(lone), banked);
                if (read >= 0) return read;
            }
            return -1;
        }

        internal static OcrLine BankTitle(List<OcrLine> lines)
        {
            var whole = lines.FirstOrDefault(l => { string k = Parse.Key(l.Text); return k.Contains("NATIONAIBANK") || View.Distance(k, "FIRSTNATIONAIBANK") <= 3 || k.StartsWith("FIRST") && k.EndsWith("BANK"); });
            if (whole != null) return whole;
            foreach (var a in lines.Where(l => Parse.Key(l.Text).StartsWith("FIRST")))
            {
                var b = lines.FirstOrDefault(l => Parse.Key(l.Text).EndsWith("BANK") && l.Box.X > a.Box.Right && Math.Abs(l.CenterY - a.CenterY) < a.Box.Height / 2 && l.Box.X - a.Box.Right < 9 * a.Box.Height);
                if (b != null) return new OcrLine { Text = a.Text + " " + b.Text, Box = Rectangle.Union(a.Box, b.Box) };
            }
            return null;
        }

        static int GreenEnd(Frame f, OcrLine label, int limit)
        {
            int h = Math.Max(8, label.Box.Height), top = Math.Max(0, label.CenterY - h / 2), bottom = Math.Min(f.Height, label.CenterY + h / 2 + 1);
            limit = Math.Min(limit, f.Width);
            int end = -1, gap = 0;
            for (int x = label.Box.Right + h; x < limit; x++)
            {
                bool green = false;
                for (int y = top; y < bottom && !green; y++)
                {
                    var c = f.Pixel(x, y);
                    green = c.G >= 100 && c.G - c.R >= 30 && c.G - c.B >= 30;
                }
                if (green) { end = x; gap = 0; }
                else if (end >= 0 && ++gap > 3 * h) break;
            }
            return end;
        }

        static double CardMoney(Frame f, Rectangle own, Rectangle lone, bool banked)
        {
            double v;
            if (banked)
            {

                foreach (var t in new[] { Tuple.Create(2, Prep.Contrast), Tuple.Create(1, Prep.Contrast), Tuple.Create(2, Prep.None), Tuple.Create(3, Prep.Contrast), Tuple.Create(1, Prep.None) })
                {
                    var m = Regex.Match(Ocr.ReadText(f, own, t.Item1, t.Item2), @"\$\s?\d{1,3}(?:\s?,\s?\d{3})+(?![\d,.])");
                    if (m.Success && Parse.Money(m.Value.Replace(" ", ""), out v)) return v;
                }
                double read = ReadLoneMoney(f, lone);

                return read >= 0 ? read : ReadSpacedMoney(f, lone);
            }
            foreach (int s in new[] { 2, 1, 3 })
                foreach (var prep in new[] { Prep.None, Prep.Contrast, Prep.DarkText })
                    if (Parse.Money(string.Join(" ", Ocr.Read(f, own, s, prep).Select(l => l.Text)), out v)) return v;

            double lone2 = ReadLoneMoney(f, lone);
            return lone2 >= 0 ? lone2 : ReadSpacedMoney(f, lone);
        }

        static Frame Shrunk(Frame f, Rectangle area, double by)
        {
            try
            {
                var bmp = new Bitmap(Math.Max(1, (int)Math.Ceiling(area.Width / by)), Math.Max(1, (int)Math.Ceiling(area.Height / by)), System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(f.Bitmap, new Rectangle(0, 0, bmp.Width, bmp.Height), area, GraphicsUnit.Pixel);
                }
                return new Frame(bmp);
            }
            catch (ArgumentException) { return null; }
            catch (OutOfMemoryException) { return null; }
        }

        internal static string DepositedToast(Frame f)
        {
            var area = Rectangle.FromLTRB(f.Width * 60 / 100, 0, f.Width - 2, f.Height / 4);
            int s = View.ScaleFor(f, 14, 14.0 * f.Height / 1009);
            foreach (var prep in new[] { Prep.None, Prep.WhiteText })
            {
                var l = Ocr.Read(f, area, s, prep).FirstOrDefault(x => Parse.Has(x.Text, "DEPOSITED") && Regex.IsMatch(x.Text, @"\$\s?\d") && IsBankToast(x.Text));
                if (l != null) return Regex.Replace(l.Text, @"\s+", " ").Trim();
            }
            return null;
        }

        double depositCardBefore = -1;

        string BankMoved(Header before, bool withdraw)
        {
            string moved = BankMovedTopBar(before, withdraw);
            if (withdraw || (moved != BankUnchanged && moved != BankUnread) || depositCardBefore < 0 || DepositCashBefore <= 0) return moved;

            double after;
            using (var f = Capture()) after = BankCardAmount(f, true);
            if (DepositShown(depositCardBefore, after, DepositCashBefore))
                return "the notification didn't show, the bank card says " + SafehouseInfo.Money(after) + " banked, " + SafehouseInfo.Money(after - depositCardBefore) + " more";
            return moved;
        }

        internal static bool DepositShown(double before, double after, double cash)
        {
            if (before < 0 || after < 0 || cash <= 0) return false;
            double up = after - before;
            return up >= cash * 0.5 && up <= cash * 1.5 + 1000;
        }

        string BankMovedTopBar(Header before, bool withdraw)
        {
            if (!withdraw && RobloxBar)
            {

                double onHand;
                using (var f = Capture()) onHand = BankCardOnHand(f);
                return onHand >= 0 && onHand < 1000 ? "the notification didn't show, the bank card says " + SafehouseInfo.Money(onHand) + " on hand" : BankHidden;
            }
            if (before == null || before.Cash < 0 || before.Banked < 0) return BankUnread;
            if (!withdraw && before.Cash < 1) return null;
            bool read = false;
            for (int look = 0; look < 4; look++)
            {
                if (look > 0) Wait(400);
                Header h;
                using (var f = Capture()) h = ReadHeader(f);
                if (h.Cash < 0 || h.Banked < 0) continue;
                read = true;

                bool moved = withdraw ? h.Banked < before.Banked * 0.01 + 1 && h.Cash > before.Cash
                                      : h.Banked > before.Banked && (h.Cash < before.Cash * 0.05 + 1 || h.Banked - before.Banked >= before.Cash * 0.85);
                if (moved) return (withdraw ? "no notification, " : "the notification didn't show, ") + SafehouseInfo.Money(h.Cash) + " on hand and " + SafehouseInfo.Money(h.Banked) + " banked now";
            }
            return read ? BankUnchanged : BankUnread;
        }

        DateTime withdrawSaid = DateTime.MinValue;

        public string WithdrawAll()
        {
            if (!OpenTab(Tab.Bank)) return null;
            OcrLine deposit, withdraw;
            int fee;
            string feeLine;
            Header before;

            for (int look = 0; ; look++)
            {
                using (var f = Capture()) { deposit = FindDepositAll(f, out withdraw); fee = ReadBankFee(f, out feeLine); before = ReadHeader(f); }
                if ((deposit != null && withdraw != null && fee >= 0) || look >= 3) break;
                Wait(600);
            }
            if (deposit == null || withdraw == null || fee < 0 || Parse.Key(withdraw.Text) != "WITHDRAWAII")
            {

                if (DateTime.UtcNow >= withdrawSaid.AddHours(1))
                {
                    withdrawSaid = DateTime.UtcNow;
                    log("Bank: WITHDRAW ALL wasn't pressed - " + (deposit == null ? "the bank card's DEPOSIT ALL didn't read" : withdraw == null || Parse.Key(withdraw.Text) != "WITHDRAWAII" ? "WITHDRAW ALL beside it didn't read" : "its fee line didn't read"));
                }
                Snapshot("bank withdraw not read", 60);
                return null;
            }
            CheckForPurchaseWindow();
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(withdraw.Text);
            Click(withdraw.CenterX, withdraw.CenterY, 200);
            return BankToast() ?? BankMoved(before, true);
        }

        public sealed class BankAmountBox
        {
            public OcrLine DepositAll, WithdrawAll, Deposit, Withdraw;
            public Rectangle Box;
            public string Why;

            public Point At { get { return new Point(Box.Right - Box.Height / 2, Box.Y + Box.Height / 2); } }
        }

        public BankAmountBox ReadAmountBox(Frame f)
        {
            var r = new BankAmountBox();
            OcrLine wAll;
            var dAll = FindDepositAll(f, out wAll);
            if (dAll == null || wAll == null) { r.Why = "the bank card's DEPOSIT ALL and WITHDRAW ALL didn't read"; return r; }
            r.DepositAll = dAll;
            r.WithdrawAll = wAll;
            var area = PageArea(f);
            int s = PageScale(f);

            var reads = new List<List<OcrLine>>();
            foreach (int zoom in new[] { s, 1, 3 }.Distinct())
            {
                foreach (var prep in new[] { Prep.None, Prep.DarkText, Prep.WhiteText })
                {
                    reads.Add(Ocr.Read(f, area, zoom, prep));
                    if (PairAmountButtons(dAll, wAll, reads, out r.Deposit, out r.Withdraw)) break;
                }
                if (r.Withdraw != null) break;
            }
            if (r.Withdraw == null) { r.Why = "DEPOSIT and WITHDRAW over DEPOSIT ALL and WITHDRAW ALL didn't read"; return r; }
            r.Box = AmountBoxOver(r.Deposit, r.Withdraw, dAll);
            if (r.Box.Width < 20 || r.Box.Height < 8 || !new Rectangle(0, 0, f.Width, f.Height).Contains(r.Box)) return new BankAmountBox { Why = "the Amount box fell outside the picture" };
            return r;
        }

        internal static bool PairAmountButtons(OcrLine dAll, OcrLine wAll, List<List<OcrLine>> reads, out OcrLine dep, out OcrLine wd)
        {
            dep = wd = null;
            var all = reads.SelectMany(l => l).ToList();
            foreach (var d in all.Where(l => Parse.Key(l.Text) == "DEPOSIT"))
                foreach (var w in all.Where(l => Parse.Key(l.Text) == "WITHDRAW"))
                    if (AmountButtonsWhy(dAll, wAll, d, w) == null) { dep = d; wd = w; return true; }
            return false;
        }

        internal static string AmountButtonsWhy(OcrLine dAll, OcrLine wAll, OcrLine dep, OcrLine wd)
        {
            if (dAll == null || wAll == null || dep == null || wd == null) return "not read";
            if (Parse.Key(dAll.Text) != "DEPOSITAII" || Parse.Key(wAll.Text) != "WITHDRAWAII") return "not the card's ALL buttons";
            if (Parse.Key(dep.Text) != "DEPOSIT" || Parse.Key(wd.Text) != "WITHDRAW") return "not exactly DEPOSIT and WITHDRAW";
            int h = Math.Max(8, dAll.Box.Height);
            int dy = dAll.CenterY - dep.CenterY, wy = wAll.CenterY - wd.CenterY;
            if (dy < 2 * h || dy > 6 * h || Math.Abs(wy - dy) > h) return "not a row above the ALL buttons";
            if (Math.Abs(dep.CenterY - wd.CenterY) > h || wd.Box.X <= dep.Box.Right) return "not side by side";
            if (Math.Abs(dep.CenterX - dAll.CenterX) > dAll.Box.Width / 2 || Math.Abs(wd.CenterX - wAll.CenterX) > wAll.Box.Width / 2) return "not over their ALL buttons";
            return null;
        }

        internal static Rectangle AmountBoxOver(OcrLine dep, OcrLine wd, OcrLine dAll)
        {
            int dy = dAll.CenterY - dep.CenterY;
            return Rectangle.FromLTRB(dep.Box.X - dy / 2, dep.CenterY - dy * 16 / 10, wd.Box.Right + dy / 2, dep.CenterY - dy * 7 / 10);
        }

        List<string> AmountBoxReads(Frame f, Rectangle box)
        {
            var reads = new List<string>();
            foreach (int s in new[] { 2, 3 })
                foreach (var prep in new[] { Prep.None, Prep.DarkText, Prep.GreyText, Prep.WhiteText, Prep.Contrast })
                {
                    string t = string.Join(" ", Ocr.Read(f, box, s, prep).Select(l => l.Text)).Trim();
                    if (t.Length > 0) reads.Add(t);
                }
            if (!reads.Any(t => AmountNumber(t) >= 0)) reads.AddRange(AmountLoneReads(f, box));

            else if (reads.Count(t => { long n = AmountNumber(t); return n >= 10 && n % 10 == 1; }) >= 2)
            {

                var clean = AmountCursorless(f, box);
                if (clean.Count >= 3 && AmountNumber(clean[0]) >= 0 && clean.All(t => AmountNumber(t) == AmountNumber(clean[0]))) return clean;
                reads.AddRange(clean);
            }
            return reads;
        }

        internal static List<string> AmountCursorless(Frame f, Rectangle box)
        {
            var reads = new List<string>();
            var r = Rectangle.Intersect(box, new Rectangle(0, 0, f.Width, f.Height));
            if (r.Width <= 0 || r.Height <= 0) return reads;
            var cols = new List<int[]>();
            for (int x = r.Left; x < r.Right; x++)
            {
                int top = -1, bottom = -1;
                for (int y = r.Top; y < r.Bottom; y++) { var c = f.Pixel(x, y); if ((c.R + c.G + c.B) / 3 >= 120) { if (top < 0) top = y; bottom = y; } }
                if (top >= 0) cols.Add(new[] { x, top, bottom });
            }
            for (int w = 1; w <= 3 && cols.Count > w + 5; w++)
            {
                var cur = cols.Skip(cols.Count - w).ToList();
                var rest = cols.Take(cols.Count - w).ToList();
                int over = rest.Min(o => o[1]), under = rest.Max(o => o[2]);
                if (!cur.All(c => c[1] < over && c[2] > under && c[2] - c[1] >= under - over + 3)) continue;
                int keep = rest[rest.Count - 1][0] + 2 - r.Left;
                var bmp = new Bitmap(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(f.Pixel(r.Left + 1, r.Top + 1));
                    g.DrawImage(f.Bitmap, new Rectangle(0, 0, keep, r.Height), new Rectangle(r.Left, r.Top, keep, r.Height), GraphicsUnit.Pixel);
                }
                using (var clean = new Frame(bmp))
                    foreach (int s in new[] { 2, 3 })
                        foreach (var prep in new[] { Prep.None, Prep.DarkText, Prep.WhiteText, Prep.Contrast })
                        {
                            string t = string.Join(" ", Ocr.Read(clean, new Rectangle(0, 0, r.Width, r.Height), s, prep).Select(l => l.Text)).Trim();
                            if (t.Length > 0) reads.Add(t);
                        }
                break;
            }
            return reads;
        }

        internal static List<string> AmountLoneReads(Frame f, Rectangle box)
        {
            var reads = new List<string>();
            var r = Rectangle.Intersect(box, new Rectangle(0, 0, f.Width, f.Height));
            if (r.Width <= 0 || r.Height <= 0) return reads;
            Func<int, int, bool> lit = (x, y) => { var c = f.Pixel(x, y); return (c.R + c.G + c.B) / 3 >= 120; };

            var cols = new List<int[]>();
            for (int x = r.Left; x < r.Right; x++)
            {
                int top = -1, bottom = -1;
                for (int y = r.Top; y < r.Bottom; y++) if (lit(x, y)) { if (top < 0) top = y; bottom = y; }
                if (top >= 0) cols.Add(new[] { x, top, bottom });
            }

            for (int w = 1; w <= 2 && cols.Count > w; w++)
            {
                var cur = cols.Skip(cols.Count - w).ToList();
                var rest = cols.Take(cols.Count - w).ToList();
                if (cur[0][0] - rest[rest.Count - 1][0] <= 3 && cur.All(c => c[1] < rest.Min(o => o[1]) - 1 && c[2] > rest.Max(o => o[2]) + 1)) { cols = rest; break; }
            }
            if (cols.Count == 0) return reads;
            int x0 = cols[0][0], x1 = cols[cols.Count - 1][0], y0 = cols.Min(c => c[1]), y1 = cols.Max(c => c[2]);
            if (x1 - x0 > 4 * r.Height || x1 - x0 < 3) return reads;
            if (y1 - y0 < r.Height / 4) return reads;

            int m = Math.Max(4, y1 - y0 + 1);
            var face = f.Pixel(r.Left + 1, r.Top + 1);
            var bmp = new Bitmap(x1 - x0 + 1 + 2 * m, y1 - y0 + 1 + 2 * m, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(face);
                g.DrawImage(f.Bitmap, new Rectangle(m, m, x1 - x0 + 1, y1 - y0 + 1), Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1), GraphicsUnit.Pixel);
            }
            using (var alone = new Frame(bmp))
                foreach (int copies in new[] { 2, 3 })
                {
                    int n = ReadLoneNumber(alone, new Rectangle(m, m, x1 - x0 + 1, y1 - y0 + 1), new[] { copies });
                    if (n >= 0) reads.Add(n.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            return reads;
        }

        internal static bool AmountWord(string t) { return View.Distance(Parse.Key(t).Replace("RN", "M"), "AMOUNT") <= 1; }

        internal static bool AmountBoxKnown(List<string> reads) { return reads.Count == 0 || reads.Any(t => AmountWord(t) || AmountNumber(t) >= 0 || AmountShort(t)); }

        internal static long AmountNumber(string t)
        {
            string s = Regex.Replace(t ?? "", @"[\s,]", "");
            if (s.StartsWith("$")) s = s.Substring(1);
            if (s.Length > 1 && "|Il!".IndexOf(s[s.Length - 1]) >= 0) s = s.Substring(0, s.Length - 1);
            long n;
            return Regex.IsMatch(s, "^[0-9]{1,15}$") && long.TryParse(s, out n) ? n : -1;
        }

        internal static bool AmountShort(string t) { return Regex.IsMatch(Regex.Replace(Regex.Replace(t ?? "", @"[\s,]", ""), @"[Il|]", "1"), @"^\$?[0-9]+(\.[0-9]+)?[kKmMbBtT]$"); }

        internal static bool AmountShows(List<string> reads, long want)
        {
            string w = want.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var nums = reads.Select(AmountNumber).Where(n => n >= 0).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();
            Func<string, bool> piece = n =>
            {
                if (n.Length >= w.Length) return false;
                int at = 0;
                foreach (char c in n) { at = w.IndexOf(c, at); if (at < 0) return false; at++; }
                return true;
            };
            Func<string, bool> nearly = n => n.Length == w.Length && n != w && Enumerable.Range(0, w.Length).Count(i => n[i] != w[i]) <= 2;

            Func<string, bool> nines = n => n.Length == w.Length && n != w && Enumerable.Range(0, w.Length).All(i => n[i] == w[i] || (n[i] == '9' && w[i] == '0'));

            Func<string, bool> piece9 = n => !piece(n) && n.Contains('9') && piece(n.Replace('9', '0'));
            nums.RemoveAll(n => n == w + "1");
            int exact = nums.Count(n => n == w), near = nums.Count(nearly), nine = nums.Count(nines);
            bool nearOk = exact >= 3 && exact > near, nineOk = exact > nine;
            return exact >= 2 && nums.All(n => n == w || piece(n) || (nearOk && nearly(n)) || (nineOk && (nines(n) || piece9(n))));
        }

        public string WithdrawAmount(long amount, out string why, out bool seen)
        {
            why = null;
            seen = false;
            if (amount < 1) { why = "no amount"; return null; }
            if (!OpenTab(Tab.Bank)) { why = "the Bank didn't open"; return null; }
            BankAmountBox box = null;
            List<string> reads = null;
            int fee = -1;
            string feeLine;
            Header before = null;
            double cardBanked = -1;
            for (int look = 0; ; look++)
            {
                using (var f = Capture())
                {
                    box = ReadAmountBox(f);
                    fee = ReadBankFee(f, out feeLine);
                    before = ReadHeader(f);
                    if (box.Why == null) reads = AmountBoxReads(f, box.Box);
                    if (cardBanked < 0) cardBanked = BankCardAmount(f, true);
                }
                if ((box.Why == null && fee >= 0) || look >= 2) break;
                Wait(600);
            }
            if (box.Why != null) { why = box.Why; return null; }
            if (fee < 0) { why = "its fee line didn't read"; return null; }

            if (CardTooLow(cardBanked, amount)) { why = "the bank card shows only " + SafehouseInfo.Money(cardBanked) + " banked"; return null; }

            if (!AmountBoxKnown(reads)) { why = "the Amount box didn't read (\"" + reads[0] + "\")"; return null; }
            if (OnlyNavigate) RefuseInCheck("Amount");
            CheckForPurchaseWindow();
            NotDisconnected();

            var at = box.At;
            Click(at.X, at.Y, 300);
            Check();
            Win.TypeKeys(new string('\b', 20) + amount.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Wait(300);

            BankAmountBox again;
            using (var f = Capture())
            {
                again = ReadAmountBox(f);
                reads = again.Why == null ? AmountBoxReads(f, again.Box) : new List<string>();
            }
            if (again.Why != null)
            {

                bool closed;
                using (var f = Capture()) closed = CloseEventPopup(f);
                if (closed)
                {
                    Wait(400);
                    using (var f = Capture())
                    {
                        again = ReadAmountBox(f);
                        reads = again.Why == null ? AmountBoxReads(f, again.Box) : new List<string>();
                    }
                }

                for (int look = 0; look < 2 && again.Why != null; look++)
                {
                    Wait(500);
                    using (var f = Capture())
                    {
                        again = ReadAmountBox(f);
                        reads = again.Why == null ? AmountBoxReads(f, again.Box) : new List<string>();
                    }
                }
                if (again.Why != null) { why = "the card didn't read again after typing (" + again.Why + ")"; return null; }
            }
            int h = Math.Max(8, box.Withdraw.Box.Height);
            if (Math.Abs(again.Withdraw.CenterX - box.Withdraw.CenterX) > h || Math.Abs(again.Withdraw.CenterY - box.Withdraw.CenterY) > h)
            { why = "WITHDRAW moved after typing"; return null; }
            if (!AmountShows(reads, amount))
            {

                var off = AmountOffSpot(again);
                CheckForPurchaseWindow();
                NotDisconnected();
                Click(off.X, off.Y, 300);
                Check();
                Wait(300);
                var after = new List<string>();
                using (var f = Capture())
                {
                    var third = ReadAmountBox(f);
                    if (third.Why == null && Math.Abs(third.Withdraw.CenterX - again.Withdraw.CenterX) <= h && Math.Abs(third.Withdraw.CenterY - again.Withdraw.CenterY) <= h)
                    {
                        after = AmountBoxReads(f, third.Box);
                        if (AmountShows(after, amount)) { again = third; reads = after; }
                    }
                }
            }

            if (!AmountShows(reads, amount) && AnotherNumber(reads, amount))
            {
                CheckForPurchaseWindow();
                NotDisconnected();
                Click(at.X, at.Y, 300);
                Check();
                Win.TypeKeys(new string('\b', 20) + amount.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Wait(500);
                using (var f = Capture())
                {
                    var third = ReadAmountBox(f);
                    if (third.Why == null && Math.Abs(third.Withdraw.CenterX - again.Withdraw.CenterX) <= h && Math.Abs(third.Withdraw.CenterY - again.Withdraw.CenterY) <= h)
                    {
                        again = third;
                        reads = AmountBoxReads(f, third.Box);
                    }
                }
            }
            if (!AmountShows(reads, amount))
            {
                why = "the Amount box read " + (reads.Count > 0 ? "\"" + string.Join("\" / \"", reads.Distinct().Take(3)) + "\"" : "nothing") + ", not " + amount;
                return null;
            }
            var withdraw = again.Withdraw;
            if (Parse.Key(withdraw.Text) != "WITHDRAW") throw new NeverPressException(withdraw.Text, "not the bank card's WITHDRAW");
            CheckForPurchaseWindow();
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(withdraw.Text);
            Click(withdraw.CenterX, withdraw.CenterY, 200);
            string toast = BankToast();
            string moved = AmountMoved(before, amount, out seen);

            if (!seen) { string card = WithdrawCardSays(cardBanked, amount); if (card != null) { seen = true; moved = card; } }
            if (!seen && toast != null && moved == BankUnread) seen = true;
            return toast != null ? toast.Trim() + (seen && moved != BankUnread ? " - " + moved : "") : moved;
        }

        internal static bool AnotherNumber(List<string> reads, long amount)
        {
            var whole = reads.Select(r => (r ?? "").Replace(" ", "")).Where(r => Regex.IsMatch(r, @"^[0-9]{3,16}$")).ToList();
            return whole.Count >= 2 && whole.Distinct().Count() == 1 && whole[0] != amount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        internal static Point AmountOffSpot(BankAmountBox b)
        {
            int dy = b.DepositAll.CenterY - b.Deposit.CenterY;
            return new Point((b.DepositAll.CenterX + b.WithdrawAll.CenterX) / 2, b.DepositAll.CenterY + dy * 13 / 10);
        }

        internal static bool CardTooLow(double cardBanked, long amount) { return cardBanked >= 0 && cardBanked < amount; }

        string WithdrawCardSays(double cardBefore, long amount)
        {
            if (cardBefore < 0) return null;
            for (int look = 0; look < 3; look++)
            {
                if (look > 0) Wait(500);
                double after;
                using (var f = Capture()) after = BankCardAmount(f, true);
                if (WithdrawShown(cardBefore, after, amount))
                    return "the bank card says " + SafehouseInfo.Money(after) + " banked, " + SafehouseInfo.Money(cardBefore - after) + " less";
            }
            return null;
        }

        internal static bool WithdrawShown(double before, double after, long amount)
        {
            if (before < 0 || after < 0 || amount <= 0) return false;
            double down = before - after;
            return down >= amount * 0.5 && down <= amount * 1.5 + 1000;
        }

        string AmountMoved(Header before, long amount, out bool seen)
        {
            seen = false;
            if (before == null || before.Cash < 0 || before.Banked < 0) return BankUnread;
            bool read = false;
            for (int look = 0; look < 4; look++)
            {
                if (look > 0) Wait(400);
                Header h;
                using (var f = Capture()) h = ReadHeader(f);
                if (h.Cash < 0 || h.Banked < 0) continue;
                read = true;
                if (h.Cash - before.Cash >= amount * 0.5 || before.Banked - h.Banked >= amount * 0.5)
                {
                    seen = true;
                    return SafehouseInfo.Money(h.Cash) + " on hand and " + SafehouseInfo.Money(h.Banked) + " banked now";
                }
            }
            return read ? BankUnchanged : BankUnread;
        }

        static bool IsStartButton(string t) { string k = Parse.Key(t); return k == "START" || k == "IOCKED"; }

        List<KeyValuePair<OcrLine, OcrLine>> OpListRows(List<OcrLine> lines, int listBottom = int.MaxValue)
        {
            var rows = new List<KeyValuePair<OcrLine, OcrLine>>();
            foreach (var b in lines.Where(l => IsStartButton(l.Text)))
            {

                bool cut = Parse.Key(b.Text) == "START" && b.Box.Bottom + 3 * b.Box.Height > listBottom;
                if (!cut && !lines.Any(u => u.CenterY > b.Box.Bottom && u.CenterY < b.Box.Bottom + 2.5 * b.Box.Height && Math.Abs(u.CenterX - b.CenterX) < 4 * b.Box.Height
                                    && (Parse.Has(u.Text, "UP FRONT") || Parse.Has(u.Text, "REQUIRES")))) continue;

                var name = lines.Where(l => l.Box.Right < b.Box.X - 4 * b.Box.Height && Math.Abs(l.CenterY - b.CenterY) < 1.6 * b.Box.Height
                                            && (!Bridge.On || l.CenterY < b.CenterY + 0.6 * b.Box.Height)
                                            && !l.Text.Contains(":") && !l.Text.Contains("$") && Regex.Matches(l.Text, "[A-Za-z]").Count >= 6
                                            && !IsStartButton(l.Text))
                                .OrderByDescending(l => l.Box.X).FirstOrDefault();

                if (name == null)
                    name = lines.Where(l => l.Box.Right < b.Box.X && l.CenterY < b.Box.Y && l.CenterY > b.CenterY - 5.5 * b.Box.Height
                                            && !l.Text.Contains(":") && !l.Text.Contains("$") && !Parse.Has(l.Text, "XP") && Regex.Matches(l.Text, "[A-Za-z]").Count >= 6)
                                .OrderByDescending(l => l.Box.X).FirstOrDefault();
                if (name != null) rows.Add(new KeyValuePair<OcrLine, OcrLine>(name, b));
            }
            return rows;
        }

        public List<OpSlot> OpSlotsNow()
        {
            List<OpSlot> slots;
            using (var f = Capture()) slots = ReadOpSlots(f);
            if (!slots.Any(s => RulingInSlot(s.Name)) || !CloseRulingOverPage()) return slots;
            using (var f = Capture()) return ReadOpSlots(f);
        }

        internal static bool RulingInSlot(string name)
        {
            string k = Parse.Key(name ?? "");
            return IsRulingWords(k) || new[] { "TOOK THE", "VIEW DECREES", "TERRITORY SCORE" }.Any(w => k.Contains(Parse.Key(w)));
        }

        public List<OpSlot> ReadOpSlots(Frame f)
        {
            var p = PageArea(f);
            var lines = Ocr.Read(f, p, PageScale(f), Prep.None);
            var list = OpListRows(lines);
            int listTop = list.Count > 0 ? list.Min(r => r.Key.Box.Y) - 4 : p.Bottom;

            var listWords = lines.Where(l => Parse.Has(l.Text, "POSSIBLE REWARDS") || Parse.Has(l.Text, "UP FRONT") || Parse.Has(l.Text, "REQUIRES")).ToList();
            if (listWords.Count > 0) listTop = Math.Min(listTop, listWords.Min(l => l.Box.Y) - 4);

            int slotFoot = lines.Where(l => { string k = Parse.Key(l.Text); return k.Contains("FINISH") || k.Contains("CANCEI") || k.StartsWith("COIIECT") || k == "OPENSIOT"; })
                                .Select(l => l.Box.Bottom).DefaultIfEmpty(0).Max();
            foreach (var u in listWords.Where(l => Parse.Has(l.Text, "UP FRONT") || Parse.Has(l.Text, "REQUIRES")))
            {
                int uh = Math.Max(8, u.Box.Height);
                var name = lines.Where(l => l.Box.Right < u.Box.X && l.CenterY < u.Box.Y && l.CenterY > u.CenterY - 5 * uh && l.Box.Y > slotFoot
                                            && !l.Text.Contains(":") && !l.Text.Contains("$") && !Parse.Has(l.Text, "XP") && Regex.Matches(l.Text, "[A-Za-z]").Count >= 6
                                            && KnownOp(l.Text) != null)
                                .OrderBy(l => l.Box.Y).FirstOrDefault();
                if (name != null) listTop = Math.Min(listTop, name.Box.Y - 4);
            }

            var head = lines.Where(l => Parse.Key(l.Text) == "OPERATIONS" || Parse.Key(l.Text) == "PERATIONS").OrderBy(l => l.Box.Y).FirstOrDefault();
            var top = SplitSlotTitles(f, lines.Where(l => l.Box.Bottom < listTop && (head == null || l.CenterY > head.Box.Bottom)).ToList(), p);

            var titles = top.Where(l =>
            {
                string k = Parse.Key(l.Text);
                if (k == "OPENSIOT" || k == "IOCKED") return true;

                if (slotFoot > 0 && l.Box.Y > slotFoot) return false;

                if (k.Contains("PERATION") || k.Contains("OFFIINE") || k == "READY" || k.Contains("FINISH") || k.Contains("CANCEI") || k.Contains("COIIECT") || k.Contains("GAMEPASS") || k.StartsWith("UNIOCK")) return false;

                if (k.EndsWith("IEFT") && KnownOp(l.Text) == null) return false;

                return KnownOp(l.Text) != null || OpNameStart(l.Text) || (Regex.Matches(l.Text, "[A-Za-z]").Count >= 8 && !l.Text.Contains("$") && !Parse.Has(l.Text, "XP") && !l.Text.Contains(":"));
            }).OrderBy(l => l.Box.Y).ToList();

            var grid = new List<List<OcrLine>>();
            double column = p.Width / 4.1;
            foreach (var t in titles)
            {
                var row = grid.FirstOrDefault(r =>
                {
                    int dy = Math.Abs(r[0].CenterY - t.CenterY);
                    return dy < 4 * t.Box.Height || (dy < 8 * t.Box.Height && r.All(o => Math.Abs(o.CenterX - t.CenterX) > column / 2));
                });
                if (row == null) grid.Add(row = new List<OcrLine>());
                row.Add(t);
            }
            double pitch = grid.Where(r => r.Count > 1).Select(r => { var xs = r.Select(t => t.CenterX).OrderBy(x => x).ToList(); return (double)(xs.Last() - xs.First()) / (xs.Count - 1); })
                               .DefaultIfEmpty(p.Width / 4.1).First();
            var slots = new List<OpSlot>();
            for (int ri = 0; ri < grid.Count; ri++)
            {
                int rowBottom = ri + 1 < grid.Count ? grid[ri + 1].Min(t => t.Box.Y) : listTop;
                foreach (var t in grid[ri].OrderBy(x => x.CenterX))
                {
                    var s = new OpSlot { Index = slots.Count };
                    string tk = Parse.Key(t.Text);
                    if (tk == "IOCKED") s.Locked = true;
                    else if (tk != "OPENSIOT") s.Name = t.Text;
                    var inside = top.Where(l => l != t && Math.Abs(l.CenterX - t.CenterX) < pitch * 0.45 && l.CenterY > t.Box.Bottom && l.CenterY < rowBottom);
                    foreach (var l in inside)
                    {
                        string k = Parse.Key(l.Text);
                        if (k.Contains("IOCKED") || k.Contains("GAMEPASS")) s.Locked = true;
                        if (k.Contains("GAMEPASS")) s.Pass = true;
                        if (k.Contains("FINISHNOW") || k.Contains("CANCEI") || k.Contains("IEFT")) s.Running = true;
                        if (k == "READY" || k.StartsWith("READ") && k.Length <= 6 || k.Contains("COMPIETE") || k.Contains("FINISHED")) s.Done = true;
                        if (k.StartsWith("COIIECT") || k.StartsWith("CIAIM")) s.Collect = l;
                    }
                    if (s.Running && s.Collect == null)
                    {

                        int total = KnownOpSeconds(s.Name);
                        int y = t.CenterY + (int)(1.55 * t.Box.Height), half = (int)(pitch * 0.43);

                        double fill = SlotBarFill(f, t.CenterX - half, t.CenterX + half, t.Box.Bottom, t.Box.Bottom + 4 * t.Box.Height);
                        if (fill < 0) fill = f.FillRatio(t.CenterX - half, t.CenterX + half, y, BLUE, 30);
                        if (total > 0) s.SecondsLeft = (int)((1 - fill) * total);
                    }
                    if (s.Collect != null) s.Running = false;
                    slots.Add(s);
                }
            }
            return slots;
        }

        static double SlotBarFill(Frame f, int x0, int x1, int yFrom, int yTo)
        {
            x0 = Math.Max(0, x0); x1 = Math.Min(f.Width - 1, x1);
            for (int y = Math.Max(0, yFrom); y <= Math.Min(f.Height - 1, yTo); y++)
            {
                int left = -1;
                for (int x = x0; x <= x1; x++) if (f.Near(x, y, BLUE, 30)) { left = x; break; }
                if (left < 0) continue;
                int right = left, lastBlue = left, gap = 0;
                for (int x = left; x <= x1 && gap <= 6; x++)
                {
                    var c = f.Pixel(x, y);
                    if (f.Near(x, y, BLUE, 30)) { lastBlue = right = x; gap = 0; continue; }
                    int avg = (c.R + c.G + c.B) / 3;
                    if (avg <= 20 || Math.Min(c.R, Math.Min(c.G, c.B)) >= 150) { right = x; gap = 0; }
                    else gap++;
                }
                if (right - left < 0.3 * (x1 - x0)) continue;
                return (double)(lastBlue - left + 1) / (right - left + 1);
            }
            return -1;
        }

        static List<OcrLine> SplitSlotTitles(Frame f, List<OcrLine> lines, Rectangle page)
        {
            double slot = page.Width / 4.1;
            var all = new List<OcrLine>();
            foreach (var l in lines)
            {
                string k = Parse.Key(l.Text);
                bool twice = Regex.Matches(k, "OPENSIOT").Count >= 2;
                if (!twice && (l.Box.Width < 0.9 * slot || k.Contains("OFFIINE") || k.Contains("PERATION"))) { all.Add(l); continue; }
                int h = Math.Max(8, l.Box.Height);
                var words = Ocr.ReadWords(f, Rectangle.Intersect(Rectangle.Inflate(l.Box, h, h / 2), new Rectangle(0, 0, f.Width, f.Height)), View.ScaleFor(h), Prep.None, true)
                               .Where(w => w.CenterY >= l.Box.Y && w.CenterY <= l.Box.Bottom).OrderBy(w => w.Box.X).ToList();
                var groups = new List<List<OcrLine>>();
                foreach (var w in words)
                {
                    var last = groups.Count > 0 ? groups[groups.Count - 1] : null;
                    if (last == null || w.Box.X - last[last.Count - 1].Box.Right > h) groups.Add(last = new List<OcrLine>());
                    last.Add(w);
                }
                if (groups.Count < 2) { all.Add(l); continue; }
                foreach (var g in groups)
                    all.Add(new OcrLine { Text = string.Join(" ", g.Select(w => w.Text)), Box = g.Skip(1).Aggregate(g[0].Box, (r, w) => Rectangle.Union(r, w.Box)) });
            }
            return all;
        }

        public void CollectOp(OpSlot s) { Press(s.Collect, 1200); }

        static readonly string[] KnownOps =
        {
            "Fence a Hot Shipment|0.1667|20", "Warehouse Job|0.5|70", "Armored Truck Route|1|180", "The Long Con|2|675",
            "Skim the Counting House|3|1200", "Run the Smuggler's Coast|4|1800", "The Diamond District Job|6|3150",
            "Topple the Kovac Empire|8|4800", "Hijack the Winter Freight|10|6750", "Rig the Midnight Auction|12|9000",
            "The Syndicate Summit|16|15000", "Own the Front Page|10|12000", "Empty the City Mint|12|18000",
            "Dissolve the Charter|16|27000", "Tap the Courier Exchange|10|18000", "Take the Gold Train Whole|12|24000",
            "Empty the Sovereign Vault|16|36000", "Open the Old Pilgrim Roads|10|24000", "Empty the Elders' Treasury|12|33000",
            "Overthrow the First Table|16|48000", "Tax the Silk Road|10|33000", "Intercept the Supply Caravan|12|45000",
            "Rewrite the Oath|16|67500",

            "Take Over the Freight Lines|10|34000", "Buy the Broadcast Tower|12|46400", "Rig the City Contracts|16|68200",
            "Seize the Port Authority|16|68900", "Bankroll the Senator's Campaign|16|69500", "Elect Your Own Mayor|16|70200",
        };

        public static readonly string[] OpNames = KnownOps.Select(o => o.Split('|')[0]).ToArray();

        public static bool SameOp(string read, string picked)
        {
            string a = Parse.Key(read), b = Parse.Key(picked);
            return a.Length >= 5 && (a == b || Levenshtein(a, b) <= 2 || (a.Length >= 6 && b.StartsWith(a) && KnownOp(read) != null));
        }

        public static string OpLabel(string name)
        {
            int s = KnownOpSeconds(name);
            return s <= 0 ? name : name + (s < 3600 ? " (" + Math.Round(s / 60.0) + " min)" : " (" + s / 3600 + " h)");
        }

        static string[] KnownOp(string name)
        {
            string k = Parse.Key(name);
            if (k.Length < 5) return null;
            foreach (var row in KnownOps)
            {
                var p = row.Split('|');
                if (Parse.Key(p[0]) == k || Levenshtein(Parse.Key(p[0]), k) <= 2) return p;
            }

            if (k.Length >= 6)
            {
                var starts = KnownOps.Where(o => Parse.Key(o.Split('|')[0]).StartsWith(k)).ToList();
                if (starts.Count == 1) return starts[0].Split('|');
            }
            return null;
        }

        internal static bool OpNameStart(string text)
        {
            if (!Regex.IsMatch(text ?? "", @"(\.\.|…)\s*$")) return false;
            string k = Parse.Key(text);
            return k.Length >= 5 && KnownOps.Any(o => Parse.Key(o.Split('|')[0]).StartsWith(k));
        }

        public static int KnownOpSeconds(string name)
        {
            var p = KnownOp(name);
            return p == null ? -1 : (int)(double.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture) * 3600);
        }

        static int KnownOpXp(string name)
        {
            var p = KnownOp(name);
            return p == null ? -1 : int.Parse(p[2]);
        }

        public List<OpRow> ReadOpRows(Frame f, int page)
        {
            var area = PageArea(f);
            var lines = Ocr.Read(f, area, PageScale(f), Prep.None);
            var rows = new List<OpRow>();
            foreach (var pair in OpListRows(lines, area.Bottom))
            {
                OcrLine l = pair.Key, b = pair.Value;
                int h = Math.Max(8, b.Box.Height);
                var r = new OpRow
                {
                    Name = l.Text.Trim(), Y = l.Box.Y, Page = page, StartAt = new Point(b.CenterX, b.CenterY), StartText = b.Text,
                    CanStart = Parse.Key(b.Text) == "START" && GoldIsh(f, b.Box.X - Math.Max(4, h / 2), b.CenterY),
                };

                r.Seconds = KnownOpSeconds(r.Name);
                r.Xp = KnownOpXp(r.Name);
                OcrLine chips = null;

                double below = Regex.IsMatch(r.Name, @"[.…]{2,}$") ? 6 : 1.8;
                if (r.Seconds < 0 || r.Xp < 0)
                    foreach (var s in lines)
                    {
                        if (s == l || s.Box.Y <= l.Box.Y + l.Box.Height / 2 || s.Box.Y >= l.Box.Bottom + below * l.Box.Height || s.Box.Right > b.Box.X
                            || s.Box.X < l.Box.X - 3 * l.Box.Height) continue;
                        chips = chips ?? s;
                        if (r.Seconds < 0) r.Seconds = Parse.Duration(s.Text);
                        var m = Regex.Match(s.Text, @"([0-9][0-9,]*)\s*XP", RegexOptions.IgnoreCase);
                        if (m.Success) r.Xp = int.Parse(m.Groups[1].Value.Replace(",", ""));
                    }

                if (r.Seconds < 0 && chips != null)
                {
                    int ch = Math.Max(8, chips.Box.Height);
                    var timeChip = Rectangle.Intersect(new Rectangle(chips.Box.X, chips.Box.Y - ch / 3, Math.Min(chips.Box.Width, 7 * ch), ch + 2 * (ch / 3)), new Rectangle(0, 0, f.Width, f.Height));
                    foreach (var t in new[] { new { S = View.ScaleFor(ch) + 1, P = Prep.None }, new { S = View.ScaleFor(ch) + 1, P = Prep.WhiteSoft }, new { S = View.ScaleFor(ch) + 2, P = Prep.Contrast } })
                        if ((r.Seconds = Parse.Duration(Ocr.ReadText(f, timeChip, t.S, t.P).Replace('o', '0').Replace('O', '0'))) > 0) break;
                }
                rows.Add(r);
            }
            return rows;
        }

        public void StartOp(OpRow r) { Press(r.StartText, r.StartAt.X, r.StartAt.Y, 1300); }

        public void OpsTop() { ScrollPage(0.71, 40); }

        public void OpsDown(int notches) { ScrollPage(0.71, -notches); }

        public bool OpsDownMoved(int notches)
        {
            var before = OpsListSample();
            OpsDown(notches);
            var after = OpsListSample();
            return ListMoved(before, after);
        }

        byte[] OpsListSample()
        {
            if (Win.Minimized) return null;
            using (var f = Capture())
            {
                var p = view != null && view.Problem == null && view.Width == f.Width && view.Height == f.Height ? view.Page : PageArea(f);
                int y0 = p.Top + (int)(p.Height * 0.71);
                return ListSample(f, new Rectangle(p.X, y0, p.Width, Math.Max(8, p.Bottom - y0)));
            }
        }

        internal static byte[] ListSample(Frame f, Rectangle a)
        {
            a = Rectangle.Intersect(a, new Rectangle(0, 0, f.Width, f.Height));
            var s = new byte[32 * 12];
            if (a.Width <= 0 || a.Height <= 0) return s;
            for (int j = 0; j < 12; j++)
                for (int i = 0; i < 32; i++)
                {
                    var c = f.Pixel(a.X + a.Width * (2 * i + 1) / 64, a.Y + a.Height * (2 * j + 1) / 24);
                    s[j * 32 + i] = (byte)((c.R + c.G + c.B) / 3);
                }
            return s;
        }

        internal static bool ListMoved(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return true;
            int n = 0;
            for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > 24) n++;
            return n * 20 > a.Length;
        }

        public static int OpsStep(List<OpRow> rows)
        {
            return rows.Count < 2 ? 1 : Math.Max(1, Math.Min(5, (rows.Max(r => r.Y) - rows.Min(r => r.Y)) / 100));
        }

        public int PlaytimeNextSeconds = -1;

        static int NextPlaytime(List<OcrLine> rewards)
        {
            if (rewards.Any(l => Parse.Key(l.Text) == "CIAIM")) return 0;
            int best = int.MaxValue;
            foreach (var l in rewards)
            {
                var m = Regex.Match(l.Text.Trim(), @"^(?:(\d{1,2}):)?(\d{1,2}):(\d{2})$");
                if (!m.Success) continue;
                int s = (m.Groups[1].Success ? int.Parse(m.Groups[1].Value) * 3600 : 0) + int.Parse(m.Groups[2].Value) * 60 + int.Parse(m.Groups[3].Value);
                best = Math.Min(best, s);
            }
            if (best != int.MaxValue) return best;
            return rewards.Count(l => Parse.Key(l.Text) == "CIAIMED") >= 5 ? -2 : -1;
        }

        public bool PlaytimeExpHeld;

        public bool PlaytimeRefillHeld;

        public bool PlaytimeExpWrongCard;

        static List<OcrLine> ExpClaims(List<OcrLine> rewards) { return CardClaims(rewards, ExpWord); }

        static List<OcrLine> CardClaims(List<OcrLine> rewards, Func<OcrLine, bool> word)
        {
            int half = CardHalf(rewards);
            return rewards.Where(c => Parse.Key(c.Text) == "CIAIM")
                          .Where(c => rewards.Any(l => word(l) && UnderExp(l, c, rewards, half))).ToList();
        }

        static bool RefillWord(OcrLine l) { return Regex.IsMatch(Parse.Key(l.Text), "^STA?MINAREF"); }

        static bool UnderExp(OcrLine exp, OcrLine b, List<OcrLine> rewards, int half)
        {
            if (b == exp || b.Box.Y <= exp.Box.Y || Math.Abs(b.CenterX - exp.CenterX) >= half) return false;
            int h = Math.Max(8, exp.Box.Height);
            int d = Math.Abs(b.CenterX - exp.CenterX);

            return !rewards.Any(n => n != exp && n != b && Math.Abs(n.CenterY - exp.CenterY) < h && Math.Abs(n.CenterX - exp.CenterX) > 5 * h
                                     && Regex.IsMatch(n.Text, "[A-Za-z]{3}") && Math.Abs(n.CenterX - b.CenterX) < d);
        }

        static readonly Regex CardHeadRx = new Regex(@"^(\d{1,3})\s*M[I1l]N$", RegexOptions.IgnoreCase);
        static bool ExpWord(OcrLine l) { return Regex.IsMatch(Parse.Key(l.Text), @"^[0-9OIS]{0,2}X?EXP$"); }

        static int CardHalf(List<OcrLine> rewards)
        {
            var heads = rewards.Where(l => CardHeadRx.IsMatch(l.Text.Trim())).Select(l => l.CenterX).OrderBy(x => x).ToList();
            var claims = rewards.Where(l => Parse.Key(l.Text) == "CIAIM" || Parse.Key(l.Text) == "CIAIMED").ToList();
            return heads.Count >= 2 ? Enumerable.Range(1, heads.Count - 1).Min(i => heads[i] - heads[i - 1]) / 2
                                    : claims.Count > 0 ? 6 * Math.Max(8, claims[0].Box.Height) : 0;
        }

        public int PlaytimeExpSeconds = -1;

        public bool PlaytimeWeekend;

        internal static int ExpCardSeconds(List<OcrLine> rewards, List<OcrLine> played)
        {
            var exp = rewards.Where(ExpWord).OrderBy(l => l.Box.Y).FirstOrDefault();
            if (exp == null) return -3;
            int half = CardHalf(rewards);
            if (half <= 0) half = 6 * Math.Max(8, exp.Box.Height);
            var col = rewards.Where(l => Math.Abs(l.CenterX - exp.CenterX) < half).ToList();

            foreach (var l in rewards.Where(x => UnderExp(exp, x, rewards, half)).OrderBy(x => Math.Abs(x.CenterX - exp.CenterX)))
            {
                if (Parse.Key(l.Text) == "CIAIM") return 0;
                if (Parse.Key(l.Text) == "CIAIMED") return -2;
                var m = Regex.Match(l.Text.Trim(), @"^(?:(\d{1,2}):)?(\d{1,2}):(\d{2})$");
                if (m.Success) return Math.Max(1, (m.Groups[1].Success ? int.Parse(m.Groups[1].Value) * 3600 : 0) + int.Parse(m.Groups[2].Value) * 60 + int.Parse(m.Groups[3].Value));
            }
            var head = col.Where(l => l.Box.Y < exp.Box.Y && CardHeadRx.IsMatch(l.Text.Trim())).OrderBy(l => Math.Abs(l.CenterX - exp.CenterX)).FirstOrDefault();
            var pm = (played ?? new List<OcrLine>()).Select(l => Regex.Match(l.Text, @"PLAYED\s*TODAY\s*:?\s*(\d{1,2}):(\d{2}):(\d{2})", RegexOptions.IgnoreCase)).FirstOrDefault(m => m.Success);
            if (head == null || pm == null) return -1;
            int left = int.Parse(CardHeadRx.Match(head.Text.Trim()).Groups[1].Value) * 60
                       - (int.Parse(pm.Groups[1].Value) * 3600 + int.Parse(pm.Groups[2].Value) * 60 + int.Parse(pm.Groups[3].Value));
            return left > 0 ? left : -1;
        }

        List<OcrLine> PlaytimeRead(Frame f)
        {
            var p = PageArea(f);
            int s = PageScale(f);
            var lines = Ocr.Read(f, p, s, Prep.None);
            var title = lines.FirstOrDefault(l => Parse.Has(l.Text, "PLAYTIME REWARDS"));
            if (title == null) return lines;
            var stats = lines.FirstOrDefault(l => Parse.Has(l.Text, "YOUR STATS") && l.Box.Y > title.Box.Bottom);
            int bottom = Math.Min(p.Bottom, stats != null ? stats.Box.Y : title.Box.Bottom + 30 * Math.Max(8, title.Box.Height));
            var under = lines.Where(l => l.Box.Y > title.Box.Bottom && l.Box.Y < bottom).ToList();
            if (under.Any(l => Parse.Key(l.Text) == "CIAIM") && (!under.Any(ExpWord) || ExpClaims(under).Count > 0)) return lines;

            var row = under.Where(l => Parse.Key(l.Text) == "CIAIMED" || Regex.IsMatch(l.Text.Trim(), @"^\d{1,2}:\d{2}(:\d{2})?$"))
                           .OrderByDescending(l => l.Box.Height).FirstOrDefault();
            if (row == null) return lines;
            int h = Math.Max(8, row.Box.Height), y = row.CenterY;

            Func<int, bool> gold = x => GoldIsh(f, x, y - h) || GoldIsh(f, x, y + 3 * h / 4);
            for (int x = p.Left; x < p.Right; x++)
            {
                if (!gold(x)) continue;
                int x0 = x;
                while (x < p.Right && gold(x)) x++;
                if (x - x0 < 3 * h) continue;
                var face = Rectangle.Intersect(new Rectangle(x0 - 4, y - 2 * h, x - x0 + 8, 4 * h), p);
                foreach (var l in Ocr.Read(f, face, s, Prep.None).Where(l => Parse.Key(l.Text) == "CIAIM"))
                    if (!lines.Any(o => Parse.Key(o.Text) == "CIAIM" && o.Box.IntersectsWith(l.Box))) lines.Add(l);
            }
            return lines;
        }

        public int ClaimPlaytimeRewards(bool exp = false, bool expOnly = false, bool refill = true, bool refillOnly = false)
        {
            PlaytimeNextSeconds = -1;
            PlaytimeExpHeld = false;
            PlaytimeRefillHeld = false;
            PlaytimeExpWrongCard = false;
            PlaytimeExpSeconds = -1;
            PlaytimeWeekend = false;
            if (!OpenTab(Tab.Safehouse)) return 0;
            ScrollPage(0.54, 15);
            for (int look = 0; look < 4; look++)
            {
                List<OcrLine> lines;
                using (var f = Capture()) lines = PlaytimeRead(f);
                var title = lines.FirstOrDefault(l => Parse.Has(l.Text, "PLAYTIME REWARDS"));
                var claimable = lines.Any(l => Parse.Key(l.Text) == "CIAIM" || Parse.Key(l.Text) == "CIAIMED");
                if (title != null && claimable)
                {
                    var stats = lines.FirstOrDefault(l => Parse.Has(l.Text, "YOUR STATS") && l.Box.Y > title.Box.Bottom);
                    int bottom = stats != null ? stats.Box.Y : int.MaxValue;
                    var rewards = lines.Where(l => l.Box.Y > title.Box.Bottom && l.Box.Y < bottom).ToList();
                    var expAt = ExpClaims(rewards);
                    PlaytimeWeekend = rewards.Any(l => Parse.Key(l.Text).Contains("WEEKEND"));
                    PlaytimeExpHeld = !exp && expAt.Count > 0;
                    PlaytimeExpSeconds = ExpCardSeconds(rewards, lines.Where(l => l.Box.Bottom <= title.Box.Bottom + title.Box.Height).ToList());
                    if (exp && expAt.Count > 0) PlaytimeExpSeconds = -2;
                    var refillAt = CardClaims(rewards, RefillWord);
                    PlaytimeRefillHeld = !refill && refillAt.Count > 0;
                    PlaytimeNextSeconds = NextPlaytime(rewards.Where(l => (!PlaytimeExpHeld || !expAt.Contains(l)) && (!PlaytimeRefillHeld || !refillAt.Contains(l))).ToList());

                    Func<List<OcrLine>, OcrLine, bool> at = (list, c) => list.Any(e => Math.Abs(e.CenterX - c.CenterX) < Math.Max(8, e.Box.Height) && Math.Abs(e.CenterY - c.CenterY) < Math.Max(8, e.Box.Height));
                    Func<OcrLine, bool> isExp = c => at(expAt, c);
                    int got = ClaimButtons(l => l.Box.Y > title.Box.Bottom && l.Box.Y < bottom
                                                && (isExp(l) ? exp : at(refillAt, l) ? refill : !expOnly && !refillOnly), PlaytimeRead);

                    if (exp && expOnly && got > 0)
                    {

                        int left = -1;
                        for (int again = 0; again < 3 && left == -1; again++)
                        {
                            if (again > 0) { using (var f = Capture()) ClearPopupIfAny(f); Wait(800); }
                            List<OcrLine> after;
                            using (var f = Capture()) after = PlaytimeRead(f);
                            var t2 = after.FirstOrDefault(l => Parse.Has(l.Text, "PLAYTIME REWARDS"));
                            if (t2 == null) continue;
                            var s2 = after.FirstOrDefault(l => Parse.Has(l.Text, "YOUR STATS") && l.Box.Y > t2.Box.Bottom);
                            int b2 = s2 != null ? s2.Box.Y : int.MaxValue;
                            left = ExpCardSeconds(after.Where(l => l.Box.Y > t2.Box.Bottom && l.Box.Y < b2).ToList(),
                                                  after.Where(l => l.Box.Bottom <= t2.Box.Bottom + t2.Box.Height).ToList());
                        }
                        {
                            if (left >= 0)
                            {
                                log("Playtime rewards: the CLAIM pressed wasn't the 2X EXP's - its card still shows " + (left == 0 ? "CLAIM" : (left + 59) / 60 + " min to go") + ", so it's still kept");
                                Snapshot("2x exp claim was another card", 60);
                                PlaytimeExpSeconds = left;
                                PlaytimeExpWrongCard = true;
                                PlaytimeExpHeld = left == 0;
                                return 0;
                            }
                        }
                    }
                    return got;
                }
                ScrollPage(0.54, -4);
            }
            return 0;
        }

        public int ClaimContracts()
        {
            if (!OpenTab(Tab.Contracts)) return -1;
            OcrLine tasks;
            using (var f = Capture())
            {
                var p = PageArea(f);
                tasks = Ocr.Read(f, new Rectangle(p.Left, p.Top, p.Width, Math.Max(60, p.Height / 4)), PageScale(f), Prep.None)
                           .FirstOrDefault(l => Parse.Key(l.Text) == "TASKS");
            }
            if (tasks != null) Press(tasks, 700);

            ScrollPage(0.65, 30);
            int n = 0;
            string lastSig = null;
            for (int page = 0; page < 12; page++)
            {
                n += ClaimButtons(l => true);
                string sig;
                using (var f = Capture()) sig = TaskListSignature(f);
                if (sig == lastSig) break;
                lastSig = sig;
                ScrollPage(0.65, -ListNotches(4));
            }

            return n;
        }

        public string TaskListSignature(Frame f)
        {
            var p = PageArea(f);
            return string.Join("|", Ocr.Read(f, p, PageScale(f), Prep.None)
                .Where(l => l.CenterX < p.Left + p.Width / 2 && Regex.Matches(l.Text, "[A-Za-z]").Count >= 4 && !Regex.IsMatch(l.Text, @"\d"))
                .OrderBy(l => l.Box.Y).Select(l => Parse.Key(l.Text)));
        }

        bool claimSeen;

        int ClaimButtons(Func<OcrLine, bool> where, Func<Frame, List<OcrLine>> read = null)
        {
            int claimed = 0, collected = 0;
            for (int round = 0; round < 6; round++)
            {
                OcrLine target;
                using (var f = Capture())
                {

                    string prize = "";
                    var collect = collected < 3 ? PrizeCollect(Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None), out prize) : null;
                    if (collect != null)
                    {
                        collected++;
                        log("Rewards: the prize window (\"" + prize + "\") closed with its COLLECT");
                        Press(collect, 900);
                        round--;
                        continue;
                    }
                    target = (read != null ? read(f) : Ocr.Read(f, PageArea(f), PageScale(f), Prep.None)).FirstOrDefault(l => Parse.Key(l.Text) == "CIAIM" && where(l));
                }
                if (target == null) break;
                if (!claimSeen) { claimSeen = true; Snapshot("claim button", 0, true); }
                Press(target, 1000);
                claimed++;
                using (var f = Capture()) ClearPopupIfAny(f);
            }
            return claimed;
        }

        internal static OcrLine PrizeCollect(List<OcrLine> lines, out string prize)
        {
            prize = "";
            var collect = lines.FirstOrDefault(l => Parse.Key(l.Text) == "COIIECT");
            if (collect == null) return null;

            int reach = 2 * Math.Max(collect.Box.Width, 3 * collect.Box.Height);
            Func<string, bool> youGot = k => k == "YOU" || k.StartsWith("YOUGOT");
            var you = lines.Where(l => youGot(Parse.Key(l.Text)) && l.Box.Bottom < collect.Box.Y && Math.Abs(l.CenterX - collect.CenterX) < reach)
                           .OrderByDescending(l => l.Box.Y).FirstOrDefault();
            if (you == null) return null;
            prize = string.Join(" ", lines.Where(l => l.Box.Y > you.Box.Bottom && l.Box.Bottom < collect.Box.Y && Math.Abs(l.CenterX - collect.CenterX) < reach)
                                          .OrderBy(l => l.Box.Y).Select(l => l.Text.Trim()));
            return collect;
        }

        static Rectangle TabStrip(Rectangle p) { return new Rectangle(p.Left, p.Top, p.Width, Math.Max(60, p.Height * 2 / 5)); }

        public OcrLine FindCratesTab(Frame f)
        {
            var strip = TabStrip(PageArea(f));
            int s = PageScale(f);

            return Ocr.Read(f, strip, s, Prep.None).FirstOrDefault(l => Parse.Key(l.Text) == "CRATES")
                ?? Ocr.Read(f, strip, s, Prep.DarkText).FirstOrDefault(l => Parse.Key(l.Text) == "CRATES")
                ?? Ocr.ReadWords(f, strip, s, Prep.DarkText).FirstOrDefault(l => Parse.Key(l.Text) == "CRATES")
                ?? Ocr.ReadWords(f, strip, s, Prep.None).FirstOrDefault(l => Parse.Key(l.Text) == "CRATES");
        }

        public int OpenCrates(out bool done)
        {
            done = false;
            if (!OpenTab(Tab.Inventory)) return 0;
            OcrLine tab;
            bool cratesShow;
            using (var f = Capture())
            {
                var p = PageArea(f);
                int s = PageScale(f);
                tab = FindCratesTab(f);

                cratesShow = tab == null && Ocr.Read(f, p, s, Prep.None).Any(l => Parse.Key(l.Text).EndsWith("CRATE"));
            }
            if (tab == null && !cratesShow) { log("Couldn't find the CRATES tab in the inventory"); Snapshot("inventory without crates tab", 60); return 0; }
            if (tab != null) Press(tab, 800);
            int tabBottom = tab != null ? tab.Box.Bottom + tab.Box.Height : 0;
            int opened = 0, menuTries = 0;
            bool openRetried = false;
            bool menuWaited = false;
            bool menuLastLook = false;
            string chosen = "", chosenTag = "";
            for (int round = 0; round < 60; round++)
            {
                List<OcrLine> lines;
                Rectangle area;
                List<Rectangle> cards;
                bool onlyCrates;
                using (var f = Capture())
                {
                    area = PageArea(f);
                    lines = Ocr.Read(f, area, PageScale(f), Prep.None);

                    onlyCrates = tab != null && ChosenTab(f, tab.Box);
                    int top = Math.Max(area.Top, tabBottom);
                    cards = ItemPictures(f, new Rectangle(area.Left, top, area.Width, area.Bottom - top));
                }
                if (lines.Any(l => Parse.Has(l.Text, "NO CRATES"))) { done = true; break; }
                var open = lines.FirstOrDefault(l => Parse.Key(l.Text) == "OPENCRATE");

                int many;
                var openAll = OpenAllIn(lines, open, out many);
                if (open == null)
                {

                    var at = NextCrate(lines, cards, onlyCrates, Math.Max(tabBottom, area.Top + area.Height / 4), out chosen, out chosenTag);

                    if (at == null) { done = onlyCrates || opened > 0; break; }

                    if (menuTries > 0 && !menuWaited) { menuWaited = true; Wait(1200); continue; }
                    menuWaited = false;

                    if (menuTries == 3 && !menuLastLook) { menuLastLook = true; Wait(2500); continue; }
                    if (++menuTries > 3)
                    {

                        if (LeaveCrate(chosen)) { log("Crates: " + chosen + " shows no OPEN CRATE - leaving it alone for 6 hours"); Snapshot("crate without open crate", 60); }
                        break;
                    }
                    try { Press(chosen, at.Value.X, at.Value.Y, 900); }
                    catch (NeverPressException) { LeaveCrate(chosen); }
                    continue;
                }
                menuTries = 0;

                Press(openAll ?? open, 800);
                var got = new List<string>();
                int quiet = 0;
                for (int w = 0; w < (many > 0 ? 90 : 30); w++)
                {
                    List<OcrLine> reward;
                    OcrLine collect;
                    using (var f = Capture()) { reward = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None); collect = CrateCollect(f, reward); }
                    var youGot = reward.FirstOrDefault(l => Parse.Has(l.Text, "YOU GOT"));
                    if (collect != null)
                    {

                        var item = reward.Where(l => l.Box.Y > (youGot != null ? youGot.Box.Bottom : collect.Box.Y - 8 * collect.Box.Height) && l.Box.Bottom < collect.Box.Y - 4
                                                     && Math.Abs(l.CenterX - collect.CenterX) < 2 * collect.Box.Width && !Parse.Has(l.Text, "YOU GOT")).Select(l => l.Text).ToList();
                        got.Add(item.Count > 0 ? string.Join(" ", item) : "an item");
                        if (many > 0 && got.Count == 1) Snapshot("crates opened at once", 24 * 60, true);

                        if (got.Count == 1 && chosenTag.Length > 0) Snapshot(chosenTag + " opened", 24 * 60, true);
                        Press(collect, 900);
                        if (many == 0) break;
                        quiet = 0;
                        continue;
                    }
                    if (got.Count > 0 && ++quiet > 6) break;
                    Wait(300);
                }
                if (got.Count == 0)
                {
                    CheckForPurchaseWindow();

                    bool eventUp;
                    using (var f = Capture()) eventUp = CloseEventPopup(f);
                    if (eventUp) { log("Crates: Roblox's \"Join Event\" window was over the crate - tried again next round"); break; }

                    if (!openRetried) { openRetried = true; Wait(1000); continue; }

                    if (LeaveCrate(chosen, 24))
                    {
                        log("Crates: " + chosen + " didn't open - the game blocks some crates in some countries (it may open with a VPN). The bot tries it again in 24 hours");
                        openRetried = false;
                        continue;
                    }

                    bool named = LeaveCrate(chosen);
                    log(named ? "Crates: " + chosen + " opened but no COLLECT button showed up - stopping crates, and leaving that one alone for 6 hours"
                              : "A crate opened but no COLLECT button showed up - stopping crates");

                    Snapshot("crate without collect", 60);
                    break;
                }
                if (many > 0)
                {
                    opened += many;
                    log("Crates: opened " + many + " at once" + (chosen.Length > 0 ? " (" + chosen + ")" : "") + ", got " + string.Join(", ", got));
                }
                else
                {
                    opened++;
                    log("Crate: got " + got[0] + (chosen.Length > 0 ? " from " + chosen : ""));
                }
            }
            return opened;
        }

        internal static OcrLine CrateCollect(Frame f, List<OcrLine> reward)
        {
            Func<OcrLine, bool> is1 = l => { string k = Parse.Key(l.Text); return k == "COIIECT" || k == "COIIECTAII"; };
            var c = reward.FirstOrDefault(is1);
            if (c != null) return c;
            var more = reward.FirstOrDefault(l => Regex.IsMatch(l.Text.Trim(), @"^OPEN\s*[0-9]{1,3}\s*MORE$", RegexOptions.IgnoreCase));
            if (more == null) return null;
            int h = Math.Max(8, more.Box.Height);
            var left = Rectangle.Intersect(Rectangle.FromLTRB(more.Box.X - more.Box.Width * 2, more.Box.Y - h, more.Box.X - h, more.Box.Bottom + h), new Rectangle(0, 0, f.Width, f.Height));
            foreach (int s in new[] { 2, 3, 1 })
            {
                c = Ocr.Read(f, left, s, Prep.None).FirstOrDefault(is1);
                if (c != null) return c;
            }
            return null;
        }

        readonly Dictionary<string, DateTime> cratesLeft = new Dictionary<string, DateTime>();

        bool LeftAlone(string name)
        {
            DateTime until;
            string k = Parse.Key(name);
            return k.Length > 0 && cratesLeft.TryGetValue(k, out until) && DateTime.UtcNow < until;
        }

        internal bool LeaveCrate(string name, int hours = 6)
        {
            string k = Parse.Key(name);
            if (k.Length == 0) return false;
            cratesLeft[k] = DateTime.UtcNow.AddHours(hours);
            return true;
        }

        public string CratesLeftText
        {
            get { return string.Join(";", cratesLeft.Where(kv => kv.Value > DateTime.UtcNow).Select(kv => kv.Key + "=" + kv.Value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture))); }
            set
            {
                cratesLeft.Clear();
                foreach (var pair in (value ?? "").Split(';'))
                {
                    int eq = pair.IndexOf('=');
                    DateTime until;
                    if (eq > 0 && DateTime.TryParse(pair.Substring(eq + 1), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out until))
                        cratesLeft[pair.Substring(0, eq)] = until;
                }
            }
        }

        internal Point? NextCrate(List<OcrLine> lines, List<Rectangle> cards, bool onlyCrates, int below, out string name, out string tag)
        {
            foreach (var c in cards)
            {
                var pic = c;
                var tags = lines.Where(l => pic.Contains(l.CenterX, l.CenterY) && l.CenterY < pic.Y + pic.Height / 3 && Parse.Key(l.Text).EndsWith("CRATE")).ToList();
                name = CardName(lines, pic);
                if ((!onlyCrates && tags.Count == 0 && !CrateName(name)) || LeftAlone(name)) continue;
                tag = tags.Count > 0 && Parse.Key(tags[0].Text) != "CRATE" ? tags[0].Text.Trim().ToLowerInvariant() : "";
                return new Point(pic.X + pic.Width / 2, pic.Y + pic.Height / 2);
            }
            tag = "";
            var first = lines.Where(l => l.Box.Y > below && CrateName(l.Text) && !Parse.Has(l.Text, "LEGENDARY") && !Parse.Has(l.Text, "EPIC") && !Parse.Has(l.Text, "RARE")
                                         && Parse.Key(l.Text) != "CRATE" && !LeftAlone(l.Text))
                             .OrderBy(l => l.Box.Y / Math.Max(1, 3 * l.Box.Height)).ThenBy(l => l.Box.X).FirstOrDefault();
            name = first != null ? first.Text.Trim() : "";
            if (first == null) return null;
            return new Point(first.CenterX, first.CenterY - (int)(2.2 * first.Box.Height));
        }

        static bool CrateName(string text)
        {
            return Parse.Has(text, "CRATE") || Parse.Has(text, "STASH") || Parse.Has(text, "STRONGBOX") || Parse.Has(text, "DUFFEL") || Parse.Has(text, "LOCKBOX");
        }

        static string CardName(List<OcrLine> lines, Rectangle pic)
        {
            var name = lines.Where(l => l.CenterX > pic.X && l.CenterX < pic.Right && l.Box.Y >= pic.Bottom - 2 && l.CenterY < pic.Bottom + pic.Height * 55 / 100
                                        && !l.Text.TrimStart().StartsWith("+") && !RarityKeys.Contains(Parse.Key(l.Text)))
                            .OrderBy(l => l.Box.Y).Select(l => l.Text.Trim());
            return string.Join(" ", name);
        }

        internal static bool ChosenTab(Frame f, Rectangle text)
        {
            int gold = 0, n = 0;
            for (int y = text.Top; y < text.Bottom; y++)
                for (int x = text.Left; x < text.Right; x++) { n++; if (GoldIsh(f, x, y)) gold++; }
            return n > 0 && gold * 4 >= n;
        }

        internal static List<Rectangle> ItemPictures(Frame f, Rectangle area)
        {
            const int Edge = 0x3A3A3E, Inside = 0x18181A;
            area.Intersect(new Rectangle(0, 1, f.Width, f.Height - 5));
            var found = new List<Rectangle>();
            int minW = Math.Max(50, area.Width / 20);
            for (int y = area.Top; y < area.Bottom; y++)
                for (int x = area.Left; x < area.Right; x += 8)
                {
                    if (!f.Near(x, y, Edge, 6)) continue;
                    int s = x, e = x;
                    while (s > area.Left && f.Near(s - 1, y, Edge, 6)) s--;
                    while (e + 1 < area.Right && f.Near(e + 1, y, Edge, 6)) e++;
                    x = e;
                    int m = (s + e) / 2, w = e - s + 1;
                    if (w < minW || w * 4 > area.Width || f.Near(m, y - 1, Edge, 6)) continue;
                    int t = y + 1;
                    while (t < y + 5 && f.Near(m, t, Edge, 6)) t++;
                    if (!f.Near(s + 3, t, Inside, 8) && !f.Near(e - 3, t, Inside, 8)) continue;
                    int b = t;
                    while (b < f.Height && f.Near(s, b, Edge, 6)) b++;
                    b--;
                    int h = b - y + 1;
                    if (h * 100 < w * 65 || h * 100 > w * 87 || !f.Near(m, b, Edge, 6)) continue;
                    if (found.Any(r => Math.Abs(r.X - s) < 4 && Math.Abs(r.Y - y) < 4)) continue;
                    found.Add(new Rectangle(s, y, w, h));
                }
            return found.OrderBy(r => r.Y / Math.Max(1, r.Height / 2)).ThenBy(r => r.X).ToList();
        }

        static readonly Regex OpenAllRx = new Regex(@"^\s*OPEN\s*([0-9OoIlS]{1,3})\s*$", RegexOptions.IgnoreCase);

        public static OcrLine OpenAllIn(List<OcrLine> lines, OcrLine open, out int many)
        {
            many = 0;
            if (open == null) return null;
            foreach (var l in lines)
            {
                var m = OpenAllRx.Match(l.Text);
                int n;
                if (m.Success && int.TryParse(Parse.Digits(m.Groups[1].Value), out n) && n >= 2 && Math.Abs(l.CenterX - open.CenterX) < open.Box.Width
                    && l.Box.Y > open.Box.Y && l.Box.Y - open.Box.Bottom < 3 * Math.Max(8, open.Box.Height)) { many = n; return l; }
            }
            return null;
        }

        internal Point PlayersOnlineX(Frame f)
        {
            var area = Rectangle.Intersect(new Rectangle(f.Width / 2, 0, f.Width / 2, f.Height / 4), new Rectangle(0, 0, f.Width, f.Height));
            var title = Ocr.Read(f, area, PopupScale(f), Prep.None).Where(l => Parse.Key(l.Text).StartsWith(Parse.Key("PLAYERS ONLINE"))).OrderBy(l => l.CenterY).FirstOrDefault();
            if (title == null) return Point.Empty;
            int h = Math.Max(8, title.Box.Height), y = title.CenterY;
            Func<Color, bool> gold = c => IsToastGold(c) || c.R >= 150 && c.G >= 120 && c.B <= 130 && c.R - c.B >= 60 && c.R - c.G <= 60;
            Func<Color, bool> light = c => Math.Min(c.R, Math.Min(c.G, c.B)) >= 135 && Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) <= 40;
            int x0 = -1, x1 = -1, end = Math.Min(f.Width - 1, title.Box.Right + 40 * h);
            for (int x = title.Box.Right + h; x < end; x++)
            {
                if (gold(f.Pixel(x, y)) && gold(f.Pixel(x, Math.Max(0, y - h / 2))) && gold(f.Pixel(x, Math.Min(f.Height - 1, y + h / 2)))) break;
                bool ink = false;
                for (int yy = Math.Max(0, y - h); yy <= Math.Min(f.Height - 1, y + h) && !ink; yy++) ink = light(f.Pixel(x, yy));
                if (!ink) continue;
                if (x1 < 0 || x - x1 > 3) x0 = x;
                x1 = x;
            }
            if (x0 < 0 || x1 - x0 < 3 || x1 - x0 > 2 * h) return Point.Empty;
            return new Point((x0 + x1) / 2, y);
        }

        public bool ClosePlayersOnline(Frame f)
        {
            var x = PlayersOnlineX(f);
            if (x.IsEmpty) return false;
            Point now;
            using (var g = Capture()) now = PlayersOnlineX(g);
            if (now.IsEmpty || Math.Abs(now.X - x.X) > 6 || Math.Abs(now.Y - x.Y) > 6) return false;
            log("Closing the game's PLAYERS ONLINE panel with its x - it lay open over the page");
            Click(now.X, now.Y, 600);
            ForgetView();
            return true;
        }

        internal static OcrLine AwayButton(List<OcrLine> lines)
        {
            Func<string, bool> has = w => lines.Any(l => Parse.Key(l.Text).Contains(Parse.Key(w)));
            if (!has("YOU WERE AWAY") || (has("TIME AWAY") ? 1 : 0) + (has("PROPERTY INCOME") ? 1 : 0) + (has("RENT PAID") ? 1 : 0) < 2) return null;
            return lines.Where(l => Parse.Key(l.Text) == Parse.Key("BACK TO WORK")).OrderByDescending(l => l.CenterY).FirstOrDefault();
        }

        public bool CloseAwayWindow()
        {
            OcrLine away;
            using (var f = Capture()) away = AwayButton(Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None));
            if (away == null) return false;
            Snapshot("you were away window", 0, true, false);
            log("Closing the game's YOU WERE AWAY window with BACK TO WORK");
            Press(away, 800);
            ForgetView();
            return true;
        }

        bool ClearPopupIfAny(Frame f)
        {
            var lines = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None);
            CheckForPurchasePrompt(lines);
            if (lines.Any(l => RefreshWords(Parse.Key(l.Text)))) { WaitRefresh(); return true; }
            var away = AwayButton(lines);
            if (away != null)
            {
                Snapshot("you were away window", 0, true, false);
                log("Closing the game's YOU WERE AWAY window with BACK TO WORK");
                Press(away, 800);
                return true;
            }
            foreach (var l in lines)
            {
                string k = Parse.Key(l.Text);
                if (k == "DONE" || k == "OK" || k == "OKAY" || k == "CONTINUE" || k == "CIOSE" || k == "NICE" || k == "AWESOME" || k == "COOI" || k == "GOTIT")
                {
                    Press(l, 800);
                    return true;
                }
            }

            if (CloseRulingFamily(f)) return true;
            if (CloseDecrees(f)) return true;

            if (CloseTraits(f)) return true;
            if (ClosePlayersOnline(f)) return true;

            if (ReadAnimalsWindow(f) == null) return false;
            log("Closing the Animals window left open over the game's menu");
            return CloseAnimals();
        }

        public sealed class Disconnect
        {
            public string Message = "";
            public int Code = -1;
            public OcrLine Leave, Reconnect;

            public OcrLine Cancel;

            public bool Teleport;
            public OcrLine Ok;

            public bool Foreign;

            string Words { get { return " " + Regex.Replace((Message ?? "").ToUpperInvariant(), "[^A-Z0-9]+", " ").Trim() + " "; } }

            public bool OtherDevice { get { return Code == 264 || Code == 273 || Regex.IsMatch(Words, " (ANOTHER|OTHER|DIFFERENT) DEVICE "); } }

            public bool Kicked
            {
                get
                {
                    string w = Words;
                    if (Code == 268 || Regex.IsMatch(w, @" (BAN|BANS|BANNED|BANNING|EXPLOIT\w*|CHEAT\w*|HACK\w*|MACRO\w*|AUTO ?CLICK\w*) ")
                        || Regex.IsMatch(w, @" (NOT|CANNOT|CAN T|CANT|DON T|DONT|NEVER) REJOIN")) return true;
                    if (Code == 278 || w.Contains(" DISCONNECTED FOR BEING IDLE ")) return false;
                    if (Regex.IsMatch(w, @" SERVERS? (IS |ARE )?(BEING )?(RESTART\w*|REBOOT\w*|SHUT\w*|UPDAT\w*) ") || Regex.IsMatch(w, @" FOR (AN |A )?UPDATES? ")) return false;
                    if (Code == 267 || Regex.IsMatch(w, @" KICK\w* ")) return true;
                    return Reconnect == null && Leave != null && Code < 0;
                }
            }

            public override string ToString() { return (Message + (Code >= 0 ? " (Error Code: " + Code + ")" : "")).Trim(); }
        }

        public const string Disconnected = "Roblox disconnected the game";

        static readonly Regex ErrorCodeText = new Regex(@"\bErr?[oa]r\s*C[oca0][a-z0-9]{1,3}\W{0,3}\s*([0-9OoIlSB|]{1,4})", RegexOptions.IgnoreCase);

        public Disconnect ReadDisconnect(Frame f)
        {
            var area = new Rectangle(f.Width * 18 / 100, f.Height * 12 / 100, f.Width * 64 / 100, f.Height * 80 / 100);
            Disconnect best = null;
            List<OcrLine> first = null;
            foreach (int s in new[] { 2, 3 })
            {
                var lines = Ocr.Read(f, area, s, Prep.None);
                if (first == null) first = lines;
                var d = DisconnectIn(f, lines);
                if (d == null)
                {
                    if (best != null || !lines.Any(l => IsDialogTitle(l.Text) || ErrorCodeText.IsMatch(l.Text))) break;
                    continue;
                }
                if (best == null) best = d;
                else
                {

                    if (best.Leave == null && best.Reconnect == null && best.Ok == null) { best.Leave = d.Leave; best.Reconnect = d.Reconnect; best.Ok = d.Ok; best.Cancel = d.Cancel; }
                    if (best.Code < 0) best.Code = d.Code;
                    best.Teleport |= d.Teleport;
                    if (d.Message.Length > best.Message.Length) best.Message = d.Message;
                }
                if (best.Code >= 0 && (best.Leave != null || best.Reconnect != null || best.Ok != null)) break;
            }

            if (best != null && best.Reconnect != null && best.Leave == null)
            {
                var r = best.Reconnect;
                int h = Math.Max(8, r.Box.Height), w = r.Box.Width;
                var strip = Ocr.Read(f, new Rectangle(r.Box.X - 3 * w, r.Box.Y - h, 3 * w - h / 2, 3 * h), View.ScaleFor(h), Prep.None, true)
                               .Where(l => Math.Abs(l.CenterY - r.CenterY) <= r.Box.Height).ToList();
                best.Leave = strip.FirstOrDefault(l => Parse.Key(l.Text) == "IEAVE");

                if (best.Leave == null && best.Cancel == null && Parse.Key(r.Text) == "RETRY") best.Cancel = strip.FirstOrDefault(l => Parse.Key(l.Text) == CancelKey);
            }

            return best ?? (first != null && DialogGrey(f) >= 0.4 ? ForeignWindow(f, first) : null);
        }

        static readonly Regex AnyCodeRx = new Regex(@"\([^()]{0,40}?[:：]\s*([0-9]{3})\s*\)");

        static double DialogGrey(Frame f)
        {
            int cx = f.Width / 2, cy = f.Height / 2, n = 0, grey = 0;
            for (int y = cy - 40; y <= cy + 40; y += 8)
                for (int x = cx - 100; x <= cx + 100; x += 10)
                {
                    var c = f.Pixel(x, y);
                    n++;
                    if (Math.Abs(c.R - 0x39) <= 8 && Math.Abs(c.G - 0x3B) <= 8 && Math.Abs(c.B - 0x3D) <= 8) grey++;
                }
            return n == 0 ? 0 : (double)grey / n;
        }

        internal static Disconnect ForeignWindow(Frame f, List<OcrLine> lines)
        {
            if (DialogGrey(f) < 0.4) return null;
            var code = lines.Select(l => AnyCodeRx.Match(l.Text)).FirstOrDefault(m => m.Success);
            bool buttons = false;
            for (int y = f.Height / 2; y < Math.Min(f.Height, f.Height / 2 + 260) && !buttons; y += 3)
            {
                int run = 0;
                for (int x = f.Width / 2 - 260; x < f.Width / 2 + 260; x++)
                {
                    var c = f.Pixel(x, y);
                    int mn = Math.Min(c.R, Math.Min(c.G, c.B)), mx = Math.Max(c.R, Math.Max(c.G, c.B));
                    run = mn >= 200 && mx - mn <= 30 ? run + 1 : 0;
                    if (run >= 50) { buttons = true; break; }
                }
            }
            if (code == null && !buttons) return null;
            var d = new Disconnect { Foreign = true, Message = string.Join(" ", lines.Where(l => Math.Abs(l.CenterX - f.Width / 2) < f.Width / 5).Select(l => l.Text.Trim())) };
            if (code != null) d.Code = int.Parse(code.Groups[1].Value);
            return d;
        }

        static readonly string CancelKey = Parse.Key("Cancel");

        internal static Disconnect DisconnectIn(Frame f, List<OcrLine> lines)
        {
            var title = lines.FirstOrDefault(l => IsDialogTitle(l.Text));
            var code = lines.FirstOrDefault(l => ErrorCodeText.IsMatch(l.Text));
            if (title == null && code == null) return null;
            int top = code != null ? code.CenterY : title.Box.Bottom + 2 * title.Box.Height;

            var words = new List<OcrLine>();
            foreach (var l in lines.Where(l => l.CenterY > top))
            {
                string k = Parse.Key(l.Text);
                if (k.Length > 5 && k.StartsWith("IEAVE") && k.EndsWith("RECONNECT"))
                {
                    int mid = l.Box.X + l.Box.Width * 5 / 14;
                    words.Add(new OcrLine { Text = "Leave", Box = new Rectangle(l.Box.X, l.Box.Y, mid - l.Box.X - l.Box.Height / 2, l.Box.Height) });
                    words.Add(new OcrLine { Text = "Reconnect", Box = new Rectangle(mid + l.Box.Height / 2, l.Box.Y, l.Box.Right - mid - l.Box.Height / 2, l.Box.Height) });
                }
                else words.Add(l);
            }

            var reconnect = words.Where(l => (Parse.Key(l.Text) == "RECONNECT" && (f == null || WhiteFace(f, l)))
                                          || (Parse.Key(l.Text) == "RETRY" && (f == null || WhiteFace(f, l, 160)))).OrderByDescending(l => l.Box.Y).FirstOrDefault();
            var leave = words.Where(l => Parse.Key(l.Text) == "IEAVE" && (f == null || WhiteFace(f, l)
                                          || (reconnect != null && Math.Abs(l.CenterY - reconnect.CenterY) <= reconnect.Box.Height && l.Box.Right < reconnect.Box.X)))
                             .OrderByDescending(l => l.Box.Y).FirstOrDefault();

            bool teleport = (title != null && IsTeleportTitle(title.Text)) || lines.Any(l => Regex.IsMatch(l.Text, @"\bTELEPORT", RegexOptions.IgnoreCase));
            var ok = !teleport ? null : words.Where(l => (Parse.Key(l.Text) == "OK" || Parse.Key(l.Text) == "OKAY") && (f == null || WhiteFace(f, l)))
                                              .OrderByDescending(l => l.Box.Y).FirstOrDefault();
            int evidence = (title != null ? 1 : 0) + (code != null ? 1 : 0) + (reconnect != null || leave != null || ok != null ? 1 : 0);
            if (evidence < 2) return null;

            var cancel = reconnect == null || Parse.Key(reconnect.Text) != "RETRY" ? null
                       : words.Where(l => Parse.Key(l.Text) == CancelKey && Math.Abs(l.CenterY - reconnect.CenterY) <= reconnect.Box.Height && l.Box.Right < reconnect.Box.X)
                              .OrderByDescending(l => l.Box.Right).FirstOrDefault();
            var d = new Disconnect { Leave = leave, Reconnect = reconnect, Teleport = teleport, Ok = ok, Cancel = cancel };
            if (code != null)
            {
                var m = ErrorCodeText.Match(code.Text);
                int n;
                if (int.TryParse(Parse.Digits(m.Groups[1].Value), out n)) d.Code = n;
            }

            int from = title != null ? title.Box.Bottom : (code != null ? code.Box.Y - 6 * code.Box.Height : 0);
            int to = code != null ? code.Box.Bottom : top;
            int cx = (title ?? code).CenterX, half = Math.Max(120, (title ?? code).Box.Width * 2);
            var text = lines.Where(l => l != title && l.CenterY > from && l.CenterY <= to && Math.Abs(l.CenterX - cx) < half)
                            .OrderBy(l => l.Box.Y).Select(l => l.Text.Trim());
            d.Message = Regex.Replace(Regex.Replace(string.Join(" ", text), @"\(?\s*\bErr?[oa]r\s*C[oca0][a-z0-9]{1,3}\W.*$", "", RegexOptions.IgnoreCase), @"\s{2,}", " ").Trim();
            return d;
        }

        static bool IsDialogTitle(string text)
        {
            string k = Parse.Key(text);
            return View.Distance(k, "DISCONNECTED") <= 2 || View.Distance(k, "CONNECTIONFAIIED") <= 2 || IsTeleportTitle(text);
        }

        static bool IsTeleportTitle(string text) { return View.Distance(Parse.Key(text), "TEIEPORTFAIIED") <= 2; }

        static bool WhiteFace(Frame f, OcrLine l, int light = 200)
        {
            int h = Math.Max(6, l.Box.Height), bright = 0;
            foreach (int x in new[] { l.Box.X - h * 6 / 10, l.Box.X - h, l.Box.Right + h * 6 / 10, l.Box.Right + h })
            {
                var c = f.Pixel(x, l.CenterY);
                int min = Math.Min(c.R, Math.Min(c.G, c.B)), max = Math.Max(c.R, Math.Max(c.G, c.B));
                if (min >= light && max - min <= 30) bright++;
            }
            return bright >= 3;
        }

        public bool PressDisconnect(bool reconnect, bool otherDeviceOk = false)
        {
            return PressDisconnect(() => { using (var f = Capture()) return ReadDisconnect(f); }, (x, y) => { Check(); Win.Click(x, y); }, reconnect, GuardText, otherDeviceOk);
        }

        internal static bool PressDisconnect(Func<Disconnect> read, Action<int, int> click, bool reconnect, Action<string> guard = null, bool otherDeviceOk = false)
        {
            var d = read();
            if (d == null || (d.OtherDevice && !otherDeviceOk) || d.Kicked) return false;
            var b = reconnect ? d.Reconnect : d.Leave ?? d.Cancel;
            if (b == null) return false;

            if (guard != null && b != d.Cancel) guard(b.Text);
            click(b.CenterX, b.CenterY);
            return true;
        }

        public bool PressTeleportOk()
        {
            return PressTeleportOk(() => { using (var f = Capture()) return ReadDisconnect(f); }, (x, y) => { Check(); Win.Click(x, y); }, GuardText);
        }

        internal static bool PressTeleportOk(Func<Disconnect> read, Action<int, int> click, Action<string> guard = null)
        {
            var d = read();
            if (d == null || !d.Teleport || d.Ok == null || d.OtherDevice || d.Kicked) return false;
            if (guard != null) guard(d.Ok.Text);
            click(d.Ok.CenterX, d.Ok.CenterY);
            return true;
        }

        public void LeaveByMenu()
        {
            Check();
            Win.PressKey(0x1B);
            Wait(1500);
            Win.PressKey(0x4C);
            Wait(1500);
            Win.PressKey(0x0D);
            Wait(1000);
        }

        public bool KeepAlive()
        {
            Tab? open;
            using (var f = Capture()) { var v = ViewOf(f); open = v.Problem == null ? v.Selected(f) : null; }

            foreach (var t in Program.Whale ? new[] { Tab.Bank, Tab.Fight } : new[] { Tab.Safehouse, Tab.Bank, Tab.Jobs })
                if (t != open && !NotInMenu(t) && OpenTab(t)) return true;
            return false;
        }

        public static readonly string[] StatNames = { "Max Energy", "Max Stamina", "Max Health", "Attack", "Defense", "Property Capacity" };

        static readonly int[] StatSteps = { 2, 1, 10, 1, 1, 1 };

        public int PointsCost = 1;

        internal static int StatNow(int stat, int value, int start, int pending)
        {
            return start < 0 ? value : Math.Max(value, start + pending * StatSteps[stat]);
        }

        static int SkillValue(Frame f, List<OcrLine> lines, OcrLine row, int chipX)
        {
            int h = Math.Max(8, row.Box.Height);
            Func<string, int> number = t =>
            {
                int v;
                t = (t ?? "").Replace(" ", "");
                return Regex.IsMatch(t, @"^[0-9OoIlS][0-9OoIlS,.]{0,8}$") && int.TryParse(Parse.Digits(t), out v) ? v : -1;
            };
            var near = lines.Where(l => l.Box.X >= row.Box.Right && l.Box.Right <= chipX + h / 2 && Math.Abs(l.CenterY - row.CenterY) < 2 * h)
                            .Select(l => number(l.Text)).Where(v => v >= 0).ToList();
            if (near.Count > 0) return near[0];

            var strip = Rectangle.Intersect(Rectangle.FromLTRB(chipX - 9 * h, row.CenterY - h, chipX - h / 4, row.CenterY + 2 * h), new Rectangle(0, 0, f.Width, f.Height));
            if (strip.Width < 8 || strip.Height < 8) return -1;
            int zoom = PopupScale(f);
            foreach (var t in new[] { Tuple.Create(zoom + 1, Prep.None), Tuple.Create(zoom + 2, Prep.None), Tuple.Create(zoom + 1, Prep.Contrast), Tuple.Create(zoom + 1, Prep.WhiteText), Tuple.Create(zoom, Prep.WhiteSoft), Tuple.Create(zoom + 2, Prep.WhiteSoft), Tuple.Create(zoom + 3, Prep.None) })
            {
                var hit = Ocr.Read(f, strip, Math.Min(6, t.Item1), t.Item2).Select(l => number(l.Text)).Where(v => v >= 0).ToList();
                if (hit.Count > 0) return hit[0];
            }
            return -1;
        }

        static readonly Regex CostChipRx = new Regex(@"^\s*([0-9OoIlS]{1,3})?\s*P\s?[O0]\s?(?:[I1lt]\s?)?(?:N\s?[T7]|M)(S?)\s*$", RegexOptions.IgnoreCase);

        internal static int ChipCost(string text)
        {
            var m = CostChipRx.Match(text ?? "");
            int n;
            if (!m.Success) return -1;
            if (m.Groups[1].Success) return int.TryParse(Parse.Digits(m.Groups[1].Value), out n) ? n : -1;
            return m.Groups[2].Value.Length == 0 ? 1 : -1;
        }

        static bool SkillTitle(OcrLine l) { return Parse.Key(l.Text).StartsWith(SkillTitleKey); }
        static readonly string SkillTitleKey = Parse.Key("SKILL POINTS");

        static readonly Regex AvailableRx = new Regex(@"([0-9OoIlS]{1,4})\s*AVA", RegexOptions.IgnoreCase);

        internal static bool ReadSkillRow(Frame f, List<OcrLine> lines, Rectangle popup, int stat, out int available, out int cost, out Point plus)
        {
            int value;
            return ReadSkillRow(f, lines, popup, stat, false, out available, out cost, out plus, out value);
        }

        internal static bool ReadSkillRow(Frame f, List<OcrLine> lines, Rectangle popup, int stat, bool wantValue, out int available, out int cost, out Point plus, out int value)
        {
            available = cost = value = -1; plus = Point.Empty;
            var have = lines.Select(l => AvailableRx.Match(l.Text)).FirstOrDefault(m => m.Success);
            int n;
            if (have != null && int.TryParse(Parse.Digits(have.Groups[1].Value), out n)) available = n;

            string name = Parse.Key(StatNames[stat]);

            var names = new HashSet<string>(StatNames.Select(Parse.Key));
            var column = lines.Where(l => names.Contains(Parse.Key(l.Text))).Select(l => l.Box.X).OrderBy(x => x).ToList();
            int colX = column.Count > 0 ? column[column.Count / 2] : 0;
            var row = lines.Where(l => Parse.Key(l.Text) == name).OrderBy(l => Math.Abs(l.Box.X - colX)).FirstOrDefault();
            if (row == null) return false;
            int h = Math.Max(8, row.Box.Height);
            Func<List<OcrLine>, OcrLine> chipIn = ls => ls.Where(l => ChipCost(l.Text) >= 0 && l.Box.X > row.Box.Right && Math.Abs(l.CenterY - row.CenterY) < 2 * h)
                                                          .OrderBy(l => Math.Abs(l.CenterY - row.CenterY)).FirstOrDefault();
            var chip = chipIn(lines);

            var strip = Rectangle.Intersect(Rectangle.FromLTRB(row.Box.Right + h, row.CenterY - 2 * h, popup.Right, row.CenterY + 2 * h), new Rectangle(0, 0, f.Width, f.Height));
            int zoom = PopupScale(f);
            foreach (var t in new[] { Tuple.Create(zoom + 1, Prep.None), Tuple.Create(zoom + 2, Prep.None), Tuple.Create(zoom + 1, Prep.Contrast) })
            {
                if (chip != null || strip.Width < 8 || strip.Height < 8) break;
                chip = chipIn(Ocr.Read(f, strip, Math.Min(6, t.Item1), t.Item2));
            }
            if (chip == null)
            {

                plus = PlusWithoutChip(f, row, popup);
                if (wantValue && !plus.IsEmpty) value = SkillValue(f, lines, row, plus.X - 3 * h);
                return false;
            }
            cost = ChipCost(chip.Text);
            if (wantValue) value = SkillValue(f, lines, row, chip.Box.X);

            var runs = new List<int[]>();
            int runRight = -1;
            for (int x = Math.Min(popup.Right, f.Width - 1); x > chip.Box.Right; x--)
            {
                bool gold = GoldIsh(f, x, chip.CenterY);
                if (gold && runRight < 0) runRight = x;
                if (!gold && runRight >= 0) { runs.Add(new[] { x + 1, runRight }); runRight = -1; }
            }

            int gap = Math.Max(6, (int)(1.2 * chip.Box.Height));
            var merged = new List<int[]>();
            foreach (var r in runs.OrderBy(r => r[0]))
            {
                var last = merged.Count > 0 ? merged[merged.Count - 1] : null;
                if (last != null && r[0] - last[1] <= Math.Max(gap, (int)(0.8 * Math.Min(r[1] - r[0], last[1] - last[0])))) last[1] = r[1];
                else merged.Add(new[] { r[0], r[1] });
            }
            var best = merged.OrderByDescending(r => r[1] - r[0]).FirstOrDefault();
            if (best != null && best[1] - best[0] >= 4) plus = new Point((best[0] + best[1]) / 2, chip.CenterY);
            return true;
        }

        internal static Point PlusWithoutChip(Frame f, OcrLine row, Rectangle popup)
        {
            int h = Math.Max(8, row.Box.Height), y = row.CenterY;
            if (y < 0 || y >= f.Height) return Point.Empty;
            int x = Math.Min(popup.Right, f.Width) - 1;
            while (x > row.Box.Right)
            {
                if (!GoldIsh(f, x, y)) { x--; continue; }
                int right = x, gaps = 0;

                while (x > row.Box.Right && gaps <= h / 2) { if (GoldIsh(f, x, y)) gaps = 0; else gaps++; x--; }
                int left = x + gaps + 1, w = right - left + 1;
                if (w < h) continue;
                int col = left + Math.Max(1, w / 6), tall = 0;
                for (int yy = Math.Max(0, y - 2 * h); yy <= Math.Min(f.Height - 1, y + 2 * h); yy++) if (GoldIsh(f, col, yy)) tall++;
                if (tall >= h) return new Point((left + right) / 2, y);
            }
            return Point.Empty;
        }

        internal static Point ProfileClose(Frame f, OcrLine title, Rectangle popup)
        {
            int th = Math.Max(Math.Max(8, title.Box.Height), (int)(21 * Math.Min(f.Height / 1009.0, f.Width / 1790.0)));
            var area = Rectangle.FromLTRB(title.Box.Right + th, Math.Max(0, title.CenterY - th * 6 / 5), popup.Right, title.CenterY + th * 6 / 5);
            return CrossIn(f, area, th, false);
        }

        internal static Point CrossIn(Frame f, Rectangle area, int th, bool rightmost)
        {
            int top = Math.Max(0, area.Y), bottom = Math.Min(f.Height - 1, area.Bottom - 1);
            int left = Math.Max(0, area.X), right = Math.Min(f.Width - 1, area.Right - 1);
            if (right - left < 6 || bottom - top < 6) return Point.Empty;
            int w = right - left + 1, rows = bottom - top + 1;
            if ((long)w * rows > 4000000) return Point.Empty;
            var seen = new bool[w * rows];
            var stack = new Stack<int>();
            Point best = Point.Empty;
            for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                {
                    int start = (y - top) * w + (x - left);
                    if (seen[start] || !GreyAt(f, x, y)) continue;
                    stack.Clear(); stack.Push(start); seen[start] = true;
                    int x0 = x, x1 = x, y0 = y, y1 = y;
                    while (stack.Count > 0)
                    {
                        int cur = stack.Pop();
                        int cx = left + cur % w, cy = top + cur / w;
                        if (cx < x0) x0 = cx;
                        if (cx > x1) x1 = cx;
                        if (cy < y0) y0 = cy;
                        if (cy > y1) y1 = cy;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = cx + dx, ny = cy + dy;
                                if ((dx == 0 && dy == 0) || nx < left || nx > right || ny < top || ny > bottom) continue;
                                int ni = (ny - top) * w + (nx - left);
                                if (seen[ni] || !GreyAt(f, nx, ny)) continue;
                                seen[ni] = true; stack.Push(ni);
                            }
                    }
                    int bw = x1 - x0 + 1, bh = y1 - y0 + 1;
                    if (bw < th / 3 || bh < th / 3 || bw > 2 * th || bh > 2 * th || bw > 1.5 * bh || bh > 1.5 * bw) continue;
                    int ccx = (x0 + x1) / 2, ccy = (y0 + y1) / 2;
                    if (!GreyAt(f, ccx, ccy) || GreyAt(f, ccx, y0 + 1) || GreyAt(f, ccx, y1 - 1) || GreyAt(f, x0 + 1, ccy) || GreyAt(f, x1 - 1, ccy)) continue;
                    if (best.IsEmpty || (rightmost ? ccx > best.X : ccx < best.X)) best = new Point(ccx, ccy);
                }
            return best;
        }

        internal static bool GreyAt(Frame f, int x, int y)
        {
            var c = f.Pixel(x, y);
            int mx = Math.Max(c.R, Math.Max(c.G, c.B)), mn = Math.Min(c.R, Math.Min(c.G, c.B));
            return mx >= 110 && mx - mn <= 34;
        }

        internal static Point SkillWindowX(Frame f, OcrLine title, Rectangle popup)
        {

            int th = Math.Max(Math.Max(8, title.Box.Height), (int)(21 * Math.Min(f.Height / 1009.0, f.Width / 1790.0)));

            int right = Math.Min(popup.Right, f.Width - 1);
            for (int x = title.Box.Right + th; x < right; x++)
            {
                var c = f.Pixel(x, title.CenterY);
                if (c.R >= 150 && c.G >= 120 && c.R - c.B >= 50 || EventOrange(c)) { right = x; break; }
            }
            var r = Rectangle.Intersect(Rectangle.FromLTRB(title.Box.Right + th, title.CenterY - th * 6 / 5, right, title.CenterY + th * 6 / 5), new Rectangle(0, 0, f.Width, f.Height));
            Func<int, int, bool> grey = (x, y) =>
            {
                var c = f.Pixel(x, y);
                int mx = Math.Max(c.R, Math.Max(c.G, c.B)), mn = Math.Min(c.R, Math.Min(c.G, c.B));
                return mx >= 110 && mx - mn <= 34;
            };
            Func<int, int, Point> patch = (left, end) =>
            {
                int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
                for (int y = r.Top; y < r.Bottom; y++)
                    for (int x = left; x < end; x++)
                        if (grey(x, y)) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
                if (x1 < 0) return Point.Empty;
                int w = x1 - x0 + 1, h = y1 - y0 + 1;
                if (w < th / 3 || h < th / 3 || w > 2 * th || h > 2 * th || w > 1.5 * h || h > 1.5 * w) return Point.Empty;

                int cx = (x0 + x1) / 2, cy = (y0 + y1) / 2;
                if (!grey(cx, cy) || grey(cx, y0 + 1) || grey(cx, y1 - 1) || grey(x0 + 1, cy) || grey(x1 - 1, cy)) return Point.Empty;
                return new Point(cx, cy);
            };
            var whole = patch(r.Left, r.Right);
            if (!whole.IsEmpty) return whole;

            int patchEnd = -1, gap = 0;
            for (int x = r.Right - 1; x >= r.Left - 1; x--)
            {
                bool any = false;
                for (int y = r.Top; y < r.Bottom && x >= r.Left && !any; y++) any = grey(x, y);
                if (any) { if (patchEnd < 0) patchEnd = x; gap = 0; continue; }
                if (patchEnd < 0 || (++gap <= th / 3 && x >= r.Left)) continue;
                var p = patch(x + gap, patchEnd + 1);
                if (!p.IsEmpty) return p;
                patchEnd = -1; gap = 0;
            }
            return Point.Empty;
        }

        internal static int PointsToSpend(int window, int topBar, int put)
        {
            if (window >= 0) return window;
            return topBar >= 0 ? Math.Max(0, topBar - put) : -1;
        }

        public int SpentOn = -1;
        public string SavingFor;

        public bool PointsFailed;

        public bool PointsAtStop;

        public int SpendPoints(int stat, int available, int stopAt = 0)
        {
            SpentOn = stat; SavingFor = null; PointsFailed = PointsAtStop = false;
            if (available < 1) return 0;
            OcrLine button;
            using (var f = Capture())
            {
                var v = ViewOf(f);
                int right = v.Problem == null && v.Cash != null ? v.Cash.Box.X : f.Width / 2;
                button = Ocr.Read(f, new Rectangle(168, 0, Math.Max(40, right - 168), v.Problem == null ? v.Header.Bottom : 120), 3, Prep.None)
                            .FirstOrDefault(l => Parse.Has(l.Text, "POINTS"));
            }
            if (button == null) { log("Couldn't find the skill points button"); PointsFailed = true; return 0; }
            Press(button, 1000);

            List<OcrLine> lines = null;
            for (int look = 0; look < 6; look++)
            {
                if (look == 3) Press(button, 1000);
                else if (look > 0) Wait(700);
                using (var f = Capture()) lines = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None);
                if (lines.Any(SkillTitle)) break;
            }
            if (!lines.Any(SkillTitle))
            {
                log("The skill point window didn't open");
                Snapshot("skill window missing", 60);
                PointsFailed = true;
                return 0;
            }
            int pending = 0, put = 0;
            int start = -1;
            bool interrupted = false, eventShut = false;
            try
            {
                for (int i = 0; i < 40; i++)
                {
                    int points, cost, value;
                    Point plus;
                    bool unread = false;
                    using (var f = Capture())
                    {
                        lines = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None);
                        if (!ReadSkillRow(f, lines, PopupArea(f), stat, stopAt > 0, out points, out cost, out plus, out value))
                        {

                            if (!eventShut && !EventPopupX(f).IsEmpty && CloseEventPopup(f)) { eventShut = true; Wait(700); i--; continue; }

                            unread = !plus.IsEmpty && points >= 0;
                        }
                        if (!unread && cost < 0)
                        {
                            log("Skill points: " + StatNames[stat] + "'s row or cost didn't read");
                            Snapshot("skill row " + StatNames[stat], 60);
                            PointsFailed = true;
                            break;
                        }
                    }
                    if (cost > 0) PointsCost = cost;
                    points = PointsToSpend(points, available, put);
                    if (points < 0)
                    {

                        log("Skill points: the points available didn't read, in the window nor in the top bar");
                        Snapshot("skill points not read", 60);
                        PointsFailed = true;
                        break;
                    }
                    if (stopAt > 0)
                    {
                        int now = StatNow(stat, value, start, pending);
                        if (start < 0) start = value;
                        if (now >= stopAt) { PointsAtStop = true; break; }

                        if (now < 0)
                        {
                            log("Skill points: " + StatNames[stat] + "'s number didn't read, so nothing is spent past your stop at " + stopAt);
                            Snapshot("skill number " + StatNames[stat], 60);
                            PointsFailed = true;
                            break;
                        }
                    }
                    if (unread)
                    {
                        if (points < 1) break;
                        Click(plus.X, plus.Y, 450);
                        int left = -1;

                        for (int look = 0; look < 3 && (left < 0 || left == points); look++)
                        {
                            if (look > 0) Wait(400);
                            int a, c, v; Point p;
                            using (var f = Capture())
                            {
                                var now = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None);
                                ReadSkillRow(f, now, PopupArea(f), stat, false, out a, out c, out p, out v);
                                if (a >= 0 && a <= points) { left = a; lines = now; }
                            }
                        }
                        if (left < 0) { log("Skill points: " + StatNames[stat] + "'s cost didn't read, and the points left after a press didn't either"); Snapshot("skill row " + StatNames[stat], 60); PointsFailed = true; break; }
                        if (left == points)
                        {

                            if (pending == 0) SavingFor = string.Format("{0} (more than your {1} points)", StatNames[stat], points);
                            break;
                        }
                        PointsCost = points - left;
                        pending++;
                        put += points - left;
                        continue;
                    }
                    if (pending == 0 && cost > points) SavingFor = string.Format("{0} ({1} points, you have {2})", StatNames[stat], cost, points);
                    if (cost <= 0 || points < cost || plus == Point.Empty) break;
                    Click(plus.X, plus.Y, 450);
                    pending++;
                    put += cost;
                }
                if (pending > 0)
                {

                    var apply = lines.FirstOrDefault(l => Parse.Key(l.Text) == "APPIY");
                    using (var f = Capture()) apply = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None).FirstOrDefault(l => Parse.Key(l.Text) == "APPIY") ?? apply;
                    if (apply == null) { log("Skill points: APPLY didn't read - the choice isn't kept"); Snapshot("skill apply missing", 60); pending = 0; PointsFailed = true; }
                    else { Press(apply, 900); using (var f = Capture()) lines = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None); }
                }
            }
            catch (Exception) { interrupted = true; throw; }
            finally
            {

                var title = lines.FirstOrDefault(SkillTitle);
                var close = lines.FirstOrDefault(l => Parse.Key(l.Text) == "DONE")
                            ?? (title == null ? null : lines.FirstOrDefault(l => (l.Text.Trim() == "x" || l.Text.Trim() == "X") && l.Box.X > title.Box.Right && Math.Abs(l.CenterY - title.CenterY) < 2 * title.Box.Height));
                if (close != null && !interrupted) { Check(); Guard(close.Text); Win.Click(close.CenterX, close.CenterY); Thread.Sleep(700); }
                else if (title != null && !interrupted)
                {

                    Point x;
                    using (var f = Capture()) x = SkillWindowX(f, title, PopupArea(f));
                    if (!x.IsEmpty) { Check(); Guard("X"); Win.Click(x.X, x.Y); Thread.Sleep(700); }
                }
            }
            return pending;
        }

        readonly HashSet<string> refused = new HashSet<string>();

        void Guard(string text)
        {
            GuardText(text);
            NotDisconnected();
            ReadTrace.Pressing(text);
        }

        void GuardText(string text)
        {
            string why = NeverPress.Why(text);
            if (why == null) return;
            if (refused.Add(Parse.Key(text) + "|" + why))
            {
                log("Refused to press \"" + (text ?? "").Trim() + "\" (" + why + ": on the never-press list) - skipping that for now");
                Snapshot("never press " + why);
            }
            throw new NeverPressException(text, why);
        }

        void NotDisconnected()
        {
            using (var f = Win.Capture())
                if (DisconnectShowing(f)) throw new WindowChangedException(Disconnected);
        }

        internal static bool DisconnectShowing(Frame f)
        {
            if (DialogGrey(f) < 0.4) return false;
            var lines = Ocr.Read(f, new Rectangle(f.Width * 18 / 100, f.Height * 12 / 100, f.Width * 64 / 100, f.Height * 80 / 100), 2, Prep.None);

            return DisconnectIn(null, lines) != null || ForeignWindow(f, lines) != null;
        }

        void Press(OcrLine button, int waitMs) { Press(button.Text, button.CenterX, button.CenterY, waitMs); }

        void Press(string text, int x, int y, int waitMs)
        {
            Guard(text);
            if (OnlyNavigate && !NavigationPress(text, x, y)) RefuseInCheck(text);
            Click(x, y, waitMs);
        }

        public sealed class CrewTotals
        {
            public int Attack = -1, Defense = -1, Henchmen = -1, Slots = -1;
            public bool Read { get { return Attack >= 0 && Defense >= 0; } }
            public override string ToString() { return Read ? "+" + Attack + " attack, +" + Defense + " defense" : "totals not read"; }
        }

        static readonly Regex CrewTotal = new Regex(@"(?:\+|•)\s*([0-9][0-9,]{0,6})\s*(ATTACK|DEFENSE)\b", RegexOptions.IgnoreCase);

        static readonly Regex TotalAlone = new Regex(@"^\s*(?:\+|•)\s*[0-9][0-9,]{0,6}\s*$");

        internal static List<OcrLine> TotalsWrapped(List<OcrLine> lines)
        {
            var all = new List<OcrLine>();
            foreach (var n in lines.Where(l => TotalAlone.IsMatch(l.Text)))
            {
                int h = Math.Max(8, n.Box.Height);
                var word = lines.FirstOrDefault(l => Regex.IsMatch(l.Text, @"^\s*(\S\s+)?(ATTACK|DEFENSE)\s*$", RegexOptions.IgnoreCase) && l.Box.Y >= n.CenterY && l.Box.Y <= n.Box.Bottom + h
                                                     && l.Box.X < n.Box.Right && l.Box.Right > n.Box.X);
                if (word != null) all.Add(new OcrLine { Text = n.Text.Trim() + " " + Regex.Match(word.Text, "ATTACK|DEFENSE", RegexOptions.IgnoreCase).Value, Box = Rectangle.Union(n.Box, word.Box) });
            }
            return all;
        }

        public CrewTotals ReadCrewTotals(Frame f)
        {
            var t = new CrewTotals();
            var area = PageArea(f);
            foreach (var prep in new[] { Prep.None, Prep.DarkText, Prep.WhiteText })
            {
                var lines = Ocr.Read(f, area, PageScale(f), prep);
                if (t.Henchmen < 0)
                    foreach (var l in CountWrapped(lines))
                    {
                        int hn, hm;
                        if (HenchmenCount(l.Text, out hn, out hm)) { t.Henchmen = hn; t.Slots = hm; break; }
                    }

                lines = lines.Concat(TotalsWrapped(lines)).ToList();
                var found = lines.SelectMany(l => CrewTotal.Matches(l.Text).Cast<Match>().Select(m => new { L = l, M = m })).ToList();
                foreach (var a in found.Where(x => !t.Read && x.M.Groups[2].Value.ToUpperInvariant() == "ATTACK").OrderBy(x => x.L.Box.Y))
                {
                    var d = found.FirstOrDefault(x => x.M.Groups[2].Value.ToUpperInvariant() == "DEFENSE"
                                                      && (x.L == a.L ? x.M.Index > a.M.Index
                                                          : x.L.Box.X > a.L.Box.Right && Math.Abs(x.L.CenterY - a.L.CenterY) <= Math.Max(a.L.Box.Height, x.L.Box.Height) / 2 + 2));
                    if (d == null) continue;
                    t.Attack = int.Parse(a.M.Groups[1].Value.Replace(",", ""));
                    t.Defense = int.Parse(d.M.Groups[1].Value.Replace(",", ""));
                    break;
                }

                if (t.Read && t.Henchmen >= 0) return t;
            }
            return t;
        }

        internal OcrLine FindAutoEquip(Frame f, out Rectangle box, out string why)
        {
            box = Rectangle.Empty;
            var lines = SplitHeaderLine(f, CrewHeaderRead(f), "AUTOEQUIPBEST");

            var button = lines.FirstOrDefault(l => Parse.Key(l.Text) == "AUTOEQUIPBEST") ?? LostAuto(lines, "EQUIPBEST")
                ?? lines.FirstOrDefault(l => { string k = Parse.Key(l.Text); return k.StartsWith("AUTOEQ") && (View.Distance(k, "AUTOEQUIPBEST") <= 2 || View.Distance(k, "AUTOEQUIP") <= 1); });
            if (button == null)
            {
                why = lines.Any(l => Parse.Key(l.Text).Contains("AUTOEQUIP")) ? "its text ran together with other words" : "it wasn't found on the Crew page";
                return null;
            }
            var b = ButtonBox(f, button.Box);
            if (!HeaderFrameFits(f, b, button.Box))
            {
                why = "its button's frame wasn't found around it";
                return null;
            }
            var other = lines.FirstOrDefault(l => l != button && !button.Box.Contains(l.Box) && b.Contains(l.CenterX, l.CenterY));
            if (other != null) { why = "\"" + other.Text + "\" is inside its frame too"; return null; }
            foreach (var u in lines.Where(l => Parse.Key(l.Text).Contains("UNEQUIP")))
            {
                var ub = ButtonBox(f, u.Box);
                if (u.Box.IntersectsWith(b) || (!ub.IsEmpty && ub.IntersectsWith(b))) { why = "UNEQUIP ALL's box touches its box"; return null; }
            }
            box = b;
            why = null;
            return button;
        }

        internal static OcrLine LostAuto(List<OcrLine> lines, string key)
        {
            var l = lines.FirstOrDefault(x => Parse.Key(x.Text) == key);

            if (l == null)
            {
                var m = lines.FirstOrDefault(x => { string k = Parse.Key(x.Text); return k.EndsWith(key) && k.Length - key.Length >= 2 && k.Length - key.Length <= 5 && !k.StartsWith("UN"); });
                if (m == null) return null;
                var words = m.Text.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                return new OcrLine { Text = "AUTO " + string.Join(" ", words.Skip(words.Length > 1 ? 1 : 0)).ToUpperInvariant(), Box = m.Box };
            }
            int add = l.Box.Width * 5 / Math.Max(1, l.Text.Trim().Length);
            return new OcrLine { Text = "AUTO " + l.Text.Trim(), Box = Rectangle.FromLTRB(l.Box.X - add, l.Box.Y, l.Box.Right, l.Box.Bottom) };
        }

        internal bool HeaderFrameFits(Frame f, Rectangle b, Rectangle text)
        {
            int h = Math.Max(8, text.Height);
            int wide = Math.Max(2 * text.Width + 4 * h, PageArea(f).Width / 3);
            return !b.IsEmpty && b.Contains(text) && b.Width <= wide && b.Height <= 5 * h;
        }

        static List<OcrLine> SplitHeaderLine(Frame f, List<OcrLine> lines, string key)
        {
            lines = HeaderWrapped(lines);
            if (lines.Any(l => Parse.Key(l.Text) == key)) return lines;
            var joined = lines.FirstOrDefault(l => Parse.Key(l.Text).Contains(key));
            if (joined == null) return lines;
            int h = Math.Max(8, joined.Box.Height);
            var words = Ocr.ReadWords(f, Rectangle.Inflate(joined.Box, h, h / 2), View.ScaleFor(h), Prep.None, true)
                           .Where(w => w.CenterY >= joined.Box.Y && w.CenterY <= joined.Box.Bottom).OrderBy(w => w.Box.X).ToList();
            for (int i = 0; i < words.Count; i++)
            {
                string acc = "";
                for (int j = i; j < words.Count && key.StartsWith(acc + Parse.Key(words[j].Text)); j++)
                {
                    acc += Parse.Key(words[j].Text);
                    if (acc != key) continue;
                    var own = words.GetRange(i, j - i + 1);
                    var button = new OcrLine
                    {
                        Text = string.Join(" ", own.Select(w => w.Text)),
                        Box = own.Skip(1).Aggregate(own[0].Box, (r, w) => Rectangle.Union(r, w.Box)),
                    };
                    return lines.Where(l => l != joined).Concat(new[] { button }).Concat(words.Where(w => !own.Contains(w))).ToList();
                }
            }
            return lines;
        }

        internal static List<OcrLine> HeaderWrapped(List<OcrLine> lines)
        {
            return JoinWrapped(JoinWrapped(lines, t => Parse.Key(t) == "AUTOSORT", t => Parse.Key(t) == "CREW"),
                               t => Parse.Key(t) == "AUTOEQUIP", t => Parse.Key(t) == "BEST");
        }

        internal List<OcrLine> CrewHeaderRead(Frame f)
        {
            var area = PageArea(f);
            int scale = PageScale(f);
            var lines = Ocr.Read(f, area, scale, Prep.None);
            Func<List<OcrLine>, bool> any = ls => ls.Any(l => { string k = Parse.Key(l.Text); return k.Contains("AUTOEQUIP") || k.Contains("UNEQUIP") || k.Contains("AUTOSORT") || k.Contains("GEARSET"); });
            if (any(lines)) return lines;
            var column = lines.Where(l => { string k = Parse.Key(l.Text); return k == "HENCHMAN" || k == "POWER" || k == "HENCHMANPOWER"; }).OrderBy(l => l.Box.Y).FirstOrDefault();
            int bottom = column != null ? column.Box.Y - 2 : area.Y + area.Height / 5;
            if (bottom - area.Y < 20) return lines;
            var strip = new Rectangle(area.X, area.Y, area.Width, bottom - area.Y);
            foreach (var t in new[] { Tuple.Create(scale, Prep.DarkText), Tuple.Create(Math.Max(1, scale - 1), Prep.None) })
            {
                var again = Ocr.Read(f, strip, t.Item1, t.Item2);
                if (!any(again)) continue;
                return lines.Where(l => l.CenterY >= bottom).Concat(again).ToList();
            }

            var boxes = GoldFrames(f, strip);
            if (boxes.Count == 0) return lines;
            var inside = new List<OcrLine>();
            foreach (var b in boxes)
            {
                int inset = Math.Max(3, b.Height / 6);
                var read = Ocr.Read(f, Rectangle.Inflate(b, -inset, -inset), scale, Prep.None).Where(l => l.Text.Trim().Length > 0).OrderBy(l => l.Box.X).ToList();
                if (read.Count == 0) continue;
                inside.Add(new OcrLine { Text = string.Join(" ", read.Select(l => l.Text.Trim())), Box = read.Skip(1).Aggregate(read[0].Box, (r, l) => Rectangle.Union(r, l.Box)) });
            }
            if (!any(inside)) return lines;
            return lines.Where(l => !boxes.Any(b => b.Contains(l.CenterX, l.CenterY))).Concat(inside).ToList();
        }

        internal static List<Rectangle> GoldFrames(Frame f, Rectangle area)
        {
            area.Intersect(new Rectangle(0, 0, f.Width, f.Height));
            var boxes = new List<Rectangle>();
            if (area.Width < 20 || area.Height < 20) return boxes;
            int minLen = Math.Max(40, area.Height / 3), minH = Math.Max(12, area.Height / 8);
            Func<Color, bool> gold = c => c.R >= 170 && c.G >= 130 && c.B <= 110 && c.R - c.B >= 100 || EventOrange(c);

            Func<Color, bool> pale = c => gold(c) || c.R >= 150 && c.G >= 120 && c.B <= 140 && c.R - c.B >= 60;
            var runs = new List<int[]>();
            var paleRuns = new List<int[]>();
            for (int y = area.Top; y < area.Bottom; y++)
            {
                int start = -1, paleStart = -1;
                for (int x = area.Left; x <= area.Right; x++)
                {
                    var c = x < area.Right ? f.Pixel(x, y) : Color.Black;
                    bool g = x < area.Right && gold(c), p = x < area.Right && pale(c);
                    if (g && start < 0) start = x;
                    else if (!g && start >= 0) { if (x - start >= minLen) runs.Add(new[] { y, start, x - 1 }); start = -1; }
                    if (p && paleStart < 0) paleStart = x;
                    else if (!p && paleStart >= 0) { if (x - paleStart >= minLen) paleRuns.Add(new[] { y, paleStart, x - 1 }); paleStart = -1; }
                }
            }
            foreach (var top in runs)
            {
                Func<int[], bool> under = r => r[0] - top[0] >= minH && Math.Abs(r[1] - top[1]) <= 4 && Math.Abs(r[2] - top[2]) <= 4;
                var bottom = runs.FirstOrDefault(under) ?? paleRuns.FirstOrDefault(under);
                if (bottom == null) continue;
                var b = Rectangle.FromLTRB(Math.Min(top[1], bottom[1]), top[0], Math.Max(top[2], bottom[2]) + 1, bottom[0] + 1);
                if (boxes.Any(o => o.IntersectsWith(b))) continue;
                boxes.Add(b);
            }
            return boxes.OrderBy(b => b.Y).ThenBy(b => b.X).ToList();
        }

        static readonly string UnequipKey = Parse.Key("UNEQUIP ALL");

        internal OcrLine FindUnequipAll(Frame f, out Rectangle box, out string why)
        {
            box = Rectangle.Empty;
            var lines = SplitHeaderLine(f, CrewHeaderRead(f), UnequipKey);
            var button = lines.FirstOrDefault(l => Parse.Key(l.Text) == UnequipKey);
            if (button == null)
            {
                why = lines.Any(l => Parse.Key(l.Text).Contains("UNEQUIP")) ? "its text ran together with other words" : "it wasn't found on the Crew page";
                return null;
            }
            var b = ButtonBox(f, button.Box);
            if (!HeaderFrameFits(f, b, button.Box))
            {
                why = "its button's frame wasn't found around it";
                return null;
            }
            var other = lines.FirstOrDefault(l => l != button && b.Contains(l.CenterX, l.CenterY));
            if (other != null) { why = "\"" + other.Text + "\" is inside its frame too"; return null; }
            foreach (var u in lines.Where(l => Parse.Key(l.Text).Contains("AUTOEQUIP")))
            {
                var ub = ButtonBox(f, u.Box);
                if (u.Box.IntersectsWith(b) || (!ub.IsEmpty && ub.IntersectsWith(b))) { why = "AUTO EQUIP BEST's box touches its box"; return null; }
            }
            box = b;
            why = null;
            return button;
        }

        public bool UnequipAll(out bool pressed, out string why)
        {
            pressed = false;
            if (!OpenTab(Tab.Crew)) { why = "the Crew tab didn't open"; return false; }
            ScrollPage(0.62, 40);
            Wait(400);
            OcrLine button;
            Rectangle box;
            CrewTotals before;
            using (var f = Capture()) { before = ReadCrewTotals(f); button = FindUnequipAll(f, out box, out why); }
            for (int again = 0; again < 4 && button == null; again++)
            {

                CloseTerritoryToasts();
                CloseRulingOverPage();
                Wait(1500);
                using (var f = Capture()) { before = ReadCrewTotals(f); button = FindUnequipAll(f, out box, out why); }
            }
            if (button == null) { Snapshot("unequip all not pressed", 60); return false; }

            using (var f = Capture())
                if (!ReadCrew(f).Page || ReadDismissWindow(f) != null) { why = "a window is open over the Crew page"; return false; }
            if (Parse.Key(button.Text) != UnequipKey || box.IsEmpty || !box.Contains(button.Box)) throw new NeverPressException(button.Text, "not the crew's UNEQUIP ALL");
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(button.Text);
            Click(box.X + box.Width / 2, box.Y + box.Height / 2, 900);
            pressed = true;
            Snapshot("crew unequip all", 0, true);
            for (int look = 0; look < 3; look++)
            {
                using (var f = Capture())
                {
                    var popup = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None);
                    CheckForPurchasePrompt(popup);
                    if (popup.Any(l => { string k = Parse.Key(l.Text); return k.Contains("CONFIRM") || k.Contains("AREYOUSURE") || k == "YES" || k == "NO" || k == "CANCEI"; }))
                    {
                        why = "a window came up: \"" + string.Join(" ", popup.Select(l => l.Text)) + "\"";
                        Snapshot("crew unequip all window", 0, true);
                        return false;
                    }
                    var after = ReadCrewTotals(f);
                    string toast = ToastIn(f);

                    if ((before.Read && after.Read && after.Attack < before.Attack && after.Defense < before.Defense)
                        || (toast != null && (Parse.Has(toast, "UNEQUIP") || Parse.Has(toast, "NOTHING EQUIPPED"))) || NothingEquipped(f))
                    {
                        why = null;
                        return true;
                    }
                }
                Wait(700);
            }
            why = "the totals didn't go down";
            Snapshot("crew unequip all no change", 60);
            return false;
        }

        internal static bool IsEquipToast(string t)
        {

            return t != null && (Parse.Has(t, "EQUIPPED") || Parse.Has(t, "ALREADY")) && Parse.Has(t, "BEST") && !Parse.Has(t, "NOTHING");
        }

        static readonly Regex GearEmpty = new Regex(@"\b(WEAPON|ARMOR|VEHICLE)\s*[:;.,]?\s*EMPTY\b|\bEQUIP\s*(WEAPON|ARMOR|VEHICLE)\b", RegexOptions.IgnoreCase);

        static readonly Regex GearKind = new Regex(@"\b(COMMON|UNCOMMON|RARE|EPIC|LEGENDARY|MYTHIC|SECRET|FORBIDDEN)\s*(WEAPON|ARMOR|VEHICLE)\b", RegexOptions.IgnoreCase);

        internal bool NothingEquipped(Frame f)
        {
            int empty = 0;
            var area = PageArea(f);
            foreach (var l in Ocr.Read(f, area, PageScale(f), Prep.None))
            {
                if (GearKind.IsMatch(l.Text)) return false;

                if (l.CenterX > area.X + area.Width * 0.45 && RarityOf(Parse.Key(l.Text)) >= 0) return false;
                empty += GearEmpty.Matches(l.Text).Count;
            }
            return empty >= 6;
        }

        internal static Rectangle ButtonBox(Frame f, Rectangle text)
        {
            int y = text.Y + text.Height / 2, gap = Math.Max(3, text.Height / 2), x = text.X - gap;
            var face = f.Pixel(x, y);
            if (Math.Abs(Shade(f.Pixel(x - 2, y)) - Shade(face)) > 4 || Math.Abs(Shade(f.Pixel(text.Right + gap, y)) - Shade(face)) > 4) return Rectangle.Empty;
            int maxW = 2 * text.Width + 40, maxH = 5 * Math.Max(8, text.Height);
            int l = FrameEdge(f, x, y, -1, 0, face, maxW), r = FrameEdge(f, text.Right + gap, y, 1, 0, face, maxW);
            int t = FrameEdge(f, x, y, 0, -1, face, maxH), b = FrameEdge(f, x, y, 0, 1, face, maxH);
            if (l < 0 || r < 0 || t < 0 || b < 0) return Rectangle.Empty;
            return Rectangle.FromLTRB(l, t, r + 1, b + 1);
        }

        static int Shade(Color c) { return (c.R + c.G + c.B) / 3; }

        static int FrameEdge(Frame f, int x, int y, int dx, int dy, Color face, int max)
        {
            int shade = Shade(face);
            bool ring = false;
            for (int i = 0; i < max; i++, x += dx, y += dy)
            {
                if (x < 3 || y < 3 || x >= f.Width - 3 || y >= f.Height - 3) return -1;
                if (Shade(f.Pixel(x, y)) >= shade - 8) continue;
                bool frame = false;
                for (int k = 1; k <= 3 && !frame; k++) frame = Shade(f.Pixel(x - k * dx, y - k * dy)) > shade + 6;
                if (!frame && !ring)
                {
                    int k = 1;
                    while (k <= 3 && Shade(f.Pixel(x + k * dx, y + k * dy)) <= shade + 6) k++;

                    if (k <= 3) { ring = true; x += (k - 1) * dx; y += (k - 1) * dy; i += k - 1; continue; }
                }
                if (!frame) return -1;
                return dx != 0 ? x - dx : y - dy;
            }
            return -1;
        }

        public sealed class EquipResult
        {
            public CrewTotals Before, After;
            public string Window;
            public bool Confirmed, Unchanged, Bare;
            public int Presses;

            public bool GearOn { get { return Window == null && (Confirmed || Unchanged); } }
        }

        public EquipResult EquipBest()
        {
            if (!OpenTab(Tab.Crew)) return null;
            var r = new EquipResult();
            bool crewAgain = false;
            for (int press = 0; press < 2 && !r.Confirmed && r.Window == null; press++)
            {
                OcrLine button;
                Rectangle box;
                string why;
                CrewTotals before;
                using (var f = Capture()) { before = ReadCrewTotals(f); button = FindAutoEquip(f, out box, out why); }

                for (int again = 0; again < 4 && button == null; again++)
                {

                    CloseTerritoryToasts();

                    CloseRulingOverPage();
                    Wait(1500);

                    bool onCrew;
                    using (var f = Capture()) onCrew = OnTab(f, Tab.Crew);
                    if (!onCrew && !crewAgain)
                    {
                        crewAgain = true;
                        log("AUTO EQUIP BEST: the game left the Crew page - opening it again");
                        if (!OpenTab(Tab.Crew)) return press == 0 ? null : r;
                    }
                    using (var f = Capture()) { before = ReadCrewTotals(f); button = FindAutoEquip(f, out box, out why); }
                }
                if (button == null)
                {
                    log("Didn't press AUTO EQUIP BEST: " + why);
                    Snapshot("auto equip best not pressed", 60);
                    return press == 0 ? null : r;
                }

                if (!before.Read) { Wait(700); using (var f = Capture()) before = ReadCrewTotals(f); }
                if (press == 0 || !r.Before.Read) r.Before = before;

                Press(button.Text, box.X + box.Width / 2, box.Y + box.Height / 2, 900);
                r.Presses++;
                for (int look = 0; look < 3; look++)
                {
                    if (look > 0) Wait(700);
                    using (var f = Capture())
                    {
                        var popup = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None);
                        CheckForPurchasePrompt(popup);

                        if (popup.Any(l => { string k = Parse.Key(l.Text); return k.Contains("CONFIRM") || k.Contains("AREYOUSURE") || k == "YES" || k == "NO"; }))
                            r.Window = string.Join(" ", popup.Select(l => l.Text));
                        r.After = ReadCrewTotals(f);
                        string toast = ToastIn(f);

                        if (!IsEquipToast(toast)) { string framed; if (!AnyToastX(f, out framed).IsEmpty) toast = framed; }
                        r.Confirmed = IsEquipToast(toast)
                                      || (r.Before.Read && r.After.Read && (r.After.Attack != r.Before.Attack || r.After.Defense != r.Before.Defense));
                        r.Bare = NothingEquipped(f);
                    }
                    if (r.Confirmed || r.Window != null) break;
                }
            }

            r.Unchanged = !r.Confirmed && r.Window == null && r.Presses >= 2 && !r.Bare && r.Before.Read && r.After != null && r.After.Read;
            return r;
        }

        public sealed class ShopItem
        {
            public string Name, PriceText;
            public double Price = -1;
            public bool Gold;
            public int Owned = -1;
            public int Rarity = -1;
            public OcrLine Buy;
            public bool BuyGold;
            public bool PriceSure;
            public bool SoldOut;
            public override string ToString() { return (Name ?? "an item") + " (" + (Gold ? Price + " gold" : SafehouseInfo.Money(Price)) + ")"; }
        }

        public sealed class ShopPage
        {
            public Rectangle Cash;
            public int StockSeconds = -1;
            public List<ShopItem> Items = new List<ShopItem>();
            public string Signature = "";
        }

        static readonly Regex OwnedRx = new Regex(@"[O0]\s?[.,']?\s?(?:w|vv|v)\s?ned\s*[:;.]?\s*([0-9OoIlS,]{1,7})", RegexOptions.IgnoreCase);

        internal static int OwnedIn(string text)
        {
            var m = OwnedRx.Match(text ?? "");
            int n;
            return m.Success && int.TryParse(Parse.Digits(m.Groups[1].Value), out n) ? n : -1;
        }

        public static readonly string[] Rarities = { "COMMON", "UNCOMMON", "RARE", "EPIC", "LEGENDARY", "MYTHIC", "SECRET", "FORBIDDEN", "EXOTIC" };

        public ShopPage ReadShop(Frame f, bool soldOutToo = false)
        {
            var area = PageArea(f);
            var lines = Ocr.Read(f, area, PageScale(f), Prep.None);
            var equipment = lines.FirstOrDefault(l => Parse.Key(l.Text).Contains("EQUIPMENT"));
            var robux = lines.FirstOrDefault(l => Parse.Key(l.Text).Contains("ROBUXSHOP"));

            if (robux == null && equipment != null)
                robux = lines.FirstOrDefault(l => Parse.Key(l.Text).StartsWith("ROBUX") && l.Box.X > equipment.Box.Right
                                                  && Math.Abs(l.CenterY - equipment.CenterY) < Math.Max(8, equipment.Box.Height));
            if (equipment == null || robux == null || robux.Box.X <= equipment.Box.X) return null;
            int h = Math.Max(8, equipment.Box.Height);
            var page = new ShopPage();
            int right = robux.Box.X - Math.Max(4, h / 3);
            page.Cash = Rectangle.FromLTRB(area.Left, equipment.Box.Bottom, right, area.Bottom);
            var stock = lines.FirstOrDefault(l => Parse.Key(l.Text).Contains("NEWSTOCK"));
            if (stock != null)
            {
                var m = Regex.Match(stock.Text, @"([0-9OoIl]{1,2})\s*[:.]\s*([0-9OoIlS]{2})\s*$");
                int mm, ss;
                if (m.Success && int.TryParse(Parse.Digits(m.Groups[1].Value), out mm) && int.TryParse(Parse.Digits(m.Groups[2].Value), out ss)) page.StockSeconds = mm * 60 + ss;
            }

            var tabKeys = new[] { "ALL", "WEAPONS", "ARMOR", "VEHICLES", "CRATES", "COSMETICS" }.Select(Parse.Key).ToList();
            var tabs = lines.Where(l => l.Box.Right <= right && l.Box.Y > equipment.Box.Bottom && tabKeys.Contains(Parse.Key(l.Text))).ToList();

            var topTab = tabs.OrderBy(l => l.Box.Y).FirstOrDefault();
            if (topTab != null) tabs = tabs.Where(l => Math.Abs(l.CenterY - topTab.CenterY) <= Math.Max(4, topTab.Box.Height)).ToList();
            int listTop = tabs.Count >= 2 ? tabs.Max(l => l.Box.Bottom) : equipment.Box.Bottom;
            var inCash = lines.Where(l => l.Box.Right <= right && l.Box.Y > listTop).ToList();
            page.Signature = string.Join("|", inCash.Select(l => Parse.Key(l.Text)));

            var buys = inCash.Where(l => Parse.Key(l.Text) == "BUY").ToList();
            foreach (var d in Ocr.Read(f, Rectangle.FromLTRB(area.Left, equipment.Box.Bottom, right, area.Bottom), PageScale(f), Prep.DarkText))
                if (Parse.Key(d.Text) == "BUY" && d.Box.Right <= right && !buys.Any(b => b.Box.IntersectsWith(d.Box))) buys.Add(d);

            foreach (var face in ShopFaces(f, page.Cash, h).Concat(ShopFaces(f, page.Cash, h, true).Where(g => g.Top > listTop && !inCash.Any(l => l.Box.IntersectsWith(g)))))
            {
                if (buys.Any(b => b.Box.IntersectsWith(face))) continue;
                var alone = new[] { Tuple.Create(PageScale(f) + 1, Prep.None), Tuple.Create(PageScale(f) + 1, Prep.Contrast), Tuple.Create(PageScale(f) + 2, Prep.None), Tuple.Create(PageScale(f) + 2, Prep.Contrast) }
                    .Select(t => Ocr.Read(f, face, t.Item1, t.Item2).FirstOrDefault(l => Parse.Key(l.Text) == "BUY" && l.Box.Right <= right)).FirstOrDefault(l => l != null);
                if (alone != null) buys.Add(alone);
            }

            var soldOut = new HashSet<OcrLine>();
            if (soldOutToo)
                foreach (var l in inCash)
                {
                    string k = Parse.Key(l.Text);
                    if ((k == Parse.Key("SOLD OUT") || k == Parse.Key("SOLD")) && !buys.Any(b => b.Box.IntersectsWith(l.Box))) { buys.Add(l); soldOut.Add(l); }
                }
            foreach (var b in buys.OrderBy(l => l.Box.Y))
            {
                int bh = Math.Max(8, b.Box.Height);

                var above = inCash.Where(l => l != b && l.Box.Bottom <= b.Box.Y + bh / 3 && b.Box.Y - l.Box.Bottom < 2 * bh
                                              && l.Box.Right > b.Box.X && l.Box.X < b.Box.Right && Regex.IsMatch(l.Text, "[0-9]")).ToList();

                var price = above.Where(l => l.Text.Contains("$") && GreenInk(f, l.Box)).OrderByDescending(l => l.Box.Right).FirstOrDefault()
                            ?? above.OrderByDescending(l => l.Box.Bottom).FirstOrDefault();

                if (price == null && tabs.Count >= 2 && b.Box.Y - listTop < 3 * bh) continue;

                var it = new ShopItem { Buy = b, BuyGold = !soldOut.Contains(b) && GoldFace(f, b.Box), SoldOut = soldOut.Contains(b) };
                if (price != null)
                {
                    it.PriceText = price.Text.Trim();
                    double v;
                    if (Regex.IsMatch(it.PriceText, @"R\s?\$")) continue;

                    if (it.PriceText.Contains("$")) { v = ShopLinePrice(it.PriceText); if (v >= 0 && GreenInk(f, price.Box)) it.Price = v; }
                    else
                    {

                        string rest = Regex.Replace(it.PriceText, "[GC]OLD|BARS?", "", RegexOptions.IgnoreCase), d = Parse.Digits(rest);
                        var amount = Regex.Match(it.PriceText, @"(?<![0-9A-Za-z])([0-9]{1,7})\s*[GC][O0][LI1]D", RegexOptions.IgnoreCase);
                        if (amount.Success) { it.Gold = true; it.Price = double.Parse(amount.Groups[1].Value); }
                        else if (rest.Length < it.PriceText.Length && d.Length > 0 && d.Length <= 7 && !Regex.IsMatch(rest, "[A-Za-z]{2}")
                                 && !Regex.IsMatch(rest, "[0-9][A-HJ-NP-RT-Za-km-np-rt-z]|[A-HJ-NP-RT-Za-km-np-rt-z][0-9]"))
                        { it.Gold = true; it.Price = double.Parse(d); }
                    }
                }

                if (it.Price < 0 && (it.BuyGold || (it.PriceText ?? "").Contains("$")) && !Regex.IsMatch(it.PriceText ?? "", @"R\s?\$"))
                {
                    string again;
                    double v2 = RereadShopPrice(f, b, page.Cash, out again);
                    if (v2 >= 0) { it.Price = v2; it.PriceText = again; }

                    else if (!(it.PriceText ?? "").Contains("$"))
                    {
                        int bh2 = Math.Max(8, b.Box.Height);
                        var band = Rectangle.Intersect(Rectangle.FromLTRB(b.Box.X - 3 * bh2, b.Box.Y - 3 * bh2, b.Box.Right + 3 * bh2, b.Box.Y - bh2 / 4), page.Cash);
                        string goldText = band.Width < 10 || band.Height < 5 ? null
                            : new[] { PageScale(f) + 1, PageScale(f) + 2 }.Select(z => string.Join(" ", Ocr.Read(f, band, z, Prep.None).Select(l => l.Text)))
                                                                          .FirstOrDefault(t => !t.Contains("$") && Regex.IsMatch(t, @"[GC]OLD|BARS", RegexOptions.IgnoreCase));
                        if (goldText != null)
                        {
                            it.Gold = true;
                            it.PriceText = goldText.Trim();
                            var d = Regex.Matches(goldText, "[0-9]+").Cast<Match>().ToList();

                            var amount = Regex.Match(goldText, @"(?<![0-9A-Za-z])([0-9]{1,7})\s*[GC][O0][LI1]D", RegexOptions.IgnoreCase);
                            if (amount.Success) it.Price = double.Parse(amount.Groups[1].Value);
                            else if (d.Count == 1 && d[0].Value.Length <= 7 && !Regex.IsMatch(goldText, "[0-9][A-HJ-NP-RT-Za-km-np-rt-z]")) it.Price = double.Parse(d[0].Value);
                        }
                    }
                }

                else if (it.Price >= 0 && !it.BuyGold && !it.Gold && (it.PriceText ?? "").Contains("."))
                {
                    string again;
                    double v2 = RereadShopPrice(f, b, page.Cash, out again);
                    if (v2 > it.Price) { it.Price = v2; it.PriceText = again; }
                }

                int top = (price != null ? price.Box.Y : b.Box.Y - 2 * bh) - bh / 2, bottom = b.Box.Bottom + bh / 2;
                int leftOf = Math.Min(b.Box.X, price != null ? price.Box.X : b.Box.X) - bh / 2;

                var card = inCash.Where(l => l.Box.X + l.Box.Width / 2 < leftOf && l.Box.X < leftOf - bh && l.CenterY >= top && l.CenterY <= bottom).ToList();
                var owned = card.Select(l => OwnedRx.Match(l.Text)).FirstOrDefault(m => m.Success);
                int o;
                if (owned != null && int.TryParse(Parse.Digits(owned.Groups[1].Value), out o)) it.Owned = o;
                var name = card.Where(l => !OwnedRx.IsMatch(l.Text) && !Rarities.Any(r => Parse.Key(l.Text).StartsWith(Parse.Key(r)))
                                           && !l.Text.TrimStart().StartsWith("+") && !l.Text.Contains("%")

                                           && !Parse.Key(l.Text).Contains("VIEWODDS")

                                           && Regex.Matches(l.Text, "[A-Za-z]").Count >= 3)
                               .OrderByDescending(l => l.Box.Height).ThenBy(l => l.Box.Y).FirstOrDefault();
                if (name != null)
                {

                    string nt = Regex.Replace(name.Text, @"\s+(\$|S\d|\d[\d,.]*\s*(GOLD|COLD|BARS)|GOLD\b|COLD\b).*$", "").Trim();
                    it.Name = Regex.Matches(nt, "[A-Za-z]").Count >= 3 ? nt : name.Text.Trim();
                }

                var over = card.Where(l => l != name && (name == null || l.CenterY < name.Box.Y + name.Box.Height / 3) && !l.Text.Contains("%"))
                               .OrderBy(l => l.Box.Y).ToList();
                foreach (var l in over)
                {
                    int r = ShopRarityOf(l.Text);
                    if (r >= 0) { it.Rarity = r; break; }
                }
                if (it.Rarity < 0 && (over.Count > 0 || name != null))
                {

                    Rectangle box;
                    if (name != null)
                    {
                        int nh = Math.Max(8, name.Box.Height);
                        box = Rectangle.Intersect(new Rectangle(name.Box.X - nh / 2, name.Box.Y - nh * 3 / 2, 14 * nh, nh * 3 / 2 + 2), area);
                    }
                    else box = Rectangle.Intersect(Rectangle.Inflate(over[0].Box, Math.Max(4, over[0].Box.Height / 2), Math.Max(4, over[0].Box.Height / 2)), area);
                    foreach (var t in new[] { Tuple.Create(PageScale(f) + 1, Prep.None), Tuple.Create(PageScale(f) + 1, Prep.Contrast), Tuple.Create(PageScale(f) + 2, Prep.None) })
                    {
                        if (box.Width < 10 || box.Height < 5) break;
                        it.Rarity = Ocr.Read(f, box, t.Item1, t.Item2).Select(l => ShopRarityOf(l.Text)).Where(r => r >= 0).DefaultIfEmpty(-1).First();
                        if (it.Rarity >= 0) break;
                    }
                }

                if (!it.Gold && it.Rarity >= 1 && it.Price >= 0 && it.Price < 1000)
                {
                    string again;
                    double v2 = RereadShopPrice(f, b, page.Cash, out again);
                    if (v2 >= 1000) { it.Price = v2; it.PriceText = again; }
                    else it.Price = -1;
                }
                ConfirmShopPrice(f, it, page.Cash, PageScale(f));
                page.Items.Add(it);
            }
            return page;
        }

        static List<Rectangle> ShopFaces(Frame f, Rectangle area, int h, bool grey = false)
        {
            var faces = new List<Rectangle>();
            area.Intersect(new Rectangle(0, 0, f.Width, f.Height));

            if (grey) area = Rectangle.FromLTRB(area.Left + area.Width / 2, area.Top, area.Right, area.Bottom);
            int top = -1, left = int.MaxValue, rightEnd = -1, missed = 0;
            for (int y = area.Top; y <= area.Bottom; y++)
            {

                int first = -1, last = -1, runFirst = -1, runLast = -1;
                if (y < area.Bottom)
                    for (int x = area.Left; x < area.Right; x++)
                    {
                        if (!(grey ? GreyFace(f.Pixel(x, y)) : GoldIsh(f, x, y))) continue;
                        if (runLast < 0 || x - runLast > h) runFirst = x;
                        runLast = x;
                        if (runLast - runFirst > last - first) { first = runFirst; last = runLast; }
                    }
                if (last - first >= 3 * h)
                {
                    if (top < 0) top = y;
                    left = Math.Min(left, first); rightEnd = Math.Max(rightEnd, last); missed = 0;
                    continue;
                }

                if (grey && top >= 0 && y < area.Bottom && ++missed <= 3) continue;
                if (top >= 0 && y - top >= h && rightEnd - left >= 3 * h && rightEnd - left <= 12 * h) faces.Add(Rectangle.FromLTRB(left, top, rightEnd + 1, y));
                top = -1; left = int.MaxValue; rightEnd = -1; missed = 0;
            }
            return faces;
        }

        static bool GreyFace(Color c) { return c.R >= 58 && c.R <= 86 && Math.Abs(c.R - c.G) <= 6 && c.R - c.B >= 5 && c.R - c.B <= 18; }

        static void ConfirmShopPrice(Frame f, ShopItem it, Rectangle cash, int s)
        {
            int at = (it.PriceText ?? "").LastIndexOf('$');
            if (it.Gold || it.Price <= 0 || at < 0) return;
            bool seven = Regex.IsMatch(it.PriceText.Substring(at), @"^\$\s?7\s?[.,]");
            if (!seven && it.Rarity < 5) return;
            int bh = Math.Max(8, it.Buy.Box.Height);
            var g = GreenBox(f, Rectangle.Intersect(Rectangle.FromLTRB(it.Buy.Box.X - 3 * bh, it.Buy.Box.Y - 3 * bh, it.Buy.Box.Right + 3 * bh, it.Buy.Box.Y - bh / 4), cash));
            if (g.Width < 6 || g.Height < 4) return;
            var reads = new List<string>();
            foreach (int z in new[] { s, s + 1, s + 2, s + 3 })
                foreach (var prep in new[] { Prep.None, Prep.Contrast })
                {
                    double v;
                    string t = PriceJoined(string.Join(" ", Ocr.Read(f, g, z, prep).Select(l => l.Text))).Replace(',', '.');
                    if (Regex.IsMatch(t, @"^\$[0-9]{1,3}(\.[0-9]{1,2})?[KMBT]$", RegexOptions.IgnoreCase) && Parse.Money(t, out v)) reads.Add(t.ToUpperInvariant());
                }
            if (seven)
            {
                var one = reads.Where(t => t.StartsWith("$1.")).GroupBy(t => t).OrderByDescending(x => x.Count()).FirstOrDefault();
                double v;
                if (one != null && one.Count() >= 2 && Parse.Money(one.Key, out v)) { it.Price = v; it.PriceText = one.Key + " (first read " + it.PriceText + ")"; }
            }
            it.PriceSure = reads.Count(t => { double v; return Parse.Money(t, out v) && Math.Abs(v - it.Price) <= it.Price * 0.001; }) >= 2;
        }

        double RereadShopPrice(Frame f, OcrLine buy, Rectangle cash, out string text)
        {
            text = null;
            int bh = Math.Max(8, buy.Box.Height);
            var band = Rectangle.Intersect(Rectangle.FromLTRB(buy.Box.X - 3 * bh, buy.Box.Y - 3 * bh, buy.Box.Right + 3 * bh, buy.Box.Y - bh / 4), cash);
            if (band.Width < 10 || band.Height < 5) return -1;
            int s = PageScale(f);

            var tries = new[] { s + 1, s, s + 2, s + 3 }.SelectMany(z => new[] { Tuple.Create(z, Prep.None), Tuple.Create(z, Prep.Contrast) }).ToList();
            foreach (var t in tries)
                foreach (var l in Ocr.Read(f, band, t.Item1, t.Item2).OrderByDescending(l => l.Box.Right))
                {
                    double v;

                    if (!l.Text.Contains("$") || Regex.IsMatch(l.Text, @"R\s?\$") || !(CleanPriceEnd(l.Text) || LetterRestored(l.Text)) || (v = ShopLinePrice(l.Text)) < 0 || !GreenInk(f, l.Box)) continue;
                    text = l.Text.Trim();
                    return v;
                }

            var g = GreenBox(f, band);
            if (g.Width >= 6 && g.Height >= 4)
                foreach (var t in tries)
                    foreach (var l in Ocr.Read(f, g, t.Item1, t.Item2))
                    {
                        double v;
                        if (!l.Text.Contains("$") || Regex.IsMatch(l.Text, @"R\s?\$") || !CleanPriceEnd(l.Text) || (v = ShopLinePrice(l.Text)) < 0) continue;
                        text = l.Text.Trim();
                        return v;
                    }

            if (g.Width >= 6 && g.Height >= 4)
            {
                var plain = tries.SelectMany(t => Ocr.Read(f, g, t.Item1, t.Item2)).Select(l => Regex.Match(l.Text.Trim(), @"\$\s*([0-9]{1,3}[.,][0-9])[0-9]{1,2}$"))
                                 .Where(m => m.Success).Select(m => m.Groups[1].Value.Replace(',', '.')).Distinct().ToList();
                if (plain.Count == 1)
                    foreach (int z in new[] { s, s + 1, s + 2 })
                        foreach (var l in Ocr.Read(f, g, z, Prep.DarkText))
                        {
                            var m = Regex.Match(l.Text.Trim(), @"^[5$]([0-9]{1,3}[.,][0-9])\s*([KMBT])$");
                            double v;
                            if (!m.Success || !plain[0].EndsWith(m.Groups[1].Value.Replace(',', '.')) || !Parse.Money("$" + plain[0] + m.Groups[2].Value, out v)) continue;
                            text = "$" + plain[0] + m.Groups[2].Value + " (" + l.Text.Trim() + ")";
                            return v;
                        }
            }
            return g.Width >= 6 && g.Height >= 4 && g.Width < 4 * g.Height ? ShortGreenPrice(f, g, out text) : -1;
        }

        static double ShortGreenPrice(Frame f, Rectangle g, out string text)
        {
            double v = ShortGreenPrice(f, g, 24, out text);
            return v > 0 ? v : ShortGreenPrice(f, g, 32, out text);
        }

        static double ShortGreenPrice(Frame f, Rectangle g, int tall, out string text)
        {
            text = null;
            Func<Color, int> ink = c => Math.Max(0, Math.Min(255, (c.G - Math.Max(c.R, c.B)) * 3));
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            for (int y = g.Top; y < g.Bottom; y++)
                for (int x = g.Left; x < g.Right; x++)
                    if (ink(f.Pixel(x, y)) >= 90) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            if (x1 < 0 || y1 - y0 < 6) return -1;
            int pad = Math.Max(2, (y1 - y0) / 6);
            g = Rectangle.Intersect(Rectangle.FromLTRB(x0 - pad, y0 - pad, x1 + pad + 1, y1 + pad + 1), new Rectangle(0, 0, f.Width, f.Height));
            double by = Math.Min(1.0, (double)tall / Math.Max(1, g.Height));
            int w = Math.Max(1, (int)(g.Width * by)), h = Math.Max(1, (int)(g.Height * by)), gap = Math.Max(4, h), m = h / 2 + 4;
            using (var small = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var gr = Graphics.FromImage(small))
                {
                    gr.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    gr.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    gr.DrawImage(f.Bitmap, new Rectangle(0, 0, w, h), g, GraphicsUnit.Pixel);
                }
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int v = 255 - ink(small.GetPixel(x, y));
                        small.SetPixel(x, y, Color.FromArgb(v, v, v));
                    }
                var bmp = new Bitmap(2 * m + 4 * w + 3 * gap, h + 2 * m, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var gr = Graphics.FromImage(bmp))
                {
                    gr.Clear(Color.White);
                    for (int k = 0; k < 4; k++) gr.DrawImage(small, new Rectangle(m + k * (w + gap), m, w, h), new Rectangle(0, 0, w, h), GraphicsUnit.Pixel);
                }
                bool fiveB = false;
                using (var copies = new Frame(bmp))
                    foreach (var t in new[] { Tuple.Create(1, Prep.None), Tuple.Create(2, Prep.None), Tuple.Create(1, Prep.Contrast) })
                    {
                        string read = Ocr.ReadText(copies, new Rectangle(0, 0, copies.Width, copies.Height), t.Item1, t.Item2);

                        if (Regex.Matches(read, @"(?<![$0-9A-Za-z.,])5B(?![A-Za-z0-9])").Count >= 3) fiveB = true;
                        if (fiveB && Regex.Matches(read, @"\$18(?![A-Za-z0-9.,])").Count >= 3) { text = "$1B"; return 1e9; }
                        var same = Regex.Matches(read, @"\$[1-9][0-9]?[KMBT](?![A-Za-z0-9])")
                                        .Cast<Match>().GroupBy(x => x.Value).OrderByDescending(x => x.Count()).FirstOrDefault();
                        double v;
                        if (same == null || same.Count() < 3 || !Parse.Money(same.Key, out v)) continue;
                        text = same.Key;
                        return v;
                    }
            }
            return -1;
        }

        internal static bool CleanPriceEnd(string text)
        {
            var parts = Regex.Split(PriceJoined(text), @"\s+").Where(p => Regex.IsMatch(p, "[0-9]")).ToList();

            return parts.Count > 0 && Regex.IsMatch(parts[parts.Count - 1], @"^\$?(?:[0-9][0-9.,]*[KMBT]|[0-9]{1,3}(?:[.,][0-9]{3})*)$", RegexOptions.IgnoreCase);
        }

        static Rectangle GreenBox(Frame f, Rectangle band)
        {
            band.Intersect(new Rectangle(0, 0, f.Width, f.Height));
            int l = int.MaxValue, t = int.MaxValue, r = -1, b = -1;
            for (int y = band.Top; y < band.Bottom; y++)
                for (int x = band.Left; x < band.Right; x++)
                {
                    var c = f.Pixel(x, y);
                    if (c.G >= 100 && c.G - c.R >= 30 && c.G - c.B >= 30) { l = Math.Min(l, x); t = Math.Min(t, y); r = Math.Max(r, x); b = Math.Max(b, y); }
                }
            if (r < 0) return Rectangle.Empty;
            int pad = Math.Max(3, (b - t) / 3);
            return Rectangle.Intersect(Rectangle.FromLTRB(l - pad, t - pad, r + pad + 1, b + pad + 1), band);
        }

        internal static int ShopRarityOf(string text)
        {
            string k = Parse.Key(text ?? "");
            int r = Array.FindIndex(Rarities, x => k.StartsWith(Parse.Key(x)));
            if (r >= 0) return r;
            string w = Parse.Key(Regex.Match((text ?? "").Trim(), @"^[A-Za-z0-9]+").Value);
            if (w.Length < 4) return -1;
            for (int i = 0; i < Rarities.Length; i++)
            {
                string x = Parse.Key(Rarities[i]);
                if (x.Length >= 6 && w.StartsWith(x.Substring(0, 4))) return i;
                if (x.Length >= 5 && w.Length >= x.Length - 1 && View.Distance(w.Substring(0, Math.Min(w.Length, x.Length)), x) <= 1) return i;
            }
            return -1;
        }

        static string PriceJoined(string text)
        {
            string s = Regex.Replace((text ?? "").Trim(), @"\$\s+", "$");

            s = Regex.Replace(s, @"([0-9]);([0-9])", "$1.$2");
            s = Regex.Replace(s, @"([0-9])\s+S\s?([KMBT])(?![A-Za-z])", "$1.5$2");

            s = Regex.Replace(s, @"(\$[0-9]{1,3})\s?[,.]?\s?[sS5][oO0]{2}(?![A-Za-z0-9])", "$1,500");
            s = Regex.Replace(s, @"([0-9])[vV][1lI](?![0-9A-Za-z])", "$1M");

            s = Regex.Replace(s, @"(\$[0-9]{1,3})\s?[oO]([KMBT])(?![A-Za-z])", "${1}0$2");
            return Regex.Replace(s, @"([0-9])\s+([KMBT])(?![A-Za-z])", "$1$2");
        }

        internal static double ShopLinePrice(string text)
        {
            var parts = Regex.Split(PriceJoined(text), @"\s+").Where(p => Regex.IsMatch(p, "[0-9]")).ToList();
            if (parts.Count == 0) return -1;
            Func<string, string> tidy = p => Regex.IsMatch(p, @"^\$?[0-9]{1,3}(?:\.[0-9]{3})+$") ? p.Replace('.', ',') : p;
            string last = tidy(parts[parts.Count - 1]);
            double v;
            double old = 0;
            if (last.Contains("$"))
            {
                string prev = parts.Count >= 2 ? tidy(parts[parts.Count - 2]) : "";
                bool struck = prev.Contains("$") && Regex.IsMatch(prev, "[0-9][KMBT]$", RegexOptions.IgnoreCase) && Parse.Money(prev.Substring(prev.IndexOf('$')), out old) && old > 0;

                if (!Parse.Money(last.Substring(last.IndexOf('$')), out v)) return struck ? LetterAsDigit(last.Substring(last.IndexOf('$')), old, prev) : -1;
                if (struck) return UnderStruck(last.Substring(last.IndexOf('$')), v, old, prev);
                return v;
            }
            if (parts.Count < 2) return -1;
            string before = tidy(parts[parts.Count - 2]);
            var five = Regex.Match(last, @"^5([0-9][0-9.,]*\s*[KMBT]?)$", RegexOptions.IgnoreCase);
            if (!five.Success || !before.Contains("$")) return -1;

            var unit = Regex.Match(last, "([KMBT])$", RegexOptions.IgnoreCase);
            var bare = Regex.Match(before.Substring(before.IndexOf('$')), @"^\$\s*([0-9]{1,3}(?:[.,][0-9]{1,2})?)$");
            if (!(unit.Success && bare.Success && Parse.Money("$" + bare.Groups[1].Value.Replace(',', '.') + unit.Groups[1].Value.ToUpperInvariant(), out old))
                && !Parse.Money(before.Substring(before.IndexOf('$')), out old)) return -1;
            if (old <= 0) return -1;
            var fits = new List<double>();
            foreach (var c in new[] { "$" + five.Groups[1].Value, "$1" + five.Groups[1].Value })
                if (Parse.Money(c, out v) && v < old && v >= old * 0.4) fits.Add(v);
            return fits.Count == 1 ? fits[0] : -1;
        }

        static double UnderStruck(string text, double v, double old, string oldText = null)
        {
            if (v * 100 < old) return LetterAsDigit(text, old, oldText);
            if (v < old) return v;
            var m = Regex.Match(text, @"^\$([0-9]{2,4})([KMBT])$", RegexOptions.IgnoreCase);
            if (!m.Success) return -1;
            string d = m.Groups[1].Value;
            var fits = new List<double>();
            for (int i = 1; i < d.Length; i++)
            {
                double c;
                if (Parse.Money("$" + d.Substring(0, i) + "." + d.Substring(i) + m.Groups[2].Value.ToUpperInvariant(), out c) && c < old && c >= old * 0.4) fits.Add(c);
            }
            return fits.Count == 1 ? fits[0] : -1;
        }

        internal static bool LetterRestored(string line)
        {
            var parts = Regex.Split(PriceJoined(line), @"\s+").Where(p => Regex.IsMatch(p, "[0-9]")).ToList();
            if (parts.Count < 2) return false;
            string last = parts[parts.Count - 1], prev = parts[parts.Count - 2];
            double old;
            return last.Contains("$") && prev.Contains("$") && Regex.IsMatch(prev, "[0-9][KMBT]$", RegexOptions.IgnoreCase)
                   && Parse.Money(prev.Substring(prev.IndexOf('$')), out old) && old > 0 && LetterAsDigit(last.Substring(last.IndexOf('$')), old, prev) >= 0;
        }

        static double LetterAsDigit(string text, double old, string oldText)
        {
            var unit = Regex.Match(oldText ?? "", "([KMBT])$", RegexOptions.IgnoreCase);
            var m = Regex.Match(text ?? "", @"^\$([0-9]{1,2})[.,]([0-9]+)$");
            if (!unit.Success || !m.Success) return -1;
            string whole = m.Groups[1].Value, part = m.Groups[2].Value;
            int keep = 3 - whole.Length;
            if (part.Length < keep || part.Length - keep > 2) return -1;
            double c;
            if (!Parse.Money("$" + whole + "." + part.Substring(0, keep) + unit.Groups[1].Value.ToUpperInvariant(), out c)) return -1;
            return c < old && c >= old * 0.4 ? c : -1;
        }

        internal static double LastMoney(string text)
        {
            for (int i = (text ?? "").LastIndexOf('$'); i >= 0; i = i > 0 ? text.LastIndexOf('$', i - 1) : -1)
            {
                double v;
                if (Parse.Money(text.Substring(i), out v)) return v;
            }
            return -1;
        }

        internal static bool GreenInk(Frame f, Rectangle box)
        {
            box.Intersect(new Rectangle(0, 0, f.Width, f.Height));
            int green = 0;
            for (int y = box.Top; y < box.Bottom; y++)
                for (int x = box.Left; x < box.Right; x++)
                {
                    var c = f.Pixel(x, y);
                    if (c.G >= 100 && c.G - c.R >= 30 && c.G - c.B >= 30) green++;
                }
            return green * 100 >= 3 * Math.Max(1, box.Width * box.Height);
        }

        void PressShopEntry(OcrLine label, Tab t, bool slow)
        {
            if ((t != Tab.Shop && t != Tab.Properties && t != Tab.BlackMarket) || View.Label(new List<OcrLine> { label }, View.TabLabels[t]) == null)
                throw new NeverPressException(label.Text, "not the " + View.TabLabels[t] + " entry");
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(label.Text);
            if (!slow) { Click(label.CenterX, label.CenterY, 650); return; }
            Check(); NoteLateFrame(); Win.SlowClick(label.CenterX, label.CenterY); Wait(650 + (FrameLag() > 0 ? 800 : 0));
        }

        void PressShopBuy(OcrLine buy, ShopPage page)
        {
            if (Parse.Key(buy.Text) != "BUY" || !page.Cash.Contains(buy.Box)) throw new NeverPressException(buy.Text, "a BUY outside the shop's cash list");
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(buy.Text);
            Click(buy.CenterX, buy.CenterY, 450);
        }

        bool PressSpendGold(List<OcrLine> popup, ShopItem item)
        {
            var b = SpendGoldButton(popup, item.Price);
            if (b == null) return false;
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(b.Text);
            log("Shop: the game asked to spend " + item.Price + " gold bars on " + item + " - confirmed");
            Click(b.CenterX, b.CenterY, 450);
            return true;
        }

        internal static OcrLine SpendGoldButton(List<OcrLine> lines, double price)
        {
            if (lines == null || price <= 0 || price != Math.Floor(price)) return null;
            bool title = false, cancel = false;
            OcrLine button = null;
            foreach (var l in lines)
            {
                string t = (l.Text ?? "").Trim(), k = Parse.Key(t);
                if (k == "CANCEI") cancel = true;
                var bm = Regex.Match(t, @"(?i)^SPEND\s*([0-9OoIlS,.]+)\s*[GC][O0]LD");
                if (bm.Success)
                {
                    string d = Parse.Digits(bm.Groups[1].Value);
                    long n;
                    if (!long.TryParse(d, out n) || n != (long)price) return null;
                    button = l;
                    continue;
                }
                if (Regex.IsMatch(k, "^SPEND[GC]OIDBARS")) title = true;

                var fm = Regex.Match(t, @"(?i)\bfor\s+([0-9OoIlS,.]+)\s*[GC][O0]ld");
                if (fm.Success)
                {
                    long n;
                    if (!long.TryParse(Parse.Digits(fm.Groups[1].Value), out n) || n != (long)price) return null;
                }
            }
            return title && cancel ? button : null;
        }

        public DateTime GoldShopHeldUntil = DateTime.MinValue;

        public bool StopAtRestock;

        public bool StoppedAtRestock;

        public List<ShopItem> BuyFromShop(out int stockSeconds, double keep = 0, string prefer = null,
                                          List<ShopItem> tooDear = null, double minPrice = 0, Func<ShopItem, bool> want = null, bool gold = false)
        {
            stockSeconds = -1;
            StoppedAtRestock = false;
            if (gold && DateTime.UtcNow < GoldShopHeldUntil) gold = false;
            var bought = new List<ShopItem>();
            if (!OpenTab(Tab.Shop, true)) return bought;
            ShopPage page = null;

            bool rulingClosed = false, eventShut = false, chatShut = false, reopened = false;
            for (int look = 0; look < 5 && page == null; look++)
            {
                if (look > 0) Wait(700);
                using (var f = Capture())
                {
                    page = ReadShop(f);
                    if (page == null && !rulingClosed && CloseRulingFamily(f)) { rulingClosed = true; ForgetView(); }

                    else if (page == null && look >= 1 && !eventShut && CloseEventPopup(f)) { eventShut = true; Wait(700); ForgetView(); }

                    else if (page == null && look >= 1 && !chatShut && HideChat(f)) { chatShut = true; ForgetView(); }
                }
            }
            if (page == null) { log("Shop: couldn't read the page - not buying"); Snapshot("shop not read", 60); return bought; }
            stockSeconds = page.StockSeconds;
            var stockEnd = page.StockSeconds >= 0 ? DateTime.UtcNow.AddSeconds(page.StockSeconds) : DateTime.MinValue;
            int x = page.Cash.X + page.Cash.Width / 2, y = page.Cash.Y + page.Cash.Height / 2;
            Scroll(x, y, 15);
            Wait(400);
            var tried = new HashSet<string>();
            var pressedTwice = new HashSet<string>();
            string beforeScroll = null;
            int scrolls = 0;
            ShopPage carried = null;
            double carriedCash = -1;

            bool rechecked = false;
            var doubt = new Dictionary<string, string>();
            var seenFine = new HashSet<string>();
            Func<ShopItem, double, string> doubtOf = (i, cashNow) =>
            {
                if (i.Gold || (want != null && !want(i))) return null;
                if (i.Price < 0) return i.BuyGold ? "its price didn't read" + (string.IsNullOrWhiteSpace(i.PriceText) ? "" : ", read \"" + i.PriceText.Trim() + "\"") : null;
                if (i.Price < minPrice) return null;
                if (cashNow < 0) return i.BuyGold ? "the cash on hand didn't read" : null;
                if (!i.BuyGold && i.Price <= cashNow - Math.Max(0, keep)) return "its BUY looked grey though the cash covers it";
                return null;
            };
            for (int look = 0; look < 60; look++)
            {
                double cash = -1;
                bool fromCarried = carried != null;
                if (carried != null) { page = carried; cash = carriedCash; carried = null; }
                else
                {

                    for (int again = 0; again < 3; again++)
                    {
                        if (again > 0) Wait(500);
                        using (var f = Capture()) { page = ReadShop(f); cash = ReadCash(f); }

                        if (page != null && (cash >= 0 || again > 0)) break;
                        if (page == null && again == 1) CloseTerritoryToasts();
                    }
                }
                if (page == null) break;
                if (StopAtRestock && stockEnd != DateTime.MinValue && page.StockSeconds >= 0
                    && Math.Abs((DateTime.UtcNow.AddSeconds(page.StockSeconds) - stockEnd).TotalSeconds) > 60)
                {
                    log("Shop: a new stock came in - the shop feed looks at it first, the buying goes on in 2 minutes");
                    stockSeconds = 0;
                    StoppedAtRestock = true;
                    break;
                }
                if (beforeScroll != null && page.Signature == beforeScroll) break;
                beforeScroll = null;
                foreach (var i in page.Items)
                    if (i.Name != null && i.Price >= 0 && doubtOf(i, cash) == null) { seenFine.Add(i.Name); doubt.Remove(i.Name); }
                if (tooDear != null)
                    foreach (var i in TooDear(page, cash, keep, want))
                    {
                        if (tried.Contains(ItemKey(i))) continue;
                        var had = tooDear.FirstOrDefault(d => ItemKey(d) == ItemKey(i));
                        if (had == null) tooDear.Add(i);
                        else if (had.Rarity < 0 && i.Rarity >= 0) had.Rarity = i.Rarity;
                    }

                var can = page.Items.Where(i => !tried.Contains(ItemKey(i)) && i.Price >= 0 && i.BuyGold
                                                && (i.Gold ? gold && i.Price > 0 && (want == null || want(i))
                                                           : (want == null || want(i)) && i.Price >= minPrice && cash >= 0 && i.Price <= cash - Math.Max(0, keep))).ToList();

                var next = (prefer != null ? can.FirstOrDefault(i => i.Name != null && Parse.Key(i.Name) == Parse.Key(prefer)) : null) ?? can.FirstOrDefault();
                if (next == null)
                {
                    var unsure = page.Items.Where(i => !tried.Contains(ItemKey(i)) && doubtOf(i, cash) != null).ToList();

                    if (!eventShut && unsure.Any(i => i.Price < 0))
                    {
                        eventShut = true;
                        bool shut;
                        using (var f = Capture()) shut = CloseEventPopup(f);
                        if (shut) { rechecked = false; Wait(700); continue; }
                    }
                    if (!rechecked && (fromCarried || unsure.Count > 0 || cash < 0)) { rechecked = true; Wait(400); continue; }
                    rechecked = false;
                    if (unsure.Count > 0)
                    {
                        foreach (var i in unsure.Where(i => i.Name == null || !seenFine.Contains(i.Name))) doubt[i.Name ?? "an item"] = doubtOf(i, cash);
                        if (doubt.Count > 0) Snapshot("shop card not acted on", 0, true);

                        if (unsure.Any(i => i.Price < 0)) Snapshot("shop price not read", 60, failure: false);
                    }
                    foreach (var i in page.Items) tried.Add(ItemKey(i));
                    if (scrolls++ >= 12) break;
                    beforeScroll = page.Signature;
                    Scroll(x, y, -Math.Max(1, Math.Min(4, (page.Cash.Height - 150) / 98)));
                    Wait(500);
                    continue;
                }
                tried.Add(ItemKey(next));
                rechecked = false;
                PressShopBuy(next.Buy, page);

                string toast = null;
                ShopPage after = null;
                List<OcrLine> popup = null;
                double afterCash = -1;
                bool took = false, goldConfirmed = false;

                for (int settle = 0; settle < 3 && !took; settle++)
                {
                    if (settle > 0) Wait(settle == 1 ? 500 : 1500);
                    after = null;

                    for (int again = 0; again < 3 && after == null; again++)
                    {
                        if (again > 0) Wait(500);
                        bool confirmedNow = false;
                        using (var f = Capture())
                        {
                            popup = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None);

                            if (next.Gold && !goldConfirmed && PressSpendGold(popup, next)) { goldConfirmed = confirmedNow = true; }
                            else
                            {
                            after = ReadShop(f);
                            CheckForPurchasePrompt(popup, after != null);
                            if (after != null) afterCash = ReadCash(f);

                            else if (again < 2 && CloseRulingFamily(f)) continue;

                            if (toast == null) { string t = ToastIn(f); if (t != null && (Parse.Has(t, "BOUGHT") || Parse.Has(t, "PURCHASED"))) toast = t; }

                            if (after == null && again == 1) CloseTerritoryToasts();
                            }
                        }
                        if (confirmedNow) { after = null; again = -1; Wait(700); }
                    }
                    if (after == null) break;
                    var same = after.Items.FirstOrDefault(i => i.Name != null && i.Name == next.Name);
                    took = same == null || (same != null && next.Owned >= 0 && same.Owned > next.Owned)
                           || (toast != null && (Parse.Has(toast, "BOUGHT") || Parse.Has(toast, "PURCHASED")));
                }

                if (afterCash >= 0)
                {
                    carried = after;
                    carriedCash = took && cash >= 0 && next.Price > 0 && !next.Gold ? Math.Min(afterCash, cash - next.Price) : afterCash;
                }

                if (next.Gold && (after == null || !took))
                {
                    GoldShopHeldUntil = DateTime.UtcNow.AddHours(6);
                    gold = false;
                    log("Shop: the gold buy of " + next + " didn't go through (not enough gold bars?) - no gold buys for 6 hours");
                    Snapshot("shop gold buy not taken", 0, true);
                }

                if (after == null && !next.Gold && !reopened && popup != null && popup.Any(l => { string k = Parse.Key(l.Text); return IsRulingWords(k) || k.Contains(Parse.Key("VIEW DECREES")); }))
                {
                    reopened = true;
                    log("Shop: the ruling family's window took the BUY on " + next + " - the shop opened again");
                    CloseRulingOverPage();
                    if (!OpenTab(Tab.Shop, true)) break;
                    tried.Clear();
                    carried = null;
                    beforeScroll = null;
                    continue;
                }
                if (after == null)
                {
                    log("Shop: a window came up after BUY on " + next + " - stopping the shop for now: \"" + string.Join(" ", popup.Select(l => l.Text)) + "\"");
                    Snapshot("shop window after buy", 0, true);
                    break;
                }
                if (took) bought.Add(next);

                else if (pressedTwice.Add(ItemKey(next)))
                {
                    log("Shop: BUY on " + next + " did nothing" + (toast != null ? " (\"" + toast + "\")" : "") + " - pressing it once more");
                    tried.Remove(ItemKey(next));
                }
                else
                {
                    log("Shop: BUY on " + next + " did nothing twice" + (toast != null ? " (\"" + toast + "\")" : "") + " - left for the next visit");
                    Snapshot("shop buy did nothing", 0, true);
                }
            }
            if (tooDear != null) tooDear.RemoveAll(d => bought.Any(b => ItemKey(b) == ItemKey(d)));
            foreach (var b in bought) if (b.Name != null) doubt.Remove(b.Name);
            if (doubt.Count > 0) log("Shop: couldn't buy " + string.Join(", ", doubt.Select(d => d.Key + " (" + d.Value + ")")) + " - left in the shop");
            return bought;
        }

        static string ItemKey(ShopItem i) { return Parse.Key(i.Name ?? "") + "|" + Parse.Key(i.PriceText ?? ""); }

        public static List<ShopItem> TooDear(ShopPage page, double cash, double keep = 0, Func<ShopItem, bool> want = null)
        {
            if (page == null || cash < 0) return new List<ShopItem>();
            return page.Items.Where(i => !i.Gold && i.Price > 0 && i.Price > cash - Math.Max(0, keep) && (want == null || want(i))).ToList();
        }

        public sealed class PropertyCard
        {
            public string Name = "";
            public double Income = -1;
            public double Price = -1;
            public int Level = -1;
            public OcrLine Build;

            public bool BlockFull;

            public int Gold = -1;
            public override string ToString() { return (Name.Length > 0 ? Name : "a property") + " (" + SafehouseInfo.Money(Price) + ", " + (Gold > 0 ? "+" + Gold + " gold bar" + (Gold == 1 ? "" : "s") + "/day" : "+" + SafehouseInfo.Money(Income) + "/hr") + ")"; }
        }

        public sealed class PropertiesPage
        {
            public bool Build;
            public OcrLine BuildTab, BlockTab;
            public Rectangle Area;
            public List<PropertyCard> Cards = new List<PropertyCard>();
            public int LotsUsed = -1, LotsMax = -1, LotsOpen = -1;
            public bool Full;
        }

        static readonly Regex PerLotRx = new Regex(@"\$\s?([0-9OoIlS]{1,3}(?:[,.][0-9OoIlS]{1,3})*\s?[KMBT]?)\s*/\s*h", RegexOptions.IgnoreCase);

        internal static readonly Regex GoldPerDayRx = new Regex(@"\+?\s*([0-9OoIlS]{1,2})\s*G[o0]\s?[lI1]d\s*Bars?\s*/\s*d\s?a\s?y", RegexOptions.IgnoreCase);

        static readonly Regex BlockFullRx = new Regex(@"^\s*B\s?[LI1]\s?O\s?C\s?K\s*F\s?U\s?[LI1]\s?[LI1].*\$", RegexOptions.IgnoreCase);

        static readonly Regex BlockFullWordRx = new Regex(@"^\W{0,2}\w{3,6}\s*F\s?U\s?[LI1]\s?[LI1](?![A-Za-z])", RegexOptions.IgnoreCase);
        static readonly Regex BuildPriceRx = new Regex(@"^\s*BUI[LI1]D\s*\$\s?([0-9OoIlS]{1,3}(?:[,.][0-9OoIlS]{1,3})*\s?[KMBT]?)\s*$", RegexOptions.IgnoreCase);

        internal static double PriceFromShare(string text, double cash)
        {

            var bare = Regex.Match(text ?? "", @"^\s*(S?)([0-9][0-9OoIl]{0,2}(?:[.,][0-9OoIl]{1,2})?\s?[KMBT])\s*\(\s*you\s*have\s*([0-9]{1,2})\s*%", RegexOptions.IgnoreCase);
            int share;
            if (bare.Success && cash > 0 && int.TryParse(bare.Groups[3].Value, out share) && share > 0)
            {
                string figures = bare.Groups[2].Value.Replace(" ", "");
                var shapesBare = new List<string> { "$" + figures };
                if (bare.Groups[1].Length == 0 && figures[0] == '5') shapesBare.Add("$1" + figures.Substring(1));
                var fit = new HashSet<double>();
                foreach (var t in shapesBare)
                {
                    double v;
                    if (Parse.Money(t, out v) && v >= cash * 100 / (share + 1) * 0.995 && v <= cash * 100 / (share - 0.5) * 1.005) fit.Add(v);
                }
                return fit.Count == 1 ? fit.First() : -1;
            }
            var m = Regex.Match(text ?? "", @"\$\s?([0-9OoIlS]{2,4})\s?[KMBT]?\s*\(\s*you\s*have\s*([0-9]{1,2})\s*%", RegexOptions.IgnoreCase);
            int pct;
            if (!m.Success || cash <= 0 || !int.TryParse(m.Groups[2].Value, out pct) || pct < 10) return -1;
            string d = Parse.Digits(m.Groups[1].Value);

            double lo = cash * 100 / (pct + 1) * 0.995, hi = cash * 100 / (pct - 0.5) * 1.005;
            var shapes = new List<string> { d };
            for (int i = 1; i < d.Length; i++) shapes.Add(d.Substring(0, i) + "." + d.Substring(i));
            if (d.EndsWith("8") && d.Length >= 2)
            {
                string b = d.Substring(0, d.Length - 1);
                shapes.Add(b);
                for (int i = 1; i < b.Length; i++) shapes.Add(b.Substring(0, i) + "." + b.Substring(i));
            }
            var fits = new HashSet<double>();
            foreach (var s in shapes)
                foreach (var scale in new[] { 1e3, 1e6, 1e9, 1e12 })
                {
                    double v = double.Parse(s, System.Globalization.CultureInfo.InvariantCulture) * scale;
                    if (v >= lo && v <= hi) fits.Add(v);
                }
            return fits.Count == 1 ? fits.First() : -1;
        }

        static double ShortPrice(Frame f, OcrLine line, double first, bool more = false)
        {
            int h = Math.Max(8, line.Box.Height);
            var r = Rectangle.Intersect(Rectangle.Inflate(line.Box, h / 2, h / 2), new Rectangle(0, 0, f.Width, f.Height));
            var reads = new List<Tuple<double, bool>>();
            var tries = new List<Tuple<int, Prep>> { Tuple.Create(3, Prep.None), Tuple.Create(2, Prep.None), Tuple.Create(3, Prep.Contrast), Tuple.Create(4, Prep.None) };
            if (more) tries.AddRange(new[] { Tuple.Create(5, Prep.None), Tuple.Create(3, Prep.DarkText), Tuple.Create(2, Prep.Contrast), Tuple.Create(4, Prep.Contrast), Tuple.Create(3, Prep.GreyText), Tuple.Create(4, Prep.GreyText) });
            foreach (var t in tries)
            {
                string text = Ocr.ReadText(f, r, t.Item1, t.Item2);
                var m = Regex.Match(text, @"\$\s?([0-9OoIlS]{1,3}(?:[,.][0-9OoIlS]{1,3})*)\s?[KMBT](?![A-Za-z])", RegexOptions.IgnoreCase);
                double v;
                if (m.Success && Parse.Money(m.Value, out v) && v > 0) { reads.Add(Tuple.Create(v, Regex.IsMatch(m.Groups[1].Value, "[,.]"))); continue; }

                var b = Regex.Match(text, @"\$\s?([0-9OoIlS]{1,3}\.[0-9OoIlS]{1,2})8(?![0-9A-Za-z])");
                if (b.Success && Parse.Money("$" + b.Groups[1].Value + "B", out v) && v > 0) reads.Add(Tuple.Create(v, true));
            }
            var pointed = reads.Where(x => x.Item2).ToList();
            var pool = pointed.Count > 0 ? pointed : reads;
            return pool.Count == 0 ? first : pool.GroupBy(x => x.Item1).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
        }

        static double PerLotAgain(Frame f, OcrLine line)
        {
            int h = Math.Max(8, line.Box.Height);
            var r = Rectangle.Intersect(Rectangle.Inflate(line.Box, h / 2, h / 2), new Rectangle(0, 0, f.Width, f.Height));
            foreach (var t in new[] { Tuple.Create(3, Prep.None), Tuple.Create(2, Prep.None), Tuple.Create(3, Prep.Contrast), Tuple.Create(4, Prep.None), Tuple.Create(5, Prep.None), Tuple.Create(3, Prep.DarkText) })
            {
                var m = PerLotRx.Match(Ocr.ReadText(f, r, t.Item1, t.Item2));
                double v;
                if (m.Success && Regex.IsMatch(m.Groups[1].Value, "[,.]") && Parse.Money(m.Value.Replace("/", " ").Trim(), out v) && v > 0) return v;
            }
            return -1;
        }

        public PropertiesPage ReadProperties(Frame f)
        {
            var area = PageArea(f);
            int s = PageScale(f);
            var lines = Ocr.Read(f, area, s, Prep.None);
            var block = lines.FirstOrDefault(l => Parse.Key(l.Text) == "YOURBIOCK" && l.Box.Y < area.Top + area.Height / 4);

            if (block == null)
            {
                var merged = lines.FirstOrDefault(l => Parse.Key(l.Text).EndsWith("YOURBIOCK") && Parse.Key(l.Text).Length > 12 && l.Box.Y < area.Top + area.Height / 4);
                if (merged != null)
                {
                    int at = merged.Text.ToUpperInvariant().LastIndexOf("YOUR");
                    int mh = Math.Max(8, merged.Box.Height);
                    int x0 = merged.Box.X + (int)(merged.Box.Width * (at > 0 ? at / (double)merged.Text.Length : 0.5)) - mh;
                    var spot = Rectangle.Intersect(Rectangle.FromLTRB(x0, merged.Box.Y - 4, merged.Box.Right + 6, merged.Box.Bottom + 4), area);
                    foreach (int sc in new[] { s, s + 1 })
                    {
                        if (block != null || spot.Width < 10 || spot.Height < 5) break;
                        block = Ocr.Read(f, spot, sc, Prep.None).FirstOrDefault(l => Parse.Key(l.Text) == "YOURBIOCK");
                    }
                    if (block == null) block = new OcrLine { Text = "YOUR BLOCK", Box = Rectangle.FromLTRB(x0 + mh, merged.Box.Y, merged.Box.Right, merged.Box.Bottom) };
                }
            }
            if (block == null) return null;
            int h = Math.Max(8, block.Box.Height);
            var tab = lines.FirstOrDefault(l => Parse.Key(l.Text) == "BUIID" && Math.Abs(l.CenterY - block.CenterY) < h && l.Box.X > block.Box.Right);

            var tabSpot = Rectangle.Intersect(new Rectangle(block.Box.Right + h / 2, block.Box.Y - h, block.Box.Width * 2, 3 * h), area);
            foreach (var t in new[] { Tuple.Create(s, Prep.None), Tuple.Create(s + 1, Prep.GreyText), Tuple.Create(s + 1, Prep.Contrast) })
            {
                if (tab != null || tabSpot.Width < 10 || tabSpot.Height < 5) break;
                tab = Ocr.Read(f, tabSpot, t.Item1, t.Item2).FirstOrDefault(l => Parse.Key(l.Text) == "BUIID" && Math.Abs(l.CenterY - block.CenterY) < h);
            }
            var page = new PropertiesPage { BuildTab = tab, BlockTab = block, Area = area };

            var all = new List<OcrLine>(lines);
            foreach (var d in Ocr.Read(f, area, s, Prep.DarkText))
                if (BuildPriceRx.IsMatch(d.Text) && !all.Any(l => l.Box.IntersectsWith(d.Box) && BuildPriceRx.IsMatch(l.Text))) all.Add(d);

            foreach (var word in all.Where(l => Regex.IsMatch(l.Text, @"^\s*BUI[LI1]D\s*$", RegexOptions.IgnoreCase)).ToList())
            {
                int wh = Math.Max(8, word.Box.Height);
                var price = all.Where(l => l != word && Regex.IsMatch(l.Text, @"^\s*\$\s?[0-9OoIlS]") && Math.Abs(l.CenterY - word.CenterY) < wh / 2 + 2
                                           && l.Box.X > word.Box.X && l.Box.X - word.Box.Right < 2 * wh)
                               .OrderBy(l => l.Box.X).FirstOrDefault();
                if (price == null) continue;
                all.Remove(word); all.Remove(price);
                all.Add(new OcrLine { Text = word.Text.Trim() + " " + price.Text.Trim(), Box = Rectangle.Union(word.Box, price.Box) });
            }

            if (!lines.Any(l => Parse.Key(l.Text) == "IOTS"))
                foreach (var c in Ocr.Read(f, area, s + 1, Prep.Contrast))
                {
                    if (c.Text.Contains("$")) all.RemoveAll(l => l.Box.IntersectsWith(c.Box) && !l.Text.Contains("$"));
                    if (!all.Any(l => l.Box.IntersectsWith(c.Box))) all.Add(c);
                }
            var incomes = all.Where(l => Parse.Has(l.Text, "PER LOT") && (PerLotRx.IsMatch(l.Text) || GoldPerDayRx.IsMatch(l.Text))).ToList();
            page.Build = incomes.Count > 0;
            var incomeLine = new Dictionary<PropertyCard, OcrLine>();
            foreach (var inc in incomes)
            {
                var card = new PropertyCard();
                incomeLine[card] = inc;
                double v;
                var gm = GoldPerDayRx.Match(inc.Text);
                int gold;
                if (gm.Success && !PerLotRx.IsMatch(inc.Text)) { if (int.TryParse(Parse.Digits(gm.Groups[1].Value), out gold) && gold > 0) card.Gold = gold; }
                else if (Parse.Money(PerLotRx.Match(inc.Text).Value.Replace("/", " ").Trim(), out v)) card.Income = v;
                int ih = Math.Max(8, inc.Box.Height), half = Math.Max(inc.Box.Width / 2, 3 * ih);
                Func<OcrLine, bool> column = l => Math.Abs(l.CenterX - inc.CenterX) < half;
                var name = all.Where(l => l != inc && column(l) && l.Box.Bottom <= inc.Box.Y + ih / 2 && inc.Box.Y - l.Box.Bottom < 2 * ih
                                          && Regex.Matches(l.Text, "[A-Za-z]").Count >= 3 && !l.Text.Contains("$"))
                              .OrderByDescending(l => l.Box.Bottom).FirstOrDefault();
                if (name != null) card.Name = name.Text.Trim();
                var below = all.Where(l => l != inc && column(l) && l.Box.Y >= inc.Box.Bottom - ih / 2 && l.Box.Y - inc.Box.Bottom < 3 * ih)
                               .OrderBy(l => l.Box.Y).ToList();
                OcrLine priced = null;
                foreach (var b in below)
                {
                    var bm = BuildPriceRx.Match(b.Text);
                    if (bm.Success)
                    {
                        if (Parse.Money("$" + bm.Groups[1].Value, out v)) { card.Price = v; card.Build = b; priced = b; }
                        break;
                    }

                    var five = Regex.Match(b.Text, @"^\s*BUI[LI1]D\s*5((?:[0-9]{1,2})?(?:[.,][0-9]{1,2})?\s?[KMBT])\s*$", RegexOptions.IgnoreCase);
                    if (five.Success && GoldFace(f, b.Box))
                    {
                        double again = ShortPrice(f, b, -1, true);
                        if (again <= 0 && Parse.Money("$1" + five.Groups[1].Value.Replace(" ", ""), out v)) again = v;
                        if (again > 0)
                        {
                            card.Price = again;
                            card.Build = new OcrLine { Text = "BUILD " + SafehouseInfo.Money(again), Box = b.Box };
                            priced = card.Build;
                        }
                        break;
                    }
                    var lm = Regex.Match(b.Text, @"^\s*LEVEL\s*([0-9OoIlS]{1,3})\s*$", RegexOptions.IgnoreCase);
                    int lv;
                    if (lm.Success && int.TryParse(Parse.Digits(lm.Groups[1].Value), out lv)) { card.Level = lv; break; }

                    var um = Regex.Match(b.Text, @"UNLOCKS\s*AT\s*LEVE[LI1]\s*([0-9OoIlS]{1,3})", RegexOptions.IgnoreCase);
                    if (um.Success && int.TryParse(Parse.Digits(um.Groups[1].Value), out lv)) { card.Level = lv; break; }
                    if (Parse.Has(b.Text, "REQUIRES PRESTIGE")) { card.Level = 999; break; }

                    bool amount = Parse.Money(b.Text, out v);
                    if (Parse.Has(b.Text, "YOU HAVE") && (amount || Regex.IsMatch(b.Text, @"\$\s?[0-9OoIlS]{1,3}\.[0-9OoIlS]{1,2}8(?![0-9A-Za-z])")))
                    {
                        card.Price = amount ? ShortPrice(f, b, v, !b.Text.Contains(".")) : ShortPrice(f, b, -1, true); priced = b;

                        if (!b.Text.Contains(".") && Regex.IsMatch(b.Text, @"\$\s?[0-9]{2,4}\s?[KMBT]", RegexOptions.IgnoreCase))
                        {
                            double share = PriceFromShare(b.Text, ReadCash(f));
                            if (share > 0 && card.Price > share * 5) card.Price = share;
                        }
                        break;
                    }
                    if (Parse.Has(b.Text, "YOU HAVE") && !b.Text.Contains("$"))
                    {
                        card.Price = PriceFromShare(b.Text, ReadCash(f));
                        if (card.Price < 0) card.Price = ShortPrice(f, b, -1, true);
                        priced = b;
                        break;
                    }
                    if (BlockFullRx.IsMatch(b.Text) && Parse.Money(b.Text.Substring(b.Text.IndexOf('$')), out v) && v > 0) { card.Price = ShortPrice(f, b, v, !b.Text.Contains(".")); card.BlockFull = true; priced = b; break; }

                    if (BlockFullWordRx.IsMatch(b.Text)) { card.BlockFull = true; card.Price = ShortPrice(f, b, -1, true); if (card.Price > 0) priced = b; break; }
                }

                if (priced != null && card.Price > 0 && card.Price < 1000 && (card.Income >= 1e6 || card.Gold > 0))
                {
                    card.Price = ShortPrice(f, priced, -1, true);

                    if (card.Price < 0 && Parse.Has(priced.Text, "YOU HAVE")) card.Price = PriceFromShare(priced.Text, ReadCash(f));
                }
                page.Cards.Add(card);
            }

            foreach (var kv in incomeLine)
            {
                var c = kv.Key;
                var said = PerLotRx.Match(kv.Value.Text);
                if (c.Income <= 0 || c.Price <= 0 || !said.Success || Regex.IsMatch(said.Groups[1].Value, "[,.]")) continue;
                var others = page.Cards.Where(o => o != c && o.Income > 0 && o.Price > 0).Select(o => o.Price / o.Income).OrderBy(x => x).ToList();
                if (others.Count < 2) continue;
                double usual = others[others.Count / 2];
                if (c.Price / c.Income >= usual / 10) continue;
                double again = PerLotAgain(f, kv.Value);
                log("Properties: " + c + " pays back too fast to be right - read again: " + (again > 0 ? "+" + SafehouseInfo.Money(again) + "/hr" : "no point, left out this visit"));
                c.Income = again;
            }
            if (!page.Build)
            {

                var lots = lines.FirstOrDefault(l => Parse.Key(l.Text) == "IOTS");
                if (lots != null)
                {
                    int lh = Math.Max(6, lots.Box.Height);
                    var frac = lines.Where(l => l.Box.Y > lots.Box.Y && l.Box.Y - lots.Box.Bottom < 3 * lh && Math.Abs(l.CenterX - lots.CenterX) < 4 * lh).ToList();
                    var said = frac.Select(l => l.Text).ToList();
                    foreach (var t in said) if (LotsCount(t, page)) break;

                    var spot = Rectangle.Intersect(new Rectangle(lots.Box.X - lh, lots.Box.Bottom, 14 * lh, 3 * lh), new Rectangle(0, 0, f.Width, f.Height));
                    if (page.LotsMax < 0 && spot.Width > 10 && spot.Height > 5)
                        foreach (var t in new[] { Tuple.Create(4, Prep.Contrast), Tuple.Create(3, Prep.Contrast), Tuple.Create(2, Prep.WhiteText), Tuple.Create(6, Prep.Contrast), Tuple.Create(5, Prep.DarkText) })
                        {
                            var more = Ocr.Read(f, spot, t.Item1, t.Item2).Select(l => l.Text).ToList();
                            said.AddRange(more);
                            if (more.Any(x => LotsCount(x, page))) break;
                        }

                    page.Full = LotsInColour(f, Rectangle.Intersect(new Rectangle(spot.X, spot.Y, spot.Width, (int)((Bridge.On ? 1.45 : 2.6) * lh)), spot));
                    if (page.Full && page.LotsMax < 0)
                    {

                        foreach (var t in said)
                        {
                            var m = Regex.Match(t, @"^\s*(?:/\s*)?([0-9OoIlS]{1,3})\s*$|^\s*([0-9OoIlS]{1,2})\s*[\s1lI|\[\]]\s*([0-9OoIlS]{1,2})\s*$");
                            int a, b;
                            if (!m.Success) continue;
                            if (m.Groups[1].Success && int.TryParse(Parse.Digits(m.Groups[1].Value), out a) && a > 0) { page.LotsUsed = page.LotsMax = a; break; }
                            if (m.Groups[2].Success && int.TryParse(Parse.Digits(m.Groups[2].Value), out a) && int.TryParse(Parse.Digits(m.Groups[3].Value), out b) && a == b && a > 0) { page.LotsUsed = page.LotsMax = a; break; }
                        }
                    }

                    var open = lines.Select(l => new { l, m = Regex.Match(l.Text, @"^\s*([0-9OoIlS]{1,3})\s*[O0][PO0R]EN\s*$", RegexOptions.IgnoreCase) })
                                    .FirstOrDefault(x => Math.Abs(x.l.CenterY - lots.CenterY) < 2 * lh && x.m.Success);
                    int o;
                    if (open != null && int.TryParse(Parse.Digits(open.m.Groups[1].Value), out o)) page.LotsOpen = o;
                    else if (page.LotsMax > 0 && page.LotsUsed >= 0) page.LotsOpen = page.LotsMax - page.LotsUsed;
                    else if (page.Full) page.LotsOpen = 0;

                    if (page.Full) page.LotsOpen = 0;
                }
            }
            return page;
        }

        static bool LotsCount(string text, PropertiesPage page)
        {
            var m = Regex.Match(text ?? "", @"([0-9OoIlS]{1,3})\s*[/|\\]\s*([0-9OoIlS]{1,3})");
            int a, b;
            if (!m.Success || !int.TryParse(Parse.Digits(m.Groups[1].Value), out a) || !int.TryParse(Parse.Digits(m.Groups[2].Value), out b) || a > b || b <= 0) return false;
            page.LotsUsed = a; page.LotsMax = b;
            return true;
        }

        static bool LotsInColour(Frame f, Rectangle spot)
        {
            int colour = 0, white = 0;
            for (int y = spot.Top; y < spot.Bottom; y++)
                for (int x = spot.Left; x < spot.Right; x++)
                {
                    var p = f.Pixel(x, y);
                    int hi = Math.Max(p.R, Math.Max(p.G, p.B)), lo = Math.Min(p.R, Math.Min(p.G, p.B));
                    if (hi > 150 && hi - lo > 90) colour++;
                    else if (lo > 200) white++;
                }
            return colour >= 20 && colour > 3 * white;
        }

        public sealed class TutorialBox { public string Hint = ""; public OcrLine Skip, Done; }

        public TutorialBox ReadTutorial(Frame f)
        {
            var p = PageArea(f);
            var area = new Rectangle(p.Left, p.Top + p.Height * 3 / 4, p.Width, p.Height - p.Height * 3 / 4);
            int s = PageScale(f);
            var lines = Ocr.Read(f, area, s, Prep.None);
            var button = lines.FirstOrDefault(l => Parse.Key(l.Text) == "SKIP") ?? lines.FirstOrDefault(l => Parse.Key(l.Text) == "DONE");

            List<OcrLine> plainWords = null;
            foreach (var prep in new[] { Prep.DarkText, Prep.None })
            {
                if (button != null) break;
                var words = Ocr.ReadWords(f, area, s, prep);
                if (prep == Prep.None) plainWords = words;
                button = words.FirstOrDefault(w => Parse.Key(w.Text) == "SKIP") ?? words.FirstOrDefault(w => Parse.Key(w.Text) == "DONE");
            }
            if (button == null && plainWords != null)
            {
                var said = plainWords.Where(w => w.Box.X > p.Left + p.Width / 6 && Regex.IsMatch(w.Text, "[A-Za-z]{2}")).ToList();
                if (said.Count >= 5)
                {
                    int mh = said.Select(w => w.Box.Height).OrderBy(x => x).ElementAt(said.Count / 2);
                    var block = said.Where(w => w.Box.Height >= 0.7 * mh).ToList();
                    int right = block.Max(w => w.Box.Right), top = block.Min(w => w.Box.Y), bottom = block.Max(w => w.Box.Bottom);
                    var spot = Rectangle.Intersect(new Rectangle(right + mh / 3, top - mh, 12 * mh, bottom - top + 2 * mh), area);
                    foreach (var t in new[] { Tuple.Create(3, Prep.DarkText), Tuple.Create(3, Prep.Contrast), Tuple.Create(4, Prep.None), Tuple.Create(2, Prep.DarkText) })
                    {
                        if (spot.Width < 10 || spot.Height < 10) break;
                        button = Ocr.Read(f, spot, t.Item1, t.Item2).FirstOrDefault(l => Parse.Key(l.Text) == "DONE" || Parse.Key(l.Text) == "SKIP");
                        if (button != null) break;
                    }
                }
            }
            if (button == null) return null;
            int h = Math.Max(8, button.Box.Height);
            var hint = lines.Where(l => l != button && l.Box.X < button.Box.X - h && Math.Abs(l.CenterY - button.CenterY) < 3 * h && l.Box.X > p.Left + p.Width / 6
                                        && Parse.Key(l.Text) != "DONE" && Parse.Key(l.Text) != "SKIP")
                            .OrderBy(l => l.Box.Y / Math.Max(1, h)).ThenBy(l => l.Box.X).ToList();
            string text = string.Join(" ", hint.Select(l => Regex.Replace(l.Text.Trim(), @"\s+D\s?o(ne)?\s*$", "")));
            if (Regex.Matches(text, "[A-Za-z]").Count < 12) return null;
            var box = new TutorialBox { Hint = text };
            if (Parse.Key(button.Text) == "SKIP") box.Skip = button; else box.Done = button;
            return box;
        }

        public void PressTutorial(OcrLine button)
        {
            string k = Parse.Key(button.Text);
            if (k != "DONE" && k != "SKIP") throw new NeverPressException(button.Text, "not the tutorial's DONE or SKIP");
            Press(button, 800);
        }

        void PressPropertyBuild(PropertyCard c, PropertiesPage page, double cash)
        {
            var b = c.Build;
            if (b == null || !page.Build || !BuildPriceRx.IsMatch(b.Text) || (c.Income <= 0 && c.Gold <= 0) || c.Price <= 0 || cash < c.Price || !page.Area.Contains(b.Box))
                throw new NeverPressException(b != null ? b.Text : "BUILD", "not a property's BUILD within the cash on hand");
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(b.Text);
            Click(b.CenterX, b.CenterY, 900);
        }

        bool BuildSeen(PropertyCard c, double cashBefore, int lotsBefore)
        {
            for (int look = 0; look < 3; look++)
            {
                if (look > 0) Wait(600);
                PropertiesPage p;
                double cash;
                using (var f = Capture()) { p = ReadProperties(f); cash = ReadHeader(f).Cash; }
                double down = cashBefore - cash;
                if (cashBefore > 0 && cash >= 0 && c.Price > 0 && down >= c.Price * 0.9 && down <= c.Price * 1.1) return true;
                if (p != null && !p.Build && lotsBefore > 0 && p.LotsOpen >= 0 && p.LotsOpen < lotsBefore) return true;
            }
            return false;
        }

        public sealed class BlockLot
        {
            public string Name = "";
            public double Income = -1;
            public int Gold = -1;
            public Point Picture;
            public override string ToString() { return (Name.Length > 0 ? Name : "a property") + " (" + (Gold > 0 ? Gold + " gold bar" + (Gold == 1 ? "" : "s") + "/day" : SafehouseInfo.Money(Income) + "/hr") + ")"; }
        }

        static readonly Regex LotGoldRx = new Regex(@"^\s*(?:\S{1,2}\s+)?\+?\s*([0-9OoIlS]{1,2})\s*G[o0]\s?[lI1]d\s*Bars?\s*/\s*d\s?a\s?y\s*$", RegexOptions.IgnoreCase);
        static readonly Regex LotIncomeRx = new Regex(@"^\s*(?:\S{1,2}\s+)?\$\s?[0-9OoIlS]{1,3}(?:[,.][0-9OoIlS]{1,3})*\s?[KMBT]?\s*/\s*hr?\s*$", RegexOptions.IgnoreCase);

        public List<BlockLot> ReadBlockLots(Frame f) { return ReadBlockLots(f, null); }

        public List<BlockLot> ReadBlockLots(Frame f, List<PropertyCard> goldCards)
        {
            var area = PageArea(f);
            int s = PageScale(f);

            var lines = new List<OcrLine>();
            for (int i = 0; i < 5; i++)
            {
                int top = area.Top + area.Height * 15 * i / 100;
                var band = Rectangle.FromLTRB(area.Left, top, area.Right, Math.Min(area.Bottom, top + area.Height * 40 / 100));
                foreach (var l in Ocr.Read(f, band, s, Prep.None))
                {

                    if ((band.Top > area.Top && l.Box.Y < band.Top + 4) || (band.Bottom < area.Bottom && l.Box.Bottom > band.Bottom - 4)) continue;
                    if (!lines.Any(x => x.Text == l.Text && Math.Abs(x.CenterX - l.CenterX) < 6 && Math.Abs(x.CenterY - l.CenterY) < 6)) lines.Add(l);
                }
            }

            foreach (var l in lines)
                if (Regex.IsMatch(l.Text, @"\$\s?[0-9OoIlS][0-9OoIlS,.]*\s?W\s*hr?\s*$", RegexOptions.IgnoreCase))
                    l.Text = Regex.Replace(l.Text, @"\s?W\s*(hr?)\s*$", "M/$1", RegexOptions.IgnoreCase);

            var income = lines.FirstOrDefault(l => Parse.Key(l.Text) == "INCOME");
            var notNames = new[] { "PROPERTIES", "YOURBLOCK", "BUILD", "INCOME", "LOTS", "GOLDBARS" }.Select(Parse.Key).ToArray();
            var lots = new List<BlockLot>();
            foreach (var inc in lines.Where(l => LotIncomeRx.IsMatch(l.Text) || LotGoldRx.IsMatch(l.Text)))
            {
                int h = Math.Max(8, inc.Box.Height);
                if (income != null && inc.Box.Y >= income.Box.Y && inc.Box.Y - income.Box.Bottom < 3 * h && Math.Abs(inc.Box.X - income.Box.X) < 4 * h) continue;

                var name = lines.Where(l => l != inc && l.Box.Bottom < inc.Box.Y && inc.Box.Y - l.Box.Bottom > 3 * h && inc.Box.Y - l.Box.Bottom < 18 * h
                                            && Math.Abs(l.CenterX - inc.CenterX) < Math.Max(3 * h, l.Box.Width / 2)
                                            && Regex.Matches(l.Text, "[A-Za-z]").Count >= 4 && !l.Text.Contains("$") && !l.Text.Contains("+") && !LotGoldRx.IsMatch(l.Text)
                                            && LotNameLike(l.Text))
                                .OrderByDescending(l => l.Box.Bottom).FirstOrDefault();
                if (name == null || notNames.Contains(Parse.Key(name.Text)) || name.Box.Y < area.Top + 2 || inc.Box.Bottom > area.Bottom - 2) continue;
                double v = -1;
                int gold = -1;
                var gm = LotGoldRx.Match(inc.Text);
                if (gm.Success) { if (!int.TryParse(Parse.Digits(gm.Groups[1].Value), out gold) || gold <= 0) continue; }
                else if (!Parse.Money(inc.Text.Substring(inc.Text.IndexOf('$')).Replace("/", " "), out v) || v <= 0) continue;
                var at = new Point(name.CenterX, (name.CenterY + inc.CenterY) / 2);
                if (lots.Any(x => Math.Abs(x.Picture.X - at.X) < 3 * h && Math.Abs(x.Picture.Y - at.Y) < 3 * h)) continue;
                lots.Add(new BlockLot { Name = name.Text.Trim(), Income = v, Gold = gold, Picture = at });
            }

            if (goldCards != null)
                foreach (var l in lines)
                {
                    var card = goldCards.FirstOrDefault(c => c.Gold > 0 && SameName(l.Text, c.Name));
                    if (card == null || l.Box.Y < area.Top + 2) continue;
                    int h = Math.Max(8, l.Box.Height);
                    if (lots.Any(x => Math.Abs(x.Picture.X - l.CenterX) < 3 * h && x.Picture.Y > l.CenterY && x.Picture.Y - l.CenterY < 12 * h)) continue;
                    var at = new Point(l.CenterX, l.CenterY + 4 * h);
                    if (lots.Any(x => Math.Abs(x.Picture.X - at.X) < 3 * h && Math.Abs(x.Picture.Y - at.Y) < 6 * h)) continue;
                    lots.Add(new BlockLot { Name = l.Text.Trim(), Gold = card.Gold, Picture = at });
                }
            return lots.OrderBy(l => l.Picture.Y).ThenBy(l => l.Picture.X).ToList();
        }

        internal static bool LotNameLike(string text)
        {
            string t = Regex.Replace(text ?? "", @"\s", "");
            return t.Length > 0 && Regex.Matches(t, "[A-Za-z]").Count * 10 >= t.Length * 7;
        }

        bool OpenYourBlock()
        {
            if (!OpenTab(Tab.Properties, true)) return false;
            for (int look = 0; look < 3; look++)
            {
                PropertiesPage page;
                using (var f = Capture()) page = ReadProperties(f);
                if (page == null) { Wait(700); continue; }
                if (!page.Build) return true;
                if (page.BlockTab == null) return false;
                Press(page.BlockTab, 1000);
            }
            return false;
        }

        internal static double PointLost(double read, double plan)
        {
            if (read <= 0 || plan <= 0) return read;
            foreach (double times in new[] { 10.0, 100.0 })
                if (Math.Abs(read / plan - times) <= times * 0.01) return plan;
            return read;
        }

        public bool BuildReady(PropertyCard target) { double need; return BuildReady(target, out need); }

        public bool BuildReady(PropertyCard target, out double need)
        {
            need = -1;
            PropertiesPage page;
            var card = FindCard(target, out page);
            if (card != null && card.Build != null && card.Price > 0) return true;
            if (card != null && card.BlockFull)
            {

                double price = card.Price > 0 ? PointLost(card.Price, target.Price) : target.Price;
                Header h;
                using (var f = Capture()) h = ReadHeader(f);
                if (price > 0 && h.Cash >= price) return true;
                if (price > 0 && h.Cash >= 0 && h.Banked > 0 && h.Cash + h.Banked >= price) { need = price; return false; }
            }

            else if (card != null && card.Build == null && card.Price > 0)
            {
                Header h;
                using (var f = Capture()) h = ReadHeader(f);
                if (h.Cash >= 0 && h.Cash < card.Price)
                {
                    if (h.Banked > 0 && h.Cash + h.Banked >= card.Price * 1.01) need = card.Price;
                    return false;
                }
            }
            Snapshot(card == null ? "property card not found" : "property build not gold", 60);
            return false;
        }

        PropertyCard FindCard(PropertyCard target, out PropertiesPage page)
        {
            page = null;
            if (target == null || !OpenTab(Tab.Properties, true)) return null;
            bool top = false, shut = false, still = false;
            string last = null;
            PropertiesPage seen = null;
            for (int look = 0; look < 16; look++)
            {
                bool ruling = false;
                using (var f = Capture())
                {
                    page = ReadProperties(f);

                    if (!shut && (page == null || (!page.Build && page.BuildTab == null) || (page.Build && top && MatchCard(page.Cards, target) == null))) ruling = shut = CloseRulingFamily(f);
                }
                if (ruling) { Wait(600); ForgetView(); look--; continue; }
                if (page == null) { Wait(700); continue; }
                if (!page.Build)
                {
                    if (page.BuildTab == null) return null;
                    Press(page.BuildTab, 1000);
                    continue;
                }
                if (!top) { top = true; ScrollPage(0.62, 15); Wait(500); continue; }
                seen = page;
                var card = MatchCard(page.Cards, target);
                if (card != null) return card;
                string sig = string.Join("|", page.Cards.Select(c => c.Name + "@" + (c.Build != null ? c.Build.Box.Y : 0)));
                if (sig == last)
                {

                    if (!still) { still = true; Wait(1200); continue; }
                    break;
                }
                still = false;
                last = sig;
                ScrollPage(0.62, -ListNotches(3));
                Wait(500);
            }
            if (seen != null)
                log("Properties: " + target.Name + " not among the BUILD page's cards (the last look read " + seen.Cards.Count + ": "
                    + string.Join(", ", seen.Cards.Take(8).Select(c => (c.Name.Length > 0 ? c.Name : "no name") + " " + (c.Gold > 0 ? c.Gold + " gold" : SafehouseInfo.Money(c.Income) + "/hr") + " " + SafehouseInfo.Money(c.Price))) + ")");
            page = null;
            return null;
        }

        internal static PropertyCard MatchCard(IEnumerable<PropertyCard> cards, PropertyCard target)
        {
            var list = cards.ToList();
            var card = list.FirstOrDefault(c => SameCard(c, target));
            if (card != null || target.Price <= 0) return card;
            Func<PropertyCard, bool> priced = c => c.Price > 0 && Math.Abs(PointLost(c.Price, target.Price) - target.Price) <= 0.02 * target.Price;
            if (target.Gold <= 0 && target.Income > 0)
            {
                card = list.FirstOrDefault(c => c.Gold <= 0 && SameName(c.Name, target.Name) && priced(c) && (c.Income <= 0 || PointLost(c.Income, target.Income) == target.Income));
                if (card != null) return card;
            }
            var numbers = list.Where(c => priced(c) && (target.Gold > 0 ? c.Gold == target.Gold : c.Gold <= 0 && SameIncome(c.Income, target.Income))).ToList();
            return numbers.Count == 1 ? numbers[0] : null;
        }

        public List<PropertyCard> ReadBuildCards()
        {
            if (!OpenTab(Tab.Properties, true)) return null;
            var all = new List<PropertyCard>();
            bool top = false, read = false, shut = false;
            string last = null;
            for (int look = 0; look < 14; look++)
            {
                PropertiesPage page;
                bool ruling = false;
                using (var f = Capture())
                {
                    page = ReadProperties(f);

                    if (!shut && (page == null || (!page.Build && page.BuildTab == null))) ruling = shut = CloseRulingFamily(f);
                }
                if (ruling) { Wait(600); ForgetView(); look--; continue; }
                if (page == null) { Wait(700); continue; }
                if (!page.Build)
                {
                    if (page.BuildTab == null) return null;
                    Press(page.BuildTab, 1000);
                    continue;
                }
                if (!top) { top = true; ScrollPage(0.62, 15); Wait(500); continue; }
                read = true;
                foreach (var c in page.Cards.Where(c => c.Level < 0 && c.Price > 0 && (c.Income > 0 || c.Gold > 0)))
                {
                    c.Build = null;
                    AddBuildCard(all, c);
                }
                string sig = string.Join("|", page.Cards.Select(c => c.Name + c.Price));
                if (sig == last) break;
                last = sig;
                ScrollPage(0.62, -ListNotches(3));
                Wait(500);
            }
            return read ? all : null;
        }

        internal static void AddBuildCard(List<PropertyCard> all, PropertyCard c)
        {
            if (c.Gold <= 0 && c.Income > 0)
            {
                var twin = all.FirstOrDefault(x => x.Gold <= 0 && x.Income > 0 && SameName(x.Name, c.Name) && !SameIncome(x.Income, c.Income)
                                                   && PointLost(Math.Max(x.Income, c.Income), Math.Min(x.Income, c.Income)) == Math.Min(x.Income, c.Income));
                if (twin != null)
                {
                    if (twin.Income < c.Income) return;
                    all.Remove(twin);
                }
            }
            all.RemoveAll(x => SameCard(x, c));
            all.Add(c);
        }

        public bool BuildCard(PropertyCard target, out string why) { bool grey; return BuildCard(target, out why, out grey); }

        public bool BuildCard(PropertyCard target, out string why, out bool grey)
        {
            why = null;
            grey = false;
            PropertiesPage page;
            var card = FindCard(target, out page);
            if (card == null) { why = target.Name + "'s card wasn't found on the BUILD page"; Snapshot("property card not found", 60); return false; }
            double cash;
            using (var f = Capture()) cash = ReadHeader(f).Cash;
            if (card.Price > 0) card.Price = PointLost(card.Price, target.Price);
            if (card.Build == null && !card.BlockFull && cash > 0 && target.Price > 0 && cash >= target.Price * 1.01)
            {

                PropertyCard again = null;
                for (int look = 0; look < 3 && (again == null || again.Build == null); look++)
                {
                    Wait(look == 0 ? 800 : 1500);
                    again = FindCard(target, out page);
                    if (again != null && again.BlockFull) break;
                }
                if (again != null && again.Build != null) { card = again; if (card.Price > 0) card.Price = PointLost(card.Price, target.Price); }
                else if (again != null && !again.BlockFull)
                {
                    grey = true;
                    Snapshot("property build not gold", 60);
                }
            }
            if (card.Build == null || card.Price <= 0 || cash < 0 || card.Price > cash) { why = target.Name + "'s BUILD isn't showing gold"; if (card.Build != null) grey = false; return false; }
            PressPropertyBuild(card, page, cash);
            string toast = ReadToast(1500, t => Parse.Has(t, "BOUGHT"));
            using (var f = Capture()) CheckForPurchasePrompt(Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None));

            if (toast != null || BuildSeen(card, cash, 1)) return true;
            why = "BUILD on " + card + " did nothing";
            Snapshot("property build did nothing", 60);
            return false;
        }

        public List<BlockLot> ReadBlock(List<PropertyCard> goldCards, out int lotsOpen, int notches = 3)
        {
            lotsOpen = -1;
            if (!OpenYourBlock()) return null;
            ScrollPage(0.62, 15);
            Wait(400);
            PropertiesPage top;

            for (int look = 0; look < 3 && lotsOpen < 0; look++)
            {
                if (look == 2) ScrollPage(0.62, 15);
                if (look > 0) Wait(700);
                using (var f = Capture()) top = ReadProperties(f);
                if (top != null && !top.Build) lotsOpen = top.LotsOpen;
            }
            var all = new List<BlockLot>();
            string last = null;
            for (int page = 0; page < 24 / notches; page++)
            {
                List<BlockLot> seen;
                using (var f = Capture()) seen = ReadBlockLots(f, goldCards);
                string sig = string.Join("|", seen.Select(l => l.Name + l.Income + l.Gold + "@" + l.Picture.Y));
                if (sig == last) break;
                last = sig;
                all.AddRange(seen);
                ScrollPage(0.62, -ListNotches(notches));
            }
            return all;
        }

        public int GoldLotsOwned(List<BlockLot> lots)
        {
            var kinds = new List<BlockLot>();
            foreach (var l in lots.Where(l => l.Gold > 0)) if (!kinds.Any(k => SameLot(k, l))) kinds.Add(l);
            if (kinds.Count == 0) return 0;
            int total = 0;
            foreach (var kind in kinds)
            {
                var lot = LotInSight(kind);
                if (lot == null) return -1;
                NotDisconnected();
                if (OnlyNavigate) RefuseInCheck(lot.Name);
                Click(lot.Picture.X, lot.Picture.Y, 900);
                LotWindow w = null;
                for (int look = 0; look < 3 && w == null; look++)
                {
                    if (look > 0) Wait(500);
                    using (var f = Capture()) w = ReadLotWindow(f);
                }
                if (w == null) { Snapshot("gold lot window not read", 60, true); return -1; }
                bool ok = !w.Question && w.Names(kind) && w.Owned > 0;
                int owned = w.Owned;
                CloseLotWindow(w);
                if (!ok) { Snapshot("gold lot window not read", 60, true); return -1; }
                total += owned;
            }
            return total;
        }

        BlockLot LotInSight(BlockLot want)
        {
            if (!OpenYourBlock()) return null;
            ScrollPage(0.62, 15);
            var gold = want.Gold > 0 ? new List<PropertyCard> { new PropertyCard { Name = want.Name, Gold = want.Gold } } : null;
            string last = null;
            for (int page = 0; page < 8; page++)
            {
                List<BlockLot> seen;
                using (var f = Capture()) seen = ReadBlockLots(f, gold);
                var lot = seen.FirstOrDefault(l => SameLot(l, want));
                if (lot != null) return lot;
                string sig = string.Join("|", seen.Select(l => l.Name + l.Income + l.Gold + "@" + l.Picture.Y));
                if (sig == last) break;
                last = sig;
                ScrollPage(0.62, -ListNotches(3));
            }
            return null;
        }

        public static BlockLot WorstLot(params List<BlockLot>[] reads)
        {
            return reads.Where(r => r != null).SelectMany(r => r).Where(l => l.Income > 0 && l.Gold <= 0).OrderBy(l => l.Income).FirstOrDefault();
        }

        public static BlockLot WorstGoldLot(params List<BlockLot>[] reads)
        {
            return reads.Where(r => r != null).SelectMany(r => r).Where(l => l.Gold > 0).OrderBy(l => l.Gold).FirstOrDefault();
        }

        void PressDemolish(OcrLine b, bool ok, string why)
        {
            if (b == null || !ok || Parse.Key(b.Text) != "DEMOIISH") throw new NeverPressException(b != null ? b.Text : "DEMOLISH", why);
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(b.Text);
            Click(b.CenterX, b.CenterY, 900);
        }

        static bool SameName(string a, string b)
        {
            string x = Parse.Key(a ?? ""), y = Parse.Key(b ?? "");
            return x.Length >= 4 && y.Length >= 4 && (x == y || x.Contains(y) || y.Contains(x) || View.Distance(x, y) <= Math.Max(1, Math.Min(x.Length, y.Length) / 8) || WordLost(a, b));
        }

        static bool WordLost(string a, string b)
        {
            Func<string, List<string>> words = s => (s ?? "").Split(' ').Select(Parse.Key).Where(k => k.Length > 0).ToList();
            List<string> shorter = words(a), longer = words(b);
            if (shorter.Count > longer.Count) { var t = shorter; shorter = longer; longer = t; }
            if (shorter.Count < 2 || shorter.Count == longer.Count) return false;
            int i = 0;
            foreach (var w in longer) if (i < shorter.Count && w == shorter[i]) i++;
            return i == shorter.Count;
        }

        static bool SameIncome(double a, double b) { return a > 0 && b > 0 && Math.Abs(a - b) <= 0.02 * Math.Max(a, b); }

        static bool SameLot(BlockLot a, BlockLot b) { return SameName(a.Name, b.Name) && (b.Gold > 0 ? a.Gold == b.Gold : a.Gold <= 0 && SameIncome(a.Income, b.Income)); }

        internal static bool SameCard(PropertyCard a, PropertyCard b) { return SameName(a.Name, b.Name) && (b.Gold > 0 ? a.Gold == b.Gold : a.Gold <= 0 && SameIncome(a.Income, b.Income)); }

        public sealed class LotWindow
        {
            public string Name = ""; public double Income = -1; public OcrLine Demolish, Close, Cancel; public bool Question;

            public OcrLine Move;
            public OcrLine X;
            public int Gold = -1;
            public int Owned = -1;

            public bool Names(BlockLot lot) { return SameName(Name, lot.Name) && (lot.Gold > 0 ? Gold == lot.Gold : SameIncome(Income, lot.Income)); }
            public string Says { get { return Name + " (" + (Gold > 0 ? Gold + " gold bars/day" : SafehouseInfo.Money(Income) + "/hr") + ")"; } }
        }

        static readonly Regex GoldBarsRx = new Regex(@"([0-9OoIlS]{1,2})\s*G[o0]\s?[lI1]d\s*Bars?", RegexOptions.IgnoreCase);

        static int GoldIn(string text)
        {
            var m = GoldBarsRx.Match(text ?? "");
            int n;
            return m.Success && int.TryParse(Parse.Digits(m.Groups[1].Value), out n) && n > 0 ? n : -1;
        }

        public LotWindow ReadLotWindow(Frame f)
        {
            var lines = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None);
            CheckForPurchasePrompt(lines);
            var demolish = lines.Where(l => Parse.Key(l.Text) == "DEMOIISH").ToList();
            foreach (var d in demolish)
            {
                int h = Math.Max(8, d.Box.Height);
                Func<OcrLine, bool> level = l => Math.Abs(l.CenterY - d.CenterY) < h;
                var close = lines.FirstOrDefault(l => Parse.Key(l.Text) == "CIOSE" && level(l) && l.Box.X > d.Box.Right);
                var cancel = lines.FirstOrDefault(l => Parse.Key(l.Text) == "CANCEI" && level(l) && l.Box.Right < d.Box.X);

                var move = close != null ? null : lines.FirstOrDefault(l => (Parse.Key(l.Text) == "MOVE" || Parse.Key(l.Text) == "BUIIDANOTHER") && level(l) && l.Box.X > d.Box.Right);
                var w = new LotWindow { Demolish = d, Close = close, Cancel = cancel, Move = move };
                double v;
                if (close != null || move != null)
                {
                    if (move != null)
                        w.X = lines.Where(l => l.Box.Bottom < d.Box.Y && l.Box.X > move.Box.X && Regex.IsMatch(l.Text.Trim(), "^[xX×]$")).OrderBy(l => l.Box.Y).FirstOrDefault();

                    int titleLeft = Math.Max(6 * h, (int)(110 * Math.Min(f.Height / 1009.0, f.Width / 1790.0)));
                    var title = lines.Where(l => l.Box.Bottom < d.Box.Y && l.Box.Height * 2 >= 3 * h - (Bridge.On ? h / 2 : 0) && Regex.Matches(l.Text, "[A-Za-z]").Count >= 4 && l.Box.X >= d.Box.X - titleLeft
                                                 && !Parse.Key(l.Text).EndsWith("ERTIES")
                                                 && !Regex.IsMatch(l.Text, @"/\s*(day|hr)", RegexOptions.IgnoreCase))
                                     .OrderByDescending(l => l.Box.Height).FirstOrDefault();
                    var each = lines.FirstOrDefault(l => Parse.Has(l.Text, "EACH EARNS") && l.Box.Bottom < d.Box.Y);

                    if (each == null)
                        each = lines.Where(l => Parse.Key(l.Text) == "EACH" && l.Box.Bottom < d.Box.Y)
                                    .Select(l => lines.Where(e => Parse.Key(e.Text) == "EARNS" && Math.Abs(e.CenterY - l.CenterY) < l.Box.Height && e.Box.X > l.Box.X && e.Box.X - l.Box.Right < 2 * l.Box.Height).FirstOrDefault())
                                    .FirstOrDefault(e => e != null);
                    var money = each == null ? null : lines.Where(l => l != each && Math.Abs(l.CenterY - each.CenterY) < Math.Max(8, each.Box.Height) && l.Box.X > each.Box.Right)
                                                           .FirstOrDefault(l => l.Text.Contains("$") || GoldIn(l.Text) > 0);

                    int gold = money != null ? GoldIn(money.Text) : each != null ? GoldIn(each.Text) : -1;
                    var owned = lines.Select(l => Regex.Match(l.Text, @"TOTAL\s*OWNED\s*:?\s*([0-9OoIlS]{1,3})", RegexOptions.IgnoreCase)).FirstOrDefault(m => m.Success);
                    int n;
                    if (owned != null && int.TryParse(Parse.Digits(owned.Groups[1].Value), out n)) w.Owned = n;
                    else
                    {

                        var label = lines.FirstOrDefault(l => Parse.Has(l.Text, "TOTAL OWNED") && l.Box.Bottom < d.Box.Y);
                        if (label != null && money != null && money.Box.Right > label.Box.Right)
                        {
                            int lh = Math.Max(8, label.Box.Height);
                            var ink = InkBox(f, Rectangle.FromLTRB(label.Box.Right + 2 * lh, label.Box.Y - lh / 2, money.Box.Right + lh, label.Box.Bottom + lh / 2));
                            int o = ink.Width > 0 && ink.Height >= lh / 2 && ink.Height <= 2 * lh ? ReadLoneNumber(f, Rectangle.Inflate(ink, Math.Max(4, lh / 4), Math.Max(4, lh / 4)), new[] { 2, 3, 4 }) : -1;
                            if (o > 0) w.Owned = o;
                        }
                    }
                    if (title == null) continue;
                    if (move != null && w.X == null)
                    {

                        var pa = PopupArea(f);
                        int th = title.Box.Height;
                        foreach (int half in new[] { th / 2, th })
                            foreach (var prep in new[] { Prep.None, Prep.Contrast })
                            {
                                if (w.X != null) break;
                                var strip = Rectangle.Intersect(Rectangle.FromLTRB(title.Box.Right + th, title.Box.Y - half, pa.Right, title.Box.Bottom + half), new Rectangle(0, 0, f.Width, f.Height));
                                if (strip.Width > th && strip.Height > th)
                                    w.X = Ocr.Read(f, strip, 2, prep).Where(l => Regex.IsMatch(l.Text.Trim(), "^[xX×]$")).OrderByDescending(l => l.Box.X).FirstOrDefault();
                            }
                    }
                    if (gold > 0) { w.Name = title.Text.Trim(); w.Gold = gold; return w; }
                    if (money == null || !Parse.Money(money.Text.Replace("/", " "), out v)) continue;
                    w.Name = title.Text.Trim(); w.Income = v;
                    return w;
                }
                if (cancel != null)
                {

                    var title = lines.FirstOrDefault(l => l.Box.Bottom < d.Box.Y && Regex.IsMatch(l.Text, @"^\s*Demolish\s+[^?]+\?\s*(NO\s*REFUND\s*)?$", RegexOptions.IgnoreCase));
                    var stops = lines.FirstOrDefault(l => Parse.Has(l.Text, "STOPS EARNING") && l.Box.Bottom < d.Box.Y);
                    if (title == null || stops == null) continue;
                    int gold = GoldIn(stops.Text);
                    v = -1;
                    var m = Regex.Match(stops.Text, @"\$\s?[0-9OoIlS]{1,3}(?:[,.][0-9OoIlS]{1,3})*\s?[KMBT]?");
                    if (gold <= 0 && (!m.Success || !Parse.Money(m.Value, out v))) continue;
                    w.Question = true;
                    w.Name = Regex.Replace(title.Text.Trim(), @"^\s*Demolish\s+|\?.*$", "", RegexOptions.IgnoreCase).Trim();
                    if (gold > 0) w.Gold = gold; else w.Income = v;
                    return w;
                }
            }
            return null;
        }

        public bool DemolishLot(BlockLot worst, double need, out string why)
        {
            why = null;
            if (!OpenYourBlock()) { why = "YOUR BLOCK didn't open"; return false; }
            ScrollPage(0.62, 15);

            PropertiesPage first;
            using (var f = Capture()) first = ReadProperties(f);
            if (first != null && first.LotsOpen > 0) { why = "a lot is free already (" + first.LotsOpen + " open)"; return false; }
            BlockLot lot = null;
            string last = null;
            for (int page = 0; page < 8 && lot == null; page++)
            {
                List<BlockLot> seen;
                using (var f = Capture()) seen = ReadBlockLots(f);
                lot = seen.FirstOrDefault(l => SameLot(l, worst));
                if (lot != null) break;
                string sig = string.Join("|", seen.Select(l => l.Name + l.Income + "@" + l.Picture.Y));
                if (sig == last) break;
                last = sig;
                ScrollPage(0.62, -ListNotches(3));
            }
            if (lot == null) { why = "no " + worst + " in sight on YOUR BLOCK"; return false; }
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(lot.Name);

            double cash;
            using (var f = Capture()) cash = ReadHeader(f).Cash;
            if (cash >= 0 && cash < need) { why = "the cash went down meanwhile (" + SafehouseInfo.Money(cash) + " now)"; return false; }
            Click(lot.Picture.X, lot.Picture.Y, 900);
            LotWindow w = null;
            for (int look = 0; look < 3 && w == null; look++)
            {
                if (look > 0) Wait(500);
                using (var f = Capture()) w = ReadLotWindow(f);
            }
            if (w == null) { why = "its window didn't show"; Snapshot("property lot window not read", 60); return false; }
            if (w.Question || !w.Names(worst))
            {
                why = "the window showed " + w.Says;
                CloseLotWindow(w);
                return false;
            }
            PressDemolish(w.Demolish, w.Close != null || w.Move != null, "not the DEMOLISH of the lot's own window");

            LotWindow q = null;
            bool again = false;
            for (int look = 0; look < 9 && (q == null || !q.Question); look++)
            {
                if (look > 0) Wait(500);
                if (look == 4 && !again && q != null && !q.Question && q.Names(worst) && q.Demolish != null)
                {
                    again = true;
                    PressDemolish(q.Demolish, q.Close != null || q.Move != null, "not the DEMOLISH of the lot's own window");
                }
                using (var f = Capture()) q = ReadLotWindow(f) ?? q;
            }
            if (q == null || !q.Question || !q.Names(worst))
            {
                why = q == null ? "no \"Demolish ...?\" question after DEMOLISH" : "the question named " + q.Says;
                Snapshot("property demolish question missing", 60);
                if (q != null) CloseLotWindow(q);
                return false;
            }
            PressDemolish(q.Demolish, q.Cancel != null, "not the DEMOLISH beside CANCEL of the question");
            string toast = ReadToast(1500, t => Parse.Has(t, "DELETED"));
            PropertiesPage after = null;
            for (int look = 0; look < 3 && after == null; look++)
            {
                if (look > 0) Wait(600);
                using (var f = Capture())
                {
                    CheckForPurchasePrompt(Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None));
                    after = ReadProperties(f);

                    if (toast == null)
                    {
                        var corner = new Rectangle(f.Width * 3 / 5, 0, f.Width - f.Width * 3 / 5, f.Height / 5);
                        var said = Ocr.Read(f, corner, View.ScaleFor(20.0 * f.Height / 1009), Prep.None).FirstOrDefault(l => Parse.Has(l.Text, "DELETED"));
                        if (said != null) toast = said.Text;
                    }
                }
            }
            if (toast != null || (after != null && after.LotsOpen > 0)) return true;
            why = "the game didn't say it went";
            Snapshot("property demolish not seen", 60);
            return false;
        }

        void CloseLotWindow(LotWindow w)
        {
            if (w.Close != null) { Press(w.Close, 700); return; }
            if (w.X != null) { Press(w.X, 700); return; }
            if (w.Cancel == null || Parse.Key(w.Cancel.Text) != "CANCEI") return;
            NotDisconnected();
            Click(w.Cancel.CenterX, w.Cancel.CenterY, 700);
        }

        public sealed class CollectionState
        {
            public int Deposited = -1, Total = -1, Attack = -1, Defense = -1;
            public override string ToString() { return (Deposited >= 0 ? Deposited + " of " + Total : "? of ?") + (Attack >= 0 ? ", attack +" + Attack : "") + (Defense >= 0 ? ", defense +" + Defense : ""); }
        }

        static readonly Regex DepositedRx = new Regex(@"(?:sited\s*|^\s*)([0-9OoIlS,]{1,5})\s*(?:[o0O]f)\b\s*([0-9OoIlS,]{1,5})?", RegexOptions.IgnoreCase);
        static readonly Regex BonusRx = new Regex(@"(Attack|Defense)\s*\+\s*([0-9OoIlS,]{1,7})", RegexOptions.IgnoreCase);
        static readonly Regex CollectedRx = new Regex(@"([0-9OoIlS,]{1,5})\s*[/|]\s*([0-9OoIlS,]{1,5})", RegexOptions.IgnoreCase);

        string collectionSeen;

        public OcrLine FindCollectionDeposit(Frame f, out CollectionState state)
        {
            state = new CollectionState();
            var area = PageArea(f);
            int s = PageScale(f);
            OcrLine button = null;
            bool sawTitle = false, sawCounter = false, sawDeposit = false, sawWithdraw = false;
            int cardLines = 0;
            foreach (var prep in new[] { Prep.None, Prep.DarkText, Prep.WhiteText })
            {
                var lines = Ocr.Read(f, area, s, prep);
                if (BankCard(lines) != null) { collectionSeen = "the Bank's page"; return null; }
                var top = lines.Where(l => l.Box.Y < area.Top + area.Height / 4).ToList();
                ReadCollectionCounts(top, state);
                cardLines = Math.Max(cardLines, lines.Count(l => Parse.Has(l.Text, "DEPOSIT FOR") || Parse.Has(l.Text, "NOT DISCOVERED")));
                sawTitle |= top.Any(l => Parse.Key(l.Text) == "COIIECTION");
                sawCounter |= top.Any(l => Parse.Key(l.Text).Contains("COIIECTED"));
                sawDeposit |= top.Any(l => Parse.Key(l.Text) == "DEPOSITAII");
                sawWithdraw |= top.Any(l => Parse.Key(l.Text).Contains("DRAWAII"));
                if (button != null) continue;
                var title = top.FirstOrDefault(l => Parse.Key(l.Text) == "COIIECTION") ?? top.FirstOrDefault(l => Parse.Key(l.Text).StartsWith("COIIECTION"));
                var hint = top.FirstOrDefault(l => Parse.Has(l.Text, "PERMANENT") || Parse.Has(l.Text, "EARN PERM") || Parse.Has(l.Text, "DEPOSIT ITEMS"));
                foreach (var b in top.Where(l => Parse.Key(l.Text) == "DEPOSITAII"))
                {
                    int h = Math.Max(8, b.Box.Height);
                    Func<OcrLine, bool> level = l => Math.Abs(l.CenterY - b.CenterY) < 2 * h;
                    bool titleLeft = title != null && title.Box.Right < b.Box.X && level(title);
                    bool hintLeft = hint != null && hint.Box.Right <= b.Box.X + h && b.Box.X - hint.Box.Right < 8 * h && level(hint);
                    bool countRight = top.Any(l => DepositedRx.IsMatch(l.Text) && l.Box.X >= b.Box.Right - h && l.Box.X - b.Box.Right < 8 * h && level(l));
                    bool withdraw = top.Any(l => Parse.Key(l.Text).Contains("WITHDRAW"));

                    bool collectedAbove = title != null && title.Box.Right < b.Box.X && title.Box.Bottom <= b.Box.Y
                        && b.Box.Y - title.Box.Bottom < 5 * h
                        && top.Any(l => Parse.Key(l.Text).Contains("COIIECTED") && l.Box.X > title.Box.Right
                            && l.Box.Y < b.Box.Y && b.Box.Y - l.Box.Bottom < 5 * h);

                    bool withdrawRight = top.Any(l => Parse.Key(l.Text).Contains("DRAWAII") && l.Box.X >= b.Box.Right
                                                      && l.Box.X - b.Box.Right < Math.Max(12 * h, 5 * b.Box.Width) && level(l));
                    bool redesigned = withdrawRight && cardLines >= 2;

                    bool counterAbove = withdrawRight && state.Deposited >= 0
                        && top.Any(l => Parse.Key(l.Text).Contains("COIIECTED") && l.Box.Bottom <= b.Box.Y && b.Box.Y - l.Box.Bottom < 5 * h
                                        && l.Box.Right > b.Box.X - 2 * h && l.Box.X < b.Box.Right);

                    bool counterLeft = cardLines >= 2 && top.Any(l => Parse.Key(l.Text).Contains("COIIECTED") && l.Box.Right < b.Box.X + b.Box.Width
                                                                     && b.Box.Y - l.Box.Bottom < 5 * h && l.Box.Y < b.Box.Bottom);

                    bool titleAbove = title != null && (cardLines >= 2 || withdrawRight) && title.Box.Right < b.Box.X && title.Box.Bottom <= b.Box.Y
                                      && b.Box.Y - title.Box.Bottom < 5 * Math.Max(h, title.Box.Height);
                    if (((titleLeft || hintLeft || countRight) && !withdraw) || collectedAbove || titleAbove || redesigned || counterAbove || counterLeft) { button = b; break; }
                }
            }
            collectionSeen = (button != null ? "found" : "not found") + "; read: page title " + (sawTitle ? "yes" : "no") + ", COLLECTED counter " + (sawCounter ? "yes" : "no")
                             + ", DEPOSIT ALL " + (sawDeposit ? "yes" : "no") + ", WITHDRAW ALL " + (sawWithdraw ? "yes" : "no") + ", " + cardLines + " card lines";
            if (button != null && (state.Attack < 0 || state.Defense < 0))
            {

                var header = new Rectangle(area.X, area.Y, area.Width, button.Box.Bottom - area.Y + 10);
                var labels = Ocr.Read(f, header, s, Prep.None);
                ReadCollectionCounts(labels, state);
                foreach (var label in labels)
                {
                    string key = Parse.Key(label.Text);
                    if (!((key == "ATTACK" && state.Attack < 0) || (key == "DEFENSE" && state.Defense < 0))) continue;
                    int h = Math.Max(8, label.Box.Height);
                    var valueArea = new Rectangle(label.Box.Right, label.Box.Y - h / 2,
                        Math.Min(14 * h, area.Right - label.Box.Right), 2 * h);
                    var value = Ocr.Read(f, valueArea, Math.Max(3, s), Prep.None)
                        .FirstOrDefault(l => Regex.IsMatch(l.Text.Trim(), @"^\+\s*[0-9OoIlS,]+$"));
                    int bonus;
                    if (value == null || !int.TryParse(Parse.Digits(value.Text), out bonus)) continue;
                    if (key == "ATTACK") state.Attack = bonus; else state.Defense = bonus;
                }
            }
            return button;
        }

        static void ReadCollectionCounts(List<OcrLine> top, CollectionState state)
        {
            var collected = top.FirstOrDefault(l => Parse.Key(l.Text).Contains("COIIECTED"));
            if (collected != null && state.Deposited < 0)
            {
                int h = Math.Max(8, collected.Box.Height);

                foreach (var l in top.Where(l => l == collected || (l.Box.X >= collected.Box.Right - h
                    && l.Box.X - collected.Box.Right < 26 * h && Math.Abs(l.CenterY - collected.CenterY) < h)))
                {
                    var m = CollectedRx.Match(l.Text);
                    int count, total;
                    if (m.Success && int.TryParse(Parse.Digits(m.Groups[1].Value), out count)
                        && int.TryParse(Parse.Digits(m.Groups[2].Value), out total) && count <= total)
                    { state.Deposited = count; state.Total = total; break; }
                }
            }
            foreach (var l in top)
            {
                var d = DepositedRx.Match(l.Text);
                int a, b;
                if (d.Success && state.Deposited < 0 && int.TryParse(Parse.Digits(d.Groups[1].Value), out a))
                {
                    state.Deposited = a;
                    if (d.Groups[2].Success && int.TryParse(Parse.Digits(d.Groups[2].Value), out b)) state.Total = b;
                    else
                    {
                        int h = Math.Max(8, l.Box.Height);
                        var below = top.FirstOrDefault(n => n != l && n.Box.Y > l.Box.Y && n.Box.Y - l.Box.Bottom < h && n.Box.X < l.Box.Right && n.Box.Right > l.Box.X
                                                             && Regex.IsMatch(n.Text.Trim(), "^[0-9OoIlS,]{1,5}$"));
                        if (below != null && int.TryParse(Parse.Digits(below.Text), out b)) state.Total = b;
                    }
                }
                foreach (Match m in BonusRx.Matches(l.Text))
                {
                    int v;
                    if (!int.TryParse(Parse.Digits(m.Groups[2].Value), out v)) continue;
                    if (m.Groups[1].Value.ToUpperInvariant() == "ATTACK" && state.Attack < 0) state.Attack = v;
                    if (m.Groups[1].Value.ToUpperInvariant() == "DEFENSE" && state.Defense < 0) state.Defense = v;
                }

                string key = Parse.Key(l.Text);
                if (key == "ATTACK" || key == "DEFENSE")
                {
                    int h = Math.Max(8, l.Box.Height);
                    var value = top.Where(n => n.Box.X >= l.Box.Right && n.Box.X - l.Box.Right < 12 * h
                        && Math.Abs(n.CenterY - l.CenterY) < h / 2 + 1 && Regex.IsMatch(n.Text.Trim(), @"^\+\s*[0-9OoIlS,]+$"))
                        .OrderBy(n => n.Box.X).FirstOrDefault();
                    int v;
                    if (value != null && int.TryParse(Parse.Digits(value.Text), out v))
                    {
                        if (key == "ATTACK" && state.Attack < 0) state.Attack = v;
                        if (key == "DEFENSE" && state.Defense < 0) state.Defense = v;
                    }
                }
            }
        }

        public sealed class DepositResult { public CollectionState Before, After; public string Toast, Window; }

        bool depositPictured;

        internal static bool DepositWindowUp(List<OcrLine> popup)
        {
            var keys = popup.Select(l => Parse.Key(l.Text)).ToList();
            return keys.Any(k => k.Contains("CONFIRM") || k.Contains("AREYOUSURE")) || (keys.Contains("YES") && keys.Contains("NO"));
        }

        public DepositResult DepositCollection()
        {
            if (!OpenTab(Tab.Collection)) return null;
            var r = new DepositResult();
            OcrLine button;
            using (var f = Capture()) button = FindCollectionDeposit(f, out r.Before);

            if (button == null) { Wait(700); using (var f = Capture()) button = FindCollectionDeposit(f, out r.Before); }

            if (button == null) { CloseTerritoryToasts(); Wait(2500); using (var f = Capture()) button = FindCollectionDeposit(f, out r.Before); }

            if (button == null)
            {
                if (!CloseRulingOverPage()) Wait(4000);
                using (var f = Capture())
                {
                    button = FindCollectionDeposit(f, out r.Before);
                    if (button == null)
                    {
                        log("Collection: DEPOSIT ALL not found - nothing pressed (" + collectionSeen + ")");
                        using (var seen = Frame.Marked(f.Bitmap, new Bitmap(f.Bitmap))) Snapshot("collection deposit not found", 60, picture: seen);
                        return null;
                    }
                }
            }
            CheckForPurchaseWindow();
            Press(button, 300);

            if (!depositPictured) { depositPictured = true; Snapshot("collection deposit pressed", 0, true); }
            r.Toast = ReadToast(1500, t => (Parse.Has(t, "DEPOSIT") || Parse.Has(t, "COLLECTION")) && !Parse.Has(t, "BANKED"));
            for (int look = 0; look < 2; look++)
            {
                using (var f = Capture())
                {
                    var popup = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None);
                    CheckForPurchasePrompt(popup);
                    if (DepositWindowUp(popup)) r.Window = string.Join(" ", popup.Select(l => l.Text));
                    FindCollectionDeposit(f, out r.After);
                }

                if (r.Window != null || r.Toast != null || r.After.Deposited != r.Before.Deposited || r.After.Attack != r.Before.Attack) break;
                Wait(700);
            }
            return r;
        }

        static readonly string[] StatsRows = { "RESPECT", "ATTACK POWER", "DEFENSE POWER", "PROPERTY INCOME" };
        static readonly string[] CrewRows = { "HENCHMEN", "EQUIPMENT" };
        static readonly string[] UpgradeRows = { "SKILL POINTS", "ENERGY", "STAMINA", "HEALTH", "BASE ATTACK", "BASE DEFENSE", "PROPERTY CAPACITY" };
        static readonly string[] FamilyRows = { "RANK", "MEMBERS" };
        static readonly string[] PanelTitles = { "YOUR STATS", "YOUR CREW", "YOUR FAMILY", "YOUR UPGRADES", "YOUR RESIDENCE" };

        public SafehouseInfo ReadSafehouse()
        {
            if (!OpenTab(Tab.Safehouse)) return null;
            ScrollPage(0.54, 15);
            var s = new SafehouseInfo();
            string last = null;
            for (int page = 0; page < 8 && !s.Complete; page++)
            {
                string sig;
                using (var f = Capture()) sig = ReadSafehouseFrame(f, s);
                if (sig == last) break;
                last = sig;
                ScrollPage(0.54, -ListNotches(5));
            }
            return s;
        }

        static readonly Regex UpgradePriceRx = new Regex(@"^\s*UPGRADE\s*(?:\$|S(?=\s?[0-9]))\s?([0-9OoIlS]{1,3}(?:[,.][0-9OoIlS]{1,3})*\s*[KMBT]?)\s*$", RegexOptions.IgnoreCase);

        public sealed class SafehouseUpgrade
        {
            public int Level = -1, MaxLevel = -1;
            public string Next;
            public double Price = -1;
            public bool Gold;
            public bool Upgraded, Confirmed;
            public SafehouseUpgrade After;
            public string Toast, Window;
            public string Why;
            public int NeedLevel = -1;
            public string Seen;
        }

        static readonly Regex RequiresLevelRx = new Regex(@"REQUIRES\s*LEVE[LI1]\s*([0-9OoIlS]{1,4})", RegexOptions.IgnoreCase);

        OcrLine ReadUpgradeButton(Frame f, SafehouseUpgrade r)
        {
            var area = PageArea(f);
            int scale = PageScale(f);
            var lines = Ocr.Read(f, area, scale, Prep.None);
            var s = new SafehouseInfo();
            SafehouseTop(f, scale, lines, s);

            if (s.Level <= 0)
                foreach (var t in new[] { Tuple.Create(scale, Prep.WhiteText), Tuple.Create(scale, Prep.WhiteSoft), Tuple.Create(scale + 1, Prep.None) })
                {
                    var more = Ocr.Read(f, area, t.Item1, t.Item2);
                    SafehouseTop(f, t.Item1, more, s);
                    lines.AddRange(more);
                    if (s.Level > 0) break;
                }
            r.Level = s.Level; r.MaxLevel = s.MaxLevel; r.Next = s.Next;

            lines = JoinWrapped(lines, t => Parse.Key(t) == "REQUIRES", t => Regex.IsMatch(t, @"^\s*LEVE[LI1]\s*[0-9OoIlS]{1,4}\s*$", RegexOptions.IgnoreCase));

            lines = JoinWrapped(lines, t => Regex.IsMatch(Parse.Key(t), "^REQUIRESIEVEI$"), t => Regex.IsMatch(t, @"^\s*[0-9OoIlS]{1,4}\s*$"));
            lines = JoinWrapped(JoinUpgrade(lines), t => Parse.Key(t) == "UPGRADE", t => Regex.IsMatch(t, @"^\s*\$\s?[0-9OoIlS]"));

            var needs = lines.FirstOrDefault(l => RequiresLevelRx.IsMatch(l.Text) && l.CenterX > area.X + area.Width / 2);
            int lv;
            if (needs != null && (s.Level > 0 || s.Next != null) && int.TryParse(Parse.Digits(RequiresLevelRx.Match(needs.Text).Groups[1].Value), out lv) && lv > 0) { r.NeedLevel = lv; return null; }
            if (s.Level <= 0) return null;

            Func<OcrLine, double> priceOf = l =>
            {
                double v;
                if (l.CenterX < area.X + area.Width / 2 || !UpgradePriceRx.IsMatch(l.Text)) return -1;
                string p = UpgradePriceRx.Match(l.Text).Groups[1].Value.Trim();
                if (Parse.Money("$" + p, out v) && v >= 1000) return v;
                var e8 = Regex.Match(p, @"^([0-9]{1,3}(?:[.,][0-9]{1,2})?)8$");
                return e8.Success && Parse.Money("$" + e8.Groups[1].Value.Replace(',', '.') + "B", out v) && v >= 1e9 ? v : -1;
            };
            var up = lines.FirstOrDefault(l => priceOf(l) > 0)
                     ?? JoinWrapped(JoinUpgrade(Ocr.Read(f, area, scale, Prep.DarkText)), t => Parse.Key(t) == "UPGRADE", t => Regex.IsMatch(t, @"^\s*\$\s?[0-9OoIlS]")).FirstOrDefault(l => priceOf(l) > 0)
                     ?? RereadUpgrade(f, lines, area, scale, priceOf);

            if (up == null)
            {
                var five = lines.FirstOrDefault(l => l.CenterX >= area.X + area.Width / 2 && Regex.IsMatch(l.Text, @"^\s*UPGRADE\s*5[0-9]{1,2}(?:[.,][0-9])?\s*[KMBT]\s*$", RegexOptions.IgnoreCase));
                double v;
                string rest = five == null ? "" : Regex.Match(five.Text, @"5([0-9.,]+\s*[KMBT])", RegexOptions.IgnoreCase).Groups[1].Value.Replace(" ", "");

                bool goldFace = five != null && GoldFace(f, five.Box);
                if (five != null && Parse.Money("$1" + rest, out v) && v >= 1e6
                    && (goldFace || SameMoney(ReadAgain(f, five, scale, t => SameMoney(t, v)), v)))
                {
                    r.Price = v;
                    r.Gold = goldFace;
                    return new OcrLine { Text = "UPGRADE $1" + rest, Box = five.Box };
                }
            }
            if (up == null)
            {
                r.Seen = string.Join(" / ", lines.Where(l => Parse.Key(l.Text).Contains("UPGRADE") && l.CenterX >= area.X + area.Width / 2).Select(l => l.Text.Trim()));
                return null;
            }
            r.Price = priceOf(up);
            r.Gold = GoldFace(f, up.Box);
            return up;
        }

        static bool SameMoney(string text, double v)
        {
            double c;
            int at = (text ?? "").IndexOf('$');
            return at >= 0 && Parse.Money(text.Substring(at), out c) && Math.Abs(c - v) <= v * 0.001;
        }

        static OcrLine RereadUpgrade(Frame f, List<OcrLine> lines, Rectangle area, int scale, Func<OcrLine, double> priceOf)
        {
            var word = lines.Where(l => Parse.Key(l.Text).StartsWith("UPGRADE") && l.CenterX >= area.X + area.Width / 2).OrderBy(l => l.Box.Y).FirstOrDefault();
            if (word == null) return null;
            int h = Math.Max(8, word.Box.Height);

            var box = Rectangle.Intersect(Rectangle.FromLTRB(word.Box.X - h, word.Box.Y - h / 2, word.Box.Right + 4 * h, word.Box.Bottom + h / 2), area);
            var read = new List<OcrLine>();
            foreach (var t in new[] { Tuple.Create(scale, Prep.WhiteSoft), Tuple.Create(scale + 1, Prep.WhiteSoft), Tuple.Create(scale + 1, Prep.None),
                                      Tuple.Create(scale, Prep.GreyText), Tuple.Create(scale + 1, Prep.Contrast), Tuple.Create(scale + 1, Prep.DarkText) })
            {
                var l = Ocr.Read(f, box, t.Item1, t.Item2).FirstOrDefault(x => priceOf(x) > 0);
                if (l == null) continue;
                var same = read.FirstOrDefault(x => priceOf(x) == priceOf(l));
                if (same != null) return same;
                read.Add(l);
            }

            var under = Rectangle.Intersect(Rectangle.FromLTRB(word.Box.X - h, word.Box.Y - h / 2, word.Box.Right + h, word.Box.Bottom + 2 * h), area);
            read.Clear();
            foreach (var t in new[] { Tuple.Create(scale, Prep.None), Tuple.Create(scale + 1, Prep.None), Tuple.Create(scale, Prep.GreyText), Tuple.Create(scale + 1, Prep.GreyText),
                                      Tuple.Create(scale + 1, Prep.Contrast), Tuple.Create(scale, Prep.DarkText), Tuple.Create(scale + 1, Prep.DarkText) })
            {
                var l = JoinWrapped(Ocr.Read(f, under, t.Item1, t.Item2), x => Parse.Key(x) == "UPGRADE", x => Regex.IsMatch(x, @"^\s*\$\s?[0-9OoIlS]")).FirstOrDefault(x => priceOf(x) > 0);
                if (l == null) continue;
                var same = read.FirstOrDefault(x => priceOf(x) == priceOf(l));
                if (same != null) return same;
                read.Add(l);
            }
            return null;
        }

        static bool GoldFace(Frame f, Rectangle text)
        {
            int h = Math.Max(6, text.Height), gold = 0, n = 0;
            foreach (int side in new[] { -1, 1 })
            {
                int x0 = side < 0 ? text.X - h * 7 / 10 : text.Right + h / 5, x1 = x0 + h / 2;
                for (int x = x0; x <= x1; x++)
                    for (int y = text.Y + h / 4; y <= text.Bottom - h / 4; y++)
                    {
                        if (x < 0 || y < 0 || x >= f.Width || y >= f.Height) continue;
                        n++;
                        if (GoldIsh(f, x, y)) gold++;
                    }
            }
            if (n > 0 && gold >= n * 6 / 10) return true;

            gold = n = 0;
            foreach (int side in new[] { -1, 1 })
            {
                int x0 = side < 0 ? text.X - h * 4 / 10 : text.Right + h / 10, x1 = x0 + h * 3 / 10;
                for (int x = x0; x <= x1; x++)
                    for (int y = text.Y + h / 4; y <= text.Bottom - h / 4; y++)
                    {
                        if (x < 0 || y < 0 || x >= f.Width || y >= f.Height) continue;
                        n++;
                        if (GoldIsh(f, x, y)) gold++;
                    }
            }
            return n > 0 && gold >= n * 7 / 10;
        }

        public SafehouseUpgrade UpgradeSafehouse(double keep)
        {
            var r = new SafehouseUpgrade();
            if (!OpenTab(Tab.Safehouse)) { r.Why = "the Safehouse didn't open"; return r; }
            ScrollPage(0.54, 15);
            OcrLine button;
            double cash;
            using (var f = Capture()) { button = ReadUpgradeButton(f, r); cash = ReadHeader(f).Cash; }

            for (int again = 0; again < 2 && (button == null || r.Next == null) && r.NeedLevel <= 0 && !(r.Level > 0 && r.Level >= r.MaxLevel); again++)
            {
                Wait(800);
                r = new SafehouseUpgrade();
                using (var f = Capture()) { button = ReadUpgradeButton(f, r); cash = ReadHeader(f).Cash; }
            }
            if (r.Level > 0 && r.MaxLevel > 0 && r.Level >= r.MaxLevel) { r.Why = "top level"; return r; }
            if (button == null && r.NeedLevel > 0) { r.Why = "needs level " + r.NeedLevel; return r; }
            if (button == null || r.Next == null)
            {

                r.Why = "its UPGRADE didn't read (" + (r.Level > 0 ? "level " + r.Level : "level not read") + ", " + (r.Next != null ? "next " + r.Next : "NEXT not read")
                      + (button != null ? ", \"" + button.Text.Trim() + "\"" : !string.IsNullOrEmpty(r.Seen) ? ", read \"" + r.Seen + "\"" : ", no UPGRADE read") + ")";
                Snapshot("safehouse upgrade unread", 60);
                return r;
            }
            if (cash < 0) { r.Why = "the cash on hand didn't read"; return r; }
            if (!r.Gold || r.Price > cash - Math.Max(0, keep)) { r.Why = "saving up"; return r; }
            PressSafehouseUpgrade(button, r, cash, keep);

            r.Toast = ReadToast(1500, t => Parse.Has(t, "UPGRADED") || Parse.Has(t, r.Next));
            if (r.Toast != null) r.Upgraded = true;
            for (int look = 0; look < 4; look++)
            {
                if (look > 0) Wait(800);
                using (var f = Capture())
                {
                    var popup = Ocr.Read(f, PopupArea(f), PopupScale(f), Prep.None);
                    CheckForPurchasePrompt(popup);
                    var after = new SafehouseUpgrade();
                    ReadUpgradeButton(f, after);
                    if (after.Level > r.Level) { r.Upgraded = true; r.After = after; break; }
                    if (r.Upgraded) continue;
                    if (look >= 1 && ConfirmUpgrade(popup, r)) continue;
                    if (look == 3) r.Window = string.Join(" ", popup.Select(l => l.Text.Trim()));
                }
            }
            return r;
        }

        void PressSafehouseUpgrade(OcrLine b, SafehouseUpgrade r, double cash, double keep)
        {
            if (b == null || !UpgradePriceRx.IsMatch(b.Text) || r.Level <= 0 || r.Next == null || !r.Gold || r.Price <= 0 || r.Price > cash - Math.Max(0, keep))
                throw new NeverPressException(b != null ? b.Text : "UPGRADE", "not the Safehouse's UPGRADE within the cash on hand");
            NotDisconnected();
            if (OnlyNavigate) RefuseInCheck(b.Text);
            Click(b.CenterX, b.CenterY, 900);
        }

        bool ConfirmUpgrade(List<OcrLine> popup, SafehouseUpgrade r)
        {
            if (r.Confirmed || popup.Any(l => Parse.Has(l.Text, "ROBUX") || l.Text.Contains("R$"))) return false;
            bool samePrice = popup.Any(l => { double v; return l.Text.Contains("$") && !UpgradePriceRx.IsMatch(l.Text) && Parse.Money(l.Text, out v) && Math.Abs(v - r.Price) <= r.Price * 0.01; });
            var yes = popup.FirstOrDefault(l => { string k = Parse.Key(l.Text); return k == "CONFIRM" || k == "YES"; });
            if (!samePrice || yes == null) return false;
            r.Confirmed = true;
            log("Safehouse: a window asked to confirm the upgrade (\"" + string.Join(" ", popup.Select(l => l.Text.Trim())) + "\") - " + yes.Text.Trim() + " pressed");
            Snapshot("safehouse upgrade confirm", 0, false, false);
            Press(yes, 900);
            return true;
        }

        public string ReadSafehouseFrame(Frame f, SafehouseInfo s)
        {
            var area = PageArea(f);
            int scale = PageScale(f);
            var lines = Ocr.Read(f, area, scale, Prep.None);
            SafehouseTop(f, scale, lines, s);

            foreach (var l in lines)
            {
                var pm = Regex.Match(l.Text, @"PRESTIGE\s*([0-9OoIl])\s*OF\s*([0-9])", RegexOptions.IgnoreCase);
                if (pm.Success) s.Prestige = int.Parse(Regex.Replace(Regex.Replace(pm.Groups[1].Value, "[Oo]", "0"), "[Il]", "1"));
            }

            if (s.Level < 0 && lines.Any(l => { string k = Parse.Key(l.Text); return k.StartsWith("UPGRADE") || Regex.IsMatch(k, "^NEXT[A-Z]{4}") || RequiresLevelRx.IsMatch(l.Text); }))
                foreach (var t in new[] { Tuple.Create(scale, Prep.WhiteText), Tuple.Create(scale, Prep.WhiteSoft), Tuple.Create(scale + 1, Prep.None) })
                {
                    SafehouseTop(f, t.Item1, Ocr.Read(f, area, t.Item1, t.Item2), s);
                    if (s.Level > 0) break;
                }

            var titles = new Dictionary<string, OcrLine>();
            foreach (var t in PanelTitles)
            {
                var l = View.Label(lines, t);
                if (l != null) titles[t] = l;
            }
            OcrLine rt;
            int split = titles.TryGetValue("YOUR UPGRADES", out rt) || titles.TryGetValue("YOUR RESIDENCE", out rt)
                ? rt.Box.X - Math.Max(8, rt.Box.Height) : area.X + area.Width / 2;
            var left = Rectangle.FromLTRB(area.Left, area.Top, split, area.Bottom);
            var right = Rectangle.FromLTRB(split, area.Top, area.Right, area.Bottom);

            rowPitch = 0;
            var stats = SafehousePanel(f, scale, lines, titles, "YOUR STATS", left, StatsRows);
            if (stats != null)
            {
                SetInt(stats, 0, ref s.Respect);
                SetInt(stats, 1, ref s.AttackPower);
                SetInt(stats, 2, ref s.DefensePower);
                double money;
                if (s.Income < 0 && stats[3] != null && Parse.Money(stats[3], out money)) s.Income = money;
            }
            var up = SafehousePanel(f, scale, lines, titles, "YOUR UPGRADES", right, UpgradeRows);

            var crew = SafehousePanel(f, scale, lines, titles, "YOUR CREW", left, CrewRows);
            if (crew != null)
            {
                SetOf(crew[0], ref s.Hired, ref s.HireMax);
                SetOf(crew[1], ref s.Gear, ref s.GearMax);
            }
            if (up != null)
            {
                SetInt(up, 0, ref s.SkillPoints);
                SetInt(up, 1, ref s.Energy);
                SetInt(up, 2, ref s.Stamina);
                SetInt(up, 3, ref s.Health);
                SetInt(up, 4, ref s.BaseAttack);
                SetInt(up, 5, ref s.BaseDefense);
                SetInt(up, 6, ref s.Capacity);
            }
            OcrLine famTitle;
            if (titles.TryGetValue("YOUR FAMILY", out famTitle))
            {

                if (famTitle.Box.Bottom + 8 * Math.Max(8, famTitle.Box.Height) <= f.Height
                    || View.Label(lines.Where(l => l.Box.Y > famTitle.Box.Bottom).ToList(), "MEMBERS") != null) s.FamilySeen = true;
                var fam = SafehousePanel(f, scale, lines, titles, "YOUR FAMILY", left, FamilyRows);
                if (fam != null)
                {
                    if (s.Rank == null && fam[0] != null && Regex.IsMatch(fam[0], "[A-Za-z]{3}")) s.Rank = fam[0].Trim();
                    SetOf(fam[1], ref s.Members, ref s.MembersMax);
                }
                if (s.Family == null)
                {

                    var rank = View.Label(lines.Where(l => l.Box.X < split && l.Box.Y > famTitle.Box.Bottom).ToList(), "RANK");
                    int bottom = rank != null ? rank.Box.Y : famTitle.Box.Bottom + 5 * famTitle.Box.Height;
                    var name = lines.Where(l => l.Box.X < split && l.Box.Y > famTitle.Box.Bottom && l.Box.Bottom <= bottom && Regex.Matches(l.Text, "[A-Za-z]").Count >= 3
                                                && Parse.Key(l.Text) != "OPEN").OrderByDescending(l => l.Box.Height).ToList();

                    bool logo = name.RemoveAll(l => Parse.Has(l.Text, "IDLE MAFIA") || Parse.Has(l.Text, "MAFIA GAME")) > 0;
                    if (logo || name.Any(l => Parse.Key(l.Text) == "NONEYET")) s.Family = "None yet";
                    else if (name.Count > 0)
                    {
                        var big = name[0];

                        int h = Math.Max(6, big.Box.Height), z = View.ScaleFor(h);
                        var r = Rectangle.Inflate(big.Box, h / 2, h / 2);
                        string text = new[] { Tuple.Create(z, Prep.WhiteSoft), Tuple.Create(z, Prep.WhiteBright), Tuple.Create(z + 1, Prep.WhiteText) }
                                          .Select(t => Ocr.ReadText(f, r, t.Item1, t.Item2, true)).FirstOrDefault(t => Regex.Matches(t, "[A-Za-z]").Count >= 3);
                        s.Family = Parse.Has(text ?? big.Text, "IDLE MAFIA") || Parse.Has(text ?? big.Text, "MAFIA GAME") ? "None yet" : FamilyName(text ?? big.Text);
                    }
                }
            }

            return string.Join(",", lines.Where(l => !Regex.IsMatch(l.Text, @"\d")).Select(l => Parse.Key(l.Text) + "@" + l.Box.Y));
        }

        static void SetInt(string[] values, int i, ref int field)
        {
            if (field >= 0 || values[i] == null) return;
            var m = Regex.Match(values[i].Trim(), @"([0-9OoIlSB][0-9OoIlSB,]*)$");
            int n;
            if (m.Success && int.TryParse(Parse.Digits(m.Groups[1].Value), out n)) field = n;
        }

        static void SetOf(string text, ref int a, ref int b)
        {
            if (a >= 0 || text == null) return;
            var m = Regex.Match(text, @"([0-9OoIlS]{1,4})\s*of\s*([0-9OoIlS]{1,4})", RegexOptions.IgnoreCase);
            int x, y;
            if (m.Success && int.TryParse(Parse.Digits(m.Groups[1].Value), out x) && int.TryParse(Parse.Digits(m.Groups[2].Value), out y) && x <= y) { a = x; b = y; }
        }

        static string FamilyName(string text)
        {
            string t = Regex.Replace(text.Trim(), @"\s{2,}", " ");
            if (t.Contains("[") && !t.Contains("]")) t = ("Il1|".IndexOf(t[t.Length - 1]) >= 0 ? t.Substring(0, t.Length - 1) : t) + "]";
            return t;
        }

        void SafehouseTop(Frame f, int scale, List<OcrLine> lines, SafehouseInfo s)
        {

            var prestige = lines.Where(l => Parse.Key(l.Text).Contains("PRESTIGE")).OrderBy(l => l.Box.Y).FirstOrDefault();
            if (prestige != null) lines = lines.Where(l => l.Box.Bottom <= prestige.Box.Y).ToList();
            var chip = lines.FirstOrDefault(l => LevelChip.IsMatch(l.Text.ToUpperInvariant()))
                    ?? lines.FirstOrDefault(l => { string k = Parse.Key(l.Text); return k.StartsWith("SAFEHOUSE") && k.Length > 11; });
            if (chip != null && s.Level < 0)
            {
                var m = LevelChip.Match(ReadAgain(f, chip, scale, t => TopLevelOk(LevelChip.Match(t.ToUpperInvariant()))).ToUpperInvariant());
                int a, b;
                if (m.Success && int.TryParse(Parse.Digits(m.Groups[1].Value), out a) && int.TryParse(Parse.Digits(m.Groups[2].Value), out b) && a > 0 && a <= b && b >= 10)
                { s.Level = a; s.MaxLevel = b; }
            }

            OcrLine lone = null;
            if (chip == null || s.Level < 0)
            {
                lone = lines.FirstOrDefault(l => LoneOf.IsMatch(l.Text) && l.CenterX < PageArea(f).X + PageArea(f).Width / 2
                                                 && (lines.Any(n => n.Box.Height * (Bridge.On ? 5 : 2) >= (Bridge.On ? 6 : 3) * l.Box.Height && n.Box.Bottom <= l.Box.Y + (Bridge.On ? l.Box.Height / 2 : 2) && n.Box.Bottom >= l.Box.Y - 3 * n.Box.Height
                                                                   && Math.Abs(n.Box.X - l.Box.X) <= 3 * l.Box.Height && !Regex.IsMatch(n.Text, @"\d") && Regex.Matches(n.Text, "[A-Za-z]").Count >= 4)

                                                     || lines.Any(n => Parse.Key(n.Text).StartsWith("SAFEHOUSEIEVE") && n.Box.Bottom <= l.Box.Y + 2 && n.Box.Bottom >= l.Box.Y - 2 * l.Box.Height
                                                                       && Math.Abs(n.Box.X - l.Box.X) <= l.Box.Height)));
                var m = lone == null ? Match.Empty : LoneOf.Match(ReadAgain(f, lone, scale, t => TopLevelOk(LoneOf.Match(t))));
                int a, b;
                if (m.Success && s.Level < 0 && int.TryParse(Parse.Digits(m.Groups[1].Value), out a) && int.TryParse(Parse.Digits(m.Groups[2].Value), out b) && a > 0 && a <= b && b >= 10)
                { s.Level = a; s.MaxLevel = b; }
                if (chip == null) chip = lone;
            }

            var bonus = lines.FirstOrDefault(l => Parse.Has(l.Text, "INCOME") && Parse.Has(l.Text, "DEFENSE"));
            var beside = lone == null ? null : lines.FirstOrDefault(l => l != lone && Percent.IsMatch(l.Text) && Math.Abs(l.CenterY - lone.CenterY) <= lone.Box.Height
                                                                         && l.Box.X > lone.Box.Right && l.Box.X < lone.Box.Right + 15 * lone.Box.Height);
            foreach (var line in new[] { bonus, beside }.Where(l => l != null))
            {
                if (s.Bonus >= 0) break;
                var m = Percent.Match(ReadAgain(f, line, scale, t => Percent.IsMatch(t)));
                if (m.Success) s.Bonus = int.Parse(Parse.Digits(m.Groups[1].Value));
            }

            if (lone != null && s.Bonus < 0)
            {
                int h = Math.Max(6, lone.Box.Height);
                var r = Rectangle.Intersect(Rectangle.FromLTRB(lone.Box.Right + h, lone.Box.Y - h / 2, lone.Box.Right + 15 * h, lone.Box.Bottom + h / 2), PageArea(f));
                foreach (var how in new[] { Tuple.Create(scale + 1, Prep.WhiteSoft), Tuple.Create(scale + 1, Prep.None), Tuple.Create(scale + 2, Prep.WhiteSoft), Tuple.Create(scale, Prep.WhiteText) })
                {
                    var m = r.Width > 0 && r.Height > 0 ? PercentExact.Match(Ocr.ReadText(f, r, how.Item1, how.Item2)) : Match.Empty;
                    if (m.Success) { s.Bonus = int.Parse(m.Groups[1].Value); break; }
                }
            }
            if (chip != null && s.Estate == null)
            {

                var name = lines.Where(l => l.Box.Bottom <= chip.Box.Y + (Bridge.On ? chip.Box.Height / 2 : 2) && l.Box.Bottom >= chip.Box.Y - 3 * Math.Max(l.Box.Height, chip.Box.Height)
                                            && l.Box.X < chip.CenterX && !Regex.IsMatch(l.Text, @"\d") && Regex.Matches(l.Text, "[A-Za-z]").Count >= 4
                                            && (lone == null || l.Box.Height * (Bridge.On ? 5 : 2) >= (Bridge.On ? 6 : 3) * lone.Box.Height))
                                .OrderByDescending(l => l.Box.Bottom).FirstOrDefault();
                if (name != null) s.Estate = name.Text.Trim();
            }
            var upgrade = JoinUpgrade(lines).FirstOrDefault(l => Parse.Key(l.Text).StartsWith("UPGRADE"));
            if (upgrade != null && s.UpgradeCost < 0)
            {

                double cost;
                if (Parse.Money(ReadAgain(f, upgrade, scale, t => { double c; return Parse.Money(t, out c) && c >= 1000; }), out cost) && cost >= 1000) s.UpgradeCost = cost;
            }

            if (s.Next == null)
            {
                OcrLine next = upgrade == null ? lines.FirstOrDefault(l => Parse.Key(l.Text).StartsWith("NEXT"))
                    : lines.Where(l => l != upgrade && l.Box.Bottom <= upgrade.Box.Y + 2 && l.Box.Bottom >= upgrade.Box.Y - 3 * upgrade.Box.Height
                                       && l.Box.Right > upgrade.Box.X - upgrade.Box.Width && l.Box.X < upgrade.Box.Right && Regex.Matches(l.Text, "[A-Za-z]").Count >= 6)
                           .OrderBy(l => l.Box.Y).FirstOrDefault();
                if (next != null)
                {

                    string t = next.Text.Trim();
                    int colon = t.IndexOf(':');
                    if (colon >= 0 && colon < 8) t = t.Substring(colon + 1);

                    else t = Regex.Replace(t, @"^(NEXT[^A-Za-z0-9\s]?|N\S{1,3}[.:])\s+", "", RegexOptions.IgnoreCase);
                    string name = t.Split(',')[0].Trim();
                    if (name.Length >= 3) s.Next = name;
                    var near = lines.Where(l => l == next || (Math.Abs(l.Box.X - next.Box.Right) < 3 * next.Box.Height && Math.Abs(l.CenterY - next.CenterY) <= next.Box.Height)
                                                || (l.Box.Y > next.Box.Y && l.Box.Y < next.Box.Bottom + next.Box.Height && l.Box.Right > next.Box.X && l.Box.X < next.Box.Right));

                    var pm = near.Select(l => PercentExact.Match(l.Text)).FirstOrDefault(x => x.Success);
                    int h = Math.Max(6, next.Box.Height);
                    var r = Rectangle.FromLTRB(next.Box.X - h, next.Box.Y - h, PageArea(f).Right - 4, next.Box.Bottom + 2 * h);
                    var hows = new[] { Tuple.Create(scale, Prep.WhiteSoft), Tuple.Create(scale + 1, Prep.WhiteSoft), Tuple.Create(scale, Prep.WhiteText), Tuple.Create(scale + 1, Prep.None) };
                    if (pm == null)
                    {

                        foreach (var how in hows)
                            if ((pm = PercentExact.Match(Ocr.ReadText(f, r, how.Item1, how.Item2))).Success) break;
                        if (!pm.Success) pm = null;
                    }
                    if (pm == null) pm = near.Select(l => Percent.Match(l.Text)).FirstOrDefault(x => x.Success);
                    if (pm == null)
                        foreach (var how in hows)
                            if ((pm = Percent.Match(Ocr.ReadText(f, r, how.Item1, how.Item2))).Success) break;
                    if (pm != null && pm.Success) s.NextBonus = int.Parse(Parse.Digits(pm.Groups[1].Value));
                }
            }
        }

        static readonly Regex LevelChip = new Regex(@"LEVE\s?[LI1|]\s*([0-9OIlSB|]{1,3})\s*OF\s*([0-9OIlSB|]{1,3})");

        static bool TopLevelOk(Match m)
        {
            int b;
            return m.Success && int.TryParse(Parse.Digits(m.Groups[2].Value), out b) && b >= 10;
        }

        static readonly Regex LoneOf = new Regex(@"^\s*([0-9OIlS]{1,2})\s*OF\s*([0-9OIlS]{1,2})\s*$");

        static readonly Regex Percent = new Regex(@"\+\s*([0-9OIlS]{1,3}?)\s*(?:[0Oo]/[0Oo]|%|/)");
        static readonly Regex PercentExact = new Regex(@"\+\s*([0-9]{1,3})\s*%");

        static string ReadAgain(Frame f, OcrLine l, int scale, Func<string, bool> ok)
        {
            if (ok(l.Text)) return l.Text;
            int h = Math.Max(6, l.Box.Height);
            var r = new Rectangle(l.Box.X - h, l.Box.Y - h, l.Box.Width + 2 * h, l.Box.Height + 2 * h);
            foreach (var t in new[] { Tuple.Create(scale + 1, Prep.None), Tuple.Create(Math.Max(2, scale - 1), Prep.None), Tuple.Create(scale + 2, Prep.None),
                                      Tuple.Create(Math.Max(2, scale - 1), Prep.Contrast), Tuple.Create(scale + 3, Prep.WhiteSoft), Tuple.Create(scale, Prep.WhiteText) })
            {
                string text = Ocr.ReadText(f, r, t.Item1, t.Item2);
                if (ok(text)) return text;
            }
            return l.Text;
        }

        double rowPitch;

        string[] SafehousePanel(Frame f, int scale, List<OcrLine> lines, Dictionary<string, OcrLine> titles, string title, Rectangle column, string[] rows)
        {
            OcrLine t;
            if (!titles.TryGetValue(title, out t)) return null;
            int bottom = titles.Values.Where(o => o != t && o.Box.Y > t.Box.Bottom && o.CenterX >= column.Left && o.CenterX < column.Right)
                               .Select(o => o.Box.Y).DefaultIfEmpty(column.Bottom).Min();
            var inPanel = lines.Where(l => l != t && l.CenterY > t.Box.Bottom && l.CenterY < bottom && l.CenterX >= column.Left && l.CenterX < column.Right).ToList();
            int valueLeft = column.Left + column.Width * 6 / 10;

            var y = new int[rows.Length];
            var found = new bool[rows.Length];
            var heights = new List<int>();
            for (int i = 0; i < rows.Length; i++)
            {
                var label = View.Label(inPanel.Where(l => l.Box.Right < valueLeft || Regex.IsMatch(l.Text, @"\d")).ToList(), rows[i]);
                if (label == null) continue;
                y[i] = label.CenterY; found[i] = true; heights.Add(label.Box.Height);
            }
            var steps = new List<double>();
            for (int i = 0; i < rows.Length; i++)
                for (int j = i + 1; j < rows.Length; j++)
                    if (found[i] && found[j] && y[j] > y[i]) steps.Add((double)(y[j] - y[i]) / (j - i));
            double pitch = steps.Count > 0 ? steps.OrderBy(x => x).ElementAt(steps.Count / 2) : 0;

            if (pitch > 0 && rowPitch <= 0) rowPitch = pitch;
            if (pitch <= 0) pitch = rowPitch;
            int rh = heights.Count > 0 ? heights.OrderBy(x => x).ElementAt(heights.Count / 2) : Math.Max(8, t.Box.Height * 2 / 3);

            var values = new string[rows.Length];
            for (int i = 0; i < rows.Length; i++)
            {
                if (!found[i])
                {
                    if (pitch <= 0 || !found.Any(x => x)) continue;
                    int k = Enumerable.Range(0, rows.Length).Where(j => found[j]).OrderBy(j => Math.Abs(j - i)).First();
                    y[i] = y[k] + (int)Math.Round((i - k) * pitch);
                    if (y[i] <= t.Box.Bottom || y[i] >= bottom - rh / 2 || y[i] > column.Bottom - rh) continue;
                }
                int band = Math.Max(rh * 8 / 10, (int)(pitch * 0.35));
                var value = inPanel.Where(l => l.Box.Right >= valueLeft && Math.Abs(l.CenterY - y[i]) <= band).OrderByDescending(l => l.Box.Right).FirstOrDefault();
                if (value != null && RowValueOk(rows[i], value.Text)) { values[i] = value.Text; continue; }
                if (NumberRow(rows[i]))
                {

                    int reach = pitch > 0 ? (int)Math.Min(pitch * 0.7, 1.6 * rh) : rh * 6 / 5;
                    var ink = InkBox(f, Rectangle.FromLTRB(valueLeft, y[i] - reach, column.Right - 2, y[i] + reach));
                    int n = ink.Height >= rh / 2 && ink.Height <= 2 * rh ? ReadLoneNumber(f, ink) : -1;
                    if (n >= 0) { values[i] = n.ToString(); continue; }
                }
                values[i] = ReadRowValue(f, scale, rows[i], Rectangle.FromLTRB(column.Left + 2, y[i] - rh, column.Right - 2, y[i] + rh), valueLeft);
            }
            return values;
        }

        static bool NumberRow(string row) { return row != "PROPERTY INCOME" && row != "HENCHMEN" && row != "EQUIPMENT" && row != "MEMBERS" && row != "RANK"; }

        static Rectangle InkBox(Frame f, Rectangle r)
        {
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            r.Intersect(new Rectangle(0, 0, f.Width, f.Height));
            for (int y = r.Top; y < r.Bottom; y++)
            {
                int first = -1, last = -1, n = 0;
                for (int x = r.Left; x < r.Right; x++)
                {
                    var c = f.Pixel(x, y);

                    if ((c.R + c.G + c.B) / 3 < 170 && !(c.R >= 180 && c.G >= 140 && c.B < 120) && !EventOrange(c)) continue;
                    if (first < 0) first = x;
                    last = x; n++;
                }
                if (first < 0 || n > r.Width / 2) continue;
                x0 = Math.Min(x0, first); x1 = Math.Max(x1, last); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
            }
            return x1 < 0 ? Rectangle.Empty : Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1);
        }

        internal static int ReadLoneNumber(Frame f, Rectangle ink) { return ReadLoneNumber(f, ink, new[] { 2, 3 }); }

        internal static int ReadLoneNumber(Frame f, Rectangle ink, int[] tries) { return ReadLoneNumber(f, ink, tries, null); }

        internal static int ReadLoneNumber(Frame f, Rectangle ink, int[] tries, Func<string, bool> fits)
        {
            var crop = Rectangle.Inflate(ink, 2, 2);
            var back = f.Pixel(crop.X, crop.Y);
            int m = Math.Max(4, ink.Height);
            foreach (int copies in tries)
            {
                var bmp = new Bitmap(2 * m + copies * crop.Width + (copies - 1) * m, crop.Height + 2 * m, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(back);
                    for (int k = 0; k < copies; k++)
                        g.DrawImage(f.Bitmap, new Rectangle(m + k * (crop.Width + m), m, crop.Width, crop.Height), crop, GraphicsUnit.Pixel);
                }
                using (var copy = new Frame(bmp))
                    foreach (var t in new[] { Tuple.Create(2, Prep.None), Tuple.Create(3, Prep.None), Tuple.Create(2, Prep.WhiteText), Tuple.Create(2, Prep.Contrast), Tuple.Create(3, Prep.WhiteBright) })
                    {
                        string text = Ocr.ReadText(copy, new Rectangle(0, 0, copy.Width, copy.Height), t.Item1, t.Item2);
                        if (Regex.IsMatch(text, @"[A-Za-z]{2}") && !Regex.IsMatch(text, @"^[\sOo0]+$")) continue;
                        string d = Parse.Digits(text);
                        if (d.Length == 0 || d.Length % copies != 0) continue;
                        string one = d.Substring(0, d.Length / copies);

                        var parts = Regex.Split(text.Trim(), @"\s+").Select(Parse.Digits).Where(p => p.Length > 0).ToList();
                        if (one.Length == 0 || parts.Any(p => p.Length % one.Length != 0 || Enumerable.Range(0, p.Length / one.Length).Any(k => p.Substring(k * one.Length, one.Length) != one))) continue;
                        int n;
                        if (one.Length <= 7 && Enumerable.Range(1, copies - 1).All(k => d.Substring(k * one.Length, one.Length) == one)
                            && (fits == null || fits(one)) && int.TryParse(one, out n)) return n;
                    }
            }
            return -1;
        }

        internal static int ReadBesideWord(Frame f, Rectangle ink, Func<string, bool> fits)
        {
            var crop = Rectangle.Inflate(ink, 2, 2);
            crop.Intersect(new Rectangle(0, 0, f.Width, f.Height));
            if (crop.Width < 3 || crop.Height < 3) return -1;
            int lo = 255, hi = 0;
            for (int y = crop.Top; y < crop.Bottom; y++)
                for (int x = crop.Left; x < crop.Right; x++) { var c = f.Pixel(x, y); int v = (c.R + c.G + c.B) / 3; lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
            if (hi - lo < 40) return -1;
            int found = -1, agree = 0;
            using (var src = new Bitmap(crop.Width, crop.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                for (int y = 0; y < crop.Height; y++)
                    for (int x = 0; x < crop.Width; x++)
                    {
                        var c = f.Pixel(crop.X + x, crop.Y + y);
                        int w = 255 - Math.Max(0, Math.Min(255, ((c.R + c.G + c.B) / 3 - lo) * 255 / (hi - lo)));
                        src.SetPixel(x, y, Color.FromArgb(w, w, w));
                    }
                foreach (int zoom in new[] { 2, 3 })
                {
                    int cw = crop.Width * zoom, ch = crop.Height * zoom, m = ch;
                    var bmp = new Bitmap(2 * m + 4 * ch + cw, ch + 2 * m, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(bmp))
                    using (var font = new Font("Arial", ch * 0.75f, FontStyle.Regular, GraphicsUnit.Pixel))
                    {
                        g.Clear(Color.White);
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                        var size = g.MeasureString("COST", font);
                        g.DrawString("COST", font, Brushes.Black, m, m + (ch - size.Height) / 2);
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.DrawImage(src, new Rectangle(m + (int)size.Width + m / 2, m, cw, ch), new Rectangle(0, 0, crop.Width, crop.Height), GraphicsUnit.Pixel);
                    }
                    using (var copy = new Frame(bmp))
                        foreach (int scale in new[] { 1, 2 })
                        {
                            var mm = Regex.Match(Ocr.ReadText(copy, new Rectangle(0, 0, copy.Width, copy.Height), scale, Prep.None, true), @"^\s*COST\s*-?\s*([0-9]{1,7})\s*$", RegexOptions.IgnoreCase);
                            int n;
                            if (!mm.Success || (fits != null && !fits(mm.Groups[1].Value)) || !int.TryParse(mm.Groups[1].Value, out n)) continue;
                            if (found >= 0 && n != found) return -1;
                            found = n;
                            if (++agree >= 2) return found;
                        }
                }
            }
            return -1;
        }

        static bool RowValueOk(string row, string text)
        {
            double money;
            if (row == "PROPERTY INCOME") return Parse.Money(text, out money);
            if (row == "HENCHMEN" || row == "EQUIPMENT" || row == "MEMBERS") return Regex.IsMatch(text, @"[0-9OoIlS]{1,4}\s*of\s*[0-9OoIlS]{1,4}", RegexOptions.IgnoreCase);
            if (row == "RANK") return Regex.IsMatch(text.Trim(), @"^[A-Za-z]{3,}$");
            return Regex.IsMatch(text.Trim(), @"(^|\s)[0-9OoIlSB][0-9OoIlSB,]*$") && Regex.IsMatch(text, @"[0-9]|^\s*[Oo]\s*$");
        }

        static string ReadRowValue(Frame f, int scale, string row, Rectangle r, int valueLeft)
        {
            var strip = Rectangle.FromLTRB(valueLeft, r.Top, r.Right, r.Bottom);
            foreach (var t in new[]
            {
                Tuple.Create(r, scale, Prep.None), Tuple.Create(r, Math.Max(2, scale - 1), Prep.None), Tuple.Create(r, scale + 1, Prep.Contrast),
                Tuple.Create(strip, 2, Prep.WhiteText), Tuple.Create(strip, 2, Prep.WhiteSoft), Tuple.Create(strip, 3, Prep.WhiteText), Tuple.Create(r, scale + 1, Prep.None),
            })
            {
                var value = Ocr.Read(f, t.Item1, t.Item2, t.Item3).Where(l => l.Box.Right >= valueLeft).OrderByDescending(l => l.Box.Right).FirstOrDefault();
                if (value != null && RowValueOk(row, value.Text)) return value.Text;
            }
            return null;
        }
    }

    sealed class NeverPressException : Exception
    {
        public NeverPressException(string text, string why) : base("refused to press \"" + (text ?? "").Trim() + "\" (" + why + ")") { }
    }

    static class NeverPress
    {

        static readonly string[] Anywhere =
        {
            "ROBUX", "WITHDRAW", "SABOTAGE", "FINISH NOW", "CANCEL", "REPLACE", "DELETE", "START A HEIST", "BLACK MARKET",
            "PROPERTIES", "MAKE BOSS", "LEAVE FAMILY", "UNEQUIP", "DISMISS", "AUTO ROLL", "UNLOCK", "RECALL", "DECLARE WAR",
            "DONATE", "INVITE", "UPGRADE", "TRIBUTE", "GARRISON", "TICKET", "PURCHASE", "REFILL", "GOLD BARS", "GAME PASS",
            "GAMEPASS", "USE DEFAULT", "RANDOM COLOR", "NOT ELIGIBLE", "PICK A DISTRICT", "RESET ALL", "DEMOLISH",
            "AUTO BUY",

            "INCREASE YOUR LUCK", "OFFLINE OPERATION", "RECENT ATTACKS", "LEADERBOARD", "WAR TARGETS ONLY",

            "ATTACK BACK",

            "PRESTIGE", "REACH LEVEL",

            "BREAK SHIELD",

            "STOP ALL AUTO ROLLS", "AUTO ROLLING", "ROLLING FOR",

            "FAVORS LEFT", "LEDGER", "GEAR SETS",

            "BANDAGE", "MEDKIT",

            "COLD BARS",

            "PROTECT TREE", "EXTRA STEAL", "FILL WITH COAL", "EVENT SHOP",
        };

        static readonly string[] Word = { "SHIELD", "SHIELDS" };

        static readonly string[] WordStart =
        {
            "BUY", "SELL", "TRADE", "SHOP", "GIFT", "HIRE", "PAY", "SPEND", "SAVE", "EDIT", "JOIN", "GIVE", "ROLL", "RANKS",
            "ACCEPT", "SEND", "SETTINGS", "PRODUCTS", "HOURS", "TRAIN", "REWARDS",
        };

        static readonly string[] Whole = { "OPEN", "DEPOSIT", "STOP", "REFRESH", "SEARCH",

            "AUTO" };

        static readonly string[] Allowed = { "GIVE 5" };
        static readonly string[] AllowedKeys = Allowed.Select(K).ToArray();

        static readonly string[] AnywhereKeys = Anywhere.Select(K).ToArray();
        static readonly string[] WordStartKeys = WordStart.Select(K).ToArray();
        static readonly string[] WholeKeys = Whole.Select(K).ToArray();
        static readonly string[] WordKeys = Word.Select(K).ToArray();

        static string K(string s) { return Parse.Key(s).Replace('Q', 'R'); }

        public static string Why(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string raw = text.Trim();
            if (Regex.IsMatch(raw, @"R\s?\$")) return "R$ (Robux)";
            if (Regex.IsMatch(raw, @"\$\s?[0-9OoIlS]")) return "a $ price";
            if (Regex.IsMatch(raw, @"^[+\-−–—]$")) return "a + or - button";
            if (Regex.IsMatch(raw, @"(^|\s)[0-9OoIl]{1,4}\s*KEYS?\b", RegexOptions.IgnoreCase)) return "N KEYS";
            string key = K(raw), words = " " + Fold(raw) + " ";
            if (AllowedKeys.Contains(key)) return null;

            if (Regex.IsMatch(key, "^ATTACKA[GC6]A[A-Z0-9]?N$")) return null;
            for (int i = 0; i < AnywhereKeys.Length; i++) if (key.Contains(AnywhereKeys[i]) || AlmostIn(key, AnywhereKeys[i])) return Anywhere[i];
            for (int i = 0; i < WordStartKeys.Length; i++) if (words.Contains(" " + WordStartKeys[i])) return WordStart[i];
            for (int i = 0; i < WordKeys.Length; i++) if (words.Contains(" " + WordKeys[i] + " ")) return Word[i];
            for (int i = 0; i < WholeKeys.Length; i++) if (key == WholeKeys[i]) return Whole[i];

            var one = new List<OcrLine> { new OcrLine { Text = raw } };
            foreach (var t in NeverTabs) if (View.Label(one, View.TabLabels[t]) != null) return View.TabLabels[t];
            return null;
        }

        static readonly Tab[] NeverTabs = { Tab.Trade, Tab.BlackMarket, Tab.Shop, Tab.Properties };

        static bool AlmostIn(string key, string entry)
        {
            int off = entry.Length >= 10 ? 2 : 1;
            if (entry.Length < 7 || key.Length < entry.Length - off) return false;
            for (int start = 0; start + entry.Length - off <= key.Length; start++)
                for (int len = entry.Length - off; len <= entry.Length + off && start + len <= key.Length; len++)
                    if (View.Distance(key.Substring(start, len), entry) <= off) return true;
            return false;
        }

        static string Fold(string s)
        {
            var words = Regex.Split((s ?? "").ToUpperInvariant(), @"[^\p{L}\p{N}]+").Where(w => w.Length > 0).Select(K);
            return string.Join(" ", words);
        }
    }

    sealed class SafehouseInfo
    {
        public string Estate, Next, Family, Rank;
        public int Level = -1, MaxLevel = -1, Bonus = -1, NextBonus = -1;
        public double UpgradeCost = -1, Income = -1;
        public int Respect = -1, AttackPower = -1, DefensePower = -1;
        public int Hired = -1, HireMax = -1, Gear = -1, GearMax = -1;
        public int SkillPoints = -1, Energy = -1, Stamina = -1, Health = -1, BaseAttack = -1, BaseDefense = -1, Capacity = -1;
        public int Members = -1, MembersMax = -1;
        public int Prestige = -1;
        public bool FamilySeen;

        public bool NoFamily { get { return Family != null && Parse.Key(Family) == "NONEYET"; } }

        public bool Complete
        {
            get
            {
                return Level > 0 && Respect >= 0 && AttackPower >= 0 && DefensePower >= 0 && Income >= 0 && Hired >= 0 && Gear >= 0
                    && SkillPoints >= 0 && Energy >= 0 && Stamina >= 0 && Health >= 0 && BaseAttack >= 0 && BaseDefense >= 0 && Capacity >= 0
                    && FamilySeen && (Members >= 0 || Family == null || NoFamily);
            }
        }

        public int Found
        {
            get
            {
                return new[] { Level, Respect, AttackPower, DefensePower, Hired, Gear, SkillPoints, Energy, Stamina, Health, BaseAttack, BaseDefense, Capacity, Members }.Count(v => v >= 0)
                    + (Income >= 0 ? 1 : 0) + (UpgradeCost >= 0 ? 1 : 0);
            }
        }

        static string N(int v) { return v >= 0 ? v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : "?"; }
        static string Of(int a, int b) { return a >= 0 ? a + " of " + b : "?"; }

        public static string Money(double v)
        {
            if (v < 0) return "?";
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            if (v >= 1e12) return "$" + (v / 1e12).ToString("0.##", ci) + "T";
            if (v >= 1e9) return "$" + (v / 1e9).ToString("0.##", ci) + "B";
            if (v >= 1e6) return "$" + (v / 1e6).ToString("0.##", ci) + "M";
            return "$" + v.ToString("N0", ci);
        }

        public string[] Lines()
        {
            return new[]
            {
                "Safehouse: " + (Estate ?? "?") + ", level " + Of(Level, MaxLevel) + (Bonus >= 0 ? " (+" + Bonus + "% income, attack and defense)" : "")

                    + (Next != null || UpgradeCost >= 0 ? ". Next: " + (Next ?? "?") + (NextBonus >= 0 ? " (+" + NextBonus + "%)" : "") + (UpgradeCost >= 0 ? " for " + Money(UpgradeCost) : "") : ""),
                "Your stats: respect " + N(Respect) + ", attack power " + N(AttackPower) + ", defense power " + N(DefensePower) + ", property income " + Money(Income) + " an hour",
                "Your crew: " + Of(Hired, HireMax) + " henchmen hired, " + Of(Gear, GearMax) + " equipment slots filled",
                "Your upgrades: " + N(SkillPoints) + " skill points, energy " + N(Energy) + ", stamina " + N(Stamina) + ", health " + N(Health)
                    + ", base attack " + N(BaseAttack) + ", base defense " + N(BaseDefense) + ", property capacity " + N(Capacity),
                "Your family: " + (Family ?? (FamilySeen ? "none read" : "?")) + (Rank != null ? ", rank " + Rank : "") + (Members >= 0 ? ", " + Of(Members, MembersMax) + " members" : ""),
            };
        }
    }
}
