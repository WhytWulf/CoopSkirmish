using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using BattleTech;
using BattleTech.Network.Client;
using BattleTech.Network.Models;
using BattleTech.UI;
using Harmony;

namespace CoopSkirmish.Patches
{
    // Lobby support for players 3 and 4 (spec/07 sections 2-4). Guests learn their
    // slot from the server's handshake reply, so these mappings only need the slot.
    [HarmonyPatch(typeof(NetworkGameSession), nameof(NetworkGameSession.TeamGUID), MethodType.Getter)]
    internal static class NetworkGameSession_TeamGUID_Patch
    {
        public static void Postfix(NetworkGameSession __instance, ref string __result)
        {
            if (__instance.PlayerSlot >= 3)
            {
                __result = CoopSlots.TeamForSlot(__instance.PlayerSlot);
            }
        }
    }

    // Without this, players 3 and 4 overwrite player 2's heraldry on every machine.
    [HarmonyPatch(typeof(HeraldryDef), nameof(HeraldryDef.HeraldryDefIdForPlayerSlot))]
    internal static class HeraldryDef_HeraldryDefIdForPlayerSlot_Patch
    {
        public static void Postfix(int playerSlot, ref string __result)
        {
            if (playerSlot >= 3)
            {
                __result = CoopSlots.HeraldryForSlot(playerSlot);
            }
        }
    }

    // A joining player registers its own heraldry before it knows its slot;
    // re-register it once the handshake reply assigns slot 3 or 4.
    [HarmonyPatch(typeof(AbstractSocketConnectionStrategy), nameof(AbstractSocketConnectionStrategy.OnRemoteHail))]
    internal static class AbstractSocketConnectionStrategy_OnRemoteHail_Patch
    {
        public static void Postfix()
        {
            var game = UnityGameInstance.BattleTechGame;
            int slot = game.NetworkGameInstance?.ActiveSession?.PlayerSlot ?? 0;
            var heraldry = game.ProfileManager.ActiveSession?.MultiplayerHeraldry;
            if (slot >= 3 && heraldry != null)
            {
                game.ProfileManager.AddOrUpdateMPHeraldry(heraldry, CoopSlots.HeraldryForSlot(slot));
            }
            Log.Info($"Joined lobby in slot {slot}");
        }
    }

    internal static class LocalReadiness
    {
        /// <summary>Stand-in for IsGuestReady(0) at call sites that mean "am I ready".</summary>
        public static bool IsLocalPlayerReady(NetworkGameSession session, int? index) => session.Player.IsReady;

        // Swap the first IsGuestReady call for IsLocalPlayerReady; same stack shape.
        public static IEnumerable<CodeInstruction> ReplaceFirstIsGuestReady(IEnumerable<CodeInstruction> instructions, string method)
        {
            var target = AccessTools.Method(typeof(NetworkGameSession), nameof(NetworkGameSession.IsGuestReady));
            bool replaced = false;
            foreach (var instruction in instructions)
            {
                if (!replaced && instruction.opcode == OpCodes.Callvirt && Equals(instruction.operand, target))
                {
                    replaced = true;
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(LocalReadiness), nameof(IsLocalPlayerReady)))
                    {
                        labels = instruction.labels
                    };
                    continue;
                }
                yield return instruction;
            }
            if (!replaced)
            {
                Log.Error($"{method}: IsGuestReady call not found");
            }
        }
    }

    // On a guest these call sites ask whether *this* guest is ready: the ready
    // button label, and un-readying when the host changes settings.
    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), nameof(MultiplayerSkirmishLobby.RefreshReadyStatuses))]
    internal static class MultiplayerSkirmishLobby_RefreshReadyStatuses_Patch
    {
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            LocalReadiness.ReplaceFirstIsGuestReady(instructions, "RefreshReadyStatuses");
    }

    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), "OnLobbySettingsUpdate")]
    internal static class MultiplayerSkirmishLobby_OnLobbySettingsUpdate_Patch
    {
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            LocalReadiness.ReplaceFirstIsGuestReady(instructions, "OnLobbySettingsUpdate");
    }

    // Vanilla treats any guest leaving as "no opponent left". Keep the lobby going
    // while other players remain.
    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), "OnUserDisconnected")]
    internal static class MultiplayerSkirmishLobby_OnUserDisconnected_Patch
    {
        public static bool Prefix(MultiplayerSkirmishLobby __instance, MessageCenterMessage message)
        {
            var leaver = (message as PlayerDisconnectedMessage)?.Player;
            var session = UnityGameInstance.BattleTechGame.NetworkGameInstance?.ActiveSession;
            if (leaver == null || session == null || leaver.IsHost || leaver.PlayerID == session.Player.PlayerID)
            {
                return true;
            }
            var opponent = session.IsHost
                ? session.RemotePlayers.FirstOrDefault(p => !p.IsHost && p.PlayerID != leaver.PlayerID)
                : session.Player;
            if (opponent == null)
            {
                return true;
            }
            var lobby = Traverse.Create(__instance);
            lobby.Field("_state").Property("Opponent").SetValue(opponent);
            lobby.Field("_lobbyState").SetValue(MultiplayerSkirmishLobby.SkirmishLobbyState.HaveOpponent);
            __instance.RefreshLobbyStatusMessage();
            __instance.RefreshPlayerNames();
            __instance.RefreshReadyStatuses();
            Log.Info($"{leaver.Handle} left; lobby continues with {session.RemotePlayers.Count + 1} players");
            return false;
        }
    }
}
