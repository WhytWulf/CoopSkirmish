using BattleTech;
using BattleTech.Data;
using BattleTech.UI;
using Harmony;
using BattleTech.UI.TMProWrapper;
using UnityEngine.UI;

namespace CoopSkirmish.Patches
{
    // Versus screens label the first remote player as the opponent; in co-op that
    // player is an ally, and the opponent is the AI (spec/05 section 3.3, spec/08 section 6).
    [HarmonyPatch(typeof(AAR_SkirmishPlayerVsPlayer_Widget), nameof(AAR_SkirmishPlayerVsPlayer_Widget.SetupOpponent))]
    internal static class AAR_SkirmishPlayerVsPlayer_Widget_SetupOpponent_Patch
    {
        public static void Postfix(AAR_SkirmishPlayerVsPlayer_Widget __instance)
        {
            if (!CoopMatch.IsCurrentCoop)
            {
                return;
            }
            var widget = Traverse.Create(__instance);
            widget.Field("OpponentNameText").GetValue<LocalizableText>()?.SetText("Opposing Force");
            var icon = widget.Field("OpponentIcon").GetValue<Image>();
            var dataManager = widget.Field("_dataManager").GetValue<DataManager>();
            if (icon != null && dataManager != null)
            {
                HeraldryDef.SetHeraldryImage(dataManager, HeraldryDef.HeraldyrDef_SinglePlayerSkirmishPlayer2, icon);
            }
        }
    }

    [HarmonyPatch(typeof(CombatHUDOpforBreadcrumb), nameof(CombatHUDOpforBreadcrumb.OnAddedToHierarchy))]
    internal static class CombatHUDOpforBreadcrumb_OnAddedToHierarchy_Patch
    {
        public static bool Prefix(CombatHUDOpforBreadcrumb __instance)
        {
            if (!CoopMatch.IsCurrentCoop)
            {
                return true;
            }
            __instance.Pool();
            return false;
        }
    }

    // Turn-order panel for every combat, attached to the HUD so it goes away with it.
    [HarmonyPatch(typeof(CombatHUD), nameof(CombatHUD.Init), typeof(CombatGameState))]
    internal static class CombatHUD_Init_Patch
    {
        public static void Postfix(CombatHUD __instance, CombatGameState Combat)
        {
            var panel = __instance.gameObject.GetComponent<TurnOrderPanel>() ?? __instance.gameObject.AddComponent<TurnOrderPanel>();
            panel.Bind(Combat);
        }
    }
}
