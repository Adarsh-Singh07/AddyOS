using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace MacDock
{
    // Speed and progress of File Share transfers, shown on the PC and (through "stat") on the other device.
    // Files that overlap or follow within a second count as one batch.
    sealed class TransferMeter
    {
        readonly object gate = new object();
        readonly Stopwatch clock = new Stopwatch();
        readonly Queue<KeyValuePair<long, long>> samples = new Queue<KeyValuePair<long, long>>(); // ms, bytes done
        long done, total, sampled, ended;
        double rate; // bytes a second over the last two seconds
        int active;

        public void Begin(long bytes)
        {
            lock (gate)
            {
                if (active == 0 && (!clock.IsRunning || clock.ElapsedMilliseconds - ended > 1000))
                {
                    done = total = sampled = 0; rate = 0; samples.Clear(); samples.Enqueue(new KeyValuePair<long, long>(0, 0));
                    clock.Restart();
                }
                active++; total += bytes;
            }
        }

        public void Add(int bytes)
        {
            lock (gate)
            {
                done += bytes;
                long now = clock.ElapsedMilliseconds;
                if (now - sampled < 250) return;
                sampled = now;
                samples.Enqueue(new KeyValuePair<long, long>(now, done));
                while (samples.Count > 2 && now - samples.Peek().Key > 2000) samples.Dequeue();
                var first = samples.Peek();
                rate = (done - first.Value) * 1000.0 / Math.Max(1, now - first.Key);
            }
        }

        public void End(long unsent)
        {
            lock (gate) { active--; total -= unsent; ended = clock.ElapsedMilliseconds; }
        }

        public int Percent { get { lock (gate) return active == 0 ? -1 : (int)(done * 100 / Math.Max(1, total)); } }

        public string Detail
        {
            get
            {
                lock (gate)
                {
                    if (active == 0) return "";
                    long now = clock.ElapsedMilliseconds;
                    // Under a quarter second there is no sample yet; two silent seconds mean the transfer has stalled.
                    double speed = sampled == 0 ? done * 1000.0 / Math.Max(250, now) : now - sampled > 2000 ? 0 : rate;
                    return done * 100 / Math.Max(1, total) + "% · " + Size((long)speed) + "/s · " + Size(done) + " of " + Size(total);
                }
            }
        }

        public static string Size(long bytes)
        {
            var c = CultureInfo.InvariantCulture;
            if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString("0.00", c) + " GB";
            if (bytes >= 1 << 20) return (bytes / (double)(1 << 20)).ToString("0.0", c) + " MB";
            return (bytes >> 10) + " KB";
        }
    }
}
