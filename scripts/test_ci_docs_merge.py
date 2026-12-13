"""Unit tests for scripts/ci_docs_merge.py: when a pull request head may skip the
C# CI jobs because it only merged the base branch over doc conflicts.

Run by the `arch` job of .github/workflows/tests.yml:
    python3 -m unittest discover -s scripts -p 'test_ci_*.py' -q
"""

import io
import os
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


class FakeOps:
    """A commit graph: parents, green set, base ancestry, and per-merge results."""

    def __init__(self, parents, green=(), in_base=(), merges=None, edits=None, markers=()):
        self._parents = parents
        self._green = set(green)
        self._in_base = set(in_base)
        self._merges = merges or {}
        self._edits = edits or {}
        self._markers = set(markers)

    def parents(self, commit):
        return list(self._parents.get(commit, []))

    def is_ancestor(self, ancestor, descendant):
        return ancestor in self._in_base

    def merge_tree(self, first, second):
        return "tree-%s-%s" % (first, second), list(self._merges.get((first, second), []))

    def diff_names(self, tree, commit):
        return list(self._edits.get(commit, []))

    def has_marker(self, commit, path):
        return (commit, path) in self._markers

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
                      markers={("h", "CHANGELOG.md")})
        decision, reason = dm.decide("h", "base", ops)
        self.assertEqual(decision, "run")
        self.assertIn("conflict marker", reason)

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
        self.write("CHANGELOG.md", "# Changelog\n\n- old entry\n")
        self.write("docs/dev/todo.md", "# Todo\n\n---\n\n## OLD: old item\n")
        self.write("Source/A.cs", "class A {}\n")
        self.commit("base")
        self.git("checkout", "-q", "-b", "pr")
        self.write("CHANGELOG.md", "# Changelog\n\n- pr entry\n- old entry\n")
        self.write("Source/B.cs", "class B {}\n")
        self.green = self.commit("pr")
        self.git("checkout", "-q", "main")
        self.write("CHANGELOG.md", "# Changelog\n\n- main entry\n- old entry\n")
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
        head = self.merge_main("# Changelog\n\n- pr entry\n- main entry\n- old entry\n")
        decision, reason = dm.decide(head, self.main, self.ops())
        self.assertEqual(decision, "skip", reason)
        self.assertIn("CHANGELOG.md", reason)

    def test_a_left_over_marker_runs(self):
        head = self.merge_main("# Changelog\n\n<<<<<<< HEAD\n- pr entry\n=======\n- main entry\n"
                               ">>>>>>> main\n- old entry\n")
        decision, reason = dm.decide(head, self.main, self.ops())
        self.assertEqual(decision, "run")
        self.assertIn("conflict marker", reason)

    def test_a_code_edit_in_the_merge_runs(self):
        self.git("merge", "-q", "--no-edit", "main")
        self.write("CHANGELOG.md", "# Changelog\n\n- pr entry\n- main entry\n- old entry\n")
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
        head = self.merge_main("# Changelog\n\n- pr entry\n- main entry\n- old entry\n")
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
