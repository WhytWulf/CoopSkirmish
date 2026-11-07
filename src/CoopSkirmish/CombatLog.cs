using System.Collections.Generic;
using System.Linq;
using BattleTech;
using Harmony;

namespace CoopSkirmish
{
    /// <summary>One unit or objective structure in the mission, as the report shows it.</summary>
    internal class UnitRecord
    {
        public string Guid;
        public string Name;
        public string Pilot;
        public string Owner;
        public bool Friendly;
        public bool Local;
        public bool IsStructure;
        public float DamageDealt;
        public float DamageTaken;
        public int Kills;
        public int StructuresDestroyed;
        public bool Destroyed;
        public string LastAttacker;
    }

    internal class KillRecord
    {
        public int Round;
        public string Killer;
        public string Victim;
        public string How;
    }

    /// <summary>
    /// Who damaged and destroyed what in the current co-op mission. Each client
    /// records this from its own copy of the combat, so nothing travels over the
    /// network. Kept until the next mission starts so the after-action screen can
    /// show it.
    /// </summary>
    internal static class CombatLog
    {
        private static CombatGameState combat;
        private static readonly Dictionary<string, UnitRecord> units = new Dictionary<string, UnitRecord>();
        private static readonly List<string> order = new List<string>();
        private static readonly List<KillRecord> kills = new List<KillRecord>();

        public static bool HasData => units.Count > 0;

        public static IEnumerable<UnitRecord> Units => order.Select(g => units[g]);

        public static IReadOnlyList<KillRecord> Kills => kills;

        public static UnitRecord Find(string guid) => guid != null && units.TryGetValue(guid, out var record) ? record : null;

        /// <summary>Weapon damage to a mech, vehicle or turret.</summary>
        public static void Damage(AbstractActor target, string attackerGuid, float amount)
        {
            if (!Track(target?.Combat) || amount <= 0f)
            {
                return;
            }
            var victim = Record(target);
            victim.DamageTaken += amount;
            var attacker = Record(combat.FindActorByGUID(attackerGuid));
            if (attacker != null && attacker != victim)
            {
                attacker.DamageDealt += amount;
                victim.LastAttacker = attacker.Guid;
            }
        }

        /// <summary>Damage that doesn't come through a weapon hit, such as a called bombing run.</summary>
        public static void Attacked(AbstractActor target, AbstractActor attacker)
        {
            if (!Track(target?.Combat) || attacker == null)
            {
                return;
            }
            var victim = Record(target);
            var by = Record(attacker);
            if (by != victim)
            {
                victim.LastAttacker = by.Guid;
            }
        }

        /// <summary>A mech, vehicle or turret was just flagged for death.</summary>
        public static void Died(AbstractActor target, DeathMethod method, string attackerGuid)
        {
            if (!Track(target?.Combat) || method == DeathMethod.DespawnedEscaped
                || method == DeathMethod.DespawnedNoMessage)
            {
                return;
            }
            var victim = Record(target);
            victim.Destroyed = true;
            var attacker = Record(combat.FindActorByGUID(attackerGuid));
            if (attacker == null || attacker == victim)
            {
                // Ammo explosions, ejections, falls and bombs credit whoever hurt it last.
                attacker = Find(victim.LastAttacker);
            }
            if (attacker != null)
            {
                attacker.Kills++;
            }
            AddKill(attacker, victim, How(method));
        }

        /// <summary>A building was just flagged for death. Only objective or team buildings are listed.</summary>
        public static void StructureDied(BattleTech.Building building, string attackerGuid)
        {
            if (!Track(building?.Combat))
            {
                return;
            }
            bool objective = Traverse.Create(building).Field("isObjectiveTarget").GetValue<bool>();
            if (!objective && building.team == null)
            {
                return;
            }
            var victim = new UnitRecord
            {
                Guid = building.GUID,
                Name = building.DisplayName,
                Owner = building.team == null ? "" : TeamNames.Of(building.team),
                Friendly = building.team != null && combat.HostilityMatrix.IsLocalPlayerFriendly(building.team.GUID),
                IsStructure = true,
                Destroyed = true
            };
            if (!units.ContainsKey(victim.Guid))
            {
                units[victim.Guid] = victim;
                order.Add(victim.Guid);
            }
            var attacker = Record(combat.FindActorByGUID(attackerGuid));
            if (attacker != null)
            {
                attacker.StructuresDestroyed++;
            }
            AddKill(attacker, units[victim.Guid], "structure destroyed");
        }

        private static void AddKill(UnitRecord attacker, UnitRecord victim, string how)
        {
            kills.Add(new KillRecord
            {
                Round = combat.TurnDirector?.CurrentRound ?? 0,
                Killer = attacker?.Guid,
                Victim = victim.Guid,
                How = how
            });
        }

        // Starts a fresh log when a new co-op mission begins.
        private static bool Track(CombatGameState current)
        {
            if (current == null || !CoopMatch.IsCoop(current))
            {
                return false;
            }
            if (current != combat)
            {
                combat = current;
                units.Clear();
                order.Clear();
                kills.Clear();
            }
            return true;
        }

        private static UnitRecord Record(AbstractActor actor)
        {
            if (actor == null)
            {
                return null;
            }
            if (units.TryGetValue(actor.GUID, out var record))
            {
                return record;
            }
            string name = actor.DisplayName;
            string variant = (actor as Mech)?.MechDef?.Chassis?.VariantName;
            if (!string.IsNullOrEmpty(variant) && !name.Contains(variant))
            {
                name = $"{name} {variant}";
            }
            record = new UnitRecord
            {
                Guid = actor.GUID,
                Name = name,
                Pilot = actor.GetPilot()?.Callsign,
                Owner = TeamNames.Of(actor.team),
                Friendly = actor.team != null && combat.HostilityMatrix.IsLocalPlayerFriendly(actor.team.GUID),
                Local = actor.team != null && actor.team == combat.LocalPlayerTeam
            };
            units[record.Guid] = record;
            order.Add(record.Guid);
            return record;
        }

        private static string How(DeathMethod method)
        {
            switch (method)
            {
                case DeathMethod.HeadDestruction:
                case DeathMethod.CockpitDestroyed:
                    return "cockpit destroyed";
                case DeathMethod.CenterTorsoDestruction:
                    return "centre torso destroyed";
                case DeathMethod.LegDestruction:
                    return "legs destroyed";
                case DeathMethod.AmmoExplosion:
                    return "ammo explosion";
                case DeathMethod.ComponentExplosion:
                    return "component explosion";
                case DeathMethod.EngineDestroyed:
                    return "engine destroyed";
                case DeathMethod.GyroDestroyed:
                    return "gyro destroyed";
                case DeathMethod.PilotKilled:
                    return "pilot killed";
                case DeathMethod.PilotEjection:
                case DeathMethod.PilotEjectionNoMessage:
                case DeathMethod.PilotEjectionActorDisabled:
                    return "pilot ejected";
                case DeathMethod.VehicleLocationDestroyed:
                    return "vehicle destroyed";
                default:
                    return "destroyed";
            }
        }
    }
}
