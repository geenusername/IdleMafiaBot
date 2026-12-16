using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;

namespace IdleMafiaBot
{

    sealed class ShipmentNote
    {

        public bool Incoming;

        public int Minutes = -1;

        public string Item = "";

        public string District = "";

        public string Name, City;

        public int Rarity = -1;

        public int Tier { get { int i = City == null ? -1 : Array.IndexOf(Districts.Cities, City); return i < 0 ? -1 : i + 1; } }

        public string Place { get { return Name != null ? Name + " in " + City + " (Tier " + Tier + ")" : District; } }
    }

    sealed partial class Game
    {

        public Action<string, Func<byte[]>> ShipmentSeen;

        void NoteShipment(Frame f, string text, Rectangle box)
        {
            var h = ShipmentSeen;
            if (h == null || text == null || !IsShipmentWords(Parse.Key(text))) return;
            Func<byte[]> shot = null;
            if (!box.IsEmpty) shot = () => { using (var b = Crop(f, box)) return Discord.Jpg(b); };
            try { h(text, shot); }
            catch (Exception e) { log("Shipment ping failed: " + e.Message); }
        }

        static readonly Regex ShipTitle = new Regex(@"SH[I1l|]PMENTS?\s*(?:(INB[O0]UND)|(ARR[I1l|]VES?)\s*(?:[I1l|]N\s*)?(\S{1,3}?)?\s*M[I1l|]NUTES?|(SE[I1l|]ZED))", RegexOptions.IgnoreCase);
        static readonly Regex ShipHold = new Regex(@"\bH[o0][lI1|]d\b", RegexOptions.IgnoreCase);
        static readonly Regex ShipWhen = new Regex(@"\s+(?:w|vv)hen\b|\s+the\s+timer\b|\.", RegexOptions.IgnoreCase);

        static readonly Regex ShipMarks = new Regex(@"^(?:(?:[xX×oO0@©®Øø⊘/|.,;:'""*•\-]|\W{1,2})\s+)+");

        internal static ShipmentNote ReadShipment(string text)
        {
            if (text == null || !IsShipmentWords(Parse.Key(text))) return null;
            string t = Regex.Replace(text.Replace(" / ", " "), @"\s+", " ").Trim();
            var n = new ShipmentNote();
            var m = ShipTitle.Match(t);
            string rest = t;
            if (m.Success)
            {
                n.Incoming = m.Groups[1].Success || m.Groups[2].Success;
                if (m.Groups[3].Success)
                {
                    string d = Regex.Replace(m.Groups[3].Value, "[Ss]", "5");
                    d = Regex.Replace(d, "[Oo]", "0");
                    d = Regex.Replace(d, "[Il|]", "1");
                    int min;
                    if (int.TryParse(d, out min) && min >= 0 && min <= 120) n.Minutes = min;
                }
                rest = t.Substring(m.Index + m.Length);
            }
            var hold = ShipHold.Match(rest);
            string item = hold.Success ? rest.Substring(0, hold.Index) : rest;
            n.Item = ShipMarks.Replace(item.Trim() + " ", "").Trim();
            n.Item = Regex.Replace(n.Item, @"(\s+[xX×])+$", "").Trim();
            if (!hold.Success && n.Item.Length > 60) n.Item = n.Item.Substring(0, 60).Trim() + "...";
            if (hold.Success)
            {
                string after = rest.Substring(hold.Index + hold.Length);
                var w = ShipWhen.Match(after);
                n.District = (w.Success ? after.Substring(0, w.Index) : after).Trim().Trim('.', ',', '-', ' ');
                if (n.District.Length > 40) n.District = "";
                string city, name;
                int no;
                if (n.District.Length > 0 && MatchDistrict(n.District, out city, out no, out name)) { n.City = city; n.Name = name; }
            }
            var r = Regex.Match(n.Item, @"\(([^()]{3,12})\)");
            if (r.Success)
            {
                string k = Parse.Key(r.Groups[1].Value);
                for (int i = 0; i < Rarities.Length; i++)
                    if (k == Rarities[i] || k.Length >= 4 && View.Distance(k, Rarities[i]) <= 1) { n.Rarity = i; break; }
            }
            return n;
        }
    }

    sealed partial class Bot
    {

        readonly List<Tuple<string, string, DateTime>> shipmentsPinged = new List<Tuple<string, string, DateTime>>();
        static readonly TimeSpan ShipmentAgain = TimeSpan.FromMinutes(30);

        void ShipmentPing(string text, Func<byte[]> shot)
        {
            var n = Game.ReadShipment(text);
            if (n == null || !n.Incoming) return;
            if (!ShipmentNew(shipmentsPinged, n, DateTime.UtcNow)) return;
            Log("Territory: shipment incoming - " + (n.Item.Length > 0 ? n.Item : "an item (unread)") + " at "
                + (n.Place.Length > 0 ? n.Place : "a district (unread)") + (Discord.On(Ping.Shipment) ? " (a Discord message)" : ""));
            int color = n.Rarity >= 0 ? Discord.RarityColors[Math.Min(n.Rarity, Discord.RarityColors.Length - 1)] : Discord.Gold;
            Discord.Post(Ping.Shipment, ShipmentTitle, ShipmentText(n), shot, color, true);
        }

        internal const string ShipmentTitle = "\U0001F4E6 Shipment incoming";

        internal static bool ShipmentNew(List<Tuple<string, string, DateTime>> said, ShipmentNote n, DateTime now)
        {
            said.RemoveAll(x => now - x.Item3 >= ShipmentAgain);
            string d = Parse.Key(n.Name ?? n.District), i = Parse.Key(n.Item);
            foreach (var x in said)
            {
                bool sameDistrict = d.Length == 0 || x.Item1.Length == 0 || d == x.Item1 || d.Length >= 6 && View.Distance(d, x.Item1) <= 2;
                bool sameItem = i.Length == 0 || x.Item2.Length == 0 || i == x.Item2 || i.Length >= 6 && View.Distance(i, x.Item2) <= 3;
                if (sameDistrict && sameItem) return false;
            }
            said.Add(Tuple.Create(d, i, now));
            return true;
        }

        internal static string ShipmentText(ShipmentNote n)
        {
            var lines = new List<string>();
            lines.Add(n.Item.Length > 0 ? "**" + n.Item + "**" : "A shipment is on its way.");
            if (n.Place.Length > 0) lines.Add(n.Place);
            string hold = n.Place.Length > 0 ? "Hold the district to seize it." : "Hold the district in the picture to seize it.";
            lines.Add(n.Minutes > 0 ? "Arrives in " + n.Minutes + (n.Minutes == 1 ? " minute. " : " minutes. ") + hold : hold);
            return string.Join("\n", lines).Replace(":", "").Replace(";", ",");
        }
    }
}
