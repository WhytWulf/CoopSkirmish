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

        // HACK_PlayerLanceGuidList entries, in order of preference for campaign clones.
        private static readonly string[] SpareSpawnerGuids =
        {
            Player2SpawnerGuid,
            "49c80ae9-df2d-4788-a56e-3b21cf381691",
            "dafd0d98-c88a-4f90-b137-4fe5ed94ebbb",
            "eb440f61-efce-4d2b-91b5-97a0800e74c6",
            "1a670982-15d5-44cf-b76b-32433c27749e",
            "577981ac-40a8-4a8e-9c27-16e5a96d0c7a",
            "723a18fd-385b-480c-8099-d0989293c9c7"
        };

        private static readonly CloneSpec[] CampaignHumans =
        {
            new CloneSpec(TeamGuids.Player2, null, "c0000002", "CoopPlayer2LanceSpawner", fromAi: false),
            new CloneSpec(TeamGuids.Player1Support, null, "c0000004", "CoopPlayer3LanceSpawner", fromAi: false),
            new CloneSpec(TeamGuids.Player2Support, null, "c0000005", "CoopPlayer4LanceSpawner", fromAi: false)
        };

        private const float HexWidth = 24f;
        private const float MapHalfExtent = 1024f;
        private const int MaxRingsOut = 4;

        public static void Prefix(EncounterLayerData __instance, CombatGameState combat)
        {
            if (combat.IsLoadingFromSave || !CoopMatch.IsCoop(combat))
            {
                return;
            }
            Arrange(__instance, combat);
            AddStarPoints(__instance, combat);
        }

        // Designed spawners have four unit points; a Clan Star needs a fifth. It goes behind or
        // beside the lance on reachable ground, with a GUID derived from the fourth point so
        // every client builds the same one (spawned unit GUIDs derive from point GUIDs).
        private static void AddStarPoints(EncounterLayerData layer, CombatGameState combat)
        {
            var contract = combat.ActiveContract;
            var claimed = new HashSet<Vector2Int>();
            foreach (var spawner in layer.GetComponentsInChildren<LanceSpawnerGameLogic>(true))
            {
                Claim(claimed, spawner, Vector3.zero);
            }
            foreach (var spawner in layer.GetComponentsInChildren<PlayerLanceSpawnerGameLogic>(true))
            {
                int units = contract.Lances.GetLanceUnits(spawner.teamDefinitionGuid)?.Length ?? 0;
                var points = spawner.unitSpawnPointGameLogicList;
                if (units <= points.Length || points.Length == 0 || points.Length >= ClanStars.StarSize)
                {
                    continue;
                }
                var source = points[points.Length - 1];
                var starts = points.Select(p => p.transform.position).ToArray();
                var ground = WalkableGround.Around(layer, combat, starts);
                var centre = new Vector3(starts.Average(p => p.x), starts.Average(p => p.y), starts.Average(p => p.z));
                var right = spawner.transform.right;
                var forward = spawner.transform.forward;
                Vector3? spot = null;
                for (int ring = 1; ring <= 4 && spot == null; ring++)
                {
                    float d = HexWidth * (ring + 1);
                    foreach (var dir in new[] { -forward, right, -right, (-forward + right).normalized, (-forward - right).normalized, forward })
                    {
                        var p = centre + dir * d;
                        if (IsUsable(layer, combat, p) && ground.Reachable(p) && !claimed.Contains(Hex(p)))
                        {
                            spot = p;
                            break;
                        }
                    }
                }
                var at = spot ?? ground.Nearest(centre, p => IsUsable(layer, combat, p) && !claimed.Contains(Hex(p))) ?? centre;
                at.y = combat.MapMetaData?.GetLerpedHeightAt(at) ?? at.y;
                var copy = Object.Instantiate(source.gameObject, source.transform.parent);
                copy.name = source.gameObject.name + "_Star5";
                copy.transform.position = at;
                var point = copy.GetComponent<UnitSpawnPointGameLogic>();
                point.encounterObjectGuid = "c5" + source.encounterObjectGuid.Substring(2);
                claimed.Add(Hex(at));
                Log.Info($"Clan Star: fifth start point for team {spawner.teamDefinitionGuid} at {at} ({spawner.name})");
            }
        }

        private static void Arrange(EncounterLayerData __instance, CombatGameState combat)
        {
            var spawners = __instance.GetComponentsInChildren<PlayerLanceSpawnerGameLogic>(true);
            __instance.CalculateEncounterBoundary();
            CampaignSpawns.Reset();
            if (CampaignMatch.IsCampaign(combat))
            {
                PrepareCampaign(__instance, combat, spawners);
                return;
            }
            var p1 = spawners.FirstOrDefault(s => s.encounterObjectGuid == Player1SpawnerGuid);
            var p2 = spawners.FirstOrDefault(s => s.encounterObjectGuid == Player2SpawnerGuid);
            if (p1 == null || p2 == null)
            {
                Log.Error("Co-op: this map does not have the standard two player spawners");
                return;
            }
            var contract = combat.ActiveContract;

            // The shipped "Player 1 destroys Player 2" objective points at this spawner,
            // so retargeting it rather than moving it keeps that reference valid.
            p2.teamDefinitionGuid = TeamGuids.Target;
            Log.Info("Co-op: AI lance 1 spawns at Player 2's start");

            var claimed = new HashSet<Vector2Int>();
            Claim(claimed, p1, Vector3.zero);
            Claim(claimed, p2, Vector3.zero);
            CampaignSpawns.Add(p1.encounterObjectGuid);
            foreach (var clone in Clones)
            {
                if (CoopMatch.HasUnits(contract, clone.TeamGuid))
                {
                    CloneBeside(__instance, combat, clone.FromAi ? p2 : p1, clone, claimed);
                }
            }
        }

        // Campaign layers have one player spawner, whose GUID varies by mission type, and
        // their own AI lances. The other humans get copies of it under spare whitelisted
        // GUIDs the layer does not use (spec/11 section 3.1).
        private static void PrepareCampaign(EncounterLayerData layer, CombatGameState combat, PlayerLanceSpawnerGameLogic[] spawners)
        {
            var p1 = spawners.FirstOrDefault(s => s.teamDefinitionGuid == TeamGuids.Player1);
            if (p1 == null)
            {
                Log.Error("Co-op: this mission has no Player 1 spawner");
                return;
            }
            var used = new HashSet<string>(layer.GetComponentsInChildren<EncounterObjectGameLogic>(true).Select(o => o.encounterObjectGuid));
            var spare = new Queue<string>(SpareSpawnerGuids.Where(g => !used.Contains(g)));
            var claimed = new HashSet<Vector2Int>();
            Claim(claimed, p1, Vector3.zero);
            CampaignSpawns.Add(p1.encounterObjectGuid);
            var contract = combat.ActiveContract;
            foreach (var human in CampaignHumans)
            {
                if (!CoopMatch.HasUnits(contract, human.TeamGuid))
                {
                    continue;
                }
                if (spare.Count == 0)
                {
                    Log.Error($"Co-op: no spare spawner GUID for team {human.TeamGuid}");
                    break;
                }
                var spec = new CloneSpec(human.TeamGuid, spare.Dequeue(), human.ChildGuidPrefix, human.Name, fromAi: false);
                CloneBeside(layer, combat, p1, spec, claimed);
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

            var placement = Place(layer, combat, source, claimed);
            copy.transform.position += placement.Offset;
            var points = copy.GetComponentsInChildren<UnitSpawnPointGameLogic>(true);
            for (int i = 0; i < points.Length && i < placement.Positions.Length; i++)
            {
                points[i].transform.position = placement.Positions[i];
                claimed.Add(Hex(placement.Positions[i]));
            }
            CampaignSpawns.Add(spec.Guid);
            Log.Info($"Co-op: spawner {spec.Name} for team {spec.TeamGuid} placed {placement.Offset} from {source.name}" +
                     (placement.Nudged > 0 ? $"; {placement.Nudged} spawn point(s) moved to the nearest reachable ground" : ""));
        }

        private struct Placement
        {
            public Vector3 Offset;
            public Vector3[] Positions;
            public int Nudged;
        }

        // Try sideways first (one spawner width plus two hexes, then further out),
        // then behind and the back corners. A spawn point counts only if a mech could
        // walk from it to the source lance's start: a cell that is passable on its own
        // can still sit in a pocket ringed by cliffs. If no offset fits the whole lance,
        // the best one is used and its bad points move to the nearest reachable ground.
        private static Placement Place(EncounterLayerData layer, CombatGameState combat, LanceSpawnerGameLogic source,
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
                candidates.Add((right * side - forward * back) * ring);
                candidates.Add((-right * side - forward * back) * ring);
            }

            var ground = WalkableGround.Around(layer, combat, points);
            bool Good(Vector3 p) => IsUsable(layer, combat, p) && ground.Reachable(p) && !claimed.Contains(Hex(p));

            Vector3 best = candidates[0];
            int bestCount = -1;
            foreach (var candidate in candidates)
            {
                int count = points.Count(p => Good(p + candidate));
                if (count == points.Length)
                {
                    return new Placement { Offset = candidate, Positions = points.Select(p => p + candidate).ToArray() };
                }
                if (count > bestCount)
                {
                    best = candidate;
                    bestCount = count;
                }
            }

            var positions = new Vector3[points.Length];
            var taken = new HashSet<Vector2Int>(claimed);
            int nudged = 0;
            for (int i = 0; i < points.Length; i++)
            {
                var wanted = points[i] + best;
                if (Good(wanted) && !taken.Contains(Hex(wanted)))
                {
                    positions[i] = wanted;
                }
                else
                {
                    var nearest = ground.Nearest(wanted, p => IsUsable(layer, combat, p) && !taken.Contains(Hex(p)));
                    if (nearest.HasValue)
                    {
                        positions[i] = new Vector3(nearest.Value.x, wanted.y, nearest.Value.z);
                        nudged++;
                    }
                    else
                    {
                        positions[i] = wanted;
                        Log.Error($"Co-op: no reachable ground near spawn point {i} beside {source.name}");
                    }
                }
                taken.Add(Hex(positions[i]));
            }
            return new Placement { Offset = best, Positions = positions, Nudged = nudged };
        }

        private static Vector3[] SpawnPoints(LanceSpawnerGameLogic spawner) =>
            spawner.GetComponentsInChildren<UnitSpawnPointGameLogic>(true).Select(p => p.transform.position).ToArray();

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

    /// <summary>
    /// Map cells a walking mech can reach from a lance's start, found by a flood fill
    /// over the map's 4 m terrain cells. It uses the game's own walking limits: a step
    /// is blocked when the height change over the step is more than the mech grade
    /// limit times PathBlockerGradeMultiplier, and a cell steeper than the mech
    /// steepness limit costs so much the pathfinder never uses it. Raw terrain is used
    /// because building heights are not cached yet when spawners are placed.
    /// </summary>
    internal sealed class WalkableGround
    {
        // pathingdef_light/medium/heavy/assault all use MaxGrade 0.8 and MaxSteepness 40;
        // CombatGameConstants PathBlockerGradeMultiplier is 1.05.
        private const float MaxGrade = 0.8f * 1.05f;
        private const float MaxSteepness = 40f;
        private const int RadiusCells = 80;

        private readonly MapMetaData map;
        private readonly HashSet<int> reached = new HashSet<int>();
        private readonly bool known;

        private WalkableGround(MapMetaData map, bool known)
        {
            this.map = map;
            this.known = known;
        }

        public static WalkableGround Around(EncounterLayerData layer, CombatGameState combat, Vector3[] starts)
        {
            var map = combat.MapMetaData;
            if (map?.mapTerrainDataCells == null || starts.Length == 0)
            {
                return new WalkableGround(map, known: false);
            }
            var ground = new WalkableGround(map, known: true);
            int cx = map.GetXIndex(starts[0].x);
            int cz = map.GetZIndex(starts[0].z);
            var open = new Queue<int>();
            foreach (var start in starts)
            {
                int x = map.GetXIndex(start.x);
                int z = map.GetZIndex(start.z);
                if (map.IsWithinBounds(x, z) && ground.reached.Add(Key(x, z)))
                {
                    open.Enqueue(Key(x, z));
                }
            }
            float diagonal = MapMetaDataExporter.cellSize * 1.414f;
            while (open.Count > 0)
            {
                int key = open.Dequeue();
                int x = key & 0xFFFF;
                int z = key >> 16;
                float height = map.GetCellAt(x, z).terrainHeight;
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        int nx = x + dx;
                        int nz = z + dz;
                        if ((dx == 0 && dz == 0) || Mathf.Abs(nx - cx) > RadiusCells || Mathf.Abs(nz - cz) > RadiusCells
                            || !map.IsWithinBounds(nx, nz))
                        {
                            continue;
                        }
                        int next = Key(nx, nz);
                        if (ground.reached.Contains(next))
                        {
                            continue;
                        }
                        var cell = map.GetCellAt(nx, nz);
                        if (SplatMapInfo.IsImpassable(cell.terrainMask) || SplatMapInfo.IsDeepWater(cell.terrainMask)
                            || cell.terrainSteepness > MaxSteepness || !layer.IsInEncounterBounds(ground.World(nx, nz)))
                        {
                            continue;
                        }
                        float step = dx != 0 && dz != 0 ? diagonal : MapMetaDataExporter.cellSize;
                        if (Mathf.Abs(cell.terrainHeight - height) / step > MaxGrade)
                        {
                            continue;
                        }
                        ground.reached.Add(next);
                        open.Enqueue(next);
                    }
                }
            }
            return ground;
        }

        /// <summary>True when a mech could walk from the start to here. Always true without map data.</summary>
        public bool Reachable(Vector3 position)
        {
            if (!known)
            {
                return true;
            }
            int x = map.GetXIndex(position.x);
            int z = map.GetZIndex(position.z);
            return map.IsWithinBounds(x, z) && reached.Contains(Key(x, z));
        }

        /// <summary>The reachable cell centre closest to a position that also passes a check.</summary>
        public Vector3? Nearest(Vector3 position, System.Func<Vector3, bool> accept)
        {
            if (!known)
            {
                return null;
            }
            Vector3? best = null;
            float bestDistance = float.MaxValue;
            int bestKey = int.MaxValue;
            foreach (int key in reached)
            {
                var world = World(key & 0xFFFF, key >> 16);
                float distance = (world.x - position.x) * (world.x - position.x) + (world.z - position.z) * (world.z - position.z);
                // Ties go to the lower key so every client picks the same cell.
                bool closer = distance < bestDistance || (distance == bestDistance && key < bestKey);
                if (closer && accept(world))
                {
                    best = world;
                    bestDistance = distance;
                    bestKey = key;
                }
            }
            return best;
        }

        private Vector3 World(int x, int z) =>
            new Vector3(x * MapMetaDataExporter.cellSize - 1024f, map.GetCellAt(x, z).terrainHeight, z * MapMetaDataExporter.cellSize - 1024f);

        private static int Key(int x, int z) => (z << 16) | x;
    }

    /// <summary>The human lance spawners of the current match, Player 1's first.</summary>
    internal static class CampaignSpawns
    {
        private static readonly List<string> SpawnerGuids = new List<string>();

        public static void Reset() => SpawnerGuids.Clear();

        public static void Add(string spawnerGuid) => SpawnerGuids.Add(spawnerGuid);

        public static List<string> HumanLanceGuids(CombatGameState combat)
        {
            return SpawnerGuids
                .Select(guid => combat.ItemRegistry.GetItemByGUID<LanceSpawnerGameLogic>(guid)?.LanceGuid)
                .Where(guid => !string.IsNullOrEmpty(guid))
                .ToList();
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
