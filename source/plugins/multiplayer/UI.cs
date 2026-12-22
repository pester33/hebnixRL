using System.Collections.Generic;
using UnityEngine;

namespace PPMultiplayer
{
    public partial class MultiplayerManager
    {
        // ---------------- UI state ----------------
        public bool MenuOpen, ChatOpen;
        bool focusChat;
        string chatInput = "";
        int tab;
        Rect windowRect = new Rect(0, 0, 560, 470);
        bool windowPlaced;
        string joinCode = "", hostTitle = "", nameField = "";
        bool hostPublic;
        float hostMax = 8f;
        Vector2 scrollRooms, scrollFriends, scrollPlayers, scrollMods, scrollWarn;
        bool settingsTitleInit;
        string roomTitleField = "";
        float roomMaxField = 8f;
        public bool ShowViews;
        float hintUntil = 20f;

        // ---------------- textures & styles ----------------
        Texture2D texWhite, texCursor, texRing, texDot, texPanel, texPanelLight, texButton, texButtonHover, texAccent;
        GUIStyle sWindow, sLabel, sSmall, sTitle, sButton, sAccentButton, sTab, sTabOn, sField, sNameTag, sChat, sCode, sBox, sToggle;
        bool stylesReady;

        static readonly Color Accent = new Color(1f, 0.55f, 0.1f);
        static readonly Color[] Swatches = {
            new Color(1f,0.55f,0.1f), new Color(1f,0.25f,0.25f), new Color(1f,0.85f,0.2f), new Color(0.35f,0.9f,0.35f),
            new Color(0.2f,0.85f,0.85f), new Color(0.3f,0.55f,1f), new Color(0.65f,0.4f,1f), new Color(1f,0.4f,0.8f),
            new Color(0.95f,0.95f,0.95f), new Color(0.55f,0.35f,0.2f)
        };

        Global blockedGlobal;
        bool blocking;

        // =====================================================================
        void HandleInput()
        {
            bool wantBlock = MenuOpen || ChatOpen || (InRoom && PendingWarnings.Count > 0);
            SetUiBlock(wantBlock);
            if (ChatOpen) return;

            if (SafeDown("ppmp_menu")) { MenuOpen = !MenuOpen; if (MenuOpen && !InRoom) RefreshRoomList(); }
            if (MenuOpen && Input.GetKeyDown(KeyCode.Escape)) MenuOpen = false;
            if (InRoom && !MenuOpen && SafeDown("ppmp_chat")) { ChatOpen = true; focusChat = true; chatInput = ""; }
            if (InRoom && !MenuOpen && SafeDown("ppmp_ping")) SendPing();
        }

        static bool SafeDown(string id)
        {
            var k = KeyFor(id);
            return k != KeyCode.None && Input.GetKeyDown(k);
        }

        static KeyCode KeyFor(string id)
        {
            try
            {
                if (id == "ppmp_menu") return MultiplayerPlugin.MenuKey.Value;
                if (id == "ppmp_chat") return MultiplayerPlugin.ChatKey.Value;
                if (id == "ppmp_ping") return MultiplayerPlugin.PingKey.Value;
            }
            catch { }
            return id == "ppmp_menu" ? KeyCode.F8 : id == "ppmp_chat" ? KeyCode.Return : KeyCode.BackQuote;
        }

        static string KeyName(string id) { return KeyFor(id).ToString(); }

        void SetUiBlock(bool on)
        {
            try
            {
                var g = Global.main;
                if (blocking && (!on || blockedGlobal != g))
                {
                    if (blockedGlobal != null) blockedGlobal.RemoveUiBlocker();
                    blocking = false; blockedGlobal = null;
                }
                if (on && !blocking && g != null)
                {
                    g.AddUiBlocker();
                    blocking = true; blockedGlobal = g;
                }
            }
            catch { }
        }

        // set by PPModLoader 2.0.1 and newer
        static readonly System.Reflection.FieldInfo scaleField = typeof(PPModLoader.Main).GetField("UiScale");
        float uiScale = 1f;

        bool MouseOverUi()
        {
            Vector2 m = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y) / uiScale;
            if (MenuOpen && windowRect.Contains(m)) return true;
            if (InRoom && PendingWarnings.Count > 0) return true;
            return ChatOpen;
        }

        // =====================================================================
        Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        void BuildTextures()
        {
            texWhite = Solid(Color.white);
            texPanel = Solid(new Color(0.09f, 0.09f, 0.11f, 0.96f));
            texPanelLight = Solid(new Color(0.16f, 0.16f, 0.19f, 1f));
            texButton = Solid(new Color(0.22f, 0.22f, 0.26f, 1f));
            texButtonHover = Solid(new Color(0.3f, 0.3f, 0.35f, 1f));
            texAccent = Solid(Accent);

            // arrow cursor 24x32, white fill with dark outline
            int w = 24, h = 32;
            texCursor = new Texture2D(w, h, TextureFormat.RGBA32, false);
            texCursor.filterMode = FilterMode.Bilinear;
            Vector2 a = new Vector2(1, 1), b = new Vector2(1, 25), c = new Vector2(18, 18);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                    float d = TriDist(p, a, b, c);
                    Color col = new Color(0, 0, 0, 0);
                    if (d <= 0f) col = d > -1.4f ? new Color(0.05f, 0.05f, 0.05f, 1f) : Color.white;
                    else if (d < 1f) col = new Color(0.05f, 0.05f, 0.05f, 1f - d);
                    texCursor.SetPixel(x, h - 1 - y, col);
                }
            texCursor.Apply();
            texCursor.hideFlags = HideFlags.HideAndDontSave;

            texRing = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            texDot = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    float r = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(32, 32));
                    float alpha = Mathf.Clamp01(1f - Mathf.Abs(r - 28f) / 3f);
                    texRing.SetPixel(x, y, new Color(1, 1, 1, alpha));
                }
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 32; x++)
                {
                    float r = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(16, 16));
                    texDot.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(15f - r)));
                }
            texRing.Apply(); texDot.Apply();
            texRing.hideFlags = HideFlags.HideAndDontSave;
            texDot.hideFlags = HideFlags.HideAndDontSave;
        }

        // signed distance-ish: negative inside triangle
        static float TriDist(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = EdgeDist(p, a, b), d2 = EdgeDist(p, b, c), d3 = EdgeDist(p, c, a);
            float s = Mathf.Sign(EdgeSide(a, b, c));
            return Mathf.Max(-s * d1, Mathf.Max(-s * d2, -s * d3));
        }
        static float EdgeSide(Vector2 a, Vector2 b, Vector2 p) { return (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x); }
        static float EdgeDist(Vector2 p, Vector2 a, Vector2 b) { return EdgeSide(a, b, p) / (b - a).magnitude; }

        void EnsureStyles()
        {
            if (stylesReady && texWhite != null) return;
            BuildTextures();
            sWindow = new GUIStyle(GUI.skin.window);
            sWindow.normal.background = texPanel; sWindow.onNormal.background = texPanel;
            sWindow.normal.textColor = Accent; sWindow.onNormal.textColor = Accent;
            sWindow.fontSize = 15; sWindow.fontStyle = FontStyle.Bold;
            sWindow.padding = new RectOffset(12, 12, 30, 12);
            sWindow.border = new RectOffset(2, 2, 2, 2);

            sLabel = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 13, wordWrap = true };
            sLabel.normal.textColor = new Color(0.92f, 0.92f, 0.92f);
            sSmall = new GUIStyle(sLabel) { fontSize = 11 };
            sSmall.normal.textColor = new Color(0.65f, 0.65f, 0.7f);
            sTitle = new GUIStyle(sLabel) { fontSize = 15, fontStyle = FontStyle.Bold };
            sTitle.normal.textColor = Accent;
            sCode = new GUIStyle(sLabel) { fontSize = 34, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            sCode.normal.textColor = Color.white;

            sButton = new GUIStyle(GUI.skin.button) { fontSize = 13, richText = true };
            sButton.normal.background = texButton; sButton.hover.background = texButtonHover; sButton.active.background = texAccent;
            sButton.normal.textColor = Color.white; sButton.hover.textColor = Color.white; sButton.active.textColor = Color.black;
            sButton.border = new RectOffset(0, 0, 0, 0);
            sButton.padding = new RectOffset(8, 8, 5, 5);

            sAccentButton = new GUIStyle(sButton) { fontStyle = FontStyle.Bold };
            sAccentButton.normal.background = texAccent; sAccentButton.normal.textColor = Color.black;
            sAccentButton.hover.background = Solid(new Color(1f, 0.68f, 0.3f)); sAccentButton.hover.textColor = Color.black;

            sTab = new GUIStyle(sButton) { fontSize = 13 };
            sTab.normal.background = texPanelLight;
            sTabOn = new GUIStyle(sTab) { fontStyle = FontStyle.Bold };
            sTabOn.normal.background = texAccent; sTabOn.normal.textColor = Color.black; sTabOn.hover.background = texAccent; sTabOn.hover.textColor = Color.black;

            sField = new GUIStyle(GUI.skin.textField) { fontSize = 14 };
            sField.normal.background = texPanelLight; sField.focused.background = texButtonHover; sField.hover.background = texButtonHover;
            sField.normal.textColor = Color.white; sField.focused.textColor = Color.white; sField.hover.textColor = Color.white;
            sField.padding = new RectOffset(6, 6, 5, 5);

            sToggle = new GUIStyle(GUI.skin.toggle) { fontSize = 13 };
            sToggle.normal.textColor = new Color(0.92f, 0.92f, 0.92f); sToggle.onNormal.textColor = Color.white;
            sToggle.hover.textColor = Color.white; sToggle.onHover.textColor = Color.white;

            sNameTag = new GUIStyle(GUI.skin.label) { fontSize = 12, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, richText = true };
            sNameTag.normal.textColor = Color.white;
            sNameTag.padding = new RectOffset(5, 5, 1, 1);

            sChat = new GUIStyle(sLabel) { fontSize = 13 };
            sBox = new GUIStyle(GUI.skin.box);
            sBox.normal.background = texPanelLight;
            sBox.padding = new RectOffset(8, 8, 6, 6);
            stylesReady = true;
        }

        // =====================================================================
        void OnGUI()
        {
            EnsureStyles();
            GUI.depth = -1000;

            if (InRoom)
            {
                DrawPings();
                if (ShowViews) DrawViews();
                if (ShowCursors) DrawCursors();
                DrawStatusChip();
                if (ShowChat || ChatOpen) DrawChat();
            }
            else if (Time.unscaledTime < hintUntil && !MenuOpen)
            {
                string key = "F8";
                key = KeyName("ppmp_menu");
                GUI.color = new Color(1, 1, 1, Mathf.Clamp01(hintUntil - Time.unscaledTime));
                GUI.Label(new Rect(12, 10, 400, 22), "<color=#ffae42><b>Multiplayer</b></color> loaded — press <b>" + key + "</b> to play online", sLabel);
                GUI.color = Color.white;
            }

            float s = scaleField == null ? 1f : Mathf.Clamp((float)scaleField.GetValue(null), 1f, Mathf.Max(1f, Screen.height / (windowRect.height + 20f)));
            if (s != uiScale) { uiScale = s; windowPlaced = false; }
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            if (MenuOpen)
            {
                if (!windowPlaced) { windowRect.x = (Screen.width / uiScale - windowRect.width) / 2; windowRect.y = (Screen.height / uiScale - windowRect.height) / 2; windowPlaced = true; }
                windowRect = GUI.Window(724601, windowRect, DrawWindow, "MULTIPLAYER", sWindow);
            }

            if (InRoom && PendingWarnings.Count > 0) DrawModWarning();
            GUI.matrix = Matrix4x4.identity;
        }

        Vector2 ToGui(Vector2 world, Camera cam)
        {
            Vector3 s = cam.WorldToScreenPoint(new Vector3(world.x, world.y, 0f));
            return new Vector2(s.x, Screen.height - s.y);
        }

        void DrawCursors()
        {
            var cam = Camera.main;
            if (cam == null) return;
            var screen = new Rect(0, 0, Screen.width, Screen.height);
            foreach (var kv in Players)
            {
                var rp = kv.Value;
                if (!rp.HasPos) continue;
                Vector2 g = ToGui(rp.Pos, cam);

                if (!screen.Contains(g))
                {
                    // edge indicator
                    Vector2 c = new Vector2(Screen.width / 2f, Screen.height / 2f);
                    Vector2 dir = (g - c);
                    float sx = (Screen.width / 2f - 30f) / Mathf.Max(0.001f, Mathf.Abs(dir.x));
                    float sy = (Screen.height / 2f - 30f) / Mathf.Max(0.001f, Mathf.Abs(dir.y));
                    Vector2 e = c + dir * Mathf.Min(sx, sy);
                    GUI.color = rp.Color;
                    GUI.DrawTexture(new Rect(e.x - 9, e.y - 9, 18, 18), texDot);
                    GUI.color = Color.white;
                    if (ShowNames) NameTag(new Vector2(e.x + 12, e.y - 10), rp.Name, rp.Color, 0.85f);
                    continue;
                }

                // click ripple
                float rt = Time.unscaledTime - rp.RippleT;
                if (rt < 0.45f)
                {
                    float s = Mathf.Lerp(8f, 46f, rt / 0.45f);
                    GUI.color = new Color(rp.Color.r, rp.Color.g, rp.Color.b, 1f - rt / 0.45f);
                    GUI.DrawTexture(new Rect(g.x - s / 2, g.y - s / 2, s, s), texRing);
                }

                float scale = rp.Down ? 0.85f : 1f;
                GUI.color = rp.Color;
                GUI.DrawTexture(new Rect(g.x - 1, g.y - 1, 24 * scale, 32 * scale), texCursor);
                GUI.color = Color.white;

                float ty = g.y + 26;
                if (ShowNames) { NameTag(new Vector2(g.x + 16, g.y + 18), (rp.IsHost ? "[host] " : "") + Esc(rp.Name), rp.Color, 1f); ty += 20; }
                if (!string.IsNullOrEmpty(rp.Item))
                {
                    GUI.Label(new Rect(g.x + 18, ty - 4, 220, 18), "<color=#bbbbbb>holding</color> " + Esc(rp.Item), sSmall);
                }
                if (Time.unscaledTime < rp.ChatUntil && rp.ChatText.Length > 0)
                {
                    var content = new GUIContent(Esc(rp.ChatText));
                    float wdt = Mathf.Min(260f, sLabel.CalcSize(content).x + 16f);
                    float hgt = sLabel.CalcHeight(content, wdt - 16f) + 10f;
                    var r = new Rect(g.x + 14, g.y - hgt - 6, wdt, hgt);
                    GUI.color = new Color(0, 0, 0, 0.75f);
                    GUI.DrawTexture(r, texWhite);
                    GUI.color = rp.Color;
                    GUI.DrawTexture(new Rect(r.x, r.y, 3, r.height), texWhite);
                    GUI.color = Color.white;
                    GUI.Label(new Rect(r.x + 8, r.y + 4, r.width - 12, r.height), content, sLabel);
                }
            }
        }

        void NameTag(Vector2 at, string text, Color c, float alpha)
        {
            var content = new GUIContent(text);
            Vector2 size = sNameTag.CalcSize(content);
            var r = new Rect(at.x, at.y, size.x, size.y + 2);
            GUI.color = new Color(c.r * 0.75f, c.g * 0.75f, c.b * 0.75f, 0.9f * alpha);
            GUI.DrawTexture(r, texWhite);
            GUI.color = new Color(1, 1, 1, alpha);
            float lum = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f;
            sNameTag.normal.textColor = lum > 0.75f ? Color.black : Color.white;
            GUI.Label(r, content, sNameTag);
            GUI.color = Color.white;
        }

        void DrawPings()
        {
            var cam = Camera.main;
            if (cam == null) return;
            foreach (var pg in Pings)
            {
                float t = Time.unscaledTime - pg.Time;
                Vector2 g = ToGui(pg.Pos, cam);
                for (int i = 0; i < 2; i++)
                {
                    float ph = ((t + i * 0.5f) % 1f);
                    float s = Mathf.Lerp(10f, 70f, ph);
                    GUI.color = new Color(pg.Color.r, pg.Color.g, pg.Color.b, (1f - ph) * Mathf.Clamp01(4f - t));
                    GUI.DrawTexture(new Rect(g.x - s / 2, g.y - s / 2, s, s), texRing);
                }
                GUI.color = new Color(pg.Color.r, pg.Color.g, pg.Color.b, Mathf.Clamp01(4f - t));
                GUI.DrawTexture(new Rect(g.x - 6, g.y - 6, 12, 12), texDot);
                GUI.color = Color.white;
                if (ShowNames) NameTag(new Vector2(g.x + 10, g.y - 28), Esc(pg.Name), pg.Color, Mathf.Clamp01(4f - t));
            }
        }

        void DrawViews()
        {
            var cam = Camera.main;
            if (cam == null) return;
            float aspect = (float)Screen.width / Mathf.Max(1, Screen.height);
            foreach (var kv in Players)
            {
                var rp = kv.Value;
                if (rp.CamSize <= 0) continue;
                Vector2 a = ToGui(new Vector2(rp.CamX - rp.CamSize * aspect, rp.CamY + rp.CamSize), cam);
                Vector2 b = ToGui(new Vector2(rp.CamX + rp.CamSize * aspect, rp.CamY - rp.CamSize), cam);
                var r = Rect.MinMaxRect(a.x, a.y, b.x, b.y);
                GUI.color = new Color(rp.Color.r, rp.Color.g, rp.Color.b, 0.6f);
                GUI.DrawTexture(new Rect(r.x, r.y, r.width, 2), texWhite);
                GUI.DrawTexture(new Rect(r.x, r.yMax - 2, r.width, 2), texWhite);
                GUI.DrawTexture(new Rect(r.x, r.y, 2, r.height), texWhite);
                GUI.DrawTexture(new Rect(r.xMax - 2, r.y, 2, r.height), texWhite);
                GUI.color = Color.white;
            }
        }

        void DrawStatusChip()
        {
            string key = "F8";
            key = KeyName("ppmp_menu");
            string txt = "<color=#5f5>ONLINE</color>  <b>" + RoomCode + "</b>  ·  " + (Players.Count + 1) + "/" + RoomMax + " players  ·  " + Mathf.RoundToInt(PingMs) + " ms" +
                         (IsHost ? "  ·  <color=#ffae42>host</color>" : "") + (RoomLocked ? "  ·  locked" : "") + "   <color=#888>[" + key + "]</color>";
            if (failCount > 0) txt = "<color=#f55>OFFLINE</color>  Reconnecting... (" + failCount + ")";
            var content = new GUIContent(txt);
            Vector2 size = sLabel.CalcSize(content);
            var r = new Rect(10, 8, size.x + 16, 24);
            GUI.color = new Color(0, 0, 0, 0.6f);
            GUI.DrawTexture(r, texWhite);
            GUI.color = Color.white;
            GUI.Label(new Rect(r.x + 8, r.y + 3, r.width, r.height), content, sLabel);
        }

        void DrawChat()
        {
            float x = 12, w = 420;
            float bottom = Screen.height - 120;
            int shown = 0;
            float y = bottom;
            if (ChatOpen)
            {
                GUI.color = new Color(0, 0, 0, 0.35f);
                GUI.DrawTexture(new Rect(x - 6, bottom - 214, w + 12, 250), texWhite);
                GUI.color = Color.white;
            }
            for (int i = Chat.Count - 1; i >= 0 && shown < 10; i--)
            {
                var line = Chat[i];
                float age = Time.unscaledTime - line.Time;
                float alpha = ChatOpen ? 1f : Mathf.Clamp01(12f - age);
                if (alpha <= 0f) break;
                var content = new GUIContent(line.Text);
                float h = sChat.CalcHeight(content, w);
                y -= h;
                GUI.color = new Color(0, 0, 0, 0.8f * alpha);
                GUI.Label(new Rect(x + 1, y + 1, w, h), "<color=#000000>" + StripColor(line.Text) + "</color>", sChat);
                GUI.color = new Color(line.Color.r, line.Color.g, line.Color.b, alpha);
                GUI.Label(new Rect(x, y, w, h), content, sChat);
                shown++;
            }
            GUI.color = Color.white;

            if (ChatOpen)
            {
                var r = new Rect(x - 2, bottom + 8, w, 28);
                Event e = Event.current;
                if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter))
                {
                    SendChat(chatInput);
                    chatInput = ""; ChatOpen = false; e.Use();
                    GUI.FocusControl(null);
                    return;
                }
                if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { ChatOpen = false; e.Use(); GUI.FocusControl(null); return; }
                GUI.SetNextControlName("ppmp_chatfield");
                chatInput = GUI.TextField(r, chatInput, 200, sField);
                if (focusChat) { GUI.FocusControl("ppmp_chatfield"); focusChat = false; }
                GUI.Label(new Rect(x, r.yMax + 2, w, 18), "Enter to send · Esc to cancel · /help for commands", sSmall);
            }
        }

        static string StripColor(string s)
        {
            var sb = new System.Text.StringBuilder();
            bool inTag = false;
            foreach (char c in s)
            {
                if (c == '<') { inTag = true; continue; }
                if (c == '>') { inTag = false; continue; }
                if (!inTag) sb.Append(c);
            }
            return sb.ToString();
        }

        // =====================================================================
        //  Main window
        // =====================================================================
        void DrawWindow(int id)
        {
            string[] tabs = { "Play", "Friends", "Players", "Mods", "Settings" };
            GUILayout.BeginHorizontal();
            for (int i = 0; i < tabs.Length; i++)
            {
                string label = tabs[i];
                if (i == 2 && InRoom) label += " (" + (Players.Count + 1) + ")";
                if (i == 3 && PendingWarnings.Count > 0) label += " (!)";
                if (GUILayout.Button(label, tab == i ? sTabOn : sTab, GUILayout.Height(28)))
                {
                    tab = i;
                    if (i == 1) RefreshFriends();
                    if (i == 0 && !InRoom) RefreshRoomList();
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(8);

            switch (tab)
            {
                case 0: TabPlay(); break;
                case 1: TabFriends(); break;
                case 2: TabPlayers(); break;
                case 3: TabMods(); break;
                case 4: TabSettings(); break;
            }

            GUILayout.FlexibleSpace();
            if (!string.IsNullOrEmpty(Status)) GUILayout.Label(Status, sSmall);
            if (GUI.Button(new Rect(windowRect.width - 30, 4, 24, 22), "X", sButton)) MenuOpen = false;
            GUI.DragWindow(new Rect(0, 0, windowRect.width, 28));
        }

        void TabPlay()
        {
            if (!InRoom)
            {
                GUILayout.Label("Host a room", sTitle);
                GUILayout.BeginHorizontal();
                GUILayout.Label("Room name", sLabel, GUILayout.Width(90));
                hostTitle = GUILayout.TextField(hostTitle, 40, sField);
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                hostPublic = GUILayout.Toggle(hostPublic, " Show in public list", sToggle, GUILayout.Width(170));
                GUILayout.Label("Max players: " + Mathf.RoundToInt(hostMax), sLabel, GUILayout.Width(110));
                hostMax = GUILayout.HorizontalSlider(hostMax, 2, 16, GUILayout.Width(140));
                GUILayout.EndHorizontal();
                GUI.enabled = !Connecting;
                if (GUILayout.Button(Connecting ? "Connecting..." : "Host Room", sAccentButton, GUILayout.Height(32)))
                    HostRoom(hostTitle.Length > 0 ? hostTitle : MyName + "'s room", hostPublic, Mathf.RoundToInt(hostMax));
                GUI.enabled = true;

                GUILayout.Space(10);
                GUILayout.Label("Join with a code", sTitle);
                GUILayout.BeginHorizontal();
                joinCode = GUILayout.TextField(joinCode.ToUpperInvariant(), 8, sField, GUILayout.Height(30));
                GUI.enabled = !Connecting;
                if (GUILayout.Button("Join", sAccentButton, GUILayout.Width(90), GUILayout.Height(30))) JoinRoom(joinCode);
                GUI.enabled = true;
                GUILayout.EndHorizontal();

                GUILayout.Space(10);
                GUILayout.BeginHorizontal();
                GUILayout.Label("Public rooms", sTitle);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(RefreshingRooms ? "..." : "Refresh", sButton, GUILayout.Width(80))) RefreshRoomList();
                GUILayout.EndHorizontal();
                scrollRooms = GUILayout.BeginScrollView(scrollRooms, GUILayout.Height(110));
                if (PublicRooms.Count == 0) GUILayout.Label("No public rooms right now. Host one!", sSmall);
                foreach (var r in PublicRooms)
                {
                    GUILayout.BeginHorizontal(sBox);
                    string title = Esc(Json.GetS(r, "title"));
                    int n = (int)Json.GetL(r, "players"), max = (int)Json.GetL(r, "max_players", 8);
                    bool locked = Json.GetB(r, "locked");
                    GUILayout.Label("<b>" + title + "</b>  <color=#999>by " + Esc(Json.GetS(r, "host_name")) + "</color>", sLabel);
                    GUILayout.FlexibleSpace();
                    GUILayout.Label(n + "/" + max + (locked ? " [locked]" : ""), sLabel, GUILayout.Width(60));
                    GUI.enabled = !locked && n < max && !Connecting;
                    if (GUILayout.Button("Join", sButton, GUILayout.Width(60))) JoinRoom(Json.GetS(r, "code"));
                    GUI.enabled = true;
                    GUILayout.EndHorizontal();
                }
                GUILayout.EndScrollView();
            }
            else
            {
                GUILayout.Label("Room code", sSmall);
                GUILayout.Label(RoomCode, sCode, GUILayout.Height(44));
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Copy code", sButton, GUILayout.Height(30))) { GUIUtility.systemCopyBuffer = RoomCode; Notify("Room code copied"); }
                if (GUILayout.Button("Invite Steam friends", sAccentButton, GUILayout.Height(30))) { tab = 1; RefreshFriends(); }
                if (GUILayout.Button("Leave", sButton, GUILayout.Height(30), GUILayout.Width(80))) LeaveRoom("Left the room");
                GUILayout.EndHorizontal();
                GUILayout.Label("Friends can also join from your Steam profile (Join Game) while you're in a room.", sSmall);

                GUILayout.Space(10);
                if (IsHost)
                {
                    if (!settingsTitleInit) { roomTitleField = RoomTitle; roomMaxField = RoomMax; settingsTitleInit = true; }
                    GUILayout.Label("Host controls", sTitle);
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("Room name", sLabel, GUILayout.Width(90));
                    roomTitleField = GUILayout.TextField(roomTitleField, 40, sField);
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                    bool newPublic = GUILayout.Toggle(RoomPublic, " Public", sToggle, GUILayout.Width(90));
                    bool newLocked = GUILayout.Toggle(RoomLocked, " Locked (no new joins)", sToggle, GUILayout.Width(190));
                    GUILayout.Label("Max " + Mathf.RoundToInt(roomMaxField), sLabel, GUILayout.Width(55));
                    roomMaxField = GUILayout.HorizontalSlider(roomMaxField, 2, 16, GUILayout.Width(100));
                    GUILayout.EndHorizontal();
                    if (newPublic != RoomPublic || newLocked != RoomLocked)
                    {
                        RoomPublic = newPublic; RoomLocked = newLocked;
                        UpdateRoomSettings(RoomLocked, RoomPublic, Mathf.RoundToInt(roomMaxField), roomTitleField);
                    }
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button("Apply name / max", sButton)) UpdateRoomSettings(RoomLocked, RoomPublic, Mathf.RoundToInt(roomMaxField), roomTitleField);
                    if (GUILayout.Button("<color=#ff7766>Clear map for everyone</color>", sButton)) HostClearAll();
                    GUILayout.EndHorizontal();
                }
                else
                {
                    settingsTitleInit = false;
                    RemotePlayer host;
                    GUILayout.Label("Host: <b>" + (Players.TryGetValue(HostId, out host) ? Esc(host.Name) : "?") + "</b>   " + (RoomTitle.Length > 0 ? "· " + Esc(RoomTitle) : ""), sLabel);
                }

                GUILayout.Space(8);
                string chatKey = "Enter", pingKey = "`";
                chatKey = KeyName("ppmp_chat"); pingKey = KeyName("ppmp_ping");
                GUILayout.Label("<b>" + chatKey + "</b> chat   ·   <b>" + pingKey + "</b> ping a spot   ·   grab anyone's stuff to take control of it", sSmall);
            }
        }

        void TabFriends()
        {
            if (!SteamOk) { GUILayout.Label("Steam isn't available, so invites are off. You can still share the room code.", sLabel); return; }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Refresh", sButton, GUILayout.Width(90))) RefreshFriends();
            if (GUILayout.Button("Open Steam friends", sButton, GUILayout.Width(160))) OpenSteamFriends();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            if (!InRoom) GUILayout.Label("<color=#ffae42>Host or join a room first, then invite friends.</color>", sLabel);
            GUILayout.Space(4);
            scrollFriends = GUILayout.BeginScrollView(scrollFriends);
            if (Friends.Count == 0) GUILayout.Label("No friends online.", sSmall);
            foreach (var f in Friends)
            {
                GUILayout.BeginHorizontal(sBox);
                bool playing = false;
                try { playing = f.IsPlayingThisGame; } catch { }
                GUILayout.Label("<b>" + Esc(f.Name) + "</b>" + (playing ? "  <color=#7f7>in People Playground</color>" : "  <color=#888>online</color>"), sLabel);
                GUILayout.FlexibleSpace();
                GUI.enabled = InRoom;
                if (GUILayout.Button("Invite", playing ? sAccentButton : sButton, GUILayout.Width(80))) InviteFriend(f);
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.Label("Your friend needs PPModLoader and the Multiplayer plugin too. Steam opens the game and joins your room.", sSmall);
        }

        void TabPlayers()
        {
            if (!InRoom) { GUILayout.Label("You're not in a room.", sLabel); return; }
            scrollPlayers = GUILayout.BeginScrollView(scrollPlayers);
            PlayerRow(MyId, MyName + " (you)", MyColor, IsHost, null);
            foreach (var kv in Players) PlayerRow(kv.Key, kv.Value.Name, kv.Value.Color, kv.Value.IsHost, kv.Value);
            GUILayout.EndScrollView();
            GUILayout.Label("Objects synced: " + NetObjects.Count + "   ·   Spectate follows that player's cursor (press any key to stop).", sSmall);
        }

        void PlayerRow(string id, string name, Color c, bool host, RemotePlayer rp)
        {
            GUILayout.BeginHorizontal(sBox);
            GUI.color = c;
            GUILayout.Label(texDot, GUILayout.Width(16), GUILayout.Height(16));
            GUI.color = Color.white;
            string extra = "";
            if (rp != null)
            {
                int missing = MissingFrom(rp).Count;
                if (missing > 0) extra = "  <color=#ff9955>" + missing + " mod(s) you don't have</color>";
                if (!string.IsNullOrEmpty(rp.Item)) extra += "  <color=#999>holding " + Esc(rp.Item) + "</color>";
            }
            GUILayout.Label((host ? "<color=#ffd84a>[host]</color> " : "") + "<b>" + Esc(name) + "</b>" + extra, sLabel);
            GUILayout.FlexibleSpace();
            if (rp != null)
            {
                if (GUILayout.Button(SpectateId == id ? "Stop" : "Spectate", sButton, GUILayout.Width(80))) SpectateId = SpectateId == id ? null : id;
                if (IsHost && GUILayout.Button("<color=#ff7766>Kick</color>", sButton, GUILayout.Width(55))) Kick(id);
            }
            GUILayout.EndHorizontal();
        }

        void TabMods()
        {
            GUILayout.Label("You have <b>" + MyMods.Count + "</b> other mod(s) on. Everyone's mod list is compared automatically.", sLabel);
            if (!InRoom) { GUILayout.Label("Join a room to compare mods with other players.", sSmall); return; }
            scrollMods = GUILayout.BeginScrollView(scrollMods);
            bool any = false;
            foreach (var kv in Players)
            {
                var rp = kv.Value;
                var missing = MissingFrom(rp);
                var extra = ExtraVs(rp);
                if (missing.Count == 0 && extra.Count == 0) continue;
                any = true;
                GUILayout.Label("<b>" + Esc(rp.Name) + "</b>", sTitle);
                foreach (var w in missing) WarningRow(w, false);
                if (extra.Count > 0) GUILayout.Label("<color=#999>They don't have: " + Esc(string.Join(", ", extra.ToArray())) + "</color>", sSmall);
            }
            if (MissingItems.Count > 0)
            {
                any = true;
                GUILayout.Label("Items you couldn't spawn", sTitle);
                GUILayout.Label(Esc(string.Join(", ", new List<string>(MissingItems).ToArray())), sSmall);
            }
            if (!any) GUILayout.Label("<color=#7f7>Everyone has the same mods.</color>", sLabel);
            GUILayout.EndScrollView();
        }

        void WarningRow(ModWarning w, bool withContinue)
        {
            GUILayout.BeginHorizontal(sBox);
            if (w.IsItem) GUILayout.Label("<b>" + Esc(w.Player) + "</b> spawned <b>" + Esc(w.ModName) + "</b> (from a mod you don't have)", sLabel);
            else GUILayout.Label("<b>" + Esc(w.Player) + "</b> has <b>" + Esc(w.ModName) + "</b> on", sLabel);
            GUILayout.FlexibleSpace();
            if (!w.IsItem)
            {
                if (IsWorkshopId(w.WorkshopId))
                {
                    if (GUILayout.Button("Download this mod", sAccentButton, GUILayout.Width(140))) OpenWorkshop(w.WorkshopId);
                }
                else GUILayout.Label("<color=#999>ask them for the plugin file</color>", sSmall, GUILayout.Width(170));
            }
            if (withContinue && GUILayout.Button("Continue", sButton, GUILayout.Width(80))) Acknowledge(w);
            GUILayout.EndHorizontal();
        }

        static bool IsWorkshopId(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length < 5) return false;
            foreach (char c in s) if (c < '0' || c > '9') return false;
            return true;
        }

        void TabSettings()
        {
            GUILayout.Label("You", sTitle);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Name", sLabel, GUILayout.Width(60));
            if (nameField.Length == 0) nameField = MyName;
            nameField = GUILayout.TextField(nameField, 24, sField);
            if (GUILayout.Button("Save", sButton, GUILayout.Width(60)) && nameField.Trim().Length > 0)
            {
                MyName = nameField.Trim();
                PlayerPrefs.SetString("ppmp_name_override", MyName); PlayerPrefs.Save();
            }
            if (SteamOk && GUILayout.Button("Use Steam name", sButton, GUILayout.Width(120)))
            {
                try { MyName = Steamworks.SteamClient.Name; } catch { }
                nameField = MyName;
                PlayerPrefs.DeleteKey("ppmp_name_override"); PlayerPrefs.Save();
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Cursor", sLabel, GUILayout.Width(60));
            foreach (var c in Swatches)
            {
                GUI.color = c;
                bool sel = Vector4.Distance(c, MyColor) < 0.02f;
                if (GUILayout.Button(sel ? "o" : "", sButton, GUILayout.Width(30), GUILayout.Height(24))) { MyColor = c; SaveSettings(); }
            }
            GUI.color = Color.white;
            GUILayout.EndHorizontal();

            GUILayout.Space(8);
            GUILayout.Label("Display", sTitle);
            bool changed = false;
            GUILayout.BeginHorizontal();
            bool v;
            v = GUILayout.Toggle(ShowCursors, " Show cursors", sToggle); if (v != ShowCursors) { ShowCursors = v; changed = true; }
            v = GUILayout.Toggle(ShowNames, " Show names", sToggle); if (v != ShowNames) { ShowNames = v; changed = true; }
            v = GUILayout.Toggle(ShowChat, " Show chat", sToggle); if (v != ShowChat) { ShowChat = v; changed = true; }
            ShowViews = GUILayout.Toggle(ShowViews, " Show their screens", sToggle);
            GUILayout.EndHorizontal();

            GUILayout.Space(8);
            GUILayout.Label("Sync", sTitle);
            v = GUILayout.Toggle(SyncPhysics, " Sync object movement (off = only spawns, deletes and activations sync)", sToggle); if (v != SyncPhysics) { SyncPhysics = v; changed = true; if (!v) foreach (var kv in NetObjects) if (kv.Value != null && kv.Value.Remote) kv.Value.SetRemote(false); }
            v = GUILayout.Toggle(ClearOnJoin, " Clear my map when I join someone", sToggle); if (v != ClearOnJoin) { ClearOnJoin = v; changed = true; }
            GUILayout.BeginHorizontal();
            GUILayout.Label("Network rate", sLabel, GUILayout.Width(100));
            int nr = GUILayout.Toolbar(TickRate, new[] { "Slow", "Normal", "Fast" }, sButton, GUILayout.Width(260));
            if (nr != TickRate) { TickRate = nr; changed = true; }
            GUILayout.EndHorizontal();
            if (changed) SaveSettings();

            GUILayout.Space(8);
            GUILayout.Label("Change the keys in PPModLoader/settings/pester.ppmultiplayer.cfg (restart the game after).", sSmall);
        }

        // =====================================================================
        //  "You don't have this mod" popup
        // =====================================================================
        void DrawModWarning()
        {
            float w = 520, h = Mathf.Min(380, 150 + PendingWarnings.Count * 42);
            var r = new Rect((Screen.width / uiScale - w) / 2, (Screen.height / uiScale - h) / 2, w, h);
            GUI.color = new Color(0, 0, 0, 0.45f);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), texWhite);
            GUI.color = Color.white;
            GUILayout.BeginArea(r, "MISSING PLUGINS", sWindow);
            GUILayout.Label("Other players have plugins you don't. Things from those won't show up for you.\n<b>Get the plugin from them (only if you trust it!) or continue.</b>", sLabel);
            scrollWarn = GUILayout.BeginScrollView(scrollWarn);
            var copy = new List<ModWarning>(PendingWarnings);
            foreach (var wr in copy) WarningRow(wr, true);
            GUILayout.EndScrollView();
            GUILayout.BeginHorizontal();
            bool anyWs = false;
            foreach (var wr in copy) if (IsWorkshopId(wr.WorkshopId)) anyWs = true;
            if (anyWs && GUILayout.Button("Download all", sAccentButton, GUILayout.Height(30)))
                foreach (var wr in copy) if (IsWorkshopId(wr.WorkshopId)) OpenWorkshop(wr.WorkshopId);
            if (GUILayout.Button("Continue anyway", sButton, GUILayout.Height(30))) AcknowledgeAll();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }
    }
}
