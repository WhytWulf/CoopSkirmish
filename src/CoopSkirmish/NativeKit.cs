using System;
using System.Linq;
using BattleTech.UI;
using BattleTech.UI.TMProWrapper;
using Harmony;
using UnityEngine;
using UnityEngine.UI;

namespace CoopSkirmish
{
    /// <summary>
    /// The live lobby widgets that native mod screens are copied from (spec/22). Copies are
    /// made while the source is switched off, then cleaned (old list rows dropped, inspector
    /// listeners silenced) before their Awake runs.
    /// </summary>
    internal sealed class NativeKit
    {
        public Transform Layout;      // the lobby's 1920x1080 main layout
        public HBSButtonBase Button;  // the lobby's hidden spare button
        public Transform Check;       // a checkbox row (REQUIRE FULL LANCE)
        public HBSDropdown Dropdown;  // the TIMER dropdown
        public LocalizableText Label; // the TIMER header
        public LocalizableText Heading; // GAME SETTINGS
        public Transform Backfill;    // the settings panel's trim
        public HBS_InputField Input;  // the lobby name field
        public Scrollbar ScrollBar;   // the dropdown list's scroll bar

        private const string HolderName = "coop_kit";

        /// <summary>
        /// The widgets to copy from. They are themselves copies, taken the first time this lobby
        /// opens and parked switched off, because the live ones change: an opened dropdown moves
        /// its list out of itself, which would make every later copy share it.
        /// </summary>
        public static NativeKit From(MultiplayerSkirmishLobby lobby)
        {
            try
            {
                var config = Traverse.Create(lobby).Field("_lobbyConfigurationPanel").GetValue<SkirmishLobbyConfigurationPanel>();
                var layout = config?.transform.parent;
                if (layout == null)
                {
                    Log.Info("UI: the lobby layout was not found; mod screens stay plain.");
                    return null;
                }
                var holder = layout.Find(HolderName);
                if (holder == null)
                {
                    holder = Snapshot(lobby, config, layout);
                    if (holder == null)
                    {
                        return null;
                    }
                }
                var kit = new NativeKit
                {
                    Layout = layout,
                    Button = holder.Find("button")?.GetComponent<HBSButtonBase>(),
                    Check = holder.Find("check"),
                    Dropdown = holder.Find("dropdown")?.GetComponent<HBSDropdown>(),
                    Label = holder.Find("label")?.GetComponent<LocalizableText>(),
                    Heading = holder.Find("heading")?.GetComponent<LocalizableText>(),
                    Backfill = holder.Find("backfill"),
                    Input = holder.Find("input")?.GetComponent<HBS_InputField>()
                };
                kit.ScrollBar = kit.Dropdown?.GetComponentsInChildren<Scrollbar>(true).FirstOrDefault();
                return kit;
            }
            catch (Exception ex)
            {
                Log.Info($"UI: could not read the lobby widgets: {ex.GetBaseException().Message}");
                return null;
            }
        }

        private static System.Collections.Generic.KeyValuePair<string, Component> Pair(string name, Component source) =>
            new System.Collections.Generic.KeyValuePair<string, Component>(name, source);

        private static Transform Snapshot(MultiplayerSkirmishLobby lobby, SkirmishLobbyConfigurationPanel config, Transform layout)
        {
            var timer = Traverse.Create(config).Field("_timerDropdown").GetValue<HBSDropdown>();
            var sources = new[]
            {
                Pair("button", Find(lobby.transform, "uixPrfBttn_BASE_button2-OLDDELETE")?.GetComponent<HBSButtonBase>()),
                Pair("check", Find(config.transform, "lanceRequirementPanel")?.GetComponentsInChildren<HBSDOTweenToggle>(true).FirstOrDefault()?.transform.parent?.parent),
                Pair("dropdown", timer),
                Pair("label", Find(timer?.transform.parent, "timerHeader")?.GetComponent<LocalizableText>()),
                Pair("heading", Find(config.transform, "settings_heading_text")?.GetComponent<LocalizableText>()),
                Pair("backfill", Find(config.transform, "backfillNDeco")),
                Pair("input", Traverse.Create(config).Field("_lobbyNameField").GetValue<HBS_InputField>())
            };
            string missing = string.Join(", ", sources.Where(s => s.Value == null).Select(s => s.Key).ToArray());
            if (missing.Length > 0)
            {
                Log.Info($"UI: lobby widgets missing ({missing}); mod screens stay plain.");
                return null;
            }
            var holder = new GameObject(HolderName, typeof(RectTransform));
            holder.SetActive(false);
            holder.transform.SetParent(layout, false);
            try
            {
                foreach (var pair in sources)
                {
                    string name = pair.Key;
                    var copy = CopyInactive(pair.Value, holder.transform);
                    copy.name = name;
                    SilenceButtons(copy);
                    if (name == "dropdown")
                    {
                        CleanDropdown(copy.GetComponent<HBSDropdown>(), copy.transform);
                    }
                    else if (name == "input")
                    {
                        SilenceInput(copy.GetComponent<HBS_InputField>());
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Info($"UI: could not copy the lobby widgets ({ex.GetBaseException().Message}); mod screens stay plain.");
                UnityEngine.Object.Destroy(holder);
                return null;
            }
            return holder.transform;
        }

        public static Transform Find(Transform from, string name) =>
            from == null ? null : from.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        /// <summary>Copy a widget while its source is switched off, so the copy wakes only once cleaned.</summary>
        public static GameObject CopyInactive(Component source, Transform parent)
        {
            var go = source.gameObject;
            bool wasActive = go.activeSelf;
            go.SetActive(false);
            try
            {
                return UnityEngine.Object.Instantiate(go, parent, false);
            }
            finally
            {
                go.SetActive(wasActive);
            }
        }

        public static void SilenceButtons(GameObject copy)
        {
            foreach (var button in copy.GetComponentsInChildren<HBSButtonBase>(true))
            {
                NativeUi.Silence(button.OnClicked);
                NativeUi.Silence(button.OnDoubleClicked);
            }
        }

        /// <summary>
        /// Empty a copied (still inactive) dropdown: no inspector listeners, no old rows, and its
        /// list must live inside the copy (it doesn't once the original has been opened).
        /// </summary>
        public static void CleanDropdown(HBSDropdown dropdown, Transform copyRoot)
        {
            NativeUi.Silence(dropdown.ValueSelectionChanged);
            var template = Traverse.Create(dropdown).Field("_dropdownTemplate").GetValue<CanvasGroup>();
            if (template == null || !template.transform.IsChildOf(copyRoot))
            {
                throw new InvalidOperationException("the dropdown list is not inside the copy");
            }
            foreach (var field in new[] { "_content", "_selectedItemContainer" })
            {
                var holder = Traverse.Create(dropdown).Field(field).GetValue<RectTransform>();
                if (holder == null || holder == dropdown.transform || template.transform.IsChildOf(holder))
                {
                    continue;
                }
                // Collect first: destroying while enumerating a Transform skips every other child.
                foreach (var row in holder.Cast<Transform>().ToList())
                {
                    UnityEngine.Object.DestroyImmediate(row.gameObject);
                }
            }
        }

        public static void SilenceInput(HBS_InputField field)
        {
            NativeUi.Silence(field.onValueChanged);
            NativeUi.Silence(field.onEndEdit);
            NativeUi.Silence(field.onSubmit);
            NativeUi.Silence(field.onFocusLost);
        }

        /// <summary>Lay out a copied label as plain body text.</summary>
        public static void BodyStyle(LocalizableText label, float size, Color color)
        {
            label.richText = true;
            label.enableAutoSizing = false;
            label.fontSize = size;
            label.enableWordWrapping = true;
            label.fontStyle = TMPro.FontStyles.Normal;
            label.alignment = TMPro.TextAlignmentOptions.MidlineLeft;
            label.color = color;
        }
    }
}
