using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace DjiRc
{
    public enum SessionEvent { Waiting, Connected, Disconnected }

    /// <summary>
    /// The driver loop on its own thread: finds the controller, polls it, maps the result and, while
    /// <see cref="Enabled"/>, feeds the virtual pad, keyboard and mouse. Reconnects when the controller
    /// goes away. Used by both the command line and the remap window.
    /// </summary>
    public sealed class DriverSession : IDisposable
    {
        const int StaleAfterMs = 500;         // no frame for this long: let go of everything
        const int ResponseTimeoutMs = 50;
        const int NudgeEveryMs = 2000;        // re-send "simulator mode" while the controller is silent
        const int ReconnectPauseMs = 1000;

        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

        readonly string portOverride;
        readonly InputSender input = new InputSender();
        readonly object gate = new object();
        Config cfg;
        Mapper mapper;
        ViGEmPad pad;
        Thread worker;
        volatile bool stop;
        volatile bool enabled;
        volatile bool connected;
        volatile bool stale;
        volatile string portName;
        Dictionary<string, byte[]> snapshot = new Dictionary<string, byte[]>();
        OutputState output = new OutputState();
        double hz;

        /// <summary>Raised on the worker thread when the connection state changes; the text is for display.</summary>
        public event Action<SessionEvent, string> StateChanged;

        /// <summary>Raised on the worker thread every poll with what was computed (and sent, when enabled).</summary>
        public event Action<OutputState> Ticked;

        public DriverSession(Config cfg, string portOverride)
        {
            this.portOverride = portOverride;
            Apply(cfg);
            // Keys must never stay down, also when the window is closed instead of a clean stop.
            AppDomain.CurrentDomain.ProcessExit += delegate { input.ReleaseAll(); };
        }

        /// <summary>When false the session only observes: nothing is sent to Windows.</summary>
        public bool Enabled
        {
            get { return enabled; }
            set { enabled = value; }
        }

        public bool Connected { get { return connected; } }
        public bool Stale { get { return stale; } }
        public string PortName { get { return portName; } }

        public double Hz { get { lock (gate) return hz; } }

        /// <summary>Latest payload of every frame type; empty while disconnected.</summary>
        public Dictionary<string, byte[]> Snapshot { get { lock (gate) return snapshot; } }

        /// <summary>Latest mapping result.</summary>
        public OutputState Output { get { lock (gate) return output; } }

        /// <summary>Switches to a new mapping without reconnecting.</summary>
        public void Apply(Config newConfig)
        {
            var newMapper = new Mapper(newConfig);
            lock (gate)
            {
                cfg = newConfig;
                mapper = newMapper;
            }
        }

        /// <summary>Plugs in the virtual Xbox 360 pad. Returns null on success, otherwise why it failed.</summary>
        public string EnsurePad()
        {
            if (pad != null) return null;
            try
            {
                pad = new ViGEmPad();
                return null;
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }

        public void Start()
        {
            if (worker != null) return;
            worker = new Thread(Work);
            worker.IsBackground = true;
            worker.Name = "driver";
            worker.Start();
        }

        public void Dispose()
        {
            stop = true;
            if (worker != null) worker.Join(2000);
            input.ReleaseAll();
            if (pad != null) pad.Dispose();
            pad = null;
        }

        void Raise(SessionEvent what, string text)
        {
            Action<SessionEvent, string> handler = StateChanged;
            if (handler != null) handler(what, text);
        }

        void Work()
        {
            timeBeginPeriod(1);     // without this Thread.Sleep rounds up to ~15 ms
            try
            {
                bool announcedWaiting = false;
                while (!stop)
                {
                    Config current;
                    lock (gate) current = cfg;
                    RcLink link;
                    try
                    {
                        link = Controller.Connect(current, portOverride);
                    }
                    catch (Exception e)
                    {
                        if (!announcedWaiting) Raise(SessionEvent.Waiting, e.Message);
                        announcedWaiting = true;
                        for (int waited = 0; waited < ReconnectPauseMs && !stop; waited += 100) Thread.Sleep(100);
                        continue;
                    }
                    announcedWaiting = false;

                    portName = link.PortName;
                    connected = true;
                    Raise(SessionEvent.Connected, link.PortName);
                    using (link) Pump(link);
                    connected = false;
                    lock (gate)
                    {
                        snapshot = new Dictionary<string, byte[]>();
                        output = new OutputState();
                    }
                    Send(new OutputState());
                    if (!stop) Raise(SessionEvent.Disconnected, link.PortName);
                }
            }
            finally
            {
                Send(new OutputState());
                timeEndPeriod(1);
            }
        }

        void Pump(RcLink link)
        {
            var sw = Stopwatch.StartNew();
            long nextNudge = NudgeEveryMs, rateSince = 0, rateFrames = 0;
            string ratedFrame = null;

            while (!stop && !link.Lost)
            {
                long started = sw.ElapsedMilliseconds;
                Config current;
                Mapper currentMapper;
                lock (gate)
                {
                    current = cfg;
                    currentMapper = mapper;
                }
                string primary = current.Poll.Count > 0 ? current.Poll[0] : null;
                if (primary != ratedFrame)
                {
                    ratedFrame = primary;
                    rateFrames = primary != null ? link.Count(primary) : 0;
                    rateSince = started;
                }

                long before = primary != null ? link.Count(primary) : 0;
                foreach (string frame in current.Poll) link.RequestFrame(frame);
                if (primary != null) link.WaitForNew(primary, before, ResponseTimeoutMs);

                stale = link.AgeMs > StaleAfterMs;
                Dictionary<string, byte[]> frames = link.Snapshot();
                OutputState computed = stale ? new OutputState() : currentMapper.Compute(frames);
                Send(enabled ? computed : new OutputState());

                long now = sw.ElapsedMilliseconds;
                lock (gate)
                {
                    snapshot = frames;
                    output = computed;
                    if (primary != null && now - rateSince >= 1000)
                    {
                        long count = link.Count(primary);
                        hz = (count - rateFrames) * 1000.0 / (now - rateSince);
                        rateFrames = count;
                        rateSince = now;
                    }
                }
                Action<OutputState> ticked = Ticked;
                if (ticked != null) ticked(computed);

                if (stale && now >= nextNudge)
                {
                    link.EnableSimulatorMode();
                    nextNudge = now + NudgeEveryMs;
                }
                int rest = Controller.PollPeriodMs(current) - (int)(sw.ElapsedMilliseconds - started);
                if (rest > 0) Thread.Sleep(rest);
            }
        }

        PadState lastPad;
        bool padSent;

        void Send(OutputState state)
        {
            ViGEmPad p = pad;
            if (p != null && (!padSent || !state.Pad.Same(lastPad)))
            {
                p.Update(state.Pad);
                lastPad = state.Pad;
                padSent = true;
            }
            input.Update(state);
        }
    }
}
