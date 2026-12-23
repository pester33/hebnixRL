using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEngine;

namespace PPModLoader
{
    public class LoaderWindow : MonoBehaviour
    {
        bool open, placed, blocking; Global blocked;
        Rect rect = new Rect(0, 0, 640, 480);
        Vector2 scroll;
        float hint = -1f, scale = 1f;
        LoadedMod confirm; LoadedPlugin confirmPlugin;
        GUIStyle win, text, small, title, btn, accent, box, hintBtn;
        static readonly Color Orange = new Color(1f, 0.6f, 0.15f);

        void Update()
        {
            if (hint < 0f) hint = Time.unscaledTime + 15f;
            if (Input.GetKeyDown(PPModLoader.Main.WindowKey.Value)) Toggle();
            if (open && Input.GetKeyDown(KeyCode.Escape)) open = false;
            Block(open);
        }

        public void Toggle() { open = !open; confirm = null; confirmPlugin = null; }

        void Block(bool on)
        {
            try
            {
                var g = Global.main;
                if (blocking && (!on || blocked != g)) { if (blocked) blocked.RemoveUiBlocker(); blocking = false; blocked = null; }
                if (on && !blocking && g) { g.AddUiBlocker(); blocking = true; blocked = g; }
            }
            catch { blocking = false; blocked = null; }
        }

        static Texture2D Tex(float r, float g, float b, float a) { var t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave }; t.SetPixel(0, 0, new Color(r, g, b, a)); t.Apply(); return t; }

        void Styles()
        {
            if (win != null) return;
            Texture2D panel = Tex(.09f, .09f, .11f, .97f), light = Tex(.16f, .16f, .19f, 1), b0 = Tex(.24f, .24f, .28f, 1), b1 = Tex(.33f, .33f, .38f, 1), o = Tex(1f, .6f, .15f, 1);
            win = new GUIStyle(GUI.skin.window) { fontSize = 15, fontStyle = FontStyle.Bold, padding = new RectOffset(12, 12, 30, 12), border = new RectOffset(2, 2, 2, 2) };
            win.normal.background = win.onNormal.background = panel; win.normal.textColor = win.onNormal.textColor = Orange;
            text = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true, fontSize = 13 }; text.normal.textColor = new Color(.93f, .93f, .93f);
            small = new GUIStyle(text) { fontSize = 11 }; small.normal.textColor = new Color(.7f, .7f, .74f);
            title = new GUIStyle(text) { fontSize = 14, fontStyle = FontStyle.Bold };
            btn = new GUIStyle(GUI.skin.button) { fontSize = 12, border = new RectOffset(0, 0, 0, 0), padding = new RectOffset(8, 8, 5, 5) };
            btn.normal.background = b0; btn.hover.background = b1; btn.active.background = o; btn.normal.textColor = btn.hover.textColor = Color.white;
            hintBtn = new GUIStyle(btn) { richText = true, fontSize = 14 };
            accent = new GUIStyle(btn) { fontStyle = FontStyle.Bold }; accent.normal.background = accent.hover.background = o; accent.normal.textColor = accent.hover.textColor = Color.black;
            box = new GUIStyle(GUI.skin.box) { padding = new RectOffset(10, 10, 8, 8), margin = new RectOffset(0, 0, 0, 6) }; box.normal.background = light;
        }

        void OnGUI()
        {
            var l = CSharpModLoader.Instance; if (l == null) return;
            Styles();
            float s = Mathf.Clamp(PPModLoader.Main.UiScale, 1f, Mathf.Max(1f, Screen.height / 500f));
            if (s != scale) { scale = s; placed = false; }
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            Show(l);
            GUI.matrix = Matrix4x4.identity;
        }

        void Show(CSharpModLoader l)
        {
            if (!open)
            {
                // a button, because handhelds have no F7 key. It stays on the main menu and leaves maps after 15 seconds.
                if (Time.unscaledTime < hint || !Global.main)
                {
                    var all = l.All; int on = all.Count(m => l.StateOf(m) == ModState.On) + PluginHost.All.Count(p => p.Running);
                    if (GUI.Button(Global.main ? new Rect((Screen.width / scale - 250) / 2, 10, 250, 34) : new Rect(12, Screen.height / scale - 56, 250, 44), "<color=#ff9926><b>PPModLoader</b></color>  " + on + " on  (" + PPModLoader.Main.WindowKey.Value + ")", hintBtn)) Toggle();
                }
                return;
            }
            if (!placed) { rect.x = (Screen.width / scale - rect.width) / 2; rect.y = (Screen.height / scale - rect.height) / 2; placed = true; }
            rect = GUI.Window(724777, rect, Draw, "PPMODLOADER " + PPModLoader.Main.Version, win);
        }

        void Draw(int id)
        {
            var l = CSharpModLoader.Instance;
            if (GUI.Button(new Rect(rect.width - 30, 4, 24, 22), "X", btn)) open = false;
            if (confirm != null) { Confirm(l); return; }
            if (confirmPlugin != null) { ConfirmPlugin(l); return; }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Open Mods folder", btn, GUILayout.Width(130))) { try { Process.Start(Path.GetFullPath("Mods")); } catch (Exception e) { l.LastMessage = e.Message; } }
            if (GUILayout.Button("Recompile all", btn, GUILayout.Width(110))) l.ReloadAll();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (Patches.Failed.Count > 0) GUILayout.Label("<color=#ff6655>A game update broke: " + string.Join(", ", Patches.Failed.ToArray()) + "</color>", small);
            GUILayout.Space(6);

            scroll = GUILayout.BeginScrollView(scroll);
            var mods = l.All;
            Plugins(l);
            if (mods.Length == 0) GUILayout.Label("No C# mods in the Mods folder yet. New folders show up within about 30 seconds.", text);
            foreach (var m in mods)
            {
                var st = l.StateOf(m);
                GUILayout.BeginVertical(box);
                GUILayout.BeginHorizontal();
                GUILayout.Label(Safe(m.Name) + "  <size=11><color=#999>by " + Safe(m.Json.Author) + "</color></size>", title);
                GUILayout.FlexibleSpace();
                GUILayout.Label(st == ModState.On ? "<color=#66ee66>ON</color>" : st == ModState.Off ? "<color=#999>OFF</color>" : st == ModState.Changed ? "<color=#ffcc44>CODE CHANGED</color>" : st == ModState.Blocked ? "<color=#ffcc44>BLOCKED</color>" : "<color=#ff6655>ERROR</color>", text, GUILayout.ExpandWidth(false));
                GUILayout.EndHorizontal();
                if (st == ModState.Error) GUILayout.Label("<color=#ff9988>" + Safe(m.Error) + "</color>", small);
                else if (st == ModState.Blocked) GUILayout.Label("<color=#ffdd88>It " + Safe(string.Join("\nIt ", m.Findings.ToArray())) + "</color>", small);
                else if (st == ModState.Changed) GUILayout.Label("Its code is different from when you turned it on. Turn it on again if you expected that.", small);
                if (m.RuntimeError != null) GUILayout.Label("<color=#ff9988>Crashed in " + Safe(m.RuntimeError) + "</color>", small);
                GUILayout.BeginHorizontal();
                if (st == ModState.On) { if (GUILayout.Button("Turn off", btn, GUILayout.Width(90))) l.SetEnabled(m, false); }
                else if (st == ModState.Off || st == ModState.Changed) { if (GUILayout.Button("Turn on", accent, GUILayout.Width(90))) l.SetEnabled(m, true); }
                else if (st == ModState.Blocked) { if (GUILayout.Button("Review", btn, GUILayout.Width(90))) confirm = m; }
                if (GUILayout.Button("Recompile", btn, GUILayout.Width(90))) l.Reload(m.GameMod);
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
            }
            GUILayout.EndScrollView();
            GUILayout.Label(string.IsNullOrEmpty(l.LastMessage) ? "Changes apply the next time a map loads." : Safe(l.LastMessage), small);
            GUI.DragWindow(new Rect(0, 0, rect.width, 28));
        }

        void Plugins(CSharpModLoader l)
        {
            foreach (var p in PluginHost.All)
            {
                bool allowed = PluginHost.Allowed(p);
                GUILayout.BeginVertical(box);
                GUILayout.BeginHorizontal();
                GUILayout.Label(Safe(p.Name) + "  <size=11><color=#999>" + Safe(p.Version) + " plugin</color></size>", title);
                GUILayout.FlexibleSpace();
                GUILayout.Label(p.Error != null ? "<color=#ff6655>ERROR</color>" : allowed ? "<color=#66ee66>ON</color>" : PluginHost.WasChanged(p) ? "<color=#ffcc44>FILE CHANGED</color>" : "<color=#999>OFF</color>", text, GUILayout.ExpandWidth(false));
                GUILayout.EndHorizontal();
                if (p.Error != null) GUILayout.Label("<color=#ff9988>" + Safe(p.Error) + "</color>", small);
                else if (allowed) { if (GUILayout.Button("Turn off", btn, GUILayout.Width(90))) { PluginHost.Set(p, false); l.LastMessage = p.Name + " is off after you restart the game."; } }
                else if (GUILayout.Button("Turn on", accent, GUILayout.Width(90))) confirmPlugin = p;
                GUILayout.EndVertical();
            }
        }

        void ConfirmPlugin(CSharpModLoader l)
        {
            var p = confirmPlugin;
            GUILayout.Label("\"" + Safe(p.Name) + "\" is a plugin. Plugins are finished programs with full access to your PC, and the safety check can't read them.\n\nOnly turn it on if you got it from someone you trust. If the file changes later you'll be asked again.\n\n" + Safe(p.File), text);
            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Keep off", accent, GUILayout.Height(30))) confirmPlugin = null;
            else if (GUILayout.Button("Turn on", btn, GUILayout.Height(30))) { confirmPlugin = null; PluginHost.Set(p, true); l.LastMessage = p.Error == null ? p.Name + " is on." : p.Name + " could not start."; }
            GUILayout.EndHorizontal();
        }

        void Confirm(CSharpModLoader l)
        {
            GUILayout.Label(Safe(CSharpModLoader.ExplainBlocked(confirm)), text);
            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Keep blocked", accent, GUILayout.Height(30))) confirm = null;
            else if (GUILayout.Button("Trust this version", btn, GUILayout.Height(30))) { l.Trust(confirm); confirm = null; }
            GUILayout.EndHorizontal();
        }

        static string Safe(string s) { return (s ?? "").Replace("<", "\u2039").Replace(">", "\u203A"); }
    }
}
