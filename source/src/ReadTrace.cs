using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace IdleMafiaBot
{

    public static class ReadTrace
    {

        public static volatile bool On;

        public enum Kind { Text = 0, Result = 1, Press = 2 }

        public sealed class Mark
        {
            public IntPtr Window;
            public Rectangle Box;
            public string Text;
            public Kind Kind;
            public int At;
            public int FrameW, FrameH;
        }

        public const int Life = 1500;

        const int Most = 220;

        static readonly List<Mark> marks = new List<Mark>();
        static readonly object gate = new object();
        static int version;

        public static int Version { get { return Thread.VolatileRead(ref version); } }

        public static readonly AutoResetEvent Noted = new AutoResetEvent(false);

        public static void Text(Frame f, Rectangle box, string text)
        {
            if (!On || f == null || f.Source == IntPtr.Zero || string.IsNullOrWhiteSpace(text)) return;
            Add(f.Source, box, text, Kind.Text, f.Width, f.Height);
        }

        public static void Result(Frame f, Rectangle box, string what)
        {
            if (!On || f == null || f.Source == IntPtr.Zero || string.IsNullOrWhiteSpace(what) || box.Width <= 0 || box.Height <= 0) return;
            Add(f.Source, box, what, Kind.Result, f.Width, f.Height);
        }

        [ThreadStatic] static string pressing;
        [ThreadStatic] static int pressingAt;

        public static void Pressing(string text)
        {
            if (!On) return;
            pressing = text;
            pressingAt = Environment.TickCount;
        }

        public static void Press(IntPtr window, int x, int y, int w, int h, string what = null)
        {
            if (!On || window == IntPtr.Zero) return;
            string label = what;
            if (label == null && pressing != null && unchecked(Environment.TickCount - pressingAt) < 3000) label = "press " + Tidy(pressing);
            pressing = null;
            Add(window, new Rectangle(x, y, 0, 0), label ?? "press", Kind.Press, w, h);
        }

        static void Add(IntPtr window, Rectangle box, string text, Kind kind, int fw, int fh)
        {
            var m = new Mark { Window = window, Box = box, Text = Tidy(text), Kind = kind, At = Environment.TickCount, FrameW = fw, FrameH = fh };
            lock (gate)
            {

                for (int i = marks.Count - 1, seen = 0; i >= 0 && seen < 60; i--, seen++)
                {
                    var o = marks[i];
                    if (o.Window != window || (o.Kind == Kind.Press) != (kind == Kind.Press) || !Same(o.Box, box)) continue;
                    if (o.Kind == Kind.Result && kind == Kind.Text && unchecked(m.At - o.At) < Life) { o.At = m.At; m = null; }
                    else marks.RemoveAt(i);
                    break;
                }
                if (m != null)
                {
                    marks.Add(m);
                    if (marks.Count > Most) marks.RemoveRange(0, marks.Count - Most);
                }
                version++;
            }
            Noted.Set();
        }

        static bool Same(Rectangle a, Rectangle b)
        {
            int t = Math.Max(3, Math.Min(a.Height, b.Height) / 3);
            return Math.Abs(a.X - b.X) <= t && Math.Abs(a.Y - b.Y) <= t && Math.Abs(a.Right - b.Right) <= t && Math.Abs(a.Bottom - b.Bottom) <= t;
        }

        static string Tidy(string t)
        {
            t = (t ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
            return t.Length > 44 ? t.Substring(0, 43) + "…" : t;
        }

        public static List<Mark> Recent()
        {
            int now = Environment.TickCount;
            lock (gate)
            {
                int old = 0;
                while (old < marks.Count && unchecked(now - marks[old].At) >= Life) old++;
                if (old > 0) marks.RemoveRange(0, old);

                var list = new List<Mark>(marks.Count);
                foreach (var m in marks) if (unchecked(now - m.At) < Life) list.Add(m);
                return list;
            }
        }

        public static void Clear()
        {
            lock (gate) { marks.Clear(); version++; }
        }

        public static string Json(bool on)
        {
            var sb = new StringBuilder("{\"on\":").Append(on ? "true" : "false");
            if (!on) return sb.Append(",\"m\":[]}").ToString();
            var list = Recent();
            int w = 0, h = 0, now = Environment.TickCount;
            foreach (var m in list) if (m.FrameW > 0) { w = m.FrameW; h = m.FrameH; }
            sb.Append(",\"w\":").Append(w).Append(",\"h\":").Append(h).Append(",\"m\":[");
            bool first = true;
            foreach (var m in list)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append('[').Append(m.Box.X).Append(',').Append(m.Box.Y).Append(',').Append(m.Box.Width).Append(',').Append(m.Box.Height)
                  .Append(',').Append((int)m.Kind).Append(',').Append(Math.Max(0, unchecked(now - m.At))).Append(',').Append(Q(m.Text)).Append(']');
            }
            return sb.Append("]}").ToString();
        }

        static string Q(string t)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in t ?? "")
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 32 || c == '<' || c == '>' || c == '&' || c > 126) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }

        static Timer writer;
        static string writeTo;
        static int written = -1;
        static bool wroteEmpty;

        public static void Follow(bool on, string file)
        {
            lock (gate)
            {
                if (on == On && (on ? writer != null : wroteEmpty)) return;
                On = on;
                writeTo = file;
                if (on && writer == null) { written = -1; writer = new Timer(_ => WriteNow(), null, 0, 330); }
                if (!on)
                {
                    if (writer != null) { writer.Dispose(); writer = null; }
                    marks.Clear();
                    version++;
                }
            }
            if (!on) { Write(file, Json(false)); wroteEmpty = true; }
            else wroteEmpty = false;
        }

        static int emptyWrites;

        static void WriteNow()
        {
            string file = writeTo;
            if (file == null || !On) return;
            int v = Version;
            bool any;
            lock (gate) any = marks.Count > 0;

            if (v == written && !any) { if (emptyWrites++ > 0) return; }
            else emptyWrites = 0;
            written = v;
            Write(file, Json(true));
        }

        static void Write(string file, string json)
        {
            try
            {
                string tmp = file + ".tmp";
                File.WriteAllText(tmp, json);
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
            }
            catch (Exception) { }
        }
    }
}
