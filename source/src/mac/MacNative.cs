using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace IdleMafiaBot
{

    static class Native
    {
        public struct POINT { public int X, Y; }
        public struct RECT { public int Left, Top, Right, Bottom; }

        public static uint Now { get { return unchecked((uint)Environment.TickCount); } }

        public static uint LastInputTick()
        {
            try
            {
                double s = Mac.CGEventSourceSecondsSinceLastEventType(Mac.HidState, Mac.AnyInput);
                if (double.IsNaN(s) || s < 0) return 0;
                if (s > 86400) s = 86400;
                return unchecked(Now - (uint)(s * 1000));
            }
            catch (Exception) { return 0; }
        }

        public static IntPtr RealPixels() { return IntPtr.Zero; }
        public static void RestorePixels(IntPtr before) { }

        public static bool GetCursorPos(out POINT p)
        {
            var at = Mac.Pointer();
            p = RobloxWindow.ToPicture(at);
            return true;
        }

        public static IntPtr GetForegroundWindow() { return RobloxWindow.Frontmost(); }

        public static bool PcMemory(out long total, out long free, out long more) { total = free = more = -1; return false; }

        public static long BotMemory()
        {
            try { using (var p = Process.GetCurrentProcess()) return p.WorkingSet64; }
            catch (Exception) { return -1; }
        }

        public static string Size(long bytes)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            double gb = bytes / (1024.0 * 1024 * 1024);
            if (gb < 1) return (bytes >> 20).ToString(ci) + " MB";
            return gb.ToString(gb >= 10 ? "0" : "0.0", ci) + " GB";
        }

        public static string MemoryText()
        {
            long own = BotMemory();
            string bot = own >= 0 ? "the bot uses " + Size(own) : "the bot's own memory isn't known";
            try
            {
                string total = Run("/usr/sbin/sysctl", "-n hw.memsize").Trim();
                long t;
                if (long.TryParse(total, out t)) return bot + "; this Mac has " + Size(t);
            }
            catch (Exception) { }
            return bot;
        }

        internal static string Run(string file, string args)
        {
            var start = new ProcessStartInfo(file, args) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            using (var p = Process.Start(start))
            {
                string o = p.StandardOutput.ReadToEnd();
                p.WaitForExit(5000);
                return o;
            }
        }
    }

    sealed class OutOfMemoryPause : Exception { public OutOfMemoryPause(Exception e) : base("the machine ran out of memory", e) { } }

    sealed class WindowChangedException : Exception { public WindowChangedException(string m) : base(m) { } }

    sealed class UserBusyException : Exception { public UserBusyException() : base("you started using the Mac") { } }

    static class Mac
    {
        const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
        const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        const string AS = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";

        [StructLayout(LayoutKind.Sequential)] public struct CGPoint { public double X, Y; public CGPoint(double x, double y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)] public struct CGRect { public double X, Y, W, H; }

        public const int HidState = 1;
        public const uint AnyInput = 0xFFFFFFFF;
        const int HidTap = 0;
        const int LeftDown = 1, LeftUp = 2, Moved = 5;
        const uint Utf8 = 0x08000100;

        [DllImport(CG)] public static extern double CGEventSourceSecondsSinceLastEventType(int state, uint type);
        [DllImport(CG)] static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeTo);
        [DllImport(CG)] static extern IntPtr CGEventCreate(IntPtr source);
        [DllImport(CG)] static extern CGPoint CGEventGetLocation(IntPtr ev);
        [DllImport(CG)] static extern IntPtr CGEventCreateMouseEvent(IntPtr source, int type, CGPoint at, int button);
        [DllImport(CG)] static extern IntPtr CGEventCreateKeyboardEvent(IntPtr source, ushort key, [MarshalAs(UnmanagedType.I1)] bool down);

        [DllImport(CG)] static extern IntPtr CGEventCreateScrollWheelEvent2(IntPtr source, int units, uint count, int wheel1, int wheel2, int wheel3);
        [DllImport(CG)] static extern void CGEventPost(int tap, IntPtr ev);
        [DllImport(CG)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CGPreflightScreenCaptureAccess();
        [DllImport(CG)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CGRequestScreenCaptureAccess();
        [DllImport(CG)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CGRectMakeWithDictionaryRepresentation(IntPtr dict, out CGRect rect);
        [DllImport(AS)] [return: MarshalAs(UnmanagedType.I1)] static extern bool AXIsProcessTrusted();

        [DllImport(CF)] static extern long CFArrayGetCount(IntPtr a);
        [DllImport(CF)] static extern IntPtr CFArrayGetValueAtIndex(IntPtr a, long i);
        [DllImport(CF)] static extern IntPtr CFDictionaryGetValue(IntPtr d, IntPtr key);
        [DllImport(CF)] static extern IntPtr CFStringCreateWithCString(IntPtr alloc, byte[] s, uint enc);
        [DllImport(CF)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CFStringGetCString(IntPtr s, byte[] buf, long size, uint enc);
        [DllImport(CF)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CFNumberGetValue(IntPtr n, long type, out long value);
        [DllImport(CF)] [return: MarshalAs(UnmanagedType.I1)] static extern bool CFBooleanGetValue(IntPtr b);
        [DllImport(CF)] static extern void CFRelease(IntPtr o);

        static IntPtr Key(string s) { return CFStringCreateWithCString(IntPtr.Zero, Encoding.UTF8.GetBytes(s + "\0"), Utf8); }
        static readonly IntPtr KNumber = Key("kCGWindowNumber"), KPid = Key("kCGWindowOwnerPID"), KOwner = Key("kCGWindowOwnerName"),
            KBounds = Key("kCGWindowBounds"), KLayer = Key("kCGWindowLayer"), KOnscreen = Key("kCGWindowIsOnscreen");

        public struct Win { public uint Id; public int Pid; public string Owner; public CGRect Bounds; public int Layer; public bool OnScreen; }

        public static List<Win> Windows(bool onScreenOnly)
        {
            var list = new List<Win>();
            IntPtr all = CGWindowListCopyWindowInfo(onScreenOnly ? 1u | 16u : 0u, 0);
            if (all == IntPtr.Zero) return list;
            try
            {
                long n = CFArrayGetCount(all);
                for (long i = 0; i < n; i++)
                {
                    IntPtr d = CFArrayGetValueAtIndex(all, i);
                    var w = new Win { Id = (uint)Number(d, KNumber), Pid = (int)Number(d, KPid), Layer = (int)Number(d, KLayer), Owner = Text(d, KOwner) };
                    IntPtr b = CFDictionaryGetValue(d, KBounds);
                    if (b != IntPtr.Zero) CGRectMakeWithDictionaryRepresentation(b, out w.Bounds);
                    IntPtr on = CFDictionaryGetValue(d, KOnscreen);
                    w.OnScreen = on != IntPtr.Zero && CFBooleanGetValue(on);
                    list.Add(w);
                }
            }
            finally { CFRelease(all); }
            return list;
        }

        static long Number(IntPtr d, IntPtr key)
        {
            IntPtr v = CFDictionaryGetValue(d, key);
            long n = 0;
            if (v != IntPtr.Zero) CFNumberGetValue(v, 4  , out n);
            return n;
        }

        static string Text(IntPtr d, IntPtr key)
        {
            IntPtr v = CFDictionaryGetValue(d, key);
            if (v == IntPtr.Zero) return "";
            var buf = new byte[512];
            if (!CFStringGetCString(v, buf, buf.Length, Utf8)) return "";
            int len = Array.IndexOf(buf, (byte)0);
            return Encoding.UTF8.GetString(buf, 0, len < 0 ? buf.Length : len);
        }

        public static CGPoint Pointer()
        {
            IntPtr e = CGEventCreate(IntPtr.Zero);
            if (e == IntPtr.Zero) return new CGPoint();
            try { return CGEventGetLocation(e); }
            finally { CFRelease(e); }
        }

        static void Post(IntPtr e)
        {
            if (e == IntPtr.Zero) throw new WindowChangedException("macOS made no mouse or key event");
            try { CGEventPost(HidTap, e); }
            finally { CFRelease(e); }
        }

        public static void Move(double x, double y) { Post(CGEventCreateMouseEvent(IntPtr.Zero, Moved, new CGPoint(x, y), 0)); }
        public static void Down(double x, double y) { Post(CGEventCreateMouseEvent(IntPtr.Zero, LeftDown, new CGPoint(x, y), 0)); }
        public static void Up(double x, double y) { Post(CGEventCreateMouseEvent(IntPtr.Zero, LeftUp, new CGPoint(x, y), 0)); }

        public static void Wheel(int lines) { Post(CGEventCreateScrollWheelEvent2(IntPtr.Zero, 1  , 1, lines, 0, 0)); }
        public static void KeyEvent(ushort code, bool down) { Post(CGEventCreateKeyboardEvent(IntPtr.Zero, code, down)); }

        public static string Permissions(bool ask)
        {
            var missing = new List<string>();
            try { if (!CGPreflightScreenCaptureAccess()) { missing.Add("Screen Recording"); if (ask) CGRequestScreenCaptureAccess(); } }
            catch (Exception) { }
            try { if (!AXIsProcessTrusted()) missing.Add("Accessibility"); }
            catch (Exception) { }
            if (missing.Count == 0) return null;
            return "macOS hasn't allowed " + string.Join(" and ", missing) + " for Terminal yet: System Settings > Privacy & Security > "
                + string.Join(" and ", missing) + ", switch Terminal on, then close Terminal completely (Cmd+Q) and start the macro again";
        }
    }

    sealed class RobloxWindow
    {
        public IntPtr Handle { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public IntPtr Pinned;
        public bool NoFallback;
        public static volatile IntPtr[] Taken = new IntPtr[0];

        Mac.CGRect bounds;
        double top, scale = 1;
        int pid;
        static volatile RobloxWindow current;

        public const string Bundle = "com.roblox.RobloxPlayer";

        static bool Ours(Mac.Win w)
        {
            string o = w.Owner ?? "";
            return o.IndexOf("Roblox", StringComparison.OrdinalIgnoreCase) >= 0 && o.IndexOf("Studio", StringComparison.OrdinalIgnoreCase) < 0
                && w.Layer == 0 && w.Bounds.W >= 300 && w.Bounds.H >= 200;
        }

        static List<Mac.Win> RobloxWindows()
        {
            var list = new List<Mac.Win>();
            try { foreach (var w in Mac.Windows(false)) if (Ours(w)) list.Add(w); }
            catch (Exception) { }
            return list;
        }

        public static List<IntPtr> All()
        {
            var all = new List<IntPtr>();
            foreach (var w in RobloxWindows()) all.Add(new IntPtr(w.Id));
            return all;
        }

        public static IntPtr Frontmost()
        {
            try
            {
                foreach (var w in Mac.Windows(true))
                    if (w.Layer == 0 && w.Bounds.W > 50 && w.Bounds.H > 50) return new IntPtr(w.Id);
            }
            catch (Exception) { }
            return IntPtr.Zero;
        }

        static bool said;

        public bool Find()
        {
            if (!said)
            {
                said = true;
                string why = Mac.Permissions(true);
                var note = Note;
                if (note != null) note(why == null ? "macOS: Screen Recording and Accessibility are allowed" : "Problem: " + why);
            }
            var ws = RobloxWindows();
            Mac.Win? pick = null;
            foreach (var w in ws)
            {
                if (Pinned != IntPtr.Zero && new IntPtr(w.Id) != Pinned) continue;
                if (pick == null || (w.OnScreen && !pick.Value.OnScreen) || (w.OnScreen == pick.Value.OnScreen && w.Bounds.W * w.Bounds.H > pick.Value.Bounds.W * pick.Value.Bounds.H)) pick = w;
            }
            if (pick == null) { Handle = IntPtr.Zero; return false; }
            Take(pick.Value);
            current = this;
            if (Width == 0 && !Minimized) try { using (Grab()) { } } catch (Exception) { }
            return true;
        }

        void Take(Mac.Win w)
        {
            Handle = new IntPtr(w.Id);
            pid = w.Pid;
            bounds = w.Bounds;
            Minimized = !w.OnScreen;

            int over;
            if (int.TryParse(Environment.GetEnvironmentVariable("IDLE_TITLEBAR"), out over) && over >= 0) top = over;
            else top = w.Bounds.Y <= 0.5 ? 0 : 28;
        }

        public bool Minimized { get; private set; }

        public static volatile bool ScreenFirst;
        public bool ScreenOnly;
        public static int EmptyPictures, ScreenCopies, Asked, HalfDrawn;
        internal static bool TestWhite = false;
        public static volatile string CoveredBy;

        public static string OtherWindow() { return null; }

        public static Action<string> Note;

        public Frame Capture()
        {
            if (Handle == IntPtr.Zero) throw new WindowChangedException("Roblox was closed");
            Refresh();
            if (Minimized) throw new WindowChangedException("Roblox is minimized");
            return Grab();
        }

        void Refresh()
        {
            foreach (var w in RobloxWindows())
                if (new IntPtr(w.Id) == Handle) { Take(w); return; }
            Handle = IntPtr.Zero;
            throw new WindowChangedException("Roblox was closed");
        }

        static readonly string ShotFile = Path.Combine(Path.GetTempPath(), "idlemafia-shot-" + Process.GetCurrentProcess().Id + ".png");

        Frame Grab()
        {
            try { File.Delete(ShotFile); } catch (Exception) { }
            var start = new ProcessStartInfo("/usr/sbin/screencapture", "-x -o -t png -l" + Handle.ToInt64() + " \"" + ShotFile + "\"")
            { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
            using (var p = Process.Start(start))
            {
                p.StandardOutput.ReadToEnd();
                p.WaitForExit(10000);
            }
            if (!File.Exists(ShotFile) || new FileInfo(ShotFile).Length < 100)
                throw new WindowChangedException("macOS gave no picture of Roblox (" + (Mac.Permissions(false) ?? "Roblox's window may have closed") + ")");
            Bitmap whole;
            using (var fs = new FileStream(ShotFile, FileMode.Open, FileAccess.Read)) whole = new Bitmap(fs);
            try
            {
                scale = bounds.W > 0 ? whole.Width / bounds.W : 1;
                if (scale < 0.5 || scale > 4) scale = 1;
                int cut = (int)Math.Round(top * scale);
                if (cut >= whole.Height - 50) cut = 0;
                int w = whole.Width, h = whole.Height - cut;
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                var src = whole.LockBits(new Rectangle(0, cut, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                var dst = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                var row = new byte[w * 4];
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(src.Scan0 + y * src.Stride, row, 0, row.Length);
                    for (int i = 3; i < row.Length; i += 4) row[i] = 255;
                    Marshal.Copy(row, 0, dst.Scan0 + y * dst.Stride, row.Length);
                }
                whole.UnlockBits(src);
                bmp.UnlockBits(dst);
                Width = w;
                Height = h;
                return new Frame(bmp, true);
            }
            finally { whole.Dispose(); }
        }

        Mac.CGPoint ToScreen(int x, int y)
        {
            x = Math.Max(0, Math.Min(Math.Max(1, Width) - 1, x));
            y = Math.Max(0, Math.Min(Math.Max(1, Height) - 1, y));
            return new Mac.CGPoint(bounds.X + (x + 0.5) / scale, bounds.Y + top + (y + 0.5) / scale);
        }

        internal static Native.POINT ToPicture(Mac.CGPoint at)
        {
            var w = current;
            if (w == null) return new Native.POINT { X = (int)at.X, Y = (int)at.Y };
            return new Native.POINT { X = (int)Math.Floor((at.X - w.bounds.X) * w.scale), Y = (int)Math.Floor((at.Y - w.bounds.Y - w.top) * w.scale) };
        }

        uint lastBotInput;
        static uint userSeen;

        public bool InSight() { return Handle != IntPtr.Zero && !Minimized; }

        public string CoverNow() { return null; }
        public static bool WhiteLately { get { return false; } }
        public static void NoteUser() { userSeen = Native.Now; }

        public bool UserActiveWithin(int ms)
        {
            if (userSeen != 0 && unchecked(Native.Now - userSeen) < (uint)ms) return true;
            uint last = Native.LastInputTick();
            bool ours = lastBotInput != 0 && unchecked((int)(last - lastBotInput)) <= 400;
            return !ours && unchecked(Native.Now - last) < (uint)ms;
        }

        public bool UserInputSinceBot() { return unchecked((int)(Native.LastInputTick() - lastBotInput)) > 250; }

        public bool IsForeground { get { return Handle != IntPtr.Zero && Native.GetForegroundWindow() == Handle; } }

        bool Activate()
        {
            try
            {
                string o = Native.Run("/usr/bin/osascript", "-e \"tell application id \\\"" + Bundle + "\\\" to activate\"");
                for (int i = 0; i < 10 && !IsForeground; i++) Thread.Sleep(100);
                if (IsForeground) return true;
                Native.Run("/usr/bin/open", "-b " + Bundle);
                for (int i = 0; i < 15 && !IsForeground; i++) Thread.Sleep(100);
            }
            catch (Exception) { }
            return IsForeground;
        }

        public bool BeginAct()
        {
            lastBotInput = Native.Now;
            if (Handle == IntPtr.Zero) return false;
            if (IsForeground) return true;
            bool ok = Activate();
            lastBotInput = Native.Now;
            if (ok) { Thread.Sleep(250); Refresh(); }
            return ok;
        }

        public bool Front()
        {
            if (Handle == IntPtr.Zero || Minimized) return false;
            if (IsForeground) return true;
            lastBotInput = Native.Now;
            bool ok = Activate();
            lastBotInput = Native.Now;
            return ok;
        }

        public void EndAct(bool giveFocusBack, bool park = true) { if (park) Park(); }
        public void GiveFocusBack(IntPtr w) { }
        public string FrontWindow() { return IsForeground ? "Roblox" : "another app"; }

        public const string PlaceId = "73897506680154";

        public static void StartGame()
        {
            using (Process.Start(new ProcessStartInfo("/usr/bin/open", "\"roblox://experiences/start?placeId=" + PlaceId + "\"") { UseShellExecute = false })) { }
        }

        public DateTime LastInput { get; private set; }

        public Point ParkAt = new Point(600, 170);

        Mac.CGPoint last;

        void Live()
        {
            if (Handle == IntPtr.Zero) throw new WindowChangedException("Roblox was closed");
            RemoteTap.Check();
        }

        void Still()
        {
            if (last.X == 0 && last.Y == 0) return;
            var c = Mac.Pointer();
            if (Math.Abs(c.X - last.X) > 3 || Math.Abs(c.Y - last.Y) > 3) throw new UserBusyException();
        }

        void Put(Mac.CGPoint p)
        {
            Mac.Move(p.X, p.Y);
            last = p;
            lastBotInput = Native.Now;
        }

        Mac.CGPoint MoveTo(int x, int y)
        {
            Live();
            if (UserInputSinceBot() && lastBotInput != 0) Still();
            var p = ToScreen(x, y);
            Put(new Mac.CGPoint(p.X - 3, p.Y - 3));
            Thread.Sleep(60);
            Put(p);
            Thread.Sleep(120);
            Still();
            return p;
        }

        public void Click(int x, int y)
        {
            var p = MoveTo(x, y);
            Mac.Down(p.X, p.Y);
            Thread.Sleep(50);
            Mac.Up(p.X, p.Y);
            lastBotInput = Native.Now;
            LastInput = DateTime.UtcNow;
            Thread.Sleep(60);
            Park();
        }

        public void SlowClick(int x, int y)
        {
            Live();
            var p = ToScreen(x, y);
            double step = Math.Max(3, 40 / scale) / 8;
            for (int i = 0; i <= 8; i++)
            {
                if (i > 0) Still();
                Put(new Mac.CGPoint(p.X + (8 - i) * step, p.Y));
                Thread.Sleep(25);
            }
            Thread.Sleep(150);
            Still();
            Mac.Down(p.X, p.Y);
            Thread.Sleep(120);
            Mac.Up(p.X, p.Y);
            lastBotInput = Native.Now;
            LastInput = DateTime.UtcNow;
            Thread.Sleep(60);
            Park();
        }

        static int Code(byte vk)
        {
            switch (vk)
            {
                case 0x08: return 51;
                case 0x0D: return 36;
                case 0x1B: return 53;
                case 0x20: return 49;
                case 0x09: return 48;
            }
            if (vk >= 0x70 && vk <= 0x7B) return new[] { 122, 120, 99, 118, 96, 97, 98, 100, 101, 109, 103, 111 }[vk - 0x70];
            const string letters = "ASDFHGZXCVxBQWERYT123465=97-80]OU[IPxLJ'K;\\,/NM.";
            int at = letters.IndexOf((char)vk);
            return at >= 0 && letters[at] != 'x' ? at : -1;
        }

        void Press(int code)
        {
            if (code < 0) return;
            Mac.KeyEvent((ushort)code, true);
            Thread.Sleep(30);
            Mac.KeyEvent((ushort)code, false);
            lastBotInput = Native.Now;
            LastInput = DateTime.UtcNow;
            Thread.Sleep(50);
        }

        public void TypeKeys(string keys)
        {
            Live();
            foreach (char ch in keys ?? "")
            {
                byte vk = ch == (char)8 ? (byte)0x08 : ch == (char)13 ? (byte)0x0D : ch == ' ' ? (byte)0x20
                        : char.IsLetterOrDigit(ch) && ch < 128 ? (byte)char.ToUpperInvariant(ch) : (byte)0;
                if (vk != 0) Press(Code(vk));
            }
        }

        public void PressKey(byte vk)
        {
            Live();
            Press(Code(vk));
            Thread.Sleep(250);
        }

        public void Hover(int x, int y) { MoveTo(x, y); }

        public void LeaveToPark()
        {
            Live();
            var from = Mac.Pointer();
            var to = ToScreen(ParkAt.X, ParkAt.Y);
            for (int i = 1; i <= 10; i++)
            {
                Put(new Mac.CGPoint(from.X + (to.X - from.X) * i / 10, from.Y + (to.Y - from.Y) * i / 10));
                Thread.Sleep(30);
            }
        }

        public void SweepFromTop() { LeaveToPark(); }

        public void Scroll(int x, int y, int notches)
        {
            MoveTo(x, y);
            for (int i = 0; i < Math.Abs(notches); i++)
            {
                Mac.Wheel(notches > 0 ? 1 : -1);
                lastBotInput = Native.Now;
                LastInput = DateTime.UtcNow;
                Thread.Sleep(12);
            }
            Thread.Sleep(350);
            Park();
        }

        public void Park()
        {
            if (Handle == IntPtr.Zero) return;
            var p = ToScreen(ParkAt.X, ParkAt.Y);
            Put(new Mac.CGPoint(p.X - 2, p.Y));
            Thread.Sleep(10);
            Put(p);
        }
    }
}
