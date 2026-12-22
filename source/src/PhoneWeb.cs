using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace IdleMafiaBot
{

    static class PhoneWeb
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        static readonly string[] Bools = (@"Jobs Heists HeistsFamilyOnly StartHeists Bosses BossWeakestFirst Fights WarTargetsOnly WhaleHunt GlobalBoss GlobalBossConsumables CrewFill CrewSlots
            CrewReroll TrainCrew Animals AnimalFeed AnimalTrain AnimalBuyFood AnimalBuyCrates FamilyWatch Takedown TakedownRecall GiveStamina DefendTerritory DefendHeal Fortify FortifyGold VaultDonate Properties
            SafehouseUpgrade Bank SpendPoints ShopBuy ShopWithdraw
            EquipBest MarketRelist Playtime Contracts Crates Briefcases CrackSafe Presents Tournament TrickOrTreat Events Operations
            ScoutFights RememberPlayers OnlyFightsSpendAll CrewAutoRoll RerollsFirst GameStats ShopPing
            Rejoin KeepAlive PlayHours
            DiscordProblems DiscordRarity DiscordProperty DiscordSummary DiscordLevel DiscordBoss DiscordGlobalBoss DiscordShipment DiscordBigWin DiscordDaily RemoteControl ShareShots DiscordPresence Leaderboard RecruitOn").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        static readonly string[] Ints = (@"FightStaminaReserve WhaleCash WhaleHits GoldLots BankAt ShopCashMax ShopGoldMax ShopBankFrom ShopPingFrom TrainAtOnce TrainUpTo MarketMinutes AutoRollLimit AnimalMaxPrice
            PointsStopEnergy PointsStopStamina PointsStopHealth PointsStopAttack PointsStopDefense PointsStopCapacity VaultCash VaultGold BigPayerCash").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        static readonly string[] Texts = "OneJob StartHeist StaminaPerk PropertyOnly OperationOnly NeverAttack AttackFirst NeverDefend OnlyHelp FortifyCity FortifyDistrict FortifyWhat PlayOther RecruitFamily RecruitText RecruitInvite".Split(' ');
        static readonly Dictionary<string, string[]> Choices = new Dictionary<string, string[]>
        {
            { "JobMode", new[] { "BestXp", "Mastery", "OneJob" } }, { "PointsStat", new[] { "0", "1", "2", "3", "4", "5" } },
            { "CrewRollType", new[] { "Street", "Professional", "Elite" } }, { "CrewLuckRoll", new[] { "Same", "Professional", "Elite" } },
            { "CrewRerollStats", new[] { "0", "45" } }, { "TrainOrder", new[] { "Best", "Evenly" } }, { "FightWinChance", new[] { "95", "90", "75" } },
            { "OtherDeviceRejoin", new[] { "Off", "M15", "M30", "H1", "H2" } }, { "FortifyEnergy", new[] { "100", "50", "0" } },
            { "VaultPer", new[] { "Day", "Week" } }, { "PlayFrom", PlayHours.Times }, { "PlayTo", PlayHours.Times },
            { "RecruitMin", new[] { "1", "10", "25", "50", "75", "100", "125", "150", "175", "200", "250", "300" } },
        };

        static readonly string[] WhaleBools = { "RespectCycle", "FightItems", "AnimalPremium" }, WhaleInts = { "RespectLow", "RespectHigh" }, WhaleTexts = { "GarrisonPicks" };

        internal static readonly string[] LeftOut = { "DiscordLink", "StatsLink", "DiscordUserId", "PhoneRemote", "PhoneNewCode", "ShowReads", "ShareAsked" };
        static readonly Dictionary<string, int> Limit = new Dictionary<string, int> { { "NeverAttack", 2000 }, { "AttackFirst", 2000 }, { "NeverDefend", 1000 }, { "OnlyHelp", 1000 }, { "RecruitFamily", 24 }, { "RecruitText", 140 }, { "RecruitInvite", 60 }, { "GarrisonPicks", 400 } };

        internal static IEnumerable<string> Keys
        {
            get
            {
                var keys = Bools.Concat(Ints).Concat(Texts).Concat(Choices.Keys).Concat(new[] { "GroupsOff" });
                return Program.Whale ? keys.Concat(WhaleBools).Concat(WhaleInts).Concat(WhaleTexts) : keys;
            }
        }

        static string Kind(string key)
        {
            if (Array.IndexOf(Bools, key) >= 0) return "bool";
            if (Array.IndexOf(Ints, key) >= 0) return "int";
            if (Array.IndexOf(Texts, key) >= 0) return "text";
            if (Program.Whale && Array.IndexOf(WhaleBools, key) >= 0) return "bool";
            if (Program.Whale && Array.IndexOf(WhaleInts, key) >= 0) return "int";
            if (Program.Whale && Array.IndexOf(WhaleTexts, key) >= 0) return "text";
            if (Choices.ContainsKey(key)) return "choice";
            return key == "GroupsOff" ? "groups" : null;
        }

        internal static string Clean(string key, string value)
        {
            string kind = Kind(key);
            if (kind == null || value == null) return null;
            if (kind == "groups")
            {
                const string group = "[A-Za-z]{1,20}:[A-Za-z,]{0,200}";
                return value.Length <= 1000 && Regex.IsMatch(value, "^(?:" + group + "(?:;" + group + "){0,11};?)?$") ? value : null;
            }
            int max;
            if (Regex.IsMatch(value, "[\r\n]") || value.Length > (Limit.TryGetValue(key, out max) ? max : 300)) return null;
            switch (kind)
            {
                case "bool": return value == "True" || value == "False" ? value : null;
                case "int":

                    if (Array.IndexOf(WhaleInts, key) >= 0) { int n; return int.TryParse(value, NumberStyles.None, IC, out n) && n >= 500 && n <= 1000000 ? value : null; }
                    return Regex.IsMatch(value, "^[0-9]{1,15}$") ? value : null;
                case "choice": return Array.IndexOf(Choices[key], value) >= 0 ? value : null;
                default: return value.Trim();
            }
        }

        static string Refused(string key, string value)
        {
            string kind = Kind(key), mark = Regex.IsMatch(key ?? "", @"^\w{1,40}$") ? "{" + key + "}" : "A value";
            int max;
            if (kind == null) return mark + " can't be changed from your phone";
            if (value != null && kind != "groups" && value.Length > (Limit.TryGetValue(key, out max) ? max : 300)) return mark + " is too long";
            if (kind == "int") return mark + " isn't a whole number";
            return mark + " can't be that";
        }

        internal static string Q(string t) { return StatsCard.Q(t ?? ""); }

        internal static string Said(bool ok, string say) { return "\"ok\":" + (ok ? "true" : "false") + ",\"say\":" + Q(say); }

        internal static string PresetJson(Preset p, Settings s)
        {
            var sb = new StringBuilder("{\"name\":").Append(Q(p.Name)).Append(",\"code\":").Append(Q(p.Code())).Append(",\"newer\":").Append(p.Newer.ToString(IC));
            if (s != null)
            {
                bool on = p.Matches(s);
                sb.Append(",\"on\":").Append(on ? "true" : "false").Append(",\"exact\":").Append(p.Matches(s, true) ? "true" : "false")
                  .Append(",\"changed\":").Append(!on && Preset.SameName(p.Name, s.PresetInUse) ? "true" : "false");
            }
            sb.Append(",\"values\":{").Append(string.Join(",", p.Values.Select(v => Q(v.Key) + ":" + Q(v.Value)))).Append('}');
            sb.Append(",\"missing\":[").Append(string.Join(",", Preset.Fields().Where(f => p.Value(f.Name) == null).Select(f => Q(f.Name)))).Append("]}");
            return sb.ToString();
        }

        internal static string Config(Settings s, string dir)
        {
            var sb = new StringBuilder("{\"values\":{");
            bool first = true;
            foreach (var k in Keys)
            {
                var f = typeof(Settings).GetField(k);
                string v = f != null ? Convert.ToString(f.GetValue(s), IC) ?? "" : "";
                sb.Append(first ? "" : ",").Append(Q(k)).Append(':').Append(Q(v));
                first = false;
            }
            sb.Append("},\"properties\":[").Append(string.Join(",", (s.PropertySeen ?? "").Split('|').Where(p => p.Length > 0).Select(Q))).Append("]");
            sb.Append(",\"jobs\":").Append(Jobs(dir, s.Account ?? "")).Append(",\"account\":").Append(Q(s.Account));

            if (Program.Whale) sb.Append(",\"macro\":\"whale\"");
            sb.Append('}');
            return sb.ToString();
        }

        static string Jobs(string dir, string account)
        {
            var cities = new List<KeyValuePair<string, List<string>>>();
            foreach (var path in new[] { Path.Combine(Path.Combine(Path.Combine(dir, "accounts"), account), "jobs.txt"), Path.Combine(dir, "jobs.txt") })
            {
                if (account.IndexOfAny(new[] { '/', '\\' }) >= 0 || !File.Exists(path)) continue;
                try
                {
                    foreach (var line in File.ReadAllLines(path))
                    {
                        var part = line.Split('|');
                        if (part.Length <= 3) continue;
                        var c = cities.FirstOrDefault(x => x.Key == part[0]);
                        if (c.Key == null) { c = new KeyValuePair<string, List<string>>(part[0], new List<string>()); cities.Add(c); }
                        if (!c.Value.Contains(part[3])) c.Value.Add(part[3]);
                    }
                }
                catch (Exception) { }
                break;
            }
            return "[" + string.Join(",", cities.Select(c => "[" + Q(c.Key) + ",[" + string.Join(",", c.Value.Select(Q)) + "]]")) + "]";
        }

        internal static string Changes(string body, out Dictionary<string, string> changes)
        {
            changes = new Dictionary<string, string>();
            var asked = Flat(body);
            if (asked == null) return "Not saved. The phone sent something the macro couldn't read.";
            var wrong = new List<string>();
            foreach (var kv in asked)
            {
                string c = Clean(kv.Key, kv.Value);
                if (c == null) wrong.Add(Refused(kv.Key, kv.Value)); else changes[kv.Key] = c;
            }
            if (wrong.Count > 0 || changes.Count == 0) return "Not saved. " + (wrong.Count > 0 ? string.Join(". ", wrong) : "nothing changed") + ".";
            return null;
        }

        internal static void Put(Settings s, Dictionary<string, string> changes)
        {
            foreach (var kv in changes)
            {
                var f = typeof(Settings).GetField(kv.Key);
                if (f != null) Settings.SetText(s, f, kv.Value);
            }
        }

        internal static Dictionary<string, string> Flat(string json)
        {
            var d = new Dictionary<string, string>();
            if (json == null) return null;
            int i = 0;
            Func<bool> space = () => { while (i < json.Length && char.IsWhiteSpace(json[i])) i++; return i < json.Length; };
            Func<string> str = () =>
            {
                if (!space() || json[i] != '"') return null;
                var sb = new StringBuilder();
                for (i++; i < json.Length; i++)
                {
                    char c = json[i];
                    if (c == '"') { i++; return sb.ToString(); }
                    if (c != '\\') { sb.Append(c); continue; }
                    if (++i >= json.Length) return null;
                    char e = json[i];
                    if (e == 'u' && i + 4 < json.Length) { int u; if (!int.TryParse(json.Substring(i + 1, 4), NumberStyles.HexNumber, IC, out u)) return null; sb.Append((char)u); i += 4; }
                    else sb.Append(e == 'n' ? '\n' : e == 'r' ? '\r' : e == 't' ? '\t' : e == 'b' ? '\b' : e == 'f' ? '\f' : e);
                }
                return null;
            };
            if (!space() || json[i] != '{') return null;
            i++;
            if (space() && json[i] == '}') return d;
            while (true)
            {
                string k = str();
                if (k == null || !space() || json[i] != ':') return null;
                i++;
                string v = str();
                if (v == null || d.Count >= 400) return null;
                d[k] = v;
                if (!space()) return null;
                if (json[i] == ',') { i++; continue; }
                return json[i] == '}' ? d : null;
            }
        }
    }
}
