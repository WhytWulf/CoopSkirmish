using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BattleTech;
using BattleTech.UI;
using Harmony;

namespace CoopSkirmish.Patches
{
    // Player-crewed support vehicles (spec/16).

    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), nameof(MultiplayerSkirmishLobby.Init))]
    internal static class MultiplayerSkirmishLobby_Init_VehiclePatch
    {
        public static void Postfix(MultiplayerSkirmishLobby __instance)
        {
            var window = __instance.gameObject.GetComponent<VehicleWindow>() ?? __instance.gameObject.AddComponent<VehicleWindow>();
            window.Bind(__instance);
        }
    }

    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), nameof(MultiplayerSkirmishLobby.OnPooled))]
    internal static class MultiplayerSkirmishLobby_OnPooled_VehiclePatch
    {
        public static void Postfix(MultiplayerSkirmishLobby __instance)
        {
            var window = __instance.gameObject.GetComponent<VehicleWindow>();
            if (window != null)
            {
                UnityEngine.Object.Destroy(window);
            }
        }
    }

    // Runs after the company patch has (maybe) swapped in the company lance.
    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), nameof(MultiplayerSkirmishLobby.GetLance))]
    internal static class MultiplayerSkirmishLobby_GetLance_VehiclePatch
    {
        // On the method: this Harmony ignores the priority on the class.
        [HarmonyPriority(Priority.Low)]
        public static void Postfix(MultiplayerSkirmishLobby __instance, LanceConfiguration __result)
        {
            if (__result == null || (SupportVehicles.Chosen == null && FifthMech.Choice == null))
            {
                return;
            }
            try
            {
                string team = __result.GetLanceUnits()?.FirstOrDefault()?.TeamDefinitionGuid
                              ?? UnityGameInstance.BattleTechGame.NetworkGameInstance?.ActiveSession?.TeamGUID;
                var pilots = Traverse.Create(__instance).Field("pilotList").GetValue<List<PilotDef>>();
                string refused = SupportVehicles.AddTo(__result, team, pilots);
                if (refused != null)
                {
                    Log.Error(refused);
                }
                if (FifthMech.Choice != null)
                {
                    var stock = Traverse.Create(__instance).Field("stockMechs").GetValue<List<MechDef>>();
                    string skipped = FifthMech.AddTo(__result, team, stock, pilots);
                    if (skipped != null)
                    {
                        Log.Error(skipped);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    /// <summary>Null-safe stand-ins for the HUD's mech-only casts.</summary>
    internal static class VehicleHud
    {
        /// <summary>How many casts each transpiler replaced, for PatchCheck.</summary>
        public static readonly Dictionary<string, int> Changed = new Dictionary<string, int>();

        public static Weapon Melee(AbstractActor actor) => (actor as Mech)?.MeleeWeapon;

        public static Weapon Dfa(AbstractActor actor) => (actor as Mech)?.DFAWeapon;

        public static float LocationDamage(AbstractActor attacker, Weapon weapon) =>
            attacker is Mech mech ? MechStructureRules.GetToHitModifierLocationDamage(mech, weapon) : 0f;

        public static float WeaponDamage(AbstractActor attacker, Weapon weapon) =>
            attacker is Mech mech ? MechStructureRules.GetToHitModifierWeaponDamage(mech, weapon) : 0f;

        /// <summary>
        /// Turns "cast to Mech, then use <paramref name="target"/>" into a call that works for any
        /// actor: the cast becomes a no-op and the use becomes <paramref name="replacement"/>.
        /// </summary>
        public static IEnumerable<CodeInstruction> Replace(IEnumerable<CodeInstruction> instructions, string context,
            params KeyValuePair<MemberInfo, MethodInfo>[] swaps)
        {
            var codes = instructions.ToList();
            int done = 0;
            for (int i = 0; i < codes.Count; i++)
            {
                if ((codes[i].opcode != OpCodes.Isinst && codes[i].opcode != OpCodes.Castclass) || !Equals(codes[i].operand, typeof(Mech)))
                {
                    continue;
                }
                for (int j = i + 1; j < codes.Count && j <= i + 4; j++)
                {
                    var swap = swaps.FirstOrDefault(s => Equals(codes[j].operand, s.Key));
                    if (swap.Key == null)
                    {
                        continue;
                    }
                    codes[i].opcode = OpCodes.Nop;
                    codes[i].operand = null;
                    codes[j].opcode = swap.Value.IsStatic ? OpCodes.Call : OpCodes.Callvirt;
                    codes[j].operand = swap.Value;
                    done++;
                    break;
                }
            }
            Changed[context] = done;
            if (done == 0)
            {
                Log.Error($"Vehicle HUD fix found nothing to change in {context}");
            }
            return codes;
        }

        public static KeyValuePair<MemberInfo, MethodInfo> Swap(MemberInfo from, string helper) =>
            new KeyValuePair<MemberInfo, MethodInfo>(from, AccessTools.Method(typeof(VehicleHud), helper));
    }

    [HarmonyPatch(typeof(CombatHUDMechwarriorTray), "InitAbilityButtons")]
    internal static class CombatHUDMechwarriorTray_InitAbilityButtons_VehiclePatch
    {
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            VehicleHud.Replace(instructions, "InitAbilityButtons",
                new KeyValuePair<MemberInfo, MethodInfo>(AccessTools.Method(typeof(Mech), nameof(Mech.GetPilot)),
                    AccessTools.Method(typeof(AbstractActor), nameof(AbstractActor.GetPilot))),
                new KeyValuePair<MemberInfo, MethodInfo>(AccessTools.Method(typeof(AbstractActor), nameof(AbstractActor.GetPilot)),
                    AccessTools.Method(typeof(AbstractActor), nameof(AbstractActor.GetPilot))));
    }

    internal static class WeaponPanelSwaps
    {
        public static KeyValuePair<MemberInfo, MethodInfo>[] All => new[]
        {
            VehicleHud.Swap(AccessTools.Field(typeof(Mech), nameof(Mech.MeleeWeapon)), nameof(VehicleHud.Melee)),
            VehicleHud.Swap(AccessTools.Field(typeof(Mech), nameof(Mech.DFAWeapon)), nameof(VehicleHud.Dfa)),
        };
    }

    [HarmonyPatch(typeof(CombatHUDWeaponPanel), nameof(CombatHUDWeaponPanel.RefreshDisplayedWeapons))]
    internal static class CombatHUDWeaponPanel_RefreshDisplayedWeapons_VehiclePatch
    {
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            VehicleHud.Replace(instructions, "RefreshDisplayedWeapons", WeaponPanelSwaps.All);
    }

    [HarmonyPatch(typeof(CombatHUDWeaponPanel), "ShowWeaponsUpTo")]
    internal static class CombatHUDWeaponPanel_ShowWeaponsUpTo_VehiclePatch
    {
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            VehicleHud.Replace(instructions, "ShowWeaponsUpTo", WeaponPanelSwaps.All);
    }

    internal static class WeaponSlotSwaps
    {
        public static KeyValuePair<MemberInfo, MethodInfo>[] All => new[]
        {
            VehicleHud.Swap(AccessTools.Method(typeof(MechStructureRules), nameof(MechStructureRules.GetToHitModifierLocationDamage)),
                nameof(VehicleHud.LocationDamage)),
            VehicleHud.Swap(AccessTools.Method(typeof(MechStructureRules), nameof(MechStructureRules.GetToHitModifierWeaponDamage)),
                nameof(VehicleHud.WeaponDamage)),
        };
    }

    [HarmonyPatch(typeof(CombatHUDWeaponSlot), "UpdateToolTipsSelf")]
    internal static class CombatHUDWeaponSlot_UpdateToolTipsSelf_VehiclePatch
    {
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            VehicleHud.Replace(instructions, "UpdateToolTipsSelf", WeaponSlotSwaps.All);
    }

    [HarmonyPatch(typeof(CombatHUDWeaponSlot), "UpdateToolTipsFiring")]
    internal static class CombatHUDWeaponSlot_UpdateToolTipsFiring_VehiclePatch
    {
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            VehicleHud.Replace(instructions, "UpdateToolTipsFiring", WeaponSlotSwaps.All);
    }
}
