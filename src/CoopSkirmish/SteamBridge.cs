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
        }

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
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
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
            for (int i = 0; i < count; i++)
            {
                var id = Steamworks.SteamFriends.GetFriendByIndex(i, flags);
                if (Steamworks.SteamFriends.GetFriendPersonaState(id) == Steamworks.EPersonaState.k_EPersonaStateOffline)
                {
                    continue;
                }
                list.Add(new Friend { Id = id.m_SteamID, Name = Steamworks.SteamFriends.GetFriendPersonaName(id) });
            }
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
