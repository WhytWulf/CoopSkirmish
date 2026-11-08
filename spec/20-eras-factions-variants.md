# 20 – Eras, factions, role presets and more variants (design decisions)

Status: decisions being settled with the user (grilling, 2026-11-09). Not built.

## Requested
- More 'Mech variants and lances.
- More preset loadouts.
- An era selector, so only period units appear (Star League, later the Clans, ComStar and so on).
- Faction and role presets (e.g. Clan Ghost Bear; recon, assault).

## Decisions
1. **Era data:** the game's MechDefs carry no introduction dates, so the mod keeps its own table of intro years for every 'Mech and variant, from BattleTech canon. It covers the base game, the DLC and the Clan pack.
2. **Eras:**

| Era | Years |
|---|---|
| Star League | 2571–2780 |
| Succession Wars | 2781–3049 |
| Clan Invasion | 3050–3061 |
| Civil War / Jihad | 3062–3081 |
| Any era | the current behaviour |

3. **Strictness: (b) strict.** A unit appears only if it was introduced by the era's end year. The host's Clan opposition choice still works in any era, for "what if" games. ComStar is treated as a faction, not an era.
