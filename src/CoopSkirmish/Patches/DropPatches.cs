using System;
using BattleTech;
using BattleTech.UI;
using Harmony;

namespace CoopSkirmish.Patches
{
    /// <summary>
    /// In co-op a guest leaving mid-match no longer ends it for everyone (spec/18 decision 9):
    /// the stock popup's only button closes the match. Losing the host still ends it.
    /// </summary>
    [HarmonyPatch(typeof(CombatHUDMultiplayer), "OnUserDisconnected")]
    internal static class CombatHUDMultiplayer_OnUserDisconnected_Patch
    {
        public static bool Prefix(MessageCenterMessage message, ref bool __result)
        {
            try
            {
                var combat = UnityGameInstance.BattleTechGame?.Combat;
                if (!(message is PlayerDisconnectedMessage left) || left.LocalDisconnection || combat == null || !CoopMatch.IsCoop(combat))
                {
                    if (message is PlayerDisconnectedMessage own && own.LocalDisconnection)
                    {
                        NetLog.Event("Combat: this machine lost its connection; the match ends here");
                        CompanyResults.ApplyConnectionLost(combat);
                    }
                    return true;
                }
                string name = left.Player?.Handle ?? "A player";
                NetLog.Event($"Combat: {name} left the match ({left.DisconnectReason}); the match continues");
                DropTakeover.OnPlayerLeft(combat, left.Player);
                __result = true;
                return false;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return true;
            }
        }
    }

    /// <summary>Losing the connection to the host ends the match here; the company still gets partial credit.</summary>
    [HarmonyPatch(typeof(CombatHUDMultiplayer), "OnNetworkEvent")]
    internal static class CombatHUDMultiplayer_OnNetworkEvent_CreditPatch
    {
        public static void Prefix(MessageCenterMessage message)
        {
            try
            {
                var type = Traverse.Create(message).Property("EventType").GetValue()?.ToString();
                if (type != "Disconnected" && type != "GameConnectionFailure")
                {
                    return;
                }
                var combat = UnityGameInstance.BattleTechGame?.Combat;
                if (combat != null && CoopMatch.IsCoop(combat) && CompanySession.Active?.Deployed != null)
                {
                    NetLog.Event($"Combat: connection to the host ended ({type}); the match ends here");
                    CompanyResults.ApplyConnectionLost(combat);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }
}
