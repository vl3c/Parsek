#!/usr/bin/env python3
"""Derive the committed `docked-pair-one-key-lko` fixture from `bdock-second-dock-recorded` BY
CONSTRUCTION: two docked Kerbal X in LKO whose `Custom01` key fires a decoupler and an undock.

WHY THIS FIXTURE EXISTS (DKN-9, todo SAME-FRAME-SEPARATION-DROPPED). One action group that fires
a decoupler and a docking port splits a ship twice in one frame. No committed craft has such a
group, and no other committed save holds a docked pair.

THE DERIVATION. The source's persistent.sfs byte for byte, except:
  - the ParsekScenario node (the source's recorded tree) is `gs2-orbital-stack`'s inert one, so
    the save holds no recording and needs no sidecar;
  - on the docked `Kerbal X` VESSEL (56 parts, both crews aboard), `actionGroup = Custom01` on
    the DecoupleAction of the active half's own Decoupler.2 (part 2) and on the UndockAction of
    the port that would leave (part 28, docked to part 23). Stock collects a group's actions in
    part order and fires them in one loop (ActionGroupList.ToggleGroup), so the decoupler goes
    first and the undock follows in the same call;
  - the name that port gives the leaving ship, `Docked Kerbal X`: the save already holds another
    `Kerbal X`, and the mission watches the leaving ship by name.

Usage: `python harness/tools/build_docked_pair_one_key_lko.py` writes the fixture, `--check`
compares a fresh derivation with the committed bytes (run by
`harness/lib/test_docked_pair_one_key_lko.py`). Stdlib only; ASCII only.
"""
from __future__ import annotations

import argparse
import os
import sys

import build_satellite_carrier_lko as sat

SOURCE = "bdock-second-dock-recorded"
INERT_SOURCE = "gs2-orbital-stack"
LEAF = "docked-pair-one-key-lko"
FILES = ("persistent.sfs", "persistent.loadmeta")
DOCKED_PID = 3620499050
DECOUPLER_INDEX, PORT_INDEX = 2, 28
LEAVING_NAME = "Docked Kerbal X"


def scenario_span(sfs: str):
    at = sfs.index("\n\t\tname = ParsekScenario\n")
    start = sfs.rindex("\n\tSCENARIO\n", 0, at) + 1
    return start, sfs.index("\n\t}\n", start) + 3


def docked_span(sfs: str):
    at = sfs.index("\n\t\t\tpersistentId = %d\n" % DOCKED_PID, sfs.index("\n\tFLIGHTSTATE\n"))
    start = sfs.rindex("\n\t\tVESSEL\n", 0, at)
    return start, sfs.index("\n\t\t}\n", start) + 1


def _bind(part: str, module: str, action: str) -> str:
    """`part` with `action` of `module` on the Custom01 key."""
    at = part.index("\n\t\t\t\t\tname = %s\n" % module)
    at = part.index("\n\t\t\t\t\t\t%s\n" % action, at)
    old, new = "actionGroup = None", "actionGroup = Custom01"
    line = part.index(old, at)
    return part[:line] + new + part[line + len(old):]


def derive_persistent_sfs(source: str, inert: str) -> str:
    s, e = scenario_span(source)
    i, j = scenario_span(inert)
    source = source[:s] + inert[i:j] + source[e:]
    s, e = docked_span(source)
    vessel = source[s:e]
    parts = sat.parts_of(vessel)
    decoupler, port = parts[DECOUPLER_INDEX], parts[PORT_INDEX]
    if (sat.field(decoupler, "name"), sat.field(port, "name"), sat.field(port, "parent")) != (
            "Decoupler.2", "dockingPort2", "23"):
        raise SystemExit("a part of the docked pair moved")
    bound = _bind(port, "ModuleDockingNode", "UndockAction")
    named = bound.replace("\n\t\t\t\t\t\tvesselName = Kerbal X\n",
                          "\n\t\t\t\t\t\tvesselName = %s\n" % LEAVING_NAME)
    if named == bound:
        raise SystemExit("the port's DOCKEDVESSEL name moved")
    vessel = vessel.replace(decoupler, _bind(decoupler, "ModuleDecouple", "DecoupleAction"), 1)
    vessel = vessel.replace(port, named, 1)
    return source[:s] + vessel + source[e:]


def derive_all() -> dict:
    return {
        "persistent.sfs": derive_persistent_sfs(
            sat._text(SOURCE), sat._text(INERT_SOURCE)).encode("utf-8"),
        "persistent.loadmeta": sat._read(SOURCE, "persistent.loadmeta"),
    }


def check() -> list:
    """Differences between a fresh derivation and the committed bytes (empty = OK)."""
    out = os.path.join(sat.SAVES, LEAF)
    names = sorted(os.listdir(out)) if os.path.isdir(out) else []
    problems = ["unexpected or missing file: %s" % n for n in set(names) ^ set(FILES)]
    return problems + ["%s differs from a fresh derivation" % n
                       for n, data in derive_all().items()
                       if n in names and sat._read(LEAF, n) != data]


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("--check", action="store_true",
                        help="compare a fresh derivation with the committed fixture; exit 1 on drift")
    if parser.parse_args(argv).check:
        problems = check()
        for p in problems:
            print("DRIFT: " + p)
        print("docked pair: %s" % ("OK" if not problems else "%d problem(s)" % len(problems)))
        return 1 if problems else 0
    out = os.path.join(sat.SAVES, LEAF)
    os.makedirs(out, exist_ok=True)
    for name, data in derive_all().items():
        with open(os.path.join(out, name), "wb") as fh:
            fh.write(data)
        print("wrote %s (%d bytes)" % (os.path.join(out, name), len(data)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
