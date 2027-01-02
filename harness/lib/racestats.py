"""The numbers of the Statistics and Records tabs, worked out again from the shared folder.

Multiplayer plan R9, step R9-06. The game counts every flight of a player and shares the result as
the ``STATS`` rows of a standing. This module reads what lies beside them, the samples and the ends
of the same flights, and works out as many of those numbers as that says by rules of its own: it
was written from the definitions in the plan (``docs/dev/plans/multiplayer/r9-statistics-and-records.md``,
section 4) and shares no code and no number with the C# side. A lane that declares
``[expectations.race.stats]`` holds the two against each other for EVERY player in the folder, and
holds the record holders that its own log names against the ones the rows give. So both lanes of a
pair, each with its own log, have to name the same holders.

What it can say, and what not:

* ``COUNTED`` are the entries it works out. Two values are the same when they are within one step of
  how the tab shows them (``_step``): the game trims a touch of the ground by the height over it,
  this module takes the recorder's word, which is late by up to half a second.
* What the folder does not hold (cargo, what instruments read) is in ``sane``: the row has to be
  there and its value in a range.
* It knows the worlds of a stock game near home (``WORLDS``). A ship down on a world with no air is
  not judged, because the recorder's word says little there.

Pure over in-memory files and a log text, stdlib only, ASCII only. ``test_racestats`` runs it over a
small folder that the game's own code wrote and counted (``testdata/racestats``).
"""

from __future__ import annotations

import math
import re
import struct
from dataclasses import dataclass, field
from typing import Any, Dict, Iterable, List, Mapping, Optional, Sequence, Set, Tuple

import racefolder
import racestructure
import saveparse

STATS_BLOCK = "stats"                  # nested under [expectations.race]
ROW_NAME = "raceStats"
FLAG_STATS = "race_stats_mismatch"
GATING_KEY = saveparse.GATING_KEY
PLAYERS_KEY = "players"                # how many players must have shared numbers
COUNTED_KEY = "counted"                # entries that somebody must have a number above zero of
SANE_KEY = "sane"                      # row id -> [least, most]
_KEYS = (GATING_KEY, PLAYERS_KEY, COUNTED_KEY, SANE_KEY)

STATUS_PASS = saveparse.STATUS_PASS
STATUS_FAIL = saveparse.STATUS_FAIL
STATUS_ERROR = "ERROR"

HOLD_SECONDS = 10.0                    # a landing that held, and a flight that was one
ORBIT_MARGIN = 2000.0                  # an orbit read from two places is not exact
SPEED_SECONDS = (0.5, 30.0)            # of two places that a speed is taken from
SEAM_SECONDS = 5.0                     # between two flights of one ship, one right after the other

# ---------------------------------------------------------------------------
# The worlds, and how the tabs show a value.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class World:
    radius: float
    gravity: float                     # GM
    day: float                         # one turn against the stars
    air: float
    reach: float                       # of its pull
    sea: bool = False


# Stock, as KSP's own science archive shows them.
WORLDS: Mapping[str, World] = {
    "Kerbin": World(600000.0, 3.5316e12, 21549.425, 70000.0, 84159286.0, True),
    "Mun": World(200000.0, 6.5138398e10, 138984.38, 0.0, 2429559.1),
    "Minmus": World(60000.0, 1.7658e9, 40400.0, 0.0, 2247428.4),
    "Sun": World(261600000.0, 1.1723328e18, 432000.0, 600000.0, math.inf),
}
HOME = "Kerbin"
DAY_SECONDS, HOUR_SECONDS = 21600, 3600   # RaceCalendar: days of six hours

DATE_STEP = 2.0   # seconds that the date of a record may be off

COUNT, DATE, TIME, SPEED, LENGTH = "count", "date", "time", "speed", "length"

# Entry -> (unit, whether the lowest value is the best; None for a total, which nobody holds).
COUNTED: Mapping[str, Tuple[str, Optional[bool]]] = {
    "launches": (COUNT, None), "landings": (COUNT, None), "dockings": (COUNT, None),
    "kerbals-outside": (COUNT, None), "ships-recovered": (COUNT, None),
    "ships-crashed": (COUNT, None), "worlds-visited": (COUNT, None),
    "splashdown": (DATE, True), "peak": (LENGTH, False), "lowest": (LENGTH, True),
    "fastest-ship": (SPEED, False), "fastest-to-orbit": (TIME, True),
    "fastest-docking": (TIME, True), "longest-mission": (TIME, False),
    "closest-to-pad": (LENGTH, True),
}
# The entries of a world, whose rows are named "<entry>/<world>".
OF_A_WORLD = frozenset(("splashdown", "peak", "lowest"))

# Every total (StatTable, StatBest.None) and every record the lowest value of which is the best
# (StatBest.Least); of all others the highest is. test_racestats holds both against StatTable.cs.
TOTALS = frozenset((
    "launches", "landings", "dockings", "kerbals-outside", "ships-recovered", "ships-crashed",
    "time-in-flight", "distance-driven", "debris-in-orbit", "worlds-visited", "worlds-landed",
    "flags", "anomalies", "rival-flags", "fleet-space", "fleet-ground", "supply-flights", "routes"))
LEAST = frozenset((
    "splashdown", "supply-flight", "one-piece-orbit", "jetpack-orbit", "around-by-air", "lowest",
    "deep-in-air", "fastest-landing", "around-by-land", "mun-and-back", "mun-and-minmus", "jool-5",
    "fastest-to-orbit", "fastest-docking", "closest-to-sun", "lightest-trip", "cheapest-mun-trip",
    "closest-to-pad", "coldest"))


def _step(unit: str, value: float) -> float:
    """One step of how a value is shown (StatUnits)."""
    value = abs(value)
    if unit == SPEED:
        return 0.1 if value < 100 else 1.0
    if unit == LENGTH:
        return 1.0 if value < 1e4 else 100.0 if value < 1e6 else 1e4
    if unit == TIME:
        return 1.0 if value < HOUR_SECONDS else 60.0 if value < DAY_SECONDS else 3600.0
    return 1.0 if unit == DATE else 0.0


# ---------------------------------------------------------------------------
# The samples of a flight (TrajectoryColumnCodec.cs, TrajectorySidecarV2.cs).
# ---------------------------------------------------------------------------

_DELTA, _SECOND_DELTA = 1, 2
_PREDICTED = {"ut": _DELTA}
_PREDICTED.update(dict.fromkeys(("lat", "lon", "alt", "rotX", "rotY", "rotZ", "rotW", "velX",
                                 "velY", "velZ"), _SECOND_DELTA))
_FORMAT_OF = {"ut": "d", "lat": "d", "lon": "d", "alt": "d", "clearance": "d", "body": "i",
              "flags": "B"}
_SECTION = struct.Struct("<iiddIififff?")
_ORBIT = struct.Struct("<9diB7f")

# TrackSection.cs: SegmentEnvironment, ReferenceFrame, TrackSectionSource.
_DOWN, _STILL, _SPACE = 3, 4, (1, 2)
_RELATIVE, _ON_RAILS = 1, 2
_PREDICTED_SOURCE = 3
_STRUCTURAL = 1                        # TrajectoryPoint.flags: the middle of the ship shifted here


@dataclass(frozen=True)
class Place:
    ut: float
    lat: float
    lon: float
    alt: float
    body: str
    clearance: float
    flags: int


@dataclass(frozen=True)
class Orbit:
    start: float
    end: float
    body: str
    size: float                        # semi-major axis
    ecc: float
    mean: float                        # mean anomaly at the epoch, radians
    epoch: float


@dataclass(frozen=True)
class Stretch:
    """One section of a recording."""
    environment: int
    source: int
    places: Tuple[Place, ...]
    orbits: Tuple[Orbit, ...]
    jump: float = 0.0                  # metres between it and the one before, where it was saved

    @property
    def is_down(self) -> bool:
        return self.environment in (_DOWN, _STILL)

    @property
    def in_space(self) -> bool:
        return self.environment in _SPACE


def _column(raw: bytes, width: int, count: int, rule: int) -> bytes:
    """A column back in rows: it lies byte by byte, and most hold the change from row to row."""
    rows = bytearray(len(raw))
    for byte in range(width):
        rows[byte::width] = raw[byte * count:(byte + 1) * count]
    if not rule:
        return bytes(rows)
    values = list(struct.unpack("<%d%s" % (count, "Q" if width == 8 else "I"), rows))
    mask = (1 << (8 * width)) - 1
    for first in ((2, 1) if rule == _SECOND_DELTA else (1,)):
        for i in range(first, count):
            values[i] = (values[i] + values[i - 1]) & mask
    return struct.pack("<%d%s" % (count, "Q" if width == 8 else "I"), *values)


def _places(reader: racefolder.Reader, strings: Sequence[str]) -> Tuple[Place, ...]:
    count = reader.int32()
    if count == 0:
        return ()
    if count < 0 or count > len(reader.data):
        raise ValueError("a list of %d points does not fit" % count)
    constant = reader.take(1)[0]
    columns: Dict[str, Sequence] = {}
    for name, width, bit in racefolder._COLUMNS:
        if constant & bit:
            raw = reader.take(width)
            if name in _FORMAT_OF:
                columns[name] = struct.unpack("<" + _FORMAT_OF[name], raw) * count
    for name, width, bit in racefolder._COLUMNS:
        if not constant & bit:
            raw = reader.take(width * count)
            if name in _FORMAT_OF:
                columns[name] = struct.unpack("<%d%s" % (count, _FORMAT_OF[name]),
                                              _column(raw, width, count, _PREDICTED.get(name, 0)))
    return tuple(Place(*row[:4], strings[row[4]], row[5], row[6]) for row in zip(
        *(columns[name] for name in ("ut", "lat", "lon", "alt", "body", "clearance", "flags"))))


def read_stretches(data: bytes) -> List[Stretch]:
    """The sections of a shared trajectory in order, without what Parsek predicted. Raises
    ``ValueError`` for a file that is none."""
    header, body = racefolder.open_trajectory(data)
    if body is None:
        raise ValueError("layout %d is not the race's" % header.layout)
    try:
        r = racefolder.Reader(body)
        strings = [r.string() for _ in range(r.int32())]
        _places(r, strings)
        for width in (racefolder._ORBIT_SEGMENT_BYTES, racefolder._PART_EVENT_BYTES,
                      racefolder._FLAG_EVENT_BYTES, 16):
            r.rows(width)
        out: List[Stretch] = []
        for _ in range(r.int32()):
            section = _SECTION.unpack(r.take(_SECTION.size))
            environment, frame, source = section[0], section[1], section[7]
            own, fixed = _places(r, strings), _places(r, strings)
            orbits = []
            for row in r.rows(_ORBIT.size):
                o = _ORBIT.unpack(row)
                if not o[10] & 1:
                    orbits.append(Orbit(max(o[0], section[2]), min(o[1], section[3]), strings[o[9]],
                                        o[4], o[3], o[7], o[8]))
            if source != _PREDICTED_SOURCE:
                out.append(Stretch(environment, source,
                                   fixed if frame == _RELATIVE else () if frame == _ON_RAILS else own,
                                   tuple(orbits) if frame == _ON_RAILS else (), section[8]))
        return out
    except (struct.error, IndexError, UnicodeDecodeError) as exc:
        raise ValueError("a trajectory that does not read: %s" % exc)


# ---------------------------------------------------------------------------
# What one player flew.
# ---------------------------------------------------------------------------

_ORBITING, _LANDED, _SPLASHED, _DESTROYED, _RECOVERED = "0", "1", "2", "4", "5"   # TerminalState
_EVA, _DOCK = "1", "2"                                                          # BranchPointType


@dataclass
class Flight:
    id: str
    start: float
    end: float
    launch: bool
    ship: str                          # of the launch a vessel came up with, as KSP tells them apart
    kind: str                          # "ship", "kerbal" or "debris"
    dropped: bool                      # left to itself when it broke off
    ending: str
    stretches: List[Stretch]
    parents: Tuple[str, ...] = ()


@dataclass(frozen=True)
class Value:
    value: float
    ut: float
    flight: str


@dataclass
class PlayerNumbers:
    player: str
    name: str = ""
    seq: int = 0
    shared: Dict[str, Tuple[int, float, Optional[float], str]] = field(default_factory=dict)
    own: Dict[str, Value] = field(default_factory=dict)    # row id -> what this module found
    unjudged: Dict[str, str] = field(default_factory=dict)  # entry -> why nothing was worked out
    errors: List[str] = field(default_factory=list)


def _position(place: Place, turned: float = 0.0) -> Tuple[float, float, float]:
    """From the middle of the world, which has turned by so many degrees meanwhile."""
    north, east = math.radians(place.lat), math.radians(place.lon + turned)
    r = WORLDS[place.body].radius + place.alt
    return (r * math.cos(north) * math.cos(east), r * math.cos(north) * math.sin(east),
            r * math.sin(north))


def _ground_way(a: Place, b: Place) -> float:
    """Over the ground, at its own height."""
    n1, n2, east = math.radians(a.lat), math.radians(b.lat), math.radians(b.lon - a.lon)
    half = math.sin((n2 - n1) / 2) ** 2 + math.cos(n1) * math.cos(n2) * math.sin(east / 2) ** 2
    return 2 * WORLDS[a.body].radius * math.asin(min(1.0, math.sqrt(half)))


def _stable(world: World, low: float, high: float, margin: float = 0.0) -> bool:
    return 0 < high < world.reach and low - world.radius >= world.air + margin


@dataclass(frozen=True)
class _Motion:
    """Between two places, as a ship with no engine would go on."""
    ut: float
    body: str
    speed: float
    stable: bool


def _motions(flight: Flight) -> List[Tuple[Stretch, _Motion]]:
    out: List[Tuple[Stretch, _Motion]] = []
    before: Optional[Place] = None
    last: Optional[Stretch] = None
    for stretch in flight.stretches:
        if stretch.orbits or stretch.jump > 1 or last is not None and last.source != stretch.source:
            before = None
        last = stretch
        for place in stretch.places:
            if (before is None or place.body != before.body or place.flags & _STRUCTURAL
                    or place.ut - before.ut > SPEED_SECONDS[1]):
                before = place
                continue
            seconds = place.ut - before.ut
            if seconds < SPEED_SECONDS[0]:
                continue
            world = WORLDS[place.body]
            a, b = _position(before), _position(place, 360 * seconds / world.day)
            v = [(y - x) / seconds for x, y in zip(a, b)]
            r = [(y + x) / 2 for x, y in zip(a, b)]
            speed, far = math.sqrt(sum(x * x for x in v)), math.sqrt(sum(x * x for x in r))
            bound = 2 / far - speed * speed / world.gravity
            stable = False
            if bound > 0:
                radial = sum(x * y for x, y in zip(r, v))
                spin2 = (far * speed) ** 2 - radial ** 2
                ecc = math.sqrt(max(0.0, 1 - spin2 * bound / world.gravity))
                stable = _stable(world, (1 - ecc) / bound, (1 + ecc) / bound, ORBIT_MARGIN)
            out.append((stretch, _Motion(place.ut, place.body, speed, stable)))
            before = place
    return out


def _orbit_speeds(orbit: Orbit) -> Iterable[Tuple[float, float]]:
    """At both ends and, when it passes there, at the lowest point."""
    gravity = WORLDS[orbit.body].gravity
    motion = math.sqrt(gravity / abs(orbit.size) ** 3)

    def radius(ut: float) -> float:
        mean = orbit.mean + motion * (ut - orbit.epoch)
        if orbit.ecc >= 1:
            at = math.asinh(mean / orbit.ecc)
            for _ in range(50):
                at -= (orbit.ecc * math.sinh(at) - at - mean) / (orbit.ecc * math.cosh(at) - 1)
            return orbit.size * (1 - orbit.ecc * math.cosh(at))
        mean = math.remainder(mean, 2 * math.pi)
        low, high = -math.pi, math.pi
        for _ in range(60):
            at = (low + high) / 2
            low, high = (at, high) if at - orbit.ecc * math.sin(at) < mean else (low, at)
        return orbit.size * (1 - orbit.ecc * math.cos((low + high) / 2))

    def speed(r: float) -> float:
        return math.sqrt(max(0.0, gravity * (2 / r - 1 / orbit.size)))

    yield orbit.start, speed(radius(orbit.start))
    yield orbit.end, speed(radius(orbit.end))
    to_low = -(orbit.mean + motion * (orbit.start - orbit.epoch))
    if orbit.ecc < 1:
        to_low %= 2 * math.pi
    if 0 < to_low / motion < orbit.end - orbit.start:
        yield orbit.start + to_low / motion, speed(orbit.size * (1 - orbit.ecc))


@dataclass
class _Stay:
    """A time on ground or water of one ship, or one off both."""
    down: bool
    start: float
    end: float
    places: List[Tuple[str, Place]] = field(default_factory=list)   # flight, place

    def water(self, place: Place) -> bool:
        return WORLDS[place.body].sea and place.alt - place.clearance < 0


def _stays(flights: Sequence[Flight]) -> List[_Stay]:
    """A ship's whole way, its flights one after the other."""
    out: List[_Stay] = []
    for flight in flights:
        for stretch in flight.stretches:
            marks = [(o.start, o.end, None) for o in stretch.orbits] or [
                (p.ut, p.ut, p) for p in stretch.places]
            for start, end, place in marks:
                if not out or out[-1].down != stretch.is_down:
                    out.append(_Stay(stretch.is_down, start, end))
                elif out[-1].end > end:
                    continue
                out[-1].end = end
                if place is not None:
                    out[-1].places.append((flight.id, place))
        if out and flight.ending in (_LANDED, _SPLASHED, _RECOVERED) and out[-1].down:
            out[-1].end = max(out[-1].end, flight.end)
    return out


def _bounces_joined(stays: List[_Stay]) -> List[_Stay]:
    """Off the ground for less than a flight lasts is no flight."""
    out: List[_Stay] = []
    for i, stay in enumerate(stays):
        short = (not stay.down and stay.end - stay.start < HOLD_SECONDS and out
                 and i + 1 < len(stays))
        if short or out and out[-1].down == stay.down:
            out[-1].end = stay.end
            if not short:
                out[-1].places += stay.places
        else:
            out.append(stay)
    return out


class _Player:
    """All numbers of one player from the flights of the newest standing."""

    def __init__(self, flights: Sequence[Flight], docks: Sequence[Tuple[float, str, Tuple[str, ...]]],
                 exits: int, found: PlayerNumbers):
        self.found, self.docks, self.exits = found, docks, exits
        self.flights = {f.id: f for f in flights}
        self.ships: Dict[str, List[Flight]] = {}
        for flight in sorted(flights, key=lambda f: (f.start, f.id)):
            if flight.kind == "ship":
                self.ships.setdefault(flight.ship, []).append(flight)

    def best(self, row: str, value: float, ut: float, flight: str) -> None:
        unit_least = COUNTED[row.partition("/")[0]][1]
        now = self.found.own.get(row)
        if now is None or (value < now.value if unit_least else value > now.value):
            self.found.own[row] = Value(value, ut, flight)

    def total(self, row: str, value: float) -> None:
        self.found.own[row] = Value(value, 0.0, "")

    def count(self) -> None:
        landings = crashed = recovered = 0
        seen: Set[str] = set()
        for flight in self.flights.values():
            if flight.kind != "debris":
                seen.update(p.body for s in flight.stretches for p in s.places)
                seen.update(o.body for s in flight.stretches for o in s.orbits)
        for ship in self.ships.values():
            last = ship[-1]
            recovered += last.ending == _RECOVERED
            crashed += last.ending == _DESTROYED and any(not f.dropped for f in ship)
            landings += self._ship(ship)
        for flight in self.flights.values():
            if flight.kind == "kerbal":
                self._heights(_bounces_joined(_stays([flight])), [flight])
        self.total("launches", sum(f.launch for f in self.flights.values()))
        self.total("landings", landings)
        self.total("dockings", len(self.docks))
        self.total("kerbals-outside", self.exits)
        self.total("ships-recovered", recovered)
        self.total("ships-crashed", crashed)
        self.total("worlds-visited", len(seen - {HOME}))
        done: Set[str] = set()
        for ut, child, parents in self.docks:
            self._dock(ut, child, parents, done)

    def _ship(self, ship: List[Flight]) -> int:
        """The records of one ship; how often it landed."""
        launch = next((f for f in ship if f.launch), None)
        pad = next((p for s in launch.stretches for p in s.places), None) if launch else None
        space: List[float] = []
        orbit: Optional[Tuple[float, str]] = None
        for flight in ship:
            first: List[float] = []
            for stretch, motion in _motions(flight):
                if not stretch.is_down:
                    self.best("fastest-ship", motion.speed, motion.ut, flight.id)
                if stretch.in_space and motion.stable and pad and motion.body == pad.body:
                    first.append(motion.ut)
            for stretch in flight.stretches:
                if stretch.in_space:
                    space += [p.ut for p in stretch.places]
                for path in stretch.orbits:
                    space += [path.start, path.end]
                    for ut, speed in _orbit_speeds(path):
                        self.best("fastest-ship", speed, ut, flight.id)
                    world = WORLDS[path.body]
                    if (pad and path.body == pad.body and path.ecc < 1 and _stable(
                            world, path.size * (1 - path.ecc), path.size * (1 + path.ecc))):
                        first.append(path.start)
            if first and orbit is None:
                orbit = min(first), flight.id
        if orbit is not None and launch is not None:
            self.best("fastest-to-orbit", orbit[0] - launch.start, *orbit)
        stays = _bounces_joined(_stays(ship))
        self._heights(stays, ship)
        landings = 0
        for before, stay in zip(stays, stays[1:]):
            if not stay.down or not self._holds(stay, ship) or not stay.places:
                continue
            landings += 1
            flight, place = stay.places[0]
            if any(stay.water(p) for _, p in stay.places[:3]):
                self.best("splashdown/" + place.body, place.ut, place.ut, flight)
            if pad and place.body == pad.body and any(launch.start < ut < place.ut for ut in space):
                self.best("longest-mission", place.ut - launch.start, place.ut, flight)
                self.best("closest-to-pad", _ground_way(pad, place), place.ut, flight)
        return landings

    @staticmethod
    def _holds(stay: _Stay, ship: Sequence[Flight]) -> bool:
        left = ship[-1]
        return (stay.end - stay.start >= HOLD_SECONDS or stay.end >= left.end - SEAM_SECONDS
                and left.ending in (_LANDED, _SPLASHED, _RECOVERED))

    def _heights(self, stays: Sequence[_Stay], flights: Sequence[Flight]) -> None:
        for stay in stays:
            if not stay.down or not self._holds(stay, flights):
                continue
            for flight, place in stay.places:
                ground = place.alt - place.clearance
                if not math.isnan(ground) and not stay.water(place):
                    self.best("peak/" + place.body, ground, place.ut, flight)
                    self.best("lowest/" + place.body, ground, place.ut, flight)

    def _dock(self, ut: float, child: str, parents: Tuple[str, ...], done: Set[str]) -> None:
        """Of both ships, each since its own launch and its first dock alone."""
        flight = self.flights.get(child)
        if flight is None:
            return
        sides = {self.flights[p].ship for p in parents if p in self.flights} | {flight.ship}
        launched = {f.ship: f for f in self.flights.values() if f.launch}
        if not sides <= set(launched):
            # A lander that comes back to its own ship is no docking with another launch.
            self.found.unjudged["fastest-docking"] = "a ship docked that came up as a part of another"
            return
        for ship in sides - done:
            self.best("fastest-docking", ut - launched[ship].start, ut, child)
        done |= sides


def _flag(node: saveparse.SfsNode, key: str) -> bool:
    return (node.value(key) or "").lower() == "true"


def read_player(player: str, files: Mapping[str, bytes]) -> PlayerNumbers:
    """``files`` by their path in the player's folder. What he shared with his newest standing (an
    older one is read when that does not read, which is an error all the same), and what this module makes of the flights it names."""
    found = PlayerNumbers(player)
    seqs = sorted((int(p[10:-5]) for p in files if re.match(r"^standings/[0-9]{6,9}\.pstd$", p)),
                  reverse=True)
    node = None
    for found.seq in seqs:
        data = files["standings/" + racestructure.standing_name(found.seq)]
        if racestructure.read_standing(data, player, found.seq)[0] is not None:
            node = saveparse.parse_sfs(data.decode("utf-8")).root.first("STANDING")
            break
        found.errors.append("his standing %d does not read" % found.seq)
    if node is None:
        found.errors.append("no standing of his reads")
        return found
    look = node.first("LOOK")
    found.name = (look.value("displayName") if look is not None else None) or player
    for row in racestructure._rows(node, "STATS", "S"):
        try:
            ut = row.value("ut")
            found.shared[row.value("id") or ""] = (
                int(row.value("r") or ""), float(row.value("v") or ""),
                None if ut is None else float(ut), row.value("recordingId") or "")
        except ValueError:
            found.errors.append("a number that does not read: %s" % row.value("id"))
    recordings: Dict[str, saveparse.SfsNode] = {}
    branches: List[saveparse.SfsNode] = []
    for row in racestructure._rows(node, "TREES", "TREE"):
        path = "payload/trees/%s.%s.cfg" % (row.value("id"), row.value("hash"))
        tree = saveparse.parse_sfs(files.get(path, b"").decode("utf-8", errors="replace"))
        mission = tree.root.first("RECORDING_TREE") if tree.ok else None
        if mission is None:
            found.errors.append("%s is not there or does not read" % path)
            continue
        recordings.update((r.value("recordingId") or "", r) for r in mission.nodes_named("RECORDING"))
        branches += mission.nodes_named("BRANCH_POINT")
    flights: List[Flight] = []
    for row in racestructure._rows(node, "RECORDINGS", "REC"):
        rec, tree = row.value("id") or "", recordings.get(row.value("id") or "")
        path = "payload/%s.%s.prec" % (rec, row.value("prec"))
        if tree is None or path not in files:
            found.errors.append("the flight %s is not whole" % rec)
            continue
        # A lane is a test tool itself, and a test game's board does not hold that against a flight.
        tools = [t for t in row.nodes_named("TOOL") if t.value("kind") != "TestTooling"]
        if row.first("UNCOUNTED") is not None or tools:
            # Up to where such a flight counts is another rule, which no lane with this block needs.
            found.errors.append("the flight %s does not count whole" % rec)
        try:
            stretches = read_stretches(files[path])
        except ValueError as exc:
            found.errors.append("%s: %s" % (path, exc))
            continue
        kind = ("kerbal" if tree.value("evaCrewName") else "debris" if _flag(tree, "isDebris")
                else "ship")
        flights.append(Flight(
            rec, float(row.value("startUT") or "nan"), float(row.value("endUT") or "nan"),
            bool(row.value("launchSite")), tree.value("recordedVesselGuid") or rec, kind,
            tree.value("parentAnchorRecordingId") is not None, tree.value("terminalState") or "",
            stretches))
    unknown = sorted({p.body for f in flights for s in f.stretches for p in s.places + s.orbits}
                     - set(WORLDS))
    if unknown:
        found.errors.append("no such world here: %s" % ", ".join(unknown))
    if found.errors:
        return found
    shown = {f.id: f for f in flights}
    docks, exits = [], 0
    for branch in branches:
        child = next((c for c in branch.values_named("childId") if c in shown), None)
        if child is None:
            continue
        parents = tuple(branch.values_named("parentId"))
        if branch.value("type") == _DOCK:
            docks.append((float(branch.value("ut") or "nan"), child, parents))
        elif branch.value("type") == _EVA:
            exits += any(shown[c].kind == "kerbal" for c in branch.values_named("childId")
                         if c in shown)
    _Player(flights, sorted(docks), exits, found).count()
    bare = sorted({p.body for f in flights if f.kind != "debris" for s in f.stretches if s.is_down
                   for p in s.places if WORLDS[p.body].air == 0})
    if bare:
        why = "down on %s, where the recorder's word says little" % ", ".join(bare)
        found.unjudged.update(dict.fromkeys(("landings", "peak", "lowest"), why))
    return found


def read_folder(folder_files: Mapping[str, bytes]) -> List[PlayerNumbers]:
    by_player: Dict[str, Dict[str, bytes]] = {}
    for path, data in folder_files.items():
        parts = path.replace("\\", "/").split("/", 2)
        if len(parts) == 3 and parts[0] == "players" and racefolder.PLAYER_ID_RE.match(parts[1]):
            by_player.setdefault(parts[1], {})[parts[2]] = data
    return [read_player(player, files) for player, files in sorted(by_player.items())]


# ---------------------------------------------------------------------------
# The game's numbers and holders against these.
# ---------------------------------------------------------------------------


def compare_player(player: PlayerNumbers) -> Tuple[List[str], int]:
    """``(what is wrong, how many rows were held against a value of this module)``."""
    wrong: List[str] = []
    judged = 0
    rows = set(player.own) | {r for r in player.shared if r.partition("/")[0] in COUNTED}
    for row in sorted(rows):
        entry = row.partition("/")[0]
        if entry in player.unjudged:
            continue
        unit = COUNTED[entry][0]
        mine, theirs = player.own.get(row), player.shared.get(row)
        if theirs is None:
            wrong.append("%s has no %s, the flights give %.3f at %.1f"
                         % (player.name, row, mine.value, mine.ut))
            continue
        judged += 1
        if mine is None:
            wrong.append("%s has %s = %r, the flights give none" % (player.name, row, theirs[1]))
        elif abs(theirs[1] - mine.value) > _step(unit, mine.value) * 1.5:
            wrong.append("%s has %s = %r, the flights give %.3f"
                         % (player.name, row, theirs[1], mine.value))
        elif unit != COUNT and theirs[2] is None:
            wrong.append("%s has %s with no date" % (player.name, row))
        elif unit != COUNT and abs(theirs[2] - mine.ut) > DATE_STEP:
            wrong.append("%s has %s at %.1f, the flights give %.1f"
                         % (player.name, row, theirs[2], mine.ut))
    return wrong, judged


def expected_holders(players: Sequence[PlayerNumbers]) -> Dict[str, Tuple[Tuple[str, ...], float]]:
    """Row id -> who holds it and with what, from everybody's shared rows: the newest rule, then the
    best value, then the earliest date; of one second all hold it."""
    out: Dict[str, Tuple[Tuple[str, ...], float]] = {}
    for row in {r for p in players for r in p.shared}:
        entry = row.partition("/")[0]
        if entry in TOTALS:
            continue
        have = [(p.player, p.shared[row]) for p in players if row in p.shared]
        newest = max(shared[0] for _, shared in have)
        have = [(who, s[1], s[2] or 0.0) for who, s in have if s[0] == newest]
        best = (min if entry in LEAST else max)(value for _, value, _ in have)
        have = [h for h in have if h[1] == best]
        first = min(math.floor(ut) for _, _, ut in have)
        out[row] = tuple(sorted(who for who, _, ut in have if math.floor(ut) == first)), best
    return out


_COMPARED_RE = re.compile(r"\[RaceStats\] Records compared: players=(\d+) .* held (.+?)\s*$", re.M)
_HELD_RE = re.compile(r"([^=@]+)=(p_[0-9a-f]{32}(?:,p_[0-9a-f]{32})*)@(\S+)(?: |$)")


def holders_in_log(log_text: str) -> Optional[Dict[str, Tuple[Tuple[str, ...], float]]]:
    """What the last board of the lane named; None with no board in the log, or one that does not
    read. A name of a row can hold a space (a resource, a world of a planet pack)."""
    lines = _COMPARED_RE.findall(log_text)
    if not lines:
        return None
    out: Dict[str, Tuple[Tuple[str, ...], float]] = {}
    held = lines[-1][1]
    at = len(held) if held == "none" else 0
    while at < len(held):
        match = _HELD_RE.match(held, at)
        if match is None:
            return None
        out[match.group(1)] = tuple(sorted(match.group(2).split(","))), float(match.group(3))
        at = match.end()
    return out


# ---------------------------------------------------------------------------
# The block and the row.
# ---------------------------------------------------------------------------


def stats_block(race_block: Any) -> Optional[Mapping]:
    block = race_block.get(STATS_BLOCK) if isinstance(race_block, Mapping) else None
    return block if isinstance(block, Mapping) else None


def armed(race_block: Any) -> bool:
    block = stats_block(race_block)
    return block is not None and block.get(GATING_KEY) is True


def _is_number(value: Any) -> bool:
    return isinstance(value, (int, float)) and not isinstance(value, bool) and math.isfinite(value)


def validate(block: Any, prefix: str) -> List[str]:
    """Errors of an ``[expectations.race.stats]`` table."""
    if not isinstance(block, Mapping):
        return ["%s must be a table" % prefix]
    errors = ["%s: unknown key %r (known: %s)" % (prefix, k, ", ".join(_KEYS))
              for k in sorted(map(str, block)) if k not in _KEYS]
    if not isinstance(block.get(GATING_KEY, False), bool):
        errors.append("%s.%s must be true or false" % (prefix, GATING_KEY))
    players = block.get(PLAYERS_KEY)
    if not isinstance(players, int) or isinstance(players, bool) or players < 1:
        errors.append("%s.%s says how many players must have shared numbers" % (prefix, PLAYERS_KEY))
    counted = block.get(COUNTED_KEY)
    if not isinstance(counted, list) or not counted or len(set(map(str, counted))) != len(counted):
        errors.append("%s.%s names the entries that somebody must have a number of, each once"
                      % (prefix, COUNTED_KEY))
    else:
        errors += ["%s.%s: %r is none this check works out (known: %s)"
                   % (prefix, COUNTED_KEY, name, ", ".join(sorted(COUNTED)))
                   for name in counted if name not in COUNTED]
    sane = block.get(SANE_KEY, {})
    if not isinstance(sane, Mapping):
        return errors + ["%s.%s must be a table of row = [least, most]" % (prefix, SANE_KEY)]
    for row, window in sane.items():
        if row.partition("/")[0] in COUNTED:
            errors.append("%s.%s: %r is worked out, a range would say less" % (prefix, SANE_KEY, row))
        elif not (isinstance(window, list) and len(window) == 2 and all(map(_is_number, window))
                  and window[0] <= window[1]):
            errors.append("%s.%s.%s must be [least, most], got %r" % (prefix, SANE_KEY, row, window))
    return errors


@dataclass(frozen=True)
class StatsResult:
    status: str
    gating: bool
    players: int = 0
    judged: int = 0                    # shared rows held against a value of this module
    holders: int = 0                   # records that the log and the rows name holders of
    mismatches: Tuple[str, ...] = ()
    errors: Tuple[str, ...] = ()
    unjudged: Tuple[str, ...] = ()

    @property
    def failed(self) -> bool:
        return self.gating and self.status == STATUS_FAIL

    @property
    def unevaluable(self) -> bool:
        return self.gating and self.status == STATUS_ERROR

    def to_dict(self) -> Dict[str, Any]:
        return {"status": self.status, "reason": "", "gating": self.gating,
                "players": self.players, "judged": self.judged, "holders": self.holders,
                "mismatches": list(self.mismatches), "errors": list(self.errors),
                "unjudged": list(self.unjudged)}


def evaluate(race_block: Any, folder_files: Optional[Mapping[str, bytes]],
             log_text: str) -> StatsResult:
    """The row over one lane: the shared folder as it was when the lane was done, and its log."""
    block = stats_block(race_block) or {}
    gating = armed(race_block)
    if folder_files is None:
        return StatsResult(STATUS_ERROR, gating, errors=("race folder snapshot not read",))
    players = read_folder(folder_files)
    errors = ["%s: %s" % (p.name or p.player, e) for p in players for e in p.errors]
    wrong: List[str] = []
    judged = 0
    for player in players:
        if not player.errors:
            more, rows = compare_player(player)
            wrong += more
            judged += rows
    counting = [p for p in players if p.shared]
    if len(counting) != block.get(PLAYERS_KEY, len(counting)):
        wrong.append("%d players shared numbers, declared %s" % (len(counting), block[PLAYERS_KEY]))
    for entry in block.get(COUNTED_KEY, ()):
        if not any(value.value > 0 for p in players for row, value in p.own.items()
                   if row.partition("/")[0] == entry and entry not in p.unjudged):
            errors.append("nobody's flights give a number of %s, so it was not checked" % entry)
    for row, (least, most) in block.get(SANE_KEY, {}).items():
        values = [(p.name, p.shared[row][1]) for p in players if row in p.shared]
        if not values:
            wrong.append("nobody has %s" % row)
        wrong += ["%s has %s = %r, sane is %r to %r" % (name, row, value, least, most)
                  for name, value in values if not least <= value <= most]
    expected, named = expected_holders(players), holders_in_log(log_text)
    if named is None:
        errors.append("the log has no line with the records compared that reads")
    else:
        for row in sorted(set(expected) | set(named)):
            if expected.get(row) != named.get(row):
                wrong.append("the board says %s is held by %s, the shared numbers say %s" % (
                    row, _told(named.get(row)), _told(expected.get(row))))
    # A number that is wrong is wrong whatever else could not be read.
    status = STATUS_FAIL if wrong else STATUS_ERROR if errors else STATUS_PASS
    return StatsResult(status, gating, len(counting), judged, len(named or ()), tuple(wrong),
                       tuple(errors), tuple("%s: %s (%s)" % (p.name, entry, why)
                                            for p in players for entry, why in p.unjudged.items()))


def _told(held: Optional[Tuple[Tuple[str, ...], float]]) -> str:
    return "nobody" if held is None else "%s with %r" % (",".join(held[0]), held[1])


def verdict_flags(result: StatsResult) -> Dict[str, bool]:
    return {FLAG_STATS: result.failed}
