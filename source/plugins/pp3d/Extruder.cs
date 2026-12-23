using System.Collections.Generic;
using UnityEngine;

namespace PP3D
{
    // Gives every solid sprite sides and a back, one block of colour per pixel.
    public class Extruder
    {
        readonly Dictionary<Sprite, Mesh> meshes = new Dictionary<Sprite, Mesh>();
        readonly Dictionary<SpriteRenderer, Block> blocks = new Dictionary<SpriteRenderer, Block>();
        readonly List<SpriteRenderer> gone = new List<SpriteRenderer>();
        Material material, solid, under; Material[] flatSet, solidSet;
        public bool Solid; bool wasSolid;   // first person: real blocks with depth, fronts included
        float next; bool shown;

        class Block { public GameObject go; public MeshRenderer mr; public Sprite sprite; public Color color; public bool map; public LimbBehaviour limb; public bool loose, round, stuck; public float depth, front, z, was; public Material skin; }
        public bool Covers(SpriteRenderer sr) { Block b; return shown && blocks.TryGetValue(sr, out b) && Hides(b); }
        bool Hides(Block b) { return b.round || (Solid && !b.map); }
        // the flat picture sits inside the block, so it only shows through the gaps
        void Flat(SpriteRenderer sr, Block b) { if (sr) sr.forceRenderingOff = shown && Hides(b); }

        public void Resize() { foreach (var kv in blocks) if (kv.Key) Fit(kv.Key, kv.Value); }

        public void Tick(bool on)
        {
            if (on != shown) { shown = on; next = 0f; foreach (var kv in blocks) if (kv.Value.mr) { kv.Value.mr.enabled = on; Flat(kv.Key, kv.Value); } }
            if (Solid != wasSolid) { wasSolid = Solid; next = 0f; foreach (var kv in blocks) if (kv.Key && kv.Value.mr) { if (!kv.Value.round) kv.Value.mr.sharedMaterials = Solid ? solidSet : flatSet; Flat(kv.Key, kv.Value); Tint(kv.Key, kv.Value); Fit(kv.Key, kv.Value); } }
            if (!on || Time.unscaledTime < next) return;
            next = Time.unscaledTime + 0.15f;
            gone.Clear();
            foreach (var kv in blocks)
            {
                var sr = kv.Key; var b = kv.Value;
                if (!sr || !b.go || sr.sprite != b.sprite || b.loose != Mathf.Abs(sr.transform.lossyScale.z) < 1e-3f || (b.limb && b.round != PP3DPlugin.RoundPeople.Value && meshes.Count > 0 && !b.stuck)) { if (b.go) Object.Destroy(b.go); if (sr) sr.forceRenderingOff = false; gone.Add(sr); continue; }
                if (b.round && b.skin != sr.sharedMaterial) Dress(sr, b);
                b.mr.enabled = sr.enabled && sr.gameObject.activeInHierarchy; b.mr.sortingLayerID = sr.sortingLayerID; b.mr.sortingOrder = sr.sortingOrder - 1;
                if (b.color != sr.color || (Solid && b.limb)) Tint(sr, b);
                Fit(sr, b);
            }
            foreach (var g in gone) blocks.Remove(g);
            int built = 0;
            foreach (var sr in Object.FindObjectsOfType<SpriteRenderer>())
            {
                if (!sr.enabled || !sr.sprite || blocks.ContainsKey(sr)) continue;
                var col = sr.GetComponent<Collider2D>(); if (!col || col.isTrigger) continue;
                if (sr.drawMode == SpriteDrawMode.Simple && !meshes.ContainsKey(sr.sprite) && ++built > 12) { next = 0f; break; } // spread the work out
                Add(sr);
            }
        }

        static bool IsMap(SpriteRenderer sr) { return sr.gameObject.layer == LayerMask.NameToLayer("Bounds") || !sr.GetComponentInParent<Rigidbody2D>(); }

        void Add(SpriteRenderer sr)
        {
            Mesh mesh;
            var limb = sr.GetComponent<LimbBehaviour>(); bool round = false; float side = 0f;
            if (limb && PP3DPlugin.RoundPeople.Value && sr.drawMode == SpriteDrawMode.Simple)
            {
                var part = Round.Classify(sr.name, limb.HasBrain, out side); string id = sr.sprite.GetInstanceID() + "/" + part;
                if (!bodies.TryGetValue(id, out mesh)) { try { mesh = Limb(sr.sprite, part); } catch (System.Exception e) { mesh = null; PPModLoader.Log.Error("PP 3D body part " + sr.name + ": " + e.Message); } bodies[id] = mesh; }
                round = mesh;
            }
            else mesh = null;
            if (round) { }
            else if (sr.drawMode != SpriteDrawMode.Simple) mesh = Box(sr);
            else if (!meshes.TryGetValue(sr.sprite, out mesh)) { try { mesh = Pixels(sr.sprite); } catch { mesh = null; } meshes[sr.sprite] = mesh; }
            if (!material)
            {
                material = new Material(Shader.Find("Sprites/Default") ?? sr.sharedMaterial.shader) { hideFlags = HideFlags.HideAndDontSave };
                solid = SolidMaterial(); under = SolidMaterial(); under.SetFloat("_ZBias", 1f); flatSet = new[] { material }; solidSet = new[] { solid, solid };
            }
            var b = new Block { go = new GameObject("PP3D side"), sprite = sr.sprite, map = IsMap(sr), limb = limb, round = round, stuck = limb && !round, z = side };
            b.go.layer = sr.gameObject.layer;
            // the game gives things it spawns a depth scale of 0, which would squash the block flat, so those follow from outside
            b.loose = Mathf.Abs(sr.transform.lossyScale.z) < 1e-3f; if (!b.loose) b.go.transform.SetParent(sr.transform, false);
            b.go.AddComponent<MeshFilter>().sharedMesh = mesh;
            b.mr = b.go.AddComponent<MeshRenderer>(); if (round) Dress(sr, b); else b.mr.sharedMaterials = Solid ? solidSet : flatSet;
            b.mr.sortingLayerID = sr.sortingLayerID; b.mr.sortingOrder = sr.sortingOrder - 1;
            b.mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; b.mr.receiveShadows = false;
            blocks[sr] = b; Tint(sr, b); Fit(sr, b); Flat(sr, b);
        }

        static void Place(SpriteRenderer sr, Block b)
        {
            float fx = sr.flipX ? -1f : 1f, fy = sr.flipY ? -1f : 1f; var t = b.go.transform;
            if (!b.loose) { float z = Mathf.Abs(sr.transform.lossyScale.z); t.localScale = new Vector3(fx, fy, b.depth / z); t.localPosition = new Vector3(0f, 0f, (b.front + b.was) / z); return; }
            var m = sr.transform.localToWorldMatrix; var x = new Vector2(m.m00, m.m10); var y = new Vector2(m.m01, m.m11); float mirrored = x.x * y.y - x.y * y.x < 0f ? -1f : 1f;
            t.SetPositionAndRotation(new Vector3(m.m03, m.m13, m.m23 + b.front + b.was), Quaternion.Euler(0f, 0f, Mathf.Atan2(x.y, x.x) * Mathf.Rad2Deg)); t.localScale = new Vector3(x.magnitude * fx, y.magnitude * fy * mirrored, b.depth);
        }
        // every frame, after everything has moved
        public void Follow()
        {
            if (!shown) return; var lanes = Solid ? Body.I.Room : null;
            foreach (var kv in blocks)
            {
                var b = kv.Value; if (!kv.Key || !b.go) continue; float z = lanes == null || b.map ? 0f : lanes.Z(kv.Key.transform);
                if (z != b.was) b.was = z; else if (!b.loose) continue;
                Place(kv.Key, b);
            }
        }
        // two layers: a solid one for the depth, and on top of it the game's own skin with its bruises, blood and burns
        void Dress(SpriteRenderer sr, Block b) { b.skin = sr.sharedMaterial; b.mr.sharedMaterials = new[] { under, b.skin }; }

        public static Material SolidMaterial()
        {
            var m = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 2000 };
            m.SetInt("_SrcBlend", 1); m.SetInt("_DstBlend", 0); m.SetInt("_Cull", 0); m.SetInt("_ZWrite", 1); m.SetInt("_ZTest", 4);
            return m;
        }

        void Tint(SpriteRenderer sr, Block b)
        {
            b.color = sr.color; var p = new MaterialPropertyBlock(); var c = sr.color;
            if (b.round) { p.SetColor("_Color", c); p.SetColor("_RendererColor", c); p.SetVector("_Flip", new Vector4(1f, 1f, 1f, 1f)); if (sr.sprite) p.SetTexture("_MainTex", sr.sprite.texture); b.mr.SetPropertyBlock(p); return; }
            // the game paints wounds on the flat picture, which the blocks cover, so hurt limbs turn red
            if (Solid && b.limb) c = Color.Lerp(c, new Color(.75f, .08f, .06f), .75f * (1f - Mathf.Clamp01(b.limb.Health / Mathf.Max(.01f, b.limb.InitialHealth))));
            p.SetColor("_Color", c); b.mr.SetPropertyBlock(p);
        }

        void Fit(SpriteRenderer sr, Block b)
        {
            if (b.round)
            {
                var m = sr.transform.localToWorldMatrix; float k = Mathf.Sqrt(Mathf.Abs(m.m00 * m.m11 - m.m01 * m.m10)); b.depth = k; b.front = b.z / sr.sprite.pixelsPerUnit * Detail(sr.sprite) * k; Place(sr, b);
                return;
            }
            if (Solid)
            {
                var ls = sr.transform.lossyScale; var size = sr.drawMode == SpriteDrawMode.Simple ? sr.sprite.bounds.size : (Vector3)sr.size;
                float H = Body.I.Height; b.depth = b.map ? Body.I.Room.Width * 2f + H * 4f : Mathf.Clamp(.9f * Mathf.Min(Mathf.Abs(size.x * ls.x), Mathf.Abs(size.y * ls.y)), .07f * H, 1.2f * H); b.front = -b.depth / 2f; Place(sr, b);
                return;
            }
            b.depth = PP3DPlugin.Thickness.Value * (b.map ? 6f : 1f); b.front = 0f; Place(sr, b);
        }

        // ---- meshes: x and y in sprite units, z from 0 (front) to 1 (back) ----
        class Builder
        {
            readonly List<Vector3> v = new List<Vector3>(); readonly List<Color> c = new List<Color>(); readonly List<int> t = new List<int>(), f = new List<int>();
            public bool Linear;
            public void Quad(Vector3 a, Vector3 b, Vector3 d, Vector3 e, Color32 col, float shade, bool front = false)
            {
                var t = front ? f : this.t;
                int i = v.Count; v.Add(a); v.Add(b); v.Add(d); v.Add(e);
                Color k = new Color(col.r / 255f * shade, col.g / 255f * shade, col.b / 255f * shade, 1f); if (Linear) k = k.linear;
                for (int n = 0; n < 4; n++) c.Add(k);
                t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }
            public void Side(float x0, float y0, float x1, float y1, Color32 col, float shade)
            { Quad(new Vector3(x0, y0, 0), new Vector3(x1, y1, 0), new Vector3(x1, y1, 1), new Vector3(x0, y0, 1), col, shade); }
            public void Back(float x0, float y0, float x1, float y1, Color32 col)
            { Quad(new Vector3(x0, y0, 1), new Vector3(x1, y0, 1), new Vector3(x1, y1, 1), new Vector3(x0, y1, 1), col, .5f); Quad(new Vector3(x0, y0, 0), new Vector3(x1, y0, 0), new Vector3(x1, y1, 0), new Vector3(x0, y1, 0), col, 1f, true); }
            public Mesh Done(string name)
            {
                if (v.Count == 0) return null;
                var m = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
                if (v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.SetVertices(v); m.SetColors(c); m.subMeshCount = 2; m.SetTriangles(t, 0); m.SetTriangles(f, 1); m.RecalculateBounds();
                return m;
            }
        }
        const float Top = .92f, Sides = .72f, Bottom = .5f;

        static Color32[] Read(Texture tex, Rect r, int w, int h)
        {
            // most of the game's pictures can't be read directly, so draw them into one that can
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var old = RenderTexture.active; var filter = tex.filterMode; tex.filterMode = FilterMode.Point;
            Graphics.Blit(tex, rt, new Vector2(r.width / tex.width, r.height / tex.height), new Vector2(r.x / tex.width, r.y / tex.height));
            tex.filterMode = filter; RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false); t.ReadPixels(new Rect(0, 0, w, h), 0, 0); t.Apply();
            var px = t.GetPixels32(); RenderTexture.active = old; RenderTexture.ReleaseTemporary(rt); Object.Destroy(t);
            return px;
        }

        static Mesh Box(SpriteRenderer sr)
        {
            var s = sr.size; var pv = new Vector2(sr.sprite.pivot.x / sr.sprite.rect.width, sr.sprite.pivot.y / sr.sprite.rect.height);
            Color32 c; try { c = Read(sr.sprite.texture, sr.sprite.textureRect, 1, 1)[0]; } catch { c = new Color32(90, 90, 90, 255); }
            float x0 = -s.x * pv.x, y0 = -s.y * pv.y, x1 = x0 + s.x, y1 = y0 + s.y;
            var b = new Builder { Linear = QualitySettings.activeColorSpace == ColorSpace.Linear };
            b.Back(x0, y0, x1, y1, c); b.Side(x0, y0, x1, y0, c, Bottom); b.Side(x0, y0, x0, y1, c, Sides); b.Side(x1, y0, x1, y1, c, Sides); b.Side(x0, y1, x1, y1, c, Top);
            return b.Done("PP3D box");
        }

        readonly Dictionary<string, Mesh> bodies = new Dictionary<string, Mesh>();
        // skins with more detail than the game's own have smaller pixels: a 22 pixel head counts double
        static float Detail(Sprite s) { return Mathf.Max(1f, Mathf.Round(s.pixelsPerUnit / 35f)); }

        static Mesh Limb(Sprite s, Round.Part part)
        {
            Rect r = s.textureRect; var off = s.textureRectOffset; int w = Mathf.Max(1, Mathf.RoundToInt(r.width)), h = Mathf.Max(1, Mathf.RoundToInt(r.height)), step = 1;
            while (w / step > 64 || h / step > 64) step *= 2;
            int gw = Mathf.CeilToInt(w / (float)step), gh = Mathf.CeilToInt(h / (float)step); var px = Read(s.texture, r, gw, gh);
            float u = 1f / s.pixelsPerUnit, sx = r.width / gw * u, sy = r.height / gh * u, ox = (off.x - s.pivot.x) * u, oy = (off.y - s.pivot.y) * u, tw = s.texture.width, th = s.texture.height;
            var b = Round.Build(px, gw, gh, part, (sx + sy) / 2f, (x, y) => new Vector2(ox + x * sx, oy + y * sy), (x, y) => new Vector2((r.x + x / gw * r.width) / tw, (r.y + y / gh * r.height) / th));
            if (b.v.Count == 0) return null; bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear; if (linear) for (int i = 0; i < b.c.Count; i++) b.c[i] = b.c[i].linear;
            var m = new Mesh { name = "PP3D " + s.name, hideFlags = HideFlags.HideAndDontSave }; if (b.v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(b.v); m.SetUVs(0, b.uv); m.SetColors(b.c); m.SetTriangles(b.t, 0); m.RecalculateBounds(); return m;
        }

        static Mesh Pixels(Sprite s)
        {
            Rect r = s.textureRect; var off = s.textureRectOffset;
            int w = Mathf.Max(1, Mathf.RoundToInt(r.width)), h = Mathf.Max(1, Mathf.RoundToInt(r.height)), step = 1;
            while (w / step > 256 || h / step > 256) step *= 2;
            int gw = Mathf.CeilToInt(w / (float)step), gh = Mathf.CeilToInt(h / (float)step);
            var px = Read(s.texture, r, gw, gh);
            float u = 1f / s.pixelsPerUnit, sx = r.width / gw * u, sy = r.height / gh * u, ox = (off.x - s.pivot.x) * u, oy = (off.y - s.pivot.y) * u;
            var b = new Builder { Linear = QualitySettings.activeColorSpace == ColorSpace.Linear };
            Build(px, gw, gh, (x, y) => new Vector2(ox + x * sx, oy + y * sy), b.Back, b.Side);
            return b.Done("PP3D " + s.name);
        }

        public delegate void BackFn(float x0, float y0, float x1, float y1, Color32 c);
        public delegate void SideFn(float x0, float y0, float x1, float y1, Color32 c, float shade);

        // back first, then the sides over it. Neighbours with the same colour share one block.
        public static void Build(Color32[] px, int w, int h, System.Func<int, int, Vector2> at, BackFn back, SideFn side)
        {
            System.Func<int, int, bool> solid = (x, y) => x >= 0 && y >= 0 && x < w && y < h && px[y * w + x].a > 100;
            System.Func<Color32, Color32, bool> same = (a, b) => a.r == b.r && a.g == b.g && a.b == b.b;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w;)
                {
                    if (!solid(x, y)) { x++; continue; }
                    int e = x + 1; while (e < w && solid(e, y) && same(px[y * w + e], px[y * w + x])) e++;
                    var a = at(x, y); var b = at(e, y + 1); back(a.x, a.y, b.x, b.y, px[y * w + x]); x = e;
                }
            foreach (int d in new[] { -1, 1 })
            {
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w;)
                    {
                        if (!solid(x, y) || solid(x, y + d)) { x++; continue; }
                        int e = x + 1; while (e < w && solid(e, y) && !solid(e, y + d) && same(px[y * w + e], px[y * w + x])) e++;
                        var a = at(x, d > 0 ? y + 1 : y); var b = at(e, d > 0 ? y + 1 : y); side(a.x, a.y, b.x, b.y, px[y * w + x], d > 0 ? Top : Bottom); x = e;
                    }
                for (int x = 0; x < w; x++)
                    for (int y = 0; y < h;)
                    {
                        if (!solid(x, y) || solid(x + d, y)) { y++; continue; }
                        int e = y + 1; while (e < h && solid(x, e) && !solid(x + d, e) && same(px[e * w + x], px[y * w + x])) e++;
                        var a = at(d > 0 ? x + 1 : x, y); var b = at(d > 0 ? x + 1 : x, e); side(a.x, a.y, b.x, b.y, px[y * w + x], Sides); y = e;
                    }
            }
        }
    }
}
