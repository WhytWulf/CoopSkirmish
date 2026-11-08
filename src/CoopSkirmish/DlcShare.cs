using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Data;
using BattleTech.Network.Server;

namespace CoopSkirmish
{
    /// <summary>
    /// DLC shared by every player (spec/20 step 4). Each machine appends the content packs it owns
    /// to its join handshake's MPUnlockJson (carried to the host's session, never parsed by the
    /// game). The host fields AI 'Mechs only from packs every player owns; a player without the
    /// mod, or an older version, counts as owning none.
    /// </summary>
    internal static class DlcShare
    {
        public const string Marker = "\u0002coopdlc=";

        /// <summary>The packs this machine owns, by content pack name.</summary>
        public static List<string> LocalPacks(DataManager dm)
        {
            var index = dm?.ContentPackIndex;
            if (index == null)
            {
                return new List<string>();
            }
            return index.GetAllLoadedContentPackIds().Where(p => index.IsContentPackOwned(p, true)).OrderBy(p => p).ToList();
        }

        /// <summary>The unlock string with this machine's packs appended (once).</summary>
        public static string Encode(string unlockJson, IEnumerable<string> packs)
        {
            string bare = Strip(unlockJson);
            return bare + Marker + string.Join(",", packs.ToArray());
        }

        public static string Strip(string unlockJson)
        {
            if (unlockJson == null)
            {
                return "";
            }
            int cut = unlockJson.IndexOf(Marker, StringComparison.Ordinal);
            return cut < 0 ? unlockJson : unlockJson.Substring(0, cut);
        }

        /// <summary>The packs a player's unlock string lists; empty if it has no marker.</summary>
        public static HashSet<string> Decode(string unlockJson)
        {
            var packs = new HashSet<string>();
            int cut = (unlockJson ?? "").IndexOf(Marker, StringComparison.Ordinal);
            if (cut >= 0)
            {
                foreach (string p in unlockJson.Substring(cut + Marker.Length).Split(','))
                {
                    if (p.Trim().Length > 0)
                    {
                        packs.Add(p.Trim());
                    }
                }
            }
            return packs;
        }

        /// <summary>Packs in every player's list and owned here.</summary>
        public static HashSet<string> Intersect(IEnumerable<string> playerUnlocks, IEnumerable<string> local)
        {
            var shared = new HashSet<string>(local);
            foreach (string unlock in playerUnlocks)
            {
                shared.IntersectWith(Decode(unlock));
            }
            return shared;
        }

        // Fixed per match on the host (Begin), so every lance of a match uses the same set.
        private static HashSet<string> shared;

        /// <summary>Works out the shared packs from the host's sessions. Host only; null sessions = local packs.</summary>
        public static HashSet<string> Begin(DataManager dm)
        {
            shared = Compute(dm);
            Log.Info($"DLC: own {Describe(LocalPacks(dm))}; fielding {Describe(shared)}");
            return shared;
        }

        /// <summary>The packs every connected player owns, without fixing them for the match.</summary>
        public static HashSet<string> Compute(DataManager dm)
        {
            var local = LocalPacks(dm);
            var sessions = ServerSessions.PlayerSessions(UnityGameInstance.BattleTechGame?.NetworkGameInstance?.GameServer as BattleTechServerInstance);
            return sessions == null || sessions.Length == 0
                ? new HashSet<string>(local)
                : Intersect(sessions.Select(s => s.PlayerInfo?.MPUnlockJson), local);
        }

        public static string Describe(IEnumerable<string> packs)
        {
            var list = packs.ToList();
            return list.Count == 0 ? "base game only" : string.Join(", ", list.ToArray());
        }

        /// <summary>Whether a resource is base game or from a pack everyone owns (local ownership if Begin was not called).</summary>
        public static bool Allowed(DataManager dm, string resourceId)
        {
            var index = dm?.ContentPackIndex;
            if (index == null || string.IsNullOrEmpty(resourceId))
            {
                return true;
            }
            string pack = index.GetContentPackForResource(resourceId);
            if (pack == null)
            {
                return true;
            }
            return index.IsResourceOwned(resourceId) && (shared == null || shared.Contains(pack));
        }

        /// <summary>A 'Mech is allowed if it, its chassis, its base (for built variants) and every component are.</summary>
        public static bool MechAllowed(DataManager dm, MechDef mech)
        {
            if (mech?.Description == null)
            {
                return false;
            }
            string id = mech.Description.Id;
            if (!Allowed(dm, id) || !Allowed(dm, mech.ChassisID))
            {
                return false;
            }
            string baseId = VariantBuilder.BaseOf(id);
            if (baseId != null && !Allowed(dm, baseId))
            {
                return false;
            }
            return mech.Inventory == null || mech.Inventory.All(r => Allowed(dm, r.ComponentDefID));
        }

        public static void End() => shared = null;
    }
}
