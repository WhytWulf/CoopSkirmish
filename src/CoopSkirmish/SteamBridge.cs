using System;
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

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadInitialized() => BattleTech.SteamManager.Initialized;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadSteamId() => Steamworks.SteamUser.GetSteamID().m_SteamID.ToString();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadPersonaName() => Steamworks.SteamFriends.GetPersonaName();
    }
}
