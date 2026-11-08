#!/usr/bin/env python3
"""Generate the Clan mech pack, a data-only companion mod (spec/17).

Writes src/CoopClan/: chassis, mech and lance defs for Clan OmniMechs and second-line
'Mechs that use the 3D models of the community asset bundle "CAB-Clan Mech". The
CAB is never copied or repackaged: players install it themselves, and this pack's
mod.json depends on it. The stats and loadouts are this mod's own tables below.

The generator reads the CAB's hardpoint metadata (weapon-slot counts and the
weapon kinds each slot can show) from reference/cab/, fetched by
tools/fetch_cab_meta.sh. The output is committed, so a build needs neither.
"""
import json
import os
import re
import shutil
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "src", "CoopClan")
CAB = os.path.join(ROOT, "reference", "cab")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import gen_weapons  # noqa: E402  (its tables; main() is not run)

PACK_VERSION = "1.1.0"
CAB_NAME = "CAB-Clan Mech"
LOCATIONS = ["Head", "LeftArm", "LeftTorso", "CenterTorso", "RightTorso", "RightArm", "LeftLeg", "RightLeg"]
CODES = {"HD": "Head", "LA": "LeftArm", "LT": "LeftTorso", "CT": "CenterTorso", "RT": "RightTorso", "RA": "RightArm",
         "LL": "LeftLeg", "RL": "RightLeg"}
CAB_LOCATION = {"head": "Head", "leftarm": "LeftArm", "lefttorso": "LeftTorso", "centertorso": "CenterTorso",
                "righttorso": "RightTorso", "rightarm": "RightArm"}
SLOTS = {"Head": 1, "LeftArm": 8, "LeftTorso": 10, "CenterTorso": 4, "RightTorso": 10, "RightArm": 8, "LeftLeg": 4,
         "RightLeg": 4}
# Tabletop internal structure by tonnage: head, centre torso, side torso, arm, leg. HBS uses x5 (head 16).
STRUCTURE = {
    20: (3, 6, 5, 3, 4), 25: (3, 8, 6, 4, 6), 30: (3, 10, 7, 5, 7), 35: (3, 11, 8, 6, 8), 40: (3, 12, 10, 6, 10),
    45: (3, 14, 11, 7, 11), 50: (3, 16, 12, 8, 12), 55: (3, 18, 13, 9, 13), 60: (3, 20, 14, 10, 14),
    65: (3, 21, 15, 10, 15), 70: (3, 22, 15, 11, 15), 75: (3, 23, 16, 12, 16), 80: (3, 25, 17, 13, 17),
    85: (3, 27, 18, 14, 18), 90: (3, 29, 19, 15, 19), 95: (3, 30, 20, 16, 20), 100: (3, 31, 21, 17, 21),
}
# Stock movement and pathing defs by walking MP (reused by id, not copied).
MOVEDEF = {3: "movedef_atlas_AS7-D", 4: "movedef_battlemaster_BLR-1G", 5: "movedef_griffin_GRF-1N",
           6: "movedef_commando_COM-2D", 7: "movedef_jenner_JR7-D", 8: "movedef_locust_LCT-1V"}
ARMOR_PER_TON = 80

STOCK_AMMO = {"A_LRM": "Ammo_AmmunitionBox_Generic_LRM", "A_SRM": "Ammo_AmmunitionBox_Generic_SRM",
              "A_AC2": "Ammo_AmmunitionBox_Generic_AC2", "A_AC5": "Ammo_AmmunitionBox_Generic_AC5",
              "A_AC10": "Ammo_AmmunitionBox_Generic_AC10", "A_AC20": "Ammo_AmmunitionBox_Generic_AC20",
              "A_GAUSS": "Ammo_AmmunitionBox_Generic_GAUSS", "A_MG": "Ammo_AmmunitionBox_Generic_MG",
              "A_SSRM": "Ammo_AmmunitionBox_CoopStreakSRM"}
DHS = "Gear_Coop_ClanDHS"


def weight_class(tons):
    return "LIGHT" if tons <= 35 else "MEDIUM" if tons <= 55 else "HEAVY" if tons <= 75 else "ASSAULT"


CLASS = {
    # stability, radius, pathing, LOS height, stock icon
    "LIGHT": (100, 4, "pathingdef_light", 10, "uixTxrIcon_jenner"),
    "MEDIUM": (130, 5, "pathingdef_medium", 12, "uixTxrIcon_centurion"),
    "HEAVY": (160, 8, "pathingdef_heavy", 14, "uixTxrIcon_catapult"),
    "ASSAULT": (200, 8, "pathingdef_assault", 17, "uixTxrIcon_atlas"),
}

# --- The mechs. Loadouts are this mod's own, after the classic tabletop configurations. ---
# cab: hardpoint file suffix; walk MP; jump jets; armour fraction; omni; icon override; variants:
#   name -> {location code: [weapon codes / ammo codes]}, "hs": extra Clan double heat sinks.
MECHS = [
    dict(id="kitfox", name="Kit Fox", alias="Uller", cab="kitfox", tons=30, mp=6, jj=0, armor=0.8, omni=True,
         role="Recon & Skirmisher", details="A fast light OmniMech whose pods make it equally at home scouting or hunting.",
         variants={"Prime": {"LA": ["ERLL"], "RA": ["UAC5", "SSRM4"], "LT": ["A_AC5"], "RT": ["A_SSRM"], "hs": 1},
                   "A": {"LA": ["ERML", "ERML"], "RA": ["ERML", "ERML"], "LT": ["SRM6"], "RT": ["A_SRM"], "hs": 9}}),
    dict(id="adder", name="Adder", alias="Puma", cab="adder", tons=35, mp=6, jj=0, armor=0.85, omni=True,
         role="Fire Support", details="A light OmniMech that carries the firepower of a medium: its Prime mounts twin ER PPCs.",
         variants={"Prime": {"LA": ["ERPPC"], "RA": ["ERPPC"], "CT": ["Flamer"], "hs": 4},
                   "A": {"LA": ["LPL"], "RA": ["LPL"], "HD": ["ERSL"], "hs": 3}}),
    dict(id="mistlynx", name="Mist Lynx", alias="Koshi", cab="mistlynx", tons=25, mp=7, jj=5, armor=0.8, omni=True,
         role="Scout", details="A jump-capable scout OmniMech with a sting in its tail.",
         variants={"Prime": {"LA": ["ERML", "ERML"], "RA": ["SRM6", "MG"], "LT": ["A_SRM"], "RT": ["A_MG"], "hs": 0}}),
    dict(id="iceferret", name="Ice Ferret", alias="Fenris", cab="iceferret", tons=45, mp=8, jj=0, armor=0.7, omni=True,
         role="Striker", details="Fast and lightly armoured, the Ice Ferret strikes hard and runs.",
         variants={"Prime": {"LA": ["ERML", "ERSL"], "RA": ["ERML", "ERSL"], "CT": ["ERLL"], "hs": 4}}),
    dict(id="viper", name="Viper", alias="Dragonfly", cab="viper", tons=40, mp=7, jj=6, armor=0.8, omni=True,
         role="Skirmisher", details="A nimble medium OmniMech built around clusters of ER medium lasers.",
         variants={"Prime": {"LA": ["ERML", "ERML", "ERSL"], "RA": ["ERML", "ERML", "ERSL"], "hs": 5}}),
    dict(id="shadowcat", name="Shadow Cat", alias="Shadow Cat", cab="shadowcat", tons=45, mp=6, jj=5, armor=0.8, omni=True,
         role="Sniper", details="A long-range hunter: a Gauss rifle on a fast, jump-capable frame.",
         variants={"Prime": {"LA": ["Gauss"], "RA": ["ERML", "ERML"], "LT": ["A_GAUSS"], "RT": ["A_GAUSS"], "hs": 1}}),
    dict(id="stormcrow", name="Stormcrow", alias="Ryoken", cab="stormcrow", tons=55, mp=6, jj=0, armor=0.85, omni=True,
         role="Skirmisher", details="One of the most common Clan OmniMechs: fast, tough and well armed.",
         variants={"Prime": {"LA": ["ERLL", "ERML"], "RA": ["ERLL", "ERML", "ERML"], "LT": ["SRM6"], "RT": ["A_SRM"], "hs": 6},
                   "A": {"LA": ["UAC10"], "RA": ["UAC10"], "LT": ["A_AC10", "A_AC10"], "RT": ["ERML"], "hs": 2}}),
    dict(id="nova", name="Nova", alias="Black Hawk", cab="nova", tons=50, mp=5, jj=5, armor=0.8, omni=True,
         role="Brawler", details="Its Prime carries twelve ER medium lasers and very little else.",
         variants={"Prime": {"LA": ["ERML"] * 6, "RA": ["ERML"] * 6, "hs": 8}}),
    dict(id="hellbringer", name="Hellbringer", alias="Loki", cab="hellbringer", tons=65, mp=6, jj=0, armor=0.75, omni=True,
         role="Striker", details="A fast heavy OmniMech that trades armour for a crushing alpha strike.",
         variants={"Prime": {"LA": ["ERPPC", "ERML"], "RA": ["ERPPC", "SRM6"], "RT": ["MG", "MG"], "LT": ["A_SRM", "A_MG"],
                             "hs": 7}}),
    dict(id="maddog", name="Mad Dog", alias="Vulture", cab="maddog", tons=60, mp=6, jj=0, armor=0.8, omni=True,
         role="Fire Support", details="Twin LRM 20 racks over long, beak-like arms full of lasers.",
         variants={"Prime": {"LA": ["LPL", "ERML"], "RA": ["LPL", "ERML"], "LT": ["LRM20", "A_LRM"], "RT": ["LRM20", "A_LRM"],
                             "hs": 4},
                   "A": {"LA": ["ERLL", "ERML"], "RA": ["ERLL", "ERML"], "LT": ["SRM6", "SRM6"], "RT": ["SRM6", "SRM6"],
                         "CT": ["A_SRM", "A_SRM"], "hs": 12}}),
    dict(id="madcat", name="Timber Wolf", alias="Mad Cat", cab="madcat", tons=75, mp=5, jj=0, armor=0.85, omni=True,
         role="Main Battle 'Mech", details="The OmniMech that broke the Inner Sphere: lasers, missiles and speed in one frame.",
         variants={"Prime": {"LA": ["ERLL", "ERML"], "RA": ["ERLL", "ERML"], "LT": ["LRM20", "A_LRM"], "RT": ["LRM20", "A_LRM"],
                             "HD": ["MG"], "CT": ["MG", "A_MG"], "hs": 6},
                   "A": {"LA": ["ERLL", "ERML"], "RA": ["ERLL", "ERML"], "LT": ["SRM6", "SRM6", "A_SRM"],
                         "RT": ["SRM6", "SRM6", "A_SRM"], "hs": 11},
                   "B": {"LA": ["Gauss", "ERML"], "RA": ["Gauss", "ERML"], "LT": ["A_GAUSS", "A_GAUSS"],
                         "RT": ["LRM10", "A_LRM"], "hs": 1}}),
    dict(id="summoner", name="Summoner", alias="Thor", cab="summoner", tons=70, mp=5, jj=5, armor=0.8, omni=True,
         role="Main Battle 'Mech", details="A jump-capable heavy OmniMech that mixes a PPC, an autocannon and missiles.",
         variants={"Prime": {"LA": ["ERPPC"], "RA": ["LRM15"], "LT": ["UAC10", "A_AC10"], "RT": ["ERML"], "CT": ["A_LRM"],
                             "hs": 5}}),
    dict(id="ebonjaguar", name="Ebon Jaguar", alias="Cauldron-Born", cab="ebonjaguar", tons=65, mp=5, jj=0, armor=0.85,
         omni=True, role="Skirmisher", details="A heavy OmniMech prized for its compact, well-protected weapons.",
         variants={"Prime": {"LA": ["ERLL", "ERSL"], "RA": ["UAC10"], "LT": ["LRM10", "A_LRM"], "RT": ["ERML", "A_AC10"],
                             "hs": 5}}),
    dict(id="linebacker", name="Linebacker", alias="Linebacker", cab="linebacker", tons=65, mp=6, jj=0, armor=0.8, omni=True,
         role="Striker", details="A fast heavy OmniMech built to run down and burn out lighter prey.",
         variants={"Prime": {"LA": ["ERLL", "ERML"], "RA": ["ERLL"], "LT": ["ERML", "ERML"], "RT": ["ERML"], "hs": 8}}),
    dict(id="gargoyle", name="Gargoyle", alias="Man O' War", cab="gargoyle", tons=80, mp=5, jj=0, armor=0.85, omni=True,
         role="Brawler", details="Fast for an assault 'Mech, with arms that can mount almost anything.",
         variants={"Prime": {"LA": ["ERLL", "ERML", "ERML"], "RA": ["ERLL", "ERML", "ERML"], "LT": ["LRM15"],
                             "RT": ["A_LRM"], "hs": 8}}),
    dict(id="executioner", name="Executioner", alias="Gladiator", cab="executioner", tons=95, mp=4, jj=4, armor=0.85,
         omni=True, role="Juggernaut", details="A jump-capable assault OmniMech with a Gauss rifle and a wall of lasers.",
         variants={"Prime": {"LA": ["Gauss", "ERML"], "RA": ["ERLL", "ERML", "ERML", "MPL", "MPL"], "LT": ["A_GAUSS", "A_GAUSS"],
                             "RT": ["ERML"], "hs": 10}}),
    dict(id="warhawk", name="Warhawk", alias="Masakari", cab="warhawk", tons=85, mp=4, jj=0, armor=0.85, omni=True,
         role="Sniper", details="Four ER PPCs make the Warhawk's Prime one of the deadliest 'Mechs at range.",
         variants={"Prime": {"LA": ["ERPPC", "ERPPC"], "RA": ["ERPPC", "ERPPC"], "RT": ["LRM10"], "LT": ["A_LRM"], "hs": 12}}),
    dict(id="direwolf", name="Dire Wolf", alias="Daishi", cab="direwhale", tons=100, mp=3, jj=0, armor=0.9, omni=True,
         role="Juggernaut", details="The Clans' great assault OmniMech: slow, enormous and bristling with weapons.",
         variants={"Prime": {"LA": ["UAC5", "ERLL", "ERML", "ERML"], "RA": ["UAC5", "ERLL", "ERML", "ERML"], "LT": ["LRM10", "A_LRM"],
                             "CT": ["ERML"], "RT": ["A_AC5", "A_AC5"], "hs": 9}}),
    # Second-line 'Mechs: fixed weapons.
    dict(id="hunchbackiic", name="Hunchback IIC", alias=None, cab="hunchbackiic", tons=50, mp=4, jj=4, armor=0.8, omni=False,
         icon="uixTxrIcon_hunchback", role="Brawler", details="Two heavy autocannons on a jump-capable frame.",
         variants={"": {"LT": ["UAC20", "A_AC20"], "RT": ["UAC20", "A_AC20"], "LA": ["ERSL"], "RA": ["ERSL"], "hs": 0}}),
    dict(id="riflemaniic", name="Rifleman IIC", alias=None, cab="riflemaniic", tons=65, mp=4, jj=0, armor=0.8, omni=False,
         role="Fire Support", details="A Clan rebuild of the classic anti-aircraft 'Mech.",
         variants={"": {"LA": ["ERLL", "UAC5"], "RA": ["ERLL", "UAC5"], "LT": ["A_AC5"], "RT": ["A_AC5"], "hs": 5}}),
    dict(id="warhammeriic", name="Warhammer IIC", alias=None, cab="warhammeriic", tons=80, mp=4, jj=0, armor=0.85, omni=False,
         role="Brawler", details="Twin ER PPCs, a cluster of lasers and an SRM 6.",
         variants={"": {"LA": ["ERPPC"], "RA": ["ERPPC"], "LT": ["ERML", "ERML"], "RT": ["SRM6", "A_SRM"], "CT": ["ERSL"],
                        "hs": 9}}),
    dict(id="marauderiic", name="Marauder IIC", alias=None, cab="marauderiic", tons=85, mp=4, jj=0, armor=0.85, omni=False,
         icon="uixTxrIcon_marauder", role="Main Battle 'Mech", details="The Marauder's silhouette with Clan firepower.",
         variants={"": {"LA": ["ERPPC", "ERML"], "RA": ["ERPPC", "ERML"], "RT": ["UAC10", "A_AC10"], "LT": ["A_AC10"],
                        "hs": 9}}),
    dict(id="highlanderiic", name="Highlander IIC", alias=None, cab="highlanderiic", tons=90, mp=3, jj=3, armor=0.9,
         omni=False, icon="uixTxrIcon_highlander", role="Juggernaut", details="A Gauss-armed assault 'Mech that can jump.",
         variants={"": {"LA": ["Gauss"], "RA": ["ERPPC"], "RT": ["LRM20", "A_LRM"], "LT": ["ERML", "ERML", "A_GAUSS", "A_GAUSS"],
                        "hs": 6}}),
    dict(id="kodiak", name="Kodiak", alias=None, cab="kodiak", tons=100, mp=4, jj=0, armor=0.9, omni=False,
         role="Juggernaut", details="A brawler with claws: an Ultra AC/20 and a forest of ER medium lasers.",
         variants={"": {"LA": ["ERML"] * 4, "RA": ["ERML"] * 4, "LT": ["UAC20"], "RT": ["A_AC20", "A_AC20"], "CT": ["SSRM6"],
                        "LL": ["A_SSRM"], "hs": 8}}),
]

# More OmniMech pod configurations (spec/20 step 5), after the tabletop A/B/C/D configurations, adapted to the
# weapons this pack has. Each stays within about a ton of its Prime's pod weight (weapons, ammo and heat sinks)
# and inside the weapon slots its model shows. Merged into MECHS below.
OMNI_CONFIGS = {
    "kitfox": {"B": {"LA": ["ERLL"], "RA": ["UAC5"], "LT": ["A_AC5"], "RT": ["SRM4", "A_SRM"], "hs": 2},
               "C": {"LA": ["LRM10", "ERML"], "RA": ["LRM10", "ERML"], "LT": ["ERML", "A_LRM"], "RT": ["ERML", "A_LRM"], "hs": 5},
               "D": {"LA": ["ERPPC"], "RA": ["ERML", "ERML"], "LT": ["SSRM2"], "RT": ["A_SSRM"], "hs": 6}},
    "adder": {"B": {"LA": ["Gauss"], "LT": ["A_GAUSS"], "RA": ["ERML"], "HD": ["ERSL"], "hs": 2},
              "C": {"LA": ["LRM15"], "RA": ["LRM15"], "LT": ["A_LRM"], "RT": ["A_LRM"], "HD": ["ERML"], "CT": ["ERML"], "hs": 5},
              "D": {"RA": ["UAC5"], "LA": ["ERLL"], "RT": ["A_AC5"], "HD": ["ERML"], "hs": 3}},
    "mistlynx": {"A": {"LA": ["ERLL"], "RA": ["ERML", "ERML"]},
                 "B": {"LA": ["SRM4", "SRM4"], "RA": ["SSRM2", "MG"], "LT": ["A_SRM"], "RT": ["A_SSRM"], "HD": ["ERSL"]},
                 "C": {"RA": ["LRM10"], "LA": ["ERML", "ERML"], "LT": ["A_LRM"]},
                 "D": {"RA": ["UAC2"], "LT": ["A_AC2"]}},
    "iceferret": {"A": {"LA": ["ERML", "ERML"], "RA": ["ERML", "ERML"], "CT": ["ERPPC"], "hs": 1},
                  "B": {"RA": ["UAC5"], "LA": ["ERML", "ERML"], "LT": ["A_AC5"], "hs": 1},
                  "C": {"LA": ["LRM10"], "RA": ["LRM10"], "LT": ["A_LRM"], "RT": ["A_LRM"], "HD": ["ERML"], "CT": ["ERML"], "hs": 2},
                  "D": {"LA": ["SSRM6"], "RA": ["SSRM6"], "LT": ["A_SSRM"], "RT": ["A_SSRM"], "HD": ["ERML"], "hs": 2}},
    "viper": {"A": {"LA": ["ERLL"], "RA": ["ERLL"], "hs": 2},
              "B": {"LA": ["SRM6", "ERML"], "RA": ["SRM6", "ERML"], "LT": ["A_SRM"], "RT": ["A_SRM"], "hs": 3},
              "C": {"RA": ["UAC5"], "LT": ["A_AC5"], "LA": ["ERML", "ERML"]}},
    "shadowcat": {"A": {"LA": ["ERLL"], "RA": ["ERLL"], "LT": ["SRM6"], "RT": ["A_SRM"], "HD": ["ERSL"], "hs": 6},
                  "B": {"LA": ["LRM15", "ERML"], "RA": ["LRM15", "ERML"], "LT": ["A_LRM"], "RT": ["A_LRM"], "hs": 6},
                  "C": {"RA": ["UAC10"], "LT": ["A_AC10", "A_AC10"], "LA": ["ERML", "ERML"], "hs": 3}},
    "stormcrow": {"B": {"LA": ["LRM15", "ERML", "ERML"], "RA": ["LRM15", "ERML", "ERML"], "LT": ["A_LRM", "A_LRM"],
                        "RT": ["ERSL"], "hs": 6},
                  "C": {"LA": ["ERPPC"], "RA": ["ERPPC"], "HD": ["ERSL"], "hs": 7},
                  "D": {"LA": ["LPL"], "RA": ["LPL"], "LT": ["SSRM6"], "RT": ["A_SSRM"], "HD": ["ERSL"], "hs": 3}},
    "nova": {"A": {"LA": ["ERLL", "ERML", "ERML", "ERML"], "RA": ["ERLL", "ERML", "ERML", "ERML"], "hs": 6},
             "B": {"LA": ["LRM15", "ERML", "ERML", "ERML"], "RA": ["LRM15", "ERML", "ERML", "ERML"], "LT": ["A_LRM"],
                   "RT": ["A_LRM"], "hs": 5},
             "C": {"LA": ["UAC5", "ERML"], "RA": ["UAC5", "ERML"], "LT": ["A_AC5"], "RT": ["A_AC5"], "hs": 2}},
    "hellbringer": {"A": {"LA": ["ERLL", "ERML"], "RA": ["ERLL", "SSRM6"], "LT": ["A_SSRM"], "RT": ["ERML", "ERML"], "hs": 9},
                    "B": {"LA": ["UAC10", "ERML"], "RA": ["LRM15"], "LT": ["A_AC10", "A_AC10"], "RT": ["MG", "MG", "A_LRM"],
                          "HD": ["ERML"], "hs": 5},
                    "C": {"LA": ["ERPPC"], "RA": ["ERPPC"], "HD": ["ERML"], "CT": ["ERML"], "hs": 10}},
    "maddog": {"B": {"LA": ["ERPPC", "ERML"], "RA": ["ERPPC", "ERML"], "LT": ["LRM10", "A_LRM"], "RT": ["LRM10", "A_LRM"],
                     "CT": ["ERML"], "hs": 8},
               "C": {"LA": ["UAC5", "ERML"], "RA": ["UAC5", "ERML"], "LT": ["SSRM4", "A_AC5", "A_AC5"],
                     "RT": ["SSRM4", "A_SSRM"], "hs": 7},
               "D": {"LA": ["LPL", "ERML"], "RA": ["LPL", "ERML"], "LT": ["LRM15", "A_LRM"], "RT": ["LRM15", "A_LRM"], "hs": 7}},
    "madcat": {"C": {"LA": ["UAC5", "ERML"], "RA": ["UAC5", "ERML"], "LT": ["LRM10", "A_LRM"], "RT": ["A_AC5", "A_AC5"], "hs": 8},
               "D": {"LA": ["ERPPC", "ERML"], "RA": ["ERPPC", "ERML"], "LT": ["SSRM6", "A_SSRM"], "RT": ["SSRM6", "A_SSRM"],
                     "HD": ["ERSL"], "hs": 7}},
    "summoner": {"A": {"LA": ["ERPPC", "ERML"], "RA": ["ERPPC", "ERML"], "LT": ["LRM10", "A_LRM"], "hs": 9},
                 "B": {"LA": ["UAC10", "ERML"], "RA": ["LRM20", "ERML"], "LT": ["A_AC10", "A_AC10"], "RT": ["A_LRM", "A_LRM"],
                       "HD": ["ERSL"], "hs": 6},
                 "C": {"LA": ["LPL", "ERML"], "RA": ["LPL", "ERML"], "LT": ["SRM6", "A_SRM"], "RT": ["ERML"], "CT": ["ERML"],
                       "hs": 9}},
    "ebonjaguar": {"A": {"LA": ["ERPPC", "ERML"], "RA": ["ERPPC", "ERML"], "LT": ["ERML", "ERML"], "hs": 9},
                   "B": {"LA": ["LRM15", "ERML", "ERML"], "RA": ["UAC5", "ERML"], "LT": ["A_LRM", "A_AC5"], "RT": ["ERML"],
                         "HD": ["ERSL"], "hs": 8},
                   "C": {"LA": ["SSRM6", "ERML", "ERML"], "RA": ["SSRM6", "ERML", "ERML"], "LT": ["ERML", "ERML", "A_SSRM"],
                         "RT": ["A_SSRM"], "hs": 11}},
    "linebacker": {"A": {"LA": ["ERPPC", "ERML"], "RA": ["ERPPC"], "hs": 7},
                   "B": {"LA": ["UAC5", "ERML"], "RA": ["LRM15"], "LT": ["A_AC5", "A_LRM"], "RT": ["ERML", "ERML"],
                         "HD": ["ERSL"], "hs": 4},
                   "C": {"LA": ["SSRM4", "ERML"], "RA": ["SSRM4"], "LT": ["ERML", "ERML", "A_SSRM"], "RT": ["ERML", "ERML", "ERML"],
                         "hs": 9}},
    "gargoyle": {"A": {"LA": ["ERPPC", "ERML", "ERML"], "RA": ["ERPPC", "ERML", "ERML"], "RT": ["ERSL"], "hs": 8},
                 "B": {"LA": ["UAC10", "ERML"], "RA": ["LRM20", "ERML"], "LT": ["A_AC10", "A_AC10"], "RT": ["A_LRM", "A_LRM"],
                       "CT": ["ERSL"], "hs": 3},
                 "C": {"LA": ["LPL", "ERML", "ERML"], "RA": ["LPL", "ERML", "ERML"], "LT": ["SRM6", "A_SRM"],
                       "RT": ["SRM6", "A_SRM"], "CT": ["ERSL"], "hs": 3}},
    "executioner": {"A": {"LA": ["ERPPC", "ERML", "ERML"], "RA": ["LPL", "ERML", "ERML", "ERML", "ERML"], "LT": ["LRM15", "A_LRM"],
                          "RT": ["ERML", "ERML", "ERSL"], "hs": 11},
                    "B": {"LA": ["UAC20", "ERML"], "RA": ["ERML"] * 6, "LT": ["SSRM6", "A_AC20", "A_AC20"],
                          "RT": ["ERML", "A_SSRM"], "hs": 10},
                    "C": {"LA": ["Gauss", "ERML"], "RA": ["LPL", "ERML", "ERML", "ERML"], "LT": ["A_GAUSS", "A_GAUSS"],
                          "RT": ["ERML", "ERML"], "hs": 10}},
    "warhawk": {"A": {"LA": ["LPL", "LPL", "ERML"], "RA": ["LPL", "LPL", "ERML"], "LT": ["SRM6", "A_SRM"], "hs": 11},
                "B": {"LA": ["Gauss", "ERML"], "RA": ["Gauss", "ERML"], "LT": ["A_GAUSS", "A_GAUSS"],
                      "RT": ["LRM10", "A_GAUSS", "A_GAUSS", "A_LRM"], "hs": 6},
                "C": {"LA": ["UAC20", "ERML"], "RA": ["UAC20", "ERML"], "LT": ["A_AC20", "A_AC20"], "RT": ["A_AC20", "A_AC20"],
                      "HD": ["ERSL"], "hs": 9}},
    "direwolf": {"A": {"LA": ["Gauss", "ERML", "ERML", "ERML"], "RA": ["Gauss", "ERML", "ERML", "ERML"], "LT": ["A_GAUSS", "A_GAUSS"],
                       "RT": ["A_GAUSS", "A_GAUSS"], "CT": ["ERML"], "HD": ["ERSL"], "hs": 6},
                 "B": {"LA": ["UAC10", "ERLL", "ERML", "ERML"], "RA": ["UAC10", "ERLL", "ERML", "ERML"], "LT": ["A_AC10", "A_AC10"],
                       "RT": ["A_AC10", "A_AC10"], "HD": ["ERSL"], "hs": 5},
                 "C": {"LA": ["LPL", "LPL", "ERML", "ERML"], "RA": ["LPL", "LPL", "ERML", "ERML"],
                       "LT": ["LRM15", "LRM15", "A_LRM", "A_LRM"], "CT": ["ERSL"], "hs": 4}},
}
for _m in MECHS:
    _m["variants"].update(OMNI_CONFIGS.get(_m["id"], {}))

# A Clan Star is five units (an Inner Sphere lance is four). Budget brackets are set by hand: a Clan Star sits one bracket below an Inner Sphere lance of
# the same tonnage, because Clan technology outclasses it. None means unlimited budget only.
LANCES = [
    ("lancedef_coop_clan_light", "Clan Recon Star", "lance_bracket_low",
     ["kitfox_Prime", "adder_Prime", "mistlynx_Prime", "viper_Prime", "kitfox_A"]),
    ("lancedef_coop_clan_medium", "Clan Striker Star", "lance_bracket_med",
     ["stormcrow_Prime", "nova_Prime", "shadowcat_Prime", "iceferret_Prime", "stormcrow_A"]),
    ("lancedef_coop_clan_secondline", "Clan Garrison Star", "lance_bracket_med",
     ["hunchbackiic", "riflemaniic", "warhammeriic", "marauderiic", "hunchbackiic"]),
    ("lancedef_coop_clan_heavy", "Clan Battle Star", "lance_bracket_high",
     ["madcat_Prime", "maddog_Prime", "hellbringer_Prime", "summoner_Prime", "maddog_A"]),
    ("lancedef_coop_clan_mixed", "Clan Mixed Star", "lance_bracket_high",
     ["kodiak", "highlanderiic", "linebacker_Prime", "ebonjaguar_Prime", "madcat_A"]),
    ("lancedef_coop_clan_assault", "Clan Command Star", None,
     ["direwolf_Prime", "warhawk_Prime", "executioner_Prime", "gargoyle_Prime", "madcat_B"]),
]
PILOTS = ["pilot_kbeta_apex", "pilot_kbeta_arclight", "pilot_kbeta_buckshot", "pilot_kbeta_bulwark", "pilot_kbeta_kraken",
          "pilot_kbeta_mockingbird", "pilot_kbeta_ozone", "pilot_kbeta_paradise", "pilot_kbeta_showboat", "pilot_kbeta_sumo",
          "pilot_kbeta_wildfire", "pilot_kbeta_witness"]


def components():
    """Clan weapons and stock ammo: id -> (def type, tons, slots, mount)."""
    table = {}
    for w in gen_weapons.W:
        wid = w["Description"]["Id"]
        if wid.startswith("Weapon_Coop_C_"):
            table[wid[len("Weapon_Coop_C_"):]] = (wid, "Weapon", w["Tonnage"], w["InventorySize"], w["Category"])
    for code, aid in STOCK_AMMO.items():
        table[code] = (aid, "AmmunitionBox", 1, 1, None)
    return table


def cab_hardpoints(name):
    """The CAB's weapon slots by location: base name, and for each location a list of kinds per slot."""
    path = os.path.join(CAB, "hardpoints", f"hardpointdatadef_{name}.json")
    with open(path, encoding="utf-8-sig") as f:
        data = json.load(f)
    slots, bases = {}, set()
    for h in data["HardpointData"]:
        loc = CAB_LOCATION[h["location"]]
        kinds = []
        for group in h["weapons"]:
            k = set()
            for prefab in group:
                m = re.match(r"chrPrfWeap_([^_]+)_" + h["location"] + r"_.+_([a-z]+)\d+$", prefab, re.I)
                if m:
                    bases.add(m.group(1).lower())
                    k.add({"e": "Energy", "b": "Ballistic", "m": "Missile", "a": "AntiPersonnel"}[m.group(2)[0]])
            kinds.append(k)
        slots[loc] = kinds
    if len(bases) != 1:
        raise SystemExit(f"{name}: expected one prefab base, found {bases}")
    return data["ID"], bases.pop(), slots


def cab_prefabs():
    with open(os.path.join(CAB, "mod.json"), encoding="utf-8-sig") as f:
        manifest = json.load(f)["Manifest"]
    return {e["Path"].split("/")[-1].rsplit(".", 1)[0].lower(): e["Path"].split("/")[-1].rsplit(".", 1)[0]
            for e in manifest if e["Type"] == "Prefab" and e["Path"].split("/")[-1].lower().startswith("chrprfmech_")}


def mount(category):
    return {"AntiPersonnel": "AntiPersonnel"}.get(category, category)


def round5(x):
    return int(x // 5 * 5)


def build_mech(m, variant, loadout, table, prefabs, warnings):
    tons = m["tons"]
    wc = weight_class(tons)
    stability, radius, pathing, height, icon = CLASS[wc]
    icon = m.get("icon", icon)
    hp_id, base, cab_slots = cab_hardpoints(m["cab"])
    prefab = next((v for k, v in prefabs.items() if k.startswith(f"chrprfmech_{base}")), None)
    if prefab is None:
        raise SystemExit(f"{m['id']}: no CAB prefab for base {base}")
    suffix = f"_{variant}" if variant else ""
    key = m["id"] + suffix
    chassis_id = f"chassisdef_coop_c_{key}"
    mech_id = f"mechdef_coop_c_{key}"
    ui = f"{m['name']} {variant}".strip()

    hd, ct, st, arm, leg = STRUCTURE[tons]
    structure = {"Head": 16, "CenterTorso": ct * 5, "LeftTorso": st * 5, "RightTorso": st * 5, "LeftArm": arm * 5,
                 "RightArm": arm * 5, "LeftLeg": leg * 5, "RightLeg": leg * 5}

    # Place weapons and ammo where the table says, then heat sinks and jump jets in free slots.
    inventory = {loc: [] for loc in LOCATIONS}
    used = {loc: 0 for loc in LOCATIONS}
    equipment_tons = 0.0

    def put(loc, def_id, def_type, t, slots, mount_kind=None):
        nonlocal equipment_tons
        if used[loc] + slots > SLOTS[loc]:
            return False
        used[loc] += slots
        inventory[loc].append((def_id, def_type, mount_kind))
        equipment_tons += t
        return True

    for code, loc in CODES.items():
        for item in loadout.get(code, []):
            def_id, def_type, t, slots, category = table[item]
            if not put(loc, def_id, def_type, t, slots, category):
                raise SystemExit(f"{key}: {item} does not fit in {loc}")
    for _ in range(loadout.get("hs", 0)):
        if not any(put(loc, DHS, "HeatSink", 1, 2) for loc in
                   ("LeftTorso", "RightTorso", "CenterTorso", "LeftLeg", "RightLeg", "LeftArm", "RightArm")):
            raise SystemExit(f"{key}: no room for heat sinks")
    jet = ("Gear_JumpJet_Generic_Standard", 0.5) if tons <= 55 else ("Gear_JumpJet_Generic_Heavy", 1) if tons <= 85 \
        else ("Gear_JumpJet_Generic_Assault", 2)
    for _ in range(m["jj"]):
        if not any(put(loc, jet[0], "JumpJet", jet[1], 1) for loc in
                   ("LeftLeg", "RightLeg", "CenterTorso", "LeftTorso", "RightTorso")):
            raise SystemExit(f"{key}: no room for jump jets")

    # Hardpoints: one per CAB weapon slot; each weapon claims a slot that can show it.
    locations, loadout_locations, inv = [], [], []
    for loc in LOCATIONS:
        weapons = [(i, k) for i, k in enumerate(inventory[loc]) if k[1] == "Weapon"]
        kinds = list(cab_slots.get(loc, []))
        hardpoints = [None] * max(len(kinds), len(weapons))
        if len(weapons) > len(kinds):
            warnings.append(f"{key}: {loc} has {len(weapons)} weapons but the model shows {len(kinds)}")
        slot_of = {}
        for i, (_, _, category) in weapons:
            mk = mount(category)
            fit = next((s for s in range(len(hardpoints)) if hardpoints[s] is None
                        and (s >= len(kinds) or mk in kinds[s] or (mk == "AntiPersonnel" and kinds[s] & {"Energy", "Ballistic"}))), None)
            if fit is None:
                fit = next(s for s in range(len(hardpoints)) if hardpoints[s] is None)
                warnings.append(f"{key}: {loc} model has no slot showing {mk}; it falls back to another visual")
            hardpoints[fit] = mk
            slot_of[i] = fit
        hardpoints = [h or ("Energy" if not kinds or "Energy" in kinds[s] else sorted(kinds[s])[0])
                      for s, h in enumerate(hardpoints)]
        if not m["omni"]:
            # Fixed 'Mechs only get the hardpoints their weapons use.
            hardpoints = [h for s, h in enumerate(hardpoints) if s in slot_of.values()]
            remap = {s: n for n, s in enumerate(sorted(slot_of.values()))}
            slot_of = {i: remap[s] for i, s in slot_of.items()}

        max_armor = 45 if loc == "Head" else structure[loc] * 2
        torso = loc in ("LeftTorso", "RightTorso", "CenterTorso")
        if torso:
            front, rear = round5(max_armor * m["armor"] * 0.75), round5(max_armor * m["armor"] * 0.25)
        else:
            front, rear = round5(max_armor * m["armor"]), -1
        locations.append({"Location": loc, "Hardpoints": [{"WeaponMount": h, "Omni": m["omni"]} for h in hardpoints],
                          "Tonnage": 0, "InventorySlots": SLOTS[loc], "MaxArmor": max_armor,
                          "MaxRearArmor": structure[loc] if torso else -1, "InternalStructure": structure[loc]})
        loadout_locations.append({"DamageLevel": "Functional", "Location": loc, "CurrentArmor": front,
                                  "CurrentRearArmor": rear, "CurrentInternalStructure": structure[loc],
                                  "AssignedArmor": front, "AssignedRearArmor": rear})
        for i, (def_id, def_type, _) in enumerate(inventory[loc]):
            inv.append({"MountedLocation": loc, "ComponentDefID": def_id, "SimGameUID": None, "ComponentDefType": def_type,
                        "HardpointSlot": slot_of.get(i, -1), "GUID": None, "DamageLevel": "Functional",
                        "prefabName": None, "hasPrefabName": False})

    armor_points = sum(l["AssignedArmor"] + max(0, l["AssignedRearArmor"]) for l in loadout_locations)
    armor_tons = armor_points / ARMOR_PER_TON
    initial = (tons - equipment_tons - armor_tons) // 0.5 * 0.5
    if initial < tons * 0.1:
        raise SystemExit(f"{key}: overweight ({equipment_tons:.1f} t of equipment, {armor_tons:.1f} t of armour)")
    cost = int(tons * 110000 + equipment_tons * 60000)
    alias = f" ({m['alias']})" if m.get("alias") and m["alias"] != m["name"] else ""
    los = height
    chassis = {
        "Description": {"Cost": int(cost * 0.8), "Rarity": 5, "Purchasable": True, "Manufacturer": "Clan", "Model": "",
                        "UIName": m["name"], "Id": chassis_id, "Name": m["name"] + alias,
                        "Details": m["details"] + (" An OmniMech: every hardpoint takes any weapon." if m["omni"] else ""),
                        "Icon": icon},
        "MovementCapDefID": MOVEDEF[m["mp"]], "PathingCapDefID": pathing, "HardpointDataDefID": hp_id,
        "PrefabIdentifier": prefab, "PrefabBase": base, "Tonnage": tons, "InitialTonnage": initial, "weightClass": wc,
        "BattleValue": cost, "Heatsinks": 0, "TopSpeed": m["mp"] * 16, "TurnRadius": 90,
        "MaxJumpjets": m["mp"] if m["omni"] else m["jj"],
        "Stability": stability, "StabilityDefenses": [0, 0, 0, 0, 0, 0], "SpotterDistanceMultiplier": 1,
        "VisibilityMultiplier": 1, "SensorRangeMultiplier": 1, "Signature": 0, "Radius": radius,
        "PunchesWithLeftArm": False, "MeleeDamage": tons + 20, "MeleeInstability": tons, "MeleeToHitModifier": 0,
        "DFADamage": tons + 10, "DFAToHitModifier": 0, "DFASelfDamage": tons + 10, "DFAInstability": tons + 10,
        "Locations": locations,
        "LOSSourcePositions": [{"x": 0, "y": los, "z": 0}, {"x": 4, "y": los - 1, "z": -1}, {"x": -4, "y": los - 1, "z": -1}],
        "LOSTargetPositions": [{"x": 0, "y": los, "z": 0}, {"x": 4, "y": los - 1, "z": -1}, {"x": -4, "y": los - 1, "z": -1},
                               {"x": 3, "y": los / 3, "z": 1}, {"x": -3, "y": los / 3, "z": 1}],
        "VariantName": variant or "IIC", "ChassisTags": {"items": ["coop_clan"], "tagSetSourceFile": ""},
        "StockRole": m["role"], "YangsThoughts": m["details"],
    }
    tags = ["unit_mech", f"unit_{wc.lower()}", "unit_release", "unit_ready", "unit_clan", "coop_clan"]
    if m["omni"]:
        tags.append("unit_omni")
    if any(l.get("ComponentDefID", "").startswith("Weapon_Coop_C_LRM") for l in inv):
        tags.append("unit_indirectFire")
    mech = {
        "MechTags": {"items": tags, "tagSetSourceFile": ""}, "ChassisID": chassis_id, "HeraldryID": None,
        "Description": {"Cost": cost, "Rarity": 5, "Purchasable": True, "Manufacturer": None, "Model": None,
                        "UIName": ui, "Id": mech_id, "Name": m["name"], "Details": m["details"], "Icon": icon},
        "simGameMechPartCost": cost // 10, "Version": 1, "Locations": loadout_locations, "inventory": inv,
    }
    return key, chassis, mech


def write(sub, name, data):
    path = os.path.join(OUT, sub, name)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", newline="\n") as f:
        json.dump(data, f, indent=2)
        f.write("\n")


def main():
    if not os.path.isfile(os.path.join(CAB, "mod.json")):
        raise SystemExit("reference/cab is missing; run tools/fetch_cab_meta.sh first")
    if os.path.isdir(OUT):
        shutil.rmtree(OUT)
    table, prefabs, warnings, mechs = components(), cab_prefabs(), [], {}
    for m in MECHS:
        for variant, loadout in m["variants"].items():
            key, chassis, mech = build_mech(m, variant, loadout, table, prefabs, warnings)
            write("chassis", chassis["Description"]["Id"] + ".json", chassis)
            write("mech", mech["Description"]["Id"] + ".json", mech)
            mechs[key] = mech
    pilot = 0
    for lance_id, name, bracket_tag, units in LANCES:
        value = sum(mechs[u]["Description"]["Cost"] for u in units)
        lance_units = []
        for u in units:
            lance_units.append({"unitType": "Mech", "unitId": mechs[u]["Description"]["Id"],
                                "pilotId": PILOTS[pilot % len(PILOTS)], "unitTagSet": None, "excludedUnitTagSet": None,
                                "pilotTagSet": None, "excludedPilotTagSet": None})
            pilot += 1
        write("lance", lance_id + ".json", {
            "Description": {"Id": lance_id, "Name": name, "Details": "A Clan Star.", "Icon": "", "Cost": value, "Rarity": 0,
                            "Purchasable": False},
            "Difficulty": 8,
            "LanceTags": {"items": ([bracket_tag] if bracket_tag else []) + ["lance_bracket_skirmish", "lance_release",
                                                                             "lance_coop_clan"],
                          "tagSetSourceFile": ""},
            "LanceUnits": lance_units})
    # Company store: each restock draws two Clan 'Mechs, lighter ones more often.
    rows = ["itemCollection_coop_clan,,,"]
    for key, mech in mechs.items():
        tons = next(m["tons"] for m in MECHS if key == m["id"] or key.startswith(m["id"] + "_"))
        rows.append(f"{mech['Description']['Id']},Mech,1,{max(1, (110 - tons) // 20)}")
    os.makedirs(os.path.join(OUT, "itemCollections"), exist_ok=True)
    with open(os.path.join(OUT, "itemCollections", "itemCollection_coop_clan.csv"), "w", newline="\n") as f:
        f.write("\n".join(rows) + "\n")
    write("", "mod.json", {
        "Name": "CoopSkirmish Clan", "Enabled": True, "Version": PACK_VERSION,
        "Description": "Clan OmniMechs and second-line 'Mechs for CoopSkirmish. Needs the community asset bundle "
                       f"'{CAB_NAME}', installed separately.",
        "Author": "CoopSkirmish", "Website": "", "Contact": "",
        "DependsOn": [CAB_NAME, "CoopSkirmish"], "OptionallyDependsOn": [], "IgnoreLoadFailure": True,
        "LoadImplicitManifest": False,
        "Manifest": [{"Type": "ChassisDef", "Path": "chassis"}, {"Type": "MechDef", "Path": "mech"},
                     {"Type": "LanceDef", "Path": "lance"}, {"Type": "ItemCollectionDef", "Path": "itemCollections"}],
    })
    with open(os.path.join(OUT, "CREDITS.txt"), "w", newline="\n") as f:
        f.write("The 3D models these 'Mechs use come from the community asset bundle CAB-Clan Mech\n"
                "(https://github.com/BattletechModders/Community-Asset-Bundle-Clan-Mech), which you install\n"
                "yourself. Its models are by the artists listed in its 'Attributions for CAB-Clan.txt' and are\n"
                "used under its licence. Nothing from the CAB is included in this pack.\n")
    for w in warnings:
        print("warning:", w)
    print(f"{len(mechs)} Clan 'Mechs, {len(LANCES)} lances -> {OUT}")


if __name__ == "__main__":
    main()
