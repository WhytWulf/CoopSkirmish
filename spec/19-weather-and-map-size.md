# 19 – Weather and larger battle maps (design decisions)

Status: decisions being settled with the user (grilling, 2026-11-09). Not built.

Evidence tags: **[O]** observed in decompiled code (`reference/`) or the shipped data manifest. **[I]** inferred.

## Weather: decisions
1. **Who picks:** the host picks a condition per mission in the Co-op window, or **Random**. Random rolls one that suits the map's biome, so blizzards only appear on snow maps.
2. **Strength:** tactical by default, with **Severe** variants as separate choices.
3. **Stacking:** weather stacks on the map's own biome effect, with caps:
   - heat-sink efficiency never below −60%;
   - sight range never below 15%.
4. **Conditions** (starting numbers, to be tuned in play):

| Condition | Biomes for Random | Tactical | Severe |
|---|---|---|---|
| Clear | any | none | — |
| Extreme heat | desert, badlands, Martian | heat sinks −25%, +3 heat/turn | −40%, +6 heat/turn |
| Dust storm | desert, badlands, Martian | sight −40%, sensors −25%, +1 to be hit at range | sight −70%, sensors −50%, +2 |
| Blizzard | polar, tundra, highlands | sight −50%, sensors −30%, heat sinks +15% | white-out: sight −80%, sensors −60%, +2 |
| Heavy rain / monsoon | lowland, jungle | sight −30%, sensors −15% | sight −55%, sensors −35%, +1 |
| Night fog | most | sight −35% | sight −60% |

## Weather: findings
- **The stats exist.** `DesignMaskDef` already holds every stat the weather needs [O]:
  - `visibilityMultiplier`, `sensorRangeMultiplier` and `signatureMultiplier`;
  - `toHitFromModifier`;
  - `heatSinkMultiplier` and `heatPerTurn`;
  - `stabilityDamageMultiplier`;
  - per-type damage multipliers.
- **Where the effects are read** [O]:
  - **Map-wide:** each map has one biome mask (`MapMetaData.biomeDesignMask`, named by its `Biome`). Heat sinking, heat per turn and weapon damage read it.
  - **Per cell:** `MapMetaData.GetDesignMask(priorityTerrainMask)` returns the cell's own mask for water, deep water, forest, rough, road and custom cells, and the biome mask otherwise. Sight, sensors and to-hit come from that cell mask.
- **So:** weather has to be folded into the biome mask **and** into every per-cell mask (`designMaskDefs`). Each machine builds combined clones at map load from the host's choice. The choice is sent in the match start record, like the difficulty, so every machine computes identical values.
- **Shipped biome masks** [O manifest]: BadlandsParched, DesertParched, HighlandsFall/Spring, LowlandsCoastal/Fall/Spring, LunarVacuum, MartianVacuum, PolarFrozen, TundraFrozen, JungleTropical and UrbanHighTech.
- **Visual presets ("moods")** suited to weather [O manifest]:
  - **Blizzard:** ArcticDay/Night/SunsetFoggy and …Frozen.
  - **Dust storm:** AridDayWindy, MartianAfternoonDusty and MartianSunsetDusty.
  - **Rain:** VerdantDayRainy and JungleAfternoonMonsoon.
  - **Fog:** the *Foggy variants.

  Visuals are limited to what these presets show for each biome. How a mood is chosen per contract is still to be traced.

## Larger maps: findings
- **The play area is one rectangle.** It comes from `EncounterBoundaryRectGameLogic` (`width`, `height` around a centre; the class default is 400 m), under `EncounterBoundaryChunkGameLogic` [O]. Terrain data covers about ±1024 m [O, MapMetaData bounds used in spec/15].
- **So:** a larger play area means widening that rectangle at load, clamped to the terrain with a margin.

## Larger maps: decisions
- **Presets:** Normal (as designed), Large (×1.5) and Huge (×2, clamped about 100 m inside the terrain edge).
- **Spawns:** pushed apart from the centre by **half** the extra size, then snapped to valid ground nearby.
- **Edges:** maps with rough or empty edges are capped at Large, using a list kept from play-test reports.

## Open questions
- How a contract's mood is chosen (needed for weather visuals).
