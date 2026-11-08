using System.Collections.Generic;
using System.Reflection;
using BattleTech;
using BattleTech.Network.Client;
using BattleTech.Network.Models;
using Harmony;

namespace CoopSkirmish.Patches
{
    /// <summary>Every connection's handshake carries the packs this machine owns (spec/20 step 4).</summary>
    [HarmonyPatch]
    internal static class ConnectionStrategy_DoConnect_DlcPatch
    {
        public static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var type in new[] { typeof(DirectConnectionStrategy), typeof(LoopbackConnectionStrategy),
                                         typeof(OnlineDirectConnectionStrategy), typeof(PlayByPostConnectionStrategy) })
            {
                var method = AccessTools.Method(type, "DoConnect");
                if (method != null)
                {
                    yield return method;
                }
            }
        }

        public static void Prefix(ConnectionHandshake handshake)
        {
            if (handshake == null)
            {
                return;
            }
            var packs = DlcShare.LocalPacks(UnityGameInstance.BattleTechGame?.DataManager);
            handshake.MPUnlockJson = DlcShare.Encode(handshake.MPUnlockJson, packs);
            Log.Info($"DLC sent with join: {DlcShare.Describe(packs)}");
        }
    }
}
