#if !LINUX
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;

namespace IdleMafiaBot
{

    static class ReadOverlay
    {
        static Thread thread;
        static volatile int gen;
        static volatile string problem;
        static volatile bool lasting;
        static int provedAt = Environment.TickCount - 3600000;
        static volatile bool proved;

        static volatile KeyValuePair<IntPtr, IntPtr>[] windows = new KeyValuePair<IntPtr, IntPtr>[0];

        public static string Problem { get { return problem; } }

        public static bool Mine(IntPtr w)
        {
            if (w == IntPtr.Zero) return false;
            foreach (var kv in windows) if (kv.Key == w) return true;
            return false;
        }

        public static IntPtr Below(IntPtr at)
        {
            if (at == IntPtr.Zero) return at;
            foreach (var kv in windows) if (kv.Key == at) return kv.Value;
            return at;
        }

        public static void Follow(bool wanted)
        {
            if (!wanted)
            {
                ReadTrace.On = false;
                if (thread != null) { gen++; thread = null; ReadTrace.Clear(); ReadTrace.Noted.Set(); }
                if (!lasting) problem = null;
                return;
            }
            if (thread != null && thread.IsAlive) return;
            if (lasting) return;
            if (!Supported()) { problem = "Needs Windows 10 2004 or newer"; lasting = true; return; }

            if (!proved && unchecked(Environment.TickCount - provedAt) < 60000) return;
            int my = ++gen;
            thread = new Thread(() => Loop(my)) { IsBackground = true, Name = "read overlay" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        sealed class Over
        {
            public IntPtr Roblox, Hwnd, Dib, Dc, Bits;
            public Bitmap Picture;
            public int W, H, X, Y;
            public bool Shown;
            public int Drawn = -1;
        }

        static void Loop(int my)
        {
            Native.RealPixels();
            var all = new Dictionary<IntPtr, Over>();
            try
            {
                if (!Register()) { problem = "Windows refused it"; return; }
                if (!proved)
                {
                    provedAt = Environment.TickCount;
                    bool again;
                    string why = ProveHidden(out again);
                    if (why != null) { problem = why; lasting = !again; return; }
                    proved = true;
                }
                problem = null;
                int drawnAt = Environment.TickCount - 1000;
                while (my == gen)
                {
                    ReadTrace.On = true;
                    Pump();
                    var marks = ReadTrace.Recent();
                    var by = new Dictionary<IntPtr, List<ReadTrace.Mark>>();
                    foreach (var m in marks)
                    {
                        List<ReadTrace.Mark> l;
                        if (!by.TryGetValue(m.Window, out l)) by[m.Window] = l = new List<ReadTrace.Mark>();
                        l.Add(m);
                    }
                    foreach (var w in by.Keys) if (!all.ContainsKey(w) && Native.IsWindow(w)) all[w] = new Over { Roblox = w };
                    var gone = new List<IntPtr>();
                    foreach (var o in all.Values)
                    {
                        List<ReadTrace.Mark> l;
                        by.TryGetValue(o.Roblox, out l);
                        if (!Native.IsWindow(o.Roblox)) { gone.Add(o.Roblox); continue; }
                        try { Show(o, l, my); }
                        catch (Exception) { Hide(o); }
                    }
                    foreach (var g in gone) { Destroy(all[g]); all.Remove(g); }
                    Publish(all);

                    int took = unchecked(Environment.TickCount - drawnAt);
                    if (took < 80) Thread.Sleep(80 - took);
                    ReadTrace.Noted.WaitOne(marks.Count > 0 ? 80 : 250);
                    drawnAt = Environment.TickCount;
                }
            }
            catch (Exception) { }
            finally
            {
                foreach (var o in all.Values) Destroy(o);
                if (my == gen) { ReadTrace.On = false; windows = new KeyValuePair<IntPtr, IntPtr>[0]; }
            }
        }

        static void Publish(Dictionary<IntPtr, Over> all)
        {
            var list = new List<KeyValuePair<IntPtr, IntPtr>>();
            foreach (var o in all.Values) if (o.Hwnd != IntPtr.Zero) list.Add(new KeyValuePair<IntPtr, IntPtr>(o.Hwnd, Native.GetAncestor(o.Roblox, 2)));
            windows = list.ToArray();
        }

        static void Show(Over o, List<ReadTrace.Mark> marks, int my)
        {
            if (marks == null || marks.Count == 0 || Native.IsIconic(o.Roblox) || !Native.IsWindowVisible(o.Roblox)) { Hide(o); return; }
            Native.RECT r;
            var p = new Native.POINT();
            if (!Native.GetClientRect(o.Roblox, out r) || !Native.ClientToScreen(o.Roblox, ref p)) { Hide(o); return; }
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (w < 50 || h < 50) { Hide(o); return; }
            if (o.Hwnd == IntPtr.Zero && !Create(o, my)) { Hide(o); return; }
            bool resized = w != o.W || h != o.H;
            if (resized) { Surface(o, w, h); o.Drawn = -1; }

            int now = Environment.TickCount, step = 0;
            foreach (var m in marks) step += Fade(now - m.At);
            int sig = unchecked(ReadTrace.Version * 31 + step);
            bool moved = p.X != o.X || p.Y != o.Y;
            o.X = p.X; o.Y = p.Y;
            if (sig != o.Drawn || resized || moved)
            {
                Draw(o, marks, now);
                o.Drawn = sig;
                var size = new SIZE { cx = w, cy = h };
                var at = new Native.POINT { X = p.X, Y = p.Y };
                var src = new Native.POINT();
                var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                IntPtr screen = GetDC(IntPtr.Zero);
                try { UpdateLayeredWindow(o.Hwnd, screen, ref at, ref size, o.Dc, ref src, 0, ref blend, 2); }
                finally { ReleaseDC(IntPtr.Zero, screen); }
            }

            IntPtr root = Native.GetAncestor(o.Roblox, 2);
            IntPtr above = Native.GetWindow(root, 3);
            uint flags = 0x0010 | 0x0001 | 0x0002;
            if (above == o.Hwnd) flags |= 0x0004;
            if (!o.Shown) flags |= 0x0040;

            IntPtr after = above == IntPtr.Zero ? IntPtr.Zero : (Native.GetWindowLong(above, -20) & 0x8) != 0 ? new IntPtr(-2) : above;
            SetWindowPos(o.Hwnd, after, 0, 0, 0, 0, flags);
            o.Shown = true;
        }

        static int Fade(int age)
        {
            if (age < ReadTrace.Life / 2) return 0;
            return 1 + Math.Min(2, (age - ReadTrace.Life / 2) * 3 / (ReadTrace.Life - ReadTrace.Life / 2));
        }

        static Font labelFont;

        static Font LabelFont(int h)
        {
            float px = Math.Max(11f, h / 92f);
            var f = labelFont;
            if (f == null || Math.Abs(f.Size - px) > 0.5f) labelFont = f = new Font("Segoe UI", px, FontStyle.Bold, GraphicsUnit.Pixel);
            return f;
        }

        static void Draw(Over o, List<ReadTrace.Mark> marks, int now) { Paint(o.Picture, marks, now, true); }

        internal static void Paint(Bitmap pic, List<ReadTrace.Mark> marks, int now, bool clear)
        {
            using (var g = Graphics.FromImage(pic))
            {
                if (clear)
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.Clear(Color.Transparent);
                    g.CompositingMode = CompositingMode.SourceOver;
                }
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                var font = LabelFont(pic.Height);

                int labelsFrom = Math.Max(0, marks.Count - 45);
                for (int i = 0; i < marks.Count; i++)
                {
                    var m = marks[i];
                    int alpha = 255 - Fade(now - m.At) * 70;
                    Color line = m.Kind == ReadTrace.Kind.Result ? Color.FromArgb(alpha, 0xF2, 0xC4, 0x4E)
                               : m.Kind == ReadTrace.Kind.Press ? Color.FromArgb(alpha, 0xE0, 0x4A, 0x3C)
                               : Color.FromArgb(alpha * 3 / 4, 0x8F, 0xD3, 0xFF);
                    var b = m.Box;
                    if (m.Kind == ReadTrace.Kind.Press)
                    {
                        using (var pen = new Pen(line, 2.5f)) g.DrawEllipse(pen, b.X - 9, b.Y - 9, 18, 18);
                        using (var dot = new SolidBrush(line)) g.FillEllipse(dot, b.X - 3, b.Y - 3, 6, 6);
                        b = new Rectangle(b.X - 9, b.Y - 9, 18, 18);
                    }
                    else using (var pen = new Pen(line, m.Kind == ReadTrace.Kind.Result ? 2f : 1f)) g.DrawRectangle(pen, b.X - 1, b.Y - 1, b.Width + 2, b.Height + 2);
                    if (i < labelsFrom && m.Kind == ReadTrace.Kind.Text) continue;
                    Label(g, font, pic.Width, pic.Height, m.Text, b, line, alpha);
                }
            }
        }

        static void Label(Graphics g, Font font, int w, int h, string text, Rectangle b, Color line, int alpha)
        {
            var size = g.MeasureString(text, font);
            int lw = (int)Math.Ceiling(size.Width) + 6, lh = (int)Math.Ceiling(size.Height) + 1;
            int x = Math.Max(0, Math.Min(w - lw, b.X)), y = b.Y - lh - 2;
            if (y < 0) y = Math.Min(h - lh, b.Bottom + 2);
            using (var bg = new SolidBrush(Color.FromArgb(alpha * 200 / 255, 12, 12, 14))) g.FillRectangle(bg, x, y, lw, lh);
            using (var edge = new SolidBrush(line)) g.FillRectangle(edge, x, y, 2, lh);
            using (var fg = new SolidBrush(Color.FromArgb(alpha, 0xF4, 0xEE, 0xDC))) g.DrawString(text, font, fg, x + 4, y);
        }

        delegate IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
        static WndProc proc;
        static bool registered;
        const string ClassName = "IdleMafiaReadOverlay";

        static bool Register()
        {
            if (registered) return true;
            proc = DefWindowProc;
            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf(typeof(WNDCLASSEX)),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(proc),
                hInstance = GetModuleHandle(null),
                lpszClassName = ClassName,
            };
            registered = RegisterClassEx(ref wc) != 0 || Marshal.GetLastWin32Error() == 1410;
            return registered;
        }

        const uint ExStyle = 0x00080000 | 0x00000020 | 0x00000080 | 0x08000000;
        const uint Style = 0x80000000;

        static IntPtr NewWindow(int x, int y, int w, int h, bool topmost)
        {
            IntPtr hwnd = CreateWindowEx(ExStyle | (topmost ? 0x00000008u : 0), ClassName, "", Style, x, y, w, h, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            if (hwnd == IntPtr.Zero) return hwnd;

            uint got;
            if (!SetWindowDisplayAffinity(hwnd, 0x11) || !GetWindowDisplayAffinity(hwnd, out got) || got != 0x11)
            {
                DestroyWindow(hwnd);
                return IntPtr.Zero;
            }
            return hwnd;
        }

        static bool Create(Over o, int my)
        {
            o.Hwnd = NewWindow(0, 0, 1, 1, false);
            if (o.Hwnd != IntPtr.Zero) return true;
            problem = "Off, Windows would show it in pictures";
            lasting = true;
            if (my == gen) gen++;
            return false;
        }

        static void Surface(Over o, int w, int h)
        {
            FreeSurface(o);
            var bi = new BITMAPINFOHEADER { biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER)), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            IntPtr screen = GetDC(IntPtr.Zero);
            try
            {
                o.Dc = CreateCompatibleDC(screen);
                o.Dib = CreateDIBSection(screen, ref bi, 0, out o.Bits, IntPtr.Zero, 0);
            }
            finally { ReleaseDC(IntPtr.Zero, screen); }
            SelectObject(o.Dc, o.Dib);

            o.Picture = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, o.Bits);
            o.W = w; o.H = h;
        }

        static void FreeSurface(Over o)
        {
            if (o.Picture != null) { o.Picture.Dispose(); o.Picture = null; }
            if (o.Dc != IntPtr.Zero) { DeleteDC(o.Dc); o.Dc = IntPtr.Zero; }
            if (o.Dib != IntPtr.Zero) { DeleteObject(o.Dib); o.Dib = IntPtr.Zero; }
            o.W = o.H = 0;
        }

        static void Hide(Over o)
        {
            if (o.Hwnd != IntPtr.Zero && o.Shown) Native.ShowWindow(o.Hwnd, 0);
            o.Shown = false;
        }

        static void Destroy(Over o)
        {
            if (o.Hwnd != IntPtr.Zero) { DestroyWindow(o.Hwnd); o.Hwnd = IntPtr.Zero; }
            FreeSurface(o);
        }

        static void Pump()
        {
            MSG m;
            while (PeekMessage(out m, IntPtr.Zero, 0, 0, 1)) { TranslateMessage(ref m); DispatchMessage(ref m); }
        }

        internal static bool Supported()
        {
            try
            {
                var v = new OSVERSIONINFOEX { dwOSVersionInfoSize = (uint)Marshal.SizeOf(typeof(OSVERSIONINFOEX)) };
                return RtlGetVersion(ref v) == 0 && (v.dwMajorVersion > 10 || (v.dwMajorVersion == 10 && v.dwBuildNumber >= 19041));
            }
            catch (Exception) { return false; }
        }

        internal static string ProveHidden(out bool again)
        {
            const int n = 10;
            again = false;
            if (!Register()) return "Windows refused it";
            IntPtr hwnd = NewWindow(0, 0, n, n, true);
            if (hwnd == IntPtr.Zero) return "Off, Windows refused it";
            var probe = new Over { Hwnd = hwnd };
            try
            {
                Surface(probe, n, n);
                using (var g = Graphics.FromImage(probe.Picture)) g.Clear(Color.FromArgb(255, 0xFF, 0x13, 0xF7));
                var size = new SIZE { cx = n, cy = n };
                var at = new Native.POINT();
                var src = new Native.POINT();
                var blend = new BLENDFUNCTION { SourceConstantAlpha = 255, AlphaFormat = 1 };
                IntPtr screen = GetDC(IntPtr.Zero);
                try { UpdateLayeredWindow(hwnd, screen, ref at, ref size, probe.Dc, ref src, 0, ref blend, 2); }
                finally { ReleaseDC(IntPtr.Zero, screen); }
                SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0010 | 0x0001 | 0x0002 | 0x0040);
                Pump();
                try { DwmFlush(); DwmFlush(); } catch (Exception) { }
                Thread.Sleep(60);
                int pink = 0;
                using (var copy = new Bitmap(n, n, PixelFormat.Format32bppArgb))
                {
                    using (var g = Graphics.FromImage(copy)) g.CopyFromScreen(0, 0, 0, 0, new Size(n, n));
                    for (int y = 0; y < n; y++)
                        for (int x = 0; x < n; x++)
                        {
                            var c = copy.GetPixel(x, y);
                            if (Math.Abs(c.R - 0xFF) < 8 && Math.Abs(c.G - 0x13) < 8 && Math.Abs(c.B - 0xF7) < 8) pink++;
                        }
                }
                if (pink > n * n / 4) return "Off, Windows would show it in pictures";
                return null;
            }
            catch (Exception) { again = true; return "Starting in a minute"; }
            finally { Destroy(probe); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WNDCLASSEX
        {
            public uint cbSize, style;
            public IntPtr lpfnWndProc;
            public int cbClsExtra, cbWndExtra;
            public IntPtr hInstance, hIcon, hCursor, hbrBackground;
            public string lpszMenuName, lpszClassName;
            public IntPtr hIconSm;
        }
        [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public Native.POINT pt; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth, biHeight;
            public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage;
            public int biXPelsPerMeter, biYPelsPerMeter;
            public uint biClrUsed, biClrImportant;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OSVERSIONINFOEX
        {
            public uint dwOSVersionInfoSize, dwMajorVersion, dwMinorVersion, dwBuildNumber, dwPlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szCSDVersion;
            public ushort wServicePackMajor, wServicePackMinor, wSuiteMask;
            public byte wProductType, wReserved;
        }

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool PeekMessage(out MSG m, IntPtr h, uint min, uint max, uint remove);
        [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
        [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
        [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref Native.POINT at, ref SIZE size, IntPtr src, ref Native.POINT from, int key, ref BLENDFUNCTION blend, uint flags);
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
        [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr h, out uint affinity);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("ntdll.dll")] static extern int RtlGetVersion(ref OSVERSIONINFOEX v);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
    }
}
#endif
