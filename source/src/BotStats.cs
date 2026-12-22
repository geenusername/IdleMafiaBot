using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace IdleMafiaBot
{

    sealed class TaskTimes
    {
        public readonly Dictionary<string, double[]> Map = new Dictionary<string, double[]>();
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        public void Add(string task, double seconds, double goes = 1)
        {
            if (string.IsNullOrEmpty(task) || seconds < 0) return;
            double[] v;
            if (!Map.TryGetValue(task, out v)) Map[task] = v = new double[2];
            v[0] += seconds; v[1] += goes;
        }

        public TaskTimes Copy()
        {
            var c = new TaskTimes();
            foreach (var kv in Map) c.Map[kv.Key] = (double[])kv.Value.Clone();
            return c;
        }

        public void Add(TaskTimes now, TaskTimes since)
        {
            foreach (var kv in now.Map)
            {
                double[] was;
                since.Map.TryGetValue(kv.Key, out was);
                double s = kv.Value[0] - (was == null ? 0 : was[0]), n = kv.Value[1] - (was == null ? 0 : was[1]);
                if (s > 0 || n > 0) Add(kv.Key, Math.Max(0, s), Math.Max(0, n));
            }
        }

        public TaskTimes Minus(TaskTimes since)
        {
            var d = new TaskTimes();
            d.Add(this, since ?? new TaskTimes());
            return d;
        }

        public double Seconds { get { return Map.Values.Sum(v => v[0]); } }

        public double Average(string task)
        {
            double[] v;
            return task != null && Map.TryGetValue(task, out v) && v[1] > 0 ? v[0] / v[1] : 0;
        }

        public string Text()
        {
            return string.Join(";", Map.Where(kv => kv.Key.IndexOfAny(new[] { ';', '=', '/', '|' }) < 0)
                .Select(kv => kv.Key + "=" + Math.Round(kv.Value[0], 1).ToString(IC) + "/" + Math.Round(kv.Value[1]).ToString(IC)));
        }

        public static TaskTimes Parse(string text)
        {
            var t = new TaskTimes();
            foreach (var part in (text ?? "").Split(';'))
            {
                int eq = part.IndexOf('='), sl = part.LastIndexOf('/');
                double s, n;
                if (eq <= 0 || sl < eq) continue;
                if (!double.TryParse(part.Substring(eq + 1, sl - eq - 1), NumberStyles.Float, IC, out s) || !double.TryParse(part.Substring(sl + 1), NumberStyles.Float, IC, out n)) continue;
                if (s < 0 || n < 0 || double.IsNaN(s) || double.IsNaN(n)) continue;
                t.Add(part.Substring(0, eq).Trim(), s, n);
            }
            return t;
        }
    }

    sealed class StatDay
    {
        public string Day = "";
        public string Version = "";
        public int Level = -1, Prestige = -1;
        public Counters Totals = new Counters();
        public TaskTimes Times = new TaskTimes();

        public string Line()
        {
            return Day + "|" + Version + "|" + Level.ToString(CultureInfo.InvariantCulture) + "|" + Prestige.ToString(CultureInfo.InvariantCulture) + "|" + Totals.Text() + "|" + Times.Text();
        }

        public static StatDay Parse(string line)
        {
            var p = (line ?? "").Split('|');
            int lv, pr;
            if (p.Length < 6 || (p[0] != "base" && !System.Text.RegularExpressions.Regex.IsMatch(p[0], @"^\d{4}-\d\d-\d\d$"))) return null;
            int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out lv);
            int.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out pr);
            return new StatDay { Day = p[0], Version = p[1], Level = lv == 0 ? -1 : lv, Prestige = pr, Totals = Counters.Parse(p[4]), Times = TaskTimes.Parse(p[5]) };
        }

        public static List<StatDay> Load(string file)
        {
            var list = new List<StatDay>();
            try { if (File.Exists(file)) foreach (var l in File.ReadAllLines(file)) { var d = Parse(l); if (d != null) list.Add(d); } }
            catch (Exception) { }
            return list;
        }

        public static void Note(string file, StatDay today, StatDay before)
        {
            var list = Load(file);
            if (list.Count == 0 && before != null) { before.Day = "base"; list.Add(before); }
            list.RemoveAll(d => d.Day == today.Day);
            list.Add(today);
            var keep = list.Where(d => d.Day == "base").Take(1).Concat(list.Where(d => d.Day != "base").OrderBy(d => d.Day, StringComparer.Ordinal).Skip(Math.Max(0, list.Count(d => d.Day != "base") - 400))).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string tmp = file + ".tmp";
            File.WriteAllLines(tmp, keep.Select(d => d.Line()));
            if (File.Exists(file)) File.Delete(file);
            File.Move(tmp, file);
        }
    }

    sealed partial class Bot
    {
        readonly object timesLock = new object();
        readonly TaskTimes sessionTimes = new TaskTimes();
        TaskTimes timesFolded = new TaskTimes();
        volatile int sessionFirstLevel = -1;
        DateTime playedNoted = DateTime.MinValue;

        volatile string[] roundPlan;
        volatile int roundAt;
        DateTime taskStarted;

        void NoteTaskTime(string task, DateTime started)
        {
            double s = (DateTime.UtcNow - started).TotalSeconds;
            if (s <= 0 || s > 6 * 3600) return;
            lock (timesLock) sessionTimes.Add(task, s);
        }

        void NoteRound(List<string> tasks, int i)
        {
            roundPlan = tasks == null ? null : tasks.ToArray();
            roundAt = i;
            taskStarted = DateTime.UtcNow;
        }

        void NoteStatsHeader(Header h, DateTime now)
        {
            if (h != null && h.Level > 0 && sessionFirstLevel < 0) sessionFirstLevel = h.Level;
            double gap = playedNoted == DateTime.MinValue ? 0 : (now - playedNoted).TotalSeconds;
            playedNoted = now;
            if (gap > 0 && gap <= 300) Count.Played += gap;
        }

        public TaskTimes SessionTimes { get { lock (timesLock) return sessionTimes.Copy(); } }

        public TaskTimes AllTimes
        {
            get { lock (timesLock) { var t = TaskTimes.Parse(S.TaskTimes); t.Add(sessionTimes, timesFolded); return t; } }
        }

        void FoldTimes(Counters before)
        {
            TaskTimes all;
            lock (timesLock)
            {
                all = TaskTimes.Parse(S.TaskTimes);
                var was = all.Copy();
                all.Add(sessionTimes, timesFolded);
                S.TaskTimes = all.Text();
                timesFolded = sessionTimes.Copy();
                if (string.IsNullOrWhiteSpace(S.Account)) return;
                try
                {
                    var head = last;
                    StatDay.Note(StatsFile(S.Account), new StatDay
                    {
                        Day = foldDay ?? DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Version = Program.Version,
                        Level = head != null && head.Level > 0 ? head.Level : S.LastLevel, Prestige = S.LastPrestige,
                        Totals = Counters.Parse(S.Totals), Times = all,
                    }, before == null ? null : new StatDay { Version = Program.Version, Totals = before, Times = was });
                }
                catch (Exception e) { Log("Couldn't save the statistics: " + e.Message); }
            }
        }

        public static string TaskName(string task) { return TaskTitle(task); }

        public string StatsFile(string account) { return Path.Combine(Accounts.Folder(dir, account), "statistics.txt"); }

        public List<StatDay> StatDays() { return demoDays != null ? demoDays : string.IsNullOrWhiteSpace(S.Account) ? new List<StatDay>() : StatDay.Load(StatsFile(S.Account)); }

        List<StatDay> demoDays;
        bool demoStats;

        public void DemoStats()
        {
            demoStats = true;
            Count.Jobs = 412; Count.Fights = 530; Count.Wins = 461; Count.FightCash = 2.14e11; Count.BossHits = 88; Count.Rerolls = 46;
            Count.HeistsPaid = 6; Count.HeistsFailed = 1; Count.Played = 5.3 * 3600; Count.Helps = 31;
            sessionFirstLevel = 96;
            foreach (var t in new[] { new object[] { "fights", 7800.0, 310.0 }, new object[] { "jobs", 5400.0, 120.0 }, new object[] { "crew", 3000.0, 18.0 },
                new object[] { "gear", 1560.0, 22.0 }, new object[] { "bosses", 840.0, 9.0 }, new object[] { "bank", 600.0, 80.0 }, new object[] { "heists", 420.0, 12.0 }, new object[] { "operations", 300.0, 5.0 } })
                sessionTimes.Add((string)t[0], (double)t[1], (double)t[2]);
            demoDays = new List<StatDay>();
            var run = new Counters(); var times = new TaskTimes();
            var rnd = new Random(7);
            for (int i = 14; i >= 0; i--)
            {
                run.Jobs += 300 + rnd.Next(200); int f = 380 + rnd.Next(200); run.Fights += f; run.Wins += (int)(f * (0.8 + rnd.NextDouble() * 0.1));
                run.FightCash += 6e11 + rnd.NextDouble() * 6e11; run.BossHits += 60; run.Played += (14 + rnd.Next(9)) * 3600; run.HeistsPaid += 2;
                times.Add("fights", 20000, 800); times.Add("jobs", 15000, 330);
                demoDays.Add(new StatDay { Day = DateTime.Now.AddDays(-i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Version = i > 4 ? "2.0.3" : "2.0.4",
                    Level = 60 + (14 - i) * 3 - (i % 3 == 0 ? 1 : 0), Prestige = 0, Totals = run.Copy(), Times = times.Copy() });
            }
            NoteRound(new List<string> { "fights", "bank", "crew", "gear" }, 0);
            taskStarted = DateTime.UtcNow.AddSeconds(-12);
        }

        public int SessionLevels { get { if (demoStats) return 3; var h = last; return h != null && h.Level > 0 && sessionFirstLevel > 0 && h.Level >= sessionFirstLevel ? h.Level - sessionFirstLevel : 0; } }

        public sealed class QueueItem { public string Title; public double InSeconds; }

        public string QueueNow(out double secondsLeft, out List<string> then)
        {
            then = new List<string>();
            secondsLeft = 0;
            var plan = roundPlan;
            int at = roundAt;
            if (plan == null || at < 0 || at >= plan.Length || !(Running || demoStats)) return null;
            for (int i = at + 1; i < plan.Length; i++) then.Add(TaskTitle(plan[i]));
            double avg = AllTimes.Average(plan[at]);
            if (avg > 0) secondsLeft = Math.Max(0, avg - (DateTime.UtcNow - taskStarted).TotalSeconds);
            return TaskTitle(plan[at]);
        }

        public List<QueueItem> QueueNext(int most = 6)
        {
            var now = DateTime.UtcNow;
            var list = new List<QueueItem>();
            if (demoStats)
                return new[] { "Bosses|720", "Operations|1980", "Playtime rewards|2280", "Shop|3060", "Jobs (energy full)|3500", "Heists|5100" }
                    .Select(x => new QueueItem { Title = x.Split('|')[0], InSeconds = double.Parse(x.Split('|')[1], CultureInfo.InvariantCulture) }).ToList();
            if (!Running) return list;
            Action<bool, string, DateTime> add = (on, title, at) =>
            {
                if (!on || at <= now || at == DateTime.MaxValue || (at - now).TotalHours > 24) return;
                list.Add(new QueueItem { Title = title, InSeconds = (at - now).TotalSeconds });
            };
            bool macro = !Program.Whale && !Program.Reroller;
            bool waits = macro || Program.Whale;
            add(waits && S.Operations, "Operations", nextOps);
            add(macro && S.Bosses, "Bosses", nextBosses);
            add(S.GlobalBoss && waits, "Global Boss", nextGlobalBoss);
            add(waits && S.Playtime, "Playtime rewards", nextPlaytime);
            add(waits && S.Contracts, "Contracts", nextContracts);
            add(waits && S.Briefcases, "Briefcases", nextBriefcases);
            add(waits && S.CrackSafe, "Crack the Safe", nextSafe);
            add(waits && S.Presents, "Presents", nextPresents);
            add(waits && S.Tournament, "Tournament", nextTourney);
            add(macro && S.Properties, "Properties", nextProperties);
            add(macro && ShopOn(), "Shop", nextShop);
            add(waits && S.Crates, "Crates", nextCrates);
            add(macro && (S.CrewFill || S.CrewReroll || S.TrainCrew), "Crew", nextCrew);
            add(macro && S.Heists, "Heists", nextHeists);
            add(S.Bank && S.BankAt <= 0, "Bank", nextBank);
            add(macro && S.Takedown, "Takedown", nextTakedown);
            add(macro && S.GiveStamina, "Stamina gifts", nextGive);
            add(macro && S.FamilyWatch, "Family", nextFamily);
            add(macro && Settings.MarketRelistShown && S.MarketRelist, "Black Market relisting", nextMarket);
            add(macro && S.Animals, "Animals", nextAnimals);
            add(macro && S.GameStats, "Game stats", nextGameStats);
            add(S.CrewReroll && macro, "Rerolls", nextReroll);

            Func<RegenGuess, double> fills = r =>
            {
                int v = r.Guess(now);
                return v < 0 || r.Max <= 0 || r.Period <= 0 || v >= r.Max ? -1 : (double)(r.Max - v) * r.Period;
            };
            double e = fills(energyRegen), st = fills(staminaRegen);
            if (S.Jobs && waits && e > 0) add(true, "Jobs (energy full)", now.AddSeconds(e));
            if (S.Fights && st > 0) add(true, "Fights (stamina full)", now.AddSeconds(st));
            return list.OrderBy(q => q.InSeconds).Take(most).ToList();
        }

        static string J(double v) { return double.IsNaN(v) || double.IsInfinity(v) ? "0" : Math.Round(v, 1).ToString(CultureInfo.InvariantCulture); }

        static string CountsJson(Counters c, TaskTimes t, int levels)
        {
            var sb = new StringBuilder("{");
            foreach (var f in typeof(Counters).GetFields())
                sb.Append(StatsCard.Q(f.Name)).Append(':').Append(J(Convert.ToDouble(f.GetValue(c), CultureInfo.InvariantCulture))).Append(',');
            sb.Append("\"levels\":").Append(levels).Append(",\"times\":[");
            sb.Append(string.Join(",", t.Map.OrderByDescending(kv => kv.Value[0]).Select(kv =>
                "{\"t\":" + StatsCard.Q(TaskTitle(kv.Key)) + ",\"s\":" + J(kv.Value[0]) + ",\"n\":" + J(kv.Value[1]) + "}")));
            return sb.Append("]}").ToString();
        }

        public static StatDay DayPart(StatDay day, StatDay before)
        {
            var d = new StatDay { Day = day.Day, Version = day.Version, Level = day.Level, Prestige = day.Prestige, Totals = new Counters(), Times = day.Times.Minus(before == null ? null : before.Times) };
            d.Totals.Add(day.Totals, before == null ? new Counters() : before.Totals);
            return d;
        }

        double wonToday, wonWeek;
        DateTime wonAt = DateTime.MinValue;

        public void WonLately(out double today, out double week)
        {

            if (demoStats) { today = 1.94e12; week = 11.6e12; return; }
            if (DateTime.UtcNow - wonAt < TimeSpan.FromMinutes(1)) { today = wonToday; week = wonWeek; return; }
            wonAt = DateTime.UtcNow;
            today = week = 0;
            string now = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string from = DateTime.Now.AddDays(-6).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            foreach (var kv in DayParts(8))
            {
                var d = kv.Key;
                if (string.CompareOrdinal(d.Day, from) < 0 || string.CompareOrdinal(d.Day, now) > 0) continue;
                week += d.Totals.FightCash;
                if (d.Day == now) today += d.Totals.FightCash;
            }
            wonToday = today; wonWeek = week;
        }

        public List<KeyValuePair<StatDay, int>> DayParts(int most = 30)
        {
            var lines = StatDays();
            var parts = new List<KeyValuePair<StatDay, int>>();
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Day == "base") continue;
                var before = i > 0 ? lines[i - 1] : null;
                int gained = before != null && before.Level > 0 && lines[i].Level > 0 && lines[i].Prestige == before.Prestige ? lines[i].Level - before.Level : -1;
                parts.Add(new KeyValuePair<StatDay, int>(DayPart(lines[i], before), gained));
            }
            parts.Reverse();
            return parts.Take(most).ToList();
        }

        public string StatsJson()
        {

            if (!License.Pro)
                return "{\"pro\":false,\"running\":" + (Running ? "true" : "false") + ",\"version\":" + StatsCard.Q(Program.Version) + "}";
            double left; List<string> then;
            string now = QueueNow(out left, out then);
            var sb = new StringBuilder("{\"pro\":true,");
            sb.Append("\"running\":").Append(Running ? "true" : "false");
            sb.Append(",\"account\":").Append(StatsCard.Q(S.Account ?? ""));
            sb.Append(",\"version\":").Append(StatsCard.Q(Program.Version));
            sb.Append(",\"now\":").Append(now == null ? "null" : "{\"t\":" + StatsCard.Q(now) + ",\"left\":" + J(left) + ",\"then\":[" + string.Join(",", then.Select(StatsCard.Q)) + "]}");
            sb.Append(",\"next\":[").Append(string.Join(",", QueueNext().Select(q => "{\"t\":" + StatsCard.Q(q.Title) + ",\"in\":" + J(q.InSeconds) + "}"))).Append(']');
            sb.Append(",\"session\":").Append(CountsJson(Count, SessionTimes, SessionLevels));
            var every = DayParts(int.MaxValue);
            var days = every.Take(30).ToList();
            sb.Append(",\"all\":").Append(CountsJson(AllTime, AllTimes, every.Where(d => d.Value > 0).Sum(d => d.Value)));
            sb.Append(",\"days\":[").Append(string.Join(",", days.Select(kv =>
            {
                var d = kv.Key; var c = d.Totals;
                return "{\"d\":" + StatsCard.Q(d.Day) + ",\"v\":" + StatsCard.Q(d.Version) + ",\"lvl\":" + d.Level + ",\"up\":" + kv.Value + ",\"jobs\":" + c.Jobs + ",\"fights\":" + c.Fights
                    + ",\"wins\":" + c.Wins + ",\"cash\":" + J(c.FightCash) + ",\"boss\":" + c.BossHits + ",\"heists\":" + c.HeistsPaid + ",\"played\":" + J(c.Played) + "}";
            }))).Append(']');
            return sb.Append('}').ToString();
        }
    }
}
