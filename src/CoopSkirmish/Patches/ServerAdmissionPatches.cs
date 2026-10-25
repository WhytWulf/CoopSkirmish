using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection.Emit;
using BattleTech.Common.Models;
using BattleTech.Data;
using BattleTech.Network;
using BattleTech.Network.Models;
using BattleTech.Network.Server;
using BattleTech.Network.Server.Sessions;
using Harmony;

namespace CoopSkirmish.Patches
{
    // Admission: up to four players in a co-op lobby, nobody after the match starts,
    // and only clients running the same mod version (spec/07 sections 1 and 6).
    [HarmonyPatch(typeof(NetworkServerAuthentication), nameof(NetworkServerAuthentication.HandleApprovalRequest))]
    internal static class NetworkServerAuthentication_HandleApprovalRequest_Patch
    {
        // A late joiner never reports MatchLoaded, which stalls everyone at the briefing.
        public static bool Prefix(NetworkServerAuthentication __instance, ref ConnectionHandshakeResponse __result)
        {
            var server = Traverse.Create(__instance).Field("_gameServer").GetValue<IGameServer>() as BattleTechServerInstance;
            if (server != null && Traverse.Create(server).Field("gameStarted").GetValue<bool>())
            {
                __result = new ConnectionHandshakeResponse { Error = "Match already in progress." };
                return false;
            }
            return true;
        }

        // Vanilla refuses a join once two sessions exist; the cap is the first
        // ldc.i4.2 after the first ldlen.
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            bool sawLength = false;
            bool replaced = false;
            foreach (var instruction in instructions)
            {
                if (!replaced && instruction.opcode == OpCodes.Ldlen)
                {
                    sawLength = true;
                }
                else if (!replaced && sawLength && instruction.opcode == OpCodes.Ldc_I4_2)
                {
                    replaced = true;
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(CoopSlots), nameof(CoopSlots.MaxSessions)))
                    {
                        labels = instruction.labels
                    };
                    continue;
                }
                yield return instruction;
            }
            if (!replaced)
            {
                Log.Error("HandleApprovalRequest lobby-size gate not found; lobbies stay at 2 players");
            }
        }
    }

    [HarmonyPatch(typeof(BattleTechServerInstance), nameof(BattleTechServerInstance.GetGameInfo))]
    internal static class BattleTechServerInstance_GetGameInfo_Patch
    {
        public static void Postfix(NetworkGameInfo __result)
        {
            if (__result != null && CoopSettings.Enabled)
            {
                __result.MaxPlayerCount = (byte)CoopSlots.MaxSessions();
            }
        }
    }

    // Vanilla numbers a new session by the session count, which repeats a slot
    // after someone leaves a lobby of three or more.
    [HarmonyPatch(typeof(NetworkSessionManager), nameof(NetworkSessionManager.GetOrCreateSession))]
    internal static class NetworkSessionManager_GetOrCreateSession_Patch
    {
        public static void Postfix(NetworkSessionManager __instance, NetworkSession __result)
        {
            if (__result == null)
            {
                return;
            }
            var sessions = Traverse.Create(__instance).Field("_sessions").GetValue<List<NetworkSession>>();
            int slot = __result.PlayerInfo.PlayerSlot;
            if (sessions == null || !sessions.Any(s => s != __result && s.PlayerInfo.PlayerSlot == slot))
            {
                return;
            }
            int free = CoopSlots.LowestFreeSlot(sessions, __result);
            __result.PlayerInfo.PlayerSlot = free;
            Log.Info($"Player {__result.PlayerInfo.Handle} moved from duplicate slot {slot} to slot {free}");
        }
    }

    // Vanilla validates a submitted lance against Player 2's team for every slot
    // other than 1, which rejects players 3 and 4. Accept their lances here;
    // invalid ones fall through so vanilla asks the client to resend.
    [HarmonyPatch(typeof(BattleTech.Network.Server.GameContractMessageHandler), nameof(BattleTech.Network.Server.GameContractMessageHandler.HandleMessage))]
    internal static class ServerGameContractMessageHandler_HandleMessage_Patch
    {
        public static bool Prefix(BattleTech.Network.Server.GameContractMessageHandler __instance, SocketConnection sender, BattleTech.Network.Models.Messages.NetworkMessage message)
        {
            if (!(message is BattleTech.Network.Models.Messages.GameContractNetworkMessage contractMessage)
                || contractMessage.ContractType != BattleTech.Network.Models.Messages.ContractMessageType.LanceUpdate)
            {
                return true;
            }
            var sessionManager = Traverse.Create(__instance).Field("_sessionManager").GetValue<INetworkSessionManager>();
            var session = sessionManager?.GetSession(sender);
            int slot = session?.PlayerInfo.PlayerSlot ?? 0;
            var lances = contractMessage.LanceConfiguration;
            if (slot < 3 || lances == null || lances.LanceCount(CoopSlots.TeamForSlot(slot)) == 0)
            {
                return true;
            }
            session.PlayerLance.Clear();
            session.PlayerLance.AddRange(lances.GetLanceUnits());
            Log.Info($"Accepted lance of {session.PlayerLance.Count} units from slot {slot}");
            return false;
        }
    }

    // Mod handshake: mix the mod version into the data hash that the host compares
    // on join. The extra patches cover call sites in case Mono inlines GetMPDefHash.
    [HarmonyPatch(typeof(DataManager), nameof(DataManager.GetMPDefHash))]
    internal static class DataManager_GetMPDefHash_Patch
    {
        public static void Postfix(ref string __result) => __result = ModInfo.WithToken(__result);
    }

    [HarmonyPatch(typeof(GameServerConfigurationFactory), nameof(GameServerConfigurationFactory.ToConfiguration))]
    internal static class GameServerConfigurationFactory_ToConfiguration_Patch
    {
        public static void Postfix(GameServerConfiguration __result)
        {
            if (__result != null)
            {
                __result.CRC = ModInfo.WithToken(__result.CRC);
            }
        }
    }

    internal static class HandshakeToken
    {
        public static void Apply(object outgoingHail)
        {
            if (outgoingHail is ConnectionHandshake handshake)
            {
                handshake.CRC = ModInfo.WithToken(handshake.CRC);
            }
        }
    }

    [HarmonyPatch(typeof(LidgrenEndpoint), nameof(LidgrenEndpoint.Connect))]
    internal static class LidgrenEndpoint_Connect_Patch
    {
        public static void Prefix(object outgoingHail) => HandshakeToken.Apply(outgoingHail);
    }

    [HarmonyPatch(typeof(LoopbackEndpoint), nameof(LoopbackEndpoint.Connect))]
    internal static class LoopbackEndpoint_Connect_Patch
    {
        public static void Prefix(object outgoingHail) => HandshakeToken.Apply(outgoingHail);
    }
}
