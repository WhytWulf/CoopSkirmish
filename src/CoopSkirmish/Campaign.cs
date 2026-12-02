using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech;
using BattleTech.Network.Models.Messages;
using BattleTech.Network.Server;
using Newtonsoft.Json;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>What the host sends guests about the campaign (spec/21): where the group is and what's on offer.</summary>
    internal sealed class CampaignState
    {
        public bool On;
        public string SystemId;
        public int Period;
        public List<CampaignContract> Board = new List<CampaignContract>();
        public string ChosenId;
        public string Host;

        public CampaignContract Chosen => ChosenId == null ? null : Board.FirstOrDefault(c => c.Id == ChosenId);
    }

    /// <summary>
    /// The co-op campaign (spec/21). The host's company decides where the group is; it travels,
    /// waits and picks the contract. Every other company follows it (paying its own way) and
    /// negotiates its own terms.
    /// </summary>
    internal static class Campaign
    {
        private const string Marker = "​coop-campaign:";
        private const float ResendSeconds = 10f;

        private static CampaignState hostState;
        private static string lastSent;
        private static int lastSessions;
        private static float sentAt;

        /// <summary>The host's campaign as this guest last heard it.</summary>
        public static CampaignState Remote { get; private set; }

        /// <summary>This player's terms for the chosen contract.</summary>
        public static ContractTerms Terms { get; private set; }

        /// <summary>A line about the last automatic trip, for the lobby notes.</summary>
        public static string LastTrip { get; private set; }

        public static bool IsHost => Net.IsAiAuthority;

        /// <summary>Campaign mode as this machine sees it: the host's own setting, or what the host said.</summary>
        public static bool On => IsHost ? CoopSettings.Enabled && CoopSettings.Campaign : Remote?.On ?? false;

        /// <summary>The state everyone works from: the host's own, or the one it sent.</summary>
        public static CampaignState State => IsHost ? HostState() : Remote;

        public static CampaignContract Chosen => On ? State?.Chosen : null;

        /// <summary>Host: the group's state, regenerating the board when the system, period or difficulty changed.</summary>
        private static CampaignState HostState()
        {
            var company = CompanySession.Active;
            string system = company?.SystemId;
            int period = ContractBoard.Period(company?.Day ?? 0);
            if (hostState == null || hostState.SystemId != system || hostState.Period != period || hostState.On != On || boardDifficulty != CoopSettings.Difficulty)
            {
                string chosen = hostState?.ChosenId;
                hostState = new CampaignState
                {
                    On = On,
                    SystemId = system,
                    Period = period,
                    Host = company?.Name,
                    Board = system == null || !On ? new List<CampaignContract>() : CampaignCatalog.Board(system, period, CoopSettings.Difficulty, company)
                };
                boardDifficulty = CoopSettings.Difficulty;
                hostState.ChosenId = hostState.Board.Any(c => c.Id == chosen) ? chosen : null;
                SyncTerms();
            }
            return hostState;
        }

        private static Difficulty boardDifficulty;

        /// <summary>Host: place the company for free (its first campaign).</summary>
        public static void Place(string systemId)
        {
            var company = CompanySession.Active;
            if (company == null || company.SystemId != null || CampaignCatalog.Map.Get(systemId) == null)
            {
                return;
            }
            company.SystemId = systemId;
            company.Note($"The company sets up at {CampaignCatalog.Map.Get(systemId).Name}");
            CompanySession.Save();
        }

        /// <summary>Travel, passing the days and paying the jumps. Returns an error, or null.</summary>
        public static string Travel(Company company, string systemId)
        {
            var map = CampaignCatalog.Map;
            if (company == null)
            {
                return "No company.";
            }
            if (company.Deployed != null)
            {
                return "The company is deployed.";
            }
            var route = map.Route(company.SystemId, systemId);
            if (route == null)
            {
                return "No route.";
            }
            if (route.Jumps == 0)
            {
                return null;
            }
            company.Funds -= route.Cost;
            CompanySession.PassDays(company, route.Days);
            company.SystemId = systemId;
            string line = $"Travelled to {route.Systems.Last().Name}: {route.Jumps} jump(s), {route.Days} days, {route.Cost:N0} C-bills";
            company.Note(line);
            CompanySession.Save();
            LastTrip = $"{line}; now day {company.Day}, {company.Funds:N0} C-bills";
            Log.Info($"Campaign: {company.Name}: {LastTrip}");
            return null;
        }

        /// <summary>Host: choose (or clear) the contract the group will play.</summary>
        public static void Choose(string contractId)
        {
            var state = HostState();
            state.ChosenId = state.Board.Any(c => c.Id == contractId) ? contractId : null;
            SyncTerms();
            lastSent = null;
        }

        /// <summary>Keep this player's terms on the chosen contract, defaulting when it changes.</summary>
        private static void SyncTerms()
        {
            var chosen = Chosen;
            if (chosen == null)
            {
                Terms = null;
            }
            else if (Terms == null || Terms.ContractId != chosen.Id)
            {
                Terms = ContractTerms.For(chosen);
                Terms.Title = Title(chosen);
            }
        }

        public static string Title(CampaignContract contract) =>
            $"{CampaignMissions.Labels[(int)contract.Mission]} for {CampaignCatalog.FactionName(contract.Employer)} vs {CampaignCatalog.FactionName(contract.Target)}";

        /// <summary>When a mission's lance is deployed: remember what this player agreed.</summary>
        public static void OnDeploy(Company company)
        {
            SyncTerms();
            company.Contract = On && Terms != null ? Terms : null;
        }

        /// <summary>Host, every frame in the lobby: send the state when it changed, a player joined, or every few seconds.</summary>
        public static void Tick()
        {
            if (!IsHost || !Net.IsNetworkGame)
            {
                return;
            }
            var sessions = ServerSessions.PlayerSessions(UnityGameInstance.BattleTechGame?.NetworkGameInstance?.GameServer as BattleTechServerInstance);
            if (sessions == null)
            {
                return;
            }
            string json = JsonConvert.SerializeObject(HostState());
            if (json == lastSent && sessions.Length == lastSessions && Time.unscaledTime - sentAt < ResendSeconds)
            {
                return;
            }
            lastSent = json;
            lastSessions = sessions.Length;
            sentAt = Time.unscaledTime;
            foreach (var session in sessions)
            {
                try
                {
                    session.SendMessage(new ChatNetworkMessage { SenderName = string.Empty, Message = Marker + json, TimeStamp = DateTime.UtcNow.Ticks });
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
            }
        }

        /// <summary>Guests: take a campaign message out of the chat. True when it was one.</summary>
        public static bool Receive(string message)
        {
            if (message == null || !message.StartsWith(Marker, StringComparison.Ordinal))
            {
                return false;
            }
            if (IsHost)
            {
                return true;
            }
            try
            {
                var state = JsonConvert.DeserializeObject<CampaignState>(message.Substring(Marker.Length));
                if (state == null)
                {
                    return true;
                }
                bool news = Remote == null || Remote.SystemId != state.SystemId || Remote.ChosenId != state.ChosenId || Remote.On != state.On;
                Remote = state;
                SyncTerms();
                if (news)
                {
                    Log.Info($"Campaign: host at {state.SystemId}, {state.Board.Count} contracts, chosen {state.ChosenId ?? "none"}");
                }
                Follow();
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            return true;
        }

        /// <summary>Guests: bring the company to the host's system (free the first time).</summary>
        private static void Follow()
        {
            var company = CompanySession.Active;
            string target = Remote?.SystemId;
            if (!On || company == null || target == null || company.SystemId == target || company.Deployed != null || CampaignCatalog.Map.Get(target) == null)
            {
                return;
            }
            if (company.SystemId == null || CampaignCatalog.Map.Get(company.SystemId) == null)
            {
                company.SystemId = target;
                company.Note($"The company joins the host at {CampaignCatalog.Map.Get(target).Name}");
                CompanySession.Save();
                LastTrip = $"Joined the host at {CampaignCatalog.Map.Get(target).Name}";
                return;
            }
            string error = Travel(company, target);
            if (error != null)
            {
                Log.Info($"Campaign: could not follow the host: {error}");
            }
        }

        /// <summary>Leaving the lobby: forget what the host said.</summary>
        public static void Reset()
        {
            Remote = null;
            lastSent = null;
            LastTrip = null;
        }
    }
}
