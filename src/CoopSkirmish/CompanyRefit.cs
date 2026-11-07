using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Data;

namespace CoopSkirmish
{
    /// <summary>
    /// One mech being refitted: a working copy with the spare parts it may draw on.
    /// Nothing changes in the company until Confirm (spec/12 sections 4.3 and 9.1).
    /// </summary>
    internal sealed class CompanyRefit
    {
        public static readonly ChassisLocations[] RearLocations =
            { ChassisLocations.LeftTorso, ChassisLocations.CenterTorso, ChassisLocations.RightTorso };

        /// <summary>The save gate the skirmish mech lab uses; the rest are warnings.</summary>
        private static readonly List<MechValidationType> Blocking = new List<MechValidationType>
        {
            MechValidationType.ValidManifest, MechValidationType.Overweight, MechValidationType.WeaponsMissing,
            MechValidationType.InvalidInventorySlots, MechValidationType.InvalidHardpoints, MechValidationType.InvalidJumpjets
        };

        private static readonly List<MechValidationType> Warnings = new List<MechValidationType>
        {
            MechValidationType.Underweight, MechValidationType.AmmoMissing, MechValidationType.AmmoUnneeded
        };

        private static readonly MechComponentType[] UniqueSubTypes =
        {
            MechComponentType.ElectronicWarfare, MechComponentType.Prototype_Generic,
            MechComponentType.Prototype_Weapon, MechComponentType.Prototype_ElectronicWarfare
        };

        public readonly CompanyMech Mech;
        public readonly MechDef Def;
        private readonly List<MechComponentRef> parts;
        private readonly HashSet<MechComponentRef> added = new HashSet<MechComponentRef>();
        private readonly List<MechComponentRef> removed = new List<MechComponentRef>();

        /// <summary>Undamaged spares left to fit, by component id.</summary>
        public readonly Dictionary<string, int> Spares = new Dictionary<string, int>();

        public readonly Dictionary<string, ComponentType> SpareTypes = new Dictionary<string, ComponentType>();

        private List<string> errors;
        private List<string> warnings;

        private CompanyRefit(Company company, CompanyMech mech, MechDef def)
        {
            Mech = mech;
            Def = def;
            parts = def.Inventory.ToList();
            foreach (var item in company.Inventory.Where(i => i.Undamaged > 0))
            {
                Spares[item.Id] = item.Undamaged;
                SpareTypes[item.Id] = item.Type;
            }
        }

        private static DataManager DataManager => UnityGameInstance.BattleTechGame.DataManager;

        public static CompanyRefit Begin(Company company, CompanyMech mech, out string error)
        {
            error = null;
            if (!CompanyInventory.Ready)
            {
                error = "Mech lab data is still loading; try again in a moment.";
                return null;
            }
            if (company.InMechLab(mech.Uid))
            {
                error = "That mech is already in the mech lab.";
                return null;
            }
            var def = CompanyDefs.EditableMech(mech);
            if (def.Chassis == null || def.Inventory.Any(r => r.Def == null))
            {
                error = "Mech data is still loading; try again in a moment.";
                return null;
            }
            if (CompanyDefs.IsDamaged(def))
            {
                error = "Repair the mech before refitting it.";
                return null;
            }
            return new CompanyRefit(company, mech, def);
        }

        public bool Changed => added.Count > 0 || removed.Count > 0 || armorChanged;

        private bool armorChanged;

        public IEnumerable<MechComponentRef> In(ChassisLocations loc) => parts.Where(r => r.MountedLocation == loc);

        public float Tonnage()
        {
            float current = 0, max = 0;
            MechStatisticsRules.CalculateTonnage(Def, ref current, ref max);
            return current;
        }

        public int SlotsUsed(ChassisLocations loc) =>
            In(loc).Where(r => r.DamageLevel != ComponentDamageLevel.Destroyed).Sum(r => r.Def?.InventorySize ?? 0);

        public int Slots(ChassisLocations loc) => Def.Chassis.GetLocationDef(loc).InventorySlots;

        /// <summary>0 ballistic, 1 energy, 2 missile, 3 support; -1 for a category no hardpoint takes.</summary>
        public static int Mount(WeaponCategoryValue category)
        {
            if (category == null)
            {
                return -1;
            }
            if (category.IsBallistic)
            {
                return 0;
            }
            if (category.IsEnergy)
            {
                return 1;
            }
            if (category.IsMissile)
            {
                return 2;
            }
            return category.IsSupport ? 3 : -1;
        }

        /// <summary>Fixed hardpoints of this mount. Omni hardpoints are counted by OmniFree.</summary>
        public int Hardpoints(ChassisLocations loc, int mount)
        {
            var hardpoints = Def.Chassis.GetLocationDef(loc).Hardpoints;
            return hardpoints == null ? 0 : hardpoints.Count(h => !h.Omni && Mount(h.WeaponMountValue) == mount);
        }

        public int HardpointsUsed(ChassisLocations loc, int mount) =>
            In(loc).Count(r => r.DamageLevel != ComponentDamageLevel.Destroyed && r.Def is WeaponDef w && Mount(w.WeaponCategoryValue) == mount);

        /// <summary>
        /// Free omni hardpoints (spec/17): an omni hardpoint takes any weapon, after the location's
        /// fixed hardpoints of that weapon's mount are full.
        /// </summary>
        public int OmniFree(ChassisLocations loc)
        {
            var hardpoints = Def.Chassis.GetLocationDef(loc).Hardpoints;
            int omni = hardpoints?.Count(h => h.Omni) ?? 0;
            if (omni == 0)
            {
                return 0;
            }
            int overflow = 0;
            for (int mount = 0; mount <= 3; mount++)
            {
                overflow += System.Math.Max(0, HardpointsUsed(loc, mount) - Hardpoints(loc, mount));
            }
            return omni - overflow;
        }

        /// <summary>Why this component can't go here, or null: MechLabLocationWidget.ValidateAdd's rules.</summary>
        public string CanAdd(MechComponentDef def, ChassisLocations loc)
        {
            if (Def.GetLocationLoadoutDef(loc).CurrentInternalStructure <= 0)
            {
                return "location destroyed";
            }
            if ((def.AllowedLocations & loc) == 0)
            {
                return "not allowed here";
            }
            if (def is WeaponDef weapon)
            {
                int mount = Mount(weapon.WeaponCategoryValue);
                if (mount < 0 || (HardpointsUsed(loc, mount) + 1 > Hardpoints(loc, mount) && OmniFree(loc) <= 0))
                {
                    return "no free hardpoint";
                }
            }
            if (def is JumpJetDef jumpJet)
            {
                if (parts.Count(r => r.Def is JumpJetDef) + 1 > Def.Chassis.MaxJumpjets)
                {
                    return "no more jump jets";
                }
                if (Def.Chassis.Tonnage < jumpJet.MinTonnage || Def.Chassis.Tonnage > jumpJet.MaxTonnage)
                {
                    return "wrong jump jet size";
                }
            }
            if (UniqueSubTypes.Contains(def.ComponentSubType) && parts.Any(r => r.Def != null && r.Def.ComponentSubType == def.ComponentSubType))
            {
                return "only one per mech";
            }
            if (SlotsUsed(loc) + def.InventorySize > Slots(loc))
            {
                return "not enough slots";
            }
            return null;
        }

        public string Add(MechComponentDef def, ChassisLocations loc)
        {
            string why = CanAdd(def, loc);
            if (why != null)
            {
                return why;
            }
            if (!Spares.TryGetValue(def.Description.Id, out int spare) || spare <= 0)
            {
                return "no spare left";
            }
            int slot = def is WeaponDef ? In(loc).Count(r => r.Def is WeaponDef) : -1;
            var part = new MechComponentRef(def.Description.Id, "", def.ComponentType, loc, slot, ComponentDamageLevel.Functional, false)
            {
                DataManager = DataManager,
                hasPrefabName = false
            };
            part.RefreshComponentDef();
            Spares[def.Description.Id] = spare - 1;
            parts.Add(part);
            added.Add(part);
            Apply();
            return null;
        }

        public void Remove(MechComponentRef part)
        {
            if (part.IsFixed || !parts.Remove(part))
            {
                return;
            }
            if (!added.Remove(part))
            {
                removed.Add(part);
            }
            Spares.TryGetValue(part.ComponentDefID, out int spare);
            Spares[part.ComponentDefID] = spare + 1;
            SpareTypes[part.ComponentDefID] = part.ComponentDefType;
            Apply();
        }

        /// <summary>Front or rear armor up or down one step of 5, within the chassis maximum.</summary>
        public void StepArmor(ChassisLocations loc, bool rear, int direction)
        {
            var location = Def.GetLocationLoadoutDef(loc);
            var chassis = Def.Chassis.GetLocationDef(loc);
            if (location.CurrentInternalStructure <= 0)
            {
                return;
            }
            float max = rear ? chassis.MaxRearArmor : chassis.MaxArmor;
            float current = rear ? location.AssignedRearArmor : location.AssignedArmor;
            const float step = 5;
            float next = direction > 0 ? (float)Math.Floor(current / step) * step + step : (float)Math.Ceiling(current / step) * step - step;
            next = Math.Max(0, Math.Min(max, next));
            if (rear)
            {
                location.AssignedRearArmor = next;
                location.CurrentRearArmor = next;
            }
            else
            {
                location.AssignedArmor = next;
                location.CurrentArmor = next;
            }
            armorChanged = true;
            errors = null;
        }

        private void Apply()
        {
            Def.SetInventory(parts.ToArray());
            errors = null;
        }

        public List<string> Errors
        {
            get
            {
                Validate();
                return errors;
            }
        }

        public List<string> WarningList
        {
            get
            {
                Validate();
                return warnings;
            }
        }

        private void Validate()
        {
            if (errors != null)
            {
                return;
            }
            try
            {
                var result = MechValidationRules.ValidateMechDef(MechValidationLevel.Full, DataManager, Def, null);
                errors = MechValidationRules.GetValidationErrors(result, Blocking).Select(t => t.ToString()).ToList();
                warnings = MechValidationRules.GetValidationErrors(result, Warnings).Select(t => t.ToString()).ToList();
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                errors = new List<string> { "Could not check this loadout." };
                warnings = new List<string>();
            }
        }

        public int TechPoints => added.Sum(r => CompanyDefs.InstallTechPoints(r.ComponentDefType));

        public long CBills => added.Sum(r => (long)CompanyDefs.InstallCBills(r.ComponentDefType));

        public string Summary => $"{added.Count} to install, {removed.Count} to remove";

        /// <summary>Pay, move the spares, and queue the work; a refit with nothing to install is done at once.</summary>
        public string Confirm(Company company)
        {
            if (!Changed)
            {
                return "Nothing has changed.";
            }
            if (Errors.Count > 0)
            {
                return "Fix the loadout first: " + string.Join("; ", Errors);
            }
            if (company.InMechLab(Mech.Uid))
            {
                return "That mech is already in the mech lab.";
            }
            long cost = CBills;
            if (company.Funds < cost)
            {
                return $"The refit costs {cost:N0} C-bills.";
            }
            foreach (var part in added)
            {
                if (!CompanyInventory.Take(company, part.ComponentDefID, false))
                {
                    return $"The spare {CompanyInventory.Name(part.Def)} is gone; start the refit again.";
                }
            }
            foreach (var part in removed)
            {
                CompanyInventory.Add(company, part.ComponentDefID, part.ComponentDefType, part.DamageLevel != ComponentDamageLevel.Functional);
            }
            company.Funds -= cost;
            string name = CompanyDefs.MechName(Def);
            string json = Def.ToJSON();
            int points = TechPoints;
            if (points <= 0)
            {
                Mech.MechDefJson = json;
                company.Note($"{name} refitted ({Summary})");
            }
            else
            {
                company.MechLab.Add(new WorkOrder
                {
                    MechUid = Mech.Uid,
                    Description = $"Refit {name}: {Summary}",
                    TechPoints = points,
                    TechPointsRemaining = points,
                    CBills = cost,
                    Result = json
                });
                company.Note($"Refit of {name} started: {cost:N0} C-bills, {points} tech points");
            }
            CompanySession.Save();
            return null;
        }
    }
}
