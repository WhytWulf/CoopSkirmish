using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Data;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// Picks stock skirmish lances within the budget for the AI and assigns pilots
    /// by difficulty (spec/06 sections 3 and 4).
    /// </summary>
    internal static class AiLanceBuilder
    {
        public static List<SpawnableUnit> Build(DataManager dataManager, int lanceCount, int budgetCBills, Difficulty difficulty)
        {
            DlcShare.Begin(dataManager);
            if (CoopSettings.EnemyFaction != EnemyFaction.StockLances)
            {
                var generated = BuildGenerated(dataManager, lanceCount, budgetCBills, difficulty);
                if (generated != null)
                {
                    return generated;
                }
                Log.Error("Generated lances failed; using stock lances");
            }
            return BuildStock(dataManager, lanceCount, budgetCBills, difficulty);
        }

        // EnemyFaction and role forces (spec/20). Null if nothing could be generated.
        private static List<SpawnableUnit> BuildGenerated(DataManager dataManager, int lanceCount, int budgetCBills, Difficulty difficulty)
        {
            var faction = ForceGenerator.PickFaction(CoopSettings.EnemyFaction, CoopSettings.Opposition, CoopSettings.Era);
            var pilotPool = PilotPool(dataManager, difficulty) ?? PilotPool(dataManager, difficulty, generated: true);
            var units = new List<SpawnableUnit>();
            for (int i = 0; i < lanceCount; i++)
            {
                var role = ForceGenerator.PickRole(CoopSettings.Role);
                var lance = ForceGenerator.Generate(dataManager, faction, role, CoopSettings.Era, budgetCBills);
                if (lance == null)
                {
                    Log.Error($"No {faction.Name} {role} lance in {CoopSettings.Era}");
                    return null;
                }
                string teamGuid = TeamGuids.AiLanceTeams[i];
                foreach (var mech in lance.Mechs)
                {
                    mech.DataManager = dataManager;
                    mech.Refresh();
                    var pilot = pilotPool != null && pilotPool.Count > 0 ? PickPilot(dataManager, pilotPool, null) : null;
                    if (pilot == null)
                    {
                        Log.Error("No pilot for a generated lance");
                        return null;
                    }
                    units.Add(new SpawnableUnit(teamGuid, AiRefit.Maybe(dataManager, mech, difficulty), pilot));
                }
                Log.Info($"AI lance {i + 1}: {lance.Name}: {string.Join(", ", lance.Mechs.Select(m => m.Description.UIName ?? m.Description.Id).ToArray())} " +
                         $"({lance.Mechs.Sum(m => m.Description.Cost) / 1000000f:0.0}M) for team {teamGuid}");
            }
            return units;
        }

        private static List<SpawnableUnit> BuildStock(DataManager dataManager, int lanceCount, int budgetCBills, Difficulty difficulty)
        {
            var units = new List<SpawnableUnit>();
            var lances = PickLances(dataManager, lanceCount, budgetCBills);
            var pilotPool = PilotPool(dataManager, difficulty);
            for (int i = 0; i < lances.Count; i++)
            {
                string teamGuid = TeamGuids.AiLanceTeams[i];
                var usedInLance = new HashSet<string>();
                foreach (var lanceUnit in lances[i].LanceUnits)
                {
                    if (!dataManager.MechDefs.TryGet(lanceUnit.unitId, out var mechDef))
                    {
                        continue;
                    }
                    mechDef.Refresh();
                    var varied = ForceVariety.Vary(dataManager, mechDef, CoopSettings.Era, usedInLance);
                    if (varied == null)
                    {
                        Log.Info($"No {CoopSettings.Era} 'Mech to stand in for {mechDef.Description.Id}");
                        continue;
                    }
                    if (varied != mechDef)
                    {
                        varied.DataManager = dataManager;
                        varied.Refresh();
                        mechDef = varied;
                    }
                    usedInLance.Add(mechDef.Description.Id);
                    var pilot = PickPilot(dataManager, pilotPool, lanceUnit.pilotId);
                    if (pilot == null)
                    {
                        continue;
                    }
                    units.Add(new SpawnableUnit(teamGuid, AiRefit.Maybe(dataManager, mechDef, difficulty), pilot));
                }
                Log.Info($"AI lance {i + 1}: {lances[i].Description.Id} for team {teamGuid}");
            }
            return units;
        }

        private static List<LanceDef> PickLances(DataManager dataManager, int lanceCount, int budgetCBills)
        {
            var candidates = dataManager.LanceDefs
                .Select(entry => entry.Value)
                .Where(lance => IsUsable(dataManager, lance, budgetCBills))
                .ToList();
            var allowed = candidates.Where(ClanPack.Allowed).ToList();
            if (allowed.Count > 0)
            {
                candidates = allowed;
            }
            else if (candidates.Count > 0)
            {
                Log.Error($"No lance fits {CoopSettings.Opposition} opposition at a budget of {budgetCBills}; using any lance");
            }
            if (candidates.Count == 0)
            {
                Log.Error($"No stock skirmish lance fits a budget of {budgetCBills}");
            }
            var picked = new List<LanceDef>();
            while (picked.Count < lanceCount && candidates.Count > 0)
            {
                int index = Random.Range(0, candidates.Count);
                picked.Add(candidates[index]);
                candidates.RemoveAt(index);
            }
            return picked;
        }

        private static bool IsUsable(DataManager dataManager, LanceDef lance, int budgetCBills)
        {
            if (!MechValidationRules.LanceIsValidForSkirmish(lance, false, false)
                || !MechValidationRules.LanceHasStockMechs(lance)
                || !MechValidationRules.LanceWithinBracket(lance, budgetCBills))
            {
                return false;
            }
            return lance.LanceUnits.All(unit =>
                dataManager.MechDefs.TryGet(unit.unitId, out var mech)
                && MechValidationRules.MechIsValidForSkirmish(mech, false)
                && DlcShare.MechAllowed(dataManager, mech));
        }

        // Regular uses each lance's own skirmish pilots; the other tiers use the
        // career NPC pilot ladder, which the lobby loads into the DataManager.
        private static List<PilotDef> PilotPool(DataManager dataManager, Difficulty difficulty, bool generated = false)
        {
            string[] tierTags;
            switch (generated && difficulty == Difficulty.Regular ? (Difficulty)(-1) : difficulty)
            {
                case (Difficulty)(-1):
                    // Generated lances bring no pilots of their own: Regular uses the middle of the ladder.
                    tierTags = new[] { "pilot_npc_d5", "pilot_npc_d6" };
                    break;
                case Difficulty.Green:
                    tierTags = new[] { "pilot_npc_d3", "pilot_npc_d4" };
                    break;
                case Difficulty.Veteran:
                    tierTags = new[] { "pilot_npc_d7", "pilot_npc_d8" };
                    break;
                case Difficulty.Elite:
                    tierTags = new[] { "pilot_npc_d9", "pilot_npc_d10" };
                    break;
                default:
                    return null;
            }
            var pool = dataManager.PilotDefs
                .Select(entry => entry.Value)
                .Where(pilot => tierTags.Any(tag => pilot.PilotTags.Contains(tag)))
                .Where(pilot => !pilot.PilotTags.Contains("BLACKLISTED")
                    && !pilot.Description.Id.Contains("_BL_")
                    && !pilot.PilotTags.Any(tag => tag.StartsWith("pilot_turret")))
                .ToList();
            if (pool.Count == 0)
            {
                Log.Error($"No pilots found for difficulty {difficulty}; using the lances' own pilots");
                return null;
            }
            return pool;
        }

        private static PilotDef PickPilot(DataManager dataManager, List<PilotDef> pool, string lancePilotId)
        {
            if (pool == null)
            {
                return dataManager.PilotDefs.TryGet(lancePilotId, out var lancePilot) ? lancePilot : null;
            }
            int index = Random.Range(0, pool.Count);
            var pilot = pool[index];
            if (pool.Count > 1)
            {
                pool.RemoveAt(index);
            }
            return pilot;
        }
    }
}
