using System.Collections.Generic;

namespace CoopSkirmish
{
    /// <summary>
    /// Canon 'Mech variants built at runtime on the game's own models (spec/20), and the intro
    /// year of every variant for the era filter. Loadouts follow the Technical Readouts as closely
    /// as the game's equipment allows; armor and heat sinks are then balanced to the exact tonnage
    /// by <see cref="VariantBuilder"/>, so only weapons, ammo and jump jets are listed.
    ///
    /// Loadout: "LOC:CODE,CODE; LOC:CODE". Locations H CT LT RT LA RA LL RL. Codes: SL ML LL ERSL
    /// ERML ERLL SPL MPL LPL PPC ERPPC MG FL AC2 AC5 AC10 AC20 GR LRM5 LRM10 LRM15 LRM20 SRM2 SRM4
    /// SRM6, ammo A_AC2 A_AC5 A_AC10 A_AC20 A_GR A_LRM A_SRM A_MG A_FL. "dhs" uses double heat sinks.
    /// </summary>
    internal static class VariantTable
    {
        internal sealed class Spec
        {
            public string Base;       // stock mechdef the variant is built on
            public string Variant;    // designation, e.g. "WVR-6M"
            public int Year;
            public string Loadout;
            public int JumpJets;
            public bool Double;
            public string Factions;   // space-separated faction tags, empty = everyone
        }

        private static Spec V(string baseId, string variant, int year, string loadout, int jj = 0, bool dhs = false, string factions = "") =>
            new Spec { Base = "mechdef_" + baseId, Variant = variant, Year = year, Loadout = loadout, JumpJets = jj, Double = dhs, Factions = factions };

        public static readonly Spec[] Variants =
        {
            // ---- Light ----
            V("locust_LCT-1V", "LCT-1V2", 3049, "CT:ML; LA:SL; RA:SL; LT:MG,A_MG"),
            V("locust_LCT-1V", "LCT-3V", 3052, "CT:ERML; LA:SL,SL; RA:SL,SL", dhs: true),
            V("locust_LCT-1V", "LCT-3M", 3054, "CT:MPL; LA:MG; RA:MG; LT:A_MG"),
            V("locust_LCT-1V", "LCT-5V", 3060, "CT:ERML; LA:MPL; RA:MPL", dhs: true),
            V("commando_COM-2D", "COM-1A", 2486, "RA:LRM5; LA:FL; CT:ML; LT:A_LRM; RT:A_FL"),
            V("commando_COM-2D", "COM-3A", 2490, "RA:SRM6; LA:SRM4; CT:ML; LT:A_SRM"),
            V("commando_COM-2D", "COM-5S", 3052, "RA:SRM6; LA:SRM4; CT:MPL; LT:A_SRM; RT:A_SRM"),
            V("commando_COM-2D", "COM-7S", 3060, "RA:SRM6; LA:ERML; CT:MPL; LT:A_SRM", dhs: true),
            V("spider_SDR-5V", "SDR-5D", 2650, "CT:ML,ML", jj: 8),
            V("spider_SDR-5V", "SDR-7M", 3051, "CT:ERML,ERML; H:SPL", jj: 8),
            V("spider_SDR-5V", "SDR-8X", 3064, "CT:ERML,ERML", jj: 8, dhs: true),
            V("urbanmech_UM-R60", "UM-R63", 3055, "RA:AC10; LA:SL; RT:A_AC10", jj: 2),
            V("urbanmech_UM-R60", "UM-R70", 3064, "RA:AC10; LA:ERSL; RT:A_AC10,A_AC10", jj: 2),
            V("flea_FLE-4", "FLE-17", 3051, "LA:ERML; RA:ERML; CT:MPL,SPL; LT:MG; RT:MG,A_MG"),
            V("flea_FLE-4", "FLE-19", 3057, "LA:ERML; RA:ERML; CT:MPL; LT:SPL; RT:SPL", dhs: true),
            V("firestarter_FS9-H", "FS9-K", 2715, "LA:FL,FL; RA:FL,FL; CT:ML; LT:A_FL", jj: 6),
            V("firestarter_FS9-H", "FS9-M", 3036, "LA:FL,ML; RA:FL,ML; CT:MG; LT:A_MG; RT:A_FL", jj: 6),
            V("firestarter_FS9-H", "FS9-S", 3051, "LA:ERML,FL; RA:ERML,FL; H:SPL; RT:A_FL", jj: 6, dhs: true),
            V("jenner_JR7-D", "JR7-F", 3020, "LA:ML,ML; RA:ML,ML; LT:SRM2; RT:A_SRM", jj: 5),
            V("jenner_JR7-D", "JR7-K", 3045, "LA:ML,ML; RA:ML,ML; CT:SRM4; RT:A_SRM", jj: 5, dhs: true),
            V("jenner_JR7-D", "JR7-C", 3051, "LA:ERML,ERML; RA:ERML,ERML; CT:SRM4; RT:A_SRM", jj: 5, dhs: true, factions: "Kurita"),
            V("panther_PNT-9R", "PNT-8Z", 2739, "RA:AC5; LT:SRM4; RT:A_AC5,A_SRM", jj: 4),
            V("panther_PNT-9R", "PNT-10K", 3044, "RA:ERPPC; CT:SRM4; LT:A_SRM", jj: 4, dhs: true, factions: "Kurita"),
            V("panther_PNT-9R", "PNT-10KA", 3051, "RA:PPC; LT:MPL; RT:MPL; CT:SRM2; LL:A_SRM", jj: 4, factions: "Kurita"),
            V("javelin_JVN-10N", "JVN-10P", 3048, "LT:SRM6; RT:SRM6; LA:A_SRM", jj: 6, factions: "Davion"),
            V("javelin_JVN-10N", "JVN-11A", 3054, "LT:MPL; RT:MPL; LA:SRM4; RA:SRM4; CT:A_SRM", jj: 6, factions: "Davion"),
            V("cicada_CDA-2A", "CDA-2B", 2740, "LA:ML; RA:ML; CT:SL,SL; H:SL"),
            V("cicada_CDA-2A", "CDA-3F", 3052, "LA:ERML; RA:ERML; CT:ML; LT:MG; RT:A_MG", dhs: true),
            V("cicada_CDA-2A", "CDA-3M", 3050, "LA:ERML; RA:ERML; CT:SL; H:MG; LT:A_MG", dhs: true),
            V("raven_RVN-3X", "RVN-1X", 3049, "RA:SRM6; LA:ML,ML; LT:A_SRM"),
            V("raven_RVN-3X", "RVN-2X", 3050, "RA:SRM6; LA:ML,ML; RT:LRM5; LT:A_SRM,A_LRM"),
            V("raven_RVN-3X", "RVN-4X", 3059, "RA:SRM6; LA:ERML,ERML; LT:A_SRM", dhs: true),
            V("assassin_ASN-21", "ASN-23", 3050, "CT:ERML; LT:SRM4; RT:LRM5; LA:A_SRM,A_LRM", jj: 7),
            V("assassin_ASN-21", "ASN-101", 3050, "CT:MPL; LT:SRM2; RT:SRM2; LA:A_SRM", jj: 7),
            V("vulcan_VL-2T", "VL-5M", 3053, "RA:ERML; LA:MPL; CT:MG; LT:FL; RT:A_MG,A_FL", jj: 6),
            V("vulcan_VL-2T", "VL-7T", 3060, "RA:LL; LA:MPL; CT:MG; RT:A_MG", jj: 6, dhs: true),

            // ---- Medium ----
            V("wolverine_WVR-6R", "WVR-6M", 2575, "RA:LL; LT:SRM6; H:ML; RT:ML; LA:A_SRM", jj: 5),
            V("wolverine_WVR-6R", "WVR-6D", 3021, "RA:AC5; LT:SRM4; H:ML,ML; RT:A_AC5,A_SRM"),
            V("wolverine_WVR-6R", "WVR-7D", 3055, "RA:LL; LT:SRM6; H:MPL; RT:MPL; LA:A_SRM", jj: 5, dhs: true, factions: "Davion"),
            V("wolverine_WVR-6R", "WVR-7H", 3058, "RA:ERLL; LT:SRM6; H:MPL; LA:A_SRM", jj: 5, dhs: true),
            V("hunchback_HBK-4G", "HBK-4H", 2572, "RT:AC10,A_AC10; H:SL; LA:ML; RA:ML; LT:ML"),
            V("hunchback_HBK-4G", "HBK-4J", 2572, "RT:LRM10,LRM10,A_LRM; LA:ML; RA:ML; H:SL; LT:ML"),
            V("hunchback_HBK-4G", "HBK-4N", 2572, "RT:AC5,AC5,A_AC5; LA:ML; RA:ML; H:SL; LT:ML"),
            V("hunchback_HBK-4G", "HBK-4SP", 2789, "RT:SRM6,SRM6,A_SRM; LA:ML,ML; RA:ML,ML; H:SL"),
            V("hunchback_HBK-4G", "HBK-5M", 3051, "RT:AC20,A_AC20,A_AC20; LA:ML; RA:ML; H:SL", dhs: true),
            V("hunchback_HBK-4G", "HBK-5S", 3057, "RT:LL,MPL,MPL; LA:ML; RA:ML; H:SL", dhs: true),
            V("centurion_CN9-A", "CN9-D", 3050, "RA:AC10; LT:LRM10; CT:MPL; H:MPL; RT:A_AC10,A_LRM", dhs: true),
            V("centurion_CN9-A", "CN9-YLW", 3022, "RA:AC20; LT:A_AC20,A_AC20; CT:ML; H:ML"),
            V("centurion_CN9-A", "CN10-B", 3060, "RA:LL; LT:LRM10; CT:MPL,MPL; RT:A_LRM", dhs: true),
            V("enforcer_ENF-4R", "ENF-5D", 3052, "RA:AC10; LA:LL; CT:SL; LT:A_AC10,A_AC10", jj: 4, dhs: true, factions: "Davion"),
            V("enforcer_ENF-4R", "ENF-4P", 3049, "RA:AC10; LA:LL; CT:SPL; RT:A_AC10", jj: 4),
            V("trebuchet_TBT-5N", "TBT-5J", 2780, "LA:LRM15; RA:LRM15; LT:ML,ML; RT:ML; CT:A_LRM", jj: 5),
            V("trebuchet_TBT-5N", "TBT-5S", 3030, "LA:LRM15; RA:LRM15; LT:SRM2,ML; RT:ML; CT:A_LRM,A_SRM"),
            V("trebuchet_TBT-5N", "TBT-9K", 3058, "LA:LRM15; RA:LRM15; LT:MPL; RT:MPL; CT:A_LRM,A_LRM", dhs: true),
            V("vindicator_VND-1R", "VND-1AA", 2827, "RA:PPC; LT:LRM5; H:ML; CT:SL; RT:A_LRM", jj: 4),
            V("vindicator_VND-1R", "VND-1SIC", 3020, "RA:PPC; LT:SRM6; H:ML; RT:A_SRM", jj: 4),
            V("vindicator_VND-1R", "VND-3L", 3056, "RA:ERPPC; LT:LRM10; H:MPL; RT:A_LRM", jj: 4, dhs: true, factions: "Liao"),
            V("blackjack_BJ-1", "BJ-2", 3050, "LA:AC2,ERML; RA:AC2,ERML; CT:ERML,ERML; LT:A_AC2", jj: 4, dhs: true),
            V("blackjack_BJ-1", "BJ-3", 3055, "LA:PPC; RA:PPC; LT:ML; RT:ML", jj: 4, dhs: true),
            V("phoenixhawk_PXH-1", "PXH-1D", 2804, "LA:ML,ML; RA:ML,ML; RT:MG; LT:MG,A_MG", jj: 6),
            V("phoenixhawk_PXH-1", "PXH-3S", 3050, "RA:ERLL; LA:MPL,MPL; CT:MG; LT:A_MG", jj: 6, dhs: true),
            V("phoenixhawk_PXH-1", "PXH-3K", 3048, "RA:LPL; LA:ML,ML; H:SPL", jj: 6, dhs: true, factions: "Kurita"),
            V("shadowhawk_SHD-2H", "SHD-2K", 2900, "RA:PPC; LT:LRM5; H:SRM2; RT:A_LRM,A_SRM", jj: 3),
            V("shadowhawk_SHD-2H", "SHD-5M", 3051, "RA:ERPPC; LT:SRM6; RT:LRM5; H:ML; CT:A_SRM,A_LRM", jj: 3, dhs: true),
            V("shadowhawk_SHD-2H", "SHD-2Hb", 2580, "RA:AC5; LT:LRM5; H:SRM2; LA:ML; RT:A_AC5,A_LRM", jj: 3),
            V("griffin_GRF-1N", "GRF-2N", 2620, "RA:PPC; LT:SRM4,A_SRM; RT:ML", jj: 5),
            V("griffin_GRF-1N", "GRF-3M", 3052, "RA:ERPPC; LT:LRM10; RT:A_LRM; H:MPL", jj: 5, dhs: true),
            V("griffin_GRF-1N", "GRF-5M", 3060, "RA:ERLL; LT:LRM10; RT:A_LRM; LA:MPL,MPL", jj: 5, dhs: true),
            V("kintaro_KTO-18", "KTO-19", 3049, "LT:SRM6,SRM6; RT:LRM5; LA:ML; RA:ML; CT:A_SRM,A_LRM", dhs: true),
            V("kintaro_KTO-18", "KTO-20", 3055, "LT:SRM6; RT:SRM6; LA:MPL; RA:MPL; CT:A_SRM,A_SRM", dhs: true),
            V("bullshark_BSK-M3", "BSK-3G", 3050, "RA:GR; LT:LRM15; RT:A_GR,A_LRM; CT:ML"),

            // ---- Heavy ----
            V("dragon_DRG-1N", "DRG-1C", 2754, "RA:AC10; LT:LRM10; CT:ML; LA:ML; RT:A_AC10,A_LRM"),
            V("dragon_DRG-1N", "DRG-5N", 3052, "RA:PPC; LT:LRM10; CT:MPL; LA:MPL; RT:A_LRM", dhs: true, factions: "Kurita"),
            V("quickdraw_QKD-4G", "QKD-4H", 2779, "LT:SRM4; RT:SRM4; LA:ML,ML; RA:ML,ML; CT:A_SRM", jj: 5),
            V("quickdraw_QKD-4G", "QKD-5M", 3050, "LT:LRM10; LA:MPL,MPL; RA:MPL,MPL; H:SL; RT:A_LRM", jj: 5, dhs: true),
            V("catapult_CPLT-C1", "CPLT-A1", 2561, "LA:LRM20; RA:LRM20; CT:A_LRM; LT:A_LRM", jj: 4),
            V("catapult_CPLT-C1", "CPLT-C3", 2731, "LA:LRM15; RA:LRM15; LT:ML; RT:ML; CT:A_LRM", jj: 4),
            V("catapult_CPLT-C1", "CPLT-K3", 3057, "LA:ERPPC; RA:ERPPC; LT:MPL; RT:MPL", jj: 4, dhs: true, factions: "Kurita"),
            V("jagermech_JM6-S", "JM6-DD", 3051, "LA:AC5,AC5; RA:AC5,AC5; LT:ML; RT:ML; CT:A_AC5,A_AC5"),
            V("jagermech_JM6-S", "JM6-H", 3059, "LA:GR; RA:GR; LT:A_GR; RT:A_GR; CT:ML", dhs: true),
            V("cataphract_CTF-1X", "CTF-2X", 3050, "RA:AC10; LA:LPL; CT:ML; LT:A_AC10", jj: 4, dhs: true, factions: "Liao"),
            V("cataphract_CTF-1X", "CTF-3D", 3053, "RA:GR; LA:MPL,MPL; LT:A_GR,A_GR", jj: 4, dhs: true, factions: "Davion"),
            V("thunderbolt_TDR-5S", "TDR-5D", 3021, "RA:PPC; LT:LRM15; LA:ML,ML; RT:SRM2; CT:A_LRM,A_SRM"),
            V("thunderbolt_TDR-5S", "TDR-7M", 3056, "RA:ERLL; LT:LRM15; LA:MPL,MPL; CT:A_LRM", dhs: true),
            V("thunderbolt_TDR-5S", "TDR-9S", 3058, "RA:LL; LT:LRM15; LA:MPL,MPL,MPL; CT:A_LRM", dhs: true),
            V("grasshopper_GHR-5H", "GHR-5J", 3050, "RA:ERLL; LA:MPL; CT:MPL,MPL; LT:ML; RT:ML", jj: 6, dhs: true),
            V("grasshopper_GHR-5H", "GHR-6K", 3058, "RA:LL; LA:MPL; CT:MPL; LT:LRM5; RT:A_LRM", jj: 6, dhs: true, factions: "Kurita"),
            V("orion_ON1-K", "ON1-M", 3053, "RA:GR; LT:LRM15; RT:SRM4; LA:MPL; CT:A_GR,A_LRM,A_SRM", dhs: true),
            V("orion_ON1-K", "ON2-M", 3060, "RA:GR; LT:LRM20; RT:SRM4; LA:MPL; CT:A_GR,A_LRM,A_SRM", dhs: true),
            V("archer_ARC-2R", "ARC-2K", 2770, "LT:LRM20; RT:LRM20; LA:LL; RA:LL; CT:A_LRM", factions: "Kurita"),
            V("archer_ARC-2R", "ARC-4M", 3052, "LT:LRM20; RT:LRM20; LA:MPL; RA:MPL; CT:A_LRM,A_LRM", dhs: true),
            V("archer_ARC-2R", "ARC-5S", 3058, "LT:LRM15; RT:LRM15; LA:ERML,MPL; RA:ERML,MPL; CT:A_LRM", dhs: true, factions: "Steiner"),
            V("rifleman_RFL-3N", "RFL-5M", 3053, "LA:LL,AC5; RA:LL,AC5; LT:A_AC5,A_AC5", dhs: true),
            V("rifleman_RFL-3N", "RFL-5D", 3053, "LA:LPL,AC10; RA:LPL,AC10; LT:A_AC10,A_AC10", dhs: true, factions: "Davion"),
            V("warhammer_WHM-6R", "WHM-6K", 2515, "LA:PPC; RA:PPC; LT:ML; RT:ML,SRM6,A_SRM", factions: "Kurita"),
            V("warhammer_WHM-6R", "WHM-7M", 3052, "LA:PPC; RA:PPC; LT:ML; RT:ML,SRM6,A_SRM; H:MG", dhs: true),
            V("warhammer_WHM-6R", "WHM-8D", 3058, "LA:ERPPC; RA:ERPPC; LT:MPL; RT:MPL,SRM6,A_SRM", dhs: true, factions: "Davion"),
            V("marauder_MAD-3R", "MAD-5D", 3052, "LA:ERPPC,MPL; RA:ERPPC,MPL; CT:AC5; RT:A_AC5,A_AC5", dhs: true, factions: "Davion"),
            V("marauder_MAD-3R", "MAD-4A", 3050, "LA:LPL,MPL; RA:LPL,MPL; CT:AC10; RT:A_AC10,A_AC10", dhs: true),
            V("marauder_MAD-3R", "MAD-5M", 3054, "LA:ERPPC; RA:LL,MPL; CT:GR; RT:A_GR,A_GR", dhs: true),
            V("blackknight_BL-6-KNT", "BL-7-KNT", 3054, "RA:ERPPC; LA:LPL; CT:MPL; LT:ML,ML; RT:ML,ML", dhs: true),
            V("blackknight_BL-6-KNT", "BL-9-KNT", 3062, "RA:ERLL; LA:LPL; CT:MPL,MPL; LT:ERML; RT:ERML", dhs: true),
            V("crab_CRB-27", "CRB-30", 3062, "RA:LL; LA:LL; CT:ERML; H:SPL", dhs: true),
            V("cyclops_CP-10-Z", "CP-11-A", 3051, "RA:AC10; LT:LRM10; RT:SRM4; CT:A_AC10,A_LRM,A_SRM", dhs: true),
            V("hatchetman_HCT-3F", "HCT-5S", 3052, "RT:AC10; CT:MPL,MPL; LT:A_AC10", jj: 4, dhs: true, factions: "Steiner"),

            // ---- Assault ----
            V("awesome_AWS-8Q", "AWS-8R", 2665, "LA:LRM15; RA:LRM15; RT:LL; LT:A_LRM; H:SL"),
            V("awesome_AWS-8Q", "AWS-8V", 2722, "RA:PPC; LT:LRM15; RT:LL; H:SL; CT:A_LRM"),
            V("awesome_AWS-8Q", "AWS-9M", 3053, "RA:ERPPC; LT:ERPPC; RT:ERPPC; H:SPL", dhs: true),
            V("victor_VTR-9B", "VTR-9A", 2508, "RA:AC20; LT:SRM4; LA:ML,ML; RT:A_AC20,A_AC20; CT:A_SRM", jj: 4),
            V("victor_VTR-9B", "VTR-9K", 3048, "RA:GR; LT:SRM4; LA:MPL,MPL; RT:A_GR,A_GR; CT:A_SRM", jj: 4, dhs: true, factions: "Kurita"),
            V("zeus_ZEU-6S", "ZEU-6A", 3022, "RA:AC10; LA:LL; LT:LRM15; RT:A_AC10,A_LRM; CT:ML"),
            V("zeus_ZEU-6S", "ZEU-9S", 3053, "RA:ERLL; LA:LPL; LT:LRM15; RT:A_LRM,A_LRM; CT:MPL", dhs: true, factions: "Steiner"),
            V("battlemaster_BLR-1G", "BLR-1D", 3010, "RA:PPC; LT:ML,ML,ML; RT:ML,ML,ML; CT:SRM6,A_SRM"),
            V("battlemaster_BLR-1G", "BLR-3M", 3054, "RA:ERPPC; LT:MPL,MPL,MPL; RT:MPL,MPL,MPL; CT:SRM6,A_SRM", dhs: true),
            V("battlemaster_BLR-1G", "BLR-3S", 3053, "RA:ERLL; LT:MPL,MPL; RT:MPL,MPL; LA:ERLL; CT:SRM6,A_SRM", dhs: true, factions: "Steiner"),
            V("stalker_STK-3F", "STK-3H", 3025, "LA:LRM10,LL; RA:LRM10,LL; LT:SRM6,ML; RT:SRM6,ML; CT:A_LRM,A_SRM"),
            V("stalker_STK-3F", "STK-4N", 2950, "LA:LRM10,LL; RA:LRM10,LL; LT:SRM6,ML,ML; RT:SRM6,ML,ML; CT:A_LRM,A_SRM"),
            V("stalker_STK-3F", "STK-5M", 3052, "LA:LRM10,ERLL; RA:LRM10,ERLL; LT:SRM6,MPL; RT:SRM6,MPL; CT:A_LRM,A_SRM", dhs: true),
            V("highlander_HGN-733", "HGN-732", 2592, "RA:GR; LT:LRM20; RT:SRM6; LA:ML,ML; CT:A_GR,A_LRM,A_SRM", jj: 3),
            V("highlander_HGN-733", "HGN-734", 3054, "RA:GR; LT:LRM15; RT:SRM6; LA:MPL,MPL; CT:A_GR,A_LRM,A_SRM", jj: 3, dhs: true),
            V("banshee_BNC-3E", "BNC-5S", 3050, "RA:ERPPC; LA:ERPPC; RT:AC10; LT:A_AC10; CT:SPL", dhs: true, factions: "Davion"),
            V("banshee_BNC-3E", "BNC-3Q", 2990, "RA:PPC; LA:AC5; LT:A_AC5; CT:SL; RT:ML,ML"),
            V("atlas_AS7-D", "AS7-RS", 2755, "RA:ML; LA:ML; RT:LRM20,ML; LT:SRM6,ML; CT:AC20,A_AC20; RL:A_LRM,A_SRM"),
            V("atlas_AS7-D", "AS7-K", 3050, "RA:LPL,ERML; LA:LPL,ERML; RT:GR,A_GR; LT:LRM20,A_LRM; CT:A_GR", jj: 3, dhs: true, factions: "Kurita"),
            V("atlas_AS7-D", "AS7-S", 3053, "RA:ML; LA:ML; RT:LRM15,ML; LT:SRM6,ML; CT:AC20,A_AC20; RL:A_LRM,A_SRM,A_AC20", dhs: true, factions: "Steiner"),
            V("kingcrab_KGC-0000", "KGC-001", 3053, "RA:GR; LA:GR; LT:LRM15; RT:MPL; CT:A_GR,A_GR,A_LRM", dhs: true),
            V("kingcrab_KGC-0000", "KGC-000b", 2805, "RA:AC20; LA:AC20; LT:LRM15; RT:ML; CT:A_AC20,A_AC20,A_LRM"),
            V("annihilator_ANH-1A", "ANH-2A", 3054, "RA:GR,GR; LA:GR,GR; LT:A_GR,A_GR; RT:A_GR,A_GR; CT:MPL", dhs: true),
        };

        /// <summary>Intro year of each stock variant, for the era filter. Approximate where canon is unclear.</summary>
        public static readonly Dictionary<string, int> StockYears = new Dictionary<string, int>
        {
            { "annihilator_ANH-1A", 2697 }, { "annihilator_ANH-JH", 3025 },
            { "archer_ARC-2R", 2474 }, { "archer_ARC-2S", 3021 }, { "archer_ARC-LS", 3025 }, { "archer_ARC-XO", 3025 },
            { "assassin_ASN-101", 3050 }, { "assassin_ASN-21", 2676 },
            { "atlas_AS7-D", 2755 }, { "atlas_AS7-D-HT", 3025 }, { "atlas_AS7-GG", 3025 },
            { "awesome_AWS-8Q", 2665 }, { "awesome_AWS-8T", 2677 },
            { "banshee_BNC-3E", 2445 }, { "banshee_BNC-3M", 2755 }, { "banshee_BNC-3S", 3030 },
            { "battlemaster_BLR-1G", 2633 }, { "battlemaster_BLR-1GB", 2750 }, { "battlemaster_BLR-1S", 3025 },
            { "blackjack_BJ-1", 2949 }, { "blackjack_BJ-1DB", 3025 },
            { "blackknight_BL-6-KNT", 2578 }, { "blackknight_BL-6b-KNT", 2748 },
            { "bullshark_BSK-M3", 3025 }, { "bullshark_BSK-MAZ", 3025 },
            { "cataphract_CTF-0X", 3025 }, { "cataphract_CTF-1X", 2780 },
            { "catapult_CPLT-C1", 2561 }, { "catapult_CPLT-C4", 2730 }, { "catapult_CPLT-K2", 2691 },
            { "centurion_CN9-A", 2801 }, { "centurion_CN9-AL", 2817 }, { "centurion_CN9-AS", 3025 },
            { "cicada_CDA-2A", 2740 }, { "cicada_CDA-3C", 3015 },
            { "commando_COM-1B", 2486 }, { "commando_COM-2D", 2486 },
            { "crab_CRB-27", 2719 }, { "crab_CRB-27b", 2750 },
            { "cyclops_CP-10-HQ", 2710 }, { "cyclops_CP-10-Q", 2710 }, { "cyclops_CP-10-Z", 2710 },
            { "dragon_DRG-1N", 2754 }, { "granddragon_DRG-1G", 2754 },
            { "enforcer_ENF-4R", 2789 },
            { "firestarter_FS9-H", 2713 },
            { "flea_FLE-15", 2510 }, { "flea_FLE-4", 2510 },
            { "grasshopper_GHR-5H", 2780 },
            { "griffin_GRF-1N", 2492 }, { "griffin_GRF-1S", 3020 }, { "griffin_GRF-4N", 3025 },
            { "hatchetman_HCT-3F", 3023 }, { "hatchetman_HCT-3X", 3025 },
            { "highlander_HGN-732b", 2750 }, { "highlander_HGN-733", 2592 }, { "highlander_HGN-733P", 2592 },
            { "hunchback_HBK-4G", 2572 }, { "hunchback_HBK-4P", 2700 },
            { "jagermech_JM6-A", 2774 }, { "jagermech_JM6-S", 2774 },
            { "javelin_JVN-10A", 2751 }, { "javelin_JVN-10F", 2751 }, { "javelin_JVN-10N", 2751 },
            { "jenner_JR7-D", 2784 },
            { "kingcrab_KGC-0000", 2550 }, { "kingcrab_KGC-V-0000", 3025 },
            { "kintaro_KTO-18", 2587 },
            { "locust_LCT-1E", 2499 }, { "locust_LCT-1M", 2499 }, { "locust_LCT-1S", 2499 }, { "locust_LCT-1V", 2499 },
            { "marauder_MAD-2R", 2819 }, { "marauder_MAD-3D", 3020 }, { "marauder_MAD-3R", 2819 }, { "marauder_MAD-BH", 3025 }, { "marauder_MAD-CM", 3025 },
            { "orion_ON1-K", 2525 }, { "orion_ON1-V", 2525 },
            { "panther_PNT-9R", 2739 }, { "panther1b_PNT-9R", 2739 },
            { "phoenixhawk_PXH-1", 2568 }, { "phoenixhawk_PXH-1K", 2568 }, { "phoenixhawk_PXH-1b", 2750 },
            { "quickdraw_QKD-4G", 2779 }, { "quickdraw_QKD-5A", 2779 },
            { "raven_RVN-1X", 3049 }, { "raven_RVN-3X", 3049 },
            { "rifleman_RFL-3C", 2770 }, { "rifleman_RFL-3N", 2770 }, { "rifleman_RFL-4D", 2770 }, { "rifleman_RFL-RIP", 3025 },
            { "shadowhawk_SHD-2D", 2550 }, { "shadowhawk_SHD-2H", 2550 }, { "shadowhawk1b_SHD-2D", 2550 },
            { "spider_SDR-5K", 2650 }, { "spider_SDR-5V", 2650 },
            { "stalker_STK-3F", 2594 },
            { "thunderbolt_TDR-5S", 2505 }, { "thunderbolt_TDR-5SE", 2505 }, { "thunderbolt_TDR-5SS", 2505 },
            { "trebuchet_TBT-5N", 2679 }, { "trebuchet_TBT-7K", 3020 },
            { "urbanmech_UM-R60", 2675 }, { "urbanmech_UM-R60L", 3025 }, { "urbanmech_UM-R90", 3025 },
            { "victor_VTR-9B", 2508 }, { "victor_VTR-9S", 3025 },
            { "vindicator_VND-1AA", 2827 }, { "vindicator_VND-1R", 2827 },
            { "vulcan_VL-2T", 2725 }, { "vulcan_VL-5T", 2730 },
            { "warhammer_WHM-6D", 2515 }, { "warhammer_WHM-6R", 2515 }, { "warhammer_WHM-7A", 2515 }, { "warhammer_WHM-BW", 3025 },
            { "wolverine_WVR-6K", 2575 }, { "wolverine_WVR-6R", 2575 },
            { "zeus_ZEU-5T", 3025 }, { "zeus_ZEU-6S", 2787 }, { "zeus_ZEU-6T", 2787 },
        };

        /// <summary>Clan pack 'Mechs appear with the invasion (3050); second-line IIC designs too.</summary>
        public const int ClanYear = 3050;

        /// <summary>Unknown units (other mods, hero 'Mechs) count as Succession Wars era.</summary>
        public const int DefaultYear = 3025;
    }
}
