"""Gates for `harness/tools/build_psub_sunkworks.py` (PP-193's submarine with Sunk Works Maritime parts).

Stdlib only; no KSP. ASCII only.
"""
import importlib.util
import os
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

_spec = importlib.util.spec_from_file_location(
    "build_psub_sunkworks", os.path.join(HARNESS_ROOT, "tools", "build_psub_sunkworks.py"))
builder = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(builder)


class PsubSunkWorksTests(unittest.TestCase):
    def setUp(self):
        self.source = builder._files(builder.SOURCE_DIR)["persistent.sfs"].decode("utf-8")
        self.lines = builder.build_sfs_text(self.source).split("\n")
        lo, hi = builder._splashed.vessel_span(self.lines, "PSUB-1")
        self.parts = [self.lines[a:b] for a, b in builder.part_spans(self.lines, lo, hi)]

    def test_the_committed_fixture_is_the_builders_output(self):
        self.assertEqual(builder.expected_files(), builder._files(builder.OUT_DIR))

    def test_the_two_parts_stand_on_the_hulls_skin(self):
        self.assertEqual(30, len(self.parts))
        for part, name, x in ((self.parts[28], "wbiBallastControlValve", "0.625"),
                              (self.parts[29], "wbiEbbTide", "-0.625")):
            for value in ("name = " + name, "parent = 3", "position = %s,-1.25,0" % x, "attm = 1",
                          "srfN = srfAttach, 3"):
                self.assertIn("\t\t\t\t" + value, part)

    def test_no_id_is_used_twice(self):
        for key in ("cid", "uid", "persistentId"):
            ids = [next(l for l in p if l.startswith("\t\t\t\t%s = " % key)) for p in self.parts]
            self.assertEqual(len(ids), len(set(ids)), key)

    def test_only_the_hull_the_title_and_the_new_parts_differ(self):
        was = self.source.split("\n")
        lo, hi = builder._splashed.vessel_span(was, "PSUB-1")
        before = [was[a:b] for a, b in builder.part_spans(was, lo, hi)]
        self.assertEqual([3], [i for i in range(28) if before[i] != self.parts[i]])
        self.assertEqual(1, sum("RESOURCE" in l for l in self.parts[3]))
        self.assertIn("\t\t\t\t\tname = IntakeLqd", self.parts[3])
        self.assertIn("\tTitle = psub-sunkworks (SANDBOX)", self.lines)

    def test_another_ship_is_refused(self):
        for bad in (self.source.replace("Title = psub-splashed", "Title = other"),
                    self.source.replace("\t\t\t\tname = fuelTankSmall\n", "\t\t\t\tname = other\n")):
            with self.assertRaises(SystemExit):
                builder.build_sfs_text(bad)


if __name__ == "__main__":
    unittest.main()
