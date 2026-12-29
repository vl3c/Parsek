"""Tests for `savepatch`'s `[[fixture.partPose]]` surface (lane LSD-28): one part of a
FLIGHTSTATE vessel stands elsewhere on it than the save has it. Nothing else may move.

Runnable with the stdlib runner only::

    cd harness && python -m unittest discover -s lib -q
"""

import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
if HERE not in sys.path:
    sys.path.insert(0, HERE)

import savepatch  # noqa: E402

STATION_SFS = os.path.join(HARNESS_ROOT, "fixtures", "saves",
                           "minmus-station-recorded", "persistent.sfs")
STATION_PID = 3421361342
POSE = {"pid": STATION_PID, "part": "dockingPort2", "position": [1.53, 0.0, 0.0],
        "rotation": [0.0, 0.0, -0.7071068, 0.7071068]}


def _with(**changes):
    entry = dict(POSE)
    entry.update(changes)
    return entry


class ValidatePartPoseTests(unittest.TestCase):

    def errors(self, *entries):
        return savepatch.validate_part_pose({"partPose": list(entries)})

    def test_a_good_entry_and_no_entry_pass(self):
        self.assertEqual([], self.errors(POSE))
        self.assertEqual([], savepatch.validate_part_pose({}))

    def test_each_bad_value_is_named(self):
        for key, value in (("pid", 0), ("pid", True), ("part", ""), ("part", "a b"),
                           ("position", [1.0, 2.0]), ("position", ["1", 2.0, 3.0]),
                           ("rotation", [0.0, 0.0, 0.0]), ("rotation", [0.0, 0.0, 1.0, 1.0])):
            with self.subTest(key=key, value=value):
                errors = self.errors(_with(**{key: value}))
                self.assertEqual(1, len(errors), errors)
                self.assertIn("partPose[0].%s" % key, errors[0])

    def test_a_missing_or_unknown_key_and_a_double_entry_are_refused(self):
        self.assertTrue(self.errors({k: v for k, v in POSE.items() if k != "rotation"}))
        self.assertTrue(self.errors(_with(angle=90)))
        self.assertTrue(self.errors(POSE, dict(POSE)))
        self.assertTrue(savepatch.validate_part_pose({"partPose": []}))


class ApplyPartPoseTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        with open(STATION_SFS, "rb") as fh:
            cls.text = fh.read().decode("utf-8")

    def test_only_the_two_lines_of_that_part_change(self):
        patched, notes = savepatch.apply_part_pose(self.text, [POSE])
        before, after = self.text.split("\n"), patched.split("\n")
        self.assertEqual(len(before), len(after))
        changed = [b.strip() for a, b in zip(before, after) if a != b]
        self.assertEqual(["position = 1.53,0.0,0.0",
                          "rotation = 0.0,0.0,-0.7071068,0.7071068"], changed)
        self.assertEqual(2, len(notes))
        self.assertIn("name=Minmus Station part=dockingPort2 position", notes[0])
        self.assertEqual(patched, savepatch.apply_part_pose(patched, [POSE])[0])

    def test_no_entry_leaves_the_text_alone(self):
        self.assertEqual((self.text, []), savepatch.apply_part_pose(self.text, []))

    def test_it_fails_closed(self):
        for why, entry in (("vessel", _with(pid=12345)), ("PART", _with(part="noSuchPart")),
                           ("root", _with(part="Rockomax16.BW"))):
            with self.subTest(why=why):
                with self.assertRaisesRegex(savepatch.LiveStatePatchError, why):
                    savepatch.apply_part_pose(self.text, [entry])


if __name__ == "__main__":
    unittest.main()
