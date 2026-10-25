namespace CoopSkirmish
{
    /// <summary>Which team GUIDs belong to human players in the current match.</summary>
    internal static class HumanSlots
    {
        public static bool IsHumanTeam(string teamGuid)
        {
            return teamGuid == TeamGuids.Player1 || teamGuid == TeamGuids.Player2;
        }
    }
}
