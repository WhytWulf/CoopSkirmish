using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace CoopSkirmish
{
    /// <summary>The peer-to-peer link the relay carries packets over: Steam in the game, a fake one in PatchCheck.</summary>
    internal interface IRelayTransport
    {
        /// <summary>The next waiting packet; false when none. size is 0 for a packet that was dropped.</summary>
        bool Read(byte[] buffer, out int size, out ulong from);

        bool Send(ulong to, byte[] data, int length, bool reliable);

        void Close(ulong with);
    }

    /// <summary>
    /// Carries the game's UDP traffic over a peer-to-peer link (spec/18, Steam relay). A guest's game
    /// talks to a local port; the host's server sees each guest as its own local address.
    ///
    ///   guest game -> 127.0.0.1:relay -> link -> host relay -> 127.0.0.1:16052 (host server)
    ///
    /// Only packets are carried. The password, version check and so on stay the game's own.
    /// Platform-free so PatchCheck can run the real game sockets through it.
    /// </summary>
    internal sealed class RelayCore
    {
        // Steam's unreliable sends take up to 1200 bytes; larger packets go reliable.
        public const int UnreliableMax = 1200;
        public const float IdleSeconds = 120f;
        // Windows reports an ICMP "port unreachable" as an error on the next receive; turn it off.
        private const int SioUdpConnReset = -1744830452;

        private sealed class Link
        {
            public ulong Peer;
            public UdpClient Udp;
            public IPEndPoint Game;
            public float LastHeard;
            public long ToPeer;
            public long FromPeer;
            public bool SendFailLogged;
        }

        private readonly IRelayTransport transport;
        private readonly Func<float> clock;
        private readonly Func<int> serverPort;
        private readonly byte[] buffer = new byte[64 * 1024];
        private readonly Dictionary<ulong, Link> hostLinks = new Dictionary<ulong, Link>();
        private Link guest;

        /// <param name="serverPort">The local game server's port while hosting, else 0.</param>
        public RelayCore(IRelayTransport transport, Func<float> clock, Func<int> serverPort)
        {
            this.transport = transport;
            this.clock = clock;
            this.serverPort = serverPort;
        }

        public bool Hosting => serverPort() != 0;

        /// <summary>The host this guest relay joins, or 0.</summary>
        public ulong GuestHost => guest?.Peer ?? 0;

        public bool Active => guest != null || hostLinks.Count > 0 || Hosting;

        /// <summary>Only a host takes new sessions; a guest only from the host it is joining.</summary>
        public bool Accepts(ulong from) => Hosting || (guest != null && guest.Peer == from);

        /// <summary>Starts a guest relay to the host; returns the local port the game connects to.</summary>
        public int StartGuest(ulong host)
        {
            StopGuest("a new join");
            guest = new Link { Peer = host, Udp = Open(), LastHeard = clock() };
            int port = ((IPEndPoint)guest.Udp.Client.LocalEndPoint).Port;
            NetLog.Event($"Steam relay: joining Steam user {host} through local port {port}");
            return port;
        }

        public void Tick()
        {
            float now = clock();
            int port = serverPort();
            int budget = 2000;
            while (budget-- > 0 && transport.Read(buffer, out int size, out ulong from))
            {
                if (size == 0)
                {
                    continue;
                }
                Link link;
                if (guest != null && from == guest.Peer)
                {
                    link = guest;
                }
                else if (!hostLinks.TryGetValue(from, out link))
                {
                    if (port == 0)
                    {
                        continue;
                    }
                    link = new Link { Peer = from, Udp = Open(), Game = new IPEndPoint(IPAddress.Loopback, port), LastHeard = now };
                    hostLinks[from] = link;
                    NetLog.Event($"Steam relay: Steam user {from} connected; passing their packets to this server (local port {((IPEndPoint)link.Udp.Client.LocalEndPoint).Port})");
                }
                if (link == guest && link.FromPeer == 0)
                {
                    NetLog.Event(link.Game != null
                        ? $"Steam relay: first answer from Steam user {from} ({size} bytes); handing it to this game at {link.Game}"
                        : $"Steam relay: first answer from Steam user {from} ({size} bytes) arrived before this game sent anything; dropped");
                }
                link.LastHeard = now;
                link.FromPeer += size;
                if (link.Game != null)
                {
                    try
                    {
                        link.Udp.Send(buffer, size, link.Game);
                    }
                    catch (SocketException)
                    {
                        // The game's socket is gone; the idle check closes the link.
                    }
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
            if (hostLinks.Count > 0)
            {
                List<ulong> idle = null;
                foreach (var link in hostLinks.Values)
                {
                    Pump(link, learnGame: false);
                    if (port == 0 || now - link.LastHeard > IdleSeconds)
                    {
                        (idle = idle ?? new List<ulong>()).Add(link.Peer);
                    }
                }
                if (idle != null)
                {
                    foreach (ulong id in idle)
                    {
                        Close(hostLinks[id], port != 0 ? $"nothing for {IdleSeconds:0} s" : "hosting ended");
                        hostLinks.Remove(id);
                    }
                }
            }
        }

        public void StopGuest(string why)
        {
            if (guest == null)
            {
                return;
            }
            Close(guest, why);
            guest = null;
        }

        public void StopAll(string why)
        {
            StopGuest(why);
            foreach (var link in hostLinks.Values)
            {
                Close(link, why);
            }
            hostLinks.Clear();
        }

        // Local game -> peer.
        private void Pump(Link link, bool learnGame)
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
                link.ToPeer += data.Length;
                if (!transport.Send(link.Peer, data, data.Length, data.Length > UnreliableMax) && !link.SendFailLogged)
                {
                    link.SendFailLogged = true;
                    NetLog.Event($"Steam relay: Steam refused to send {data.Length} bytes to Steam user {link.Peer}");
                }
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

        private void Close(Link link, string why)
        {
            NetLog.Event($"Steam relay: closed the link with Steam user {link.Peer} ({why}); sent {Bytes(link.ToPeer)}, received {Bytes(link.FromPeer)}");
            try
            {
                link.Udp.Close();
            }
            catch (Exception)
            {
                // Already closed.
            }
            transport.Close(link.Peer);
        }

        private static string Bytes(long n) => n < 10 * 1024 ? $"{n} bytes" : $"{n / 1024} KB";
    }
}
