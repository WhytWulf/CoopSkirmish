using System;
using System.Collections;
using System.Reflection;
using BattleTech;
using BattleTech.Network.Server;
using Harmony;

namespace CoopSkirmish.Patches
{
    // The server's turn barrier releases once exactly two clients have reported
    // (spec/01 section 2). Wait for however many players are actually connected:
    // one for a solo co-op host, more once 3-4 player lobbies exist.
    [HarmonyPatch]
    internal static class PendingSynchronizedMessage_AllClientsReported_Patch
    {
        public static MethodBase TargetMethod()
        {
            var pending = AccessTools.Inner(typeof(PendingSynchronizedMessages), "PendingSynchronizedMessage");
            return AccessTools.Method(pending, "AllClientsReported");
        }

        public static void Prefix(ref int expectedCount)
        {
            expectedCount = ServerSessions.PlayerCount;
        }
    }

    // The vanilla barrier only checks entries that existed before a report arrived, so the
    // first report of a type never releases its own new entry. With one player that is
    // the only report, and the first turn never starts (spec/11 section 3.6). After each
    // report, release one entry that has heard from every connected player.
    [HarmonyPatch(typeof(PendingSynchronizedMessages), "AddPendingSynchronizedMessage")]
    internal static class PendingSynchronizedMessages_Add_Patch
    {
        public static void Postfix(PendingSynchronizedMessages __instance, object message)
        {
            SyncBarrier.Track(__instance);
            try
            {
                var type = Member(message, "MessageCenterMessageType");
                var pending = Traverse.Create(__instance).Field("_pendingSynchronizedMessageDictionary").GetValue() as IDictionary;
                if (type == null || pending == null || !pending.Contains(type) || !(pending[type] is IList entries))
                {
                    return;
                }
                int players = ServerSessions.PlayerCount;
                foreach (var entry in entries)
                {
                    if (Member(entry, "ReportedClients") is ICollection reported && reported.Count >= players)
                    {
                        entries.Remove(entry);
                        Traverse.Create(__instance).Method("Relay", new[] { typeof(MessageCenterMessageType) }, new[] { type }).GetValue();
                        return;
                    }
                }
            }
            catch (System.Exception ex)
            {
                Log.Error(ex);
            }
        }

        private static object Member(object target, string name)
        {
            var traverse = Traverse.Create(target);
            var field = traverse.Field(name);
            return field.FieldExists() ? field.GetValue() : traverse.Property(name).GetValue();
        }
    }

    // Desync stat comparisons likewise expect two clients.
    [HarmonyPatch(typeof(ReceivedStats), MethodType.Constructor, new[] { typeof(StatsType) })]
    internal static class ReceivedStats_Ctor_Patch
    {
        public static void Postfix(ReceivedStats __instance)
        {
            __instance.NUM_CLIENTS = ServerSessions.PlayerCount;
        }
    }

    /// <summary>
    /// When a player leaves, turn-sync waits must stop counting them, or the remaining players
    /// wait forever (spec/18 decision 9). Their reports are dropped and every wait that has now
    /// heard from all remaining players is released.
    /// </summary>
    internal static class SyncBarrier
    {
        private static WeakReference current;

        public static void Track(PendingSynchronizedMessages pending)
        {
            if (current?.Target != pending)
            {
                current = new WeakReference(pending);
            }
        }

        public static void OnSessionRemoved(string clientToken)
        {
            if (!(current?.Target is PendingSynchronizedMessages pending))
            {
                return;
            }
            try
            {
                var byType = Traverse.Create(pending).Field("_pendingSynchronizedMessageDictionary").GetValue() as IDictionary;
                if (byType == null)
                {
                    return;
                }
                int players = ServerSessions.PlayerCount;
                int released = 0;
                foreach (var type in new ArrayList(byType.Keys))
                {
                    if (!(byType[type] is IList entries))
                    {
                        continue;
                    }
                    foreach (var entry in new ArrayList(entries))
                    {
                        var reported = Traverse.Create(entry).Property("ReportedClients").GetValue() as System.Collections.Generic.List<string>;
                        if (reported == null)
                        {
                            continue;
                        }
                        reported.RemoveAll(token => token == clientToken);
                        if (reported.Count > 0 && reported.Count >= players)
                        {
                            entries.Remove(entry);
                            Traverse.Create(pending).Method("Relay", new[] { typeof(MessageCenterMessageType) }, new[] { type }).GetValue();
                            released++;
                        }
                    }
                }
                if (released > 0)
                {
                    NetLog.Event($"Hosting: released {released} turn-sync wait(s) held for the player who left");
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
        }
    }
}
