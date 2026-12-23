"""Mission dkn4_background_dock: the DKN-4 lane's run (two background ships of one flight dock).

The host (`dkn-drift-dock-lko`) hands over the watcher, already recorded by the seam, with
a tug drifting onto a station's port 100 m off. The machine switches to the station and to
the tug, rolls each a little so that the recording takes it in, goes back to the watcher
before the ports meet (about 49 s after the save) and waits for them to dock with nobody
flying either. The scenario's seam steps then commit the flight.

A THIN shell: every decision is the pure ``mlib.bgd_decide`` machine and
``mlib.evaluate_bgd_assertions``; the connect, fly loop, logging and result write are the
shared ``mission_runner`` runtime. ``import krpc`` is lazy inside ``mission_runner``, so
this module imports clean on the base interpreter.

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

MISSION_NAME = "dkn4_background_dock"


def build_state(params: dict):
    return mlib.bgd_initial_state(mlib.bgd_params_from_dict(params))


def decide(state, snapshot):
    return mlib.bgd_decide(state, snapshot)


def evaluate(frames, params: dict, state=None) -> List[mlib.AssertionOutcome]:
    return mlib.evaluate_bgd_assertions(frames, mlib.bgd_params_from_dict(params), state)


def make_control() -> mission_runner.MissionControl:
    # Raw kRPC. `read_vessel_name` is every switch's read-back; `read_docking` carries the
    # vessel count, the dock's whole evidence.
    return mission_runner.KrpcMissionControl(use_mechjeb=False,
                                             read_vessel_name=True,
                                             read_docking=True,
                                             client_name=MISSION_NAME)


SPEC = mission_runner.MissionSpec(
    name=MISSION_NAME,
    build_state=build_state,
    decide=decide,
    evaluate=evaluate,
    make_control=make_control,
    # Real time throughout: rails warp would pack the drifting ships.
    allow_rails_warp=False,
    max_physics_warp=0.0,
    # Every assertion is machine-carried evidence; no settle tail to sample.
    settle_frames=0,
)


def main(argv: Optional[List[str]] = None) -> int:
    return mission_runner.main_from_spec(SPEC, argv)


if __name__ == "__main__":
    sys.exit(main())
