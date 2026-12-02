using System.Linq;
using BattleTech;
using BattleTech.Network.Models;
using BattleTech.UI;
using Harmony;
using UnityEngine;

namespace CoopSkirmish.Patches
{
    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), nameof(MultiplayerSkirmishLobby.Init))]
    internal static class MultiplayerSkirmishLobby_Init_Patch
    {
        public static void Postfix(MultiplayerSkirmishLobby __instance)
        {
            var overlay = __instance.gameObject.GetComponent<CoopOverlay>() ?? __instance.gameObject.AddComponent<CoopOverlay>();
            overlay.Bind(__instance);
            var panel = __instance.gameObject.GetComponent<LobbyPanel>() ?? __instance.gameObject.AddComponent<LobbyPanel>();
            panel.Bind(__instance);
        }
    }

    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), nameof(MultiplayerSkirmishLobby.OnPooled))]
    internal static class MultiplayerSkirmishLobby_OnPooled_Patch
    {
        public static void Postfix(MultiplayerSkirmishLobby __instance)
        {
            var overlay = __instance.gameObject.GetComponent<CoopOverlay>();
            if (overlay != null)
            {
                Object.Destroy(overlay);
            }
        }
    }

    internal static class SoloCoop
    {
        /// <summary>The host is alone in a co-op lobby, so the AI stands in for the opponent.</summary>
        public static bool Active
        {
            get
            {
                if (!CoopSettings.Enabled)
                {
                    return false;
                }
                var session = UnityGameInstance.BattleTechGame.NetworkGameInstance?.ActiveSession;
                return session != null && session.IsHost && session.RemotePlayers.Count == 0;
            }
        }
    }

    // The lobby's "guest is ready" check reads only the first guest. Make it mean
    // "every guest is ready" (identical with one guest), and true for a solo co-op
    // host who has no guest (spec/06 section 2, spec/07 section 4.3).
    [HarmonyPatch(typeof(NetworkGameSession), nameof(NetworkGameSession.IsGuestReady))]
    internal static class NetworkGameSession_IsGuestReady_Patch
    {
        public static void Postfix(NetworkGameSession __instance, int? index, ref bool __result)
        {
            if (index.HasValue && index.Value != 0)
            {
                return;
            }
            var guests = __instance.AllPlayers.Where(p => !p.IsHost).ToArray();
            __result = guests.Length > 0 ? guests.All(p => p.IsReady) : SoloCoop.Active;
        }
    }

    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), nameof(MultiplayerSkirmishLobby.RefreshLobbyStatusMessage))]
    internal static class MultiplayerSkirmishLobby_RefreshLobbyStatusMessage_Patch
    {
        // Vanilla returns early with "WAITING FOR OPPONENT"; let it fall through to
        // the ready and countdown messages by reporting a present opponent.
        public static void Prefix(MultiplayerSkirmishLobby __instance, out bool __state)
        {
            __state = false;
            if (SoloCoop.Active && __instance.LobbyState == MultiplayerSkirmishLobby.SkirmishLobbyState.WaitingForOpponent)
            {
                Traverse.Create(__instance).Field("_lobbyState").SetValue(MultiplayerSkirmishLobby.SkirmishLobbyState.HaveOpponent);
                __state = true;
            }
        }

        public static void Postfix(MultiplayerSkirmishLobby __instance, bool __state)
        {
            if (__state)
            {
                Traverse.Create(__instance).Field("_lobbyState").SetValue(MultiplayerSkirmishLobby.SkirmishLobbyState.WaitingForOpponent);
            }
        }
    }

    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), "OnPlayerJoined")]
    internal static class MultiplayerSkirmishLobby_OnPlayerJoined_Patch
    {
        public static void Postfix() => CoopNotice.SendIfGuestsPresent();
    }
}
