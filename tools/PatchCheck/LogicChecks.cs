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

        CheckTurnOrder();
        CheckCampaignStart();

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
        var start = new CampaignStart("SimpleBattle_AFavorToRegret", -12345, 6);
        Expect(CampaignStart.TryParse(start.Encode(), out var parsed) && parsed.OverrideId == start.OverrideId
               && parsed.Seed == -12345 && parsed.Difficulty == 6, "campaign start round-trips: " + start.Encode());
        Expect(!CampaignStart.TryParse("SimpleSkirmish_Default", out _), "vanilla override id is not a campaign start");
        Expect(!CampaignStart.TryParse("coop|x|notanumber|1", out _), "malformed campaign start rejected");
        // FNV-1a of "a" is 0xE40C292C; the seed is mixed into the offset basis.
        Expect(SeededSelection.Hash(0, "a") == unchecked((int)0xE40C292C), "stable hash");
        Expect(SeededSelection.Hash(1, "a") != SeededSelection.Hash(2, "a"), "seed changes hash");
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
