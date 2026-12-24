"""Where a lane's status row stands: `docs/dev/autotest-status.md` and the files of
`docs/dev/autotest-status/`, one per line of work (that folder's README has the shape).

Read-only, stdlib only. Used by `tools/lane_catalog.py`, `test_hlib` and the tests here.
"""

from __future__ import annotations

import os
import re
from typing import Dict, List, NamedTuple, Tuple

STATUS_DOC = "docs/dev/autotest-status.md"
STATUS_DIR = "docs/dev/autotest-status"
# The heading of the main document that opens its lane tables, up to the next `## `.
LANE_TABLES_HEADING = "## Test cases"
# Tables of lanes whose specs were merged into another lane's.
ABSORBED_PREFIX = "### Absorbed"
ENTRY_NAME_RE = re.compile(r"^\d{4}-\d{2}-\d{2}-[a-z0-9][a-z0-9-]*\.md$")
_RULE_RE = re.compile(r"^\|[\s\-:|]+\|$")


class LaneRow(NamedTuple):
    lane: str
    path: str  # repo-relative
    line: int
    cells: Tuple[str, ...]


def _read(repo_root: str, rel: str) -> str:
    with open(os.path.join(repo_root, *rel.split("/")), "r", encoding="utf-8") as fh:
        return fh.read().replace("\r\n", "\n")


def entry_paths(repo_root: str) -> List[str]:
    """The repo-relative files of the folder, its README left out."""
    folder = os.path.join(repo_root, *STATUS_DIR.split("/"))
    if not os.path.isdir(folder):
        return []
    return ["%s/%s" % (STATUS_DIR, n) for n in sorted(os.listdir(folder)) if n != "README.md"]


def read_all(repo_root: str) -> str:
    """The main document and every file of the folder as one text."""
    return "\n".join(_read(repo_root, p) for p in [STATUS_DOC] + entry_paths(repo_root))


def rows_of(text: str, path: str, whole_file: bool) -> List[LaneRow]:
    """The lane rows of one file. `whole_file` False reads only the section under
    LANE_TABLES_HEADING, without the absorbed lanes' tables."""
    out: List[LaneRow] = []
    section, absorbed, fenced = whole_file, False, False
    for number, line in enumerate(text.split("\n"), 1):
        if line.startswith("```"):
            fenced = not fenced
        elif not whole_file and line.startswith("## "):
            section, absorbed = line.rstrip() == LANE_TABLES_HEADING, False
        elif not whole_file and line.startswith("### "):
            absorbed = line.startswith(ABSORBED_PREFIX)
        elif (section and not absorbed and not fenced and line.startswith("|")
              and not _RULE_RE.match(line.strip())):
            cells = tuple(c.strip() for c in line.strip().strip("|").split("|"))
            if cells[0] != "Test case":
                out.append(LaneRow(cells[0], path, number, cells))
    return out


def lane_rows(repo_root: str) -> Dict[str, List[LaneRow]]:
    """Every lane row by lane id."""
    out: Dict[str, List[LaneRow]] = {}
    for path in [STATUS_DOC] + entry_paths(repo_root):
        for row in rows_of(_read(repo_root, path), path, path != STATUS_DOC):
            out.setdefault(row.lane, []).append(row)
    return out
