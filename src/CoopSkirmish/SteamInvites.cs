using System;
using BattleTech;
using BattleTech.UI;
using HBS;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// Steam Join Game and invites (spec/18 decision 6). While hosting with "Let Steam friends
    /// join" ticked, rich presence carries the join code, so friends see Join Game and the host
    /// can invite them. A join request, or Steam starting the game with one, goes into
    /// multiplayer and runs the same direct join as the code box.
    /// </summary>
    internal static class SteamInvites
    {
        public const string ConnectPrefix = "+coopjoin";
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
            string code = HostAddress.Router != HostAddress.PortState.Unknown ? HostAddress.Code : null;
            string wanted = FriendsMayJoin && code != null ? ConnectFor(code) : null;
            if (wanted == advertised)
            {
                return;
            }
            if (SteamBridge.SetConnect(wanted))
            {
                NetLog.Event(wanted == null ? "Steam: stopped advertising Join Game" : $"Steam: friends can Join Game ({code})");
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

        private void Update()
        {
            try
            {
                SteamInvites.Tick();
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                enabled = false;
            }
        }
    }
}
