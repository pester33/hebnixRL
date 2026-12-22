using System;
using System.Collections.Generic;

namespace PPHandheld
{
    // Turns the controller into game actions, a mouse and a few keys.
    public class Controls
    {
        readonly IDevice dev;
        public float CursorSpeed = 1f;
        public Func<bool> InMenu = () => false;      // right stick scrolls instead of moving the camera
        public Action OpenLoader = () => { };
        public bool Connected, Shift;
        public float ShiftTime;

        // game actions held down by the controller this frame
        readonly Dictionary<string, int> held = new Dictionary<string, int>();
        readonly HashSet<string> down = new HashSet<string>(), up = new HashSet<string>();
        public bool Held(string a) { return held.ContainsKey(a); }
        public bool Down(string a) { return down.Contains(a); }
        public bool Up(string a) { return up.Contains(a); }

        // what each pressed button started, so letting go always ends the same thing
        readonly Dictionary<Btn, Action> release = new Dictionary<Btn, Action>();
        Btn last; int tool; float cx, cy, scroll; bool moving, panX, panXNeg, panY, panYNeg;

        static readonly Btn[] all = (Btn[])Enum.GetValues(typeof(Btn));
        public Controls(IDevice d) { dev = d; }

        void Start(string a) { int n; held.TryGetValue(a, out n); held[a] = n + 1; if (n == 0) down.Add(a); }
        void Stop(string a) { int n; if (!held.TryGetValue(a, out n)) return; if (n > 1) held[a] = n - 1; else { held.Remove(a); up.Add(a); } }
        Action Do(string a) { Start(a); return () => Stop(a); }
        Action Mouse(int b) { dev.Mouse(b, true); return () => dev.Mouse(b, false); }
        Action Key(ushort vk) { dev.Key(vk, true); return () => dev.Key(vk, false); }
        void Set(ref bool was, bool now, string a) { if (now == was) return; was = now; if (now) Start(a); else Stop(a); }

        public void Tick(float dt)
        {
            down.Clear(); up.Clear();
            Pad p;
            Connected = dev.Read(out p);
            if (!Connected || !dev.Focused) { ReleaseAll(); return; }

            var pressed = p.Buttons & ~last; var gone = last & ~p.Buttons; last = p.Buttons;
            Shift = (p.Buttons & Btn.View) != 0; ShiftTime = Shift ? ShiftTime + dt : 0f;
            foreach (var b in all)
            {
                Action end;
                if ((gone & b) != 0 && release.TryGetValue(b, out end)) { release.Remove(b); end(); }
                if ((pressed & b) != 0 && (end = Press(b)) != null) release[b] = end;
            }
            Cursor(p, dt);

            bool menu = InMenu();
            Set(ref panX, !menu && p.RX > .35f, "panRight"); Set(ref panXNeg, !menu && p.RX < -.35f, "panLeft");
            Set(ref panY, !menu && p.RY > .35f, "panUp"); Set(ref panYNeg, !menu && p.RY < -.35f, "panDown");
            if (menu && p.RY != 0f)
            {
                scroll += p.RY * dt * 1400f;
                int n = (int)(scroll / 30f) * 30;
                if (n != 0) { scroll -= n; dev.Wheel(n); }
            }
            else scroll = 0f;
        }

        Action Press(Btn b)
        {
            bool grabbing = release.ContainsKey(Btn.A);
            if (Shift)
                switch (b)
                {
                    case Btn.A: { Start("fast"); var m = Mouse(0); return () => { m(); Stop("fast"); }; }
                    case Btn.B: return Do("delete");
                    case Btn.X: return Do("copy");
                    case Btn.Y: return Do("paste");
                    case Btn.LB: return Do("flip");
                    case Btn.RB: return Do("spawnLeft");
                    case Btn.LT: return Do("snap");
                    case Btn.RT: return Do("fast");
                    case Btn.Up: return Do("toggleLimbStatus");
                    case Btn.Left: return Do("toolPowerToggle");
                    case Btn.Down: return Do("freezeSelection");
                    case Btn.Right: return Do("toggleThermalVision");
                    case Btn.Menu: OpenLoader(); return null;
                    case Btn.L3: return Key(0x77); // F8, Multiplayer
                    case Btn.R3: return null;
                }
            switch (b)
            {
                case Btn.A: return Mouse(0);
                case Btn.B: return Mouse(1);
                case Btn.X: return Do("activateDirect");
                case Btn.Y: return Do("spawnRight");
                case Btn.LB: return grabbing ? Do("left") : Tool(-1);
                case Btn.RB: return grabbing ? Do("right") : Tool(1);
                case Btn.LT: return Do("zoomOut");
                case Btn.RT: return Do("zoomIn");
                case Btn.Up: return Do("toybox");
                case Btn.Left: return Do("undo");
                case Btn.Down: return Do("slowmo");
                case Btn.Right: return Do("time");
                case Btn.Menu: return Key(0x1B);
                case Btn.R3: // Windows' own on-screen keyboard: Win + Ctrl + O
                    dev.Key(0x5B, true); dev.Key(0x11, true); dev.Key(0x4F, true); dev.Key(0x4F, false); dev.Key(0x11, false); dev.Key(0x5B, false);
                    return null;
            }
            return null;
        }

        Action Tool(int step) { tool = (tool + step + 9) % 9; return Do("tool" + (tool + 1)); }

        void Cursor(Pad p, float dt)
        {
            if (p.LX == 0f && p.LY == 0f) { moving = false; return; }
            int x, y, wx, wy, ww, wh;
            if (!dev.Window(out wx, out wy, out ww, out wh) || !dev.Cursor(out x, out y)) return;
            // start from the real cursor, in case a finger or a mouse moved it; keep the fractions while moving
            if (!moving || Math.Abs(x - cx) > 3 || Math.Abs(y - cy) > 3) { cx = x; cy = y; }
            moving = true;
            float m = (float)Math.Sqrt(p.LX * p.LX + p.LY * p.LY);
            float v = m * wh * 1.1f * CursorSpeed * ((last & Btn.L3) != 0 && !Shift ? .3f : 1f) * Math.Min(dt, .05f); // m * stick = gentle near the middle
            cx = Math.Max(wx, Math.Min(wx + ww - 1, cx + p.LX * v)); cy = Math.Max(wy, Math.Min(wy + wh - 1, cy - p.LY * v));
            int nx = (int)Math.Round(cx), ny = (int)Math.Round(cy);
            if (nx != x || ny != y) dev.MoveTo(nx, ny);
        }

        public void ReleaseAll()
        {
            foreach (var e in new List<Action>(release.Values)) e();
            release.Clear();
            Set(ref panX, false, "panRight"); Set(ref panXNeg, false, "panLeft"); Set(ref panY, false, "panUp"); Set(ref panYNeg, false, "panDown");
            last = 0; Shift = false; ShiftTime = 0f; moving = false; scroll = 0f;
        }
    }
}
