using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;

namespace CoopSkirmish
{
    /// <summary>
    /// The company's store: SP's item-collection generator re-implemented, with stock that
    /// turns over every 14 days, and buying and selling (spec/12 sections 4.5, 4.6, 9.2).
    /// </summary>
    internal static class CompanyShop
    {
        /// <summary>The store a "local" system has: ammo, base gear, weapons, mechs and mech parts.</summary>
        public const string LocalCollection = "itemCollection_major_Locals";

        /// <summary>The mod's weapons, ammo and Artemis IV (spec/14).</summary>
        public const string CoopCollection = "itemCollection_coop_weapons";
        public const string ClanCollection = "itemCollection_coop_clan";
        public const int ClanMechsPerRestock = 2;

        /// <summary>One of these joins the local store each time it restocks.</summary>
        public static readonly string[] Industries = { "mining", "manufacturing", "battlefield", "chemicals", "electronics", "research", "starleague" };

        private const int MaxDepth = 8;

        /// <summary>Restock if it is time; false while the collections are still loading.</summary>
        public static bool EnsureStock(Company company)
        {
            if (company.Store != null && company.Day - company.Store.RefreshedOnDay < CompanyEconomy.ShopRefreshDays)
            {
                return true;
            }
            if (!CompanyInventory.Ready)
            {
                return false;
            }
            var random = new Random((int)(company.NextRoll() * int.MaxValue));
            string industry = Industries[random.Next(Industries.Length)];
            var items = new List<StoreItem>();
            var dm = UnityGameInstance.BattleTechGame.DataManager;
            Func<string, ItemCollectionDef> find = id => dm.ItemCollectionDefs.TryGet(id, out var def) ? def : null;
            Generate(find(LocalCollection), 0, random, find, Available, items, 0);
            Generate(find("itemCollection_shop_" + industry), 0, random, find, Available, items, 0);
            // The mod's own weapons (spec/14 section 5) are in every store.
            Generate(find(CoopCollection), 0, random, find, Available, items, 0);
            // With the Clan pack installed (spec/17), a couple of Clan 'Mechs as well.
            Generate(find(ClanCollection), ClanMechsPerRestock, random, find, Available, items, 0);
            company.Store = new StoreStock { RefreshedOnDay = company.Day, Industry = industry, Items = items };
            Log.Info($"Store restocked on day {company.Day} ({industry}): {items.Count} lines");
            return true;
        }

        public static int DaysToRestock(Company company) =>
            company.Store == null ? 0 : Math.Max(0, CompanyEconomy.ShopRefreshDays - (company.Day - company.Store.RefreshedOnDay));

        /// <summary>
        /// ItemCollectionResultGenerator's rules: count 0 takes every entry once, a positive count
        /// draws that many by weight with replacement; Reference rows recurse with their own count;
        /// item rows with count 0 are unlimited and duplicates merge.
        /// </summary>
        public static void Generate(ItemCollectionDef collection, int count, Random random, Func<string, ItemCollectionDef> find,
            Func<StoreItemKind, ComponentType, string, bool> available, List<StoreItem> output, int depth)
        {
            if (collection?.Entries == null || collection.Entries.Count == 0 || depth > MaxDepth)
            {
                return;
            }
            var entries = collection.Entries;
            IEnumerable<ItemCollectionDef.Entry> drawn;
            if (count <= 0)
            {
                drawn = entries;
            }
            else
            {
                var picks = new List<ItemCollectionDef.Entry>();
                int total = entries.Sum(e => Math.Max(0, e.Weight));
                for (int i = 0; i < count && total > 0; i++)
                {
                    int roll = random.Next(total);
                    foreach (var entry in entries)
                    {
                        roll -= Math.Max(0, entry.Weight);
                        if (roll < 0)
                        {
                            picks.Add(entry);
                            break;
                        }
                    }
                }
                drawn = picks;
            }
            foreach (var entry in drawn)
            {
                if (entry.Type == ShopItemType.Reference)
                {
                    Generate(find(entry.ID), entry.Count, random, find, available, output, depth + 1);
                    continue;
                }
                if (!Kind(entry.Type, out var kind, out var type) || !available(kind, type, entry.ID))
                {
                    continue;
                }
                var existing = output.FirstOrDefault(i => i.Id == entry.ID && i.Kind == kind);
                if (existing == null)
                {
                    output.Add(new StoreItem { Id = entry.ID, Kind = kind, Type = type, Stock = entry.Count <= 0 ? -1 : entry.Count });
                }
                else if (existing.Stock >= 0)
                {
                    existing.Stock = entry.Count <= 0 ? -1 : existing.Stock + entry.Count;
                }
            }
        }

        public static bool Kind(ShopItemType shopType, out StoreItemKind kind, out ComponentType type)
        {
            kind = StoreItemKind.Component;
            type = ComponentType.NotSet;
            switch (shopType)
            {
                case ShopItemType.Weapon:
                    type = ComponentType.Weapon;
                    return true;
                case ShopItemType.AmmunitionBox:
                    type = ComponentType.AmmunitionBox;
                    return true;
                case ShopItemType.HeatSink:
                    type = ComponentType.HeatSink;
                    return true;
                case ShopItemType.JumpJet:
                    type = ComponentType.JumpJet;
                    return true;
                case ShopItemType.Upgrade:
                    type = ComponentType.Upgrade;
                    return true;
                case ShopItemType.Mech:
                    kind = StoreItemKind.Mech;
                    return true;
                case ShopItemType.MechPart:
                    kind = StoreItemKind.MechPart;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Whether the store offers an item in the current era (spec/20 decision 8; no "show all").</summary>
        public static bool InEra(StoreItemKind kind, string id) =>
            kind == StoreItemKind.Component ? EraSync.EquipmentOffered(id, EraSync.Current) : EraSync.Offered(id, EraSync.Current);

        private static bool Available(StoreItemKind kind, ComponentType type, string id)
        {
            if (!InEra(kind, id))
            {
                return false;
            }
            return kind == StoreItemKind.Component
                ? CompanyInventory.Tradeable(CompanyInventory.ComponentDef(type, id))
                : CompanyInventory.Tradeable(CompanyInventory.StockMech(id));
        }

        public static string Name(StoreItem item)
        {
            if (item.Kind == StoreItemKind.Component)
            {
                return CompanyInventory.Name(item.Type, item.Id);
            }
            var mech = CompanyInventory.StockMech(item.Id);
            string name = mech == null ? item.Id : CompanyDefs.MechName(mech);
            return item.Kind == StoreItemKind.MechPart ? name + " part" : name;
        }

        /// <summary>The list price: the def's cost, as SP charges with no system discount or reputation.</summary>
        public static long Price(StoreItem item)
        {
            switch (item.Kind)
            {
                case StoreItemKind.Component:
                    return CompanyInventory.ComponentDef(item.Type, item.Id)?.Description.Cost ?? 0;
                case StoreItemKind.Mech:
                    return CompanyInventory.StockMech(item.Id)?.Description.Cost ?? 0;
                default:
                    var mech = CompanyInventory.StockMech(item.Id);
                    return mech == null ? 0 : CompanyEconomy.MechPartPrice(mech.Description.Cost);
            }
        }

        public static string Buy(Company company, StoreItem item)
        {
            long price = Price(item);
            if (price <= 0 && item.Kind != StoreItemKind.Component)
            {
                return "That isn't for sale right now.";
            }
            if (company.Funds < price)
            {
                return $"That costs {price:N0} C-bills.";
            }
            string name = Name(item);
            switch (item.Kind)
            {
                case StoreItemKind.Component:
                    CompanyInventory.Add(company, item.Id, item.Type, false);
                    break;
                case StoreItemKind.Mech:
                    var stock = CompanyInventory.StockMech(item.Id);
                    if (stock == null)
                    {
                        return "That mech's data isn't loaded.";
                    }
                    company.Mechs.Add(CompanyDefs.AdoptMech(stock));
                    break;
                default:
                    string assembled = CompanyInventory.AddMechPart(company, item.Id);
                    if (assembled != null)
                    {
                        name += $"; a full set, so a {assembled} joins the company";
                    }
                    break;
            }
            company.Funds -= price;
            if (item.Stock > 0 && --item.Stock == 0)
            {
                company.Store.Items.Remove(item);
            }
            company.Note($"Bought {name} for {price:N0} C-bills");
            CompanySession.Save();
            return $"Bought {name}.";
        }

        public static long SellPrice(InventoryItem item, bool damaged) =>
            CompanyEconomy.SellPrice(CompanyInventory.ComponentDef(item.Type, item.Id)?.Description.Cost ?? 0, damaged);

        public static string Sell(Company company, InventoryItem item, bool damaged)
        {
            long price = SellPrice(item, damaged);
            string name = CompanyInventory.Name(item.Type, item.Id);
            if (!CompanyInventory.Take(company, item.Id, damaged))
            {
                return "None left to sell.";
            }
            company.Funds += price;
            company.Note($"Sold {(damaged ? "damaged " : "")}{name} for {price:N0} C-bills");
            CompanySession.Save();
            return null;
        }

        /// <summary>A mech's chassis sells as SP sells a stored one; its loose parts go to the spares first.</summary>
        public static long MechSellPrice(MechDef def) =>
            def?.Chassis == null ? 0 : CompanyEconomy.SellPrice(def.Chassis.Description.Cost, false);

        public static string SellMech(Company company, CompanyMech mech)
        {
            if (company.InMechLab(mech.Uid))
            {
                return "That mech is in the mech lab.";
            }
            if (company.Deployed != null && company.Deployed.Units.Any(s => s.MechUid == mech.Uid))
            {
                return "That mech is deployed.";
            }
            var def = CompanyDefs.EditableMech(mech);
            if (def.Chassis == null)
            {
                return "Mech data is still loading; try again in a moment.";
            }
            long price = MechSellPrice(def);
            int stripped = CompanyInventory.Strip(company, def);
            company.Mechs.Remove(mech);
            company.Lance.RemoveAll(s => s.MechUid == mech.Uid);
            company.Funds += price;
            string name = CompanyDefs.MechName(def);
            company.Note($"Sold the {name} chassis for {price:N0} C-bills; {stripped} components went to the spares");
            CompanySession.Save();
            return $"Sold {name}: {price:N0} C-bills, {stripped} components kept as spares.";
        }
    }
}
