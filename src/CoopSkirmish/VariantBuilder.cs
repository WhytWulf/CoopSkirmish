using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Data;
using Harmony;
using HBS.Data;

namespace CoopSkirmish
{
    /// <summary>
    /// Builds the canon variants in <see cref="VariantTable"/> inside the game (spec/20). Each one
    /// clones its stock base 'Mech and chassis, swaps in the listed weapons, ammo and jump jets,
    /// adds hardpoints where the loadout needs them, then balances armor and heat sinks to the
    /// chassis tonnage. A variant whose base is not loaded (DLC not owned) is simply not built.
    /// Every machine builds the same variants from the same table, so units sent as JSON resolve.
    /// </summary>
    internal static class VariantBuilder
    {
        public const string MechPrefix = "mechdef_coopv_";
        public const string ChassisPrefix = "chassisdef_coopv_";
        public const string VariantTag = "unit_coop_variant";
        private const float ArmorPerTon = 80f;

        private static readonly Dictionary<string, string> Codes = new Dictionary<string, string>
        {
            { "SL", "Weapon_Laser_SmallLaser_0-STOCK" }, { "ML", "Weapon_Laser_MediumLaser_0-STOCK" }, { "LL", "Weapon_Laser_LargeLaser_0-STOCK" },
            { "ERSL", "Weapon_Laser_SmallLaserER_0-STOCK" }, { "ERML", "Weapon_Laser_MediumLaserER_0-STOCK" }, { "ERLL", "Weapon_Laser_LargeLaserER_0-STOCK" },
            { "SPL", "Weapon_Laser_SmallLaserPulse_0-STOCK" }, { "MPL", "Weapon_Laser_MediumLaserPulse_0-STOCK" }, { "LPL", "Weapon_Laser_LargeLaserPulse_0-STOCK" },
            { "PPC", "Weapon_PPC_PPC_0-STOCK" }, { "ERPPC", "Weapon_PPC_PPCER_0-STOCK" },
            { "MG", "Weapon_MachineGun_MachineGun_0-STOCK" }, { "FL", "Weapon_Flamer_Flamer_0-STOCK" },
            { "AC2", "Weapon_Autocannon_AC2_0-STOCK" }, { "AC5", "Weapon_Autocannon_AC5_0-STOCK" },
            { "AC10", "Weapon_Autocannon_AC10_0-STOCK" }, { "AC20", "Weapon_Autocannon_AC20_0-STOCK" }, { "GR", "Weapon_Gauss_Gauss_0-STOCK" },
            { "LRM5", "Weapon_LRM_LRM5_0-STOCK" }, { "LRM10", "Weapon_LRM_LRM10_0-STOCK" }, { "LRM15", "Weapon_LRM_LRM15_0-STOCK" }, { "LRM20", "Weapon_LRM_LRM20_0-STOCK" },
            { "SRM2", "Weapon_SRM_SRM2_0-STOCK" }, { "SRM4", "Weapon_SRM_SRM4_0-STOCK" }, { "SRM6", "Weapon_SRM_SRM6_0-STOCK" },
            { "A_AC2", "Ammo_AmmunitionBox_Generic_AC2" }, { "A_AC5", "Ammo_AmmunitionBox_Generic_AC5" }, { "A_AC10", "Ammo_AmmunitionBox_Generic_AC10" },
            { "A_AC20", "Ammo_AmmunitionBox_Generic_AC20" }, { "A_GR", "Ammo_AmmunitionBox_Generic_GAUSS" }, { "A_LRM", "Ammo_AmmunitionBox_Generic_LRM" },
            { "A_SRM", "Ammo_AmmunitionBox_Generic_SRM" }, { "A_MG", "Ammo_AmmunitionBox_Generic_MG" }, { "A_FL", "Ammo_AmmunitionBox_Generic_Flamer" },
        };

        public const string HeatSink = "Gear_HeatSink_Generic_Standard";
        public const string DoubleHeatSink = "Gear_HeatSink_Generic_Double";
        private static readonly string[] JumpJets = { "Gear_JumpJet_Generic_Standard", "Gear_JumpJet_Generic_Heavy", "Gear_JumpJet_Generic_Assault" };

        private static readonly Dictionary<string, ChassisLocations> Locations = new Dictionary<string, ChassisLocations>
        {
            { "H", ChassisLocations.Head }, { "CT", ChassisLocations.CenterTorso }, { "LT", ChassisLocations.LeftTorso }, { "RT", ChassisLocations.RightTorso },
            { "LA", ChassisLocations.LeftArm }, { "RA", ChassisLocations.RightArm }, { "LL", ChassisLocations.LeftLeg }, { "RL", ChassisLocations.RightLeg },
        };

        // Where a component goes when its location is full.
        private static readonly Dictionary<ChassisLocations, ChassisLocations[]> Overflow = new Dictionary<ChassisLocations, ChassisLocations[]>
        {
            { ChassisLocations.LeftArm, new[] { ChassisLocations.LeftTorso, ChassisLocations.CenterTorso, ChassisLocations.RightTorso } },
            { ChassisLocations.RightArm, new[] { ChassisLocations.RightTorso, ChassisLocations.CenterTorso, ChassisLocations.LeftTorso } },
            { ChassisLocations.Head, new[] { ChassisLocations.CenterTorso, ChassisLocations.LeftTorso, ChassisLocations.RightTorso } },
            { ChassisLocations.CenterTorso, new[] { ChassisLocations.LeftTorso, ChassisLocations.RightTorso } },
            { ChassisLocations.LeftTorso, new[] { ChassisLocations.CenterTorso, ChassisLocations.LeftLeg, ChassisLocations.LeftArm, ChassisLocations.RightTorso } },
            { ChassisLocations.RightTorso, new[] { ChassisLocations.CenterTorso, ChassisLocations.RightLeg, ChassisLocations.RightArm, ChassisLocations.LeftTorso } },
            { ChassisLocations.LeftLeg, new[] { ChassisLocations.LeftTorso, ChassisLocations.CenterTorso } },
            { ChassisLocations.RightLeg, new[] { ChassisLocations.RightTorso, ChassisLocations.CenterTorso } },
        };

        private static readonly ChassisLocations[] FillOrder =
        {
            ChassisLocations.LeftTorso, ChassisLocations.RightTorso, ChassisLocations.CenterTorso, ChassisLocations.LeftLeg,
            ChassisLocations.RightLeg, ChassisLocations.LeftArm, ChassisLocations.RightArm, ChassisLocations.Head
        };

        private static readonly string[] HouseTags = { "Davion", "Kurita", "Liao", "Marik", "Steiner" };

        private static bool loading;
        private static readonly List<Action> waiting = new List<Action>();

        /// <summary>Built variant ids by base chassis key ("wolverine"), for the AI's variety picks.</summary>
        public static readonly Dictionary<string, List<string>> ByChassis = new Dictionary<string, List<string>>();

        /// <summary>Intro year of each built variant.</summary>
        public static readonly Dictionary<string, int> Years = new Dictionary<string, int>();

        /// <summary>The stock 'Mech a built variant is made from; null for any other id.</summary>
        public static string BaseOf(string mechId)
        {
            if (mechId == null || !mechId.StartsWith(MechPrefix))
            {
                return null;
            }
            if (bases == null)
            {
                var map = new Dictionary<string, string>();
                foreach (var spec in VariantTable.Variants)
                {
                    map[VariantId(spec)] = spec.Base;
                }
                bases = map;
            }
            return bases.TryGetValue(mechId, out var b) ? b : null;
        }

        private static Dictionary<string, string> bases;

        public static string VariantId(VariantTable.Spec spec) => MechPrefix + ChassisKey(spec.Base) + "_" + spec.Variant;

        /// <summary>"mechdef_wolverine_WVR-6R" -> "wolverine".</summary>
        public static string ChassisKey(string mechId)
        {
            string rest = mechId.StartsWith(MechPrefix) ? mechId.Substring(MechPrefix.Length)
                : mechId.StartsWith("mechdef_") ? mechId.Substring("mechdef_".Length) : mechId;
            int cut = rest.IndexOf('_');
            return (cut < 0 ? rest : rest.Substring(0, cut)).ToLowerInvariant();
        }

        public static IEnumerable<string> ComponentIds() =>
            Codes.Values.Concat(new[] { HeatSink, DoubleHeatSink }).Concat(JumpJets).Distinct();

        /// <summary>Loads the bases and components, builds what it can, then calls back.</summary>
        public static void Ensure(DataManager dm, Action done)
        {
            if (dm == null)
            {
                return;
            }
            if (done != null)
            {
                waiting.Add(done);
            }
            if (loading)
            {
                return;
            }
            loading = true;
            try
            {
                var request = dm.CreateLoadRequest(_ => Finish(dm), false);
                foreach (string id in ComponentIds())
                {
                    request.AddBlindLoadRequest(TypeOf(id), id, false);
                }
                foreach (string baseId in VariantTable.Variants.Select(v => v.Base).Distinct())
                {
                    if (dm.ContentPackIndex == null || dm.ContentPackIndex.IsResourceOwned(baseId))
                    {
                        request.AddBlindLoadRequest(BattleTechResourceType.MechDef, baseId, false);
                    }
                }
                request.ProcessRequests();
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                Finish(dm);
            }
        }

        private static void Finish(DataManager dm)
        {
            loading = false;
            BuildAll(dm);
            var callbacks = waiting.ToList();
            waiting.Clear();
            foreach (var callback in callbacks)
            {
                try
                {
                    callback();
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
            }
        }

        private static BattleTechResourceType TypeOf(string id) =>
            id.StartsWith("Weapon_") ? BattleTechResourceType.WeaponDef
            : id.StartsWith("Ammo_") ? BattleTechResourceType.AmmunitionBoxDef
            : id.Contains("JumpJet") ? BattleTechResourceType.JumpJetDef
            : BattleTechResourceType.HeatSinkDef;

        /// <summary>Builds every variant whose base and parts are loaded; skips ones already built.</summary>
        public static int BuildAll(DataManager dm)
        {
            int built = 0, skipped = 0;
            var mechStore = Traverse.Create(dm).Field("mechDefs").GetValue<DictionaryStore<MechDef>>();
            var chassisStore = Traverse.Create(dm).Field("chassisDefs").GetValue<DictionaryStore<ChassisDef>>();
            if (mechStore == null || chassisStore == null)
            {
                Log.Error("Variants: the data manager's stores were not found");
                return 0;
            }
            foreach (var spec in VariantTable.Variants)
            {
                string id = VariantId(spec);
                if (dm.MechDefs.Exists(id))
                {
                    Remember(spec, id);
                    continue;
                }
                if (dm.MechDefs.Exists("mechdef_" + ChassisKey(spec.Base) + "_" + spec.Variant))
                {
                    continue; // the game already has this variant
                }
                try
                {
                    string why = Build(dm, spec, mechStore, chassisStore);
                    if (why == null)
                    {
                        built++;
                        Remember(spec, id);
                    }
                    else
                    {
                        skipped++;
                        Log.Info($"Variant {spec.Variant} skipped: {why}");
                    }
                }
                catch (Exception ex)
                {
                    skipped++;
                    Log.Error($"Variant {spec.Variant}: {ex.Message}");
                }
            }
            if (built > 0 || skipped > 0)
            {
                Log.Info($"Variants: {built} built, {skipped} skipped, {Years.Count} available");
            }
            return built;
        }

        private static void Remember(VariantTable.Spec spec, string id)
        {
            string key = ChassisKey(spec.Base);
            if (!ByChassis.TryGetValue(key, out var list))
            {
                ByChassis[key] = list = new List<string>();
            }
            if (!list.Contains(id))
            {
                list.Add(id);
            }
            Years[id] = spec.Year;
        }

        internal sealed class Part
        {
            public ChassisLocations Location;
            public MechComponentDef Def;
            public ComponentType Type;
        }

        /// <summary>Parses "RA:LL,ML; LT:SRM6". Returns null and the reason if a code is unknown.</summary>
        public static List<KeyValuePair<string, string>> Parse(string loadout, out string error)
        {
            error = null;
            var result = new List<KeyValuePair<string, string>>();
            foreach (string group in (loadout ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var halves = group.Split(':');
                if (halves.Length != 2 || !Locations.ContainsKey(halves[0].Trim()))
                {
                    error = $"bad location group '{group.Trim()}'";
                    return null;
                }
                foreach (string code in halves[1].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!Codes.ContainsKey(code.Trim()))
                    {
                        error = $"unknown code '{code.Trim()}'";
                        return null;
                    }
                    result.Add(new KeyValuePair<string, string>(halves[0].Trim(), code.Trim()));
                }
            }
            return result;
        }

        private static MechComponentDef Component(DataManager dm, string id, out ComponentType type)
        {
            type = ComponentType.NotSet;
            if (id.StartsWith("Weapon_") && dm.WeaponDefs.TryGet(id, out var weapon)) { type = ComponentType.Weapon; return weapon; }
            if (id.StartsWith("Ammo_") && dm.AmmoBoxDefs.TryGet(id, out var ammo)) { type = ComponentType.AmmunitionBox; return ammo; }
            if (id.Contains("JumpJet") && dm.JumpJetDefs.TryGet(id, out var jet)) { type = ComponentType.JumpJet; return jet; }
            if (id.Contains("HeatSink") && dm.HeatSinkDefs.TryGet(id, out var sink)) { type = ComponentType.HeatSink; return sink; }
            return null;
        }

        private static string Build(DataManager dm, VariantTable.Spec spec, DictionaryStore<MechDef> mechStore, DictionaryStore<ChassisDef> chassisStore)
        {
            if (!dm.MechDefs.TryGet(spec.Base, out var baseMech))
            {
                return "base not loaded (DLC not owned?)";
            }
            baseMech.DataManager = dm;
            baseMech.Refresh();
            var chassis = baseMech.Chassis;
            if (chassis == null)
            {
                return "base chassis not loaded";
            }
            var codes = Parse(spec.Loadout, out string error);
            if (codes == null)
            {
                return error;
            }

            // Fixed and non-swappable equipment of the base stays.
            var kept = baseMech.Inventory.Where(r => r.IsFixed || (r.ComponentDefType != ComponentType.Weapon
                && r.ComponentDefType != ComponentType.AmmunitionBox && r.ComponentDefType != ComponentType.HeatSink
                && r.ComponentDefType != ComponentType.JumpJet)).ToList();
            var keptDefs = kept.Select(r => r.Def).Where(d => d != null).ToList();

            var wanted = new List<Part>();
            foreach (var pair in codes)
            {
                var def = Component(dm, Codes[pair.Value], out var type);
                if (def == null)
                {
                    return $"{pair.Value} not loaded";
                }
                wanted.Add(new Part { Location = Locations[pair.Key], Def = def, Type = type });
            }
            int jets = Math.Min(spec.JumpJets, chassis.MaxJumpjets);
            if (jets > 0)
            {
                string jetId = baseMech.Inventory.FirstOrDefault(r => r.ComponentDefType == ComponentType.JumpJet)?.ComponentDefID
                               ?? (chassis.Tonnage <= 55 ? JumpJets[0] : chassis.Tonnage <= 85 ? JumpJets[1] : JumpJets[2]);
                var jet = Component(dm, jetId, out _);
                if (jet == null)
                {
                    return "jump jets not loaded";
                }
                var legsFirst = new[] { ChassisLocations.LeftLeg, ChassisLocations.RightLeg, ChassisLocations.LeftTorso, ChassisLocations.RightTorso, ChassisLocations.CenterTorso };
                for (int i = 0; i < jets; i++)
                {
                    wanted.Add(new Part { Location = legsFirst[i % legsFirst.Length], Def = jet, Type = ComponentType.JumpJet });
                }
            }

            // Place by slots, overflowing to neighbours; drop what fits nowhere.
            var used = new Dictionary<ChassisLocations, int>();
            foreach (var r in kept)
            {
                used[r.MountedLocation] = (used.TryGetValue(r.MountedLocation, out int u) ? u : 0) + (r.Def?.InventorySize ?? 1);
            }
            int Free(ChassisLocations loc) => chassis.GetLocationDef(loc).InventorySlots - (used.TryGetValue(loc, out int n) ? n : 0);
            var placed = new List<Part>();
            // Only AllowedLocations counts: game data sets DisallowedLocations to All and the game never reads it.
            foreach (var part in wanted)
            {
                var loc = new[] { part.Location }.Concat(Overflow[part.Location])
                    .Where(l => Free(l) >= part.Def.InventorySize && (part.Def.AllowedLocations & l) != 0).Cast<ChassisLocations?>().FirstOrDefault();
                if (loc == null)
                {
                    Log.Info($"Variant {spec.Variant}: no room for {part.Def.Description.Id}");
                    continue;
                }
                part.Location = loc.Value;
                used[loc.Value] = (used.TryGetValue(loc.Value, out int n) ? n : 0) + part.Def.InventorySize;
                placed.Add(part);
            }

            // Armor and heat sinks to the chassis tonnage.
            var baseArmor = Traverse.Create(baseMech).Field("Locations").GetValue<LocationLoadoutDef[]>();
            var armor = baseArmor.Select(l => new LocationLoadoutDef(l)).ToArray();
            float ArmorTons() => armor.Sum(l => l.AssignedArmor + Math.Max(0f, l.AssignedRearArmor)) / ArmorPerTon;
            float Weight() => chassis.InitialTonnage + keptDefs.Sum(d => d.Tonnage) + placed.Sum(p => p.Def.Tonnage) + ArmorTons();
            while (Weight() > chassis.Tonnage + 0.01f)
            {
                float over = Weight() - chassis.Tonnage;
                float minArmor = baseArmor.Sum(l => l.AssignedArmor + Math.Max(0f, l.AssignedRearArmor)) * 0.5f / ArmorPerTon;
                if (ArmorTons() - over >= minArmor)
                {
                    ScaleArmor(armor, chassis, (ArmorTons() - over) / ArmorTons());
                    break;
                }
                var drop = placed.LastOrDefault(p => p.Type != ComponentType.JumpJet);
                if (drop == null)
                {
                    return "cannot meet the tonnage";
                }
                placed.Remove(drop);
                used[drop.Location] -= drop.Def.InventorySize;
                Log.Info($"Variant {spec.Variant}: dropped {drop.Def.Description.Id} for weight");
            }
            float maxArmorTons = armor.Sum(l => MaxFront(chassis, l.Location) + MaxRear(chassis, l.Location)) / ArmorPerTon;
            float target = Math.Min(maxArmorTons * 0.8f, ArmorTons() + Math.Max(0f, chassis.Tonnage - Weight()));
            if (target > ArmorTons())
            {
                ScaleArmor(armor, chassis, target / Math.Max(0.01f, ArmorTons()));
            }
            var sink = Component(dm, spec.Double ? DoubleHeatSink : HeatSink, out _) ?? Component(dm, HeatSink, out _);
            while (sink != null && chassis.Tonnage - Weight() >= sink.Tonnage - 0.001f)
            {
                var loc = FillOrder.Where(l => Free(l) >= sink.InventorySize).Cast<ChassisLocations?>().FirstOrDefault();
                if (loc == null)
                {
                    break;
                }
                placed.Add(new Part { Location = loc.Value, Def = sink, Type = ComponentType.HeatSink });
                used[loc.Value] = (used.TryGetValue(loc.Value, out int n) ? n : 0) + sink.InventorySize;
            }
            float spare = chassis.Tonnage - Weight();
            if (spare > 0.01f)
            {
                float now = ArmorTons();
                ScaleArmor(armor, chassis, Math.Min(maxArmorTons, now + spare) / Math.Max(0.01f, now));
            }

            // Chassis copy: the variant's name, plus hardpoints for what the loadout mounts.
            var newChassis = new ChassisDef();
            newChassis.FromJSON(chassis.ToJSON());
            string chassisId = ChassisPrefix + ChassisKey(spec.Base) + "_" + spec.Variant;
            var cd = chassis.Description;
            Traverse.Create(newChassis).Property("Description").SetValue(new DescriptionDef(chassisId, cd.Name, cd.Details, cd.Icon, cd.Cost, cd.Rarity, cd.Purchasable, cd.Manufacturer, cd.Model, cd.UIName));
            Traverse.Create(newChassis).Property("VariantName").SetValue(spec.Variant);
            var locations = Traverse.Create(chassis).Field("Locations").GetValue<LocationDef[]>();
            var newLocations = locations.Select(l => WithHardpoints(l, placed.Where(p => p.Location == l.Location && p.Def is WeaponDef)
                .Select(p => ((WeaponDef)p.Def).WeaponCategoryValue).ToList())).ToArray();
            Traverse.Create(newChassis).Field("Locations").SetValue(newLocations);
            newChassis.DataManager = dm;
            newChassis.Refresh();
            chassisStore.Add(chassisId, newChassis);

            // The 'Mech.
            var mech = new MechDef { DataManager = dm }; // FromJSON refreshes the chassis
            mech.FromJSON(baseMech.ToJSON());
            var md = baseMech.Description;
            string name = cd.Name ?? md.Name;
            int cost = md.Cost - baseMech.Inventory.Where(r => !r.IsFixed && r.Def != null).Sum(r => r.Def.Description.Cost)
                       + placed.Sum(p => p.Def.Description.Cost);
            string id = VariantId(spec);
            Traverse.Create(mech).Property("Description").SetValue(new DescriptionDef(id, md.Name, md.Details, md.Icon, Math.Max(cost, md.Cost / 2),
                md.Rarity, md.Purchasable, md.Manufacturer, md.Model, $"{name} {spec.Variant}"));
            Traverse.Create(mech).Property("ChassisID").SetValue(chassisId);
            var slotIndex = new Dictionary<ChassisLocations, int>();
            var inventory = kept.Select(r => new MechComponentRef(r)).ToList();
            foreach (var p in placed)
            {
                int slot = -1;
                if (p.Type == ComponentType.Weapon)
                {
                    slot = slotIndex.TryGetValue(p.Location, out int s) ? s : 0;
                    slotIndex[p.Location] = slot + 1;
                }
                inventory.Add(new MechComponentRef(p.Def.Description.Id, null, p.Type, p.Location, slot));
            }
            mech.SetInventory(inventory.ToArray());
            mech.SetLocations(armor);
            var tags = new HBS.Collections.TagSet(baseMech.MechTags);
            tags.Add(VariantTag);
            if (!string.IsNullOrEmpty(spec.Factions))
            {
                foreach (string house in HouseTags)
                {
                    tags.Remove(house);
                }
                foreach (string faction in spec.Factions.Split(' '))
                {
                    tags.Add(faction);
                }
            }
            Traverse.Create(mech).Property("MechTags").SetValue(tags);
            mech.DataManager = dm;
            mech.Refresh();
            mechStore.Add(id, mech);
            return null;
        }

        private static float MaxFront(ChassisDef chassis, ChassisLocations loc) => chassis.GetLocationDef(loc).MaxArmor;

        private static float MaxRear(ChassisDef chassis, ChassisLocations loc) => Math.Max(0f, chassis.GetLocationDef(loc).MaxRearArmor);

        // Scales every location's armor, keeping front and rear in proportion and within limits; rounds to 5.
        private static void ScaleArmor(LocationLoadoutDef[] armor, ChassisDef chassis, float factor)
        {
            foreach (var l in armor)
            {
                float front = Round5(Math.Min(MaxFront(chassis, l.Location), l.AssignedArmor * factor));
                l.AssignedArmor = l.CurrentArmor = front;
                if (l.AssignedRearArmor > 0f)
                {
                    float rear = Round5(Math.Min(MaxRear(chassis, l.Location), l.AssignedRearArmor * factor));
                    l.AssignedRearArmor = l.CurrentRearArmor = rear;
                }
            }
        }

        private static float Round5(float value) => (float)Math.Floor(value / 5f) * 5f;

        // Adds hardpoints so every weapon has one of its kind (or an omni mount).
        private static LocationDef WithHardpoints(LocationDef location, List<WeaponCategoryValue> needs)
        {
            var hardpoints = (location.Hardpoints ?? new HardpointDef[0]).ToList();
            var free = hardpoints.ToList();
            foreach (var need in needs)
            {
                int at = free.FindIndex(h => !h.Omni && h.WeaponMountValue?.Name == need.Name);
                if (at < 0)
                {
                    at = free.FindIndex(h => h.Omni);
                }
                if (at >= 0)
                {
                    free.RemoveAt(at);
                }
                else
                {
                    hardpoints.Add(new HardpointDef(need, false));
                }
            }
            return new LocationDef(hardpoints.ToArray(), location.Location, location.Tonnage, location.InventorySlots,
                location.MaxArmor, location.MaxRearArmor, location.InternalStructure);
        }

        // ---- Era ----

        /// <summary>Intro year of any 'Mech id: built variants, stock table, Clan pack, else Succession Wars.</summary>
        public static int YearOf(string mechId)
        {
            if (mechId == null)
            {
                return VariantTable.DefaultYear;
            }
            if (Years.TryGetValue(mechId, out int built))
            {
                return built;
            }
            if (mechId.StartsWith("mechdef_") && VariantTable.StockYears.TryGetValue(mechId.Substring("mechdef_".Length), out int stock))
            {
                return stock;
            }
            if (mechId.StartsWith(ClanPack.MechPrefix))
            {
                return VariantTable.ClanYear;
            }
            return VariantTable.DefaultYear;
        }
    }
}
