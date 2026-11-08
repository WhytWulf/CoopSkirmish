using System;
using System.Linq;
using System.Reflection;
using BattleTech;
using BattleTech.Network;
using BattleTech.Network.Client;
using BattleTech.Network.Models;
using BattleTech.Network.Server;
using BattleTech.Network.Server.Sessions;
using BattleTech.UI;
using Harmony;

namespace CoopSkirmish.Patches
{
    /// <summary>The hosting socket may ask the router to open its port (spec/18 decision 2).</summary>
    [HarmonyPatch]
    internal static class LidgrenEndpoint_Ctor_UPnPPatch
    {
        internal static WeakReference Hosting;

        public static MethodBase TargetMethod() =>
            AccessTools.GetDeclaredConstructors(typeof(LidgrenEndpoint))
                .First(c => c.GetParameters().Any(p => p.ParameterType == typeof(bool)));

        public static void Postfix(LidgrenEndpoint __instance, bool acceptingConnections)
        {
            ConnectionWatch.Configure(__instance);
            if (acceptingConnections && __instance.Configuration != null)
            {
                HostAddress.Configure(__instance.Configuration);
                Hosting = new WeakReference(__instance);
            }
        }
    }

    [HarmonyPatch(typeof(NetworkGameInstance), nameof(NetworkGameInstance.StartServer))]
    internal static class NetworkGameInstance_StartServer_AddressPatch
    {
        public static void Postfix()
        {
            var endpoint = LidgrenEndpoint_Ctor_UPnPPatch.Hosting;
            HostAddress.Begin(() => (endpoint?.Target as LidgrenEndpoint)?.GetNetPeer());
        }
    }

    [HarmonyPatch(typeof(BattleTechServerInstance), nameof(BattleTechServerInstance.Shutdown))]
    internal static class BattleTechServerInstance_Shutdown_AddressPatch
    {
        public static void Prefix() => HostAddress.End();
    }

    /// <summary>
    /// The stock check skips the password when the guest sends none, so a password protected
    /// nothing. With a password set, every guest must match it; the host's own connection is
    /// exempt (spec/18 decision 5).
    /// </summary>
    [HarmonyPatch(typeof(NetworkServerAuthentication), nameof(NetworkServerAuthentication.HandleApprovalRequest))]
    internal static class NetworkServerAuthentication_Password_Patch
    {
        public static bool Prefix(NetworkServerAuthentication __instance, ConnectionHandshake handshake, ref ConnectionHandshakeResponse __result)
        {
            try
            {
                var server = Traverse.Create(__instance).Field("_gameServer").GetValue<BattleTechServerInstance>();
                string required = server?.Configuration?.PasswordHash;
                if (string.IsNullOrEmpty(required) || handshake == null)
                {
                    return true;
                }
                string host = server.SessionState?.HostPlayerID;
                if (handshake.PlayerID == host || handshake.PasswordHash == required)
                {
                    return true;
                }
                __result = new ConnectionHandshakeResponse { Error = "Incorrect password." };
                return false;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(GameBrowser), nameof(GameBrowser.Init))]
    internal static class GameBrowser_Init_JoinPatch
    {
        public static void Postfix(GameBrowser __instance)
        {
            var window = __instance.gameObject.GetComponent<JoinWindow>() ?? __instance.gameObject.AddComponent<JoinWindow>();
            window.Bind(__instance);
        }
    }
}
