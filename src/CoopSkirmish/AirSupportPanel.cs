using System.Collections.Generic;
using BattleTech;
using BattleTech.UI;
using UnityEngine;

namespace CoopSkirmish
{
    /// <summary>
    /// In-combat panel for calling aerospace support (spec/15). Aiming uses the ground point at
    /// the centre of the screen, so the player pans the camera to place the marker; no map
    /// clicks are taken from the game's own input handling.
    /// </summary>
    internal sealed class AirSupportPanel : MonoBehaviour
    {
        private const float ReferenceHeight = 1080f;
        private const int WindowId = 0x0C0B0D;
        private const int RingPoints = 48;

        private CombatHUD hud;
        private CombatGameState combat;
        private Rect window = new Rect(20, 600, 300, 10);
        private bool hidden;
        private AirMission? aiming;
        private string message;
        private float messageUntil;
        private GameObject marker;
        private readonly List<LineRenderer> rings = new List<LineRenderer>();
        private GUIStyle wrap;
        private Vector3 aimPoint;
        private Vector3 aimDirection = Vector3.forward;
        private bool aimValid;

        public void Bind(CombatHUD combatHud, CombatGameState combatGameState)
        {
            hud = combatHud;
            combat = combatGameState;
        }

        private AbstractActor Caller
        {
            get
            {
                if (combat == null || hud == null || !CoopMatch.IsCoop(combat))
                {
                    return null;
                }
                var actor = hud.SelectedActor;
                var local = combat.LocalPlayerTeam;
                if (actor == null || local == null || actor.team != local || actor.IsDead || actor.HasActivatedThisRound)
                {
                    return null;
                }
                if (combat.TurnDirector?.ActiveTurnActor != local || (combat.StackManager?.IsAnyOrderActive ?? true))
                {
                    return null;
                }
                return actor;
            }
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F9))
            {
                hidden = !hidden;
            }
            if (aiming.HasValue && Caller == null)
            {
                StopAiming();
            }
            if (aiming.HasValue)
            {
                UpdateAim();
            }
        }

        private void OnGUI()
        {
            if (hidden || Caller == null)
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
            window = GUILayout.Window(WindowId, window, Draw, "Air support (F9)");
            UiGuard.Cover(WindowId, window, scale);
            GUI.matrix = previous;
        }

        private void Draw(int id)
        {
            var caller = Caller;
            if (caller == null)
            {
                return;
            }
            if (aiming.HasValue)
            {
                DrawAiming(caller, aiming.Value);
            }
            else
            {
                foreach (AirMission mission in new[] { AirMission.Recon, AirMission.Bombing })
                {
                    int left = AirSupport.Remaining(combat, caller.team.GUID, mission);
                    GUI.enabled = left > 0;
                    if (GUILayout.Button($"{AirSupport.Label(mission)}  ({left} left)"))
                    {
                        aiming = mission;
                        message = null;
                    }
                    GUI.enabled = true;
                }
                GUILayout.Label("Uses are per player per mission. Calling is a free radio action for the selected mech.", UiSkin.Muted);
            }
            if (!string.IsNullOrEmpty(message) && Time.unscaledTime < messageUntil)
            {
                GUILayout.Label(UiSkin.Color(UiSkin.AccentHex, message), wrap);
            }
            GUI.DragWindow();
        }

        private void DrawAiming(AbstractActor caller, AirMission mission)
        {
            GUILayout.Label($"<b>{AirSupport.Label(mission)}</b>", wrap);
            GUILayout.Label(mission == AirMission.Recon
                ? $"Pan the camera to centre the ring. Enemies inside it ({AirSupport.ReconRadius:0} m) become sensor contacts for your side until the end of next round."
                : $"Pan the camera to centre the line; rotate the camera to turn it. {AirSupport.BombImpacts} bombs fall along it and hit everything nearby, friends included.",
                UiSkin.Muted);
            if (mission == AirMission.Bombing)
            {
                float range = AirSupport.Flat(aimPoint - caller.CurrentPosition).magnitude;
                GUILayout.Label(range > AirSupport.MaxBombRange
                    ? UiSkin.Color(UiSkin.BadHex, $"Out of range: {range:0} m (max {AirSupport.MaxBombRange:0} m)")
                    : $"Range {range:0} m", wrap);
                if (FriendlyInBlast(caller))
                {
                    GUILayout.Label(UiSkin.Color(UiSkin.BadHex, "<b>Danger close:</b> friendly units are in the target area."), wrap);
                }
            }
            GUILayout.BeginHorizontal();
            GUI.enabled = aimValid;
            if (GUILayout.Button("Call it in"))
            {
                if (AirSupport.Call(caller, mission, aimPoint, aimDirection, out string error))
                {
                    Say(mission == AirMission.Recon ? "Recon flight inbound." : "Bombers inbound.");
                }
                else
                {
                    Say(error);
                }
                StopAiming();
            }
            GUI.enabled = true;
            if (GUILayout.Button("Cancel"))
            {
                StopAiming();
            }
            GUILayout.EndHorizontal();
        }

        private bool FriendlyInBlast(AbstractActor caller)
        {
            foreach (var actor in combat.AllActors)
            {
                if (actor.IsDead || actor.team == null || !combat.HostilityMatrix.IsFriendly(caller.team.GUID, actor.team.GUID))
                {
                    continue;
                }
                for (int i = 0; i < AirSupport.BombImpacts; i++)
                {
                    var impact = aimPoint + aimDirection * ((i - (AirSupport.BombImpacts - 1) / 2f) * AirSupport.BombLineSpacing);
                    if (AirSupport.Flat(actor.CurrentPosition - impact).magnitude <= AirSupport.BlastRadius + AirSupport.BombScatter)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private void Say(string text)
        {
            message = text;
            messageUntil = Time.unscaledTime + 6f;
        }

        // The ground under the centre of the screen, found by stepping along the camera ray.
        private void UpdateAim()
        {
            var camera = Camera.main;
            if (camera == null || combat?.MapMetaData == null)
            {
                aimValid = false;
                return;
            }
            var ray = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            aimValid = false;
            for (float t = 0f; t < 3000f; t += 4f)
            {
                var p = ray.GetPoint(t);
                if (Mathf.Abs(p.x) >= 1024f || Mathf.Abs(p.z) >= 1024f)
                {
                    continue;
                }
                if (p.y <= combat.MapMetaData.GetLerpedHeightAt(p))
                {
                    aimPoint = AirSupport.Ground(combat, p);
                    aimValid = true;
                    break;
                }
            }
            var forward = AirSupport.Flat(camera.transform.forward);
            aimDirection = forward.sqrMagnitude > 0.001f ? forward.normalized : Vector3.forward;
            DrawMarker();
        }

        private void DrawMarker()
        {
            if (!aimValid)
            {
                if (marker != null)
                {
                    marker.SetActive(false);
                }
                return;
            }
            bool bombing = aiming == AirMission.Bombing;
            int count = bombing ? AirSupport.BombImpacts : 1;
            EnsureRings(count, bombing ? new Color(1f, 0.35f, 0.25f, 0.9f) : new Color(0.95f, 0.66f, 0f, 0.9f));
            marker.SetActive(true);
            for (int i = 0; i < rings.Count; i++)
            {
                bool active = i < count;
                rings[i].gameObject.SetActive(active);
                if (!active)
                {
                    continue;
                }
                var center = bombing
                    ? aimPoint + aimDirection * ((i - (count - 1) / 2f) * AirSupport.BombLineSpacing)
                    : aimPoint;
                float radius = bombing ? AirSupport.BlastRadius : AirSupport.ReconRadius;
                for (int k = 0; k < RingPoints; k++)
                {
                    float angle = k * Mathf.PI * 2f / RingPoints;
                    var p = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
                    rings[i].SetPosition(k, AirSupport.Ground(combat, p) + Vector3.up * 2f);
                }
            }
        }

        private void EnsureRings(int count, Color color)
        {
            if (marker == null)
            {
                marker = new GameObject("CoopAirSupportMarker");
            }
            var material = rings.Count > 0 ? rings[0].sharedMaterial : new Material(Shader.Find("Sprites/Default"));
            while (rings.Count < count)
            {
                var child = new GameObject("Ring" + rings.Count);
                child.transform.SetParent(marker.transform, false);
                var line = child.AddComponent<LineRenderer>();
                line.sharedMaterial = material;
                line.useWorldSpace = true;
                line.loop = true;
                line.positionCount = RingPoints;
                line.widthMultiplier = 2f;
                rings.Add(line);
            }
            foreach (var ring in rings)
            {
                ring.startColor = color;
                ring.endColor = color;
            }
        }

        private void StopAiming()
        {
            aiming = null;
            if (marker != null)
            {
                marker.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            if (marker != null)
            {
                Destroy(marker);
            }
        }
    }
}
