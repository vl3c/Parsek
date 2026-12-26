"""Unit tests for scripts/ci_runner_scaler.py (how many PC runners take jobs).

Run by the `arch` job of .github/workflows/tests.yml:
    python3 -m unittest discover -s scripts -p 'test_ci_*.py' -q
"""

import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import ci_runner_scaler as scaler  # noqa: E402

NOW = 1_798_312_000
AUTO = r"C:\Users\x\Code\Parsek\automation\%s\KSP_x64.exe"
# WSL with no job: what the PC showed on 2026-12-26.
IDLE_WSL = {"total": 15992, "used": 960, "jobs": 80}


def windows(free, held, *ksp, commit=30000):
    return {"free": free, "commit_free": commit, "vm_held": held, "ksp": list(ksp)}


def runner(n, online=True, busy=False, labelled=True):
    return {"id": 20 + n, "name": "parsek-pc-%d" % n, "online": online, "busy": busy, "labelled": labelled}


def games(count, mb=3950):
    names = ["stock-minimal", "stock-minimal-2", "stock-minimal-3"][:count]
    return [(mb, AUTO % n) for n in names], set(names)


class CapacityTests(unittest.TestCase):
    def fits(self, win, wsl, used):
        return scaler.fitting(scaler.capacity(win, wsl, used)[1], 3)

    def test_the_measured_evening_has_room_for_one(self):
        ksp, used = games(3)
        self.assertEqual(self.fits(windows(6950, 1860, *ksp, commit=17100), IDLE_WSL, used), 1)

    def test_the_answer_is_the_same_while_the_job_runs(self):
        ksp, used = games(3)
        for free, held, wsl_used, jobs in ((3413, 5318, 3794, 2900), (3093, 6245, 4500, 3600),
                                           (3629, 5667, 4295, 3420)):
            wsl = {"total": 15992, "used": wsl_used, "jobs": jobs}
            self.assertEqual(self.fits(windows(free, held, *ksp, commit=13500), wsl, used), 1, free)

    def test_fewer_games_make_room_for_more_runners(self):
        for count, expected in ((2, 2), (1, 3), (0, 3)):
            ksp, used = games(count)
            free = 6950 + (3 - count) * 3950
            self.assertEqual(self.fits(windows(free, 1860, *ksp), IDLE_WSL, used), expected, count)

    def test_a_leased_copy_between_two_lanes_counts_in_full(self):
        ksp, used = games(3)
        closed = windows(6950 + 3950, 1860, *ksp[:2])
        self.assertEqual(self.fits(closed, IDLE_WSL, used), 1)
        self.assertEqual(self.fits(closed, IDLE_WSL, {"stock-minimal", "stock-minimal-2"}), 2)

    def test_a_loading_game_counts_what_it_will_still_take(self):
        loading = [(1000, AUTO % "stock-minimal")]
        self.assertEqual(scaler.ksp_growth(loading, {"stock-minimal"}), (3000, 7050))
        self.assertEqual(scaler.ksp_growth([(4800, AUTO % "stock-minimal")], set()), (0, 0))

    def test_the_players_game_keeps_more(self):
        self.assertEqual(scaler.ksp_growth([(3500, r"D:\Steam\Kerbal Space Program\KSP_x64.exe")], set())[0], 3500)

    def test_the_commit_limit_counts_too(self):
        self.assertEqual(self.fits(windows(20000, 1860, commit=4000), IDLE_WSL, set()), 0)

    def test_other_work_in_wsl_is_not_room_for_a_job(self):
        busy = {"total": 15992, "used": 9000, "jobs": 80}
        self.assertEqual(self.fits(windows(12000, 9500), busy, set()), 1)


class DecideTests(unittest.TestCase):
    def test_down_is_immediate(self):
        self.assertEqual(scaler.decide(scaler.need(1), 3, 3, 1), (1, 0))
        self.assertEqual(scaler.decide(0, 3, 2, 0), (0, 0))
        self.assertEqual(scaler.decide(-5000, 3, 2, 0), (0, 0))

    def test_up_needs_two_readings_and_room_to_spare(self):
        room = scaler.need(2) + scaler.UP_SLACK_MB
        self.assertEqual(scaler.decide(room, 3, 1, 0), (1, 1))
        self.assertEqual(scaler.decide(room, 3, 1, 1), (2, 0))
        self.assertEqual(scaler.decide(room - 1, 3, 1, 1), (1, 0))

    def test_never_more_than_installed(self):
        self.assertEqual(scaler.decide(10 ** 6, 3, 2, 1), (3, 0))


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
        text = "mem|7116800|17510400\r\nvm|1950351360\r\nksp|4152360960|%s\r\nend\r\n" % (AUTO % "stock-minimal-2")
        self.assertEqual(scaler.parse_windows(text), {
            "free": 6950, "commit_free": 17100, "vm_held": 1860, "ksp": [(3960, AUTO % "stock-minimal-2")]})
        self.assertEqual(scaler.ksp_slot(AUTO % "stock-minimal-2"), "stock-minimal-2")
        self.assertIsNone(scaler.ksp_slot(r"C:\Users\x\Code\Parsek\Kerbal Space Program\KSP_x64.exe"))

    def test_a_cut_off_probe_is_an_error(self):
        for text in ("", "end", "mem|7116800|17510400\n"):
            with self.assertRaises(ValueError):
                scaler.parse_windows(text)

    def test_expired_leases_and_locks_do_not_count(self):
        leases = {"a": {"renewedAt": NOW - 100, "ttlSeconds": 10800}, "b": {"renewedAt": NOW - 10801, "ttlSeconds": 10800}}
        locks = {"A": {"timestamp": NOW - 5}, "c": {"timestamp": NOW - 9 * 3600}}
        self.assertEqual(scaler.slots_in_use(leases, locks, NOW), {"a"})


class RerouteTests(unittest.TestCase):
    def run_of(self, run_id, branch, status="in_progress"):
        return {"id": run_id, "event": "pull_request", "head_branch": branch, "status": status}

    def job(self, age, status="queued", labels=("self-hosted", "parsek-pc")):
        return {"status": status, "labels": list(labels), "created": NOW - age}

    def test_only_the_newest_run_of_a_branch_with_an_old_queued_pc_job(self):
        jobs = {1: [self.job(600)], 2: [self.job(600)], 3: [self.job(60)],
                4: [self.job(600, labels=("ubuntu-latest",))], 5: [self.job(600, status="in_progress")],
                6: [self.job(600)]}
        runs = [self.run_of(9, "old", "completed"), self.run_of(1, "a"), self.run_of(2, "a"), self.run_of(3, "b"),
                self.run_of(4, "c"), self.run_of(5, "d"), self.run_of(6, "old")]
        self.assertEqual(scaler.stranded_runs(runs, lambda i: jobs[i], NOW), [1])


if __name__ == "__main__":
    unittest.main()
