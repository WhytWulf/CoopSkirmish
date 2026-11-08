using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Data;

namespace CoopSkirmish
{
    internal enum WeatherKind
    {
        Random,
        Clear,
        ExtremeHeat,
        DustStorm,
        Blizzard,
        Rain,
        Fog
    }

    internal enum MapSize
    {
        Normal,
        Large,
        Huge
    }

    /// <summary>One weather condition's effect on the battle (spec/19). Multipliers are of normal.</summary>
    internal sealed class WeatherEffect
    {
        public float Sight = 1f;
        public float Sensors = 1f;
        public int ToHitAtRange;
        public float HeatSinks = 1f;
        public int HeatPerTurn;
    }

    /// <summary>
    /// The host's weather and map-size choice for one match (spec/19). The host resolves Random
    /// and picks a matching visual mood, then sends the result after the start record in the
    /// StartGame message, so every machine applies identical values.
    /// </summary>
    internal sealed class MatchConditions
    {
        private const string Marker = "~wx:";

        public static readonly string[] WeatherNames = { "Random", "Clear", "Extreme heat", "Dust storm", "Blizzard", "Heavy rain", "Night fog" };
        public static readonly string[] SizeNames = { "Normal", "Large", "Huge" };

        public WeatherKind Weather { get; private set; } = WeatherKind.Clear;
        public bool Severe { get; private set; }
        public MapSize Size { get; private set; } = MapSize.Normal;
        public string Mood { get; private set; } = "";

        /// <summary>This match's conditions on this machine; null outside a co-op match.</summary>
        public static MatchConditions Current { get; set; }

        /// <summary>Suffix the host appends to the start record for the match being started.</summary>
        public static string HostSuffix { get; set; }

        public float SizeScale => Size == MapSize.Huge ? 2f : Size == MapSize.Large ? 1.5f : 1f;

        public WeatherEffect Effect => EffectOf(Weather, Severe);

        public string Name => Weather == WeatherKind.Clear ? "Clear" : (Severe ? "Severe " + WeatherNames[(int)Weather].ToLowerInvariant() : WeatherNames[(int)Weather]);

        public string Summary => $"{Name}, {SizeNames[(int)Size].ToLowerInvariant()} battle area";

        public static WeatherEffect EffectOf(WeatherKind weather, bool severe)
        {
            switch (weather)
            {
                case WeatherKind.ExtremeHeat:
                    return severe ? new WeatherEffect { HeatSinks = 0.60f, HeatPerTurn = 6 } : new WeatherEffect { HeatSinks = 0.75f, HeatPerTurn = 3 };
                case WeatherKind.DustStorm:
                    return severe ? new WeatherEffect { Sight = 0.30f, Sensors = 0.50f, ToHitAtRange = 2 } : new WeatherEffect { Sight = 0.60f, Sensors = 0.75f, ToHitAtRange = 1 };
                case WeatherKind.Blizzard:
                    return severe ? new WeatherEffect { Sight = 0.20f, Sensors = 0.40f, ToHitAtRange = 2, HeatSinks = 1.15f } : new WeatherEffect { Sight = 0.50f, Sensors = 0.70f, HeatSinks = 1.15f };
                case WeatherKind.Rain:
                    return severe ? new WeatherEffect { Sight = 0.45f, Sensors = 0.65f, ToHitAtRange = 1 } : new WeatherEffect { Sight = 0.70f, Sensors = 0.85f };
                case WeatherKind.Fog:
                    return severe ? new WeatherEffect { Sight = 0.40f } : new WeatherEffect { Sight = 0.65f };
                default:
                    return new WeatherEffect();
            }
        }

        /// <summary>A fixed choice, for showing its effects before the match.</summary>
        public static MatchConditions Preview(WeatherKind weather, bool severe) =>
            new MatchConditions { Weather = weather, Severe = severe && weather != WeatherKind.Clear };

        // ---- Random by biome ----

        public static WeatherKind[] SuitedTo(string biome)
        {
            switch (biome ?? "")
            {
                case "desertParched":
                case "badlandsParched":
                    return new[] { WeatherKind.ExtremeHeat, WeatherKind.DustStorm, WeatherKind.Fog };
                case "martianVacuum":
                    return new[] { WeatherKind.ExtremeHeat, WeatherKind.DustStorm };
                case "lunarVacuum":
                    return new WeatherKind[0];
                case "polarFrozen":
                case "tundraFrozen":
                    return new[] { WeatherKind.Blizzard, WeatherKind.Fog };
                case "highlandsSpring":
                case "highlandsFall":
                    return new[] { WeatherKind.Blizzard, WeatherKind.Rain, WeatherKind.Fog };
                case "lowlandsSpring":
                case "lowlandsFall":
                case "lowlandsCoastal":
                case "jungleTropical":
                    return new[] { WeatherKind.Rain, WeatherKind.Fog };
                case "urbanHighTech":
                    return new[] { WeatherKind.Rain, WeatherKind.Fog, WeatherKind.DustStorm };
                default:
                    return new[] { WeatherKind.Fog };
            }
        }

        /// <summary>Random: clear 40% of the time, else one of the biome's conditions.</summary>
        public static WeatherKind Roll(string biome, Random random)
        {
            var suited = SuitedTo(biome);
            if (suited.Length == 0 || random.NextDouble() < 0.4)
            {
                return WeatherKind.Clear;
            }
            return suited[random.Next(suited.Length)];
        }

        private static readonly Dictionary<WeatherKind, string[]> MoodWords = new Dictionary<WeatherKind, string[]>
        {
            { WeatherKind.ExtremeHeat, new[] { "DayClear", "Afternoon", "SunsetClear" } },
            { WeatherKind.DustStorm, new[] { "Dusty", "Windy", "Smoggy" } },
            { WeatherKind.Blizzard, new[] { "Frozen", "Foggy", "Cloudy", "Overcast" } },
            { WeatherKind.Rain, new[] { "Rainy", "Monsoon", "Misty", "Overcast", "Cloudy" } },
            { WeatherKind.Fog, new[] { "NightFoggy", "NightMisty", "Foggy", "Misty", "Smoggy" } },
        };

        /// <summary>The biome's visual mood that best fits the weather, or null to keep the contract's.</summary>
        public static string PickMood(WeatherKind weather, IList<string> supported, Random random)
        {
            if (!MoodWords.TryGetValue(weather, out var words) || supported == null)
            {
                return null;
            }
            foreach (string word in words)
            {
                var hits = supported.Where(m => m.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0
                                                && !m.StartsWith("Mission", StringComparison.Ordinal)).ToList();
                if (hits.Count > 0)
                {
                    return hits[random.Next(hits.Count)];
                }
            }
            return null;
        }

        /// <summary>Host: settle this match's conditions from the Co-op settings and the contract's map.</summary>
        public static MatchConditions Resolve(Contract contract)
        {
            var random = new Random(Environment.TickCount);
            var result = new MatchConditions { Severe = CoopSettings.Severe, Size = CoopSettings.Size };
            string biome = null;
            List<string> moods = null;
            try
            {
                var skin = MetadataDatabase.Instance.GetBiomeForMapPath(contract.mapPath);
                if (skin != null)
                {
                    biome = skin.BiomeSkin.ToString();
                    moods = MetadataDatabase.Instance.GetSupportedMoodsForBiome(skin.BiomeSkin, new HBS.Collections.TagSet()).Select(m => m.Name).ToList();
                }
            }
            catch (Exception ex)
            {
                Log.Error("Weather: biome lookup failed: " + ex.Message);
            }
            result.Weather = CoopSettings.Weather == WeatherKind.Random ? Roll(biome, random) : CoopSettings.Weather;
            if (result.Weather == WeatherKind.Clear)
            {
                result.Severe = false;
            }
            result.Mood = PickMood(result.Weather, moods, random) ?? "";
            Log.Info($"Match conditions: {result.Summary} on {contract.mapName} (biome {biome ?? "unknown"}, mood {(result.Mood == "" ? "unchanged" : result.Mood)})");
            return result;
        }

        // ---- Start record ----

        public string Encode() => $"{Marker}{(int)Weather}:{(Severe ? 1 : 0)}:{(int)Size}:{Mood}";

        /// <summary>Splits the conditions off a start record. Returns the record without them.</summary>
        public static string Strip(string record, out MatchConditions conditions)
        {
            conditions = null;
            int at = record?.IndexOf(Marker, StringComparison.Ordinal) ?? -1;
            if (at < 0)
            {
                return record;
            }
            var parts = record.Substring(at + Marker.Length).Split(new[] { ':' }, 4);
            if (parts.Length == 4 && int.TryParse(parts[0], out int weather) && int.TryParse(parts[1], out int severe)
                && int.TryParse(parts[2], out int size)
                && Enum.IsDefined(typeof(WeatherKind), weather) && weather != (int)WeatherKind.Random
                && Enum.IsDefined(typeof(MapSize), size))
            {
                conditions = new MatchConditions { Weather = (WeatherKind)weather, Severe = severe == 1, Size = (MapSize)size, Mood = parts[3] };
            }
            return record.Substring(0, at);
        }
    }
}
