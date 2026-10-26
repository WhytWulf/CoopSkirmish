using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;

namespace CoopSkirmish
{
    /// <summary>
    /// Salvage from enemy wrecks, by SP's rules (spec/12 sections 5.1 and 9.3). Every client
    /// sees the same wrecks; each company gets its own share and makes its own picks.
    /// </summary>
    internal static class CompanySalvage
    {
        /// <summary>The pool from the combat that is still loaded, or an empty one.</summary>
        public static List<SalvageItem> BuildPool(CombatGameState combat)
        {
            var pool = new List<SalvageItem>();
            var local = combat?.LocalPlayerTeam;
            if (local == null)
            {
                return pool;
            }
            foreach (var mech in combat.AllMechs.Where(m => m.IsDead && m.team != null && local.IsEnemy(m.team)))
            {
                try
                {
                    FromMech(mech, pool);
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
            }
            foreach (var vehicle in combat.AllActors.OfType<Vehicle>().Where(v => v.IsDead && v.team != null && local.IsEnemy(v.team)))
            {
                try
                {
                    foreach (var part in vehicle.VehicleDef.Inventory)
                    {
                        AddComponent(pool, part.ComponentDefType, part.ComponentDefID, false);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
            }
            return pool;
        }

        private static void FromMech(Mech mech, List<SalvageItem> pool)
        {
            var def = mech.ToMechDef();
            var pilot = mech.GetPilot();
            int parts;
            if (def.IsLocationDestroyed(ChassisLocations.CenterTorso))
            {
                parts = 1;
            }
            else if (def.IsLocationDestroyed(ChassisLocations.LeftLeg) && def.IsLocationDestroyed(ChassisLocations.RightLeg))
            {
                parts = 2;
            }
            else if ((pilot != null && (pilot.IsIncapacitated || pilot.HasEjected)) || def.IsLocationDestroyed(ChassisLocations.Head))
            {
                parts = 3;
            }
            else
            {
                return;
            }
            var stock = CompanyInventory.StockMech(def.Description.Id);
            if (CompanyInventory.Tradeable(stock))
            {
                Merge(pool, new SalvageItem
                {
                    Id = stock.Description.Id,
                    Kind = StoreItemKind.MechPart,
                    Name = CompanyDefs.MechName(stock) + " part",
                    Count = parts,
                    Weight = CompanyEconomy.MechPartSalvageWeight
                });
            }
            foreach (var part in def.Inventory)
            {
                if (part.DamageLevel == ComponentDamageLevel.Destroyed || def.IsLocationDestroyed(part.MountedLocation))
                {
                    continue;
                }
                AddComponent(pool, part.ComponentDefType, part.ComponentDefID, part.IsFixed);
            }
        }

        private static void AddComponent(List<SalvageItem> pool, ComponentType type, string id, bool isFixed)
        {
            var def = CompanyInventory.ComponentDef(type, id);
            // Fixed and built-in parts can't be fitted to anything else, so they are left out.
            if (isFixed || !CompanyInventory.Tradeable(def) || CompanyInventory.HasTag(def.ComponentTags, CompanyInventory.BuiltIn)
                || (type != ComponentType.Weapon && def.Description.Rarity >= CompanyEconomy.ItemAutoCullLevel))
            {
                return;
            }
            Merge(pool, new SalvageItem
            {
                Id = id,
                Kind = StoreItemKind.Component,
                Type = type,
                Name = CompanyInventory.Name(def),
                Count = 1,
                Weight = type == ComponentType.Weapon ? CompanyEconomy.WeaponSalvageWeight : CompanyEconomy.ComponentSalvageWeight
            });
        }

        private static void Merge(List<SalvageItem> pool, SalvageItem item)
        {
            var existing = pool.FirstOrDefault(i => i.Id == item.Id && i.Kind == item.Kind);
            if (existing != null)
            {
                existing.Count += item.Count;
            }
            else
            {
                pool.Add(item);
            }
        }

        /// <summary>
        /// Offer the pool. If the company would get all of it anyway, or has no picks, it is
        /// awarded at once. Returns the report lines.
        /// </summary>
        public static List<string> Offer(Company company, string mission, List<SalvageItem> pool, int total)
        {
            var lines = new List<string>();
            if (company.PendingSalvage != null)
            {
                lines.AddRange(Finalize(company));
            }
            int units = pool.Sum(i => i.Count);
            if (total <= 0 || units == 0)
            {
                lines.Add(units == 0 ? "No salvage: no enemy wreck was recoverable" : "No salvage rights on this result");
                return lines;
            }
            company.PendingSalvage = new SalvageOffer
            {
                Mission = mission,
                Total = Math.Min(total, units),
                Priority = CompanyEconomy.PrioritySalvage(total),
                Pool = pool
            };
            if (company.PendingSalvage.Priority == 0 || total >= units)
            {
                lines.AddRange(Finalize(company));
            }
            else
            {
                lines.Add($"Salvage: {company.PendingSalvage.Total} of {units} items; choose {company.PendingSalvage.Priority} "
                          + "in the Company window's Salvage tab, the rest are drawn at random");
            }
            return lines;
        }

        public static int PickedCount(SalvageOffer offer) => offer.Pool.Sum(i => i.Picked);

        public static bool Pick(SalvageOffer offer, SalvageItem item, int change)
        {
            int next = item.Picked + change;
            if (next < 0 || next > item.Count || (change > 0 && PickedCount(offer) >= offer.Priority))
            {
                return false;
            }
            item.Picked = next;
            return true;
        }

        /// <summary>Priority picks first, then weighted draws without replacement for the rest (FinalizeSalvage).</summary>
        public static List<string> Finalize(Company company)
        {
            var offer = company.PendingSalvage;
            company.PendingSalvage = null;
            var lines = new List<string>();
            if (offer == null)
            {
                return lines;
            }
            var awarded = new List<SalvageItem>();
            foreach (var item in offer.Pool.Where(i => i.Picked > 0))
            {
                awarded.Add(Unit(item, item.Picked));
                item.Count -= item.Picked;
            }
            int remaining = offer.Total - awarded.Sum(i => i.Count);
            while (remaining > 0)
            {
                var left = offer.Pool.Where(i => i.Count > 0).ToList();
                int weight = left.Sum(i => Math.Max(1, i.Weight));
                if (weight == 0)
                {
                    break;
                }
                double roll = company.NextRoll() * weight;
                var pick = left.Last();
                foreach (var item in left)
                {
                    roll -= Math.Max(1, item.Weight);
                    if (roll < 0)
                    {
                        pick = item;
                        break;
                    }
                }
                pick.Count--;
                awarded.Add(Unit(pick, 1));
                remaining--;
            }
            foreach (var group in awarded.GroupBy(i => new { i.Id, i.Kind }))
            {
                var first = group.First();
                int count = group.Sum(i => i.Count);
                if (first.Kind == StoreItemKind.MechPart)
                {
                    for (int i = 0; i < count; i++)
                    {
                        string assembled = CompanyInventory.AddMechPart(company, first.Id);
                        if (assembled != null)
                        {
                            lines.Add($"A full set of parts: a {assembled} joins the company");
                        }
                    }
                }
                else
                {
                    CompanyInventory.Add(company, first.Id, first.Type, false, count);
                }
                lines.Add($"Salvaged {count} × {first.Name}");
            }
            company.Note($"Salvage from {offer.Mission}: {awarded.Sum(i => i.Count)} items");
            CompanySession.Save();
            return lines;
        }

        private static SalvageItem Unit(SalvageItem item, int count) =>
            new SalvageItem { Id = item.Id, Kind = item.Kind, Type = item.Type, Name = item.Name, Count = count, Weight = item.Weight };
    }
}
