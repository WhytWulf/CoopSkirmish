using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using CoopSkirmish;

// Checks of the mod's pure logic that need no running game.
internal static class LogicChecks
{
    private static int failures;

    public static int Run()
    {
        var table = CoopHostility.Build();
        // Indices: 0 World, 1 P1, 2 P1Support, 3 P2, 4 P2Support, 5 Employer,
        // 6 Target, 7 TargetsAlly, 8 NeutralToAll, 9 HostileToAll, 10 EmployersAlly.
        int[] humans = { 1, 2, 3, 4 };
        foreach (int a in humans)
        {
            foreach (int b in humans)
            {
                Expect(table[a, b] == Hostility.FRIENDLY, $"humans {a},{b} friendly");
            }
            Expect(table[a, 6] == Hostility.ENEMY && table[6, a] == Hostility.ENEMY, $"human {a} vs Target enemy");
            Expect(table[a, 7] == Hostility.ENEMY, $"human {a} vs TargetsAlly enemy");
            Expect(table[a, 10] == Hostility.FRIENDLY, $"human {a} vs EmployersAlly friendly");
            Expect(table[a, 8] == Hostility.NEUTRAL, $"human {a} vs NeutralToAll neutral");
            Expect(table[a, 9] == Hostility.ENEMY, $"human {a} vs HostileToAll enemy");
        }
        Expect(table[6, 7] == Hostility.FRIENDLY, "AI lances friendly");
        Expect(table[0, 9] == Hostility.FRIENDLY && table[9, 9] == Hostility.FRIENDLY, "World and HostileToAll friendly");
        Expect(table.GetLength(0) == 11 && table.GetLength(1) == 11, "table is 11x11");

        Expect(CoopSlots.TeamForSlot(1) == TeamGuids.Player1, "slot 1 -> P1");
        Expect(CoopSlots.TeamForSlot(2) == TeamGuids.Player2, "slot 2 -> P2");
        Expect(CoopSlots.TeamForSlot(3) == TeamGuids.Player1Support, "slot 3 -> P1Support");
        Expect(CoopSlots.TeamForSlot(4) == TeamGuids.Player2Support, "slot 4 -> P2Support");
        Expect(CoopSlots.TeamForSlot(0) == string.Empty, "slot 0 -> none");

        Expect(ModInfo.WithToken("abc") == "abc" + ModInfo.HashToken, "hash token appended");
        Expect(ModInfo.WithToken(ModInfo.WithToken("abc")) == "abc" + ModInfo.HashToken, "hash token idempotent");

        CoopSettings.Enabled = false;
        Expect(CoopSlots.MaxSessions() == 2, "versus admits 2");
        CoopSettings.Enabled = true;
        Expect(CoopSlots.MaxSessions() == 4, "co-op admits 4");
        CoopSettings.Enabled = false;

        CheckHostConnect();
        CheckTurnOrder();
        CheckCampaignStart();
        CheckEconomy();
        CheckWeaponData();
        CheckAirSupport();
        CheckVehicleHud();
        CheckClanData();
        CheckJoinCode();
        CheckConditions();
        CheckVariants();
        CheckFactions();
        CheckDlcShare();
        CheckEraOffers();
        CheckStageC();
        CheckGameDefs();
        CheckStarMap();

        Console.WriteLine(failures == 0 ? "logic checks passed" : $"{failures} logic checks failed");
        return failures;
    }

    // Phases count down from 4 to 1, as in the game (higher initiative acts first).
    private static void CheckTurnOrder()
    {
        TurnTeam<string>[] Teams()
        {
            var p1 = new TurnTeam<string>(false);
            p1.Units.Add(new KeyValuePair<int, string>(4, "A"));
            p1.Units.Add(new KeyValuePair<int, string>(4, "B"));
            var ai = new TurnTeam<string>(true);
            ai.Units.Add(new KeyValuePair<int, string>(4, "X"));
            ai.Units.Add(new KeyValuePair<int, string>(3, "Y"));
            var p2 = new TurnTeam<string>(false);
            p2.Units.Add(new KeyValuePair<int, string>(4, "C"));
            return new[] { p1, ai, p2 };
        }
        string Order(List<TurnActivation<string>> list) =>
            string.Join(" ", list.Select(a => $"{a.TeamIndex}@{a.Phase}{(a.MovesAll ? "*" : "")}/{a.Remaining}").ToArray());

        string interleaved = Order(TurnOrder.Predict(Teams(), 2, 4, 1, -1, true, false, 20));
        Expect(interleaved == "0@4/2 1@4/1 2@4/1 0@4/1 1@3/1", "interleaved round-robin: " + interleaved);

        string choosing = Order(TurnOrder.Predict(Teams(), 0, 4, 1, -1, true, true, 20));
        Expect(choosing == "1@4/1 2@4/1 0@4/1 1@3/1", "active team's pick is deducted: " + choosing);

        string free = Order(TurnOrder.Predict(Teams(), 2, 4, 1, -1, false, false, 20));
        Expect(free == "0@4*/2 1@4/1 2@4*/1 1@3/1", "free movement moves whole human lances: " + free);

        Expect(TurnOrder.Predict(Teams(), 2, 4, 1, -1, true, false, 2).Count == 2, "prediction is capped");
        Expect(TurnOrder.Predict(new TurnTeam<string>[0], 0, 4, 1, -1, true, false, 20).Count == 0, "no teams, no turns");
    }

    private static void CheckCampaignStart()
    {
        string withWeather = new CampaignStart("Assassinate_RecruitmentDrive", 123, 1).Encode() + "~wx:1:0:0:ArcticSunsetFoggy";
        Expect(CampaignStart.TryParse(MatchConditions.Strip(withWeather, out var weather), out var weathered) && weathered.OverrideId == "Assassinate_RecruitmentDrive"
               && weathered.Difficulty == 1 && weather != null, "campaign record parses once the weather is stripped");
        var start = new CampaignStart("SimpleBattle_AFavorToRegret", -12345, 6);
        Expect(CampaignStart.TryParse(start.Encode(), out var parsed) && parsed.OverrideId == start.OverrideId
               && parsed.Seed == -12345 && parsed.Difficulty == 6, "campaign start round-trips: " + start.Encode());
        Expect(!CampaignStart.TryParse("SimpleSkirmish_Default", out _), "vanilla override id is not a campaign start");
        Expect(!CampaignStart.TryParse("coop|x|notanumber|1", out _), "malformed campaign start rejected");
        // FNV-1a of "a" is 0xE40C292C; the seed is mixed into the offset basis.
        Expect(SeededSelection.Hash(0, "a") == unchecked((int)0xE40C292C), "stable hash");
        Expect(SeededSelection.Hash(1, "a") != SeededSelection.Hash(2, "a"), "seed changes hash");
    }

    // Values worked out by hand from the formulas and constants in spec/12 sections 3-4.
    private static void CheckEconomy()
    {
        Expect(Math.Abs(CompanyEconomy.DifficultyScale(1) - 1.0) < 1e-9, "S(1) = 1");
        Expect(Math.Abs(CompanyEconomy.DifficultyScale(8) - 5.2946) < 1e-3, "S(8) ~ 5.30");
        Expect(CompanyEconomy.ContractValue(1, 1, 0) == 200000, "difficulty 1 pays 200k");
        Expect(CompanyEconomy.ContractValue(4, 0.8, 1) == (long)Math.Round(CompanyEconomy.DifficultyScale(4) * 200000 * 0.8 * 1.15), "variance and type multiplier");
        Expect(CompanyEconomy.MissionPay(1000000, true, true) == 850000, "won: 75% share + 10% floor");
        Expect(CompanyEconomy.MissionPay(1000000, false, true) == 255000, "good-faith loss: 30%");
        Expect(CompanyEconomy.MissionPay(1000000, false, false) == 0, "bad-faith loss: nothing");
        Expect(CompanyEconomy.MissionXp(4, true, false, true) == 2000, "XP 4 x 500");
        Expect(CompanyEconomy.MissionXp(4, false, false, true) == 400, "XP on defeat x 0.2");
        Expect(CompanyEconomy.MissionXp(4, false, true, false) == 0, "XP on bad-faith retreat");
        Expect(CompanyEconomy.LevelCost(4) == 1600 && CompanyEconomy.LevelCost(9) == 8100, "100 n^2 skill cost");
        Expect(CompanyEconomy.InjuryCost(1, 3, false, false) == 160, "one injury = 160 points");
        Expect(CompanyEconomy.DaysFor(160, 6) == 27, "one injury heals in 27 days");
        Expect(CompanyEconomy.InjuryCost(3, 3, true, false) == 660, "incapacitated adds 180");
        Expect(Math.Abs(CompanyEconomy.DeathChance(false, 5) - 0.65) < 1e-9, "incapacitated death chance with guts 5");
        Expect(CompanyEconomy.PilotSalary(16, 0) == 30400 && CompanyEconomy.HiringCost(16) == 44800, "4/4/4/4 salary and hiring");
        Expect(CompanyEconomy.StructureTechPoints(10, false) == 3 && CompanyEconomy.StructureCBills(10, true) == 12000, "structure repair");

        var gun = SkillType.Gunnery;
        var pil = SkillType.Piloting;
        var gut = SkillType.Guts;
        Expect(CompanyTraining.CanTakePrimary(new SkillType[0], gun), "first primary allowed");
        Expect(!CompanyTraining.CanTakePrimary(new[] { gun, gun }, gun), "two per skill");
        Expect(!CompanyTraining.CanTakePrimary(new[] { gun, pil }, gut), "primaries from two skills only");
        Expect(CompanyTraining.CanTakePrimary(new[] { gun, pil }, pil), "second in an existing skill");
        Expect(!CompanyTraining.CanTakePrimary(new[] { gun, pil, pil }, gun), "three in all");

        var company = new Company { Name = "Test", Funds = 1000000, Seed = 7 };
        CompanySession.PassDays(company, 30);
        Expect(company.Day == 30 && company.Funds == 1000000 - CompanyEconomy.ShipMaintenanceCost, "payday after 30 days");
        double first = company.NextRoll();
        var again = new Company { Seed = 7 };
        Expect(Math.Abs(again.NextRoll() - first) < 1e-12, "company rolls repeat from the seed");
        Expect(CompanyStore.SafeFileName("a/b:c") == "a_b_c", "safe file name");
        string json = Newtonsoft.Json.JsonConvert.SerializeObject(new Company { Name = "X", Lance = { new LanceSlot { MechUid = "m", PilotUid = "p" } } });
        var back = Newtonsoft.Json.JsonConvert.DeserializeObject<Company>(json);
        Expect(back.Lance.Count == 1 && back.Lance[0].MechUid == "m" && back.Lance[0].PilotUid == "p", "company JSON round-trips");
    }

    // Salvage counts, prices, the store generator and the salvage draw (spec/12 sections 4.5, 5.1, 9.2-9.3).
    private static void CheckStageC()
    {
        Expect(CompanyEconomy.SalvageCount(-1, MissionResult.Victory, 0) == 5, "skirmish victory: 8 x 0.25 + 3");
        Expect(CompanyEconomy.SalvageCount(20, MissionResult.Retreat, 1) == 2, "retreat with one loss: 8 x 0.3");
        Expect(CompanyEconomy.SalvageCount(20, MissionResult.Defeat, 1) == 0, "defeat with a loss: nothing");
        Expect(CompanyEconomy.SalvageCount(0, MissionResult.Victory, 0) == 0, "no salvage rights");
        Expect(CompanyEconomy.PrioritySalvage(5) == 1 && CompanyEconomy.PrioritySalvage(40) == 8, "priority picks, at most 8");
        Expect(CompanyEconomy.SellPrice(100000, false) == 10240 && CompanyEconomy.SellPrice(100000, true) == 8000, "sell prices");
        Expect(CompanyEconomy.MechPartPrice(12980000) == 4326667, "mech part is a third of the mech");

        var weapons = Collection("w", ("w1", ShopItemType.Weapon, 2, 1), ("w2", ShopItemType.Weapon, 1, 1));
        var root = Collection("root", ("w", ShopItemType.Reference, 3, 1), ("ammo", ShopItemType.AmmunitionBox, 0, 1),
            ("ammo", ShopItemType.AmmunitionBox, 4, 1), ("mech", ShopItemType.Mech, 1, 1), ("bad", ShopItemType.Weapon, 1, 1));
        var found = new Dictionary<string, ItemCollectionDef> { { "w", weapons }, { "root", root } };
        var stock = new List<StoreItem>();
        CompanyShop.Generate(root, 0, new Random(1), id => found.TryGetValue(id, out var c) ? c : null,
            (kind, type, id) => id != "bad", stock, 0);
        Expect(stock.Single(i => i.Id == "ammo").Stock == -1, "unlimited wins when duplicates merge");
        Expect(stock.Single(i => i.Id == "mech").Kind == StoreItemKind.Mech, "mech rows become mechs");
        Expect(stock.All(i => i.Id != "bad"), "unavailable ids are skipped");
        Expect(stock.Where(i => i.Kind == StoreItemKind.Component && i.Type == ComponentType.Weapon).Sum(i => i.Stock) >= 3, "reference draws 3 weapon rows");

        var company = new Company { Name = "Salvage", Seed = 3 };
        var pool = new List<SalvageItem>
        {
            new SalvageItem { Id = "a", Type = ComponentType.Weapon, Name = "A", Count = 3, Weight = 6 },
            new SalvageItem { Id = "b", Type = ComponentType.HeatSink, Name = "B", Count = 4, Weight = 3 }
        };
        company.PendingSalvage = new SalvageOffer { Mission = "m", Total = 4, Priority = 1, Pool = pool };
        Expect(CompanySalvage.Pick(company.PendingSalvage, pool[1], 1), "pick one");
        Expect(!CompanySalvage.Pick(company.PendingSalvage, pool[0], 1), "only the priority count");
        CompanySalvage.Finalize(company);
        int a = CompanyInventory.Undamaged(company, "a"), b = CompanyInventory.Undamaged(company, "b");
        Expect(a + b == 4 && b >= 1 && company.PendingSalvage == null, "salvage awards the total, picks included");
        Expect(CompanyInventory.Take(company, "b", false) && CompanyInventory.Undamaged(company, "b") == b - 1, "take a spare");
        Expect(!CompanyInventory.Take(company, "b", true), "no damaged spare");
    }

    private static ItemCollectionDef Collection(string id, params (string id, ShopItemType type, int count, int weight)[] rows)
    {
        var def = new ItemCollectionDef();
        foreach (var row in rows)
        {
            def.Entries.Add(new ItemCollectionDef.Entry { ID = row.id, Type = row.type, Count = row.count, Weight = row.weight });
        }
        return def;
    }

    // The game's own def objects, without a DataManager: what the company file relies on.
    private static void CheckGameDefs()
    {
        string step = "pilot";
        try
        {
            string data = @"\\wsl.localhost\archlinux\home\rogerw\projects\Battletech\reference\data\";
            var pilot = new PilotDef();
            pilot.FromJSON(System.IO.File.ReadAllText(data + @"pilot\pilot_backer_Alaniz.json"));
            int gunnery = pilot.GetBaseSkill(SkillType.Gunnery);
            pilot.SetUnspentExperience(1234);
            step = "add skill";
            pilot.AddBaseSkill(SkillType.Gunnery, 1);
            Expect(pilot.GetBaseSkill(SkillType.Gunnery) == gunnery + 1, $"AddBaseSkill adds (gunnery {pilot.GetBaseSkill(SkillType.Gunnery)})");
            step = "tags";
            pilot.PilotTags.Add(CompanyDefs.UidTagPrefix + "abc");
            pilot.SetUnspentExperience(1234);
            // ToJSON needs the Unity engine, so the JSON round trip is checked in game only.
            var copy = pilot;
            Expect(CompanyDefs.UidOf(copy.PilotTags) == "abc", "pilot uid tag readable");
            // The PilotDef copy constructor needs the engine too (healing is checked in game).
            step = "mech";
            var stock = new MechDef();
            stock.FromJSON(System.IO.File.ReadAllText(data + @"mech\mechdef_atlas_AS7-D.json"));
            var mech = stock;
            Expect(CompanyDefs.UidOf(mech.MechTags) == null, "stock mech has no uid tag");
            var arm = mech.GetLocationLoadoutDef(ChassisLocations.LeftArm);
            arm.CurrentArmor = 1;
            arm.CurrentInternalStructure = 0;
            var torso = mech.GetLocationLoadoutDef(ChassisLocations.CenterTorso);
            torso.CurrentArmor = 2;
            CompanyDefs.RestoreAfterCombat(mech);
            Expect(arm.CurrentArmor == 0 && torso.CurrentArmor == torso.AssignedArmor && !CompanyDefs.HasAllLocations(mech),
                "armor restored only where structure survived; a destroyed location blocks deployment");
        }
        catch (Exception ex)
        {
            failures++;
            Console.WriteLine($"FAILED: game def checks threw at {step}: " + ex.GetBaseException().Message);
        }
    }

    // The mod's generated item files (spec/14) must parse with the game's own readers.
    private static void CheckWeaponData()
    {
        string data = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
        if (!System.IO.Directory.Exists(data))
        {
            Expect(false, "mod data folder copied next to PatchCheck: " + data);
            return;
        }
        int parsed = 0;
        void Each(string sub, Func<string, string> parse)
        {
            foreach (string file in System.IO.Directory.GetFiles(System.IO.Path.Combine(data, sub), "*.json"))
            {
                try
                {
                    string id = parse(System.IO.File.ReadAllText(file));
                    Expect(id == System.IO.Path.GetFileNameWithoutExtension(file), $"{sub}: id matches file name ({id})");
                    parsed++;
                }
                catch (Exception ex)
                {
                    Expect(false, $"{sub}/{System.IO.Path.GetFileName(file)} parses: {ex.GetBaseException().Message}");
                }
            }
        }
        Each("weapon", json =>
        {
            var def = new WeaponDef();
            def.FromJSON(json);
            Expect(def.ShotsWhenFired > 0 && def.Tonnage > 0 && def.InventorySize > 0, def.Description.Id + " has shots, tons, slots");
            Expect(def.RangeSplit != null && def.RangeSplit.Length == 3 && def.MaxRange >= def.MinRange, def.Description.Id + " ranges");
            return def.Description.Id;
        });
        Each("ammunitionBox", json =>
        {
            var def = new AmmunitionBoxDef();
            def.FromJSON(json);
            Expect(def.Capacity > 0, def.Description.Id + " capacity");
            return def.Description.Id;
        });
        Each("ammunition", json =>
        {
            var def = new AmmunitionDef();
            def.FromJSON(json);
            return def.Description.Id;
        });
        Each("upgrades", json =>
        {
            var def = new UpgradeDef();
            def.FromJSON(json);
            Expect(def.statusEffects != null && def.statusEffects.Length == 2, "Artemis has two effects");
            return def.Description.Id;
        });
        Each("heatsinks", json =>
        {
            var def = new HeatSinkDef();
            def.FromJSON(json);
            Expect(def.DissipationCapacity > 0, def.Description.Id + " dissipates heat");
            return def.Description.Id;
        });
        Expect(parsed >= 50, $"parsed {parsed} item files");
    }

    // The air support call rides on a MechMortarInvocation built by reflection (spec/15).
    private static void CheckAirSupport()
    {
        try
        {
            var center = new UnityEngine.Vector3(10f, 5f, -20f);
            var a = AirSupport.BuildInvocation("caller-guid", AirMission.Bombing, center, new UnityEngine.Vector3(0f, 3f, 2f));
            var b = AirSupport.BuildInvocation("caller-guid", AirMission.Recon, center, UnityEngine.Vector3.right);
            Expect(a.SourceGUID == "caller-guid" && a.ReferenceAbilityID == "CoopAir:Bombing", "invocation source and ability id");
            Expect(a.TargetPositions.Count == 2 && a.TargetPositions[0] == center, "invocation carries the target point");
            var dir = a.TargetPositions[1] - a.TargetPositions[0];
            Expect(System.Math.Abs(dir.y) < 1e-6 && System.Math.Abs(dir.z - 1f) < 1e-4, "direction is flattened and normalised");
            Expect(a.TargetGUIDs != null && a.ReferenceWeaponGUID == "", "invocation has empty target and weapon lists");
            Expect(!string.IsNullOrEmpty(a.InvocationID) && a.InvocationID != b.InvocationID, "invocation ids are unique");
            Expect(b.ReferenceAbilityID == "CoopAir:Recon", "recon ability id");
        }
        catch (Exception ex)
        {
            Expect(false, "air support invocation builds: " + ex.GetBaseException().Message);
        }
    }

    // Join codes round-trip, reject typos, and addresses parse (spec/18).
    private static void CheckJoinCode()
    {
        var random = new Random(7);
        int ok = 0;
        for (int i = 0; i < 2000; i++)
        {
            var bytes = new byte[4];
            random.NextBytes(bytes);
            int port = random.Next(1, 65536);
            string code = JoinCode.Encode(new System.Net.IPAddress(bytes), port);
            if (JoinCode.TryDecode(code.ToLowerInvariant(), out var back) && back.Port == port
                && back.Address.Equals(new System.Net.IPAddress(bytes)) && code.Length == 13)
            {
                ok++;
            }
        }
        Expect(ok == 2000, $"join codes round-trip ({ok}/2000)");
        string sample = JoinCode.Encode(System.Net.IPAddress.Parse("203.0.113.7"), 16052);
        int caught = 0;
        for (int i = 0; i < sample.Length; i++)
        {
            if (sample[i] == '-')
            {
                continue;
            }
            char other = sample[i] == '7' ? '8' : '7';
            if (!JoinCode.TryDecode(sample.Substring(0, i) + other + sample.Substring(i + 1), out _))
            {
                caught++;
            }
        }
        Console.WriteLine($"join code {sample}: {caught}/11 single-character typos rejected");
        Expect(caught == 11, "every single-character typo in a join code is rejected");
        Expect(JoinCode.TryParse("203.0.113.7", 16052, out var a, out _) && a.Port == 16052, "bare address uses the game port");
        Expect(JoinCode.TryParse(" 203.0.113.7:2000 ", 16052, out var b, out _) && b.Port == 2000, "address with port");
        Expect(JoinCode.TryParse(sample, 16052, out var c, out _) && c.ToString() == "203.0.113.7:16052", "code parses as an address");
        Expect(!JoinCode.TryParse("203.0.113.7:99999", 16052, out _, out _), "bad port refused");
        Expect(!JoinCode.TryParse("", 16052, out _, out _), "empty input refused");
    }

    // Each vehicle HUD transpiler must find the mech-only cast it replaces (spec/16).
    private static void CheckConditions()
    {
        // Start record round trip, with campaign and skirmish records in front.
        foreach (string record in new[] { "coopsk|3", new CampaignStart("ovr_battle", 42, 5).Encode() })
        {
            string rest = MatchConditions.Strip(record + "~wx:4:1:2:ArcticDayFrozen", out var got);
            Expect(rest == record, "conditions strip leaves the start record intact");
            Expect(got != null && got.Weather == WeatherKind.Blizzard && got.Severe && got.Size == MapSize.Huge && got.Mood == "ArcticDayFrozen",
                "conditions survive the start record");
        }
        Expect(MatchConditions.Strip("coopsk|3", out var none) == "coopsk|3" && none == null, "no conditions on an old record");
        MatchConditions.Strip("coopsk|3~wx:0:0:0:", out var random);
        Expect(random == null, "an unresolved Random is refused");
        MatchConditions.Strip("coopsk|3~wx:6:0:1:", out var fog);
        Expect(fog != null && fog.Weather == WeatherKind.Fog && fog.Mood == "", "empty mood kept as unchanged");

        // Caps when weather stacks on the biome.
        Expect(Math.Abs(WeatherEffects.CombinedHeatSinks(0.6f, 0.6f) - WeatherEffects.MinHeatSinks) < 1e-4, "heat-sink cap");
        Expect(Math.Abs(WeatherEffects.CombinedHeatSinks(1f, 0.75f) - 0.75f) < 1e-4, "heat sinks stack below the cap");
        foreach (WeatherKind w in Enum.GetValues(typeof(WeatherKind)))
        {
            foreach (bool severe in new[] { false, true })
            {
                var e = MatchConditions.EffectOf(w, severe);
                Expect(e.Sight >= WeatherEffects.MinSight && e.Sensors > 0f, $"{w} sight within caps");
            }
        }

        // Random only rolls conditions that suit the biome.
        var rng = new Random(7);
        for (int i = 0; i < 500; i++)
        {
            Expect(MatchConditions.Roll("lunarVacuum", rng) == WeatherKind.Clear, "no weather on the moon");
            var desert = MatchConditions.Roll("desertParched", rng);
            Expect(desert != WeatherKind.Blizzard && desert != WeatherKind.Rain && desert != WeatherKind.Random, "no snow or rain in the desert");
            var polar = MatchConditions.Roll("polarFrozen", rng);
            Expect(polar != WeatherKind.ExtremeHeat && polar != WeatherKind.DustStorm, "no heat or dust on ice");
        }

        // Visual moods.
        var arctic = new[] { "ArcticDayFoggy", "ArcticDayFrozen", "ArcticNightFoggy", "Mission6" };
        Expect(MatchConditions.PickMood(WeatherKind.Blizzard, arctic, rng) == "ArcticDayFrozen", "blizzard picks a frozen mood");
        Expect(MatchConditions.PickMood(WeatherKind.Fog, arctic, rng) == "ArcticNightFoggy", "fog prefers a night fog");
        Expect(MatchConditions.PickMood(WeatherKind.Rain, new[] { "AridDayClear" }, rng) == null, "no matching mood keeps the contract's");
        Expect(MatchConditions.PickMood(WeatherKind.Clear, arctic, rng) == null, "clear keeps the contract's mood");

        // Battle area: scaled, inside the terrain, never smaller than designed.
        Expect(MapSizing.Widen(400, 0f, 2f, 924f) == 800, "huge doubles a central area");
        Expect(MapSizing.Widen(600, 0f, 1.5f, 924f) == 900, "large is x1.5");
        Expect(MapSizing.Widen(800, 600f, 2f, 924f) == 800, "an off-centre area keeps its designed size");
        Expect(MapSizing.Widen(800, 500f, 1.5f, 924f) == 848, "clamped to the terrain edge");
    }

    private static void CheckVariants()
    {
        var ids = new HashSet<string>();
        foreach (var v in VariantTable.Variants)
        {
            var parsed = VariantBuilder.Parse(v.Loadout, out string error);
            Expect(parsed != null && parsed.Count > 0, $"variant {v.Variant} loadout parses ({error})");
            string baseKey = v.Base.Substring("mechdef_".Length);
            Expect(VariantTable.StockYears.ContainsKey(baseKey), $"variant {v.Variant} base {v.Base} is a known stock 'Mech");
            Expect(ids.Add(VariantBuilder.VariantId(v)), $"variant {v.Variant} id is unique");
            Expect(v.Year >= 2439 && v.Year <= 3081, $"variant {v.Variant} year in range");
            Expect(v.JumpJets >= 0 && v.JumpJets <= 8, $"variant {v.Variant} jump jets");
        }
        Expect(VariantTable.Variants.Length >= 100, "at least 100 canon variants");
        Expect(VariantBuilder.ChassisKey("mechdef_wolverine_WVR-6R") == "wolverine", "chassis key of a stock id");
        Expect(VariantBuilder.ChassisKey("mechdef_coopv_wolverine_WVR-6M") == "wolverine", "chassis key of a variant id");
        Expect(VariantBuilder.Parse("XX:ML", out _) == null && VariantBuilder.Parse("RA:BFG", out _) == null, "bad loadouts refused");

        // Era: stock years, Clan exemption, unknown units default to the Succession Wars.
        Expect(ForceVariety.InEra("mechdef_atlas_AS7-D", Era.StarLeague), "AS7-D in the Star League");
        Expect(!ForceVariety.InEra("mechdef_assassin_ASN-101", Era.SuccessionWars), "ASN-101 (3050) not in the Succession Wars");
        Expect(ForceVariety.InEra("mechdef_raven_RVN-3X", Era.ClanInvasion), "Raven in the Clan Invasion");
        Expect(ForceVariety.InEra(ClanPack.MechPrefix + "madcat_Prime", Era.StarLeague), "Clan 'Mechs exempt from the era");
        Expect(!ForceVariety.InEra("mechdef_unknown_X", Era.StarLeague) && ForceVariety.InEra("mechdef_unknown_X", Era.SuccessionWars), "unknown 'Mechs are Succession Wars");
        Expect(ForceVariety.InEra("mechdef_raven_RVN-3X", Era.Any), "any era allows everything");
    }

    private static void CheckFactions()
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "src", "CoopClan")))
        {
            dir = System.IO.Path.GetDirectoryName(dir.TrimEnd(System.IO.Path.DirectorySeparatorChar));
        }
        var clanKeys = new HashSet<string>(dir == null ? new string[0] :
            System.IO.Directory.GetFiles(System.IO.Path.Combine(dir, "src", "CoopClan", "mech"), "*.json")
                .Select(f => ForceGenerator.Key(System.IO.Path.GetFileNameWithoutExtension(f))));
        var isKeys = new HashSet<string>(VariantTable.StockYears.Keys.Select(k => VariantBuilder.ChassisKey("mechdef_" + k)));
        Expect(clanKeys.Contains("madcat") && isKeys.Contains("wolverine"), "chassis key sets found");
        Expect(Factions.Names.Length == Enum.GetValues(typeof(EnemyFaction)).Length, "a name for every faction");
        foreach (var f in Factions.All)
        {
            Expect(f.Id == EnemyFaction.Random || f.Id == EnemyFaction.StockLances || f.Clan || f.HouseTag != null || f.Favoured.Length > 0 || f.Id == EnemyFaction.Mercenary,
                $"{f.Name} has a flavour");
            foreach (var formation in f.Formations)
            {
                Expect(formation.Chassis.Length == (f.Clan ? ClanStars.StarSize : ClanStars.LanceSize), $"{formation.Name} has {(f.Clan ? 5 : 4)} units");
                foreach (string key in formation.Chassis)
                {
                    Expect((f.Clan ? clanKeys : isKeys).Contains(key), $"{formation.Name}: chassis {key} exists");
                }
            }
            foreach (string key in f.Favoured)
            {
                Expect((f.Clan ? clanKeys : isKeys).Contains(key), $"{f.Name}: favoured chassis {key} exists");
            }
        }
        Expect(ForceGenerator.Key(ClanPack.MechPrefix + "madcat_Prime") == "madcat", "Clan chassis key");
        Expect(ForceGenerator.Key(ClanPack.MechPrefix + "hunchbackiic") == "hunchbackiic", "Clan IIC key");
        // Every Omni has at least three configurations (spec/20 step 5).
        var omniFiles = System.IO.Directory.GetFiles(System.IO.Path.Combine(dir, "src", "CoopClan", "mech"), "*.json")
            .Select(System.IO.Path.GetFileNameWithoutExtension).Where(n => n.Contains("_Prime")).Select(ForceGenerator.Key).ToList();
        foreach (string omni in omniFiles)
        {
            int configs = System.IO.Directory.GetFiles(System.IO.Path.Combine(dir, "src", "CoopClan", "mech"), "*.json")
                .Count(f => ForceGenerator.Key(System.IO.Path.GetFileNameWithoutExtension(f)) == omni);
            Expect(configs >= 3, $"{omni} has at least three configurations ({configs})");
        }
        foreach (LanceRole role in Enum.GetValues(typeof(LanceRole)))
        {
            Expect(role == LanceRole.Random || Factions.Bands.ContainsKey(role), $"{role} has tonnage bands");
        }
        // Random faction: Inner Sphere opposition never rolls a Clan; Clans not before 3050 unless chosen.
        var rng = new Random(11);
        bool sawClan = false;
        for (int i = 0; i < 300; i++)
        {
            Expect(!ForceGenerator.PickFaction(EnemyFaction.Random, Opposition.InnerSphere, Era.Any, true, rng).Clan, "IS opposition rolls no Clan");
            var sl = ForceGenerator.PickFaction(EnemyFaction.Random, Opposition.Mixed, Era.StarLeague, true, rng);
            Expect(!sl.Clan && sl.Id != EnemyFaction.ComStar, "Star League era rolls no Clan or ComStar");
            var sw = ForceGenerator.PickFaction(EnemyFaction.Random, Opposition.Clan, Era.SuccessionWars, true, rng);
            Expect(sw.Clan, "Clan opposition rolls a Clan in any era");
            sawClan |= ForceGenerator.PickFaction(EnemyFaction.Random, Opposition.Mixed, Era.ClanInvasion, true, rng).Clan;
            Expect(!ForceGenerator.PickFaction(EnemyFaction.Random, Opposition.Mixed, Era.Any, false, rng).Clan, "no Clans without the pack");
            Expect(ForceGenerator.PickRole(LanceRole.Random, rng) != LanceRole.Random, "random role resolves");
        }
        Expect(sawClan, "mixed opposition in the Clan Invasion rolls Clans sometimes");
        Expect(ForceGenerator.PickFaction(EnemyFaction.GhostBear, Opposition.InnerSphere, Era.StarLeague, true, rng).Id == EnemyFaction.GhostBear, "a fixed faction is kept");
    }

    private static void CheckDlcShare()
    {
        string unlock = "{\"backer\":true}";
        string mine = DlcShare.Encode(unlock, new[] { "heavymetal", "flashpoint" });
        Expect(DlcShare.Strip(mine) == unlock, "DLC marker strips back to the unlock json");
        Expect(DlcShare.Decode(mine).SetEquals(new[] { "heavymetal", "flashpoint" }), "DLC list decodes");
        Expect(DlcShare.Encode(mine, new[] { "urbanwarfare" }) == unlock + DlcShare.Marker + "urbanwarfare", "re-encoding replaces the list");
        Expect(DlcShare.Decode(DlcShare.Encode(null, new string[0])).Count == 0, "no packs decodes empty");
        Expect(DlcShare.Decode(unlock).Count == 0 && DlcShare.Decode(null).Count == 0, "no marker = no packs");
        var host = new[] { "heavymetal", "flashpoint", "urbanwarfare" };
        var both = DlcShare.Intersect(new[] { DlcShare.Encode("", host), DlcShare.Encode("", new[] { "flashpoint", "heavymetal" }) }, host);
        Expect(both.SetEquals(new[] { "heavymetal", "flashpoint" }), "shared = packs every player owns");
        Expect(DlcShare.Intersect(new[] { DlcShare.Encode("", host), "" }, host).Count == 0, "a player without the marker shares nothing");
        Expect(DlcShare.Intersect(new string[0], host).SetEquals(host), "alone: own packs");
        Expect(DlcShare.Describe(new string[0]) == "base game only", "empty set described");
        int bases = VariantTable.Variants.Count(v => VariantBuilder.BaseOf(VariantBuilder.VariantId(v)) == v.Base);
        Expect(bases == VariantTable.Variants.Count(), "every variant maps to its base");
        Expect(VariantBuilder.BaseOf("mechdef_atlas_AS7-D") == null, "stock ids have no base");
    }

    private static void CheckEraOffers()
    {
        foreach (Era era in Enum.GetValues(typeof(Era)))
        {
            string name = EraSync.Encode("My lobby", era);
            Expect(EraSync.Decode(name) == era && EraSync.Strip(name) == "My lobby", $"lobby name carries {era}");
            Expect(EraSync.Decode(EraSync.Encode(name, Era.Any)) == Era.Any, "re-encoding replaces the era");
        }
        Expect(EraSync.Decode("My lobby") == null && EraSync.Decode(null) == null, "a plain name carries no era");
        Expect(EraSync.Decode("x" + new string(EraSync.Mark, 9)) == null, "too many marks is no era");
        string clan = ClanPack.MechPrefix + "madcat_Prime";
        Expect(!EraSync.Offered(clan, Era.SuccessionWars) && EraSync.Offered(clan, Era.ClanInvasion) && EraSync.Offered(clan, Era.Any),
            "Clan 'Mechs offered only from 3050 (no exception for players)");
        Expect(!EraSync.EquipmentOffered("Weapon_Coop_C_ERML", Era.SuccessionWars) && EraSync.EquipmentOffered("Weapon_Coop_C_ERML", Era.ClanInvasion),
            "Clan weapons sold from 3050");
        Expect(!EraSync.EquipmentOffered("Gear_Coop_ClanDHS", Era.StarLeague), "Clan heat sinks not in the Star League");
        Expect(EraSync.EquipmentOffered("Weapon_LRM_LRM5_0-STOCK", Era.StarLeague), "base gear in every era");
        Expect(EraSync.EquipmentOffered("Weapon_Coop_StreakSRM2", Era.StarLeague) && !EraSync.EquipmentOffered("Weapon_Coop_StreakSRM4", Era.SuccessionWars),
            "IS Streak 2 is Star League, Streak 4 from 3058");
        Expect(EraSync.EquipmentOffered("Weapon_Coop_HeavyGauss", Era.ClanInvasion) && !EraSync.EquipmentOffered("Weapon_Coop_RAC5", Era.ClanInvasion),
            "Heavy Gauss by 3061, RAC from 3062");
        foreach (string id in EraSync.EquipmentYears.Keys)
        {
            Expect(EraSync.EquipmentOffered(id, Era.CivilWar), $"{id} is available by the Civil War");
        }
    }

    private static void CheckVehicleHud()
    {
        foreach (string method in new[] { "InitAbilityButtons", "RefreshDisplayedWeapons", "ShowWeaponsUpTo", "UpdateToolTipsSelf", "UpdateToolTipsFiring" })
        {
            CoopSkirmish.Patches.VehicleHud.Changed.TryGetValue(method, out int changed);
            Expect(changed > 0, $"vehicle HUD fix changes {method} ({changed} casts)");
            Console.WriteLine($"vehicle HUD fix {method}: {changed} casts");
        }
        Expect(CoopSkirmish.SupportVehicles.Catalog.Select(e => e.Id).Distinct().Count() == CoopSkirmish.SupportVehicles.Catalog.Length,
            "support vehicle ids are unique");
    }

    // The Clan pack's generated defs (spec/17): parse, cross-reference, and the stock hardpoint and weight rules.
    private static void CheckClanData()
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        while (dir != null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "src", "CoopClan")))
        {
            dir = System.IO.Path.GetDirectoryName(dir.TrimEnd('\\', '/'));
        }
        if (dir == null)
        {
            Expect(false, "src/CoopClan found above " + AppDomain.CurrentDomain.BaseDirectory);
            return;
        }
        string pack = System.IO.Path.Combine(dir, "src", "CoopClan");
        string core = System.IO.Path.Combine(dir, "src", "CoopSkirmish", "data");
        var categories = new Dictionary<string, string>();
        var tons = new Dictionary<string, double>();
        foreach (string sub in new[] { "weapon", "heatsinks", "ammunitionBox" })
        {
            foreach (string file in System.IO.Directory.GetFiles(System.IO.Path.Combine(core, sub), "*.json"))
            {
                var j = Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(file));
                string id = (string)j["Description"]["Id"];
                tons[id] = (double)j["Tonnage"];
                if (sub == "weapon")
                {
                    categories[id] = (string)j["Category"];
                }
            }
        }
        // Stock items the pack uses.
        foreach (var stock in new Dictionary<string, double>
                 {
                     ["Ammo_AmmunitionBox_Generic_LRM"] = 1, ["Ammo_AmmunitionBox_Generic_SRM"] = 1, ["Ammo_AmmunitionBox_Generic_AC2"] = 1,
                     ["Ammo_AmmunitionBox_Generic_AC5"] = 1, ["Ammo_AmmunitionBox_Generic_AC10"] = 1, ["Ammo_AmmunitionBox_Generic_AC20"] = 1,
                     ["Ammo_AmmunitionBox_Generic_GAUSS"] = 1, ["Ammo_AmmunitionBox_Generic_MG"] = 1,
                     ["Gear_JumpJet_Generic_Standard"] = 0.5, ["Gear_JumpJet_Generic_Heavy"] = 1, ["Gear_JumpJet_Generic_Assault"] = 2,
                 })
        {
            tons[stock.Key] = stock.Value;
        }

        var chassis = new Dictionary<string, Newtonsoft.Json.Linq.JObject>();
        foreach (string file in System.IO.Directory.GetFiles(System.IO.Path.Combine(pack, "chassis"), "*.json"))
        {
            string json = System.IO.File.ReadAllText(file);
            try
            {
                var def = new ChassisDef();
                def.FromJSON(json);
                Expect(def.Description.Id == System.IO.Path.GetFileNameWithoutExtension(file), "chassis id matches file " + file);
                chassis[def.Description.Id] = Newtonsoft.Json.Linq.JObject.Parse(json);
            }
            catch (Exception ex)
            {
                Expect(false, $"{System.IO.Path.GetFileName(file)} parses: {ex.GetBaseException().Message}");
            }
        }
        var mechs = new HashSet<string>();
        foreach (string file in System.IO.Directory.GetFiles(System.IO.Path.Combine(pack, "mech"), "*.json"))
        {
            string json = System.IO.File.ReadAllText(file);
            string name = System.IO.Path.GetFileNameWithoutExtension(file);
            try
            {
                var def = new MechDef();
                def.FromJSON(json);
                Expect(def.Description.Id == name, "mech id matches file " + name);
                mechs.Add(def.Description.Id);
            }
            catch (Exception ex)
            {
                Expect(false, $"{name} parses: {ex.GetBaseException().Message}");
                continue;
            }
            var mech = Newtonsoft.Json.Linq.JObject.Parse(json);
            if (!chassis.TryGetValue((string)mech["ChassisID"], out var c))
            {
                Expect(false, name + " has its chassis");
                continue;
            }
            double weight = (double)c["InitialTonnage"];
            foreach (var loc in mech["Locations"])
            {
                weight += ((int)loc["AssignedArmor"] + Math.Max(0, (int)loc["AssignedRearArmor"])) / 80.0;
            }
            var used = new Dictionary<string, Dictionary<string, int>>();
            foreach (var item in mech["inventory"])
            {
                string id = (string)item["ComponentDefID"];
                if (!tons.TryGetValue(id, out double t))
                {
                    Expect(false, $"{name}: component {id} exists");
                    continue;
                }
                weight += t;
                if (categories.TryGetValue(id, out string category))
                {
                    string loc = (string)item["MountedLocation"];
                    if (!used.ContainsKey(loc))
                    {
                        used[loc] = new Dictionary<string, int>();
                    }
                    used[loc].TryGetValue(category, out int n);
                    used[loc][category] = n + 1;
                }
            }
            Expect(weight <= (double)c["Tonnage"] + 1e-6, $"{name} weighs {weight:0.##} of {c["Tonnage"]} t");
            foreach (var loc in c["Locations"])
            {
                string location = (string)loc["Location"];
                if (!used.TryGetValue(location, out var counts))
                {
                    continue;
                }
                foreach (var pair in counts)
                {
                    int hardpoints = loc["Hardpoints"].Count(h => (string)h["WeaponMount"] == pair.Key);
                    Expect(pair.Value <= hardpoints, $"{name} {location}: {pair.Value} {pair.Key} weapons, {hardpoints} hardpoints");
                }
            }
        }
        int lances = 0;
        foreach (string file in System.IO.Directory.GetFiles(System.IO.Path.Combine(pack, "lance"), "*.json"))
        {
            var def = new LanceDef();
            def.FromJSON(System.IO.File.ReadAllText(file));
            Expect(MechValidationRules.LanceIsValidForSkirmish(def, true, false), def.Description.Id + " is a valid skirmish lance");
            Expect(def.LanceUnits.All(u => mechs.Contains(u.unitId)), def.Description.Id + " units exist");
            lances++;
        }
        Console.WriteLine($"Clan pack: {chassis.Count} chassis, {mechs.Count} mechs, {lances} lances checked");
        Expect(mechs.Count >= 20 && lances >= 6, "Clan pack has its mechs and lances");
    }

    // The host joins its own local-only server before the network instance is in the Server
    // state, so only the Direct strategy is viable; the patched Connect must still pick it.
    private static void CheckHostConnect()
    {
        var controller = (BattleTech.Network.Client.ConnectionController)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(BattleTech.Network.Client.ConnectionController));
        var direct = (BattleTech.Network.Client.IConnectionStrategy)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(BattleTech.Network.Client.DirectConnectionStrategy));
        Harmony.Traverse.Create(controller).Field("_activeConnectionStrategies")
            .SetValue(new List<BattleTech.Network.Client.IConnectionStrategy>());
        // As shipped: Direct starts switched off; the mod must switch it back on.
        Harmony.Traverse.Create(controller).Field("_inactiveConnectionStrategies")
            .SetValue(new List<BattleTech.Network.Client.IConnectionStrategy> { direct });
        var info = new BattleTech.Common.Models.NetworkGameInfo { LocalAddresses = new[] { "192.168.1.15" }, Port = 16052, Name = "test" };
        string outcome;
        try
        {
            controller.Connect(info, null);
            outcome = "ok";
        }
        catch (Exception ex)
        {
            outcome = ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace;
        }
        if (outcome.StartsWith("IndexOutOfRange"))
        {
            Console.WriteLine("host connect probe: " + outcome);
        }
        Expect(!outcome.StartsWith("IndexOutOfRange"), "host's own connection finds a viable strategy");
    }

    // The campaign star map and contract board (spec/21), against the shipped star system defs.
    private static void CheckStarMap()
    {
        string folder = @"\\wsl.localhost\archlinux\home\rogerw\projects\Battletech\reference\data\starsystem";
        if (!System.IO.Directory.Exists(folder))
        {
            Console.WriteLine("star map: reference data not found, skipped");
            return;
        }
        var map = StarMap.FromJson(System.IO.Directory.GetFiles(folder, "*.json").Select(System.IO.File.ReadAllText));
        Expect(map.Systems.Count == 219, $"story copies skipped ({map.Systems.Count} systems)");
        Expect(map.Get("starsystemdef_Coromodir_Contested") == null && map.Get("starsystemdef_Coromodir") != null, "Coromodir once");
        Expect(map.Get("starsystemdef_Detroit_Career") == null && map.Get("starsystemdef_Detroit") != null, "career copy under the core id");
        var addasar = map.Get("starsystemdef_Addasar");
        Expect(addasar != null && addasar.JumpDistance == 7 && addasar.Difficulty == 6 && addasar.Biomes.Length == 4, "Addasar parsed");
        Expect(map.Systems.All(s => map.Neighbours(s.Id).Count > 0), "no isolated systems");
        var self = map.Route("starsystemdef_Addasar", "starsystemdef_Addasar");
        Expect(self != null && self.Jumps == 0 && self.Days == 0 && self.Cost == 0, "staying put is free");
        var first = map.Systems[0];
        var near = map.Neighbours(first.Id)[0];
        var hop = map.Route(first.Id, near.Id);
        Expect(hop.Jumps == 1 && hop.Days == first.JumpDistance + StarMap.DaysPerJump + near.JumpDistance && hop.Cost == StarMap.JumpShipCost, "one jump");
        bool allReach = true;
        foreach (var s in map.Systems)
        {
            var r = map.Route(first.Id, s.Id);
            if (r == null || r.Systems[0] != first || r.Systems[r.Systems.Count - 1] != s)
            {
                allReach = false;
                break;
            }
            for (int i = 1; i < r.Systems.Count; i++)
            {
                var a = r.Systems[i - 1];
                var b = r.Systems[i];
                allReach &= (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) <= StarMap.MaxJumpLightYears * StarMap.MaxJumpLightYears;
            }
        }
        Expect(allReach, "every system reachable by legal jumps");
        var far = map.Systems.Select(s => map.Route(first.Id, s.Id)).OrderByDescending(r => r.Jumps).First();
        Console.WriteLine($"star map: {map.Systems.Count} systems, longest trip from {first.Name}: {far.Jumps} jumps, {far.Days} days");

        var maps = new Dictionary<MissionType, List<MapChoice>>();
        var overrides = new Dictionary<MissionType, List<string>>();
        foreach (var type in ContractBoard.Types)
        {
            maps[type] = new List<MapChoice>
            {
                new MapChoice { MapId = "mapA", Biome = "jungleTropical" },
                new MapChoice { MapId = "mapB", Biome = "polarFrozen" }
            };
            overrides[type] = new List<string> { type + "_1", type + "_2" };
        }
        var board = ContractBoard.Generate(addasar, 3, 0, maps, overrides, null, null);
        var again = ContractBoard.Generate(addasar, 3, 0, maps, overrides, null, null);
        Expect(board.Count == ContractBoard.Size, "board has 6 contracts");
        Expect(board.Select(c => c.Id + c.MapId + c.Employer + c.Target + c.Value).SequenceEqual(again.Select(c => c.Id + c.MapId + c.Employer + c.Target + c.Value)), "board is deterministic");
        Expect(board.All(c => c.MapId == "mapB"), "maps follow the system's biomes");
        Expect(board.All(c => c.Employer != c.Target && addasar.Employers.Contains(c.Employer)), "employer from the system, target differs");
        Expect(board.All(c => c.Difficulty >= 5 && c.Difficulty <= 7 && c.Value > 0 && c.Value % 1000 == 0), "difficulty near the system's, value rounded");
        var hated = ContractBoard.Generate(addasar, 3, 0, maps, overrides, null, f => f == "Liao" ? Standing.Hated : Standing.Indifferent);
        Expect(hated.All(c => c.Employer != "Liao"), "hated employers offer nothing");
        Expect(ContractBoard.Period(13) == 0 && ContractBoard.Period(14) == 1, "14-day periods");

        var terms = new ContractTerms { Difficulty = 4 };
        Expect(terms.CBillPercent == 75 && terms.SalvagePercent == 25 && terms.ReputationPercent == 0, "default terms are the single-mission split");
        terms.SetCBills(90);
        Expect(terms.CBillPercent == 90 && terms.SalvagePercent == 10 && terms.ReputationPercent == 0, "c-bills squeeze salvage");
        terms.SetSalvage(0);
        terms.SetCBills(50);
        Expect(terms.ReputationPercent == 50, "the rest is reputation");
        Expect(CompanyEconomy.MissionPay(1000000, true, true, 0.5) == 600000, "negotiated pay: 50% + floor");
        Expect(CompanyEconomy.SalvageCount(8, MissionResult.Victory, 0, 0.5) == 7, "negotiated salvage: 8 x 0.5 + 3");
        Reputation.Change(terms, true, true, out int emp, out int tgt);
        Expect(emp == 8 && tgt == -2, $"win reputation ({emp}, {tgt})");
        Reputation.Change(terms, false, false, out emp, out tgt);
        Expect(emp == -4 && tgt == 0, "bad-faith loss");
        Expect(Reputation.Of(-50) == Standing.Hated && Reputation.Of(24) == Standing.Indifferent && Reputation.Of(80) == Standing.Honored, "standing levels");
    }

    private static void Expect(bool condition, string what)
    {
        if (!condition)
        {
            failures++;
            Console.WriteLine("FAILED: " + what);
        }
    }
}
