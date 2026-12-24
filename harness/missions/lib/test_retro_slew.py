"""B4's retrograde slew rate: the opt-in kRPC AutoPilot ``stopping_time``
(spec key ``retroStoppingTimeSeconds``), from the params to the autopilot object.

NO krpc, NO KSP, NO network.
"""

import os
import sys
import tomllib
import types
import unittest
from unittest import mock

_HERE = os.path.dirname(os.path.abspath(__file__))
_MISSIONS = os.path.dirname(_HERE)
_HARNESS = os.path.dirname(_MISSIONS)
if _MISSIONS not in sys.path:
    sys.path.insert(0, _MISSIONS)

import mission_runner              # noqa: E402
import mlib                        # noqa: E402
from mlib import Action            # noqa: E402
from test_shells import snap       # noqa: E402


def _spec_params(name):
    with open(os.path.join(_HARNESS, "scenarios", name + ".toml"), "rb") as fh:
        return tomllib.load(fh)["driver"]["missionParams"]


B4 = "B4-reentry-splashdown"


def _slew_action(params):
    st = mlib.replace(mlib.b4_initial_state(params), phase=mlib.B4_ORBIT)
    _st, actions = mlib.b4_decide(st, snap(ut=300.0, altitude=80000.0, apoapsis=84000.0,
                                           periapsis=76000.0, body="Kerbin"))
    return actions


class _FakeAutoPilot(object):
    def __init__(self, refuse=False):
        self._refuse = refuse
        self._stopping_time = "default"
        self.engaged_with = None

    @property
    def stopping_time(self):
        return self._stopping_time

    @stopping_time.setter
    def stopping_time(self, value):
        if self._refuse:
            raise AttributeError("no stopping_time")
        self._stopping_time = value

    def engage(self):
        self.engaged_with = self._stopping_time


def _perform(action, refuse=False):
    ap = _FakeAutoPilot(refuse)
    vessel = types.SimpleNamespace(auto_pilot=ap, control=types.SimpleNamespace(),
                                   orbital_reference_frame="ORBITAL",
                                   surface_velocity_reference_frame="AIRFLOW")
    c = mission_runner.KrpcMissionControl()
    c._conn = types.SimpleNamespace(
        space_center=types.SimpleNamespace(active_vessel=vessel))
    lines = []
    with mock.patch.object(mission_runner, "_stdout_sink", lines.append):
        c.perform(action)
    return ap, lines


class RetroSlewTests(unittest.TestCase):

    def test_the_key_rides_the_point_retrograde_action(self):
        params = dict(_spec_params(B4))
        self.assertEqual([Action(mlib.ACTION_AP_POINT_RETROGRADE, 3.0)],
                         _slew_action(mlib.b4_params_from_dict(params)))
        params.pop("retroStoppingTimeSeconds")
        self.assertEqual([Action(mlib.ACTION_AP_POINT_RETROGRADE)],
                         _slew_action(mlib.b4_params_from_dict(params)))

    def test_the_runner_sets_it_before_the_engage(self):
        ap, lines = _perform(Action(mlib.ACTION_AP_POINT_RETROGRADE, 3.0))
        self.assertEqual((3.0, 3.0, 3.0), ap.engaged_with)
        self.assertEqual((15.0, 15.0, 15.0), ap.deceleration_time)
        self.assertEqual((0.0, -1.0, 0.0), ap.target_direction)
        self.assertTrue(any("stopping_time=3.00 s" in l for l in lines))

    def test_the_reentry_turn_points_the_shield_along_the_airflow(self):
        ap, lines = _perform(Action(mlib.ACTION_AP_POINT_SHIELD_FORWARD))
        self.assertEqual("AIRFLOW", ap.reference_frame)
        self.assertEqual((0.0, -1.0, 0.0), ap.target_direction)
        self.assertEqual("default", ap.engaged_with)
        self.assertEqual([], lines)

    def test_without_the_key_krpcs_default_is_left_alone(self):
        ap, lines = _perform(Action(mlib.ACTION_AP_POINT_RETROGRADE))
        self.assertEqual("default", ap.engaged_with)
        self.assertEqual([], lines)

    def test_a_refused_write_is_named_and_the_slew_still_engages(self):
        ap, lines = _perform(Action(mlib.ACTION_AP_POINT_RETROGRADE, 3.0), refuse=True)
        self.assertEqual("default", ap.engaged_with)
        self.assertTrue(any("stopping_time not set" in l for l in lines))

    def test_the_armed_lanes(self):
        scen = os.path.join(_HARNESS, "scenarios")
        armed = {}
        for name in sorted(os.listdir(scen)):
            if name.endswith(".toml"):
                with open(os.path.join(scen, name), "rb") as fh:
                    mp = tomllib.load(fh).get("driver", {}).get("missionParams", {})
                if "retroStoppingTimeSeconds" in mp:
                    armed[name[:-5]] = mp["retroStoppingTimeSeconds"]
        self.assertEqual({B4: 3, "MAPBR-1-rewatch-seam-bridge-later-piece": 3}, armed)


if __name__ == "__main__":
    unittest.main()
