using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BattleTech;

namespace CoopSkirmish
{
    /// <summary>The company this player has open, and everything that changes it (spec/12 section 8).</summary>
    internal static class CompanySession
    {
        public static Company Active { get; private set; }

        /// <summary>Send the company lance instead of the lobby's lance in co-op matches.</summary>
        public static bool Deploy { get; set; }

        private static string ActiveFile => Path.Combine(CompanyStore.Folder, "active.txt");

        public static void RestoreLast()
        {
            try
            {
                if (Active == null && File.Exists(ActiveFile))
                {
                    Open(File.ReadAllText(ActiveFile).Trim());
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        public static void Open(string fileName)
        {
            Active = CompanyStore.Load(fileName);
            Deploy = Active != null;
            if (Active != null)
            {
                Remember(fileName);
                Log.Info($"Company {Active.Name}: day {Active.Day}, {Active.Funds:N0} C-bills, {Active.Mechs.Count} mechs, {Active.Pilots.Count} pilots");
            }
        }

        public static void Close()
        {
            Active = null;
            Deploy = false;
            Remember("");
        }

        private static void Remember(string fileName)
        {
            Directory.CreateDirectory(CompanyStore.Folder);
            File.WriteAllText(ActiveFile, fileName);
        }

        public static void Save()
        {
            if (Active == null)
            {
                return;
            }
            try
            {
                CompanyStore.Save(Active);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        /// <summary>A new company whose roster is the lance the player has in the lobby.</summary>
        public static string Create(string name, LanceConfiguration lance)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0)
            {
                return "Give the company a name.";
            }
            if (CompanyStore.List().Contains(CompanyStore.SafeFileName(name)))
            {
                return "A company with that name already exists.";
            }
            var units = lance?.GetLanceUnits()?.Where(u => u?.Unit != null && u.Pilot != null).ToArray();
            if (units == null || units.Length == 0)
            {
                return "Pick a lance in the lobby first; it becomes the company's starting roster.";
            }
            var company = new Company
            {
                Name = name,
                Funds = CompanyEconomy.StartingCBills,
                Seed = Environment.TickCount
            };
            foreach (var unit in units)
            {
                var mech = CompanyDefs.AdoptMech(unit.Unit);
                var pilot = CompanyDefs.AdoptPilot(unit.Pilot, 0);
                company.Mechs.Add(mech);
                company.Pilots.Add(pilot);
                company.Lance.Add(new LanceSlot { MechUid = mech.Uid, PilotUid = pilot.Uid });
            }
            company.Note($"Company founded with {units.Length} mechs and {CompanyEconomy.StartingCBills:N0} C-bills");
            Active = company;
            Deploy = true;
            Save();
            Remember(CompanyStore.SafeFileName(name));
            Log.Info($"Created company {name}");
            return null;
        }

        public static bool MechAvailable(Company company, CompanyMech mech) =>
            mech.State == CompanyMechState.Active && !company.InMechLab(mech.Uid) && CompanyDefs.HasAllLocations(CompanyDefs.Mech(mech));

        public static bool PilotAvailable(CompanyPilot pilot) => pilot.State == CompanyPilotState.Active && pilot.HealRemaining <= 0;

        public static string MechStatus(Company company, CompanyMech mech)
        {
            if (mech.State == CompanyMechState.Lost)
            {
                return "lost";
            }
            if (company.InMechLab(mech.Uid))
            {
                return "in the mech lab";
            }
            var def = CompanyDefs.Mech(mech);
            if (!CompanyDefs.HasAllLocations(def))
            {
                return "needs repair to deploy";
            }
            return CompanyDefs.IsDamaged(def) ? "damaged" : "ready";
        }

        public static string PilotStatus(Company company, CompanyPilot pilot)
        {
            if (pilot.State == CompanyPilotState.Dead)
            {
                return "KIA";
            }
            if (pilot.HealRemaining > 0)
            {
                return $"injured, {CompanyEconomy.DaysFor(pilot.HealRemaining, company.MedTechSkill)} days";
            }
            return "ready";
        }

        /// <summary>The lance slots that can deploy right now: no repeats, nobody hurt or in the lab.</summary>
        public static List<LanceSlot> DeployableLance(Company company)
        {
            var result = new List<LanceSlot>();
            foreach (var slot in company.Lance)
            {
                var mech = company.Mech(slot.MechUid);
                var pilot = company.Pilot(slot.PilotUid);
                if (mech == null || pilot == null || !MechAvailable(company, mech) || !PilotAvailable(pilot)
                    || result.Any(s => s.MechUid == slot.MechUid || s.PilotUid == slot.PilotUid))
                {
                    continue;
                }
                result.Add(slot);
            }
            return result;
        }

        /// <summary>Fill empty lance slots with whatever is ready, up to four.</summary>
        public static void AutoFillLance(Company company)
        {
            company.Lance = DeployableLance(company);
            var mechs = company.Mechs.Where(m => MechAvailable(company, m) && company.Lance.All(s => s.MechUid != m.Uid)).ToList();
            var pilots = company.Pilots.Where(p => PilotAvailable(p) && company.Lance.All(s => s.PilotUid != p.Uid)).ToList();
            while (company.Lance.Count < 4 && mechs.Count > 0 && pilots.Count > 0)
            {
                company.Lance.Add(new LanceSlot { MechUid = mechs[0].Uid, PilotUid = pilots[0].Uid });
                mechs.RemoveAt(0);
                pilots.RemoveAt(0);
            }
        }

        public static long Salaries(Company company) =>
            company.Pilots.Where(p => p.State == CompanyPilotState.Active).Sum(p => (long)Salary(CompanyDefs.Pilot(p)));

        public static int Salary(PilotDef def) =>
            CompanyEconomy.PilotSalary(def.BaseGunnery + def.BasePiloting + def.BaseGuts + def.BaseTactics,
                def.BonusGunnery + def.BonusPiloting + def.BonusGuts + def.BonusTactics);

        public static long Expenses(Company company) =>
            CompanyEconomy.PeriodExpenses(company.Mechs.Count(m => m.State == CompanyMechState.Active), Salaries(company));

        public static int DaysToPayday(Company company) => CompanyEconomy.PeriodLength - company.Day % CompanyEconomy.PeriodLength;

        /// <summary>Time passes: the mech lab works, the injured heal, and pay day comes every 30 days.</summary>
        public static void PassDays(Company company, int days)
        {
            for (int i = 0; i < days; i++)
            {
                company.Day++;
                if (company.MechLab.Count > 0)
                {
                    var order = company.MechLab[0];
                    order.TechPointsRemaining -= company.MechTechSkill;
                    if (order.TechPointsRemaining <= 0)
                    {
                        company.MechLab.RemoveAt(0);
                        var mech = company.Mech(order.MechUid);
                        if (mech != null && order.Result != null)
                        {
                            mech.MechDefJson = order.Result;
                            company.Note($"Done: {order.Description}");
                        }
                    }
                }
                foreach (var pilot in company.Pilots.Where(p => p.State == CompanyPilotState.Active && p.HealRemaining > 0))
                {
                    pilot.HealRemaining -= company.MedTechSkill;
                    if (pilot.HealRemaining <= 0)
                    {
                        pilot.HealRemaining = 0;
                        pilot.PilotDefJson = Healed(CompanyDefs.EditablePilot(pilot)).ToJSON();
                        company.Note($"{CompanyDefs.PilotName(CompanyDefs.Pilot(pilot))} is fit for duty");
                    }
                }
                if (company.Day % CompanyEconomy.PeriodLength == 0)
                {
                    long expenses = Expenses(company);
                    company.Funds -= expenses;
                    company.Note($"Monthly costs: {expenses:N0} C-bills (ship, mechs, salaries)");
                }
            }
        }

        private static PilotDef Healed(PilotDef def)
        {
            var healed = new PilotDef(def, def.ExperienceSpent, def.ExperienceUnspent, 0, false, def.LifetimeInjuries,
                def.MechKills, def.OtherKills, def.PilotTags);
            healed.SetTimeoutTime(0);
            return healed;
        }

        public static string StartRepair(Company company, CompanyMech mech)
        {
            if (company.InMechLab(mech.Uid))
            {
                return "Already in the mech lab.";
            }
            var plan = CompanyDefs.PlanRepair(company, mech);
            if (plan == null)
            {
                return "Mech data is still loading; try again in a moment.";
            }
            if (plan.Lines.Count == 0)
            {
                return "Nothing to repair.";
            }
            if (company.Funds < plan.CBills)
            {
                return $"Repairs cost {plan.CBills:N0} C-bills.";
            }
            if (plan.Spares.Any(id => CompanyInventory.Undamaged(company, id) < plan.Spares.Count(s => s == id)))
            {
                return "The spare parts changed; try again.";
            }
            foreach (string id in plan.Spares)
            {
                CompanyInventory.Take(company, id, false);
            }
            company.Funds -= plan.CBills;
            int points = Math.Max(1, plan.TechPoints);
            string name = CompanyDefs.MechName(CompanyDefs.Mech(mech));
            company.MechLab.Add(new WorkOrder
            {
                MechUid = mech.Uid,
                Description = $"Repair {name}: {string.Join(", ", plan.Lines)}",
                TechPoints = points,
                TechPointsRemaining = points,
                CBills = plan.CBills,
                Result = plan.RepairedJson
            });
            company.Note($"Repairs on {name} started: {plan.CBills:N0} C-bills, {points} tech points");
            Save();
            return null;
        }

        public static string Hire(Company company, PilotDef stock)
        {
            if (company.Pilots.Any(p => p.State == CompanyPilotState.Active && CompanyDefs.Pilot(p).Description.Id == stock.Description.Id))
            {
                return "Already on the roster.";
            }
            int cost = CompanyEconomy.HiringCost(stock.BaseGunnery + stock.BasePiloting + stock.BaseGuts + stock.BaseTactics);
            if (company.Funds < cost)
            {
                return $"Hiring costs {cost:N0} C-bills.";
            }
            company.Funds -= cost;
            var pilot = CompanyDefs.AdoptPilot(stock, company.Day);
            company.Pilots.Add(pilot);
            company.Note($"Hired {CompanyDefs.PilotName(stock)} for {cost:N0} C-bills");
            Save();
            return null;
        }

        public static void Dismiss(Company company, CompanyPilot pilot)
        {
            company.Pilots.Remove(pilot);
            company.Lance.RemoveAll(s => s.PilotUid == pilot.Uid);
            company.Note($"{CompanyDefs.PilotName(CompanyDefs.Pilot(pilot))} left the company");
            Save();
        }
    }
}
