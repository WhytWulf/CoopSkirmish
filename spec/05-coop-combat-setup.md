# 05 – Co-op combat setup: load order, spawner retargeting, objectives, hostility

Status: analysis spec (clean-room). This describes behaviour in prose. Type and member names, signatures and GUIDs are given so the implementation half can write Harmony patches. No decompiled bodies are reproduced.

Evidence tags:
- **[O]** observed directly in decompiled code (`reference/types/`, `reference/decomp/`).
- **[I]** inferred from the code. Not verified at runtime.

Sources read: `GameInstance`, `CombatGameState`, `Contract`, `EncounterLayerParent`, `EncounterLayerData`, `EncounterObjectGameLogic`, `EncounterChunkGameLogic`, `PlayerLanceChunkGameLogic`, `LanceSpawnerGameLogic`, `PlayerLanceSpawnerGameLogic`, `UnitSpawnPointGameLogic`, `WorldPointGameLogic`, `HexGrid`, `ItemRegistry`, `ObjectiveGameLogic`, `ContractObjectiveGameLogic`, `DestroyLanceObjective`, `TurnDirector`, `HostilityMatrix`, `Team`, `SharedVisibilityCache`, `VisibilityCache`, `FogOfWarSystem`, `CameraControl`, `MissionEndSequence`, `UI.CombatHUD`, `UI.CombatHUDMultiplayer`, `UI.CombatHUDMissionEnd`, `UI.CombatHUDRetreatEscMenu`, `UI.CombatHUDObjectivesList`, `UI.CombatHUDPhaseTrack`, `UI.CombatHUDPhaseTimeClock`, `UI.CombatHUDOpforBreadcrumb`, `UI.MissionResults`, `UI.AAR_MissionResultsHeader`, `UI.AAR_SkirmishResult_Screen`, `UI.AAR_SkirmishPlayerVsPlayer_Widget`.

Design under analysis (Milestone 1): MP skirmish, 1–2 humans (Player1Team `bf40fd39…`, Player2Team `757173dd…`, allied) against AI. AI lance 1 is TargetTeam (`be77cadd-e245-4240-a93e-b99cc98902a5`) on the map's Player2LanceSpawner (`5b08b8d4-ee50-4ae1-bf57-71bc4c0ee965`), retargeted. Optional AI lance 2 is TargetsAllyTeam (`31151ed6-cfc2-467e-98c4-9ae5bea784cf`) on a clone of that spawner. Human P2 spawns from a clone of Player1LanceSpawner (`76b654a6-4f2c-4a6f-86e6-d4cf868335fe`) placed beside P1.

---

## 0. Co-op detection (same on every client)

- `IsCoop(contract)` := `EncounterLayerData.CheckIfMultiplayer()` **and** `contract.Lances.GetLanceUnits(TeamDefinition.TargetsTeamDefinitionGuid).Length > 0`. `Contract.Lances` is a `LanceConfiguration`; `GetLanceUnits(string teamDefinition)` returns a `SpawnableUnit[]` [O].
- `hasHumanP2` := `contract.Lances.GetLanceUnits(Player2TeamDefinitionGuid).Length > 0`. `hasAiLance2` := the same for `TargetsAllyTeamDefinitionGuid` [O for the API].
- `lanceConfiguration` is network-serialized, so every client sees the same answer [O, spec 02 §2.1]. Compute the answer once per `CombatGameState` and cache it. `combat.ActiveContract` is assigned at the very start of `CombatGameState._Init`, so the answer is available in every hook below [O].
- Determinism rules for every co-op change:
  - Derive it only from the contract and the shipped layer data.
  - Never call `EncounterObjectGameLogic.GenerateNewGuid()`/`EnsureGuid()`, because they use `Guid.NewGuid()` [O].
  - Never use `UnityEngine.Random`.
  - Iterate in hierarchy order.

---

## 1. Combat load order on a client

All steps are [O] unless tagged.

1. The client's `Network.Client.GameContractMessageHandler` handles StartGame by calling `GameInstance.LaunchContract(Contract contract, string playerGUID)` with `ActiveSession.TeamGUID` (spec 02).
2. `LaunchContract` creates `new CombatGameState()`, calls `FirstTimeInit(contract, this, playerGUID)` (which runs the private `_Init(GameInstance, Contract, string)`), and then calls `contract.Begin()`.
3. `CombatGameState._Init` runs these steps in order:
   1. It sets `ActiveContract` and `LocalPlayerTeamGuid`.
   2. It creates `new ItemRegistry()`, the LOS/ToHit/rules objects, `CombatGameConstants`, `new TurnDirector(this)`, `PathingManager`, `AttackDirector`, `StackManager`, `EffectManager`, `InvocationHandler` and `AILogCache`.
   3. It calls `MapMetaData.LoadMapMetaData(contract, dm)`.
   4. **`HostilityMatrix = new HostilityMatrix(this, playStyle)`.** `playStyle` is `contract.Override.encounterPlayStyle`, or `SinglePlayer` when `Override` is null, which is always the case in MP skirmish.
   5. It sets `EncounterLayerData = null` and creates `new HexGrid(this)`, `MultiplayerGameVerification` and `NetworkRandom`.
   6. It publishes `CombatGameCreatedMessage` and calls `InitContext`.
   - **No teams exist yet.**
4. `Contract.Begin()` calls `BeginRequestResources(generateUnits:true)`. In MP that runs `FromJSON` and `RequestDependencies` on every `SpawnableUnit`, followed by a DataManager load. `RequestResourcesComplete` then calls `InitUnit` for each unit, and `AllDependenciesReady` publishes `LevelLoadRequestMessage(map, path, encounterGuid, "Interstitial_Briefing")`.
5. The map scene loads. Something in the scene-loading path then publishes `InitializeContractMessage(combat)`. [I: the publisher isn't in the decompiled set. `EncounterLayerParent.Start` subscribes to it.]
6. `EncounterLayerParent.InitializeContract(MessageCenterMessage)` (private) runs these steps in order:
   1. It deactivates every `EncounterLayerData` child, then finds and activates the one whose `encounterObjectGuid == contract.encounterObjectGuid`.
   2. It calls `MapMetaDataExporter.LoadMapMetaDataV2(...)`.
   3. It calls `SelectEncounterLayerByGuid(guid)`.
   4. **`selectedEncounterLayerData.AlwaysInit(combat)`.** This recursively calls `AlwaysInit` on every active `EncounterObjectGameLogic` in the layer and calls `CalculateEncounterBoundary()` if the boundary isn't set yet.
   5. **`selectedEncounterLayerData.BuildItemRegistry(combat)`** does the following:
      - It calls `Combat.SetEncounterLayerData(this)`.
      - **It creates the 11 teams**: World, P1, P1Support, P2, P2Support, then `NewTeamDefinitionList`. Each team is added with `TurnDirector.AddTurnActor` and `ItemRegistry.AddItem`.
      - It then calls `BuildItemRegistry` on every encounter object. `LanceSpawnerGameLogic.BuildItemRegistry` **reads `teamDefinitionGuid` here**: it creates a `Lance` for that team, adds the team name to `encounterTags`, and registers the lance under the GUID `"<spawnerGuid>.Lance"`.
   6. Only when `contract.Override != null` (never in MP skirmish): `ApplyContractOverride` and `OverrideTeamFactions`.
   7. **`selectedEncounterLayerData.ContractInitialize()`.** `LanceSpawnerGameLogic.ContractInitialize` pushes `teamDefinitionGuid`, `lanceGuid` and `behaviorTree` into each child spawn point. `PlayerLanceSpawnerGameLogic.ContractInitialize` then calls **`contract.Lances.GetLanceUnits(teamDefinitionGuid)`** and calls `OverrideSpawn(SpawnableUnit)` on each spawn point by index.
   8. After the DataManager is idle, `FirstTimeInitialization()` calls `EncounterLayerData.EncounterStart()`. The chunks go to their starting state. An active chunk activates its spawners (`LanceSpawnerGameLogic.OnEnterActive`), and that **spawns the units** through `TriggerSpawn`, `SpawnUnits` and `UnitSpawnPointGameLogic.SpawnUnit`/`Spawn`.
   9. It enqueues `InitializeContractCompleteMessage`. The client then sends `MatchLoaded`. Once every session is `MatchLoaded`, the server sends `BeginGame`, and `OnEncounterBegin` follows later.
- The layer's object lists are **computed live from the hierarchy** [O]:
  - `EncounterLayerData.encounterObjectGameLogicList` uses `GetDirectChildArray`;
  - `AllEncounterObjectGameLogics` uses `GetComponentsInChildren`;
  - `LanceSpawnerGameLogic.unitSpawnPointGameLogicList` uses `GetDirectChildArray`;
  - `EncounterChunkGameLogic.childEncounterObjectGameLogicList` works the same way.
  - The only caches are `EncounterLayerData.lanceSpawnerList` and `unitSpawnPointList`, which are private and lazily filled on the first `CanCheckObjective()` after the encounter begins.

### Earliest safe hooks
| Need | Hook | Why |
|---|---|---|
| Custom hostility | **Postfix `HostilityMatrix..ctor(CombatGameState combatGameState, EncounterPlayStyle encounterPlayStyle)`** | The contract is known through `combatGameState.ActiveContract`. It runs before any `Team` exists, which matters for vision sharing (§4) [O] |
| Spawner retarget and clone | **Prefix `EncounterLayerData.AlwaysInit(CombatGameState combat)`** (public override, called once for the selected layer) | (a) `combat.ActiveContract` is known. (b) The layer is active and its spawner GameObjects exist. (c) Nothing has read `teamDefinitionGuid` or `Lances` yet; that happens in `BuildItemRegistry` and `ContractInitialize`. (d) Clones made here get their own `AlwaysInit`, `BuildItemRegistry`, `ContractInitialize` and `EncounterStart` from the normal recursion. MapMetaData and HexGrid are ready for position checks [O] |
| Fallback | Prefix `EncounterLayerData.BuildItemRegistry(CombatGameState)` | This is still before the team read, but a clone made here would miss `AlwaysInit`. You would have to call `clone.AlwaysInit(combat)` on it and on each child spawn point yourself. Not recommended |

Guard both hooks with `!combat.IsLoadingFromSave` (MP has no saves) and with `IsCoop`.

---

## 2. Retargeting and cloning spawners

### 2.1 Fields
- **`LanceSpawnerGameLogic`** [O]:
  - `public string teamDefinitionGuid` ([ReadOnly] inspector field, not an HBS-serialized member) is the only field that selects the team. **Set it before `BuildItemRegistry`.**
  - `private string lanceGuid` is derived in `BuildItemRegistry` as `GetLanceGuid(encounterObjectGuid)` = `"<guid>.Lance"`. Don't set it.
  - `public BehaviorTreeIDEnum behaviorTree` defaults to `CoreAITree`.
  - `public bool alertLanceOnSpawn` makes the lance alert itself after spawning.
  - Also present: `public SpawnUnitMethodType spawnMethod`, `public TagSet encounterTags` (inherited), `public AIOrderList aiOrderList` and `public LanceSpawnerRef[] alertLanceList`.
  - The dropship item GUID is `"<guid>.Dropship"`.
- **`UnitSpawnPointGameLogic`** [O]:
  - `private string teamDefinitionGuid` and `lanceGuid` are pushed down by the parent in `ContractInitialize`, through `SetTeamDefinitionGuid`, `SetLanceGuid` and `SetBehaviorTree`. Don't set them.
  - Spawned unit GUIDs are `"<spawnPointGuid>.<nextUnitIndex>"` (from the private `GetNextUnitGuid`). **Every spawn point GUID must therefore be unique and identical on all clients.**
  - Position: when `Spawn` runs, `GetSpawnPosition()` calls `WorldPointGameLogic.UpdateHexPosition()`. That snaps `transform.position` to the closest `HexGrid` point (hex width 24 m by default), raycasts down to terrain or obstruction, and takes the height from `MapMetaData.GetLerpedHeightAt`.
  - Facing comes from the `facing` property, which is `transform.rotation.eulerAngles.y`. Setting `facing = deg` writes the rotation as `Quaternion.Euler(0, deg, 0)`.
  - So **moving or rotating the spawn point's transform before the spawn is enough**.
- **`EncounterObjectGameLogic`** [O]:
  - `public string encounterObjectGuid` is the `ITaggedItem.GUID`. `ItemRegistry.AddItem` keys on it. A duplicate GUID only logs "Duplicate guid detected" and **overwrites** the earlier `itemsByGuid` entry, while both stay in `itemsByType`. That breaks lookups.
  - `AlwaysInit` logs an error if it is called twice.
  - None of the spawner classes have `Awake`, `OnEnable` or `Start`, so `Instantiate` doesn't run any game logic [O].
- **`PlayerLanceSpawnerGameLogic`** [O]:
  - `HACK_IsPlayerLanceGuid` is used only by editor `Validate` and by `TurnDirector.OnDropshipAnimationComplete`. The latter needs the *first* player-lance dropship-complete message to come from a whitelisted GUID, and the original P1 spawner always satisfies that.
  - The six spare whitelisted GUIDs aren't used by any shipped skirmish layer (spec 02 §0). They make good fixed GUIDs for clones:
    - P2-human clone: `49c80ae9-df2d-4788-a56e-3b21cf381691`;
    - AI-lance-2 clone: `1a670982-15d5-44cf-b76b-32433c27749e`.
- **AI units must come from a `PlayerLanceSpawnerGameLogic`**, because it is the only spawner that reads `contract.Lances` [O]. Retargeting the original P2 spawner, or cloning it for lance 2, gives you that.

### 2.2 Cloning with `UnityEngine.Object.Instantiate`
Clone with `Object.Instantiate(src.gameObject, src.transform.parent)`. That makes a sibling under the same chunk, so every live list (§1) picks it up and the chunk drives its state.

Unity copies only Unity-serialized fields: public fields and `[SerializeField]`. Private HBS fields such as `nextUnitIndex`, `lastUnitGuid`, the spawn point's `teamDefinitionGuid`/`lanceGuid`/`behaviorTree`, `alwaysInit`, `machine` and `messageMemory` fall back to their field initializers. That is what you want when cloning before `AlwaysInit` [O for the field declarations; I for Unity copying the HBS `TagSet`/`AIOrderList` types].

Steps for each clone, all inside the `AlwaysInit` prefix:
1. Instantiate it as a sibling and give it a deterministic `gameObject.name`, for example `CoopP2LanceSpawner`.
2. Set the clone's `encounterObjectGuid` to the fixed GUID from §2.1.
3. For each child `UnitSpawnPointGameLogic`, taken from `clone.unitSpawnPointGameLogicList` in hierarchy order, set `encounterObjectGuid` to a deterministic value. For example, take the source child GUID and replace its first 8 hex digits with a per-clone constant. Any unique string works as a GUID [I], but keeping the GUID format is safer for logging and verification.
4. If any other `EncounterObjectGameLogic` exists under the clone (from `GetComponentsInChildren<EncounterObjectGameLogic>(true)`), re-GUID it the same way. The skirmish player spawners contain only the 4 spawn points [O, spec 02 §3], plus possibly a plain `CameraStart` transform [I].
5. Set `teamDefinitionGuid`: Player2Team for the P2 clone, TargetsAllyTeam for the AI-2 clone.
6. Move the clone's root transform (§2.4). The children keep their relative layout and facing.
7. Nothing needs to be added to `ItemRegistry`, the layer lists or the chunk by hand. `BuildItemRegistry` registers the spawner, its spawn points and its `Lance`, and `ContractInitialize`/`EncounterStart` initialise them [O].

Retargeting the original Player2LanceSpawner: set `teamDefinitionGuid = TargetTeam` in the same prefix. Its GUID stays `5b08b8d4…`, so the shipped objective `Player1DestroyPlayer2`, which refers to it through a `LanceSpawnerRef`, still resolves [O].

Optional, both [I]:
- Set `alertLanceOnSpawn = true` on the AI spawners so that the AI lances start alerted.
- Check the AI spawners' `encounterTags` at runtime for player-oriented tags. `EncounterLayerData.AddMagicKnolwedgeOfPlayerUnits` (sic) keys on `"player_unit"`.

### 2.3 Is cloning necessary? Simplest approach
- Units per spawn point: the map has 8 spawn points under two spawners. Two humans need 8 points and AI lances 1 and 2 need 8 more. **One clone is unavoidable for two humans, and a second one for a second AI lance** [O count].
- Moving the original P2 spawner next to P1 for the human P2, and putting the AI on a clone left at the P2 location, also needs exactly one clone. It is no simpler. It is worse, because `Player1DestroyPlayer2` would then target the human P2 lance.
- **Recommended (deterministic, minimal):**
  - 1 human, 1 AI lance: **no clone.** Only retarget the original P2 spawner to TargetTeam.
  - 2 humans: also clone Player1LanceSpawner, giving `49c80ae9…` with team Player2Team, offset beside P1.
  - AI lance 2: also clone the original P2 spawner, giving `1a670982…` with team TargetsAllyTeam, offset beside the AI.
  - Create the clones only when `hasHumanP2` or `hasAiLance2` is true. All clients must use the same rule, and they do, because the inputs are contract data.
- Camera: `CameraControl.InitialCameraFacing` calls `EncounterLayerData.GetCameraStartForTeamGuid(LocalPlayerTeamGuid)`. That looks for a `PlayerLanceSpawnerGameLogic` whose `teamDefinitionGuid` equals the local team and that has a child transform named `"CameraStart"` [O].
  - The P2 clone inherits P1's `CameraStart` if it has one, offset with the root [I]. The human P2 camera then starts beside P1.
  - The retargeted AI spawner no longer matches any human team.
  - If no `CameraStart` child exists, the camera simply skips the initial placement [O for the null branch].

### 2.4 Placement and boundary concerns
- Offset: make it a whole multiple of the hex spacing (24 m by default, `HexGrid.HexWidth`) so that no two spawn points snap to the same hex [I].
  - Example: take the P1 spawner's `transform.right` and shift by the lateral extent of its 4 spawn points plus 2 hexes.
  - Use the same formula for the AI-2 clone relative to the P2 spawner.
  - Use `transform.position +=` on the clone root, and keep its rotation so that it faces the same way as the source.
- Validate each candidate spawn point position in the prefix:
  - `EncounterLayerData.IsInEncounterBounds(Vector3)`. That method returns `true` when `encounterBoundaryChunk` is null, and the boundary is only computed later inside `AlwaysInit`. **Call `layer.CalculateEncounterBoundary()` first** (public, idempotent) [O].
  - The map's own limit: `UnitSpawnPointGameLogic.IsOutsideMap` treats |x| or |z| ≥ 1024 as off-map and teleports such units back [O].
  - Terrain: `combat.MapMetaData.GetCellAt(pos)` returns a `MapTerrainDataCell` whose `terrainMask` can be tested with `SplatMapInfo.IsImpassable(...)` and `IsDeepWater(...)` [O for the API].
  - Fallback order: +right, −right, −forward (behind). If all fail, use a hex-ring search around the source spawner.
  - The editor's `UnitSpawnPointGameLogic.Validate` complains about out-of-bounds spawns, but nothing enforces them at runtime [O].
- **Reachability (0.7.0).** A passable cell can still sit in a pocket ringed by cliffs. Play-testing on 2026-11-07 found Player 2 stuck that way. The mod now flood-fills the 4 m terrain cells (up to 80 cells out) from the source spawner's points and accepts a spawn point only if it lands in that region.
  - Walking rule, from `PathNodeGrid` [O]: a step between neighbouring cells is blocked when |Δheight| / distance exceeds `MaxGrade × PathBlockerGradeMultiplier`. A cell steeper than `MaxSteepness` gets a cost multiplier of 99999.9 (`GradeMultMaxAscending`/`Descending`), so it is never used.
  - Values: all four mech pathing defs use MaxGrade 0.8 and MaxSteepness 40. `PathBlockerGradeMultiplier` is 1.05 [O, shipped data].
  - The fill uses raw `terrainHeight`/`terrainSteepness`. The cached values that include buildings are filled in by `EncounterLayerData.ContractInitialize → CalculateBuildingCells`, which may run after this prefix [O/I].
  - Candidates: ±right, behind and both back corners, at 1-4 rings. If none fits the whole lance, the one with the most good points is used, and each bad point moves to the nearest reachable unclaimed cell. Ties go to the lower cell index, so every client picks the same cell.
- The spawn itself happens later, in `EncounterStart`, so transforms changed in the prefix take effect [O].
- **Determinism:** the offset uses only the transforms, the HexGrid and MapMetaData from shipped data, on identical binaries [I: float results match on the same build].

---

## 3. Objectives and match end

### 3.1 How it works today in MP skirmish
- Each skirmish layer has two `ContractObjectiveGameLogic` components on the layer object. Their `forPlayer` is `TeamController.Player1` or `Player2`, and each has a primary `DestroyLanceObjective`:
  - `Player1DestroyPlayer2` has `lanceToDestroy` set to the P2 spawner;
  - `Player2DestroyPlayer1` has it set to the P1 spawner.
  - [O for the types; the GUIDs live in the layer .bin; I for which `forPlayer` belongs to which.]
- `DestroyLanceObjective` [O]:
  - It re-checks on every `OnActorDestroyed` (`QueueCheckObjective`). `ObjectiveGameLogic.Update` then calls `CheckObjective()`, which only runs when `EncounterLayerData.CanCheckObjective()` is true: the encounter has begun and no spawner or spawn point is spawning.
  - `UpdateCounts()` uses `GetTargetUnits()`, which returns every combatant in the spawner's `LanceGuid`, dead ones included.
  - `CheckForSuccess` is "alive == 0". `CheckForFailure` is always false.
  - **An empty target list counts as success.**
- A sub-objective change re-checks the `ContractObjectiveGameLogic` (`CheckContractObjective`). Success publishes `ContractObjectiveSucceeded` [O].
- `EncounterLayerData.OnContractObjectiveSucceeded` (private): when no `ContractObjectiveGameLogic` has `IsIncompletePrimaryObjectiveForLocalPlayer`, it publishes `MissionSucceededMessage`. That check uses `Combat.IsLocalPlayerTeam(forPlayer)`, which maps Player1↔`bf40fd39` and Player2↔`757173dd` [O].
- `EncounterLayerData.OnContractObjectiveFailed`: any **primary** contract objective failing publishes `MissionFailedMessage` [O].
- `EncounterLayerData.OnActorDestroyed` (private): it sets `killedOneEnemyUnit` and counts the living units of **`Combat.LocalPlayerTeam` only**. When that count is 0, it plays VO `Objective_All_Units_Destroyed` and publishes `MissionFailedMessage(null, IsGoodFaithEffort)` [O].
- `ObjectiveGameLogic.IsForPlayer` is stubbed to always return true [O].
- `TurnDirector` [O]:
  - `OnMissionSucceeded` sets `TheMissionResult = Victory`, `OnMissionFailed` sets `Defeat` and `OnMissionRetreat` sets `Retreat`. Each acts only while `!IsMissionOver`.
  - `TurnDirector.Update` publishes `MissionEndingMessage(result, goodFaith)` once `StackManager.CanEndMission()` is true.
  - These mission messages are **not net-routed**. **Each client decides its own result.**
  - In vanilla versus the winner is simply the client whose objective completes. The loser is the client whose local team is wiped out.
- `MissionEndingMessage` has two subscribers [O]:
  - `CombatHUD.OnMissionEnding` hides the HUD, sets `CombatHUDMultiplayer.ListeningForDisconnects = false` and pushes `MissionEndSequence`. That sequence plays the dialogue, then calls `CombatHUD.ShowVictoryScreen` or `ShowFailureScreen`, which shows `CombatHUDMissionEnd`.
  - `Contract.OnMissionEnd` calls `CompleteContract(result, goodFaith)`, which sets `State` and `TheMissionResult` and fills `PlayerUnitResults` and `OpponentUnitResults`:
    - player = mechs on `LocalPlayerTeam`;
    - opponent = mechs for which `HostilityMatrix.IsEnemy(LocalPlayerTeam, mech.team)`;
    - allied non-local mechs appear in neither list.
- After the mission-end screen [O]:
  - "Exit" on `CombatHUDMissionEnd` loads `MissionResultLauncher`.
  - `MissionResults` (non-sim) builds `AAR_SkirmishResult_Screen.InitializeSkirmishData`, which shows at most **4** player and **4** opponent unit widgets.
  - `AAR_MissionResultsHeader` shows "Mission Complete" or "Mission Failure" from `contract.TheMissionResult`.
  - `AAR_SkirmishPlayerVsPlayer_Widget.SetupOpponent` in MP shows `ActiveSession.RemotePlayers[0]` (handle and slot heraldry), or the last disconnected player, or "Opposing Force".
  - "Continue" returns to the main menu and auto-launches MP.
- Turn limit: `MultiplayerLobbySettings.TurnLimit` is used only for the lobby listing (`BattleTechServerInstance.GetGameInfo` sets `RoundLimit`). **No combat code ends a match by round count** [O, grep]. The retreat button is hidden in skirmish (`CombatHUDRetreatEscMenu.Init`: `IsSkirmish`) [O].
- Disconnect: `CombatHUDMultiplayer` handles `PlayerDisconnected` and `NetworkEvent` (Disconnected, SuddenDisconnect, GameConnectionFailure) while `ListeningForDisconnects` is true. It shows a popup, and the button calls `CloseCombatGame`. That resets the network instance, stops servers, calls `CombatGameState.ShutdownCombatState()` and loads MainMenu. **No mission result and no AAR** [O].

### 3.2 What breaks in co-op
- `Player2DestroyPlayer1` targets the human P1 lance. When P1 is wiped out, P2's contract objective succeeds and **P2's client declares Victory** [O+I].
- Only AI lance 1 is covered by `Player1DestroyPlayer2`, not AI lance 2.
- `OnActorDestroyed` fails the mission on a client as soon as *its own* team is dead, even while the ally is still fighting. That client leaves combat and stops answering sync barriers, so the other client stalls [I].
- In the AAR, the "opponent" name and heraldry are the ally's (`RemotePlayers[0]`).

### 3.3 Minimal patches (win = all AI destroyed, loss = all humans destroyed)
1. **`DestroyLanceObjective.GetTargetUnits()`, postfix (co-op only):** replace the result with every unit, dead or alive, of the TargetTeam and TargetsAllyTeam `Team`s (`team.units`, in `TurnDirector` order). Both shipped DestroyLance objectives then require all AI dead. Both clients' contract objectives succeed on the same `OnActorDestroyed`, so **both clients get Victory** through the vanilla `OnContractObjectiveSucceeded` path.
   - Guard (recommended): if that list has a count of 0, have `CheckForSuccess` return false, for example with a prefix on `DestroyLanceObjective.CheckForSuccess`, so that an empty or late AI spawn can't cause an instant win [I].
   - Objective markers and progress text (`[lanceActorsTotal]`/`[lanceActorsDead]`) follow automatically [O].
2. **`EncounterLayerData.OnActorDestroyed(MessageCenterMessage)` (private), prefix that returns false in co-op:**
   - Keep setting `killedOneEnemyUnit` as vanilla does (enemy of local).
   - Count the living units of Player1Team **plus** Player2Team. Only when that count is 0, play the same VO and publish `MissionFailedMessage(null, IsGoodFaithEffort)`.
   - Both clients evaluate it on the same replicated death, so both get Defeat [I: deterministic because deaths come from replicated invocations].
   - A human whose units are all dead stays in combat as a spectator. Their `Team` has 0 unused units, so `TurnDirector` skips it [I].
3. Nothing in `ContractObjectiveGameLogic` or `TurnDirector` needs a patch. `OnContractObjectiveFailed` never fires, because DestroyLance never fails.
4. **AAR cosmetics:**
   - Postfix `AAR_SkirmishPlayerVsPlayer_Widget.SetupOpponent()` in co-op. Set the private serialized `OpponentNameText` to "Opposing Force" and `OpponentIcon` to `HeraldryDef.HeraldyrDef_SinglePlayerSkirmishPlayer2` with `HeraldryDef.SetHeraldryImage`. `OpponentTeamValueText` already sums the AI mechs.
   - The Opponent tab shows only the first 4 AI mechs (in `AllMechs` order) because there are only 4 widgets, so AI lance 2 isn't shown. Accept that for M1, or extend the widget [O].
   - The "Your units" tab shows only the local player's lance; the ally's mechs aren't listed [O].
5. **Disconnect:** keep the vanilla behaviour. The match ends for the remaining client with a popup and no AAR. If the host leaves, nobody thinks for the AI anyway (spec 03 R14).

---

## 4. HostilityMatrix

- Storage [O]:
  - `private Dictionary<string,int> guidToIndexDictionary` holds the 11 GUIDs in §0 order of spec 02.
  - **`public Hostility[,] _matrix`** is the active table.
  - Three `private static Hostility[,]` tables exist: `SinglePlayerHostility` (11×11), `MultiplayerVersusHostility` (the **same array object** as SinglePlayer) and `MultiplayerCoOpHostility` (10×10, with no EmployersAlly row).
  - `GetHostility(guid, guid)` returns `INVALID_UNSET` for an unknown GUID and otherwise indexes `_matrix`. Every other query is a thin wrapper: `CanShoot`, `IsEnemy`, `IsFriendly`, `IsNeutral` and the `…LocalPlayer…` variants.
- Construction: once, in `CombatGameState._Init`, before teams exist (§1) [O].
- Install: in the ctor postfix, assign `__instance._matrix = <new 11×11 array>`. **Never write into the existing `_matrix` in place.** It is the shared static SinglePlayer table, and a later SP game in the same process would inherit the change [O].
  - Recommended co-op table: start from `SinglePlayerHostility` and make the bloc {1 P1, 2 P1Support, 3 P2, 4 P2Support, 5 Employer, 10 EmployersAlly} mutually FRIENDLY.
  - Everything else keeps its SinglePlayer value: Target and TargetsAlly (6,7) are F to each other and E to the bloc; NeutralToAll (8) is N; HostileToAll (9) is E to all; World is row and column 0.
- **Timing matters (not "any time after construction"):**
  - `Team..ctor` calls `InitVisibilityCaches()`. It joins the `SharedVisibilityCache` parent of the **first already-created team that `IsFriendly`** with it. Otherwise it creates a new parent [O].
  - Teams are created in the order World, P1, P1Support, P2, …. With the co-op table in place, P2 finds P1 and **shares P1's alliance vision**.
  - If the table is installed after `BuildItemRegistry`, P1 and P2 keep separate parent caches, and the allies won't share vision [O+I].
  - So the ctor postfix, or anything before `EncounterLayerData.BuildItemRegistry`, is safe and required.
- Other hostility consumers, all **dynamic queries with no cached result** [O]:
  - `VisibilityCache`, `SharedVisibilityCache`, `FogOfWarSystem` (friendly units reveal fog), `AbstractActor` player visibility, `Team.AddUnit`/`ResetUnitVisibilityLevels`, `UnitSpawnPointGameLogic.initializeActor`;
  - targeting through `CanShoot`, AI enemy lists, `CombatGameState.AllEnemies`;
  - `CombatHUDPhaseTrack`, `CombatHUDPhaseDisplay`, `CombatHUDNumFlagHex`, `CombatHUDActorInfo`;
  - `LanceSpawnerGameLogic.OnTriggerSpawn` music;
  - `Contract.CompleteContract` unit results.
- Team colours come from `UnitSpawnPointGameLogic.GetPlayerHostilityColor(guid)`, a static GUID switch: P1, P1Support, P2Support and P2 are green, NeutralToAll is yellow, everything else is red. They already match co-op [O].
- `ShareVisionWithAlliance` is true for both player teams [O].

---

## 5. Other Player2-is-enemy assumptions in combat

| Site | Behaviour | Co-op action |
|---|---|---|
| `CombatHUDOpforBreadcrumb.OnAddedToHierarchy` (created by `CombatHUDMultiplayer.Init`) | Shows `RemotePlayers[0]` handle and heraldry as "OpFor" [O] | Prefix: in co-op call `Pool()` and skip, or relabel |
| `CombatHUDPhaseTimeClock.SetTeamDisplay(CombatHUD, Team)` | Colours a FRIENDLY non-local team with **EnemyUI** [O] (vanilla quirk) | Optional postfix: use `AlliedUI` for FRIENDLY |
| `CombatHUDPhaseTrack.OnTurnActorActivate` | Allied turn shows `AlliedTurnText` and `AlliedUI` from hostility. In MP the phase clock runs for every turn actor, AI included [O] | Works with the matrix. AI-turn clock: see spec 03 R12 |
| `CombatHUDObjectivesList` | Lists only objectives whose `forPlayer` is the local controller (`IsLocalPlayerTeam`) [O] | Works: each human sees its own DestroyLance objective, now pointing at all AI |
| `EncounterLayerData.OnEncounterBegin` → `AddMagicKnolwedgeOfPlayerUnits(Team)` (private) | Alerts the lances of the P1 and P2 teams and gives their units magic knowledge of `"player_unit"`-tagged targets. That is how SP skirmish's AI P2 knows about P1 [O] | Postfix in co-op: also call it for TargetTeam and TargetsAllyTeam, by reflection, on every client, so the AI lances start alerted and aware [I] |
| `CombatGameState.IsLocalPlayerTeam`, `InvocationHandler.GetMachineID`, `NetworkGameSession.TeamGUID`, `TeamController` enum | Hard-coded to P1/P2 [O] | Fine for 2 humans (P1 and P2 both human) |
| `CombatHUD`, `CombatSelectionHandler`, `MechWarriorTray` | Use `LocalPlayerTeam` only. Ally units can be inspected but not commanded [O] | Fine |
| `EncounterLayerData.OnActorDestroyed` | Local-team-only loss [O] | §3.3 patch 2 |
| `LineOfSight(combat, isMultiplayer)` | MP skips the secondary-impact-target search for missed shots [O] | Same on both clients, no action |
| Audio and VO (`AudioEventManager`), camera (`CameraControl`), fog | No P2-specific checks found. Friend or foe comes from hostility [O, grep] | None |
| `TurnDirector.OnDropshipAnimationComplete` | The first dropship-complete must come from a whitelisted player spawner [O] | Satisfied by P1. Clone GUIDs are whitelisted anyway (§2.1) |
| `AAR_SkirmishPlayerVsPlayer_Widget`, `Contract.CompleteContract` | §3.3 patch 4 | — |

---

## 6. Patch list (summary)

| # | Target | Kind | Purpose |
|---|---|---|---|
| H1 | `HostilityMatrix..ctor(CombatGameState, EncounterPlayStyle)` | Postfix | Install a new 11×11 co-op `_matrix` before any team is created |
| H2 | `EncounterLayerData.AlwaysInit(CombatGameState)` | Prefix | Retarget P2 spawner→TargetTeam. Clone P1 spawner→P2 (`49c80ae9…`) and P2 spawner→TargetsAlly (`1a670982…`) when needed. Fixed child GUIDs, hex-aligned offsets, `CalculateEncounterBoundary()` and then a bounds check |
| H3 | `DestroyLanceObjective.GetTargetUnits()` (+ `CheckForSuccess` guard) | Postfix/Prefix | Both objectives = all AI units, so win = all AI dead |
| H4 | `EncounterLayerData.OnActorDestroyed` (private) | Prefix | Loss only when P1 + P2 units are all dead |
| H5 | `AAR_SkirmishPlayerVsPlayer_Widget.SetupOpponent`, `CombatHUDOpforBreadcrumb.OnAddedToHierarchy`, optionally `CombatHUDPhaseTimeClock.SetTeamDisplay` | Postfix/Prefix | Cosmetic: ally not shown as opponent |
| H6 | `EncounterLayerData.OnEncounterBegin` (private) | Postfix | Optional: alert and give magic knowledge to the AI lances |

Each patch runs only when `IsCoop` is true, and gives the same result on every client.
