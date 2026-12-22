using System;
using System.Collections.Generic;
using System.Linq;

namespace IdleMafiaBot
{

    static class Conflicts
    {
        public sealed class Rule
        {
            public readonly string Name;
            public readonly Func<Settings, string> Says;

            public readonly string[] Dead;
            public Rule(string name, Func<Settings, string> says, params string[] dead) { Name = name; Says = says; Dead = dead; }
        }

        public sealed class Result
        {

            public string Line;

            public List<string> Lines = new List<string>();

            public bool Blocks;
        }

        public static readonly string[] Tasks =
        {
            "Jobs", "Heists", "Bosses", "Fights", "GlobalBoss", "CrewFill", "CrewReroll", "TrainCrew", "EquipBest", "Animals",
            "FamilyWatch", "Takedown", "GiveStamina", "DefendTerritory", "Fortify", "VaultDonate", "GameStats",
            "Properties", "SafehouseUpgrade", "Bank", "SpendPoints", "ShopBuy", "MarketRelist",
            "Playtime", "Contracts", "Briefcases", "CrackSafe", "Presents", "Tournament", "Crates", "Operations", "Events", "RespectCycle",
        };

        public static readonly List<Rule> Rules = new List<Rule>
        {
            new Rule("one job none",
                s => s.Jobs && s.JobMode == JobMode.OneJob && string.IsNullOrWhiteSpace(s.OneJob)
                    ? "Jobs is on with One job, but no job is picked, so it does no jobs. Pick one in the jobs options." : null,
                "Jobs"),
            new Rule("big wins without fights",
                s => s.WhaleHunt && !s.Fights && !Program.Whale
                    ? "Hit big wins again only works with Attack players on. Switch that on, or it does nothing." : null),
            new Rule("fortify no district",
                s => s.Fortify && !Bot.FortifyPicked(s)
                    ? "Fortify is on, but no district is picked, so it gives nothing. Pick one in its options." : null,
                "Fortify"),
            new Rule("fortify gives nothing",
                s => s.Fortify && Bot.FortifyPicked(s) && s.FortifyEnergy <= 0 && !s.FortifyGold
                    ? "Fortify is on, but it gives no energy and no gold bars. Pick one in its options." : null,
                "Fortify"),
            new Rule("vault nothing",
                s => s.VaultDonate && s.VaultCash <= 0 && s.VaultGold <= 0
                    ? "Donate to the vault is on, but no cash and no gold bars are picked. Pick an amount in its options." : null,
                "VaultDonate"),
            new Rule("animals nothing",
                s => s.Animals && !s.AnimalFeed && !s.AnimalTrain && !s.AnimalBuyFood && !s.AnimalBuyCrates && !s.Crates
                    ? "Animals is on, but feed, train and buy are all off, so it does nothing. Switch one on in its options." : null,
                "Animals"),

        };

        static bool On(Settings s, string field)
        {
            var f = typeof(Settings).GetField(field);
            return f != null && f.FieldType == typeof(bool) && (bool)f.GetValue(s);
        }

        public static Result Check(Settings s)
        {
            var on = Tasks.Where(t => On(s, t)).ToList();
            if (on.Count == 0)
            {
                const string none = "Every task is switched off, so the macro would do nothing. Switch one on in Tasks first.";
                return new Result { Line = none, Lines = { none }, Blocks = true };
            }
            var r = new Result();
            var dead = new HashSet<string>();
            string deadLine = null;
            foreach (var rule in Rules)
            {
                string line;
                try { line = rule.Says(s); }
                catch (Exception) { line = null; }
                if (string.IsNullOrEmpty(line)) continue;
                r.Lines.Add(line);
                foreach (var d in rule.Dead) if (on.Contains(d)) { dead.Add(d); if (deadLine == null) deadLine = line; }
            }
            if (r.Lines.Count == 0) return null;
            r.Blocks = on.All(dead.Contains);
            r.Line = r.Blocks ? deadLine : r.Lines[0];
            return r;
        }

        public static string Text(Result r)
        {
            if (r == null) return "";
            int more = r.Lines.Count - 1;
            return r.Line + (more > 0 ? " And " + more + (more == 1 ? " more thing" : " more things") + " in the log." : "");
        }

        public static void LogAll(Result r, Action<string> log)
        {
            if (r == null || log == null) return;
            foreach (var l in r.Lines) log((r.Blocks && l == r.Line ? "Not started - " : "Start check - ") + l);
        }
    }
}
