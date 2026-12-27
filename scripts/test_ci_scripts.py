"""Unit tests for the CI helper scripts: scripts/ci_pick_runner.py (where the C#
jobs run), scripts/ci_unittest_shard.py (how the harness suite splits) and the
temp folder of scripts/cloud-test.sh.

Run by the `arch` job of .github/workflows/tests.yml:
    python3 -m unittest discover -s scripts -p 'test_ci_*.py' -q
"""

import io
import os
import shutil
import subprocess
import sys
import tempfile
import textwrap
import unittest
from contextlib import redirect_stderr, redirect_stdout
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import ci_pick_runner as pick  # noqa: E402
import ci_test_parts as parts  # noqa: E402
import ci_unittest_shard as shard  # noqa: E402

NOW = 1_764_550_000
SHARD_SCRIPT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "ci_unittest_shard.py")


class PickRunnerTests(unittest.TestCase):
    def test_fresh_heartbeat_picks_the_pc(self):
        runs_on, reason = pick.decide("", "%d 3 1" % (NOW - 30), False, NOW)
        self.assertEqual(runs_on, pick.PC_LABELS)
        self.assertIn("3 runner(s) online", reason)

    def test_the_old_on_value_is_automatic(self):
        self.assertEqual(pick.decide("on", "%d 1 0" % NOW, False, NOW)[0], pick.PC_LABELS)
        self.assertEqual(pick.decide("on", "%d 1 0" % (NOW - 600), False, NOW)[0], pick.CLOUD)

    def test_stale_heartbeat_picks_the_cloud(self):
        self.assertEqual(pick.decide("", "%d 3 0" % (NOW - pick.MAX_AGE_SECONDS), False, NOW)[0], pick.PC_LABELS)
        runs_on, reason = pick.decide("", "%d 3 0" % (NOW - pick.MAX_AGE_SECONDS - 1), False, NOW)
        self.assertEqual(runs_on, pick.CLOUD)
        self.assertIn("old", reason)

    def test_future_heartbeat_picks_the_cloud(self):
        self.assertEqual(pick.decide("", "%d 3 0" % (NOW + pick.MAX_FUTURE_SECONDS), False, NOW)[0], pick.PC_LABELS)
        self.assertEqual(pick.decide("", "%d 3 0" % (NOW + pick.MAX_FUTURE_SECONDS + 1), False, NOW)[0], pick.CLOUD)

    def test_missing_or_garbage_heartbeat_picks_the_cloud(self):
        for value in (None, "", "   ", "soon", "12x 3 0"):
            self.assertEqual(pick.decide("", value, False, NOW)[0], pick.CLOUD, value)

    def test_no_runner_online_picks_the_cloud(self):
        self.assertEqual(pick.decide("", "%d 0 0" % NOW, False, NOW)[0], pick.CLOUD)

    def test_a_pc_with_every_runner_busy_picks_the_cloud(self):
        runs_on, reason = pick.decide("", "%d 3 3" % (NOW - 23), False, NOW)
        self.assertEqual(runs_on, pick.CLOUD)
        self.assertIn("all 3 PC runner(s) busy", reason)
        self.assertEqual(pick.decide("", "%d 3 2" % (NOW - 23), False, NOW)[0], pick.PC_LABELS)
        self.assertEqual(pick.decide("force", "%d 3 3" % NOW, False, NOW)[0], pick.PC_LABELS)

    def test_a_bare_timestamp_counts_one_runner(self):
        self.assertEqual(pick.parse_heartbeat("%d" % NOW), (NOW, 1, 0))
        self.assertEqual(pick.decide("", "%d" % NOW, False, NOW)[0], pick.PC_LABELS)

    def test_overrides(self):
        fresh = "%d 3 0" % NOW
        self.assertEqual(pick.decide("off", fresh, False, NOW)[0], pick.CLOUD)
        self.assertEqual(pick.decide("OFF", fresh, False, NOW)[0], pick.CLOUD)
        self.assertEqual(pick.decide("force", None, False, NOW)[0], pick.PC_LABELS)

    def test_a_fork_always_goes_to_the_cloud(self):
        self.assertEqual(pick.decide("force", "%d 3 0" % NOW, True, NOW)[0], pick.CLOUD)

    def test_a_push_to_another_branch_leaves_the_pc_to_pull_requests(self):
        idle = "%d 3 0" % NOW
        runs_on, reason = pick.decide("", idle, False, NOW, is_branch_push=True)
        self.assertEqual(runs_on, pick.CLOUD)
        self.assertIn("pull requests", reason)
        self.assertEqual(pick.decide("", idle, False, NOW)[0], pick.PC_LABELS)
        self.assertEqual(pick.decide("force", idle, False, NOW, is_branch_push=True)[0], pick.PC_LABELS)

    def test_the_workflow_tells_the_pick_about_a_branch_push(self):
        root = os.path.dirname(os.path.dirname(SHARD_SCRIPT))
        with open(os.path.join(root, ".github", "workflows", "tests.yml"), encoding="utf-8") as f:
            lines = [line.strip() for line in f]
        self.assertIn("branches: [main, multiplayer]", lines)
        self.assertIn("IS_BRANCH_PUSH: ${{ github.event_name == 'push' && github.ref != 'refs/heads/main' }}", lines)

    def test_main_reads_the_branch_push(self):
        with tempfile.TemporaryDirectory() as tmp:
            out = os.path.join(tmp, "out")
            env = {"GITHUB_OUTPUT": out, "NOW": str(NOW), "PC_RUNNER_HEARTBEAT": "%d 2 0" % NOW,
                   "CI_LOCAL_RUNNER": "", "IS_FORK": "false", "IS_BRANCH_PUSH": "true"}
            with mock.patch.dict(os.environ, env, clear=False), redirect_stdout(io.StringIO()):
                self.assertEqual(pick.main(), 0)
            with open(out) as f:
                self.assertIn('runs_on="ubuntu-latest"\n', f.read())

    def test_main_writes_json_runs_on(self):
        with tempfile.TemporaryDirectory() as tmp:
            out = os.path.join(tmp, "out")
            env = {"GITHUB_OUTPUT": out, "NOW": str(NOW), "PC_RUNNER_HEARTBEAT": "%d 2 0" % NOW,
                   "CI_LOCAL_RUNNER": "", "IS_FORK": "false", "IS_BRANCH_PUSH": "false"}
            with mock.patch.dict(os.environ, env, clear=False), redirect_stdout(io.StringIO()):
                self.assertEqual(pick.main(), 0)
            with open(out) as f:
                text = f.read()
        self.assertIn('runs_on=["self-hosted", "parsek-pc"]\n', text)
        self.assertIn('runs_on_il="ubuntu-latest"\n', text)
        self.assertIn('xunit_parts=[1]\nxunit_machines=1\n', text)
        env["CI_LOCAL_RUNNER"] = "force"
        with tempfile.TemporaryDirectory() as tmp:
            env["GITHUB_OUTPUT"] = os.path.join(tmp, "out")
            with mock.patch.dict(os.environ, env, clear=False), redirect_stdout(io.StringIO()):
                pick.main()
            with open(env["GITHUB_OUTPUT"]) as f:
                self.assertIn('runs_on_il=["self-hosted", "parsek-pc"]\n', f.read())
        env["IS_FORK"] = "true"
        with tempfile.TemporaryDirectory() as tmp:
            env["GITHUB_OUTPUT"] = os.path.join(tmp, "out")
            with mock.patch.dict(os.environ, env, clear=False), redirect_stdout(io.StringIO()):
                pick.main()
            with open(env["GITHUB_OUTPUT"]) as f:
                text = f.read()
        self.assertIn('runs_on="ubuntu-latest"\n', text)
        self.assertIn('xunit_parts=[1, 2, 3]\nxunit_machines=3\n', text)


class ShardTests(unittest.TestCase):
    def test_shards_are_disjoint_and_cover_every_class(self):
        names = ["m%d.C%d" % (i % 7, i) for i in range(50)] + ["m0.C0"]
        for count in (1, 2, 3, 5):
            parts = [shard.shard_classes(names, i, count) for i in range(1, count + 1)]
            flat = [n for p in parts for n in p]
            self.assertEqual(sorted(flat), sorted(set(names)), count)
            self.assertEqual(len(flat), len(set(flat)), count)

    def test_weighted_shards_are_disjoint_cover_every_class_and_are_even(self):
        names = ["m%d.C%d" % (i % 7, i) for i in range(50)]
        weights = {"m0.C0": 20.0, "m1.C1": 20.0, "m2.C2": 11.0, "gone.Class": 99.0}
        for count in (1, 2, 3, 5):
            parts = [shard.shard_classes(names, i, count, weights, 0.5, {count: 4.0}) for i in range(1, count + 1)]
            self.assertEqual(sorted(n for p in parts for n in p), sorted(names), count)
        loads = [sum(weights.get(n, 0.5) for n in p) + (4.0 if i == 2 else 0.0)
                 for i, p in enumerate(shard.shard_classes(names, i, 3, weights, 0.5, {3: 4.0}) for i in (1, 2, 3))]
        self.assertLessEqual(max(loads) - min(loads), 0.5, loads)

    def test_the_committed_weights_split_the_real_suite_completely(self):
        root = os.path.dirname(os.path.dirname(SHARD_SCRIPT))
        with open(os.path.join(root, "scripts", "harness-shard-weights.txt"), encoding="utf-8") as f:
            weights, default, extra = shard.parse_weights(f.read())
        self.assertGreater(len(weights), 50)
        self.assertLessEqual(set(extra), {1, 2, 3})
        names = list(weights) + ["new_module.Class%d" % i for i in range(20)]
        parts = [shard.shard_classes(names, i, 3, weights, default, extra) for i in (1, 2, 3)]
        self.assertEqual(sorted(n for p in parts for n in p), sorted(names))

    def test_weights_files_parse_and_round_trip(self):
        text = "# a comment\n\ndefault 0.25\nshard 3 12.5\nm.A 3.0  # trailing\n"
        self.assertEqual(shard.parse_weights(text), ({"m.A": 3.0}, 0.25, {3: 12.5}))
        written = shard.render_weights({"m.A": 3.0, "m.B": 0.1, "m.C": 0.3}, {3: 12.5})
        self.assertEqual(shard.parse_weights(written), ({"m.A": 3.0}, 0.2, {3: 12.5}))
        with self.assertRaises(ValueError):
            shard.parse_weights("m.A three seconds\n")

    def test_a_run_writes_the_weights_it_measured_and_reads_them_back(self):
        with tempfile.TemporaryDirectory() as tmp:
            self._suite_dir(tmp)
            path = os.path.join(tmp, "weights.txt")
            with open(path, "w") as f:
                f.write("shard 2 7\n")
            code, _out, err = self._run(["-s", tmp, "--shard", "1/1", "-q", "--write-weights", path])
            self.assertEqual(code, 0, err)
            with open(path) as f:
                self.assertEqual(shard.parse_weights(f.read())[2], {2: 7.0})
            listed = []
            for i in (1, 2):
                code, out, err = self._run(["-s", tmp, "--shard", "%d/2" % i, "--list", "--weights", path])
                self.assertEqual(code, 0 if out else 2, err)
                listed += out.split()
            self.assertEqual(len(listed), 8)
            self.assertEqual(len(set(listed)), 8)

    def test_bad_shard_arguments_are_refused(self):
        for text in ("0/3", "4/3", "1/0", "x/3", "3"):
            with redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
                shard.main(["-s", ".", "--shard", text])

    def _suite_dir(self, tmp, broken=False):
        for i in range(4):
            with open(os.path.join(tmp, "test_m%d.py" % i), "w") as f:
                f.write(textwrap.dedent("""
                    import unittest
                    class A%d(unittest.TestCase):
                        def test_a(self): pass
                    class B%d(unittest.TestCase):
                        def test_b(self): pass
                    """ % (i, i)))
        if broken:
            with open(os.path.join(tmp, "test_broken.py"), "w") as f:
                f.write("import a_module_that_does_not_exist\n")

    def _run(self, argv):
        # A fresh process per run, as in CI: discovery imports the temp suite's
        # modules by name, and a second suite in this process would collide.
        done = subprocess.run([sys.executable, SHARD_SCRIPT] + argv,
                              capture_output=True, text=True, timeout=120)
        return done.returncode, done.stdout, done.stderr

    def test_listing_the_shards_gives_every_class_once(self):
        with tempfile.TemporaryDirectory() as tmp:
            self._suite_dir(tmp)
            listed = []
            for i in (1, 2, 3):
                code, out, _err = self._run(["-s", tmp, "-t", tmp, "--shard", "%d/3" % i, "--list"])
                self.assertEqual(code, 0)
                listed += out.split()
        self.assertEqual(len(listed), 8)
        self.assertEqual(len(set(listed)), 8)

    def test_an_import_failure_reds_its_shard(self):
        with tempfile.TemporaryDirectory() as tmp:
            self._suite_dir(tmp, broken=True)
            codes = [self._run(["-s", tmp, "-t", tmp, "--shard", "%d/2" % i, "-q"])[0] for i in (1, 2)]
        self.assertEqual(sorted(codes), [0, 1])

    def test_an_empty_shard_exits_2(self):
        with tempfile.TemporaryDirectory() as tmp:
            self._suite_dir(tmp)
            code, _out, err = self._run(["-s", tmp, "-t", tmp, "--shard", "9/9", "-q"])
        self.assertEqual(code, 2)
        self.assertIn("selected no tests", err)


def assert_runner_in_output_without_app_domain(case, root, runs):
    """-noappdomain needs the runner beside the tests: AppDomain.BaseDirectory,
    from which the tests climb to the repo root, is then the runner's folder."""
    out = os.path.join(root, "repo", "Source", "Parsek.Tests", "bin", "Debug", "net472")
    with open(os.path.join(root, "args.txt"), encoding="utf-8") as fh:
        lines = fh.read().splitlines()
    case.assertEqual(len(lines), runs)
    for line in lines:
        case.assertTrue(line.startswith(os.path.join(out, "xunit.console.exe") + " Parsek.Tests.dll "), line)
        case.assertIn(" -noappdomain ", line + " ")
    case.assertTrue(os.path.isfile(os.path.join(out, "xunit.console.exe")))


@unittest.skipIf(os.name == "nt", "runs the bash script with stub dotnet / mono programs")
class CloudTestTempFolderTests(unittest.TestCase):
    """The tests leave files in the temp folder; on the PC's CI runners /tmp is
    memory (todo CI-RUNNER-TMP-FILLS-MEMORY)."""

    def _run(self, root, mono_exit):
        def put(rel, text="", mode=0o644):
            path = os.path.join(root, rel)
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w", encoding="utf-8", newline="\n") as fh:
                fh.write(text)
            os.chmod(path, mode)

        here = os.path.dirname(os.path.abspath(__file__))
        os.makedirs(os.path.join(root, "repo", "scripts"))
        shutil.copy(os.path.join(here, "cloud-test.sh"), os.path.join(root, "repo", "scripts"))
        os.makedirs(os.path.join(root, "repo", "Source", "Parsek.Tests", "bin", "Debug", "net472"))
        put("ksp/KSP_x64_Data/Managed/Assembly-CSharp.dll")
        put("home/.nuget/packages/xunit.runner.console/2.4.2/tools/net472/xunit.console.exe")
        put("bin/dotnet", "#!/bin/sh\nexit 0\n", 0o755)
        put("bin/mono", "#!/bin/sh\nmkdir \"$TMPDIR/shadow\" && echo \"$TMPDIR\" > \"%s/tmpdir.txt\"\necho \"$*\" >> \"%s/args.txt\"\nexit %d\n"
            % (root, root, mono_exit), 0o755)
        job_temp = os.path.join(root, "job-temp")
        os.makedirs(job_temp)
        env = dict(os.environ, KSPDIR=os.path.join(root, "ksp"), HOME=os.path.join(root, "home"),
                   RUNNER_TEMP=job_temp, PATH=os.path.join(root, "bin") + os.pathsep + os.environ["PATH"])
        env.pop("CLOUD_TEST_BUILD_ONLY", None)
        env.pop("CLOUD_TEST_SHARDS", None)
        done = subprocess.run(["bash", os.path.join(root, "repo", "scripts", "cloud-test.sh")],
                              env=env, capture_output=True, text=True)
        with open(os.path.join(root, "tmpdir.txt"), encoding="utf-8") as fh:
            return done.returncode, fh.read().strip(), job_temp

    def test_the_run_gets_its_own_temp_folder_and_leaves_nothing(self):
        for mono_exit in (0, 3):
            with self.subTest(mono_exit=mono_exit), tempfile.TemporaryDirectory() as root:
                code, used, job_temp = self._run(root, mono_exit)
                self.assertEqual(code, mono_exit)
                self.assertEqual(os.path.dirname(used), job_temp)
                self.assertEqual(os.listdir(job_temp), [])
                assert_runner_in_output_without_app_domain(self, root, 1)


# A stand-in for `mono xunit.console.exe`: one result and one discovery report
# per shard, as Source/Parsek.Tests/TestShardFramework.cs writes them. The
# assembly has two cases unless STUB_DISCOVERED says otherwise; shard i runs
# class C<i>, and exits with STUB_EXIT_<i> (default 0).
STUB_MONO = """#!/bin/bash
xml=""
echo "$*" >> "%(root)s/args.txt"
while [ $# -gt 0 ]; do [ "$1" = "-xml" ] && xml="$2"; shift; done
i="${PARSEK_TEST_SHARD%%/*}"
mkdir "$TMPDIR/shadow" && echo "$TMPDIR" >> "%(root)s/tmpdirs.txt"
echo "$PARSEK_TEST_SHARD_WEIGHTS" > "%(root)s/weights.txt"
printf 'shard=%%s\\ndiscovered=%%s\\nselected=1\\nclasses=1\\nclass\\tC%%s\\t1\\n' \\
  "$PARSEK_TEST_SHARD" "${STUB_DISCOVERED:-2}" "$i" > "$PARSEK_TEST_SHARD_REPORT"
echo "<assemblies><assembly total='1' failed='0' skipped='0' time='1.5'><collection>" \\
  "<test name='C$i.M' type='C$i' method='M' time='0.5' result='Pass' /></collection></assembly></assemblies>" > "$xml"
echo "ran shard $PARSEK_TEST_SHARD"
code_var="STUB_EXIT_$i"
exit "${!code_var:-0}"
"""


@unittest.skipIf(os.name == "nt", "runs the bash script with stub dotnet / mono programs")
class CloudTestShardTests(unittest.TestCase):
    """CLOUD_TEST_SHARDS=N: N processes, each with its own temp folder, a
    coverage check over their reports and one merged results file."""

    def _run(self, root, shards, extra_env=None, args=None):
        def put(rel, text="", mode=0o644):
            path = os.path.join(root, rel)
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "w", encoding="utf-8", newline="\n") as fh:
                fh.write(text)
            os.chmod(path, mode)

        here = os.path.dirname(os.path.abspath(__file__))
        os.makedirs(os.path.join(root, "repo", "scripts"))
        for name in ("cloud-test.sh", "ci_test_shards.py"):
            shutil.copy(os.path.join(here, name), os.path.join(root, "repo", "scripts"))
        os.makedirs(os.path.join(root, "repo", "Source", "Parsek.Tests", "bin", "Debug", "net472"))
        put("ksp/KSP_x64_Data/Managed/Assembly-CSharp.dll")
        put("home/.nuget/packages/xunit.runner.console/2.4.2/tools/net472/xunit.console.exe")
        put("bin/dotnet", "#!/bin/sh\nexit 0\n", 0o755)
        put("bin/mono", STUB_MONO % {"root": root}, 0o755)
        job_temp = os.path.join(root, "job-temp")
        os.makedirs(job_temp)
        env = dict(os.environ, KSPDIR=os.path.join(root, "ksp"), HOME=os.path.join(root, "home"),
                   RUNNER_TEMP=job_temp, PATH=os.path.join(root, "bin") + os.pathsep + os.environ["PATH"],
                   CLOUD_TEST_SHARDS=shards)
        env.pop("CLOUD_TEST_BUILD_ONLY", None)
        env.pop("CLOUD_TEST_PART", None)
        env.update(extra_env or {})
        done = subprocess.run(["bash", os.path.join(root, "repo", "scripts", "cloud-test.sh")] + (args or []),
                              env=env, capture_output=True, text=True)
        return done, job_temp

    def test_every_shard_runs_in_its_own_temp_folder_and_the_results_merge(self):
        with tempfile.TemporaryDirectory() as root:
            out = os.path.join(root, "results.xml")
            done, job_temp = self._run(root, "2", args=["-xml", out])
            self.assertEqual(done.returncode, 0, done.stdout + done.stderr)
            self.assertIn("[shard 1/2] ran shard 1/2", done.stdout)
            self.assertIn("[shard 2/2] ran shard 2/2", done.stdout)
            self.assertIn("every discovered case was in exactly one shard", done.stdout)
            with open(os.path.join(root, "tmpdirs.txt"), encoding="utf-8") as fh:
                used = fh.read().split()
            self.assertEqual(len(set(used)), 2)
            assert_runner_in_output_without_app_domain(self, root, 2)
            self.assertEqual(os.listdir(job_temp), [])
            with open(os.path.join(root, "weights.txt"), encoding="utf-8") as fh:
                self.assertTrue(fh.read().strip().endswith("scripts/test-shard-weights.txt"))
            with open(out, encoding="utf-8") as fh:
                merged = fh.read()
            self.assertIn("C1.M", merged)
            self.assertIn("C2.M", merged)
            self.assertTrue(os.path.isfile(out + ".shard1.xml"))
            self.assertTrue(os.path.isfile(out + ".shard2.xml"))

    def test_a_failed_shard_fails_the_run(self):
        with tempfile.TemporaryDirectory() as root:
            done, _ = self._run(root, "2", {"STUB_EXIT_2": "3"})
            self.assertNotEqual(done.returncode, 0)
            self.assertIn("shard 2/2: exit 3", done.stdout)

    def test_a_case_no_shard_ran_fails_the_run(self):
        with tempfile.TemporaryDirectory() as root:
            done, _ = self._run(root, "2", {"STUB_DISCOVERED": "3"})
            self.assertNotEqual(done.returncode, 0)
            self.assertIn("COVERAGE", done.stdout)

    def test_machines_that_share_the_suite_run_every_shard_once(self):
        with tempfile.TemporaryDirectory() as root:
            uploads = os.path.join(root, "parts")
            for part in (1, 2):
                folder = os.path.join(uploads, "xunit-part-%d" % part)
                os.makedirs(folder)
                with tempfile.TemporaryDirectory() as machine:
                    out = os.path.join(folder, "r.xml")
                    done, _ = self._run(machine, "2", {"CLOUD_TEST_PART": "%d/2" % part, "STUB_DISCOVERED": "4"},
                                        args=["-xml", out])
                self.assertEqual(done.returncode, 0, done.stdout + done.stderr)
                for index in (2 * part - 1, 2 * part):
                    self.assertIn("[shard %d/4] ran shard %d/4" % (index, index), done.stdout)
                    self.assertTrue(os.path.isfile("%s.shard%d.report.txt" % (out, index)))
                    self.assertTrue(os.path.isfile("%s.shard%d.xml" % (out, index)))
                self.assertNotIn("every discovered case was in", done.stdout)
            with redirect_stdout(io.StringIO()) as said:
                self.assertEqual(parts.main([uploads, "--parts", "2", "--shards", "2"]), 0, said.getvalue())

    def test_a_failed_shard_of_a_later_machine_fails_it(self):
        with tempfile.TemporaryDirectory() as root:
            done, _ = self._run(root, "2", {"CLOUD_TEST_PART": "2/2", "STUB_DISCOVERED": "4", "STUB_EXIT_4": "1"})
            self.assertNotEqual(done.returncode, 0)
            self.assertIn("shard 4/4: exit 1", done.stdout)

    def test_a_bad_part_is_refused(self):
        for part in ("3/2", "0/2", "2", "a/b", "1/2/3"):
            with self.subTest(part=part), tempfile.TemporaryDirectory() as root:
                done, _ = self._run(root, "2", {"CLOUD_TEST_PART": part})
                self.assertEqual(done.returncode, 2)
                self.assertIn("CLOUD_TEST_PART must be P/M", done.stderr)

    def test_a_bad_shard_count_or_result_format_is_refused(self):
        with tempfile.TemporaryDirectory() as root:
            done, _ = self._run(root, "two")
            self.assertEqual(done.returncode, 2)
            self.assertIn("CLOUD_TEST_SHARDS must be a whole number", done.stderr)
        with tempfile.TemporaryDirectory() as root:
            done, _ = self._run(root, "2", args=["-html", os.path.join(root, "r.html")])
            self.assertEqual(done.returncode, 2)
            self.assertIn("-html is not supported", done.stderr)


if __name__ == "__main__":
    unittest.main()
