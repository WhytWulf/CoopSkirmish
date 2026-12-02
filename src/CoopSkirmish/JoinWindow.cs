using System.Collections.Generic;
using System.Linq;
using System.Text;
using BattleTech.UI;
using Harmony;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// "Join a game" on the multiplayer lobby browser: Steam friends hosting, or an address or
    /// code (spec/18 decision 3). Since 0.24.0 it is the game's own popup, opened from a copy of
    /// the browser's Join button (spec/22 step 1). If that button cannot be found, a plain
    /// launcher button is drawn instead.
    /// </summary>
    internal sealed class JoinWindow : MonoBehaviour
    {
        private const string InputLabel = "Address or join code";
        private const int MaxFriendButtons = 2;

        private GameBrowser browser;
        private GenericPopup popup;
        private HBSButtonBase launcher;
        private bool fallbackLauncher;
        private List<SteamInvites.HostingFriend> hosting = new List<SteamInvites.HostingFriend>();
        private float hostingReadAt = -100f;
        private string shownBody;

        public void Bind(GameBrowser gameBrowser)
        {
            browser = gameBrowser;
            if (launcher == null && !fallbackLauncher)
            {
                AddLauncher();
            }
        }

        /// <summary>Open with a code already filled in (Steam Join Game).</summary>
        public void ShowWith(string code)
        {
            Show(code);
        }

        private void AddLauncher()
        {
            try
            {
                var join = Traverse.Create(browser).Field("_joinGameButton").GetValue<HBSDOTweenButton>();
                launcher = NativeUi.CloneButton(join, "coop_joinByCode", "JOIN BY CODE / STEAM", () => Show(""));
            }
            catch (System.Exception ex)
            {
                Log.Info($"UI: could not copy the browser's Join button: {ex.GetBaseException().Message}");
            }
            fallbackLauncher = launcher == null;
            if (fallbackLauncher)
            {
                Log.Info("UI: the browser's Join button was not found; using the plain Join a game button.");
            }
        }

        private void Show(string code)
        {
            if (NativeUi.Open(popup))
            {
                NativeUi.SetInput(popup, code);
                return;
            }
            ReadHosting(force: true);
            var builder = GenericPopupBuilder.Create("Join a co-op game", Body());
            foreach (var friend in hosting.Take(MaxFriendButtons))
            {
                var target = friend;
                builder.AddButton($"Join {target.Name}", () => DirectJoin.StartSteam(browser, target.Id, target.Name), closeOnPress: false);
            }
            builder.AddInput(InputLabel, text => DirectJoin.Start(browser, text), "203.0.113.7:16052 or KX7M-4Q2P-DAB", alphanumeric: false);
            builder.ButtonSettings.Find(b => b.Content == "Confirm").CloseOnPress = false;
            builder.AddButton("Test", () => DirectJoin.Start(browser, popup?.InputText, test: true), closeOnPress: false);
            builder.AddButton("Refresh", () => Reopen(), closeOnPress: false);
            builder.AddButton("Close", () => DirectJoin.Cancel());
            builder.CancelOnEscape();
            builder.SetOnClose(() => popup = null);
            popup = builder.Render();
            NativeUi.RenameButton(popup, "Confirm", "Join");
            NativeUi.SetInput(popup, code);
            UiProbe.Dump("Generic popup", popup.transform);
            shownBody = null;
        }

        // Rebuild the popup so new Steam hosts get buttons; the typed text is kept.
        private void Reopen()
        {
            string typed = popup?.InputText ?? "";
            if (NativeUi.Open(popup))
            {
                popup.Abort(forcePool: true);
            }
            popup = null;
            Show(typed);
        }

        private void ReadHosting(bool force)
        {
            if (!SteamBridge.Available)
            {
                hosting.Clear();
                return;
            }
            if (force || Time.unscaledTime - hostingReadAt > 5f)
            {
                hosting = SteamInvites.HostingFriends();
                hostingReadAt = Time.unscaledTime;
            }
        }

        private string Body()
        {
            var text = new StringBuilder();
            if (SteamBridge.Available)
            {
                text.AppendLine($"<color={UiSkin.AccentHex}>STEAM FRIENDS HOSTING</color>");
                if (hosting.Count == 0)
                {
                    text.AppendLine("None right now. A friend shows here while they host a co-op lobby with \"Let Steam friends join\" ticked.");
                }
                foreach (var friend in hosting)
                {
                    text.AppendLine(friend.Name);
                }
                if (hosting.Count > MaxFriendButtons)
                {
                    text.AppendLine($"<color={UiSkin.MutedHex}>Only the first {MaxFriendButtons} have Join buttons; ask the others for their join code.</color>");
                }
                text.AppendLine();
            }
            text.AppendLine("Or paste the address (like 203.0.113.7:16052) or the join code (like KX7M-4Q2P-DAB) from the host's Co-op window. Test checks the host can be reached without joining.");
            if (!string.IsNullOrEmpty(DirectJoin.Status))
            {
                text.AppendLine();
                text.Append($"<color={UiSkin.AccentHex}>{DirectJoin.Status}</color>");
            }
            return text.ToString();
        }

        private void Update()
        {
            DirectJoin.Update();
            if (!NativeUi.Open(popup))
            {
                return;
            }
            ReadHosting(force: false);
            string body = Body();
            if (body != shownBody)
            {
                popup.TextContent = body;
                shownBody = body;
            }
        }

        private void OnDisable()
        {
            DirectJoin.Cancel();
            if (NativeUi.Open(popup))
            {
                popup.Abort(forcePool: true);
            }
            popup = null;
        }

        // Only when the browser's Join button could not be copied.
        private void OnGUI()
        {
            if (!fallbackLauncher || browser == null || !browser.isActiveAndEnabled || NativeUi.Open(popup))
            {
                return;
            }
            UiSkin.Use();
            float scale = Screen.height / 1080f;
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            var button = new Rect(40, 140, 300, 34);
            UiGuard.Cover(0x0C0B0F, button, scale);
            if (GUI.Button(button, "Join a game"))
            {
                Show("");
            }
            GUI.matrix = previous;
        }
    }
}
