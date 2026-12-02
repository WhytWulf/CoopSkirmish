# Roadmap

Wish list from play-testing on 2026-10-25, smallest first.

## 1. Clearer turn order (done in 0.3.0, play-tested 2026-10-29)

Make it obvious whose turn it is, who is next, and which mech is up.

- A panel listing the coming activations in order: player name, mech, and
  whether it is a human or the AI.
- Highlight the local player's next mech, and say when it's their turn.
- Not done: a sound when your turn comes up.

## 2. Mission variety (first part done in 0.4.0, play-tested 2026-10-29)

Skirmish is a deathmatch on skirmish maps. The campaign's contract types
(for example Assassinate, Defend Base, Capture Base, Escort, Destroy Base) have
their own encounter layers, objectives and AI behaviour on the same biomes.

- Find out which contract types load cleanly in a network game, and which
  maps carry them.
- Map the humans onto the campaign's player and employer-side teams, and the AI
  onto the target and target-ally teams.
- Add a mission-type picker to the co-op panel, with "Skirmish" as the default.
- Risks: scripted dialogue and camera events assume one player; some
  objectives may only check Player 1's units.
- Done in 0.4.0: Battle, Assassinate, Ambush Convoy, Destroy Base.
- Next: Capture Base, Defend Base and Rescue once those four play well; a map
  picker; including DLC content when every player owns it.

## 3. Persistent campaign between skirmishes (stages A-C done)

A series of skirmishes that feels like a campaign: pilots and money carry over.

Decided 2026-10-26:
- Each player keeps their own company save on their own machine and brings it
  to any lobby. Anyone can host.
- C-bills and experience are per player; each player runs their own lance.
- Full economy, close to the single-player campaign: mission pay, pilot
  experience and skill training, injuries and healing time, repair and refit
  costs and time, salaries and upkeep, salvage, and a store.

Stages (A and B built in 0.5.0, C in 0.6.0; play-tested 2026-10-29):
- A: company save and roster, deploy the company lance from the lobby, and
  after each mission record pay, experience, injuries, deaths and mech damage.
- B: skill training, repairs and refits that take time, salaries and upkeep.
- C: salvage after missions and a store, refits (swapping components), selling
  mechs, and buying new ones.
- Later: company options from the campaign's difficulty settings, med-bay and
  mech-bay upgrades, rare salvage (SP swaps some salvaged parts for rarer ones),
  storing mechs without upkeep, a per-killer salvage split.

## 4. Operations: several missions in one session (investigating)

Optional. The host picks "Single mission" (the default) or "Operation" in the
co-op panel. An operation is 2-5 campaign missions in a row, on one map where
possible, with damage and injuries carried between them and a bonus for
finishing. Players stay together between missions instead of going back to the
game browser. Details and open questions: `spec/13-operations.md`.

- Next: a logging build to see when the game drops the network after a mission.

## Feedback from 2026-11-07

In the agreed order:

1. Solid window backgrounds (done in 0.7.0). Every mod window now uses one solid,
   flat skin with an amber title rule instead of Unity's see-through default.
   Later: a more modern look across the board, built on that skin.
2. Post-combat report (done in 0.7.0). The after-action screen shows a Combat tab
   for every co-op mission: kills and damage per unit and player, losses, a top
   gun, and a kill feed by round. The company report moved to a Company tab.
3. Spawn fix (done in 0.7.0). Humans 2-4 could start in a pocket ringed by
   cliffs. Their spawn points now have to be reachable on foot from Player 1's
   start (spec/05 section 2.4).
4. More weapons (built in 0.8.0, see spec/14). 21 weapons, 9 ammo types and
   Artemis IV, all using base-game models: Light/Rotary ACs, Light/Heavy Gauss,
   Light/Heavy MGs, Light/Heavy PPCs, ER Flamer, Plasma Rifle, Streak SRMs (lock or
   nothing), MRMs, Rocket Launchers, an iNarc beacon and Inferno SRM ammo. They are
   in every company store, and AI mechs can get field refits that use them.
   Still to do: choosing ammo in combat (needs a sync channel), MRM 30/40, and
   refits for campaign-mission AI. The original note was: First make sure what the game already has (Narc, TAG, Inferno,
   LB-X, Ultra ACs, COIL, ER and pulse lasers, Snub PPC) shows up in the store and
   on AI lances; then add Streak SRMs, Inferno SRM ammo, MRMs, ATMs and others.
   Look at BattletechModders' CustomAmmoCategories before writing our own.
5. Aerospace support: a recon flyover that reveals an area for a round, and a
   bombing run that hits an area, a few uses per mission. **Built in 0.9.0, not yet
   play-tested** (spec/15).
6. Vehicles on the player side (for example the LRM Carrier). **Built in 0.10.0, not yet
   play-tested** (spec/16). CustomUnits was not needed: the engine already spawns player
   vehicles, and five HUD casts are patched.
7. Clan and omni mechs. Use the community Clan mech models
   (github.com/BattletechModders/Community-Asset-Bundle-Clan-Mech) if their licence
   and loader allow it, plus Clan technology and omni variants with pod space.
   **Built in 0.11.0, not yet play-tested** (spec/17). The licence allows it if players
   install the CAB themselves, unchanged. 30 Clan variants, 6 Clan Stars and 24 Clan weapons.

## Requested 2026-11-09
- **Larger battle maps and weather: built in 0.16.0** (spec/19). Normal / Large / Huge battle
  areas with spread spawns; Random-by-biome or chosen weather with Severe variants. Awaiting
  play-test.
- **Procedural maps:** declined for now (huge effort, no map tools exist); a short research
  spike may follow once random operations, size and weather are tested.


## Requested 2026-11-09 (later)
- **Five-unit Clan Stars: built in 0.17.0.** Inner Sphere lances 4, Clan Stars 5 (enemy always;
  player when the lance is all Clan 'Mechs). Awaiting play-test.
- **Variants and era (spec/20):** steps 1-3 built in 0.18.0-0.19.0 (128 canon variants, AI variety,
  era, faction/role generated lances). DLC sharing in 0.20.0, 55 more Clan Omni configs in 0.21.0, era for the lobby and store in 0.22.0. spec/20 complete; next: play-test.
- **Original request:** more mech variants and lances, more preset loadouts, an era selector (Star League,
  Succession Wars, Clan Invasion, ComStar...) that limits units to their era, and faction /
  role presets (e.g. Clan Ghost Bear, recon, assault).

## Requested 2026-11-19
- **Native UI (spec/22):** build mod windows from the game's own widgets. Order: A popups →
  B co-op settings as rows in the lobby's settings panel → C full screens (Company, then the
  campaign map), with D (game fonts and colours on the IMGUI combat overlays) as a stopgap.
  **0.24.0:** the Join window is now the game's popup, opened from a copied Join button, and
  `UiProbe.log` records the lobby, browser and popup layouts for step B. Play-tested OK 2026-11-19.
  **0.25.0:** the Co-op vs AI settings are a native panel on the right of the lobby, built
  from copies of the lobby's own dropdowns, checkboxes and buttons. Tested and fixed through 0.25.2.
  **0.26.0:** sell and dismiss confirmations use the game's popup, and the plain windows use
  the game's fonts. **0.27.0:** the Company screen is native (all tabs), with the plain window
  as the fallback. Untested.
- **Campaign map (spec/21):** our own star map built from the 256 star systems: travel days
  and jump costs like single player (passing days automatically), seeded contracts per
  system, and per-player negotiation, as a "Campaign" lobby mode. **0.28.0:** first cut built
  (lobby Mode → Campaign, STAR MAP / F9: start system, contracts, negotiation, travel,
  reputation; guests follow the host). **0.28.1:** fixed missions not loading, UI at 85%. Play-tested OK 2026-11-19 (solo host).
