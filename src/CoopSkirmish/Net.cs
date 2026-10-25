using BattleTech;

namespace CoopSkirmish
{
    /// <summary>Queries about the current network game.</summary>
    internal static class Net
    {
        public static bool IsNetworkGame
        {
            get
            {
                var instance = UnityGameInstance.BattleTechGame?.NetworkGameInstance;
                return instance != null && instance.IsNetworkGameActive();
            }
        }

        /// <summary>The host is the single machine that thinks for every AI team.</summary>
        public static bool IsAiAuthority
        {
            get
            {
                if (!IsNetworkGame)
                {
                    return true;
                }
                return UnityGameInstance.BattleTechGame.NetworkGameInstance.ActiveSession?.IsHost ?? false;
            }
        }
    }
}
