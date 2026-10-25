using System.Reflection;
using BattleTech;
using BattleTech.Network.Server;
using Harmony;

namespace CoopSkirmish.Patches
{
    // The server's turn barrier releases once exactly two clients have reported
    // (spec/01 section 2). Wait for however many players are actually connected:
    // one for a solo co-op host, more once 3-4 player lobbies exist.
    [HarmonyPatch]
    internal static class PendingSynchronizedMessage_AllClientsReported_Patch
    {
        public static MethodBase TargetMethod()
        {
            var pending = AccessTools.Inner(typeof(PendingSynchronizedMessages), "PendingSynchronizedMessage");
            return AccessTools.Method(pending, "AllClientsReported");
        }

        public static void Prefix(ref int expectedCount)
        {
            expectedCount = ServerSessions.PlayerCount;
        }
    }

    // Desync stat comparisons likewise expect two clients.
    [HarmonyPatch(typeof(ReceivedStats), MethodType.Constructor, new[] { typeof(StatsType) })]
    internal static class ReceivedStats_Ctor_Patch
    {
        public static void Postfix(ReceivedStats __instance)
        {
            __instance.NUM_CLIENTS = ServerSessions.PlayerCount;
        }
    }
}
