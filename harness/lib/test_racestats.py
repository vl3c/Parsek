"""Tests of racestats.py, the numbers of the Records tab worked out again (multiplayer plan R9, step R9-06).

``testdata/racestats`` is a shared folder that the game's own exchange and counting wrote, with the
lines in which each player's game named the record holders. ``Race66LaneLogTests`` (xUnit) makes it
and fails when the numbers in it are not the ones the game counts today.
"""

import math
import os
import re
import sys
import tomllib
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import racestats as rs  # noqa: E402
import racestructure  # noqa: E402
import raceparse  # noqa: E402

DATA = os.path.join(_HERE, "testdata", "racestats")
SOURCE = os.path.join(os.path.dirname(os.path.dirname(_HERE)), "Source", "Parsek")
ANA, BOB = "p_" + "1" * 32, "p_" + "2" * 32
BLOCK = {"gating": True, "players": 2, "counted": ["landings", "dockings", "fastest-ship"],
         "sane": {"hardest-landing": [1.0, 20.0]}}


def read(*path):
    with open(os.path.join(DATA, *path), "rb") as f:
        return f.read()


def folder():
    out = {}
    root = os.path.join(DATA, "folder")
    for at, _dirs, names in os.walk(root):
        for name in names:
            path = os.path.join(at, name)
            out[os.path.relpath(path, root).replace(os.sep, "/")] = read(os.path.relpath(path, DATA))
    return out


FOLDER = folder()
LOGS = {"ana": read("ana.log").decode("utf-8"), "bob": read("bob.log").decode("utf-8")}


def newest(player):
    return max(p for p in FOLDER if p.startswith("players/%s/standings/" % player))


def resaid(player, old, new, count=1):
    """The folder with another text in the player's newest standing, which proves itself again."""
    path = newest(player)
    data = FOLDER[path]
    text = data[:data.rindex(racestructure.PROOF_LINE_PREFIX)].decode("utf-8")
    changed, done = re.subn(old, new, text, count=count)
    assert done, old
    return dict(FOLDER, **{path: racestructure.with_proof(changed.encode("utf-8"))})


def row_text(row):
    return r"\t\tS\n\t\t\{\n\t\t\tid = %s\n(?:\t\t\t[^\n]*\n)*\t\t\}\n" % re.escape(row)


def judge(files, log=LOGS["ana"], block=BLOCK):
    return rs.evaluate({"stats": block}, files, log)


def place(ut, lon=0.0, alt=70.0, clearance=math.nan, body="Kerbin", flags=0, lat=0.0):
    return rs.Place(ut, lat, lon, alt, body, clearance, flags)


def down(start, end, ground=68.0, body="Kerbin", lon=0.0, ship=2.0):
    return rs.Stretch(3, 0, tuple(place(ut, lon, ground + ship, ship, body)
                                  for ut in _dates(start, end)), ())


def air(start, end, body="Kerbin", alt=3000.0, environment=0, lon=0.0):
    return rs.Stretch(environment, 0, tuple(place(ut, lon, alt, body=body)
                                            for ut in _dates(start, end)), ())


def _dates(start, end):
    return [start + i for i in range(int(end - start))] + [end]


def flight(*stretches, id="a", ship=None, launch=True, kind="ship", ending="5", dropped=False,
           end=None):
    marks = [p.ut for s in stretches for p in s.places] + [
        ut for s in stretches for o in s.orbits for ut in (o.start, o.end)]
    return rs.Flight(id, min(marks), max(marks) if end is None else end, launch, ship or id, kind,
                     dropped, ending, list(stretches))


def count(*flights, docks=(), exits=0):
    found = rs.PlayerNumbers(ANA, "Ana")
    rs._Player(flights, docks, exits, found).count()
    return found


class TheGamesOwnFolderTests(unittest.TestCase):

    def test_both_boards_and_every_number_are_what_the_flights_say(self):
        for who, log in LOGS.items():
            with self.subTest(log=who):
                res = judge(FOLDER, log)
                self.assertEqual(((), (), rs.STATUS_PASS), (res.mismatches, res.errors, res.status))
                self.assertEqual((2, 24), (res.players, res.judged))
                self.assertEqual(19, res.holders)
                self.assertEqual({rs.FLAG_STATS: False}, rs.verdict_flags(res))

    def test_every_entry_has_a_number_above_zero_somewhere_but_two(self):
        found = {row.partition("/")[0] for p in rs.read_folder(FOLDER)
                 for row, value in p.own.items() if value.value > 0}
        self.assertEqual({"ships-crashed", "kerbals-outside"}, set(rs.COUNTED) - found)

    def test_every_wrong_number_is_red(self):
        players = {p.player: p for p in rs.read_folder(FOLDER)}
        for player, numbers in players.items():
            for row in sorted(numbers.own):
                unit = rs.COUNTED[row.partition("/")[0]][0]
                value = numbers.shared[row][1]
                off = value + (1 if unit == rs.COUNT else 3 * rs._step(unit, value))
                with self.subTest(player=numbers.name, row=row):
                    files = resaid(player, r"(id = %s\n\t\t\tr = 1\n\t\t\tv = )\S+" % re.escape(row),
                                   lambda m: m.group(1) + repr(off))
                    res = judge(files)
                    self.assertEqual(rs.STATUS_FAIL, res.status)
                    self.assertTrue(any("%s has %s = " % (numbers.name, row) in m
                                        for m in res.mismatches), res.mismatches)
                    self.assertEqual({rs.FLAG_STATS: True}, rs.verdict_flags(res))

    def test_every_missing_row_is_red(self):
        for p in rs.read_folder(FOLDER):
            for row in sorted(p.own):
                with self.subTest(player=p.name, row=row):
                    res = judge(resaid(p.player, row_text(row), ""))
                    self.assertEqual(rs.STATUS_FAIL, res.status)
                    self.assertTrue(any("%s has no %s" % (p.name, row) in m for m in res.mismatches))

    def test_every_wrong_date_is_red(self):
        for p in rs.read_folder(FOLDER):
            for row in sorted(r for r in p.own if p.shared[r][2] is not None
                              and rs.COUNTED[r.partition("/")[0]][0] != rs.COUNT):
                with self.subTest(player=p.name, row=row):
                    res = judge(resaid(p.player, r"(id = %s\n\t\t\tr = 1\n\t\t\tv = \S+\n\t\t\tut = )\S+"
                                       % re.escape(row), lambda m: m.group(1) + repr(p.own[row].ut + 30)))
                    self.assertTrue(any("%s has %s at " % (p.name, row) in m for m in res.mismatches))

    def test_a_number_that_no_flight_gives_is_red(self):
        res = judge(resaid(BOB, "id = most-stops\n", "id = splashdown/Kerbin\n"))
        self.assertIn("Bob has splashdown/Kerbin = 1.0, the flights give none", res.mismatches)

    def test_every_other_holder_is_red_in_either_log(self):
        for who, log in LOGS.items():
            held = rs.holders_in_log(log)
            last = log.rindex("Records compared")
            for row, (holders, _value) in held.items():
                other = BOB if holders == (ANA,) else ANA
                entry = "%s=%s@" % (row, holders[0])
                for what, broken in (
                        ("other", "%s=%s@" % (row, other)),
                        ("shared", "%s=%s,%s@" % (row, ANA, BOB)),
                        ("another value", "%s=%s@1" % (row, holders[0]))):
                    with self.subTest(log=who, row=row, what=what):
                        text = log[:last] + log[last:].replace(entry, broken)
                        self.assertNotEqual(log, text)
                        res = judge(FOLDER, text)
                        self.assertEqual(rs.STATUS_FAIL, res.status)
                        self.assertTrue(any("the board says %s is held by" % row in m
                                            for m in res.mismatches), res.mismatches)
                with self.subTest(log=who, row=row, what="nobody"):
                    text = log[:last] + re.sub(r" %s=\S+" % re.escape(row), "", log[last:])
                    self.assertEqual(rs.STATUS_FAIL, judge(FOLDER, text).status)

    def test_only_the_last_board_of_the_log_counts(self):
        line = "[Parsek][INFO][RaceStats] Records compared: players=2 lines=1 numbers=0 notCounting=0 " \
               "olderRule=0 held none\n"
        self.assertEqual(rs.STATUS_PASS, judge(FOLDER, line + LOGS["ana"]).status)
        self.assertEqual(rs.STATUS_FAIL, judge(FOLDER, LOGS["ana"] + line).status)
        self.assertEqual(rs.STATUS_ERROR, judge(FOLDER, "nothing\n").status)

    def test_what_is_only_looked_at_must_be_there_and_in_its_range(self):
        for sane, said in (({"hardest-landing": [1.0, 5.0]}, "sane is 1.0 to 5.0"),
                           ({"hottest": [1.0, 5.0]}, "nobody has hottest")):
            res = judge(FOLDER, block=dict(BLOCK, sane=sane))
            self.assertEqual(rs.STATUS_FAIL, res.status)
            self.assertTrue(any(said in m for m in res.mismatches), res.mismatches)

    def test_a_folder_that_proves_nothing_is_no_pass(self):
        prec = next(p for p in FOLDER if p.endswith(".prec"))
        tree = next(p for p in FOLDER if "/trees/" in p)
        for what, files in (
                ("a flight is not there", {k: v for k, v in FOLDER.items() if k != prec}),
                ("a flight is cut off", dict(FOLDER, **{prec: FOLDER[prec][:-9]})),
                ("a mission is not there", {k: v for k, v in FOLDER.items() if k != tree}),
                ("no folder", None)):
            with self.subTest(what=what):
                res = judge(files)
                self.assertEqual((rs.STATUS_ERROR, True), (res.status, res.unevaluable))
        path = newest(BOB)
        seq = int(path.rpartition("/")[2][:-5])
        later = path.rpartition("/")[0] + "/" + racestructure.standing_name(seq + 1)
        res = judge(dict(FOLDER, **{later: FOLDER[path][:-40]}))
        self.assertEqual(rs.STATUS_ERROR, res.status)
        self.assertTrue(any("his standing %d does not read" % (seq + 1) in e for e in res.errors), res.errors)
        res = judge(FOLDER, block=dict(BLOCK, counted=["ships-crashed"]))
        self.assertEqual(rs.STATUS_ERROR, res.status)
        alone = {k: v for k, v in FOLDER.items() if BOB not in k}
        self.assertIn("1 players shared numbers, declared 2", judge(alone).mismatches)

    def test_a_flight_flown_by_a_lane_counts_and_one_with_a_cheat_is_not_judged(self):
        def with_tool(kind):
            return judge(resaid(ANA, r"(\n\t\tREC\n\t\t\{\n(?:\t\t\t[^\n]*\n)*)",
                                r"\1\t\t\tTOOL\n\t\t\t{\n\t\t\t\tkind = %s\n\t\t\t\tdetail = x\n\t\t\t\tut = 1\n\t\t\t}\n" % kind))
        self.assertEqual((rs.STATUS_PASS, ()), (with_tool("TestTooling").status, tuple(with_tool("TestTooling").errors)))
        cheat = with_tool("HackGravity")
        self.assertEqual(rs.STATUS_ERROR, cheat.status)
        self.assertTrue(any("does not count whole" in e for e in cheat.errors), cheat.errors)

    def test_unarmed_it_only_reports(self):
        res = judge(resaid(ANA, row_text("landings"), ""), block=dict(BLOCK, gating=False))
        self.assertEqual(rs.STATUS_FAIL, res.status)
        self.assertEqual({rs.FLAG_STATS: False}, rs.verdict_flags(res))
        self.assertFalse(res.unevaluable)
        self.assertEqual(rs.STATUS_FAIL, res.to_dict()["status"])


class HolderTests(unittest.TestCase):

    def holders(self, **rows):
        players = [rs.PlayerNumbers(who, shared={"fastest-ship": rows[name], "lowest/Mun": rows[name],
                                                 "landings": (1, 5.0, None, "")})
                   for name, who in (("ana", ANA), ("bob", BOB))]
        out = rs.expected_holders(players)
        self.assertEqual({"fastest-ship", "lowest/Mun"}, set(out))
        return out["fastest-ship"], out["lowest/Mun"]

    def test_the_best_value_holds_it(self):
        self.assertEqual((((BOB,), 7.0), ((ANA,), 5.0)),
                         self.holders(ana=(1, 5.0, 10.0, "a"), bob=(1, 7.0, 99.0, "b")))

    def test_of_one_value_the_earlier_date_and_of_one_second_both(self):
        self.assertEqual(((ANA,), 5.0), self.holders(ana=(1, 5.0, 10.9, "a"), bob=(1, 5.0, 11.0, "b"))[0])
        self.assertEqual(((ANA, BOB), 5.0), self.holders(ana=(1, 5.0, 10.0, "a"), bob=(1, 5.0, 10.9, "b"))[0])

    def test_an_older_rule_holds_nothing(self):
        self.assertEqual(((BOB,), 5.0), self.holders(ana=(1, 9.0, 10.0, "a"), bob=(2, 5.0, 11.0, "b"))[0])

    def test_names_with_blanks_are_read(self):
        text = "[Parsek][INFO][RaceStats] Records compared: players=2 lines=3 numbers=3 notCounting=0 " \
               "olderRule=0 held supply/Liquid Fuel=%s@80 peak/New Kerbin=%s,%s@12.5\n" % (ANA, ANA, BOB)
        self.assertEqual({"supply/Liquid Fuel": ((ANA,), 80.0), "peak/New Kerbin": ((ANA, BOB), 12.5)},
                         rs.holders_in_log(text))


class RuleTests(unittest.TestCase):
    """The rules by themselves, each at the edge of what counts."""

    def test_a_landing_is_ten_seconds_down_after_ten_off(self):
        for off, held, ending, landings in ((60, 11, "", 1), (60, 9, "", 0), (9, 11, "", 0),
                                            (60, 2, "1", 1), (60, 2, "5", 1), (60, 2, "4", 0)):
            with self.subTest(off=off, held=held, ending=ending):
                one = flight(down(0, 20), air(20, 20 + off), down(20 + off, 20 + off + held),
                             ending=ending)
                self.assertEqual(landings, count(one).own["landings"].value)

    def test_a_bounce_is_one_landing_and_two_flights_of_one_ship_are_one_way(self):
        bounce = flight(down(0, 20), air(20, 80), down(80, 82), air(82, 86), down(86, 99))
        self.assertEqual(1, count(bounce).own["landings"].value)
        cut = [flight(down(0, 20), air(20, 80), id="a", ship="s", ending=""),
               flight(down(80, 95), id="b", ship="s", launch=False)]
        self.assertEqual(1, count(*cut).own["landings"].value)

    def test_water_is_where_the_ground_lies_below_the_sea(self):
        wet = flight(down(0, 20), air(20, 80), down(80, 95, ground=-100.0, ship=100.0))
        found = count(wet).own
        self.assertEqual(80.0, found["splashdown/Kerbin"].value)
        self.assertEqual((68.0, 68.0), (found["peak/Kerbin"].value, found["lowest/Kerbin"].value))
        self.assertNotIn("splashdown/Kerbin",
                         count(flight(down(0, 20), air(20, 80), down(80, 95))).own)

    def test_a_mission_home_needs_space(self):
        home = flight(down(0, 20), air(20, 80, environment=2, alt=71000.0), down(80, 95, lon=1.0))
        found = count(home).own
        self.assertEqual(80.0, found["longest-mission"].value)
        self.assertAlmostEqual(600000 * math.pi / 180, found["closest-to-pad"].value, 3)
        self.assertNotIn("longest-mission",
                         count(flight(down(0, 20), air(20, 80), down(80, 95))).own)

    def orbit(self, low, high, start=100.0, seconds=6000.0, mean=0.0):
        size = 600000 + (low + high) / 2
        return rs.Stretch(2, 2, (), (rs.Orbit(start, start + seconds, "Kerbin", size,
                                              (high - low) / (2 * size), mean, start),))

    def test_an_orbit_is_one_clear_of_the_air_and_gives_its_highest_speed(self):
        for low, stable in ((71000.0, True), (69000.0, False)):
            found = count(flight(down(0, 20), self.orbit(low, 500000.0, mean=math.pi), ending="0")).own
            self.assertEqual(stable, "fastest-to-orbit" in found)
            size = 600000 + (low + 500000.0) / 2
            speed = math.sqrt(3.5316e12 * (2 / (600000 + low) - 1 / size))
            self.assertAlmostEqual(speed, found["fastest-ship"].value, 3)
            if stable:
                self.assertEqual(100.0, found["fastest-to-orbit"].value)

    def test_a_ship_that_circles_has_the_speed_of_its_orbit_and_one_that_stands_has_none(self):
        speed = math.sqrt(3.5316e12 / 700000)
        east = math.degrees(speed / 700000) - 360 / 21549.425
        ring = rs.Stretch(2, 0, tuple(place(20.0 + i, east * i, 100000.0) for i in range(30)), (), 1e5)
        found = count(flight(down(0, 20), ring, ending="0")).own
        self.assertAlmostEqual(speed, found["fastest-ship"].value, 0)
        self.assertEqual(21.0, found["fastest-to-orbit"].value)
        self.assertNotIn("fastest-ship", count(flight(down(0, 20))).own)

    def test_what_breaks_off_is_no_jump_of_the_ship(self):
        hop = rs.Stretch(0, 0, (place(20.0), place(21.0), place(22.0, 1.0, flags=1), place(23.0, 1.0)), ())
        self.assertLess(count(flight(down(0, 20), hop)).own["fastest-ship"].value, 200)

    def test_a_dock_counts_for_both_launches_and_once(self):
        a = flight(down(0, 20), self.orbit(80000, 90000), id="a", ending="6")
        b = flight(down(4000, 4020), self.orbit(80000, 90000, 4100.0), id="b", ending="6")
        both = flight(self.orbit(80000, 90000, 11000.0), id="c", ship="b", launch=False, ending="0")
        found = count(a, b, both, docks=[(11000.0, "c", ("a", "b")), (12000.0, "c", ("a", "b"))]).own
        self.assertEqual((2, 7000.0), (found["dockings"].value, found["fastest-docking"].value))

    def test_a_lander_that_comes_back_is_not_judged_as_a_docking_of_two_launches(self):
        a = flight(down(0, 20), self.orbit(80000, 90000), id="a")
        lander = flight(self.orbit(80000, 90000, 6200.0), id="l", launch=False)
        both = flight(self.orbit(80000, 90000, 13000.0), id="c", ship="a", launch=False)
        found = count(a, lander, both, docks=[(13000.0, "c", ("a", "l"))])
        self.assertNotIn("fastest-docking", found.own)
        self.assertIn("fastest-docking", found.unjudged)

    def test_ends(self):
        found = count(flight(down(0, 20), id="a", ending="4"), flight(air(0, 20), id="b", ending="4",
                      launch=False, dropped=True), flight(down(0, 20), id="c"),
                      flight(air(0, 20), id="d", kind="debris", launch=False, ending="4")).own
        self.assertEqual((1, 1, 2), tuple(found[k].value for k in
                                          ("ships-crashed", "ships-recovered", "launches")))


class BlockTests(unittest.TestCase):

    def test_what_is_wrong_in_a_spec_is_said_before_the_boot(self):
        self.assertEqual([], rs.validate(BLOCK, "x"))
        for change in ({"players": 0}, {"players": None}, {"counted": []}, {"counted": ["x"]},
                       {"counted": ["landings", "landings"]}, {"gating": "yes"}, {"more": 1},
                       {"sane": {"landings": [1, 2]}}, {"sane": {"hottest": [2, 1]}},
                       {"sane": {"hottest": [1]}}, {"sane": 3}):
            with self.subTest(change=change):
                self.assertEqual(1, len(rs.validate(dict(BLOCK, **change), "x")), change)
        self.assertEqual(1, len(rs.validate([], "x")))
        self.assertEqual(raceparse.RACE_STATS_BLOCK, rs.STATS_BLOCK)
        self.assertEqual([], raceparse.validate_race_expectations({"stats": BLOCK}))

    def test_the_lanes_of_the_pair_arm_it(self):
        scenarios = os.path.join(os.path.dirname(_HERE), "scenarios")
        for name in ("RACE-66a-numbers-counted", "RACE-66b-numbers-counted"):
            with self.subTest(lane=name), open(os.path.join(scenarios, name + ".toml"), "rb") as f:
                block = tomllib.load(f)["expectations"]["race"]
            self.assertEqual([], rs.validate(block["stats"], "x"))
            self.assertTrue(rs.armed(block))
            # Flown by nobody yet: what the two shared on the disk is what they will share in the game.
            self.assertEqual(rs.STATUS_PASS, rs.evaluate(block, FOLDER, LOGS["ana"]).status)


class SourceSyncTests(unittest.TestCase):
    """Names and numbers that are the game's, against its source."""

    @classmethod
    def setUpClass(cls):
        with open(os.path.join(SOURCE, "RaceCore", "Stats", "StatTable.cs"), encoding="utf-8-sig") as f:
            cls.entries = re.findall(
                r'new StatEntry\("([a-z0-9-]+)", StatTab\.\w+, .*?StatUnit\.(\w+), StatBest\.(\w+), (\d+),',
                f.read(), re.S)

    def test_totals_and_the_ones_the_lowest_value_of_is_best(self):
        self.assertGreater(len(self.entries), 60)
        self.assertEqual(rs.TOTALS, {i for i, _, best, _ in self.entries if best == "None"})
        self.assertEqual(rs.LEAST, {i for i, _, best, _ in self.entries if best == "Least"})

    def test_units_and_the_best_of_what_is_worked_out(self):
        units = {"Count": rs.COUNT, "Date": rs.DATE, "Duration": rs.TIME, "Speed": rs.SPEED,
                 "Distance": rs.LENGTH}
        least = {"None": None, "Most": False, "Least": True}
        theirs = {i: (units.get(unit), least[best]) for i, unit, best, _ in self.entries}
        self.assertEqual(dict(rs.COUNTED), {i: theirs.get(i) for i in rs.COUNTED})

    def test_the_rules_are_the_ones_this_module_was_written_for(self):
        self.assertEqual({i: "1" for i in rs.COUNTED},
                         {i: rule for i, _, _, rule in self.entries if i in rs.COUNTED})

    def test_the_worlds(self):
        with open(os.path.join(SOURCE, "RaceCore", "ContentTables", "race-content-1.cfg"),
                  encoding="utf-8") as f:
            rows = {m.group(1): [float(x) for x in m.group(2).split("|")]
                    for m in re.finditer(r"^world = (\w+)\|(.*)$", f.read(), re.M)}
        for name, world in rs.WORLDS.items():
            with self.subTest(world=name):
                radius, gravity, day, high = rows[name][:4]
                self.assertEqual((radius, high), (world.radius, world.air))
                self.assertLess(abs(world.day / day - 1), 1e-5)
                self.assertLess(abs(world.gravity / (gravity * 9.80665 * radius ** 2) - 1), 1e-3)

    def test_the_labels_and_branches_of_a_recording(self):
        for path, name, number in (
                ("Trajectory/TrackSection.cs", "SurfaceMobile", rs._DOWN),
                ("Trajectory/TrackSection.cs", "SurfaceStationary", rs._STILL),
                ("Trajectory/TrackSection.cs", "ExoPropulsive", rs._SPACE[0]),
                ("Trajectory/TrackSection.cs", "ExoBallistic", rs._SPACE[1]),
                ("Trajectory/TrackSection.cs", "Relative", rs._RELATIVE),
                ("Trajectory/TrackSection.cs", "OrbitalCheckpoint", rs._ON_RAILS),
                ("Trajectory/TrackSection.cs", "Predicted", rs._PREDICTED_SOURCE),
                ("Core/BranchPoint.cs", "EVA", int(rs._EVA)),
                ("Core/BranchPoint.cs", "Dock", int(rs._DOCK)),
                ("Trajectory/TerminalState.cs", "Landed", int(rs._LANDED)),
                ("Trajectory/TerminalState.cs", "Splashed", int(rs._SPLASHED)),
                ("Trajectory/TerminalState.cs", "Destroyed", int(rs._DESTROYED)),
                ("Trajectory/TerminalState.cs", "Recovered", int(rs._RECOVERED))):
            with self.subTest(name=name):
                with open(os.path.join(SOURCE, *path.split("/")), encoding="utf-8-sig") as f:
                    self.assertEqual(str(number), re.search(r"^\s+%s\s*= (\d+)" % name, f.read(), re.M).group(1))


if __name__ == "__main__":
    unittest.main()
