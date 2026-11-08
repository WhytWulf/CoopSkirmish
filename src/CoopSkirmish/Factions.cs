using System.Collections.Generic;
using System.Linq;

namespace CoopSkirmish
{
    internal enum EnemyFaction
    {
        Random,
        StockLances,
        Davion,
        Steiner,
        Kurita,
        Liao,
        Marik,
        ComStar,
        Mercenary,
        Pirates,
        Wolf,
        JadeFalcon,
        GhostBear,
        SmokeJaguar,
        NovaCat,
        SteelViper,
        DiamondShark,
        HellsHorses,
        WolfInExile
    }

    internal enum LanceRole
    {
        Random,
        Recon,
        Striker,
        Battle,
        FireSupport,
        Assault,
        Garrison
    }

    /// <summary>One faction's flavour (spec/20): favoured chassis or house tag, and signature formations.</summary>
    internal sealed class FactionInfo
    {
        public EnemyFaction Id;
        public string Name;
        public bool Clan;
        public string HouseTag;           // stock 'Mechs tagged with it are favoured (Inner Sphere)
        public string[] Favoured = new string[0]; // chassis keys favoured (Clans; also ComStar etc.)
        public int FirstYear;             // earliest year the faction fields forces
        public Formation[] Formations = new Formation[0];
    }

    internal sealed class Formation
    {
        public string Name;
        public LanceRole Role;
        public string[] Chassis;          // chassis keys, one per unit
    }

    internal static class Factions
    {
        public static readonly string[] RoleNames = { "Random", "Recon", "Striker", "Battle", "Fire support", "Assault", "Garrison" };

        private static Formation F(string name, LanceRole role, params string[] chassis) =>
            new Formation { Name = name, Role = role, Chassis = chassis };

        public static readonly FactionInfo[] All =
        {
            new FactionInfo { Id = EnemyFaction.Random, Name = "Random" },
            new FactionInfo { Id = EnemyFaction.StockLances, Name = "Stock lances" },
            new FactionInfo { Id = EnemyFaction.Davion, Name = "House Davion", HouseTag = "Davion",
                Formations = new[] { F("Davion Assault Guard", LanceRole.Assault, "battlemaster", "atlas", "victor", "enforcer"),
                                     F("Davion Heavy Guard", LanceRole.Battle, "centurion", "enforcer", "wolverine", "jenner") } },
            new FactionInfo { Id = EnemyFaction.Steiner, Name = "House Steiner", HouseTag = "Steiner",
                Formations = new[] { F("Lyran Assault Lance", LanceRole.Assault, "atlas", "zeus", "banshee", "hatchetman"),
                                     F("Lyran Heavy Lance", LanceRole.Battle, "zeus", "griffin", "archer", "commando") } },
            new FactionInfo { Id = EnemyFaction.Kurita, Name = "House Kurita", HouseTag = "Kurita",
                Formations = new[] { F("Draconis Battle Lance", LanceRole.Battle, "dragon", "panther", "jenner", "catapult"),
                                     F("Genyosha Strike Lance", LanceRole.Striker, "panther", "jenner", "phoenixhawk", "grasshopper") } },
            new FactionInfo { Id = EnemyFaction.Liao, Name = "House Liao", HouseTag = "Liao",
                Formations = new[] { F("Capellan Strike Lance", LanceRole.Battle, "vindicator", "raven", "cataphract", "cicada") } },
            new FactionInfo { Id = EnemyFaction.Marik, Name = "House Marik", HouseTag = "Marik",
                Formations = new[] { F("Free Worlds Battle Lance", LanceRole.Battle, "orion", "thunderbolt", "griffin", "wolverine") } },
            new FactionInfo { Id = EnemyFaction.ComStar, Name = "ComStar", FirstYear = 2785,
                Favoured = new[] { "blackknight", "highlander", "phoenixhawk", "crab", "kingcrab", "flea", "cyclops", "battlemaster" },
                Formations = new[] { F("Com Guard Level II", LanceRole.Battle, "blackknight", "highlander", "phoenixhawk", "crab") } },
            new FactionInfo { Id = EnemyFaction.Mercenary, Name = "Mercenaries",
                Formations = new[] { F("Kell Hounds Lance", LanceRole.Battle, "marauder", "archer", "phoenixhawk", "wolverine"),
                                     F("Gray Death Lance", LanceRole.Battle, "shadowhawk", "marauder", "locust", "phoenixhawk") } },
            new FactionInfo { Id = EnemyFaction.Pirates, Name = "Pirates",
                Favoured = new[] { "locust", "urbanmech", "shadowhawk", "vulcan", "firestarter", "commando", "spider", "hunchback" },
                Formations = new[] { F("Pirate Raiders", LanceRole.Recon, "locust", "urbanmech", "shadowhawk", "vulcan") } },
            new FactionInfo { Id = EnemyFaction.Wolf, Name = "Clan Wolf", Clan = true, FirstYear = 3050,
                Favoured = new[] { "madcat", "direwolf", "iceferret", "stormcrow", "maddog" },
                Formations = new[] { F("Wolf Command Star", LanceRole.Assault, "direwolf", "madcat", "madcat", "maddog", "stormcrow") } },
            new FactionInfo { Id = EnemyFaction.JadeFalcon, Name = "Clan Jade Falcon", Clan = true, FirstYear = 3050,
                Favoured = new[] { "summoner", "kitfox", "gargoyle", "hellbringer", "shadowcat" },
                Formations = new[] { F("Falcon Guard Star", LanceRole.Battle, "summoner", "summoner", "hellbringer", "kitfox", "gargoyle") } },
            new FactionInfo { Id = EnemyFaction.GhostBear, Name = "Clan Ghost Bear", Clan = true, FirstYear = 3050,
                Favoured = new[] { "kodiak", "executioner", "nova", "gargoyle", "highlanderiic" },
                Formations = new[] { F("Bear Kodiak Star", LanceRole.Assault, "kodiak", "kodiak", "executioner", "gargoyle", "nova") } },
            new FactionInfo { Id = EnemyFaction.SmokeJaguar, Name = "Clan Smoke Jaguar", Clan = true, FirstYear = 3050,
                Favoured = new[] { "ebonjaguar", "warhawk", "hellbringer", "madcat", "stormcrow" },
                Formations = new[] { F("Jaguar Cauldron Star", LanceRole.Battle, "ebonjaguar", "ebonjaguar", "hellbringer", "madcat", "warhawk") } },
            new FactionInfo { Id = EnemyFaction.NovaCat, Name = "Clan Nova Cat", Clan = true, FirstYear = 3050,
                Favoured = new[] { "shadowcat", "nova", "linebacker", "warhawk", "summoner" },
                Formations = new[] { F("Nova Cat Striker Star", LanceRole.Striker, "shadowcat", "shadowcat", "nova", "nova", "linebacker") } },
            new FactionInfo { Id = EnemyFaction.SteelViper, Name = "Clan Steel Viper", Clan = true, FirstYear = 3050,
                Favoured = new[] { "viper", "hunchbackiic", "warhammeriic", "riflemaniic", "marauderiic" },
                Formations = new[] { F("Viper Garrison Star", LanceRole.Garrison, "hunchbackiic", "riflemaniic", "warhammeriic", "marauderiic", "viper") } },
            new FactionInfo { Id = EnemyFaction.DiamondShark, Name = "Clan Diamond Shark", Clan = true, FirstYear = 3050,
                Favoured = new[] { "mistlynx", "stormcrow", "adder", "linebacker", "executioner" },
                Formations = new[] { F("Shark Trade Star", LanceRole.Battle, "stormcrow", "mistlynx", "adder", "linebacker", "executioner") } },
            new FactionInfo { Id = EnemyFaction.HellsHorses, Name = "Clan Hell's Horses", Clan = true, FirstYear = 3050,
                Favoured = new[] { "mistlynx", "kitfox", "iceferret", "linebacker", "adder" },
                Formations = new[] { F("Horses Recon Star", LanceRole.Recon, "mistlynx", "mistlynx", "kitfox", "iceferret", "adder") } },
            new FactionInfo { Id = EnemyFaction.WolfInExile, Name = "Wolf-in-Exile", Clan = true, FirstYear = 3058,
                Favoured = new[] { "madcat", "direwolf", "adder", "viper", "summoner" },
                Formations = new[] { F("Exile Battle Star", LanceRole.Battle, "madcat", "direwolf", "viper", "adder", "summoner") } },
        };

        public static readonly string[] Names = All.Select(f => f.Name).ToArray();

        public static FactionInfo Info(EnemyFaction faction) => All.First(f => f.Id == faction);

        /// <summary>Tonnage band per unit for each role (one entry per lance slot; the last repeats).</summary>
        public static readonly Dictionary<LanceRole, int[][]> Bands = new Dictionary<LanceRole, int[][]>
        {
            { LanceRole.Recon, new[] { new[] { 20, 35 }, new[] { 20, 35 }, new[] { 25, 40 }, new[] { 30, 45 } } },
            { LanceRole.Striker, new[] { new[] { 35, 55 }, new[] { 35, 55 }, new[] { 40, 60 }, new[] { 25, 50 } } },
            { LanceRole.Battle, new[] { new[] { 45, 65 }, new[] { 50, 70 }, new[] { 55, 75 }, new[] { 60, 85 } } },
            { LanceRole.FireSupport, new[] { new[] { 40, 70 }, new[] { 45, 75 }, new[] { 50, 80 }, new[] { 35, 60 } } },
            { LanceRole.Assault, new[] { new[] { 70, 100 }, new[] { 75, 100 }, new[] { 80, 100 }, new[] { 65, 90 } } },
            { LanceRole.Garrison, new[] { new[] { 50, 70 }, new[] { 55, 80 }, new[] { 60, 90 }, new[] { 50, 100 } } },
        };
    }
}
