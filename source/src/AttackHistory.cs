using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;

namespace IdleMafiaBot
{

    sealed partial class Game
    {

        public sealed class AttackEntry
        {
            public string Name = "";
            public bool Won, Lost;
            public int WaitSeconds = -1;
            public OcrLine Again;
            public bool Limit;
            public int Top, Bottom;
            public override string ToString()
            {
                return Name + (Won ? " won" : Lost ? " lost" : " ?") + (WaitSeconds >= 0 ? " wait " + WaitSeconds + "s" : "") + (Again != null ? " AGAIN" : "") + (Limit ? " LIMIT" : "");
            }
        }

        static readonly Regex AttackedRx = new Regex(@"^\W{0,3}You\s*attac\s?ked\s*(.*)$", RegexOptions.IgnoreCase);
        static readonly Regex AttackedYouRx = new Regex(@"attac\s?ked\s*you\s*$", RegexOptions.IgnoreCase);
        static readonly Regex HistoryWaitRx = new Regex(@"WA\s?[I1l]T\s*\(?\s*([0-9OoIlS]{1,3})\s*s", RegexOptions.IgnoreCase);

        public List<AttackEntry> ReadAttackHistory(Frame f)
        {
            var p = PageArea(f);
            int left = p.Left + (int)(p.Width * 0.6);
            var area = new Rectangle(left, p.Top, p.Right - left, p.Height);

            if (historyBehindButton)
            {
                Point close;
                var win = HistoryWindow(f, out close);
                if (win != null) area = win.Value;
            }
            var entries = new List<AttackEntry>();

            var lines = Ocr.Read(f, area, Math.Min(5, PageScale(f) + 1), Prep.None);
            var heads = lines.Where(l => AttackedRx.IsMatch(l.Text) || AttackedYouRx.IsMatch(l.Text)).OrderBy(l => l.Box.Y).ToList();
            for (int i = 0; i < heads.Count; i++)
            {
                var head = heads[i];
                if (!AttackedRx.IsMatch(head.Text)) continue;
                int h = Math.Max(8, head.Box.Height);
                var e = new AttackEntry { Top = head.Box.Y - h, Bottom = i + 1 < heads.Count ? heads[i + 1].Box.Y - h / 2 : head.Box.Bottom + 6 * h };
                e.Name = AttackedRx.Match(head.Text).Groups[1].Value.Trim();
                if (e.Name.Length == 0)
                {

                    var name = lines.Where(l => l != head && l.Box.X > head.Box.Right && l.Box.X - head.Box.Right < 3 * h && Math.Abs(l.CenterY - head.CenterY) <= h / 2)
                                    .OrderBy(l => l.Box.X).FirstOrDefault();
                    if (name != null) e.Name = name.Text.Trim();
                }
                foreach (var l in lines.Where(l => l != head && l.CenterY > head.Box.Y && l.CenterY < e.Bottom))
                {
                    string k = Parse.Key(l.Text);
                    if (k.Contains("WONTHEATTACK") || k.StartsWith("YOUWON")) e.Won = true;
                    else if (k.Contains("FOUGHTYOUOFF")) e.Lost = true;
                    var w = HistoryWaitRx.Match(l.Text);
                    int s;
                    if (w.Success && int.TryParse(Parse.Digits(w.Groups[1].Value), out s)) e.WaitSeconds = s;
                    if (AgainButton(l.Text)) e.Again = l;
                    if (DailyLimit(l.Text)) e.Limit = true;
                }
                entries.Add(e);
            }

            Func<Rectangle, string> nameAt = r =>
            {

                foreach (int sc in new[] { Math.Min(5, PageScale(f) + 2), 5 }.Distinct())
                    foreach (int grow in new[] { 0, -2, 2 })
                    {
                        var s = Rectangle.Intersect(Rectangle.FromLTRB(r.Left, r.Top - grow, r.Right, r.Bottom + grow), area);
                        if (s.Width < 4 || s.Height < 4) continue;
                        string t = string.Join(" ", Ocr.Read(f, s, sc, Prep.Contrast).Select(l => l.Text)).Trim();
                        if (Parse.Key(t).Length >= 3) return t;
                    }
                return "";
            };
            if (heads.Count == 0) entries = ReadCompactHistory(lines, nameAt);

            if (entries.Count == 0 && heads.Count == 0 && lines.Any(l => Parse.Key(l.Text).Contains("ATTACKHISTORY") || Parse.Key(l.Text) == "ATTACKBACK"))
                foreach (var t in new[] { Tuple.Create(Math.Min(5, PageScale(f) + 1), Prep.Contrast), Tuple.Create(PageScale(f), Prep.None) })
                {
                    entries = ReadCompactHistory(Ocr.Read(f, area, t.Item1, t.Item2), nameAt);
                    if (entries.Count > 0) break;
                }

            if (heads.Count == 0 && entries.Count > 0)
            {
                int firstTop = entries[0].Top;
                bool above = lines.Any(l => l.Box.Bottom < firstTop && (AgainButton(l.Text) || HistoryWaitRx.IsMatch(l.Text) || DailyLimit(l.Text)));
                if (above)
                {
                    var more = ReadCompactHistory(Ocr.Read(f, area, Math.Min(5, PageScale(f) + 1), Prep.Contrast), nameAt)
                        .Where(x => x.Top < firstTop - (entries[0].Bottom - entries[0].Top) / 2).ToList();
                    if (more.Count > 0) entries = more.Concat(entries).ToList();
                }
            }
            return entries;
        }

        static readonly Regex CompactResultRx = new Regex(@"^\W{0,3}([^\sA-Za-z0-9]*([A-Za-z0-9][^\sA-Za-z0-9]*){0,2}\s+){0,2}\W{0,2}(V[I1l]C\S{0,2}?[O0]RY\b|DEFEAT\b|V\S{1,4}?(\.{2,}|…)|DEF\S{0,2}?(\.{2,}|…))", RegexOptions.IgnoreCase);

        static bool AgainButton(string text)
        {
            return Regex.IsMatch(Parse.Key(text), "^ATTACK(A[GC6]A[A-Z0-9]?N)?$");
        }
        static readonly Regex AgoRx = new Regex(@"(\bago|\bnow)\s*$", RegexOptions.IgnoreCase);

        static List<AttackEntry> ReadCompactHistory(List<OcrLine> lines, Func<Rectangle, string> nameAt = null)
        {
            var entries = new List<AttackEntry>();
            var used = new HashSet<OcrLine>();
            var results = lines.Where(l => CompactResultRx.IsMatch(l.Text)).OrderBy(l => l.Box.Y).ToList();
            foreach (var r in results)
            {
                int h = Math.Max(8, r.Box.Height);

                var row = lines.Where(l => l != r && l.Box.X > r.Box.X + 8 * h && Math.Abs(l.CenterY - r.CenterY) <= h).ToList();
                foreach (var l in row) if (HistoryButton(l.Text)) used.Add(l);
                bool back = row.Any(l => Parse.Key(l.Text) == "ATTACKBACK");
                var again = row.FirstOrDefault(l => AgainButton(l.Text));
                int wait = -1;
                foreach (var l in row)
                {
                    var w = HistoryWaitRx.Match(l.Text);
                    int s;
                    if (w.Success && int.TryParse(Parse.Digits(w.Groups[1].Value.Replace(" ", "")), out s)) wait = s;
                }
                bool limit = row.Any(l => DailyLimit(l.Text));
                if (back || (again == null && wait < 0 && !limit)) continue;

                var nameRow = lines.Where(l => l != r && !AgoRx.IsMatch(l.Text) && Math.Abs(l.Box.X - r.Box.X) <= 2 * h
                                               && l.CenterY < r.Box.Y && r.Box.Y - l.CenterY <= 2 * h).ToList();
                var lowest = nameRow.OrderByDescending(l => l.Box.Y).FirstOrDefault();
                var name = lowest == null ? null : nameRow.Where(l => Math.Abs(l.CenterY - lowest.CenterY) <= h / 2)
                                                       .OrderBy(l => l.Text.Count(char.IsLetterOrDigit) >= 2 ? 0 : 1).ThenBy(l => l.Box.X).First();

                if (name != null && nameAt != null)
                {
                    string t = name.Text.Trim();
                    int sp = t.IndexOf(' ');
                    if (sp > 0 && t.Substring(0, sp).Count(char.IsLetterOrDigit) < 2 && Parse.Key(t.Substring(sp)).Length >= 3)
                    {
                        int famX = name.Box.X + name.Box.Width * (sp + 1) / t.Length;
                        string text = famX - h > r.Box.X ? nameAt(Rectangle.FromLTRB(r.Box.X - h / 2, name.CenterY - h * 7 / 10, famX - h, name.CenterY + h * 7 / 10)) : "";
                        if (Parse.Key(text).Length >= 3)
                            name = new OcrLine { Text = text, Box = Rectangle.FromLTRB(r.Box.X, name.Box.Y, famX - h, name.Box.Bottom) };
                    }
                }
                if (name == null && nameAt != null)
                {

                    var fam = lines.Where(l => l != r && !AgoRx.IsMatch(l.Text) && l.Box.X > r.Box.X + 2 * h && l.Box.X < r.Box.X + 20 * h
                                               && l.CenterY < r.Box.Y && r.Box.Y - l.CenterY <= 2 * h)
                                   .OrderBy(l => l.Box.X).FirstOrDefault();
                    if (fam != null)
                    {
                        string text = nameAt(Rectangle.FromLTRB(r.Box.X - h / 2, fam.CenterY - h * 7 / 10, fam.Box.X - h, fam.CenterY + h * 7 / 10));
                        if (Parse.Key(text).Length >= 3)
                            name = new OcrLine { Text = text, Box = Rectangle.FromLTRB(r.Box.X, fam.Box.Y, fam.Box.X - h, fam.Box.Bottom) };
                    }
                }
                if (name == null) continue;
                var e = new AttackEntry { Name = name.Text.Trim(),Again = again, WaitSeconds = wait, Limit = limit, Top = name.Box.Y - h / 2, Bottom = r.Box.Bottom + h };
                string k = Parse.Key(CompactResultRx.Match(r.Text).Groups[3].Value).Replace('0', 'O');
                e.Won = k.StartsWith("V");
                e.Lost = k.StartsWith("DEF");
                entries.Add(e);
            }

            if (entries.Count > 0 || lines.Any(l => Parse.Key(l.Text).Contains("ATTACKHISTORY")))
            {
                bool added = false;
                foreach (var b in lines.Where(l => !used.Contains(l) && HistoryButton(l.Text)).OrderBy(l => l.Box.Y).ToList())
                {
                    int hb = Math.Max(8, b.Box.Height);
                    var above = lines.Where(l => l != b && l.Box.Right < b.Box.X && l.CenterY < b.Box.Y && b.CenterY - l.CenterY <= 7 * hb / 2
                                                 && !AgoRx.IsMatch(l.Text) && !CompactResultRx.IsMatch(l.Text) && !l.Text.Contains("$")
                                                 && !Regex.IsMatch(l.Text.TrimStart(), @"^\W?[+-]") && Parse.Key(l.Text).Length >= 3
                                                 && !Parse.Key(l.Text).Contains("ATTACKHISTORY") && !HistoryButton(l.Text)).ToList();

                    var nearest = above.OrderByDescending(l => l.CenterY).FirstOrDefault();
                    var name = nearest == null ? null : above.Where(l => Math.Abs(l.CenterY - nearest.CenterY) <= hb).OrderBy(l => l.Box.X).First();
                    if (name == null || entries.Any(x => name.CenterY > x.Top && name.CenterY < x.Bottom)) continue;
                    var e = new AttackEntry { Name = name.Text.Trim(), Top = name.Box.Y - hb / 2, Bottom = b.Box.Bottom + hb };
                    if (AgainButton(b.Text)) e.Again = b;
                    if (DailyLimit(b.Text)) e.Limit = true;
                    var w = HistoryWaitRx.Match(b.Text);
                    int s;
                    if (w.Success && int.TryParse(Parse.Digits(w.Groups[1].Value.Replace(" ", "")), out s)) e.WaitSeconds = s;

                    if (nameAt != null)
                    {
                        string t = nameAt(Rectangle.FromLTRB(name.Box.X - hb / 2, b.CenterY - hb, b.Box.X - hb, b.CenterY + hb));
                        var m = CompactResultRx.Match(t);
                        if (m.Success)
                        {
                            string k = Parse.Key(m.Groups[3].Value).Replace('0', 'O');
                            e.Won = k.StartsWith("V");
                            e.Lost = k.StartsWith("DEF");
                        }
                    }
                    entries.Add(e);
                    added = true;
                }
                if (added) entries = entries.OrderBy(x => x.Top).ToList();
            }
            return entries;
        }

        static bool HistoryButton(string text) { return AgainButton(text) || HistoryWaitRx.IsMatch(text) || DailyLimit(text); }

        public static bool SamePlayer(string a, string b)
        {
            string ka = Parse.Key(a), kb = Parse.Key(b);
            if (ka.Length < 3 || kb.Length < 3) return false;
            if (ka == kb) return true;

            string fa = Parse.Key(FirstWord(a)), fb = Parse.Key(FirstWord(b));
            if (fa.Length >= 4 && fa == fb) return true;
            if (Math.Min(ka.Length, kb.Length) >= 5 && (ka.StartsWith(kb) || kb.StartsWith(ka))) return true;
            int n = Math.Min(ka.Length, kb.Length);
            return n >= 6 && View.Distance(ka, kb) <= (n >= 10 ? 2 : 1);
        }

        public static bool CloseName(string a, string b)
        {
            if (SamePlayer(a, b)) return true;

            Func<string, string> noBadge = s => Regex.Replace((s ?? "").Trim(), @"\s+[O0o]$", "");
            string ka = Parse.Key(noBadge(a)), kb = Parse.Key(noBadge(b));

            string la = Regex.Replace(ka, "[^A-Z0-9]", ""), lb = Regex.Replace(kb, "[^A-Z0-9]", "");
            if (la.Length >= 4 && lb.Length >= 4 && View.Distance(la, lb) <= 1) return true;

            string wa = Regex.Replace(Parse.Key(FirstWord(noBadge(a))), "[^A-Z0-9]", ""), wb = Regex.Replace(Parse.Key(FirstWord(noBadge(b))), "[^A-Z0-9]", "");
            if (Math.Min(wa.Length, wb.Length) >= 5 && (wa.Contains(wb) || wb.Contains(wa))) return true;

            if (Math.Min(wa.Length, wb.Length) >= 3 && Math.Max(wa.Length, wb.Length) <= 3 * Math.Min(wa.Length, wb.Length))
            {
                string shorter = wa.Length <= wb.Length ? wa : wb, longer = wa.Length <= wb.Length ? wb : wa;
                int at = longer.IndexOf(shorter, StringComparison.Ordinal);
                if (at >= 0 && at <= 3) return true;
            }
            if (ka.Length < 4 || kb.Length < 4) return false;
            if (ka == kb || ka.Substring(0, 4) == kb.Substring(0, 4)) return true;
            if (ka.Substring(0, 2) == kb.Substring(0, 2) && View.Distance(ka, kb) <= 2) return true;
            return Math.Min(ka.Length, kb.Length) >= 6 && View.Distance(ka, kb) <= 3;
        }

        internal static string FirstWord(string s)
        {
            string t = Regex.Replace((s ?? "").Trim(), @"^[^\p{L}\p{N}]+", "");
            int sp = t.IndexOfAny(new[] { ' ', '\t' });
            if (sp > 0) t = t.Substring(0, sp);
            return Regex.Replace(t, @"[^\p{L}\p{N}]+$", "");
        }

        public void AttackHistoryToTop()
        {

            for (int i = 0; i < 2 && HistoryCovered; i++)
            {
                bool shut = CloseRulingOverPage();
                if (!shut) using (var f = Capture()) shut = CloseEventPopup(f) || CloseNotifyPrompt(f);
                if (!shut) break;
                Wait(500);
                ForgetView();
            }
            HistoryCovered = false;
            Point at;
            Rectangle? win;
            OcrLine button = null;
            Point close;
            using (var f = Capture())
            {
                win = HistoryWindow(f, out close);
                if (win == null) button = HistoryOpenButton(f);
            }

            if (button != null)
            {
                historyBehindButton = true;
                Press(button, 1200);
                using (var f = Capture()) win = HistoryWindow(f, out close);
                if (win == null) { Wait(1000); using (var f = Capture()) win = HistoryWindow(f, out close); }

                if (win == null)
                {
                    OcrLine again;
                    using (var f = Capture()) again = HistoryOpenButton(f);
                    if (again != null)
                    {
                        Press(again, 1200);
                        using (var f = Capture()) win = HistoryWindow(f, out close);
                        if (win == null) { Wait(1000); using (var f = Capture()) win = HistoryWindow(f, out close); }
                    }
                }
                if (win == null && !historyRetry)
                {
                    historyRetry = HistoryCovered = true;
                    try { AttackHistoryToTop(); } finally { historyRetry = false; }
                    return;
                }
                if (win == null) Snapshot("attack history window not opened", 60);
            }
            if (win != null) at = new Point(win.Value.Left + win.Value.Width / 2, win.Value.Top + win.Value.Height / 2);
            else
            {
                using (var f = Capture())
                {
                    var p = PageArea(f);
                    int left = p.Left + (int)(p.Width * 0.6);
                    at = new Point((left + p.Right) / 2, p.Top + p.Height * 2 / 3);
                }
            }
            Scroll(at.X, at.Y, 10);
            Wait(400);
        }

        bool historyBehindButton, historyRetry;

        public bool HistoryCovered;

        internal Rectangle? HistoryWindow(Frame f, out Point close)
        {
            close = Point.Empty;
            var p = PageArea(f);

            var lines = Ocr.Read(f, Rectangle.FromLTRB(Math.Max(0, p.Left - p.Width / 3), Math.Max(0, p.Top - p.Height / 5), p.Right, p.Top + p.Height / 3), PageScale(f), Prep.None);
            var title = lines.FirstOrDefault(l => Parse.Key(l.Text) == "ATTACKHISTORY" && l.CenterX < p.Left + p.Width / 2);
            if (title == null) return null;
            int h = Math.Max(8, title.Box.Height);
            int left = Math.Max(0, title.Box.X - h);
            int right = Math.Min(p.Right, Math.Max(title.Box.Right + 4 * h, f.Width - left));
            close = new Point(right - 3 * h / 2, title.CenterY);
            return Rectangle.FromLTRB(left, title.Box.Y - h, right, p.Bottom);
        }

        internal OcrLine HistoryOpenButton(Frame f)
        {
            var p = PageArea(f);
            var top = Rectangle.FromLTRB(p.Left + p.Width / 3, p.Top, p.Right, p.Top + Math.Max(40, p.Height / 8));

            var strips = new List<Rectangle> { top };
            var arrow = FightRefreshIn(f);
            if (!arrow.IsEmpty && arrow.Left - 2 > top.Left + 40)
                strips.Add(Rectangle.FromLTRB(top.Left, top.Top, arrow.Left - 2, top.Bottom));

            foreach (var s in strips)
            foreach (var t in new[] { Tuple.Create(PageScale(f), Prep.None), Tuple.Create(Math.Min(5, PageScale(f) + 1), Prep.Contrast), Tuple.Create(Math.Min(5, PageScale(f) + 1), Prep.None), Tuple.Create(Math.Max(1, PageScale(f) - 1), Prep.None) })
            {
                var b = Ocr.Read(f, s, t.Item1, t.Item2).FirstOrDefault(l => Regex.IsMatch(Parse.Key(l.Text), "^HISTORY.{0,4}$"));
                if (b != null) return b;
            }
            return null;
        }

        public void CloseAttackHistory()
        {
            if (!historyBehindButton) return;
            Point close;
            for (int i = 0; i < 2; i++)
            {
                using (var f = Capture()) if (HistoryWindow(f, out close) == null) return;
                Click(close.X, close.Y, 600);
            }
        }

        public void AttackAgain(AttackEntry e) { Press(e.Again, 400); }
    }
}
