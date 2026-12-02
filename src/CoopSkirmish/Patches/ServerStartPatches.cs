using System.Linq;
using System.Collections.Generic;
using System.Reflection.Emit;
using BattleTech;
using BattleTech.Network.Server;
using Harmony;

namespace CoopSkirmish.Patches
{
    // The host's in-process server builds the match contract in CheckForGameStart
    // (spec/06 section 1). In co-op the host may start alone, and the AI lances are
    // added to the contract before it is accepted and sent to every client.
    [HarmonyPatch(typeof(BattleTechServerInstance), "CheckForGameStart")]
    internal static class BattleTechServerInstance_CheckForGameStart_Patch
    {
        /// <summary>Set while CheckForGameStart runs, so only its Accept call is touched.</summary>
        public static bool Armed { get; set; }

        public static int MinimumOtherSessions() => CoopSettings.Enabled ? 0 : 1;

        /// <summary>The lobby's lance budget, read from the server's copy of the settings.</summary>
        public static int LobbyBudgetCBills { get; private set; }

        /// <summary>The server whose CheckForGameStart is running.</summary>
        public static BattleTechServerInstance Server { get; private set; }

        public static bool Prefix(BattleTechServerInstance __instance)
        {
            // Versus is two-player only; wait until co-op is back on or players leave.
            if (!CoopSettings.Enabled && ServerSessions.PlayerCount > CoopSlots.MaxVersusPlayers)
            {
                return false;
            }
            Server = __instance;
            Armed = CoopSettings.Enabled;
            if (Armed)
            {
                var settings = __instance.SessionState?.LobbySettings;
                LobbyBudgetCBills = settings?.MaxLanceSize?.MaxCBills ?? 0;
            }
            return true;
        }

        public static void Postfix()
        {
            Armed = false;
            GameContractNetworkMessage_Ctor_Patch.Pending = null;
            MatchConditions.HostSuffix = null;
            Contract_Accept_Patch.Accepted = null;
        }

        // Vanilla starts only when there is more than one session. Replace that
        // constant (the first ldc.i4.1 after the first ldlen) with a call.
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            bool sawLength = false;
            bool replaced = false;
            foreach (var instruction in instructions)
            {
                if (!replaced && instruction.opcode == OpCodes.Ldlen)
                {
                    sawLength = true;
                }
                else if (!replaced && sawLength && instruction.opcode == OpCodes.Ldc_I4_1)
                {
                    replaced = true;
                    yield return new CodeInstruction(OpCodes.Call,
                        AccessTools.Method(typeof(BattleTechServerInstance_CheckForGameStart_Patch), nameof(MinimumOtherSessions)))
                    {
                        labels = instruction.labels
                    };
                    continue;
                }
                yield return instruction;
            }
            if (!replaced)
            {
                Log.Error("CheckForGameStart session gate not found; solo co-op start is unavailable");
            }
        }
    }

    [HarmonyPatch(typeof(Contract), nameof(Contract.Accept))]
    internal static class Contract_Accept_Patch
    {
        /// <summary>The co-op contract being started, for the match conditions (spec/19).</summary>
        public static Contract Accepted { get; set; }

        public static void Prefix(Contract __instance)
        {
            if (!BattleTechServerInstance_CheckForGameStart_Patch.Armed)
            {
                return;
            }
            Accepted = __instance;
            MatchConditions.HostSuffix = null;
            BattleTechServerInstance_CheckForGameStart_Patch.Armed = false;
            try
            {
                AssignPlayerLancesBySlot(__instance);
                var chosen = Campaign.Chosen;
                if (Campaign.On && chosen == null)
                {
                    Log.Info("Campaign mode without a chosen contract: playing the lobby's mission setting");
                }
                if (CoopSettings.Mission != MissionType.Skirmish || chosen != null)
                {
                    // Campaign missions bring their own enemy lances.
                    var start = CampaignContractBuilder.Apply(__instance, CoopSettings.Mission, CoopSettings.Difficulty, chosen);
                    if (start != null)
                    {
                        GameContractNetworkMessage_Ctor_Patch.Pending = start.Encode();
                        return;
                    }
                }
                GameContractNetworkMessage_Ctor_Patch.Pending =
                    SkirmishStart.Encode(CampaignMissions.ContractDifficulty(CoopSettings.Difficulty));
                var game = UnityGameInstance.BattleTechGame;
                int budget = CoopSettings.BudgetCBills;
                if (budget <= 0)
                {
                    budget = BattleTechServerInstance_CheckForGameStart_Patch.LobbyBudgetCBills;
                }
                if (budget <= 0)
                {
                    budget = 20000000;
                }
                var units = AiLanceBuilder.Build(game.DataManager, CoopSettings.AiLanceCount, budget, CoopSettings.Difficulty);
                __instance.Lances.AddUnits(units);
                Log.Info($"Added {units.Count} AI units to the co-op contract (budget {budget}, {CoopSettings.Difficulty})");
            }
            catch (System.Exception ex)
            {
                Log.Error(ex);
            }
        }

        // Vanilla files every lance other than slot 1's under Player 2. Rebuild the
        // human lances so slots 3 and 4 get their own teams (spec/07 section 3.3).
        private static void AssignPlayerLancesBySlot(Contract contract)
        {
            var sessions = ServerSessions.PlayerSessions(BattleTechServerInstance_CheckForGameStart_Patch.Server);
            if (sessions == null)
            {
                Log.Error("Could not read the lobby sessions; keeping vanilla lance teams");
                return;
            }
            contract.Lances.Clear("");
            foreach (var session in sessions)
            {
                string team = CoopSlots.TeamForSlot(session.PlayerInfo.PlayerSlot);
                var allowed = ClanStars.Allowed(session.PlayerLance.ToList(), out int dropped);
                if (dropped > 0)
                {
                    Log.Error($"Slot {session.PlayerInfo.PlayerSlot} ({session.PlayerInfo.Handle}) sent {session.PlayerLance.Count} units; " +
                              $"only a Clan Star of all Clan 'Mechs may field {ClanStars.StarSize}, so {dropped} stay(s) home");
                }
                foreach (var unit in allowed)
                {
                    contract.Lances.AddUnit(new SpawnableUnit(team, unit));
                }
                Log.Info($"Slot {session.PlayerInfo.PlayerSlot} ({session.PlayerInfo.Handle}): {session.PlayerLance.Count} units on team {team}");
            }
        }
    }
}
