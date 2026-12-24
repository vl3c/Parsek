"""Tests for harness/tools/audio_mute.py: the loop that keeps a started KSP muted."""

import importlib.util
import os
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location(
    "audio_mute_under_test", os.path.join(HERE, "..", "tools", "audio_mute.py"))
audio_mute = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(audio_mute)


class KeepMutedTests(unittest.TestCase):
    def _run(self, answers):
        """Alive for as many polls as there are answers (an exception is raised)."""
        left, clock, self.lines, self.sleeps = list(answers), [0.0], [], []

        def mute_once():
            answer = left.pop(0)
            if isinstance(answer, Exception):
                raise answer
            return answer

        def sleep(seconds):
            self.sleeps.append(seconds)
            clock[0] += seconds

        return audio_mute.keep_muted(lambda: bool(left), mute_once,
                                     lambda level, msg: self.lines.append((level, msg)),
                                     sleep=sleep, now=lambda: clock[0])

    def test_a_late_session_and_a_second_one_are_both_muted(self):
        self.assertEqual(self._run([0, 0, 1, 0, 0, 1, 0]), 2)
        self.assertEqual([level for level, _ in self.lines], ["info", "info"])

    def test_a_passing_failure_does_not_stop_it(self):
        self.assertEqual(self._run([OSError("no device")] * 4 + [1]), 1)
        self.assertEqual([level for level, _ in self.lines], ["info"])

    def test_it_gives_up_with_one_warning(self):
        self.assertEqual(self._run([OSError("no device")] * 9), 0)
        self.assertEqual(len(self.lines), 1)
        self.assertEqual(self.lines[0][0], "warn")
        self.assertIn("no device", self.lines[0][1])

    def test_it_slows_down_after_the_start(self):
        fast = int(audio_mute.FAST_POLL_FOR_SECONDS / audio_mute.FAST_POLL_SECONDS)
        self._run([0] * (fast + 2))
        self.assertEqual(self.sleeps[0], audio_mute.FAST_POLL_SECONDS)
        self.assertEqual(self.sleeps[-1], audio_mute.SLOW_POLL_SECONDS)


if __name__ == "__main__":
    unittest.main()
