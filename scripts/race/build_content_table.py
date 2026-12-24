#!/usr/bin/env python3
"""Build a race content table from three dumps of real KSP installs (multiplayer R1-19).

  python scripts/race/build_content_table.py --id race-content-1 \\
      --stock A.cfg --restock B.cfg --restock-plus C.cfg

A dump is the `race-content-dump.cfg` that the in-game test RaceDevTests.DumpRaceContent writes
(lane RACE-22). The three installs are the stock game with both expansions, the same with ReStock,
and the same with ReStock and ReStock+. The steps on the PC are in
docs/dev/plans/multiplayer/r1-mode-and-setup.md, R1-19, "Making the table".

It writes the table to Source/Parsek/RaceCore/ContentTables/<id>.cfg, which the build embeds, and
the three dumps to Source/Parsek.Tests/Fixtures/RaceContent/<id>/, which the tests read. It
computes no value: the hashes were made in the game by GameplayFingerprint.cs.

It refuses, naming each cause, a dump that is not what its option says, a changed tech tree, a mod
that is not on its list, dumps that disagree about the tree, the resources, the physics settings or the planets, and an id whose table exists: a table
is frozen once a game can name it, so new values are a new id. Stdlib only.
"""

import argparse
import os
import re
import sys

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
TABLES = os.path.join(ROOT, "Source", "Parsek", "RaceCore", "ContentTables")
DUMPS = os.path.join(ROOT, "Source", "Parsek.Tests", "Fixtures", "RaceContent")

FORMAT = "3"
ID_RE = re.compile(r"^race-content-[1-9][0-9]*$")
SOURCES = ("stock", "restock", "restock-plus")
# What each install adds to the stock game.
ADDS = {"stock": set(), "restock": {"ReStock"}, "restock-plus": {"ReStock", "ReStockPlus"}}
# The stock game, and the harness's own stack (profile stock-tree), which changes no value of a part.
STOCK_FOLDERS = {"Squad", "SquadExpansion"}
STACK_FOLDERS = {"000_ClickThroughBlocker", "000_Harmony", "001_ToolbarControl", "CommunityDeltaVMaps",
                 "KSPCommunityFixes", "MechJeb2", "Parsek", "kRPC"}
TREE_MODS = {"CommunityTechTree", "ProbesBeforeCrew"}
# The url a part was loaded from says its set. ReStock's own folder has none: it adds no part.
SETS = (("Squad/", "base"), ("SquadExpansion/MakingHistory/", "making-history"),
        ("SquadExpansion/Serenity/", "breaking-ground"), ("ReStockPlus/", "restock-plus"))
SET_ORDER = [name for _prefix, name in SETS]
TREE_KEYS = ("node", "upgrade", "experiment", "body", "resource", "physics", "world")
PART_KEYS = ("value", "module", "moduleValue", "variant", "variantValue")
# Every line the dump tool writes. The dumps are committed to a public repository, so a line of
# another kind is refused, not copied.
KNOWN_KEYS = {"dumpFormat", "folder", "trees", "stockNode", "part"} | set(TREE_KEYS) | set(PART_KEYS)


class Refused(Exception):
    """Every cause found, one per line."""


class Part:
    def __init__(self, name, url, node, entry_cost, values):
        self.name, self.url, self.node, self.entry_cost, self.values = name, url, node, entry_cost, values
        self.modules, self.variants = [], []

    def version(self):
        return (self.node, self.entry_cost, self.values, ",".join(self.modules), tuple(sorted(self.variants)))


class Dump:
    def __init__(self, text):
        self.text = text.replace("\r\n", "\n")
        self.rows = {}
        self.parts = []
        for number, line in enumerate(self.text.split("\n")[:-1], 1):
            key, equals, value = line.partition(" = ")
            if not equals:
                raise Refused("line %d is no dump line: %r" % (number, line))
            if key == "part":
                cells = value.split("|")
                if len(cells) != 5:
                    raise Refused("line %d: a part has 5 cells, not %d" % (number, len(cells)))
                self.parts.append(Part(*cells))
            elif key in PART_KEYS:
                if not self.parts:
                    raise Refused("line %d: %s before any part" % (number, key))
                if key == "module":
                    self.parts[-1].modules.append(value)
                # Five ReStock+ tubes list one variant twice with the same values. That is one variant.
                elif key == "variant" and value not in self.parts[-1].variants:
                    self.parts[-1].variants.append(value)
            else:
                self.rows.setdefault(key, []).append(value)
        if not self.text.endswith("\n"):
            raise Refused("the last line has no end: the dump was cut")

    def get(self, key):
        return self.rows.get(key, [])


def set_of(part):
    """The part's set, None for a part of the harness's stack, Refused for any other."""
    top = part.url.split("/")[0]
    for prefix, name in SETS:
        if part.url.startswith(prefix):
            # A kerbal outside is everyone's, whatever suit he wears.
            return "base" if part.name.startswith("kerbalEVA") else name
    if top in STACK_FOLDERS:
        return None
    raise Refused("part %s from %r belongs to no part set" % (part.name, part.url))


def few(names):
    names = sorted(names)
    return ", ".join(names[:5]) + (" and %d more" % (len(names) - 5) if len(names) > 5 else "")


def check_dump(source, dump):
    """The causes to refuse this dump as the install `source`."""
    bad = []
    if dump.get("dumpFormat") != [FORMAT]:
        return ["dumpFormat is %s, this script reads %s" % (dump.get("dumpFormat"), FORMAT)]
    folders = set(dump.get("folder"))
    if folders & TREE_MODS:
        bad.append("a mod that changes the tech tree is installed: " + few(folders & TREE_MODS))
    foreign = folders - STOCK_FOLDERS - STACK_FOLDERS - TREE_MODS - ADDS["restock-plus"]
    if foreign:
        bad.append("folders this script does not know in GameData: " + few(foreign))
    missing = (STOCK_FOLDERS | ADDS[source]) - folders
    if missing:
        bad.append("GameData lacks " + few(missing))
    extra = (folders & ADDS["restock-plus"]) - ADDS[source]
    if extra:
        bad.append("GameData also has %s: this is another install's dump" % few(extra))
    if dump.get("trees") != ["1"]:
        bad.append("the game holds %s tech trees, not one" % (dump.get("trees") or ["no"])[0])
    here, stock = set(dump.get("node")), set(dump.get("stockNode"))
    if not stock or here != stock:
        bad.append("the game's tech tree is not the stock file's: " + few(line.split("|")[0] for line in here ^ stock))
    unknown = set(dump.rows) - KNOWN_KEYS
    if unknown:
        bad.append("lines the dump tool does not write: " + few(unknown))
    for key in TREE_KEYS:
        names = [line.split("|")[0] for line in dump.get(key)]
        # The stock game has every kind but part upgrades of its own.
        if not names and key != "upgrade":
            bad.append("no %s line" % key)
        twice = {n for n in names if names.count(n) > 1}
        if twice:
            bad.append("%s twice: %s" % (key, few(twice)))
    apart = {line.split("|")[0] for line in dump.get("body")} ^ {line.split("|")[0] for line in dump.get("world")}
    if apart:
        bad.append("not both a body and a world line for " + few(apart))
    names = [p.name for p in dump.parts]
    twice = {n for n in names if names.count(n) > 1}
    if twice:
        bad.append("parts twice: " + few(twice))
    if any("_" in n for n in names):
        bad.append("part names not as the game writes them (an underscore): " + few(n for n in names if "_" in n))
    found = set()
    for part in dump.parts:
        try:
            found.add(set_of(part))
        except Refused as why:
            bad.append(str(why))
        if len({v.split("|")[0] for v in part.variants}) != len(part.variants):
            bad.append("part %s has two variants of one name with different values" % part.name)
    wanted = [s for s in SET_ORDER if s != "restock-plus" or source == "restock-plus"]
    lacking = [s for s in wanted if s not in found]
    if lacking:
        bad.append("no part of " + few(lacking))
    return bad


def build(table_id, dumps):
    """The table's text from {source: Dump}. Raises Refused."""
    bad = [] if ID_RE.match(table_id) else ["%r is no table id (race-content-<number>)" % table_id]
    for source in SOURCES:
        bad += ["%s: %s" % (source, why) for why in check_dump(source, dumps[source])]
    first = dumps[SOURCES[0]]
    for source in SOURCES[1:]:
        for key in TREE_KEYS:
            differs = set(first.get(key)) ^ set(dumps[source].get(key))
            if differs:
                bad.append("%s: %s lines differ from the stock install's: %s"
                           % (source, key, few({line.split("|")[0] for line in differs})))
    parts = {}
    if not bad:
        for source in SOURCES:
            for part in dumps[source].parts:
                part_set = set_of(part)
                if part_set is None:
                    continue
                known_set, versions = parts.setdefault(part.name, (part_set, []))
                if known_set != part_set:
                    bad.append("%s: part %s is of %s here and of %s before" % (source, part.name, part_set, known_set))
                for version, sources in versions:
                    if version == part.version():
                        sources.append(source)
                        break
                else:
                    versions.append((part.version(), [source]))
    if bad:
        raise Refused("\n".join(bad))

    out = ["id = " + table_id]
    for key in TREE_KEYS:
        out += ["%s = %s" % (key, line) for line in sorted(first.get(key))]
    for name in sorted(parts, key=lambda n: (SET_ORDER.index(parts[n][0]), n)):
        part_set, versions = parts[name]
        out.append("part = %s|%s" % (name, part_set))
        for (node, entry_cost, values, modules, variants), sources in versions:
            out.append("values = " + "|".join((",".join(sources), node, entry_cost, values, modules)))
            out += ["variant = " + v for v in variants]
    return "\n".join(out) + "\n"


def summary(table_id, text, dumps):
    lines = [line for line in text.split("\n") if line]
    parts = [line.split(" = ")[1].split("|") for line in lines if line.startswith("part = ")]
    nodes = {line.split(" = ")[1].split("|")[0] for line in lines if line.startswith("node = ")}
    out = ["%s: %d nodes, %d resources, %d parts (%s), %d versions" % (
        table_id, len(nodes), sum(line.startswith("resource = ") for line in lines), len(parts), ", ".join("%s %d" % (s, sum(p[1] == s for p in parts)) for s in SET_ORDER),
        sum(line.startswith("values = ") for line in lines))]
    first = {key: dict(line.split("|", 1) for line in dumps[SOURCES[0]].get(key)) for key in ("physics", "world")}
    out.append("%d physics lines, %d world lines, DragMultiplier %s, Kerbin %s" % (
        len(first["physics"]), len(first["world"]), first["physics"].get("DragMultiplier"),
        first["world"].get("Kerbin", "").split("|")[0]))
    names = {source: {p.name: p for p in dumps[source].parts} for source in SOURCES}
    for source in SOURCES[1:]:
        changed = [n for n, p in names["stock"].items() if n in names[source] and names[source][n].version() != p.version()]
        gone = set(names["stock"]) - set(names[source])
        out.append("%s has its own version of %d stock parts%s" % (
            source, len(changed), "; without: " + few(gone) if gone else ""))
    no_node = {n for n, p in names["restock-plus"].items() if set_of(p) and p.node not in nodes}
    out.append("parts no tech node unlocks: %d%s" % (len(no_node), " (%s)" % few(no_node) if no_node else ""))
    return out


def read_dump(path):
    with open(path, encoding="utf-8", newline="") as f:
        return Dump(f.read())


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--id", required=True)
    for source in SOURCES:
        ap.add_argument("--" + source, required=True, metavar="DUMP")
    ap.add_argument("--tables-dir", default=TABLES)
    ap.add_argument("--dumps-dir", default=DUMPS)
    a = ap.parse_args(argv)
    try:
        dumps = {}
        for source in SOURCES:
            try:
                dumps[source] = read_dump(getattr(a, source.replace("-", "_")))
            except (OSError, UnicodeDecodeError, Refused) as why:
                raise Refused("%s: %s" % (source, why))
        text = build(a.id, dumps)
        table = os.path.join(a.tables_dir, a.id + ".cfg")
        if os.path.exists(table):
            raise Refused("%s exists. A game may name it already, so new values need the next id. Delete the file "
                          "first only if no build with it has left this PC." % table)
    except Refused as why:
        print("REFUSED, nothing written:\n" + str(why))
        return 1
    folder = os.path.join(a.dumps_dir, a.id)
    os.makedirs(folder, exist_ok=True)
    os.makedirs(a.tables_dir, exist_ok=True)
    written = [(os.path.join(folder, source + ".dump.cfg"), dumps[source].text) for source in SOURCES] + [(table, text)]
    for path, content in written:
        with open(path, "w", encoding="utf-8", newline="\n") as f:
            f.write(content)
        print("wrote " + path)
    print("\n".join(summary(a.id, text, dumps)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
