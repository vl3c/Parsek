"""Tests of raceboard.py, the race board oracle (multiplayer T-51)."""

import json
import os
import re
import sys
import tempfile
import unittest
from unittest import mock

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import campaign  # noqa: E402
import hlib  # noqa: E402
import mutlib  # noqa: E402
import mutsave  # noqa: E402
import raceboard as rb  # noqa: E402
import racecampaign  # noqa: E402
import raceparse  # noqa: E402

SOURCE = os.path.join(os.path.dirname(os.path.dirname(_HERE)), "Source", "Parsek")
ANA, BOB = "p_" + "1" * 32, "p_" + "2" * 32
NAMES = {ANA: "Ana", BOB: "Bob"}
DAY = racecampaign.KERBIN_DAY_SECONDS


def gate(player):
    return "[LOG 12:00:00.000] [Parsek][INFO][Race] Gate: race save raceId=race_1 playerId=%s " \
           "slot=0 scene=SPACECENTER mark=True active=True reason=ok" % player


def reached(milestone, ut):
    return ["[LOG 12:00:01.000] [Parsek][VERBOSE][GameStateStore] AddEvent: MilestoneAchieved "
            "key='%s' tag='r1' ut=%.1f cseq=7 (total=9)" % (milestone, ut),
            "[LOG 12:00:01.000] [Parsek][INFO][GameStateRecorder] Milestone enriched: '%s' "
            "funds=16000 rep=3.0 sci=2.0" % milestone]


def noted(milestone, ut, crossed, recorded=False):
    return ["[LOG 12:00:01.000] [Parsek][INFO][FactCapture] Fly-by noted: id=%s ut=%.2f crossed=%.2f "
            "recordedNow=%s flight=r1 pid=7 vessel='Mun probe'" % (milestone, ut, crossed, recorded)]


def shared_flyby(milestone, ut, date, flight="r1"):
    return ["[LOG 12:00:01.500] [Parsek][VERBOSE][RaceExport] Fly-by of a ship nobody was flying: id=%s reported=%.2f "
            "date=%.2f flight=%s how=on-its-orbit" % (milestone, ut, date, flight)]


def board(rows, players=(ANA, BOB), ladder="standard-1", later=None):
    """``rows``: row id -> (holder or None, points); ``later``: row id -> [(player, place)]."""
    later = {row: [(p, n, rb.row_points(row, n)) for p, n in at] for row, at in (later or {}).items()}
    held = {p: [r for r in rows.values() if r[0] == p] for p in players}
    out = ["listhandles kind=board count=%d truncated=false ladder=%s testGame=true players=%d "
           "held=%d" % (len(rows), ladder, len(players), sum(1 for h, _ in rows.values() if h))]
    out += ["listhandles board player index=%d id=%s name='%s' seq=1 points=%.2f held=%d"
            % (i, p, NAMES.get(p, "x"), sum(r[1] for r in held[p])
               + sum(worth for at in later.values() for who, _, worth in at if who == p), len(held[p]))
            for i, p in enumerate(players)]
    out += ["listhandles board row index=%d id=%s holders=%s names='%s' ut=22000.123 points=%.2f "
            "marks='%s@22000.123:test-tools' later=%s"
            % (i, row, h or "none", NAMES.get(h, ""), pts if h else 0, h or ANA,
               ",".join("%s:%d:%.2f" % x for x in later.get(row, ())) or "none")
            for i, (row, (h, pts)) in enumerate(rows.items())]
    return ["[LOG 12:00:02.000] [Parsek][INFO][TestCommands] " + line for line in out]


def mark(label, ut):
    return ["[LOG 12:00:03.000] [Parsek][INFO][TestCommands] MISSIONMARK label=%s ut=%s" % (label, ut)]


BOTH = ("synced", "shared")
ORBIT = {"ReachedSpace": 16, "Kerbin/Orbit": 24}


def held(by, rows=ORBIT):
    return {row: (by, points) for row, points in rows.items()}


def awarded(player, ut, rows=ORBIT):
    return [{"player": player, "milestone": row, "ut": ut} for row in rows]


def block(gating=False, readings=BOTH):
    return {"board": {"gating": gating, "readings": list(readings)}}


# Bob's turn: he finds Ana's firsts of day 3 and takes both on day 2.
HANDED = awarded(ANA, 2 * DAY + 500)


def behind(rows):
    """Ana and Bob both reached every row, and the one who does not hold it is 2nd."""
    return {row: [(ANA if by == BOB else BOB, 2)] for row, (by, _) in rows.items() if row in ORBIT}


def bobs_turn(before=held(ANA), after=held(BOB), ut=DAY + 500):
    lines = [gate(BOB)] + board(before) + mark("synced", 400)
    lines += reached("ReachedSpace", ut) + reached("Kerbin/Orbit", ut + 200)
    lines += reached("RecordsAltitude", ut + 210) + board(after, later=behind(after) if before else {}) + mark("shared", ut + 5000)
    return "\n".join(lines) + "\n"


class OracleTests(unittest.TestCase):

    def judge(self, log, handed=HANDED, race=None):
        return rb.board_oracle(race or block(), log, handed)

    def test_a_board_that_agrees_passes_and_hands_on_every_award(self):
        res = self.judge(bobs_turn())
        self.assertEqual((rb.STATUS_PASS, (), (), BOTH, 4),
                         (res.status, res.mismatches, res.errors, res.readings, res.judged))
        self.assertEqual(HANDED + [
            {"player": BOB, "milestone": "ReachedSpace", "ut": DAY + 500.0},
            {"player": BOB, "milestone": "Kerbin/Orbit", "ut": DAY + 700.0}],
            json.loads(json.dumps(res.to_dict()))["awards"])
        self.assertEqual(HANDED, res.to_dict()["handed"])

    def test_every_difference_is_a_mismatch(self):
        for what, log, says in (
                ("not taken over", bobs_turn(after=held(ANA)),
                 "shared: ReachedSpace is held by Ana (%s), should be Bob (%s)" % (ANA, BOB)),
                ("taken too early", bobs_turn(before=held(BOB)), "synced: ReachedSpace is held by Bob"),
                ("nobody holds it", bobs_turn(after=held(None)), "held by nobody, should be Bob"),
                ("a row is missing", bobs_turn(after=held(BOB, {"ReachedSpace": 16})),
                 "shared: Kerbin/Orbit is not on the board, Bob (%s) reached it" % BOB),
                ("a row too many", bobs_turn(after=held(BOB, dict(ORBIT, **{"Mun/Flyby": 26}))),
                 "Mun/Flyby is on the board as held by Bob (%s), and stock awarded it to nobody" % BOB),
                ("other points", bobs_turn(after=held(BOB, dict(ORBIT, **{"Kerbin/Orbit": 2}))),
                 "Kerbin/Orbit gives 2.00, the ladder says 24.00"),
                ("a wrong sum", bobs_turn().replace("name='Bob' seq=1 points=40.00 held=2",
                                                    "name='Bob' seq=1 points=41.00 held=2"),
                 "Bob (%s) has 41.00 points and 2 firsts, should have 40.00 and 2" % BOB),
                ("nobody is 2nd", re.sub("later=p_1{32}:2:18.00", "later=none", bobs_turn()),
                 "shared: Kerbin/Orbit has the later places none, should have %s:2:18.00" % ANA),
                ("the 2nd gets it all", bobs_turn().replace(":2:18.00", ":2:24.00"),
                 "Kerbin/Orbit has the later places %s:2:24.00" % ANA)):
            with self.subTest(what=what):
                res = self.judge(log)
                self.assertEqual((rb.STATUS_FAIL, ()), (res.status, res.errors))
                self.assertTrue(any(says in m for m in res.mismatches), res.mismatches)

    def test_a_shared_first_is_wrong_when_the_dates_are_apart(self):
        log = bobs_turn().replace("id=Kerbin/Orbit holders=%s " % BOB,
                                  "id=Kerbin/Orbit holders=%s,%s " % (ANA, BOB))
        self.assertIn("held by Ana (%s) and Bob (%s), should be Bob" % (ANA, BOB),
                      " ".join(self.judge(log).mismatches))

    def test_dates_too_close_to_tell_apart_let_either_hold_the_row(self):
        close = [dict(a, ut=ut) for a, ut in zip(HANDED, (DAY + 501, DAY + 701))]
        for holder in (ANA, BOB):
            self.assertEqual(rb.STATUS_PASS, self.judge(bobs_turn(after=held(holder)), close).status)
        res = self.judge(bobs_turn(after=held(None)), close)
        self.assertIn("should be Bob (%s) or Ana (%s)" % (BOB, ANA), res.mismatches[0])
        both = re.sub("holders=%s (.*) points=(16|24).00" % BOB, lambda m: "holders=%s,%s %s points=%.2f"
                      % (ANA, BOB, m.group(1), int(m.group(2)) / 2), bobs_turn())
        self.assertEqual((2, 1, 1), tuple(map(both.count, (
            ANA + "," + BOB, "points=8.00", "points=12.00"))))
        self.assertEqual(rb.STATUS_PASS, self.judge(both, close).status)
        # Two seconds are enough.
        apart = [dict(a, ut=a["ut"] + 1) for a in close]
        self.assertEqual(rb.STATUS_FAIL, self.judge(bobs_turn(after=held(ANA)), apart).status)

    def test_a_flyby_counts_from_the_crossing_and_not_from_the_end_of_the_time_step(self):
        # Ana's ship crossed 400 s after Bob's, and stock told of hers 600 s before his.
        handed = [{"player": ANA, "milestone": "Mun/Flyby", "ut": 9 * DAY + 1000}]
        late = reached("Mun/Flyby", 9 * DAY + 1600)
        for lines, holder in ((noted("Mun/Flyby", 9 * DAY + 1600, 9 * DAY + 600) + late, BOB), (late, ANA)):
            log = "\n".join([gate(BOB)] + lines + board({"Mun/Flyby": (holder, 26)}, later={
                "Mun/Flyby": [(ANA if holder == BOB else BOB, 2)]})
                            + mark("shared", 9 * DAY + 5000)) + "\n"
            res = self.judge(log, handed, block(readings=("shared",)))
            self.assertEqual((rb.STATUS_PASS, ()), (res.status, res.mismatches + res.errors))

    def test_a_flyby_with_nobody_flying_counts_from_the_date_that_is_shared(self):
        # Stock saw Bob's ship cross 5 s before Ana's; its recorded orbit says 5 s after.
        handed = [{"player": ANA, "milestone": "Mun/Flyby", "ut": 9 * DAY + 1000}]
        seen = noted("Mun/Flyby", 9 * DAY + 1600, 9 * DAY + 995) + reached("Mun/Flyby", 9 * DAY + 1600)
        for flight, holder, date in (("r1", ANA, 1005), ("<none>", BOB, 995)):
            log = "\n".join([gate(BOB)] + seen
                            + shared_flyby("Mun/Flyby", 9 * DAY + 1600, 9 * DAY + 1005, flight)
                            + board({"Mun/Flyby": (holder, 26)}, later={"Mun/Flyby": [
                                (ANA if holder == BOB else BOB, 2)]}) + mark("shared", 9 * DAY + 5000)) + "\n"
            res = self.judge(log, handed, block(readings=("shared",)))
            self.assertEqual((rb.STATUS_PASS, ()), (res.status, res.mismatches + res.errors))
            self.assertEqual([9 * DAY + 1000, 9 * DAY + date], [a["ut"] for a in res.to_dict()["awards"]])

    def test_the_crossing_of_one_save_is_not_read_for_the_next(self):
        log = "\n".join([gate(ANA)] + noted("Mun/Flyby", 900, 800) + [gate(BOB)] + reached("Mun/Flyby", 5000)
                        + board({"Mun/Flyby": (BOB, 1)}) + mark("shared", 6000)) + "\n"
        res = self.judge(log, (), block(readings=("shared",)))
        self.assertEqual([5000.0], [a["ut"] for a in res.to_dict()["awards"]])

    def test_two_milestones_of_one_row_count_as_one(self):
        log = "\n".join([gate(ANA)] + reached("Mun/Splashdown", 50 * DAY)
                        + reached("Mun/Landing", 51 * DAY)
                        + board({"Mun/Landing": (ANA, 31)}) + mark("shared", 51 * DAY)) + "\n"
        res = self.judge(log, (), block(readings=("shared",)))
        self.assertEqual((rb.STATUS_PASS, 1), (res.status, res.judged))

    def test_what_stock_pays_nothing_for_counts_from_the_line_that_announces_it(self):
        def announced(milestone, ut):
            return reached(milestone, ut)[:1]

        log = "\n".join([gate(ANA)] + announced("RunwayLanding", 5 * DAY) + announced("POIMunRandolith", 9 * DAY)
                        + reached("POIMunUFO", 8 * DAY)
                        + board({"Kerbin/RunwayLanding": (ANA, 5), "Mun/Anomaly": (ANA, 17)})
                        + mark("shared", 9 * DAY + 5000)) + "\n"
        res = self.judge(log, (), block(readings=("shared",)))
        self.assertEqual((rb.STATUS_PASS, (), ()), (res.status, res.mismatches, res.errors))
        self.assertEqual([5 * DAY, 9 * DAY, 8 * DAY], [a["ut"] for a in res.to_dict()["awards"]])

    def test_a_set_counts_from_its_last_part_and_goes_to_the_earlier_player(self):
        # Ana lands on Minmus last, on day 30; Bob, who had the Mun first, on day 40.
        ana = [rb.Award(ANA, "Mun/Splashdown", 20.0 * DAY), rb.Award(ANA, "Minmus/Landing", 30.0 * DAY)]
        bob = [rb.Award(BOB, "Mun/Landing", 5.0 * DAY), rb.Award(BOB, "Minmus/Landing", 40.0 * DAY)]
        moons = "Kerbin/AllMoons"
        self.assertNotIn(moons, rb.expected_holders(ana[:1] + bob[:1]))
        self.assertEqual((ANA,), rb.expected_holders(ana + bob)[moons])
        self.assertEqual((BOB,), rb.expected_holders(ana[:1] + bob)[moons])
        # A second flag on one world is no second world, and a walk is no flag.
        worlds = ("Mun", "Minmus", "Duna", "Ike")
        flags = [rb.Award(ANA, w + "/FlagPlant", 9.0 * DAY) for w in worlds]
        self.assertNotIn("Kerbin/Flags5", rb.expected_holders(flags + [rb.Award(ANA, "Eve/SurfaceEVA", 9.0 * DAY)]))
        self.assertIn("Kerbin/Flags5", rb.expected_holders(flags + [rb.Award(ANA, "Eve/FlagPlant", 9.0 * DAY)]))

    def test_what_the_log_leaves_unsure_is_an_error_not_a_wrong_board(self):
        good = bobs_turn()
        for what, log, handed, says in (
                ("no hand-over", good, None, "not handed over"),
                ("a torn hand-over", good, [{"player": ANA}], "not handed over"),
                ("no mark", good.replace("label=shared", "label=other"), HANDED,
                 "the log has no mark shared"),
                ("no board", good.replace("kind=board", "kind=rivals"), HANDED,
                 "no board was read before the mark synced"),
                ("a cut board", good.replace("board row index=1", "board rox index=1"), HANDED,
                 "the board says 2 rows"),
                ("another ladder", good.replace("standard-1", "none"), HANDED, "the ladder 'none'"),
                ("no date", good.replace("AddEvent: Mile", "Add: Mile"), HANDED,
                 "ReachedSpace of %s has no date" % BOB),
                ("a reload", good.replace("label=shared ut=%d" % (DAY + 5500), "label=shared ut=600"),
                 HANDED, "at the mark shared the clock of %s is back before their ReachedSpace" % BOB),
                ("flown twice", good, HANDED + awarded(BOB, 9 * DAY), "to %s twice" % BOB),
                ("nothing read", "", HANDED, "the log has no mark synced")):
            with self.subTest(what=what):
                res = self.judge(log, handed)
                self.assertEqual(rb.STATUS_ERROR, res.status)
                self.assertTrue(any(says in e for e in res.errors), res.errors)

    def test_no_award_before_any_reading_proves_nothing(self):
        log = "\n".join([gate(ANA)] + board({}) + mark("synced", 100)) + "\n"
        for gating in (False, True):
            res = self.judge(log, (), block(gating, ("synced",)))
            self.assertEqual((rb.STATUS_VACUOUS, gating), (res.status, res.unevaluable))

    def test_a_board_declared_empty_passes_empty_and_reds_with_a_row(self):
        race = {"board": {"gating": True, "readings": ["synced"], "empty": True}}

        def judged(shown, *lines, handed=()):
            log = "\n".join([gate(ANA)] + list(lines) + board(shown) + mark("synced", 9000)) + "\n"
            return self.judge(log, handed, race)
        self.assertEqual(rb.STATUS_PASS, judged({}).status)
        for wrong in (judged(held(ANA)),                                         # a row out of nothing
                      judged(held(ANA), *(reached("ReachedSpace", 500) + reached("Kerbin/Orbit", 700))),
                      judged(held(BOB), handed=awarded(BOB, 500))):
            self.assertTrue(wrong.failed, wrong)
        # Without its mark in the log nothing was read, and that is no pass.
        self.assertTrue(self.judge(gate(ANA) + "\n", (), race).unevaluable)

    def test_an_award_belongs_to_the_save_that_was_loaded(self):
        log = "\n".join(
            ["[Parsek][INFO][Race] Gate: not a race save reason=no-mark scene=FLIGHT mark=False"]
            + reached("Mun/Orbit", 9 * DAY)
            + [gate(ANA)] + reached("ReachedSpace", 2 * DAY)
            + ["[Parsek][INFO][Race] Gate: cleared at main menu"] + reached("Mun/Flyby", 9 * DAY)
            + [gate(ANA)] + ["[Parsek][INFO][Race] Gate: not a race save reason=no-mark scene=FLIGHT"]
            + reached("Minmus/Flyby", 9 * DAY) + [gate(BOB)]
            + board({"ReachedSpace": (ANA, 16)}) + mark("synced", 100)) + "\n"
        res = self.judge(log, (), block(readings=("synced",)))
        self.assertEqual((rb.STATUS_PASS, ()), (res.status, res.mismatches + res.errors))

    def test_only_an_armed_row_moves_the_verdict(self):
        wrong, unsure = bobs_turn(after=held(ANA)), bobs_turn().replace("label=shared", "label=x")
        for log, gating, failed, unevaluable in (
                (wrong, False, False, False), (wrong, True, True, False),
                (unsure, False, False, False), (unsure, True, False, True),
                (bobs_turn(), True, False, False)):
            res = self.judge(log, race=block(gating))
            self.assertEqual((failed, unevaluable), (res.failed, res.unevaluable))
            self.assertEqual({rb.FLAG_BOARD: failed}, rb.verdict_flags(res))


CORA = "p_" + "3" * 32


def final_line(winners, held, players=(ANA, BOB)):
    """As RaceSyncDriver.LogBoard writes it; ``held``: row -> (holder, whole seconds)."""
    return "[LOG 12:00:02.000] [Parsek][INFO][RaceBoard] Final board: winners=%s cutoffs=%s held %s" % (
        ",".join(winners) or "none", ",".join("%s:2" % p for p in players),
        "".join("%s=%s@%d " % (row, who, ut) for row, (who, ut) in held.items()))


class FinalBoardTests(unittest.TestCase):
    """A look after the end: Bob holds both firsts of Kerbin, Ana the later one of the Mun, and
    with her second places she wins."""

    HANDED = (awarded(ANA, 2 * DAY + 500.4) + awarded(BOB, DAY + 500.4)
              + [{"player": ANA, "milestone": "Mun/Flyby", "ut": 4 * DAY + 9.6}])
    HELD = {"ReachedSpace": (BOB, DAY + 500), "Kerbin/Orbit": (BOB, DAY + 500),
            "Mun/Flyby": (ANA, 4 * DAY + 9)}

    def judge(self, line, handed=None, viewer=BOB):
        rows = {row: (by, rb._ROW_OF[row].points) for row, (by, _) in self.HELD.items()}
        log = [gate(viewer), line] + board(rows, later=behind(rows)) + mark("synced", 9 * DAY)
        spec = block(gating=True, readings=("synced",))
        spec["board"]["final"] = True
        return rb.board_oracle(spec, "\n".join(log), self.HANDED if handed is None else handed)

    def test_the_same_board_passes_in_every_save(self):
        self.assertEqual({ANA: 26 + 12 + 18, BOB: 16 + 24},
                         rb.expected_sums(rb.awards_from(self.HANDED)))
        for viewer in (ANA, BOB):
            res = self.judge(final_line([ANA], self.HELD), viewer=viewer)
            self.assertEqual((rb.STATUS_PASS, (), ()), (res.status, res.mismatches, res.errors))

    def test_every_difference_is_a_mismatch(self):
        def but(**rows):
            return dict(self.HELD, **{k.replace("_", "/"): v for k, v in rows.items()})

        short = {k: v for k, v in self.HELD.items() if k != "Mun/Flyby"}
        for what, line, says in (
                ("no final board", "", "was not written"),
                ("another winner", final_line([BOB], self.HELD), "says that %s won" % BOB),
                ("a tie", final_line([ANA, BOB], self.HELD), "says that %s and %s won" % (ANA, BOB)),
                ("nobody wins", final_line([], self.HELD), "says that none won"),
                ("another holder", final_line([ANA], but(Mun_Flyby=(BOB, 4 * DAY + 9))),
                 "has %s for Mun/Flyby, should be %s" % (BOB, ANA)),
                ("a row too few", final_line([ANA], short), "has nobody for Mun/Flyby"),
                ("a row too many", final_line([ANA], but(Mun_Orbit=(ANA, 9))),
                 "has %s for Mun/Orbit, should be none" % ANA),
                ("another date", final_line([ANA], but(Mun_Flyby=(ANA, 4 * DAY + 12))),
                 "has Mun/Flyby at UT %d" % (4 * DAY + 12)),
                ("a player left out", final_line([ANA], self.HELD, players=(BOB,)),
                 "counts no share of %s" % ANA)):
            with self.subTest(what=what):
                res = self.judge(line)
                self.assertEqual((rb.STATUS_FAIL, True), (res.status, res.failed), res.errors)
                self.assertTrue(any(says in m for m in res.mismatches), res.mismatches)

    def test_what_cannot_be_judged_is_an_error(self):
        near = self.HANDED + [{"player": CORA, "milestone": "Mun/Flyby", "ut": 4 * DAY + 10.2}]
        self.assertEqual(rb.STATUS_ERROR, self.judge(final_line([ANA], self.HELD), near).status)
        self.assertEqual(rb.STATUS_ERROR, self.judge(
            "[RaceBoard] Final board: something else").status)

    def test_a_lane_that_does_not_ask_is_not_held_to_it(self):
        rows = {row: (by, rb._ROW_OF[row].points) for row, (by, _) in self.HELD.items()}
        log = [gate(BOB)] + board(rows, later=behind(rows)) + mark("synced", 9 * DAY)
        self.assertEqual(rb.STATUS_PASS, rb.board_oracle(
            block(readings=("synced",)), "\n".join(log), self.HANDED).status)

    def test_the_later_places_get_their_share_by_date(self):
        dan = "p_" + "4" * 32
        four = [rb.Award(p, "Kerbin/Orbit", ut) for p, ut in ((dan, 9.0), (ANA, 40.0), (CORA, 5.0), (BOB, 20.0))]
        self.assertEqual({CORA: 24, dan: 18, BOB: 12, ANA: 6}, rb.expected_sums(four))
        # A half goes up: 26, 19.5, 13 and 6.5.
        self.assertEqual([26, 20, 13, 7], [rb.row_points("Mun/Flyby", n) for n in (1, 2, 3, 4)])
        # Two for the 3rd place who are too close to tell apart leave the sums open, not the holder.
        near = four + [rb.Award(ANA, "Kerbin/Orbit", 21.0)]
        self.assertIsNone(rb.expected_sums(near))
        self.assertEqual({"Kerbin/Orbit": (CORA,)}, rb.expected_holders(near))

    def test_a_level_score_has_two_winners(self):
        two = [rb.Award(BOB, "Mun/Flyby", 9.0), rb.Award(ANA, "Minmus/Flyby", 9.0)]
        level = {row: rb.LadderRow((row,), 5) for row in ("Mun/Flyby", "Minmus/Flyby")}
        with mock.patch.object(rb, "_ROW_OF", level), mock.patch.object(rb, "_ROW_NAMED", level):
            self.assertEqual((ANA, BOB), rb.expected_winners(two))
        self.assertEqual((), rb.expected_winners([]))


class SpecBlockTests(unittest.TestCase):

    STEPS = [{"cmd": "ListHandles", "args": {"kind": "board"}},
             {"cmd": "MissionMark", "args": {"label": "synced"}},
             {"phase": "mission"},
             {"cmd": "ListHandles", "args": {"kind": "rivals"}},
             {"cmd": "MissionMark", "args": {"label": "shared"}}]

    def test_a_reading_is_a_mark_with_a_board_read_before_it(self):
        self.assertEqual([], rb.validate(block(readings=("synced",))["board"], "b", self.STEPS))
        for bad, says in (
                ("on", "must be a table"),
                ({"readings": ["synced"], "rows": 1}, "unknown key 'rows'"),
                ({"readings": ["synced"], "gating": "yes"}, "must be true or false"),
                ({"readings": ["synced"], "final": 1}, "must be true or false"),
                ({"readings": ["synced"], "empty": 1}, "must be true or false"),
                ({"readings": ["synced"], "empty": True, "final": True}, "is not empty"),
                ({}, "names the marks"), ({"readings": []}, "names the marks"),
                ({"readings": ["synced", "synced"]}, "each once"),
                ({"readings": ["landed"]}, "no MissionMark step has the label 'landed'"),
                ({"readings": ["shared"]}, "no ListHandles kind=board step between the mark 'shared'")):
            with self.subTest(bad=bad):
                (error,) = rb.validate(bad, "b", self.STEPS)
                self.assertIn(says, error)

    def test_the_block_name_is_the_one_raceparse_lets_through(self):
        self.assertEqual(rb.BOARD_BLOCK, raceparse.RACE_BOARD_BLOCK)
        self.assertEqual([], raceparse.validate_race_expectations(block()))


class HandOverTests(unittest.TestCase):
    """What the campaign runner puts beside the race folder of the next lane."""

    @staticmethod
    def _record(awards, status=rb.STATUS_PASS):
        return {"verifiers": {rb.ROW_NAME: {"status": status, "awards": awards}}}

    def test_the_awards_of_both_lanes_each_once(self):
        ana, bob = awarded(ANA, 5.0), awarded(BOB, 7.0)
        self.assertEqual(ana + bob, campaign.race_awards(
            [self._record(ana + bob), self._record(ana)]))
        self.assertEqual([], campaign.race_awards([self._record([])]))

    def test_none_when_a_lane_has_no_usable_row(self):
        good = self._record([])
        for bad in (None, {}, {"verifiers": None}, {"verifiers": {rb.ROW_NAME: {"status": "SKIPPED"}}},
                    self._record([], rb.STATUS_ERROR)):
            with self.subTest(bad=bad):
                self.assertIsNone(campaign.race_awards([good, bad]))


class MutatorTests(unittest.TestCase):

    ARMED = {"race": dict(block(), gating=True)}

    def test_every_planted_holder_reds_and_a_log_without_marks_is_invalid(self):
        check = mutsave.mutate_race_board(self.ARMED, bobs_turn(), HANDED)
        self.assertEqual([], check.notes)
        self.assertEqual({mutsave.PROVEN}, {g.verdict for g in check.gates},
                         [g for g in check.gates if g.verdict != mutsave.PROVEN])
        self.assertEqual({"race-board:%s:%s:%s" % (label, row, edit)
                          for label in BOTH for row in ORBIT for edit in ("rival", "nobody", "dropped")}
                         | {"race-board:no-marks"}, {g.label for g in check.gates})

    def test_an_oracle_that_never_reds_is_named_vacuous(self):
        real = rb.check_reading
        rb.check_reading = lambda reading: ([], [])
        try:
            check = mutsave.mutate_race_board(self.ARMED, bobs_turn(), HANDED)
        finally:
            rb.check_reading = real
        verdicts = {g.label: g.verdict for g in check.gates}
        self.assertEqual(mutsave.VACUOUS, verdicts["race-board:shared:Kerbin/Orbit:rival"])
        self.assertTrue(any(m.outcome == mutlib.SURVIVED for m in check.mutations))

    def test_a_run_that_does_not_pass_gets_no_edit(self):
        check = mutsave.mutate_race_board(self.ARMED, bobs_turn(after=held(ANA)), HANDED)
        self.assertEqual([], check.gates)
        self.assertIn("reads FAIL", check.notes[0])

    def test_the_shell_reads_the_log_and_what_was_handed_over(self):
        tools = os.path.join(os.path.dirname(_HERE), "tools")
        if tools not in sys.path:
            sys.path.insert(0, tools)
        import mutation_check
        with tempfile.TemporaryDirectory(prefix="race board ") as tmp:
            log, record = os.path.join(tmp, "KSP.log"), os.path.join(tmp, "r.json")
            with open(log, "w") as fh:
                fh.write("log\n")
            ref = mutlib.ArchiveRef("s", "RACE-x", "results", "r", log, tmp, None, "PASS",
                                    record_path=record)
            row = {rb.ROW_NAME: {"handed": HANDED}}
            for shared, verifiers, handed in (("handover", row, HANDED), ("handover", {}, None),
                                              ("fixtures/race/x", {}, ())):
                with open(record, "w") as fh:
                    json.dump({"verifiers": verifiers}, fh)
                spec = {"fixture": {"race": {"sharedFolder": shared}}, "expectations": self.ARMED}
                self.assertEqual(("log\n", handed), mutation_check.read_race_board(ref, spec))
            self.assertIsNone(mutation_check.read_race_board(ref, {"expectations": {"race": {}}}))


class SourceSyncTests(unittest.TestCase):
    """Reads OUTSIDE harness/: the ladder and the log lines of the game that raceboard.py reads."""

    @staticmethod
    def _source(*parts):
        with open(os.path.join(SOURCE, *parts), encoding="utf-8-sig") as fh:
            return fh.read()

    def test_the_ladder_is_the_games(self):
        extra = self._extra_entries()
        text = self._source("RaceCore", "LadderStandard1.cs")
        build, add_body = text.split("internal static void AddBody", 1)
        rows = [((name,), int(points)) for points, name in re.findall(
            r'(?:new LadderMilestone|LadderMilestone\.InOrbitOnly)\((\d+), "([^"]+)"\)', build)]
        steady = [(row.ids, row.points) for row in rb.LADDER if row.row_id not in extra]
        steps, asked = [], None
        for line in add_body.splitlines():
            condition = re.search(r"if \((\w+) > 0\)", line)
            if condition:
                asked = condition.group(1)
            m = re.search(r"new LadderMilestone\((\w+), (body \+ .+)\)\);", line)
            if m:
                self.assertIn(asked, (None, m.group(1)))
                steps.append((m.group(1), asked is not None, re.findall(r'body \+ "([^"]+)"', m.group(2))))
                asked = None
        order = re.findall(r"int (\w+)", add_body.split(")", 1)[0])
        self.assertEqual(order, [name for name, _, _ in steps])
        bodies = re.findall(r'AddBody\(rows, "(\w+)", ([\d, ]+)\);', build)
        self.assertEqual(build.count("AddBody(rows"), len(bodies))
        for body, numbers in bodies:
            for points, (_, may_miss, names) in zip(map(int, numbers.split(", ")), steps):
                if points or not may_miss:
                    rows.append((tuple(body + n for n in names), points))
        self.assertEqual(rows, steady)
        self.assertEqual((93, 4560), (len(rows), sum(p for _, p in rows)))
        self.assertEqual(extra, {row.row_id: (row.points, row.ids, row.parts, row.needed)
                                 for row in rb.LADDER if row.row_id in extra})
        self.assertEqual((116, 5243), (len(rb.LADDER), sum(row.points for row in rb.LADDER)))
        # Behind the steps of their world, in both.
        self.assertIn('rows.AddRange(LadderAchievements.Of("Kerbin"));\n            AddBody(', build)
        self.assertRegex(add_body, r"rows\.AddRange\(LadderAchievements\.Of\(body\)\);\s*\}")
        self.assertIn('LadderStandard1 = "%s"' % rb.LADDER_ID, self._source("RaceCore", "RaceFormat.cs"))

    def _extra_entries(self):
        """LadderAchievements.cs as {row id: (points, ids, parts, parts needed)}."""
        text = self._source("RaceCore", "LadderAchievements.cs")
        text = "\n".join(line.split("//")[0] for line in text.splitlines())
        names = dict(re.findall(r'(\w+) = "(\w+)"', text))
        lists = {name: tuple(re.findall(r'"(\w+)"', found)) for name, found in
                 re.findall(r"(\w+) =\s*\{([^}]*)\}", text)}
        rows = {}
        for home, points, found in re.findall(r'(?<!LadderMilestone )Find\((Home|"\w+"), (\d+), ([^)]*)\)', text):
            world = names["Home"] if home == "Home" else home.strip('"')
            rows[world + "/" + names["Anomaly"]] = (
                int(points), tuple("POI%s%s" % (world, n) for n in re.findall(r'"(\w+)"', found)), (), 0)
        for step, points, stock_id in re.findall(r'Named\(Home \+ "/" \+ (\w+), (\d+), "(\w+)"\)', text):
            rows["%s/%s" % (names["Home"], names[step])] = (int(points), (stock_id,), (), 0)
        for world, points, moons in re.findall(r'Set\((Home \+ "/"|"Jool/") \+ AllMoons, (\d+), (\w+)\.Length', text):
            world = "Jool" if "Jool" in world else names["Home"]
            rows["%s/%s" % (world, names["AllMoons"])] = (
                int(points), (), tuple((m + "/Landing", m + "/Splashdown") for m in lists[moons]), len(lists[moons]))
        for worlds, points in re.findall(r"return FlagsOn\((\d+), (\d+)\)", text):
            rows["%s/%s%s" % (names["Home"], names["Flags"], worlds)] = (
                int(points), (), tuple((w + "/FlagPlant",) for w in lists["FlagWorlds"]), int(worlds))
        self.assertEqual((23, 683), (len(rows), sum(points for points, *_ in rows.values())))
        return rows

    def test_the_lines_of_the_board(self):
        text = self._source("TestCommands", "TestCommandListHandlesBoard.cs")
        keys = {name: re.findall(r'"(\w+)"', found) for name, found in
                re.findall(r"string\[\] (\w+) = \{([^}]*)\}", text)}
        quoted = keys["QuotedKeys"]
        for name, fact, value, regex in (
                ("PlayerLogLineKeys", "player", {"seq": "3", "held": "2"}, rb._PLAYER_RE),
                ("RowLogLineKeys", "row", {}, rb._ROW_RE)):
            line = "listhandles board %s index=0" % fact + "".join(
                " %s=%s" % (k, ("'%s'" if k in quoted else "%s") % value.get(k, "x1"))
                for k in keys[name])
            self.assertRegex(line, regex)
        self.assertIn('BoardLogLinePrefix = "listhandles board"', text)
        self.assertIn('NoneValue = "%s"' % rb.NOBODY, text)
        self.assertIn('" ladder=" + Value(payload, "ladder") + " testGame=" + Value(payload, "testGame")\n'
                      '                + " players=" + Value(payload, "players") + " held="', text)
        self.assertIn('ToString("0.00", CultureInfo.InvariantCulture)',
                      self._source("RaceCore", "RacePoints.cs"))

    def test_the_other_lines(self):
        for parts, literal in (
                (("Controllers", "ParsekRaceBoot.cs"),
                 '"Gate: race save raceId={0} playerId={1} slot={2} '),
                (("Controllers", "ParsekRaceBoot.cs"), '"Gate: not a race save reason="'),
                (("Controllers", "ParsekRaceBoot.cs"), '"Gate: cleared at main menu"'),
                (("RaceWorld", "RaceSyncDriver.cs"),
                 '"Final board: " + final.Describe() + " held " + final.Board.HoldersText()'),
                (("RaceCore", "RaceFinal.cs"), 'string text = "winners=" + '),
                (("RaceCore", "RaceFinal.cs"), '+ " cutoffs=" + string.Join(",", counting)'),
                (("RaceCore", "RaceBoard.cs"), ".Append(Math.Floor(row.HeldUT).ToString("),
                (("GameActions", "GameStateStore.cs"),
                 "$\"AddEvent: {e.eventType} key='{e.key}' tag='{e.recordingId ?? \"\"}' ut={e.ut:F1} "),
                (("TestCommands", "TestCommandMissionMark.cs"), '"MISSIONMARK label="'),
                (("Controllers", "FlybyCapture.cs"), '"Fly-by noted: id=" + milestoneId + " ut="'),
                (("Controllers", "FlybyCapture.cs"), '+ " crossed="'),
                (("RaceExport", "RaceExportSource.Flybys.cs"),
                 '"Fly-by of a ship nobody was flying: id=" + row.MilestoneId + " reported="'),
                (("RaceExport", "RaceExportSource.Flybys.cs"),
                 '+ " date=" + row.UT.ToString("F2", ic) + " flight=" + (isShown ? row.RecordingId : "<none>") + " how="'),
                (("TestCommands", "ParsekTestCommandAddon.ListHandles.cs"),
                 '"listhandles kind={0} count={1} truncated={2}{3}"')):
            with self.subTest(literal=literal):
                self.assertIn(literal, self._source(*parts))


if __name__ == "__main__":
    unittest.main()
