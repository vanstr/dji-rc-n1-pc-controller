using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace DjiRc
{
    /// <summary>Shows what the controller sends: a live screen, or a change log when timed or redirected.</summary>
    sealed class MonitorCommand
    {
        const int RestingMs = 1500;

        readonly Config cfg;
        readonly Options opt;
        StreamWriter log;

        public MonitorCommand(Config cfg, Options opt)
        {
            this.cfg = cfg;
            this.opt = opt;
        }

        public int Execute()
        {
            using (RcLink link = Controller.Connect(cfg, opt.Port))
            {
                List<string> pushed;
                List<string> poll = Controller.Discover(link, cfg, opt.Probe, out pushed);
                bool asLines = Console.IsOutputRedirected || opt.Seconds > 0 || opt.LogPath != null;
                if (opt.LogPath != null) log = new StreamWriter(opt.LogPath, false);
                try
                {
                    using (new Poller(link, poll, Controller.PollPeriodMs(cfg)))
                    {
                        if (asLines) ChangeLog(link, poll, pushed);
                        else LiveScreen(link);
                    }
                }
                finally
                {
                    if (log != null) log.Dispose();
                }
            }
            return ExitCode.Ok;
        }

        void Emit(string line)
        {
            Console.WriteLine(line);
            if (log == null) return;
            log.WriteLine(line);
            log.Flush();
        }

        void ChangeLog(RcLink link, List<string> poll, List<string> pushed)
        {
            Emit("port " + link.PortName + "  polling " + Ui.Join(poll, ",") + "  pushed " + Ui.Join(pushed, ","));
            Capture capture = Capture.Record(link, RestingMs);
            if (!opt.AllBytes) capture.IgnoreAxes(cfg);
            foreach (KeyValuePair<string, byte[]> kv in capture.Resting)
                Emit("baseline " + kv.Key + " [" + kv.Value.Length + "] " + Duml.Hex(kv.Value));
            Emit("--- watching for changes" + (opt.Seconds > 0 ? " for " + opt.Seconds + " s" : "") + " ---");

            var previous = new Dictionary<string, byte[]>(capture.Resting);
            var sw = Stopwatch.StartNew();
            while (!Shutdown.Requested && !link.Lost && (opt.Seconds <= 0 || sw.ElapsedMilliseconds < opt.Seconds * 1000L))
            {
                Thread.Sleep(5);
                foreach (KeyValuePair<string, byte[]> kv in link.Snapshot())
                {
                    byte[] old;
                    if (!previous.TryGetValue(kv.Key, out old))
                    {
                        Emit(Ui.Stamp(sw) + " NEW " + kv.Key + " [" + kv.Value.Length + "] " + Duml.Hex(kv.Value));
                        previous[kv.Key] = kv.Value;
                        capture.Noise[kv.Key] = new byte[kv.Value.Length];
                        continue;
                    }
                    if (ReferenceEquals(old, kv.Value)) continue;
                    string changes = DescribeChanges(old, kv.Value, capture.Noise[kv.Key]);
                    if (changes.Length > 0) Emit(Ui.Stamp(sw) + " " + kv.Key + changes);
                    previous[kv.Key] = kv.Value;
                }
            }

            Emit("--- done ---");
            foreach (KeyValuePair<string, long> kv in link.Counts()) Emit("frames " + kv.Key + ": " + kv.Value);
            Emit("bad bytes " + link.BadBytes + ", crc16 failures " + link.Crc16Failures + ", strict crc " + link.StrictCrc);
        }

        static string DescribeChanges(byte[] old, byte[] current, byte[] noise)
        {
            if (old.Length != current.Length)
                return " length " + old.Length + "->" + current.Length + " " + Duml.Hex(current);
            var sb = new StringBuilder();
            for (int i = 0; i < old.Length; i++)
            {
                int mask = i < noise.Length ? ~noise[i] & 0xFF : 0xFF;
                if (((old[i] ^ current[i]) & mask) != 0)
                    sb.Append(" @" + i + ":" + old[i].ToString("x2") + "->" + current[i].ToString("x2"));
            }
            return sb.ToString();
        }

        void LiveScreen(RcLink link)
        {
            var mapper = new Mapper(cfg);
            var first = new Dictionary<string, byte[]>();
            Console.Clear();
            Console.CursorVisible = false;
            try
            {
                while (!Shutdown.Requested && !link.Lost)
                {
                    if (!Console.IsInputRedirected && Console.KeyAvailable)
                    {
                        ConsoleKey key = Console.ReadKey(true).Key;
                        if (key == ConsoleKey.Escape || key == ConsoleKey.Q) break;
                        if (key == ConsoleKey.R) first.Clear();
                    }
                    Draw(link, mapper, first);
                    Thread.Sleep(100);
                }
            }
            finally
            {
                Console.CursorVisible = true;
                Console.WriteLine();
            }
        }

        void Draw(RcLink link, Mapper mapper, Dictionary<string, byte[]> first)
        {
            Dictionary<string, byte[]> snapshot = link.Snapshot();
            Dictionary<string, long> counts = link.Counts();
            int width = Math.Max(40, Console.WindowWidth - 1);
            Console.SetCursorPosition(0, 0);
            Ui.WriteRow("DJI RC on " + link.PortName + "   Esc = quit, R = reset highlight   bad bytes " + link.BadBytes, width);

            var axes = new StringBuilder();
            foreach (AxisBinding axis in cfg.Axes)
                axes.AppendFormat("{0} {1,6:+0.00;-0.00}   ", axis.Name, mapper.AxisValue(snapshot, axis));
            Ui.WriteRow(axes.ToString(), width);
            Ui.WriteRow("", width);

            var frames = new List<string>(snapshot.Keys);
            frames.Sort();
            foreach (string frame in frames)
            {
                byte[] payload = snapshot[frame];
                byte[] reference;
                if (!first.TryGetValue(frame, out reference) || reference.Length != payload.Length)
                {
                    reference = payload;
                    first[frame] = payload;
                }
                long count;
                counts.TryGetValue(frame, out count);
                string head = frame + " [" + payload.Length.ToString().PadLeft(2) + "] " + count.ToString().PadLeft(7) + "  ";
                Console.Write(head);
                int column = head.Length;
                for (int i = 0; i < payload.Length; i++)
                {
                    if (column + 3 > width)
                    {
                        Console.WriteLine();
                        Console.Write(new string(' ', head.Length));
                        column = head.Length;
                    }
                    if (payload[i] != reference[i]) Console.ForegroundColor = ConsoleColor.Yellow;
                    Console.Write(payload[i].ToString("x2"));
                    Console.ResetColor();
                    Console.Write(' ');
                    column += 3;
                }
                Console.WriteLine(new string(' ', Math.Max(0, width - column)));
            }
            Ui.WriteRow("", width);
            Ui.WriteRow("Bytes shown in yellow differ from the first sample: hold a button to see which byte it moves.", width);
        }
    }
}
