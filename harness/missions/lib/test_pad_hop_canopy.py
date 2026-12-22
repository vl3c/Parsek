"""The pad-hop lanes' parachute trigger: high enough that the canopy has settled well
above the ground, low enough that the lane does not hang under it for minutes at 1x.

The band comes from measurement (B1-pad-hop.toml, 2026-12-21): 24 archived descents on
23 lanes, all triggered at 2,500 m, were under 12 m/s of sink by 1,565 to 1,739 m, so the
brake costs at most 935 m, and then spent 222 to 250 s at about 6.7 m/s, all at 1x.
"""
import os
import tomllib
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_SCENARIOS = os.path.join(os.path.dirname(os.path.dirname(_HERE)), "scenarios")

# The missions that fly the pad-hop craft to the ground under its own canopy.
PAD_HOP_MISSIONS = ("b1_pad_hop", "b1_pad_hop_career", "science_bench_recover",
                    "record_climb_rewind")

WORST_BRAKE_METERS = 935.0          # 2,500 m trigger to 12 m/s of sink, worst of 24
PAD_ALTITUDE_METERS = 70.0          # KSC pad above sea level (the trigger reads ASL)
SETTLED_MARGIN_METERS = 300.0       # settled canopy left above the pad: 45 s at 6.7 m/s
CANOPY_SINK_MPS = 6.7
MAX_CANOPY_SECONDS = 90.0           # no lane pays more 1x canopy time than this

MIN_FULL_DEPLOY_ALT = WORST_BRAKE_METERS + PAD_ALTITUDE_METERS + SETTLED_MARGIN_METERS


def _pad_hop_specs():
    out = {}
    for name in sorted(os.listdir(_SCENARIOS)):
        if not name.endswith(".toml"):
            continue
        with open(os.path.join(_SCENARIOS, name), "rb") as fh:
            spec = tomllib.load(fh)
        driver = spec.get("driver", {})
        if driver.get("mission") in PAD_HOP_MISSIONS:
            out[name] = driver.get("missionParams", {})
    return out


class PadHopCanopyTests(unittest.TestCase):

    def test_every_pad_hop_lane_is_covered(self):
        # A lane that stops writing the key would fly the craft file's own 1,000 m,
        # under the floor below. 22 lanes on 2026-12-22 (RB-2 merged into RB-3); a new one just raises this.
        specs = _pad_hop_specs()
        self.assertGreaterEqual(len(specs), 22)
        for name, params in specs.items():
            with self.subTest(spec=name):
                self.assertIn("chuteFullDeployAltMeters", params)

    def test_the_canopy_settles_well_above_the_pad(self):
        for name, params in _pad_hop_specs().items():
            with self.subTest(spec=name):
                self.assertGreaterEqual(params["chuteFullDeployAltMeters"],
                                        MIN_FULL_DEPLOY_ALT)

    def test_no_lane_hangs_under_the_canopy(self):
        # The measured mean brake is about 850 m; the rest of the way down is at the
        # canopy's own sink rate, at 1x.
        for name, params in _pad_hop_specs().items():
            with self.subTest(spec=name):
                settled = params["chuteFullDeployAltMeters"] - 850.0 - PAD_ALTITUDE_METERS
                self.assertLessEqual(settled / CANOPY_SINK_MPS, MAX_CANOPY_SECONDS)


if __name__ == "__main__":
    unittest.main()
