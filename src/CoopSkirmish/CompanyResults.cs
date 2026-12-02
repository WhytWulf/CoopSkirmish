using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;

namespace CoopSkirmish
{
    /// <summary>Applies a finished co-op match to the local player's company (spec/12 section 8.3).</summary>
    internal static class CompanyResults
    {
        /// <summary>Contract difficulty of the current match, sent by the host with the start record.</summary>
        public static int MatchDifficulty { get; set; } = CampaignMissions.ContractDifficulty(Difficulty.Regular);

        /// <summary>What happened to the company in the last match, for the after-action screen.</summary>
        public static List<string> LastReport { get; set; }

        public static void Apply(Contract contract)
        {
            var company = CompanySession.Active;
            var deployed = company?.Deployed;
            if (deployed == null)
            {
                return;
            }
            company.Deployed = null;
            var report = new List<string>();
            LastReport = report;

            var result = contract.TheMissionResult;
            bool won = result == MissionResult.Victory;
            bool retreated = result == MissionResult.Retreat;
            bool goodFaith = contract.IsGoodFaithEffort;
            int difficulty = MatchDifficulty;
            double multiplier = contract.ContractTypeValue?.ContractRewardMultiplier ?? 1;
            if (multiplier <= 0)
            {
                multiplier = 1;
            }
            // A campaign contract (spec/21) pays what this player negotiated.
            var terms = company.Contract;
            company.Contract = null;
            if (terms != null)
            {
                difficulty = terms.Difficulty;
            }
            long value = terms != null ? terms.Value : CompanyEconomy.ContractValue(difficulty, multiplier, company.NextRoll() * 2 - 1);
            long pay = CompanyEconomy.MissionPay(value, won, goodFaith, terms?.CBillShare ?? CompanyEconomy.CBillShare);
            int xp = CompanyEconomy.MissionXp(difficulty, won, retreated, goodFaith);
            string mission = terms?.Title ?? contract.Override?.contractName ?? CampaignMissions.Labels[0];
            company.Funds += pay;
            report.Add($"{(won ? "Victory" : retreated ? "Retreated" : "Defeat")}: {pay:N0} C-bills, {xp} XP per pilot");
            if (terms != null)
            {
                report.Add(ApplyReputation(company, terms, won, goodFaith));
            }

            var record = new MissionRecord { Day = company.Day, Mission = mission, Result = result.ToString(), Pay = pay, Xp = xp };
            ApplyUnits(company, deployed, contract.PlayerUnitResults, xp, report);
            try
            {
                int lost = (contract.PlayerUnitResults ?? new List<UnitResult>()).Count(u => u.mech != null && u.mech.IsDestroyed);
                int potential = terms?.SalvagePotential ?? contract.Override?.salvagePotential ?? -1;
                int total = CompanyEconomy.SalvageCount(potential, result, lost, terms?.SalvageShare ?? CompanyEconomy.SalvageShare);
                var pool = CompanySalvage.BuildPool(UnityGameInstance.BattleTechGame.Combat);
                report.AddRange(CompanySalvage.Offer(company, mission, pool, total));
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            Finish(company, record, mission, $"{result}, {pay:N0} C-bills", report, terms == null);
        }

        private static string ApplyReputation(Company company, ContractTerms terms, bool won, bool goodFaith)
        {
            Reputation.Change(terms, won, goodFaith, out int employer, out int target);
            string Apply(string faction, int change)
            {
                int before = company.ReputationWith(faction);
                int after = Reputation.Clamp(before + change);
                company.Reputation[faction] = after;
                var standing = Reputation.Of(after);
                return $"{CampaignCatalog.FactionName(faction)} {(change >= 0 ? "+" : "")}{change} ({standing}"
                       + (standing != Reputation.Of(before) ? $", was {Reputation.Of(before)}" : "") + ")";
            }
            var parts = new List<string>();
            if (employer != 0 && terms.Employer != null)
            {
                parts.Add(Apply(terms.Employer, employer));
            }
            if (target != 0 && terms.Target != null)
            {
                parts.Add(Apply(terms.Target, target));
            }
            return parts.Count == 0 ? "Reputation unchanged" : "Reputation: " + string.Join(", ", parts.ToArray());
        }

        /// <summary>
        /// This machine's co-op match ended on a lost connection, so the result is unknown
        /// (spec/18 decision 9): half the victory pay, good-faith XP, kills and damage as they
        /// stood, and no salvage.
        /// </summary>
        public static void ApplyConnectionLost(CombatGameState combat)
        {
            var company = CompanySession.Active;
            var deployed = company?.Deployed;
            var contract = combat?.ActiveContract;
            if (deployed == null || contract == null || !CoopMatch.IsCoop(combat))
            {
                return;
            }
            company.Deployed = null;
            var report = new List<string>();
            LastReport = report;
            double multiplier = contract.ContractTypeValue?.ContractRewardMultiplier ?? 1;
            if (multiplier <= 0)
            {
                multiplier = 1;
            }
            var terms = company.Contract;
            company.Contract = null;
            int difficulty = terms?.Difficulty ?? MatchDifficulty;
            long value = terms != null ? terms.Value : CompanyEconomy.ContractValue(difficulty, multiplier, company.NextRoll() * 2 - 1);
            long pay = CompanyEconomy.MissionPay(value, true, true, terms?.CBillShare ?? CompanyEconomy.CBillShare) / 2;
            int xp = CompanyEconomy.MissionXp(difficulty, false, false, true);
            string mission = terms?.Title ?? contract.Override?.contractName ?? CampaignMissions.Labels[0];
            company.Funds += pay;
            report.Add($"Connection lost, result unknown: {pay:N0} C-bills (half pay), {xp} XP per pilot, no salvage");
            var units = new List<UnitResult>();
            foreach (var mech in combat.LocalPlayerTeam?.units?.OfType<Mech>() ?? Enumerable.Empty<Mech>())
            {
                units.Add(new UnitResult(mech.ToMechDef(), Pilot.MakeDumbClone(mech.pilot)));
            }
            var record = new MissionRecord { Day = company.Day, Mission = mission, Result = "ConnectionLost", Pay = pay, Xp = xp };
            ApplyUnits(company, deployed, units, xp, report);
            Finish(company, record, mission, $"connection lost, {pay:N0} C-bills", report, terms == null);
            NetLog.Event($"Company: match ended on a lost connection; {pay:N0} C-bills and {xp} XP per pilot credited");
        }

        private static void ApplyUnits(Company company, Deployment deployed, List<UnitResult> results, int xp, List<string> report)
        {
            var seen = new HashSet<string>();
            foreach (var unit in results ?? new List<UnitResult>())
            {
                string mechUid = CompanyDefs.UidOf(unit.mech?.MechTags);
                var slot = deployed.Units.FirstOrDefault(s => s.MechUid == mechUid);
                if (slot == null)
                {
                    continue;
                }
                seen.Add(mechUid);
                ApplyMech(company, company.Mech(slot.MechUid), unit, report);
                ApplyPilot(company, company.Pilot(slot.PilotUid), unit.pilot, xp, report);
            }
            foreach (var slot in deployed.Units.Where(s => !seen.Contains(s.MechUid)))
            {
                Log.Error($"No result for company mech {slot.MechUid}; it keeps its state from before the match");
            }
        }

        private static void Finish(Company company, MissionRecord record, string mission, string summary, List<string> report, bool passDays = true)
        {
            record.Notes.AddRange(report.Skip(1));
            company.History.Add(record);
            company.Note($"{mission}: {summary}");

            // Campaign missions take no days: travel and waiting do (spec/21).
            if (passDays)
            {
                int payday = CompanySession.DaysToPayday(company);
                CompanySession.PassDays(company, CompanyEconomy.DaysPerMission);
                report.Add($"{CompanyEconomy.DaysPerMission} days pass; now day {company.Day}, {company.Funds:N0} C-bills"
                           + (payday <= CompanyEconomy.DaysPerMission ? " after monthly costs" : ""));
            }
            CompanySession.Save();
            Log.Info($"Company result: {string.Join(" | ", report)}");
        }

        private static void ApplyMech(Company company, CompanyMech mech, UnitResult unit, List<string> report)
        {
            if (mech == null)
            {
                return;
            }
            var def = unit.mech;
            CompanyDefs.RestoreAfterCombat(def);
            mech.MechDefJson = def.ToJSON();
            string name = CompanyDefs.MechName(def);
            if (def.IsDestroyed)
            {
                report.Add($"{name} was destroyed and recovered; it needs a full rebuild");
            }
            else if (!CompanyDefs.HasAllLocations(def))
            {
                report.Add($"{name} lost a location and needs repair before it can deploy");
            }
            else if (def.Inventory.Any(c => c.DamageLevel == ComponentDamageLevel.Destroyed)
                     || CompanyDefs.Locations.Any(l => def.IsLocationDamaged(l)))
            {
                report.Add($"{name} is damaged");
            }
        }

        private static void ApplyPilot(Company company, CompanyPilot pilot, Pilot combatPilot, int xp, List<string> report)
        {
            if (pilot == null || combatPilot == null)
            {
                return;
            }
            var def = combatPilot.ToPilotDef(true);
            string uid = pilot.Uid;
            if (CompanyDefs.UidOf(def.PilotTags) != uid)
            {
                def.PilotTags.Add(CompanyDefs.UidTagPrefix + uid);
            }
            def.SetUnspentExperience(def.ExperienceUnspent + xp);
            def.AddMissionsPilotedCount(1);
            if (combatPilot.HasEjected)
            {
                def.AddMissionsEjectedCount(1);
            }
            string name = CompanyDefs.PilotName(def);
            int kills = combatPilot.MechsKilled + combatPilot.OthersKilled;
            if (kills > 0)
            {
                report.Add($"{name}: {kills} kill(s)");
            }

            bool incapacitated = combatPilot.IsIncapacitated;
            bool lethal = combatPilot.LethalInjuries;
            if (incapacitated && !def.IsImmortal
                && company.NextRoll() < CompanyEconomy.DeathChance(lethal, def.SkillGuts))
            {
                pilot.State = CompanyPilotState.Dead;
                pilot.PilotDefJson = def.ToJSON();
                company.Lance.RemoveAll(s => s.PilotUid == uid);
                report.Add($"{name} was killed in action");
                return;
            }
            pilot.PilotDefJson = def.ToJSON();
            pilot.HealRemaining = def.Injuries > 0 || incapacitated
                ? CompanyEconomy.InjuryCost(def.Injuries, def.Health, incapacitated, lethal)
                : 0;
            if (pilot.HealRemaining > 0)
            {
                int days = CompanyEconomy.DaysFor(pilot.HealRemaining, company.MedTechSkill);
                report.Add($"{name} is injured ({def.Injuries}/{def.Health}); {days} days in the med bay");
            }
        }

        /// <summary>A match ended without a result (left early, disconnect): nothing changes.</summary>
        public static void Abandon()
        {
            var company = CompanySession.Active;
            if (company?.Deployed == null)
            {
                return;
            }
            company.Deployed = null;
            CompanySession.Save();
            Log.Info("Match ended without a result; the company is unchanged");
        }
    }
}
