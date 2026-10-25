using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;

namespace CoopSkirmish
{
    /// <summary>Spending pilot experience on skills, with the abilities each level grants (spec/12 section 3.5).</summary>
    internal static class CompanyTraining
    {
        public static readonly SkillType[] Skills = { SkillType.Gunnery, SkillType.Piloting, SkillType.Guts, SkillType.Tactics };

        private static SimGameConstants constants;

        /// <summary>Starts loading the campaign constants that hold the ability tree.</summary>
        public static void Warm()
        {
            try
            {
                if (constants == null)
                {
                    constants = SimGameConstants.GetInstance(UnityGameInstance.BattleTechGame);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        public static bool Ready => constants != null && constants.Ready && constants.Progression != null;

        private static string[][] Tree(SkillType skill)
        {
            var progression = constants.Progression;
            switch (skill)
            {
                case SkillType.Gunnery:
                    return progression.GunnerySkills;
                case SkillType.Piloting:
                    return progression.PilotingSkills;
                case SkillType.Guts:
                    return progression.GutsSkills;
                default:
                    return progression.TacticsSkills;
            }
        }

        /// <summary>Primary abilities are the "AbilityDef..." entries; the rest are passive traits.</summary>
        private static bool IsPrimary(string abilityId) => abilityId.StartsWith("AbilityDef", StringComparison.Ordinal);

        private static SkillType? SkillOf(string abilityId)
        {
            foreach (var skill in Skills)
            {
                if (Tree(skill).Any(level => level != null && level.Contains(abilityId)))
                {
                    return skill;
                }
            }
            return null;
        }

        /// <summary>
        /// The primary-ability limits: at most 3 in all, at most 2 from one skill, and from no
        /// more than 2 skills.
        /// </summary>
        public static bool CanTakePrimary(IEnumerable<SkillType> heldSkills, SkillType skill)
        {
            var held = heldSkills.ToList();
            if (held.Count >= CompanyEconomy.MaxPrimaryAbilities)
            {
                return false;
            }
            if (held.Count(s => s == skill) >= CompanyEconomy.MaxPrimaryAbilitiesPerSkill)
            {
                return false;
            }
            return held.Where(s => s != skill).Distinct().Count() < CompanyEconomy.MaxSkillsWithPrimaryAbilities;
        }

        public static int CostToRaise(PilotDef def, SkillType skill)
        {
            int level = def.GetBaseSkill(skill);
            return level >= CompanyEconomy.SkillCap ? -1 : CompanyEconomy.LevelCost(level);
        }

        /// <summary>Returns an error message, or null when the skill went up.</summary>
        public static string Raise(Company company, CompanyPilot pilot, SkillType skill)
        {
            if (!Ready)
            {
                return "Campaign data is still loading.";
            }
            var def = CompanyDefs.EditablePilot(pilot);
            int cost = CostToRaise(def, skill);
            if (cost < 0)
            {
                return "Already at the maximum.";
            }
            if (def.ExperienceUnspent < cost)
            {
                return $"Needs {cost} XP.";
            }
            int level = def.GetBaseSkill(skill) + 1;
            def.AddBaseSkill(skill, 1);
            def.SetUnspentExperience(def.ExperienceUnspent - cost);
            def.SetSpentExperience(def.ExperienceSpent + cost);

            var gained = new List<string>();
            var tree = Tree(skill);
            if (level - 1 < tree.Length && tree[level - 1] != null)
            {
                foreach (string ability in tree[level - 1])
                {
                    if (def.abilityDefNames.Contains(ability))
                    {
                        continue;
                    }
                    if (IsPrimary(ability))
                    {
                        var held = def.abilityDefNames.Where(IsPrimary).Select(SkillOf).Where(s => s.HasValue).Select(s => s.Value);
                        if (!CanTakePrimary(held, skill))
                        {
                            continue;
                        }
                    }
                    def.abilityDefNames.Add(ability);
                    gained.Add(ability);
                }
            }
            pilot.PilotDefJson = def.ToJSON();
            string name = CompanyDefs.PilotName(def);
            company.Note($"{name}: {skill} {level} for {cost} XP" + (gained.Count > 0 ? $", gained {string.Join(", ", gained)}" : ""));
            CompanySession.Save();
            return null;
        }
    }
}
