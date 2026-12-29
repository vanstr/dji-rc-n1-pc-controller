using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace DjiRc
{
    /// <summary>Waits for the first movement, reports each control by name, and stops after a quiet spell.</summary>
    sealed class CheckCommand
    {
        const double EnterThreshold = 0.6;      // an axis counts as pushed beyond this...
        const double LeaveThreshold = 0.2;      // ...and as centred again below this
        const int MinRawTravel = 40;            // ignore axes that only jittered
        const int MaxEventWindowMs = 30000;
        const int SettleMs = 700;

        /// <summary>A payload byte that some button reads; watched so that unmapped bits show up too.</summary>
        sealed class WatchedByte
        {
            public string Frame;
            public int Offset;
            public int Last;
        }

        readonly Config cfg;
        readonly Options opt;
        readonly Mapper mapper;

        public CheckCommand(Config cfg, Options opt)
        {
            this.cfg = cfg;
            this.opt = opt;
            mapper = new Mapper(cfg);
        }

        public int Execute()
        {
            using (RcLink link = Controller.Connect(cfg, opt.Port))
            using (new Poller(link, cfg.Poll, Controller.PollPeriodMs(cfg)))
            {
                Thread.Sleep(SettleMs);
                Dictionary<string, byte[]> snapshot = link.Snapshot();

                int axisCount = cfg.Axes.Count;
                var side = new int[axisCount];          // -1, 0, +1
                var rawMin = new int[axisCount];
                var rawMax = new int[axisCount];
                var rawRest = new int[axisCount];
                for (int i = 0; i < axisCount; i++)
                    rawRest[i] = rawMin[i] = rawMax[i] = Mapper.RawAxis(snapshot, cfg.Axes[i]);

                var down = new HashSet<string>();
                var seen = new List<string>();
                foreach (ButtonBinding button in cfg.Buttons)
                    if (Mapper.IsPressed(snapshot, button)) down.Add(button.Name);
                List<WatchedByte> watched = WatchedBytes(snapshot);

                Console.WriteLine("ready on " + link.PortName + "; active at start: [" + Ui.Join(down) + "]");
                var sw = Stopwatch.StartNew();
                long firstEvent = -1, lastEvent = -1;
                while (!Shutdown.Requested && !link.Lost)
                {
                    long now = sw.ElapsedMilliseconds;
                    if (firstEvent < 0 && now > opt.WaitSeconds * 1000L)
                    {
                        Console.WriteLine("nothing moved in " + opt.WaitSeconds + " s");
                        break;
                    }
                    if (firstEvent >= 0 && (now - lastEvent > opt.QuietSeconds * 1000 || now - firstEvent > MaxEventWindowMs)) break;

                    snapshot = link.Snapshot();
                    bool any = ReportAxes(sw, snapshot, side, rawMin, rawMax);
                    any |= ReportRawBytes(sw, snapshot, watched);
                    any |= ReportButtons(sw, snapshot, down, seen);
                    if (any)
                    {
                        lastEvent = sw.ElapsedMilliseconds;
                        if (firstEvent < 0) firstEvent = lastEvent;
                    }
                    Thread.Sleep(5);
                }

                Console.WriteLine("--- summary ---");
                for (int i = 0; i < axisCount; i++)
                    if (rawMax[i] - rawMin[i] > MinRawTravel)
                        Console.WriteLine("axis " + cfg.Axes[i].Name + ": raw " + rawMin[i] + " .. " + rawMax[i] + " (rest " + rawRest[i] + ") -> " + cfg.Axes[i].Target);
                Console.WriteLine("buttons seen: [" + Ui.Join(seen) + "]");
            }
            return ExitCode.Ok;
        }

        List<WatchedByte> WatchedBytes(Dictionary<string, byte[]> snapshot)
        {
            var list = new List<WatchedByte>();
            foreach (ButtonBinding button in cfg.Buttons)
                foreach (Cond cond in button.Conds)
                {
                    if (list.Exists(delegate(WatchedByte w) { return w.Frame == button.Frame && w.Offset == cond.Offset; })) continue;
                    var watch = new WatchedByte();
                    watch.Frame = button.Frame;
                    watch.Offset = cond.Offset;
                    watch.Last = RawByte(snapshot, watch.Frame, watch.Offset);
                    list.Add(watch);
                }
            return list;
        }

        bool ReportAxes(Stopwatch sw, Dictionary<string, byte[]> snapshot, int[] side, int[] rawMin, int[] rawMax)
        {
            bool any = false;
            for (int i = 0; i < cfg.Axes.Count; i++)
            {
                AxisBinding axis = cfg.Axes[i];
                int raw = Mapper.RawAxis(snapshot, axis);
                if (raw < 0) continue;
                if (raw < rawMin[i]) rawMin[i] = raw;
                if (raw > rawMax[i]) rawMax[i] = raw;

                double value = mapper.AxisValue(snapshot, axis);
                int now = side[i];
                if (Math.Abs(value) > EnterThreshold) now = Math.Sign(value);
                else if (Math.Abs(value) < LeaveThreshold) now = 0;
                if (now == side[i]) continue;

                side[i] = now;
                any = true;
                Console.WriteLine(Ui.Stamp(sw) + " axis " + axis.Name + (now > 0 ? " HIGH (+)" : now < 0 ? " LOW (-)" : " centre"));
            }
            return any;
        }

        static bool ReportRawBytes(Stopwatch sw, Dictionary<string, byte[]> snapshot, List<WatchedByte> watched)
        {
            bool any = false;
            foreach (WatchedByte watch in watched)
            {
                int current = RawByte(snapshot, watch.Frame, watch.Offset);
                if (current == watch.Last) continue;
                Console.WriteLine(Ui.Stamp(sw) + " raw " + watch.Frame + " @" + watch.Offset + ": " + watch.Last.ToString("x2") + " -> " + current.ToString("x2"));
                watch.Last = current;
                any = true;
            }
            return any;
        }

        bool ReportButtons(Stopwatch sw, Dictionary<string, byte[]> snapshot, HashSet<string> down, List<string> seen)
        {
            bool any = false;
            foreach (ButtonBinding button in cfg.Buttons)
            {
                bool pressed = Mapper.IsPressed(snapshot, button);
                if (pressed == down.Contains(button.Name)) continue;
                if (pressed)
                {
                    down.Add(button.Name);
                    if (!seen.Contains(button.Name)) seen.Add(button.Name);
                }
                else down.Remove(button.Name);
                Console.WriteLine(Ui.Stamp(sw) + " button " + button.Name + (pressed ? " DOWN  -> " + (button.Tap ? "tap:" : "") + button.Target : " up"));
                any = true;
            }
            return any;
        }

        static int RawByte(Dictionary<string, byte[]> snapshot, string frame, int offset)
        {
            byte[] payload;
            if (!snapshot.TryGetValue(frame, out payload) || offset >= payload.Length) return -1;
            return payload[offset];
        }
    }
}
