# 13 – Operations: several missions in one multiplayer session

Status: analysis spec (clean-room). Behaviour is described in prose. Type and member names, signatures and constants are given for interoperability. No decompiled bodies are reproduced.

Evidence tags:
- **[O]** observed directly in decompiled code (`reference/types/`) or shipped data (`reference/data/MDD/MetadataDatabase.db`).
- **[I]** inferred. Not verified at runtime.
- **[?]** open question. Needs a runtime test.

Sources read: `UI.AAR_SkirmishResult_Screen`, `UI.MissionResults`, `UI.MainMenu`, `UI.GameBrowser`, `UI.MultiplayerSkirmishLobby`, `UI.CombatHUDMultiplayer`, `UI.Briefing`, `CombatGameState`, `GameInstance`, `Network.Client.NetworkGameInstance`, `Network.Client.GameCommandMessageHandler`, `Network.Server.BattleTechServerInstance`, `Network.Server.GameCommandMessageHandler`, `Network.Server.Sessions.NetworkSession`, `Network.Server.Sessions.NetworkSessionStatus`. Unity `output_log.txt` from a 2026-10-26 session.

Related specs: lobby and ready flow (02, 06, 07), MP contract construction (10), campaign contracts without SimGame (11), company save and the "mission ended" hook (12 §6, §8).

Goal (user, 2026-10-29): let a group play a chain of missions in one sitting, for example "destroy the scout lance, clear the base, hold the base, evacuate", without falling back to the game browser after each one. **It must be optional.** A single mission stays the default.

---

## 1. What happens after a multiplayer mission today

### 1.1 The client side [O]
- With no SimGame, `MissionResults` shows only `AAR_SkirmishResult_Screen`. There is no contract, salvage or units screen.
- That screen's "Continue" button goes through `AAR_SkirmishResult_Screen.OnCompleted()`. In a network game it calls the static `MainMenu.SetAutoLaunchMultiplayer()`, which queues the main menu's `"Skirmish_Multiplayer"` button press. It then loads the `MainMenu` scene with the `Insterstitial_Cleanup` interstitial and pools itself and `MissionResults`.
  - The 2026-10-26 log shows exactly this pair of lines: `Transitioning back to Multiplayer`, then `Loading Main Menu from Skirmish AAR`.
- The queued press runs `MainMenu.TryLaunchMultiplayer()`. When the profile is signed in, that calls `LeaveScreenForMultiplayer()`, which pools the main menu and opens **`GameBrowser`**. It does not open `MultiplayerSkirmishLobby`.
- So each player lands in the server list on their own, whenever they personally press Continue. The host has to press "Host" to make a brand new lobby, and the guests have to find it and join again. This is the "back to an empty lobby" the user sees.

### 1.2 What tears the network down [O/I]
- `NetworkGameInstance` subscribes to `OnCombatGameDestroyed`. On that message it calls `Reset()`, and on the host also `NetworkServerManager.StopAllServers()`. `Reset()` clears `ActiveSession`, shuts down `GameServer` on the host, disconnects the `ConnectionController`, clears the connection pool and returns `State` to `Passive`. It also calls `UnityEngine.Random.InitState(0)`.
- `OnCombatGameDestroyed` is published by `CombatGameState.OnCombatGameDestroyed()`, which only `GameInstance.ClearCombat()` calls. In the code read, `ClearCombat` is called only on the SimGame branch of `MissionResults.ConfirmResults` and in `AAR_SalvageScreen`. **The skirmish branch never calls it.** It only calls `CombatGameState.ShutdownCombatState()` (stack, audio and UI pooling), and `AAR_SkirmishResult_Screen.OnCompleted` does the same plus a scene load [O].
- `NetworkGameInstance.StartServer` refuses to start when `State` is already `Server` ("Invalid attempt to start server...") [O]. Re-hosting after a match works in practice, so something must reset the instance between the AAR and the next "Host" [I]. Candidates: the scene load destroying the combat objects, the profile or BtMpFix code, or the next `CombatGameState` init. **[?] Which, and when.** This decides whether the old connections are still up when players reach the browser.
- The other reset paths are all for errors: `CombatHUDMultiplayer.CloseCombatGame` (disconnect popups), `Briefing`'s network-error "Exit", `GameCommandMessageHandler` on `NetworkCommand.Shutdown` / `Block`, and `MultiplayerSkirmishLobby.LeaveLobby`.

### 1.3 The server cannot start a second game [O]
- `BattleTechServerInstance.CheckForGameStart` runs only while the private field `bool gameStarted` is false. It sets it to true and calls `_lobbyManager.SetLobbyType(LobbyId, GameLobbyType.InGame)` when the game starts. **Nothing ever sets `gameStarted` back to false.** A server instance is good for exactly one match.
- Session status is reported by the clients. The server's `GameCommandMessageHandler` copies the status each client sends into `NetworkSession.ClientGameStatus`, and sets `MatchLoaded` when a client reports its load. A new `NetworkSession` starts at `LobbyNotReady`.
- The mod already patches `CheckForGameStart` (prefix, postfix and transpiler in `Patches/ServerStartPatches.cs`) and replaces the contract it builds for campaign missions.

### 1.4 The lobby screen assumes a fresh connection [O]
- `MultiplayerSkirmishLobby` is created by `GameBrowser` in two ways only: "Host" (a new server) and, on `NetworkEventType.Connected`, `.JoinLobby(gameInfo)` for a guest.
- Its `Init()` builds a new `MultiplayerLobbyState`, sets its state to `LobbyNotLive`, subscribes to the lobby messages (`PlayerJoined`, `PlayerLobbyReady`, `OnLobbySettingsUpdate`, `PlayerDisconnected`, `NetworkEvent`) and loads pilots and mechs. Its roster comes from those messages, so a lobby screen opened on an existing session would start with an empty player list [I].

---

## 2. Two ways to keep a group together

### 2.A Keep the session alive (preferred) [I]
After the AAR, nobody goes to the browser. The same server and connections carry on into the next mission.
1. On "Continue" during an operation, skip the queued multiplayer launch and the trip to `GameBrowser`. Load the main menu scene as usual, then open the mod's own **operation screen** in place of the browser.
2. Make sure nothing calls `NetworkGameInstance.Reset()` or `StopAllServers()` while an operation is running. See §1.2 [?].
3. Server side, re-arm the server: set `gameStarted = false` (Harmony `Traverse`), set the lobby type back to the open lobby type, and clear the mod's turn-barrier and pending-synchronised-message state.
4. Each client reports `LobbyNotReady`, then `LobbyReady` when its player presses Ready on the operation screen. The existing `CheckForGameStart` path, with the mod's patches, then builds and sends the next contract.
- Pros: no reconnecting, no lobby discovery, and the host keeps authority.
- Risks: per-match state left over in the server, the client `NetworkGameSession`, the turn director barrier or the mod's own static state. Guests pressing Continue at different times (the server must wait for everyone). The vanilla lobby screen cannot simply be reopened (§1.4), so the operation screen must be the mod's own.

### 2.B Re-host and auto-join [I]
Accept the teardown. The host's client creates a new lobby automatically after the AAR with the operation settings preloaded, and each guest's client finds that lobby and joins it.
- Needs a way for guests to find the new lobby without the browser (matchmaking by host ID, or the address BtMpFix connects to) [?].
- More moving parts, and a guest who is slow on the AAR may miss the new lobby. Only worth it if 2.A fails at runtime.

### 2.C Not possible: one long mission [O]
The user's example as a single continuous battle would need new objectives, regions and spawns. Those live in the map scenes and `_LayerData.bin` files, which the mod cannot author (spec 11 §1). An operation of several contracts gets the same feel.

---

## 3. Runtime probe before building (do this first) [?]
A debug-logging build, run once with a host and one guest, answers §1.2 and the 2.A risks. Log on both machines:
- at AAR "Continue", at `MainMenu` load, at `GameBrowser.Init`, and at each `NetworkGameInstance.Reset()` (with a stack trace): `NetworkGameInstance.State`, `IsNetworkGameActive()`, `ActiveSession != null`, `ConnectionController.IsConnected()`;
- on the host: the server's `gameStarted`, its session count and each session's `ClientGameStatus`.

If the connections survive until `GameBrowser` (or until "Host"), 2.A only has to stop the reset and re-arm the server. If they drop at the scene load, 2.A must also suppress that.

---

## 4. Operation design (mod decisions) [I]

### 4.1 Optional, chosen in the co-op panel
- The host's co-op panel gets **Mode: Single mission | Operation**. Single mission is the default and behaves exactly as now.
- Operation adds a **length** (2–5 missions; default 3) and a **preset**. Guests see the choice in the settings chat line, as now.
- Any player may leave between missions. The others carry on, as long as the host stays (the AI needs the host; spec 03 R14). If the host leaves, the operation ends for everyone, and every company keeps what it has earned so far.
- The host can also end the operation early from the operation screen.

### 4.2 Stages
- Each stage is one campaign contract of the mission types the mod already supports.
- **Same map where possible.** Six base-game maps carry four or more of the campaign types [O, MDD `EncounterLayer`, `IncludeInBuild = 1`]:

  | Map | Types (contract type IDs) |
  |---|---|
  | `mapGeneral_craterField_bMars` | DestroyBase 6, Rescue 9, Assassinate 10, DefendBase 11, AmbushConvoy 15 |
  | `mapGeneral_frigidSteppes_iTnd` | 6, 9, 10, 11, 15 |
  | `mapGeneral_alpinePass_iGlc` | 6, 9, 11, 15 |
  | `mapGeneral_mountainHold_bMoon` | 6, 9, 11, 15 |
  | `mapGeneral_rawCliffsides_vHigh` | 6, 9, 10, 15 |
  | `mapGeneral_riverDelta_vLow` | 6, 9, 10, 15 |

  Battle (SimpleBattle) layers were not part of this query, and no Rescue or DefendBase is enabled in co-op yet (they are in roadmap item 2).
- Presets with today's four types, for example:
  - *Raid:* Ambush Convoy, then Destroy Base.
  - *Strike:* Battle, then Assassinate, then Destroy Base.
  - *Random:* random supported types, keeping one map when one carries enough of them.
- Each contract sets its own base position and side, so a run of stages on one map is one area, not one continuous story.
- Difficulty rises a step every stage or two (optional).

### 4.3 What carries over between stages
- **Within an operation there is no time for a mech bay or a med bay.** Armour and structure damage, destroyed components, used ammunition and pilot injuries stay as they were when the mission ended. A destroyed mech or a dead pilot is gone for the rest of the operation.
- Each player may swap in a different mech or pilot from their own company between stages, if they have spares that are ready.
- Pay, salvage and XP are recorded per stage in the company save as now (spec 12), so a crash or a leaving player keeps what was earned. A **completion bonus** is paid only if the last stage is won.
- Days pass only once, for the whole operation, when it ends. Repairs, healing and upkeep then run as for a single mission, with that operation's length in days.
- Losing a stage (every human mech destroyed, or the contract failed) ends the operation.
- The store and refits stay closed during an operation.

### 4.4 The operation screen (between stages)
- A mod screen in place of the vanilla lobby. It shows the operation's progress (stages done, result of the last one), each player with a ready mark, and the local player's lance with its carried-over damage.
- Players can swap mechs or pilots from their company, then press Ready. The host also has "Next mission" (when everyone is ready) and "End operation".

### 4.5 Operation state
- Held by the host and sent to every client with the next contract: operation id, preset, length, stage index, the stages' contract types and map, each stage's result, and the players taking part.
- Each client keeps a copy in its company save (`ActiveOperation`) so the bonus and the end-of-operation days can be applied even if the session drops.
