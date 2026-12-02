using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BattleTech;
using BattleTech.Network;
using BattleTech.Network.Server;
using Lidgren.Network;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// The "Waiting for X… Ns" banner during combat (spec/18 decision 9). Silence is read from
    /// Lidgren's per-connection timeout deadline, which moves forward whenever anything arrives:
    /// the host watches each guest, a guest watches the host. If a connection recovers within the
    /// 60 s timeout, play simply continues.
    /// </summary>
    internal sealed class ConnectionWatch : MonoBehaviour
    {
        public const float TimeoutSeconds = 60f;
        public const float ShowAfterSeconds = 4f;
        private const float ReferenceHeight = 1080f;

        private static readonly FieldInfo DeadlineField = typeof(NetConnection).GetField("m_timeoutDeadline", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly List<WeakReference> Endpoints = new List<WeakReference>();

        private readonly Dictionary<string, bool> announced = new Dictionary<string, bool>();
        private readonly List<KeyValuePair<string, float>> silent = new List<KeyValuePair<string, float>>();
        private float nextPoll;
        private GUIStyle banner;

        /// <summary>Every Lidgren socket gets the long timeout, so short blips do not drop anyone.</summary>
        public static void Configure(LidgrenEndpoint endpoint)
        {
            if (endpoint?.Configuration == null)
            {
                return;
            }
            // Lidgren reads the timeout live, so this also works on a socket already running.
            endpoint.Configuration.ConnectionTimeout = TimeoutSeconds;
            Endpoints.RemoveAll(w => !w.IsAlive);
            if (!Endpoints.Exists(w => ReferenceEquals(w.Target, endpoint)))
            {
                Endpoints.Add(new WeakReference(endpoint));
            }
        }

        private void Update()
        {
            DropTakeover.Tick(UnityGameInstance.BattleTechGame?.Combat);
            if (Time.unscaledTime < nextPoll)
            {
                return;
            }
            nextPoll = Time.unscaledTime + 0.5f;
            silent.Clear();
            try
            {
                var network = UnityGameInstance.BattleTechGame?.NetworkGameInstance;
                if (network?.ActiveSession == null || DeadlineField == null)
                {
                    return;
                }
                double now = NetTime.Now;
                foreach (var weak in Endpoints)
                {
                    var peer = (weak.Target as LidgrenEndpoint)?.GetNetPeer();
                    if (peer == null)
                    {
                        continue;
                    }
                    foreach (var connection in peer.Connections)
                    {
                        if (connection.Status != NetConnectionStatus.Connected)
                        {
                            continue;
                        }
                        double deadline = (double)DeadlineField.GetValue(connection);
                        float quiet = (float)(TimeoutSeconds - (deadline - now));
                        string who = NameOf(network, connection);
                        if (quiet >= ShowAfterSeconds)
                        {
                            silent.Add(new KeyValuePair<string, float>(who, quiet));
                            if (!announced.ContainsKey(who))
                            {
                                announced[who] = true;
                                NetLog.Event($"Combat: no messages from {who} for {quiet:0} s; waiting up to {TimeoutSeconds:0} s");
                            }
                        }
                        else if (announced.Remove(who))
                        {
                            NetLog.Event($"Combat: {who} is back after a connection blip");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                enabled = false;
            }
        }

        private static string NameOf(BattleTech.Network.Client.NetworkGameInstance network, NetConnection connection)
        {
            if (network.GameServer is BattleTechServerInstance server)
            {
                var sessions = ServerSessions.PlayerSessions(server);
                var match = sessions?.FirstOrDefault(s => s.Connection?.IPEndPoint != null && s.Connection.IPEndPoint.Equals(connection.RemoteEndPoint));
                if (match?.PlayerInfo != null)
                {
                    return match.PlayerInfo.Handle;
                }
            }
            var host = network.ActiveSession.RemotePlayers.FirstOrDefault(p => p.IsHost);
            return host != null ? host.Handle + " (host)" : connection.RemoteEndPoint?.ToString() ?? "a player";
        }

        private void OnGUI()
        {
            if (silent.Count == 0)
            {
                return;
            }
            UiSkin.Use();
            if (banner == null)
            {
                banner = new GUIStyle(GUI.skin.box) { fontSize = 20, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, richText = true };
            }
            float scale = Screen.height / ReferenceHeight;
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float width = Screen.width / scale;
            var worst = silent.OrderByDescending(s => s.Value).First();
            int left = Mathf.Max(0, Mathf.CeilToInt(TimeoutSeconds - worst.Value));
            string text = $"Waiting for {worst.Key} to reconnect… {left}s";
            if (silent.Count > 1)
            {
                text += $"  (+{silent.Count - 1} more)";
            }
            GUI.Box(new Rect(width / 2f - 320f, 250f, 640f, 56f), UiSkin.Color(UiSkin.AccentHex, text), banner);
            GUI.matrix = previous;
        }
    }
}
