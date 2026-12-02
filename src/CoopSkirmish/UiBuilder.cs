using System;
using System.Collections.Generic;
using UnityEngine;

namespace CoopSkirmish
{
    internal enum TextKind
    {
        Body,
        Muted,
        Section
    }

    /// <summary>
    /// A small UI vocabulary a screen is written against once (spec/22 step C). NativeScreen
    /// builds it from copies of the game's own widgets; ImguiUi draws it with the mod's IMGUI
    /// skin, as the fallback when the native pieces can't be found. Actions run through
    /// callbacks, never inline, so either backend can run them when it is safe to.
    /// Text may use the rich-text tags both support: b, i, color=#rrggbb.
    /// </summary>
    internal interface IUi
    {
        void Text(string text, TextKind kind = TextKind.Body, float width = 0f);
        void Button(string label, Action onClick, float width = 0f, bool enabled = true);
        void Toggle(string label, bool value, Action<bool> onChange);
        /// <summary>A dropdown: index into options, onChange gets the new index.</summary>
        void Choice(IList<string> options, int index, Action<int> onChange, float width = 0f);
        /// <summary>A text field. Typing does not rebuild the screen.</summary>
        void Input(string value, Action<string> onChange, float width = 0f);
        void Row(Action body);
        void Tabs(IList<string> names, int index, Action<int> onChange);
        /// <summary>A scrolling area of a fixed height (only one per screen).</summary>
        void Scroll(float height, Action body);
    }

    /// <summary>The IMGUI backend: the same screens in the mod's flat skin.</summary>
    internal sealed class ImguiUi : IUi
    {
        private readonly List<Action> pending = new List<Action>();
        private GUIStyle body;
        private GUIStyle muted;
        private Vector2 scroll;

        /// <summary>Call at the start of a window function, after UiSkin.Use().</summary>
        public void Begin()
        {
            if (body == null)
            {
                body = new GUIStyle(GUI.skin.label) { wordWrap = true, richText = true };
                muted = new GUIStyle(UiSkin.Muted) { richText = true };
            }
        }

        /// <summary>Run the actions queued while drawing (after layout, so IMGUI never sees a mid-frame change).</summary>
        public void Flush()
        {
            if (Event.current.type == EventType.Repaint || pending.Count == 0)
            {
                return;
            }
            var actions = pending.ToArray();
            pending.Clear();
            foreach (var action in actions)
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
            }
        }

        private static GUILayoutOption[] Width(float width) =>
            width > 0f ? new[] { GUILayout.Width(width) } : new GUILayoutOption[0];

        public void Text(string text, TextKind kind = TextKind.Body, float width = 0f)
        {
            var style = kind == TextKind.Section ? UiSkin.Section : kind == TextKind.Muted ? muted : body;
            GUILayout.Label(text, style, Width(width));
        }

        public void Button(string label, Action onClick, float width = 0f, bool enabled = true)
        {
            bool was = GUI.enabled;
            GUI.enabled = was && enabled;
            if (GUILayout.Button(label, Width(width)))
            {
                pending.Add(onClick);
            }
            GUI.enabled = was;
        }

        public void Toggle(string label, bool value, Action<bool> onChange)
        {
            bool now = GUILayout.Toggle(value, " " + label);
            if (now != value)
            {
                pending.Add(() => onChange(now));
            }
        }

        // IMGUI has no dropdown: a button that steps through the options.
        public void Choice(IList<string> options, int index, Action<int> onChange, float width = 0f)
        {
            if (options.Count == 0)
            {
                return;
            }
            string label = index >= 0 && index < options.Count ? options[index] : options[0];
            if (GUILayout.Button(label, Width(width)))
            {
                int next = (index + 1) % options.Count;
                pending.Add(() => onChange(next));
            }
        }

        public void Input(string value, Action<string> onChange, float width = 0f)
        {
            string now = GUILayout.TextField(value ?? "", 40, Width(width));
            if (now != value)
            {
                pending.Add(() => onChange(now));
            }
        }

        public void Row(Action content)
        {
            GUILayout.BeginHorizontal();
            content();
            GUILayout.EndHorizontal();
        }

        public void Tabs(IList<string> names, int index, Action<int> onChange)
        {
            var array = new string[names.Count];
            names.CopyTo(array, 0);
            int now = GUILayout.Toolbar(index, array);
            if (now != index)
            {
                pending.Add(() => onChange(now));
            }
        }

        public void Scroll(float height, Action content)
        {
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(height));
            content();
            GUILayout.EndScrollView();
        }
    }
}
