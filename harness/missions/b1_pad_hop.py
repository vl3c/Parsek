"""Mission b1_pad_hop: pad-hop via RAW kRPC (design M-B1 "Mission B1: pad-hop").

Flies the fixture save's pre-placed SRB-plus-chute vessel with raw kRPC (NO
MechJeb): throttle + activate stage (release clamps / ignite the SRB), burn to
fuel exhaustion, coast to apoapsis, deploy the chute on the way down, and land.
Asserts an apoapsis WINDOW and a landed/splashed situation -- both DRIVER-VALIDITY
telemetry assertions, never a golden trajectory.

This is a THIN shell: every decision is the pure ``mlib.b1_decide`` phase machine
and ``mlib.evaluate_b1_assertions``; the flight, connect, logging, and result
write are the shared ``mission_runner`` runtime. ``import krpc`` never happens at
module top -- it is lazy inside ``mission_runner.KrpcMissionControl.open`` -- so
this module imports clean on the base interpreter (no venv), which is what lets
the unittest discovery + the fake-telemetry tests import it without krpc.

GPLv3 (a derivative of the kRPC client; see mission_runner). ASCII only.
"""

from __future__ import annotations

import os
import sys
from typing import List, Optional

# Self-sufficient path bootstrap: as a subprocess this file's dir (missions/) is
# sys.path[0]; put it on the path so ``import mission_runner`` resolves, and
# mission_runner puts missions/lib on the path for mlib.
_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import mission_runner  # noqa: E402
import mlib  # noqa: E402

MISSION_NAME = "b1_pad_hop"


def build_state(params: dict):
    """Build the mlib B1 phase-machine initial state from the missionParams dict."""
    return mlib.b1_initial_state(mlib.b1_params_from_dict(params))


def decide(state, snapshot):
    return mlib.b1_decide(state, snapshot)


def evaluate(frames, params: dict, state=None) -> List[mlib.AssertionOutcome]:
    # A DOWN terminal (operator decision 2026-07-20, option A: a canopy-borne impact
    # at touchdown is a SUCCESSFUL end) satisfies the landedSituation assertion; the
    # machine state carries which end it was. ``craft_chute_full_seen`` is the OBSERVED
    # canopy latch (never the commanded one) that the craftCanopyObserved assertion and
    # the DOWN terminal both gate on.
    down = getattr(state, "phase", None) == mlib.B1_DOWN
    canopy = bool(getattr(state, "craft_chute_full_seen", False))
    return mlib.evaluate_b1_assertions(frames, mlib.b1_params_from_dict(params),
                                       down_terminal=down,
                                       craft_canopy_observed=canopy,
                                       arm_altitude=getattr(state, "chute_armed_altitude", None),
                                       arm_rate=getattr(state, "chute_armed_rate", None),
                                       arm_commanded=bool(getattr(state, "chute_deployed", False)))


def make_control() -> mission_runner.MissionControl:
    # Raw kRPC (no MechJeb) for B1. read_chute=True is LOAD-BEARING, not diagnostic:
    # B1's whole claimed Parsek surface is a chute-borne ground arrival, and both the
    # craftCanopyObserved assertion and the DOWN terminal gate on the OBSERVED
    # ParachuteState rather than on the machine's own "we commanded it" latch.
    return mission_runner.KrpcMissionControl(use_mechjeb=False, client_name=MISSION_NAME,
                                             read_chute=True)


SPEC = mission_runner.MissionSpec(
    name=MISSION_NAME,
    build_state=build_state,
    decide=decide,
    evaluate=evaluate,
    make_control=make_control,
    # 1x throughout, except 2x PHYSICS warp under the settled canopy
    # (mlib "PARACHUTE DESCENT WARP"); any other warp stays a flake.
    max_physics_warp=mlib.chute_descent_max_physics_warp,
)


def main(argv: Optional[List[str]] = None) -> int:
    return mission_runner.main_from_spec(SPEC, argv)


if __name__ == "__main__":
    sys.exit(main())
