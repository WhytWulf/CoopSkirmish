using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BattleTech.UI;
using BattleTech.UI.TMProWrapper;
using Harmony;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// Writes the layout of a few game screens to UiProbe.log, once per screen per run, so
    /// the native-UI work (spec/22) can see the real hierarchy: object names, components,
    /// labels and positions. Read-only; it changes nothing on screen.
    /// </summary>
    internal static class UiProbe
    {
        private const int MaxDepth = 10;
        private static readonly HashSet<string> done = new HashSet<string>();

        public static void Dump(string label, Transform root)
        {
            if (root == null || done.Contains(label))
            {
                return;
            }
            done.Add(label);
            try
            {
                var text = new StringBuilder();
                text.AppendLine($"=== {label} ({DateTime.Now:HH:mm:ss}, mod {ModInfo.Version}) ===");
                Walk(root, 0, text);
                File.AppendAllText(Path.Combine(Main.ModDirectory, "UiProbe.log"), text.ToString());
                Log.Info($"UI probe: wrote the {label} layout to UiProbe.log");
            }
            catch (Exception ex)
            {
                Log.Info($"UI probe: {label} failed: {ex.GetBaseException().Message}");
            }
        }

        private static void Walk(Transform node, int depth, StringBuilder text)
        {
            var line = new StringBuilder();
            line.Append(' ', depth * 2).Append(node.name);
            if (!node.gameObject.activeSelf)
            {
                line.Append(" [off]");
            }
            if (node is RectTransform rect)
            {
                line.Append($" pos={rect.anchoredPosition.x:0},{rect.anchoredPosition.y:0} size={rect.rect.width:0}x{rect.rect.height:0}");
            }
            var parts = new List<string>();
            foreach (var component in node.GetComponents<Component>())
            {
                if (component == null || component is Transform)
                {
                    continue;
                }
                string name = component.GetType().Name;
                if (component is LocalizableText label)
                {
                    name += $"\"{Short(label.text)}\"";
                }
                parts.Add(name);
            }
            if (parts.Count > 0)
            {
                line.Append(" : ").Append(string.Join(", ", parts.ToArray()));
            }
            text.AppendLine(line.ToString());
            if (depth >= MaxDepth)
            {
                return;
            }
            foreach (Transform child in node)
            {
                Walk(child, depth + 1, text);
            }
        }

        private static string Short(string value)
        {
            value = (value ?? "").Replace("\n", " ");
            return value.Length > 40 ? value.Substring(0, 40) + "..." : value;
        }
    }

    [HarmonyPatch(typeof(MultiplayerSkirmishLobby), nameof(MultiplayerSkirmishLobby.Init))]
    internal static class MultiplayerSkirmishLobby_Init_ProbePatch
    {
        public static void Postfix(MultiplayerSkirmishLobby __instance) => UiProbe.Dump("Multiplayer lobby", __instance.transform);
    }

    [HarmonyPatch(typeof(GameBrowser), nameof(GameBrowser.Init))]
    internal static class GameBrowser_Init_ProbePatch
    {
        public static void Postfix(GameBrowser __instance) => UiProbe.Dump("Game browser", __instance.transform);
    }
}
