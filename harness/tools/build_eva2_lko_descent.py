#!/usr/bin/env python3
"""Derive the committed `eva2-lko-descent` fixture from `eva2-lko-crewed` BY CONSTRUCTION: the
crewed Kerbal X about two minutes above Kerbin's atmosphere, falling, with an engineer aboard.

WHY THIS FIXTURE EXISTS (EVA-25, todo CUT-BRINGS-BACK-REMOVED-PARTS). The commit cuts a ship's
recording where it falls into the atmosphere. The lane needs a ship that crosses that edge by
itself, minutes after an engineer took a part off it in space. No committed save has both: the
crewed Kerbal X orbits above the air with a scientist and a pilot, and the falling pair
(`dkn-drift-dock-descent`) has nobody aboard.

THE DERIVATION. The source's persistent.sfs byte for byte, except:
  - the VESSEL list keeps `Kerbal X` and `Kerbal X Probe` (the asteroid and four pad debris go),
    so `activeVessel` moves 1 -> 0;
  - both ships fall on the 100 x 30 km ellipse of `dkn-drift-dock-descent` (elements and lead
    from its builder), through 70 km DESCENT_LEAD_S after the save's clock. The probe is on the
    same ellipse PROBE_AHEAD_M ahead: it falls beside the ship, and beside its ghost after a
    rewind, where the lane reads the replay. `sit = SUB_ORBITAL`; each ship keeps its `rot`;
  - Bill Kerman (Engineer) sits in Bob Kerman's seat of the pod and Bob is available: stock opens
    the construction panel for an engineer alone. Bill carries nothing: his INVENTORY node has no
    `inventory` key and an empty STOREDPARTS, the form stock writes for an emptied kerbal
    (decompiled ModuleInventoryPart.OnSave / OnLoad), so both his slots take a part.

Usage: `python harness/tools/build_eva2_lko_descent.py` writes the fixture, `--check` compares a
fresh derivation with the committed files (run by `harness/lib/test_eva2_lko_descent.py`).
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

import build_dock_neighbours_fixtures as dkn  # noqa: E402

akf = dkn.akf
SOURCE, LEAF = "eva2-lko-crewed", "eva2-lko-descent"
SHIP, PROBE = "Kerbal X", "Kerbal X Probe"
SHIP_PID, PROBE_PID = 3620499050, 2614652043
OUT_CREW, IN_CREW = "Bob Kerman", "Bill Kerman"
PROBE_AHEAD_M = 60.0
_ROSTER_KEY = "\t\t\t"


def _set(lines: List[str], indent: str, key: str, value: str) -> None:
    hits = [i for i, l in enumerate(lines) if l.startswith(indent + key + " = ")]
    assert len(hits) == 1, (key, len(hits))
    lines[hits[0]] = indent + key + " = " + value


def on_orbit(vessel: List[str], el: Dict[str, float]) -> List[str]:
    out = list(vessel)
    _set(out, akf._VK, "sit", "SUB_ORBITAL")
    at = out.index(akf._VK + "ORBIT")
    for i in range(at, akf._block_end(out, at)):
        key = out[i].strip("\t").split(" = ", 1)[0]
        if key in dkn.ORBIT_ELEMENTS:
            out[i] = akf._P + key + " = " + repr(el[key])
    return out


def ship_elements(ship: List[str]) -> Dict[str, float]:
    return dkn.descent_elements(dkn.read_orbit(ship))


def ahead(el: Dict[str, float], metres: float) -> Dict[str, float]:
    """The same ellipse, `metres` further along the track at the save's clock."""
    speed = dkn._norm(dkn.state_from_elements(el)[1])
    n = (dkn.KERBIN_MU / el["SMA"] ** 3) ** 0.5
    out = dict(el)
    out["MNA"] = el["MNA"] + n * metres / speed
    return out


def kerbal_block(lines: List[str], name: str):
    at = lines.index(_ROSTER_KEY + "name = " + name)
    assert lines[at - 2] == "\t\tKERBAL", lines[at - 2]
    return at - 2, akf._block_end(lines, at - 2)


def swap_crew(lines: List[str]) -> None:
    (a, b), (c, d) = kerbal_block(lines, OUT_CREW), kerbal_block(lines, IN_CREW)
    out, inn = lines[a:b], lines[c:d]
    assert akf._value(out, _ROSTER_KEY, "state") == "Assigned"
    assert akf._value(inn, _ROSTER_KEY, "state") == "Available"
    assert akf._value(inn, _ROSTER_KEY, "trait") == "Engineer"
    seat = akf._value(out, _ROSTER_KEY, "idx")
    _set(inn, _ROSTER_KEY, "state", "Assigned")
    _set(inn, _ROSTER_KEY, "idx", seat)
    key = [i for i, l in enumerate(inn) if l.startswith("\t\t\t\tinventory = ")]
    assert len(key) == 1
    del inn[key[0]]
    stored = inn.index("\t\t\t\tSTOREDPARTS")
    inn[stored + 2:akf._block_end(inn, stored) - 1] = []
    _set(out, _ROSTER_KEY, "state", "Available")
    _set(out, _ROSTER_KEY, "idx", "-1")
    lines[a:b], lines[c:d] = out, inn


def build_fixture() -> Dict[str, bytes]:
    lines = akf._read(os.path.join(akf.SAVES, SOURCE, "persistent.sfs")).split(akf.LF)
    blocks = akf.vessel_blocks(lines)
    ships = {name: lines[s:e] for s, e, name in blocks if name in (SHIP, PROBE)}
    for name, pid in ((SHIP, SHIP_PID), (PROBE, PROBE_PID)):
        assert akf._value(ships[name], akf._VK, "persistentId") == str(pid)
    el = ship_elements(ships[SHIP])
    ship = on_orbit(ships[SHIP], el)
    seat = "\t\t\t\tcrew = "
    assert [l for l in ship if l.startswith(seat)] == [
        seat + "Valentina Kerman", seat + OUT_CREW]
    ship[ship.index(seat + OUT_CREW)] = seat + IN_CREW
    probe = on_orbit(ships[PROBE], ahead(el, PROBE_AHEAD_M))
    out = lines[:blocks[0][0]] + ship + probe + lines[blocks[-1][1]:]
    _set(out, "\t\t", "activeVessel", "0")
    swap_crew(out)
    out[out.index("\tTitle = %s (SANDBOX)" % SOURCE)] = "\tTitle = %s (SANDBOX)" % LEAF
    # The source's loadmeta reads vesselCount = 2 already: the ships, without debris or rock.
    meta = akf._read_bytes(os.path.join(akf.SAVES, SOURCE, "persistent.loadmeta"))
    assert b"vesselCount = 2\n" in meta
    return {"persistent.sfs": akf.LF.join(out).encode("ascii"), "persistent.loadmeta": meta}


def check() -> List[str]:
    """Differences between a fresh derivation and the committed files (empty = OK)."""
    root = os.path.join(akf.SAVES, LEAF)
    expected = build_fixture()
    names = sorted(os.listdir(root)) if os.path.isdir(root) else []
    problems = ["unexpected or missing file: %s" % n for n in set(names) ^ set(expected)]
    return problems + ["%s differs from a fresh derivation" % n for n, data in expected.items()
                       if n in names and not dkn.same_but_for_rounding(
                           akf._read_bytes(os.path.join(root, n)), data)]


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
