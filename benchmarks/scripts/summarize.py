"""Turns a benchmarks/results/<database>/<run> folder into a Markdown summary (medians across rounds)."""

import json
import re
import statistics
import sys
from pathlib import Path

APPS = ["dotnet", "rust", "go", "php", "php-octane"]
LABELS = {
    "dotnet": "ASP.NET Core MVC",
    "rust": "Rust",
    "go": "Go",
    "php": "PHP (FrankenPHP)",
    "php-octane": "PHP (Octane)",
}
UNITS = {"B": 1 / 1024**2, "KiB": 1 / 1024, "MiB": 1, "GiB": 1024}


def mib(text):
    value, unit = re.match(r"([\d.]+)\s*([A-Za-z]+)", text.strip()).groups()
    return float(value) * UNITS[unit]


def stats_rows(path):
    rows = []
    for line in path.read_text().splitlines():
        parts = line.split()
        if len(parts) >= 2 and parts[0].endswith("%"):
            rows.append((float(parts[0].rstrip("%")), mib(parts[1])))
    return rows


def load(rounds, file, expected):
    out = []
    for r in rounds:
        d = json.loads((r / file).read_text())
        codes = d.get("statusCodeDistribution") or {}
        errors = sum((d.get("errorDistribution") or {}).values())
        ok = sum(v for k, v in codes.items() if k == expected)
        total = sum(codes.values()) + errors
        out.append(
            {
                "rps": d["summary"]["requestsPerSec"],
                "p50": d["latencyPercentiles"]["p50"] * 1000,
                "p99": d["latencyPercentiles"]["p99"] * 1000,
                "ok": ok / total if total else 0,
            }
        )
    return {k: statistics.median(x[k] for x in out) for k in out[0]}


def main(run):
    run = Path(run)
    print(f"# Chirper benchmark, {run.name}\n")
    print("```\n" + (run / "setup.txt").read_text().strip() + "\n```\n")

    data = {}
    for app in APPS:
        rounds = sorted((run / app).glob("round-*"))
        if not rounds:
            continue
        feed_stats = [stats_rows(r / "feed-stats.txt") for r in rounds]
        steady_stats = [stats_rows(r / "steady-stats.txt") for r in rounds]
        data[app] = {
            "api": load(rounds, "api-version.json", "200"),
            "feed": load(rounds, "feed.json", "200"),
            "post": load(rounds, "post.json", "302"),
            "cold": statistics.median(int((r / "cold-start-ms.txt").read_text()) for r in rounds),
            "idle": statistics.median(mib((r / "idle-memory.txt").read_text().split("/")[0]) for r in rounds),
            "peak": statistics.median(max(m for _, m in s) for s in feed_stats if s),
            "cpu": statistics.median(statistics.mean(c for c, _ in s) for s in steady_stats if s),
        }
        db_stats = [stats_rows(r / "feed-db-stats.txt") for r in rounds if (r / "feed-db-stats.txt").exists()]
        if db_stats:
            data[app]["db_cpu"] = statistics.median(statistics.mean(c for c, _ in s) for s in db_stats if s)

    for key, title in [
        ("api", "GET /api/version (JSON)"),
        ("feed", "GET /chirps (logged in, 50 chirps, full HTML page)"),
        ("post", "POST /chirps (logged in, insert and redirect)"),
    ]:
        print(f"## {title}\n")
        print("| App | Requests/s | p50 ms | p99 ms | Expected status |")
        print("|---|---:|---:|---:|---:|")
        for app, d in data.items():
            m = d[key]
            print(f"| {LABELS[app]} | {m['rps']:,.0f} | {m['p50']:.2f} | {m['p99']:.2f} | {m['ok']:.1%} |")
        print()

    print("## Resources\n")
    print("| App | Cold start ms | Idle MiB | Peak MiB under feed load | CPU % at 50 req/s on the feed |")
    print("|---|---:|---:|---:|---:|")
    for app, d in data.items():
        print(f"| {LABELS[app]} | {d['cold']:,.0f} | {d['idle']:.1f} | {d['peak']:.1f} | {d['cpu']:.1f} |")
    if any("db_cpu" in d for d in data.values()):
        print("\n| App | Postgres CPU % during the feed load test |")
        print("|---|---:|")
        for app, d in data.items():
            print(f"| {LABELS[app]} | {d.get('db_cpu', 0):.1f} |")
    print("\nCPU % is Docker's figure, where 100% is one full core (each container has two).")


if __name__ == "__main__":
    main(sys.argv[1])
