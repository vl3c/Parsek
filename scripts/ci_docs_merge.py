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
path in the merge, fails the step.

Some xUnit tests read those doc files (CHANGELOG entry lengths, todo ids that
must stay open or struck), so a skipped xUnit run must not let a hand
resolution break them unseen. Each doc file the merge resolved or edited is
therefore checked here: no conflict marker left; its `## ` headings (CHANGELOG
version sections, todo entry heads with their open / struck state) are exactly
the three-way merge of the headings of the merge base and both parents, so the
resolution dropped, struck, reopened or invented none; and CHANGELOG.md passes
the same entry-length and section-count rules as `ChangelogEntryLengthTests`
(`test_ci_docs_merge.py` keeps the numbers and the list of doc-reading xUnit
tests in step with the C# side). When every step passes, the head's code is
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


# ChangelogEntryLengthTests' rules (Source/Parsek.Tests/ChangelogEntryLengthTests.cs);
# test_ci_docs_merge.py reads that file and reds when these drift from it.
CHANGELOG_MAX_ENTRY_LINES = 5
CHANGELOG_MAX_ENTRY_LINES_FROM_SHORT_RULE = 2
CHANGELOG_SHORT_RULE_FIRST_VERSION = (1, 0, 3)
CHANGELOG_LINE_WIDTH = 100
CHANGELOG_MIN_VERSION_SECTIONS = 30
_VERSION = re.compile(r"^(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?$")


def _section_limit(heading):
    match = _VERSION.match(heading)
    if match:
        version = tuple(int(g) if g is not None else -1 for g in match.groups())
        # C# Version compares a missing build or revision as -1, below any number.
        if version[:3] >= CHANGELOG_SHORT_RULE_FIRST_VERSION:
            return CHANGELOG_MAX_ENTRY_LINES_FROM_SHORT_RULE
    return CHANGELOG_MAX_ENTRY_LINES


def changelog_problems(text):
    """Why the CHANGELOG would red ChangelogEntryLengthTests; empty when it passes.

    A transcription of that test: an entry starts with "- " at column 0 and runs
    to the next such line, a "#" heading, a "---" separator or the end; its
    length is the sum over its non-empty lines of max(1, ceil(len / 100)); the
    limit comes from the last "## x.y.z" heading above it.
    """
    lines = text.replace("\r\n", "\n").split("\n")
    problems = []
    sections = sum(1 for line in lines if line.startswith("## "))
    if sections < CHANGELOG_MIN_VERSION_SECTIONS:
        problems.append("%d version sections (at least %d)" % (sections, CHANGELOG_MIN_VERSION_SECTIONS))
    start, limit = -1, CHANGELOG_MAX_ENTRY_LINES
    for i in range(len(lines) + 1):
        line = lines[i] if i < len(lines) else None
        boundary = line is None or line.startswith("- ") or line.startswith("#") or line.strip() == "---"
        if not boundary:
            continue
        if start >= 0:
            count = 0
            for entry_line in lines[start:i]:
                if not entry_line.strip():
                    continue
                length = len(entry_line.rstrip())
                count += max(1, (length + CHANGELOG_LINE_WIDTH - 1) // CHANGELOG_LINE_WIDTH)
            if count > limit:
                problems.append("line %d: %d lines" % (start + 1, count))
        if line is not None and line.startswith("## "):
            limit = _section_limit(line[3:].strip())
        start = i if line is not None and line.startswith("- ") else -1
    return problems


# autotest-status.md stated its lane total in this heading until 2026-12-24. A
# branch from before still carries it, so it reads as the heading without it.
_LANE_COUNT_HEAD = re.compile(r"^## Test cases \(all \d+ committed scenarios\)$")


def _headings(text):
    counts = {}
    for line in (text or "").replace("\r\n", "\n").split("\n"):
        if line.startswith("## "):
            key = line.rstrip()
            if _LANE_COUNT_HEAD.match(key):
                key = "## Test cases"
            counts[key] = counts.get(key, 0) + 1
    return counts


def heading_problems(base_text, ours_text, theirs_text, merged_text):
    """The `## ` heading lines whose count in the merge differs from the three-way
    merge of the counts (ours + theirs - base): a heading one side added is kept,
    one side removed (or struck, which rewrites the line) is gone, and the
    resolution invents, drops or rewrites none."""
    base, ours, theirs, merged = (_headings(t) for t in (base_text, ours_text, theirs_text, merged_text))
    problems = []
    for key in sorted(set(base) | set(ours) | set(theirs) | set(merged)):
        expected = max(0, ours.get(key, 0) + theirs.get(key, 0) - base.get(key, 0))
        if merged.get(key, 0) != expected:
            problems.append("%s (%d, expected %d)" % (key[:100], merged.get(key, 0), expected))
    return problems


_TODO_HEAD = re.compile(r"^## (~~)?([A-Z0-9][A-Z0-9_-]*)(~~)?:", re.MULTILINE)


def open_and_struck_ids(text):
    """Todo ids that head both an open and a struck entry in one file: a merge of
    a strike on one side with an edit of the same heading on the other keeps both
    lines under the three-way rule, and an xUnit test that wants the id closed
    (or open) then reads the wrong one."""
    open_ids, struck_ids = set(), set()
    for match in _TODO_HEAD.finditer((text or "").replace("\r\n", "\n")):
        (struck_ids if match.group(1) else open_ids).add(match.group(2))
    return sorted(open_ids & struck_ids)


def doc_file_problem(path, base_text, ours_text, theirs_text, merged_text):
    """None when a resolved doc file is safe to leave to the skipped xUnit run."""
    if merged_text is None:
        if base_text is not None and theirs_text is None:
            return None  # the base branch deleted it, and its own CI ran without it
        return "%s was deleted by the merge" % path
    if has_conflict_marker(merged_text):
        return "%s still has a conflict marker" % path
    headings = heading_problems(base_text, ours_text, theirs_text, merged_text)
    if headings:
        return "%s: the resolution changed `## ` headings: %s" % (path, "; ".join(headings[:3]))
    # Only a pairing the resolution made: archive volumes keep some on purpose.
    both = sorted(set(open_and_struck_ids(merged_text))
                  - set(open_and_struck_ids(base_text)) - set(open_and_struck_ids(ours_text))
                  - set(open_and_struck_ids(theirs_text)))
    if both:
        return "%s heads an entry both open and struck: %s" % (path, ", ".join(both[:5]))
    if path == "CHANGELOG.md":
        problems = changelog_problems(merged_text)
        if problems:
            return "CHANGELOG.md would fail ChangelogEntryLengthTests: %s" % "; ".join(problems[:3])
    return None


def judge_step(conflicted, hand_edited):
    """None when every path a merge resolved or edited is a doc path, else why not.

    conflicted: paths the plain merge of the two parents could not resolve.
    hand_edited: paths where the merge commit differs from that plain merge
    (every resolved conflict, plus anything edited by hand in the merge).
    """
    code = sorted(p for p in set(conflicted) | set(hand_edited) if not is_doc_path(p))
    if code:
        return "the merge resolved or edited non-doc files: %s" % ", ".join(code[:5])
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
        problem = judge_step(conflicted, hand_edited)
        if problem:
            return "run", "%s: %s" % (commit[:9], problem)
        if hand_edited:
            merge_base = ops.merge_base(first, second)
            for path in hand_edited:
                problem = doc_file_problem(
                    path, ops.read(merge_base, path), ops.read(first, path),
                    ops.read(second, path), ops.read(commit, path))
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

    def merge_base(self, first, second):
        _, out = self._git("merge-base", first, second)
        return out.split()[0]

    def read(self, commit, path):
        """The file's text at a commit, or None when it does not exist there."""
        code, _ = self._git("cat-file", "-e", "%s:%s" % (commit, path), ok_codes=(0, 1, 128))
        if code != 0:
            return None
        _, out = self._git("cat-file", "blob", "%s:%s" % (commit, path))
        return out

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
        if not ours:
            return False
        # The newest run (check run ids only grow) decides, as for branch
        # protection: a later red or still running run of the same commit (a
        # reopen, a re-run) outweighs an older green one.
        newest = max(ours, key=lambda r: r.get("id") or 0)
        return newest.get("status") == "completed" and newest.get("conclusion") == "success"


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
