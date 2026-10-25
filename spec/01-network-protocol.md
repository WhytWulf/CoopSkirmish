# 01 - Multiplayer network relay / sync protocol (behavioural spec)

Scope: how BattleTech's stock PvP stack moves combat-relevant `MessageCenterMessage`s between
machines, how the turn barrier (`NetSynchronizeMessageRequest`) works, every place the
network/session/sync layer assumes exactly two players, and what the stack needs from online
services. This is written so the co-op mod (1-4 humans plus AI teams) can be patched without reading
decompiled code.

Legend: **[O]** = observed in decompiled code; **[I]** = inferred (reasoned from observed code, not
checked at runtime). File references are relative to `reference/` (`types/` = per-type decompile via
`tools/decomp.sh`, `decomp/` = partial project decompile).

---

## 0. Topology and building blocks

- **[O]** The host process runs both a server and a normal client. The server is built by
  `BattleTech.Network.Server.ServerManager.CreateOrGetServer` (`types/BattleTech.Network.Server.ServerManager.cs`)
  and has its **own private `MessageCenter`** (`ServerManager._serverMessageCenter`), separate from the
  game's `MessageCenter`. The server has no `CombatGameState` and does not simulate anything. It only
  relays and counts.
- **[O]** Server endpoints, created in `ServerManager.CreateSockets`:
  - `LidgrenServerEndpoint` wrapping `LidgrenEndpoint(acceptingConnections: true, port 16052)`.
    The Lidgren app identifier is `"BattleTech"` (`NetPeerConfiguration("BattleTech")`).
  - `LoopbackServerEndpoint` wrapping a `LoopbackEndpoint`. The host's own client uses this.
  - `PlayByPostServerEndpoint`, but only when `ProfileManager.Instance.IsOnline()`.
- **[O]** The host's own client connects to its own server through `LoopbackConnectionStrategy`, which
  is viable only when `NetworkGameInstance.State == Server`. So **the host is a normal session on its
  own server.** It goes through authentication and takes slot 1. Its messages go through the same
  server handlers as a remote player's.
- **[O]** Client side (`types/BattleTech.Network.Client.NetworkGameInstance.cs`, `Start()`): one
  `ConnectionController` holds an ordered strategy list `[Local Loopback, Direct, Online Direct, Play by Post]`.
  It uses a single `NetworkMessageProcessor`, with handlers registered per `NetworkMessageType`.
- **[O]** Wire framing (`types/BattleTech.Network.NetworkMessageResolver.cs`): 2 bytes
  `NetworkMessageType` (ushort, little-endian), then 1 byte `NetworkMessageModifier` (1 = uncompressed,
  2 = GZip, used when the body is over 4096 bytes), then the body serialized by
  `BattleTech.Serialization.Serializer`. The registered types are Chat, GameCommand, GameContract,
  Join, MessageCenterMessage (`NetMessageCenterMessage`), NetSynchronizeMessageRequest, StatsCompareMessage,
  Response and Leave.
- **[O]** Lidgren sends with `NetDeliveryMethod.ReliableOrdered` on sequence channel 1
  (`LidgrenEndpoint.SendMessage`). Ordering is therefore guaranteed per connection only, not across
  connections.
- **[O]** `NetworkMessage` header fields that go on the wire: `DestinationServerToken`, `ClientToken`,
  `MessageID`, `PlayerID`. `MessageType` is carried in the frame header.
  `NetMessageCenterMessage.Message` is a polymorphic `MessageCenterMessage`. Of the base fields only
  `messageIndex` is network-serialized; `IsNetRouted`, `WasNetRouted` and `hasBeenPublished` are not
  (`decomp/MessageCenterMessage.cs`).
  - **[I]** Any new message type the mod sends over the wire must have a serializer contract
    (`[SerializableContract]` plus `[SerializableMember(SerializationTarget.Networking)]`, with a
    matching `*DataContract` in `BattleTech.DataObjects`), the same way stock messages do. Otherwise the
    polymorphic `Message` field cannot round-trip. Reusing stock invocation types avoids this.

---

## 1. Path of a net-routed MessageCenterMessage

### 1.1 Originating machine

1. **[O]** Game code publishes a message on the game `MessageCenter` with `IsNetRouted == true`. The
   `InvocationMessage` constructors always set `IsNetRouted = true` (`decomp/BattleTech/InvocationMessage.cs`).
   The only other producers that set it are `DebugModifyStatMessage`, `TestGamePayload` and
   `PropagateEckVirusMessage` (in `EncounterLayerData`).
2. **[O]** `MessageCenter.PublishMessage` (`decomp/MessageCenter.cs`) does nothing if `hasBeenPublished`
   is already true. Otherwise it stamps a local `messageIndex`, sets `hasBeenPublished`, and delivers
   the message **synchronously**, first to subscribers of the message's own type and then to
   `AllMessages` subscribers.
3. Two `AllMessages` subscribers matter, and both run during that synchronous publish:
   - **[O]** `BattleTech.Network.Client.MessageCenterMessageHandler.HandleNetRoutedMessages`
     (`types/BattleTech.Network.Client.MessageCenterMessageHandler.cs`). It is subscribed only between
     `OnCombatGameCreated` and `OnCombatGameDestroyed`. If `IsNetRouted` is true and
     `ConnectionController.IsConnected()`, it wraps the **same object reference** in a
     `NetMessageCenterMessage` built by `ConnectionController.CreateMessage`, which stamps
     `ClientToken`, `DestinationServerToken` and `PlayerID = active profile ID`. It then calls
     `ConnectionController.SendMessage`.
   - **[O]** `BattleTech.InvocationHandler.GenericInvoke` (`decomp/BattleTech/InvocationHandler.cs`).
     It acts only on `InvocationMessage`s and **executes the invocation locally right away** (details
     in 1.4).
4. **[O]** `ConnectionController.SendMessage` only enqueues into `_messagePool`. In
   `ConnectionController.Update`, **at most one queued message is sent per Update call**: it peeks,
   fills in missing tokens, calls `strategy.SendMessage` (which serializes at that moment), and dequeues
   on success.
   - **[I]** Serialization happens on a later frame than the publish, after the local `Invoke` has
     already run, so any mutation of the message object during local execution would be what gets sent.
   - **[I]** The one-message-per-frame rate is a throughput limit when an AI turn produces bursts of
     messages.

### 1.2 Server

5. **[O]** `ServerManager.Update` gathers socket messages, groups them by connection and passes them to
   the first (only) `IGameServer`. `BattleTechServerInstance.HandleMessages` then runs
   `NetworkMessageProcessor.ProcessMessage`, which sends `NetworkMessageType.MessageCenterMessage` to
   `BattleTech.Network.Server.MessageCenterMessageHandler`
   (`types/BattleTech.Network.Server.MessageCenterMessageHandler.cs`).
6. **[O]** That handler looks up the sender's session by connection. For **every session whose
   `PlayerID` differs from the sender's**, it builds a fresh `NetMessageCenterMessage` with
   `NetworkSession.CreateMessage` (which sets `PlayerID` = **the recipient's** PlayerID and
   `DestinationServerToken` = server token, leaving `ClientToken` empty), copies the inner `Message`,
   and sends it. The server keeps per-player receive/forward counters for debug dumps only.
   - **[O]** No validation, ordering, sequencing or authority check is done. The server is a dumb
     fan-out that works for any number of sessions.
   - **[O]** **The originator never receives an echo.** It is excluded by PlayerID.
   - **[O]** `PendingSynchronizedMessages` and `NetworkSynchronizationMessageHandler` are **not**
     involved in this path. They handle only `NetSynchronizeMessageRequest` (section 2).

### 1.3 Remote machine

7. **[O]** The client `MessageCenterMessageHandler.HandleMessage` takes the inner message and sets
   `hasBeenPublished = false`, `IsNetRouted = false` and `WasNetRouted = true`. It then publishes the
   message on the game `MessageCenter`.
   - **[O]** Because `IsNetRouted` is now false, `HandleNetRoutedMessages` does not send it again, so
     there are no relay loops.
   - **[O]** `PublishMessage` gives it a new local `messageIndex`.
8. **[O]** `InvocationHandler.GenericInvoke` executes it (1.4).

### 1.4 Where IsNetRouted / WasNetRouted are consumed

- **[O]** `Client.MessageCenterMessageHandler.HandleNetRoutedMessages` reads `IsNetRouted` to decide
  whether to send the message.
- **[O]** `Client.MessageCenterMessageHandler.HandleMessage` writes `IsNetRouted = false` and
  `WasNetRouted = true` on receipt.
- **[O]** `InvocationHandler.GenericInvoke` treats `IsNetRouted || WasNetRouted` as the "network
  invocation" flag. When the flag is false it logs "Bypassing IsNetRouted" but still invokes. When the
  flag is true it:
  - sets `combatGameState.NetworkRandom.seed = invocation.RandomSeed`, so every machine resolves the
    invocation with the same seed;
  - calls `MultiplayerGameVerification.RecordInvocation`;
  - calls `LastInvocationFailed()` if `Invoke` throws while a network game is active.
- **[O]** Other `GenericInvoke` behaviour:
  - **Queueing:** if a network game is active and the stack sequence created by the last invocation
    is still running, the new invocation is queued in `queuedInvocationMessages`. `Update()` drains
    one invocation per frame once `StackManager.IsAnyOrderActive` is false.
  - **De-duplication:** `previousInvocations` is a `HashSet<string>` of `InvocationID`s. Any invocation
    whose ID was already seen is **blocked and logged as an error**.
- **[O]** `NetworkSynchronizationMessageHandler` (client) does not read the flags.

### 1.5 Is the originator's copy executed only after the server echoes it?

**No. [O]** The originator executes its own invocation immediately and synchronously at local publish
time. The server never sends the message back to its sender. Remote peers execute it whenever it
arrives.

- **[I]** There is no global ordering. If two machines originate invocations at the same time, each
  machine runs its own first and the other's second, so they diverge. The stock game avoids this by
  letting only the active team's owner act (the turn barrier, section 2). With more than 2 humans plus
  AI, the mod must guarantee a single originator at any moment, or add server-ordered execution
  (originator waits for an echo).

---

## 2. NetSynchronizeMessageRequest (turn barrier)

**Sole producer [O]:** `TurnDirector.SendTurnActorActivateMessage` (`decomp/BattleTech/TurnDirector.cs`,
around line 778). This is the only `new NetSynchronizeMessageRequest(...)` in the decompiled code. When
a network game is active, the method:

- sets `hasPendingTurnActorActivateMessage`;
- subscribes to `SynchronizedTurnDirectorTurnActorActivateMessage`;
- publishes `NetSynchronizeMessageRequest(new SynchronizedTurnDirectorTurnActorActivateMessage(turnActorIndex))`.

The real activation (`_SendTurnActorActivateMessage`) runs only when the wrapped message is later
published. Without a network game it activates directly.

Client side (`types/BattleTech.Network.Client.NetworkSynchronizationMessageHandler.cs`) **[O]**:

- It is subscribed to `MessageCenterMessageType.NetSynchronizeMessageRequest` only during combat. On
  combat create/destroy it resets its per-type queues.
- When the client is not connected, it publishes `MessageToSynchronize` immediately.
- Otherwise it enqueues `MessageToSynchronize` in a FIFO keyed by its `MessageType`. It then sends a
  `NetSynchronizeMessageRequestNetworkMessage` whose only payload is the
  **`MessageCenterMessageType` (an enum value)**. The wrapped message's contents (for example
  `turnActorIndex`) are **never sent**: each machine computes its own index and the barrier only says
  "go".
- When the server sends a `NetSynchronizeMessageRequestNetworkMessage` back, the client dequeues the
  oldest queued message of that type and publishes it locally. If nothing is queued it logs an error
  and drops the release.

Server side (`types/BattleTech.Network.Server.PendingSynchronizedMessages.cs`,
`types/BattleTech.Network.Server.NetworkSynchronizationMessageHandler.cs`) **[O]**:

- It keeps `Dictionary<MessageCenterMessageType, List<PendingSynchronizedMessage>>`. Each entry is a
  list of reporting `ClientToken`s plus an age.
- On a request, the server adds the sender's token to the **first** pending entry of that type that
  does not already contain it. If no entry qualifies, it creates a new entry.
- When an entry's count reaches the **hard-coded literal `2`** (`AllClientsReported(2)`), the entry is
  removed and `Relay(type)` sends a release to **every** session. `NumSynchronized` is incremented.
- Aging: `Update(dt)` ages every entry. At `STALE_AGE = 180` seconds an entry is flagged stale, logged,
  and counted in `TimesSynchronizationsWentStale`. If any entry went stale,
  `StatsComparer.ServerTriggeredStatsCompare()` runs. **Stale entries are never released or removed.**
- The server looks up the session by `message.ClientToken`. This works because client-built messages
  carry their token.

So: **it waits for exactly 2 distinct clients, not "all players". [O]**

- **[I]** With 3 or 4 sessions: the first two reporters trigger a release to everyone. A third client
  that has not reported yet gets a release with nothing queued (error, dropped). Its later report opens
  a new entry that never reaches 2 on its own, or pairs with the next round's first reporter. The
  barriers drift and turns hang.
- **[I]** With 1 session (a solo host) the barrier never completes.
- **[I]** If a player disconnects mid-barrier it never completes either. Nothing prunes reported
  tokens on disconnect.
- **Patch target:** replace the literal 2 with "number of current Player sessions". Also re-evaluate
  pending entries when a session is removed.

---

## 3. Every 2-player assumption in the network/session/sync layer

Network / server / session (all **[O]**):

1. `NetworkServerAuthentication.HandleApprovalRequest` rejects with "This lobby is full." when
   `GetSessions().Length >= 2`. The host's loopback session counts, so the stock game allows the host
   plus one remote.
2. `BattleTechServerInstance.GetGameInfo` hard-codes `MaxPlayerCount = 2`. This is advertised in LAN
   discovery responses and to matchmaking.
3. `GameBrowser.ReceiveButtonPress("Join")` and `ServerListViewItem.SetData` gate on
   `PlayerCount < MaxPlayerCount` (so they follow item 2).
4. `PendingSynchronizedMessages.AddPendingSynchronizedMessage` calls `AllClientsReported(2)`
   (section 2).
5. `ReceivedStats.NUM_CLIENTS = 2` (`types/BattleTech.Network.Server.ReceivedStats.cs`).
   `AllClientsReported` expects 2 client reports, or 3 when a `SERVER_TOKEN` is set. `StatsComparer`
   never changes this value. With more than 2 clients, desync comparisons complete early or misbehave.
6. `NetworkSessionManager.GetOrCreateSession` assigns `PlayerSlot = _sessions.Count` after adding the
   session. Slots are not reused. After a leave and rejoin, slot numbers can collide or skip (with 2
   players a rejoin gets slot 2 again; with more players, duplicates are possible). When
   `_sessionState` is null, the host flag falls back to `slot == 1`.
7. `BattleTechServerInstance.CheckForGameStart` maps each Player session's lance to a team with
   `PlayerSlot == 1 ? "bf40fd39-ccf9-47c4-94a6-061809681140" : "757173dd-b4e1-4bb5-9bee-d78e623cc867"`.
   **Every slot other than 1 goes to the Player 2 team.**
   - The start condition (`sessions.Length > 1` and all `LobbyReady`, then a 5 s countdown) is
     N-agnostic, but needs at least 2 sessions.
8. `Server.GameContractMessageHandler`, `LanceUpdate` case: it uses the same slot-1-or-else-P2 team
   GUID mapping to validate the lance (`LanceCount(teamDefinition)`).
9. `NetworkGameSession.TeamGUID` (`types/BattleTech.Network.Models.NetworkGameSession.cs`) returns
   slot 0 → empty, slot 1 → P1 GUID, **any other slot → P2 GUID**. This is the client's
   `localTeamGuid` passed to `LaunchContract`, and it becomes `CombatGameState.LocalPlayerTeamGuid`.
   Also `NetworkGameSession.IsHostReady` / `IsGuestReady(index)` assume host-or-guest roles.
10. `InvocationHandler.GetMachineID`: P1 team GUID → `"P1TDG"`, P2 team GUID → `"P2TDG"`, anything
    else → `"INVALID"` (logged as an error). See section 4.
11. `NetworkGameInstance.CreateSession`: heraldry goes to `heraldryDef_mpPlayer1` if host, else
    `heraldryDef_mpPlayer2`.
12. `HeraldryDef.HeraldryDefIdForPlayerSlot`: slot 1 → mpPlayer1, else → mpPlayer2. This is used by
    the client `JoinMessageHandler`.
13. UI: `MultiplayerLobbyState` holds exactly `Host` and `Opponent`. `MultiplayerSkirmishLobby.JoinLobby`
    hard-codes `PlayerSlot = 2` for the joiner. `OnPlayerJoined` assigns host-or-opponent.
    `SkirmishLobbyState.WaitingForOpponent` / `HaveOpponent` are the only states.
14. `NetworkServerAuthentication` refuses a second session with the same `PlayerID` ("A user with the
    same user ID has already joined this lobby."). This is not a count limit, but it blocks testing two
    instances on one profile.
15. `GameCommandMessageHandler` (server), `Block` case: bans and kicks **all** other sessions. This is
    2-player semantics ("block my opponent").
16. `DisconnectMessageHandler` (client): a `LeaveGameNetworkMessage` for any remote player is shown as
    "has left the game". **[I]** The stock flow then ends the match. That is combat-side, not checked
    here.

Combat-side, adjacent and relevant to sync **[O]**; details belong to other specs:

- `HostilityMatrix` keys only the two player GUIDs.
- `EncounterLayerData` builds exactly "Player 1" and "Player 2" teams, with `TeamController.Player1`
  and `TeamController.Player2`. It also references both GUIDs at `OnEncounterBegin` and in
  spawn-point mapping.
- `DebugBridge` labels "Player One" / "Player Two".
- `AITeam(..., substitutingforHuman, isMultiplayer)` sets
  `ThinksOnThisMachine = !isMultiplayer || LocalPlayerControlsTeam`. However, the plain `AITeam`
  constructor and `InitFromSave` force `ThinksOnThisMachine = true`.

N-agnostic (fine for N players) **[O]**:

- server `MessageCenterMessageHandler` fan-out;
- `JoinGameMessageHandler`, which cross-introduces all sessions;
- `GameCommandMessageHandler`'s `LobbyReady`/`LobbyNotReady` broadcast, and its `MatchLoaded` "all
  sessions MatchLoaded → BeginGame" check;
- `BattleTechServerInstance.Shutdown`;
- `DisconnectMessageHandler` (server).

---

## 4. Server-side injection and InvocationID collisions

### 4.1 Can the server inject a message?

- **[O]** Mechanically yes. Any code holding the server's `INetworkSessionManager` can call
  `NetworkSession.CreateMessage<NetMessageCenterMessage>()`, set `Message`, and call `SendMessage`. The
  receiving client does not check the sender. It publishes the message with `WasNetRouted = true`.
- **[O]** Stamping of such a server-built message:
  - `PlayerID` = the **recipient's** PlayerID;
  - `DestinationServerToken` = server token;
  - `ClientToken` empty;
  - `MessageID` default.

  The inner `InvocationMessage` is stamped when constructed: its `InvocationID` is
  `"{machineID}.{counter}"`, where `machineID` and the counter are **process-wide statics** in
  `InvocationMessage`, set by `InvocationHandler`'s constructor via `InvocationMessage.Intialize`.
  The `RandomSeed` constructor argument is supplied by the caller.
- **[I]** The server runs in the host process, so an invocation constructed for injection would take
  the host's prefix and share the host's counter. IDs would not collide with the host's own, but the
  host would only execute it if the server also sends it to the host's loopback session. The stock
  fan-out excludes the sender, so this is not automatic.
- **[I]** Simpler and recommended: **make the host the AI authority and publish AI invocations through
  the normal client path** (`IsNetRouted = true` on the host's game `MessageCenter`). The host executes
  locally, the server fans out to everyone else, and the IDs are `P1TDG.n` with no new machinery.
  Non-host machines must not think for AI teams (`AITeam.ThinksOnThisMachine = false` on non-hosts).
  Today a plain `AITeam` thinks on every machine. With a network game active, each machine's AI
  invocations would be net-routed and executed everywhere, which duplicates AI actions.

### 4.2 Would InvocationID prefixes collide with more than 2 players?

- **[O]** The prefix depends only on `CombatGameState.LocalPlayerTeamGuid`, and only two GUIDs are
  recognised. Every other team GUID gets `"INVALID"`.
- **[I]** Any third or fourth human whose local team is a new GUID would emit `INVALID.0`,
  `INVALID.1`, and so on. Two such players collide, and `previousInvocations` would **silently block**
  the second player's invocation on every machine that had already seen that ID, which desyncs the game.
- **[I]** Under the stock slot mapping (item 9 in section 3), players 3 and 4 would instead get the P2
  GUID, and so the same `P2TDG` prefix as player 2. Their counters collide too.
- **[I]** Fix: patch `GetMachineID` (or postfix `InvocationMessage.Intialize`) to return a per-machine
  unique prefix, such as `"P{PlayerSlot}TDG"` with unique slots, or a short hash of the ClientToken.
  Keep it stable for the whole combat. The counter resets per combat, which is fine because
  `previousInvocations` is per `InvocationHandler`, which is per combat.

---

## 5. Online services vs. offline Direct/LAN

Hosting **[O]**:

- `MultiplayerSkirmishLobby` "Create Game" with `ProfileManager.IsOnline()` true:
  1. calls `BattleTechAPI.SiftAPI.Sift(lobbyName)` (HBS content filter);
  2. calls `StartServer(localOnly: false)`;
  3. the server's `Initialize` calls `GameLobbyManager.RegisterLobby`, which calls
     `BattleTechAPI.Matchmaking.CreateLobby`.

  `ServerInitialized` (and so the host's auto-connect) fires only after the service answers with
  `ComStarLobbyChangedMessage(Created)`. `GameLobbyManager` sends `LobbyKeepalive` every 30 s, and a
  registration with no reply is dropped after 30 s. The lobby UI waits 10 s ("Initializing ComStar
  Simulation...").
- With the profile offline: it calls `StartServer(localOnly: true)` with no Sift. `Initialize` sets
  `Initialized` and publishes `ServerInitializedMessage` immediately, with no matchmaking, so the
  host's loopback auto-connect proceeds.
  - `GameContractMessageHandler` skips `Matchmaking.UpdateLobby` when `LocalOnly`.
  - However, `BattleTechServerInstance.OnNetworkSessionChanged` calls
    `BattleTechAPI.Matchmaking.UpdateLobby` on every session add/remove **regardless of LocalOnly**.
    **[I]** That call is probably a failing or no-op HTTP request offline. Harmless, but it may log
    errors. Worth suppressing in the mod.
- `GameServerConfigurationFactory` sets:
  - `Port = 16052`;
  - `LobbyId = BTLobbyID.CreateLocal(serverToken, profileID)`, where `serverToken` is a new GUID;
  - `CRC = DataManager.GetMPDefHash()`;
  - `BanList` from the profile;
  - `CompatibleVersions` from the static `CompatibleVersionList` (filled from services via
    `GetCompatibleMultiplayerVersions`), always including the own `ProductVersion`.

Authentication (`NetworkServerAuthentication`) is purely local, with no service calls **[O]**. In order,
it checks:

1. session count below 2;
2. `handshake.ServerToken == server LobbyId.ServerToken`;
3. PlayerID not already joined;
4. password hash matches, if supplied;
5. **`CRC` is non-empty and equals the host's** (`GetMPDefHash`, a hash over Ability, Ammunition,
   AmmunitionBox, Building, Chassis, CombatGameConstants, ComputeShader, DesignMask, HardpointData,
   HeatSink, JumpJet, Mech, MovementCapabilities, PathingCapabilities, Pilot, TurretChassis, Turret,
   Upgrade, Vehicle, VehicleChassis and Weapon defs). All peers therefore need identical gameplay mod
   data;
6. not banned;
7. `handshake.Version` is in `CompatibleVersions`.

On success the response carries `ClientToken`, `IsHost` and `PlayerSlot`. The client stores
`PlayerSlot` and `IsHost` into `NetworkGameInstance.ActiveSession` in
`AbstractSocketConnectionStrategy.OnRemoteHail`.

Connecting **[O]**:

- `ConnectionController.Connect` picks the first viable strategy. On `ConnectionFailed` it falls
  through to the next viable one.
  **[I]** It indexes `[0]` with no guard, so if no strategy is viable it throws.
  `GameBrowser.ConnectToServer` catches this.
- `DirectConnectionStrategy` is viable if `NetworkGameInfo.LocalAddresses` is non-empty and `Port` is
  non-zero. It connects to `LocalAddresses[0]:Port` over Lidgren.
- `OnlineDirectConnectionStrategy` uses `RemoteAddress`, which the matchmaking service supplies. It is
  only viable when `!IsOnline`.
- `PlayByPostConnectionStrategy` needs an online game and an online profile.
- Lidgren connect sequence: first an unconnected `Ping` byte (`LidgrenUnconnectedData`), with a 1 s
  handshake timer. On `Pong` it calls `NetPeer.Connect` with the serialized `ConnectionHandshake` as the
  hail. Server approval returns the serialized `ConnectionHandshakeResponse` as the approve hail. Then
  `NetworkEventType.ClientConnected` fires on the server and `Connected` fires on the client.
- No HBS/Paradox auth token is involved in the Direct/LAN path. `ConnectionHandshake` carries only:
  - PlayerID, PlayerHandle (callsign)
  - PasswordHash, ServerToken
  - Version, CRC
  - HeraldryJson, MPUnlockJson

Discovery and UI (the real obstacle offline):

- **[O]** LAN discovery: `LidgrenEndpoint.DiscoverGames` calls `DiscoverLocalPeers(16052)`. The server
  answers any `DiscoveryRequest` with JSON `NetworkGameInfo` from `GetGameInfo()`, which includes
  `LocalAddresses`, `Port` and `LobbyId` (and therefore the ServerToken). The client turns the answer
  into a `ServerDiscoveredMessage` (`EnhancedNetworkGameInfo`, `Channels = {64}`).
- **[O]** `GameBrowser` (the multiplayer entry screen, `types/BattleTech.UI.GameBrowser.cs`) handles
  servers as follows:
  - Local profile: `RefreshServers` uses LAN discovery.
  - Online profile: it uses `Matchmaking.GetGames`.
  - In `Init`, when its static channel cache is empty, it first calls `Matchmaking.GetLobbyChannels`
    and gives it 5 s. On timeout it bounces back to the main menu ("A cosmic ray has disrupted ComStar
    relays.").
  - It subscribes to `ServerDiscovered` only in the branch where the channel cache is already
    populated. **[I]** So on a fully offline machine the stock browser never reaches the LAN list.
- **[O]** `MainMenu.TryLaunchMultiplayer` requires a logged-in profile with a callsign that is online
  or `ProfileType.Local`.
- **[O]** No manual-IP entry UI was found.
- **[I]** The mod needs its own join path, since nothing else needs services:
  1. Build or fetch a `NetworkGameInfo` with `LocalAddresses = [hostIP]`, `Port = 16052`,
     `IsOnline = false`, and `LobbyId.ServerToken = host token`. The token is mandatory and can be
     fetched by unicast discovery: Lidgren `DiscoverKnownPeer(ip, 16052)` gets the host's
     `GetGameInfo` reply.
  2. Call `NetworkGameInstance.Connect(info, passwordHash)`, then open
     `MultiplayerSkirmishLobby.JoinLobby`, as `GameBrowser.OnNetworkEvent` does on `Connected`.
  3. Patch `GameBrowser.Init` so it does not require `GetLobbyChannels` (or skip `GameBrowser`
     entirely).
- **[I]** Over the internet, the host must forward UDP 16052. There is no NAT punch-through in the
  Direct path.

Disconnect/reconnect **[O]**:

- Client `SuddenDisconnect` triggers an automatic reconnect with the same strategy.
- The server removes the session on `ClientDisconnected` and sends `LeaveGameNetworkMessage` to the
  others.
- **[I]** A reconnect creates a new session, with a new ClientToken and slot `= count`. It does not
  restore a pending sync barrier or `previousInvocations` context. Reconnect is not resumable.
