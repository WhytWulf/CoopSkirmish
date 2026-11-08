using System;
using System.Linq;
using BattleTech;
using BattleTech.Save;
using BattleTech.UI;
using Harmony;

namespace CoopSkirmish.Patches
{
    /// <summary>Multiplayer always runs on the mod's offline identity (spec/18 decision 7).</summary>
    [HarmonyPatch(typeof(MainMenu), "TryLaunchMultiplayer")]
    internal static class MainMenu_TryLaunchMultiplayer_IdentityPatch
    {
        public static void Prefix()
        {
            try
            {
                if (AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "BtMpFix"))
                {
                    NetLog.Event("BtMpFix is installed; it is no longer needed, as the mod signs in offline itself");
                }
                CoopIdentity.SignIn(UnityGameInstance.BattleTechGame?.ProfileManager);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    [HarmonyPatch(typeof(MainMenu), nameof(MainMenu.Init))]
    internal static class MainMenu_Init_IdentityPatch
    {
        private static bool commandLineRead;

        public static void Postfix()
        {
            try
            {
                CoopRunner.Ensure();
                if (!commandLineRead)
                {
                    commandLineRead = true;
                    SteamInvites.ReadCommandLine();
                }
                CoopIdentity.SignOut(UnityGameInstance.BattleTechGame?.ProfileManager);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    [HarmonyPatch(typeof(ProfileManager), nameof(ProfileManager.Save))]
    internal static class ProfileManager_Save_IdentityPatch
    {
        public static bool Prefix(ProfileManager __instance)
        {
            if (!CoopIdentity.Active(__instance))
            {
                return true;
            }
            CoopIdentity.SaveBans(__instance);
            return false;
        }
    }
}

namespace CoopSkirmish.Patches
{
    /// <summary>
    /// The lobby always hosts in online mode, registering with HBS matchmaking and waiting up
    /// to 10 s for an answer. With the offline identity it hosts in the game's local-only mode:
    /// the server is ready at once and never registers (spec/18 decision 7).
    /// </summary>
    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), "StartServer")]
    internal static class MultiplayerSkirmishLobby_StartServer_LocalPatch
    {
        public static void Prefix(ref bool localOnly)
        {
            if (!localOnly && CoopIdentity.Active(UnityGameInstance.BattleTechGame?.ProfileManager))
            {
                localOnly = true;
                NetLog.Event("Hosting: local-only server (no HBS matchmaking registration)");
            }
        }
    }

    /// <summary>The remaining HBS lobby calls are skipped with the offline identity.</summary>
    [HarmonyPatch]
    internal static class BattleTechMatchmakingAPI_Skip_Patch
    {
        public static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            var type = typeof(BattleTech.Network.Services.BattleTechMatchmakingAPI);
            foreach (string name in new[] { "CreateLobby", "UpdateLobby", "LobbyKeepalive", "SetLobbyType", "GetGames" })
            {
                var method = AccessTools.Method(type, name);
                if (method != null)
                {
                    yield return method;
                }
            }
        }

        public static bool Prefix() => !CoopIdentity.Active(UnityGameInstance.BattleTechGame?.ProfileManager);
    }
}
