using System;
using System.Runtime.InteropServices;

namespace PP3D
{
    // The VR controllers work the game's mouse and keys, but only while the game is the window in front.
    static class Mouse
    {
        [StructLayout(LayoutKind.Sequential)] public struct MouseIn { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Sequential)] public struct KeyIn { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
        [StructLayout(LayoutKind.Explicit)] public struct Union { [FieldOffset(0)] public MouseIn mouse; [FieldOffset(0)] public KeyIn key; }
        [StructLayout(LayoutKind.Sequential)] public struct In { public uint type; public Union u; }
        [StructLayout(LayoutKind.Sequential)] struct Pt { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct Rc { public int l, t, r, b; }
        [DllImport("user32.dll")] static extern uint SendInput(uint n, In[] i, int size);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr w, out Rc r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr w, ref Pt p);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr LoadLibrary(string file);

        static readonly uint pid = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        public static bool Focused { get { uint p; var w = GetForegroundWindow(); if (w == IntPtr.Zero) return false; GetWindowThreadProcessId(w, out p); return p == pid; } }

        static void Send(In i) { SendInput(1, new[] { i }, Marshal.SizeOf(typeof(In))); }
        static void Send(int x, int y, uint data, uint flags) { var i = new In(); i.u.mouse = new MouseIn { dx = x, dy = y, data = data, flags = flags }; Send(i); }

        // u, v: 0..1 across the game window, from the bottom left
        public static void Move(float u, float v)
        {
            var w = GetForegroundWindow(); Rc r; var p = new Pt();
            if (!GetClientRect(w, out r) || !ClientToScreen(w, ref p)) return;
            int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79); if (vw < 2 || vh < 2) return;
            double x = p.x + u * (r.r - 1), y = p.y + (1 - v) * (r.b - 1);
            Send((int)Math.Ceiling((x - vx) * 65536.0 / vw), (int)Math.Ceiling((y - vy) * 65536.0 / vh), 0, 0x0001 | 0x4000 | 0x8000);
        }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Pt p);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        // how far the mouse moved since last time, then back to the middle of the window
        public static bool Recentre(out int dx, out int dy)
        {
            dx = dy = 0; var w = GetForegroundWindow(); Rc r; var p = new Pt(); Pt c;
            if (!GetClientRect(w, out r) || !ClientToScreen(w, ref p) || !GetCursorPos(out c)) return false;
            int mx = p.x + r.r / 2, my = p.y + r.b / 2; dx = c.x - mx; dy = c.y - my;
            if (dx != 0 || dy != 0) SetCursorPos(mx, my);
            return true;
        }
        public static void Button(int b, bool down) { Send(0, 0, 0, b == 0 ? (down ? 2u : 4u) : (down ? 8u : 16u)); }
        public static void Wheel(int n) { Send(0, 0, unchecked((uint)n), 0x0800); }
        public static void Key(ushort vk, bool down)
        {
            bool ext = vk >= 0x25 && vk <= 0x28;
            var i = new In { type = 1 }; i.u.key = new KeyIn { vk = vk, scan = (ushort)MapVirtualKey(vk, 0), flags = (down ? 0u : 2u) | (ext ? 1u : 0u) }; Send(i);
        }
    }
}
