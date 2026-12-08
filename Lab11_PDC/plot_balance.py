"""Lab 11 - Task 4: plot the per-worker completion time of each version.

Reads one or more result files written by the Mandelbrot program, for example
    dotnet run --no-build -c Release -- 4 | Out-File -Encoding ascii result4.txt
and draws one bar chart per version (static, dynamic, ...): the finish time of every
worker, with the tallest bar (the one that decides the wall time) highlighted.

Usage:  python plot_balance.py result4.txt -o balance4.png
        python plot_balance.py result4.txt result8.txt -o both.png
"""
import argparse
import re
import sys

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt

WORKER = re.compile(r"^\[(?P<version>[\w-]+)\]\s+worker\s+(?P<id>\d+):\s+units=\s*(?P<units>\d+)\s+rows=\s*(?P<rows>\d+)\s+finish=\s*(?P<finish>[\d.]+)\s*ms")
SUMMARY = re.compile(r"^(?P<version>[\w-]+)\s+wall=\s*(?P<wall>[\d.]+)\s*ms\s+imbalance=\s*(?P<imb>[\d.]+).*?efficiency=\s*(?P<eff>[\d.]+)")
HEADER = re.compile(r"threads=(?P<threads>\d+)")


def read_results(path):
    """Return [(label, workers, summary)] for every version found in the file."""
    versions, summaries, threads = {}, {}, "?"
    with open(path, encoding="utf-8-sig", errors="replace") as f:
        for line in f:
            line = line.strip()
            if m := HEADER.search(line):
                threads = m["threads"]
            if m := WORKER.match(line):
                versions.setdefault(m["version"], []).append(
                    (int(m["id"]), int(m["units"]), int(m["rows"]), float(m["finish"])))
            elif m := SUMMARY.match(line):
                summaries[m["version"]] = (float(m["wall"]), float(m["imb"]), float(m["eff"]))
    if not versions:
        sys.exit(f"{path}: no 'worker' lines found (was the file saved as UTF-16? use Out-File -Encoding ascii)")
    return [(f"{name} ({threads} workers)", sorted(rows), summaries.get(name)) for name, rows in versions.items()]


def main():
    parser = argparse.ArgumentParser(description="Plot per-worker finish times")
    parser.add_argument("files", nargs="+")
    parser.add_argument("-o", "--output", default="balance.png")
    args = parser.parse_args()

    panels = [panel for path in args.files for panel in read_results(path)]
    top = max(w[3] for _, workers, _ in panels for w in workers) * 1.18

    fig, axes = plt.subplots(1, len(panels), figsize=(4.6 * len(panels), 4.2), dpi=150, squeeze=False)
    for ax, (label, workers, summary) in zip(axes[0], panels):
        ids = [w[0] for w in workers]
        finish = [w[3] for w in workers]
        slowest = max(finish)
        colors = ["#C0504D" if f == slowest else "#4F81BD" for f in finish]
        bars = ax.bar(ids, finish, color=colors)
        for bar, w in zip(bars, workers):
            ax.annotate(f"{w[3]:.0f} ms\n{w[2]} rows", (bar.get_x() + bar.get_width() / 2, bar.get_height()),
                        textcoords="offset points", xytext=(0, 3), ha="center", fontsize=7)
        title = label
        if summary:
            title += f"\nwall {summary[0]:.0f} ms, imbalance {summary[1]:.2f}, efficiency {summary[2]:.0f} %"
        ax.set_title(title, fontsize=9)
        ax.set_xlabel("worker")
        ax.set_ylabel("finish time (ms)")
        ax.set_xticks(ids)
        ax.set_ylim(0, top)
        ax.grid(axis="y", alpha=0.3)
    fig.suptitle("Per-worker completion time (red = slowest worker, which decides the wall time)", fontsize=10)
    fig.tight_layout()
    fig.savefig(args.output)
    print(f"wrote {args.output}")


if __name__ == "__main__":
    main()
