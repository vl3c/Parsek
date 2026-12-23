"""Fixture gate for `career-observatory` (the RBD-1 host). Stdlib only; ASCII only; no em dashes."""

from __future__ import annotations

import importlib.util
import os
import unittest

_HARNESS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def _load_builder():
    path = os.path.join(_HARNESS, "tools", "build_career_observatory.py")
    spec = importlib.util.spec_from_file_location("build_career_observatory", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class ModdedDiscoveryFixtureTests(unittest.TestCase):
    def test_committed_bytes_match_the_builder(self):
        self.assertEqual([], _load_builder().check())


if __name__ == "__main__":
    unittest.main()
