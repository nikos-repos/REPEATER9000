# copier performance

this page records how the copier got faster on the `perf-hillclimb` branch without changing what it does. across 12 trading scenarios, every account call, order event, final order, position and trace line matches the original, `4f80940`. the work landed in two commits, `3ac89a2` and `9130567`; the harness that checks behavior and measures speed is in `tools/bench` (`16d2dce`).

latency on this page is the time from ninjatrader raising the master's order event to the moment the last follower's `Submit`, `Change` or `Cancel` call completes. all numbers come from simulated accounts on .net framework 4.8, ninjatrader's runtime: ninjatrader's own account code is obfuscated, so its real call cost is unknown.

## result

| 20 followers | before (`4f80940`) | after (`9130567`) | speedup |
|---|---|---|---|
| first trade of the session | 8,990 µs | 183 µs | 49× |
| copy, each account call taking 20 µs | 3,175 µs | 98 µs | 32× |
| copy after an idle market | 111.7 µs | 65.9 µs | 1.7× |
| order change (stop or target moved) | 94.6 µs | 53.5 µs | 1.8× |
| copy on a busy machine | 92.7 µs | 47.5 µs | 2.0× |
| copier cpu per test iteration | 6.0 ms | 0.8 ms | 7.5× |

![time until the last follower's order call, 20 followers, original vs round 1 vs round 2](performance/results.svg)

the gain grows with the number of followers. with one follower a copy takes about the same 27 µs before and after; the fixed costs that were removed were paid once per follower.

![copy latency by follower count, original vs round 1 vs round 2](performance/followers.svg)

cancels are unchanged on purpose: they still run inline on ninjatrader's event thread, one follower at a time, exactly as in the original (6.1 µs for 20 followers with instant calls, 410 µs with 20 µs calls).

## where the time went

| cost, 20 followers | original | after round 2 |
|---|---|---|
| time that 20 µs account calls add to a copy | 3,063 µs: the global lock queues them | 32 µs: they overlap |
| compiling the copier and starting workers on the first trade | ~8,880 µs | ~117 µs |
| ninjatrader's event thread per new master order | 80.8 µs | 46.6 µs |
| copier cpu per test iteration | 6.0 ms (10.9 ms after round 1) | 0.8 ms |

before, every follower's `Submit`, `Change` and `Cancel` ran under one lock shared by all accounts, so 20 followers queued behind each other, and the first trade compiled the copier's code and created its 20 worker threads on ninjatrader's event thread. after round 1, the biggest remaining cost was waking parked workers: with 20 followers, the event thread spent most of a copy in 20 back-to-back wake calls.

## what changed, in four ideas

### 1. stop serializing followers (`3ac89a2`)

- the global `_submissionGate` became one gate per follower account (`SubmitQueue.SubmitGate`). calls to the same account stay serialized; calls to different accounts overlap.
- shutdown keeps the old cutoff: `DisposeUnderGates` holds every account gate at once while it sets `_isDisposed`, and every account call re-checks `_isDisposed` under its gate.

```mermaid
flowchart TB
  subgraph before["before: one lock for every follower"]
    direction LR
    a1["master order event"] --> a2["20 follower workers wake"] --> a3["each waits for the one global lock,<br/>then calls Submit"] --> a4["last follower: 3,175 µs<br/>with 20 µs calls"]
  end
  subgraph after["after: one lock per follower account"]
    direction LR
    b1["master order event"] --> b2["20 follower workers wake"] --> b3["each calls Submit under<br/>its own account's lock"] --> b4["last follower: 125 µs<br/>with 20 µs calls"]
  end
  before ~~~ after
```

### 2. wake workers cheaply (`9130567`)

- workers no longer wait on `ManualResetEventSlim`. it spins before it blocks and blocks and wakes through a lock and `Monitor.Wait`/`Pulse`. a worker that runs dry now announces `Parked` with a full fence, re-checks its queue, and waits on an `AutoResetEvent`. a post pays for a kernel wake only when the worker is actually parked (`SubmitQueue.Post`, `SubmitQueue.Take`).
- one order event that needs several followers queues all of their requests first, then wakes them through a `WorkBatch`: the event thread rings workers in order, and every worker it wakes rings the ones nobody has rung yet before doing its own work. the event thread's share of waking 20 workers fell to about 30 µs.

```mermaid
flowchart TD
  e["master order event on ninjatrader's event thread"] --> p["pass 1: register a link per follower"]
  p --> q["queue every follower's request, wake nobody yet"]
  q --> r["event thread rings parked workers in order"]
  r --> h["each woken worker first rings workers<br/>nobody has rung yet"]
  h --> s["then creates and submits its follower order"]
```

waking parked workers, measured on their own (`tools/bench/run.sh wake`, 2 ms idle before each wake, median of 280 rounds):

| primitive | 5 workers: event thread / last awake | 20 workers: event thread / last awake | 20 workers, last awake p90 |
|---|---|---|---|
| `ManualResetEventSlim` (round 1) | 17.6 / 34.0 µs | 64.0 / 73.4 µs | 184.4 µs |
| `AutoResetEvent` (round 2) | 15.5 / 23.3 µs | 49.2 / 57.4 µs | 79.0 µs |
| `WaitOnAddress` (tried) | 14.8 / 24.7 µs | 47.7 / 54.3 µs | 65.6 µs |

### 3. compile before the first trade (`3ac89a2`, `9130567`)

- worker threads start when their route is built, not on the first copy (`3ac89a2`).
- a background warm-up, `PrepareEventPath`, compiles the window class, its nested types and the generic collections it holds (`3ac89a2`). round 2 extends it to the collections' internal node and segment types, the default comparers of struct keys (built by reflection on first use: about 110 µs of the first copy) and the first `DateTime.UtcNow` call (about 8 µs) (`9130567`).
- the first trade of a session went from 8,990 µs to 297 µs in round 1 and 183 µs in round 2.

### 4. do less per follower (`3ac89a2`, `9130567`)

- links are keyed by a `LinkKey` struct instead of a `"id|follower"` string, and deduplicated with one `TryAdd` (`3ac89a2`, `9130567`).
- each follower route caches its `follower|instrument` scope key, and each link carries it, so active-entry counting builds no strings and captures no closures (`3ac89a2`, `9130567`).
- each link reuses one sync request, and a link is its own lock (`3ac89a2`, `9130567`).
- latency-probe rows are formatted on the thread pool, not on the event thread (`3ac89a2`).
- pass 1 of a 20-follower copy fell from about 16 µs to about 12 µs after an idle market.

## every commit

measured together in one interleaved run (5 runs of each revision, 60 iterations per run, 20 followers, 20 ms idle before each timed event).

| # | commit | change | copy µs | change µs | copy, 20 µs calls, µs | first trade µs | cpu ms/iter |
|---|---|---|---|---|---|---|---|
| 0 | `4f80940` | baseline | 111.7 | 94.6 | 3,175 | 8,990 | 6.0 |
| 1 | `3ac89a2` | perf(copier): serialize submits per account and warm the event path | 95.3 | 81.8 | 125.5 | 297.2 | 10.9 |
| 2 | `9130567` | perf(copier): park idle workers and fan out wake-ups | 65.9 | 53.5 | 97.9 | 183.1 | 0.8 |
| 3 | `16d2dce` | test(bench): add parity and speed harness for the copier | — | — | — | — | — |
| 4 | `0dcada7` | docs(copier): correct the ManualResetEventSlim comment | — | — | — | — | — |
| 5 | `37babc9` | fix(bench): give each Windows run a private folder | — | — | — | — | — |

round 1 raised cpu, most likely because all 20 workers now finished at the same moment and each spun in `ManualResetEventSlim` before blocking, where before most of them waited on the global lock. round 2 removed the spin.

other configurations of the same run:

| scenario | `4f80940` | `3ac89a2` | `9130567` |
|---|---|---|---|
| 1 follower, copy | 28.6 µs | 29.8 µs | 26.6 µs |
| 5 followers, copy | 51.1 µs | 47.0 µs | 41.7 µs |
| 20 followers, copy on a busy machine | 92.7 µs | 76.2 µs | 47.5 µs |
| 20 followers, copy with events 0.5 ms apart | 44.6 µs | 41.2 µs | 25.4 µs |
| 20 followers, copy with the latency probe on | 104.6 µs | 95.7 µs | 68.3 µs |

## how behavior stayed identical

- **parity scenarios.** `tools/bench` runs 12 scenarios against the original and the candidate: an atm long with stop moves and a target fill, a limit entry changed and cancelled, a short entry with an mit bracket, a rejected follower, a rejected master stop-limit, two leaders with a duplicate follower, unmapped exits after a restart, copying disabled then enabled, copying toggled mid-trade, a scale-out with two brackets, shutdown mid-trade, and the latency probe.
- **what is compared.** every `CreateOrder`, `Submit`, `Change` and `Cancel` call with its order shape, every delivered order event, the final orders, positions and event subscribers, the sizes of the copier's internal maps (leaks), status messages, trace lines and the latency-probe csv rows. orders are labeled by step and shape, never by which worker got there first, so runs are deterministic; the baseline runs twice per scenario to prove it.
- **runtimes and timings.** both commits match the original on .net 8 and on .net framework 4.8, with instant account calls and with every call taking 30 µs, which overlaps worker threads the way a slow broker would.
- **ninjatrader compile.** the full file, ui included, compiles against the installed `NinjaTrader.Core.dll` and `NinjaTrader.Gui.dll` as c# 5 and c# 8 with no warnings.
- **what the speedups rely on:**

| assumption | where | what it promises |
|---|---|---|
| ninjatrader accepts concurrent calls on different accounts | `SubmitQueue.SubmitGate` | calls to one account stay serialized; shutdown fences every gate before `_isDisposed` |
| no lost wake-ups | `SubmitQueue.Take`, `SubmitQueue.Post` | a worker publishes `Parked` with a full fence and re-checks its queue; a post wakes every parked worker it fed |
| batches always wake what they queued | `WorkBatch`, `CopyLeaderOrderToFollowers` | storage is reserved before any link or target changes; `Wake` runs in a `finally` |
| warm-up has no side effects | `PrepareEventPath` | it only compiles methods, runs class constructors and builds default comparers; any failure is traced and ignored |

- **review fixes.** an independent concurrency review read every round. what it caught changed the code:

| finding | outcome |
|---|---|
| a copy could still reach a follower removed mid-event | routes are looked up at each decision, as in the original |
| a live scan of follower oco ids could drop the master's fill memory | the original locked snapshot is kept |
| shutdown could discard an in-flight fill seen by the probe | all account gates are held together while `_isDisposed` is set |
| a worker could miss its stop signal or be left without a thread | completion is re-checked after every reset; failed thread starts roll back |
| parallel cancels could reorder one account's cancels or cancel twice | reverted: cancels are the original code |
| batched probe writes could lose rows | reverted: one write per row, as before |
| counter-based oco ids weakened uniqueness across copier instances | reverted: a new guid per mapping |
| a struct oco key changed matching for oco ids that contain the key separator | reverted: the original string key |
| an allocation failure could leave a target changed with no sync queued | hand-off storage is reserved before anything changes |

## how it was measured

- **harness.** `tools/bench/extract.py` cuts the copier out of `REPEATER9000.cs` and compiles it, unmodified, against simulated ninjatrader accounts (`tools/bench/Engine/Stubs.cs`). since the module split, that is the wpf-free `Copier` region, driven by `HarnessAdapter.template` in place of the window. older revisions such as `4f80940` keep the engine inside the window class: the harness takes its order-handling regions and replaces the window, dialogs and settings files with stubs (`HarnessPartial.template`).
- **runtime.** .net framework 4.8 on a 24-thread windows host, started from wsl, with tiered compilation off to match .net framework's jit. the harness compiles its own code ahead of time so first-trade numbers measure only the copier.
- **iterations.** each iteration copies a limit entry, changes it and cancels it, timing each step, then runs an atm round trip: a market entry, a bracket, a stop move and a target fill with its oco cancel.
- **scenarios.** 1, 5 or 20 followers; account calls instant or busy-waiting 20 µs; 20 ms of idle before each timed event, so every worker is parked, or 0.5 ms; 16 normal-priority threads spinning on the side for the busy machine; the latency probe on or off.
- **paired runs.** the revisions alternate run by run, 5 runs each, 20 warm-up iterations and then 60 measured iterations per run. tables report the median of the per-run medians. the first trade is measured once per run after the window has been open for a second.
- **reproduce:**

```bash
tools/bench/run.sh parity                  # behavior vs 4f80940 on .net 8
tools/bench/run.sh winparity 30            # .net framework 4.8, 30 µs account calls
BASE=git:4f80940 ALT1=git:3ac89a2 tools/bench/run.sh build
VARIANTS=Baseline,Alt1,Candidate python3 tools/bench/compare.py 5 60 \
  1:0:20000 5:0:20000 20:0:20000 20:20:20000 20:0:20000:0:16 20:0:500 20:0:20000:1 > tools/bench/results.md
python3 tools/bench/charts.py tools/bench/results.md docs/performance
tools/bench/run.sh wake                    # the wake-primitive table above
```

## what is left

| cost, 20 followers | size | why it stays |
|---|---|---|
| cancels, one follower at a time | 410 µs with 20 µs account calls | parallel cancels measured 104 µs but reordered one account's cancels and could double-cancel against the exit sweep; it needs a redesign of the cancel flow, not a patch |
| waking parked workers | ~13 µs for the first, ~2.5 µs of event-thread time per extra worker | kernel scheduling; spinning instead keeps cores busy and was slower under load |
| first trade of the session | 183 µs, 117 µs above a warm copy | first-time paths inside .net and ninjatrader that can only be warmed by placing orders |
| ninjatrader's own `Submit`, `Change` and `Cancel` | unknown | the assembly is obfuscated; every number here uses simulated accounts |

with the latency probe on, handling a follower fill took 30.2 µs on the event thread against 23.1 µs in the original (35.6 µs in round 1). the probe's code is round 1's, which formats rows on the thread pool; the probe is a diagnostic and is off by default.

tried and not kept:

- spinning 50 µs before parking (copy +51% on a busy machine) or 500 µs (about 7× slower on a busy machine);
- `WaitOnAddress` instead of `AutoResetEvent` (8% faster after idle, 17% slower with events 0.5 ms apart, and it needs a native call);
- raising worker thread priority (no gain);
- starting to wake workers before pass 1 (3× slower on a busy machine);
- batched probe writes, counter-based oco ids and a struct oco key (each changed behavior in an edge case).

before live capital, run the readme's `Sim101` checklist with several followers, an atm bracket, a stop move and the oco cancel, once on an idle machine and once with charts and market replay running.
