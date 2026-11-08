using BattleTech.UI;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>"Join by address or code" on the multiplayer lobby browser (spec/18 decision 3).</summary>
    internal sealed class JoinWindow : MonoBehaviour
    {
        private const float ReferenceHeight = 1080f;
        private const int WindowId = 0x0C0B0F;

        private GameBrowser browser;
        private Rect window = new Rect(40, 140, 420, 10);
        private bool shown;
        private string input = "";
        private GUIStyle wrap;

        public void Bind(GameBrowser gameBrowser)
        {
            browser = gameBrowser;
        }

        /// <summary>Open with a code already filled in (Steam Join Game).</summary>
        public void ShowWith(string code)
        {
            input = code;
            shown = true;
        }

        private void Update()
        {
            DirectJoin.Update();
        }

        private void OnDisable()
        {
            DirectJoin.Cancel();
        }

        private void OnGUI()
        {
            if (browser == null || !browser.isActiveAndEnabled)
            {
                return;
            }
            UiSkin.Use();
            if (wrap == null)
            {
                wrap = new GUIStyle(GUI.skin.label) { wordWrap = true, richText = true };
            }
            float scale = Screen.height / ReferenceHeight;
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            if (shown)
            {
                window.height = 10f;
                window = GUILayout.Window(WindowId, window, Draw, "Join by address or code");
                UiGuard.Cover(WindowId, window, scale);
            }
            else
            {
                var button = new Rect(window.x, window.y, 300, 34);
                UiGuard.Cover(WindowId, button, scale);
                if (GUI.Button(button, "Join by address or code"))
                {
                    shown = true;
                }
            }
            GUI.matrix = previous;
        }

        private void Draw(int id)
        {
            GUILayout.Label("Paste the address (like 203.0.113.7:16052) or the join code (like KX7M-4Q2P-DAB) from the host's Co-op window. Test checks the host can be reached without joining.", UiSkin.Muted);
            GUI.SetNextControlName("CoopJoinInput");
            input = GUILayout.TextField(input ?? "", 64);
            GUILayout.BeginHorizontal();
            GUI.enabled = !DirectJoin.Waiting;
            bool enter = Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Return
                         && GUI.GetNameOfFocusedControl() == "CoopJoinInput";
            if (GUILayout.Button("Join") || (enter && GUI.enabled))
            {
                DirectJoin.Start(browser, input);
            }
            if (GUILayout.Button("Test"))
            {
                DirectJoin.Start(browser, input, test: true);
            }
            GUI.enabled = true;
            if (GUILayout.Button(DirectJoin.Waiting ? "Stop" : "Close"))
            {
                if (DirectJoin.Waiting)
                {
                    DirectJoin.Cancel();
                }
                else
                {
                    shown = false;
                }
            }
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(DirectJoin.Status))
            {
                GUILayout.Label(UiSkin.Color(UiSkin.AccentHex, DirectJoin.Status), wrap);
            }
            GUI.DragWindow();
        }
    }
}
