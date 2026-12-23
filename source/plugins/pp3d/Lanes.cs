using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace PP3D
{
    // The game's physics is flat: left, right, up and down. This adds the missing direction. Everything gets a place
    // across the room, things that aren't at the same place pass each other, and a push can send them sideways.
    public class Lanes
    {
        public class Lane
        {
            public Transform root; public float z, vz; public Collider2D[] cols; public Rigidbody2D[] bodies; public bool person, held; public Bounds box; public int seen;
            public readonly bool[] off = new bool[3]; public float nextHit; public SpriteRenderer[] flat; public bool hidden;
            public float Mass { get { float m = 0f; foreach (var b in bodies) if (b) m += b.mass; return m; } }
        }
        class Pair { public readonly List<Collider2D> a = new List<Collider2D>(), b = new List<Collider2D>(); }

        public float Height = 2f, Width = 60f;
        public readonly List<Lane> All = new List<Lane>();
        readonly Dictionary<Transform, Lane> byRoot = new Dictionary<Transform, Lane>(); readonly Dictionary<Transform, Transform> keys = new Dictionary<Transform, Transform>();
        readonly Dictionary<long, Pair> apart = new Dictionary<long, Pair>(); readonly Dictionary<long, KeyValuePair<Lane, Lane>> owners = new Dictionary<long, KeyValuePair<Lane, Lane>>();
        readonly List<KeyValuePair<Lane, Lane>> links = new List<KeyValuePair<Lane, Lane>>();
        float nextScan, nextPairs; int scan; public float SpawnZ; public float SpawnUntil;
        static readonly MethodInfo impact = AccessTools.Method(typeof(LimbBehaviour), "PropagateImpactDamage"), strength = AccessTools.Method(typeof(LimbBehaviour), "GetMassStrengthRatio");

        public static float Gap(float a, float b) { return Mathf.Abs(a - b); }
        // how close two things have to be across the room to touch
        public float Reach { get { return Height * .28f; } }

        Transform Key(Transform t)
        {
            Transform k; if (keys.TryGetValue(t, out k) && k) return k;
            var p = t.GetComponentInParent<PersonBehaviour>(); k = p ? p.transform : t.root;
            if (!p && k != t && k.GetComponentInChildren<MapConfig>()) { k = t; while (k.parent && k.parent.GetComponentInParent<Rigidbody2D>() && k.parent.GetComponentInParent<Rigidbody2D>().bodyType != RigidbodyType2D.Static) k = k.parent; }
            return keys[t] = k;
        }
        public Lane Of(Transform t) { Lane l; return t && byRoot.TryGetValue(Key(t), out l) ? l : null; }
        public float Z(Transform t) { var l = Of(t); return l == null ? 0f : l.z; }

        // finds everything that can move
        public void Scan(Rigidbody2D[] mine)
        {
            nextScan = Time.unscaledTime + .3f; scan++; keys.Clear();
            foreach (var r in Object.FindObjectsOfType<Rigidbody2D>())
            {
                if (r.bodyType == RigidbodyType2D.Static || System.Array.IndexOf(mine, r) >= 0) continue;
                var k = Key(r.transform); Lane l;
                if (!byRoot.TryGetValue(k, out l)) { l = new Lane { root = k, person = k.GetComponent<PersonBehaviour>(), z = Time.unscaledTime < SpawnUntil ? SpawnZ : 0f }; byRoot[k] = l; All.Add(l); Refresh(l); }
                else if (l.seen != scan) Refresh(l);
                l.seen = scan;
            }
            for (int i = All.Count - 1; i >= 0; i--) if (All[i].seen != scan || !All[i].root) { byRoot.Remove(All[i].root); foreach (var k in owners.Where(o => o.Value.Key == All[i] || o.Value.Value == All[i]).Select(o => o.Key).ToArray()) { apart.Remove(k); owners.Remove(k); } All.RemoveAt(i); }
            links.Clear();
            foreach (var j in Object.FindObjectsOfType<Joint2D>())
            {
                if (!j.connectedBody || !j.attachedRigidbody || System.Array.IndexOf(mine, j.attachedRigidbody) >= 0) continue;
                var a = Of(j.attachedRigidbody.transform); var b = Of(j.connectedBody.transform); if (a != null && b != null && a != b) links.Add(new KeyValuePair<Lane, Lane>(a, b));
            }
        }
        void Refresh(Lane l)
        {
            var c = l.root.GetComponentsInChildren<Collider2D>(); if (l.cols != null && c.Length == l.cols.Length && l.cols.All(x => x)) return;
            bool first = l.cols == null; l.cols = c.Where(x => !x.isTrigger).ToArray(); l.bodies = l.root.GetComponentsInChildren<Rigidbody2D>(); l.flat = l.root.GetComponentsInChildren<SpriteRenderer>(true);
            if (first) return;
            foreach (var o in owners.Where(o => o.Value.Key == l || o.Value.Value == l).ToArray()) Split(o.Key, o.Value.Key, o.Value.Value); // new pieces follow the same rule
            for (int i = 0; i < 3; i++) l.off[i] = false;
        }
        static void Measure(Lane l)
        {
            bool any = false; foreach (var c in l.cols) if (c && c.enabled) { if (!any) { l.box = c.bounds; any = true; } else l.box.Encapsulate(c.bounds); }
            if (!any && l.root) l.box = new Bounds(l.root.position, new Vector3(0f, 0f, 0f));
        }
        public static bool Over(Bounds a, Bounds b) { return a.min.x < b.max.x && b.min.x < a.max.x && a.min.y < b.max.y && b.min.y < a.max.y; }

        public void Step(float dt, Rigidbody2D[] mine)
        {
            if (Time.unscaledTime >= nextScan) Scan(mine);
            float limit = Mathf.Max(0f, Width - Height * .3f);
            foreach (var l in All)
            {
                if (!l.root) continue; Measure(l); if (l.held) continue;
                if (l.vz == 0f) continue; l.z += l.vz * dt; if (Mathf.Abs(l.z) > limit) { l.z = Mathf.Clamp(l.z, -limit, limit); l.vz *= -.3f; }
                l.vz *= Mathf.Exp(-dt * 2.6f); if (Mathf.Abs(l.vz) < .02f * Height) l.vz = 0f;
            }
            foreach (var k in links)
            {
                var a = k.Key; var b = k.Value; if (a.z == b.z && a.vz == b.vz) continue;
                if (a.held != b.held) { var h = a.held ? a : b; var o = a.held ? b : a; o.z = h.z; o.vz = 0f; } else { a.z = b.z = (a.z + b.z) / 2f; a.vz = b.vz = (a.vz + b.vz) / 2f; }
            }
            if (Time.unscaledTime < nextPairs) return; nextPairs = Time.unscaledTime + .06f; Pairs();
        }

        static long Id(Lane a, Lane b) { int x = a.root.GetInstanceID(), y = b.root.GetInstanceID(); return x < y ? ((long)x << 32) | (uint)y : ((long)y << 32) | (uint)x; }
        void Pairs()
        {
            for (int i = 0; i < All.Count; i++)
                for (int j = i + 1; j < All.Count; j++)
                {
                    var a = All[i]; var b = All[j]; if (!a.root || !b.root || (a.z == b.z && apart.Count == 0)) continue;
                    bool far = Gap(a.z, b.z) > Reach; if (!far && apart.Count == 0) continue; long id = Id(a, b); bool is_ = apart.ContainsKey(id);
                    if (far && !is_) Split(id, a, b); else if (!far && is_ && !Over(a.box, b.box)) Join(id);
                }
        }
        void Split(long id, Lane a, Lane b)
        {
            Pair p; if (!apart.TryGetValue(id, out p)) apart[id] = p = new Pair(); owners[id] = new KeyValuePair<Lane, Lane>(a, b);
            foreach (var x in a.cols) foreach (var y in b.cols) if (x && y && !Physics2D.GetIgnoreCollision(x, y)) { Physics2D.IgnoreCollision(x, y); p.a.Add(x); p.b.Add(y); }
        }
        void Join(long id) { Pair p; if (!apart.TryGetValue(id, out p)) return; for (int i = 0; i < p.a.Count; i++) if (p.a[i] && p.b[i]) Physics2D.IgnoreCollision(p.a[i], p.b[i], false); apart.Remove(id); owners.Remove(id); }

        public static bool Inside(Lane l, Collider2D c)
        {
            var b = c.bounds; if (!Over(l.box, b)) return false;
            foreach (var x in l.cols) if (x && x.enabled && Over(x.bounds, b) && c.Distance(x).isOverlapped) return true;
            return false;
        }

        // which: 0 = your body, 1 and 2 = your fists
        public void Touch(Lane l, int which, Collider2D c, float z, float reach, bool skip)
        {
            bool far = Gap(l.z, z) > reach; if (skip || far == l.off[which]) return;
            if (!far && Inside(l, c)) return; // don't pop into something you're already inside
            l.off[which] = far; foreach (var x in l.cols) if (x) Physics2D.IgnoreCollision(x, c, far);
        }

        // a hit from the side, which flat physics can't feel
        public void Hit(Lane l, Collider2D at, Vector2 point, float speed, float power)
        {
            if (Time.unscaledTime < l.nextHit) return; l.nextHit = Time.unscaledTime + .18f; float s = Mathf.Min(Mathf.Abs(speed), Height * 22f); var body = at.attachedRigidbody; float mass = l.Mass;
            l.vz += Mathf.Sign(speed) * Mathf.Min(s * power * 1.2f / Mathf.Max(.5f, mass), Height * 9f);
            if (body) { float side = Random.value < .5f ? -1f : 1f; body.AddForceAtPosition(new Vector2(side * .25f, .2f) * (s * power * .5f), point, ForceMode2D.Impulse); }
            var limb = at.GetComponent<LimbBehaviour>(); if (!limb || impact == null) return;
            try { float k = strength == null ? 1f : Mathf.Max(.05f, (float)strength.Invoke(limb, null)); float f = s * .55f * power / k * UserPreferenceManager.Current.FragilityMultiplier * .8f; if (limb.IsAndroid) f *= .1f; if (f >= 2f) impact.Invoke(limb, new object[] { f, new Vector2(0f, 1f), point, 0, null }); }
            catch (System.Exception e) { PPModLoader.Log.Error("PP 3D punch: " + e.Message); }
        }

        // bullets fly in the flat world, so for the moment of the shot only things in the line of fire are there
        readonly List<KeyValuePair<GameObject, int>> put = new List<KeyValuePair<GameObject, int>>();
        public void Aim(Lane gun, Vector3 from, Vector3 dir)
        {
            float flat = Mathf.Max(.05f, Mathf.Sqrt(dir.x * dir.x + dir.y * dir.y));
            foreach (var l in All)
            {
                if (l == gun || !l.root) continue; float z = from.z + dir.z / flat * Mathf.Abs(l.box.center.x - from.x); if (Gap(z, l.z) < Height * .32f) continue;
                foreach (var c in l.cols) if (c && c.gameObject.layer != 2) { put.Add(new KeyValuePair<GameObject, int>(c.gameObject, c.gameObject.layer)); c.gameObject.layer = 2; }
            }
        }
        public void AimDone() { foreach (var p in put) if (p.Key) p.Key.layer = p.Value; put.Clear(); }

        // pictures the 3D blocks don't replace would stay behind on the old line
        public void HideFlat() { foreach (var l in All) { bool hide = Mathf.Abs(l.z) > Height * .1f; if (hide == l.hidden && !hide) continue; l.hidden = hide; foreach (var s in l.flat) if (s) s.forceRenderingOff = hide || View3D.I.Blocks.Covers(s); } }

        // back to flat. Things that would end up inside each other keep passing until they are clear.
        public void Flatten() { foreach (var l in All) { l.z = l.vz = 0f; l.held = false; } HideFlat(); Settle(); }
        public bool Settle()
        {
            if (apart.Count == 0) return true;
            foreach (var l in All) if (l.root) Measure(l);
            foreach (var o in owners.ToArray()) if (!o.Value.Key.root || !o.Value.Value.root || !Over(o.Value.Key.box, o.Value.Value.box)) Join(o.Key);
            return apart.Count == 0;
        }
        public void Forget() { All.Clear(); byRoot.Clear(); keys.Clear(); apart.Clear(); owners.Clear(); links.Clear(); nextScan = 0f; }
    }
}
