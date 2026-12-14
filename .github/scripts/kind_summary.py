#!/usr/bin/env python3
"""Passes and failures per test kind, read from xUnit's XML reports.

    python .github/scripts/kind_summary.py <report.xml>...

Each report is one test assembly's `-result-xml` report (xUnit v3's own runner). A test's kind is the value of its
`Kind` trait as the report records it, never a list of known kinds: a test with several shows them joined by `+`,
one with none shows `(no kind)`. The outcome is the report's `result`: Pass is passed, Fail failed, Skip and NotRun
skipped, anything else failed.

The table goes to stdout and, as Markdown, to the file `GITHUB_STEP_SUMMARY` names when it is set (appended, as
GitHub Actions expects). Exit 0 once the table is written; 1 when a report is missing or unreadable (the table of the
others is still written) or the reports hold no test. Standard library only.
"""
from __future__ import annotations

import os
import sys
import xml.etree.ElementTree as ET
from dataclasses import dataclass
from pathlib import Path

KIND_TRAIT = "Kind"
NO_KIND = "(no kind)"
OUTCOMES = {"pass": "passed", "fail": "failed", "skip": "skipped", "notrun": "skipped"}
TITLE = "Tests per kind"


@dataclass
class Count:
    passed: int = 0
    failed: int = 0
    skipped: int = 0


def read_report(path: Path) -> list[tuple[str, str]]:
    """(kind, outcome) for each test of one xUnit XML report."""
    with open(path, encoding="utf-8") as f:
        root = ET.parse(f).getroot()
    tests = []
    for test in root.iter("test"):
        kinds = sorted({t.get("value", "") for t in test.iter("trait") if t.get("name") == KIND_TRAIT})
        outcome = OUTCOMES.get((test.get("result") or "").lower(), "failed")
        tests.append(("+".join(kinds) or NO_KIND, outcome))
    return tests


def count(tests: list[tuple[str, str]]) -> dict[str, Count]:
    """Each kind's count, sorted by kind."""
    counts: dict[str, Count] = {}
    for kind, outcome in tests:
        c = counts.setdefault(kind, Count())
        setattr(c, outcome, getattr(c, outcome) + 1)
    return dict(sorted(counts.items()))


def total(counts: dict[str, Count]) -> Count:
    return Count(sum(c.passed for c in counts.values()), sum(c.failed for c in counts.values()),
                 sum(c.skipped for c in counts.values()))


def text_table(counts: dict[str, Count]) -> str:
    rows = [("kind", "passed", "failed", "skipped")]
    rows += [(k, str(c.passed), str(c.failed), str(c.skipped)) for k, c in counts.items()]
    t = total(counts)
    rows.append(("total", str(t.passed), str(t.failed), str(t.skipped)))
    width = max(len(r[0]) for r in rows)
    lines = [TITLE]
    lines += ["%-*s  %6s  %6s  %7s" % (width, *r) for r in rows]
    return "\n".join(lines) + "\n"


def markdown_cell(text: str) -> str:
    return text.replace("\\", "\\\\").replace("|", "\\|")


def markdown_table(counts: dict[str, Count]) -> str:
    lines = ["### " + TITLE, "", "| Kind | Passed | Failed | Skipped |", "| --- | ---: | ---: | ---: |"]
    lines += ["| %s | %d | %d | %d |" % (markdown_cell(k), c.passed, c.failed, c.skipped) for k, c in counts.items()]
    t = total(counts)
    lines.append("| **Total** | %d | %d | %d |" % (t.passed, t.failed, t.skipped))
    return "\n".join(lines) + "\n\n"


def main(argv: list[str] | None = None) -> int:
    paths = sys.argv[1:] if argv is None else argv
    if not paths:
        print("usage: python .github/scripts/kind_summary.py <report.xml>...", file=sys.stderr)
        return 1
    tests, unread = [], []
    for p in paths:
        try:
            tests += read_report(Path(p))
        except (OSError, ET.ParseError) as e:
            unread.append("%s: %s" % (p, e))
    counts = count(tests)
    sys.stdout.write(text_table(counts))
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as f:
            f.write(markdown_table(counts))
    for u in unread:
        print("kind_summary: cannot read the report %s" % u, file=sys.stderr)
    if not tests:
        print("kind_summary: the reports hold no test", file=sys.stderr)
    return 1 if unread or not tests else 0


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", errors="backslashreplace")
    sys.exit(main())
