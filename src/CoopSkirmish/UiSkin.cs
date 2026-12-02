using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// One solid, flat look for every mod window. Unity's default IMGUI skin is
    /// see-through, which made text hard to read over the game. Call Use() first
    /// thing in OnGUI; styles made from GUI.skin after that pick up this look.
    /// </summary>
    internal static class UiSkin
    {
        // Light amber: readable as text on the dark panels (it is never used as a fill behind text).
        public const string AccentHex = "#FFCF66";
        public const string MutedHex = "#8C99A6";
        public const string GoodHex = "#7CD992";
        public const string BadHex = "#FF7A6B";

        private static readonly Color Body = Hex("#12161B");
        private static readonly Color Header = Hex("#1F262E");
        private static readonly Color Edge = Hex("#3B4652");
        private static readonly Color Accent = Hex(AccentHex);
        private static readonly Color Rule = Hex("#F2A900");
        private static readonly Color Selected = Hex("#2E4A66");
        private static readonly Color SelectedHover = Hex("#3A5C7D");
        private static readonly Color Text = Hex("#DCE3EA");
        private static readonly Color Button = Hex("#26303A");
        private static readonly Color ButtonHover = Hex("#313D49");
        private static readonly Color Field = Hex("#0B0E12");
        private static readonly Color Panel = Hex("#1A2027");

        private const int TitleHeight = 28;

        private static GUISkin skin;
        private static GUIStyle sectionStyle;
        private static GUIStyle mutedStyle;
        private static GUIStyle cellStyle;
        private static GUIStyle headCellStyle;
        private static GUIStyle panelStyle;

        /// <summary>Switch this OnGUI call to the mod's skin.</summary>
        public static void Use()
        {
            if (bodyFont == null && fontTries < 20 && Time.realtimeSinceStartup - fontsTriedAt > 3f)
            {
                fontsTriedAt = Time.realtimeSinceStartup;
                fontTries++;
                if (FindGameFonts())
                {
                    skin = null; // rebuild with the game's fonts
                }
            }
            if (skin == null)
            {
                skin = Build();
            }
            GUI.skin = skin;
        }

        // The game's own UI typefaces (spec/22 step D). TextMeshPro draws the game's UI; any dynamic
        // Font it loaded alongside can be used by IMGUI. If none is found, the windows keep Arial.
        private static Font bodyFont;
        private static Font headingFont;
        private static float fontsTriedAt = -10f;
        private static int fontTries; // the game's fonts load with the main menu; stop looking after a minute
        private static bool fontsLogged;

        private static readonly string[] BodyFonts = { "ProximaNova-Regular", "Proxima Nova Regular", "ProximaNova", "Proxima Nova" };
        private static readonly string[] HeadingFonts = { "UnitedSansSemiExt-Medium", "UnitedSansReg-Medium", "UnitedSansSemiExt", "UnitedSansReg" };

        private static bool FindGameFonts()
        {
            var fonts = new System.Collections.Generic.List<Font>(Resources.FindObjectsOfTypeAll<Font>());
            if (!fontsLogged && fonts.Count > 0)
            {
                fontsLogged = true;
                Log.Info("UI: fonts loaded: " + string.Join(", ", fonts.ConvertAll(f => f.name + (f.dynamic ? "" : " (static)")).ToArray()));
            }
            bodyFont = Pick(fonts, BodyFonts);
            headingFont = Pick(fonts, HeadingFonts) ?? bodyFont;
            if (bodyFont != null)
            {
                Log.Info($"UI: mod windows use the game fonts {bodyFont.name} and {headingFont.name}.");
            }
            return bodyFont != null;
        }

        private static Font Pick(System.Collections.Generic.List<Font> fonts, string[] names)
        {
            foreach (string name in names)
            {
                var font = fonts.Find(f => f != null && f.dynamic && f.name.StartsWith(name, System.StringComparison.OrdinalIgnoreCase));
                if (font != null)
                {
                    return font;
                }
            }
            return null;
        }

        /// <summary>Amber section heading.</summary>
        public static GUIStyle Section => sectionStyle;

        /// <summary>Grey secondary text that wraps.</summary>
        public static GUIStyle Muted => mutedStyle;

        /// <summary>Table cell: one line, rich text.</summary>
        public static GUIStyle Cell => cellStyle;

        /// <summary>Table header cell.</summary>
        public static GUIStyle HeadCell => headCellStyle;

        /// <summary>A slightly lighter inset block for grouping rows.</summary>
        public static GUIStyle PanelBox => panelStyle;

        // Content size of each scrolling body, measured on the last repaint (by window id).
        private static readonly System.Collections.Generic.Dictionary<int, Vector2> bodySizes = new System.Collections.Generic.Dictionary<int, Vector2>();

        /// <summary>
        /// The body width a window should use: never less than minWidth, and wider only when
        /// the content's own minimum width did not fit (grids and buttons never get cut off).
        /// </summary>
        public static float BodyWidth(int id, float minWidth) =>
            bodySizes.TryGetValue(id, out var size) ? Mathf.Max(minWidth, size.x) : minWidth;

        /// <summary>The width a vertical scroll bar takes from a scroll view's content (Unity's own sum).</summary>
        private static float Bar => GUI.skin.verticalScrollbar.fixedWidth + GUI.skin.verticalScrollbar.margin.left;

        /// <summary>The window width that fits a body of this width: scroll bar and window padding.</summary>
        public static float WindowWidth(float bodyWidth) => bodyWidth + Bar + 24f + 6f;

        private static float MaxHeight(Rect window, float screenHeight) =>
            Mathf.Max(200f, screenHeight - window.y - TitleHeight - 40f);

        /// <summary>
        /// Starts a window body as large as its content, scrolling vertically once it would run
        /// off the bottom of the screen. screenHeight is in the window's own GUI units (after any
        /// GUI.matrix scale). A layout scroll view takes no size from its content, so the size is
        /// set from the content measured on an earlier repaint.
        /// </summary>
        public static Vector2 BeginBody(int id, Vector2 scroll, Rect window, float screenHeight, float minWidth)
        {
            float max = MaxHeight(window, screenHeight);
            float height = bodySizes.TryGetValue(id, out var size) ? size.y : max;
            return GUILayout.BeginScrollView(scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar,
                GUILayout.Width(BodyWidth(id, minWidth) + Bar), GUILayout.Height(Mathf.Min(height, max)));
        }

        public static void EndBody(int id, Rect window, float screenHeight, float minWidth)
        {
            // An empty full-width line: its rect gives the content's width and total height.
            GUILayout.Label(GUIContent.none, GUIStyle.none, GUILayout.Height(0f));
            if (Event.current.type == EventType.Repaint)
            {
                var last = GUILayoutUtility.GetLastRect();
                float body = BodyWidth(id, minWidth);
                float height = last.yMax + 4f;
                // Content that fits is stretched to the view's inner width (body, or body + Bar
                // with no scroll bar showing), so its width alone says nothing. It is wider than
                // that only when its minimum did not fit: only then does the body grow. Growing on
                // the stretched width fed back and widened the window every frame.
                bool barShown = height > MaxHeight(window, screenHeight) + 1f;
                float inner = barShown ? body : body + Bar;
                float width = last.width > inner + 1f ? Mathf.Ceil(last.width) : (bodySizes.TryGetValue(id, out var kept) ? kept.x : 0f);
                var measured = new Vector2(width, height);
                if (!bodySizes.TryGetValue(id, out var old) || Mathf.Abs(old.x - measured.x) > 1f || Mathf.Abs(old.y - measured.y) > 1f)
                {
                    bodySizes[id] = measured;
                }
            }
            GUILayout.EndScrollView();
        }

        /// <summary>Keeps a window's title bar on screen, so it can always be dragged back.</summary>
        public static Rect OnScreen(Rect window, float screenWidth, float screenHeight)
        {
            window.x = Mathf.Clamp(window.x, 0f, Mathf.Max(0f, screenWidth - window.width));
            window.y = Mathf.Clamp(window.y, 0f, Mathf.Max(0f, screenHeight - 120f));
            return window;
        }

        public static string Color(string hex, string text) => $"<color={hex}>{text}</color>";

        private static GUISkin Build()
        {
            var built = Object.Instantiate(GUI.skin);
            built.hideFlags = HideFlags.HideAndDontSave;
            if (bodyFont != null)
            {
                built.font = bodyFont;
            }

            var window = built.window;
            var windowTexture = WindowTexture();
            window.normal.background = windowTexture;
            window.onNormal.background = windowTexture;
            window.normal.textColor = Text;
            window.onNormal.textColor = Text;
            // Top border = edge + title bar + amber rule, so only the body row stretches.
            window.border = new RectOffset(1, 1, TitleHeight + 3, 1);
            window.padding = new RectOffset(12, 12, TitleHeight + 10, 12);
            window.contentOffset = new Vector2(0f, -(TitleHeight + 4));
            window.alignment = TextAnchor.UpperLeft;
            window.fontSize = 15;
            window.fontStyle = headingFont != null ? FontStyle.Normal : FontStyle.Bold;
            if (headingFont != null)
            {
                window.font = headingFont;
            }
            window.wordWrap = false;

            built.label.normal.textColor = Text;
            built.label.richText = true;
            built.label.fontSize = 15;

            built.box.normal.background = Framed(Panel, Edge);
            built.box.normal.textColor = Text;
            built.box.border = new RectOffset(1, 1, 1, 1);
            built.box.richText = true;

            Flat(built.button, 15);
            built.button.padding = new RectOffset(10, 10, 6, 6);
            built.button.margin = new RectOffset(3, 3, 3, 3);

            built.toggle.normal.textColor = Text;
            built.toggle.hover.textColor = UnityEngine.Color.white;
            built.toggle.onNormal.textColor = Accent;
            built.toggle.onHover.textColor = Accent;
            built.toggle.active.textColor = Accent;
            built.toggle.onActive.textColor = Accent;
            built.toggle.fontSize = 15;

            foreach (var field in new[] { built.textField, built.textArea })
            {
                field.normal.background = Framed(Field, Edge);
                field.hover.background = Framed(Field, ButtonHover);
                field.focused.background = Framed(Field, Accent);
                field.onNormal.background = field.normal.background;
                field.onFocused.background = field.focused.background;
                field.normal.textColor = Text;
                field.hover.textColor = Text;
                field.focused.textColor = Text;
                field.border = new RectOffset(1, 1, 1, 1);
                field.padding = new RectOffset(6, 6, 5, 5);
                field.fontSize = 14;
            }

            built.scrollView.normal.background = null;
            built.verticalScrollbar.normal.background = Solid(Field);
            built.verticalScrollbar.border = new RectOffset(0, 0, 0, 0);
            built.verticalScrollbar.fixedWidth = 10f;
            built.verticalScrollbarThumb.normal.background = Solid(Edge);
            built.verticalScrollbarThumb.fixedWidth = 10f;
            built.verticalScrollbarThumb.border = new RectOffset(0, 0, 0, 0);
            built.horizontalScrollbar.normal.background = Solid(Field);
            built.horizontalScrollbar.fixedHeight = 10f;
            built.horizontalScrollbarThumb.normal.background = Solid(Edge);
            built.horizontalScrollbarThumb.fixedHeight = 10f;
            foreach (var arrow in new[]
                     {
                         built.verticalScrollbarUpButton, built.verticalScrollbarDownButton,
                         built.horizontalScrollbarLeftButton, built.horizontalScrollbarRightButton
                     })
            {
                arrow.fixedWidth = 0f;
                arrow.fixedHeight = 0f;
            }

            sectionStyle = new GUIStyle(built.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                margin = new RectOffset(4, 4, 10, 2)
            };
            sectionStyle.normal.textColor = Accent;
            if (headingFont != null)
            {
                sectionStyle.font = headingFont;
                sectionStyle.fontStyle = FontStyle.Normal;
                sectionStyle.fontSize = 15;
            }
            mutedStyle = new GUIStyle(built.label) { wordWrap = true, fontSize = 14 };
            mutedStyle.normal.textColor = Hex(MutedHex);
            cellStyle = new GUIStyle(built.label) { wordWrap = false, clipping = TextClipping.Clip, fontSize = 14 };
            headCellStyle = new GUIStyle(cellStyle) { fontStyle = FontStyle.Bold };
            headCellStyle.normal.textColor = Hex(MutedHex);
            panelStyle = new GUIStyle(built.box) { padding = new RectOffset(8, 8, 6, 6), margin = new RectOffset(0, 0, 4, 4) };
            return built;
        }

        // Selected buttons (toolbars, selection grids) use the "on" states: a blue fill with an
        // amber frame and white text, so coloured rich text inside stays readable.
        private static void Flat(GUIStyle style, int fontSize)
        {
            style.normal.background = Framed(Button, Edge);
            style.hover.background = Framed(ButtonHover, Edge);
            style.active.background = Framed(SelectedHover, Accent);
            style.focused.background = style.normal.background;
            style.onNormal.background = Framed(Selected, Accent);
            style.onHover.background = Framed(SelectedHover, Accent);
            style.onActive.background = Framed(SelectedHover, Accent);
            style.onFocused.background = Framed(Selected, Accent);
            style.normal.textColor = Text;
            style.hover.textColor = UnityEngine.Color.white;
            style.active.textColor = UnityEngine.Color.white;
            style.focused.textColor = Text;
            style.onNormal.textColor = UnityEngine.Color.white;
            style.onHover.textColor = UnityEngine.Color.white;
            style.onActive.textColor = UnityEngine.Color.white;
            style.onFocused.textColor = UnityEngine.Color.white;
            style.border = new RectOffset(1, 1, 1, 1);
            style.fontSize = fontSize;
            style.richText = true;
        }

        // 3 px wide: a 1 px edge on each side. Rows from the top: edge, title bar,
        // a 2 px amber rule, body, edge. The body row and middle column stretch.
        private static Texture2D WindowTexture()
        {
            int height = TitleHeight + 5;
            var texture = NewTexture(3, height);
            for (int top = 0; top < height; top++)
            {
                Color fill;
                if (top == 0 || top == height - 1)
                {
                    fill = Edge;
                }
                else if (top <= TitleHeight)
                {
                    fill = Header;
                }
                else if (top <= TitleHeight + 2)
                {
                    fill = Rule;
                }
                else
                {
                    fill = Body;
                }
                int y = height - 1 - top;
                texture.SetPixel(0, y, Edge);
                texture.SetPixel(1, y, fill);
                texture.SetPixel(2, y, Edge);
            }
            texture.Apply();
            return texture;
        }

        private static Texture2D Framed(Color fill, Color edge)
        {
            var texture = NewTexture(3, 3);
            for (int x = 0; x < 3; x++)
            {
                for (int y = 0; y < 3; y++)
                {
                    texture.SetPixel(x, y, x == 1 && y == 1 ? fill : edge);
                }
            }
            texture.Apply();
            return texture;
        }

        private static Texture2D Solid(Color fill)
        {
            var texture = NewTexture(1, 1);
            texture.SetPixel(0, 0, fill);
            texture.Apply();
            return texture;
        }

        private static Texture2D NewTexture(int width, int height) =>
            new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave
            };

        private static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out var color);
            color.a = 1f;
            return color;
        }
    }
}
