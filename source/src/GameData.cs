using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace IdleMafiaBot
{
    sealed class JobInfo
    {
        public string City = "", Name = "";
        public int Tier, TierLevel, Cost, Xp, Order;
        public int Prestige;
        public int MasteryRank = -1;
        public int MasteryCur = -1, MasteryGoal = -1;
        public int Unseen;
        public bool CostSeen;
        public double XpPerEnergy { get { return Cost > 0 ? (double)Xp / Cost : 0; } }

        public override string ToString() { return Name; }
        public JobInfo Copy() { return (JobInfo)MemberwiseClone(); }

        public string MasteryLabel
        {
            get
            {
                if (MasteryRank < 0) return "not read yet";
                if (MasteryRank >= 3) return "Gold, maxed";
                string[] next = { "Bronze", "Silver", "Gold" };
                return MasteryCur >= 0 ? string.Format("{0}/{1} to {2}", MasteryCur, MasteryGoal, next[MasteryRank])
                                       : "working towards " + next[MasteryRank];
            }
        }
    }

    static class GameData
    {

        public static readonly string[] Cities = { "NEW ASHPORT", "PORT CALDERA", "VOLKOVSK", "JADE HARBOR", "STERLING CROSS", "VEILMONT", "VESPERA", "THE EXILES", "PRESTIGE" };
        public static readonly int[] CityLevels = { 1, 30, 54, 78, 102, 126, 150, 174, 186 };
        public const int PrestigeCity = 8;

        public static bool JobOpen(JobInfo j, int level, int prestige) { return j.TierLevel <= level && j.Prestige <= Math.Max(0, prestige); }

        public static readonly KeyValuePair<string, string[]>[] Properties =
        {
            new KeyValuePair<string, string[]>("New Ashport", new[] { "Newsstand Front", "Pizzeria", "Pawn Shop", "Chop Shop", "Nightclub", "Import/Export Warehouse", "Ashport Grand Theater" }),
            new KeyValuePair<string, string[]>("Port Caldera", new[] { "Private Marina", "Caldera Cannery", "Cane Sugar Plantation", "Pearl Diving Wharf", "Grand Boardwalk Pier" }),
            new KeyValuePair<string, string[]>("Volkovsk", new[] { "Fur Trading Post", "Volkovsk Steelworks", "Icebreaker Shipping Fleet", "Diamond Exchange" }),
            new KeyValuePair<string, string[]>("Jade Harbor", new[] { "Night Market", "Silk Trading House", "Jade Auction House", "The Floating Palace" }),
            new KeyValuePair<string, string[]>("Sterling Cross", new[] { "The Morning Herald", "Sterling Grand Exchange", "Marble Row Bank", "The Gold Exchange" }),
            new KeyValuePair<string, string[]>("Veilmont", new[] { "The Grand Funicular Line", "Summit Observatory", "The Veilmont Private Bank", "The Sovereign Vault" }),
            new KeyValuePair<string, string[]>("Vespera", new[] { "The Old Amphitheater", "The Marble Terraces", "The Ancestral Crypt Vaults", "The First Family Estate" }),
            new KeyValuePair<string, string[]>("The Exiles", new[] { "The Caravanserai", "The Great Cistern", "The Iron Gate Tollhouse", "The Citadel of Grudges" }),

            new KeyValuePair<string, string[]>("Prestige", new[] { "The Luxury Car Dealership", "The Freight Rail Yard", "The Radio Network", "The Private Airfield", "The Deepwater Shipyard", "The Coastal Refinery" }),
        };

        public static readonly HashSet<string> GoldProperties = new HashSet<string>
        {
            "The Gold Exchange", "The Grand Funicular Line", "Summit Observatory", "The Veilmont Private Bank", "The Sovereign Vault",
            "The Marble Terraces", "The Ancestral Crypt Vaults", "The First Family Estate", "The Great Cistern", "The Iron Gate Tollhouse", "The Citadel of Grudges",
        };

        static readonly string[] DefaultJobs =
        {
            "NEW ASHPORT|1|1|Keep Watch on the Corner|1|2",
            "NEW ASHPORT|1|2|Tag Rival Turf|2|4",
            "NEW ASHPORT|1|3|Boost a Parked Car|3|7",
            "NEW ASHPORT|1|4|Shake Down the Newsstand|3|7",
            "NEW ASHPORT|1|5|Fence Fake Watches|4|10",
            "NEW ASHPORT|1|6|Rough Up a Pickpocket|5|13",
            "NEW ASHPORT|2|8|Hijack a Delivery Truck|6|18",
            "NEW ASHPORT|2|9|Run the Chop Shop Night Shift|7|22",
            "NEW ASHPORT|2|10|Bribe a Dock Inspector|8|26",
            "NEW ASHPORT|2|12|Rob the Pawn Shop Safe|9|30",
            "NEW ASHPORT|2|14|Forge Gallery Paintings|10|35",
            "NEW ASHPORT|2|16|Torch a Rival's Warehouse|12|42",
            "NEW ASHPORT|3|18|Crack the Vault at First National|14|55",
            "NEW ASHPORT|3|20|Ambush the Kovac Convoy|16|65",
            "NEW ASHPORT|3|22|Rig the Union Election|18|75",
            "NEW ASHPORT|3|24|Heist the Museum Gala|20|85",
            "NEW ASHPORT|3|26|Silence a Witness|22|95",
            "NEW ASHPORT|3|28|Take Over the Waterfront|24|110",
            "PORT CALDERA|4|30|Smuggle Contraband Past the Coast Guard|26|130",
            "PORT CALDERA|4|32|Shake Down the Cane Fields|27|140",
            "PORT CALDERA|4|34|Rig the Marina Boat Races|28|150",
            "PORT CALDERA|4|36|Hijack a Smuggler's Speedboat|30|165",
            "PORT CALDERA|4|38|Bribe the Harbor Master|32|180",
            "PORT CALDERA|4|40|Rob the Gold Bullion Ferry|34|200",
            "PORT CALDERA|5|42|Run a Convoy to the Rebels|36|220",
            "PORT CALDERA|5|44|Blackmail the Governor's Aide|37|230",
            "PORT CALDERA|5|46|Heist the Sugar Baron's Vault|38|245",
            "PORT CALDERA|5|48|Sink a Rival Smuggler's Fleet|40|260",
            "PORT CALDERA|5|50|Seize the Grand Pavilion|42|280",
            "PORT CALDERA|5|52|Take Over the Island Trade|44|300",
            "VOLKOVSK|6|54|Raid an Abandoned Supply Depot|46|330",
            "VOLKOVSK|6|56|Fix the Underground Boxing Circuit|47|345",
            "VOLKOVSK|6|58|Shake Down the Icehouse District|48|360",
            "VOLKOVSK|6|60|Bribe the Rail Yard Commissar|50|380",
            "VOLKOVSK|6|62|Steal Kovac's Ice Trucks|52|400",
            "VOLKOVSK|6|64|Torch the Kolyev Social Club|54|425",
            "VOLKOVSK|7|66|Rob the State Bank of Volkovsk|55|450",
            "VOLKOVSK|7|68|Ambush the Diamond Courier Train|56|465",
            "VOLKOVSK|7|70|Silence the Prosecutor General|57|480",
            "VOLKOVSK|7|72|Heist the Winter Palace Auction|58|500",
            "VOLKOVSK|7|74|Break the Kovac Blockade|60|525",
            "VOLKOVSK|7|76|Take Over the Volkovsk Underworld|62|550",
            "JADE HARBOR|8|78|Smuggle Jade Through Customs|64|590",
            "JADE HARBOR|8|80|Fix the Dragon Den Prizefights|65|610",
            "JADE HARBOR|8|82|Shake Down the Night Market|66|630",
            "JADE HARBOR|8|84|Hijack a Freighter of Counterfeits|68|655",
            "JADE HARBOR|8|86|Bribe the Jade Court Captains|70|680",
            "JADE HARBOR|8|88|Rob the Golden Lotus Vault|72|710",
            "JADE HARBOR|9|90|Steal the Emperor's Jade Seal|74|755",
            "JADE HARBOR|9|92|Ambush the Jade Court Summit|75|775",
            "JADE HARBOR|9|94|Heist the Floating Palace|76|800",
            "JADE HARBOR|9|96|Silence the Dragon Head's Heir|78|830",
            "JADE HARBOR|9|98|Burn the Rival Fleet at Anchor|80|865",
            "JADE HARBOR|9|100|Take Over Jade Harbor|82|900",
            "STERLING CROSS|10|102|Pay Off the Precinct Captains|84|960",
            "STERLING CROSS|10|104|Burgle the Records Hall|85|985",
            "STERLING CROSS|10|106|Blackmail a City Councilman|86|1015",
            "STERLING CROSS|10|108|Steal the Court Docket|88|1050",
            "STERLING CROSS|10|110|Plant a Story in the Morning Herald|90|1090",
            "STERLING CROSS|10|112|Rig the Council Election|92|1135",
            "STERLING CROSS|11|114|Buy Off the Star Witness|94|1220",
            "STERLING CROSS|11|116|Break Into the Chancellery Archive|96|1260",
            "STERLING CROSS|11|118|Bribe the Supreme Bench|98|1310",
            "STERLING CROSS|11|120|Swap the Mint's Bullion|100|1365",
            "STERLING CROSS|11|122|Seize the Sterling Ledgers|102|1420",
            "STERLING CROSS|11|124|Claim the Charter Seat|104|1480",
            "VEILMONT|12|126|Bribe the Mountain Toll Wardens|106|1560",
            "VEILMONT|12|128|Smuggle Gold Over the High Pass|108|1620",
            "VEILMONT|12|130|Forge a Numbered Account|110|1680",
            "VEILMONT|12|132|Rob the Alpine Gold Train|112|1740",
            "VEILMONT|12|134|Intercept the Courier Cables|114|1800",
            "VEILMONT|12|136|Buy a Seat at the Chamber Table|116|1860",
            "VEILMONT|13|138|Crack the Numbered Vaults|118|1950",
            "VEILMONT|13|140|Counterfeit the Chamber Seals|120|2010",
            "VEILMONT|13|142|Ransom the Vault Governor's Keys|122|2070",
            "VEILMONT|13|144|Derail the Chairman's Express|124|2140",
            "VEILMONT|13|146|Freeze the Chamber's Accounts|126|2210",
            "VEILMONT|13|148|Take the Chairman's Seat|128|2280",
            "VESPERA|14|150|Bribe the Old Harbor Master|130|2400",
            "VESPERA|14|152|Steal the Ferryman's Ledger|132|2470",
            "VESPERA|14|154|Shake Down the Olive Press Barons|134|2540",
            "VESPERA|14|156|Rob the Cliffside Courier|136|2610",
            "VESPERA|14|158|Extort the Procession Road Tolls|138|2690",
            "VESPERA|14|160|Buy an Audience with the Elders|140|2760",
            "VESPERA|15|162|Turn the First Family's Capos|142|2900",
            "VESPERA|15|164|Raid the First Family's Treasury|144|2980",
            "VESPERA|15|166|Steal the Book of Oaths|146|3060",
            "VESPERA|15|168|Corner the Marble Quarries|148|3140",
            "VESPERA|15|170|Expose the Elder Council's Secrets|150|3220",
            "VESPERA|15|172|Take the First Seat|152|3300",
            "THE EXILES|16|174|Bribe the Roadwarden's Tollmen|154|3450",
            "THE EXILES|16|176|Follow the Caravan Ledger|156|3530",
            "THE EXILES|16|178|Seal the Cisterns|158|3610",
            "THE EXILES|16|180|Break the Caravanserai Ring|160|3690",
            "THE EXILES|16|182|Steal the Cistern Keys|162|3770",
            "THE EXILES|16|184|Force the Iron Gate|164|3850",
            "THE EXILES|17|186|Turn the Keeper's Scribes|166|4000",
            "THE EXILES|17|188|Burn the Ledger of Grudges|168|4090",
            "THE EXILES|17|190|Hold the Citadel Stair|170|4180",
            "THE EXILES|17|192|Unseat the Unsworn Council|172|4280",
            "THE EXILES|17|194|Break Caradine's Ring|174|4380",
            "THE EXILES|17|196|Rewrite the Oath|176|4500",

            "PRESTIGE|18|186|Pay Off the Highway Patrol|151|7900|1",
            "PRESTIGE|18|192|Raid the Evidence Lockup|155|8450|2",
            "PRESTIGE|18|198|Blackmail the Governor's Aide|159|9040|3",
            "PRESTIGE|18|204|Buy Off the Port Commissioner|164|9720|4",
            "PRESTIGE|18|210|Steal the Senator's Private Files|168|10390|5",
            "PRESTIGE|18|216|Bribe the Election Board|172|11090|6",
        };

        public static int CityIndex(string city)
        {
            string k = Parse.Key(city);
            for (int i = 0; i < Cities.Length; i++)
                if (k.StartsWith(Parse.Key(Cities[i])))
                {

                    if (i == PrestigeCity && k.Length > Parse.Key(Cities[i]).Length + 1) return -1;
                    return i;
                }
            return -1;
        }

        public static bool InCityLevels(string city, int level)
        {
            int ci = CityIndex(city);
            if (ci < 0 || level <= 0) return false;
            return level >= CityLevels[ci] && (ci + 1 < CityLevels.Length ? level < CityLevels[ci + 1] : level <= 999);
        }

        public static List<JobInfo> LoadCatalog(string file)
        {
            var list = new List<JobInfo>();
            foreach (var row in DefaultJobs)
            {
                var p = row.Split('|');
                list.Add(new JobInfo { City = p[0], Tier = ToInt(p[1]), TierLevel = ToInt(p[2]), Name = p[3], Cost = ToInt(p[4]), Xp = ToInt(p[5]), Order = list.Count,
                                       Prestige = p.Length > 6 ? ToInt(p[6]) : 0 });
            }
            var taken = new HashSet<JobInfo>();
            foreach (var row in File.Exists(file) ? File.ReadAllLines(file) : new string[0])
            {
                var p = row.Split('|');
                if (p.Length < 6) continue;
                int ci = CityIndex(p[0]);
                string key = Parse.Key(p[3]);
                var j = list.Where(x => CityIndex(x.City) == ci && !taken.Contains(x) && NameNear(p[3], x))
                            .OrderBy(x => View.Distance(key, Parse.Key(x.Name))).FirstOrDefault();
                if (j == null) continue;
                taken.Add(j);
                int cost = ToInt(p[4]), xp = ToInt(p[5]);

                j.CostSeen = p.Length > 10 ? p[10] == "1" : cost > 0 && cost != j.Cost;
                if (cost > 0) j.Cost = cost;
                if (xp > 0 && Math.Abs(xp - j.Xp) * 10 <= j.Xp * 3) j.Xp = xp;
                if (p.Length >= 9) { j.MasteryRank = ToInt(p[6]); j.MasteryCur = ToInt(p[7]); j.MasteryGoal = ToInt(p[8]); }
            }
            return list;
        }

        public static bool NameNear(string text, JobInfo j)
        {
            return View.Distance(Parse.Key(text), Parse.Key(j.Name)) <= Math.Max(2, j.Name.Length / 7);
        }

        public static List<JobInfo> Copies(List<JobInfo> list)
        {
            var city = list.Select(j => CityIndex(j.City)).ToList();
            var copies = new List<JobInfo>();
            for (int i = 0; i < list.Count; i++)
                for (int k = 0; k < list.Count; k++)
                    if (city[k] >= 0 && city[k] < city[i] && !Game.CostOff(list[i].Cost, list[k].Cost) && NameNear(list[i].Name, list[k]))
                    {
                        copies.Add(list[i]);
                        break;
                    }
            return copies;
        }

        public static void SaveCatalog(string file, List<JobInfo> list)
        {
            var sb = new StringBuilder();
            foreach (var j in list)
                sb.AppendLine(string.Join("|", new[] { j.City, j.Tier.ToString(), j.TierLevel.ToString(), j.Name, j.Cost.ToString(), j.Xp.ToString(),
                    j.MasteryRank.ToString(), j.MasteryCur.ToString(), j.MasteryGoal.ToString(), j.Unseen.ToString(), j.CostSeen ? "1" : "0" }));

            string tmp = file + ".tmp";
            File.WriteAllText(tmp, sb.ToString());
            if (File.Exists(file)) File.Replace(tmp, file, null);
            else File.Move(tmp, file);
        }

        public static void Renumber(List<JobInfo> list)
        {
            list.Sort((a, b) =>
            {
                int c = CityIndex(a.City).CompareTo(CityIndex(b.City));
                if (c == 0) c = a.Tier.CompareTo(b.Tier);
                if (c == 0) c = a.TierLevel.CompareTo(b.TierLevel);
                if (c == 0) c = a.Order.CompareTo(b.Order);
                return c;
            });
            for (int i = 0; i < list.Count; i++) list[i].Order = i;
        }

        static int ToInt(string s)
        {
            int v;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : -1;
        }
    }
}
