using System.Collections.Generic;
using BattleTech;
using BattleTech.Designed;
using Harmony;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// Larger battle areas (spec/19). Widens the encounter's boundary rectangles and, on
    /// skirmish and battle maps, pushes the lances' start points apart from the centre by half
    /// the extra size, stepping back toward the designed spot until every unit has open ground.
    /// </summary>
    internal static class MapSizing
    {
        /// <summary>The play area stays this far inside the terrain edge (metres from centre).</summary>
        public static float Limit => 1024f - SplatMapInfo.mapBoundaryWidth - 50f;

        private const float SpawnMargin = 40f;

        private static readonly HashSet<int> resized = new HashSet<int>();
        private static readonly HashSet<int> moved = new HashSet<int>();
        private static Rect original;
        private static bool haveOriginal;

        public static void Reset()
        {
            resized.Clear();
            moved.Clear();
            haveOriginal = false;
        }

        /// <summary>New width for one axis: scaled, kept inside the terrain, never smaller than designed.</summary>
        public static int Widen(int size, float centre, float scale, float limit)
        {
            float room = 2f * (limit - Mathf.Abs(centre));
            return Mathf.Max(size, Mathf.FloorToInt(Mathf.Min(size * scale, room)));
        }

        public static void Resize(EncounterBoundaryChunkGameLogic chunk)
        {
            var conditions = MatchConditions.Current;
            if (conditions == null || conditions.Size == MapSize.Normal)
            {
                return;
            }
            bool changed = false;
            foreach (var rect in chunk.GetComponentsInChildren<EncounterBoundaryRectGameLogic>(true))
            {
                if (!resized.Add(rect.GetInstanceID()))
                {
                    continue;
                }
                var before = rect.GetRect();
                if (!haveOriginal)
                {
                    original = before;
                    haveOriginal = true;
                }
                rect.width = Widen(rect.width, before.center.x, conditions.SizeScale, Limit);
                rect.height = Widen(rect.height, before.center.y, conditions.SizeScale, Limit);
                Log.Info($"Battle area {before.width}x{before.height} -> {rect.width}x{rect.height} m ({conditions.Size})");
                changed = true;
            }
            if (changed)
            {
                var layer = chunk.GetComponentInParent<EncounterLayerData>();
                if (layer != null)
                {
                    Traverse.Create(layer).Field("encounterBoundaryTexture").SetValue(null);
                }
            }
        }

        public static void SpreadSpawns(EncounterLayerData layer, CombatGameState combat)
        {
            var conditions = MatchConditions.Current;
            var contractType = combat?.ActiveContract?.ContractTypeValue;
            if (conditions == null || conditions.Size == MapSize.Normal || !haveOriginal || contractType == null
                || !(contractType.IsSkirmish || contractType.Name == "SimpleBattle"))
            {
                return;
            }
            var area = Bounds(layer.encounterBoundaryChunk);
            float push = (conditions.SizeScale - 1f) / 2f;
            foreach (var lance in layer.GetComponentsInChildren<LanceSpawnerGameLogic>(true))
            {
                if (!moved.Add(lance.GetInstanceID()))
                {
                    continue;
                }
                var start = lance.transform.position;
                var away = new Vector3(start.x - original.center.x, 0f, start.z - original.center.y) * push;
                for (int step = 10; step > 0; step--)
                {
                    var offset = away * (step / 10f);
                    if (Fits(lance, offset, area, combat.MapMetaData))
                    {
                        Move(lance, offset, combat.MapMetaData);
                        Log.Info($"Start point {lance.DisplayName} moved {offset.magnitude:0} m outward");
                        break;
                    }
                }
            }
        }

        // The game's own union of the rectangles mixes up x and y for maps with several.
        private static Rect Bounds(EncounterBoundaryChunkGameLogic chunk)
        {
            if (chunk == null || chunk.encounterBoundaryRectList.Count == 0)
            {
                return original;
            }
            var all = chunk.encounterBoundaryRectList[0].rect;
            foreach (var holder in chunk.encounterBoundaryRectList)
            {
                all = Rect.MinMaxRect(Mathf.Min(all.xMin, holder.rect.xMin), Mathf.Min(all.yMin, holder.rect.yMin),
                    Mathf.Max(all.xMax, holder.rect.xMax), Mathf.Max(all.yMax, holder.rect.yMax));
            }
            return all;
        }

        private static bool Fits(LanceSpawnerGameLogic lance, Vector3 offset, Rect area, MapMetaData map)
        {
            foreach (var point in lance.unitSpawnPointGameLogicList)
            {
                var at = point.transform.position + offset;
                if (at.x < area.xMin + SpawnMargin || at.x > area.xMax - SpawnMargin
                    || at.z < area.yMin + SpawnMargin || at.z > area.yMax - SpawnMargin)
                {
                    return false;
                }
                var cell = map.GetCellAt(at);
                if (cell == null || SplatMapInfo.IsDeepWater(cell.terrainMask) || SplatMapInfo.IsImpassable(cell.terrainMask)
                    || SplatMapInfo.IsMapBoundary(cell.terrainMask))
                {
                    return false;
                }
            }
            return true;
        }

        private static void Move(LanceSpawnerGameLogic lance, Vector3 offset, MapMetaData map)
        {
            lance.transform.position += offset;
            foreach (var point in lance.unitSpawnPointGameLogicList)
            {
                var at = point.transform.position;
                at.y = map.GetLerpedHeightAt(at);
                point.transform.position = at;
            }
        }
    }
}
