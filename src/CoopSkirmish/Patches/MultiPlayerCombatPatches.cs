using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using BattleTech;
using Harmony;
using UnityEngine;

namespace CoopSkirmish.Patches
{
    // Build the support teams through CoopTeams so they can be human teams. The two
    // locals that hold them are typed AITeam, so they are retyped as Team as well.
    [HarmonyPatch(typeof(EncounterLayerData), nameof(EncounterLayerData.BuildItemRegistry))]
    internal static class EncounterLayerData_BuildItemRegistry_Patch
    {
        private const int SupportTeamCount = 2;

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var aiTeamCtor = AccessTools.Constructor(typeof(AITeam),
                new[] { typeof(string), typeof(Color), typeof(string), typeof(bool), typeof(CombatGameState) });
            var setSupportTeam = AccessTools.Method(typeof(Team), nameof(Team.SetSupportTeam));
            var createSupportTeam = AccessTools.Method(typeof(CoopTeams), nameof(CoopTeams.CreateSupportTeam));
            var linkSupportTeam = AccessTools.Method(typeof(CoopTeams), nameof(CoopTeams.LinkSupportTeam));

            var retyped = new Dictionary<int, LocalBuilder>();
            int constructorsReplaced = 0;
            int linksReplaced = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.operand is LocalBuilder local && local.LocalType == typeof(AITeam))
                {
                    if (!retyped.TryGetValue(local.LocalIndex, out var replacement))
                    {
                        replacement = generator.DeclareLocal(typeof(Team));
                        retyped[local.LocalIndex] = replacement;
                    }
                    instruction.operand = replacement;
                }
                else if (instruction.opcode == OpCodes.Newobj && Equals(instruction.operand, aiTeamCtor) && constructorsReplaced < SupportTeamCount)
                {
                    // The first two are the support teams; later ones are the contract's AI teams.
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = createSupportTeam;
                    constructorsReplaced++;
                }
                else if (instruction.opcode == OpCodes.Callvirt && Equals(instruction.operand, setSupportTeam))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = linkSupportTeam;
                    linksReplaced++;
                }
                yield return instruction;
            }
            if (constructorsReplaced != SupportTeamCount || linksReplaced != SupportTeamCount || retyped.Count != SupportTeamCount)
            {
                Log.Error($"BuildItemRegistry: expected 2 support teams, rewrote {constructorsReplaced} constructors, " +
                          $"{linksReplaced} links and {retyped.Count} locals; players 3-4 may not work");
            }
        }
    }

    // Invocation IDs are prefixed per machine; vanilla knows only players 1 and 2
    // and gives everyone else "INVALID", so their orders collide (spec/08 section 4).
    [HarmonyPatch(typeof(InvocationHandler), nameof(InvocationHandler.GetMachineID))]
    internal static class InvocationHandler_GetMachineID_Patch
    {
        public static void Postfix(InvocationHandler __instance, ref string __result)
        {
            var combat = Traverse.Create(__instance).Field("combatGameState").GetValue<CombatGameState>();
            string guid = combat?.LocalPlayerTeamGuid;
            if (guid == TeamGuids.Player1Support)
            {
                __result = "P3TDG";
            }
            else if (guid == TeamGuids.Player2Support)
            {
                __result = "P4TDG";
            }
        }
    }

    // Objectives belong to Player 1 or Player 2. Players 3 and 4 share their side's
    // objective, so they see it and win when it completes.
    [HarmonyPatch(typeof(CombatGameState), nameof(CombatGameState.IsLocalPlayerTeam))]
    internal static class CombatGameState_IsLocalPlayerTeam_Patch
    {
        public static void Postfix(CombatGameState __instance, TeamController teamController, ref bool __result)
        {
            if (__result || !CoopMatch.IsCoop(__instance))
            {
                return;
            }
            string guid = __instance.LocalPlayerTeamGuid;
            // Campaign objectives are all Player 1's, so every human shares them (spec/11 section 3.2).
            if (teamController == TeamController.Player1 && CampaignMatch.IsCampaign(__instance)
                && HumanSlots.CoopHumanTeams.Contains(guid))
            {
                __result = true;
                return;
            }
            __result = (teamController == TeamController.Player1 && guid == TeamGuids.Player1Support)
                || (teamController == TeamController.Player2 && guid == TeamGuids.Player2Support);
        }
    }

    // The encounter has no team definitions for the support teams, so the objective
    // success handler throws for players 3 and 4.
    [HarmonyPatch(typeof(EncounterLayerData), nameof(EncounterLayerData.GetTeamDefinitionByGuid))]
    internal static class EncounterLayerData_GetTeamDefinitionByGuid_Patch
    {
        private static readonly Lazy<TeamDefinition> Player3 = new Lazy<TeamDefinition>(() =>
            new TeamDefinition(TeamGuids.Player1Support, "Player 3") { teamController = TeamController.Player1 });

        private static readonly Lazy<TeamDefinition> Player4 = new Lazy<TeamDefinition>(() =>
            new TeamDefinition(TeamGuids.Player2Support, "Player 4") { teamController = TeamController.Player2 });

        public static void Postfix(string teamDefinitionGuid, ref TeamDefinition __result)
        {
            if (__result != null)
            {
                return;
            }
            if (teamDefinitionGuid == TeamGuids.Player1Support)
            {
                __result = Player3.Value;
            }
            else if (teamDefinitionGuid == TeamGuids.Player2Support)
            {
                __result = Player4.Value;
            }
        }
    }
}
