"""Tests of kind_summary.py: python -m unittest discover -s tools/ci/tests -t tools/ci"""
from __future__ import annotations

import contextlib
import io
import os
import tempfile
import unittest
from pathlib import Path
from unittest import mock

import kind_summary


def report(*tests: tuple[str, list[str]]) -> str:
    """An xUnit v3 XML report, shaped as -result-xml writes it, holding (result, kinds) for each test."""
    rows = []
    for n, (result, kinds) in enumerate(tests):
        traits = "".join('<trait name="Kind" value="%s" />' % k for k in kinds)
        rows.append('<test id="t%d" name="Sample.Tests.Test%d" result="%s" type="Sample.Tests" method="Test%d">'
                    '<traits>%s<trait name="Category" value="other" /></traits></test>' % (n, n, result, n, traits))
    return ('<assemblies schema-version="3"><assembly name="Sample.Tests.dll" test-framework="xUnit.net v3">'
            '<collection name="Sample">%s</collection></assembly></assemblies>' % "".join(rows))


class KindSummaryTests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.TemporaryDirectory()
        self.addCleanup(self.dir.cleanup)
        self.summary = Path(self.dir.name) / "summary.md"
        patch = mock.patch.dict(os.environ, {"GITHUB_STEP_SUMMARY": str(self.summary)})
        patch.start()
        self.addCleanup(patch.stop)

    def write(self, name: str, text: str) -> str:
        path = Path(self.dir.name) / name
        path.write_text(text, encoding="utf-8")
        return str(path)

    def run_main(self, *paths: str) -> tuple[int, str]:
        out = io.StringIO()
        with contextlib.redirect_stdout(out), contextlib.redirect_stderr(io.StringIO()):
            code = kind_summary.main(list(paths))
        return code, out.getvalue()

    def rows(self) -> dict[str, tuple[int, int, int]]:
        """The step summary's rows: kind to (passed, failed, skipped)."""
        rows = {}
        for line in self.summary.read_text(encoding="utf-8").splitlines():
            cells = [c.strip() for c in line.strip("|").split("|")]
            if len(cells) == 4 and cells[1].isdigit():
                rows[cells[0]] = tuple(int(c) for c in cells[1:])
        return rows

    def test_a_kind_no_list_names_gets_its_own_row(self):
        code, out = self.run_main(self.write("a.xml", report(("Pass", ["extra"]), ("Pass", ["unit"]))))
        self.assertEqual(code, 0)
        self.assertEqual(self.rows()["extra"], (1, 0, 0))
        self.assertIn("extra", out)

    def test_a_failed_test_is_counted_in_its_row(self):
        code, _ = self.run_main(self.write("a.xml", report(("Pass", ["unit"]), ("Fail", ["unit"]))))
        self.assertEqual(code, 0)
        self.assertEqual(self.rows()["unit"], (1, 1, 0))

    def test_reports_add_up_and_skips_are_counted(self):
        a = self.write("a.xml", report(("Pass", ["unit"]), ("Skip", ["unit"])))
        b = self.write("b.xml", report(("Pass", ["unit"]), ("NotRun", ["integration"]), ("Pass", ["integration"])))
        code, _ = self.run_main(a, b)
        self.assertEqual(code, 0)
        rows = self.rows()
        self.assertEqual(rows["unit"], (2, 0, 1))
        self.assertEqual(rows["integration"], (1, 0, 1))
        self.assertEqual(rows["**Total**"], (3, 0, 2))

    def test_a_test_without_one_kind_is_shown_as_such(self):
        self.run_main(self.write("a.xml", report(("Pass", []), ("Pass", ["unit", "anchor"]))))
        rows = self.rows()
        self.assertEqual(rows[kind_summary.NO_KIND], (1, 0, 0))
        self.assertEqual(rows["anchor+unit"], (1, 0, 0))

    def test_the_stdout_table_matches_the_summary(self):
        _, out = self.run_main(self.write("a.xml", report(("Pass", ["unit"]), ("Fail", ["property"]))))
        lines = out.splitlines()
        self.assertEqual(lines[0], kind_summary.TITLE)
        self.assertEqual(lines[2].split(), ["property", "0", "1", "0"])
        self.assertEqual(lines[3].split(), ["unit", "1", "0", "0"])
        self.assertEqual(lines[4].split(), ["total", "1", "1", "0"])

    def test_a_missing_report_fails_and_the_others_are_still_written(self):
        code, _ = self.run_main(self.write("a.xml", report(("Pass", ["unit"]))), str(Path(self.dir.name) / "none.xml"))
        self.assertEqual(code, 1)
        self.assertEqual(self.rows()["unit"], (1, 0, 0))

    def test_reports_with_no_test_fail(self):
        code, _ = self.run_main(self.write("a.xml", report()))
        self.assertEqual(code, 1)


if __name__ == "__main__":
    unittest.main()
