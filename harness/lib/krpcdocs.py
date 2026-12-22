"""Hide kRPC's documentation XML from a booting KSP, and put it back.

kRPC v0.5.4 reads a doc string for every procedure when its addon scans the
services at the main menu, and ``KRPC.Utils.DocumentationExtensions`` finds each
one by walking the whole ``KRPC*.xml`` again. The walk is quadratic: measured on
the pinned release, ``Scanner.GetServices`` takes about 8 s with the XML files
and 0.3 s without them, and every boot of every install pays it. A missing file
costs one "documentation" warning per assembly and an empty doc string that no
harness client reads (the scan returns the same services either way; KRPC.MechJeb
ships without an XML in every install already).

So the runner renames ``GameData/kRPC/KRPC*.xml`` to ``*.xml.parked`` before a
launch and renames them back when the attempt ends. They go BACK because
provisioning inventories that folder (SF10: a missing file is drift), from any
branch: a runner killed mid-flight leaves them parked, which the next launch
tolerates and the next provision undoes.

Renames only, inside one directory: never a content change, so a hard-linked
install (steam-mirror) never touches the base install's file.
"""

from __future__ import annotations

import os
from typing import List, Sequence, Tuple

DOCS_RELDIR = ("GameData", "kRPC")
PARKED_SUFFIX = ".parked"


def is_doc_name(name: str) -> bool:
    """``KRPC.xml`` / ``KRPC.<Service>.xml``."""
    low = name.lower()
    return low.startswith("krpc.") and low.endswith(".xml")


def plan_park(names: Sequence[str]) -> List[Tuple[str, str]]:
    """The (from, to) renames that hide the docs."""
    return [(n, n + PARKED_SUFFIX) for n in sorted(names) if is_doc_name(n)]


def plan_restore(names: Sequence[str]) -> List[Tuple[str, str]]:
    """The (from, to) renames that put them back. A parked file whose real name is
    there again (a re-extracted kRPC) is left alone: the fresh file wins."""
    present = {n.lower() for n in names}
    out = []
    for name in sorted(names):
        if not name.lower().endswith(PARKED_SUFFIX):
            continue
        real = name[:-len(PARKED_SUFFIX)]
        if is_doc_name(real) and real.lower() not in present:
            out.append((name, real))
    return out


def stale_parked(names: Sequence[str]) -> List[str]:
    """Parked files whose real name exists again: leftovers a restore removes, so
    the folder is back to exactly what provisioning wrote."""
    present = {n.lower() for n in names}
    return [n for n in sorted(names)
            if n.lower().endswith(PARKED_SUFFIX)
            and is_doc_name(n[:-len(PARKED_SUFFIX)])
            and n[:-len(PARKED_SUFFIX)].lower() in present]


def _docs_dir(instance_dir: str) -> str:
    return os.path.join(instance_dir, *DOCS_RELDIR)


def _names(instance_dir: str) -> List[str]:
    try:
        return os.listdir(_docs_dir(instance_dir))
    except OSError:
        return []


def park(instance_dir: str) -> int:
    """Hide the docs; returns how many were renamed. Raises OSError on a rename the
    disk refuses (the caller decides what that costs)."""
    folder = _docs_dir(instance_dir)
    plan = plan_park(_names(instance_dir))
    for src, dst in plan:
        os.replace(os.path.join(folder, src), os.path.join(folder, dst))
    return len(plan)


def restore(instance_dir: str) -> int:
    """Undo ``park``; returns how many files were put back. Raises OSError."""
    folder = _docs_dir(instance_dir)
    names = _names(instance_dir)
    for name in stale_parked(names):
        os.remove(os.path.join(folder, name))
    plan = plan_restore(names)
    for src, dst in plan:
        os.replace(os.path.join(folder, src), os.path.join(folder, dst))
    return len(plan)
