#!/usr/bin/env python3
"""Generate the mod's weapon, ammo, upgrade and store data (spec/14).

Writes src/CoopSkirmish/data/. Run after changing the tables below; the output is
committed so a build needs no Python. Every file is built from these tables, not
copied from the game.
"""
import json
import os
import shutil

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "src", "CoopSkirmish", "data")

# --- Ammo categories (data-driven enum addendum). IDs clear of the shipped 0-16. ---
CATEGORIES = [
    # id, name, friendly, kind, internal, depleted VO
    (1001, "CoopRAC2", "Rotary AC/2", "Ballistic", False, "AmmoDepleted_AC2"),
    (1002, "CoopRAC5", "Rotary AC/5", "Ballistic", False, "AmmoDepleted_AC5"),
    (1003, "CoopLightGauss", "Light Gauss", "Ballistic", False, "AmmoDepleted_Gauss"),
    (1004, "CoopHeavyGauss", "Heavy Gauss", "Ballistic", False, "AmmoDepleted_Gauss"),
    (1005, "CoopPlasma", "Plasma", "Energy", False, "AmmoDepleted_Multiple"),
    (1006, "CoopStreakSRM", "Streak SRM", "Missile", False, "AmmoDepleted_SRM"),
    (1007, "CoopMRM", "MRM", "Missile", False, "AmmoDepleted_SRM"),
    (1008, "CoopRocket", "Rocket Launcher", "Missile", True, "AmmoDepleted_SRM"),
    (1009, "CoopINarc", "iNarc", "Missile", False, "AmmoDepleted_SRM"),
    (1010, "CoopInfernoSRM", "Inferno SRM", "Missile", False, "AmmoDepleted_SRM"),
]

HARDPOINT_ICON = {"Ballistic": "BallisticHardpointIcon", "Energy": "EnergyHardpointIcon", "Missile": "MissileHardpointIcon"}

# --- Ammo: category -> (ammo name, box capacity, box cost, details, box tons) ---
AMMO = {
    "CoopRAC2": ("Rotary AC/2 Ammo", 30, 15000, "Rounds for Rotary AC/2s. Each bin holds 30 rounds; a rotary cannon fires 4 per attack.", 1),
    "CoopRAC5": ("Rotary AC/5 Ammo", 20, 20000, "Rounds for Rotary AC/5s. Each bin holds 20 rounds; a rotary cannon fires 4 per attack.", 1),
    "CoopLightGauss": ("Light Gauss Ammo", 12, 25000, "Slugs for Light Gauss Rifles. Each bin holds 12 slugs.", 1),
    "CoopHeavyGauss": ("Heavy Gauss Ammo", 6, 40000, "Slugs for Heavy Gauss Rifles. Each bin holds 6 slugs.", 1),
    "CoopPlasma": ("Plasma Rifle Ammo", 10, 30000, "Plasma pellets for Plasma Rifles. Each bin holds 10 shots.", 1),
    "CoopStreakSRM": ("Streak SRM Ammo", 100, 20000, "Missiles for Streak SRM launchers, which only fire when they lock on. Each bin holds 100 missiles.", 1),
    "CoopMRM": ("MRM Ammo", 120, 15000, "Medium-range missiles for MRM launchers. Each bin holds 120 missiles.", 1),
    "CoopINarc": ("iNarc Pods", 4, 30000, "Homing pods for iNarc launchers. Each bin holds 4 pods.", 1),
    "CoopInfernoSRM": ("Inferno SRM Ammo", 60, 25000,
                       "Incendiary missiles for standard SRM launchers. A launcher with Inferno and standard bins fires Inferno first. "
                       "Inferno missiles deal a quarter of the damage but set the target's heat soaring. Each bin holds 60 missiles.", 1),
}


def description(item_id, name, ui_name, details, cost, icon, manufacturer, model, rarity=2):
    return {
        "Cost": cost, "Rarity": rarity, "Purchasable": True, "Manufacturer": manufacturer, "Model": model,
        "UIName": ui_name, "Id": item_id, "Name": name, "Details": details, "Icon": icon,
    }


def status_effect(effect_id, name, details, icon, stat, value, mod_type, trigger, duration, nature="Debuff",
                  on_round=False, on_activation=True, target_collection="NotSet", weapon_category="NotSet",
                  weapon_type="NotSet", operation=None):
    return {
        "durationData": {
            "duration": duration, "ticksOnActivations": on_activation, "useActivationsOfTarget": on_activation,
            "ticksOnEndOfRound": on_round, "ticksOnMovements": False, "stackLimit": 1, "clearedWhenAttacked": False,
        },
        "targetingData": {
            "effectTriggerType": trigger, "triggerLimit": 0, "extendDurationOnTrigger": 0, "specialRules": "NotSet",
            "effectTargetType": "NotSet", "range": 0, "forcePathRebuild": False, "forceVisRebuild": False,
            "showInTargetPreview": True, "showInStatusPanel": True,
        },
        "effectType": "StatisticEffect",
        "Description": {"Id": effect_id, "Name": name, "Details": details, "Icon": icon},
        "nature": nature,
        "statisticData": {
            "appliesEachTick": False, "effectsPersistAfterDestruction": False, "statName": stat,
            "operation": operation or ("Float_Add" if mod_type == "System.Single" else "Int_Add"),
            "modValue": value, "modType": mod_type, "additionalRules": "NotSet", "targetCollection": target_collection,
            "targetWeaponCategory": weapon_category, "targetWeaponType": weapon_type, "targetAmmoCategory": "NotSet",
            "targetWeaponSubType": "NotSet",
        },
        "tagData": None, "floatieData": None, "actorBurningData": None, "vfxData": None, "instantModData": None,
        "poorlyMaintainedEffectData": None,
    }


SENSORS_IMPAIRED = status_effect(
    "CoopPPCSensorsImpaired", "SENSORS IMPAIRED", "[AMT] Difficulty to all of this unit's attacks until its next activation.",
    "uixSvgIcon_status_sensorsImpaired", "AccuracyModifier", "1.0", "System.Single", "OnHit", 1)

NARC_MARK = status_effect(
    "CoopINarcBeacon", "iNARC BEACON",
    "An iNarc pod is attached. Missile attacks against this unit have -2 Difficulty for 3 rounds.",
    "uixSvgIcon_status_sensorsImpaired", "CoopNarcMarked", "1", "System.Int32", "OnHit", 3,
    on_round=True, on_activation=False)

# --- Weapons ---
# id suffix, name, ui, category, type, subtype, ammo, dmg, shots, heat, stab, heat dmg, min, short, long,
# tons, slots, accuracy, cost, prefab, effect, recoil, extra
W = []


def weapon(wid, name, ui, category, wtype, subtype, ammo, dmg, shots, heat, stab, heat_dmg, min_r, short_r, long_r,
           tons, slots, acc, cost, prefab, effect, details, manufacturer, model, recoil=1, internal=0, tags=(), effects=(),
           refire=0, icon=None, rarity=2, indirect=False):
    W.append({
        "Category": category, "Type": wtype, "WeaponSubType": subtype,
        "MinRange": min_r, "MaxRange": long_r, "RangeSplit": [short_r, short_r, long_r],
        "ammoCategoryID": ammo, "StartingAmmoCapacity": internal, "HeatGenerated": heat, "Damage": dmg,
        "OverheatedDamageMultiplier": 0, "EvasiveDamageMultiplier": 0, "EvasivePipsIgnored": 0, "DamageVariance": 0,
        "HeatDamage": heat_dmg, "AccuracyModifier": acc, "CriticalChanceMultiplier": 1, "AOECapable": False,
        "IndirectFireCapable": indirect, "RefireModifier": refire, "ShotsWhenFired": shots, "ProjectilesPerShot": 1,
        "AttackRecoil": recoil, "Instability": stab, "WeaponEffectID": effect,
        "Description": description(wid, name, ui, details, cost,
                                   icon or {"Ballistic": "uixSvgIcon_weapon_Ballistic", "Energy": "uixSvgIcon_weapon_Energy",
                                            "Missile": "uixSvgIcon_weapon_Missile", "AntiPersonnel": "uixSvgIcon_weapon_Support"}[category],
                                   manufacturer, model, rarity),
        "BonusValueA": "", "BonusValueB": "", "ComponentType": "Weapon", "ComponentSubType": "Weapon",
        "PrefabIdentifier": prefab, "BattleValue": 0, "InventorySize": slots, "Tonnage": tons,
        "AllowedLocations": "All", "DisallowedLocations": "All", "CriticalComponent": False,
        "statusEffects": list(effects),
        "ComponentTags": {"items": ["component_type_stock", "coop_weapon"] + list(tags), "tagSetSourceFile": ""},
    })


# Ballistic
weapon("Weapon_Coop_LAC2", "Light AC/2", "LAC/2", "Ballistic", "Autocannon", "AC2", "AC2", 25, 1, 3, 5, 0, 0, 300, 540,
       4, 1, 0, 120000, "AC2", "WeaponEffect-Weapon_AC2",
       "A lighter, shorter-barrelled AC/2. It trades range for tonnage and fires standard AC/2 ammo.", "Imperator", "Light Autocannon/2")
weapon("Weapon_Coop_LAC5", "Light AC/5", "LAC/5", "Ballistic", "Autocannon", "AC5", "AC5", 45, 1, 6, 10, 0, 0, 240, 450,
       5, 2, 0, 200000, "AC5", "WeaponEffect-Weapon_AC5",
       "A lighter AC/5 with a shorter reach. It fires standard AC/5 ammo.", "Imperator", "Light Autocannon/5")
weapon("Weapon_Coop_RAC2", "Rotary AC/2", "RAC/2", "Ballistic", "Autocannon", "AC2", "CoopRAC2", 18, 4, 10, 3, 0, 0, 360, 600,
       8, 3, 1, 650000, "AC2", "WeaponEffect-Weapon_AC2",
       "A multi-barrelled AC/2 that spins up to fire four rounds an attack. Heavy recoil makes follow-up shots harder.",
       "Imperator", "Rotary Autocannon/2", recoil=2, refire=1)
weapon("Weapon_Coop_RAC5", "Rotary AC/5", "RAC/5", "Ballistic", "Autocannon", "AC5", "CoopRAC5", 32, 4, 16, 6, 0, 0, 300, 450,
       10, 4, 1, 900000, "AC5", "WeaponEffect-Weapon_AC5",
       "A multi-barrelled AC/5 that fires four rounds an attack. Devastating up close, hard to keep cool and on target.",
       "Imperator", "Rotary Autocannon/5", recoil=2, refire=1)
weapon("Weapon_Coop_LightGauss", "Light Gauss Rifle", "Light Gauss", "Ballistic", "Gauss", "Gauss", "CoopLightGauss",
       40, 1, 2, 20, 0, 180, 480, 720, 12, 4, -1, 1100000, "Gauss", "WeaponEffect-Weapon_GaussRifle",
       "A smaller Gauss rifle with exceptional range and almost no heat.", "Defiance", "Light Gauss Rifle")
weapon("Weapon_Coop_HeavyGauss", "Heavy Gauss Rifle", "Heavy Gauss", "Ballistic", "Gauss", "Gauss", "CoopHeavyGauss",
       120, 1, 6, 60, 0, 0, 270, 540, 18, 6, 0, 2000000, "Gauss", "WeaponEffect-Weapon_GaussRifle",
       "An enormous Gauss rifle that can cripple a 'Mech in one hit and knock it off its feet.", "Defiance", "Heavy Gauss Rifle",
       recoil=3)
# Anti-personnel
weapon("Weapon_Coop_LightMG", "Light Machine Gun", "Light MG", "AntiPersonnel", "MachineGun", "MachineGun", "MG",
       2, 5, 0, 0, 0, 0, 120, 180, 0.5, 1, 0, 15000, "MachineGun", "WeaponEffect-Weapon_MachineGun",
       "A machine gun with a longer barrel: less punch, more reach. Fires standard MG ammo.", "Kali Yama", "Light Machine Gun")
weapon("Weapon_Coop_HeavyMG", "Heavy Machine Gun", "Heavy MG", "AntiPersonnel", "MachineGun", "MachineGun", "MG",
       5, 5, 0, 0, 0, 0, 60, 60, 1, 1, 0, 20000, "MachineGun", "WeaponEffect-Weapon_MachineGun",
       "A heavy-calibre machine gun for knife-fight range. Fires standard MG ammo.", "Kali Yama", "Heavy Machine Gun")
# Energy
weapon("Weapon_Coop_LightPPC", "Light PPC", "Light PPC", "Energy", "PPC", "PPC", "NotSet", 25, 1, 15, 10, 0, 90, 360, 540,
       3, 2, 0, 250000, "PPC", "WeaponEffect-Weapon_PPC",
       "A compact particle cannon. Hits impair the target's sensors.", "Donal", "Light PPC", effects=[SENSORS_IMPAIRED])
weapon("Weapon_Coop_HeavyPPC", "Heavy PPC", "Heavy PPC", "Energy", "PPC", "PPC", "NotSet", 75, 1, 55, 30, 0, 90, 360, 540,
       10, 4, 0, 900000, "PPC", "WeaponEffect-Weapon_PPC",
       "A massive particle cannon that runs very hot. Hits impair the target's sensors.", "Donal", "Heavy PPC",
       effects=[SENSORS_IMPAIRED])
weapon("Weapon_Coop_ERFlamer", "ER Flamer", "ER Flamer", "AntiPersonnel", "Flamer", "Flamer", "NotSet", 5, 1, 6, 0, 8, 0, 120, 150,
       1, 1, 0, 120000, "Flamer", "WeaponEffect-Weapon_Flamer",
       "A flamer with a longer reach that needs no fuel, at the cost of some heat for the user.", "Olympus", "ER Flamer")
weapon("Weapon_Coop_PlasmaRifle", "Plasma Rifle", "Plasma Rifle", "Energy", "PPC", "PPC", "CoopPlasma", 50, 1, 25, 10, 15,
       0, 300, 450, 6, 2, 0, 1300000, "PPC", "WeaponEffect-Weapon_PPC",
       "Fires superheated plasma that both damages and overheats the target. Needs plasma ammo.", "Ceres Arms", "Plasma Rifle")
# Missiles
for size, tons, slots, cost in ((2, 1.5, 1, 150000), (4, 3, 1, 300000), (6, 4.5, 2, 450000)):
    weapon(f"Weapon_Coop_StreakSRM{size}", f"Streak SRM{size}", f"Streak SRM{size}", "Missile", "SRM", f"SRM{size}",
           "CoopStreakSRM", 8, size, 2 * size, 3, 0, 0, 180, 270, tons, slots, 0, cost, f"srm{size}",
           f"WeaponEffect-Weapon_SRM{size}",
           "A Streak launcher needs a lock: one roll decides the whole volley. With a lock every missile hits; "
           "without one every missile misses, but no ammo is used and no heat is generated.",
           "Holly", f"Streak SRM-{size}", tags=["coop_streak"])
for size, tons, slots, heat, cost, effect in ((10, 3, 1, 6, 120000, "LRM10"), (20, 7, 2, 10, 220000, "LRM20")):
    weapon(f"Weapon_Coop_MRM{size}", f"MRM{size}", f"MRM{size}", "Missile", "SRM", "SRM6", "CoopMRM", 4, size, heat, 2, 0,
           0, 270, 450, tons, slots, 2, cost, f"lrm{size}", f"WeaponEffect-Weapon_{effect}",
           "A medium-range missile launcher: a huge, inaccurate swarm of direct-fire missiles.", "Irian", f"MRM-{size}")
for size, tons, slots, cost, effect in ((10, 0.5, 1, 30000, "LRM10"), (15, 1, 2, 45000, "LRM15"), (20, 1.5, 3, 60000, "LRM20")):
    weapon(f"Weapon_Coop_RocketLauncher{size}", f"Rocket Launcher {size}", f"RL{size}", "Missile", "SRM", "SRM6",
           "CoopRocket", 6, size, size // 3, 2, 0, 0, 270, 450, tons, slots, 1, cost, f"lrm{size}",
           f"WeaponEffect-Weapon_{effect}",
           "A cheap, light, one-shot rocket pod. It carries its own rockets and is empty after one attack.", "Irian",
           f"RL-{size}", internal=size)
weapon("Weapon_Coop_INarc", "iNarc Launcher", "iNarc", "Missile", "SRM", "SRM2", "CoopINarc", 5, 1, 0, 0, 0, 0, 180, 270,
       5, 3, 0, 700000, "narc", "WeaponEffect-Weapon_SRM2",
       "Fires a homing pod that sticks to the target. For 3 rounds, missile attacks against it have -2 Difficulty.",
       "Holly", "iNarc Missile Beacon", effects=[NARC_MARK])

# --- Clan weapons (spec/17). Stock visuals only, so they need no community assets. ---
CLAN = "Clan"
CLAN_TAG = "coop_clan"


def clan(code, name, ui, category, wtype, subtype, ammo, dmg, shots, heat, stab, min_r, short_r, long_r, tons, slots, acc,
         cost, prefab, effect, details, model, **kw):
    weapon(f"Weapon_Coop_C_{code}", name, ui, category, wtype, subtype, ammo, dmg, shots, heat, stab, kw.pop("heat_dmg", 0),
           min_r, short_r, long_r, tons, slots, acc, cost, prefab, effect, details, CLAN, model,
           tags=[CLAN_TAG] + list(kw.pop("tags", ())), rarity=4, **kw)


for code, name, ui, dmg, heat, short_r, long_r, tons, slots, cost, effect, sub in (
        ("ERSL", "C-ER Small Laser", "C-ER S Laser", 20, 7, 120, 180, 0.5, 1, 90000, "LaserER_Small", "SmallLaserER"),
        ("ERML", "C-ER Medium Laser", "C-ER M Laser", 35, 15, 270, 360, 1, 1, 200000, "LaserER_Medium", "MediumLaserER"),
        ("ERLL", "C-ER Large Laser", "C-ER L Laser", 60, 28, 420, 600, 4, 1, 600000, "LaserER_Large", "LargeLaserER")):
    clan(code, name, ui, "Energy", "Laser", sub, "NotSet", dmg, 1, heat, 0, 0, short_r, long_r, tons, slots, -1, cost, "Laser",
         f"WeaponEffect-Weapon_{effect}",
         "A Clan extended-range laser: longer reach and harder hitting than any Inner Sphere laser of its class, but hot.",
         name[2:])
for code, name, ui, dmg, heat, short_r, long_r, tons, slots, cost, effect in (
        ("SPL", "C-Small Pulse Laser", "C-S Pulse", 20, 5, 90, 120, 1, 1, 100000, "LaserPulse_Small"),
        ("MPL", "C-Medium Pulse Laser", "C-M Pulse", 30, 10, 180, 270, 2, 1, 250000, "LaserPulse_Medium"),
        ("LPL", "C-Large Pulse Laser", "C-L Pulse", 50, 20, 300, 450, 6, 2, 700000, "LaserPulse_Large")):
    clan(code, name, ui, "Energy", "Laser", effect.split("_")[1] + "LaserPulse", "NotSet", dmg, 1, heat, 0, 0, short_r, long_r, tons, slots, -3, cost,
         "Laser", f"WeaponEffect-Weapon_{effect}",
         "A Clan pulse laser: a burst of pulses that is very hard to dodge.", name[2:])
clan("ERPPC", "C-ER PPC", "C-ER PPC", "Energy", "PPC", "PPC", "NotSet", 75, 1, 45, 25, 0, 420, 630, 6, 2, 0, 900000,
     "PPC", "WeaponEffect-Weapon_PPC",
     "The Clan ER PPC has no minimum range and hits harder than any Inner Sphere PPC. Hits impair the target's sensors.",
     "ER PPC", effects=[SENSORS_IMPAIRED])
for size, tons, slots, heat, cost in ((5, 1, 1, 4, 100000), (10, 2.5, 1, 6, 180000), (15, 3.5, 2, 9, 260000), (20, 5, 3, 12, 360000)):
    clan(f"LRM{size}", f"C-LRM{size}", f"C-LRM{size}", "Missile", "LRM", f"LRM{size}", "LRM", 4, size, heat, 2, 0, 420, 630,
         tons, slots, 0, cost, f"lrm{size}", f"WeaponEffect-Weapon_LRM{size}",
         "A Clan LRM rack: half the weight of an Inner Sphere launcher and no minimum range. Fires standard LRM ammo.",
         f"LRM-{size}", indirect=True)
for size, tons, cost in ((2, 0.5, 40000), (4, 1, 80000), (6, 1.5, 120000)):
    clan(f"SRM{size}", f"C-SRM{size}", f"C-SRM{size}", "Missile", "SRM", f"SRM{size}", "SRM", 8, size, size + 2, 3, 0, 180,
         270, tons, 1 if size < 6 else 2, 0, cost, f"srm{size}", f"WeaponEffect-Weapon_SRM{size}",
         "A Clan SRM rack: lighter and more compact than its Inner Sphere equivalent. Fires standard SRM ammo.", f"SRM-{size}")
for size, tons, cost in ((2, 1, 120000), (4, 2, 240000), (6, 3, 360000)):
    clan(f"SSRM{size}", f"C-Streak SRM{size}", f"C-Streak{size}", "Missile", "SRM", f"SRM{size}", "CoopStreakSRM", 8, size,
         2 * size, 3, 0, 180, 270, tons, 1 if size < 6 else 2, 0, cost, f"srm{size}", f"WeaponEffect-Weapon_SRM{size}",
         "A Clan Streak launcher: with a lock every missile hits; without one it doesn't fire and uses no ammo or heat.",
         f"Streak SRM-{size}", tags=["coop_streak"])
# Ultra ACs: two rounds an attack. They use the AC/5 effect, which fires each round.
for size, dmg, heat, stab, short_r, long_r, tons, slots, cost in (
        (2, 20, 5, 4, 480, 720, 5, 1, 300000), (5, 36, 9, 8, 360, 600, 7, 2, 500000),
        (10, 50, 14, 15, 300, 480, 10, 3, 800000), (20, 80, 26, 30, 180, 300, 12, 4, 1200000)):
    clan(f"UAC{size}", f"C-Ultra AC/{size}", f"C-UAC/{size}", "Ballistic", "Autocannon", f"AC{size}", f"AC{size}", dmg, 2,
         heat, stab, 0, short_r, long_r, tons, slots, 0, cost, f"AC{size}", "WeaponEffect-Weapon_AC5",
         "A Clan Ultra autocannon fires two rounds an attack. Recoil makes follow-up shots harder. Fires standard AC ammo.",
         f"Ultra AC/{size}", recoil=2, refire=1)
clan("Gauss", "C-Gauss Rifle", "C-Gauss", "Ballistic", "Gauss", "Gauss", "GAUSS", 75, 1, 3, 40, 180, 420, 690, 12, 5, -1,
     1500000, "Gauss", "WeaponEffect-Weapon_GaussRifle",
     "The Clan Gauss rifle is lighter and more compact than the Inner Sphere version. Fires standard Gauss ammo.", "Gauss Rifle")
clan("MG", "C-Machine Gun", "C-MG", "AntiPersonnel", "MachineGun", "MachineGun", "MG", 3, 5, 0, 0, 0, 90, 120, 0.25, 1, 0,
     15000, "MachineGun", "WeaponEffect-Weapon_MachineGun", "A light Clan machine gun. Fires standard MG ammo.", "Machine Gun")
clan("Flamer", "C-Flamer", "C-Flamer", "AntiPersonnel", "Flamer", "Flamer", "NotSet", 5, 1, 3, 0, 0, 90, 120, 0.5, 1, 0,
     30000, "Flamer", "WeaponEffect-Weapon_Flamer", "A light Clan flamer that sets targets' heat soaring.", "Flamer",
     heat_dmg=10)

CLAN_DHS = {
    "DissipationCapacity": 6,
    "Description": description("Gear_Coop_ClanDHS", "Clan Double Heat Sink", "C-Heat Sink (D)",
                               "A compact Clan double heat sink: twice the cooling of a standard sink in two critical slots.",
                               400000, "uixSvgIcon_equipment_Heatsink", CLAN, "Double Heat Sink", 4),
    "BonusValueA": "- 6 Heat / Turn", "BonusValueB": "", "ComponentType": "HeatSink", "ComponentSubType": "Heatsink",
    "PrefabIdentifier": "", "BattleValue": 0, "InventorySize": 2, "Tonnage": 1, "AllowedLocations": "All",
    "DisallowedLocations": "All", "CriticalComponent": False, "statusEffects": [],
    "ComponentTags": {"items": ["component_type_variant", "coop_weapon", CLAN_TAG], "tagSetSourceFile": ""},
}

# --- Upgrades ---
ARTEMIS = {
    "StatName": None, "RelativeModifier": 0, "AbsoluteModifier": 0,
    "Description": description("Gear_Coop_ArtemisIV", "Artemis IV FCS", "Artemis IV",
                               "A fire-control system that guides LRMs and SRMs: -2 Difficulty for this 'Mech's LRM and SRM attacks.",
                               600000, "uixSvgIcon_equipment_TTS", "Federated", "Artemis IV", 3),
    "BonusValueA": "+ 2 Acc. (LRM, SRM)", "BonusValueB": "", "ComponentType": "Upgrade", "ComponentSubType": "NotSet",
    "PrefabIdentifier": "", "BattleValue": 0, "InventorySize": 1, "Tonnage": 1, "AllowedLocations": "All",
    "DisallowedLocations": "All", "CriticalComponent": False,
    "statusEffects": [
        status_effect("CoopArtemisLRM", "ARTEMIS IV", "Guided LRMs.", "uixSvgIcon_equipment_TTS", "AccuracyModifier", "-2.0",
                      "System.Single", "Passive", -1, nature="Buff", on_activation=False, target_collection="Weapon",
                      weapon_type="LRM"),
        status_effect("CoopArtemisSRM", "ARTEMIS IV", "Guided SRMs.", "uixSvgIcon_equipment_TTS", "AccuracyModifier", "-2.0",
                      "System.Single", "Passive", -1, nature="Buff", on_activation=False, target_collection="Weapon",
                      weapon_type="SRM"),
    ],
    "ComponentTags": {"items": ["component_type_variant", "coop_weapon"], "tagSetSourceFile": ""},
}


def write(sub, name, data):
    path = os.path.join(OUT, sub, name)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", newline="\n") as f:
        json.dump(data, f, indent=2)
        f.write("\n")


def main():
    if os.path.isdir(OUT):
        shutil.rmtree(OUT)
    write("enums", "AmmoCategory.json", {"enumerationValueList": [
        {"ID": cid, "Name": name, "FriendlyName": friendly, "IsBallistic": kind == "Ballistic", "IsMissile": kind == "Missile",
         "IsEnergy": kind == "Energy", "IsSupport": False, "UsesInternalAmmo": internal, "UIColorRef": kind,
         "FallbackUIColor": None, "Icon": HARDPOINT_ICON[kind], "OutOfAmmoAudioVOEvent": vo}
        for cid, name, friendly, kind, internal, vo in CATEGORIES]})
    kinds = {name: kind for _, name, _, kind, _, _ in CATEGORIES}
    for category, (name, capacity, cost, details, tons) in AMMO.items():
        ammo_id = "Ammunition_" + category
        write("ammunition", ammo_id + ".json", {
            "Description": {"Id": ammo_id, "Name": name, "Details": details, "Icon": None, "Cost": 0, "Rarity": 0,
                            "Purchasable": False},
            "ammunitionTypeID": "Normal", "ammoCategoryID": category, "HeatGenerated": 0, "HeatGeneratedModifier": 1,
            "ArmorDamageModifier": 1, "ISDamageModifier": 1, "CriticalDamageModifier": 1})
        box_id = "Ammo_AmmunitionBox_" + category
        icon = {"Ballistic": "uixSvgIcon_ammoBox_Ballistic", "Energy": "uixSvgIcon_ammoBox_Ballistic",
                "Missile": "uixSvgIcon_ammoBox_Missile"}[kinds[category]]
        write("ammunitionBox", box_id + ".json", {
            "AmmoID": ammo_id, "Capacity": capacity,
            "Description": description(box_id, name, name, details, cost, icon, "Generic", name, 1),
            "BonusValueA": "", "BonusValueB": "", "ComponentType": "AmmunitionBox", "ComponentSubType": "Ammunition",
            "PrefabIdentifier": "", "BattleValue": 0, "InventorySize": 1, "Tonnage": tons, "CanExplode": True,
            "AllowedLocations": "All", "DisallowedLocations": "All", "CriticalComponent": False, "statusEffects": [],
            "ComponentTags": {"items": ["component_type_stock", "coop_weapon"], "tagSetSourceFile": ""}})
    # The game makes every weapon depend on "Ammunition_<category>" and
    # "Ammo_AmmunitionBox_Generic_<category>"; a weapon whose ids are missing never finishes
    # loading. Ship those ids for every category, hidden from shops and the mech lab.
    for category, kind in kinds.items():
        ammo_id = "Ammunition_" + category
        if category not in AMMO:
            write("ammunition", ammo_id + ".json", {
                "Description": {"Id": ammo_id, "Name": category, "Details": "", "Icon": None, "Cost": 0, "Rarity": 0,
                                "Purchasable": False},
                "ammunitionTypeID": "Normal", "ammoCategoryID": category, "HeatGenerated": 0, "HeatGeneratedModifier": 1,
                "ArmorDamageModifier": 1, "ISDamageModifier": 1, "CriticalDamageModifier": 1})
        name, capacity, cost, details, tons = AMMO.get(category, (category + " Ammo", 1, 0, "", 1))
        box_id = "Ammo_AmmunitionBox_Generic_" + category
        icon = "uixSvgIcon_ammoBox_Missile" if kind == "Missile" else "uixSvgIcon_ammoBox_Ballistic"
        hidden = description(box_id, name, name, details, cost, icon, "Generic", name, 0)
        hidden["Purchasable"] = False
        write("ammunitionBox", box_id + ".json", {
            "AmmoID": ammo_id, "Capacity": capacity,
            "Description": hidden,
            "BonusValueA": "", "BonusValueB": "", "ComponentType": "AmmunitionBox", "ComponentSubType": "Ammunition",
            "PrefabIdentifier": "", "BattleValue": 0, "InventorySize": 1, "Tonnage": tons, "CanExplode": True,
            "AllowedLocations": "All", "DisallowedLocations": "All", "CriticalComponent": False, "statusEffects": [],
            "ComponentTags": {"items": ["BLACKLISTED"], "tagSetSourceFile": ""}})
    for w in W:
        write("weapon", w["Description"]["Id"] + ".json", w)
    write("upgrades", ARTEMIS["Description"]["Id"] + ".json", ARTEMIS)
    write("heatsinks", CLAN_DHS["Description"]["Id"] + ".json", CLAN_DHS)

    # Store collection: every weapon in stock once, Artemis once, ammo unlimited.
    rows = ["itemCollection_coop_weapons,,,"]
    rows += [f"{w['Description']['Id']},Weapon,1,1" for w in W]
    rows.append(f"{ARTEMIS['Description']['Id']},Upgrade,1,1")
    rows.append(f"{CLAN_DHS['Description']['Id']},HeatSink,2,1")
    rows += [f"Ammo_AmmunitionBox_{c},AmmunitionBox,0,1" for c in AMMO]
    os.makedirs(os.path.join(OUT, "itemCollections"), exist_ok=True)
    with open(os.path.join(OUT, "itemCollections", "itemCollection_coop_weapons.csv"), "w", newline="\n") as f:
        f.write("\n".join(rows) + "\n")
    print(f"{len(W)} weapons, {len(AMMO)} ammo types, 1 upgrade, 1 heat sink -> {OUT}")


if __name__ == "__main__":
    main()
