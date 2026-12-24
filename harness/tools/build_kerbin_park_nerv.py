#!/usr/bin/env python3
"""Two hosts for flights to other planets that MechJeb does not plan, BY CONSTRUCTION.

`kerbin-park-nerv-duna` (TOF-1, a trip to Duna of 1.6 turns round the Sun) and
`kerbin-park-nerv-jool` (TOF-2, a fast trip to Jool on an open path) hold one vessel: the
nuclear `Duna Rocket` of `jool-park-nerv`, on a round level orbit 700 km above Kerbin, half an
hour before its burn. No recording, no other vessel.

WHY A SAVE AND NOT A WARP. The burn is a fixed node, so the ship has to be at the computed
place of its orbit at the node's UT: 10 seconds of drift over a long warp are 1.3 degrees. A
save that starts half an hour before the node leaves nothing to drift.

HOW THE NODES WERE FOUND. `LEGS` holds the numbers; `harness/lib/test_kerbin_park_nerv.py` flies
them again on every run: the park orbit, the burn at constant thrust (60 kN at 800 s, held on the
node's direction, half of it before the node), Kerbin's sphere, the Sun orbit, and the distance to
the target's own orbit. Both pass the target inside its sphere of influence with no correction.
The longitude and the speed came from a search that ran that same model; the date from a Lambert
scan for the least total speed change. The bodies' elements are stock's.

WHAT CHANGES against `jool-park-nerv`: the other vessel, `UT`, the ship's ORBIT and its times, its
LiquidFuel, Title, Description and the loadmeta counts. `--check` compares with the committed bytes.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import math
import os
import re
import shutil
import sys
from typing import Dict, List

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, _HERE)
import build_ast_klaw_fixtures as akf  # noqa: E402

SOURCE = "jool-park-nerv"
SHIP_PID = "807470910"
MU_KERBIN = 3.5316e12
PARK_RADIUS = 1300000.0
LEAD_SECONDS = 1800.0
MK1_LF = 400.0


class Leg(object):
    def __init__(self, target: str, node_ut: float, node_longitude: float, node_dv: float,
                 side_tank_lf: float):
        self.target = target
        self.node_ut = node_ut
        # The ship's direction from Kerbin at the node, degrees from the ORBIT frame's +x.
        self.node_longitude = node_longitude
        self.node_dv = node_dv
        # LiquidFuel in each of the four side tanks (400 is full); the two inner ones are full.
        self.side_tank_lf = side_tank_lf


LEGS: Dict[str, Leg] = {
    "kerbin-park-nerv-duna": Leg("Duna", 38905000.0, 232.03138, 851.0, 36.25),
    "kerbin-park-nerv-jool": Leg("Jool", 34533351.5, 78.18292, 3197.814, 400.0),
}


def _set(block: List[str], prefix: str, new: str) -> None:
    hits = [i for i, l in enumerate(block) if l.startswith(prefix)]
    assert len(hits) == 1, (prefix, len(hits))
    block[hits[0]] = prefix + new


def build_sfs(name: str) -> str:
    leg = LEGS[name]
    raw = akf._read(os.path.join(akf.SAVES, SOURCE, "persistent.sfs"))
    eol = akf.CRLF if akf.CRLF in raw else akf.LF
    lines = raw.split(eol)
    blocks = akf.vessel_blocks(lines)
    ships = [lines[s:e] for s, e, _n in blocks
             if akf._VK + "persistentId = " + SHIP_PID in lines[s:e]]
    assert len(ships) == 1, "ship %s" % SHIP_PID
    ship = ships[0]
    ut = leg.node_ut - LEAD_SECONDS
    rate = math.sqrt(MU_KERBIN / PARK_RADIUS ** 3)
    anomaly = (math.radians(leg.node_longitude) - rate * LEAD_SECONDS) % (2.0 * math.pi)

    at = ship.index(akf._VK + "ORBIT")
    orbit = ship[at:akf._block_end(ship, at)]
    for key, new in (("SMA", "1300000"), ("ECC", "0"), ("INC", "0"), ("LPE", "0"), ("LAN", "0"),
                     ("MNA", "%.12g" % anomaly), ("EPH", repr(ut)), ("REF", "1")):
        _set(orbit, akf._P + key + " = ", new)
    ship[at:akf._block_end(ship, at)] = orbit
    for key, new in (("lastUT", repr(ut)), ("lct", repr(ut)), ("met", "0"), ("alt", "700000"),
                     ("hgt", "700000"), ("lat", "0")):
        _set(ship, akf._VK + key + " = ", new)
    tanks = 0
    for i, line in enumerate(ship):
        if line == akf._P + "\tname = LiquidFuel":
            assert ship[i + 2] == akf._P + "\tmaxAmount = %d" % MK1_LF, ship[i + 2]
            if ship[i + 1] != akf._P + "\tamount = %d" % MK1_LF:
                ship[i + 1] = akf._P + "\tamount = %g" % leg.side_tank_lf
                tanks += 1
    assert tanks == 4, "side tanks: %d" % tanks

    lines[blocks[0][0]:blocks[-1][1]] = ship
    _set(lines, "\t\tUT = ", repr(ut))
    _set(lines, "\t\tactiveVessel = ", "0")
    _set(lines, "\tTitle = ", name + " (SANDBOX)")
    _set(lines, "\tDescription = ", "Parsek autotest fixture (built by build_kerbin_park_nerv.py: "
         "the nuclear ship half an hour before its burn for %s)." % leg.target)
    return eol.join(lines)


def build_files(name: str) -> Dict[str, bytes]:
    source = os.path.join(akf.SAVES, SOURCE)
    files: Dict[str, bytes] = {}
    for root, _dirs, names in os.walk(source):
        for n in names:
            full = os.path.join(root, n)
            files[os.path.relpath(full, source).replace(os.sep, "/")] = akf._read_bytes(full)
    files["persistent.sfs"] = build_sfs(name).encode("utf-8")
    meta = files["persistent.loadmeta"].decode("utf-8")
    ut = LEGS[name].node_ut - LEAD_SECONDS
    for key, new in (("vesselCount", "1"), ("UT", repr(ut))):
        meta, n = re.subn(r"(?m)^%s = [^\r\n]*" % key, "%s = %s" % (key, new), meta)
        assert n == 1, key
    files["persistent.loadmeta"] = meta.encode("utf-8")
    return files


def problems(name: str) -> List[str]:
    want, have = build_files(name), {}
    base = os.path.join(akf.SAVES, name)
    for root, _dirs, names in os.walk(base):
        for n in names:
            full = os.path.join(root, n)
            have[os.path.relpath(full, base).replace(os.sep, "/")] = akf._read_bytes(full)
    return ["%s/%s" % (name, rel) for rel in sorted(set(want) | set(have))
            if want.get(rel) != have.get(rel)]


def main(argv: List[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--check", action="store_true")
    if ap.parse_args(argv).check:
        bad = [p for n in sorted(LEGS) for p in problems(n)]
        for p in bad:
            print("DRIFT: " + p)
        print("OK" if not bad else "FAIL")
        return 1 if bad else 0
    for name in sorted(LEGS):
        base = os.path.join(akf.SAVES, name)
        files = build_files(name)
        if os.path.isdir(base):
            shutil.rmtree(base)
        for rel, data in files.items():
            path = os.path.join(base, rel.replace("/", os.sep))
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "wb") as fh:
                fh.write(data)
        print("wrote " + base)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
