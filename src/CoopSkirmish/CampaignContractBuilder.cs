using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Data;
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

        /// <summary>Rewrites the contract and returns what clients need, or null to keep the skirmish.</summary>
        public static CampaignStart Apply(Contract contract, MissionType mission, Difficulty difficulty)
        {
            string typeName = CampaignMissions.ContractTypeNames[(int)mission];
            var type = ContractTypeEnumeration.GetContractTypeByName(typeName);
            var dataManager = UnityGameInstance.BattleTechGame.DataManager;
            var packs = dataManager.ContentPackIndex;
            var random = new Random();

            // Base-game content only, so every player has the map and contract.
            var layers = MetadataDatabase.Instance.GetReleasedMapsAndEncountersByContractTypeAndOwnership(type.ID, false)
                .Where(m => packs.GetContentPackForResource(m.Map.MapID) == null)
                .SelectMany(m => m.Encounters.Where(e => e.ContractTypeID == type.ID && e.IncludeInBuild)
                    .Select(e => new KeyValuePair<Map_MDD, EncounterLayer_MDD>(m.Map, e)))
                .ToList();
            var overrides = dataManager.ResourceLocator.AllEntriesOfResource(BattleTechResourceType.ContractOverride)
                .Select(e => e.Id)
                .Where(id => id.StartsWith(typeName + "_", StringComparison.Ordinal)
                             && !id.EndsWith("_Template", StringComparison.Ordinal)
                             && packs.GetContentPackForResource(id) == null)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();
            if (layers.Count == 0 || overrides.Count == 0)
            {
                Log.Error($"No base-game {typeName} maps ({layers.Count}) or contracts ({overrides.Count}); playing a skirmish instead");
                return null;
            }

            var layer = layers[random.Next(layers.Count)];
            string overrideId = overrides[random.Next(overrides.Count)];
            contract.mapName = layer.Key.MapName;
            contract.mapPath = layer.Key.MapPath;
            contract.encounterObjectGuid = layer.Value.EncounterLayerGUID;
            contract.mapMood = Contract.GetMood(layer.Key.MapPath, null);
            Traverse.Create(contract).Field("contractTypeID").SetValue(type.Name);
            AssignFactions(contract, random);

            var start = new CampaignStart(overrideId, random.Next(), CampaignMissions.ContractDifficulty(difficulty));
            Log.Info($"Co-op mission: {overrideId} on {layer.Key.MapName} ({layer.Value.Name}), difficulty {start.Difficulty}, mood {contract.mapMood}");
            return start;
        }

        // Campaign text names the employer and target factions; leave none unset.
        private static void AssignFactions(Contract contract, Random random)
        {
            var procedural = FactionEnumeration.ProceduralContractFactionList;
            var employer = Pick(procedural, random, null);
            var target = Pick(procedural, random, employer);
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

        private static FactionValue Pick(List<FactionValue> list, Random random, FactionValue except)
        {
            var choices = list?.Where(f => f != null && f != except).ToList();
            return choices == null || choices.Count == 0 ? except : choices[random.Next(choices.Count)];
        }
    }
}
