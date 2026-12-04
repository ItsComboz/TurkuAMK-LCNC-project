"""Summarize measured frame clocks; keep GPU modes/resolutions separate."""
import argparse
import html
import json
from pathlib import Path

parser = argparse.ArgumentParser()
parser.add_argument("--run", action="append", required=True, help="Label=directory of native benchmark JSON reports")
parser.add_argument("--output", type=Path, required=True)
args = parser.parse_args()
results = []
for run in args.run:
    label, directory = run.split("=", 1)
    for path in sorted(Path(directory).glob("*.json")):
        value = json.loads(path.read_text(encoding="utf-8-sig"))
        if "frameMs" not in value:
            continue
        results.append({"run": label, "peer": value["peer"], "scenario": value["scenario"],
                        "cpu": value["cpu"], "gpu": value["gpu"], "unity": value["unity"],
                        "width": value.get("width"), "height": value.get("height"),
                        "gpuMode": value.get("gpuMode", "synchronous 1px GPU readback per frame (stress)"),
                        "gpuBacklogFrames": value.get("gpuBacklogFrames"),
                        "targetFrameRate": value.get("targetFrameRate", -1),
                        "enemies": value["enemies"], "frames": value["frames"], "duration": value["duration"],
                        "averageFps": 1000 / value["frameMs"]["mean"], "frameMs": value["frameMs"],
                        "hitRoundTripMs": value["hitRoundTripMs"], "hitTimeouts": value["hitTimeouts"],
                        "gcBytesPerFrame": value["gcBytes"],
                        "replicaBrainViolations": value.get("replicaBrainViolations"),
                        "bossAirborneFrames": value.get("bossAirborneFrames", 0),
                        "bossEngagedFrames": value.get("bossEngagedFrames", 0),
                        "sourceReport": path.name})
report = {"frameBudgetMs": 1000 / 60, "seed": 481516,
          "method": "Two native Windows Development players on one computer, live AI, 25 seconds per scenario. Real WebRTC. Owner-confirmed P2 damage. Explicit offscreen camera/UI rendering.",
          "limits": ["One integrated-GPU computer; not a guarantee for all devices or networks.",
                     "Compare synchronous GPU stress runs with each other. Asynchronous runs and different resolutions are separate validation workloads.",
                     "GC includes the measurement harness. Render/readback includes CPU, driver and GPU synchronization; it is not an isolated GPU timer.",
                     "Frame percentiles use a monotonic wall clock. Sparse/internal profiler counters are deliberately excluded from this summary.",
                     "Windows scheduling, background applications and two peers sharing one GPU affect tail latency."],
          "results": results}
args.output.mkdir(parents=True, exist_ok=True)
(args.output / "PerformanceReport.json").write_text(json.dumps(report, indent=2, ensure_ascii=False), encoding="utf-8")
rows = []
for r in results:
    frame = r["frameMs"]
    shade = "good" if frame["p99"] <= 16.667 else "warn" if frame["p99"] <= 25 else "bad"
    hit = r["hitRoundTripMs"]
    rows.append(f'<tr><td>{html.escape(r["run"])}</td><td>{html.escape(r["scenario"])}</td><td>{r["peer"]}</td>'
                f'<td>{r["width"]} × {r["height"]}</td><td>{r["averageFps"]:.1f}</td>'
                f'<td>{frame["p50"]:.2f}</td><td>{frame["p90"]:.2f}</td><td class="{shade}">{frame["p99"]:.2f}</td>'
                f'<td>{hit["p99"]:.1f} ({hit["count"]} hits)</td><td>{r["replicaBrainViolations"]}</td>'
                f'<td>{html.escape(r["gpuMode"])}</td></tr>')
page = '''<!doctype html><meta charset="utf-8"><title>Horsing Around — performance measurements</title>
<style>body{font:15px system-ui;margin:32px;background:#171c20;color:#e8e8e8}table{border-collapse:collapse;width:100%;font-variant-numeric:tabular-nums}th,td{padding:10px;border-bottom:1px solid #41464a;text-align:left}th{position:sticky;top:0;background:#252d32}.good{color:#8edb91}.warn{color:#ffe49a}.bad{color:#ff9797}p{max-width:1000px;line-height:1.55}small{color:#adb8bf}</style>
<h1>Horsing Around: co-op frame times</h1><p>60 fps budget: <b>16.67 ms</b>. Two native peers on one computer, live Stage1 AI, fixed seed 481516, 25 seconds per scenario. Frame clocks, damage confirmation and replica authority are measured separately. No disabled-AI shortcut on the host.</p>
<table><thead><tr><th>Run</th><th>Scenario</th><th>Peer</th><th>Render size</th><th>Mean fps</th><th>p50 ms</th><th>p90 ms</th><th>p99 ms</th><th>Hit p99 ms</th><th>Replica AI violations</th><th>GPU workload</th></tr></thead><tbody>'''+"\n".join(rows)+'''</tbody></table><h2>Limits</h2>'''
page += "".join(f"<p>{html.escape(note)}</p>" for note in report["limits"])
if results:
    page += f'<small>{html.escape(results[0]["cpu"])} · {html.escape(results[0]["gpu"])} · Unity {html.escape(results[0]["unity"])}</small>'
(args.output / "PerformanceReport.html").write_text(page, encoding="utf-8")
print(f"Wrote {len(results)} scenario/peer results to {args.output}")
