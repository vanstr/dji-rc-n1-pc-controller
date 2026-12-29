using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace DjiRc
{
    /// <summary>
    /// Built-in tests. They need no controller and no test framework, so the program can be checked on any
    /// machine that can build it. Run with "dji-rc selftest"; the exit code is 0 only when all pass.
    /// </summary>
    static class SelfTest
    {
        const int VkF13 = 0x7C;     // a key no keyboard has and no program reacts to
        const uint DesktopSwitchDesktop = 0x0100;

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
        [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);

        struct Point { public int X, Y; }

        static int failures;

        public static int Run()
        {
            failures = 0;
            Framing();
            ConfigRoundTrip();
            GamepadMapping();
            KeyboardMapping();
            TapTargets();
            WindowsOutput();

            Console.WriteLine("  info  ViGEmBus driver: " + (ViGEmPad.BusPresent() ? "installed" : "not installed"));
            Console.WriteLine(failures == 0 ? "All checks passed." : failures + " check(s) FAILED.");
            return failures == 0 ? ExitCode.Ok : ExitCode.Error;
        }

        static void Check(bool ok, string what)
        {
            Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + what);
            if (!ok) failures++;
        }

        // ---- fixtures ---------------------------------------------------------------------------

        /// <summary>A channel payload (frame 06/01): eight 16-bit values at offsets 2, 5, 8, ...</summary>
        static byte[] Channels(int rightX, int rightY, int leftY, int leftX, int wheel)
        {
            var p = new byte[25];
            Put(p, 2, rightX);
            Put(p, 5, rightY);
            Put(p, 8, leftY);
            Put(p, 11, leftX);
            Put(p, 14, wheel);
            return p;
        }

        /// <summary>A detection payload (frame 06/27) as recorded from a real RC-N1.</summary>
        static byte[] Detection(byte modeSwitch, byte buttons)
        {
            var p = new byte[45];
            p[17] = modeSwitch;
            p[18] = buttons;
            return p;
        }

        static void Put(byte[] d, int offset, int value)
        {
            d[offset] = (byte)(value & 0xFF);
            d[offset + 1] = (byte)(value >> 8);
        }

        static Dictionary<string, byte[]> Snapshot(byte[] channels, byte[] detection)
        {
            var s = new Dictionary<string, byte[]>();
            s[Frames.Channels] = channels;
            s[Frames.Detection] = detection;
            return s;
        }

        // ---- tests ------------------------------------------------------------------------------

        static void Framing()
        {
            // The "read channel values" request, byte for byte as other tools send it.
            byte[] request = Duml.Build(RcLink.HostId, RcLink.RcId, 0x34EB, RcLink.Request, 0x06, 0x01, null);
            Check(Duml.Hex(request) == "55 0d 04 33 0a 06 eb 34 40 06 01 74 24", "request frame matches reference bytes (" + Duml.Hex(request) + ")");

            byte[] reply = Duml.Build(RcLink.RcId, RcLink.HostId, 0x34EB, 0xC0, 0x06, 0x01, Channels(1684, 1024, 364, 1024, 1684));
            Check(reply.Length == 38, "channel reply is 38 bytes");

            var stream = new List<byte>();
            stream.AddRange(new byte[] { 0x00, 0x55, 0x12, 0x99 });        // garbage containing a fake start byte
            stream.AddRange(reply);
            byte[] corrupted = (byte[])reply.Clone();
            corrupted[20] ^= 0xFF;
            stream.AddRange(corrupted);
            stream.AddRange(reply);

            var parser = new DumlParser();
            var frames = new List<DumlFrame>();
            byte[] all = stream.ToArray();
            for (int i = 0; i < all.Length; i += 7)                        // arrive in small pieces, as on a serial port
            {
                var piece = new byte[Math.Min(7, all.Length - i)];
                Buffer.BlockCopy(all, i, piece, 0, piece.Length);
                parser.Feed(piece, piece.Length, frames);
            }
            Check(frames.Count == 2, "parser recovers 2 good frames from a noisy stream (got " + frames.Count + ")");
            Check(frames.Count > 0 && frames[0].Key == Frames.Channels && frames[0].IsResponse && frames[0].Payload.Length == 25, "frame fields decoded");
        }

        static void ConfigRoundTrip()
        {
            string path = Path.Combine(Path.GetTempPath(), "dji-rc-selftest.ini");
            try
            {
                foreach (Config original in new Config[] { Config.GamepadDefault(), Config.KeyboardDefault() })
                {
                    original.Save(path);
                    Config loaded = Config.Load(path);
                    bool same = loaded.Axes.Count == original.Axes.Count
                        && loaded.Buttons.Count == original.Buttons.Count
                        && Ui.Join(loaded.Poll) == Ui.Join(original.Poll);
                    for (int i = 0; same && i < original.Axes.Count; i++)
                        same = loaded.Axes[i].Target == original.Axes[i].Target && loaded.Axes[i].Offset == original.Axes[i].Offset;
                    for (int i = 0; same && i < original.Buttons.Count; i++)
                    {
                        ButtonBinding a = original.Buttons[i], b = loaded.Buttons[i];
                        same = a.Name == b.Name && a.Target == b.Target && a.Tap == b.Tap
                            && a.Conds[0].Offset == b.Conds[0].Offset && a.Conds[0].Mask == b.Conds[0].Mask && a.Conds[0].Value == b.Conds[0].Value;
                    }
                    Check(same, "config survives save + load (" + (original.UsesPad() ? "gamepad" : "keyboard") + " preset)");
                }
            }
            finally
            {
                File.Delete(path);
            }
        }

        static void GamepadMapping()
        {
            var mapper = new Mapper(Config.GamepadDefault());

            OutputState o = mapper.Compute(Snapshot(Channels(1684, 1024, 364, 1024, 1684), Detection(0x10, 0x00)));
            Check(o.Pad.RX == 32767 && o.Pad.RY == 0, "right stick full right -> RX=32767 (got " + o.Pad.RX + "," + o.Pad.RY + ")");
            Check(o.Pad.LY == -32767 && o.Pad.LX == 0, "left stick full down -> LY=-32767 (got " + o.Pad.LX + "," + o.Pad.LY + ")");
            Check(o.Pad.RT == 255 && o.Pad.LT == 0, "wheel one way -> right trigger only (got LT " + o.Pad.LT + " RT " + o.Pad.RT + ")");
            Check(o.Pad.Buttons == 0, "mode switch in Normal, nothing pressed -> no buttons");

            o = mapper.Compute(Snapshot(Channels(1024, 1024, 1024, 1024, 1024), Detection(0x00, 0x60 | 0x02)));
            Check(o.Pad.Buttons == (0x1000 | 0x2000 | 0x0200), "shutter + Fn + Sport -> A + B + RB (got 0x" + o.Pad.Buttons.ToString("X4") + ")");

            o = mapper.Compute(Snapshot(Channels(1024, 1024, 1024, 1024, 1024), Detection(0x10, 0x01)));
            Check(o.Pad.Buttons == 0, "short-click pulse after a pause tap is not a second press");

            o = mapper.Compute(Snapshot(Channels(1030, 1018, 1024, 1024, 1024), Detection(0x10, 0x00)));
            Check(o.Pad.RX == 0 && o.Pad.RY == 0, "small stick jitter stays inside the dead zone");
        }

        static void KeyboardMapping()
        {
            var mapper = new Mapper(Config.KeyboardDefault());

            OutputState o = mapper.Compute(Snapshot(Channels(1684, 1024, 1684, 364, 1024), Detection(0x10, 0x00)));
            Check(o.Keys.Contains('W') && o.Keys.Contains('A') && o.Keys.Count == 2 && o.MouseDx > 0 && o.MouseDy == 0,
                "left stick up-left -> W + A, right stick right -> mouse right");

            o = mapper.Compute(Snapshot(Channels(1024, 1024, 1024, 1024, 1024), Detection(0x10, 0x40 | 0x04)));
            Check(o.MouseButtons == 1 && o.Keys.Contains(0x20), "shutter -> left mouse button, photo/video -> Space");

            // Mode layers: Cine turns the left stick into number keys, the other modes keep W/A/S/D.
            o = mapper.Compute(Snapshot(Channels(1024, 1024, 1684, 364, 1024), Detection(0x20, 0x00)));
            Check(o.Mode == "cine" && o.Keys.Contains('1') && o.Keys.Contains('3') && o.Keys.Count == 2,
                "Cine layer: left stick up-left -> 1 + 3 instead of W + A (mode " + o.Mode + ")");
            o = mapper.Compute(Snapshot(Channels(1024, 1024, 1684, 1024, 1024), Detection(0x00, 0x00)));
            Check(o.Mode == "sport" && o.Keys.Contains('W') && o.Keys.Count == 1, "Sport has no layer of its own -> base mapping (W)");
            o = mapper.Compute(Snapshot(Channels(1024, 1024, 1024, 1024, 1024), Detection(0x20, 0x40)));
            Check(o.MouseButtons == 1, "a control without an override keeps its base target in Cine");
        }

        static void TapTargets()
        {
            Config cfg = Config.KeyboardDefault();
            cfg.SetBaseTarget("mode_sport", "tap:key.3");
            cfg.SetOverride("cine", "fn", "tap:key.F5");

            var mapper = new Mapper(cfg);
            mapper.Compute(Snapshot(Channels(1024, 1024, 1024, 1024, 1024), Detection(0x10, 0x00)));
            OutputState o = mapper.Compute(Snapshot(Channels(1024, 1024, 1024, 1024, 1024), Detection(0x00, 0x00)));
            bool tapped = o.Keys.Contains('3');
            Thread.Sleep(150);
            o = mapper.Compute(Snapshot(Channels(1024, 1024, 1024, 1024, 1024), Detection(0x00, 0x00)));
            Check(tapped && !o.Keys.Contains('3'), "tap target: switching to Sport taps 3 once, then lets go");

            var fresh = new Mapper(cfg);
            o = fresh.Compute(Snapshot(Channels(1024, 1024, 1024, 1024, 1024), Detection(0x00, 0x00)));
            Check(o.Keys.Count == 0, "tap target: the switch position at start-up taps nothing");

            fresh.Compute(Snapshot(Channels(1024, 1024, 1024, 1024, 1024), Detection(0x20, 0x00)));
            o = fresh.Compute(Snapshot(Channels(1024, 1024, 1024, 1024, 1024), Detection(0x20, 0x02)));
            Check(o.Keys.Contains(0x74) && o.MouseButtons == 0, "a layer can turn a held button into a tap (Fn -> F5 in Cine)");

            string path = Path.Combine(Path.GetTempPath(), "dji-rc-selftest.ini");
            try
            {
                cfg.Save(path);
                Config loaded = Config.Load(path);
                Check(loaded.Override("cine", "fn") == "tap:key.F5" && loaded.Override("cine", "left_y") == "key.2|key.1"
                    && loaded.BaseTarget("mode_sport") == "tap:key.3" && loaded.Modes.Count == 3, "mode layers survive save + load");
            }
            finally
            {
                File.Delete(path);
            }

            bool rejected = false;
            try { cfg.SetOverride("cine", "left_x", "key.NOPE|key.D"); } catch (FormatException) { rejected = true; }
            Check(rejected, "an unknown target is rejected");
        }

        /// <summary>Real output to Windows: one press of F13 and a 3-pixel pointer nudge that is undone.</summary>
        static void WindowsOutput()
        {
            const string Locked = "  skip  key and mouse output: the desktop is locked or not interactive";

            // Build servers set CI. They have no real desktop, and typing into one would prove nothing.
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI")))
            {
                Console.WriteLine("  skip  key and mouse output: running on a build server");
                return;
            }

            // With the screen locked Windows accepts no input and refuses to say where the pointer is.
            IntPtr desktop = OpenInputDesktop(0, false, DesktopSwitchDesktop);
            Point before;
            if (desktop == IntPtr.Zero || !GetCursorPos(out before))
            {
                Console.WriteLine(Locked);
                return;
            }
            CloseDesktop(desktop);

            var sender = new InputSender();
            var press = new OutputState();
            press.Keys.Add(VkF13);
            sender.Update(press);
            Thread.Sleep(30);
            bool down = (GetAsyncKeyState(VkF13) & 0x8000) != 0;
            sender.ReleaseAll();
            Thread.Sleep(30);
            bool released = (GetAsyncKeyState(VkF13) & 0x8000) == 0;

            var nudge = new OutputState();
            nudge.MouseDx = 3;
            nudge.MouseDy = 3;
            sender.Update(nudge);
            Thread.Sleep(30);
            Point moved;
            if (!GetCursorPos(out moved))
            {
                Console.WriteLine(Locked);      // locked while the test was running
                return;
            }
            var back = new OutputState();
            back.MouseDx = before.X - moved.X;
            back.MouseDy = before.Y - moved.Y;
            sender.Update(back);

            Check(down && released, "key output reaches Windows and is released (down " + down + ", released " + released + ")");
            Check(moved.X != before.X || moved.Y != before.Y, "mouse output moves the pointer (" + before.X + "," + before.Y + " -> " + moved.X + "," + moved.Y + ")");
        }
    }
}
