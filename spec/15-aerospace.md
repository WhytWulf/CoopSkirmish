# 15 – Aerospace support (roadmap: feedback item 5)

Status: design spec (clean-room). Type and member names are given for interoperability. No decompiled bodies are reproduced.

Evidence tags: **[O]** observed in decompiled code (`reference/types/`). **[I]** inferred, not verified at runtime.

Sources read: `MechMortarInvocation`, `InvocationMessage`, `InvocationHandler`, `ArtillerySequence`, `ArtilleryObjectiveSequence`, `Designed.ArtilleryObjective`, `LineOfSight`, `VisibilityLevel`, `HostilityMatrix`, `TurnDirector`, `UI.SelectionStateActiveProbe`, `UI.CombatHUD`, `StackManager`.

Goal (user, 2026-11-07): "aerospace fighter recon of area, or carpet bombing of area".

---

## 1. Carrier: a networked invocation the game already has [O]
- There is no custom in-combat sync channel. Instead, a call rides on `MechMortarInvocation`. It is net-routed, carries `SourceGUID`, a `List<Vector3> TargetPositions`, a string `ReferenceAbilityID` and the base `RandomSeed`, and every client runs it in order.
- The mod sets `ReferenceAbilityID` to `CoopAir:Recon` or `CoopAir:Bombing`. `TargetPositions[0]` is the aim point and `[1]` is the aim point plus the unit flight direction.
- It is built through the private parameterless constructor (which sets `IsNetRouted`). The mod then sets the seed and an `InvocationID` of `<machineID>.<next id>`, the same as the public base constructor would. `InvocationHandler` drops repeated IDs and queues calls behind running orders.
- A prefix on `MechMortarInvocation.Invoke` takes `CoopAir:*` calls and publishes the mod's own stack sequence through `PublishStackSequence`. Every other mortar call goes to the stock code.

## 2. Rules (the same on every client)
- **Uses:** per team, per mission. Recon ×2 and bombing ×1. They are counted when the invocation runs, so every client agrees. The caller must be the selected local mech: alive, not yet activated, during its team's turn, with no order running. Calling is a free radio action and does not end the activation.
- **Recon flyover:** every enemy within 360 m (flat distance) of the aim point is marked until the end of the next round. A postfix on `LineOfSight.GetVisibilityToTargetWithPositionsAndRotations` raises what the caller's side sees of a marked unit to at least `Blip4Maximum` (a full sensor contact, so indirect fire is allowed [I]). Visibility caches are refreshed when marks are made and when they expire (`TurnDirector.BeginNewRound` postfix). The sequence is an `ArtilleryObjectiveSequence` with no damage and no VFX, used only for the camera beat.
- **Carpet bombing:** 5 impacts 30 m apart along the flight line, each scattered by up to 12 m. The scatter uses `System.Random(RandomSeed)`, so it is identical everywhere. Every living unit within 30 m of an impact is hit once per impact, **friends included**: 6 damage to every location, 8 heat and 10 stability. Damage goes through `ArtilleryObjectiveSequence` (barrage VFX), which needs no Weapon object. The target must be within 720 m of the caller.
- **Kill credit:** before the strike, the caller is recorded as each victim's last attacker in `CombatLog`, so a bombing kill is credited to the caller in the after-action report.

## 3. UI
- `AirSupportPanel`, an IMGUI window on the CombatHUD (F9 hides it), shown only while a call is possible.
- Aiming uses the ground point under the **centre of the screen**: a ray from the camera is stepped against `MapMetaData` heights. The player pans the camera to move the marker and rotates it to turn the bomb line. The game's own map clicks are not touched.
- World markers are `LineRenderer` rings: one amber recon ring (360 m), or five red blast rings. The panel warns "danger close" when friendly units are in the bomb area, and when the target is out of range.

## 4. Not in this release
- Bombers arrive at once rather than after a delay. Uses are not tied to the company or campaign, and the AI does not use air support.
- Ground-attack strafing (`StrafeSequence`) as a third mission.
