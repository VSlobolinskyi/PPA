"""Tests of page-smoke-test.sh against two local stub servers, the page's and the API's, run by CI with python3 -m
unittest discover -s tools/ci/tests -t tools/ci.

The page's stub answers its paths as Static Web Apps would with the page's configuration: / and a deep link with the
same HTML, X-Robots-Tag: noindex on every answer, and robots.txt. The API's stub answers /t/tenant-a/customers with a
JSON array and the CORS headers for the page's origin alone, and logs each request with its Origin. Each test changes
one answer and checks the script fails on that check alone, naming it. Every test is skipped where bash or curl is not
found, or the first bash on PATH is WSL's launcher (test_smoke_chain.py says why).
"""
from __future__ import annotations

import http.server
import os
import shutil
import subprocess
import tempfile
import threading
import unittest
from pathlib import Path

SCRIPT = Path(__file__).parent.parent / "page-smoke-test.sh"
MISSING = [tool for tool in ("bash", "curl") if shutil.which(tool) is None]
BASH = shutil.which("bash")


def in_windows_system_folder(path: str | None) -> bool:
    root = os.environ.get("SystemRoot")
    if not path or not root:
        return False
    folder = os.path.join(os.path.normpath(root), "").casefold()
    return os.path.normpath(path).casefold().startswith(folder)


if MISSING:
    SKIP_REASON = "page-smoke-test.sh needs bash and curl; not found: " + ", ".join(MISSING)
elif in_windows_system_folder(BASH):
    SKIP_REASON = (f"the first bash on PATH, {BASH}, is WSL's launcher in the Windows system folder, "
                   "not a bash that runs page-smoke-test.sh")
else:
    SKIP_REASON = ""

# A string in every body: the script's output must never hold it.
BODY_MARK = "stub-body-not-for-the-log"

PAGE_HOST = "page.example.test"
PAGE_ORIGIN = f"https://{PAGE_HOST}"
OTHER_ORIGIN = "https://example.invalid"
API_HOST = "api.example.test"
API_ORIGIN = f"https://{API_HOST}"
CUSTOMERS = "/t/tenant-a/customers"


def csp_meta(origin: str) -> str:
    """The Content-Security-Policy meta tag as the build writes it, its quotes escaped as &#39;."""
    return ('<meta http-equiv="Content-Security-Policy" '
            f'content="default-src &#39;self&#39;; connect-src &#39;self&#39; {origin}">')


INDEX = (f'<!doctype html><html><head>{csp_meta(API_ORIGIN)}<meta name="robots" content="noindex" />'
         f'<title>{BODY_MARK}</title></head><body><div id="root"></div></body></html>')
ROBOTS = "User-agent: *\nDisallow: /\n"
NOINDEX = {"X-Robots-Tag": "noindex"}

Answer = tuple[int, dict[str, str], str]


def page_routes() -> dict[str, list[Answer]]:
    """The page's paths, each to its answers in order (the last one repeats)."""
    return {
        "/": [(200, {**NOINDEX, "Content-Type": "text/html"}, INDEX)],
        "/robots.txt": [(200, {**NOINDEX, "Content-Type": "text/plain"}, ROBOTS)],
        CUSTOMERS: [(200, {**NOINDEX, "Content-Type": "text/html"}, INDEX)],
    }


def cors(origin: str | None) -> dict[str, str]:
    """The API's CORS headers: for the page's origin alone."""
    if origin != PAGE_ORIGIN:
        return {}
    return {"Access-Control-Allow-Origin": PAGE_ORIGIN, "Access-Control-Expose-Headers": "Retry-After",
            "Vary": "Origin"}


def api_ok(origin: str | None) -> Answer:
    return 200, {"Content-Type": "application/json", **cors(origin)}, f'[{{"name": "{BODY_MARK}"}}]'


def api_waking(origin: str | None) -> Answer:
    return 503, {"Content-Type": "application/problem+json", "Retry-After": "1", **cors(origin)}, \
        f'{{"detail": "{BODY_MARK}"}}'


class Stub(http.server.ThreadingHTTPServer):
    """A loopback server on a free port that answers GET by its answer function and logs each path with its Origin."""

    def __init__(self, answer):
        self.answer = answer
        self.asked: list[tuple[str, str | None]] = []
        super().__init__(("127.0.0.1", 0), Handler)

    @property
    def base(self) -> str:
        return f"http://127.0.0.1:{self.server_address[1]}"


class Handler(http.server.BaseHTTPRequestHandler):
    server: Stub

    def do_GET(self):
        origin = self.headers.get("Origin")
        self.server.asked.append((self.path, origin))
        status, headers, body = self.server.answer(self.path, origin, len(self.server.asked))
        data = body.encode("utf-8")
        self.send_response(status)
        for name, value in headers.items():
            self.send_header(name, value)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def log_message(self, format, *args):
        pass


def page_stub(routes: dict[str, list[Answer]]) -> Stub:
    served: dict[str, int] = {}

    def answer(path: str, _origin: str | None, _count: int) -> Answer:
        if path not in routes:
            return 404, {**NOINDEX, "Content-Type": "text/html"}, BODY_MARK
        index = served.get(path, 0)
        served[path] = index + 1
        answers = routes[path]
        return answers[min(index, len(answers) - 1)]

    return Stub(answer)


def api_stub(by_origin: dict[str | None, list]) -> Stub:
    """The API's stub: for each Origin, its answer functions in order (the last one repeats)."""
    served: dict[str | None, int] = {}

    def answer(path: str, origin: str | None, _count: int) -> Answer:
        if path != CUSTOMERS:
            return 404, {"Content-Type": "application/problem+json"}, BODY_MARK
        answers = by_origin.get(origin, [api_ok])
        index = served.get(origin, 0)
        served[origin] = index + 1
        return answers[min(index, len(answers) - 1)](origin)

    return Stub(answer)


@unittest.skipUnless(not SKIP_REASON, SKIP_REASON)
class PageSmokeTests(unittest.TestCase):
    def start(self, stub: Stub) -> Stub:
        thread = threading.Thread(target=stub.serve_forever, daemon=True)
        thread.start()
        self.addCleanup(stub.server_close)
        self.addCleanup(stub.shutdown)
        return stub

    def smoke(self, routes: dict[str, list[Answer]] | None = None, api: dict | None = None,
              tries: int = 3) -> tuple[int, str, Stub]:
        """Runs page-smoke-test.sh against the two stubs: its exit code, its output, and the API's stub."""
        page = self.start(page_stub(routes if routes is not None else page_routes()))
        api_server = self.start(api_stub(api or {}))
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        env = dict(os.environ)
        env.update({"PAGE_HOST": PAGE_HOST, "API_HOST": API_HOST, "PAGE_BASE": page.base,
                    "API_BASE": api_server.base, "PAGE_WAIT_TRIES": str(tries), "PAGE_WAIT_SECONDS": "0",
                    "RUNNER_TEMP": Path(temp.name).as_posix(), "NO_PROXY": "127.0.0.1", "no_proxy": "127.0.0.1"})
        result = subprocess.run([BASH, SCRIPT.as_posix()], env=env, capture_output=True, encoding="utf-8",
                                errors="backslashreplace", timeout=120)
        out = result.stdout + result.stderr
        self.assertNotIn(BODY_MARK, out)
        return result.returncode, out, api_server

    def assert_fails(self, text: str, **kwargs):
        code, out, _ = self.smoke(**kwargs)
        self.assertNotEqual(code, 0, out)
        self.assertIn(f"::error::{text}", out)
        self.assertEqual(out.count("::error::"), 1, out)

    def test_every_check_passes(self):
        code, out, api = self.smoke()
        self.assertEqual(code, 0, out)
        self.assertNotIn("::error::", out)
        self.assertTrue(out.startswith(f"The page is at {PAGE_ORIGIN}\n"), out)
        self.assertIn("The page's smoke test passed.", out)
        self.assertEqual(api.asked, [(CUSTOMERS, PAGE_ORIGIN), (CUSTOMERS, OTHER_ORIGIN)])

    def test_page_answering_late_is_waited_for(self):
        routes = page_routes()
        routes["/"] = [(404, NOINDEX, BODY_MARK)] + routes["/"]
        code, out, _ = self.smoke(routes=routes)
        self.assertEqual(code, 0, out)
        self.assertIn("The page's / answered 200 (attempt 2).", out)

    def test_page_never_answering_fails(self):
        routes = page_routes()
        routes["/"] = [(404, NOINDEX, BODY_MARK)]
        # The message states the worst case: every try cut off at its 10 seconds, the pauses (0 here) between them.
        self.assert_fails("The page's / did not answer 200 in 2 tries, each cut off after 10 seconds and 0 seconds "
                          "apart, at most 20 seconds (last status 404).", routes=routes, tries=2)

    def test_no_robots_header_fails(self):
        routes = page_routes()
        routes["/"] = [(200, {"Content-Type": "text/html"}, INDEX)]
        self.assert_fails("The page's / answered without X-Robots-Tag: noindex", routes=routes)

    def test_page_built_for_this_origin_passes(self):
        code, out, _ = self.smoke()
        self.assertEqual(code, 0, out)
        self.assertIn(f"The page's / is built for {API_ORIGIN}: connect-src 'self' {API_ORIGIN}.", out)

    def test_page_built_for_another_origin_fails(self):
        # An upload built with another VITE_API_ORIGIN: the page answers 200, but is not built for this API origin.
        routes = page_routes()
        page = INDEX.replace(csp_meta(API_ORIGIN), csp_meta("https://api.example.invalid"))
        routes["/"] = [(200, NOINDEX, page)]
        routes[CUSTOMERS] = [(200, NOINDEX, page)]
        self.assert_fails(f"The page's / is not built for this API origin: its Content-Security-Policy's connect-src "
                          f"does not name {API_ORIGIN} (it reads 'connect-src 'self' https://api.example.invalid').",
                          routes=routes)

    def test_page_without_policy_fails(self):
        routes = page_routes()
        page = INDEX.replace(csp_meta(API_ORIGIN), "")
        routes["/"] = [(200, NOINDEX, page)]
        routes[CUSTOMERS] = [(200, NOINDEX, page)]
        self.assert_fails(f"The page's / is not built for this API origin: its Content-Security-Policy's connect-src "
                          f"does not name {API_ORIGIN} (it reads 'none').", routes=routes)

    def test_origin_as_a_prefix_fails(self):
        # The origin must be a whole source expression: https://api.example.test.evil.invalid does not name it.
        routes = page_routes()
        page = INDEX.replace(csp_meta(API_ORIGIN), csp_meta(API_ORIGIN + ".evil.invalid"))
        routes["/"] = [(200, NOINDEX, page)]
        routes[CUSTOMERS] = [(200, NOINDEX, page)]
        self.assert_fails("The page's / is not built for this API origin", routes=routes)

    def test_no_meta_tag_fails(self):
        routes = page_routes()
        page = INDEX.replace('<meta name="robots" content="noindex" />', "")
        routes["/"] = [(200, NOINDEX, page)]
        routes[CUSTOMERS] = [(200, NOINDEX, page)]
        self.assert_fails("The page's / answered without its noindex meta tag.", routes=routes)

    def test_robots_txt_allowing_fails(self):
        routes = page_routes()
        routes["/robots.txt"] = [(200, NOINDEX, "User-agent: *\nAllow: /\n")]
        self.assert_fails("The page's /robots.txt answered 200, not 200 with Disallow: /.", routes=routes)

    def test_deep_link_404_fails(self):
        routes = page_routes()
        del routes[CUSTOMERS]
        self.assert_fails("The page's /t/tenant-a/customers answered 404", routes=routes)

    def test_deep_link_other_html_fails(self):
        routes = page_routes()
        routes[CUSTOMERS] = [(200, NOINDEX, "<!doctype html><p>another page</p>")]
        self.assert_fails("The page's /t/tenant-a/customers answered 200, not 200 with the page's HTML.",
                          routes=routes)

    def test_page_origin_not_allowed_fails(self):
        def no_cors(_origin):
            return 200, {"Content-Type": "application/json"}, "[]"
        self.assert_fails(f"The API answered Origin {PAGE_ORIGIN} with Access-Control-Allow-Origin 'none'",
                          api={PAGE_ORIGIN: [no_cors]})

    def test_page_origin_wrong_value_fails(self):
        def star(_origin):
            return 200, {"Access-Control-Allow-Origin": "*", "Access-Control-Expose-Headers": "Retry-After"}, "[]"
        self.assert_fails(f"The API answered Origin {PAGE_ORIGIN} with Access-Control-Allow-Origin '*'",
                          api={PAGE_ORIGIN: [star]})

    def test_retry_after_not_exposed_fails(self):
        def unexposed(_origin):
            return 200, {"Access-Control-Allow-Origin": PAGE_ORIGIN, "Access-Control-Expose-Headers": "Content-Type"}, \
                "[]"
        self.assert_fails(f"The API answered Origin {PAGE_ORIGIN} with Access-Control-Expose-Headers 'Content-Type', "
                          "without Retry-After.", api={PAGE_ORIGIN: [unexposed]})

    def test_waking_api_is_waited_out_once(self):
        code, out, api = self.smoke(api={PAGE_ORIGIN: [api_waking, api_ok]})
        self.assertEqual(code, 0, out)
        self.assertIn("The API answered 503 to the request with Origin https://page.example.test", out)
        self.assertEqual(api.asked, [(CUSTOMERS, PAGE_ORIGIN), (CUSTOMERS, PAGE_ORIGIN), (CUSTOMERS, OTHER_ORIGIN)])

    def test_api_still_waking_fails(self):
        code, out, api = self.smoke(api={PAGE_ORIGIN: [api_waking]})
        self.assertNotEqual(code, 0, out)
        self.assertIn(f"::error::The API's /t/tenant-a/customers with Origin {PAGE_ORIGIN} answered 503, not 200.", out)
        self.assertEqual(api.asked, [(CUSTOMERS, PAGE_ORIGIN), (CUSTOMERS, PAGE_ORIGIN)])

    def test_other_origin_allowed_fails(self):
        def allows_any(origin):
            return 200, {"Access-Control-Allow-Origin": origin or "", "Access-Control-Expose-Headers": "Retry-After"}, \
                "[]"
        self.assert_fails(f"The API answered Origin {OTHER_ORIGIN} with Access-Control-Allow-Origin '{OTHER_ORIGIN}'",
                          api={OTHER_ORIGIN: [allows_any]})

    def test_other_origin_waking_is_waited_out_once(self):
        code, out, api = self.smoke(api={OTHER_ORIGIN: [api_waking, api_ok]})
        self.assertEqual(code, 0, out)
        self.assertEqual(api.asked, [(CUSTOMERS, PAGE_ORIGIN), (CUSTOMERS, OTHER_ORIGIN), (CUSTOMERS, OTHER_ORIGIN)])

    def test_data_requests_at_most_four(self):
        code, out, api = self.smoke(api={PAGE_ORIGIN: [api_waking, api_ok], OTHER_ORIGIN: [api_waking, api_ok]})
        self.assertEqual(code, 0, out)
        # The script's header states 2, or 4 when both answer 503 at first; SPEC.md's rule R5 allows 30.
        self.assertEqual(len(api.asked), 4, api.asked)


if __name__ == "__main__":
    unittest.main()
