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
        internal static readonly string[] DifficultyNames = { "Green", "Regular", "Veteran", "Elite" };
        internal static readonly string[] OppositionNames = { "Inner Sphere", "Mixed", "Clan" };
        internal static readonly string[] BudgetNames = { "Lobby", "15M", "20M", "25M", "Unlimited" };
        internal static readonly int[] BudgetValues = { 0, 15000000, 20000000, 25000000, 999999999 };

        private MultiplayerSkirmishLobby lobby;

        private string dlcText = "";
        private float dlcCheckedAt = -10f;

        // DLC every player owns; the AI fields only these (spec/20 step 4). Rechecked every 2 s.
        private string DlcText()
        {
            if (Time.realtimeSinceStartup - dlcCheckedAt > 2f)
            {
                dlcCheckedAt = Time.realtimeSinceStartup;
                try
                {
                    dlcText = DlcShare.Describe(DlcShare.Compute(UnityGameInstance.BattleTechGame?.DataManager)) + " (owned by every player)";
                }
                catch (System.Exception ex)
                {
                    Log.Error(ex);
                    dlcText = "unknown";
                }
            }
            return dlcText;
        }
        private const float ReferenceHeight = 1080f;
        private const float BodyWidth = 540f; // minimum; the body grows to fit its grids
        private Rect window = new Rect(Screen.width * ReferenceHeight / Screen.height - 590f, 120, 300, 0);
        private Vector2 scroll;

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

        private Rect guestWindow = new Rect(Screen.width - 330, 120, 310, 0);

        private bool IsGuestInLobby
        {
            get
            {
                if (lobby == null || lobby.LobbyState == MultiplayerSkirmishLobby.SkirmishLobbyState.LobbyNotLive)
                {
                    return false;
                }
                var state = Traverse.Create(lobby).Field("_state").GetValue<MultiplayerLobbyState>();
                return state != null && !state.IsHost();
            }
        }

        // "Show all eras" for the lobby 'Mech list: each player's own choice.
        private void DrawShowAll()
        {
            bool showAll = GUILayout.Toggle(EraSync.ShowAll, " Show all eras in my 'Mech list");
            if (showAll != EraSync.ShowAll)
            {
                EraSync.ShowAll = showAll;
                LobbyEra.Refresh(lobby);
            }
        }

        private void DrawGuestWindow(int id)
        {
            var era = EraSync.HostEra;
            GUILayout.Label("Era: " + ForceVariety.EraNames[(int)era] + (era == Era.Any ? "" : $" ({ForceVariety.EraYears[(int)era]})"));
            if (era != Era.Any)
            {
                GUILayout.Label("The lobby 'Mech list and your company store follow the host's era. 'Mechs you own are kept.", UiSkin.Muted);
                DrawShowAll();
            }
            GUI.DragWindow();
        }

        private void OnGUI()
        {
            // The native panel (spec/22 step B) replaces this window when it could be built.
            var native = GetComponent<LobbyPanel>();
            if (native != null && native.Built)
            {
                return;
            }
            if (!CanEdit)
            {
                if (IsGuestInLobby)
                {
                    UiSkin.Use();
                    guestWindow = GUILayout.Window(GetInstanceID() + 1, guestWindow, DrawGuestWindow, "Co-op era");
                    UiGuard.Cover(GetInstanceID() + 1, guestWindow);
                }
                return;
            }
            UiSkin.Use();
            // Laid out at 1080p and scaled to the screen, like the other mod windows.
            float scale = Screen.height / ReferenceHeight;
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            // A window takes its width from its rect, so set it: a scroll view reports no minimum.
            window.width = UiSkin.WindowWidth(UiSkin.BodyWidth(GetInstanceID(), BodyWidth));
            window.height = 10f; // shrink back when sections close
            window = UiSkin.OnScreen(GUILayout.Window(GetInstanceID(), window, DrawWindow, "Co-op vs AI", GUILayout.Width(window.width)), Screen.width / scale, ReferenceHeight);
            UiGuard.Cover(GetInstanceID(), window, scale);
            GUI.matrix = previous;
        }

        private void DrawWindow(int id)
        {
            var session = UnityGameInstance.BattleTechGame.NetworkGameInstance?.ActiveSession;
            int humans = session == null ? 1 : session.RemotePlayers.Count + 1;
            scroll = UiSkin.BeginBody(id, scroll, window, ReferenceHeight, BodyWidth);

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
            GUILayout.Label("Enemy faction");
            var faction = (EnemyFaction)GUILayout.SelectionGrid((int)CoopSettings.EnemyFaction, Factions.Names, 3);
            if (!ClanPack.Installed && Factions.Info(faction).Clan)
            {
                faction = EnemyFaction.Random;
            }
            if (ClanPack.Installed && (faction == EnemyFaction.Random || faction == EnemyFaction.StockLances))
            {
                GUILayout.Label("Opposition");
                opposition = (Opposition)GUILayout.Toolbar((int)opposition, OppositionNames);
            }
            var lanceRole = CoopSettings.Role;
            if (faction != EnemyFaction.StockLances)
            {
                GUILayout.Label("Lance role");
                lanceRole = (LanceRole)GUILayout.Toolbar((int)lanceRole, Factions.RoleNames);
                GUILayout.Label("Generated from every 'Mech the faction fields in the era. A heavy role on a low budget fields the cheapest lance that fits the role.", UiSkin.Muted);
            }
            GUILayout.Label("Era");
            var era = (Era)GUILayout.SelectionGrid((int)CoopSettings.Era, ForceVariety.EraNames, 3);
            GUILayout.Label("Enemy DLC: " + DlcText(), UiSkin.Muted);
            DrawShowAll();
            if (era != Era.Any)
            {
                GUILayout.Label($"{ForceVariety.EraYears[(int)era]}: the AI, the lobby 'Mech list and the company store only have 'Mechs and gear in service by then. "
                                + "Owned 'Mechs are kept. Clan opposition still appears if chosen.", UiSkin.Muted);
            }
            GUILayout.Label("Weather");
            var weather = (WeatherKind)GUILayout.SelectionGrid((int)CoopSettings.Weather, MatchConditions.WeatherNames, 4);
            GUI.enabled = enabled && weather != WeatherKind.Clear;
            bool severe = GUILayout.Toggle(CoopSettings.Severe, " Severe (white-outs, scorching heat)");
            GUI.enabled = enabled;
            GUILayout.Label(weather == WeatherKind.Random ? "Random rolls weather that suits the map: clear 40% of the time."
                : weather == WeatherKind.Clear ? "No weather effects."
                : WeatherEffects.Describe(MatchConditions.Preview(weather, severe)), UiSkin.Muted);
            GUILayout.Label("Battle area");
            var size = (MapSize)GUILayout.Toolbar((int)CoopSettings.Size, new[] { "Normal", "Large (x1.5)", "Huge (x2)" });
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

            bool eraChanged = era != CoopSettings.Era;
            if (enabled != CoopSettings.Enabled || lances != CoopSettings.AiLanceCount
                || difficulty != CoopSettings.Difficulty || budget != CoopSettings.BudgetCBills
                || mission != CoopSettings.Mission || refits != CoopSettings.AiRefits
                || opposition != CoopSettings.Opposition || weather != CoopSettings.Weather
                || severe != CoopSettings.Severe || size != CoopSettings.Size || era != CoopSettings.Era
                || faction != CoopSettings.EnemyFaction || lanceRole != CoopSettings.Role)
            {
                CoopSettings.EnemyFaction = faction;
                CoopSettings.Role = lanceRole;
                CoopSettings.Era = era;
                CoopSettings.Weather = weather;
                CoopSettings.Severe = severe;
                CoopSettings.Size = size;
                CoopSettings.Enabled = enabled;
                CoopSettings.AiLanceCount = lances;
                CoopSettings.Difficulty = difficulty;
                CoopSettings.BudgetCBills = budget;
                CoopSettings.Mission = mission;
                CoopSettings.AiRefits = refits;
                CoopSettings.Opposition = opposition;
                if (eraChanged)
                {
                    LobbyEra.Refresh(lobby); // sends the era to guests and refilters the lobby list
                }
                lobby.RefreshLobbyStatusMessage();
                CoopNotice.SendIfGuestsPresent();
            }
            DrawInvite();
            UiSkin.EndBody(id, window, ReferenceHeight, BodyWidth);
            GUI.DragWindow();
        }

        // Where guests connect (spec/18 decisions 2-4).
        private void DrawInvite()
        {
            if (HostAddress.Router == HostAddress.PortState.Unknown)
            {
                return;
            }
            GUILayout.Label("Invite players", UiSkin.Section);
            if (HostAddress.PublicIp == null)
            {
                GUILayout.Label(HostAddress.Busy ? "Finding your internet address..." : UiSkin.Color(UiSkin.BadHex, "Could not find your internet address. See CoopNetwork.log."), UiSkin.Muted);
            }
            else
            {
                InviteRow("Address", HostAddress.PublicAddress);
                InviteRow("Join code", HostAddress.Code);
            }
            if (!string.IsNullOrEmpty(HostAddress.LanIp))
            {
                InviteRow("Same network", $"{HostAddress.LanIp}:{HostAddress.Port}");
            }
            string port;
            switch (HostAddress.Router)
            {
                case HostAddress.PortState.Opened:
                    port = UiSkin.Color(UiSkin.GoodHex, $"Your router opened UDP {HostAddress.Port} automatically.");
                    break;
                case HostAddress.PortState.Checking:
                    port = "Asking your router to open the game port...";
                    break;
                case HostAddress.PortState.RouterRefused:
                case HostAddress.PortState.NoRouterSupport:
                    port = UiSkin.Color(UiSkin.BadHex, $"Your router didn't open the port automatically. Forward UDP {HostAddress.Port} to this PC (see the README), or let your friend host." + (SteamBridge.Available ? " Steam friends can still join through Steam." : ""));
                    break;
                default:
                    port = "";
                    break;
            }
            GUILayout.Label(port, UiSkin.Muted);
            GUILayout.Label("Guests use \"Join a game\" on the multiplayer screen. Set a lobby password when creating the lobby to keep strangers out.", UiSkin.Muted);
            DrawSteam();
        }

        private bool showFriends;
        private System.Collections.Generic.List<SteamBridge.Friend> friends;
        private float friendsReadAt;
        private string inviteMessage;
        private string friendCountsLogged;

        // Steam Join Game and invites (spec/18 decision 6); Steam builds only.
        private void DrawSteam()
        {
            if (!SteamBridge.Available)
            {
                return;
            }
            SteamInvites.FriendsMayJoin = GUILayout.Toggle(SteamInvites.FriendsMayJoin,
                " Let Steam friends join through Steam (no port forwarding needed)");
            string connect = SteamInvites.HostConnect;
            if (!SteamInvites.FriendsMayJoin || connect == null)
            {
                return;
            }
            if (GUILayout.Button(showFriends ? "Hide Steam friends" : "Invite Steam friends..."))
            {
                showFriends = !showFriends;
                friends = null;
                inviteMessage = null;
            }
            if (!showFriends)
            {
                return;
            }
            if (friends == null || Time.unscaledTime - friendsReadAt > 15f)
            {
                friends = SteamBridge.OnlineFriends();
                friendsReadAt = Time.unscaledTime;
                if (SteamBridge.FriendCounts != friendCountsLogged)
                {
                    friendCountsLogged = SteamBridge.FriendCounts;
                    NetLog.Event("Steam: " + friendCountsLogged);
                }
            }
            if (friends.Count == 0)
            {
                GUILayout.Label("No Steam friends online.", UiSkin.Muted);
            }
            else
            {
                GUILayout.Label(SteamBridge.FriendCounts + ". Friends in BattleTech are listed first. You can also invite from the Steam overlay (Shift+Tab): right-click a friend, Invite to Game.", UiSkin.Muted);
            }
            foreach (var friend in friends)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(friend.InGame ? friend.Name + UiSkin.Color(UiSkin.GoodHex, "  in BattleTech") : friend.Name);
                if (GUILayout.Button("Invite", GUILayout.Width(80)))
                {
                    bool sent = SteamBridge.Invite(friend.Id, connect);
                    inviteMessage = sent ? $"Invite sent to {friend.Name}." : $"Steam did not send the invite to {friend.Name}.";
                    NetLog.Event($"Steam: invite to {friend.Name} {(sent ? "sent" : "failed")}");
                }
                GUILayout.EndHorizontal();
            }
            if (inviteMessage != null)
            {
                GUILayout.Label(UiSkin.Color(UiSkin.AccentHex, inviteMessage), UiSkin.Muted);
            }
        }

        private static void InviteRow(string label, string value)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(110));
            GUILayout.Label(UiSkin.Color(UiSkin.AccentHex, value));
            if (GUILayout.Button("Copy", GUILayout.Width(64)))
            {
                GUIUtility.systemCopyBuffer = value;
            }
            GUILayout.EndHorizontal();
        }

        public static string Describe()
        {
            if (!CoopSettings.Enabled)
            {
                return "CO-OP vs AI: off (versus match)";
            }
            string difficultyName = DifficultyNames[(int)CoopSettings.Difficulty];
            string weatherName = CoopSettings.Weather == WeatherKind.Random ? "random weather"
                : CoopSettings.Weather == WeatherKind.Clear ? "clear weather"
                : MatchConditions.Preview(CoopSettings.Weather, CoopSettings.Severe).Name.ToLowerInvariant();
            string conditions = $", {weatherName}, {MatchConditions.SizeNames[(int)CoopSettings.Size].ToLowerInvariant()} battle area"
                                + (CoopSettings.Era == Era.Any ? "" : $", {ForceVariety.EraNames[(int)CoopSettings.Era]} era");
            if (CoopSettings.Campaign)
            {
                var chosen = Campaign.Chosen;
                return chosen == null
                    ? $"CO-OP vs AI: campaign, no contract chosen yet (open the STAR MAP), {difficultyName}{conditions}"
                    : $"CO-OP vs AI: campaign contract {Campaign.Title(chosen)}, difficulty {chosen.Difficulty}{conditions}. Set your own terms on the STAR MAP.";
            }
            if (CoopSettings.Mission != MissionType.Skirmish)
            {
                return $"CO-OP vs AI: {CampaignMissions.Labels[(int)CoopSettings.Mission]} mission on a random campaign map, {difficultyName}{conditions}";
            }
            int index = System.Array.IndexOf(BudgetValues, CoopSettings.BudgetCBills);
            string budget = index >= 0 ? BudgetNames[index] : CoopSettings.BudgetCBills.ToString();
            string refitNote = CoopSettings.AiRefits ? ", AI field refits" : "";
            string clanNote = CoopSettings.EnemyFaction != EnemyFaction.Random && CoopSettings.EnemyFaction != EnemyFaction.StockLances
                ? $", {Factions.Info(CoopSettings.EnemyFaction).Name}"
                : !ClanPack.Installed ? "" : CoopSettings.Opposition == Opposition.Clan ? ", Clan opposition"
                : CoopSettings.Opposition == Opposition.Mixed ? ", Inner Sphere and Clan opposition" : "";
            if (CoopSettings.EnemyFaction != EnemyFaction.StockLances && CoopSettings.Role != LanceRole.Random)
            {
                clanNote += $", {Factions.RoleNames[(int)CoopSettings.Role].ToLowerInvariant()} lances";
            }
            return $"CO-OP vs AI: {CoopSettings.AiLanceCount} AI lance(s), {difficultyName}, budget {budget}{refitNote}{clanNote}{conditions}";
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
