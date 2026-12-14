#!/usr/bin/env python3
"""git-leak-scan: secrets, this machine's paths and private names, kept out of what leaves.

    python tools/git-leak-scan/scan.py --staged                     before a commit: the staged lines
    python tools/git-leak-scan/scan.py --pre-push <remote> [<url>]  before a push: git's ref lines on stdin
    python tools/git-leak-scan/scan.py --range <git rev args>       any commits: `--range --all`
    python tools/git-leak-scan/scan.py --check                      exit 0 when gitleaks is on PATH at the pin
    python tools/git-leak-scan/scan.py --hooks                      the hooks' status: armed or bridged, canaries
    python tools/git-leak-scan/scan.py --bridge                     a project on husky: the bridge laid in .husky/

What it reads is what leaves, never the whole tree:
- `--staged`: every added line of `git diff --cached --text -U0` (a pathspec commit's temporary index included);
- `--pre-push`: for each ref git is about to push, the commits `<remote oid>..<local oid>`; for a new branch, or a
  remote oid this repository does not hold, `<local oid> --not --remotes=<remote>`; a deletion is skipped; each
  pushed ref's local and remote name; an annotated tag's own message and name, and those of each tag it points at;
- `--range`: the commits `git log` selects with the arguments given.
A commit is read as its whole message, every added line of its diff, a merge's against its first parent, and the
name of every path it adds or changes. Git 2.31 or newer (`--diff-merges`).
`--text` makes git show every file as lines, whatever `.gitattributes` says; a NUL byte is dropped before a line is
read, so UTF-16 text reads as text; a file git still shows only as a binary patch is a hit (`unscanned:binary`),
never skipped. The patch is split on newlines only and read hunk by hunk, by the line counts each `@@` header gives,
so no added line is ever taken for a file header.

The checks, all always:
- gitleaks at the version `config.json` pins (`gitleaks_version`), over stdin with `--redact`, each file's or
  message's lines a block apart; the project's `.gitleaks.toml` (the committing worktree's, else the main
  checkout's: the clone's own folder, not a linked worktree). A hit of this check or of the two below is dropped
  when a `.gitleaksignore` (the worktree's and the main checkout's, merged) lists its fingerprint:
  `<path>:<rule>:<line>` drops it wherever it is found, in the staged lines and in any commit;
  `<commit>:<path>:<rule>:<line>` drops it in that commit only (a push or `--range`), `<commit>` the full id, of
  which the hit line prints the first 8 characters. `<path>`, `<line>` and `<rule>` are as the hit line prints
  them, a gitleaks rule without its `gitleaks:` (a path the hit line masks as `***` gives no fingerprint to copy);
- this machine's paths (the checkout, the main checkout, home, temp) in every spelling (back, forward and doubled
  slashes; `/d/...`, `/mnt/d/...`, `/cygdrive/d/...`; any case), the login name as a word;
- the developer's own deny file, untracked: `git-leak-scan/deny.txt` in the main checkout's `.local` folder; one
  literal a line, any case, `#` comments, UTF-8 or UTF-16 with a BOM or none (a line holding a control character
  refuses, exit 2); a hit names its line, never the pattern.

Output: `[<commit8> ]<path>:<line>  <rule>` per hit (`(message)` as the path of a commit message, line 0 for a
path), then one summary line; the matched text is never printed: a path (or a ref name, a range's arguments, an
error) holding a match of the machine-path or deny checks is printed with each match as `***`. Exit 0 clean, 1 a
hit, 2 the scan cannot run (gitleaks absent or off its pin, config.json or a list file unreadable, git failing): what
it found before that is still printed.
`--hooks` runs the status script beside this file (`status`) with the sh git runs hooks with, and exits as it does:
0 when git reaches the dispatchers for both events, 1 otherwise, 2 when no such sh is found.
`--bridge`, when the repository's package.json names husky (the literal `"husky"`): the first command line of
`.husky/pre-commit` and `.husky/pre-push` (each made when absent) becomes `sh .githooks/<event> "$@"`, the file's own
lines kept after it, so husky's install (`npm ci`, `npm install`: its `prepare`), which repoints core.hooksPath to
`.husky/_`, still runs both scans; nothing is staged; safe to rerun. Exit 0, 2 when it cannot write.
Stdlib only; it runs git, gitleaks and that script, and writes nothing but `--bridge`'s two files.
"""
from __future__ import annotations

import codecs
import getpass
import json
import re
import shutil
import subprocess
import sys
import tempfile
import unicodedata
from pathlib import Path

sys.dont_write_bytecode = True
HERE = Path(__file__).resolve().parent
CONFIG = HERE / "config.json"
CONFIG_NAME = "tools/git-leak-scan/config.json"
DENY = Path(".local") / "git-leak-scan" / "deny.txt"
ZERO = re.compile(r"^0+$")                     # git's null oid: a ref the push deletes, or one new on the remote
MESSAGE = "(message)"
TAG_MESSAGE = "(tag message)"
TAG_NAME = "(tag name)"
REF_NAME = "(ref name)"
COMMIT = b"\x00commit "
END_MESSAGE = b"\x00end"
HUNK = re.compile(rb"^@@ -\d+(?:,(\d+))? \+(\d+)(?:,(\d+))? @@")
PATCH = ("-U0", "--text", "--no-color", "--no-ext-diff", "--no-textconv", "--src-prefix=a/", "--dst-prefix=b/")
LOG = ("log", "-p", "--diff-merges=first-parent", *PATCH, "--format=%x00commit %H%n%B%n%x00end")
HANDLING = ("never echo the value; take it out of the change (unpushed history: ask the repository's owner); "
            "a false positive: list its fingerprint in .gitleaksignore, in the form the header of "
            "tools/git-leak-scan/scan.py gives")
HELP = __doc__.split("\n\n")[1]


class ScanError(Exception):
    pass


def run(cmd: list, cwd: Path, ok=(0,), data: bytes | None = None, quiet: bool = False) -> subprocess.CompletedProcess:
    """A child with no terminal input (a pre-push hook's stdin is git's ref list, read once by this process);
    ScanError on another exit. `quiet` keeps the child's stderr out of the message."""
    try:
        r = subprocess.run(cmd, cwd=str(cwd), input=data, stdin=None if data is not None else subprocess.DEVNULL,
                           capture_output=True, timeout=600)
    except (OSError, subprocess.TimeoutExpired) as e:
        raise ScanError("%s: %s" % (Path(cmd[0]).name, e))
    if r.returncode not in ok:
        detail = "" if quiet else ": " + r.stderr.decode("utf-8", "replace").strip()[:300]
        raise ScanError("%s %s exited %d%s" % (Path(cmd[0]).name, cmd[1] if len(cmd) > 1 else "", r.returncode,
                                                detail))
    return r


def git(top: Path, *args: str, ok=(0,)) -> bytes:
    return run(["git", "-c", "core.quotepath=false", *args], top, ok).stdout


def main_checkout(top: Path) -> Path:
    """The main checkout of the repository whose worktree is `top`, read from the files git writes (no git process):
    a linked worktree's `.git` file names its git dir, whose `commondir` names the common one. A submodule's git
    file has no `commondir`: its own top is its main checkout. A bare common dir is returned as it is."""
    start = top.resolve()
    for base in (start, *start.parents):
        dot_git = base / ".git"
        if dot_git.is_dir():
            return base
        if dot_git.is_file():
            text = dot_git.read_text(encoding="utf-8", errors="replace").strip()
            if not text.startswith("gitdir:"):
                return base
            gitdir = (base / text.split(":", 1)[1].strip()).resolve()
            commondir = gitdir / "commondir"
            if not commondir.is_file():
                return base
            common = (gitdir / commondir.read_text(encoding="utf-8", errors="replace").strip()).resolve()
            return common.parent if common.name == ".git" else common
    return start


# --- what leaves: (commit, path, line, text) ----------------------------------------------------------------------

def unquote(target: bytes) -> str:
    """A path git wrote in C quotes (a tab, a quote, a newline in it) back to its text."""
    if target.startswith(b'"') and target.endswith(b'"'):
        target = target[1:-1].decode("latin-1").encode("latin-1").decode("unicode_escape").encode("latin-1")
    return target.decode("utf-8", "replace")


def text_of(raw: bytes) -> str:
    return raw.replace(b"\x00", b"").rstrip(b"\r").decode("utf-8", "replace")


def units(patch: bytes):
    """(commit, path, line number, text) for each added line of a `-U0` patch, and for each line of a commit message
    in `git log` output whose commits begin with COMMIT and whose messages end with END_MESSAGE. A file shown only as
    a binary patch yields one unit with text None."""
    commit, path, num = "", None, 0
    old = new = 0                                      # lines left in the current hunk
    in_message, msg_line = False, 0
    for raw in patch.split(b"\n"):
        if old > 0 or new > 0:
            tag = raw[:1]
            if tag == b"+":
                yield commit, path, num, text_of(raw[1:])
                num += 1
                new -= 1
            elif tag == b"-":
                old -= 1
            elif tag == b" ":
                old, new, num = old - 1, new - 1, num + 1
            # "\ No newline at end of file" counts as neither
            continue
        if raw.startswith(COMMIT):
            commit, path, in_message, msg_line = raw[len(COMMIT):].strip().decode("ascii", "replace"), None, True, 0
        elif in_message:
            if raw == END_MESSAGE:
                in_message = False
            else:
                msg_line += 1
                yield commit, MESSAGE, msg_line, text_of(raw)
        elif raw.startswith(b"+++ "):
            target = raw[4:].rstrip(b"\r")
            if target.endswith(b"\t"):                    # git ends the line with a tab when the path holds a space
                target = target[:-1]
            path = None if target == b"/dev/null" else unquote(target)
            if path is not None and path.startswith("b/"):
                path = path[2:]
        elif raw.startswith(b"@@"):
            m = HUNK.match(raw)
            if m:
                old = 1 if m.group(1) is None else int(m.group(1))
                num = int(m.group(2))
                new = 1 if m.group(3) is None else int(m.group(3))
        elif raw.startswith(b"Binary files ") or raw.startswith(b"GIT binary patch"):
            m = re.match(rb"Binary files (?:.+) and (.+) differ$", raw)
            where = unquote(m.group(1)) if m else (path or "?")
            yield commit, where[2:] if where.startswith("b/") else where, 0, None


def staged(top: Path) -> tuple[list, list, str]:
    """The staged lines, and (commit, path) for each path the commit adds or changes."""
    lines = list(units(git(top, "diff", "--cached", *PATCH)))
    names = [("", p) for p in git(top, "diff", "--cached", "--name-only", "-z", "--diff-filter=ACMRT")
             .decode("utf-8", "replace").split("\0") if p]
    return lines, names, "the staged changes (%d line(s))" % len(lines)


def ranged(top: Path, rev_args: list) -> tuple[list, list, str]:
    if any(a.startswith("--output") for a in rev_args):
        raise ScanError("--range does not take --output: the scan writes nothing")
    count = git(top, "rev-list", "--count", *rev_args).decode("ascii", "replace").strip()
    lines = list(units(git(top, *LOG, *rev_args)))
    return lines, touched_paths(top, rev_args), "%s commit(s) of %s, their messages included (%d line(s))" % (
        count, " ".join(rev_args), len(lines))


def touched_paths(top: Path, rev_args: list) -> list:
    """(commit, path) for each path a commit of the range adds or changes, a merge's against its first parent."""
    out, commit = [], ""
    raw = git(top, "log", "-z", "--name-only", "--format=%x01commit %H", "--diff-merges=first-parent",
              "--diff-filter=ACMRT", *rev_args).decode("utf-8", "replace")
    for item in raw.split("\0"):
        item = item.lstrip("\n")
        if item.startswith("\x01commit "):
            commit = item[len("\x01commit "):].strip()
        elif item:
            out.append((commit, item))
    return out


def has_commit(top: Path, oid: str) -> bool:
    return run(["git", "cat-file", "-e", oid + "^{commit}"], top, ok=(0, 1, 128)).returncode == 0


def tag_messages(top: Path, oid: str) -> list:
    """What an annotated tag carries with it: its message, (tag, TAG_MESSAGE, line, text) per line, and its name,
    (tag, TAG_NAME, 0, name); then the same for each tag it points at, down the chain."""
    rows, seen = [], set()
    while oid not in seen:
        seen.add(oid)
        head, _, body = git(top, "cat-file", "tag", oid).partition(b"\n\n")
        fields = dict(f.split(b" ", 1) for f in head.split(b"\n") if b" " in f)
        rows.append((oid, TAG_NAME, 0, text_of(fields.get(b"tag", b""))))
        rows += [(oid, TAG_MESSAGE, n, text_of(r)) for n, r in enumerate(body.split(b"\n"), 1)] if body else []
        if fields.get(b"type") != b"tag" or b"object" not in fields:
            break
        oid = fields[b"object"].decode("ascii", "replace").strip()
    return rows


def pushed(top: Path, remote: str, hits: list) -> tuple[list, list, str]:
    """Before a push: git's ref lines on stdin (`<local ref> <local oid> <remote ref> <remote oid>`). For each ref
    pushed, the commits `<remote oid>..<local oid>`; for a new branch, or a remote oid this repository does not
    hold, `<local oid> --not --remotes=<remote>`, so nothing unpushed goes unread; a deletion sends nothing; an
    ref's local and remote names are read, as an annotated tag's message and name are, down a chain of tags."""
    if sys.stdin is None or sys.stdin.isatty():
        raise ScanError("--pre-push reads git's ref lines on stdin; it runs from the pre-push hook")
    lines, names, refs, commits = [], [], 0, 0
    for row in sys.stdin.buffer.read().decode("utf-8", "replace").splitlines():
        parts = row.split()
        if not parts:
            continue
        if len(parts) != 4:
            raise ScanError("a ref line on stdin is not `<local ref> <local oid> <remote ref> <remote oid>`")
        local_ref, local, remote_ref, remote_oid = parts
        if ZERO.match(local):
            continue
        refs += 1
        lines += [(local, REF_NAME, 0, name) for name in sorted({local_ref, remote_ref})]
        if not has_commit(top, local):
            hits.append((local, local_ref, 0, "unscanned:not-a-commit"))
            continue
        if git(top, "cat-file", "-t", local).strip() == b"tag":
            lines += tag_messages(top, local)
        if not ZERO.match(remote_oid) and has_commit(top, remote_oid):
            rev = [local, "^" + remote_oid]
        else:
            rev = [local, "--not", "--remotes=%s" % remote]
        commits += int(git(top, "rev-list", "--count", *rev).decode("ascii", "replace").strip() or 0)
        lines += units(git(top, *LOG, *rev))
        names += touched_paths(top, rev)
    return lines, names, "%d ref(s) to %s, %d commit(s) not on it, their messages included (%d line(s))" % (
        refs, remote, commits, len(lines))


# --- the configuration and gitleaks -------------------------------------------------------------------------------

def load_config() -> dict:
    try:
        doc = json.loads(CONFIG.read_text(encoding="utf-8"))
    except (OSError, ValueError) as e:
        raise ScanError("cannot read %s: %s" % (CONFIG_NAME, e))
    pin = doc.get("gitleaks_version") if isinstance(doc, dict) else None
    if not isinstance(pin, str) or not pin.strip():
        raise ScanError("%s pins no gitleaks version (`gitleaks_version`)" % CONFIG_NAME)
    return doc


def gitleaks_exe(pin: str, cwd: Path) -> str:
    """The gitleaks to run: on PATH and at the pinned version; else ScanError saying why. Never a fallback."""
    found = shutil.which("gitleaks")
    if not found:
        raise ScanError("gitleaks not found on PATH: install gitleaks %s from its official release, verified against "
                        "its published checksums (the pin: %s `gitleaks_version`)" % (pin, CONFIG_NAME))
    words = run([found, "version"], cwd, quiet=True).stdout.decode("utf-8", "replace").split()
    version = words[-1].lstrip("v") if words else ""
    if version != pin.strip().lstrip("v"):
        raise ScanError("gitleaks is at %s, pinned %s (%s `gitleaks_version`): install the pinned version, or change "
                        "the pin with the repository's owner" % (version or "an unknown version", pin, CONFIG_NAME))
    return found


def read_list(f: Path) -> list:
    """The lines of a hand-kept list file (`deny.txt`, `.gitleaksignore`) as an editor or a shell on Windows may
    write it: UTF-8 with a BOM or none, UTF-16 with its BOM (PowerShell 5.1's `>`), BOM-less UTF-16 with its NULs
    dropped. ScanError when it is neither, or a line holds a control character: a list read wrong would pass what
    it names, so the scan refuses rather than report clean. The line number is named, never its text."""
    raw = f.read_bytes()
    try:
        if raw.startswith((codecs.BOM_UTF16_LE, codecs.BOM_UTF16_BE)):
            text = raw.decode("utf-16")
        else:
            text = raw.replace(b"\x00", b"").decode("utf-8-sig")
    except UnicodeDecodeError:
        raise ScanError("%s is neither UTF-8 nor UTF-16: save it as UTF-8" % f.name)
    rows = [r.rstrip("\r") for r in text.lstrip("﻿").split("\n")]
    for n, r in enumerate(rows, 1):
        if any(c != "\t" and unicodedata.category(c) in ("Cc", "Cf", "Cs") for c in r):
            raise ScanError("%s line %d holds a control or format character: rewrite that line" % (f.name, n))
    return rows


def project_files(top: Path, main: Path) -> tuple[Path | None, set]:
    """The project's gitleaks files: `.gitleaks.toml` of the committing worktree, else of the main checkout; and the
    fingerprints of both checkouts' `.gitleaksignore`, merged (a tool branch's worktree may hold neither)."""
    config = next((d / ".gitleaks.toml" for d in (top, main) if (d / ".gitleaks.toml").is_file()), None)
    prints = set()
    for d in {top, main}:
        f = d / ".gitleaksignore"
        if f.is_file():
            prints |= {s.strip() for s in read_list(f) if s.strip() and not s.strip().startswith("#")}
    return config, prints


def settled(commit: str, path: str, line: int, rule: str, skip: set) -> bool:
    """A hit whose fingerprint `.gitleaksignore` lists: `<path>:<rule>:<line>`, or `<commit>:<path>:<rule>:<line>`."""
    prints = {"%s:%s:%d" % (path, rule, line)}
    if commit:
        prints.add("%s:%s:%s:%d" % (commit, path, rule, line))
    return bool(prints & skip)


def gitleaks(top: Path, config: Path | None, skip: set, exe: str, lines: list) -> list:
    """Gitleaks over the lines' text, each block (one commit's file or message) apart from the next; its findings as
    (commit, path, line, rule), read for the rule and the line only (`--redact`: the report holds no value)."""
    stream, where, last = [], [], None
    for u in lines:
        if u[3] is None:
            continue
        if (u[0], u[1]) != last:
            if last is not None:
                stream.append("")
                where.append(None)
            last = (u[0], u[1])
        stream.append(u[3])
        where.append(u)
    if not stream:
        return []
    cmd = [exe, "stdin", "--no-banner", "--no-color", "--log-level", "error", "--redact", "--report-format", "json",
           "--report-path", "-", "--exit-code", "1"]
    if config is not None:
        cmd += ["--config", str(config)]
    r = run(cmd, top, ok=(0, 1), data="\n".join(stream).encode("utf-8") + b"\n", quiet=True)
    text = r.stdout.decode("utf-8", "replace").strip()
    try:
        report = json.loads(text) if text else []
    except json.JSONDecodeError:
        raise ScanError("gitleaks exited %d with no readable report" % r.returncode)
    if r.returncode == 1 and not report:
        raise ScanError("gitleaks exited 1 with an empty report")
    out = []
    for f in report:
        i = max(int(f.get("StartLine") or 1), 1) - 1
        while i < len(where) - 1 and where[i] is None:
            i += 1
        u = where[min(i, len(where) - 1)]
        rule = f.get("RuleID") or "?"
        if not settled(u[0], u[1], u[2], rule, skip):
            out.append((u[0], u[1], u[2], "gitleaks:%s" % rule))
    return out


# --- the machine-path check ---------------------------------------------------------------------------------------

def spellings(paths) -> set:
    """Each path as written and resolved; back, forward and doubled back slashes; a drive as Git Bash (`/d/...`),
    WSL (`/mnt/d/...`) and Cygwin (`/cygdrive/d/...`) spell it; all in lower case."""
    out = set()
    for p in paths:
        reals = {str(p)}
        try:
            reals.add(str(Path(p).resolve()))
        except OSError:
            pass
        for r in reals:
            r = r.rstrip("\\/")
            fwd = r.replace("\\", "/")
            out |= {r, fwd, r.replace("\\", "\\\\"), r.replace("/", "\\")}
            m = re.match(r"^([A-Za-z]):/(.*)$", fwd)
            if m:
                tail = "/%s/%s" % (m.group(1).lower(), m.group(2))
                out |= {tail, "/mnt" + tail, "/cygdrive" + tail}
    return {s.lower() for s in out if len(s) > 3}


def this_machine(top: Path, main: Path) -> tuple[set, str | None]:
    """This machine's path spellings (the checkout, the main checkout, home, temp) and its login name (None when 3
    characters or fewer, so not searched as a word)."""
    paths = {top, main, Path.home(), Path(tempfile.gettempdir())}
    try:
        user = getpass.getuser().lower()
    except Exception:                                   # getpass raises whatever the platform lookup raises
        user = ""
    return spellings(paths), (user if len(user) > 3 else None)


def deny_patterns(main: Path) -> list:
    """(line number, pattern) from the developer's untracked deny file under the main checkout, so every worktree
    shares it: one literal a line, any case, `#` and blank lines skipped, read as `read_list` reads it. Never
    written, never printed back."""
    f = main / DENY
    if not f.is_file():
        return []
    out = []
    for n, line in enumerate(read_list(f), 1):
        s = line.strip()
        if s and not s.startswith("#"):
            out.append((n, s.lower()))
    return out


def rules_hit(line: str, needles: set, user: str | None, deny: list) -> list:
    low = line.lower()
    hit = []
    if any(n in low for n in needles):
        hit.append("machine-path:this-machine")
    if user and re.search(r"(?<![\w])%s(?![\w])" % re.escape(user), low):
        hit.append("machine-path:user-name")
    hit += ["deny.txt:%d" % n for n, p in deny if p in low]
    return hit


def masker(needles: set, user: str | None, deny: list):
    """A function printing a text with each match of the machine-path and deny checks as `***`: a path name, a ref
    name or an error is shown, never what it matched."""
    def mask(text: str) -> str:
        low, spans = "".join(c.lower() if len(c.lower()) == 1 else c for c in text), []   # offsets as in `text`
        for n in list(needles) + [p for _, p in deny]:
            spans += [(m.start(), m.end()) for m in re.finditer(re.escape(n), low)]
        if user:
            spans += [m.span() for m in re.finditer(r"(?<![\w])%s(?![\w])" % re.escape(user), low)]
        out, end = [], 0
        for a, b in sorted(spans):
            if b <= end:
                continue
            out.append(text[end:a] + "***" if a >= end else "")
            end = b
        shown = "".join(out) + text[end:]
        return "***" if rules_hit(shown, needles, user, deny) else shown   # a match the spans missed: none of it
    return mask


def path_hits(lines: list, needles: set, user: str | None, deny: list, skip: set) -> list:
    """The machine-path and deny hits of each line (a path's own name as line 0), less those a `.gitleaksignore`
    fingerprint settles; a file shown only as binary is a hit no fingerprint settles."""
    out = []
    for c, p, n, text in lines:
        if text is None:
            out.append((c, p, n, "unscanned:binary"))
        else:
            out += [(c, p, n, rule) for rule in rules_hit(text, needles, user, deny)
                    if not settled(c, p, n, rule, skip)]
    return out


# --- the run ------------------------------------------------------------------------------------------------------

def scan(top: Path, mode: str, args: list, hits: list, shown: dict) -> str:
    """Every hit into `hits` as it is found (a scan that cannot run still shows what it found before), and a line
    saying what was scanned; `shown["mask"]` hides matches in what is printed, set before anything is read. Gitleaks
    runs last: absent or off its pin, the scan refuses."""
    main = main_checkout(top)
    needles, user = this_machine(top, main)
    deny = deny_patterns(main)
    shown["mask"] = masker(needles, user, deny)
    cfg = load_config()
    if mode == "--staged":
        lines, names, what = staged(top)
    elif mode == "--range":
        lines, names, what = ranged(top, args)
    else:
        lines, names, what = pushed(top, args[0], hits)
    config, skip = project_files(top, main)
    hits += path_hits(lines + [(c, p, 0, p) for c, p in names], needles, user, deny, skip)
    what += "; %d deny pattern(s)" % len(deny) if deny else ""
    exe = gitleaks_exe(cfg["gitleaks_version"], top)
    hits += gitleaks(top, config, skip, exe, lines)
    return what


def check() -> int:
    """`--check`: exit 0 when gitleaks is on PATH at the pin (the machine step's check); 2 saying why not."""
    try:
        pin = load_config()["gitleaks_version"]
        gitleaks_exe(pin, HERE)
    except ScanError as e:
        print("git-leak-scan: %s" % e)
        return 2
    print("git-leak-scan: gitleaks %s on PATH, at the pin" % pin)
    return 0


def posix_sh() -> str | None:
    """The sh git runs hooks with: on Windows, Git for Windows' own, beside git's exec path (never System32's
    bash.exe, which is WSL's); elsewhere, sh on PATH."""
    if sys.platform != "win32":
        return shutil.which("sh")
    try:
        exec_path = subprocess.run(["git", "--exec-path"], capture_output=True, text=True).stdout.strip()
    except OSError:
        return None
    for root in Path(exec_path).parents if exec_path else ():
        for cand in (root / "usr" / "bin" / "sh.exe", root / "bin" / "sh.exe", root / "bin" / "bash.exe"):
            if cand.is_file():
                return str(cand)
    return None


def hooks() -> int:
    """`--hooks`: the status script, run with git's sh (the hooks-armed check); its exit, 2 when it cannot run."""
    sh = posix_sh()
    if not sh:
        print("git-leak-scan: cannot run the hooks status: no sh found (on Windows, Git for Windows' own)")
        return 2
    sys.stdout.flush()
    rc = subprocess.run([sh, str(HERE / "status")]).returncode
    return rc if rc in (0, 1) else 2


# --- the husky bridge ------------------------------------------------------------------------------------------------

def bridge_line(event: str) -> str:
    return 'sh .githooks/%s "$@"' % event


def uses_husky(top: Path) -> bool:
    """The repository's package.json names husky: the literal `"husky"` anywhere in it (a dependency, or the script
    that runs its install), the same test the status script makes."""
    f = top / "package.json"
    try:
        return f.is_file() and b'"husky"' in f.read_bytes()
    except OSError as e:
        raise ScanError("package.json unreadable: %s" % e)


def is_command(line: str) -> bool:
    """A line the status script reads as a command: neither blank nor a `#` comment."""
    s = line.strip()
    return bool(s) and not s.startswith("#")


def bridged_text(text: str, event: str) -> str | None:
    """`text` with the bridge line as its first command line (after a `#!` line, the file's own lines after it, a
    bridge line lower down moved up, never doubled (compared without trailing blanks; one with trailing blanks is
    written exactly, as status reads it); nothing else added, so taking the line out gives the file back as it was);
    None when it already is."""
    line = bridge_line(event)
    lines = text.splitlines(keepends=True)
    first = next((l for l in lines if is_command(l)), None)
    if first is not None and first.rstrip("\r\n") == line:
        return None
    nl = "\r\n" if "\r\n" in text else "\n"
    lines = [l for l in lines if l.rstrip() != line]
    if lines and not lines[-1].endswith("\n"):
        lines[-1] += nl
    at = 1 if lines and lines[0].startswith("#!") else 0
    return "".join(lines[:at] + [line + nl] + lines[at:])


def bridge() -> int:
    """`--bridge`: when the repository's package.json names husky, the bridge line first in `.husky/pre-commit` and
    `.husky/pre-push` (each made when absent), so husky's install, which repoints core.hooksPath to `.husky/_`, keeps
    both scans; nothing staged. Safe to rerun. Exit 0, 2 when it cannot write."""
    try:
        top = Path(git(HERE, "rev-parse", "--show-toplevel").decode("utf-8", "replace").strip())
        if not uses_husky(top):
            print("git-leak-scan: package.json does not name husky here: nothing to bridge")
            return 0
        husky = top / ".husky"
        if husky.exists() and not husky.is_dir():
            raise ScanError(".husky is not a folder")
        changed = []
        for event in ("pre-commit", "pre-push"):
            f = husky / event
            if f.exists() and not f.is_file():
                raise ScanError(".husky/%s is not a file" % event)
            old = f.read_bytes().decode("utf-8", "surrogateescape") if f.is_file() else None
            new = (bridge_line(event) + "\n") if old is None else bridged_text(old, event)
            if new is None:
                print("git-leak-scan: .husky/%s: bridged already" % event)
                continue
            husky.mkdir(exist_ok=True)
            tmp = f.with_name(f.name + ".git-leak-scan.tmp")
            tmp.write_bytes(new.encode("utf-8", "surrogateescape"))
            if old is not None:
                shutil.copymode(f, tmp)
            tmp.replace(f)
            print("git-leak-scan: .husky/%s: %s" % (event, "laid, the bridge line alone" if old is None
                                                    else "the bridge line put first"))
            changed.append(".husky/" + event)
    except (OSError, ScanError) as e:
        print("git-leak-scan: cannot bridge: %s" % e)
        return 2
    if changed:
        print("commit: %s   (then python tools/git-leak-scan/scan.py --hooks)" % " ".join(changed))
    return 0


def main(argv=None) -> int:
    sys.stdout.reconfigure(encoding="utf-8", errors="backslashreplace")
    argv = sys.argv[1:] if argv is None else list(argv)
    mode, args = (argv[0], argv[1:]) if argv else ("", [])
    if mode == "--check" and not args:
        return check()
    if mode == "--hooks" and not args:
        return hooks()
    if mode == "--bridge" and not args:
        return bridge()
    if not ((mode == "--staged" and not args) or (mode == "--range" and args) or
            (mode == "--pre-push" and len(args) in (1, 2))):
        print("usage:\n" + HELP, file=sys.stderr)
        return 2
    found, shown = [], {"mask": lambda text: text}
    try:
        top = Path(git(Path.cwd(), "rev-parse", "--show-toplevel").decode("utf-8", "replace").strip())
        what = scan(top, mode, args, found, shown)
    except ScanError as e:
        report(found, shown["mask"])
        print("git-leak-scan: cannot run: %s; nothing passes until it can" % shown["mask"](str(e)), file=sys.stderr)
        return 2
    hits = report(found, shown["mask"])
    print("git-leak-scan: %s: %s" % (shown["mask"](what), "%d hit(s), nothing matched is printed; %s" % (
        len(hits), HANDLING) if hits else "clean"))
    return 1 if hits else 0


def report(found: list, mask) -> list:
    """Each hit once, sorted, as `[<commit8> ]<path>:<line>  <rule>`, the path through `mask`: a path that is itself
    a hit shows `***` where it matched, in every hit of that path."""
    hits = sorted(set(found))
    for commit, path, line, rule in hits:
        print("%s%s:%d  %s" % (commit[:8] + " " if commit else "", mask(path), line, rule))
    return hits


if __name__ == "__main__":
    sys.exit(main())
