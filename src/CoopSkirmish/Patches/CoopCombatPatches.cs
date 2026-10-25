using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Designed;
using Harmony;

namespace CoopSkirmish.Patches
{
    // Allies must be friendly before the teams are created, because a team joins
    // the shared vision of the first friendly team that already exists (spec/05 section 4).
    [HarmonyPatch(typeof(HostilityMatrix), MethodType.Constructor,
        new[] { typeof(CombatGameState), typeof(EncounterPlayStyle) })]
    internal static class HostilityMatrix_Ctor_Patch
    {
        public static void Postfix(HostilityMatrix __instance, CombatGameState combatGameState)
        {
            if (!CoopMatch.IsCoop(combatGameState))
            {
                return;
            }
            // Assign a new array: the existing one is the shared single-player table.
            __instance._matrix = CoopHostility.Build();
            Log.Info("Installed co-op hostility table");
        }
    }

    internal static class AiUnits
    {
        public static List<ICombatant> All(CombatGameState combat)
        {
            var units = new List<ICombatant>();
            foreach (string guid in TeamGuids.AiLanceTeams)
            {
                if (combat.TurnDirector.GetTurnActorByUniqueId(guid) is Team team)
                {
                    units.AddRange(team.units.Cast<ICombatant>());
                }
            }
            return units;
        }
    }

    // Both shipped "Destroy Enemy Lance" objectives come to mean "destroy every AI
    // unit", so each client reaches Victory on the same replicated kill.
    [HarmonyPatch(typeof(DestroyLanceObjective), nameof(DestroyLanceObjective.GetTargetUnits))]
    internal static class DestroyLanceObjective_GetTargetUnits_Patch
    {
        public static void Postfix(DestroyLanceObjective __instance, ref List<ICombatant> __result)
        {
            // Campaign missions keep their own lance objectives.
            if (CoopMatch.IsCoop(__instance.Combat) && !CampaignMatch.IsCampaign(__instance.Combat))
            {
                __result = AiUnits.All(__instance.Combat);
            }
        }
    }

    // Vanilla counts an empty target list as destroyed; never win before the AI exists.
    [HarmonyPatch(typeof(DestroyLanceObjective), nameof(DestroyLanceObjective.CheckForSuccess))]
    internal static class DestroyLanceObjective_CheckForSuccess_Patch
    {
        public static bool Prefix(DestroyLanceObjective __instance, ref bool __result)
        {
            if (CoopMatch.IsCoop(__instance.Combat) && !CampaignMatch.IsCampaign(__instance.Combat)
                && AiUnits.All(__instance.Combat).Count == 0)
            {
                __result = false;
                return false;
            }
            return true;
        }
    }

    // Vanilla fails the mission as soon as the local team is wiped out. In co-op a
    // player whose lance is gone keeps watching; the mission fails only when every
    // human unit is destroyed.
    [HarmonyPatch(typeof(EncounterLayerData), "OnActorDestroyed")]
    internal static class EncounterLayerData_OnActorDestroyed_Patch
    {

        public static bool Prefix(EncounterLayerData __instance, MessageCenterMessage message)
        {
            var combat = __instance.Combat;
            if (!CoopMatch.IsCoop(combat))
            {
                return true;
            }
            if (message is ActorDestroyedMessage destroyed
                && combat.ItemRegistry.GetItemByGUID<ICombatant>(destroyed.DestroyedGuid) is AbstractActor actor
                && combat.HostilityMatrix.IsEnemy(combat.LocalPlayerTeamGuid, actor.team.GUID))
            {
                __instance.killedOneEnemyUnit = true;
            }

            int humansAlive = 0;
            foreach (string guid in HumanSlots.CoopHumanTeams)
            {
                if (combat.TurnDirector.GetTurnActorByUniqueId(guid) is Team team)
                {
                    humansAlive += team.units.Count(unit => !unit.IsDead);
                }
            }
            if (humansAlive == 0)
            {
                AudioEventManager.PlayComputerVO(ComputerVOEvents.Objective_All_Units_Destroyed);
                combat.MessageCenter.PublishMessage(new MissionFailedMessage(null, __instance.IsGoodFaithEffort));
            }
            return false;
        }
    }

    // In single-player skirmish the AI opponent starts alerted and aware of the
    // player's units; give the co-op AI lances the same start.
    [HarmonyPatch(typeof(EncounterLayerData), "OnEncounterBegin")]
    internal static class EncounterLayerData_OnEncounterBegin_Patch
    {
        public static void Postfix(EncounterLayerData __instance)
        {
            var combat = __instance.Combat;
            if (!CoopMatch.IsCoop(combat) || CampaignMatch.IsCampaign(combat))
            {
                return;
            }
            var traverse = Traverse.Create(__instance);
            foreach (string guid in TeamGuids.AiLanceTeams)
            {
                if (combat.TurnDirector.GetTurnActorByUniqueId(guid) is Team team && team.units.Count > 0)
                {
                    traverse.Method("AddMagicKnolwedgeOfPlayerUnits", new[] { typeof(Team) }, new object[] { team }).GetValue();
                }
            }
        }
    }
}
