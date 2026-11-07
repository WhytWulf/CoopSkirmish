using System;
using System.Linq;
using BattleTech;
using BattleTech.Network.Client;
using BattleTech.Network.Server;
using BattleTech.Network.Server.Sessions;
using BattleTech.UI;
using Harmony;

namespace CoopSkirmish.Patches
{
    // Diagnostic only (spec/13 section 3): log when the network session is torn
    // down after a mission, so operations can keep the group together. None of
    // these patches change behaviour.
    internal static class NetworkProbe
    {
        public static void Snapshot(string where, bool withStack = false)
        {
            try
            {
                Log.Info($"[probe] {where}: {Describe()}");
                if (withStack)
                {
                    Log.Info($"[probe] {where} stack:{Environment.NewLine}{Environment.StackTrace}");
                }
            }
            catch (Exception ex)
            {
                Log.Error($"[probe] {where}: {ex.Message}");
            }
        }

        private static string Describe()
        {
            var network = UnityGameInstance.BattleTechGame?.NetworkGameInstance;
            if (network == null)
            {
                return "no NetworkGameInstance";
            }
            var connection = network.ConnectionController;
            var text = $"state={network.State} session={(network.ActiveSession != null ? "yes" : "no")}"
                + $" connected={(connection != null && connection.IsConnected())}"
                + $" combat={(UnityGameInstance.BattleTechGame.Combat != null ? "yes" : "no")}";
            if (network.GameServer is BattleTechServerInstance server)
            {
                text += " " + DescribeServer(server);
            }
            else if (network.GameServer != null)
            {
                text += $" server={network.GameServer.GetType().Name}";
            }
            return text;
        }

        public static string DescribeServer(BattleTechServerInstance server)
        {
            var traverse = Traverse.Create(server);
            var started = traverse.Field("gameStarted").GetValue<bool>();
            var sessions = traverse.Field("_sessionManager").Method("GetSessions").GetValue<NetworkSession[]>();
            var list = sessions == null
                ? "?"
                : string.Join(", ", sessions.Select(s => $"slot{s.PlayerInfo?.PlayerSlot}:{s.ClientGameStatus}"));
            return $"server gameStarted={started} sessions=[{list}]";
        }
    }

    [HarmonyPatch(typeof(AAR_SkirmishResult_Screen), nameof(AAR_SkirmishResult_Screen.OnCompleted))]
    internal static class Probe_AarContinue_Patch
    {
        public static void Prefix() => NetworkProbe.Snapshot("AAR Continue (before)");

        public static void Postfix() => NetworkProbe.Snapshot("AAR Continue (after)");
    }

    [HarmonyPatch(typeof(LevelLoader), nameof(LevelLoader.LoadScene), new[] { typeof(string), typeof(string) })]
    internal static class Probe_LoadScene_Patch
    {
        public static void Prefix(string scene) => NetworkProbe.Snapshot($"LoadScene {scene}");
    }

    [HarmonyPatch(typeof(MainMenu), nameof(MainMenu.Init))]
    internal static class Probe_MainMenuInit_Patch
    {
        public static void Postfix() => NetworkProbe.Snapshot("MainMenu.Init");
    }

    [HarmonyPatch(typeof(MainMenu), nameof(MainMenu.LeaveScreenForMultiplayer))]
    internal static class Probe_MainMenuToMultiplayer_Patch
    {
        public static void Prefix() => NetworkProbe.Snapshot("MainMenu -> multiplayer");
    }

    [HarmonyPatch(typeof(GameBrowser), nameof(GameBrowser.Init))]
    internal static class Probe_GameBrowserInit_Patch
    {
        public static void Prefix() => NetworkProbe.Snapshot("GameBrowser.Init");
    }

    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), nameof(MultiplayerSkirmishLobby.Init))]
    internal static class Probe_LobbyInit_Patch
    {
        public static void Prefix() => NetworkProbe.Snapshot("MultiplayerSkirmishLobby.Init");
    }

    [HarmonyPatch(typeof(NetworkGameInstance), nameof(NetworkGameInstance.Reset))]
    internal static class Probe_NetworkReset_Patch
    {
        public static void Prefix() => NetworkProbe.Snapshot("NetworkGameInstance.Reset", withStack: true);
    }

    [HarmonyPatch(typeof(NetworkGameInstance), "OnCombatGameDestroyed")]
    internal static class Probe_NetworkCombatDestroyed_Patch
    {
        public static void Prefix() => NetworkProbe.Snapshot("NetworkGameInstance.OnCombatGameDestroyed", withStack: true);
    }

    [HarmonyPatch(typeof(NetworkGameInstance), nameof(NetworkGameInstance.StartServer))]
    internal static class Probe_StartServer_Patch
    {
        public static void Prefix() => NetworkProbe.Snapshot("NetworkGameInstance.StartServer");
    }

    [HarmonyPatch(typeof(NetworkGameInstance), "OnNetworkEvent")]
    internal static class Probe_NetworkEvent_Patch
    {
        public static void Prefix(MessageCenterMessage message)
        {
            var type = Traverse.Create(message).Property("EventType").GetValue();
            NetworkProbe.Snapshot($"network event {type}");
        }
    }

    [HarmonyPatch(typeof(ConnectionController), nameof(ConnectionController.Disconnect))]
    internal static class Probe_ConnectionDisconnect_Patch
    {
        public static void Prefix() => NetworkProbe.Snapshot("ConnectionController.Disconnect", withStack: true);
    }

    [HarmonyPatch(typeof(ServerManager), nameof(ServerManager.StopAllServers))]
    internal static class Probe_StopAllServers_Patch
    {
        public static void Prefix() => NetworkProbe.Snapshot("ServerManager.StopAllServers", withStack: true);
    }

    [HarmonyPatch(typeof(BattleTechServerInstance), nameof(BattleTechServerInstance.Shutdown))]
    internal static class Probe_ServerShutdown_Patch
    {
        public static void Prefix(string message) => NetworkProbe.Snapshot($"server Shutdown \"{message}\"", withStack: true);
    }

    [HarmonyPatch(typeof(CombatGameState), nameof(CombatGameState.OnCombatGameDestroyed))]
    internal static class Probe_CombatDestroyed_Patch
    {
        public static void Prefix() => NetworkProbe.Snapshot("CombatGameState.OnCombatGameDestroyed", withStack: true);
    }

    // Host only: every lobby/ready/load command a client sends to the server.
    [HarmonyPatch(typeof(BattleTech.Network.Server.GameCommandMessageHandler), "HandleMessage")]
    internal static class Probe_ServerCommand_Patch
    {
        public static void Postfix(BattleTech.Network.Server.GameCommandMessageHandler __instance, object message)
        {
            try
            {
                var command = Traverse.Create(message).Property("CommandRequest").GetValue()
                    ?? Traverse.Create(message).Field("CommandRequest").GetValue();
                var server = UnityGameInstance.BattleTechGame?.NetworkGameInstance?.GameServer as BattleTechServerInstance;
                Log.Info($"[probe] server got {command}: {(server != null ? NetworkProbe.DescribeServer(server) : "no server")}");
            }
            catch (Exception ex)
            {
                Log.Error($"[probe] server command: {ex.Message}");
            }
        }
    }
}
