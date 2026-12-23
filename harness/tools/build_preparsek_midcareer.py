#!/usr/bin/env python3
"""Build the mid-career install fixtures BY CONSTRUCTION (no KSP launch).

WHY THIS EXISTS. The mid-career install work (todo MID-CAREER-INSTALL and
MID-CAREER-REINSTALL-GAP, docs/dev/design-uninstall-gap-takeover.md) changed what
Parsek does on the first cold load of a career it has never seen, on a save from
before the install loaded in a folder that already has Parsek data, on a save
played on while Parsek was uninstalled, and on the `(pre-Parsek <date>)` backup
folder. Every committed career fixture was HARVESTED from a Parsek run, so none
is any of those four shapes. The lanes MCI-1..MCI-4 and PPB-4 need one each,
plus a plain older-build Parsek career for the upgrade control.

WHAT IT BUILDS. Every target is a pure, byte-deterministic transform of one
committed fixture; `--check` rebuilds in memory and diffs.

  `preparsek-midcareer`          <- `cs-career-mun4`   (lane MCI-1)
      The richest committed career: one Active contract (a PartTest), nine
      researched tech nodes, fourteen per-experiment science subjects, four
      upgraded facilities, a ProgressTracking tree from Kerbin to the Mun, three
      debris vessels sub-orbital at the Mun, UT 185734 (8.6 Kerbin days in).
      Parsek is stripped the way `build_preparsek_fixtures.py` strips it: the
      ParsekScenario node REDUCED to its inert `name` + `scene` form (the form KSP
      writes itself when a mod with AddToAllGames meets a save), the
      `PARAMETERS > ParsekSettings` node deleted, the `Parsek/` folder not copied,
      `Title` restamped. What is left is the save a player has the moment Parsek
      is installed into it.

  `preparsek-midcareer-folder`   <- `cs-career-mun4`   (lane MCI-2)
      The same save text (own Title), WITH the donor's `Parsek/GameState/` files
      copied verbatim beside it: a save with no Parsek data loaded in a folder a
      Parsek career already uses. The donor's ledger file holds a ContractAccept
      row for the save's Active contract, so a load that read the folder's files
      would report the contract `ownedByLedgerRow=1 adopted=0`; the fresh start
      reports `adopted=1`. `Parsek/Recordings/` is not copied: the save names no
      recording, and the GameState files are what the fixed fallback read.

  `preparsek-backup-folder`      <- `cs-career-mun4`   (lane PPB-4)
      The same save text (own Title), plus the `parsek_backup_source.txt` sentinel
      PreParsekBackup.WriteSentinel drops into every backup it publishes, naming
      `preparsek-midcareer` as the source. The hold keys on the sentinel, never the
      folder name (PreParsekBackup.HasBackupSentinel), so the leaf keeps the
      corpus's plain naming. The sentinel is written with CRLF, as the C# writes
      it; its `Created:` line is a fixed date so the build stays deterministic.

  `mci-reinstall-gap`            <- `cs-career-mc1`    (lane MCI-3)
      A Parsek career played on for 600 s while Parsek was uninstalled. Edits:
        1. `savedAtUT = <the donor's FLIGHTSTATE UT>` added to the ParsekScenario
           node: the stamp Parsek's last OnSave would have written. Every ledger
           row and recording of the donor ends at or before it, so no committed
           row lies after the stamp (no owner-ruling-8 duplicates).
        2. FLIGHTSTATE `UT` moved 600 s on (GAP_SECONDS), the loadmeta's `UT`
           with it: the time the game ran without Parsek.
        3. Stock progress made in the gap: tech `engineering101` researched (its
           5 science taken off the R&D pool and the loadmeta) and the Tracking
           Station upgraded one level. Neither has a ledger row, so the takeover
           files one tech row, one facility row and the science pool's change.
        4. A pad building repaired in the gap: one `FacilityDestruction` row for
           GAP_BUILDING appended to the ledger (the save's embedded copy, which is the
           one a load reads, and `ledger.pgld`) at UT 351.5, before the stamp, while
           the save keeps the donor's `intact = True`. It is the row Parsek writes
           when the player demolishes a building at the Space Center (no recording),
           in the shape `GameAction.SerializeFacilityDestruction` gives it, and the
           save then says stock repaired it after Parsek's last save. No committed
           flight destroyed a building, so the row claims none did. The repair's cost
           is not taken off the pool, as the Tracking Station's is not.
      The donor's `Parsek/` folder is otherwise copied verbatim (the save names its
      recording). The donor has no vessel, so moving the clock moves no orbit.

  `mci-upgrade-career`           <- `cs-career-mc1`    (lane MCI-4)
      The donor verbatim but for `Title`, with its `Parsek/` folder: a Parsek
      career written by a build from before the `savedAtUT` stamp, loaded by this
      one (no stamp: no takeover, design section 4 R4).

VERIFYING. `--check` re-runs the build over the committed bases and diffs every
file; `lib/test_preparsek_midcareer.py` wires that into the suite, so a
re-harvest of a donor reds locally instead of leaving the lanes on a stale copy.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import argparse
import filecmp
import os
import shutil
import sys
from typing import Dict, List, Optional, Tuple

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS_ROOT = os.path.dirname(_HERE)
SAVES = os.path.join(_HARNESS_ROOT, "fixtures", "saves")

if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import build_career_pad_craft as base_builder  # noqa: E402
import build_preparsek_fixtures as preparsek  # noqa: E402

read_lines = base_builder.read_lines
write_lines = base_builder.write_lines
find_node = base_builder.find_node
get_value = base_builder.get_value
set_value = base_builder.set_value
set_top_value = base_builder.set_top_value

MIDCAREER_BASE = "cs-career-mun4"
GAP_BASE = "cs-career-mc1"

MIDCAREER = "preparsek-midcareer"
MIDCAREER_FOLDER = "preparsek-midcareer-folder"
BACKUP_FOLDER = "preparsek-backup-folder"
REINSTALL_GAP = "mci-reinstall-gap"
UPGRADE = "mci-upgrade-career"

# (target, base, kind). The kind names the transform below.
TARGETS: Tuple[Tuple[str, str, str], ...] = (
    (MIDCAREER, MIDCAREER_BASE, "strip"),
    (MIDCAREER_FOLDER, MIDCAREER_BASE, "strip-keep-gamestate"),
    (BACKUP_FOLDER, MIDCAREER_BASE, "strip-backup-sentinel"),
    (REINSTALL_GAP, GAP_BASE, "gap"),
    (UPGRADE, GAP_BASE, "verbatim"),
)

SENTINEL_NAME = "parsek_backup_source.txt"
# PreParsekBackup.WriteSentinel's body, CRLF, with a fixed Created stamp.
SENTINEL_TEXT = (
    "This folder is a Parsek pre-installation backup of your save.\r\n"
    "Source save: %s\r\n"
    "Created: 2026-12-18 12:00\r\n"
    "Do not delete this file if you want Parsek to keep recognizing this folder as a backup.\r\n"
) % MIDCAREER

SAVED_AT_UT_KEY = "savedAtUT"
GAP_SECONDS = 600.0
# The new FLIGHTSTATE UT, as text (the donor's UT is 351.63999999997014).
GAP_SAVE_UT = "951.64"
GAP_TECH_ID = "engineering101"
GAP_TECH_COST = 5.0
GAP_FACILITY = "SpaceCenter/TrackingStation"
GAP_FACILITY_FROM = "0"
GAP_FACILITY_TO = "0.5"
GAP_BUILDING = "SpaceCenter/LaunchPad/Facility/Flag"
GAP_BUILDING_UT = "351.5"
GAP_BUILDING_ACTION_ID = "act_5b6c1e0f9d7a4c238e41f0a2d9b37c60"
LEDGER_REL = os.path.join("Parsek", "GameState", "ledger.pgld")

VERBATIM_FILES: Tuple[str, ...] = ("persistent.loadmeta",)


# ---------------------------------------------------------------------------
# Pure edits
# ---------------------------------------------------------------------------


def _fmt_number(value: float) -> str:
    """Shortest text for a pool value: an integer without a decimal point."""
    if value == int(value):
        return "%d" % int(value)
    return repr(value)


def strip_parsek(base_lines: List[str], save_name: str) -> List[str]:
    """The pre-Parsek form: inert ParsekScenario node, no ParsekSettings, Title."""
    lines, had_scenario, had_settings = preparsek.build_with_flags(base_lines, save_name)
    if not had_scenario:
        raise SystemExit("%s: the base has no ParsekScenario node to reduce" % save_name)
    return lines


def retitle(base_lines: List[str], save_name: str) -> List[str]:
    lines = list(base_lines)
    if not set_top_value(lines, "Title", "%s (CAREER)" % save_name):
        raise SystemExit("%s: base save has no GAME-level Title line" % save_name)
    return lines


def flightstate_ut(lines: List[str]) -> Optional[str]:
    node = find_node(lines, "FLIGHTSTATE")
    return get_value(lines, node, "UT") if node else None


def scenario_node(lines: List[str], name: str) -> Optional[Tuple[int, int]]:
    return preparsek.find_named_scenario(lines, name)


def add_saved_at_ut(lines: List[str], stamp: str) -> None:
    """Insert `savedAtUT = <stamp>` after the ParsekScenario node's `scene` line."""
    node = scenario_node(lines, "ParsekScenario")
    if node is None:
        raise SystemExit("gap base has no ParsekScenario node")
    if get_value(lines, node, SAVED_AT_UT_KEY) is not None:
        raise SystemExit("gap base already carries %s; re-read the derivation" % SAVED_AT_UT_KEY)
    start, end = node
    for i in range(start + 2, end - 1):
        if lines[i].startswith("\t\tscene = "):
            lines.insert(i + 1, "\t\t%s = %s" % (SAVED_AT_UT_KEY, stamp))
            return
    raise SystemExit("gap base's ParsekScenario node has no scene line")


def add_gap_tech(lines: List[str]) -> float:
    """Research GAP_TECH_ID in stock and take its cost off the R&D pool.

    Returns the new science pool. The Tech node goes after the last existing Tech
    node, in the shape stock writes (`id`, `state`, `cost`, no purchased part)."""
    rnd = scenario_node(lines, "ResearchAndDevelopment")
    if rnd is None:
        raise SystemExit("gap base has no ResearchAndDevelopment scenario")
    start, end = rnd
    last_tech_end = None
    i = start + 2
    while i < end - 1:
        node = find_node(lines, "Tech", i, end)
        if node is None:
            break
        if get_value(lines, node, "id") == GAP_TECH_ID:
            raise SystemExit("gap base already has %s researched" % GAP_TECH_ID)
        last_tech_end = node[1]
        i = node[1]
    if last_tech_end is None:
        raise SystemExit("gap base's R&D scenario has no Tech node")
    block = ["\t\tTech", "\t\t{", "\t\t\tid = %s" % GAP_TECH_ID, "\t\t\tstate = Available",
             "\t\t\tcost = %s" % _fmt_number(GAP_TECH_COST), "\t\t}"]
    lines[last_tech_end:last_tech_end] = block
    rnd = scenario_node(lines, "ResearchAndDevelopment")
    sci = float(get_value(lines, rnd, "sci"))
    new_sci = sci - GAP_TECH_COST
    set_value(lines, rnd, "sci", _fmt_number(new_sci))
    return new_sci


def upgrade_gap_facility(lines: List[str]) -> None:
    scn = scenario_node(lines, "ScenarioUpgradeableFacilities")
    if scn is None:
        raise SystemExit("gap base has no ScenarioUpgradeableFacilities scenario")
    fac = find_node(lines, GAP_FACILITY, scn[0], scn[1])
    if fac is None:
        raise SystemExit("gap base has no %s node" % GAP_FACILITY)
    if get_value(lines, fac, "lvl") != GAP_FACILITY_FROM:
        raise SystemExit("gap base's %s is not at lvl %s" % (GAP_FACILITY, GAP_FACILITY_FROM))
    set_value(lines, fac, "lvl", GAP_FACILITY_TO)


def check_gap_building(sfs_lines: List[str]) -> None:
    """The donor must have GAP_BUILDING intact: the gap's repair is what the save shows."""
    building = find_node(sfs_lines, GAP_BUILDING, *scenario_node(sfs_lines, "ScenarioDestructibles"))
    if building is None or get_value(sfs_lines, building, "intact") != "True":
        raise SystemExit("gap base's %s is not intact" % GAP_BUILDING)


def add_gap_building_row(lines: List[str], donor_ut: str) -> None:
    """Append GAP_BUILDING's destruction after the last GAME_ACTION of `lines`: the ledger file
    or the save, whose embedded GAME_STATE/LEDGER copy is the one a load reads."""
    if any(l.strip() == "facilityId = %s" % GAP_BUILDING for l in lines):
        raise SystemExit("gap base already has a row for %s" % GAP_BUILDING)
    start = max(i for i, l in enumerate(lines) if l.strip() == "GAME_ACTION")
    pad = lines[start][:-len("GAME_ACTION")]
    end = lines.index(pad + "}", start) + 1
    last = (start, end)
    if not float(get_value(lines, last, "ut")) < float(GAP_BUILDING_UT) < float(donor_ut):
        raise SystemExit("GAP_BUILDING_UT is not between the last row and the donor's clock")
    block = ["GAME_ACTION", "{", "\tut = %s" % GAP_BUILDING_UT, "\ttype = 16",
             "\tactionId = %s" % GAP_BUILDING_ACTION_ID,
             "\tseq = %d" % (int(get_value(lines, last, "seq")) + 1),
             "\tcseq = %d" % (int(get_value(lines, last, "cseq")) + 1),
             "\tfacilityId = %s" % GAP_BUILDING, "}"]
    lines[end:end] = [pad + l for l in block]


def build_gap(base_lines: List[str]) -> Tuple[List[str], float]:
    """The reinstall-gap save and its new science pool."""
    lines = retitle(base_lines, REINSTALL_GAP)
    stamp = flightstate_ut(lines)
    if stamp is None:
        raise SystemExit("gap base has no FLIGHTSTATE UT")
    if abs(float(GAP_SAVE_UT) - float(stamp) - GAP_SECONDS) > 1e-6:
        raise SystemExit("GAP_SAVE_UT %s is not the base UT %s + %s s; the base moved"
                         % (GAP_SAVE_UT, stamp, GAP_SECONDS))
    add_saved_at_ut(lines, stamp)
    set_value(lines, find_node(lines, "FLIGHTSTATE"), "UT", GAP_SAVE_UT)
    new_sci = add_gap_tech(lines)
    upgrade_gap_facility(lines)
    check_gap_building(lines)
    add_gap_building_row(lines, stamp)
    return lines, new_sci


def build_gap_loadmeta(meta_lines: List[str], new_sci: float) -> List[str]:
    out = list(meta_lines)
    seen = set()
    for i, line in enumerate(out):
        if line.startswith("UT = "):
            out[i] = "UT = %s" % GAP_SAVE_UT
            seen.add("UT")
        elif line.startswith("science = "):
            out[i] = "science = %d" % int(new_sci)
            seen.add("science")
    if seen != {"UT", "science"}:
        raise SystemExit("gap base loadmeta lacks %s" % sorted({"UT", "science"} - seen))
    return out


def build_save(target: str, kind: str, base_lines: List[str]) -> Tuple[List[str], Optional[float]]:
    if kind.startswith("strip"):
        return strip_parsek(base_lines, target), None
    if kind == "gap":
        return build_gap(base_lines)
    if kind == "verbatim":
        return retitle(base_lines, target), None
    raise SystemExit("unknown kind %s" % kind)


def copied_dirs(kind: str) -> Tuple[str, ...]:
    """Directories copied verbatim from the base, relative to the save folder."""
    if kind == "strip-keep-gamestate":
        return (os.path.join("Parsek", "GameState"),)
    if kind in ("gap", "verbatim"):
        return ("Parsek",)
    return ()


# ---------------------------------------------------------------------------
# Post-conditions
# ---------------------------------------------------------------------------


def verify(target: str, kind: str, lines: List[str]) -> List[str]:
    problems: List[str] = []
    node = scenario_node(lines, "ParsekScenario")
    if node is None:
        problems.append("%s: no ParsekScenario node" % target)
        return problems
    populated = (node[1] - node[0]) > 6
    if kind.startswith("strip") and populated:
        problems.append("%s: the ParsekScenario node is not inert" % target)
    if not kind.startswith("strip") and not populated:
        problems.append("%s: the ParsekScenario node lost its Parsek data" % target)
    stamp = get_value(lines, node, SAVED_AT_UT_KEY)
    if kind == "gap":
        ut = flightstate_ut(lines)
        if stamp is None or ut is None or float(ut) - float(stamp) <= 1.0:
            problems.append("%s: savedAtUT=%s is not more than 1 s behind UT=%s (no gap)"
                            % (target, stamp, ut))
    elif stamp is not None:
        problems.append("%s: carries a %s stamp it was not meant to" % (target, SAVED_AT_UT_KEY))
    if "\tTitle = %s (CAREER)" % target not in lines:
        problems.append("%s: Title not restamped" % target)
    return problems


# ---------------------------------------------------------------------------
# Shell
# ---------------------------------------------------------------------------


def expected_files(target: str, base: str, kind: str) -> Dict[str, Optional[bytes]]:
    """Every file of the built folder, relative path -> bytes (None: copy of the base's)."""
    base_dir = os.path.join(SAVES, base)
    base_lines = read_lines(os.path.join(base_dir, "persistent.sfs"))
    lines, new_sci = build_save(target, kind, base_lines)
    files: Dict[str, Optional[bytes]] = {
        "persistent.sfs": "\r\n".join(lines).encode("utf-8")}
    for leaf in VERBATIM_FILES:
        src = os.path.join(base_dir, leaf)
        if not os.path.isfile(src):
            continue
        if kind == "gap":
            meta = build_gap_loadmeta(read_lines(src), new_sci)
            files[leaf] = "\r\n".join(meta).encode("utf-8")
        else:
            files[leaf] = None
    for rel in copied_dirs(kind):
        src_root = os.path.join(base_dir, rel)
        for dirpath, _dirs, names in os.walk(src_root):
            for name in names:
                full = os.path.join(dirpath, name)
                files[os.path.relpath(full, base_dir)] = None
    if kind == "gap":
        ledger = read_lines(os.path.join(base_dir, LEDGER_REL))
        add_gap_building_row(ledger, flightstate_ut(base_lines))
        files[LEDGER_REL] = "\r\n".join(ledger).encode("utf-8")
    if kind == "strip-backup-sentinel":
        files[SENTINEL_NAME] = SENTINEL_TEXT.encode("ascii")
    return files


def build_one(target: str, base: str, kind: str, check_only: bool) -> List[str]:
    base_dir = os.path.join(SAVES, base)
    target_dir = os.path.join(SAVES, target)
    if not os.path.isfile(os.path.join(base_dir, "persistent.sfs")):
        return ["%s: base save missing at %s" % (target, base_dir)]
    files = expected_files(target, base, kind)
    built_lines = files["persistent.sfs"].decode("utf-8").split("\r\n")
    problems = verify(target, kind, built_lines)
    if problems:
        return problems

    if check_only:
        if not os.path.isdir(target_dir):
            return ["%s: fixture is not committed at %s" % (target, target_dir)]
        on_disk = set()
        for dirpath, _dirs, names in os.walk(target_dir):
            for name in names:
                if name.endswith(".pyc"):
                    continue
                on_disk.add(os.path.relpath(os.path.join(dirpath, name), target_dir))
        wanted = set(files)
        for rel in sorted(on_disk - wanted):
            problems.append("%s: unexpected file %s" % (target, rel))
        for rel in sorted(wanted - on_disk):
            problems.append("%s: missing file %s" % (target, rel))
        for rel in sorted(wanted & on_disk):
            dst = os.path.join(target_dir, rel)
            data = files[rel]
            if data is None:
                if not filecmp.cmp(os.path.join(base_dir, rel), dst, shallow=False):
                    problems.append("%s: %s differs from the base's copy" % (target, rel))
            else:
                with open(dst, "rb") as fh:
                    if fh.read() != data:
                        problems.append(
                            "%s: %s is NOT byte-identical to a fresh rebuild - re-run "
                            "`python harness/tools/build_preparsek_midcareer.py`" % (target, rel))
        return problems

    if os.path.isdir(target_dir):
        shutil.rmtree(target_dir)
    for rel, data in sorted(files.items()):
        dst = os.path.join(target_dir, rel)
        os.makedirs(os.path.dirname(dst), exist_ok=True)
        if data is None:
            shutil.copyfile(os.path.join(base_dir, rel), dst)
        else:
            with open(dst, "wb") as fh:
                fh.write(data)
    return []


def main(argv: Optional[List[str]] = None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--check", action="store_true",
                    help="verify the committed fixtures against a fresh rebuild; write nothing")
    args = ap.parse_args(argv)
    all_problems: List[str] = []
    for target, base, kind in TARGETS:
        problems = build_one(target, base, kind, args.check)
        all_problems += problems
        print("%-28s <- %-16s %-22s %s" % (target, base, kind, "PROBLEMS" if problems else "OK"))
    for p in all_problems:
        print("  - %s" % p)
    return 1 if all_problems else 0


if __name__ == "__main__":
    raise SystemExit(main())
