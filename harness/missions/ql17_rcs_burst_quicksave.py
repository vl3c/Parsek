"""Mission ql17_rcs_burst_quicksave: the QL-17 lane's flight half.

On a vessel the scenario is already recording in orbit, switches RCS on, holds a
translation long enough for the recorder to write RCSActivated, writes the
quicksave through the Parsek command seam WHILE the translation is still held,
then releases it. The scenario's seam steps fly on (the abandoned future, whose
recorder closes the burst on its own), stop the recorder and load the quicksave,
so the resumed recorder must close the burst the save left open at the cut.

A THIN shell: every decision is the pure ``mlib.rcsq_decide`` machine and
``mlib.evaluate_rcsq_assertions``; the connect, fly loop, logging and result
write are the shared ``mission_runner`` runtime. ``import krpc`` is lazy inside
``mission_runner``, so this module imports clean on the base interpreter.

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

MISSION_NAME = "ql17_rcs_burst_quicksave"


def build_state(params: dict):
    return mlib.rcsq_initial_state(mlib.rcsq_params_from_dict(params))


def decide(state, snapshot):
    return mlib.rcsq_decide(state, snapshot)


def evaluate(frames, params: dict, state=None) -> List[mlib.AssertionOutcome]:
    return mlib.evaluate_rcsq_assertions(frames, mlib.rcsq_params_from_dict(params), state)


def make_control() -> mission_runner.MissionControl:
    # Raw kRPC: RCS on, a held translation and one seam command; no autopilot.
    return mission_runner.KrpcMissionControl(use_mechjeb=False, client_name=MISSION_NAME)


SPEC = mission_runner.MissionSpec(
    name=MISSION_NAME,
    build_state=build_state,
    decide=decide,
    evaluate=evaluate,
    make_control=make_control,
    allow_rails_warp=False,
    max_physics_warp=0.0,
    # Every assertion is machine-carried evidence; no settle tail to sample.
    settle_frames=0,
)


def main(argv: Optional[List[str]] = None) -> int:
    return mission_runner.main_from_spec(SPEC, argv)


if __name__ == "__main__":
    sys.exit(main())
