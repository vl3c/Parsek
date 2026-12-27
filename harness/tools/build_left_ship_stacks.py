#!/usr/bin/env python3
"""Derive three fixtures from `gs2-orbital-stack` / `mun-escape-probe-stack` BY CONSTRUCTION.

WHY THESE FIXTURES EXIST. Three lanes need the crewed Kerbal X stack (GS-2's host) in a
place no committed save holds and no seam verb can author:

- `minmus-crossing-stack` (SPW-13): the stack on a closed Kerbin orbit that crosses Minmus'
  orbit in nearly its plane, so a stage left there meets Minmus again and again. The
  elements were picked with the mod's own spawn carry
  (`EscapeTrajectoryTerminal.ResolveAtUT`) over 60 starts jittered by 0.5 m/s: 35 Kerbin
  years later every start still had a ship and 54 of 60 had changed sphere 8 times or
  more, the bound the carry once stopped at. The first meeting is 1.8 million s ahead, after
  two laps, so stock's own chain at the commit is the one closed conic.
- `mun-fall-target-stack` (ASR-12): `mun-escape-probe-stack` with the save's asteroid moved
  onto a closed Mun orbit that hits the Mun. The seam verb PlaceBeside puts the ship beside
  it, which is the only way to move a ship onto an impact path in the same flight visit.
- `root-autostrut-stack` (DKN-12): the stack with `autostrutMode = Heaviest` on its root part
  (the command pod), and the asteroid moved 1 km behind it on the same orbit, so a flight
  focused there after a rewind sees the replay from close by.

THE DERIVATION changes only the lines named above: a vessel's `sit`, `alt`, `hgt` and
ORBIT block, and the root PART's `autostrutMode`. Everything else is the source's bytes.
`persistent.loadmeta` is copied unchanged; `Ships/` and `AddOns/` are not copied (the lanes
launch nothing).

Run `python harness/tools/build_left_ship_stacks.py` to (re)write the fixtures, `--check` to
compare; `harness/lib/test_left_ship_stacks.py` runs the check and re-derives the numbers
the three lanes wait on.
"""
from __future__ import annotations

import argparse
import math
import os
import re
import sys

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SAVES_DIR = os.path.join(HARNESS_ROOT, "fixtures", "saves")
COPIED_FILES = ("persistent.sfs", "persistent.loadmeta")

SHIP = "Kerbal X"
ROCK = "Ast. VPA-167"
ROOT_PART_PID = "57152010"

KERBIN_RADIUS = 600000.0
MUN_RADIUS = 200000.0
KERBIN_REF = 1
MUN_REF = 2

# SMA, ECC, INC, LPE, LAN, MNA at the save's UT.
MINMUS_CROSSING = (38132405.6068586, 0.367936472807326, 6.46942699326641,
                   128.273329477884, 68.1402577292827, 2.48287705568296)

# Mun impact ellipse of the rock: it starts at apoapsis, 200 km up, periapsis 150 km under
# the surface.
FALL_APOAPSIS_RADIUS = 400000.0
FALL_PERIAPSIS_RADIUS = 50000.0

ROCK_TRAIL_METERS = 1000.0

SOURCES = {
    "minmus-crossing-stack": "gs2-orbital-stack",
    "mun-fall-target-stack": "mun-escape-probe-stack",
    "root-autostrut-stack": "gs2-orbital-stack",
}


def fall_elements():
    sma = (FALL_APOAPSIS_RADIUS + FALL_PERIAPSIS_RADIUS) / 2.0
    ecc = (FALL_APOAPSIS_RADIUS - FALL_PERIAPSIS_RADIUS) / (2.0 * sma)
    return (sma, ecc, 0.0, 0.0, 0.0, math.pi)


def radius_at(sma: float, ecc: float, mna: float) -> float:
    e = mna
    for _ in range(100):
        e -= (e - ecc * math.sin(e) - mna) / (1.0 - ecc * math.cos(e))
    return sma * (1.0 - ecc * math.cos(e))


def _read(path: str) -> bytes:
    with open(path, "rb") as fh:
        return fh.read()


def vessel_span(sfs: str, name: str):
    m = re.search(r"\n\t\tVESSEL\n\t\t\{\n\t\t\tpid = [^\n]*\n\t\t\tpersistentId = [^\n]*\n\t\t\tname = "
                  + re.escape(name) + r"\n", sfs)
    if m is None:
        raise SystemExit("VESSEL %r not found" % name)
    start = m.start()
    return start, sfs.index("\n\t\t}\n", start) + len("\n\t\t}\n")


def _replace_one(text: str, pattern: str, replacement: str) -> str:
    out, n = re.subn(pattern, lambda _m: replacement, text, count=1)
    if n != 1:
        raise SystemExit("pattern not found exactly once: %s" % pattern)
    return out


def _fmt(value: float) -> str:
    # 12 significant digits, the build_mun_escape_probe_stack convention, so the
    # derivation rebuilds byte-identically on every platform.
    return repr(float("%.12g" % float(value)))


def save_ut(sfs: str) -> str:
    return re.search(r"\n\t\tUT = ([^\n]+)\n", sfs).group(1)


def orbit_values(sfs: str, name: str) -> dict:
    start, end = vessel_span(sfs, name)
    block = re.search(r"\n\t\t\tORBIT\n\t\t\t\{\n((?:\t\t\t\t[^\n]*\n)*)\t\t\t\}\n",
                      sfs[start:end]).group(1)
    return dict(re.findall(r"\t\t\t\t(\w+) = ([^\n]*)\n", block))


def _move(sfs: str, name: str, elements, ref: int, body_radius: float, sit: str) -> str:
    """The save with one vessel put on `elements` at the save's own UT."""
    start, end = vessel_span(sfs, name)
    vessel = sfs[start:end]
    sma, ecc, inc, lpe, lan, mna = elements
    vessel = _replace_one(vessel, r"\n\t\t\tsit = [^\n]*\n", "\n\t\t\tsit = %s\n" % sit)
    vessel = _replace_one(vessel, r"\n\t\t\talt = [^\n]*\n", "\n\t\t\talt = %s\n"
                          % _fmt(radius_at(float(sma), float(ecc), float(mna)) - body_radius))
    vessel = _replace_one(vessel, r"\n\t\t\thgt = [^\n]*\n", "\n\t\t\thgt = -1\n")
    lines = "".join("\t\t\t\t%s = %s\n" % (k, v) for k, v in (
        ("SMA", _fmt(sma)), ("ECC", _fmt(ecc)), ("INC", _fmt(inc)), ("LPE", _fmt(lpe)),
        ("LAN", _fmt(lan)), ("MNA", _fmt(mna)), ("EPH", save_ut(sfs)), ("REF", str(ref))))
    vessel = _replace_one(vessel, r"\n\t\t\tORBIT\n\t\t\t\{\n(?:\t\t\t\t[^\n]*\n)*\t\t\t\}\n",
                          "\n\t\t\tORBIT\n\t\t\t{\n" + lines + "\t\t\t}\n")
    return sfs[:start] + vessel + sfs[end:]


def _strut_root(sfs: str) -> str:
    start, end = vessel_span(sfs, SHIP)
    vessel = sfs[start:end]
    part = vessel.index("\n\t\t\t\tpersistentId = %s\n" % ROOT_PART_PID)
    head, tail = vessel[:part], vessel[part:]
    if "\n\t\t\tPART\n" in head[head.index("\n\t\t\tPART\n") + 1:]:
        raise SystemExit("part %s is not the first (root) part" % ROOT_PART_PID)
    tail = _replace_one(tail, r"\n\t\t\t\tautostrutMode = Off\n",
                        "\n\t\t\t\tautostrutMode = Heaviest\n")
    return sfs[:start] + head + tail + sfs[end:]


def derive_persistent_sfs(leaf: str, source: str) -> str:
    if leaf == "minmus-crossing-stack":
        return _move(source, SHIP, MINMUS_CROSSING, KERBIN_REF, KERBIN_RADIUS, "ORBITING")
    if leaf == "mun-fall-target-stack":
        return _move(source, ROCK, fall_elements(), MUN_REF, MUN_RADIUS, "SUB_ORBITAL")
    ship = orbit_values(source, SHIP)
    elements = [float(ship[k]) for k in ("SMA", "ECC", "INC", "LPE", "LAN", "MNA")]
    elements[5] -= ROCK_TRAIL_METERS / elements[0]
    return _strut_root(_move(source, ROCK, elements, KERBIN_REF, KERBIN_RADIUS, "ORBITING"))


def derive_all(leaf: str) -> dict:
    source_dir = os.path.join(SAVES_DIR, SOURCES[leaf])
    files = {name: _read(os.path.join(source_dir, name)) for name in COPIED_FILES}
    files["persistent.sfs"] = derive_persistent_sfs(
        leaf, files["persistent.sfs"].decode("utf-8")).encode("utf-8")
    return files


def check() -> list:
    """Differences between a fresh derivation and the committed bytes (empty = OK)."""
    problems = []
    for leaf in sorted(SOURCES):
        out = os.path.join(SAVES_DIR, leaf)
        for name, data in derive_all(leaf).items():
            path = os.path.join(out, name)
            if not os.path.isfile(path):
                problems.append("missing %s" % path)
            elif _read(path) != data:
                problems.append("%s differs from a fresh derivation" % path)
        for name in sorted(os.listdir(out)) if os.path.isdir(out) else []:
            if name not in COPIED_FILES:
                problems.append("unexpected file in fixture %s: %s" % (leaf, name))
    return problems


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("--check", action="store_true",
                        help="re-derive and compare against the committed fixtures; exit 1 on drift")
    args = parser.parse_args(argv)
    if args.check:
        problems = check()
        for p in problems:
            print("DRIFT: " + p)
        print("left ship stacks: %s" % ("OK" if not problems else "%d problem(s)" % len(problems)))
        return 1 if problems else 0
    for leaf in sorted(SOURCES):
        out = os.path.join(SAVES_DIR, leaf)
        os.makedirs(out, exist_ok=True)
        for name, data in derive_all(leaf).items():
            with open(os.path.join(out, name), "wb") as fh:
                fh.write(data)
            print("wrote %s (%d bytes)" % (os.path.join(out, name), len(data)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
