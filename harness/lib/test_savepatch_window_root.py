"""Tests for `savepatch`'s `[fixture] windowRootParts` surface (lane FFL-169): the dock
windows of a recording older than 1.0 get the root part id a recording of today writes.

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

RELAY_SFS = os.path.join(HARNESS_ROOT, "fixtures", "saves",
                         "rover-relay-c-recorded", "persistent.sfs")
B_PID = 90564594
# A stands in this save under another number than its window has (IR-15's header).
A_LIVE_PID = 4280917262
KEY = "endpointRootPartUId = 549109006"


class WindowRootPartsTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        with open(RELAY_SFS, "rb") as fh:
            cls.text = fh.read().decode("utf-8")

    def test_validation(self):
        check = savepatch.validate_window_root_parts
        self.assertEqual([], check({}))
        self.assertEqual([], check({"windowRootParts": [B_PID]}))
        for bad in ([], B_PID, [0], [True], ["1"], [B_PID, B_PID]):
            with self.subTest(bad=bad):
                self.assertEqual(1, len(check({"windowRootParts": bad})))

    def test_no_pid_changes_nothing(self):
        self.assertEqual((self.text, []), savepatch.apply_window_root_parts(self.text, []))

    def test_only_the_one_line_is_added(self):
        patched, notes = savepatch.apply_window_root_parts(self.text, [B_PID])
        before = self.text.replace("\r\n", "\n").split("\n")
        after = patched.replace("\r\n", "\n").split("\n")
        at = [i for i, line in enumerate(after) if line.strip() == KEY]
        self.assertEqual(1, len(at))
        self.assertEqual("transferTargetPid = %d" % B_PID, after[at[0] - 1].strip())
        self.assertEqual(before, after[:at[0]] + after[at[0] + 1:])
        self.assertEqual(["pid=%d endpointRootPartUId=549109006 windows=1" % B_PID], notes)
        self.assertEqual(patched, savepatch.apply_window_root_parts(patched, [B_PID])[0])

    def test_what_does_not_fit_is_refused(self):
        other = savepatch.apply_window_root_parts(self.text, [B_PID])[0].replace(
            KEY, "endpointRootPartUId = 7")
        for text, pid, reason in ((self.text, 12345, "found 0"),
                                  (self.text, A_LIVE_PID, "no dock window"),
                                  (other, B_PID, "names root part 7")):
            with self.subTest(reason=reason):
                with self.assertRaises(savepatch.LiveStatePatchError) as caught:
                    savepatch.apply_window_root_parts(text, [pid])
                self.assertIn(reason, str(caught.exception))


if __name__ == "__main__":
    unittest.main()
