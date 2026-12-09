"""A/B benchmark on the Windows host (.NET Framework 4.8), alternating variants.

usage: compare.py <rounds> <iterations> <followers:apiUs:gapUs[:probe[:load[:affinityHex]]]> [...]
env VARIANTS=Baseline,Candidate,Alt1 picks the variants (first one is the reference).
Assumes run.sh build already produced Bench/bin/Release/net48.
"""
import json
import os
import pathlib
import shutil
import statistics
import subprocess
import sys

# (label, bucket, stat). e2e latencies: p50 and p90; event-thread buckets mix order
# kinds, so they use the mean.
METRICS = [
    ("first copy of session: last follower (us)", "cold.e2e.copy", "p50"),
    ("first copy of session: event thread (us)", "cold.m.Submitted", "p50"),
    ("copy: last follower submitted p50 (us)", "e2e.copy", "p50"),
    ("copy: last follower submitted p90 (us)", "e2e.copy", "p90"),
    ("change: last follower changed p50 (us)", "e2e.change", "p50"),
    ("change: last follower changed p90 (us)", "e2e.change", "p90"),
    ("cancel: last follower cancelled p50 (us)", "e2e.cancel", "p50"),
    ("cancel: last follower cancelled p90 (us)", "e2e.cancel", "p90"),
    ("event thread: master Submitted (mean us)", "m.Submitted", "mean"),
    ("event thread: master Working (mean us)", "m.Working", "mean"),
    ("event thread: master Cancelled (mean us)", "m.Cancelled", "mean"),
    ("event thread: follower Filled (mean us)", "f.Filled", "mean"),
    ("event thread: follower Cancelled (mean us)", "f.Cancelled", "mean"),
    ("process CPU per iteration (ms)", "cpu.msPerIter", "p50"),
    ("alloc: master Submitted (B/event)", "alloc.m.Submitted", "mean"),
]

win_temp = subprocess.run(["cmd.exe", "/c", "echo %TEMP%"], capture_output=True, text=True,
                          cwd="/mnt/c").stdout.strip()
target = pathlib.Path(subprocess.run(["wslpath", win_temp], capture_output=True, text=True).stdout.strip()) / f"r9k-ab-{os.getpid()}"
shutil.rmtree(target, ignore_errors=True)
shutil.copytree(pathlib.Path(__file__).parent / "Bench/bin/Release/net48", target)

rounds, iterations = int(sys.argv[1]), sys.argv[2]
try:
    for config in sys.argv[3:]:
        parts = (config + ":0:0:0").split(":")
        followers, api, gap, probe, load, affinity = parts[:6]
        runs = {v: [] for v in os.environ.get("VARIANTS", "Baseline,Candidate").split(",")}
        for _ in range(rounds):
            for variant in runs:
                out = subprocess.run(["./Bench.exe", "bench", variant, followers, api, iterations, gap, probe, load, affinity],
                                     capture_output=True, text=True, cwd=target, check=True).stdout
                runs[variant].append(json.loads(out))
        where = []
        if load != "0": where.append(f"{load} busy background threads")
        if affinity != "0": where.append(f"affinity 0x{affinity}")
        print(f"\n### {followers} followers, API call {api} us, idle gap {gap} us, probe {'on' if probe == '1' else 'off'}"
              f"{', ' + ', '.join(where) if where else ''} ({rounds} alternating runs x {iterations} iterations, median of runs)")
        names = list(runs)
        ref = names[0]
        print("| metric | " + " | ".join(names) + " |")
        print("|---|" + "---:|" * len(names))
        rows = [(label, lambda r, b=bucket, s=stat: r["buckets"][b][s]) for label, bucket, stat in METRICS
                if bucket in runs[ref][0]["buckets"]]
        rows.append(("wall time, whole run (ms)", lambda r: r["wallMs"]))
        for label, get in rows:
            base = statistics.median(get(r) for r in runs[ref])
            cells = [f"{base:.1f}"]
            for v in names[1:]:
                c = statistics.median(get(r) for r in runs[v])
                cells.append(f"{c:.1f} ({(c - base) / base * 100 if base else 0:+.0f}%)")
            print(f"| {label} | " + " | ".join(cells) + " |", flush=True)
finally:
    shutil.rmtree(target, ignore_errors=True)
