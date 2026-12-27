"""scripts/compress_text.py: which files it takes, and that their content and dates stay."""

import hashlib
import os
import shutil
import sys
import tempfile
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
for _p in (HARNESS_ROOT, HERE, os.path.join(os.path.dirname(HARNESS_ROOT), "scripts")):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import compress_text as ct  # noqa: E402
import run  # noqa: E402
from test_results_archive import _MemLogger  # noqa: E402


class CompressTextTests(unittest.TestCase):
    def setUp(self):
        self.box = tempfile.mkdtemp(prefix="compress-text-")
        self.addCleanup(shutil.rmtree, self.box, True)

    def _put(self, rel, size=20000):
        path = os.path.join(self.box, *rel.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write((b"line of text %d\n" % size) * (size // 16))
        os.utime(path, (1.7e9, 1.7e9))
        return path

    def test_takes_text_over_8_kb_only(self):
        want = [self._put("a/KSP.log"), self._put("a/b/persistent.sfs")]
        self._put("a/pic.png")
        self._put("a/x.prec")
        self._put("a/small.txt", 100)
        self.assertEqual(sorted(p for p, _ in ct.text_files([self.box])), sorted(want))

    def test_batches_hold_every_path_once_within_the_limit(self):
        paths = ["p%04d" % i * 5 for i in range(300)]
        got = ct.batches(paths, 1000)
        self.assertEqual([p for b in got for p in b], paths)
        self.assertTrue(all(sum(len(p) + 3 for p in b) <= 1000 for b in got))

    def test_off_windows_and_on_a_failure_it_does_nothing(self):
        self._put("a.log")
        fail = mock.Mock(side_effect=OSError("no compact.exe"))
        self.assertEqual(ct.compress([self.box], run=fail, windows=False), (0, 0))
        fail.assert_not_called()
        self.assertEqual(ct.compress([self.box], run=fail, windows=True), (0, 0))
        self.assertEqual(ct.compress([os.path.join(self.box, "gone")], run=fail, windows=True), (0, 0))

    @unittest.skipUnless(os.name == "nt", "compact.exe is part of Windows")
    def test_content_and_date_stay(self):
        path = self._put("a/KSP.log", 400000)
        with open(path, "rb") as fh:
            before = hashlib.sha256(fh.read()).hexdigest()
        self.assertEqual(ct.compress([self.box])[0], 1)
        with open(path, "rb") as fh:
            self.assertEqual(hashlib.sha256(fh.read()).hexdigest(), before)
        self.assertEqual(os.stat(path).st_mtime, 1.7e9)

    def test_run_py_compresses_recent_results_and_never_in_a_slot_child(self):
        recent = self._put("2026-12-27_1000_A-1_save/persistent.sfs")
        old = self._put("2026-12-01_1000_A-1_save/persistent.sfs")
        os.utime(os.path.dirname(old), (1.7e9, 1.7e9))
        log = _MemLogger()
        seen = []
        real = ct.compress

        def spy(roots, **kw):
            seen.extend(roots)
            return real(roots, windows=False)
        with mock.patch.object(run, "RESULTS_DIR", self.box), \
                mock.patch("importlib.util.module_from_spec") as mod, \
                mock.patch("importlib.util.spec_from_file_location"):
            mod.return_value.compress = spy
            run._compress_results(log)
            self.assertEqual(seen, [os.path.dirname(recent)])
            del seen[:]
            with mock.patch.object(run, "_CTX", mock.Mock(slot_mode=True)):
                run._compress_results(log)
            self.assertEqual(seen, [])


if __name__ == "__main__":
    unittest.main()
