using System.Collections.Generic;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>What the last match did to the company, shown on the after-action screen.</summary>
    internal class CompanyReport : MonoBehaviour
    {
        private const float ReferenceHeight = 1080f;
        private const int WindowId = 0x0C0B0B;

        private List<string> lines;
        private string title;
        private Rect window = new Rect(20, 120, 520, 10);
        private GUIStyle wrap;

        public void Show(string companyName, List<string> report)
        {
            title = $"{companyName}: mission report";
            lines = report;
        }

        private void OnGUI()
        {
            if (lines == null)
            {
                return;
            }
            if (wrap == null)
            {
                wrap = new GUIStyle(GUI.skin.label) { wordWrap = true };
            }
            float scale = Screen.height / ReferenceHeight;
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            window.height = 10f;
            window = GUILayout.Window(WindowId, window, Draw, title);
            GUI.matrix = previous;
        }

        private void Draw(int id)
        {
            foreach (string line in lines)
            {
                GUILayout.Label(line, wrap);
            }
            GUILayout.Label("Salvage picks, repairs, refits, training and the store are in the Company window in the lobby.", wrap);
            if (GUILayout.Button("Close"))
            {
                lines = null;
            }
            GUI.DragWindow();
        }
    }
}
