using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BattleTech;
using BattleTech.Data;

namespace CoopSkirmish
{
    /// <summary>
    /// The game data the campaign map draws on (spec/21), loaded once: star systems, and for
    /// each mission type the base-game map layers, contract overrides and reward multiplier.
    /// Base-game content only, so every player has the map and contract.
    /// </summary>
    internal static class CampaignCatalog
    {
        private static StarMap map;
        private static Dictionary<MissionType, List<MapChoice>> maps;
        private static Dictionary<MissionType, List<string>> overrides;
        private static Dictionary<MissionType, double> multipliers;

        public static StarMap Map
        {
            get
            {
                if (map == null)
                {
                    map = LoadMap();
                }
                return map;
            }
        }

        public static IDictionary<MissionType, List<MapChoice>> Maps
        {
            get
            {
                Load();
                return maps;
            }
        }

        public static IDictionary<MissionType, List<string>> Overrides
        {
            get
            {
                Load();
                return overrides;
            }
        }

        public static IDictionary<MissionType, double> Multipliers
        {
            get
            {
                Load();
                return multipliers;
            }
        }

        /// <summary>The system's contract board for a period, at the lobby's difficulty, for a company's standings.</summary>
        public static List<CampaignContract> Board(string systemId, int period, Difficulty difficulty, Company company) =>
            ContractBoard.Generate(Map.Get(systemId), period, ContractBoard.Offset(difficulty), Maps, Overrides, Multipliers,
                faction => Reputation.Of(company?.ReputationWith(faction) ?? 0));

        public static string FactionName(string id)
        {
            try
            {
                var faction = FactionEnumeration.GetFactionByName(id);
                return string.IsNullOrEmpty(faction?.FriendlyName) || faction.IsInvalidUnset ? id : faction.FriendlyName;
            }
            catch
            {
                return id;
            }
        }

        private static StarMap LoadMap()
        {
            var texts = new List<string>();
            try
            {
                var dataManager = UnityGameInstance.BattleTechGame.DataManager;
                var packs = dataManager.ContentPackIndex;
                foreach (var entry in dataManager.ResourceLocator.AllEntriesOfResource(BattleTechResourceType.StarSystemDef))
                {
                    if (entry.IsFileAsset && packs.GetContentPackForResource(entry.Id) == null && File.Exists(entry.FilePath))
                    {
                        texts.Add(File.ReadAllText(entry.FilePath));
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            var loaded = StarMap.FromJson(texts);
            Log.Info($"Star map: {loaded.Systems.Count} systems from {texts.Count} defs");
            return loaded;
        }

        private static void Load()
        {
            if (maps != null)
            {
                return;
            }
            maps = new Dictionary<MissionType, List<MapChoice>>();
            overrides = new Dictionary<MissionType, List<string>>();
            multipliers = new Dictionary<MissionType, double>();
            var dataManager = UnityGameInstance.BattleTechGame.DataManager;
            var packs = dataManager.ContentPackIndex;
            var allOverrides = dataManager.ResourceLocator.AllEntriesOfResource(BattleTechResourceType.ContractOverride)
                .Select(e => e.Id).ToList();
            foreach (var mission in ContractBoard.Types)
            {
                try
                {
                    string typeName = CampaignMissions.ContractTypeNames[(int)mission];
                    var type = ContractTypeEnumeration.GetContractTypeByName(typeName);
                    multipliers[mission] = type.ContractRewardMultiplier > 0 ? type.ContractRewardMultiplier : 1;
                    maps[mission] = MetadataDatabase.Instance.GetReleasedMapsAndEncountersByContractTypeAndOwnership(type.ID, false)
                        .Where(m => packs.GetContentPackForResource(m.Map.MapID) == null)
                        .SelectMany(m => m.Encounters.Where(e => e.ContractTypeID == type.ID && e.IncludeInBuild)
                            .Select(e => new MapChoice
                            {
                                MapId = m.Map.MapID,
                                MapName = m.Map.MapName,
                                MapPath = m.Map.MapPath,
                                EncounterGuid = e.EncounterLayerGUID,
                                Biome = Biome(m.Map)
                            }))
                        .OrderBy(c => c.MapId, StringComparer.Ordinal).ThenBy(c => c.EncounterGuid, StringComparer.Ordinal)
                        .ToList();
                    overrides[mission] = allOverrides
                        .Where(id => id.StartsWith(typeName + "_", StringComparison.Ordinal)
                                     && !id.EndsWith("_Template", StringComparison.Ordinal)
                                     && packs.GetContentPackForResource(id) == null)
                        .OrderBy(id => id, StringComparer.Ordinal)
                        .ToList();
                    Log.Info($"Campaign catalog: {typeName}: {maps[mission].Count} map layers, {overrides[mission].Count} contracts, reward ×{multipliers[mission]:0.##}");
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                    maps[mission] = new List<MapChoice>();
                    overrides[mission] = new List<string>();
                }
            }
        }

        private static string Biome(Map_MDD map)
        {
            try
            {
                return map.BiomeSkinEntry?.Name;
            }
            catch
            {
                return null;
            }
        }
    }
}
