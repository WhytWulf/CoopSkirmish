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
