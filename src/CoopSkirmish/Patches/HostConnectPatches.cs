using System;
using System.Linq;
using BattleTech;
using BattleTech.Network.Client;
using Harmony;

namespace CoopSkirmish.Patches
{
    /// <summary>
    /// A local-only server (the offline identity's hosting, spec/18 decision 7) announces itself
    /// inside StartServer, before the network instance is in the Server state. The host's own
    /// connection then finds no connection strategy (Loopback needs the Server state) and fails,
    /// so the host never joins its lobby. Hold that connection until StartServer has finished,
    /// as online hosting does by waiting for HBS.
    /// </summary>
    [HarmonyPatch(typeof(NetworkGameInstance), "OnServerInitialized")]
    internal static class NetworkGameInstance_OnServerInitialized_DeferPatch
    {
        internal static MessageCenterMessage Pending;

        public static bool Prefix(NetworkGameInstance __instance, MessageCenterMessage message, ref bool __result)
        {
            if (__instance.State == NetworkGameInstanceState.Server)
            {
                return true;
            }
            Pending = message;
            __result = true;
            Log.Info("Host connection held until the server has started");
            return false;
        }
    }

    [HarmonyPatch(typeof(NetworkGameInstance), nameof(NetworkGameInstance.StartServer))]
    internal static class NetworkGameInstance_StartServer_HostConnectPatch
    {
        public static void Postfix(NetworkGameInstance __instance)
        {
            var message = NetworkGameInstance_OnServerInitialized_DeferPatch.Pending;
            if (message == null)
            {
                return;
            }
            NetworkGameInstance_OnServerInitialized_DeferPatch.Pending = null;
            try
            {
                Traverse.Create(__instance).Method("OnServerInitialized", new[] { typeof(MessageCenterMessage) }).GetValue(message);
                NetLog.Event("Hosting: the host joined its own server");
            }
            catch (Exception ex)
            {
                NetLog.Event("Hosting: the host could not join its own server: " + (ex.InnerException ?? ex).Message);
                Log.Error(ex);
            }
        }
    }
}

namespace CoopSkirmish.Patches
{
    /// <summary>Direct on, Online Direct off, as soon as the game's network starts (see ClientNetwork).</summary>
    [HarmonyPatch(typeof(NetworkGameInstance), nameof(NetworkGameInstance.Start))]
    internal static class NetworkGameInstance_Start_StrategiesPatch
    {
        public static void Postfix(NetworkGameInstance __instance)
        {
            try
            {
                ClientNetwork.Prepare(__instance);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }
}
