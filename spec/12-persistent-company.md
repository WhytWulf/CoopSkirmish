# 12 – Persistent per-player company across co-op MP matches

Status: analysis spec (clean-room). This describes behaviour in prose. Type and member names, signatures, constants and JSON field names are given so the implementation half can write Harmony patches and its own economy code. No decompiled bodies are reproduced.

Evidence tags:
- **[O]** observed directly in decompiled code (`reference/types/`), or in shipped data (`reference/data/simGameConstants/SimGameConstants.json`, `constants/DifficultySettings.json`, `shops/`, `itemCollections/`, `starsystem/`, `shipUpgrades/`, `enums/ContractType.json`, `mech/`, `pilot/`, `abilities/`).
- **[I]** inferred. Not verified at runtime.
- **[?]** open question. Needs a runtime test or more analysis.

Sources read: `UI.MultiplayerSkirmishLobby`, `UI.LancePreviewPanel`, `LanceConfiguration`, `SpawnableUnit`, `Contract` (`Begin`, `BeginRequestResources`, `RequestDependencies`, `StartProgress`, `CompleteContract`, `FinalizeKilledMechWarriors`, `GenerateSalvage`, `FinalizeSalvage`, `AddMechComponentToSalvage`, `CreateMechPart`, `SetupContext`, `SetNegotiatedValues`), `UnitSpawnPointGameLogic`, `Network.Client.NetworkGameInterface.SendLance`, `Network.Client/Server.GameContractMessageHandler`, `Network.Client.GameCommandMessageHandler`, `MechDef`, `PilotableActorDef`, `ActorDef`, `LocationLoadoutDef`, `BaseComponentRef`, `MechComponentRef`, `MechComponent`, `Mech` (`Init`, `InitStats`, `ToMechDef`, armor/structure multipliers), `PilotDef`, `Pilot`, `UnitResult`, `MechValidationRules`, `SimGameState` (`ResolveCompleteContract`, `RestoreMechPostCombat`, `GetExpenditures`, `GetMechWarriorValue`, `GetInjuryCost`, `GetInjuryTime`, `GetDailyHealValue`, `GetLevelCost`, `CalculateContractValueByContractType`, `GetModifiedDifficultyScale`, `GetScaledCBillValue`, `CreateMechRepairWorkOrder`, `CreateMechArmorModifyWorkOrder`, `CreateComponentRepairWorkOrder`, `UpdateMechLabWorkQueue`, `ReadyMech`, `InitAbilityTree`, `GetAbilities`, `CanPilotTakeAbility`), `UI.SGBarracksAdvancementPanel`, `SimGameConstants` and its `*ConstantsDef` sections, `Shop`, `ShopDef`, `ShopDefItem`, `ItemCollectionDef`, `ItemCollectionResultGenerator`, `StarSystemDef`, `SalvageDef`, `TurnDirector.Update`, `UI.Briefing.BeginPlaying`, `UI.CombatHUD.OnMissionEnding`, `UI.MissionResults`, `UI.AAR_SkirmishResult_Screen`, `Data.DataManager` (dependency loaders). Mod source `src/CoopSkirmish` (read only).

Related specs: lobby, ready and lance submission (02 §1.4), `LanceConfiguration`/`SpawnableUnit` API and the networked fields (06 §1.4, §3.3), slots 3–4 lance acceptance (07, 08), the MP data hash (04), campaign contract difficulty (10, 11). Not repeated here.

---

## 1. The lobby lance and whether a company lance survives the wire

### 1.1 How the lobby builds the lance [O]
- `MultiplayerSkirmishLobby.GetLance()` (public) just returns `_lancePreview.GetLanceConfiguration()`.
- `LancePreviewPanel.GetLanceConfiguration()` (public) makes a new `LanceConfiguration` and, for each `LanceLoadoutSlot` in `loadoutSlots` that has both a `SelectedMech` and a `SelectedPilot`, calls `AddUnit(playerGUID, slot.SelectedMech.MechDef, slot.SelectedPilot.Pilot.pilotDef)`. So the lance carries the **def objects** the panel holds, by reference, and `AddUnit` stores their JSON at that moment (06 §3.3).
- The panel gets its choices from `SetData(string title, string randomText, DataManager, string playerGUID, string heraldryId, List<LanceDef> stockLances, List<MechDef> stockMechs, List<PilotDef> pilots, LanceConfiguration lastLanceConfiguration, int maxUnits, int maxValue, bool allowUnevenLances, bool stockMechsOnly, UnityAction<LanceDef> OnLanceChanged, string initialLanceId)`. The lobby calls it from its private `InitializeLanceModule(LanceConfiguration useLance)`.
  - `SetData` wraps each `PilotDef` in `new Pilot(def, "Pilot_" + id, initAbilities: true)`. It also appends the player's cloud-saved custom mechs (`CloudSettings.CustomUnitsAndLances.GetValidatedMechs`) and custom lances to its private `allMechDefs` / `allLanceDefs` lists.
  - The edit button (`OnEditLance`) opens `LanceConfiguratorPanel.SetData(...)` with `stockMechsOnly ? stockMechDefs : allMechDefs`, the wrapped pilots, `allowDuplicateMechs: true` and `maxLanceValue`.
- The lobby's `Init` fills `stockMechs` / `pilotList` only with defs that pass `MechValidationRules.MechIsValidForSkirmish(def, includeCustomMechs:false)` (and are owned) and `PilotIsValidForSkirmish` (tag `pilot_release_skirmish`) (06 §3.2).

### 1.2 Validation [O]
Client side only:
- `LancePreviewPanel.LanceValid`: every slot has both or neither; at least 1 unit; if `stockMechsOnly`, no mech carries the tag `unit_custom`; if `!allowUnevenLances`, all `maxUnits` slots full; if `maxLanceValue >= 0`, `currentLanceValue <= maxLanceValue`. `currentLanceValue` is the sum of `MechDef.Description.Cost` (`RefreshLanceValue`).
- `MultiplayerSkirmishLobby.OnLanceValueUpdate` enables the bottom (ready) button only while `_lancePreview.LanceValid` is true.
- `MultiplayerSkirmishLobby.IsLanceValid(LanceConfiguration, string team, int maxCBills, bool stockOnly)` (private, used to decide whether to restore the last lance): rejects `LanceConfiguration.LanceContainsCustomUnits(team)` (tag `unit_custom`) when stock-only, and requires `GetLanceValueByTeam(team) < maxCBills`. That value sums `SpawnableUnit.Value` = `MechDef.BattleValue`, not the cost.
- `NetworkGameInterface.SendLance(LanceConfiguration)` only throws if the lance has no units, or none under `ActiveSession.TeamGUID`.

Server side:
- Vanilla `Network.Server.GameContractMessageHandler` `LanceUpdate` only checks that the lance is non-null and has units under the slot's team GUID (slot 1 → P1, else P2). It then copies every `SpawnableUnit` into `NetworkSession.PlayerLance`. **No budget, stock, tag, def-hash or MechValidationRules check.** The mod's own prefix for slots 3–4 (`ServerAdmissionPatches`) adds none either.
- The MP data hash (04) covers **data files** in the manifest. It is compared once on join. It never looks at lance contents. Def JSON inside `SpawnableUnit` is not hashed.

### 1.3 What goes over the wire and how it is rebuilt [O]
- `SpawnableUnit` networks `UnitJson`, `PilotJson`, `TeamDefinitionGuid`, `UnitId`, `PilotId`, `unitType` (06 §1.4). `UnitJson` is `MechDef.ToJSON()` and `PilotJson` is `PilotDef.ToJSON()`, taken in `Init(def, pilot)` → `StoreJSON()`.
- **MechDef JSON** keeps `Description` (with `Id`, `Cost`, …), `ChassisID`, `HeraldryID`, `MechTags`, `simGameMechPartCost`, `Version`, `prefabOverride`, the `Locations` array (each `LocationLoadoutDef`: `Location`, `CurrentArmor`, `CurrentRearArmor`, `CurrentInternalStructure`, `AssignedArmor`, `AssignedRearArmor`, `DamageLevel`) and the `inventory` array (each `MechComponentRef`: `ComponentDefID`, `ComponentDefType`, `MountedLocation`, `HardpointSlot`, `DamageLevel`, `SimGameUID`, `GUID`, `prefabName`, `hasPrefabName`). `ActorDef.GUID` is `[JsonIgnore]`, so a MechDef's GUID is **lost** in JSON. `Stats` and `UnitRole` are JSON-ignored too.
- **PilotDef JSON** keeps `Description` (`HumanDescriptionDef`: `Id`, `Name`, `FirstName`, `LastName`, `Callsign`, `Gender`, `factionID`, `Age`, `Details`, `Icon`), `BaseGunnery/Piloting/Guts/Tactics`, `BonusGunnery/…`, `ExperienceUnspent`, `ExperienceSpent`, `Injuries`, `Health`, `LethalInjury`, `Incapacitated`, `Morale`, `Voice`, `abilityDefNames`, `AIPersonality`, `PilotTags`, `PilotCost`, plus `IsRonin`, `IsVanguard` and the counters (`MechKills`, `OtherKills`, `MissionsPiloted`, …, `TimeoutRemaining`) [O for the shipped pilot files; which private-set properties the serializer writes is I].
- Receiving side: in MP, `Contract.BeginRequestResources` calls `spawnableUnit.FromJSON()` and then the private `RequestDependencies(unit)` for **every** lance unit. `FromJSON` makes `new MechDef()` / `new PilotDef()` and fills them from the JSON (`MechDef.FromJSON` also rebuilds the location references). `RequestDependencies` sets `Unit.DataManager`, calls `Unit.Refresh()` (chassis by `ChassisID`, component defs by `ComponentDefID`), and, if not loaded, `GatherDependencies` into a `DataManager.InjectedDependencyLoadRequest`. The pilot gets `DataManager`, `ForceRefreshAbilityDefs()` (looks up each `abilityDefNames` entry in `DataManager.AbilityDefs`) and `GatherDependencies`. When the loads finish, `SpawnableUnit.Refresh(dm)` runs again.
- Spawn: `PlayerLanceSpawnerGameLogic` hands each unit to `UnitSpawnPointGameLogic.OverrideSpawn(SpawnableUnit)`, which stores `spawnableUnit.Unit` and `.Pilot` as `mechDefOverride` / `pilotDefOverride`. The spawn then uses those objects directly. It only falls back to `DataManager.MechDefs.TryGet(mechDefId)` when there is no override.

**Conclusion [O/I]:** a lance made of in-memory `MechDef`/`PilotDef` objects with custom `Description.Id`s, changed skills, abilities, XP, injuries, damaged structure and damaged components travels intact and is rebuilt the same way on every client, **as long as every `ChassisID`, `ComponentDefID`, `abilityDefNames` entry, `HeraldryID`, portrait/`Icon` and `Voice` names content that every client has**. Nothing checks budget or stock-ness after the client UI. Custom pilot ids that are not in `DataManager.PilotDefs` are fine for spawning, but any code that later looks a unit up by `UnitId`/`PilotId` would miss [?].

### 1.4 Best patch point [I]
Two layers:
1. **UI substitution (recommended):** a Prefix on `LancePreviewPanel.SetData(...)` while company mode is on, replacing `stockLances` with an empty list, `stockMechs` with the company's **fieldable** MechDefs (§7.2, already `Refresh()`ed), `pilots` with the company's **available** PilotDefs (not injured, not dead), `maxValue` with `-1` (no budget) and `stockMechsOnly` with `false`. Then the vanilla slot UI, `LanceValid` and the ready button work unchanged. Also clear the panel's `customMechDefs`/custom lances after `SetData` (Postfix, through `Traverse`) so cloud custom mechs do not show up, and hide or disable the Random-lance entry (`LancePreviewPanel.RANDOM_LANCE`).
2. **Authoritative substitution:** a Postfix on `MultiplayerSkirmishLobby.GetLance()` that checks the result against the company: every mech and pilot belongs to the company, no duplicates, each mech is fieldable, each pilot is available. If not, it rebuilds the lance from the company's chosen roster. `GetLance()` is what the client's `GameContractMessageHandler` sends for `LanceUpdate`, so this is the last client-side point before the wire.

The duplicate rule: `LanceConfiguratorPanel` is opened with `allowDuplicateMechs: true`. Company mode must reject the same company mech twice (the `GetLance` postfix does this).

Identity: the def GUID does not survive JSON. Tag each company mech with a unique `MechTags` entry (for example `coop_uid_<guid>`). `MechTags` is serialized, and `Mech.ToMechDef()` copies it through `new MechDef(MechDef)` (`CopyFrom` copies the tag set) [O]. Give each company pilot a unique `Description.Id` (for example `pilot_coop_<guid>`). Keep the mech's `Description.Id` as its stock mechdef id, so nothing that looks up by `UnitId` breaks [I].

---

## 2. Damage round trip

### 2.1 Where damage lives in a MechDef [O]
- Per location, `LocationLoadoutDef`: `CurrentArmor`, `CurrentRearArmor` (−1 where there is no rear), `CurrentInternalStructure`, `AssignedArmor`, `AssignedRearArmor`, `DamageLevel` (`LocationDamageLevel`: Functional, Penalized, NonFunctional, Destroyed). The MechDef exposes them as `Head`, `LeftArm`, `LeftTorso`, `CenterTorso`, `RightTorso`, `RightArm`, `LeftLeg`, `RightLeg`, and `GetLocationLoadoutDef(ChassisLocations)`. The chassis maxima are `GetChassisLocationDef(loc).InternalStructure` / `.MaxArmor` / `.MaxRearArmor`.
- Per component, `BaseComponentRef.DamageLevel` (`ComponentDamageLevel`: Functional, Misaligned, Penalized, NonFunctional, Destroyed, Installing, InstallingNonFunctional). `MechComponentRef.MountedLocation` gives its location.
- Helpers: `MechDef.IsLocationDestroyed(loc)` (structure ≤ 0), `IsLocationDamaged(loc)` (structure < chassis max), `IsDestroyed` (head or CT destroyed, or both legs), `IsDamaged`, `HasDestroyedComponents`, `MechDefCurrentArmor`/`MechDefAssignedArmor`/`MechDefCurrentStructure`/`MechDefMaxStructure`, `ResetArmorToAssigned()`, `RefreshBattleValue()`.
- Ammo counts are **not** in the def. Ammo refills every mission (SP behaves the same) [O/I].

### 2.2 Does combat honour it? [O]
- `Mech.InitStats()` (non-save path) creates `"<Loc>.Armor"` / `"<Loc>.RearArmor"` from **`AssignedArmor`/`AssignedRearArmor`** × `ArmorMultiplier`. It creates `"<Loc>.Structure"` from **`CurrentInternalStructure`** × `StructureMultiplier`, and `"<Loc>.DamageLevel"` from the def's `DamageLevel`. The multipliers are per weight class from `CombatGameConstants.CombatValueMultipliers`, and they are all **1** for mechs in the shipped data (0.75 for vehicles).
- `Mech.Init` builds a `Weapon`/`AmmunitionBox`/`Jumpjet`/`MechComponent` for each `MechDef.Inventory` entry. `MechComponent` seeds its `"DamageLevel"` stat from the ref's `DamageLevel`, and `IsFunctional` is `DamageLevel < NonFunctional`.
- So **damaged structure and damaged/destroyed components deploy as is. Missing armor does not: combat always starts with the assigned armor.** That matches SP, where armor is restored for free after each mission (§4.4). A location at 0 structure spawns with a 0 structure stat but a `Functional` damage-level stat [?: is it then treated as destroyed?]. SP never fields such a mech (`MechValidationRules.ValidateMechStructureSimple` needs every location ≥ 1 structure), so company mode must not either.

### 2.3 Reading the end state back [O]
- `public MechDef Mech.ToMechDef()` copies the source def (`new MechDef(MechDef)`, which keeps `Description`, `ChassisID`, `MechTags`), replaces the inventory with copies of every combat component's ref and its **current** `DamageLevel`, and builds a fresh `LocationLoadoutDef` per real location from the current armor/rear/structure stats. Assigned armor is kept from the source def, and `DamageLevel` is left at its default. Ammo is not recorded.
- `UnitResult(MechDef mech, Pilot pilot)` with `mech`, `mechLost`, `pilot`.
- `Contract.StartProgress()` is called by `UI.Briefing.BeginPlaying()` in every game, MP included. It sets `PlayerUnitResults = new List<UnitResult>()` and subscribes `OnMissionEnd` to `MessageCenterMessageType.OnMissionEnding`.
- `TurnDirector.Update()` publishes `MissionEndingMessage(TheMissionResult, IsGoodFaithEffort)` once `IsMissionOver` and `StackManager.CanEndMission()` hold. That reaches `Contract.CompleteContract(MissionResult result, bool isGoodFaithEffort)`, which (state must be `InProgress`):
  - sets `State` (Victory→`Complete`, Retreat→`Retreated`, else `Failed`), `TheMissionResult`, `IsGoodFaithEffort`, `MissionObjectiveResultList`;
  - from `BattleTechGame.Combat`: `TotalCombatRounds`; then for every mech in `combat.AllMechs`: if the mech's `TeamId == combat.LocalPlayerTeam.GUID`, adds `UnitResult(mech.ToMechDef(), Pilot.MakeDumbClone(mech.pilot))` to **`PlayerUnitResults`**. Allied but non-local mechs (other humans) are skipped. Enemies of the local team go to **`OpponentUnitResults`**. Dead enemy mechs and dead enemy vehicles (`VehicleDef`) go to local lists for salvage;
  - **then returns if `!SimGameContract`**. In MP that is the case, so `KilledPilots`, XP, money, reputation and salvage are never computed, and `GenerateSalvage` would log "Can't generate salvage without sim game" anyway.
- `UI.AAR_SkirmishResult_Screen.InitializeSkirmishData` reads `contract.PlayerUnitResults` / `OpponentUnitResults` (first 4 of each), which confirms that they are filled in MP.

So in MP, **each client already gets its own lance's end state** (MechDef with damage, and a pilot clone with injuries and kill stats) in `Combat.ActiveContract.PlayerUnitResults`, keyed to its `LocalPlayerTeam` [O]. That holds for slots 3–4 if `LocalPlayerTeam` is the support team on that client (08) [I].

---

## 3. Pilots

### 3.1 PilotDef fields [O]
Skills `BaseGunnery`, `BasePiloting`, `BaseGuts`, `BaseTactics` plus `Bonus*`, so `Skill* = Base + Bonus`. XP: `ExperienceUnspent`, `ExperienceSpent`, `SetUnspentExperience(int)`, `SetSpentExperience(int)`. Health: `Health` (3 for shipped pilots), `Injuries`, `LethalInjury`, `Incapacitated`, `TimeoutRemaining` / `SetTimeoutTime(int)`. Abilities: `abilityDefNames` (`List<string>`), and the resolved `AbilityDefs` (needs `DataManager` + `ForceRefreshAbilityDefs()`). Counters: `MechKills`, `OtherKills`, `MissionsPiloted`, `MissionsEjected`, `LifetimeInjuries` with `AddMechKillCount`, `AddOtherKillCount`, `AddMissionsPilotedCount`, `AddMissionsEjectedCount`, `AddLifetimeIjuriesCount` (sic). Death: `DateOfDeath`/`SetDayOfDeath`, `DiedInSystemID`, `IsImmortal`. Also `IsFree`, `IsRonin`, `PilotTags`, `Voice`, `PortraitSettings`. Copy constructor: `PilotDef(PilotDef other, int spentXP, int unspentXP, int injuries, bool lethalInjuries, int lifetimeInjuries, int mechKills, int otherKills, TagSet tags)`. `AddBaseSkill(SkillType, int)` and `AddSkill(SkillType, int)` exist.

### 3.2 Combat Pilot at mission end [O]
The stats are seeded from the def (`"Gunnery"` = `SkillGunnery`, `"Injuries"`, `"Health"`, `"LethalInjury"`, …), so **an injured pilot starts combat injured**. Read: `Injuries`, `Health`, `BonusHealth`, `TotalHealth`, `LethalInjuries`, `IsIncapacitated` (`Injuries >= Health || LethalInjuries`), `HasEjected`, `MechsKilled`, `OthersKilled`, `UnitsKilled`, `SpentXP`, `UnspentXP`, `GetOutOfActionTime()` (the larger of `Injuries` and `pilotDef.TimeoutRemaining`). `Pilot.ToPilotDef(bool recordPilotStats)` builds a new def with the current XP, injuries and lethal flag. With `true` it also adds this mission's kills and injuries to the lifetime counters. `Pilot.MakeDumbClone(Pilot)` (used for `UnitResult`) keeps a clone of the stat collection, so the clone still reports kills and injuries.

### 3.3 Death after a mission (SP rule, to re-implement) [O]
`Contract.FinalizeKilledMechWarriors` (SimGame only): each player pilot that is `IsIncapacitated` and not `IsImmortal` rolls `NetworkRandom.Float()`. It dies if the roll is below `max(0, (LethalInjuries ? LethalDeathChance : IncapacitatedDeathChance) − GutsDeathReduction × Guts)`. Constants: `LethalDeathChance` 1.4, `IncapacitatedDeathChance` 0.9, `GutsDeathReduction` 0.05 (the Lethality difficulty option "on" makes them 1.05 / 0). Survivors get `SetRecentInjuryDamageType(DamageType.NOT_SET)`. Dead pilots are removed from the roster (`SimGameState.KillPilot`).

### 3.4 XP award [O]
`ExperienceEarned = floor(finalDifficulty × Pilot.BaseXPGainPerMission)`, with `BaseXPGainPerMission` = **500** (the progression difficulty option gives 500/200/100). Failed: × `Story.XPFailureMod` **0.2**. Retreated: × `XPGoodFaithMod` **0.4** if good faith, else × `XPBadFaithMod` **0**. In `ResolveCompleteContract` every roster pilot in `PlayerUnitResults` gets `ToPilotDef(true)` plus that flat amount added to `ExperienceUnspent`, plus `AddMissionsPilotedCount(1)` (and `AddMissionsEjectedCount(1)` if `HasEjected`). Dead pilots are then removed. The mod's tiers map to `finalDifficulty` 2/4/6/8 (`CampaignMissions.ContractDifficulty`), which gives 1000/2000/3000/4000 XP per mission.

### 3.5 Skill cost and abilities [O]
- `SimGameState.GetLevelCost(int n) = ceil(n ^ PilotLevelCostExponent × PilotLevelCostMultiplier)` = **100·n²** (`PilotLevelCostExponent` 2, `PilotLevelCostMultiplier` 100). `SGBarracksAdvancementPanel` charges `GetLevelCost(L)` to raise a skill **from L to L+1** (the pip at index L sets the stat to L+1). Raising 4→5 costs 1600, 7→8 costs 4900, 9→10 costs 8100. Raising L→M costs `GetLevelRangeCost(L, M−1)`. XP moves from unspent to spent (`Pilot.SpendExperience`). `SkillCap` 10, `SkillFloor` 1.
- The ability tree is `SimGameConstants.Progression.{Gunnery,Piloting,Guts,Tactics}Skills`, a `string[][]` where **index i lists the defs gained at skill level i+1** (`InitAbilityTree` → `AbilityTree[type][i]`). Shipped: Gunnery `TraitDefWeaponHit1..10`, plus `AbilityDefG5` at 5 and `AbilityDefG8` at 8. Piloting `TraitDefMeleeHit1..10`, plus `TraitDefUnsteadySet60` (4), `AbilityDefP5` (5), `TraitDefEvasiveChargeAddOne` (6), `TraitDefSprintIncrease20` (7), `AbilityDefP8` (8), `TraitDefUnsteadySet80` (9), `TraitDefEvasiveChargeAddTwo` (10). Guts: `TraitDefHealthAddOne` (4), `TraitDefRefireReduceOne` + `AbilityDefGu5` (5), `TraitDefOverheatAddFifteen` (6), `TraitDefHealthAddTwo` (7), `TraitDefRefireReduceTwo` + `AbilityDefGu8` (8), `TraitDefOverheatAddThirty` (9), and so on. Tactics follows the same pattern with `AbilityDefT5A`/`AbilityDefT8A` [O for the defs present in `abilities/`].
- On a level-up, each def in that level's list is appended to `abilityDefNames` if `SimGameState.CanPilotTakeAbility(pilotDef, def)` allows it. Non-primary defs (traits) always pass. A primary ability (`AbilityDef.IsPrimaryAbility`, with `ReqSkill`/`ReqSkillLevel` in the JSON) is refused when the pilot already has 3 primaries, or already has primaries in 2 other skills, or already has 2 in this skill. `MaxLevelOneAbilities` 2 / `MaxLevelTwoAbilities` 1 are in the constants but this rule is what the panel enforces.
- Note: the shipped starter pilots list only a few traits in `abilityDefNames`, not the full tree up to their level. So the ability list is stored data, not something recomputed from the skills. `SimGameState.GetAbilities(g,p,gu,t)` (static) recomputes the full list, but it needs a live `Simulation`.

### 3.6 Injury healing time [O]
`GetInjuryCost(p)` = `LethalDamageCost` 180 if lethal, + `IncapacitatedDamageCost` 180 if incapacitated, + `min(Injuries, Health) × (BaseInjuryDamageCost 480 / Health)` (integer division), and at least `TimeoutRemaining × DailyHealValue`. Healing per day `GetDailyHealValue()` = `Story.DailyHealValue` (0) + `MedTechSkill × MedTechSkillMod` (1). Days = `ceil(cost / heal)`. `MedTechSkill` starts at `StartingMedTechSkill` **6**. The Argo med-bay upgrades have `MedTechSkill` stat entries of 1, 1, 2 and 2 (`argoUpgrade_medBay1/2/3`, `_hospital`) [O; whether these add or set is ?]. Example at skill 6: one injury on Health 3 = 160 → 27 days, two injuries = 320 → 54 days. Pilots with `GetOutOfActionTime() > 0` are not available. Healing clears `Injuries`, then `SetTimeoutTime(0)`.

---

## 4. Economy constants (`SimGameConstants.json`) [O]

Loading: `SimGameConstants.GetInstance(GameInstance)` (static) creates a singleton and loads resource type `BattleTechResourceType.SimGameConstants`, id `"SimGameConstants"`, through `game.DataManager` asynchronously (`Ready` turns true when loaded). It does **not** need a `SimGameState`. `new SimGameConstants(string json)` also exists. Sections: `Finances` (`FinancesConstantsDef`), `Pilot`, `Salvage`, `Shop`, `MechLab`, `Story`, `Progression`, `CareerMode`, `Time`, `Travel`. The file is lenient JSON (comments, trailing commas). Parse it with the game's serializer, not a strict parser. The career difficulty options (`constants/DifficultySettings.json`, `CareerDifficultySettings.json`) override individual constants (§4.8).

### 4.1 Contract pay
- Base value (SP prep): `CalculateContractValueByContractType(type, diff, ContractPricePerDifficulty, ContractPriceVariance, seed)` = `S(diff) × 200000 × ContractRewardMultiplier × (1 + U(−0.15, 0.15))`, rounded, where `S(d) = Σ_{n=1..d} 1/(0.4 n) − 1.5` (diff ≤ 0 counts as 1). `S` for d = 1..10: 1.00, 2.25, 3.08, 3.71, 4.21, 4.63, 4.98, 5.30, 5.57, 5.82, which gives base pay 200k, 450k, 617k, 742k, 842k, 925k, 996k, 1.06M, 1.11M, 1.16M before the type multiplier. A positive `contractRewardOverride` replaces the formula. `ContractPricePerDifficulty` is 200000 (difficulty option 220k/200k/180k).
- `ContractRewardMultiplier` (`enums/ContractType.json`): SimpleBattle 1, DestroyBase 0.8, CaptureBase 1, CaptureEscort 1.2, Rescue 0.4, Assassinate 0.8, DefendBase 1.2, AmbushConvoy 0.8, FireMission 1, ThreeWayBattle 1.4, AttackDefend 1.2, ArenaSkirmish 1.
- Payout: `MoneyResults = floor((Init × PercentageContractValue + floor(Init × ContractFloorSalaryMultiplier 0.1)) × faith + Init-based bonus% + flat bonus)`. `faith` is 1 on success, `GoodFaithModifier` 0.3 for a good-faith failure or retreat, `NoFaithModifier` 0 otherwise. The bonus terms come from GameContext `ContractBonusRewardPct`/`ContractBonusRewardFlat` (bonus objectives). `SetNegotiatedValues(cbill, salvage)` splits the negotiation share. Their sum is ≤ 1, and the rest becomes reputation.

### 4.2 Salvage
`DefaultSalvagePotential` 8 (used when the override's `salvagePotential` is < 0; shipped overrides use 0–34, mostly 12–24), `ContractFloorSalvageBonus` 3 (option 5/3/0), `VictorySalvageChance` 1, `RetreatSalvageChance` 0.5, `DefeatSalvageChance` 0.2, `…SalvageLostPerMechDestroyed` 0 / 0.20 / 0.25, `PrioritySalvageModifier` 0.25, `DestroyedMechRecoveryChance` 1 (option "'Mech Destruction on" = 0), weights `DefaultChassisWeight` 5, `DefaultWeaponWeight` 6, `DefaultComponentWeight` 3, `DefaultMechPartWeight` 6, rare rolls (`RareWeaponChance` −3, `VeryRareWeaponChance` −5, `WeaponChanceDivisor` 25, `RareWeaponLevel` [2,3], `VeryRareWeaponLevel` [4,5], `RareUpgradeChance` −3, `VeryRareUpgradeChance` −5, `UpgradeChanceDivisor` 50, levels [1,2,3]/[4,5]), `ItemAutoCullLevel` 10, `UniqueSalvageTag` "BUILT-IN", `EquipMechOnSalvage` true. Rules in §5.

### 4.3 Mech lab: repair and refit
| Work | Tech points (TP) | C-bills |
|---|---|---|
| Structure, per point | `StructureRepairTechPoints` 0.3 (× `ZeroStructureTechPointModifier` 1.5 if the location is at 0) | `StructureRepairCost` 300 (× `ZeroStructureCBillModifier` 4.0 if at 0) |
| Damaged component (`CreateComponentRepairWorkOrder`) | `ComponentRepairTechPoints` 5 × `InventorySize` | `ComponentRepairCost` 500 × `InventorySize`; fixed (chassis) parts are free |
| Install, per item | Ballistic/Missile/Energy 10, AP 5, Ammo 5, JumpJet 5, HeatSink 5, Other 5, Armor 0 | Ballistic/Missile/Energy 500, AP 250, Ammo 100, JumpJet 250, HeatSink 250, Other 500, Armor 0 |
| Uninstall | `UninstallTechPoints` 0 | — |
| Armor change | `ArmorInstallTechPoints` 0 × points | `ArmorInstallCost` 0 × points |
| Ready a stored mech (`ReadyMech`) | `Story.MechReadyTime` 7 (TP, so 7/MechTechSkill days) | — |

Both TP and C-bills are rounded up. The work queue pays `MechTechSkill` TP per day into the **first** order only (`UpdateMechLabWorkQueue`), so orders run in sequence. `MechTechSkill` starts at `StartingMechTechSkill` **4**. The Argo mech-bay upgrades carry `MechTechSkill` entries of 2–4 [O; add vs set ?]. A destroyed component cannot be repaired; it is replaced by an install from inventory. Armor is free, and **after every mission `SimGameState.RestoreMechPostCombat` resets armor to assigned on every location whose structure is > 0** (to 0 where structure is 0). It also turns `NonFunctional` components back to `Functional` for free. Structure and `Penalized`/`Destroyed` components stay damaged until repaired.

### 4.4 Upkeep and salaries
- The period is `Finances.QuarterLength` = **30 days** (the "quarter" is a month). `DeductQuarterlyFunds` charges `GetExpenditures()` once per elapsed period.
- `GetExpenditures(level)` = ceil(( ship maintenance [`ArgoBaseMaintenanceCost` 80000, `LeopardBaseMaintenanceCost` 70000] + Σ upgrade `AdditionalCost` × `CareerMode.ArgoMaintenanceMultiplier` 1 + `MechCostPerQuarter` **12000** × active mechs + Σ pilot `GetMechWarriorValue` ) × level modifier). The level modifiers are `SpartanCostModifier` 0.6, `RestrictedCostModifier` 0.8, Normal 1, `GenerousCostModifier` 1.4, `ExtravagantCostModifier` 1.8 (`EconomyScale` −2..2). Expenditure level also changes morale (`*MoraleModifier`), which we can drop.
- Pilot salary: `GetMechWarriorValue(def) = ceil((BaseG+BaseP+BaseGu+BaseT) × MechWarriorBaseCostPerPoint 1900) + ceil((BonusG+…) × MechWarriorBonusCostPerPoint 1000)`. `IsFree` pilots show no salary but are still counted in expenditures. Hiring: `GetMechWarriorHiringCost = ceil(base skill sum × MechWarriorHiringCostPerPoint 2800)`. Example: a pilot with 4/4/4/4 costs 30400 per month and 44800 to hire.
- `MechTechCostPerQuarter` 9000, `MedTechCostPerQuarter` 3000 and `TechHiringCostPerPoint` 8000 are in the file, but `GetExpenditures` does not use them (vanilla 1.9 has no hired techs) [O].
- `StartingCBills` 1000000, `MaximumDebt` 0 (SP game over when funds go negative at the payday), `DebtWarningValue` 10000.

### 4.5 Buying and selling
- An item's price is its `DescriptionDef.Cost` (mechdef `Description.Cost`, for example Atlas AS7-D 12,980,000, and each component def's `Description.Cost`). `Shop.GetPrice` = `round(Cost × (1 + system.Discount.Shop))` + `Cost × reputation shop adjustment` (Indifferent +0.1, Liked 0, Friendly −0.05, Honored −0.1, Disliked +0.2, Hated +0.5), clamped to [0, 1e9]. Specials (`PurchaseType` ≠ Normal) are also scaled by `ShopDefItem.DiscountModifier`.
- Sell: `floor(Cost × ShopSellModifier 0.1024)` undamaged, `× ShopSellDamagedModifier 0.08` damaged. Mech parts cannot be sold. Scrapping a mech: `MechScrapModifier` 0.08. Mech-lab refunds: `MechLabRefundModifier` 0.9.
- Mech parts: `Story.DefaultMechPartMax` **3** parts of one mechdef assemble into a mech (difficulty option 3–8). Assembly is `ReadyMech` (7 TP) and gives a stock `new MechDef(chassis, newGUID, stockMech)`. `RecoveredChassisShopModifier` 0.9.

### 4.6 How SP stocks a store
- `StarSystemDef.SystemShopItems` / `FactionShopItems` / `BlackMarketShopItems` are lists of `ItemCollectionDef` ids (for example Detroit: `itemCollection_minor_Locals`, `itemCollection_shop_mining`). `ShopRefreshRate`, `ShopMaxInventory`, `ShopMaxSpecials` are per system. `Finances.DefaultShopRefreshRate` is 14 days.
- `Shop.Initialize(collections, ShopType, RefreshType)` requests each collection. `RefreshShop()` runs `ItemCollectionResultGenerator.GenerateItemCollection(collection, 0, cb)` for each one and merges the results into `ActiveInventory` (`List<ShopDefItem>`).
- `ItemCollectionDef` is a **CSV** (`itemCollections/*.csv`): the header row is `id,[CollectionType],,,[WeightOverride]`, then rows `ID,Type,Count,Weight`. `ShopItemType` is `Chassis_DEPRECATED, Weapon, AmmunitionBox, HeatSink, JumpJet, MechPart, Upgrade, Mech, Reference, None`. A `Reference` row pulls `Count` picks from another collection (0 = all). The generator draws from a weighted list (`WeightedRandomUseOnce` when count ≤ 0) and skips ids missing from the owned manifest. For `Mech`/`MechPart` it also skips units that `MetadataDatabase.CanRandomlySelectUnitDef(unitDef, currentDate, companyTags)` rejects. That needs `Simulation.CurrentDate`/`CompanyTags`, so **the generator cannot be reused without a SimGame** [O]; re-implement it.
- `ShopDef` JSON (`shops/*.json`: `ID`, `RequirementTags`, `ExclusionTags`, `Inventory[]`, `Specials[]` of `ShopDefItem {ID, Type, DiscountModifier, Count, Weight}`) is the older per-planet-tag model. Shipped files still exist, but the system collections above are what `Shop` uses [I].

### 4.7 Time
`MechReadyTime` 7, `QuarterLength`/`MonthLength` 30, `DefaultSystemTravelTime` 4, `DefaultShopRefreshRate` 14. The day counter advances through travel and "pass time".

### 4.8 Career difficulty options (`DifficultySettings.json`) [O]
Mech destruction (`DestroyedMechRecoveryChance` 1/0), mech parts (3–8), contract payment, salvage floor, pilot progression (500/200/100 XP), lethality, rare salvage, Unequipped 'Mechs (`EquipMechOnSalvage`), enemy force strength (`Story.ContractDifficultyMod` −1/0/1). Offer these as per-company settings.

---

## 5. Salvage

### 5.1 SP rules (`Contract.GenerateSalvage` / `FinalizeSalvage`) [O]
- **Own lost mechs** (dead local units): the mech is recovered (`mechLost = false`) unless its CT is destroyed **and** the recovery roll fails (`Float() <= DestroyedMechRecoveryChance`; with the default 1 it always succeeds). A lost mech's surviving components (location intact, not `Destroyed`, no `BUILT-IN` tag) are added straight to the final salvage, outside the pick count.
- **Dead enemy mechs**: CT destroyed → 1 mech part. Otherwise both legs destroyed → 2 parts. Otherwise, if the pilot is incapacitated or the head is destroyed → 3 parts. **Otherwise (for example an ejected pilot with an intact cockpit) the mech gives nothing at all.** A mech that gives parts also offers every inventory item whose location is intact and that is not `Destroyed`, offered as undamaged. Weapons may be swapped for a random rarer weapon of the same `WeaponSubType`: roll < `(finalDifficulty + VeryRareWeaponChance)/WeaponChanceDivisor` → `VeryRareWeaponLevel`; < `(finalDifficulty + RareWeaponChance)/25` → `RareWeaponLevel`; picked from `MetadataDatabase.GetWeaponsByTypeAndRarityAndOwnership`. Other components may become a random upgrade in the same way (`GetUpgradesByRarityAndOwnership`, divisor 50). Components with `Rarity >= ItemAutoCullLevel` and anything tagged `BLACKLISTED` are dropped. Mechs or chassis tagged `BLACKLISTED` give no parts. Mech parts use the mechdef `Description` with `Story.DefaultMechPartName` appended. The `CHASSIS` salvage branch is dead code in 1.9.
- **Dead enemy vehicles**: every inventory component is offered (same rare-roll path).
- Everything is filtered against the owned manifest (`IsSalvageInContent`).
- Count: `potential = SalvagePotential × PercentageContractSalvage (+ ContractFloorSalvageBonus if SalvagePotential > 0)`, `chance = max(0, result chance − lostPerMech × lostUnits)`, `FinalSalvageCount = floor(potential × chance)`, `FinalPrioritySalvageCount = min(8, floor(FinalSalvageCount × 0.25))`. `FinalizeSalvage(priorityItems)` gives the player's priority picks first, then fills the remaining `FinalSalvageCount − picks` with weighted random draws (by `SalvageDef.Weight`) from the pool. `SalvageDef` has `Type` (`COMPONENT`, `MECH_PART`, `CHASSIS`), `ComponentType`, `MechComponentDef`, `Description`, `Count`, `Damaged`, `Weight`, `RewardID`.
- Applying it (`ResolveCompleteContract`): `COMPONENT` → inventory item stat (damaged flag kept). `MECH_PART` → `AddMechPart(id)`, and at `DefaultMechPartMax` parts the mech can be assembled.

### 5.2 Availability after an MP match [O/I]
In `CompleteContract` the combat is still alive. `combat.AllMechs` / `combat.AllEnemies` hold every unit with its live state (`IsDead`, `pilot`/`GetPilot()`, components' `DamageLevel`, location structure), and `mech.ToMechDef()` gives the def form. `OpponentUnitResults` keeps a `UnitResult` per enemy mech after the method returns. Destroyed enemy vehicles are only in a local list, so read them from `combat.AllEnemies` (`UnitType.Vehicle`, `Vehicle.VehicleDef`). The `MetadataDatabase` rarity queries work outside SimGame [I]. All of this is present on **every** client and should be identical on every client, because combat runs in lockstep (01) [I]. With no kill attribution, every player sees the same enemy wrecks. Kill credit per enemy is not stored on the victim (only the killer's `MechsKilled`/`OthersKilled` counters) [?: a `UnitDestroyed`-type message with the attacker might give it].

---

## 6. Where to hook "mission ended"

Order of events on every client [O]:
1. `TurnDirector.Update()` publishes `MissionEndingMessage` (every frame while `IsMissionOver` and `CanEndMission()`). Subscribers: `Contract.OnMissionEnd` → `CompleteContract` (it unsubscribes, so it runs once), `UI.CombatHUD.OnMissionEnding` (hides the HUD, pushes a `MissionEndSequence`), and the MP client's `GameCommandMessageHandler.OnMissionEnding` (`SendMatchEnding()`).
2. `MissionEndSequence` → `UI.MissionResults` → for non-sim contracts `AAR_SkirmishResult_Screen.InitializeSkirmishData(MissionResults, SimGameState, DataManager, Contract)`.
3. `AAR_SkirmishResult_Screen.OnCompleted()` → `MissionResults.ScreenContinueClicked()`, `MainMenu.SetAutoLaunchMultiplayer()` in MP, then `LevelLoader.LoadScene("MainMenu", …)`, which tears down combat (`CombatGameState.ShutdownCombatState`, `OnCombatGameDestroyed`).

Candidates:
- **`Contract.CompleteContract(MissionResult, bool)` Postfix — recommended.** Combat is fully alive, `PlayerUnitResults`/`OpponentUnitResults` are filled, and `State`, `TheMissionResult`, `IsGoodFaithEffort`, `TotalCombatRounds` are set. Guard on `!__instance.SimGameContract`, MP, company mode, and "not already captured" (keyed by contract GUID).
- `AAR_SkirmishResult_Screen.InitializeSkirmishData` Postfix: combat is still loaded [I]. A good place to **show** the company summary (pay, XP, injuries, salvage picks) on the AAR, after the data was captured in the step above. The mod already postfixes `AAR_SkirmishPlayerVsPlayer_Widget.SetupOpponent` here (`CoopHudPatches`, renames the opponent to "Opposing Force" and swaps the icon). That runs on the same screen, so the two do not conflict.
- `OnCombatGameDestroyed` (MessageCenter): too late for unit state. Use it only to detect **abandoned** matches (combat destroyed with no capture: quit, disconnect, host left). Treat those as a defeat with current damage unknown, or as no result [design choice].

---

## 7. Saving and rebuilding defs

### 7.1 JSON [O]
`MechDef.ToJSON()` / `FromJSON(string)` and `PilotDef.ToJSON()` / `FromJSON(string)` use `JSONSerializationUtility`. Their content is §1.3. These are the same strings `SpawnableUnit` sends, so the company file can store them verbatim. `MechDef.FromJSON` rebuilds the location references but not `Chassis` or the component `Def`s. `PilotDef.FromJSON` does not resolve `AbilityDefs`.

### 7.2 Rebuilding outside SimGame [O/I]
1. `var m = new MechDef(); m.FromJSON(json); m.DataManager = UnityGameInstance.BattleTechGame.DataManager;`
2. `m.Refresh()` sets `Chassis` only if `DataManager.ChassisDefs.Exists(ChassisID)`, and each component `Def` only if loaded (`BaseComponentRef.RefreshComponentDef` looks in `AmmoBoxDefs`/`HeatSinkDefs`/`JumpJetDefs`/`UpgradeDefs`/`WeaponDefs`). If not loaded: build `new DataManager.InjectedDependencyLoadRequest(dm)`, call `m.GatherDependencies(dm, req, weight)` (it requests `ChassisDef`, `HeraldryDef`, each component and its prefabs), `req.RegisterLoadCompleteCallback(cb)`, `dm.InjectDependencyLoader(req, weight)`, and `m.Refresh()` again in the callback. That is exactly what `SpawnableUnit.RefreshCustomUnit` does. Check with `m.DependenciesLoaded(weight)`. Then `m.RefreshBattleValue()`.
3. Pilots: `p = new PilotDef(); p.FromJSON(json); p.DataManager = dm; p.ForceRefreshAbilityDefs();` and the same gather/inject pattern for portraits and abilities (`GatherDependencies`).
4. Validate a loaded mech with `MechValidationRules.ValidateMechStructureSimple(def)` and `ValidateMechPosessesWeaponsSimple(def)` (fieldable), and with `ValidateMechDef(MechValidationLevel, DataManager, def, null)` after a refit [I: works with a null work order]. Re-check after game updates or DLC changes: a missing chassis or component id must quarantine the mech, not crash.
5. The lobby's own `Init` already loads every stock skirmish MechDef/PilotDef with dependencies, so stock chassis are usually resident in the lobby [I]. DLC chassis are not; use step 2.

---

## 8. Implementation notes

### 8.1 Data model (one local JSON per player, for example `<mod dir>/companies/<profile>.json`) [I]
- `Version`, `CompanyName`, `Day` (int), `Funds` (long), `ExpenseLevel` (EconomyScale), `MechTechSkill`, `MedTechSkill`, `Settings` (the difficulty options of §4.8), `Rng` seed.
- `Mechs[]`: `{ Uid, MechDefJson, State: Active|Stored|Lost, WorkOrders[] }`. The uid is mirrored into a `MechTags` entry `coop_uid_<Uid>`.
- `Pilots[]`: `{ Uid, PilotDefJson (Description.Id = pilot_coop_<Uid>), Status: Active|Injured|Dead, HealRemaining (cost points), DayOfHire }`.
- `Inventory`: component id → `{ Undamaged, Damaged }`. `MechParts`: mechdef id → count.
- `MechLabQueue[]`: ordered `{ MechUid, Kind (Structure/Component/Install/Ready), Location/ComponentId, TpRemaining, CBills }`. `MedBay` is implied by each pilot's `HealRemaining`.
- `Store`: `{ RefreshedOnDay, Items[] {Id, Type, Count, Price} }`.
- `History[]`: per mission `{ ContractId, Result, Pay, Xp, Kills, Salvage[] }`. Also `PendingResult` (captured but not yet applied, for crash safety).

### 8.2 Proposed patch points
| # | Target | Kind | Purpose | Tag |
|---|---|---|---|---|
| P1 | `LancePreviewPanel.SetData(...)` | Prefix + Postfix | Company mode: company fieldable mechs and available pilots instead of stock lists; no stock lances, budget −1, `stockMechsOnly` false; clear custom mechs/lances and Random | O target / I |
| P2 | `MultiplayerSkirmishLobby.GetLance()` | Postfix | Validate or rebuild the lance from the company (ownership, no duplicates, fieldable, healthy) before it is sent | O |
| P3 | `Contract.CompleteContract(MissionResult, bool)` | Postfix | MP + company: capture `State`, `PlayerUnitResults` (mech `ToMechDef()` + pilot clone), enemy wrecks from `combat.AllMechs`/`AllEnemies` and vehicles; write `PendingResult` to disk at once | O |
| P4 | `AAR_SkirmishResult_Screen.InitializeSkirmishData` | Postfix | Show the company result (pay, XP, deaths, injuries) and the salvage pick UI (mod IMGUI overlay) | O target / I |
| P5 | MessageCenter `OnCombatGameDestroyed` | Subscriber | Apply `PendingResult` if not applied; detect abandoned matches | O / I |
| P6 | Main-menu / lobby | Mod IMGUI | Company screen: roster, mech lab (repair/refit with TP and C-bills), barracks (XP spend per §3.5), store (§4.6), pass-time, salaries | I |
| P7 | Host co-op panel | Mod setting | The contract difficulty and type (already chosen by the host) are what the pay formula uses; each client computes its own pay from them | I |

No server patch is needed: the server never checks lance contents (§1.2).

### 8.3 Applying a result (each client, its own company) [I]
1. Match `PlayerUnitResults` to company mechs by the `coop_uid_` tag, falling back to the pilot `Description.Id`.
2. Mechs: store the `ToMechDef()` state. Run the `RestoreMechPostCombat` rule (armor back to assigned where structure > 0, `NonFunctional` → `Functional`). A dead unit with CT destroyed → recovery roll against `DestroyedMechRecoveryChance`. On a failure, mark it Lost and salvage its surviving parts into inventory.
3. Pilots: `ToPilotDef(true)`, add `ExperienceEarned` (§3.4), count the mission and any ejection, run the death roll (§3.3), set `HealRemaining = GetInjuryCost` (§3.6).
4. Money: base value computed with §4.1 from the contract type and `finalDifficulty` (skirmish: ArenaSkirmish ×1, with difficulty from the AI tier). Use a fixed negotiated split (for example 60 % C-bills / 40 % salvage, configurable). Apply faith modifiers.
5. Salvage: build the pool per §5.1 from the wrecks, compute `FinalSalvageCount`/priority picks, let the player choose the priority items, draw the rest with the local RNG.
6. Day counter: on each mission end advance by a fixed "deployment" length (for example `DefaultSystemTravelTime` 4 days), then process days: the mech-lab queue takes `MechTechSkill` TP per day into the first order, each injured pilot heals `MedTechSkill` points per day, and every 30 days `Funds −= expenditures` (§4.4). Prorate if the user prefers daily deduction. "Pass time" in the company screen runs the same daily step.
7. Save atomically (write a temp file, then rename).

### 8.4 Open items needing runtime tests [?]
1. A lance with a non-stock `Description.Id` for a pilot (`pilot_coop_*`) and a `coop_uid_*` mech tag: does it spawn and play on all clients, including HUD portraits, the AAR and the turn-order panel? Does any path call `DataManager.PilotDefs.Get(PilotId)`?
2. Does a MechDef with a location at 0 structure spawn with that location destroyed (or crash)? Our design blocks it, but confirm the guard is needed.
3. Is `PlayerUnitResults` correct for slots 3–4 (their `LocalPlayerTeam`)? Is `CompleteContract` reached on guests at all (do they reach `IsMissionOver` and `CanEndMission`)?
4. After `FromJSON`, are all `PilotDef` private-set properties (counters, `TimeoutRemaining`, `PortraitSettings`, `GUID`) round-tripped by `JSONSerializationUtility`?
5. Do the Argo upgrade `MechTechSkill`/`MedTechSkill` stat entries add to or set the company stat? This only matters if we model upgrades.
6. Does an ejected enemy mech's pilot report `IsIncapacitated`? (That decides "3 parts or nothing" in §5.1.)
7. Does `SimGameConstants.GetInstance(UnityGameInstance.BattleTechGame)` load in an MP session started straight from the main menu (`Ready` turns true)? Fallback: load the resource with a `LoadRequest` and use `new SimGameConstants(json)`.
8. Can a kill be attributed per enemy unit (for a per-killer salvage split), for example via a unit-destroyed message carrying the attacker?
9. Is `MetadataDatabase.Instance.GetWeaponsByTypeAndRarityAndOwnership` / `GetUpgradesByRarityAndOwnership` usable in MP (MDD loaded, ownership filter)?
10. Do injured pilots deployed in MP keep their injury count in combat (the stats are seeded from the def), and does the HUD show it?
