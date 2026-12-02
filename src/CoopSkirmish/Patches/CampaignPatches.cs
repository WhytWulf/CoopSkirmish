using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BattleTech;
using BattleTech.Data;
using BattleTech.Framework;
using BattleTech.Network.Client;
using BattleTech.Network.Models.Messages;
using BattleTech.UI;
using HBS.Collections;
using Harmony;

namespace CoopSkirmish.Patches
{
    // Host server: put the campaign start record on the StartGame messages, which
    // CheckForGameStart builds right after accepting the contract (spec/10 section 7, S2).
    [HarmonyPatch(typeof(GameContractNetworkMessage), MethodType.Constructor, new Type[0])]
    internal static class GameContractNetworkMessage_Ctor_Patch
    {
        /// <summary>Set by the Accept prefix; cleared when CheckForGameStart returns.</summary>
        public static string Pending { get; set; }

        public static void Postfix(GameContractNetworkMessage __instance)
        {
            if (Pending != null)
            {
                if (MatchConditions.HostSuffix == null && Contract_Accept_Patch.Accepted != null)
                {
                    MatchConditions.HostSuffix = MatchConditions.Resolve(Contract_Accept_Patch.Accepted).Encode();
                }
                __instance.ContractOverrideId = Pending + MatchConditions.HostSuffix;
            }
        }
    }

    // Every client: before combat starts, load the campaign contract named by the host
    // and install it on the received contract (spec/10 section 7, C1).
    [HarmonyPatch(typeof(GameContractMessageHandler), "LaunchContract")]
    internal static class GameContractMessageHandler_LaunchContract_Patch
    {
        private static bool resuming;

        public static bool Prefix(GameContractMessageHandler __instance, Contract contract, string contractResourceId, string localTeamGuid)
        {
            if (resuming)
            {
                return true;
            }
            CampaignMatch.Current = null;
            // Parse a copy without the match conditions: whichever LaunchContract prefix runs
            // first, the weather suffix must not hide the record (it did in 0.28.0).
            string record = MatchConditions.Strip(contractResourceId, out _);
            if (SkirmishStart.TryParse(record, out int skirmishDifficulty))
            {
                CompanyResults.MatchDifficulty = skirmishDifficulty;
                return true;
            }
            if (!CampaignStart.TryParse(record, out var start))
            {
                if (!string.IsNullOrEmpty(record) && record.StartsWith("coop", StringComparison.Ordinal))
                {
                    Log.Error($"Unreadable co-op start record \"{contractResourceId}\"");
                }
                return true;
            }
            CampaignMatch.Current = start;
            CompanyResults.MatchDifficulty = start.Difficulty;
            Log.Info($"Co-op mission {start.OverrideId}, seed {start.Seed}, difficulty {start.Difficulty}");

            var original = AccessTools.Method(typeof(GameContractMessageHandler), "LaunchContract");
            var dataManager = UnityGameInstance.BattleTechGame.DataManager;
            var request = dataManager.CreateLoadRequest();
            request.AddLoadRequest<ContractOverride>(BattleTechResourceType.ContractOverride, start.OverrideId, (id, contractOverride) =>
            {
                try
                {
                    Install(contract, contractOverride, start);
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
                resuming = true;
                try
                {
                    original.Invoke(__instance, new object[] { contract, contractResourceId, localTeamGuid });
                }
                finally
                {
                    resuming = false;
                }
            });
            request.ProcessRequests();
            return false;
        }

        private static void Install(Contract contract, ContractOverride contractOverride, CampaignStart start)
        {
            if (contractOverride == null)
            {
                Log.Error($"Contract {start.OverrideId} did not load; the mission cannot start");
                return;
            }
            var game = UnityGameInstance.BattleTechGame;
            contract.GameContext.MemberwiseCopyFrom(game.GlobalGameContext);
            contract.GameContext.SetObject(GameContextObjectTagEnum.Company, new CoopCompany());
            contract.SetFinalDifficulty(start.Difficulty);
            contract.SetContractOverride(contractOverride);
            contract.SetFinalDifficulty(start.Difficulty);
            Log.Info($"Installed {start.OverrideId}: {contract.Override.contractName}");
        }
    }

    [HarmonyPatch(typeof(CombatGameState), nameof(CombatGameState.OnCombatGameDestroyed))]
    internal static class CombatGameState_OnCombatGameDestroyed_Patch
    {
        public static void Postfix() => CampaignMatch.Current = null;
    }

    // Seeded picks: each selection method names its pick, and its Shuffle call
    // goes through SeededSelection (spec/11 section 2.3, C2-C3).
    internal static class ShuffleRedirect
    {
        private static readonly MethodInfo Seeded = AccessTools.Method(typeof(SeededSelection), nameof(SeededSelection.Shuffle));

        public static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, string where)
        {
            int replaced = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Call && instruction.operand is MethodInfo method && method.IsGenericMethod
                    && method.DeclaringType == typeof(Utilities) && method.Name == nameof(Utilities.Shuffle)
                    && method.GetParameters().Length == 1)
                {
                    instruction.operand = Seeded.MakeGenericMethod(method.GetGenericArguments());
                    replaced++;
                }
                yield return instruction;
            }
            if (replaced == 0)
            {
                Log.Error($"{where}: no Shuffle call found; co-op enemy picks may differ between players");
            }
        }
    }

    [HarmonyPatch(typeof(LanceOverride), nameof(LanceOverride.SelectTaggedLanceDef))]
    internal static class LanceOverride_SelectTaggedLanceDef_Patch
    {
        public static void Prefix(string name, string guid, int requestedDifficulty) =>
            SeededSelection.Context = $"lance|{guid}|{name}|{requestedDifficulty}";

        public static void Postfix() => SeededSelection.Context = null;

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            ShuffleRedirect.Transpile(instructions, "SelectTaggedLanceDef");
    }

    [HarmonyPatch(typeof(LanceOverride), "ApplyDynamicLanceDifficulty")]
    internal static class LanceOverride_ApplyDynamicLanceDifficulty_Patch
    {
        public static void Prefix(LanceOverride __instance, int adjustedDifficulty) =>
            SeededSelection.Context = $"dynamic|{__instance.lanceSpawner?.EncounterObjectGuid}|{__instance.name}|{adjustedDifficulty}";

        public static void Postfix() => SeededSelection.Context = null;

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            ShuffleRedirect.Transpile(instructions, "ApplyDynamicLanceDifficulty");
    }

    [HarmonyPatch(typeof(UnitSpawnPointOverride), nameof(UnitSpawnPointOverride.SelectTaggedUnitDef))]
    internal static class UnitSpawnPointOverride_SelectTaggedUnitDef_Patch
    {
        public static void Prefix(TagSet unitTagSet, string lanceName, string lanceDefId, int unitIndex) =>
            SeededSelection.Context = $"unit|{lanceName}|{lanceDefId}|{unitIndex}|{unitTagSet}";

        public static void Postfix() => SeededSelection.Context = null;

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            ShuffleRedirect.Transpile(instructions, "SelectTaggedUnitDef");
    }

    [HarmonyPatch(typeof(UnitSpawnPointOverride), nameof(UnitSpawnPointOverride.SelectTaggedPilotDef))]
    internal static class UnitSpawnPointOverride_SelectTaggedPilotDef_Patch
    {
        public static void Prefix(TagSet pilotTagSet, string lanceName, int unitIndex) =>
            SeededSelection.Context = $"pilot|{lanceName}|{unitIndex}|{pilotTagSet}";

        public static void Postfix() => SeededSelection.Context = null;

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            ShuffleRedirect.Transpile(instructions, "SelectTaggedPilotDef");
    }

    // Owned DLC differs between players, so co-op campaign picks use base-game content only.
    [HarmonyPatch(typeof(TagSetQueryExtensions), nameof(TagSetQueryExtensions.GetMatchingLanceDefs))]
    internal static class TagSetQueryExtensions_GetMatchingLanceDefs_Patch
    {
        public static void Postfix(List<LanceDef_MDD> __result)
        {
            SeededSelection.RemoveDlc(__result);
            SeededSelection.RemoveModContent(__result);
        }
    }

    [HarmonyPatch(typeof(TagSetQueryExtensions), nameof(TagSetQueryExtensions.GetMatchingUnitDefs))]
    internal static class TagSetQueryExtensions_GetMatchingUnitDefs_Patch
    {
        public static void Postfix(List<UnitDef_MDD> __result)
        {
            SeededSelection.RemoveDlc(__result);
            SeededSelection.RemoveModContent(__result);
        }
    }

    [HarmonyPatch(typeof(TagSetQueryExtensions), nameof(TagSetQueryExtensions.GetMatchingPilotDefs))]
    internal static class TagSetQueryExtensions_GetMatchingPilotDefs_Patch
    {
        public static void Postfix(List<PilotDef_MDD> __result) => SeededSelection.RemoveDlc(__result);
    }

    // Retreat only takes the local player out, so it is hidden in network games (spec/11 section 3.4).
    [HarmonyPatch(typeof(CombatHUDRetreatEscMenu), nameof(CombatHUDRetreatEscMenu.Init), new[] { typeof(CombatGameState), typeof(CombatHUD) })]
    internal static class CombatHUDRetreatEscMenu_Init_Patch
    {
        public static void Postfix(CombatHUDRetreatEscMenu __instance)
        {
            if (Net.IsNetworkGame && __instance.RetreatButton != null)
            {
                __instance.RetreatButton.gameObject.SetActive(false);
            }
        }
    }

    [HarmonyPatch(typeof(CombatHUDRetreatEscMenu), "OnActionButtonResult")]
    internal static class CombatHUDRetreatEscMenu_OnActionButtonResult_Patch
    {
        public static void Postfix(CombatHUDRetreatEscMenu __instance) => CombatHUDRetreatEscMenu_Init_Patch.Postfix(__instance);
    }

    // Blocking dialogue waits for each player's click, so scripted events would fire
    // at different times on each machine. Show it in the side panel instead (spec/11 section 3.5).
    [HarmonyPatch(typeof(CombatHUD), "OnTriggerDialog")]
    internal static class CombatHUD_OnTriggerDialog_Patch
    {
        public static void Prefix(MessageCenterMessage message)
        {
            if (Net.IsNetworkGame && message is TriggerDialog dialog && !dialog.Async)
            {
                Traverse.Create(dialog).Property("Async").SetValue(true);
            }
        }
    }

    // Objectives that count Player 1's lance or team tag also count the other humans
    // (spec/11 section 3.3, C5).
    [HarmonyPatch(typeof(ObjectiveGameLogic), nameof(ObjectiveGameLogic.GetTaggedCombatants),
        new[] { typeof(CombatGameState), typeof(TagSet), typeof(string) })]
    internal static class ObjectiveGameLogic_GetTaggedCombatants_Lance_Patch
    {
        public static void Postfix(CombatGameState combatGameState, TagSet requiredTags, string lanceGuid, List<ICombatant> __result)
        {
            if (!CampaignMatch.IsCampaign(combatGameState) || lanceGuid == null)
            {
                return;
            }
            var humanLances = CampaignSpawns.HumanLanceGuids(combatGameState);
            if (humanLances.Count < 2 || lanceGuid != humanLances[0])
            {
                return;
            }
            foreach (var combatant in ObjectiveGameLogic.GetTaggedCombatants(combatGameState, requiredTags))
            {
                if (combatant is AbstractActor actor && actor.LanceId != lanceGuid && humanLances.Contains(actor.LanceId)
                    && !__result.Contains(combatant))
                {
                    __result.Add(combatant);
                }
            }
        }
    }

    [HarmonyPatch(typeof(ObjectiveGameLogic), nameof(ObjectiveGameLogic.GetTaggedCombatants),
        new[] { typeof(CombatGameState), typeof(TagSet) })]
    internal static class ObjectiveGameLogic_GetTaggedCombatants_Tags_Patch
    {
        private const string Player1Tag = "player 1";
        private static bool busy;

        public static void Postfix(CombatGameState combatGameState, TagSet requiredTags, List<ICombatant> __result)
        {
            if (busy || requiredTags == null || !CampaignMatch.IsCampaign(combatGameState))
            {
                return;
            }
            string player1 = requiredTags.FirstOrDefault(t => string.Equals(t, Player1Tag, StringComparison.OrdinalIgnoreCase));
            if (player1 == null)
            {
                return;
            }
            busy = true;
            try
            {
                for (int slot = 2; slot <= CoopSlots.MaxCoopPlayers; slot++)
                {
                    var tags = new TagSet(requiredTags);
                    tags.Remove(player1);
                    tags.Add(player1.Substring(0, player1.Length - 1) + slot);
                    foreach (var combatant in ObjectiveGameLogic.GetTaggedCombatants(combatGameState, tags))
                    {
                        if (!__result.Contains(combatant))
                        {
                            __result.Add(combatant);
                        }
                    }
                }
            }
            finally
            {
                busy = false;
            }
        }
    }
}
