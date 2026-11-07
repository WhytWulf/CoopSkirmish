using System;
using BattleTech;
using Harmony;

namespace CoopSkirmish.Patches
{
    // Feeds CombatLog for the post-combat report. None of these change behaviour.

    [HarmonyPatch(typeof(Mech), nameof(Mech.TakeWeaponDamage))]
    internal static class Mech_TakeWeaponDamage_LogPatch
    {
        public static void Prefix(Mech __instance, WeaponHitInfo hitInfo, float damageAmount, float directStructureDamage) =>
            DamageLog.Record(__instance, hitInfo, damageAmount, directStructureDamage);
    }

    [HarmonyPatch(typeof(Vehicle), nameof(Vehicle.TakeWeaponDamage))]
    internal static class Vehicle_TakeWeaponDamage_LogPatch
    {
        public static void Prefix(Vehicle __instance, WeaponHitInfo hitInfo, float damageAmount, float directStructureDamage) =>
            DamageLog.Record(__instance, hitInfo, damageAmount, directStructureDamage);
    }

    [HarmonyPatch(typeof(Turret), nameof(Turret.TakeWeaponDamage))]
    internal static class Turret_TakeWeaponDamage_LogPatch
    {
        public static void Prefix(Turret __instance, WeaponHitInfo hitInfo, float damageAmount, float directStructureDamage) =>
            DamageLog.Record(__instance, hitInfo, damageAmount, directStructureDamage);
    }

    internal static class DamageLog
    {
        public static void Record(AbstractActor target, WeaponHitInfo hitInfo, float damageAmount, float directStructureDamage)
        {
            try
            {
                if (!target.IsDead && !target.IsFlaggedForDeath)
                {
                    CombatLog.Damage(target, hitInfo.attackerId, damageAmount + directStructureDamage);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    // FlagForDeath returns early once a unit is flagged, so the prefix notes whether
    // this call is the one that kills it.
    [HarmonyPatch(typeof(AbstractActor), nameof(AbstractActor.FlagForDeath))]
    internal static class AbstractActor_FlagForDeath_LogPatch
    {
        public static void Prefix(AbstractActor __instance, out bool __state) => __state = __instance.IsFlaggedForDeath;

        public static void Postfix(AbstractActor __instance, bool __state, DeathMethod deathMethod, string attackerID)
        {
            if (__state || !__instance.IsFlaggedForDeath)
            {
                return;
            }
            try
            {
                CombatLog.Died(__instance, deathMethod, attackerID);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    [HarmonyPatch(typeof(BattleTech.Building), nameof(BattleTech.Building.FlagForDeath))]
    internal static class Building_FlagForDeath_LogPatch
    {
        public static void Prefix(BattleTech.Building __instance, out bool __state) => __state = __instance.IsFlaggedForDeath;

        public static void Postfix(BattleTech.Building __instance, bool __state, string attackerID)
        {
            if (__state || !__instance.IsFlaggedForDeath)
            {
                return;
            }
            try
            {
                CombatLog.StructureDied(__instance, attackerID);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }
}
