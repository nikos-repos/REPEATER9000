using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using HarnessUi;
using NinjaTrader.Cbi;
using static NinjaTrader.Cbi.OrderAction;
using static NinjaTrader.Cbi.OrderType;

namespace Bench;

sealed class Capture : TraceListener
{
    public readonly List<string> Lines = new();
    public override void Write(string? message) { }
    public override void WriteLine(string? message)
    {
        if (message == null) return;
        int colon = message.IndexOf(':');
        lock (Lines) Lines.Add(colon > 0 ? message.Substring(0, colon) : message);
    }
}

sealed class Stats
{
    public readonly Dictionary<string, List<double>> Samples = new();
    public void Add(string bucket, double value)
    {
        if (!Samples.TryGetValue(bucket, out var list)) Samples[bucket] = list = new List<double>();
        list.Add(value);
    }
}

sealed class World
{
    public static readonly double UsPerTick = 1e6 / Stopwatch.Frequency;
    public readonly Sim Sim = new();
    public readonly IHarnessEngine Engine;
    public readonly Dictionary<string, Account> Acc = new();
    public readonly Instrument ES = new("ES 12-26"), NQ = new("NQ 12-26");
    public Stats? Stats;

    public World(Func<IHarnessEngine> factory, IEnumerable<string> accounts, bool quiet = false)
    {
        Sim.Quiet = quiet;
        foreach (var n in accounts) Acc[n] = Sim.AddAccount(n);
        lock (Account.All) { Account.All.Clear(); Account.All.AddRange(Sim.Accounts); }
        Engine = factory();
    }

    public Account this[string name] => Acc[name];

    public void Idle()
    {
        var sw = Stopwatch.StartNew();
        while (!Engine.IsIdle())
        {
            if (sw.ElapsedMilliseconds > 10000) throw new TimeoutException("submit workers never went idle");
            Thread.Yield();
        }
        Sim.AssignLabels();
    }

    public List<PendingEvent> TakeSorted()
    {
        var batch = Sim.TakePending();
        batch.Sort((x, y) =>
        {
            int c = string.CompareOrdinal(x.Account.Name, y.Account.Name);
            if (c == 0) c = string.CompareOrdinal(x.Order.Label, y.Order.Label);
            if (c == 0) c = x.Seq.CompareTo(y.Seq);
            return c;
        });
        return batch;
    }

    public long Deliver(PendingEvent e)
    {
        Sim.NextStep();
        Sim.RecordDelivery(e);
        long a0 = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();
        e.Account.Raise(e.Order, e.State);
        long t1 = Stopwatch.GetTimestamp();
        long a1 = GC.GetAllocatedBytesForCurrentThread();
        if (Stats != null)
        {
            string bucket = (e.Order.Name == "REPEATER9000" ? "f." : "m.") + e.State;
            Stats.Add(bucket, (t1 - t0) * UsPerTick);
            Stats.Add("alloc." + bucket, a1 - a0);
        }
        return t0;
    }

    public void Flush()
    {
        while (true)
        {
            Idle();
            var batch = TakeSorted();
            if (batch.Count == 0) return;
            foreach (var e in batch)
            {
                Deliver(e);
                Idle();
            }
        }
    }

    public Order Create(string acct, OrderAction action, OrderType type, int qty, double lp = 0, double sp = 0,
        string oco = "", Instrument? inst = null, string name = "Trader")
    {
        return Acc[acct].CreateOrder(inst ?? ES, action, type, OrderEntry.Manual, TimeInForce.Gtc, qty, lp, sp, oco,
            name, NinjaTrader.Core.Globals.MaxDate, null);
    }

    public Order Place(string acct, OrderAction action, OrderType type, int qty, double lp = 0, double sp = 0,
        string oco = "", Instrument? inst = null, string name = "Trader")
    {
        Sim.NextStep();
        var o = Create(acct, action, type, qty, lp, sp, oco, inst, name);
        Acc[acct].Submit(new[] { o });
        Flush();
        return o;
    }

    // ATM-style: stop and target go out in one Submit call.
    public (Order stop, Order target) Bracket(string acct, OrderAction exit, int qty, double stop, double target,
        string oco, Instrument? inst = null, OrderType targetType = Limit)
    {
        Sim.NextStep();
        var s = Create(acct, exit, StopMarket, qty, sp: stop, oco: oco, inst: inst);
        var t = targetType == MIT
            ? Create(acct, exit, MIT, qty, sp: target, oco: oco, inst: inst)
            : Create(acct, exit, Limit, qty, lp: target, oco: oco, inst: inst);
        Acc[acct].Submit(new[] { s, t });
        Flush();
        return (s, t);
    }

    public void Move(Order o, double lp = 0, double sp = 0, int qty = 0)
    {
        Sim.NextStep();
        o.LimitPriceChanged = lp > 0 ? lp : o.LimitPrice;
        o.StopPriceChanged = sp > 0 ? sp : o.StopPrice;
        o.QuantityChanged = qty > 0 ? qty : o.Quantity;
        o.Account.Change(new[] { o });
        Flush();
    }

    public void Cancel(Order o)
    {
        Sim.NextStep();
        o.Account.Cancel(new[] { o });
        Flush();
    }

    public void Tick(double price, Instrument? inst = null)
    {
        Sim.NextStep();
        Sim.Tick(inst ?? ES, price);
        Flush();
    }

    public string Render()
    {
        Idle();
        var sb = new StringBuilder();
        foreach (var g in Sim.Log.GroupBy(e => e.Step).OrderBy(g => g.Key))
            foreach (var line in g.Select(RenderEntry).OrderBy(s => s, StringComparer.Ordinal))
                sb.Append(g.Key).Append(": ").AppendLine(line);
        sb.AppendLine("== final");
        foreach (var a in Sim.Accounts)
        {
            List<Order> orders;
            lock (a.Orders) orders = a.Orders.OrderBy(o => o.Label, StringComparer.Ordinal).ToList();
            foreach (var o in orders)
                sb.AppendLine($"{a.Name} {o.Label} {o.OrderAction} {o.OrderType} q{o.Quantity} L{o.LimitPrice} S{o.StopPrice} {Sim.Oco(o.Oco)} {o.OrderState}");
            foreach (var p in a.Positions)
                sb.AppendLine($"{a.Name} pos {p.Instrument.FullName} {p.MarketPosition} {p.Quantity}");
            sb.AppendLine($"{a.Name} subscribers={a.SubscriberCount}");
        }
        sb.AppendLine("engine " + Engine.Counts());
        foreach (var s in Engine.Statuses) sb.AppendLine("status " + s);
        return sb.ToString();
    }

    string RenderEntry(LogEntry e) => e.Kind switch
    {
        LogKind.Note => "note " + e.Text,
        LogKind.Deliver => $"{e.Account.Name} deliver {e.Order.Label} {e.State}",
        _ => $"{e.Account.Name} {e.Kind} {e.Order.Label} {e.Order.OrderAction} {e.Order.OrderType} q{e.Quantity} L{e.LimitPrice} S{e.StopPrice} {Sim.Oco(e.Order.Oco)} {e.Order.Name} [{e.State}]",
    };
}

static class Scenarios
{
    static readonly string[][] G1 = { new[] { "G1", "L1" } };
    static readonly string[][] F123 = { new[] { "F1", "G1" }, new[] { "F2", "G1" }, new[] { "F3", "G1" } };

    static World Std(Func<IHarnessEngine> f, bool copying = true)
    {
        var w = new World(f, new[] { "L1", "F1", "F2", "F3" });
        w.Engine.Configure(G1, F123);
        w.Engine.SetCopying(copying);
        w.Tick(100);
        return w;
    }

    static void AtmLong(World w)
    {
        w.Place("L1", Buy, Market, 2);
        w.Tick(100);
        var (stop, _) = w.Bracket("L1", Sell, 2, 95, 110, "L1-A");
        w.Move(stop, sp: 97);
        w.Move(stop, sp: 99);
        w.Tick(105);
        w.Tick(110);
    }

    public static readonly (string name, Func<Func<IHarnessEngine>, World> run)[] All =
    {
        ("atm-long", f => { var w = Std(f); AtmLong(w); return w; }),
        ("limit-entry-change-cancel", f =>
        {
            var w = Std(f);
            var e = w.Place("L1", Buy, Limit, 1, lp: 98);
            w.Move(e, lp: 97);
            w.Move(e, qty: 3);
            w.Move(e, lp: 96, qty: 2);
            w.Cancel(e);
            return w;
        }),
        ("short-entry-stop-exit", f =>
        {
            var w = Std(f);
            w.Place("L1", Sell, StopMarket, 1, sp: 99);
            w.Tick(99);
            w.Bracket("L1", Buy, 1, 103, 95, "L1-B", targetType: MIT);
            w.Tick(101);
            w.Tick(103);
            return w;
        }),
        ("rejected-follower", f =>
        {
            var w = Std(f);
            w["F2"].RejectSubmits = true;
            w.Place("L1", Buy, Market, 1);
            w.Tick(100);
            w.Bracket("L1", Sell, 1, 95, 105, "L1-C");
            w.Tick(95);
            return w;
        }),
        ("master-rejected-stoplimit", f =>
        {
            var w = Std(f);
            w["L1"].RejectSubmits = true;
            w.Place("L1", Buy, StopLimit, 1, lp: 103, sp: 102);
            w["L1"].RejectSubmits = false;
            w.Place("L1", Buy, StopLimit, 1, lp: 103, sp: 102);
            w.Tick(102);
            w.Place("L1", Sell, Market, 1);
            w.Tick(101);
            return w;
        }),
        ("two-leaders-dup-follower", f =>
        {
            var w = new World(f, new[] { "A0", "L1", "F1", "F2", "F3", "F4" });
            w.Engine.Configure(new[] { new[] { "G1", "L1" }, new[] { "G2", "A0" } },
                new[] { new[] { "F1", "G1" }, new[] { "F1", "G1" }, new[] { "F2", "G1" }, new[] { "F3", "G2" }, new[] { "F4", "G2" } });
            w.Engine.SetCopying(true);
            w.Tick(100);
            w.Tick(500, w.NQ);
            w.Place("L1", Buy, Market, 1);
            w.Place("A0", Sell, Market, 2, inst: w.NQ);
            w.Tick(100);
            w.Tick(500, w.NQ);
            var (s1, _) = w.Bracket("L1", Sell, 1, 96, 104, "L1-D");
            var (s2, _) = w.Bracket("A0", Buy, 2, 505, 490, "A0-D", inst: w.NQ);
            w.Move(s1, sp: 98);
            w.Move(s2, sp: 503);
            w.Tick(104);
            w.Tick(503, w.NQ);
            return w;
        }),
        ("unmapped-exit-restart", f =>
        {
            var w = Std(f, copying: false);
            w.Place("L1", Buy, Market, 1);
            w.Place("F1", Buy, Market, 1);
            w.Place("F2", Buy, Market, 1);
            w.Tick(100);
            w.Place("F1", Sell, StopMarket, 1, sp: 95, name: "REPEATER9000");
            w.Place("F2", Sell, StopMarket, 1, sp: 95, name: "Manual");
            var stop = w.Place("L1", Sell, StopMarket, 1, sp: 96);
            w.Engine.SetCopying(true);
            w.Cancel(stop);
            return w;
        }),
        ("disabled-then-enabled", f =>
        {
            var w = Std(f, copying: false);
            var a = w.Place("L1", Buy, Limit, 1, lp: 97);
            w.Move(a, lp: 96);
            w.Engine.SetCopying(true);
            var b = w.Place("L1", Buy, Limit, 1, lp: 95);
            w.Move(a, lp: 94);
            w.Move(b, lp: 93);
            w.Cancel(a);
            w.Cancel(b);
            return w;
        }),
        ("toggle-mid-trade", f =>
        {
            var w = Std(f);
            w.Place("L1", Buy, Market, 1);
            w.Tick(100);
            w.Engine.SetCopying(false);
            w.Bracket("L1", Sell, 1, 95, 105, "L1-E");
            w.Engine.SetCopying(true);
            w.Tick(105);
            return w;
        }),
        ("scale-out-two-brackets", f =>
        {
            var w = Std(f);
            w.Place("L1", Buy, Market, 3);
            w.Tick(100);
            w.Bracket("L1", Sell, 1, 95, 105, "L1-F1");
            var (s2, t2) = w.Bracket("L1", Sell, 2, 95, 110, "L1-F2");
            w.Tick(105);
            w.Move(s2, sp: 100);
            w.Move(t2, lp: 112);
            w.Tick(100);
            return w;
        }),
        ("shutdown-mid-trade", f =>
        {
            var w = Std(f);
            w.Place("L1", Buy, Market, 1);
            w.Tick(100);
            var (stop, _) = w.Bracket("L1", Sell, 1, 95, 105, "L1-G");
            w.Engine.CloseEngine();
            Thread.Sleep(50);
            w.Move(stop, sp: 99);
            w.Tick(105);
            return w;
        }),
        ("latency-probe", f =>
        {
            var w = Std(f);
            w.Engine.SetProbe(true);
            AtmLong(w);
            var e = w.Place("L1", Buy, Limit, 1, lp: 90);
            w.Cancel(e);
            w.Engine.SetProbe(false);
            return w;
        }),
    };
}

static class Program
{
    // Every extracted variant: NinjaTrader.NinjaScript.<Variant>.Repeater9000Window.
    static readonly Dictionary<string, Func<IHarnessEngine>> Variants = typeof(Sim).Assembly.GetTypes()
        .Where(t => t.Name == "Repeater9000Window" && typeof(IHarnessEngine).IsAssignableFrom(t))
        .ToDictionary(t => t.Namespace!.Substring(t.Namespace!.LastIndexOf('.') + 1),
            t => (Func<IHarnessEngine>)(() => (IHarnessEngine)Activator.CreateInstance(t)!));

    static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        AppDomain.MonitoringIsEnabled = true;
        HarnessPaths.Base = Path.Combine(Path.GetTempPath(), "r9k-probe-" + Process.GetCurrentProcess().Id);
        var capture = new Capture();
        Trace.Listeners.Add(capture);
        try
        {
            return args[0] switch
            {
                "parity" => Parity(capture, args.Length > 1 ? args[1] : "Candidate",
                    args.Length > 2 ? double.Parse(args[2], CultureInfo.InvariantCulture) : 0),
                "warmup" => Warmup(capture),
                "bench" => Bench(args[1], int.Parse(args[2]), double.Parse(args[3], CultureInfo.InvariantCulture), int.Parse(args[4]),
                    args.Length > 5 ? int.Parse(args[5]) : 0, args.Length > 6 && args[6] == "1",
                    args.Length > 7 ? int.Parse(args[7]) : 0, args.Length > 8 ? Convert.ToInt64(args[8], 16) : 0),
                _ => 2,
            };
        }
        finally
        {
            // The simulated documents folder (settings, latency-probe csv) is per process.
            try { Directory.Delete(HarnessPaths.Base, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // Constructs the candidate, lets the background warm-up finish, prints any trace lines.
    static int Warmup(Capture capture)
    {
        var w = new World(Variants["Candidate"], new[] { "L1", "F1" });
        Thread.Sleep(3000);
        w.Engine.CloseEngine();
        lock (capture.Lines) Console.WriteLine("traces: " + (capture.Lines.Count == 0 ? "none" : string.Join(" | ", capture.Lines)));
        return 0;
    }

    // JIT the harness (sim, stubs, driver) up front so cold-copy numbers measure the
    // engine's own first-call costs, not the simulator's.
    static void PrepareHarness()
    {
        foreach (var asm in new[] { typeof(Sim).Assembly, typeof(Program).Assembly })
        foreach (var type in asm.GetTypes())
        {
            if (type.ContainsGenericParameters) continue;
            string ns = type.Namespace ?? "";
            if (!(ns.StartsWith("NinjaTrader.Cbi") || ns.StartsWith("NinjaTrader.Core") || ns.StartsWith("HarnessUi") || ns.StartsWith("Bench")))
                continue;
            const BindingFlags all = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var m in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)))
                if (!m.IsAbstract && !m.ContainsGenericParameters)
                    try { System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle); } catch { }
        }
    }

    // Background CPU load at normal priority: NinjaTrader busy with market data and charts.
    static void StartLoad(int threads)
    {
        for (int i = 0; i < threads; i++)
            new Thread(() => { long x = 0; while (true) { x++; if ((x & 0xFFFFF) == 0) Thread.Sleep(0); } }) { IsBackground = true }.Start();
    }

    static long AllocatedBytes() =>
#if NET
        GC.GetTotalAllocatedBytes(true);
#else
        AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
#endif

    static string ProbeRows(string variant, World w)
    {
        string path = Path.Combine(HarnessPaths.Root(variant), "NinjaTrader 8", "Repeater9000LatencyProbe.csv");
        if (!File.Exists(path)) return "probe: none\n";
        var rows = new List<string>();
        for (int attempt = 0; attempt < 100; attempt++)
        {
            Thread.Sleep(20);
            string[] lines;
            try
            {
                // Share with the copier's writer; a read that races a write just retries.
                using (var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
                    lines = reader.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            }
            catch (IOException) { continue; }
            rows = lines.Skip(1).Select(line =>
            {
                var c = line.Split(',');
                var order = w.Sim.OrdersById.TryGetValue(long.Parse(c[1]), out var o) ? o.Label : "?" + c[1];
                return $"cols={c.Length} {order} {c[2]} {c[3]} fill={(c[18].Length > 0 ? "y" : "n")} ordered={long.Parse(c[9]) <= long.Parse(c[10]) && long.Parse(c[10]) <= long.Parse(c[11]) && long.Parse(c[11]) <= long.Parse(c[12]) && long.Parse(c[12]) <= long.Parse(c[13])}";
            }).OrderBy(s => s, StringComparer.Ordinal).ToList();
            if (attempt > 5 && rows.Count > 0) break;
        }
        string header;
        using (var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)))
            header = reader.ReadLine() ?? "";
        return "probe header=" + header.Split(',').Length + "\n" + string.Join("\n", rows) + "\n";
    }

    static string RunScenario(Capture capture, string variant, (string name, Func<Func<IHarnessEngine>, World> run) s)
    {
        lock (capture.Lines) capture.Lines.Clear();
        string probe = Path.Combine(HarnessPaths.Root(variant), "NinjaTrader 8", "Repeater9000LatencyProbe.csv");
        if (File.Exists(probe)) File.Delete(probe);
        var w = s.run(Variants[variant]);
        string text = w.Render();
        if (s.name == "latency-probe") text += ProbeRows(variant, w);
        lock (capture.Lines) text += string.Join("\n", capture.Lines.Select(l => "trace " + l)) + "\n";
        w.Engine.CloseEngine();
        return text;
    }

    // apiUs > 0 makes every simulated account call slow, which exercises the paths
    // where several worker threads overlap.
    static int Parity(Capture capture, string candidate, double apiUs)
    {
        Sim.DefaultApiSpinTicks = (long)(apiUs * Stopwatch.Frequency / 1e6);
        string outDir = Path.Combine(AppContext.BaseDirectory, "parity");
        Directory.CreateDirectory(outDir);
        int failures = 0;
        foreach (var s in Scenarios.All)
        {
            string a = RunScenario(capture, "Baseline", s);
            string a2 = RunScenario(capture, "Baseline", s);
            string b = RunScenario(capture, candidate, s);
            var fieldsA = EngineFields(a);
            var fieldsB = EngineFields(b);
            string representation = string.Join(" ", fieldsA.Keys.Except(fieldsB.Keys).Select(k => "-" + k)
                .Concat(fieldsB.Keys.Except(fieldsA.Keys).Select(k => "+" + k)));
            a = SharedFields(a, fieldsB); a2 = SharedFields(a2, fieldsB); b = SharedFields(b, fieldsA);
            File.WriteAllText(Path.Combine(outDir, s.name + ".base.txt"), a);
            File.WriteAllText(Path.Combine(outDir, s.name + ".cand.txt"), b);
            string verdict = a != a2 ? "NONDETERMINISTIC-BASELINE" : a == b ? "ok" : "DIFF";
            if (verdict != "ok") failures++;
            Console.WriteLine($"{verdict,-26} {s.name,-28} {a.Split('\n').Length,5} lines {representation}");
        }
        Console.WriteLine(failures == 0 ? "PARITY OK" : $"PARITY FAILED ({failures}) -> {outDir}");
        return failures == 0 ? 0 : 1;
    }

    // Engine state fields renamed/added by a candidate are a representation change,
    // not behavior: compare leak counts only for fields both variants have. Worker
    // queues are excluded: they now start with their route instead of on first copy.
    static Dictionary<string, string> EngineFields(string text) =>
        text.Split('\n').First(l => l.StartsWith("engine ")).Substring(7).Split(' ')
            .Select(p => p.Split('=')).Where(p => p[0] != "_submitQueues")
            .ToDictionary(p => p[0], p => p[1]);

    static string SharedFields(string text, Dictionary<string, string> other) =>
        string.Join("\n", text.Split('\n').Select(l => l.StartsWith("engine ")
            ? "engine " + string.Join(" ", EngineFields(text).Where(kv => other.ContainsKey(kv.Key)).Select(kv => kv.Key + "=" + kv.Value))
            : l));

    // gapUs: idle time before each timed master event. 0 = burst; 20000 = a fresh
    // trade (workers parked in the kernel). load: busy background threads.
    static int Bench(string variant, int followers, double spinUs, int iterations, int gapUs, bool probe, int load, long affinity)
    {
        if (affinity != 0) Process.GetCurrentProcess().ProcessorAffinity = new IntPtr(affinity);
        PrepareHarness();
        StartLoad(load);
        var names = Enumerable.Range(1, followers).Select(i => $"F{i:00}").ToArray();
        var w = new World(Variants[variant], names.Prepend("L1"), quiet: true);
        w.Engine.Configure(new[] { new[] { "G1", "L1" } }, names.Select(n => new[] { n, "G1" }).ToArray());
        w.Engine.SetCopying(true);
        w.Engine.SetProbe(probe);
        w.Tick(100);
        var followerAccounts = names.Select(n => w[n]).ToArray();

        void AwaitStamps(Stats stats, string bucket, long t0)
        {
            long last = 0;
            foreach (var a in followerAccounts)
            {
                long s;
                while ((s = Volatile.Read(ref a.LastApiStamp)) < t0) Thread.SpinWait(20);
                last = Math.Max(last, s);
            }
            stats.Add(bucket, (last - t0) * World.UsPerTick);
        }

        // Deliver pending events; the first master event of `timedState` is timed end-to-end.
        void Drive(Stats stats, OrderState timedState, string bucket)
        {
            bool done = false;
            while (true)
            {
                w.Idle();
                var batch = w.TakeSorted();
                if (batch.Count == 0) return;
                foreach (var e in batch)
                {
                    long t0 = w.Deliver(e);
                    if (!done && e.Order.Name != "REPEATER9000" && e.State == timedState)
                    {
                        done = true;
                        AwaitStamps(stats, bucket, t0);
                    }
                    w.Idle();
                }
            }
        }

        void Iteration(Stats stats)
        {
            // entry lifecycle: copy -> change -> cancel
            w.Sim.NextStep();
            var entry = w.Create("L1", Buy, Limit, 1, lp: 90);
            Gap(gapUs);
            w["L1"].Submit(new[] { entry });
            Drive(stats, OrderState.Submitted, "e2e.copy");
            w.Sim.NextStep();
            entry.LimitPriceChanged = 89; entry.StopPriceChanged = 0; entry.QuantityChanged = 1;
            Gap(gapUs);
            w["L1"].Change(new[] { entry });
            Drive(stats, OrderState.Working, "e2e.change");
            w.Sim.NextStep();
            Gap(gapUs);
            w["L1"].Cancel(new[] { entry });
            Drive(stats, OrderState.Cancelled, "e2e.cancel");

            // ATM round trip: fill, bracket, stop move, target fill + OCO resolution
            w.Place("L1", Buy, Market, 1);
            w.Tick(100);
            var (stop, _) = w.Bracket("L1", Sell, 1, 95, 105, "B" + w.Sim.Step);
            w.Move(stop, sp: 97);
            w.Tick(105);
            w.Tick(100);
            foreach (var a in w.Sim.Accounts)
                lock (a.Orders) a.Orders.RemoveAll(o => !Sim.IsActive(o.OrderState));
        }

        w.Sim.ApiSpinTicks = (long)(spinUs * Stopwatch.Frequency / 1e6);
        // First copy of the session, after the window has been open a moment
        // (as in NinjaTrader): includes JIT and lazy worker startup, if any.
        Thread.Sleep(1000);
        var cold = new Stats();
        w.Stats = cold;
        Iteration(cold);
        var warm = new Stats();
        w.Stats = warm;
        for (int i = 0; i < Math.Max(20, iterations / 5); i++) Iteration(warm);

        var stats = new Stats();
        w.Stats = stats;
        long alloc0 = AllocatedBytes();
        int gc0 = GC.CollectionCount(0);
        var proc = Process.GetCurrentProcess();
        TimeSpan cpu0 = proc.TotalProcessorTime;
        var wall = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++) Iteration(stats);
        wall.Stop();
        proc.Refresh();
        // Process CPU per iteration (harness driver included; meaningful only without load).
        stats.Samples["cpu.msPerIter"] = new List<double> { (proc.TotalProcessorTime - cpu0).TotalMilliseconds / iterations };
        long alloc = AllocatedBytes() - alloc0;
        stats.Samples["cold.e2e.copy"] = new List<double> { cold.Samples["e2e.copy"][0] };
        stats.Samples["cold.m.Submitted"] = new List<double> { cold.Samples["m.Submitted"][0] };
        w.Engine.CloseEngine();

        var sb = new StringBuilder();
        sb.Append($"{{\"variant\":\"{variant}\",\"followers\":{followers},\"spinUs\":{spinUs},\"gapUs\":{gapUs},\"probe\":{(probe ? 1 : 0)},\"load\":{load},\"affinity\":\"{affinity:X}\",\"iterations\":{iterations},");
        sb.Append($"\"allocPerIter\":{alloc / iterations},\"gen0\":{GC.CollectionCount(0) - gc0},\"wallMs\":{wall.ElapsedMilliseconds},\"buckets\":{{");
        sb.Append(string.Join(",", stats.Samples.OrderBy(k => k.Key).Select(kv =>
        {
            var v = kv.Value.OrderBy(x => x).ToArray();
            double P(double q) => v[Math.Min(v.Length - 1, (int)(q * v.Length))];
            return $"\"{kv.Key}\":{{\"n\":{v.Length},\"p50\":{P(0.5):F3},\"p90\":{P(0.9):F3},\"mean\":" + v.Average().ToString("F3") + "}";
        })));
        sb.Append("}}");
        Console.WriteLine(sb.ToString());
        return 0;
    }

    static void Gap(int gapUs)
    {
        if (gapUs >= 5000) { Thread.Sleep(gapUs / 1000); return; }
        long end = Stopwatch.GetTimestamp() + gapUs * Stopwatch.Frequency / 1000000;
        while (Stopwatch.GetTimestamp() < end) { }
    }
}
