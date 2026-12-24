#!/usr/bin/env python3
"""The types that sit in a dependency cycle, one line each, in knot_types.txt.

`test_archview.RealTreeSmokeTests` compares the file with the tree, so a type that joins a
cycle, leaves one, or moves to the other side of a cut reds by name. The file holds names and
no totals: two branches that each add a type write different lines and merge.

A line is `<type>  <place>`, sorted by type. In the largest knot the place is the cut that
frees the type, of the first four cuts `archview.greedy_sink_cuts` finds (`cut 1` to `cut 4`,
or `core` for one that none of them frees). In a smaller knot it is `with <type>`, the first
name of that knot.

    python3 scripts/arch/knot_types.py            what differs from the tree
    python3 scripts/arch/knot_types.py --write    write the file from the tree
"""

import sys
from pathlib import Path

import archview

PINS = Path(__file__).resolve().parent / "knot_types.txt"
PINNED_CUTS = 4


def places(model):
    """Return {type: place} for every type that sits in a knot."""
    members = {}
    for entry in model["types"]:
        if entry["knot"] is not None:
            members.setdefault(entry["knot"], []).append(entry["name"])
    found = {}
    for index, names in members.items():
        if index != 1:
            found.update({name: "with %s" % min(names) for name in names})
            continue
        inside = set(names)
        edges = {
            (entry["name"], target)
            for entry in model["types"]
            if entry["name"] in inside
            for target in entry["referencesTo"]
            if target in inside and target != entry["name"]
        }
        left = inside
        for cut in model["knots"][0]["cuts"][:PINNED_CUTS]:
            edges -= {(cut["sink"], target) for target in cut["droppedReferences"]}
            rest = set(max(archview.sccs(sorted(inside), edges), key=lambda part: (len(part), sorted(part)[0])))
            found.update({name: "cut %d" % cut["step"] for name in left - rest})
            left = rest
        found.update({name: "core" for name in left})
    return found


def render(found):
    width = max((len(name) for name in found), default=0) + 2
    return "".join("%s%s\n" % (name.ljust(width), found[name]) for name in sorted(found))


def read(path=PINS):
    pinned = {}
    for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        name, _, place = line.partition(" ")
        if not name or not place.strip() or name in pinned:
            raise ValueError("%s:%d: expected `<type>  <place>`, once per type: %r" % (path.name, number, line))
        pinned[name] = place.strip()
    return pinned


def problems(found, pinned):
    lines = ["joins a dependency cycle: %s (%s)" % (n, found[n]) for n in sorted(set(found) - set(pinned))]
    lines += ["is in no dependency cycle any more: %s" % n for n in sorted(set(pinned) - set(found))]
    lines += [
        "%s moved: %s, now %s" % (n, pinned[n], found[n])
        for n in sorted(set(found) & set(pinned))
        if found[n] != pinned[n]
    ]
    return lines


def main(argv):
    rules, tooling, _forbidden, _allowed = archview.load_rules(archview.DEFAULT_MODULES)
    source = Path(__file__).resolve().parents[2] / "Source" / "Parsek"
    found = places(archview.build_model(source, rules, tooling, measure_sizes=False))
    if "--write" in argv:
        PINS.write_text(render(found), encoding="utf-8", newline="\n")
        return 0
    lines = problems(found, read())
    print("\n".join(lines) or "knot_types.txt matches the tree")
    return 1 if lines else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
