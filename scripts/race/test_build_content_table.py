#!/usr/bin/env python3
"""Tests of build_content_table.py: python3 -m unittest discover -s scripts/race -q

The synthetic dumps are what the in-game dump tool's own code writes of a made-up game
(Source/Parsek.Tests/Generators/SyntheticRaceContent.cs); RaceContentTableTests.cs reads the table
this script makes of them.
"""

import contextlib
import io
import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import build_content_table as bct  # noqa: E402

SYNTHETIC = os.path.join(bct.DUMPS, "synthetic")
SYNTHETIC_ID = "race-content-999"


def read(*path):
    with open(os.path.join(*path), encoding="utf-8", newline="") as f:
        return f.read()


def dumps_of(folder, change=None):
    """The three dumps; `change` is {source: (old, new)}, each found at least once."""
    out = {}
    for source in bct.SOURCES:
        text = read(folder, source + ".dump.cfg")
        for old, new in (change or {}).get(source, ()):
            if old not in text:
                raise AssertionError("%r is not in %s" % (old, source))
            text = text.replace(old, new)
        out[source] = bct.Dump(text)
    return out


class BuildTests(unittest.TestCase):
    maxDiff = None

    def refused(self, change, table_id=SYNTHETIC_ID):
        with self.assertRaises(bct.Refused) as caught:
            bct.build(table_id, dumps_of(SYNTHETIC, change))
        return str(caught.exception)

    def test_the_synthetic_table(self):
        self.assertEqual(read(SYNTHETIC, "table.cfg"), bct.build(SYNTHETIC_ID, dumps_of(SYNTHETIC)))

    def test_every_shipped_table_is_what_its_dumps_give(self):
        ids = sorted(name for name in os.listdir(bct.DUMPS) if name != "synthetic")
        tables = sorted(os.listdir(bct.TABLES)) if os.path.isdir(bct.TABLES) else []
        self.assertEqual([i + ".cfg" for i in ids], tables)
        for table_id in ids:
            self.assertEqual(read(bct.TABLES, table_id + ".cfg"), bct.build(table_id, dumps_of(os.path.join(bct.DUMPS, table_id))))

    def test_windows_line_ends_give_the_same_table(self):
        dumps = {s: bct.Dump(read(SYNTHETIC, s + ".dump.cfg").replace("\n", "\r\n")) for s in bct.SOURCES}
        self.assertEqual(read(SYNTHETIC, "table.cfg"), bct.build(SYNTHETIC_ID, dumps))

    def test_a_changed_tree_is_refused(self):
        why = self.refused({"stock": [("\nnode = general|20|", "\nnode = general|15|")]})
        self.assertIn("stock: the game's tech tree is not the stock file's: general", why)
        self.assertIn("restock: node lines differ from the stock install's: general", why)

    def test_a_tree_changed_in_every_install_is_refused(self):
        change = [("\nnode = general|20|", "\nnode = general|15|")]
        self.assertIn("restock-plus: the game's tech tree is not", self.refused({s: change for s in bct.SOURCES}))

    def test_two_trees_or_no_stock_file_are_refused(self):
        self.assertIn("holds 2 tech trees", self.refused({"stock": [("trees = 1", "trees = 2")]}))
        self.assertIn("stock: the game's tech tree is not", self.refused({"stock": [("stockNode", "otherNode")]}))

    def test_a_tree_mod_and_an_unknown_mod_are_refused(self):
        why = self.refused({"restock": [("folder = MechJeb2", "folder = CommunityTechTree\nfolder = NearFuturePropulsion")]})
        self.assertIn("restock: a mod that changes the tech tree is installed: CommunityTechTree", why)
        self.assertIn("restock: folders this script does not know in GameData: NearFuturePropulsion", why)

    def test_a_dump_given_as_another_install_is_refused(self):
        self.assertIn("stock: GameData also has ReStock:", self.refused({"stock": [("folder = Squad\n", "folder = Squad\nfolder = ReStock\n")]}))
        self.assertIn("restock-plus: GameData lacks ReStockPlus", self.refused({"restock-plus": [("folder = ReStockPlus\n", "")]}))

    def test_a_missing_part_set_is_refused(self):
        self.assertIn("stock: no part of breaking-ground", self.refused({"stock": [("SquadExpansion/Serenity/", "Squad/")]}))
        self.assertIn("restock-plus: no part of restock-plus", self.refused({"restock-plus": [("ReStockPlus/Parts", "Squad/Parts")]}))

    def test_a_part_of_no_set_is_refused(self):
        self.assertIn("part rtg from 'ReStock/Parts/Electrical/i' belongs to no part set",
                      self.refused({"restock": [("Squad/Parts/Electrical/i", "ReStock/Parts/Electrical/i")]}))

    def test_names_twice_and_with_an_underscore_are_refused(self):
        why = self.refused({"stock": [("part = rtg|", "part = rotor|"), ("part = adapter|", "part = adapter_v2|"),
                                      ("node = general|20|False|False|start\n", "node = general|20|False|False|start\n" * 2)]})
        self.assertIn("stock: parts twice: rotor", why)
        self.assertIn("(an underscore): adapter_v2", why)
        self.assertIn("stock: node twice: general", why)

    def test_a_variant_listed_twice_is_read_once(self):
        lines = [line for line in read(SYNTHETIC, "restock-plus.dump.cfg").split("\n") if line.startswith("variant = Truss|")]
        self.assertEqual(2, len(lines))
        self.assertEqual(lines[0], lines[1])
        self.assertEqual(1, bct.build(SYNTHETIC_ID, dumps_of(SYNTHETIC)).count(lines[0] + "\n"))

    def test_two_variants_of_one_name_with_different_values_are_refused(self):
        self.assertIn("stock: part adapter has two variants of one name with different values",
                      self.refused({"stock": [("\nvariant = Solid|", "\nvariant = Solid|0000\nvariant = Solid|")]}))

    def test_a_part_that_changes_its_set_is_refused(self):
        self.assertIn("restock: part rtg is of making-history here and of base before",
                      self.refused({"restock": [("Squad/Parts/Electrical/i", "SquadExpansion/MakingHistory/i")]}))

    def test_another_resource_in_one_install_is_refused(self):
        self.assertIn("restock: resource lines differ from the stock install's: LiquidFuel",
                      self.refused({"restock": [("\nresource = LiquidFuel|", "\nresource = LiquidFuel|1")]}))

    def test_other_physics_or_planets_in_one_install_are_refused(self):
        why = self.refused({"restock": [("\nphysics = DragMultiplier|8", "\nphysics = DragMultiplier|4")],
                            "restock-plus": [("\nworld = Mun|200000|", "\nworld = Mun|200001|")]})
        self.assertIn("restock: physics lines differ from the stock install's: DragMultiplier", why)
        self.assertIn("restock-plus: world lines differ from the stock install's: Mun", why)

    def test_a_body_needs_its_world_line(self):
        self.assertIn("stock: not both a body and a world line for Moon, Mun",
                      self.refused({"stock": [("\nworld = Mun|", "\nworld = Moon|")]}))

    def test_a_kind_of_line_missing_or_unknown_is_refused(self):
        why = self.refused({s: [("\n%s = " % key, "\ntitle = ") for key in ("resource", "body", "physics", "world")]
                            for s in bct.SOURCES})
        for key in ("resource", "body", "physics", "world"):
            self.assertIn("stock: no %s line" % key, why)
        self.assertIn("restock-plus: lines the dump tool does not write: title", why)

    def test_other_formats_and_ids_are_refused(self):
        self.assertIn("stock: dumpFormat is ['2'], this script reads 3", self.refused({"stock": [("dumpFormat = 3", "dumpFormat = 2")]}))
        self.assertIn("is no table id", self.refused({}, "race-content-01"))

    def test_a_damaged_dump_is_refused(self):
        for text in ("dumpFormat = 3\npart = a|b", "nonsense\n", "value = mass=1\n", "part = a|b\n"):
            with self.assertRaises(bct.Refused):
                bct.Dump(text)

    def test_the_command_writes_once(self):
        args = ["--id", SYNTHETIC_ID]
        for source in bct.SOURCES:
            args += ["--" + source, os.path.join(SYNTHETIC, source + ".dump.cfg")]
        with tempfile.TemporaryDirectory() as root:
            args += ["--tables-dir", os.path.join(root, "t"), "--dumps-dir", os.path.join(root, "d")]
            out = io.StringIO()
            with contextlib.redirect_stdout(out):
                self.assertEqual(0, bct.main(args))
            self.assertEqual(read(SYNTHETIC, "table.cfg"), read(root, "t", SYNTHETIC_ID + ".cfg"))
            for source in bct.SOURCES:
                self.assertEqual(read(SYNTHETIC, source + ".dump.cfg"), read(root, "d", SYNTHETIC_ID, source + ".dump.cfg"))
            self.assertIn("66 physics lines, 2 world lines, DragMultiplier 8, Kerbin 600000", out.getvalue())
            self.assertIn("restock-plus has its own version of 6 stock parts", out.getvalue())
            out = io.StringIO()
            with contextlib.redirect_stdout(out):
                self.assertEqual(1, bct.main(args))
            self.assertIn("exists. A game may name it already", out.getvalue())


if __name__ == "__main__":
    unittest.main()
