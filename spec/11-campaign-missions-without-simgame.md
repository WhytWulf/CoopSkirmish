# 11 – Campaign mission types in co-op MP, without the SimGame layer

Status: analysis spec (clean-room). This describes behaviour in prose. Type and member names, signatures, GUIDs and constants are given so the implementation half can write Harmony patches. No decompiled bodies are reproduced.

Evidence tags:
- **[O]** observed directly in decompiled code (`reference/types/`, `reference/decomp/`), in the shipped contract JSON (`reference/data/contracts/**`), or in the MDD (`reference/data/MDD/MetadataDatabase.db`).
- **[I]** inferred. Not verified at runtime.
- **[?]** open question. Needs a runtime test or more analysis.

Sources read: `Contract`, `GameInstance`, `EncounterLayerParent`, `EncounterLayerData`, `EncounterChunkGameLogic`, `LanceSpawnerGameLogic`, `PlayerLanceSpawnerGameLogic`, `UnitSpawnPointGameLogic`, `Framework.ContractOverride`, `Framework.TeamOverride`, `Framework.LanceOverride`, `Framework.UnitSpawnPointOverride`, `Framework.ContractObjectiveOverride`, `Framework.ObjectiveOverride`, `Framework.ChunkOverride`, `Framework.DialogueOverride`, `Framework.DialogueContentOverride`, `Framework.ExtractionOverride`, `Framework.ArtilleryObjectiveOverride`, `Framework.ContractObjectiveGameLogic`, `Framework.ObjectiveGameLogic`, the `Designed.*` objectives and chunks (`OccupyRegionObjective`, `EscortXUnitsObjective`, `DefendXUnitsObjective`, `DestroyXUnitsObjective`, `EnsureUnitsSurviveObjective`, `GoToObjective`, `TimerObjective`, `ArtilleryObjective`, `AmbushChunkGameLogic`, `DropshipExtractionChunkGameLogic`, `RegionTriggeredArtilleryChunkGameLogic`, `DefendLanceWithEscapeChunkGameLogic`, `EncounterBoundaryChunkGameLogic`), `DialogueGameLogic`, `DialogBucketDef`, `CastDef`, `InterruptDialogQueueSequence`, `DialogSequence`, `UI.CombatHUD.OnTriggerDialog`, `TurnDirector`, `Data.MetadataDatabase`, `Data.TagSetQueryExtensions`, `DebugBridge`, `Utilities.Shuffle`, `SimGameState.PrepContract`, `UI.DebugContractInjector`, `UI.SkirmishMenu`, `UI.SkirmishSettings_Beta`, `UI.SkirmishMapModule`, `UI.MissionResults`, `UI.CombatHUDRetreatEscMenu`, `UI.Briefing`, `Network.Client.GameContractMessageHandler`, `Network.Models.Messages.GameContractNetworkMessage`. Game data: `StreamingAssets/data/lance`, `debug/settings.json`, `tags/EncounterTags.json`, `contentpacks`, `VersionManifest.csv`. Mod source `src/CoopSkirmish` (read only).

The MP lobby → contract → map path (who builds the `Contract`, how it reaches clients, map/encounter choice) belongs to the companion spec. This spec covers the **mission content**: what a campaign contract is, how it resolves, and what breaks with several human teams.

---

## 1. How campaign mission content is defined and combined

### 1.1 Three ingredients [O]

1. **Encounter layer (in the map scene).** Each `mapGeneral_*` scene holds several `EncounterLayerData` objects, one per mission variant. Each has a `SupportedContractTypeValue` and holds a tree of `EncounterObjectGameLogic`: chunks (`EncounterChunkGameLogic` and the `Designed.*Chunk*` subclasses), lance spawners (`LanceSpawnerGameLogic`, `PlayerLanceSpawnerGameLogic`) with their `UnitSpawnPointGameLogic` children, objectives (`ObjectiveGameLogic` subclasses), `ContractObjectiveGameLogic` (the player-facing objectives), regions (`RegionGameLogic`), routes, dialogues (`DialogueGameLogic`), dropship spots, and trigger/response logic (`SmartTriggerResponse`, `DesignConditional`/`DesignResult` subclasses such as `SpawnLancesResult`, `DialogResult`, `CameraResult`). The scene sets team assignments, AI orders, behaviour trees, spawn methods and tags. We cannot read the scenes. Everything below about scene content is inferred from code and from the contract JSON.
2. **ContractOverride (JSON, `data/contracts/<type>/<Id>.json`, resource type `ContractOverride`).** This is the "mad-lib" layer: names, descriptions, which bonus chunks are on, which lances spawn (lance/unit/pilot ids or tags), the dialogue text and speakers, building names, extraction settings and difficulty. An override is **not tied to one map**. It is authored against the contract type's *template* layer, and every layer of that type reuses the same object GUIDs. The `encounterLayerData` GUID inside each `TeamOverride` is the template layer's GUID. It does not match any row in the MDD `EncounterLayer` table (for example SimpleBattle `c1dd76b9…`, DestroyBase `ca92ce11…`) [O].
3. **Metadata DB (MDD).** It lists maps (`Map`), their layers (`EncounterLayer`: `MapID`, `EncounterLayerGUID`, `ContractTypeID`, `IncludeInBuild`), contracts (`Contract`), lance/unit/pilot defs with tag sets (`LanceDef`, `UnitDef`, `PilotDef`, `TagSet`, `TagSetTag`), `DynamicLanceDifficulty`, and DLC gating (`ContentPack`, `ContentPackItem`).

### 1.2 ContractOverride members that matter (`BattleTech.Framework.ContractOverride`) [O]

- Identity and text: `ID`, `contractName`, `shortDescription`, `longDescription`, `contractType` / `contractTypeID` (`ContractTypeValue`), `encounterPlayStyle` (campaign = `SinglePlayer`).
- Difficulty: `difficulty` (the authored base; shipped values are 0, 2, 5 or 8), `finalDifficulty` (resolved), `difficultyUIModifier`.
- SimGame-only fields that are ignored without the SimGame: `requirementList` (StarSystem/Employer requirements), `OnContractSuccessResults` / `OnContractFailureResults`, `salvagePotential`, `contractRewardOverride`, `disableNegotations`, `travelOnly`, `usesExpiration`, `negotiatedSalary` / `negotiatedSalvage`, `maxNumberOfPlayerUnits`, the tonnage limits, `representativeCastDefIDOverride`.
- Content lists (each entry points at a scene object by GUID through an `*Ref`): `contractObjectiveList` (`ContractObjectiveOverride`: `title`, `description`, `isPrimary`, `forPlayer`, `objectiveGuids`), `objectiveList` (`ObjectiveOverride`: `title`, `description`, `isPrimary`, `OnSuccessResults`/`OnFailureResults` (`SimGameEventResult`), `OnSuccessDialogueGUID`/`OnFailureDialogueGUID`), `artilleryObjectiveList`, `buildingList` (`BuildingOverride`: `buildingName`, `requiredTagsOnBuilding`), `chunkList` (`ChunkOverride`: `encounterChunk`, `enableChunkFromContract`), `cameraFocusHelperList`, `dialogueList` (`DialogueOverride` → `dialogueContent[]` of `DialogueContentOverride`: `words`, `selectedCastDefId`, `emote`, `cameraFocusGuid`, `cameraDistance`/`Height`, `revealRadius`, `audioName`), `extractionOverrideList` (`ExtractionOverride`: `extractionGameLogic`, `extractViaDropship`), `startingFogOfWarVisibility`, `mapMood`.
- Eight fixed teams, each a `TeamOverride(teamGuid, teamName)` with `faction`, `teamLeaderCastDefId` and `lanceOverrideList`: `player1Team` `bf40fd39-ccf9-47c4-94a6-061809681140`, `player2Team` `757173dd-b4e1-4bb5-9bee-d78e623cc867`, `employerTeam` `ecc8d4f2-74b4-465d-adf6-84445e5dfc230`, `employersAllyTeam` `70af7e7f-39a8-4e81-87c2-bd01dcb01b5e`, `targetTeam` `be77cadd-e245-4240-a93e-b99cc98902a5`, `targetsAllyTeam` `31151ed6-cfc2-467e-98c4-9ae5bea784cf`, `neutralToAllTeam` `61612bb3-abf9-4586-952a-0559fa9dcd75`, `hostileToAllTeam` `3c9f3a20-ab03-4bcb-8ab6-b1ef0442bbf0`. **There are no support-team overrides.** Player 3 and 4 (`9ed02e70…`, `ec3652ee…`) do not exist in the contract model.
- `LanceOverride`: `lanceSpawner` (`LanceSpawnerRef`; `GUID` is the spawner's GUID), `name`, `lanceDefId` (a concrete id, `"Tagged"` (`LanceSpawnerGameLogic.LanceDef_Tagged`) or `"Manual"` (`LanceDef_Manual`)), `lanceTagSet`, `lanceExcludedTagSet`, `spawnEffectTags`, `lanceDifficultyAdjustment`, `overrideSpawnMethod` (parsed as `SpawnUnitMethodType`), `unitSpawnPointOverrideList`, and the outputs `selectedLanceDefId` and `selectedLanceDifficulty`.
- `UnitSpawnPointOverride`: `unitSpawnPoint` (`UnitSpawnPointRef`), `unitType`, `unitDefId` (a concrete id, `"UseLance"` (`UnitSpawnPointOverride.UseLance`), `mechDef_InheritLance` / `vehicleDef_InheritLance` / `turretDef_InheritLance`, `"Tagged"`, or `mechDef_None`), `unitTagSet`/`unitExcludedTagSet`, `pilotDefId` (concrete, `pilotDef_InheritLance`, `"Tagged"`, `pilot_default`), the pilot tag sets, `customUnitName`, `customHeraldryDefId`, and the outputs `selectedUnitType`, `selectedUnitDefId`, `selectedPilotDefId`.

Loading: the DataManager rehydrates a `ContractOverride` only **partially** at first (`FromJSON` with a predicate that keeps `requirementList`, `contractType`, `contractTypeID`, `difficulty`, `weight`). `FullRehydrate()` parses the rest. `ContractOverride.Copy()` calls `FullRehydrate()` first, and the `Contract` constructor stores `contractOverride.Copy()`, so passing a DataManager override into `new Contract(...)` is safe [O]. `ContractOverride.ToJSON()` / `FromJSONFull(string)` exist. `ToJSON` trims the player-1 lance's spawn-point list to `maxNumberOfPlayerUnits` [O].

### 1.3 Load timeline in vanilla (first-time, not from save) [O]

1. **Contract construction.** `Contract(mapName, mapPath, encounterLayerGuid, ContractTypeValue, GameInstance, ContractOverride, GameContext baseContext, bool fromSim=false, int difficulty=-1, …)` copies the override, stores `Difficulty`, and builds a `GameContext` from `baseContext`. `fromSim` sets `SimGameContract` and touches `UnityGameInstance.BattleTechGame.Simulation` (it needs a SimGame). Pass `false`.
2. **Prep (SimGame: `SimGameState.PrepContract`).** It calls `contract.AddTeamFaction(teamGuid, factionId)` for all eight team GUIDs (P1/P2 get `Player1sMercUnit`/`Player2sMercUnit`), optionally `SetFinalDifficulty` from a seeded `NetworkRandom`, then `contract.SetupContext()`, then sets the reward and biome. **Nothing in PrepContract except the reward needs SimGame state**, so a mod can do the same calls itself.
3. **`Contract.SetupContext()`** → `Override.SetupContract(contract)`:
   - `finalDifficulty = contract.Difficulty` if that is > 0, else `override.difficulty`;
   - `AssignFactionsToTeams(contract.TeamFactionIDs)` (a team's faction is filled only if it is still `INVALID_UNSET`);
   - `RunMadLibs(dataManager)`. This puts the eight `TeamOverride`s into `GameContext` (`TeamPlayer1` … `TeamHostileToAll`). Each `TeamOverride.RunMadLibs` resolves `teamLeaderCastDefId == castDef_TeamLeader_Current` via `CastDef.GetCombatCastDefIdFromFaction(faction, contract.BattleTechGame.DataManager)`, which falls back to `castDef_None`. It then interpolates every lance and unit tag set through `Contract.RunMadLib(TagSet)`, which also lowercases them. Unless `travelOnly`, it then calls `SetContractContext(contract)` on dialogues, contract objectives and objectives (dialogue speakers `castDef_TeamLeader_Employer/EmployersAlly/Target/TargetsAlly/Neutral/Hostile` become that team's `teamLeaderCastDefId`) and `RunMadLibs` on chunks.
   - `SalvagePotential` comes from the override, else from the SimGame constants, else 0.
4. **`Contract.Accept()`** → `PopulateContext()`, which writes the reward fields and `ContractDifficulty = finalDifficulty` into `GameContext`.
5. **`GameInstance.LaunchContract(contract, playerGuid)`** → `CombatGameState.FirstTimeInit` → `Contract.Begin()` → `BeginRequestResources(generateUnits: true)`:
   - if `Override == null` and the type is not a skirmish: it logs an error and loads `"<ContractType>_Default"`. Only `CoopBattle_Default` and `ArenaSkirmish_Default` exist, so for a campaign type **this throws** [O];
   - if `Override != null`: `Override.GenerateUnits(dataManager, GetSimGameCurrentDate(), GetCompanyTags())`. Both arguments are null without a SimGame. Then it marks the override dependencies complete at once (it does not wait for the unit loads);
   - it loads the `Lances` units (the networked `LanceConfiguration`, which holds the human lances in MP), cast defs, conversations, dialog buckets, the Leopard dropship prefab, all `BuildingDef`/`FactionDef`/`HeraldryDef`/`RegionDef`/`DialogBucketDef`, and so on, then requests the briefing level.
6. **`ContractOverride.GenerateUnits`** runs only if `player1Team.lanceOverrideList[0]` is null or has an empty `selectedLanceDefId`. It throws if the player-1 team has no lance override at all. It calls `TeamOverride.GenerateTeam` → `LanceOverride.GenerateLance` → `RequestLance` for all eight teams (§2).
7. **Scene loaded → `EncounterLayerParent.InitializeContract`** (on `OnInitializeContract`): it activates only the layer whose GUID is `contract.encounterObjectGuid`, then `AlwaysInit`, then `BuildItemRegistry` (creates the teams; see spec 08), then **`EncounterLayerData.ApplyContractOverride(override, fromEditorApplyButton:false)`**, then `OverrideTeamFactions(override, TurnDirector)` (sets each `Team.FactionValue`), then `ContractInitialize()`, then waits for the DataManager and runs `EncounterStart()`.

### 1.4 What `EncounterLayerData.ApplyContractOverride(ContractOverride, bool)` does [O]

It builds a GUID → object dictionary of the active layer, then:
- sets the starting fog of war on every map cell;
- **dialogues:** `OverrideDialogue` finds or **creates** a `DialogueGameLogic` per `DialogueOverride` GUID under a dynamic dialogue chunk (`dynamicDialogueChunkGuid`, created if missing), then `DialogueGameLogic.ApplyContractOverride(DialogueOverride, dict)`;
- **contract objectives:** `ContractObjectiveGameLogic.ApplyContractOverride` copies **only `title` and `description`**. `forPlayer` and `isPrimary` stay as the scene sets them;
- **objectives:** `ObjectiveGameLogic.ApplyContractOverride` copies `title`, `description`, `OnSuccessResults`/`OnFailureResults` and the success/failure dialogue GUIDs;
- artillery objectives (`ArtilleryObjective.ApplyContractOverride`);
- building names by tag query (`ItemRegistry.GetObjectsOfTypeWithTagSet(ObstructionGameLogic, requiredTagsOnBuilding)` → `overrideBuildingName`);
- building structure scaling: from `CombatGameConstants.ScaledBuildingStructurePointsList` it takes the entries nearest `finalDifficulty`, **shuffles them with `Combat.NetworkRandom`** (synced RNG), and applies one to every `ObstructionGameLogic`;
- extraction overrides onto `DropshipExtractionChunkGameLogic.ApplyExtractionOverride` or `OccupyRegionObjective.ApplyExtractionOverride`. Note that this indexes the dictionary directly, so a missing GUID throws `KeyNotFoundException`;
- chunks: `EncounterChunkGameLogic.ApplyContractOverride` → `ContractOverrideChunk(enable)`. `true` sets `startingStatus = Active`; `false` calls `IgnoreObjective()` on the chunk's child objectives;
- `AutoCompleteGameLogic` dialogue settings;
- **teams:** `ApplyTeamOverride` for all eight `TeamOverride`s → `LanceSpawnerGameLogic.ApplyContractOverride(LanceOverride, dict, fromEditor:false)`. This copies **`selectedLanceDefId` / `selectedLanceDifficulty`** (not `lanceDefId`), the tag sets, spawn-effect tags and the spawn-method override. Then, per unit, `UnitSpawnPointGameLogic.ApplyContractOverride(UnitSpawnPointOverride, …)` copies `customUnitName`, `customHeraldryDefId`, **`selectedUnitDefId` / `selectedUnitType` / `selectedPilotDefId`**, and the tag sets;
- the Player-1 morale override, if `contract.MoraleOverride` is set (SimGame only).

Missing GUIDs are silently skipped (`ShowMissingContractElementWarning` does nothing), except in the extraction list.

**Consequence:** the spawners spawn whatever `GenerateUnits` wrote into the `selected*` fields **before** the scene loaded. Combat reads the resolution; it never makes it. The only exceptions are §2.4 (leftover tagged spawners and spawn points).

### 1.5 Unit spawning reads the DataManager [O]

`UnitSpawnPointGameLogic.Spawn` looks up the team with `TurnDirector.GetTurnActorByUniqueId`. It takes the `MechDef`/`VehicleDef`/`TurretDef`/`PilotDef` from `Combat.DataManager.*.TryGet(id)`, unless `OverrideSpawn(SpawnableUnit)` / `OverrideSpawn(UnitSpawnPointGameLogic)` supplied defs (the `PlayerLanceSpawnerGameLogic` path). If a def was not loaded beforehand it logs "not previously requested" and **does not spawn the unit**. On a first-time load, `UnitSpawnPointOverride.GenerateUnit` is what requests the AI defs. Unit GUIDs come from `GetNextUnitGuid()`, which derives them from the spawn point, so they are the same on every client [I, consistent with spec 05].

---

## 2. Lance selection, difficulty and determinism

### 2.1 Resolution chain [O]

`LanceOverride.RequestLance(mdd, requestedDifficulty = finalDifficulty, currentDate, companyTags, contract)`:
- adjusted difficulty = `finalDifficulty + lanceDifficultyAdjustment`;
- `"Tagged"` → `SelectTaggedLanceDef(mdd, lanceTagSet, lanceExcludedTagSet, name, guid, adjusted)`:
  - `mdd.GetMatchingLanceDefs(required, excluded, checkOwnership: true)`. With no match it logs and retries with empty tag sets (any lance);
  - it **shuffles the list with `Utilities.Shuffle<T>(List<T>)`, which uses `UnityEngine.Random.Range`**;
  - `SelectLanceDefFromList` widens the divergence d = 0…9 (`MAX_DIFF_DIVERGENCE = 10`). The first lance in shuffled order whose `Difficulty` is adjusted±d, **or whose `Difficulty == -1` (dynamic)**, wins. So a dynamic lance that matches the tags is always eligible;
- a concrete id is used as is. `"Manual"` skips the LanceDef entirely;
- the LanceDef is loaded asynchronously (DataManager load request). In the callback it is copied, and if its `Difficulty == -1`, `ApplyDynamicLanceDifficulty` runs. That picks a **shuffled** (UnityEngine.Random) row of `DynamicLanceDifficulty` for the adjusted difficulty and fills each `dynamicDifficulty` unit with a weight-class tag (`unit_assault/heavy/medium/light`, or `unit_none` → `mechDef_None`) plus pilot tags (`pilot_npc_dN`). Then `RunMadLibsOnLanceDef`;
- `RequestLanceComplete`: each `UnitSpawnPointOverride` whose `DoesUnitInheritLance` / `DoesPilotInheritLance` is true copies unit/pilot id and tag sets from the LanceDef unit at the same index (with no unit at that index it gets `mechDef_None` / `pilot_default`). Then `GenerateUnit` runs for each:
  - `"Tagged"` unit → `SelectTaggedUnitDef(mdd, tags, excl, …, currentDate, companyTags)` → `mdd.GetMatchingUnitDefs(..., checkOwnership: true, currentDate, companyTags)`, falling back to the `unit_fallback` tag ("currently just a cicada"), then **Shuffle (UnityEngine.Random)** and take the first;
  - `"Tagged"` pilot → `SelectTaggedPilotDef` → `GetMatchingPilotDefs(…, checkOwnership:true)` + Shuffle;
  - it writes `selectedUnitDefId`/`selectedUnitType`/`selectedPilotDefId` and issues a DataManager load request for them.

### 2.2 What depends on the SimGame [O]

- `currentDate` and `companyTags` are null without a SimGame. `TagSetQueryExtensions.CanRandomlySelectUnitDef` skips the date check (`currentDate.HasValue` false, and `DebugBridge.EnforceMinAppearnceDateForUnits` is false in shipped `debug/settings.json`) and the required-company-tags check (`companyTags == null`). Effect: **no era or company-tag filtering**. Units with a later `MinAppearanceDate` or a `RequiredToSpawnCompanyTagSetID` can appear. Harmless for co-op.
- Factions: `TeamOverride.faction` is `INVALID_UNSET` in every shipped campaign contract for the AI teams. Without `AddTeamFaction` they stay unset. Lance and unit **selection does not use faction**: there are no `{CUR_TEAM…}` mad-libs in any shipped LanceDef, and the dynamic faction tags (`DebugBridge.AddDynamicFactionTagForUnits` etc.) are all `false` in `debug/settings.json`. Shipped faction-flavoured dynamic lances (`lancedef_mech_dynamic_davion` …) are tagged with faction names, but contracts ask for `lance_type_*` tags only. Factions **do** affect: text mad-libs, team-leader cast portraits, heraldry and colours, and `Team.FactionValue` [O/I].
- Text mad-libs: objective and dialogue text uses `{TEAM_TAR.FactionDef.Demonym}`, `{TEAM_EMP.FactionDef.Demonym}`, `{TEAM_HOST…}`, `{TEAM_TAR_ALLY…}`, `{TEAM_EMP_ALLY…}` and `{COMPANY.CompanyName}` (designer tags → `GameContextObjectTagEnum`, `GameContextEnumTagToDesignerTag`). `Interpolator` does not throw on a missing object. It **embeds an "ERROR: can't resolve …" string** in the text. So without factions and a `Company` context object, players see ERROR text in objective titles and dialogue [O]. Fixes: assign real factions with `Contract.AddTeamFaction` for all eight GUIDs, and put an object into `contract.GameContext` under `GameContextObjectTagEnum.Company` that exposes `CompanyName` (normally the `SimGameState`; the interpolator resolves members by reflection, so a small stand-in object should work [I, ?]).
- Difficulty: SimGame derives `finalDifficulty` from the star system (`StarSystemDef.GetDifficulty` + `GlobalDifficulty`, with a seeded `NetworkRandom` range). Without it, `finalDifficulty = contract.Difficulty` (constructor argument or `Contract.SetFinalDifficulty(int)`) or `override.difficulty`. LanceDefs span difficulty 1–10 (164 in the MDD, 14 dynamic `-1`), and `DynamicLanceDifficulty` covers 0–12. A host-chosen difficulty (for example Green 3, Regular 5, Veteran 7, Elite 9) can drive this directly.
- Salvage, rewards, reputation and AAR economy: `Contract.CompleteContract` returns before all SimGame work when `!SimGameContract` [O].

**If SimGameState is null:** nothing in §1.3 steps 3–7 or §2.1 dereferences it (each use is guarded) [O]. The one hard requirement is a **non-null `Override`** on every client before `Contract.Begin()` (§1.3 step 5), plus a `player1Team` with at least one lance override (true for every shipped campaign contract).

### 2.3 Determinism: the host must resolve [O + I]

The selection is **not** reproducible on several clients:
- every random pick uses the global, unseeded `UnityEngine.Random`, through `Utilities.Shuffle<T>(List<T>)`, `ApplyDynamicLanceDifficulty` and `DialogBucketDef.GetRandomConvo`. Async LanceDef load callbacks and other per-frame consumers interleave with it;
- `checkOwnership: true` joins `ContentPack.IsOwned`, so clients with different DLC see different candidate lists;
- seeding `UnityEngine.Random.InitState` the same everywhere is not reliable, because the order of consumption is not guaranteed [I].

So the **host resolves and sends the result**. Two workable shapes [I]:

- **A. Resolution record (recommended).** The host runs the vanilla resolution (SetupContext + GenerateUnits) and waits until `ContractOverride.IsRequestingUnits()` is false. It then records, per `LanceOverride` GUID, `selectedLanceDefId` + `selectedLanceDifficulty`, and per `UnitSpawnPointOverride` GUID, `selectedUnitType` + `selectedUnitDefId` + `selectedPilotDefId` + `customHeraldryDefId`. It also records `finalDifficulty`, the eight team faction ids, the override `ID` and the encounter layer GUID. It sends this to the clients through a mod message. Each client loads the same `ContractOverride` by ID, builds it with the same factions/difficulty, and **replaces `GenerateUnits` with "apply the record"**: a prefix on `ContractOverride.GenerateUnits` that, on non-host clients, writes the `selected*` fields and issues DataManager blind load requests for each unit/pilot/heraldry def. That must happen before the scene loads. `EncounterLayerParent.InitializeContract` already waits for `DataManager.IsLoading` before `EncounterStart` [O].
- **B. Concretised override.** The host rewrites its resolved override into a fully concrete one (`lanceDefId := selectedLanceDefId`; every unit `unitDefId := selectedUnitDefId`, `unitType := selectedUnitType`, `pilotDefId := selectedPilotDefId`; no `Tagged`, no `InheritLance`/`UseLance`), sends it via `ToJSON()`, and clients `FromJSONFull` it. Vanilla `GenerateUnits` on the clients then makes no random choice, except when the concrete LanceDef is dynamic (`Difficulty == -1`): `ApplyDynamicLanceDifficulty` still shuffles, but only on LanceDef units that inherit. With every spawn point concrete, nothing inherits [O]. Risk: `ToJSON` serialises every public field (including `contract`?) and the payload is large [?].

Also needed for both: the host's own client must use the **same** resolution as it sent. Either resolve before the match starts (in the lobby, on a throwaway `Contract`) and apply the record on every client including the host, or resolve during the host client's `Begin` and delay the guests' `Begin` until the record arrives (harder). The first is simpler [I].

**Vanilla MP already expected this**: `Contract.PreSerialization` warns "No ContractOverride detected on Contract during Dehydrate! If this is multiplayer, ignore this error, as we populate this later." The contract's `OverrideID` and `serialziedContractOverride` are serialised for `SaveGame` only, not `Networking`. `GameContractNetworkMessage.ContractOverrideId` (default `"SimpleSkirmish_Default"`) is received but **ignored** by `GameContractMessageHandler.LaunchContract` [O]. Networked contract fields: `mapName`, `mapPath`, `mapMood`, `mapMoodIndex`, `encounterObjectGuid`, `contractTypeID`, `lanceConfiguration`, `teamFactions`, **`teamFactionIDs`**, the localised name strings, `State`, `TheMissionResult`, `IsGoodFaithEffort`, `ContractType` [O]. So team factions set by the host with `AddTeamFaction` before the contract is sent do reach the clients. Difficulty and the override do not.

On the client the networked `Contract` is rebuilt by `PostDeserialize`. That sets `BattleTechGame`, `dataManager`, `messageCenter` and a **fresh empty `GameContext`** (no global context). Before `SetContractOverride(ContractOverride)` (which calls `SetupContext`), copy `BattleTechGame.GlobalGameContext` into it (`GameContext.MemberwiseCopyFrom`), as `Contract.Hydrate` does, and add the `Company` stand-in [I].

### 2.4 Leftover runtime randomness inside combat [O]

- `LanceSpawnerGameLogic.ContractInitialize` calls `InitializeTaggedLance()` when the spawner is still tagged (`IsTagged`). That runs `SelectTaggedLanceDef(..., difficulty 5)` with UnityEngine.Random.
- `UnitSpawnPointGameLogic.ContractInitialize` re-selects any spawn point still `IsTaggedUnit` or with `pilotDefId == "Tagged"` (`SelectTaggedUnitDef(..., null, null)`, `SelectTaggedPilotDef`) with UnityEngine.Random.

These fire only for spawners/points the override did not concretise: scene objects missing from the override, or overrides whose GUIDs do not match the layer. Assassinate and DestroyBase each have contracts authored against a second template (2 of 31 and 1 of 22). **In co-op, patch both to pick deterministically**, for example with `Combat.NetworkRandom`, or make them use the host record keyed by spawn-point GUID [I].

`DialogueGameLogic.SetRandomConversation` (dialogue buckets, `overrideDialogueBucketId`) also uses UnityEngine.Random. The effect is cosmetic: clients may show different flavour lines [O/I].

---

## 3. Player-side assumptions and multi-human breakage

### 3.1 Player spawner GUIDs on campaign layers [O, from contract JSON]

`PlayerLanceSpawnerGameLogic.HACK_PlayerLanceGuidList` (8 GUIDs) is the whitelist used by validation and by `TurnDirector.OnDropshipAnimationComplete`:

| GUID | Shipped `player1Team` lance spawner of |
|---|---|
| `76b654a6-4f2c-4a6f-86e6-d4cf868335fe` (`Player1LanceSpawnerGuid`) | SimpleBattle, CaptureBase, Rescue, AmbushConvoy, ThreeWayBattle, FireMission, EscortSingle, all skirmish, most story/restoration |
| `5b08b8d4-ee50-4ae1-bf57-71bc4c0ee965` (`Player2LanceSpawnerGuid`) | skirmish / CoopBattle `player2Team` only. **No campaign contract has a player-2 lance.** |
| `49c80ae9-df2d-4788-a56e-3b21cf381691` | Assassinate (29/31) |
| `dafd0d98-c88a-4f90-b137-4fe5ed94ebbb` | DestroyBase, DefendBase, Assassinate (2/31), story 5 |
| `1a670982-15d5-44cf-b76b-32433c27749e` | CaptureEscort |
| `eb440f61-efce-4d2b-91b5-97a0800e74c6` | story 2 |
| `577981ac-40a8-4a8e-9c27-16e5a96d0c7a` | story 6A/6B |
| `723a18fd-385b-480c-8099-d0989293c9c7` | story 8 |

Every campaign player lance override has **4 unit spawn points**, and validation requires at least 4. Some contracts force specific player units (`GetForcedPlayer1Units()`, for example CaptureBase "TrainingDay" and some ThreeWayBattle). That is SimGame lance-configuration behaviour and can be ignored in MP [I].

**Collision with the current mod [O, src read-only]:** `EncounterLayerData_AlwaysInit_Patch` clones the P1 spawner using the *spare* whitelisted GUIDs `49c80ae9…` (P2), `dafd0d98…` (P3), `eb440f61…` (P4) and `1a670982…` (AI lance 2). It also finds P1 and P2 by the fixed GUIDs `76b654a6…` / `5b08b8d4…`. On campaign layers:
- the real player spawner can be `49c80ae9`, `dafd0d98` or `1a670982`, so a clone would duplicate a live GUID;
- there is no `5b08b8d4` spawner;
- the AI-retarget step ("AI takes Player 2's start") and the TargetsAlly clone must **not** run, because the contract's own AI lances are the opposition.

For campaign mode, find the human spawner as the override's `player1Team.lanceOverrideList[0].lanceSpawner` GUID (or the `PlayerLanceSpawnerGameLogic` whose `teamDefinitionGuid` is P1). Pick clone GUIDs from the whitelist minus that layer's own player GUID (for example `577981ac…` and `723a18fd…` are story-only) or from fresh GUIDs. Fresh GUIDs only lose the whitelist side effects (validation and the dropship-complete gate), and P1's own dropship already satisfies the gate [I].

### 3.2 Objectives: everything is `forPlayer = Player1` [O]

- Every campaign `ContractObjectiveOverride` has `forPlayer: "Player1"` (all 230 shipped files of the ten campaign types, templates included). The override does not even apply `forPlayer`; the scene value is used, and it is Player1 [O for override, I for scene].
- `CombatGameState.IsLocalPlayerTeam(TeamController)` is true only for (Player1, P1 GUID) or (Player2, P2 GUID). The mod's postfix adds P1Support↔Player1 and P2Support↔Player2. In a campaign layer, therefore:
  - P1 and P3 see the objective list (`CombatHUDObjectivesList.InitObjectives`); **P2 and P4 see none**;
  - `EncounterLayerData.OnContractObjectiveSucceeded` publishes `MissionSucceededMessage` when no contract objective `IsIncompletePrimaryObjectiveForLocalPlayer`. On P2/P4 nothing is "for local", so **the first contract objective of any kind that succeeds (even a secondary) ends the mission with Victory for P2/P4 only**, which splits the match (same failure mode as spec 08 §3).
  - Fix: in campaign co-op, treat `Player1` as local for every human GUID (P1, P2, P3, P4).
- `EncounterLayerData.OnContractObjectiveFailed` fails the mission on any primary failure, on every client equally [O, spec 05].
- The mod's `DestroyLanceObjective.GetTargetUnits` postfix (all AI units) and the `CheckForSuccess` guard **must be off in campaign mode**. Otherwise every DestroyLance objective (escorts, reinforcements, turrets, Employer allies?) would require all AI teams dead, including NeutralToAll turrets [I].
- Loss: the mod's patched `OnActorDestroyed` (all human units dead → Defeat) still applies. Vanilla campaign objectives also fail by themselves (for example `OccupyRegionObjective.CheckForFailure` when too few tagged units are left) [O].

### 3.3 Objectives and triggers keyed on player units (tags or lance) [O mechanism, ? scene data]

Designed objectives select units by tag set and optionally by lance, through `ObjectiveGameLogic.GetTaggedCombatants(CombatGameState, TagSet requiredTags[, LanceSpawnerRef requiredLance | string lanceGuid])`: an `ItemRegistry` query over `Unit` and `Building` items, then optionally `AbstractActor.LanceId == lanceGuid`. This applies to `OccupyRegionObjective` (`requiredTagsOnUnit`, `requiredLance`, `numberOfUnitsToOccupy` (0 = every living tagged unit), `durationType`/`durationToOccupy`), `GoToObjective`, `EscortXUnitsObjective`, `DefendXUnitsObjective`, `DestroyXUnitsObjective`, `EnsureUnitsSurviveObjective` (`surviveLanceSpawner`), `XTaggedUnitsMustSurviveObjective`, `AmbushChunkGameLogic.requiredTagsOnTriggeringUnit`, `RegionTriggeredArtilleryChunkGameLogic.requiredTagsOnTriggeringUnit`, and the `RegionOccupyStatusConditional`-style triggers.

Tags a human unit carries: the spawner's scene `encounterTags`, plus the **team name** that `LanceSpawnerGameLogic.BuildItemRegistry` adds (`"Player 1"`, `"Player 2"`, and spec 08's `"Player 3"`/`"Player 4"`). The tag vocabulary (`tags/EncounterTags.json`) includes `player_unit`, `player_player1`, `player_player2`. Vanilla code itself only uses `player_unit` (`EncounterLayerData.AddMagicKnolwedgeOfPlayerUnits`) [O].

Consequences [I]:
- A clone made with `Object.Instantiate` of P1's spawner (the mod's approach) **copies its scene `encounterTags`**. So objectives keyed on `player_unit` (and on `player_player1`, if the P1 spawner carries it) include the other humans automatically. The added team-name tag differs ("Player 2"…), so objectives keyed on `"Player 1"` count only P1's units.
- Objectives keyed on `requiredLance` = the P1 spawner count only P1's lance (each clone is its own `Lance`).
- Which key the scenes use is not visible [?]. Defensive patch: postfix `GetTaggedCombatants(CombatGameState, TagSet)` and the lance overload in co-op so that a query for `"Player 1"` (or for the P1 spawner's lance) also returns the other human teams' matching units.
- With every human counted, "every living unit in the evac zone" (`numberOfUnitsToOccupy == 0`) means **all humans' units** must reach it. That is intended, but slower.

### 3.4 Evac, retreat and extraction [O]

- Evac is usually an `OccupyRegionObjective` with `extractViaDropship`. In `ContractInitialize` it spawns a fly-by dropship whose owner team is hard-coded P1 (`bf40fd39…`, `DropshipGameLogic.SpawnDropshipForFlyby`). On success it despawns the occupying units (`DespawnActorMessage`, `DeathMethod.DespawnedEscaped`). Units of a non-counted human team would be left on the map, but the contract objective still completes [I].
- `DropshipExtractionChunkGameLogic` (CaptureEscort convoy embark, FireMission extraction, ThreeWayBattle ally evac): it waits for the dropship landing (`OnDropshipLanded`), then spawns lances (`spawnLancesWhenLanded`) or despawns tagged lances (`requiredTagsOnLance`), then takes off. That is **animation-timed, per client** [I risk, §3.7].
- **Retreat button:** `CombatHUDRetreatEscMenu.Init` shows "Retreat" whenever the contract type is not a skirmish (`!ContractTypeValue.IsSkirmish && !IsPriorityContract`). Retreat publishes a local `MissionRetreatMessage`, so one client would leave and the rest stay. **Hide or network it in co-op** [O/I].

### 3.5 Dialogue and cast [O]

- Fixed dialogue GUIDs: `DialogueGameLogic.missionStartDialogueGuid` `73df8d9c-a274-48fd-98c9-2bd0d7860e83`, `missionSuccessDialogueGuid` `4011a4c3-cba2-4d22-b2b3-3b19a3297ab9`, `missionFailedDialogueGuid` `d3d33d95-9ed7-4686-b9eb-954ebe51cc02`. Speakers in the shipped campaign contracts: `castDef_DariusDefault` (most lines), `castDef_SumireDefault`, `castDef_YangDefault`, `castDef_FarahDefault`, `castDef_KuritaDefault`, `castDef_Computer`, `castDef_Contract_*`, and the `castDef_TeamLeader_*` placeholders, which resolve through the team's faction (or to `castDef_None` with no faction).
- `CombatHUD.OnTriggerDialog`: an unknown GUID logs and publishes `DialogComplete` at once (which is why skirmish layers work). A known dialogue publishes `DialogueStartMessage`, then either a parallel `AsyncDialogSequence` (side panel, async triggers) or a **blocking `InterruptDialogQueueSequence`** pushed onto `StackManager`. That runs `InterruptDialogSequence`s, which wait for the player to click through (`DialogueContinueMessage`).
- `TurnDirector` waits for camera intro + player dropship + **mission-start dialogue complete** (`OnDialogueComplete` for `missionStartDialogueGuid`) before `StartFirstRound`. Each client gates locally. The MP turn barrier (spec 01/07) absorbs the different completion times [I]. With the dialogue forced async the gate still opens; see §3.6.
- Mid-mission interrupt dialogues (reinforcement warnings, `DialogResult` from triggers) are pushed on **each client's** stack and wait for **that** player. While open, that client's stack is blocked. The networked AI and human orders still arrive [?: whether queued orders run behind the dialog sequence or desync]. Mitigation: in co-op, convert interrupt dialogues to async (`TriggerDialog.Async = true`), or auto-advance them [I].
- Encounter logic that waits on `DialogComplete` (`DialogueStatusConditional`, `DialogueMatchesConditional`) advances at a **different moment on each client**. If such a trigger spawns lances or activates chunks, ordering relative to network commands can differ, which is a desync risk [I]. Converting all dialogue to async removes the wait for input, because `AsyncDialogSequence` completes without input [O code, runtime-confirmed 2026-10-26, §3.6]. Its completion moment is still per client (timers, VO length), so this desync risk shrinks but does not go away [I].
- Dialogue camera moves (`cameraFocusGuid`, distance/height) and `revealRadius` are presentation on each client [I].

### 3.6 Start-of-mission stall with async dialogue (bug 2026-10-26)

Report: solo co-op host (slot 1, AI on the same machine) on DestroyBase_StopTheSignal. After the drop the HUD shows "YOUR TURN" with a spinner. Nobody acts and there are no exceptions. The turn-order panel shows "Round 1 · Phase 5 · free movement" and no NOW row. The last Unity log lines are `CombatHud.OnTriggerDialog`, then `Dropoff`.

**What gates the first activation [O, `TurnDirector`].**
- `OnEncounterBegin` sets `ActiveTurnActorIndex = NumTurnActors - 1` and calls `CheckCameraIntroAndDropshipComplete`.
- That method needs both `hasCameraIntroCompleted` (`OnEncounterIntroComplete`) and `hasDropshipAnimationCompleted` (`OnDropshipAnimationComplete`, whitelisted player spawner only). Then it calls `ShowMissionStartDialogue`, which publishes `TriggerDialog(missionStartDialogueGuid, async: false)`.
- `OnDialogueComplete` for that GUID sets `hasMissionStartDialogCompleted`, then `CheckGameBegin` → `StartFirstRound`. **`GameHasBegun = true` is set only there.**
- `BeginNewRound(1)` sets `needsToFinishBeginRound`. `Update` waits 6 frames plus `CanAdvanceTurns()`: encounter-layer message queue empty and `CanCheckObjective()`. Then `FinishBeginRound` runs, then the `OnRoundBegin` sequences, then `BeginNewPhase(FirstPhase)`.
- Each `BeginNewPhase` / `EndCurrentPhase` uses `CheckAndFixStack`: if the **main** `SequenceStack` is not empty, it chains onto the bottom sequence's `CompletedCallback`. Parallel sequences are ignored.
- Constants: `PhaseSpecial` 1 to `PhaseAssault` 5, so `FirstPhase` 1, `LastPhase` = `NonInterleavedPhase` 5, increment +1. In free movement every unit's `BaseInitiative` is `NonInterleavedPhase`. Phases 1-4 therefore have no available units: each goes `IncrementActiveTurnActor` → `EndCurrentPhase` → next phase.
- **Phase 5 is the first phase where `IncrementActiveTurnActor` finds a team.** It sets `ActiveTurnActorIndex` and calls `SendTurnActorActivateMessage`, which in MP publishes `NetSynchronizeMessageRequest` and waits. `Team.IsActive` becomes true only in `TurnActorProcessActivation`, inside `_SendTurnActorActivateMessage` after the barrier releases.
- Matching state: "GameHasBegun, round 1, phase 5, `ActiveTurnActor` is a Team but `!IsActive`" = **waiting on the first turn barrier** [O].
- HUD [O]: `CombatHUDPhaseTrack.OnNetSnchronizeMessageRequest` enables `waitingForOtherPlayerTurnIndicator` and `enemyThinkingIndicator` (the spinner). Only `OnTurnActorActivate` clears them. The "YOUR TURN" text is the phase track's `yourTurnText` from setup or the default, not a real activation [I].
- The log order fits the dialogue path [I]: `DropshipGameLogic.DropoffUnits` (animation event) enqueues `DropshipAnimationCompleteMessage` first. That opens the gate, and `OnTriggerDialog` logs the start dialogue. `AnimationComplete` then logs `Debug.Log(currentAnimationState)` = "Dropoff".

**AsyncDialogSequence [O].**
- `CombatHUD.OnTriggerDialog` with `Async` pushes it with `AddParallelSequenceToStackMessage`, so it never blocks the main stack or `CheckAndFixStack`.
- `OnAdded` → `PublishDialogMessages`. Each line is shown on `CombatHUDDialogSideStack` with a `CombatHUDDialogItem` timer (`GetDialogueTime()`, or 30 s capped by the VO callback). `AfterDialogHide` → `PlayNextMessage` → `Finished` [I: the item's timer is not decompiled].
- `OnComplete` and `OnCanceled` both publish `DialogComplete(dialogueGuid)`. `StackManager.AddParallelSequence` cancels a running async dialogue when a new one arrives, and an added `InterruptSequence` cancels cancelable ones. Both still publish `DialogComplete`, just earlier.
- No input and no SimGame component is needed. `InterruptDialogQueueSequence` / `InterruptDialogSequence` need the `SGDialogWidget` click (`AfterDialogHide`) and block the main stack.
- **Forcing Async does not break the start gate.** `GameHasBegun == true` proves `DialogComplete` arrived [O, runtime].

**Causes, ranked.**
1. **Solo-host barrier never releases [O code, ~certain].** `PendingSynchronizedMessages.AddPendingSynchronizedMessage` evaluates `AllClientsReported(n)` only inside the loop over **existing** entries. The first report of a type creates a new entry and returns without checking. With `ServerSessions.PlayerCount == 1`, the M1 prefix (`expectedCount = 1`) is never consulted for that entry. The next report finds the entry already holds the host token and opens another one. So a solo host stalls on the very first `SynchronizedTurnDirectorTurnActorActivateMessage` in **any** mission, skirmish included. Two-player games work because the second reporter hits the loop. Spec 01 §2 "[I] solo never completes" was right; the M1 patch did not fix it. This is unrelated to dialogue.
2. Main stack held by a never-completing sequence at `BeginNewPhase(5)` (for example a `DropshipAnimationSequence` whose `AnimationComplete` never fires) [I, unlikely]. A stuck sequence would have stopped phase 1 already, and the spinner points to a pending barrier.
3. Ruled out by the panel: an AI team (turrets, Ambushers, unknown contacts) stuck thinking would be `IsActive` and show a NOW row. The dialogue gate is ruled out by `GameHasBegun`.

**Fix (server only, host) [I].**
- Postfix `PendingSynchronizedMessages.AddPendingSynchronizedMessage(NetSynchronizeMessageRequestNetworkMessage message)` (private).
- Take `_pendingSynchronizedMessageDictionary[message.MessageCenterMessageType]`. Find the first `PendingSynchronizedMessage` whose `ReportedClients.Count >= ServerSessions.PlayerCount`, remove it from the list, and call private `Relay(MessageCenterMessageType)`. Release at most one entry per call.
- Use `>=` so a dropped session cannot strand an entry. The same helper can be called after `RemoveSession(NetworkSession)` to cover the spec 08 §5 disconnect caveat.
- Keep the `AllClientsReported` prefix.
- Lockstep is unchanged: `Relay` sends the release to every session, and each client dequeues its own oldest queued message of that type (spec 01 §2). Clients need no change. A solo host sees one loopback round trip per activation.
- Dialogue: keep `CombatHUD_OnTriggerDialog_Patch` as is. Do not publish `DialogComplete` ourselves (it would double-fire) and do not skip the start dialogue.

**Runtime tests [?].**
- HBS log: "waiting for synchronized turn actor activate message" with no following `[HandleSynchronizedTurnDirectorTurnActorActivateMessage]`. After 180 s, "PendingSynchronizedMessages ... has gone stale".
- Solo plain skirmish should stall the same way before the fix.
- After the fix, check solo and 2-player campaign starts, and that the async start dialogue still plays out on both clients.

### 3.7 Camera intro and dropship [O]

The layer's intro publishes `OnEncounterIntroComplete`. The player lance's Leopard drop (`SpawnUnitMethodType.ViaLeopardDropship`) publishes `DropshipAnimationComplete`. Only a dropship whose spawner GUID is in `HACK_PlayerLanceGuidList` sets `hasDropshipAnimationCompleted`. Cloned spawners copy P1's spawn method, so each human gets a drop near P1. Their completion is ignored unless the clone GUID is whitelisted, which is harmless because P1's drop completes the gate [I].

### 3.8 Mission end, AAR and salvage [O]

- `Contract.CompleteContract` fills unit results, then returns early when `!SimGameContract`. There is no salvage, reward, reputation or `SimGameEventResult` resolution (so `OnSuccessResults` and `OnContractSuccessResults` are dead data).
- `MissionResults.Init` / `InitWidgets` take the non-sim branch (`AAR_SkirmishResult_Screen.InitializeSkirmishData`, at most 4 + 4 unit widgets; see spec 05). `Briefing.SetContractInfo` hides the contract panel when `Sim == null`.
- `CombatHUDMissionEnd` reads `Simulation` guarded [O].
- `CombatGameState`: story-mission start save only with a SimGame [O].

### 3.9 Teams and hostility [O, spec 02/05/08]

All six non-player teams already exist in MP (`AITeam`s), and the host is the only thinker (spec 03). The campaign layer's `encounterPlayStyle` is `SinglePlayer`. `CombatGameState` builds `HostilityMatrix` from `contract.Override.encounterPlayStyle` when an override exists, so a campaign override selects the **SinglePlayer** table. The mod's co-op table postfix must still apply after that constructor (H1 in spec 05) [O]. Employer and EmployersAlly are friendly to the human bloc in the co-op table, NeutralToAll is neutral, and HostileToAll is hostile to all (ThreeWayBattle's third party).

`EncounterLayerData.OverrideTeamFaction` dereferences the looked-up `Team` without a null check, which is fine because all eight teams exist [O].

---

## 4. Per mission type

Layer and map counts are from the MDD (`IncludeInBuild = 1`). "Base" means maps not listed in `ContentPackItem`. Contracts are the files in `data/contracts/<type>` minus `_Template`.

| Type (ID) | Layers / base maps | Contracts | Specific mechanics | Co-op / MP notes |
|---|---|---|---|---|
| SimpleBattle (3) | 105 / 43 | 32 | Target `Lance_Enemy_OpposingForce` + `Lance_Enemy_Ambushers` (both Tagged `lance_type_*`), one bonus ambush chunk `181d617b…`, two DestroyLance-type objectives | **Good.** Closest to skirmish. P1 spawner `76b654a6`. Only Darius dialogue |
| DestroyBase (6) | 33 / 25 | 20 | Turret lance `Lance_Enemy_BaseTurrets` (turrets inherit from a lance), garrison and ambush lances, base buildings to destroy (tagged buildings, structure scaled by difficulty via NetworkRandom), evac | **Good–risky.** P1 spawner `dafd0d98` (clone-GUID clash). Evac counting (§3.3) |
| CaptureBase (7) | 31 / 26 | 25 | Scout/occupy region with a duration (`OccupyRegionObjective` durationType rounds), counter-attack waves, turrets, `TrainingDay` forced player units in some | **Risky.** Occupy counts may need all/any human units (§3.3) |
| CaptureEscort (8) | 19 / 15 | 26 | Employer convoy `Lance_Friendly_Escort` (vehicles, `unit_noncombatant`), rally region, `EscortXUnitsObjective`, two extraction overrides, a dropship embark (`DropshipExtractionChunkGameLogic`) | **Hard.** Escort AI on Employer team (host-thought), dropship-timed despawn/spawn, P1 spawner `1a670982` (clash) |
| Rescue (9) | 32 / 25 | 21 | Secure a region to "recover" (tags applied to an occupier via `applyTagsToOccupiers`), carrier must survive (`XTaggedUnitsMustSurvive`), evac | **Risky.** The carrier tag goes to whichever unit occupies, which works for any human only if occupy counts humans other than P1 |
| Assassinate (10) | 32 / 25 | 30 | Target VIP lance `Lance_Enemy_AssassinationTarget`, escape chunk (target flees to a region), ambush chunk; 2 contracts use the DefendBase-style template | **Good–risky.** P1 spawner `49c80ae9` (clashes with the mod's P2 clone GUID). Escape region timing is AI (host) |
| DefendBase (11) | 18 / 12 | 18 | Employer/Neutral base turrets (`Lance_Friendly_BaseTurrets`, `Lance_Neutral_BaseTurrets`), defend tagged buildings (`DefendXUnitsObjective`), 3 attack waves (spawn by timer/trigger), escort APCs | **Risky.** Many triggered spawns. Building-tag objectives are team-agnostic (good). P1 spawner `dafd0d98` |
| AmbushConvoy (15) | 22 / 17 | 26 | Target convoy `Lance_Enemy_Convoy` on a route (vehicles with patrol/flee BT), "stop from escaping" region, bodyguard and ambush lances, recon, evac | **Good–risky.** Convoy AI on host. Escape-region success is deterministic per order stream |
| ThreeWayBattle (52) | 20 / 15 | 21 | HostileToAll third party, Employer + EmployersAlly lances with escape objectives, ~70 objectives and 18 optional chunks driven by hidden timers and flags, 5 extraction overrides | **Hard.** Most trigger logic, most dialogue (≈1500 lines across contracts), several AI factions |
| FireMission (50) | 10 / 8 | only `FireMission_Template` loose. The MDD lists 14 (`FireMission_*`, `c_fp_*`), which ship inside DLC content | `ArtilleryObjective` (region strikes after a timer, `ArtilleryObjectiveSequence`), beacon regions, kill-team timers, anti-air turrets, dropship extraction | **Hard / DLC.** Artillery VFX timing uses UnityEngine.Random, but hit rolls use `AttackDirector.GetRandomFromCache` [O] (believed synced [I]). Contract overrides need DLC ownership on every client [?] |
| AttackDefend (53) | 13 / 8 | none loose. The MDD lists 11 (`AttackDefend_*`, `siegebreaker_*`), which ship in DLC content | unknown (no override to read) | **Hard / DLC** [?] |
| ArenaSkirmish (4) | 21 / 12 | — | MP-only, `IsMultiplayer=1` | current mod mode |

Without the owning DLC, a type whose overrides are DLC-only falls into the "`<Type>_Default` not found" exception (§1.3 step 5). Gate FireMission and AttackDefend on all clients owning the content [?: which DLC; the manifests are inside the bundles]. DLC maps (`flashpoint`, `urbanwarfare`, `heavymetal` in `ContentPackItem`) need the same check.

---

## 5. Existing SimGame-free paths (templates)

- **`UI.SkirmishSettings_Beta`** (live SP skirmish): it picks the map's first encounter whose `ContractTypeValue.IsSkirmish`, builds `new Contract(map, path, layerGuid, type, game, null, null)`, sets lances, `Accept()`, `LaunchContract`. No override, so it is skirmish-only [O].
- **`UI.SkirmishMenu`** (older dev menu): `PopulateLocalMaps` lists **SP procedural and MP** layers (`MetadataDatabase.GetReleasedMapsAndEncounters(includeSinglePlayerProcedural, includeMultiplayer, includeOwnershipCheck)`), and `OnMapStartClick` builds a Contract with **no override** for any selected layer. For a campaign type that fails in `BeginRequestResources` (no `<Type>_Default`). `SetSimContract(Contract)` takes a prepared contract (`presetContract`). Whether the menu is reachable in shipped builds is unknown [?]. It is a near-template, not a working one [O].
- **`UI.DebugContractInjector`**: it loads `dataManager.ContractOverrides.Get(Contract_MDD.ContractID).Copy()`, sets `difficulty` and `mapMood`, builds `new Contract(map.MapName, map.MapPath, layer.EncounterLayerGUID, type, game, override, gameContext, fromSim:true)`, then `SimGameState.PrepContract(...)` and optionally `Override.SetupContract` + `GenerateUnits(dm, sim.CurrentDate, sim.CompanyTags)`. This is the **closest template**. It needs a SimGame only for `fromSim:true`, `PrepContract` (instance method) and the date/tags [O].
- `ContractOverride.SetupTestContract(int difficultyAdjustment, Contract, DataManager, Dictionary<string,int> teamFactions)`: assigns factions, sets `finalDifficulty = difficulty + adjustment` and runs mad-libs **without a SimGame**. No callers ship [O]. A ready-made "prep without SimGame" (it does not set `Contract.Difficulty`, and the GameContext must be prepared first).
- `DynamicLanceTester` and `ContractOverride.ValidateLancesAndUnits(int difficulty, bool skipPlayerUnits)`: editor and validation helpers that load LanceDefs from `Assets/StreamingAssetsSource/...` paths. Not usable at runtime [O/I].
- `CoopBattle` (type 200, `IsMultiplayer=0`, `IsPublished=0`, no layers): HBS's unfinished co-op type. Its overrides (`CoopBattle_Default`, `CoopBattle_EckTest`) use `encounterPlayStyle: MultiPlayerCoOp`, contract objectives for **both** Player1 and Player2, P1 `76b654a6` / P2 `5b08b8d4` Manual lances, and one Target lance `fddf5e8b…`. It confirms the intended model: one objective set per player controller [O].

**Recommended SimGame-free prep sequence** (host, in the lobby) [I]:
1. Pick the layer (`MapAndEncounters` from `GetReleasedMapsAndEncounters(true, false, true)`, filtered to the chosen type and to content all clients own) and a non-template `Contract_MDD` of that type.
2. `ovr = DataManager.ContractOverrides.Get(id)` (request a load first if it is not resident).
3. `c = new Contract(mapName, mapPath, layerGuid, ContractTypeEnumeration.GetContractTypeByInt(id), game, ovr, game.GlobalGameContext, fromSim:false, difficulty: chosen)`.
4. `c.AddTeamFaction` for all eight GUIDs (P1/P2 from `FactionEnumeration.GetPlayer1sMercUnitFactionValue()` / `GetPlayer2sMercUnitFactionValue()`, AI teams from `FactionEnumeration.ProceduralContractFactionList` or fixed choices). Add a `Company` context object.
5. `c.SetupContext()`, then `c.Override.GenerateUnits(dm, null, null)`, then poll `IsRequestingUnits()`.
6. Record the resolution (§2.3 A) and the faction ids. Send them with the start.
7. On every client including the host: install the override plus faction ids plus difficulty on the received `Contract` (§2.3 last paragraph) before `Begin()`, and apply the record instead of generating.

---

## 6. Patch and work list for campaign co-op

| # | Target | Kind | Purpose | Tag |
|---|---|---|---|---|
| C1 | `Contract.Begin()` (or `GameInstance.LaunchContract(Contract, string)` prefix) | Prefix | Clients: copy `GlobalGameContext`, add `Company`, `SetFinalDifficulty`, `SetContractOverride(override)` from the host's override ID before resources are requested | O targets / I design |
| C2 | `ContractOverride.GenerateUnits(DataManager, DateTime?, TagSet)` | Prefix (co-op campaign) | Skip random generation. Write the host record into the `selected*` fields and blind-load each unit/pilot/heraldry def | O / I |
| C3 | `LanceSpawnerGameLogic.InitializeTaggedLance()`, `UnitSpawnPointGameLogic.ContractInitialize()` tagged branches | Prefix | Deterministic selection (NetworkRandom or host record) for leftover tagged spawners | O / I |
| C4 | `CombatGameState.IsLocalPlayerTeam(TeamController)` | Extend existing postfix | Campaign: `Player1` is local for all four human GUIDs (objective list and Victory gate) | O |
| C5 | `ObjectiveGameLogic.GetTaggedCombatants(CombatGameState, TagSet)` and `(…, TagSet, string lanceGuid)` | Postfix (co-op campaign) | A `"Player 1"` tag or the P1 lance also matches units of the other human teams | O mechanism / ? need |
| C6 | `EncounterLayerData_AlwaysInit_Patch` (mod) | Edit mod code | Campaign mode: locate the P1 spawner from the override; clone GUIDs must avoid the layer's own player GUID; no AI retarget/clone | O |
| C7 | `DestroyLanceObjective` co-op patches (mod) | Edit mod code | Disable in campaign mode | O |
| C8 | `CombatHUDRetreatEscMenu.Init` and the `ActionButtonResult` reset | Postfix | Hide Retreat in MP co-op (or network a team-wide retreat) | O |
| C9 | `CombatHUD.OnTriggerDialog(MessageCenterMessage)` | Prefix | Co-op: force `TriggerDialog.Async` (or auto-advance interrupts) so dialogue never blocks one client's stack | O target / ? effect |
| C10 | Lobby | Mod UI | Mission-type picker; only types/maps whose content every client owns; difficulty → `finalDifficulty` | I |

## 7. Open questions [?]

1. Do the campaign scenes key evac/occupy/ambush/survive on `player_unit`, `"Player 1"` or the P1 lance? A runtime dump of each objective's `requiredTagsOnUnit` / `requiredLance` on one layer per type would settle C5.
2. Do networked commands that arrive while a blocking interrupt dialogue is on a client's stack execute, wait, or desync?
3. Does `ContractOverride.ToJSON()` produce a payload that is safe to send (the `contract` back-reference, size)?
4. Which DLC carries the FireMission and AttackDefend overrides, and do non-owners have the unit/map assets at all?
5. Dropship-landing-timed logic (`DropshipExtractionChunkGameLogic`, flyby evac): can its per-client timing reorder spawns relative to network commands?
6. Is `UI.SkirmishMenu` reachable in the shipped build?
