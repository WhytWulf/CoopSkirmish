# 03 – AI teams in multiplayer: behaviour spec

Status: analysis spec (clean-room). This describes behaviour in prose. Type and member names are given so the implementation half can find hook points. No decompiled bodies are reproduced.

Evidence tags:
- **[O]** observed directly in decompiled code (`reference/types/`, `reference/decomp/`).
- **[I]** inferred from the code. Not verified at runtime.

Sources read: `AITeam`, `BattleTech.Team`, `BattleTech.TurnDirector`, `BattleTech.CombatGameState`, `BattleTech.EncounterLayerData`, `StackManager`, `TeamActivationSequence`, `InterruptPhaseSequence`, `InvocationHandler`, `InvocationMessage`, `ReserveActorInvocation`, `AbstractActorMovementInvocation`, `MechDFAInvocation`, `MultiplayerGameVerification` and its `*StatsReporter`s, `NetworkRandom`, `BattleTech.Network.Client/Server.MessageCenterMessageHandler`, `...NetworkSynchronizationMessageHandler`, `PendingSynchronizedMessages`, `NetworkGameSession`, `CombatHUDPhaseTrack`, `CombatHUDPhaseTimeClock`, `CombatSelectionHandler`, `VisibilityCache`, `UnitSpawnPointGameLogic`, `LanceSpawnerGameLogic`, `AttackEvaluator`, `RandomPercentageLessThanBVNode`, `InfluenceMapEvaluator`, `BlockUntilPathfindingReadyNode`, `AIManager`.

---

## 0. Background: how MP replication works (needed for everything below)

- **Invocation fan-out [O].** `MessageCenter.PublishMessage` delivers a message synchronously to every subscriber. Two subscribers on `AllMessages` matter here:
  1. `InvocationHandler.GenericInvoke` runs any `InvocationMessage` on the local machine straight away.
  2. `Network.Client.MessageCenterMessageHandler.HandleNetRoutedMessages` sends any message with `IsNetRouted == true` to the server. `Network.Server.MessageCenterMessageHandler` relays it to every *other* session. The receiving client re-publishes it with `IsNetRouted = false` and `WasNetRouted = true`, and its own `InvocationHandler` then runs it.
  So the originating machine applies an invocation at once, and peers apply it when it arrives. Nothing extra is needed for an invocation to replicate. **Publishing it locally is enough.**
- **Invocation identity [O].** The `InvocationMessage` constructor sets `IsNetRouted = true`. It stamps `InvocationID = "<machineID>.<static counter>"`, where `machineID` comes from `InvocationHandler.GetMachineID()`: `P1TDG` or `P2TDG`, chosen from `CombatGameState.LocalPlayerTeamGuid`. Every concrete invocation takes its `RandomSeed` from `UnityEngine.Random.Range(0, 99999)` on the machine that creates it. The seed travels with the message.
- **Applying an invocation [O].** `GenericInvoke` drops any ID that is already in `previousInvocations`. For net-routed messages it sets `CombatGameState.NetworkRandom.seed = RandomSeed` and records the invocation (ID, type and seed) in `MultiplayerGameVerification`, then calls `Invoke`. In a network game, if an order sequence from the last invocation is still running, the new invocation is queued in `queuedInvocationMessages` and drained by `InvocationHandler.Update` once `StackManager.IsAnyOrderActive` goes false.
- **Sync barrier [O].** `NetSynchronizeMessageRequest` wraps a message. The client queues the wrapped message locally and tells the server. `PendingSynchronizedMessages` waits until **2** clients (hard-coded) have reported that message type, then relays a release. Each client then publishes **its own** queued copy, so the payload is not shared, only the timing. The request goes stale after 180 s, which is only logged.
- **Who is host [O].** `NetworkGameSession.IsHost` is separate from the team slot. The local team GUID comes from `PlayerSlot`: slot 1 is P1 and any other slot is P2. The host's lobby heraldry is "Player1" ([I]: the host is normally P1, but authority should key on `IsHost`, not on the GUID).
- **Verification [O].** `MultiplayerGameVerification` is active only in network games. Its reporters are mechs (position, rotation, heat, stability, `HasActivatedThisRound`, `IsInterruptActor`, team GUID, and so on), TurnDirector (round, phase, `ActiveTurnActorIndex`, interleave flags, `hasPendingTurnActorActivateMessage`), `NetworkRandom` history, combat constants, net-routed invocations (index, ID, type, seed, failure), and the attack director. **Nothing AI-internal is hashed** [O]: behaviour variables, designated targets, roles and reserve flags are not reported.

---

## 1. Lifecycle of an AI turn

### 1.1 Construction and the existing "thinks here" flag
- `AITeam` has two constructors [O]:
  - The 5-argument constructor `(name, color, GUID, shareVision, combat)` sets `ThinksOnThisMachine = true` and `PlayerControlsTeam = false`. It registers with `Combat.AIManager.AddAITeam` and subscribes to `OnReadyToMove`, `OnActorDestroyed` and `OnActorAttacked`.
  - The 7-argument constructor adds `(substitutingforHuman, isMultiplayer)` and sets `ThinksOnThisMachine = !isMultiplayer || LocalPlayerControlsTeam`. HBS used this for a debug feature where an AI stands in for a human (`DebugBridge.PlayerOneIsAIControlled` / `PlayerTwoIsAIControlled` in `EncounterLayerData.CreatePlayerOneTeam` / `CreatePlayerTwoTeam`). **This is the built-in precedent for "AI thinks on one machine only"** [O].
  - `InitFromSave` forces `ThinksOnThisMachine = true` [O].
- `ThinksOnThisMachine` is a public get with a **private set** [O]. Harmony has to set it through reflection or the backing field, or by postfixing a constructor.
- `Team..ctor` sets `LocalPlayerControlsTeam = (GUID == combat.LocalPlayerTeamGuid)` [O]. For any AI GUID this is false on every machine.
- Teams built by `EncounterLayerData.BuildItemRegistry` [O]: World (`Team`, Computer), Player 1, "Player 1 Support" (`AITeam`, 5-arg), Player 2, "Player 2 Support" (`AITeam`, 5-arg), and one team per `NewTeamDefinitionList` entry (`AITeam` 5-arg when `!playerControlsTeam`). Each is added through `TurnDirector.AddTurnActor` and `ItemRegistry.AddItem`.
- What `ThinksOnThisMachine` also gates at spawn time [O]:
  - `UnitSpawnPointGameLogic`: only on the thinking machine does a spawned unit get its real `BehaviorTree` (from `BehaviorTreeFactory.MakeBehaviorTree`) and its `aiOrderList`.
  - `LanceSpawnerGameLogic.OnEnterActive`: lance AI orders are issued only on the thinking machine.
  - `VisibilityCache.checkForAlert`: `AbstractActor.AlertLance` runs, and `LanceDetectedMessage` is sent, only for thinking teams.
  - Every actor gets a `DoNothingTree` by default in its `AbstractActor` init [O], so a non-thinking AI unit still has a non-null `BehaviorTree`.
  - **The flag must therefore be correct before units spawn.** Setting it in the constructor is the right time.

### 1.2 Activation by TurnDirector [O]
1. `TurnDirector.IncrementActiveTurnActor` picks the next turn actor with `GetNumUnusedUnitsForCurrentPhase() > 0`. It may first flip interleaved mode and end the round.
2. `SendTurnActorActivateMessage(index)`: in single player it calls `_SendTurnActorActivateMessage` directly. In MP it sets `hasPendingTurnActorActivateMessage` and publishes `NetSynchronizeMessageRequest(SynchronizedTurnDirectorTurnActorActivateMessage(index))`. When the barrier releases, `HandleSynchronizedTurnDirectorTurnActorActivateMessage` calls `_SendTurnActorActivateMessage`.
3. `_SendTurnActorActivateMessage` publishes `TurnActorActivateMessage(round, phase, guid)`. It pushes an `AutoCompleteSequence` whose callback is `TurnDirector.OnTurnActorActivateComplete`, then pushes every sequence returned by `turnActor.TurnActorProcessActivation()`.
4. `AITeam.TurnActorProcessActivation` calls `Team.TurnActorProcessActivation`, which creates `ActivationSequence = new TeamActivationSequence(this)` (complete only when `ForceComplete` is set) and sets `IsActive = true`. It then appends **the `AITeam` itself**, because `AITeam` implements `IStackSequence`. The order on the stack, top first, is: AITeam, TeamActivationSequence, AutoCompleteSequence.
5. Still inside `AITeam.TurnActorProcessActivation`:
   - Once per round, `processRoundStart` runs (inspiration window and `ChooseDesignatedTarget`). It runs on **every** machine, not only the thinking one.
   - `planningStartTime` is set from `BattleTechGame.Time`.
   - **Only if `ThinksOnThisMachine`**: `currentUnit = selectCurrentUnit()` and `UpdateAloneStatus`.
   - If `currentUnit == null`, `isComplete = true` and it returns. **On a non-thinking machine the AITeam sequence completes at once**, and the turn is then held only by `TeamActivationSequence`. In effect the team behaves like a remote human team.
   - Otherwise, in interleaved mode, the reserve decision runs (see §2), then `AIRoleAssignment.AssignRoleToUnit`.

### 1.3 The think loop [O]
- `StackManager.Update` calls `OnUpdate()` only on the top sequence (`SequenceStack[0]`). `AITeam.OnUpdate` calls `think()`. `AIManager.Update` is empty. The stack drives the AI, nothing else does.
- `think()` does the following:
  - It returns at once if `!ThinksOnThisMachine`.
  - It runs `CheckWaitingForNotificationCompletionTimeout`, a 5 s timeout on `WaitingForNotificationCompletion`.
  - If `currentUnit.HasActivatedThisRound`, it sets `isComplete = true`. **This is the normal way a unit's AI turn ends.**
  - If `pendingInvocations` is not empty and it is not waiting, it publishes them all.
  - Otherwise it calls `getInvocationForCurrentUnit()`:
    - It refreshes `BehaviorTree.enemyUnits`.
    - If `BattleTechGame.Time - planningStartTime > Float_MaxThinkSeconds`, it returns a brace (`ReserveActorInvocation DONE`).
    - If the team is reserving this phase, it returns a team-level `ReserveActorInvocation DEFER`.
    - Otherwise it runs `BehaviorTree.Update()`. `Success` gives an `OrderInfo`, and `makeInvocationFromOrders` turns it into an invocation. `Running` returns null, so the tree keeps working on later frames. An exception or a null result gives a brace.
  - If the result is not null, it publishes it with `Combat.MessageCenter.PublishMessage`. A `ReserveActorInvocation` also sets `isComplete = true`.
- `makeInvocationFromOrders` maps order types to invocations:
  - Move or sprint: `AbstractActorMovementInvocation`, after `Pathing.UpdateAIPath`.
  - Jump: `MechJumpInvocation`.
  - Attack: `AttackInvocation`, `MechMeleeInvocation`, or `MechDFAInvocation` (after it sets `JumpPathing` results).
  - Multi-target attack: `AttackInvocation` plus `AddSubInvocation` per extra target.
  - Called shot: `AttackInvocation` with a target location.
  - Brace or vent: `ReserveActorInvocation DONE`.
  - Stand: `MechStandInvocation`. Startup: `MechStartupInvocation`.
  - Sensor lock: `SensorLockInvocation`. Active probe: `ActiveProbeInvocation`. Inspire: `InspireActorInvocation`.
  - Every planning result the sim needs (waypoints, jump location and rotation, targets, weapons) is copied into fields marked `[SerializableMember(Networking)]` [O]. The planner-side state (`Pathing`, `JumpPathing`) never has to exist on the peer.

### 1.4 Waiting for sequences and finishing
- **[O]** Invoking an order pushes an `OrderSequence` (movement, attack and so on) above the AITeam. The AITeam gets no `OnUpdate` until that sequence completes, which is how it "waits". `OrderSequence` calls `owningActor.OnActivationBegin` and `OnActivationEnd`. `OnActivationEnd` calls `team.OnTurnActorActivationComplete(GUID)`. For an `AITeam`, `ShouldCompleteActivationSequence` is true unless `runningInterruptPhase` is set, so `CompleteActivation` sets `TeamActivationSequence.ForceComplete` and `TurnActorActivateCompleteMessage` is published.
- **[O]** The stack then unwinds. The AITeam completes on its next `think`, through `HasActivatedThisRound` or because it had already set `isComplete` after a reserve. `TeamActivationSequence` completes. `AutoCompleteSequence` completes and calls `TurnDirector.OnTurnActorActivateComplete`. That either re-activates the same actor (non-interleaved, units left) or calls `IncrementActiveTurnActor`, which hits the MP sync barrier again.
- **[O]** `WaitingForNotificationCompletion` is public and cleared by `OnReadyToMove` (a `ReadyToMoveMessage` for this team GUID) or by the 5 s timeout. **No code in the decompiled tree sets it to true** [O within the partial decomp; I that it is vestigial]. `pendingInvocations` is only filled while that flag is true, so in practice it is unused.
- **Interrupt phase [O].** `UnitSpawnPointGameLogic` can set `IsInterruptActor` and call `StackManager.InsertInterruptPhase(teamGuid, ...)`. `InterruptPhaseSequence.OnUpdate` calls `AITeam.InitForInterruptPhase()` once, then `isComplete = AITeam.OnInterruptUpdate()` each frame. `OnInterruptUpdate` picks `GetUnusedInterruptUnits()[0]` (it does **not** check `ThinksOnThisMachine`), clears `IsInterruptActor`, and calls `UpdateAloneStatus`. On later frames it calls `OnUpdate`, which calls `think`.

---

## 2. Randomness, timing and determinism

The AI decision path is **not** deterministic across machines, so it must run on exactly one machine.

| Source | Where | Effect |
|---|---|---|
| `UnityEngine.Random.Range(0,100)` [O] | `AITeam.IsReserveDieRollSuccessful` | Whether the team reserves or defers this phase |
| `UnityEngine.Random.Range(0,total)` [O] | `AttackEvaluator`, called-shot location choice | Which location a called shot targets |
| `UnityEngine.Random.Range(0,100)` [O] | `RandomPercentageLessThanBVNode` (behaviour-tree leaf) | Branch choice in the tree |
| `UnityEngine.Random.Range(0,99999)` [O] | Every invocation constructor | `RandomSeed`. Harmless, because it is transmitted |
| `BattleTechGame.Time` vs `Float_MaxThinkSeconds` [O] | `getInvocationForCurrentUnit` | Brace fallback depends on wall clock and frame rate |
| `Time.realtimeSinceStartup` [O] | `InfluenceMapEvaluator.RunEvaluationForSeconds` (time-sliced coroutine), `DelaySecondsNode`, `BlockUntilPathfindingReadyNode` (60 s and 20-tick failure) | How many frames a decision takes, and possible timeout failure branches |
| `Time.deltaTime` [O] | `CheckWaitingForNotificationCompletionTimeout` | Vestigial |
| `DateTime.Now` [O] | Log file names only | None |
| `NetworkRandom` | **Not used by AI evaluation code** [O, based on grep of AI files]. It is used by attack resolution (`AttackDirector`, `LineOfSight` miss and hit location, `DamageOrderUtility`) during `Invoke` | Fine: seeded per invocation |

Further facts:
- `UnityEngine.Random` is never synchronised between clients [I].
- Pathfinding readiness (`Pathing.ArePathGridsComplete`) is asynchronous to the frame [I].
- Even with identical state, two clients can pick different orders, or the same order on a different frame. **Conclusion: given identical state the AI is *not* guaranteed deterministic** [O + I].
- The AI must not consume `NetworkRandom` while planning. If a mod or tree node did that on the host only, `NetworkRandomStatsReporter` history would diverge. Today the AI does not do this [O, grep].
- AI-only, host-only state is acceptable because it is not verified [O]. This includes `BehaviorVariables` (reserve round and phase, `Int_ReserveToPhaseNumber`), the designated target per lance, `DynamicUnitRole`, sprint hysteresis, `issuedOrdersOnRound`/`Phase`, and alone/not-alone round variables. It would only matter if the host role moved to another machine mid-game (out of scope).

---

## 3. What happens today if an AITeam with units existed in an MP game

- **With the 5-arg constructor**, which is what `NewTeamDefinitionList` and the support teams use: `ThinksOnThisMachine = true` on **both** clients [O].
  - Both clients select a unit and run the tree on their own copy. Each publishes its own invocation (`P1TDG.n` and `P2TDG.m`).
  - The IDs differ, so `previousInvocations` dedup does not catch the pair [O]. Each client runs its own invocation at once and the peer's one later. The second move or attack for the same unit is either queued and then rejected (for example a move for a unit that has already moved goes down the AI's own "already moved" path only on the planner side; the sim side may still run it or fail) or it runs a second time [I].
  - Because of §2, the two decisions can differ. The result is double actions, divergent mech state, and a `MultiplayerGameVerification` mismatch leading to `DesyncDetectedMessage` [I].
  - Both machines also issue AI orders and real behaviour trees at spawn, and both run `checkForAlert`.
- **With the 7-arg constructor and `isMultiplayer = true`** for a non-player GUID: `LocalPlayerControlsTeam` is false everywhere, so **no one thinks**. On every client the AITeam sequence completes at once, and `TeamActivationSequence` waits forever. The phase clock expires, but `CombatSelectionHandler.ApplyTimeoutPenalty` does nothing unless `LocalPlayerTeam.IsActive`. **Result: soft-lock** [I].
- **Gating that exists** [O]:
  - `AITeam.ThinksOnThisMachine` (think, activation unit selection, spawn behaviour tree and orders, alert).
  - `Team.LocalPlayerControlsTeam` and `IsLocalPlayer` (`Combat.LocalPlayerTeam == this`).
  - `CombatGameState.IsLocalPlayerTeam(TeamController)`, which only knows the two player GUIDs.
  - `TeamController` enum (Computer, Player1, Player2).
  - `NetworkGameInstance.IsNetworkGameActive()` in TurnDirector (sync barrier), StackManager (combat speed-up off), InvocationHandler (queueing), `MultiplayerGameVerification` (recording) and the HUD.
  - `TurnDirector.IsInterleaved` setter with `DebugBridge.ForceInterleavedInMultiplayer`.
  - `HostilityMatrix` picks `MultiplayerCoOpHostility` or `MultiplayerVersusHostility` from `EncounterPlayStyle` [O]. A co-op table already exists.
  - **Nothing in TurnDirector, Team or AITeam stops a thinking AITeam from publishing on both machines.**

---

## 4. Human input gating and remote-turn waiting (the model to copy)

- **Local input [O].** `CombatSelectionHandler` accepts actor selection and commands only when `Combat.LocalPlayerTeam.IsActive` and `actor.team == Combat.LocalPlayerTeam`. That covers `TrySelectActor`, next/previous available unit, and done/reserve buttons, which publish `ReserveActorInvocation(LocalPlayerTeam, ...)`. `CombatHUD` refreshes the tray and attack mode from `LocalPlayerTeam`. Input for any other team is never offered.
- **Remote human turn [O].**
  - `Team.TurnActorProcessActivation` pushes a `TeamActivationSequence` that has no `OnUpdate` logic and completes only on `ForceComplete`.
  - On the waiting machine, the remote player's invocations arrive over the network, run through `GenericInvoke`, push `OrderSequence`s, and lead to `OnActivationEnd`, then `OnTurnActorActivationComplete`, then `CompleteActivation`, which sets `ForceComplete`.
  - In interleaved mode, or once all units are done moving, the sequence completes and `AutoCompleteSequence` hands control back to `TurnDirector`.
  - A remote team's turn is therefore awaited simply by **the absence of local thinking plus the arrival of replicated invocations**.
- **AI on non-host fits this model already [O].** With `ThinksOnThisMachine = false`, the AITeam sequence completes immediately, and the `TeamActivationSequence` underneath waits exactly as it does for a remote human. `Team.ShouldCompleteActivationSequence` has a special case so that an AITeam completes after one unit.
- **HUD [O].**
  - `CombatHUDPhaseTrack.OnTurnActorActivate` colours the turn by hostility to the local player. In MP it resets and starts `CombatHUDPhaseTimeClock` for **every** activation, AI included.
  - `OnNetSnchronizeMessageRequest` stops the clock and shows "waiting for other player" while the sync barrier is pending.
  - The clock's `TimerExpired` calls `CombatSelectionHandler.ApplyTimeoutPenalty`, which is a no-op unless the local team is active. An AI turn can show an expired clock but is never penalised [I].
  - The "enemy thinking" indicator is enabled for `AITeam` only outside MP.

---

## 5. Proposed approach (behavioural requirements and patch points)

### 5.1 Authority
- R1. Exactly one machine, the **AI authority**, thinks for every `AITeam`. Use `NetworkGameInstance.ActiveSession.IsHost`. Outside MP, keep vanilla behaviour.
- R2. Set the authority when `AITeam` is constructed, before any unit spawns.
  - Postfix both `AITeam` constructors and set `ThinksOnThisMachine = IsHost` when `EncounterLayerData.CheckIfMultiplayer()` is true.
  - Also postfix `AITeam.InitFromSave`, which forces true.
  - Skip GUIDs `bf40fd39…` and `757173dd…` when they are AI stand-ins, unless that feature is wanted.
- R3. Because the flag already gates spawn trees, AI orders and alerting, only the host will hold real behaviour trees and AI orders. That is acceptable (§2).

### 5.2 Replication
- R4. No change is needed for routing. Host-published AI invocations are `IsNetRouted` and reach the peer through the normal client→server→client path [O]. Do **not** mark them otherwise. Do **not** publish them with `NetSynchronizeMessageRequest`.
- R5. Invocation IDs: host AI and host human share the host's `machineID` prefix and static counter, so they cannot collide [O]. A collision would only happen if a non-host also created AI invocations, which R1 prevents. Optional safety: log an error if a client that is not the authority ever builds an invocation whose actor belongs to an `AITeam`.
- R6. The non-host needs no AI-side handling of incoming invocations. `GenericInvoke` queues them behind running orders [O].

### 5.3 Non-host behaviour (treat the AI as remote)
- R7. Normal activation already works (§4). Confirm that `AITeam.TurnActorProcessActivation` sets `isComplete` when not thinking, and keep that.
- R8. **Interrupt phase fix needed [I: likely soft-lock].**
  - On a non-thinking machine, `OnInterruptUpdate` selects an interrupt unit, but `think` returns before the `HasActivatedThisRound` completion check, so `isComplete` never becomes true. `runningInterruptPhase` stays true, `InterruptPhaseSequence` never completes, and `ShouldCompleteActivationSequence` stays false.
  - Patch: when the machine is not thinking, a prefix on `think` should still set `isComplete` once `currentUnit != null && currentUnit.HasActivatedThisRound`, and should do no planning.
  - `OnInterruptUpdate` also calls `UpdateAloneStatus` on the non-host. That writes to the unit's `DoNothingTree` variables, which is harmless.
- R9. `processRoundStart` / `ChooseDesignatedTarget` runs on the non-host with `DoNothingTree` variables. It is harmless but wasted. A prefix can skip it when not thinking (optional).
- R10. Alerting: `VisibilityCache.checkForAlert` runs only on the host, so AI lances can look "unalerted" in the non-host's `CombatHUDPhaseTrack`. Consider running the alert on both machines; it only touches AI variables, lance flags and a UI message [I]. Otherwise accept a cosmetic difference.

### 5.4 Turn flow, timers, sync
- R11. The activation barrier (`SynchronizedTurnDirectorTurnActorActivateMessage`) requires both clients. The host starts thinking only after the release, and the server sends the release to the peer before it forwards any of the host's invocations, so ordering holds [I: TCP ordering per server→client connection].
- R12. The phase clock starts for AI turns in MP but does nothing on expiry. Optionally hide it or show the "enemy thinking" indicator for AITeam turns in MP: patch `CombatHUDPhaseTrack.OnTurnActorActivate`.
- R13. The AI think budget (`Float_MaxThinkSeconds`) is measured on the host. Slow host frames lead to brace fallbacks, which replicate correctly.
- R14. Disconnects: if the host leaves, nobody thinks for the AI. Vanilla MP already ends the game on disconnect (`CombatHUDMultiplayer`) [O]. Keep that. Do not try to migrate AI authority.

### 5.5 Pitfalls checklist
- **Double thinking** from any path that sets `ThinksOnThisMachine = true` on the peer, for example `InitFromSave` or a mod-created team using the 5-arg constructor after the patch is installed. Assert it in a TurnDirector activation hook.
- **Planner side effects outside invocations.** `Pathing.UpdateAIPath` and `JumpPathing.SetMeleeTarget`/`ResultDestination` change host-local actor state before the invocation is built. The invocation copies everything needed [O]. Verification does not hash `Pathing` [O]. Make sure the host's UI never shows this AI path as the local player's plan [I].
- **NetworkRandom.** Planning must never draw from `Combat.NetworkRandom`, or the `NetworkRandomStatsReporter` history will diverge between host and peer. The vanilla AI is clean [O], but audit any custom behaviour-tree nodes.
- **Verification hash.** AI invocations are recorded on both machines with the same ID and seed, so the reports match [O]. The recording order can differ only if a peer queues invocations, and it replays them in arrival order [I]. That is the same as for human invocations.
- **UI and camera.** The AI decision code makes no camera, HUD or `LocalPlayerTeam` calls [O, grep over the AI files]. Camera sequences come from the `OrderSequence`s that invocations create, so both clients get them alike.
- **`IsLocalPlayerTeam`, `GetMachineID` and the sync count of 2** are hard-coded to two human players. Do not add AI "players" to the session. AI teams are turn actors only.
- **Combat speed-up** is disabled in MP [O], so no host/peer timing skew comes from it.
- **Vestigial `WaitingForNotificationCompletion` and `pendingInvocations`.** Leave them alone. If a future patch sets the flag, the 5 s timeout depends on frame time but runs on the host only.

### 5.6 Minimal patch list (summary)
1. `AITeam..ctor` (both overloads) and `AITeam.InitFromSave`: postfix that sets `ThinksOnThisMachine` to the host-authority value in MP.
2. `AITeam.think`: prefix that, when not thinking, only performs the `HasActivatedThisRound` completion check (fixes the interrupt phase).
3. Optional: `AITeam.processRoundStart` (skip when not thinking), `VisibilityCache.checkForAlert` (alert on both machines), and `CombatHUDPhaseTrack.OnTurnActorActivate` (clock and indicator for AI turns).
4. No changes to `InvocationHandler`, `InvocationMessage`, `TurnDirector` or the network handlers.
