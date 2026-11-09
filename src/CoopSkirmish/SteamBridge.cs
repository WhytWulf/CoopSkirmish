using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace CoopSkirmish
{
    /// <summary>
    /// Every call into Steam goes through here (spec/18 decision 1). Each touches Steamworks in
    /// its own non-inlined method inside a try, so a non-Steam game (GOG, Epic) never fails: the
    /// call just reports "no Steam".
    /// </summary>
    internal static class SteamBridge
    {
        private static bool? available;

        public static bool Available
        {
            get
            {
                if (!available.HasValue)
                {
                    try
                    {
                        available = ReadInitialized();
                    }
                    catch (Exception)
                    {
                        available = false;
                    }
                    // Steam may still be starting; only a positive answer is final.
                    if (available == false)
                    {
                        bool result = false;
                        available = null;
                        return result;
                    }
                }
                return available.Value;
            }
        }

        /// <summary>The player's Steam ID as text, or null without Steam.</summary>
        public static string SteamId()
        {
            if (!Available)
            {
                return null;
            }
            try
            {
                return ReadSteamId();
            }
            catch (Exception ex)
            {
                Log.Error("Steam ID: " + ex.Message);
                return null;
            }
        }

        /// <summary>The player's Steam name, or null without Steam.</summary>
        public static string PersonaName()
        {
            if (!Available)
            {
                return null;
            }
            try
            {
                string name = ReadPersonaName();
                return string.IsNullOrEmpty(name) ? null : name;
            }
            catch (Exception ex)
            {
                Log.Error("Steam name: " + ex.Message);
                return null;
            }
        }

        internal sealed class Friend
        {
            public ulong Id;
            public string Name;
            public bool InGame;
        }

        /// <summary>Counts from the last friends read: all friends, online, in BattleTech.</summary>
        public static string FriendCounts { get; private set; } = "";

        /// <summary>Advertise a join string (rich presence "connect"), or clear it with null.</summary>
        public static bool SetConnect(string connect)
        {
            if (!Available)
            {
                return false;
            }
            try
            {
                return WriteConnect(connect);
            }
            catch (Exception ex)
            {
                Log.Error("Steam rich presence: " + ex.Message);
                return false;
            }
        }

        /// <summary>Calls back with the connect string when the player accepts an invite or picks Join Game.</summary>
        public static bool ListenForJoins(Action<string> onJoin)
        {
            if (!Available)
            {
                return false;
            }
            try
            {
                Listen(onJoin);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("Steam join requests: " + ex.Message);
                return false;
            }
        }

        /// <summary>Steam friends who are online, by name.</summary>
        public static List<Friend> OnlineFriends()
        {
            var list = new List<Friend>();
            if (!Available)
            {
                return list;
            }
            try
            {
                ReadFriends(list);
            }
            catch (Exception ex)
            {
                Log.Error("Steam friends: " + ex.Message);
            }
            // Friends in BattleTech first, then by name.
            list.Sort((a, b) => a.InGame != b.InGame ? (a.InGame ? -1 : 1) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return list;
        }

        public static bool Invite(ulong friend, string connect)
        {
            if (!Available)
            {
                return false;
            }
            try
            {
                return SendInvite(friend, connect);
            }
            catch (Exception ex)
            {
                Log.Error("Steam invite: " + ex.Message);
                return false;
            }
        }

        // ---- Peer-to-peer packets through Steam (relayed by Valve when no direct path) ----

        public const int P2PChannel = 7;
        private static object p2pRequestCallback;
        private static object p2pFailCallback;
        private static bool p2pFailed;

        /// <summary>Turns on relaying and the session callbacks, once.</summary>
        public static bool P2PReady(Action<ulong> onRequest, Action<ulong, int> onFail)
        {
            if (!Available || p2pFailed)
            {
                return false;
            }
            if (p2pRequestCallback != null)
            {
                return true;
            }
            try
            {
                StartP2P(onRequest, onFail);
                return true;
            }
            catch (Exception ex)
            {
                p2pFailed = true;
                Log.Error("Steam networking: " + ex.Message);
                return false;
            }
        }

        /// <summary>The next packet on the co-op channel; false when none is waiting.</summary>
        public static bool P2PRead(byte[] buffer, out int size, out ulong from)
        {
            size = 0;
            from = 0;
            try
            {
                return ReadPacket(buffer, out size, out from);
            }
            catch (Exception ex)
            {
                Log.Error("Steam networking read: " + ex.Message);
                return false;
            }
        }

        public static bool P2PSend(ulong to, byte[] data, int length, bool reliable)
        {
            try
            {
                return SendPacket(to, data, length, reliable);
            }
            catch (Exception ex)
            {
                Log.Error("Steam networking send: " + ex.Message);
                return false;
            }
        }

        public static void P2PAccept(ulong from)
        {
            try
            {
                AcceptSession(from);
            }
            catch (Exception ex)
            {
                Log.Error("Steam networking accept: " + ex.Message);
            }
        }

        public static void P2PClose(ulong with)
        {
            try
            {
                CloseSession(with);
            }
            catch (Exception ex)
            {
                Log.Error("Steam networking close: " + ex.Message);
            }
        }

        /// <summary>A friend's rich presence value for this game, or null.</summary>
        public static string FriendPresence(ulong friend, string key)
        {
            if (!Available)
            {
                return null;
            }
            try
            {
                return ReadFriendPresence(friend, key);
            }
            catch (Exception ex)
            {
                Log.Error("Steam friend presence: " + ex.Message);
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void StartP2P(Action<ulong> onRequest, Action<ulong, int> onFail)
        {
            Steamworks.SteamNetworking.AllowP2PPacketRelay(true);
            p2pRequestCallback = Steamworks.Callback<Steamworks.P2PSessionRequest_t>.Create(r => onRequest(r.m_steamIDRemote.m_SteamID));
            p2pFailCallback = Steamworks.Callback<Steamworks.P2PSessionConnectFail_t>.Create(f => onFail(f.m_steamIDRemote.m_SteamID, f.m_eP2PSessionError));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadPacket(byte[] buffer, out int size, out ulong from)
        {
            size = 0;
            from = 0;
            if (!Steamworks.SteamNetworking.IsP2PPacketAvailable(out uint waiting, P2PChannel))
            {
                return false;
            }
            var target = waiting <= buffer.Length ? buffer : new byte[waiting];
            if (!Steamworks.SteamNetworking.ReadP2PPacket(target, (uint)target.Length, out uint read, out var remote, P2PChannel))
            {
                return false;
            }
            from = remote.m_SteamID;
            // Too large for the relay's buffer: dropped (the game's packets are far smaller).
            size = target == buffer ? (int)read : 0;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SendPacket(ulong to, byte[] data, int length, bool reliable) =>
            Steamworks.SteamNetworking.SendP2PPacket(new Steamworks.CSteamID(to), data, (uint)length,
                reliable ? Steamworks.EP2PSend.k_EP2PSendReliable : Steamworks.EP2PSend.k_EP2PSendUnreliable, P2PChannel);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AcceptSession(ulong from) =>
            Steamworks.SteamNetworking.AcceptP2PSessionWithUser(new Steamworks.CSteamID(from));

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CloseSession(ulong with) =>
            Steamworks.SteamNetworking.CloseP2PSessionWithUser(new Steamworks.CSteamID(with));

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadFriendPresence(ulong friend, string key)
        {
            var id = new Steamworks.CSteamID(friend);
            string value = Steamworks.SteamFriends.GetFriendRichPresence(id, key);
            if (string.IsNullOrEmpty(value))
            {
                Steamworks.SteamFriends.RequestFriendRichPresence(id);
            }
            return value;
        }

        // Kept alive here: Steamworks drops callbacks that are garbage collected.
        private static object joinCallback;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool WriteConnect(string connect)
        {
            if (connect == null)
            {
                Steamworks.SteamFriends.ClearRichPresence();
                return true;
            }
            return Steamworks.SteamFriends.SetRichPresence("connect", connect);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Listen(Action<string> onJoin)
        {
            joinCallback = Steamworks.Callback<Steamworks.GameRichPresenceJoinRequested_t>.Create(request => onJoin(request.m_rgchConnect));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ReadFriends(List<Friend> list)
        {
            var flags = Steamworks.EFriendFlags.k_EFriendFlagImmediate;
            int count = Steamworks.SteamFriends.GetFriendCount(flags);
            uint app = Steamworks.SteamUtils.GetAppID().m_AppId;
            int inGame = 0;
            for (int i = 0; i < count; i++)
            {
                var id = Steamworks.SteamFriends.GetFriendByIndex(i, flags);
                bool playing = Steamworks.SteamFriends.GetFriendGamePlayed(id, out var game) && game.m_gameID.AppID().m_AppId == app;
                // Friends shown as offline (or invisible) are listed only while they are in BattleTech.
                if (!playing && Steamworks.SteamFriends.GetFriendPersonaState(id) == Steamworks.EPersonaState.k_EPersonaStateOffline)
                {
                    continue;
                }
                inGame += playing ? 1 : 0;
                list.Add(new Friend { Id = id.m_SteamID, Name = Steamworks.SteamFriends.GetFriendPersonaName(id), InGame = playing });
            }
            FriendCounts = $"{count} friends, {list.Count} online, {inGame} in BattleTech";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SendInvite(ulong friend, string connect) =>
            Steamworks.SteamFriends.InviteUserToGame(new Steamworks.CSteamID(friend), connect);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadInitialized() => BattleTech.SteamManager.Initialized;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadSteamId() => Steamworks.SteamUser.GetSteamID().m_SteamID.ToString();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadPersonaName() => Steamworks.SteamFriends.GetPersonaName();
    }
}
