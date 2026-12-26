"""Mission b5_mun_coast: fly to where the ship coasts into the Mun's SOI by itself, and stop.

CS-5's launch, ascent, transfer burn and course correction (``b5_mun_flyby_return``, whose
params it reads), ended on the first coast frame that has no burn owed and the Mun as the
next SOI. The lane then leaves the ship and warps past the Mun from the Tracking Station
(RACE-33, multiplayer plan R7-05), which no mission can fly: kRPC needs a flight.

A HANDOFF: the passage is not seen here (``mlib.MISSION_HANDOFF_CONTRACTS``).

This is a THIN shell over ``mlib.mun_coast_decide``; ``import krpc`` never happens at module
top, so this module imports clean on the base interpreter (no venv).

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

MISSION_NAME = "b5_mun_coast"


def build_state(params: dict):
    return mlib.mfr_initial_state(mlib.mfr_params_from_dict(params))


def decide(state, snapshot):
    return mlib.mun_coast_decide(state, snapshot)


def evaluate(frames, params: dict, state=None) -> List[mlib.AssertionOutcome]:
    del frames, params
    return mlib.evaluate_mun_coast_assertions(state)


def make_control() -> mission_runner.MissionControl:
    return mission_runner.KrpcMissionControl(use_mechjeb=True, client_name=MISSION_NAME)


SPEC = mission_runner.MissionSpec(
    name=MISSION_NAME,
    build_state=build_state,
    decide=decide,
    evaluate=evaluate,
    make_control=make_control,
    # B5's warp policy.
    allow_rails_warp=True,
    max_physics_warp=4.0,
    # Every row is machine-carried, as in B5: later reads could only spoil a finished flight.
    settle_frames=0,
)


def main(argv: Optional[List[str]] = None) -> int:
    return mission_runner.main_from_spec(SPEC, argv)


if __name__ == "__main__":
    sys.exit(main())
