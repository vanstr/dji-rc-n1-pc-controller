using System;
using System.Collections.Generic;
using System.Threading;

namespace DjiRc
{
    /// <summary>Finds the controller and works out which frame types it will send.</summary>
    static class Controller
    {
        // Read-only "get" requests worth trying when looking for input state.
        // Requests that set, calibrate or pair something are deliberately left out.
        static readonly string[] ProbeCandidates = { "06/01", "06/04", "06/05", "06/25", "06/26", "06/27", "06/2E", "06/4C", "06/51" };

        const int AnswerTimeoutMs = 250;
        const int AnswerAttempts = 3;

        /// <summary>
        /// Opens the controller. With no fixed port every DJI serial port is tried and the first one that
        /// answers a channel request wins (the controller exposes two ports; only one speaks DUML).
        /// </summary>
        public static RcLink Connect(Config cfg, string portOverride)
        {
            string fixedPort = portOverride ?? (cfg.Port.Equals("auto", StringComparison.OrdinalIgnoreCase) ? null : cfg.Port);
            if (fixedPort != null) return OpenFixed(fixedPort);

            List<PortInfo> devices = RcLink.FindPorts();
            if (devices.Count == 0)
                throw new InvalidOperationException("no DJI controller found. Plug a data cable into the USB-C port on the BOTTOM of the controller and switch it on.");

            var tried = new List<string>();
            foreach (PortInfo device in devices)
            {
                if (device.Com == null) continue;
                var link = new RcLink();
                try
                {
                    link.Open(device.Com);
                    link.EnableSimulatorMode();
                    if (Answers(link)) return link;
                    tried.Add(device.Com + " (silent)");
                }
                catch (Exception e)
                {
                    tried.Add(device.Com + " (" + e.Message + ")");
                }
                link.Dispose();
            }
            if (tried.Count == 0)
                throw new InvalidOperationException("the controller is connected but Windows gave it no serial port (see 'dji-rc ports').");
            throw new InvalidOperationException("controller did not answer on " + Ui.Join(tried, ", ") + ". Close DJI Assistant if it is running.");
        }

        static RcLink OpenFixed(string port)
        {
            var link = new RcLink();
            try
            {
                link.Open(port);
            }
            catch (Exception e)
            {
                link.Dispose();
                throw new InvalidOperationException("cannot open " + port + ": " + e.Message);
            }
            link.EnableSimulatorMode();
            return link;
        }

        static bool Answers(RcLink link)
        {
            for (int attempt = 0; attempt < AnswerAttempts; attempt++)
            {
                long before = link.Count(Frames.Channels);
                link.RequestFrame(Frames.Channels);
                if (link.WaitForNew(Frames.Channels, before, AnswerTimeoutMs)) return true;
            }
            return false;
        }

        /// <summary>
        /// Returns the frame types worth polling: those in the config plus, when probing, every candidate the
        /// controller answers. <paramref name="pushed"/> receives the types it sends without being asked.
        /// </summary>
        public static List<string> Discover(RcLink link, Config cfg, bool probe, out List<string> pushed)
        {
            var poll = new List<string>(cfg.Poll);
            pushed = new List<string>();
            Thread.Sleep(400);
            foreach (string key in link.Snapshot().Keys)
                if (!poll.Contains(key) && key != Frames.SimulatorModeAck) pushed.Add(key);
            if (!probe) return poll;

            foreach (string candidate in ProbeCandidates)
            {
                if (poll.Contains(candidate) || pushed.Contains(candidate)) continue;
                long before = link.Count(candidate);
                link.RequestFrame(candidate);
                if (link.WaitForNew(candidate, before, 200)) poll.Add(candidate);
            }
            return poll;
        }

        /// <summary>Milliseconds between polls for a rate in Hz.</summary>
        public static int PollPeriodMs(Config cfg)
        {
            return Math.Max(2, 1000 / cfg.Rate);
        }
    }
}
