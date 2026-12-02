using System;
using System.Linq;
using System.Reflection;
using Harmony;

namespace CoopSkirmish
{
    public static class Main
    {
        public const string HarmonyId = "rogerw.battletech.coopskirmish";

        public static string ModDirectory { get; private set; }

        public static void Init(string modDirectory, string settingsJson)
        {
            ModDirectory = modDirectory;
            Log.Init(modDirectory);
            NetLog.Init(modDirectory);
            CoopIdentity.Init(modDirectory);
            Settings.Load(settingsJson);
            PatchAll(HarmonyInstance.Create(HarmonyId));
            ClientNetwork.CaptureGameLogs();
            Log.Info("CoopSkirmish loaded");
        }

        // One class at a time, so a patch that no longer fits is logged and skipped
        // instead of stopping every patch after it.
        private static void PatchAll(HarmonyInstance harmony)
        {
            foreach (var type in Assembly.GetExecutingAssembly().GetTypes())
            {
                var methods = type.GetHarmonyMethods();
                if (methods == null || methods.Count == 0)
                {
                    continue;
                }
                try
                {
                    new PatchProcessor(harmony, type, HarmonyMethod.Merge(methods)).Patch();
                }
                catch (Exception ex)
                {
                    Log.Error($"Patch {type.Name} failed: {ex.GetBaseException().Message}");
                }
            }
        }
    }
}
