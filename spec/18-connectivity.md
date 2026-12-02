# 18 – Multiplayer connectivity without HBS services (design decisions)

Status: decisions settled with the user (grilling, 2026-11-09). Steps 1-5 built in 0.11.3-0.15.0; not yet tested between two machines.
Background: spec/01 §5 (Direct/LAN path), spec/02 (lobby).

## Problem
HBS's online services are partly shut down:
- **Lobby listing:** the game browser lists lobbies through HBS matchmaking.
- **Chat:** ComStar chat is deprecated, and BtMpFix works around it.
- **Joins:** they often time out ("Server failed to respond in time").

The game's own Direct path (Lidgren UDP 16052, no HBS token) works, but has no UI for entering an address.

## Decisions
1. **Platform-neutral core plus Steam extras.**
   - The core works on Steam, GOG and Epic.
   - The Steam features are part of the same mod and switch on automatically when the game is running on Steam. The Steam build ships `CSteamworks.dll`/`steam_api64.dll`; the others don't.
   - Steam code is reached only through reflection or a separate assembly loaded on detection, so a non-Steam game never loads it.
2. **Reaching the host.**
   - The mod asks the router to open the port automatically (UPnP, through Lidgren's own support).
   - If that fails, the player gets a clear message to forward UDP 16052 manually, or to let the other player host.
   - **Reachability:** a PC cannot reliably test its own public port, because many routers don't loop back to their own public address. So the check is the join attempt itself, plus a **Test** button in a guest's join window: it asks the host's address for its lobby without joining, and reports "reachable" or "no answer".
3. **Finding the lobby.**
   - The host's lobby shows its public address (`ip:port`) with a Copy button, and also a short **join code** that encodes the same address. No server is involved.
   - The multiplayer screen has a "Join by address or code" box that accepts either.
   - **Join code:** 48 bits (IPv4 and port) as 10 Crockford base-32 characters, plus one Luhn mod-32 check character, shown as `XXXX-XXXX-XXX`. Every single-character typo is rejected (PatchCheck).
   - **Join flow:** Lidgren `DiscoverKnownPeer(ip:port)` returns the host's game info, including the server token. The mod replaces its `LocalAddresses` with the typed address and hands it to `GameBrowser.JoinGame`, so the stock password prompt, curtain and errors apply.
   - **Placement:** the browser button is the main route, and main-menu entries are the fallback for when the browser won't load (step 3).
   - **Player name:** the Steam name on Steam; otherwise the local profile callsign (step 3).
4. **Public IP.**
   - It comes from the router (UPnP) first.
   - Failing that, one request to a public what-is-my-IP service (allowed by the user; documented in the README).
5. **Optional lobby password,** off by default, set with the stock lobby password field. The handshake already carries a password hash.
   - The stock check is skipped when the guest sends no hash [O `NetworkServerAuthentication`], so a password protected nothing. With a password set, every guest must now match it. The host's own connection is exempt, matched by `SessionState.HostPlayerID`.
6. **Steam extras (Steam builds only).**
   - Steamworks.NET is in `Assembly-CSharp-firstpass.dll` and the game starts it itself (`BattleTech.SteamManager`). Rich presence, `InviteUserToGame`, `ActivateGameOverlayInviteDialog`, `GameRichPresenceJoinRequested_t` and `GetPersonaName` are all present [O].
   - **While hosting:** rich presence `connect` is set to the join address. Friends then see "Join Game", and the host gets "Invite to Game".
   - **Join request while the game runs** (`GameRichPresenceJoinRequested_t`): the same direct join as the code box.
   - **Steam launching the game with the connect string:** the mod goes into multiplayer and joins automatically. This needs step 3; until then it pre-fills the join box.
   - **Privacy:** advertising the address shows it to the host's Steam friends. It happens only while the Co-op window's **"Let Steam friends join"** box is ticked (on by default). A hidden-address Steam lobby was rejected as too many moving parts.
   - Steam only carries the invite; game traffic still goes direct. Steam relay is a possible later phase.
7. **Offline identity; BtMpFix becomes optional.**
   - **Identity:** multiplayer always runs on an in-memory `ProfileType.Local` profile, the same shape as the game's own LAN test path (`ProfileManager.LoadSaveData`, `DebugBridge.LANDisplayName`) [O]. With it:
     - the main-menu gate (`TryLaunchMultiplayer`) passes;
     - the browser uses LAN discovery;
     - `GetGames` and `GetLobbyChannels` return early.
   - **Player ID and callsign:**
     - On Steam: `steam_<SteamID>`, with the Steam name as callsign.
     - Otherwise: an ID generated once into `identity.json`, with the callsign from that file, then the real profile, then a default.
   - The player's multiplayer heraldry and backer unlock are copied across.
   - **Your real profile:** it is swapped back in `MainMenu.Init`. `ProfileManager.Save` never writes `profiles.dat` while the co-op identity is active.
   - **Block list:** it starts fresh and is kept in `identity.json` (the user's choice).
   - **Hosting:** the lobby always called `StartServer(localOnly: false)`. That registered with HBS matchmaking and waited up to 10 s ("Initializing ComStar Simulation..."). With the identity it now hosts local-only, so the server initialises at once.
   - **HBS calls skipped:** `CreateLobby`, `UpdateLobby`, `LobbyKeepalive`, `SetLobbyType` and `GetGames`.
   - **BtMpFix:** if installed, it is logged as no longer needed.
8. **Lobby chat** is kept. `LobbyChatModule` publishes a `ChatMessage` on the game's message system, so it goes over the game connection, not an HBS service [O; to confirm in play]. Low priority and kept minimal: the users talk over Steam voice chat, and most others probably use Discord.

9. **Mid-mission drops.**
   - The turn-sync hang is fixed first: the remaining players never freeze.
   - **Blips:** the connection timeout is 60 s. Once a player's messages stop for a few seconds, everyone sees "Waiting for X… Ns". If the connection recovers inside 60 s, play continues in the same session with nothing rebuilt.
   - **Past 60 s or a real disconnect:** the AI takes over the dropped player's units and the match continues.
   - **Company credit:** the dropped player still gets credit for the mission (pay, XP, salvage share), because their mechs fought.
   - **Later phase:** full rejoin after a real disconnect, which needs the mission state rebuilt.
   - **Host drop:** ends the match for everyone, with progress saved. No host migration.
10. **Connection log.**
    - `CoopNetwork.log` is kept on every machine and appended to, never cleared at start.
    - Each session starts with a header: date, mod version, role, players.
    - It records connect, join, leave, drop, recovery, timeout, AI takeover, match end and the reason, the UPnP and port-reachability results, and handshake refusals with the reason.
    - At 5 MB it is renamed to `CoopNetwork.old.log`.

## Step 4 implementation (0.13.1)
- **Timeout:** every Lidgren socket gets `ConnectionTimeout = 60`.
- **Banner:** `ConnectionWatch` reads each connection's `m_timeoutDeadline`, so silence = 60 − (deadline − now). From 4 s of silence it shows "Waiting for X to reconnect… Ns". The host watches each guest; a guest watches the host. Blips and recoveries are logged.
- **Guest leaves mid-match:** in co-op, `CombatHUDMultiplayer.OnUserDisconnected` no longer shows the stock popup whose only button ends the match. Losing the host still ends it.
- **Stage 1 takeover:** the dropped player's team is recorded (`CoopSlots.TeamForSlot`). On the host, whenever that team is the active turn actor, each unit is ended with `ReserveActorInvocation(unit, DONE, round)`, the game's own replicated "done" command, so the units hold position.
- **Stage 2 takeover (0.14.0):**
  - **Standby team:** the contract's EmployersAlly AI team, or Employer if that is missing. Both are in the co-op human bloc, so they are friendly to every player, and they think only on the host.
  - **When:** the host sends one `CoopNet:Takeover` command (a `MechMortarInvocation`, like air support) once the stack is idle and the dropped team is not the active turn actor.
  - **On every machine:** a new lance `coop-takeover-<team>` (alerted) is added to the allied team. Each living unit then goes through `RemoveUnit`, `RemoveFromLance`, `AddUnit`, `AddUnitGUID` and `AddToLance`. On the thinking machine it also gets `MakeBehaviorTree(CoreAITree)`.
  - **Fallback:** without an allied AI team, the units keep holding position.
- **Credit (0.14.0):**
  - **When:** this machine's co-op match ended on a lost connection, either because it dropped or because the host was lost.
  - **What:** `CompanyResults.ApplyConnectionLost` gives half the victory pay, good-faith XP, and mech damage, pilot injuries and kills as they stood. No salvage.

## Step 5 implementation (0.15.0)
- **Steam calls:** every one goes through `SteamBridge`, in non-inlined methods wrapped in try, and only when `SteamManager.Initialized` is true.
- **Rich presence:** `connect = "+coopjoin <join code>"` while hosting, with the address known and "Let Steam friends join" ticked. It is cleared when hosting stops (`HostAddress.End`) or the box is unticked.
- **Join requests:** from `GameRichPresenceJoinRequested_t`, or from `+coopjoin <code>` on the command line when Steam launches the game. Either becomes a pending join:
  - **Lobby browser open:** opens the join window filled in and runs `DirectJoin`.
  - **Main menu:** presses "Skirmish_Multiplayer" (so the offline identity signs in), then the browser step.
  - **Already in a lobby or match:** ignored and logged.
- **Invites:** the host's "Invite Steam friends..." lists online friends (`k_EFriendFlagImmediate`, not offline) and sends `InviteUserToGame(friend, connect)`.
- **Driver:** `CoopRunner`, a `DontDestroyOnLoad` object created at the first main menu, runs this every frame.

## Steam relay review (2026-11-22, 0.29.0)
The first two-machine tests of the Steam relay (0.28.x) failed: the host's relay got the guest's 5-byte lobby request and sent back a 699-byte answer, then the guest went silent. A fresh review of the shipped binaries (REA on Assembly-CSharp-firstpass, steam_api64.dll, Lidgren.Network 2012.1.7, BtMpFix; ILSpy for bodies) found the guest side broken before the relay, not the relay itself.

- **Transport [O]:** `steam_api64.dll` exports only the legacy `SteamAPI_ISteamNetworking_*` P2P API, with no SteamNetworkingSockets or SteamNetworkingMessages exports. The managed Steamworks.NET wrapper includes `GetISteamRemotePlay` (SDK 1.46), but the newer networking API could only be reached through raw interface pointers. Legacy P2P is kept. Neither the game nor BtMpFix reads P2P packets; the relay uses channel 7.
- **Why the old lobby worked [O]:** `DebugSettings` ships `loopbackStrategy = true, directStrategy = false, onlineDirectStrategy = false, pbbStrategy = true`. Before 0.12, joins went through Play by Post, which relays every packet through HBS's servers. Local-only hosting (decision 7) took HBS out of the path.
- **Bug 1: nobody read the lobby answer [O].** Only `DirectConnectionStrategy` and `OnlineDirectConnectionStrategy` hold the Lidgren `ClientSocket` (`NetworkGameInstance.Start`). `ConnectionController.Update` reads sockets only through strategies that are switched on, and turns a `DiscoveryResponse` into `ServerDiscovered` there. The mod switched Direct on in a `NetworkGameInstance.Start` postfix, but Start runs before the mod loads (its log line never appeared), so Direct came on only at the first `Connect`. A guest that had not connected since launch never handled the answer, and the join reported "no answer".
- **Bug 2: game data split between strategies [O].** Each switched-on strategy's `Update` takes one message off its socket into its own queue, but game data is processed only from `_activeStrategy`. With Direct and Online Direct both on (the mod switched on both), messages Online Direct took were never handled. PatchCheck reproduced it: the guest's game got only 30 of 60 messages.
- **Bug 3: dead client socket after a connection [O].** `AbstractSocketConnectionStrategy.Disconnect` calls `ClientSocket.Shutdown()` (peer set to null); only `InitiateConnection` restarts it, while asking for a lobby needs it running.
- **Bug 4: 1 s handshake [O].** `LidgrenEndpoint.Ping` starts a 1000 ms timer for Ping, Pong, Connect and approval together, which is too short through a relay. It is now 10 s.
- **Bug 5: the guest kept Lidgren's default timeout [O].** The 60 s timeout and blip watching (`ConnectionWatch.Configure`, from a `LidgrenEndpoint` constructor postfix) never reached the guest's client socket, because it is made before the mod loads. `NetPeerConfiguration.ConnectionTimeout` has no lock and is read live, so `ClientNetwork.Prepare` now applies it to the running socket.
- **Single-shot packets [O]:** the lobby request (`DiscoverKnownPeer`) and the connect `Ping` are each sent once and never acknowledged. A lost packet failed the join.

Fixes (`ClientNetwork`, `RelayCore`):
- Direct on and Online Direct off, from the first frame the game's network exists and again before every connect or lobby request. The client socket is restarted if it was shut down.
- The lobby request is resent every 2 s, and the Ping every 1 s until the Pong arrives.
- The game's own `Network.*` logging is copied into CoopSkirmish.log as `[game Network.Client] ...`.
- `RelayCore` is the relay logic behind an `IRelayTransport` (Steam in the game). PatchCheck's `RelayChecks` runs the game's real Lidgren server and client endpoints and `ConnectionController` through two RelayCores over a fake link. At 60, 150 and 300 ms each way, with 3% loss on unreliable sends and the first Ping dropped, it covers discovery to `ServerDiscovered`, the handshake with both hails (connected in 1.6-2.9 s) and 100 messages each way, including 30 KB ones, all intact and in order. Bugs 1 and 2 are reproduced as well.
- **Harmony 1 under .NET Framework:** executing a Harmony-1-patched method in PatchCheck crashed the CLR (access violation), and patching `MessageCenter.Init` corrupted its constructor. The relay checks therefore run in a second, unpatched PatchCheck process, which calls the mod's patch code by hand where the game would. The game itself runs Mono, where the patches work.
- **Not covered offline:** Steam's own session set-up and delivery between two machines. The 2026-11-22 logs show the host side working (session accepted, the guest's packets received, answers sent). The guest's first received packet is now logged ("first answer from Steam user …").

## Build order
1. Connection log, and the sync-point fix for leavers.
2. Direct join: an address or code box, the host's address panel, UPnP, public-IP lookup, a reachability check and a password.
3. Getting past HBS services without BtMpFix (login check, browser, matchmaking calls, chat).
4. Drop handling: the waiting banner, the 60 s timeout, AI takeover and credit.
5. Steam extras: rich presence join, invites and auto-join at launch. Steam relay perhaps later.
