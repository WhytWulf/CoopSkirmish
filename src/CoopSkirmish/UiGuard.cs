using System.Collections.Generic;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// The mod's IMGUI windows do not stop clicks from also reaching the game's own (uGUI)
    /// buttons underneath. Each window reports where it is drawn every frame; game buttons
    /// ignore presses while the pointer is over one of them.
    /// </summary>
    internal static class UiGuard
    {
        private struct Area
        {
            public Rect Screen;
            public int Frame;
        }

        private static readonly Dictionary<int, Area> areas = new Dictionary<int, Area>();

        /// <summary>Report a window rect in GUI coordinates drawn under a uniform scale.</summary>
        public static void Cover(int id, Rect gui, float scale = 1f)
        {
            if (Event.current != null && Event.current.type != EventType.Repaint)
            {
                return;
            }
            areas[id] = new Area
            {
                Screen = new Rect(gui.x * scale, gui.y * scale, gui.width * scale, gui.height * scale),
                Frame = Time.frameCount
            };
        }

        /// <summary>True if the mouse is over a mod window drawn in the last couple of frames.</summary>
        public static bool PointerOverModWindow
        {
            get
            {
                var mouse = Input.mousePosition;
                var point = new Vector2(mouse.x, Screen.height - mouse.y);
                foreach (var area in areas.Values)
                {
                    if (Time.frameCount - area.Frame <= 2 && area.Screen.Contains(point))
                    {
                        return true;
                    }
                }
                return false;
            }
        }
    }
}
