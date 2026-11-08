using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Common.Models;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// What happens to a player's units after they drop out of a co-op match (spec/18 decision 9).
    /// The host sends one takeover command, at a moment when the dropped team is not mid-turn;
    /// every machine then moves those units into a new lance on the allied AI team
    /// (EmployersAlly, else Employer), and the host's AI fights with them. Until then, or if no
    /// allied AI team exists, the host ends their activations with the game's own replicated
    /// "done" command so they hold position and the match keeps going.
    /// </summary>
    internal static class DropTakeover
    {
        private const float CommandSpacingSeconds = 0.75f;
        public const string TakeoverAbility = "CoopNet:Takeover";

        private static CombatGameState combat;
        private static readonly Dictionary<string, string> droppedTeams = new Dictionary<string, string>();
        private static readonly HashSet<string> takeoverSent = new HashSet<string>();
        private static float nextCommand;

        public static bool IsDropped(string teamGuid) => teamGuid != null && droppedTeams.ContainsKey(teamGuid);

        /// <summary>Runs on every machine when the leave message arrives.</summary>
        public static void OnPlayerLeft(CombatGameState current, NetworkPlayerInfo player)
        {
            Track(current);
            if (player == null)
            {
                return;
            }
            string team = CoopSlots.TeamForSlot(player.PlayerSlot);
            if (string.IsNullOrEmpty(team))
            {
                NetLog.Event($"Combat: no team found for {player.Handle} (slot {player.PlayerSlot})");
                return;
            }
            droppedTeams[team] = player.Handle;
            int units = current.AllActors.Count(a => a.team?.GUID == team && !a.IsDead);
            NetLog.Event($"Combat: {player.Handle}'s {units} unit(s) on team {team} now hold position each turn");
            var first = current.AllActors.FirstOrDefault(a => a.team?.GUID == team && !a.IsDead);
            if (first != null)
            {
                current.MessageCenter.PublishMessage(new FloatieMessage(first.GUID, first.GUID,
                    $"{player.Handle.ToUpper()} LOST CONNECTION: UNITS HOLD POSITION", FloatieMessage.MessageNature.Debuff));
            }
        }

        /// <summary>Host only: when a dropped team is the active turn actor, end its units' turns one by one.</summary>
        public static void Tick(CombatGameState current)
        {
            if (current == null || current != combat || droppedTeams.Count == 0 || Time.unscaledTime < nextCommand)
            {
                return;
            }
            var session = UnityGameInstance.BattleTechGame?.NetworkGameInstance?.ActiveSession;
            if (session == null || !session.IsHost)
            {
                return;
            }
            var director = current.TurnDirector;
            if (director == null || (current.StackManager?.IsAnyOrderActive ?? true))
            {
                return;
            }
            var active = director.ActiveTurnActor as Team;
            if (AlliedAi(current) != null)
            {
                // Hand over any dropped team that is not mid-turn.
                foreach (var pair in droppedTeams)
                {
                    if (takeoverSent.Contains(pair.Key) || (active != null && active.GUID == pair.Key))
                    {
                        continue;
                    }
                    var source = current.AllActors.FirstOrDefault(a => a.team?.GUID == pair.Key && !a.IsDead);
                    if (source == null)
                    {
                        continue;
                    }
                    takeoverSent.Add(pair.Key);
                    nextCommand = Time.unscaledTime + CommandSpacingSeconds;
                    current.MessageCenter.PublishMessage(AirSupport.BuildModInvocation(source.GUID, TakeoverAbility, null));
                    NetLog.Event($"Combat: host hands {pair.Value}'s units to the allied AI");
                    return;
                }
            }
            if (!(active is Team team) || !IsDropped(team.GUID))
            {
                return;
            }
            var unit = team.units?.FirstOrDefault(u => !u.IsDead && !u.HasActivatedThisRound);
            if (unit == null)
            {
                return;
            }
            nextCommand = Time.unscaledTime + CommandSpacingSeconds;
            try
            {
                current.MessageCenter.PublishMessage(new ReserveActorInvocation(unit, ReserveActorAction.DONE, director.CurrentRound));
                Log.Info($"Dropped player {droppedTeams[team.GUID]}: {unit.DisplayName} holds position (round {director.CurrentRound})");
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }

        /// <summary>Runs on every machine when the takeover command arrives. False if the command is not ours.</summary>
        public static bool TryInvoke(MechMortarInvocation invocation, CombatGameState current, out bool result)
        {
            result = false;
            if (invocation.ReferenceAbilityID != TakeoverAbility)
            {
                return false;
            }
            Track(current);
            var source = current.FindActorByGUID(invocation.SourceGUID);
            var dropped = source?.team;
            var ally = AlliedAi(current);
            if (dropped == null || ally == null || dropped == ally)
            {
                NetLog.Event($"Combat: takeover for {invocation.SourceGUID} could not run (team {dropped?.GUID ?? "?"}, allied AI {(ally == null ? "missing" : ally.GUID)})");
                return true;
            }
            string owner = droppedTeams.TryGetValue(dropped.GUID, out var handle) ? handle : dropped.DisplayName;
            var lance = new Lance(ally) { lanceGuid = "coop-takeover-" + dropped.GUID };
            current.ItemRegistry.AddItem(lance);
            ally.lances.Add(lance);
            lance.BehaviorVariables.SetVariable(BehaviorVariableName.Bool_Alerted, new BehaviorVariableValue(true));
            var units = dropped.units.Where(u => !u.IsDead).ToList();
            foreach (var unit in units)
            {
                dropped.RemoveUnit(unit);
                unit.RemoveFromLance();
                ally.AddUnit(unit);
                if (ally.ThinksOnThisMachine)
                {
                    unit.BehaviorTree = BehaviorTreeFactory.MakeBehaviorTree(current.BattleTechGame, unit, BehaviorTreeIDEnum.CoreAITree);
                }
                lance.AddUnitGUID(unit.GUID);
                unit.AddToLance(lance);
            }
            droppedTeams.Remove(dropped.GUID);
            NetLog.Event($"Combat: the allied AI ({ally.DisplayName}) now commands {owner}'s {units.Count} unit(s){(ally.ThinksOnThisMachine ? "; it thinks on this machine" : "")}");
            if (units.Count > 0)
            {
                current.MessageCenter.PublishMessage(new FloatieMessage(units[0].GUID, units[0].GUID,
                    $"AI TAKES COMMAND OF {owner.ToUpper()}'S UNITS", FloatieMessage.MessageNature.Buff));
            }
            result = true;
            return true;
        }

        private static AITeam AlliedAi(CombatGameState current)
        {
            foreach (string guid in new[] { TeamGuids.EmployersAlly, TeamGuids.Employer })
            {
                try
                {
                    if (current.TurnDirector.GetTurnActorByUniqueId(guid) is AITeam team)
                    {
                        return team;
                    }
                }
                catch (Exception)
                {
                    // Not in this contract.
                }
            }
            return null;
        }

        private static void Track(CombatGameState current)
        {
            if (current != combat)
            {
                combat = current;
                droppedTeams.Clear();
                takeoverSent.Clear();
            }
        }
    }
}
