"""Mission b52_planned_departure: a trip between planets whose first burn was computed when
the lane was written, for the trips MechJeb does not plan.

THE POINT (the Parsek surface, not the rocketry). The recording is the product: a slow trip of
more than one and a half turns round the Sun, and a fast one on an open path, are arcs the
re-aimed loop has to fly, and MechJeb's planner answers with the usual half-turn trip alone.

THE SHAPE: the B5 machine from its orbit-start gate on, as B25 flies it, with two keys more.
`plannedNodeUt` / `plannedNodeProgradeMps` are the ejection node (the host save fixes the orbit,
`harness/tools/build_kerbin_park_nerv.py` says how the numbers were found), and
`correctionHoldUt` keeps the first correction of a trip of more than one turn until the target
is within one turn, which is as far as stock and MechJeb look. MechJeb flies the burns and plans
the corrections; the capture, the park and the commit are B17's. There is no b52_decide.

WHAT IT ASSERTS: evaluate_b5_assertions' rows, as B17. It asserts nothing about what Parsek
recorded: the spec reads that off KSP.log and the save.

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

MISSION_NAME = "b52_planned_departure"


def build_state(params: dict):
    """The shared B5 phase-machine state from the missionParams."""
    return mlib.b5_initial_state(mlib.b5_params_from_dict(params))


def decide(state, snapshot):
    return mlib.b5_decide(state, snapshot)


def evaluate(frames, params: dict, state=None) -> List[mlib.AssertionOutcome]:
    return mlib.evaluate_b5_assertions(
        frames, mlib.b5_params_from_dict(params),
        phases_reached=tuple(getattr(state, "phases_reached", ()) or ()),
        min_target_altitude=getattr(state, "min_target_altitude", None),
        state=state)


def make_control() -> mission_runner.MissionControl:
    # B25's channels. Each fails closed at its unread sentinel.
    return mission_runner.KrpcMissionControl(
        use_mechjeb=True, client_name=MISSION_NAME, read_docking=True,
        read_node_executor=True, read_periapsis=True)


SPEC = mission_runner.MissionSpec(
    name=MISSION_NAME,
    build_state=build_state,
    decide=decide,
    evaluate=evaluate,
    make_control=make_control,
    allow_rails_warp=True,
    max_physics_warp=4.0,
    # The verdict is machine-carried and the terminal frame follows the commit.
    settle_frames=0,
)


def main(argv: Optional[List[str]] = None) -> int:
    return mission_runner.main_from_spec(SPEC, argv)


if __name__ == "__main__":
    sys.exit(main())
