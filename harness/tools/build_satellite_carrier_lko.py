#!/usr/bin/env python3
"""Derive the committed `satellite-carrier-lko` fixture from `gs2-orbital-stack` BY
CONSTRUCTION: the parked Kerbal X stack with four probes on radial decouplers.

WHY THIS FIXTURE EXISTS. GS-2 releases one controllable child; a carrier that lets go of
four satellites with ONE stage press is an ordinary mission no lane flew (todo "Missions
feature completion milestones"). No committed host carries more than one probe on a
decoupler, and building such a craft into orbit costs an ascent the subject does not need.

THE DERIVATION. gs2-orbital-stack's persistent.sfs byte for byte, plus, on the `Kerbal X`
VESSEL (LKO, ~100 km, crewed):
  - twelve PART blocks appended after the last one, so no existing part index moves: four
    satellites round the middle Rockomax32 tank (part index 15), 90 degrees apart, each a
    `radialDecoupler1-2`, an EMPTY `fuelTank` on it and a `probeCoreOcto2.v2` on the tank's
    top node (AIR-3's flown shape). Every block is lifted from a committed save KSP wrote:
    the decoupler and the tank from `eva-construct-pad`'s Kerbal X (its first booster pair),
    the core from `gs1-two-stage-pad`. Changed in a lifted block: the parent / node / symmetry
    indices, the pose, the ids, the staging numbers and the tank's two fuel amounts (0);
  - `stg` 3 -> 4 and the lit Mainsail's `istg` / `sqor` 3 -> 4, so the four decouplers are
    alone in stage 3 and the FIRST stage press fires the four together. The Decoupler.2
    under the pod stays in stage 2 and does not fire.
Nothing else changes: crew, orbit, the asteroid, the pad debris, the inert ParsekScenario.

THE GEOMETRY. The decoupler and the tank keep the pose they have in Kerbal X relative to the
tank that carries them (decoupler 0.8 m below its centre and 1.2 m out, tank 1.989 m out),
turned about the stack's axis by 0 / 90 / 180 / 270 degrees. The core's offset is
build_air_drone_carrier.py's: tank top node 0.981724977 plus the Octo2's half height.

Usage: `python harness/tools/build_satellite_carrier_lko.py` writes the fixture, `--check`
compares a fresh derivation with the committed bytes (run by
`harness/lib/test_satellite_carrier_lko.py`). Stdlib only; ASCII only.
"""
from __future__ import annotations

import argparse
import math
import os
import re
import sys

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SAVES = os.path.join(HARNESS_ROOT, "fixtures", "saves")
SOURCE = "gs2-orbital-stack"
LEAF = "satellite-carrier-lko"
COPIED_FILES = ("persistent.sfs", "persistent.loadmeta")

VESSEL_NAME = "Kerbal X"
CARRIER_TANK_INDEX = 15
MAINSAIL = "liquidEngineMainsail.v2"
SATELLITES = 4
FIRST_STAGE = 3          # the inverse stage the four decouplers fire in
ID_BASE = 1700000000     # cid / uid / persistentId block of the twelve new parts
TANK_TOP = 0.981724977
OCTO_HALF = 0.0610621

DONOR_PAD = ("eva-construct-pad", "Kerbal X")
DONOR_GS1 = ("gs1-two-stage-pad", "GS1 Auto-Chute Booster")
DONOR_CARRIER_TANK, DONOR_DECOUPLER, DONOR_TANK, DONOR_CORE = 16, 18, 19, 3

_PART = re.compile(r"\n\t\t\tPART\n\t\t\t\{\n.*?\n\t\t\t\}(?=\n)", re.S)


def _read(leaf: str, name: str) -> bytes:
    with open(os.path.join(SAVES, leaf, name), "rb") as fh:
        return fh.read()


def _text(leaf: str) -> str:
    return _read(leaf, "persistent.sfs").decode("utf-8").replace("\r\n", "\n")


def vessel_span(sfs: str, name: str):
    m = re.search(r"\n\t\tVESSEL\n\t\t\{\n\t\t\tpid = [^\n]*\n\t\t\tpersistentId = [^\n]*"
                  r"\n\t\t\tname = " + re.escape(name) + r"\n", sfs)
    if m is None:
        raise SystemExit("VESSEL %r not found" % name)
    return m.start(), sfs.index("\n\t\t}\n", m.start()) + 1


def parts_of(vessel: str) -> list:
    return [m.group(0) for m in _PART.finditer(vessel)]


def field(part: str, key: str) -> str:
    return re.search(r"\n\t\t\t\t" + key + r" = ([^\n]*)", part).group(1)


def _set(part: str, key: str, value) -> str:
    out, n = re.subn(r"(\n\t\t\t\t" + key + r" = )[^\n]*", lambda m: m.group(1) + str(value),
                     part, count=1)
    if n != 1:
        raise SystemExit("no %s in a lifted part" % key)
    return out


def _links(part: str, sym: list, srf: str, atts: list) -> str:
    """Replace every sym / srfN / attN line of the block (they sit together, in that order)."""
    part = re.sub(r"\n\t\t\t\t(?:sym|srfN|attN) = [^\n]*", "", part)
    lines = ["sym = %d" % i for i in sym] + ["srfN = " + srf] + ["attN = " + a for a in atts]
    block = "".join("\n\t\t\t\t" + line for line in lines)
    out, n = re.subn(r"(\n\t\t\t\tsameVesselCollision = [^\n]*)",
                     lambda m: m.group(1) + block, part, count=1)
    if n != 1:
        raise SystemExit("no sameVesselCollision in a lifted part")
    return out


def _vec(text: str) -> tuple:
    return tuple(float(v) for v in text.split(","))


def _fmt(values) -> str:
    # 9 significant digits, so the derivation rebuilds byte-identically everywhere.
    return ",".join("%.9g" % (0.0 if abs(v) < 1e-6 else v) for v in values)


def _turn(k: int, v: tuple) -> tuple:
    """v turned about +Y by k quarter turns (KSP's left-handed axes)."""
    c, s = ((1, 0), (0, 1), (-1, 0), (0, -1))[k]
    return (v[0] * c + v[2] * s, v[1], -v[0] * s + v[2] * c)


def _turn_rot(k: int, q: tuple) -> tuple:
    half = k * math.pi / 4.0
    s, w = math.sin(half), math.cos(half)
    x, y, z, r = q
    return (w * x + s * z, w * y + s * r, w * z - s * x, w * r - s * y)


def _add(a: tuple, b: tuple) -> tuple:
    return tuple(x + y for x, y in zip(a, b))


def _sub(a: tuple, b: tuple) -> tuple:
    return tuple(x - y for x, y in zip(a, b))


def satellite_parts(carrier: str) -> list:
    """The twelve appended PART blocks, satellite by satellite: decoupler, tank, core."""
    own = parts_of(carrier)
    base = len(own)
    centre = _vec(field(own[CARRIER_TANK_INDEX], "position"))
    mission_id = field(own[0], "mid")
    launch_id = field(own[0], "launchID")

    def donor(leaf_vessel, index):
        text = _text(leaf_vessel[0])
        s, e = vessel_span(text, leaf_vessel[1])
        return parts_of(text[s:e])[index]

    ref = _vec(field(donor(DONOR_PAD, DONOR_CARRIER_TANK), "position"))
    decoupler, tank = donor(DONOR_PAD, DONOR_DECOUPLER), donor(DONOR_PAD, DONOR_TANK)
    core = donor(DONOR_GS1, DONOR_CORE)
    if (field(decoupler, "name"), field(tank, "name"), field(core, "name")) != (
            "radialDecoupler1-2", "fuelTank", "probeCoreOcto2.v2"):
        raise SystemExit("a donor part moved")
    dec_rel = _sub(_vec(field(decoupler, "position")), ref)
    tank_rel = _sub(_vec(field(tank, "position")), ref)
    core_rel = _add(tank_rel, (0.0, TANK_TOP + OCTO_HALF, 0.0))
    tank_rot = _vec(field(tank, "rotation"))
    # An empty tank: the satellite's body, 0.25 t (AIR-3's shape).
    tank = re.sub(r"(\n\t\t\t\t\tamount = )[^\n]*", r"\g<1>0", tank)

    out = []
    for k in range(SATELLITES):
        first = base + 3 * k
        rows = (
            (decoupler, dec_rel, _vec(field(decoupler, "rotation")), CARRIER_TANK_INDEX,
             "srfAttach, %d" % CARRIER_TANK_INDEX, []),
            (tank, tank_rel, tank_rot, first, "srfAttach, %d" % first,
             ["top, %d" % (first + 2), "bottom, -1"]),
            (core, core_rel, tank_rot, first + 1, ", -1",
             ["bottom, %d" % (first + 1), "top, -1"]),
        )
        for slot, (part, rel, rot, parent, srf, atts) in enumerate(rows):
            ident = ID_BASE + 100 * k + slot
            part = _set(part, "cid", ident + 10)
            part = _set(part, "uid", ident + 20)
            part = _set(part, "mid", mission_id)
            part = _set(part, "persistentId", ident)
            part = _set(part, "launchID", launch_id)
            part = _set(part, "parent", parent)
            part = _set(part, "position", _fmt(_add(centre, _turn(k, rel))))
            part = _set(part, "rotation", _fmt(_turn_rot(k, rot)))
            part = _set(part, "istg", FIRST_STAGE)
            part = _set(part, "dstg", FIRST_STAGE + 1)
            part = _set(part, "sepI", FIRST_STAGE)
            part = _set(part, "sqor", FIRST_STAGE if slot == 0 else -1)
            others = [base + 3 * j + slot for j in range(SATELLITES) if j != k]
            out.append(_links(part, others, srf, atts))
    return out


def derive_persistent_sfs(source: str) -> str:
    start, end = vessel_span(source, VESSEL_NAME)
    vessel = source[start:end]
    own = parts_of(vessel)
    added = "".join(satellite_parts(vessel))
    engine = next(p for p in own if field(p, "name") == MAINSAIL)
    if field(engine, "istg") != str(FIRST_STAGE):
        raise SystemExit("the Mainsail is not in stage %d" % FIRST_STAGE)
    lit = _set(_set(engine, "istg", FIRST_STAGE + 1), "sqor", FIRST_STAGE + 1)
    vessel = vessel.replace(engine, lit, 1)
    vessel, n = re.subn(r"\n\t\t\tstg = 3\n", "\n\t\t\tstg = %d\n" % (FIRST_STAGE + 1), vessel,
                        count=1)
    if n != 1:
        raise SystemExit("stg = 3 not found")
    last = list(_PART.finditer(vessel))[-1].end()
    return source[:start] + vessel[:last] + added + vessel[last:] + source[end:]


def derive_all() -> dict:
    return {
        "persistent.sfs": derive_persistent_sfs(_text(SOURCE)).encode("utf-8"),
        "persistent.loadmeta": _read(SOURCE, "persistent.loadmeta"),
    }


def check() -> list:
    """Differences between a fresh derivation and the committed bytes (empty = OK)."""
    problems = []
    out = os.path.join(SAVES, LEAF)
    for name, data in derive_all().items():
        path = os.path.join(out, name)
        if not os.path.isfile(path):
            problems.append("missing %s" % path)
        elif _read(LEAF, name) != data:
            problems.append("%s differs from a fresh derivation" % path)
    for name in sorted(os.listdir(out)) if os.path.isdir(out) else []:
        if name not in COPIED_FILES:
            problems.append("unexpected file in fixture: %s" % name)
    return problems


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("--check", action="store_true",
                        help="compare a fresh derivation with the committed fixture; exit 1 on drift")
    args = parser.parse_args(argv)
    if args.check:
        problems = check()
        for p in problems:
            print("DRIFT: " + p)
        print("satellite carrier: %s" % ("OK" if not problems else "%d problem(s)" % len(problems)))
        return 1 if problems else 0
    out = os.path.join(SAVES, LEAF)
    os.makedirs(out, exist_ok=True)
    for name, data in derive_all().items():
        with open(os.path.join(out, name), "wb") as fh:
            fh.write(data)
        print("wrote %s (%d bytes)" % (os.path.join(out, name), len(data)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
