using System;
using BattleTech;
using BattleTech.Network.Server;
using BattleTech.Network.Server.Sessions;
using Harmony;

namespace CoopSkirmish
{
    /// <summary>Reads the host's in-process server state.</summary>
    internal static class ServerSessions
    {
        /// <summary>Number of connected player sessions, or 2 (vanilla) when unknown.</summary>
        public static int PlayerCount
        {
            get
            {
                try
                {
                    if (UnityGameInstance.BattleTechGame?.NetworkGameInstance?.GameServer is BattleTechServerInstance server)
                    {
                        var sessions = Traverse.Create(server).Field("_sessionManager")
                            .Method("GetSessionsOfType", new[] { typeof(NetworkSessionType) }, new object[] { NetworkSessionType.Player })
                            .GetValue<NetworkSession[]>();
                        if (sessions != null && sessions.Length > 0)
                        {
                            return sessions.Length;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
                return 2;
            }
        }
    }
}
