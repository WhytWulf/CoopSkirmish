using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.UI;
using Harmony;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>Lobby window for picking this player's support vehicle and its crew (spec/16).</summary>
    internal sealed class VehicleWindow : MonoBehaviour
    {
        private const float ReferenceHeight = 1080f;
        private const int WindowId = 0x0C0B0E;

        private MultiplayerSkirmishLobby lobby;
        private Rect window = new Rect(700, 120, 380, 10);
        private bool shown;
        private GUIStyle wrap;
        private Vector2 scroll;

        public void Bind(MultiplayerSkirmishLobby lobbyScreen)
        {
            lobby = lobbyScreen;
            SupportVehicles.Warm();
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F7))
            {
                shown = !shown;
            }
        }

        private void OnGUI()
        {
            if (lobby == null)
            {
                return;
            }
            UiSkin.Use();
            if (wrap == null)
            {
                wrap = new GUIStyle(GUI.skin.label) { wordWrap = true, richText = true };
            }
            float scale = Screen.height / ReferenceHeight;
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            if (shown)
            {
                window.height = 10f;
                window = GUILayout.Window(WindowId, window, Draw, "Support vehicle / Clan Star (F7)");
                UiGuard.Cover(WindowId, window, scale);
            }
            else
            {
                // Always on screen, so players can find the option without knowing the hotkey.
                string text = SupportVehicles.Chosen != null ? $"Support vehicle: {SupportVehicles.Chosen.Name} (F7)"
                    : FifthMech.Choice != null ? "Clan Star: fifth 'Mech chosen (F7)"
                    : "Support vehicle or Clan Star (F7)";
                var button = new Rect(window.x, window.y, 300, 34);
                UiGuard.Cover(WindowId, button, scale);
                if (GUI.Button(button, text))
                {
                    shown = true;
                }
            }
            GUI.matrix = previous;
        }

        private void Draw(int id)
        {
            GUILayout.Label("Bring a vehicle into your own lance. It takes one of your four lance slots, so field three mechs or fewer.", wrap);
            int units = LobbyUnits();
            if (SupportVehicles.Chosen != null && units >= SupportVehicles.MaxLanceUnits)
            {
                GUILayout.Label(UiSkin.Color(UiSkin.BadHex,
                    "Your lance is full: empty a slot or the vehicle stays home. If the lobby requires a full lance, ask the host to turn that off."), wrap);
            }
            if (!SupportVehicles.Ready)
            {
                GUILayout.Label("Loading vehicles...", UiSkin.Muted);
            }

            scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(300));
            if (Pick(SupportVehicles.Choice == null, "None", ""))
            {
                SupportVehicles.Choice = null;
            }
            foreach (var entry in SupportVehicles.Catalog)
            {
                bool loaded = SupportVehicles.Def(entry.Id) != null;
                GUI.enabled = loaded;
                if (Pick(SupportVehicles.Choice == entry.Id, entry.Name, $"{entry.Weight}: {entry.Arms}"))
                {
                    SupportVehicles.Choice = entry.Id;
                }
                GUI.enabled = true;
            }
            GUILayout.EndScrollView();

            if (SupportVehicles.Chosen != null)
            {
                var pilots = Pilots().ToList();
                var taken = new HashSet<string>(LobbyPilotIds());
                var crew = SupportVehicles.Crew(pilots, taken);
                GUILayout.BeginHorizontal();
                GUILayout.Label("Crew", GUILayout.Width(50));
                GUILayout.Label(crew == null ? UiSkin.Color(UiSkin.BadHex, "no free pilot") : Name(crew), wrap);
                if (GUILayout.Button("Next", GUILayout.Width(60)) && pilots.Count > 0)
                {
                    var free = pilots.Where(p => !taken.Contains(p.Description.Id)).ToList();
                    int at = crew == null ? -1 : free.IndexOf(crew);
                    if (free.Count > 0)
                    {
                        SupportVehicles.CrewId = free[(at + 1) % free.Count].Description.Id;
                    }
                }
                GUILayout.EndHorizontal();
            }
            DrawFifthMech();
            if (GUILayout.Button("Close"))
            {
                shown = false;
            }
            GUI.DragWindow();
        }

        private Vector2 starScroll;

        // A Clan Star is five 'Mechs; the lobby lance panel holds four, so the fifth is picked here.
        private void DrawFifthMech()
        {
            GUILayout.Space(8);
            GUILayout.Label(UiSkin.Color(UiSkin.AccentHex, "Clan Star: fifth 'Mech"), wrap);
            var options = FifthMech.Options(StockMechs());
            if (options.Count == 0)
            {
                GUILayout.Label(FifthMech.UsingCompany ? "Your company has no spare ready Clan 'Mech." : "No Clan 'Mechs installed (needs the Clan pack).", UiSkin.Muted);
                return;
            }
            bool star = LobbyLanceUnits().Length == ClanStars.LanceSize && ClanStars.IsStar(LobbyLanceUnits());
            if (FifthMech.UsingCompany)
            {
                var company = CompanySession.Active;
                var deploy = CompanySession.DeployableLance(company);
                star = deploy.Count == ClanStars.LanceSize && deploy.All(slot => ClanStars.IsClanMech(CompanyDefs.Mech(company.Mech(slot.MechUid))));
            }
            GUILayout.Label(star ? "Your lance is four Clan 'Mechs, so it can field a fifth as a Star."
                : "Joins only when your lance is four Clan 'Mechs. Inner Sphere lances and lances with a vehicle stay at four.", wrap);
            starScroll = GUILayout.BeginScrollView(starScroll, GUILayout.Height(180));
            if (Pick(FifthMech.Choice == null, "None", ""))
            {
                FifthMech.Choice = null;
            }
            foreach (var option in options)
            {
                string tons = option.Def.Chassis != null ? $"{option.Def.Chassis.Tonnage:0}t" : "";
                if (Pick(FifthMech.Choice == option.Key, option.Name, tons))
                {
                    FifthMech.Choice = option.Key;
                }
            }
            GUILayout.EndScrollView();
        }

        private List<MechDef> StockMechs() =>
            Traverse.Create(lobby).Field("stockMechs").GetValue<List<MechDef>>() ?? new List<MechDef>();

        private bool Pick(bool selected, string name, string detail)
        {
            string text = selected ? UiSkin.Color(UiSkin.AccentHex, "> " + name) : name;
            if (!string.IsNullOrEmpty(detail))
            {
                text += "  " + UiSkin.Color(UiSkin.MutedHex, detail);
            }
            return GUILayout.Button(text, GUI.skin.label) && !selected;
        }

        private static string Name(PilotDef pilot)
        {
            var d = pilot.Description;
            string name = string.IsNullOrEmpty(d.Callsign) ? d.DisplayName : d.Callsign;
            return $"{name}  {UiSkin.Color(UiSkin.MutedHex, $"G{pilot.BaseGunnery} P{pilot.BasePiloting} Gu{pilot.BaseGuts} T{pilot.BaseTactics}")}";
        }

        private SpawnableUnit[] LobbyLanceUnits()
        {
            var panel = Traverse.Create(lobby).Field("_lancePreview").GetValue<LancePreviewPanel>();
            return panel?.GetLanceConfiguration()?.GetLanceUnits() ?? new SpawnableUnit[0];
        }

        private int LobbyUnits()
        {
            var company = CompanySession.Active;
            if (company != null && CompanySession.Deploy)
            {
                return CompanySession.DeployableLance(company).Count;
            }
            return LobbyLanceUnits().Length;
        }

        private IEnumerable<string> LobbyPilotIds() => LobbyLanceUnits().Select(u => u.PilotId);

        private IEnumerable<PilotDef> Pilots() =>
            Traverse.Create(lobby).Field("pilotList").GetValue<List<PilotDef>>() ?? new List<PilotDef>();
    }
}
