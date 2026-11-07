# 16 – Player-crewed support vehicles (roadmap: feedback item 6)

Status: design spec (clean-room). Type and member names are given for interoperability. No decompiled bodies are reproduced.

Evidence tags: **[O]** observed in decompiled code (`reference/types/`) or shipped data. **[I]** inferred, not verified at runtime.

Sources read: `SpawnableUnit`, `LanceConfiguration`, `Contract` (`BeginRequestResources`, `RequestDependencies`, `CompleteContract` results), `UnitSpawnPointGameLogic`, `PlayerLanceSpawnerGameLogic`, `UI.MultiplayerSkirmishLobby`, `Data.LoadRequest`, and every `UI.CombatHUD*`, `UI.SelectionState*` and `UI.CombatSelection*` type, searched for mech-only casts.

Goal (user, 2026-11-07): "add the option to include vehicles on the player side so the player can pilot the lrm carrier etc."

---

## 0. CustomUnits
BattletechModders' CustomUnits is a large ModTek framework (new unit kinds, mech-lab and HUD rewrites). This mod uses the game's built-in loader and only needs stock vehicles, so it does not depend on CustomUnits. It takes the much smaller route below.

## 1. The engine already spawns player vehicles [O]
- `SpawnableUnit` has `unitType` and `VUnit`. Its networking JSON (`UnitJson`) holds the `VehicleDef` when it was built from one, and `FromJSON` rebuilds a `VehicleDef` for `UnitType.Vehicle`.
- In MP, `Contract` calls `FromJSON` and then `RequestDependencies` on every lance unit. For a vehicle, that dereferences `VUnit` straight away. **So the vehicle must travel as a full def, not by id.**
- `PlayerLanceSpawnerGameLogic` gives lance unit *i* to spawn point *i*, up to the number of points (4). Extra units are dropped. `UnitSpawnPointGameLogic.OverrideSpawn(SpawnableUnit)` stores the vehicle override, and the spawn path calls `SpawnVehicle` for it.
- `Contract.CompleteContract` builds `PlayerUnitResults` from mechs only, so a vehicle never enters company bookkeeping (no repair, salvage or loss).

## 2. Rules
- Each player picks at most one vehicle in the lobby window **Support vehicle (F7)**. The choice stays on their own machine.
- The vehicle takes one of the four lance slots. A player who fields four mechs leaves the vehicle at home (logged, and the window warns). With the lobby's "require full lance" on, nobody can bring one.
- Catalog: base-game combat vehicles only, so every player has the models. Galleon, Scorpion, Striker, Bulldog, Manticore, LRM Carrier, SRM Carrier, Schrek, Demolisher. Non-combat vehicles, drones and targets are left out. No budget is charged. In company mode it is a free loaner and is not owned by the company.
- Crew: a lobby (stock) pilot not already in the lance. The window cycles through the free ones.
- The defs are loaded in the lobby with a `LoadRequest` (blind loads per id). A postfix on `MultiplayerSkirmishLobby.GetLance` at low priority, after the company lance swap, appends `new SpawnableUnit(team, vehicleDef, crew)`, which stores both JSONs.

## 3. HUD fixes [O]
The player HUD has only ever shown player mechs. Five methods have mech-only casts that would throw for a selected vehicle. Each is fixed with a transpiler that turns "cast to Mech, then use X" into a call that works for any actor:

| Method | Cast | Replacement |
|---|---|---|
| `CombatHUDMechwarriorTray.InitAbilityButtons` | `as Mech` → `GetPilot` | virtual `AbstractActor.GetPilot` |
| `CombatHUDWeaponPanel.RefreshDisplayedWeapons`, `ShowWeaponsUpTo` | `as Mech` → `MeleeWeapon` / `DFAWeapon` | `null` for non-mechs (the slot setter hides empty slots) |
| `CombatHUDWeaponSlot.UpdateToolTipsSelf`, `UpdateToolTipsFiring` | `(Mech)` → `MechStructureRules.GetToHitModifier{Location,Weapon}Damage` | the rule for mechs, `0` otherwise |

PatchCheck asserts that each transpiler replaced at least one cast. It found 9 in total, which matches the source.

## 4. Known limits (play-test)
- The bottom-left unit tray only supports mechs. For a vehicle it updates the name, but keeps the previous mech's portrait and paper doll (it logs "Trying to use MechTray to show a non-mech actor"). The vehicle's world callout still shows its armor.
- Movement, firing, Sprint, Guard/Brace and the turn flow use actor-generic code that AI vehicles already run [I]. Each should be checked in play.
- Vehicles bought and repaired through the company, and a vehicle tray panel, are later work.
