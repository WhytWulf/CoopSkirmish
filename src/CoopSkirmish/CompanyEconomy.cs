using System;
using BattleTech;

namespace CoopSkirmish
{
    /// <summary>
    /// The single-player campaign's economy rules, re-implemented for a company that
    /// lives outside the SimGame. Constants are the shipped SimGameConstants values
    /// (spec/12 sections 3-4).
    /// </summary>
    internal static class CompanyEconomy
    {
        public const long StartingCBills = 1000000;
        public const int ContractPricePerDifficulty = 200000;
        public const double ContractPriceVariance = 0.15;
        public const double ContractFloorSalaryMultiplier = 0.1;
        public const double GoodFaithModifier = 0.3;

        /// <summary>Share of the contract value taken as C-bills; the rest is salvage.</summary>
        public const double CBillShare = 0.75;

        /// <summary>Salvage share of the negotiation; with the C-bill share it adds up to 1 as in SP.</summary>
        public const double SalvageShare = 0.25;

        public const int BaseXpPerMission = 500;
        public const double XpFailureMod = 0.2;
        public const double XpGoodFaithMod = 0.4;

        public const int PilotLevelCostMultiplier = 100;
        public const int SkillCap = 10;
        public const int MaxPrimaryAbilities = 3;
        public const int MaxPrimaryAbilitiesPerSkill = 2;
        public const int MaxSkillsWithPrimaryAbilities = 2;

        public const double LethalDeathChance = 1.4;
        public const double IncapacitatedDeathChance = 0.9;
        public const double GutsDeathReduction = 0.05;

        public const int BaseInjuryDamageCost = 480;
        public const int IncapacitatedDamageCost = 180;
        public const int LethalDamageCost = 180;
        public const int StartingMedTechSkill = 6;
        public const int StartingMechTechSkill = 4;

        public const double StructureRepairTechPoints = 0.3;
        public const int StructureRepairCost = 300;
        public const double ZeroStructureTechPointModifier = 1.5;
        public const double ZeroStructureCBillModifier = 4.0;
        public const int ComponentRepairTechPoints = 5;
        public const int ComponentRepairCost = 500;

        public const int PeriodLength = 30;
        public const int ShipMaintenanceCost = 70000;
        public const int MechCostPerPeriod = 12000;
        public const int MechWarriorBaseCostPerPoint = 1900;
        public const int MechWarriorBonusCostPerPoint = 1000;
        public const int MechWarriorHiringCostPerPoint = 2800;

        public const int DefaultSalvagePotential = 8;
        public const int ContractFloorSalvageBonus = 3;
        public const double VictorySalvageChance = 1;
        public const double RetreatSalvageChance = 0.5;
        public const double DefeatSalvageChance = 0.2;
        public const double RetreatSalvageLostPerMechDestroyed = 0.2;
        public const double DefeatSalvageLostPerMechDestroyed = 0.25;
        public const double PrioritySalvageModifier = 0.25;
        public const int MaxPrioritySalvage = 8;
        public const int WeaponSalvageWeight = 6;
        public const int ComponentSalvageWeight = 3;
        public const int MechPartSalvageWeight = 6;
        public const int ItemAutoCullLevel = 10;

        public const double ShopSellModifier = 0.1024;
        public const double ShopSellDamagedModifier = 0.08;
        public const int MechPartMax = 3;
        public const int ShopRefreshDays = 14;

        /// <summary>Days that pass for each mission: travel there, fight, travel back.</summary>
        public const int DaysPerMission = 7;

        /// <summary>The difficulty scale S(d) = sum over n of 1/(0.4 n), minus 1.5.</summary>
        public static double DifficultyScale(int difficulty)
        {
            int d = Math.Max(1, difficulty);
            double sum = 0;
            for (int n = 1; n <= d; n++)
            {
                sum += 1.0 / (0.4 * n);
            }
            return sum - 1.5;
        }

        /// <summary>The contract's full value before the C-bill/salvage split. variance is in [-1, 1].</summary>
        public static long ContractValue(int difficulty, double typeMultiplier, double variance)
        {
            double value = DifficultyScale(difficulty) * ContractPricePerDifficulty * typeMultiplier
                           * (1 + ContractPriceVariance * Math.Max(-1, Math.Min(1, variance)));
            return (long)Math.Round(value);
        }

        public static long MissionPay(long contractValue, bool won, bool goodFaith, double cbillShare = CBillShare)
        {
            double faith = won ? 1 : goodFaith ? GoodFaithModifier : 0;
            double floor = Math.Floor(contractValue * ContractFloorSalaryMultiplier);
            return (long)Math.Floor((contractValue * cbillShare + floor) * faith);
        }

        public static int MissionXp(int difficulty, bool won, bool retreated, bool goodFaith)
        {
            double xp = Math.Floor((double)Math.Max(1, difficulty) * BaseXpPerMission);
            if (won)
            {
                return (int)xp;
            }
            if (retreated)
            {
                return goodFaith ? (int)Math.Floor(xp * XpGoodFaithMod) : 0;
            }
            return (int)Math.Floor(xp * XpFailureMod);
        }

        /// <summary>XP to raise a skill from level to level + 1.</summary>
        public static int LevelCost(int level) => PilotLevelCostMultiplier * level * level;

        public static double DeathChance(bool lethal, int guts)
        {
            double chance = lethal ? LethalDeathChance : IncapacitatedDeathChance;
            return Math.Max(0, chance - GutsDeathReduction * guts);
        }

        /// <summary>Medical points to heal; the med bay heals MedTechSkill points a day.</summary>
        public static int InjuryCost(int injuries, int health, bool incapacitated, bool lethal)
        {
            if (health <= 0)
            {
                health = 1;
            }
            int cost = Math.Min(injuries, health) * (BaseInjuryDamageCost / health);
            if (incapacitated)
            {
                cost += IncapacitatedDamageCost;
            }
            if (lethal)
            {
                cost += LethalDamageCost;
            }
            return cost;
        }

        public static int PilotSalary(int baseSkillSum, int bonusSkillSum) =>
            (int)Math.Ceiling(baseSkillSum * (double)MechWarriorBaseCostPerPoint)
            + (int)Math.Ceiling(bonusSkillSum * (double)MechWarriorBonusCostPerPoint);

        public static int HiringCost(int baseSkillSum) => (int)Math.Ceiling(baseSkillSum * (double)MechWarriorHiringCostPerPoint);

        public static long PeriodExpenses(int mechs, long salaries) => ShipMaintenanceCost + (long)MechCostPerPeriod * mechs + salaries;

        public static int StructureTechPoints(float missing, bool zero) =>
            (int)Math.Ceiling(missing * StructureRepairTechPoints * (zero ? ZeroStructureTechPointModifier : 1));

        public static int StructureCBills(float missing, bool zero) =>
            (int)Math.Ceiling(missing * StructureRepairCost * (zero ? ZeroStructureCBillModifier : 1));

        /// <summary>Salvage units for a mission (spec/12 section 5.1, 9.3.3).</summary>
        public static int SalvageCount(int potential, MissionResult result, int ownUnitsLost, double salvageShare = SalvageShare)
        {
            if (potential < 0)
            {
                potential = DefaultSalvagePotential;
            }
            double share = potential * salvageShare + (potential > 0 ? ContractFloorSalvageBonus : 0);
            double chance;
            switch (result)
            {
                case MissionResult.Victory:
                    chance = VictorySalvageChance;
                    break;
                case MissionResult.Retreat:
                    chance = RetreatSalvageChance - RetreatSalvageLostPerMechDestroyed * ownUnitsLost;
                    break;
                default:
                    chance = DefeatSalvageChance - DefeatSalvageLostPerMechDestroyed * ownUnitsLost;
                    break;
            }
            return (int)Math.Floor(share * Math.Max(0, chance));
        }

        public static int PrioritySalvage(int total) => Math.Min(MaxPrioritySalvage, (int)Math.Floor(total * PrioritySalvageModifier));

        public static long SellPrice(int cost, bool damaged) => (long)Math.Floor(cost * (damaged ? ShopSellDamagedModifier : ShopSellModifier));

        /// <summary>A mech part costs its share of the whole mech (a mod choice; SP never prices them).</summary>
        public static long MechPartPrice(int mechCost) => (long)Math.Ceiling(mechCost / (double)MechPartMax);

        /// <summary>Days for a job of this many tech points, at techSkill points a day.</summary>
        public static int DaysFor(int points, int skillPerDay) => skillPerDay <= 0 ? int.MaxValue : (points + skillPerDay - 1) / skillPerDay;
    }
}
