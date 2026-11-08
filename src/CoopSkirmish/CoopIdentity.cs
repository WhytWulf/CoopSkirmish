using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BattleTech.Save;
using BattleTech.Save.Profiles;
using Harmony;
using Newtonsoft.Json;

namespace CoopSkirmish
{
    /// <summary>
    /// The player's multiplayer identity without HBS services (spec/18 decision 7): an in-memory
    /// Local profile, like the game's own LAN test path, so the menu gate, browser and
    /// matchmaking never call HBS. The real profile is restored on return to the main menu and
    /// profiles.dat is never written while this one is active.
    /// </summary>
    internal static class CoopIdentity
    {
        private class Stored
        {
            public string Id;
            public string Callsign;
            public List<Blocked> Blocked = new List<Blocked>();
        }

        private class Blocked
        {
            public string Id;
            public string Callsign;
        }

        private static string file;
        private static PlayerProfile original;
        private static PlayerProfile ours;

        public static void Init(string modDirectory)
        {
            file = Path.Combine(modDirectory, "identity.json");
        }

        public static bool Active(ProfileManager manager) => ours != null && manager?.ActiveSession == ours;

        public static void SignIn(ProfileManager manager)
        {
            if (manager == null || Active(manager))
            {
                return;
            }
            var stored = Load();
            string steamId = SteamBridge.SteamId();
            string steamName = SteamBridge.PersonaName();
            if (steamId == null && string.IsNullOrEmpty(stored.Id))
            {
                stored.Id = "coop_" + Guid.NewGuid().ToString("N");
            }
            string id = steamId != null ? "steam_" + steamId : stored.Id;
            string current = manager.ActiveSession?.Callsign;
            string callsign = steamName
                              ?? (!string.IsNullOrEmpty(stored.Callsign) ? stored.Callsign : null)
                              ?? (!string.IsNullOrEmpty(current) ? current : null)
                              ?? "Commander-" + id.Substring(id.Length - 4);

            original = manager.ActiveSession;
            ours = new PlayerProfile
            {
                ID = id,
                Callsign = callsign,
                Status = ProfileStatus.Online,
                ProfileType = ProfileType.Local
            };
            ours.SetProfileManager(manager);
            if (original != null)
            {
                // Keep the player's multiplayer colours and backer unlock.
                Traverse.Create(ours).Property("MultiplayerHeraldry").SetValue(original.MultiplayerHeraldry);
                Traverse.Create(ours).Property("BackerUnlock").SetValue(original.BackerUnlock);
            }
            var bans = Traverse.Create(ours).Field("banList").GetValue<List<PlayerBlockModel>>();
            foreach (var blocked in stored.Blocked)
            {
                bans?.Add(new PlayerBlockModel { PlayerId = blocked.Id, PlayerCallsign = blocked.Callsign });
            }
            Traverse.Create(manager).Field("activeSession").SetValue(ours);
            Save(stored);
            NetLog.Event($"Signed in for multiplayer as {callsign} ({id}){(steamId != null ? " from Steam" : "")}; HBS services are not used");
        }

        public static void SignOut(ProfileManager manager)
        {
            if (manager == null || !Active(manager))
            {
                return;
            }
            SaveBans(manager);
            Traverse.Create(manager).Field("activeSession").SetValue(original);
            ours = null;
            original = null;
        }

        /// <summary>Called instead of writing profiles.dat while the co-op identity is active.</summary>
        public static void SaveBans(ProfileManager manager)
        {
            if (!Active(manager))
            {
                return;
            }
            var stored = Load();
            stored.Blocked = ours.BanList.Select(b => new Blocked { Id = b.PlayerId, Callsign = b.PlayerCallsign }).ToList();
            Save(stored);
        }

        private static Stored Load()
        {
            try
            {
                if (file != null && File.Exists(file))
                {
                    return JsonConvert.DeserializeObject<Stored>(File.ReadAllText(file)) ?? new Stored();
                }
            }
            catch (Exception ex)
            {
                Log.Error("identity.json unreadable, starting fresh: " + ex.Message);
            }
            return new Stored();
        }

        private static void Save(Stored stored)
        {
            try
            {
                if (file != null)
                {
                    File.WriteAllText(file, JsonConvert.SerializeObject(stored, Formatting.Indented));
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }
}
