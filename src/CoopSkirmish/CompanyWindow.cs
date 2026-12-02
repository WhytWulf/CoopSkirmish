using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.UI;
using Harmony;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// The company screen on the multiplayer lobby, for every player: found or open a company,
    /// pick its lance, repair and refit mechs, train and hire pilots, buy and sell, pick salvage,
    /// and pass time. Written once against IUi (spec/22 step C): a native screen built from the
    /// lobby's own widgets, or the IMGUI window when those can't be copied. F8 shows or hides it.
    /// </summary>
    internal partial class CompanyWindow : MonoBehaviour
    {
        private const float ReferenceHeight = 1080f;
        private const int WindowId = 0x0C0B0A;
        private static readonly string[] Tabs = { "Lance", "Mech Bay", "Barracks", "Store", "Salvage", "Ledger" };

        private MultiplayerSkirmishLobby lobby;
        private Rect window = new Rect(20, 120, 660, 10);
        private Vector2 bodyScroll;
        private bool shown = true;
        private int tab;
        private string newName = "";
        private string message;
        private bool showHiring;
        private readonly Dictionary<string, CompanyDefs.RepairPlan> plans = new Dictionary<string, CompanyDefs.RepairPlan>();
        private readonly ImguiUi imgui = new ImguiUi();
        private NativeScreen native;

        public void Bind(MultiplayerSkirmishLobby lobby)
        {
            this.lobby = lobby;
            CompanySession.RestoreLast();
            CompanyTraining.Warm();
            CompanyInventory.Warm();
            if (native == null && Settings.Current.NativeCompanyScreen)
            {
                var kit = NativeKit.From(lobby);
                if (kit != null)
                {
                    try
                    {
                        native = NativeScreen.Create(kit, "coop_companyScreen", "COMPANY (F8)", new Vector2(20f, 140f), 680f, Draw, Signature);
                        Log.Info("UI: built the native company screen.");
                    }
                    catch (System.Exception ex)
                    {
                        Log.Info($"UI: the native company screen failed, using the plain window: {ex.GetBaseException().Message}");
                        native = null;
                    }
                }
            }
            if (native != null)
            {
                native.Visible = shown;
                native.MarkDirty();
            }
        }

        /// <summary>Show or hide (the star map takes this screen's place while it is open).</summary>
        public void Show(bool show)
        {
            shown = show;
            if (native != null)
            {
                native.Visible = show;
                native.MarkDirty();
            }
        }

        private void OnDestroy()
        {
            // The lobby is pooled and reused; its next Init builds a fresh screen.
            if (native != null)
            {
                Destroy(native.gameObject);
            }
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F8))
            {
                if (!shown && StarMapWindow.Current != null && StarMapWindow.Current.Shown)
                {
                    StarMapWindow.Current.Show(false);
                }
                else
                {
                    Show(!shown);
                }
            }
        }

        private void OnGUI()
        {
            if (native != null || !shown || lobby == null || NativeUi.ModalOpen)
            {
                return;
            }
            UiSkin.Use();
            float scale = Screen.height / ReferenceHeight;
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            window.height = 10f;
            window.width = UiSkin.WindowWidth(UiSkin.BodyWidth(WindowId, 636f));
            window = UiSkin.OnScreen(GUILayout.Window(WindowId, window, DrawWindow, "Company (F8)", GUILayout.Width(window.width)), Screen.width / scale, ReferenceHeight);
            UiGuard.Cover(WindowId, window, scale);
            GUI.matrix = previous;
        }

        private void DrawWindow(int id)
        {
            bodyScroll = UiSkin.BeginBody(id, bodyScroll, window, ReferenceHeight, 636f);
            imgui.Begin();
            Draw(imgui);
            UiSkin.EndBody(id, window, ReferenceHeight, 636f);
            imgui.Flush();
            GUI.DragWindow();
        }

        // Anything that changes what the screen shows, for the native screen's rebuild check.
        private string Signature()
        {
            var company = CompanySession.Active;
            if (company == null)
            {
                return "none|" + message + "|" + CompanyStore.List().Count;
            }
            return string.Join("|", new[]
            {
                company.Name, company.Day.ToString(), company.Funds.ToString(), message, CompanySession.Deploy.ToString(),
                company.Mechs.Count.ToString(), company.Pilots.Count.ToString(), company.MechLab.Sum(w => w.TechPointsRemaining).ToString(),
                company.Inventory.Sum(i => i.Undamaged + i.Damaged).ToString(), company.MechParts.Values.Sum().ToString(),
                (company.PendingSalvage != null).ToString(), (company.Store?.Items.Count ?? -1).ToString(),
                string.Join(",", company.Lance.Select(s => s.MechUid + "/" + s.PilotUid).ToArray()),
                plans.Count.ToString(), LobbyPilots().Count().ToString(), refit?.Summary ?? "", company.History.Count.ToString()
            });
        }

        private void Draw(IUi ui)
        {
            var company = CompanySession.Active;
            if (company == null)
            {
                DrawNoCompany(ui);
            }
            else
            {
                DrawCompany(ui, company);
            }
            if (!string.IsNullOrEmpty(message))
            {
                ui.Text($"<color=#ffcc66>{message}</color>");
            }
        }

        private void DrawNoCompany(IUi ui)
        {
            ui.Text("A company keeps your pilots, mechs and C-bills between co-op matches. It is saved on this computer.");
            ui.Row(() =>
            {
                ui.Text("Name", TextKind.Body, 60f);
                ui.Input(newName, text => newName = text);
            });
            ui.Button("Found company with my current lobby lance", () => message = CompanySession.Create(newName, LobbyLance()));
            var saved = CompanyStore.List();
            if (saved.Count > 0)
            {
                ui.Text("Open a saved company", TextKind.Section);
                foreach (string name in saved)
                {
                    string file = name;
                    ui.Button(file, () =>
                    {
                        CompanySession.Open(file);
                        message = CompanySession.Active == null ? $"Could not read {file}." : null;
                    });
                }
            }
        }

        private void DrawCompany(IUi ui, Company company)
        {
            ui.Row(() =>
            {
                ui.Text($"<b>{company.Name}</b>   Day {company.Day}   {company.Funds:N0} C-bills");
                ui.Button("Close", () =>
                {
                    CompanySession.Close();
                    refit = null;
                    message = null;
                }, 90f);
            });
            ui.Text($"Monthly costs in {CompanySession.DaysToPayday(company)} days: {CompanySession.Expenses(company):N0} C-bills", TextKind.Muted);
            if (company.Funds < 0)
            {
                ui.Text("<color=#ff6666>In debt: no repairs or hiring until a mission pays.</color>");
            }
            if (company.PendingSalvage != null)
            {
                ui.Text($"<color=#66ccff>Salvage from {company.PendingSalvage.Mission} is waiting in the Salvage tab.</color>");
            }
            ui.Toggle("Deploy the company lance in co-op matches", CompanySession.Deploy, value => CompanySession.Deploy = value);
            ui.Tabs(Tabs, tab, index =>
            {
                tab = index;
                message = null;
            });
            ui.Scroll(430f, () =>
            {
                switch (tab)
                {
                    case 0:
                        DrawLance(ui, company);
                        break;
                    case 1:
                        DrawMechBay(ui, company);
                        break;
                    case 2:
                        DrawBarracks(ui, company);
                        break;
                    case 3:
                        DrawStore(ui, company);
                        break;
                    case 4:
                        DrawSalvage(ui, company);
                        break;
                    default:
                        DrawLedger(ui, company);
                        break;
                }
            });
            ui.Row(() =>
            {
                ui.Button("Pass 1 day", () => Pass(company, 1));
                ui.Button("Pass 7 days", () => Pass(company, 7));
                ui.Button("Until repairs and healing are done", () =>
                {
                    int days = DaysUntilIdle(company);
                    if (days > 0)
                    {
                        Pass(company, days);
                    }
                }, 300f);
            });
        }

        private void Pass(Company company, int days)
        {
            CompanySession.PassDays(company, days);
            CompanySession.Save();
            message = $"{days} day(s) passed.";
        }

        private static int DaysUntilIdle(Company company)
        {
            int lab = company.MechLab.Sum(w => w.TechPointsRemaining);
            int heal = company.Pilots.Where(p => p.State == CompanyPilotState.Active).Select(p => p.HealRemaining).DefaultIfEmpty(0).Max();
            return Mathf.Min(365, Mathf.Max(CompanyEconomy.DaysFor(lab, company.MechTechSkill), CompanyEconomy.DaysFor(heal, company.MedTechSkill)));
        }

        private void DrawLance(IUi ui, Company company)
        {
            ui.Text("The lance you deploy. While deploying, the lobby's own lance panel is ignored, but it must still hold a valid lance to ready up.", TextKind.Muted);
            var mechs = company.Mechs.Where(m => CompanySession.MechAvailable(company, m)).ToList();
            var pilots = company.Pilots.Where(CompanySession.PilotAvailable).ToList();
            while (company.Lance.Count < 4)
            {
                company.Lance.Add(new LanceSlot());
            }
            // Index 0 is "none"; the rest follow the available lists.
            var mechUids = new List<string> { null };
            mechUids.AddRange(mechs.Select(m => m.Uid));
            var mechNames = new List<string> { "(no mech)" };
            mechNames.AddRange(mechs.Select(m => CompanyDefs.MechName(CompanyDefs.Mech(m))));
            var pilotUids = new List<string> { null };
            pilotUids.AddRange(pilots.Select(p => p.Uid));
            var pilotNames = new List<string> { "(no pilot)" };
            pilotNames.AddRange(pilots.Select(p => CompanyDefs.PilotName(CompanyDefs.Pilot(p))));
            for (int i = 0; i < 4; i++)
            {
                var slot = company.Lance[i];
                ui.Row(() =>
                {
                    ui.Text($"{company.Lance.IndexOf(slot) + 1}.", TextKind.Body, 24f);
                    ui.Choice(mechNames, Mathf.Max(0, mechUids.IndexOf(slot.MechUid)), index =>
                    {
                        slot.MechUid = mechUids[index];
                        CompanySession.Save();
                    }, 285f);
                    ui.Choice(pilotNames, Mathf.Max(0, pilotUids.IndexOf(slot.PilotUid)), index =>
                    {
                        slot.PilotUid = pilotUids[index];
                        CompanySession.Save();
                    }, 285f);
                });
            }
            int ready = CompanySession.DeployableLance(company).Count;
            ui.Text(ready == 0 ? "<color=#ff6666>Nothing can deploy.</color>" : $"{ready} unit(s) will deploy.");
            ui.Button("Fill with ready mechs and pilots", () =>
            {
                CompanySession.AutoFillLance(company);
                CompanySession.Save();
            });
        }

        private void DrawMechBay(IUi ui, Company company)
        {
            if (refit != null)
            {
                DrawRefit(ui, company);
                return;
            }
            ui.Text($"Mech techs work {company.MechTechSkill} tech points a day, one job at a time.", TextKind.Muted);
            foreach (var order in company.MechLab)
            {
                ui.Text($"• {order.Description} — {order.TechPointsRemaining} TP left, "
                        + $"{CompanyEconomy.DaysFor(order.TechPointsRemaining, company.MechTechSkill)} days");
            }
            foreach (var mech in company.Mechs.Where(m => m.State == CompanyMechState.Active).ToList())
            {
                var def = CompanyDefs.Mech(mech);
                var current = mech;
                ui.Row(() =>
                {
                    ui.Text($"{CompanyDefs.MechName(def)} — {CompanySession.MechStatus(company, current)}");
                    bool inLab = company.InMechLab(current.Uid);
                    if (!inLab && CompanyDefs.IsDamaged(def))
                    {
                        var plan = Plan(company, current);
                        string label = plan == null ? "Repair (loading)"
                            : $"Repair: {plan.CBills:N0}, {CompanyEconomy.DaysFor(plan.TechPoints, company.MechTechSkill)} d";
                        ui.Button(label, () => message = CompanySession.StartRepair(company, current), 210f, plan != null);
                    }
                    else if (!inLab)
                    {
                        ui.Button("Refit", () =>
                        {
                            refit = CompanyRefit.Begin(company, current, out message);
                            refitLocation = 0;
                        }, 80f);
                    }
                    if (!inLab)
                    {
                        ui.Button("Sell", () => NativeUi.Confirm("Sell 'Mech",
                            $"Sell the {CompanyDefs.MechName(def)} for <color={UiSkin.AccentHex}>{CompanyShop.MechSellPrice(def):N0} C-bills</color>?\n\nOnly the chassis is sold: its weapons and equipment go to your spares. This can't be undone.",
                            "Sell", () =>
                            {
                                message = CompanyShop.SellMech(company, current);
                                native?.MarkDirty();
                            }), 70f);
                    }
                });
            }
            foreach (var mech in company.Mechs.Where(m => m.State == CompanyMechState.Lost).ToList())
            {
                ui.Text($"<color=#999999>{CompanyDefs.MechName(CompanyDefs.Mech(mech))} — lost</color>");
            }
        }

        private CompanyDefs.RepairPlan Plan(Company company, CompanyMech mech)
        {
            // Spares change the price, so the inventory is part of the key.
            string key = mech.MechDefJson + "|" + string.Join(",", company.Inventory.Select(i => i.Id + ":" + i.Undamaged));
            if (plans.TryGetValue(key, out var plan))
            {
                return plan;
            }
            plan = CompanyDefs.PlanRepair(company, mech);
            if (plan != null)
            {
                plans[key] = plan;
            }
            return plan;
        }

        private void DrawBarracks(IUi ui, Company company)
        {
            ui.Text($"Skill costs XP; the med bay heals {company.MedTechSkill} points a day.", TextKind.Muted);
            foreach (var pilot in company.Pilots.Where(p => p.State == CompanyPilotState.Active).ToList())
            {
                var def = CompanyDefs.Pilot(pilot);
                var current = pilot;
                ui.Row(() =>
                {
                    ui.Text($"<b>{CompanyDefs.PilotName(def)}</b> — {CompanySession.PilotStatus(company, current)}, "
                            + $"{def.ExperienceUnspent} XP, {CompanySession.Salary(def):N0}/month");
                    ui.Button("Dismiss", () => NativeUi.Confirm("Dismiss MechWarrior",
                        $"Dismiss {CompanyDefs.PilotName(def)}? They leave the company for good, with their experience.",
                        "Dismiss", () =>
                        {
                            CompanySession.Dismiss(company, current);
                            native?.MarkDirty();
                        }), 100f);
                });
                ui.Row(() =>
                {
                    foreach (var skill in CompanyTraining.Skills)
                    {
                        var trained = skill;
                        int cost = CompanyTraining.CostToRaise(def, trained);
                        string label = cost < 0 ? $"{trained} {def.GetBaseSkill(trained)} (max)" : $"{trained} {def.GetBaseSkill(trained)} +{cost}";
                        ui.Button(label, () => message = CompanyTraining.Raise(company, current, trained), 0f, cost >= 0 && def.ExperienceUnspent >= cost);
                    }
                });
            }
            foreach (var pilot in company.Pilots.Where(p => p.State == CompanyPilotState.Dead).ToList())
            {
                ui.Text($"<color=#999999>{CompanyDefs.PilotName(CompanyDefs.Pilot(pilot))} — KIA</color>");
            }
            ui.Toggle("Hire pilots", showHiring, value => showHiring = value);
            if (!showHiring)
            {
                return;
            }
            var hired = new HashSet<string>(company.Pilots.Select(p => CompanyDefs.Pilot(p).Description.Id));
            foreach (var stock in LobbyPilots().Where(p => !hired.Contains(p.Description.Id)))
            {
                var candidate = stock;
                int cost = CompanyEconomy.HiringCost(stock.BaseGunnery + stock.BasePiloting + stock.BaseGuts + stock.BaseTactics);
                ui.Row(() =>
                {
                    ui.Text($"{CompanyDefs.PilotName(candidate)} {candidate.BaseGunnery}/{candidate.BasePiloting}/{candidate.BaseGuts}/{candidate.BaseTactics}");
                    ui.Button($"Hire: {cost:N0}", () => message = CompanySession.Hire(company, candidate), 170f);
                });
            }
        }

        private void DrawLedger(IUi ui, Company company)
        {
            foreach (var record in Enumerable.Reverse(company.History).Take(10))
            {
                ui.Text($"Day {record.Day}: {record.Mission} — {record.Result}, {record.Pay:N0} C-bills, {record.Xp} XP");
            }
            ui.Text("Recent entries", TextKind.Section);
            foreach (string line in Enumerable.Reverse(company.Ledger).Take(25))
            {
                ui.Text(line, TextKind.Muted);
            }
        }

        private LanceConfiguration LobbyLance()
        {
            var panel = Traverse.Create(lobby).Field("_lancePreview").GetValue<LancePreviewPanel>();
            return panel?.GetLanceConfiguration();
        }

        private IEnumerable<PilotDef> LobbyPilots()
        {
            return lobby == null ? new List<PilotDef>() : Traverse.Create(lobby).Field("pilotList").GetValue<List<PilotDef>>() ?? new List<PilotDef>();
        }
    }
}
