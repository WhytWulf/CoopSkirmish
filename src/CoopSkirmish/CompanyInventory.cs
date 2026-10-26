using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Data;
using HBS.Collections;

namespace CoopSkirmish
{
    /// <summary>
    /// The company's spare parts and mech parts, and looking up the game defs they name
    /// (spec/12 sections 9.2.1, 9.2.3 and 9.2.4).
    /// </summary>
    internal static class CompanyInventory
    {
        public const string Blacklisted = "BLACKLISTED";
        public const string BuiltIn = "BUILT-IN";

        private static bool requested;

        /// <summary>True once every component def and item collection is resident.</summary>
        public static bool Ready { get; private set; }

        private static DataManager DataManager => UnityGameInstance.BattleTechGame.DataManager;

        /// <summary>
        /// The lobby only loads what stock mechs use; the store and the mech lab need every
        /// component and every item collection, as the vanilla mech lab loads them.
        /// </summary>
        public static void Warm()
        {
            if (requested)
            {
                return;
            }
            requested = true;
            try
            {
                var request = DataManager.CreateLoadRequest(_ =>
                {
                    Ready = true;
                    Log.Info("Company store and mech lab data loaded");
                }, false);
                request.AddAllOfTypeLoadRequest<WeaponDef>(BattleTechResourceType.WeaponDef, null, false);
                request.AddAllOfTypeLoadRequest<AmmunitionBoxDef>(BattleTechResourceType.AmmunitionBoxDef, null, false);
                request.AddAllOfTypeLoadRequest<AmmunitionDef>(BattleTechResourceType.AmmunitionDef, null, false);
                request.AddAllOfTypeLoadRequest<HeatSinkDef>(BattleTechResourceType.HeatSinkDef, null, false);
                request.AddAllOfTypeLoadRequest<JumpJetDef>(BattleTechResourceType.JumpJetDef, null, false);
                request.AddAllOfTypeLoadRequest<UpgradeDef>(BattleTechResourceType.UpgradeDef, null, false);
                request.AddAllOfTypeLoadRequest<ItemCollectionDef>(BattleTechResourceType.ItemCollectionDef, null, false);
                request.ProcessRequests();
            }
            catch (Exception ex)
            {
                requested = false;
                Log.Error(ex);
            }
        }

        public static MechComponentDef ComponentDef(ComponentType type, string id)
        {
            var dm = DataManager;
            if (dm == null || string.IsNullOrEmpty(id))
            {
                return null;
            }
            switch (type)
            {
                case ComponentType.Weapon:
                    return dm.WeaponDefs.TryGet(id, out var weapon) ? weapon : null;
                case ComponentType.AmmunitionBox:
                    return dm.AmmoBoxDefs.TryGet(id, out var ammo) ? ammo : null;
                case ComponentType.HeatSink:
                    return dm.HeatSinkDefs.TryGet(id, out var heatSink) ? heatSink : null;
                case ComponentType.JumpJet:
                    return dm.JumpJetDefs.TryGet(id, out var jumpJet) ? jumpJet : null;
                case ComponentType.Upgrade:
                    return dm.UpgradeDefs.TryGet(id, out var upgrade) ? upgrade : null;
                default:
                    return null;
            }
        }

        public static MechDef StockMech(string id)
        {
            var dm = DataManager;
            return dm != null && !string.IsNullOrEmpty(id) && dm.MechDefs.TryGet(id, out var def) ? def : null;
        }

        public static bool Owned(string id)
        {
            try
            {
                return DataManager.ContentPackIndex == null || DataManager.ContentPackIndex.IsResourceOwned(id);
            }
            catch (Exception)
            {
                return true;
            }
        }

        public static bool HasTag(TagSet tags, string tag) => tags != null && tags.Contains(tag);

        /// <summary>A mech the store may sell or salvage may yield: loaded, owned and not blacklisted.</summary>
        public static bool Tradeable(MechDef def)
        {
            return def?.Chassis != null && Owned(def.Description.Id) && Owned(def.ChassisID)
                   && !HasTag(def.MechTags, Blacklisted) && !HasTag(def.Chassis.ChassisTags, Blacklisted);
        }

        public static bool Tradeable(MechComponentDef def) => def != null && Owned(def.Description.Id) && !HasTag(def.ComponentTags, Blacklisted);

        public static string Name(MechComponentDef def)
        {
            if (def == null)
            {
                return "?";
            }
            string name = def.Description.UIName;
            return string.IsNullOrEmpty(name) ? def.Description.Name ?? def.Description.Id : name;
        }

        public static string Name(ComponentType type, string id) => ComponentDef(type, id) is MechComponentDef def ? Name(def) : id;

        public static InventoryItem Item(Company company, string id) => company.Inventory.FirstOrDefault(i => i.Id == id);

        public static void Add(Company company, string id, ComponentType type, bool damaged, int count = 1)
        {
            var item = Item(company, id);
            if (item == null)
            {
                item = new InventoryItem { Id = id, Type = type };
                company.Inventory.Add(item);
            }
            if (damaged)
            {
                item.Damaged += count;
            }
            else
            {
                item.Undamaged += count;
            }
        }

        public static bool Take(Company company, string id, bool damaged, int count = 1)
        {
            var item = Item(company, id);
            if (item == null || (damaged ? item.Damaged : item.Undamaged) < count)
            {
                return false;
            }
            if (damaged)
            {
                item.Damaged -= count;
            }
            else
            {
                item.Undamaged -= count;
            }
            if (item.Undamaged == 0 && item.Damaged == 0)
            {
                company.Inventory.Remove(item);
            }
            return true;
        }

        public static int Undamaged(Company company, string id) => Item(company, id)?.Undamaged ?? 0;

        /// <summary>
        /// One more part of a mech; a full set becomes a mech with its stock loadout, as SP
        /// does with EquipMechOnSalvage on (spec/12 section 9.1.7). Returns the new mech's name.
        /// </summary>
        public static string AddMechPart(Company company, string mechDefId)
        {
            company.MechParts.TryGetValue(mechDefId, out int parts);
            parts++;
            var stock = StockMech(mechDefId);
            if (parts < CompanyEconomy.MechPartMax || stock == null)
            {
                company.MechParts[mechDefId] = parts;
                return null;
            }
            parts -= CompanyEconomy.MechPartMax;
            if (parts > 0)
            {
                company.MechParts[mechDefId] = parts;
            }
            else
            {
                company.MechParts.Remove(mechDefId);
            }
            company.Mechs.Add(CompanyDefs.AdoptMech(stock));
            string name = CompanyDefs.MechName(stock);
            company.Note($"Assembled a {name} from salvaged parts");
            return name;
        }

        public static IEnumerable<MechComponentRef> Removable(MechDef def) =>
            def.Inventory.Where(r => !r.IsFixed && r.DamageLevel != ComponentDamageLevel.Destroyed);

        /// <summary>Strip a mech's loose components into the spare parts, as SP storage does.</summary>
        public static int Strip(Company company, MechDef def)
        {
            int count = 0;
            foreach (var part in Removable(def))
            {
                bool damaged = part.DamageLevel != ComponentDamageLevel.Functional;
                Add(company, part.ComponentDefID, part.ComponentDefType, damaged);
                count++;
            }
            return count;
        }
    }
}
