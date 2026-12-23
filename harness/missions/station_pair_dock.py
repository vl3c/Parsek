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

The phasing lanes (PHC-0, PHC-1) turn on `phasingTransfer`: the second station is on the first
station's orbit far ahead, and after the first undock the tug flies a two-burn RCS transfer
down to a lower orbit with whole laps on rails in between (none on PHC-1's direct
transfer: half a lap from burn to burn), and the seam lowers the second
station onto the tug's orbit as the tug passes under it (the section comment in mlib says
how), on a rails warp.

The recording lanes of todo ROUTES-FINISH-1-0-6 turn on one other third leg each:
`redockFirstTarget` (RDK-3: two docks with the first station before the second one),
`returnToFirstTarget` with `stayLaps` (STY-0: laps docked at the second station on rails,
then a one-lap phasing return to the first, flown to the front of its port under RCS before
the docking autopilot takes over; `thirdTargetName` sends that return to a third station
instead, STY-1) and `redockFromStation` (RDK-4: the second
station flies onto the tug). The stay and the return lap are the only other rails warps.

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
    # part count), the active vessel's name (the SP-SWITCH read-back gate), the periapsis
    # clock (the phasing meet's tug radius) and the target vessel's orbit (the return
    # burn's lead).
    return mission_runner.KrpcMissionControl(
        use_mechjeb=True, client_name=MISSION_NAME, read_docking=True,
        read_vessel_name=True, read_periapsis=True, read_target_orbit=True)


SPEC = mission_runner.MissionSpec(
    name=MISSION_NAME,
    build_state=build_state,
    decide=decide,
    evaluate=evaluate,
    make_control=make_control,
    # A 1x proximity operation, except the phasing coast, the docked stay and the return
    # lap (mlib's per-state predicate). A rails warp to a UT reads as physics warp of up to
    # stock's 4x in its last game seconds, so that is let through in those phases alone.
    allow_rails_warp=mlib.spair_rails_warp_permitted,
    max_physics_warp=lambda state: (mlib.STOCK_PHYSICS_WARP_CEILING
                                    if mlib.spair_rails_warp_permitted(state) else 0.0),
    settle_frames=0,
)


def main(argv: Optional[List[str]] = None) -> int:
    return mission_runner.main_from_spec(SPEC, argv)


if __name__ == "__main__":
    sys.exit(main())
