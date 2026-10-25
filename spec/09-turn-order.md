# 09 — Turn order (for the turn-order panel)

Behaviour observed in `BattleTech.TurnDirector`, `BattleTech.Team` and
`BattleTech.AbstractActor`, described for a read-only display. Nothing here
changes game state.

## Rounds and phases

- A round is a sequence of phases. `TurnDirector.CurrentPhase` runs from
  `FirstPhase` to `LastPhase` in steps of `PhaseIncrement` (+1 or -1, by which
  bound is larger). `CurrentRound` counts rounds.
- A unit acts in the phase equal to its `AbstractActor.Initiative`. A unit is
  available in a phase when it has not activated this round
  (`HasActivatedThisRound` false), its initiative equals that phase or it has
  already begun activating (`HasBegunActivation`), and it is neither dead nor
  flagged for death. `IsAvailableOnPhase(int)` answers this.
- Reserving moves a unit's initiative to a later phase, so any prediction must
  be recomputed whenever state changes.

## Whose turn

- `TurnDirector.TurnActors` is an ordered list of turn actors. Teams are turn
  actors; other actors there have no units. `ActiveTurnActorIndex` and
  `ActiveTurnActor` name the actor whose activation is in progress.
- When an activation ends, the director looks at the actors after the active
  index, wrapping around, and activates the first one with any unit available
  in the current phase. If none has one, the phase ends and the next phase
  begins. The index is **not** reset between phases or rounds. At the start of
  the encounter it is set to the last actor, so the first actor in the list
  goes first.
- **Interleaved** mode (`TurnDirector.IsInterleaved`, once any unit has
  contact with an enemy): each human activation moves exactly one unit, and the
  player picks which of their available units it is.
- **Non-interleaved** mode (no contact yet): a human team's activation lasts
  until all its units are done moving, so a team moves all its available units
  in one go.
- AI teams always move one unit per activation, in either mode.
- The unit acting right now is the active team's unit with `HasBegunActivation`
  true and `HasActivatedThisRound` false.

## Useful members

| Need | Member |
|---|---|
| Team's units | `Team.units` (public list) |
| Unit name | `AbstractActor.DisplayName`; pilot `GetPilot()?.Callsign` |
| Local team | `CombatGameState.LocalPlayerTeam`, `Team.IsLocalPlayer` |
| Fog of war | `Team.VisibilityToTarget(ICombatant)` returns `VisibilityLevel`: `None` (0) means unseen, `Blip*` values are a sensor contact, and `LOSFull` (9) is in sight |
| HUD entry point | `BattleTech.UI.CombatHUD.Init(CombatGameState)` |

## Prediction for display

Starting from the current state, step through the rest of the round:

1. For each remaining phase, count each team's available units in it. In the
   current phase, leave out the unit that is acting right now.
2. Visit teams round-robin, starting after the active index. Each visit to a
   team with a count above zero is one activation: one unit when interleaved,
   all of them for a human team when not interleaved. Then reduce that team's count.
3. When no team has units left in the phase, go on to the next phase, keeping
   the round-robin position.

Which unit a team picks is a player or AI choice. For human teams the display
lists the candidates. Units the local team cannot see are shown without
details.
