#!/usr/bin/env python3
"""Build the committed `collision-pair-lko` fixture BY CONSTRUCTION (COL-1's host).

WHY THIS FIXTURE EXISTS. The 2026-12-22 project review (REC2-3, REC2-5) asked for two
ships of ONE recorded flight that hit each other hard and both lose pieces in the same instant,
one of them flown and the other in the background. No committed save sets that up.

THE SHIP. `COL Pair` (active, type Ship, 2710541000), alone in the `lab-lko-sandbox` orbit, is two
ships on one decoupler, standing with the long axis on world up (`rot` identity), which here is
the orbit normal:

  the lower half   an OKTO (root) under a full FL-T400 (HEAD_A). On its side an EMPTY FL-T200
                   (SOFT_A), and outboard of that a full FL-T200 (PIECE_A).
  the decoupler    a TD-12 on HEAD_A, `ejectionForcePercent = 0`, so the split pushes nothing.
  the upper half   a full FL-T400 (HEAD_B) 0.12 m above SOFT_A and beside HEAD_A, with its own OKTO
                   on top. On its side three empty FL-T200 (SOFT_B) over HEAD_A's rim, their bottoms
                   STAGGER_M apart. The lowest, which strikes first and at the full speed, carries
                   a full FL-T200 and a nose cone (0.075 t) outboard; the last one a nose cone.

HOW THE LANE USES IT. It decouples the two halves, then turns the upper half's orbit by 0.38 deg
about the node line (`SetVesselOrbit op=shift dInc=0.38`) half a minute before the descending
node. World up is the only axis that moves, so the upper half goes up about 450 m and comes back
down onto the lower one at the node at `2 v sin(dInc / 2)`, 15 m/s, with every column still over
its own target. The node is LEAD_S after the save's UT (`node_elements`).

WHY EACH PIECE COMES OFF. Decompiled stock 1.12.5 `Part.HandleCollision` explodes a part when the
closing speed is over its `crashTolerance` AND the closing speed times the OTHER body's mass is
over it too. A soft tank (0.125 t) is hit by 2.25 t and explodes; the full tank is hit by 0.125 t,
15 x 0.125 = 1.9, under its tolerance of 6, and lives. So each ship loses a soft tank and keeps
its command part, and what hung on a soft tank flies free (`Part.Die` decouples the children).
The leaves have a free column below them, so nothing else hits them.

THE STAGGER. 0.30 m at 15 m/s is 0.02 s, one physics step, meant to break the upper half in
three consecutive steps. In the game (`2026-12-25_2010`) only the lowest tank strikes: that impact and
SOFT_A's throw the ships apart at about 7 m/s.

SOURCED PART TEXT. Every part body is a donor's: OKTO `lab-lko-sandbox`, FL-T400 and nose cone
`bdock-recorded`, FL-T200 and TD-12 `gs1-two-stage-pad`. Edits inside a body: the tanks' LiquidFuel
/ Oxidizer `amount` (0 or `maxAmount`) and the decoupler's `ejectionForcePercent`.

INVENTED: every position, the soft tanks and the leaves standing off the surface they are attached
to, and the identities (asserted absent from the base and every donor).

`--check` re-derives every file and compares it with the committed bytes;
`harness/lib/test_collision_pair_lko.py` runs it in-process and pins the geometry.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import math
import os
import shutil
import sys
from typing import Dict, List

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import build_dock_neighbours_fixtures as dkn  # noqa: E402

akf = dkn.akf
PartSpec = akf.PartSpec
LF = akf.LF

LEAF = "collision-pair-lko"
SHIP = "COL Pair"
SHIP_PID = 2710541000
SLOT = 41

D_T400 = ("bdock-recorded", "fuelTank")
D_CONE = ("bdock-recorded", "pointyNoseConeB")
D_T200 = ("gs1-two-stage-pad", "fuelTankSmall")
D_DECOUPLER = ("gs1-two-stage-pad", "Decoupler.1")

T400_HALF = 0.9471
T200_HALF = 0.55525
T400_TO_OKTO = T400_HALF + akf.OKTO_TO_PORT

# The save's UT to the descending node, and the lane's turn.
LEAD_S = 70.0
SHIFT_DEG = 0.38

GAP_M = 0.12
STAGGER_M = 0.30
SOFT_RING_M = 0.75          # over HEAD_A's rim: both tanks are 0.625 m in radius
LEAF_RING_M = 2.05
HEAD_B_X = 2.4
SOFT_A_X = 3.1
PIECE_A_X = 4.4
DECOUPLER_Z = 3.0
SOFT_B_AZIMUTHS = (180.0, 60.0, 300.0)
CONE_1_AZIMUTH = 140.0      # beside PIECE_B, clear of everything on the lower half

(OKTO_A, HEAD_A, SOFT_A, PIECE_A, DECOUPLER, HEAD_B, OKTO_B, SOFT_B1, SOFT_B2, SOFT_B3,
 CONE_1, PIECE_B, CONE_2) = range(13)
LOWER = (OKTO_A, HEAD_A, SOFT_A, PIECE_A, DECOUPLER)
UPPER = (HEAD_B, OKTO_B, SOFT_B1, SOFT_B2, SOFT_B3, CONE_1, PIECE_B, CONE_2)
FULL = (HEAD_A, PIECE_A, HEAD_B, PIECE_B)
EMPTY = (SOFT_A, SOFT_B1, SOFT_B2, SOFT_B3)


def _at(x: float, y: float, z: float) -> str:
    """HEAD_A's centre is the drawing's origin; a saved position is from the root."""
    return akf._pos(round(x, 6), round(y + T400_TO_OKTO, 6), round(z, 6))


def pair_parts() -> List[PartSpec]:
    bottom_b = T400_HALF + GAP_M

    def ring(azimuth: float):
        return math.cos(math.radians(azimuth)), math.sin(math.radians(azimuth))

    soft_y = [bottom_b + k * STAGGER_M + T200_HALF for k in range(3)]

    def soft(k: int) -> PartSpec:
        c, s = ring(SOFT_B_AZIMUTHS[k])
        return PartSpec(D_T200, HEAD_B, _at(SOFT_RING_M * c, soft_y[k], SOFT_RING_M * s),
                        akf.IDENT, srf_parent=HEAD_B, att=(("top", -1), ("bottom", -1)))

    def leaf(k: int, donor, parent: int, up: float, att, azimuth: float) -> PartSpec:
        c, s = ring(azimuth)
        return PartSpec(donor, parent, _at(LEAF_RING_M * c, soft_y[k] + up, LEAF_RING_M * s),
                        akf.IDENT, srf_parent=parent, att=att)

    free = (("top", -1), ("bottom", -1))
    cone = (("bottom01", -1),)
    return [
        PartSpec(akf.D_OKTO, OKTO_A, "0,0,0", akf.IDENT, att=(("bottom", -1), ("top", HEAD_A))),
        PartSpec(D_T400, OKTO_A, _at(0, 0, 0), akf.IDENT,
                 att=(("top", DECOUPLER), ("bottom", OKTO_A))),
        PartSpec(D_T200, HEAD_A, _at(SOFT_A_X, T400_HALF - T200_HALF, 0), akf.IDENT,
                 srf_parent=HEAD_A, att=free),
        PartSpec(D_T200, SOFT_A, _at(PIECE_A_X, T400_HALF - T200_HALF, 0), akf.IDENT,
                 srf_parent=SOFT_A, att=free),
        PartSpec(D_DECOUPLER, HEAD_A, _at(0, T400_HALF + 0.05, DECOUPLER_Z), akf.IDENT,
                 att=(("top", HEAD_B), ("bottom", HEAD_A))),
        PartSpec(D_T400, DECOUPLER, _at(HEAD_B_X, bottom_b + T400_HALF, 0), akf.IDENT,
                 att=(("top", OKTO_B), ("bottom", DECOUPLER))),
        PartSpec(akf.D_OKTO, HEAD_B, _at(HEAD_B_X, bottom_b + T400_HALF + T400_TO_OKTO, 0),
                 akf.IDENT, att=(("bottom", HEAD_B), ("top", -1))),
        soft(0), soft(1), soft(2),
        leaf(0, D_CONE, SOFT_B1, 0.2, cone, CONE_1_AZIMUTH),
        leaf(0, D_T200, SOFT_B1, 0.0, free, SOFT_B_AZIMUTHS[0]),
        leaf(2, D_CONE, SOFT_B3, 0.2, cone, SOFT_B_AZIMUTHS[2]),
    ]


def edit_bodies(ship: List[str]) -> List[str]:
    """The tanks' amounts and the decoupler's push."""
    out = list(ship)
    for index, (start, end) in enumerate(akf.part_ranges(ship)):
        block = ship[start:end]
        if index in FULL or index in EMPTY:
            for resource in ("LiquidFuel", "Oxidizer"):
                at = start + block.index(akf._P + "\tname = " + resource)
                assert out[at + 1].startswith(akf._P + "\tamount = "), out[at + 1]
                assert out[at + 2].startswith(akf._P + "\tmaxAmount = "), out[at + 2]
                full = out[at + 2].split(" = ", 1)[1]
                out[at + 1] = akf._P + "\tamount = " + (full if index in FULL else "0")
        if index == DECOUPLER:
            line = akf._P + "\tejectionForcePercent = 100"
            assert block.count(line) == 1
            out[start + block.index(line)] = akf._P + "\tejectionForcePercent = 0"
    return out


def node_elements(base: Dict[str, float]) -> Dict[str, float]:
    """The base orbit, its mean anomaly moved so that the ship crosses the descending node (true
    argument of latitude 180 deg) LEAD_S after the epoch."""
    ecc = base["ECC"]
    nu = math.radians((180.0 - base["LPE"]) % 360.0)
    ea = 2 * math.atan2(math.sqrt(1 - ecc) * math.sin(nu / 2),
                        math.sqrt(1 + ecc) * math.cos(nu / 2))
    n = math.sqrt(dkn.KERBIN_MU / base["SMA"] ** 3)
    return dict(base, MNA=(ea - ecc * math.sin(ea) - n * LEAD_S) % (2 * math.pi))


def build_fixture() -> Dict[str, bytes]:
    base_text = akf._read(os.path.join(akf.BASE_DIR, "persistent.sfs"))
    lines = base_text.replace(akf.CRLF, LF).split(LF)
    labx = akf._labx(lines)
    donors_text = base_text + "".join(
        akf._read(os.path.join(akf.SAVES, s, "persistent.sfs"))
        for s in sorted({d[0] for d in (D_T400, D_CONE, D_T200, D_DECOUPLER)}))
    akf.VESSEL_PIDS[SHIP] = SHIP_PID
    used: set = set()
    ship = edit_bodies(akf.build_ship(labx, SHIP, "Ship", SLOT, pair_parts(), 0.0, used))
    ship = dkn.place(ship, node_elements(dkn.read_orbit(ship)), "ORBITING")
    for ident in used | {str(SHIP_PID)}:
        assert ident not in donors_text, "identity %s already in a donor / the base" % ident
    blocks = akf.vessel_blocks(lines)
    out = lines[:blocks[0][0]] + ship + lines[blocks[-1][1]:]
    out[out.index("\t\tactiveVessel = 1")] = "\t\tactiveVessel = 0"
    out[out.index("\tTitle = " + akf.BASE_TITLE)] = "\tTitle = %s (SANDBOX)" % LEAF
    desc = [i for i, l in enumerate(out) if l.startswith("\tDescription = ")]
    assert len(desc) == 1
    out[desc[0]] = ("\tDescription = Parsek autotest fixture (file-constructed by "
                    "build_collision_pair_lko.py: two ships on one decoupler above Kerbin).")
    for old, new in akf.GAME_EDITS:
        assert out.count(old) == 1, old
        out[out.index(old)] = new
    out = akf._free_crew(out)
    # The base counts one ship, and so does this save.
    meta = akf._read(os.path.join(akf.BASE_DIR, "persistent.loadmeta"))
    assert "vesselCount = 1\r\n" in meta
    files = {"persistent.sfs": LF.join(out).encode("ascii"),
             "persistent.loadmeta": meta.encode("ascii")}
    addons = os.path.join(akf.BASE_DIR, "AddOns")
    for root, _dirs, names in os.walk(addons):
        for n in names:
            full = os.path.join(root, n)
            rel = os.path.relpath(full, akf.BASE_DIR).replace(os.sep, "/")
            files[rel] = akf._read_bytes(full)
    return files


def out_dir() -> str:
    return os.path.join(akf.SAVES, LEAF)


def committed_problems() -> List[str]:
    problems = []
    expected = build_fixture()
    for rel, data in sorted(expected.items()):
        path = os.path.join(out_dir(), rel)
        if not os.path.isfile(path):
            problems.append("%s missing" % rel)
        elif not dkn.same_but_for_rounding(akf._read_bytes(path), data):
            problems.append("%s differs from the builder" % rel)
    for dirpath, _dirs, names in os.walk(out_dir()):
        for n in names:
            rel = os.path.relpath(os.path.join(dirpath, n), out_dir()).replace(os.sep, "/")
            if rel not in expected:
                problems.append("%s is not produced by the builder" % rel)
    return problems


def main(argv: List[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--check", action="store_true")
    if ap.parse_args(argv).check:
        problems = committed_problems()
        for p in problems:
            print("DRIFT: " + p)
        print("check: %s" % ("OK" if not problems else "%d problem(s)" % len(problems)))
        return 1 if problems else 0
    if os.path.isdir(out_dir()):
        shutil.rmtree(out_dir())
    for rel, data in build_fixture().items():
        path = os.path.join(out_dir(), rel)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(data)
    print("wrote %s" % out_dir())
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
