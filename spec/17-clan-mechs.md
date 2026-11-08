# 17 – Clan and OmniMechs (roadmap: feedback item 7)

Status: design spec (clean-room). Type and member names are given for interoperability. No decompiled bodies are reproduced.

Evidence tags: **[O]** observed in decompiled code (`reference/types/`), shipped data, or the CAB repository. **[I]** inferred, not verified at runtime.

Sources read: `ModSupport.ModLoader`, `ModSupport.ModEntry`, `HardpointDef`, `MechHardpointRules`, `MechValidationRules` (skirmish and bracket rules), `ContentPackIndex`, shipped chassis, mech, movement, jump jet, heat sink and lance JSON, and the CAB-Clan Mech repository (`LICENSE.txt`, `README.md`, `mod.json`, `hardpoints/`, attributions).

Goal (user, 2026-11-07): "add option to include and create clan mechs, and other omni mechs", using the community Clan mech models if possible.

---

## 1. The community asset bundle (CAB) and its licence [O]
- BattletechModders/Community-Asset-Bundle-Clan-Mech ("CAB-Clan Mech", mod Name `CAB-Clan Mech`) holds 85 Clan 'Mech models as Unity asset bundles (about 2.8 GB), with one `HardpointDataDef` per model.
- **Licence:** a modified CC BY-NC-ND 4.0. Only HBS BattleTech (2018) mods may integrate with it. It must be used **whole and as-is**: no extracting, separating or repackaging. Users download the CAB themselves.
- **What this mod does:** it ships none of the CAB. The Clan pack only names CAB prefab and hardpoint ids in its own defs, and depends on the CAB by mod Name. The players install the CAB folder unchanged. The pack's `CREDITS.txt` and the README credit the CAB and its artists.
- **Loader:** the CAB's `mod.json` is a plain manifest (`HardpointDataDef` directory, `AssetBundle` directory, then 3,917 `Prefab` entries with `AssetBundleName`). The game's built-in loader supports this. `ModEntry.AssetBundleName`, the `AssetBundle` type and `ModLoader.ModAssetBundlePaths` all exist, and the loader requires each bundle to be listed before its prefabs, which the CAB does. **ModTek is not needed** [O code / I runtime].

## 2. Packaging
- **Core mod (`CoopSkirmish`)** gains Clan weapons and a Clan double heat sink, built by `tools/gen_weapons.py`. They use only stock visuals, so they work without the CAB and appear in the company store:
  - C-ER small, medium and large lasers;
  - C-small, medium and large pulse lasers;
  - C-ER PPC;
  - C-LRM 5/10/15/20 (indirect fire, no minimum range);
  - C-SRM 2/4/6;
  - C-Streak SRM 2/4/6 (the Streak rule from spec/14);
  - C-Ultra AC/2/5/10/20 (two rounds an attack);
  - C-Gauss, C-machine gun and C-flamer;
  - `Gear_Coop_ClanDHS` (6 heat per turn, 2 slots).
- **Clan pack (`CoopSkirmish Clan`, folder `CoopSkirmishClan`)** is a data-only companion mod built by `tools/gen_clan.py`. `DependsOn: ["CAB-Clan Mech", "CoopSkirmish"]` and `IgnoreLoadFailure: true`, so without the CAB the pack quietly fails and the core mod runs without Clan content.
- **Multiplayer:** chassis, mech and hardpoint defs are in the MP data hash (spec/04), and the mod's token rides on that hash. So players with different Clan setups are refused at join automatically. Everyone needs the same CAB and pack, or nobody has them.

## 3. The 'Mechs
- 23 chassis, 30 variants:
  - **OmniMechs:** Kit Fox, Adder, Mist Lynx, Ice Ferret, Viper, Shadow Cat, Stormcrow, Nova, Hellbringer, Mad Dog, Timber Wolf, Summoner, Ebon Jaguar, Linebacker, Gargoyle, Executioner, Warhawk, Dire Wolf.
  - **Second-line 'Mechs:** Hunchback IIC, Rifleman IIC, Warhammer IIC, Marauder IIC, Highlander IIC, Kodiak.
  - Variants are Prime, plus A and B for some OmniMechs.
- **Stats** (the mod's own tables):
  - Structure is the tabletop table ×5 (head 16), and max armor is 2× structure (head 45), matching the stock pattern.
  - Armor is 1 ton per 80 points.
  - `InitialTonnage` is whatever the loadout and armor leave, which stands in for XL engines and endo-steel.
  - Movement reuses stock movement defs by walking MP. Pathing, stability and radius go by weight class.
- **Hardpoints and visuals:**
  - The generator reads each CAB hardpoint file: how many weapon visuals each location has, and which kinds (`eh`/`bh`/`mh`/`ah`) each can show. It puts one hardpoint per visual slot and assigns each weapon to a slot that can show it.
  - The game picks the weapon model from the weapon's `PrefabIdentifier` and the slot kind, with fallbacks [O `MechHardpointRules`], so Clan weapons with stock prefab ids show correctly.
- **Omni:** each variant has its own chassis def, so the stock hardpoint validation always matches its loadout. OmniMech hardpoints carry `Omni: true`. Stock code never reads that flag [O]. The mod's company refit treats an omni hardpoint as taking any weapon, after the location's fixed hardpoints for that weapon's mount are full. That's the omnipod rule.
- Mechs are tagged `unit_release` (so skirmish-valid), `unit_clan`, `coop_clan`, and `unit_omni` where it applies.

## 4. Where they appear
- **Lobby:** the lobby loads every MechDef, so Clan 'Mechs appear in the lance picker [O lobby load / I UI].
- **AI:** six Clan Stars (`lance_coop_clan`). Budget brackets are set by hand, one below an Inner Sphere lance of the same tonnage:
  - Recon Star: low;
  - Striker and Garrison Stars: medium;
  - Battle and Mixed Stars: high;
  - Command Star: unlimited budget only.

  The host's new **Opposition** setting (Inner Sphere / Mixed / Clan) filters the AI lance pick. It is shown only when the pack is installed. If no lance fits the setting, any lance is used, and this is logged.
- **Company store:** each restock draws 2 Clan 'Mechs from `itemCollection_coop_clan`, with lighter ones more likely. Clan weapons are always stocked.

## 5. Not in this release / play-test
- Pilot-facing Clan rules (bidding, zellbrigen), Elementals, and the other 60 CAB models. Mech icons are stock icons by weight class, because the CAB has no icons.
- Check in play: models and weapon visuals for every variant; ER and pulse laser effects; Ultra ACs firing two rounds with the AC/5 effect; the mech-bay and lobby portraits.

## Clan Stars: five units (0.17.0)
Decided with the user (2026-11-09): an Inner Sphere lance is 4 units and a Clan Star is 5. It is a rule, not a host option.

**Where 4 was built in [O]:**
- **Start points:** a spawner's unit points are read live from its child objects (`GetDirectChildArray`). `PlayerLanceSpawnerGameLogic.ContractInitialize` fills `min(units, points)`, so extra units were silently dropped.
- **HUD:** `CombatHUDMechwarriorTray.PortraitHolders` has 4 holders, and portraits are filled from `team.units[i]`.
- **Lobby:** the lance panel has 4 `LanceLoadoutSlot`s. `LanceSizeDef` is only a C-Bill cap.

**What changed:**
- **Data:** `gen_clan.py` Stars have 5 'Mechs. The fifths are Kit Fox A, Stormcrow A, a second Hunchback IIC, Mad Dog A, Mad Cat A and Mad Cat B. The brackets are unchanged; balance to be tuned in play.
- **Start points:** at the end of the co-op `EncounterLayerData.AlwaysInit` prefix (before the item registry is built), every player-lance spawner whose team has more units than points gets a fifth point. It is placed behind or beside the lance on reachable, unclaimed ground. Its GUID is `"c5" + fourth point GUID[2..]`, the same on every client. The battle-area spread moves it with the lance.
- **HUD:** a `CombatHUDMechwarriorTray.Init` prefix clones the last portrait holder and its tween toggle when the local team has more units than holders.
- **Server:** `ClanStars.Allowed` keeps 5 units only if every unit is a Clan 'Mech (chassis prefix `chassisdef_coop_c_`); otherwise it keeps the first 4 and logs the rest.
- **Lobby:** the F7 window (support vehicle) has a "Clan Star: fifth 'Mech" list:
  - **Skirmish:** the lobby's stock Clan 'Mechs.
  - **Deployed company:** its spare ready Clan 'Mechs.

  `FifthMech.AddTo` adds it in the `GetLance` postfix only when the lance is exactly four Clan 'Mechs. For a company, it is also added to `Deployed` for results.
- **Not covered:** campaign mission AI lances. Their tagged lance picks don't select the Clan Stars.
