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

    // The lobby waits for the guest to be ready before showing the countdown; a
    // solo co-op host has no guest (spec/06 section 2).
    [HarmonyPatch(typeof(NetworkGameSession), nameof(NetworkGameSession.IsGuestReady))]
    internal static class NetworkGameSession_IsGuestReady_Patch
    {
        public static void Postfix(ref bool __result)
        {
            if (!__result && SoloCoop.Active)
            {
                __result = true;
            }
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
