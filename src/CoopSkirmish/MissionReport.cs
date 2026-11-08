using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// After-action window for co-op missions: who killed what, damage per unit, and
    /// (with a company deployed) what the mission did to the company.
    /// </summary>
    internal class MissionReport : MonoBehaviour
    {
        private const float ReferenceHeight = 1080f;
        private const int WindowId = 0x0C0B0B;
        private static readonly string[] Tabs = { "Combat", "Company" };

        private List<string> companyLines;
        private string companyName;
        private bool shown;
        private int tab;
        private Vector2 scroll;
        private Rect window = new Rect(20, 110, 760, 10);
        private GUIStyle wrap;

        public void Show(string company, List<string> report)
        {
            companyName = company;
            companyLines = report;
            tab = CombatLog.HasData ? 0 : 1;
            shown = CombatLog.HasData || report != null;
        }

        private void OnGUI()
        {
            if (!shown)
            {
                return;
            }
            UiSkin.Use();
            if (wrap == null)
            {
                wrap = new GUIStyle(GUI.skin.label) { wordWrap = true };
            }
            float scale = Screen.height / ReferenceHeight;
            var previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            window.height = 10f;
            window = GUILayout.Window(WindowId, window, Draw, "Mission report");
            UiGuard.Cover(WindowId, window, scale);
            GUI.matrix = previous;
        }

        private void Draw(int id)
        {
            bool both = CombatLog.HasData && companyLines != null;
            if (both)
            {
                tab = GUILayout.Toolbar(tab, Tabs, GUILayout.Width(260));
            }
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(560));
            if (tab == 0 && CombatLog.HasData)
            {
                DrawCombat();
            }
            else if (companyLines != null)
            {
                DrawCompany();
            }
            GUILayout.EndScrollView();
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close", GUILayout.Width(120)))
            {
                shown = false;
            }
            GUILayout.EndHorizontal();
            GUI.DragWindow();
        }

        private void DrawCompany()
        {
            GUILayout.Label(companyName, UiSkin.Section);
            foreach (string line in companyLines)
            {
                GUILayout.Label(line, wrap);
            }
            GUILayout.Label("Salvage picks, repairs, refits, training and the store are in the Company window in the lobby.", UiSkin.Muted);
        }

        private void DrawCombat()
        {
            var all = CombatLog.Units.ToList();
            var allies = all.Where(u => u.Friendly && !u.IsStructure).ToList();
            var enemies = all.Where(u => !u.Friendly && !u.IsStructure).ToList();

            var best = allies.OrderByDescending(u => u.Kills).ThenByDescending(u => u.DamageDealt).FirstOrDefault();
            if (best != null && (best.Kills > 0 || best.DamageDealt > 0))
            {
                GUILayout.BeginVertical(UiSkin.PanelBox);
                GUILayout.Label($"{UiSkin.Color(UiSkin.AccentHex, "<b>Top gun</b>")}   {Who(best)} — " +
                                $"{Plural(best.Kills, "kill")}, {best.DamageDealt:0} damage", wrap);
                GUILayout.Label($"Your side: {Plural(enemies.Count(u => u.Destroyed), "enemy unit")} destroyed, " +
                                $"{allies.Count(u => u.Destroyed)} of {allies.Count} lost, " +
                                $"{allies.Sum(u => u.DamageDealt):0} damage dealt, {allies.Sum(u => u.DamageTaken):0} taken.", UiSkin.Muted);
                GUILayout.EndVertical();
            }

            DrawTable("Allied units", allies.OrderBy(u => u.Owner).ThenByDescending(u => u.Kills).ToList());
            DrawTable("Opposing units", enemies.OrderByDescending(u => u.Kills).ThenByDescending(u => u.DamageDealt).ToList());

            GUILayout.Label("Kill feed", UiSkin.Section);
            if (CombatLog.Kills.Count == 0)
            {
                GUILayout.Label("Nothing was destroyed.", UiSkin.Muted);
            }
            foreach (var kill in CombatLog.Kills)
            {
                var killer = CombatLog.Find(kill.Killer);
                var victim = CombatLog.Find(kill.Victim);
                string by = killer == null ? UiSkin.Color(UiSkin.MutedHex, "Unknown") : Who(killer);
                string target = victim == null ? "?" : Side(victim, victim.Name + (string.IsNullOrEmpty(victim.Pilot) ? "" : $" ({victim.Pilot})"));
                GUILayout.BeginHorizontal();
                GUILayout.Label(UiSkin.Color(UiSkin.MutedHex, $"R{kill.Round}"), UiSkin.Cell, GUILayout.Width(34));
                GUILayout.Label($"{by}  destroyed  {target}  {UiSkin.Color(UiSkin.MutedHex, "— " + kill.How)}", wrap);
                GUILayout.EndHorizontal();
            }
        }

        private static void DrawTable(string title, List<UnitRecord> rows)
        {
            GUILayout.Label(title, UiSkin.Section);
            if (rows.Count == 0)
            {
                GUILayout.Label("None.", UiSkin.Muted);
                return;
            }
            GUILayout.BeginVertical(UiSkin.PanelBox);
            Row(UiSkin.HeadCell, "Player", "Unit", "Pilot", "Kills", "Damage", "Taken", "Status");
            foreach (var unit in rows)
            {
                string owner = unit.Local ? UiSkin.Color(UiSkin.AccentHex, "<b>You</b>") : unit.Owner;
                string kills = unit.Kills + (unit.StructuresDestroyed > 0 ? $" +{unit.StructuresDestroyed}b" : "");
                string status = unit.Destroyed ? UiSkin.Color(UiSkin.BadHex, "Destroyed") : UiSkin.Color(UiSkin.GoodHex, "Operational");
                Row(UiSkin.Cell, owner, unit.Name, unit.Pilot ?? "", kills, unit.DamageDealt.ToString("0"),
                    unit.DamageTaken.ToString("0"), status);
            }
            GUILayout.EndVertical();
        }

        private static readonly float[] Widths = { 120, 200, 110, 54, 64, 56, 90 };

        private static void Row(GUIStyle style, params string[] cells)
        {
            GUILayout.BeginHorizontal();
            for (int i = 0; i < cells.Length; i++)
            {
                GUILayout.Label(cells[i], style, GUILayout.Width(Widths[i]));
            }
            GUILayout.EndHorizontal();
        }

        private static string Who(UnitRecord unit)
        {
            string pilot = string.IsNullOrEmpty(unit.Pilot) ? unit.Name : $"{unit.Pilot} ({unit.Name})";
            string owner = unit.Local ? "you" : unit.Owner;
            return Side(unit, string.IsNullOrEmpty(owner) ? pilot : $"{pilot}, {owner}");
        }

        private static string Side(UnitRecord unit, string text) =>
            UiSkin.Color(unit.Local ? UiSkin.AccentHex : unit.Friendly ? "#8FD3FF" : UiSkin.BadHex, text);

        private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
    }
}
