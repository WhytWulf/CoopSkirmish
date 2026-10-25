# BattleTech Co-op Skirmish (mod)

Adds co-op multiplayer skirmish to BattleTech: 1-4 human players allied against
one or more AI teams of selectable difficulty. Requires an owned copy of the game;
this repository contains no game code or assets.

## Layout

| Path         | Contents                                                        | Committed |
|--------------|-----------------------------------------------------------------|-----------|
| `reference/` | Copied game DLLs, decompiled output, type list (analysis only)  | No        |
| `spec/`      | Behavioural specifications written from the analysis            | Yes       |
| `src/`       | The mod, written from `spec/` only                              | Yes       |
| `tools/`     | Analysis helpers (decompile per type)                           | Yes       |

## Clean-room rules

1. Analysis reads `reference/` and writes behaviour, in its own words, to `spec/`.
   Specs may name types, members, enum values, constants and GUIDs, which are
   needed for interoperability, but never contain decompiled method bodies.
2. Implementation in `src/` is written from `spec/` and public type/member
   signatures only. No code is copied from `reference/`.
3. `reference/` is git-ignored and is never redistributed.

## Status

Milestone 1 (1-2 humans co-op vs AI) is implemented but not yet play-tested.
Milestone 2 (3-4 humans) is not started.

## Install and play

1. `tools/install.sh` builds the mod and copies it to
   `Documents\My Games\BattleTech\mods\CoopSkirmish`.
2. In game: Main Menu > Mods > enable mods > Save, then restart the game.
3. Every player needs the mod. The game's join check does not compare mods, so
   a player without it can still join and the match will desync.
4. Multiplayer > Skirmish > create a lobby. The host gets a **Co-op vs AI** panel:
   - turn co-op on;
   - pick 1-2 AI lances, a difficulty (Green, Regular, Veteran or Elite) and the
     AI lance budget.

   The host can start alone or wait for a second player. Guests see the
   settings as a chat message.

Logs go to `mods/CoopSkirmish/CoopSkirmish.log`; the game's loader log is
`mods/modloader.log`.

## How it works

| Area | Behaviour | Spec |
|---|---|---|
| AI authority | Only the host plans AI turns; the resulting orders replicate like a human player's | 03 |
| Match start | The host's server allows a solo start and adds the AI lances to the contract | 06 |
| Teams | The AI uses the Target team (and Targets-Ally for lance 2), with an 11x11 co-op hostility table | 02, 05 |
| Spawns | The AI takes Player 2's start; a human Player 2 gets a copy of Player 1's spawner next to it | 05 |
| Win/loss | Win when every AI unit is destroyed; loss when every human unit is destroyed | 05 |
| Turn sync | The server's turn barrier waits for the connected player count instead of a fixed 2 | 01 |

`tools/PatchCheck` applies every patch against the game's DLLs outside the game,
which verifies that all target methods resolve.

## Known limitations (M1)

- Spawn placement checks map bounds, impassable terrain and deep water at each
  spawn point, but not slopes or buildings.
- The after-action report lists at most 4 AI mechs. In versus-style screens the
  ally can show up as the "opponent".
- If the host disconnects, the match ends (vanilla behaviour); AI authority
  does not migrate.
