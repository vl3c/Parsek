#!/usr/bin/env python3
"""Derive the committed `career-pad-craft-funding-mods` fixture from `career-pad-craft` BY CONSTRUCTION.

WHY THIS FIXTURE EXISTS. The lane FMP-1 (todo CALENDAR-MODS-MONEY) plays a career with State
Funding, Bureaucracy and Mission Controller 3 through three budget periods, and neither calendar
can be set up from the command seam:

  - State Funding asks for a government in a window of its own at the first Space Center visit of a
    save without its data, and pays nothing before the answer. So the save carries that data.
  - Its budget period is a quarter of a Kerbin year and Bureaucracy's is 30 days, and a replay in
    orbit has to be under way when a period ends. So both are set to nine minutes: State Funding's in
    the save's difficulty settings, Bureaucracy's in the settings file it keeps in the save folder.

Bureaucracy's own data is NOT in the save: its first budget is then the one a player gets who installs
the mod into a career, which takes the funds and pays them back (`BureaucracyProbePatch`).

THE DERIVATION. `career-pad-craft`'s `persistent.sfs` with two nodes added and nothing changed,
its `persistent.loadmeta` byte for byte, and one new file, `BureaucracySettings.cfg`.

THE PERIODS. A Kerbin year (the mod reads the orbit's period, 9203544.6 s) over 17043 periods is
540.02 s; 0.025 of a 21600 s solar day is 540 s. So both pay at 540, 1080 and 1620.

THE MONEY. State Funding pays (opinion + confidence) / 10000 x 10M x 0.2 x multiplier / (periods / 4)
for the government USSK, and halves both numbers in every review: with 8000 each and the multiplier
10 the first three reviews pay a few thousand funds, each less than the one before.

WHAT IS NOT COPIED. `AddOns/` (a DistantObject settings file): the hosted lane is seam-only.

Run `python harness/tools/build_career_pad_craft_funding_mods.py` to (re)write the fixture and
`--check` to re-derive and compare against the committed bytes;
`harness/lib/test_career_pad_craft_funding_mods.py` runs the check in-process.
"""
from __future__ import annotations

import argparse
import os
import sys

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SOURCE_DIR = os.path.join(HARNESS_ROOT, "fixtures", "saves", "career-pad-craft")
TARGET_DIR = os.path.join(HARNESS_ROOT, "fixtures", "saves", "career-pad-craft-funding-mods")
SAVE = "persistent.sfs"
LOADMETA = "persistent.loadmeta"
BUREAUCRACY_SETTINGS = "BureaucracySettings.cfg"

PERIODS_PER_YEAR = 17043
BUDGET_DAYS = "0.025"

# State Funding Continued 0.6.19.1: `StateFundingSettings` (public fields by name) and
# `InstanceData` under its scenario, written as `ConfigNode.CreateConfigFromObject` writes them. One
# past review of period 0 stands for the answer to the government window.
STATE_FUNDING_PARAMETERS = """\t\tStateFundingSettings
\t\t{
\t\t\tenabled = True
\t\t\tbudgetPeriodsPerYear = %d
\t\t\tstopWarpAtBudgetPeriod = False
\t\t\tstopWarpOnNewYear = False
\t\t\tmultiplier = 10
\t\t}
""" % PERIODS_PER_YEAR

STATE_FUNDING_SCENARIO = """\tSCENARIO
\t{
\t\tname = StateFundingScenario
\t\tscene = 5, 6, 7, 8
\t\tSTATEFUNDINGSCENARIO
\t\t{
\t\t\tgovName = USSK
\t\t\tpo = 8000
\t\t\tsc = 8000
\t\t\tReviews
\t\t\t{
\t\t\t\tItem
\t\t\t\t{
\t\t\t\t\tfinalPO = 8000
\t\t\t\t\tfinalSC = 8000
\t\t\t\t\tpo = 8000
\t\t\t\t\tpastReview = True
\t\t\t\t\tsc = 8000
\t\t\t\t\tyear = 0
\t\t\t\t}
\t\t\t}
\t\t}
\t}
"""

# (text to put in, the unique line it goes in front of).
INSERTIONS = (
    (STATE_FUNDING_PARAMETERS, "\t\tTC\n\t\t{\n"),
    (STATE_FUNDING_SCENARIO, "\tSCENARIO\n\t{\n\t\tname = ROCScenario\n"),
)

# Bureaucracy 1.8.14's defaults (`SettingsClass`), except the budget period, the warp stop (its stock
# alarm would hold the lane's warp) and the random events. The mod reads a missing key as 0 or
# False, so every key is here; its own auto balance scales the costs to the period.
BUREAUCRACY_VALUES = (
    ("Version", "1.7"),
    ("AutoBalanceSettings", "True"),
    ("ShowKCTWarning", "True"),
    ("ContractInterceptorEnabled", "True"),
    ("HandleKSCUpgrades", "True"),
    ("HandleScience", "True"),
    ("StopTimeWarp", "False"),
    ("UseItOrLoseIt", "False"),
    ("HardModeEnabled", "False"),
    ("RepDecayEnabled", "False"),
    ("RepDecayPercent", "0"),
    ("AstronautTrainingEnabled", "True"),
    ("RandomEventsEnabled", "False"),
    ("RandomEventChance", "0.025"),
    ("RetirementEnabled", "True"),
    ("RetirementExtensionFactor", "0.33"),
    ("MinimumTerm", "1"),
    ("MaximumTerm", "5"),
    ("BaseTrainingFee", "60000"),
    ("TimeBetweenBudgetsDays", BUDGET_DAYS),
    ("RepToFundsMultiplier", "2227"),
    ("ScienceToFundsMultiplier", "1000"),
    ("AdminFacilityBaseCost", "4000"),
    ("AstronautComplexBaseCost", "2000"),
    ("MissionControlBaseCost", "6000"),
    ("SPHBaseCost", "8000"),
    ("TrackingStationBaseCost", "4000"),
    ("RndBaseCost", "8000"),
    ("VABBaseCost", "8000"),
    ("ObservatoryCost", "5000"),
    ("ModFacilityBaseCost", "5000"),
    ("BaseLaunchCostSPH", "100"),
    ("BaseLaunchCostVAB", "1000"),
    ("CrewBaseWage", "1000"),
    ("LongTermMissionBonusPerYear", "10000"),
    ("LongTermMissionBonusPerDay", "30"),
    ("BaseStrikesBeforeKerbalQuits", "10"),
    ("StrikeMemoryMonths", "6"),
    ("DeadKerbalRepPenaltyPercent", "25"),
    ("SuppressMessages", "False"),
)


def _read(path: str) -> bytes:
    with open(path, "rb") as fh:
        return fh.read()


def derive_save(source: str) -> str:
    for text, before in INSERTIONS:
        if source.count(before) != 1:
            raise SystemExit("expected exactly one %r in %s" % (before, SOURCE_DIR))
        source = source.replace(before, text + before)
    return source


def derive_all() -> dict:
    return {
        SAVE: derive_save(_read(os.path.join(SOURCE_DIR, SAVE)).decode("utf-8")).encode("utf-8"),
        LOADMETA: _read(os.path.join(SOURCE_DIR, LOADMETA)),
        BUREAUCRACY_SETTINGS: "".join("%s = %s\n" % kv for kv in BUREAUCRACY_VALUES).encode("utf-8"),
    }


def check() -> list:
    """Differences between a fresh derivation and the committed bytes (empty = OK)."""
    problems = []
    derived = derive_all()
    for name, data in derived.items():
        path = os.path.join(TARGET_DIR, name)
        if not os.path.isfile(path):
            problems.append("missing %s" % path)
        elif _read(path) != data:
            problems.append("%s differs from a fresh derivation" % path)
    for name in sorted(os.listdir(TARGET_DIR)) if os.path.isdir(TARGET_DIR) else []:
        if name not in derived:
            problems.append("unexpected file in fixture: %s" % name)
    return problems


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("--check", action="store_true",
                        help="re-derive and compare against the committed fixture; exit 1 on drift")
    args = parser.parse_args(argv)
    if args.check:
        problems = check()
        for p in problems:
            print("DRIFT: " + p)
        print("career-pad-craft-funding-mods: %s"
              % ("OK" if not problems else "%d problem(s)" % len(problems)))
        return 1 if problems else 0
    os.makedirs(TARGET_DIR, exist_ok=True)
    for name, data in derive_all().items():
        with open(os.path.join(TARGET_DIR, name), "wb") as fh:
            fh.write(data)
        print("wrote %s (%d bytes)" % (os.path.join(TARGET_DIR, name), len(data)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
