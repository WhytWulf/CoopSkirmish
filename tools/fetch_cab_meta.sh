#!/usr/bin/env bash
# Fetch the CAB-Clan Mech manifest and hardpoint metadata into reference/cab/ (git-ignored)
# for tools/gen_clan.py. Only small JSON metadata; no models.
set -euo pipefail
repo=BattletechModders/Community-Asset-Bundle-Clan-Mech
raw="https://raw.githubusercontent.com/$repo/master/CAB-Clan%20Mech"
out="$(dirname "$0")/../reference/cab"
mkdir -p "$out/hardpoints"
curl -fsS "$raw/mod.json" -o "$out/mod.json"
curl -fsS "https://api.github.com/repos/$repo/git/trees/master?recursive=1" \
  | python3 -I -c 'import json,sys; [print(e["path"].split("/")[-1]) for e in json.load(sys.stdin)["tree"] if "/hardpoints/" in e["path"] and e["type"]=="blob"]' \
  | while read -r name; do curl -fsS "$raw/hardpoints/$name" -o "$out/hardpoints/$name"; done
echo "$(ls "$out/hardpoints" | wc -l) hardpoint files in $out"
