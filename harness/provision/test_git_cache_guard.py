"""Source-cache git commands stay inside the cache clone.

A cache folder whose ``.git`` is empty (an interrupted clone, a partial copy)
once let git walk up into the enclosing Parsek worktree: provision then read
that repository's origin, re-pointed it at the kRPC fork and fetched the fork's
branches and tags into the shared Parsek repo (todo
PROVISION-GIT-CACHE-WALKS-UP). These cells build a throwaway outer repository
with a broken cache folder inside it and prove every cache git call refuses to
touch the outer one. They need the ``git`` executable and no network.

    python -m unittest discover -s harness/provision
"""

import os
import shutil
import subprocess
import tempfile
import unittest

import provision

OUTER_ORIGIN = "https://example.invalid/outer/Parsek.git"
PINNED_ORIGIN = "https://example.invalid/fork/KRPC.MechJeb.git"


def _git(cwd, *args):
    # The inherited repo-redirect variables are dropped here too: under a
    # `git bisect run` step GIT_DIR names the real repository, and an unscrubbed
    # `init` in setUp would rewrite that repository's config.
    return subprocess.run(["git", "-C", cwd] + list(args),
                          capture_output=True, text=True, check=True,
                          env=provision._git_env_without_repo_overrides())


@unittest.skipUnless(shutil.which("git"), "git executable not on PATH")
class GitCacheGuardTests(unittest.TestCase):

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-git-guard-")
        self.outer = os.path.join(self.tmp, "outer")
        os.makedirs(self.outer)
        _git(self.outer, "init", "-q")
        _git(self.outer, "remote", "add", "origin", OUTER_ORIGIN)
        self.cache = os.path.join(self.outer, "harness", "provision", ".cache", "krpc-src")
        os.makedirs(os.path.join(self.cache, ".git"))  # the empty .git the incident left

    def tearDown(self):
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _outer_origin(self):
        return _git(self.outer, "config", "--get", "remote.origin.url").stdout.strip()

    def test_a_folder_with_an_empty_dot_git_is_not_its_own_repo(self):
        self.assertFalse(provision._git_is_own_repo(self.cache))

    def test_a_missing_folder_is_not_its_own_repo(self):
        self.assertFalse(provision._git_is_own_repo(os.path.join(self.tmp, "absent")))

    def test_a_real_clone_root_is_its_own_repo(self):
        real = os.path.join(self.tmp, "real")
        os.makedirs(real)
        _git(real, "init", "-q")
        self.assertTrue(provision._git_is_own_repo(real))

    def test_a_subfolder_of_a_repo_is_not_its_own_repo(self):
        sub = os.path.join(self.outer, "harness")
        self.assertTrue(os.path.isdir(sub))
        os.makedirs(os.path.join(sub, ".git"), exist_ok=True)
        self.assertFalse(provision._git_is_own_repo(sub))

    def test_read_probes_never_read_the_outer_repo(self):
        _git(self.outer, "-c", "user.name=t", "-c", "user.email=t@t",
             "commit", "--allow-empty", "-q", "-m", "x")
        outer_head = _git(self.outer, "rev-parse", "HEAD").stdout.strip()
        self.assertFalse(provision._git_has_commit(self.cache, outer_head))
        self.assertFalse(provision._git_origin_matches(self.cache, OUTER_ORIGIN))
        self.assertEqual(provision.git_peel_commit(self.cache, "HEAD"), "")

    def test_set_url_and_fetch_fail_instead_of_rewriting_the_outer_repo(self):
        res = provision._git_in(self.cache, ["remote", "set-url", "origin", PINNED_ORIGIN],
                                capture_output=True, text=True)
        self.assertNotEqual(res.returncode, 0)
        res = provision._git_in(self.cache, ["fetch", "--tags", "--force", "origin"],
                                capture_output=True, text=True)
        self.assertNotEqual(res.returncode, 0)
        self.assertEqual(self._outer_origin(), OUTER_ORIGIN)

    def test_without_the_guard_git_would_have_walked_up(self):
        # Negative control: the bare call the guard replaces does reach the outer repo.
        res = subprocess.run(["git", "-C", self.cache, "config", "--get", "remote.origin.url"],
                             capture_output=True, text=True)
        self.assertEqual(res.stdout.strip(), OUTER_ORIGIN)

    def test_an_inherited_git_dir_never_redirects_a_cache_command(self):
        # `git bisect run` started in a linked worktree exports GIT_DIR to its
        # step; GIT_DIR beats -C, so without the env scrub a provision run from
        # a bisect step re-pointed and fetched into the shared Parsek repo.
        real = os.path.join(self.outer, "harness", "provision", ".cache", "real-src")
        os.makedirs(real)
        _git(real, "init", "-q")
        _git(real, "remote", "add", "origin", "https://example.invalid/stale.git")
        _git(real, "-c", "user.name=t", "-c", "user.email=t@t",
             "commit", "--allow-empty", "-q", "-m", "cache")
        real_head = _git(real, "rev-parse", "HEAD").stdout.strip()
        outer_git = os.path.join(self.outer, ".git")
        saved = {k: os.environ.get(k) for k in ("GIT_DIR", "GIT_WORK_TREE")}
        os.environ["GIT_DIR"] = outer_git
        os.environ["GIT_WORK_TREE"] = self.outer
        try:
            leaked = subprocess.run(["git", "-C", real, "config", "--get", "remote.origin.url"],
                                    capture_output=True, text=True)
            self.assertEqual(leaked.stdout.strip(), OUTER_ORIGIN)  # the hazard is real
            self.assertTrue(provision._git_is_own_repo(real))
            res = provision._git_in(real, ["remote", "set-url", "origin", PINNED_ORIGIN],
                                    capture_output=True, text=True)
            self.assertEqual(res.returncode, 0)
            self.assertTrue(provision._git_origin_matches(real, PINNED_ORIGIN))
            self.assertEqual(provision._git_head(real), real_head)
        finally:
            for k, v in saved.items():
                if v is None:
                    os.environ.pop(k, None)
                else:
                    os.environ[k] = v
        self.assertEqual(self._outer_origin(), OUTER_ORIGIN)
        self.assertEqual(_git(real, "config", "--get", "remote.origin.url").stdout.strip(),
                         PINNED_ORIGIN)


    def test_a_dot_git_borrowing_another_repos_common_dir_is_not_its_own_repo(self):
        # A copied linked-worktree admin folder: show-toplevel is the cache, but
        # config and refs live in the outer repository.
        _git(self.outer, "-c", "user.name=t", "-c", "user.email=t@t",
             "commit", "-q", "--allow-empty", "-m", "init")
        dot = os.path.join(self.cache, ".git")
        with open(os.path.join(dot, "commondir"), "w") as f:
            f.write(os.path.join(self.outer, ".git") + "\n")
        with open(os.path.join(dot, "HEAD"), "w") as f:
            f.write("ref: refs/heads/master\n")
        self.assertFalse(provision._git_is_own_repo(self.cache))
        self.assertEqual(self._outer_origin(), OUTER_ORIGIN)

    def test_the_test_helper_ignores_an_inherited_git_dir(self):
        saved = os.environ.get("GIT_DIR")
        os.environ["GIT_DIR"] = os.path.join(self.outer, ".git")
        try:
            probe = os.path.join(self.tmp, "probe")
            os.makedirs(probe)
            _git(probe, "init", "-q")
        finally:
            if saved is None:
                os.environ.pop("GIT_DIR", None)
            else:
                os.environ["GIT_DIR"] = saved
        self.assertTrue(os.path.isdir(os.path.join(probe, ".git")))
        self.assertEqual(_git(self.outer, "config", "--get", "core.bare").stdout.strip(), "false")


if __name__ == "__main__":
    unittest.main()
