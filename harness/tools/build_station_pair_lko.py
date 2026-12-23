#!/usr/bin/env python3
"""Build the committed `station-pair-lko` fixture BY CONSTRUCTION (the LSD-5 host), its
variant `station-pair-rcs-lko` (the recording lanes STY-0 and RDK-4) and that one with a
third station, `station-trio-rcs-lko` (the recording lane STY-1).

WHY THIS FIXTURE EXISTS. LSD-5 proves owner ruling R14's origin half: a supply route that
STARTS docked at an orbital station pauses while that station is off the orbit it was on
at the recorded undock. The route needs a recording whose first dock window is a docking
port at a station the tug then undocks from (a mid-tree docked origin), a second dock
window at another station (the stop), and a way to move the origin station off its orbit
after the route is created. No committed fixture parks two stations and a tug together,
and no seam moves a non-active vessel's orbit, so the origin station carries its own
push: a Sepratron the lane fires through a seam PartAction.

THE BASE. `lab-lko-sandbox` (SANDBOX, KSP 1.12.5, the inert ParsekScenario node, the LABX
Orbital Lab ORBITING Kerbin at about 100 km: ORBIT SMA 699745.83, ECC 0.0104, EPH = the
save's UT 355.83). Every vessel of the base is replaced; the save edits are
`build_ast_klaw_fixtures.py`'s (CommNet off, full SAS in sandbox, Bob and Valentina freed,
the loadmeta vessel count, AddOns copied).

WHAT IT CARRIES (all three share the LABX's ORBIT, only MNA differs, offset by along-track
distance / SMA radians; vessel +Y is along-track forward, the frame the AST fixtures
proved):

  `LSD5 Tug`   (active, type Probe, pid 2710511000) at 0 m: an OKTO root, a Ready Jr port
               on top (+Y, facing Station A), a Z-200 under the OKTO, four RV-105 blocks
               and two Stratus-V pairs (80 MonoPropellant: two MechJeb docks), two Z-400
               packs, and ONE EMPTY RadialOreTank (part pid 2710011007, capacity 75 Ore).
  `Station A`  (type Station, pid 2710512000) 40 m ahead: an OKTO root, a Ready Jr port
               under it (-Y, facing the tug), a Z-200 on top, THREE RadialOreTanks of 75
               Ore each (225), and one Sepratron (`sepMotor1`, part pid 2710012006) with
               its SolidFuel cut from 8 to 1 unit.
  `Station B`  (type Station, pid 2710513000) 40 m behind: an OKTO root, a Ready Jr port on
               top (+Y, facing the tug), a Z-200 under it, THREE EMPTY RadialOreTanks on the
               axis 1 m below the OKTO (the first of part pid 2710013003).

STATION A'S MASS LAYOUT. The three ore tanks and the Sepratron sit at ONE POINT on the stack
axis 1 m above the OKTO (CARGO_POS: at the OKTO's origin their meshes reached past the port
and blocked the dock) (same-vessel collisions are off, so overlapping parts never collide). The
recording, the route and a failed hold drain those tanks in an order no fixture can know,
so radial tanks would put the centre of mass up to about 0.26 m off the axis, and a
Sepratron's 18 kN 0.26 m from the centre of mass spins the station through radians inside
its 0.66 s burn and smears the push. With every heavy part on one point of the axis the
centre of mass stays within about 1 mm of the Sepratron whatever drains, so the push
carries almost no torque in any direction the motor fires.

THE PUSH (derived; the Sepratron's numbers are stock 1.12.5 as remembered, unverified
here: vacuum Isp about 154 s, about 18 kN at the donor's thrustPercentage 95). Station A
at the burn (after the recording's transfer and one route run took 150 Ore) weighs about
0.1 + 0.02 + 0.01 + 3 x 0.125 + 0.75 + 0.0125 + 0.0075 = 1.275 t; one unit of SolidFuel
(7.5 kg) gives dv = 154 x 9.80665 x ln(1.275 / 1.2675) = about 8.9 m/s in about 0.66 s.
The R14 move limit in LKO is about 500 m (a 0.4 m/s budget) and the speed tolerance 2 m/s,
so any direction of an 8.9 m/s push reads Moved, and the worst case (all retrograde at
apoapsis, about 1.26 km of periapsis per m/s) leaves the periapsis near 81 km, above the
70 km atmosphere (no NotAnOrbit).

THE VARIANT `station-pair-rcs-lko` (todo ROUTES-FINISH-1-0-6, plan-routes-1-0-6 T5.0c and
T6.6) differs in two things, every vessel name, vessel pid and named part pid the same:
  - Station B can fly: four RV-105 blocks and one Stratus-V pair (40 MonoPropellant) hang on
    its OKTO at RCS_RING_B_Y, about the height of its centre of mass with 25 to 50 Ore
    aboard, so a sideways push carries little torque. RDK-4 flies the station onto the tug.
  - Station A's 75 Ore sit in ONE tank (part pid 2710012003), the other two empty. The
    seam's transfer fills a part from every OTHER part in part order, and a docked pair
    lists the station's parts first, so with ore in a second station tank a hand-back to
    the station would only move the station's own ore about. STY-0 gives ore back to A.

THE TRIO `station-trio-rcs-lko` (plan-routes-1-0-6 T5.0b) is `station-pair-rcs-lko`, its three
vessels byte for byte, plus one:

  `Station C`  (type Station, pid 2710514000) 8,000 m behind the tug, on the same orbit:
               the parts of `station-pair-lko`'s Station B (port on top, no RCS, three
               EMPTY RadialOreTanks, the first of part pid 2710014003).

WHY 8,000 m BEHIND. STY-1 docks at A and B, stays three laps at B, then flies the one-lap
return of `station_pair_dock` to C. That return burns for the lead it measures, so C may be
anywhere the drift leaves it, but three things bound the place:
  - the docks leave the docked pair up to about 100 m of semi-major axis off C's orbit, and
    one metre is 9.4 m along the track per lap, so after three laps and the docks (3.5 laps)
    C has moved up to about 3.3 km against the tug. From 8 km it reads 4.7 to 11.3 km behind:
    always one prograde burn, to an orbit 500 to 1,200 m above C's (0.6 to 2.1 m/s);
  - C is never within the 2.5 km load range of the first two docks, and B, one more lap of
    drift later, is still about 3.7 km from C at the third;
  - farther out the burn, and the speed the tug arrives with, only grow.

SOURCED PART TEXT. Every part body (EVENTS onward) is a donor's, byte for byte, through
`build_ast_klaw_fixtures.render_part`: OKTO, Z-200, Jr port, Z-400 from `lab-lko-sandbox`;
RV-105 from `bdock-recorded`; Stratus-V and RadialOreTank from `miner-rover-full`;
`sepMotor1` from `b18-dres-pad` (its first one). Body edits: a Jr port's `state` (Ready),
an ore tank's Ore `amount` (0 or 75; the donor reads 74.9 of 75), the Sepratron's
SolidFuel `amount` (1).

INVENTED: every position and rotation that is not the Klaw probe's (the tug reuses the AST
depot's port-on-top stack, the Klaw probe's RCS ring and the miner's Z-400 and mono
poses); the overlapping Station A layout above; the Sepratron's rotation (identity: which
way its thrust points does not matter, see the mass layout); identities (cid / uid /
persistentId / vessel pid Guid / launchID), asserted absent from the base and every donor.

`--check` re-derives every file and compares it with the committed bytes;
`harness/lib/test_station_pair_lko.py` runs it in-process and pins the shapes the lane
reads.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import importlib.util
import os
import shutil
import sys
from typing import Dict, List

_HERE = os.path.dirname(os.path.abspath(__file__))


def _load_akf():
    path = os.path.join(_HERE, "build_ast_klaw_fixtures.py")
    spec = importlib.util.spec_from_file_location("build_ast_klaw_fixtures", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


akf = _load_akf()
PartSpec = akf.PartSpec
_P = akf._P
LF = akf.LF

NAME = "station-pair-lko"
RCS_NAME = "station-pair-rcs-lko"
TRIO_NAME = "station-trio-rcs-lko"
FIXTURES = (NAME, RCS_NAME, TRIO_NAME)

D_SEP = ("b18-dres-pad", "sepMotor1")

TUG_NAME = "LSD5 Tug"
STATION_A = "Station A"
STATION_B = "Station B"
STATION_C = "Station C"
VESSEL_PIDS = {TUG_NAME: 2710511000, STATION_A: 2710512000, STATION_B: 2710513000,
               STATION_C: 2710514000}
# Fixture-vessel slots for akf.part_ids (the AST fixtures use 1 to 4).
SLOTS = {TUG_NAME: 11, STATION_A: 12, STATION_B: 13, STATION_C: 14}

A_AHEAD_M = 40.0
B_BEHIND_M = 40.0
# The trio only (see the module comment for the bounds).
C_BEHIND_M = 8000.0

ORE_PER_TANK = 75.0
SEP_SOLID_FUEL = 1.0

# Part indices the lane names (part pid = akf.part_ids(slot, index)[2]).
TUG_ORE_TANK = 7
A_SEPRATRON = 6
B_FIRST_TANK = 3
C_FIRST_TANK = 3
A_FIRST_TANK = 3


def tug_parts() -> List[PartSpec]:
    """The AST depot's port-on-top stack with the Klaw probe's RCS ring and the miner's
    Z-400 pair and second mono pair (hung on the Z-200, which sits under the OKTO here)."""
    r, d = akf.RCS_R, akf.TANK_D
    z200_y = akf._fmt(-akf.OKTO_TO_Z200)
    return [
        PartSpec(akf.D_OKTO, 0, "0,0,0", akf.IDENT, att=(("bottom", 2), ("top", 1))),
        PartSpec(akf.D_JR, 0, akf._pos(0, akf.OKTO_TO_PORT, 0), akf.IDENT,
                 att=(("top", -1), ("bottom", 0)), dock_state="Ready"),
        PartSpec(akf.D_Z200, 0, akf._pos(0, -akf.OKTO_TO_Z200, 0), akf.FLIP,
                 att=(("top", -1), ("bottom", 0))),
        PartSpec(akf.D_RCS, 0, "-%s,0,0" % r, "0,0,0,1", srf_parent=0, sym=(4, 5, 6)),
        PartSpec(akf.D_RCS, 0, "0,0,%s" % r, "0,0.707106829,0,0.707106829", srf_parent=0,
                 sym=(3, 5, 6)),
        PartSpec(akf.D_RCS, 0, "%s,0,0" % r, "0,1,0,0", srf_parent=0, sym=(3, 4, 6)),
        PartSpec(akf.D_RCS, 0, "0,0,-%s" % r, "0,0.707106829,0,-0.707106829", srf_parent=0,
                 sym=(3, 4, 5)),
        PartSpec(akf.D_ORE, 0, "0.32,0.12,0.32", akf.IDENT, srf_parent=0, ore=0.0),
        PartSpec(akf.D_MONO, 0, "-%s,0,%s" % (d, d), "0,0.923879504,0,0.382683456",
                 srf_parent=0, sym=(9,)),
        PartSpec(akf.D_MONO, 0, "%s,0,-%s" % (d, d), "0,0.382683456,0,-0.923879504",
                 srf_parent=0, sym=(8,)),
        PartSpec(akf.D_MONO, 2, "-%s,%s,%s" % (d, z200_y, d), "0,0.923879504,0,0.382683456",
                 srf_parent=2, sym=(11,)),
        PartSpec(akf.D_MONO, 2, "%s,%s,-%s" % (d, z200_y, d), "0,0.382683456,0,-0.923879504",
                 srf_parent=2, sym=(10,)),
        PartSpec(akf.D_Z400, 0, "0.45,-0.05,0", "0,-0.707106829,0,0.707106829", srf_parent=0,
                 sym=(13,)),
        PartSpec(akf.D_Z400, 0, "-0.45,-0.05,0", "0,0.707106829,0,0.707106829", srf_parent=0,
                 sym=(12,)),
    ]


# Station A's cargo and motor point, on the stack axis 1 m above the OKTO (past the Z-200),
# so no tank or motor mesh reaches past the Jr port 0.187 m below the OKTO. The first
# flight (2026-12-13_1542) put them at the OKTO's origin: the tanks stuck 0.4 m out past the
# port face, the tug's port stopped against them at 0.40 m and never latched.
CARGO_POS = "0,1,0"

# Station B's tanks, mirrored: on the axis 1 m below the OKTO (past the Z-200), away from its
# Jr port 0.187 m above it. The second flight (2026-12-13_1602) had them radial at the OKTO's
# height, their meshes reached past the port face and the tug stopped 0.40 m short again.
CARGO_POS_B = "0,-1,0"


# station-pair-rcs-lko: Station B's RCS ring and mono pair, metres below its OKTO. With the
# tanks' 0.375 t and 25 Ore 1 m down, the OKTO, port, Z-200, ring and full pair, the centre
# of mass is about 0.83 m down.
RCS_RING_B_Y = "-0.8"


def station_a_parts(ore: tuple = (ORE_PER_TANK,) * 3) -> List[PartSpec]:
    """OKTO root, Jr port under it facing the tug, Z-200 on top, and the cargo and the
    Sepratron at one point on the axis above the Z-200 (see the module comment)."""
    return [
        PartSpec(akf.D_OKTO, 0, "0,0,0", akf.IDENT, att=(("bottom", 1), ("top", 2))),
        PartSpec(akf.D_JR, 0, akf._pos(0, -akf.OKTO_TO_PORT, 0), akf.FLIP,
                 att=(("top", -1), ("bottom", 0)), dock_state="Ready"),
        PartSpec(akf.D_Z200, 0, akf._pos(0, akf.OKTO_TO_Z200, 0), akf.IDENT,
                 att=(("top", -1), ("bottom", 0))),
        PartSpec(akf.D_ORE, 0, CARGO_POS, akf.IDENT, srf_parent=0, ore=ore[0]),
        PartSpec(akf.D_ORE, 0, CARGO_POS, akf.IDENT, srf_parent=0, ore=ore[1]),
        PartSpec(akf.D_ORE, 0, CARGO_POS, akf.IDENT, srf_parent=0, ore=ore[2]),
        PartSpec(D_SEP, 0, CARGO_POS, akf.IDENT, srf_parent=0),
    ]


def station_b_parts() -> List[PartSpec]:
    """The AST depot's stack (port on top facing the tug) with three empty tanks on the
    axis below the Z-200 (see CARGO_POS_B)."""
    return [
        PartSpec(akf.D_OKTO, 0, "0,0,0", akf.IDENT, att=(("bottom", 2), ("top", 1))),
        PartSpec(akf.D_JR, 0, akf._pos(0, akf.OKTO_TO_PORT, 0), akf.IDENT,
                 att=(("top", -1), ("bottom", 0)), dock_state="Ready"),
        PartSpec(akf.D_Z200, 0, akf._pos(0, -akf.OKTO_TO_Z200, 0), akf.FLIP,
                 att=(("top", -1), ("bottom", 0))),
        PartSpec(akf.D_ORE, 0, CARGO_POS_B, akf.IDENT, srf_parent=0, ore=0.0),
        PartSpec(akf.D_ORE, 0, CARGO_POS_B, akf.IDENT, srf_parent=0, ore=0.0),
        PartSpec(akf.D_ORE, 0, CARGO_POS_B, akf.IDENT, srf_parent=0, ore=0.0),
    ]


def station_b_rcs_parts() -> List[PartSpec]:
    """Station B with the tug's RCS ring and one of its mono pairs, both at RCS_RING_B_Y
    (parts 6 to 11, after the six the other lanes name)."""
    r, d, y = akf.RCS_R, akf.TANK_D, RCS_RING_B_Y
    return station_b_parts() + [
        PartSpec(akf.D_RCS, 0, "-%s,%s,0" % (r, y), "0,0,0,1", srf_parent=0, sym=(7, 8, 9)),
        PartSpec(akf.D_RCS, 0, "0,%s,%s" % (y, r), "0,0.707106829,0,0.707106829",
                 srf_parent=0, sym=(6, 8, 9)),
        PartSpec(akf.D_RCS, 0, "%s,%s,0" % (r, y), "0,1,0,0", srf_parent=0, sym=(6, 7, 9)),
        PartSpec(akf.D_RCS, 0, "0,%s,-%s" % (y, r), "0,0.707106829,0,-0.707106829",
                 srf_parent=0, sym=(6, 7, 8)),
        PartSpec(akf.D_MONO, 0, "-%s,%s,%s" % (d, y, d), "0,0.923879504,0,0.382683456",
                 srf_parent=0, sym=(11,)),
        PartSpec(akf.D_MONO, 0, "%s,%s,-%s" % (d, y, d), "0,0.382683456,0,-0.923879504",
                 srf_parent=0, sym=(10,)),
    ]


def part_pid(vessel: str, index: int) -> str:
    return akf.part_ids(SLOTS[vessel], index)[2]


def _cut_solid_fuel(ship: List[str]) -> List[str]:
    """Station A's one Sepratron: SolidFuel amount 8 -> SEP_SOLID_FUEL (maxAmount kept)."""
    out = list(ship)
    hits = [i for i, l in enumerate(out) if l == _P + "\tname = SolidFuel"]
    assert len(hits) == 1, "SolidFuel resources %d" % len(hits)
    at = hits[0] + 1
    assert out[at] == _P + "\tamount = 8", out[at]
    out[at] = _P + "\tamount = " + akf._fmt(SEP_SOLID_FUEL)
    return out


def build_fixture(name: str) -> Dict[str, bytes]:
    if name not in FIXTURES:
        raise ValueError(name)
    if name in (RCS_NAME, TRIO_NAME):
        a_parts, b_parts = station_a_parts((ORE_PER_TANK, 0.0, 0.0)), station_b_rcs_parts()
    else:
        a_parts, b_parts = station_a_parts(), station_b_parts()
    base_dir = akf.BASE_DIR
    base_text = akf._read(os.path.join(base_dir, "persistent.sfs"))
    lines = base_text.replace(akf.CRLF, LF).split(LF)
    labx = akf._labx(lines)
    donors = sorted({d[0] for d in (akf.D_RCS, akf.D_MONO, akf.D_ORE, D_SEP)})
    donors_text = base_text + "".join(
        akf._read(os.path.join(akf.SAVES, s, "persistent.sfs")) for s in donors)
    for vessel, pid in VESSEL_PIDS.items():
        assert akf.VESSEL_PIDS.get(vessel, pid) == pid, vessel
    akf.VESSEL_PIDS.update(VESSEL_PIDS)
    used: set = set()
    vessels = [
        akf.build_ship(labx, TUG_NAME, "Probe", SLOTS[TUG_NAME], tug_parts(), 0.0, used),
        _cut_solid_fuel(akf.build_ship(labx, STATION_A, "Station", SLOTS[STATION_A],
                                       a_parts, A_AHEAD_M, used)),
        akf.build_ship(labx, STATION_B, "Station", SLOTS[STATION_B], b_parts,
                       -B_BEHIND_M, used),
    ]
    if name == TRIO_NAME:
        vessels.append(akf.build_ship(labx, STATION_C, "Station", SLOTS[STATION_C],
                                      station_b_parts(), -C_BEHIND_M, used))
    for ident in used | {str(p) for p in VESSEL_PIDS.values()}:
        assert ident not in donors_text, "identity %s already in a donor / the base" % ident
    blocks = akf.vessel_blocks(lines)
    start, end = blocks[0][0], blocks[-1][1]
    out = lines[:start] + [l for v in vessels for l in v] + lines[end:]
    out[out.index("\t\tactiveVessel = 1")] = "\t\tactiveVessel = 0"
    out[out.index("\tTitle = " + akf.BASE_TITLE)] = "\tTitle = %s (SANDBOX)" % name
    desc = [i for i, l in enumerate(out) if l.startswith("\tDescription = ")]
    assert len(desc) == 1
    third = ", a third station 8 km behind" if name == TRIO_NAME else ""
    out[desc[0]] = ("\tDescription = Parsek autotest fixture (file-constructed by "
                    "build_station_pair_lko.py: a tug parked between two stations in low "
                    "Kerbin orbit%s)." % third)
    for old, new in akf.GAME_EDITS:
        assert out.count(old) == 1, old
        out[out.index(old)] = new
    out = akf._free_crew(out)
    sfs = LF.join(out).encode("ascii")
    meta = akf._read(os.path.join(base_dir, "persistent.loadmeta"))
    assert "vesselCount = 1\r\n" in meta
    meta = meta.replace("vesselCount = 1\r\n", "vesselCount = %d\r\n" % len(vessels), 1)
    files = {"persistent.sfs": sfs, "persistent.loadmeta": meta.encode("ascii")}
    addons = os.path.join(base_dir, "AddOns")
    for root, _dirs, names in os.walk(addons):
        for n in names:
            full = os.path.join(root, n)
            rel = os.path.relpath(full, base_dir).replace(os.sep, "/")
            files[rel] = akf._read_bytes(full)
    return files


def out_dir(name: str) -> str:
    return os.path.join(akf.SAVES, name)


def committed_problems(name: str) -> List[str]:
    problems = []
    expected = build_fixture(name)
    root = out_dir(name)
    for rel, data in sorted(expected.items()):
        path = os.path.join(root, rel)
        if not os.path.isfile(path):
            problems.append("%s/%s missing" % (name, rel))
        elif akf._read_bytes(path) != data:
            problems.append("%s/%s differs from the builder" % (name, rel))
    for dirpath, _dirs, names in os.walk(root):
        for n in names:
            rel = os.path.relpath(os.path.join(dirpath, n), root).replace(os.sep, "/")
            if rel not in expected:
                problems.append("%s/%s is not produced by the builder" % (name, rel))
    return problems


def main(argv: List[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--check", action="store_true")
    args = ap.parse_args(argv)
    if args.check:
        problems = [p for n in FIXTURES for p in committed_problems(n)]
        for p in problems:
            print("DRIFT: " + p)
        print("check: %s" % ("OK" if not problems else "%d problem(s)" % len(problems)))
        return 1 if problems else 0
    for name in FIXTURES:
        root = out_dir(name)
        if os.path.isdir(root):
            shutil.rmtree(root)
        for rel, data in build_fixture(name).items():
            path = os.path.join(root, rel)
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "wb") as fh:
                fh.write(data)
        print("wrote %s" % root)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
