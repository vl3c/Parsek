"""Mission b49_moon_kerbin_planet: from a parked orbit round a moon of Kerbin, fly to
another planet by way of a low Kerbin periapsis, park there and COMMIT the tree.

THE POINT (the Parsek surface, not the rocketry). No committed recording starts at a
moon and goes to another planet, so the looped-mission planner's moon-launch case
(todo REAIM-MOON-LAUNCH, plan docs/dev/plans/plan-reaim-moon-launch.md) has only a
model flight to be tested on. One script flies the three lanes:

    B49    Minmus orbit -> Kerbin periapsis burn -> Duna orbit
    B49K   the same with a loose Kerbin orbit held for whole revolutions
    B50    B49 from Mun orbit

REUSE. The departure is mor's three functions verbatim (MechJeb's moon-return plan,
the NodeExecutor, the coast to the SOI edge; flown by CS-6) aimed at a periapsis above
the air. The rest is one or two B5 param tables through b47's composer: the parent
relay's own escape node (B26 / B29), flown at Kerbin's periapsis, B17's Sun-frame
corrections and B29's elliptical capture. The planet is targeted here, because the B5
phase that does it is not flown. mlib's MKP block note has the phase plan.

WHAT IT ASSERTS: the moon park, the departure, the Kerbin periapsis inside its window,
on B49K the revolutions held in the Kerbin park, each leg's B5 rows (prefixed
`leg<N><Target>.`) and `flightCompleted`. It asserts nothing about what Parsek
recorded: the spec reads that off KSP.log and the save.

A THIN shell: every decision is the pure `mlib` machine; the flight, connect, logging
and result write are the shared `mission_runner` runtime. `import krpc` is lazy inside
`mission_runner`, so this module imports clean on the base interpreter.

GPLv3 (a derivative of the kRPC client; see mission_runner). ASCII only.
"""

from __future__ import annotations

import os
import sys
from typing import List, Optional

_MISSIONS = os.path.dirname(os.path.abspath(__file__))
if _MISSIONS not in sys.path:
    sys.path.insert(0, _MISSIONS)

import mission_runner  # noqa: E402
import mlib  # noqa: E402

MISSION_NAME = "b49_moon_kerbin_planet"


def build_state(params: dict):
    """Build the composed machine's state from the missionParams."""
    return mlib.mkp_initial_state(mlib.mkp_params_from_dict(params))


def decide(state, snapshot):
    return mlib.mkp_decide(state, snapshot)


def evaluate(frames, params: dict, state=None) -> List[mlib.AssertionOutcome]:
    return mlib.evaluate_mkp_assertions(
        frames, mlib.mkp_params_from_dict(params), state=state)


def make_control() -> mission_runner.MissionControl:
    # b47's control verbatim (MechJeb, the PARK tumble gate's angular velocity, the
    # NodeExecutor engagement read, the periapsis clock).
    return mission_runner.KrpcMissionControl(
        use_mechjeb=True, client_name=MISSION_NAME, read_docking=True,
        read_node_executor=True, read_periapsis=True)


SPEC = mission_runner.MissionSpec(
    name=MISSION_NAME,
    build_state=build_state,
    decide=decide,
    evaluate=evaluate,
    make_control=make_control,
    # b47's runtime contract: rails warp for the coasts and the executor autowarps, the
    # shared physics-warp ceiling for the correction flip, no settle tail after the
    # commit.
    allow_rails_warp=True,
    max_physics_warp=4.0,
    settle_frames=0,
)


def main(argv: Optional[List[str]] = None) -> int:
    return mission_runner.main_from_spec(SPEC, argv)


if __name__ == "__main__":
    sys.exit(main())
