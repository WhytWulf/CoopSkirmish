using System.Collections.Generic;
using System.Linq;
using System.Text;
using BattleTech;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// In-combat window showing who is acting now and the predicted activations
    /// for the rest of the round (spec/09). Read-only; F7 hides or shows it.
    /// </summary>
    internal sealed class TurnOrderPanel : MonoBehaviour
    {
        private const KeyCode ToggleKey = KeyCode.F7;
        private const int MaxEntries = 8;
        private const float RefreshSeconds = 0.25f;
        private const float BannerSeconds = 3f;
        private const float ReferenceHeight = 1080f;
        private const int WindowId = 0x42544F50;

        private const string LocalColor = "#FFD24A";
        private const string AllyColor = "#8FD3FF";
        private const string EnemyColor = "#FF7A6B";
        private const string MutedColor = "#A0A0A0";

        // Kept across matches for the rest of the game session.
        private static bool shown = true;
        private static Rect window = new Rect(ReferenceHeight * 16f / 9f - 360f, 150f, 340f, 10f);

        private CombatGameState combat;
        private readonly List<string> rows = new List<string>();
        private float nextRefresh;
        private bool wasLocalTurn;
        private float bannerUntil;
        private string bannerText;
        private GUIStyle rowStyle;
        private GUIStyle bannerStyle;

        public void Bind(CombatGameState combatGameState)
        {
            combat = combatGameState;
            rows.Clear();
            wasLocalTurn = false;
            bannerUntil = 0f;
        }

        private void Update()
        {
            if (Input.GetKeyDown(ToggleKey))
            {
                shown = !shown;
            }
            if (combat?.TurnDirector == null || Time.unscaledTime < nextRefresh)
            {
                return;
            }
            nextRefresh = Time.unscaledTime + RefreshSeconds;
            Refresh();
        }

        private void Refresh()
        {
            rows.Clear();
            var director = combat.TurnDirector;
            var local = combat.LocalPlayerTeam;
            if (!director.GameHasBegun || director.IsMissionOver)
            {
                wasLocalTurn = false;
                return;
            }

            var active = director.ActiveTurnActor as Team;
            bool interleaved = director.IsInterleaved;
            bool localTurn = active != null && active == local && active.IsActive;
            if (localTurn && !wasLocalTurn)
            {
                bannerText = interleaved ? $"YOUR TURN — pick a mech (phase {director.CurrentPhase})" : "YOUR TURN — move your lance";
                bannerUntil = Time.unscaledTime + BannerSeconds;
            }
            wasLocalTurn = localTurn;

            // Snapshot every turn actor in director order; non-team actors have no units.
            var teams = new List<Team>();
            var snapshot = new List<TurnTeam<AbstractActor>>();
            AbstractActor acting = null;
            foreach (var actor in director.TurnActors)
            {
                var team = actor as Team;
                var turnTeam = new TurnTeam<AbstractActor>(team is AITeam);
                if (team != null)
                {
                    foreach (var unit in team.units)
                    {
                        if (unit.IsDead || unit.IsFlaggedForDeath || unit.HasActivatedThisRound)
                        {
                            continue;
                        }
                        if (team == active && unit.HasBegunActivation)
                        {
                            acting = unit;
                            continue;
                        }
                        turnTeam.Units.Add(new KeyValuePair<int, AbstractActor>(
                            unit.HasBegunActivation ? director.CurrentPhase : unit.Initiative, unit));
                    }
                }
                teams.Add(team);
                snapshot.Add(turnTeam);
            }

            bool choosing = active != null && active.IsActive && acting == null;
            var predicted = TurnOrder.Predict(snapshot, director.ActiveTurnActorIndex, director.CurrentPhase,
                director.LastPhase, director.PhaseIncrement, interleaved, choosing, MaxEntries);

            rows.Add(Color(MutedColor, $"Round {director.CurrentRound} · Phase {director.CurrentPhase}" +
                                       (interleaved ? string.Empty : " · free movement")));
            if (active != null && active.IsActive)
            {
                string what;
                if (acting != null)
                {
                    what = UnitLabel(acting);
                }
                else if (!interleaved && !(active is AITeam))
                {
                    what = "moving their lance";
                }
                else
                {
                    what = "choosing a mech";
                }
                rows.Add($"<b>NOW</b>  {TeamLabel(active)}: {what}");
            }

            if (predicted.Count > 0 && teams[predicted[0].TeamIndex] == local && !localTurn)
            {
                rows.Add(Color(LocalColor, "<b>You're up next</b>"));
            }

            int shownPhase = director.CurrentPhase;
            int number = 1;
            foreach (var activation in predicted)
            {
                if (activation.Phase != shownPhase)
                {
                    shownPhase = activation.Phase;
                    rows.Add(Color(MutedColor, $"— Phase {shownPhase} —"));
                }
                var team = teams[activation.TeamIndex];
                rows.Add($"{number++}. {TeamLabel(team)}: {CandidatesLabel(team, activation, number == 2)}");
            }
            if (predicted.Count == 0)
            {
                rows.Add(Color(MutedColor, "No more activations this round"));
            }
        }

        private string CandidatesLabel(Team team, TurnActivation<AbstractActor> activation, bool first)
        {
            if (activation.MovesAll)
            {
                return activation.Remaining == 1 ? UnitLabel(activation.Candidates[0]) : $"all {activation.Remaining} mechs";
            }
            if (activation.Candidates.Count == 1)
            {
                return UnitLabel(activation.Candidates[0]);
            }
            // Only the soonest entries list names; later ones would repeat them.
            if (first || activation.Remaining == activation.Candidates.Count)
            {
                return "one of " + string.Join(", ", activation.Candidates.Select(UnitLabel).ToArray());
            }
            return $"one of {activation.Remaining} remaining";
        }

        private string TeamLabel(Team team)
        {
            if (team == null)
            {
                return "?";
            }
            if (team == combat.LocalPlayerTeam)
            {
                return Color(LocalColor, "<b>You</b>");
            }
            bool friendly = combat.HostilityMatrix.IsLocalPlayerFriendly(team.GUID);
            return Color(friendly ? AllyColor : EnemyColor, TeamName(team));
        }

        private static string TeamName(Team team)
        {
            switch (team.GUID)
            {
                case TeamGuids.Target:
                    return "Opposing Force";
                case TeamGuids.TargetsAlly:
                    return "Opposing Force 2";
            }
            for (int slot = 1; slot <= CoopSlots.MaxCoopPlayers; slot++)
            {
                if (CoopSlots.TeamForSlot(slot) == team.GUID)
                {
                    var players = UnityGameInstance.BattleTechGame?.NetworkGameInstance?.ActiveSession?.AllPlayers;
                    var player = players?.FirstOrDefault(p => p.PlayerSlot == slot);
                    if (!string.IsNullOrEmpty(player?.Handle))
                    {
                        return player.Handle;
                    }
                }
            }
            return team.DisplayName;
        }

        // Enemy units the local side cannot see are not named.
        private string UnitLabel(AbstractActor unit)
        {
            var local = combat.LocalPlayerTeam;
            if (local != null && !combat.HostilityMatrix.IsLocalPlayerFriendly(unit.team.GUID))
            {
                var visibility = local.VisibilityToTarget(unit);
                if (visibility == VisibilityLevel.None)
                {
                    return "unknown contact";
                }
                if (visibility != VisibilityLevel.LOSFull)
                {
                    return "sensor contact";
                }
            }
            string callsign = unit.GetPilot()?.Callsign;
            return string.IsNullOrEmpty(callsign) ? unit.DisplayName : $"{unit.DisplayName} ({callsign})";
        }

        private static string Color(string color, string text) => $"<color={color}>{text}</color>";

        private void OnGUI()
        {
            if (!shown || combat == null || rows.Count == 0)
            {
                return;
            }
            if (rowStyle == null)
            {
                rowStyle = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true, fontSize = 14 };
                bannerStyle = new GUIStyle(GUI.skin.box) { richText = true, fontSize = 26, alignment = TextAnchor.MiddleCenter };
            }
            float scale = Screen.height / ReferenceHeight;
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float width = Screen.width / scale;

            window.x = Mathf.Clamp(window.x, 0f, Mathf.Max(0f, width - window.width));
            window.y = Mathf.Clamp(window.y, 0f, ReferenceHeight - 40f);
            window.height = 10f;
            window = GUILayout.Window(WindowId, window, DrawWindow, "Turn order (F7)");

            if (Time.unscaledTime < bannerUntil)
            {
                GUI.Box(new Rect(width / 2f - 300f, 190f, 600f, 54f), Color(LocalColor, bannerText), bannerStyle);
            }
            GUI.matrix = previous;
        }

        private void DrawWindow(int id)
        {
            foreach (string row in rows)
            {
                GUILayout.Label(row, rowStyle);
            }
            GUI.DragWindow();
        }
    }
}
