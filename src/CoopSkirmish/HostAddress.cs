using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Lidgren.Network;

namespace CoopSkirmish
{
    /// <summary>
    /// What a host tells guests (spec/18 decisions 2-4): asks the router to open the game port
    /// (UPnP), finds the public address (router first, then one lookup request), and builds the
    /// join code. Runs in the background when hosting starts.
    /// </summary>
    internal static class HostAddress
    {
        public const int Port = 16052;
        public const string LookupUrl = "http://api.ipify.org";
        private const string RuleName = "BattleTech co-op";

        public enum PortState
        {
            Unknown,
            Checking,
            Opened,
            RouterRefused,
            NoRouterSupport
        }

        private static readonly object Gate = new object();
        private static NetPeer serverPeer;
        private static Func<NetPeer> peerSource;
        private static int generation;

        public static volatile PortState Router = PortState.Unknown;
        public static volatile string PublicIp;
        public static volatile string PublicIpSource;
        public static volatile string LanIp;
        public static volatile bool Busy;

        public static string PublicAddress => PublicIp == null ? null : $"{PublicIp}:{Port}";

        public static string Code => PublicIp != null && IPAddress.TryParse(PublicIp, out var ip) ? JoinCode.Encode(ip, Port) : null;

        /// <summary>The hosting socket was created: let Lidgren talk to the router.</summary>
        public static void Configure(NetPeerConfiguration configuration)
        {
            configuration.EnableUPnP = true;
        }

        public static void Begin(Func<NetPeer> peer)
        {
            int run;
            lock (Gate)
            {
                peerSource = peer;
                serverPeer = null;
                run = ++generation;
                Router = PortState.Checking;
                PublicIp = null;
                PublicIpSource = null;
                LanIp = FindLanIp();
                Busy = true;
            }
            new Thread(() => Discover(run)) { IsBackground = true, Name = "CoopHostAddress" }.Start();
        }

        public static void End()
        {
            NetPeer peer;
            lock (Gate)
            {
                peer = serverPeer;
                serverPeer = null;
                generation++;
                Router = PortState.Unknown;
                PublicIp = null;
                Busy = false;
            }
            if (peer?.UPnP != null && peer.UPnP.Status == UPnPStatus.Available)
            {
                try
                {
                    peer.UPnP.DeleteForwardingRule(Port);
                    NetLog.Event("Hosting: asked the router to close UDP " + Port);
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
            }
        }

        private static void Discover(int run)
        {
            try
            {
                // The hosting socket starts just after the server is created.
                NetPeer peer = null;
                for (int i = 0; i < 50 && peer == null && run == generation; i++)
                {
                    peer = peerSource?.Invoke();
                    if (peer == null)
                    {
                        Thread.Sleep(100);
                    }
                }
                serverPeer = peer;
                var upnp = peer?.UPnP;
                // Lidgren looks for the router when the socket starts; give it a few seconds.
                for (int i = 0; i < 60 && upnp != null && upnp.Status == UPnPStatus.Discovering; i++)
                {
                    Thread.Sleep(100);
                }
                if (run != generation)
                {
                    return;
                }
                if (upnp == null || upnp.Status != UPnPStatus.Available)
                {
                    Router = PortState.NoRouterSupport;
                    NetLog.Event("Hosting: no router answered the automatic port request (UPnP). Forward UDP " + Port + " by hand, or let the other player host.");
                }
                else if (upnp.ForwardPort(Port, RuleName))
                {
                    Router = PortState.Opened;
                    NetLog.Event("Hosting: the router opened UDP " + Port + " automatically (UPnP)");
                }
                else
                {
                    Router = PortState.RouterRefused;
                    NetLog.Event("Hosting: the router refused to open UDP " + Port + ". Forward it by hand, or let the other player host.");
                }

                IPAddress external = null;
                if (upnp != null && upnp.Status == UPnPStatus.Available)
                {
                    try
                    {
                        external = upnp.GetExternalIP();
                    }
                    catch (Exception ex)
                    {
                        Log.Error("UPnP external address: " + ex.Message);
                    }
                }
                if (external != null && !IsPrivate(external))
                {
                    Set(run, external.ToString(), "router");
                }
                else
                {
                    string looked = Lookup();
                    if (looked != null)
                    {
                        Set(run, looked, "lookup");
                    }
                    else
                    {
                        NetLog.Event("Hosting: could not find this PC's internet address" + (external != null ? $" (the router reports {external}, a private address: it may be behind a second router or carrier-grade NAT)" : ""));
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            finally
            {
                if (run == generation)
                {
                    Busy = false;
                }
            }
        }

        private static void Set(int run, string ip, string source)
        {
            if (run != generation)
            {
                return;
            }
            PublicIp = ip;
            PublicIpSource = source;
            NetLog.Event($"Hosting: internet address {ip}:{Port} (from the {source}), join code {Code}, local network {LanIp}:{Port}");
        }

        private static string Lookup()
        {
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(LookupUrl);
                request.Timeout = 5000;
                request.ReadWriteTimeout = 5000;
                request.UserAgent = "CoopSkirmish";
                using (var response = request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                {
                    string text = reader.ReadToEnd().Trim();
                    return IPAddress.TryParse(text, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork ? ip.ToString() : null;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Public address lookup failed: " + ex.Message);
                return null;
            }
        }

        private static string FindLanIp()
        {
            try
            {
                return Dns.GetHostAddresses(Dns.GetHostName())
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))?.ToString();
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static bool IsPrivate(IPAddress address)
        {
            byte[] b = address.GetAddressBytes();
            return b.Length == 4 && (b[0] == 10 || b[0] == 127 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                                      || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127)
                                      || (b[0] == 169 && b[1] == 254));
        }
    }
}
