using System;
using BattleTech;

namespace CoopSkirmish
{
    internal enum MissionType
    {
        Skirmish,
        Battle,
        Assassinate,
        AmbushConvoy,
        DestroyBase
    }

    /// <summary>The campaign mission types co-op can play, and their contract type names (spec/11 section 4).</summary>
    internal static class CampaignMissions
    {
        public static readonly string[] Labels = { "Skirmish", "Battle", "Assassinate", "Convoy", "Destroy Base" };

        public static readonly string[] ContractTypeNames = { null, "SimpleBattle", "Assassinate", "AmbushConvoy", "DestroyBase" };

        /// <summary>Contract difficulty (1-10) for each AI difficulty setting.</summary>
        public static int ContractDifficulty(Difficulty difficulty)
        {
            switch (difficulty)
            {
                case Difficulty.Green:
                    return 2;
                case Difficulty.Veteran:
                    return 6;
                case Difficulty.Elite:
                    return 8;
                default:
                    return 4;
            }
        }
    }

    /// <summary>
    /// What every client needs to set up the same campaign mission. The host's server sends it
    /// in the StartGame message's otherwise unused ContractOverrideId (spec/10 section 7, S2).
    /// </summary>
    internal sealed class CampaignStart
    {
        private const string Prefix = "coop|";

        public CampaignStart(string overrideId, int seed, int difficulty)
        {
            OverrideId = overrideId;
            Seed = seed;
            Difficulty = difficulty;
        }

        public string OverrideId { get; }

        /// <summary>Shared seed for the enemy-force choices every client makes.</summary>
        public int Seed { get; }

        public int Difficulty { get; }

        public string Encode() => $"{Prefix}{OverrideId}|{Seed}|{Difficulty}";

        public static bool TryParse(string text, out CampaignStart start)
        {
            start = null;
            if (text == null || !text.StartsWith(Prefix, StringComparison.Ordinal))
            {
                return false;
            }
            var parts = text.Substring(Prefix.Length).Split('|');
            if (parts.Length != 3 || !int.TryParse(parts[1], out int seed) || !int.TryParse(parts[2], out int difficulty))
            {
                return false;
            }
            start = new CampaignStart(parts[0], seed, difficulty);
            return true;
        }
    }

    /// <summary>
    /// The co-op skirmish start record: just the contract difficulty, which guests need
    /// for company pay and experience. Sent the same way as <see cref="CampaignStart"/>.
    /// </summary>
    internal static class SkirmishStart
    {
        private const string Prefix = "coopsk|";

        public static string Encode(int difficulty) => Prefix + difficulty;

        public static bool TryParse(string text, out int difficulty)
        {
            difficulty = 0;
            return text != null && text.StartsWith(Prefix, StringComparison.Ordinal)
                   && int.TryParse(text.Substring(Prefix.Length), out difficulty);
        }
    }

    /// <summary>The campaign mission this client is playing, if any.</summary>
    internal static class CampaignMatch
    {
        public static CampaignStart Current { get; set; }

        /// <summary>Seeded, base-content-only unit selection is in force.</summary>
        public static bool Active => Current != null && Net.IsNetworkGame;

        /// <summary>A network match on a campaign contract type; only the mod creates these.</summary>
        public static bool IsCampaign(Contract contract)
        {
            return contract != null && Net.IsNetworkGame && contract.ContractTypeValue != null
                   && !contract.ContractTypeValue.IsSkirmish;
        }

        public static bool IsCampaign(CombatGameState combat) => combat != null && IsCampaign(combat.ActiveContract);
    }

    /// <summary>Stands in for the career company in mission text such as "{COMPANY.CompanyName}".</summary>
    public sealed class CoopCompany
    {
        public string CompanyName => "the company";
    }
}
