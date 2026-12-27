#!/usr/bin/env python3
"""Put the whole produced save of a slim run together again.

    python tools/rebuild_local_save.py results/<runId>_save --out DIR
    python tools/rebuild_local_save.py ../../logs/<stamp>_<lane>/saves/<name> --out DIR
        [--template DIR ...]

A flight on an operator-local fixture keeps only the files it changed, with a manifest of the
others (lib/slimrun.py; harness/README.md, "Flights on a local fixture are kept slim"). The
files left out are copied from the template the run was staged from; --template names another
folder that still holds them (a second worktree's copy, or the save it was staged from).
Every file is checked against its recorded hash. --out must not exist; nothing else is written.
"""

import argparse
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "lib"))

import slimrun  # noqa: E402


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__,
                                 formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("slim", help="the folder holding %s" % slimrun.MANIFEST_NAME)
    ap.add_argument("--out", required=True, help="the folder to write; must not exist")
    ap.add_argument("--template", action="append", default=[],
                    help="a folder to take unchanged files from first; may be repeated")
    args = ap.parse_args(argv)
    try:
        done = slimrun.rebuild_save(args.slim, args.out, args.template)
    except (slimrun.SlimSaveError, OSError) as exc:
        sys.stderr.write("cannot rebuild: %s\n" % exc)
        return 1
    print("rebuilt %s: %d files, %d bytes, %d of them from the template"
          % (args.out, done["files"], done["bytes"], done["fromTemplate"]))
    return 0


if __name__ == "__main__":
    sys.exit(main())
