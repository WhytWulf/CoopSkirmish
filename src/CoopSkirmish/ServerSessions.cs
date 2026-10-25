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
                var sessions = PlayerSessions(UnityGameInstance.BattleTechGame?.NetworkGameInstance?.GameServer as BattleTechServerInstance);
                return sessions != null && sessions.Length > 0 ? sessions.Length : 2;
            }
        }

        public static NetworkSession[] PlayerSessions(BattleTechServerInstance server)
        {
            if (server == null)
            {
                return null;
            }
            try
            {
                return Traverse.Create(server).Field("_sessionManager")
                    .Method("GetSessionsOfType", new[] { typeof(NetworkSessionType) }, new object[] { NetworkSessionType.Player })
                    .GetValue<NetworkSession[]>();
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return null;
            }
        }
    }
}
