"""Cells for `_fixture_corpus`, the per-process cache the suites read specs through."""

import os
import tempfile
import unittest

import _fixture_corpus as corpus


class LoadTomlTests(unittest.TestCase):
    def test_a_callers_change_reaches_no_other_caller(self):
        path = os.path.join(corpus.SCENARIOS_DIR, corpus.scenario_names()[0])
        first = corpus.load_toml(path)
        self.assertTrue(first["driver"]["steps"])
        first["driver"]["steps"].clear()
        self.assertTrue(corpus.load_toml(path)["driver"]["steps"])

    def test_a_file_outside_the_committed_trees_is_read_every_time(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = os.path.join(tmp, "spec.toml")
            for value in (1, 2):
                with open(path, "w", encoding="utf-8") as fh:
                    fh.write("schema = %d\n" % value)
                self.assertEqual({"schema": value}, corpus.load_toml(path))


if __name__ == "__main__":
    unittest.main()
