"""Draw the docs/performance charts from a compare.py results file.

usage: charts.py <results.md> <out dir>
The results must come from VARIANTS=Baseline,Alt1,Candidate (original, round 1,
round 2) with the configs 1:0:20000 5:0:20000 20:0:20000 20:20:20000
20:0:20000:0:16 20:0:500 20:0:20000:1.
"""
import math
import pathlib
import re
import sys

NAMES = ["original 4f80940", "round 1 3ac89a2", "round 2 9130567"]

STYLE = """<style>
  .bg { fill: #ffffff; } .fg { fill: #1f2328; } .muted { fill: #59636e; }
  .grid { stroke: #d1d9e0; } .axis { stroke: #59636e; }
  .v0 { fill: #818b98; } .v1 { fill: #0969da; } .v2 { fill: #1a7f37; }
  .l0 { stroke: #818b98; fill: none; } .l1 { stroke: #0969da; fill: none; } .l2 { stroke: #1a7f37; fill: none; }
  @media (prefers-color-scheme: dark) {
    .bg { fill: #0d1117; } .fg { fill: #e6edf3; } .muted { fill: #9198a1; }
    .grid { stroke: #30363d; } .axis { stroke: #9198a1; }
    .v0 { fill: #6e7681; } .v1 { fill: #4493f8; } .v2 { fill: #3fb950; }
    .l0 { stroke: #6e7681; } .l1 { stroke: #4493f8; } .l2 { stroke: #3fb950; }
  }
  text { font-family: -apple-system, "Segoe UI", Helvetica, Arial, sans-serif; }
</style>"""


def parse(path):
    data, key = {}, None
    for line in pathlib.Path(path).read_text().splitlines():
        m = re.match(r"### (\d+) followers, API call (\d+) us, idle gap (\d+) us, probe (on|off)"
                     r"(?:, (\d+) busy background threads)?", line)
        if m:
            key = (int(m[1]), int(m[2]), int(m[3]), m[4] == "on", int(m[5] or 0))
            data[key] = {}
        elif key and line.startswith("| ") and not line.startswith("| metric"):
            cells = [c.strip() for c in line.strip().strip("|").split("|")]
            data[key][cells[0]] = [float(c.split()[0]) for c in cells[1:4]]
    return data


def svg(width, height, title, desc, body):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {width} {height}" role="img" '
            f'aria-labelledby="t d"><title id="t">{title}</title><desc id="d">{desc}</desc>{STYLE}'
            f'<rect class="bg" width="{width}" height="{height}"/>{body}</svg>\n')


def text(x, y, s, cls="fg", size=12, anchor="start", weight=None):
    w = f' font-weight="{weight}"' if weight else ""
    return f'<text class="{cls}" x="{x:.1f}" y="{y:.1f}" font-size="{size}" text-anchor="{anchor}"{w}>{s}</text>'


def legend(x, y):
    out = ""
    for i, name in enumerate(NAMES):
        out += f'<rect class="v{i}" x="{x}" y="{y - 9}" width="12" height="12"/>' + text(x + 18, y + 1, name, "muted", 11)
        x += 170
    return out


def fmt(v):
    return f"{v:,.0f}" if v >= 1000 else f"{v:.1f}"


def results_chart(data):
    rows = [
        ("first trade of the session", (20, 0, 20000, False, 0), "first copy of session: last follower (us)"),
        ("copy, 20 µs account calls", (20, 20, 20000, False, 0), "copy: last follower submitted p50 (us)"),
        ("copy after idle", (20, 0, 20000, False, 0), "copy: last follower submitted p50 (us)"),
        ("order change after idle", (20, 0, 20000, False, 0), "change: last follower changed p50 (us)"),
        ("copy, busy machine", (20, 0, 20000, False, 16), "copy: last follower submitted p50 (us)"),
        ("copy, latency probe on", (20, 0, 20000, True, 0), "copy: last follower submitted p50 (us)"),
        ("copy, events 0.5 ms apart", (20, 0, 500, False, 0), "copy: last follower submitted p50 (us)"),
    ]
    x0, x1, top, row_h, bar_h = 250, 860, 100, 64, 15
    height = top + len(rows) * row_h + 44
    lo, hi = 1, 4  # log10 of 10 us .. 10,000 us

    def x(v):
        return x0 + (math.log10(v) - lo) / (hi - lo) * (x1 - x0)

    body = text(24, 32, "20 followers: time until the last follower's order call", size=18, weight="600")
    body += text(24, 52, "median µs, log scale; .NET Framework 4.8, simulated accounts, 5 alternating runs × 60 iterations", "muted")
    body += legend(24, 78)
    axis_y = top + len(rows) * row_h
    for exp in range(lo, hi + 1):
        gx = x(10 ** exp)
        body += f'<line class="grid" x1="{gx:.1f}" x2="{gx:.1f}" y1="{top - 6}" y2="{axis_y}" stroke-width="1"/>'
        body += text(gx, axis_y + 18, f"{10 ** exp:,} µs", "muted", 11, "middle")
    for r, (label, key, metric) in enumerate(rows):
        y = top + r * row_h
        body += text(x0 - 12, y + 1.5 * bar_h + 6, label, "fg", 12, "end")
        for i, v in enumerate(data[key][metric]):
            by = y + i * (bar_h + 2)
            body += (f'<rect class="v{i}" x="{x0}" y="{by}" width="{x(v) - x0:.1f}" height="{bar_h}">'
                     f'<title>{label} · {NAMES[i]} · {fmt(v)} µs</title></rect>')
            body += text(x(v) + 6, by + bar_h - 3, fmt(v), "muted", 11)
    body += f'<line class="axis" x1="{x0}" x2="{x1}" y1="{axis_y}" y2="{axis_y}" stroke-width="1"/>'
    desc = "; ".join(f"{label}: " + ", ".join(f"{NAMES[i]} {fmt(v)} µs" for i, v in enumerate(data[key][metric]))
                     for label, key, metric in rows)
    return svg(960, height, "20 followers: time until the last follower's order call, before and after", desc, body)


def followers_chart(data):
    counts = [1, 5, 20]
    metric = "copy: last follower submitted p50 (us)"
    series = [[data[(n, 0, 20000, False, 0)][metric][i] for n in counts] for i in range(3)]
    x0, x1, y0, y1, ymax = 80, 860, 360, 100, 120.0

    def x(n):
        return x0 + (n - 1) / 19 * (x1 - x0)

    def y(v):
        return y0 - v / ymax * (y0 - y1)

    body = text(24, 32, "copy after idle: time until the last follower's Submit", size=18, weight="600")
    body += text(24, 52, "median µs by follower count; .NET Framework 4.8, simulated accounts, 20 ms idle before each copy", "muted")
    body += legend(24, 78)
    for v in range(0, 121, 20):
        body += f'<line class="grid" x1="{x0}" x2="{x1}" y1="{y(v):.1f}" y2="{y(v):.1f}" stroke-width="1"/>'
        body += text(x0 - 8, y(v) + 4, str(v), "muted", 11, "end")
    for n in counts:
        body += text(x(n), y0 + 18, f"{n} follower{'s' if n > 1 else ''}", "muted", 11, "middle")
    for i, values in enumerate(series):
        points = " ".join(f"{x(n):.1f},{y(v):.1f}" for n, v in zip(counts, values))
        body += f'<polyline class="l{i}" stroke-width="2.5" points="{points}"/>'
        for n, v in zip(counts, values):
            body += (f'<circle class="v{i}" cx="{x(n):.1f}" cy="{y(v):.1f}" r="4">'
                     f'<title>{NAMES[i]} · {n} follower{"s" if n > 1 else ""} · {fmt(v)} µs</title></circle>')
        body += text(x(20) + 10, y(values[-1]) + 4, f"{fmt(values[-1])} µs", "fg", 12, weight="600")
    body += f'<line class="axis" x1="{x0}" x2="{x1}" y1="{y0}" y2="{y0}" stroke-width="1"/>'
    desc = "; ".join(f"{NAMES[i]}: " + ", ".join(f"{n} follower{'s' if n > 1 else ''} {fmt(v)} µs" for n, v in zip(counts, values))
                     for i, values in enumerate(series))
    return svg(960, 400, "copy after idle, time until the last follower's Submit, by follower count", desc, body)


def main():
    data = parse(sys.argv[1])
    out = pathlib.Path(sys.argv[2])
    out.mkdir(parents=True, exist_ok=True)
    (out / "results.svg").write_text(results_chart(data))
    (out / "followers.svg").write_text(followers_chart(data))


main()
