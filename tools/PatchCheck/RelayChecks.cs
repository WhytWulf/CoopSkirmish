using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using BattleTech;
using BattleTech.Common.Events.Types;
using BattleTech.Common.Models;
using BattleTech.Network;
using BattleTech.Network.Client;
using BattleTech.Network.Models;
using CoopSkirmish;
using Harmony;

// End-to-end check of a Steam-relay join, without Steam or Unity: the game's own Lidgren server
// and client sockets and its ConnectionController, joined through two RelayCores over a fake
// peer-to-peer link with delay and loss. Uses the same code paths as the game: discovery answer
// -> ServerDiscovered, Ping/Pong, Connect with the handshake hail, approval with a response hail,
// then game data both ways (with fragmented large messages).
internal static class RelayChecks
{
    private const ulong GuestId = 1001;
    private const ulong HostId = 2002;
    private static int failures;

    // --- fake peer-to-peer network ---------------------------------------------------------------

    private sealed class FakeLink
    {
        public int DelayMs;
        public double UnreliableLoss;
        public int DropNextUnreliableFromGuest;
        private readonly Random random = new Random(12345);
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly List<Tuple<long, ulong, ulong, byte[]>> inFlight = new List<Tuple<long, ulong, ulong, byte[]>>();
        public int Dropped;

        public void Send(ulong from, ulong to, byte[] data, int length, bool reliable)
        {
            if (!reliable)
            {
                if (from == GuestId && DropNextUnreliableFromGuest > 0)
                {
                    DropNextUnreliableFromGuest--;
                    Dropped++;
                    return;
                }
                if (random.NextDouble() < UnreliableLoss)
                {
                    Dropped++;
                    return;
                }
            }
            var copy = new byte[length];
            Buffer.BlockCopy(data, 0, copy, 0, length);
            lock (inFlight)
            {
                inFlight.Add(Tuple.Create(clock.ElapsedMilliseconds + DelayMs, from, to, copy));
            }
        }

        public Tuple<ulong, byte[]> Receive(ulong me)
        {
            lock (inFlight)
            {
                long now = clock.ElapsedMilliseconds;
                for (int i = 0; i < inFlight.Count; i++)
                {
                    var p = inFlight[i];
                    if (p.Item3 == me && p.Item1 <= now)
                    {
                        inFlight.RemoveAt(i);
                        return Tuple.Create(p.Item2, p.Item4);
                    }
                }
            }
            return null;
        }
    }

    private sealed class FakeTransport : IRelayTransport
    {
        private readonly FakeLink link;
        private readonly ulong me;

        public FakeTransport(FakeLink link, ulong me)
        {
            this.link = link;
            this.me = me;
        }

        public bool Read(byte[] buffer, out int size, out ulong from)
        {
            var packet = link.Receive(me);
            size = 0;
            from = 0;
            if (packet == null)
            {
                return false;
            }
            from = packet.Item1;
            Buffer.BlockCopy(packet.Item2, 0, buffer, 0, packet.Item2.Length);
            size = packet.Item2.Length;
            return true;
        }

        public bool Send(ulong to, byte[] data, int length, bool reliable)
        {
            link.Send(me, to, data, length, reliable);
            return true;
        }

        public void Close(ulong with)
        {
        }
    }

    // --- game-side stand-ins ---------------------------------------------------------------------

    private sealed class Accepting : IAuthenticationHandler
    {
        public int Requests;
        public string LastHandle;

        public ConnectionHandshakeResponse HandleApprovalRequest(ConnectionHandshake handshake, ISocketEndpoint socket, SocketConnection connection)
        {
            Requests++;
            LastHandle = handshake.PlayerHandle;
            return new ConnectionHandshakeResponse { IsAccepted = true, PlayerSlot = 2, IsHost = false, ClientToken = "client-token" };
        }
    }

    // Records game data the controller hands on, in order.
    private sealed class RecordingProcessor : NetworkMessageProcessor
    {
        public readonly List<byte[]> Received = new List<byte[]>();

        public RecordingProcessor(NetworkMessageResolver resolver) : base(resolver)
        {
        }

        public override void ProcessMessage(SocketConnection sender, SocketMessage socketMessage)
        {
            Received.Add(socketMessage.Payload);
        }
    }

    // MessageCenter's constructor makes a Unity GameObject (its watcher), which cannot run offline.
    // Build it without the constructor and give it the subscriber table the constructor would.
    private static MessageCenter NewMessageCenter()
    {
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(MessageCenter).TypeHandle);
        var center = (MessageCenter)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(MessageCenter));
        foreach (var field in typeof(MessageCenter).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
        {
            if (field.FieldType.IsGenericType && field.FieldType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                field.SetValue(center, Activator.CreateInstance(field.FieldType));
            }
        }
        return center;
    }

    // ThreadUtility.Synchronize queues callbacks for a Unity Update; run them here instead.
    private static void DrainThreadUtility()
    {
        var field = typeof(ThreadUtility).GetField("_callbacks", BindingFlags.NonPublic | BindingFlags.Static);
        var queue = (IEnumerable)field.GetValue(null);
        lock (queue)
        {
            var type = queue.GetType();
            while ((int)type.GetProperty("Count").GetValue(queue) > 0)
            {
                object item = type.GetMethod("Peek").Invoke(queue, null);
                var condition = (Func<bool>)item.GetType().GetProperty("Condition").GetValue(item);
                if (condition != null && !condition())
                {
                    return;
                }
                type.GetMethod("Dequeue").Invoke(queue, null);
                ((Action)item.GetType().GetProperty("Callback").GetValue(item))();
            }
        }
    }

    private static int FreeUdpPort()
    {
        using (var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            return ((IPEndPoint)udp.Client.LocalEndPoint).Port;
        }
    }

    // --- one scenario ----------------------------------------------------------------------------

    private sealed class World
    {
        public FakeLink Link = new FakeLink();
        public RelayCore GuestRelay;
        public RelayCore HostRelay;
        public LidgrenEndpoint Server;
        public LidgrenEndpoint Client;
        public ConnectionController Controller;
        public DirectConnectionStrategy Direct;
        public OnlineDirectConnectionStrategy OnlineDirect;
        public RecordingProcessor Processor;
        public MessageCenter ClientCenter;
        public Accepting Auth = new Accepting();
        public NetworkGameInfo Lobby;
        public int GuestPort;
        public readonly List<NetworkGameInfo> Discovered = new List<NetworkGameInfo>();
        public readonly List<NetworkEventType> ClientEvents = new List<NetworkEventType>();
        public readonly List<byte[]> ServerReceived = new List<byte[]>();
        public SocketConnection ServerSide;
        public readonly Stopwatch Clock = Stopwatch.StartNew();

        public float Now => (float)Clock.Elapsed.TotalSeconds;

        public void Frame()
        {
            GuestRelay.Tick();
            HostRelay.Tick();
            for (int i = 0; i < 64; i++)
            {
                var message = Server.ReadMessage();
                if (message == null)
                {
                    continue;
                }
                if (message.MessageType == SocketMessageType.DiscoveryRequest)
                {
                    Server.SendDiscoveryResponse(message.SourceEndpoint, Lobby);
                }
                else if (message.MessageType == SocketMessageType.Data)
                {
                    ServerReceived.Add(message.Payload);
                }
            }
            Controller.Update(1f / 60f);
            ClientNetwork.TickPing(Now);
            DrainThreadUtility();
            Thread.Sleep(16);
        }

        public bool RunUntil(Func<bool> done, float seconds)
        {
            float end = Now + seconds;
            while (Now < end)
            {
                Frame();
                if (done())
                {
                    return true;
                }
            }
            return false;
        }

        public void Dispose()
        {
            try { GuestRelay.StopAll("test over"); } catch (Exception) { }
            try { HostRelay.StopAll("test over"); } catch (Exception) { }
            try { Server.ObliterateConnections(); Server.Shutdown(); } catch (Exception) { }
            try { Client.Shutdown(); } catch (Exception) { }
        }
    }

    private static World Build(int delayMs)
    {
        var w = new World();
        w.Link.DelayMs = delayMs;
        int serverPort = FreeUdpPort();
        w.GuestRelay = new RelayCore(new FakeTransport(w.Link, GuestId), () => w.Now, () => 0);
        w.HostRelay = new RelayCore(new FakeTransport(w.Link, HostId), () => w.Now, () => serverPort);

        var serverCenter = NewMessageCenter();
        w.Server = new LidgrenEndpoint(new ConnectionPool(), serverCenter, acceptingConnections: true, port: serverPort);
        ConnectionWatch.Configure(w.Server); // the mod's LidgrenEndpoint constructor postfix (60 s timeout)
        w.Server.SetAuthenticationHandler(w.Auth);
        w.Server.Start();
        serverCenter.AddSubscriber(MessageCenterMessageType.NetworkEvent, m =>
        {
            var e = (NetworkEventMessage)m;
            if (e.EventType == NetworkEventType.ClientConnected)
            {
                w.ServerSide = e.Connection;
            }
        });

        w.ClientCenter = NewMessageCenter();
        w.Client = new LidgrenEndpoint(new ConnectionPool(), w.ClientCenter);
        ConnectionWatch.Configure(w.Client);
        w.Client.Start();
        var resolver = new NetworkMessageResolver();
        w.Processor = new RecordingProcessor(resolver);
        w.Direct = new DirectConnectionStrategy(w.Client, resolver);
        w.OnlineDirect = new OnlineDirectConnectionStrategy(w.Client, resolver);
        w.Controller = new ConnectionController(w.ClientCenter, w.Processor, new IConnectionStrategy[] { w.Direct, w.OnlineDirect });
        // The shipped settings (DebugSettings: directStrategy and onlineDirectStrategy false).
        w.Controller.DisableConnectionStrategy(ClientNetwork.Direct);
        w.Controller.DisableConnectionStrategy(ClientNetwork.OnlineDirect);
        w.ClientCenter.AddSubscriber(MessageCenterMessageType.ServerDiscovered, m => w.Discovered.Add((NetworkGameInfo)((ServerDiscoveredMessage)m).GameInfo));
        w.ClientCenter.AddSubscriber(MessageCenterMessageType.NetworkEvent, m => w.ClientEvents.Add(((NetworkEventMessage)m).EventType));

        w.Lobby = new NetworkGameInfo
        {
            Name = "Relay test",
            HostPlayerName = "host",
            HostPlayerId = "steam_2002",
            PlayerCount = 1,
            MaxPlayerCount = 4,
            LocalAddresses = new[] { "192.168.1.15" },
            Port = (ushort)serverPort,
            LobbyId = BTLobbyID.CreateLocal("server-token", "steam_2002"),
            ServerVersion = "1.9.1",
        };
        w.GuestPort = w.GuestRelay.StartGuest(HostId);
        return w;
    }

    private static void Expect(bool ok, string what)
    {
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
        if (!ok)
        {
            failures++;
        }
    }

    private static IPEndPoint Relay(World w) => new IPEndPoint(IPAddress.Loopback, w.GuestPort);

    private static bool Discover(World w, float seconds)
    {
        w.Client.GetNetPeer().DiscoverKnownPeer(Relay(w));
        return w.RunUntil(() => w.Discovered.Count > 0, seconds);
    }

    // Connect the way DirectConnectionStrategy.InitiateConnection does, minus the player profile.
    private static bool Connect(World w, float seconds, out float took)
    {
        var info = w.Discovered.Last();
        info.LocalAddresses = new[] { "127.0.0.1" };
        info.Port = (ushort)w.GuestPort;
        var handshake = new ConnectionHandshake
        {
            ServerToken = info.LobbyId.ServerToken,
            PlayerHandle = "guest",
            PlayerID = "steam_1001",
            HeraldryJson = "{\"heraldry\":\"" + new string('h', 900) + "\"}",
            MPUnlockJson = "",
            Version = "1.9.1",
            CRC = "crc",
        };
        string hail = null;
        float start = w.Now;
        var connection = w.Client.Connect(Relay(w), info, handshake, data => hail = Convert.ToBase64String(data));
        // Connect sends the Ping; the mod's Ping postfix runs right after it in the game.
        CoopSkirmish.Patches.LidgrenEndpoint_Ping_HandshakePatch.Postfix(w.Client, Relay(w));
        Traverse.Create(w.Direct).Field("_serverConnection").SetValue(connection);
        Traverse.Create(w.Controller).Field("_activeStrategy").SetValue(w.Direct);
        bool ok = w.RunUntil(() => w.ClientEvents.Contains(NetworkEventType.Connected) && w.ServerSide != null, seconds);
        took = w.Now - start;
        Expect(hail != null, "the host's approval hail reached the guest");
        return ok;
    }

    private static byte[] Payload(int index, int size)
    {
        var data = new byte[size];
        new Random(index).NextBytes(data);
        data[0] = (byte)index;
        data[1] = (byte)(index >> 8);
        return data;
    }

    private static int Sizes(int i) => i % 25 == 7 ? 30000 : i % 10 == 3 ? 3000 : 40 + (i * 37) % 900;

    private static void Exchange(World w, int count, out int toGuest, out int toHost)
    {
        for (int i = 0; i < count; i++)
        {
            w.Server.SendMessage(w.ServerSide, Payload(i, Sizes(i)));
            w.Client.SendMessage(w.Direct.GetServerConnectionForTest(), Payload(i, Sizes(i)));
        }
        // Until all arrived, or nothing new for 4 s.
        int seen = -1;
        float lastProgress = w.Now;
        w.RunUntil(() =>
        {
            int now = w.Processor.Received.Count + w.ServerReceived.Count;
            if (now != seen)
            {
                seen = now;
                lastProgress = w.Now;
            }
            return now >= 2 * count || w.Now - lastProgress > 4f;
        }, 40f);
        toGuest = Matches(w.Processor.Received, count);
        toHost = Matches(w.ServerReceived, count);
    }

    // How many arrived intact and in order.
    private static int Matches(List<byte[]> received, int count)
    {
        int good = 0;
        for (int i = 0; i < Math.Min(count, received.Count); i++)
        {
            if (received[i].SequenceEqual(Payload(i, Sizes(i))))
            {
                good++;
            }
        }
        return good;
    }

    private static SocketConnection GetServerConnectionForTest(this DirectConnectionStrategy strategy) =>
        Traverse.Create(strategy).Field("_serverConnection").GetValue<SocketConnection>();

    public static int Run()
    {
        Console.WriteLine("relay checks: start");
        // Offline: HBS logging must not call into Unity's console.
        HBS.Logging.Logger.IsUnityApplication = false;

        Console.WriteLine("Relay check 1: shipped strategies (Direct off), as a guest saw it before the fix");
        var w = Build(delayMs: 60);
        try
        {
            bool answered = Discover(w, 4f);
            Expect(!answered, "with Direct off, nothing reads the lobby answer (the bug reproduced)");
        }
        finally
        {
            w.Dispose();
        }

        Console.WriteLine("Relay check 2: Direct and Online Direct both on (the mod before the fix): game data split between them");
        w = Build(delayMs: 60);
        try
        {
            w.Controller.EnableConnectionStrategy(ClientNetwork.Direct);
            w.Controller.EnableConnectionStrategy(ClientNetwork.OnlineDirect);
            Expect(Discover(w, 6f), "lobby answer arrives");
            Expect(Connect(w, 12f, out _), "connected");
            Exchange(w, 60, out int toGuest, out int toHost);
            Console.WriteLine($"         guest's game got {w.Processor.Received.Count}/60 messages, {toGuest} in their place (host got {toHost}/60)");
            Expect(toGuest < 60, "messages taken by Online Direct never reach the game (the bug reproduced)");
        }
        finally
        {
            w.Dispose();
        }

        foreach (int delay in new[] { 60, 150, 300 })
        {
            Console.WriteLine($"Relay check: fixed client, {delay} ms each way, 3% loss on unreliable sends, first Ping lost");
            w = Build(delayMs: delay);
            try
            {
                ClientNetwork.Prepare(w.Controller);
                Expect(w.Controller.IsStrategyActive(w.Direct) && !w.Controller.IsStrategyActive(w.OnlineDirect), "Prepare: Direct on, Online Direct off");
                Expect(Discover(w, 8f), "lobby answer arrives through the relay as ServerDiscovered");
                var info = w.Discovered.LastOrDefault();
                Expect(info?.LobbyId?.ServerToken == "server-token", "server token read from the answer");
                w.Link.DropNextUnreliableFromGuest = 1;
                bool connected = Connect(w, 15f, out float took);
                Expect(connected, $"connected after a lost Ping ({took:0.00} s; the game's own 1 s limit {(took > 1f ? "would have failed" : "would have held")})");
                Expect(w.Auth.Requests == 1 && w.Auth.LastHandle == "guest", "the host approved exactly one join, with the guest's handshake");
                if (connected)
                {
                    w.Link.UnreliableLoss = 0.03;
                    Exchange(w, 100, out int toGuest, out int toHost);
                    Expect(toGuest == 100, $"host -> guest: {toGuest}/100 game messages intact and in order (some 30 KB)");
                    Expect(toHost == 100, $"guest -> host: {toHost}/100 game messages intact and in order");
                    Console.WriteLine($"         fake link dropped {w.Link.Dropped} packets; Lidgren resent them");
                }
            }
            finally
            {
                w.Dispose();
            }
        }

        Console.WriteLine("Relay check: a finished connection shut the client socket; Ready restarts it");
        w = Build(delayMs: 30);
        try
        {
            w.Client.Shutdown();
            var network = (NetworkGameInstance)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(NetworkGameInstance));
            Traverse.Create(network).Property("ClientSocket").SetValue(w.Client);
            Traverse.Create(network).Property("ConnectionController").SetValue(w.Controller);
            Expect(w.Client.GetNetPeer() == null, "socket shut down");
            Expect(ClientNetwork.Ready(network) != null && w.Client.GetNetPeer() != null, "Ready started it again");
            Expect(Discover(w, 6f), "and a lobby answer arrives on the restarted socket");
        }
        finally
        {
            w.Dispose();
        }

        return failures;
    }
}
