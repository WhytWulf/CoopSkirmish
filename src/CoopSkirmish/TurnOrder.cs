using System.Collections.Generic;

namespace CoopSkirmish
{
    /// <summary>A team as the predictor sees it: its units' phases for the rest of the round.</summary>
    internal sealed class TurnTeam<TUnit>
    {
        public TurnTeam(bool isAi)
        {
            IsAi = isAi;
        }

        public bool IsAi { get; }

        /// <summary>Units still to act this round, with the phase each will act in.</summary>
        public List<KeyValuePair<int, TUnit>> Units { get; } = new List<KeyValuePair<int, TUnit>>();
    }

    /// <summary>One predicted activation: a team moves one of (or, if <see cref="MovesAll"/>, all of) the candidates.</summary>
    internal sealed class TurnActivation<TUnit>
    {
        public int TeamIndex;
        public int Phase;
        public List<TUnit> Candidates;

        /// <summary>How many candidates are still unmoved when this activation starts.</summary>
        public int Remaining;

        public bool MovesAll;
    }

    /// <summary>
    /// Predicts the rest of the round's activations from the turn director's
    /// rules (spec/09). Kept free of game types so it can be tested offline.
    /// </summary>
    internal static class TurnOrder
    {
        /// <param name="activeChoosing">The active team has started its activation but not yet picked a unit,
        /// so its pick still comes out of its current-phase units.</param>
        public static List<TurnActivation<TUnit>> Predict<TUnit>(IList<TurnTeam<TUnit>> teams, int activeIndex,
            int currentPhase, int lastPhase, int phaseIncrement, bool interleaved, bool activeChoosing, int maxEntries)
        {
            var result = new List<TurnActivation<TUnit>>();
            int count = teams.Count;
            if (count == 0 || phaseIncrement == 0)
            {
                return result;
            }
            int position = activeIndex;
            for (int phase = currentPhase; phaseIncrement > 0 ? phase <= lastPhase : phase >= lastPhase; phase += phaseIncrement)
            {
                var candidates = new List<TUnit>[count];
                var remaining = new int[count];
                for (int t = 0; t < count; t++)
                {
                    candidates[t] = new List<TUnit>();
                    foreach (var unit in teams[t].Units)
                    {
                        if (unit.Key == phase)
                        {
                            candidates[t].Add(unit.Value);
                        }
                    }
                    remaining[t] = candidates[t].Count;
                }
                if (activeChoosing && phase == currentPhase && activeIndex >= 0 && activeIndex < count)
                {
                    remaining[activeIndex] = MovesAll(teams[activeIndex], interleaved) ? 0 : System.Math.Max(0, remaining[activeIndex] - 1);
                }
                while (true)
                {
                    int next = -1;
                    for (int step = 1; step <= count; step++)
                    {
                        int index = ((position + step) % count + count) % count;
                        if (remaining[index] > 0)
                        {
                            next = index;
                            break;
                        }
                    }
                    if (next < 0)
                    {
                        break;
                    }
                    bool movesAll = MovesAll(teams[next], interleaved);
                    result.Add(new TurnActivation<TUnit>
                    {
                        TeamIndex = next,
                        Phase = phase,
                        Candidates = candidates[next],
                        Remaining = remaining[next],
                        MovesAll = movesAll
                    });
                    if (result.Count >= maxEntries)
                    {
                        return result;
                    }
                    remaining[next] = movesAll ? 0 : remaining[next] - 1;
                    position = next;
                }
            }
            return result;
        }

        // Before contact a human team moves all its units in one activation; the AI never does.
        private static bool MovesAll<TUnit>(TurnTeam<TUnit> team, bool interleaved) => !interleaved && !team.IsAi;
    }
}
