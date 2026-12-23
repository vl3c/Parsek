#!/usr/bin/env python3
"""Derive the committed `gs2-orbital-stack-career-station` fixture BY CONSTRUCTION (no KSP launch).

WHY THIS FIXTURE EXISTS. Todo CONTRACT-TARGET-SHIP-LOST-AFTER-REWIND: a stock station / base /
satellite contract that names an existing ship stores the ship's guid and part ids
(`SpecificVesselParameter`), and after a rewind the ship is a ghost, then a re-spawn under fresh
ids. The fix is two Harmony prefixes (`Source/Parsek/Patches/ContractVesselIdentityPatches.cs`)
that no headless test can show attached. No committed fixture held a `SpecificVesselParameter`,
so this one is the host of lane `CT-6-station-contract-follows-ship-after-rewind`.

THE DERIVATION. `gs2-orbital-stack` (SANDBOX, one crewed `Kerbal X` in a ~106 km Kerbin orbit, no
recordings, UT 416.9) put through `build_route_career`'s own career conversion (`build_sfs`,
`build_loadmeta`: game mode, PARAMETERS, the career scenarios, 32 tech nodes, top-level
facilities, KSC debris removed), then ONE `CONTRACT` node added to the empty `CONTRACTS` block:
an Offered `StationContract` asking to expand that ship.

THE CONTRACT NODE IS WRITTEN FROM STOCK'S OWN SAVE CODE (KSP 1.12.5 decompile), not harvested:
  - keys and order: `Contract.Save`, `StationContract.OnSave`, `ContractParameter.Save` (every
    parameter here sets `DisableOnStateChange = false`) and each parameter's `OnSave`;
  - parameters and order: `StationContract.Generate` with `contextual = true` and no side request:
    SpecificVesselParameter, VesselSystemsParameter (requireNew false, so no launchID),
    CrewCapacityParameter, StabilityParameter(10), LocationAndSituationParameter;
  - `capacity` 8: Generate's Trivial value, 5 + the ship's crew capacity (3);
  - `targetVesselID`, `targetVesselName`, `targetVesselPartCount` and `partIDs` read off the
    fixture's own VESSEL node, the part ids last part first (`VesselUtilities.GetPartIDList`).
Chosen, not derived: the guid (a fixed uuid5), the seed, the agent and the time spans (those of
CT-3's stock node), the reward amounts, and the two display nouns (stock writes them localized;
nothing reads them back but the title text). Prestige is Trivial because a career at reputation 0
withdraws a surplus Significant or Exceptional offer. `MeetRequirements` needs only Kerbin's Orbit
milestone, which the source's ProgressTracking has.

Stock's own acceptance of the node is what the lane's first steps check: it loads the save, names
the contract by guid and accepts it.

Run `python harness/tools/build_gs2_orbital_stack_career_station.py` to (re)write the fixture and
`--check` to compare the committed bytes with a fresh derivation;
`harness/lib/test_gs2_orbital_stack_career_station.py` runs the check in-process.

Stdlib only; ASCII only; no em dashes.
"""
from __future__ import annotations

import argparse
import os
import sys

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import build_route_career as _career  # noqa: E402

_recipe = _career._recipe

SOURCE = "gs2-orbital-stack"
TARGET = "gs2-orbital-stack-career-station"
SFS, LOADMETA = _career.SFS, _career.LOADMETA
DESCRIPTION = ("Parsek autotest fixture (file-constructed: %s converted to CAREER with one Offered "
               "StationContract by harness/tools/build_gs2_orbital_stack_career_station.py)." % SOURCE)
# The source's landed pad debris, dropped by the career conversion (its edit 7a).
KSC_DEBRIS = 3

CONTRACT_GUID = "9d0f2a57-3b7e-5c0e-8a53-6f1f0c2b7d41"
CONTRACT_TYPE = "StationContract"
SHIP_NAME = "Kerbal X"
CREW_CAPACITY = 8
TIME_EXPIRY = 43200
TIME_DEADLINE = 18403200
KERBIN = 1


def _ship(lines):
    """The one `Kerbal X` VESSEL node span of FLIGHTSTATE."""
    flight = _career._top_node(lines, "FLIGHTSTATE")
    ships = [n for n in _recipe.child_nodes(lines, flight, "VESSEL")
             if _recipe.get_value(lines, n, "name") == SHIP_NAME
             and _recipe.get_value(lines, n, "sit") == "ORBITING"]
    if len(ships) != 1:
        raise SystemExit("expected one orbiting %s, found %d" % (SHIP_NAME, len(ships)))
    return ships[0]


def ship_ids(lines):
    """(vessel guid, part flightIDs in save order) of the ship."""
    ship = _ship(lines)
    parts = [_recipe.get_value(lines, p, "uid") for p in _recipe.child_nodes(lines, ship, "PART")]
    if not parts or None in parts or len(set(parts)) != len(parts):
        raise SystemExit("the ship's part uids are missing or repeat")
    return _recipe.get_value(lines, ship, "pid"), parts


def _param(name, *values):
    head = ["name = " + name, "state = Incomplete", "disableOnStateChange = False",
            "values = 0,0,0,0,0"]
    return ["PARAM", "{"] + ["\t" + v for v in head + list(values)] + ["}"]


def contract_lines(lines):
    """The CONTRACT node, at ContractSystem's depth."""
    guid, parts = ship_ids(lines)
    flight = _career._top_node(lines, "FLIGHTSTATE")
    expire = int(round(float(_recipe.get_value(lines, flight, "UT")))) + TIME_EXPIRY
    body = [
        "guid = " + CONTRACT_GUID,
        "type = " + CONTRACT_TYPE,
        "prestige = 0",
        "seed = 296452091",
        "state = Offered",
        "viewed = Seen",
        "agent = O.M.B. Demolition Enterprises",
        "agentName = O.M.B. Demolition Enterprises",
        "deadlineType = Floating",
        "expiryType = Floating",
        "values = %d,%d,20000,60000,20000,0,10,5,%d,0,0,0" % (TIME_EXPIRY, TIME_DEADLINE, expire),
        "targetBody = %d" % KERBIN,
        "capacity = %d" % CREW_CAPACITY,
        "contextual = True",
    ]
    body += _param("SpecificVesselParameter",
                   "TargetBody = %d" % KERBIN,
                   "targetVesselID = " + guid,
                   "targetVesselPartCount = %d" % len(parts),
                   "targetVesselName = " + SHIP_NAME,
                   "targetVesselSituation = ORBITING",
                   "partIDs = " + "|".join(reversed(parts)))
    body += _param("VesselSystemsParameter",
                   "typeString = space station",
                   "mannedStatus = 2",
                   "requireNew = False",
                   "checkModuleTypes = Antenna|Generator|Dock",
                   "checkModuleDescriptions = has an antenna|can generate power|has a docking port")
    body += _param("CrewCapacityParameter", "targetCapacity = %d" % CREW_CAPACITY)
    body += _param("StabilityParameter", "holdSeconds = 10")
    body += _param("LocationAndSituationParameter",
                   "targetBody = %d" % KERBIN,
                   "targetSituation = ORBITING",
                   "noun = space station",
                   "finalObjective = False")
    return ["\t\t\tCONTRACT", "\t\t\t{"] + ["\t\t\t\t" + l for l in body] + ["\t\t\t}"]


def _contracts_block(lines):
    system = _recipe._scenario_node(lines, "ContractSystem")
    if system is None:
        raise SystemExit("no ContractSystem SCENARIO")
    blocks = _recipe.child_nodes(lines, system, "CONTRACTS")
    if len(blocks) != 1:
        raise SystemExit("ContractSystem holds %d CONTRACTS nodes" % len(blocks))
    return blocks[0]


def build_sfs(src, base):
    known = _career.EXPECTED_KSC_DEBRIS
    if SOURCE in known:
        raise SystemExit("build_route_career already converts %s" % SOURCE)
    known[SOURCE] = KSC_DEBRIS
    try:
        out = _career.build_sfs(SOURCE, src, base)
    finally:
        del known[SOURCE]
    _recipe.set_top_value(out, "Title", TARGET + " (CAREER)")
    _recipe.set_top_value(out, "Description", DESCRIPTION)
    block = _contracts_block(out)
    if block[1] - block[0] != 3:
        raise SystemExit("the CONTRACTS block of fresh-career is not empty")
    out[block[1] - 1:block[1] - 1] = contract_lines(out)
    return out


def build_all():
    """{relative path: bytes} of the two files the fixture holds (no AddOns, like the other
    fixtures derived from this source)."""
    base_sfs, _ = _career.read_text(_career._path(_career.BASE_NAME, SFS))
    base_meta, _ = _career.read_text(_career._path(_career.BASE_NAME, LOADMETA))
    src, nl = _career.read_text(_career._path(SOURCE, SFS))
    meta, meta_nl = _career.read_text(_career._path(SOURCE, LOADMETA))
    return {SFS: _career.render_text(build_sfs(src, base_sfs), nl),
            LOADMETA: _career.render_text(_career.build_loadmeta(meta, base_meta), meta_nl)}


def verify(lines):
    """Post-conditions the lane depends on, read from the built save."""
    problems = list(_career.verify_sfs(lines))
    contracts = _recipe.child_nodes(lines, _contracts_block(lines), "CONTRACT")
    if len(contracts) != 1:
        return problems + ["%d CONTRACT nodes" % len(contracts)]
    node = contracts[0]
    for key, want in (("guid", CONTRACT_GUID), ("type", CONTRACT_TYPE), ("state", "Offered"),
                      ("prestige", "0"), ("contextual", "True")):
        if _recipe.get_value(lines, node, key) != want:
            problems.append("contract %s is %r" % (key, _recipe.get_value(lines, node, key)))
    params = {_recipe.get_value(lines, p, "name"): p for p in _recipe.child_nodes(lines, node, "PARAM")}
    target = params.get("SpecificVesselParameter")
    if target is None:
        return problems + ["no SpecificVesselParameter"]
    guid, parts = ship_ids(lines)
    if _recipe.get_value(lines, target, "targetVesselID") != guid:
        problems.append("the contract does not name the ship's guid")
    if sorted(_recipe.get_value(lines, target, "partIDs").split("|")) != sorted(parts):
        problems.append("the contract does not name the ship's parts")
    if _recipe.get_value(lines, target, "targetVesselPartCount") != str(len(parts)):
        problems.append("wrong part count")
    expire = float(_recipe.get_value(lines, node, "values").split(",")[8])
    ut = float(_recipe.get_value(lines, _career._top_node(lines, "FLIGHTSTATE"), "UT"))
    if expire < ut + 3600.0:
        problems.append("the offer expires within an hour of the save clock")
    kerbin = _recipe._scenario_node(lines, "ProgressTracking")
    text = [l.strip() for l in lines[kerbin[0]:kerbin[1]]]
    if "Orbit" not in text[text.index("Kerbin"):]:
        problems.append("no Kerbin Orbit milestone: StationContract.MeetRequirements fails")
    return problems


def check():
    """Differences between a fresh derivation and the committed bytes (empty = OK)."""
    want, target = build_all(), _career._path(TARGET)
    have = sorted(os.path.relpath(os.path.join(d, n), target)
                  for d, _, names in os.walk(target) for n in names)
    problems = [] if have == sorted(want) else ["files are %r, expected %r" % (have, sorted(want))]
    for rel, data in want.items():
        path = os.path.join(target, rel)
        if os.path.isfile(path):
            with open(path, "rb") as fh:
                if fh.read() != data:
                    problems.append("%s differs from a fresh derivation" % rel)
    return problems


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.split("\n", 1)[0])
    parser.add_argument("--check", action="store_true",
                        help="compare the committed fixture with a fresh derivation; exit 1 on drift")
    args = parser.parse_args(argv)
    files = build_all()
    problems = verify(files[SFS].decode("utf-8").replace("\r\n", "\n").split("\n"))
    if args.check:
        problems += check()
    for p in problems:
        print("FAIL: " + p)
    if problems:
        return 1
    if not args.check:
        os.makedirs(_career._path(TARGET), exist_ok=True)
        for rel, data in files.items():
            with open(_career._path(TARGET, rel), "wb") as fh:
                fh.write(data)
    print("%s: OK" % TARGET)
    return 0


if __name__ == "__main__":
    sys.exit(main())
