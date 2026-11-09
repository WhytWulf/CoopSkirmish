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
    /// <summary>
    /// The shipped debug settings switch off the Direct and Online Direct connection strategies
    /// (DebugSettings: directStrategy = false), leaving only Loopback and Play by Post, which
    /// need HBS. Joining by address or code (spec/18) connects with Direct, so switch it back on.
    /// </summary>
    [HarmonyPatch(typeof(NetworkGameInstance), nameof(NetworkGameInstance.Start))]
    internal static class NetworkGameInstance_Start_StrategiesPatch
    {
        public static void Postfix(NetworkGameInstance __instance)
        {
            try
            {
                var controller = __instance.ConnectionController;
                if (controller == null)
                {
                    return;
                }
                EnableDirect(controller);
                Log.Info("Connection strategies on: " + string.Join(", ", System.Linq.Enumerable.ToArray(
                    System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(controller.GetStrategies(), controller.IsStrategyActive), s => s.Name))));
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        /// <summary>Also called before every connection attempt, in case Start ran before the mod loaded.</summary>
        public static void EnableDirect(ConnectionController controller)
        {
            // Same as ConnectionController.EnableConnectionStrategy, without its game logging.
            var traverse = Traverse.Create(controller);
            var active = traverse.Field("_activeConnectionStrategies").GetValue<System.Collections.Generic.List<IConnectionStrategy>>();
            var inactive = traverse.Field("_inactiveConnectionStrategies").GetValue<System.Collections.Generic.List<IConnectionStrategy>>();
            if (active == null || inactive == null)
            {
                return;
            }
            foreach (var strategy in inactive.Where(s => s.Name == "Direct" || s.Name == "Online Direct").ToList())
            {
                inactive.Remove(strategy);
                active.Add(strategy);
                Log.Info($"Connection strategy {strategy.Name} switched on (off in the shipped settings)");
            }
        }
    }
}
