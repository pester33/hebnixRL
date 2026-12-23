using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using PPModLoader;
using UnityEngine;
using UnityEngine.Rendering.PostProcessing;

namespace PP3D
{
    // Draws the world in perspective through the game's own cameras. Only the drawing changes: between frames the
    // cameras are put back, so the game's physics, lighting and effects carry on as usual.
    public class View3D : MonoBehaviour
    {
        public static View3D I;
        public bool On, Orbit;
        float yaw, pitch, wantYaw, wantPitch;
        Camera main, uiCam;
        readonly List<Camera> cams = new List<Camera>();
        Global scene, blocked;
        int uiLayers;
        float hintUntil;
        Vector3 lastMouse;
        GUIStyle label;
        readonly Extruder extruder = new Extruder(); public Extruder Blocks { get { return extruder; } }

        public bool Active { get { return On && main && Global.main; } }
        public Camera Main { get { return main; } }

        void Start()
        {
            On = PP3DPlugin.StartOn.Value;
            yaw = wantYaw = PP3DPlugin.Turn.Value; pitch = wantPitch = PP3DPlugin.Tilt.Value;
            Camera.onPreCull += c => Use(c);
            Camera.onPostRender += Restore;
        }

        public Pose3 PoseFor(Camera c)
        {
            if (Body.I && Body.I.On) return Body.I.View(c.aspect);
            var p = main.transform.position;
            return Pose3.Around(new Vector2(p.x, p.y), main.orthographicSize, c.aspect, yaw, pitch, Mathf.Clamp(PP3DPlugin.Fov.Value, 10f, 90f));
        }

        public void Use(Camera c)
        {
            if (!Active || !cams.Contains(c)) return;
            var p = PoseFor(c);
            c.worldToCameraMatrix = p.View();
            c.projectionMatrix = p.Projection();
            c.nonJitteredProjectionMatrix = c.projectionMatrix; c.cullingMatrix = c.projectionMatrix * c.worldToCameraMatrix;
        }

        void Restore(Camera c)
        {
            if (!cams.Contains(c)) return;
            c.ResetWorldToCameraMatrix(); c.ResetProjectionMatrix(); c.ResetCullingMatrix();
        }

        void Update()
        {
            if (Input.GetKeyDown(PP3DPlugin.ToggleKey.Value)) { On = !On; hintUntil = Time.unscaledTime + 3f; if (!On) SetOrbit(false); }
            if (On && !Body.I.On && Input.GetKeyDown(PP3DPlugin.OrbitKey.Value)) SetOrbit(!Orbit);
            if (On && Input.GetKeyDown(PP3DPlugin.ResetKey.Value))
            {
                bool tilted = Mathf.Abs(wantYaw) + Mathf.Abs(wantPitch) > 0.1f;
                wantYaw = tilted ? 0f : PP3DPlugin.Turn.Value; wantPitch = tilted ? 0f : PP3DPlugin.Tilt.Value;
            }
            var mouse = Input.mousePosition;
            if (Orbit)
            {
                if (Input.GetMouseButton(0) || Input.GetMouseButton(1))
                {
                    float k = 200f / Mathf.Max(1, Screen.height);
                    wantYaw = Mathf.Clamp(wantYaw + (mouse.x - lastMouse.x) * k, -65f, 65f);
                    wantPitch = Mathf.Clamp(wantPitch - (mouse.y - lastMouse.y) * k, -50f, 60f);
                }
                float sc = Input.mouseScrollDelta.y;
                if (sc != 0f) { PP3DPlugin.Thickness.Value = Mathf.Clamp(PP3DPlugin.Thickness.Value + sc * 0.05f, 0.05f, 3f); extruder.Resize(); }
                if (Input.GetKeyDown(KeyCode.Escape)) SetOrbit(false);
            }
            lastMouse = mouse;
            float s = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 12f);
            yaw = Mathf.Lerp(yaw, wantYaw, s); pitch = Mathf.Lerp(pitch, wantPitch, s);

            if (Global.main && (scene != Global.main || !main)) Setup();
            extruder.Solid = Body.I && Body.I.On; extruder.Tick(Active);
            Split();
        }

        void LateUpdate() { extruder.Follow(); }

        void Setup()
        {
            scene = Global.main; main = scene.camera ? scene.camera : Camera.main;
            cams.Clear(); uiLayers = 0; if (uiCam) Destroy(uiCam.gameObject);
            if (!main) return;
            cams.Add(main);
            foreach (var b in FindObjectsOfType<LightRenderCameraBehaviour>()) Add(b.GetComponent<Camera>());
            foreach (var b in FindObjectsOfType<FireCameraBehaviour>()) Add(b.GetComponent<Camera>());
            hintUntil = Time.unscaledTime + 8f;

            // menus drawn by the game camera would tilt with the world, so they get a flat camera of their own
            var flat = Resources.FindObjectsOfTypeAll<Canvas>().Where(c => c.gameObject.scene.IsValid() && c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceCamera && c.worldCamera == main).ToArray();
            foreach (var c in flat) if (c.gameObject.layer != 0) uiLayers |= 1 << c.gameObject.layer;
            if (uiLayers != 0)
            {
                var go = new GameObject("PP 3D menus"); go.transform.SetParent(main.transform, false);
                uiCam = go.AddComponent<Camera>(); uiCam.CopyFrom(main);
                uiCam.clearFlags = CameraClearFlags.Depth; uiCam.depth = main.depth + 5; uiCam.cullingMask = uiLayers; uiCam.enabled = false;
            }
            Log.Info("PP 3D: " + cams.Count + " cameras, " + flat.Length + " flat menus" + (uiLayers == 0 ? "" : " on layers " + uiLayers) + ", " + main.pixelWidth + "x" + main.pixelHeight + ".");
        }
        void Add(Camera c) { if (c && !cams.Contains(c)) cams.Add(c); }

        bool split;
        void Split()
        {
            if (!main || !uiCam) { split = false; return; }
            if (Active) { uiCam.orthographicSize = main.orthographicSize; uiCam.aspect = main.aspect; }
            if (split == Active) return;
            split = Active; uiCam.enabled = split;
            if (split) main.cullingMask &= ~uiLayers; else main.cullingMask |= uiLayers;
        }

        public void StopOrbit() { if (Orbit) SetOrbit(false); }
        void SetOrbit(bool v)
        {
            Orbit = v;
            try
            {
                if (blocked) { blocked.RemoveUiBlocker(); blocked = null; }
                if (v && Global.main) { blocked = Global.main; blocked.AddUiBlocker(); }
            }
            catch { blocked = null; }
        }

        public bool ScreenToWorld(Vector3 px, out Vector2 w)
        {
            return PoseFor(main).ToPlane(px.x / Mathf.Max(1, main.pixelWidth), px.y / Mathf.Max(1, main.pixelHeight), out w);
        }
        public bool WorldToScreen(Vector3 w, out Vector2 px)
        {
            bool ok;
            if (Active) ok = PoseFor(main).ToScreen(w, out px);
            else { var c = main.transform.position; float h = main.orthographicSize; px = new Vector2(((w.x - c.x) / (h * main.aspect) + 1f) / 2f, ((w.y - c.y) / h + 1f) / 2f); ok = true; }
            px = new Vector2(px.x * main.pixelWidth, px.y * main.pixelHeight);
            return ok;
        }

        void OnGUI()
        {
            if (!Global.main || Body.I.On) return;
            string t = null;
            if (Orbit) t = "<b>Free look</b>   drag = turn   scroll = depth (" + PP3DPlugin.Thickness.Value.ToString("0.00") + ")   " + PP3DPlugin.OrbitKey.Value + " = done";
            else if (Time.unscaledTime < hintUntil) t = "<b>PP 3D " + (On ? "on" : "off") + "</b>   " + PP3DPlugin.ToggleKey.Value + " = on/off   " + PP3DPlugin.OrbitKey.Value + " = free look   " + PP3DPlugin.ResetKey.Value + " = straight / tilted   " + PP3DPlugin.BodyKey.Value + " = first person   " + PP3DPlugin.VrKey.Value + " = VR";
            if (t != null) Bar(t, 46);
        }

        public void Bar(string t, float fromBottom)
        {
            if (label == null) { label = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 14 }; label.normal.textColor = Color.white; }
            var size = label.CalcSize(new GUIContent(t));
            var r = new Rect((Screen.width - size.x) / 2f - 12, Screen.height - fromBottom, size.x + 24, 30);
            GUI.color = new Color(0, 0, 0, 0.75f); GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = Color.white;
            GUI.Label(new Rect(r.x + 12, r.y + 5, size.x + 4, 24), t, label);
        }
    }

    static class Hooks
    {
        public static void Apply()
        {
            var h = new Harmony("pester.pp3d"); int n = 0;
            foreach (var m in AccessTools.GetDeclaredMethods(typeof(Camera)))
            {
                string post = m.Name == "ScreenToWorldPoint" ? "ToWorld" : m.Name == "WorldToScreenPoint" ? "ToScreen" : null;
                if (post == null) continue;
                try { h.Patch(m, null, new HarmonyMethod(typeof(Hooks), post)); n++; } catch (System.Exception e) { Log.Error("PP 3D mouse: " + e.Message); }
            }
            try { h.Patch(AccessTools.Method(typeof(PostProcessLayer), "OnPreCull"), null, new HarmonyMethod(typeof(Hooks), "AfterEffects")); }
            catch (System.Exception e) { Log.Error("PP 3D effects: " + e.Message); }
            foreach (var m in new[] { "Held", "Down", "Up" })
                try { h.Patch(AccessTools.Method(typeof(InputSystem), m), new HarmonyMethod(typeof(Hooks), "KeysForBody"), null); } catch (System.Exception e) { Log.Error("PP 3D keys: " + e.Message); }
            try { h.Patch(AccessTools.PropertySetter(typeof(PhysicalBehaviour), "ShowOutline"), new HarmonyMethod(typeof(Hooks), "Outline"), null); } catch (System.Exception e) { Log.Error("PP 3D outline: " + e.Message); }
            if (n == 0) Log.Error("PP 3D: the mouse won't line up in the tilted view.");
        }

        // the green outline follows the hidden mouse, which means nothing in first person
        static void Outline(ref bool __0) { if (Body.I && Body.I.On) __0 = false; }

        // the mouse has to point at what's drawn under it, also when the view is tilted
        static void ToWorld(Camera __instance, Vector3 __0, ref Vector3 __result)
        {
            var v = View3D.I; Vector2 w;
            if (Body.I && Body.I.On && v && __instance == v.Main) { w = Body.I.Ahead; __result.x = w.x; __result.y = w.y; }
            else if (v && v.Active && __instance == v.Main && v.ScreenToWorld(__0, out w)) { __result.x = w.x; __result.y = w.y; }
        }
        static void ToScreen(Camera __instance, Vector3 __0, ref Vector3 __result)
        {
            var v = View3D.I; Vector2 p;
            if (v && v.Active && __instance == v.Main && v.WorldToScreen(__0, out p)) { __result.x = p.x; __result.y = p.y; }
        }
        // in first person W A S D and the mouse are yours, so the game only gets a few of its own keys
        static bool KeysForBody(string __0, ref bool __result, System.Reflection.MethodBase __originalMethod)
        {
            var b = Body.I; if (!b || !b.On) return true;
            if (__0 == "toybox") { __result = false; return false; } // Tab is your own menu key in here
            if (b.Menu) return true;
            if (b.Spawning && __originalMethod.Name == "Up" && __0 == b.SpawnKey) { b.Spawning = false; __result = true; return false; }
            if (__0 == "time" || __0 == "slowmo" || __0 == "undo" || __0 == "pause" || __0 == "toggleUi") return __0 != "time" || !b.UsesSpace;
            __result = false; return false;
        }
        // the effects reset the camera at the start of each frame, so set it again afterwards
        static void AfterEffects(PostProcessLayer __instance) { if (View3D.I) View3D.I.Use(__instance.GetComponent<Camera>()); }
    }
}
