using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using PPModLoader;
using UnityEngine;
using Valve.VR;

namespace PP3D
{
    // The scene stands in front of you like a small stage. The flat game screen floats next to it for the menus.
    public class VrView : MonoBehaviour
    {
        const int Layer = 31;
        public bool Running;
        string message; float messageUntil;
        CVRSystem sys;
        readonly RenderTexture[] eye = new RenderTexture[2];
        RenderTexture screen;
        Camera cam;
        readonly TrackedDevicePose_t[] poses = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount], game = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
        int oldSync, oldRate; bool wasOn;
        bool placed; Rig rig;
        GameObject panel; readonly Hand[] hands = { new Hand(), new Hand() };
        Material flat; int active = 1; uint frame;
        readonly Dictionary<string, ushort> keysDown = new Dictionary<string, ushort>();
        bool lmb, rmb;
        public bool Stage; bool panelOpen, turned; float roomYaw; Vector3 roomAt; bool wasA;

        class Hand { public GameObject body, beam; public bool tracked; public Vector3 pos, fwd; public float trigger; public bool grip, a, b, click; public Vector2 stick; public bool wasB, wasClick; }

        // metres in the room -> units in the game
        public struct Rig
        {
            public Vector3 Centre; public Vector3 Right, Fwd; public Vector3 Pivot; public float Scale;
            public static Rig Facing(Vector3 head, Vector3 look, float distance)
            {
                float l = (float)Math.Sqrt(look.x * look.x + look.z * look.z); if (l < 1e-3f) { look = new Vector3(0, 0, 1); l = 1f; }
                var f = new Vector3(look.x / l, 0f, look.z / l);
                return new Rig { Fwd = f, Right = new Vector3(f.z, 0f, -f.x), Centre = new Vector3(head.x + f.x * distance, head.y - .15f, head.z + f.z * distance), Scale = 1f };
            }
            public Vector3 Turn(Vector3 d) { return new Vector3(d.x * Right.x + d.z * Right.z, d.y, d.x * Fwd.x + d.z * Fwd.z); }
            public Vector3 Point(Vector3 p) { var d = Turn(new Vector3(p.x - Centre.x, p.y - Centre.y, p.z - Centre.z)); return new Vector3(Pivot.x + d.x * Scale, Pivot.y + d.y * Scale, Pivot.z + d.z * Scale); }
        }

        // OpenVR counts depth the other way round
        public static void Read(HmdMatrix34_t m, out Vector3 pos, out Vector3 right, out Vector3 up, out Vector3 fwd)
        {
            pos = new Vector3(m.m3, m.m7, -m.m11);
            right = new Vector3(m.m0, m.m4, -m.m8); up = new Vector3(m.m1, m.m5, -m.m9); fwd = new Vector3(-m.m2, -m.m6, m.m10);
        }
        public static HmdMatrix34_t Mul(HmdMatrix34_t a, HmdMatrix34_t b)
        {
            return new HmdMatrix34_t
            {
                m0 = a.m0 * b.m0 + a.m1 * b.m4 + a.m2 * b.m8, m1 = a.m0 * b.m1 + a.m1 * b.m5 + a.m2 * b.m9, m2 = a.m0 * b.m2 + a.m1 * b.m6 + a.m2 * b.m10, m3 = a.m0 * b.m3 + a.m1 * b.m7 + a.m2 * b.m11 + a.m3,
                m4 = a.m4 * b.m0 + a.m5 * b.m4 + a.m6 * b.m8, m5 = a.m4 * b.m1 + a.m5 * b.m5 + a.m6 * b.m9, m6 = a.m4 * b.m2 + a.m5 * b.m6 + a.m6 * b.m10, m7 = a.m4 * b.m3 + a.m5 * b.m7 + a.m6 * b.m11 + a.m7,
                m8 = a.m8 * b.m0 + a.m9 * b.m4 + a.m10 * b.m8, m9 = a.m8 * b.m1 + a.m9 * b.m5 + a.m10 * b.m9, m10 = a.m8 * b.m2 + a.m9 * b.m6 + a.m10 * b.m10, m11 = a.m8 * b.m3 + a.m9 * b.m7 + a.m10 * b.m11 + a.m11
            };
        }

        void Say(string s) { message = s; messageUntil = Time.unscaledTime + 10f; Log.Info("PP 3D VR: " + s); }

        void Update()
        {
            if (!Input.GetKeyDown(PP3DPlugin.VrKey.Value)) return;
            if (Running) { Stop(); Say("VR is off."); }
            else { try { Begin(); } catch (Exception e) { Log.Error("PP 3D VR: " + e); Stop(); Say("VR could not start: " + e.Message); } }
        }

        void Begin()
        {
            if (!Global.main) { Say("Load a map first, then start VR."); return; }
            string dll = Path.Combine(Path.Combine(Path.Combine(PP3DPlugin.Root, "PPModLoader"), "native"), "openvr_api.dll");
            if (!File.Exists(dll) || Mouse.LoadLibrary(dll) == IntPtr.Zero) { Say("openvr_api.dll is missing from PPModLoader\\native. Unzip PP 3D again."); return; }
            if (!OpenVR.IsRuntimeInstalled()) { Say("Install SteamVR from Steam first. It's free."); return; }
            if (!OpenVR.IsHmdPresent()) { Say("No headset found. Connect it and start SteamVR, then try again."); return; }
            var err = EVRInitError.None;
            sys = OpenVR.Init(ref err, EVRApplicationType.VRApplication_Scene);
            if (err != EVRInitError.None || sys == null || OpenVR.Compositor == null) { sys = null; Say("SteamVR said: " + OpenVR.GetStringForHmdError(err)); return; }
            OpenVR.Compositor.SetTrackingSpace(ETrackingUniverseOrigin.TrackingUniverseStanding);

            uint w = 0, h = 0; sys.GetRecommendedRenderTargetSize(ref w, ref h);
            for (int i = 0; i < 2; i++) { eye[i] = new RenderTexture((int)w, (int)h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 }; eye[i].Create(); }
            screen = new RenderTexture(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32); screen.Create();
            flat = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave };
            cam = new GameObject("PP 3D eye").AddComponent<Camera>(); DontDestroyOnLoad(cam.gameObject);
            cam.enabled = false; cam.stereoTargetEye = StereoTargetEyeMask.None; cam.clearFlags = CameraClearFlags.SolidColor;
            panel = Shape("PP 3D screen", PrimitiveType.Quad, Color.white, 30000);
            var pm = new Material(flat) { mainTexture = screen }; if (SystemInfo.graphicsUVStartsAtTop) { pm.mainTextureScale = new Vector2(1, -1); pm.mainTextureOffset = new Vector2(0, 1); }
            panel.GetComponent<MeshRenderer>().sharedMaterial = pm;
            foreach (var hand in hands) { hand.body = Shape("PP 3D hand", PrimitiveType.Cube, new Color(1f, .6f, .15f), 30002); hand.beam = Shape("PP 3D beam", PrimitiveType.Cube, new Color(1f, .75f, .4f, .8f), 30001); }

            oldSync = QualitySettings.vSyncCount; oldRate = Application.targetFrameRate; wasOn = View3D.I.On; View3D.I.On = true;
            View3D.I.Main.cullingMask &= ~(1 << Layer);
            placed = false; Running = true; frame = 0; panelOpen = false; if (!Stage) { Body.I.Leave(); Body.I.Enter(true); if (!Body.I.On) Stage = true; }
            StartCoroutine(Loop());
            Say("VR is on, " + w + "x" + h + " per eye. Keep the game window in front.");
        }

        GameObject Shape(string name, PrimitiveType type, Color c, int order)
        {
            var g = GameObject.CreatePrimitive(type); g.name = name; g.layer = Layer; Destroy(g.GetComponent<Collider>()); DontDestroyOnLoad(g);
            var r = g.GetComponent<MeshRenderer>(); r.sharedMaterial = new Material(flat) { color = c }; r.sortingOrder = order; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return g;
        }

        void Stop()
        {
            LetGo(); if (Body.I && Body.I.Vr) Body.I.Leave();
            if (Running) { QualitySettings.vSyncCount = oldSync; Application.targetFrameRate = oldRate; View3D.I.On = wasOn; }
            Running = false; StopAllCoroutines();
            if (sys != null) { sys = null; OpenVR.Shutdown(); }
            if (cam) Destroy(cam.gameObject); if (panel) Destroy(panel);
            foreach (var h in hands) { if (h.body) Destroy(h.body); if (h.beam) Destroy(h.beam); }
            for (int i = 0; i < 2; i++) if (eye[i]) { eye[i].Release(); Destroy(eye[i]); eye[i] = null; }
            if (screen) { screen.Release(); Destroy(screen); screen = null; }
        }
        void OnDestroy() { Stop(); }
        void OnApplicationQuit() { Stop(); }

        IEnumerator Loop()
        {
            var end = new WaitForEndOfFrame();
            while (Running)
            {
                yield return end;
                string bad = null;
                try { Frame(); } catch (Exception e) { bad = e.Message; Log.Error("PP 3D VR: " + e); }
                if (bad != null) { Stop(); Say("VR stopped: " + bad); yield break; }
            }
        }

        void Frame()
        {
            // the headset sets the speed, not the monitor
            if (QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;
            if (Application.targetFrameRate != -1) Application.targetFrameRate = -1;
            var ev = new VREvent_t();
            while (sys.PollNextEvent(ref ev, (uint)Marshal.SizeOf(typeof(VREvent_t))))
                if ((EVREventType)ev.eventType == EVREventType.VREvent_Quit) { sys.AcknowledgeQuit_Exiting(); Stop(); Say("SteamVR closed, so VR is off."); return; }

            if (screen.width != Screen.width || screen.height != Screen.height) { screen.Release(); screen.width = Screen.width; screen.height = Screen.height; screen.Create(); }
            if (frame++ % 2 == 0) ScreenCapture.CaptureScreenshotIntoRenderTexture(screen);

            var ce = OpenVR.Compositor.WaitGetPoses(poses, game);
            if (ce == EVRCompositorError.DoNotHaveFocus) { LetGo(); return; }
            var main = View3D.I.Main;
            if (!main || !Global.main) { LetGo(); return; }
            var hp = poses[0]; if (!hp.bPoseIsValid) return;

            Vector3 pos, right, up, fwd; Read(hp.mDeviceToAbsoluteTracking, out pos, out right, out up, out fwd);
            if (Body.I.Vr && !Body.I.On) { Stop(); return; }
            if (Body.I.On) Inside(pos, fwd);
            else {
            if (!placed) { rig = Rig.Facing(pos, fwd, PP3DPlugin.VrDistance.Value); placed = true; }
            rig.Scale = main.orthographicSize * 2f / Mathf.Clamp(PP3DPlugin.VrSize.Value, .3f, 10f);
            rig.Pivot = new Vector3(main.transform.position.x, main.transform.position.y, 0f);

            PlacePanel(); }
            Hands(main);
            cam.cullingMask = (main.cullingMask & ~(1 << 5)) | (1 << Layer); cam.backgroundColor = new Color(.05f, .05f, .06f);
            float near = .05f * rig.Scale, far = (Body.I.On ? 300f : 60f) * rig.Scale;
            cam.nearClipPlane = near; cam.farClipPlane = far;
            for (int i = 0; i < 2; i++)
            {
                var e = (EVREye)i; Read(Mul(hp.mDeviceToAbsoluteTracking, sys.GetEyeToHeadTransform(e)), out pos, out right, out up, out fwd);
                var p = new Pose3 { Pos = rig.Point(pos), Right = rig.Turn(right), Up = rig.Turn(up), Fwd = rig.Turn(fwd) };
                float l = 0, r = 0, t = 0, b = 0; sys.GetProjectionRaw(e, ref l, ref r, ref t, ref b);
                cam.targetTexture = eye[i];
                cam.transform.SetPositionAndRotation(p.Pos, Quaternion.LookRotation(p.Fwd, p.Up));
                cam.worldToCameraMatrix = p.View();
                cam.projectionMatrix = Pose3.Frustum(l, r, Mathf.Min(t, b), Mathf.Max(t, b), near, far); // SteamVR calls the upper edge "bottom"
                cam.Render();
            }
            var space = QualitySettings.activeColorSpace == ColorSpace.Linear ? EColorSpace.Linear : EColorSpace.Gamma;
            var bounds = new VRTextureBounds_t { uMin = 0, uMax = 1, vMin = 1, vMax = 0 }; // Unity keeps pictures upside down here
            // asking for the pointer also waits until Unity has finished drawing
            IntPtr left = eye[0].GetNativeTexturePtr(), rightEye = eye[1].GetNativeTexturePtr();
            Submit(EVREye.Eye_Left, left, space, bounds); Submit(EVREye.Eye_Right, rightEye, space, bounds);
            OpenVR.Compositor.PostPresentHandoff();
        }

        bool complained;
        void Submit(EVREye e, IntPtr tex, EColorSpace space, VRTextureBounds_t b)
        {
            var t = new Texture_t { handle = tex, eType = ETextureType.DirectX, eColorSpace = space };
            var err = OpenVR.Compositor.Submit(e, ref t, ref b, EVRSubmitFlags.Submit_Default);
            if (err != EVRCompositorError.None && !complained) { complained = true; Log.Error("PP 3D VR: the headset refused a picture: " + err); }
        }

        // ---- inside the world: your room moves with your body ----
        void Inside(Vector3 head, Vector3 look)
        {
            var b = Body.I; float s = b.Metre;
            if (!placed)
            {
                roomYaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg - 90f; placed = true; panel.SetActive(panelOpen); // start looking along the world
                var h0 = Room(roomYaw).Turn(head); roomAt = new Vector3(b.Position.x - h0.x * s, 0f, -h0.z * s);
            }
            else roomAt.x += b.TakeShift(Time.unscaledDeltaTime);
            rig = Room(roomYaw); rig.Scale = s;
            float z = roomAt.z + rig.Turn(head).z * s; roomAt.z += Mathf.Clamp(z, -b.Limit, b.Limit) - z; // stay in the room
            rig.Pivot = new Vector3(roomAt.x, b.FeetY, roomAt.z);
        }
        static Rig Room(float yaw)
        {
            float a = yaw * Mathf.Deg2Rad;
            return new Rig { Right = new Vector3(Mathf.Cos(a), 0f, -Mathf.Sin(a)), Fwd = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)), Scale = 1f, Centre = new Vector3(0f, 0f, 0f), Pivot = new Vector3(0f, 0f, 0f) };
        }

        void InsideHands()
        {
            var b = Body.I; var l = hands[0]; var r = hands[1];
            Vector3 pos, right, up, fwd; Read(poses[0].mDeviceToAbsoluteTracking, out pos, out right, out up, out fwd);
            var look = rig.Turn(fwd); b.VrInput(rig.Point(pos), look, l.stick, r.a && !wasA && !panelOpen); wasA = r.a;
            Vector3 br, bu, bf; Body.Axes(b.Yaw, 0f, out br, out bu, out bf); if (l.stick.sqrMagnitude > .04f) roomAt.z += (bf.z * l.stick.y + br.z * l.stick.x) * b.Height * 1.5f * Time.unscaledDeltaTime;
            for (int i = 0; i < 2; i++)
            {
                var h = hands[i]; h.body.SetActive(false); h.beam.SetActive(panelOpen && h.tracked && i == active); if (!h.tracked) continue;
                b.VrHand(i, h.pos, h.fwd, h.grip, h.trigger > .5f && !panelOpen);
                var f = b.Hand(i); if (f.hit > .5f) { uint id = sys.GetTrackedDeviceIndexForControllerRole(i == 0 ? ETrackedControllerRole.LeftHand : ETrackedControllerRole.RightHand); sys.TriggerHapticPulse(id, 0, (ushort)Mathf.Clamp(f.hit / b.Height * 700f, 500f, 3900f)); f.hit = 0f; }
            }
            // snap turn, around your own head
            if (Mathf.Abs(r.stick.x) < .4f) turned = false;
            else if (Mathf.Abs(r.stick.x) > .7f && !turned && !panelOpen)
            {
                turned = true; var was = rig.Turn(pos); roomYaw -= r.stick.x > 0f ? 45f : -45f; var now = Room(roomYaw).Turn(pos);
                roomAt.x += (was.x - now.x) * rig.Scale; roomAt.z += (was.z - now.z) * rig.Scale;
            }
            // B = menu screen in front of you, X = spawn what you picked, stick click = small stage
            if (r.b && !r.wasB) { panelOpen = !panelOpen; b.Menu = panelOpen; if (panelOpen) Body.ShowItems(); panel.SetActive(panelOpen); if (panelOpen) FacePanel(rig.Point(pos), look); }
            if (l.a && !l.wasB) b.Spawn(); l.wasB = l.a; r.wasB = r.b;
            if (r.click && !r.wasClick) { r.wasClick = true; Stage = true; b.Leave(); View3D.I.On = true; placed = false; panelOpen = false; panel.SetActive(true); }
            r.wasClick = r.click;
        }
        void FacePanel(Vector3 head, Vector3 look)
        {
            float s = rig.Scale; pBack = new Vector3(look.x, 0f, look.z).normalized; if (pBack.sqrMagnitude < .1f) pBack = new Vector3(1f, 0f, 0f);
            pRight = new Vector3(pBack.z, 0f, -pBack.x); pUp = new Vector3(0f, 1f, 0f); pH = .8f * s; pW = pH * Screen.width / Mathf.Max(1, Screen.height); pPos = head + pBack * (1.2f * s);
            panel.transform.SetPositionAndRotation(pPos, Quaternion.LookRotation(pBack, pUp)); panel.transform.localScale = new Vector3(pW, pH, 1f);
        }

        // ---- floating screen: to the left of the stage, turned towards you ----
        Vector3 pPos, pRight, pUp, pBack; float pW, pH;
        void PlacePanel()
        {
            float d = PP3DPlugin.VrDistance.Value, s = rig.Scale, a = -55f * Mathf.Deg2Rad;
            pH = .75f * s; pW = pH * Screen.width / Mathf.Max(1, Screen.height);
            var eye0 = new Vector3(rig.Pivot.x, rig.Pivot.y + .15f * s, -d * s);
            pBack = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)); pRight = new Vector3(pBack.z, 0f, -pBack.x); pUp = new Vector3(0, 1, 0);
            pPos = eye0 + pBack * (1.25f * s);
            panel.transform.SetPositionAndRotation(pPos, Quaternion.LookRotation(pBack, pUp)); panel.transform.localScale = new Vector3(pW, pH, 1f);
        }

        public static bool HitPanel(Vector3 from, Vector3 dir, Vector3 pos, Vector3 right, Vector3 up, Vector3 back, float w, float h, out Vector2 uv, out float dist)
        {
            uv = new Vector2(); float dn = dir.x * back.x + dir.y * back.y + dir.z * back.z; dist = 0f;
            if (dn < 1e-4f) return false;
            var d = new Vector3(pos.x - from.x, pos.y - from.y, pos.z - from.z);
            dist = (d.x * back.x + d.y * back.y + d.z * back.z) / dn; if (dist <= 0f) return false;
            var q = new Vector3(from.x + dir.x * dist - pos.x, from.y + dir.y * dist - pos.y, from.z + dir.z * dist - pos.z);
            uv = new Vector2((q.x * right.x + q.y * right.y + q.z * right.z) / w + .5f, (q.x * up.x + q.y * up.y + q.z * up.z) / h + .5f);
            return uv.x >= 0f && uv.x <= 1f && uv.y >= 0f && uv.y <= 1f;
        }

        // ---- controllers ----
        void Hands(Camera main)
        {
            for (int i = 0; i < 2; i++)
            {
                var h = hands[i]; uint id = sys.GetTrackedDeviceIndexForControllerRole(i == 0 ? ETrackedControllerRole.LeftHand : ETrackedControllerRole.RightHand);
                var st = new VRControllerState_t();
                h.tracked = id < poses.Length && id != 0 && poses[id].bPoseIsValid && sys.GetControllerState(id, ref st, (uint)Marshal.SizeOf(typeof(VRControllerState_t)));
                h.body.SetActive(h.tracked); h.beam.SetActive(h.tracked && i == active);
                if (!h.tracked) { h.trigger = 0f; h.grip = h.a = h.b = h.click = false; h.stick = Vector2.zero; continue; }
                Vector3 pos, right, up, fwd; Read(poses[id].mDeviceToAbsoluteTracking, out pos, out right, out up, out fwd);
                var aim = new Vector3(fwd.x * .82f - up.x * .57f, fwd.y * .82f - up.y * .57f, fwd.z * .82f - up.z * .57f); // controllers point a bit down from the handle
                h.pos = rig.Point(pos); h.fwd = rig.Turn(aim);
                h.body.transform.SetPositionAndRotation(h.pos, Quaternion.LookRotation(h.fwd)); h.body.transform.localScale = new Vector3(.03f, .03f, .11f) * rig.Scale;
                h.trigger = st.rAxis1.x; h.stick = new Vector2(st.rAxis0.x, st.rAxis0.y);
                h.grip = Down(st, EVRButtonId.k_EButton_Grip); h.a = Down(st, EVRButtonId.k_EButton_A); h.b = Down(st, EVRButtonId.k_EButton_ApplicationMenu); h.click = Down(st, EVRButtonId.k_EButton_SteamVR_Touchpad);
                if (h.trigger > .6f && !lmb && i != active) active = i;
            }
            if (Body.I.On) { InsideHands(); if (!panelOpen) { LetGo(); return; } }
            if (!Mouse.Focused) { LetGo(); return; }

            var p = hands[active]; var other = hands[1 - active];
            if (p.tracked)
            {
                Vector2 uv; float dist; bool aimed = HitPanel(p.pos, p.fwd, pPos, pRight, pUp, pBack, pW, pH, out uv, out dist);
                if (!aimed && !Body.I.On)
                {
                    Vector2 w, px;
                    if (Pose3.Hit(p.pos, p.fwd, out w) && View3D.I.WorldToScreen(new Vector3(w.x, w.y, 0f), out px))
                    {
                        uv = new Vector2(px.x / main.pixelWidth, px.y / main.pixelHeight); aimed = uv.x > 0f && uv.x < 1f && uv.y > 0f && uv.y < 1f;
                        dist = Mathf.Abs(p.pos.z / Mathf.Min(-1e-4f, -Mathf.Abs(p.fwd.z)));
                    }
                }
                float len = aimed ? dist : 4f * rig.Scale;
                p.beam.transform.SetPositionAndRotation(p.pos + p.fwd * (len / 2f), Quaternion.LookRotation(p.fwd)); p.beam.transform.localScale = new Vector3(.004f * rig.Scale, .004f * rig.Scale, len);
                if (aimed) Mouse.Move(uv.x, uv.y);
                Set(ref lmb, 0, p.trigger > (lmb ? .35f : .6f) && (aimed || lmb)); Set(ref rmb, 1, p.grip && (aimed || rmb));
            }
            else { Set(ref lmb, 0, false); Set(ref rmb, 1, false); }

            if (Body.I.On) return;
            Key("activateDirect", p.a); Key("spawnRight", p.b);
            Key("left", p.stick.x < -.6f); Key("right", p.stick.x > .6f);
            if (Mathf.Abs(p.stick.y) > .5f && frame % 6 == 0) Mouse.Wheel(p.stick.y > 0f ? 60 : -60);
            Key("panLeft", other.stick.x < -.5f); Key("panRight", other.stick.x > .5f); Key("panDown", other.stick.y < -.5f); Key("panUp", other.stick.y > .5f);
            Key("time", other.a); Key("undo", other.b);
            if (other.click && !other.wasClick) placed = false; // face the stage again
            if (p.click && !p.wasClick) { Stage = false; Body.I.Enter(true); panelOpen = false; }
            other.wasClick = other.click; p.wasClick = p.click;
        }
        static bool Down(VRControllerState_t s, EVRButtonId b) { return (s.ulButtonPressed & (1ul << (int)b)) != 0; }
        void Set(ref bool was, int b, bool now) { if (was != now) { was = now; Mouse.Button(b, now); } }

        // uses whatever key the player has set for that action
        void Key(string action, bool down)
        {
            ushort vk;
            if (keysDown.TryGetValue(action, out vk)) { if (!down) { keysDown.Remove(action); Mouse.Key(vk, false); } return; }
            InputAction a; if (!down || !InputSystem.Actions.TryGetValue(action, out a) || (vk = Vk(a.Key)) == 0) return;
            keysDown[action] = vk; Mouse.Key(vk, true);
        }
        public static ushort Vk(KeyCode k)
        {
            int n = (int)k;
            if (n >= 97 && n <= 122) return (ushort)(n - 32);
            if (n >= 48 && n <= 57 || n == 32 || n == 9 || n == 13 || n == 27) return (ushort)n;
            return k == KeyCode.UpArrow ? (ushort)0x26 : k == KeyCode.DownArrow ? (ushort)0x28 : k == KeyCode.LeftArrow ? (ushort)0x25 : k == KeyCode.RightArrow ? (ushort)0x27 : (ushort)0;
        }
        void LetGo()
        {
            Set(ref lmb, 0, false); Set(ref rmb, 1, false);
            foreach (var v in keysDown.Values) Mouse.Key(v, false); keysDown.Clear();
        }

        void OnGUI() { if (message != null && Time.unscaledTime < messageUntil) View3D.I.Bar("<b>VR</b>   " + message, 84); }
    }
}
