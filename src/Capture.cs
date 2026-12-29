using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace DjiRc
{
    /// <summary>One payload byte that differs from the resting state.</summary>
    sealed class Diff
    {
        public string Frame;
        public int Offset;
        public byte Bits;       // which bits differ
        public byte Current;
        public byte Resting;
    }

    /// <summary>
    /// The controller's resting state: the first payload of each frame type, and per byte the bits that
    /// flicker on their own (raw stick readings jitter by a count or two even when nobody touches them).
    /// </summary>
    sealed class Capture
    {
        public readonly Dictionary<string, byte[]> Resting = new Dictionary<string, byte[]>();
        public readonly Dictionary<string, byte[]> Noise = new Dictionary<string, byte[]>();

        /// <summary>Watches the link for a while with nobody touching the controller.</summary>
        public static Capture Record(RcLink link, int milliseconds)
        {
            var capture = new Capture();
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < milliseconds && !Shutdown.Requested)
            {
                foreach (KeyValuePair<string, byte[]> kv in link.Snapshot())
                {
                    byte[] rest;
                    if (!capture.Resting.TryGetValue(kv.Key, out rest) || rest.Length != kv.Value.Length)
                    {
                        capture.Resting[kv.Key] = kv.Value;
                        capture.Noise[kv.Key] = new byte[kv.Value.Length];
                        continue;
                    }
                    byte[] noise = capture.Noise[kv.Key];
                    for (int i = 0; i < rest.Length; i++) noise[i] |= (byte)(rest[i] ^ kv.Value[i]);
                }
                Thread.Sleep(8);
            }
            return capture;
        }

        /// <summary>Stops the stick bytes from being reported as changes.</summary>
        public void IgnoreAxes(Config cfg)
        {
            foreach (AxisBinding axis in cfg.Axes)
            {
                byte[] noise;
                if (!Noise.TryGetValue(axis.Frame, out noise)) continue;
                if (axis.Offset < noise.Length) noise[axis.Offset] = 0xFF;
                if (axis.Offset + 1 < noise.Length) noise[axis.Offset + 1] = 0xFF;
            }
        }

        public void Ignore(IEnumerable<Diff> diffs)
        {
            foreach (Diff d in diffs) Noise[d.Frame][d.Offset] |= d.Bits;
        }

        /// <summary>Makes the current state the new resting state (used after a switch has been moved).</summary>
        public void Rebase(Dictionary<string, byte[]> snapshot)
        {
            foreach (string frame in new List<string>(Resting.Keys))
            {
                byte[] current;
                if (snapshot.TryGetValue(frame, out current) && current.Length == Resting[frame].Length) Resting[frame] = current;
            }
        }

        /// <summary>Bytes that differ from the resting state, noise excluded.</summary>
        public List<Diff> Compare(Dictionary<string, byte[]> snapshot)
        {
            var list = new List<Diff>();
            foreach (KeyValuePair<string, byte[]> kv in snapshot)
            {
                byte[] rest;
                if (!Resting.TryGetValue(kv.Key, out rest) || rest.Length != kv.Value.Length) continue;
                byte[] noise = Noise[kv.Key];
                for (int i = 0; i < rest.Length; i++)
                {
                    int bits = (rest[i] ^ kv.Value[i]) & ~noise[i] & 0xFF;
                    if (bits == 0) continue;
                    var d = new Diff();
                    d.Frame = kv.Key;
                    d.Offset = i;
                    d.Bits = (byte)bits;
                    d.Current = kv.Value[i];
                    d.Resting = rest[i];
                    list.Add(d);
                }
            }
            return list;
        }
    }
}
