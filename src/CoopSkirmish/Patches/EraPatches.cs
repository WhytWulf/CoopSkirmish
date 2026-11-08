using System;
using BattleTech;
using BattleTech.Network;
using BattleTech.Network.Client;
using BattleTech.Network.Models;
using BattleTech.Network.Models.Messages;
using BattleTech.UI;
using Harmony;

namespace CoopSkirmish.Patches
{
    // The host's lobby settings carry its era to guests (spec/20 decision 8).
    [HarmonyPatch(typeof(NetworkGameInterface), nameof(NetworkGameInterface.SendGameSettings))]
    internal static class NetworkGameInterface_SendGameSettings_EraPatch
    {
        public static void Prefix(MultiplayerLobbySettings gameSettings)
        {
            if (gameSettings != null)
            {
                gameSettings.LobbyName = EraSync.Encode(gameSettings.LobbyName, CoopSettings.Era);
            }
        }
    }

    // Guests: read the era before the lobby reacts to the new settings, and drop the marks.
    [HarmonyPatch(typeof(GameContractMessageHandler), nameof(GameContractMessageHandler.HandleMessage))]
    internal static class GameContractMessageHandler_HandleMessage_EraPatch
    {
        public static void Prefix(NetworkMessage message)
        {
            if (!(message is GameContractNetworkMessage contract) || contract.Settings == null)
            {
                return;
            }
            var era = EraSync.Decode(contract.Settings.LobbyName);
            if (era.HasValue)
            {
                if (era.Value != EraSync.HostEra)
                {
                    Log.Info($"Host era: {ForceVariety.EraNames[(int)era.Value]}");
                }
                EraSync.HostEra = era.Value;
                if (!Net.IsAiAuthority)
                {
                    contract.Settings.LobbyName = EraSync.Strip(contract.Settings.LobbyName);
                }
            }
        }
    }

    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), "LoadComplete")]
    internal static class MultiplayerSkirmishLobby_LoadComplete_EraPatch
    {
        public static void Prefix() => LobbyEra.Reset();
    }

    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), "PopulateLanceLists")]
    internal static class MultiplayerSkirmishLobby_PopulateLanceLists_EraPatch
    {
        public static void Prefix() => LobbyEra.Reset();
    }

    // Every time the lance panel is built: offer only in-era 'Mechs and preset lances.
    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), "InitializeLanceModule")]
    internal static class MultiplayerSkirmishLobby_InitializeLanceModule_EraPatch
    {
        public static void Prefix(MultiplayerSkirmishLobby __instance)
        {
            try
            {
                LobbyEra.Apply(__instance);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }
}
