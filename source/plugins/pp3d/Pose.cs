using System;
using UnityEngine;

namespace PP3D
{
    // A perspective camera worked out by hand, so the mouse and the picture always agree.
    public struct Pose3
    {
        public Vector3 Pos, Right, Up, Fwd;
        public float TanX, TanY, Near, Far;

        // Looks at pivot (on the z = 0 plane) and frames exactly what the flat camera of this size shows there.
        public static Pose3 Around(Vector2 pivot, float size, float aspect, float yawDeg, float pitchDeg, float fovDeg)
        {
            double y = yawDeg * Math.PI / 180, x = pitchDeg * Math.PI / 180;
            float sy = (float)Math.Sin(y), cy = (float)Math.Cos(y), sx = (float)Math.Sin(x), cx = (float)Math.Cos(x);
            var p = new Pose3
            {
                Right = new Vector3(cy, 0f, -sy),
                Up = new Vector3(sy * sx, cx, cy * sx),
                Fwd = new Vector3(sy * cx, -sx, cy * cx),
                TanY = (float)Math.Tan(fovDeg * Math.PI / 360)
            };
            p.TanX = p.TanY * aspect;
            float dist = size / p.TanY;
            p.Pos = new Vector3(pivot.x - p.Fwd.x * dist, pivot.y - p.Fwd.y * dist, -p.Fwd.z * dist);
            p.Near = dist * 0.05f; p.Far = dist * 12f + 500f;
            return p;
        }

        static float Dot(Vector3 a, Vector3 b) { return a.x * b.x + a.y * b.y + a.z * b.z; }

        public Matrix4x4 View()
        {
            var m = new Matrix4x4();
            m.m00 = Right.x; m.m01 = Right.y; m.m02 = Right.z; m.m03 = -Dot(Right, Pos);
            m.m10 = Up.x; m.m11 = Up.y; m.m12 = Up.z; m.m13 = -Dot(Up, Pos);
            m.m20 = -Fwd.x; m.m21 = -Fwd.y; m.m22 = -Fwd.z; m.m23 = Dot(Fwd, Pos);
            m.m33 = 1f;
            return m;
        }

        public Matrix4x4 Projection() { return Frustum(-TanX, TanX, -TanY, TanY, Near, Far); }

        // left, right, bottom, top are tangents of the view angles
        public static Matrix4x4 Frustum(float l, float r, float b, float t, float n, float f)
        {
            var m = new Matrix4x4();
            m.m00 = 2f / (r - l); m.m02 = (r + l) / (r - l);
            m.m11 = 2f / (t - b); m.m12 = (t + b) / (t - b);
            m.m22 = -(f + n) / (f - n); m.m23 = -2f * f * n / (f - n);
            m.m32 = -1f;
            return m;
        }

        // screen position (0..1, from the bottom left) to the z = 0 plane where the game lives
        public bool ToPlane(float u, float v, out Vector2 hit)
        {
            float a = (u * 2f - 1f) * TanX, b = (v * 2f - 1f) * TanY;
            var d = new Vector3(Fwd.x + Right.x * a + Up.x * b, Fwd.y + Right.y * a + Up.y * b, Fwd.z + Right.z * a + Up.z * b);
            return Hit(Pos, d, out hit);
        }

        public static bool Hit(Vector3 from, Vector3 dir, out Vector2 hit)
        {
            hit = new Vector2();
            if (Math.Abs(dir.z) < 1e-5f) return false;
            float k = -from.z / dir.z; if (k <= 0f) return false;
            hit = new Vector2(from.x + dir.x * k, from.y + dir.y * k);
            return true;
        }

        public bool ToScreen(Vector3 w, out Vector2 uv)
        {
            var d = new Vector3(w.x - Pos.x, w.y - Pos.y, w.z - Pos.z);
            float z = Dot(d, Fwd); uv = new Vector2();
            if (z <= 0f) return false;
            uv = new Vector2((Dot(d, Right) / (z * TanX) + 1f) / 2f, (Dot(d, Up) / (z * TanY) + 1f) / 2f);
            return true;
        }
    }
}
