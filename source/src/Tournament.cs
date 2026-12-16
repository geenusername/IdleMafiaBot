using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;

namespace IdleMafiaBot
{

    sealed partial class Game
    {
        public sealed class TournamentPage
        {
            public bool Page;
            public string Status = "";
            public bool NotIn;
            public OcrLine Enter;
            public OcrLine Claim;
            public string Refused;
            public string Lines = "";
        }

        public bool OpenTournament() { return OpenEventPage(k => k.Contains("TOURNAMENT"), f => ReadTournament(f).Page); }

        public TournamentPage ReadTournament(Frame f) { return ReadTournament(f, PageArea(f), PageScale(f)); }

        static string ButtonKey(string text) { return Parse.Key(Regex.Replace(text ?? "", @"^\W*\w{1,2}\W+(?=(ENTER|JOIN|SIGN|CLAIM)\b)", "", RegexOptions.IgnoreCase)); }

        internal static bool IsEnterKey(string k)
        {
            if (k.Length > 20 || k.Contains("ENTRANT")) return false;
            return k == "ENTER" || k == "JOIN" || k == "SIGNUP" || k == "REGISTER"
                || k.StartsWith("ENTERTOURNAMENT") || k.StartsWith("ENTERTHETOURNAMENT") || k.StartsWith("JOINTOURNAMENT") || k.StartsWith("JOINTHETOURNAMENT")
                || k == "ENTERNOW" || k == "JOINNOW" || k == "SIGNUPNOW";
        }

        internal static bool IsClaimKey(string k)
        {

            return k.Length <= 20 && (k == "CIAIM" || k.StartsWith("CIAIMPRIZE") || k.StartsWith("CIAIMREWARD") || k == "CIAIMAII" || k.StartsWith("CIAIMYOUR"));
        }

        static bool IsHeaderAnchor(string k)
        {
            return k.Contains("TOURNAMENTFINISHED") || k.Contains("TOURNAMENTENDED") || k.Contains("ENTRIESCIOSE") || k.Contains("ENTRIESOPEN")
                || k.Contains("NOWPIAYING") || k.Contains("NEXTROUNDIN") || Regex.IsMatch(k, "ROUND.{1,2}STARTSIN") || (k.StartsWith("ENTERED") && k.Length <= 14) || (k.StartsWith("OENTERED") && k.Length <= 15);
        }

        internal TournamentPage ReadTournament(Frame f, Rectangle area, int scale)
        {
            var page = new TournamentPage();
            var lines = Ocr.Read(f, area, scale, Prep.None);
            int topBand = area.Y + area.Height / 5;
            var title = lines.Where(l => l.Box.Y < topBand && Parse.Key(l.Text).StartsWith("TOURNAMENT") && Parse.Key(l.Text).Length <= 11
                                         && l.Box.X < area.X + area.Width / 2).OrderBy(l => l.Box.Y).FirstOrDefault();

            var anchor = title ?? lines.Where(l => l.Box.Y < topBand && l.Box.X > area.X + area.Width / 2 && IsHeaderAnchor(Parse.Key(l.Text))).OrderBy(l => l.Box.Y).FirstOrDefault();
            if (anchor == null)
            {
                var ks = lines.Select(l => Parse.Key(l.Text)).ToList();

                if (ks.Any(k => k.EndsWith("PODIUM")) && ks.Any(k => k == "YOURRUN" || k == "VIEWBRACKET" || k.Contains("PRIZESCIAIMED") || k == "SPECTATE"))
                    anchor = lines.Where(l => Parse.Key(l.Text).EndsWith("PODIUM")).OrderBy(l => l.Box.Y).First();
            }
            if (anchor == null) return page;
            var keys = lines.Select(l => Parse.Key(l.Text)).ToList();
            bool body = keys.Any(k => k.Contains("FINISHED") || k.Contains("ENTRANTS") || k == "SPECTATE" || k.Contains("PODIUM") || k.Contains("BRACKET")
                                      || k.Contains("NOTINTHISTOURNAMENT") || k.Contains("YOUAREENTERED") || IsEnterKey(k) || IsClaimKey(k) || k.Contains("THEIAST8") || k.Contains("ENTRIES"));
            page.Page = body;
            if (!body) return page;
            page.Lines = string.Join(" | ", lines.OrderBy(l => l.Box.Y).ThenBy(l => l.Box.X).Select(l => l.Text.Trim()).Take(40));

            int chipLeft = title != null ? title.Box.Right : area.X + area.Width / 2;
            var chip = lines.FirstOrDefault(l => l != title && l.Box.Y < topBand && l.Box.X > chipLeft && Parse.Key(l.Text).Contains("TOURNAMENT")
                                                 && !Parse.Key(l.Text).Contains("CRATE") && !Parse.Key(l.Text).Contains("PRIZES"));
            if (chip != null)
            {
                string t = chip.Text.Trim();
                int at = t.IndexOf("TOURNAMENT", StringComparison.OrdinalIgnoreCase);
                page.Status = (at >= 0 ? t.Substring(at + 10) : t).Trim();
                if (page.Status.Length == 0)
                {
                    var after = lines.Where(l => l.Box.X > chip.Box.Right && Math.Abs(l.CenterY - chip.CenterY) < chip.Box.Height).OrderBy(l => l.Box.X).FirstOrDefault();
                    if (after != null) page.Status = after.Text.Trim();
                }
            }

            if (page.Status.Length == 0 && keys.Any(k => k.Contains("PRIZESCIAIMED") || k.Contains("WATCHFINAI") || k.Contains("TOURNAMENTENDED")))
                page.Status = "FINISHED";

            if (page.Status.Length == 0 && lines.Any(l => l.Box.Y < topBand && Parse.Key(l.Text).Contains("ENTRIESCIOSE"))) page.Status = "entries open";
            if (page.Status.Length == 0 && lines.Any(l => l.Box.Y < topBand && (Parse.Key(l.Text).Contains("NOWPIAYING") || Parse.Key(l.Text).Contains("NEXTROUNDIN")
                                                          || Regex.IsMatch(Parse.Key(l.Text), "ROUND.{1,2}STARTSIN")))) page.Status = "playing";

            if (page.Status.Length == 0 && keys.Any(k => k.Contains("YOUAREENTERED"))) page.Status = "entries open";
            page.NotIn = keys.Any(k => k.Contains("NOTINTHISTOURNAMENT"));
            int below = Parse.Key(anchor.Text).EndsWith("PODIUM") ? area.Y + area.Height / 5 : anchor.Box.Bottom;
            foreach (var l in lines.Where(l => l.Box.Y > below))
            {
                string k = ButtonKey(l.Text);
                bool enter = IsEnterKey(k), claim = IsClaimKey(k);
                if (!enter && !claim) continue;

                int h = Math.Max(8, l.Box.Height);
                var near = lines.Where(o => Math.Abs(o.CenterY - l.CenterY) < 3 * h && o.Box.Right > l.Box.X - 6 * h && o.Box.X < l.Box.Right + 6 * h);
                if (near.Any(o => o.Text.Contains("R$") || Parse.Key(o.Text).Contains("ROBUX")))
                {
                    page.Refused = l.Text.Trim() + " (Robux beside it)";
                    continue;
                }
                if (enter && page.Enter == null) page.Enter = l;
                if (claim && page.Claim == null) page.Claim = l;
            }
            return page;
        }

        internal static Point MatchWindowX(Frame f)
        {
            var area = Rectangle.Intersect(new Rectangle(f.Width / 10, 0, f.Width * 9 / 10, f.Height * 95 / 100), new Rectangle(0, 0, f.Width, f.Height));
            var lines = Ocr.Read(f, area, PopupScale(f), Prep.None);
            var button = lines.FirstOrDefault(l => Parse.Key(l.Text).EndsWith("OPENTOURNAMENT"));
            if (button == null) return Point.Empty;
            var title = lines.Where(l => l.Box.Bottom < button.Box.Y && l.CenterY < f.Height / 3 && Parse.Key(l.Text).StartsWith("TOURNAMENT") && Parse.Key(l.Text).Length <= 11)
                             .OrderBy(l => l.Box.Y).FirstOrDefault()
                        ?? lines.Where(l => l.Box.Bottom < button.Box.Y && l.CenterY < f.Height / 3 && Regex.IsMatch(l.Text, @"\bROUND\s*[0-9OIl]{1,2}\s*OF\s*[0-9OIl]{1,2}", RegexOptions.IgnoreCase))
                                .OrderBy(l => l.Box.Y).FirstOrDefault();
            return title == null ? Point.Empty : SkillWindowX(f, title, area);
        }

        public bool CloseMatchWindow(Frame f)
        {
            var x = MatchWindowX(f);
            if (x.IsEmpty) return false;
            Point now;
            using (var g = Capture()) now = MatchWindowX(g);
            if (now.IsEmpty || Math.Abs(now.X - x.X) > 6 || Math.Abs(now.Y - x.Y) > 6) return false;
            log("Closing the Tournament's match window with its x - the match goes on without it");
            Click(now.X, now.Y, 600);
            return true;
        }

        public void PressTournament(OcrLine button) { Press(button, 1500); }
    }
}
