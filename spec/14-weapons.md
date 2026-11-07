# 14 – More weapons (roadmap: feedback item 4)

Status: design spec (clean-room). Type and member names are given for interoperability. No decompiled bodies are reproduced.

Evidence tags: **[O]** observed in decompiled code (`reference/types/`) or shipped data (`reference/data/`). **[I]** inferred, not verified at runtime.

Sources read: `ModSupport.ModLoader`, `ModSupport.ModEntry`, `ModSupport.DataAddendumEntry`, `AmmoCategoryEnumeration`, `Enumeration<T>`, `Weapon`, `WeaponDef`, `AmmunitionDef`, `AttackDirector.AttackSequence`, `EffectTriggerType`, `WeaponType`, `WeaponSubType`, and shipped weapon, ammo, enum and upgrade JSON.

Goal (user, 2026-11-07): "add substantial more battletech weapons, narc beacons, streak, inferno rounds etc."

---

## 1. Constraints

- **Base-game assets only.** Owned DLC differs between players, so new items reuse base-game prefabs (`PrefabIdentifier`), weapon effects (`WeaponEffectID`) and icons. Heavy Metal already has Narc, TAG, COIL, LB-X, Ultra ACs, Snub PPC and an Inferno rack. To avoid duplicates, the mod adds what HM lacks, or adds a distinct version (iNarc).
- **Same data on every machine.** `DataManager.GetMPDefHash` covers Weapon, Ammunition and AmmunitionBox defs [O, spec/04 §3]. The mod ships its files, and the mod-version handshake already refuses mismatched mods.
- **No in-combat sync channel.** Anything that must agree between players has to be derived from data or synced state that every client already has (stats, the per-attack random cache). That is why ammo is not switched in combat in this release (see §4.3).

## 2. How the data gets in [O]

- `mod.json` `Manifest` entries `{ "Type": "<BattleTechResourceType>", "Path": "<dir>" }` add every file in a directory. The id comes from the file. `AddToDB` defaults to true, so WeaponDef, UpgradeDef and MechDef entries are added to the MetadataDatabase.
- The implicit `StreamingAssets` manifest only **merges into existing** entries. The loader warns "Don't put new entries in StreamingAssets!" So new files go under `data/`, not `StreamingAssets/`.
- Ammo categories are a data-driven enum. `DataAddendumEntries: [{ "name": "BattleTech.AmmoCategoryEnumeration", "path": "<json>" }]` calls `LoadDataAddendum`. That inserts or updates each value in the MDD and refreshes the static lists. The file has the shipped `enumerationValueList` shape. The mod uses IDs from 1001 up, clear of the shipped 0-16.
- `WeaponType` and `WeaponSubType` are C# enums, so new weapons reuse existing values.

## 3. Item list

Stats follow the shipped scale. For example, SRM 8 per missile, LRM 4, AC/5 45, Medium Laser 25 damage / 12 heat, PPC 50 / 35, Gauss 75. Where tabletop gives a weapon its own ammo, it gets its own category. Light and heavy MGs and light ACs share the standard MG and AC ammo, to keep the store readable (a simplification).

| Item | Type / effect reused | Notes |
|---|---|---|
| Light AC/2, Light AC/5 | Autocannon, AC2/AC5 | Lighter and shorter-ranged than ACs; standard AC ammo. |
| Rotary AC/2, Rotary AC/5 | Autocannon, AC2/AC5 | 4 shots per attack, high recoil; own ammo. |
| Light Gauss, Heavy Gauss | Gauss | Own ammo. Heavy Gauss: big damage and stability, very heavy. |
| Light MG, Heavy MG | MachineGun | Longer range and less damage, or the reverse; MG ammo. |
| Light PPC, Heavy PPC | PPC | Keep the PPC's "sensors impaired" on-hit effect. |
| ER Flamer | Flamer | Longer range, no ammo, generates its own heat. |
| Plasma Rifle | PPC effect, Energy category | Damage plus heat damage; own ammo. |
| Streak SRM 2/4/6 | SRM | Lock or nothing (§4.1); own ammo. |
| MRM 10/20 | SRM type, LRM effects | Many inaccurate direct-fire missiles; own ammo. MRM 30/40 wait for a play-test of the LRM20 effect with more than 20 shots. |
| Rocket Launcher 10/15/20 | SRM type, LRM effects | One-shot: internal ammo only. |
| iNarc Launcher | SRM type, SRM2 effect | On hit, marks the target; missiles get a bonus against it (§4.2). |
| Artemis IV FCS | Upgrade | Passive −2 to-hit difficulty for LRM and SRM weapons, the same shape as the shipped missile TTS. |
| Inferno SRM ammo | Ammo box | Fits any standard SRM launcher (§4.3). |

## 4. Behaviour that needs code

### 4.1 Streak: lock or nothing
- How the game resolves an attack [O]:
  - `AttackSequence` pre-fires each weapon, which takes the ammo (`Weapon.PreFireWeapon` → `DecrementAmmo`, drawing from `ammoBoxes` in list order).
  - It then builds hit info per weapon (`GenerateHitInfo` → `GetIndividualHits` for SRM-type weapons). Each shot compares a cached random roll with the to-hit chance.
  - Heat is added later, in `Weapon.FireWeapon` through `parent.AddWeaponHeat`.
- Random numbers come from a per-sequence cache built from `NetworkRandom`. Each weapon gets `6 × shots + 7` values, and individual hits use `3 × shots` of them [O]. `AttackSequence.GetRandomNumber(group, weapon)` is public, and every client draws the same values.
- Rule:
  - For a weapon tagged `coop_streak`, draw one lock roll from that weapon's cache before its hits are rolled.
  - **Lock** (roll ≤ to-hit chance): every missile hits, unless the target dodges it.
  - **No lock:** every missile misses. The ammo taken at pre-fire is put back, no weapon heat is added, and the attacker shows a "NO LOCK" floatie.
- Every client runs the same code on the same random cache and the same stats, so the result matches everywhere [I]. The missiles still fly visibly on a failed lock; the game has no clean way to drop a weapon from a sequence that has already started.

### 4.2 iNarc beacon
- Weapon `statusEffects` with trigger `OnHit` are applied to the target by the attack sequence [O]. The iNarc's on-hit effect raises a new actor stat, `CoopNarcMarked`, for 3 rounds. The mod adds that stat to every actor at combat start.
- Missile-category weapons attacking a marked target get −2 to-hit difficulty. It shows in the to-hit breakdown as "NARC BEACON".

### 4.3 Inferno SRM ammo
- `Weapon.SetAmmoBoxes` keeps only boxes whose category equals the weapon's own [O]. The mod also gives standard SRM launchers (type SRM, ammo SRM, not Streak) the Inferno boxes, listed **before** standard boxes. So a launcher fires Inferno first while it lasts, then standard.
- Before each pre-fire, the mod looks at which box the next shot comes from. If it is Inferno, the launcher's per-shot damage drops to a quarter and it gains heat damage per missile. Otherwise its stock values come back. Stat changes go through the weapon's `StatCollection`, the same way on every client.
- Not in this release: choosing the ammo in combat. That would need a synced command, and nothing in the mod can send one yet.

## 5. Where players get them
- **Store:** the mod's item collection, `itemCollection_coop_weapons`, joins every company store restock. Each weapon and Artemis IV is stocked once; ammo is unlimited.
- **AI lances (skirmish):** a host-side field refit, `AiRefit`.
  - When the host builds an AI lance, each mech may be refitted. The chance is 15 / 30 / 50 / 70 % by difficulty, and the host can turn refits off in the co-op panel.
  - A refit edits the MechDef JSON and applies up to two kits. Each kit swaps a whole family and its ammo, so the mech can always fire what it carries: SRM → Streak, LRM10/20 → MRM10/20 (only if it has no LRM5/15), Gauss → Light Gauss, AC/2 → Rotary AC/2, AC/5 → Light AC/5, PPC → Heavy or Light PPC, MG/Flamer → Heavy MG / ER Flamer.
  - Missile mechs may also get Artemis IV, an iNarc in place of one of two or more SRM launchers, or an Inferno bin in place of a spare SRM bin.
  - The refit's JSON travels with the lance, as company mechs do (spec/06 §1.4), so guests spawn the same mech.
  - Tonnage can rise by up to about 1.5 t. Combat does not check tonnage [I], and these are field refits rather than mech-lab builds.
  - Campaign missions keep their own lances for now.

## 6. Packaging
- `tools/gen_weapons.py` writes every file under `src/CoopSkirmish/data/` from its own tables; nothing is copied from the game. The build copies `data/` next to the DLL, and `tools/install.sh` installs it.
- Ammo defs must use `ammoCategoryID`. The legacy `Category` field is read as the old C# enum and rejects new names [O: PatchCheck parse test].
- PatchCheck parses every generated file with the game's own `FromJSON`.
