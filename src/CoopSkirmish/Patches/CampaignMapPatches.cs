using System;
using BattleTech.Network.Models.Messages;
using BattleTech.UI;
using Harmony;

namespace CoopSkirmish.Patches
{
    // The host's campaign state reaches guests as marked chat messages (spec/21); they never show in the chat.
    [HarmonyPatch(typeof(BattleTech.Network.Client.ChatMessageHandler), nameof(BattleTech.Network.Client.ChatMessageHandler.HandleMessage))]
    internal static class ClientChatMessageHandler_HandleMessage_CampaignPatch
    {
        public static bool Prefix(NetworkMessage message)
        {
            try
            {
                return !(message is ChatNetworkMessage chat) || !Campaign.Receive(chat.Message);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), "LoadComplete")]
    internal static class MultiplayerSkirmishLobby_LoadComplete_CampaignPatch
    {
        public static void Prefix() => Campaign.Reset();
    }
}
