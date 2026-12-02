using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Network;
using BattleTech.Network.Client;
using Harmony;
using HBS.Logging;

namespace CoopSkirmish
{
    /// <summary>
    /// Gets the game's client side ready for joins by address, code or Steam.
    ///
    /// The game reads its Lidgren client socket only through the Direct and Online Direct connection
    /// strategies (NetworkGameInstance.Start builds both on the one socket), and only while they are
    /// switched on. The shipped settings (DebugSettings) switch both off, leaving Loopback and Play
    /// by Post, which go through HBS. So:
    /// - Direct must be on before a lobby is asked for, or nothing ever reads the answer.
    ///   NetworkGameInstance.Start usually runs before the mod loads, so a Start postfix is not enough.
    /// - Online Direct must stay off. Each switched-on strategy takes one message per frame off the
    ///   shared socket into its own queue, and ConnectionController only handles game data from the
    ///   strategy it connected with; data the other strategy took would never be handled.
    /// - A finished or failed connection shuts the client socket down (AbstractSocketConnection-
    ///   Strategy.Disconnect); only a new connection starts it again, but asking for a lobby needs it.
    /// </summary>
    internal static class ClientNetwork
    {
        public const string Direct = "Direct";
        public const string OnlineDirect = "Online Direct";

        /// <summary>Direct on, Online Direct off. Only while not connected or connecting.</summary>
        public static void Prepare(ConnectionController controller)
        {
            if (controller == null)
            {
                return;
            }
            var traverse = Traverse.Create(controller);
            if (controller.IsConnected() || traverse.Field("_attemptingConnection").GetValue<bool>())
            {
                return;
            }
            var active = traverse.Field("_activeConnectionStrategies").GetValue<List<IConnectionStrategy>>();
            var inactive = traverse.Field("_inactiveConnectionStrategies").GetValue<List<IConnectionStrategy>>();
            if (active == null || inactive == null)
            {
                return;
            }
            // Same as ConnectionController.Enable/DisableConnectionStrategy, without the game's logging.
            foreach (var strategy in inactive.Where(s => s.Name == Direct).ToList())
            {
                inactive.Remove(strategy);
                active.Add(strategy);
                Log.Info("Connection strategy Direct switched on (off in the shipped settings)");
            }
            foreach (var strategy in active.Where(s => s.Name == OnlineDirect).ToList())
            {
                active.Remove(strategy);
                inactive.Add(strategy);
                Log.Info("Connection strategy Online Direct switched off (it shares Direct's socket)");
            }
        }

        /// <summary>
        /// Strategies prepared, and the client socket given the mod's 60 s timeout and watched for
        /// blips. The client socket is made before the mod loads, so its constructor patch never saw it.
        /// </summary>
        public static void Prepare(NetworkGameInstance network)
        {
            if (network == null)
            {
                return;
            }
            Prepare(network.ConnectionController);
            if (network.ClientSocket is LidgrenEndpoint socket)
            {
                ConnectionWatch.Configure(socket);
            }
        }

        /// <summary>Prepare, and make sure the client socket is running; returns it, or null.</summary>
        public static LidgrenEndpoint Ready(NetworkGameInstance network)
        {
            if (network == null)
            {
                return null;
            }
            Prepare(network);
            var socket = network.ClientSocket as LidgrenEndpoint;
            if (socket != null && !socket.IsRunning)
            {
                socket.Start();
                Log.Info("Network: restarted the client socket (a previous connection had shut it down)");
            }
            return socket?.GetNetPeer() != null ? socket : null;
        }

        // The game sends its connect Ping once (LidgrenEndpoint.Ping); a lost packet fails the join.
        private static LidgrenEndpoint pingSocket;
        private static System.Net.IPEndPoint pingTarget;
        private static float nextPing = -1f;
        private static int pingResends;
        public const float PingResendSeconds = 1f;
        public const int MaxPingResends = 9;

        public static void PingSent(LidgrenEndpoint socket, System.Net.IPEndPoint target)
        {
            pingSocket = socket;
            pingTarget = target;
            nextPing = -1f;
            pingResends = 0;
        }

        /// <summary>Send the Ping again each second until the host's Pong arrives or the handshake ends.</summary>
        public static void TickPing(float now)
        {
            var socket = pingSocket;
            if (socket == null)
            {
                return;
            }
            var traverse = Traverse.Create(socket);
            var peer = socket.GetNetPeer();
            if (peer == null || traverse.Field("_onPong").GetValue<Action>() == null || traverse.Field("_handshakeTimer").GetValue<System.Timers.Timer>() == null)
            {
                pingSocket = null;
                return;
            }
            if (nextPing < 0f)
            {
                nextPing = now + PingResendSeconds;
                return;
            }
            if (now < nextPing || pingResends >= MaxPingResends)
            {
                return;
            }
            var message = peer.CreateMessage();
            message.Write((byte)1);
            peer.SendUnconnectedMessage(message, pingTarget);
            pingResends++;
            nextPing = now + PingResendSeconds;
            if (pingResends == 1)
            {
                NetLog.Event($"Joining: no answer yet from {pingTarget}; asking again each second");
            }
        }

        private static bool capturing;

        /// <summary>Copy the game's own network logging (Network.Client/Core/Server) into the mod log.</summary>
        public static void CaptureGameLogs()
        {
            if (capturing)
            {
                return;
            }
            try
            {
                Logger.SetLoggerLevel("Network", LogLevel.Log);
                Logger.AddAppender("Network", new GameLogAppender());
                capturing = true;
            }
            catch (Exception ex)
            {
                Log.Error("Could not capture the game's network log: " + ex.Message);
            }
        }

        private sealed class GameLogAppender : ILogAppender
        {
            public void OnLogMessage(string logName, LogLevel level, object message, UnityEngine.Object context, Exception exception, IStackTrace location)
            {
                // Network.Traffic logs every packet.
                if (level < LogLevel.Log || logName == null || logName.StartsWith("Network.Traffic", StringComparison.Ordinal))
                {
                    return;
                }
                Log.Info($"[game {logName}] {level}: {message}{(exception != null ? " " + exception.Message : "")}");
            }

            public void Flush()
            {
            }
        }
    }
}
