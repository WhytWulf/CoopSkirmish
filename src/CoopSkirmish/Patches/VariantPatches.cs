using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Data;
using BattleTech.Network.Client;
using BattleTech.UI;
using Harmony;

namespace CoopSkirmish.Patches
{
    // Build the canon variants once the lobby has loaded its 'Mechs, and offer them in the
    // lobby's 'Mech list (spec/20). Guests build the same set, so units sent as JSON resolve.
    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), "LoadComplete")]
    internal static class MultiplayerSkirmishLobby_LoadComplete_VariantPatch
    {
        public static void Postfix(MultiplayerSkirmishLobby __instance)
        {
            var dm = UnityGameInstance.BattleTechGame?.DataManager;
            VariantBuilder.Ensure(dm, () => Offer(__instance, dm));
        }

        private static void Offer(MultiplayerSkirmishLobby lobby, DataManager dm)
        {
            var traverse = Traverse.Create(lobby);
            var list = traverse.Field("stockMechs").GetValue<List<MechDef>>();
            var dict = traverse.Field("stockMechDict").GetValue<Dictionary<string, MechDef>>();
            if (list == null || dict == null)
            {
                return;
            }
            int added = 0;
            foreach (string id in VariantBuilder.Years.Keys.OrderBy(k => k))
            {
                if (!dict.ContainsKey(id) && dm.MechDefs.TryGet(id, out var def))
                {
                    list.Add(def);
                    dict.Add(id, def);
                    added++;
                }
            }
            Log.Info($"Lobby: {added} canon variants added to the 'Mech list ({list.Count} in all)");
            LobbyEra.Apply(lobby);
        }
    }

    // Every machine, before the contract's units are read: make sure the variants exist.
    [HarmonyPatch(typeof(GameContractMessageHandler), "LaunchContract")]
    internal static class LaunchContract_VariantPatch
    {
        public static void Prefix()
        {
            try
            {
                VariantBuilder.BuildAll(UnityGameInstance.BattleTechGame?.DataManager);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }
}
