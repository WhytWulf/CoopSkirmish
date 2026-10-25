using System.Linq;
using BattleTech;
using Harmony;
using UnityEngine;

namespace CoopSkirmish.Patches
{
    // Skirmish maps have one four-mech spawner per player. In co-op the AI takes
    // over Player 2's spawner, a human Player 2 gets a copy of Player 1's spawner
    // beside it, and a second AI lance gets a copy of the AI spawner (spec/05 section 2).
    // Everything is derived from the contract and map data, so every client builds
    // the same layout with the same GUIDs.
    [HarmonyPatch(typeof(EncounterLayerData), nameof(EncounterLayerData.AlwaysInit))]
    internal static class EncounterLayerData_AlwaysInit_Patch
    {
        private const string Player1SpawnerGuid = "76b654a6-4f2c-4a6f-86e6-d4cf868335fe";
        private const string Player2SpawnerGuid = "5b08b8d4-ee50-4ae1-bf57-71bc4c0ee965";

        // Spare player-spawner GUIDs the game already whitelists; no skirmish map uses them.
        private const string HumanP2CloneGuid = "49c80ae9-df2d-4788-a56e-3b21cf381691";
        private const string AiLance2CloneGuid = "1a670982-15d5-44cf-b76b-32433c27749e";

        private const float HexWidth = 24f;
        private const float MapHalfExtent = 1024f;

        public static void Prefix(EncounterLayerData __instance, CombatGameState combat)
        {
            if (combat.IsLoadingFromSave || !CoopMatch.IsCoop(combat))
            {
                return;
            }
            var spawners = __instance.GetComponentsInChildren<PlayerLanceSpawnerGameLogic>(true);
            var p1 = spawners.FirstOrDefault(s => s.encounterObjectGuid == Player1SpawnerGuid);
            var p2 = spawners.FirstOrDefault(s => s.encounterObjectGuid == Player2SpawnerGuid);
            if (p1 == null || p2 == null)
            {
                Log.Error("Co-op: this map does not have the standard two player spawners");
                return;
            }
            __instance.CalculateEncounterBoundary();
            var contract = combat.ActiveContract;

            // The shipped "Player 1 destroys Player 2" objective points at this spawner,
            // so retargeting it rather than moving it keeps that reference valid.
            p2.teamDefinitionGuid = TeamGuids.Target;
            Log.Info("Co-op: AI lance 1 spawns at Player 2's start");

            if (CoopMatch.HasUnits(contract, TeamGuids.Player2))
            {
                CloneBeside(__instance, combat, p1, HumanP2CloneGuid, "c0000002", TeamGuids.Player2, "CoopPlayer2LanceSpawner");
            }
            if (CoopMatch.HasUnits(contract, TeamGuids.TargetsAlly))
            {
                CloneBeside(__instance, combat, p2, AiLance2CloneGuid, "c0000003", TeamGuids.TargetsAlly, "CoopAiLance2Spawner");
            }
        }

        private static void CloneBeside(EncounterLayerData layer, CombatGameState combat, PlayerLanceSpawnerGameLogic source, string guid,
            string childGuidPrefix, string teamGuid, string name)
        {
            var copy = Object.Instantiate(source.gameObject, source.transform.parent);
            copy.name = name;
            var clone = copy.GetComponent<PlayerLanceSpawnerGameLogic>();
            clone.encounterObjectGuid = guid;
            clone.teamDefinitionGuid = teamGuid;

            // Spawned unit GUIDs derive from spawn-point GUIDs, so children need
            // unique GUIDs that are the same on every client.
            foreach (var child in copy.GetComponentsInChildren<EncounterObjectGameLogic>(true))
            {
                if (child != clone)
                {
                    child.encounterObjectGuid = childGuidPrefix + child.encounterObjectGuid.Substring(childGuidPrefix.Length);
                }
            }

            var offset = ChooseOffset(layer, combat, source);
            copy.transform.position += offset;
            Log.Info($"Co-op: spawner {name} for team {teamGuid} placed {offset} from {source.name}");
        }

        // Shift sideways by the spawner's width plus two hexes, falling back to the
        // other side and then behind, keeping every spawn point on passable map.
        private static Vector3 ChooseOffset(EncounterLayerData layer, CombatGameState combat, LanceSpawnerGameLogic source)
        {
            var points = source.unitSpawnPointGameLogicList.Select(p => p.transform.position).ToArray();
            var right = source.transform.right;
            var forward = source.transform.forward;
            float width = points.Length == 0 ? 0f : points.Max(p => Vector3.Dot(p, right)) - points.Min(p => Vector3.Dot(p, right));
            float depth = points.Length == 0 ? 0f : points.Max(p => Vector3.Dot(p, forward)) - points.Min(p => Vector3.Dot(p, forward));
            float side = Mathf.Ceil((width + 2 * HexWidth) / HexWidth) * HexWidth;
            float back = Mathf.Ceil((depth + 2 * HexWidth) / HexWidth) * HexWidth;

            var candidates = new[] { right * side, -right * side, -forward * back, forward * back };
            foreach (var candidate in candidates)
            {
                if (points.All(p => IsUsable(layer, combat, p + candidate)))
                {
                    return candidate;
                }
            }
            Log.Error($"Co-op: no clear area beside {source.name}; using the first offset");
            return candidates[0];
        }

        private static bool IsUsable(EncounterLayerData layer, CombatGameState combat, Vector3 position)
        {
            if (Mathf.Abs(position.x) >= MapHalfExtent || Mathf.Abs(position.z) >= MapHalfExtent
                || !layer.IsInEncounterBounds(position))
            {
                return false;
            }
            var cell = combat.MapMetaData?.GetCellAt(position);
            if (cell == null)
            {
                return true;
            }
            return !SplatMapInfo.IsImpassable(cell.terrainMask) && !SplatMapInfo.IsDeepWater(cell.terrainMask);
        }
    }
}
