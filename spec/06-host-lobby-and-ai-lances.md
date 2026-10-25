# 06 - Host-only co-op lobby, solo start, and AI lance generation (Milestone 1)

Status tags: **[O]** = observed in decompiled Assembly-CSharp (C# or IL) or in shipped data files. **[I]** = inferred, not verified at runtime.

Builds on spec 01 (network relay) and spec 02 (§1 lobby flow, §2.1 MP contract build, §2.4 SP skirmish, §5a patch points). This spec only covers: the server start gate, the solo-host lobby UI, generating AI lances on the host, difficulty levers, and hooks for an IMGUI overlay.

Milestone 1 decisions, repeated for reference:
- The co-op settings live on the host only: enabled, AI lance count (1–2), difficulty tier and lance budget.
- The host enters them in an IMGUI (`OnGUI`) overlay on the MP skirmish lobby.
- The host generates the AI lances and adds them to the Contract under TargetTeam `be77cadd-e245-4240-a93e-b99cc98902a5` or TargetsAllyTeam `31151ed6-cfc2-467e-98c4-9ae5bea784cf` before `Accept()`.
- The host may start alone.

Data used: `SA\data\pilot\*.json`, `SA\data\lance\*.json` and `SA\data\behaviorVariables\*.json`, copied to `C:\Temp\bt_data_copy\{pilot,lance,bv}`.

---

## 1. `BattleTechServerInstance.CheckForGameStart`

### 1.1 Signature and caller
- **[O]** `private void CheckForGameStart(float deltaTime)` is an instance method on `BattleTech.Network.Server.BattleTechServerInstance` (which implements `IGameServer`). It is hidebysig, has no overloads, and its code size is 0x236.
- **[O]** Its only caller is `public void Update(float deltaTime)` on the same class. `Update` runs it every frame while `_sessionManager != null`.
  - The call chain is `GameInstance.Update` → `ServerManager.Update(float)` → `IGameServer.Update`.
  - **This runs on the Unity main thread**, inside the host's game process, so the server code can safely touch `UnityGameInstance.BattleTechGame.DataManager` and Unity APIs.
  - `GetGameInfo` already reads `UnityGameInstance.BattleTechGame.ProfileManager` from the server side [O].
- **[O]** Private fields it uses:
  - `INetworkSessionManager _sessionManager`;
  - `bool gameStarted`;
  - `float remainingStartSeconds`, which starts at 5f;
  - `GameLobbyManager _lobbyManager`.

  Public property: `GameSessionState SessionState { get; protected set; }`.

### 1.2 Control-flow shape (paraphrased, not the body)
1. Take a snapshot of `_sessionManager.GetSessions()` into local 0 (`NetworkSession[]`).
2. The gate needs all three of the following to hold. If any fails, control jumps to the reset block (IL_022a), which sets `remainingStartSeconds = 5f` and returns:
   - `gameStarted` is false;
   - the session count is greater than 1;
   - every session's `ClientGameStatus == NetworkSessionStatus.LobbyReady`. This is checked through `Enumerable.All` with a cached lambda `<>c.<CheckForGameStart>b__30_0`.
3. Subtract deltaTime from `remainingStartSeconds`. If it is still greater than 0, return (IL_0235 is a plain `ret`).
4. Set `gameStarted = true` and call `_lobbyManager.SetLobbyType(LobbyId, (GameLobbyType)4 /*InGame*/)`.
5. Pick the encounter: the first `EncounterLayer_MDD` in `SessionState.LobbySettings.Map.Encounters` that has `ContractTypeValue.IsSkirmish`. If there is none, return. Note that `gameStarted` is already true at that point.
6. Build the Contract. IL_0115 calls `newobj Contract::.ctor(string mapName, string mapPath, string encounterLayerGuid, ContractTypeValue, GameInstance=null, ContractOverride=null, GameContext=null, bool fromSim=false, int difficulty=-1, int initialContractValue=0, int? playerOneMoraleOverride=null)`. This is the full 11-parameter constructor; the C# view hides the defaulted arguments. The result is local 2.
7. Set `contract.mapMood = LobbySettings.Mood.Name`, then call `contract.Lances.Clear("")`.
8. For each session from `GetSessionsOfType(NetworkSessionType.Player /*0*/)`, choose a team GUID: slot 1 gives P1 `bf40fd39…` and any other slot gives P2 `757173dd…`. Each `SpawnableUnit` in `PlayerLance` is then added with `contract.Lances.AddUnit(new SpawnableUnit(teamGuid, unit))`.
9. **IL_01cc–IL_01ce:** `ldloc.2; ldc.i4.0; callvirt instance void BattleTech.Contract::Accept(bool)`. This is the only `Accept` call in the method.
10. For every session, send `GameContractNetworkMessage{ContractType = StartGame (0), Contract, Settings = SessionState.LobbySettings}`.

### 1.3 IL shape of the `sessions.Length > 1` test (transpiler target) [O]
```
IL_000c: ldarg.0
IL_000d: ldfld     bool BattleTechServerInstance::gameStarted
IL_0012: brtrue    IL_022a          // long form
IL_0017: ldloc.0                    // NetworkSession[] sessions
IL_0018: ldlen
IL_0019: conv.i4
IL_001a: ldc.i4.1                   // <-- the constant
IL_001b: ble       IL_022a          // long form 'ble' (signed <=) → reset path
IL_0020: ldloc.0                    // start of the All(LobbyReady) test
```
- The comparison is compiled as `length <= 1 → skip`. The constant is the short-form `ldc.i4.1`, and the branch is the **long** `ble`, not `ble.s`.
- A robust matcher is the sequence `ldlen`, `conv.i4`, `ldc.i4.1`, `ble`/`ble.s`. It is the first `ldlen` in the method. The other `ldlen`s are the `for` loop bounds near IL_01c8 and IL_0225, each followed by `conv.i4; blt.s`.
- **[I]** Harmony 1.2 normally exposes the original opcodes. To be safe, match `OpCodes.Ble` or `OpCodes.Ble_S`, and `OpCodes.Ldc_I4_1`, or `Ldc_I4` / `Ldc_I4_S` with operand 1.
- Recommended rewrite: replace the `ldc.i4.1` with `call int32 CoopGate::SessionCountMustExceed()`. That static method returns 0 when co-op is enabled and the local machine is the host, and 1 otherwise, so vanilla PvP is unchanged.
  - The rest of the gate needs no change. `All(LobbyReady)` over a one-element array works for a solo host.
  - **[O]** A transpiler is the only clean option, because the gate is inline. A Prefix that re-implements the method would have to duplicate the whole contract build.

### 1.4 Where to inject AI units
Recommended: a **flag-guarded Prefix on `Contract.Accept`**.
- **[O]** The target is `public void Accept(bool force = false)` on `BattleTech.Contract`. It has 10 call sites in the assembly, including the SP skirmish `LaunchMap`, `SkirmishMenu`, `ArenaLobby`, the simgame `StartContract`/`NegotiateContract`, `ContractGenerator.Generate` and `CheckForGameStart`. A guard is therefore mandatory.
- Patches:
  - `[HarmonyPatch(typeof(BattleTechServerInstance), "CheckForGameStart")]` gets a Prefix `static void Prefix(BattleTechServerInstance __instance)` that sets `CoopInjector.Armed = CoopSettings.Enabled`, and a Postfix that sets `Armed = false`.
  - **[I]** Harmony 1.2 has no Finalizer, so `Armed` would stay set if the method threw. The Accept prefix must therefore **disarm itself on first use** (a one-shot).
  - `[HarmonyPatch(typeof(Contract), "Accept")]` gets a Prefix `static void Prefix(Contract __instance)`. When `Armed` is set, it clears the flag and then calls `__instance.Lances.AddUnit(unit)` for each generated AI `SpawnableUnit`.
- Why this point works:
  - It runs after the human lances are copied and before `Accept` checks `IsValid`.
  - `IsValid` needs a non-empty `encounterObjectGuid` and `mapPath`, plus `Lances.LanceValid`, which requires every unit to have a non-empty `UnitId` and `PilotId` (`CanLoad()`).
  - It also runs before the contract is serialized into StartGame.
- **[O]** The units reach every client because the networked `LanceConfiguration.lanceConfigurations` is `Dictionary<string, List<SpawnableUnit>>`. A `SpawnableUnit` serializes these fields for **Networking**:
  - `UnitJson` and `PilotJson`, the full MechDef and PilotDef JSON;
  - `TeamDefinitionGuid`, `UnitId`, `PilotId` and `unitType`.

  The networking copy constructor calls `FromJSON()`, so **a modified or cloned PilotDef or MechDef travels intact to guests**, as long as the unit was built from def objects. That is what makes pilot-skill difficulty network-safe (§4).
- Alternative: a transpiler that inserts `ldloc.2; call CoopInjector.AddAiUnits(Contract)` just before the `ldloc.2` at IL_01cc. It is equivalent and needs no flag, but it is more brittle.
- Out of scope here but required: the AI units need a spawner for TargetTeam. See spec 02 §3, option (b): retarget `Player2LanceSpawner` to TargetTeam, identically on every client. Without that, Target units have nowhere to spawn.

### 1.5 Can the server reach the host's lobby state? Yes, in the same process [O]
- `NetworkGameInstance.StartServer` creates the server through `UnityGameInstance.BattleTechGame.NetworkServerManager.CreateOrGetServer(config, settings)`, in the host's own process. It then sets `State = NetworkGameInstanceState.Server` and connects to the server as a client.
- From the client side: `UnityGameInstance.BattleTechGame.NetworkGameInstance.GameServer` (an `IGameServer`, actually a `BattleTechServerInstance`) and `.State`.
- From the server side: there is no reference back to the UI. **[I]** Use a mod-owned static settings object, for example `CoopSettings { bool Enabled; int AiLanceCount; Tier Difficulty; int BudgetCBills; List<SpawnableUnit> PendingAiUnits }`. The IMGUI overlay writes it, and the Accept prefix reads it. No networking is needed, because only the host's server builds the contract.
- `BattleTechServerInstance.SessionState.LobbySettings` (`MultiplayerLobbySettings`) is the server's copy of map, mood and `MaxLanceSize`, and can serve as the default budget.

### 1.6 Side issues
- **[O]** `NetworkServerAuthentication.HandleApprovalRequest` admits a second player whenever the session count is below 2. It never checks `gameStarted`.
  - **[I]** After a solo start, a direct-IP joiner could still be admitted. Add a Prefix there that rejects when `gameStarted` is true, by reading the private field through `Traverse`. Matchmaking already lists the lobby as `InGame`.
- **[O]** The server starts the countdown as soon as every status is `LobbyReady`. It does not wait for `PlayerLance` to arrive.
  - When the host readies with an empty lance, the server sends a `LanceUpdate` request and the client replies through loopback.
  - **[I]** The 5-second countdown hides that delay, and the solo case is no worse than vanilla.

---

## 2. Solo host: lobby UI and readiness

### 2.1 What already works [O]
- After **Create Game**, `StartServer` sets the state to `SkirmishLobbyState.WaitingForOpponent`.
  - In `ReceiveButtonPress("Bottom Button")`, the `WaitingForOpponent` and `HaveOpponent` cases are the same branch.
  - So once `dataLoaded` is true, a solo host can **already press READY**: the button is enabled by `LoadComplete`, `OnLastUsedRefreshed` and `OnLanceValueUpdate` (when the lance is valid).
- The press does this:
  - sets the button to Unavailable;
  - calls `SendLobbyReadyStatus(!session.Player.IsReady)` and `_lancePreview.LockMenu`;
  - calls `SaveLastUsedLance`, `RefreshReadyStatuses` and `RefreshLobbyStatusMessage`.
- The server echoes the command. `OnPlayerLobbyReady` then re-enables the button for the local player's own message.
- `RefreshReadyStatuses` shows host READY/UNREADY and locks match settings through `SetMatchEditable(!IsHostReady())`.

**So the only hard blocker is the server gate (§1.3).** Everything below is UI feedback, so the host sees the countdown.

### 2.2 What shows the wrong thing [O]
- `RefreshLobbyStatusMessage()` (public) returns early with **"WAITING FOR OPPONENT"** whenever `_lobbyState == WaitingForOpponent`.
- Otherwise it shows "WAITING FOR ALL READY" unless both `session.IsHostReady()` and `session.IsGuestReady(0)` hold. When they hold, it shows the "GAME STARTING IN: n SECOND(S)" countdown, computed from `MultiplayerLobbyState.PlayersReadiedOn`, 5 s down to 0.
- `protected override void Update()` calls `RefreshLobbyStatusMessage()` every frame **only while** `IsHostReady() && IsGuestReady(0)`.
- `OnPlayerLobbyReady` (private) sets `PlayersReadiedOn = UtcNow` only when both are ready.
- `RefreshReadyStatuses()` also sets `PlayersReadiedOn` when both are ready and `_state.Opponent == null`.
- The header shows the guest slot as "AWAITING OPPONENT" (`AWAITING_OPPONENT_LABEL`).
- `NetworkGameSession.IsGuestReady(int? index = 0)` (public, `BattleTech.Network.Models`) returns false when no non-host player exists. `IsHostReady()` checks the first player in `AllPlayers` with `IsHost` set.
  - **[O]** The only callers of either method are the `MultiplayerSkirmishLobby` methods `RefreshReadyStatuses`, `RefreshLobbyStatusMessage`, `Update`, `OnPlayerLobbyReady` and `OnLobbySettingsUpdate`. Patching them affects only the lobby.

### 2.3 Patches (minimal) [I]
1. Postfix on `NetworkGameSession.IsGuestReady`: `static void Postfix(NetworkGameSession __instance, ref bool __result)`.
   - When `CoopSettings.Enabled` is set, the local instance is the server (`NetworkGameInstance.State == NetworkGameInstanceState.Server`), and no player in `AllPlayers` is a non-host, set `__result = true`. A solo host then counts as "all ready".
   - Effect: `OnPlayerLobbyReady` stamps `PlayersReadiedOn`, and `Update` keeps the countdown text refreshing.
   - Side effect: `RefreshReadyStatuses` re-stamps `PlayersReadiedOn` on each lobby event, while `Opponent == null` and the host is ready. That is harmless.
2. Prefix on `MultiplayerSkirmishLobby.RefreshLobbyStatusMessage()`: `static bool Prefix(MultiplayerSkirmishLobby __instance)`.
   - When the solo co-op condition holds and `__instance.LobbyState == WaitingForOpponent`:
     - if the host is not ready, show something like "CO-OP: READY WHEN YOU ARE";
     - if the host is ready, show the countdown from `PlayersReadiedOn`.
   - Write the text through the private field `_lobbyConfigurationPanel` (`SkirmishLobbyConfigurationPanel.SetLobbyStatusText(string)`) and return false. Otherwise return true.
   - This only gets past the early return. The server keeps its own 5 s timer, so the display is approximate.
3. Optional cosmetic: a Postfix on `MultiplayerSkirmishLobby.RefreshPlayerNames()` that calls `_lobbyHeader.SetGuest("AI: 2 lances (Veteran)", null)` while `_state.Opponent == null` and co-op is on. `SkirmishLobbyHeader` has public `SetGuest(string guestName, string heraldryId)`, `SetGuestStatus(string)` and `SetGuestWaiting(bool)`.
4. When a guest joins, `OnPlayerJoined` sets `HaveOpponent`. Vanilla logic (both ready) applies again, and the patch from item 1 turns itself off because a non-host player now exists.

---

## 3. Generating AI lances

### 3.1 How the "Random" / "Unknown Enemy Forces" lance works [O]
- The control is `LancePreviewPanel` (`BattleTech.UI`). `public static readonly LanceDef RANDOM_LANCE` has id `"RANDOMLANCE"` and is inserted at index 0 of `allLanceDefs`.
  - `allLanceDefs` holds the custom lances that pass the filters, then the stock lances from `SetData`, then an optional "LASTLANCE".
  - The random label text comes from the `randomText` argument of `SetData`. SP passes "Unknown Enemy Forces" for the opponent panel; MP passes "Random Lance".
- `private void SetRandomLance()`:
  1. It draws indices uniformly with `UnityEngine.Random.Range` until it finds one that is not the RANDOM entry, not already used, and passes `MechValidationRules.LanceWithinBracket(lanceDef, maxLanceValue)`. A rejected index is remembered. When everything has been rejected, it resets once, then picks without constraints and logs an error.
  2. It calls `SetLance(idx)` and shows the "???" value overlay.
- `public static bool LanceWithinBracket(LanceDef lance, int maxCBills)` is **tag-based and exact**. It is not a cost sum:

  | MaxCBills | Accepted lance tag |
  |---|---|
  | 15000000 | `lance_bracket_low` |
  | 20000000 | `lance_bracket_med` |
  | 25000000 | `lance_bracket_high` |
  | 999999999 | any lance |
  | any other value | none |

- `private void SetLance(int idx)` works through the lance's units (`LanceDef.Unit[] LanceUnits`):
  - mech: `GetMechDef(unit.unitId, unit.unitSimGameID)`, matched on `Description.Id` and, when `unitSimGameID` is set, on `GUID`;
  - pilot: `GetPilotDef(unit.pilotId)`, or `allPilotDefs[(i+1) % Count]` when `pilotId` is empty;
  - a slot is skipped when its pilot is already used in this lance, and at most `maxUnits` (4) slots are filled.
- `public LanceConfiguration GetLanceConfiguration()` gives one `AddUnit(playerGUID, mechDef, pilotDef)` per filled slot.
- Shipped data [O]: there are **21** stock skirmish lances (`lance_release` + `lance_bracket_skirmish`), 7 each for low, med and high. All 84 units are `Mech` with an explicit `pilotId`, and every one is a `pilot_kbeta_*` pilot.
  - Example: `lancedef_arena_heavy_assault`, Cost 24,780,000 (high), with LCT-1V, COM-2D, TDR-5S and KGC-0000.
  - DLC content packs may add more lances [I].

### 3.2 Collections and their load state in the MP lobby [O]
- `MultiplayerSkirmishLobby.Init()` (public override) calls `_dataManager.CreateLoadRequest(LoadComplete)` and then `AddAllOfTypeLoadRequest<T>(BattleTechResourceType.{PilotDef, LanceDef, MechDef}, callback, false)` and `ProcessRequests()`.
  - `LoadRequest.AddAllOfTypeLoadRequest<TDef>(BattleTechResourceType, Action<string,TDef>, bool? filterByOwnerShip = false)` requests **every** manifest entry of that type (`ResourceLocator.AllEntriesOfResource`). So **all** PilotDefs, LanceDefs and MechDefs, including the career NPC pilots, end up in the DataManager. The callbacks only decide what goes into the lobby's private lists.
  - **[I]** The defs then stay in the stores.
- The lobby's private lists:
  - `List<PilotDef> pilotList` holds pilots passing `MechValidationRules.PilotIsValidForSkirmish`, which requires the tag `pilot_release_skirmish`. That is the 12 `pilot_kbeta_*` pilots.
  - `List<LanceDef> lanceList` holds lances passing `LanceIsValidForSkirmish(def, requireFullLance:false, includeCustomLances:false)`. That needs the tags `lance_release` and `lance_bracket_skirmish`, and must not have `lance_type_custom`.
  - `List<MechDef> stockMechs` and `Dictionary<string,MechDef> stockMechDict` hold mechs that were `Refresh()`ed, pass `MechIsValidForSkirmish(def, includeCustomMechs:false)` (tag `unit_release`, not `BLACKLISTED`, not `unit_custom`), and are owned (`_dataManager.ContentPackIndex.IsResourceOwned(id)`).
  - `Dictionary<int, List<LanceDef>> lanceGroupList` is keyed by `MaxCBills` and filled in `PopulateLanceLists()` by `LanceTags.ContainsAny(MechValidationRules.GetTagsForCBillValue(maxCB))`.
- `bool dataLoaded` becomes true in `LoadComplete(LoadRequest)` (private).
- DataManager stores [O]: `IDataItemStore<string, MechDef> MechDefs`, `IDataItemStore<string, PilotDef> PilotDefs` and `IDataItemStore<string, LanceDef> LanceDefs`.
  - The `IDataItemStore<K,T>` interface (HBS.Data) is `IEnumerable<KeyValuePair<K,T>>`, with `Count`, `Keys`, `Get`, `TryGet`, `Exists` and `GetOrCreate`.

### 3.3 APIs for building units [O]
`BattleTech.LanceConfiguration`:
- `public void AddUnit(string teamDefinitionGuid, string mechId, string pilotId, UnitType unitType)`. This one carries ids only and has **no JSON**, so the receiver must rehydrate it from its own DataManager.
- `public void AddUnit(string teamDefinitionGuid, PilotableActorDef unitDef, PilotDef pilot)`. This one builds a `SpawnableUnit(guid, def, pilot)`, which calls `Init` and then `StoreJSON`. **Use this one.**
- `public void AddUnit(SpawnableUnit unit)` and `public void AddUnits(IEnumerable<SpawnableUnit> units)`.
- Also: `public bool RemoveUnit(string teamDefinitionGuid, SpawnableUnit toRemove)` and `public void Clear(string teamDefinition = "")`.
- Also: `public SpawnableUnit[] GetLanceUnits(string teamDefinition = "")`, `public int LanceCount(string teamDefinition = "")` and `public int GetLanceValueByTeam(string teamID)`.
- Properties: `LanceValid`, `LanceValue` (sum of `SpawnableUnit.Value`) and `Lances` (the dictionary).

`BattleTech.SpawnableUnit` constructors (all public except the protected parameterless one):
- `(string teamDefinitionGuid, string unitId, string pilotId, UnitType unitType)`: ids only;
- `(string teamDefinitionGuid, SpawnableUnit unit)`: re-teams a copy and calls `FromJSON()`. This is the one the server uses;
- `(SpawnableUnit unit)`: a plain copy;
- `(string teamDefinitionsGuid, PilotableActorDef unitDef, PilotDef pilotDef)`: calls `SetTypeAndID`, then `Init(def, pilot)`, then `StoreJSON`;
- `(string teamDefinitionsGuid, string unitId, UnitType unitType, PilotDef pilotDef)`.

`SpawnableUnit.Value` is `MechDef.BattleValue`, from `PilotableActorDef.BattleValue`.

### 3.4 Budget and cost [O]
- `MultiplayerMenuOptions.LanceSizeDefDefaultDefinitions` (public static, **returns a fresh copy** each call) gives:

  | Name | DisplayName | MaxCBills |
  |---|---|---|
  | Clash | "Clash (15M)" | 15,000,000 |
  | Battle | "Battle (20M)" | 20,000,000 |
  | War | "War (25M)" | 25,000,000 |
  | Unlimited | "Unlimited" | 999,999,999 |

  `GetLanceSizeIndexByCBill(int)` gives the index for an amount. `LanceSizeDef` has `public string DisplayName`, `Name { get; set; }` and `MaxCBills { get; set; }`, plus the constructor `LanceSizeDef(string name, string displayName, int maxCbills)`.
- Mech cost:
  - `MechDef.RefreshBattleValue()` computes `MechStatisticsRules.CalculateCBillValue` and **writes the result into `Description.Cost`**.
  - `MechDef.Refresh()` calls it once the refresh completes. After a refresh, `Description.Cost == BattleValue`.
- The panel's displayed lance value sums the mechs' `Description.Cost` (`RefreshLanceValue`). Its validity check needs at most 4 units, at least 1 unit, and `currentLanceValue <= maxLanceValue`.
- The MP lobby's `IsLanceValid` uses `GetLanceValueByTeam`, which sums `BattleValue`, with a **strict** `< maxCBills`.
- `LanceDef.Description.Cost` is a value precomputed in the data. `MechValidationRules.GetLanceBracketTag(int)` maps a cost to its tag: ≤15M low, ≤20M med, ≤25M high, otherwise unlimited.

### 3.5 Recommended generator (host, at Ready or inside the Accept prefix) [I]
1. Budget: use `CoopSettings.BudgetCBills`, which defaults to `SessionState.LobbySettings.MaxLanceSize.MaxCBills`. The overlay offers the four `LanceSizeDefDefaultDefinitions`.
2. Candidates: from `DataManager.LanceDefs`, keep the defs that pass `LanceIsValidForSkirmish(d, false, false)`, `LanceHasStockMechs(d)` and `LanceWithinBracket(d, budget)`. Every unit's `unitId` must also resolve in `DataManager.MechDefs`, pass `MechIsValidForSkirmish(m, false)` and be `ContentPackIndex.IsResourceOwned`.
   - **[I]** Guests may lack a DLC mech's assets, so stay with base-game mechs or check ownership on both sides.
   - These conditions give the same set as the lobby's `lanceList`. You can also read the lobby's private `lanceList` and `stockMechDict` with `AccessTools.Field`.
3. Pick `AiLanceCount` distinct lances, uniformly at random. For each unit, call `mech.Refresh()` if needed, get a pilot from the difficulty pool (§4), and then call `new SpawnableUnit(teamGuid, mechDef, pilotDefClone)`. Use TargetTeam for lance 1 and TargetsAllyTeam for lance 2.
   - Keep at most 4 units per lance, which is the spawn-point count.
4. As an alternative to fixed LanceDefs, a greedy or random fill from `stockMechs` with `sum(Description.Cost) <= budget` gives more variety. The LanceDef route matches what SP's "Unknown Enemy Forces" does.
5. Generate on the host only, on the main thread. Do not use `BattleTechResourceLoader.LoadDefFromId` (used by `LanceTonnageWithinRange`) in a hot path.

---

## 4. Difficulty levers

### 4.1 PilotDef skill members [O] (`BattleTech.PilotDef`)
- `int BaseGunnery`, `BonusGunnery`, `BasePiloting`, `BonusPiloting`, `BaseGuts`, `BonusGuts`, `BaseTactics` and `BonusTactics` are all `{ get; private set; }`.
- `SkillGunnery`, `SkillPiloting`, `SkillGuts` and `SkillTactics` are the computed base + bonus. There is also `Level` and `IsElite` (at least two skills at 10).
- Mutators: `public void AddBaseSkill(SkillType type, int value)` and `public void AddSkill(SkillType type, int value)` (bonus). `SkillType` has Gunnery, Piloting, Guts and Tactics. Read with `public int GetBaseSkill(SkillType)`.
- `AIPersonality AIPersonality { get; private set; }` has the values Undefined, Disciplined, Aggressive and QAPersonality. `List<string> abilityDefNames` lists the abilities, and `TagSet PilotTags`.
- Cloning, without touching the DataManager instance:
  - `new PilotDef(PilotDef other, int spentXP, int unspentXP, int injuries, bool lethalInjuries, int lifetimeInjuries, int mechKills, int otherKills, TagSet tags)` copies skills, abilities, personality and portrait;
  - or `var p = new PilotDef(); p.FromJSON(src.ToJSON());`.
- **[O]** Abilities and traits are listed explicitly per def, for example `TraitDefWeaponHit1..8` for Gunnery 8. **[I]** Raising a skill number does not add the matching traits. Prefer **choosing existing pilot defs** over editing skills.

### 4.2 What pilots exist [O]
- The 12 skirmish pilots, `pilot_kbeta_*` with the tag `pilot_release_skirmish`, **all sum to 19**. Examples are apex 8/3/6/2 and arclight 3/6/2/8. **There is no skill spread to choose from**: SP skirmish has no difficulty because of this.
- The career NPC ladder is in the base game and is loaded into `DataManager.PilotDefs` by the lobby's load-all request. Its tags are `pilot_npc_dynamic` and `pilot_npc_d{N}`. Skills below are G/P/Gu/T:

  | Tier tag | Defs (not BLACKLISTED, not turret) | Typical skills | Abilities |
  |---|---|---|---|
  | d1–d2 | recruit only | 1–3 | 0 |
  | d3 | defender, gunner, pilot, tactician | 5/2/2/2-style | 1–3 |
  | d4 | same 4 roles | 5/3/3/2-style | 1–3 |
  | d5 | same 4 roles | 6/4/3/3-style | 2–4 |
  | d6 | same 4 roles | 7/4/4/4-style | 4–7 |
  | d7 | 16 roles (brawler, flanker, …) | 8–9 peak, 4–5 others | 5–11 |
  | d8 | 12 roles | 8 peak, 5–6 others | 9–12 |
  | d9 | 12 roles | 9 peak, 5–7 others | 11–14 |
  | d10 | 12 roles | 10 peak, 6–8 others | 9–17 |

  - Skip ids that contain `_BL_`, carry `BLACKLISTED`, or have `pilot_turret_*` tags.
  - All of them have `AIPersonality` Undefined.
  - `pilot_defaultAITest` (Aggressive) and `pilot_defaultAITest_2` (Disciplined) are BLACKLISTED samples.

### 4.3 How the AI reads its personality and behaviour variables [O]
- `BehaviorTree.GetBehaviorVariableValue(BehaviorVariableName)` (internal) resolves a variable in this order:
  1. `unitBehaviorVariables` (per unit);
  2. the **pilot personality scope**, `BehaviorVariableScopeManager.GetScopeForAIPersonality(pilot.pilotDef.AIPersonality)`, with the current mood;
  3. `unit.lance.BehaviorVariables`;
  4. `unit.team.BehaviorVariables`;
  5. the role scope;
  6. `skill_reckless`, when the unit can move after shooting;
  7. the global scope, with mood;
  8. the default.
- Scopes come from `SA\data\behaviorVariables\*.json`: `global`, `global_def`, `global_sensorlock`, `global_ruthless`, `role_*`, `faction_*`, `personality_{disciplined,aggressive,qapersonality}[_def]` and `skill_reckless[_def]`.
  - Aggressive and Disciplined differ in the weights that matter. Examples: `Float_PreferHigherExpectedDamageToHostileFactorWeight` is 1.0 against 0.5, `Float_PreferAttackFromBehindHostileFactorWeight` is 0.0 against -1.0, and `Float_PreferLowerMovementFactorWeight` is -0.5 against -1.
- `AIMood` has the values Undefined, Defensive, Aggressive, SensorLocking and Ruthless. It is **set dynamically** by `SetMoodNode` inside the trees: `CoreAI_BT` sets Ruthless, SensorLocking, Aggressive and Defensive. The public field is `BehaviorTree.mood`. A static mood override would be overwritten each activation, so it is **not a usable lever**.
- `BehaviorVariableScope.SetVariable(BehaviorVariableName, BehaviorVariableValue)` is public, and `BehaviorVariableValue` has float, int, bool and string constructors. That allows team- or unit-level overrides at combat start, on the host only, because only the host thinks (spec 02 §2.5).
  - Note that the personality scope **outranks** team variables when the pilot's personality is not Undefined.

### 4.4 Recommended Milestone 1 tiers [I]
Choose distinct pilots per lance from the pool, in the order the data lists them, randomly without repeats. If a pool is exhausted, allow repeats across lances, never within one lance.

| Tier | Pilot pool (DataManager.PilotDefs filter) | Extra |
|---|---|---|
| 1 Green | tags `pilot_npc_d3` or `pilot_npc_d4` (8 defs) | clone with `AIPersonality = Disciplined` (optional) |
| 2 Regular | the LanceDef's own `pilot_kbeta_*` pilot (vanilla SP baseline, sum 19, about d6) | none |
| 3 Veteran | `pilot_npc_d7` or `pilot_npc_d8`, without BL or turret (28 defs) | none |
| 4 Elite | `pilot_npc_d9` or `pilot_npc_d10`, without BL (24 defs) | clone with `AIPersonality = Aggressive` (optional) |

- Implementation:
  - Filter with `pilotDef.PilotTags.Contains("pilot_npc_d8")` and `!PilotTags.Contains("BLACKLISTED")`, and match `"pilot_turret"` by prefix.
  - Clone with the copy constructor. Set the personality through `AccessTools.Property(typeof(PilotDef), "AIPersonality").SetValue(clone, AIPersonality.Aggressive, null)`.
  - Build the unit with `new SpawnableUnit(guid, mechDef, clone)` so the clone's JSON is what travels.
- Optional later lever: in a combat-start hook on the host, set team-level variables on the Target `AITeam.BehaviorVariables`, for example `Float_PreferredTargetToHitThreshold` lower for Elite. This is only effective when the pilot personality is Undefined, because of the lookup order.
- Not recommended for Milestone 1: changing skills with `AddBaseSkill`, because traits would not match, or overriding mood.
- **[I]** Pilots' abilities and portraits are dependencies resolved at combat load. NPC pilots have voice and portrait data meant for AI use, and that is acceptable for opponents.

---

## 5. Lobby UI hooks for the IMGUI overlay and telling the guest

### 5.1 `MultiplayerSkirmishLobby` lifecycle (`BattleTech.UI`, prefab `uixPrfScrn_skirmish_lobby-screen`, base `MultiplayerUIModule : UIModule : MonoBehaviour`) [O]
- The class defines **no** `OnEnable`, `OnDisable`, `Awake` or `Close`, and neither does `UIModule`. The usable points are:
  - `public override void Init()`: runs each time the screen is created or reused through `UIManager.GetOrCreateUIModule<MultiplayerSkirmishLobby>()`, from `GameBrowser` for "create" and for "join". It sets `LobbyNotLive` and starts the def load.
  - `public void JoinLobby(NetworkGameInfo gameInfo)`: the **guest** path, called right after `Init`. It sets `HaveOpponent` and makes the config read-only.
  - `private void StartServer(bool localOnly)`: the **host** path. It ends in `SetState(WaitingForOpponent)`.
  - `private void SetState(SkirmishLobbyState value)`: every state change.
  - `public override void OnPooled()`: the screen leaves. `LeaveLobby()` calls `Pool()`, which calls `UIManager.RemoveModule`, which calls `OnPooled`. Combat launch and disconnect also pool it [I].
  - `protected override void Update()`, `public override void ReceiveButtonPress(string button)` ("Bottom Button" or "Back") and `public override bool HandleEscapeKeypress()`.
  - Message handlers (all private): `OnPlayerJoined`, `OnPlayerLobbyReady`, `OnLobbySettingsUpdate`, `OnUserDisconnected`, `OnNetworkEvent` and `LoadComplete(LoadRequest)`.
  - `UIModule.Visible` (public bool) reports whether `representation.activeInHierarchy`.
- Overlay recommendation [I]:
  - Harmony cannot add a Unity message method to an existing type. Instead, write a mod MonoBehaviour `CoopLobbyOverlay` that has `OnGUI`.
  - In a Postfix on `Init`, get it or add it on `__instance.gameObject` and store `__instance` in it.
  - In a Postfix on `OnPooled`, clear the reference.
  - In `OnGUI`, draw only when the reference is set, `lobby.Visible` is true, and `lobby.gameObject.activeInHierarchy` is true.
  - A pooled module is deactivated, which also stops `OnGUI` [I].
- Host or guest, and the state:
  - `public SkirmishLobbyState LobbyState { get; set; }` returns `LobbyNotLive`, `WaitingForOpponent` or `HaveOpponent`.
  - The private field `MultiplayerLobbyState _state` has public `bool IsHost()` (ActiveSession ID == HostPlayerId), `NetworkPlayerInfo Host`, `Opponent` (null means no guest), `MultiplayerLobbySettings LobbySettings` and `DateTime PlayersReadiedOn`.
  - The process-wide check is `UnityGameInstance.BattleTechGame.NetworkGameInstance.State == NetworkGameInstanceState.Server`, which `LeaveLobby` itself uses.
  - `NetworkGameInstance.ActiveSession` (`NetworkGameSession`) has `IsHost`, `PlayerSlot`, `Player.IsReady`, `RemotePlayers`, `IsHostReady()` and `IsGuestReady(int? index = 0)`.
- Edit rules for the overlay:
  - Editable in `LobbyNotLive`, by whoever is creating; a guest never sees this state for long, because `JoinLobby` follows `Init` immediately.
  - Also editable while `_state.IsHost()` and not `ActiveSession.IsHostReady()`, which mirrors `SetMatchEditable(!IsHostReady())`.
  - Read-only, or hidden, for guests.
- The private field `bool dataLoaded` gates generation and preview until defs are loaded.

### 5.2 Telling the guest that co-op is on
Options:
1. **Lobby chat line. Recommended for Milestone 1 (simplest) [O mechanics / I usage].**
   - Publish `new ChatMessage(callsign, "CO-OP vs AI: 2 lances, Veteran, 20M")` with `localOrigin` true (the default) on `UnityGameInstance.BattleTechGame.MessageCenter`. The constructor is `ChatMessage(string sender, string message, bool localOrigin = true)`, and `LocalOnly` must be false.
   - Delivery path:
     1. The client `Network.Client.ChatMessageHandler` subscribes to `OnChatMessage` and sends a `ChatNetworkMessage`.
     2. The server `ChatMessageHandler` passes it through `BattleTechAPI.SiftAPI.Sift`, then **broadcasts to all sessions**, sender included.
     3. Each client republishes it with `localOrigin:false`, and `LobbyChatModule.OnChatMessage` shows it. That module ignores `LocalOrigin` messages, so the host sees its own echo.
   - When to send: on the host's `PlayerJoined` (a Postfix on `OnPlayerJoined` when `_state.IsHost()`, perhaps delayed about 1 s), and whenever co-op settings change while a guest is present.
   - **[I]** Sift may redact profanity only. Its behaviour in offline LAN lobbies is unverified.
2. **Lobby-name tag.** A Postfix on `public MultiplayerLobbySettings GetLobbySettings()` would append a suffix such as " (CO-OP)" to `LobbyName`.
   - It is visible in the server browser before joining, and it syncs through the normal GameUpdate.
   - Drawbacks:
     - It must be idempotent, because `UpdateWithSettings` writes the name back into the field.
     - `[ ] < >` and control characters are banned by `SkirmishLobbyConfigurationPanel.bannedChars`.
     - The name is fixed once the lobby is live (`SetLobbyEditable(false)`).
     - Online, it goes through the Sift name check.

     That makes it good for an on/off flag, poor for details.
3. **`NetMessageCenterMessage` relay.** The server's `MessageCenterMessageHandler` forwards any `NetMessageCenterMessage{MessageCenterMessage Message}` to every other session [O]. This needs a custom serializable `MessageCenterMessage` type and enum value, which is too heavy for Milestone 1.

Recommendation: use option 1 for the human-readable notice, and add option 2's " (CO-OP)" suffix if browser visibility is wanted. Guests need no machine-readable co-op state in Milestone 1, because AI units arrive inside the StartGame Contract (`UnitJson`/`PilotJson`).

---

## 6. Hook summary (Harmony 1.2)

| # | Target | Kind | Purpose |
|---|---|---|---|
| H1 | `BattleTechServerInstance.CheckForGameStart(float)` (private) | Transpiler: `ldc.i4.1` before `ble IL_022a` → `call CoopGate.SessionCountMustExceed()` | solo start |
| H2 | same | Prefix (arm) / Postfix (disarm) | scope the Accept hook |
| H3 | `Contract.Accept(bool force = false)` (public) | Prefix `(Contract __instance)`: if armed, disarm and `Lances.AddUnit(SpawnableUnit)` for each AI unit | inject AI |
| H4 | `NetworkGameSession.IsGuestReady(int? index = 0)` | Postfix `ref bool __result` (solo co-op host) | countdown UI |
| H5 | `MultiplayerSkirmishLobby.RefreshLobbyStatusMessage()` | Prefix returns bool | skip "WAITING FOR OPPONENT" |
| H6 | `MultiplayerSkirmishLobby.Init()` / `OnPooled()` | Postfix | attach or detach the IMGUI overlay |
| H7 | `MultiplayerSkirmishLobby.OnPlayerJoined(MessageCenterMessage)` (private) | Postfix | host publishes the co-op ChatMessage |
| H8 | `NetworkServerAuthentication.HandleApprovalRequest` | Prefix | reject joiners after `gameStarted` (optional) |
| (dep) | spawner retarget, AI authority, hostility | see spec 02 §3/§4/§5c and spec 03 | needed for the match to be playable |
