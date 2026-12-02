using System;
using System.Linq;
using System.Timers;
using BattleTech.Network;
using Harmony;

namespace CoopSkirmish.Patches
{
    /// <summary>
    /// The game gives a joining client one second (LidgrenEndpoint.Ping starts a 1000 ms timer)
    /// to finish Ping, Pong, Connect and the server's approval. That fits a LAN, but not the
    /// internet or the Steam relay: each hop of the relay waits for a frame and for Steam, so the
    /// guest gives up before the host's answer arrives and reports a timeout. The host's server
    /// never even sees the join. Give the handshake HandshakeSeconds instead; Lidgren's own
    /// handshake retries and timeout still apply underneath.
    /// </summary>
    [HarmonyPatch(typeof(LidgrenEndpoint), "Ping")]
    internal static class LidgrenEndpoint_Ping_HandshakePatch
    {
        public const double HandshakeSeconds = 10;

        public static void Postfix(LidgrenEndpoint __instance, System.Net.IPEndPoint endpoint)
        {
            try
            {
                ClientNetwork.PingSent(__instance, endpoint);
                var timer = Traverse.Create(__instance).Field("_handshakeTimer").GetValue<Timer>();
                if (timer != null)
                {
                    // Setting Interval on a running timer restarts its count from now.
                    timer.Interval = HandshakeSeconds * 1000;
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }

    /// <summary>Log the game's handshake timeout, which otherwise only shows as "connection timed out".</summary>
    [HarmonyPatch(typeof(LidgrenEndpoint), "HandshakeTimerElapsed")]
    internal static class LidgrenEndpoint_HandshakeTimerElapsed_LogPatch
    {
        public static void Prefix(LidgrenEndpoint __instance)
        {
            try
            {
                var pool = Traverse.Create(__instance).Field("_connectionPool").GetValue<ConnectionPool>();
                var connection = pool?.GetConnections().FirstOrDefault(c => !c.IsClient);
                if (connection != null && connection.Status != SocketConnectionStatus.Connected)
                {
                    NetLog.Event($"Joining: the host at {connection.IPEndPoint} did not finish the connection handshake within {LidgrenEndpoint_Ping_HandshakePatch.HandshakeSeconds:0} s (status {connection.Status})");
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }
}
