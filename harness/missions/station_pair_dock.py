"""Mission station_pair_dock: a tug docks with one parked station, then with another.

Lane LSD-5 (the origin half of the supply route station hold, owner ruling R14) boots a
fixture that parks a tug and two stations on one low Kerbin orbit a few tens of metres
apart (harness/tools/build_station_pair_lko.py). The mission docks the tug with the
first station under MechJeb's docking autopilot (the B-DOCK DOCK phase), moves the
station's cargo into the tug's tank and undocks through two mid-mission seam
PartActions, switches back to the tug (the station is dominant after the dock, so the
undock leaves the station active), backs off and coasts, and docks with the second
station. The spec's own seam steps take over from there (the transfer into the second
station, its undock, the commit and the route).

The re-dock lanes (RDK-0 / RDK-2) also turn on `redockSecondTarget` (a third dock with
the second station) and `stabilizeAfterUndock`: after each undock the station is held
under SAS until its spin dies, and the tug is steadied under SAS before it backs off
and again before it targets, each hold bounded (the section comment in mlib says why).

A THIN shell: every decision is the pure ``mlib.spair_decide`` (which delegates both
DOCK legs to ``mlib.bdock_decide``) and ``mlib.evaluate_spair_assertions``; the connect
/ flight / seam bridge / result write are the shared ``mission_runner`` runtime.
``import krpc`` is lazy inside ``mission_runner``, so this module imports clean on the
base interpreter.

GPLv3 (a derivative of the kRPC client; see mission_runner). ASCII only.
"""

from __future__ import annotations

import os
import sys
from typing import List, Optional

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import mission_runner  # noqa: E402
import mlib  # noqa: E402

MISSION_NAME = "station_pair_dock"


def build_state(params: dict):
    return mlib.spair_initial_state(mlib.spair_params_from_dict(params))


def decide(state, snapshot):
    return mlib.spair_decide(state, snapshot)


def evaluate(frames, params: dict, state=None) -> List[mlib.AssertionOutcome]:
    return mlib.evaluate_spair_assertions(
        frames, mlib.spair_params_from_dict(params),
        phases_reached=tuple(getattr(state, "phases_reached", ()) or ()),
        state=state)


def make_control() -> mission_runner.MissionControl:
    # MechJeb for both DOCK legs, the docking telemetry (target distance, port state,
    # part count) and the active vessel's name (the SP-SWITCH read-back gate).
    return mission_runner.KrpcMissionControl(
        use_mechjeb=True, client_name=MISSION_NAME, read_docking=True,
        read_vessel_name=True)


SPEC = mission_runner.MissionSpec(
    name=MISSION_NAME,
    build_state=build_state,
    decide=decide,
    evaluate=evaluate,
    make_control=make_control,
    # A 1x proximity operation throughout: no warp of either kind.
    allow_rails_warp=False,
    max_physics_warp=0.0,
    settle_frames=0,
)


def main(argv: Optional[List[str]] = None) -> int:
    return mission_runner.main_from_spec(SPEC, argv)


if __name__ == "__main__":
    sys.exit(main())
