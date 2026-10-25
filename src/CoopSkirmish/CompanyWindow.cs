using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.UI;
using Harmony;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// IMGUI company screen on the multiplayer lobby, for every player: found or open a
    /// company, pick its lance, repair mechs, train and hire pilots, and pass time.
    /// </summary>
    internal class CompanyWindow : MonoBehaviour
    {
        private const float ReferenceHeight = 1080f;
        private const int WindowId = 0x0C0B0A;
        private static readonly string[] Tabs = { "Lance", "Mech Bay", "Barracks", "Ledger" };

        private MultiplayerSkirmishLobby lobby;
        private Rect window = new Rect(20, 120, 560, 10);
        private bool shown = true;
        private int tab;
        private Vector2 scroll;
        private string newName = "";
        private string message;
        private bool showHiring;
        private string confirmDismiss;
        private GUIStyle wrap;
        private readonly Dictionary<string, CompanyDefs.RepairPlan> plans = new Dictionary<string, CompanyDefs.RepairPlan>();

        public void Bind(MultiplayerSkirmishLobby lobby)
        {
            this.lobby = lobby;
            CompanySession.RestoreLast();
            CompanyTraining.Warm();
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F8))
            {
                shown = !shown;
            }
        }

        private void OnGUI()
        {
            if (!shown || lobby == null)
            {
                return;
            }
            if (wrap == null)
            {
                wrap = new GUIStyle(GUI.skin.label) { wordWrap = true, richText = true };
            }
            float scale = Screen.height / ReferenceHeight;
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            window.height = 10f;
            window = GUILayout.Window(WindowId, window, DrawWindow, "Company (F8)");
            GUI.matrix = previous;
        }

        private void DrawWindow(int id)
        {
            var company = CompanySession.Active;
            if (company == null)
            {
                DrawNoCompany();
            }
            else
            {
                DrawCompany(company);
            }
            if (!string.IsNullOrEmpty(message))
            {
                GUILayout.Label($"<color=#ffcc66>{message}</color>", wrap);
            }
            GUI.DragWindow();
        }

        private void DrawNoCompany()
        {
            GUILayout.Label("A company keeps your pilots, mechs and C-bills between co-op matches. It is saved on this computer.", wrap);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Name", GUILayout.Width(50));
            newName = GUILayout.TextField(newName, 40);
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Found company with my current lobby lance"))
            {
                message = CompanySession.Create(newName, LobbyLance());
            }
            var saved = CompanyStore.List();
            if (saved.Count > 0)
            {
                GUILayout.Label("Open a saved company");
                foreach (string name in saved)
                {
                    if (GUILayout.Button(name))
                    {
                        CompanySession.Open(name);
                        message = CompanySession.Active == null ? $"Could not read {name}." : null;
                    }
                }
            }
        }

        private void DrawCompany(Company company)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<b>{company.Name}</b>   Day {company.Day}   {company.Funds:N0} C-bills", wrap);
            if (GUILayout.Button("Close", GUILayout.Width(60)))
            {
                CompanySession.Close();
                return;
            }
            GUILayout.EndHorizontal();
            GUILayout.Label($"Monthly costs in {CompanySession.DaysToPayday(company)} days: {CompanySession.Expenses(company):N0} C-bills", wrap);
            if (company.Funds < 0)
            {
                GUILayout.Label("<color=#ff6666>In debt: no repairs or hiring until a mission pays.</color>", wrap);
            }
            CompanySession.Deploy = GUILayout.Toggle(CompanySession.Deploy, " Deploy the company lance in co-op matches");
            tab = GUILayout.Toolbar(tab, Tabs);
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(420));
            switch (tab)
            {
                case 0:
                    DrawLance(company);
                    break;
                case 1:
                    DrawMechBay(company);
                    break;
                case 2:
                    DrawBarracks(company);
                    break;
                default:
                    DrawLedger(company);
                    break;
            }
            GUILayout.EndScrollView();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Pass 1 day"))
            {
                Pass(company, 1);
            }
            if (GUILayout.Button("Pass 7 days"))
            {
                Pass(company, 7);
            }
            if (GUILayout.Button("Until repairs and healing are done"))
            {
                int days = DaysUntilIdle(company);
                if (days > 0)
                {
                    Pass(company, days);
                }
            }
            GUILayout.EndHorizontal();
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

        private void DrawLance(Company company)
        {
            GUILayout.Label("The lance you deploy. While deploying, the lobby's own lance panel is ignored, but it must still hold a valid lance to ready up.", wrap);
            var mechs = company.Mechs.Where(m => CompanySession.MechAvailable(company, m)).ToList();
            var pilots = company.Pilots.Where(CompanySession.PilotAvailable).ToList();
            while (company.Lance.Count < 4)
            {
                company.Lance.Add(new LanceSlot());
            }
            bool changed = false;
            for (int i = 0; i < 4; i++)
            {
                var slot = company.Lance[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{i + 1}.", GUILayout.Width(20));
                changed |= Cycle(ref slot.MechUid, mechs.Select(m => m.Uid).ToList(),
                    uid => uid == null ? "(no mech)" : CompanyDefs.MechName(CompanyDefs.Mech(company.Mech(uid))));
                changed |= Cycle(ref slot.PilotUid, pilots.Select(p => p.Uid).ToList(),
                    uid => uid == null ? "(no pilot)" : CompanyDefs.PilotName(CompanyDefs.Pilot(company.Pilot(uid))));
                GUILayout.EndHorizontal();
            }
            int ready = CompanySession.DeployableLance(company).Count;
            GUILayout.Label(ready == 0 ? "<color=#ff6666>Nothing can deploy.</color>" : $"{ready} unit(s) will deploy.", wrap);
            if (GUILayout.Button("Fill with ready mechs and pilots"))
            {
                CompanySession.AutoFillLance(company);
                changed = true;
            }
            if (changed)
            {
                CompanySession.Save();
            }
        }

        /// <summary>A button that steps through the choices, including "none".</summary>
        private static bool Cycle(ref string current, List<string> choices, System.Func<string, string> label)
        {
            if (!GUILayout.Button(label(choices.Contains(current) ? current : null), GUILayout.Width(250)))
            {
                return false;
            }
            int index = choices.IndexOf(current);
            current = index + 1 < choices.Count ? choices[index + 1] : null;
            return true;
        }

        private void DrawMechBay(Company company)
        {
            GUILayout.Label($"Mech techs work {company.MechTechSkill} tech points a day, one job at a time.", wrap);
            foreach (var order in company.MechLab)
            {
                GUILayout.Label($"• {order.Description} — {order.TechPointsRemaining} TP left, "
                                + $"{CompanyEconomy.DaysFor(order.TechPointsRemaining, company.MechTechSkill)} days", wrap);
            }
            foreach (var mech in company.Mechs.Where(m => m.State == CompanyMechState.Active))
            {
                var def = CompanyDefs.Mech(mech);
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{CompanyDefs.MechName(def)} — {CompanySession.MechStatus(company, mech)}", wrap, GUILayout.Width(300));
                if (!company.InMechLab(mech.Uid) && CompanyDefs.IsDamaged(def))
                {
                    var plan = Plan(mech);
                    string label = plan == null ? "Repair (loading)"
                        : $"Repair: {plan.CBills:N0}, {CompanyEconomy.DaysFor(plan.TechPoints, company.MechTechSkill)} days";
                    if (GUILayout.Button(label))
                    {
                        message = CompanySession.StartRepair(company, mech);
                    }
                }
                GUILayout.EndHorizontal();
            }
            foreach (var mech in company.Mechs.Where(m => m.State == CompanyMechState.Lost))
            {
                GUILayout.Label($"<color=#999999>{CompanyDefs.MechName(CompanyDefs.Mech(mech))} — lost</color>", wrap);
            }
        }

        private CompanyDefs.RepairPlan Plan(CompanyMech mech)
        {
            if (plans.TryGetValue(mech.MechDefJson, out var plan))
            {
                return plan;
            }
            plan = CompanyDefs.PlanRepair(mech);
            if (plan != null)
            {
                plans[mech.MechDefJson] = plan;
            }
            return plan;
        }

        private void DrawBarracks(Company company)
        {
            GUILayout.Label($"Skill costs XP; the med bay heals {company.MedTechSkill} points a day.", wrap);
            foreach (var pilot in company.Pilots.Where(p => p.State == CompanyPilotState.Active).ToList())
            {
                var def = CompanyDefs.Pilot(pilot);
                GUILayout.BeginHorizontal();
                GUILayout.Label($"<b>{CompanyDefs.PilotName(def)}</b> — {CompanySession.PilotStatus(company, pilot)}, "
                                + $"{def.ExperienceUnspent} XP, {CompanySession.Salary(def):N0}/month", wrap);
                if (confirmDismiss == pilot.Uid)
                {
                    if (GUILayout.Button("Really dismiss", GUILayout.Width(110)))
                    {
                        CompanySession.Dismiss(company, pilot);
                        confirmDismiss = null;
                    }
                }
                else if (GUILayout.Button("Dismiss", GUILayout.Width(70)))
                {
                    confirmDismiss = pilot.Uid;
                }
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                foreach (var skill in CompanyTraining.Skills)
                {
                    int cost = CompanyTraining.CostToRaise(def, skill);
                    string label = cost < 0 ? $"{skill} {def.GetBaseSkill(skill)} (max)" : $"{skill} {def.GetBaseSkill(skill)} +{cost}";
                    GUI.enabled = cost >= 0 && def.ExperienceUnspent >= cost;
                    if (GUILayout.Button(label))
                    {
                        message = CompanyTraining.Raise(company, pilot, skill);
                    }
                    GUI.enabled = true;
                }
                GUILayout.EndHorizontal();
            }
            foreach (var pilot in company.Pilots.Where(p => p.State == CompanyPilotState.Dead))
            {
                GUILayout.Label($"<color=#999999>{CompanyDefs.PilotName(CompanyDefs.Pilot(pilot))} — KIA</color>", wrap);
            }
            showHiring = GUILayout.Toggle(showHiring, " Hire pilots");
            if (!showHiring)
            {
                return;
            }
            var hired = new HashSet<string>(company.Pilots.Select(p => CompanyDefs.Pilot(p).Description.Id));
            foreach (var stock in LobbyPilots().Where(p => !hired.Contains(p.Description.Id)))
            {
                int cost = CompanyEconomy.HiringCost(stock.BaseGunnery + stock.BasePiloting + stock.BaseGuts + stock.BaseTactics);
                GUILayout.BeginHorizontal();
                GUILayout.Label($"{CompanyDefs.PilotName(stock)} {stock.BaseGunnery}/{stock.BasePiloting}/{stock.BaseGuts}/{stock.BaseTactics}", GUILayout.Width(300));
                if (GUILayout.Button($"Hire: {cost:N0}"))
                {
                    message = CompanySession.Hire(company, stock);
                }
                GUILayout.EndHorizontal();
            }
        }

        private void DrawLedger(Company company)
        {
            foreach (var record in Enumerable.Reverse(company.History).Take(10))
            {
                GUILayout.Label($"Day {record.Day}: {record.Mission} — {record.Result}, {record.Pay:N0} C-bills, {record.Xp} XP", wrap);
            }
            GUILayout.Label("Recent entries");
            foreach (string line in Enumerable.Reverse(company.Ledger).Take(25))
            {
                GUILayout.Label(line, wrap);
            }
        }

        private LanceConfiguration LobbyLance()
        {
            var panel = Traverse.Create(lobby).Field("_lancePreview").GetValue<LancePreviewPanel>();
            return panel?.GetLanceConfiguration();
        }

        private IEnumerable<PilotDef> LobbyPilots()
        {
            return Traverse.Create(lobby).Field("pilotList").GetValue<List<PilotDef>>() ?? new List<PilotDef>();
        }
    }
}
