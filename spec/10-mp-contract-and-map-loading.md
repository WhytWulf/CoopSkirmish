# 10 - MP contract construction, map choice and combat load (and how to swap in a campaign mission)

Status tags: **[O]** = observed in decompiled Assembly-CSharp (C# or IL) or in shipped data. **[I]** = inferred, not verified at runtime.

Builds on spec 02 (§1.3 settings sync, §2.1 server contract build), spec 05 (§1 combat load order) and spec 06 (§1 `CheckForGameStart`, the armed `Contract.Accept` prefix). This spec covers four things:
- where the MP map and encounter come from;
- how the match `Contract` is built and sent;
- the load path from that contract to a running combat;
- what would have to change so a co-op lobby can play a campaign mission type (SimpleBattle, Assassinate, DestroyBase, ...) on a `mapGeneral_*` map.

Sources read:
- `BattleTech.Data.MapsAndEncounters_MDDExtensions`, `MapAndEncounters`, `Map_MDD`, `EncounterLayer_MDD`, `ContractTypeValue`, `ContractTypeEnumeration`, `Framework.ContractType`;
- `UI.SkirmishLobbyConfigurationPanel`, `UI.MultiplayerSkirmishLobby`, `UI.GameBrowser`, `Network.Services.BattleTechMatchmakingAPI`;
- `Network.Models.MultiplayerLobbySettings`, `Network.Models.Messages.GameContractNetworkMessage`, `Network.Server.BattleTechServerInstance`, `Network.Client.GameContractMessageHandler`, `Network.LoopbackEndpoint`;
- `Contract`, `ContractGenerator`, `GameInstance`, `CombatGameState`, `LevelLoadRequestListener`, `LevelLoader`, `BattleTechResourceLoader`/`BattleTechResourceLocator`, `Data.LoadRequest`;
- `UI.Briefing`, `EncounterLayerParent`, `MapMetaDataExporter`, `EncounterLayerData`;
- `Framework.ContractOverride`, `LanceOverride`, `UnitSpawnPointOverride`, `LanceSpawnerGameLogic`, `UnitSpawnPointGameLogic`;
- `UI.DebugContractInjector`, `UI.SkirmishMenu`, `UI.CombatHUDObjectivesList`, `UI.CombatHUDRetreatEscMenu`, `UI.ObjectiveBeacon`, `UI.CombatHUDMoraleBar`, `UI.MissionResults`, `Data.MPDataHash`/`DataManager.GetMPDefHash`.

Data read: `reference/data/MDD/MetadataDatabase.db` (tables `Map`, `EncounterLayer`, `ContractType`, `EnumValue`, `Contract`, `EncounterPlayStyle`, `ContentPack`, `ContentPackItem`) and `reference/data/contracts/**`. I also copied two campaign layer files from the install into `C:\Temp\bt_layers\campaign\`: `mapGeneral_frigidSteppes_iTnd_encGeneral_{Battle,Assassinate}_LayerData.bin`. Whole-assembly cross-references came from an IL dump of `Assembly-CSharp.dll` (`ilspycmd -il`).

---

## 1. Lobby: where the map and encounter come from

### 1.1 Map list source [O]
- The host's lobby panel is `SkirmishLobbyConfigurationPanel`. Its `public void LoadMultiplayerMaps()` fills the map dropdown from `MetadataDatabase.Instance.GetReleasedMapsAndEncounters(includeSinglePlayerProcedural: false, includeMultiplayer: true, includeOwnershipCheck: true)`.
  - That method is an extension method in the static class `BattleTech.Data.MapsAndEncounters_MDDExtensions`, signature `List<MapAndEncounters> GetReleasedMapsAndEncounters(this MetadataDatabase, bool includeSinglePlayerProcedural, bool includeMultiplayer, bool includeOwnershipCheck)`.
- What that query does:
  - It joins `EncounterLayer`, `ContractType` and `Map`.
  - It keeps rows where `EncounterLayer.IncludeInBuild = 1`, `Map.IncludeInBuild = 1` and `ContractType.IsPublished = 1`.
  - With `includeMultiplayer` only, it also requires **`ContractType.IsMultiplayer = 1`**.
  - With the ownership check, it left-joins `ContentPackItem` (on `ContentPackItemID = MapID`) and `ContentPack`, and keeps rows where `ContentPack.IsOwned = 1 OR IS NULL`. A map that isn't in any content pack therefore always counts as owned.
  - It orders by `Map.FriendlyName`.
  - The rows are grouped per `MapID` into `MapAndEncounters` objects, one `Map_MDD` plus a list of `EncounterLayer_MDD`. **Each `MapAndEncounters` holds only the layers that passed the contract-type filter.** A map with both arena and campaign layers would list only its arena layers.
  - **[O] Side note:** with `includeSinglePlayerProcedural: true, includeMultiplayer: false`, the method emits an unbalanced `AND(ct.IsSinglePlayerProcedural` fragment. Only the legacy `SkirmishMapModule` calls it that way. **[I]** That SQL would fail. The mod should not reuse that overload for an SP-type list. Use `GetReleasedMapsAndEncountersByContractTypeAndOwnership(int contractTypeID, bool includeUnpublishedContractTypes)` instead, or the `...BySinglePlayerProceduralContractTypeAndTags` variant.
- **[O] MDD contents.** `ArenaSkirmish` (ID 4) is the only contract type with `IsMultiplayer = 1`. Counting only rows where both `IncludeInBuild` flags are 1, it has 20 layers on 15 maps.
  - The arena maps carry only ArenaSkirmish layers. For example, `mapArena_bigLoch_vHigh` has 3 layers, all of type 4.
  - So the MP lobby **can only ever offer ArenaSkirmish layers on arena/multi-purpose maps**.
- Default selection: `GetDefaultMapSelection` picks `ApplicationConstants.DefaultMultiplayerMapName`.
- Mood list: `UpdateMoodList` asks `MetadataDatabase.GetSupportedMoodsForBiome(selectedMap.Map.BiomeSkinEntry.BiomeSkin, tags)` for the moods that fit the map's biome, and `GetDefaultMoodSelection` uses `ApplicationConstants.DefaultMultiplayerMoodName`.
- **There is no encounter picker.** The lobby picks a whole `MapAndEncounters`. The server later takes the first layer whose contract type is a skirmish (§2.1).

### 1.2 What the lobby settings carry [O]
- `MultiplayerSkirmishLobby.GetLobbySettings` sets `MultiplayerLobbySettings.Map = _lobbyConfigurationPanel.SelectedMap` (the `MapAndEncounters` object behind the dropdown item) and `Mood = SelectedMood` (a `BattleMood`).
- Networked members, all `SerializationTarget.Networking`:
  - **`MapAndEncounters`:** `Map` (a `Map_MDD`) and the private `SerializedEncounters` (a `List<EncounterLayer_MDD>`). `_activeEncounterIdx` / `ActiveEncounter` is **not** serialized.
  - **`Map_MDD`:** `MapID`, `FriendlyName`, `Version`, `BiomeSkinID`, `TagSetID`, `MapPath`, `IncludeInBuild` and `Weight`. `MapName` is derived: it is the file name of `MapPath` without its extension, for example `mapArena_bigLoch_vHigh`.
  - **`EncounterLayer_MDD`:** `EncounterLayerID`, `MapID`, `Name`, `FriendlyName`, `Description`, `BattleValue`, `ContractTypeID`, `EncounterLayerGUID`, `TagSetID` and `IncludeInBuild`. `ContractTypeValue` is resolved lazily on each machine with `ContractTypeEnumeration.GetContractTypeByInt(ContractTypeID)`, and `ContractTypeRow` with `MetadataDatabase.SelectContractTypeByID`.
- Transport: spec 02 §1.3 covers this.
  - The host sends `GameContractNetworkMessage{ContractType = GameUpdate, Settings}`. The server stores `SessionState.LobbySettings` and forwards the message.
  - A newly joined guest gets a GameUpdate too.
  - On a guest, `MultiplayerSkirmishLobby.OnLobbySettingsUpdate` calls `SkirmishLobbyConfigurationPanel` with `SelectedMap = settings.Map`. The setter matches by `Map.MapName` against the **guest's own** ownership-filtered MP list. With no match, it leaves the dropdown alone and only refreshes moods, which is cosmetic.
- Matchmaking and the game browser identify the lobby map only by `FriendlyName`:
  - `BattleTechMatchmakingAPI` resolves `engi.Map` by `FriendlyName` against `GetReleasedMapsAndEncounters(false, true, includeOwnershipCheck: false)`.
  - `GameBrowser` builds its map filter from the same MP list.
  - **[I]** A non-MP map in `LobbySettings.Map` would show in the browser with a null `Map`.

---

## 2. Building the match contract (server only)

### 2.1 `BattleTechServerInstance.CheckForGameStart` [O]
This complements spec 06 §1.2.
- **Layer choice:** the server takes `SessionState.LobbySettings.Map.Encounters.FirstOrDefault(x => x.ContractTypeValue.IsSkirmish)`. That lambda compiles to `BattleTechServerInstance.<>c.<CheckForGameStart>b__30_1`. `ContractTypeValue.IsSkirmish` is just `ID == 4`.
  - If no layer matches, the method returns **after** it has already set `gameStarted = true` and the lobby type to InGame, so the lobby is stuck.
- **Construction:** the server calls `new Contract(Map.Map.MapName, Map.Map.MapPath, layer.EncounterLayerGUID, ContractTypeEnumeration.GetContractTypeByInt(layer.ContractTypeID), game: null, contractOverride: null, baseContext: null)`.
  - With `game == null`, the contract has no `dataManager`/`messageCenter`, `Override` is null, and `GameContext` is a new empty context.
  - The constructor stores `contractTypeID = contractTypeValue.Name`, the string `"ArenaSkirmish"`, plus `mapName`, `mapPath` and `encounterObjectGuid`. It sets `State = Negotiable`.
  - It also calls `Contract.GetMood(mapPath, null)`, which picks a random biome mood with `UnityEngine.Random`. The server then overwrites `contract.mapMood` with `LobbySettings.Mood.Name`.
- **Lances:** `contract.Lances.Clear("")`, then each session's lance is added. The mod's Accept prefix rebuilds them per slot and adds the AI units (`src/CoopSkirmish/Patches/ServerStartPatches.cs`; spec 06 §1.4, spec 07).
- **`contract.Accept(false)`:** it requires `IsValid`, which is a non-empty `encounterObjectGuid`, a non-empty `mapPath` and `Lances.LanceValid`. It then sets `State = Finalized` and calls `PopulateContext()`.
  - It publishes `ReportContractAcceptedMessage` only when `BattleTechGame != null`, which is never the case on the server.
  - **Nothing in Accept looks at the contract type or the map.**
- **Send:** for each session, `GameContractNetworkMessage{ContractType = StartGame, Contract, Settings}`.
  - `GameContractNetworkMessage.ContractOverrideId` is a networked `string` whose constructor default is `"SimpleSkirmish_Default"`. **The server never sets it, and the client never reads it** (§3.1).
- **No ContractOverride is ever involved in MP.** `data/contracts/arenaskirmish/ArenaSkirmish_Default.json` (`encounterPlayStyle: MultiPlayerVersus`, P1/P2 spawners) ships and has an MDD `Contract` row, but no code path loads it for MP (§3.2).

### 2.2 What survives the wire [O]
`Contract` members tagged `Networking`:
- `mapName`, `mapPath`, `mapMood`, `mapMoodIndex`, `encounterObjectGuid`;
- `contractTypeID` (string);
- `lanceConfiguration` (`LanceConfiguration`, with each `SpawnableUnit` carrying full MechDef/PilotDef JSON);
- `lanceDefinitions` (`List<string>`), `teamFactions`, **`teamFactionIDs`** (`Dictionary<string,int>`);
- `internalName`, `internalShortDescription`, `internalLongDescription`;
- `State`, `TheMissionResult`, `IsGoodFaithEffort`;
- the legacy enum property `ContractType`. **This is never assigned anywhere in `Contract`, so it stays `INVALID_UNSET`.**

What does not travel:
- `Override`, `OverrideID` and `serialziedContractOverride` are **SaveGame-only**. `[PreSerialization]` logs "No ContractOverride detected ... If this is multiplayer, ignore this error". **A ContractOverride cannot ride in the StartGame contract.**
- `spawnOverrides`, `supportUnits` and `abilityDefinitions` are SaveGame-only as well.

On the receiving end:
- **Every client, the host included, receives a deserialized copy.** `LoopbackEndpoint.SendMessage/ReceiveMessage` carry `byte[]`, so the host's own client also goes through `Serializer`.
- `[PostDeserialization] PostDeserialize` binds `dataManager`, `messageCenter` and `BattleTechGame` to the local `UnityGameInstance.BattleTechGame`. It creates a fresh empty `GameContext` and sets `Override = serialziedContractOverride`, which is null after a network read.
- `Contract.ContractTypeValue` resolves `contractTypeID` by **name** through `ContractTypeEnumeration.GetContractTypeByName`, so each client does the same lookup in its own MDD.

**[I]** `BattleTech.DataObjects.ContractDataContract` and its siblings are protobuf-style generated classes. They include a field for `Override`. Spec 01 established that the wire format is `BattleTech.Serialization.Serializer` driven by the `[SerializableMember]` attributes, so the attribute list above is the authoritative one.

---

## 3. Load path from contract to combat (every client)

### 3.1 StartGame handling [O]
1. `Network.Client.GameContractMessageHandler.HandleMessage` handles `StartGame`:
   - stores `ActiveSession.Settings`;
   - pauses audio;
   - calls `LoadingCurtain.ExecuteWhenVisible(...)`, which later calls the private `LaunchContract(Contract contract, string contractResourceId, string localTeamGuid)` with `contractMessage.ContractOverrideId` and `ActiveSession.TeamGUID`;
   - calls `LoadingCurtain.ShowUntil(() => LevelLoader.InterstitialLoaded)`.
2. That private `LaunchContract` ignores `contractResourceId`. It calls `UnityGameInstance.BattleTechGame.LaunchContract(contract, localTeamGuid)` and then `UIManager.PoolAllModules()`.
3. `GameInstance.LaunchContract(Contract, string playerGUID)` runs only when `Combat == null`:
   - It creates `new CombatGameState()`.
   - `FirstTimeInit(contract, this, playerGUID)` → `_Init` sets `ActiveContract` and `LocalPlayerTeamGuid`.
   - `_Init` calls `MapMetaData.LoadMapMetaData(contract, dm)`.
   - It then calls **`HostilityMatrix = new HostilityMatrix(this, contract.Override?.encounterPlayStyle ?? SinglePlayer)`**.
   - Finally it calls **`contract.Begin()`**.
   - **The Override must therefore already be on the contract before `GameInstance.LaunchContract` runs** if it is to affect the play style. The mod's hostility postfix (spec 05 §4) makes this moot for hostility itself.

### 3.2 `Contract.Begin` → `BeginRequestResources(generateUnits: true)` [O]
`Begin` only proceeds when `Accepted`, which is `State == Finalized && IsValid`. `State` is networked, so this holds on clients. `BeginRequestResources` then has three branches:
- **(a) `Override == null && !IsSkirmish && !IsInvalidUnsetRow`.**
  - It logs "Eck didn't think this could happen anymore" and calls `RequestDefaultContractOverride()`. That loads the ContractOverride with ID `$"{ContractType}_Default"` using the legacy enum property. **For any freshly built contract this is `"INVALID_UNSET_Default"`**, because the enum is never assigned (§2.2).
  - `OnRetrieveContractComplete` then throws in either case:
    - it throws when the returned id does not match;
    - when the id does match, it calls `Begin()` again only if the contract is **not** accepted, and otherwise throws `InvalidOperationException`.
  - **Conclusion: a non-skirmish contract without an Override cannot load.** Shipping an MP contract with a campaign `contractTypeID` and no Override fails here on every client. **[I]** The legacy `SkirmishMenu.GenerateContract` has the same flaw for SP layers.
- **(b) `Override != null`.**
  - It calls `Override.GenerateUnits(dataManager, simDate: null, companyTags: null)` and then, synchronously, `OnOverrideDepdenciesComplete`.
  - `GenerateUnits` only runs when `player1Team.lanceOverrideList[0]` is null or has an empty `selectedLanceDefId`. **[O]** It indexes `[0]`, so player1Team needs at least one lance override, and every shipped campaign override has one.
  - It generates each of the eight teams: `TeamOverride.GenerateTeam` → `LanceOverride.GenerateLance/RequestLance` → `UnitSpawnPointOverride.GenerateUnit`/`RequestPilot`.
- **(c) Otherwise** (skirmish), it marks the override dependencies complete.

After the branch:
- **In MP, every `SpawnableUnit` in `Lances`** gets `FromJSON()` and `RequestDependencies` (an injected dependency load). The general load list follows: default pilot, cast defs, dialogue, the Leopard prefab, and all BuildingDef, FactionDef, ColorSwatch, Texture2D, HeraldryDef, RegionDef and DialogBucketDef.
- `RequestResourcesComplete` → `InitUnit` for each lance unit → `AllDependenciesReady()`. When mechs and override dependencies are done, it publishes **`LevelLoadRequestMessage(mapName, mapPath, encounterObjectGuid, "Interstitial_Briefing")`**, once.

### 3.3 Scene load [O]
- `LevelLoadRequestListener.OnRequestLevelLoad` looks up AssetBundle manifest entries for `request.MapName` and for the interstitial with `ResourceLocator.EntryByID(id, AssetBundle)`.
  - That signature defaults `filterByOwnership = false`. Base-manifest entries always resolve, and content-pack entries resolve when unfiltered.
  - It creates a `LoadRequest` with `filterByOwnership: true`, but each `AddBlindLoadRequest(AssetBundle, id, false)` passes `false` per request. **So no DLC ownership check applies to loading the map scene.**
  - **[I]** That assumes the DLC map bundles are present in every install, which is the case for HBS content packs.
- Then `LevelLoader.LoadScene(MapName, "Interstitial_Briefing")` runs. The `Loading` scene goes through `Empty`, loads the interstitial additively, then loads the **scene named exactly `mapName`** in Single mode, and unloads the rest.
- The scene is identified **only by `mapName`**. `mapPath` is used for MDD lookups such as biome and mood.

### 3.4 Briefing interstitial [O]
- `UI.Briefing` is the module in `Interstitial_Briefing`. It publishes **`InitializeContractMessage(UnityGameInstance.BattleTechGame.Combat)`** from its private `InitializeContract()`. This answers the open [I] in spec 05 §1 step 5.
- `Briefing.Init`:
  - calls `objectivesList.Init(activeContract.Override)`;
  - calls `SetContractInfo(contract, Simulation)`, which hides the contract panel when `Sim == null` **or** `ContractTypeValue.IsSkirmish`, so a campaign type without a sim is fine;
  - chooses heraldry by `ActiveSession.IsHost`.
- In MP the start text becomes "WAITING FOR OTHER PLAYER", and the mood is set from `contract.mapMood` through `MoodController.SetMoodByName`.

### 3.5 Encounter layer selection by GUID [O]
`EncounterLayerParent.InitializeContract(MessageCenterMessage)`, the private handler for `OnInitializeContract`:
1. `GetLayerByGuid(contract.encounterObjectGuid)` searches **the scene's own** `EncounterLayerData` children, including inactive ones, for a matching `encounterObjectGuid`. On no match it logs `"no Encounter Layer"+guid` and returns, and the load never completes.
2. It activates that layer and calls `MapMetaDataExporter.LoadMapMetaDataV2(combat.MapMetaData, guid, dm)`:
   - `LoadMapMetaDataOnly` reads the `TerrainData` resource `"<mapName>_TerrainData"`.
   - For each `encounterLayerIdentifierList` entry whose `encounterLayerGuid` matches, `LoadEncounterLayerDataV2` resolves the `LayerData` resource through `GetEncounterLayerDataName(identifier.name)`, giving the file `<mapName>_<layerName>_LayerData.bin`.
   - It deserializes that file (`SerializationTarget.Exported`) **into the scene object with that GUID** and loads `_RaycastInfo.bin` and the incline mesh.
3. It calls `SelectEncounterLayerByGuid`, then `AlwaysInit`, then `BuildItemRegistry` (the 11 teams; spec 05).
4. **Only if `contract.Override != null`:** `ApplyContractOverride(override, false)` and `OverrideTeamFactions(override, TurnDirector)`.
   - Every override element is matched to a layer object **by encounter-object GUID** (`SafeGetEncounterObjectByGuid`). That covers contract objectives, objectives, chunks, dialogue, buildings and lance spawners plus their unit spawn points.
   - The units an AI lance spawner will spawn come from the override: `LanceSpawnerGameLogic.ApplyContractOverride` copies `selectedLanceDefId`/`selectedLanceDifficulty`, and `UnitSpawnPointGameLogic.ApplyContractOverride` copies `selectedUnitDefId`, `selectedUnitType` and `selectedPilotDefId`.
5. `ContractInitialize()`: a `PlayerLanceSpawnerGameLogic` takes its units from `Contract.Lances.GetLanceUnits(teamDefinitionGuid)`. Plain `LanceSpawnerGameLogic`s **do not read `Contract.Lances`**.

So the only inputs to the load are:
- the `mapName` scene, which ships its own `EncounterLayerData` GameObjects;
- the `encounterObjectGuid`, which picks one of them and its `.bin`;
- `Contract.Lances`, for player spawners;
- the `Override`, for everything that makes a campaign mission a mission: objectives, AI lances, chunks, dialogue and factions.

### 3.6 Every place that assumes ArenaSkirmish or MP
Found from whole-assembly callers of `ContractTypeValue.get_IsSkirmish`, `ContractTypeValue.get_IsMultiplayer`, `GameInstance.get_IsMultiplayer` and `EncounterLayerData.CheckIfMultiplayer` [O]:

| Site | Check | Effect for a campaign type in MP |
|---|---|---|
| `SkirmishLobbyConfigurationPanel.LoadMultiplayerMaps` (and `GameBrowser`, `BattleTechMatchmakingAPI`) | SQL `ct.IsMultiplayer = 1` | Campaign layers and maps are never listed. **Hard (UI)** |
| `BattleTechServerInstance` `<CheckForGameStart>b__30_1` | `IsSkirmish` | No skirmish layer in `LobbySettings.Map`, so the start aborts. **Hard** |
| `Contract.BeginRequestResources` | `!IsSkirmish && Override == null` | Throws (§3.2). **Hard**: an Override is mandatory |
| `UI.CombatHUDObjectivesList.Init` | uses `Override.contractObjectiveList` if Override is set, else `IsSkirmish` gives a single "Destroy Enemy Lance" | With an Override it shows the mission's objectives. Fine |
| `UI.CombatHUDRetreatEscMenu.Init` / `OnActionButtonResult` / `Update` | `isArena = IsSkirmish` | **The Retreat button appears** for non-arena types. **[I]** Retreat is not designed for MP, so hide it in co-op |
| `UI.Briefing.SetContractInfo`, `UI.LanceHeaderWidget.SetBriefingScreenData` | `IsSkirmish` or Sim null | Cosmetic. Sim is null, so the info panel stays hidden |
| `Analytics.BattleTechAnalyticsConstants.GetCurrentGameMode` | `IsSkirmish`, `IsMultiplayer` | Analytics only |
| `UI.ObjectiveBeacon.ShouldShowSuperMarker` / `ShouldUpdateSuperMarkerPosition`, `UI.CombatHUDMoraleBar.OnActivationComplete` | `EncounterLayerData.SupportedContractTypeValue.IsMultiplayer`, the **layer's** own type | A campaign layer behaves like SP: beacons hide after the first contact, and the morale tooltip refreshes. Cosmetic |
| `CombatGameState._Init` | `Override.encounterPlayStyle` | Campaign overrides say `SinglePlayer`, so the SP hostility table is picked. Already replaced by the mod's hostility postfix |
| `EncounterLayerData.CreatePlayerOneTeam` / `CreatePlayerTwoTeam` | `CheckIfMultiplayer()` (network active) | Unchanged: P2 is human in MP whatever the type |
| `UI.MissionResults` | branches on the Simulation | **[I]** Without a Sim it uses `AAR_SkirmishResult_Screen`, as today |

Things I checked that are **not** gated in the load path [O]:
- the layer's `encounterPlayStyle` (only the editor-side `Validate` reads it);
- map tags;
- `ContractTypeValue.IsMultiplayer` of the contract;
- DLC ownership of the scene or layer data (§3.3).

Ownership matters only for:
- the host's map list;
- the DataManager's `filterByOwnership` default on def loads. **[I]** That affects DLC mechs or pilots, not maps.

---

## 4. Determinism: does every client resolve the same thing?

### 4.1 Deterministic from the StartGame message plus local data [O]
- Contract type: the name is resolved through the local MDD enum table.
- Scene: by `mapName`.
- Encounter layer: by GUID, from the scene's own objects plus the `.bin`.
- Terrain and map metadata.
- Team list: always 11.
- Player spawner contents: from `Contract.Lances`.
- `ApplyContractOverride`: a pure GUID-keyed copy, **if every client applies an identical, already-resolved Override**.
- `mapMood`: networked.

### 4.2 Not deterministic [O]
- **`ContractOverride.GenerateUnits`** for any lance that is `lanceDefId == "Tagged"` (`LanceSpawnerGameLogic.LanceDef_Tagged`). It goes through `LanceOverride.SelectTaggedLanceDef`, which shuffles the matching `LanceDef_MDD`s.
- The same applies to units and pilots that are `"Tagged"` or `UseLance` under a tagged LanceDef (`UnitSpawnPointOverride.SelectTaggedUnitDef` / `SelectTaggedPilotDef`), and to dynamic-difficulty lances (`LanceDef.Difficulty == -1`, which shuffles the `DynamicLanceDifficulty_MDD` rows).
- All of these shuffle through `Utilities.Shuffle<T>`, which uses **`UnityEngine.Random.Range`**. That is per-machine and not seeded by the match.
- Shipped campaign overrides use Tagged OpFor lances. Example: `SimpleBattle_AFavorToRegret` has `Lance_Enemy_OpposingForce` (`d9a28c08-...`, tags `lance_type_fire`, `lance_type_notallvehicles`) and `Lance_Enemy_Ambushers` (`d3d75b1e-...`, `lance_type_vehicle`), both `Tagged`.
- **Left as is, every client would spawn a different enemy force.**
- `Contract.GetMood` uses `UnityEngine.Random`. It only runs on the server and is overwritten, so it is harmless.
- **[I]** `ContractOverride.SetupContract` → `RunMadLibs(dataManager)` interpolates text against `contract.GameContext`, which is empty after deserialize, and against team factions. Text only, but it could differ or fail if factions are unset. Factions must come from networked `teamFactionIDs` (§4.3).

### 4.3 What must be in the messages for a campaign co-op match
Already carried by the contract:
- `mapName`, `mapPath`, `encounterObjectGuid` and `contractTypeID`;
- `mapMood` (choose one from `GetSupportedMoodsForBiome` for the campaign map's biome; the lobby mood belongs to the arena map);
- `Lances` (human units, plus any AI units built by the host);
- `teamFactionIDs`.
  - `ContractOverride.SetupContract` → `AssignFactionsToTeams(contract.TeamFactionIDs)` fills any team whose override faction is `INVALID_UNSET`. That is the case for employer, target, allies, neutral and hostile in every shipped template.
  - The server can call `contract.AddTeamFaction(teamGuid, factionId)` before `Accept`, and the result travels.

Must be added:
1. **The ContractOverride identity.** Its `ID`, which is the JSON file name without the extension, for example `SimpleBattle_AFavorToRegret`.
   - Candidate carrier: **`GameContractNetworkMessage.ContractOverrideId`**, already networked and unused.
   - Alternatively, a mod side channel.
2. **The resolved unit choices for every non-player lance.** Either of these works:
   - the host runs `GenerateUnits` and sends, per lance spawner GUID, `selectedLanceDefId` and `selectedLanceDifficulty`, and per unit spawn point, `selectedUnitDefId`, `selectedUnitType` and `selectedPilotDefId`;
   - or the mod sets those lances to `Manual` with explicit `unitDefId` and `pilotDefId` (for example from `AiLanceBuilder`) so `GenerateUnits` has nothing random to do. **[I]** With `lanceDefId == "Manual"` and explicit IDs, `RequestLance` skips the LanceDef load and `GenerateUnit` takes the IDs as given.
3. Any host-side edit to the override that all clients must apply identically: difficulty, removed chunks or objectives, retargeted lances.
- **[I]** `ContractOverride.ToJSON()` / `FromJSON(string)` exist. Shipping the whole resolved override JSON in `ContractOverrideId`, or in a side channel, would be the most literal "same inputs everywhere" approach. Messages over 4096 bytes are GZip-compressed (spec 01).
- `MPDataHash` / `DataManager.GetMPDefHash` covers only def types such as MechDef, PilotDef, VehicleDef, TurretDef and WeaponDef. It does **not** cover ContractOverride, LanceDef, LayerData or maps. **[I]** Each client's copy of the override JSON and layer files is assumed identical, which holds for a stock install.

---

## 5. Campaign layer facts relevant to co-op

- **[O] MDD**, counting rows where both `IncludeInBuild` flags are 1:

  | ID | Type | Layers | Maps |
  |---|---|---|---|
  | 3 | SimpleBattle | 103 | 56 |
  | 6 | DestroyBase | 32 | 32 |
  | 7 | CaptureBase | 30 | 30 |
  | 8 | CaptureEscort | 18 | 18 |
  | 9 | Rescue | 31 | 31 |
  | 10 | Assassinate | 31 | 31 |
  | 11 | DefendBase | 17 | 17 |
  | 15 | AmbushConvoy | 21 | 21 |
  | 50 | FireMission | 10 | 10 |
  | 52 | ThreeWayBattle | 19 | 19 |
  | 53 | AttackDefend | 11 | 11 |

  - All of these are `IsSinglePlayerProcedural = 1`, `IsMultiplayer = 0` and `IsPublished = 1`.
  - 56 maps carry SP-procedural layers, and 55 `mapGeneral_*` maps are included in the build.
  - `ContentPackItem` ties 26 maps to the `flashpoint`, `heavymetal` and `urbanwarfare` packs. The shipped `ContentPack` table is empty, and **[I]** the game fills `IsOwned` at runtime.
- **[O] Example:** `mapGeneral_frigidSteppes_iTnd` (`MapPath` `Assets/Level Design/Maps/mapGeneral_frigidSteppes_iTnd/mapGeneral_frigidSteppes_iTnd.unity`, BiomeSkinID 12) has these layers:

  | Layer | Type | GUID |
  |---|---|---|
  | encGeneral_Battle | 3 | e8c0857f-813f-4149-ac0d-067693e3cb41 |
  | encGeneral_Assassinate | 10 | 2e2f2917-2748-47da-a384-bafa8357fad6 |
  | encGeneral_DestroyBase | 6 | 496a5923-c5f4-4583-b63b-ca4381956811 |
  | encGeneral_CaptureBase | 7 | 4ed21faf-be9c-4ef0-9b0c-b385b97af1aa |
  | encGeneral_CaptureEscort | 8 | 823b2a53-1b88-43bc-9d4a-5668f58fbe79 |
  | encGeneral_DefendBase | 11 | 8c72cf13-9bb0-4e70-b582-4536316763a7 |
  | encGeneral_Rescue | 9 | 3847f6b1-f614-4d6f-98e5-80afe5e36e4d |
  | encGeneral_AmbushConvoy | 15 | 935e3dac-b0a4-400a-8a91-9103f650081f |
  | encGeneral_ThreeWayBattle | 52 | 24d51614-1a7b-4818-a492-96935e0c3d55 |

- **[O] Battle layer `.bin` strings:**
  - `encounterPlayStyle` is `SinglePlayer`, and the supported type is `SimpleBattle`.
  - There is **one** player spawner, `Spawner_PlayerLance` = `76b654a6-4f2c-4a6f-86e6-d4cf868335fe`. That is the same GUID as the arena `Player1LanceSpawner`. It has 4 points, `PlayerLanceSpawnPoint1..4` = `ec9d2280…`, `ebc06b6a…`, `d50f1e9d…`, `461141c2…`; the arena layers use the same point GUIDs.
  - The spawner arrives by `ViaLeopardDropship`.
  - The layer contains the `d9a28c08…` and `d3d75b1e…` lance spawners referenced by the SimpleBattle overrides.
  - **There is no `Player2LanceSpawner` (`5b08b8d4…`).**
- **[O] GUID templates.** 39 of the 40 encounter-object GUIDs in `Assassinate_BugHunt.json` occur in frigidSteppes' Assassinate layer. **[I]** In general, a contract type's overrides share one GUID set across every layer of that type. Any `<Type>_*.json` override should therefore fit any layer of that type, which is how the sim pairs them.
- **Consequences for the mod's existing combat patches** (spec 05, `CoopSpawnPatches`):
  - The AI currently takes `Player2LanceSpawner` and the Target team. On campaign layers that spawner doesn't exist. The AI should spawn from the override's own Target/TargetsAlly lance spawners (§4.3 item 2).
  - Human P2–P4 clones of `76b654a6` still work. Each spawn point is a Leopard-dropship drop; **[I]** placement checks still apply.
  - The mod's win/loss rule (all AI dead / all humans dead) would override mission objectives such as Assassinate, Rescue or base capture. In campaign mode the contract objectives from the override should drive the mission end instead.
  - **[I]** Turn-order and AI-authority patches don't depend on contract type.

---

## 6. CoopBattle (ContractType 200)

- **[O] MDD:**
  - `EnumValue('ContractType', 200, 'CoopBattle', 'Coop Battle', IsVanilla = 1)`.
  - The `ContractType` row has `IsMultiplayer = 0`, `IsPublished = 0` and `IsSinglePlayerProcedural = 0`.
  - **No `EncounterLayer` rows** exist for it.
  - The `Contract` table has `CoopBattle_Default` and `CoopBattle_EckTest`, both "Multiplayer Battle 1" with `EncounterPlayStyleID = 2` (MultiPlayerCoOp; the `EncounterPlayStyle` table is −1 INVALID_UNSET, 0 SinglePlayer, 1 MultiPlayerVersus, 2 MultiPlayerCoOp).
- **[O] JSON:**
  - `CoopBattle_Default.json` and `CoopBattle_EckTest.json` differ only in `ID`. There is also `CoopBattle_Template.json`.
  - The overrides have `encounterPlayStyle: MultiPlayerCoOp` and `maxNumberOfPlayerUnits: 4`.
  - `player1Team` has `Player1LanceSpawner` `76b654a6…` (Manual, `mechDef_None`×4).
  - `player2Team` has `Player2LanceSpawner` `5b08b8d4…` (Manual, `mechDef_None`×4).
  - `targetTeam` has `DestroyLanceSpawner` `fddf5e8b-07c6-492b-861e-2d9c2bde80ee`, Manual with 4× `mechdef_dragon_DRG-1N` / `pilot_default`.
  - The objectives are "Destroy Enemy Lance".
  - The teams' `encounterLayerData` reference is `f37286a4-c090-415f-89c3-cc8561da95e7`.
- **[O]** None of `f37286a4…`, `fddf5e8b…` or the other CoopBattle-only objective GUIDs (for example `1a9cf63e…`, `226faa53…`, `a863316c…`, `c02cca7e…`, `e32bff57…`) appear in any of the 20 arena `.bin`s or the two campaign `.bin`s. **[I]** The layer they were authored against never shipped.
- **Verdict:** CoopBattle is an abandoned stub. Using it would need a mod-supplied encounter layer, including scene objects, which isn't feasible. It is useful only as evidence of intent. It is also an example of a fully `Manual` (therefore deterministic) override, a shape the mod could imitate when it rewrites campaign overrides.

---

## 7. Smallest hook points to run a campaign mission in co-op

All of these are [I] designs built on the [O] facts above.

### Server (host process)
- **S1 – choose and stamp the mission.** Leave the vanilla lobby untouched: the lobby still names an arena map, so `<CheckForGameStart>b__30_1` finds a skirmish layer and the start proceeds. Then, in the **existing armed `Contract.Accept` prefix**, overwrite:
  - the public fields `mapName`, `mapPath` and `encounterObjectGuid`, from a mod-chosen `Map_MDD`/`EncounterLayer_MDD`. Query them with `GetReleasedMapsAndEncountersByContractTypeAndOwnership(typeId, false)`, which also applies the host's ownership filter;
  - the protected `contractTypeID`, set to the type **name**, for example `"Assassinate"`. The `ContractTypeValue` getter re-resolves whenever its cached value's `Name` differs, so the private `contractTypeValue` doesn't need clearing;
  - `mapMood`, set to a mood from `GetSupportedMoodsForBiome` for the new map's biome, chosen on the host;
  - optionally `AddTeamFaction` for employer, target and the other teams.

  `IsValid` only needs those strings non-empty plus valid lances.
  - The alternative is to put campaign layers into `LobbySettings.Map` and patch the lambda `<CheckForGameStart>b__30_1`. That touches the lobby UI, the browser and the guest panel (§1.2), so it is not recommended.
- **S2 – carry the override.** Set `GameContractNetworkMessage.ContractOverrideId` on the StartGame messages:
  - Use a Postfix on the `GameContractNetworkMessage` constructor, guarded by a flag that the existing `CheckForGameStart` Prefix/Postfix sets and clears.
  - A Postfix on `CheckForGameStart` itself is too late, because the messages are already sent inside it.

  The ID, or a resolved-override JSON, rides there.
- **S3 – resolve AI units once.** Either:
  - keep `AiLanceBuilder` and put its units in `Contract.Lances` under Target/TargetsAlly as today; clients then rewrite the override's enemy lances into Manual lances with those IDs (C2);
  - or run `GenerateUnits` on the host and ship the selections.

### Client (every machine, host included)
- **C1 – attach the override before combat init.** A Prefix on the private `Network.Client.GameContractMessageHandler.LaunchContract(Contract, string contractResourceId, string localTeamGuid)`, or on `GameInstance.LaunchContract(Contract, string)` guarded by `NetworkGameInstance.IsNetworkGameActive()`, does this:
  1. Read `contractResourceId`.
  2. Fetch the override with `DataManager.ContractOverrides.Get(id)` and `.Copy()` it.
  3. Apply the deterministic edits (C2).
  4. Call **`contract.SetContractOverride(override)`**, which runs `SetupContext` → `SetupContract` (factions from `TeamFactionIDs`, madlibs). `SalvagePotential` becomes 0 with no Sim.

  This has to happen before `CombatGameState.FirstTimeInit` and `Contract.Begin`, so that branch (a) of §3.2 is avoided and `ApplyContractOverride` runs in §3.5.
  - The override must already be in the DataManager. It is not preloaded outside the sim [I].
  - Preload it with a `LoadRequest.AddLoadRequest<ContractOverride>(BattleTechResourceType.ContractOverride, id, cb)`, the same call `Contract.RequestDefaultContractOverride` uses. Do this when the lobby learns the mission, or defer the original `LaunchContract` until the load finishes; the handler already runs inside `LoadingCurtain.ExecuteWhenVisible`.
- **C2 – remove randomness.** Before `GenerateUnits` runs, make every non-player lance in the override `Manual` with explicit `unitDefId`, `pilotDefId` and `unitType`. Alternatively, fill in the host's `selected*` values and make `GenerateUnits` a no-op for them. A Prefix on `ContractOverride.GenerateUnits(DataManager, DateTime?, TagSet)` is a narrow place to do it. A plain edit of the copy in C1 also works.
  - Player lances stay as they are. Their units come from `Contract.Lances` through `PlayerLanceSpawnerGameLogic`.
- **C3 – combat adjustments for campaign mode** (detect it from `contractTypeID != "ArenaSkirmish"`, which is the same on every client):
  - skip the arena-only AI retarget of `Player2LanceSpawner`;
  - keep the human spawner clones of `76b654a6`;
  - let the override's objectives decide victory instead of the all-AI-dead rule;
  - hide the Retreat button in `CombatHUDRetreatEscMenu`;
  - keep the co-op hostility postfix (EmployersAlly must stay friendly to humans).

### Uncertain and worth a runtime test
- whether `RunMadLibs` on an empty `GameContext` produces sane text;
- whether a dropship-spawned human lance clone behaves (Leopard sequence for 2–4 spawners);
- whether the map bundles of unowned DLC load for guests;
- whether a campaign override's dialogue and `DefaultMissionStart` sequences block on input from every client in MP.
