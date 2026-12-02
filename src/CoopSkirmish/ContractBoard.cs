using System;
using System.Collections.Generic;
using System.Linq;

namespace CoopSkirmish
{
    /// <summary>A base-game map layer a campaign contract can be played on.</summary>
    internal sealed class MapChoice
    {
        public string MapId;
        public string MapName;
        public string MapPath;
        public string EncounterGuid;
        public string Biome;
    }

    /// <summary>One offer on a system's contract board (spec/21). The host sends these to guests as JSON.</summary>
    internal sealed class CampaignContract
    {
        public string Id;
        public string SystemId;
        public MissionType Mission;
        public string OverrideId;
        public string MapId;
        public string MapName;
        public string MapPath;
        public string EncounterGuid;
        public string Biome;
        public string Employer;
        public string Target;
        public int Difficulty;
        public long Value;
        public int SalvagePotential;

        public string Title => $"{CampaignMissions.Labels[(int)Mission]} for {Employer} vs {Target}";
    }

    /// <summary>What one player agreed for a contract (spec/21 decision 5), in percent, in steps of 5.</summary>
    internal sealed class ContractTerms
    {
        public const int Step = 5;

        public string ContractId { get; set; }
        public string Title { get; set; }
        public string Employer { get; set; }
        public string Target { get; set; }
        public int Difficulty { get; set; }
        public long Value { get; set; }
        public int SalvagePotential { get; set; }

        /// <summary>C-bill share; with the salvage share at most 100, the rest is reputation.</summary>
        public int CBillPercent { get; set; } = 75;

        public int SalvagePercent { get; set; } = 25;

        public int ReputationPercent => Math.Max(0, 100 - CBillPercent - SalvagePercent);

        public double CBillShare => CBillPercent / 100.0;

        public double SalvageShare => SalvagePercent / 100.0;

        public void SetCBills(int percent)
        {
            CBillPercent = Math.Max(0, Math.Min(100, percent));
            SalvagePercent = Math.Min(SalvagePercent, 100 - CBillPercent);
        }

        public void SetSalvage(int percent)
        {
            SalvagePercent = Math.Max(0, Math.Min(100, percent));
            CBillPercent = Math.Min(CBillPercent, 100 - SalvagePercent);
        }

        public static ContractTerms For(CampaignContract contract) => new ContractTerms
        {
            ContractId = contract.Id,
            Title = contract.Title,
            Employer = contract.Employer,
            Target = contract.Target,
            Difficulty = contract.Difficulty,
            Value = contract.Value,
            SalvagePotential = contract.SalvagePotential
        };
    }

    /// <summary>Standing with a faction, from reputation points (spec/21).</summary>
    internal enum Standing
    {
        Loathed = -3,
        Hated = -2,
        Disliked = -1,
        Indifferent = 0,
        Liked = 1,
        Friendly = 2,
        Honored = 3
    }

    internal static class Reputation
    {
        public const int Max = 100;

        public static Standing Of(int points)
        {
            if (points <= -75) return Standing.Loathed;
            if (points <= -50) return Standing.Hated;
            if (points <= -25) return Standing.Disliked;
            if (points >= 75) return Standing.Honored;
            if (points >= 50) return Standing.Friendly;
            if (points >= 25) return Standing.Liked;
            return Standing.Indifferent;
        }

        /// <summary>Points after a mission, for the employer and the target.</summary>
        public static void Change(ContractTerms terms, bool won, bool goodFaith, out int employer, out int target)
        {
            int d = Math.Max(1, terms.Difficulty);
            employer = 0;
            target = 0;
            if (won)
            {
                employer = (int)Math.Round(d * (1 + 2 * terms.ReputationPercent / 100.0));
                target = -(int)Math.Ceiling(d / 2.0);
            }
            else if (!goodFaith)
            {
                employer = -d;
            }
        }

        public static int Clamp(int points) => Math.Max(-Max, Math.Min(Max, points));
    }

    /// <summary>
    /// Generates a system's contract board (spec/21). Pure: the maps, contract override ids and
    /// reward multipliers come in from the game, so tools/PatchCheck can test it.
    /// </summary>
    internal static class ContractBoard
    {
        public const int Size = 6;
        public const int PeriodDays = 14;

        public static readonly MissionType[] Types = { MissionType.Battle, MissionType.Assassinate, MissionType.AmbushConvoy, MissionType.DestroyBase };

        /// <summary>Campaign difficulty offset for the lobby's Difficulty setting.</summary>
        public static int Offset(Difficulty difficulty)
        {
            switch (difficulty)
            {
                case Difficulty.Green:
                    return -2;
                case Difficulty.Veteran:
                    return 1;
                case Difficulty.Elite:
                    return 2;
                default:
                    return 0;
            }
        }

        public static int Period(int day) => Math.Max(0, day) / PeriodDays;

        public static List<CampaignContract> Generate(StarSystemInfo system, int period, int difficultyOffset,
            IDictionary<MissionType, List<MapChoice>> maps, IDictionary<MissionType, List<string>> overrides,
            IDictionary<MissionType, double> rewardMultipliers, Func<string, Standing> standing)
        {
            var board = new List<CampaignContract>();
            if (system == null)
            {
                return board;
            }
            var random = new Random(Seed(system.Id + "|" + period));
            var employers = system.Employers.Where(e => standing == null || standing(e) > Standing.Hated).ToList();
            var types = Types.Where(t => maps.TryGetValue(t, out var m) && m.Count > 0 && overrides.TryGetValue(t, out var o) && o.Count > 0).ToList();
            if (employers.Count == 0 || types.Count == 0)
            {
                return board;
            }
            for (int i = 0; i < Size; i++)
            {
                var type = types[random.Next(types.Count)];
                string employer = employers[random.Next(employers.Count)];
                var targets = system.Targets.Where(t => t != employer).ToList();
                string target = targets.Count > 0 ? targets[random.Next(targets.Count)] : "AuriganPirates";
                var layers = maps[type];
                var local = layers.Where(m => system.Biomes.Contains(m.Biome)).ToList();
                var layer = (local.Count > 0 ? local : layers)[random.Next(local.Count > 0 ? local.Count : layers.Count)];
                var ids = overrides[type];
                int difficulty = Math.Max(1, Math.Min(10, system.Difficulty + difficultyOffset + random.Next(-1, 2)));
                double multiplier = rewardMultipliers != null && rewardMultipliers.TryGetValue(type, out double m2) && m2 > 0 ? m2 : 1;
                long value = (long)Math.Round(CompanyEconomy.ContractValue(difficulty, multiplier, random.NextDouble() * 2 - 1) / 1000.0) * 1000;
                board.Add(new CampaignContract
                {
                    Id = $"{system.Id}|{period}|{i}",
                    SystemId = system.Id,
                    Mission = type,
                    OverrideId = ids[random.Next(ids.Count)],
                    MapId = layer.MapId,
                    MapName = layer.MapName,
                    MapPath = layer.MapPath,
                    EncounterGuid = layer.EncounterGuid,
                    Biome = layer.Biome,
                    Employer = employer,
                    Target = target,
                    Difficulty = difficulty,
                    Value = value,
                    SalvagePotential = CompanyEconomy.DefaultSalvagePotential
                });
            }
            return board.OrderBy(c => c.Difficulty).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
        }

        /// <summary>FNV-1a: the same on every runtime, unlike string.GetHashCode.</summary>
        public static int Seed(string text)
        {
            unchecked
            {
                uint hash = 2166136261;
                foreach (char c in text ?? "")
                {
                    hash = (hash ^ c) * 16777619;
                }
                return (int)(hash & 0x7FFFFFFF);
            }
        }
    }
}
