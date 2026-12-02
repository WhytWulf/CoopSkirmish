using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BattleTech;
using Newtonsoft.Json;

namespace CoopSkirmish
{
    internal enum CompanyMechState
    {
        Active,
        Lost
    }

    internal enum CompanyPilotState
    {
        Active,
        Dead
    }

    /// <summary>
    /// One player's persistent company, saved on their own machine (spec/12 section 8.1).
    /// Mechs and pilots are kept as the game's own MechDef/PilotDef JSON, which is also what
    /// a lance carries over the network.
    /// </summary>
    internal sealed class Company
    {
        public int Version { get; set; } = 2;

        public string Name { get; set; }

        public int Day { get; set; }

        public long Funds { get; set; }

        public int MechTechSkill { get; set; } = CompanyEconomy.StartingMechTechSkill;

        public int MedTechSkill { get; set; } = CompanyEconomy.StartingMedTechSkill;

        /// <summary>Seed for this company's own rolls (pay variance, pilot survival).</summary>
        public int Seed { get; set; }

        public int Rolls { get; set; }

        public List<CompanyMech> Mechs { get; set; } = new List<CompanyMech>();

        public List<CompanyPilot> Pilots { get; set; } = new List<CompanyPilot>();

        /// <summary>Mech-lab work, done in order.</summary>
        public List<WorkOrder> MechLab { get; set; } = new List<WorkOrder>();

        /// <summary>Up to four mech-pilot pairs chosen for the next match.</summary>
        public List<LanceSlot> Lance { get; set; } = new List<LanceSlot>();

        /// <summary>The lance sent to the current match, until its result is applied.</summary>
        public Deployment Deployed { get; set; }

        public List<MissionRecord> History { get; set; } = new List<MissionRecord>();

        public List<string> Ledger { get; set; } = new List<string>();

        /// <summary>Spare parts, by component id and condition.</summary>
        public List<InventoryItem> Inventory { get; set; } = new List<InventoryItem>();

        /// <summary>Mech parts by mechdef id; enough of one assemble into a mech.</summary>
        public Dictionary<string, int> MechParts { get; set; } = new Dictionary<string, int>();

        public StoreStock Store { get; set; }

        /// <summary>Salvage from the last mission, until the player has picked from it.</summary>
        public SalvageOffer PendingSalvage { get; set; }

        /// <summary>The star system the company is in (spec/21); null until it first plays a campaign.</summary>
        public string SystemId { get; set; }

        /// <summary>Reputation points by faction id, -100 to 100 (spec/21).</summary>
        public Dictionary<string, int> Reputation { get; set; } = new Dictionary<string, int>();

        /// <summary>The campaign contract this player negotiated, until its mission's result is applied.</summary>
        public ContractTerms Contract { get; set; }

        public int ReputationWith(string faction) => faction != null && Reputation.TryGetValue(faction, out int points) ? points : 0;

        public CompanyMech Mech(string uid) => Mechs.FirstOrDefault(m => m.Uid == uid);

        public CompanyPilot Pilot(string uid) => Pilots.FirstOrDefault(p => p.Uid == uid);

        public bool InMechLab(string mechUid) => MechLab.Any(w => w.MechUid == mechUid);

        /// <summary>A repeatable roll in [0, 1) from the company seed.</summary>
        public double NextRoll()
        {
            var random = new Random(unchecked(Seed * 31 + Rolls));
            Rolls++;
            return random.NextDouble();
        }

        public void Note(string line)
        {
            Ledger.Add($"Day {Day}: {line}");
            if (Ledger.Count > 200)
            {
                Ledger.RemoveRange(0, Ledger.Count - 200);
            }
        }
    }

    internal sealed class CompanyMech
    {
        public string Uid { get; set; }

        public string MechDefJson { get; set; }

        public CompanyMechState State { get; set; }
    }

    internal sealed class CompanyPilot
    {
        public string Uid { get; set; }

        public string PilotDefJson { get; set; }

        public CompanyPilotState State { get; set; }

        /// <summary>Medical points still to heal; the pilot can't deploy while above zero.</summary>
        public int HealRemaining { get; set; }

        public int DayOfHire { get; set; }
    }

    internal sealed class WorkOrder
    {
        public string MechUid { get; set; }

        public string Description { get; set; }

        public int TechPoints { get; set; }

        public int TechPointsRemaining { get; set; }

        public long CBills { get; set; }

        /// <summary>The mech's MechDef JSON once the work is done, worked out when the order was placed.</summary>
        public string Result { get; set; }
    }

    internal sealed class InventoryItem
    {
        public string Id { get; set; }

        public ComponentType Type { get; set; }

        public int Undamaged { get; set; }

        public int Damaged { get; set; }
    }

    internal enum StoreItemKind
    {
        Component,
        Mech,
        MechPart
    }

    internal sealed class StoreStock
    {
        public int RefreshedOnDay { get; set; }

        /// <summary>The industry store that joins the local one this time round.</summary>
        public string Industry { get; set; }

        public List<StoreItem> Items { get; set; } = new List<StoreItem>();
    }

    internal sealed class StoreItem
    {
        public string Id { get; set; }

        public StoreItemKind Kind { get; set; }

        public ComponentType Type { get; set; }

        /// <summary>Units left; -1 is unlimited.</summary>
        public int Stock { get; set; }
    }

    internal sealed class SalvageOffer
    {
        public string Mission { get; set; }

        /// <summary>How many units the company gets in all, the priority picks included.</summary>
        public int Total { get; set; }

        public int Priority { get; set; }

        public List<SalvageItem> Pool { get; set; } = new List<SalvageItem>();
    }

    internal sealed class SalvageItem
    {
        public string Id { get; set; }

        public StoreItemKind Kind { get; set; }

        public ComponentType Type { get; set; }

        public string Name { get; set; }

        public int Count { get; set; }

        public int Weight { get; set; }

        /// <summary>Units the player has chosen as priority picks.</summary>
        public int Picked { get; set; }
    }

    internal sealed class LanceSlot
    {
        // Fields, so the lance picker can step them by ref.
        public string MechUid;

        public string PilotUid;
    }

    internal sealed class Deployment
    {
        public string MatchId { get; set; }

        public List<LanceSlot> Units { get; set; } = new List<LanceSlot>();
    }

    internal sealed class MissionRecord
    {
        public int Day { get; set; }

        public string Mission { get; set; }

        public string Result { get; set; }

        public long Pay { get; set; }

        public int Xp { get; set; }

        public List<string> Notes { get; set; } = new List<string>();
    }

    /// <summary>Reads and writes company files in the mod's companies folder.</summary>
    internal static class CompanyStore
    {
        private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore
        };

        public static string Folder => Path.Combine(Main.ModDirectory ?? ".", "companies");

        public static string PathFor(string name) => Path.Combine(Folder, SafeFileName(name) + ".json");

        public static List<string> List()
        {
            if (!Directory.Exists(Folder))
            {
                return new List<string>();
            }
            return Directory.GetFiles(Folder, "*.json").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n).ToList();
        }

        public static Company Load(string fileName)
        {
            string path = Path.Combine(Folder, fileName + ".json");
            if (!File.Exists(path))
            {
                return null;
            }
            return JsonConvert.DeserializeObject<Company>(File.ReadAllText(path), JsonSettings);
        }

        /// <summary>Writes to a temporary file first, so a crash mid-write keeps the old save.</summary>
        public static void Save(Company company)
        {
            Directory.CreateDirectory(Folder);
            string path = PathFor(company.Name);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonConvert.SerializeObject(company, JsonSettings));
            if (File.Exists(path))
            {
                File.Replace(temp, path, path + ".bak");
            }
            else
            {
                File.Move(temp, path);
            }
        }

        public static string SafeFileName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            string safe = new string((name ?? "").Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
            return string.IsNullOrEmpty(safe) ? "Company" : safe;
        }
    }
}
