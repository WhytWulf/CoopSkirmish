using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Data;
using HBS.Collections;

namespace CoopSkirmish
{
    /// <summary>
    /// Turns saved company JSON into live MechDef/PilotDef objects and back, and the
    /// mech-lab rules that need them (spec/12 sections 2, 4.3 and 7).
    /// </summary>
    internal static class CompanyDefs
    {
        /// <summary>Tag that marks which company mech or pilot a def is; it survives JSON and ToMechDef.</summary>
        public const string UidTagPrefix = "coop_uid_";

        public const uint LoadWeight = 10000;

        public static readonly ChassisLocations[] Locations =
        {
            ChassisLocations.Head, ChassisLocations.LeftArm, ChassisLocations.LeftTorso, ChassisLocations.CenterTorso,
            ChassisLocations.RightTorso, ChassisLocations.RightArm, ChassisLocations.LeftLeg, ChassisLocations.RightLeg
        };

        private static readonly Dictionary<string, MechDef> MechCache = new Dictionary<string, MechDef>();
        private static readonly Dictionary<string, PilotDef> PilotCache = new Dictionary<string, PilotDef>();
        private static readonly HashSet<string> Loading = new HashSet<string>();

        private static DataManager DataManager => UnityGameInstance.BattleTechGame.DataManager;

        public static string NewUid() => Guid.NewGuid().ToString("N").Substring(0, 12);

        public static string UidOf(TagSet tags)
        {
            if (tags == null)
            {
                return null;
            }
            foreach (string tag in tags)
            {
                if (tag.StartsWith(UidTagPrefix, StringComparison.Ordinal))
                {
                    return tag.Substring(UidTagPrefix.Length);
                }
            }
            return null;
        }

        private static void SetUid(TagSet tags, string uid)
        {
            foreach (string tag in tags.Where(t => t.StartsWith(UidTagPrefix, StringComparison.Ordinal)).ToList())
            {
                tags.Remove(tag);
            }
            tags.Add(UidTagPrefix + uid);
        }

        /// <summary>A company copy of a mech, tagged with a new uid.</summary>
        public static CompanyMech AdoptMech(MechDef source)
        {
            var def = new MechDef();
            def.FromJSON(source.ToJSON());
            string uid = NewUid();
            SetUid(def.MechTags, uid);
            return new CompanyMech { Uid = uid, MechDefJson = def.ToJSON() };
        }

        /// <summary>A company copy of a pilot, tagged with a new uid.</summary>
        public static CompanyPilot AdoptPilot(PilotDef source, int day)
        {
            var def = new PilotDef();
            def.FromJSON(source.ToJSON());
            string uid = NewUid();
            SetUid(def.PilotTags, uid);
            return new CompanyPilot { Uid = uid, PilotDefJson = def.ToJSON(), DayOfHire = day };
        }

        /// <summary>The mech as a live def. Cached per JSON; Chassis may be null until its data loads.</summary>
        public static MechDef Mech(CompanyMech mech)
        {
            if (MechCache.TryGetValue(mech.MechDefJson, out var cached))
            {
                return cached;
            }
            var def = new MechDef();
            def.FromJSON(mech.MechDefJson);
            def.DataManager = DataManager;
            def.Refresh();
            if (!def.DependenciesLoaded(LoadWeight))
            {
                RequestLoad(mech.MechDefJson, def);
            }
            MechCache[mech.MechDefJson] = def;
            return def;
        }

        public static PilotDef Pilot(CompanyPilot pilot)
        {
            if (PilotCache.TryGetValue(pilot.PilotDefJson, out var cached))
            {
                return cached;
            }
            var def = new PilotDef();
            def.FromJSON(pilot.PilotDefJson);
            def.DataManager = DataManager;
            def.ForceRefreshAbilityDefs();
            if (!def.DependenciesLoaded(LoadWeight))
            {
                var request = new DataManager.InjectedDependencyLoadRequest(DataManager);
                def.GatherDependencies(DataManager, request, LoadWeight);
                request.RegisterLoadCompleteCallback(def.ForceRefreshAbilityDefs);
                DataManager.InjectDependencyLoader(request, LoadWeight);
            }
            PilotCache[pilot.PilotDefJson] = def;
            return def;
        }

        /// <summary>A fresh def to change and save back; never the cached one.</summary>
        public static MechDef EditableMech(CompanyMech mech)
        {
            Mech(mech); // starts the data load if it isn't resident yet
            var def = new MechDef();
            def.FromJSON(mech.MechDefJson);
            def.DataManager = DataManager;
            def.Refresh();
            return def;
        }

        public static PilotDef EditablePilot(CompanyPilot pilot)
        {
            var def = new PilotDef();
            def.FromJSON(pilot.PilotDefJson);
            def.DataManager = DataManager;
            return def;
        }

        private static void RequestLoad(string key, MechDef def)
        {
            if (!Loading.Add(key))
            {
                return;
            }
            try
            {
                var request = new DataManager.InjectedDependencyLoadRequest(DataManager);
                def.GatherDependencies(DataManager, request, LoadWeight);
                request.RegisterLoadCompleteCallback(() =>
                {
                    Loading.Remove(key);
                    def.Refresh();
                });
                DataManager.InjectDependencyLoader(request, LoadWeight);
            }
            catch (Exception ex)
            {
                Loading.Remove(key);
                Log.Error(ex);
            }
        }

        public static string MechName(MechDef def)
        {
            string name = def.Description?.UIName;
            return string.IsNullOrEmpty(name) ? def.Description?.Name ?? def.Description?.Id : name;
        }

        public static string PilotName(PilotDef def)
        {
            string callsign = def.Description?.Callsign;
            return string.IsNullOrEmpty(callsign) ? def.Description?.Name ?? def.Description?.Id : callsign;
        }

        /// <summary>Single-player rule: every location needs at least 1 structure to deploy.</summary>
        public static bool HasAllLocations(MechDef def)
        {
            return Locations.All(loc => def.GetLocationLoadoutDef(loc) == null || def.GetLocationLoadoutDef(loc).CurrentInternalStructure >= 1);
        }

        public static bool IsDamaged(MechDef def)
        {
            if (def.Chassis == null)
            {
                return false;
            }
            return Locations.Any(loc => MissingStructure(def, loc) > 0)
                   || def.Inventory.Any(c => !c.IsFixed && c.DamageLevel != ComponentDamageLevel.Functional);
        }

        private static float MissingStructure(MechDef def, ChassisLocations loc)
        {
            var location = def.GetLocationLoadoutDef(loc);
            var chassis = def.GetChassisLocationDef(loc);
            return location == null ? 0 : Math.Max(0, chassis.InternalStructure - location.CurrentInternalStructure);
        }

        /// <summary>
        /// After a mission, as single-player does for free: armor back where the location
        /// survived, and components knocked offline back online (spec/12 section 4.3).
        /// </summary>
        public static void RestoreAfterCombat(MechDef def)
        {
            foreach (var loc in Locations)
            {
                var location = def.GetLocationLoadoutDef(loc);
                if (location == null)
                {
                    continue;
                }
                bool intact = location.CurrentInternalStructure > 0;
                location.CurrentArmor = intact ? location.AssignedArmor : 0;
                location.CurrentRearArmor = intact ? location.AssignedRearArmor : location.AssignedRearArmor < 0 ? location.AssignedRearArmor : 0;
            }
            foreach (var component in def.Inventory)
            {
                if (component.DamageLevel == ComponentDamageLevel.NonFunctional)
                {
                    component.DamageLevel = ComponentDamageLevel.Functional;
                }
            }
        }

        /// <summary>Cost of a full repair: structure, damaged components, and replacing destroyed ones.</summary>
        public sealed class RepairPlan
        {
            public int TechPoints;
            public long CBills;
            public readonly List<string> Lines = new List<string>();
            public string RepairedJson;

            /// <summary>Spare parts from the company's inventory that replace destroyed ones.</summary>
            public readonly List<string> Spares = new List<string>();
        }

        /// <summary>Null while the chassis or component data is still loading.</summary>
        public static RepairPlan PlanRepair(Company company, CompanyMech mech)
        {
            var def = EditableMech(mech);
            if (def.Chassis == null || def.Inventory.Any(c => c.Def == null))
            {
                Mech(mech);
                return null;
            }
            var plan = new RepairPlan();
            foreach (var loc in Locations)
            {
                var location = def.GetLocationLoadoutDef(loc);
                float missing = MissingStructure(def, loc);
                if (location == null || missing <= 0)
                {
                    continue;
                }
                bool zero = location.CurrentInternalStructure <= 0;
                plan.TechPoints += CompanyEconomy.StructureTechPoints(missing, zero);
                plan.CBills += CompanyEconomy.StructureCBills(missing, zero);
                plan.Lines.Add($"{loc}: {missing:0} structure{(zero ? " (destroyed)" : "")}");
                location.CurrentInternalStructure = def.GetChassisLocationDef(loc).InternalStructure;
                location.CurrentArmor = location.AssignedArmor;
                location.CurrentRearArmor = location.AssignedRearArmor;
            }
            foreach (var component in def.Inventory)
            {
                if (component.IsFixed || component.DamageLevel == ComponentDamageLevel.Functional)
                {
                    continue;
                }
                int size = Math.Max(1, component.Def.InventorySize);
                string name = component.Def.Description.UIName ?? component.ComponentDefID;
                if (component.DamageLevel == ComponentDamageLevel.Destroyed)
                {
                    // Fit a spare if there is one, otherwise buy a new one.
                    var type = component.Def.ComponentType;
                    plan.TechPoints += InstallTechPoints(type);
                    plan.CBills += InstallCBills(type);
                    int spares = CompanyInventory.Undamaged(company, component.ComponentDefID) - plan.Spares.Count(id => id == component.ComponentDefID);
                    if (spares > 0)
                    {
                        plan.Spares.Add(component.ComponentDefID);
                        plan.Lines.Add($"Replace {name} from spares");
                    }
                    else
                    {
                        plan.CBills += component.Def.Description.Cost;
                        plan.Lines.Add($"Replace {name}");
                    }
                }
                else
                {
                    plan.TechPoints += CompanyEconomy.ComponentRepairTechPoints * size;
                    plan.CBills += CompanyEconomy.ComponentRepairCost * size;
                    plan.Lines.Add($"Repair {name}");
                }
                component.DamageLevel = ComponentDamageLevel.Functional;
            }
            plan.RepairedJson = def.ToJSON();
            return plan;
        }

        /// <summary>Mech-lab cost to fit one item (MechLab constants, spec/12 section 4.3).</summary>
        public static int InstallTechPoints(ComponentType type) => type == ComponentType.Weapon ? 10 : 5;

        public static int InstallCBills(ComponentType type)
        {
            switch (type)
            {
                case ComponentType.Weapon:
                    return 500;
                case ComponentType.AmmunitionBox:
                    return 100;
                case ComponentType.JumpJet:
                case ComponentType.HeatSink:
                    return 250;
                default:
                    return 500;
            }
        }
    }
}
