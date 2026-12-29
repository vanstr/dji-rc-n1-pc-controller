using System;
using System.Collections.Generic;
using System.Threading;

namespace DjiRc
{
    /// <summary>Background thread that keeps asking the controller for a set of frame types.</summary>
    public sealed class Poller : IDisposable
    {
        readonly Thread thread;
        volatile bool stop;

        public Poller(RcLink link, IEnumerable<string> keys, int periodMs)
        {
            var list = new List<string>(keys);
            thread = new Thread(delegate()
            {
                while (!stop && !link.Lost)
                {
                    foreach (string k in list) link.RequestFrame(k);
                    Thread.Sleep(periodMs);
                }
            });
            thread.IsBackground = true;
            thread.Name = "rc-poller";
            thread.Start();
        }

        public void Dispose()
        {
            stop = true;
            thread.Join(500);
        }
    }
}
