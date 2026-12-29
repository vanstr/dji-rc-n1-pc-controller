using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace DjiRc
{
    /// <summary>The driver on the command line: runs a <see cref="DriverSession"/> and shows a status line.</summary>
    sealed class RunCommand
    {
        readonly Config cfg;
        readonly Options opt;
        readonly Mapper display;                            // only for showing axis values
        readonly bool trace = Console.IsOutputRedirected;   // output goes to a file: log every change in what is sent
        readonly Stopwatch clock = Stopwatch.StartNew();
        bool timerStarted;
        double sentMousePx;
        string lastSent = "";

        public RunCommand(Config cfg, Options opt)
        {
            this.cfg = cfg;
            this.opt = opt;
            display = new Mapper(cfg);
        }

        public int Execute()
        {
            using (var session = new DriverSession(cfg, opt.Port))
            {
                if (cfg.UsesPad() && !opt.NoPad)
                {
                    string problem = session.EnsurePad();
                    if (problem != null)
                    {
                        Console.Error.WriteLine("Cannot create the virtual Xbox 360 pad: " + problem);
                        Console.Error.WriteLine("Install the ViGEmBus driver (github.com/nefarius/ViGEmBus/releases) and run again,");
                        Console.Error.WriteLine("or switch to keys and mouse with 'dji-rc preset keyboard'.");
                        return ExitCode.NoGamepadDriver;
                    }
                    Console.WriteLine("Virtual Xbox 360 controller plugged in.");
                }

                session.StateChanged += OnStateChanged;
                if (trace) session.Ticked += Trace;
                session.Enabled = true;
                session.Start();

                while (!Shutdown.Requested)
                {
                    Thread.Sleep(trace ? 1000 : 100);
                    if (!session.Connected) continue;
                    Ui.StatusLine(session.Stale ? "no data from the controller..." : Describe(session.Snapshot, session.Output, session.Hz));
                }
            }

            Console.WriteLine();
            if (opt.Seconds > 0) { Ui.Beep(600, 200); Ui.Beep(600, 200); }
            if (trace) Console.WriteLine("mouse movement sent: " + Math.Round(sentMousePx) + " px; stopped: " + Shutdown.Reason);
            return ExitCode.Ok;
        }

        void OnStateChanged(SessionEvent what, string text)
        {
            switch (what)
            {
                case SessionEvent.Waiting:
                    Console.WriteLine("Waiting for the controller: " + text);
                    break;
                case SessionEvent.Connected:
                    Console.WriteLine("Controller on " + text + ". Ctrl+C to stop.");
                    if (opt.Seconds > 0)
                    {
                        // A timed run counts from the moment the controller answers, and says so with a beep.
                        Ui.Beep(1200, 250);
                        if (!timerStarted) Shutdown.After(opt.Seconds, "time is up");
                        timerStarted = true;
                    }
                    break;
                case SessionEvent.Disconnected:
                    Console.WriteLine("\nController disconnected.");
                    break;
            }
        }

        void Trace(OutputState output)
        {
            sentMousePx += Math.Abs(output.MouseDx) + Math.Abs(output.MouseDy);
            string sending = Sending(output);
            if (sending == lastSent) return;
            Console.WriteLine(Ui.Stamp(clock) + " sending:" + (sending.Length > 0 ? sending : " nothing"));
            lastSent = sending;
        }

        string Describe(Dictionary<string, byte[]> snapshot, OutputState output, double hz)
        {
            var sb = new StringBuilder();
            foreach (AxisBinding axis in cfg.Axes)
                sb.AppendFormat("{0} {1,5:+0.00;-0.00}  ", axis.Name, display.AxisValue(snapshot, axis));
            sb.Append("[" + Ui.Join(output.Active) + "]");
            string sending = Sending(output);
            if (sending.Length > 0) sb.Append("  sending:" + sending);
            sb.AppendFormat("  {0:0} Hz", hz);
            return sb.ToString();
        }

        /// <summary>Keys and mouse buttons held right now, as " W D mouse.left".</summary>
        static string Sending(OutputState output)
        {
            var sb = new StringBuilder();
            foreach (int vk in output.Keys) sb.Append(" " + Targets.KeyName(vk));
            if ((output.MouseButtons & 1) != 0) sb.Append(" mouse.left");
            if ((output.MouseButtons & 2) != 0) sb.Append(" mouse.right");
            if ((output.MouseButtons & 4) != 0) sb.Append(" mouse.middle");
            return sb.ToString();
        }
    }
}
