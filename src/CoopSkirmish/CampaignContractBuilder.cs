using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using Harmony;

namespace CoopSkirmish
{
    /// <summary>
    /// Host server side: turns the lobby's arena contract into a campaign mission on a
    /// base-game map (spec/10 section 7, S1; spec/11 section 5).
    /// </summary>
    internal static class CampaignContractBuilder
    {
        private static readonly string[] AiTeams =
        {
            "ecc8d4f2-74b4-465d-adf6-84445e5dfc230", // Employer
            "70af7e7f-39a8-4e81-87c2-bd01dcb01b5e", // EmployersAlly
            TeamGuids.Target,
            TeamGuids.TargetsAlly,
            "61612bb3-abf9-4586-952a-0559fa9dcd75", // NeutralToAll
            "3c9f3a20-ab03-4bcb-8ab6-b1ef0442bbf0" // HostileToAll
        };

        /// <summary>
        /// Rewrites the contract and returns what clients need, or null to keep the skirmish.
        /// With a chosen campaign contract (spec/21) its map, override and factions are used;
        /// otherwise they are drawn at random.
        /// </summary>
        public static CampaignStart Apply(Contract contract, MissionType mission, Difficulty difficulty, CampaignContract chosen = null)
        {
            if (chosen != null)
            {
                mission = chosen.Mission;
            }
            string typeName = CampaignMissions.ContractTypeNames[(int)mission];
            var type = ContractTypeEnumeration.GetContractTypeByName(typeName);
            var random = new Random();
            CampaignCatalog.Maps.TryGetValue(mission, out var layers);
            CampaignCatalog.Overrides.TryGetValue(mission, out var overrides);
            if (layers == null || overrides == null || layers.Count == 0 || overrides.Count == 0)
            {
                Log.Error($"No base-game {typeName} maps ({layers?.Count ?? 0}) or contracts ({overrides?.Count ?? 0}); playing a skirmish instead");
                return null;
            }

            var layer = chosen == null ? null : layers.FirstOrDefault(l => l.EncounterGuid == chosen.EncounterGuid && l.MapId == chosen.MapId);
            if (chosen != null && layer == null)
            {
                Log.Error($"Contract map {chosen.MapId} / {chosen.EncounterGuid} not found; drawing another");
            }
            layer = layer ?? layers[random.Next(layers.Count)];
            string overrideId = chosen != null && overrides.Contains(chosen.OverrideId) ? chosen.OverrideId : overrides[random.Next(overrides.Count)];
            contract.mapName = layer.MapName;
            contract.mapPath = layer.MapPath;
            contract.encounterObjectGuid = layer.EncounterGuid;
            contract.mapMood = Contract.GetMood(layer.MapPath, null);
            Traverse.Create(contract).Field("contractTypeID").SetValue(type.Name);
            AssignFactions(contract, random, chosen);

            int level = chosen != null ? Math.Max(1, Math.Min(10, chosen.Difficulty)) : CampaignMissions.ContractDifficulty(difficulty);
            var start = new CampaignStart(overrideId, random.Next(), level);
            Log.Info($"Co-op mission: {overrideId} on {layer.MapName} ({layer.EncounterGuid}), difficulty {start.Difficulty}, mood {contract.mapMood}"
                     + (chosen != null ? $", contract {chosen.Id}" : ""));
            return start;
        }

        // Campaign text names the employer and target factions; leave none unset.
        private static void AssignFactions(Contract contract, Random random, CampaignContract chosen)
        {
            var procedural = FactionEnumeration.ProceduralContractFactionList;
            var employer = Named(chosen?.Employer) ?? Pick(procedural, random, null);
            var target = Named(chosen?.Target) ?? Pick(procedural, random, employer);
            var neutral = Pick(FactionEnumeration.PossibleNeutralToAllList, random, null) ?? target;
            var hostile = Pick(FactionEnumeration.PossibleHostileToAllList, random, null) ?? target;
            var factions = new Dictionary<string, FactionValue>
            {
                [TeamGuids.Player1] = FactionEnumeration.GetPlayer1sMercUnitFactionValue(),
                [TeamGuids.Player2] = FactionEnumeration.GetPlayer2sMercUnitFactionValue(),
                [AiTeams[0]] = employer,
                [AiTeams[1]] = employer,
                [AiTeams[2]] = target,
                [AiTeams[3]] = target,
                [AiTeams[4]] = neutral,
                [AiTeams[5]] = hostile
            };
            foreach (var pair in factions.Where(p => p.Value != null))
            {
                if (contract.GetTeamFaction(pair.Key).IsInvalidUnset)
                {
                    contract.AddTeamFaction(pair.Key, pair.Value.ID);
                }
            }
            Log.Info($"Co-op factions: employer {employer?.Name}, target {target?.Name}");
        }

        private static FactionValue Named(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }
            var faction = FactionEnumeration.GetFactionByName(name);
            return faction == null || faction.IsInvalidUnset ? null : faction;
        }

        private static FactionValue Pick(List<FactionValue> list, Random random, FactionValue except)
        {
            var choices = list?.Where(f => f != null && f != except).ToList();
            return choices == null || choices.Count == 0 ? except : choices[random.Next(choices.Count)];
        }
    }
}
