namespace CoopSkirmish
{
    /// <summary>Which teams belong to human players.</summary>
    internal static class HumanSlots
    {
        /// <summary>Human teams in a co-op match, in slot order 1-4 (spec/08).</summary>
        public static readonly string[] CoopHumanTeams =
        {
            TeamGuids.Player1, TeamGuids.Player2, TeamGuids.Player1Support, TeamGuids.Player2Support
        };

        /// <summary>The two vanilla player teams, which HBS's debug AI stand-ins may occupy.</summary>
        public static bool IsVanillaPlayerTeam(string teamGuid)
        {
            return teamGuid == TeamGuids.Player1 || teamGuid == TeamGuids.Player2;
        }
    }
}
