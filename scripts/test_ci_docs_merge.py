"""Unit tests for scripts/ci_docs_merge.py: when a pull request head may skip the
C# CI jobs because it only merged the base branch over doc conflicts.

Run by the `arch` job of .github/workflows/tests.yml:
    python3 -m unittest discover -s scripts -p 'test_ci_*.py' -q
"""

import io
import os
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
from contextlib import redirect_stdout
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import ci_docs_merge as dm  # noqa: E402


class DocPathTests(unittest.TestCase):
    def test_doc_paths(self):
        for path in ("CHANGELOG.md", "docs/dev/todo-and-known-bugs.md", "docs/dev/autotest-status.md",
                     "docs/dev/flight-profiles.md", "docs/roadmap.md"):
            self.assertTrue(dm.is_doc_path(path), path)

    def test_code_and_other_files_are_not_doc_paths(self):
        for path in ("Source/Parsek/Controllers/ParsekFlight.cs", "AGENTS.md", ".claude/CLAUDE.md",
                     "harness/README.md", "docs/pdf/parsek-design.pdf", "scripts/ci_docs_merge.py",
                     "sub/CHANGELOG.md", "docs/dev/notes.txt", ".github/workflows/tests.yml"):
            self.assertFalse(dm.is_doc_path(path), path)

    def test_conflict_markers(self):
        self.assertTrue(dm.has_conflict_marker("a\n<<<<<<< HEAD\nb\n"))
        self.assertTrue(dm.has_conflict_marker("a\n>>>>>>> origin/main\n"))
        self.assertTrue(dm.has_conflict_marker(">>>>>>>"))
        # A setext underline and quoted arrows are ordinary markdown.
        self.assertFalse(dm.has_conflict_marker("Title\n=======\n`>>>` warps there\n> quote\n"))
        self.assertFalse(dm.has_conflict_marker(""))


def changelog(*entries, sections=dm.CHANGELOG_MIN_VERSION_SECTIONS):
    """A CHANGELOG with the given entries under its newest section and enough old sections."""
    lines = ["# Changelog", "", "## 1.0.5", ""] + list(entries) + [""]
    for minor in range(sections - 1):
        lines += ["## 0.%d.0" % minor, "", "- **Old %d.** something." % minor, ""]
    return "\n".join(lines)


TODO = "# Todo\n\n---\n\n## OPEN-ONE: an open item\n\nText.\n"


class FakeOps:
    """A commit graph: parents, green set, base ancestry, per-merge results and file texts.

    A file a test does not name reads the same at every commit (a valid CHANGELOG
    or a small todo), so only the texts a test cares about need spelling out."""

    def __init__(self, parents, green=(), in_base=(), merges=None, edits=None, files=None):
        self._parents = parents
        self._green = set(green)
        self._in_base = set(in_base)
        self._merges = merges or {}
        self._edits = edits or {}
        self._files = files or {}

    def parents(self, commit):
        return list(self._parents.get(commit, []))

    def is_ancestor(self, ancestor, descendant):
        return ancestor in self._in_base

    def merge_tree(self, first, second):
        return "tree-%s-%s" % (first, second), list(self._merges.get((first, second), []))

    def diff_names(self, tree, commit):
        return list(self._edits.get(commit, []))

    def merge_base(self, first, second):
        return "mb"

    def read(self, commit, path):
        if (commit, path) in self._files:
            return self._files[(commit, path)]
        return changelog("- **Entry.** text.") if path == "CHANGELOG.md" else TODO

    def is_green(self, commit):
        return commit in self._green


class DecideTests(unittest.TestCase):
    def test_a_changelog_conflict_merge_over_a_green_head_skips(self):
        ops = FakeOps({"h": ["g", "m"]}, green={"g"}, in_base={"m"},
                      merges={("g", "m"): ["CHANGELOG.md"]}, edits={"h": ["CHANGELOG.md"]})
        decision, reason = dm.decide("h", "base", ops)
        self.assertEqual(decision, "skip")
        self.assertIn("CHANGELOG.md", reason)

    def test_a_clean_merge_of_the_base_skips(self):
        ops = FakeOps({"h": ["g", "m"]}, green={"g"}, in_base={"m"})
        self.assertEqual(dm.decide("h", "base", ops)[0], "skip")

    def test_a_chain_of_doc_merges_skips(self):
        ops = FakeOps({"h": ["h1", "m2"], "h1": ["g", "m1"]}, green={"g"}, in_base={"m1", "m2"},
                      merges={("h1", "m2"): ["docs/dev/todo-and-known-bugs.md"]},
                      edits={"h": ["docs/dev/todo-and-known-bugs.md"]})
        decision, reason = dm.decide("h", "base", ops)
        self.assertEqual(decision, "skip")
        self.assertIn("2 doc-only merge(s)", reason)

    def test_a_code_conflict_runs(self):
        ops = FakeOps({"h": ["g", "m"]}, green={"g"}, in_base={"m"},
                      merges={("g", "m"): ["CHANGELOG.md", "Source/Parsek/A.cs"]},
                      edits={"h": ["CHANGELOG.md", "Source/Parsek/A.cs"]})
        decision, reason = dm.decide("h", "base", ops)
        self.assertEqual(decision, "run")
        self.assertIn("Source/Parsek/A.cs", reason)

    def test_a_hand_edit_of_code_inside_the_merge_runs(self):
        # Clean merge, but the merge commit also changed code (a semantic-conflict fix).
        ops = FakeOps({"h": ["g", "m"]}, green={"g"}, in_base={"m"},
                      merges={("g", "m"): ["docs/dev/todo-and-known-bugs.md"]},
                      edits={"h": ["docs/dev/todo-and-known-bugs.md", "Source/Parsek/Controllers/ParsekFlight.cs"]})
        self.assertEqual(dm.decide("h", "base", ops)[0], "run")

    def test_a_conflict_in_the_agent_mirror_runs(self):
        ops = FakeOps({"h": ["g", "m"]}, green={"g"}, in_base={"m"},
                      merges={("g", "m"): [".claude/CLAUDE.md"]}, edits={"h": [".claude/CLAUDE.md"]})
        self.assertEqual(dm.decide("h", "base", ops)[0], "run")

    def test_a_left_over_conflict_marker_runs(self):
        ops = FakeOps({"h": ["g", "m"]}, green={"g"}, in_base={"m"},
                      merges={("g", "m"): ["CHANGELOG.md"]}, edits={"h": ["CHANGELOG.md"]},
                      files={("h", "CHANGELOG.md"): changelog("<<<<<<< HEAD", "- **A.** a", "=======",
                                                              "- **B.** b", ">>>>>>> main")})
        decision, reason = dm.decide("h", "base", ops)
        self.assertEqual(decision, "run")
        self.assertIn("conflict marker", reason)

    def doc_merge(self, path, base, ours, theirs, merged):
        return FakeOps({"h": ["g", "m"]}, green={"g"}, in_base={"m"},
                       merges={("g", "m"): [path]}, edits={"h": [path]},
                       files={("mb", path): base, ("g", path): ours, ("m", path): theirs, ("h", path): merged})

    def test_keep_both_todo_entries_skip(self):
        base = "# Todo\n\n---\n\n## OLD: old\n"
        ours = "# Todo\n\n---\n\n## ~~MINE~~: fixed\n\nFix.\n\n---\n\n## OLD: old\n"
        theirs = "# Todo\n\n---\n\n## ~~THEIRS~~: fixed\n\nFix.\n\n---\n\n## OLD: old\n"
        merged = ("# Todo\n\n---\n\n## ~~MINE~~: fixed\n\nFix.\n\n---\n\n## ~~THEIRS~~: fixed\n\nFix.\n"
                  "\n---\n\n## OLD: old\n")
        path = "docs/dev/todo-and-known-bugs.md"
        self.assertEqual(dm.decide("h", "base", self.doc_merge(path, base, ours, theirs, merged))[0], "skip")

    def test_a_resolution_that_drops_an_entry_runs(self):
        base = "## OLD: old\n"
        ours = "## MINE: new\n## OLD: old\n"
        theirs = "## THEIRS: new\n## OLD: old\n"
        path = "docs/dev/todo-and-known-bugs.md"
        decision, reason = dm.decide("h", "base", self.doc_merge(path, base, ours, theirs, "## MINE: new\n## OLD: old\n"))
        self.assertEqual(decision, "run")
        self.assertIn("## THEIRS: new", reason)

    def test_a_resolution_that_reopens_a_struck_entry_runs(self):
        # Main struck GAP-1 (a KnownGap id must head an OPEN entry); the resolution kept the open line.
        base = "## GAP-1: open\n## OLD: old\n"
        ours = "## MINE: new\n## GAP-1: open\n## OLD: old\n"
        theirs = "## ~~GAP-1~~: fixed\n## OLD: old\n"
        merged = "## MINE: new\n## GAP-1: open\n## OLD: old\n"
        path = "docs/dev/todo-and-known-bugs.md"
        decision, reason = dm.decide("h", "base", self.doc_merge(path, base, ours, theirs, merged))
        self.assertEqual(decision, "run")
        self.assertIn("GAP-1", reason)

    def test_a_resolution_that_strikes_an_entry_runs(self):
        base = "## GAP-1: open\n"
        ours = "## MINE: new\n## GAP-1: open\n"
        theirs = "## THEIRS: new\n## GAP-1: open\n"
        merged = "## MINE: new\n## THEIRS: new\n## ~~GAP-1~~: open\n"
        path = "docs/dev/todo-and-known-bugs.md"
        self.assertEqual(dm.decide("h", "base", self.doc_merge(path, base, ours, theirs, merged))[0], "run")

    def test_an_entry_kept_both_open_and_struck_runs(self):
        # One side struck X, the other edited its heading: the three-way rule keeps
        # both lines, which leaves the id open for a test that wants it closed.
        base = "## X-1: foo\n"
        ours = "## X-1: foo (more)\n"
        theirs = "## ~~X-1~~: foo\n"
        merged = "## X-1: foo (more)\n## ~~X-1~~: foo\n"
        path = "docs/dev/todo-and-known-bugs.md"
        decision, reason = dm.decide("h", "base", self.doc_merge(path, base, ours, theirs, merged))
        self.assertEqual(decision, "run")
        self.assertIn("both open and struck: X-1", reason)

    def test_a_pairing_a_side_already_had_is_not_new(self):
        # The archive volumes keep some ids both open and struck; keeping that skips.
        base = "## OLD: a\n## ~~OLD~~: b\n"
        ours = "## MINE: n\n## OLD: a\n## ~~OLD~~: b\n"
        theirs = "## THEIRS: n\n## OLD: a\n## ~~OLD~~: b\n"
        merged = "## MINE: n\n## THEIRS: n\n## OLD: a\n## ~~OLD~~: b\n"
        path = "docs/dev/done/todo-and-known-bugs-v11.md"
        self.assertEqual(dm.decide("h", "base", self.doc_merge(path, base, ours, theirs, merged))[0], "skip")

    def test_a_branch_with_the_old_lane_total_skips(self):
        # The branch recounted (3 -> 4) while main dropped the total from the heading.
        head, new = "## Test cases (all %d committed scenarios)\n## Rest\n", "## Test cases\n## Rest\n"
        path = "docs/dev/autotest-status.md"
        ops = self.doc_merge(path, head % 3, head % 4, new, new)
        self.assertEqual(dm.decide("h", "base", ops)[0], "skip")

    def test_a_doubled_or_dropped_lane_total_runs(self):
        head = "## Test cases (all %d committed scenarios)\n"
        path = "docs/dev/autotest-status.md"
        for merged in (head % 4 + head % 5, "## Rest\n"):
            ops = self.doc_merge(path, head % 3, head % 4, head % 4, merged)
            self.assertEqual(dm.decide("h", "base", ops)[0], "run", merged)

    def test_an_overlong_changelog_entry_runs(self):
        base = changelog("- **Old.** a")
        ours = changelog("- **Mine.** a", "- **Old.** a")
        theirs = changelog("- **Theirs.** a", "- **Old.** a")
        merged = changelog("- **Mine.** a", "  joined with theirs", "  and a third line", "- **Old.** a")
        decision, reason = dm.decide("h", "base", self.doc_merge("CHANGELOG.md", base, ours, theirs, merged))
        self.assertEqual(decision, "run")
        self.assertIn("ChangelogEntryLengthTests", reason)

    def test_a_truncated_changelog_runs(self):
        # Every heading the three sides share is kept, but the old sections are gone.
        full = changelog("- **Old.** a")
        merged = "# Changelog\n\n## 1.0.5\n\n- **Mine.** a\n- **Theirs.** a\n"
        ops = self.doc_merge("CHANGELOG.md", full, full, full, merged)
        self.assertEqual(dm.decide("h", "base", ops)[0], "run")

    def test_a_deleted_doc_runs(self):
        ops = self.doc_merge("docs/dev/autotest-status.md", "## A\n", "## A\n", "## A\n", None)
        self.assertEqual(dm.decide("h", "base", ops)[0], "run")

    def test_a_doc_the_base_deleted_skips(self):
        # The branch had edited it (docs/dev/flight-profiles.md, 2026-12-24).
        ops = self.doc_merge("docs/dev/flight-profiles.md", "a\n", "b\n", None, None)
        self.assertEqual(dm.decide("h", "base", ops)[0], "skip")

    def test_an_ordinary_commit_runs(self):
        ops = FakeOps({"h": ["g"]}, green={"g"})
        self.assertEqual(dm.decide("h", "base", ops)[0], "run")

    def test_a_doc_commit_on_top_of_a_doc_merge_runs(self):
        # Only merges qualify: a plain commit, even a docs one, can change what xUnit reads.
        ops = FakeOps({"h": ["h1"], "h1": ["g", "m"]}, green={"g"}, in_base={"m"})
        self.assertEqual(dm.decide("h", "base", ops)[0], "run")

    def test_merging_a_branch_that_is_not_in_the_base_runs(self):
        ops = FakeOps({"h": ["g", "other"]}, green={"g"}, in_base=set())
        decision, reason = dm.decide("h", "base", ops)
        self.assertEqual(decision, "run")
        self.assertIn("not in the base branch", reason)

    def test_a_merge_over_a_red_or_untested_commit_runs(self):
        ops = FakeOps({"h": ["g", "m"], "g": ["f"]}, green=set(), in_base={"m"})
        self.assertEqual(dm.decide("h", "base", ops)[0], "run")

    def test_a_re_run_of_a_green_head_runs(self):
        ops = FakeOps({"h": ["g", "m"]}, green={"g", "h"}, in_base={"m"})
        self.assertEqual(dm.decide("h", "base", ops)[0], "run")

    def test_the_walk_is_bounded(self):
        parents = {"c%d" % i: ["c%d" % (i + 1), "m"] for i in range(30)}
        ops = FakeOps(parents, green={"c30"}, in_base={"m"})
        self.assertEqual(dm.decide("c0", "base", ops, max_steps=5)[0], "run")
        self.assertEqual(dm.decide("c0", "base", ops, max_steps=30)[0], "skip")


class MainTests(unittest.TestCase):
    def test_an_error_runs_the_suite(self):
        with tempfile.TemporaryDirectory() as tmp:
            out = os.path.join(tmp, "out")
            env = {"HEAD_SHA": "h", "BASE_REF": "b", "GITHUB_REPOSITORY": "o/r", "GITHUB_TOKEN": "t",
                   "GITHUB_OUTPUT": out}
            with mock.patch.dict(os.environ, env, clear=False), \
                    mock.patch.object(dm, "decide", side_effect=RuntimeError("boom")), \
                    redirect_stdout(io.StringIO()):
                self.assertEqual(dm.main(), 0)
            with open(out, encoding="utf-8") as handle:
                text = handle.read()
        self.assertIn("csharp=run\n", text)
        self.assertIn("boom", text)

    def test_missing_inputs_run_the_suite(self):
        with tempfile.TemporaryDirectory() as tmp:
            out = os.path.join(tmp, "out")
            with mock.patch.dict(os.environ, {"HEAD_SHA": "", "BASE_REF": "", "GITHUB_OUTPUT": out}), \
                    redirect_stdout(io.StringIO()):
                dm.main()
            with open(out, encoding="utf-8") as handle:
                self.assertIn("csharp=run\n", handle.read())


REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TESTS_DIR = os.path.join(REPO, "Source", "Parsek.Tests")

# The xUnit files that read a doc path the skip covers (CHANGELOG.md, docs/**.md),
# and what ci_docs_merge.py checks in their place on a skipped run.
DOC_READING_XUNIT_FILES = {
    "ChangelogEntryLengthTests.cs": "changelog_problems (entry lengths, section count)",
    "LoadReconcilePolicyTests.cs": "heading_problems (a KnownGap id heads an open `## id:` entry)",
    "ContractTwinRuleTests.cs": "heading_problems (an entry stays struck, live or in done/)",
    "FlightForgeTests.cs": "heading_problems (the sections of route-and-loop-rules.md are its `## ` headings)",
    "MatrixRow.cs": "heading_problems (the same sections; a gap's owner heads an open `## id:` entry)",
    "LaunchPlannerTests.cs": "heading_problems (the same sections)",
    # Reads docs/dev/research/.../log-FxReentryRig.txt, not a .md: outside the skip's paths.
    "ReentryIntensityTests.cs": "nothing needed (reads a .txt)",
}


def _code_lines(path):
    """The file's lines with // comments and /* */ blocks removed (good enough for literals)."""
    with open(path, encoding="utf-8-sig") as handle:
        text = handle.read()
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.DOTALL)
    out = []
    for line in text.splitlines():
        stripped = line.lstrip()
        if stripped.startswith("//"):
            continue
        out.append(line)
    return out


class CSharpSyncTests(unittest.TestCase):
    """Keep the skip's doc checks in step with the xUnit tests it stands in for."""

    def test_the_changelog_rules_match_the_csharp_test(self):
        path = os.path.join(TESTS_DIR, "ChangelogEntryLengthTests.cs")
        with open(path, encoding="utf-8-sig") as handle:
            text = handle.read()

        def const(name):
            match = re.search(r"\b%s\s*=\s*(\d+)\s*;" % name, text)
            self.assertIsNotNone(match, "%s not found in %s" % (name, path))
            return int(match.group(1))

        self.assertEqual(const("MaxEntryLines"), dm.CHANGELOG_MAX_ENTRY_LINES)
        self.assertEqual(const("MaxEntryLinesFromShortRule"), dm.CHANGELOG_MAX_ENTRY_LINES_FROM_SHORT_RULE)
        self.assertEqual(const("LineWidth"), dm.CHANGELOG_LINE_WIDTH)
        self.assertEqual(const("MinVersionSections"), dm.CHANGELOG_MIN_VERSION_SECTIONS)
        match = re.search(r"ShortRuleFirstVersion\s*=\s*new Version\((\d+),\s*(\d+),\s*(\d+)\)", text)
        self.assertIsNotNone(match, "ShortRuleFirstVersion not found")
        self.assertEqual(tuple(int(g) for g in match.groups()), dm.CHANGELOG_SHORT_RULE_FIRST_VERSION)

    def test_the_committed_changelog_passes_the_transcribed_rules(self):
        with open(os.path.join(REPO, "CHANGELOG.md"), encoding="utf-8") as handle:
            self.assertEqual(dm.changelog_problems(handle.read()), [])

    def test_the_transcription_matches_the_csharp_unit_case(self):
        # FindOverlongEntries_CountsWrappedLines_InEverySection, line for line.
        wide = "- **Wide.** " + "x" * (dm.CHANGELOG_LINE_WIDTH * 5)
        text = "\n".join(["# Changelog", "", "## 1.0.4", "", "- **NewTwo.** a", "  b", "- **NewThree.** a",
                          "  b", "  c", "", "## 0.10.6", "", "### Fixed", "", "- **Short.** One line.",
                          "- **Five.** a", "  b", "  c", "  d", "  e", "- **Six.** a", "  b", "  c", "  d",
                          "  e", "  f", "", wide, "", "## 0.10.3", "", "- **Old.** a", "  b", "  c", "  d",
                          "  e", "  f"])
        problems = [p for p in dm.changelog_problems(text) if "version sections" not in p]
        self.assertEqual(len(problems), 4, problems)
        self.assertTrue(any("line 7: 3 lines" in p for p in problems), problems)
        self.assertEqual(sum("6 lines" in p for p in problems), 3, problems)

    def test_every_xunit_reader_of_a_doc_path_is_accounted_for(self):
        # "docs" as a Path.Combine part, or a literal that holds a docs/ path or
        # CHANGELOG.md anywhere (an interpolated or relative path); a plain
        # sentence naming a doc in an assertion message is not a read.
        literal = re.compile(r'"docs"|"[^"\s]*(?:docs/|CHANGELOG\.md)[^"\s]*"')
        readers = set()
        for root, _dirs, files in os.walk(TESTS_DIR):
            if os.sep + "bin" in root or os.sep + "obj" in root:
                continue
            for name in files:
                if name.endswith(".cs") and any(literal.search(line) for line in _code_lines(os.path.join(root, name))):
                    readers.add(name)
        self.assertEqual(
            readers, set(DOC_READING_XUNIT_FILES),
            "The xUnit files that name CHANGELOG.md or a docs path changed. A skipped run (scripts/"
            "ci_docs_merge.py) does not run them, so for a new reader make the doc-file check cover what it "
            "asserts, then list it in DOC_READING_XUNIT_FILES; drop a file that no longer reads docs.")


def _git_supports_write_tree():
    if shutil.which("git") is None:
        return False
    proc = subprocess.run(["git", "merge-tree", "-h"], stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    return b"--write-tree" in proc.stdout


@unittest.skipUnless(_git_supports_write_tree(), "needs git 2.38+ (merge-tree --write-tree)")
class RealGitTests(unittest.TestCase):
    """The git half of GitOps on a scratch repository; the checks API is faked."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.cwd = os.getcwd()
        os.chdir(self.tmp)
        self.git("init", "-q", "-b", "main")
        self.git("config", "user.email", "ci@example.invalid")
        self.git("config", "user.name", "ci")
        self.git("config", "commit.gpgsign", "false")
        self.write("CHANGELOG.md", changelog("- **Old.** a"))
        self.write("docs/dev/todo.md", "# Todo\n\n---\n\n## OLD: old item\n")
        self.write("Source/A.cs", "class A {}\n")
        self.commit("base")
        self.git("checkout", "-q", "-b", "pr")
        self.write("CHANGELOG.md", changelog("- **Pr.** a", "- **Old.** a"))
        self.write("Source/B.cs", "class B {}\n")
        self.green = self.commit("pr")
        self.git("checkout", "-q", "main")
        self.write("CHANGELOG.md", changelog("- **Main.** a", "- **Old.** a"))
        self.write("Source/A.cs", "class A { int x; }\n")
        self.main = self.commit("main moves")
        self.git("checkout", "-q", "pr")

    def tearDown(self):
        os.chdir(self.cwd)
        shutil.rmtree(self.tmp, ignore_errors=True)

    def git(self, *args):
        return subprocess.run(["git"] + list(args), check=False, stdout=subprocess.PIPE,
                              stderr=subprocess.PIPE).stdout.decode().strip()

    def write(self, path, text):
        os.makedirs(os.path.dirname(path) or ".", exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(text)

    def commit(self, message):
        self.git("add", "-A")
        self.git("commit", "-q", "-m", message)
        return self.git("rev-parse", "HEAD")

    def ops(self):
        ops = dm.GitOps("o/r", "t")
        green = {self.green}
        ops.is_green = lambda commit: commit in green
        return ops

    def merge_main(self, changelog):
        self.git("merge", "-q", "--no-edit", "main")
        self.write("CHANGELOG.md", changelog)
        self.git("add", "-A")
        self.git("commit", "-q", "--no-edit")
        return self.git("rev-parse", "HEAD")

    def test_a_resolved_changelog_conflict_skips(self):
        head = self.merge_main(changelog("- **Pr.** a", "- **Main.** a", "- **Old.** a"))
        decision, reason = dm.decide(head, self.main, self.ops())
        self.assertEqual(decision, "skip", reason)
        self.assertIn("CHANGELOG.md", reason)

    def test_a_left_over_marker_runs(self):
        head = self.merge_main(changelog("<<<<<<< HEAD", "- **Pr.** a", "=======", "- **Main.** a",
                                         ">>>>>>> main", "- **Old.** a"))
        decision, reason = dm.decide(head, self.main, self.ops())
        self.assertEqual(decision, "run")
        self.assertIn("conflict marker", reason)

    def test_a_code_edit_in_the_merge_runs(self):
        self.git("merge", "-q", "--no-edit", "main")
        self.write("CHANGELOG.md", changelog("- **Pr.** a", "- **Main.** a", "- **Old.** a"))
        self.write("Source/B.cs", "class B { A a; }\n")
        self.git("add", "-A")
        self.git("commit", "-q", "--no-edit")
        head = self.git("rev-parse", "HEAD")
        decision, reason = dm.decide(head, self.main, self.ops())
        self.assertEqual(decision, "run")
        self.assertIn("Source/B.cs", reason)

    def test_a_code_conflict_runs(self):
        # Reset the pull request to also edit A.cs, so the merge conflicts in code.
        self.write("Source/A.cs", "class A { int y; }\n")
        self.green = self.commit("pr edits A")
        head = self.merge_main(changelog("- **Pr.** a", "- **Main.** a", "- **Old.** a"))
        self.write("Source/A.cs", "class A { int x; int y; }\n")
        self.git("add", "-A")
        self.git("commit", "-q", "--amend", "--no-edit")
        head = self.git("rev-parse", "HEAD")
        decision, reason = dm.decide(head, self.main, self.ops())
        self.assertEqual(decision, "run")
        self.assertIn("Source/A.cs", reason)

    def test_a_merge_of_a_branch_outside_the_base_runs(self):
        self.git("checkout", "-q", "-b", "side", "main~1")
        self.write("Source/C.cs", "class C {}\n")
        self.commit("side")
        self.git("checkout", "-q", "pr")
        self.git("merge", "-q", "--no-edit", "side")
        head = self.git("rev-parse", "HEAD")
        decision, reason = dm.decide(head, self.main, self.ops())
        self.assertEqual(decision, "run")
        self.assertIn("not in the base branch", reason)


if __name__ == "__main__":
    unittest.main()
