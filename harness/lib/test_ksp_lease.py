"""Cells for the copy-lease I/O (provision/leaseio.py) and its CLI (tools/ksp_lease.py),
in temp umbrellas: claims under the machine lock, the cap, the Unity prefs duty of the
first claim and the last release, a machine owner refused while a lease is live, and
the run index / tier runner / parallel runner seeing the same rule."""

import io
import json
import os
import shutil
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
for _p in (HERE, os.path.join(HARNESS_ROOT, "provision"), os.path.join(HARNESS_ROOT, "tools")):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import ksp_lease  # noqa: E402
import leaseio  # noqa: E402
import leases  # noqa: E402
import machinelock  # noqa: E402
import slots  # noqa: E402


class _Clock:
    def __init__(self, t=1_000_000.0):
        self.t = t

    def __call__(self):
        return self.t


def _provision_copy(um, slot, dll=b"dll-bytes"):
    inst = slots.instance_dir(um, slot)
    os.makedirs(os.path.join(inst, "GameData", "Parsek", "Plugins"), exist_ok=True)
    with open(os.path.join(inst, "KSP_x64.exe"), "wb") as fh:
        fh.write(b"exe")
    if dll is not None:
        with open(os.path.join(inst, ksp_lease.PARSEK_DLL_REL), "wb") as fh:
            fh.write(dll)
    return inst


class _Box(unittest.TestCase):

    def setUp(self):
        self.um = tempfile.mkdtemp(prefix="parsek-lease-")
        os.makedirs(os.path.join(self.um, "automation"))
        self.clock = _Clock()
        self.prefs = []
        self.ksps = []   # the machine's KSP processes, (pid, exe path or None)
        self.worktrees = {}
        for name in ("a", "b", "c"):
            wt = os.path.join(self.um, "Parsek-%s" % name)
            os.makedirs(os.path.join(wt, "harness"))
            self.worktrees[name] = wt

    def tearDown(self):
        shutil.rmtree(self.um, ignore_errors=True)

    def ctx(self, wt="a", alive=lambda pid: True):
        out = io.StringIO()
        ctx = ksp_lease.Context(
            umbrella_root=self.um, worktree_root=self.worktrees[wt], now_fn=self.clock,
            pid_alive_fn=alive,
            prefs_begin_fn=lambda um, log: self.prefs.append(("begin", wt)) or "snapshot",
            prefs_end_fn=lambda um, log: self.prefs.append(("end", wt)) or "restored",
            sleep_fn=lambda s: setattr(self.clock, "t", self.clock.t + s),
            ksp_processes_fn=lambda: list(self.ksps), out=out)
        return ctx

    def run_cli(self, wt, *argv, alive=lambda pid: True):
        ctx = self.ctx(wt, alive)
        code = ksp_lease.main(list(argv), ctx=ctx)
        return code, ctx.out.getvalue()

    def ref(self, wt):
        return leaseio.read_worktree_ref(self.worktrees[wt])


class ClaimReleaseTests(_Box):

    def test_two_worktrees_get_two_copies_and_a_third_hits_the_cap(self):
        _provision_copy(self.um, "stock-minimal")
        _provision_copy(self.um, "stock-minimal-2", dll=b"other-build")
        code, out = self.run_cli("a", "claim", "--owner", "far-watch")
        self.assertEqual(0, code, out)
        self.assertEqual("stock-minimal", self.ref("a")["slot"])
        code, out = self.run_cli("b", "claim", "--owner", "mod-parts")
        self.assertEqual(0, code, out)
        self.assertEqual("stock-minimal-2", self.ref("b")["slot"])
        code, out = self.run_cli("c", "claim", "--owner", "third")
        self.assertEqual(ksp_lease.EXIT_REFUSED, code)
        self.assertIn("cap-reached", out)
        self.assertIsNone(self.ref("c"))
        # Only the first claim took the Unity prefs snapshot.
        self.assertEqual([("begin", "a")], self.prefs)
        # The machine lock is never left behind by a claim.
        self.assertFalse(os.path.exists(machinelock.lock_path_for(self.um)))
        # Each lease pins the DLL its copy carried at claim time.
        a = leaseio.read_lease(self.um, "stock-minimal")
        b = leaseio.read_lease(self.um, "stock-minimal-2")
        self.assertEqual(ksp_lease.sha256_file(os.path.join(
            slots.instance_dir(self.um, "stock-minimal-2"), ksp_lease.PARSEK_DLL_REL)),
            b["dllSha256"])
        self.assertNotEqual(a["dllSha256"], b["dllSha256"])
        self.assertEqual(("far-watch", self.worktrees["a"]), (a["owner"], a["worktree"]))

    def test_releases_restore_the_prefs_only_after_the_last_lease(self):
        _provision_copy(self.um, "stock-minimal")
        _provision_copy(self.um, "stock-minimal-2")
        self.run_cli("a", "claim", "--owner", "a")
        self.run_cli("b", "claim", "--owner", "b")
        code, out = self.run_cli("a", "release")
        self.assertEqual(0, code, out)
        self.assertIsNone(self.ref("a"))
        self.assertIsNone(leaseio.read_lease(self.um, "stock-minimal"))
        self.assertEqual([("begin", "a")], self.prefs)
        code, out = self.run_cli("b", "release")
        self.assertEqual(0, code, out)
        self.assertEqual([("begin", "a"), ("end", "b")], self.prefs)
        code, out = self.run_cli("b", "release")
        self.assertEqual(0, code)
        self.assertIn("holds no lease", out)

    def test_claiming_again_renews_the_same_slot(self):
        _provision_copy(self.um, "stock-minimal")
        self.run_cli("a", "claim", "--owner", "a")
        token = self.ref("a")["token"]
        self.clock.t += 600
        code, out = self.run_cli("a", "claim", "--owner", "a", "--ttl-hours", "5")
        self.assertEqual(0, code, out)
        self.assertIn("already held", out)
        lease = leaseio.read_lease(self.um, "stock-minimal")
        self.assertEqual((token, self.clock.t, 5 * 3600),
                         (lease["token"], lease["renewedAt"], lease["ttlSeconds"]))

    def test_a_claim_while_a_machine_owner_holds_the_pc_exits_3(self):
        with open(machinelock.lock_path_for(self.um), "w") as fh:
            json.dump({"pid": 4242, "timestamp": self.clock.t, "selection": "nightly"}, fh)
        code, out = self.run_cli("a", "claim", "--owner", "a")
        self.assertEqual(ksp_lease.EXIT_MACHINE_BUSY, code)
        self.assertIn("nightly", out)
        self.assertIsNone(self.ref("a"))

    def test_a_copy_with_a_live_slot_lock_is_not_claimed(self):
        _provision_copy(self.um, "stock-minimal")
        with open(slots.slot_lock_path(self.um, "stock-minimal"), "w") as fh:
            json.dump({"pid": 4242, "timestamp": self.clock.t, "slot": "stock-minimal"}, fh)
        code, out = self.run_cli("a", "claim", "--owner", "a", "--copy", "1")
        self.assertEqual(ksp_lease.EXIT_REFUSED, code)
        self.assertIn("slot-locked", out)

    def test_release_is_refused_while_a_run_flies_in_the_copy(self):
        _provision_copy(self.um, "stock-minimal")
        self.run_cli("a", "claim", "--owner", "a")
        with open(slots.slot_lock_path(self.um, "stock-minimal"), "w") as fh:
            json.dump({"pid": 4242, "timestamp": self.clock.t, "slot": "stock-minimal"}, fh)
        code, out = self.run_cli("a", "release")
        self.assertEqual(ksp_lease.EXIT_REFUSED, code)
        self.assertIsNotNone(leaseio.read_lease(self.um, "stock-minimal"))

    def test_an_unprovisioned_copy_is_claimed_unpinned(self):
        _provision_copy(self.um, "stock-minimal")
        self.run_cli("a", "claim", "--owner", "a")
        code, out = self.run_cli("b", "claim", "--owner", "b")
        self.assertEqual(0, code, out)
        self.assertIn("no deployed Parsek.dll", out)
        self.assertIsNone(leaseio.read_lease(self.um, "stock-minimal-2")["dllSha256"])

    def test_an_expired_lease_is_taken_over_and_its_old_holder_cannot_renew(self):
        _provision_copy(self.um, "stock-minimal")
        self.run_cli("a", "claim", "--owner", "a", "--ttl-hours", "1")
        self.clock.t += 3601
        code, out = self.run_cli("b", "claim", "--owner", "b", "--copy", "1")
        self.assertEqual(0, code, out)
        code, out = self.run_cli("a", "renew")
        self.assertEqual(ksp_lease.EXIT_REFUSED, code)
        self.assertIn("token-mismatch", out)
        code, out = self.run_cli("a", "release")
        self.assertEqual(0, code)
        self.assertEqual("b", leaseio.read_lease(self.um, "stock-minimal")["owner"])

    def test_status_lists_leases(self):
        _provision_copy(self.um, "stock-minimal")
        self.run_cli("a", "claim", "--owner", "far-watch")
        code, out = self.run_cli("a", "status")
        self.assertEqual(0, code)
        self.assertIn("lease LIVE (this worktree) slot=stock-minimal owner=far-watch", out)
        code, out = self.run_cli("b", "status", "--json")
        doc = json.loads(out)
        self.assertEqual([True], [r["live"] for r in doc["leases"]])

    def test_bad_arguments_exit_2(self):
        for argv in (["claim", "--owner", "a", "--cap", "4"],
                     ["claim", "--owner", "a", "--ttl-hours", "0"],
                     ["claim", "--owner", "a", "--copy", "11"],
                     ["claim", "--owner", "a", "--profile", "nope"]):
            with self.subTest(argv=argv):
                code, out = self.run_cli("a", *argv)
                self.assertEqual(ksp_lease.EXIT_REFUSED, code, out)


class RunningKspTests(_Box):
    """The cap counts the copies in use: leased, or with a KSP running from them."""

    def fly(self, folder, pid):
        self.ksps.append((pid, os.path.join(self.um, *(folder + ("KSP_x64.exe",)))))

    def test_a_running_copy_no_lease_accounts_for_takes_a_place(self):
        # 2026-12-23: three copies in use, one of them on a profile the claiming
        # checkout did not know, and --cap 3 still handed out a fourth.
        for slot in ("stock-minimal", "stock-minimal-2", "stock-minimal-3"):
            _provision_copy(self.um, slot)
        self.assertEqual(0, self.run_cli("a", "claim", "--owner", "a", "--cap", "3")[0])
        self.assertEqual(0, self.run_cli("b", "claim", "--owner", "b", "--cap", "3")[0])
        self.fly(("automation", "stock-minimal"), 1)       # leased: counted once
        self.fly(("automation", "future-pack"), 2)         # no lease, unknown profile
        code, out = self.run_cli("c", "claim", "--owner", "c", "--cap", "3")
        self.assertEqual(ksp_lease.EXIT_REFUSED, code, out)
        self.assertIn("cap-reached", out)
        self.assertIn("slot=future-pack KSP running, no lease", out)
        code, out = self.run_cli("c", "status")
        self.assertIn("KSP running from future-pack with no live lease", out)
        self.assertIn("copies in use: 3", out)
        code, out = self.run_cli("c", "status", "--json")
        self.assertEqual(["future-pack"], json.loads(out)["flyingWithoutLease"])
        self.ksps.pop()
        self.assertEqual(0, self.run_cli("c", "claim", "--owner", "c", "--cap", "3")[0])

    def test_the_owners_own_game_is_never_counted(self):
        _provision_copy(self.um, "stock-minimal")
        self.ksps.append((1, os.path.join(self.um, "steamapps", "common",
                                          "Kerbal Space Program", "KSP_x64.exe")))
        self.fly(("Kerbal Space Program",), 2)
        self.fly(("automation-old", "stock-minimal"), 3)
        self.ksps.append((4, None))
        code, out = self.run_cli("a", "status")
        self.assertIn("copies in use: 0", out)
        code, out = self.run_cli("a", "claim", "--owner", "a", "--cap", "1")
        self.assertEqual(0, code, out)

    def test_a_copy_somebody_flies_without_a_lease_is_not_handed_out(self):
        _provision_copy(self.um, "stock-minimal")
        _provision_copy(self.um, "stock-minimal-2")
        self.fly(("automation", "stock-minimal"), 1)
        code, out = self.run_cli("a", "claim", "--owner", "a", "--copy", "1")
        self.assertEqual(ksp_lease.EXIT_REFUSED, code, out)
        self.assertIn("slot-flying", out)
        code, out = self.run_cli("a", "claim", "--owner", "a")
        self.assertEqual(0, code, out)
        self.assertEqual("stock-minimal-2", self.ref("a")["slot"])

    def test_a_probe_that_fails_warns_and_the_leases_still_bound_the_claim(self):
        _provision_copy(self.um, "stock-minimal")
        self.run_cli("a", "claim", "--owner", "a")
        ctx = self.ctx("b")
        ctx.ksp_processes_fn = lambda: 1 // 0
        code = ksp_lease.main(["claim", "--owner", "b", "--cap", "1"], ctx=ctx)
        self.assertEqual(ksp_lease.EXIT_REFUSED, code)
        self.assertIn("counting leases only", ctx.out.getvalue())

    def test_the_default_probe_is_the_provisioners(self):
        import provision
        self.assertIsInstance(provision._list_ksp_processes(), list)
        ctx = self.ctx("a")
        ctx.ksp_processes_fn = None
        self.assertEqual([], ctx.flying_slots())
        self.assertNotIn("WARN", ctx.out.getvalue())


class WaitingListTests(_Box):
    """First come first served among the claims a full PC refused."""

    def setUp(self):
        super().setUp()
        for name in ("d", "e"):
            wt = os.path.join(self.um, "Parsek-%s" % name)
            os.makedirs(os.path.join(wt, "harness"))
            self.worktrees[name] = wt
        for slot in ("stock-minimal", "stock-minimal-2", "stock-minimal-3", "modded-parts"):
            _provision_copy(self.um, slot)

    def claim(self, wt, *extra):
        return self.run_cli(wt, "claim", "--owner", "o-%s" % wt, *extra)

    def waiting(self):
        return [e["owner"] for e in leases.live_waiting(leaseio.read_waiting(self.um), self.clock.t)]

    def fill(self):
        for wt in ("a", "b"):
            self.assertEqual(0, self.claim(wt)[0])

    def test_a_freed_copy_goes_to_the_one_that_waited_longest(self):
        self.fill()
        code, out = self.claim("c", "--profile", "modded-parts")
        self.assertEqual(ksp_lease.EXIT_REFUSED, code)
        self.assertIn("waiting: place 1 of 1", out)
        self.clock.t += 60
        self.assertIn("waiting: place 2 of 2", self.claim("d")[1])
        self.run_cli("a", "release")
        code, out = self.claim("d")
        self.assertEqual(ksp_lease.EXIT_REFUSED, code, out)
        self.assertIn("waiting-turn", out)
        self.assertIn("owner=o-c wants=modded-parts", out)
        # The one that just gave its copy back queues behind both.
        self.assertIn("place 3 of 3", self.claim("a")[1])
        self.assertEqual(["o-c", "o-d", "o-a"], self.waiting())
        self.assertIn("waiting 1: owner=o-c", self.run_cli("e", "status")[1])
        code, out = self.claim("c", "--profile", "modded-parts")
        self.assertEqual(0, code, out)
        self.assertEqual(["o-d", "o-a"], self.waiting())
        # The leases of the others were never touched.
        self.assertEqual("o-b", leaseio.read_lease(self.um, "stock-minimal-2")["owner"])

    def test_one_that_stops_asking_drops_out(self):
        self.fill()
        self.claim("c")
        self.clock.t += leases.WAIT_TTL_SECONDS - 1
        self.claim("d")
        self.run_cli("a", "release")
        self.assertIn("waiting-turn", self.claim("d")[1])
        self.clock.t += 2
        self.assertEqual(0, self.claim("d")[0])
        self.assertEqual([], self.waiting())

    def test_two_free_places_serve_two(self):
        self.fill()
        self.claim("c")
        self.clock.t += 1
        self.claim("d")
        self.run_cli("a", "release")
        self.run_cli("b", "release")
        self.assertEqual(0, self.claim("d")[0])
        self.assertEqual("stock-minimal-2", self.ref("d")["slot"])
        self.assertEqual(0, self.claim("c")[0])
        self.assertEqual("stock-minimal", self.ref("c")["slot"])

    def test_one_that_could_not_take_a_copy_holds_nobody_up(self):
        self.fill()
        self.claim("c", "--cap", "2")                     # its cap leaves it no place
        self.clock.t += 1
        self.assertIn("slot-leased", self.claim("d", "--copy", "1", "--cap", "3")[1])
        self.assertEqual(0, self.claim("e", "--cap", "3")[0])

    def test_renewing_a_held_copy_never_waits(self):
        self.fill()
        self.claim("c", "--cap", "3", "--copy", "1")
        self.assertEqual(0, self.claim("a")[0])

    def test_a_waiting_worktree_that_got_a_copy_from_an_older_checkout_holds_nobody_up(self):
        self.fill()
        self.claim("c")
        lease = leases.build_lease("stock-minimal-3", "t", "o-c", self.worktrees["c"],
                                   self.clock.t, "iso")
        leaseio.write_lease(self.um, lease)               # an old claim leaves the list alone
        self.run_cli("a", "release")
        self.run_cli("b", "release")
        self.assertEqual(0, self.claim("d")[0])

    def test_a_profile_only_a_newer_checkout_knows_keeps_its_turn(self):
        leaseio.write_waiting(self.um, [
            {"worktree": self.worktrees["c"], "owner": "new", "profile": "future-pack",
             "copy": None, "cap": 1, "firstAskedAt": self.clock.t, "lastAskedAt": self.clock.t}])
        self.clock.t += 1
        self.assertIn("waiting-turn", self.claim("a", "--cap", "1")[1])
        self.assertEqual(0, self.claim("b", "--cap", "2")[0])

    def test_a_broken_list_is_an_empty_one(self):
        path = leases.waiting_path(self.um)
        self.assertIsNone(leases.slot_from_lease_name(os.path.basename(path)))
        good = {"worktree": "w", "owner": "o", "profile": "stock-minimal", "copy": None,
                "cap": 2, "firstAskedAt": self.clock.t, "lastAskedAt": self.clock.t}
        for body in ("{torn", "[]", '{"waiting": 5}',
                     json.dumps({"waiting": [None, {}, dict(good, cap="2"), dict(good, copy="1"),
                                             dict(good, worktree=7), dict(good, lastAskedAt=None),
                                             dict(good, lastAskedAt=float("nan")),
                                             dict(good, firstAskedAt=float("-inf"))]})):
            with self.subTest(body=body):
                with open(path, "w") as fh:
                    fh.write(body)
                self.assertEqual([], self.waiting())
                self.assertEqual(0, self.claim("a")[0])
                self.assertEqual(0, self.run_cli("a", "release")[0])

    def test_wait_asks_until_a_copy_is_free(self):
        self.fill()
        start = self.clock.t
        ctx = self.ctx("c")

        def sleep(seconds):
            self.clock.t += seconds
            if self.clock.t >= start + 600 and self.ref("a"):
                self.run_cli("a", "release")
        ctx.sleep_fn = sleep
        code = ksp_lease.main(["claim", "--owner", "o-c", "--wait", "30"], ctx=ctx)
        self.assertEqual(0, code)
        out = ctx.out.getvalue()
        self.assertEqual((1, 1), (out.count("REFUSED"), out.count("lease claimed")))
        self.assertEqual(start + 600, self.clock.t)

    def test_wait_ends_with_its_time_or_a_refusal_for_good(self):
        self.fill()
        start = self.clock.t
        code, out = self.claim("c", "--wait", "2")
        self.assertEqual((ksp_lease.EXIT_REFUSED, start + 120), (code, self.clock.t))
        code, out = self.claim("a", "--copy", "3", "--wait", "2")
        self.assertIn("holds-another-slot", out)
        self.assertEqual(start + 120, self.clock.t)
        self.assertNotIn("o-a", self.waiting())
        self.assertIn("bad-argument", self.claim("c", "--wait", "-1")[1])


class AcquireMachineTests(_Box):

    def acquire(self):
        return leaseio.acquire_machine(
            machinelock.lock_path_for(self.um), self.um,
            payload_fn=lambda: {"pid": os.getpid(), "timestamp": self.clock.t},
            now_fn=self.clock, pid_alive_fn=lambda pid: True)

    def test_a_live_lease_refuses_a_machine_owner_and_gives_the_lock_back(self):
        _provision_copy(self.um, "stock-minimal")
        self.run_cli("a", "claim", "--owner", "far-watch")
        path, reason, holder = self.acquire()
        self.assertIsNone(path)
        self.assertEqual(leaseio.REFUSED_LEASED, reason)
        self.assertIn("far-watch", machinelock.describe_holder(holder))
        self.assertFalse(os.path.exists(machinelock.lock_path_for(self.um)))

    def test_an_expired_lease_does_not_block(self):
        _provision_copy(self.um, "stock-minimal")
        self.run_cli("a", "claim", "--owner", "a", "--ttl-hours", "1")
        self.clock.t += 3601
        path, reason, _h = self.acquire()
        self.assertIsNotNone(path)
        machinelock.release(path)

    def _slot_lock(self, slot, pid=4242):
        with open(slots.slot_lock_path(self.um, slot), "w") as fh:
            json.dump({"pid": pid, "timestamp": self.clock.t, "slot": slot,
                       "selection": "lane"}, fh)

    def test_an_expired_lease_whose_copy_still_flies_refuses(self):
        _provision_copy(self.um, "stock-minimal-2")
        self.run_cli("a", "claim", "--owner", "far-watch", "--copy", "2", "--ttl-hours", "1")
        self._slot_lock("stock-minimal-2")
        self.clock.t += 3601
        path, reason, holder = self.acquire()
        self.assertIsNone(path)
        self.assertEqual(leaseio.REFUSED_LEASED, reason)
        self.assertIn("still flying", machinelock.describe_holder(holder))
        # ... and it keeps its place under the cap.
        self.run_cli("b", "claim", "--owner", "b")
        code, out = self.run_cli("c", "claim", "--owner", "c")
        self.assertEqual(ksp_lease.EXIT_REFUSED, code)
        self.assertIn("cap-reached", out)

    def test_a_live_slot_lock_with_no_lease_refuses_a_machine_owner(self):
        self._slot_lock("stock-minimal-3")
        path, reason, _holder = self.acquire()
        self.assertIsNone(path)
        self.assertEqual(leaseio.REFUSED_SLOT_HELD, reason)
        self.assertFalse(os.path.exists(machinelock.lock_path_for(self.um)))

    def _write_unknown_profile_lease(self, renewed_at, ttl=3600, slot="future-pack-2"):
        payload = {"schema": leases.LEASE_SCHEMA, "slot": slot, "token": "t",
                   "owner": "newer-branch", "worktree": self.worktrees["b"],
                   "claimedAt": renewed_at, "claimedIso": "iso", "renewedAt": renewed_at,
                   "ttlSeconds": ttl, "dllSha256": None, "dllSource": None, "pinnedIso": None}
        path = os.path.join(self.um, "automation", ".ksp-lease-%s.json" % slot)
        with open(path, "w", encoding="utf-8") as fh:
            json.dump(payload, fh)

    def test_a_lease_on_a_profile_this_checkout_does_not_know_counts(self):
        # A sibling worktree on a newer branch leased a copy of a profile that is
        # not in this checkout's slots.PROFILE_PORT_BASE.
        _provision_copy(self.um, "stock-minimal")
        self._write_unknown_profile_lease(self.clock.t)
        path, reason, _holder = self.acquire()
        self.assertEqual((None, leaseio.REFUSED_LEASED), (path, reason))
        code, out = self.run_cli("a", "claim", "--owner", "x", "--cap", "1")
        self.assertEqual(ksp_lease.EXIT_REFUSED, code, out)
        self.assertIn("cap-reached", out)
        code, out = self.run_cli("a", "status")
        self.assertEqual(0, code, out)
        self.assertIn("LIVE slot=future-pack-2 owner=newer-branch", out)
        self.assertIn("profile unknown to this checkout", out)
        # Its worktree, switched to this older checkout, is told so and holds nothing new.
        code, out = self.run_cli("b", "claim", "--owner", "x", "--cap", "3")
        self.assertEqual(ksp_lease.EXIT_REFUSED, code, out)
        self.assertIn("holds-another-slot", out)
        self.assertIn("unknown to this checkout", out)
        # It ends with its own time to live, like every other lease.
        self.clock.t += 3601
        path, reason, _holder = self.acquire()
        self.assertIsNotNone(path, reason)
        machinelock.release(path)

    def test_a_live_slot_lock_of_an_unknown_profile_keeps_its_expired_lease_and_refuses(self):
        lock = os.path.join(self.um, "automation", ".ksp-slot-future-pack-2.lock")
        with open(lock, "w", encoding="utf-8") as fh:
            json.dump({"pid": 4242, "timestamp": self.clock.t, "worktree": "w",
                       "selection": "X1", "startedIso": "iso"}, fh)
        path, reason, _holder = self.acquire()
        self.assertEqual((None, leaseio.REFUSED_SLOT_HELD), (path, reason))
        self._write_unknown_profile_lease(self.clock.t - 7200)
        path, reason, _holder = self.acquire()
        self.assertEqual((None, leaseio.REFUSED_LEASED), (path, reason))

    def test_an_unreadable_lease_file_fails_closed_until_it_is_too_old(self):
        path = os.path.join(self.um, "automation", leases.lease_file_name("stock-minimal"))
        with open(path, "w") as fh:
            fh.write("{")
        os.utime(path, (self.clock.t, self.clock.t))
        got, reason, holder = self.acquire()
        self.assertIsNone(got)
        self.assertIn("unreadable", machinelock.describe_holder(holder))
        old = self.clock.t - leases.MAX_TTL_SECONDS - 1
        os.utime(path, (old, old))
        got, reason, _h = self.acquire()
        self.assertIsNotNone(got)
        machinelock.release(got)

    def test_an_expired_lease_is_renewed_only_by_a_holder_of_its_slot_lock(self):
        _provision_copy(self.um, "stock-minimal")
        self.run_cli("a", "claim", "--owner", "a", "--ttl-hours", "1")
        token = self.ref("a")["token"]
        self.clock.t += 3601
        self.assertIsNone(leaseio.renew_if_ours(self.um, token, "stock-minimal", self.clock.t))
        revived = leaseio.renew_if_ours(self.um, token, "stock-minimal", self.clock.t,
                                        holding_slot_lock=True)
        self.assertEqual(self.clock.t, revived["renewedAt"])

    def test_a_renew_that_cannot_write_keeps_the_lease(self):
        _provision_copy(self.um, "stock-minimal")
        self.run_cli("a", "claim", "--owner", "a")
        token = self.ref("a")["token"]
        from unittest import mock
        with mock.patch.object(leaseio, "write_lease", side_effect=OSError("sharing violation")):
            kept = leaseio.renew_if_ours(self.um, token, "stock-minimal", self.clock.t + 5)
            self.assertEqual(token, kept["token"])
            self.assertIsNone(leaseio.renew_if_ours(
                self.um, token, "stock-minimal", self.clock.t + 5,
                pin=("ab" * 32, leases.DLL_SOURCE_PROVISION, "iso")))

    def test_release_never_deletes_a_lease_reclaimed_while_it_waited(self):
        _provision_copy(self.um, "stock-minimal")
        self.run_cli("a", "claim", "--owner", "a")
        real_take = ksp_lease._take_machine_lock
        um = self.um

        def take_after_takeover(ctx, what, wait_seconds=0.0):
            lease = leaseio.read_lease(um, "stock-minimal")
            leaseio.write_lease(um, dict(lease, token="b-token", owner="b"))
            return real_take(ctx, what, wait_seconds)
        from unittest import mock
        with mock.patch.object(ksp_lease, "_take_machine_lock", take_after_takeover):
            code, out = self.run_cli("a", "release")
        self.assertEqual(0, code)
        self.assertIn("re-claimed", out)
        self.assertEqual("b", leaseio.read_lease(self.um, "stock-minimal")["owner"])
        self.assertIsNone(self.ref("a"))

    def test_renew_if_ours_checks_the_token(self):
        _provision_copy(self.um, "stock-minimal")
        self.run_cli("a", "claim", "--owner", "a")
        token = self.ref("a")["token"]
        self.assertIsNone(leaseio.renew_if_ours(self.um, "nope", "stock-minimal", self.clock.t))
        updated = leaseio.renew_if_ours(self.um, token, "stock-minimal", self.clock.t + 5,
                                        pin=("EF" * 32, leases.DLL_SOURCE_PROVISION, "iso"))
        self.assertEqual(("ef" * 32, "provision", self.clock.t + 5),
                         (updated["dllSha256"], updated["dllSource"], updated["renewedAt"]))

    def test_the_tier_runner_skips_while_a_lease_is_live(self):
        import tier_runner
        _provision_copy(self.um, "stock-minimal")
        self.run_cli("a", "claim", "--owner", "far-watch")
        lease = leaseio.read_lease(self.um, "stock-minimal")
        lease["renewedAt"] = 10 ** 12  # live by the wall clock tier_runner reads
        leaseio.write_lease(self.um, lease)

        class Log:
            lines = []

            def info(self, *a):
                self.lines.append(a)

            def warn(self, *a):
                self.lines.append(a)
        orig = tier_runner.UMBRELLA_ROOT
        tier_runner.UMBRELLA_ROOT = self.um
        try:
            outcome = tier_runner.preflight_machine(Log())
        finally:
            tier_runner.UMBRELLA_ROOT = orig
        self.assertIsNotNone(outcome)
        self.assertEqual(tier_runner.OUTCOME_SKIPPED, outcome.outcome)
        self.assertIn("copy lease live", outcome.detail)


if __name__ == "__main__":
    unittest.main()
