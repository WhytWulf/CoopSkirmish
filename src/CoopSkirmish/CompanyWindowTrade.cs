using System.Linq;
using BattleTech;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>The company window's refit editor, store and salvage picker (stage C).</summary>
    internal partial class CompanyWindow
    {
        private static readonly string[] LocationLabels = { "Head", "L Arm", "L Torso", "C Torso", "R Torso", "R Arm", "L Leg", "R Leg" };
        private static readonly string[] MountLabels = { "Ballistic", "Energy", "Missile", "Support" };
        private static readonly string[] StoreViews = { "Buy", "Sell" };

        private static readonly ComponentType[] StoreOrder =
        {
            ComponentType.Weapon, ComponentType.AmmunitionBox, ComponentType.HeatSink, ComponentType.JumpJet, ComponentType.Upgrade
        };

        private CompanyRefit refit;
        private int refitLocation;
        private int storeView;

        private void DrawRefit(Company company)
        {
            var def = refit.Def;
            GUILayout.Label($"<b>Refit {CompanyDefs.MechName(def)}</b>   {refit.Tonnage():0.##} / {def.Chassis.Tonnage:0.##} tons", wrap);
            refitLocation = GUILayout.SelectionGrid(refitLocation, LocationLabels, 4);
            var loc = CompanyDefs.Locations[refitLocation];
            var location = def.GetLocationLoadoutDef(loc);
            var chassis = def.Chassis.GetLocationDef(loc);

            string hardpoints = string.Join(", ", Enumerable.Range(0, 4)
                .Where(m => refit.Hardpoints(loc, m) > 0)
                .Select(m => $"{MountLabels[m]} {refit.HardpointsUsed(loc, m)}/{refit.Hardpoints(loc, m)}"));
            int omni = chassis.Hardpoints?.Count(h => h.Omni) ?? 0;
            if (omni > 0)
            {
                // Omni hardpoints take any weapon (spec/17).
                int weapons = Enumerable.Range(0, 4).Sum(m => refit.HardpointsUsed(loc, m));
                hardpoints = $"Omni {weapons}/{omni}";
            }
            GUILayout.Label($"Structure {location.CurrentInternalStructure:0}/{chassis.InternalStructure:0}   "
                            + $"Slots {refit.SlotsUsed(loc)}/{refit.Slots(loc)}   Hardpoints: {(hardpoints.Length == 0 ? "none" : hardpoints)}", wrap);
            ArmorRow(loc, false, location.AssignedArmor, chassis.MaxArmor);
            if (CompanyRefit.RearLocations.Contains(loc))
            {
                ArmorRow(loc, true, location.AssignedRearArmor, chassis.MaxRearArmor);
            }

            GUILayout.Label("<b>Fitted</b>", wrap);
            foreach (var part in refit.In(loc).ToList())
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{CompanyInventory.Name(part.Def)} ({part.Def?.InventorySize ?? 0} slots, {part.Def?.Tonnage ?? 0:0.##} t)", wrap, GUILayout.Width(420));
                if (part.IsFixed)
                {
                    GUILayout.Label("fixed");
                }
                else if (GUILayout.Button("Remove", GUILayout.Width(80)))
                {
                    refit.Remove(part);
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.Label("<b>Spare parts that fit here</b>", wrap);
            int unfit = 0;
            foreach (var spare in refit.Spares.Where(s => s.Value > 0).ToList())
            {
                refit.SpareTypes.TryGetValue(spare.Key, out var type);
                var component = CompanyInventory.ComponentDef(type, spare.Key);
                if (component == null || refit.CanAdd(component, loc) != null)
                {
                    unfit++;
                    continue;
                }
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{CompanyInventory.Name(component)} ×{spare.Value} ({component.InventorySize} slots, {component.Tonnage:0.##} t)", wrap, GUILayout.Width(420));
                if (GUILayout.Button("Fit", GUILayout.Width(80)))
                {
                    message = refit.Add(component, loc);
                }
                GUILayout.EndHorizontal();
            }
            if (unfit > 0)
            {
                GUILayout.Label($"{unfit} other spare(s) don't fit here.", wrap);
            }
            if (refit.Spares.Values.All(v => v <= 0))
            {
                GUILayout.Label("No spare parts. Buy them in the Store or take them as salvage.", wrap);
            }

            foreach (string error in refit.Errors)
            {
                GUILayout.Label($"<color=#ff6666>{error}</color>", wrap);
            }
            foreach (string warning in refit.WarningList)
            {
                GUILayout.Label($"<color=#ffcc66>{warning}</color>", wrap);
            }
            GUILayout.Label($"{refit.Summary}: {refit.CBills:N0} C-bills, "
                            + $"{CompanyEconomy.DaysFor(refit.TechPoints, company.MechTechSkill)} days in the mech lab", wrap);
            GUILayout.BeginHorizontal();
            GUI.enabled = refit.Changed && refit.Errors.Count == 0;
            if (GUILayout.Button("Confirm refit"))
            {
                message = refit.Confirm(company);
                if (message == null)
                {
                    message = "Refit confirmed.";
                    refit = null;
                }
            }
            GUI.enabled = true;
            if (GUILayout.Button("Cancel"))
            {
                refit = null;
                message = null;
            }
            GUILayout.EndHorizontal();
        }

        private void ArmorRow(ChassisLocations loc, bool rear, float armor, float max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{(rear ? "Rear armor" : "Armor")} {armor:0}/{max:0}", GUILayout.Width(160));
            if (GUILayout.Button("−5", GUILayout.Width(40)))
            {
                refit.StepArmor(loc, rear, -1);
            }
            if (GUILayout.Button("+5", GUILayout.Width(40)))
            {
                refit.StepArmor(loc, rear, 1);
            }
            GUILayout.EndHorizontal();
        }

        private void DrawStore(Company company)
        {
            if (!CompanyShop.EnsureStock(company))
            {
                GUILayout.Label("The store's stock is loading…", wrap);
                return;
            }
            GUILayout.Label($"Local store with {company.Store.Industry} goods; new stock in {CompanyShop.DaysToRestock(company)} days. "
                            + "Spare parts are fitted with Refit in the Mech Bay."
                            + (EraSync.Current == Era.Any ? "" : $" {ForceVariety.EraNames[(int)EraSync.Current]} era: only 'Mechs and gear in service by {ForceVariety.EndYear(EraSync.Current)}."), wrap);
            storeView = GUILayout.Toolbar(storeView, StoreViews);
            if (storeView == 0)
            {
                DrawBuy(company);
            }
            else
            {
                DrawSell(company);
            }
        }

        private void DrawBuy(Company company)
        {
            // Out-of-era stock stays on the shelf but isn't offered (spec/20 decision 8).
            var items = company.Store.Items.Where(i => CompanyShop.InEra(i.Kind, i.Id)).ToList();
            BuyGroup(company, "Mechs", items.Where(i => i.Kind == StoreItemKind.Mech));
            BuyGroup(company, "Mech parts", items.Where(i => i.Kind == StoreItemKind.MechPart));
            foreach (var type in StoreOrder)
            {
                BuyGroup(company, type.ToString(), items.Where(i => i.Kind == StoreItemKind.Component && i.Type == type));
            }
        }

        private void BuyGroup(Company company, string title, System.Collections.Generic.IEnumerable<StoreItem> items)
        {
            var list = items.OrderBy(CompanyShop.Name).ToList();
            if (list.Count == 0)
            {
                return;
            }
            GUILayout.Label($"<b>{title}</b>", wrap);
            foreach (var item in list)
            {
                long price = CompanyShop.Price(item);
                string extra = item.Stock < 0 ? "" : $", {item.Stock} in stock";
                if (item.Kind == StoreItemKind.MechPart)
                {
                    company.MechParts.TryGetValue(item.Id, out int have);
                    extra += $", you have {have}/{CompanyEconomy.MechPartMax}";
                }
                else if (item.Kind == StoreItemKind.Component)
                {
                    int have = CompanyInventory.Undamaged(company, item.Id);
                    extra += have > 0 ? $", you have {have}" : "";
                }
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{CompanyShop.Name(item)}{extra}", wrap, GUILayout.Width(440));
                GUI.enabled = company.Funds >= price;
                if (GUILayout.Button($"Buy: {price:N0}"))
                {
                    message = CompanyShop.Buy(company, item);
                }
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }
        }

        private void DrawSell(Company company)
        {
            GUILayout.Label("Whole mechs are sold from the Mech Bay; their components come here as spares.", wrap);
            if (company.Inventory.Count == 0)
            {
                GUILayout.Label("No spare parts.", wrap);
            }
            foreach (var item in company.Inventory.OrderBy(i => i.Type).ThenBy(i => CompanyInventory.Name(i.Type, i.Id)).ToList())
            {
                string name = CompanyInventory.Name(item.Type, item.Id);
                if (item.Undamaged > 0)
                {
                    SellRow(company, item, false, $"{name} ×{item.Undamaged}");
                }
                if (item.Damaged > 0)
                {
                    SellRow(company, item, true, $"{name} (damaged) ×{item.Damaged}");
                }
            }
            foreach (var parts in company.MechParts)
            {
                var stock = CompanyInventory.StockMech(parts.Key);
                GUILayout.Label($"{(stock == null ? parts.Key : CompanyDefs.MechName(stock))} parts: {parts.Value}/{CompanyEconomy.MechPartMax} (can't be sold)", wrap);
            }
        }

        private void SellRow(Company company, InventoryItem item, bool damaged, string label)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, wrap, GUILayout.Width(440));
            if (GUILayout.Button($"Sell: {CompanyShop.SellPrice(item, damaged):N0}"))
            {
                message = CompanyShop.Sell(company, item, damaged);
            }
            GUILayout.EndHorizontal();
        }

        private void DrawSalvage(Company company)
        {
            var offer = company.PendingSalvage;
            if (offer == null)
            {
                GUILayout.Label("No salvage waiting. After a co-op mission, wrecked enemies yield parts and mech parts here; "
                                + "a full set of mech parts becomes a mech.", wrap);
                return;
            }
            int picked = CompanySalvage.PickedCount(offer);
            GUILayout.Label($"From {offer.Mission}: you get {offer.Total} items. Choose {offer.Priority} as priority picks "
                            + "(picked {picked}); the rest are drawn at random, weighted towards weapons and mech parts.", wrap);
            bool changed = false;
            foreach (var item in offer.Pool)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{item.Name} ×{item.Count}", wrap, GUILayout.Width(400));
                GUILayout.Label(item.Picked > 0 ? $"<b>{item.Picked} picked</b>" : "", wrap, GUILayout.Width(80));
                if (GUILayout.Button("−", GUILayout.Width(30)))
                {
                    changed |= CompanySalvage.Pick(offer, item, -1);
                }
                if (GUILayout.Button("+", GUILayout.Width(30)))
                {
                    changed |= CompanySalvage.Pick(offer, item, 1);
                }
                GUILayout.EndHorizontal();
            }
            if (changed)
            {
                CompanySession.Save();
            }
            if (GUILayout.Button(picked < offer.Priority ? $"Take salvage ({offer.Priority - picked} picks left to chance)" : "Take salvage"))
            {
                message = string.Join("\n", CompanySalvage.Finalize(company).ToArray());
            }
        }
    }
}
