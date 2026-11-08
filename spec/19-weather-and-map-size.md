# 19 – Weather and larger battle maps (design decisions)

Status: decisions settled with the user (grilling, 2026-11-09). Built in 0.16.0; not yet play-tested. Procedural maps: declined for now (option a); a research spike may follow later.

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

## Moods [O MetadataDatabase]
- `Contract.GetMood` picks a random mood among those whose tags match the biome's required tags. The multiplayer server copies the lobby's mood into `contract.mapMood`, and combat reads `ActiveContract.mapMood`.
- Supported moods per biome include:
  - **Arctic** (polar/tundra): Day/Night/Sunset × Foggy/Frozen.
  - **Arid** (desert/badlands): Day/Night/Sunset/Twilight Clear, DayWindy, Night/SunsetFoggy.
  - **Verdant** (highlands/lowlands/coastal): AfternoonCloudy, …Foggy, DayRainy, DayWindy.
  - **Jungle:** AfternoonMonsoon, DayMisty, NightMisty, SunsetFoggy.
  - **Urban:** DaySmoggy, NightFoggy, Overcast.
  - **Martian:** AfternoonDusty, Night, Sunset.
  - **Lunar:** Night, Sunset.

## Implementation (0.16.0)
- **Host choice:** the Co-op window has Weather (Random, Clear, Extreme heat, Dust storm, Blizzard, Heavy rain, Night fog), a Severe box and Battle area (Normal, Large ×1.5, Huge ×2). The lobby chat summary includes them.
- **Resolving:** when the StartGame messages are built, the host resolves Random (`MatchConditions.Roll`):
  - Clear 40% of the time; otherwise one of the conditions suited to the biome.
  - No weather on lunar maps; no snow or rain on desert maps; no heat or dust on ice.
  - The Severe box applies to Random too.

  It also picks the biome mood whose name best fits, by keyword (`PickMood`; for example "Frozen" for a blizzard, "Rainy" or "Monsoon" for rain). The result is appended to the start record as `~wx:<weather>:<severe>:<size>:<mood>`.
- **Every machine:** a first-priority `LaunchContract` prefix strips the suffix, sets `MatchConditions.Current` and sets `contract.mapMood`. The campaign and skirmish parsers then see the old record.
- **Heat:** `MapMetaData.TrackLoadedMaskDef` swaps the biome mask for a weathered copy (via JSON clone). The copy has heat sinks = biome × weather (minimum 40%), heat per turn added, and the weather named in the description. The HUD's terrain indicator shows it.
- **Sight and sensors:** postfixes on `LineOfSight.GetSpotterRange` (minimum 15%) and `GetSensorRange`. The mask's `visibilityMultiplier` was not used, because it only applies to rays low through a cell (canopy), not to range.
- **Accuracy:** `ToHit.GetRangeModifierForDist` adds the penalty at medium range and beyond. The attack preview and the AI see it too.
- **Battle area:**
  - The `RebuildEncounterBoundaryRectList` prefix widens each `EncounterBoundaryRectGameLogic` once: width = max(designed, min(designed × scale, 2 × (limit − |centre|))), where limit = 1024 − 50 (map edge band) − 50 m. The cached boundary texture is reset.
  - **Precedent:** MissionControl's extended boundaries.
- **Spawns (skirmish and SimpleBattle only):** in the `EncounterLayerData.ContractInitialize` prefix, each lance spawner moves outward from the designed centre by (scale − 1)/2 of its offset. If any unit point would be out of the area (40 m margin), in deep water, impassable or on the map boundary, it steps back toward the designed spot in tenths. Unit points are then dropped to the terrain height. Objective missions keep their designed spawns, because routes and bases are laid out around them.
- **Cleared** on `OnCombatGameDestroyed`.
- **PatchCheck:**
  - start-record round trip (skirmish and campaign);
  - unresolved Random refused;
  - caps;
  - Random by biome (500 rolls each);
  - mood picks;
  - widening maths.

## Risks to watch in play
- **Spawns:** whether every machine runs `EncounterLayerData.ContractInitialize` with the same result. If guests see units in different places, spawns must be moved only on the host, or before the scene is serialized.
- **Map edges:** maps with rough or empty terrain at Huge go on the cap list.
- **Weather visuals:** limited to each biome's mood presets. Weather on a map with no fitting mood keeps the contract's mood.
