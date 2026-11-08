using System.Collections.Generic;
using System.Linq;
using BattleTech;

namespace CoopSkirmish
{
    /// <summary>
    /// The fifth 'Mech of a player's Clan Star. Chosen in the lobby window; added to the lance
    /// being sent only when the other four are all Clan 'Mechs. Skirmish picks from the lobby's
    /// stock 'Mechs; a deployed company picks from its own ready Clan 'Mechs and pilots.
    /// </summary>
    internal static class FifthMech
    {
        internal sealed class Option
        {
            public string Key;   // mechdef id (skirmish) or company mech uid
            public string Name;
            public MechDef Def;
        }

        /// <summary>Chosen option key, or null for none.</summary>
        public static string Choice { get; set; }

        /// <summary>Chosen pilot: lobby pilot id or company pilot uid; null picks a free one.</summary>
        public static string PilotChoice { get; set; }

        public static bool UsingCompany => CompanySession.Active != null && CompanySession.Deploy;

        public static List<Option> Options(IEnumerable<MechDef> stockMechs)
        {
            if (UsingCompany)
            {
                var company = CompanySession.Active;
                var inLance = new HashSet<string>(CompanySession.DeployableLance(company).Select(s => s.MechUid));
                return company.Mechs
                    .Where(m => !inLance.Contains(m.Uid) && CompanySession.MechAvailable(company, m))
                    .Select(m => new Option { Key = m.Uid, Def = CompanyDefs.Mech(m) })
                    .Where(o => ClanStars.IsClanMech(o.Def))
                    .Select(o => { o.Name = o.Def.Description.UIName ?? o.Def.Description.Name; return o; })
                    .ToList();
            }
            return (stockMechs ?? Enumerable.Empty<MechDef>())
                .Where(ClanStars.IsClanMech)
                .GroupBy(m => m.Description.Id).Select(g => g.First())
                .OrderBy(m => m.Chassis?.Tonnage ?? 0f).ThenBy(m => m.Description.UIName)
                .Select(m => new Option { Key = m.Description.Id, Name = m.Description.UIName ?? m.Description.Name, Def = m })
                .ToList();
        }

        /// <summary>Adds the fifth 'Mech to a lance about to be sent. Returns why not, or null.</summary>
        public static string AddTo(LanceConfiguration lance, string team, IEnumerable<MechDef> stockMechs, IEnumerable<PilotDef> lobbyPilots)
        {
            if (Choice == null || lance == null || string.IsNullOrEmpty(team))
            {
                return null;
            }
            var units = lance.GetLanceUnits(team) ?? new SpawnableUnit[0];
            if (units.Length != ClanStars.LanceSize || !ClanStars.IsStar(units))
            {
                return "Fifth 'Mech stays home: it joins only a full lance of four Clan 'Mechs.";
            }
            var option = Options(stockMechs).FirstOrDefault(o => o.Key == Choice);
            if (option == null)
            {
                return "The chosen fifth 'Mech is no longer available.";
            }
            if (UsingCompany)
            {
                var company = CompanySession.Active;
                var inLance = new HashSet<string>(CompanySession.DeployableLance(company).Select(s => s.PilotUid));
                var free = company.Pilots.Where(p => CompanySession.PilotAvailable(p) && !inLance.Contains(p.Uid)).ToList();
                var pilot = free.FirstOrDefault(p => p.Uid == PilotChoice) ?? free.FirstOrDefault();
                if (pilot == null)
                {
                    return "No free MechWarrior for the fifth 'Mech.";
                }
                lance.AddUnit(new SpawnableUnit(team, option.Def, CompanyDefs.Pilot(pilot)));
                company.Deployed?.Units.Add(new LanceSlot { MechUid = option.Key, PilotUid = pilot.Uid });
                CompanySession.Save();
            }
            else
            {
                var taken = new HashSet<string>(units.Select(u => u.PilotId));
                var free = (lobbyPilots ?? Enumerable.Empty<PilotDef>()).Where(p => p?.Description != null && !taken.Contains(p.Description.Id)).ToList();
                var pilot = free.FirstOrDefault(p => p.Description.Id == PilotChoice) ?? free.FirstOrDefault();
                if (pilot == null)
                {
                    return "No free pilot for the fifth 'Mech.";
                }
                lance.AddUnit(new SpawnableUnit(team, option.Def, pilot));
            }
            Log.Info($"Clan Star: fifth 'Mech {option.Def.Description.Id} joins team {team}");
            return null;
        }
    }
}
