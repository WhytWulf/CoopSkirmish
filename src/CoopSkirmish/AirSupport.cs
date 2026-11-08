using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using Harmony;
using UnityEngine;

namespace CoopSkirmish
{
    internal enum AirMission
    {
        Recon,
        Bombing
    }

    /// <summary>
    /// Aerospace support for human lances (spec/15). A call travels as the game's own networked
    /// MechMortarInvocation with a mod ability id, so it reaches every client in turn order and
    /// runs there: uses, recon marks and bomb targets are all derived from synced data.
    /// </summary>
    internal static class AirSupport
    {
        public const string AbilityPrefix = "CoopAir:";
        public const int ReconUses = 2;
        public const int BombingUses = 1;
        public const float ReconRadius = 360f;
        public const float BombLineSpacing = 30f;
        public const int BombImpacts = 5;
        public const float BlastRadius = 30f;
        public const float BombScatter = 12f;
        public const float MaxBombRange = 720f;
        public const int BombDamagePerLocation = 6;
        public const int BombHeat = 8;
        public const int BombStability = 10;

        private class Mark
        {
            public string CallerTeam;
            public int ExpiresAfterRound;
        }

        private static CombatGameState combat;
        private static readonly Dictionary<string, int> used = new Dictionary<string, int>();
        private static readonly Dictionary<string, Mark> marks = new Dictionary<string, Mark>();

        public static int Uses(AirMission mission) => mission == AirMission.Recon ? ReconUses : BombingUses;

        public static string Label(AirMission mission) => mission == AirMission.Recon ? "Recon flyover" : "Carpet bombing";

        public static int Remaining(CombatGameState current, string teamGuid, AirMission mission)
        {
            Track(current);
            used.TryGetValue(Key(teamGuid, mission), out int count);
            return Math.Max(0, Uses(mission) - count);
        }

        /// <summary>Send a call from the local player's selected mech.</summary>
        public static bool Call(AbstractActor caller, AirMission mission, Vector3 center, Vector3 direction, out string error)
        {
            error = null;
            if (caller?.Combat == null || caller.team == null)
            {
                error = "No mech selected.";
                return false;
            }
            if (Remaining(caller.Combat, caller.team.GUID, mission) <= 0)
            {
                error = $"No {Label(mission).ToLower()} left this mission.";
                return false;
            }
            if (mission == AirMission.Bombing && Flat(center - caller.CurrentPosition).magnitude > MaxBombRange)
            {
                error = $"Bombing target must be within {MaxBombRange:0} m of the calling mech.";
                return false;
            }
            try
            {
                var invocation = BuildInvocation(caller.GUID, mission, center, direction);
                caller.Combat.MessageCenter.PublishMessage(invocation);
                Log.Info($"Air support: {mission} called by {caller.DisplayName} at {center}");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                error = "The call could not be sent; see the mod log.";
                return false;
            }
        }

        private static readonly System.Random Seeds = new System.Random();

        /// <summary>
        /// A MechMortarInvocation carrying a mod call. Built through its private constructor, then
        /// given what the public base constructor would set: a seed every client receives and a
        /// unique id.
        /// </summary>
        public static MechMortarInvocation BuildInvocation(string callerGuid, AirMission mission, Vector3 center, Vector3 direction) =>
            BuildModInvocation(callerGuid, AbilityPrefix + mission, new List<Vector3> { center, center + Flat(direction).normalized });

        /// <summary>Any mod command that must run on every machine in turn order (air support, drop takeover).</summary>
        public static MechMortarInvocation BuildModInvocation(string sourceGuid, string abilityId, List<Vector3> positions)
        {
            var invocation = (MechMortarInvocation)Activator.CreateInstance(typeof(MechMortarInvocation), true);
            var t = Traverse.Create(invocation);
            t.Property("SourceGUID").SetValue(sourceGuid);
            t.Property("TargetGUIDs").SetValue(new List<string>());
            t.Property("TargetPositions").SetValue(positions ?? new List<Vector3>());
            t.Property("ReferenceWeaponGUID").SetValue("");
            t.Property("ReferenceAbilityID").SetValue(abilityId);
            var baseType = Traverse.Create(typeof(InvocationMessage));
            int next = baseType.Field("id").GetValue<int>();
            baseType.Field("id").SetValue(next + 1);
            // These setters are private to InvocationMessage, so they are reached through it.
            AccessTools.Property(typeof(InvocationMessage), "RandomSeed").SetValue(invocation, Seeds.Next(0, 99999), null);
            AccessTools.Property(typeof(InvocationMessage), "InvocationID")
                .SetValue(invocation, $"{baseType.Field("machineID").GetValue()}.{next}", null);
            return invocation;
        }

        /// <summary>Runs on every client when the call arrives. Returns false if the call is not ours.</summary>
        public static bool TryInvoke(MechMortarInvocation invocation, CombatGameState current, out bool result)
        {
            result = false;
            string id = invocation.ReferenceAbilityID;
            if (id == null || !id.StartsWith(AbilityPrefix))
            {
                return false;
            }
            Track(current);
            var caller = current.FindActorByGUID(invocation.SourceGUID);
            if (caller?.team == null || invocation.TargetPositions == null || invocation.TargetPositions.Count < 2
                || !Enum.IsDefined(typeof(AirMission), id.Substring(AbilityPrefix.Length)))
            {
                Log.Error($"Air support call {id} from {invocation.SourceGUID} is malformed; ignored");
                return true;
            }
            var mission = (AirMission)Enum.Parse(typeof(AirMission), id.Substring(AbilityPrefix.Length));
            if (Remaining(current, caller.team.GUID, mission) <= 0)
            {
                Log.Error($"Air support {mission} from {caller.DisplayName} refused: none left");
                return true;
            }
            used.TryGetValue(Key(caller.team.GUID, mission), out int count);
            used[Key(caller.team.GUID, mission)] = count + 1;
            Vector3 center = invocation.TargetPositions[0];
            Vector3 direction = Flat(invocation.TargetPositions[1] - center).normalized;
            if (direction == Vector3.zero)
            {
                direction = Vector3.forward;
            }
            IStackSequence sequence = mission == AirMission.Recon
                ? Recon(current, caller, center)
                : Bombing(current, caller, center, direction, invocation.RandomSeed);
            AccessTools.Method(typeof(InvocationMessage), "PublishStackSequence")
                .Invoke(invocation, new object[] { current.MessageCenter, sequence, invocation });
            result = true;
            return true;
        }

        private static IStackSequence Recon(CombatGameState current, AbstractActor caller, Vector3 center)
        {
            int expires = current.TurnDirector.CurrentRound + 1;
            int spotted = 0;
            foreach (var target in current.AllActors.Where(a => !a.IsDead && a.team != null
                         && current.HostilityMatrix.IsEnemy(caller.team.GUID, a.team.GUID)
                         && Flat(a.CurrentPosition - center).magnitude <= ReconRadius))
            {
                marks[target.GUID] = new Mark { CallerTeam = caller.team.GUID, ExpiresAfterRound = expires };
                current.MessageCenter.PublishMessage(new FloatieMessage(caller.GUID, target.GUID, "SPOTTED FROM THE AIR",
                    FloatieMessage.MessageNature.Debuff));
                spotted++;
            }
            RefreshVisibility(current);
            current.MessageCenter.PublishMessage(new FloatieMessage(caller.GUID, caller.GUID,
                spotted == 0 ? "RECON: NO CONTACTS" : $"RECON: {spotted} CONTACT{(spotted == 1 ? "" : "S")}",
                FloatieMessage.MessageNature.Buff));
            Log.Info($"Air support recon by {caller.DisplayName}: {spotted} contacts until the end of round {expires}");
            return new ArtilleryObjectiveSequence(current, new List<Vector3> { Ground(current, center) }, ArtilleryVFXType.None,
                new List<ICombatant>(), 0f, 0, 0, TerrainMaskFlags.None);
        }

        private static IStackSequence Bombing(CombatGameState current, AbstractActor caller, Vector3 center, Vector3 direction, int seed)
        {
            var random = new System.Random(seed);
            var impacts = new List<Vector3>();
            for (int i = 0; i < BombImpacts; i++)
            {
                float along = (i - (BombImpacts - 1) / 2f) * BombLineSpacing;
                var scatter = new Vector3((float)(random.NextDouble() * 2 - 1), 0f, (float)(random.NextDouble() * 2 - 1)) * BombScatter;
                impacts.Add(Ground(current, center + direction * along + scatter));
            }
            // A unit inside several blasts is listed once per blast; the sequence hits it each time.
            var targets = new List<ICombatant>();
            foreach (var impact in impacts)
            {
                foreach (var actor in current.AllActors)
                {
                    if (!actor.IsDead && Flat(actor.CurrentPosition - impact).magnitude <= BlastRadius)
                    {
                        targets.Add(actor);
                        CombatLog.Attacked(actor, caller);
                    }
                }
            }
            current.MessageCenter.PublishMessage(new FloatieMessage(caller.GUID, caller.GUID, "BOMBERS INBOUND",
                FloatieMessage.MessageNature.Buff));
            Log.Info($"Air support bombing by {caller.DisplayName}: {impacts.Count} impacts, {targets.Count} hits");
            return new ArtilleryObjectiveSequence(current, impacts, ArtilleryVFXType.ArtilleryShellBarrage, targets,
                BombDamagePerLocation, BombHeat, BombStability, TerrainMaskFlags.None);
        }

        /// <summary>Recon marks raise what the caller's side sees of a target to a full sensor contact.</summary>
        public static bool Spotted(AbstractActor source, ICombatant target)
        {
            if (source?.team == null || target == null || marks.Count == 0 || source.Combat != combat
                || !marks.TryGetValue(target.GUID, out var mark))
            {
                return false;
            }
            return combat.TurnDirector.CurrentRound <= mark.ExpiresAfterRound
                   && (source.team.GUID == mark.CallerTeam || combat.HostilityMatrix.IsFriendly(source.team.GUID, mark.CallerTeam));
        }

        public static void OnRoundBegin(CombatGameState current)
        {
            if (current != combat || marks.Count == 0)
            {
                return;
            }
            var expired = marks.Where(m => m.Value.ExpiresAfterRound < current.TurnDirector.CurrentRound).Select(m => m.Key).ToList();
            foreach (string guid in expired)
            {
                marks.Remove(guid);
            }
            if (expired.Count > 0)
            {
                RefreshVisibility(current);
            }
        }

        private static void RefreshVisibility(CombatGameState current)
        {
            var everyone = current.GetAllImporantCombatants();
            foreach (var actor in current.AllActors.Where(a => !a.IsDead))
            {
                actor.UpdateVisibilityCache(everyone);
            }
        }

        private static void Track(CombatGameState current)
        {
            if (current != null && current != combat)
            {
                combat = current;
                used.Clear();
                marks.Clear();
            }
        }

        public static Vector3 Ground(CombatGameState current, Vector3 point)
        {
            float height = current?.MapMetaData?.GetLerpedHeightAt(point) ?? point.y;
            return new Vector3(point.x, height, point.z);
        }

        public static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        private static string Key(string team, AirMission mission) => team + "|" + mission;
    }
}
