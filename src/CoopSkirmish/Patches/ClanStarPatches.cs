using System;
using System.Linq;
using BattleTech;
using BattleTech.UI;
using UnityEngine;

namespace CoopSkirmish.Patches
{
    // The pilot tray has four portraits; give it a fifth when this player fields a Clan Star.
    // Portraits are filled from the team's units in order, so the extra holder just works.
    [Harmony.HarmonyPatch(typeof(CombatHUDMechwarriorTray), nameof(CombatHUDMechwarriorTray.Init))]
    internal static class CombatHUDMechwarriorTray_Init_StarPatch
    {
        public static void Prefix(CombatHUDMechwarriorTray __instance, CombatGameState Combat)
        {
            try
            {
                var holders = __instance.PortraitHolders;
                if (Combat?.ActiveContract == null || holders == null || holders.Length == 0)
                {
                    return;
                }
                int units = Combat.ActiveContract.Lances.GetLanceUnits(Combat.LocalPlayerTeamGuid)?.Length ?? 0;
                if (units <= holders.Length || holders.Length >= ClanStars.StarSize)
                {
                    return;
                }
                var last = holders[holders.Length - 1];
                var copy = UnityEngine.Object.Instantiate(last, last.transform.parent);
                copy.name = last.name + "_Star5";
                copy.transform.SetSiblingIndex(last.transform.GetSiblingIndex() + 1);
                __instance.PortraitHolders = holders.Concat(new[] { copy }).ToArray();

                var tweens = __instance.portraitTweens;
                if (tweens != null && tweens.Length == holders.Length)
                {
                    var own = copy.GetComponentInChildren<HBSDOTweenToggle>(true);
                    __instance.portraitTweens = tweens.Concat(new[] { own ?? tweens[tweens.Length - 1] }).ToArray();
                }
                Log.Info($"Clan Star: fifth pilot portrait added ({units} units)");
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }
}
