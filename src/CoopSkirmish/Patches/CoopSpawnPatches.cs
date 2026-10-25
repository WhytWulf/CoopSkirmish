using System.Collections.Generic;
using System.Linq;
using BattleTech;
using Harmony;
using UnityEngine;

namespace CoopSkirmish.Patches
{
    // Skirmish maps have one four-mech spawner per player. In co-op the AI takes
    // over Player 2's spawner, humans 2-4 get copies of Player 1's spawner beside
    // it, and a second AI lance gets a copy of the AI spawner (spec/05 section 2,
    // spec/08 section 1.5).
    // Everything is derived from the contract and map data, so every client builds
    // the same layout with the same GUIDs.
    [HarmonyPatch(typeof(EncounterLayerData), nameof(EncounterLayerData.AlwaysInit))]
    internal static class EncounterLayerData_AlwaysInit_Patch
    {
        private const string Player1SpawnerGuid = "76b654a6-4f2c-4a6f-86e6-d4cf868335fe";
        private const string Player2SpawnerGuid = "5b08b8d4-ee50-4ae1-bf57-71bc4c0ee965";

        // Spare player-spawner GUIDs the game already whitelists; no skirmish map uses them.
        private static readonly CloneSpec[] Clones =
        {
            new CloneSpec(TeamGuids.Player2, "49c80ae9-df2d-4788-a56e-3b21cf381691", "c0000002", "CoopPlayer2LanceSpawner", fromAi: false),
            new CloneSpec(TeamGuids.Player1Support, "dafd0d98-c88a-4f90-b137-4fe5ed94ebbb", "c0000004", "CoopPlayer3LanceSpawner", fromAi: false),
            new CloneSpec(TeamGuids.Player2Support, "eb440f61-efce-4d2b-91b5-97a0800e74c6", "c0000005", "CoopPlayer4LanceSpawner", fromAi: false),
            new CloneSpec(TeamGuids.TargetsAlly, "1a670982-15d5-44cf-b76b-32433c27749e", "c0000003", "CoopAiLance2Spawner", fromAi: true)
        };

        private const float HexWidth = 24f;
        private const float MapHalfExtent = 1024f;
        private const int MaxRingsOut = 3;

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

            var claimed = new HashSet<Vector2Int>();
            Claim(claimed, p1, Vector3.zero);
            Claim(claimed, p2, Vector3.zero);
            foreach (var clone in Clones)
            {
                if (CoopMatch.HasUnits(contract, clone.TeamGuid))
                {
                    CloneBeside(__instance, combat, clone.FromAi ? p2 : p1, clone, claimed);
                }
            }
        }

        private static void CloneBeside(EncounterLayerData layer, CombatGameState combat, PlayerLanceSpawnerGameLogic source,
            CloneSpec spec, HashSet<Vector2Int> claimed)
        {
            var copy = Object.Instantiate(source.gameObject, source.transform.parent);
            copy.name = spec.Name;
            var clone = copy.GetComponent<PlayerLanceSpawnerGameLogic>();
            clone.encounterObjectGuid = spec.Guid;
            clone.teamDefinitionGuid = spec.TeamGuid;

            // Spawned unit GUIDs derive from spawn-point GUIDs, so children need
            // unique GUIDs that are the same on every client.
            foreach (var child in copy.GetComponentsInChildren<EncounterObjectGameLogic>(true))
            {
                if (child != clone)
                {
                    child.encounterObjectGuid = spec.ChildGuidPrefix + child.encounterObjectGuid.Substring(spec.ChildGuidPrefix.Length);
                }
            }

            var offset = ChooseOffset(layer, combat, source, claimed);
            copy.transform.position += offset;
            Claim(claimed, source, offset);
            Log.Info($"Co-op: spawner {spec.Name} for team {spec.TeamGuid} placed {offset} from {source.name}");
        }

        // Try sideways first (one spawner width plus two hexes, then twice that),
        // then behind, keeping every spawn point on passable map and off hexes
        // another lance already uses.
        private static Vector3 ChooseOffset(EncounterLayerData layer, CombatGameState combat, LanceSpawnerGameLogic source,
            HashSet<Vector2Int> claimed)
        {
            var points = SpawnPoints(source);
            var right = source.transform.right;
            var forward = source.transform.forward;
            float width = points.Length == 0 ? 0f : points.Max(p => Vector3.Dot(p, right)) - points.Min(p => Vector3.Dot(p, right));
            float depth = points.Length == 0 ? 0f : points.Max(p => Vector3.Dot(p, forward)) - points.Min(p => Vector3.Dot(p, forward));
            float side = Mathf.Ceil((width + 2 * HexWidth) / HexWidth) * HexWidth;
            float back = Mathf.Ceil((depth + 2 * HexWidth) / HexWidth) * HexWidth;

            var candidates = new List<Vector3>();
            for (int ring = 1; ring <= MaxRingsOut; ring++)
            {
                candidates.Add(right * side * ring);
                candidates.Add(-right * side * ring);
                candidates.Add(-forward * back * ring);
            }
            foreach (var candidate in candidates)
            {
                if (points.All(p => IsUsable(layer, combat, p + candidate) && !claimed.Contains(Hex(p + candidate))))
                {
                    return candidate;
                }
            }
            Log.Error($"Co-op: no clear area beside {source.name}; using the first offset");
            return candidates[0];
        }

        private static Vector3[] SpawnPoints(LanceSpawnerGameLogic spawner) =>
            spawner.unitSpawnPointGameLogicList.Select(p => p.transform.position).ToArray();

        private static void Claim(HashSet<Vector2Int> claimed, LanceSpawnerGameLogic spawner, Vector3 offset)
        {
            foreach (var point in SpawnPoints(spawner))
            {
                claimed.Add(Hex(point + offset));
            }
        }

        // Coarse hex-sized cell used only to keep lances apart.
        private static Vector2Int Hex(Vector3 position) =>
            new Vector2Int(Mathf.RoundToInt(position.x / HexWidth), Mathf.RoundToInt(position.z / HexWidth));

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

    internal class CloneSpec
    {
        public CloneSpec(string teamGuid, string guid, string childGuidPrefix, string name, bool fromAi)
        {
            TeamGuid = teamGuid;
            Guid = guid;
            ChildGuidPrefix = childGuidPrefix;
            Name = name;
            FromAi = fromAi;
        }

        public string TeamGuid { get; }

        public string Guid { get; }

        public string ChildGuidPrefix { get; }

        public string Name { get; }

        /// <summary>Copy the AI spawner (Player 2's start) instead of Player 1's.</summary>
        public bool FromAi { get; }
    }
}
