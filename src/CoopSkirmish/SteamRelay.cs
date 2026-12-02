using System;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// The game's side of the relay: RelayCore over Steam peer-to-peer (legacy ISteamNetworking,
    /// the only networking API the game's steam_api64.dll exports). Steam finds a direct path when
    /// it can and relays through Valve otherwise, so no port has to be open on either side.
    /// </summary>
    internal static class SteamRelay
    {
        private sealed class SteamTransport : IRelayTransport
        {
            public bool Read(byte[] buffer, out int size, out ulong from) => SteamBridge.P2PRead(buffer, out size, out from);

            public bool Send(ulong to, byte[] data, int length, bool reliable) => SteamBridge.P2PSend(to, data, length, reliable);

            public void Close(ulong with) => SteamBridge.P2PClose(with);
        }

        private static readonly RelayCore Core = new RelayCore(
            new SteamTransport(),
            () => Time.unscaledTime,
            () => HostAddress.Router != HostAddress.PortState.Unknown ? HostAddress.Port : 0);

        /// <summary>The guest relay's host Steam ID, or 0.</summary>
        public static ulong GuestHost => Core.GuestHost;

        /// <summary>Starts a guest relay to the host's Steam ID; returns the local port the game connects to, or 0.</summary>
        public static int StartGuest(ulong host)
        {
            Core.StopGuest("a new join");
            if (!SteamBridge.P2PReady(OnSessionRequest, OnSessionFail))
            {
                return 0;
            }
            try
            {
                return Core.StartGuest(host);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return 0;
            }
        }

        public static void Tick()
        {
            if (!Core.Active || !SteamBridge.P2PReady(OnSessionRequest, OnSessionFail))
            {
                return;
            }
            Core.Tick();
        }

        private static void OnSessionRequest(ulong from)
        {
            if (Core.Accepts(from))
            {
                SteamBridge.P2PAccept(from);
                NetLog.Event($"Steam relay: accepted a connection from Steam user {from}");
            }
            else
            {
                NetLog.Event($"Steam relay: ignored a connection from Steam user {from} (not hosting)");
            }
        }

        private static void OnSessionFail(ulong with, int error)
        {
            NetLog.Event($"Steam relay: Steam could not reach Steam user {with} (error {error}: {SessionError(error)})");
            if (Core.GuestHost == with)
            {
                DirectJoin.SteamFailed();
            }
        }

        // EP2PSessionError.
        private static string SessionError(int error)
        {
            switch (error)
            {
                case 1: return "they are not running this game";
                case 2: return "they do not own this game";
                case 3: return "they are not logged in to Steam";
                case 4: return "timed out; they are not answering (not hosting, or not accepting)";
                default: return "unknown";
            }
        }
    }
}
