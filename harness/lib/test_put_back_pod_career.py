"""Fixture gates for `put-back-pod-career` (the RLH-11 host).

The fixture is DERIVED by `harness/tools/build_put_back_pod_career.py`, so a change to its
source or to the career recipe must re-run the builder. These cells turn that "must" into a
red, and tie the lane's pinned pid, guid and recording id to the builder's.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import importlib.util
import os
import sys
import unittest

from _fixture_corpus import load_toml

_HARNESS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
_SPEC = os.path.join(_HARNESS, "scenarios", "RLH-11-put-back-ship-recovered-once.toml")


def _load_builder():
    tools = os.path.join(_HARNESS, "tools")
    if tools not in sys.path:
        sys.path.insert(0, tools)
    path = os.path.join(tools, "build_put_back_pod_career.py")
    spec = importlib.util.spec_from_file_location("build_put_back_pod_career", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class PutBackPodCareerFixtureTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()

    def test_committed_bytes_match_the_builder(self):
        self.assertEqual([], self.builder.check())

    def test_only_the_save_the_ledger_and_the_loadmeta_differ_from_the_source(self):
        b = self.builder
        src = os.path.join(b.SAVES, b.SOURCE)
        for rel, data in b.build_files().items():
            if rel in (b.SFS, b.LOADMETA, b.LEDGER):
                continue
            with open(os.path.join(src, rel), "rb") as fh:
                self.assertEqual(fh.read(), data, rel)

    def test_the_spec_names_this_fixtures_capsule(self):
        b = self.builder
        spec = load_toml(_SPEC)
        self.assertEqual("fixtures/saves/" + b.TARGET, spec["fixture"]["saveTemplate"])
        recovers = [s for s in spec["driver"]["steps"] if s.get("cmd") == "TrackingStationRecover"]
        self.assertEqual([b.COPY_PID] * 2, [s["args"]["pid"] for s in recovers])
        required = "\n".join(spec["expectations"]["logContracts"]["required"])
        # The load cuts the flight; the lane reads the last piece's new id and only rules the first out.
        for literal in (b.COPY_GUID, b.RECORDING_ID[:8]):
            self.assertIn(literal, required)


if __name__ == "__main__":
    unittest.main()
