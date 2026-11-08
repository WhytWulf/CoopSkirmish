using System;
using BattleTech;
using BattleTech.UI;
using Harmony;
using UnityEngine;

namespace CoopSkirmish.Patches
{
    // Aerospace support (spec/15). The call rides on MechMortarInvocation; calls the mod
    // didn't make fall through to the game's own mortar code.
    [HarmonyPatch(typeof(MechMortarInvocation), nameof(MechMortarInvocation.Invoke))]
    internal static class MechMortarInvocation_Invoke_AirPatch
    {
        public static bool Prefix(MechMortarInvocation __instance, CombatGameState combatGameState, ref bool __result)
        {
            try
            {
                if (AirSupport.TryInvoke(__instance, combatGameState, out bool result))
                {
                    __result = result;
                    return false;
                }
                if (DropTakeover.TryInvoke(__instance, combatGameState, out bool takeover))
                {
                    __result = takeover;
                    return false;
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                __result = false;
                return false;
            }
            return true;
        }
    }

    // Recon-spotted units are at least a full sensor contact to the caller's side.
    [HarmonyPatch(typeof(LineOfSight), nameof(LineOfSight.GetVisibilityToTargetWithPositionsAndRotations),
        typeof(AbstractActor), typeof(Vector3), typeof(ICombatant), typeof(Vector3), typeof(Quaternion))]
    internal static class LineOfSight_Visibility_AirPatch
    {
        public static void Postfix(AbstractActor source, ICombatant target, ref VisibilityLevel __result)
        {
            if (__result < VisibilityLevel.Blip4Maximum && AirSupport.Spotted(source, target))
            {
                __result = VisibilityLevel.Blip4Maximum;
            }
        }
    }

    [HarmonyPatch(typeof(TurnDirector), "BeginNewRound")]
    internal static class TurnDirector_BeginNewRound_AirPatch
    {
        public static void Postfix(TurnDirector __instance)
        {
            try
            {
                AirSupport.OnRoundBegin(__instance.Combat);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    // The air support panel, attached to the HUD so it goes away with it.
    [HarmonyPatch(typeof(CombatHUD), nameof(CombatHUD.Init), typeof(CombatGameState))]
    internal static class CombatHUD_Init_AirPatch
    {
        public static void Postfix(CombatHUD __instance, CombatGameState Combat)
        {
            var panel = __instance.gameObject.GetComponent<AirSupportPanel>() ?? __instance.gameObject.AddComponent<AirSupportPanel>();
            panel.Bind(__instance, Combat);
            if (__instance.gameObject.GetComponent<ConnectionWatch>() == null)
            {
                __instance.gameObject.AddComponent<ConnectionWatch>();
            }
        }
    }
}
