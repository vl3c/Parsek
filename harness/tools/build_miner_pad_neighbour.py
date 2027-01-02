#!/usr/bin/env python3
"""Build the committed `miner-pad-neighbour` fixture BY CONSTRUCTION (a miner craft to launch,
the depot it docks to, and a second ship to look at on the way).

WHY THIS FIXTURE EXISTS. Lane MINE-20 (todo MINER-ROUTE-NOT-OFFERED) launches a miner from the
editor, mines, switches to another ship that has its own saved flight, switches back, docks,
unloads and undocks, and expects the route. The fault it guards hangs on a FRESH rollout (KSP
starts the flight from the craft file), so no save with the miner already standing in it can
show it.

WHAT IT HOLDS.
  BASE, verbatim apart from the edits below: the committed `rover-crash-watched` (the miner of
  `miner-rover-depot` at index 0, `Miner Watcher` at index 1, `Ore Depot` at index 2).
  DROPPED: the miner. It comes from the craft file.
  THE CRAFT, `Ships/VAB/Pad Miner.craft`: V's mining rover (`fixtures/donors/isru-mining-rover`,
  every tank but the batteries empty) with the ReStock modules stripped, `vesselType = Probe`
  (as KSP saved it, so the heavier miner stays the root of the dock), `type = VAB` (the pad is
  that editor's site) and a Clamp-O-Tron Jr on the free top node of its front adapter: the same
  port at the same place as `build_miner_rover_depot.py` gives the saved miner. Its four wheels
  are braked (`brakeInput = 1`; the field is persistent and `ModuleWheelBrakes.OnStart` keeps a
  value that is not negative, decompiled 1.12.5), so it stands where it rolls out. The wheels have
  next to no drag: with the brakes off it creeps away by itself, and after a drive it rolls on at
  9 m/s for more than 20 s. `DriveVessel` lets braked wheels go and brakes them again at its end.
  THE NEIGHBOUR, index 0 and active: `Miner Watcher`, put where its donor `rover fuel 0` stood
  on the start of the runway (`pad-runway-pair` boots on that pose). It is 1.8 km from the pad:
  inside the 2.25 km a landed ship is loaded at, so the switch to it from the pad finds a LOADED
  ship, and outside the 350 m it is unpacked at.
  THE DEPOT, index 1, in front of the pad's spawn point, its port facing the miner's.

WHY THE DEPOT'S `landedAt` MUST STAY EMPTY. Stock recovers every vessel whose `landedAt`
contains the launch site's name when a craft is launched there (`FlightDriver.Start` ->
`ShipConstruction.FindVesselsLandedAt` -> `RecoverVesselFromFlight`, decompiled 1.12.5), and an
unpacked vessel takes the tag of the ground it touches (`Part.LandedCollisionChecks` ->
`Vessel.SetLandedAt`). From the runway the depot is loaded but stays packed, so nothing writes it
before the launch.

THE POSE ON THE PAD. `ShipConstruction.PutShipToGround` moves the craft by the spawn point's
position, lifts its lowest collider to it and turns it about the spawn point, so a craft whose
root stands at x = z = 0 has its root over the spawn point. `PAD_LAT` / `PAD_LON` are that point
as eleven ships PRELAUNCH on the pad in the committed saves read it (they agree within 0.1 m;
these are `psub-pad`'s), `PAD_GROUND_ALT` is their `alt` - `hgt`, and their `rot` turns the
craft's +z to the north within 0.4 degrees: the way the rover faces. The depot's root sits
`GAP_METERS` plus twice the root-to-face distance north of it, level, turned 180 degrees about
the vertical. The numbers are committed as literals (libm's last digit must not change the
bytes) and re-derived here within 1e-9.

`--check` re-derives and compares every file against the committed bytes;
`harness/lib/test_miner_pad_neighbour.py` runs it in-process.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import math
import os
import re
import shutil
import sys
from typing import Dict, List, Tuple

_HERE = os.path.dirname(os.path.abspath(__file__))
FIXTURES = os.path.join(os.path.dirname(_HERE), "fixtures")
SAVES = os.path.join(FIXTURES, "saves")
BASE_DIR = os.path.join(SAVES, "rover-crash-watched")
PAD_POSE_SFS = os.path.join(SAVES, "psub-pad", "persistent.sfs")
CRAFT_DONOR = os.path.join(FIXTURES, "donors", "isru-mining-rover", "Mining Rover RC.craft")
OUT_DIR = os.path.join(SAVES, "miner-pad-neighbour")

sys.path.insert(0, _HERE)
import build_miner_rover_depot as depot  # noqa: E402
import build_rover_crash_watched as base  # noqa: E402

landed = depot.landed
watched = base.watched

LF = "\n"
TITLE = "miner-pad-neighbour (SANDBOX)"
DESCRIPTION = ("Parsek autotest fixture (file-constructed: a miner craft to launch, an ore "
               "depot on the pad and a rover on the runway).")

CRAFT_NAME = "Pad Miner"
CRAFT_REL = "Ships/VAB/" + CRAFT_NAME + ".craft"
CRAFT_PARTS = 28
ADAPTER = "adapterSmallMiniShort_4294159108"
PORT = "dockingPort3_4294000001"
PORT_PERSISTENT_ID = 2094301177

PAD_POSE_VESSEL = "PSUB-1"
PAD_GROUND_ALT = 72.412
ROOT_ABOVE_GROUND = 1.052
DROP_METERS = 0.02
PAD_LAT = "-0.097207791014720796"
PAD_LON = "-74.557674733887282"
DEPOT_LAT = "-0.09698151725660559"
DEPOT_LON = "-74.55767473388728"
DEPOT_ALT = "73.48400467948522"
DEPOT_ROT = "-0.13435215513115886,0.000840606932784199,0.9909332867566206,0.00011397069254629482"


# --- the craft ------------------------------------------------------------------------------

def _craft_parts(lines: List[str]) -> List[Tuple[int, int]]:
    out = []
    for i, line in enumerate(lines):
        if line == "PART":
            out.append((i, lines.index("}", i) + 1))
    return out


def _strip_restock(lines: List[str]) -> List[str]:
    out: List[str] = []
    i = 0
    while i < len(lines):
        if lines[i] == "\tMODULE" and lines[i + 2].startswith("\t\tname = ModuleRestock"):
            i = lines.index("\t}", i) + 1
            continue
        out.append(lines[i])
        i += 1
    return out


def _one(lines: List[str], old: str, new: str) -> None:
    hits = [i for i, l in enumerate(lines) if l == old]
    assert len(hits) == 1, "%r found %d times" % (old, len(hits))
    lines[hits[0]] = new


def build_craft() -> str:
    lines = landed._read(CRAFT_DONOR).split(LF)
    assert not any("\r" in l for l in lines)
    lines = _strip_restock(lines)
    _one(lines, "ship = Mining Rover RC", "ship = " + CRAFT_NAME)
    _one(lines, "type = SPH", "type = VAB")
    _one(lines, "vesselType = Debris", "vesselType = Probe")
    wheels = [i for i, l in enumerate(lines) if l == "\t\tbrakeInput = 0"]
    assert len(wheels) == 4, len(wheels)
    for i in wheels:
        lines[i] = "\t\tbrakeInput = 1"
    # The root stands over the spawn point only when it is at x = z = 0.
    first = lines[_craft_parts(lines)[0][0]:_craft_parts(lines)[0][1]]
    assert "\tpart = probeStackSmall_4294412160" in first and "\tpos = 0,10,0" in first
    # The port, on the adapter's free top node.
    adapter = [(s, e) for s, e in _craft_parts(lines) if lines[s + 2] == "\tpart = " + ADAPTER]
    assert len(adapter) == 1
    s, e = adapter[0]
    block = lines[s:e]
    pos = [l for l in block if l.startswith("\tpos = ")]
    assert pos == ["\tpos = 0,10,0.100000285"], pos
    _one(block, "\tattN = top,Null_0_0|0.1875|0_0|1|0_0|0.1875|0_0|1|0",
         "\tattN = top," + PORT + "_0|0.1875|0_0|1|0_0|0.1875|0_0|1|0")
    block.insert([i for i, l in enumerate(block) if l.startswith("\tattN = ")][0],
                 "\tlink = " + PORT)
    lines[s:e] = block
    port = [
        "PART", "{",
        "\tpart = " + PORT,
        "\tpartName = Part",
        "\tpersistentId = %d" % PORT_PERSISTENT_ID,
        "\tpos = 0,10,0.287500285",
        "\tattPos = 0,0,0",
        "\tattPos0 = 0,0.1875,0",
        "\trot = 0.707106829,0,0,0.707106829",
        "\tattRot = 0,0,0,1",
        "\tattRot0 = 0,0,0,1",
        "\tmir = 1,1,1",
        "\tsymMethod = Mirror",
        "\tautostrutMode = Off",
        "\trigidAttachment = False",
        "\tistg = -1", "\tresPri = 0", "\tdstg = 0", "\tsidx = -1", "\tsqor = -1",
        "\tsepI = -1", "\tattm = 0", "\tsameVesselCollision = False",
        "\tmodCost = 0", "\tmodMass = 0", "\tmodSize = 0,0,0",
        "\tattN = bottom," + ADAPTER + "_0|0|0",
        "\tattN = top,Null_0_0|0.1474114|0",
        "\tEVENTS", "\t{", "\t}", "\tACTIONS", "\t{", "\t}", "\tPARTDATA", "\t{", "\t}", "}",
    ]
    end = _craft_parts(lines)[-1][1]
    lines[end:end] = port
    assert "\tpersistentId = %d" % PORT_PERSISTENT_ID not in landed._read(CRAFT_DONOR)
    assert len(_craft_parts(lines)) == CRAFT_PARTS
    assert not any("ModuleRestock" in l for l in lines)
    return LF.join(lines)


def cargo_aboard(craft: str) -> Dict[str, float]:
    """Resource name -> amount in the craft file."""
    out: Dict[str, float] = {}
    for m in re.finditer(r"\n\tRESOURCE\n\t\{\n\t\tname = (\S+)\n\t\tamount = (\S+)\n", craft):
        out[m.group(1)] = out.get(m.group(1), 0.0) + float(m.group(2))
    return out


# --- the depot's pose -----------------------------------------------------------------------

def _pad_pose() -> Tuple[str, str]:
    lines = landed._read(PAD_POSE_SFS).split(LF)
    hits = [lines[s:e] for s, e, n in landed.vessel_blocks(lines) if n == PAD_POSE_VESSEL]
    assert len(hits) == 1
    assert depot._top(hits[0], "sit") == "PRELAUNCH"
    return depot._top(hits[0], "lat"), depot._top(hits[0], "lon")


def _quat(right, up, fwd) -> Tuple[float, ...]:
    """The rotation that turns x, y, z onto the three (orthonormal) axes."""
    m = [[right[r], up[r], fwd[r]] for r in range(3)]
    w = math.sqrt(max(0.0, 1.0 + m[0][0] + m[1][1] + m[2][2])) / 2.0
    x = math.sqrt(max(0.0, 1.0 + m[0][0] - m[1][1] - m[2][2])) / 2.0
    y = math.sqrt(max(0.0, 1.0 - m[0][0] + m[1][1] - m[2][2])) / 2.0
    z = math.sqrt(max(0.0, 1.0 - m[0][0] - m[1][1] + m[2][2])) / 2.0
    x = math.copysign(x, m[2][1] - m[1][2])
    y = math.copysign(y, m[0][2] - m[2][0])
    z = math.copysign(z, m[1][0] - m[0][1])
    return (x, y, z, w)


def depot_pose(pad_lat: float, pad_lon: float, adapter_y: float):
    """(lat, lon, alt, rot) of the depot's root: ahead (north) of the pad's spawn point, level,
    its +y (the port's side) to the south and its -z up."""
    n = depot._surface_normal(pad_lat, pad_lon)
    la, lo = math.radians(pad_lat), math.radians(pad_lon)
    north = (-math.sin(la) * math.cos(lo), math.cos(la), -math.sin(la) * math.sin(lo))
    dist = 2.0 * depot.port_face_offset(adapter_y) + depot.GAP_METERS
    height = depot.KERBIN_RADIUS + PAD_GROUND_ALT + ROOT_ABOVE_GROUND + DROP_METERS
    root = tuple(c * height + dist * f for c, f in zip(n, north))
    mag = math.sqrt(sum(c * c for c in root))
    y_axis = tuple(-c for c in north)
    z_axis = tuple(-c for c in n)
    x_axis = (y_axis[1] * z_axis[2] - y_axis[2] * z_axis[1],
              y_axis[2] * z_axis[0] - y_axis[0] * z_axis[2],
              y_axis[0] * z_axis[1] - y_axis[1] * z_axis[0])
    return (math.degrees(math.asin(root[1] / mag)), math.degrees(math.atan2(root[2], root[0])),
            mag - depot.KERBIN_RADIUS, _quat(x_axis, y_axis, z_axis))


def _adapter_y(vessel: List[str]) -> float:
    for s, e in depot.variants.part_blocks(vessel):
        if vessel[s + 2] == "\t\t\t\tname = " + depot.ADAPTER_NAME:
            part = vessel[s:e]
            return float(part[depot._part_key(part, "position")].split(" = ")[1].split(",")[1])
    raise AssertionError("no adapter on the depot")


def build_depot(block: List[str]) -> List[str]:
    out = list(block)
    assert (PAD_LAT, PAD_LON) == _pad_pose(), "the pad pose drifted: %r" % (_pad_pose(),)
    lat, lon, alt, rot = depot_pose(float(PAD_LAT), float(PAD_LON), _adapter_y(block))
    want = [float(DEPOT_LAT), float(DEPOT_LON), float(DEPOT_ALT)] + \
        [float(c) for c in DEPOT_ROT.split(",")]
    for got, w in zip([lat, lon, alt] + list(rot), want):
        assert abs(got - w) < 1e-9, "the depot's pose re-derives as %r" % ((lat, lon, alt, rot),)
    landed._set_top(out, "lat", DEPOT_LAT)
    landed._set_top(out, "lon", DEPOT_LON)
    landed._set_top(out, "alt", DEPOT_ALT)
    landed._set_top(out, "rot", DEPOT_ROT)
    assert depot._top(out, "landedAt") == "" and depot._top(out, "sit") == "LANDED"
    assert depot._top(out, "skipGroundPositioning") == "True"
    return out


def build_neighbour(block: List[str]) -> List[str]:
    lines = landed._read(watched.DONOR_SFS).split(LF)
    donor = [lines[s:e] for s, e, n in landed.vessel_blocks(lines)
             if n == watched.DONOR_VESSEL_NAME][0]
    out = list(block)
    for key in ("lat", "lon", "alt"):
        landed._set_top(out, key, depot._top(donor, key))
    assert depot._top(out, "rot") == depot._top(donor, "rot")
    assert depot._top(out, "skipGroundPositioning") == "False"
    return out


# --- the save -------------------------------------------------------------------------------

def build_sfs() -> str:
    text = landed._read(os.path.join(BASE_DIR, "persistent.sfs"))
    assert "\r" not in text, "rover-crash-watched is committed LF"
    lines = text.split(LF)
    blocks = landed.vessel_blocks(lines)
    assert [b[2] for b in blocks] == base.EXPECTED_NAMES, [b[2] for b in blocks]
    (m_s, m_e, _), (w_s, w_e, _), (d_s, d_e, _) = blocks
    assert m_e == w_s and w_e == d_s
    lines[m_s:d_e] = build_neighbour(lines[w_s:w_e]) + build_depot(lines[d_s:d_e])
    assert "\t\tactiveVessel = 0" in lines, "the neighbour is the active vessel"
    _one(lines, "\tTitle = " + base.TITLE, "\tTitle = " + TITLE)
    _one(lines, "\tDescription = " + base.DESCRIPTION, "\tDescription = " + DESCRIPTION)
    return LF.join(lines)


def build_loadmeta() -> str:
    meta = landed._read(os.path.join(BASE_DIR, "persistent.loadmeta"))
    meta, n = re.subn(r"^vesselCount = 3(\r?\n)", r"vesselCount = 2\1", meta, count=1, flags=re.M)
    assert n == 1, "loadmeta vesselCount = 3 not found"
    return meta


def expected_files() -> Dict[str, bytes]:
    files = {}
    for root, _dirs, names in os.walk(BASE_DIR):
        for name in names:
            path = os.path.join(root, name)
            files[os.path.relpath(path, BASE_DIR).replace(os.sep, "/")] = landed._read_bytes(path)
    files["persistent.sfs"] = build_sfs().encode("utf-8")
    files["persistent.loadmeta"] = build_loadmeta().encode("utf-8")
    files[CRAFT_REL] = build_craft().encode("ascii")
    return files


def committed_problems() -> List[str]:
    want = expected_files()
    have = {}
    for root, _dirs, names in os.walk(OUT_DIR):
        for name in names:
            path = os.path.join(root, name)
            have[os.path.relpath(path, OUT_DIR).replace(os.sep, "/")] = landed._read_bytes(path)
    return [("missing " if rel not in have else "unexpected " if rel not in want else "drift in ") + rel
            for rel in sorted(set(want) | set(have)) if have.get(rel) != want.get(rel)]


def main(argv: List[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--check", action="store_true",
                    help="re-derive and compare against the committed fixture")
    args = ap.parse_args(argv)
    if args.check:
        problems = committed_problems()
        for p in problems:
            print("DRIFT: " + p)
        print("OK" if not problems else "FAIL")
        return 1 if problems else 0
    if os.path.isdir(OUT_DIR):
        shutil.rmtree(OUT_DIR)
    for rel, data in expected_files().items():
        path = os.path.join(OUT_DIR, rel.replace("/", os.sep))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(data)
    print("wrote " + OUT_DIR)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
