using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// Carries the game's own UDP traffic over Steam peer-to-peer, so Steam players can join
    /// without port forwarding. Steam finds a direct path when it can and relays through Valve
    /// otherwise. The game never knows: a guest's game connects to a local port, and the host's
    /// server sees each guest as a local address.
    ///
    ///   guest game -> 127.0.0.1:relay -> Steam -> host relay -> 127.0.0.1:16052 (host server)
    ///
    /// Only the packets are carried; the lobby password, version check and so on are the game's.
    /// </summary>
    internal static class SteamRelay
    {
        // Steam's unreliable sends take up to 1200 bytes; larger ones go reliable (rare).
        private const int UnreliableMax = 1200;
        private const float IdleSeconds = 120f;
        // Windows reports an ICMP "port unreachable" as an error on the next receive; turn it off.
        private const int SioUdpConnReset = -1744830452;

        private sealed class Link
        {
            public ulong Steam;
            public UdpClient Udp;
            public IPEndPoint Game;
            public float LastHeard;
            public long ToSteam;
            public long FromSteam;
        }

        private static readonly byte[] Buffer = new byte[64 * 1024];
        private static readonly Dictionary<ulong, Link> HostLinks = new Dictionary<ulong, Link>();
        private static Link guest;

        private static bool Hosting => HostAddress.Router != HostAddress.PortState.Unknown;

        /// <summary>The guest relay's Steam ID, or 0.</summary>
        public static ulong GuestHost => guest?.Steam ?? 0;

        /// <summary>Starts a guest relay to the host's Steam ID; returns the local port the game connects to, or 0.</summary>
        public static int StartGuest(ulong host)
        {
            StopGuest("a new join");
            if (!SteamBridge.P2PReady(OnSessionRequest, OnSessionFail))
            {
                return 0;
            }
            try
            {
                guest = new Link { Steam = host, Udp = Open(), LastHeard = Time.unscaledTime };
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                return 0;
            }
            int port = ((IPEndPoint)guest.Udp.Client.LocalEndPoint).Port;
            NetLog.Event($"Steam relay: joining Steam user {host} through local port {port}");
            return port;
        }

        public static void Tick()
        {
            if (guest == null && HostLinks.Count == 0 && !Hosting)
            {
                return;
            }
            if (!SteamBridge.P2PReady(OnSessionRequest, OnSessionFail))
            {
                return;
            }
            float now = Time.unscaledTime;
            int budget = 2000;
            while (budget-- > 0 && SteamBridge.P2PRead(Buffer, out int size, out ulong from))
            {
                if (size == 0)
                {
                    continue;
                }
                Link link;
                if (guest != null && from == guest.Steam)
                {
                    link = guest;
                }
                else if (!Hosting || !HostLinks.TryGetValue(from, out link))
                {
                    if (!Hosting)
                    {
                        continue;
                    }
                    link = new Link { Steam = from, Udp = Open(), Game = new IPEndPoint(IPAddress.Loopback, HostAddress.Port) };
                    HostLinks[from] = link;
                    NetLog.Event($"Steam relay: Steam user {from} connected; passing their packets to this server");
                }
                link.LastHeard = now;
                link.FromSteam += size;
                if (link.Game != null)
                {
                    Send(link, size);
                }
            }
            if (guest != null)
            {
                Pump(guest, learnGame: true);
                if (now - guest.LastHeard > IdleSeconds)
                {
                    StopGuest($"nothing from the host for {IdleSeconds:0} s");
                }
            }
            if (HostLinks.Count > 0)
            {
                List<ulong> idle = null;
                foreach (var link in HostLinks.Values)
                {
                    Pump(link, learnGame: false);
                    if (!Hosting || now - link.LastHeard > IdleSeconds)
                    {
                        (idle = idle ?? new List<ulong>()).Add(link.Steam);
                    }
                }
                if (idle != null)
                {
                    foreach (ulong id in idle)
                    {
                        Close(HostLinks[id], Hosting ? $"nothing for {IdleSeconds:0} s" : "hosting ended");
                        HostLinks.Remove(id);
                    }
                }
            }
        }

        private static void Send(Link link, int size)
        {
            try
            {
                link.Udp.Send(Buffer, size, link.Game);
            }
            catch (SocketException)
            {
                // The game's socket is gone; the idle check closes the link.
            }
        }

        // Local game -> Steam.
        private static void Pump(Link link, bool learnGame)
        {
            int budget = 2000;
            while (budget-- > 0)
            {
                byte[] data;
                IPEndPoint from = null;
                try
                {
                    if (link.Udp.Available <= 0)
                    {
                        return;
                    }
                    data = link.Udp.Receive(ref from);
                }
                catch (SocketException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                if (learnGame)
                {
                    link.Game = from;
                }
                link.ToSteam += data.Length;
                SteamBridge.P2PSend(link.Steam, data, data.Length, data.Length > UnreliableMax);
            }
        }

        private static UdpClient Open()
        {
            var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            try
            {
                udp.Client.IOControl(SioUdpConnReset, new byte[] { 0, 0, 0, 0 }, null);
            }
            catch (Exception)
            {
                // Not Windows, or not supported: receive errors are caught instead.
            }
            return udp;
        }

        private static void StopGuest(string why)
        {
            if (guest == null)
            {
                return;
            }
            Close(guest, why);
            guest = null;
        }

        private static void Close(Link link, string why)
        {
            NetLog.Event($"Steam relay: closed the link with Steam user {link.Steam} ({why}); sent {link.ToSteam / 1024} KB, received {link.FromSteam / 1024} KB");
            try
            {
                link.Udp.Close();
            }
            catch (Exception)
            {
                // Already closed.
            }
            SteamBridge.P2PClose(link.Steam);
        }

        // Only a host takes new Steam sessions; a guest's own session opens when it first sends.
        private static void OnSessionRequest(ulong from)
        {
            if (Hosting || (guest != null && guest.Steam == from))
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
            NetLog.Event($"Steam relay: Steam could not reach Steam user {with} (error {error})");
            if (guest != null && guest.Steam == with)
            {
                DirectJoin.SteamFailed();
            }
        }
    }
}
