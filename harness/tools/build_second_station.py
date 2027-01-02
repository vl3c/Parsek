#!/usr/bin/env python3
"""Put a station a few metres in front of a recorded ship's docking port, BY CONSTRUCTION.

WHY. Several routes and loops need one recorded flight that docks somewhere far away (plan rows
T5.0d and T5.7b of docs/dev/done/plans/plan-routes-1-0-6.md). A committed save often holds the hard
part already: a flight in a committed tree whose ship, with a free docking port, stands in orbit
at the far world. A station that drifts onto that port lets a lane of a few minutes, with no
burn and no autopilot, take the tree up again and record the dock, the delivery and the undock.

WHAT IT MAKES. `TARGETS` lists each derived fixture: the source save, the ship and the station.
The save is the source's own byte for byte, apart from: one VESSEL more (after the last one),
`Title`, `Description` and the `loadmeta` vessel count. The ship and its recordings are untouched,
but for one switch: a ship saved with RCS on gets RCS off, because SAS would answer every nudge with
thrusters that also push the ship sideways and burn MonoPropellant into the delivery's numbers.

THE STATION. An empty-enough X200-16 tank as root, a Clamp-O-Tron on top (Ready) and an OKTO
under it, 3 parts, crewless, type Probe: the ship is a Ship, so stock keeps the ship as the
joined vessel and the undock splits the station off (`Vessel.GetDominantVessel` ranks the type
first). Its tank has room for `ROOM_LF` units of LiquidFuel, which is what the delivery fills.
A ship with no fuel tank of its own (the capsule at Ike) hands over MonoPropellant instead: its
station carries two side tanks more, set as on the ship MDK-0 flew. The first takes `ROOM_MONO`;
the second is empty, because a transfer draws on every other tank of the joined vessel (the 30
units on one side move the centre of mass 1 cm off the axis).

THE DRIFT. The two ports face each other on one axis, faces `GAP_M` apart, closing at `SPEED`:
the numbers of `dkn-drift-dock-lko`, whose ports closed by themselves (DKN-2, 2026-12-22), with
the ports about 53 s after the save's UT. The station's orbit is the ship's state vector with
that offset and speed added, both taken at the centres of mass, which is what a saved ORBIT
describes. The body's uneven pull moves the ports under 0.06 m sideways before they meet, whether
or not stock turns the world with the body low down (flown in the test): inside the port's 0.5 m.

THE SHIP'S ATTITUDE. A saved `rot` is relative to the turning body, x and z in its equator and
y its axis; the body's angle at a UT is `initial + 360 UT / period`. The five bodies' numbers were read back
from committed saves, where a vessel's `lat` / `lon` and its ORBIT give that angle within
0.001 degree (minmus-orbit-recorded, duna-direct-recorded, bdock-recorded, mun-park-kerbalx,
duna-station-ike-recorded).
`bdock-recorded` and `bdock-relative-recorded`, two pairs that had just undocked, check the whole
chain: the computed port axes point at the other ship within 1.7 degrees
(`harness/lib/test_second_station.py`).

THE OTHER WAY ROUND. `vtype="Station"` makes the newcomer a station of 9 t, which outranks a small
station by its mass: stock then keeps the newcomer's id, and the recorded station is a part of it
until it undocks. `port` names the port both have (Clamp-O-Tron, or the Jr of the LSD-5 stations).
`gap` is shorter there: the port axis lies near the orbit plane low over Kerbin, where the pull moves
the two apart sideways the soonest.

`--check` compares the committed fixtures with a fresh derivation. A new target is one row in
`TARGETS`; `--only <name>` builds that one.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import math
import os
import re
import shutil
import sys
from typing import Dict, List, Sequence, Tuple

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, _HERE)
import build_ast_klaw_fixtures as akf  # noqa: E402

PartSpec = akf.PartSpec
_P = akf._P
_VK = akf._VK
LF = akf.LF
SAVES = akf.SAVES
Vec = Tuple[float, float, float]

GAP_M = 8.0
SPEED = 0.15
ROOM_LF = 60.0
ROOM_MONO = 20.0

D_TANK = ("bdock-recorded", "Rockomax16.BW")
D_PORT = ("bdock-recorded", "dockingPort2")
D_SIDE = ("bdock-recorded", "rcsTankRadialLong")
PORT_NAME = "dockingPort2"
# Two joined Clamp-O-Trons stand 0.563 m apart, root to root (bdock-second-dock-recorded).
PORT_TO_FACE = 0.2817
JR_NAME = "dockingPort3"
JR_TO_FACE = akf.PORT_TO_PORT / 2.0
# The root of a port from the hull it stands on: a Clamp-O-Tron's node is under it, a Jr's is at it.
PORTS = {PORT_NAME: (D_PORT, PORT_TO_FACE, PORT_TO_FACE), JR_NAME: (akf.D_JR, JR_TO_FACE, 0.0)}
TANK_HALF = 0.9375
OKTO_HALF = 0.1875
TANK_LF = 720.0
SIDE_MONO = 50.0

# By ORBIT REF: gravitational parameter (mlib's body table), initial rotation, sidereal period.
BODIES = {"1": (3.5316e12, 90.0, 21549.425), "2": (6.5138398e10, 230.0, 138984.38),
          "3": (1.7658e9, 230.0, 40400.0), "6": (3.0136321e11, 90.0, 65517.859375),
          "7": (1.8568369e10, 0.0, 65517.862134808)}


class Target(object):
    def __init__(self, source: str, ship_pid: str, station: str, station_pid: int, slot: int,
                 mono: bool = False, port: str = PORT_NAME, vtype: str = "Probe",
                 gap: float = GAP_M):
        self.source = source
        self.ship_pid = ship_pid
        self.station = station
        self.station_pid = station_pid
        self.slot = slot
        self.mono = mono
        self.port = port
        self.vtype = vtype
        self.gap = gap

    @property
    def tank(self) -> int:
        """Index of the part the delivery fills."""
        return 3 if self.mono else 0


TARGETS: Dict[str, Target] = {
    # DSS-1: pad -> the owner's Duna station -> this one, in one tree.
    "duna-second-station": Target("duna-depot-undocked", "1567898946", "Duna Station II",
                                  2710531000, 31),
    # MDK-1: pad -> Minmus orbit -> this station, the first one there.
    "minmus-first-station": Target("minmus-dock-ship-recorded", "3620499050", "Minmus Station",
                                   2710532000, 32),
    # DSI-2: pad -> the owner's Duna station -> Ike orbit -> this station, in one tree.
    "ike-first-station": Target("duna-station-ike-recorded", "1567898946", "Ike Station",
                                2710533000, 33, mono=True),
    # RDK-10: a supply route's station, docked to a bigger station that keeps its own id.
    "route-station-big-station": Target("bdock-redock-transfer-recorded", "2710513000", "Big Station",
                                        2710534000, 34, port=JR_NAME, vtype="Station",
                                        gap=5.0),
}


def dot(a: Sequence[float], b: Sequence[float]) -> float:
    return sum(x * y for x, y in zip(a, b))


def cross(a: Vec, b: Vec) -> Vec:
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def norm(a: Sequence[float]) -> float:
    return math.sqrt(dot(a, a))


def qrot(q: Sequence[float], v: Sequence[float]) -> Vec:
    x, y, z, w = q
    t = tuple(2.0 * c for c in cross((x, y, z), tuple(v)))
    u = cross((x, y, z), t)
    return tuple(v[k] + w * t[k] + u[k] for k in range(3))


def state(mu: float, el: Dict[str, float]) -> Tuple[Vec, Vec]:
    """Position and velocity at the elements' epoch, in the ORBIT node's frame (+Z = north)."""
    a, e = el["SMA"], el["ECC"]
    ea = el["MNA"]
    for _ in range(80):
        ea -= (ea - e * math.sin(ea) - el["MNA"]) / (1.0 - e * math.cos(ea))
    b = math.sqrt(1.0 - e * e)
    rate = math.sqrt(mu / a ** 3) / (1.0 - e * math.cos(ea))
    px, py = a * (math.cos(ea) - e), a * b * math.sin(ea)
    vx, vy = -a * math.sin(ea) * rate, a * b * math.cos(ea) * rate
    w, i, o = (math.radians(el[k]) for k in ("LPE", "INC", "LAN"))
    cw, sw, ci, si, co, so = (math.cos(w), math.sin(w), math.cos(i), math.sin(i),
                              math.cos(o), math.sin(o))
    p = (co * cw - so * sw * ci, so * cw + co * sw * ci, sw * si)
    q = (-co * sw - so * cw * ci, -so * sw + co * cw * ci, cw * si)
    return (tuple(px * p[k] + py * q[k] for k in range(3)),
            tuple(vx * p[k] + vy * q[k] for k in range(3)))


def elements(mu: float, r: Vec, v: Vec) -> Dict[str, float]:
    rn, h, vv, rv = norm(r), cross(r, v), dot(v, v), dot(r, v)
    e = tuple(((vv - mu / rn) * r[k] - rv * v[k]) / mu for k in range(3))
    ecc, hn, node = norm(e), norm(h), (-h[1], h[0], 0.0)
    assert norm(node) > 0 and 0 < ecc < 1
    nu = math.atan2(dot(cross(e, r), h) / hn, dot(e, r))
    ea = 2.0 * math.atan2(math.sqrt(1 - ecc) * math.sin(nu / 2),
                          math.sqrt(1 + ecc) * math.cos(nu / 2))
    return {"SMA": 1.0 / (2.0 / rn - vv / mu), "ECC": ecc,
            "INC": math.degrees(math.acos(h[2] / hn)),
            "LPE": math.degrees(math.atan2(dot(cross(node, e), h) / hn, dot(node, e))) % 360.0,
            "LAN": math.degrees(math.atan2(h[0], -h[1])) % 360.0,
            "MNA": (ea - ecc * math.sin(ea)) % (2.0 * math.pi)}


def body_to_orbit_frame(ref: str, ut: float, v: Vec) -> Vec:
    """A direction in a saved `rot`'s frame, in the ORBIT node's frame."""
    _mu, initial, period = BODIES[ref]
    t = math.radians((initial + 360.0 * ut / period) % 360.0)
    return (v[0] * math.cos(t) - v[2] * math.sin(t), v[0] * math.sin(t) + v[2] * math.cos(t), v[1])


class Ship(object):
    """What the drift needs of a vessel: its state, its port and its attitude."""

    def __init__(self, vessel: Sequence[str], ut: float, port: str = PORT_NAME):
        at = vessel.index(_VK + "ORBIT")
        orbit = vessel[at:akf._block_end(vessel, at)]
        self.ref = akf._value(orbit, _P, "REF")
        el = {k: float(akf._value(orbit, _P, k))
              for k in ("SMA", "ECC", "INC", "LPE", "LAN", "MNA", "EPH")}
        mu = BODIES[self.ref][0]
        el["MNA"] += math.sqrt(mu / el["SMA"] ** 3) * (ut - el["EPH"])
        self.r, self.v = state(mu, el)
        self.rot = tuple(float(c) for c in akf._value(vessel, _VK, "rot").split(","))
        com = tuple(float(c) for c in akf._value(vessel, _VK, "CoM").split(","))
        ports = [vessel[s:e] for s, e in akf.part_ranges(vessel)
                 if vessel[s + 2] == _P + "name = " + port]
        assert len(ports) == 1, "docking ports: %d" % len(ports)
        assert _P + "\tstate = Ready" in ports[0], "the ship's port is not free"
        pos = tuple(float(c) for c in akf._value(ports[0], _P, "position").split(","))
        turn = tuple(float(c) for c in akf._value(ports[0], _P, "rotation").split(","))
        axis = qrot(turn, (0.0, 1.0, 0.0))
        self.axis_body = qrot(self.rot, axis)
        self.axis = body_to_orbit_frame(self.ref, ut, self.axis_body)
        face = tuple(pos[k] + PORTS[port][1] * axis[k] - com[k] for k in range(3))
        # The port's face, from the centre of mass, in the ORBIT frame.
        self.face = body_to_orbit_frame(self.ref, ut, qrot(self.rot, face))


def station_parts(mono: bool, port: str = PORT_NAME) -> List[PartSpec]:
    donor, _face, above = PORTS[port]
    parts = [PartSpec(D_TANK, 0, "0,0,0", akf.IDENT, att=(("top", 1), ("bottom", 2))),
            PartSpec(donor, 0, akf._pos(0, TANK_HALF + above, 0), akf.IDENT,
                     att=(("bottom", 0), ("top", -1)), dock_state="Ready"),
            PartSpec(akf.D_OKTO, 0, akf._pos(0, -(TANK_HALF + OKTO_HALF), 0), akf.IDENT,
                     att=(("top", 0), ("bottom", -1)))]
    if mono:
        # The places two of the four hold on the ship of `minmus-dock-ship-recorded`.
        parts += [PartSpec(D_SIDE, 0, "-0.65047812,0.03417397,-0.65047812",
                           "0,0.382683456,0,0.923879564", srf_parent=0, sym=(4,)),
                  PartSpec(D_SIDE, 0, "0.65047812,0.03417397,0.65047812",
                           "0,-0.923879564,0,0.382683456", srf_parent=0, sym=(3,))]
    return parts


def _set(block: List[str], indent: str, key: str, new: str) -> None:
    hits = [i for i, l in enumerate(block) if l.startswith(indent + key + " = ")]
    assert len(hits) == 1, (key, len(hits))
    block[hits[0]] = indent + key + " = " + new


def _fill_tanks(vessel: List[str], mono: bool) -> float:
    """Room for the delivery in the tank that takes it; returns the vessel's resource mass."""
    mass, sides = 0.0, 0
    for i, l in enumerate(vessel):
        if l == _P + "\tname = LiquidFuel":
            assert vessel[i + 2] == _P + "\tmaxAmount = %d" % TANK_LF, vessel[i + 2]
            amount, unit = TANK_LF - (0.0 if mono else ROOM_LF), 0.005
        elif l == _P + "\tname = Oxidizer":
            amount, unit = float(vessel[i + 1].split(" = ")[1]), 0.005
        elif l == _P + "\tname = MonoPropellant":
            assert vessel[i + 2] == _P + "\tmaxAmount = %d" % SIDE_MONO, vessel[i + 2]
            amount, unit = 0.0 if sides else SIDE_MONO - ROOM_MONO, 0.004
            sides += 1
        else:
            continue
        vessel[i + 1] = _P + "\tamount = %g" % amount
        mass += amount * unit
    assert sides == (2 if mono else 0), sides
    return mass


def _turn_y_onto(v: Vec) -> Tuple[float, float, float, float]:
    """The shortest turn that carries +Y onto the unit vector `v`."""
    q = (v[2], 0.0, -v[0], 1.0 + v[1])
    n = norm(q)
    assert n > 1e-3, "the axis is -Y: any half turn does, pick one"
    return tuple(c / n for c in q)


def build_station(target: Target, ship: Ship, ut: float, used: set) -> List[str]:
    akf.VESSEL_PIDS[target.station] = target.station_pid
    labx = akf._labx(akf._lines(akf.BASE_NAME))
    out = akf.build_ship(labx, target.station, target.vtype, target.slot,
                         station_parts(target.mono, target.port), 0.0, used)
    fuel = _fill_tanks(out, target.mono)
    parts = [out[s:e] for s, e in akf.part_ranges(out)]
    dry = [float(akf._value(p, _P, "mass")) for p in parts]
    ys = [float(akf._value(p, _P, "position").split(",")[1]) for p in parts]
    com = sum(m * y for m, y in zip(dry, ys)) / (sum(dry) + fuel)
    face = ys[1] + PORTS[target.port][1] - com

    mu = BODIES[ship.ref][0]
    # From the ship's centre of mass to the station's, along the one port axis.
    reach = target.gap + face
    r = tuple(ship.r[k] + ship.face[k] + reach * ship.axis[k] for k in range(3))
    v = tuple(ship.v[k] - SPEED * ship.axis[k] for k in range(3))
    el = elements(mu, r, v)
    at = out.index(_VK + "ORBIT")
    orbit = out[at:akf._block_end(out, at)]
    for key in ("SMA", "ECC", "INC", "LPE", "LAN", "MNA"):
        # Twelve figures keep the 0.15 m/s and the 8 m, and drop the libm's last places.
        _set(orbit, _P, key, "%.12g" % el[key])
    _set(orbit, _P, "EPH", repr(ut))
    _set(orbit, _P, "REF", ship.ref)
    orbit = [l for l in orbit if not l.startswith(_P + "IDENT = ")]
    out[at:akf._block_end(out, at)] = orbit
    q = _turn_y_onto(tuple(-c for c in ship.axis_body))
    for key, new in (("rot", ",".join("%.9g" % c for c in q)), ("CoM", "0,%.6g,0" % com),
                     ("sit", "ORBITING"), ("lct", repr(ut)), ("lastUT", repr(ut)),
                     ("met", "0")):
        _set(out, _VK, key, new)
    return out


def _replace(lines: List[str], prefix: str, new: str) -> None:
    hits = [i for i, l in enumerate(lines) if l.startswith(prefix)]
    assert len(hits) == 1, (prefix, len(hits))
    lines[hits[0]] = prefix + new


def build_sfs(name: str) -> str:
    target = TARGETS[name]
    raw = akf._read(os.path.join(SAVES, target.source, "persistent.sfs"))
    eol = akf.CRLF if akf.CRLF in raw else LF
    lines = raw.split(eol)
    state_at = lines.index("\tFLIGHTSTATE")
    ut = float(next(l for l in lines[state_at:] if l.startswith("\t\tUT = ")).split(" = ")[1])
    blocks = akf.vessel_blocks(lines)
    ships = [(s, e) for s, e, _n in blocks
             if _VK + "persistentId = " + target.ship_pid in lines[s:e]]
    assert len(ships) == 1, "ship %s" % target.ship_pid
    start, end = ships[0]
    used: set = set()
    station = build_station(target, Ship(lines[start:end], ut, target.port), ut, used)
    for ident in used | {str(target.station_pid)}:
        assert ident not in raw, "identity %s is in the source save" % ident
    for i in range(start, end):
        if lines[i].startswith(_P + "RCS = True, "):
            lines[i] = lines[i].replace("True", "False")
    lines[blocks[-1][1]:blocks[-1][1]] = station
    _replace(lines, "\tTitle = ", name + " (SANDBOX)")
    _replace(lines, "\tDescription = ", "Parsek autotest fixture (built by build_second_station.py: "
             "%s with a station drifting onto the ship's port)." % target.source)
    return eol.join(lines)


def build_files(name: str) -> Dict[str, bytes]:
    source = os.path.join(SAVES, TARGETS[name].source)
    files: Dict[str, bytes] = {}
    for root, _dirs, names in os.walk(source):
        for n in names:
            full = os.path.join(root, n)
            files[os.path.relpath(full, source).replace(os.sep, "/")] = akf._read_bytes(full)
    files["persistent.sfs"] = build_sfs(name).encode("utf-8")
    meta = files["persistent.loadmeta"].decode("utf-8")
    meta, n = re.subn(r"(?m)^vesselCount = (\d+)",
                      lambda m: "vesselCount = %d" % (int(m.group(1)) + 1), meta)
    assert n == 1, "loadmeta vesselCount"
    files["persistent.loadmeta"] = meta.encode("utf-8")
    return files


def problems(name: str) -> List[str]:
    want = build_files(name)
    have = {}
    for root, _dirs, names in os.walk(os.path.join(SAVES, name)):
        for n in names:
            full = os.path.join(root, n)
            have[os.path.relpath(full, os.path.join(SAVES, name)).replace(os.sep, "/")] = \
                akf._read_bytes(full)
    return ["%s/%s" % (name, rel) for rel in sorted(set(want) | set(have))
            if want.get(rel) != have.get(rel)]


def main(argv: List[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--only", choices=sorted(TARGETS))
    args = ap.parse_args(argv)
    names = [args.only] if args.only else sorted(TARGETS)
    if args.check:
        bad = [p for n in names for p in problems(n)]
        for p in bad:
            print("DRIFT: " + p)
        print("OK" if not bad else "FAIL")
        return 1 if bad else 0
    for name in names:
        root = os.path.join(SAVES, name)
        files = build_files(name)
        if os.path.isdir(root):
            shutil.rmtree(root)
        for rel, data in files.items():
            path = os.path.join(root, rel.replace("/", os.sep))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "wb") as fh:
                fh.write(data)
        print("wrote %s (tank part %s)" % (root, akf.part_ids(TARGETS[name].slot, TARGETS[name].tank)[2]))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
