using System;
using System.Collections.Generic;
using System.Linq;

namespace IdleMafiaBot
{

    sealed class Instance
    {
        public IntPtr Handle;
        public string Name;
        public Header Head;
        public DateTime LookedAt;
        public bool Minimized;
        public bool Small;

        public string Label { get { return Name ?? (Minimized ? "Roblox (minimized)" : Small ? "Roblox (window too small)" : "Roblox (reading...)"); } }

        internal static bool TooSmall(int w, int h) { return w < 760 || h < 540; }
    }

    static class Instances
    {

        public static List<Instance> Read(List<Instance> known, Settings s, string dir)
        {
            var list = new List<Instance>();
            var now = DateTime.UtcNow;
            foreach (var h in RobloxWindow.All())
            {
                var had = known == null ? null : known.FirstOrDefault(i => i.Handle == h);
                if (had != null && (had.Name != null || now - had.LookedAt < TimeSpan.FromSeconds(30))) { list.Add(had); continue; }
                bool minimized, small;
                var head = HeaderIn(h, s, out minimized, out small);
                string name = NameOf(head, dir);

                if (name != null && !System.IO.Directory.Exists(Accounts.Folder(dir, name)))
                {
                    bool m2, s2;
                    System.Threading.Thread.Sleep(300);
                    if (NameOf(HeaderIn(h, s, out m2, out s2), dir) != name) name = null;

                    else if (!NameConfirmed(h, name, dir)) name = null;
                }
                list.Add(new Instance { Handle = h, Head = head, Minimized = minimized, Small = name == null && small, Name = name, LookedAt = now });
            }
            return list;
        }

        internal static string NameOf(Header head, string dir)
        {
            return head == null || !Accounts.Plausible(head.Name) ? null : Accounts.Known(dir, Accounts.Tidy(head.Name.Trim()));
        }

        internal static Instance Pick(List<Instance> open, string account, bool pickedClosed)
        {
            var named = open.Where(i => i.Name != null).ToList();
            return named.FirstOrDefault(i => Accounts.Same(i.Name, account)) ?? (pickedClosed ? named.FirstOrDefault() : null);
        }

        public static bool SameWindows(List<Instance> a, List<Instance> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (a[i].Handle != b[i].Handle || a[i].Name != b[i].Name || a[i].Minimized != b[i].Minimized || a[i].Small != b[i].Small) return false;
            return true;
        }

        internal static bool NameConfirmed(IntPtr h, string name, string dir)
        {
            try
            {
                var g = new Game(msg => { }, () => false);
                g.Win.Pinned = h;
                if (!g.Win.Find() || g.Win.Minimized) return false;
                string again;
                using (var f = g.Win.Capture()) again = g.NameAgain(f);
                return again != null && Accounts.Alike(Accounts.Known(dir, Accounts.Tidy(again.Trim())), name);
            }
            catch (Exception) { return false; }
        }

        internal static Header HeaderIn(IntPtr h, Settings s)
        {
            bool minimized, small;
            return HeaderIn(h, s, out minimized, out small);
        }

        internal static Header HeaderIn(IntPtr h, Settings s, out bool minimized, out bool small)
        {
            minimized = small = false;
            try
            {
                var g = new Game(msg => { }, () => false);
                g.Win.Pinned = h;
                if (!g.Win.Find()) return null;
                if (g.Win.Minimized) { minimized = true; return null; }
                using (var f = g.Win.Capture())
                {
                    small = Instance.TooSmall(f.Width, f.Height);
                    var v = g.ViewOf(f);
                    if (v.Problem != null) return null;
                    g.SeedMax(s.BarMax);
                    return g.ReadHeader(f, v);
                }
            }
            catch (Exception) { return null; }
        }
    }
}
