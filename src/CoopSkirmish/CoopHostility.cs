using BattleTech;

namespace CoopSkirmish
{
    /// <summary>
    /// 11x11 co-op hostility table, indexed like HostilityMatrix (spec/02 section 4):
    /// 0 World, 1 P1, 2 P1Support, 3 P2, 4 P2Support, 5 Employer, 6 Target,
    /// 7 TargetsAlly, 8 NeutralToAll, 9 HostileToAll, 10 EmployersAlly.
    /// The game's own co-op table is 10x10 and has no row for EmployersAlly.
    /// </summary>
    internal static class CoopHostility
    {
        private const int TeamCount = 11;

        private static readonly int[] HumanBloc = { 1, 2, 3, 4, 5, 10 };
        private static readonly int[] AiBloc = { 6, 7 };
        private const int World = 0;
        private const int NeutralToAll = 8;
        private const int HostileToAll = 9;

        public static Hostility[,] Build()
        {
            var table = new Hostility[TeamCount, TeamCount];
            for (int a = 0; a < TeamCount; a++)
            {
                for (int b = 0; b < TeamCount; b++)
                {
                    table[a, b] = Between(a, b);
                }
            }
            return table;
        }

        private static Hostility Between(int a, int b)
        {
            if (a == b)
            {
                return Hostility.FRIENDLY;
            }
            if (a == HostileToAll || b == HostileToAll)
            {
                return a == World || b == World ? Hostility.FRIENDLY : Hostility.ENEMY;
            }
            if (a == World || b == World || a == NeutralToAll || b == NeutralToAll)
            {
                return Hostility.NEUTRAL;
            }
            bool aHuman = Contains(HumanBloc, a);
            bool bHuman = Contains(HumanBloc, b);
            return aHuman == bHuman ? Hostility.FRIENDLY : Hostility.ENEMY;
        }

        private static bool Contains(int[] set, int value)
        {
            foreach (int item in set)
            {
                if (item == value)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
