"""The sync client between the two folders of a pair (``foldersync``), over real folders and a
clock of its own.

    cd harness && python -m unittest discover -s lib -p test_foldersync.py -q
"""

import os
import shutil
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

import foldersync as F  # noqa: E402

STANDING = "players/p_1/standings/000002.cfg"
FLIGHT = "players/p_1/payload/recordings/rec_1.prec"
SHIP = "players/p_1/payload/recordings/rec_1_ghost.craft"
FULL = {STANDING: b"seq = 2\n", FLIGHT: b"0123456789", SHIP: b"abcdef"}


class FolderBox(unittest.TestCase):

    def setUp(self):
        self.box = tempfile.mkdtemp(prefix="parsek-foldersync-")
        self.addCleanup(shutil.rmtree, self.box, True)
        self.a, self.b = os.path.join(self.box, "A"), os.path.join(self.box, "B")
        os.mkdir(self.a)
        os.mkdir(self.b)
        self.now = 0.0

    def put(self, root, files):
        for rel, data in files.items():
            path = os.path.join(root, *rel.split("/"))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "wb") as fh:
                fh.write(data)

    def read(self, root):
        out = {}
        for d, _dirs, files in os.walk(root):
            for name in files:
                full = os.path.join(d, name)
                with open(full, "rb") as fh:
                    out[os.path.relpath(full, root).replace(os.sep, "/")] = fh.read()
        return out

    def client(self, source, target, seed=1):
        return F.FolderPull(source, target, seed, now_fn=lambda: self.now,
                            sleep_fn=lambda s: setattr(self, "now", self.now + s))


class ByHandTests(FolderBox):

    def test_the_three_states_of_a_flight_on_its_way(self):
        self.put(self.a, FULL)
        pull = self.client(self.a, self.b)
        self.assertEqual(1, pull.pull("names"))
        self.assertEqual({STANDING: FULL[STANDING]}, self.read(self.b))
        self.assertEqual(2, pull.pull("half"))
        self.assertEqual({STANDING: FULL[STANDING], FLIGHT: b"01234", SHIP: b"abc"},
                         self.read(self.b))
        self.assertFalse(pull.is_level())
        self.assertEqual(2, pull.pull("whole"))
        self.assertEqual(FULL, self.read(self.b))
        self.assertTrue(pull.is_level())
        self.assertEqual(0, pull.pull("whole"), "nothing is brought twice")

    def test_a_deleted_file_of_the_partner_goes_and_an_own_one_stays(self):
        self.put(self.a, FULL)
        pull = self.client(self.a, self.b)
        pull.pull("whole")
        own = {"players/p_2/standings/000001.cfg": b"seq = 1\n"}
        self.put(self.b, own)
        os.remove(os.path.join(self.a, *STANDING.split("/")))
        self.assertFalse(pull.is_level())
        pull.pull("whole")
        self.assertEqual({FLIGHT, SHIP} | set(own), set(self.read(self.b)))
        self.assertEqual(1, pull.deleted)

    def test_a_file_a_game_is_writing_is_not_carried(self):
        self.put(self.a, {STANDING + ".tmp": b"x", FLIGHT + F.PULL_SUFFIX: b"x"})
        pull = self.client(self.a, self.b)
        self.assertEqual(0, pull.pull("whole"))
        self.assertTrue(pull.is_level())

    def test_what_both_folders_start_with_is_not_carried(self):
        self.put(self.a, FULL)
        self.put(self.b, FULL)
        pull = self.client(self.a, self.b)
        self.assertEqual(0, pull.pull("whole"))
        changed = {STANDING: b"seq = 3\n"}
        self.put(self.a, changed)
        self.assertEqual(1, pull.pull("whole"))
        self.assertEqual(dict(FULL, **changed), self.read(self.b))

    def test_a_partner_without_a_folder_yet_is_not_level(self):
        pull = self.client(os.path.join(self.box, "none"), self.b)
        self.assertEqual(0, pull.pull("whole"))
        self.assertFalse(pull.is_level())


class ByItselfTests(FolderBox):

    def test_files_come_late_the_standing_first_and_some_are_half_there(self):
        self.put(self.a, FULL)
        halves, order = 0, []
        for seed in range(12):
            shutil.rmtree(self.b)
            os.mkdir(self.b)
            self.now = 0.0
            pull = self.client(self.a, self.b, seed)
            self.assertEqual(3, pull.tick())
            self.assertEqual({}, self.read(self.b), "nothing comes at once")
            first = None
            while pull.tick():
                there = self.read(self.b)
                if first is None and there:
                    first = sorted(there)
                self.now += F.TICK_SECONDS
                self.assertLess(self.now, 60)
            order.append(first)
            halves += pull.halves
            self.assertEqual(FULL, self.read(self.b))
            self.assertGreater(self.now, F.FILES_DELAY_SECONDS[0])
        self.assertIn([STANDING], order)
        self.assertGreater(halves, 0)

    def test_one_seed_brings_them_in_one_order(self):
        self.put(self.a, FULL)
        times = []
        for _ in range(2):
            shutil.rmtree(self.b)
            os.mkdir(self.b)
            self.now = 0.0
            pull = self.client(self.a, self.b, 7)
            seen = []
            while pull.tick():
                seen.append((self.now, sorted(self.read(self.b).items())))
                self.now += F.TICK_SECONDS
            times.append(seen)
        self.assertEqual(times[0], times[1])

    def test_two_clients_bring_no_echo_back(self):
        self.put(self.a, FULL)
        own = {"players/p_2/standings/000001.cfg": b"seq = 1\n",
               "players/p_2/payload/recordings/rec_2.prec": b"9876"}
        self.put(self.b, own)
        # Empty at the start of both, as staging makes them.
        to_b = self.client(self.a, self.b, 1)
        to_a = self.client(self.b, self.a, 2)
        to_b._brought.clear()
        to_a._brought.clear()
        for _ in range(100):
            to_b.tick()
            to_a.tick()
            self.now += F.TICK_SECONDS
        self.assertEqual(dict(FULL, **own), self.read(self.a))
        self.assertEqual(self.read(self.a), self.read(self.b))
        self.assertEqual((3, 2), (to_b.files, to_a.files))

    def test_the_thread_carries_wait_answers_and_a_fault_is_told(self):
        self.put(self.a, {STANDING: FULL[STANDING]})
        pull = F.FolderPull(self.a, self.b, 1)
        self.assertEqual((False, "the sync client does not run"), pull.wait(1))
        pull.start()
        try:
            self.assertEqual((True, "level"), pull.wait(20))
        finally:
            pull.stop()
        self.assertFalse(pull.running)
        self.assertEqual({STANDING: FULL[STANDING]}, self.read(self.b))
        broken = F.FolderPull(self.a, self.b, 1)
        broken.tick = lambda: 1 / 0
        broken.start()
        broken._thread.join(timeout=10)
        met, reason = broken.wait(1)
        self.assertFalse(met)
        self.assertIn("ZeroDivisionError", reason)

    def test_wait_gives_up(self):
        self.put(self.a, FULL)
        pull = self.client(self.a, self.b)
        pull._thread = type("T", (), {"is_alive": staticmethod(lambda: True)})()
        self.assertEqual((False, "files still to come after 3s"), pull.wait(3))


if __name__ == "__main__":
    unittest.main()
