#!/usr/bin/env python3
"""Build the seven committed `dkn-*` fixtures BY CONSTRUCTION (the DKN lanes' hosts).

WHY THESE FIXTURES EXIST. The 2026-12-22 project review found three docking bugs no
committed lane can reach: a claw grab of a ship that outranks the claw's own (the Klaw
lanes grab only rocks, and a rock ranks below every ship), a dock between two ships while
a third one is recorded, and an undocked half that crosses into the atmosphere beside the
flown half (every committed undock stays in orbit or on the ground).

THE BASE. `lab-lko-sandbox`, as for the Klaw hosts, with every vessel replaced and the
same save edits (CommNet off, full SAS in sandbox, Bob and Valentina freed, the loadmeta
vessel count, AddOns copied). `build_ast_klaw_fixtures.py` writes the vessels.

WHAT EACH FIXTURE CARRIES:

  dkn-claw-lko            `AST Klaw` (active, type Probe, 2710401000), the Klaw hosts' probe,
                          and `DKN Derelict` (type Ship, 2710521000) 60 m ahead. DKN-1
  dkn-drift-dock-lko      `DKN Watcher` (active, 2710522000) 100 m behind `DKN Station`
                          (type Ship, 2710523000), and `DKN Tug` (type Probe, 2710524000)
                          drifting onto the station's port at 0.15 m/s. DKN-2
  dkn-drift-dock-descent  the same station and tug, the TUG active, on a 100 x 30 km
                          ellipse 125 s above the 70 km atmosphere edge. DKN-3
  dkn-drift-dock-depot    `DKN Depot` (type Ship, 2710525000), a battery and a port with no
                          command part, and the same tug, ACTIVE, drifting onto it. DKN-5
  dkn-drift-dock-tug-keeps  the depot of type Probe, so that the heavier tug absorbs it
                          (stock's Vessel.GetDominantVessel: equal types go by mass) and an
                          undock makes the DEPOT the new vessel; the tug active, and the
                          watcher as in the first drift host. DKN-14
  dkn-magnets-blocked-lko  the ships of the first drift host with both ports sunk into their
                          probe cores, so they pull and can never dock. DKN-17
  dkn-dead-base-lko       `DKN Lander` (active, type Lander, 2710526000) alone on the station's
                          orbit: the depot and the tug above it built as ONE ship, joined by a
                          PreAttached port pair, the root on the half with no command. DKN-11

THE DERELICT. A full Rockomax X200-16 tank as root and an OKTO on its top node, standing
with its long axis on world up (`rot` identity). In a near-equatorial orbit world up is the
orbit normal, so the line from the probe to the derelict turns round that axis and always
meets the tank's round side 1.25 m from the centre, however long the approach takes. It
has no working control loop of its own that matters: SAS off, no RCS.

THE DRIFT DOCK. The tug hangs above the station on world up, port to port, moving down at
DRIFT_SPEED. Two orbits that differ only along the orbit normal cross it as a slow sine
(z'' = -n^2 z, n about 0.0032 rad/s), so over a minute the approach is a straight line on
the port axis at the starting speed, and stock's own port magnets take the last half
metre. Nobody flies either ship, which is the point of DKN-2. The tug's elements are
computed from the station's state vector with the offset and speed added
(`elements_from_state`); only world up differs, so neither ship drifts along the track.

THE BLOCKED PORTS. Stock pulls from 0.5 m between the two dockingNode transforms and captures
under 0.06 m (ModuleDockingNode.acquireRange / captureRange; the pull asks for no clear line).
Each port's face lies PORT_SUNK_M inside its own OKTO, whose closed hull the other ship cannot
enter, so the two transforms stay 2 x PORT_SUNK_M apart or more, whatever the ships do. The tug
comes at BLOCKED_SPEED: the two ships weigh the same, so the meeting leaves each with half of it,
which tilts the station's orbit past the 0.01 degrees the first-change watch reads as a change.

THE DESCENT. Periapsis 30 km, apoapsis 100 km, the station's angles; the mean anomaly
puts the pair DESCENT_LEAD_S before 70 km on the way down.

INVENTED: every position, the DKN identities (cid / uid / persistentId / vessel pid Guid
/ launchID, asserted absent from the base and every donor). Part bodies are donor text
byte for byte: OKTO, Z-200, Jr port from `lab-lko-sandbox`, the tank from
`bdock-recorded`.

`--check` re-derives every file and compares it with the committed bytes
(the orbit elements within 1e-9, see `same_bytes_but_rounding`);
`harness/lib/test_dock_neighbours_fixtures.py` runs it in-process and pins the geometry.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import importlib.util
import math
import os
import re
import shutil
import sys
from typing import Dict, List, Sequence, Tuple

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
_VK = akf._VK
LF = akf.LF

CLAW = "dkn-claw-lko"
DRIFT_LKO = "dkn-drift-dock-lko"
DRIFT_DESCENT = "dkn-drift-dock-descent"
DRIFT_DEPOT = "dkn-drift-dock-depot"
DEAD_BASE = "dkn-dead-base-lko"
TUG_KEEPS = "dkn-drift-dock-tug-keeps"
BLOCKED = "dkn-magnets-blocked-lko"
FIXTURES = (CLAW, DRIFT_LKO, DRIFT_DESCENT, DRIFT_DEPOT, DEAD_BASE, TUG_KEEPS,
            BLOCKED)

D_TANK = ("bdock-recorded", "Rockomax16.BW")

KLAW_NAME = akf.KLAW_NAME
DERELICT = "DKN Derelict"
WATCHER = "DKN Watcher"
STATION = "DKN Station"
TUG = "DKN Tug"
DEPOT = "DKN Depot"
LANDER = "DKN Lander"
VESSEL_PIDS = {DERELICT: 2710521000, WATCHER: 2710522000, STATION: 2710523000,
               TUG: 2710524000, DEPOT: 2710525000, LANDER: 2710526000}
# Fixture-vessel slots for akf.part_ids (AST 1 to 4, station-pair-lko 11 to 13).
SLOTS = {KLAW_NAME: 1, DERELICT: 21, WATCHER: 22, STATION: 23, TUG: 24, DEPOT: 25,
         LANDER: 26}

DERELICT_AHEAD_M = 60.0
WATCHER_BEHIND_M = 100.0

# Root to root along world up at the start, and the closing speed. Joined Jr ports hold
# the two OKTOs 2 x 0.187 + 0.295 = 0.669 m apart, so the ports meet after about 49 s.
DRIFT_START_M = 8.0
DRIFT_SPEED = 0.15
DOCKED_ROOT_M = 2 * akf.OKTO_TO_PORT + akf.PORT_TO_PORT

# Stock ModuleDockingNode defaults, which the Jr port keeps.
ACQUIRE_RANGE_M = 0.5
CAPTURE_RANGE_M = 0.06
# How deep the face of a blocked port lies under the end of its OKTO, and where its root then is.
PORT_SUNK_M = 0.18
BLOCKED_PORT_Y = round(akf.OKTO_TO_PORT - akf.PORT_TO_PORT / 2 - PORT_SUNK_M, 4)
BLOCKED_START_M = 60.0
BLOCKED_SPEED = 1.2

KERBIN_MU = 3.5316e12
KERBIN_RADIUS = 600000.0
ATMOSPHERE_M = 70000.0
DESCENT_PE_M = 30000.0
DESCENT_AP_M = 100000.0
DESCENT_LEAD_S = 125.0

UPRIGHT = "0,0,0,1"
ORBIT_ELEMENTS = ("SMA", "ECC", "INC", "LPE", "LAN", "MNA")
# X200-16 height 1.875 m; the OKTO's half height is the port offset less the port's own.
TANK_TO_OKTO = 1.125
# The Jr port's root sits on the node it is attached to; the Z-200 is 0.2 m tall.
Z200_TO_PORT = 0.1


def derelict_parts() -> List[PartSpec]:
    return [PartSpec(D_TANK, 0, "0,0,0", akf.IDENT, att=(("top", 1), ("bottom", -1))),
            PartSpec(akf.D_OKTO, 0, akf._pos(0, TANK_TO_OKTO, 0), akf.IDENT,
                     att=(("bottom", 0), ("top", -1)))]


def station_parts(port_y: float = akf.OKTO_TO_PORT) -> List[PartSpec]:
    """An OKTO with a Ready Jr port on top and a Z-200 under it."""
    return [PartSpec(akf.D_OKTO, 0, "0,0,0", akf.IDENT, att=(("bottom", 2), ("top", 1))),
            PartSpec(akf.D_JR, 0, akf._pos(0, port_y, 0), akf.IDENT,
                     att=(("top", -1), ("bottom", 0)), dock_state="Ready"),
            PartSpec(akf.D_Z200, 0, akf._pos(0, -akf.OKTO_TO_Z200, 0), akf.FLIP,
                     att=(("top", -1), ("bottom", 0)))]


def depot_parts() -> List[PartSpec]:
    """A Z-200 as root with a Ready Jr port on top, and nothing that commands."""
    return [PartSpec(akf.D_Z200, 0, "0,0,0", akf.IDENT, att=(("top", 1), ("bottom", -1))),
            PartSpec(akf.D_JR, 0, akf._pos(0, Z200_TO_PORT, 0), akf.IDENT,
                     att=(("top", -1), ("bottom", 0)), dock_state="Ready")]


def tug_parts(port_y: float = akf.OKTO_TO_PORT) -> List[PartSpec]:
    """The mirror: the Jr port under the OKTO, the Z-200 on top."""
    return [PartSpec(akf.D_OKTO, 0, "0,0,0", akf.IDENT, att=(("bottom", 1), ("top", 2))),
            PartSpec(akf.D_JR, 0, akf._pos(0, -port_y, 0), akf.FLIP,
                     att=(("top", -1), ("bottom", 0)), dock_state="Ready"),
            PartSpec(akf.D_Z200, 0, akf._pos(0, akf.OKTO_TO_Z200, 0), akf.IDENT,
                     att=(("top", -1), ("bottom", 0)))]


def lander_parts() -> List[PartSpec]:
    """`depot_parts` as root with `tug_parts` built onto its port (a PreAttached pair).

    An undock leaves the root's half (battery and port, no command) the old vessel id, so
    the ship's only probe core leaves with the NEW vessel."""
    upper_port = Z200_TO_PORT + akf.PORT_TO_PORT
    okto = upper_port + akf.OKTO_TO_PORT
    lower = depot_parts()
    lower[1].att = (("top", 2), ("bottom", 0))
    lower[1].dock_state = "PreAttached"
    return lower + [
        PartSpec(akf.D_JR, 1, akf._pos(0, upper_port, 0), akf.FLIP,
                 att=(("top", 1), ("bottom", 3)), dock_state="PreAttached"),
        PartSpec(akf.D_OKTO, 2, akf._pos(0, okto, 0), akf.IDENT,
                 att=(("bottom", 2), ("top", 4))),
        PartSpec(akf.D_Z200, 3, akf._pos(0, okto + akf.OKTO_TO_Z200, 0), akf.IDENT,
                 att=(("top", -1), ("bottom", 3)))]


# ---------------------------------------------------------------------------
# Orbits. The ORBIT node's element frame is right-handed with +Z = world up.
# ---------------------------------------------------------------------------

Vec = Tuple[float, float, float]


def _cross(a: Vec, b: Vec) -> Vec:
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def _dot(a: Vec, b: Vec) -> float:
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def _norm(a: Vec) -> float:
    return math.sqrt(_dot(a, a))


def eccentric_anomaly(mna: float, ecc: float) -> float:
    e = mna
    for _ in range(60):
        e -= (e - ecc * math.sin(e) - mna) / (1.0 - ecc * math.cos(e))
    return e


def state_from_elements(el: Dict[str, float], dt: float = 0.0) -> Tuple[Vec, Vec]:
    """(position, velocity) `dt` seconds after the elements' epoch."""
    a, ecc = el["SMA"], el["ECC"]
    n = math.sqrt(KERBIN_MU / a ** 3)
    ea = eccentric_anomaly(el["MNA"] + n * dt, ecc)
    b = math.sqrt(1.0 - ecc * ecc)
    rate = n / (1.0 - ecc * math.cos(ea))
    px, py = a * (math.cos(ea) - ecc), a * b * math.sin(ea)
    vx, vy = -a * math.sin(ea) * rate, a * b * math.cos(ea) * rate
    w, i, o = (math.radians(el[k]) for k in ("LPE", "INC", "LAN"))
    cw, sw, ci, si, co, so = (math.cos(w), math.sin(w), math.cos(i), math.sin(i),
                              math.cos(o), math.sin(o))
    p = (co * cw - so * sw * ci, so * cw + co * sw * ci, sw * si)
    q = (-co * sw - so * cw * ci, -so * sw + co * cw * ci, cw * si)
    return (tuple(px * p[k] + py * q[k] for k in range(3)),
            tuple(vx * p[k] + vy * q[k] for k in range(3)))


def elements_from_state(r: Vec, v: Vec) -> Dict[str, float]:
    rn, h = _norm(r), _cross(r, v)
    hn, vv = _norm(h), _dot(v, v)
    rv = _dot(r, v)
    e = tuple(((vv - KERBIN_MU / rn) * r[k] - rv * v[k]) / KERBIN_MU for k in range(3))
    ecc = _norm(e)
    node = (-h[1], h[0], 0.0)
    nn = _norm(node)
    argp = math.atan2(_dot(_cross(node, e), h) / hn, _dot(node, e)) % (2 * math.pi)
    nu = math.atan2(_dot(_cross(e, r), h) / hn, _dot(e, r))
    ea = 2 * math.atan2(math.sqrt(1 - ecc) * math.sin(nu / 2),
                        math.sqrt(1 + ecc) * math.cos(nu / 2))
    assert nn > 0 and 0 < ecc < 1
    return {"SMA": 1.0 / (2.0 / rn - vv / KERBIN_MU), "ECC": ecc,
            "INC": math.degrees(math.acos(h[2] / hn)),
            "LPE": math.degrees(argp),
            "LAN": math.degrees(math.atan2(h[0], -h[1])) % 360.0,
            "MNA": (ea - ecc * math.sin(ea)) % (2 * math.pi)}


def read_orbit(vessel: Sequence[str]) -> Dict[str, float]:
    at = vessel.index(_VK + "ORBIT")
    block = vessel[at:akf._block_end(vessel, at)]
    return {k: float(akf._value(block, _P, k))
            for k in ("SMA", "ECC", "INC", "LPE", "LAN", "MNA", "EPH")}


def shifted_up(el: Dict[str, float], up_m: float, up_speed: float) -> Dict[str, float]:
    r, v = state_from_elements(el)
    return elements_from_state((r[0], r[1], r[2] + up_m), (v[0], v[1], v[2] + up_speed))


def descent_elements(base: Dict[str, float]) -> Dict[str, float]:
    sma = KERBIN_RADIUS + (DESCENT_PE_M + DESCENT_AP_M) / 2.0
    ecc = (DESCENT_AP_M - DESCENT_PE_M) / (2.0 * sma)
    # Descending through 70 km: the eccentric anomaly past 180 degrees.
    ea = 2 * math.pi - math.acos((1.0 - (KERBIN_RADIUS + ATMOSPHERE_M) / sma) / ecc)
    n = math.sqrt(KERBIN_MU / sma ** 3)
    out = dict(base)
    out.update(SMA=sma, ECC=ecc, MNA=ea - ecc * math.sin(ea) - n * DESCENT_LEAD_S)
    return out


# ---------------------------------------------------------------------------
# Vessels and saves.
# ---------------------------------------------------------------------------

def place(ship: List[str], el: Dict[str, float], sit: str) -> List[str]:
    """`ship` standing upright on the orbit `el` (EPH and REF kept)."""
    out = list(ship)
    for key, value in (("rot", UPRIGHT), ("sit", sit)):
        hits = [i for i, l in enumerate(out) if l.startswith(_VK + key + " = ")]
        assert len(hits) == 1, (key, len(hits))
        out[hits[0]] = _VK + key + " = " + value
    at = out.index(_VK + "ORBIT")
    for i in range(at, akf._block_end(out, at)):
        key = out[i].strip("\t").split(" = ", 1)[0]
        if key in ORBIT_ELEMENTS:
            out[i] = _P + key + " = " + repr(el[key])
    return out


def build_vessels(name: str, labx: List[str], used: set) -> Tuple[List[List[str]], str]:
    """(vessels in save order, the active vessel's name)."""
    if name == CLAW:
        derelict = akf.build_ship(labx, DERELICT, "Ship", SLOTS[DERELICT], derelict_parts(),
                                  DERELICT_AHEAD_M, used)
        derelict = place(derelict, read_orbit(derelict), "ORBITING")
        klaw = akf.build_ship(labx, KLAW_NAME, "Probe", SLOTS[KLAW_NAME], akf.klaw_probe(),
                              0.0, used, akf.rock_guid(derelict))
        return [derelict, klaw], KLAW_NAME
    if name == DEAD_BASE:
        lander = akf.build_ship(labx, LANDER, "Lander", SLOTS[LANDER], lander_parts(), 0.0,
                                used)
        return [place(lander, read_orbit(lander), "ORBITING")], LANDER
    depot = name in (DRIFT_DEPOT, TUG_KEEPS)
    blocked = name == BLOCKED
    port_y = BLOCKED_PORT_Y if blocked else akf.OKTO_TO_PORT
    start, speed = ((BLOCKED_START_M, BLOCKED_SPEED) if blocked
                    else (DRIFT_START_M, DRIFT_SPEED))
    lower, parts = (DEPOT, depot_parts()) if depot else (STATION, station_parts(port_y))
    lower_type = "Probe" if name == TUG_KEEPS else "Ship"
    station = akf.build_ship(labx, lower, lower_type, SLOTS[lower], parts, 0.0, used)
    tug = akf.build_ship(labx, TUG, "Probe", SLOTS[TUG], tug_parts(port_y), 0.0, used)
    descent = name == DRIFT_DESCENT
    el = read_orbit(station)
    if descent:
        el = descent_elements(el)
    sit = "SUB_ORBITAL" if descent else "ORBITING"
    vessels = [place(station, el, sit),
               place(tug, shifted_up(el, start, -speed), sit)]
    if descent or name == DRIFT_DEPOT:
        return vessels, TUG
    vessels.append(akf.build_ship(labx, WATCHER, "Probe", SLOTS[WATCHER], akf.watcher_parts(),
                                  -WATCHER_BEHIND_M, used))
    return vessels, TUG if name == TUG_KEEPS else WATCHER


def vessel_name(vessel: Sequence[str]) -> str:
    return akf._value(vessel, _VK, "name")


def build_fixture(name: str) -> Dict[str, bytes]:
    if name not in FIXTURES:
        raise ValueError(name)
    base_text = akf._read(os.path.join(akf.BASE_DIR, "persistent.sfs"))
    lines = base_text.replace(akf.CRLF, LF).split(LF)
    labx = akf._labx(lines)
    donors_text = base_text + "".join(
        akf._read(os.path.join(akf.SAVES, s, "persistent.sfs"))
        for s in sorted({d[0] for d in (akf.D_RCS, akf.D_MONO, D_TANK)}))
    akf.VESSEL_PIDS.update(VESSEL_PIDS)
    used: set = set()
    vessels, active = build_vessels(name, labx, used)
    for ident in used | {str(p) for p in VESSEL_PIDS.values()}:
        assert ident not in donors_text, "identity %s already in a donor / the base" % ident
    blocks = akf.vessel_blocks(lines)
    start, end = blocks[0][0], blocks[-1][1]
    out = lines[:start] + [l for v in vessels for l in v] + lines[end:]
    out[out.index("\t\tactiveVessel = 1")] = (
        "\t\tactiveVessel = %d" % [vessel_name(v) for v in vessels].index(active))
    out[out.index("\tTitle = " + akf.BASE_TITLE)] = "\tTitle = %s (SANDBOX)" % name
    desc = [i for i, l in enumerate(out) if l.startswith("\tDescription = ")]
    assert len(desc) == 1
    out[desc[0]] = ("\tDescription = Parsek autotest fixture (file-constructed by "
                    "build_dock_neighbours_fixtures.py: ships about to join above Kerbin).")
    for old, new in akf.GAME_EDITS:
        assert out.count(old) == 1, old
        out[out.index(old)] = new
    out = akf._free_crew(out)
    meta = akf._read(os.path.join(akf.BASE_DIR, "persistent.loadmeta"))
    assert "vesselCount = 1\r\n" in meta
    meta = meta.replace("vesselCount = 1\r\n", "vesselCount = %d\r\n" % len(vessels), 1)
    files = {"persistent.sfs": LF.join(out).encode("ascii"),
             "persistent.loadmeta": meta.encode("ascii")}
    addons = os.path.join(akf.BASE_DIR, "AddOns")
    for root, _dirs, names in os.walk(addons):
        for n in names:
            full = os.path.join(root, n)
            rel = os.path.relpath(full, akf.BASE_DIR).replace(os.sep, "/")
            files[rel] = akf._read_bytes(full)
    return files


def out_dir(name: str) -> str:
    return os.path.join(akf.SAVES, name)


def same_but_for_rounding(committed: bytes, built: bytes) -> bool:
    """Equal bytes, or equal but for the last digits of an orbit element: the
    sin / cos / atan2 of Windows and of Linux differ in the last bit."""
    old, new = committed.split(b"\n"), built.split(b"\n")
    if len(old) != len(new):
        return False
    for a, b in zip(old, new):
        if a == b:
            continue
        ka, _, va = a.partition(b" = ")
        kb, _, vb = b.partition(b" = ")
        if ka != kb or ka.strip().decode("utf-8") not in ORBIT_ELEMENTS:
            return False
        if not math.isclose(float(va), float(vb), rel_tol=1e-12):
            return False
    return True


def committed_problems(name: str) -> List[str]:
    problems = []
    expected = build_fixture(name)
    root = out_dir(name)
    for rel, data in sorted(expected.items()):
        path = os.path.join(root, rel)
        if not os.path.isfile(path):
            problems.append("%s/%s missing" % (name, rel))
        elif not same_but_for_rounding(akf._read_bytes(path), data):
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
