using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Data;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// Field refits that put the mod's weapons on AI mechs (spec/14 section 5). A kit swaps a
    /// whole weapon family and its ammo, so a refit mech can always fire what it carries.
    /// Runs on the host only; the refit MechDef's JSON travels to guests with the lance.
    /// Weights may rise by up to a ton or two: combat does not check tonnage, and these are
    /// AI field refits rather than mech-lab builds.
    /// </summary>
    internal static class AiRefit
    {
        private class Kit
        {
            public string Name;
            public Dictionary<string, string> Weapons = new Dictionary<string, string>();
            public Dictionary<string, string> Ammo = new Dictionary<string, string>();
            /// <summary>Stock ids whose presence blocks the kit (a family it can't fully convert).</summary>
            public string[] Blockers = new string[0];
        }

        private const string SrmAmmo = "Ammo_AmmunitionBox_Generic_SRM";
        private const string LrmAmmo = "Ammo_AmmunitionBox_Generic_LRM";

        private static readonly Kit[] Kits =
        {
            new Kit
            {
                Name = "Streak",
                Weapons = { ["SRM2"] = "Weapon_Coop_StreakSRM2", ["SRM4"] = "Weapon_Coop_StreakSRM4", ["SRM6"] = "Weapon_Coop_StreakSRM6" },
                Ammo = { [SrmAmmo] = "Ammo_AmmunitionBox_CoopStreakSRM" }
            },
            new Kit
            {
                Name = "MRM",
                Weapons = { ["LRM10"] = "Weapon_Coop_MRM10", ["LRM20"] = "Weapon_Coop_MRM20" },
                Ammo = { [LrmAmmo] = "Ammo_AmmunitionBox_CoopMRM" },
                Blockers = new[] { "LRM5", "LRM15" }
            },
            new Kit
            {
                Name = "Light Gauss",
                Weapons = { ["Gauss"] = "Weapon_Coop_LightGauss" },
                Ammo = { ["Ammo_AmmunitionBox_Generic_GAUSS"] = "Ammo_AmmunitionBox_CoopLightGauss" }
            },
            new Kit
            {
                Name = "Rotary AC/2",
                Weapons = { ["AC2"] = "Weapon_Coop_RAC2" },
                Ammo = { ["Ammo_AmmunitionBox_Generic_AC2"] = "Ammo_AmmunitionBox_CoopRAC2" }
            },
            new Kit { Name = "Light AC/5", Weapons = { ["AC5"] = "Weapon_Coop_LAC5" } },
            new Kit { Name = "Heavy PPC", Weapons = { ["PPC"] = "Weapon_Coop_HeavyPPC" } },
            new Kit { Name = "Light PPC", Weapons = { ["PPC"] = "Weapon_Coop_LightPPC" } },
            new Kit { Name = "Support weapons", Weapons = { ["MachineGun"] = "Weapon_Coop_HeavyMG", ["Flamer"] = "Weapon_Coop_ERFlamer" } },
        };

        /// <summary>Chance that an AI mech gets refitted, by difficulty.</summary>
        private static float Chance(Difficulty difficulty)
        {
            switch (difficulty)
            {
                case Difficulty.Green:
                    return 0.15f;
                case Difficulty.Veteran:
                    return 0.5f;
                case Difficulty.Elite:
                    return 0.7f;
                default:
                    return 0.3f;
            }
        }

        /// <summary>A refitted copy of the mech, or the mech itself when it is left stock.</summary>
        public static MechDef Maybe(DataManager dataManager, MechDef mech, Difficulty difficulty)
        {
            if (!CoopSettings.AiRefits || mech == null || UnityEngine.Random.value >= Chance(difficulty))
            {
                return mech;
            }
            try
            {
                var json = JObject.Parse(mech.ToJSON());
                var inventory = json["inventory"] as JArray;
                if (inventory == null)
                {
                    return mech;
                }
                var applied = new List<string>();
                var kits = Kits.Where(k => Applies(k, inventory)).OrderBy(_ => UnityEngine.Random.value).Take(2).ToList();
                foreach (var kit in kits)
                {
                    Apply(kit, inventory);
                    applied.Add(kit.Name);
                }
                if (AddSpecials(inventory, applied) == 0 && applied.Count == 0)
                {
                    return mech;
                }
                var description = json["Description"] as JObject;
                if (description != null)
                {
                    description["UIName"] = $"{description["UIName"]} (refit)";
                    description["Details"] = $"AI field refit: {string.Join(", ", applied.ToArray())}. {description["Details"]}";
                }
                var refit = new MechDef();
                refit.FromJSON(json.ToString(Newtonsoft.Json.Formatting.None));
                refit.DataManager = dataManager;
                refit.Refresh();
                Log.Info($"AI refit {mech.Description.Id}: {string.Join(", ", applied.ToArray())}");
                return refit;
            }
            catch (Exception ex)
            {
                Log.Error($"AI refit of {mech.Description.Id} failed, using it stock: {ex.Message}");
                return mech;
            }
        }

        private static string Family(string componentId)
        {
            // Stock ids look like Weapon_<Family>_<Size>_<n>-<Maker>, e.g. Weapon_SRM_SRM4_0-STOCK.
            if (componentId == null || !componentId.StartsWith("Weapon_"))
            {
                return null;
            }
            var parts = componentId.Split('_');
            return parts.Length >= 3 ? parts[2] : null;
        }

        private static IEnumerable<JObject> Items(JArray inventory) => inventory.OfType<JObject>();

        private static string Id(JObject item) => (string)item["ComponentDefID"];

        private static bool Applies(Kit kit, JArray inventory)
        {
            var families = Items(inventory).Select(i => Family(Id(i))).Where(f => f != null).ToList();
            return families.Any(f => kit.Weapons.ContainsKey(f)) && !families.Any(f => kit.Blockers.Contains(f));
        }

        private static void Apply(Kit kit, JArray inventory)
        {
            foreach (var item in Items(inventory))
            {
                string id = Id(item);
                string family = Family(id);
                if (family != null && kit.Weapons.TryGetValue(family, out string weapon))
                {
                    item["ComponentDefID"] = weapon;
                }
                else if (id != null && kit.Ammo.TryGetValue(id, out string ammo))
                {
                    item["ComponentDefID"] = ammo;
                }
            }
        }

        // Missile boats may also get Artemis IV, an iNarc in place of one SRM launcher, or an
        // Inferno bin in place of a spare SRM bin.
        private static int AddSpecials(JArray inventory, List<string> applied)
        {
            int added = 0;
            var items = Items(inventory).ToList();
            var srm = items.Where(i => Family(Id(i))?.StartsWith("SRM") == true && Id(i).StartsWith("Weapon_SRM")).ToList();
            var srmBoxes = items.Where(i => Id(i) == SrmAmmo).ToList();
            bool missiles = items.Any(i => Id(i)?.StartsWith("Weapon_LRM") == true || Id(i)?.StartsWith("Weapon_SRM") == true
                                           || Id(i)?.StartsWith("Weapon_Coop_MRM") == true || Id(i)?.StartsWith("Weapon_Coop_Streak") == true);
            if (missiles && UnityEngine.Random.value < 0.4f)
            {
                inventory.Add(new JObject
                {
                    ["MountedLocation"] = "CenterTorso", ["ComponentDefID"] = "Gear_Coop_ArtemisIV", ["SimGameUID"] = null,
                    ["ComponentDefType"] = "Upgrade", ["HardpointSlot"] = -1, ["GUID"] = null, ["DamageLevel"] = "Functional",
                    ["prefabName"] = null, ["hasPrefabName"] = false
                });
                applied.Add("Artemis IV");
                added++;
            }
            bool lrm = items.Any(i => Id(i)?.StartsWith("Weapon_LRM") == true || Id(i)?.StartsWith("Weapon_Coop_MRM") == true);
            if (lrm && srm.Count >= 2 && srmBoxes.Count >= 2 && UnityEngine.Random.value < 0.4f)
            {
                srm[0]["ComponentDefID"] = "Weapon_Coop_INarc";
                srmBoxes[0]["ComponentDefID"] = "Ammo_AmmunitionBox_CoopINarc";
                srmBoxes.RemoveAt(0);
                applied.Add("iNarc");
                added++;
            }
            if (srm.Count >= 1 && srmBoxes.Count >= 2 && UnityEngine.Random.value < 0.4f)
            {
                srmBoxes[0]["ComponentDefID"] = "Ammo_AmmunitionBox_CoopInfernoSRM";
                applied.Add("Inferno ammo");
                added++;
            }
            return added;
        }
    }
}
