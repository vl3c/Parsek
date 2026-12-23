"""Mission b49g_moon_ground_planet: land on a moon of Kerbin with nothing recorded, then
record one flight from its ground to orbit round another planet (lane B49G).

THE POINT (the Parsek surface, not the rocketry). A loop of a flight that starts on the
ground of a turning moon waits in its own recorded parking orbit until the moon is back in
place (MoonLaunchPlanner.GroundWaitSwitch, built and switched off; todo
REAIM-MOON-LAUNCH, plan docs/dev/plans/plan-reaim-moon-launch.md section 11). No committed
recording starts there, so this mission flies one.

THE SHAPE: the host save's ship parked at the moon -> B14's landing -> a clock jump on the
ground -> StartRecording while it stands -> a MechJeb climb to a low orbit -> a coast on
rails of more than one revolution -> B49's flight unchanged. One mission script, because
hlib allows a spec one mission step; the jump and the recording start are seam commands
sent from the machine.

REUSE. The landing is b5_decide's DESCENT tail, the climb mlr's (CS-7), the rest mkp_decide
(B49 / B50), each run verbatim. mlib's MKG block note has the phase plan and why the coast
is gated.

WHAT IT ASSERTS: the settled landing, the jump, a recording started standing, the orbit,
the revolutions on rails, then every row of b49_moon_kerbin_planet. It asserts nothing
about what Parsek recorded: the spec reads that off KSP.log and the save.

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

MISSION_NAME = "b49g_moon_ground_planet"


def build_state(params: dict):
    """Build the composed machine's state from the missionParams."""
    return mlib.mkg_initial_state(mlib.mkg_params_from_dict(params))


def decide(state, snapshot):
    return mlib.mkg_decide(state, snapshot)


def evaluate(frames, params: dict, state=None) -> List[mlib.AssertionOutcome]:
    return mlib.evaluate_mkg_assertions(
        frames, mlib.mkg_params_from_dict(params), state=state)


def make_control() -> mission_runner.MissionControl:
    # B49's control plus B14's landing channel (the landing autopilot's state and the
    # horizontal speed: without them the settled-landing gate never passes).
    return mission_runner.KrpcMissionControl(
        use_mechjeb=True, client_name=MISSION_NAME, read_docking=True,
        read_node_executor=True, read_periapsis=True, read_landing=True)


SPEC = mission_runner.MissionSpec(
    name=MISSION_NAME,
    build_state=build_state,
    decide=decide,
    evaluate=evaluate,
    make_control=make_control,
    # B14's and B49's runtime contract, which are the same.
    allow_rails_warp=True,
    max_physics_warp=4.0,
    settle_frames=0,
)


def main(argv: Optional[List[str]] = None) -> int:
    return mission_runner.main_from_spec(SPEC, argv)


if __name__ == "__main__":
    sys.exit(main())
