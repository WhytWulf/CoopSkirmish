# 21 – Campaign map: star map, contracts, negotiation and travel for co-op

Status: design spec, not built. Clean-room: behaviour, type/member names and constants only.

Requested 2026-11-19: a campaign map for missions, similar to single player. It picks the map
and reward and runs contract negotiation before the co-op session starts. It also accounts
for travel time, so players don't normally have to press "wait X days", because travelling
already passes them.

Decided 2026-11-19 (user took every recommendation): **architecture A, a mod-owned star map
and contract generator**, built after native UI steps A and B (spec/22), as the first full
native screen.

## Why not reuse the single-player screens [O]
- `Starmap` (MonoBehaviour) holds a `SimGameState`. `PopulateMap(List<StarSystem>,
  TravelConstantsDef)` builds the node graph without one, but routing, `CurPlanet`,
  `CreateActivePath` and travel all go through the sim. `StarmapRenderer` lives in the SimGame
  scene (`SimGameCameraController.StarmapScreen`). `SGNavigationScreen` and
  `SGContractsWidget` (negotiation) use the sim throughout.
- Rejected: B, a headless `SimGameState` (fragile private state, one company), and C, where
  the host plays a real career and launches co-op from it (bridging to `NetworkGameInstance`,
  `fromSim` contract hooks, and guests' companies left outside it).

## Data we drive it from [O]
- 256 `StarSystemDef`s in `data/starsystem`: `Position`, `ownerID`, `Tags`, `SupportedBiomes`,
  `MapRequiredTags`/`MapExcludedTags`, `FuelingStation`, `JumpDistance` (3–18, mostly 4–6),
  `DefaultDifficulty`/`DifficultyList`, `contractEmployerIDs`/`contractTargetIDs`,
  `TravelRequirements`, shop lists. These are 3025 owners; the era setting (spec/20) still
  governs units, not the map.
- `SimGameConstants.Travel`: DefaultSystemTravelTime 4, DefaultFuelTime 3,
  FuelStationFuelTime 3, MaxJumpDistance 30. `Finances.JumpShipCost` 30,000 per jump.
- MDD: `GetReleasedMapsAndEncountersBySinglePlayerProceduralContractTypeAndTags` (static
  extension) for maps by the system's biomes and tags; `Contract` rows by difficulty.

## Rules (mirroring single player)
- **Routes:** systems within 30 LY are adjacent; shortest route by days.
- **Travel days:** leave the current system (its `JumpDistance`, or 0 if already at the jump
  point) + 3 per intermediate jump + the destination's `JumpDistance`. Example: 5 + 3 + 3 + 6
  = 17 days. 30,000 C-bills per jump.
- **Contracts per system:** up to 7, difficulty = the system's difficulty ±1. Employers and
  targets come from the system's lists, maps from its biomes and tags, and the base value from
  `CompanyEconomy.ContractValue`, rounded to 1,000. Seeded by system + day, so every player
  sees the same list. Contracts expire after a set number of days.
- **Negotiation:** pay, salvage and reputation split (sum ≤ 100 %). Floor pay 10 %, salvage
  potential + 3. Reputation decides which difficulties an employer offers (Loathed −3 up to
  Honored +3).

## Co-op decisions (recommended defaults, accepted 2026-11-19)
1. **Where it lives:** a third lobby mode, "Campaign", next to Single mission and Operation.
   The host opens the map from the lobby; guests see it read-only and follow along.
2. **Location:** the group's location is the host's. Each company save records its own
   current system. A guest joining from elsewhere makes the trip to the host's system first:
   the days pass and the jump costs are charged.
3. **Travel:** when the host travels, the days pass in every player's company on arrival
   (healing, repairs, training, salaries on payday), and each pays their own jump costs.
   The flat `CompanyEconomy.DaysPerMission` = 7 goes away for Campaign mode. A contract in
   the current system costs no travel days. "Pass N days" stays for deliberate waiting.
4. **Contracts:** the host picks one. Guests see it (employer, target, map, difficulty, base
   pay) before readying.
5. **Negotiation is per player:** each player sets their own pay and salvage split for their
   own company. Reputation and MRB-style standing are kept per player in the company save.
6. **Launch:** the chosen contract's map, encounter, mission type, factions and difficulty
   replace the lobby's choices (the existing `CampaignContractBuilder` path). Pay and salvage
   use each player's negotiated split.

## Requested 2026-11-19: more enemy lances
The lobby allows 1 or 2 AI lances. Lance 2 already uses a cloned spawner on the
`TargetsAlly` team. The user would like more, perhaps as a campaign-map option. Bigger
contracts could field 3-4 lances or reinforcement waves. Each extra lance needs its own
spawner and an AI team that is hostile to the players but friendly to the other AI lances.
Investigate this when building the contract generator.

## Build decisions (2026-11-19, the user asked for the recommended options throughout)
- **Systems:** the 256 `starsystemdef_*` files, keeping only `Description.Id == CoreSystemID`
  (the story `_Contested`/`_Flipped` copies share positions). Travel requirement tags are
  ignored. At 30 LY every system is reachable [O: one connected graph].
- **Difficulty:** the system's CAREER entry in `DifficultyList` (1-9). In Campaign mode the
  lobby Difficulty becomes an offset: Green −2, Regular 0, Veteran +1, Elite +2, clamped to 1-10.
- **Routes:** fewest jumps (every jump costs 3 days, fuel station or not), so breadth-first.
  Days = start `JumpDistance` + 3 per jump + destination `JumpDistance`; 0 when staying put.
- **Start:** a company with no location places itself anywhere on the map, once, for free.
  A guest's first campaign lobby places it at the host's system, also for free.
- **Board:** 6 contracts per system, seeded by the system and the 14-day period. The board
  refreshes on arrival and when the period rolls over. Types are Battle, Assassinate, Convoy
  and Destroy Base, on base-game maps whose biome is one of the system's `SupportedBiomes`
  (any map of the type if none match). The employer and target come from the system's lists
  (target ≠ employer). The value is `CompanyEconomy.ContractValue` for the difficulty, rounded
  to 1,000.
- **Sync (host → guests):** hidden messages that the host's in-process server sends straight
  to each player session as `ChatNetworkMessage`s with a marker. They skip the server's chat
  filter, and guests' mods swallow them. They carry the campaign state as JSON (mode,
  location, board, chosen contract) and are sent on every change and to each player who
  joins. Only one invisible character (U+200B) is safe in TMP, so the lobby name can't carry it.
- **Following the host:** whenever the host's location differs from a player's company
  location, that company travels there: the days pass and the jump costs are paid. The same
  rule covers the host's own trips and a guest catching up.
- **Negotiation (per player, in steps of 5 %):** C-bill share c and salvage share s, with
  c + s ≤ 100 %. The rest is reputation. The default 75/25 is today's fixed split. Pay =
  value·c + the 10 % floor. Salvage = potential·s + 3.
- **Reputation (per company, per faction):** points from −100 to 100.
  - A win gives the employer +difficulty × (1 + 2·reputation share) and the target
    −difficulty/2. A loss without good faith gives the employer −difficulty.
  - Standing levels are Loathed ≤ −75, Hated ≤ −50, Disliked ≤ −25, Indifferent, Liked ≥ 25,
    Friendly ≥ 50 and Honored ≥ 75.
  - The host's board skips employers at Hated or below.
  - There is no MRB rating in the first cut.
- **Mission time:** a campaign mission passes no days; travel and waiting do (as in SP). The
  flat 7 days stay for Single mission mode.

## Open questions
- Settled by the build decisions above: the host picks the starting system (free), and the
  board refreshes every 14 days and on arrival.
- Still open: travel contracts (a contract in another system), contract expiry, and contract
  difficulty when the companies differ a lot in strength. The first cut uses the host's system and difficulty.

## Build order (after spec/22 B)
1. Star system loader, adjacency, route and travel-day calculation, with offline checks in
   tools/PatchCheck.
2. Contract generator (seeded) and the company save fields (location, reputation).
3. Lobby "Campaign" mode and sync of location, contract list and chosen contract to guests.
4. Native star-map screen and contract and negotiation panels.
5. Travel passing days, jump costs, and launch through `CampaignContractBuilder`.

## Built: 0.28.0 (2026-11-19), all five steps, untested in game
- `StarMap` (systems, 30 LY adjacency, fewest-jump routes, days and costs) and
  `ContractBoard` (seeded board, `ContractTerms`, `Reputation`) are pure logic, checked
  offline against the shipped data. There are 219 systems; a `_Career` copy replaces its core
  system; every system is reachable; the longest trip from Addasar is 14 jumps, 54 days.
- `CampaignCatalog` loads the systems, map layers (with biome), overrides and reward
  multipliers in game. `CampaignContractBuilder.Apply` takes the chosen contract's layer,
  override, factions and difficulty.
- `Campaign` holds the host state and sends it as marked `ChatNetworkMessage`s to every
  player session (on change, on join, every 10 s). Guests' `ChatMessageHandler` prefix
  swallows them. Guests follow the host's system automatically.
- Company save fields: `SystemId`, `Reputation`, `Contract`. These are set at deploy and used
  by the result (negotiated pay and salvage, reputation, no flat 7 days).
- Lobby: there is a "Mode" setting (Single mission / Campaign) and a STAR MAP button.
  `StarMapWindow` (F9) has Contracts, Travel and Reputation tabs, takes the Company screen's
  place and swaps with it. The plain IMGUI Co-op window has no Mode setting yet.

## 0.28.1 (2026-11-19)
- First test: the mission never loaded. The client launched with no contract override. The
  campaign start record was parsed before its weather suffix was stripped: the game's Harmony
  ignores `[HarmonyPriority]` on a patch class. This had broken every campaign mission since
  spec/19. Fixed: the parser reads a stripped copy, and the priority is on the method.
- The native screens and the lobby panel are drawn at 85 % (`UiScale` in mod.json Settings).
  The Company and Star Map screens start at y 140, below the lobby name header.
