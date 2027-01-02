"""Unit tests for scripts/ci_runner_scaler.py (how many PC runners take jobs).

Run by the `arch` job of .github/workflows/tests.yml:
    python3 -m unittest discover -s scripts -p 'test_ci_*.py' -q
"""

import io
import os
import sys
import tempfile
import unittest
from contextlib import redirect_stdout
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import ci_runner_scaler as scaler  # noqa: E402

NOW = 1_798_312_000
AUTO = r"C:\Users\x\Code\Parsek\automation\%s\KSP_x64.exe"
# WSL with no job: what the PC showed on 2026-12-26.
IDLE_WSL = {"total": 15992, "used": 960, "jobs": 80}


def windows(free, resident, *ksp, commit=30000):
    return {"free": free, "commit_free": commit, "vm_resident": resident, "vm_commit": resident + 900,
            "ksp": list(ksp), "release": False, "testhosts": 0}


def runner(n, online=True, busy=False, labelled=True):
    return {"id": 20 + n, "name": "parsek-pc-%d" % n, "online": online, "busy": busy, "labelled": labelled}


def games(count, mb=3950):
    names = ["stock-minimal", "stock-minimal-2", "stock-minimal-3"][:count]
    return [(mb, AUTO % n) for n in names], set(names)


class CapacityTests(unittest.TestCase):
    def fits(self, win, wsl, used):
        return scaler.fitting(scaler.capacity(win, wsl, used)[1], 3)

    def test_the_measured_evening_has_room_for_one_small_job(self):
        ksp, used = games(3)
        self.assertEqual(self.fits(windows(6950, 990, *ksp, commit=17100), IDLE_WSL, used), (1, 3))

    def test_the_answer_is_the_same_while_the_job_runs(self):
        ksp, used = games(3)
        for free, held, wsl_used, jobs in ((3413, 4380, 3794, 2900), (3093, 4912, 4500, 3600),
                                           (3629, 4809, 4295, 3420)):
            wsl = {"total": 15992, "used": wsl_used, "jobs": jobs}
            self.assertEqual(self.fits(windows(free, held, *ksp, commit=13500), wsl, used), (1, 3), free)

    def test_fewer_games_make_room_for_a_larger_job_or_a_second_runner(self):
        for count, expected in ((2, (1, 5)), (1, (2, 3)), (0, (2, 4))):
            ksp, used = games(count)
            free = 6950 + (3 - count) * 3950
            self.assertEqual(self.fits(windows(free, 990, *ksp), IDLE_WSL, used), expected, count)

    def test_a_leased_copy_between_two_lanes_counts_in_full(self):
        ksp, used = games(3)
        closed = windows(6950 + 3950, 990, *ksp[:2])
        self.assertEqual(self.fits(closed, IDLE_WSL, used), (1, 3))
        self.assertEqual(self.fits(closed, IDLE_WSL, {"stock-minimal", "stock-minimal-2"}), (1, 5))

    def test_a_loading_game_counts_what_it_will_still_take(self):
        loading = [(1000, AUTO % "stock-minimal")]
        self.assertEqual(scaler.ksp_growth(loading, {"stock-minimal"}), (2800, 6926))
        self.assertEqual(scaler.ksp_growth([(4800, AUTO % "stock-minimal")], set()), (0, 0))

    def test_the_players_game_keeps_more(self):
        self.assertEqual(scaler.ksp_growth([(3500, r"D:\Steam\Kerbal Space Program\KSP_x64.exe")], set())[0], 6000)

    def test_the_copy_of_the_players_install_counts_at_its_own_size(self):
        self.assertEqual(scaler.ksp_growth([], {"steam-mirror"}), (9500, 16000))
        self.assertEqual(scaler.ksp_growth([(9500, AUTO % "steam-mirror")], {"steam-mirror"}), (0, 0))
        self.assertEqual(scaler.ksp_growth([], {"stock-minimal", "modded-usi"})[0], 3800 + 5500)

    def test_the_commit_limit_counts_too(self):
        self.assertEqual(self.fits(windows(20000, 990, commit=4000), IDLE_WSL, set()), (0, 0))

    def test_the_release_build_keeps_its_memory_from_the_start(self):
        win = dict(windows(18700, 990), release=True)
        before = scaler.capacity(win, IDLE_WSL, set())[0]["memory"]
        self.assertEqual(before, 18700 + 110 - 10000 - 1200)
        running = dict(win, free=18700 - 8000, testhosts=8000)
        self.assertEqual(scaler.capacity(running, IDLE_WSL, set())[0]["memory"], before)
        self.assertGreaterEqual(before, scaler.need((1, scaler.RELEASE_SHARDS)) + scaler.UP_SLACK_MB)

    def test_other_work_in_wsl_is_not_room_for_a_job(self):
        busy = {"total": 15992, "used": 9000, "jobs": 80}
        self.assertEqual(self.fits(windows(12000, 9500), busy, set()), (1, 3))


class DecideTests(unittest.TestCase):
    def test_down_is_immediate(self):
        room = scaler.need((1, 3))
        self.assertEqual(scaler.decide(room, 3, (2, 4), 1), ((1, 3), 0))
        self.assertEqual(scaler.decide(room - 1, 3, (1, 5), 0), ((0, 0), 0))
        self.assertEqual(scaler.decide(-5000, 3, (1, 3), 0), ((0, 0), 0))

    def test_up_needs_two_readings_and_room_to_spare(self):
        room = scaler.need((1, 5)) + scaler.UP_SLACK_MB
        self.assertEqual(scaler.decide(room, 3, (1, 3), 0), ((1, 3), 1))
        self.assertEqual(scaler.decide(room, 3, (1, 3), 1), ((1, 5), 0))
        self.assertEqual(scaler.decide(room - 1, 3, (1, 4), 1), ((1, 4), 0))
        self.assertEqual(scaler.decide(room, 3, (0, 0), 1), ((1, 5), 0))

    def test_a_reading_at_the_edge_changes_nothing(self):
        self.assertEqual(scaler.decide(scaler.need((1, 5)) + 10, 3, (1, 5), 0), ((1, 5), 0))

    def test_never_more_than_allowed(self):
        self.assertEqual(scaler.fitting(10 ** 6, 3), (3, scaler.MAX_SHARDS))
        self.assertEqual(scaler.decide(10 ** 6, 1, (2, 4), 0, 3), ((1, 3), 0))

    def test_a_second_runner_only_when_both_stay_fast(self):
        self.assertEqual(scaler.fitting(scaler.need((2, 3)), 3), (2, 3))
        self.assertEqual(scaler.fitting(scaler.need((2, 3)) - 1, 3), (1, 6))

    def test_a_job_is_never_smaller_than_its_build(self):
        self.assertEqual(scaler.job_mb(1), scaler.JOB_BUILD_MB)
        self.assertGreater(scaler.job_mb(3), scaler.JOB_BUILD_MB)


class ScaleTests(unittest.TestCase):
    """`scale` with every reading and every call replaced."""

    def scale(self, room, state, runners, limits, release=False, most=3, wanted=0):
        with tempfile.TemporaryDirectory() as tmp:
            calls = []

            def ran(cmd, timeout=30):
                calls.append(" ".join(cmd[-2:]))
                return ""
            patches = {"MOST_RUNNERS": most, "read_room_wanted": lambda now: wanted,
                       "STATE_FILE": os.path.join(tmp, "s", "state"), "SHARDS_FILE": os.path.join(tmp, "s", "shards"),
                       "read_runners": lambda: runners, "read_wsl": lambda names: IDLE_WSL,
                       "read_windows": lambda: dict(windows(0, 0), release=release),
                       "read_json_files": lambda *a: {}, "capacity": lambda *a: ({}, room), "local_mode": lambda: "on",
                       "held": lambda mode: "", "gh_api": lambda path, *a: calls.append(a[1] + " " + path),
                       "read_limit": limits.get, "run": ran}
            with mock.patch.multiple(scaler, **patches), redirect_stdout(io.StringIO()):
                scaler.write_file(scaler.STATE_FILE, '{"runners": %d, "shards": %d, "streak": 1}' % state)
                scaler.scale(False)
                with open(scaler.SHARDS_FILE) as f:
                    return scaler.read_state()[0], int(f.read()), calls

    def test_no_room_leaves_the_fewest_processes_to_a_job_that_still_builds(self):
        plan, shards, calls = self.scale(1000, (1, 6), [runner(1, busy=True)], {"parsek-pc-1": 11900})
        self.assertEqual((plan, shards), ((0, 0), scaler.FEWEST_SHARDS))
        self.assertEqual(calls, ["DELETE actions/runners/21/labels/parsek-pc"])

    def test_a_busy_runner_gets_the_limits_of_a_larger_job_and_keeps_them(self):
        plan, shards, calls = self.scale(12000, (1, 3), [runner(1, busy=True)], {"parsek-pc-1": 6500})
        self.assertEqual((plan, shards, calls), ((1, 6), 6, ["MemoryHigh=11900M MemoryMax=13900M"]))
        self.assertEqual(self.scale(6000, (1, 6), [runner(1, busy=True)], {"parsek-pc-1": 11900})[2], [])
        self.assertEqual(self.scale(6000, (1, 6), [runner(1)], {"parsek-pc-1": 11900})[2],
                         ["MemoryHigh=6500M MemoryMax=8500M"])

    def test_no_second_runner_beside_a_job_that_started_large(self):
        pair = [runner(1, busy=True), runner(2, labelled=False)]
        limits = {"parsek-pc-1": 11900, "parsek-pc-2": 6144}
        self.assertEqual(self.scale(15242, (1, 6), pair, limits)[:2], ((1, 6), 6))
        pair[0] = runner(1)
        plan, shards, calls = self.scale(15242, (1, 6), pair, limits)
        self.assertEqual((plan, shards), ((2, 4), 4))
        self.assertIn("POST actions/runners/22/labels", calls)

    def test_an_idle_runner_leaves_when_the_running_job_was_started_too_large_for_two(self):
        pair = [runner(1, busy=True), runner(2)]
        limits = {"parsek-pc-1": 8300, "parsek-pc-2": 8300}
        for before in ((2, 4), (2, 3)):
            plan, shards, calls = self.scale(11100, before, pair, limits)
            self.assertEqual((plan, shards), ((1, 3), 3))
            self.assertIn("DELETE actions/runners/22/labels/parsek-pc", calls)
        self.assertEqual(self.scale(12800, (2, 4), pair, limits)[0], (2, 3))
        pair[1] = runner(2, labelled=False)
        for room in (12700, 12810, 13090):
            self.assertEqual(self.scale(room, (1, 3), pair, limits)[0], (1, 3), "comes back with room to spare only")
        self.assertEqual(self.scale(13200, (1, 3), pair, limits)[0], (2, 3))
        pair[0] = runner(1)
        self.assertEqual(self.scale(11300, (1, 3), pair, limits)[0], (2, 3))

    def test_two_running_jobs_do_not_grow_when_one_runner_loses_the_label(self):
        pair = [runner(1, busy=True), runner(2, busy=True)]
        limits = {"parsek-pc-1": 8300, "parsek-pc-2": 8300}
        self.assertEqual(self.scale(13910, (2, 4), pair, limits), ((2, 3), 3, []))
        self.assertEqual(self.scale(10950, (2, 4), pair, limits),
                         ((1, 6), 2, ["DELETE actions/runners/22/labels/parsek-pc"]))
        pair[1] = runner(2, busy=True, labelled=False)
        for before in ((0, 0), (1, 3), (1, 5), (1, 6)):
            plan, shards, calls = self.scale(10950, before, pair, limits)
            self.assertLessEqual(2 * scaler.job_mb(shards), 10950)
            self.assertEqual([c for c in calls if "Memory" in c], [])
        pair[1] = runner(2, labelled=False)
        self.assertEqual(self.scale(10950, (1, 6), pair, limits)[1], 6)


    def test_one_job_at_a_time_however_much_is_free(self):
        self.assertEqual(scaler.MOST_RUNNERS, 1)
        pair = [runner(1, busy=True), runner(2, labelled=False)]
        limits = {"parsek-pc-1": 8300, "parsek-pc-2": 8300}
        plan, _, calls = self.scale(30000, (1, 6), pair, limits, most=1)
        self.assertEqual(plan, (1, 6))
        self.assertEqual([c for c in calls if "labels" in c], [])
        # The second runner finishes the job it has and gets no other.
        both = [runner(1, busy=True), runner(2, busy=True)]
        plan, _, calls = self.scale(30000, (2, 4), both, limits, most=1)
        self.assertEqual(plan[0], 1)
        self.assertEqual([c for c in calls if "labels" in c], ["DELETE actions/runners/22/labels/parsek-pc"])
        # While only the second is busy it holds the one label: no job starts beside it.
        late = [runner(1), runner(2, busy=True, labelled=False)]
        calls = self.scale(30000, (1, 6), late, limits, most=1)[2]
        self.assertEqual([c for c in calls if "labels" in c],
                         ["DELETE actions/runners/21/labels/parsek-pc", "POST actions/runners/22/labels"])

    def test_a_waiting_flight_keeps_its_memory(self):
        one, limits = [runner(1)], {"parsek-pc-1": 8300}
        self.assertEqual(self.scale(12000, (1, 3), one, limits, most=1, wanted=9216)[0], (0, 0))
        self.assertEqual(self.scale(16000, (1, 3), one, limits, most=1, wanted=9216)[0], (1, 3))
        # 10.2 GB are free once the job ends: the flight fits.
        self.assertEqual(self.scale(9000, (1, 4), one, limits, most=1, wanted=9216)[0], (0, 0))
        self.assertEqual(self.scale(7900, (1, 3), one, limits, most=1, wanted=9216)[0], (1, 4),
                         "a flight that would not fit without the job either keeps no room")


class LabelTests(unittest.TestCase):
    def test_a_busy_runner_keeps_its_label_before_an_idle_one(self):
        runners = [runner(1), runner(2, busy=True), runner(3)]
        self.assertEqual(scaler.plan_labels(runners, 1), ([], ["parsek-pc-1", "parsek-pc-3"], []))

    def test_no_room_takes_the_label_from_a_busy_runner_too(self):
        self.assertEqual(scaler.plan_labels([runner(1, busy=True)], 0), ([], ["parsek-pc-1"], []))

    def test_an_offline_runner_is_started_first_and_labelled_when_it_is_online(self):
        runners = [runner(1), runner(2, online=False), runner(3, online=False)]
        self.assertEqual(scaler.plan_labels(runners, 2), ([], ["parsek-pc-2", "parsek-pc-3"], ["parsek-pc-2"]))
        runners[1] = runner(2, labelled=False)
        self.assertEqual(scaler.plan_labels(runners, 2), (["parsek-pc-2"], ["parsek-pc-3"], []))

    def test_nothing_to_do(self):
        runners = [runner(1), runner(2, online=False, labelled=False)]
        self.assertEqual(scaler.plan_labels(runners, 1), ([], [], []))


class ReadingTests(unittest.TestCase):
    def test_windows_probe(self):
        text = "mem|7116800|17510400\r\nvm|1038090240|1950351360\r\nksp|4152360960|%s\r\nend\r\n" % (AUTO % "stock-minimal-2")
        self.assertEqual(scaler.parse_windows(text), {
            "free": 6950, "commit_free": 17100, "vm_resident": 990, "vm_commit": 1860, "ksp": [(3960, AUTO % "stock-minimal-2")],
            "release": False, "testhosts": 0})
        read = scaler.parse_windows(text.replace("end", "testhost|2097152000\r\ntesthost|1048576000\r\nrelease\r\nend"))
        self.assertEqual((read["release"], read["testhosts"]), (True, 3000))
        self.assertEqual(scaler.ksp_slot(AUTO % "stock-minimal-2"), "stock-minimal-2")
        self.assertIsNone(scaler.ksp_slot(r"C:\Users\x\Code\Parsek\Kerbal Space Program\KSP_x64.exe"))

    def test_a_cut_off_probe_is_an_error(self):
        for text in ("", "end", "mem|7116800|17510400\n"):
            with self.assertRaises(ValueError):
                scaler.parse_windows(text)

    def test_the_wanted_room_counts_while_it_is_fresh(self):
        with tempfile.TemporaryDirectory() as tmp, mock.patch.object(scaler, "UMBRELLA", tmp):
            self.assertEqual(scaler.read_room_wanted(NOW), 0)
            path = os.path.join(tmp, "automation", scaler.ROOM_WANTED_FILE)
            scaler.write_file(path, "9216\n")
            os.utime(path, (NOW - 60, NOW - 60))
            self.assertEqual(scaler.read_room_wanted(NOW), 9216)
            self.assertEqual(scaler.read_room_wanted(NOW + 60), 0)
            scaler.write_file(path, "")
            os.utime(path, (NOW, NOW))
            self.assertEqual(scaler.read_room_wanted(NOW), 0)

    def test_expired_leases_and_locks_do_not_count(self):
        leases = {"a": {"renewedAt": NOW - 100, "ttlSeconds": 10800}, "b": {"renewedAt": NOW - 10801, "ttlSeconds": 10800}}
        locks = {"A": {"timestamp": NOW - 5}, "c": {"timestamp": NOW - 9 * 3600}}
        self.assertEqual(scaler.slots_in_use(leases, locks, NOW), {"a"})


class RerouteTests(unittest.TestCase):
    def run_of(self, run_id, branch, status="in_progress"):
        return {"id": run_id, "event": "pull_request", "head_branch": branch, "status": status}

    def job(self, age, status="queued", labels=("self-hosted", "parsek-pc"), ended=None):
        return {"status": status, "labels": list(labels), "created": NOW - age,
                "completed": None if ended is None else NOW - ended}

    def test_only_the_newest_run_of_a_branch_with_an_old_queued_pc_job(self):
        jobs = {1: [self.job(600)], 2: [self.job(600)], 3: [self.job(60)],
                4: [self.job(600, labels=("ubuntu-latest",))], 5: [self.job(600, status="in_progress")],
                6: [self.job(600)]}
        runs = [self.run_of(9, "old", "completed"), self.run_of(1, "a"), self.run_of(2, "a"), self.run_of(3, "b"),
                self.run_of(4, "c"), self.run_of(5, "d"), self.run_of(6, "old")]
        self.assertEqual(scaler.stranded_runs(runs, lambda i: jobs[i], NOW), [1])

    def test_a_run_with_a_job_running_on_the_pc_is_not_cancelled(self):
        def stranded(*jobs):
            return scaler.stranded_runs([self.run_of(1, "a")], lambda i: list(jobs), NOW) == [1]
        waiting, cloud = self.job(600), ("ubuntu-latest",)
        self.assertFalse(stranded(waiting, self.job(600, "in_progress")))
        self.assertFalse(stranded(self.job(600, "in_progress"), waiting))
        self.assertFalse(stranded(waiting, self.job(600, "completed", ended=60)))
        self.assertTrue(stranded(waiting, self.job(600, "completed", ended=200)))
        self.assertTrue(stranded(waiting, self.job(600, "in_progress", cloud)))
        self.assertTrue(stranded(waiting, self.job(600, "completed", cloud, ended=60)))

    def test_job_times_are_read(self):
        jobs = [{"status": "completed", "labels": ["parsek-pc"], "created_at": "2026-12-27T01:43:39Z",
                 "completed_at": "2026-12-27T01:49:23Z"},
                {"status": "queued", "labels": [], "created_at": "2026-12-27T01:43:39Z", "completed_at": None}]
        with mock.patch.object(scaler, "gh_api", lambda path: {"jobs": jobs}):
            done, queued = scaler.read_jobs(1)
        self.assertEqual((done["completed"] - done["created"], queued["completed"]), (344, None))

    def test_a_pending_run_does_not_hide_the_stranded_one_before_it(self):
        runs = [self.run_of(8, "main", "pending"), self.run_of(7, "main")]
        self.assertEqual(scaler.stranded_runs(runs, lambda i: [self.job(600)], NOW), [7])
        runs = [dict(self.run_of(i, "main", status), event="push")
                for i, status in ((9, "pending"), (8, "completed"), (7, "in_progress"))]
        self.assertEqual(scaler.stranded_runs(runs, lambda i: [self.job(600)], NOW), [7])

    def test_when_a_cancelled_run_runs_again(self):
        def after(status, conclusion, event="pull_request", newer=False):
            run = {"id": 5, "event": event, "head_branch": "a", "status": status, "conclusion": conclusion}
            other = {"id": 6, "event": event, "head_branch": "a" if newer else "b"}
            return scaler.rerun_decision(run, [other, run])
        self.assertEqual(after("in_progress", None), "wait")
        self.assertEqual(after("completed", "cancelled"), "rerun")
        self.assertEqual(after("completed", "success"), "drop")
        self.assertEqual(after("completed", "cancelled", newer=True), "drop")
        self.assertEqual(after("completed", "cancelled", event="push", newer=True), "rerun")

    def test_a_cancelled_run_is_remembered_until_it_ran_again(self):
        state = {"status": "in_progress", "conclusion": None}
        posts = []

        def api(path, *args):
            if "-X" in args:
                posts.append(path)
                return None
            if path.endswith("runs?per_page=60"):
                return {"workflow_runs": [dict(self.run_of(1, "a"), **state)]}
            return dict(self.run_of(1, "a"), **state)
        with tempfile.TemporaryDirectory() as tmp, redirect_stdout(io.StringIO()), \
                mock.patch.object(scaler, "REROUTE_FILE", os.path.join(tmp, "d", "reroute.json")), \
                mock.patch.object(scaler, "gh_api", api), \
                mock.patch.object(scaler, "read_runners", lambda: [runner(1, labelled=False)]), \
                mock.patch.object(scaler, "local_mode", lambda: "on"), \
                mock.patch.object(scaler.time, "time", lambda: NOW), \
                mock.patch.object(scaler, "read_jobs", lambda i: [self.job(600)]):
            scaler.reroute(False)
            scaler.reroute(False)
            # Still queued: the first cancel did not get through, so again.
            self.assertEqual((posts, scaler.read_cancelled()), (["actions/runs/1/cancel"] * 2, [1]))
            state.update(status="completed", conclusion="cancelled")
            scaler.reroute(False)
            self.assertEqual((posts[2:], scaler.read_cancelled()), (["actions/runs/1/rerun"], []))


if __name__ == "__main__":
    unittest.main()
