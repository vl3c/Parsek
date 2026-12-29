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
KEYS = ["endpointRootPartUId = 549109006", "rootPartUId = 549109006"]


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

    def test_only_the_two_lines_are_added(self):
        patched, notes = savepatch.apply_window_root_parts(self.text, [B_PID])
        before = self.text.replace("\r\n", "\n").split("\n")
        after = patched.replace("\r\n", "\n").split("\n")
        at, seen = [], 0
        for i, line in enumerate(after):
            if seen < len(before) and line == before[seen]:
                seen += 1
            else:
                at.append(i)
        self.assertEqual(KEYS, [after[i].strip() for i in at])
        self.assertEqual("transferTargetPid = %d" % B_PID, after[at[0] - 1].strip())
        # The node a route's stop is copied from (RouteBuilder, window.EndpointAtDock).
        self.assertEqual(["ENDPOINT_AT_DOCK", "{", "vesselPersistentId = %d" % B_PID],
                         [line.strip() for line in after[at[1] - 3:at[1]]])
        self.assertEqual(before, [line for i, line in enumerate(after) if i not in at])
        self.assertEqual(["pid=%d endpointRootPartUId=549109006 windows=1" % B_PID], notes)
        self.assertEqual(patched, savepatch.apply_window_root_parts(patched, [B_PID])[0])

    def test_what_does_not_fit_is_refused(self):
        patched = savepatch.apply_window_root_parts(self.text, [B_PID])[0]
        for text, pid, reason in (
                (self.text, 12345, "found 0"),
                (self.text, A_LIVE_PID, "no dock window"),
                (patched.replace(KEYS[0], "endpointRootPartUId = 7"),
                 B_PID, "names root part 7"),
                (patched.replace("\t" + KEYS[1], "\trootPartUId = 7"), B_PID, "names root part 7"),
                (self.text.replace("ENDPOINT_AT_DOCK", "OTHER"), B_PID, "no ENDPOINT_AT_DOCK")):
            with self.subTest(reason=reason):
                with self.assertRaises(savepatch.LiveStatePatchError) as caught:
                    savepatch.apply_window_root_parts(text, [pid])
                self.assertIn(reason, str(caught.exception))


if __name__ == "__main__":
    unittest.main()
