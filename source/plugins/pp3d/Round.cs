using System.Collections.Generic;
using UnityEngine;

namespace PP3D
{
    // Turns a flat body part into a rounded solid one: every pixel gets its own thickness, both sides,
    // and walls where the thickness steps. The picture on it stays the game's own skin.
    public static class Round
    {
        public enum Part { Torso, Head, Limb, Foot }
        public class Shape { public readonly List<Vector3> v = new List<Vector3>(); public readonly List<Vector2> uv = new List<Vector2>(); public readonly List<Color> c = new List<Color>(); public readonly List<int> t = new List<int>(); }

        // which part it is, and which side of the body it hangs on (in skin pixels, a person is about 71 tall)
        public static Part Classify(string name, bool brain, out float z)
        {
            string n = name.ToLowerInvariant(); bool arm = n.Contains("arm") || n.Contains("hand"), leg = n.Contains("leg") || n.Contains("foot"); z = 0f;
            if (arm || leg) { z = arm ? 7.6f : 3f; if (n.Contains("front")) z = -z; return n.Contains("foot") ? Part.Foot : Part.Limb; }
            return brain || n.Contains("head") ? Part.Head : Part.Torso;
        }

        // half thickness, in pixels, at a pixel of a w x h picture
        public static float Half(Part p, int x, int y, int w, int h)
        {
            float k = 1f, tx, ty; // k: bigger pictures (detailed skins) have smaller pixels
            tx = Mathf.Abs((x + .5f) / w * 2f - 1f); ty = Mathf.Abs((y + .5f) / h * 2f - 1f);
            switch (p)
            {
                case Part.Head: k = w * .47f; return k * Curve(tx, 4f) * Curve(ty, 6f);
                case Part.Torso: return w * .58f * Curve(tx, 3f);
                case Part.Foot: return Mathf.Max(w, h) * .27f;
                default: { bool tall = h >= w; float s = tall ? w : h; return s * .5f * Curve(tall ? tx : ty, 2.4f); }
            }
        }
        static float Curve(float t, float e) { return Mathf.Pow(Mathf.Max(.02f, 1f - Mathf.Pow(t, e)), 1f / e); }

        static float Light(float x, float y, float z)
        {
            float l = Mathf.Sqrt(x * x + y * y + z * z); if (l < 1e-5f) return 1f; x /= l; y /= l; z /= l;
            return Mathf.Clamp01(.82f + .18f * y + .1f * x - .07f * z); // light from above, so every side keeps its own shade
        }

        // at: pixel corner to sprite units. tex: pixel centre to texture coordinates. unit: size of a pixel.
        public static Shape Build(Color32[] px, int w, int h, Part part, float unit, System.Func<float, float, Vector2> at, System.Func<float, float, Vector2> tex)
        {
            var s = new Shape(); var d = new float[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (px[y * w + x].a > 100) d[y * w + x] = Half(part, x, y, w, h);
            System.Func<int, int, float> D = (x, y) => x < 0 || y < 0 || x >= w || y >= h ? 0f : d[y * w + x];
            int ex = -1, ey = -1; if (part == Part.Head) Eye(px, w, h, out ex, out ey); int es = Mathf.Max(1, Mathf.RoundToInt(w * 2f / 11f));
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float q = D(x, y); if (q <= 0f) continue;
                    var a = at(x, y); var b = at(x + 1, y + 1); float z = q * unit;
                    // skins have a darker outline that only makes sense on a flat picture, so walls borrow the colour next to it
                    var face = tex(x + .5f, y + .5f); int ix = Mathf.Clamp(x, 1, w - 2), iy = Mathf.Clamp(y, 1, h - 2); if (w < 4 || h < 4 || D(ix, iy) <= 0f) { ix = x; iy = y; } var skin = tex(ix + .5f, iy + .5f);
                    bool edge = D(x - 1, y) <= 0f || D(x + 1, y) <= 0f || D(x, y - 1) <= 0f || D(x, y + 1) <= 0f; var pic = edge ? skin : face;
                    if (ex >= 0 && x >= ex && x < ex + es && y >= ey && y < ey + es) pic = tex(ex - 1 + .5f, y + .5f); // the eye moves to the front
                    float nx = D(x - 1, y) - D(x + 1, y), ny = D(x, y - 1) - D(x, y + 1); if (edge) { nx = Mathf.Clamp(nx, -2f, 2f); ny = Mathf.Clamp(ny, -2f, 2f); } if (part != Part.Head) { if (part == Part.Torso || h >= w) ny = 0f; else nx = 0f; } // limbs meet end to end, so no shading there
                    foreach (int side in new[] { -1, 1 })
                    {
                        float k = Light(nx, ny, 2f * side);
                        Quad(s, new Vector3(a.x, a.y, z * side), new Vector3(b.x, a.y, z * side), new Vector3(b.x, b.y, z * side), new Vector3(a.x, b.y, z * side), pic, k);
                        Wall(s, a.x, a.y, a.x, b.y, D(x - 1, y) * unit, z, side, skin, Light(-1, 0, 0)); Wall(s, b.x, a.y, b.x, b.y, D(x + 1, y) * unit, z, side, skin, Light(1, 0, 0));
                        Wall(s, a.x, a.y, b.x, a.y, D(x, y - 1) * unit, z, side, skin, Light(0, -1, 0)); Wall(s, a.x, b.y, b.x, b.y, D(x, y + 1) * unit, z, side, skin, Light(0, 1, 0));
                    }
                }
            if (ex >= 0) Face(s, D, w, ex, ey, es, unit, at, tex);
            return s;
        }

        static void Wall(Shape s, float x0, float y0, float x1, float y1, float from, float to, int side, Vector2 uv, float k)
        { if (to > from + 1e-5f) Quad(s, new Vector3(x0, y0, from * side), new Vector3(x1, y1, from * side), new Vector3(x1, y1, to * side), new Vector3(x0, y0, to * side), uv, k); }

        static void Quad(Shape s, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 uv, float k)
        {
            int i = s.v.Count; s.v.Add(a); s.v.Add(b); s.v.Add(c); s.v.Add(d); var col = new Color(k, k, k, 1f);
            for (int n = 0; n < 4; n++) { s.uv.Add(uv); s.c.Add(col); }
            s.t.Add(i); s.t.Add(i + 1); s.t.Add(i + 2); s.t.Add(i); s.t.Add(i + 2); s.t.Add(i + 3);
        }

        // the game's head has one eye, on the cheek near the front. Other heads keep their picture as it is.
        static void Eye(Color32[] px, int w, int h, out int ex, out int ey)
        {
            ex = ey = -1; if (w % 11 != 0 || h % 11 != 0) return;
            int m = w / 11; int x = 7 * m, y = 6 * m; var e = px[(y + m) * w + x + m / 2]; var n = px[(y + m) * w + x - 1]; // rows count from the bottom
            if (e.a < 100 || n.a < 100 || Mathf.Abs(e.r - n.r) + Mathf.Abs(e.g - n.g) + Mathf.Abs(e.b - n.b) < 24) return;
            ex = x; ey = y;
        }

        // two eyes on the front of the head
        static void Face(Shape s, System.Func<int, int, float> D, int w, int ex, int ey, int es, float unit, System.Func<float, float, Vector2> at, System.Func<float, float, Vector2> tex)
        {
            int last = w - 1; while (last > 0 && D(last, ey) <= 0f) last--;
            float half = D(last, ey); for (int i = last; i > w / 2 && half < w * .3f; i--) { last = i; half = D(i, ey); }
            var a = at(last + 1, ey); var b = at(last + 1, ey + es); float x = a.x + .06f * unit; var uv = tex(ex + .5f, ey + .5f);
            foreach (int side in new[] { -1, 1 })
            { float z0 = half * .28f * unit * side, z1 = (half * .28f + es) * unit * side; Quad(s, new Vector3(x, a.y, z0), new Vector3(x, a.y, z1), new Vector3(x, b.y, z1), new Vector3(x, b.y, z0), uv, .55f); }
        }
    }
}
