#!/usr/bin/env python3
"""Build the committed `depot-route-ground-stop-derived` fixture BY CONSTRUCTION (no KSP launch).

WHY THIS EXISTS. A supply route that waits docked at a depot on the ground and then flies to an
orbiting station leaves that wait out and launches later by it (plan-one-wait-schedule.md 4.5).
No committed recording has that shape: every timed route fixture docks in orbit only, and every
ground stop is on a run that stays on the ground. Lane LSD-15 needs one.

THE GROUND STOP IS EDITED IN, NOT FLOWN. `depot-route-recorded` is a real flight (pad to the
orbiting `Depot`, docked at UT 17478.25). This tool copies it and gives its launch ship 300 s more
on the pad before the recorded liftoff, 200 s of them docked at a rover beside the pad:

    1120.247  the recording starts (was 1420.247, the liftoff)
    1180.247  dock at the rover, 1380.247 undock: 100 LiquidFuel delivered (200 -> 300 of 400)
    1420.247  liftoff, and from here on every recorded byte is the source's

THE EDITS, against the sources (read, never modified):

  1. `<launch>.prec` and its `.prec.txt` mirror: the first track section (surface, stationary)
     starts 300 s earlier, with a copy of its first frame every 10 s; the part events that seed
     the ship's state at the start of the recording (shrouds, engines off, panels out) move to
     the new start. The launch clamps still let go at the liftoff.
  2. `persistent.sfs`, the launch recording: explicitStartUT, pointCount and one cargo window.
     Its transport half is the launch ship's own parts and fuel (read from the recording's ghost
     snapshot), its endpoint half the rover's.
  3. `persistent.sfs`, the vessels: the rover `B` of `rover-relay-c-recorded`, landed and holding
     200 of 400 LiquidFuel, is appended as `Ground Depot`, 100 m south of the pad. Its identity
     (pids, guid, part ids) is its own; this tool refuses an id the save already uses. Only its
     latitude, longitude and name change, and KSP is told to set it on the terrain when it loads.
  4. `persistent.sfs`, the orbiting `Depot`: its tank is full in the source, which would hold the
     route at its launch; it holds 600 LiquidFuel and 700 Oxidizer here (of 720 and 880).
  5. `persistent.sfs`, the stored route is dropped: the lane creates the route from the edited
     flight, so the route builder reads the ground stop too. Title and Description name this file.
  6. `persistent.loadmeta`: one vessel more.

WHAT IT IS NOT. The ship was never docked to the rover: the docked pair is not recorded as one
vessel (the ghost stands alone on the pad during the stop), there is no dock branch point, and the
ship lifts off with the 100 LiquidFuel it delivered still aboard.

Usage:
    python harness/tools/build_depot_route_ground_stop_derived.py           # write the fixture
    python harness/tools/build_depot_route_ground_stop_derived.py --check   # re-derive, compare

`harness/lib/test_build_depot_route_ground_stop_derived.py` runs the check in-process; what the
mod reads off the result is held by the C# suite (`RouteGroundStopFixtureTests`).

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import math
import os
import re
import shutil
import struct
import sys
from typing import Dict, List, Tuple

_HERE = os.path.dirname(os.path.abspath(__file__))
_SAVES = os.path.join(os.path.dirname(_HERE), "fixtures", "saves")
for _p in (_HERE, os.path.join(os.path.dirname(_HERE), "lib")):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import build_duna_one_recorded as prec_tools  # noqa: E402  (the format-1 .prec reader)
import stocklandingcopy  # noqa: E402  (the snapshot codec)

SOURCE = "depot-route-recorded"
ROVER_SOURCE = "rover-relay-c-recorded"
TARGET = "depot-route-ground-stop-derived"
SFS = "persistent.sfs"
LOADMETA = "persistent.loadmeta"

TREE_ID = "c9ef80ee91b34de2b3717a4fb8bd1226"
LAUNCH_ID = "44129e52aec64f08b25cdd3ca22ea34d"
LIFTOFF_UT = 1420.246738452149
PAD_SECONDS = 300.0
DOCK_AFTER_START = 60.0
STAY_SECONDS = 200.0
FRAME_STEP = 10.0
START_UT = LIFTOFF_UT - PAD_SECONDS
DOCK_UT = START_UT + DOCK_AFTER_START
UNDOCK_UT = DOCK_UT + STAY_SECONDS

ROVER_PID = 90564594
ROVER_NAME = "Ground Depot"
PAD_LAT = -0.0972076393822566
PAD_LON = -74.557682554744531
ROVER_SOUTH_METERS = 100.0
KERBIN_RADIUS = 600000.0
STATION_PID = 3620499050
STATION_HOLDS = (("LiquidFuel", 720.0, 600.0), ("Oxidizer", 880.0, 700.0))
RESOURCE = "LiquidFuel"
DELIVERED = 100.0

# Part event types that seed the ship's state at the first frame (PartEventType): shroud gone,
# engine off, deployable out. A Decoupled (0) at the same instant is the liftoff itself.
SEED_EVENT_TYPES = (4, 6, 9)
ENV_SURFACE_STATIONARY = 4
DESCRIPTION = ("Parsek autotest fixture (depot-route-recorded with a stop at a depot beside the pad "
               "edited in by harness/tools/build_depot_route_ground_stop_derived.py).")


def _refuse(message: str) -> None:
    raise SystemExit(message)


def _num(value: float) -> str:
    """The shortest digits that read back to `value`, without a trailing `.0`."""
    text = repr(value)
    return text[:-2] if text.endswith(".0") else text


def _frame_uts() -> List[float]:
    return [START_UT + i * FRAME_STEP for i in range(int(PAD_SECONDS / FRAME_STEP))]


# --- the trajectory --------------------------------------------------------------------


def edit_prec(blob: bytes) -> bytes:
    """The launch recording's format-1 `.prec` with the pad wait put before its first frame."""
    count_offset, sections = prec_tools.read_prec_sections(blob)
    out = bytearray(blob)

    # Part events: walk to the list the way the reader does, then move the seeds in place.
    r = prec_tools._PrecReader(blob)
    r.i = 16
    r.string()
    r.u8()
    for _ in range(r.i32()):
        r.string()
    r.skip_point_list()
    r.skip_orbit_segment_list()
    moved = 0
    for _ in range(r.i32()):
        ut, _pid, kind = struct.unpack_from("<dIi", blob, r.i)
        if ut == LIFTOFF_UT and kind in SEED_EVENT_TYPES:
            struct.pack_into("<d", out, r.i, START_UT)
            moved += 1
        r.i += 28
    if moved == 0:
        _refuse("no seed part event at the start of the launch recording")

    # The first section: environment, frame, start, end, ..., frames.
    at = sections[0]["start"]
    env, frame, start_ut, end_ut = struct.unpack_from("<iidd", blob, at)
    if (env, frame, start_ut) != (ENV_SURFACE_STATIONARY, 0, LIFTOFF_UT):
        _refuse("the launch recording's first section is not the ship standing on the pad")
    list_at = at + 24 + 8 + 4 + 4 + 12 + 1
    count, flags = struct.unpack_from("<iB", blob, list_at)
    if flags != 0x1F:
        _refuse("unexpected sparse flags 0x%02x on the first section" % flags)
    points_at = list_at + 5 + 4 + 8 + 4 + 4
    size = 32 + 16 + 12 + 1 + 8 + 1            # every optional field at the list default
    first = blob[points_at:points_at + size]
    if struct.unpack_from("<d", first)[0] != LIFTOFF_UT or first[60] != 0:
        _refuse("the first frame of the launch recording is not where the layout puts it")
    frames = b"".join(struct.pack("<d", ut) + first[8:] for ut in _frame_uts())
    total = count + len(_frame_uts())
    struct.pack_into("<d", out, at + 8, START_UT)
    struct.pack_into("<f", out, at + 32, total / (end_ut - START_UT))
    struct.pack_into("<i", out, list_at, total)
    out[points_at:points_at] = frames
    result = bytes(out)
    _, after = prec_tools.read_prec_sections(result)     # the walk must land on end-of-file
    if len(after) != len(sections) or after[0]["startUT"] != START_UT:
        _refuse("the edited trajectory does not read back")
    return result


def edit_mirror(data: bytes, total_points: int) -> bytes:
    """The `.prec.txt` readable mirror, edited to match `edit_prec`."""
    text = data.decode("utf-8")
    if text.count("\r\n") != text.count("\n"):
        _refuse("the source mirror is expected to be CRLF")
    text = text.replace("\r\n", "\n")
    old, new = "\tut = %s\n" % _num(LIFTOFF_UT), "\tut = %s\n" % _num(START_UT)
    seeds = 0

    def seed(match: "re.Match[str]") -> str:
        nonlocal seeds
        if int(match.group(2)) not in SEED_EVENT_TYPES:
            return match.group(0)
        seeds += 1
        return match.group(0).replace(old, new, 1)

    text = re.sub(r"PART_EVENT\n\{\n%s(\tpid = \d+\n)\ttype = (\d+)\n" % re.escape(old), seed, text)
    if seeds == 0:
        _refuse("no seed part event in the mirror")
    head = text.index("TRACK_SECTION\n")
    end = text.index("\n}\n", head)
    section = text[head:end]
    point = section[section.index("\tPOINT\n"):section.index("\t}\n") + 3]
    frames = "".join(point.replace("\t" + old, "\t\tut = %s\n" % _num(ut), 1) for ut in _frame_uts())
    end_ut = float(re.search(r"\n\tendUT = (\S+)", section).group(1))
    rate = struct.unpack("<f", struct.pack("<f", total_points / (end_ut - START_UT)))[0]
    section = section.replace("\tstartUT = %s\n" % _num(LIFTOFF_UT), "\tstartUT = %s\n" % _num(START_UT), 1)
    section = re.sub(r"\tsampleRate = \S+", "\tsampleRate = %s" % ("%.9g" % rate), section, count=1)
    section = section.replace("\tPOINT\n", frames + "\tPOINT\n", 1)
    return (text[:head] + section + text[end:]).replace("\n", "\r\n").encode("utf-8")


# --- the save --------------------------------------------------------------------------


def _node_end(lines: List[str], start: int) -> int:
    """Index of the closing brace of the node whose header line is `start`."""
    indent = lines[start][:len(lines[start]) - len(lines[start].lstrip("\t"))]
    for i in range(start + 1, len(lines)):
        if lines[i] == indent + "}":
            return i
    _refuse("unterminated node at line %d" % (start + 1))
    return -1


def _set(lines: List[str], start: int, end: int, prefix: str, value: str) -> None:
    hits = [i for i in range(start, end) if lines[i].startswith(prefix)]
    if len(hits) != 1:
        _refuse("expected one %r, found %d" % (prefix.strip(), len(hits)))
    lines[hits[0]] = prefix + value


def _vessel_span(lines: List[str], pid: int) -> Tuple[int, int]:
    at = lines.index("\t\t\tpersistentId = %d" % pid)
    start = max(i for i in range(at) if lines[i] == "\t\tVESSEL")
    return start, _node_end(lines, start) + 1


def _vessel(lines: List[str], pid: int) -> List[str]:
    start, end = _vessel_span(lines, pid)
    return lines[start:end]


def _drain_station(lines: List[str]) -> None:
    """Room in the station's one tank for what the route brings."""
    start, end = _vessel_span(lines, STATION_PID)
    for name, held, left in STATION_HOLDS:
        rows = [i for i in range(start, end) if lines[i] == "\t\t\t\t\tname = " + name
                and lines[i - 2] == "\t\t\t\tRESOURCE"]
        if len(rows) != 1 or lines[rows[0] + 1] != "\t\t\t\t\tamount = " + _num(held):
            _refuse("the station does not hold %s %s in one tank" % (_num(held), name))
        lines[rows[0] + 1] = "\t\t\t\t\tamount = " + _num(left)


def _part_values(vessel: List[str], key: str) -> List[int]:
    prefix = "\t\t\t\t%s = " % key
    return [int(line[len(prefix):]) for line in vessel if line.startswith(prefix)]


def ground_depot(rover_save: bytes) -> List[str]:
    """The `B` rover's VESSEL node, renamed and moved beside the pad."""
    vessel = _vessel(rover_save.decode("utf-8").split("\n"), ROVER_PID)
    latitude = PAD_LAT - math.degrees(ROVER_SOUTH_METERS / KERBIN_RADIUS)
    for key, value in (("name", ROVER_NAME), ("lat", _num(latitude)), ("lon", _num(PAD_LON)),
                       ("skipGroundPositioning", "False"), ("launchedFrom", "LaunchPad")):
        _set(vessel, 0, len(vessel), "\t\t\t%s = " % key, value)
    return vessel


def _resources(node: str, rows: List[Tuple[str, float, float]]) -> List[str]:
    out = [node, "{"]
    for name, amount, maximum in rows:
        out += ["\tRESOURCE", "\t{", "\t\tname = " + name, "\t\tamount = " + _num(amount),
                "\t\tmaxAmount = " + _num(maximum), "\t}"]
    return out + ["}"]


def _pids(node: str, pids: List[int]) -> List[str]:
    return [node, "{"] + ["\tpid = %d" % pid for pid in sorted(pids)] + ["}"]


def launch_ship(ghost: bytes) -> Tuple[List[int], List[Tuple[str, float, float]]]:
    """(part pids, resource totals) of the ship on the pad, from its ghost snapshot."""
    _header, text = stocklandingcopy.decode_snapshot(ghost, "the launch ship's ghost snapshot")
    pids = [int(v) for v in re.findall(r"(?m)^\t{3}persistentId = (\d+)", text)]
    totals: Dict[str, List[float]] = {}
    for name, amount, maximum in re.findall(
            r"\tRESOURCE\s*\n\s*\{\s*\n\s*name = (\w+)\s*\n\s*amount = (\S+)\s*\n\s*maxAmount = (\S+)", text):
        row = totals.setdefault(name, [0.0, 0.0])
        row[0] += float(amount)
        row[1] += float(maximum)
    if len(pids) < 40 or totals.get(RESOURCE, [0.0])[0] < DELIVERED:
        _refuse("the launch ship's snapshot does not read as the full stack")
    return pids, [(n, totals[n][0], totals[n][1]) for n in (RESOURCE, "Oxidizer", "MonoPropellant")]


def _window(vessel: List[str], ship: Tuple[List[int], List[Tuple[str, float, float]]]) -> List[str]:
    fuel = re.search(r"name = %s\n\s*amount = (\S+)\n\s*maxAmount = (\S+)" % RESOURCE, "\n".join(vessel))
    held, room = float(fuel.group(1)), float(fuel.group(2))
    if held + DELIVERED > room:
        _refuse("the ground depot has no room for %s %s" % (DELIVERED, RESOURCE))
    pids, before = ship
    after = [(n, a - DELIVERED if n == RESOURCE else a, m) for n, a, m in before]
    value = lambda key: next(l.split(" = ", 1)[1] for l in vessel if l.startswith("\t\t\t%s = " % key))
    body = ["windowId = dock-%s-target-%d" % (_num(DOCK_UT), ROVER_PID),
            "dockUT = " + _num(DOCK_UT), "undockUT = " + _num(UNDOCK_UT),
            "transferTargetPid = %d" % ROVER_PID,
            "endpointRootPartUId = %d" % _part_values(vessel, "uid")[0],
            "transferKind = DockingPort", "transferEndpointSituation = 1"]
    body += _pids("TRANSPORT_PART_PIDS", pids)
    body += _pids("ENDPOINT_PART_PIDS", _part_values(vessel, "persistentId"))
    body += _resources("DOCK_TRANSPORT_RESOURCES", before)
    body += _resources("UNDOCK_TRANSPORT_RESOURCES", after)
    body += _resources("DOCK_ENDPOINT_RESOURCES", [(RESOURCE, held, room)])
    body += _resources("UNDOCK_ENDPOINT_RESOURCES", [(RESOURCE, held + DELIVERED, room)])
    body += ["ENDPOINT_AT_DOCK", "{", "\tvesselPersistentId = %d" % ROVER_PID,
             "\trootPartUId = %d" % _part_values(vessel, "uid")[0],
             "\tlaunchGuid = " + value("pid"), "\tbodyName = Kerbin", "\tlatitude = " + value("lat"),
             "\tlongitude = " + value("lon"), "\taltitude = " + value("alt"), "\tisSurface = True", "}"]
    lines = ["ROUTE_CONNECTION_WINDOWS", "{", "\tWINDOW", "\t{"]
    return ["\t\t\t\t" + line for line in lines + ["\t\t" + line for line in body] + ["\t}", "}"]]


def edit_sfs(data: bytes, vessel: List[str], ship, added_points: int) -> bytes:
    if b"\r" in data:
        _refuse("the source save is expected to be LF")
    lines = data.decode("utf-8").split("\n")
    _set(lines, 0, 20, "\tTitle = ", "%s (SANDBOX)" % TARGET)
    _set(lines, 0, 20, "\tDescription = ", DESCRIPTION)

    # No id of the added vessel may be in the save already.
    for key in ("persistentId", "uid"):
        taken = {line.strip() for line in lines if line.strip().startswith(key + " = ")}
        for value in _part_values(vessel, key) + ([ROVER_PID] if key == "persistentId" else []):
            if "%s = %d" % (key, value) in taken:
                _refuse("the save already uses %s %d" % (key, value))

    header = lines.index("\t\t\t\trecordingId = " + LAUNCH_ID) - 2
    end = _node_end(lines, header)
    if "\t\t\t\ttreeId = " + TREE_ID not in lines[header:end]:
        _refuse("the launch recording is not of tree %s" % TREE_ID)
    _set(lines, header, end, "\t\t\t\texplicitStartUT = ", _num(START_UT))
    count = next(l for l in lines[header:end] if l.startswith("\t\t\t\tpointCount = "))
    _set(lines, header, end, "\t\t\t\tpointCount = ", str(int(count.split(" = ")[1]) + added_points))
    lines[end:end] = _window(vessel, ship)

    _drain_station(lines)
    routes = lines.index("\t\tROUTES")
    del lines[routes:_node_end(lines, routes) + 1]

    flight = lines.index("\tFLIGHTSTATE")
    last = max(i for i in range(flight, _node_end(lines, flight)) if lines[i] == "\t\tVESSEL")
    at = _node_end(lines, last) + 1
    lines[at:at] = vessel
    return "\n".join(lines).encode("utf-8")


# --- the fixture -----------------------------------------------------------------------


def _files(root: str) -> List[str]:
    out = []
    for dirpath, _dirs, names in os.walk(root):
        for name in names:
            out.append(os.path.relpath(os.path.join(dirpath, name), root).replace(os.sep, "/"))
    return sorted(out)


def _read(*parts: str) -> bytes:
    with open(os.path.join(*parts), "rb") as fh:
        return fh.read()


def build_all() -> Dict[str, bytes]:
    """Relative path -> bytes of the whole fixture."""
    root = os.path.join(_SAVES, SOURCE)
    files = {rel: _read(root, rel) for rel in _files(root)}
    stem = "Parsek/Recordings/" + LAUNCH_ID
    _, sections = prec_tools.read_prec_sections(files[stem + ".prec"])
    first = sections[0]["start"] + 24 + 8 + 4 + 4 + 12 + 1
    total = struct.unpack_from("<i", files[stem + ".prec"], first)[0] + len(_frame_uts())
    files[stem + ".prec"] = edit_prec(files[stem + ".prec"])
    files[stem + ".prec.txt"] = edit_mirror(files[stem + ".prec.txt"], total)
    vessel = ground_depot(_read(_SAVES, ROVER_SOURCE, SFS))
    files[SFS] = edit_sfs(files[SFS], vessel, launch_ship(files[stem + "_ghost.craft"]), len(_frame_uts()))
    meta = files[LOADMETA].decode("utf-8")
    if meta.count("vesselCount = 3\n") != 1 and meta.count("vesselCount = 3\r\n") != 1:
        _refuse("unexpected vesselCount in the source's loadmeta")
    files[LOADMETA] = meta.replace("vesselCount = 3", "vesselCount = 4", 1).encode("utf-8")
    return files


def committed_problems() -> List[str]:
    """Differences between a fresh build and the committed fixture (empty = OK)."""
    target = os.path.join(_SAVES, TARGET)
    if not os.path.isdir(target):
        return ["missing fixture directory %s" % TARGET]
    want = build_all()
    have = set(_files(target))
    problems = ["unexpected file %s" % rel for rel in sorted(have - set(want))]
    problems += ["missing %s" % rel for rel in sorted(set(want) - have)]
    problems += ["drift in %s" % rel for rel in sorted(have & set(want)) if _read(target, rel) != want[rel]]
    return problems


def write() -> None:
    files = build_all()
    target = os.path.join(_SAVES, TARGET)
    if os.path.isdir(target):
        shutil.rmtree(target)
    for rel, data in sorted(files.items()):
        path = os.path.join(target, rel)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(data)


def main(argv: List[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--check", action="store_true", help="re-derive and compare against the committed fixture")
    args = ap.parse_args(argv)
    if not args.check:
        write()
        print("wrote %s" % TARGET)
        return 0
    problems = committed_problems()
    for p in problems:
        print("DRIFT: %s" % p)
    print("%s: %s" % (TARGET, "OK" if not problems else "FAIL"))
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
