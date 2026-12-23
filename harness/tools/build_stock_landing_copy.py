#!/usr/bin/env python3
"""Write a committed STOCK copy of one mission tree of an operator-local save.

W1 landings build plan, step F1: the owner's Steam landings ("Eve 3 - PL", "Duna 3 -
PL") become operator-local test saves (`stage_local_fixture.py`, never committed) plus
committed stock-part copies built by this tool:

    python harness/tools/stage_local_fixture.py --from "<Steam KSP>/saves/<save>" \\
        --as eve3-pl --no-quicksaves
    python harness/tools/build_stock_landing_copy.py --from eve3-pl \\
        --mission "Eve 3 - PL" --as eve3-landing-stock
    python harness/tools/build_stock_landing_copy.py --as eve3-landing-stock --check

`--from` is a leaf under `fixtures/local-saves/` (or a path to a save directory). The
copy is the template's `persistent.sfs` (default `fixtures/saves/fresh-sandbox`, the
vessel-less stock template the derived fixtures start from) with a ParsekScenario node
holding only the selected tree, its MISSION row and the supersede rows / folders that
name it, plus the tree's `.prec` / `_vessel.craft` / `_ghost.craft` sidecars. Nothing
else of the source save is read beyond `persistent.sfs` and those sidecars:
`Parsek/GameState/`, rewind points, quicksaves and logs stay on the PC. Each `.prec`
carries its `.prec.txt` readable mirror, with the same mappings applied.

Every refusal, and every edit the copy makes, is documented in `harness/lib/
stocklandingcopy.py`. In short it refuses non-stock parts with no `--map-part OLD=NEW`,
crew the template roster lacks with no `--map-crew OLD=NEW`, non-stock bodies, a
`.prec` string or a tree / mission value it cannot classify (pass `--keep-string TEXT`
for free text the operator has read and accepts, such as a flag plaque or a vessel
name), links into other trees, unresolvable
sidecars and a template that carries a vessel; it drops non-stock MODULE and vessel
module nodes and asserts afterwards (`--check` re-runs the same assertions) that no
non-stock part, module or crew name and no unclassified tree / mission value is left.

The stock part list is `docs/dev/research/stock-tech-tree-part-unlocks.md` (generated
by `list_tech_unlocks.py` from the Squad and SquadExpansion part configs); `--gamedata
<KSP>/GameData` reads the configs of an install directly instead.

The output is a new directory under `fixtures/saves/`; committing it also needs the
fixture-set pin in `harness/lib/test_saveparse.py` (EXPECTED_SCENARIO_PRESENCE /
RECORDED_FIXTURES) and a `fixtures/saves/README.md` entry.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import os
import shutil
import sys
from typing import Dict, List, Optional, Sequence

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS = os.path.dirname(_HERE)
_REPO = os.path.dirname(_HARNESS)
for _p in (os.path.join(_HARNESS, "lib"), _HERE):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import stocklandingcopy as slc  # noqa: E402

SAVES_DIR = os.path.join(_HARNESS, "fixtures", "saves")
LOCAL_SAVES_DIR = os.path.join(_HARNESS, "fixtures", "local-saves")
DEFAULT_TEMPLATE = "fresh-sandbox"
# "Ships": a craft committed with the template is a lane's own, not part of an empty game.
_TEMPLATE_SKIP_TOP = ("persistent.sfs", "persistent.loadmeta", "Parsek", "analysis", "Ships")


def _read(path: str) -> bytes:
    with open(path, "rb") as fh:
        return fh.read()


def _pairs(values: Sequence[str], flag: str) -> Dict[str, str]:
    out: Dict[str, str] = {}
    for raw in values or ():
        if "=" not in raw:
            raise SystemExit("%s expects OLD=NEW, got %r" % (flag, raw))
        old, new = raw.split("=", 1)
        out[old] = new
    return out


def stock_parts(gamedata: Optional[str]) -> frozenset:
    if gamedata:
        import list_tech_unlocks  # noqa: E402
        return frozenset(p["name"] for p in list_tech_unlocks.collect_parts(gamedata))
    with open(os.path.join(_REPO, slc.STOCK_PART_DOC_REL), "r", encoding="utf-8") as fh:
        return slc.parse_stock_part_doc(fh.read())


def resolve_source(value: str) -> str:
    leaf = os.path.join(LOCAL_SAVES_DIR, value)
    if os.path.isfile(os.path.join(leaf, "persistent.sfs")):
        return leaf
    if os.path.isfile(os.path.join(value, "persistent.sfs")):
        return os.path.abspath(value)
    raise SystemExit("--from %r: no persistent.sfs under fixtures/local-saves/%s or at "
                     "that path (stage it with stage_local_fixture.py)" % (value, value))


def template_extra(template_dir: str) -> Dict[str, bytes]:
    out: Dict[str, bytes] = {}
    for dirpath, dirnames, filenames in os.walk(template_dir):
        rel_dir = os.path.relpath(dirpath, template_dir)
        if rel_dir == ".":
            dirnames[:] = [d for d in dirnames if d not in _TEMPLATE_SKIP_TOP]
        for name in filenames:
            rel = os.path.normpath(os.path.join(rel_dir, name)).replace(os.sep, "/")
            if rel in _TEMPLATE_SKIP_TOP:
                continue
            out[rel] = _read(os.path.join(dirpath, name))
    return out


def read_dir(root: str) -> Dict[str, bytes]:
    out: Dict[str, bytes] = {}
    for dirpath, _dirnames, filenames in os.walk(root):
        for name in filenames:
            full = os.path.join(dirpath, name)
            out[os.path.relpath(full, root).replace(os.sep, "/")] = _read(full)
    return out


def write_files(target: str, files: Dict[str, bytes]) -> None:
    for rel in sorted(files):
        path = os.path.join(target, *rel.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(files[rel])


def build(args) -> int:
    source = resolve_source(args.source)
    template_dir = os.path.join(SAVES_DIR, args.template)
    recordings = os.path.join(source, "Parsek", "Recordings")

    def read_sidecar(name: str) -> Optional[bytes]:
        path = os.path.join(recordings, *name.split("/"))
        return _read(path) if os.path.isfile(path) else None

    opts = slc.CopyOptions(
        stock_parts=stock_parts(args.gamedata),
        part_map=_pairs(args.map_part, "--map-part"),
        crew_map=_pairs(args.map_crew, "--map-crew"),
        value_map=_pairs(args.map_value, "--map-value"),
        keep_strings=frozenset(args.keep_string or ()),
        target_name=args.target)
    try:
        result = slc.build_copy(
            _read(os.path.join(source, "persistent.sfs")).decode("utf-8"), read_sidecar,
            _read(os.path.join(template_dir, "persistent.sfs")).decode("utf-8"),
            _read(os.path.join(template_dir, "persistent.loadmeta")).decode("utf-8"),
            template_extra(template_dir), opts,
            tree_id=args.tree_id, mission_name=args.mission)
    except slc.CopyRefused as ex:
        print("build_stock_landing_copy: REFUSED")
        for reason in ex.reasons:
            print("  - " + reason)
        return 2
    problems = slc.verify_copy(result.files, opts.stock_parts, opts.keep_strings)
    if problems:
        print("build_stock_landing_copy: the built copy fails its own check")
        for p in problems:
            print("  - " + p)
        return 3
    for line in result.report:
        print("  " + line)
    if args.dry_run:
        print("dry run: nothing written")
        return 0
    target = os.path.join(args.out_dir or SAVES_DIR, args.target)
    if os.path.exists(target):
        if not args.force:
            print("build_stock_landing_copy: %s exists (pass --force to replace it)" % target)
            return 2
        shutil.rmtree(target)
    write_files(target, result.files)
    print("wrote %s (%d files)" % (target, len(result.files)))
    return 0


def check(args) -> int:
    target = os.path.join(args.out_dir or SAVES_DIR, args.target)
    if not os.path.isfile(os.path.join(target, "persistent.sfs")):
        print("build_stock_landing_copy: no copy at %s" % target)
        return 2
    problems = slc.verify_copy(read_dir(target), stock_parts(args.gamedata),
                               frozenset(args.keep_string or ()))
    for p in problems:
        print("  - " + p)
    print("check %s: %s" % (target, "FAIL" if problems else "OK"))
    return 1 if problems else 0


def print_stock_modules(assembly: str) -> int:
    """Re-derive the stock module lists from an Assembly-CSharp.dll and report how they
    differ from the committed ones (needs `ikdasm`, from mono-devel)."""
    import subprocess
    exe = shutil.which("ikdasm")
    if not exe:
        print("ikdasm not found")
        return 2
    out = subprocess.run([exe, assembly], stdout=subprocess.PIPE,
                         stderr=subprocess.DEVNULL, check=False).stdout.decode("utf-8", "replace")
    parts, vessels = slc.derive_stock_modules_from_ikdasm(out)
    rc = 0
    for label, got, have in (("part modules", parts, slc.STOCK_PART_MODULES),
                             ("vessel modules", vessels, slc.STOCK_VESSEL_MODULES)):
        print("%s: %d derived, %d committed" % (label, len(got), len(have)))
        for n in sorted(got - have):
            print("  + " + n)
            rc = 1
        for n in sorted(have - got):
            print("  - " + n)
            rc = 1
    return rc


def main(argv: Optional[List[str]] = None) -> int:
    p = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    p.add_argument("--from", dest="source", help="local-saves leaf or save directory")
    p.add_argument("--as", dest="target", help="output fixture name")
    sel = p.add_mutually_exclusive_group()
    sel.add_argument("--mission", help="MISSION name of the tree to copy")
    sel.add_argument("--tree-id", help="RECORDING_TREE id to copy")
    p.add_argument("--template", default=DEFAULT_TEMPLATE,
                   help="committed template fixture (default %s)" % DEFAULT_TEMPLATE)
    p.add_argument("--map-part", action="append", metavar="OLD=NEW")
    p.add_argument("--map-crew", action="append", metavar="OLD=NEW")
    p.add_argument("--map-value", action="append", metavar="OLD=NEW",
                   help="any other exact value (a non-stock flag URL)")
    p.add_argument("--keep-string", action="append", metavar="TEXT",
                   help="a .prec string or tree value the operator accepts verbatim (pass "
                        "the same ones to --check)")
    p.add_argument("--gamedata", help="read stock part names from <KSP>/GameData instead")
    p.add_argument("--out-dir", help=argparse.SUPPRESS)
    p.add_argument("--force", action="store_true")
    p.add_argument("--dry-run", action="store_true")
    p.add_argument("--check", action="store_true", help="verify an existing copy only")
    p.add_argument("--print-stock-modules", metavar="ASSEMBLY",
                   help="compare the module lists with an Assembly-CSharp.dll and exit")
    args = p.parse_args(argv)
    if args.print_stock_modules:
        return print_stock_modules(args.print_stock_modules)
    if not args.target:
        p.error("--as is required")
    if args.check:
        return check(args)
    if not args.source or not (args.mission or args.tree_id):
        p.error("--from and one of --mission / --tree-id are required to build")
    return build(args)


if __name__ == "__main__":
    sys.exit(main())
