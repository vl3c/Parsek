#!/usr/bin/env python3
"""Build the `eva2-lko-contract-done` fixture BY CONSTRUCTION (no KSP launch).

WHY THIS EXISTS. `LedgerOrchestrator.WhyCrossingRecalculates` lets the flight
clock pass the deadline of a contract the ledger resolved before the stretch
(todo REWATCH-ATMO-ENTRY-RECALC: a rewatch's atmosphere entry walked the whole
ledger for the deadline of a contract completed long before). The pass logs

    Flight clock crossing: window=(a, b] passed, crew assignments only
    (deadlines of contracts resolved before the stretch read as nothing due: N)

and no committed fixture reaches it: of the last 400 archived runs none logged a
`recalculates for: contract deadline` line, and the lanes whose clock passes a
crew-only stretch (FW-22, FW-24, EVA-17, GPOS-2, MRW-5, MRW-7, MRW-12, MRW-14)
fly fixtures whose ledgers carry no contract at all.

WHAT IT IS. `eva2-lko-crewed` (FW-22's host: Kerbal X in a 93 x 106 km orbit,
the Kerbal X Probe 16 m beside it, nothing committed, clock UT 421.19) with its
`Title` restamped and ONE new sidecar, `Parsek/GameState/ledger.pgld`, holding
one contract accepted at UT 100 and completed on time at UT 200, deadline UT
800. Nothing else moves: the save differs from the donor on the Title line
alone (asserted), so FW-22's measured record / commit / rewind road and its
crossing windows still describe it.

THE DEADLINE IS SIZED AGAINST FW-22's MEASURED WINDOWS, not chosen freely. On
FW-22's flights (`2026-12-19_2301`) the reload of the rewound save warped to
UT 1150 at 50x and logged `window=(408.91, 1147.52] passed, crew assignments
only` (A's crew rows at its start, 423.79, crossed; B's at 1199.91 still
ahead). 800 sits inside that window, outside A's commit window (421.23, 469.91]
and before B's recording (1200). B's commit window (469.91, 1229.89] also holds
it; that walk runs anyway for the last row of the ledger.

THE TWO UTs SIT BELOW THE SAVE CLOCK because `Ledger.Reconcile` prunes a
contract-lifecycle row whose UT exceeds the save clock on cold load (the
career-contract-pad recipe states the same trap). Neither row carries a
`recordingId`: a contract is accepted and completed at Mission Control here,
and Reconcile prunes a contract row tagged with a recording the save lacks.

SANDBOX IS DELIBERATE AND HARMLESS FOR THE CLAIM. The clock rule reads ledger
rows only, in every game mode, and `ContractsModule` walks the rows in every
mode; `KspStatePatcher.PatchContracts` skips (no ContractSystem in sandbox) and
every reward is 0, so no pool and no stock contract moves.

Usage:
    python harness/tools/build_eva2_lko_contract_done.py            # write it
    python harness/tools/build_eva2_lko_contract_done.py --check    # verify only

`--check` re-runs every post-condition against the committed bytes;
`harness/lib/test_eva2_lko_contract_done.py` runs it in-process and rebuilds
from the current donor, asserting byte-identity.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import os
import shutil
import sys
from typing import List, Optional

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS_ROOT = os.path.dirname(_HERE)
_SAVES = os.path.join(_HARNESS_ROOT, "fixtures", "saves")

if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import build_career_pad_craft as base_builder  # noqa: E402

find_node = base_builder.find_node
get_value = base_builder.get_value
set_top_value = base_builder.set_top_value

FIXTURE_NAME = "eva2-lko-contract-done"
BASE_NAME = "eva2-lko-crewed"
TITLE = "eva2-lko-contract-done (SANDBOX)"

# The donor is LF in git (`harness/fixtures/** -text`), so the fixture keeps LF:
# a CRLF rewrite would turn a one-line splice into a whole-file diff.
NEWLINE = "\n"

SAVE_CLOCK_UT = 421.193416442782

CONTRACT_GUID = "54865488-96c1-4414-b81b-3e421d4d4a93"
CONTRACT_TYPE = "PartTest"
CONTRACT_TITLE = 'Test RT-5 "Flea" Solid Fuel Booster in orbit around Kerbin.'

ACCEPT_UT = "100"
ACCEPT_ACTION_ID = "act_27a2924832dc4873a99f58c5f8d2618a"
COMPLETE_UT = "200"
COMPLETE_ACTION_ID = "act_1ab3d585b2754f15a68e59e5740188e8"
# `LedgerOrchestrator.AllocateKscSequence` hands out 1, 2, ... to rows with no
# `recordingId`; these are the file's only rows.
ACCEPT_SEQ = "1"
COMPLETE_SEQ = "2"

DEADLINE_UT = "800"

# FW-22's measured windows (header): the reload's crossing must hold the deadline,
# A's commit crossing must not.
CROSSING_WINDOW = (408.91, 1147.5)
A_COMMIT_WINDOW = (421.23, 469.92)

LEDGER_LINES = [
    "version = 0",
    "recordingSchemaGeneration = 4",
    # Field for field off `GameAction.SerializeContractAccept`; zero penalties and
    # a zero advance are omitted or written 0 as the writer does.
    "GAME_ACTION",
    "{",
    "\tut = %s" % ACCEPT_UT,
    "\ttype = 5",
    "\tactionId = %s" % ACCEPT_ACTION_ID,
    "\tseq = %s" % ACCEPT_SEQ,
    "\tcontractId = %s" % CONTRACT_GUID,
    "\tcontractType = %s" % CONTRACT_TYPE,
    "\tcontractTitle = %s" % CONTRACT_TITLE,
    "\tadvanceFunds = 0",
    "\tdeadlineAbsUT = %s" % DEADLINE_UT,
    "}",
    # Off `GameAction.SerializeContractComplete`, before the deadline: on time.
    "GAME_ACTION",
    "{",
    "\tut = %s" % COMPLETE_UT,
    "\ttype = 6",
    "\tactionId = %s" % COMPLETE_ACTION_ID,
    "\tseq = %s" % COMPLETE_SEQ,
    "\tcontractId = %s" % CONTRACT_GUID,
    "\tcontractTitle = %s" % CONTRACT_TITLE,
    "\tfundsReward = 0",
    "\trepReward = 0",
    "\tscienceReward = 0",
    "}",
    "",
]

LEDGER_RELATIVE_PATH = ("Parsek", "GameState", "ledger.pgld")


def read_lines(path: str) -> List[str]:
    with open(path, "r", encoding="utf-8", newline="") as fh:
        text = fh.read()
    return text.replace("\r\n", "\n").split("\n")


def write_lines(path: str, lines: List[str]) -> None:
    with open(path, "w", encoding="utf-8", newline="") as fh:
        fh.write(NEWLINE.join(lines))


def build(base_lines: List[str], title: str) -> List[str]:
    """The donor's save with its GAME-level Title restamped; nothing else."""
    lines = list(base_lines)
    if not set_top_value(lines, "Title", title):
        raise SystemExit("base save has no GAME-level Title line")
    return lines


def _rows(ledger_lines: List[str]):
    rows = []
    i = 0
    while True:
        node = find_node(ledger_lines, "GAME_ACTION", i)
        if node is None:
            return rows
        rows.append(node)
        i = node[1]


def verify(lines: List[str], base_lines: Optional[List[str]] = None,
           ledger_lines: Optional[List[str]] = None) -> List[str]:
    problems: List[str] = []
    if base_lines is not None:
        if len(lines) != len(base_lines):
            problems.append("save has %d lines, donor has %d"
                            % (len(lines), len(base_lines)))
        else:
            differing = [i for i, (a, b) in enumerate(zip(lines, base_lines))
                         if a != b]
            if len(differing) != 1 or not lines[differing[0]].startswith("\tTitle = "):
                problems.append("save differs from the donor outside the Title "
                                "line (%d differing lines)" % len(differing))
    if "\tMode = SANDBOX" not in lines:
        problems.append("the save is not SANDBOX")
    if "\tTitle = %s" % TITLE not in lines:
        problems.append("the save's Title is not %r" % TITLE)
    if ledger_lines is not None:
        problems.extend(verify_ledger(ledger_lines))
    return problems


def verify_ledger(ledger_lines: List[str]) -> List[str]:
    problems: List[str] = []
    if ledger_lines[:2] != ["version = 0", "recordingSchemaGeneration = 4"]:
        problems.append("ledger header is %r" % (ledger_lines[:2],))
    rows = _rows(ledger_lines)
    if len(rows) != 2:
        return problems + ["expected exactly 2 GAME_ACTION rows, found %d" % len(rows)]
    accept, complete = rows
    for row, key, want in ((accept, "type", "5"), (accept, "ut", ACCEPT_UT),
                           (accept, "contractId", CONTRACT_GUID),
                           (accept, "deadlineAbsUT", DEADLINE_UT),
                           (accept, "advanceFunds", "0"),
                           (complete, "type", "6"), (complete, "ut", COMPLETE_UT),
                           (complete, "contractId", CONTRACT_GUID),
                           (complete, "fundsReward", "0"),
                           (complete, "repReward", "0"),
                           (complete, "scienceReward", "0")):
        got = get_value(ledger_lines, row, key)
        if got != want:
            problems.append("ledger row type %s key %s is %r, expected %r"
                            % (get_value(ledger_lines, row, "type"), key, got, want))
    for row in rows:
        if get_value(ledger_lines, row, "recordingId") is not None:
            problems.append("a ledger row carries a recordingId (Reconcile prunes it)")
        if float(get_value(ledger_lines, row, "ut") or "nan") >= SAVE_CLOCK_UT:
            problems.append("a ledger row is not below the save clock (Reconcile prunes it)")
    accept_ut = float(ACCEPT_UT)
    complete_ut = float(COMPLETE_UT)
    deadline = float(DEADLINE_UT)
    if not accept_ut < complete_ut < deadline:
        problems.append("the completion is not after the accept and before the "
                        "deadline (an on-time completion resolves the deadline)")
    if not CROSSING_WINDOW[0] < deadline <= CROSSING_WINDOW[1]:
        problems.append("the deadline is outside the reload's crossing window %r"
                        % (CROSSING_WINDOW,))
    if A_COMMIT_WINDOW[0] <= deadline <= A_COMMIT_WINDOW[1]:
        problems.append("the deadline is inside A's commit window %r"
                        % (A_COMMIT_WINDOW,))
    if ledger_lines[-1] != "":
        problems.append("ledger does not end with a trailing newline")
    return problems


def _ledger_path(root: str) -> str:
    return os.path.join(root, *LEDGER_RELATIVE_PATH)


def main(argv: Optional[List[str]] = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--check", action="store_true",
                        help="verify the committed fixture without writing")
    args = parser.parse_args(argv)

    base_root = os.path.join(_SAVES, BASE_NAME)
    out_root = os.path.join(_SAVES, FIXTURE_NAME)
    base_lines = read_lines(os.path.join(base_root, "persistent.sfs"))

    if args.check:
        lines = read_lines(os.path.join(out_root, "persistent.sfs"))
        ledger = read_lines(_ledger_path(out_root))
    else:
        lines = build(base_lines, TITLE)
        ledger = list(LEDGER_LINES)

    problems = verify(lines, base_lines, ledger)
    if problems:
        for problem in problems:
            sys.stderr.write("FAIL: %s\n" % problem)
        return 1
    if args.check:
        sys.stdout.write("OK: %s satisfies every post-condition\n" % FIXTURE_NAME)
        return 0

    if not os.path.isdir(out_root):
        os.makedirs(out_root)
    write_lines(os.path.join(out_root, "persistent.sfs"), lines)
    # The loadmeta is carried verbatim: no vessel, pool or clock moves.
    shutil.copyfile(os.path.join(base_root, "persistent.loadmeta"),
                    os.path.join(out_root, "persistent.loadmeta"))
    ledger_path = _ledger_path(out_root)
    if not os.path.isdir(os.path.dirname(ledger_path)):
        os.makedirs(os.path.dirname(ledger_path))
    write_lines(ledger_path, ledger)
    addons_src = os.path.join(base_root, "AddOns")
    addons_dst = os.path.join(out_root, "AddOns")
    if os.path.isdir(addons_src) and not os.path.isdir(addons_dst):
        shutil.copytree(addons_src, addons_dst)
    sys.stdout.write("OK: wrote %s\n" % out_root)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
