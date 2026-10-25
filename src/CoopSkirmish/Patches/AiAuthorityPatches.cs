using System;
using BattleTech;
using Harmony;
using UnityEngine;

namespace CoopSkirmish.Patches
{
    // In a network game every client simulates every team, but AI planning is not
    // deterministic (it uses UnityEngine.Random and wall-clock budgets). Only the
    // host plans; its invocations replicate to the other clients like a human's,
    // and on every other client the AI team behaves like a remote player.
    // See spec/03-ai-in-multiplayer.md section 5.
    internal static class AiAuthority
    {
        public static void Apply(AITeam team)
        {
            if (!Net.IsNetworkGame || IsHumanStandIn(team))
            {
                return;
            }
            bool thinks = Net.IsAiAuthority;
            Traverse.Create(team).Property("ThinksOnThisMachine").SetValue(thinks);
            Log.Info($"AI team '{team.DisplayName}' ({team.GUID}) thinks on this machine: {thinks}");
        }

        // HBS's debug AI stand-ins for human slots keep their vanilla setting.
        private static bool IsHumanStandIn(AITeam team)
        {
            return HumanSlots.IsVanillaPlayerTeam(team.GUID);
        }
    }

    [HarmonyPatch(typeof(AITeam), MethodType.Constructor,
        new Type[] { typeof(string), typeof(Color), typeof(string), typeof(bool), typeof(CombatGameState) })]
    internal static class AITeam_Ctor5_Patch
    {
        public static void Postfix(AITeam __instance) => AiAuthority.Apply(__instance);
    }

    [HarmonyPatch(typeof(AITeam), MethodType.Constructor,
        new Type[] { typeof(string), typeof(Color), typeof(string), typeof(bool), typeof(CombatGameState), typeof(bool), typeof(bool) })]
    internal static class AITeam_Ctor7_Patch
    {
        public static void Postfix(AITeam __instance) => AiAuthority.Apply(__instance);
    }

    [HarmonyPatch(typeof(AITeam), nameof(AITeam.InitFromSave))]
    internal static class AITeam_InitFromSave_Patch
    {
        public static void Postfix(AITeam __instance) => AiAuthority.Apply(__instance);
    }

    // A non-thinking client still has to notice that the replicated orders finished
    // the current unit's activation, or interrupt phases never complete there.
    [HarmonyPatch(typeof(AITeam), "think")]
    internal static class AITeam_Think_Patch
    {
        public static bool Prefix(AITeam __instance)
        {
            if (__instance.ThinksOnThisMachine)
            {
                return true;
            }
            var traverse = Traverse.Create(__instance);
            var currentUnit = traverse.Field("currentUnit").GetValue<AbstractActor>();
            if (currentUnit != null && currentUnit.HasActivatedThisRound)
            {
                traverse.Field("isComplete").SetValue(true);
            }
            return false;
        }
    }
}
