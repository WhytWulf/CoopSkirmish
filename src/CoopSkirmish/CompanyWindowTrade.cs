using System.Linq;
using BattleTech;

namespace CoopSkirmish
{
    /// <summary>The company screen's refit editor, store and salvage picker (stage C).</summary>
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

        private void DrawRefit(IUi ui, Company company)
        {
            var def = refit.Def;
            ui.Text($"<b>Refit {CompanyDefs.MechName(def)}</b>   {refit.Tonnage():0.##} / {def.Chassis.Tonnage:0.##} tons");
            // Two rows of four locations.
            ui.Tabs(LocationLabels.Take(4).ToList(), refitLocation < 4 ? refitLocation : -1, index => refitLocation = index);
            ui.Tabs(LocationLabels.Skip(4).ToList(), refitLocation >= 4 ? refitLocation - 4 : -1, index => refitLocation = index + 4);
            var loc = CompanyDefs.Locations[refitLocation];
            var location = def.GetLocationLoadoutDef(loc);
            var chassis = def.Chassis.GetLocationDef(loc);

            string hardpoints = string.Join(", ", Enumerable.Range(0, 4)
                .Where(m => refit.Hardpoints(loc, m) > 0)
                .Select(m => $"{MountLabels[m]} {refit.HardpointsUsed(loc, m)}/{refit.Hardpoints(loc, m)}").ToArray());
            int omni = chassis.Hardpoints?.Count(h => h.Omni) ?? 0;
            if (omni > 0)
            {
                // Omni hardpoints take any weapon (spec/17).
                int weapons = Enumerable.Range(0, 4).Sum(m => refit.HardpointsUsed(loc, m));
                hardpoints = $"Omni {weapons}/{omni}";
            }
            ui.Text($"Structure {location.CurrentInternalStructure:0}/{chassis.InternalStructure:0}   "
                    + $"Slots {refit.SlotsUsed(loc)}/{refit.Slots(loc)}   Hardpoints: {(hardpoints.Length == 0 ? "none" : hardpoints)}", TextKind.Muted);
            ArmorRow(ui, loc, false, location.AssignedArmor, chassis.MaxArmor);
            if (CompanyRefit.RearLocations.Contains(loc))
            {
                ArmorRow(ui, loc, true, location.AssignedRearArmor, chassis.MaxRearArmor);
            }

            ui.Text("Fitted", TextKind.Section);
            foreach (var part in refit.In(loc).ToList())
            {
                var fitted = part;
                ui.Row(() =>
                {
                    ui.Text($"{CompanyInventory.Name(fitted.Def)} ({fitted.Def?.InventorySize ?? 0} slots, {fitted.Def?.Tonnage ?? 0:0.##} t)");
                    if (fitted.IsFixed)
                    {
                        ui.Text("fixed", TextKind.Muted, 100f);
                    }
                    else
                    {
                        ui.Button("Remove", () => refit.Remove(fitted), 100f);
                    }
                });
            }

            ui.Text("Spare parts that fit here", TextKind.Section);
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
                int count = spare.Value;
                ui.Row(() =>
                {
                    ui.Text($"{CompanyInventory.Name(component)} ×{count} ({component.InventorySize} slots, {component.Tonnage:0.##} t)");
                    ui.Button("Fit", () => message = refit.Add(component, loc), 100f);
                });
            }
            if (unfit > 0)
            {
                ui.Text($"{unfit} other spare(s) don't fit here.", TextKind.Muted);
            }
            if (refit.Spares.Values.All(v => v <= 0))
            {
                ui.Text("No spare parts. Buy them in the Store or take them as salvage.", TextKind.Muted);
            }

            foreach (string error in refit.Errors)
            {
                ui.Text($"<color=#ff6666>{error}</color>");
            }
            foreach (string warning in refit.WarningList)
            {
                ui.Text($"<color=#ffcc66>{warning}</color>");
            }
            ui.Text($"{refit.Summary}: {refit.CBills:N0} C-bills, "
                    + $"{CompanyEconomy.DaysFor(refit.TechPoints, company.MechTechSkill)} days in the mech lab");
            ui.Row(() =>
            {
                ui.Button("Confirm refit", () =>
                {
                    message = refit.Confirm(company);
                    if (message == null)
                    {
                        message = "Refit confirmed.";
                        refit = null;
                    }
                }, 0f, refit.Changed && refit.Errors.Count == 0);
                ui.Button("Cancel", () =>
                {
                    refit = null;
                    message = null;
                });
            });
        }

        private void ArmorRow(IUi ui, ChassisLocations loc, bool rear, float armor, float max)
        {
            ui.Row(() =>
            {
                ui.Text($"{(rear ? "Rear armor" : "Armor")} {armor:0}/{max:0}", TextKind.Body, 170f);
                ui.Button("−5", () => refit.StepArmor(loc, rear, -1), 56f);
                ui.Button("+5", () => refit.StepArmor(loc, rear, 1), 56f);
            });
        }

        private void DrawStore(IUi ui, Company company)
        {
            if (!CompanyShop.EnsureStock(company))
            {
                ui.Text("The store's stock is loading…", TextKind.Muted);
                return;
            }
            ui.Text($"Local store with {company.Store.Industry} goods; new stock in {CompanyShop.DaysToRestock(company)} days. "
                    + "Spare parts are fitted with Refit in the Mech Bay."
                    + (EraSync.Current == Era.Any ? "" : $" {ForceVariety.EraNames[(int)EraSync.Current]} era: only 'Mechs and gear in service by {ForceVariety.EndYear(EraSync.Current)}."), TextKind.Muted);
            ui.Tabs(StoreViews, storeView, index => storeView = index);
            if (storeView == 0)
            {
                DrawBuy(ui, company);
            }
            else
            {
                DrawSell(ui, company);
            }
        }

        private void DrawBuy(IUi ui, Company company)
        {
            // Out-of-era stock stays on the shelf but isn't offered (spec/20 decision 8).
            var items = company.Store.Items.Where(i => CompanyShop.InEra(i.Kind, i.Id)).ToList();
            BuyGroup(ui, company, "Mechs", items.Where(i => i.Kind == StoreItemKind.Mech));
            BuyGroup(ui, company, "Mech parts", items.Where(i => i.Kind == StoreItemKind.MechPart));
            foreach (var type in StoreOrder)
            {
                BuyGroup(ui, company, type.ToString(), items.Where(i => i.Kind == StoreItemKind.Component && i.Type == type));
            }
        }

        private void BuyGroup(IUi ui, Company company, string title, System.Collections.Generic.IEnumerable<StoreItem> items)
        {
            var list = items.OrderBy(CompanyShop.Name).ToList();
            if (list.Count == 0)
            {
                return;
            }
            ui.Text(title, TextKind.Section);
            foreach (var item in list)
            {
                var stocked = item;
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
                ui.Row(() =>
                {
                    ui.Text($"{CompanyShop.Name(stocked)}{extra}");
                    ui.Button($"Buy: {price:N0}", () => message = CompanyShop.Buy(company, stocked), 170f, company.Funds >= price);
                });
            }
        }

        private void DrawSell(IUi ui, Company company)
        {
            ui.Text("Whole mechs are sold from the Mech Bay; their components come here as spares.", TextKind.Muted);
            if (company.Inventory.Count == 0)
            {
                ui.Text("No spare parts.", TextKind.Muted);
            }
            foreach (var item in company.Inventory.OrderBy(i => i.Type).ThenBy(i => CompanyInventory.Name(i.Type, i.Id)).ToList())
            {
                string name = CompanyInventory.Name(item.Type, item.Id);
                if (item.Undamaged > 0)
                {
                    SellRow(ui, company, item, false, $"{name} ×{item.Undamaged}");
                }
                if (item.Damaged > 0)
                {
                    SellRow(ui, company, item, true, $"{name} (damaged) ×{item.Damaged}");
                }
            }
            foreach (var parts in company.MechParts)
            {
                var stock = CompanyInventory.StockMech(parts.Key);
                ui.Text($"{(stock == null ? parts.Key : CompanyDefs.MechName(stock))} parts: {parts.Value}/{CompanyEconomy.MechPartMax} (can't be sold)", TextKind.Muted);
            }
        }

        private void SellRow(IUi ui, Company company, InventoryItem item, bool damaged, string label)
        {
            ui.Row(() =>
            {
                ui.Text(label);
                ui.Button($"Sell: {CompanyShop.SellPrice(item, damaged):N0}", () => message = CompanyShop.Sell(company, item, damaged), 170f);
            });
        }

        private void DrawSalvage(IUi ui, Company company)
        {
            var offer = company.PendingSalvage;
            if (offer == null)
            {
                ui.Text("No salvage waiting. After a co-op mission, wrecked enemies yield parts and mech parts here; "
                        + "a full set of mech parts becomes a mech.", TextKind.Muted);
                return;
            }
            int picked = CompanySalvage.PickedCount(offer);
            ui.Text($"From {offer.Mission}: you get {offer.Total} items. Choose {offer.Priority} as priority picks "
                    + $"(picked {picked}); the rest are drawn at random, weighted towards weapons and mech parts.");
            foreach (var item in offer.Pool)
            {
                var entry = item;
                ui.Row(() =>
                {
                    ui.Text($"{entry.Name} ×{entry.Count}");
                    ui.Text(entry.Picked > 0 ? $"<b>{entry.Picked} picked</b>" : "", TextKind.Body, 90f);
                    ui.Button("−", () =>
                    {
                        if (CompanySalvage.Pick(offer, entry, -1))
                        {
                            CompanySession.Save();
                        }
                    }, 44f);
                    ui.Button("+", () =>
                    {
                        if (CompanySalvage.Pick(offer, entry, 1))
                        {
                            CompanySession.Save();
                        }
                    }, 44f);
                });
            }
            ui.Button(picked < offer.Priority ? $"Take salvage ({offer.Priority - picked} picks left to chance)" : "Take salvage",
                () => message = string.Join("\n", CompanySalvage.Finalize(company).ToArray()));
        }
    }
}
