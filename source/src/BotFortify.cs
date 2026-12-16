using System;

namespace IdleMafiaBot
{

    sealed partial class Bot
    {
        DateTime nextFortify, nextFortifyGold;

        int fortifyJobsStep;
        int fortifyJobsSpent = 0, fortifyJobsLast = -1;

        string fortifyAccount;

        bool FortifyPicked() { return FortifyPicked(S); }

        internal static bool FortifyPicked(Settings s) { return (s.FortifyCity ?? "").Trim().Length > 0 && (s.FortifyDistrict ?? "").Trim().Length > 0; }

        void FortifyAccount()
        {
            string who = S.Account ?? "";
            if (fortifyAccount == who) return;
            if (fortifyAccount != null) { nextFortify = nextFortifyGold = DateTime.MinValue; fortifyJobsStep = 0; fortifyJobsSpent = 0; fortifyJobsLast = -1; }
            fortifyAccount = who;
        }

        int FortifyFullAt(Header h)
        {
            if (S.Jobs)
            {
                var job = PickJob(h);

                if (job != null && job.Cost > 0) return Math.Min(h.EnergyMax, Math.Max(job.Cost, h.EnergyMax - 2 * job.Cost));
            }
            return h.EnergyMax;
        }

        void FortifyTurns(Header h)
        {
            if (fortifyJobsStep == 0 || h == null || h.Energy < 0) return;
            if (!S.Jobs) { fortifyJobsStep = 0; return; }
            if (h.EnergyMax <= 0) return;
            int fullAt = FortifyFullAt(h);
            bool full = h.Energy >= fullAt;
            if (fortifyJobsStep == 3)
            {

                if (fortifyJobsLast >= 0 && h.Energy < fortifyJobsLast) fortifyJobsSpent += fortifyJobsLast - h.Energy;
                fortifyJobsLast = h.Energy;
                if (h.Energy < h.EnergyMax / 2 || fortifyJobsSpent >= fullAt) { fortifyJobsStep = 0; fortifyJobsSpent = 0; fortifyJobsLast = -1; return; }
            }
            if (!full) { if (fortifyJobsStep == 1) fortifyJobsStep = 2; }
            else if (!Can(Tab.Jobs) || !JobReady(h)) fortifyJobsStep = 0;
            else if (fortifyJobsStep == 2) { fortifyJobsStep = 3; fortifyJobsSpent = 0; fortifyJobsLast = h.Energy; }
        }

        int FortifyEnergyNow(Header h)
        {
            if (S.FortifyEnergy <= 0 || h == null || h.Energy < 0) return 0;
            int give;
            if (S.FortifyEnergy >= 100) give = h.Energy;
            else
            {
                FortifyTurns(h);
                give = fortifyJobsStep == 0 && h.EnergyMax > 0 && h.Energy >= FortifyFullAt(h) ? h.Energy : 0;
            }
            return give >= 10 ? give : 0;
        }

        bool FortifyDue(Header h, DateTime now)
        {
            FortifyAccount();
            if (!S.Fortify || !FortifyPicked()) return false;
            if (S.FortifyEnergy > 0 && S.FortifyEnergy < 100) FortifyTurns(h);
            if (now < nextFortify || !Can(Tab.Territory) || TutorialOn) return false;
            return FortifyEnergyNow(h) > 0 || (S.FortifyGold && now >= nextFortifyGold);
        }

        void DoFortify(Header h)
        {
            FortifyAccount();
            var now = DateTime.UtcNow;
            nextFortify = now.AddMinutes(15);
            int energy = FortifyEnergyNow(h);
            bool gold = S.FortifyGold && now >= nextFortifyGold;
            if (energy <= 0 && !gold) { Neutral(); return; }
            string where = S.FortifyDistrict.Trim() + " (" + S.FortifyCity.Trim() + ")";
            var r = game.Fortify(S.FortifyCity.Trim(), S.FortifyDistrict.Trim(), S.FortifyWhat, energy, gold);
            if (gold) nextFortifyGold = now.AddHours(3);
            if (r.NotOurs)
            {
                SayOnce("fortify not ours " + where, "Fortify: " + where + " isn't one of your family's districts - again in 3 hours");
                nextFortify = nextFortifyGold = now.AddHours(3);
                return;
            }
            if (r.Energy > 0)
            {
                energyRegen.Forget();
                if (S.FortifyEnergy < 100) { fortifyJobsStep = 1; fortifyJobsSpent = 0; fortifyJobsLast = -1; }

                if (last != null && last.Energy >= 0) last.Energy = Math.Max(0, last.Energy - r.Energy);
            }
            if (r.Energy > 0 || r.Gold > 0)
                Log("Fortify: " + where + " got " + (r.Energy > 0 ? r.Energy + " energy" : "") + (r.Energy > 0 && r.Gold > 0 ? " and " : "") + (r.Gold > 0 ? r.Gold + " gold bar" + (r.Gold == 1 ? "" : "s") : ""));
            if (r.Failed) { nextFortify = now.AddMinutes(30); return; }

            if (energy > 0 && r.Energy == 0 && r.EnergyFull)
            {
                SayOnce("fortify energy full " + where, "Fortify: every fortification of " + where + " has the energy for its next level - it needs gold bars; again in 3 hours");
                nextFortify = now.AddHours(3);
            }
        }
    }
}
