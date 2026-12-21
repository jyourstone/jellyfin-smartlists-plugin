#!/usr/bin/env python3
"""Print a per-area coverage table (markdown) for the plugin, for $GITHUB_STEP_SUMMARY.

Usage: coverage-summary.py <dir>

Reads every coverage.cobertura.xml under <dir> (coverlet's "XPlat Code Coverage" output) and
aggregates per source file by unique line number: async state machines, lambdas and local
functions are reported as separate <class> elements of the same file, so summing per class
would count lines twice. Generated code under obj/ is left out. Informational only: there is
no threshold, and a missing or unreadable report prints a note and still exits 0.
"""
import sys
import xml.etree.ElementTree as ET
from collections import defaultdict
from pathlib import Path

PROJECT_DIR = "Jellyfin.Plugin.SmartLists/"


def source_path(filename):
    """Path relative to the plugin project; coverlet writes it relative or absolute."""
    path = filename.replace("\\", "/")
    return path.rsplit(PROJECT_DIR, 1)[-1]


def area(path):
    parts = path.split("/")
    if path == "Core/SmartList.cs":
        return path
    if parts[0] == "Core" and len(parts) > 2 and parts[1] in ("QueryEngine", "Orders"):
        return "Core/" + parts[1]
    if parts[0] == "Api" and len(parts) > 2 and parts[1] == "Controllers":
        return "Api/Controllers"
    if parts[0] == "Services":
        return "Services/" + parts[1] if len(parts) > 2 else "Services"
    if parts[0] == "Utilities":
        return "Utilities"
    return "Other"


def collect(reports):
    # Merged by max, not summed: the trx logger copies each report into its own TestResults
    # folder, so the same report is usually found twice.
    lines = defaultdict(dict)     # file -> {line number: hits}
    branches = defaultdict(dict)  # file -> {line number: (covered, total)}
    for report in reports:
        for cls in ET.parse(report).getroot().iter("class"):
            path = source_path(cls.get("filename", ""))
            if path.startswith("obj/") or "/obj/" in path:
                continue
            for line in cls.iter("line"):
                number, hits = int(line.get("number")), int(line.get("hits"))
                lines[path][number] = max(lines[path].get(number, 0), hits)
                condition = line.get("condition-coverage")  # e.g. "50% (1/2)"
                if condition:
                    covered, total = (int(x) for x in condition.split("(")[1].rstrip(")").split("/"))
                    old_covered, old_total = branches[path].get(number, (0, 0))
                    branches[path][number] = (max(old_covered, covered), max(old_total, total))
    return lines, branches


def percent(covered, total):
    return f"{100 * covered / total:.1f}%" if total else "n/a"


def table(lines, branches):
    # area -> [files, covered lines, total lines, covered branches, total branches]
    areas = defaultdict(lambda: [0, 0, 0, 0, 0])
    for path, hits in lines.items():
        row = areas[area(path)]
        row[0] += 1
        row[1] += sum(1 for h in hits.values() if h > 0)
        row[2] += len(hits)
        row[3] += sum(c for c, _ in branches[path].values())
        row[4] += sum(t for _, t in branches[path].values())

    out = [
        "### Test coverage",
        "",
        "| Area | Files | Lines covered | Line % | Branch % |",
        "|---|---:|---:|---:|---:|",
    ]
    total = [0, 0, 0, 0, 0]
    for name in sorted(areas, key=lambda a: (a == "Other", a)):
        files, lc, lt, bc, bt = areas[name]
        total = [x + y for x, y in zip(total, areas[name])]
        out.append(f"| {name} | {files} | {lc:,} / {lt:,} | {percent(lc, lt)} | {percent(bc, bt)} |")
    files, lc, lt, bc, bt = total
    out.append(f"| **Total** | {files} | {lc:,} / {lt:,} | **{percent(lc, lt)}** | **{percent(bc, bt)}** |")
    return "\n".join(out)


def main():
    root = Path(sys.argv[1] if len(sys.argv) > 1 else ".")
    reports = sorted(root.rglob("coverage.cobertura.xml")) if root.is_dir() else []
    if not reports:
        print(f"### Test coverage\n\n_No coverage report found under `{root}`._")
        return
    try:
        print(table(*collect(reports)))
    except (ET.ParseError, OSError, ValueError, IndexError) as error:
        print(f"### Test coverage\n\n_Could not read the coverage report: {error}_")


if __name__ == "__main__":
    main()
