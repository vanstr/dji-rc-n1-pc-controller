using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace DjiRc
{
    /// <summary>Interactive wizard: press a control, say what it should do, repeat. Writes the mapping file.</summary>
    sealed class LearnCommand
    {
        const int RestingMs = 3000;
        const int SteadySamples = 12;           // a change must hold this many 15 ms samples (~180 ms)
        const int MaxBytesPerControl = 4;       // more than this changing at once is noise, not a button
        const int ReleaseTimeoutMs = 3000;

        const string Skip = "skip";
        const string Ignore = "ignore";

        readonly Config cfg;
        readonly Options opt;

        // Bits moved by each switch, per "frame@offset": every position of a switch must test all of them.
        readonly Dictionary<string, byte> switchBits = new Dictionary<string, byte>();

        public LearnCommand(Config cfg, Options opt)
        {
            this.cfg = cfg;
            this.opt = opt;
        }

        public int Execute()
        {
            if (Console.IsInputRedirected) throw new InvalidOperationException("learn needs an interactive terminal");

            using (RcLink link = Controller.Connect(cfg, opt.Port))
            {
                Console.WriteLine("Controller on " + link.PortName + ".");
                List<string> pushed;
                List<string> poll = Controller.Discover(link, cfg, opt.Probe, out pushed);
                Console.WriteLine("Reading frames: " + Ui.Join(poll, ", ")
                    + (pushed.Count > 0 ? "   (sent by the controller on its own: " + Ui.Join(pushed, ", ") + ")" : ""));

                using (new Poller(link, poll, Controller.PollPeriodMs(cfg)))
                {
                    Console.WriteLine();
                    Console.WriteLine("Take your hands OFF the controller for 3 seconds...");
                    Capture capture = Capture.Record(link, RestingMs);
                    capture.IgnoreAxes(cfg);

                    int added = 0;
                    while (!Shutdown.Requested && !link.Lost)
                    {
                        Console.WriteLine();
                        Console.WriteLine("Press and HOLD one button on the controller (or move the mode switch). Esc on the keyboard = finish.");
                        List<Diff> diffs = WaitForSteadyChange(link, capture);
                        if (diffs == null) break;
                        if (LearnOne(link, capture, diffs)) added++;
                    }

                    ApplySwitchMasks();
                    SavePollList(pushed);
                    cfg.Save(opt.ConfigPath);
                    Console.WriteLine();
                    Console.WriteLine(added + " control(s) added. Saved " + opt.ConfigPath);
                }
            }
            return ExitCode.Ok;
        }

        /// <summary>Handles one detected control. Returns true when a binding was added.</summary>
        bool LearnOne(RcLink link, Capture capture, List<Diff> diffs)
        {
            if (diffs.Count > MaxBytesPerControl)
            {
                Console.WriteLine("  " + diffs.Count + " bytes changed at once - that looks like noise, ignoring them from now on.");
                capture.Ignore(diffs);
                return false;
            }
            foreach (Diff d in diffs)
                Console.WriteLine("  detected: frame " + d.Frame + " byte " + d.Offset + "  0x" + d.Resting.ToString("X2")
                    + " -> 0x" + d.Current.ToString("X2") + "  (bits 0x" + d.Bits.ToString("X2") + ")");

            // The same control can show up in several frame types; the first one is enough.
            string frame = diffs[0].Frame;
            diffs.RemoveAll(delegate(Diff d) { return d.Frame != frame; });

            string target = AskTarget();
            if (target == Ignore)
            {
                capture.Ignore(diffs);
                Console.WriteLine("  ok, those bits are ignored from now on.");
                return false;
            }

            ButtonBinding binding = null;
            if (target != Skip)
            {
                binding = new ButtonBinding();
                binding.Frame = frame;
                binding.Target = target;
                foreach (Diff d in diffs)
                {
                    var cond = new Cond();
                    cond.Offset = d.Offset;
                    cond.Mask = d.Bits;
                    cond.Value = (byte)(d.Current & d.Bits);
                    cond.Full = d.Current;
                    binding.Conds.Add(cond);
                }
                string suggested = FreeName(target);
                Console.Write("  Name for it [" + suggested + "]: ");
                string name = (Console.ReadLine() ?? "").Trim().Replace(' ', '_').Replace('=', '_');
                binding.Name = name.Length > 0 ? name : suggested;
                cfg.Buttons.RemoveAll(delegate(ButtonBinding other) { return other.Name == binding.Name; });
                cfg.Buttons.Add(binding);
            }

            Console.WriteLine("  Release it now...");
            if (!WaitForRelease(link, capture))
            {
                Console.WriteLine("  It stayed where it is, so I treat it as a switch position.");
                foreach (Diff d in diffs)
                {
                    string id = d.Frame + "@" + d.Offset;
                    byte bits;
                    switchBits.TryGetValue(id, out bits);
                    switchBits[id] = (byte)(bits | d.Bits);
                }
                if (binding != null) binding.IsSwitch = true;
                capture.Rebase(link.Snapshot());
            }
            return binding != null;
        }

        /// <summary>Asks what the control should do. Returns a canonical target, <see cref="Skip"/> or <see cref="Ignore"/>.</summary>
        static string AskTarget()
        {
            while (true)
            {
                Console.Write("  What should it do? (A B X Y LB RB LT RT BACK START LS RS UP DOWN LEFT RIGHT, key.SPACE, mouse.left, skip, ignore): ");
                string answer = (Console.ReadLine() ?? Skip).Trim();
                if (answer.Length == 0 || answer.Equals(Skip, StringComparison.OrdinalIgnoreCase)) return Skip;
                if (answer.Equals(Ignore, StringComparison.OrdinalIgnoreCase)) return Ignore;
                try
                {
                    return Targets.NormalizeDigital(answer);
                }
                catch (FormatException e)
                {
                    Console.WriteLine("  " + e.Message);
                }
            }
        }

        /// <summary>Waits until some bytes differ from the resting state in a steady way. Null when Esc was pressed.</summary>
        static List<Diff> WaitForSteadyChange(RcLink link, Capture capture)
        {
            string lastSignature = "";
            int steady = 0;
            while (!Shutdown.Requested && !link.Lost)
            {
                if (Console.KeyAvailable && Console.ReadKey(true).Key == ConsoleKey.Escape) return null;
                List<Diff> diffs = capture.Compare(link.Snapshot());
                string signature = Signature(diffs);
                steady = signature.Length > 0 && signature == lastSignature ? steady + 1 : 0;
                lastSignature = signature;
                if (steady >= SteadySamples) return diffs;
                Thread.Sleep(15);
            }
            return null;
        }

        static string Signature(List<Diff> diffs)
        {
            var sb = new StringBuilder();
            foreach (Diff d in diffs)
                sb.Append(d.Frame).Append('@').Append(d.Offset).Append('=').Append(d.Current.ToString("x2")).Append(';');
            return sb.ToString();
        }

        static bool WaitForRelease(RcLink link, Capture capture)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ReleaseTimeoutMs)
            {
                Thread.Sleep(30);
                if (capture.Compare(link.Snapshot()).Count == 0) return true;
            }
            return false;
        }

        void ApplySwitchMasks()
        {
            foreach (ButtonBinding binding in cfg.Buttons)
            {
                if (!binding.IsSwitch) continue;
                foreach (Cond cond in binding.Conds)
                {
                    byte bits;
                    if (!switchBits.TryGetValue(binding.Frame + "@" + cond.Offset, out bits)) continue;
                    cond.Mask = bits;
                    cond.Value = (byte)(cond.Full & bits);
                }
            }
        }

        /// <summary>Polls every frame a binding reads, except those the controller sends unasked.</summary>
        void SavePollList(List<string> pushed)
        {
            cfg.Poll.Clear();
            var frames = new List<string>();
            foreach (AxisBinding axis in cfg.Axes) frames.Add(axis.Frame);
            foreach (ButtonBinding button in cfg.Buttons) frames.Add(button.Frame);
            foreach (string frame in frames)
                if (!cfg.Poll.Contains(frame) && !pushed.Contains(frame)) cfg.Poll.Add(frame);
        }

        string FreeName(string target)
        {
            string stem = target.Replace('.', '_').ToLowerInvariant();
            string name = stem;
            for (int n = 2; cfg.Buttons.Exists(delegate(ButtonBinding other) { return other.Name == name; }); n++)
                name = stem + "_" + n;
            return name;
        }
    }
}
