using System.Linq;
using BattleTech;

namespace CoopSkirmish
{
    /// <summary>What to call a team in the mod's panels: the player's handle for humans.</summary>
    internal static class TeamNames
    {
        public static string Of(Team team)
        {
            if (team == null)
            {
                return "?";
            }
            switch (team.GUID)
            {
                case TeamGuids.Target:
                    return "Opposing Force";
                case TeamGuids.TargetsAlly:
                    return "Opposing Force 2";
            }
            for (int slot = 1; slot <= CoopSlots.MaxCoopPlayers; slot++)
            {
                if (CoopSlots.TeamForSlot(slot) == team.GUID)
                {
                    var players = UnityGameInstance.BattleTechGame?.NetworkGameInstance?.ActiveSession?.AllPlayers;
                    var player = players?.FirstOrDefault(p => p.PlayerSlot == slot);
                    if (!string.IsNullOrEmpty(player?.Handle))
                    {
                        return player.Handle;
                    }
                }
            }
            return team.DisplayName;
        }
    }
}
