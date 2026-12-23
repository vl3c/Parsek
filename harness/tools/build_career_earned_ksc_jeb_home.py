#!/usr/bin/env python3
"""Build the `career-earned-ksc-jeb-home` fixture BY CONSTRUCTION (no KSP launch).

WHY THIS EXISTS. `career-earned-ksc` was harvested on 2026-08-20, before a crewed recovery
wrote a `KerbalRecovered` ledger row (2026-09-23, before 1.0.0), so its Jebediah Kerman reads
held by the 'Jumping Flea' flight for ever although that ship was recovered at UT 348.08.
RW-29 needs him home between two flights: only then is his stand-in no longer needed.

WHAT IT IS. `career-earned-ksc` plus that ONE row, as
`CrewRecoveryReservationClose.BuildClosureRows` writes it today, at the recovery's own UT and
tagged to the recovered recording. Every other byte is the base's. Old saves are not repaired
in the mod: a career from before 1.0 loads best effort.

Run `python harness/tools/build_career_earned_ksc_jeb_home.py` to (re)write the fixture and
`--check` to re-derive and compare byte for byte;
`harness/lib/test_career_earned_ksc_jeb_home.py` runs the check in process.

Stdlib only; ASCII only; no em dashes.
"""
from __future__ import annotations

import argparse
import os
import shutil
import sys

_HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
BASE_DIR = os.path.join(_HARNESS_ROOT, "fixtures", "saves", "career-earned-ksc")
TARGET_DIR = os.path.join(_HARNESS_ROOT, "fixtures", "saves", "career-earned-ksc-jeb-home")
LEDGER = "Parsek/GameState/ledger.pgld"

RECOVERY_UT = "348.07999999997338"
RECOVERED_RECORDING_ID = "5436a7e8840b4c5885afcbaedc9dc037"
ACTION_ID = "act_2f6b1d8c4e3a4957b0a1c9d8e7f60512"
ROW = [
    "GAME_ACTION",
    "{",
    "\tut = " + RECOVERY_UT,
    "\ttype = 34",
    "\tactionId = " + ACTION_ID,
    "\trecordingId = " + RECOVERED_RECORDING_ID,
    "\tseq = 6",
    "\tkerbalName = Jebediah Kerman",
    "\tkerbalRole = Pilot",
    "}",
]


def _read(path: str) -> bytes:
    with open(path, "rb") as fh:
        return fh.read()


def derive_ledger(base: bytes) -> bytes:
    """The base ledger with the row appended; line endings and every other byte stay."""
    assert b"type = 34" not in base, "the base already carries a KerbalRecovered row"
    assert b"\tut = " + RECOVERY_UT.encode("ascii") + b"\r\n\ttype = 31\r\n" in base, \
        "the base recovery moved"
    assert base.endswith(b"}\r\n")
    return base + "".join(line + "\r\n" for line in ROW).encode("ascii")


def expected_files() -> dict:
    """{relative path: bytes} of every file the fixture must contain."""
    files = {}
    for dirpath, _dirnames, filenames in os.walk(BASE_DIR):
        for name in filenames:
            path = os.path.join(dirpath, name)
            files[os.path.relpath(path, BASE_DIR).replace(os.sep, "/")] = _read(path)
    files[LEDGER] = derive_ledger(files[LEDGER])
    return files


def check() -> list:
    """Differences between a fresh derivation and the committed fixture (empty = OK)."""
    expected = expected_files()
    problems = []
    found = set()
    for dirpath, _dirnames, filenames in os.walk(TARGET_DIR):
        for name in filenames:
            path = os.path.join(dirpath, name)
            rel = os.path.relpath(path, TARGET_DIR).replace(os.sep, "/")
            found.add(rel)
            if rel not in expected:
                problems.append("unexpected file in fixture: %s" % rel)
            elif _read(path) != expected[rel]:
                problems.append("%s differs from a fresh derivation" % rel)
    problems += ["missing %s" % rel for rel in sorted(set(expected) - found)]
    return problems


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("--check", action="store_true",
                        help="re-derive and compare against the committed fixture; exit 1 on drift")
    args = parser.parse_args(argv)
    if args.check:
        problems = check()
        for problem in problems:
            print("DRIFT: " + problem)
        print("career-earned-ksc-jeb-home: %s" % ("%d problem(s)" % len(problems) if problems else "OK"))
        return 1 if problems else 0
    shutil.rmtree(TARGET_DIR, ignore_errors=True)
    files = expected_files()
    for rel, data in files.items():
        path = os.path.join(TARGET_DIR, rel)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as fh:
            fh.write(data)
    print("wrote %s (%d files)" % (TARGET_DIR, len(files)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
