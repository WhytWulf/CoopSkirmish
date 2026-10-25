# 07 - Up to 4 humans: server admission, slots, slot-to-team mapping, lobby state (Milestone 2)

Status tags: **[O]** = observed in decompiled Assembly-CSharp / BattleTech.Common (C# or IL). **[I]** = inferred, not verified at runtime.

Scope: the SERVER / SESSION / LOBBY side of going from 2 to 4 humans in a co-op MP skirmish (versus stays 2-player). Combat-side work (teams for slots 3/4, `GetMachineID`, hostility, spawners, HUD/AAR) is out of scope and only referenced. Builds on spec 01 (§3 list of 2-player assumptions), spec 02 (§1 lobby flow) and spec 06 (Milestone 1 hooks H1-H8).

Planned slot-to-team map (used by every patch below; call it `CoopSlots.TeamForSlot(int)`):

| Slot | Team | GUID | Heraldry id (proposed) |
|---|---|---|---|
| 0 | none (invalid slot, `NetworkGameSession.INVALID_PLAYER_SLOT`) | "" | - |
| 1 | Player1Team | bf40fd39-ccf9-47c4-94a6-061809681140 | heraldryDef_mpPlayer1 (vanilla) |
| 2 | Player2Team | 757173dd-b4e1-4bb5-9bee-d78e623cc867 | heraldryDef_mpPlayer2 (vanilla) |
| 3 | Player1Support | 9ed02e70-beff-4131-952e-49d366e2f7cc | heraldryDef_mpPlayer3 (new) |
| 4 | Player2Support | ec3652ee-2f77-4a96-a9ee-55309fbf3d8d | heraldryDef_mpPlayer4 (new) |

Design rule **[I]**: the slot mapping must be **state-free** (depend only on the slot number, never on `CoopSettings`). `CoopSettings` lives only on the host; guests run the same patches with `Enabled == false`. Slots 3 and 4 can only exist when the host admitted them (co-op on), so mapping them unconditionally is safe and leaves vanilla 2-player behaviour bit-identical. Only the **admission cap** and **MaxPlayerCount** read `CoopSettings.Enabled` (host-only code).

Existing mod state relevant here: H1/H2/H3 (`CheckForGameStart` transpiler + arm/disarm, `Contract.Accept` prefix), H4 (`IsGuestReady` solo postfix), H5 (`RefreshLobbyStatusMessage`), H7 (`OnPlayerJoined` notice), sync patches (`AllClientsReported`, `ReceivedStats` using `ServerSessions.PlayerCount`). H8 (reject after `gameStarted`) is **not** implemented yet and becomes mandatory here (§5.3).

---

## 1. Admission

### 1.1 `NetworkServerAuthentication.HandleApprovalRequest` [O]
- Type `BattleTech.Network.Server.NetworkServerAuthentication : IAuthenticationHandler`.
- Signature: `public ConnectionHandshakeResponse HandleApprovalRequest(ConnectionHandshake handshake, ISocketEndpoint socket, SocketConnection connection)` (final virtual, interface impl; code size 0x261). Private fields `INetworkSessionManager _sessionManager`, `IGameServer _gameServer`.
- Checks run in this order: count gate, server token, duplicate PlayerID, password hash, CRC (§6), ban list, version. On success it calls `_sessionManager.GetOrCreateSession(connection, handshake.PlayerHandle, handshake.PlayerID, handshake.ServerToken, handshake.HeraldryJson, handshake.MPUnlockJson)` and returns `{IsAccepted=true, ClientToken, IsHost, PlayerSlot}` taken from the new session's `PlayerInfo`.
- The gate is the very first thing after the closure setup. IL shape:
  ```
  IL_000d: ldarg.0
  IL_000e: ldfld     INetworkSessionManager NetworkServerAuthentication::_sessionManager
  IL_0013: callvirt  NetworkSession[] INetworkSessionManager::GetSessions()
  IL_0018: ldlen
  IL_0019: conv.i4
  IL_001a: ldc.i4.2            // <-- the cap
  IL_001b: blt.s     IL_002e   // count < 2 -> continue; else fall through to "This lobby is full."
  ```
  It is the **first** `ldc.i4.2` and the **first** `ldlen` in the method. The full branch is the short form `blt.s`.
- **Patch A1 (transpiler)**: replace that `ldc.i4.2` (first `Ldc_I4_2`, or `Ldc_I4`/`Ldc_I4_S` with operand 2, following the first `ldlen; conv.i4`) with `call int32 CoopGate::MaxSessions()`, keeping its labels. `MaxSessions()` returns `CoopSettings.Enabled ? 4 : 2` (or a setting, clamped to 2..4). Vanilla is unchanged when co-op is off.
- **Patch A2 (prefix, the missing H8)**: `static bool Prefix(NetworkServerAuthentication __instance, ref ConnectionHandshakeResponse __result)`. Read `_gameServer` (Traverse), cast to `BattleTechServerInstance`, read private `bool gameStarted`. If true, set `__result = new ConnectionHandshakeResponse { Error = "Match already in progress." }` and return false. Needed because a late joiner stalls `MatchLoaded -> BeginGame` (§5.3).
- **[I] Toggle guard**: if the host turns co-op off while 3-4 sessions are present, nothing in vanilla stops a 3-4 player versus start. Either lock the co-op toggle in the overlay while `PlayerCount > 2`, or add to the existing H2 `CheckForGameStart` prefix: `if (!CoopSettings.Enabled && playerSessions > 2) return false;` (skips the frame; countdown never completes).

### 1.2 `BattleTechServerInstance.GetGameInfo` [O]
- Signature: `public NetworkGameInfo GetGameInfo()` (code size 0x287). Returns null if `SessionState`, `_sessionManager`, `Configuration` or `SessionState.LobbySettings` is null.
- Sets `PlayerCount = (byte)_sessionManager.GetSessions().Length` and `MaxPlayerCount = 2` in the object initializer. IL: `dup; ldc.i4.2; callvirt instance void NetworkGameInfo::set_MaxPlayerCount(uint8)` at IL_00ba-IL_00bc.
- `NetworkGameInfo` (BattleTech.Common.Models) has `public byte PlayerCount {get;set;}`, `public byte MaxPlayerCount {get;set;}` (ctor default 2), `public bool IsJoinable`.
- Consumers: LAN discovery (`ServerManager` answers a discovery request with `Socket.SendDiscoveryResponse(endpoint, gameServer.GetGameInfo())`, serialized with JsonConvert), `GameLobbyManager.RegisterLobby`, and `Matchmaking.UpdateLobby` on every session add/remove (`OnNetworkSessionChanged`) and settings update.
- **Patch A3 (postfix)**: `static void Postfix(ref NetworkGameInfo __result)`: if `__result != null && CoopSettings.Enabled`, set `__result.MaxPlayerCount = (byte)CoopGate.MaxSessions()`. A postfix is enough; no transpiler needed.

### 1.3 Client-side browser gating [O]
- `GameBrowser.ReceiveButtonPress("Join")`: joins only if `IsJoinable && PlayerCount < MaxPlayerCount && join button enabled`.
- `GameBrowser.RefreshJoinGameButton()`: enables the button when `MaxPlayerCount > PlayerCount && IsJoinable`.
- `ServerListViewItem.SetData(...)`: row is `Unavailable` when `PlayerCount >= MaxPlayerCount || !IsJoinable`.
- All three read the `NetworkGameInfo` the host sent (discovery JSON or matchmaking), so A3 fixes them; no client patch is needed. A direct-IP join path that calls `NetworkGameInstance.Connect` itself bypasses them entirely. The real cap is always A1.

---

## 2. Slots

### 2.1 `NetworkSessionManager.GetOrCreateSession` [O]
- Type `BattleTech.Network.Server.Sessions.NetworkSessionManager : INetworkSessionManager`; private `List<NetworkSession> _sessions`, private `GameSessionState _sessionState`.
- Signature: `public NetworkSession GetOrCreateSession(SocketConnection connection, string playerHandle, string playerId, string serverToken, string mpHeraldryJson, string mpUnlockJson)` (code size 0x226).
- Flow: it returns null if the arguments are missing. It returns an existing session when one matches `(Connection == connection || PlayerID == playerId) && GetServerToken() == serverToken`. Otherwise it constructs `new NetworkSession(playerId, NetworkSessionType.Player, serverToken, GenerateClientToken(), _messageResolver)`, **adds it to `_sessions` first**, then sets `PlayerInfo.PlayerSlot = _sessions.Count`, then heraldry, unlock, handle, connection and socket. `IsHost` is `_sessionState.HostPlayerID == playerId`, or `slot == 1` when `_sessionState` is null. It logs, then publishes `NetworkSessionChanged(Added)` on the server MessageCenter.
- IL of the slot assignment (the only `get_Count` in the method):
  ```
  IL_0106: ldloc.2                                  // new session
  IL_0107: callvirt NetworkPlayerInfo NetworkSession::get_PlayerInfo()
  IL_010c: ldarg.0
  IL_010d: ldfld    List<NetworkSession> NetworkSessionManager::_sessions
  IL_0112: callvirt int32 List<NetworkSession>::get_Count()
  IL_0117: callvirt void NetworkPlayerInfo::set_PlayerSlot(int32)
  ```
- Problem [O]+[I]: the slot is the count, and slots are never reused or renumbered. With 4 players, if slot 2 leaves, the list is [1,3,4], and the next joiner gets `Count = 4`, which duplicates slot 4.
- **Patch S1 (transpiler, recommended)**: replace `callvirt List<NetworkSession>::get_Count()` (IL_0112) with `call int32 CoopSlots::LowestFreeSlot(List<NetworkSession>)`. The stack shape is the same (list in, int out). The new session is already in the list with `PlayerSlot == 0`, so the helper returns the smallest `k >= 1` such that no session has `PlayerInfo.PlayerSlot == k`. With `_sessionState == null` the `slot == 1` host fallback still works.
- Alternative S1b (postfix, no IL): `static void Postfix(NetworkSessionManager __instance, NetworkSession __result)`. If another session in `_sessions` has the same `PlayerSlot`, reassign `__result.PlayerInfo.PlayerSlot` to the lowest free slot. **[O]** Between the assignment and the return, only the debug log, the `IsHost` fallback and `NetworkSessionChanged` (consumed only by `OnNetworkSessionChanged` -> `Matchmaking.UpdateLobby(GetGameInfo())`, which carries counts, not slots) see the slot. So a postfix is safe too, and `HandleApprovalRequest` reads the slot after the call returns.

### 2.2 Session removal on leave [O]
- `public void RemoveSession(NetworkSession session)`: removes it from `_sessions` and publishes `NetworkSessionChanged(Removed)`. Slots of the remaining sessions are unchanged, so lowest-free reuse (S1) gives a rejoiner its old slot back if nobody took it.
- Callers:
  - Server `DisconnectMessageHandler.OnNetworkEvent` (subscribed to `NetworkEvent`) on `Disconnected` or `ClientDisconnected`: it finds the session by connection, removes it, and sends a `LeaveGameNetworkMessage{PlayerHandle, PlayerSlot, PlayerID, Reason}` to the others (to all remaining sessions for `Disconnected`).
  - Server `DisconnectMessageHandler.HandleMessage` (a client-sent `LeaveGameNetworkMessage`, for example a surrender): forwards it to `GetOtherSessions(session)`, then calls `RemoveSession`. The later socket `ClientDisconnected` then finds no session and only logs. **[O]** If the sender session is null, `GetOtherSessions(null)` throws inside its lambda. This is a vanilla edge case and has nothing to do with N.
  - `EndSession(clientToken, reason)`: removes the session and disconnects its socket.
- A reconnect after `SuddenDisconnect` is a new approval. It is rejected as "same user ID" until the old session is removed, and then gets a new session (and with S1, its old slot if free).

### 2.3 How each client learns its own PlayerSlot [O]
- **Only source: the handshake response.** `ConnectionHandshakeResponse` (`[SerializableContract]`, networked members `IsAccepted`, `Error`, `PlayerSlot`, `IsHost`, `ClientToken`) is the Lidgren approve hail (and the loopback return value for the host).
- `AbstractSocketConnectionStrategy.OnRemoteHail(byte[] data)` (public) deserializes it and sets `NetworkGameInstance.ActiveSession.PlayerSlot` and `.IsHost`. A full-assembly scan finds `NetworkGameSession.set_PlayerSlot` called **only** here.
  - Lidgren: `LidgrenEndpoint` invokes the hail callbacks for the endpoint **before** it raises `NetworkEventType.Connected`.
  - Loopback: `LoopbackEndpoint.Connect` calls `remoteHailCallback` synchronously, then raises `Connected`.
  - So the slot is set before `GameBrowser.OnNetworkEvent(Connected)` calls `MultiplayerSkirmishLobby.JoinLobby`, and before the lobby's own `OnNetworkEvent(Connected)` calls `_lancePreview.SetPlayerTeamGuid(ActiveSession.TeamGUID)`.
- `NetworkGameInstance.Connect(gameInfo, passwordHash, isHost)` calls the private `NetworkGameSession CreateSession(bool isHost)` **before** connecting, so `PlayerSlot` is 0 until the hail arrives.
- `JoinGameNetworkMessage` (with `PlayerSlot`) is only ever sent **about other** sessions (§5.1). A client is never told its own slot this way.
- `MultiplayerSkirmishLobby.JoinLobby(NetworkGameInfo)` builds a **separate** `NetworkPlayerInfo { PlayerSlot = 2, ... }` for `_state.Opponent` (UI only). It does **not** touch `ActiveSession.Player`. Readers of `_state.Opponent`: `RefreshReadyStatuses` (a null check) and `RefreshPlayerNames` (handle and `HeraldryDefIdForPlayerSlot(Opponent.PlayerSlot)` for the header).
  - **Conclusion:** once the server assigns 3 or 4, guests 3 and 4 already have the correct `ActiveSession.PlayerSlot` before the lobby, the lance panel and `StartGame`. `NetworkGameSession.TeamGUID` (and so `LaunchContract`'s `localTeamGuid`) reads it.
  - Optional cosmetic: a postfix on `JoinLobby` that sets `_state.Opponent.PlayerSlot = ActiveSession.PlayerSlot`.

---

## 3. Every slot-to-team / slot-to-heraldry mapping

### 3.1 `NetworkGameSession.TeamGUID` (client) [O]
- `BattleTech.Network.Models.NetworkGameSession`: `public string TeamGUID { get; }`, code size 0x23. Slot 0 gives `string.Empty`; slot other than 1 gives the P2 GUID; slot 1 gives the P1 GUID. Related: `public int PlayerSlot {get;set;}` (forwards to `Player.PlayerSlot`), `public NetworkPlayerInfo Player`, `public List<NetworkPlayerInfo> RemotePlayers`, `DisconnectedPlayers`, `public NetworkPlayerInfo[] AllPlayers` (RemotePlayers then Player).
- Callers [O]:
  - client `GameContractMessageHandler` StartGame lambda: `LaunchContract(contract, overrideId, ActiveSession.TeamGUID)`;
  - `NetworkGameInterface.SendLance(LanceConfiguration)`: throws `InvalidOperationException` if `LanceCount(TeamGUID) == 0`;
  - `MultiplayerSkirmishLobby.OnNetworkEvent(Connected)`: `_lancePreview.SetPlayerTeamGuid`;
  - `MultiplayerSkirmishLobby.OnLastUsedRefreshed`: the lance panel team and `IsLanceValid`;
  - `ArenaLobby` and `SkirmishMenu` (legacy screens).
  - `GameInstance.LaunchContract` only **logs** P1 vs P2; it does not branch.
- **Patch T1 (postfix)**: `[HarmonyPatch(typeof(NetworkGameSession), "TeamGUID", MethodType.Getter)] static void Postfix(NetworkGameSession __instance, ref string __result)`. When `__instance.PlayerSlot` is 3 or 4, set `__result = TeamForSlot(slot)`.
  - Effect: the guest's lobby lance is built under P1Support/P2Support, `SendLance` validates against the same GUID, and combat starts with `LocalPlayerTeamGuid` = support GUID. The combat side must then make that team human (spec 02 §5b.4).
  - **[I]** The getter is 35 bytes of IL. That is above Mono's default inline limit (about 20 bytes), so callers should not inline it. Verify with a log line in the postfix.
- Side effect [I]: `SaveLastUsedLance` stores the lance under the support GUID. The next time the player is slot 1 or 2, `IsLanceValid(lance, team, ...)` fails for that bracket and the panel falls back to its default. This is harmless.

### 3.2 Server `GameContractMessageHandler.HandleMessage`, LanceUpdate [O]
- `BattleTech.Network.Server.GameContractMessageHandler`: `public void HandleMessage(SocketConnection sender, NetworkMessage message)`. `senderSession` is hoisted into a closure (`<>c__DisplayClass6_0`, local 0) because the GameUpdate branch's LINQ captures it.
- The LanceUpdate case computes the team from the slot (1 gives P1, else P2). It rejects with `NetworkResponseMessage{ResendMessage}` if `LanceConfiguration == null || LanceCount(team) == 0`. Otherwise it clears `PlayerLance` and copies **all** units (`GetLanceUnits()` with no team filter) into it.
- With T1 and no fix here, slot 3/4 lances (under the support GUID) fail validation, and the client is asked to resend forever **[I]**.
- IL shape (identical idiom to 3.3):
  ```
  IL_018b: ldloc.0
  IL_018c: ldfld    NetworkSession <>c__DisplayClass6_0::senderSession
  IL_0191: callvirt NetworkPlayerInfo NetworkSession::get_PlayerInfo()
  IL_0196: callvirt int32 NetworkPlayerInfo::get_PlayerSlot()
  IL_019b: ldc.i4.1
  IL_019c: beq.s    IL_01a5
  IL_019e: ldstr    "757173dd-b4e1-4bb5-9bee-d78e623cc867"
  IL_01a3: br.s     IL_01aa
  IL_01a5: ldstr    "bf40fd39-ccf9-47c4-94a6-061809681140"
  IL_01aa: stloc.3                                  // teamDefinition
  ```
- **Patch T2 (transpiler)**: match `callvirt get_PlayerSlot` followed by `ldc.i4.1`, `beq(.s)`, `ldstr "757173dd…"`, `br(.s)`, `ldstr "bf40fd39…"`. Replace `ldc.i4.1` with `call string CoopSlots::TeamForSlot(int32)` and turn the next four instructions into `nop`, keeping their labels. The stack becomes slot, then string, which the following `stloc` consumes. The match occurs once in this method.
  - No-IL alternative: a prefix that handles only `ContractType == LanceUpdate` with sender slot >= 3. It gets the session through `Traverse(_sessionManager).GetSession(sender)`, validates `LanceCount(TeamForSlot(slot)) > 0`, copies the units into `PlayerLance`, and returns false. Otherwise it returns true.

### 3.3 `BattleTechServerInstance.CheckForGameStart` lance copy [O]
- Same idiom inside the per-session loop over `GetSessionsOfType(NetworkSessionType.Player)`. Here the session is `dup`'d, so it stays on the stack under the GUID:
  ```
  IL_015d: ldelem.ref
  IL_015e: dup
  IL_015f: callvirt NetworkPlayerInfo NetworkSession::get_PlayerInfo()
  IL_0164: callvirt int32 NetworkPlayerInfo::get_PlayerSlot()
  IL_0169: ldc.i4.1
  IL_016a: beq.s IL_0173
  IL_016c: ldstr "757173dd-…"
  IL_0171: br.s  IL_0178
  IL_0173: ldstr "bf40fd39-…"
  IL_0178: stloc.s 6                    // team guid; the dup'd session feeds get_PlayerLance next
  ```
  The same T2 rewrite works here (stack: session, slot, then session, string; `stloc.s 6` pops the string). It is the only `get_PlayerSlot` in the method.
- **Recommended instead (T3): rebuild in the existing `Contract.Accept` prefix. It is feasible [O]:**
  - `NetworkSession.PlayerInfo` is `public NetworkPlayerInfo PlayerInfo { get; private set; }`. `NetworkPlayerInfo` (BattleTech.Common.Models) has public get/set `Handle`, `PlayerID`, `IsHost`, `PlayerSlot` (int), `IsReady`, `HeraldryDefJson` and `MPUnlockJson`.
  - `NetworkSession.PlayerLance` is `public List<SpawnableUnit> PlayerLance { get; }`. Also public: `ClientGameStatus`, `SessionType`, `ClientToken`, `PlayerID`.
  - `BattleTechServerInstance._sessionManager` is a **private** `INetworkSessionManager`. `INetworkSessionManager.GetSessionsOfType(NetworkSessionType)` is public. `ServerSessions` already reaches it via Traverse.
  - In the H2 prefix, also store `__instance` (the server) in a static. In the H3 Accept prefix (armed, one-shot):
    1. `contract.Lances.Clear("")` (an empty string clears the whole dictionary [O]);
    2. for each Player session, for each unit in `PlayerLance`: `contract.Lances.AddUnit(new SpawnableUnit(TeamForSlot(session.PlayerInfo.PlayerSlot), unit))`;
    3. add the AI units as today.
  - The copy constructor `SpawnableUnit(string, SpawnableUnit)` is the one vanilla uses (it copies the JSON and calls `FromJSON`). This runs after vanilla's copy and before `IsValid`/serialization, so it fully replaces the P2-for-everyone result. No IL is needed.
  - Caveat: `Armed` is only set when `CoopSettings.Enabled`, which is the only case with slots >= 3.

### 3.4 `HeraldryDef.HeraldryDefIdForPlayerSlot` [O]
- `public static string HeraldryDefIdForPlayerSlot(int playerSlot)`: slot 1 gives `HeraldryDef_MultiplayerPlayer1` ("heraldryDef_mpPlayer1"), anything else gives `HeraldryDef_MultiplayerPlayer2` ("heraldryDef_mpPlayer2"). Code size **16 bytes**.
- Callers:
  - lobby/client: `JoinMessageHandler.HandleMessage`, `MultiplayerSkirmishLobby.RefreshPlayerNames` (x2), `OnLastUsedRefreshed`, `LobbyChatModule.RefreshPlayerHeraldry`;
  - combat/AAR: `CombatHUDOpforBreadcrumb.OnAddedToHierarchy`, `AAR_SkirmishPlayerVsPlayer_Widget.SetupPlayer` / `SetupOpponent`;
  - legacy: `ArenaLobby`.
- `JoinMessageHandler` registers each remote player's heraldry with `ProfileManager.AddOrUpdateMPHeraldry(def, HeraldryDefIdForPlayerSlot(slot))`. With slots 3 and 4 mapped to mpPlayer2, players 3 and 4 **overwrite** player 2's heraldry on every machine.
- `ProfileManager.AddOrUpdateMPHeraldry(HeraldryDef def, string idOverride = "")` [O]: with an override it clones the def with `Description.Id = idOverride`, stores it in the private `_heraldryResources` dictionary, and adds a memory entry to `profileManifest` if missing. **Any id works**, so new ids "heraldryDef_mpPlayer3" and "heraldryDef_mpPlayer4" can be registered.
- **Patch H-1 (postfix)**: `static void Postfix(int playerSlot, ref string __result)`: slot 3 gives "heraldryDef_mpPlayer3", slot 4 gives "heraldryDef_mpPlayer4".
  - **[I] Inlining risk:** 16 bytes is under Mono's inline limit, so callers JIT-compiled after patching may inline the original body and bypass the patch. Verify in game: log from the postfix and check that a guest-3 join registers mpPlayer3.
  - If the postfix is bypassed, patch the callers that matter instead: a `JoinMessageHandler.HandleMessage` postfix that re-registers `HeraldryDefJson` under the slot-3/4 id, and `RefreshPlayerNames`, which is cosmetic.
  - **[I]** Whether `DataManager.Heraldries` / `SetHeraldryImage` resolve a profile-manifest id that is not mpPlayer1/2 is unverified. A failure only blanks an icon.

### 3.5 `NetworkGameInstance.CreateSession` heraldry [O]
- `private NetworkGameSession CreateSession(bool isHost)`: if the profile has an MP heraldry, it registers it as `isHost ? mpPlayer1 : mpPlayer2`, then builds `Player = new NetworkPlayerInfo{IsHost, Handle, PlayerID, HeraldryDefJson, MPUnlockJson}` (slot 0). It runs **before** the slot is known, so guest 3 first registers its own heraldry as mpPlayer2. That entry is later overwritten by guest 2's `JoinGameNetworkMessage`.
- **Patch H-2 (postfix on `AbstractSocketConnectionStrategy.OnRemoteHail(byte[])`, public)**: once `ActiveSession.PlayerSlot >= 3`, call `ProfileManager.AddOrUpdateMPHeraldry(ProfileManager.ActiveSession.MultiplayerHeraldry, HeraldryDefIdForPlayerSlot(slot))` (null-check the heraldry). This is cleaner than patching `CreateSession`, which cannot know the slot.
- Combat team heraldry (`Team.GetPlayer1sMercUnitHeraldryDef` / `GetPlayer2sMercUnitHeraldryDef` use mpPlayer1/2) is combat-side: P1Support/P2Support need their own mapping there.

---

## 4. Lobby client state with 3-4 players

### 4.1 Data structures [O]
- `MultiplayerLobbyState` (`BattleTech.UI`) has exactly `NetworkPlayerInfo Host`, `NetworkPlayerInfo Opponent`, plus `LobbySettings`, `PlayersReadiedOn`, `HostPlayerId`, `LobbyCreationTime`, `IsHost()` and `GetSession()` (= `NetworkGameInstance.ActiveSession`).
- The authoritative per-client player list is `ActiveSession.RemotePlayers` (filled by `JoinMessageHandler`, emptied by `DisconnectMessageHandler`) plus `ActiveSession.Player`. **The IMGUI overlay should draw from `ActiveSession.AllPlayers`** (handle, slot, IsHost, IsReady), not from `_state`.

### 4.2 3rd/4th `PlayerJoinedMessage` [O]
- `JoinMessageHandler` adds the player to `RemotePlayers` and publishes `PlayerJoinedMessage(info)`. `MultiplayerSkirmishLobby.OnPlayerJoined` (private) sets `_state.Host` if `IsHost`; otherwise it **overwrites** `_state.Opponent` and calls `SetState(HaveOpponent)`. Then it calls `RefreshPlayerNames` and `RefreshReadyStatuses`. `LobbyChatModule` appends the player to its private `_remotePlayers`.
- **No exception.** The effects are cosmetic:
  - the header shows only the last-joined guest;
  - on guest N, `_state.Opponent` (originally itself, from `JoinLobby`) is replaced by another guest;
  - the chat icon uses `_remotePlayers.FirstOrDefault()`.
- No patch is needed beyond the overlay list.

### 4.3 Readiness: what breaks [O]
- Ready flow: the server echoes `LobbyReady`/`LobbyNotReady` to **all** sessions with `PlayerID` = the requester's ID (`session.CreateMessage`). The client `GameCommandMessageHandler` finds the player in `AllPlayers` by `message.PlayerID`, sets `IsReady`, and publishes `PlayerLobbyReadyMessage{IsReady, Player}`. This part is N-safe.
- `NetworkGameSession.IsGuestReady(int? index = 0)` (106 bytes) looks only at the **first** non-host in `AllPlayers` (RemotePlayers come before the local Player). All 8 call sites are in `MultiplayerSkirmishLobby` and pass index 0:
  1. `RefreshReadyStatuses` call 1 (IL_00b4, non-host branch): the bottom-button text READY/UNREADY. On guest 3 this reads **guest 2's** state, so the label is wrong.
  2. `RefreshReadyStatuses` call 2 (IL_011d, only when `Opponent == null`): stamps `PlayersReadiedOn`.
  3. `RefreshReadyStatuses` call 3 (IL_014e): the header guest status.
  4. `Update`, and 5-6. `RefreshLobbyStatusMessage` (x2), and 7. `OnPlayerLobbyReady`: countdown text and the `PlayersReadiedOn` stamp. They consider only the first guest, so the host shows "GAME STARTING IN" while guests 2-3 are unready, and the stamp happens at the wrong moment.
  8. `OnLobbySettingsUpdate` (IL_0079): `if (!IsHost() && IsGuestReady(0)) ReceiveButtonPress("Bottom Button")`. This is meant as "un-ready myself when the host changes settings". On guest 3 it tests **guest 2**. If guest 2 is ready, a host settings change **toggles guest 3** (to READY if it was unready). If guest 2 is not ready, a ready guest 3 stays ready with a stale lance. **This is a functional bug.**
- The server start condition is unaffected: `CheckForGameStart` uses `All(ClientGameStatus == LobbyReady)` over all sessions (spec 06 §1.2), so the UI is only advisory.
- **Patch R1 (transpiler, two call sites)**: in `RefreshReadyStatuses` (the **first** `callvirt NetworkGameSession::IsGuestReady(Nullable<int32>)`) and in `OnLobbySettingsUpdate` (its only one), replace the `callvirt` with `call bool CoopLobby::LocalReady(NetworkGameSession, Nullable<int32>)`. The stack shape is identical (instance, then the `int?` built by `ldc.i4.0; newobj Nullable<int32>::.ctor`), and the helper returns `session.Player.IsReady`. Both sites run only on non-hosts, where "the guest" means "me", so this is also correct for vanilla 2-player.
- **Patch R2 (extend the existing H4 postfix on `IsGuestReady`)**: `static void Postfix(NetworkGameSession __instance, int? index, ref bool __result)`. When `index` is 0 or null, set `__result = guests.Length > 0 && guests.All(p => p.IsReady)`, where `guests = __instance.AllPlayers.Where(p => !p.IsHost)`. Keep the solo-co-op-host `true`. This is identical to vanilla with at most one guest, so it can run unconditionally (guests do not know `CoopSettings`). Call sites 2-7 then mean "all guests ready", which is what the countdown needs.
- `IsHostReady()` (the first `IsHost` player in `AllPlayers`) is fine for N.

### 4.4 Player leaving [O]
- Client `DisconnectMessageHandler.HandleMessage(LeaveGameNetworkMessage)`:
  - If `PlayerID` is the local profile, it publishes `PlayerDisconnectedMessage{Player = ActiveSession.Player}`.
  - Otherwise it finds the remote by `PlayerID`, removes it from `RemotePlayers`, adds it to `DisconnectedPlayers`, and publishes `PlayerDisconnectedMessage{Player = that info}`. That info can be null if the player is unknown; `RemotePlayers.Remove(null)` is harmless.
- `MultiplayerSkirmishLobby.OnUserDisconnected` (private, subscribed to `PlayerDisconnected`):
  - self: a "CONNECTION LOST" popup;
  - host: "Host has left the game";
  - **any other player:** `SetState(WaitingForOpponent)`, `_state.Opponent = null`, and refresh.
- With 3-4 players this is wrong but does not crash. When guest 2 leaves while guest 3 remains:
  - the host shows "WAITING FOR OPPONENT". The existing H5 patch doesn't apply because `RemotePlayers.Count > 0`. The bottom button still works because `WaitingForOpponent` and `HaveOpponent` share a branch, and the server still starts if everyone is ready.
  - guests also drop to `WaitingForOpponent`.
- **Patch L1 (prefix)**: `static bool Prefix(MultiplayerSkirmishLobby __instance, MessageCenterMessage message)`. If the leaving `Player` is not null, not local, and not host, **and** `ActiveSession.RemotePlayers` still contains a non-host (on the host), or always (on a guest):
  - set `_state.Opponent` to a remaining non-host: on the host, the first non-host remote; on a guest, its own `ActiveSession.Player`;
  - keep `HaveOpponent`;
  - call `RefreshLobbyStatusMessage()`, `RefreshPlayerNames()` and `RefreshReadyStatuses()` (all public);
  - return false.

  Otherwise return true (vanilla).
- `LobbyChatModule` removes the player from `_remotePlayers` on disconnect. That is fine.

### 4.5 Join-time edge [O]
- `JoinGameMessageHandler` sends the newcomer a `GameUpdate` (settings), so `OnLobbySettingsUpdate` runs on the newcomer. Without R1, if guest 2 is ready and the newcomer's `dataLoaded` is already true, the newcomer would auto-press READY. R1 fixes this.

---

## 5. Other server handlers with N sessions

### 5.1 `JoinGameMessageHandler` (server) [O]: N-safe
- It subscribes to `NetworkEvent` and acts on `ClientConnected`. It sends the newcomer's info to every other session. For each existing session it sends the newcomer that session's `JoinGameNetworkMessage`, then a `LobbyReady`/`LobbyNotReady` command stamped with **that session's** `PlayerID` (via `item.CreateMessage`). Ordering is per-connection reliable, so the join info always precedes the status. Finally it sends `GameUpdate` settings if the newcomer is not host. There are no 2-player assumptions.

### 5.2 `GameCommandMessageHandler` (server) [O]
- `public void HandleMessage(SocketConnection sender, NetworkMessage message)`.
- `LobbyReady` with an empty `PlayerLance` requests a `LanceUpdate` from that client. `LobbyReady`/`LobbyNotReady` set `ClientGameStatus` and echo to all sessions with `PlayerRequestingSlot`. Both are N-safe.
- **`Block`: bans and kicks every other session.** It adds each other session's `PlayerID` to `Configuration.BanList` and sends `Block` to each, which makes that client `LeaveLobby()`. It ignores `GameCommandNetworkMessage.Payload`, even though the client (`NetworkGameInterface.BlockPlayer(NetworkPlayerInfo)`) puts the **target's PlayerID** there (`Payload` is a networked member).
  - The lobby's Block button blocks `LobbyChatModule._remotePlayers.FirstOrDefault()`. It is hidden for guests by `JoinLobby` (`HideBlockButton(true)`), so only the host can block.
  - With 3-4 players, the host blocking one guest **kicks and bans all guests**.
- **Patch B1 (prefix)**: when `CommandRequest == NetworkCommand.Block`, do the same work only for the session whose `PlayerID == Payload` (find it through Traverse `_sessionManager`; ban list via `_gameServer.Configuration.BanList`), and return false. When the payload is empty, fall back to vanilla.
- **[I]** Optionally hide the chat Block button in co-op (`LobbyChatModule.HideBlockButton(true)`) and offer per-player kick in the overlay via `BlockPlayer(target)`.
- `MissionEnding` (host only) and `MatchLaunchReady` are fine.

### 5.3 `MatchLoaded -> BeginGame` [O]
- On `MatchLoaded` the server sets the sender's status. If **all** sessions are `MatchLoaded`, it sends `BeginGame` to each. On the client, `BeginGame` calls `UIManager.GetFirstModule<Briefing>().BeginPlaying()`. The check itself is N-agnostic.
- Failure modes [I]:
  - (a) A session admitted after `StartGame` stays `LobbyNotReady`, so `BeginGame` is never sent and everyone hangs at the briefing. Patch A2 prevents this.
  - (b) A session removed while others are loading: if it was the last one not loaded, no further `MatchLoaded` arrives to re-run the check, so there is a permanent hang.
    - Fix: subscribe on the server MessageCenter to `NetworkSessionChanged` (Removed), or postfix `NetworkSessionManager.RemoveSession`. If `gameStarted`, at least one session remains, all remaining sessions are `MatchLoaded`, and the mod's own "BeginGame sent" flag is false, send `BeginGame` to each.
    - Set the same flag in a postfix of the MatchLoaded path, so `BeginGame` is never sent twice.
  - (c) The client `Briefing.OnUserDisconnected` stores the leaver's `DisconnectReason` as `networkErrorMessage`. `HandleNetworkFailure` then aborts the load with an Exit popup **for any remote disconnect**. `CombatHUDMultiplayer.OnUserDisconnected` likewise closes combat on **any** `PlayerDisconnected`.
    - So with 3-4 humans, one guest leaving ends the match for everyone. Keeping the match alive (skip those handlers when the leaver is a non-host remote in co-op) is a combat-side decision. It also needs the leaver's team handed to the AI, and pending sync barriers re-evaluated (spec 01 §2; `PendingSynchronizedMessages` does not prune on removal).

### 5.4 `DisconnectMessageHandler` (server) [O]
- N-safe, apart from the null-session edge case in §2.2. `LeaveGameNetworkMessage` carries `PlayerSlot`, but clients match by `PlayerID`.

---

## 6. MP data hash / mod handshake

- `BattleTech.Data.DataManager`: `public static string GetMPDefHash()` (24 bytes of IL). It calls `GetDataHash(params BattleTechResourceType[])` over 21 gameplay def types, which HMACs every loose manifest file of those types (asset-bundled and Resources entries are skipped) and returns a Base64 string. `MPDataHash.mpDataHash` is a separate static constant and is not used by this check.
- Callers (full-assembly scan) [O]:
  1. `GameServerConfigurationFactory` protected ctor sets `GameServerConfiguration.CRC = DataManager.GetMPDefHash()` (host; `CRC` is `public string {get;set;}`).
  2. `AbstractSocketConnectionStrategy.InitiateConnection(NetworkGameInfo, PlayerProfile, string passwordHash = null)` (public virtual) sets `ConnectionHandshake.CRC = DataManager.GetMPDefHash()` (every client, including the host's loopback).
  3. `UnityGameInstance.CalcGameHash` sets `GameDefinitionHash`, which is only logged.
- Comparison [O]: `NetworkServerAuthentication.HandleApprovalRequest` rejects with "File mismatch detected! Are one of the clients modded?" when `string.IsNullOrEmpty(handshake.CRC) || _gameServer.Configuration.CRC != handshake.CRC`. This is check 5, after the password and before the ban/version checks. No other comparison was found. `handshake.Version` is compared separately against `Configuration.CompatibleVersions` (`VersionInfo.ProductVersion`). Leave that one alone.
- **Patch V1 (postfix)**: `[HarmonyPatch(typeof(DataManager), nameof(DataManager.GetMPDefHash))] static void Postfix(ref string __result)`, which appends a mod token such as `__result += "|CoopSkirmish/" + ModVersion` (from mod.json "Version" or the assembly version).
  - Because both the host config and every handshake go through it, an unmodded client (plain hash) or a different mod version is rejected with the file-mismatch error. A modded client joining an unmodded host is rejected too.
  - The DLL-only mod does not change def files, so without V1 unmodded clients would pass.
- **[I] Inlining risk:** 24 bytes is just above Mono's default 20-byte limit. Verify by logging `handshake.CRC` and `Configuration.CRC` (for example in the A2 prefix). If needed, use a call-site fallback that cannot be inlined:
  - postfix `GameServerConfigurationFactory.ToConfiguration()` to append to `__result.CRC`;
  - prefix `LidgrenEndpoint.Connect(IPEndPoint, NetworkGameInfo, object outgoingHail, Action<byte[]>)` **and** `LoopbackEndpoint.Connect(...)` (same signature) to append to `((ConnectionHandshake)outgoingHail).CRC`. The host's loopback must match the host config, so both endpoints need the patch.

---

## 7. Patch list (server/session/lobby, Harmony 1.2)

| # | Target (exact) | Kind | Purpose |
|---|---|---|---|
| A1 | `NetworkServerAuthentication.HandleApprovalRequest(ConnectionHandshake, ISocketEndpoint, SocketConnection)` | Transpiler: first `ldc.i4.2` (before `blt.s`) to `call CoopGate.MaxSessions()` | cap 4 in co-op, 2 otherwise |
| A2 | same | Prefix `ref ConnectionHandshakeResponse __result`, return false if server `gameStarted` | no late joiners (old H8) |
| A3 | `BattleTechServerInstance.GetGameInfo()` | Postfix `ref NetworkGameInfo __result`: MaxPlayerCount | browser and discovery show 4 |
| A4 | existing H2 prefix on `CheckForGameStart` | add `!Enabled && sessions > 2` means skip (or overlay lock) | no 3-4 player versus |
| S1 | `NetworkSessionManager.GetOrCreateSession(...)` | Transpiler: `List.get_Count` to `CoopSlots.LowestFreeSlot(List<NetworkSession>)` (or postfix S1b) | unique, reusable slots |
| T1 | `NetworkGameSession.get_TeamGUID` | Postfix: slots 3/4 to P1Support/P2Support | guest lance team and LocalPlayerTeamGuid |
| T2 | server `GameContractMessageHandler.HandleMessage` (LanceUpdate) | Transpiler on the slot-to-GUID idiom (or LanceUpdate prefix) | accept slot 3/4 lances |
| T3 | existing H3 `Contract.Accept` prefix (+ H2 stores server) | Rebuild `Lances` from sessions with `TeamForSlot` | correct teams in the contract |
| H-1 | `HeraldryDef.HeraldryDefIdForPlayerSlot(int)` | Postfix 3/4 to mpPlayer3/4 (check for inlining) | no heraldry overwrite |
| H-2 | `AbstractSocketConnectionStrategy.OnRemoteHail(byte[])` | Postfix: re-register own heraldry for slot >= 3 | own heraldry id |
| R1 | `MultiplayerSkirmishLobby.RefreshReadyStatuses` (1st `IsGuestReady`) and `OnLobbySettingsUpdate` | Transpiler: `callvirt IsGuestReady` to `call CoopLobby.LocalReady(NetworkGameSession, int?)` | guest acts on its own readiness |
| R2 | `NetworkGameSession.IsGuestReady(int?)` (extend H4) | Postfix: all non-hosts ready (+ solo host) | countdown waits for all |
| L1 | `MultiplayerSkirmishLobby.OnUserDisconnected(MessageCenterMessage)` | Prefix: keep HaveOpponent while guests remain | no false "waiting" |
| B1 | server `GameCommandMessageHandler.HandleMessage` (Block) | Prefix: ban/kick only `Payload` PlayerID | block one, not all |
| M1 | `NetworkSessionManager.RemoveSession` or `NetworkSessionChanged` (Removed) | Postfix/subscriber: re-run all-MatchLoaded, send BeginGame once | no hang when a loader drops |
| V1 | `DataManager.GetMPDefHash()` | Postfix: append mod id+version (fallback: `ToConfiguration` + `Lidgren/LoopbackEndpoint.Connect`) | reject unmodded or mismatched clients |
| (opt) | `MultiplayerSkirmishLobby.JoinLobby` | Postfix `_state.Opponent.PlayerSlot = ActiveSession.PlayerSlot` | cosmetic header |

Already done and N-aware: `AllClientsReported` and `ReceivedStats.NUM_CLIENTS` use `ServerSessions.PlayerCount`. Still N-unaware: they do not re-evaluate on session removal (spec 01 §2). Combat-side follow-ups: `HumanSlots.IsHumanTeam` must include the support GUIDs when slots 3/4 are human, plus `GetMachineID`, team creation, and Briefing/CombatHUD disconnect handling (§5.3c).
