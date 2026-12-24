"""Mission b51_park_landing: a ship already in orbit round a body waits there and lands.

THE POINT (the Parsek surface, not the rocketry). The recording is the product: the host
save carries a committed flight whose ship still flies (it has just undocked from a station
round Duna), Parsek takes that flight up again, and this mission adds its last part, so one
recorded flight reads ground -> docked stop at another planet -> landing there.

THE SHAPE: the B5 machine's own park and landing tail with nothing before it. `startInPark`
checks the park on the first frames and enters PARK where a capture burn would have left the
ship; the dwell (on rails), MechJeb's untargeted landing, the settled hold and the surface
commit are B17L's, live-proven there. There is no b51_decide.

WHAT IT ASSERTS: the start park, the dwell, a settled landing on the named body and the
commit (evaluate_b5_assertions without its three transfer rows). It asserts nothing about
what Parsek recorded: the spec reads that off KSP.log and the save.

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

MISSION_NAME = "b51_park_landing"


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
    # B17's channels: the PARK tumble gate reads read_docking, the landing tail
    # read_landing. Each fails closed at its unread sentinel.
    return mission_runner.KrpcMissionControl(
        use_mechjeb=True, client_name=MISSION_NAME, read_docking=True,
        read_node_executor=True, read_periapsis=True, read_landing=True)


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
