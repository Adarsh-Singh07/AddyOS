// Frame-time log for pop-up animations. Off unless "@perf on" is in dock.txt or MACDOCK_PERF is set.

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace MacDock
{
    sealed class PanelPerf
    {
        static readonly bool Env = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MACDOCK_PERF"));
        readonly string name;
        readonly long began = Stopwatch.GetTimestamp();
        readonly List<double> gaps = new List<double>();
        long last;
        double first, draw, worst;
        int gc0 = GC.CollectionCount(0), gc2 = GC.CollectionCount(2);
        ulong cycles = Cycles();
        string why = "";
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool QueryThreadCycleTime(IntPtr thread, out ulong cycles);
        static ulong Cycles() { ulong c; QueryThreadCycleTime(GetCurrentThread(), out c); return c; }

        PanelPerf(string name) { this.name = name; }

        // Null when logging is off, so callers cost one null check per frame.
        public static PanelPerf Begin(string name) { return Env || SetCfg.GetBool("perf", false) ? new PanelPerf(name) : null; }

        static double Ms(long ticks) { return ticks * 1000.0 / Stopwatch.Frequency; }

        // Call right after a visible frame was handed to Windows; "start" is when work on that frame began.
        public void Frame(long start)
        {
            long now = Stopwatch.GetTimestamp();
            int n0 = GC.CollectionCount(0), n2 = GC.CollectionCount(2);
            ulong c = Cycles();
            if (last == 0) first = Ms(now - began);
            else
            {
                double gap = Ms(now - last);
                gaps.Add(gap);
                // What happened in the worst gap: collections, and how busy the UI thread was.
                if (gap > worst) { worst = gap; why = ", worst gap: gc0 +" + (n0 - gc0) + " gc2 +" + (n2 - gc2) + " ui " + ((c - cycles) / 1000000) + " Mcycles, mark " + Program.Mark; }
            }
            if (ui == null) { ui = System.Threading.Thread.CurrentThread; if (sampler == null) { sampler = new System.Threading.Thread(Sample) { IsBackground = true, Priority = System.Threading.ThreadPriority.Highest }; sampler.Start(); } }
            last = now; gc0 = n0; gc2 = n2; cycles = c; active = this;
            if (start != 0) draw = Math.Max(draw, Ms(now - start));
        }

        System.Threading.Thread ui; long sampled;
        static volatile PanelPerf active; static System.Threading.Thread sampler;
        static void Sample()
        {
            while (true)
            {
                System.Threading.Thread.Sleep(1);
                PanelPerf p = active; if (p == null) continue;
                long l = System.Threading.Interlocked.Read(ref p.last); double g = Ms(Stopwatch.GetTimestamp() - l);
                if (g > 11.5 && g < 150 && p.sampled != l) { p.sampled = l; Program.DumpUiStack(p.ui); }
            }
        }

        public void End(double refreshSeconds)
        {
            active = null;
            double refresh = refreshSeconds * 1000, sum = 0, max = 0;
            int dropped = 0;
            foreach (double g in gaps) { sum += g; max = Math.Max(max, g); dropped += Math.Max(0, (int)Math.Round(g / refresh) - 1); }
            var s = new List<double>(gaps); s.Sort();
            double p95 = s.Count == 0 ? 0 : s[Math.Min(s.Count - 1, (int)Math.Ceiling(s.Count * 0.95) - 1)];
            Program.Log(string.Format("PERF {0}: first {1:0} ms, frames {2}, gap avg {3:0.0} p95 {4:0.0} max {5:0.0}, dropped {6}, slowest draw {7:0.0} ms, refresh {8:0.0} ms{9}",
                name, first, gaps.Count + (last == 0 ? 0 : 1), gaps.Count == 0 ? 0 : sum / gaps.Count, p95, max, dropped, draw, refresh, why));
        }
    }
}
