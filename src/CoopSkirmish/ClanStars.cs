using System.Collections.Generic;
using System.Linq;
using BattleTech;

namespace CoopSkirmish
{
    /// <summary>
    /// Lance sizes: an Inner Sphere lance is four units, a Clan Star five. A player's lance may
    /// field a fifth unit only when every unit in it is a Clan 'Mech.
    /// </summary>
    internal static class ClanStars
    {
        public const int LanceSize = 4;
        public const int StarSize = 5;
        public const string ChassisPrefix = "chassisdef_coop_c_";

        public static bool IsClanMech(MechDef mech) =>
            mech != null && ((mech.ChassisID ?? "").StartsWith(ChassisPrefix) || (mech.Description?.Id ?? "").StartsWith(ClanPack.MechPrefix));

        /// <summary>Whether these units form a Clan Star: all of them Clan 'Mechs.</summary>
        public static bool IsStar(IEnumerable<SpawnableUnit> units)
        {
            var list = units?.ToList() ?? new List<SpawnableUnit>();
            return list.Count > 0 && list.All(u => u.unitType == UnitType.Mech && IsClanMech(u.Unit));
        }

        /// <summary>How many of these units may deploy: five for an all-Clan lance, else four.</summary>
        public static int Limit(IEnumerable<SpawnableUnit> units)
        {
            var list = units?.ToList() ?? new List<SpawnableUnit>();
            return list.Count > LanceSize && IsStar(list) ? StarSize : LanceSize;
        }

        /// <summary>Server check: the units a player may deploy, in lobby order.</summary>
        public static List<SpawnableUnit> Allowed(IList<SpawnableUnit> units, out int dropped)
        {
            int limit = Limit(units);
            dropped = units.Count > limit ? units.Count - limit : 0;
            return units.Take(limit).ToList();
        }
    }
}
