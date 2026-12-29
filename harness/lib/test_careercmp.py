"""Tests for careercmp.py, the pure comparer behind the careerCompare row.

Every save here is synthetic ConfigNode text built by ``_save`` from small
keyword overrides, so each case states exactly the one thing it changes.
"""

import copy
import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)

import careercmp  # noqa: E402
from careercmp import PairInput  # noqa: E402


def _node(name, body, indent=1):
    pad = "\t" * indent
    return "%s%s\n%s{\n%s%s}\n" % (pad, name, pad, body, pad)


def _vals(pairs, indent):
    pad = "\t" * indent
    return "".join("%s%s = %s\n" % (pad, k, v) for k, v in pairs)


def _vessel(name="Kerbal X", vtype="Ship", sit="ORBITING", crew=(), parts=1,
            lat=0.0, lon=0.0, alt=80000.0, orbit=None, pid="1", resources=(), stored=()):
    """``resources``: (name, amount) per tank; ``stored``: (part, variant, quantity)
    per STOREDPART, in one container on the first part."""
    orbit = orbit or {}
    o = {"SMA": 680000.0, "ECC": 0.01, "INC": 5.0, "LAN": 90.0, "LPE": 45.0,
         "MNA": 1.0, "EPH": 100.0, "REF": 1}
    o.update(orbit)
    body = _vals([("pid", "abc"), ("persistentId", pid), ("name", name),
                  ("type", vtype), ("sit", sit), ("lat", lat), ("lon", lon),
                  ("alt", alt)], 3)
    body += _node("ORBIT", _vals(sorted(o.items()), 4), 3)
    for i in range(parts):
        pvals = [("name", "mk1pod.v2")]
        if i == 0:
            pvals += [("crew", c) for c in crew]
        pbody = _vals(pvals, 4)
        if i == 0:
            for name, amount in resources:
                pbody += _node("RESOURCE", _vals([("name", name), ("amount", amount)], 5), 4)
            if stored:
                items = "".join(
                    _node("STOREDPART", _vals([("slotIndex", n), ("partName", p), ("quantity", q)]
                                              + ([("variantName", v)] if v else []), 7), 6)
                    for n, (p, v, q) in enumerate(stored))
                pbody += _node("MODULE", _vals([("name", "ModuleInventoryPart")], 5)
                               + _node("STOREDPARTS", items, 5), 4)
        body += _node("PART", pbody, 3)
    return _node("VESSEL", body, 2)


def _route(rid="r1", status="Paused", completed=0, skipped=0):
    return _node("ROUTE", _vals([("id", rid), ("status", status), ("completedCycles", completed),
                                 ("skippedCycles", skipped)], 3), 2)


def _ghost_vessel():
    body = _vals([("name", "Ghost: Kerbal X"), ("type", "Ship"), ("sit", "ORBITING")], 3)
    body += _node("PART", _vals([("name", "sensorBarometer")], 4), 3)
    return _node("VESSEL", body, 2)


def _kerbal(name, ktype="Crew", state="Available", trait="Pilot",
            career=("0 = Flight,Kerbin", "0 = Recover"), career_flight=1,
            flight_flight=1, extra=()):
    body = _vals([("name", name), ("type", ktype), ("trait", trait),
                  ("state", state)] + list(extra), 3)
    cl = _vals([("flight", career_flight)], 4) + "".join(
        "\t\t\t\t%s\n" % e for e in career)
    body += _node("CAREER_LOG", cl, 3)
    body += _node("FLIGHT_LOG", _vals([("flight", flight_flight)], 4), 3)
    return _node("KERBAL", body, 2)


DEFAULT_PROGRESS = (
    _node("FirstLaunch", _vals([("completed", 300.5)], 4), 3)
    + _node("RecordsSpeed", _vals([("completed", 800.0), ("record", 2500)], 4), 3)
    + _node("Kerbin", _vals([("reached", 550.0)], 4)
            + _node("Orbit", _vals([("completed", 2400.0)], 5)
                    + _node("crew", _vals([("crews", "Jebediah Kerman")], 6), 5), 4)
            + _node("Landing", _vals([("completedManned", 6000.0)], 5), 4), 3)
    + _node("Mun", _vals([("reached", 9000.0)], 4)
            + _node("Flyby", _vals([("completed", 9000.0)], 5), 4), 3)
)


def _save(funds=1000.0, sci=10.0, rep=5.0, techs=None, facilities=None,
          contracts=None, progress=None, kerbals=None, vessels=None, ut=5000.0,
          drop=(), alarms=None, routes=(), dormant=()):
    techs = techs if techs is not None else {"start": ["mk1pod.v2", "basicFin"],
                                             "basicRocketry": ["solidBooster.v2"]}
    facilities = facilities if facilities is not None else {
        "SpaceCenter/LaunchPad": 0.5, "SpaceCenter/Runway": 0}
    contracts = contracts if contracts is not None else [
        ("g-active", "PartTest", "Active"), ("g-done", "CollectScience", "Completed"),
        ("g-offer", "PlantFlag", "Offered")]
    progress = progress if progress is not None else DEFAULT_PROGRESS
    kerbals = kerbals if kerbals is not None else [
        _kerbal("Jebediah Kerman"), _kerbal("Valentina Kerman", career_flight=2)]
    vessels = vessels if vessels is not None else [_vessel()]
    out = "GAME\n{\n\tversion = 1.12.5\n"
    if "Funding" not in drop:
        out += _node("SCENARIO", _vals([("name", "Funding"), ("funds", funds)], 2))
    if "ResearchAndDevelopment" not in drop:
        body = _vals([("name", "ResearchAndDevelopment"), ("sci", sci)], 2)
        for tid, parts in techs.items():
            body += _node("Tech", _vals([("id", tid), ("state", "Available")]
                                        + [("part", p) for p in parts], 3), 2)
        body += _node("Tech", _vals([("id", "unbought"), ("state", "Unavailable")], 3), 2)
        out += _node("SCENARIO", body)
    if "Reputation" not in drop:
        out += _node("SCENARIO", _vals([("name", "Reputation"), ("rep", rep)], 2))
    if "ScenarioUpgradeableFacilities" not in drop:
        body = _vals([("name", "ScenarioUpgradeableFacilities")], 2)
        for name, lvl in facilities.items():
            body += _node(name, _vals([("lvl", lvl)], 3), 2)
        out += _node("SCENARIO", body)
    if "ContractSystem" not in drop:
        cs = ""
        for guid, ctype, state in contracts:
            nname = "CONTRACT_FINISHED" if state in ("Completed", "Failed") else "CONTRACT"
            cs += _node(nname, _vals([("guid", guid), ("type", ctype), ("state", state)], 4)
                        + _node("PARAM", _vals([("state", "Incomplete")], 5), 4), 3)
        out += _node("SCENARIO", _vals([("name", "ContractSystem")], 2)
                     + _node("CONTRACTS", cs, 2))
    if "ProgressTracking" not in drop:
        out += _node("SCENARIO", _vals([("name", "ProgressTracking")], 2)
                     + _node("Progress", progress, 2))
    if alarms is not None:
        out += _node("SCENARIO", _vals([("name", "AlarmClockScenario")], 2)
                     + _node("ALARMS", "".join(alarms), 2))
    if "ParsekScenario" not in drop:
        out += _node("SCENARIO", _vals([("name", "ParsekScenario")], 2)
                     + (_node("ROUTES", "".join(routes), 2) if routes else "")
                     + (_node("DORMANT_ROUTES", "".join(dormant), 2) if dormant else ""))
    if "FLIGHTSTATE" not in drop:
        out += _node("FLIGHTSTATE", _vals([("UT", ut)], 2) + "".join(vessels))
    if "ROSTER" not in drop:
        out += _node("ROSTER", "".join(kerbals))
    return out + "}\n"


def _alarm(aid="11", title="burn", ut=9000.0, ship="1", triggered="False",
           atype="AlarmTypeRaw"):
    return _node("ALARM", _vals([("type", atype), ("id", aid), ("title", title),
                                 ("description", ""), ("ut", ut), ("triggered", triggered),
                                 ("vesselId", ship)], 4), 3)


def _cmp(ref_kwargs=None, cand_kwargs=None, tolerances=None):
    return careercmp.compare_careers(_save(**(ref_kwargs or {})),
                                     _save(**(cand_kwargs or {})), tolerances)


class AlarmsTests(unittest.TestCase):
    """The alarms facet: a rewind keeps every alarm (owner ruling 2026-12-29)."""

    def _alarms(self, ref, cand, **cand_kwargs):
        cmp = _cmp({"alarms": ref}, dict(cand_kwargs, alarms=cand))
        self.assertEqual([], cmp.parse_errors)
        others = [m for f, ms in cmp.mismatches.items() if f != careercmp.FACET_ALARMS for m in ms]
        self.assertEqual([], others)
        return cmp, cmp.mismatches[careercmp.FACET_ALARMS]

    def test_the_same_alarms_are_clean_and_counted(self):
        cmp, found = self._alarms([_alarm(), _alarm("12", ship="0")],
                                  [_alarm("12", ship="0"), _alarm(ut=9000.4)])
        self.assertEqual([], found)
        self.assertEqual(2, cmp.compared[careercmp.FACET_ALARMS])

    def test_the_ship_is_compared_by_name_because_a_returned_ship_has_a_fresh_pid(self):
        _, found = self._alarms([_alarm(ship="1")], [_alarm(ship="77")],
                                vessels=[_vessel(pid="77")])
        self.assertEqual([], found)

    def test_an_alarm_on_no_ship_and_one_on_a_ship_that_is_gone_are_told_apart(self):
        _, found = self._alarms([_alarm("11"), _alarm("12")],
                                [_alarm("11", ship="0"), _alarm("12", ship="88")])
        self.assertEqual(["alarms 11.ship: ref=Kerbal X cand=<none>",
                          "alarms 12.ship: ref=Kerbal X cand=<missing>"], found)

    def test_a_lost_an_extra_and_a_changed_alarm(self):
        _, found = self._alarms(
            [_alarm("11"), _alarm("12"), _alarm("13", title="old")],
            [_alarm("12", ut=9002.0, triggered="True"), _alarm("13", title="new"),
             _alarm("14", title="extra")])
        self.assertEqual(["alarms 11: ref=burn cand=missing",
                          "alarms 12.triggered: ref=False cand=True",
                          "alarms 12.ut: ref=9000 cand=9002",
                          "alarms 13.title: ref=old cand=new",
                          "alarms 14: ref=missing cand=extra"], found)

    def test_an_alarm_clock_in_one_save_only_is_a_mismatch(self):
        self.assertEqual(0, _cmp().compared[careercmp.FACET_ALARMS])
        cmp = _cmp({"alarms": [_alarm()]}, {})
        self.assertEqual(["alarms scenario AlarmClockScenario: ref=present cand=missing"],
                         cmp.mismatches[careercmp.FACET_ALARMS])


class CompareCareersTests(unittest.TestCase):
    def test_identical_saves_are_clean_and_count_what_they_compared(self):
        cmp = _cmp()
        self.assertEqual([], cmp.all_mismatches())
        self.assertEqual([], cmp.parse_errors)
        self.assertEqual(1, cmp.compared["pools.funds"])
        self.assertEqual(2, cmp.compared["techs"])
        self.assertEqual(2, cmp.compared["facilities"])
        self.assertEqual(2, cmp.compared["contracts"])  # the Offered one is not compared
        # FirstLaunch, RecordsSpeed, Kerbin, Kerbin/Orbit, Kerbin/Landing, Mun, Mun/Flyby
        self.assertEqual(7, cmp.compared["milestones"])
        self.assertEqual(7, cmp.compared["milestones.ut"])
        self.assertEqual(2, cmp.compared["kerbals"])
        self.assertEqual(2, cmp.compared["kerbals.careerLog"])
        self.assertEqual(1, cmp.compared["vessels"])
        self.assertEqual(1, cmp.compared["ghostVessels"])

    def test_pools_respect_tolerances_and_overrides(self):
        cmp = _cmp(cand_kwargs={"funds": 1000.9, "sci": 10.005, "rep": 5.02})
        self.assertEqual([], cmp.mismatches["pools.funds"])
        self.assertEqual([], cmp.mismatches["pools.science"])
        self.assertEqual(["pools.reputation rep: ref=5 cand=5.02 (diff=0.02 tol=0.01)"],
                         cmp.mismatches["pools.reputation"])
        cmp = _cmp(cand_kwargs={"funds": 1000.9}, tolerances={"pools.funds": 0.5})
        self.assertEqual(1, len(cmp.mismatches["pools.funds"]))
        self.assertTrue(cmp.mismatches["pools.funds"][0].startswith(
            "pools.funds funds: ref=1000 cand=1000.9"))

    def test_techs_set_and_parts(self):
        cmp = _cmp(cand_kwargs={"techs": {"start": ["mk1pod.v2"], "survivability": []}})
        self.assertEqual(
            ["techs basicRocketry: ref=Available cand=missing",
             "techs start.parts: ref=+['basicFin'] cand=+[]",
             "techs survivability: ref=missing cand=Available"],
            cmp.mismatches["techs"])
        self.assertEqual(3, cmp.compared["techs"])

    def test_facilities(self):
        cmp = _cmp(cand_kwargs={"facilities": {"SpaceCenter/LaunchPad": 1.0}})
        self.assertEqual(["facilities SpaceCenter/LaunchPad.lvl: ref=0.5 cand=1",
                          "facilities SpaceCenter/Runway: ref=0 cand=missing"],
                         cmp.mismatches["facilities"])

    def test_contracts_compare_settled_states_only(self):
        cand = [("g-active", "PartTest", "Completed"),
                ("g-offer2", "PlantFlag", "Offered"),
                ("g-new", "RecoverAsset", "Declined")]
        cmp = _cmp(cand_kwargs={"contracts": cand})
        self.assertEqual(
            ["contracts g-active: ref=PartTest/Active cand=PartTest/Completed",
             "contracts g-done: ref=CollectScience/Completed cand=missing",
             "contracts g-new: ref=missing cand=RecoverAsset/Declined"],
            cmp.mismatches["contracts"])
        self.assertTrue(any("unsettled" in i and "'Offered': 1" in i for i in cmp.info))

    def test_offered_churn_alone_is_never_a_mismatch(self):
        ref = [("a", "PlantFlag", "Offered"), ("b", "PartTest", "OfferExpired")]
        cand = [("c", "Survey", "Offered"), ("d", "Survey", "Withdrawn")]
        cmp = _cmp({"contracts": ref}, {"contracts": cand})
        self.assertEqual([], cmp.mismatches["contracts"])
        self.assertEqual(0, cmp.compared["contracts"])

    def test_missing_body_nodes_name_the_body(self):
        progress = (_node("FirstLaunch", _vals([("completed", 300.5)], 4), 3)
                    + _node("RecordsSpeed", _vals([("completed", 800.0)], 4), 3))
        cmp = _cmp(cand_kwargs={"progress": progress})
        self.assertEqual(
            ["milestones Kerbin: ref=present cand=missing (body node; 2 sub-milestone(s))",
             "milestones Mun: ref=present cand=missing (body node; 1 sub-milestone(s))"],
            cmp.mismatches["milestones"])
        self.assertIn("milestones body nodes: ref=['Kerbin', 'Mun'] cand=[]", cmp.info)

    def test_a_body_with_only_reached_is_still_a_body(self):
        ref = DEFAULT_PROGRESS + _node("Minmus", _vals([("reached", 10.0)], 4), 3)
        cmp = _cmp({"progress": ref})
        self.assertEqual(["milestones Minmus: ref=present cand=missing (body node)"],
                         cmp.mismatches["milestones"])

    def test_reached_and_complete_flags(self):
        cand = DEFAULT_PROGRESS.replace("completed = 800", "reached = 800")
        cmp = _cmp(cand_kwargs={"progress": cand})
        self.assertEqual(["milestones RecordsSpeed.complete: ref=yes cand=no"],
                         cmp.mismatches["milestones"])
        self.assertEqual([], cmp.mismatches["milestones.ut"])

    def test_milestone_ut_is_its_own_facet_with_a_tolerance(self):
        cand = DEFAULT_PROGRESS.replace("completed = 2400.0", "completed = 2400.9") \
            .replace("completed = 300.5", "completed = 0")
        cmp = _cmp(cand_kwargs={"progress": cand})
        self.assertEqual([], cmp.mismatches["milestones"])
        self.assertEqual(["milestones.ut FirstLaunch.completed: ref=300.5 cand=0"],
                         cmp.mismatches["milestones.ut"])

    def test_milestone_data_children_are_not_milestones(self):
        cmp = _cmp()
        self.assertNotIn("Kerbin/Orbit/crew", careercmp.extract_career(
            careercmp.saveparse.parse_sfs(_save()).root).milestones)
        self.assertEqual([], cmp.mismatches["milestones"])

    def test_kerbal_fields_and_experience(self):
        cand = [_kerbal("Jebediah Kerman", state="Assigned",
                        extra=[("experienceLevel", 1), ("experience", 2.5)]),
                _kerbal("Bob Kerman", trait="Scientist")]
        ref = [_kerbal("Jebediah Kerman", extra=[("experienceLevel", 1),
                                                 ("experience", 2.505)]),
               _kerbal("Valentina Kerman", career_flight=2)]
        cmp = _cmp({"kerbals": ref}, {"kerbals": cand})
        self.assertEqual(
            ["kerbals Bob Kerman: ref=missing cand=present",
             "kerbals Jebediah Kerman.state: ref=Available cand=Assigned",
             "kerbals Valentina Kerman: ref=present cand=missing"],
            cmp.mismatches["kerbals"])
        cand[0] = _kerbal("Jebediah Kerman", extra=[("experienceLevel", 1),
                                                    ("experience", 3.0)])
        cmp = _cmp({"kerbals": ref}, {"kerbals": cand})
        self.assertIn("kerbals Jebediah Kerman.experience: ref=2.505 cand=3",
                      cmp.mismatches["kerbals"])

    def test_career_log_is_a_separate_facet(self):
        cand = [_kerbal("Jebediah Kerman", career=("0 = Flight,Kerbin",), career_flight=0,
                        flight_flight=0),
                _kerbal("Valentina Kerman", career_flight=2)]
        cmp = _cmp(cand_kwargs={"kerbals": cand})
        self.assertEqual([], cmp.mismatches["kerbals"])
        self.assertEqual(
            ["kerbals.careerLog Jebediah Kerman/CAREER_LOG.flight: ref=1 cand=0",
             "kerbals.careerLog Jebediah Kerman/CAREER_LOG.entries: ref=2 cand=1 "
             "(first difference at #1: ref=0 = Recover cand=-)",
             "kerbals.careerLog Jebediah Kerman/FLIGHT_LOG.flight: ref=1 cand=0"],
            cmp.mismatches["kerbals.careerLog"])

    def test_random_kerbal_pool_is_not_compared(self):
        ref = [_kerbal("Jebediah Kerman"), _kerbal("Valentina Kerman", career_flight=2),
               _kerbal("Applicant A", ktype="Applicant")]
        cand = [_kerbal("Jebediah Kerman"), _kerbal("Valentina Kerman", career_flight=2),
                _kerbal("Rescue B", ktype="Unowned")]
        cmp = _cmp({"kerbals": ref}, {"kerbals": cand})
        self.assertEqual([], cmp.mismatches["kerbals"])
        self.assertEqual(2, cmp.compared["kerbals"])

    def test_vessel_orbit_and_tolerances_mna_epoch_ignored(self):
        cand = [_vessel(orbit={"SMA": 680500.0, "MNA": 3.0, "EPH": 9999.0,
                               "LAN": 90.05, "INC": 5.2})]
        cmp = _cmp(cand_kwargs={"vessels": cand})
        self.assertEqual(["vessels Kerbal X/Ship.INC: ref=5 cand=5.2"],
                         cmp.mismatches["vessels"])
        cmp = _cmp(cand_kwargs={"vessels": [_vessel(orbit={"SMA": 690000.0, "REF": 1})]})
        self.assertEqual(["vessels Kerbal X/Ship.SMA: ref=680000 cand=690000"],
                         cmp.mismatches["vessels"])
        cmp = _cmp(cand_kwargs={"vessels": [_vessel(orbit={"REF": 2})]})
        self.assertEqual(["vessels Kerbal X/Ship.REF: ref=1 cand=2"],
                         cmp.mismatches["vessels"])

    def test_lan_wraps_and_degenerate_angles_are_skipped(self):
        ref = [_vessel(orbit={"LAN": 359.98})]
        cand = [_vessel(orbit={"LAN": 0.02})]
        self.assertEqual([], _cmp({"vessels": ref}, {"vessels": cand}).mismatches["vessels"])
        ref = [_vessel(orbit={"INC": 0.0, "LAN": 10.0, "LPE": 10.0})]
        cand = [_vessel(orbit={"INC": 0.0, "LAN": 200.0, "LPE": 300.0})]
        self.assertEqual([], _cmp({"vessels": ref}, {"vessels": cand}).mismatches["vessels"])
        ref = [_vessel(orbit={"ECC": 0.0, "LPE": 10.0})]
        cand = [_vessel(orbit={"ECC": 0.0, "LPE": 300.0})]
        self.assertEqual([], _cmp({"vessels": ref}, {"vessels": cand}).mismatches["vessels"])
        cand = [_vessel(orbit={"LPE": 300.0})]
        self.assertEqual(["vessels Kerbal X/Ship.LPE: ref=45 cand=300"],
                         _cmp(cand_kwargs={"vessels": cand}).mismatches["vessels"])

    def test_landed_vessel_compares_position_not_orbit(self):
        ref = [_vessel(sit="LANDED", lat=-0.0972, lon=-74.557, alt=70.0,
                       orbit={"SMA": 100.0})]
        cand = [_vessel(sit="LANDED", lat=-0.0972, lon=-74.557, alt=73.0,
                        orbit={"SMA": 900.0})]
        self.assertEqual([], _cmp({"vessels": ref}, {"vessels": cand}).mismatches["vessels"])
        cand = [_vessel(sit="LANDED", lat=-0.2, lon=-74.557, alt=90.0)]
        self.assertEqual(["vessels Kerbal X/Ship.lat: ref=-0.0972 cand=-0.2",
                          "vessels Kerbal X/Ship.alt: ref=70 cand=90"],
                         _cmp({"vessels": ref}, {"vessels": cand}).mismatches["vessels"])

    def test_vessel_sit_crew_parts(self):
        cand = [_vessel(sit="SUB_ORBITAL", crew=("Jebediah Kerman",), parts=2)]
        self.assertEqual(
            ["vessels Kerbal X/Ship.sit: ref=ORBITING cand=SUB_ORBITAL",
             "vessels Kerbal X/Ship.crew: ref=[] cand=['Jebediah Kerman']",
             "vessels Kerbal X/Ship.parts: ref=1 cand=2"],
            _cmp(cand_kwargs={"vessels": cand}).mismatches["vessels"])

    def test_duplicate_names_pair_by_best_orbit_regardless_of_order_or_pid(self):
        low = {"SMA": 700000.0, "INC": 1.0}
        mid = {"SMA": 900000.0, "INC": 30.0}
        high = {"SMA": 12000000.0, "INC": 60.0}
        ref = [_vessel("P1", "Relay", orbit=low, pid="1"),
               _vessel("P1", "Relay", orbit=mid, pid="2"),
               _vessel("P1", "Relay", orbit=high, pid="3")]
        cand = [_vessel("P1", "Relay", orbit=high, pid="9"),
                _vessel("P1", "Relay", orbit=low, pid="8"),
                _vessel("P1", "Relay", orbit=mid, pid="7")]
        cmp = _cmp({"vessels": ref}, {"vessels": cand})
        self.assertEqual([], cmp.mismatches["vessels"])
        self.assertEqual(3, cmp.compared["vessels"])
        moved = dict(mid, SMA=910000.0)
        cand[2] = _vessel("P1", "Relay", orbit=moved, pid="7")
        self.assertEqual(["vessels P1/Relay#2.SMA: ref=900000 cand=910000"],
                         _cmp({"vessels": ref}, {"vessels": cand}).mismatches["vessels"])

    def test_vessel_on_one_side_only(self):
        cmp = _cmp(cand_kwargs={"vessels": [_vessel(), _vessel("Flea", "Probe")]})
        self.assertEqual(["vessels Flea/Probe: ref=0 vessel(s) cand=1 vessel(s)"],
                         cmp.mismatches["vessels"])
        self.assertEqual(2, cmp.compared["vessels"])

    def test_ghosts_and_space_objects_are_excluded_ghost_count_is_its_own_facet(self):
        cand = [_vessel(), _ghost_vessel(), _vessel("Ast. ABC-123", "SpaceObject")]
        cmp = _cmp(cand_kwargs={"vessels": cand})
        self.assertEqual([], cmp.mismatches["vessels"])
        self.assertEqual(["ghostVessels count: ref=0 cand=1"], cmp.mismatches["ghostVessels"])
        self.assertTrue(any("SpaceObject" in i and "cand=1" in i for i in cmp.info))

    def test_scenario_missing_both_sides_skips_one_side_mismatches(self):
        cmp = _cmp({"drop": ("Funding",)}, {"drop": ("Funding",)})
        self.assertIn("pools.funds", cmp.skipped)
        self.assertEqual([], cmp.mismatches["pools.funds"])
        self.assertEqual(0, cmp.compared["pools.funds"])
        cmp = _cmp(cand_kwargs={"drop": ("ProgressTracking",)})
        self.assertEqual(
            ["milestones scenario ProgressTracking: ref=present cand=missing"],
            cmp.mismatches["milestones"])
        self.assertEqual(
            ["milestones.ut scenario ProgressTracking: ref=present cand=missing"],
            cmp.mismatches["milestones.ut"])

    def test_parse_error_is_recorded(self):
        cmp = careercmp.compare_careers(_save(), _save()[:-3])
        self.assertTrue(cmp.parse_errors)
        self.assertTrue(cmp.parse_errors[0].startswith("candidate: "))

    def test_report_lines_are_ascii(self):
        cand = [_kerbal("Jebediah Kerman", career_flight=0)]
        cmp = _cmp(cand_kwargs={"kerbals": cand, "progress": "", "funds": 1.0})
        lines = careercmp.format_comparison(cmp)
        self.assertTrue(lines)
        for line in lines:
            self.assertTrue(line.isascii(), line)


CARGO = list(careercmp.OPT_IN_FACETS)


class OptInFacetTests(unittest.TestCase):
    """Tank contents, stored parts and supply routes, compared only when asked for."""

    def _cmp(self, ref, cand, also=CARGO, **kw):
        return careercmp.compare_careers(_save(**ref), _save(**cand), also=also, **kw)

    def test_a_block_that_does_not_ask_never_sees_them(self):
        c = self._cmp({"vessels": [_vessel(resources=[("LiquidFuel", 10)])], "routes": [_route()]},
                      {"vessels": [_vessel(stored=[("evaChute", "", 1)])]}, also=())
        self.assertEqual(c.all_mismatches(), [])
        self.assertEqual(set(c.compared), set(careercmp.FACETS))

    def test_tank_contents_by_resource_with_a_tolerance_and_no_electric_charge(self):
        ref = [_vessel(resources=[("LiquidFuel", 60), ("LiquidFuel", 40), ("Ore", 5), ("ElectricCharge", 200)])]
        same = [_vessel(resources=[("LiquidFuel", 100.05), ("Ore", 5), ("ElectricCharge", 3)])]
        self.assertEqual(self._cmp({"vessels": ref}, {"vessels": same}).all_mismatches(), [])
        c = self._cmp({"vessels": ref}, {"vessels": [_vessel(resources=[("LiquidFuel", 90)])]})
        self.assertEqual(c.all_mismatches(), [
            "vessels.resources Kerbal X/Ship.LiquidFuel: ref=100 cand=90",
            "vessels.resources Kerbal X/Ship.Ore: ref=5 cand=missing"])
        self.assertEqual(c.compared["vessels.resources"], 2)

    def test_stored_parts_count_units_not_slots_and_keep_variants_apart(self):
        ref = [_vessel(stored=[("evaChute", "", 2), ("evaScienceKit", "", 1), ("evaChute", "", 1)])]
        moved = [_vessel(stored=[("evaScienceKit", "", 1), ("evaChute", "", 3)])]
        self.assertEqual(self._cmp({"vessels": ref}, {"vessels": moved}).all_mismatches(), [])
        c = self._cmp({"vessels": ref}, {"vessels": [
            _vessel(stored=[("evaScienceKit", "White", 1), ("evaChute", "", 4)])]})
        self.assertEqual(c.all_mismatches(), [
            "vessels.storedParts Kerbal X/Ship.evaChute: ref=3 cand=4",
            "vessels.storedParts Kerbal X/Ship.evaScienceKit: ref=1 cand=0",
            "vessels.storedParts Kerbal X/Ship.evaScienceKit/White: ref=0 cand=1"])

    def test_routes_by_id_with_status_and_runs(self):
        c = self._cmp({"routes": [_route("a"), _route("b"), _route("c")]},
                      {"routes": [_route("a", status="Active", completed=2)], "dormant": [_route("b")]})
        self.assertEqual(c.all_mismatches(), [
            "routes a.status: ref=Paused cand=Active",
            "routes a.completedCycles: ref=0 cand=2",
            "routes b.held: ref=in use cand=dormant",
            "routes c: ref=present cand=missing"])
        self.assertEqual(c.compared["routes"], 3)

    def test_absent_sources(self):
        c = self._cmp({"drop": ("ParsekScenario", "FLIGHTSTATE")}, {"drop": ("ParsekScenario", "FLIGHTSTATE")})
        self.assertTrue(set(CARGO) <= set(c.skipped))
        c = self._cmp({}, {"drop": ("ParsekScenario",)})
        self.assertEqual(c.all_mismatches(), ["routes scenario ParsekScenario: ref=present cand=missing"])

    def test_validation_and_evaluation(self):
        good = _block(also=CARGO, minCompared={"routes": 1},
                      known=[{"facet": "vessels.storedParts", "todo": "X"}])
        self.assertEqual(careercmp.validate_career_compare_expectations(good), [])
        for bad in (_block(also=[]), _block(also="routes"), _block(also=["vessels"]),
                    _block(also=["routes", "routes"]), _block(minCompared={"routes": 1}),
                    _block(known=[{"facet": "routes", "todo": "X"}])):
            self.assertEqual(len(careercmp.validate_career_compare_expectations(bad)), 1, bad)
        ref = _save(vessels=[_vessel(stored=[("evaChute", "", 1)])], routes=[_route()])
        cand = _save(vessels=[_vessel(stored=[("evaChute", "", 2)])], routes=[_route()])
        def run(block):
            r, c = careercmp.declared_pairs({"careerCompare": block})[0]
            return careercmp.evaluate_career_compare(
                {"careerCompare": block}, [PairInput(r, c, ref, cand)])
        self.assertEqual(run(_block()).status, careercmp.STATUS_PASS)
        res = run(_block(also=CARGO))
        self.assertEqual(res.status, careercmp.STATUS_FAIL)
        self.assertIn("vessels.storedParts Kerbal X/Ship.evaChute: ref=1 cand=2", res.mismatches[0])
        self.assertEqual(run(good).status, careercmp.STATUS_PASS)


def _block(**over):
    block = {"gating": True,
             "pairs": [{"reference": "rwff1-ref", "candidate": "rwff1-cycle1"}]}
    block.update(over)
    return block


class SpecSurfaceTests(unittest.TestCase):
    def test_valid_block(self):
        block = _block(known=[{"facet": "kerbals.careerLog",
                               "todo": "REPLAY-CAREER-LOG-FLIGHT-COUNTER-RESET"}],
                       minCompared={"milestones": 10, "vessels": 1},
                       tolerances={"pools.funds": 1.0, "vessels.altM": 10})
        self.assertEqual([], careercmp.validate_career_compare_expectations(block))
        self.assertEqual([], careercmp.validate_career_compare_expectations(None))

    def test_rejections(self):
        cases = [
            ("notatable", "must be a table"),
            (_block(extra=1), "unknown key"),
            (_block(gating="yes"), "must be a bool"),
            (_block(pairs=[]), "non-empty list"),
            (_block(pairs=[{"reference": "a/b", "candidate": "c"}]), "no path separators"),
            (_block(pairs=[{"reference": "a", "candidate": "a.sfs"}]), "same file"),
            (_block(pairs=[{"reference": "a"}]), "candidate"),
            (_block(known=[{"facet": "pools", "todo": "X"}]), "is not a facet"),
            (_block(known=[{"facet": "techs"}]), "filed todo id"),
            (_block(known=[{"facet": "techs", "todo": "X"},
                           {"facet": "techs", "todo": "Y"}]), "listed twice"),
            (_block(minCompared={"milestones": -1}), "non-negative int"),
            (_block(minCompared={"bodies": 1}), "is not a facet"),
            (_block(tolerances={"vessels.lan": 1}), "is not a tolerance key"),
            (_block(tolerances={"pools.funds": True}), "non-negative number"),
        ]
        for block, needle in cases:
            errs = careercmp.validate_career_compare_expectations(block)
            self.assertTrue(any(needle in e for e in errs), (block, errs))

    def test_warning_for_a_pair_no_savegame_step_writes(self):
        exp = {"careerCompare": _block()}
        steps = [{"cmd": "SaveGame", "args": {"name": "rwff1-ref"}}]
        warns = careercmp.career_compare_expectation_warnings(exp, steps)
        self.assertEqual(1, len(warns))
        self.assertIn("'rwff1-cycle1'", warns[0])
        steps.append({"cmd": "SaveGame", "args": {"name": "rwff1-cycle1"}})
        self.assertEqual([], careercmp.career_compare_expectation_warnings(exp, steps))

    def test_declared_pairs_and_arming(self):
        exp = {"careerCompare": _block()}
        self.assertEqual([("rwff1-ref.sfs", "rwff1-cycle1.sfs")],
                         careercmp.declared_pairs(exp))
        self.assertTrue(careercmp.gating_armed(exp))
        self.assertFalse(careercmp.gating_armed({"careerCompare": _block(gating=False)}))
        self.assertFalse(careercmp.gating_armed({}))


class EvaluateTests(unittest.TestCase):
    REF = "rwff1-ref.sfs"
    CAND = "rwff1-cycle1.sfs"

    def _eval(self, block, ref_text, cand_text):
        return careercmp.evaluate_career_compare(
            {"careerCompare": block}, [PairInput(self.REF, self.CAND, ref_text, cand_text)])

    def test_clean_pair_passes(self):
        res = self._eval(_block(minCompared={"milestones": 7}), _save(), _save())
        self.assertEqual("PASS", res.status)
        self.assertEqual([], res.mismatches)
        self.assertEqual(7, res.compared_min["milestones"])
        self.assertEqual("COMPARED", res.pairs[0]["status"])

    def test_unknown_facet_mismatch_fails_and_names_the_pair(self):
        res = self._eval(_block(), _save(), _save(funds=50.0))
        self.assertEqual("FAIL", res.status)
        self.assertEqual(1, len(res.mismatches))
        self.assertTrue(res.mismatches[0].startswith(
            "[rwff1-ref.sfs->rwff1-cycle1.sfs] pools.funds funds: ref=1000 cand=50"))

    def test_unarmed_block_reports(self):
        res = self._eval(_block(gating=False), _save(), _save(funds=50.0))
        self.assertEqual("REPORT", res.status)
        self.assertEqual(1, len(res.mismatches))

    def test_known_facet_does_not_gate_and_known_but_clean_is_reported(self):
        cand = _save(kerbals=[_kerbal("Jebediah Kerman", career_flight=0),
                              _kerbal("Valentina Kerman", career_flight=2)])
        known = [{"facet": "kerbals.careerLog", "todo": "REPLAY-CAREER-LOG-FLIGHT-COUNTER-RESET"},
                 {"facet": "milestones.ut", "todo": "SOME-TODO"}]
        res = self._eval(_block(known=known), _save(), cand)
        self.assertEqual("PASS", res.status)
        self.assertEqual(1, len(res.known_mismatches))
        self.assertIn("CAREER_LOG.flight", res.known_mismatches[0])
        self.assertEqual(["milestones.ut (SOME-TODO)"], res.known_but_clean)

    def test_milestone_details_blanked_by_a_replay_are_mismatches(self):
        blank = DEFAULT_PROGRESS.replace("crews = Jebediah Kerman", "crews = ")
        res = self._eval(_block(), _save(), _save(progress=blank))
        self.assertEqual("FAIL", res.status)
        self.assertEqual(["[rwff1-ref.sfs->rwff1-cycle1.sfs] milestones.details "
                          "Kerbin/Orbit.crew: ref=Jebediah Kerman cand="], res.mismatches)
        self.assertEqual(1, res.compared_min["milestones.details"])

    def test_keyed_known_entry_covers_only_its_path(self):
        cand_progress = DEFAULT_PROGRESS.replace(
            _node("FirstLaunch", _vals([("completed", 300.5)], 4), 3), "")
        cand = _save(progress=cand_progress.replace(
            _node("Flyby", _vals([("completed", 9000.0)], 5), 4), ""))
        known = [{"facet": "milestones", "key": "FirstLaunch", "todo": "SOME-TODO"},
                 {"facet": "milestones", "key": "RecordsDepth", "todo": "OTHER-TODO"}]
        res = self._eval(_block(known=known), _save(), cand)
        self.assertEqual("FAIL", res.status)
        self.assertEqual(1, len(res.known_mismatches))
        self.assertIn("milestones FirstLaunch", res.known_mismatches[0])
        self.assertEqual(1, len(res.mismatches))
        self.assertIn("milestones Mun/Flyby", res.mismatches[0])
        self.assertEqual(["milestones RecordsDepth (OTHER-TODO)"], res.known_but_clean)

    def test_keyed_known_entry_validation(self):
        bad = careercmp.validate_career_compare_expectations(_block(known=[
            {"facet": "milestones", "key": "", "todo": "X"}]))
        self.assertTrue(any("non-empty" in e for e in bad), bad)
        ok = careercmp.validate_career_compare_expectations(_block(known=[
            {"facet": "milestones", "key": "A", "todo": "X"},
            {"facet": "milestones", "key": "B", "todo": "Y"},
            {"facet": "milestones", "todo": "Z"}]))
        self.assertEqual([], ok)

    def test_known_added_covers_new_items_only_and_only_so_many(self):
        def kerbals(*names):
            return _save(kerbals=[_kerbal(n) for n in names])
        known = [{"facet": "kerbals", "todo": "X", "added": 1}]
        one = self._eval(_block(known=known), kerbals("Val"), kerbals("Val", "Linsen"))
        self.assertEqual(("PASS", []), (one.status, one.mismatches))
        self.assertEqual(1, len(one.known_mismatches))
        two = self._eval(_block(known=known), kerbals("Val"), kerbals("Val", "Linsen", "Jedzer"))
        self.assertEqual(("FAIL", 1), (two.status, len(two.mismatches)))
        lost = self._eval(_block(known=known), kerbals("Val", "Bob"), kerbals("Val", "Linsen"))
        self.assertEqual(("FAIL", 1), (lost.status, len(lost.mismatches)))
        self.assertIn("kerbals Bob: ref=present cand=missing", lost.mismatches[0])

    def test_known_added_is_validated(self):
        def errs(entry):
            return careercmp.validate_career_compare_expectations(_block(known=[dict(
                {"facet": "kerbals", "todo": "X"}, **entry)]))
        self.assertEqual([], errs({"added": 1}))
        self.assertTrue(errs({"added": 0}))
        self.assertTrue(errs({"added": True}))
        self.assertTrue(errs({"added": 1, "key": "Val"}))

    def test_min_compared_gates_a_comparer_that_looked_at_nothing(self):
        res = self._eval(_block(minCompared={"milestones": 1}),
                         _save(progress=""), _save(progress=""))
        self.assertEqual("FAIL", res.status)
        self.assertEqual(["[rwff1-ref.sfs->rwff1-cycle1.sfs] minCompared milestones: "
                          "compared 0 < 1"], res.mismatches)

    def test_missing_files_gate(self):
        res = self._eval(_block(), _save(), None)
        self.assertEqual("FAIL", res.status)
        self.assertEqual(["[rwff1-ref.sfs->rwff1-cycle1.sfs] missing save file "
                          "rwff1-cycle1.sfs"], res.mismatches)
        self.assertEqual("MISSING", res.pairs[0]["status"])

    def test_parse_error_gates(self):
        res = self._eval(_block(), _save(), _save()[:-3])
        self.assertEqual("FAIL", res.status)
        self.assertTrue(any("parse error candidate" in m for m in res.mismatches))

    def test_missing_body_node_fails_with_a_line_naming_it(self):
        res = self._eval(_block(), _save(),
                         _save(progress=_node("FirstLaunch", _vals([("completed", 300.5)], 4), 3)
                               + _node("RecordsSpeed", _vals([("completed", 800.0)], 4), 3)))
        self.assertEqual("FAIL", res.status)
        self.assertTrue(any("milestones Kerbin: ref=present cand=missing (body node"
                            in m for m in res.mismatches), res.mismatches)

    def test_compared_min_is_the_minimum_over_pairs(self):
        block = _block(pairs=[{"reference": "r1", "candidate": "c1"},
                              {"reference": "r2", "candidate": "c2"}],
                       minCompared={"vessels": 1})
        res = careercmp.evaluate_career_compare(
            {"careerCompare": block},
            [PairInput("r1.sfs", "c1.sfs", _save(), _save()),
             PairInput("r2.sfs", "c2.sfs", _save(vessels=[]), _save(vessels=[]))])
        self.assertEqual(0, res.compared_min["vessels"])
        self.assertEqual(2, len(res.pairs))
        self.assertEqual(["[r2.sfs->c2.sfs] minCompared vessels: compared 0 < 1"],
                         res.mismatches)

    def test_declared_record_is_a_copy(self):
        block = _block()
        exp = {"careerCompare": block}
        res = careercmp.evaluate_career_compare(exp, [])
        block["gating"] = False
        self.assertTrue(res.declared["gating"])
        self.assertEqual(copy.deepcopy(res.declared["pairs"]), res.declared["pairs"])


if __name__ == "__main__":
    unittest.main()
