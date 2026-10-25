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
            Settings.Load(settingsJson);
            HarmonyInstance.Create(HarmonyId).PatchAll(Assembly.GetExecutingAssembly());
            Log.Info("CoopSkirmish loaded");
        }
    }
}
