using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace DjiRc
{
    /// <summary>State of a virtual Xbox 360 pad (same layout as XUSB_REPORT).</summary>
    public struct PadState
    {
        public ushort Buttons;
        public byte LT, RT;
        public short LX, LY, RX, RY;

        public bool Same(PadState o)
        {
            return Buttons == o.Buttons && LT == o.LT && RT == o.RT && LX == o.LX && LY == o.LY && RX == o.RX && RY == o.RY;
        }
    }

    /// <summary>
    /// A virtual Xbox 360 controller plugged into the ViGEmBus driver.
    /// Talks to the bus directly with DeviceIoControl, so no client DLL is needed.
    /// Interface constants follow ViGEmClient's BusShared.h (MIT, Nefarius Software Solutions e.U.).
    /// </summary>
    public sealed class ViGEmPad : IDisposable
    {
        static Guid BusGuid = new Guid("96E42B22-F5E9-42F8-B043-ED0F932F014F");

        const uint IoctlPlugin = 0x002AA004;
        const uint IoctlUnplug = 0x002AA008;
        const uint IoctlCheckVersion = 0x002AA00C;
        const uint IoctlWaitReady = 0x002AA010;
        const uint IoctlXusbSubmit = 0x002AA808;
        const uint CommonVersion = 0x0001;

        const int ErrorIoPending = 997;
        const int ErrorInvalidParameter = 87;

        SafeFileHandle bus;
        uint serial;
        readonly AutoResetEvent done = new AutoResetEvent(false);
        readonly IntPtr overlapped;
        readonly IntPtr inBuf;
        readonly object gate = new object();
        int lastError;

        public static bool BusPresent()
        {
            return FindBusPath() != null;
        }

        public ViGEmPad()
        {
            string path = FindBusPath();
            if (path == null) throw new InvalidOperationException("ViGEmBus driver is not installed");

            overlapped = Marshal.AllocHGlobal(IntPtr.Size * 3 + 8);
            inBuf = Marshal.AllocHGlobal(32);

            bus = CreateFile(path, 0xC0000000u, 3, IntPtr.Zero, 3, 0x80u | 0x20000000u | 0x80000000u | 0x40000000u, IntPtr.Zero);
            if (bus.IsInvalid) throw new InvalidOperationException("cannot open ViGEmBus (error " + Marshal.GetLastWin32Error() + ")");

            if (!Ioctl(IoctlCheckVersion, Pack(8, CommonVersion)))
                throw new InvalidOperationException("ViGEmBus version mismatch (error " + lastError + ")");

            for (uint s = 1; s <= 32 && serial == 0; s++)
            {
                var plug = new byte[16];
                Put32(plug, 0, 16);
                Put32(plug, 4, s);
                Put32(plug, 8, 0);              // Xbox360Wired
                Put16(plug, 12, 0x045E);        // Microsoft
                Put16(plug, 14, 0x028E);        // Xbox 360 controller
                if (!Ioctl(IoctlPlugin, plug)) continue;
                if (Ioctl(IoctlWaitReady, Pack(8, s)) || lastError == ErrorInvalidParameter)
                {
                    serial = s;
                }
                else
                {
                    int err = lastError;
                    Ioctl(IoctlUnplug, Pack(8, s));
                    throw new InvalidOperationException("virtual pad did not become ready (error " + err + ")");
                }
            }
            if (serial == 0) throw new InvalidOperationException("ViGEmBus has no free slot (error " + lastError + ")");
        }

        public void Update(PadState s)
        {
            var r = new byte[20];
            Put32(r, 0, 20);
            Put32(r, 4, serial);
            Put16(r, 8, s.Buttons);
            r[10] = s.LT;
            r[11] = s.RT;
            Put16(r, 12, (ushort)s.LX);
            Put16(r, 14, (ushort)s.LY);
            Put16(r, 16, (ushort)s.RX);
            Put16(r, 18, (ushort)s.RY);
            Ioctl(IoctlXusbSubmit, r);
        }

        bool Ioctl(uint code, byte[] input)
        {
            lock (gate)
            {
                if (bus == null || bus.IsInvalid || bus.IsClosed) return false;
                Marshal.Copy(input, 0, inBuf, input.Length);
                for (int i = 0; i < IntPtr.Size * 3 + 8; i++) Marshal.WriteByte(overlapped, i, 0);
                Marshal.WriteIntPtr(overlapped, IntPtr.Size * 2 + 8, done.SafeWaitHandle.DangerousGetHandle());

                uint transferred;
                lastError = 0;
                bool ok = DeviceIoControl(bus, code, inBuf, (uint)input.Length, IntPtr.Zero, 0, out transferred, overlapped);
                if (!ok)
                {
                    lastError = Marshal.GetLastWin32Error();
                    if (lastError == ErrorIoPending)
                    {
                        ok = GetOverlappedResult(bus, overlapped, out transferred, true);
                        lastError = ok ? 0 : Marshal.GetLastWin32Error();
                    }
                }
                return ok;
            }
        }

        public void Dispose()
        {
            if (bus != null && !bus.IsInvalid && !bus.IsClosed)
            {
                if (serial != 0) Ioctl(IoctlUnplug, Pack(8, serial));
                serial = 0;
                lock (gate) bus.Close();
            }
        }

        static byte[] Pack(uint a, uint b)
        {
            var r = new byte[8];
            Put32(r, 0, a);
            Put32(r, 4, b);
            return r;
        }

        static void Put32(byte[] d, int o, uint v)
        {
            d[o] = (byte)v; d[o + 1] = (byte)(v >> 8); d[o + 2] = (byte)(v >> 16); d[o + 3] = (byte)(v >> 24);
        }

        static void Put16(byte[] d, int o, ushort v)
        {
            d[o] = (byte)v; d[o + 1] = (byte)(v >> 8);
        }

        static string FindBusPath()
        {
            IntPtr set = SetupDiGetClassDevs(ref BusGuid, IntPtr.Zero, IntPtr.Zero, 0x02 | 0x10);
            if (set == new IntPtr(-1)) return null;
            try
            {
                var data = new SP_DEVICE_INTERFACE_DATA();
                data.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref BusGuid, 0, ref data)) return null;

                uint needed;
                SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out needed, IntPtr.Zero);
                if (needed == 0) return null;
                IntPtr detail = Marshal.AllocHGlobal((int)needed);
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(set, ref data, detail, needed, out needed, IntPtr.Zero)) return null;
                    return Marshal.PtrToStringUni(new IntPtr(detail.ToInt64() + 4));
                }
                finally { Marshal.FreeHGlobal(detail); }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVICE_INTERFACE_DATA
        {
            public uint cbSize;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwnd, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid classGuid, uint index, ref SP_DEVICE_INTERFACE_DATA data);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, uint size, out uint required, IntPtr devInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr inBuf, uint inSize, IntPtr outBuf, uint outSize, out uint returned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetOverlappedResult(SafeFileHandle h, IntPtr overlapped, out uint transferred, bool wait);
    }
}
