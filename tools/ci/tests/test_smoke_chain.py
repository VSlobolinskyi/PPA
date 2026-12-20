"""Tests of smoke-test.sh against a local stub server, run by CI with python3 -m unittest discover -s tools/ci/tests
-t tools/ci.

The stub answers each route from a fixed JSON in the shapes the API answers (camelCase), logs every path asked, and
answers any other path 404 as a problem document. Every test is skipped where bash, curl or jq is not found.
"""
from __future__ import annotations

import http.server
import json
import os
import shutil
import subprocess
import tempfile
import threading
import unittest
from pathlib import Path

SCRIPT = Path(__file__).parent.parent / "smoke-test.sh"
MISSING = [tool for tool in ("bash", "curl", "jq") if shutil.which(tool) is None]
# The first bash on PATH, run by its full path, since a bare "bash" makes Windows search its system folder before PATH.
# Where that first bash is itself in the Windows system folder, it is WSL's launcher: it runs the script, if at all, in
# a Linux distribution, not with this PATH's curl and jq (with no distribution it fails at once), so the tests skip.
# Where SystemRoot is unset (Linux, macOS, the CI's Ubuntu runner), no bash is refused.
BASH = shutil.which("bash")


def in_windows_system_folder(path: str | None) -> bool:
    root = os.environ.get("SystemRoot")
    if not path or not root:
        return False
    folder = os.path.join(os.path.normpath(root), "").casefold()
    return os.path.normpath(path).casefold().startswith(folder)


if MISSING:
    SKIP_REASON = "smoke-test.sh needs bash, curl and jq; not found: " + ", ".join(MISSING)
elif in_windows_system_folder(BASH):
    SKIP_REASON = (f"the first bash on PATH, {BASH}, is WSL's launcher in the Windows system folder, "
                   "not a bash that runs smoke-test.sh")
else:
    SKIP_REASON = ""

# A string in every failing answer's body: the script's output must never hold it.
BODY_MARK = "stub-body-not-for-the-log"

MONTH = "2026-11"
CUSTOMER = "0b5e7c1a-3f0d-4e2a-9c61-2d7f4b8a1e01"
SUPERSEDED = "6a1d2e3f-4b5c-4d6e-8f70-819203a4b5c1"
ISSUED = "7b2e3f40-5c6d-4e7f-8091-a2b3c4d5e6f2"
DRAFT = "8c3f4051-6d7e-4f80-91a2-b3c4d5e6f703"
FIRST_RUN = "9d405162-7e8f-4091-a2b3-c4d5e6f70814"
CORRECTION_RUN = "ae516273-8f90-41a2-b3c4-d5e6f7081925"

CUSTOMERS = "/t/tenant-a/customers"
LIST = f"/t/tenant-a/customers/{CUSTOMER}/invoices?month={MONTH}"


def invoice_path(invoice_id: str) -> str:
    return f"/t/tenant-a/invoices/{invoice_id}"


def run_path(run_id: str) -> str:
    return f"/t/tenant-a/runs/{run_id}"


def list_item(invoice_id: str, number: str, status: str, corrects: str | None, run_id: str) -> dict:
    """One invoice as the customer's month list answers it."""
    return {"id": invoice_id, "number": number, "status": status,
            "issueDate": None if status == "draft" else "2026-12-01", "correctsInvoiceId": corrects,
            "settlementRunId": run_id, "createdAtUtc": "2026-12-01T00:00:00Z", "totalYen": 123456}


def invoice(invoice_id: str, status: str, corrects: str | None, run_id: str) -> dict:
    """An invoice as its route answers it, with one line and one tax line."""
    return {"id": invoice_id, "number": "A-2026-11-0002", "status": status,
            "issueDate": None if status == "draft" else "2026-12-01",
            "approval": None if status == "draft" else {"approvedBy": "Sample Approver",
                                                        "approvedAtUtc": "2026-11-30T16:00:00Z"},
            "correctsInvoiceId": corrects, "correctedByInvoiceId": None, "billingMonth": MONTH,
            "settlementRunId": run_id, "createdAtUtc": "2026-12-01T00:00:00Z", "totalYen": 123456,
            "seller": {"legalName": "Sample Seller", "registrationNumber": "T0000000000000"},
            "period": {"from": "2026-11-01", "to": "2026-11-30"}, "buyer": {"name": "Sample Customer"},
            "lines": [{"siteCode": "S1", "kind": "Ppa", "description": "PPA energy", "energyWh": 1000000,
                       "unitPriceYenPerKwh": 112.24, "taxRatePercent": 10, "amountYen": 112240}],
            "taxLines": [{"taxRatePercent": 10, "taxableAmountYen": 112240, "taxYen": 11224}]}


def run(run_id: str) -> dict:
    """A settlement run as its route answers it."""
    return {"id": run_id, "customerId": CUSTOMER, "billingMonth": MONTH, "createdAtUtc": "2026-12-01T00:00:00Z",
            "generationWh": 2000000, "surplusWh": 0,
            "sites": [{"code": "S1", "consumptionWh": 1500000, "ppaWh": 1000000, "topUpWh": 500000}]}


def problem(status: int) -> tuple[int, dict]:
    return status, {"type": "about:blank", "title": "Stub", "status": status, "detail": BODY_MARK}


def chain() -> dict[str, tuple[int, object]]:
    """The seeded chain of one customer's month: path (with its query) to (status, body)."""
    return {
        CUSTOMERS: (200, [{"id": CUSTOMER, "code": "C1", "name": "Sample Customer"}]),
        LIST: (200, [list_item(SUPERSEDED, "A-2026-11-0001", "superseded", None, FIRST_RUN),
                     list_item(ISSUED, "A-2026-11-0002", "issued", SUPERSEDED, CORRECTION_RUN)]),
        invoice_path(ISSUED): (200, invoice(ISSUED, "issued", SUPERSEDED, CORRECTION_RUN)),
        run_path(CORRECTION_RUN): (200, run(CORRECTION_RUN)),
    }


class Stub(http.server.ThreadingHTTPServer):
    """A loopback server on a free port that answers GET from its routes and logs each path asked."""

    def __init__(self, routes: dict[str, tuple[int, object]]):
        self.routes = routes
        self.asked: list[str] = []
        super().__init__(("127.0.0.1", 0), Handler)


class Handler(http.server.BaseHTTPRequestHandler):
    server: Stub

    def do_GET(self):
        self.server.asked.append(self.path)
        if self.path == "/health":
            status, body, kind = 200, {"status": "Healthy"}, "application/json"
        elif self.path in self.server.routes:
            status, body = self.server.routes[self.path]
            kind = "application/json" if status == 200 else "application/problem+json"
        else:
            (status, body), kind = problem(404), "application/problem+json"
        data = json.dumps(body).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", kind + "; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, format, *args):
        pass


@unittest.skipUnless(not SKIP_REASON, SKIP_REASON)
class SmokeChainTests(unittest.TestCase):
    def walk(self, routes: dict[str, tuple[int, object]]) -> tuple[int, str, list[str]]:
        """Runs smoke-test.sh against a stub answering the routes: its exit code, its output, the paths asked."""
        stub = Stub(routes)
        thread = threading.Thread(target=stub.serve_forever, daemon=True)
        thread.start()
        self.addCleanup(stub.server_close)
        self.addCleanup(stub.shutdown)
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        env = {k: v for k, v in os.environ.items()
               if k not in ("EXPECT_COMMIT", "SMOKE_DATABASE", "SMOKE_MONTH")}
        env.update({"SMOKE_BASE": f"http://127.0.0.1:{stub.server_address[1]}", "HOST": "unused.invalid",
                    "RUNNER_TEMP": Path(temp.name).as_posix(), "GITHUB_SHA": "0" * 40,
                    "NO_PROXY": "127.0.0.1", "no_proxy": "127.0.0.1"})
        result = subprocess.run([BASH, SCRIPT.as_posix()], env=env, capture_output=True, encoding="utf-8",
                                errors="backslashreplace", timeout=120)
        return result.returncode, result.stdout + result.stderr, list(stub.asked)

    def assert_fails_naming(self, routes: dict[str, tuple[int, object]], path: str, status: str):
        code, out, _ = self.walk(routes)
        self.assertNotEqual(code, 0, out)
        self.assertIn(f"::error::{path} answered {status}", out)
        self.assertNotIn(BODY_MARK, out)

    def test_chain_passes(self):
        code, out, asked = self.walk(chain())
        self.assertEqual(code, 0, out)
        self.assertNotIn("::error::", out)
        self.assertIn(f"the chain of {MONTH} walked", out)
        self.assertEqual([p for p in asked if p.startswith("/t/")],
                         [CUSTOMERS, LIST, invoice_path(ISSUED), run_path(CORRECTION_RUN)])

    def test_list_without_issued_fails(self):
        # The correction is still a draft: the month has no issued invoice that corrects the superseded one. Its
        # invoice and run answer as the chain's would, so only the list's issued check fails the walk.
        routes = chain()
        routes[LIST] = (200, [list_item(SUPERSEDED, "A-2026-11-0001", "superseded", None, FIRST_RUN),
                              list_item(DRAFT, "A-2026-11-0002", "draft", SUPERSEDED, CORRECTION_RUN)])
        routes[invoice_path(DRAFT)] = (200, invoice(DRAFT, "draft", SUPERSEDED, CORRECTION_RUN))
        self.assert_fails_naming(routes, LIST, "200")

    def test_run_404_fails(self):
        routes = chain()
        routes[run_path(CORRECTION_RUN)] = problem(404)
        self.assert_fails_naming(routes, run_path(CORRECTION_RUN), "404")

    def test_server_error_fails(self):
        routes = chain()
        routes[invoice_path(ISSUED)] = problem(500)
        self.assert_fails_naming(routes, invoice_path(ISSUED), "500")

    def test_request_count_under_limit(self):
        code, out, asked = self.walk(chain())
        self.assertEqual(code, 0, out)
        data = [p for p in asked if p.startswith("/t/")]
        # The script's header states 4; SPEC.md's rule R5 counts at most 6 for it.
        self.assertEqual(len(data), 4, data)
        self.assertLessEqual(len(data), 6, data)


if __name__ == "__main__":
    unittest.main()
