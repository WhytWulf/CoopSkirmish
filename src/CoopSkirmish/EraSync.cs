using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.UI;
using Harmony;

namespace CoopSkirmish
{
    /// <summary>
    /// The era for what players are offered (spec/20 decision 8): the lobby 'Mech list and preset
    /// lances, and the company store. Never what a player already owns. The host's era reaches
    /// guests as an invisible suffix on the lobby name in the lobby settings the game relays:
    /// era + 1 zero-width spaces.
    /// </summary>
    internal static class EraSync
    {
        public const char Mark = '​';

        /// <summary>The era the host last sent (guests).</summary>
        public static Era HostEra { get; set; } = Era.Any;

        /// <summary>This player's "show all eras" switch for the lobby list (not the store).</summary>
        public static bool ShowAll { get; set; }

        public static string Encode(string name, Era era) => Strip(name) + new string(Mark, (int)era + 1);

        public static string Strip(string name) => (name ?? "").TrimEnd(Mark);

        /// <summary>The era a lobby name carries; null if it carries none.</summary>
        public static Era? Decode(string name)
        {
            int n = 0;
            for (int i = (name ?? "").Length - 1; i >= 0 && name[i] == Mark; i--)
            {
                n++;
            }
            if (n == 0 || n - 1 > (int)Era.CivilWar)
            {
                return null;
            }
            return (Era)(n - 1);
        }

        public static bool IsGuest => Net.IsNetworkGame && !Net.IsAiAuthority;

        /// <summary>The era offers follow on this machine: the host's setting, as guests know it.</summary>
        public static Era Current => IsGuest ? HostEra : CoopSettings.Era;

        /// <summary>Strict, with no Clan exception: a Clan 'Mech is offered only from 3050.</summary>
        public static bool Offered(string mechId, Era era) =>
            era == Era.Any || VariantBuilder.YearOf(mechId) <= ForceVariety.EndYear(era);

        // ---- Equipment intro years (canon, approximate). Unlisted gear is base game: any era. ----
        public const int ClanTechYear = 3050;

        public static readonly Dictionary<string, int> EquipmentYears = new Dictionary<string, int>
        {
            { "Weapon_Coop_LAC2", 3068 }, { "Weapon_Coop_LAC5", 3068 },
            { "Weapon_Coop_RAC2", 3062 }, { "Weapon_Coop_RAC5", 3062 },
            { "Weapon_Coop_LightGauss", 3056 }, { "Weapon_Coop_HeavyGauss", 3061 },
            { "Weapon_Coop_LightMG", 3068 }, { "Weapon_Coop_HeavyMG", 3068 },
            { "Weapon_Coop_LightPPC", 3067 }, { "Weapon_Coop_HeavyPPC", 3067 },
            { "Weapon_Coop_ERFlamer", 3067 }, { "Weapon_Coop_PlasmaRifle", 3068 },
            { "Weapon_Coop_StreakSRM2", 2647 }, { "Weapon_Coop_StreakSRM4", 3058 }, { "Weapon_Coop_StreakSRM6", 3058 },
            { "Weapon_Coop_MRM10", 3058 }, { "Weapon_Coop_MRM20", 3058 },
            { "Weapon_Coop_RocketLauncher10", 3064 }, { "Weapon_Coop_RocketLauncher15", 3064 }, { "Weapon_Coop_RocketLauncher20", 3064 },
            { "Weapon_Coop_INarc", 3062 },
            { "Gear_Coop_ArtemisIV", 2598 },
            { "Ammo_AmmunitionBox_CoopRAC2", 3062 }, { "Ammo_AmmunitionBox_CoopRAC5", 3062 },
            { "Ammo_AmmunitionBox_CoopLightGauss", 3056 }, { "Ammo_AmmunitionBox_CoopHeavyGauss", 3061 },
            { "Ammo_AmmunitionBox_CoopPlasma", 3068 }, { "Ammo_AmmunitionBox_CoopStreakSRM", 2647 },
            { "Ammo_AmmunitionBox_CoopMRM", 3058 }, { "Ammo_AmmunitionBox_CoopINarc", 3062 },
        };

        public static int EquipmentYear(string id)
        {
            if (id == null)
            {
                return 0;
            }
            if (id.StartsWith("Weapon_Coop_C_") || id == "Gear_Coop_ClanDHS")
            {
                return ClanTechYear;
            }
            return EquipmentYears.TryGetValue(id, out int year) ? year : 0;
        }

        public static bool EquipmentOffered(string id, Era era) => era == Era.Any || EquipmentYear(id) <= ForceVariety.EndYear(era);
    }

    /// <summary>Filters the lobby's 'Mech list and preset lances by era, keeping the full sets to restore.</summary>
    internal static class LobbyEra
    {
        private static List<MechDef> fullMechs;
        private static Dictionary<int, List<LanceDef>> fullLances;

        public static void Reset()
        {
            fullMechs = null;
            fullLances = null;
        }

        public static void Apply(MultiplayerSkirmishLobby lobby)
        {
            if (lobby == null)
            {
                return;
            }
            var traverse = Traverse.Create(lobby);
            var era = EraSync.ShowAll ? Era.Any : EraSync.Current;
            var mechs = traverse.Field("stockMechs").GetValue<List<MechDef>>();
            if (mechs != null)
            {
                fullMechs = fullMechs ?? new List<MechDef>();
                var known = new HashSet<string>(fullMechs.Select(m => m.Description.Id));
                fullMechs.AddRange(mechs.Where(m => m?.Description != null && known.Add(m.Description.Id)));
                mechs.Clear();
                mechs.AddRange(fullMechs.Where(m => EraSync.Offered(m.Description.Id, era)));
            }
            var lances = traverse.Field("lanceGroupList").GetValue<Dictionary<int, List<LanceDef>>>();
            if (lances != null)
            {
                fullLances = fullLances ?? new Dictionary<int, List<LanceDef>>();
                foreach (var pair in lances)
                {
                    if (!fullLances.TryGetValue(pair.Key, out var full))
                    {
                        fullLances[pair.Key] = full = new List<LanceDef>();
                    }
                    var ids = new HashSet<string>(full.Select(l => l.Description?.Id));
                    full.AddRange(pair.Value.Where(l => l != null && ids.Add(l.Description?.Id)));
                    pair.Value.Clear();
                    pair.Value.AddRange(full.Where(l => LanceOffered(l, era)));
                }
            }
        }

        private static bool LanceOffered(LanceDef lance, Era era) =>
            lance.LanceUnits == null || lance.LanceUnits.All(u => string.IsNullOrEmpty(u.unitId) || EraSync.Offered(u.unitId, era));

        /// <summary>Rebuilds the lobby's lance panel after the era or "show all" changed (host: also sends the settings).</summary>
        public static void Refresh(MultiplayerSkirmishLobby lobby)
        {
            if (lobby == null)
            {
                return;
            }
            try
            {
                Traverse.Create(lobby).Method("OnLobbySettingsChanged").GetValue();
            }
            catch (System.Exception ex)
            {
                Log.Error(ex);
            }
        }
    }
}
