#!/usr/bin/env python3
"""Write the flight profile catalog, `docs/dev/flight-profiles.md` (generated, gitignored).

Thin I/O shell over ``harness/lib/lanecatalog.py`` (every derivation lives there):
reads every lane spec under ``harness/scenarios/*.toml``, the dimension registry,
the lane status rows (``lib/statusdoc.py``) and the ``[InGameTest]``
categories declared under ``Source/Parsek``, and writes one markdown page with
gap-hunting summary tables and one row per lane. It flies nothing and reads no
run results.

Usage::

    python harness/tools/lane_catalog.py            # write docs/dev/flight-profiles.md
    python harness/tools/lane_catalog.py --json -   # the per-lane data as JSON on stdout

The file is not committed: its counts would conflict between any two branches that
add a lane. ``harness/lib/test_lanecatalog.py`` builds it in memory from the committed
tree and reds when a lane is missing from it.
"""

from __future__ import annotations

import argparse
import glob
import json
import os
import sys
import tomllib

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
REPO_ROOT = os.path.dirname(HARNESS_ROOT)
sys.path.insert(0, os.path.join(HARNESS_ROOT, "lib"))

import hlib  # noqa: E402
import lanecatalog  # noqa: E402
import statusdoc  # noqa: E402


def _read_text(path: str) -> str:
    # Explicit utf-8: the Windows default codepage would mis-decode the status doc.
    with open(path, "r", encoding="utf-8") as fh:
        return fh.read()


def load_specs(repo_root: str):
    specs = []
    for path in sorted(glob.glob(os.path.join(repo_root, "harness", "scenarios", "*.toml"))):
        with open(path, "rb") as fh:
            specs.append(tomllib.load(fh))
    return specs


def declared_categories(repo_root: str):
    """Every in-game test category declared under Source/Parsek (bin/obj pruned so
    a stale build copy cannot add one)."""
    cats = set()
    source = os.path.join(repo_root, "Source", "Parsek")
    for dirpath, dirnames, filenames in os.walk(source):
        dirnames[:] = sorted(d for d in dirnames if d not in ("bin", "obj"))
        for name in sorted(filenames):
            if not name.endswith(".cs"):
                continue
            text = _read_text(os.path.join(dirpath, name))
            if "InGameTest" not in text:
                continue
            cats.update(d.category for d in hlib.parse_ingame_test_declarations(text, name))
    return cats


def build(repo_root: str):
    """``(lanes, document_text)`` for the tree at ``repo_root``."""
    specs = load_specs(repo_root)
    status_text = statusdoc.read_all(repo_root)
    with open(os.path.join(repo_root, "harness", "coverage", "registry.toml"), "rb") as fh:
        registry = tomllib.load(fh)
    lanes = lanecatalog.build_catalog(specs, status_text)
    text = lanecatalog.render(lanes, registry, declared_categories(repo_root),
                              hlib.IMPLEMENTED_SEAM_VERBS)
    return lanes, text


def build_document(repo_root: str) -> str:
    return build(repo_root)[1]


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n", 1)[0])
    parser.add_argument("--repo-root", default=REPO_ROOT)
    parser.add_argument("--json", metavar="PATH",
                        help="also write the per-lane data as JSON ('-' for stdout)")
    args = parser.parse_args(argv)

    lanes, text = build(args.repo_root)
    out_path = os.path.join(args.repo_root, *lanecatalog.DOC_RELPATH.split("/"))
    if args.json:
        payload = json.dumps([lanecatalog.lane_to_json(l) for l in lanes], indent=1,
                             sort_keys=True)
        if args.json == "-":
            print(payload)
        else:
            with open(args.json, "w", encoding="utf-8", newline="\n") as fh:
                fh.write(payload + "\n")
    if args.json == "-":
        return 0
    with open(out_path, "w", encoding="utf-8", newline="\n") as fh:
        fh.write(text)
    print("wrote %s (%d lanes)" % (lanecatalog.DOC_RELPATH, len(lanes)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
