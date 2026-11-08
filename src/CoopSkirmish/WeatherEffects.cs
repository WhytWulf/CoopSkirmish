using System;
using BattleTech;
using Harmony;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// Applies the match's weather (spec/19). Heat goes through a weathered copy of the map's
    /// biome mask, so it stacks on the biome's own effect and shows in the HUD's terrain
    /// indicator. Sight, sensors and long-range accuracy are scaled where the game computes them.
    /// </summary>
    internal static class WeatherEffects
    {
        public const float MinHeatSinks = 0.40f;
        public const float MinSight = 0.15f;
        private const string Tag = "_coopwx";

        private static WeatherEffect Active
        {
            get
            {
                var current = MatchConditions.Current;
                return current == null || current.Weather == WeatherKind.Clear ? null : current.Effect;
            }
        }

        public static float SightFactor => Mathf.Max(MinSight, Active?.Sight ?? 1f);

        public static float SensorFactor => Active?.Sensors ?? 1f;

        public static int LongRangePenalty => Active?.ToHitAtRange ?? 0;

        /// <summary>Combined heat-sink rate, capped so stacking never drops below 40%.</summary>
        public static float CombinedHeatSinks(float biome, float weather) => Mathf.Max(MinHeatSinks, biome * weather);

        /// <summary>A weathered copy of the biome mask; the shared original is left untouched.</summary>
        public static DesignMaskDef Weathered(DesignMaskDef biome)
        {
            var current = MatchConditions.Current;
            if (biome == null || current == null || current.Weather == WeatherKind.Clear || biome.Id.EndsWith(Tag, StringComparison.Ordinal))
            {
                return biome;
            }
            var effect = current.Effect;
            var copy = new DesignMaskDef();
            copy.FromJSON(biome.ToJSON());
            copy.heatSinkMultiplier = CombinedHeatSinks(biome.heatSinkMultiplier, effect.HeatSinks);
            copy.heatPerTurn = biome.heatPerTurn + effect.HeatPerTurn;
            var d = biome.Description;
            Traverse.Create(copy).Property("Description").SetValue(new BaseDescriptionDef(
                d.Id + Tag, $"{d.Name}: {current.Name}", $"{d.Details}\n\n{Describe(current)}", d.Icon));
            Log.Info($"Weather {current.Name}: heat sinks {biome.heatSinkMultiplier:P0} -> {copy.heatSinkMultiplier:P0}, heat/turn {biome.heatPerTurn} -> {copy.heatPerTurn}");
            return copy;
        }

        public static string Describe(MatchConditions conditions)
        {
            var e = conditions.Effect;
            var parts = new System.Collections.Generic.List<string>();
            if (e.Sight < 1f) parts.Add($"sight {-(1f - Mathf.Max(MinSight, e.Sight)):P0}");
            if (e.Sensors < 1f) parts.Add($"sensors {-(1f - e.Sensors):P0}");
            if (e.ToHitAtRange > 0) parts.Add($"+{e.ToHitAtRange} difficulty on long shots");
            if (e.HeatSinks != 1f) parts.Add($"heat sinks {(e.HeatSinks - 1f):+0%;-0%}");
            if (e.HeatPerTurn > 0) parts.Add($"+{e.HeatPerTurn} heat per turn");
            return parts.Count == 0 ? conditions.Name : $"{conditions.Name}: {string.Join(", ", parts.ToArray())}.";
        }
    }
}
