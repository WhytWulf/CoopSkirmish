using System;
using System.Collections.Generic;
using System.Reflection;
using BattleTech.Common.Models;
using BattleTech.UI;
using Harmony;

namespace CoopSkirmish.Patches
{
    /// <summary>Game buttons ignore presses made over a mod window (see UiGuard).</summary>
    [HarmonyPatch]
    internal static class HBSButton_Pointer_UiGuardPatch
    {
        public static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string name in new[] { "OnPointerDown", "OnPointerUp", "OnPointerClick" })
            {
                var method = AccessTools.Method(typeof(HBSButton), name);
                if (method != null)
                {
                    yield return method;
                }
            }
        }

        public static bool Prefix() => !UiGuard.PointerOverModWindow;
    }

    /// <summary>
    /// Blocking a player is saved in the profile and hides their lobbies for good, so it is
    /// logged with where it came from, and refused if the click was over a mod window.
    /// </summary>
    [HarmonyPatch(typeof(BattleTech.Network.Client.NetworkGameInstance), "BlockPlayer")]
    internal static class NetworkGameInstance_BlockPlayer_Patch
    {
        public static bool Prefix(NetworkPlayerInfo playerToBlock)
        {
            string who = playerToBlock == null ? "nobody" : $"{playerToBlock.Handle} ({playerToBlock.PlayerID})";
            if (UiGuard.PointerOverModWindow)
            {
                Log.Error($"Refused to block {who}: the click was over a mod window");
                return false;
            }
            Log.Info($"Blocking player {who}. Unblock in Options > Multiplayer.{Environment.NewLine}{Environment.StackTrace}");
            return true;
        }
    }
}
