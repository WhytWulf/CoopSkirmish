using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech.UI;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// The campaign star map (spec/21 step 4): where the group is, the contract board with each
    /// player's negotiation, travel and reputation. It shares the company screen's place and
    /// swaps with it. F9 or the lobby panel's STAR MAP button shows it.
    /// </summary>
    internal sealed class StarMapWindow : MonoBehaviour
    {
        private const float ReferenceHeight = 1080f;
        private const int WindowId = 0x0C0B0B;
        private static readonly string[] TabNames = { "Contracts", "Travel", "Reputation" };
        private static readonly string[] Percents = Enumerable.Range(0, 100 / ContractTerms.Step + 1).Select(i => $"{i * ContractTerms.Step}%").ToArray();

        private MultiplayerSkirmishLobby lobby;
        private Rect window = new Rect(20, 120, 660, 10);
        private Vector2 bodyScroll;
        private bool shown;
        private int tab;
        private int pickIndex;
        private string message;
        private readonly ImguiUi imgui = new ImguiUi();
        private NativeScreen native;

        public static StarMapWindow Current { get; private set; }

        public bool Shown => shown;

        public void Bind(MultiplayerSkirmishLobby lobby)
        {
            this.lobby = lobby;
            Current = this;
            if (native == null && Settings.Current.NativeCompanyScreen)
            {
                var kit = NativeKit.From(lobby);
                if (kit != null)
                {
                    try
                    {
                        native = NativeScreen.Create(kit, "coop_starMapScreen", "STAR MAP (F9)", new Vector2(20f, 140f), 680f, Draw, Signature);
                    }
                    catch (Exception ex)
                    {
                        Log.Info($"UI: the native star map failed, using the plain window: {ex.GetBaseException().Message}");
                        native = null;
                    }
                }
            }
            Show(false);
        }

        /// <summary>Show or hide; showing hides the company screen, hiding brings it back.</summary>
        public void Show(bool show)
        {
            shown = show;
            if (native != null)
            {
                native.Visible = show;
                native.MarkDirty();
            }
            lobby?.GetComponent<CompanyWindow>()?.Show(!show);
        }

        private void OnDestroy()
        {
            if (Current == this)
            {
                Current = null;
            }
            if (native != null)
            {
                Destroy(native.gameObject);
            }
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F9))
            {
                Show(!shown);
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
            window = UiSkin.OnScreen(GUILayout.Window(WindowId, window, DrawWindow, "Star map (F9)", GUILayout.Width(window.width)), Screen.width / scale, ReferenceHeight);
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

        private string Signature()
        {
            var company = CompanySession.Active;
            var state = Campaign.State;
            var terms = Campaign.Terms;
            return string.Join("|", new[]
            {
                Campaign.On.ToString(), Campaign.IsHost.ToString(), company?.Name, company?.SystemId, company?.Day.ToString(), company?.Funds.ToString(),
                state?.SystemId, state?.ChosenId, (state?.Board.Count ?? -1).ToString(), terms?.CBillPercent.ToString(), terms?.SalvagePercent.ToString(),
                tab.ToString(), pickIndex.ToString(), message, Campaign.LastTrip
            });
        }

        private void Draw(IUi ui)
        {
            ui.Row(() =>
            {
                ui.Button("Company (F8)", () => Show(false), 170f);
                ui.Button("Close", () => Show(false), 120f);
            });
            if (!string.IsNullOrEmpty(message))
            {
                ui.Text(message, TextKind.Muted);
            }
            if (!Campaign.On)
            {
                ui.Text(Campaign.IsHost
                    ? "Campaign mode is off. Turn co-op on and set Mode to Campaign in the CO-OP VS AI panel."
                    : "The host hasn't started a campaign.", TextKind.Muted);
                return;
            }
            var company = CompanySession.Active;
            var map = CampaignCatalog.Map;
            if (company == null)
            {
                ui.Text("Campaigns need a company: start or load one in the Company screen (F8). "
                        + (Campaign.IsHost ? "Your company's location is where the group is." : "Without one you play without pay or travel."), TextKind.Muted);
                if (Campaign.IsHost)
                {
                    return;
                }
            }
            if (Campaign.IsHost && company.SystemId == null)
            {
                DrawStart(ui, map);
                return;
            }
            var state = Campaign.State;
            var here = map.Get(state?.SystemId);
            if (here == null)
            {
                ui.Text("Waiting for the host's location…", TextKind.Muted);
                return;
            }
            ui.Text($"<b>{here.Name}</b>   {CampaignCatalog.FactionName(here.Owner)}   difficulty {here.Difficulty}"
                    + (here.FuelingStation ? "   fuel station" : ""));
            if (company != null)
            {
                ui.Text($"{company.Name}: day {company.Day}, {company.Funds:N0} C-bills. New contracts in {ContractBoard.PeriodDays - company.Day % ContractBoard.PeriodDays} days.", TextKind.Muted);
            }
            if (!string.IsNullOrEmpty(Campaign.LastTrip))
            {
                ui.Text(Campaign.LastTrip, TextKind.Muted);
            }
            ui.Tabs(TabNames, tab, index => tab = index);
            ui.Scroll(460f, () =>
            {
                switch (tab)
                {
                    case 0:
                        DrawContracts(ui, state, company);
                        break;
                    case 1:
                        DrawTravel(ui, map, here, company);
                        break;
                    default:
                        DrawReputation(ui, here, company);
                        break;
                }
            });
        }

        private void DrawStart(IUi ui, StarMap map)
        {
            ui.Text("Choose where your company starts. Moving here is free; after that, travel takes days and jump costs.");
            var systems = map.Systems.OrderBy(s => s.Difficulty).ThenBy(s => s.Name, StringComparer.Ordinal).ToList();
            pickIndex = Mathf.Clamp(pickIndex, 0, Math.Max(0, systems.Count - 1));
            if (systems.Count == 0)
            {
                ui.Text("No star systems were loaded; see CoopSkirmish.log.", TextKind.Muted);
                return;
            }
            ui.Row(() =>
            {
                ui.Choice(systems.Select(s => $"{s.Name} (difficulty {s.Difficulty})").ToList(), pickIndex, index => pickIndex = index, 400f);
                ui.Button("Start here", () => Campaign.Place(systems[pickIndex].Id), 180f);
            });
            var pick = systems[pickIndex];
            ui.Text($"{CampaignCatalog.FactionName(pick.Owner)}. Employers: {Names(pick.Employers)}. Enemies: {Names(pick.Targets)}.", TextKind.Muted);
        }

        private void DrawContracts(IUi ui, CampaignState state, Company company)
        {
            var chosen = state.Chosen;
            if (chosen != null)
            {
                ui.Text("Chosen contract", TextKind.Section);
                ui.Text($"<b>{Campaign.Title(chosen)}</b>\n{Details(chosen)}");
                DrawNegotiation(ui, company);
                if (Campaign.IsHost)
                {
                    ui.Button("Pick another", () => Campaign.Choose(null), 200f);
                }
                return;
            }
            ui.Text(Campaign.IsHost
                ? "Choose the group's contract. Every player then sets their own terms; the map, enemies and difficulty are the same for all."
                : "The host chooses the contract; then you set your own terms here.", TextKind.Muted);
            if (state.Board.Count == 0)
            {
                ui.Text("No contracts here. Travel, or wait for new ones.", TextKind.Muted);
            }
            foreach (var contract in state.Board)
            {
                var offer = contract;
                ui.Row(() =>
                {
                    ui.Text($"<b>{Campaign.Title(offer)}</b>\n{Details(offer)}");
                    if (Campaign.IsHost)
                    {
                        ui.Button("Choose", () =>
                        {
                            Campaign.Choose(offer.Id);
                            CoopNotice.SendIfGuestsPresent();
                        }, 120f);
                    }
                });
            }
        }

        private static string Details(CampaignContract contract) =>
            $"Difficulty {contract.Difficulty}   {contract.Value:N0} C-bills   {MapLabel(contract)}";

        private static string MapLabel(CampaignContract contract) =>
            string.IsNullOrEmpty(contract.MapName) ? contract.MapId : contract.MapName.Replace("mapGeneral_", "").Replace("_", " ");

        private void DrawNegotiation(IUi ui, Company company)
        {
            var terms = Campaign.Terms;
            if (terms == null)
            {
                return;
            }
            ui.Text("Your terms", TextKind.Section);
            ui.Row(() =>
            {
                ui.Text("C-bills", TextKind.Body, 90f);
                ui.Choice(Percents, terms.CBillPercent / ContractTerms.Step, index => terms.SetCBills(index * ContractTerms.Step), 130f);
                ui.Text("Salvage", TextKind.Body, 90f);
                ui.Choice(Percents, terms.SalvagePercent / ContractTerms.Step, index => terms.SetSalvage(index * ContractTerms.Step), 130f);
            });
            long pay = CompanyEconomy.MissionPay(terms.Value, true, true, terms.CBillShare);
            int salvage = CompanyEconomy.SalvageCount(terms.SalvagePotential, BattleTech.MissionResult.Victory, 0, terms.SalvageShare);
            Reputation.Change(terms, true, true, out int employer, out int target);
            ui.Text($"On victory: {pay:N0} C-bills, {salvage} salvage, reputation {CampaignCatalog.FactionName(terms.Employer)} +{employer}, "
                    + $"{CampaignCatalog.FactionName(terms.Target)} {target}. The {terms.ReputationPercent}% left over goes to reputation.", TextKind.Muted);
            if (company != null)
            {
                var standing = Reputation.Of(company.ReputationWith(terms.Employer));
                ui.Text($"Your standing with {CampaignCatalog.FactionName(terms.Employer)}: {standing}.", TextKind.Muted);
            }
            else
            {
                ui.Text("You have no company, so these terms don't apply to you.", TextKind.Muted);
            }
        }

        private void DrawTravel(IUi ui, StarMap map, StarSystemInfo here, Company company)
        {
            if (!Campaign.IsHost)
            {
                ui.Text("The host travels; your company follows on its own, passing the same days and paying its own jumps "
                        + $"({StarMap.JumpShipCost:N0} C-bills each).", TextKind.Muted);
                return;
            }
            ui.Text($"Each jump takes {StarMap.DaysPerJump} days and costs {StarMap.JumpShipCost:N0} C-bills, plus the days to reach the jump point "
                    + "at each end. Days spent travelling heal pilots and run the mech lab. Every player's company travels with you.", TextKind.Muted);
            ui.Text("One jump away", TextKind.Section);
            foreach (var next in map.Neighbours(here.Id).OrderBy(s => s.Difficulty).ThenBy(s => s.Name, StringComparer.Ordinal))
            {
                TravelRow(ui, map, here, next, company);
            }
            ui.Text("Further", TextKind.Section);
            var all = map.Systems.Where(s => s != here).OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
            pickIndex = Mathf.Clamp(pickIndex, 0, Math.Max(0, all.Count - 1));
            if (all.Count > 0)
            {
                ui.Choice(all.Select(s => s.Name).ToList(), pickIndex, index => pickIndex = index, 400f);
                TravelRow(ui, map, here, all[pickIndex], company);
            }
        }

        private void TravelRow(IUi ui, StarMap map, StarSystemInfo here, StarSystemInfo to, Company company)
        {
            var route = map.Route(here.Id, to.Id);
            if (route == null)
            {
                return;
            }
            string text = $"<b>{to.Name}</b> (difficulty {to.Difficulty}, {CampaignCatalog.FactionName(to.Owner)})\n"
                          + $"{route.Jumps} jump(s), {route.Days} days, {route.Cost:N0} C-bills";
            ui.Row(() =>
            {
                ui.Text(text);
                ui.Button("Travel", () => ConfirmTravel(route), 120f, company != null && company.Deployed == null);
            });
        }

        private void ConfirmTravel(StarRoute route)
        {
            var to = route.Systems.Last();
            string via = route.Jumps > 1 ? $" via {string.Join(", ", route.Systems.Skip(1).Take(route.Jumps - 1).Select(s => s.Name).ToArray())}" : "";
            NativeUi.Confirm("Travel", $"Travel to {to.Name}{via}?\n{route.Days} days pass and {route.Cost:N0} C-bills are paid, for every player's company. "
                                       + "The current contracts are lost.", "Travel", () =>
            {
                message = Campaign.Travel(CompanySession.Active, to.Id);
                if (message == null)
                {
                    SendChat($"Travelled to {to.Name}: {route.Days} days, {route.Cost:N0} C-bills. Your companies follow.");
                }
                native?.MarkDirty();
            });
        }

        private void DrawReputation(IUi ui, StarSystemInfo here, Company company)
        {
            if (company == null)
            {
                ui.Text("No company.", TextKind.Muted);
                return;
            }
            ui.Text("Reputation goes up with employers you win for (more if you negotiate for it) and down with the factions you fight. "
                    + "Employers that hate you offer no contracts.", TextKind.Muted);
            var factions = new HashSet<string>(company.Reputation.Keys);
            factions.UnionWith(here.Employers);
            foreach (string faction in factions.OrderByDescending(f => company.ReputationWith(f)).ThenBy(f => f, StringComparer.Ordinal))
            {
                int points = company.ReputationWith(faction);
                ui.Text($"{CampaignCatalog.FactionName(faction)}: {Reputation.Of(points)} ({points})");
            }
        }

        private static void SendChat(string text)
        {
            var game = BattleTech.UnityGameInstance.BattleTechGame;
            var session = game.NetworkGameInstance?.ActiveSession;
            if (session != null && session.IsHost && session.RemotePlayers.Count > 0)
            {
                game.MessageCenter.PublishMessage(new BattleTech.ChatMessage(game.ProfileManager.ActiveSession.Callsign, text));
            }
        }

        private static string Names(IEnumerable<string> ids) => string.Join(", ", ids.Select(CampaignCatalog.FactionName).ToArray());
    }
}
