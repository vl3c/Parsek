"""The injection-preset four-surface sync cell run.py's own comment promised
("The sync is manual; a cell asserting the two sets are equal is the fix, and
is not yet written" -- now it is). A preset must exist on ALL FOUR surfaces or
the harness fails open in a specific, measured way (HARNESS-INJECT-FAILS-OPEN,
run.py's _inject_postcondition_missing docstring): present in hlib but missing
in run.py validates clean, stages NO injection, runs NO postcondition, and
boots an un-injected save.

Surfaces:
  1. hlib.INJECTED_RECORDINGS      (spec validation; "none" is the no-op)
  2. run.py RP_SIDECAR_BY_PRESET   (staging + fail-closed postcondition)
  3. scripts/inject-recordings.ps1 $injectFilterByPreset (the xUnit filter map)
  4. Source/Parsek.Tests/SyntheticRecordingTests.cs Inject* facts (the
     injectors themselves; asserted by source text, the
     CommittedBatchTallySourceSyncTests precedent for reading outside
     harness/)

Runnable with the stdlib runner only (NO pytest, NO KSP, NO network)::

    cd harness && python -m unittest discover -s lib -q
"""

import os
import re
import sys
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS = os.path.dirname(_HERE)
_REPO = os.path.dirname(_HARNESS)
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)
if _HARNESS not in sys.path:
    sys.path.insert(0, _HARNESS)

import hlib  # noqa: E402
import run  # noqa: E402


def _read(path):
    with open(path, "r", encoding="utf-8", errors="replace") as fh:
        return fh.read()


class InjectionPresetSyncTests(unittest.TestCase):
    def _run_py_presets(self):
        # Parse run.py's table from source text rather than importing run.py
        # (importing the shell pulls its CLI/env side surface into a unit
        # test; the table is a literal, so text is the honest source).
        text = _read(os.path.join(_HARNESS, "run.py"))
        m = re.search(r"RP_SIDECAR_BY_PRESET = \{(.*?)\}", text, re.S)
        self.assertIsNotNone(m, "run.py RP_SIDECAR_BY_PRESET not found")
        return set(re.findall(r"\"([a-z0-9-]+)\"\s*:", m.group(1)))

    def _ps1_presets(self):
        text = _read(os.path.join(_REPO, "scripts", "inject-recordings.ps1"))
        m = re.search(r"\$injectFilterByPreset = @\{(.*?)\}", text, re.S)
        self.assertIsNotNone(m, "ps1 $injectFilterByPreset not found")
        return dict(re.findall(r"\"([a-z0-9-]+)\"\s*=\s*\"(\w+)\"", m.group(1)))

    def test_all_four_surfaces_carry_the_same_preset_set(self):
        hlib_presets = set(hlib.INJECTED_RECORDINGS) - {"none"}
        run_presets = self._run_py_presets()
        ps1 = self._ps1_presets()
        self.assertEqual(hlib_presets, run_presets,
                         "hlib.INJECTED_RECORDINGS vs run.py "
                         "RP_SIDECAR_BY_PRESET drifted")
        self.assertEqual(hlib_presets, set(ps1),
                         "hlib.INJECTED_RECORDINGS vs inject-recordings.ps1 "
                         "$injectFilterByPreset drifted")

    def test_every_ps1_filter_names_a_real_xunit_inject_fact(self):
        ps1 = self._ps1_presets()
        source = _read(os.path.join(
            _REPO, "Source", "Parsek.Tests", "SyntheticRecordingTests.cs"))
        for preset, fact in sorted(ps1.items()):
            self.assertRegex(
                source, r"public void %s\(\)" % re.escape(fact),
                "preset %r maps to xUnit fact %r which does not exist in "
                "SyntheticRecordingTests.cs" % (preset, fact))


class ForgedPresetFamilyTests(unittest.TestCase):
    """`forged-<flight>`: no table row per flight, so the name itself is checked on every surface."""

    def _flights(self, name):
        # The list is one partial class over several files (ForgedFlights.Tours.cs).
        folder = os.path.join(_REPO, "Source", "Parsek.Tests", "LoopRules")
        text = "\n".join(_read(os.path.join(folder, f)) for f in sorted(os.listdir(folder))
                         if f == name + ".cs" or (f.startswith(name + ".") and f.endswith(".cs")))
        return set(re.findall(r"(?m)^\s+Add(?:WithLander)?\(\"([a-z0-9-]+)\"", text))

    def test_every_forged_lane_names_a_flight_of_its_install(self):
        # The flights of several ships are named after the moon a probe goes to, and all of them together.
        probes = _read(os.path.join(_REPO, "Source", "Parsek.Tests", "LoopRules", "ProbesToJool.cs"))
        together = re.search(r"\bAll = \"([a-z0-9-]+)\"", probes).group(1)
        retouched = _read(os.path.join(_REPO, "Source", "Parsek.Tests", "LoopRules", "RetouchedFlights.cs"))
        # A flight a player made, rebuilt.
        flown = re.search(r"\bName = \"([a-z0-9-]+)\"", _read(
            os.path.join(_REPO, "Source", "Parsek.Tests", "LoopRules", "HomeFromMinmus.cs"))).group(1)
        stock = self._flights("ForgedFlights") | {together, flown} | set(
            re.findall(r"internal const string \w+ = \"([a-z0-9-]+)\"", retouched)) | {
            "carrier-probe-" + moon.lower() for moon in re.findall(r"\bMoon = \"(\w+)\"", probes)}
        own = self._flights("RescaledFlights")
        self.assertTrue(own)
        # prefix -> (flights, install)
        packs = {"forged-opm-": (self._flights("OuterPlanetsFlights"), "modded-planets"),
                 "forged-mpe-": (self._flights("MinorPlanetsFlights"), "modded-minor-planets"),
                 # The stock flights again, in a system 2.5 times larger.
                 "forged-x25-": (stock, "modded-rescale"),
                 # And in JNSQ's, with some between bodies stock does not have.
                 "forged-jnsq-": (stock | own, "modded-jnsq")}
        self.assertTrue(stock and all(flights for flights, _ in packs.values()))
        for prefix in packs:
            self.assertFalse([n for n in stock if ("forged-" + n).startswith(prefix)],
                             "a stock flight cannot be told from one named %s..." % prefix)
        lanes = 0
        folder = os.path.join(_HARNESS, "scenarios")
        for name in sorted(os.listdir(folder)):
            text = _read(os.path.join(folder, name)) if name.endswith(".toml") else ""
            m = re.search(r"(?m)^injectedRecordings\s*=\s*\"(forged-[^\"]*)\"", text)
            if not m:
                continue
            lanes += 1
            preset = m.group(1)
            self.assertTrue(hlib.is_forged_preset(preset), preset)
            install = re.search(r"(?m)^instanceProfile\s*=\s*\"([^\"]*)\"", text).group(1)
            prefix = next((p for p in packs if preset.startswith(p)), "forged-")
            flights, needs = packs.get(prefix, (stock, None))
            flight = preset[len(prefix):]
            if flights is stock and flight.startswith("old-route-"):
                # The same flight in a save that already holds its route (ForgedSave.OldRoute).
                flight = flight[len("old-route-"):]
            if flights is stock and flight.startswith("old-loop-"):
                # The same flight in a save that already loops it (ForgedSave.OldLoop).
                flight = flight[len("old-loop-"):]
            self.assertIn(flight, flights, name)
            if needs:
                self.assertEqual(needs, install, name)
            else:
                self.assertNotIn(install, [n for _, n in packs.values()], name)
        self.assertGreater(lanes, 0)

    def test_the_family_is_known_on_every_surface(self):
        self.assertTrue(hlib.is_forged_preset("forged-kerbin-orbit"))
        for bad in ("forged-", "forged", "forged-Kerbin", "forged-a b", "none", None):
            self.assertFalse(hlib.is_forged_preset(bad), bad)
        self.assertIn("inj in INJECTION_PRESETS or hlib.is_forged_preset(inj)",
                      _read(os.path.join(_HARNESS, "run.py")))
        ps1 = _read(os.path.join(_REPO, "scripts", "inject-recordings.ps1"))
        self.assertIn("$isForged = $Preset -cmatch '^forged-[a-z0-9-]+$'", ps1)
        self.assertIn('$injectFilter = "InjectForgedFlight"', ps1)
        self.assertIn("$env:PARSEK_INJECT_PRESET = $Preset", ps1)
        source = _read(os.path.join(_REPO, "Source", "Parsek.Tests", "SyntheticRecordingTests.cs"))
        self.assertIn("public void InjectForgedFlight()", source)
        self.assertIn('GetEnvironmentVariable("PARSEK_INJECT_PRESET")', source)
        self.assertIn('TreeName = "Forged ship"',
                      _read(os.path.join(_REPO, "Source", "Parsek.Tests", "LoopRules", "ForgeWriter.cs")))

    def test_a_flight_of_several_ships_is_found_by_its_own_tree_name(self):
        self.assertIn("w.tree.TreeName = name;",
                      _read(os.path.join(_REPO, "Source", "Parsek.Tests", "LoopRules", "ForgeWriter.Ships.cs")))
        self.assertEqual("treeName = carrier-four-probes-jool-moons",
                         run.forged_tree_token("forged-carrier-four-probes-jool-moons"))
        self.assertEqual("treeName = Forged ship", run.forged_tree_token("forged-kerbin-two-stations"))


if __name__ == "__main__":
    unittest.main()
