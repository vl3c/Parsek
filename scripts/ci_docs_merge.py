#!/usr/bin/env python3
"""Decide whether a pull request head needs the C# CI jobs again.

Run by the `route` job of .github/workflows/tests.yml for a pull request from a
branch of this repository. The problem it removes: a pull request goes green,
main moves, and a CHANGELOG or todo conflict makes the branch merge main. The
merge is a new head, so both C# jobs (the IL graph and the xUnit suite) queue
for the PC runners again although no code the pull request brings changed.

The rule. Walk the head's first-parent chain back to the nearest commit whose
required `tests` check passed (`G`). Every step on the way must be a merge
commit whose second parent is already in the pull request's base branch, and
whose tree differs from the plain merge of its two parents (`git merge-tree`,
the same merge GitHub itself would make) only in doc paths: `CHANGELOG.md` and
`*.md` under `docs/`. A conflict in any other path, or a hand edit of any other
path in the merge, fails the step. A resolved doc file that still carries a
conflict marker fails it too. When every step passes, the head's code is
exactly what merging G's tested code into the current base would give, which is
what GitHub merges without a re-run when there is no conflict ("require up to
date" is off on main). The C# jobs are skipped then; the harness and arch jobs
still run (they read the doc files), the gate accepts the skip, and main's own
CI tests the merged result as for every other merge.

Anything else, and any error on the way, runs the C# jobs: this script can
only ever save a run, never change what a run checks.

Inputs (environment): HEAD_SHA (the pull request head, not the merge ref),
BASE_REF (the base branch as fetched, e.g. origin/main), GITHUB_REPOSITORY,
GITHUB_TOKEN (checks: read), GITHUB_API_URL (optional). Needs a full-history
checkout of the repository in the current directory (blobless is enough: the
merge fetches the few blobs it needs on demand).

Output: `csharp=run|skip` and `csharp_reason=<text>` lines appended to
$GITHUB_OUTPUT (printed when it is unset).
"""

import json
import os
import re
import subprocess
import sys
import urllib.request

# How far back the chain may go before the full suite runs anyway.
MAX_STEPS = 10
# The required check this workflow's gate job publishes.
REQUIRED_CHECK = "tests"
CHECK_APP = "github-actions"

_MARKER = re.compile(r"^(<<<<<<<|>>>>>>>)( |$)", re.MULTILINE)


def is_doc_path(path):
    """True for the files a doc-only merge may touch: CHANGELOG.md and docs/**.md."""
    return path == "CHANGELOG.md" or (path.startswith("docs/") and path.endswith(".md"))


def has_conflict_marker(text):
    """True when a line starts like a git conflict marker (ours or theirs side)."""
    return bool(_MARKER.search(text or ""))


def judge_step(conflicted, hand_edited, marker_paths):
    """None when one merge step is doc-only, else the reason it is not.

    conflicted: paths the plain merge of the two parents could not resolve.
    hand_edited: paths where the merge commit differs from that plain merge
    (every resolved conflict, plus anything edited by hand in the merge).
    marker_paths: hand-edited paths that still carry a conflict marker.
    """
    code = sorted(p for p in set(conflicted) | set(hand_edited) if not is_doc_path(p))
    if code:
        return "the merge resolved or edited non-doc files: %s" % ", ".join(code[:5])
    if marker_paths:
        return "a resolved doc file still has a conflict marker: %s" % ", ".join(sorted(marker_paths)[:5])
    return None


def decide(head, base, ops, max_steps=MAX_STEPS):
    """("run" | "skip", reason). ops supplies the git and API reads (see GitOps)."""
    if ops.is_green(head):
        return "run", "the head itself already has a passing check (a re-run)"
    commit = head
    for step in range(max_steps):
        parents = ops.parents(commit)
        if len(parents) != 2:
            return "run", "%s is not a merge of the base branch" % commit[:9]
        first, second = parents
        if not ops.is_ancestor(second, base):
            return "run", "%s merges %s, which is not in the base branch" % (commit[:9], second[:9])
        tree, conflicted = ops.merge_tree(first, second)
        hand_edited = ops.diff_names(tree, commit)
        doc_edits = [p for p in hand_edited if is_doc_path(p)]
        markers = [p for p in doc_edits if ops.has_marker(commit, p)] if len(doc_edits) == len(hand_edited) else []
        problem = judge_step(conflicted, hand_edited, markers)
        if problem:
            return "run", "%s: %s" % (commit[:9], problem)
        if ops.is_green(first):
            resolved = sorted(set(conflicted) | set(hand_edited))
            return "skip", "%d doc-only merge(s) of the base on top of %s, which passed `%s`%s" % (
                step + 1, first[:9], REQUIRED_CHECK,
                " (resolved: %s)" % ", ".join(resolved[:6]) if resolved else "")
        commit = first
    return "run", "no passing commit within %d doc-only merges" % max_steps


class GitOps:
    """The real reads: git in the current directory and the checks API."""

    def __init__(self, repo, token, api_url="https://api.github.com"):
        self.repo = repo
        self.token = token
        self.api_url = api_url.rstrip("/")

    @staticmethod
    def _git(*args, ok_codes=(0,)):
        proc = subprocess.run(["git"] + list(args), stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        if proc.returncode not in ok_codes:
            raise RuntimeError("git %s failed (%d): %s" % (" ".join(args), proc.returncode,
                                                          proc.stderr.decode("utf-8", "replace").strip()))
        return proc.returncode, proc.stdout.decode("utf-8", "replace")

    def parents(self, commit):
        _, out = self._git("rev-list", "--parents", "-n", "1", commit)
        return out.split()[1:]

    def is_ancestor(self, ancestor, descendant):
        code, _ = self._git("merge-base", "--is-ancestor", ancestor, descendant, ok_codes=(0, 1))
        return code == 0

    def merge_tree(self, first, second):
        # Exit 0 = clean, 1 = conflicts; anything else raises.
        _, out = self._git("merge-tree", "--write-tree", "--name-only", "--no-messages", "-z",
                           first, second, ok_codes=(0, 1))
        fields = out.split("\0")
        return fields[0].strip(), sorted({f for f in fields[1:] if f})

    def diff_names(self, tree, commit):
        _, out = self._git("diff", "--name-only", "--no-renames", "-z", tree, commit)
        return sorted({f for f in out.split("\0") if f})

    def has_marker(self, commit, path):
        code, out = self._git("cat-file", "-p", "%s:%s" % (commit, path), ok_codes=(0, 128))
        return code == 0 and has_conflict_marker(out)

    def is_green(self, commit):
        url = "%s/repos/%s/commits/%s/check-runs?check_name=%s&filter=latest&per_page=100" % (
            self.api_url, self.repo, commit, REQUIRED_CHECK)
        request = urllib.request.Request(url, headers={
            "Accept": "application/vnd.github+json",
            "Authorization": "Bearer %s" % self.token,
            "X-GitHub-Api-Version": "2022-11-28",
        })
        with urllib.request.urlopen(request, timeout=30) as response:
            runs = json.load(response).get("check_runs", [])
        ours = [r for r in runs if (r.get("app") or {}).get("slug") == CHECK_APP]
        return any(r.get("conclusion") == "success" for r in ours)


def write_output(decision, reason):
    lines = "csharp=%s\ncsharp_reason=%s\n" % (decision, reason.replace("\n", " "))
    path = os.environ.get("GITHUB_OUTPUT")
    if path:
        with open(path, "a", encoding="utf-8") as handle:
            handle.write(lines)
    else:
        sys.stdout.write(lines)
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as handle:
            handle.write("C# jobs: **%s** (%s)\n" % (decision, reason))


def main():
    head = (os.environ.get("HEAD_SHA") or "").strip()
    base = (os.environ.get("BASE_REF") or "").strip()
    try:
        if not head or not base:
            raise RuntimeError("HEAD_SHA and BASE_REF are required")
        ops = GitOps(os.environ["GITHUB_REPOSITORY"], os.environ["GITHUB_TOKEN"],
                     os.environ.get("GITHUB_API_URL") or "https://api.github.com")
        decision, reason = decide(head, base, ops)
    except Exception as error:  # any doubt runs the suite
        decision, reason = "run", "the doc-only merge check failed: %s" % error
    print("C# jobs: %s (%s)" % (decision, reason))
    write_output(decision, reason)
    return 0


if __name__ == "__main__":
    sys.exit(main())
