using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

// Wake N waiting worker threads from one "event thread". Reports what the wake
// costs the event thread (ring) and when the first and last worker run.
// gap = idle time before each wake: 2000 us lets every worker park in the kernel,
// 200 us catches ManualResetEventSlim workers still inside its spin phase.
static class Program
{
    [DllImport("api-ms-win-core-synch-l1-2-0.dll")]
    static extern bool WaitOnAddress(IntPtr address, IntPtr compareAddress, IntPtr size, int ms);
    [DllImport("api-ms-win-core-synch-l1-2-0.dll")]
    static extern void WakeByAddressSingle(IntPtr address);

    static double Us(long t) => t * 1e6 / Stopwatch.Frequency;
    static double P(List<double> l, double q) { var s = l.OrderBy(x => x).ToList(); return s[Math.Min(s.Count - 1, (int)(q * s.Count))]; }

    static void Run(string name, int n, Func<int, Action> waitFor, Action<int> ringOne, int gapUs)
    {
        var woke = new long[n];
        var done = new CountdownEvent(n);
        var ready = new CountdownEvent(n);
        for (int i = 0; i < n; i++)
        {
            int k = i; var wait = waitFor(k);
            new Thread(() => { ready.Signal(); while (true) { wait(); woke[k] = Stopwatch.GetTimestamp(); done.Signal(); } }) { IsBackground = true }.Start();
        }
        ready.Wait();
        var ring = new List<double>(); var first = new List<double>(); var last = new List<double>();
        for (int r = 0; r < 300; r++)
        {
            if (gapUs >= 1000) Thread.Sleep(gapUs / 1000);
            else { long end = Stopwatch.GetTimestamp() + gapUs * Stopwatch.Frequency / 1000000; while (Stopwatch.GetTimestamp() < end) { } }
            done.Reset(n);
            long t0 = Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++) ringOne(i);
            long t1 = Stopwatch.GetTimestamp();
            done.Wait();
            if (r < 20) continue;
            ring.Add(Us(t1 - t0)); first.Add(Us(woke.Min() - t0)); last.Add(Us(woke.Max() - t0));
        }
        Console.WriteLine($"{name,-28} n={n,2} gap={gapUs,5}us  ring p50={P(ring, .5),6:F1}us  first p50={P(first, .5),6:F1}  last p50={P(last, .5),7:F1} p90={P(last, .9),7:F1}");
    }

    static void Main()
    {
        foreach (int gap in new[] { 2000, 200 })
        foreach (int n in new[] { 5, 20 })
        {
            // what round 1 used: one ManualResetEventSlim per worker
            var mres = Enumerable.Range(0, n).Select(_ => new ManualResetEventSlim(false)).ToArray();
            Run("ManualResetEventSlim", n, k => () => { mres[k].Wait(); mres[k].Reset(); }, k => mres[k].Set(), gap);

            // what round 2 uses: park on an AutoResetEvent, ring only parked workers
            var events = Enumerable.Range(0, n).Select(_ => new AutoResetEvent(false)).ToArray();
            Run("AutoResetEvent", n, k => () => events[k].WaitOne(), k => events[k].Set(), gap);

            // tried, not kept: WaitOnAddress / WakeByAddressSingle
            var flags = new int[n * 16];
            IntPtr fbase = GCHandle.Alloc(flags, GCHandleType.Pinned).AddrOfPinnedObject();
            Run("WaitOnAddress", n, k =>
            {
                IntPtr cmp = Marshal.AllocHGlobal(4); Marshal.WriteInt32(cmp, 0);
                IntPtr a = fbase + k * 64;
                return () => { while (Volatile.Read(ref flags[k * 16]) == 0) WaitOnAddress(a, cmp, (IntPtr)4, -1); flags[k * 16] = 0; };
            }, k => { Volatile.Write(ref flags[k * 16], 1); WakeByAddressSingle(fbase + k * 64); }, gap);
        }
    }
}
