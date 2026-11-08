using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Data;
using UnityEngine;
using Random = System.Random;

namespace CoopSkirmish
{
    /// <summary>
    /// Generated enemy lances (spec/20): a faction and a role pick each unit by weight from every
    /// usable 'Mech in era, within the lance budget, preferring variety. Sometimes a faction's
    /// signature formation is fielded instead. Inner Sphere lances are four units, Clan Stars five.
    /// Host only; the result goes out as ordinary units.
    /// </summary>
    internal static class ForceGenerator
    {
        public const float FormationChance = 0.2f;

        /// <summary>Clan Stars may cost this much more than the lance budget; the Clan pack's own Stars run 1.4-2.3x.</summary>
        public const float ClanBudgetFactor = 1.8f;
        private const int Attempts = 60;
        private const int MemorySize = 30;

        // Recently fielded 'Mechs, oldest first; they are picked less often.
        private static readonly Queue<string> recent = new Queue<string>();

        private static readonly Random rng = new Random();

        internal sealed class Result
        {
            public string Name;
            public List<MechDef> Mechs = new List<MechDef>();
        }

        /// <summary>"mechdef_coop_c_madcat_Prime" -> "madcat"; other ids as VariantBuilder.ChassisKey.</summary>
        public static string Key(string mechId)
        {
            if (mechId != null && mechId.StartsWith(ClanPack.MechPrefix))
            {
                string rest = mechId.Substring(ClanPack.MechPrefix.Length);
                int cut = rest.IndexOf('_');
                return (cut < 0 ? rest : rest.Substring(0, cut)).ToLowerInvariant();
            }
            return VariantBuilder.ChassisKey(mechId ?? "");
        }

        /// <summary>Picks the match's faction: a fixed choice, or Random within the opposition and era.</summary>
        public static FactionInfo PickFaction(EnemyFaction setting, Opposition opposition, Era era) =>
            PickFaction(setting, opposition, era, ClanPack.Installed, rng);

        public static FactionInfo PickFaction(EnemyFaction setting, Opposition opposition, Era era, bool clanPack, Random random)
        {
            if (setting != EnemyFaction.Random)
            {
                return Factions.Info(setting);
            }
            int end = ForceVariety.EndYear(era);
            bool clansHere = clanPack && opposition != Opposition.InnerSphere
                             && (opposition == Opposition.Clan || end >= 3050);
            var choices = Factions.All.Where(f => f.Id != EnemyFaction.Random && f.Id != EnemyFaction.StockLances)
                .Where(f => f.Clan ? clansHere && (opposition == Opposition.Clan || f.FirstYear <= end) : opposition != Opposition.Clan)
                .Where(f => f.Clan || f.FirstYear <= end)
                .ToList();
            return choices.Count == 0 ? Factions.Info(EnemyFaction.Mercenary) : choices[random.Next(choices.Count)];
        }

        public static LanceRole PickRole(LanceRole setting) => PickRole(setting, rng);

        public static LanceRole PickRole(LanceRole setting, Random random)
        {
            if (setting != LanceRole.Random)
            {
                return setting;
            }
            // Battle lances are the most common, assault and recon the least.
            var bag = new[] { LanceRole.Battle, LanceRole.Battle, LanceRole.Battle, LanceRole.Striker, LanceRole.Striker,
                              LanceRole.FireSupport, LanceRole.FireSupport, LanceRole.Assault, LanceRole.Recon, LanceRole.Garrison };
            return bag[random.Next(bag.Length)];
        }

        /// <summary>Every 'Mech this faction may field in the era.</summary>
        public static List<MechDef> Pool(DataManager dm, FactionInfo faction, Era era)
        {
            return dm.MechDefs.Select(e => e.Value)
                .Where(m => m?.Description != null && m.Chassis != null)
                .Where(m => faction.Clan ? m.Description.Id.StartsWith(ClanPack.MechPrefix) : !ClanStars.IsClanMech(m))
                .Where(m => !m.Description.Id.Contains("_fp_") && !m.Description.Id.Contains("DUMMY"))
                .Where(m => m.Description.Id.StartsWith(VariantBuilder.MechPrefix) || m.Description.Id.StartsWith(ClanPack.MechPrefix)
                            || (MechValidationRules.MechIsValidForSkirmish(m, false) && dm.ContentPackIndex.IsResourceOwned(m.Description.Id)))
                .Where(m => ForceVariety.InEra(m.Description.Id, era))
                .Where(m => faction.Id != EnemyFaction.ComStar || VariantBuilder.YearOf(m.Description.Id) <= 2780 || m.Description.Id.StartsWith(VariantBuilder.MechPrefix))
                .ToList();
        }

        public static Result Generate(DataManager dm, FactionInfo faction, LanceRole role, Era era, int budget)
        {
            int size = faction.Clan ? ClanStars.StarSize : ClanStars.LanceSize;
            if (faction.Clan)
            {
                budget = (int)Mathf.Min(int.MaxValue / 2f, budget * ClanBudgetFactor);
            }
            var pool = Pool(dm, faction, era);
            if (pool.Count == 0)
            {
                return null;
            }
            if (rng.NextDouble() < FormationChance)
            {
                var formation = Formation(dm, faction, role, pool, budget);
                if (formation != null)
                {
                    Remember(formation.Mechs);
                    return formation;
                }
            }
            Result best = null;
            int bestCost = int.MaxValue;
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                var lance = new List<MechDef>();
                for (int slot = 0; slot < size; slot++)
                {
                    var band = Band(role, slot);
                    var pick = Pick(pool, faction, role, band, lance);
                    if (pick != null)
                    {
                        lance.Add(pick);
                    }
                }
                int cost = lance.Sum(m => m.Description.Cost);
                if (lance.Count == size && cost <= budget)
                {
                    best = new Result { Mechs = lance };
                    break;
                }
                if (lance.Count > 0 && (best == null || lance.Count > best.Mechs.Count || (lance.Count == best.Mechs.Count && cost < bestCost)))
                {
                    best = new Result { Mechs = lance };
                    bestCost = cost;
                }
            }
            if (best == null)
            {
                return null;
            }
            best.Name = $"{faction.Name} {Factions.RoleNames[(int)role].ToLowerInvariant()} {(faction.Clan ? "Star" : "lance")}";
            Remember(best.Mechs);
            return best;
        }

        private static int[] Band(LanceRole role, int slot)
        {
            var bands = Factions.Bands[role == LanceRole.Random ? LanceRole.Battle : role];
            return bands[Mathf.Min(slot, bands.Length - 1)];
        }

        private static MechDef Pick(List<MechDef> pool, FactionInfo faction, LanceRole role, int[] band, List<MechDef> lance)
        {
            var fits = pool.Where(m => m.Chassis.Tonnage >= band[0] && m.Chassis.Tonnage <= band[1]).ToList();
            if (fits.Count == 0)
            {
                fits = pool;
            }
            var weights = fits.Select(m => Weight(m, faction, role, lance)).ToList();
            float total = weights.Sum();
            if (total <= 0f)
            {
                return null;
            }
            float roll = (float)rng.NextDouble() * total;
            for (int i = 0; i < fits.Count; i++)
            {
                roll -= weights[i];
                if (roll <= 0f)
                {
                    return fits[i];
                }
            }
            return fits[fits.Count - 1];
        }

        /// <summary>How likely a 'Mech is for this faction, role and lance so far.</summary>
        public static float Weight(MechDef mech, FactionInfo faction, LanceRole role, List<MechDef> lance)
        {
            string id = mech.Description.Id;
            string key = Key(id);
            float w = 1f;
            if (faction.HouseTag != null && mech.MechTags != null && mech.MechTags.Contains(faction.HouseTag))
            {
                w *= 3f;
            }
            if (faction.Favoured.Contains(key))
            {
                w *= 4f;
            }
            if (faction.Id == EnemyFaction.Pirates && VariantBuilder.YearOf(id) <= 2850)
            {
                w *= 2f;
            }
            int lrms = mech.Inventory?.Count(r => (r.ComponentDefID ?? "").Contains("_LRM")) ?? 0;
            if (role == LanceRole.FireSupport)
            {
                w *= lrms >= 2 ? 5f : lrms == 1 ? 2f : 0.3f;
            }
            if (role == LanceRole.Garrison && faction.Clan && key.EndsWith("iic"))
            {
                w *= 4f;
            }
            if (role == LanceRole.Recon && mech.MechTags != null && mech.MechTags.Contains("unit_jumpOK"))
            {
                w *= 1.5f;
            }
            if (lance.Any(m => m.Description.Id == id))
            {
                w *= 0.1f;
            }
            else if (lance.Any(m => Key(m.Description.Id) == key))
            {
                w *= 0.4f;
            }
            if (recent.Contains(id))
            {
                w *= 0.25f;
            }
            return w;
        }

        private static Result Formation(DataManager dm, FactionInfo faction, LanceRole role, List<MechDef> pool, int budget)
        {
            var options = faction.Formations.Where(f => role == LanceRole.Random || f.Role == role).ToList();
            if (options.Count == 0)
            {
                return null;
            }
            var formation = options[rng.Next(options.Count)];
            var mechs = new List<MechDef>();
            foreach (string chassis in formation.Chassis)
            {
                var family = pool.Where(m => Key(m.Description.Id) == chassis && !mechs.Contains(m)).ToList();
                if (family.Count == 0)
                {
                    family = pool.Where(m => Key(m.Description.Id) == chassis).ToList();
                }
                if (family.Count == 0)
                {
                    return null; // not in era or DLC not owned
                }
                mechs.Add(family[rng.Next(family.Count)]);
            }
            if (mechs.Sum(m => m.Description.Cost) > budget * 1.15f)
            {
                return null;
            }
            return new Result { Name = formation.Name, Mechs = mechs };
        }

        private static void Remember(IEnumerable<MechDef> mechs)
        {
            foreach (var mech in mechs)
            {
                recent.Enqueue(mech.Description.Id);
                while (recent.Count > MemorySize)
                {
                    recent.Dequeue();
                }
            }
        }
    }
}
