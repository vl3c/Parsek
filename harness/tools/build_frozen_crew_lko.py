#!/usr/bin/env python3
"""Derive the committed `frozen-crew-lko` fixture from `eva2-lko-crewed` BY CONSTRUCTION: a crewed
pod with a DeepFreeze freezer and a USI cryo tank under it, in low Kerbin orbit, everyone awake.

WHY THIS FIXTURE EXISTS (todo DEEPFREEZE-FROZEN-KERBAL-READS-AS-DEAD). The lane freezes kerbals
in both mods' parts, rewinds and thaws them on the ship that comes back. No committed save has
either part, and no craft file could launch into orbit with them.

THE DERIVATION. The source's persistent.sfs byte for byte, except:
  - the VESSEL list keeps one ship (the crewed Kerbal X), so `activeVessel` moves 1 -> 0. It is
    renamed, has a launch id and pids of its own, and keeps its orbit, attitude and clock;
  - of its 28 parts the Mk1-3 pod stays, with a big battery (each freeze and each thaw takes
    3,000 charge); under it, by the two mods' own stack nodes, a `CRY-1300Freezer` (three
    seats) and a `USILS.CryoTank250` (two seats), each with the Glykerol a new part has;
  - the crew: Bob Kerman in the pod (a scientist outside the cryo tank works it), Jebediah and
    Valentina Kerman in the freezer, Bill Kerman in the cryo tank.
The freezer carries a MODULE node: DeepFreeze sizes its seat arrays in OnLoad, which stock calls
only for a module with a saved node (the Klaw's trap, build_ast_klaw_fixtures.KLAW_BODY). The
seat states keep the part's own default. The cryo tank's modules have no OnLoad and need none.

The save opens on an install with both mods only (`modded-cryo`).

Usage: `python harness/tools/build_frozen_crew_lko.py` writes the fixture, `--check` compares a
fresh derivation with the committed files (run by `harness/lib/test_frozen_crew_lko.py`).
Stdlib only; ASCII only.
"""
from __future__ import annotations

import argparse
import os
import sys
from typing import Dict, List

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import build_ast_klaw_fixtures as akf  # noqa: E402

SOURCE, LEAF = "eva2-lko-crewed", "frozen-crew-lko"
SOURCE_SHIP, SOURCE_SHIP_PID = "Kerbal X", 3620499050
SHIP, SHIP_PID = "FRZ Sleeper Ship", 2710601000
POD, FREEZER, TANK = "mk1-3pod", "CRY-1300Freezer", "USILS.CryoTank250"
SEATS = {POD: ("Bob Kerman",), FREEZER: ("Jebediah Kerman", "Valentina Kerman"),
         TANK: ("Bill Kerman",)}
CHARGE = 20000

# Stack nodes (metres, part-local y): the pod's from the committed Kerbal X craft
# (build_hitchhiker_pad.POD_NODE_BOTTOM), the two others from the mods' part files.
POD_BOTTOM = -0.47924
FREEZER_HALF = 0.986899
TANK_HALF = 1.0
FREEZER_Y = POD_BOTTOM - FREEZER_HALF
TANK_Y = FREEZER_Y - FREEZER_HALF - TANK_HALF

_K = "\t\t\t"
_P, _M, _VK = akf._P, akf._P + "\t", akf._VK


def _set(lines: List[str], indent: str, key: str, value: str) -> None:
    hits = [i for i, l in enumerate(lines) if l.startswith(indent + key + " = ")]
    assert len(hits) == 1, (key, len(hits))
    lines[hits[0]] = indent + key + " = " + value


def _resource(name: str, amount: int, flows: bool = True) -> List[str]:
    return [_P + "RESOURCE", _P + "{", _M + "name = " + name, _M + "amount = %d" % amount,
            _M + "maxAmount = %d" % amount, _M + "flowState = %s" % flows, _M + "isTweakable = True",
            _M + "hideFlow = False", _M + "isVisible = True", _M + "flowMode = Both", _P + "}"]


def _module(name: str) -> List[str]:
    return [_P + "MODULE", _P + "{", _M + "name = " + name, _M + "isEnabled = True",
            _M + "stagingEnabled = True", _M + "EVENTS", _M + "{", _M + "}", _M + "ACTIONS",
            _M + "{", _M + "}", _M + "UPGRADESAPPLIED", _M + "{", _M + "}", _P + "}"]


def pod_part(source: List[str]) -> List[str]:
    out = list(source)
    seats = [i for i, l in enumerate(out) if l.startswith(_P + "crew = ")]
    assert [out[i].split(" = ")[1] for i in seats] == ["Valentina Kerman", "Bob Kerman"]
    del out[seats[0]]
    _set(out, _P, "cid", akf.part_ids(60, 0)[0])
    _set(out, _P, "uid", akf.part_ids(60, 0)[1])
    _set(out, _P, "mid", MISSION_ID)
    _set(out, _P, "persistentId", akf.part_ids(60, 0)[2])
    for name, index in (("bottom", 1), ("top", -1)):
        at = [i for i, l in enumerate(out) if l.startswith(_P + "attN = %s, " % name)]
        assert len(at) == 1
        out[at[0]] = _P + "attN = %s, %d" % (name, index)
    at = out.index(_M + "name = ElectricCharge")
    assert out[at + 1] == _M + "amount = 150" and out[at + 2] == _M + "maxAmount = 150"
    out[at + 1], out[at + 2] = _M + "amount = %d" % CHARGE, _M + "maxAmount = %d" % CHARGE
    return out


MISSION_ID = "1610000060"


def mod_part(index: int, name: str, y: float, mass: str, below: int, modules: List[str],
             glykerol: int, launch_id: str) -> List[str]:
    cid, uid, pid = akf.part_ids(60, index)
    values = {"name": name, "cid": cid, "uid": uid, "mid": MISSION_ID, "persistentId": pid,
              "launchID": launch_id, "parent": str(index - 1), "position": akf._pos(0, y, 0),
              "rotation": akf.IDENT, "mirror": "1,1,1", "symMethod": "Radial", "istg": "-1",
              "resPri": "0", "dstg": "0", "sqor": "-1", "sepI": "-1", "sidx": "-1", "attm": "0",
              "sameVesselCollision": "False", "srfN": ", -1", "mass": mass, "shielded": "False",
              "temp": akf.TEMP, "tempExt": akf.TEMP, "tempExtUnexp": "4", "staticPressureAtm": "0",
              "expt": "0.5", "state": "0", "PreFailState": "0", "attached": "True",
              "autostrutMode": "Off", "rigidAttachment": "False", "flag": "", "rTrf": name,
              "modCost": "0", "modMass": "0", "moduleVariantName": "",
              "moduleCargoStackableQuantity": "1"}
    out = [akf._PART, _VK + "{"]
    for key in akf.HEADER_KEYS:
        out.append((_P + key + " = " + values[key]))
        if key == "srfN":
            out += [_P + "attN = top, %d" % (index - 1), _P + "attN = bottom, %d" % below]
    out += [_P + "crew = " + kerbal for kerbal in SEATS[name]]
    for node in ("EVENTS", "ACTIONS", "PARTDATA"):
        out += [_P + node, _P + "{", _P + "}"]
    for module in modules:
        out += _module(module)
    # The CryoTank wants all 500 units in its own part, and DeepFreeze takes its 5 per kerbal
    # from every open tank of the ship: the tank's is shut.
    return out + _resource("Glykerol", glykerol, flows=name != TANK) + [_VK + "}"]


def build_ship(source: List[str]) -> List[str]:
    parts = akf.part_ranges(source)
    assert akf._value(source[parts[0][0]:parts[0][1]], _P, "name") == POD
    head, tail = source[:parts[0][0]], source[parts[-1][1]:]
    launch_id = akf._value(source[parts[0][0]:parts[0][1]], _P, "launchID")
    for key, value in (("pid", akf.vessel_guid(LEAF)), ("persistentId", str(SHIP_PID)),
                       ("name", SHIP), ("CoM", akf._pos(0, FREEZER_Y, 0)),
                       ("ref", akf.part_ids(60, 0)[1]), ("stg", "0")):
        _set(head, _VK, key, value)
    return (head + pod_part(source[parts[0][0]:parts[0][1]])
            + mod_part(1, FREEZER, FREEZER_Y, "2.5", 2, ["DeepFreezer"], 15, launch_id)
            + mod_part(2, TANK, TANK_Y, "5", -1, [], 500, launch_id) + tail)


def seat_crew(lines: List[str]) -> None:
    for part in (POD, FREEZER, TANK):
        for seat, name in enumerate(SEATS[part]):
            at = lines.index(_K + "name = " + name)
            assert lines[at - 2] == "\t\tKERBAL"
            end = akf._block_end(lines, at - 2)
            block = lines[at - 2:end]
            for key, value in (("state", "Assigned"), ("idx", str(seat)), ("ToD", "0")):
                _set(block, _K, key, value)
            lines[at - 2:end] = block


def build_fixture() -> Dict[str, bytes]:
    lines = akf._read(os.path.join(akf.SAVES, SOURCE, "persistent.sfs")).split(akf.LF)
    blocks = akf.vessel_blocks(lines)
    ship = [lines[s:e] for s, e, name in blocks if name == SOURCE_SHIP
            and akf._value(lines[s:e], _VK, "persistentId") == str(SOURCE_SHIP_PID)]
    assert len(ship) == 1
    out = lines[:blocks[0][0]] + build_ship(ship[0]) + lines[blocks[-1][1]:]
    _set(out, "\t\t", "activeVessel", "0")
    seat_crew(out)
    out[out.index("\tTitle = %s (SANDBOX)" % SOURCE)] = "\tTitle = %s (SANDBOX)" % LEAF
    meta = akf._read_bytes(os.path.join(akf.SAVES, SOURCE, "persistent.loadmeta"))
    assert b"vesselCount = 2\n" in meta
    return {"persistent.sfs": akf.LF.join(out).encode("ascii"),
            "persistent.loadmeta": meta.replace(b"vesselCount = 2\n", b"vesselCount = 1\n")}


def check() -> List[str]:
    """Differences between a fresh derivation and the committed files (empty = OK)."""
    root = os.path.join(akf.SAVES, LEAF)
    expected = build_fixture()
    names = sorted(os.listdir(root)) if os.path.isdir(root) else []
    problems = ["unexpected or missing file: %s" % n for n in set(names) ^ set(expected)]
    return problems + ["%s differs from a fresh derivation" % n for n, data in expected.items()
                       if n in names and akf._read_bytes(os.path.join(root, n)) != data]


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("--check", action="store_true",
                        help="compare a fresh derivation with the committed fixture; exit 1 on drift")
    if parser.parse_args(argv).check:
        problems = check()
        for p in problems:
            print("DRIFT: " + p)
        print("%s: %s" % (LEAF, "OK" if not problems else "%d problem(s)" % len(problems)))
        return 1 if problems else 0
    root = os.path.join(akf.SAVES, LEAF)
    os.makedirs(root, exist_ok=True)
    for name, data in build_fixture().items():
        with open(os.path.join(root, name), "wb") as fh:
            fh.write(data)
        print("wrote %s (%d bytes)" % (os.path.join(root, name), len(data)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
