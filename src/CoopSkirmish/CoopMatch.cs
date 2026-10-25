using BattleTech;

namespace CoopSkirmish
{
    /// <summary>
    /// Whether the current match is co-op. Every client derives this from the
    /// contract it received, so the answer is the same everywhere (spec/05 section 0).
    /// </summary>
    internal static class CoopMatch
    {
        private static Contract cachedContract;
        private static bool cachedIsCoop;

        public static bool IsCoop(Contract contract)
        {
            if (contract == null)
            {
                return false;
            }
            if (!ReferenceEquals(contract, cachedContract))
            {
                cachedContract = contract;
                cachedIsCoop = Net.IsNetworkGame && (HasUnits(contract, TeamGuids.Target) || CampaignMatch.IsCampaign(contract));
            }
            return cachedIsCoop;
        }

        public static bool IsCoop(CombatGameState combat) => combat != null && IsCoop(combat.ActiveContract);

        public static bool IsCurrentCoop => IsCoop(UnityGameInstance.BattleTechGame?.Combat);

        public static bool HasUnits(Contract contract, string teamGuid)
        {
            return contract.Lances.GetLanceUnits(teamGuid).Length > 0;
        }
    }
}
