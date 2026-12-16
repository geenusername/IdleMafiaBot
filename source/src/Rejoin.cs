using System;

namespace IdleMafiaBot
{

    sealed class Rejoiner
    {

        public enum Step { Wait, Reconnect, Leave, Launch, Dismiss, MenuLeave }

        enum Phase { None, Pending, Reconnected, Left, Launched, Retry, HandsOff, Dismissed }

        public static readonly TimeSpan OursWithin = TimeSpan.FromMinutes(10);
        public static readonly TimeSpan Settle = TimeSpan.FromSeconds(15);
        public static readonly TimeSpan ReconnectWait = TimeSpan.FromMinutes(3);
        public static readonly TimeSpan LeaveWait = TimeSpan.FromSeconds(20);
        public static readonly TimeSpan LaunchWait = TimeSpan.FromMinutes(4);
        public static readonly TimeSpan Pause = TimeSpan.FromMinutes(30);
        static readonly int[] BackoffMinutes = { 1, 3, 10 };
        public const int MaxTries = 4, ReconnectTries = 2;
        public static readonly TimeSpan DeadWithin = TimeSpan.FromMinutes(30);
        public const int DeadTabFails = 3;
        public static readonly TimeSpan DeadBarsFor = TimeSpan.FromMinutes(10);

        public const int KeepAliveMinutes = 15;

        public bool InTurns;

        Phase phase;
        DateTime at, next = DateTime.MinValue, since = DateTime.MinValue, lastGood = DateTime.MinValue;
        DateTime otherSince = DateTime.MinValue;
        DateTime teleportOkAt = DateTime.MinValue;
        bool deadSaid;
        int tries;
        bool windowUp;
        bool mayRelaunch;
        bool alone;
        bool kept;
        string held, offStatus;

        public bool LeftToYou { get { return phase == Phase.HandsOff || alone || kept; } }

        public string Note;

        public string Status { get; private set; }

        public bool Busy { get { return phase == Phase.Reconnected || phase == Phase.Left || phase == Phase.Launched || phase == Phase.Dismissed; } }

        public bool Active { get { return phase != Phase.None; } }

        public static bool KeepAliveDue(DateTime now, DateTime lastInput)
        {
            return now - lastInput >= TimeSpan.FromMinutes(KeepAliveMinutes);
        }

        public void Playing(DateTime now)
        {
            if (phase == Phase.None) lastGood = now;
        }

        public void Readable(DateTime now)
        {
            windowUp = true;
            kept = false;
            lastGood = now;
            mayRelaunch = true;
            Status = null;
            held = null;
            alone = false;
            if (phase == Phase.None) return;
            if (phase == Phase.Dismissed) { Note = "Roblox's window is closed - the game plays on"; teleportOkAt = now; deadSaid = false; }
            else if (phase != Phase.HandsOff)
                Note = "Back in the game" + (since != DateTime.MinValue ? " after " + Minutes(now - since) : "");
            Reset();
        }

        public Step DeadAfterTeleport(DateTime now, int tabFails, DateTime failsSince, bool rejoinOn, DateTime barsSameSince = default(DateTime))
        {
            if (teleportOkAt == DateTime.MinValue || phase != Phase.None || !rejoinOn) return Step.Wait;
            if (now - teleportOkAt > DeadWithin) { teleportOkAt = DateTime.MinValue; return Step.Wait; }
            bool tabs = tabFails >= DeadTabFails && failsSince >= teleportOkAt;

            bool bars = barsSameSince != DateTime.MinValue && now - (barsSameSince > teleportOkAt ? barsSameSince : teleportOkAt) >= DeadBarsFor;
            if (!tabs && !bars) return Step.Wait;
            if (!deadSaid) Note = (tabs ? "Nothing opened since Roblox's Teleport Failed window (" + tabFails + " tabs in a row)"
                                        : "The bars haven't moved since Roblox's Teleport Failed window (" + Minutes(now - barsSameSince) + ")")
                                + " - the game lost its server: leaving it through Roblox's menu, to start it again";
            deadSaid = true;
            return Step.MenuLeave;
        }

        public Step BarsStill(DateTime now, bool rejoinOn, DateTime barsSameSince)
        {
            if (phase != Phase.None || !rejoinOn || barsSameSince == DateTime.MinValue || now < stillOffUntil) return Step.Wait;

            if (barsSameSince == stillLeft) { stillOffUntil = now + StillOff; stillLeft = DateTime.MinValue; return Step.Wait; }
            if (now - barsSameSince < DeadBarsFor) return Step.Wait;
            if (stillPending != barsSameSince) Note = "The bars haven't moved in " + Minutes(now - barsSameSince) + " with one below its max - the game "
                                                    + "stopped answering: leaving it through Roblox's menu, to start it again";
            stillPending = barsSameSince;
            return Step.MenuLeave;
        }

        DateTime stillPending = DateTime.MinValue;
        DateTime stillLeft = DateTime.MinValue;
        DateTime stillOffUntil = DateTime.MinValue;
        public static readonly TimeSpan StillOff = TimeSpan.FromHours(6);

        public Step OnDialog(DateTime now, Game.Disconnect d, bool rejoinOn, bool robloxUsed = false, TimeSpan otherWait = default(TimeSpan))
        {
            windowUp = true;
            kept = false;
            alone = false;
            if (phase == Phase.HandsOff) { Status = offStatus; return Step.Wait; }
            if (robloxUsed) return Yours();
            if (phase == Phase.None)
            {

                alone = now - lastGood > (InTurns ? TimeSpan.FromMinutes(60) : OursWithin);
                if (alone)
                    return d.Teleport ? Hold("Roblox shows its Teleport Failed window - press Ok in Roblox",
                                             "Roblox's Teleport Failed window wasn't the bot's (up before it started, or in another game) - leaving it to you")
                                      : Hold("Roblox shows its Disconnected window - press Reconnect or Leave in Roblox",
                                             "The Disconnected window wasn't the bot's (up before it started, or in another game) - leaving it to you");
                phase = Phase.Pending;
            }
            if (d.OtherDevice && (otherWait <= TimeSpan.Zero || !rejoinOn))
                return Off("Your account joined the game on another device - leaving Roblox alone",
                           "Not rejoining: your account joined the game on another device");
            if (d.OtherDevice)
            {

                bool tried = phase == Phase.Reconnected || phase == Phase.Left || phase == Phase.Launched || phase == Phase.Retry;
                if (tried && now - at < Settle) return Hold("Roblox disconnected the game - getting back in...", null);
                if (otherSince == DateTime.MinValue || tried)
                {
                    otherSince = now;
                    tries = 0;
                    next = since = DateTime.MinValue;
                    phase = Phase.Pending;
                }
                var back = otherSince + otherWait;
                if (now < back)
                {
                    alone = true;
                    string when = back.ToLocalTime().ToString("HH:mm");
                    return Hold("Your account joined the game on another device - the bot rejoins at " + when,
                                "Your account joined the game on another device - the bot waits " + Minutes(otherWait) + " and rejoins at " + when + " (Settings)");
                }
            }
            if (d.Kicked) return Off("Roblox says you were kicked - press Leave, then start the game yourself",
                                     "Not rejoining after a kick - leaving it to you");
            if (SwitchedOff(rejoinOn)) return Hold("Roblox disconnected the game - rejoining is switched off (Settings)", "Rejoining is switched off - leaving it to you");

            string other = RobloxWindow.OtherWindow();
            if (other != null) return Hold("Roblox opened its own \"" + other + "\" window. Only you can do this Roblox check. Join the game once with this account on a phone or another PC, then restart Roblox here",
                                           "Roblox opened its own \"" + other + "\" window beside the Disconnected one. Only you can do this Roblox check. Join the game once with this account on a phone or another PC, then restart Roblox here");

            if (d.Foreign) return Hold("Roblox shows a window the bot can't read - set Roblox's language to English so it can rejoin by itself",
                                       "Roblox shows a window the bot can't read (not in English) - set Roblox to English so it can rejoin by itself");
            if (since == DateTime.MinValue) since = now;
            if (phase == Phase.Reconnected || phase == Phase.Left || phase == Phase.Launched || phase == Phase.Dismissed)
            {
                if (now - at < Settle) return Hold(phase == Phase.Dismissed ? "Closing Roblox's Teleport Failed window..." : "Roblox disconnected the game - getting back in...", null);
                Failed(now);
            }
            if (now < next) return Hold((d.Teleport ? "Roblox's Teleport Failed window - " : "Roblox disconnected the game - ") + NextTry(), null);
            held = null;

            if (d.Teleport && d.Ok != null) return Step.Dismiss;

            if (InTurns)
            {
                if (d.Reconnect != null) return Step.Reconnect;
                return Hold("Roblox disconnected the game - its window has no Reconnect, so join again yourself",
                            "Roblox's window has no Reconnect button. With several accounts open the bot doesn't start Roblox again - join again with this account yourself");
            }
            if (pressFails >= 3) { pressFails = 0; return Step.MenuLeave; }
            if (d.Reconnect != null && tries < ReconnectTries) return Step.Reconnect;
            if (d.Leave != null) return Step.Leave;

            if (d.Cancel != null) return Step.Leave;
            if (d.Reconnect != null) return Step.Reconnect;

            return Hold("Roblox disconnected the game - can't read its Reconnect or Leave button", "Roblox's Disconnected window is up, but its Reconnect and Leave buttons didn't read - looking again");
        }

        public Step OnUnreadable(DateTime now, bool rejoinOn, bool robloxUsed = false)
        {
            windowUp = true;
            kept = false;
            if (robloxUsed && phase != Phase.None && phase != Phase.HandsOff) Yours();
            if (phase == Phase.None || phase == Phase.Pending) { Status = null; return Step.Wait; }
            if (phase == Phase.HandsOff) return Step.Wait;
            if (SwitchedOff(rejoinOn)) return Step.Wait;
            if (InTurns)
            {
                if ((phase == Phase.Reconnected || phase == Phase.Dismissed) && now - at >= ReconnectWait) Failed(now);
                if (phase == Phase.Retry) { alone = true; return Hold("Not back in the game after Reconnect - join again with this account yourself",
                                                                      "Not back in the game after Reconnect. With several accounts open the bot doesn't start Roblox again - join again with this account yourself"); }
                return Hold("Roblox disconnected the game - reconnecting...", null);
            }
            switch (phase)
            {
                case Phase.Reconnected:
                case Phase.Dismissed:
                    if (now - at < ReconnectWait) return Hold("Roblox disconnected the game - reconnecting...", null);
                    Failed(now);
                    break;
                case Phase.Left:

                    if (now - at < LeaveWait) return Hold("Roblox disconnected the game - leaving it, to start it again...", null);
                    return Step.Launch;
                case Phase.Launched:
                    if (now - at < LaunchWait) return Hold("Starting Idle Mafia Game in Roblox...", null);
                    Failed(now);
                    break;
            }
            if (now < next) return Hold("Roblox disconnected the game - " + NextTry(), null);
            return Step.Launch;
        }

        public Step OnClosed(DateTime now, bool userTouched, bool rejoinOn, bool robloxUsed = false)
        {
            bool wasUp = windowUp;
            windowUp = false;
            if (phase == Phase.None)
            {
                Status = null;
                alone = false;

                if (rejoinOn && mayRelaunch && wasUp && !userTouched && !robloxUsed && now - lastGood <= OursWithin)
                {
                    phase = Phase.Retry;
                    since = now;
                    next = now;
                    Note = "Roblox closed by itself - starting the game again";
                    return Step.Launch;
                }

                if (!rejoinOn) kept = true;
                return Step.Wait;
            }

            if (phase == Phase.Pending || phase == Phase.HandsOff) { Reset(); mayRelaunch = false; kept = true; return Step.Wait; }
            if (robloxUsed) { Yours(); Status = null; kept = true; return Step.Wait; }
            if (SwitchedOff(rejoinOn)) { kept = true; return Step.Wait; }

            if (wasUp && userTouched && phase != Phase.Launched && (phase != Phase.Left || now - at > LeaveWait))
            {
                Reset();
                mayRelaunch = false;
                kept = true;
                Note = "Roblox was closed while you were at the PC - the bot won't start it again";
                return Step.Wait;
            }
            switch (phase)
            {
                case Phase.Left:
                    return Step.Launch;
                case Phase.Reconnected:
                case Phase.Dismissed:
                    Failed(now);
                    break;
                case Phase.Launched:
                    if (now - at < LaunchWait) return Hold("Starting Idle Mafia Game in Roblox...", null);
                    Failed(now);
                    break;
            }
            if (now < next) return Hold("Roblox disconnected the game - " + NextTry(), null);
            return Step.Launch;
        }

        public void Took(Step step, DateTime now)
        {
            if (step == Step.Wait) return;
            if (step != Step.Launch || phase != Phase.Left) tries++;
            pressFails = 0;
            if (step == Step.MenuLeave) { teleportOkAt = DateTime.MinValue; stillLeft = stillPending; }
            phase = step == Step.Reconnect ? Phase.Reconnected : step == Step.Leave || step == Step.MenuLeave ? Phase.Left : step == Step.Dismiss ? Phase.Dismissed : Phase.Launched;
            at = now;
            held = null;
            alone = false;
            kept = false;
            if (since == DateTime.MinValue) since = now;
        }

        int pressFails;

        public void PressFailed(DateTime now)
        {
            tries++;
            pressFails++;
            if (since == DateTime.MinValue) since = now;
            Failed(now);
        }

        public void Failed(DateTime now)
        {
            if (tries >= MaxTries)
            {
                Note = "Couldn't get back into the game after " + tries + " tries - trying again in " + (int)Pause.TotalMinutes + " minutes";
                tries = 0;
                next = now + Pause;
            }
            else
            {
                next = now + TimeSpan.FromMinutes(BackoffMinutes[Math.Max(0, Math.Min(BackoffMinutes.Length - 1, tries - 1))]);
                Note = (phase == Phase.Dismissed ? "Roblox's Teleport Failed window is still up - " : "Not back in the game yet - ") + NextTry();
            }
            phase = Phase.Retry;
        }

        void Reset()
        {
            phase = Phase.None;
            tries = 0;
            pressFails = 0;
            next = since = otherSince = DateTime.MinValue;
            Status = null;
            held = null;
            alone = false;
        }

        Step Yours()
        {
            mayRelaunch = false;
            if (phase != Phase.None && phase != Phase.HandsOff) Reset();
            alone = true;
            return Hold("Roblox disconnected the game - you're using Roblox, so it's left to you", "You're using Roblox - leaving it to you");
        }

        Step Hold(string status, string note)
        {
            Status = status;
            if (note != null && held != note) Note = note;
            held = note ?? held;
            return Step.Wait;
        }

        Step Off(string status, string note)
        {
            Reset();
            mayRelaunch = false;
            phase = Phase.HandsOff;
            Status = offStatus = status;
            Note = note;
            return Step.Wait;
        }

        bool SwitchedOff(bool rejoinOn)
        {
            if (rejoinOn) return false;
            if (phase != Phase.None && phase != Phase.Pending && phase != Phase.HandsOff)
            {
                Reset();
                phase = Phase.Pending;
                Note = "Rejoining was switched off - leaving Roblox as it is";
            }
            alone = true;
            return true;
        }

        string NextTry() { return "next try at " + next.ToLocalTime().ToString("HH:mm"); }

        static string Minutes(TimeSpan t) { return t.TotalMinutes < 1.5 ? "a minute" : (int)Math.Round(t.TotalMinutes) + " minutes"; }
    }
}
