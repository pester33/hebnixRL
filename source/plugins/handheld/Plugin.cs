using System;
using System.Reflection;
using HarmonyLib;
using PPModLoader;
using UnityEngine;

namespace PPHandheld
{
    [PPPlugin("pester.pphandheld", "Handheld", "1.0.0")]
    public class HandheldPlugin : PPPlugin
    {
        public static Controls C;
        Setting<float> windowScale, menuScale;
        // added in PPModLoader 2.0.1; everything else works without it
        static readonly FieldInfo uiScale = typeof(Main).GetField("UiScale");
        static readonly MethodInfo toggleWindow = typeof(Main).GetMethod("ToggleWindow");
        IDevice device;
        float nextScale, toast; bool seen;
        Global scaled; Vector2 applied;

        void Awake()
        {
            var speed = Settings.Bind("Controls", "CursorSpeed", 1f, "How fast the left stick moves the cursor (0.5 = half, 2 = double)");
            var dead = Settings.Bind("Controls", "StickDeadzone", 0.18f, "Raise this if the cursor moves by itself (0 to 0.9)");
            windowScale = Settings.Bind("Screen", "ModWindowScale", 1.5f, "Size of the PPModLoader and Multiplayer windows (1 = normal)");
            menuScale = Settings.Bind("Screen", "GameMenuScale", 1.2f, "Size of the game's own menus (1 = normal)");
            device = new WindowsDevice(Mathf.Clamp(dead.Value, 0f, .9f));
            C = new Controls(device) { CursorSpeed = Mathf.Clamp(speed.Value, .1f, 5f), InMenu = InMenu };
            C.OpenLoader = () => { if (toggleWindow != null) toggleWindow.Invoke(null, null); else { device.Key(0x76, true); device.Key(0x76, false); } };
            var h = new Harmony("pester.pphandheld");
            foreach (var n in new[] { "Held", "Down", "Up" })
                h.Patch(AccessTools.Method(typeof(InputSystem), n), null, new HarmonyMethod(typeof(HandheldPlugin), "After" + n));
            Log.Info("Handheld loaded. Hold the View button to see the controls.");
        }

        // the game asks these for every control it has, so a controller button counts just like a key
        static bool Usable(string a) { InputAction i; return InputSystem.Actions.TryGetValue(a, out i) && InputSystem.IsInUniverse(i.Universe); }
        static void AfterHeld(string __0, ref bool __result) { if (!__result && C.Held(__0) && Usable(__0)) __result = true; }
        static void AfterDown(string __0, ref bool __result) { if (!__result && C.Down(__0) && Usable(__0)) __result = true; }
        static void AfterUp(string __0, ref bool __result) { if (!__result && C.Up(__0) && Usable(__0)) __result = true; }

        static bool InMenu()
        {
            var g = Global.main;
            return !g || g.UILock || Global.ActiveUiBlock || g.GetPausedMenu();
        }

        void Update()
        {
            try { C.Tick(Time.unscaledDeltaTime); }
            catch (Exception e) { Log.Error("Handheld stopped: " + e); enabled = false; return; }
            if (C.Connected && !seen) { seen = true; toast = Time.unscaledTime + 10f; Log.Info("Controller found."); }
            if (Time.unscaledTime > nextScale) { nextScale = Time.unscaledTime + 1f; Scale(); }
        }

        void Scale()
        {
            if (uiScale != null) uiScale.SetValue(null, WindowScale());
            var g = Global.main;
            if (!g || !g.CanvasScaler) return;
            var now = g.CanvasScaler.referenceResolution;
            if (g == scaled && now == applied) return;      // the game resets this when its settings change
            scaled = g; applied = now / Mathf.Clamp(menuScale.Value, .5f, 2f);
            g.CanvasScaler.referenceResolution = applied;
        }
        float WindowScale() { return Mathf.Max(1f, Mathf.Clamp(windowScale.Value, .5f, 3f) * Screen.height / 1080f); }

        void OnApplicationFocus(bool on) { if (!on && C != null) C.ReleaseAll(); }
        void OnDisable() { if (C != null) C.ReleaseAll(); }

        static readonly string[,] chart =
        {
            { "Left stick", "Move cursor", "" }, { "L3 (press)", "Slow cursor", "Multiplayer window" }, { "Right stick", "Camera / scroll", "" }, { "R3 (press)", "Keyboard", "" },
            { "A", "Click / grab", "Select more" }, { "B", "Right-click menu", "Delete" }, { "X", "Use object", "Copy" }, { "Y", "Spawn", "Paste" },
            { "LB / RB", "Tool, or rotate while grabbing", "Flip / spawn left" }, { "LT / RT", "Zoom out / in", "Snap / fast" },
            { "D-pad up", "Side panels", "Detail view" }, { "D-pad down", "Slow motion", "Freeze" }, { "D-pad left", "Undo", "Tools / powers" }, { "D-pad right", "Stop time", "Thermal view" },
            { "Menu", "Pause / back", "PPModLoader" }
        };
        GUIStyle cell, head; Texture2D bg;

        void OnGUI()
        {
            if (C == null || Event.current.type != EventType.Repaint) return;
            bool show = C.ShiftTime > .35f;
            if (!show && Time.unscaledTime > toast) return;
            if (cell == null)
            {
                cell = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = true }; cell.normal.textColor = Color.white;
                head = new GUIStyle(cell) { fontStyle = FontStyle.Bold }; head.normal.textColor = new Color(1f, .6f, .15f);
                bg = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave }; bg.SetPixel(0, 0, new Color(.09f, .09f, .11f, .93f)); bg.Apply();
            }
            float s = Mathf.Min(WindowScale(), Screen.height / 460f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            float w = Screen.width / s, h = Screen.height / s;
            if (!show)
            {
                var r = new Rect(w / 2 - 190, h - 60, 380, 32);
                GUI.DrawTexture(r, bg); GUI.Label(new Rect(r.x + 14, r.y + 5, 360, 24), "Controller ready. Hold <b>View</b> to see the buttons.", cell);
            }
            else
            {
                int n = chart.GetLength(0); float bw = 560, bh = 56 + n * 24, x = (w - bw) / 2, y = (h - bh) / 2;
                GUI.DrawTexture(new Rect(x, y, bw, bh), bg);
                GUI.Label(new Rect(x + 16, y + 12, 130, 24), "Button", head); GUI.Label(new Rect(x + 140, y + 12, 220, 24), "Press", head); GUI.Label(new Rect(x + 380, y + 12, 170, 24), "While holding View", head);
                for (int i = 0; i < n; i++)
                {
                    float ry = y + 40 + i * 24;
                    GUI.Label(new Rect(x + 16, ry, 130, 24), "<b>" + chart[i, 0] + "</b>", cell); GUI.Label(new Rect(x + 140, ry, 240, 24), chart[i, 1], cell); GUI.Label(new Rect(x + 380, ry, 170, 24), chart[i, 2], cell);
                }
            }
            GUI.matrix = Matrix4x4.identity;
        }
    }
}
