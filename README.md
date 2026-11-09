# BattleTech Co-op Skirmish (mod)

Adds co-op multiplayer skirmish to BattleTech: 1-4 human players allied against
one or more AI teams of selectable difficulty. Requires an owned copy of the game;
this repository contains no game code or assets.

## Layout

| Path         | Contents                                                        | Committed |
|--------------|-----------------------------------------------------------------|-----------|
| `reference/` | Copied game DLLs, decompiled output, type list (analysis only)  | No        |
| `spec/`      | Behavioural specifications written from the analysis            | Yes       |
| `src/`       | The mod, written from `spec/` only                              | Yes       |
| `tools/`     | Analysis helpers (decompile per type)                           | Yes       |

## Clean-room rules

1. Analysis reads `reference/` and writes behaviour, in its own words, to `spec/`.
   Specs may name types, members, enum values, constants and GUIDs, which are
   needed for interoperability, but never contain decompiled method bodies.
2. Implementation in `src/` is written from `spec/` and public type/member
   signatures only. No code is copied from `reference/`.
3. `reference/` is git-ignored and is never redistributed.

## Status

- Milestone 1 (1-2 humans co-op vs AI) is implemented.
- Milestone 2 (3-4 humans co-op vs AI, and a mod-version handshake) is
  implemented. Versus stays 2-player.
- 2026-10-25: a full two-player co-op skirmish was played through successfully.
- 0.3.0 adds the turn-order panel (roadmap item 1).
- 0.4.0 adds campaign mission types in co-op (roadmap item 2).
- 0.5.0 adds a persistent company (roadmap item 3, stages A and B).
- 0.6.0 completes the company (stage C): salvage, spare parts, refits, a store,
  and buying and selling mechs.
- 0.6.1 fixes a host playing alone getting stuck on the first turn.
- 2026-10-29: 0.6.1 play-tested; everything up to and including 0.6.1 works.
- 0.6.2 adds logging for the operations investigation.
- 0.7.0: solid window backgrounds, a post-combat report (who killed what), and
  humans 2-4 no longer start on ground they can't walk off. Not yet play-tested.
- 0.8.0 adds 21 weapons, new ammo (Streak, MRM, Inferno, iNarc and more) and
  Artemis IV, in the company store and on AI field refits. Not yet play-tested.
- 0.9.0 adds aerospace support: an "Air support" panel in combat (F9) to call a
  recon flyover (2 per mission) or a carpet-bombing run (1 per mission) on the point
  at the centre of the screen. Not yet play-tested.
- 0.10.0 adds player-crewed support vehicles: a "Support vehicle" lobby window
  (F7) to bring an LRM Carrier, Demolisher, Schrek or another base-game combat
  vehicle in a free lance slot. Not yet play-tested.
- 0.11.0 adds Clan technology (24 Clan weapons and a Clan double heat sink) and an
  optional Clan pack: 30 Clan OmniMech and second-line variants, 6 Clan Stars for the
  AI, and Clan mechs in the company store. Not yet play-tested.
- Next ideas are in [ROADMAP.md](ROADMAP.md).

## Install and play

1. `tools/install.sh` builds the mod and copies it to
   `Documents\My Games\BattleTech\mods\CoopSkirmish`.
2. In game: Main Menu > Mods > enable mods > Save, then restart the game.
3. Every player also needs the community **BtMpFix** mod
   (`mods\BtMpFix\BtMpFix.dll`). Some of HBS's online services are gone, and
   multiplayer does not connect without it. This mod does not replace it.
4. Every player needs the same version of the mod. The host refuses anyone
   else with the game's "File mismatch detected" message.
5. Multiplayer > Skirmish > create a lobby. The host gets a **Co-op vs AI** panel:
   - turn co-op on;
   - pick a mission: **Skirmish** (the lobby's arena map), or a campaign mission:
     **Battle**, **Assassinate**, **Convoy** (ambush a convoy) or **Destroy Base**.
     A campaign mission uses a random base-game map and contract of that type,
     with the contract's own enemy forces, objectives and dialogue;
   - pick a difficulty (Green, Regular, Veteran or Elite);
   - for Skirmish, also pick 1-2 AI lances and the AI lance budget.

   The panel also lists who is in the lobby. The host can start alone or with
   up to three other players. Guests see the settings as a chat message.

### More variants and eras (0.18.0)
- **Variants:** about 128 canon 'Mech variants are built inside the game on the existing models, from the Technical Readouts (e.g. Wolverine WVR-6M and 7D; Hunchback 4H, 4J, 4N and 4SP; Atlas AS7-K). They appear in the lobby's 'Mech list. Variants on a DLC 'Mech appear only if you own that DLC.
- **AI variety:** AI lances now often field a different variant of each chassis, so a 55-tonner's silhouette no longer tells you its weapons.
- **Era:** the host picks one in the Co-op window (Any, Star League, Succession Wars, Clan Invasion or Civil War). Enemy 'Mechs are then only ones in service by that era's end; Clan opposition still appears if chosen.

## Era for the lobby and store (0.22.0)
The host's era now also limits what players are **offered**:
- **Lobby:** the 'Mech list and the preset lances.
- **Company store:** 'Mechs, parts and equipment. There are no Clan weapons for sale before 3050, and no rotary autocannons before 3062.

'Mechs and parts you already own are never taken away. But a Clan 'Mech in the Succession Wars can only be repaired from salvage, so field it carefully.

Each player can tick **Show all eras in my 'Mech list** (the host in the Co-op window, guests in the small "Co-op era" window). This affects the lobby list only, not the store.

## More Clan configurations (0.21.0, Clan pack 1.1.0)
Every Clan OmniMech now comes in at least three pod configurations (Prime, A, B, C, D), 85 Clan 'Mechs in all. A Timber Wolf might carry LRMs, SRMs, Gauss rifles, autocannons or ER PPCs, so you can't tell its loadout from its silhouette. Clan Stars mix configurations, and the company store sells them. **Update the CoopSkirmishClan folder too.**

## DLC sharing (0.20.0)
Each player's game tells the host which DLC packs it owns when joining. The AI fields only 'Mechs (and variants and weapons) from packs **every** player owns, so a guest never has to load content they don't have. The host's Co-op window shows "Enemy DLC: base game only" or the shared packs. Each player still fields only what they own.

## Enemy factions and lance roles (0.19.0)
The host picks these in the Co-op window:
- **Enemy faction:** the five Great Houses, ComStar, Mercenaries, Pirates, and nine Clans (Wolf, Jade Falcon, Ghost Bear, Smoke Jaguar, Nova Cat, Steel Viper, Diamond Shark, Hell's Horses, Wolf-in-Exile). Random picks one that fits the opposition and era; **Stock lances** keeps the game's own lances.
- **Lance role:** Recon, Striker, Battle, Fire support, Assault or Garrison, or Random for each lance.
- **How lances are built:** from every 'Mech the faction would field in the era, with the faction's favourite designs more likely and repeats avoided. Now and then a faction fields a signature formation, such as a Wolf Command Star or the Davion Assault Guard.
- **Clan Stars** are five 'Mechs, and their budget allows for Clan technology.

## Weather and battle area (0.16.0)
The host sets these in the Co-op window:
- **Weather:** Random, Clear, Extreme heat, Dust storm, Blizzard, Heavy rain or Night fog, plus a **Severe** box for white-outs and scorching heat.
  - **Random** rolls weather that suits the map, and is clear 40% of the time.
  - The map's lighting changes to match where the map has a fitting look.
- **Effects:** weather cuts sight and sensor range, makes long shots harder, and changes heat sinking. It stacks on the map's own effects, but heat sinks never drop below 40% and sight never below 15%. The terrain indicator in combat shows the active weather.
- **Battle area:** Normal, Large (×1.5) or Huge (×2), kept inside the map's terrain. On skirmish and battle maps the lances also start further apart.

## Joining by address or code (0.12.0), no HBS services (0.13.0)

Since 0.13.0 multiplayer no longer uses HBS's online services at all, so **BtMpFix is no
longer needed** (it can stay installed). When you click Multiplayer, the mod signs you in
offline:
- **On Steam:** your Steam name and Steam ID.
- **On GOG or Epic:** an ID kept in `mods/CoopSkirmish/identity.json`. Set your name there
  with `"Callsign"` if you want.

Your normal game profile is untouched and comes back when you return to the main menu.
Hosting no longer waits on "Initializing ComStar Simulation". Blocks you make in
multiplayer are kept in `identity.json`; delete that file's `"Blocked"` entries to undo
them.

HBS's lobby list is unreliable now that its online services are partly shut down. A
host can be joined directly instead:

1. **Host:** create the lobby. The **Co-op vs AI** window's **Invite players** section
   shows your internet address and a join code (like `KX7M-4Q2P-DAB`), each with a
   Copy button. Send one of them to your friends (Discord, Steam chat, anything).
2. **Guest:** on the multiplayer lobby screen, click **Join a game**, paste
   it and click **Join**. Players on the same home network can use the "Same network"
   address instead.

The game uses **UDP port 16052** on the host. When you host, the mod asks your router to
open it automatically (UPnP). If the window says the router didn't, either let a friend
host, or forward UDP 16052 to your PC in your router's settings (look for "port
forwarding"). To keep strangers out, set a lobby password when creating the lobby. A
password is now required from every guest; before, the game let in anyone who didn't
send one.

**Steam (0.23.0): no port forwarding.** When both players have the Steam version, the
game's traffic goes through Steam's own peer-to-peer networking. Steam connects the two
PCs directly when it can and relays through Valve's servers when it can't, so no port has
to be open and no address is shared. While you host with **Let Steam friends join**
ticked (the default):

- your Steam friends see **Join Game** on you in the Steam friends list and overlay;
- you show under **Steam friends hosting** in their **Join a game** window, with a Join
  button;
- **Invite Steam friends...** in the **Invite players** section lists online friends with
  an Invite button.

Accepting an invite or clicking Join Game opens multiplayer and joins your lobby
automatically, starting BattleTech first if needed. Both players need 0.23.0 or later.
GOG and Epic players use the address or code instead.

To find your internet address, the mod asks your router first. If the router doesn't
say, it makes one request to `api.ipify.org`, a public "what is my IP" service; nothing
else is sent. Every machine keeps a connection history in
`mods/CoopSkirmish/CoopNetwork.log`. Send it along with any connection problem.

In combat a **Turn order** window shows who is acting now and the predicted
activations for the rest of the round: player, mech and phase. A "Your turn"
banner appears when your activation starts. Enemy mechs you can't see are not
named. Drag the window to move it; F7 hides or shows it.

### Company (pilots and money between matches)

The lobby has a **Company** window for every player (F8 hides or shows it). A
company is saved on your own computer in `mods/CoopSkirmish/companies/`, so you
can take it to anyone's lobby.

- **Found a company** from the lance you have picked in the lobby: those mechs and
  pilots become your roster, with 1,000,000 C-bills.
- **Lance tab:** choose which company mechs and pilots deploy. While "Deploy the
  company lance" is ticked, your company lance is sent instead of the lobby lance.
  The lobby panel still needs a valid lance to ready up.
- **After each co-op match:** pay (by difficulty and mission type, like a
  campaign contract), XP for every pilot who deployed, injuries, pilots killed
  in action, and mech damage are recorded. 7 days pass. A report shows on the
  after-action screen.
- **Mech Bay:** repairs cost C-bills and tech time; damaged mechs can still deploy
  unless a location is destroyed. Armor comes back for free, as in the campaign.
- **Barracks:** spend XP on skills at the campaign's costs, with the campaign's
  abilities at each level. Hire pilots, or dismiss them. Injured pilots heal in
  the med bay and can't deploy until they're fit.
- **Salvage:** after a co-op match, wrecked enemies give components and mech parts
  by the campaign's rules (your share depends on the result and the mission).
  Choose your priority picks in the **Salvage** tab; the rest are drawn at random.
  Three parts of one mech assemble into that mech.
- **Refit** (Mech Bay): move components and armor on an undamaged mech, using spare
  parts. The campaign's hardpoint, slot, tonnage and jump-jet rules apply;
  installs cost C-bills and tech time, removing is free.
- **Store:** ammo, base gear, weapons, mech parts and whole mechs, at list price.
  The stock changes every 14 days. Sell spare parts here; sell whole mechs from
  the Mech Bay (the chassis is sold, its components become spares).
- **Monthly costs** every 30 days: ship, mechs and pilot salaries.
- **Pass time** buttons move the calendar on, for repairs and healing.

Logs go to `mods/CoopSkirmish/CoopSkirmish.log`; the game's loader log is
`mods/modloader.log`.

## How it works

| Area | Behaviour | Spec |
|---|---|---|
| AI authority | Only the host plans AI turns; the resulting orders replicate like a human player's | 03 |
| Match start | The host's server allows a solo start and adds the AI lances to the contract | 06 |
| Teams | The AI uses the Target team (and Targets-Ally for lance 2), with an 11x11 co-op hostility table | 02, 05 |
| Spawns | The AI takes Player 2's start; a human Player 2 gets a copy of Player 1's spawner next to it | 05 |
| Win/loss | Win when every AI unit is destroyed; loss when every human unit is destroyed | 05 |
| Turn sync | The server's turn barrier waits for the connected player count instead of a fixed 2 | 01 |
| Players 3-4 | Slots 3 and 4 play the two support teams, built as human teams in co-op, with their own spawns, order IDs and shared objective | 07, 08 |
| Turn order | Read-only prediction of the round's activations from the turn director's rules | 09 |
| Campaign missions | The host's server swaps in a campaign map, encounter and contract and sends the contract ID with a shared seed; every client installs the contract and makes the same seeded, base-game-only enemy picks | 10, 11 |
| Company | Each player's own save; the lobby sends its mechs and pilots as full def JSON, and each client records its own lance's result when the contract completes | 12 |
| Handshake | The mod version is mixed into the data hash the host checks on join | 07 |

`tools/PatchCheck` applies every patch against the game's DLLs outside the game,
which verifies that all target methods resolve.

## Known limitations (M1)

- Spawn placement checks map bounds, impassable terrain and deep water at each
  spawn point, but not slopes or buildings.
- The after-action report lists at most 4 AI mechs. In versus-style screens the
  ally can show up as the "opponent".
- If any player disconnects, the match ends for everyone (vanilla behaviour);
  AI authority does not migrate.

## Known limitations (campaign missions)

- Base-game maps, contracts and enemy units only, so every player has them.
- The map is random; the lobby's map choice is ignored.
- Every human shares Player 1's objectives. Evac and capture objectives that
  count "every unit" mean every human's units.
- Mission dialogue shows in the side panel instead of pausing the game, so no
  player holds up the others.
- The Retreat button is hidden in multiplayer.
- No pay or salvage: the end screen is the skirmish one.
- Capture Base, Defend Base, Rescue, Escort and Three-Way Battle are not offered
  yet (see spec 11 section 4).

## Known limitations (company)

- A destroyed component is replaced from spares if you have one, otherwise
  bought new as part of the repair.
- Salvage has no rare swaps yet, and every player gets their own share of the
  same wrecks, whoever made the kill.
- Bought mechs are ready at once and cost upkeep like any other; there is no
  storage.
- Only co-op matches count. A versus match with the company lance changes nothing.
- Companies are trusted: nothing stops a player editing their own save.
- Leaving a match early records nothing.

## Known limitations (M2)

- Turn order is player 1, 3, 2, 4, then the AI. That's the game's team order.
- Players 3 and 4 wear the same colours as players 1 and 2.
- The host's Block button bans and kicks every guest, not just one.
- If a player leaves while the match is loading, the others can be left
  waiting at the briefing.
- The lobby's own header still shows only one guest; the co-op panel lists
  everyone.

## Clan 'Mechs (optional)

The Clan pack uses the 3D models from the community asset bundle
[CAB-Clan Mech](https://github.com/BattletechModders/Community-Asset-Bundle-Clan-Mech).
That bundle is not included with this mod. Its licence requires each player to get it
themselves and use it unchanged.

1. Download the repository (Code, then Download ZIP, about 2.8 GB) or `git clone` it.
2. Copy its `CAB-Clan Mech` folder, unchanged, into `Documents\My Games\BattleTech\mods\`.
3. Install this mod as usual. `tools/install.sh` also installs the `CoopSkirmishClan` pack.

Without the bundle, the Clan pack switches itself off and everything else works. In
multiplayer, every player needs the same setup: all with the bundle, or all without.
The game refuses a join if the setups differ.

**Clan Stars (0.17.0):** an Inner Sphere lance is four units and a Clan Star is five.
- **Enemy:** Clan opposition always fields five-'Mech Stars.
- **Your lance:** if it is four Clan 'Mechs, open **Support vehicle or Clan Star (F7)** in the
  lobby and pick a fifth Clan 'Mech. A free pilot is assigned automatically; with a company
  deployed, the 'Mech and pilot come from your company.
- **Limit:** a lance with any Inner Sphere 'Mech or a vehicle stays at four. The host enforces
  this when the match starts.
- **In combat:** the fifth 'Mech gets its own start point next to the lance and a fifth
  portrait in the pilot tray.

Clan 'Mech models are by the artists credited in the bundle's
`Attributions for CAB-Clan.txt` (Piranha Games, IonRaptor, Lt. Shade, GentlePayload,
SirMortimer, Transient74, FrostRaptor and others), used under the bundle's licence.
