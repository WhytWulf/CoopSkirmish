using BattleTech;
using Harmony;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// In co-op, players 3 and 4 use the two support teams, which vanilla always
    /// creates as AI teams. These helpers stand in for that construction (spec/08 section 1).
    /// </summary>
    internal static class CoopTeams
    {
        public static Team CreateSupportTeam(string name, Color teamColor, string guid, bool shareVisionWithAlliance, CombatGameState combat)
        {
            if (!CoopMatch.IsCoop(combat))
            {
                return new AITeam(name, teamColor, guid, shareVisionWithAlliance, combat);
            }
            // Every co-op client builds both support teams as human teams, occupied or
            // not; an empty team has no units, so it never takes a turn.
            bool player3 = guid == TeamGuids.Player1Support;
            var team = new Team(player3 ? "Player 3" : "Player 4", teamColor, guid,
                player3 ? TeamController.Player1 : TeamController.Player2, true, combat);
            Traverse.Create(team).Field("factionValue").SetValue(player3
                ? FactionEnumeration.GetPlayer1sMercUnitFactionValue()
                : FactionEnumeration.GetPlayer2sMercUnitFactionValue());
            Log.Info($"Co-op: {team.DisplayName} is a human team ({guid})");
            return team;
        }

        public static void LinkSupportTeam(Team parent, Team support)
        {
            if (support is AITeam aiTeam)
            {
                parent.SetSupportTeam(aiTeam);
            }
        }
    }
}
