using System;
using System.Collections.Generic;
using BattleTech;
using BattleTech.UI;
using HBS;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// Steam Join Game and invites (spec/18 decision 6). While hosting with "Let Steam friends
    /// join" ticked, rich presence carries the host's Steam ID, so friends see Join Game, find
    /// the host in the join window's list, and the host can invite them. Every such join goes
    /// through the Steam relay (SteamRelay), so no port has to be open. Join codes from older
    /// versions are still accepted and join by address.
    /// </summary>
    internal static class SteamInvites
    {
        public const string ConnectPrefix = "+coopjoin";
        public const string SteamPrefix = "steam:";
        private const float MenuRetrySeconds = 10f;

        /// <summary>Host's "Let Steam friends join" box; on by default.</summary>
        public static bool FriendsMayJoin = true;

        private static bool listening;
        private static string advertised;
        private static string pending;
        private static float nextMenuPress;

        public static string PendingJoin => pending;

        /// <summary>Steam starts the game with the connect string on the command line.</summary>
        public static void ReadCommandLine()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], ConnectPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    Request(args[i + 1], "Steam launch");
                    return;
                }
            }
        }

        public static string ConnectFor(string code) => $"{ConnectPrefix} {code}";

        /// <summary>What a host advertises and invites with: its own Steam ID.</summary>
        public static string HostConnect => SteamBridge.SteamId() is string id ? ConnectFor(SteamPrefix + id) : null;

        /// <summary>The host Steam ID in a connect string, or 0.</summary>
        public static ulong SteamHostIn(string connect)
        {
            string text = (connect ?? "").Trim();
            if (text.StartsWith(ConnectPrefix, StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(ConnectPrefix.Length).Trim();
            }
            return text.StartsWith(SteamPrefix, StringComparison.OrdinalIgnoreCase)
                   && ulong.TryParse(text.Substring(SteamPrefix.Length), out ulong id) ? id : 0;
        }

        internal sealed class HostingFriend
        {
            public ulong Id;
            public string Name;
        }

        /// <summary>Steam friends hosting a co-op lobby right now (their rich presence says so).</summary>
        public static List<HostingFriend> HostingFriends()
        {
            var list = new List<HostingFriend>();
            foreach (var friend in SteamBridge.OnlineFriends())
            {
                if (!friend.InGame)
                {
                    continue;
                }
                ulong host = SteamHostIn(SteamBridge.FriendPresence(friend.Id, "connect"));
                if (host != 0)
                {
                    list.Add(new HostingFriend { Id = host, Name = friend.Name });
                }
            }
            return list;
        }

        public static void Tick()
        {
            if (!SteamBridge.Available)
            {
                return;
            }
            if (!listening)
            {
                listening = SteamBridge.ListenForJoins(connect => Request(connect, "Steam join request"));
            }
            UpdatePresence();
            if (pending != null)
            {
                Advance();
            }
        }

        private static void Request(string connect, string from)
        {
            string text = (connect ?? "").Trim();
            if (text.StartsWith(ConnectPrefix, StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(ConnectPrefix.Length).Trim();
            }
            if (SteamHostIn(text) != 0)
            {
                pending = text;
                nextMenuPress = 0f;
                NetLog.Event($"Steam: join request for Steam user {SteamHostIn(text)} ({from})");
                return;
            }
            if (!JoinCode.TryDecode(text, out _))
            {
                NetLog.Event($"Steam: ignored a join request that is not a co-op join code ({connect})");
                return;
            }
            pending = text;
            nextMenuPress = 0f;
            NetLog.Event($"Steam: join request for {text} ({from})");
        }

        private static void UpdatePresence()
        {
            string wanted = FriendsMayJoin && HostAddress.Router != HostAddress.PortState.Unknown ? HostConnect : null;
            if (wanted == advertised)
            {
                return;
            }
            if (SteamBridge.SetConnect(wanted))
            {
                NetLog.Event(wanted == null ? "Steam: stopped advertising Join Game" : $"Steam: friends can Join Game through Steam ({wanted})");
            }
            advertised = wanted;
        }

        // Get to the lobby browser, then join.
        private static void Advance()
        {
            var ui = LazySingletonBehavior<UIManager>.Instance;
            var browser = ui?.GetFirstModule<GameBrowser>();
            if (browser != null && browser.isActiveAndEnabled)
            {
                string code = pending;
                pending = null;
                var window = browser.gameObject.GetComponent<JoinWindow>();
                ulong host = SteamHostIn(code);
                if (host != 0)
                {
                    window?.ShowWith("");
                    DirectJoin.StartSteam(browser, host, "your Steam friend");
                    return;
                }
                window?.ShowWith(code);
                DirectJoin.Start(browser, code);
                return;
            }
            var network = UnityGameInstance.BattleTechGame?.NetworkGameInstance;
            if (UnityGameInstance.BattleTechGame?.Combat != null || network?.ActiveSession != null)
            {
                NetLog.Event("Steam: join request ignored; leave the current game first, then use Join Game again");
                pending = null;
                return;
            }
            var menu = ui?.GetFirstModule<MainMenu>();
            if (menu != null && menu.isActiveAndEnabled && Time.unscaledTime >= nextMenuPress)
            {
                nextMenuPress = Time.unscaledTime + MenuRetrySeconds;
                NetLog.Event("Steam: opening multiplayer to join");
                menu.ReceiveButtonPress("Skirmish_Multiplayer");
            }
        }
    }

    /// <summary>Drives the always-on parts of the mod (Steam invites) from a frame loop.</summary>
    internal sealed class CoopRunner : MonoBehaviour
    {
        public static void Ensure()
        {
            if (FindObjectOfType<CoopRunner>() != null)
            {
                return;
            }
            var go = new GameObject("CoopSkirmishRunner");
            DontDestroyOnLoad(go);
            go.AddComponent<CoopRunner>();
        }

        private float stuckSince = -1f;

        // IMGUI holds a pressed control until the mouse comes back up. If that release never
        // reaches it, every mod window ignores clicks from then on. Let go once no button is down.
        private void ReleaseStuckControl()
        {
            int hot = GUIUtility.hotControl;
            if (hot == 0 || Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2))
            {
                stuckSince = -1f;
                return;
            }
            if (stuckSince < 0f)
            {
                stuckSince = Time.unscaledTime;
                return;
            }
            if (Time.unscaledTime - stuckSince > 0.5f)
            {
                Log.Info($"UI: released a stuck window control ({hot}); clicks work again");
                GUIUtility.hotControl = 0;
                stuckSince = -1f;
            }
        }

        private bool clientPrepared;

        private void Update()
        {
            if (!clientPrepared)
            {
                try
                {
                    var network = UnityGameInstance.BattleTechGame?.NetworkGameInstance;
                    if (network?.ConnectionController != null)
                    {
                        ClientNetwork.Prepare(network);
                        clientPrepared = true;
                    }
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                    clientPrepared = true;
                }
            }
            try
            {
                ReleaseStuckControl();
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            try
            {
                SteamInvites.Tick();
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                enabled = false;
            }
            try
            {
                ClientNetwork.TickPing(Time.unscaledTime);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            try
            {
                SteamRelay.Tick();
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                enabled = false;
            }
        }
    }
}
