# .githooks

Tracked git hooks, armed in each clone by `git config core.hooksPath .githooks` (a fresh clone repeats it).
`pre-commit` and `pre-push` are one dispatcher each; they hold no rules. The leak scan's checks are
`<event>.d/50-git-leak-scan`; a project's own checks go beside them. Status and the canary:
`python tools/git-leak-scan/scan.py --hooks`.

## The check contract

- A check is a file `.githooks/<event>.d/<NN>-<name>`: `<event>` is `pre-commit` or `pre-push`, `<NN>` two digits
  that set the order, `<name>` what the check is (the leak scan's: `git-leak-scan`). Other files in a `.d/` folder
  are ignored; a missing `.d/` folder runs nothing.
- The dispatcher runs each check as `sh <file> "$@"`, from the repository's top level, with the event's arguments
  (pre-push: the remote's name and URL) and its stdin (pre-push: one line per ref, the same copy for every check;
  pre-commit: empty).
- Exit 0 passes. Any other exit refuses: the run stops, later checks do not run, and the last line names the check.
  A check that cannot run (its tool missing, a version it does not know) refuses, unless it chooses to print a
  skip and exit 0.
- A refusal prints `path:line  rule`, never the matched value.
- A check reads; it never changes files or the index. What it reads at pre-commit is exactly what is committed
  (`git diff --cached`, also for a pathspec commit, whose temporary index git hands the hook: measured on git
  2.39.0.windows.2).
- A check finds its own tool from its own location, never from the working folder:
  `here=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)`.
- With `GITHOOKS_CANARY=1` in the environment the dispatcher prints `<event> fired`, runs no check and refuses.

Check files keep LF line endings (`.gitattributes`: `.githooks/** text eol=lf`): on Linux a CRLF script fails
silently; on Git for Windows it runs (measured on git 2.39.0.windows.2), so a CRLF check can pass on Windows and
fail unseen elsewhere.
