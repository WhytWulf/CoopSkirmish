# 08 – Up to four human players in co-op combat

Status: analysis spec (clean-room). This describes behaviour in prose. Type and member names, signatures and GUIDs are given so the implementation half can write Harmony patches. No decompiled bodies are reproduced.

Evidence tags:
- **[O]** observed directly in decompiled code (`reference/types/`, `reference/decomp/`), or in a whole-assembly IL cross-reference (`ilspycmd -il` of `Assembly-CSharp.dll`, searched for call sites).
- **[I]** inferred from the code. Not verified at runtime.

Sources read: `EncounterLayerData`, `Team`, `AITeam`, `TeamController`, `TeamDefinition`, `CombatGameState`, `TurnDirector`, `InvocationHandler`, `InvocationMessage`, `MessageCenter`, `HostilityMatrix`, `SharedVisibilityCache`, `FogOfWarSystem`, `UnitSpawnPointGameLogic`, `LanceSpawnerGameLogic`, `PlayerLanceSpawnerGameLogic`, `PilotableActorRepresentation`, `Ability`, `CritChanceRules`, `Contract`, `ContractObjectiveGameLogic`, `ObjectiveGameLogic`, `MultiplayerGameVerification`, `ReceivedStats`, `PendingSynchronizedMessages`, `NetworkGameSession`, `BattleTechServerInstance`, `GameInstance`, `UI.CombatHUD`, `UI.CombatHUDMechwarriorTray`, `UI.CombatSelectionHandler`, `UI.CombatHUDPhaseTrack`, `UI.CombatHUDPhaseTimeClock`, `UI.CombatHUDObjectivesList`, `UI.CombatHUDTeamLogoDisplay`, `UI.CombatHUDMultiplayer`, `UI.CombatHUDOpforBreadcrumb`, `UI.TurnEventNotification`, `UI.CombatHUDMechCallout`, `UI.AAR_SkirmishResult_Screen`, `UI.AAR_SkirmishPlayerVsPlayer_Widget`. M1 mod source in `src/CoopSkirmish` (read only).

Design under analysis (Milestone 2): one to four humans against AI. Slot to team map:

| Slot | Team | GUID | HostilityMatrix index |
|---|---|---|---|
| 1 | Player1Team | `bf40fd39-ccf9-47c4-94a6-061809681140` | 1 |
| 2 | Player2Team | `757173dd-b4e1-4bb5-9bee-d78e623cc867` | 3 |
| 3 | Player1Support | `9ed02e70-beff-4131-952e-49d366e2f7cc` | 2 |
| 4 | Player2Support | `ec3652ee-2f77-4a96-a9ee-55309fbf3d8d` | 4 |

Each client calls `GameInstance.LaunchContract(contract, playerGUID)` with its slot's GUID, so `CombatGameState.LocalPlayerTeamGuid` is that GUID. The M1 11×11 co-op hostility table already makes indices 1–4 mutually friendly.

---

## 0. Summary of what breaks today for slots 3 and 4

With `LocalPlayerTeamGuid` = a support GUID and no further patches:

1. **The local team is an `AITeam`** [O]. `CombatGameState.LocalPlayerTeam` finds the team by GUID in `Teams`, so it returns the vanilla "Player 1 Support" `AITeam`. Under the M1 authority patch that team thinks on the host. Its units would get real behaviour trees and AI orders at spawn on the host, and the host would drive them, while the slot-3 client also offers human input for them. Result: double control and desync [I].
2. **Invocation IDs collide** [O]. `InvocationHandler.GetMachineID` returns `"INVALID"` (and logs "UNEXPECTED TEAM GUID!") for any GUID other than P1/P2. Clients 3 and 4 then both stamp `INVALID.0`, `INVALID.1`, …. `GenericInvoke` drops any ID it has already seen, so the second client's orders are silently blocked everywhere. Result: desync [O for the mechanism].
3. **No objective is shown, and Victory comes only by coincidence** [O]. See §3.
4. **Defeat ignores players 3 and 4** [O]. The M1 `OnActorDestroyed` prefix counts only P1 + P2 units.
5. **A handler throws on every objective success** [O]. `EncounterLayerData.OnObjectiveSucceeded` looks up a `TeamDefinition` for the local GUID, gets null for the support GUIDs, and dereferences it. `MessageCenter` catches the exception and logs "CRITICAL ERROR", so play goes on [O], but `completedAnObjective` stays false.

Everything else that keys on the local player goes through `LocalPlayerTeam`/`LocalPlayerTeamGuid` and the hostility table, so it works for any GUID once the local team is a plain `Team` (§2).

---

## 1. Support teams: creation, linkage, and making them human

### 1.1 How vanilla creates them [O]
- `public override void EncounterLayerData.BuildItemRegistry(CombatGameState combat)` creates the teams only when `!combat.IsLoadingFromSave`. The order is:
  1. World: `new Team("World", …, TeamController.Computer, shareVisionWithAlliance: true, Combat)`;
  2. `private Team CreatePlayerOneTeam()`;
  3. **"Player 1 Support"**: `new AITeam(string name, Color teamColor, string GUID, bool shareVisionWithAlliance, CombatGameState combat)` (the 5-argument constructor), with `shareVisionWithAlliance: true`;
  4. `private Team CreatePlayerTwoTeam()`;
  5. **"Player 2 Support"**: the same 5-argument `AITeam`;
  6. one team per `EncounterLayerData.NewTeamDefinitionList` entry (Employer, EmployersAlly, Target, TargetsAlly, NeutralToAll, HostileToAll), each built with the 5-argument `AITeam` constructor too, because `TeamDefinition.playerControlsTeam` is false for all of them.
- After each team it calls `Combat.TurnDirector.AddTurnActor(team)` and `Combat.ItemRegistry.AddItem(team)`. **Turn-actor order is creation order**: index 0 World, 1 P1, 2 P1Support, 3 P2, 4 P2Support, 5 Employer, 6 EmployersAlly, 7 Target, 8 TargetsAlly, 9 NeutralToAll, 10 HostileToAll.
- Immediately after adding each support team, it calls `public void Team.SetSupportTeam(AITeam supportTeam)` on the parent (P1 gets P1Support, P2 gets P2Support).
- Only after all teams exist does it call `BuildItemRegistry` on the encounter objects, contract objectives, auto-complete objects and external buildings. **Lance spawners resolve their team here, by `teamDefinitionGuid`, through `TurnDirector.GetTurnActorByUniqueId`.** So a support team must already be its final object when that loop runs.
- The support teams' `FactionValue` is never set (P1 and P2 get `FactionEnumeration.GetPlayer1sMercUnitFactionValue()` / `GetPlayer2sMercUnitFactionValue()`).
- The two support `newobj AITeam::.ctor(string, Color, string, bool, CombatGameState)` instructions are stored in the method's only two locals of type `AITeam`. The `NewTeamDefinitionList` loop uses the same constructor but stores the result in a `Team`-typed local [O, IL].

### 1.2 What links a team to its support team [O, whole-assembly IL xref]
- `Team.SupportTeam` is declared as `public AITeam SupportTeam { get; private set; }`. **The type is `AITeam`**, so a plain `Team` cannot be stored there without breaking type safety.
- Its only setter call is `SetSupportTeam`, from `BuildItemRegistry`. Its only reader is `Ability.ActivateSpawnTurret` (private), which adds a spawned turret to `team.SupportTeam`. That is a commander ability with no MP-skirmish use [I].
- There is **no back-reference** from a support team to its parent. Nothing else reads `SupportTeam`. Nothing in turn order, reinforcement spawning, objectives or the AAR uses it.
- Other places that know the support GUIDs, all as fixed strings:
  - `HostilityMatrix` index (2, 4);
  - `UnitSpawnPointGameLogic.GetPlayerHostilityColor` (green);
  - `TeamDefinition` constants and `BaseTeamDefinitionGuidNames`;
  - `CombatHUDTeamLogoDisplay.RefreshInfo`: P1 and P1Support show `Player1Logo`, any other team shows `Player2Logo`;
  - `SGDebugReportsPanel` (sim debug only).
- Reinforcements in combat go through lance spawners, which choose the team by `teamDefinitionGuid` and never through `SupportTeam` [O].
- **Not present:** `EncounterLayerData.GetSelectableTeamDefinitions()` lists only the empty entry, P1, P2 and `NewTeamDefinitionList`. The support GUIDs are missing from it, so `GetTeamDefinitionByGuid(supportGuid)` returns null. Its only caller is `OnObjectiveSucceeded` (§3.2).

### 1.3 Plain human `Team` for slots 3/4: what it needs [O]
- Use the constructor `public Team(string name, Color teamColor, string GUID, TeamController teamController, bool shareVisionWithAlliance, CombatGameState combat, int? initialMorale = null)`. That constructor already gives everything a human team needs:
  - `PlayerControlsTeam = true` always;
  - `LocalPlayerControlsTeam = (GUID == combat.LocalPlayerTeamGuid)`;
  - `InitVisibilityCaches()` joins the shared cache of the first existing friendly team. With the M1 table installed in the `HostilityMatrix` ctor postfix, that is P1's alliance cache. So with `shareVisionWithAlliance: true`, all four humans share vision;
  - `SetupTeamAbilities()` and the message subscriptions (`OnAbilityInvoked`, `OnVisibilityIncreased`, `OnObjectiveSucceeded`, `OnObjectiveFailed`, `DebugModifyStatMessage`).
- Not constructing the `AITeam` avoids `AIManager.AddAITeam`, the `OnReadyToMove`/`OnActorDestroyed`/`OnActorAttacked` subscriptions, and the M1 `AITeam` ctor postfix (`AiAuthority.Apply`).
- **Controller value:** pass `TeamController.Player1` for slot 3 and `TeamController.Player2` for slot 4, mirroring the parent side. Any value works, because **`Team.TeamController`'s getter is read only by `Team.Save`/`Team.Size`** (save serialization) [O, IL xref]. No combat logic reads a team's controller. See §2.
- **Faction/heraldry:** `Team.HeraldryDef` picks the multiplayer Player1 or Player2 heraldry when `FactionValue.IsPlayer1sMercUnit` / `IsPlayer2sMercUnit`, and otherwise derives one from the faction's `FactionDef`. The `FactionValue` getter on `Team` is used **only** by `HeraldryDef` [O, IL xref].
  - Set `FactionValue = FactionEnumeration.GetPlayer1sMercUnitFactionValue()` for slot 3 and `GetPlayer2sMercUnitFactionValue()` for slot 4, before any unit spawns. Mech paint is taken from `team.HeraldryDef` in `AbstractActor.AddToTeam` → `PilotableActorRepresentation.InitPaintScheme` [O].
  - Players 3 and 4 then wear their partner's colours. To tell them apart, set the private `myHeraldryDef` field (by Traverse) to another HeraldryDef that exists in every client's data, again before spawn [I]. This is visual only; nothing verifies it [O].
- **Name:** `Team.Name`/`DisplayName` appears only in UI and logs. Use "Player 3"/"Player 4".
- Leave `Team.SupportTeam` of P1/P2 null (§1.2).

### 1.4 Cleanest deterministic hook: transpiler on `EncounterLayerData.BuildItemRegistry` (recommended)
Why not the alternatives:
- A constructor prefix or postfix cannot change the type of the object being built.
- Swapping after creation means removing the `AITeam` from `TurnDirector.TurnActors` and `ItemRegistry`. `ItemRegistry.AddItem` overwrites by GUID but keeps both entries in `itemsByType` [O, spec 05]. The swap would also leave a ghost `AITeam` with live subscriptions, an `AIManager` entry and a child cache in P1's `SharedVisibilityCache` [O for those side effects]. Not recommended.

Recipe (Harmony 1.2: `static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)`):
1. Declare two new locals of type `Team`.
2. Map the method's two `AITeam`-typed locals to the new locals. Recognise them by `LocalBuilder.LocalType == typeof(AITeam)`; they are the only two. Rewrite every `ldloc`/`stloc` of those locals to use the new ones. Storing the `isinst AITeam` result in the save-load branch into a `Team` local is still verifiable.
3. Replace the first **two** occurrences of `newobj AITeam::.ctor(string, Color, string, bool, CombatGameState)` with `call static Team CoopTeams.CreateSupportTeam(string, Color, string, bool, CombatGameState)`. The arguments are already on the stack in that order. Leave the third occurrence (the definitions loop) alone. A more robust match: the `newobj` whose result goes into one of the `AITeam`-typed locals.
4. Replace both `callvirt Team::SetSupportTeam(AITeam)` with `call static void CoopTeams.LinkSupportTeam(Team parent, Team support)`. It calls `parent.SetSupportTeam(ai)` only when `support is AITeam ai`.
5. `CreateSupportTeam` returns `new AITeam(...)` (vanilla) when `!CoopMatch.IsCoop(combat)`. In co-op it returns the human `Team` of §1.3.

Determinism:
- Make the decision from contract data only. **Recommended: in co-op always make both support teams human `Team`s**, occupied or not. An empty human team has 0 units, so `TurnDirector` never activates it (`GetNumUnusedUnitsForCurrentPhase() == 0`) [O]. Nothing else counts it [O].
- If you would rather keep the vanilla `AITeam` when a slot is empty, use `contract.Lances.GetLanceUnits(supportGuid).Length > 0`. `lanceConfiguration` is network-serialized, so every client gets the same answer [O, spec 02/05].
- Either way the same team types are created in the same order on every client, so the static `Team.teamsCreated` → `thisTeamIndex` (used only by `OffScreenPosition`) matches the vanilla order [O].

Fallback (if the IL changes): a prefix that returns false in co-op and re-implements the team block. It must also reproduce the base `EncounterObjectGameLogic.BuildItemRegistry`, which sets `BuiltItemRegistry`, sets the private-set `Combat`, and calls `ItemRegistry.AddItem(this)`, and then the four `BuildItemRegistry` loops over `encounterObjectGameLogicList`, `contractObjectiveGameLogicList`, `siblingAutoCompleteGameLogicList` and `externalBuildingList` [O]. This is larger and easier to get wrong.

Follow-up for the M1 code: `HumanSlots.IsHumanTeam` and `AiAuthority.IsHumanStandIn` only need the support GUIDs if a support team can still be an `AITeam` with human units. With the recommendation it cannot.

### 1.5 Spawners for players 3/4 [O for the whitelist; I for placement]
- Clone `Player1LanceSpawner` (`76b654a6…`) as in spec 05 §2.2. Set `teamDefinitionGuid` to the support GUID.
- Use spare whitelisted GUIDs from `PlayerLanceSpawnerGameLogic.HACK_PlayerLanceGuidList`:
  - slot 3: `dafd0d98-c88a-4f90-b137-4fe5ed94ebbb`;
  - slot 4: `eb440f61-efce-4d2b-91b5-97a0800e74c6`;
  - still free: `577981ac-…`, `723a18fd-…`.
- Use child GUID prefixes such as `c0000004` / `c0000005`.
- Trigger the clone on `CoopMatch.HasUnits(contract, supportGuid)`. That requires the server to put slot 3/4 lances in the contract under the support GUIDs. Today `BattleTechServerInstance.CheckForGameStart` maps slot 1 to P1 and every other slot to P2 [O], and `NetworkGameSession.TeamGUID` does the same [O]. Both are lobby-side patches (spec 06 scope).
- **M1 placement bug for more clones:**
  - `ChooseOffset` tests only bounds. It does not test overlap with other clones, so a P3 clone of the P1 spawner would pick the same `+right` offset as the P2 clone and land on the same hexes.
  - Fix: keep a set of claimed hex positions, from every spawn point already placed, original or cloned, and reject candidates that hit them. Or chain the offsets: P2 at +1×side, P3 at −1×side, P4 at +2×side or behind.
- Camera: `CameraControl.InitialCameraFacing` calls `GetCameraStartForTeamGuid(LocalPlayerTeamGuid)`. That works for the support GUIDs if the clone carries a `CameraStart` child [O].
- AI awareness: `EncounterLayerData.OnEncounterBegin` gives the AI magic knowledge of units tagged `"player_unit"`. Units from clones inherit the source spawner's `encounterTags` [I], so the AI knows players 3/4 like 1/2. The vanilla `AddMagicKnolwedgeOfPlayerUnits` call for P1/P2 only alerts human lances, which has no gameplay effect for human teams [O].

---

## 2. TeamController and human-vs-AI gating

### 2.1 What decides "human" [O, IL xref]
| Member | Set by | Readers (combat) | Human support team |
|---|---|---|---|
| `Team.TeamController` (private set) | ctor | **Only `Team.Save`/`Size`** | Irrelevant. No new enum value needed |
| `Team.PlayerControlsTeam` (protected set) | `Team` ctor: always true. `AITeam` ctor: false (true only for the 7-arg stand-in) | `CritChanceRules.GetCritMultiplier`/`…Description` (AI teams use `AICritChanceBaseMultiplier`); `CombatHUDPhaseTrack.Init`/`OnUnitSpawned` (lance-alert display); `CombatHUDMechCallout.RefreshInfo` (always LOSFull); `Team.OnObjectiveSucceeded`/`Failed` (morale for secondaries); tutorial node | true for free |
| `Team.LocalPlayerControlsTeam` (private set) | `Team` ctor: GUID == `LocalPlayerTeamGuid` | VO (`AudioEventManager.PlayPilotVO`, `QueueRandomPilotVO`, …), camera choices in the order sequences (jump, melee, DFA, heat, startup, shutdown, displacement, sensor lock, active probe, strafe, mortar), death music, `Team.OnVisibilityIncreased`, `Team.ModifyMorale` UI path, `AITeam` 7-arg ctor | Correct for free |
| `Team.IsLocalPlayer` (`Combat.LocalPlayerTeam == this`) | — | `CombatHUDMechwarriorTray.TurnActorActivated`, `CombatHUDMechTrayOtherTeamIndicator`, `TurnEventNotification`, `PilotableActorRepresentation.InitPaintScheme` (own-paint selection), analytics/achievements | Correct for free |
| `CombatGameState.LocalPlayerTeam` | lazy `Teams.Find(GUID == LocalPlayerTeamGuid)` | `CombatSelectionHandler` (all input: select, next/prev, done, reserve, `ApplyTimeoutPenalty`), `CombatHUD`, `CombatHUDMechwarriorTray` (`RefreshTeam`, morale, command abilities), `CombatHUDPhaseTrack`, `CombatHUDPhaseTimeClock.SetTeamDisplay`, `CameraControl`, `FogOfWarSystem`/`SharedVisibilityCache` (via `IsLocalPlayerFriendly`), `Contract.CompleteContract`, `EncounterLayerData.OnActorDestroyed`, `MissionEndSequence` | Correct once the GUID's team is a plain `Team` |
| `is AITeam` checks | — | `CombatHUDPhaseTrack.OnTurnActorActivate` (thinking indicator, SP only), `TurnEventNotification`, `Team.ShouldCompleteActivationSequence` (AI completes after one unit), `Team.ModifyMorale`/`ApplyBaselineMoraleGain`, `VisibilityCache.checkForAlert`, `LanceSpawnerGameLogic.OnEnterActive`, `UnitSpawnPointGameLogic.Spawn` (behaviour tree and orders), AI evaluators | A plain `Team` takes the human (vanilla P2) branch everywhere |
| `CombatGameState.IsLocalPlayerTeam(TeamController)` | — | `CombatHUDObjectivesList.InitObjectives`, `ContractObjectiveGameLogic.IsIncompletePrimaryObjectiveForLocalPlayer` | **Needs a patch** (§3) |
| `InvocationHandler.GetMachineID()` | — | `InvocationMessage.Intialize` | **Needs a patch** (§4) |

### 2.2 Answer [O]
- A human support team needs **no** new `TeamController` value.
- `PlayerControlsTeam` and `LocalPlayerControlsTeam` come straight out of the `Team` constructor for any GUID. You don't set them; you get them by building a `Team` instead of an `AITeam`.
- Input, HUD, MechWarriorTray, camera, VO, fog and the phase-timer penalty all follow `LocalPlayerTeam` and the hostility table, so they work unchanged.
- The only controller-keyed code is `IsLocalPlayerTeam` (objectives), and it compares the **objective's** `forPlayer` against fixed GUIDs.
- Fog/vision [O]:
  - `FogOfWarSystem` reveals around units with `HostilityMatrix.IsLocalPlayerFriendly(unit.team)`;
  - `SharedVisibilityCache` shares sightings across friendly teams;
  - `Team.AddUnit` forces LOSFull on units of local-friendly teams.
  - All of these are hostility queries, so every human sees all four lances and their shared spotting.
- Cosmetic [O]:
  - `CombatHUDTeamLogoDisplay` shows P1's logo for P3 and P2's logo for P4.
  - `CombatHUDPhaseTimeClock.SetTeamDisplay` colours FRIENDLY non-local teams with `EnemyUI` (vanilla quirk, spec 05 §5).

---

## 3. Objectives, Victory and Defeat for players 3/4

### 3.1 Vanilla `IsLocalPlayerTeam` [O]
- `public bool CombatGameState.IsLocalPlayerTeam(TeamController teamController)` returns true only for (Player1, P1 GUID) or (Player2, P2 GUID). IL size 47 bytes, larger than Mono's inline limit, so a Harmony patch takes effect [I].
- Callers:
  - `CombatHUDObjectivesList.InitObjectives` (private) shows an objective if no contract objective references it, or if the referencing contract objective's `forPlayer` is local.
  - `ContractObjectiveGameLogic.IsIncompletePrimaryObjectiveForLocalPlayer`, which is read by `EncounterLayerData.OnContractObjectiveSucceeded` (private). That handler publishes `MissionSucceededMessage` when no contract objective is an incomplete primary for the local player.

### 3.2 Behaviour with local = P1Support/P2Support under M1 patches
- **Objective list: empty** [O]. Both `DestroyLanceObjective`s are referenced by contract objectives whose `forPlayer` is Player1/Player2. Neither is "local", so both are hidden.
- **Victory: arrives, but by accident** [O+I].
  - On the **first** `ContractObjectiveSucceeded` of any kind, no objective is "for local", so the client publishes `MissionSucceededMessage` at once.
  - Under M1, both contract objectives complete on the same check (all AI dead), so slots 3/4 win at the same moment as 1/2.
  - This is fragile: any other contract objective added later, primary or not, would end the mission early for 3/4.
- **Defeat: wrong** [O].
  - The M1 `EncounterLayerData_OnActorDestroyed_Patch` sums living units of P1 + P2 only.
  - If both P1 and P2 lances die while 3/4 still fight, every client, including 3 and 4, publishes `MissionFailedMessage` on the same replicated death.
  - Players 3/4 dying never counts.
- `EncounterLayerData.OnObjectiveSucceeded` (private) calls `GetTeamDefinitionByGuid(LocalPlayerTeamGuid).teamController`, which throws NRE for the support GUIDs. The exception is caught and logged by `MessageCenter.SendMessagesForType` [O]. `completedAnObjective` then stays false, so `IsGoodFaithEffort` is false on 3/4. That value only feeds the `MissionFailedMessage`/`MissionEndingMessage` good-faith flag, which has no MP-skirmish payout [I].
- `ObjectiveGameLogic.IsForPlayer` is stubbed to true [O]. Objective markers and progress use `LocalPlayerTeamGuid`'s `Team` and work for any GUID [O].
- AAR objective rows: `Contract.GetMissionObjectiveResults` always uses `TeamController.Player1` [O] (vanilla P2 also sees P1's rows). No change needed.

### 3.3 Recommended patches
- **N3 – `CombatGameState.IsLocalPlayerTeam(TeamController)` postfix (co-op only).** When `__result` is false, set it to true for:
  - `Player1` and local GUID = P1Support;
  - `Player2` and local GUID = P2Support.
  
  Effects:
  - Player 3 shares Player 1's contract objective and Player 4 shares Player 2's.
  - Both now point at all AI units (M1 H3), so each human sees one "destroy" objective with correct counts.
  - `OnContractObjectiveSucceeded` now waits for that objective like P1/P2 do, which removes the coincidence.
  - Deterministic: it uses only `LocalPlayerTeamGuid`, and each client decides only its own result, as in vanilla.
- **N4 – Defeat:** in `EncounterLayerData_OnActorDestroyed_Patch`, count living units of **all four** human GUIDs (P1, P1Support, P2, P2Support). Move the list into `HumanSlots`. Empty or missing teams contribute 0. Every client evaluates the same replicated death, so all get Defeat together [I, as in spec 05].
- **N5 – `EncounterLayerData.GetTeamDefinitionByGuid(string)` postfix:**
  - Only caller: `OnObjectiveSucceeded` [O, IL xref].
  - When `__result == null` and the GUID is P1Support or P2Support, return a `TeamDefinition(guid, name)` with `teamController = Player1` / `Player2`.
  - This removes the NRE and restores `completedAnObjective`.
  - Cache the two instances, because `GetSelectableTeamDefinitions` allocates on every call.

---

## 4. Machine IDs and other per-machine or per-team identifiers

### 4.1 Invocation IDs [O]
- `public string InvocationHandler.GetMachineID()` maps P1 → `"P1TDG"` and P2 → `"P2TDG"`, and anything else to `"INVALID"`.
- `InvocationHandler`'s constructor (inside `CombatGameState._Init`, after `LocalPlayerTeamGuid` is set) calls `InvocationMessage.Intialize(handler)` (sic). That resets the static counter to 0 and caches `machineID`. Each `InvocationMessage(int randomSeed)` constructor stamps `InvocationID = machineID + "." + counter++`.
- `InvocationHandler.GenericInvoke` keeps a per-combat `previousInvocations` set and blocks repeated IDs.
- **N2 – `GetMachineID` postfix:** P1Support → `"P3TDG"`, P2Support → `"P4TDG"`.
  - **This is sufficient.** Each machine creates invocations only for its own team, and the host also for the AI (M1 authority). So `(prefix, counter)` is unique per machine within a combat.
  - Nothing parses the prefix. The only `"…TDG"` literals are in `GetMachineID`, and the only consumers of `InvocationID` are dedup, logging, protobuf data contracts and `InvocationHandlerStatsReporter.RecordInvocation` [O, IL xref].
  - Verification hashes the ID string. That string is identical on every client because it travels with the message [O].
  - Optional, cheaper and fully generic: derive the prefix from `ActiveSession.PlayerSlot` instead.

### 4.2 Other identifiers checked
| Site | Keyed by | 4-player status |
|---|---|---|
| `MultiplayerGameVerification` reporters | Mech index in `AllMechs` order (includes `team.GUID` as a value), TurnDirector state, NetworkRandom, invocations | No machine or team keys [O]. Fine |
| `ReceivedStats.NUM_CLIENTS` (default 2) | Server-side desync compare | M1 sets it to `ServerSessions.PlayerCount` in the ctor postfix. Fine. With a `SERVER_TOKEN` it waits for `NUM_CLIENTS + 1` [O] |
| `PendingSynchronizedMessages.PendingSynchronizedMessage.AllClientsReported(int expectedCount)` | Called with literal 2 | M1 prefix rewrites `expectedCount`. See §5 for a stall caveat |
| `NetworkGameSession.TeamGUID` | slot 1 → P1, any other slot → P2 | **Lobby patch needed** (3 → P1Support, 4 → P2Support). It feeds `LaunchContract` via `Network.Client.GameContractMessageHandler` and `NetworkGameInterface.SendLance` [O] |
| `BattleTechServerInstance.CheckForGameStart` | slot 1 → P1, otherwise P2, for contract lances | **Lobby patch needed** [O] |
| `GameInstance.LaunchContract` | P1/P2 GUID | Logging only [O]. Fine |
| `HeraldryDef.HeraldryDefIdForPlayerSlot(int)` | slot 1 → MP Player1 heraldry, otherwise Player2 | Cosmetic. 16-byte IL, so a Harmony patch may be bypassed by inlining [I]. Patch the callers instead |
| `CombatHUDOpforBreadcrumb.OnAddedToHierarchy` | `RemotePlayers.FirstOrDefault()` | Shows an ally as "OpFor". Hide or relabel in co-op (M1 H5, still to do) |
| `AAR_SkirmishPlayerVsPlayer_Widget.SetupOpponent` | `RemotePlayers[0]`, else last `DisconnectedPlayers`, else "Opposing Force" | Shows an ally. Patch per spec 05 H5 |
| `CombatHUDMultiplayer` disconnect | **any** `PlayerDisconnected`, `NetworkEvent.Disconnected` or `GameConnectionFailure` → popup → `CloseCombatGame` | With 4 players, any one leaving ends combat for everyone, with no AAR [O]. Keep for M2 (spec 03 R14) |
| `TurnDirector.OnDropshipAnimationComplete` | First whitelisted player-spawner dropship | P1 satisfies it. Clone GUIDs are whitelisted [O] |

---

## 5. Turn flow with four human teams

- **Turn-actor order [O]:** creation order (§1.1). Humans activate in the order **P1 (slot 1), P1Support (slot 3), P2 (slot 2), P2Support (slot 4)**, then Employer…TargetsAlly, and so on. Empty teams are skipped by `IncrementActiveTurnActor` (`GetNumUnusedUnitsForCurrentPhase() > 0`).
  - To get slot order 1, 2, 3, 4, swap list entries 2 and 3 in `TurnDirector.TurnActors` in a `BuildItemRegistry` postfix. That is deterministic, but it changes `ActiveTurnActorIndex` semantics only if done after `OnEncounterBegin`, so do it before [I]. This is not required.
- **Non-interleaved (no contact) [O]:** `OnTurnActorActivateComplete` re-activates the same human team while it has unused units, because `Team.ShouldCompleteActivationSequence` needs `AllUnitsDoneMoving` outside interleaved mode. Each human moves its whole lance, one human after another.
- **Interleaved (contact) [O]:** each turn actor with units of the current initiative phase activates **one** unit, then the next actor in index order. With four human lances and one or two AI lances, the AI gets one activation per round-robin pass while up to four humans each get one. The AI finishes its units once the humans are out for that phase [O for the mechanism; balance is a design note].
  - `AITeam` always completes after one unit [O].
  - `DebugBridge.ForceInterleavedInMultiplayer` is a debug setting [O].
- **Sync barrier [O]:** every activation (`SendTurnActorActivateMessage`) in MP publishes `NetSynchronizeMessageRequest(SynchronizedTurnDirectorTurnActorActivateMessage(index))` and waits for the server release. With the M1 prefix the server waits for `ServerSessions.PlayerCount` reports, which is live Player sessions.
  - Caveat [I]: `AllClientsReported` is evaluated only when a new report arrives. If a session drops while a barrier is pending, the remaining reports may already match the new count but nothing re-checks, so the barrier stalls. Vanilla ends the match on disconnect anyway (§4.2), so this matters only if disconnect handling is changed.
  - Latency grows with the slowest of four clients on every activation [I].
- **Phase timer [O]:**
  - `CombatHUDPhaseTrack.OnTurnActorActivate` resets and starts the local clock for every activation in MP.
  - `CombatHUDPhaseTimeClock` expiry calls `CombatSelectionHandler.ApplyTimeoutPenalty`, which acts only if `Combat.LocalPlayerTeam.IsActive`. So only the owning client applies the penalty, through a replicated `ReserveActorInvocation`. That is correct per team for any number of humans.
  - Other clients' clocks expire harmlessly.
  - The clock stops and shows "waiting" while a barrier is pending.
- **Anything assuming at most two human turn actors?**
  - In combat code: no [O, xref of `IsLocalPlayerTeam`, `GetMachineID`, P1/P2 GUID literals, `RemotePlayers`, `NUM_CLIENTS`, and the barrier literal].
  - The remaining two-player assumptions are `IsLocalPlayerTeam` (N3), `GetMachineID` (N2), `GetSelectableTeamDefinitions` (N5), the M1 human-team lists (N4) and the cosmetic `RemotePlayers[0]` sites.
  - Lobby-side assumptions (`TeamGUID`, `CheckForGameStart`, `GetGameInfo.MaxPlayerCount = 2`) are out of this spec's scope.

---

## 6. AAR and mission results for players 3/4

- `Contract.CompleteContract(MissionResult, bool)` (called from `Contract.OnMissionEnd` on `MissionEndingMessage`) [O]:
  - **Player results:** mechs that are not enemies of `LocalPlayerTeam` and whose `TeamId == LocalPlayerTeam.GUID`. For slot 3 or 4 that is exactly its own lance.
  - **Opponent results:** mechs where `HostilityMatrix.IsEnemy(LocalPlayerTeam, mech.team)`, which means all AI mechs.
  - Allied humans' mechs appear in neither list.
  - Kill and salvage lists come from `AllEnemies`, which is keyed on `LocalPlayerTeamGuid`.
  - No support-team or controller logic is involved.
  - The `State`/`TheMissionResult` it records is the client's own result from §3.
- `AAR_SkirmishResult_Screen.InitializeSkirmishData` shows at most 4 player and 4 opponent widgets [O]. Players 3/4 see their own 4 mechs and the first 4 AI mechs.
- `AAR_MissionResultsHeader` reads `contract.TheMissionResult` [O]. Correct once §3 is patched.
- `AAR_SkirmishPlayerVsPlayer_Widget` [O]:
  - `SetupPlayer` shows the local handle and `HeraldryDefIdForPlayerSlot(slot)`, so slots 3/4 get Player2's icon.
  - `SetupOpponent` shows `RemotePlayers[0]`, an ally.
  - Recommended co-op postfixes: set the opponent to "Opposing Force" with `HeraldyrDef_SinglePlayerSkirmishPlayer2` (spec 05 H5). Optionally pick a player icon by slot.
  - Team values come from `CalculateTotalCostOfLance(PlayerUnitResults/OpponentUnitResults)` and are correct.

---

## 7. Patch list

| # | Target (signature) | Kind | Purpose | Tag |
|---|---|---|---|---|
| N1 | `EncounterLayerData.BuildItemRegistry(CombatGameState)` (public override) | Transpiler (§1.4) + helpers `CoopTeams.CreateSupportTeam(string, Color, string, bool, CombatGameState) : Team` and `CoopTeams.LinkSupportTeam(Team, Team)` | In co-op, P1Support/P2Support are plain `Team("Player 3"/"Player 4", color, guid, TeamController.Player1/Player2, true, combat)` with `FactionValue` = P1/P2 merc faction (optional heraldry override). Built in the vanilla position on every client. `SetSupportTeam` is skipped for non-`AITeam` | O mechanism / I runtime |
| N2 | `InvocationHandler.GetMachineID()` (public) | Postfix | P1Support → `P3TDG`, P2Support → `P4TDG` (removes `INVALID` collisions) | O |
| N3 | `CombatGameState.IsLocalPlayerTeam(TeamController)` (public) | Postfix, co-op | Player1 ↔ P1Support, Player2 ↔ P2Support: objective list plus the correct Victory gate | O |
| N4 | M1 `EncounterLayerData_OnActorDestroyed_Patch` (and `HumanSlots`) | Edit mod code | Defeat only when units of all four human GUIDs are dead | O |
| N5 | `EncounterLayerData.GetTeamDefinitionByGuid(string)` (public) | Postfix | Synthesize a `TeamDefinition` for the support GUIDs, which stops the NRE in `OnObjectiveSucceeded` | O |
| N6 | M1 `EncounterLayerData_AlwaysInit_Patch` | Edit mod code | Clone P1 spawner for slots 3/4 (`dafd0d98…`, `eb440f61…`, prefixes `c0000004`/`c0000005`, team = support GUID) when the contract has their units. **Add an overlap check** to `ChooseOffset` | O whitelist / I placement |
| N7 | `NetworkGameSession.TeamGUID` getter; `BattleTechServerInstance.CheckForGameStart` slot→team | Postfix / transpiler (lobby spec) | Slots 3/4 → support GUIDs, for both `LaunchContract` and contract lances | O |
| N8 | `AAR_SkirmishPlayerVsPlayer_Widget.SetupOpponent`/`SetupPlayer`, `CombatHUDOpforBreadcrumb.OnAddedToHierarchy` | Postfix/prefix | Cosmetic: no ally shown as opponent; slot-based icons | O |
| N9 (opt.) | `BuildItemRegistry` postfix: reorder `TurnDirector.TurnActors` | Postfix | Slot-order turns (1, 2, 3, 4) instead of (1, 3, 2, 4) | I |

No change is needed for: `TeamController` (no new value), `PlayerControlsTeam`/`LocalPlayerControlsTeam`, `CombatSelectionHandler`, `CombatHUD`, `CombatHUDMechwarriorTray`, camera, VO, fog/vision, `Contract.CompleteContract`, `MultiplayerGameVerification`, and the M1 barrier/`ReceivedStats` patches.
