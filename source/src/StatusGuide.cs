using System;
using System.Linq;

namespace IdleMafiaBot
{

    static class StatusGuide
    {
        public const string Page = "https://afkmacro.com/idlemafia/wiki/status-messages/";

        public sealed class Entry
        {
            public readonly string Id, Name;
            internal readonly Func<string, bool> Says;
            public Entry(string id, string name, Func<string, bool> says) { Id = id; Name = name; Says = says; }

            public string Link { get { return Page + "#" + Id; } }
        }

        static bool Has(string s, params string[] words) { return words.Any(w => s.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0); }
        static bool Starts(string s, params string[] words) { return words.Any(w => s.StartsWith(w, StringComparison.OrdinalIgnoreCase)); }

        public static readonly Entry[] All =
        {
            new Entry("roblox-check", "Roblox check", s => Has(s, "roblox check", "\"Security\" window")),
            new Entry("game-language", "Game not in English", s => Has(s, "only reads it in English", "language to English", "Roblox to English")),
            new Entry("teleport-failed", "Teleport failed", s => Has(s, "Teleport Failed")),
            new Entry("other-device", "Joined on another device", s => Has(s, "another device")),
            new Entry("kicked", "Kicked", s => Has(s, "were kicked", "after a kick")),
            new Entry("game-frozen", "Game not answering", s => Has(s, "stopped answering", "bars haven't moved")),
            new Entry("disconnected", "Disconnected", s => Has(s, Game.Disconnected, "Not back in the game", "get back into the game", "Starting Idle Mafia Game")),
            new Entry("waiting-for-roblox", "Waiting for Roblox", s => Starts(s, "Waiting for Roblox") || Has(s, "Roblox window is closed", "Roblox isn't open")),
            new Entry("roblox-minimized", "Roblox minimized", s => Starts(s, "Roblox is minimized")),
            new Entry("roblox-front", "Can't bring Roblox forward", s => Has(s, "bring Roblox to the front")),
            new Entry("out-of-memory", "Out of memory", s => Has(s, "out of memory")),
            new Entry("title-bar", "Roblox title bar", s => Has(s, "title bar")),
            new Entry("game-unreadable", "Can't read the game", s => Starts(s, "Can't read the game", "Can't find the game's")),
            new Entry("round-stopped", "Round stopped", s => Starts(s, "Stopped this round")),
            new Entry("waiting-for-you", "Waiting for you", s => Starts(s, "Waiting until you stop using")),
            new Entry("bot-check", "Bot check", s => Has(s, "bot check")),
            new Entry("hospital", "In the hospital", s => Has(s, "hospital")),
            new Entry("keeps-failing", "Keeps failing", s => Has(s, " stuck since ")),
        };

        public static Entry Of(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            foreach (var e in All) if (e.Says(text)) return e;
            return null;
        }

        public static Entry Now(string state, string stuck)
        {
            return Of(state) ?? Of(stuck);
        }

        public static Entry ById(string id) { return All.FirstOrDefault(e => e.Id == id); }
    }
}
