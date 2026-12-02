using System;
using BattleTech;
using BattleTech.Designed;
using BattleTech.Network.Client;
using Harmony;

namespace CoopSkirmish.Patches
{
    // Every machine: take the host's weather and map size off the start record (spec/19).
    // Runs before the campaign/skirmish parsers, which then see the record without them.
    [HarmonyPatch(typeof(GameContractMessageHandler), "LaunchContract")]
    internal static class LaunchContract_Conditions_Patch
    {
        // On the method: this Harmony ignores the priority on the class.
        [HarmonyPriority(Priority.First)]
        public static void Prefix(Contract contract, ref string contractResourceId)
        {
            try
            {
                contractResourceId = MatchConditions.Strip(contractResourceId, out var conditions);
                if (conditions == null)
                {
                    return;
                }
                MatchConditions.Current = conditions;
                MapSizing.Reset();
                if (contract != null && conditions.Mood != "")
                {
                    contract.mapMood = conditions.Mood;
                }
                Log.Info($"Match conditions from host: {conditions.Summary}, mood {(conditions.Mood == "" ? "unchanged" : conditions.Mood)}");
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    [HarmonyPatch(typeof(MapMetaData), "TrackLoadedMaskDef")]
    internal static class MapMetaData_TrackLoadedMaskDef_Patch
    {
        public static void Postfix(MapMetaData __instance)
        {
            try
            {
                __instance.biomeDesignMask = WeatherEffects.Weathered(__instance.biomeDesignMask);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    [HarmonyPatch(typeof(LineOfSight), nameof(LineOfSight.GetSpotterRange))]
    internal static class LineOfSight_GetSpotterRange_Patch
    {
        public static void Postfix(ref float __result) => __result *= WeatherEffects.SightFactor;
    }

    [HarmonyPatch(typeof(LineOfSight), nameof(LineOfSight.GetSensorRange))]
    internal static class LineOfSight_GetSensorRange_Patch
    {
        public static void Postfix(ref float __result) => __result *= WeatherEffects.SensorFactor;
    }

    // Long shots (medium range and beyond) are harder in dust, snow and rain.
    [HarmonyPatch(typeof(ToHit), nameof(ToHit.GetRangeModifierForDist))]
    internal static class ToHit_GetRangeModifierForDist_Patch
    {
        public static void Postfix(Weapon weapon, float dist, ref float __result)
        {
            int penalty = WeatherEffects.LongRangePenalty;
            if (penalty > 0 && weapon != null && dist >= weapon.MediumRange)
            {
                __result += penalty;
            }
        }
    }

    [HarmonyPatch(typeof(EncounterBoundaryChunkGameLogic), nameof(EncounterBoundaryChunkGameLogic.RebuildEncounterBoundaryRectList))]
    internal static class EncounterBoundaryChunk_Rebuild_Patch
    {
        public static void Prefix(EncounterBoundaryChunkGameLogic __instance)
        {
            try
            {
                MapSizing.Resize(__instance);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    [HarmonyPatch(typeof(EncounterLayerData), nameof(EncounterLayerData.ContractInitialize))]
    internal static class EncounterLayerData_ContractInitialize_Patch
    {
        public static void Prefix(EncounterLayerData __instance)
        {
            if (MatchConditions.Current == null)
            {
                return;
            }
            try
            {
                __instance.CalculateEncounterBoundary();
                MapSizing.SpreadSpawns(__instance, UnityGameInstance.BattleTechGame.Combat);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    [HarmonyPatch(typeof(CombatGameState), nameof(CombatGameState.OnCombatGameDestroyed))]
    internal static class CombatGameState_Destroyed_Conditions_Patch
    {
        public static void Postfix()
        {
            MatchConditions.Current = null;
            MapSizing.Reset();
            DlcShare.End();
        }
    }
}
