using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;

namespace DjiRc
{
    public sealed class PortInfo
    {
        public string Com;          // null when Windows gave the device no COM port
        public string Name;
        public string PnpId;
        public bool ForProtocol;
    }

    /// <summary>Serial link to the remote controller: sends DUML requests, keeps the latest payload of every frame type.</summary>
    public sealed class RcLink : IDisposable
    {
        public const byte HostId = 0x0A;   // "PC" address used by DJI's own tools
        public const byte RcId = 0x06;     // remote controller
        public const byte Request = 0x40;

        SerialPort port;
        Thread reader;
        volatile bool running;
        volatile bool lost;
        readonly DumlParser parser = new DumlParser();
        readonly object gate = new object();
        readonly object writeGate = new object();
        readonly Dictionary<string, byte[]> latest = new Dictionary<string, byte[]>();
        readonly Dictionary<string, long> counts = new Dictionary<string, long>();
        long totalFrames;
        int lastRxTick;
        bool anyRx;
        ushort seq = 0x34EB;

        public string PortName { get; private set; }
        public bool Lost { get { return lost; } }
        public long TotalFrames { get { lock (gate) return totalFrames; } }
        public long BadBytes { get { return parser.BadBytes; } }
        public long Crc16Failures { get { return parser.Crc16Failures; } }
        public bool StrictCrc { get { return parser.Strict; } }

        /// <summary>Milliseconds since the last valid frame, or int.MaxValue when none arrived yet.</summary>
        public int AgeMs
        {
            get
            {
                lock (gate)
                {
                    if (!anyRx) return int.MaxValue;
                    return unchecked(Environment.TickCount - lastRxTick);
                }
            }
        }

        /// <summary>Lists every DJI USB device Windows knows about, serial ports first.</summary>
        public static List<PortInfo> FindPorts()
        {
            var list = new List<PortInfo>();
            string q = "SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE '%VID_2CA3%' OR Name LIKE '%For Protocol%'";
            using (var s = new ManagementObjectSearcher(q))
            using (var results = s.Get())
            {
                foreach (ManagementBaseObject o in results)
                {
                    var p = new PortInfo();
                    p.Name = (o["Name"] as string) ?? "(unnamed device)";
                    p.PnpId = (o["PNPDeviceID"] as string) ?? "";
                    Match m = Regex.Match(p.Name, @"\((COM\d+)\)");
                    if (m.Success) p.Com = m.Groups[1].Value;
                    p.ForProtocol = p.Name.IndexOf("For Protocol", StringComparison.OrdinalIgnoreCase) >= 0;
                    list.Add(p);
                }
            }
            list.Sort(delegate(PortInfo a, PortInfo b) { return Rank(a).CompareTo(Rank(b)); });
            return list;
        }

        static int Rank(PortInfo p)
        {
            if (p.Com != null && p.ForProtocol) return 0;
            if (p.Com != null) return 1;
            return 2;
        }

        public void Open(string portName)
        {
            PortName = portName;
            port = new SerialPort(portName, 115200, Parity.None, 8, StopBits.One);
            port.ReadTimeout = 200;
            port.WriteTimeout = 500;
            port.DtrEnable = true;   // the controller stays silent without DTR
            port.RtsEnable = true;
            port.Open();
            port.DiscardInBuffer();
            running = true;
            reader = new Thread(ReadLoop);
            reader.IsBackground = true;
            reader.Name = "rc-reader";
            reader.Start();
        }

        void ReadLoop()
        {
            var chunk = new byte[2048];
            var frames = new List<DumlFrame>();
            while (running)
            {
                int n;
                try { n = port.Read(chunk, 0, chunk.Length); }
                catch (TimeoutException) { continue; }
                catch (Exception) { if (running) lost = true; break; }
                if (n <= 0) continue;

                frames.Clear();
                parser.Feed(chunk, n, frames);
                // Some firmware may checksum replies differently; fall back to header-only checking.
                if (parser.Strict && parser.GoodFrames == 0 && parser.Crc16Failures > 20) parser.Strict = false;
                if (frames.Count == 0) continue;
                lock (gate)
                {
                    foreach (DumlFrame f in frames)
                    {
                        string k = f.Key;
                        latest[k] = f.Payload;
                        long c;
                        counts.TryGetValue(k, out c);
                        counts[k] = c + 1;
                        totalFrames++;
                    }
                    lastRxTick = Environment.TickCount;
                    anyRx = true;
                    Monitor.PulseAll(gate);
                }
            }
        }

        public bool Send(byte set, byte id, byte[] payload)
        {
            if (lost || port == null) return false;
            try
            {
                lock (writeGate)
                {
                    byte[] pkt = Duml.Build(HostId, RcId, seq++, Request, set, id, payload);
                    port.Write(pkt, 0, pkt.Length);
                }
                return true;
            }
            catch (Exception)
            {
                lost = true;
                return false;
            }
        }

        /// <summary>Asks the controller for a frame type, e.g. "06/01".</summary>
        public bool RequestFrame(string key)
        {
            byte set, id;
            if (!Duml.TryParseKey(key, out set, out id)) return false;
            return Send(set, id, null);
        }

        /// <summary>Simulator mode makes the controller report stick positions at full rate.</summary>
        public bool EnableSimulatorMode()
        {
            return Send(Frames.RcCommandSet, Frames.SimulatorModeSet, new byte[] { 0x01 });
        }

        public long Count(string key)
        {
            lock (gate)
            {
                long c;
                counts.TryGetValue(key, out c);
                return c;
            }
        }

        /// <summary>Waits until a frame of this type newer than <paramref name="previousCount"/> arrives.</summary>
        public bool WaitForNew(string key, long previousCount, int timeoutMs)
        {
            int deadline = Environment.TickCount + timeoutMs;
            lock (gate)
            {
                while (true)
                {
                    long c;
                    counts.TryGetValue(key, out c);
                    if (c > previousCount) return true;
                    int left = unchecked(deadline - Environment.TickCount);
                    if (left <= 0 || lost) return false;
                    Monitor.Wait(gate, left);
                }
            }
        }

        /// <summary>Latest payload of every frame type seen. The arrays are never modified after creation.</summary>
        public Dictionary<string, byte[]> Snapshot()
        {
            lock (gate) return new Dictionary<string, byte[]>(latest);
        }

        public Dictionary<string, long> Counts()
        {
            lock (gate) return new Dictionary<string, long>(counts);
        }

        public void Dispose()
        {
            running = false;
            try { if (port != null) port.Close(); } catch (Exception) { }
            if (reader != null && reader != Thread.CurrentThread) reader.Join(500);
            port = null;
        }
    }
}
