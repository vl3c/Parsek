#!/usr/bin/env python3
"""Build the committed `sandbox-ksc-moved` fixture BY CONSTRUCTION (the KSW-1 host).

`fixtures/saves/fresh-sandbox` verbatim, plus the scenario node KSC Switcher keeps in a save
(`LastKSC`, decompiled KSCSwitcher 2.2.0.0: `LastKSC.OnSave` writes `LastLaunchSite`), naming the
second space center of `provision/gamedata/ParsekTestLaunchSites/SecondSpaceCenter.cfg`. On an
install without KSC Switcher the node belongs to no module and the save is `fresh-sandbox`.

`--check` compares the committed bytes; `harness/lib/test_modded_sites_fixture.py` runs it.
Stdlib only; ASCII only.
"""

from __future__ import annotations

import argparse
import os
import sys
from typing import Dict, List

_HERE = os.path.dirname(os.path.abspath(__file__))
_SAVES = os.path.join(os.path.dirname(_HERE), "fixtures", "saves")
BASE = os.path.join(_SAVES, "fresh-sandbox")
OUT = os.path.join(_SAVES, "sandbox-ksc-moved")
SITE = "parsektestnorth"

# KSCSwitcher adds the module for the Tracking Station scene only (GameScenes 8).
_NODE = "\tSCENARIO\n\t{\n\t\tname = LastKSC\n\t\tscene = 8\n\t\tLastLaunchSite = %s\n\t}\n" % SITE
_ANCHOR = "\tFLIGHTSTATE\n"
_TITLE_OLD = "\tTitle = fresh-sandbox (SANDBOX)\n"
_TITLE_NEW = "\tTitle = sandbox-ksc-moved (SANDBOX)\n"


def build_files() -> Dict[str, bytes]:
    files: Dict[str, bytes] = {}
    for name in ("persistent.sfs", "persistent.loadmeta"):
        with open(os.path.join(BASE, name), "rb") as fh:
            files[name] = fh.read()
    text = files["persistent.sfs"].decode("utf-8")
    eol = "\r\n" if "\r\n" in text else "\n"
    text = text.replace("\r\n", "\n")
    for needle in (_ANCHOR, _TITLE_OLD):
        if text.count(needle) != 1:
            raise ValueError("fresh-sandbox: expected exactly one %r" % needle)
    text = text.replace(_TITLE_OLD, _TITLE_NEW).replace(_ANCHOR, _NODE + _ANCHOR)
    files["persistent.sfs"] = text.replace("\n", eol).encode("utf-8")
    return files


def check() -> List[str]:
    out = []
    for name, data in build_files().items():
        path = os.path.join(OUT, name)
        if not os.path.isfile(path):
            out.append("%s is missing" % name)
            continue
        with open(path, "rb") as fh:
            if fh.read().replace(b"\r\n", b"\n") != data.replace(b"\r\n", b"\n"):
                out.append("%s differs from the builder" % name)
    return out


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--check", action="store_true", help="compare, write nothing")
    if ap.parse_args().check:
        problems = check()
        print("\n".join(problems) or "OK")
        return 1 if problems else 0
    os.makedirs(OUT, exist_ok=True)
    for name, data in build_files().items():
        with open(os.path.join(OUT, name), "wb") as fh:
            fh.write(data)
        print("wrote %s (%d bytes)" % (name, len(data)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
