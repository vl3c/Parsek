#!/usr/bin/env python3
"""Build two one-lane crafts of `cs-career-mun4`, BY CONSTRUCTION from
`build_cs_flea_probe_craft.py`'s own derivation (its docstring holds the geometry, the copied
tails and the zero-force decoupler; all of it applies here unchanged).

    CS Flea Two Pods      KD-2: the Jumping Flea plus a stand whose top is a SECOND Mk1 pod
                          instead of the Stayputnik. Stock seats a crew in the first
                          one only (KerbalRoster.DefaultCrewForVessel stops after the first
                          control part), so the lane seats the second kerbal with the crew
                          dialog; the pad decouple then leaves two ships with one kerbal each.
    CS Flea Probe Antenna CS-8: the CS Flea Probe with the Communotron 16-S of
                          `CS Flea Antenna.craft` on the booster, so the landed Flea can
                          TRANSMIT (the pod's own antenna is internal and cannot).

COPIED: the second pod's tail is the Flea's own Mk1 pod tail (a craft file
holds no crew); its bottom node offset is the one the Flea's file carries (attN bottom
-0.4050379). The antenna's tail is `build_cs_flea_antenna_craft.TAILS["SurfAntenna"]`, its
radius and height that builder's own, at azimuth 30 (60 degrees from the fins at 90 and 330,
opposite the stand at 270).

FRESH persistentIds (the craft-baked persistentId trap, .claude/CLAUDE.md): headers 3615190000
and 3615200000, parts from the next number in file order.

THE NUMBERS: Two Pods 11 parts, Probe Antenna 12 (the level-0 VAB allows 30). Not flown. What a
live run can falsify: the Two Pods stand is about 1.4 t on a 1.25 m tank, taller than the probe
stand, and must stay upright on the pad when the joint goes.

Usage:
    python harness/tools/build_cs_flea_stand_crafts.py --check
    python harness/tools/build_cs_flea_stand_crafts.py --write

Stdlib only; ASCII only.
"""

from __future__ import annotations

import argparse
import importlib.util
import math
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, os.pardir, os.pardir))
VAB = os.path.join(ROOT, "harness", "fixtures", "saves", "cs-career-mun4", "Ships", "VAB")

TWO_PODS = "CS Flea Two Pods"
PROBE_ANTENNA = "CS Flea Probe Antenna"
HEADER_PIDS = {TWO_PODS: 3615190000, PROBE_ANTENNA: 3615200000}
UIDS = {TWO_PODS: (4261190001, 4261190002, 4261190003),
        PROBE_ANTENNA: (4261200001, 4261200002, 4261200003)}
ANTENNA_UID = 4261200004
ANTENNA_AZIMUTH = 30.0
POD_BOTTOM_NODE = -0.4050379
DESCRIPTIONS = {
    TWO_PODS: "KD-2 craft (two kerbals die at different moments): the stock Jumping Flea plus "
              "a stand on the booster's side, a TT-38K radial decoupler holding an FL-T100 "
              "with a second Mk1 pod on top.",
    PROBE_ANTENNA: "CS-8 craft (science sent after a long rest): the CS Flea Probe with a "
                   "Communotron 16-S on the booster.",
}


def _load(name):
    path = os.path.join(HERE, name + ".py")
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def out_path(ship):
    return os.path.join(VAB, ship + ".craft")


def _tail(block):
    """A PART block's tail as `render` wants it: from EVENTS up to the closing brace."""
    body = block.rstrip("\n")
    if not body.endswith("\n}"):
        raise ValueError("PART block does not close where expected")
    return body[body.index("\n\tEVENTS\n") + 1:-2]


def build(ship):
    b = _load("build_cs_flea_probe_craft")
    with open(b.BASE, encoding="utf-8", newline="") as fh:
        base = fh.read().replace("\r\n", "\n")
    header, blocks = b._split_parts(base)
    for key, value in (("ship", ship),
                       ("description", DESCRIPTIONS[ship] + " Built by construction by "
                        "harness/tools/build_cs_flea_stand_crafts.py."),
                       ("persistentId", "%d" % HEADER_PIDS[ship])):
        header = re.sub(r"^%s = .*$" % key, "%s = %s" % (key, value), header, count=1, flags=re.M)
    index = {b._scalar(blk, "part"): i for i, blk in enumerate(blocks)}
    host_i = index[b.HOST]
    host_pos = tuple(float(c) for c in b._scalar(blocks[host_i], "pos").split(","))
    fin_band = {b._scalar(blk, "attPos0").split(",")[1] for blk in blocks
                if b._scalar(blk, "part").startswith(b.FIN_PREFIX)}
    if len(fin_band) != 1:
        raise ValueError("base fins are not on one band: %r" % sorted(fin_band))
    added = b.layout(host_pos, float(fin_band.pop()), uids=UIDS[ship])
    links = ["%s_%d" % (added[0]["name"], added[0]["uid"])]
    if ship == TWO_PODS:
        pod_block = next(blk for blk in blocks if b._scalar(blk, "part").startswith("mk1pod.v2_"))
        _, tank, top = added
        token = "mk1pod.v2_%d" % top["uid"]
        dy = b.T100_HALF - POD_BOTTOM_NODE
        tank["links"] = [token]
        tank["attn"] = [("top", token, b.T100_HALF)]
        top.update(name="mk1pod.v2", tail=_tail(pod_block), att_pos0=(0.0, dy, 0.0),
                   pos=(tank["pos"][0], tank["pos"][1] + dy, tank["pos"][2]),
                   attn=[("bottom", "%s_%d" % (tank["name"], tank["uid"]), POD_BOTTOM_NODE)])
    else:
        a = _load("build_cs_flea_antenna_craft")
        dy = next(row[2] for row in a.RADIAL if row[0] == "SurfAntenna")
        rad = math.radians(ANTENNA_AZIMUTH)
        rel = (a.RADIAL_RADIUS * math.cos(rad), dy, a.RADIAL_RADIUS * math.sin(rad))
        rot = b._quat_y(90.0 - ANTENNA_AZIMUTH)
        added.append(dict(name="SurfAntenna", uid=ANTENNA_UID,
                          pos=tuple(h + r for h, r in zip(host_pos, rel)), att_pos0=rel,
                          rot=rot, att_rot0=rot, istg=-1, dstg=0, sidx=-1, sqor=-1, sep=-1,
                          attm=1, links=[], attn=[], srfn=b.HOST, tail=a.TAILS["SurfAntenna"]))
        links.append("SurfAntenna_%d" % ANTENNA_UID)
    for token in links:
        blocks[host_i] = b._with_link(blocks[host_i], token)
    m = re.search(r"^size = ([^,\n]+),([^,\n]+),([^,\n]+)$", header, flags=re.M)
    size_z = float(m.group(3)) / 2.0 + b.DECOUPLER_RADIUS + b.CHILD_OFFSET + 0.625
    header = header.replace(m.group(0), "size = %s,%s,%s" % (m.group(1), m.group(2),
                                                             b._fmt(size_z)))
    pid = HEADER_PIDS[ship] + 1
    out = []
    for blk in blocks:
        out.append(re.sub(r"^(\tpersistentId = ).*$", lambda mm: mm.group(1) + str(pid), blk,
                          count=1, flags=re.M))
        pid += 1
    for part in added:
        out.append(b.render(part, pid))
        pid += 1
    return header + "".join(out)


def check():
    """[] when both committed crafts are byte-identical to a fresh derivation."""
    problems = []
    for ship in (TWO_PODS, PROBE_ANTENNA):
        if not os.path.exists(out_path(ship)):
            problems.append("MISSING %s - run --write" % out_path(ship))
            continue
        with open(out_path(ship), encoding="utf-8", newline="") as fh:
            if fh.read() != build(ship):
                problems.append("DRIFT: %s differs from the derivation" % out_path(ship))
    return problems


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--write", action="store_true")
    a = ap.parse_args(argv)
    if a.write:
        for ship in (TWO_PODS, PROBE_ANTENNA):
            text = build(ship)
            with open(out_path(ship), "w", encoding="utf-8", newline="\n") as fh:
                fh.write(text)
            print("wrote %s (%d lines)" % (out_path(ship), text.count("\n")))
        return 0
    problems = check()
    print("\n".join(problems) or "OK committed crafts match the derivation")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
