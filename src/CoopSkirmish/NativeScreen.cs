using System;
using System.Collections.Generic;
using System.Linq;
using BattleTech.UI;
using BattleTech.UI.TMProWrapper;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CoopSkirmish
{
    /// <summary>
    /// A native mod screen (spec/22 step C): a framed panel on the lobby whose body is rebuilt
    /// from copies of the game's widgets each time its content changes. The screen is written
    /// against IUi; every button, toggle, dropdown or tab action marks it for a rebuild, and
    /// the owner's signature (polled twice a second) catches changes made elsewhere.
    /// </summary>
    internal sealed class NativeScreen : MonoBehaviour, IUi
    {
        private static readonly Color BodyColor = new Color(0.86f, 0.89f, 0.92f);
        private static readonly Color MutedColor = new Color(0.62f, 0.67f, 0.72f);
        private static readonly Color AccentColor = new Color(1f, 0.81f, 0.4f);
        private const float RowHeight = 32f;

        private NativeKit kit;
        private RectTransform root;
        private RectTransform body;
        private Action<IUi> draw;
        private Func<string> signature;
        private string drawnSignature;
        private bool dirty = true;
        private float polledAt;
        private readonly Stack<Transform> parents = new Stack<Transform>();
        private ScrollRect scroll;
        private float scrollY;
        private int scrollFixFrames;

        public static NativeScreen Create(NativeKit kit, string name, string title, Vector2 topLeft, float width, Action<IUi> draw, Func<string> signature)
        {
            var frame = new GameObject(name, typeof(RectTransform));
            var screen = frame.AddComponent<NativeScreen>();
            screen.kit = kit;
            screen.draw = draw;
            screen.signature = signature;
            screen.BuildFrame(title, topLeft, width);
            return screen;
        }

        public bool Visible
        {
            get => gameObject.activeSelf;
            set
            {
                if (gameObject.activeSelf != value)
                {
                    gameObject.SetActive(value);
                    dirty |= value;
                }
            }
        }

        public void MarkDirty() => dirty = true;

        private void BuildFrame(string title, Vector2 topLeft, float width)
        {
            root = GetComponent<RectTransform>();
            root.SetParent(kit.Layout, false);
            root.anchorMin = root.anchorMax = new Vector2(0f, 1f);
            root.pivot = new Vector2(0f, 1f);
            root.anchoredPosition = new Vector2(topLeft.x, -topLeft.y);
            root.sizeDelta = new Vector2(width, 600f);
            // Smaller than the game's own panels so the lobby beneath stays readable.
            float scale = Settings.Current.NativeScale;
            root.localScale = new Vector3(scale, scale, 1f);
            var layout = gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(16, 16, 6, 18);
            layout.spacing = 4f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            gameObject.AddComponent<Image>().color = new Color(0.035f, 0.043f, 0.055f, 0.97f);

            var trim = Instantiate(kit.Backfill.gameObject, root, false);
            trim.name = "trim";
            trim.SetActive(true); // the kit's parked copies are switched off
            trim.AddComponent<LayoutElement>().ignoreLayout = true;
            var trimRect = trim.GetComponent<RectTransform>();
            trimRect.anchorMin = Vector2.zero;
            trimRect.anchorMax = Vector2.one;
            trimRect.pivot = new Vector2(0.5f, 0.5f);
            trimRect.offsetMin = trimRect.offsetMax = Vector2.zero;

            var heading = Instantiate(kit.Heading.gameObject, root, false);
            heading.name = "title";
            heading.SetActive(true);
            foreach (Transform child in heading.transform)
            {
                Destroy(child.gameObject);
            }
            heading.GetComponent<LocalizableText>().SetText(title);

            var bodyObject = new GameObject("body", typeof(RectTransform));
            body = bodyObject.GetComponent<RectTransform>();
            body.SetParent(root, false);
            var bodyLayout = bodyObject.AddComponent<VerticalLayoutGroup>();
            bodyLayout.spacing = 4f;
            bodyLayout.childControlWidth = true;
            bodyLayout.childControlHeight = true;
            bodyLayout.childForceExpandWidth = true;
            bodyLayout.childForceExpandHeight = false;
        }

        // ---- rebuild loop -------------------------------------------------------------------

        private void LateUpdate()
        {
            if (!dirty && Time.unscaledTime - polledAt > 0.5f)
            {
                polledAt = Time.unscaledTime;
                dirty = signature() != drawnSignature;
            }
            if (dirty)
            {
                dirty = false;
                Rebuild();
            }
            // The scroll view clamps its content once layout has run; put the old position back after.
            if (scrollFixFrames > 0 && scroll != null)
            {
                scrollFixFrames--;
                var content = scroll.content;
                float max = Mathf.Max(0f, content.rect.height - scroll.viewport.rect.height);
                content.anchoredPosition = new Vector2(content.anchoredPosition.x, Mathf.Clamp(scrollY, 0f, max));
            }
        }

        private void Rebuild()
        {
            if (scroll != null)
            {
                scrollY = scroll.content.anchoredPosition.y;
            }
            foreach (Transform child in body.Cast<Transform>().ToList())
            {
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
            scroll = null;
            parents.Clear();
            parents.Push(body);
            drawnSignature = signature();
            try
            {
                draw(this);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            scrollFixFrames = 2;
        }

        private Transform Parent => parents.Peek();

        private bool InRow => parents.Count > 0 && Parent.GetComponent<HorizontalLayoutGroup>() != null;

        private void Size(GameObject element, float width, float height)
        {
            var layout = element.GetComponent<LayoutElement>() ?? element.AddComponent<LayoutElement>();
            layout.ignoreLayout = false;
            if (width > 0f)
            {
                layout.preferredWidth = width;
                layout.minWidth = width;
                layout.flexibleWidth = 0f;
            }
            else
            {
                layout.preferredWidth = -1f;
                layout.minWidth = -1f;
                layout.flexibleWidth = 1f;
            }
            if (height > 0f)
            {
                layout.preferredHeight = height;
                layout.minHeight = height;
            }
        }

        private Action Act(Action action) => () =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }
            dirty = true;
        };

        // ---- IUi ----------------------------------------------------------------------------

        public void Text(string text, TextKind kind = TextKind.Body, float width = 0f)
        {
            var copy = Instantiate(kit.Label.gameObject, Parent, false);
            copy.name = "text";
            copy.SetActive(true);
            foreach (Transform child in copy.transform)
            {
                Destroy(child.gameObject);
            }
            var label = copy.GetComponent<LocalizableText>();
            if (kind == TextKind.Section)
            {
                label.richText = true;
                label.enableWordWrapping = false;
                label.fontSize = 18f;
                label.color = AccentColor;
                label.alignment = TextAlignmentOptions.BottomLeft;
            }
            else
            {
                NativeKit.BodyStyle(label, 15f, kind == TextKind.Muted ? MutedColor : BodyColor);
            }
            label.SetText(text ?? "");
            Size(copy, width, kind == TextKind.Section ? 30f : 0f);
            if (InRow)
            {
                copy.GetComponent<LayoutElement>().minHeight = RowHeight;
            }
        }

        public void Button(string label, Action onClick, float width = 0f, bool enabled = true)
        {
            var button = NativeUi.CloneButton(kit.Button, "button", label.Contains("<") ? label : label.ToUpperInvariant(), Act(onClick));
            button.transform.SetParent(Parent, false);
            Size(button.gameObject, width, RowHeight);
            if (width <= 0f)
            {
                button.GetComponent<LayoutElement>().minWidth = 90f;
            }
            foreach (var text in button.GetComponentsInChildren<LocalizableText>(true))
            {
                text.enableAutoSizing = false;
                text.fontSize = 14f;
                text.enableWordWrapping = false;
                text.overflowMode = TextOverflowModes.Ellipsis;
                text.alignment = TextAlignmentOptions.Center;
                text.margin = Vector4.zero;
                var rect = text.GetComponent<RectTransform>();
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = new Vector2(6f, 0f);
                rect.offsetMax = new Vector2(-6f, 0f);
            }
            if (!enabled)
            {
                button.SetState(ButtonState.Unavailable, forced: true);
                NativeUi.Silence(button.OnClicked);
            }
        }

        public void Toggle(string label, bool value, Action<bool> onChange)
        {
            var copy = NativeKit.CopyInactive(kit.Check, Parent);
            copy.name = "check";
            NativeKit.SilenceButtons(copy);
            var toggle = copy.GetComponentInChildren<HBSToggle>(true);
            var text = copy.GetComponentsInChildren<LocalizableText>(true).FirstOrDefault(t => t.gameObject.activeSelf);
            if (text != null)
            {
                text.SetText(label);
                text.fontSize = Mathf.Min(text.fontSize, 15f);
                text.enableWordWrapping = false;
                var rect = text.GetComponent<RectTransform>();
                rect.sizeDelta = new Vector2(500f, rect.sizeDelta.y);
            }
            copy.SetActive(true);
            Size(copy, 0f, 30f);
            toggle.SetToggled(value);
            var act = Act(() => onChange(toggle.IsToggled()));
            toggle.OnClicked.AddListener(() => act());
        }

        public void Choice(IList<string> options, int index, Action<int> onChange, float width = 0f)
        {
            if (options.Count == 0)
            {
                return;
            }
            var copy = NativeKit.CopyInactive(kit.Dropdown, Parent);
            copy.name = "choice";
            NativeKit.SilenceButtons(copy);
            var dropdown = copy.GetComponent<HBSDropdown>();
            NativeKit.CleanDropdown(dropdown, copy.transform);
            copy.SetActive(true);
            dropdown.AddRange(options);
            dropdown.SetSelectedItem(Mathf.Clamp(index, 0, options.Count - 1));
            Size(copy, width, 29f);
            dropdown.ValueSelectionChanged.AddListener(() =>
            {
                int now = dropdown.SelectedIndex;
                if (now >= 0 && now != index)
                {
                    Act(() => onChange(now))();
                }
            });
        }

        public void Input(string value, Action<string> onChange, float width = 0f)
        {
            var copy = NativeKit.CopyInactive(kit.Input, Parent);
            copy.name = "input";
            var field = copy.GetComponent<HBS_InputField>();
            NativeKit.SilenceInput(field);
            foreach (var helper in copy.GetComponents<MonoBehaviour>().Where(b => b.GetType().Name == "EnableIfEmpty"))
            {
                Destroy(helper);
            }
            copy.SetActive(true);
            field.characterLimit = 40;
            field.SetText(value ?? "");
            Size(copy, width, 30f);
            field.onValueChanged.AddListener(text =>
            {
                try
                {
                    onChange(text);
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }
            });
        }

        public void Row(Action content)
        {
            var row = new GameObject("row", typeof(RectTransform));
            row.transform.SetParent(Parent, false);
            var layout = row.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 6f;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.MiddleLeft;
            parents.Push(row.transform);
            try
            {
                content();
            }
            finally
            {
                parents.Pop();
            }
        }

        public void Tabs(IList<string> names, int index, Action<int> onChange)
        {
            Row(() =>
            {
                for (int i = 0; i < names.Count; i++)
                {
                    int tab = i;
                    string name = names[i].ToUpperInvariant();
                    string label = i == index ? $"<color=#FFCF66>{name}</color>" : name;
                    Button(label, () => onChange(tab));
                }
            });
        }

        public void Scroll(float height, Action content)
        {
            var view = new GameObject("scroll", typeof(RectTransform));
            view.transform.SetParent(Parent, false);
            Size(view, 0f, height);
            scroll = view.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40f;

            var viewport = new GameObject("viewport", typeof(RectTransform));
            var viewportRect = viewport.GetComponent<RectTransform>();
            viewportRect.SetParent(view.transform, false);
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = Vector2.zero;
            viewportRect.offsetMax = new Vector2(-14f, 0f);
            viewport.AddComponent<RectMask2D>();
            viewport.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.01f); // catches the scroll wheel

            var content2 = new GameObject("content", typeof(RectTransform));
            var contentRect = content2.GetComponent<RectTransform>();
            contentRect.SetParent(viewportRect, false);
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.offsetMin = contentRect.offsetMax = Vector2.zero;
            var layout = content2.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 4f;
            layout.padding = new RectOffset(0, 4, 0, 4);
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            content2.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.viewport = viewportRect;
            scroll.content = contentRect;

            if (kit.ScrollBar != null)
            {
                var bar = Instantiate(kit.ScrollBar.gameObject, view.transform, false);
                bar.name = "scrollbar";
                bar.SetActive(true);
                var barRect = bar.GetComponent<RectTransform>();
                barRect.anchorMin = new Vector2(1f, 0f);
                barRect.anchorMax = new Vector2(1f, 1f);
                barRect.pivot = new Vector2(1f, 0.5f);
                barRect.sizeDelta = new Vector2(10f, 0f);
                barRect.anchoredPosition = Vector2.zero;
                var scrollbar = bar.GetComponent<Scrollbar>();
                scrollbar.onValueChanged.RemoveAllListeners();
                scroll.verticalScrollbar = scrollbar;
                scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            }

            parents.Push(contentRect);
            try
            {
                content();
            }
            finally
            {
                parents.Pop();
            }
        }
    }
}
