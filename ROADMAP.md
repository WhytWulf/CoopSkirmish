# Roadmap

Wish list from play-testing on 2026-10-25, smallest first.

## 1. Clearer turn order (done in 0.3.0, not yet play-tested)

Make it obvious whose turn it is, who is next, and which mech is up.

- A panel listing the coming activations in order: player name, mech, and
  whether it is a human or the AI.
- Highlight the local player's next mech, and say when it's their turn.
- Not done: a sound when your turn comes up.

## 2. Mission variety (first part done in 0.4.0, not yet play-tested)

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

## 3. Persistent campaign between skirmishes

A series of skirmishes that feels like a campaign: pilots and money carry over.

- A save file per company, kept by the host. It holds each player's pilots
  (experience, skills, injuries), mechs (and possibly damage), and C-bills.
- Players are matched to their entry when they join, by their multiplayer
  identity.
- After each mission: pay out C-bills, award pilot experience, and record
  injuries, deaths and mech losses.
- Between missions: spend experience on pilot skills, and spend C-bills to
  repair, buy or replace mechs within the lance budget.
- Open questions:
  - Who owns the save if the host changes?
  - Do players spend money and experience on their own, or as a shared company?
  - How much campaign economy to copy (salaries, repair times) versus keep simple?
