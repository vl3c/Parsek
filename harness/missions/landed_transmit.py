"""Mission landed_transmit: the CS-8 lane's run (science sent from a ship long at rest).

The scenario's seam steps fly and land the ship with a crew report aboard. This mission only
presses Transmit, the one player action with no seam verb, and waits for the career science
pool to rise. The ship stays on the ground; the seam ends the flight.

A THIN shell: every decision is the pure ``mlib.ltx_decide`` machine and
``mlib.evaluate_ltx_assertions``; the connect, fly loop, logging and result write are the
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

MISSION_NAME = "landed_transmit"


def build_state(params: dict):
    return mlib.ltx_initial_state(mlib.ltx_params_from_dict(params))


def decide(state, snapshot):
    return mlib.ltx_decide(state, snapshot)


def evaluate(frames, params: dict, state=None) -> List[mlib.AssertionOutcome]:
    return mlib.evaluate_ltx_assertions(frames, mlib.ltx_params_from_dict(params), state)


def make_control() -> mission_runner.MissionControl:
    # `read_science` arms the data count and the career pool, the whole evidence.
    # `tolerate_unreadable_nodes`: a career without the Tracking Station upgrade refuses the
    # maneuver-node read, and three refusals would read as a lost vessel (the finding on
    # science_bench_recover's own make_control).
    return mission_runner.KrpcMissionControl(use_mechjeb=False, client_name=MISSION_NAME,
                                             read_science=True,
                                             tolerate_unreadable_nodes=True)


SPEC = mission_runner.MissionSpec(
    name=MISSION_NAME,
    build_state=build_state,
    decide=decide,
    evaluate=evaluate,
    make_control=make_control,
    allow_rails_warp=False,
    max_physics_warp=0.0,
    # The one assertion is machine-carried evidence; no settle tail to sample.
    settle_frames=0,
)


def main(argv: Optional[List[str]] = None) -> int:
    return mission_runner.main_from_spec(SPEC, argv)


if __name__ == "__main__":
    sys.exit(main())
