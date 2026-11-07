using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BattleTech;
using Harmony;

namespace CoopSkirmish.Patches
{
    // Behaviour for the mod's weapons (spec/14 section 4). Every rule here works only
    // from data, stats and the attack's shared random cache, so every client gets the
    // same result without sending anything.

    internal static class CoopWeapons
    {
        public const string StreakTag = "coop_streak";
        public const string InfernoCategory = "CoopInfernoSRM";
        public const string NarcStat = "CoopNarcMarked";
        public const float NarcBonus = 2f;
        public const float InfernoDamageFactor = 0.25f;
        public const float InfernoHeatPerMissile = 6f;

        public static bool IsStreak(Weapon weapon) =>
            weapon?.weaponDef?.ComponentTags != null && weapon.weaponDef.ComponentTags.Contains(StreakTag);

        /// <summary>Standard SRM launchers, which can also load Inferno ammo.</summary>
        public static bool TakesInferno(Weapon weapon) =>
            weapon?.weaponDef != null && weapon.Type == WeaponType.SRM && !IsStreak(weapon)
            && weapon.AmmoCategoryValue != null && weapon.AmmoCategoryValue.Name == "SRM";

        public static bool IsInfernoBox(AmmunitionBox box) => box?.ammoCategoryValue?.Name == InfernoCategory;
    }

    // ---- Streak ----

    /// <summary>Ammo a Streak launcher took at pre-fire, so a failed lock can put it back.</summary>
    internal class StreakDraw
    {
        public int Internal;
        public readonly List<KeyValuePair<AmmunitionBox, int>> Boxes = new List<KeyValuePair<AmmunitionBox, int>>();
        public int StackItemUid;
        public bool NoLock;
    }

    internal static class StreakState
    {
        private static readonly ConditionalWeakTable<Weapon, StreakDraw> Draws = new ConditionalWeakTable<Weapon, StreakDraw>();

        public static StreakDraw For(Weapon weapon) => Draws.GetOrCreateValue(weapon);

        public static StreakDraw Peek(Weapon weapon) => Draws.TryGetValue(weapon, out var draw) ? draw : null;
    }

    [HarmonyPatch(typeof(Weapon), nameof(Weapon.DecrementAmmo))]
    internal static class Weapon_DecrementAmmo_StreakPatch
    {
        public static void Prefix(Weapon __instance, int stackItemUID, out int[] __state)
        {
            __state = null;
            if (!CoopWeapons.IsStreak(__instance))
            {
                return;
            }
            __state = new int[__instance.ammoBoxes.Count + 1];
            __state[0] = __instance.InternalAmmo;
            for (int i = 0; i < __instance.ammoBoxes.Count; i++)
            {
                __state[i + 1] = __instance.ammoBoxes[i].CurrentAmmo;
            }
        }

        public static void Postfix(Weapon __instance, int stackItemUID, int[] __state)
        {
            if (__state == null)
            {
                return;
            }
            var draw = StreakState.For(__instance);
            draw.Boxes.Clear();
            draw.NoLock = false;
            draw.StackItemUid = stackItemUID;
            draw.Internal = __state[0] - __instance.InternalAmmo;
            for (int i = 0; i < __instance.ammoBoxes.Count && i + 1 < __state.Length; i++)
            {
                int used = __state[i + 1] - __instance.ammoBoxes[i].CurrentAmmo;
                if (used > 0)
                {
                    draw.Boxes.Add(new KeyValuePair<AmmunitionBox, int>(__instance.ammoBoxes[i], used));
                }
            }
        }
    }

    // One lock roll from this weapon's slice of the attack's random cache decides the
    // volley. A forced chance of 10 or -10 then makes every missile hit or miss.
    [HarmonyPatch(typeof(AttackDirector.AttackSequence), "GetIndividualHits")]
    internal static class AttackSequence_GetIndividualHits_StreakPatch
    {
        public static void Prefix(AttackDirector.AttackSequence __instance, int groupIdx, int weaponIdx, Weapon weapon,
            ref float toHitChance)
        {
            if (!CoopWeapons.IsStreak(weapon))
            {
                return;
            }
            try
            {
                float roll = __instance.GetRandomNumber(groupIdx, weaponIdx);
                bool locked = roll <= toHitChance;
                Log.Info($"Streak {weapon.Name} on {weapon.parent?.DisplayName}: roll {roll:0.000} vs {toHitChance:0.000} -> {(locked ? "lock" : "no lock")}");
                toHitChance = locked ? 10f : -10f;
                if (!locked)
                {
                    Refund(weapon);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        private static void Refund(Weapon weapon)
        {
            var draw = StreakState.Peek(weapon);
            if (draw == null)
            {
                return;
            }
            draw.NoLock = true;
            if (draw.Internal > 0)
            {
                weapon.StatCollection.ModifyStat(weapon.parent.GUID, draw.StackItemUid, "InternalAmmo",
                    StatCollection.StatOperation.Int_Add, draw.Internal);
            }
            foreach (var pair in draw.Boxes)
            {
                pair.Key.StatCollection.ModifyStat(weapon.parent.GUID, draw.StackItemUid, "CurrentAmmo",
                    StatCollection.StatOperation.Int_Add, pair.Value);
            }
            draw.Internal = 0;
            draw.Boxes.Clear();
        }
    }

    // A volley that never locked makes no heat.
    [HarmonyPatch(typeof(Weapon), nameof(Weapon.FireWeapon))]
    internal static class Weapon_FireWeapon_StreakPatch
    {
        public static Weapon Suppressed;

        public static void Prefix(Weapon __instance)
        {
            var draw = CoopWeapons.IsStreak(__instance) ? StreakState.Peek(__instance) : null;
            if (draw == null || !draw.NoLock)
            {
                return;
            }
            Suppressed = __instance;
            try
            {
                __instance.parent?.Combat?.MessageCenter.PublishMessage(new FloatieMessage(__instance.parent.GUID,
                    __instance.parent.GUID, "STREAK: NO LOCK", FloatieMessage.MessageNature.Debuff));
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        public static void Postfix(Weapon __instance)
        {
            if (Suppressed == __instance)
            {
                Suppressed = null;
                var draw = StreakState.Peek(__instance);
                if (draw != null)
                {
                    draw.NoLock = false;
                }
            }
        }
    }

    [HarmonyPatch(typeof(Mech), nameof(Mech.AddWeaponHeat))]
    internal static class Mech_AddWeaponHeat_StreakPatch
    {
        public static bool Prefix(Weapon weapon) => weapon == null || weapon != Weapon_FireWeapon_StreakPatch.Suppressed;
    }

    // ---- Inferno SRM ammo ----

    // Standard SRM launchers also feed from Inferno bins, listed first so Inferno fires first.
    [HarmonyPatch(typeof(Weapon), nameof(Weapon.SetAmmoBoxes))]
    internal static class Weapon_SetAmmoBoxes_InfernoPatch
    {
        public static void Postfix(Weapon __instance, List<AmmunitionBox> ammoBoxes)
        {
            if (!CoopWeapons.TakesInferno(__instance) || ammoBoxes == null)
            {
                return;
            }
            var inferno = ammoBoxes.Where(CoopWeapons.IsInfernoBox).ToList();
            if (inferno.Count > 0)
            {
                __instance.ammoBoxes = inferno.Concat(__instance.ammoBoxes.Where(b => !inferno.Contains(b))).ToList();
            }
        }
    }

    internal class InfernoMode
    {
        public bool Loaded;
    }

    // Before ammo is taken, switch the launcher's stats to whatever the next missile is.
    [HarmonyPatch(typeof(Weapon), nameof(Weapon.PreFireWeapon))]
    internal static class Weapon_PreFireWeapon_InfernoPatch
    {
        private static readonly ConditionalWeakTable<Weapon, InfernoMode> Modes = new ConditionalWeakTable<Weapon, InfernoMode>();

        public static void Prefix(Weapon __instance, int stackItemUID)
        {
            if (!CoopWeapons.TakesInferno(__instance))
            {
                return;
            }
            try
            {
                bool inferno = __instance.InternalAmmo <= 0
                               && CoopWeapons.IsInfernoBox(__instance.ammoBoxes.FirstOrDefault(b => b.CurrentAmmo > 0));
                var mode = Modes.GetOrCreateValue(__instance);
                if (mode.Loaded == inferno)
                {
                    return;
                }
                mode.Loaded = inferno;
                string source = __instance.parent?.GUID ?? "";
                var stats = __instance.StatCollection;
                stats.ModifyStat(source, stackItemUID, "DamagePerShot", StatCollection.StatOperation.Float_Multiply,
                    inferno ? CoopWeapons.InfernoDamageFactor : 1f / CoopWeapons.InfernoDamageFactor);
                stats.ModifyStat(source, stackItemUID, "HeatDamagePerShot", StatCollection.StatOperation.Float_Add,
                    inferno ? CoopWeapons.InfernoHeatPerMissile : -CoopWeapons.InfernoHeatPerMissile);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    // ---- iNarc ----

    [HarmonyPatch(typeof(AbstractActor), "InitEffectStats")]
    internal static class AbstractActor_InitEffectStats_NarcPatch
    {
        public static void Postfix(AbstractActor __instance)
        {
            if (__instance.StatCollection.GetStatistic(CoopWeapons.NarcStat) == null)
            {
                __instance.StatCollection.AddStatistic(CoopWeapons.NarcStat, 0);
            }
        }
    }

    internal static class NarcRule
    {
        public static bool Applies(Weapon weapon, ICombatant target)
        {
            if (weapon?.WeaponCategoryValue == null || !weapon.WeaponCategoryValue.IsMissile || !(target is AbstractActor actor))
            {
                return false;
            }
            var stat = actor.StatCollection.GetStatistic(CoopWeapons.NarcStat);
            return stat != null && stat.Value<int>() > 0;
        }
    }

    [HarmonyPatch(typeof(ToHit), nameof(ToHit.GetAllModifiers))]
    internal static class ToHit_GetAllModifiers_NarcPatch
    {
        public static void Postfix(Weapon weapon, ICombatant target, ref float __result)
        {
            if (NarcRule.Applies(weapon, target))
            {
                __result -= CoopWeapons.NarcBonus;
            }
        }
    }

    [HarmonyPatch(typeof(ToHit), nameof(ToHit.GetAllModifiersDescription))]
    internal static class ToHit_GetAllModifiersDescription_NarcPatch
    {
        public static void Postfix(Weapon weapon, ICombatant target, ref string __result)
        {
            if (NarcRule.Applies(weapon, target))
            {
                __result += $"iNARC {-CoopWeapons.NarcBonus:+#;-#}; ";
            }
        }
    }
}
