using System.Linq;
using BattleTech;

namespace CoopSkirmish
{
    /// <summary>
    /// The optional Clan pack (spec/17): a data-only companion mod that needs the community asset
    /// bundle CAB-Clan Mech. When it is installed, its 'Mechs and Stars are in the game's data.
    /// </summary>
    internal static class ClanPack
    {
        public const string MechPrefix = "mechdef_coop_c_";
        public const string LanceTag = "lance_coop_clan";

        public static bool Installed
        {
            get
            {
                var dm = UnityGameInstance.BattleTechGame?.DataManager;
                return dm != null && dm.MechDefs.Keys.Any(id => id.StartsWith(MechPrefix));
            }
        }

        public static bool IsClan(LanceDef lance) => lance?.LanceTags != null && lance.LanceTags.Contains(LanceTag);

        /// <summary>Whether the host's opposition setting lets this lance be picked.</summary>
        public static bool Allowed(LanceDef lance)
        {
            switch (CoopSettings.Opposition)
            {
                case Opposition.InnerSphere:
                    return !IsClan(lance);
                case Opposition.Clan:
                    return IsClan(lance);
                default:
                    return true;
            }
        }
    }
}
