using System;
using System.Linq;
using BattleTech;
using BattleTech.Common.Models;
using BattleTech.Network.Client;
using BattleTech.Network.Models;
using BattleTech.Network.Models.Messages;
using BattleTech.Network.Server;
using BattleTech.Network.Server.Sessions;
using Harmony;

namespace CoopSkirmish.Patches
{
    // Connection history for CoopNetwork.log (spec/18 decision 10). Logging only, except the
    // session-removal hook, which also releases turn-sync barriers (SyncBarrier).

    [HarmonyPatch(typeof(NetworkGameInstance), nameof(NetworkGameInstance.StartServer))]
    internal static class NetLog_StartServer_Patch
    {
        public static void Postfix() => NetLog.Event("Hosting: server started on UDP 16052");
    }

    [HarmonyPatch(typeof(BattleTechServerInstance), nameof(BattleTechServerInstance.Shutdown))]
    internal static class NetLog_ServerShutdown_Patch
    {
        public static void Prefix(string message)
        {
            bool combat = UnityGameInstance.BattleTechGame?.Combat != null;
            NetLog.Event($"Hosting: server shut down ({message}){(combat ? " during a match: the match ends for everyone" : "")}");
        }
    }

    [HarmonyPatch(typeof(NetworkServerAuthentication), nameof(NetworkServerAuthentication.HandleApprovalRequest))]
    internal static class NetLog_Approval_Patch
    {
        public static void Postfix(ConnectionHandshake handshake, ConnectionHandshakeResponse __result)
        {
            string who = handshake == null ? "unknown" : $"{handshake.PlayerHandle} ({handshake.PlayerID}), game {handshake.Version}";
            NetLog.Event(__result != null && __result.IsAccepted
                ? $"Hosting: accepted {who} into slot {__result.PlayerSlot}"
                : $"Hosting: refused {who}: {__result?.Error?.Replace(Environment.NewLine, " ")}");
        }
    }

    [HarmonyPatch(typeof(NetworkSessionManager), nameof(NetworkSessionManager.RemoveSession))]
    internal static class NetLog_RemoveSession_Patch
    {
        public static void Prefix(NetworkSession session)
        {
            if (session != null)
            {
                bool combat = UnityGameInstance.BattleTechGame?.Combat != null;
                NetLog.Event($"Hosting: {session.PlayerInfo?.Handle} ({session.PlayerID}, slot {session.PlayerInfo?.PlayerSlot}) left{(combat ? " during a match" : "")}");
            }
        }

        public static void Postfix(NetworkSession session)
        {
            if (session != null)
            {
                SyncBarrier.OnSessionRemoved(session.ClientToken);
            }
        }
    }

    [HarmonyPatch(typeof(ConnectionController), nameof(ConnectionController.Connect))]
    internal static class NetLog_Connect_Patch
    {
        public static void Prefix(ConnectionController __instance, NetworkGameInfo networkGameInfo, string passwordHash)
        {
            if (networkGameInfo == null)
            {
                return;
            }
            try
            {
                NetworkGameInstance_Start_StrategiesPatch.EnableDirect(__instance);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            string local = networkGameInfo.LocalAddresses == null ? "" : string.Join(",", networkGameInfo.LocalAddresses);
            NetLog.Event($"Joining: lobby \"{networkGameInfo.Name}\" host {networkGameInfo.HostPlayerId}, addresses [{local}] remote {networkGameInfo.RemoteAddress} port {networkGameInfo.Port}, password {(string.IsNullOrEmpty(passwordHash) ? "no" : "yes")}, ways {Ways(__instance, networkGameInfo)}");
        }

        // Each connection strategy and whether it can reach this game; the game fails with an
        // index error when none can.
        private static string Ways(ConnectionController controller, NetworkGameInfo info)
        {
            try
            {
                var strategies = Traverse.Create(controller).Field("_activeConnectionStrategies").GetValue<System.Collections.Generic.List<IConnectionStrategy>>();
                if (strategies == null)
                {
                    return "unknown";
                }
                var parts = new System.Collections.Generic.List<string>();
                foreach (var strategy in strategies)
                {
                    bool viable;
                    try
                    {
                        viable = strategy.IsViable(info);
                    }
                    catch (Exception)
                    {
                        viable = false;
                    }
                    parts.Add($"{strategy.Name} {(viable ? "yes" : "no")}");
                }
                return parts.Count == 0 ? "none active" : string.Join(", ", parts.ToArray());
            }
            catch (Exception ex)
            {
                return "unknown (" + ex.Message + ")";
            }
        }
    }

    [HarmonyPatch(typeof(ConnectionController), "OnNetworkEvent")]
    internal static class NetLog_ClientEvent_Patch
    {
        public static void Prefix(MessageCenterMessage messageCenterMessage)
        {
            try
            {
                var t = Traverse.Create(messageCenterMessage);
                string type = t.Property("EventType").GetValue()?.ToString() ?? t.Field("EventType").GetValue()?.ToString();
                string text = t.Property("Message").GetValue()?.ToString() ?? t.Field("Message").GetValue()?.ToString();
                NetLog.Event($"Connection: {type}{(string.IsNullOrEmpty(text) ? "" : ": " + text)}");
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    [HarmonyPatch(typeof(BattleTech.Network.Client.DisconnectMessageHandler), nameof(BattleTech.Network.Client.DisconnectMessageHandler.HandleMessage))]
    internal static class NetLog_ClientLeave_Patch
    {
        public static void Prefix(NetworkMessage message)
        {
            if (message is LeaveGameNetworkMessage leave)
            {
                bool combat = UnityGameInstance.BattleTechGame?.Combat != null;
                NetLog.Event($"Session: {leave.PlayerHandle} ({leave.PlayerID}, slot {leave.PlayerSlot}) left: {leave.Reason}{(combat ? " (during a match)" : "")}");
            }
        }
    }
}
