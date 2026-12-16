using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace IdleMafiaBot
{

    sealed class PlayHours
    {

        public static readonly string[] Times = Enumerable.Range(0, 48).Select(i => (i / 2).ToString("00", CultureInfo.InvariantCulture) + (i % 2 == 0 ? ":00" : ":30")).ToArray();

        const string OwnName = "Own settings";

        public static int Minutes(string t)
        {
            var p = (t ?? "").Trim().Split(':');
            int h, m;
            if (p.Length != 2 || p[1].Length != 2 || !int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out h)
                || !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out m) || h > 23 || m > 59) return -1;
            return h * 60 + m;
        }

        public static string Show(string t)
        {
            int m = Minutes(t);
            return m < 0 ? (t ?? "") : (m / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (m % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        public static bool Inside(int from, int to, int now)
        {
            if (from == to) return true;
            return from < to ? now >= from && now < to : now >= from || now < to;
        }

        public static bool Inside(Settings s, DateTime local)
        {
            return Inside(Minutes(s.PlayFrom), Minutes(s.PlayTo), local.Hour * 60 + local.Minute);
        }

        public static bool On(Settings s) { return s.PlayHours && License.Pro && Minutes(s.PlayFrom) >= 0 && Minutes(s.PlayTo) >= 0; }

        public static Preset Other(Settings s, IEnumerable<Preset> presets)
        {
            string name = (s.PlayOther ?? "").Trim();
            if (name.Length == 0 || presets == null) return null;
            return presets.FirstOrDefault(p => Preset.SameName(p.Name, name));
        }

        public sealed class Step
        {
            public bool Start, Stop, Changed;
            public string Log;
        }

        bool? lastInside;
        string lastKey;
        bool looked;

        public Step Tick(Settings s, DateTime local, bool running, IList<Preset> presets, bool keepPlaying = false)
        {
            var st = new Step();
            bool first = !looked;
            looked = true;
            if (!On(s))
            {
                lastInside = null;
                lastKey = null;
                if ((s.PlayOwn ?? "").Length > 0 && Restore(s)) { st.Changed = true; st.Log = "Play hours: off - your own settings are back"; }
                return st;
            }
            string key = Show(s.PlayFrom) + "|" + Show(s.PlayTo) + "|" + (s.PlayOther ?? "").Trim().ToLowerInvariant();
            bool inside = Inside(s, local);
            bool changed = lastKey != null && key != lastKey;
            if (lastInside == inside && !changed) return st;
            bool boundary = lastInside != null && lastInside != inside;
            lastInside = inside;
            lastKey = key;
            var other = Other(s, presets);
            string hours = Show(s.PlayFrom) + " to " + Show(s.PlayTo);
            if (inside)
            {
                if ((s.PlayOwn ?? "").Length > 0 && Restore(s)) st.Changed = true;
                if (!running) st.Start = true;
                st.Log = st.Start || st.Changed ? "Play hours: " + (boundary ? "it's " + Show(s.PlayFrom) + ", " : "") + "inside " + hours + " - "
                    + (st.Changed ? "your own settings" + (st.Start ? ", playing" : " again") : "playing") : null;
            }
            else if (other != null)
            {
                bool own = (s.PlayOwn ?? "").Length == 0;

                if (own) s.PlayOwn = Preset.From((s.PresetInUse ?? "").Trim().Length > 0 ? s.PresetInUse : OwnName, s).Code();
                if (own || !first)
                {
                    other.ApplyTo(s);
                    s.PresetInUse = other.Name;
                    st.Changed = true;
                }
                if (!running) st.Start = true;
                st.Log = "Play hours: " + (boundary ? "it's " + Show(s.PlayTo) + ", " : "") + "outside " + hours + " - playing preset " + other.Name;
            }
            else
            {

                if ((s.PlayOwn ?? "").Length > 0 && Restore(s)) st.Changed = true;
                if (running && !(first && keepPlaying)) st.Stop = true;
                if (st.Stop || boundary || first) st.Log = "Play hours: " + (boundary ? "it's " + Show(s.PlayTo) + ", " : "") + "outside " + hours + " - "
                    + (st.Stop ? "stopping" : "stays stopped") + " until " + Show(s.PlayFrom)
                    + ((s.PlayOther ?? "").Trim().Length > 0 ? " (no preset called " + s.PlayOther.Trim() + " any more)" : "");
            }
            return st;
        }

        static bool Restore(Settings s)
        {
            string why;
            var p = Preset.Parse(s.PlayOwn, out why);
            s.PlayOwn = "";
            if (p == null) return true;
            p.ApplyTo(s);
            s.PresetInUse = p.Name == OwnName ? "" : p.Name;
            return true;
        }

        public static bool HoldsStart(Settings s, DateTime local, IEnumerable<Preset> presets)
        {
            return On(s) && !Inside(s, local) && Other(s, presets) == null;
        }

        public static string Line(Settings s, DateTime local, bool running, IEnumerable<Preset> presets)
        {
            if (!On(s)) return "";
            string from = Show(s.PlayFrom), to = Show(s.PlayTo);
            if (Minutes(from) == Minutes(to)) return "Plays all day";
            var other = Other(s, presets);
            bool inside = Inside(s, local);
            if (other == null)
                return running ? "Plays until " + to : "Plays again at " + from;
            if (inside)
                return running ? "Plays until " + to + ", then " + other.Name : "Plays " + other.Name + " from " + to;
            return running ? "Plays " + other.Name + " until " + from : "Plays again at " + from;
        }
    }
}
