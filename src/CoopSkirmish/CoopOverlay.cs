using System.Linq;
using BattleTech;
using BattleTech.UI;
using Harmony;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// IMGUI panel on the multiplayer skirmish lobby where the host sets up co-op.
    /// Attached to the lobby screen by LobbyPatches.
    /// </summary>
    internal class CoopOverlay : MonoBehaviour
    {
        private static readonly string[] DifficultyNames = { "Green", "Regular", "Veteran", "Elite" };
        private static readonly string[] OppositionNames = { "Inner Sphere", "Mixed", "Clan" };
        private static readonly string[] BudgetNames = { "Lobby", "15M", "20M", "25M", "Unlimited" };
        private static readonly int[] BudgetValues = { 0, 15000000, 20000000, 25000000, 999999999 };

        private MultiplayerSkirmishLobby lobby;
        private Rect window = new Rect(Screen.width - 330, 120, 310, 0);

        public void Bind(MultiplayerSkirmishLobby lobby) => this.lobby = lobby;

        private bool CanEdit
        {
            get
            {
                if (lobby == null)
                {
                    return false;
                }
                if (lobby.LobbyState == MultiplayerSkirmishLobby.SkirmishLobbyState.LobbyNotLive)
                {
                    return true;
                }
                var state = Traverse.Create(lobby).Field("_state").GetValue<MultiplayerLobbyState>();
                return state != null && state.IsHost();
            }
        }

        private void OnGUI()
        {
            if (!CanEdit)
            {
                return;
            }
            UiSkin.Use();
            window = GUILayout.Window(GetInstanceID(), window, DrawWindow, "Co-op vs AI");
            UiGuard.Cover(GetInstanceID(), window);
        }

        private void DrawWindow(int id)
        {
            var session = UnityGameInstance.BattleTechGame.NetworkGameInstance?.ActiveSession;
            int humans = session == null ? 1 : session.RemotePlayers.Count + 1;

            // Versus is two-player only, so co-op stays on while 3-4 players are here.
            GUI.enabled = !(CoopSettings.Enabled && humans > CoopSlots.MaxVersusPlayers);
            bool enabled = GUILayout.Toggle(CoopSettings.Enabled, $" Allied humans vs AI (up to {CoopSlots.MaxCoopPlayers} players)");
            GUI.enabled = true;
            int lances = CoopSettings.AiLanceCount;
            var difficulty = CoopSettings.Difficulty;
            int budget = CoopSettings.BudgetCBills;
            var mission = CoopSettings.Mission;

            GUI.enabled = enabled;
            GUILayout.Label("Mission");
            mission = (MissionType)GUILayout.SelectionGrid((int)mission, CampaignMissions.Labels, 3);
            if (mission != MissionType.Skirmish)
            {
                GUILayout.Label("Random base-game map and contract; the lobby map is ignored.");
            }
            GUI.enabled = enabled && mission == MissionType.Skirmish;
            GUILayout.Label("AI lances");
            lances = GUILayout.Toolbar(lances - 1, new[] { "1", "2" }) + 1;
            GUI.enabled = enabled;
            GUILayout.Label("Difficulty");
            difficulty = (Difficulty)GUILayout.Toolbar((int)difficulty, DifficultyNames);
            GUILayout.Label("AI lance budget");
            GUI.enabled = enabled && mission == MissionType.Skirmish;
            budget = BudgetValues[GUILayout.Toolbar(System.Array.IndexOf(BudgetValues, budget), BudgetNames)];
            GUI.enabled = enabled;
            bool refits = GUILayout.Toggle(CoopSettings.AiRefits, " AI field refits (new weapons on some AI mechs)");
            var opposition = CoopSettings.Opposition;
            if (ClanPack.Installed)
            {
                GUILayout.Label("Opposition");
                opposition = (Opposition)GUILayout.Toolbar((int)opposition, OppositionNames);
            }
            GUI.enabled = true;

            if (session != null)
            {
                GUILayout.Label("Players");
                foreach (var player in session.AllPlayers.OrderBy(p => p.PlayerSlot))
                {
                    string role = player.IsHost ? "host" : player.IsReady ? "ready" : "not ready";
                    GUILayout.Label($"  {player.PlayerSlot}. {player.Handle} ({role})");
                }
            }

            if (enabled != CoopSettings.Enabled || lances != CoopSettings.AiLanceCount
                || difficulty != CoopSettings.Difficulty || budget != CoopSettings.BudgetCBills
                || mission != CoopSettings.Mission || refits != CoopSettings.AiRefits
                || opposition != CoopSettings.Opposition)
            {
                CoopSettings.Enabled = enabled;
                CoopSettings.AiLanceCount = lances;
                CoopSettings.Difficulty = difficulty;
                CoopSettings.BudgetCBills = budget;
                CoopSettings.Mission = mission;
                CoopSettings.AiRefits = refits;
                CoopSettings.Opposition = opposition;
                lobby.RefreshLobbyStatusMessage();
                CoopNotice.SendIfGuestsPresent();
            }
            GUI.DragWindow();
        }

        public static string Describe()
        {
            if (!CoopSettings.Enabled)
            {
                return "CO-OP vs AI: off (versus match)";
            }
            string difficultyName = DifficultyNames[(int)CoopSettings.Difficulty];
            if (CoopSettings.Mission != MissionType.Skirmish)
            {
                return $"CO-OP vs AI: {CampaignMissions.Labels[(int)CoopSettings.Mission]} mission on a random campaign map, {difficultyName}";
            }
            int index = System.Array.IndexOf(BudgetValues, CoopSettings.BudgetCBills);
            string budget = index >= 0 ? BudgetNames[index] : CoopSettings.BudgetCBills.ToString();
            string refitNote = CoopSettings.AiRefits ? ", AI field refits" : "";
            string clanNote = !ClanPack.Installed ? "" : CoopSettings.Opposition == Opposition.Clan ? ", Clan opposition"
                : CoopSettings.Opposition == Opposition.Mixed ? ", Inner Sphere and Clan opposition" : "";
            return $"CO-OP vs AI: {CoopSettings.AiLanceCount} AI lance(s), {difficultyName}, budget {budget}{refitNote}{clanNote}";
        }
    }

    /// <summary>Tells guests about the host's co-op settings through lobby chat.</summary>
    internal static class CoopNotice
    {
        public static void SendIfGuestsPresent()
        {
            var game = UnityGameInstance.BattleTechGame;
            var session = game.NetworkGameInstance?.ActiveSession;
            if (session == null || !session.IsHost || session.RemotePlayers.Count == 0)
            {
                return;
            }
            game.MessageCenter.PublishMessage(new ChatMessage(game.ProfileManager.ActiveSession.Callsign, CoopOverlay.Describe()));
        }
    }
}
