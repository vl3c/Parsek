"""ghostcompare.py: a small calculated flight the game follows exactly, then one fault planted at a time.

A test that only shows the clean run ok proves nothing: each planted fault has to be the answer, at the ship and launch it was
planted in, and the other ships have to stay ok.
"""

import gzip
import json
import math
import os
import sys
import tempfile
import types
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [_HERE, os.path.join(os.path.dirname(_HERE), "tools")]

import compare_ghost_samples as tool  # noqa: E402
import ghostcompare as gc  # noqa: E402
import slimrun  # noqa: E402

RADIUS = 600000.0
SHIP, POD, STAGE = "a" * 32, "b" * 32, "c" * 32
T0, LAUNCH = 1000.0, 50000.0
SPAN = 60.0
BEGAN = "[LOG 10:00:00.000] [Parsek][INFO][GhostSamples] sampling follow=%s file=parsek-ghost-samples.jsonl"
TREE = "d" * 32


class Run(object):
    """SHIP flies 0 to 60 s over Kerbin and lands at 50; POD leaves it at 30; STAGE drops at 10 and is gone at 25. The replay is
    fl 1, the launch of the loop fl 2, turned 40 degrees with the planet between recorded 20 and 45, as a planned change."""

    def __init__(self, step=0.5):
        self.s = [{"k": "meta", "follow": TREE, "scene": "FLIGHT"}] + [{"k": "body", "name": n, "radius": r} for n, r in (("Kerbin", RADIUS), ("Mun", 200000.0))]
        self.e = [{"k": "flight", "fl": 1, "mode": "replay"}, {"k": "flight", "fl": 2, "mode": "loop", "refusal": None},
                  {"kind": "launch", "mission": 2, "launch": 1, "shipOfFlight": 0, "cycle": 0, "launchUT": LAUNCH, "endUT": LAUNCH + SPAN, "cuts": []}]
        for rec, name, stage, a, b in ((SHIP, "Ship", False, 0, 60), (POD, "Pod", False, 30, 60), (STAGE, "Stage", True, 10, 25)):
            self.e.append({"kind": "ship", "mission": 2, "ship": rec, "shipName": name, "droppedStage": stage, "recordedFrom": T0 + a, "recordedTo": T0 + b, "recordings": [rec]})
            for check in ("A2", "A3", "A4", "A5", "A6", "A8"):
                self.finding(check, "Ok", rec, name)
        for event, rec, at in (("Start", SHIP, 0), ("Liftoff", SHIP, 2), ("Undock", SHIP, 30), ("Landing", SHIP, 50), ("End", SHIP, 60), ("Undock", POD, 30)):
            self.e.append({"kind": "event", "mission": 2, "launch": 1, "cycle": 0, "event": event, "body": "Kerbin", "ship": rec, "recordedUT": T0 + at,
                           "liveUT": LAUNCH + at, "lastLiveUT": LAUNCH + at})
        self.n = 0
        for fl in (1, 2):
            for i in range(int((SPAN + 6) / step) + 1):
                self.frame(fl, i * step - 3.0, step)

    def finding(self, check, verdict, rec, name="Ship", what="as planned", why=""):
        self.e.append({"kind": "finding", "mission": 2, "check": check, "verdict": verdict, "launch": 1, "ship": rec, "shipName": name, "value": 7.0 if verdict == "Fault" else None,
                       "limit": 1.0, "unit": "s", "recordedUT": T0 + 40, "liveUT": LAUNCH + 40, "what": what, "why": why})

    def frame(self, fl, t, step):
        self.n += 1
        ut = (T0 if fl == 1 else LAUNCH) + t
        self.s.append({"k": "f", "n": self.n, "rt": self.n * step, "ut": ut, "warp": 1.0, "all": 1, "map": 0, "far": "Following" if 0 <= t < 60 else "Idle",
                       "rewatch": int(fl == 1), "watch": SHIP if 0 <= t < 60 else None, "wc": 0, "cam": 80.0})
        self.e.append({"k": "at", "n": self.n, "ut": ut, "fl": fl})
        for rec, a, b, east in ((SHIP, 0, 60, 0.0), (POD, 30, 60, 0.001), (STAGE, 10, 25, -0.001)):
            if not a <= t < b:
                continue
            alt = 0.0 if t >= 50 else 20.0 * min(t, 25.0, 50.0 - t)
            lon = 10.0 + 0.002 * min(t, 50.0) + east
            turn = 40.0 if fl == 2 and 20 <= t < 45 else 0.0
            x = {"k": "x", "n": self.n, "ut": ut, "id": rec, "rut": T0 + t, "body": "Kerbin", "lat": 1.0, "lon": lon + turn, "alt": alt,
                 "rbody": "Kerbin", "rlat": 1.0, "rlon": lon, "ralt": alt, "rtol": 0.1, "rsrc": "points"}
            if fl == 2:
                # The turn begins and ends on a joint of the recording.
                x.update(c=0, j=min(abs(t - 20), abs(t - 45)))
            self.e.append(x)
            parts = x["rparts"] = 9 if rec == SHIP and t < 10 else 5
            self.s.append({"k": "g", "n": self.n, "ut": ut, "id": rec, "c": 0 if fl == 2 else -1, "rut": T0 + t, "body": "Kerbin", "lat": 1.0, "lon": lon + turn,
                           "alt": alt, "org": 0, "on": 1, "parts": parts, "of": parts, "rend": 5, "why": "step"})

    def ghosts(self, fl, rec, a=-1e9, b=1e9):
        """The samples of one ship between two recorded times."""
        of = {(r["n"]): r["fl"] for r in self.e if r.get("k") == "at"}
        return [r for r in self.s if r["k"] == "g" and of[r["n"]] == fl and r["id"] == rec and a <= r["rut"] - T0 < b]

    def expected(self, fl, rec, a=-1e9, b=1e9):
        of = {(r["n"]): r["fl"] for r in self.e if r.get("k") == "at"}
        return [r for r in self.e if r.get("k") == "x" and of[r["n"]] == fl and r["id"] == rec and a <= r["rut"] - T0 < b]

    def frames(self, a, b):
        return [r for r in self.s if r["k"] == "f" and r["rewatch"] == 0 and a <= r["ut"] - LAUNCH < b]

    def drop(self, rows):
        gone = {id(r) for r in rows}
        self.s = [r for r in self.s if id(r) not in gone]
        self.e = [r for r in self.e if id(r) not in gone]

    def compare(self, log=(BEGAN % TREE,)):
        return gc.compare(self.s, self.e, log)


def east(rows, meters):
    for r in rows:
        r["lon"] += math.degrees(meters / RADIUS)


class GhostCompareTests(unittest.TestCase):
    def setUp(self):
        self.run_ = Run()

    def ship(self, report, rec=SHIP, mode="loop"):
        return next(s for s in report["ships"] if s["ship"] == rec and s["mode"] == mode)

    def only(self, what, rec=SHIP, mode="loop", verdict=gc.FAULT):
        """The planted thing is said of that ship, and no other ship of any pass is worse than before."""
        report = self.run_.compare()
        s = self.ship(report, rec, mode)
        self.assertEqual(verdict, s["verdict"], s["said"])
        said = [a["what"] for a in s["said"] if a["verdict"] == verdict]
        self.assertTrue(any(w.startswith(what) for w in said), said)
        clean = Run().compare()
        for other in report["ships"]:
            if other is not s:
                self.assertEqual(self.ship(clean, other["ship"], other["mode"])["verdict"], other["verdict"], other)
        return report

    def test_a_run_that_follows_the_plan_is_planned_and_its_replay_ok(self):
        r = self.run_.compare()
        self.assertEqual(gc.PLANNED, r["verdict"], gc.table(r))
        self.assertEqual([], r["whole"])
        self.assertEqual({gc.OK}, {s["verdict"] for s in r["ships"] if s["mode"] == "replay"})
        turned = [a for a in self.ship(r)["said"] if a["verdict"] == gc.PLANNED]
        self.assertEqual(["turned with its body"], [a["what"] for a in turned])
        self.assertAlmostEqual(40.0, turned[0]["worst"], delta=0.1)

    def test_a_loop_without_a_change_is_ok(self):
        for x in self.run_.expected(2, SHIP) + self.run_.expected(2, POD) + self.run_.expected(2, STAGE):
            x["lon"] = x["rlon"]
        for rec in (SHIP, POD, STAGE):
            for g, x in zip(self.run_.ghosts(2, rec), self.run_.expected(2, rec)):
                g["lon"] = x["rlon"]
        self.assertEqual(gc.OK, self.run_.compare()["verdict"])

    def test_a_ship_missing_for_two_seconds(self):
        self.run_.drop(self.run_.ghosts(2, POD, 48, 50.5))
        self.only("not drawn", POD)

    def test_a_ship_missing_for_one_frame_is_a_note(self):
        self.run_.drop(self.run_.ghosts(2, POD, 48, 48.5))
        r = self.run_.compare()
        self.assertNotEqual(gc.FAULT, self.ship(r, POD)["verdict"])
        self.assertIn("a moment not drawn, too short to judge", [a["what"] for a in self.ship(r, POD)["said"]])

    def test_a_ship_missing_in_the_replay(self):
        self.run_.drop(self.run_.ghosts(1, SHIP, 48, 51))
        report = self.run_.compare()
        self.assertEqual(gc.FAULT, self.ship(report, SHIP, "replay")["verdict"])

    def test_a_hidden_mesh(self):
        for field, value in (("on", 0), ("rend", 0), ("parts", 0)):
            self.run_ = Run()
            for g in self.run_.ghosts(2, POD, 46, 49):
                g[field] = value
            self.only("not drawn", POD)

    def test_a_mesh_hidden_by_warp_is_not_measured_never_ok_or_fault(self):
        for f in self.run_.frames(-10, 100):
            f["warp"] = 100.0
        for g in self.run_.ghosts(2, POD):
            g["on"] = 0
        self.assertEqual(gc.NOT_MEASURED, self.ship(self.run_.compare(), POD)["verdict"])

    def test_a_jump_of_a_kilometre(self):
        east(self.run_.ghosts(2, SHIP, 26, 28), 1000.0)
        report = self.only("stands off its place")
        worst = next(a for a in self.ship(report)["said"] if a["what"] == "stands off its place")
        self.assertAlmostEqual(1000.0, worst["worst"], delta=5.0)

    def test_a_stretch_turned_by_one_degree(self):
        for g in self.run_.ghosts(2, SHIP, 25, 40):
            g["lon"] += 1.0
        self.only("stands off its place")

    def test_a_ship_ten_metres_off_at_its_landing(self):
        east(self.run_.ghosts(2, SHIP, 49, 52), 10.0)
        self.only("stands off its place at the ground")

    def test_three_metres_off_are_within_the_limit_and_ten_are_not(self):
        for off, verdict in ((3.0, gc.PLANNED), (10.0, gc.FAULT)):
            self.run_ = Run()
            east(self.run_.ghosts(2, SHIP, 22, 40), off)
            self.assertEqual(verdict, self.ship(self.run_.compare())["verdict"])

    def test_a_wrong_body(self):
        for g in self.run_.ghosts(2, SHIP, 26, 28):
            g["body"] = "Mun"
        self.only("at the wrong body")

    def test_a_wrong_speed_inside_the_limit_of_the_place(self):
        self.run_ = Run(0.25)
        for g in self.run_.ghosts(2, SHIP, 24, 25):
            east([g], 6.0 * (g["rut"] - T0 - 24))
        said = [a["what"] for a in self.ship(self.run_.compare())["said"] if a["verdict"] == gc.FAULT]
        self.assertEqual(["moves at another speed or another way"], said)

    def test_a_replay_between_recorded_points_far_apart_is_not_held_to_their_speed(self):
        for near, verdict in ((0.1, gc.FAULT), (35.0, gc.OK)):
            self.run_ = Run()
            for x in self.run_.expected(1, SHIP):
                x["rtol"] = near
            for g in self.run_.ghosts(1, SHIP, 24, 30):
                east([g], 6.0 * (g["rut"] - T0 - 24))
            self.assertEqual(verdict, self.ship(self.run_.compare(), SHIP, "replay")["verdict"])

    def test_a_ship_led_back_onto_its_way_is_neither_off_its_place_nor_at_a_wrong_speed(self):
        # From the last recorded point onto the predicted orbit. The calculated flight has that way in its own places already.
        for fl, led, verdict in ((1, True, gc.OK), (1, False, gc.FAULT), (2, True, gc.FAULT)):
            self.run_ = Run()
            for g, x in zip(self.run_.ghosts(fl, SHIP, 24, 30), self.run_.expected(fl, SHIP, 24, 30)):
                left = 90.0 - 15.0 * (g["rut"] - T0 - 24)
                east([g], left)
                if led:
                    x["ease"] = left
            self.assertEqual(verdict, self.ship(self.run_.compare(), SHIP, "replay" if fl == 1 else "loop")["verdict"])

    def carried(self, stretch=1.0, air=0.0):
        """The part between recorded 25 and 40 is flown 5 km higher, out of the air, ``stretch`` times as long a way."""
        for b in self.run_.s:
            if b["k"] == "body":
                b["air"] = air
        for x in self.run_.expected(2, SHIP) + self.run_.expected(1, SHIP):
            x["alt"] += 80000.0
            x["ralt"] += 80000.0
        for g in self.run_.ghosts(2, SHIP) + self.run_.ghosts(1, SHIP):
            g["alt"] += 80000.0
        for x, g in zip(self.run_.expected(2, SHIP, 25, 40), self.run_.ghosts(2, SHIP, 25, 40)):
            for r in (x, g):
                r["alt"] += 5000.0
                r["lon"] += (stretch - 1.0) * (x["rlon"] - 10.05)
        return self.ship(self.run_.compare())

    def test_a_burn_carried_on_its_aimed_way_is_planned_while_it_keeps_its_shape(self):
        self.run_.e = [e for e in self.run_.e if e.get("event") not in ("Liftoff", "Landing")]
        s = self.carried()
        self.assertEqual(gc.PLANNED, s["verdict"], s["said"])
        self.assertIn("burn carried on its aimed way", [a["what"] for a in s["said"]])
        for kw in ({"stretch": 3.0}, {"air": 200000.0}):
            self.run_ = Run()
            self.assertEqual(gc.FAULT, self.carried(**kw)["verdict"])

    def burn(self, thrust=0.0, swing=0.0, across=0, aside=lambda t: 0.0):
        """Recorded 25 to 40 is a burn of 20 m/s2 in orbit; the loop flies that time elsewhere and at another speed, under ``thrust``,
        and swings ``swing`` metres off its way in the middle, or ``aside(seconds into the burn)`` metres."""
        self.run_ = Run()
        self.run_.e = [e for e in self.run_.e if e.get("event") not in ("Liftoff", "Landing")]
        mu, day = 3.5316e12, 21549.4
        for b in self.run_.s:
            if b["k"] == "body":
                b.update(mu=mu, day=day)

        def way(t, turn, radius, speed, push):
            at, v, step = [radius, 0.0, 0.0], [0.0, speed, 0.0], 0.01
            for _ in range(int(round(t / step))):
                size = math.sqrt(sum(p * p for p in at))
                for i in range(3):
                    v[i] += step * (-mu * at[i] / size ** 3 + (push if i == 1 else 0.0))
                    at[i] += step * v[i]
            return at, turn

        def put(row, prefix, at, turn, t):
            size = math.sqrt(sum(p * p for p in at))
            row[prefix + "lat"] = math.degrees(math.asin(at[2] / size))
            row[prefix + "lon"] = turn + math.degrees(math.atan2(at[1], at[0]) - 2.0 * math.pi * t / day)
            row[prefix + "alt"] = size - RADIUS

        for x in self.run_.expected(2, SHIP, 0, 25) + self.run_.expected(2, SHIP, 40, 60):
            x["rsrc"] = "orbit"
        for x, g in zip(self.run_.expected(2, SHIP, 25, 40), self.run_.ghosts(2, SHIP, 25, 40)):
            t = x["rut"] - T0 - 25
            put(x, "r", way(t, 0.0, RADIUS + 200000.0, 2100.0, 20.0)[0], 10.0, t)
            at = way(t, 0.0, RADIUS + 300000.0, 2000.0, thrust)[0]
            at[across] += swing * math.sin(math.pi * t / 15.0) + aside(t)
            put(x, "", at, 80.0, t)
            g.update({k: x[k] for k in ("lat", "lon", "alt")})
        s = self.ship(self.run_.compare())
        return {a["what"]: a["verdict"] for a in s["said"]}

    def test_a_burn_is_told_by_its_change_of_speed_wherever_it_is(self):
        other = "a flown stretch has another shape than recorded"
        for thrust, kind in ((20.0, "burn carried on its aimed way"), (0.0, "aimed arc in place of a burn")):
            said = self.burn(thrust)
            self.assertEqual(gc.PLANNED, said.get(kind), said)
            self.assertNotIn(other, said)
            for across in range(3):
                self.assertEqual(gc.FAULT, self.burn(thrust, 1000.0, across).get(other), (thrust, across))
        # Half the burn is neither.
        self.assertEqual(gc.FAULT, self.burn(10.0).get(other))

    def test_no_sample_of_a_burn_may_leave_its_way(self):
        asides = {"one sample": lambda t: 10000.0 if abs(t - 7.5) < 0.1 else 0.0,
                  "the first sample": lambda t: 1000.0 if t < 0.1 else 0.0,
                  "the last sample": lambda t: 1000.0 if t > 14.4 else 0.0,
                  "every second sample": lambda t: 1000.0 * (round(t * 2) % 2),
                  "a drift at the end": lambda t: max(0.0, t - 12.0) * 1000.0,
                  "three seconds beside it": lambda t: 1000.0 if 4.4 < t < 7.6 else 0.0,
                  "a bulge": lambda t: 1000.0 * math.sin(math.pi * (t - 4.0) / 4.0) ** 2 if 4.0 < t < 8.0 else 0.0,
                  "a swing as long as a way": lambda t: 1000.0 * math.sin(math.pi * t / 4.0) ** 2}
        for thrust in (20.0, 0.0):
            for name, aside in asides.items():
                for across in range(3):
                    said = self.burn(thrust, across=across, aside=aside)
                    self.assertEqual(gc.FAULT, said.get("a flown stretch has another shape than recorded"), (thrust, name, across, said))

    def test_every_sample_begins_or_ends_a_way(self):
        for times in ([0.5 * i for i in range(31)], [0.0, 0.02, 3.0, 3.02, 9.0, 9.1, 9.2, 30.0], [0.0, 10.0, 10.1, 20.0], [0.0, 0.4, 0.8]):
            ways = gc._ways(times)
            self.assertEqual(set(range(len(times))), {i for way in ways for i in way}, times)
            self.assertEqual(0, ways[0][0])
        for short in ([0.0], [0.0, 10.0], [0.0, 10.0, 10.1], [0.0, 0.3, 0.6]):
            self.assertEqual([], gc._ways(short))

    def test_the_rounding_of_a_place_far_from_the_sun_is_no_change_of_speed(self):
        # A coast of 2 s as far out as Jool, its places written to 9 decimals of a degree.
        mu, sun = 1.17233279483249e18, 261600000.0
        bodies = gc._Bodies([{"k": "body", "name": "Sun", "radius": sun, "mu": mu, "day": 432000.0}])
        over = 0
        for far, start in [(far, start) for far in (6.88e10, 700000.0 + sun) for start in range(0, 360, 9)]:
            rows = []
            for i in range(9):
                t = 0.25 * i
                lon = start + 0.123456789 + math.degrees(math.sqrt(mu / far ** 3) - 2.0 * math.pi / 432000.0) * t
                rows.append({"ut": t, "body": "Sun", "lat": 0.0, "lon": round(lon, 9), "alt": far - sun})
            seen, blur = bodies.changes(rows)
            most = max(map(gc._size, seen))
            self.assertLessEqual(most, gc.FREE_SPEED + blur, (far, start))
            over += most > gc.FREE_SPEED
            if far < 1e9:
                self.assertLess(blur, 0.05)
        self.assertGreater(over, 0)

    def test_a_carried_burn_is_measured_past_the_frames_one_tick_away(self):
        # Where a ghost appears the run writes the frame before it too, so a sample can have both its neighbours within 0.2 s.
        self.run_.e = [e for e in self.run_.e if e.get("event") not in ("Liftoff", "Landing")]
        for t in (30.1, 30.2):
            self.run_.frame(2, t, 0.02)
        s = self.carried()
        self.assertEqual(gc.PLANNED, s["verdict"], s["said"])

    def test_a_ship_drawn_when_it_must_not_be(self):
        late = [dict(g) for g in self.run_.ghosts(2, STAGE, 20, 25)]
        for g in late:
            g["n"] += 12
            g["ut"] += 6.0
        self.run_.s += late
        self.only("drawn when nothing of it may be", STAGE)

    def held(self, watched=SHIP):
        """The watch holds the ship where it ended for 2.5 s, as lane FFL-148 showed it: the launch it is on reads -2 then."""
        last = self.run_.ghosts(2, SHIP)[-1]
        for f in self.run_.frames(60, 62.6):
            f.update(far="Following", watch=watched, wc=-2)
            self.run_.s.append(dict(last, n=f["n"], ut=f["ut"], rut=T0 + 60))
        return self.run_.compare()

    def test_a_ship_the_watch_holds_at_its_end_is_a_note(self):
        clean, report = self.run_.compare(), self.held()
        self.assertEqual(clean["verdict"], report["verdict"])
        self.assertEqual(clean["whole"], report["whole"])
        self.assertIn("held at its end while it is watched", [a["what"] for a in self.ship(report)["said"]])

    def test_a_ship_the_watch_does_not_hold_may_not_be_drawn_after_its_end(self):
        self.assertEqual(gc.FAULT, self.ship(self.held(POD))["verdict"])

    def held_in_a_rewatch(self, ended=60, watched=SHIP, off=0.0, rewatch=1):
        self.run_.drop(self.run_.expected(1, SHIP, ended))
        last = self.run_.ghosts(1, SHIP)[-1]
        for f in [f for f in self.run_.s if f["k"] == "f" and f["rewatch"] and T0 + 60 <= f["ut"] < T0 + 63]:
            f.update(far="Following", watch=watched, wc=-1, rewatch=rewatch)
            self.run_.s.append(dict(last, n=f["n"], ut=f["ut"], rut=f["ut"], lon=last["lon"] + off))
        return self.ship(self.run_.compare(), SHIP, "replay")

    def test_a_rewatch_holds_the_ship_it_ends_with_for_three_seconds_and_no_other_or_longer(self):
        said = self.held_in_a_rewatch()
        self.assertEqual(gc.OK, said["verdict"], said["said"])
        self.assertIn("held at its end while it is watched", [a["what"] for a in said["said"]])
        for case in ({"watched": POD}, {"watched": None}, {"ended": 57}, {"off": 0.001}, {"rewatch": 0}):
            self.run_ = Run()
            said = self.held_in_a_rewatch(**case)
            self.assertEqual(gc.FAULT, said["verdict"], case)
            self.assertIn("drawn when nothing of it may be", [a["what"] for a in said["said"]], case)

    def rests(self, a=52, b=56, told=True, off=0.0, drawn=True, watched=SHIP, near=True, warp=1.0, seen=1e9, real=False):
        """Nothing records the replay's ship between ``a`` and ``b``; its next recording goes on from there. The calculated flight
        names where it is until then, and the game draws it ``off`` metres from there, up to ``seen``."""
        after = "e" * 32
        next(e for e in self.run_.e if e.get("kind") == "ship" and e["ship"] == SHIP)["recordings"].append(after)
        gap = self.run_.expected(1, SHIP, a, b)
        gone = {id(x) for x in gap}
        self.run_.e = [e for e in self.run_.e if id(e) not in gone]
        if told:
            self.run_.e += [{"k": "rest", "n": x["n"], "ut": x["ut"], "id": SHIP, "next": after, "body": x["body"], "lat": x["lat"], "lon": x["lon"], "alt": x["alt"], **({"real": 1} if real else {})} for x in gap]
        for row in self.run_.expected(1, SHIP, b) + self.run_.ghosts(1, SHIP, b):
            row["id"] = after
        for f in self.run_.s:
            if f["k"] == "f" and f["rewatch"] and T0 + a <= f["ut"] < T0 + b:
                at = next(x for x in gap if x["n"] == f["n"])
                f.update(watch=watched, warp=warp, sbody=at["body"], slat=at["lat"], slon=at["lon"] + (0.0 if near else 90.0), salt=at["alt"])
        east(self.run_.ghosts(1, SHIP, a, b), off)
        hidden = {id(g) for g in self.run_.ghosts(1, SHIP, a, b) if not drawn or g["ut"] >= T0 + seen}
        self.run_.s = [g for g in self.run_.s if id(g) not in hidden]
        return self.ship(self.run_.compare(), SHIP, "replay")

    def test_between_two_recordings_a_ship_is_drawn_where_it_was_left_watched_or_not(self):
        # It stands from 52 on; from 32 on it is under way, on the orbit its recording ended on.
        for case in ({}, {"watched": POD}, {"watched": None}, {"a": 32, "b": 36}, {"real": True}):
            self.run_ = Run()
            said = self.rests(**case)
            self.assertEqual(gc.OK, said["verdict"], (case, said["said"]))
            self.assertIn("drawn where it was left until its next recording begins or it leaves the world", [a["what"] for a in said["said"]], case)

    def test_but_not_off_that_place_and_not_when_nothing_takes_it_on(self):
        for case in ({"off": 50.0}, {"told": False}, {"a": 32, "b": 36, "off": 50.0}):
            self.run_ = Run()
            said = self.rests(**case)
            self.assertEqual(gc.FAULT, said["verdict"], case)
            self.assertIn("drawn when nothing of it may be", [a["what"] for a in said["said"]], case)

    def test_a_ship_that_is_gone_between_two_recordings_is_missing(self):
        for case in ({}, {"watched": None}, {"a": 32, "b": 36}, {"drawn": True, "seen": 54}):
            self.run_ = Run()
            said = self.rests(**dict({"drawn": False}, **case))
            self.assertEqual(gc.FAULT, said["verdict"], case)
            self.assertIn(("not drawn", "between two of its recordings"), [(a["what"], a["why"]) for a in said["said"]], case)

    def test_but_only_where_it_could_be_seen(self):
        for case in ({"near": False, "watched": POD}, {"warp": 100.0}, {"told": False}, {"real": True}):
            self.run_ = Run()
            said = self.rests(drawn=False, **case)
            self.assertNotIn("not drawn", [a["what"] for a in said["said"]], case)
            self.assertNotEqual(gc.FAULT, said["verdict"], case)

    def early(self, fl, off):
        """The ship is drawn in the 3 s before the first recorded moment, ``off`` metres from its start."""
        of = {r["n"]: r["fl"] for r in self.run_.e if r.get("k") == "at"}
        first = self.run_.ghosts(fl, SHIP)[0]
        for f in [r for r in self.run_.s if r["k"] == "f" and of[r["n"]] == fl and r["ut"] < first["ut"]]:
            self.run_.s.append(dict(first, n=f["n"], ut=f["ut"], rut=f["ut"] - first["ut"] + T0))
        east([r for r in self.run_.s if r["k"] == "g" and of[r["n"]] == fl and r["ut"] < first["ut"]], off)
        return self.ship(self.run_.compare(), SHIP, "replay" if fl == 1 else "loop")

    def test_a_rewatch_may_show_the_ship_on_the_pad_before_the_recording_begins(self):
        said = self.early(1, 0.0)
        self.assertEqual(gc.OK, said["verdict"], said["said"])
        self.assertIn("stands at its start before the replay begins", [a["what"] for a in said["said"]])

    def test_the_first_calculated_moment_is_a_step_into_the_climb(self):
        # It flies 14 m in the half second after its first moment, so it may have flown as much in the one before.
        said = self.early(1, 12.0)
        self.assertEqual(gc.OK, said["verdict"], said["said"])

    def test_but_nowhere_else_and_not_in_a_loop(self):
        self.assertEqual(gc.FAULT, self.early(1, 300.0)["verdict"])
        self.run_ = Run()
        self.assertEqual(gc.FAULT, self.early(2, 0.0)["verdict"])

    def test_another_recorded_time(self):
        for g in self.run_.ghosts(2, SHIP, 26, 28):
            g["rut"] += 3.0
        self.only("shows another recorded time")

    def test_fewer_parts_than_the_replay(self):
        for g in self.run_.ghosts(2, SHIP, 30, 34):
            g["parts"] = 3
        self.only("draws another number of parts")

    def test_a_recording_left_out(self):
        self.run_.drop(self.run_.ghosts(2, POD))
        self.only("not drawn", POD)

    def test_a_part_the_calculated_flight_leaves_out_is_its_fault(self):
        self.run_.drop(self.run_.ghosts(2, STAGE) + self.run_.expected(2, STAGE))
        self.run_.finding("A2", "Fault", STAGE, "Stage", "a recorded part is never shown")
        report = self.run_.compare()
        self.assertEqual(gc.FAULT, report["verdict"])

    def test_a_planned_difference_whose_check_failed(self):
        self.run_.finding("A4", "Fault", SHIP)
        self.only("turned with its body, not as planned")

    def test_a_planned_difference_nothing_checked(self):
        self.run_.e = [r for r in self.run_.e if not (r.get("kind") == "finding" and r["check"] in ("A3", "A4", "A6"))]
        self.assertEqual(gc.NOT_MEASURED, self.ship(self.run_.compare())["verdict"])

    def test_a_calculated_flight_that_changes_the_shape_of_a_flown_stretch(self):
        for x, g in zip(self.run_.expected(2, SHIP, 25, 40), self.run_.ghosts(2, SHIP, 25, 40)):
            x["alt"] += 5000.0
            g["alt"] += 5000.0
        self.only("a flown stretch has another shape than recorded")

    def test_a_calculated_flight_that_leaves_the_recorded_ground(self):
        for x, g in zip(self.run_.expected(2, SHIP, 49, 52), self.run_.ghosts(2, SHIP, 49, 52)):
            x["lon"] += 0.01
            g["lon"] += 0.01
        self.only("the calculated flight leaves the recorded ground")

    def test_too_few_samples(self):
        # No frames at all between the first and the last second of the pod.
        gone = {r["n"] for r in self.run_.s if r["k"] == "f" and r["rewatch"] == 0 and 30.2 < r["ut"] - LAUNCH < 59.2}
        self.run_.s = [r for r in self.run_.s if r.get("n") not in gone]
        self.run_.e = [r for r in self.run_.e if r.get("n") not in gone]
        pod = self.ship(self.run_.compare(), POD)
        self.assertEqual(gc.NOT_MEASURED, pod["verdict"])
        self.assertTrue(any(a["what"].startswith("fewer than 3 good samples") for a in pod["said"]))

    def test_the_longest_stretch_nobody_saw_is_said(self):
        gone = {r["n"] for r in self.run_.s if r["k"] == "f" and r["rewatch"] == 0 and 32 < r["ut"] - LAUNCH < 46}
        self.run_.s = [r for r in self.run_.s if r.get("n") not in gone]
        self.run_.e = [r for r in self.run_.e if r.get("n") not in gone]
        said = [a for a in self.ship(self.run_.compare())["said"] if a["what"].startswith("the longest stretch")]
        self.assertEqual([14.0], [a["worst"] for a in said])

    def test_an_event_nothing_was_seen_after(self):
        gone = {r["n"] for r in self.run_.s if r["k"] == "f" and r["rewatch"] == 0 and r["ut"] - LAUNCH >= 50}
        self.run_.s = [r for r in self.run_.s if r.get("n") not in gone]
        self.run_.e = [r for r in self.run_.e if r.get("n") not in gone]
        s = self.ship(self.run_.compare())
        self.assertEqual(gc.NOT_MEASURED, s["verdict"])
        self.assertIn("Landing Kerbin", [a["why"] for a in s["said"]])

    def unseen(self, ghosts):
        """On a coast so fast that the game hides them."""
        for g in ghosts:
            g["on"] = 0
        for f in [f for f in self.run_.s if f["k"] == "f" and f["n"] in {g["n"] for g in ghosts}]:
            f["warp"] = 1000.0

    def second_launch(self):
        """The same launch again, 1000 s later."""
        run, more = self.run_, 100000
        of = {r["n"] for r in run.e if r.get("k") == "at" and r["fl"] == 2}
        for rows in (run.s, run.e):
            for r in [r for r in rows if r.get("n") in of]:
                r = dict(r, n=r["n"] + more, ut=r["ut"] + 1000.0)
                r.update({k: 1 for k in ("c", "wc") if k in r})
                rows.append(dict(r, rt=r["rt"] + more) if "rt" in r else r)
        for r in [r for r in run.e if r.get("launch") == 1]:
            r = dict(r, launch=2)
            r.update({k: r[k] + 1000.0 for k in ("liveUT", "lastLiveUT", "launchUT", "endUT") if k in r})
            r.update({"cycle": 1} if "cycle" in r else {})
            run.e.append(r)
        for launch in (1, 2):
            for kind, at in (("BurnStart", 12.0), ("Dock", 14.0)):
                run.e.append(dict(next(r for r in run.e if r.get("event") == "Liftoff" and r["launch"] == launch), event=kind, recordedUT=T0 + at,
                                  liveUT=LAUNCH + (launch - 1) * 1000.0 + at, lastLiveUT=LAUNCH + (launch - 1) * 1000.0 + at))

    def test_a_burn_seen_in_one_launch_need_not_be_seen_in_the_next_but_a_dock_must(self):
        self.second_launch()
        self.assertEqual(gc.PLANNED, self.run_.compare()["verdict"])
        self.unseen([g for g in self.run_.ghosts(2, SHIP, 0.0, 28.0) if g["c"] == 1])
        r = self.run_.compare()
        two = next(s for s in r["ships"] if s["ship"] == SHIP and s["launch"] == 2)
        said = {(a["verdict"], a["why"]) for a in two["said"]}
        self.assertIn((gc.NOTE, "BurnStart Kerbin"), said)
        self.assertIn((gc.NOT_MEASURED, "Dock Kerbin"), said)
        self.assertEqual(gc.PLANNED, next(s for s in r["ships"] if s["ship"] == SHIP and s["launch"] == 1)["verdict"])

    def test_the_replay_speaks_for_no_launch(self):
        self.run_.e.append(dict(next(r for r in self.run_.e if r.get("event") == "Liftoff"), event="BurnStart", recordedUT=T0 + 12, liveUT=LAUNCH + 12, lastLiveUT=LAUNCH + 12))
        self.run_.drop([f for f in self.run_.ghosts(2, SHIP, -5.0, 28.0)])
        said = [(a["verdict"], a["why"]) for a in self.ship(self.run_.compare())["said"]]
        self.assertIn((gc.NOT_MEASURED, "BurnStart Kerbin"), said)

    def test_a_liftoff_right_after_the_launch_is_not_asked_for_before_the_watch_starts(self):
        self.unseen(self.run_.ghosts(2, SHIP, -5.0, 3.0))
        s = self.ship(self.run_.compare())
        self.assertIn((gc.NOTE, "Liftoff"), {(a["verdict"], a["why"]) for a in s["said"]})
        self.assertEqual(gc.PLANNED, s["verdict"], s["said"])
        self.unseen(self.run_.ghosts(2, SHIP, -5.0, 16.0))
        self.assertEqual(gc.NOT_MEASURED, self.ship(self.run_.compare())["verdict"])

    def test_nothing_is_asked_for_after_a_dock_the_flight_ends_with(self):
        end = next(r for r in self.run_.e if r.get("event") == "End")
        self.run_.e.append(dict(end, event="Dock", recordedUT=end["recordedUT"] - 0.02, liveUT=end["liveUT"] - 0.02, lastLiveUT=end["lastLiveUT"] - 0.02))
        self.assertEqual(gc.PLANNED, self.ship(self.run_.compare())["verdict"])

    def test_the_last_seconds_nobody_watches_are_said_and_no_more_than_those(self):
        def cut(seconds):
            self.run_ = Run()
            gone = {r["n"] for r in self.run_.s if r["k"] == "f" and r["rewatch"] == 1 and r["ut"] - T0 > SPAN - seconds}
            self.run_.s = [r for r in self.run_.s if r.get("n") not in gone]
            self.run_.e = [r for r in self.run_.e if r.get("n") not in gone and not (r.get("kind") == "event" and r["event"] == "Landing")]
            return self.ship(self.run_.compare(), SHIP, "replay")
        s = cut(14.0)
        self.assertEqual(gc.OK, s["verdict"], s["said"])
        self.assertIn("nobody watched its last seconds", [a["what"] for a in s["said"]])
        self.assertEqual(gc.NOT_MEASURED, cut(20.0)["verdict"])

    def test_the_farthest_good_sample_is_said(self):
        east(self.run_.ghosts(2, SHIP, 30, 30.5), 2.0)
        self.assertAlmostEqual(2.0, self.ship(self.run_.compare())["worstGood"]["meters"], delta=0.1)

    def test_a_sample_on_a_joint_may_lie_on_either_piece_and_nowhere_else(self):
        # At recorded 20 the flight goes over to the turned piece.
        for off, verdict in ((0.0, gc.PLANNED), (5000.0, gc.FAULT)):
            self.run_ = Run()
            on = self.run_.ghosts(2, SHIP, 20, 20.5)
            for g in on:
                g["lon"] -= 40.0
            east(on, off)
            self.assertEqual(verdict, self.ship(self.run_.compare())["verdict"])

    # ------------------------------------------------------------------ what the first review planted and the comparison passed

    def both(self, plant, what, rec=SHIP, verdict=gc.FAULT):
        """The same fault once in the loop and once in the replay."""
        for fl, mode in ((2, "loop"), (1, "replay")):
            self.run_ = Run()
            plant(fl)
            self.only(what, rec, mode, verdict)

    def test_standing_aside_or_in_the_air_after_the_landing(self):
        self.both(lambda fl: east(self.run_.ghosts(fl, SHIP, 53, 61), 190.0), "stands off its place")
        def up(fl):
            for g in self.run_.ghosts(fl, SHIP, 53, 61):
                g["alt"] += 190.0
        self.both(up, "stands off its place")

    def test_aside_on_the_pad_and_through_the_ascent(self):
        for a, b in ((0, 1.5), (0, 20), (3.5, 45)):
            self.both(lambda fl: east(self.run_.ghosts(fl, SHIP, a, b), 300.0), "stands off its place")

    def test_aside_on_the_last_way_down(self):
        self.both(lambda fl: east(self.run_.ghosts(fl, SHIP, 40, 47.5), 190.0), "stands off its place")

    def far_out(self, body, radius, alt, a, b):
        """Both passes are flown over another body, or far over their own, between two recorded times."""
        if body != "Kerbin":
            self.run_.s.insert(0, {"k": "body", "name": body, "radius": radius})
        for fl in (1, 2):
            for x, g in zip(self.run_.expected(fl, SHIP, a, b), self.run_.ghosts(fl, SHIP, a, b)):
                x.update(body=body, rbody=body, alt=alt, ralt=alt, lon=x["rlon"], rsrc="orbit")
                g.update(body=body, alt=alt, lon=x["rlon"], org=0)

    def test_aside_in_orbit_and_on_the_way_around_the_sun(self):
        for body, radius, alt, off in (("Kerbin", RADIUS, 1e5, 500.0), ("Sun", 2.616e8, 1.4e10, 1.2e7)):
            for fl, mode in ((2, "loop"), (1, "replay")):
                self.run_ = Run()
                self.far_out(body, radius, alt, 28, 42)
                self.assertNotEqual(gc.FAULT, self.ship(self.run_.compare(), SHIP, mode)["verdict"])
                for g in self.run_.ghosts(fl, SHIP, 30, 40):
                    g["lon"] += math.degrees(off / (radius + alt))
                self.assertIn("stands off its place", [a["what"] for a in self.ship(self.run_.compare(), SHIP, mode)["said"] if a["verdict"] == gc.FAULT])

    def test_the_float_grid_widens_the_limit_only_far_from_the_scene(self):
        for org, verdict in ((0.0, gc.FAULT), (1e8, gc.PLANNED)):
            self.run_ = Run()
            for g in self.run_.ghosts(2, SHIP, 26, 30):
                g["org"] = org
            east(self.run_.ghosts(2, SHIP, 26, 30), 20.0)
            self.assertEqual(verdict, self.ship(self.run_.compare())["verdict"])

    def test_warp_alone_widens_nothing(self):
        for f in self.run_.frames(26, 30):
            f["warp"] = 50.0
        east(self.run_.ghosts(2, SHIP, 26, 30), 15.0)
        self.only("stands off its place")

    def test_what_a_recording_does_not_say_between_its_points_excuses_no_ship_that_stands(self):
        for a, b, verdict in ((30, 34, gc.OK), (53, 61, gc.FAULT)):
            self.run_ = Run()
            for x in self.run_.expected(1, SHIP):
                x["rtol"] = 20.0
            east(self.run_.ghosts(1, SHIP, a, b), 15.0)
            self.assertEqual(verdict, self.ship(self.run_.compare(), SHIP, "replay")["verdict"])

    def sparse(self, rtol, off, a=30, b=43, **more):
        """Two recorded points 13 s apart in the replay: the way between them may bend by ``rtol`` metres, and the ghost is ``off``."""
        self.run_ = Run()
        for x in self.run_.expected(1, SHIP, a, b):
            x.update(rtol=rtol, **more)
            if more.get("bend"):
                x.update(abody=x["body"], alat=x["lat"], alon=x["lon"] + math.degrees(more["bend"] / RADIUS), aalt=x["alt"])
        east(self.run_.ghosts(1, SHIP, a, b), off)
        return self.ship(self.run_.compare(), SHIP, "replay")

    def test_two_points_far_apart_prove_no_place_beside_the_line_between_them(self):
        # Stages of mun-landing-recorded: 750 m of bend were allowed, and 300 and 700 m aside for 13 s read ok.
        self.assertEqual(gc.OK, self.sparse(750.0, 0.0)["verdict"])
        for off in (12.0, 100.0, 300.0, 700.0):
            s = self.sparse(750.0, off)
            self.assertEqual(gc.NOT_MEASURED, s["verdict"], s["said"])
            said = next(a for a in s["said"] if a["what"] == gc.FAR_POINTS)
            self.assertEqual(26, said["times"])
            self.assertAlmostEqual(off, said["worst"], delta=1.0)
        self.assertEqual(gc.FAULT, self.sparse(750.0, 900.0)["verdict"])
        self.assertEqual(gc.OK, self.sparse(35.0, 30.0)["verdict"])
        self.assertEqual(gc.FAULT, self.sparse(35.0, 60.0)["verdict"])

    def test_where_the_game_draws_the_straight_line_nothing_is_allowed_for_a_bend(self):
        for bend in (20.0, 750.0):
            self.assertEqual(gc.OK, self.sparse(bend, 3.0, bend=0.0)["verdict"])
            self.assertEqual(gc.FAULT, self.sparse(bend, 15.0, bend=0.0)["verdict"])

    def test_a_bent_way_is_held_to_its_own_place(self):
        # On the straight line (0) a ghost is as wrong as past the bend: it did not bend at all.
        self.assertEqual([gc.OK, gc.FAULT, gc.FAULT, gc.FAULT], [self.sparse(90.0, off, bend=35.0)["verdict"] for off in (35.0, 0.0, 17.0, 55.0)])
        # The game's own rule may not excuse more than the recorded speeds allow.
        self.assertEqual(gc.FAULT, self.sparse(20.0, 35.0, bend=35.0)["verdict"])

    def test_every_other_sample_on_the_line_of_a_bent_way(self):
        self.sparse(90.0, 35.0, bend=35.0)
        rows = self.run_.ghosts(1, SHIP, 30, 43)
        east(rows[::2], -35.0)
        s = self.ship(self.run_.compare(), SHIP, "replay")
        self.assertEqual(len(rows[::2]), next(a["times"] for a in s["said"] if a["what"] == "stands off its place"))

    def test_a_bend_past_the_ceiling_that_no_speed_bears_out_is_never_ok(self):
        # Only the game's own rule says how far: a ghost on it proves nothing, one elsewhere did not even follow it.
        for bend in (60.0, 300.0, 900.0):
            s = self.sparse(bend * 1.5, bend, bend=bend)
            self.assertEqual((gc.NOT_MEASURED, bend), (s["verdict"], next(a["worst"] for a in s["said"] if a["what"] == gc.WIDE_BEND)))
            for off in (0.0, bend / 2):
                self.assertEqual(gc.FAULT, self.sparse(bend * 1.5, off, bend=bend)["verdict"])

    def test_a_bend_the_recorded_speeds_bear_out_has_no_ceiling(self):
        borne = dict(bendoff=0.1, bendtol=0.4, bendopen=1.5)
        for bend in (60.0, 300.0):
            self.assertEqual(gc.OK, self.sparse(bend * 1.5, bend, bend=bend, **borne)["verdict"])
            for off in (0.0, bend / 2):
                self.assertEqual(gc.FAULT, self.sparse(bend * 1.5, off, bend=bend, **borne)["verdict"])
        # The speeds are off, are allowed so much that they say nothing, or are not there at one of the ends.
        for no in (dict(bendoff=0.5), dict(bendtol=50.0, bendopen=41.0), dict(bendoff=None), dict(bendopen=None)):
            s = self.sparse(90.0, 60.0, bend=60.0, **dict(borne, **no))
            self.assertEqual(gc.NOT_MEASURED, s["verdict"], no)
            self.assertIn(gc.WIDE_BEND, [a["what"] for a in s["said"]], no)
        # Under the ceiling they change nothing.
        self.assertEqual(gc.OK, self.sparse(90.0, 35.0, bend=35.0, bendoff=5.0, bendtol=0.4, bendopen=1.5)["verdict"])

    def test_a_loop_bends_as_its_recording_does(self):
        def launch(bend, off, **more):
            self.run_ = Run()
            for x in self.run_.expected(2, SHIP, 5, 15):
                x.update(rtol=bend * 1.5, bend=bend, abody=x["body"], alat=x["rlat"], alon=x["rlon"] + math.degrees(bend / RADIUS), aalt=x["ralt"], **more)
                x["lon"] += math.degrees(off / RADIUS)
            east(self.run_.ghosts(2, SHIP, 5, 15), off)
            return self.ship(self.run_.compare())["verdict"]
        self.assertEqual(gc.PLANNED, launch(35.0, 35.0))
        self.assertEqual(gc.NOT_MEASURED, launch(60.0, 60.0))
        self.assertEqual(gc.PLANNED, launch(60.0, 60.0, bendoff=0.1, bendtol=0.4, bendopen=1.5))

    def test_a_loop_is_not_the_same_as_its_recording_where_two_points_far_apart_leave_it_open(self):
        def launch(higher, bend):
            self.run_ = Run()
            for x, g in zip(self.run_.expected(2, SHIP, 30, 43), self.run_.ghosts(2, SHIP, 30, 43)):
                x["rtol"] = bend
                x["alt"] += higher
                g["alt"] += higher
            return self.ship(self.run_.compare())
        self.assertEqual(gc.PLANNED, launch(0.0, 750.0)["verdict"])
        s = launch(300.0, 750.0)
        self.assertEqual(gc.NOT_MEASURED, s["verdict"], s["said"])
        self.assertIn(gc.FAR_POINTS, [a["what"] for a in s["said"]])
        self.assertEqual(gc.FAULT, launch(300.0, 35.0)["verdict"])

    def test_a_single_jump_the_calculated_flight_does_not_make(self):
        g = self.run_.ghosts(2, SHIP, 26, 26.5)
        east(g, 300.0)
        g[0]["why"] = "jump"
        said = [a["what"] for a in self.ship(self.only("jumps where"))["said"] if a["verdict"] == gc.FAULT]
        self.assertIn("jumps where the calculated flight does not", said)

    def test_a_jump_of_a_ship_far_from_the_scene_is_as_fine_as_the_games_numbers(self):
        for off, verdict in ((3000.0, gc.PLANNED), (60000.0, gc.FAULT)):
            self.run_ = Run()
            for g in self.run_.ghosts(2, SHIP):
                g["org"] = 8e10
            g = self.run_.ghosts(2, SHIP, 26, 26.5)
            east(g, off)
            g[0]["why"] = "jump"
            self.assertEqual(verdict, self.ship(self.run_.compare())["verdict"], off)

    def test_a_ghost_just_built_is_not_drawn_yet(self):
        def start(*lines):
            self.run_ = Run()
            for f in self.run_.frames(-10, 100):
                f["sbody"] = "Mun"
            for g, line in zip(self.run_.ghosts(2, POD), lines):
                g.update(line)
            return self.run_.compare()
        off, far = {"on": 0, "why": "first"}, {"on": 0, "hid": "far"}
        said = self.ship(start(off, far, far, far, far, far), POD)
        self.assertNotIn("not drawn", [a["what"] for a in said["said"]])
        self.assertIn("just built, its mesh comes on in a moment", [a["why"] for a in said["said"]])
        # One that stays off with no reason is not drawn.
        self.assertEqual(gc.FAULT, self.ship(start(off, *[{"on": 0}] * 6), POD)["verdict"])
        # And one that is built again and again.
        self.assertEqual(gc.FAULT, self.ship(start(*[off] * 6), POD)["verdict"])
        # Gone for a second and built again: the moment until the mesh is on is part of the gap.
        gone = {"on": 0}
        gaps = [a["worst"] for a in self.ship(start({}, gone, gone, off, {}, {}), POD)["said"] if "not drawn" in a["what"]]
        self.assertEqual([2.0], gaps)
        # The first line of one launch's ship says nothing of another launch's.
        lines = [dict(line, k="g", id=POD, n=n, ut=n * 0.5, c=c) for n, c, line in ((10, 0, off), (10, 1, off), (11, 0, far), (11, 1, {"on": 0}))]
        self.assertEqual({(10, 5.0, POD, 0)}, gc._Comparison._just_built(None, lines))

    def test_a_jump_the_calculated_flight_makes_too(self):
        for g in self.run_.ghosts(2, SHIP, 20, 20.5) + self.run_.ghosts(2, SHIP, 45, 45.5):
            g["why"] = "jump"
        self.assertEqual(gc.PLANNED, self.ship(self.run_.compare())["verdict"])

    def test_counted_from_another_body_than_the_calculated_flight_has(self):
        # The expected place is written over the body the game used, so the two agree; the flight itself is over Kerbin.
        self.far_out("Sun", 2.616e8, 1.4e10, 28, 32)
        for x in self.run_.expected(2, SHIP, 28, 32):
            x["own"] = "Kerbin"
        self.only("at the wrong body")

    def test_half_its_parts(self):
        def half(fl):
            for g in self.run_.ghosts(fl, SHIP):
                g["parts"] = g["of"] // 2
        for passes_ in ((2,), (1,), (1, 2)):
            self.run_ = Run()
            for fl in passes_:
                half(fl)
            report = self.run_.compare()
            for fl in passes_:
                s = self.ship(report, SHIP, "loop" if fl == 2 else "replay")
                self.assertIn("draws another number of parts than are on it", [a["what"] for a in s["said"] if a["verdict"] == gc.FAULT])

    def test_the_count_of_the_game_is_held_to_the_recording(self):
        self.assertEqual(gc.PLANNED, self.ship(self.run_.compare())["verdict"])
        # The game takes four parts off that no event of the recording drops, and draws what is left whole.
        for g in self.run_.ghosts(1, SHIP, 30, 61) + self.run_.ghosts(2, SHIP, 30, 61):
            g["parts"] = g["of"] = 1
        r = self.run_.compare()
        for mode in ("loop", "replay"):
            self.assertIn("has another number of parts than the recording leaves it", [a["what"] for a in self.ship(r, SHIP, mode)["said"] if a["verdict"] == gc.FAULT])

    def test_a_count_of_the_game_that_nothing_is_held_to_is_not_measured(self):
        # Both counts halved in both passes: only the recording can tell, and this expectation file does not say.
        for x in self.run_.e:
            x.pop("rparts", None)
        for fl in (1, 2):
            for g in self.run_.ghosts(fl, SHIP):
                g["parts"] = g["of"] = g["of"] // 2
        r = self.run_.compare()
        for mode in ("loop", "replay"):
            s = self.ship(r, SHIP, mode)
            self.assertEqual(gc.NOT_MEASURED, s["verdict"], s["said"])
            self.assertIn("its parts were not held to the recording", [a["what"] for a in s["said"]])

    def test_each_recording_of_a_ship_has_its_parts_held(self):
        # minmus-station-recorded: the recording after a dock names no parts, and three of its five missing read ok.
        next(r for r in self.run_.e if r.get("kind") == "ship" and r["ship"] == SHIP)["recordings"] = [SHIP, POD]
        self.assertNotIn("its parts were not held to the recording", [a["what"] for a in self.ship(self.run_.compare(), SHIP, "replay")["said"]])
        for x in self.run_.expected(1, POD):
            del x["rparts"]
        for g in self.run_.ghosts(1, POD):
            g["parts"] = g["of"] = 2
        s = self.ship(self.run_.compare(), SHIP, "replay")
        self.assertEqual(gc.NOT_MEASURED, s["verdict"], s["said"])
        self.assertIn("the expectation file does not count those of bbbbbbbb", [a["why"] for a in s["said"]])

    def alone(self):
        """The loop without a replay."""
        gone = {r["n"] for r in self.run_.e if r.get("k") == "at" and r["fl"] == 1}
        self.run_.s = [r for r in self.run_.s if r.get("n") not in gone]
        self.run_.e = [r for r in self.run_.e if r.get("n") not in gone and r.get("fl") != 1]

    def test_parts_without_a_replay(self):
        self.alone()
        self.assertEqual(gc.PLANNED, self.run_.compare()["verdict"])
        for g in self.run_.ghosts(2, SHIP):
            g["parts"] = 1
        self.assertEqual(gc.FAULT, self.ship(self.run_.compare())["verdict"])

    def test_parts_nothing_counts_are_not_measured(self):
        for g in self.run_.s:
            g.pop("of", None)
        self.assertEqual(gc.PLANNED, self.ship(self.run_.compare())["verdict"])
        self.alone()
        s = self.ship(self.run_.compare())
        self.assertEqual(gc.NOT_MEASURED, s["verdict"])
        self.assertIn("its parts were not counted", [a["what"] for a in s["said"]])

    def hide(self, rec, a, b, scene=None, far="Following"):
        """Switched off as too far away, the scene ``scene`` metres above the ship, or not said where."""
        for f, x in zip(self.run_.frames(a, b), self.run_.expected(2, rec, a, b)):
            f["far"] = far
            if far == "Idle":
                f["watch"] = None
            if scene is not None:
                f.update(sbody="Kerbin", slat=x["lat"], slon=x["lon"], salt=x["alt"] + scene)
        for g in self.run_.ghosts(2, rec, a, b):
            # An old file: it holds the place of the scene for a ghost that is off.
            g.update(on=0, hid="far", org=0, lat=0.0, lon=100.0, alt=4e6)

    def test_hidden_as_too_far_away(self):
        for rec, scene, far, verdict in ((SHIP, 0.0, "Following", gc.FAULT), (SHIP, 5e5, "Following", gc.FAULT), (SHIP, None, "Following", gc.FAULT),     # the watched one
                                         (POD, 200.0, "Following", gc.FAULT), (POD, None, "Following", gc.FAULT), (POD, 5e5, "Following", gc.NOT_MEASURED),
                                         (POD, 200.0, "Idle", gc.FAULT), (POD, 5e5, "Idle", gc.NOT_MEASURED),
                                         (POD, gc.MESH_RANGE - 1000.0, "Following", gc.FAULT), (POD, gc.MESH_RANGE + 1000.0, "Following", gc.NOT_MEASURED)):
            self.run_ = Run()
            self.hide(rec, 35, 44, scene, far)
            self.assertEqual(verdict, self.ship(self.run_.compare(), rec)["verdict"], (rec[:1], scene, far))

    def test_the_watched_ship_is_never_too_far_away_in_the_near_watch_either(self):
        self.hide(SHIP, 35, 44, 8e4)
        for f in self.run_.frames(35, 44):
            f["far"] = "Idle"
        self.assertEqual(gc.FAULT, self.ship(self.run_.compare())["verdict"])

    def test_the_range_of_a_mesh_is_the_games_own(self):
        self.assertEqual(50000.0, gc.game_meters("LoopSimplifiedMeters"))
        self.assertEqual(gc.MESH_RANGE, gc.game_meters("LoopSimplifiedMeters"))
        with self.assertRaises(ValueError):
            gc.game_meters("NoSuchMeters")

    def test_nobody_watches_between_two_watches(self):
        self.hide(POD, 35, 39, None, "Idle")
        self.hide(SHIP, 35, 39, None, "Idle")
        r = self.run_.compare()
        self.assertEqual((gc.PLANNED, gc.PLANNED), (self.ship(r)["verdict"], self.ship(r, POD)["verdict"]))

    def beside(self, near):
        for x, g in zip(self.run_.expected(2, SHIP, 30, 40), self.run_.ghosts(2, SHIP, 30, 40)):
            x.update(beside=7, gap=30.0)
            if near is not None:
                g.update(nearPid=7, nearM=near)
        return self.ship(self.run_.compare())

    def test_beside_the_live_station(self):
        for near, off, verdict in ((30.0, 0.0, gc.PLANNED), (30.0, 40.0, gc.PLANNED), (80.0, 0.0, gc.FAULT), (None, 0.0, gc.NOT_MEASURED), (None, 40.0, gc.FAULT)):
            self.run_ = Run()
            east(self.run_.ghosts(2, SHIP, 30, 40), off)
            self.assertEqual(verdict, self.beside(near)["verdict"], (near, off))

    def test_a_ship_that_comes_over_to_the_live_station(self):
        # On its way over: 200 m of its place come from a station whose side is not known, so it can be up to 400 m elsewhere, and
        # 900 to 1,300 m from the station.
        for near, off, verdict in ((1000.0, 0.0, gc.PLANNED), (1300.0, 380.0, gc.NOT_MEASURED), (None, 380.0, gc.NOT_MEASURED),
                                   (1330.0, 380.0, gc.FAULT), (870.0, 0.0, gc.FAULT), (1000.0, 480.0, gc.FAULT), (None, 480.0, gc.FAULT)):
            self.run_ = Run()
            east(self.run_.ghosts(2, SHIP, 30, 40), off)
            for x, g in zip(self.run_.expected(2, SHIP, 30, 40), self.run_.ghosts(2, SHIP, 30, 40)):
                x.update(beside=7, gap=1000.0, side=200.0, over=1100.0)
                if near is not None:
                    g.update(nearPid=7, nearM=near)
            self.assertEqual(verdict, self.ship(self.run_.compare())["verdict"], (near, off))

    def test_the_last_steps_onto_the_live_station(self):
        # The second flight of FFL-171: 17 m of its own path left, the same way or against the 245 m beside the station.
        for near, gap, over, verdict in ((262.26, 246.0, 17.3, gc.NOT_MEASURED), (292.85, 260.41, 33.4, gc.NOT_MEASURED), (280.0, 246.0, 17.3, gc.FAULT),
                                         (262.26, 246.0, 0.0, gc.FAULT), (200.0, 246.0, 17.3, gc.FAULT)):
            self.run_ = Run()
            for x, g in zip(self.run_.expected(2, SHIP, 30, 40), self.run_.ghosts(2, SHIP, 30, 40)):
                x.update(beside=7, gap=gap, side=259.78 if gap > 250.0 else 245.05, over=over)
                g.update(nearPid=7, nearM=near)
            self.assertEqual(verdict, self.ship(self.run_.compare())["verdict"], (near, gap, over))

    def test_a_gap_is_as_long_as_the_time_it_was_not_seen(self):
        for step, a, b, verdict in ((0.5, 10.0, 11.0, gc.FAULT), (0.5, 10.0, 10.5, gc.PLANNED), (0.25, 10.0, 11.0, gc.FAULT), (0.25, 10.0, 11.5, gc.FAULT)):
            self.run_ = Run(step)
            self.run_.drop(self.run_.ghosts(2, SHIP, a, b))
            self.assertEqual(verdict, self.ship(self.run_.compare())["verdict"], (step, a, b))

    def test_a_line_between_two_frames_ends_a_gap(self):
        self.run_.drop(self.run_.ghosts(2, SHIP, 30, 31))
        self.assertEqual(gc.FAULT, self.ship(self.run_.compare())["verdict"])
        x, g = self.run_.expected(2, SHIP, 30, 31)[0], self.run_.ghosts(2, SHIP, 31, 31.5)[0]
        ut = LAUNCH + 30.6
        self.run_.s.append(dict(g, n=99999, ut=ut, rut=T0 + 30.6, lon=x["lon"] + 0.0012, alt=g["alt"], why="shown"))
        self.run_.e += [{"k": "at", "n": 99999, "ut": ut, "fl": 2}, dict(x, n=99999, ut=ut, rut=T0 + 30.6, lon=x["lon"] + 0.0012, rlon=x["rlon"] + 0.0012, alt=g["alt"], ralt=g["alt"])]
        said = [(a["verdict"], a["what"], round(a["worst"], 2)) for a in self.ship(self.run_.compare())["said"] if "not drawn" in a["what"]]
        self.assertEqual([(gc.FAULT, "not drawn", 1.1)], said)

    def test_a_ship_the_calculated_flight_never_mentions_gets_a_line(self):
        self.run_.drop(self.run_.ghosts(2, STAGE) + self.run_.expected(2, STAGE))
        self.only("never drawn, and the calculated flight does not have it", STAGE, verdict=gc.NOT_MEASURED)

    def test_drawn_where_the_calculated_flight_has_no_place(self):
        for x in self.run_.expected(2, POD, 40, 44):
            x.update(lat=None, lon=None, alt=None, body=None, no="the positioner refused")
        self.only("drawn where the calculated flight has no place for it", POD, verdict=gc.NOT_MEASURED)

    def test_a_loop_that_runs_late(self):
        rows = self.run_.ghosts(2, SHIP)
        old = [dict(g) for g in rows]
        for i, g in enumerate(rows):
            g.update({k: old[max(0, i - 20)][k] for k in ("lat", "lon", "alt", "rut")})
        self.assertEqual(gc.FAULT, self.ship(self.run_.compare())["verdict"])

    def test_two_frames_can_have_one_time(self):
        for rows in (self.run_.s, self.run_.e):
            for r in [r for r in rows if r.get("ut") == LAUNCH + 33.0 and "n" in r]:
                rows.append(dict(r, n=r["n"] + 500000))
        self.assertEqual(gc.PLANNED, self.run_.compare()["verdict"])

    def test_a_replay_held_to_the_products_own_answer_says_so(self):
        for x in self.run_.expected(1, POD, 40, 44):
            x["rsrc"] = "product"
        s = self.ship(self.run_.compare(), POD, "replay")
        self.assertIn((gc.NOTE, 8), {(a["verdict"], a["times"]) for a in s["said"] if a["what"].startswith("its recorded place is the product's own answer")})

    def test_the_watch_and_the_camera_stay_on_a_ship(self):
        for field, value, what in (("watch", None, "the watch is on no ship"), ("cam", 90000.0, "the camera is far from the watched ship")):
            self.run_ = Run()
            for f in self.run_.frames(20, 23):
                f[field] = value
            whole = self.run_.compare()["whole"]
            self.assertEqual([(gc.FAULT, what)], [(w["verdict"], w["what"]) for w in whole])

    def test_a_map_icon_away_from_its_mesh(self):
        for f in self.run_.frames(20, 23):
            f["map"] = 1
        for g in self.run_.ghosts(2, SHIP, 20, 23):
            g["iconM"] = 40000.0
        self.only("its map icon stands elsewhere")

    def test_a_refused_flight_is_not_ok(self):
        self.run_.e[1]["refusal"] = "no launch window"
        self.assertIn((gc.NOT_MEASURED, "no calculated flight"), [(w["verdict"], w["what"]) for w in self.run_.compare()["whole"]])

    def test_no_samples_are_not_ok(self):
        self.assertEqual(gc.NOT_MEASURED, gc.compare([], [], [])["verdict"])

    def test_the_log(self):
        log = [BEGAN % TREE, "[LOG 10:00:00.000] [Parsek][INFO][X] fine", "[EXC 10:00:01.000] NullReferenceException: other", "\tOtherMod.Part.Update ()", "",
               "[LOG 10:00:01.500] Parsek.Something in a plain line"]
        self.assertEqual([], gc.parsek_log_errors(log))
        self.assertEqual(gc.PLANNED, self.run_.compare(log)["verdict"])
        bad = log + ["[EXC 10:00:02.000] NullReferenceException: x", "\tParsek.GhostPlaybackEngine.UpdatePlayback ()", "[ERR 10:00:03.000] [Parsek][ERROR][Y] broken 12",
                     "[ERR 10:00:04.000] [Parsek][ERROR][Y] broken 13"]
        self.assertEqual(["an exception of Parsek in the log", "an error of Parsek in the log"], [w for w, _ in gc.parsek_log_errors(bad)])
        self.assertEqual(gc.FAULT, self.run_.compare(bad)["verdict"])
        # CLG-2, first flight: a stock wheel failed while Parsek switched the ship, and Unity caught it there.
        caught = log + ["[EXC 10:00:02.000] NullReferenceException", "\tVehiclePhysics.VPWheelCollider.OnDisableVehicle ()",
                        "\tUnityEngine.DebugLogHandler:LogException(Exception, Object)", "\tParsek.FarWatchController:ForceSwitch(Vessel, String)"]
        self.assertEqual([], gc.parsek_log_errors(caught))
        self.assertEqual(gc.NOT_MEASURED, self.run_.compare(None)["verdict"])
        self.assertEqual(gc.NOT_MEASURED, self.run_.compare(log + ["[harness-artifact] 12 bytes left out here while reading"])["verdict"])

    def test_the_log_has_to_be_that_of_the_samples(self):
        def said(log):
            r = self.run_.compare(log)
            return r["verdict"], [w["why"] for w in r["whole"] if w["what"] == "the log is not that of these samples"]
        self.assertEqual((gc.PLANNED, []), said(iter([BEGAN % TREE])))
        for log, why in (([], "it began to sample 0 times, the samples 1 times"), (iter([]), "it began to sample 0 times, the samples 1 times"),
                         ([BEGAN % TREE] * 2, "it began to sample 2 times, the samples 1 times"), ([BEGAN % SHIP], "it followed another flight")):
            self.assertEqual((gc.NOT_MEASURED, [why]), said(log))
        # A calculated flight has no log, but one that is given has to be its own.
        del self.run_.s[0]["scene"]
        self.assertEqual((gc.PLANNED, []), said([]))
        self.assertEqual(gc.NOT_MEASURED, said(iter([]))[0])

    def test_a_file_cut_off_in_its_last_line_is_read(self):
        self.assertEqual([{"a": 1}], gc.load_lines(['{"a": 1}\n', '{"b": ']))
        with self.assertRaises(ValueError):
            gc.load_lines(['{"b": \n', '{"a": 1}\n'])

    def test_two_files_are_one_run(self):
        both = gc.join([[{"k": "f", "n": 1}, {"k": "f", "n": 2}], [{"k": "body"}, {"k": "f", "n": 1}]])
        self.assertEqual([1, 2, 4], [r["n"] for r in both if "n" in r])


class CompareToolTests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.TemporaryDirectory()
        self.addCleanup(self.dir.cleanup)
        self.path = lambda n: os.path.join(self.dir.name, n)
        run = Run()
        for name, rows in (("s.jsonl", run.s), ("e.jsonl", run.e)):
            with open(self.path(name), "w", encoding="utf-8") as f:
                f.writelines(json.dumps(r) + "\n" for r in rows)
        with open(self.path("KSP.log"), "w", encoding="utf-8") as f:
            f.write(BEGAN % TREE + "\n")
        self.quiet = open(os.devnull, "w")
        self.addCleanup(self.quiet.close)
        self.std = sys.stdout, sys.stderr
        sys.stdout = sys.stderr = self.quiet
        self.addCleanup(lambda: setattr(sys, "stdout", self.std[0]) or setattr(sys, "stderr", self.std[1]))

    def main(self, *args, **kw):
        return tool.main(["--tree", "0123", "--samples", self.path("s.jsonl"), "--log", self.path("KSP.log"), "--out", self.path("out")] + list(args), **kw)

    def test_it_writes_a_table_and_json(self):
        self.assertEqual(0, self.main("--expect", self.path("e.jsonl")))
        with open(self.path("out/0123.compare.json"), encoding="utf-8") as f:
            self.assertEqual("planned", json.load(f)["verdict"])
        with open(self.path("out/0123.compare.txt"), encoding="utf-8") as f:
            self.assertIn("VERDICT PLANNED", f.read())

    def test_a_log_kept_only_compressed_is_read(self):
        text = BEGAN % TREE + "\r\n[ERR 10:00:03.000] [Parsek][ERROR][Y] broken\r\n"
        beside, away = self.path("KSP.log.gz"), self.path("archive.log.gz")

        def verdict():
            rc = self.main("--expect", self.path("e.jsonl"))
            if rc == 3:
                return None
            with open(self.path("out/0123.compare.json"), encoding="utf-8") as f:
                return rc, [w["what"] for w in json.load(f)["whole"] if w["verdict"] == "fault"]
        os.remove(self.path("KSP.log"))
        self.assertIsNone(verdict())
        with gzip.open(away, "wb") as f:
            f.write(text.encode())
        slimrun.write_where(self.dir.name, away)
        self.assertEqual((1, ["an error of Parsek in the log"]), verdict())
        os.remove(self.path("KSP.log.where.txt"))
        self.assertIsNone(verdict())
        os.replace(away, beside)
        self.assertEqual((1, ["an error of Parsek in the log"]), verdict())
        # Cut off in the middle: no verdict rather than one on half a log.
        with open(beside, "rb") as f:
            half = f.read()[:-20]
        with open(beside, "wb") as f:
            f.write(half)
        self.assertIsNone(verdict())

    def test_it_asks_the_test_project_for_the_expectations(self):
        asked = []

        def run(cmd, env=None, **_):
            asked.append((cmd, env))
            with open(self.path("e.jsonl"), encoding="utf-8") as f, open(env["PARSEK_GHOST_COMPARE_OUT"], "w", encoding="utf-8") as g:
                g.write(f.read())
            return types.SimpleNamespace(returncode=0, stdout="")

        self.assertEqual(0, self.main("--save", self.dir.name, run=run))
        self.assertIn("--no-build", asked[0][0])
        self.assertEqual("0123", asked[0][1]["PARSEK_GHOST_COMPARE_TREE"])
        self.assertNotIn("PARSEK_GHOST_COMPARE_DRY", asked[0][1])
        self.assertNotIn("PARSEK_GHOST_COMPARE_ROUTE", asked[0][1])

    def test_a_save_that_holds_only_what_the_run_changed_is_refused(self):
        with open(self.path(slimrun.MANIFEST_NAME), "w", encoding="utf-8") as f:
            f.write("{}")
        with self.assertRaises(SystemExit):
            self.main("--save", self.dir.name, run=lambda *a, **k: self.fail("the C# side was asked"))

    def test_a_dry_flight_can_be_a_supply_route(self):
        env = tool.export_environment("save", "0123", "s", "o", dry=2, route=True)
        self.assertEqual(("2", "1"), (env["PARSEK_GHOST_COMPARE_DRY"], env["PARSEK_GHOST_COMPARE_ROUTE"]))

    def test_an_old_expectation_file_never_answers_for_a_failed_export(self):
        os.makedirs(self.path("out"))
        with open(self.path("e.jsonl"), encoding="utf-8") as f, open(self.path("out/0123.expect.jsonl"), "w", encoding="utf-8") as g:
            g.write(f.read())
        self.assertEqual(3, self.main("--save", self.dir.name, run=lambda *a, **k: types.SimpleNamespace(returncode=0, stdout="skipped")))


if __name__ == "__main__":
    unittest.main()
