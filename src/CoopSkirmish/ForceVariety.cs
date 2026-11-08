using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Data;
using UnityEngine;

namespace CoopSkirmish
{
    internal enum Era
    {
        Any,
        StarLeague,
        SuccessionWars,
        ClanInvasion,
        CivilWar
    }

    /// <summary>
    /// Era filtering and variety for the AI's 'Mechs (spec/20). A stock lance's 'Mech is often
    /// swapped for another variant of the same chassis, and always when it is out of era, so a
    /// silhouette doesn't give the loadout away. Clan pack 'Mechs are exempt: the host's Clan
    /// opposition choice works in any era.
    /// </summary>
    internal static class ForceVariety
    {
        public static readonly string[] EraNames = { "Any era", "Star League", "Succession Wars", "Clan Invasion", "Civil War" };
        public static readonly string[] EraYears = { "", "2571-2780", "2781-3049", "3050-3061", "3062-3081" };

        /// <summary>Chance a stock 'Mech is swapped for another variant of its chassis.</summary>
        public const float SwapChance = 0.7f;

        public static int EndYear(Era era)
        {
            switch (era)
            {
                case Era.StarLeague: return 2780;
                case Era.SuccessionWars: return 3049;
                case Era.ClanInvasion: return 3061;
                case Era.CivilWar: return 3081;
                default: return int.MaxValue;
            }
        }

        /// <summary>Whether a 'Mech may appear in the era.</summary>
        public static bool InEra(string mechId, Era era) =>
            era == Era.Any || (mechId ?? "").StartsWith(ClanPack.MechPrefix) || VariantBuilder.YearOf(mechId) <= EndYear(era);

        /// <summary>Every usable variant of a chassis: owned stock ones and built ones.</summary>
        public static List<MechDef> Family(DataManager dm, string chassisKey)
        {
            return dm.MechDefs.Select(e => e.Value)
                .Where(m => m?.Description != null && VariantBuilder.ChassisKey(m.Description.Id) == chassisKey)
                .Where(m => m.Description.Id.StartsWith(VariantBuilder.MechPrefix) || MechValidationRules.MechIsValidForSkirmish(m, false))
                .Where(m => DlcShare.MechAllowed(dm, m))
                .ToList();
        }

        /// <summary>The 'Mech to field instead of a lance's stock pick; null if nothing fits the era.</summary>
        public static MechDef Vary(DataManager dm, MechDef stock, Era era, ICollection<string> usedInLance)
        {
            string id = stock.Description.Id;
            if (id.StartsWith(ClanPack.MechPrefix))
            {
                // Clan 'Mechs swap among their own configurations (Prime, A, B, ...); era never removes them.
                if (Random.value >= SwapChance)
                {
                    return stock;
                }
                string key = ForceGenerator.Key(id);
                var configs = dm.MechDefs.Select(e => e.Value)
                    .Where(m => m?.Description != null && m.Description.Id.StartsWith(ClanPack.MechPrefix)
                                && ForceGenerator.Key(m.Description.Id) == key && !usedInLance.Contains(m.Description.Id))
                    .ToList();
                return configs.Count == 0 ? stock : configs[Random.Range(0, configs.Count)];
            }
            bool fits = InEra(id, era);
            if (fits && Random.value >= SwapChance)
            {
                return stock;
            }
            var family = Family(dm, VariantBuilder.ChassisKey(id)).Where(m => InEra(m.Description.Id, era)).ToList();
            var fresh = family.Where(m => !usedInLance.Contains(m.Description.Id)).ToList();
            var pool = fresh.Count > 0 ? fresh : family;
            if (pool.Count == 0 && !fits)
            {
                // Nothing of this chassis in the era: a same-weight 'Mech that is.
                float tons = stock.Chassis?.Tonnage ?? 50f;
                pool = dm.MechDefs.Select(e => e.Value)
                    .Where(m => m?.Chassis != null && Mathf.Abs(m.Chassis.Tonnage - tons) <= 5f && !m.Description.Id.StartsWith(ClanPack.MechPrefix)
                                && InEra(m.Description.Id, era) && !usedInLance.Contains(m.Description.Id)
                                && (m.Description.Id.StartsWith(VariantBuilder.MechPrefix) || MechValidationRules.MechIsValidForSkirmish(m, false))
                                && DlcShare.MechAllowed(dm, m))
                    .ToList();
            }
            if (pool.Count == 0)
            {
                return fits ? stock : null;
            }
            return pool[Random.Range(0, pool.Count)];
        }
    }
}
