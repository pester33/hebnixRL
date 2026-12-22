using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PPHandheld
{
    [Flags]
    public enum Btn { Up = 1, Down = 2, Left = 4, Right = 8, Menu = 16, View = 32, L3 = 64, R3 = 128, LB = 256, RB = 512, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000, LT = 0x10000, RT = 0x20000 }

    public struct Pad { public Btn Buttons; public float LX, LY, RX, RY; }

    // Everything that touches the device, so the rest can be tested without one.
    public interface IDevice
    {
        bool Read(out Pad pad);
        bool Focused { get; }
        bool Cursor(out int x, out int y);
        bool Window(out int x, out int y, out int w, out int h);
        void MoveTo(int x, int y);
        void Mouse(int button, bool down);
        void Wheel(int amount);
        void Key(ushort vk, bool down);
    }

    public class WindowsDevice : IDevice
    {
        [StructLayout(LayoutKind.Sequential)] public struct XState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
        [StructLayout(LayoutKind.Sequential)] public struct MouseIn { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] public struct KeyIn { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] public struct Union { [FieldOffset(0)] public MouseIn mouse; [FieldOffset(0)] public KeyIn key; }
        [StructLayout(LayoutKind.Sequential)] public struct In { public uint type; public Union u; }
        [StructLayout(LayoutKind.Sequential)] public struct Pt { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] public struct Rc { public int l, t, r, b; }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern uint GetState14(uint user, out XState s);
        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] static extern uint GetState91(uint user, out XState s);
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, In[] inputs, int size);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Pt p);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr w, out Rc r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr w, ref Pt p);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);

        readonly uint pid = (uint)Process.GetCurrentProcess().Id;
        readonly float dead;
        bool old; int user = -1; float nextSearch;

        public WindowsDevice(float deadzone) { dead = deadzone; }

        uint State(uint i, out XState s)
        {
            if (!old) { try { return GetState14(i, out s); } catch (DllNotFoundException) { old = true; } catch (EntryPointNotFoundException) { old = true; } }
            return GetState91(i, out s);
        }

        public bool Read(out Pad pad)
        {
            pad = new Pad(); XState s;
            if (user >= 0) { if (State((uint)user, out s) != 0) { user = -1; return false; } pad = Convert(s); return true; }
            // asking for a controller that isn't there is slow, so only look now and then
            if (UnityEngine.Time.unscaledTime < nextSearch) return false;
            nextSearch = UnityEngine.Time.unscaledTime + 2f;
            for (uint i = 0; i < 4; i++) if (State(i, out s) == 0) { user = (int)i; pad = Convert(s); return true; }
            return false;
        }

        Pad Convert(XState s)
        {
            var p = new Pad { Buttons = (Btn)(s.Buttons & 0xF3FF) };
            if (s.LT > 60) p.Buttons |= Btn.LT;
            if (s.RT > 60) p.Buttons |= Btn.RT;
            Stick(s.LX, s.LY, dead, out p.LX, out p.LY); Stick(s.RX, s.RY, dead, out p.RX, out p.RY);
            return p;
        }

        public static void Stick(short ix, short iy, float dead, out float x, out float y)
        {
            x = Math.Max(-1f, ix / 32767f); y = Math.Max(-1f, iy / 32767f);
            float m = (float)Math.Sqrt(x * x + y * y);
            if (m <= dead) { x = y = 0; return; }
            float k = Math.Min(1f, (m - dead) / (1f - dead)) / m; x *= k; y *= k;
        }

        // Never touch the mouse or keyboard while another program is in front.
        public bool Focused { get { uint p; var w = GetForegroundWindow(); if (w == IntPtr.Zero) return false; GetWindowThreadProcessId(w, out p); return p == pid; } }
        public bool Cursor(out int x, out int y) { Pt p; bool ok = GetCursorPos(out p); x = p.x; y = p.y; return ok; }
        public bool Window(out int x, out int y, out int w, out int h)
        {
            x = y = w = h = 0; var win = GetForegroundWindow(); Rc r; var p = new Pt();
            if (!GetClientRect(win, out r) || !ClientToScreen(win, ref p)) return false;
            x = p.x; y = p.y; w = r.r; h = r.b; return w > 1 && h > 1;
        }

        static void Send(In i) { SendInput(1, new[] { i }, Marshal.SizeOf(typeof(In))); }
        static void Mouse(int dx, int dy, uint data, uint flags) { var i = new In(); i.u.mouse = new MouseIn { dx = dx, dy = dy, data = data, flags = flags }; Send(i); }

        public void MoveTo(int x, int y)
        {
            int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
            if (vw < 2 || vh < 2) return;
            Mouse((int)Math.Ceiling((x - vx) * 65536.0 / vw), (int)Math.Ceiling((y - vy) * 65536.0 / vh), 0, 0x0001 | 0x4000 | 0x8000);
        }
        public void Mouse(int b, bool down) { Mouse(0, 0, 0, b == 0 ? (down ? 0x02u : 0x04u) : (down ? 0x08u : 0x10u)); }
        public void Wheel(int amount) { Mouse(0, 0, unchecked((uint)amount), 0x0800); }
        public void Key(ushort vk, bool down)
        {
            var i = new In { type = 1 };
            bool ext = vk == 0x5B;
            i.u.key = new KeyIn { vk = vk, scan = (ushort)MapVirtualKey(vk, 0), flags = (down ? 0u : 2u) | (ext ? 1u : 0u) };
            Send(i);
        }
    }
}
