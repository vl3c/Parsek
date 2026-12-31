"""Holds what the game drew of a mission's ghosts to what it had to draw.

Pure library behind ``harness/tools/compare_ghost_samples.py``. Two inputs, both JSON lines:

  - the samples of a run (``parsek-ghost-samples.jsonl``, docs/dev/design-autotest-autorun-hooks.md, "Ghost samples"):
    where each ghost stood in a frame, for which recorded time, and whether its mesh was drawn;
  - the expectations for exactly those frames (``Source/Parsek.Tests/LoopRules/GhostExpectations.cs``): where the
    calculated flight has each ghost, where the raw recording has it, and the ten checks of the calculated flight.

A replay (a rewatch, or a flight played after a rewind) is held to the recording. A launch of a loop or a route is held to
the calculated flight, and where that differs from the recording the difference must be of a kind the rules know and the
calculated checks must have passed it: else it is a fault, however exactly the game followed it.

Each ship of each launch gets one verdict: ``fault``; ``not measured`` when too little of it was seen; ``planned`` when it
differs from the recording only as planned; ``ok``. What was not seen is never called ok.
"""

import bisect
import collections
import json
import math
import os
import re

_CONFIG = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "Source", "Parsek", "Config", "ParsekConfig.cs")


def game_meters(name, path=_CONFIG):
    """A distance the game itself uses, read where it is defined, so that the two cannot part."""
    with open(path, encoding="utf-8-sig") as f:
        found = re.findall(r"^\s*internal const double %s = ([0-9.]+);" % re.escape(name), f.read(), re.M)
    if len(found) != 1:
        raise ValueError("ParsekConfig.cs defines %s %d times as a plain number" % (name, len(found)))
    return float(found[0])


OK, NOTE, PLANNED, NOT_MEASURED, FAULT = "ok", "note", "planned", "not measured", "fault"
# A note is about single frames that say nothing: it changes no verdict, the count of good samples does.
_WORSE = {OK: 0, NOTE: 0, PLANNED: 1, NOT_MEASURED: 2, FAULT: 3}

# Fixed before the first flight (docs/dev/plans/plan-career-loop-check.md, section 4).
# The game puts a ghost within 0.01 m of the calculated flight, and of the recording up to what the recording does not say between
# two of its points (rtol). So the limit is a few metres, and what a sample may be off beyond them has a named cause of its own.
PLACE_METERS = 5.0
BEND_METERS = 40.0                         # a way that bends, or may bend, by more than this between two points proves no place on it
STANDS_SPEED = 1.0                         # a ship slower than this over the ground stands: nothing happens between its points
# A ghost nobody watches has no mesh from here on (docs/parsek-flight-recorder-design.md 11.4; GhostPlaybackLogic.ApplyDistanceLodPolicy).
MESH_RANGE = game_meters("LoopSimplifiedMeters")
TURN_METERS = 30.0                         # a second squared: more than a ship under way bends off a straight line
JUMP_METERS = 100.0                        # GhostSampleLog.JumpMeters
DOCK_GAP_METERS = 15.0                     # two reference points on the station are not the same point
JUST_BUILT = "just built, its mesh comes on in a moment"
BLINK_SECONDS = 1.0                        # Situations.SameMomentSeconds
EYE_SECONDS = 0.4                          # shorter on the screen than this is not told apart from a loading ghost
MESH_WARP = 50.0                           # above it the flight view hides ghosts (GhostPlaybackLogic.ShouldSuppressGhosts)
TICK_SECONDS = 0.02
LEAST_SAMPLES = 3                          # good ones, of each recording a launch shows
EVENT_SECONDS = 12.0                       # each side of an event needs a good sample this near
END_SECONDS = 16.0                         # but the end this near: a watch counts down to it, so a lane leaves some seconds before
SPEED_LEAST, SPEED_SHARE, SPEED_RUN = 5.0, 0.02, 3
CAMERA_METERS = 10000.0
TIME_SECONDS = 0.1
SHAPE_SHARE = 0.1                          # of the way flown between two samples, and of the change of speed over a burn
SHAPE_SPEED = 8.0                          # m/s; a place may bend some metres between two points, read here over seconds
FREE_SPEED = 1.5                           # m/s; a coast changes its speed by gravity alone
ROUNDING = math.radians(2e-9)              # of the distance; the places are written to 9 decimals of a degree: 0.6 m at Jool, seen from the Sun
CHORD_SECONDS = 5.0                        # the speeds of a burn are read over ways this long, a short burn over a quarter of itself
# What a launch only repeats: seen in one pass of the run it need not be seen in each. Where a flight meets the ground, a
# station or another body is decided anew for every launch, and is never excused.
REPEATED = ("BurnStart", "BurnEnd", "Start", "End")
WATCH_STARTS = 5.0                         # a watch can start only when the ghost of the launch exists, some seconds after it
HOLDS_END = -2                             # the launch a watch is on ("wc") while it holds the ship at its end, 3 s (WatchModeController)
HOLD_SECONDS = 3.5                         # those 3 s in a rewatch, whose watch is on no launch, and one sample more
LEAD_SECONDS = 15.0                        # a rewatch begins up to this long before the recording

# The checks of the calculated flight that have to have passed for a kind of difference to be a planned one.
NEEDS = {
    "turned with its body": ("A3", "A4", "A6"),
    "turned way": ("A4", "A5", "A6"),
    "aimed arc": ("A4", "A5", "A6"),
    # Flown parts keep their shape; where they sit on the coasts between them moves (route-and-loop-rules.md, section 2).
    "burn carried on its aimed way": ("A4", "A5", "A6"),
    # Round the Sun an aimed arc can run through the time of a recorded burn; a burn it needs instead is a corner of the arc (A5).
    "aimed arc in place of a burn": ("A4", "A5", "A6"),
    "circles while it waits": ("A2", "A6"),
    "beside the live station": ("A3",),
    "held on the live station": ("A3",),
}


def load_lines(lines):
    """The JSON objects of a file. A killed game can leave half a line at the end; anywhere else that is an error."""
    lines = [ln for ln in (raw.strip() for raw in lines) if ln]
    rows = []
    for i, ln in enumerate(lines):
        try:
            rows.append(json.loads(ln))
        except ValueError:
            if i != len(lines) - 1:
                raise ValueError("line %d is not JSON: %s" % (i + 1, ln[:80]))
    return rows


def join(files):
    """The rows of several sample files as one run: frame numbers go on, so no frame of one is taken for one of another."""
    rows, first = [], 0
    for own in files:
        most = 0
        for r in own:
            if "n" in r:
                most = max(most, r["n"])
                r = dict(r, n=r["n"] + first)
            rows.append(r)
        first += most + 1
    return rows


def recorded_id(row_id):
    """The recording behind the row of a further ship (ShipRowId)."""
    return row_id.split("#ship")[0]


def _ship_number(row_id):
    m = re.search(r"#ship(\d+)$", row_id)
    return int(m.group(1)) if m else 0


COMES_OVER = "comes over to the live station, and which way that is turned is not known"
FAR_POINTS = "beside the line between two recorded points too far apart to say how it bends"
WIDE_BEND = "on a wide bend of the game's own rule that the recorded speeds do not bear out"


class _Bodies(object):
    def __init__(self, samples):
        self.radius = {r["name"]: r["radius"] for r in samples if r.get("k") == "body"}
        self.air = {r["name"]: r.get("air") or 0.0 for r in samples if r.get("k") == "body"}
        self.pull = {r["name"]: (r["mu"], 2.0 * math.pi / r["day"] if r["day"] else 0.0) for r in samples if r.get("k") == "body" and r.get("mu")}

    def place(self, row, prefix=""):
        """Metres from the body's centre, turning with it; None without a place."""
        body = row.get(prefix + "body")
        if body not in self.radius or row.get(prefix + "lat") is None:
            return None
        la, lo = math.radians(row[prefix + "lat"]), math.radians(row[prefix + "lon"])
        r = self.radius[body] + row[prefix + "alt"]
        return (r * math.cos(la) * math.cos(lo), r * math.cos(la) * math.sin(lo), r * math.sin(la))


    def changes(self, rows, prefix=""):
        """How the speed of a ship changes besides gravity, from its first way on: m/s along, across and out of its first way, in axes that
        do not turn. Two flights of one burn give the same numbers wherever they are, but for the second answer: how much of
        a change the rounding of the places alone can be, in m/s. (None, 0) for fewer than two ways."""
        body, ways = rows[0][prefix + "body"], _ways([r["ut"] for r in rows])
        if not ways or body not in self.pull:
            return None, 0.0
        mu, turn = self.pull[body]
        at, fell, falls, before = [], (0.0, 0.0, 0.0), (0.0, 0.0, 0.0), None
        for r in rows:
            t = r[prefix + "ut"] - rows[0][prefix + "ut"]
            (a, b, c), cos, sin = self.place(r, prefix), math.cos(turn * t), math.sin(turn * t)
            p = (a * cos - b * sin, a * sin + b * cos, c)
            now = (t, tuple(-mu * q / _size(p) ** 3 for q in p))
            if before is not None:             # how far and how fast gravity alone has taken it since the first sample
                dt = t - before[0]
                fell = tuple(f + v * dt + dt * dt * (2.0 * g + h) / 6.0 for f, v, g, h in zip(fell, falls, before[1], now[1]))
                falls = tuple(v + 0.5 * dt * (g + h) for v, g, h in zip(falls, before[1], now[1]))
            before = now
            at.append((t, p, tuple(q - f for q, f in zip(p, fell))))
        speeds = [tuple((q - p) / (at[j][0] - at[i][0]) for p, q in zip(at[i][2], at[j][2])) for i, j in ways]
        (i, j), first = ways[0], speeds[0]
        along = tuple(q - p for p, q in zip(at[i][1], at[j][1]))
        out_of = _cross(at[i][1], along)
        if not _size(out_of):
            return None, 0.0
        axes = [tuple(p / _size(v) for p in v) for v in (along, _cross(out_of, along), out_of)]
        blur = ROUNDING * max(_size(p) for _, p, _ in at) / min(at[j][0] - at[i][0] for i, j in ways)
        return [tuple(_dot(axis, tuple(v - f for v, f in zip(speed, first))) for axis in axes) for speed in speeds], blur


def _ways(times):
    """The ways (from, to) the speeds of a burn are read over, the first one first; none where two do not fit one after the other.
    Every sample begins or ends one, and from each there is one a sample longer too: ways of one length alone would never hold the
    odd samples of a steady run to the even ones."""
    chord = min(CHORD_SECONDS, max(0.4, (times[-1] - times[0]) / 4.0))
    after = [next((j for j in range(i + 1, len(times)) if times[j] - t >= chord), None) for i, t in enumerate(times)]
    if after[0] is None or after[after[0]] is None:
        return []
    before = [next((i for i in range(j - 1, -1, -1) if t - times[i] >= chord), None) for j, t in enumerate(times)]
    ways = {(i, k) for i, j in enumerate(after) if j is not None for k in (j, j + 1) if k < len(times)}
    ways |= {(k, j) for j, i in enumerate(before) if i is not None for k in (i, i - 1) if k >= 0}
    return sorted(ways)


def _dot(a, b):
    return sum(p * q for p, q in zip(a, b))


def _cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def _size(v):
    return math.sqrt(sum(c * c for c in v))


def _apart(a, b):
    return math.sqrt(sum((p - q) ** 2 for p, q in zip(a, b)))


def _less(a, b):
    return tuple(p - q for p, q in zip(a, b))


def _one_burn(a, b):
    """Two samples one after the other of one flown stretch, on a clock that runs as the recording's."""
    return all(r.get("rsrc") == "points" and r["body"] == r["rbody"] and r.get("rlat") is not None for r in (a, b)) and a["body"] == b["body"] \
        and b["ut"] - a["ut"] <= 120.0 and abs((b["ut"] - a["ut"]) - (b["rut"] - a["rut"])) <= 0.05


class _ShipReport(object):
    """One ship in one launch, or in the replay."""

    def __init__(self, flight, mode, cycle, launch, head, name, stage):
        self.flight, self.mode, self.cycle, self.launch = flight, mode, cycle, launch
        self.head, self.name, self.stage = head, name, stage
        self.good, self.worst = 0, None        # worst: (share of its limit, metres, limit, ut) of a good sample
        self.said = collections.OrderedDict()   # (verdict, what, why) -> [times, worst, limit, unit, ut, rut]

    def say(self, verdict, what, why="", value=None, limit=None, unit="m", ut=None, rut=None):
        had = self.said.get((verdict, what, why))
        if had is None:
            self.said[(verdict, what, why)] = [1, value, limit, unit, ut, rut]
            return
        had[0] += 1
        if value is not None and (had[1] is None or value > had[1]):
            had[1:] = [value, limit, unit, ut, rut]

    @property
    def verdict(self):
        return max([OK if self.good else NOT_MEASURED] + [v for v, _, _ in self.said], key=_WORSE.get)

    def as_dict(self):
        return {
            "mode": self.mode, "flight": self.flight, "cycle": self.cycle, "launch": self.launch, "ship": self.head, "shipName": self.name,
            "droppedStage": self.stage, "verdict": self.verdict, "goodSamples": self.good,
            "worstGood": self.worst and dict(zip(("meters", "limit", "ut"), self.worst[1:])),
            "said": [dict(zip(("verdict", "what", "why", "times", "worst", "limit", "unit", "ut", "recordedUT"), k + tuple(v)))
                     for k, v in sorted(self.said.items(), key=lambda kv: -_WORSE[kv[0][0]])],
        }


class _Comparison(object):
    def __init__(self, samples, expected, log_lines):
        self.samples, self.expected, self.log_lines = samples, expected, log_lines
        self.bodies = _Bodies(samples)
        self.flights = [r for r in expected if r.get("k") == "flight"]
        self.mode = {r["fl"]: r["mode"] for r in self.flights}
        self.flight_of = {(r["n"], r["ut"]): r["fl"] for r in expected if r.get("k") == "at"}
        self.frames = {(r["n"], r["ut"]): r for r in samples if r.get("k") == "f"}
        self.uts = sorted(self.frames)
        self.of_flight = collections.defaultdict(list)
        for key in self.flight_of:
            self.of_flight[self.flight_of[key]].append(key)
        for keys in self.of_flight.values():
            keys.sort(key=lambda k: k[1])
        self.x = {}
        for r in expected:
            if r.get("k") == "x":
                self.x[(r["n"], r["ut"], r["id"], self._cycle(r))] = r
        self.rests = collections.defaultdict(dict)  # frame -> recording -> where its ship waits for its next recording or its last day
        for r in expected:
            if r.get("k") == "rest":
                self.rests[(r["n"], r["ut"])][r["id"]] = r
        self.g = collections.defaultdict(dict)     # frame -> (row id, cycle) -> sample
        for r in samples:
            if r.get("k") == "g" and r.get("why") != "gone" and (r["n"], r["ut"]) in self.flight_of:
                if not r.get("on"):
                    # Files before 2026-12-28 hold a place for a mesh that is off: where the scene was, not the ghost.
                    r = {k: v for k, v in r.items() if k not in ("lat", "lon", "alt", "org")}
                self.g[(r["n"], r["ut"])][(r["id"], self._cycle(r))] = r
        self.building = self._just_built(samples)
        self._checks()
        self.reports = collections.OrderedDict()
        self.whole = []                            # answers about the run, not one ship

    def _just_built(self, samples):
        """The first lines of ghosts whose mesh is not switched on yet: the game holds it back for a moment. Only where the ghost's next
        line comes within a second as the player sees it and says something of the mesh, on or why not; that line is judged itself."""
        warp = {(r["n"], r["ut"]): max(1.0, r.get("warp") or 1.0) for r in samples if r.get("k") == "f"}
        built, first = set(), {}
        for r in sorted((r for r in samples if r.get("k") == "g"), key=lambda r: (r["ut"], r["n"])):
            who = (r["id"], r.get("c"))
            before = first.pop(who, None)
            if before is not None and r.get("why") != "gone" and (r.get("on") or r.get("hid")) and r["ut"] - before[1] <= BLINK_SECONDS * warp.get(before, 1.0):
                built.add(before + who)
            if r.get("why") == "first" and not r.get("on") and not r.get("hid"):
                first[who] = (r["n"], r["ut"])
        return built

    def _cycle(self, row):
        replay = self.mode.get(self.flight_of.get((row["n"], row["ut"]))) == "replay"
        return None if replay else row.get("c")

    # ------------------------------------------------------------------ the calculated flight

    def _checks(self):
        said = [r for r in self.expected if "kind" in r]
        self.ships, self.ship_of = {}, {}
        for r in said:
            if r["kind"] == "ship":
                self.ships.setdefault(recorded_id(r["ship"]), r)
                for rec in r["recordings"]:
                    # A docked pair is flown by both of them: the first one keeps it.
                    self.ship_of.setdefault(recorded_id(rec), recorded_id(r["ship"]))
        self.launches = {(r["mission"], r["shipOfFlight"], r["cycle"]): r for r in said if r["kind"] == "launch"}
        self.findings = [r for r in said if r["kind"] == "finding"]
        self.events = [r for r in said if r["kind"] == "event"]
        self.verdicts = collections.defaultdict(set)
        for r in self.findings:
            self.verdicts[(r["mission"], r["launch"], r["ship"] and recorded_id(r["ship"]), r["check"])].add(r["verdict"])
        self.parts = [r for r in said if r["kind"] == "part"]

    def _passed(self, fl, launch, head, checks):
        """What the calculated flight says of the checks a planned difference needs: a fault, a pass, or nothing."""
        seen = set()
        for check in checks:
            own = self.verdicts.get((fl, launch, head, check))
            if own is None:
                # A dropped stage goes where the ship it fell from goes: any ship of the launch speaks for it.
                own = set().union(*[v for k, v in self.verdicts.items() if k[0] == fl and k[1] == launch and k[3] == check] or [set()])
            if "Fault" in own:
                return FAULT, check
            seen |= own
        return (OK, "") if seen & {"Ok", "Accepted"} else (NOT_MEASURED, "/".join(checks))

    def _report(self, fl, row_id, cycle):
        rec = recorded_id(row_id)
        head = self.ship_of.get(rec, rec)
        key = (fl, cycle, _ship_number(row_id), head)
        if key not in self.reports:
            launch = self.launches.get((fl, _ship_number(row_id), cycle))
            ship = self.ships.get(head, {})
            self.reports[key] = _ShipReport(fl, self.mode[fl], cycle, launch and launch["launch"], head, ship.get("shipName", rec[:8]), ship.get("droppedStage", False))
        return self.reports[key]

    # ------------------------------------------------------------------ one ghost in one frame

    def _warp(self, key):
        return max(1.0, self._frame(key).get("warp") or 1.0)

    def _frame(self, key):
        # The frame before a change is written without a line of its own.
        if key in self.frames:
            return self.frames[key]
        i = bisect.bisect_left(self.uts, key)
        near = [k for k in self.uts[max(0, i - 1):i + 1]]
        return self.frames[min(near, key=lambda k: abs(k[1] - key[1]))] if near else {}

    def _shown(self, g, frame, x=None, key=None):
        """OK when the mesh is drawn, FAULT when nothing says why not, NOT_MEASURED with the reason otherwise."""
        if g is not None and g.get("on") and g.get("rend", 1) != 0 and g.get("parts", 1) != 0:
            return OK, ""
        if (frame.get("warp") or 1.0) > MESH_WARP and not frame.get("map"):
            return NOT_MEASURED, "warp above 50x hides the mesh"
        if g is not None and g.get("hid") == "far":
            away = self._away(g, frame, x, key)
            if away == "near":
                return FAULT, "hidden as too far away, and it is not"
            return NOT_MEASURED, "no watch was running" if away == "alone" else "too far away to be drawn"
        if g is not None and (g["n"], g["ut"], g["id"], g.get("c")) in self.building:
            return NOT_MEASURED, JUST_BUILT
        return FAULT, "no ghost" if g is None else "its mesh is off" + (" (%s)" % g["hid"] if g.get("hid") else "")

    def _away(self, g, frame, x, key):
        """``near`` when a ghost hidden as too far away is the watched one, or should stand inside the range of a mesh from where the
        scene is; ``alone`` when nothing says where that is and nothing is watched; else ``far``."""
        watching = frame.get("watch") is not None          # near or far: the game writes the watched ghost only while one is watched
        if watching and g["id"] == frame["watch"] and (g.get("c") in (None, -1) or g["c"] == frame.get("wc")):
            return "near"
        at = x and self.bodies.place(x)
        if at is not None and frame.get("sbody") is not None:
            return "near" if frame["sbody"] == x["body"] and _apart(at, self.bodies.place(frame, "s")) <= MESH_RANGE - PLACE_METERS else "far"
        # A file that does not say where the scene is: it is where the watched ship is.
        if watching and at is not None and key is not None:
            for (rid, _), other in self.g.get(key, {}).items():
                there = self.bodies.place(other)
                if rid == frame["watch"] and there is not None and other["body"] == x["body"] and _apart(at, there) <= MESH_RANGE - PLACE_METERS:
                    return "near"
        return "far" if watching else "alone"

    def _speeds(self):
        """Metres a second of the expected place over the ground, from the frames beside it: (the slower side, the faster one).
        Across a joint of two pieces that lie apart the one side is no speed at all."""
        runs = collections.defaultdict(list)
        for (n, ut, rid, c), x in self.x.items():
            at = self.bodies.place(x)
            if at is not None:
                runs[(self.flight_of.get((n, ut)), rid, c)].append((ut, x["body"], at, x))
        self.speed_at, self.beside, self.sides, self.apart, self.burn_of = {}, {}, {}, {}, {}
        for (fl, rid, c), run in runs.items():
            run.sort(key=lambda r: r[0])       # two frames can have one time
            burn = []
            for ut, body, at, x in run:
                if not (burn and _one_burn(burn[-1], x)):
                    burn = []
                burn.append(x)
                self.burn_of[(fl, rid, c, ut)] = burn
            for i, (ut, body, at, _) in enumerate(run):
                self.beside[(fl, rid, c, ut)] = [r[3] for r in run[max(0, i - 1):i] + run[i + 1:i + 2]]
                self.sides[(fl, rid, c, ut)] = [[r[3] for r in run[max(0, i - 2):i]][::-1], [r[3] for r in run[i + 1:i + 3]]]
                # The nearest one on each side that is far enough in time to measure a way: where a ghost appears, the run writes two
                # frames one tick apart.
                far = (next((r[3] for r in side if abs(r[0] - ut) >= 0.2), None) for side in (reversed(run[max(0, i - 6):i]), run[i + 1:i + 7]))
                self.apart[(fl, rid, c, ut)] = [r for r in far if r is not None]
                sides = [_apart(at, run[j][2]) / abs(run[j][0] - ut) for j in (i - 1, i + 1) if 0 <= j < len(run) and run[j][1] == body and run[j][0] != ut]
                self.speed_at[(fl, rid, c, ut)] = (min(sides), max(sides)) if sides else (0.0, 0.0)

    def _ground_events(self, fl, head):
        if (fl, head) not in self._ground:
            self._ground[(fl, head)] = sorted({e["recordedUT"] for e in self.events if e["event"] in ("Liftoff", "Landing")
                                               and e["ship"] and recorded_id(e["ship"]) == head})
        return self._ground[(fl, head)]

    @staticmethod
    def _bend(x):
        """How far a way may lie beside the straight line between its two recorded points: what a verdict may rest on, and what is
        only possible. The game draws that line, or bends it in a burn or a coast. An expectation file that has the bent place
        too (``bend``) leaves none of it open; without it a bend of a few tens of metres is allowed, and a larger one proves nothing."""
        most = 0.0 if x.get("bend") is not None else x.get("rtol") or 0.0
        return (most if most <= BEND_METERS else 0.0), most

    def _held_to(self, x, prefix=""):
        """The recorded place a ship is held to: where the game's rule for the two points bends the way to, and nowhere else, if
        that is no further from the straight line than the recorded speeds allow; else on that line. The rule is the game's own
        (``CoastArc``), so a fault in it is in both places; ``_wide`` says what such a place is worth."""
        line, bent = self.bodies.place(x, prefix), self.bodies.place(x, "a")
        if bent is None or line is None or x["abody"] != x[prefix + "body"] or _apart(bent, line) > (x.get("rtol") or 0.0) + 1.0:
            return line
        return bent

    def _wide(self, x, prefix=""):
        """How far a bend goes that is too wide to be trusted to the game's own rule, or None. A bend is trusted at any width when
        it leaves the one point and reaches the other at the speeds recorded there (``bendoff`` within ``bendtol``, m/s), and
        speeds that are just allowed would not move its middle by more than the ceiling (``bendopen``, m)."""
        if not (x.get("bend") or 0.0) > BEND_METERS:
            return None
        off, allowed, left = x.get("bendoff"), x.get("bendtol"), x.get("bendopen")
        if None not in (off, allowed, left) and off <= allowed and left <= BEND_METERS:
            return None
        return x["bend"] if self._held_to(x, prefix) != self.bodies.place(x, prefix) else None

    def _limit(self, rep, g, x, speed):
        """How far off a ghost may stand, each part of it for a cause: a few metres; the float grid; and for a replay, which is held
        to the recorded points and orbits themselves, what those do not say between two points of a ship that moves, and what is
        left of the way the game leads a ship from its last point onto the orbit predicted from there. Then how much further it
        may be without a proof that it is wrong."""
        limit = PLACE_METERS + (g.get("org") or 0.0) * 2.0 ** -22
        if rep.mode != "replay":
            return limit, limit
        limit += x.get("ease") or 0.0
        sure, most = self._bend(x) if speed[1] >= STANDS_SPEED else (0.0, 0.0)
        return limit + sure, limit + most

    def _place(self, rep, key, g, x, warp):
        at, there = self.bodies.place(g), self.bodies.place(x)
        fl, ut = self.flight_of[key], key[1]
        tick = TICK_SECONDS * warp
        joint = x.get("j") is not None and x["j"] <= max(0.002, tick)
        if at is None or there is None:
            rep.say(NOTE if joint else NOT_MEASURED, "drawn where the calculated flight has no place for it" if there is None else "drawn, but over no body",
                    x.get("no") or "", ut=ut, rut=x["rut"])
            return False
        own = x.get("own") or x["body"]
        if g["body"] != own or g["body"] != x["body"]:
            # On the edge of a space itself one tick decides whose it is.
            if joint or self._at_an_edge(key, x, own, g["body"], tick):
                rep.say(NOTE, "on a joint of the recording", ut=ut, rut=x["rut"])
            else:
                rep.say(FAULT, "at the wrong body", "%s, not %s" % (g["body"], own), ut=ut, rut=x["rut"])
            return False
        ground = any(abs(x["rut"] - e) <= 2.0 for e in self._ground_events(fl, rep.head))
        speed = self.speed_at.get((fl, x["id"], self._cycle(x), ut), (0.0, 0.0))
        if rep.mode == "replay":
            there = self._held_to(x)
        limit, unproven = self._limit(rep, g, x, speed)
        off = _apart(at, there)
        still = x.get("circ") or x.get("held") or x.get("beside")
        if not still and abs(g["rut"] - x["rut"]) > max(TIME_SECONDS, 2.0 * tick) and not joint:
            rep.say(FAULT, "shows another recorded time", "", abs(g["rut"] - x["rut"]), max(TIME_SECONDS, 2.0 * tick), "s", ut, x["rut"])
            return False
        read = x.get("beside") and g.get("nearPid") == x["beside"] and g.get("nearM") is not None
        # Outside the game only the distance to the station is known, not which way the station is turned. A ship that still comes
        # over is drawn at ``over`` metres from the station by its own path plus ``side`` metres the way the station is turned: with
        # that not known it is anywhere from the one less the other to both together.
        side = x.get("side", x.get("gap") or 0.0) if x.get("beside") else 0.0
        over = x.get("over") or 0.0 if side else 0.0
        coming = over > 0.0
        if read:
            wrong = abs(g["nearM"] - x["gap"])
            if wrong > DOCK_GAP_METERS and not (coming and abs(over - side) - DOCK_GAP_METERS <= g["nearM"] <= over + side + DOCK_GAP_METERS):
                rep.say(FAULT, "stands off the live station", "", wrong, DOCK_GAP_METERS, "m", ut, x["rut"])
                return False
            if wrong > DOCK_GAP_METERS:
                rep.say(NOT_MEASURED, COMES_OVER, "", wrong, DOCK_GAP_METERS, "m", ut, x["rut"])
                return False
            limit += 2.0 * side
        elif coming and limit < off <= limit + 2.0 * side:
            rep.say(NOT_MEASURED, COMES_OVER, "", off, limit, "m", ut, x["rut"])
            return False
        if off > limit:
            # A ghost is first put onto the joint itself, up to a tick of its way from where the frame has it.
            if joint and (off <= limit + speed[0] * tick or self._on_a_piece(key, x, at, speed[0], limit)):
                rep.say(NOTE, "on a joint of the recording", ut=ut, rut=x["rut"])
            elif off <= unproven:
                rep.say(NOT_MEASURED, FAR_POINTS, "", off, limit, "m", ut, x["rut"])
            else:
                rep.say(FAULT, "stands off its place" + (" at the ground" if ground else ""), "", off, limit, "m", ut, x["rut"])
            return False
        if x.get("beside") and not read:
            rep.say(NOT_MEASURED, "beside the live station, and how far from it was not read", "", ut=ut, rut=x["rut"])
            return False
        if rep.mode == "replay" and self._wide(x) is not None:
            rep.say(NOT_MEASURED, WIDE_BEND, "", self._wide(x), BEND_METERS, "m", ut, x["rut"])
            return False
        if rep.mode == "replay" and x.get("rsrc") == "product":
            rep.say(NOTE, "its recorded place is the product's own answer, not read from the recording", ut=ut, rut=x["rut"])
        if rep.worst is None or off / limit > rep.worst[0]:
            rep.worst = (off / limit, off, limit, ut)
        return self._beside_recording(rep, fl, x, there, PLACE_METERS, ground, ut)

    def _at_an_edge(self, key, x, own, drawn, tick):
        """The calculated flight has the ship over the other body within a tick of this moment."""
        return any(abs(o["ut"] - key[1]) <= 2.0 * tick + 0.1 and (o.get("own") or o["body"]) == drawn != own for o in self.beside.get(self._run_key(key, x), ()))

    def _run_key(self, key, x):
        return self.flight_of[key], x["id"], self._cycle(x), key[1]

    def _on_a_piece(self, key, x, at, speed, limit):
        """On a joint a tick decides which of two recorded pieces is read: the ghost is on the one before it or the one after."""
        for side in self.sides.get(self._run_key(key, x), ()):
            side = [o for o in side if o["body"] == x["body"] and abs(o["ut"] - key[1]) <= BLINK_SECONDS]
            if not side:
                continue
            near, dt = self.bodies.place(side[0]), key[1] - side[0]["ut"]
            if len(side) == 2 and side[1]["ut"] != side[0]["ut"]:
                far, over = self.bodies.place(side[1]), side[0]["ut"] - side[1]["ut"]
                there = tuple(p + (p - q) / over * dt for p, q in zip(near, far))
                if _apart(at, there) <= limit + TURN_METERS * dt * dt:
                    return True
            elif _apart(at, near) <= limit + 1.5 * speed * abs(dt):
                return True
        return False

    def _jumps(self):
        """The sampler writes both frames of a jump. The calculated flight has to make the same step, or the ghost made it alone."""
        last = {}
        for r in sorted((r for r in self.samples if r.get("k") == "g" and (r["n"], r["ut"]) in self.flight_of), key=lambda r: (r["ut"], r["n"])):
            key, who = (r["n"], r["ut"]), (r["id"], self._cycle(r))
            before, last[who] = last.get(who), r
            if r.get("why") != "jump" or before is None or not r.get("on") or not before.get("on") or before.get("body") != r.get("body"):
                continue
            fl = self.flight_of[key]
            x, y = (self.x.get((k["n"], k["ut"]) + who) for k in (before, r))
            if x is None or y is None or x.get("lat") is None or y.get("lat") is None or x["body"] != y["body"] or r["ut"] - before["ut"] > BLINK_SECONDS * self._warp(key):
                continue
            tick = max(0.002, TICK_SECONDS * self._warp(key))
            if any(o.get("j") is not None and o["j"] <= tick for o in (x, y)):
                continue       # which of two pieces is read there is for the place to say
            went = _less(self.bodies.place(r), self.bodies.place(before))
            # A place is as fine as the game's numbers are that far from the scene.
            limit, unproven = JUMP_METERS / 2.0 + ((before.get("org") or 0.0) + (r.get("org") or 0.0)) * 2.0 ** -22, 0.0
            if self.mode[fl] == "replay":
                alone = _apart(went, _less(self._held_to(y), self._held_to(x)))
                limit += sum((o.get("ease") or 0.0) + self._bend(o)[0] for o in (x, y))
                unproven = sum(self._bend(o)[1] - self._bend(o)[0] for o in (x, y))
            else:
                alone = _apart(went, _less(self.bodies.place(y), self.bodies.place(x)))
            if alone > limit:
                open_ = alone <= limit + unproven
                self._report(fl, who[0], who[1]).say(NOT_MEASURED if open_ else FAULT, FAR_POINTS if open_ else "jumps where the calculated flight does not",
                                                     "a jump" if open_ else "", alone, limit, "m", r["ut"], r["rut"])

    def _beside_recording(self, rep, fl, x, there, limit, ground, ut):
        """The calculated place against the recorded one: the same, or changed as the rules allow."""
        if rep.mode == "replay":
            return True
        flown = self._held_to(x, "r")
        kind, amount, unit = None, None, "m"
        if x.get("beside"):
            kind = "held on the live station" if x.get("held") else "beside the live station"
        elif x.get("circ"):
            kind = "circles while it waits"
        elif flown is None:
            rep.say(NOTE, "the recording has no place then", x.get("rsrc") or "", ut=ut, rut=x["rut"])
            return True
        else:
            sure, most = self._bend(x)
            near = limit + sure + (x.get("ease") or 0.0)
            if x["body"] == x["rbody"] and self._wide(x, "r") is not None:
                rep.say(NOT_MEASURED, WIDE_BEND, "the calculated flight against the recording", self._wide(x, "r"), BEND_METERS, "m", ut, x["rut"])
                return False
            if x["body"] == x["rbody"]:
                if _apart(there, flown) <= near:
                    return True
                r, higher = _size(there), abs(_size(there) - _size(flown))
                if higher <= near:
                    same = abs(math.radians(x["lat"] - x["rlat"])) * r <= near
                    kind = "turned with its body" if same else "turned way"
                    amount, unit = math.degrees(math.acos(max(-1.0, min(1.0, sum(p * q for p, q in zip(there, flown)) / (r * _size(flown)))))), "degrees"
                elif higher <= near - sure + most:
                    rep.say(NOT_MEASURED, FAR_POINTS, "the calculated flight against the recording", higher, near, "m", ut, x["rut"])
                    return False
            if x.get("j") is not None and x["j"] <= 0.002:
                rep.say(NOTE, "on a joint of the recording", ut=ut, rut=x["rut"])
                return True
            if ground:
                rep.say(FAULT, "the calculated flight leaves the recorded ground", "", _apart(there, flown) if x["body"] == x["rbody"] else None, near, "m", ut, x["rut"])
                return False
            if kind is None:
                kind = self._carried(fl, x) if x.get("rsrc") == "points" else None
                if kind is None and x.get("rsrc") in ("points", "ground"):
                    rep.say(FAULT, "a flown stretch has another shape than recorded", "", _apart(there, flown) if x["body"] == x["rbody"] else None, near, "m", ut, x["rut"])
                    return False
                kind = kind or "aimed arc"
        verdict, check = self._passed(fl, rep.launch, rep.head, NEEDS[kind])
        if verdict == OK:
            rep.say(PLANNED, kind, "", amount, None, unit, ut, x["rut"])
        elif verdict == FAULT:
            rep.say(FAULT, kind + ", not as planned", "the calculated check %s failed" % check, amount, None, unit, ut, x["rut"])
        else:
            rep.say(NOT_MEASURED, kind + ", with no answer of the calculated check", check, amount, None, unit, ut, x["rut"])
        return verdict == OK

    def _carried(self, fl, x):
        """What became of a flown stretch out of the air: its shape kept, an aimed arc in its place, or None. The change of its speed
        says it; where a stretch is too short for that, the length of its way does."""
        if x["body"] != x["rbody"] or min(x["alt"], x["ralt"]) <= max(self.bodies.air.get(x["body"], 0.0), 10000.0):
            return None
        burn = self.burn_of.get((fl, x["id"], self._cycle(x), x["ut"])) or [x]
        key = (fl, x["id"], self._cycle(x), burn[0]["ut"])
        if key not in self._burns:
            self._burns[key] = self._shape(burn)
        if self._burns[key] is not None:
            return self._burns[key] or None
        for other in self.apart.get((fl, x["id"], self._cycle(x), x["ut"]), ()):
            if other.get("rsrc") != "points" or other["body"] != x["body"] or other["rbody"] != x["rbody"] or abs(other["ut"] - x["ut"]) > 120.0:
                continue
            if abs(abs(other["ut"] - x["ut"]) - abs(other["rut"] - x["rut"])) > 0.05:
                continue
            way, flown = (_apart(self.bodies.place(x, p), self.bodies.place(other, p)) for p in ("", "r"))
            if abs(way - flown) <= SHAPE_SHARE * flown + 1.0:
                return "burn carried on its aimed way"
        return None

    def _shape(self, burn):
        """The kind of a whole stretch by its change of speed; "" for neither, None where it cannot be told."""
        (here, blur), (flown, blurred) = self.bodies.changes(burn), self.bodies.changes(burn, "r")
        if here is None or flown is None:
            return None
        burnt = max(map(_size, flown))
        if max(map(_size, here)) <= FREE_SPEED + blur < burnt:
            return "aimed arc in place of a burn"
        return "burn carried on its aimed way" if max(map(_apart, here, flown)) <= SHAPE_SHARE * burnt + SHAPE_SPEED + blur + blurred else ""

    # ------------------------------------------------------------------ the run of frames

    def _go(self):
        self._ground, self._starts, self._burns = {}, {}, {}
        self._speeds()
        good = collections.defaultdict(list)       # (fl, row id, cycle) -> (ut, sample, x)
        for r in self.flights:
            if r.get("refusal"):
                self.whole.append((NOT_MEASURED, "no calculated flight", r["refusal"]))
        for (n, ut, rid, c), x in sorted(self.x.items(), key=lambda kv: (kv[0][1], kv[0][2])):
            key = (n, ut)
            fl = self.flight_of.get(key)
            if fl is None:
                continue
            rep = self._report(fl, rid, c)
            g = self.g.get(key, {}).get((rid, c))
            frame = self._frame(key)
            if g is None or self._shown(g, frame)[0] != OK:
                continue
            if self._place(rep, key, g, x, self._warp(key)):
                rep.good += 1
                good[(fl, rid, c)].append((ut, g, x))
        for (fl, rid, c), run in good.items():
            self._speed(self._report(fl, rid, c), run)
        self._jumps()
        for fl in self.of_flight:
            self._visible(fl)
            self._watch(fl)
        self._silent()
        self._parts(good)
        self._enough(good)
        self._calculated()
        self._log()

    def _speed(self, rep, run):
        """Speed and direction, from frames beside each other: a wrong one can hide inside the limits of a place."""
        row, off = 0, 0.0
        for (ua, ga, xa), (ub, gb, xb) in zip(run, run[1:]):
            dt = ub - ua
            if not 0.2 <= dt <= 5.0 or ga["body"] != gb["body"] or xa["body"] != xb["body"]:
                row = 0
                continue
            went = _less(self.bodies.place(gb), self.bodies.place(ga))
            to, since = self.bodies.place(xb), self.bodies.place(xa)
            if rep.mode == "replay":
                to, since = self._held_to(xb), self._held_to(xa)
            should = _less(to, since)
            limit = max(SPEED_LEAST, SPEED_SHARE * _size(should) / dt) + 2.0 * max(ga.get("org") or 0.0, gb.get("org") or 0.0) * 2.0 ** -23 / dt
            if rep.mode == "replay":
                # Between two recorded points far apart the recording does not say it nearer than this.
                limit += sum((o.get("ease") or 0.0) + self._bend(o)[0] for o in (xa, xb)) / dt
            wrong = _apart(went, should) / dt
            # Two pieces of a recording can lie apart where they meet, and the game leads the ship from one onto the other over
            # some seconds: it moves differently then, but always nearer to its place.
            before, off = off, _apart(self.bodies.place(gb), to)
            row = row + 1 if wrong > limit and off >= before else 0
            if row >= SPEED_RUN:
                rep.say(FAULT, "moves at another speed or another way", "", wrong, limit, "m/s", ub, xb["rut"])

    def _visible(self, fl):
        """Every ship that has to be there is there, and nothing else is."""
        tracks = collections.defaultdict(list)     # report -> (ut, real, state, why, rut)
        frames = [k for k in self.of_flight[fl] if self.frames.get(k, {}).get("all")]
        wanted = collections.defaultdict(lambda: collections.defaultdict(list))
        for (n, ut, rid, c), x in self.x.items():
            if self.flight_of.get((n, ut)) == fl and (n, ut) in self.frames:
                wanted[(n, ut)][self._key(fl, rid, c)].append((rid, c, x))
        ended = {}                                 # ship -> its last expected places, the newest last, when nothing of it follows
        for key in frames:
            for ship, xs in wanted[key].items():
                ended[ship] = (ended.get(ship) or [])[-1:] + [(key, self.frames[key]["rt"], xs[0][2])]
            for rid in self.rests.get(key, {}):
                ended.pop(self._key(fl, rid, None), None)
        after = {}                                 # ship -> the first time it was seen past those
        for key in frames:
            for (rid, c) in self.g.get(key, {}):
                self._report(fl, rid, c)
        for key in frames:
            frame, drawn = self.frames[key], collections.defaultdict(list)
            for (rid, c), g in self.g.get(key, {}).items():
                drawn[self._key(fl, rid, c)].append(g)
            rests = {self._key(fl, rid, None): x for rid, x in self.rests.get(key, {}).items()}
            for ship in set(wanted[key]) | set(drawn) | set(rests):
                must = [w for w in wanted[key][ship] if w[2].get("lat") is not None]
                shows = [self._shown(g, frame, must[0][2] if must else None, key) for g in drawn[ship]] or [self._shown(None, frame)]
                best = min(shows, key=lambda s: _WORSE[s[0]])
                rut = wanted[key][ship][0][2]["rut"] if wanted[key][ship] else next((g["rut"] for g in drawn[ship]), None)
                if must:
                    state = ("missing", best[1]) if best[0] == FAULT else ("unseen", best[1]) if best[0] == NOT_MEASURED else ("there", "")
                    if best[1] == JUST_BUILT and tracks[ship] and tracks[ship][-1][2] == "missing":
                        state = tracks[ship][-1][2:4]       # it was gone before: the time until its mesh is on belongs to that
                elif wanted[key][ship]:
                    state = ("placeless" if best[0] == OK else "gone", "")
                else:
                    waits = best[0] == OK and self._waits_at_its_start(fl, drawn[ship])
                    # A rewatch that ends with the ship on the screen holds it too, and says so in the log only.
                    ends = frame.get("wc") == HOLDS_END or bool(frame.get("rewatch")) and self._stopped_at_its_end(key, frame, drawn[ship], ended.get(ship), after.setdefault(ship, key[1]))
                    held = best[0] == OK and ends and all(g["id"] == frame.get("watch") for g in drawn[ship] if g.get("on"))
                    rests_there = best[0] == OK and self._rests_between_recordings(key, drawn[ship])
                    absent = best[0] != OK and ship in rests and self._absent(drawn[ship], frame, rests[ship], key)
                    state = ("waits", "") if waits else ("held", "") if held else ("rests", "") if rests_there else absent if absent else ("extra", "") if best[0] == OK else ("gone", "")
                tracks[ship].append((key[1], frame["rt"], state[0], state[1], rut))
            for ship in tracks:
                if ship not in wanted[key] and ship not in drawn and ship not in rests:
                    tracks[ship].append((key[1], frame["rt"], "gone", "", None))
        # Every line of a ghost that was drawn, those between the regular frames and its last one too: a gap is as long as the time
        # between the last moment it was seen and the next one.
        seen = collections.defaultdict(list)
        for r in self.samples:
            if r.get("k") == "g" and self.flight_of.get((r["n"], r["ut"]), fl if r.get("why") == "gone" else None) == fl and r.get("on") and r.get("rend", 1) != 0 and r.get("parts", 1) != 0:
                cycle = None if self.mode[fl] == "replay" else r.get("c")
                seen[(fl, cycle, _ship_number(r["id"]), self.ship_of.get(recorded_id(r["id"]), recorded_id(r["id"])))].append((r["ut"], r["n"]))
        for ship, track in tracks.items():
            rep, i, there = self.reports[ship], 0, sorted(set(seen.get(ship, ())))
            while i < len(track):
                j = i
                while j + 1 < len(track) and track[j + 1][2] == track[i][2]:
                    j += 1
                state, seconds, real = track[i][2], track[j][0] - track[i][0], track[j][1] - track[i][1]
                if state == "missing":
                    first, last = track[i][:2], track[j][:2]
                    if i > 0 and track[i - 1][2] == "there":
                        first = self._last_seen(there, track[i - 1], track[i])
                    if j + 1 < len(track) and track[j + 1][2] == "there":
                        last = self._next_seen(there, track[j], track[j + 1])
                    seconds, real = last[0] - first[0], last[1] - first[1]
                if state == "unseen":
                    away = track[i][3] == "too far away to be drawn"
                    rep.say(NOT_MEASURED if away else NOTE, "stretches with no mesh to see", track[i][3], seconds, None, "s", track[i][0], track[i][4])
                elif state == "waits":
                    rep.say(NOTE, "stands at its start before the replay begins", "", seconds, LEAD_SECONDS, "s", track[i][0], track[i][4])
                elif state == "held":
                    rep.say(NOTE, "held at its end while it is watched", "", seconds, None, "s", track[i][0], track[i][4])
                elif state == "rests":
                    rep.say(NOTE, "drawn where it was left until its next recording begins or it leaves the world", "", seconds, None, "s", track[i][0], track[i][4])
                elif state == "placeless":
                    rep.say(NOT_MEASURED, "drawn where the calculated flight has no place for it", "", seconds, None, "s", track[i][0], track[i][4])
                elif state in ("missing", "extra"):
                    what = "not drawn" if state == "missing" else "drawn when nothing of it may be"
                    if seconds > BLINK_SECONDS + 0.001 and real >= EYE_SECONDS:
                        rep.say(FAULT, what, track[i][3], seconds, BLINK_SECONDS, "s", track[i][0], track[i][4])
                    elif state == "missing":
                        rep.say(NOTE, "a moment not drawn, too short to judge", track[i][3], seconds, BLINK_SECONDS, "s", track[i][0], track[i][4])
                    else:
                        rep.say(NOTE, "a moment longer drawn than it may be, too short to judge", "", seconds, BLINK_SECONDS, "s", track[i][0], track[i][4])
                i = j + 1

    def _last_seen(self, there, before, missing):
        i = bisect.bisect_left(there, (missing[0],)) - 1
        return (there[i][0], self._real(there[i], before, missing)) if i >= 0 and there[i][0] >= before[0] else before[:2]

    def _next_seen(self, there, missing, after):
        i = bisect.bisect_right(there, (missing[0], float("inf")))
        return (there[i][0], self._real(there[i], missing, after)) if i < len(there) and there[i][0] <= after[0] else after[:2]

    @staticmethod
    def _real(at, a, b):
        """The real time of a line that has no frame of its own, between two that have one."""
        return a[1] + (b[1] - a[1]) * ((at[0] - a[0]) / (b[0] - a[0]) if b[0] > a[0] else 0.0)

    def _rests_between_recordings(self, key, drawn):
        """Between two of its recordings, or until it leaves the world, a ship of a replay stands where the recording ended, or flies on
        along the orbit stored there."""
        for g in drawn:
            if not g.get("on"):
                continue
            x = self.rests.get(key, {}).get(g["id"])
            if x is None or g["body"] != x["body"]:
                return False
            if _apart(self.bodies.place(g), self.bodies.place(x)) > PLACE_METERS + (g.get("org") or 0.0) * 2.0 ** -22:
                return False
        return True

    def _stopped_at_its_end(self, key, frame, drawn, ended, since):
        """At the end of a rewatch the ship stands still for some seconds where its recording ended: no further on than it flew from
        its last expected place to the first moment it is seen past that."""
        if self.mode[self.flight_of[key]] != "replay" or not ended or key <= ended[-1][0] or frame["rt"] - ended[-1][1] > HOLD_SECONDS:
            return False
        (at, _, x), there = ended[-1], self.bodies.place(ended[-1][2])
        before = self.bodies.place(ended[0][2]) if ended[0][2]["body"] == x["body"] else None
        speed = _apart(there, before) / (at[1] - ended[0][0][1]) if there and before and at[1] > ended[0][0][1] else 0.0
        for g in drawn:
            if g.get("on"):
                place = self.bodies.place(g) if g.get("body") == x["body"] else None
                if there is None or place is None or _apart(place, there) > PLACE_METERS + 1.1 * speed * max(0.0, since - at[1]) + (g.get("org") or 0.0) * 2.0 ** -22:
                    return False
        return True

    def _absent(self, drawn, frame, rest, key):
        """A ship that is not drawn between two of its recordings: missing where the scene is near enough to see it."""
        g = next(iter(drawn), None)
        if (frame.get("warp") or 1.0) > MESH_WARP and not frame.get("map"):
            return "unseen", "warp above 50x hides the mesh"
        away = self._away(g or {"id": rest["id"]}, frame, rest, key)
        if away != "near":
            return "unseen", "no watch was running" if away == "alone" else "too far away to be drawn"
        if rest.get("real"):
            return "unseen", "the real ship may stand there"
        return "missing", "between two of its recordings"

    def _waits_at_its_start(self, fl, drawn):
        """A rewatch begins some seconds before the recording: the first ship stands where it will start."""
        if self.mode[fl] != "replay":
            return False
        if fl not in self._starts:
            rows = [x for (n, ut, _, _), x in self.x.items() if self.flight_of.get((n, ut)) == fl and x.get("lat") is not None]
            first = min(rows, key=lambda x: x["rut"]) if rows else None
            after = [x for x in rows if x["id"] == first["id"] and x["body"] == first["body"] and 0.0 < x["rut"] - first["rut"] <= 1.0] if first else []
            # The first calculated moment is a step into the climb already: allow what the ship flies in the step after it.
            flown = _apart(self.bodies.place(min(after, key=lambda x: x["rut"])), self.bodies.place(first)) if after else 0.0
            self._starts[fl] = (first, flown)
        first, flown = self._starts[fl]
        if first is None:
            return False
        for g in drawn:
            at = self.bodies.place(g)
            if g["id"] != first["id"] or at is None or g["body"] != first["body"] or not 0.0 <= first["rut"] - g["ut"] <= LEAD_SECONDS:
                return False
            if _apart(at, self.bodies.place(first)) > PLACE_METERS + self._bend(first)[0] + flown:
                return False
        return True

    def _key(self, fl, rid, c):
        rec = recorded_id(rid)
        self._report(fl, rid, c)
        return (fl, c, _ship_number(rid), self.ship_of.get(rec, rec))

    def _watch(self, fl):
        gone = None
        for key in self.of_flight[fl]:
            f = self.frames.get(key)
            if f is None:
                continue
            why = None
            if f.get("far") == "Following" and f.get("wc") != HOLDS_END:
                g = None
                if f.get("watch") is None:
                    why = "the watch is on no ship"
                else:
                    g = next((s for (rid, c), s in self.g.get(key, {}).items() if rid == f["watch"] and (c is None or c == f.get("wc"))), None)
                    if f.get("all") and self._shown(g, f, None, key)[0] == FAULT:
                        why = "the watched ship is not drawn"
                    elif f.get("cam") is not None and f["cam"] > CAMERA_METERS and not f.get("map") and f["warp"] <= MESH_WARP:
                        why = "the camera is far from the watched ship"
            if why is None or (gone and gone[0] != why):
                gone = None
            if why is not None:
                gone = gone or (why, key[1], f["rt"])
                if key[1] - gone[1] > BLINK_SECONDS and f["rt"] - gone[2] >= EYE_SECONDS:
                    self.whole.append((FAULT, why, "from UT %.1f in %s" % (gone[1], self.mode[fl])))
        for key in self.of_flight[fl]:
            f = self.frames.get(key)
            for (rid, c), g in self.g.get(key, {}).items():
                at = self.bodies.place(g)
                if f and f.get("map") and at and g.get("on") and g.get("iconM") is not None:
                    limit = PLACE_METERS + (g.get("org") or 0.0) * 2.0 ** -22 + self.speed_at.get((fl, rid, c, key[1]), (0.0, 0.0))[0] * TICK_SECONDS * self._warp(key)
                    if g["iconM"] > limit:
                        self._report(fl, rid, c).say(FAULT, "its map icon stands elsewhere than its mesh", "", g["iconM"], limit, "m", key[1], g["rut"])

    def _silent(self):
        """A recorded ship that was neither drawn nor expected while the frames showed the time it was recorded in: nothing says why
        it is not there, and without a line of its own nobody would miss it."""
        shown = collections.defaultdict(list)
        for (n, ut, rid, c), x in self.x.items():
            fl = self.flight_of.get((n, ut))
            if fl is not None:
                shown[(fl, c, _ship_number(rid))].append(x["rut"])
        for (fl, c, number), ruts in shown.items():
            ruts.sort()
            for head, ship in self.ships.items():
                if (fl, c, number, head) in self.reports or self.mode[fl] != "replay" and ship.get("mission", fl) != fl:
                    continue
                i, j = bisect.bisect_left(ruts, ship["recordedFrom"]), bisect.bisect_right(ruts, ship["recordedTo"])
                if j - i >= LEAST_SAMPLES and ruts[j - 1] - ruts[i] >= BLINK_SECONDS:
                    self._report(fl, head + ("#ship%d" % number if number else ""), c).say(
                        NOT_MEASURED, "never drawn, and the calculated flight does not have it", "", rut=ship["recordedFrom"])

    def _parts(self, good):
        """A ghost draws every part that is still on it, and a loop as many as the replay did at the same recorded time. How many are
        still on it is the game's own count, and that one is held to the recording: what it began with, less what its events drop
        or destroy. Each recording of a ship has to be counted: one of them says nothing of the next."""
        flown = collections.defaultdict(list)
        looped = collections.defaultdict(list)
        drawn, left = collections.defaultdict(list), collections.defaultdict(list)
        for key, ghosts in self.g.items():
            frame = self._frame(key)
            for (rid, c), g in ghosts.items():
                if g.get("parts") is None or self._shown(g, frame)[0] != OK:
                    continue
                fl, x = self.flight_of[key], self.x.get((key[0], key[1], rid, c), {})
                at = (key[1], frame.get("rt") or 0.0, g["rut"])
                if g.get("of"):
                    drawn[(fl, rid, c)].append(at + (g["parts"], g["of"]))
                    if x.get("rparts"):
                        left[(fl, rid, c)].append(at + (g["of"], x["rparts"]))
                into = flown[rid] if self.mode[fl] == "replay" else looped[(fl, rid, c)]
                into.append((g["rut"], g["parts"], key[1], frame.get("rt") or 0.0, self._warp(key)))
        for runs, what in ((drawn, "draws another number of parts than are on it"), (left, "has another number of parts than the recording leaves it")):
            for (fl, rid, c), run in runs.items():
                self._differs(self._report(fl, rid, c), run, what)
        for runs in list(flown.values()) + list(looped.values()):
            runs.sort()
        if looped and not flown:
            self.whole.append((NOTE, "no replay among the samples", "the parts drawn are held to the game's own count of those on the ship only"))
        for (fl, rid, c) in good:
            rep = self._report(fl, rid, c)
            if (fl, rid, c) in left or (fl, rid, c) not in drawn and (fl, rid, c) in looped and flown.get(recorded_id(rid)):
                continue
            if (fl, rid, c) in drawn:
                rep.say(NOT_MEASURED, "its parts were not held to the recording", "the expectation file does not count those of %s" % recorded_id(rid)[:8])
            else:
                rep.say(NOT_MEASURED, "its parts were not counted", recorded_id(rid)[:8])
        for (fl, rid, c), run in looped.items():
            rep, own = self._report(fl, rid, c), flown.get(recorded_id(rid))
            if not own:
                continue
            ruts, first = [o[0] for o in own], None
            for rut, parts, ut, real, warp in run:
                around = 1.5 + 2.0 * TICK_SECONDS * warp
                i, j = bisect.bisect_left(ruts, rut - around), bisect.bisect_right(ruts, rut + around)
                may = {o[1] for o in own[max(0, i - 1):j + 1]}
                if parts in may or len(may) > 1 and min(may) <= parts <= max(may):
                    first = None
                    continue
                first = first or (rut, real)
                if rut - first[0] > BLINK_SECONDS and abs(real - first[1]) >= EYE_SECONDS:
                    rep.say(FAULT, "draws another number of parts than the replay", "%d, not %s" % (parts, "/".join(map(str, sorted(may)))), rut - first[0], BLINK_SECONDS, "s", ut, rut)

    @staticmethod
    def _differs(rep, run, what):
        """One line for each time two counts differ for longer than a blink, from the last moment they agreed to the next one."""
        run.sort()
        i = 0
        while i < len(run):
            j = i
            while j + 1 < len(run) and (run[j + 1][3] != run[j + 1][4]) == (run[i][3] != run[i][4]):
                j += 1
            if run[i][3] != run[i][4]:
                a, b = run[max(0, i - 1)], run[min(len(run) - 1, j + 1)]
                worst = max(run[i:j + 1], key=lambda r: abs(r[3] - r[4]) / r[4])
                judged = b[0] - a[0] > BLINK_SECONDS + 0.001 and b[1] - a[1] >= EYE_SECONDS
                rep.say(FAULT if judged else NOTE, what, "%d of %d" % worst[3:5] if judged else "for a moment", b[0] - a[0], BLINK_SECONDS, "s", worst[0], worst[2])
            i = j + 1

    def _enough(self, good):
        """An ok needs something seen: of every recording, and on both sides of every event."""
        shown = collections.defaultdict(list)
        for (n, ut, rid, c), x in self.x.items():
            if x.get("lat") is not None and (n, ut) in self.flight_of:
                shown[(self.flight_of[(n, ut)], rid, c)].append(x["rut"])
        # A launch is only spoken for by another launch: that the replay was fine says nothing of a loop.
        elsewhere = {recorded_id(rid) for (fl, rid, _), run in good.items() if len(run) >= LEAST_SAMPLES and self.mode[fl] != "replay"}
        for (fl, rid, c), ruts in shown.items():
            if max(ruts) - min(ruts) >= BLINK_SECONDS and len(good.get((fl, rid, c), ())) < LEAST_SAMPLES:
                known = recorded_id(rid) in elsewhere
                self._report(fl, rid, c).say(NOTE if known else NOT_MEASURED, "a recording seen in another pass only" if known else
                                             "fewer than %d good samples of a recording" % LEAST_SAMPLES, recorded_id(rid)[:8],
                                             len(good.get((fl, rid, c), ())), LEAST_SAMPLES, "samples", rut=min(ruts))
        # A docked pair is one recording of both ships.
        seen, due = collections.defaultdict(list), collections.defaultdict(list)
        for (fl, rid, c), run in good.items():
            seen[(fl, recorded_id(rid), _ship_number(rid), c)] += [ut for ut, _, _ in run]
        for (n, ut, rid, c), x in self.x.items():
            if x.get("lat") is not None and (n, ut) in self.flight_of:
                due[(self.flight_of[(n, ut)], recorded_id(rid), _ship_number(rid), c)].append(ut)
        missed, whole = [], set()
        for (fl, c, number, head), rep in self.reports.items():
            of = [recorded_id(r) for r in self.ships.get(head, {}).get("recordings", [head])]
            uts, must = (sorted(ut for r in of for ut in some.get((fl, r, number, c), ())) for some in (seen, due))
            gap = max(((b - a, a) for a, b in zip(uts, uts[1:])), default=(0.0, None))
            if gap[0] > EVENT_SECONDS:
                rep.say(NOTE, "the longest stretch with no good sample", "", gap[0], None, "s", gap[1])
            frames = [k[1] for k in self.of_flight[fl]]
            own = list(self._events_of(fl, rep))
            for e in own:
                near = END_SECONDS if e.kind == "End" else EVENT_SECONDS
                last = max((ut for ut in uts if ut <= e[0]), default=None) if e.kind == "End" else None
                if last is not None and 1.0 < e[0] - last <= near:
                    rep.say(NOTE, "nobody watched its last seconds", "", e[0] - last, None, "s", last)
                ends = any(o.kind == "End" and abs(o[0] - e[1]) <= 0.2 for o in own)
                begun = next((la["launchUT"] for la in self.launches.values() if (la["mission"], la["launch"]) == (fl, rep.launch) and la["shipOfFlight"] == (number or 0)), None)
                sides = []
                for side, lo, hi in (("before", e[0] - near, e[0]), ("after", e[1], e[1] + EVENT_SECONDS)):
                    if side == "before" and e.kind == "Start" or side == "after" and ends or self._any(uts, lo, hi):
                        continue
                    # Not there on that side of it, as a ship is not before it is let go: seen to be so, not guessed.
                    inner = (lo, hi - 0.2) if side == "before" else (lo + 0.2, hi)
                    if self._any(frames, lo, hi) and not self._any(must, *inner):
                        continue
                    if side == "before" and begun is not None and rep.mode != "replay" and 0.0 <= e[0] - begun < WATCH_STARTS:
                        rep.say(NOTE, "nobody watched it begin: a watch starts after the launch", e.kind, e[0] - begun, None, "s", e[0])
                        continue
                    sides.append(side)
                key = (head, e.kind, round(e.rut, 1))
                if not sides and rep.mode != "replay":
                    whole.add(key)
                missed += [(rep, key, side, e) for side in sides]
        # The end of a ship left behind on the way, not that of the flight itself.
        final = max((e["recordedUT"] for e in self.events if e["event"] == "End"), default=0.0) - 1.0
        for rep, key, side, e in missed:
            what = e.kind + (" " + e.body if e.body else "")
            if e.kind in REPEATED and key in whole and not (e.kind == "End" and e.rut >= final):
                rep.say(NOTE, "seen in another pass only", what, ut=e[0])
            else:
                rep.say(NOT_MEASURED, "an event with no good sample %s it" % side, what, ut=e[0])

    class _Event(tuple):
        kind = body = rut = None

    def _events_of(self, fl, rep):
        """(first, last) live time of each event of a ship, those the frames never came to included."""
        said = set()
        for e in self.events:
            if not e["ship"] or recorded_id(e["ship"]) != rep.head or e["event"].startswith("Joint"):
                continue
            if rep.mode == "replay":
                first = last = e["recordedUT"]
            elif e["mission"] == fl and e["launch"] == rep.launch and e["liveUT"] is not None:
                first, last = e["liveUT"], e["lastLiveUT"] if e["lastLiveUT"] is not None else e["liveUT"]
            else:
                continue
            if (e["event"], round(first, 1)) in said:
                continue
            said.add((e["event"], round(first, 1)))
            out = self._Event((min(first, last), max(first, last)))
            out.kind, out.body, out.rut = e["event"], e["body"], e["recordedUT"]
            yield out

    @staticmethod
    def _any(uts, lo, hi):
        i = bisect.bisect_left(uts, lo - 0.05)
        return i < len(uts) and uts[i] <= hi + 0.05

    def _calculated(self):
        """A fault of the calculated flight is one of the game too, whatever the samples show."""
        flown = {(rep.flight, rep.launch) for rep in self.reports.values() if rep.mode != "replay"}
        for f in self.findings:
            if f["verdict"] != "Fault" or (f["mission"], f["launch"]) not in flown:
                continue
            what = "calculated check %s: %s" % (f["check"], f["what"])
            rep = next((r for r in self.reports.values() if f["ship"] and r.flight == f["mission"] and r.launch == f["launch"] and r.head == recorded_id(f["ship"])), None)
            if rep is not None:
                rep.say(FAULT, what, f["why"], f["value"], f["limit"], f["unit"], f["liveUT"], f["recordedUT"])
            else:
                self.whole.append((FAULT, what, "launch %d%s" % (f["launch"], ", " + f["shipName"] if f["shipName"] else "")))

    def _log(self):
        # A log can be larger than the memory: it is read once, line by line.
        begun, cut = collections.Counter(), []

        def lines():
            for line in self.log_lines or ():
                if line.startswith("[harness-artifact]"):
                    cut.append(line)
                elif "[Parsek][INFO][GhostSamples] sampling follow=" in line:
                    begun[line.split("sampling follow=", 1)[1].split()[0]] += 1
                yield line
        for what, line in parsek_log_errors(lines()):
            self.whole.append((FAULT, what, line))
        # The game says so in its log for every scene it samples in. Only calculated samples, which name no scene, need no log.
        metas = [r for r in self.samples if r.get("k") == "meta"]
        sampled = collections.Counter(r.get("follow") for r in metas)
        none_due = self.log_lines in ([], ()) and not any(r.get("scene") for r in metas)
        if self.log_lines is None:
            self.whole.append((NOT_MEASURED, "no log to read errors from", ""))
        elif cut:
            self.whole.append((NOT_MEASURED, "a part of the log is missing", ""))
        elif not none_due and (begun != sampled or not begun):
            self.whole.append((NOT_MEASURED, "the log is not that of these samples",
                               "it began to sample %d times, the samples %d times" % (sum(begun.values()), sum(sampled.values()))
                               if sum(begun.values()) != sum(sampled.values()) else "it followed another flight"))
        if any(r.get("k") == "full" for r in self.samples):
            self.whole.append((NOT_MEASURED, "the sample file was full before the end", ""))


_EXCEPTION = re.compile(r"^\[EXC ")
_HEADER = re.compile(r"^\[(?:LOG|WRN|ERR|EXC|AST) ")


def parsek_log_errors(lines):
    """(what, first line) for each different error of Parsek in a KSP.log: its own ERROR lines, and exceptions that went
    through its code. One that Unity caught before (``DebugLogHandler:LogException`` higher in the stack) is an error of what
    Parsek called, such as a stock wheel that is switched off, and never reached it."""
    said, held = collections.OrderedDict(), None
    for raw in lines:
        line = raw.rstrip()
        if _HEADER.match(line):
            held = None
            if "[Parsek][ERROR]" in line:
                said.setdefault(("an error of Parsek in the log", re.sub(r"[-0-9.]+", "#", line[24:])), line[:240])
            elif _EXCEPTION.match(line):
                held = line
        elif held and "DebugLogHandler:LogException" in line:
            held = None
        elif held and re.search(r"\bParsek\.", line):
            said.setdefault(("an exception of Parsek in the log", re.sub(r"[-0-9.]+", "#", held[24:]) + line), held[:160] + " | " + line.strip()[:120])
            held = None
    return [(what, line) for (what, _), line in said.items()]


def compare(samples, expected, log_lines=None):
    """The report: a verdict for the run and for each ship of each launch, with what speaks against it."""
    c = _Comparison(samples, expected, log_lines)
    c._go()
    ships = sorted(c.reports.values(), key=lambda r: (r.flight, r.launch or 0, r.stage, r.name))
    whole = [{"verdict": v, "what": w, "why": y} for v, w, y in collections.OrderedDict.fromkeys(c.whole)]
    # An unread log says nothing of the ships; it only keeps the run from being called ok.
    verdict = max([s.verdict for s in ships] + [w["verdict"] for w in whole] or [NOT_MEASURED], key=_WORSE.get) if ships else NOT_MEASURED
    launches = sorted({(r.flight, r.launch) for r in ships if r.mode != "replay"}, key=str)
    return {
        "verdict": verdict, "modes": sorted({r.mode for r in ships}), "launches": len(launches), "frames": len(c.frames),
        "whole": whole, "ships": [s.as_dict() for s in ships],
    }


def table(report, details=True):
    """The report for a reader."""
    out = ["VERDICT %s, %d frames, %s, launches %d" % (report["verdict"].upper(), report["frames"], " and ".join(report["modes"]), report["launches"])]
    for w in report["whole"]:
        out.append("  %-13s%s%s" % (w["verdict"], w["what"], ": " + w["why"] if w["why"] else ""))
    out.append("%-9s%-8s%-32s%-14s%8s  %s" % ("pass", "launch", "ship", "verdict", "samples", "farthest off its place, of the good ones"))
    for s in report["ships"]:
        far = s["worstGood"]
        out.append("%-9s%-8s%-32s%-14s%8d  %s" % (s["mode"], s["launch"] or "-", ("stage " if s["droppedStage"] else "") + "%s (%s) " % (s["shipName"][:16], s["ship"][:6]),
                                               s["verdict"], s["goodSamples"], "%.4g m of %.4g at UT %.1f" % (far["meters"], far["limit"], far["ut"]) if far else ""))
        for a in s["said"] if details else ():
            worst = "" if a["worst"] is None else " [worst %.6g %s%s]" % (a["worst"], a["unit"], "" if a["limit"] is None else ", limit %.4g" % a["limit"])
            when = "" if a["ut"] is None else " UT %.1f" % a["ut"]
            when += "" if a["recordedUT"] is None else " recorded %.1f" % a["recordedUT"]
            out.append("    %-13s%s%s, times %d%s%s" % (a["verdict"], a["what"], " (%s)" % a["why"] if a["why"] else "", a["times"], worst, when))
    return "\n".join(out) + "\n"
