using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DjiRc
{
    /// <summary>Presses keys and moves the mouse with SendInput; needs no driver.</summary>
    public sealed class InputSender
    {
        readonly HashSet<int> keysDown = new HashSet<int>();
        int mouseDown;
        double accX, accY;

        public void Update(OutputState o)
        {
            foreach (int vk in o.Keys)
                if (keysDown.Add(vk)) Key(vk, true);
            if (keysDown.Count > o.Keys.Count)
            {
                var release = new List<int>();
                foreach (int vk in keysDown) if (!o.Keys.Contains(vk)) release.Add(vk);
                foreach (int vk in release) { keysDown.Remove(vk); Key(vk, false); }
            }

            int changed = mouseDown ^ o.MouseButtons;
            if ((changed & 1) != 0) Mouse((o.MouseButtons & 1) != 0 ? 0x0002u : 0x0004u, 0, 0);
            if ((changed & 2) != 0) Mouse((o.MouseButtons & 2) != 0 ? 0x0008u : 0x0010u, 0, 0);
            if ((changed & 4) != 0) Mouse((o.MouseButtons & 4) != 0 ? 0x0020u : 0x0040u, 0, 0);
            mouseDown = o.MouseButtons;

            accX += o.MouseDx;
            accY += o.MouseDy;
            int dx = (int)accX, dy = (int)accY;
            accX -= dx;
            accY -= dy;
            if (dx != 0 || dy != 0) Mouse(0x0001u, dx, dy);
        }

        public void ReleaseAll()
        {
            Update(new OutputState());
        }

        static void Key(int vk, bool down)
        {
            var input = new INPUT();
            input.type = 1;
            input.u.ki.wScan = (ushort)MapVirtualKey((uint)vk, 0);
            input.u.ki.dwFlags = 0x0008u | (down ? 0u : 0x0002u) | (Targets.IsExtendedKey(vk) ? 0x0001u : 0u);
            SendInput(1, new INPUT[] { input }, Marshal.SizeOf(typeof(INPUT)));
        }

        static void Mouse(uint flags, int dx, int dy)
        {
            var input = new INPUT();
            input.type = 0;
            input.u.mi.dx = dx;
            input.u.mi.dy = dy;
            input.u.mi.dwFlags = flags;
            SendInput(1, new INPUT[] { input }, Marshal.SizeOf(typeof(INPUT)));
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT
        {
            public int dx, dy;
            public uint mouseData, dwFlags, time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT
        {
            public ushort wVk, wScan;
            public uint dwFlags, time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Explicit)]
        struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern uint SendInput(uint count, INPUT[] inputs, int size);

        [DllImport("user32.dll")]
        static extern uint MapVirtualKey(uint code, uint mapType);
    }
}
