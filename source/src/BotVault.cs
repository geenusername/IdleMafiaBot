using System;
using System.Globalization;

namespace IdleMafiaBot
{

    sealed partial class Bot
    {
        DateTime nextVault;
        string vaultAccount;
        string vaultFor;

        static readonly CultureInfo VaultIc = CultureInfo.InvariantCulture;

        internal static DateTime VaultPeriodStart(DateTime utc, VaultEvery every)
        {
            var d = utc.Date;
            return every == VaultEvery.Week ? d.AddDays(-(((int)d.DayOfWeek + 6) % 7)) : d;
        }

        internal static DateTime VaultPeriodEnd(DateTime start, VaultEvery every) { return start.AddDays(every == VaultEvery.Week ? 7 : 1); }

        internal static string VaultKey(DateTime utc, VaultEvery every)
        {
            return (every == VaultEvery.Week ? "W" : "D") + VaultPeriodStart(utc, every).ToString("yyyy-MM-dd", VaultIc);
        }

        internal static void VaultGivenNow(string given, DateTime utc, VaultEvery every, out long cash, out long gold)
        {
            cash = gold = 0;
            var p = (given ?? "").Split('|');
            if (p.Length < 3 || p[0].Length != 11 || (p[0][0] != 'D' && p[0][0] != 'W')) return;
            DateTime start;
            if (!DateTime.TryParseExact(p[0].Substring(1), "yyyy-MM-dd", VaultIc, DateTimeStyles.None, out start)) return;
            var kept = p[0][0] == 'W' ? VaultEvery.Week : VaultEvery.Day;
            DateTime from = VaultPeriodStart(utc, every), to = VaultPeriodEnd(from, every);
            bool counts;
            if (kept == every) counts = start == from;
            else if (kept == VaultEvery.Day) counts = start >= from && start < to;
            else
            {
                DateTime last;
                counts = p.Length > 3 && DateTime.TryParseExact(p[3], "yyyy-MM-dd", VaultIc, DateTimeStyles.None, out last) && last == from;
            }
            if (!counts) return;
            long c, g;
            if (long.TryParse(p[1], NumberStyles.Integer, VaultIc, out c) && c > 0) cash = c;
            if (long.TryParse(p[2], NumberStyles.Integer, VaultIc, out g) && g > 0) gold = g;
        }

        internal static string VaultGivenWith(string given, DateTime utc, VaultEvery every, long cashAdd, long goldAdd)
        {
            long c, g;
            VaultGivenNow(given, utc, every, out c, out g);
            return VaultKey(utc, every) + "|" + (c + Math.Max(0, cashAdd)).ToString(VaultIc) + "|" + (g + Math.Max(0, goldAdd)).ToString(VaultIc) + "|" + utc.Date.ToString("yyyy-MM-dd", VaultIc);
        }

        internal static void VaultLeft(Settings s, DateTime utc, out long cash, out long gold)
        {
            long c, g;
            VaultGivenNow(s.VaultGiven, utc, s.VaultPer, out c, out g);
            cash = Math.Max(0, Math.Max(0, s.VaultCash) - c);
            gold = Math.Max(0, Math.Max(0, (long)s.VaultGold) - g);
        }

        void VaultAccount()
        {
            string who = S.Account ?? "", what = S.VaultCash + "|" + S.VaultGold + "|" + S.VaultPer;
            if (vaultAccount == who && vaultFor == what) return;
            if (vaultAccount != null) nextVault = DateTime.MinValue;
            vaultAccount = who;
            vaultFor = what;
        }

        bool VaultDue(DateTime now)
        {
            VaultAccount();
            if (!S.VaultDonate || now < nextVault || !Can(Tab.Family) || TutorialOn) return false;
            long c, g;
            VaultLeft(S, now, out c, out g);
            return c > 0 || g > 0;
        }

        static string GoldBars(long n) { return n + " gold bar" + (n == 1 ? "" : "s"); }

        void DoVault()
        {
            VaultAccount();
            var now = DateTime.UtcNow;
            nextVault = now.AddMinutes(30);
            DateTime nextPeriod = VaultPeriodEnd(VaultPeriodStart(now, S.VaultPer), S.VaultPer).AddMinutes(2);
            long cashLeft, goldLeft;
            VaultLeft(S, now, out cashLeft, out goldLeft);
            if (cashLeft <= 0 && goldLeft <= 0) { nextVault = nextPeriod; Neutral(); return; }
            string period = S.VaultPer == VaultEvery.Week ? "this week" : "today";

            bool cashNow = cashLeft > 0;
            if (cashNow)
            {
                double cash = CashFor(cashLeft);
                if (cash >= 0 && cash < cashLeft && WithdrawFor(cashLeft, true)) cash = CashFor(cashLeft);
                if (cash < 0 || cash < cashLeft)
                {
                    SayOnce("vault short " + VaultKey(now, S.VaultPer) + " " + cashLeft, "Family vault: " + M(cashLeft) + " to give " + period + ", but "
                        + (cash < 0 ? "the cash on hand didn't read" : "only " + M(cash) + " is on hand" + (CanWithdraw() ? " and the bank can't make up the rest" : " (Bank my cash is off, so the bank isn't used)"))
                        + " - again every hour");
                    cashNow = false;
                }
            }
            if (!cashNow && goldLeft <= 0) { nextVault = now.AddHours(1); Neutral(); return; }
            if (!FamilyOpen("OVERVIEW", ref nextVault)) { if (family.NotInFamily) nextVault = now.AddHours(6); return; }
            bool ok = true;
            if (cashNow) ok = GiveToVault(false, cashLeft, now);
            if (ok && goldLeft > 0) ok = GiveToVault(true, goldLeft, now);
            if (!ok) return;
            VaultLeft(S, now, out cashLeft, out goldLeft);
            nextVault = cashLeft <= 0 && goldLeft <= 0 ? nextPeriod : now.AddHours(1);
        }

        bool GiveToVault(bool gold, long amount, DateTime now)
        {
            string what = gold ? GoldBars(amount) : M(amount);
            string before = S.VaultGiven ?? "";
            var r = game.DonateVault(gold, amount, () =>
            {
                S.VaultGiven = VaultGivenWith(before, now, S.VaultPer, gold ? 0 : amount, gold ? amount : 0);
                SaveSettings();
            });
            if (!r.Pressed)
            {
                Log("Family vault: " + what + " not given - " + r.Why + " (again in 30 minutes)");
                nextVault = now.AddMinutes(30);
                return false;
            }
            if (r.Refused)
            {

                S.VaultGiven = before;
                SaveSettings();
                Log("Family vault: the game refused " + what + " (\"" + r.Toast + "\") - again in an hour");
                game.Snapshot("family vault donate refused", 60);
                nextVault = now.AddHours(1);
                return false;
            }
            if (r.NotTaken)
            {

                S.VaultGiven = before;
                SaveSettings();
                Log("Family vault: DONATE pressed for " + what + ", but nothing was taken (" + r.Proof + ") - not counted, again in 30 minutes");
                game.Snapshot("family vault donate not taken", 60);
                nextVault = now.AddMinutes(30);
                return false;
            }
            long c, g;
            VaultGivenNow(S.VaultGiven, now, S.VaultPer, out c, out g);
            string sofar = (S.VaultPer == VaultEvery.Week ? "this week's " : "today's ") + (gold ? g + " of " + GoldBars(S.VaultGold) : M(c) + " of " + M(S.VaultCash));
            if (r.Confirmed)
            {
                Log("Family vault: donated " + what + " (" + sofar + ")");
                SnapshotOnce("family vault donated");
                return true;
            }
            Log("Family vault: DONATE pressed for " + what + ", but nothing confirmed it" + (r.Proof.Length > 0 ? " (" + r.Proof + ")" : "") + " - counted as given, so it's never given twice ("
                + sofar + "); the vault waits an hour");
            game.Snapshot("family vault donate unconfirmed", 60);
            nextVault = now.AddHours(1);
            return false;
        }
    }
}
