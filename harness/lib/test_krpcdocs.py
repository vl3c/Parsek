"""kRPC's doc XML is hidden for a boot and is back, byte for byte, afterwards."""

import os
import shutil
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
for _p in (HARNESS_ROOT, HERE):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import krpcdocs  # noqa: E402
import run  # noqa: E402
from test_run_smoke import FakeRuntime, _make_spec, _write_manifest  # noqa: E402

DOCS = {"KRPC.xml": b"<doc/>", "KRPC.SpaceCenter.xml": b"<doc>\r\n</doc>"}
OTHERS = {"KRPC.dll": b"MZ", "KRPC.Core.json": b"{}", "CHANGES.txt": b"x", "notes.xml": b"<n/>"}


def _folder(instance):
    return os.path.join(instance, *krpcdocs.DOCS_RELDIR)


def _write_krpc(instance):
    os.makedirs(_folder(instance), exist_ok=True)
    for name, data in dict(DOCS, **OTHERS).items():
        with open(os.path.join(_folder(instance), name), "wb") as fh:
            fh.write(data)


def _read(instance):
    out = {}
    for name in os.listdir(_folder(instance)):
        path = os.path.join(_folder(instance), name)
        if os.path.isfile(path):
            with open(path, "rb") as fh:
                out[name] = fh.read()
    return out


class _Log:
    def __init__(self):
        self.lines = []

    def _add(self, tag, msg):
        self.lines.append("%s %s" % (tag, msg))

    verbose = info = warn = error = _add


class ParkRestoreTests(unittest.TestCase):
    def setUp(self):
        self.inst = tempfile.mkdtemp(prefix="parsek-krpcdocs-")
        self.addCleanup(shutil.rmtree, self.inst, ignore_errors=True)
        _write_krpc(self.inst)
        self.before = _read(self.inst)

    def test_park_hides_only_the_krpc_docs(self):
        self.assertEqual(2, krpcdocs.park(self.inst))
        names = set(_read(self.inst))
        self.assertEqual(set(OTHERS) | {n + krpcdocs.PARKED_SUFFIX for n in DOCS}, names)

    def test_restore_is_the_exact_inverse(self):
        krpcdocs.park(self.inst)
        self.assertEqual(2, krpcdocs.restore(self.inst))
        self.assertEqual(self.before, _read(self.inst))
        self.assertEqual(0, krpcdocs.restore(self.inst))

    def test_a_leftover_from_a_killed_runner_parks_and_restores(self):
        krpcdocs.park(self.inst)
        self.assertEqual(0, krpcdocs.park(self.inst))
        krpcdocs.restore(self.inst)
        self.assertEqual(self.before, _read(self.inst))

    def test_a_reextracted_file_wins_over_a_parked_leftover(self):
        krpcdocs.park(self.inst)
        with open(os.path.join(_folder(self.inst), "KRPC.xml"), "wb") as fh:
            fh.write(b"<fresh/>")
        krpcdocs.restore(self.inst)
        self.assertEqual(dict(self.before, **{"KRPC.xml": b"<fresh/>"}), _read(self.inst))

    def test_no_krpc_folder_is_nothing_to_do(self):
        shutil.rmtree(_folder(self.inst))
        self.assertEqual((0, 0), (krpcdocs.park(self.inst), krpcdocs.restore(self.inst)))

    def test_the_run_wrappers_never_raise(self):
        log = _Log()

        def boom(_instance):
            raise PermissionError("held")
        saved = krpcdocs.park, krpcdocs.restore
        krpcdocs.park = krpcdocs.restore = boom
        try:
            self.assertEqual(0, run.park_krpc_docs(self.inst, log))
            self.assertEqual(0, run.restore_krpc_docs(self.inst, log))
        finally:
            krpcdocs.park, krpcdocs.restore = saved
        self.assertEqual(2, sum("PermissionError" in line for line in log.lines))


class _SpyRuntime(FakeRuntime):
    seen = None

    def launch(self, exe, args, env, cwd):
        self.seen = set(_read(cwd))
        return super().launch(exe, args, env, cwd)


class AttemptParksTheDocsTests(unittest.TestCase):
    """A whole attempt over the fake KSP: hidden at launch, back at the end."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="parsek-krpcdocs-run-")
        self.addCleanup(shutil.rmtree, self.tmp, ignore_errors=True)
        self.instance = os.path.join(self.tmp, "instance")
        os.makedirs(self.instance)
        _write_manifest(self.instance, "stock-minimal")
        _write_krpc(self.instance)
        self.template = os.path.join(self.tmp, "fresh-career")
        os.makedirs(self.template)
        with open(os.path.join(self.template, "persistent.sfs"), "w") as fh:
            fh.write("GAME { }\n")
        saved = run.RESULTS_DIR
        run.RESULTS_DIR = os.path.join(self.tmp, "results")
        self.addCleanup(setattr, run, "RESULTS_DIR", saved)
        self.logger = run.HarnessLogger(os.path.join(run.RESULTS_DIR, "k_harness.log"))
        self.addCleanup(self.logger.close)

    def _fly(self, mode):
        rt = _SpyRuntime(mode)
        result = run.run_attempt(_make_spec(self.template, 30, 600), self.instance, self.tmp,
                                 rt, attempt=1, prior_boot_crashed=False, logger=self.logger)
        return rt, result

    def _assert_round_trip(self, mode, verdict):
        rt, result = self._fly(mode)
        self.assertEqual(verdict, result["verdict"])
        self.assertFalse(set(DOCS) & rt.seen, "the booting KSP must not see the docs")
        now = _read(self.instance)
        self.assertEqual({n: d for n, d in dict(DOCS, **OTHERS).items()}, now)

    def test_a_pass_restores_them(self):
        self._assert_round_trip("pass", "PASS")

    def test_a_boot_crash_restores_them(self):
        self._assert_round_trip("bootcrash", "INVALID")


if __name__ == "__main__":
    unittest.main()
