using System.Collections.Generic;
using PPModLoader;
using UnityEngine;

namespace PP3D
{
    [PPPlugin("pester.pp3d", "PP 3D", "1.1.0")]
    public class PP3DPlugin : PPPlugin
    {
        public static Setting<KeyCode> ToggleKey, OrbitKey, ResetKey;
        public static Setting<float> Thickness, Fov, Shade;
        public static Setting<bool> StartOn;

        void Awake()
        {
            ToggleKey = Settings.Bind("Keys", "Toggle3D", KeyCode.F9, "Turns the 3D view on and off");
            OrbitKey = Settings.Bind("Keys", "OrbitMode", KeyCode.F10, "Free-look mode: drag to rotate the camera, scroll to change depth");
            ResetKey = Settings.Bind("Keys", "ResetView", KeyCode.Home, "Snaps the camera back to the front view");
            Thickness = Settings.Bind("Look", "Thickness", 0.35f, "How thick objects are, in game units");
            Fov = Settings.Bind("Look", "FieldOfView", 40f, "Camera field of view in degrees");
            Shade = Settings.Bind("Look", "SideShading", 0.62f, "How dark the sides are (0 = black, 1 = same as front)");
            StartOn = Settings.Bind("General", "StartIn3D", true, "Start the game with 3D turned on");

            var go = new GameObject("PP 3D");
            Object.DontDestroyOnLoad(go);
            go.AddComponent<View3D>();
            Log.Info("PP 3D loaded. F9 = 3D on/off, F10 = free look, Home = reset view.");
        }
    }

    public class View3D : MonoBehaviour
    {
        public bool On;
        bool orbit;
        float yaw, pitch, targetYaw, targetPitch;
        float thickness;
        Camera cam3d, mainCam;
        int savedMask;
        float nextScan;
        readonly Dictionary<Sprite, Mesh> meshCache = new Dictionary<Sprite, Mesh>();
        readonly List<Extrusion> extrusions = new List<Extrusion>();
        float hintUntil = 12f;
        Global blockedGlobal;
        GUIStyle label;

        void Start()
        {
            thickness = PP3DPlugin.Thickness.Value;
            On = PP3DPlugin.StartOn.Value;
        }

        // ------------------------------------------------------------------
        void Update()
        {
            if (Input.GetKeyDown(PP3DPlugin.ToggleKey.Value)) { On = !On; hintUntil = Time.unscaledTime + 3f; if (!On) SetOrbit(false); }
            if (On && Input.GetKeyDown(PP3DPlugin.OrbitKey.Value)) SetOrbit(!orbit);
            if (On && Input.GetKeyDown(PP3DPlugin.ResetKey.Value)) { targetYaw = 0; targetPitch = 0; }

            if (orbit)
            {
                if (Input.GetMouseButton(0) || Input.GetMouseButton(1))
                {
                    targetYaw += Input.GetAxisRaw("Mouse X") * 3f;
                    targetPitch -= Input.GetAxisRaw("Mouse Y") * 3f;
                    targetYaw = Mathf.Clamp(targetYaw, -80f, 80f);
                    targetPitch = Mathf.Clamp(targetPitch, -80f, 80f);
                }
                float sc = Input.mouseScrollDelta.y;
                if (Mathf.Abs(sc) > 0.01f)
                {
                    thickness = Mathf.Clamp(thickness + sc * 0.05f, 0.02f, 3f);
                    PP3DPlugin.Thickness.Value = thickness;
                    foreach (var e in extrusions) if (e != null) e.SetThickness(thickness);
                }
                if (Input.GetKeyDown(KeyCode.Escape)) SetOrbit(false);
            }

            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 10f);
            yaw = Mathf.Lerp(yaw, targetYaw, k);
            pitch = Mathf.Lerp(pitch, targetPitch, k);

            if (On && Time.unscaledTime > nextScan) { nextScan = Time.unscaledTime + 0.4f; Scan(); }
            SetExtrusionsVisible(On);
        }

        void SetOrbit(bool v)
        {
            orbit = v;
            if (!orbit) { targetYaw = 0; targetPitch = 0; }
            try
            {
                if (orbit && blockedGlobal == null && Global.main != null) { Global.main.AddUiBlocker(); blockedGlobal = Global.main; }
                if (!orbit && blockedGlobal != null) { blockedGlobal.RemoveUiBlocker(); blockedGlobal = null; }
            }
            catch { blockedGlobal = null; }
        }

        // ------------------------------------------------------------------
        //  Camera: a perspective camera that frames exactly what the game's
        //  orthographic camera sees, so the cursor still lines up in front view.
        // ------------------------------------------------------------------
        void LateUpdate()
        {
            Camera main = Camera.main;
            if (main == null || main == cam3d) return;

            if (main != mainCam)
            {
                if (mainCam != null && savedMask != 0) mainCam.cullingMask = savedMask;
                mainCam = main;
                savedMask = main.cullingMask;
                if (cam3d != null) Destroy(cam3d.gameObject);
                var go = new GameObject("PP 3D Camera");
                cam3d = go.AddComponent<Camera>();
                cam3d.CopyFrom(main);
                cam3d.tag = "Untagged";
                cam3d.orthographic = false;
                cam3d.depth = main.depth + 1;
                cam3d.enabled = false;
            }

            if (!On)
            {
                if (cam3d.enabled) { cam3d.enabled = false; mainCam.cullingMask = savedMask; }
                return;
            }

            if (!cam3d.enabled)
            {
                savedMask = mainCam.cullingMask;
                cam3d.enabled = true;
            }
            // the game camera keeps running for input and effects, it just stops drawing the world
            mainCam.cullingMask = 0;
            cam3d.cullingMask = savedMask;
            cam3d.clearFlags = CameraClearFlags.SolidColor;
            cam3d.backgroundColor = mainCam.backgroundColor;
            cam3d.fieldOfView = PP3DPlugin.Fov.Value;
            cam3d.rect = mainCam.rect;

            float size = mainCam.orthographicSize;
            float dist = size / Mathf.Tan(cam3d.fieldOfView * 0.5f * Mathf.Deg2Rad);
            Vector3 pivot = new Vector3(mainCam.transform.position.x, mainCam.transform.position.y, 0f);
            Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
            cam3d.transform.position = pivot + rot * new Vector3(0f, 0f, -dist);
            cam3d.transform.rotation = rot;
            cam3d.nearClipPlane = Mathf.Max(0.05f, dist * 0.02f);
            cam3d.farClipPlane = dist * 6f + 200f;
        }

        void OnDisable() { if (mainCam != null && savedMask != 0) mainCam.cullingMask = savedMask; }

        // ------------------------------------------------------------------
        //  Extrusion: every sprite gets sides and a back face built from its
        //  own outline, textured with the colour at its edge.
        // ------------------------------------------------------------------
        void Scan()
        {
            extrusions.RemoveAll(e => e == null);
            var srs = Object.FindObjectsOfType<SpriteRenderer>();
            foreach (var sr in srs)
            {
                if (sr == null || sr.sprite == null || !sr.gameObject.activeInHierarchy) continue;
                if (sr.GetComponent<Extrusion>() != null) continue;
                if (sr.gameObject.name.StartsWith("PP3D")) continue;
                // only physical things and the map, not glow/particle overlays
                if (sr.GetComponentInParent<Rigidbody2D>() == null && sr.GetComponentInParent<Collider2D>() == null) continue;
                var mesh = GetMesh(sr.sprite);
                if (mesh == null) continue;
                var ex = sr.gameObject.AddComponent<Extrusion>();
                ex.Build(sr, mesh, thickness, PP3DPlugin.Shade.Value);
                extrusions.Add(ex);
            }
        }

        bool lastVisible = true;
        void SetExtrusionsVisible(bool v)
        {
            if (v == lastVisible) return;
            lastVisible = v;
            foreach (var e in extrusions) if (e != null) e.SetVisible(v);
        }

        Mesh GetMesh(Sprite s)
        {
            Mesh m;
            if (meshCache.TryGetValue(s, out m)) return m;
            m = BuildExtrudedMesh(s);
            meshCache[s] = m;
            return m;
        }

        // unit-depth mesh (z 0..1); the renderer's scale.z sets the real thickness
        static Mesh BuildExtrudedMesh(Sprite s)
        {
            Vector2[] v;
            ushort[] t;
            Vector2[] uv;
            try { v = s.vertices; t = s.triangles; uv = s.uv; } catch { return null; }
            if (v == null || t == null || v.Length < 3 || t.Length < 3) return null;

            // boundary edges = edges used by exactly one triangle
            var count = new Dictionary<long, int>();
            var dir = new Dictionary<long, int[]>();
            for (int i = 0; i < t.Length; i += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = t[i + e], b = t[i + (e + 1) % 3];
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    int c; count.TryGetValue(key, out c); count[key] = c + 1;
                    dir[key] = new[] { a, b };
                }

            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            var cols = new List<Color>();
            Color side = Color.white;

            // sides
            foreach (var kv in count)
            {
                if (kv.Value != 1) continue;
                int a = dir[kv.Key][0], b = dir[kv.Key][1];
                int bi = verts.Count;
                verts.Add(new Vector3(v[a].x, v[a].y, 0f)); uvs.Add(uv[a]);
                verts.Add(new Vector3(v[b].x, v[b].y, 0f)); uvs.Add(uv[b]);
                verts.Add(new Vector3(v[b].x, v[b].y, 1f)); uvs.Add(uv[b]);
                verts.Add(new Vector3(v[a].x, v[a].y, 1f)); uvs.Add(uv[a]);
                for (int q = 0; q < 4; q++) cols.Add(side);
                // both windings so it shows from any angle
                tris.Add(bi); tris.Add(bi + 1); tris.Add(bi + 2);
                tris.Add(bi); tris.Add(bi + 2); tris.Add(bi + 3);
                tris.Add(bi); tris.Add(bi + 2); tris.Add(bi + 1);
                tris.Add(bi); tris.Add(bi + 3); tris.Add(bi + 2);
            }
            // back face
            int back = verts.Count;
            for (int i = 0; i < v.Length; i++) { verts.Add(new Vector3(v[i].x, v[i].y, 1f)); uvs.Add(uv[i]); cols.Add(side); }
            for (int i = 0; i < t.Length; i += 3)
            {
                tris.Add(back + t[i]); tris.Add(back + t[i + 2]); tris.Add(back + t[i + 1]);
                tris.Add(back + t[i]); tris.Add(back + t[i + 1]); tris.Add(back + t[i + 2]);
            }

            var m = new Mesh();
            m.name = "PP3D_" + s.name;
            if (verts.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetColors(cols);
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        // ------------------------------------------------------------------
        void OnGUI()
        {
            if (label == null) { label = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 13 }; label.normal.textColor = Color.white; }
            string txt = null;
            if (orbit) txt = "<b>Free look</b> — drag to rotate · scroll = thickness (" + thickness.ToString("0.00") + ") · " + PP3DPlugin.OrbitKey.Value + " or Esc to go back";
            else if (Time.unscaledTime < hintUntil) txt = "<b>PP 3D</b> " + (On ? "on" : "off") + " — " + PP3DPlugin.ToggleKey.Value + " toggle · " + PP3DPlugin.OrbitKey.Value + " free look · " + PP3DPlugin.ResetKey.Value + " reset";
            if (txt == null) return;
            var c = new GUIContent(txt);
            var size = label.CalcSize(c);
            var r = new Rect((Screen.width - size.x) / 2f - 10, Screen.height - 46, size.x + 20, 28);
            GUI.color = new Color(0, 0, 0, 0.65f);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.Label(new Rect(r.x + 10, r.y + 5, size.x, 22), c, label);
        }
    }

    // Child renderer that draws the sides/back behind a sprite and follows it.
    public class Extrusion : MonoBehaviour
    {
        SpriteRenderer sr;
        MeshRenderer mr;
        MeshFilter mf;
        Transform child;
        Sprite builtFor;
        float shade;
        MaterialPropertyBlock mpb;
        bool visible = true;

        public void Build(SpriteRenderer s, Mesh mesh, float thickness, float shadeAmount)
        {
            sr = s; shade = shadeAmount;
            var go = new GameObject("PP3D_side");
            go.layer = sr.gameObject.layer;
            child = go.transform;
            child.SetParent(sr.transform, false);
            mf = go.AddComponent<MeshFilter>();
            mr = go.AddComponent<MeshRenderer>();
            mf.sharedMesh = mesh;
            mr.sharedMaterial = sr.sharedMaterial;
            mr.sortingLayerID = sr.sortingLayerID;
            mr.sortingOrder = sr.sortingOrder - 1;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mpb = new MaterialPropertyBlock();
            builtFor = sr.sprite;
            SetThickness(thickness);
            ApplyTexture();
        }

        public void SetThickness(float t)
        {
            if (child == null) return;
            // undo the parent's z scale so thickness is in world units
            float pz = Mathf.Abs(sr.transform.lossyScale.z) < 0.0001f ? 1f : sr.transform.lossyScale.z;
            child.localScale = new Vector3(1f, 1f, t / pz);
            child.localPosition = new Vector3(0f, 0f, 0.001f);
        }

        void ApplyTexture()
        {
            if (sr.sprite == null) return;
            mr.GetPropertyBlock(mpb);
            mpb.SetTexture("_MainTex", sr.sprite.texture);
            Color c = sr.color;
            mpb.SetColor("_Color", new Color(c.r * shade, c.g * shade, c.b * shade, c.a));
            mpb.SetColor("_RendererColor", new Color(c.r * shade, c.g * shade, c.b * shade, c.a));
            mr.SetPropertyBlock(mpb);
        }

        public void SetVisible(bool v) { visible = v; if (mr != null) mr.enabled = v && sr != null && sr.enabled; }

        float nextSync;
        void LateUpdate()
        {
            if (sr == null || mr == null) return;
            if (Time.unscaledTime < nextSync) return;
            nextSync = Time.unscaledTime + 0.25f;
            mr.enabled = visible && sr.enabled && sr.gameObject.activeInHierarchy;
            if (sr.sprite != builtFor && sr.sprite != null)
            {
                // sprite swapped (damage states etc.) – rebuild from scratch next scan
                Destroy(child.gameObject);
                Destroy(this);
                return;
            }
            mr.sortingOrder = sr.sortingOrder - 1;
            mr.flipX(sr);
            ApplyTexture();
        }

        void OnDestroy() { if (child != null) Destroy(child.gameObject); }
    }

    static class MeshRendererExt
    {
        // mirror the side mesh when the sprite is flipped
        public static void flipX(this MeshRenderer mr, SpriteRenderer sr)
        {
            var t = mr.transform;
            float sx = sr.flipX ? -1f : 1f, sy = sr.flipY ? -1f : 1f;
            var s = t.localScale;
            if (Mathf.Sign(s.x) != sx || Mathf.Sign(s.y) != sy) t.localScale = new Vector3(Mathf.Abs(s.x) * sx, Mathf.Abs(s.y) * sy, s.z);
        }
    }
}
