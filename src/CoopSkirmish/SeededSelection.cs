using System.Collections.Generic;
using BattleTech;
using BattleTech.Data;

namespace CoopSkirmish
{
    /// <summary>
    /// Campaign contracts pick enemy lances, units and pilots at random on each machine.
    /// In a co-op campaign match the picks are seeded per lance or spawn point and
    /// limited to base-game content, so every client makes the same picks (spec/11 section 2.3).
    /// </summary>
    internal static class SeededSelection
    {
        /// <summary>Identifies the pick in progress; set around each selection method.</summary>
        [System.ThreadStatic]
        public static string Context;

        public static void Shuffle<T>(List<T> list)
        {
            if (!CampaignMatch.Active || Context == null)
            {
                Utilities.Shuffle(list);
                return;
            }
            // The query order could differ with installed content, so sort first.
            list.Sort((a, b) => string.CompareOrdinal(Key(a), Key(b)));
            var random = new System.Random(Hash(CampaignMatch.Current.Seed, Context));
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                var swap = list[i];
                list[i] = list[j];
                list[j] = swap;
            }
        }

        public static void RemoveDlc<T>(List<T> list)
        {
            if (!CampaignMatch.Active || list == null)
            {
                return;
            }
            var packs = UnityGameInstance.BattleTechGame.DataManager.ContentPackIndex;
            list.RemoveAll(item => packs.GetContentPackForResource(Key(item)) != null);
        }

        /// <summary>
        /// Keeps the mod's own units and lances (the Clan pack) out of single-player campaign
        /// picks, so a campaign never fields or salvages them and its saves never depend on the mod.
        /// </summary>
        public static void RemoveModContent<T>(List<T> list)
        {
            if (list == null || UnityGameInstance.BattleTechGame?.Simulation == null)
            {
                return;
            }
            int removed = list.RemoveAll(item => IsModContent(Key(item)));
            if (removed > 0)
            {
                Log.Info($"Campaign: kept {removed} co-op mod unit(s) or lance(s) out of a campaign pick");
            }
        }

        public static bool IsModContent(string id) =>
            id != null && (id.StartsWith("mechdef_coop") || id.StartsWith("lancedef_coop") || id.StartsWith("chassisdef_coop"));

        private static string Key(object item)
        {
            switch (item)
            {
                case LanceDef_MDD lance:
                    return lance.LanceDefID;
                case UnitDef_MDD unit:
                    return unit.UnitDefID;
                case PilotDef_MDD pilot:
                    return pilot.PilotDefID;
                case DynamicLanceDifficulty_MDD dynamic:
                    return dynamic.DynamicLanceDifficultyID.ToString("D10");
                default:
                    return item?.ToString() ?? string.Empty;
            }
        }

        // FNV-1a: stable across machines, unlike string.GetHashCode.
        public static int Hash(int seed, string text)
        {
            unchecked
            {
                uint hash = 2166136261u ^ (uint)seed;
                foreach (char c in text)
                {
                    hash = (hash ^ c) * 16777619u;
                }
                return (int)hash;
            }
        }
    }
}
