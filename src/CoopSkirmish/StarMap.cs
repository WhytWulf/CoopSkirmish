using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace CoopSkirmish
{
    /// <summary>One star system as the campaign map needs it (spec/21).</summary>
    internal sealed class StarSystemInfo
    {
        public string Id;
        public string Name;
        public float X;
        public float Y;
        public int JumpDistance;
        public bool FuelingStation;
        public string Owner;
        public int Difficulty;
        public string[] Employers = new string[0];
        public string[] Targets = new string[0];
        public string[] Biomes = new string[0];
        public string[] Tags = new string[0];
    }

    /// <summary>A trip between two systems: the systems passed, jumps, days and jump costs.</summary>
    internal sealed class StarRoute
    {
        public List<StarSystemInfo> Systems = new List<StarSystemInfo>();
        public int Jumps => Math.Max(0, Systems.Count - 1);
        public int Days;
        public long Cost => Jumps * StarMap.JumpShipCost;
    }

    /// <summary>
    /// The campaign star map, built from the game's star system defs (spec/21). Pure logic:
    /// no game state, so tools/PatchCheck can test it against reference/data/starsystem.
    /// Travel follows single player: leaving the system takes its jump distance in days, each
    /// jump 3 days, arriving the destination's jump distance.
    /// </summary>
    internal sealed class StarMap
    {
        public const float MaxJumpLightYears = 30f;
        public const int DaysPerJump = 3;
        public const long JumpShipCost = 30000;

        private readonly Dictionary<string, StarSystemInfo> byId = new Dictionary<string, StarSystemInfo>();
        private readonly Dictionary<string, List<StarSystemInfo>> neighbours = new Dictionary<string, List<StarSystemInfo>>();

        public IList<StarSystemInfo> Systems { get; }

        public StarMap(IEnumerable<StarSystemInfo> systems)
        {
            Systems = systems.OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
            foreach (var system in Systems)
            {
                byId[system.Id] = system;
            }
            float max = MaxJumpLightYears * MaxJumpLightYears;
            foreach (var a in Systems)
            {
                neighbours[a.Id] = Systems.Where(b => b != a && (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) <= max).ToList();
            }
        }

        public StarSystemInfo Get(string id) => id != null && byId.TryGetValue(id, out var system) ? system : null;

        public IList<StarSystemInfo> Neighbours(string id) => id != null && neighbours.TryGetValue(id, out var list) ? list : new List<StarSystemInfo>();

        /// <summary>The fewest-jumps route (every jump costs the same), or null if there is none.</summary>
        public StarRoute Route(string fromId, string toId)
        {
            var from = Get(fromId);
            var to = Get(toId);
            if (from == null || to == null)
            {
                return null;
            }
            var route = new StarRoute();
            if (from == to)
            {
                route.Systems.Add(from);
                return route;
            }
            var previous = new Dictionary<string, StarSystemInfo> { [from.Id] = null };
            var queue = new Queue<StarSystemInfo>();
            queue.Enqueue(from);
            while (queue.Count > 0 && !previous.ContainsKey(to.Id))
            {
                var current = queue.Dequeue();
                foreach (var next in neighbours[current.Id])
                {
                    if (!previous.ContainsKey(next.Id))
                    {
                        previous[next.Id] = current;
                        queue.Enqueue(next);
                    }
                }
            }
            if (!previous.ContainsKey(to.Id))
            {
                return null;
            }
            for (var step = to; step != null; step = previous[step.Id])
            {
                route.Systems.Insert(0, step);
            }
            route.Days = from.JumpDistance + DaysPerJump * route.Jumps + to.JumpDistance;
            return route;
        }

        /// <summary>
        /// Parse star system def JSON files. Story copies (Id ≠ CoreSystemID) are skipped, except
        /// a "_Career" copy, which is what career mode plays and replaces its core system.
        /// </summary>
        public static StarMap FromJson(IEnumerable<string> jsonTexts)
        {
            var systems = new Dictionary<string, StarSystemInfo>();
            var career = new HashSet<string>();
            foreach (string text in jsonTexts)
            {
                try
                {
                    var json = JObject.Parse(text);
                    string id = (string)json["Description"]?["Id"];
                    string core = (string)json["CoreSystemID"];
                    if (string.IsNullOrEmpty(core))
                    {
                        core = id;
                    }
                    bool isCareer = id != null && id == core + "_Career";
                    if (id == null || (id != core && !isCareer) || (!isCareer && career.Contains(core)))
                    {
                        continue;
                    }
                    var system = Parse(json, core);
                    systems[core] = system;
                    if (isCareer)
                    {
                        career.Add(core);
                    }
                }
                catch (Exception ex)
                {
                    Log.Info($"Star map: skipped a system def: {ex.GetBaseException().Message}");
                }
            }
            return new StarMap(systems.Values);
        }

        private static StarSystemInfo Parse(JObject json, string id)
        {
            var modes = Strings(json["DifficultyModes"]);
            var levels = json["DifficultyList"] as JArray;
            int career = Array.IndexOf(modes, "CAREER");
            int difficulty = career >= 0 && levels != null && career < levels.Count ? (int)levels[career] : (int?)json["DefaultDifficulty"] ?? 0;
            return new StarSystemInfo
            {
                Id = id,
                Name = (string)json["Description"]?["Name"] ?? id,
                X = (float?)json["Position"]?["x"] ?? 0f,
                Y = (float?)json["Position"]?["y"] ?? 0f,
                JumpDistance = (int?)json["JumpDistance"] ?? 4,
                FuelingStation = (bool?)json["FuelingStation"] ?? false,
                Owner = (string)json["ownerID"],
                Difficulty = Math.Max(1, Math.Min(10, difficulty)),
                Employers = Strings(json["contractEmployerIDs"]),
                Targets = Strings(json["contractTargetIDs"]),
                Biomes = Strings(json["SupportedBiomes"]),
                Tags = Strings(json["Tags"]?["items"])
            };
        }

        private static string[] Strings(JToken token) =>
            token is JArray array ? array.Select(t => (string)t).Where(s => !string.IsNullOrEmpty(s)).ToArray() : new string[0];
    }
}
