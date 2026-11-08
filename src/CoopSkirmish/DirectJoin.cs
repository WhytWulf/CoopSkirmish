using System;
using System.Net;
using BattleTech;
using BattleTech.Common.Models;
using BattleTech.Network;
using BattleTech.UI;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// Join a lobby by address or join code (spec/18 decision 3). Asks that one address for its
    /// lobby details (Lidgren known-peer discovery), then hands the lobby to the browser's own
    /// join flow, which handles the password prompt, the loading curtain and errors.
    /// </summary>
    internal static class DirectJoin
    {
        public const float AnswerSeconds = 8f;

        private static GameBrowser browser;
        private static IPEndPoint target;
        private static float deadline;
        private static bool waiting;
        private static bool testOnly;

        public static string Status { get; private set; }

        public static bool Waiting => waiting;

        /// <summary>Ask the address for its lobby; join it unless testOnly (the "Test" button).</summary>
        public static void Start(GameBrowser gameBrowser, string input, bool test = false)
        {
            if (waiting)
            {
                return;
            }
            if (!JoinCode.TryParse(input, HostAddress.Port, out var endPoint, out string error))
            {
                Status = error;
                return;
            }
            var network = UnityGameInstance.BattleTechGame?.NetworkGameInstance;
            var peer = (network?.ClientSocket as LidgrenEndpoint)?.GetNetPeer();
            if (peer == null)
            {
                Status = "Multiplayer networking has not started yet. Wait a moment and try again.";
                return;
            }
            browser = gameBrowser;
            target = endPoint;
            testOnly = test;
            deadline = Time.unscaledTime + AnswerSeconds;
            waiting = true;
            UnityGameInstance.BattleTechGame.MessageCenter.AddSubscriber(MessageCenterMessageType.ServerDiscovered, OnDiscovered);
            peer.DiscoverKnownPeer(endPoint);
            Status = $"Asking {endPoint} for its lobby...";
            NetLog.Event($"{(test ? "Testing" : "Joining")}: asking {endPoint} (typed \"{input.Trim()}\") for its lobby");
        }

        public static void Update()
        {
            if (waiting && Time.unscaledTime > deadline)
            {
                Stop();
                Status = $"No answer from {target}. Check the address or code, that the host is in their lobby, and that UDP {target.Port} is open on the host's router.";
                NetLog.Event($"{(testOnly ? "Testing" : "Joining")}: no answer from {target} within {AnswerSeconds:0} s");
            }
        }

        public static void Cancel()
        {
            if (waiting)
            {
                Stop();
                Status = null;
            }
        }

        private static void OnDiscovered(MessageCenterMessage message)
        {
            if (!waiting)
            {
                return;
            }
            var info = (message as ServerDiscoveredMessage)?.GameInfo as NetworkGameInfo;
            if (info?.LobbyId == null || string.IsNullOrEmpty(info.LobbyId.ServerToken))
            {
                return;
            }
            Stop();
            // The host reports its own network's addresses; use the one the player typed.
            info.LocalAddresses = new[] { target.Address.ToString() };
            info.Port = (ushort)target.Port;
            info.RemoteAddress = null;
            NetLog.Event($"{(testOnly ? "Testing" : "Joining")}: {target} answered: lobby \"{info.Name}\" hosted by {info.HostPlayerName}, {info.PlayerCount}/{info.MaxPlayerCount} players, password {(info.PasswordLocked ? "yes" : "no")}");
            if (testOnly)
            {
                Status = $"Reachable: \"{info.Name}\" hosted by {info.HostPlayerName}, {info.PlayerCount}/{info.MaxPlayerCount} players. The host's port is open.";
                return;
            }
            if (info.PlayerCount >= info.MaxPlayerCount)
            {
                Status = "That lobby is full.";
                return;
            }
            Status = $"Joining \"{info.Name}\"...";
            try
            {
                browser.JoinGame(info);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                Status = "Joining failed; see the mod log.";
            }
        }

        private static void Stop()
        {
            waiting = false;
            UnityGameInstance.BattleTechGame?.MessageCenter?.RemoveSubscriber(MessageCenterMessageType.ServerDiscovered, OnDiscovered);
        }
    }
}
