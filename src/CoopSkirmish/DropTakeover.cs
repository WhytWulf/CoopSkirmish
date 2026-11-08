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
    /// Stage 1 (this): the host ends each of their units' activations with the game's own
    /// replicated "done" command, so they hold position and the match keeps going for everyone.
    /// Stage 2 (planned): an allied AI fights with them.
    /// </summary>
    internal static class DropTakeover
    {
        private const float CommandSpacingSeconds = 0.75f;

        private static CombatGameState combat;
        private static readonly Dictionary<string, string> droppedTeams = new Dictionary<string, string>();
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
            if (!(director?.ActiveTurnActor is Team team) || !IsDropped(team.GUID) || (current.StackManager?.IsAnyOrderActive ?? true))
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

        private static void Track(CombatGameState current)
        {
            if (current != combat)
            {
                combat = current;
                droppedTeams.Clear();
            }
        }
    }
}
