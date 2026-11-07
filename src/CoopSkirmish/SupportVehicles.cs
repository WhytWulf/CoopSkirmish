using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Data;

namespace CoopSkirmish
{
    /// <summary>
    /// A player-crewed support vehicle that joins the local player's lance (spec/16). Chosen in
    /// the lobby on each player's own machine; it travels to the server inside the player's
    /// lance as a full VehicleDef, like company mechs do.
    /// </summary>
    internal static class SupportVehicles
    {
        public const int MaxLanceUnits = 4;

        internal class Entry
        {
            public string Id;
            public string Name;
            public string Weight;
            public string Arms;
        }

        /// <summary>Base-game combat vehicles, so every player has the models.</summary>
        public static readonly Entry[] Catalog =
        {
            new Entry { Id = "vehicledef_GALLEON", Name = "Galleon", Weight = "Light", Arms = "Medium laser, 2 small lasers" },
            new Entry { Id = "vehicledef_SCORPION", Name = "Scorpion", Weight = "Light", Arms = "AC/5, machine gun" },
            new Entry { Id = "vehicledef_STRIKER", Name = "Striker", Weight = "Medium", Arms = "SRM 6, LRM 10" },
            new Entry { Id = "vehicledef_BULLDOG", Name = "Bulldog", Weight = "Heavy", Arms = "Large laser, 2 SRM 4" },
            new Entry { Id = "vehicledef_MANTICORE", Name = "Manticore", Weight = "Heavy", Arms = "PPC, LRM 10, SRM 6, medium laser" },
            new Entry { Id = "vehicledef_CARRIER_LRM", Name = "LRM Carrier", Weight = "Heavy", Arms = "3 LRM 20" },
            new Entry { Id = "vehicledef_CARRIER_SRM", Name = "SRM Carrier", Weight = "Heavy", Arms = "6 SRM 6" },
            new Entry { Id = "vehicledef_SCHREK", Name = "Schrek", Weight = "Assault", Arms = "3 PPCs" },
            new Entry { Id = "vehicledef_DEMOLISHER", Name = "Demolisher", Weight = "Assault", Arms = "2 AC/20" },
        };

        /// <summary>The chosen vehicle id, or null for none.</summary>
        public static string Choice { get; set; }

        /// <summary>The chosen crew's pilot id, or null to pick a free lobby pilot.</summary>
        public static string CrewId { get; set; }

        public static bool Ready { get; private set; }

        private static bool requested;

        private static DataManager DataManager => UnityGameInstance.BattleTechGame?.DataManager;

        public static Entry Chosen => Catalog.FirstOrDefault(e => e.Id == Choice);

        public static void Warm()
        {
            if (requested || DataManager == null)
            {
                return;
            }
            requested = true;
            try
            {
                var request = DataManager.CreateLoadRequest(_ =>
                {
                    Ready = true;
                    Log.Info($"Support vehicles loaded: {Catalog.Count(e => Def(e.Id) != null)} of {Catalog.Length}");
                }, false);
                foreach (var entry in Catalog)
                {
                    request.AddBlindLoadRequest(BattleTechResourceType.VehicleDef, entry.Id, false);
                }
                request.ProcessRequests();
            }
            catch (Exception ex)
            {
                requested = false;
                Log.Error(ex);
            }
        }

        public static VehicleDef Def(string id)
        {
            var dm = DataManager;
            return dm != null && id != null && dm.VehicleDefs.TryGet(id, out var def) ? def : null;
        }

        /// <summary>The crew: the chosen pilot if free, else the first lobby pilot not in the lance.</summary>
        public static PilotDef Crew(IEnumerable<PilotDef> pilots, ICollection<string> taken)
        {
            var list = pilots?.Where(p => p?.Description != null).ToList() ?? new List<PilotDef>();
            return list.FirstOrDefault(p => p.Description.Id == CrewId && !taken.Contains(p.Description.Id))
                   ?? list.FirstOrDefault(p => !taken.Contains(p.Description.Id));
        }

        /// <summary>Adds the chosen vehicle to a lance about to be sent. Returns why not, or null.</summary>
        public static string AddTo(LanceConfiguration lance, string team, IEnumerable<PilotDef> pilots)
        {
            var entry = Chosen;
            if (entry == null || lance == null || string.IsNullOrEmpty(team))
            {
                return null;
            }
            var units = lance.GetLanceUnits(team) ?? new SpawnableUnit[0];
            if (units.Length >= MaxLanceUnits)
            {
                return $"Lance is full ({units.Length} units); the {entry.Name} stays home.";
            }
            var def = Def(entry.Id);
            if (def == null)
            {
                return $"The {entry.Name} has not loaded yet; it stays home.";
            }
            var crew = Crew(pilots, new HashSet<string>(units.Select(u => u.PilotId)));
            if (crew == null)
            {
                return $"No free pilot to crew the {entry.Name}.";
            }
            lance.AddUnit(new SpawnableUnit(team, def, crew));
            Log.Info($"Support vehicle {entry.Id} crewed by {crew.Description.Id} joins team {team}");
            return null;
        }
    }
}
