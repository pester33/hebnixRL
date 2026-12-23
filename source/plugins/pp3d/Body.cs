using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using PPModLoader;
using UnityEngine;

namespace PP3D
{
    // You, standing inside the world at life size. The game is flat, so your feet and fists are real 2D physics
    // objects on that plane. The game works out damage from how hard things collide, so punches hurt by themselves.
    // You aren't a game person, so there is nothing on you that it can hurt.
    public class Body : MonoBehaviour
    {
        public static Body I;
        public bool On, Vr, Menu;
        public float Height = 2f;                 // a person, in game units
        public float Metre { get { return Height / 1.75f; } }
        public bool UsesSpace { get { return !Vr; } } // space is jump, not stop time

        Rigidbody2D rb; CapsuleCollider2D feet; PhysicsMaterial2D slip;
        readonly Fist[] fists = { new Fist(), new Fist() };
        GameObject torso, floor; Mesh floorMesh; int floorCell = int.MinValue; float floorNext;
        Material mat;
        public float Yaw = 90f, Pitch; float side;      // 90 = looking right along the world
        bool wasOn3D, jump; float grounded, eyeY; Vector2 move, safe; int objects;
        float hint; bool wasPaused; Canvas ui; Camera lamp; int lampMask; Color lampColour; float stick, follow, lastX, shift; bool stepped;
        static readonly FieldInfo camTarget = AccessTools.Field(typeof(CameraControlBehaviour), "targetPos");

        public class Fist
        {
            public GameObject go, arm; public Rigidbody2D rb; public CircleCollider2D col; public float z;
            public Vector3 target, aim; public bool grab, use, wasUse, drop, spent; public float punch = 9f, nextUse, hit;
            public FixedJoint2D joint; public PhysicalBehaviour held; public float heldAngle, heldSign; public bool aims;
            public readonly List<Collider2D> ignored = new List<Collider2D>(); public float forget;
        }
        // tells the fist how hard it hit, for the rumble in VR
        class Knuckles : MonoBehaviour { public Fist f; void OnCollisionEnter2D(Collision2D c) { f.hit = Mathf.Max(f.hit, c.relativeVelocity.magnitude); } }
        public Fist Hand(int i) { return fists[i]; }

        // ---------------------------------------------------------------- in and out
        void Update()
        {
            if (Input.GetKeyDown(PP3DPlugin.BodyKey.Value) && !Vr) { if (On) Leave(); else Enter(false); }
            if (Spawning && Time.frameCount > spawnFrame + 1) Spawning = false;
            if (!On) return;
            if (!Global.main || !rb) { Leave(); return; }
            if (!Vr) Desktop();
            FollowCamera();
            foreach (var f in fists) Use(f);
            // the game's panels only show when you open the menu
            if (!ui && Global.main.CanvasScaler) ui = Global.main.CanvasScaler.GetComponent<Canvas>();
            if (ui) ui.enabled = Menu || wasPaused;
            DrawBody(); DrawFloor();
        }

        public void Enter(bool vr)
        {
            var v = View3D.I; if (!Global.main || !v.Main) return;
            try
            {
                Height = MeasurePerson(); objects = LayerMask.NameToLayer("Objects"); if (objects < 0) objects = 0;
                if (!mat) mat = Extruder.SolidMaterial();
                var c = v.Main.transform.position; Vector2 at = new Vector2(c.x, c.y);
                var down = Solid(at, Vector2.down, 500f); if (down.collider) at = down.point;
                slip = new PhysicsMaterial2D("PP3D body") { friction = 0f, bounciness = 0f };

                var go = new GameObject("PP3D me") { layer = objects }; go.transform.position = at + Vector2.up * (Height * .52f);
                rb = go.AddComponent<Rigidbody2D>(); rb.freezeRotation = true; rb.mass = 40f; rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous; rb.interpolation = RigidbodyInterpolation2D.Interpolate; rb.sleepMode = RigidbodySleepMode2D.NeverSleep;
                feet = go.AddComponent<CapsuleCollider2D>(); feet.size = new Vector2(Height * .2f, Height * .98f); feet.sharedMaterial = slip;
                torso = Block("PP3D torso", new Color(.8f, .8f, .82f));
                for (int i = 0; i < 2; i++)
                {
                    var f = fists[i]; f.go = Block("PP3D fist", new Color(.9f, .9f, .92f)); f.arm = Block("PP3D arm", new Color(.74f, .74f, .77f));
                    f.go.layer = objects; f.go.transform.localScale = Vector3.one * (Height * .062f); f.go.transform.position = go.transform.position;
                    f.rb = f.go.AddComponent<Rigidbody2D>(); f.rb.gravityScale = 0f; f.rb.mass = 1f; f.rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous; f.rb.sleepMode = RigidbodySleepMode2D.NeverSleep; f.rb.interpolation = RigidbodyInterpolation2D.Interpolate;
                    f.col = f.go.AddComponent<CircleCollider2D>(); f.col.radius = .65f; f.go.AddComponent<Knuckles>().f = f;
                    Physics2D.IgnoreCollision(f.col, feet); f.punch = 9f; f.held = null; f.joint = null; f.forget = 0f; f.ignored.Clear();
                }
                Physics2D.IgnoreCollision(fists[0].col, fists[1].col);
                floor = new GameObject("PP3D floor"); floorMesh = new Mesh { hideFlags = HideFlags.HideAndDontSave }; floorMesh.MarkDynamic(); floor.AddComponent<MeshFilter>().sharedMesh = floorMesh; floor.AddComponent<MeshRenderer>().sharedMaterial = mat; floorCell = int.MinValue;
            }
            catch (System.Exception e) { Log.Error("PP 3D first person: " + e); On = true; Leave(); return; }
            wasOn3D = v.On; v.On = true; v.StopOrbit(); Vr = vr; Menu = false; side = 0f; Yaw = 90f; Pitch = 0f; safe = rb.position; eyeY = rb.position.y - Height / 2f; On = true; stepped = false; shift = stick = follow = 0f; vrHead = new Vector3(rb.position.x, eyeY + Height * .92f, 0f); hint = Time.unscaledTime + 14f;
            // the game only lights what is in front of its back wall, which leaves half the room black from in here
            var light = FindObjectOfType<LightRenderCameraBehaviour>(); lamp = light ? light.GetComponent<Camera>() : null;
            if (lamp) { lampMask = lamp.cullingMask; lampColour = lamp.backgroundColor; lamp.cullingMask = 0; lamp.backgroundColor = new Color(.95f, .95f, .95f, 1f); }
            if (!vr) { Cursor.visible = false; int a, b; if (Mouse.Focused) Mouse.Recentre(out a, out b); }
            Log.Info("PP 3D: first person on, a person is " + Height.ToString("0.00") + " units tall.");
        }

        public void Leave()
        {
            if (!On) return;
            On = false; Cursor.visible = true; wasPaused = false; if (ui) ui.enabled = true; if (lamp) { lamp.cullingMask = lampMask; lamp.backgroundColor = lampColour; lamp = null; } View3D.I.On = wasOn3D;
            foreach (var f in fists) { Release(f); f.forget = 0f; Restore(f); if (f.go) Destroy(f.go); if (f.arm) Destroy(f.arm); }
            if (rb) Destroy(rb.gameObject); if (torso) Destroy(torso); if (floor) Destroy(floor); if (floorMesh) Destroy(floorMesh);
            Vr = false;
        }
        void OnApplicationFocus(bool f) { if (On && !Vr) Cursor.visible = !f || Menu; }

        GameObject Block(string name, Color c)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube); g.name = name; DestroyImmediate(g.GetComponent<Collider>());
            var src = g.GetComponent<MeshFilter>().sharedMesh; var m = Instantiate(src); m.hideFlags = HideFlags.HideAndDontSave;
            m.colors = src.normals.Select(n => { var k = c * (n.y > .5f ? 1f : n.y < -.5f ? .5f : Mathf.Abs(n.x) > .5f ? .72f : .86f); k.a = 1f; return k; }).ToArray(); // corners, plus a shade for each side
            g.GetComponent<MeshFilter>().sharedMesh = m; var r = g.GetComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return g;
        }

        static float MeasurePerson()
        {
            try
            {
                var human = CatalogBehaviour.Main.Catalog.Items.First(i => i && i.name == "Human"); float lo = 1e9f, hi = -1e9f;
                foreach (var sr in human.Prefab.GetComponentsInChildren<SpriteRenderer>(true))
                {
                    if (!sr.sprite || !sr.GetComponent<LimbBehaviour>()) continue;
                    var b = sr.sprite.bounds; foreach (var y in new[] { b.min.y, b.max.y }) { float w = sr.transform.TransformPoint(new Vector3(b.center.x, y, 0f)).y; lo = Mathf.Min(lo, w); hi = Mathf.Max(hi, w); }
                }
                if (hi - lo > .3f && hi - lo < 30f) return hi - lo;
            }
            catch (System.Exception e) { Log.Error("PP 3D: could not measure a person: " + e.Message); }
            return 2f;
        }

        // ---------------------------------------------------------------- senses
        RaycastHit2D Solid(Vector2 from, Vector2 dir, float far)
        {
            RaycastHit2D best = new RaycastHit2D(); float d = 1e9f;
            foreach (var h in Physics2D.RaycastAll(from, dir, far))
                if (h.collider && !h.collider.isTrigger && (!h.rigidbody || h.rigidbody.bodyType == RigidbodyType2D.Static) && h.distance < d && h.distance > 1e-4f) { best = h; d = h.distance; }
            return best;
        }

        public static void Axes(float yaw, float pitch, out Vector3 right, out Vector3 up, out Vector3 fwd)
        { var p = Pose3.Around(new Vector2(0f, 0f), 1f, 1f, yaw, pitch, 60f); right = p.Right; up = p.Up; fwd = p.Fwd; }

        public float FeetY { get { return eyeY; } }
        public Vector2 Position { get { return rb ? (Vector2)rb.transform.position : Vector2.zero; } }
        public float Side { get { return side; } set { side = Mathf.Clamp(value, -Height, Height); } }
        Vector3 vrHead;
        public Vector3 Head { get { return Vr ? vrHead : new Vector3(Position.x, eyeY + Height * .92f, side); } }
        // where new things appear: just in front of you
        public Vector2 Ahead { get { float d = Mathf.Sin(Yaw * Mathf.Deg2Rad) >= 0f ? 1f : -1f; return new Vector2(Position.x + d * Height * .9f, eyeY + Height * .55f); } }

        public Pose3 View(float aspect)
        {
            var p = Pose3.Around(new Vector2(0f, 0f), 1f, aspect, Yaw, Pitch, 75f);
            p.Pos = Head; p.Near = .03f * Height; p.Far = 400f * Height; return p;
        }

        // ---------------------------------------------------------------- keyboard and mouse
        void Desktop()
        {
            if (Input.GetKeyDown(KeyCode.Tab)) { Menu = !Menu; Cursor.visible = Menu; int a, b; if (!Menu && Mouse.Focused) Mouse.Recentre(out a, out b); }
            bool paused = Global.main.GetPausedMenu() || DialogBox.IsAnyDialogboxOpen; if (paused != wasPaused) { wasPaused = paused; Cursor.visible = paused || Menu; int a, b; if (!paused && !Menu && Mouse.Focused) Mouse.Recentre(out a, out b); }
            bool play = !Menu && !paused && Mouse.Focused;
            Vector3 r, u, f; move = Vector2.zero;
            if (play)
            {
                int dx, dy;
                if (Mouse.Recentre(out dx, out dy)) { float k = 130f / Mathf.Max(1, Screen.height); Yaw = Mathf.Repeat(Yaw + dx * k, 360f); Pitch = Mathf.Clamp(Pitch + dy * k, -85f, 85f); }
                move = new Vector2((Input.GetKey(KeyCode.D) ? 1 : 0) - (Input.GetKey(KeyCode.A) ? 1 : 0), (Input.GetKey(KeyCode.W) ? 1 : 0) - (Input.GetKey(KeyCode.S) ? 1 : 0));
                if (Input.GetKey(KeyCode.LeftShift)) move *= 1.8f;
                if (Input.GetKeyDown(KeyCode.Space)) jump = true;
                if (Input.GetKeyDown(KeyCode.R)) Spawn();
            }
            Axes(Yaw, Pitch, out r, out u, out f);
            for (int i = 0; i < 2; i++)
            {
                var h = fists[i]; bool key = play && Input.GetMouseButton(i), first = play && Input.GetMouseButtonDown(i);
                var gk = i == 0 ? KeyCode.Q : KeyCode.E; h.grab = h.held ? !(play && Input.GetKeyDown(gk)) && !h.drop : play && Input.GetKey(gk) && !h.spent;
                if (h.held && play && Input.GetKeyDown(gk)) h.drop = h.spent = true; if (!h.held) h.drop = false; if (!Input.GetKey(gk)) h.spent = false;
                h.use = h.held && key;
                h.punch += Time.unscaledDeltaTime; if (first && !h.held && h.punch > .28f) h.punch = 0f;
                float outTo = h.punch < .09f ? h.punch / .09f : h.punch < .16f ? 1f : Mathf.Max(0f, 1f - (h.punch - .16f) / .16f);
                if (!h.held && h.grab) outTo = Mathf.Max(outTo, .85f);
                float sideways = (i == 0 ? -1f : 1f) * Mathf.Lerp(.17f, .03f, outTo);
                h.aim = f; h.target = Head + r * (sideways * Height) + u * (Mathf.Lerp(-.19f, -.06f, outTo) * Height) + f * (Mathf.Lerp(h.held ? .38f : .32f, .7f, outTo) * Height);
                if (outTo > 0f) h.target.z = Mathf.Lerp(h.target.z, 0f, outTo); // everything stands on one line, so punches lean towards it
            }
        }

        // presses the game's own spawn key for one frame; Hooks puts the game's mouse right in front of you
        public bool Spawning; int spawnFrame = -1;
        public void Spawn() { Spawning = true; spawnFrame = Time.frameCount; }

        // ---------------------------------------------------------------- VR: called by VrView with positions in the world
        public void VrInput(Vector3 head, Vector3 look, Vector2 stick, bool jumpNow)
        {
            vrHead = head; Yaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg; Pitch = -Mathf.Asin(Mathf.Clamp(look.y, -1f, 1f)) * Mathf.Rad2Deg;
            move = stick.sqrMagnitude > .04f ? stick * 1.3f : Vector2.zero; if (jumpNow) jump = true;
        }
        // how far the room should move this frame, smoothed between physics steps
        public float TakeShift(float dt) { float s = shift * (1f - Mathf.Exp(-dt * 40f)); shift -= s; return s; }
        public void VrHand(int i, Vector3 pos, Vector3 aim, bool grip, bool trigger) { var h = fists[i]; h.target = pos; h.aim = aim; h.grab = grip; h.use = trigger && h.held; }

        // ---------------------------------------------------------------- physics
        void FixedUpdate()
        {
            if (!On || !rb) return;
            Vector3 r, u, f; Axes(Yaw, 0f, out r, out u, out f);
            float speed = Height * 1.5f; var want = (f * move.y + r * move.x) * speed;
            var ground = Solid(rb.position, Vector2.down, Height * .56f); bool stands = ground.collider || Physics2D.OverlapCircleAll(rb.position + Vector2.down * (Height * .5f), Height * .06f).Any(c => c != feet && !c.isTrigger && c != fists[0].col && c != fists[1].col);
            grounded = stands ? .12f : grounded - Time.fixedDeltaTime;
            var v = rb.velocity;
            if (Vr)
            {
                // Your head moves at once and the body catches up. Whatever the body did beyond catching up (the stick, a wall
                // in the way) moves the whole room instead, so the picture never lags behind your head.
                if (stepped) shift += rb.position.x - lastX - follow * Time.fixedDeltaTime;
                stick = Mathf.Lerp(stick, want.x, .4f); follow = Mathf.Clamp((vrHead.x - rb.position.x) / (Time.fixedDeltaTime * 5f), -speed * 3f, speed * 3f);
                v.x = stick + follow; lastX = rb.position.x; stepped = true;
            }
            else v.x = Mathf.Lerp(v.x, want.x, grounded > 0f ? .5f : .12f);
            if (jump && grounded > 0f) { v.y = Mathf.Sqrt(2f * Mathf.Abs(Physics2D.gravity.y * rb.gravityScale) * Height * .7f); grounded = 0f; }
            jump = false; rb.velocity = Vector2.ClampMagnitude(v, Height * 14f); // nothing can fling you off the map
            if (!Vr) Side += want.z * Time.fixedDeltaTime;
            if (ground.collider) safe = rb.position; else if (rb.position.y < safe.y - Height * 60f) { rb.position = safe + Vector2.up * Height; rb.velocity = Vector2.zero; }
            foreach (var h in fists) Drive(h);
        }

        void Drive(Fist h)
        {
            float dt = Time.fixedDeltaTime; var to = new Vector2(h.target.x, h.target.y); var d = to - h.rb.position; h.z = h.target.z;
            if (d.magnitude > Height * 2.5f && !h.held) { h.rb.position = to; h.rb.velocity = rb.velocity; return; }
            float power = Mathf.Clamp(PP3DPlugin.Punch.Value, .1f, 10f); h.rb.mass = h.held ? 1f : 1.2f * power;
            float drag = h.held ? Mathf.Min(1f, 60f * power / Mathf.Max(.01f, h.held.rigidbody.mass)) : 1f; // very heavy things follow slowly
            h.rb.velocity = Vector2.ClampMagnitude(d / dt * .6f, Height * 22f) * drag;
            bool near = Mathf.Abs(h.z) < Height * .3f; h.col.isTrigger = !near || h.held; // a fist beside the line passes by
            if (h.grab && !h.held && near && Time.unscaledTime > h.forget) Grab(h);
            else if (!h.grab && h.held) Release(h);
            if (h.held)
            {
                if (!h.joint || !h.held.rigidbody) { Release(h); return; }
                float a = Angle(h) - h.rb.rotation; h.rb.angularVelocity = Mathf.Clamp(Mathf.DeltaAngle(0f, a) / dt * .5f, -2500f, 2500f) * drag;
            }
            else { h.rb.angularVelocity = 0f; h.rb.rotation = Angle(h); Restore(h); }
        }

        static float Angle(Fist h) { return h.aim.x * h.aim.x + h.aim.y * h.aim.y < 1e-4f ? h.rb.rotation : Mathf.Atan2(h.aim.y, Mathf.Abs(h.aim.x) < .05f ? .05f * (h.aim.x < 0f ? -1f : 1f) : h.aim.x) * Mathf.Rad2Deg; }

        void Grab(Fist h)
        {
            PhysicalBehaviour best = null; float bd = 1e9f; Vector2 at = h.rb.position;
            foreach (var c in Physics2D.OverlapCircleAll(h.rb.position, Height * .16f))
            {
                if (c.isTrigger || !c.attachedRigidbody || c.attachedRigidbody == rb || c.attachedRigidbody.bodyType != RigidbodyType2D.Dynamic) continue;
                var p = c.attachedRigidbody.GetComponent<PhysicalBehaviour>(); if (!p || fists.Any(o => o.held == p)) continue;
                var q = c.ClosestPoint(h.rb.position); float d = (q - h.rb.position).magnitude; if (d < bd) { bd = d; best = p; at = q; }
            }
            if (!best) return;
            var o2 = best.rigidbody; h.held = best;
            foreach (var c in best.transform.root.GetComponentsInChildren<Collider2D>())
            { if (c == h.col) continue; Physics2D.IgnoreCollision(c, h.col); if (c.attachedRigidbody == o2) { Physics2D.IgnoreCollision(c, feet); h.ignored.Add(c); } else h.ignored.Add(c); }
            h.rb.rotation = Angle(h);
            // guns, swords and tools have a proper handle: hold them there, pointing where you point
            h.aims = best.HoldingPositions != null && best.HoldingPositions.Length > 0 && !best.GetComponent<LimbBehaviour>();
            if (h.aims)
            {
                bool left = h.aim.x < 0f; var s = best.transform.localScale;
                if (best.transform.lossyScale.x < 0f != left) { s.x = -s.x; best.transform.localScale = s; best.SendMessage("OnFlip", s, SendMessageOptions.DontRequireReceiver); }
                best.transform.rotation = Quaternion.Euler(0f, 0f, Angle(h) - (left ? 180f : 0f));
                var grip = best.transform.TransformPoint(best.HoldingPositions[0]); best.transform.position += (Vector3)h.rb.position - new Vector3(grip.x, grip.y, 0f);
                o2.velocity = Vector2.zero; o2.angularVelocity = 0f; Physics2D.SyncTransforms();
            }
            h.joint = h.go.AddComponent<FixedJoint2D>(); h.joint.enableCollision = false; h.joint.connectedBody = o2;
        }

        void Release(Fist h)
        {
            if (h.joint) Destroy(h.joint); h.joint = null;
            if (h.held) h.forget = Time.unscaledTime + .35f; h.held = null;
        }
        // let go of something and it passes your hand for a moment, so throws don't bounce off your own fingers
        void Restore(Fist h)
        {
            if (h.ignored.Count == 0 || Time.unscaledTime < h.forget) return;
            foreach (var c in h.ignored) if (c) { if (h.col) Physics2D.IgnoreCollision(c, h.col, false); if (feet) Physics2D.IgnoreCollision(c, feet, false); }
            h.ignored.Clear();
        }

        void Use(Fist h)
        {
            bool now = h.use && h.held;
            if (now && !h.wasUse) h.held.ForceSendUse();
            if (now) // automatic weapons listen to this one every frame
                foreach (var ch in ActivationPropagation.AllChannels) h.held.BroadcastMessage("UseContinuous", new ActivationPropagation(h.held.transform.root, ch, h.held.gameObject), SendMessageOptions.DontRequireReceiver);
            h.wasUse = now;
        }

        // ---------------------------------------------------------------- what you see
        void FollowCamera()
        {
            // eyes glide over small bumps instead of jumping
            float feetNow = rb.transform.position.y - Height * .49f; eyeY = Mathf.Abs(feetNow - eyeY) > Height ? feetNow : Mathf.Lerp(eyeY, feetNow, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 25f));
            var ctl = View3D.I.Main ? View3D.I.Main.GetComponent<CameraControlBehaviour>() : null; if (!ctl || camTarget == null) return;
            var p = Position; ctl.CurrentlyFollowing.Clear(); camTarget.SetValue(ctl, new Vector3(p.x, p.y, View3D.I.Main.transform.position.z));
        }

        void DrawBody()
        {
            Vector3 r, u, f; Axes(Yaw, 0f, out r, out u, out f); var h = Head;
            torso.transform.SetPositionAndRotation(new Vector3(h.x, h.y - Height * .38f, h.z) - f * (Height * .06f), Quaternion.LookRotation(f)); torso.transform.localScale = new Vector3(.17f, .34f, .09f) * Height;
            for (int i = 0; i < 2; i++)
            {
                var k = fists[i]; var p = k.go.transform.position; p.z = k.z; k.go.transform.position = p;
                var shoulder = h + r * ((i == 0 ? -.12f : .12f) * Height) - u * (Height * .2f) - f * (Height * .04f); var d = p - shoulder; float l = d.magnitude; if (l < .01f) continue;
                k.arm.transform.SetPositionAndRotation(shoulder + d / 2f, Quaternion.LookRotation(d)); k.arm.transform.localScale = new Vector3(.042f * Height, .042f * Height, l);
            }
        }

        // the map is nearly black, so lay tiles on the ground around you
        void DrawFloor()
        {
            float cell = Height * .5f; int me = Mathf.FloorToInt(Position.x / cell); if (me == floorCell && Time.unscaledTime < floorNext) return;
            floorCell = me; floorNext = Time.unscaledTime + .5f;
            var v = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>(); const int N = 22, Z = 4;
            var top = new float?[N * 2 + 2];
            for (int i = 0; i < top.Length; i++) { var h = Solid(new Vector2((me - N + i) * cell, Position.y + Height * .3f), Vector2.down, Height * 12f); if (h.collider) top[i] = h.point.y + .004f * Height; }
            for (int i = 0; i + 1 < top.Length; i++)
            {
                if (top[i] == null || top[i + 1] == null || Mathf.Abs(top[i].Value - top[i + 1].Value) > cell * 1.5f) continue;
                for (int z = -Z; z < Z; z++)
                {
                    float x0 = (me - N + i) * cell, x1 = x0 + cell, k = ((me - N + i + z) & 1) == 0 ? .5f : .4f; int n = v.Count;
                    v.Add(new Vector3(x0, top[i].Value, z * cell)); v.Add(new Vector3(x1, top[i + 1].Value, z * cell)); v.Add(new Vector3(x1, top[i + 1].Value, (z + 1) * cell)); v.Add(new Vector3(x0, top[i].Value, (z + 1) * cell));
                    var col = z == -1 || z == 0 ? new Color(k * 1.25f, k * 1.12f, k * .9f) : new Color(k, k, k * 1.08f); // the warm strip is where everyone stands
                    for (int q = 0; q < 4; q++) c.Add(col); t.Add(n); t.Add(n + 1); t.Add(n + 2); t.Add(n); t.Add(n + 2); t.Add(n + 3);
                }
            }
            floorMesh.Clear(); floorMesh.SetVertices(v); floorMesh.SetColors(c); floorMesh.SetTriangles(t, 0); floorMesh.RecalculateBounds();
        }

        void OnGUI()
        {
            if (!On || Vr) return;
            if (!Menu) { GUI.color = new Color(1, 1, 1, .7f); GUI.DrawTexture(new Rect(Screen.width / 2 - 2, Screen.height / 2 - 2, 4, 4), Texture2D.whiteTexture); GUI.color = Color.white; }
            if (Menu) View3D.I.Bar("<b>Menu</b>   pick something, press Tab, then R to spawn it in front of you", 46);
            else if (Time.unscaledTime < hint) View3D.I.Bar("<b>First person</b>   WASD walk   Space jump   left / right click = punch or use   Q / E = grab, again = let go   Tab = menu   R = spawn   " + PP3DPlugin.BodyKey.Value + " = leave", 46);
        }
    }
}
