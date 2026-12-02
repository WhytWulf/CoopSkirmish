namespace CoopSkirmish
{
    internal enum Difficulty
    {
        Green,
        Regular,
        Veteran,
        Elite
    }

    /// <summary>
    /// Co-op options chosen by the host in the lobby overlay. Only the host's
    /// in-process server reads them; guests learn about co-op from the contract.
    /// </summary>
    internal enum Opposition
    {
        InnerSphere,
        Mixed,
        Clan
    }

    internal static class CoopSettings
    {
        public const int MaxAiLances = 2;

        public static bool Enabled { get; set; }

        public static int AiLanceCount { get; set; } = 1;

        public static Difficulty Difficulty { get; set; } = Difficulty.Regular;

        public static MissionType Mission { get; set; } = MissionType.Skirmish;

        /// <summary>Campaign mode (spec/21): the mission comes from the star map's chosen contract.</summary>
        public static bool Campaign { get; set; }

        /// <summary>Lance budget for each AI lance; 0 means use the lobby's lance size.</summary>
        public static int BudgetCBills { get; set; }

        /// <summary>Some AI mechs carry the mod's weapons (spec/14 section 5).</summary>
        public static bool AiRefits { get; set; } = true;

        /// <summary>Which AI lances to field when the Clan pack is installed (spec/17).</summary>
        public static Opposition Opposition { get; set; } = Opposition.Mixed;

        /// <summary>Weather for the next match (spec/19); Random rolls one suited to the map.</summary>
        public static WeatherKind Weather { get; set; } = WeatherKind.Random;

        public static bool Severe { get; set; }

        public static MapSize Size { get; set; } = MapSize.Normal;

        /// <summary>Era for the AI's 'Mechs (spec/20); Clan opposition is allowed in any era.</summary>
        public static Era Era { get; set; } = Era.Any;

        /// <summary>Enemy faction (spec/20): Random within the opposition and era, a fixed one, or the stock lances.</summary>
        public static EnemyFaction EnemyFaction { get; set; } = EnemyFaction.Random;

        public static LanceRole Role { get; set; } = LanceRole.Random;
    }
}
