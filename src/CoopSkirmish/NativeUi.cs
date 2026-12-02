using System;
using BattleTech.UI;
using BattleTech.UI.TMProWrapper;
using Harmony;
using UnityEngine;
using UnityEngine.Events;

namespace CoopSkirmish
{
    /// <summary>
    /// Small helpers for building mod UI out of the game's own uGUI pieces (spec/22).
    /// Everything here uses the game's public widgets; private fields are reached through
    /// Traverse and every such use fails soft, so a game update falls back instead of breaking.
    /// </summary>
    internal static class NativeUi
    {
        /// <summary>
        /// A copy of an existing game button next to it, with its own label and click action.
        /// The copy's inspector-wired listeners (which would press the original's button name)
        /// are switched off, so it only does what onClick says.
        /// </summary>
        public static HBSButtonBase CloneButton(HBSButtonBase source, string name, string text, Action onClick)
        {
            if (source == null)
            {
                return null;
            }
            var copy = UnityEngine.Object.Instantiate(source.gameObject, source.transform.parent);
            copy.name = name;
            var button = copy.GetComponent<HBSButtonBase>();
            Silence(button.OnClicked);
            Silence(button.OnDoubleClicked);
            button.OnClicked.AddListener(() => onClick());
            button.SetText(text);
            button.SetState(ButtonState.Enabled, forced: true);
            copy.SetActive(true);
            return button;
        }

        /// <summary>Turn off an event's inspector listeners and drop its runtime ones.</summary>
        public static void Silence(UnityEventBase unityEvent)
        {
            if (unityEvent == null)
            {
                return;
            }
            for (int i = 0; i < unityEvent.GetPersistentEventCount(); i++)
            {
                unityEvent.SetPersistentListenerState(i, UnityEventCallState.Off);
            }
            unityEvent.RemoveAllListeners();
        }

        /// <summary>Relabel one of a popup's buttons (GenericPopup only names its input button "Confirm").</summary>
        public static void RenameButton(GenericPopup popup, string from, string to)
        {
            try
            {
                var buttons = Traverse.Create(popup).Field("buttons").GetValue<System.Collections.Generic.List<HBSButton>>();
                var button = buttons?.Find(b => b != null && b.GetText() == from);
                button?.SetText(to);
            }
            catch (Exception ex)
            {
                Log.Info($"UI: could not relabel popup button {from}: {ex.GetBaseException().Message}");
            }
        }

        /// <summary>Put text into a popup's input field (ShowInput always clears it).</summary>
        public static void SetInput(GenericPopup popup, string text)
        {
            try
            {
                Traverse.Create(popup).Field("_inputField").GetValue<HBS_InputField>()?.SetText(text ?? "");
            }
            catch (Exception ex)
            {
                Log.Info($"UI: could not fill the popup input: {ex.GetBaseException().Message}");
            }
        }

        private static GenericPopup modal;

        /// <summary>
        /// True while a confirmation from Confirm() is up. IMGUI always draws over uGUI, so the
        /// mod's own windows hide while it is open; otherwise they would cover it.
        /// </summary>
        public static bool ModalOpen => Open(modal);

        /// <summary>The game's popup asking to confirm an action: [yes] does it, Cancel or Escape doesn't.</summary>
        public static void Confirm(string title, string body, string yes, Action onYes)
        {
            if (ModalOpen)
            {
                modal.Abort(forcePool: true);
            }
            modal = GenericPopupBuilder.Create(title, body)
                .AddButton("Cancel")
                .AddButton(yes, () =>
                {
                    try
                    {
                        onYes();
                    }
                    catch (Exception ex)
                    {
                        Log.Error(ex);
                    }
                })
                .CancelOnEscape()
                .Render();
        }

        /// <summary>True while this popup is still on screen (popups are pooled, not destroyed).</summary>
        public static bool Open(GenericPopup popup) => popup != null && popup.gameObject != null && popup.gameObject.activeInHierarchy;
    }
}
