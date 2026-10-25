using System.Collections.Generic;
using System.Linq;
using BattleTech.Network.Server.Sessions;

namespace CoopSkirmish
{
    /// <summary>
    /// Maps lobby slots to combat teams (spec/07). The mapping depends only on the
    /// slot number, so guests (which never see the host's co-op settings) agree with
    /// the host. Slots 3 and 4 exist only when a co-op host admitted them.
    /// </summary>
    internal static class CoopSlots
    {
        public const int MaxCoopPlayers = 4;
        public const int MaxVersusPlayers = 2;

        public static string TeamForSlot(int slot)
        {
            switch (slot)
            {
                case 0:
                    return string.Empty;
                case 1:
                    return TeamGuids.Player1;
                case 3:
                    return TeamGuids.Player1Support;
                case 4:
                    return TeamGuids.Player2Support;
                default:
                    return TeamGuids.Player2;
            }
        }

        public static string HeraldryForSlot(int slot) => $"heraldryDef_mpPlayer{slot}";

        /// <summary>Sessions the host's server admits: 4 in a co-op lobby, 2 otherwise.</summary>
        public static int MaxSessions() => CoopSettings.Enabled ? MaxCoopPlayers : MaxVersusPlayers;

        /// <summary>Smallest slot from 1 up that no other session holds.</summary>
        public static int LowestFreeSlot(IEnumerable<NetworkSession> sessions, NetworkSession exclude)
        {
            var taken = new HashSet<int>(sessions.Where(s => s != exclude).Select(s => s.PlayerInfo.PlayerSlot));
            int slot = 1;
            while (taken.Contains(slot))
            {
                slot++;
            }
            return slot;
        }
    }
}
