# 02 - MP Skirmish Lobby, Match Construction, and the SP Skirmish/AI Path

Status tags: **[O]** = observed directly in decompiled code (Assembly-CSharp.dll) or in shipped data files. **[I]** = inferred, not verified at runtime.

Game data root used below: `D:\SteamLibrary\steamapps\common\BATTLETECH\BattleTech_Data\StreamingAssets\` (abbreviated `SA\`). WSL cannot mount D: on this machine; read it through `powershell.exe` (Copy-Item to `C:\Temp\...`).

Main types: `BattleTech.UI.MultiplayerSkirmishLobby`, `MultiplayerLobbyState`, `SkirmishLobbyConfigurationPanel`, `LancePreviewPanel`, `SkirmishSettings_Beta`; `BattleTech.Network.Models.{MultiplayerLobbySettings, NetworkGameSession}`; `BattleTech.Network.Server.{BattleTechServerInstance, NetworkServerAuthentication, Sessions.NetworkSessionManager, GameCommandMessageHandler, GameContractMessageHandler, JoinGameMessageHandler, MessageCenterMessageHandler}`; `BattleTech.Network.Client.{NetworkGameInterface, GameContractMessageHandler, GameCommandMessageHandler}`; `BattleTech.{Contract, LanceConfiguration, SpawnableUnit, EncounterLayerData, LanceSpawnerGameLogic, PlayerLanceSpawnerGameLogic, UnitSpawnPointGameLogic, TeamDefinition, Team, AITeam, HostilityMatrix, CombatGameState, GameInstance, InvocationHandler}`.

---

## 0. Team GUID reference (all [O], `TeamDefinition` constants and `HostilityMatrix.guidToIndexDictionary`)

| Idx | Name | GUID |
|---|---|---|
| 0 | WorldTeam | 421027ec-8480-4cc6-bf01-369f84a22012 |
| 1 | Player1Team | bf40fd39-ccf9-47c4-94a6-061809681140 |
| 2 | Player1Support | 9ed02e70-beff-4131-952e-49d366e2f7cc |
| 3 | Player2Team | 757173dd-b4e1-4bb5-9bee-d78e623cc867 |
| 4 | Player2Support | ec3652ee-2f77-4a96-a9ee-55309fbf3d8d |
| 5 | EmployerTeam | ecc8d4f2-74b4-465d-adf6-84445e5dfc230 |
| 6 | TargetTeam | be77cadd-e245-4240-a93e-b99cc98902a5 |
| 7 | TargetsAllyTeam | 31151ed6-cfc2-467e-98c4-9ae5bea784cf |
| 8 | NeutralToAllTeam | 61612bb3-abf9-4586-952a-0559fa9dcd75 |
| 9 | HostileToAllTeam | 3c9f3a20-ab03-4bcb-8ab6-b1ef0442bbf0 |
| 10 | EmployersAllyTeam | 70af7e7f-39a8-4e81-87c2-bd01dcb01b5e |

Note the Employer GUID really has 13 characters in its last group. Copy it exactly.

Player lance spawner GUIDs ([O], `PlayerLanceSpawnerGameLogic`):
- Player1LanceSpawner `76b654a6-4f2c-4a6f-86e6-d4cf868335fe`
- Player2LanceSpawner `5b08b8d4-ee50-4ae1-bf57-71bc4c0ee965`
- Six more GUIDs are whitelisted in `HACK_PlayerLanceGuidList` (49c80ae9…, 1a670982…, dafd0d98…, eb440f61…, 577981ac…, 723a18fd…). None of the shipped skirmish layers uses them. [O] for the shipped layer files.

---

## 1. Lobby flow

### 1.1 Entry and create
- **[O]** The screen is `MultiplayerSkirmishLobby` (prefab `uixPrfScrn_skirmish_lobby-screen`). It holds a `MultiplayerLobbyState`, a `SkirmishLobbyConfigurationPanel`, a `SkirmishLobbyHeader` (one host and one guest name/status), a `LancePreviewPanel` and a `LobbyChatModule`.
- **[O]** `Init` starts loading every PilotDef, LanceDef and MechDef that passes `MechValidationRules.*IsValidForSkirmish`. The MechDefs must also be stock and owned. The lance UI is enabled only after `dataLoaded`.
- **[O]** The local state machine is `SkirmishLobbyState`, with the values `LobbyNotLive`, `WaitingForOpponent` and `HaveOpponent`.
- **[O]** In `LobbyNotLive`, the bottom button reads "Create Game".
  - It checks that the lobby has a name, and that a private lobby has a password.
  - Online play also runs a profanity check first (`BattleTechAPI.SiftAPI.Sift`).
  - It then calls `StartServer(localOnly)`. That builds `MultiplayerLobbySettings` from the panel (`GetLobbySettings`), makes a `GameServerConfiguration` through `GameServerConfigurationFactory`, and calls `NetworkGameInstance.StartServer(config, settings, autoConnect:true)`.
  - The state becomes `WaitingForOpponent`.
- **[O]** The host's game client also hosts the server (`BattleTechServerInstance`) in the same process. `Initialize` saves `LobbySettings` in `GameSessionState` and registers the lobby with matchmaking (`GameLobbyManager.RegisterLobby(GetGameInfo())`) unless the game is local-only. It also publishes a `LobbySettingsUpdateMessage`.

### 1.2 Join and slot assignment
- **[O]** The connection handshake is handled by `NetworkServerAuthentication.HandleApprovalRequest`. It rejects a connection, in this order, when:
  - the session count is already at least 2 ("This lobby is full.");
  - the server token is wrong;
  - the same PlayerID is already in the lobby;
  - the password hash doesn't match;
  - the CRC differs (a mod or file mismatch, covered in spec 04);
  - the player is banned;
  - the game version differs.
- **[O]** `NetworkSessionManager.GetOrCreateSession` gives each new session `PlayerSlot = _sessions.Count` after adding it, so the host is 1 and the guest is 2. `IsHost` is true when the PlayerID equals `GameSessionState.HostPlayerID`.
  - **[I]** This rule produces duplicate slots once there are more than two players. For example, if slot 2 leaves a 4-player lobby, the next joiner gets slot 3, and slot 3 is already taken.
- **[O]** `JoinGameMessageHandler` handles the `ClientConnected` event:
  - It sends a `JoinGameNetworkMessage` about the newcomer (slot, handle, heraldry, host flag) to every other session.
  - It sends each existing session's info, plus that session's current LobbyReady/LobbyNotReady state, to the newcomer.
  - If the newcomer is not the host, it also sends a `GameContractNetworkMessage{ContractType=GameUpdate, Settings}`.
- **[O]** On the client, the `PlayerJoinedMessage` is handled by `MultiplayerSkirmishLobby.OnPlayerJoined`, which fills either `_state.Host` or `_state.Opponent`. There is no list of players.
  - `JoinLobby` (the guest path) hard-codes the guest as `PlayerSlot = 2`. It then calls `RequestGameSettings`, which sends `NetworkCommand.RequestSettings`.
- **[O]** A team is derived from the slot as follows:
  - `NetworkGameSession.TeamGUID` gives "" for slot 0, Player1Team for slot 1, and Player2Team for **any other slot**.
  - `HeraldryDef.HeraldryDefIdForPlayerSlot` gives the MP Player1 heraldry for slot 1 and the Player2 heraldry for anything else.

### 1.3 Settings sync
- **[O]** `MultiplayerLobbySettings` fields that are serialized for networking: `PhaseLength`, `MaxLanceSize` (LanceSizeDef), `LobbyName`, `LobbyPasswordHash`, `TurnLimit`, `RequireFullLance`, `StockMechsOnly`, `Map` (`MapAndEncounters`) and `Mood` (`BattleMood`).
  - The panel never sets `TurnLimit`.
  - There is no field for teams, AI or encounter selection.
- **[O]** How the host pushes a change:
  1. `SkirmishLobbyConfigurationPanel.OnSettingsChanged` triggers `OnLobbySettingsChanged`.
  2. When the host is in a live lobby, that calls `NetworkGameInterface.SendGameSettings`, which sends a `GameContractNetworkMessage{GameUpdate, Settings}`.
  3. The server's `GameContractMessageHandler` accepts a GameUpdate **only from the host**. It saves the settings in `SessionState.LobbySettings`, publishes a `LobbySettingsUpdateMessage` locally, updates the matchmaking listing, and forwards GameUpdate to every other session.
- **[O]** On a client, a GameUpdate becomes a `LobbySettingsUpdateMessage` (`MessageCenterMessageType.OnLobbySettingsUpdate`). `MultiplayerSkirmishLobby.OnLobbySettingsUpdate` then:
  - updates the panel;
  - **un-readies the guest** if the guest was ready, by simulating a bottom-button press;
  - rebuilds the lance module, because the budget may have changed.
- **[O]** The host's match settings can't be edited while the host is ready (`SetMatchEditable(!IsHostReady())`).

### 1.4 Ready, lance submission and launch
- **[O]** The bottom button in a live lobby toggles ready. It calls `NetworkGameInterface.SendLobbyReadyStatus(bool)`, which sends a `GameCommandNetworkMessage` with `LobbyReady` or `LobbyNotReady`, and locks the lance UI.
- **[O]** The server's `GameCommandMessageHandler` handles the command.
  - It sets `NetworkSession.ClientGameStatus` to `NetworkSessionStatus.LobbyReady` or `LobbyNotReady` and echoes the command, with `PlayerRequestingSlot`, to **all** sessions.
  - When a player readies and its `PlayerLance` is empty, the server sends that client a `GameContractNetworkMessage{LanceUpdate}`. The client answers with `SendLance(MultiplayerSkirmishLobby.GetLance())`.
  - The server's `GameContractMessageHandler.LanceUpdate` checks that the lance has units under the team GUID for the slot (slot 1 is P1, anything else is P2). If it does, it copies all `SpawnableUnit`s into `NetworkSession.PlayerLance`. Otherwise it asks the client to resend.
  - **[I]** The lance is requested only while `PlayerLance` is empty. A player who unreadies and changes lances may therefore keep the stale lance on the server.
- **[O]** On the client, the echoed command is handled by `GameCommandMessageHandler`. It sets `NetworkPlayerInfo.IsReady` and publishes `PlayerLobbyReadyMessage{IsReady, Player}`. The lobby shows statuses using `session.IsHostReady()` and `IsGuestReady(0)`, which only looks at the first guest.
- **[O]** Launch is driven by the server: `BattleTechServerInstance.Update` calls `CheckForGameStart` every frame.
  - Launch needs **`sessions.Length > 1`** and every session in `LobbyReady`. When both hold, a 5-second countdown runs, matching the UI's "GAME STARTING IN" text. If any player unreadies, the countdown resets.
  - When it reaches zero, the server marks the lobby `GameLobbyType.InGame` and builds the Contract (§2.1).
  - It then sends `GameContractNetworkMessage{StartGame, Contract, Settings}` to every session.
- **[O]** On the client, `GameContractMessageHandler.StartGame` saves the settings in `ActiveSession.Settings`. It then calls `GameInstance.LaunchContract(contract, ActiveSession.TeamGUID)`, which runs `CombatGameState.FirstTimeInit(contract, game, localTeamGuid)` and then `Contract.Begin()`.
  - The message's `ContractOverrideId` (default `"SimpleSkirmish_Default"`) is handed to `LaunchContract` but never used.
- **[O]** When each client's `OnInitializeContractComplete` fires, it sends `NetworkCommand.MatchLoaded`. When every session is `MatchLoaded`, the server sends `NetworkCommand.BeginGame` to all of them.

### 1.5 Where the 2-player limit is enforced
| Layer | Site | Kind |
|---|---|---|
| Server, admission | `NetworkServerAuthentication.HandleApprovalRequest`: rejects when `GetSessions().Length >= 2` | hard gate [O] |
| Server, listing | `BattleTechServerInstance.GetGameInfo`: `MaxPlayerCount = 2` | cosmetic for the browser [O] |
| Server, launch | `CheckForGameStart`: needs `> 1` session and all ready. A host alone (human + AI) can never start | gate [O] |
| Server, team map | `CheckForGameStart` and `GameContractMessageHandler.LanceUpdate`: slot 1 is P1, otherwise P2 | data [O] |
| Server, slots | `NetworkSessionManager`: slot = session count | data [O] |
| Client, team | `NetworkGameSession.TeamGUID`: slot 1 is P1, otherwise P2 | data [O] |
| Client, lobby state | `MultiplayerLobbyState.Host` / `.Opponent` only, `JoinLobby` hard-codes slot 2, `IsGuestReady(0)`, and the `SkirmishLobbyHeader` host/guest widgets | UI [O] |
| Combat | `EncounterLayerData.CreatePlayerOneTeam` / `CreatePlayerTwoTeam`; `TeamController` enum has only `Computer`, `Player1` and `Player2`; `CombatGameState.IsLocalPlayerTeam(TeamController)`; `InvocationHandler.GetMachineID()` knows only "P1TDG" and "P2TDG" and returns "INVALID" for any other local team; `HeraldryDefIdForPlayerSlot` | data [O] |
| Map data | Each shipped skirmish layer has exactly two player lance spawners (§3) | data [O] |

---

## 2. How a match is built

### 2.1 MP Contract (`BattleTechServerInstance.CheckForGameStart`), all [O]
1. The encounter is the **first** `EncounterLayer_MDD` in `LobbySettings.Map.Encounters` whose `ContractTypeValue.IsSkirmish` is true. `IsSkirmish` means ContractType ID 4, `ArenaSkirmish`. Maps with several skirmish layers, such as bigLoch with `encArena_Skirmish_1` to `_3`, therefore always use the first one. The lobby has no encounter picker.
2. The server calls `new Contract(mapName, mapPath, encounterLayerGUID, contractType, game:null, contractOverride:null, baseContext:null)`. It sets `mapMood` from the lobby mood and clears `Lances`.
3. For each Player session, every `SpawnableUnit` in `PlayerLance` is copied into `contract.Lances` under that slot's team GUID, using the `new SpawnableUnit(teamGuid, unit)` copy constructor. The rule is again slot 1 to P1 and anything else to P2.
4. The server calls `contract.Accept()`, then serializes the contract and sends it.
   - The fields serialized for networking are map name, path, mood, encounter GUID, contract type ID, `lanceConfiguration`, `lanceDefinitions`, team factions and the name/description strings.
   - **`Override`/`OverrideID` are SaveGame-only.** A ContractOverride can't travel in the StartGame message. `Contract.PreSerialization` even logs "If this is multiplayer, ignore this error, as we populate this later".

### 2.2 Team creation at combat load (`EncounterLayerData.BuildItemRegistry`), all [O]
Every combat, SP or MP, always creates the same 11 teams and registers each with `TurnDirector.AddTurnActor` and `ItemRegistry`:
- **World:** a `Team` with the `Computer` controller.
- **Player 1:** `CreatePlayerOneTeam` makes a `Team` with the `Player1` controller and the Player1sMercUnit faction (ID 15). It gets an `AITeam` "Player 1 Support" (9ed02e70) through `SetSupportTeam`.
- **Player 2:** `CreatePlayerTwoTeam` checks `EncounterLayerData.CheckIfMultiplayer()`, which is `NetworkGameInstance.IsNetworkGameActive()`.
  - **MP:** a `Team` with the `Player2` controller (human).
  - **SP:** an `AITeam("Player 2", …)` (AI).
  - The team has the Player2sMercUnit faction (ID 16) and an `AITeam` "Player 2 Support" (ec3652ee).
  - With `DebugBridge.TestToolsEnabled`, `PlayerOneIsAIControlled` / `PlayerTwoIsAIControlled` can make either player an `AITeam`. The 7-argument AITeam constructor is used, with `substitutingforHuman` and `isMultiplayer`.
- **The six "extra" teams** (Employer, EmployersAlly, Target, TargetsAlly, NeutralToAll, HostileToAll) come from `TeamDefinition.CreateNewTeamDefinitionList()`. Their controller is `Computer`, so each becomes an `AITeam`.

`Team` construction sets `LocalPlayerControlsTeam = (GUID == combat.LocalPlayerTeamGuid)`. `LocalPlayerTeamGuid` comes from `GameInstance.LaunchContract(contract, playerGUID)`: SP passes Player1Team, and MP passes `ActiveSession.TeamGUID`.

### 2.3 Spawning, all [O]
- `PlayerLanceSpawnerGameLogic.ContractInitialize` fetches `Combat.ActiveContract.Lances.GetLanceUnits(this.teamDefinitionGuid)`. It assigns units to its child `UnitSpawnPointGameLogic`s by index through `OverrideSpawn(SpawnableUnit)`. Extra units beyond the spawn-point count are silently dropped.
- `LanceSpawnerGameLogic.ContractInitialize` pushes its `teamDefinitionGuid`, `lanceGuid` and `behaviorTree` (default `BehaviorTreeIDEnum.CoreAITree`) down to each spawn point.
- `UnitSpawnPointGameLogic.Spawn` looks up the team with `TurnDirector.GetTurnActorByUniqueId(teamDefinitionGuid)`, so **the team must already exist**. It creates the actor through `ActorFactory`. For every spawned actor, human or not, it then sets `BehaviorTree = BehaviorTreeFactory.MakeBehaviorTree(game, actor, behaviorTree)`.

### 2.4 Single-player skirmish (`SkirmishSettings_Beta`, prefab `uixPrfPanl_SP_skirmishSettings`), all [O]
- The map list comes from `MapModule.LoadMultiplayerMaps()`, which uses the same MP maps and the same `IsSkirmish` encounter rule.
- There are two `LancePreviewPanel`s:
  - "Player Lance": team Player1, heraldry `HeraldyrDef_SinglePlayerSkirmishPlayer1`;
  - "Opposing Force" ("Unknown Enemy Forces" is its random-lance label): team Player2, heraldry `…Player2`.
- There is one lance-budget dropdown (`MultiplayerMenuOptions.LanceSizeDefDefaultDefinitions`).
- `LaunchMap` works like this:
  1. It builds the Contract (with the game instance and no override).
  2. `FinalizeLances` adds every filled slot to one `LanceConfiguration`, keyed by each panel's `playerGUID`.
  3. It calls `contract.SetLanceConfiguration`, `contract.Accept()` and then `GameInstance.LaunchContract(contract)`, which passes Player1 as the local team.
- **The AI opponent is just Player2Team.** It is an `AITeam` only because `CheckIfMultiplayer()` is false. It spawns at Player2LanceSpawner with `CoreAITree`.
- **No AI difficulty setting exists in SP skirmish.** The only things that change the opponent are:
  - the units and pilots chosen. Pilot gunnery, piloting, guts and tactics, plus `PilotDef.AIPersonality`, feed the `BehaviorVariableScopeManager` personality scopes `personality_disciplined`, `personality_aggressive` and `personality_qapersonality`;
  - the lance budget.
- Reusable AI levers:
  - `BehaviorTreeIDEnum`: DoNothing, Core, Dumb, FollowRoute, Flee, PatrolAndShoot, …;
  - `BehaviorVariableScopeManager` scopes: global, global_def, global_ruthless, role_*, personality_*, skill_reckless;
  - `AIMood`;
  - pilot choice.
  - **[I]** A difficulty setting would have to be built from these levers, for example a pilot-skill tier plus a mood or personality override.
- `SkirmishMenu` (`uixPrfPanl_SK_MenuHUD`) and `ArenaLobby` (`uixPrfPanl_MP_lobbySettings`) are older UIs that still compile and use the same Contract/Lances pattern. **[I]** They are legacy or debug screens.

### 2.5 AI teams in a network game
- **[O]** The 5-argument `AITeam` constructor sets `ThinksOnThisMachine = true` unconditionally. The 7-argument one sets `!isMultiplayer || LocalPlayerControlsTeam`.
- **[O]** `AITeam.think()` and the unit selection in `TurnActorProcessActivation` do nothing unless `ThinksOnThisMachine` is true.
- **[I]** In MP, every client therefore runs the Target/Employer/… AI on its own. A co-op mod must make exactly one machine, the host, think for each AI team, and must replicate the result. That belongs to the sync spec, but the patch point is listed here.

### 2.6 Reusable entry points
- `new Contract(map, path, encGuid, ContractTypeValue, game, override, ctx)` + `Contract.Lances.AddUnit(teamGuid, MechDef, PilotDef)` / `AddUnit(new SpawnableUnit(teamGuid, unit))` + `Accept()` [O]
- `GameInstance.LaunchContract(contract, localTeamGuid)` [O]
- `LancePreviewPanel.SetData(title, randomLabel, dataManager, teamGuid, heraldryId, lances, mechs, pilots, lastLance, 4, maxCBills, allowUneven, stockOnly, onUpdate, lastLanceId)` and `GetLanceConfiguration()`. This is how SP builds the opponent picker, and it can be reused once per AI slot [O]
- `NetworkGameInterface.SendGameSettings / SendLance / SendLobbyReadyStatus` [O]
- Server `MessageCenterMessageHandler` forwards any `NetMessageCenterMessage` from one client to all other sessions unchanged [O]. **[I]** It could be used as a side channel for extra lobby state.

---

## 3. Encounter and map data for MP

- **[O]** In the MDD (`SA\MDD\MetadataDatabase.db`), ContractType 4 `ArenaSkirmish` is the only row with `IsMultiplayer=1`. There are 21 `EncounterLayer` rows with ContractTypeID 4, spread over 16 maps:
  - mapArena_*: AlpineRiver ×2, bigLoch ×3, centralMountain ×2, deathValley ×2, plateauValleys, redCity, riverCrossing, RockyCraters, stillValley, theStacks, canyon, splitRiver, brokenGrotto, tideBay;
  - mapMultiPurp_metroGreen_uTech;
  - mapMultPurp_deadPark_uDeso. This row reuses metroGreen's layer GUID 17fbe7c2…, which looks like a data quirk.
- **[O]** The layer files are `SA\data\maps\<map>\<map>_<encounter>_LayerData.bin`. Their strings were checked for all 20 local skirmish layers, deadPark not included. Every one contains the same set:
  - `encounterPlayStyle` **MultiPlayerVersus**;
  - exactly **two** lance spawners, `Player1LanceSpawner` (76b654a6) and `Player2LanceSpawner` (5b08b8d4), each with exactly **4** `PlayerLanceSpawnPoint1..4`. That is 8 spawn points in total;
  - two contract objectives, both titled "Destroy Enemy Lance". `Player1DestroyPlayer2` is an AttackTarget on the P2 spawner, and `Player2DestroyPlayer1` is an AttackTarget on the P1 spawner;
  - one `MultiPlayerSkirmishChunk` and an `EncounterBoundaryRect`.
  - There are **no AI lance spawners**, and the team GUIDs don't appear in the .bin as plain text.
- **[O]** The editor-side `EncounterLayerData.Validate` expects exactly 1 P1 lance and 1 P2 lance for both `MultiPlayerVersus` and `MultiPlayerCoOp`. It requires a P2 primary objective only for Versus. `PlayerLanceSpawnerGameLogic.Validate` requires at least 4 spawn points per player spawner.
- **[O]** Contract overrides that ship but are unused:
  - `SA\data\contracts\coopbattle\CoopBattle_Default.json` and `CoopBattle_EckTest.json` (identical) and `CoopBattle_Template.json`. They have `contractType: CoopBattle` (ContractType 200), **`encounterPlayStyle: MultiPlayerCoOp`**, P1 and P2 player spawners, and a **TargetTeam lance `DestroyLanceSpawner`** (GUID fddf5e8b-07c6-492b-861e-2d9c2bde80ee) with 4 Manual units, the first being `mechdef_dragon_DRG-1N` / `pilot_default`. The objectives are "Destroy Enemy Lance" for Player1 and for Player2. The encounter layer is f37286a4-c090-415f-89c3-cc8561da95e7.
  - The MDD has **no** EncounterLayer with ContractType 200. CoopBattle is `IsMultiplayer=0, IsPublished=0`.
  - `arenaskirmish\ArenaSkirmish_Default.json` declares `MultiPlayerVersus`. It has P1 and P2 spawners and no AI lances.
- Can a third or fourth team plus an AI team be spawned on existing MP maps?
  - **[O]** All 11 teams already exist in every combat, so a spawn for Target, P1Support, P2Support and the rest will find its team.
  - **[O]** There is nowhere for those teams to spawn, though: only 8 spawn points under two spawners, and units are bound to a spawner's single team.
  - **[I]** Options:
    - (a) At runtime, clone a `PlayerLanceSpawnerGameLogic` GameObject before `BuildEncounterObjectDictionary`/`ContractInitialize`. Give the clone a new encounterObjectGuid, set its `teamDefinitionGuid` to the AI team or the 3rd/4th human team, and offset its spawn points near one side's start. The clone also needs a matching `Lance` and `lanceGuid` registered in the ItemRegistry.
    - (b) Reassign the existing spawners. Put the human allies on Player1LanceSpawner (two players with 2 mechs each, or a cloned spawner), and put the AI on Player2LanceSpawner by setting its `teamDefinitionGuid` to TargetTeam. Changing the spawner's team keeps the shipped objective `Player1DestroyPlayer2` working, because that objective is keyed to the spawner and not the team.
  - Clones must be created identically on every client, because GUIDs and the ItemRegistry must match for lockstep.

---

## 4. `MultiplayerCoOpHostility` and how hostility is chosen

- **[O]** `MultiplayerCoOpHostility` and `MultiplayerVersusHostility` are **private static `Hostility[,]` fields of `BattleTech.HostilityMatrix`**. They are compiled into the code, not loaded from data. `MultiplayerVersusHostility` is simply an alias of `SinglePlayerHostility`, an 11×11 table.
- **[O]** The `HostilityMatrix(combat, EncounterPlayStyle)` constructor picks the table: `MultiPlayerVersus` uses Versus, `MultiPlayerCoOp` uses CoOp, and anything else uses SinglePlayer.
- **[O]** `CombatGameState` init passes `contract.Override.encounterPlayStyle` when `Override != null`. Otherwise it passes `SinglePlayer`.
  - It does **not** read `EncounterLayerData.encounterPlayStyle`.
  - Skirmish contracts, SP and MP, are built with a null override, and `Contract.BeginRequestResources` skips loading a default override for `IsSkirmish`.
  - **MP Versus therefore actually runs on `SinglePlayerHostility`.** That gives the same result, because the two tables are one array.
  - The CoOp table is selected only by a `ContractOverride` whose `encounterPlayStyle` is MultiPlayerCoOp, such as the unused CoopBattle_*.json. **[O]** No shipped code path creates one.
- Table contents. F = friendly, E = enemy, N = neutral; rows and columns follow the §0 index order.
  - `SinglePlayerHostility` (11×11) [O]:
    - P1, P1Support, Employer and EmployersAlly (1,2,5,10) are mutually F.
    - P2 and P2Support (3,4) are mutually F, and E to the P1 bloc.
    - Target and TargetsAlly (6,7) are F to each other and E to both the P1 bloc and the P2 bloc.
    - NeutralToAll (8) is N to everyone except itself.
    - HostileToAll (9) is E to everyone except World. World row 0 is F to itself and to 9, and N to the rest.
  - `MultiplayerCoOpHostility` (**10×10**) [O]:
    - indices 1–5 (P1, P1Support, **P2**, P2Support, Employer) are all mutually F;
    - 6–7 (Target, TargetsAlly) are E to them;
    - 8 is neutral and 9 is hostile to all, as in the SP table.
    - **There is no row or column for index 10 (EmployersAlly).** `GetHostility` with that GUID would throw IndexOutOfRangeException, and that team always exists (§2.2).
- **[O]/[I] Was co-op partially implemented?** Yes. These pieces exist:
  - the `EncounterPlayStyle.MultiPlayerCoOp` enum value, also present in the MDD `EncounterPlayStyle` table;
  - the CoOp hostility table;
  - CoOp branches in the editor validation;
  - the `CoopBattle` ContractType (200) and its `CoopBattle_*.json` overrides, which have an AI Target lance;
  - the extra whitelisted player-spawner GUIDs.

  These pieces are missing:
  - a CoopBattle encounter layer or map;
  - any lobby support;
  - a network path for an override;
  - a host-authoritative AI (§2.5).
  - **[I]** The design that was intended is 2 humans (P1 and P2, allied) plus support teams against the AI Target team.

---

## 5. Minimal patch points

### (a) AI team slots with a difficulty setting in the lobby
1. **Lobby UI:** in `MultiplayerSkirmishLobby` (postfix `Init` and `OnLastUsedRefreshed`), add one `LancePreviewPanel` per AI slot, as `SkirmishSettings_Beta.opponentLancePreview` does, plus a difficulty dropdown. Only the host can edit them.
2. **Settings sync:** `MultiplayerLobbySettings` can't gain serialized members through Harmony.
   - **[I]** One option is to send AI slot data (team GUID, lance as `LanceConfiguration`, difficulty) in a custom `NetMessageCenterMessage`. The server forwards these unchanged.
   - **[I]** Another option is to keep the AI data on the host only and let it reach the guests inside `Contract.Lances`. Guests only need it for display.
3. **Contract build:** postfix or replace `BattleTechServerInstance.CheckForGameStart` (it is private) so that before `Accept()` it adds the AI units with `contract.Lances.AddUnit(new SpawnableUnit(aiTeamGuid, …))`. Because `lanceConfiguration` is network-serialized, every client receives the AI lances [O].
4. **Allow a solo host plus AI to start:** change `CheckForGameStart` from "`sessions.Length > 1`" to "≥ 1".
5. **Difficulty:** at spawn, through a postfix on `UnitSpawnPointGameLogic.Spawn`/`initializeActor` or by choosing a pilot tier when the lance is built, apply pilot skill, `behaviorTree`, and AIMood or BehaviorVariable overrides for AI-team units [I].
6. **AI authority:** patch the `AITeam` constructor or `ThinksOnThisMachine` so that only the host thinks for Computer-controlled teams in a network game [I]. The sync of the results is covered in the sync spec.

### (b) 3–4 humans
1. In `NetworkServerAuthentication.HandleApprovalRequest`, raise the `>= 2` gate to the configured maximum. Set `GetGameInfo().MaxPlayerCount` to match.
2. In `NetworkSessionManager.GetOrCreateSession`, assign the lowest free slot instead of `_sessions.Count`.
3. Add a slot-to-team map and use it everywhere the code now says "slot 1 is P1, otherwise P2": `NetworkGameSession.TeamGUID`, `GameContractMessageHandler.HandleMessage(LanceUpdate)` on the server, `CheckForGameStart`, `HeraldryDef.HeraldryDefIdForPlayerSlot` and `MultiplayerSkirmishLobby.JoinLobby` (which hard-codes slot 2).
   - **[I]** Suggested map: slot 1 to P1 (bf40fd39), 2 to P2 (757173dd), 3 to P1Support (9ed02e70), 4 to P2Support (ec3652ee). All four are mutually friendly in the CoOp table and already have hostility indices.
4. In combat, make `EncounterLayerData.BuildItemRegistry` create P1Support and P2Support as human `Team`s rather than `AITeam`s when they are taken by slots 3 and 4.
   - **[I]** Either prefix it, or replace the teams after creation and before `TurnDirector` starts.
   - Extend `CombatGameState.IsLocalPlayerTeam` and `InvocationHandler.GetMachineID`, which must return a unique ID per human team.
   - Review every `TeamController.Player1/Player2` check, the CombatHUDMultiplayer and the AAR widget. **[I]** Those UI types are not decompiled yet.
5. Lobby UI: replace the `MultiplayerLobbyState.Host`/`.Opponent` pair with a list, update the readiness checks (`IsGuestReady(0)` becomes all guests), and extend the header widget to N rows.

### (c) Allied humans against AI
1. Hostility: in a prefix of the `HostilityMatrix` constructor, or by assigning `_matrix` (it is public), install an **11×11** co-op table. Start from `MultiplayerCoOpHostility` and add index 10 (EmployersAlly) as friendly to the player bloc, which fixes the missing row.
   - Alternatively, give the contract a `ContractOverride` with `encounterPlayStyle = MultiPlayerCoOp` on every client. That has to be done locally after deserialization, because Override is not network-serialized, and it still needs the 10×10 bug fixed.
2. Teams and spawns: put the AI units under TargetTeam (be77cadd). Retarget `Player2LanceSpawner.teamDefinitionGuid` to TargetTeam, or clone spawners (§3).
   - Put human P2 (and P3/P4) near P1 with cloned or offset spawn points.
   - All spawner and team changes must happen identically on every client, before `ContractInitialize`.
3. Objectives: the shipped `Player1DestroyPlayer2` objective targets the Player2 spawner and still works when the AI uses that spawner. `Player2DestroyPlayer1` would make an allied P2 hunt P1, so it must be disabled or retargeted.
   - **[I]** Win and loss in co-op should be "all AI destroyed" against "all humans destroyed", and needs a review of the MP mission-result and AAR code. That code is not yet decompiled: `AAR_SkirmishPlayerVsPlayer_Widget`, `CombatHUDMultiplayer`.
4. AI authority on the host (5a.6).
