using System;
using System.Linq;
using BattleTech;
using BattleTech.UI;
using Harmony;
using UnityEngine;

namespace CoopSkirmish.Patches
{
    // Every player's lobby gets the company window (spec/12 section 8.2, P6).
    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), nameof(MultiplayerSkirmishLobby.Init))]
    internal static class MultiplayerSkirmishLobby_Init_CompanyPatch
    {
        public static void Postfix(MultiplayerSkirmishLobby __instance)
        {
            var window = __instance.gameObject.GetComponent<CompanyWindow>() ?? __instance.gameObject.AddComponent<CompanyWindow>();
            window.Bind(__instance);
            var starMap = __instance.gameObject.GetComponent<StarMapWindow>() ?? __instance.gameObject.AddComponent<StarMapWindow>();
            starMap.Bind(__instance);
        }
    }

    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), nameof(MultiplayerSkirmishLobby.OnPooled))]
    internal static class MultiplayerSkirmishLobby_OnPooled_CompanyPatch
    {
        public static void Postfix(MultiplayerSkirmishLobby __instance)
        {
            var window = __instance.gameObject.GetComponent<CompanyWindow>();
            if (window != null)
            {
                UnityEngine.Object.Destroy(window);
            }
            var starMap = __instance.gameObject.GetComponent<StarMapWindow>();
            if (starMap != null)
            {
                UnityEngine.Object.Destroy(starMap);
            }
        }
    }

    // GetLance is what the client sends when the server asks for its lance. With a company
    // deploying, send the company's mechs and pilots instead, with their damage, skills and
    // injuries; the full def JSON travels with the lance (spec/12 sections 1.3-1.4, P2).
    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), nameof(MultiplayerSkirmishLobby.GetLance))]
    internal static class MultiplayerSkirmishLobby_GetLance_Patch
    {
        public static void Postfix(ref LanceConfiguration __result)
        {
            var company = CompanySession.Active;
            if (company == null || !CompanySession.Deploy)
            {
                return;
            }
            try
            {
                var slots = CompanySession.DeployableLance(company);
                if (slots.Count == 0)
                {
                    Log.Error($"Company {company.Name} has nothing ready to deploy; sending the lobby lance");
                    company.Deployed = null;
                    return;
                }
                string team = __result?.GetLanceUnits()?.FirstOrDefault()?.TeamDefinitionGuid
                              ?? UnityGameInstance.BattleTechGame.NetworkGameInstance?.ActiveSession?.TeamGUID;
                var lance = new LanceConfiguration();
                foreach (var slot in slots)
                {
                    lance.AddUnit(team, CompanyDefs.Mech(company.Mech(slot.MechUid)), CompanyDefs.Pilot(company.Pilot(slot.PilotUid)));
                }
                company.Deployed = new Deployment { Units = slots.Select(s => new LanceSlot { MechUid = s.MechUid, PilotUid = s.PilotUid }).ToList() };
                Campaign.OnDeploy(company);
                CompanySession.Save();
                __result = lance;
                Log.Info($"Deploying {slots.Count} units from company {company.Name} as team {team}");
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    // Each client records its own lance's result while combat is still alive (spec/12 section 6, P3).
    [HarmonyPatch(typeof(Contract), nameof(Contract.CompleteContract))]
    internal static class Contract_CompleteContract_CompanyPatch
    {
        public static void Postfix(Contract __instance)
        {
            if (__instance.SimGameContract || !Net.IsNetworkGame || CompanySession.Active?.Deployed == null)
            {
                return;
            }
            try
            {
                if (CoopMatch.IsCoop(__instance))
                {
                    CompanyResults.Apply(__instance);
                }
                else
                {
                    // Versus matches don't count towards a company.
                    CompanyResults.Abandon();
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    [HarmonyPatch(typeof(AAR_SkirmishResult_Screen), nameof(AAR_SkirmishResult_Screen.InitializeSkirmishData))]
    internal static class AAR_SkirmishResult_Screen_InitializeSkirmishData_Patch
    {
        public static void Postfix(AAR_SkirmishResult_Screen __instance)
        {
            var report = CompanySession.Active == null ? null : CompanyResults.LastReport;
            if (report == null && !CombatLog.HasData)
            {
                return;
            }
            var window = __instance.gameObject.GetComponent<MissionReport>() ?? __instance.gameObject.AddComponent<MissionReport>();
            window.Show(CompanySession.Active?.Name, report);
        }
    }

    [HarmonyPatch(typeof(CombatGameState), nameof(CombatGameState.OnCombatGameDestroyed))]
    internal static class CombatGameState_OnCombatGameDestroyed_CompanyPatch
    {
        public static void Postfix()
        {
            CompanyResults.Abandon();
            CompanyResults.LastReport = null;
            foreach (var report in UnityEngine.Object.FindObjectsOfType<MissionReport>())
            {
                UnityEngine.Object.Destroy(report);
            }
        }
    }
}
