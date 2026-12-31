"""Writes the lane that follows a mission in the game: its rewatch, then launches of its loop.

Pure library behind ``harness/tools/make_loop_lane.py``. The input is the event table of the calculated check (the rows
``LoopCheckReport.WriteJson`` writes: stage A of docs/dev/plans/plan-career-loop-check.md, or the expectation file of a run).
An event of a ship gets a stop at 1x around it, at its own time in each pass: a launch of a loop waits and leaves out laps, so
its events do not come at the recorded distances. ``PLANS`` says which events each pass stops for, and which coasts it jumps over
instead of warping: above 50x the flight view hides ghosts, so a fast coast shows nothing the comparison could read.

What the shape rests on (all from the code of the seam and the far watch):
  - the ghost of a launch exists only from liftoff on, so the watch starts 2 s after it;
  - no jump is allowed while a watch runs, so it is stopped before every jump and started again a few seconds after it; a rewatch
    cannot jump at all;
  - when the watched flight ends the watch holds for 3 s of game time (GhostPlayback.OverlapExplosionHoldSeconds), whether another
    launch or another ship is under way or not, so a launch is left inside that time: later the stop is refused, or the watch is
    on another copy. A rewatch leaves by itself at its end, so the lane waits across it and asks for no stop;
  - the ship watched limits the warp and is the only one certain to be close enough to be drawn, so the lane presses the
    Watch button of another ship when the next events are that one's.
"""

import collections
import re

import hlib
import watchlane

BEFORE, AFTER = 5.0, 5.0          # 1x on each side of an event, inside ghostcompare.EVENT_SECONDS
JOIN_SECONDS = 15.0               # a shorter coast than this between two stops is flown at 1x too
# The last seconds of a pass are flown at 1x: a rewatch wants 3 s at 1x and then counts 5 down to its end.
LAST = 8.0
# How long after its end a launch is left: the middle of the 3 s the watch holds. A wait comes back 0.2 s early and the stop is read 0.1 to
# 0.4 s after that (CLG-1, CLG-3, CLG-4).
WATCH_OVER = 1.5
# The last picture of a rewatch is taken before this, and then one wait goes across the end. Its clock is that of the Space Center after the
# return, which is past any recording, so a second wait would be refused. A rewatch whose ship is destroyed leaves 10 s after the end: the
# 5 s its watch holds, then the 5 s it counts down (MRW-9).
REWATCH_ENDS, REWATCH_OVER, REWATCH_LEAVES = 1.5, 20.0, 420
SEEN_AFTER = 3.0                  # a landing or a dock stays in view this long after it, so a ship is not left earlier
TENTH = 0.1                       # waits are written in tenths of a second: what is shorter than one is no wait of its own
SHOT_ROOM = 2.0                   # a picture in the last window of a pass is taken this long before it is over
LEAVE_BEFORE = 3.0                # a ship that ends while others fly on is left this long before
RATES = (5, 10, 50, 100, 1000, 10000, 100000)
SHORT_SHIP = 120.0                # a part put down beside a kerbal is seen from him, not watched itself
LONGEST_CHUNK, CHUNKED_UP_TO = 24000.0, 200000.0   # a coast low over a body may be held to 50x or 100x
LONGEST_COAST = 4.0e7             # and one at 100000x takes 400 s for this much, of the 540 s a step has (66.3 million s were too many)
SLOW_CHUNK = 180.0                # and one at 1x has to end inside the most a step may take
STEP_CAP = 540
SHOTS = 8
LEAD = 1.0                        # a watch starts this long before the stop; its first frame draws the ghosts already
# The ship the scene is at is put down anew after a jump, and after a watch: on its legs it still moves at 1 to 2 m/s for a moment,
# and a far watch does not start above 0.3 m/s (unsafe:NOT_WHILE_MOVING_OVER_SURFACE, first flights of CLG-2 and CLG-3).
SETTLE = 5.0
SEEN_UP_TO = 50                   # the fastest warp that still draws them (ghostcompare.MESH_WARP)
JUMP_FROM = 25.0                  # shorter than this a jump gains nothing
AGAIN = 60.0                      # a watch that goes on over the next launch of its ship starts this long before it
STANDS = 10.0                     # a ship that waits longer than recorded stands about this long before its next event
MIDDLE_FROM, MIDDLE = 3000.0, 5.0 # a coast that is jumped over is looked at once in its middle, when it is this long
FLOWN = ("Liftoff", "Landing", "Into", "OutOf", "Dock", "Undock", "BurnStart", "BurnEnd", "End")

# What a pass costs besides its waits, and a coast besides its length at its rate: read off the two flights of CLG-1, and the
# jump with the watch stopped before it and started after it off FFL-125.
BOOT, LOAD, REWATCH_IN, REWATCH_OUT, TO_LAUNCH, WATCH_IN, WATCH_OUT, JUMP = 90, 25, 30, 25, 18, 2, 3, 4
BOOT_BUDGET = 900
UNLOAD = 8.0                      # a jump would leave a station that is still loaded where it stands
RAMP = {1: 0, 5: 6, 10: 6, 50: 20, 100: 12, 1000: 18, 10000: 28, 100000: 35}

# Where a landed ship in focus is put: round the Sun between Duna and Dres, where no flight of the stock lanes goes (SUN-1 waits a minute there).
AWAY_BODY, AWAY_SMA, AWAY_SETTLE = "Sun", 25e9, 10.0

# only: the kinds of event a pass stops for, None for all of them, but for those in without. jump: the shortest coast it jumps
# over, None for a pass that warps. unseen: only where the warp would hide the ghosts. middles: with a look at their middles.
Style = collections.namedtuple("Style", "only without jump unseen middles", defaults=(None, (), None, False, False))
BURNS = ("BurnStart", "BurnEnd")
WARPED = Style()
JUMPED = Style(jump=JUMP_FROM, unseen=True, middles=True)
# What each launch decides anew: where it meets the ground, a station or another body. The rest repeats the launch before it.
MEETS = ("Landing", "Into", "OutOf", "Dock", "Undock", "JointDock", "JointUndock")
PLACES = Style(only=("Liftoff",) + MEETS, jump=JUMP_FROM)
ENDS = Style(only=(), jump=JUMP_FROM)
BODIES = Style(only=("Into", "OutOf", "Landing"), jump=JUMP_FROM)
UNDOCKS = ("Undock", "JointUndock")
# plan -> the rewatch, the first launch, the later ones
PLANS = {"warp": (WARPED, WARPED, WARPED), "pilot": (WARPED, WARPED, JUMPED), "short": (Style(without=BURNS), JUMPED, PLACES), "ends": (ENDS, ENDS, ENDS),
         "bodies": (BODIES, BODIES, BODIES)}

Ship = collections.namedtuple("Ship", "id name kerbal stage start end recordings")
Window = collections.namedtuple("Window", "a b events rut")
Event = collections.namedtuple("Event", "at last kind body ship rut")


class Mission(object):
    """The rows of one mission."""

    def __init__(self, rows, number):
        own = [r for r in rows if r.get("mission") == number and "kind" in r]
        if not own:
            raise ValueError("no mission %s in the rows" % number)
        head = next(r for r in own if r["kind"] == "mission")
        self.number, self.name = number, head["name"]
        self.refusal = head.get("refusal")
        self.launches = sorted((r for r in own if r["kind"] == "launch" and r["shipOfFlight"] == 0), key=lambda r: r["launch"])
        self.parts = {r["recording"]: r for r in own if r["kind"] == "part"}
        self.ships = [Ship(r["ship"], r["shipName"], r["kerbal"], r["droppedStage"], r["recordedFrom"], r["recordedTo"], r["recordings"])
                      for r in own if r["kind"] == "ship"]
        self.events = [r for r in own if r["kind"] == "event"]
        if not self.ships:
            raise ValueError("mission %s has no ship" % number)
        self.untimed = {}                 # launch -> its events the calculated flight has no time for
        for e in self.events:
            if e["liveUT"] is None and e["event"] in FLOWN:
                self.untimed.setdefault(e["launch"], []).append("the end" if e["event"] == "End" else "%s %s" % (e["event"], e["body"] or ""))
        self.start = min(s.start for s in self.ships)
        self.end = max(s.end for s in self.ships if not s.stage)

    def pass_events(self, launch=None):
        """The events of the recording, or of one launch, in seconds from its start."""
        out, seen = [], set()
        for e in self.events:
            if launch is None:
                at = last = e["recordedUT"] - self.start
            elif e["launch"] == launch["launch"] and e["liveUT"] is not None:
                at = e["liveUT"] - launch["launchUT"]
                last = e["lastLiveUT"] - launch["launchUT"] if e["lastLiveUT"] is not None else at
            else:
                continue
            key = (e["event"], e["ship"], round(at, 1))
            if key not in seen:
                seen.add(key)
                out.append(Event(min(at, last), max(at, last), e["event"], e["body"], e["ship"], e["recordedUT"]))
        # A dropped stage has no events of its own; it leaves its ship as long after the last event as in the recording.
        flown = list(out)
        for s in self.ships:
            if not s.stage or s.start - self.start < 1.0:
                continue
            last = max((e for e in flown if e.rut <= s.start), key=lambda e: e.rut, default=None)
            at = s.start + (last.at - last.rut if last else -self.start)
            if launch is None or at <= self.length(launch):
                out.append(Event(at, at, "Stage", None, s.id, s.start))
        return sorted(out, key=lambda e: (e.at, e.last))

    def docks(self):
        return any(e["event"] in ("Dock", "Undock") for e in self.events)

    def length(self, launch=None):
        """A launch lasts until the last End its rows have a time for: past a planet that is long after the last recorded moment."""
        if launch is None:
            return self.end - self.start
        own = [e["lastLiveUT"] or e["liveUT"] for e in self.events if e["launch"] == launch["launch"] and e["event"] == "End" and e["liveUT"] is not None]
        return max(own + [launch["endUT"]]) - launch["launchUT"]

    def flown(self, most):
        """The launches a lane follows: StartLoopPlayback goes to the next one of the recorded ship after the pass before is over."""
        out = []
        for la in self.launches:
            if len(out) < most and (not out or la["launchUT"] > out[-1]["launchUT"] + self.length(out[-1])):
                out.append(la)
        return out

    def relaunch(self, launch):
        """When, in seconds of this launch, the same ship leaves again: a watch started after that is of the new launch. It never does
        before the last recorded moment, so that is the answer where the rows hold no later launch."""
        return next((la["launchUT"] for la in self.launches if la["launchUT"] > launch["launchUT"]), launch["endUT"]) - launch["launchUT"]


def taken(events, style):
    return [e for e in events if (style.only is None or e.kind in style.only) and e.kind not in style.without]


def windows(events, length, stop):
    """The stretches flown at 1x: around every event, joined when little lies between them. The end is left to the lane."""
    out = []
    # An event that lasts, as a ship that waits at its place does: only its two ends are flown at 1x.
    two = [e._replace(last=e.at) for e in events if e.last - e.at > JOIN_SECONDS] + [e._replace(at=e.last) for e in events if e.last - e.at > JOIN_SECONDS]
    for e in sorted([e for e in events if e.last - e.at <= JOIN_SECONDS] + two, key=lambda e: (e.at, e.last)):
        # The watch leaves a ship that ends before it does so, and takes the settling time to be on another one.
        a, b = max(0.0, e.at - BEFORE - (SETTLE if e.kind == "End" else 0.0)), min(stop, e.last + AFTER)
        if e.kind == "End" and e.at > length - 1.0 or a >= stop:
            continue
        if out and a - out[-1].b < JOIN_SECONDS:
            out[-1] = Window(out[-1].a, max(out[-1].b, b), out[-1].events + [e], out[-1].rut)
        else:
            out.append(Window(a, b, [e], e.rut - (e.at - a)))
    return out


def rate_for(seconds):
    """The fastest warp that still leaves the game time to go up and down again."""
    return max([r for r in RATES if seconds / r >= 3.0] or [1])


def coast_budget(seconds):
    return int(min(STEP_CAP, max(120.0, seconds / 50.0 * 1.1 + 100.0)))


def slow_budget(seconds):
    return int(min(STEP_CAP, max(90.0, seconds * 2.5 + 60.0)))


def chunks(a, b, longest=LONGEST_CHUNK, up_to=CHUNKED_UP_TO):
    """The wait from a to b in steps that keep their time limit: up to `up_to` even at 50x, a longer one at the fastest warp."""
    if b - a > up_to:
        longest = LONGEST_COAST
    while b - a > longest:
        a += longest
        yield a
    yield b


class _Watch(object):
    """Which ship the watch is on, and when the lane has to press another one's button."""

    def __init__(self, mission):
        self.m = mission
        self.on = max((s for s in mission.ships if not s.stage and s.start - mission.start < 1.0), key=lambda s: s.end)
        self.began = self._recording(self.on, mission.start + 1.0)     # the recording the running watch was started on

    @staticmethod
    def _alive(s, rut):
        return s.start + 1.0 <= rut <= s.end - 1.0

    def _recording(self, s, rut):
        parts = [self.m.parts[r] for r in s.recordings if r in self.m.parts]
        return next((p["recording"] for p in parts if p["recordedFrom"] <= rut < p["recordedTo"]), None)

    def _together(self, a, b, rut):
        """Docked or boarded: one recording holds both."""
        return self._recording(a, rut) is not None and self._recording(a, rut) == self._recording(b, rut)

    def after_undock(self, rut):
        """The recording to start the watch on again at ``rut``, behind an undock, or None. The game stays with the vessel the watch
        was started on, which is not always the ship the lane follows from there: a lander watched since its liftoff is left behind
        by the ship that flies home (first flight of mission 47)."""
        now = self._recording(self.on, rut)
        return None if now == self.began else now

    def after_jump(self, rut, lasts=None):
        """The recording to start the watch on at ``rut``, or None for whichever ship of the flight there is. With ``lasts`` only
        a ship that is still there then: a ship has one recording after another, and the button of the next one is dead before it
        begins (first flight of CLG-4)."""
        if len([s for s in self.m.ships if not s.stage]) < 2:
            return None
        can = [s for s in self.m.ships if not s.stage and self._alive(s, rut) and (lasts is None or self._alive(s, lasts))]
        if self.on not in can and can:
            self.on = max(can, key=lambda s: (s.end, not s.kerbal))
        return self._recording(self.on, rut) if can else None

    def press(self, w, until, at):
        """The recording to press at the recorded time ``at``, before window w, or None. ``until`` is the recorded end of the next window."""
        wants = {e.ship for e in w.events if e.kind in FLOWN}
        can = [s for s in self.m.ships if not s.stage and s.end - s.start >= SHORT_SHIP and self._alive(s, w.rut) and self._alive(s, at)]
        later = [s for s in can if s.end > self.on.end + 1.0]
        dying = bool(later) and self.on.end < until
        if not dying and (not wants or self.on.id in wants or any(s.id in wants and self._together(s, self.on, w.rut) for s in can)):
            return None
        best = [s for s in (later if dying else can) if s.id in wants] or (later if dying else [])
        if not best:
            return None
        to = max(best, key=lambda s: (s.end, not s.kerbal))
        same = to.id == self.on.id or self._together(to, self.on, at)
        self.on = to
        return None if same else self._recording(to, at)


def _seconds(value):
    return ("%.1f" % value).rstrip("0").rstrip(".")


def _ut(base, at):
    """``base`` is a value the game answered (a loop's launch), or the time itself (a route has no such answer)."""
    return _seconds(base + at) if isinstance(base, float) else "${%s+%s}" % (base, _seconds(at))


def _wait(base, at, rate, budget):
    return watchlane._step("WarpToUT", {"ut": _ut(base, at), "maxRate": str(rate)}, budget=budget)


def _spread(items, most):
    if len(items) <= most:
        return items
    return [items[int(round(i * (len(items) - 1) / float(most - 1)))] for i in range(most)]


def _jumps_to_launches(lane):
    return lane.plan != "warp"


def _recorded_at(at, flown, ship, then, rut):
    """The recorded time ``ship`` is at ``at`` seconds into a launch, before its next event: ``then``, recorded ``rut``. ``flown``
    are the events before ``at``. A launch may coast for longer than recorded, as it waits for its burn: its recorded time runs on
    to shortly before that and stands still (first flight of mission 55). It is counted back from the next event alone where the
    wait is over: another ship of the flight has had an event since that is as late as the next one."""
    back, before = rut + at - then, max((e for e in flown if e.ship == ship), key=lambda e: e.last, default=None)
    if before is None or any(e.last > before.last and abs(e.last - e.rut - then + rut) < JOIN_SECONDS for e in flown):
        return back
    return max(back, min(before.rut + at - before.last, rut - STANDS))


def _with_middles(wins, jumps):
    out, now, flown = [], 0.0, []
    for w in wins:
        if w.a - now >= MIDDLE_FROM and jumps(now, w.a) and w.rut is not None:
            at = w.a - 0.5 * (w.a - now)
            out.append(Window(at, at + MIDDLE, [], _recorded_at(at, flown, w.events[0].ship if w.events else None, w.a, w.rut)))
        out.append(w)
        now = w.b
        flown += w.events
    return out


def pass_steps(mission, base, short, tag, launch=None, style=WARPED, tree=""):
    """(steps, seconds at 1x, estimated seconds) from the start of a pass to shortly after its end."""
    length, loop, step = mission.length(launch), launch is not None, watchlane._step
    stop = length + WATCH_OVER if loop else length - REWATCH_ENDS
    stops = windows(taken(mission.pass_events(launch), style), length, stop)
    now, slow, cost, steps = 2.0 if loop else 0.0, 0.0, 0.0, []
    watch, shots = _Watch(mission), {id(w) for w in _spread(stops, SHOTS)}
    end, again = Window(length - LAST, stop, [], mission.end - LAST), mission.relaunch(launch) if loop else 0.0

    def jumps(a, b):
        return loop and style.jump is not None and b - a >= style.jump and (not style.unseen or rate_for(b - a) > SEEN_UP_TO) and b < again

    def to_ship(rec):
        watch.began = rec
        # A rewatch has only the button of the Recordings table, dead for a ship the watch went on to by itself (first flight of
        # mission 29); a launch is left and watched again, as after a jump.
        if not loop:
            return [dict(step("FarWatch", {"op": "start", "rec": rec, "via": "recordings"}, budget=120), okWhenWatched=True)]
        return [step("FarWatch", {"op": "stop"}, budget=120), _wait(base, now + SETTLE, 1, slow_budget(SETTLE)),
                step("FarWatch", {"op": "start", "mode": "follow", "rec": rec}, budget=120)]

    wins = stops + [end]
    if loop and style.jump is not None and AGAIN < again <= end.a:
        # No jump goes past the next launch of the ship: one goes to shortly before it, and the rest is warped under that watch.
        a = again - AGAIN
        wins = sorted(wins + [Window(a, a + MIDDLE, [], mission.end - length + a)], key=lambda w: w.a)
    if style.middles:
        wins = _with_middles(wins, jumps)
    for i, w in enumerate(wins):
        if w.b - now < TENTH:
            continue
        rec = None
        if w.events:
            after = wins[i + 1] if i + 1 < len(wins) and wins[i + 1].events else None
            starts = max(w.a - LEAD, now + SETTLE) if loop else w.a
            rec = watch.press(w, max(e.rut for e in after.events) if after else w.rut, w.rut + starts - w.a)
        if jumps(now, w.a):
            steps.append(step("FarWatch", {"op": "stop"}, budget=120))
            if mission.docks():
                steps.append(_wait(base, now + UNLOAD, 1, slow_budget(UNLOAD)))
                cost += UNLOAD
            on = watch.after_jump(w.rut - LEAD)
            watch.began = on or watch.began
            steps += [step("TimeJump", {"ut": _ut(base, w.a - LEAD - SETTLE)}, budget=300), _wait(base, w.a - LEAD, 1, slow_budget(SETTLE)),
                      step("FarWatch", dict({"op": "start", "mode": "follow"}, **({"rec": on} if on else {"tree": tree})), budget=120)]
            cost, now = cost + JUMP + SETTLE, w.a - LEAD
        else:
            # Leaving a ship and watching another one needs the settling time too, so the coast ends that much earlier.
            until = w.a - LEAD - SETTLE if rec and loop else w.a
            if w.a - now >= JOIN_SECONDS:
                for to in chunks(now, until):
                    rate = rate_for(to - now)
                    steps.append(_wait(base, to, rate, coast_budget(to - now)))
                    cost += (to - now) / rate + RAMP[rate]
                    now = to
            if rec:
                steps += to_ship(rec)
                cost += WATCH_IN
                if loop:
                    cost, now = cost + SETTLE, now + SETTLE
        edge = loop and any(e.kind in ("Into", "OutOf") for e in w.events)
        if edge:
            steps.append(step("EnterMapView", budget=60))
        first = begun = now

        def slowly(until):
            nonlocal now, begun
            if until <= now:                       # a watch started again behind an undock may outlast its stop
                return
            for to in chunks(now, until, SLOW_CHUNK, float("inf")):
                steps.append(_wait(base, to, 1, slow_budget(to - begun)))
                now = begun = to

        # Behind an undock the watch is started again on the ship the lane follows from there.
        undock = next((e for e in reversed(w.events) if loop and e.kind in UNDOCKS), None)
        if undock:
            at = undock.last + SEEN_AFTER + TENTH
            for e in w.events:
                if e.kind in MEETS and e.last > undock.last and e.at - SEEN_AFTER < at + SETTLE:
                    at = max(at, e.last + SEEN_AFTER + TENTH)
            after = wins[i + 1] if i + 1 < len(wins) else None
            more = any(e.at > at for e in w.events) or after is not None and not jumps(w.b, after.a)
            on = watch.after_undock(undock.rut + at + SETTLE - undock.last) if more and now < at and at + SETTLE < end.a else None
            if on:
                slowly(at)
                steps += to_ship(on)
                now = begun = now + SETTLE
                cost += WATCH_IN + 1

        # Where the watched ship ends and others fly on, the watch goes to one of them before it is over.
        over = next((e for e in w.events if loop and e.kind == "End" and e.ship == watch.on.id and now + LEAVE_BEFORE + SETTLE < e.at < w.b), None)
        if over:
            met = max([e.last for e in w.events if e.kind in MEETS and e.ship == over.ship and e.last < over.at] or [0.0])
            slowly(min(max(over.at - LEAVE_BEFORE - SETTLE, met + SEEN_AFTER + TENTH), over.at - LEAVE_BEFORE))
            on = watch.after_jump(over.rut - LEAVE_BEFORE, over.rut + 2.0)
            if on:
                steps += to_ship(on)
                now = begun = now + SETTLE
                cost += WATCH_IN + 1
        if id(w) in shots and w.b >= end.b - 0.1:
            slowly(max(now, w.b - SHOT_ROOM))      # nothing stands between the last wait of a pass and its stop
        else:
            slowly(w.b)
        slow += max(now, w.b) - first
        cost += max(now, w.b) - first + 1
        if id(w) in shots:
            kinds = "-".join(dict.fromkeys(e.kind.lower() for e in w.events))[:24].strip("-")
            steps.append(step("CaptureScreenshot", {"label": "%s-%s-%02d-%s" % (short, tag, i, kinds)}))
            if now < w.b:
                slowly(w.b)
        if edge:
            steps.append(step("ExitMapView", budget=60))
    if not loop:
        steps.append(_wait(base, length + REWATCH_OVER, 1, REWATCH_LEAVES))
        slow, cost = slow + REWATCH_ENDS, cost + REWATCH_ENDS
    return steps, slow, cost


# short: the start of the picture labels. focus: a ship far from the path, or None for the one the save has. route: the name of
# the supply route the lane makes of the flight instead of looping it. live: more lines of [fixture], such as a tank to empty.
# now: the save's time, for the wait to a route's first launch. head: comment lines of a committed lane. plan: one of PLANS.
# resumes: the ship in focus goes on being recorded after a load, as the end of a recorded flight does, and that is thrown away.
# away: the ship in focus is put on an orbit round the Sun first. Near the path a watch ends by itself (150 km, GhostNearShip), and a ship on
# the ground is put down anew after each watch, which can throw it up (second flights of CLG-2 and CLG-3).
# others: more lanes flown in the same boot, each from the save as it was; only their mission, tree and passes are read.
Lane = collections.namedtuple("Lane", "id short mission tree save profile focus launches rewatch route live now head plan others resumes away", defaults=(None, "", 0.0, (), "warp", (), False, False))
START_SAVE = "clg-start"


def passes(lane):
    """(launch or None for the rewatch, how it is flown) of every pass."""
    rewatch, first, later = PLANS[lane.plan]
    return ([(None, rewatch)] if lane.rewatch else []) + [(la, later if i else first) for i, la in enumerate(lane.mission.flown(lane.launches))]


def lane_steps(lane):
    """(steps with headings between them, seconds at 1x, estimated seconds after the main menu)."""
    step = watchlane._step
    if not lane.others:
        steps, slow, cost = _mission_steps(lane, "persistent", "")
        return steps + [step("RecordingState"), step("FlushAndQuit")], slow, cost
    out, slow, cost = [step("LoadGame", {"save": "${runSave}", "name": "persistent", "scene": "spacecenter"}, budget=STEP_CAP),
                       step("SaveGame", {"name": START_SAVE}, budget=120)], 0.0, LOAD
    for one in (lane,) + tuple(lane.others):
        s, a, b = _mission_steps(one, START_SAVE, one.short)
        out, slow, cost = out + s + [step("MissionConfig", {"tree": one.tree, "loop": "false"})], slow + a, cost + b
    return out + [step("RecordingState"), step("FlushAndQuit")], slow, cost


def _mission_steps(lane, name, prefix):
    m, step = lane.mission, watchlane._step
    quiet = [step("SetSetting", {"name": n, "value": v}) for n, v in (
        ("autoRecordOnLaunch", "false"), ("autoRecordOnEva", "false"), ("autoRecordOnFirstModificationAfterSwitch", "false"),
        ("verboseLogging", "true"),
        ("ghostRenderTracing", "false"))]           # its lines per ghost and frame were 1.45 of the 1.57 GB of mission 47's log, and the comparison reads none of them
    out, slow, cost = [], 0.0, 0.0
    flown = [(la, style) for la, style in passes(lane) if la is not None]
    if lane.rewatch:
        out += [step("LoadGame", {"save": "${runSave}", "name": name, "scene": "spacecenter"}, budget=STEP_CAP)] + quiet
        out += ["the rewatch" + (" of " + lane.short if prefix else ""), step("Rewatch", {"op": "start", "tree": lane.tree}, budget=420, label=prefix + "rw")]
        s, a, b = pass_steps(m, prefix + "rw.startUT", lane.short, "rw", None, passes(lane)[0][1])
        out += s + [step("Rewatch", {"op": "status"})]
        slow, cost = slow + a, cost + b + LOAD + REWATCH_IN + REWATCH_OUT
    load = {"save": "${runSave}", "name": name}
    if lane.focus:
        load["focusPid"] = str(lane.focus)
    out += ["the loop" + (" of " + lane.short if prefix else ""), step("LoadGame", load, budget=STEP_CAP)]
    out += ([step("StopRecording"), step("DiscardTree")] if lane.resumes else [step("RecordingState")]) + quiet
    out.append(step("SetSetting", {"name": "mapRenderTracing", "value": "true" if lane.plan != "short" else "false"}))
    if lane.away:
        out += [step("CheatTeleport", {"op": "orbit-direct", "body": AWAY_BODY, "sma": "%.0f" % AWAY_SMA}, label=prefix + "away"),
                _wait(prefix + "away.ut", AWAY_SETTLE, 1, slow_budget(AWAY_SETTLE))]
        cost += AWAY_SETTLE
    if lane.route:
        # A route is made of a flight that can no longer be flown again.
        out += [step("SealSlot", {"tree": lane.tree}, budget=120), step("RouteCommand", {"action": "create", "tree": lane.tree, "name": lane.route}, budget=120),
                step("RouteCommand", {"action": "activate", "route": lane.route}, budget=120), step("ListHandles", {"kind": "routes"})]
    else:
        out.append(step("MissionConfig", {"tree": lane.tree, "loop": "true"}, label=prefix + "mc"))
    cost += LOAD
    now = lane.now
    for i, (launch, style) in enumerate(flown):
        out.append("launch %d" % (i + 1))
        if lane.route:
            base, before = float(launch["launchUT"]), launch["launchUT"] - TO_LAUNCH - now
            if before >= JUMP_FROM and _jumps_to_launches(lane):
                out.append(step("TimeJump", {"ut": _ut(base, -TO_LAUNCH)}, budget=300))
                cost += JUMP
            elif before > 0.0:
                out += [_wait(base, to - before - TO_LAUNCH, rate_for(before), coast_budget(before)) for to in chunks(0.0, before)]
                cost += before / rate_for(before) + 30
            now = launch["launchUT"] + m.length(launch) + AFTER
        else:
            base = "%ss%d.relaunchUt" % (prefix, i)
            out.append(step("StartLoopPlayback", {"tree": lane.tree}, budget=300, label="%ss%d" % (prefix, i)))
        out += [_wait(base, 2.0, 1, 102), step("FarWatch", {"op": "start", "tree": lane.tree, "mode": "follow"}, budget=120)]
        s, a, b = pass_steps(m, base, lane.short, "l%d" % i, launch, style, lane.tree)
        out += s + [step("FarWatch", {"op": "stop"}, budget=120), step("FarWatch", {"op": "status"}), step("MissionMark", {"label": mark(lane, i)})]
        out.append(_wait(base, m.length(launch) + AFTER, 1, slow_budget(AFTER)))
        slow, cost = slow + a + AFTER - WATCH_OVER, cost + b + TO_LAUNCH + WATCH_IN + WATCH_OUT + AFTER - WATCH_OVER
    return out, slow, cost


def mark(lane, i):
    return "%s-loop-%d-followed" % (lane.short, i)


def log_contracts(lane):
    """(required, forbidden) patterns of KSP.log: that every pass was flown and sampled, never what was drawn."""
    every = (lane,) + tuple(lane.others)
    required = [r"\[GhostSamples\] sampling follow=%s file=parsek-ghost-samples\.jsonl" % ",".join(one.tree for one in every)]
    forbidden = [r"\[Parsek\]\[ERROR\]", r"\[GhostSamples\] stopped: ", "timejump refused reason=",
                 # A rewatch lane may press the button of the ship that is watched already (okWhenWatched).
                 "farwatch rejected reason=" + (r"(?!button-entry-refused:already-watching )" if lane.rewatch else ""), "Auto-record started",
                 # The watch ended by itself: a ghost came within 150 km of the ship in focus.
                 r"\[FarWatch\] FarWatch transition [^\n]*reason=GhostNearShip"]
    if lane.rewatch:
        required += [r"\[Rewatch\] Adopted drone=[0-9]+ member=[0-9a-z_]+", r"\[Rewatch\] Leave reason=MissionEnded",
                     r"\[Rewatch\] Return restore folder=[^ \n]+ restored=[0-9]+ deleted=[0-9]+ unchanged=[1-9][0-9]* verified=True "]
        forbidden += [r"\[Rewatch\] Return restore [^\n]*verified=False", r"\[Rewatch\] Aborted phase="]
    if lane.route:
        required += [r"LoopRoute: route [^ \r\n]+ cycle=cycle-%d FIRED full cycle " % i for i in range(len(lane.mission.flown(lane.launches)))]
        forbidden += [r"LoopRoute: route [^ \r\n]+ cycle=cycle-[0-9]+ BLOCKED", "routecommand rejected", "routecommand refused"]
    else:
        required += [r"missionconfig applied: mission='[^']*' tree=%s loop=True [^\r\n]*unitBuilt=True " % one.tree for one in every]
    required += [r"[\s\S]*".join("MISSIONMARK label=" + mark(one, i) for i in range(len(one.mission.flown(one.launches)))) for one in every]
    return required, forbidden


def build(lane):
    """The TOML text of the lane. It says nothing about a verdict on the ghosts: that is compared offline."""
    steps, slow, cost = lane_steps(lane)
    s, inline = watchlane._toml_str, watchlane._toml_inline
    required, forbidden = log_contracts(lane)
    every = (lane,) + tuple(lane.others)
    out = ["schema = 1", "id = " + s(lane.id),
           "# GENERATED by harness/tools/make_loop_lane.py from the event table of the calculated check; change the tool, not this file.",
           *("# Mission %d, tree %s: %s, launches %d, plan %s." % (
               one.mission.number, one.tree, "its rewatch" if one.rewatch else "no rewatch", len(one.mission.flown(one.launches)), one.plan) for one in every),
           "# Estimated %.0f s after the main menu, of it %.0f s at 1x." % (cost, slow),
           "# The ghosts are compared offline: tools/compare_ghost_samples.py (harness/README.md, Ghost samples of any lane).",
           'tier = "operator"',
           *("# " + line for line in lane.head),
           "description = " + s("Follows a mission of the save " + ("as its rewatch and " if lane.rewatch else "") + ("as runs of a supply route" if lane.route else "as launches of its loop") +
                                ", 1x at the events that pass is flown for, while the ghost sampler "
                                "writes. Proves that every pass was flown and sampled; what was drawn is compared offline."),
           "instanceProfile = " + s(lane.profile), 'tags = ["loop-playback", "player-loop", "far-watch", "ghost-samples"%s]' % (', "rewatch"' if lane.rewatch else "") if not lane.route else 'tags = ["logistics", "far-watch", "ghost-samples"]',
           "", "[fixture]", "saveTemplate = " + s(lane.save), 'injectedRecordings = "none"', "craft = []", *([lane.live] if lane.live else []), "", "[driver]", 'kind = "seam"', "steps = ["]
    for st in steps:
        out.append("\n  # ---- %s ----" % st if isinstance(st, str) else "  %s," % inline(st))
    out += ["]", "", "[dimensionsCovered]", "", "[expectations]", "allowedAnomalies = []", "", *(["[expectations.analyzer]", "gating = false", ""] if hlib.is_local_fixture_template(lane.save) else []),
            "[expectations.logContracts]", "required = [%s]" % ", ".join(s(p) for p in required), "forbidden = [%s]" % ", ".join(s(p) for p in forbidden),
            "", "[runtime]", "budgetSeconds = %d" % (int(cost * 2.5) + BOOT_BUDGET), "ghostSamples = " + s(",".join(one.tree for one in every)), "", "[retry]", 'policy = "none"', "",
            "[expectedFail]", 'bugId = ""']
    return "\n".join(out) + "\n"


def _left_behind(mission, launch, style, starts, length):
    """The undocks of a launch behind which the lane goes on to its next event with a watch that was started before, on another
    recording than the one that is flown then. ``starts`` are the (second, recording) of its watches."""
    events, out = mission.pass_events(launch), []
    for u in (e for e in events if e.kind in UNDOCKS):
        began = next((rec for at, rec in reversed(starts) if at <= u.last), None) or _Watch(mission).began
        part = mission.parts.get(began)
        if part and part["recordedFrom"] <= u.rut + 1.0 < part["recordedTo"]:
            continue
        then = min([e.at for e in taken(events, style) if e.kind in FLOWN and e.at > u.last + 30.0] + [length])
        if then > u.last + 30.0 and not any(u.last < at <= then for at, _ in starts):
            out.append(u.last)
    return out


def uncovered(lane):
    """The dry check: events a pass is flown for that no 1x stretch of the lane holds, places a ship comes to with no watch on,
    ends that are not watched at 1x from before to after them or have no time, waits that would go back in time, and watches of a
    recording or a launch that is not there at that time."""
    said = []
    for one in (lane,) + tuple(lane.others):
        for launch, style in passes(one):
            name = "%s: %s" % (one.short, "the rewatch" if launch is None else "launch %d" % launch["launch"])
            now, slow, watching, seen, close, starts = 0.0 if launch is None else 2.0, [], True, [], [], []
            length, again = one.mission.length(launch), float("inf") if launch is None else one.mission.relaunch(launch)
            if launch is not None:
                said += ["%s: %s has no time" % (name, what) for what in dict.fromkeys(one.mission.untimed.get(launch["launch"], []))]
            clock = sorted(((at, e.rut, e) for e in one.mission.pass_events(launch) for at in {e.at, e.last}), key=lambda c: c[:2]) + [(length, one.mission.end, None)]
            for st in pass_steps(one.mission, "x", one.short, "x", launch, style, one.tree)[0]:
                if st["cmd"] == "FarWatch" and st["args"].get("rec"):
                    # The lane counts from the event it starts the watch for, which is the next one.
                    at, rut, then = next((c for c in clock if c[0] >= now), clock[-1])
                    flown = [e for _, _, e in clock[:-1] if e.last < now]
                    part = one.mission.parts[st["args"]["rec"]]
                    if not part["recordedFrom"] <= _recorded_at(now, flown, then and then.ship, at, rut) <= part["recordedTo"]:
                        said.append("%s: the watch at %.1f is of %s, which is not there then" % (name, now, part["recording"][:8]))
                if st["cmd"] == "FarWatch":
                    watching = st["args"]["op"] == "start"
                    if watching:
                        starts.append((now, st["args"].get("rec")))
                    if watching and now > again:
                        said.append("%s: the watch at %.1f is of the next launch, which has left by then%s" % (
                            name, now, " for all the rows say: calculate one launch more" if launch is one.mission.launches[-1] else ""))
                if st["cmd"] not in ("WarpToUT", "TimeJump"):
                    continue
                to = float(st["args"]["ut"].split("+")[1].rstrip("}"))
                if to <= now:
                    said.append("%s: a wait to %.1f after one to %.1f" % (name, to, now))
                if watching and st["cmd"] == "WarpToUT":
                    seen.append((now, to))
                if st["args"].get("maxRate") == "1":
                    for held in (slow, close) if watching else (slow,):
                        if held and held[-1][1] == now:
                            held[-1] = (held[-1][0], to)
                        else:
                            held.append((now, to))
                now = to
            stop = length + 1.0
            if launch is not None:
                said += ["%s: the watch may stay behind at the undock at %.1f" % (name, at) for at in _left_behind(one.mission, launch, style, starts, length)]
            for what, a, b in (("before", length - 5.0, length - 1.0), ("after", length, stop)):
                if not any(x <= a and b <= y for x, y in close):
                    said.append("%s: no watched stop at 1x just %s its end at %.1f" % (name, what, length))
            for e in taken(one.mission.pass_events(launch), style):
                for at in {e.at, e.last}:
                    if e.kind in MEETS and not all(any(a <= t <= b + TENTH for a, b in seen) for t in (max(at - 3.0, 2.0), min(at - 0.5, stop), min(at + SEEN_AFTER, stop))):
                        said.append("%s: %s %s at %.1f is not watched" % (name, e.kind, e.body or "", at))
                    if any(a <= max(at - 4.0, 2.0) and min(at + 4.0, stop) <= b for a, b in slow):
                        continue
                    said.append("%s: %s %s at %.1f is not in a 1x stretch" % (name, e.kind, e.body or "", at))
    return said


def watched(spec, tree, start, launches):
    """(from, to, rate, in the rewatch) of every stretch the lane watches a ghost of ``tree``, read off the steps as they stand.
    ``start`` is the beginning of the recording, ``launches`` the calculated launches of its loop or route."""
    out, base, rewatch, on, left, now = [], {}, False, False, sorted(launches), None
    for st in spec["driver"]["steps"]:
        cmd, args = st["cmd"], st.get("args", {})
        if cmd == "LoadGame":
            rewatch, on, now = False, False, None
        elif cmd == "Rewatch" and args["op"] == "start":
            rewatch = on = args["tree"] == tree
            now = start
            if on:
                base[st["label"] + ".startUT"] = start
        elif cmd == "Rewatch" and args["op"] == "stop":
            rewatch = on = False
        elif cmd == "StartLoopPlayback" and args["tree"] == tree:
            # A launch that left while the one before was still followed is not gone to (Mission.flown).
            while left and now is not None and out and not out[-1][3] and left[0] <= out[-1][1] - WATCH_OVER:
                left.pop(0)
            now = base[st["label"] + ".relaunchUt"] = left.pop(0) if left else float("inf")
        elif cmd == "FarWatch" and args["op"] in ("start", "stop"):
            on = args["op"] == "start"
        elif cmd in ("WarpToUT", "TimeJump"):
            m = re.match(r"\$\{([^+}]+)(?:\+([0-9.]+))?\}$", args["ut"])
            if m and m.group(1) not in base:
                continue
            to = base[m.group(1)] + float(m.group(2) or 0.0) if m else float(args["ut"])
            if cmd == "WarpToUT" and on and now is not None:
                out.append((now, to, int(args.get("maxRate", 0)) or RATES[-1], rewatch))
            now = to
    return out


def cut_to(stretches, samples, expected):
    """Dry samples and their expectations cut down to what the lane would have seen of them."""
    rewatch, kept, out = {r["n"]: bool(r["rewatch"]) for r in samples if r["k"] == "f"}, set(), []
    for r in samples:
        if r["k"] in ("f", "g"):
            rate = next((rate for a, b, rate, re_ in stretches if a <= r["ut"] <= b and re_ == rewatch[r["n"]]), None)
            if rate is None:
                continue
            kept.add(r["n"])
            if r["k"] == "f":
                r = dict(r, warp=float(rate))
            elif rate > SEEN_UP_TO:
                r = dict(r, on=0)
        out.append(r)
    return out, [r for r in expected if r.get("k") not in ("at", "x") or r["n"] in kept]


def boots(lanes, most):
    """The lanes shared out to as few boots as this finds, none longer than ``most`` seconds unless one mission alone is."""
    out = []
    for cost, lane in sorted(((lane_steps(one)[2], one) for one in lanes), key=lambda c: -c[0]):
        into = next((b for b in out if b[0] + cost <= most), None)
        if into is None:
            out.append([cost, [lane]])
        else:
            into[0] += cost
            into[1].append(lane)
    return [(cost, sorted(own, key=lambda one: one.mission.number)) for cost, own in out]
