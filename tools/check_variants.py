"""Offline check of VariantTable.cs: mirrors VariantBuilder's slot placement and tonnage
balance against the stock JSON in reference/data. Bases only in DLC bundles are skipped.
Reports weapons that fit nowhere and variants over tonnage even at half armor."""
import json, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
R = os.path.join(ROOT, "reference", "data")
src = open(os.path.join(ROOT, "src", "CoopSkirmish", "VariantTable.cs")).read()
codes = dict(re.findall(r'\{ "(\w+)", "((?:Weapon|Ammo)_[^"]+)" \}',
                        open(os.path.join(ROOT, "src", "CoopSkirmish", "VariantBuilder.cs")).read()))


def comp(cid):
    for d in ("weapon", "ammunitionBox", "heatsinks", "jumpjets"):
        p = os.path.join(R, d, cid + ".json")
        if os.path.exists(p):
            j = json.load(open(p, encoding="utf-8-sig"))
            return j["Tonnage"], j["InventorySize"]
    return None


LOC = {"H": "Head", "CT": "CenterTorso", "LT": "LeftTorso", "RT": "RightTorso", "LA": "LeftArm", "RA": "RightArm",
       "LL": "LeftLeg", "RL": "RightLeg"}
OV = {"LeftArm": ["LeftTorso", "CenterTorso", "RightTorso"], "RightArm": ["RightTorso", "CenterTorso", "LeftTorso"],
      "Head": ["CenterTorso", "LeftTorso", "RightTorso"], "CenterTorso": ["LeftTorso", "RightTorso"],
      "LeftTorso": ["CenterTorso", "LeftLeg", "LeftArm", "RightTorso"],
      "RightTorso": ["CenterTorso", "RightLeg", "RightArm", "LeftTorso"],
      "LeftLeg": ["LeftTorso", "CenterTorso"], "RightLeg": ["RightTorso", "CenterTorso"]}
problems = checked = skipped = 0
for m in re.finditer(r'V\("([^"]+)", "([^"]+)", (\d+), "([^"]+)"(.*?)\),', src):
    base, var, year, load, rest = m.groups()
    p = os.path.join(R, "mech", f"mechdef_{base}.json")
    if not os.path.exists(p):
        skipped += 1
        continue
    mech = json.load(open(p, encoding="utf-8-sig"))
    ch = json.load(open(os.path.join(R, "chassis", mech["ChassisID"] + ".json"), encoding="utf-8-sig"))
    slots = {l["Location"]: l["InventorySlots"] for l in ch["Locations"]}
    used = {k: 0 for k in slots}
    kt = 0
    for i in mech["inventory"]:
        if i["ComponentDefType"] in ("Weapon", "AmmunitionBox", "HeatSink", "JumpJet"):
            continue
        c = comp(i["ComponentDefID"]) or (0, 1)
        used[i["MountedLocation"]] += c[1]
        kt += c[0]
    jj = int(re.search(r"jj: (\d+)", rest).group(1)) if "jj:" in rest else 0
    jj = min(jj, ch.get("MaxJumpjets", 0))
    parts = [(LOC[g.split(":")[0].strip()], codes[c.strip()]) for g in load.split(";") for c in g.split(":")[1].split(",")]
    jjid = next((i["ComponentDefID"] for i in mech["inventory"] if i["ComponentDefType"] == "JumpJet"),
                "Gear_JumpJet_Generic_Standard" if ch["Tonnage"] <= 55 else
                "Gear_JumpJet_Generic_Heavy" if ch["Tonnage"] <= 85 else "Gear_JumpJet_Generic_Assault")
    legs = ["LeftLeg", "RightLeg", "LeftTorso", "RightTorso", "CenterTorso"]
    parts += [(legs[i % 5], jjid) for i in range(jj)]
    placed, drops = [], []
    for loc, cid in parts:
        t, sz = comp(cid)
        for l in [loc] + OV[loc]:
            if slots[l] - used[l] >= sz:
                used[l] += sz
                placed.append(t)
                break
        else:
            drops.append(cid)
    armor = sum(l["AssignedArmor"] + max(0, l["AssignedRearArmor"]) for l in mech["Locations"]) / 80
    over = ch["InitialTonnage"] + kt + sum(placed) + armor - ch["Tonnage"]
    checked += 1
    if drops or over > armor * 0.5:
        problems += 1
        print(var, base, "drops:", drops, f"over {over:.1f}t" if over > 0 else "")
print(f"checked {checked}, skipped {skipped} (DLC bases), problems {problems}")
sys.exit(1 if problems else 0)
