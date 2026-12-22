"""Fixture gates for `sandbox-ksc-moved` (the KSW-1 host) and the committed test sites the
`modded-sites` profile installs. Stdlib only; ASCII only; no em dashes."""

from __future__ import annotations

import importlib.util
import os
import re
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS = os.path.dirname(_HERE)
_SITES = os.path.join(_HARNESS, "provision", "gamedata", "ParsekTestLaunchSites")
_INGAME = os.path.join(os.path.dirname(_HARNESS), "Source", "Parsek", "InGameTests",
                       "ModdedLaunchSiteInGameTests.cs")


def _load_builder():
    path = os.path.join(_HARNESS, "tools", "build_sandbox_ksc_moved.py")
    spec = importlib.util.spec_from_file_location("build_sandbox_ksc_moved", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def _read(path):
    with open(path, encoding="utf-8") as fh:
        return fh.read()


class ModdedSitesFixtureTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()

    def test_committed_bytes_match_the_builder(self):
        self.assertEqual([], self.builder.check())

    def test_the_save_names_the_committed_second_space_center(self):
        names = re.findall(r"(?m)^\t\t\tname = (\S+)$",
                           _read(os.path.join(_SITES, "SecondSpaceCenter.cfg")))
        self.assertEqual([self.builder.SITE], names)

    def test_the_in_game_cells_name_the_test_pads_where_the_configs_put_them(self):
        cfg = _read(os.path.join(_SITES, "TestPads.cfg"))
        source = _read(_INGAME)
        groups = dict((g, (lat, lon)) for g, lat, lon in re.findall(
            r"Group = (\S+)\n[^}]*?RefLatitude = (\S+)\n\s*RefLongitude = (\S+)", cfg))
        sites = re.findall(r"Group = (\S+)\n[^}]*?LaunchSiteName = ([^\n]+)", cfg)
        self.assertEqual(["Parsek Test Pad", "Parsek Test Mun Pad", "Parsek Test Duna Pad"],
                         [name for group, name in sites if group in groups])
        for group, name in sites:
            self.assertIn('"%s"' % name, source)
            self.assertIn("%s, %s);" % groups[group], source)

    def test_no_site_is_at_an_all_zero_relative_position(self):
        # Kerbal Konstructs reads 0,0,0 as "no position given" and skips the instance.
        positions = re.findall(r"RelativePosition = ([^\n]+)",
                               _read(os.path.join(_SITES, "TestPads.cfg")))
        self.assertEqual(3, len(positions))
        for position in positions:
            self.assertTrue(any(float(v) != 0 for v in position.split(",")), position)


if __name__ == "__main__":
    unittest.main()
