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
}
