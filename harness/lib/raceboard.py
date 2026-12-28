"""Pure board oracle of a race lane: who should hold each first, and does the game's board agree?

Multiplayer plan task T-51 (``docs/dev/plans/multiplayer/test-and-harness.md``); the
``raceBoardOracle`` verifier row, called by ``run.py``. Its rule is ``oracle.py``'s: what is
EXPECTED never comes from a number that Parsek worked out. It comes from

  - the moments stock itself awarded a milestone, which the game's log keeps as they happen
    (``hlib.MILESTONE_AWARD_LINE_RE``), each with the game clock of the event that announced it
    (the ``AddEvent: MilestoneAchieved`` line before it) and the player whose save was loaded;
    of a fly-by, the moment the ship crossed the border instead (the ``Fly-by noted`` line,
    whose ``crossed`` is the start of the orbit stock gave the ship there), because stock
    announces it at the end of a time step of up to half an hour under warp. Of one that
    happened with nobody flying the ship, the date the game shares it with (``Fly-by of a
    ship nobody was flying``): the recorded orbit gives it, and it may be a minute and more
    from the crossing, so two dates near each other are told apart only by the one the board
    has. This one date is Parsek's; who holds the row is still worked out here;
    Of what stock gives no funds for (a landing back at the space center, a green monolith), the
    announcing line alone;
  - the same moments of the lanes flown before, which the campaign runner hands on with the
    shared folder (``campaign.race_awards``), because a rival's flights are in another log;
  - ``LADDER``, this file's own copy of the ladder ``standard-1`` (a test holds it to the
    game's table).

A set of the ladder (all moons, flags on 5 worlds) is awarded by nobody: it is worked out here from the
moments of its parts.

The first of a row is the player with the earliest date, the later places follow by date and
get 75, 50 and 25 percent of its points, and what the ``ListHandles kind=board`` lines say is
held against that: who holds each row, that no other row is on the board, the places and points
of each row and each player's sum.

With ``final = true`` each reading is also held against the last ``Final board:`` line before it,
which the game writes from the date of the race's end on: the same holders at the same dates, a
share of every player who reached anything, and as winners the players with the highest sum.
Every player's save works that board out for itself, so the lanes in which each of them looks
at it pass only when all of them see one board. It is for a lane after the end when nothing was
flown since: the end date itself comes from no award.

What it cannot judge, so a lane that does it must not declare the block: a flight that was
taken back (a reload, a rewind, a Re-Fly), a date that does not score (a debug tool in a normal
game, uncounted parts, a flight after the end of the race, a game without retakes, a docking on the ground),
and a start folder that already holds flights of a committed fixture. The first is noticed (the clock of a mark runs
back behind an award, or stock awards one milestone twice) and reads ERROR; the others read as
a wrong board. The dates are the measured ones, good to a tenth of a second, so two players
are told apart from two seconds on; closer than that either may hold the row, or both.

Statuses: ``PASS``, ``FAIL`` (the board differs), ``VACUOUS`` (nobody had reached anything at
any reading) and ``ERROR`` (the log does not say enough). With ``empty = true``, for flights that
reach no row, a board nobody is on is the ``PASS``, and a row anybody reached the ``FAIL``. ASCII only; stdlib only.
"""

from __future__ import annotations

import re
from dataclasses import dataclass, field
from typing import Any, Dict, List, Mapping, Optional, Sequence, Tuple

import hlib

BOARD_BLOCK = "board"
GATING_KEY = "gating"
READINGS_KEY = "readings"
FINAL_KEY = "final"
EMPTY_KEY = "empty"
ROW_NAME = "raceBoardOracle"
FLAG_BOARD = "race_board_mismatch"

STATUS_PASS = "PASS"
STATUS_FAIL = "FAIL"
STATUS_VACUOUS = "VACUOUS"
STATUS_ERROR = "ERROR"

LADDER_ID = "standard-1"
# An event line gives its date with one decimal, and the game shares a row within a second.
DATE_ROUNDING_SECONDS = 0.1
TOO_CLOSE_SECONDS = 2.0

# ---------------------------------------------------------------------------
# The ladder
# ---------------------------------------------------------------------------

_KERBIN = (("ReachedSpace", 16), ("Kerbin/Orbit", 24), ("Kerbin/Spacewalk", 12),
           ("Kerbin/Rendezvous", 24), ("Kerbin/Docking", 5), ("Kerbin/ReturnFromOrbit", 24))

_STEPS = (("Flyby",), ("Orbit",), ("Landing", "Splashdown"), ("SurfaceEVA", "FlagPlant"),
          ("ReturnFromOrbit",), ("ReturnFromSurface",))

# The points of _STEPS at each body; None: not on the ladder.
_BODIES = (("Mun", 26, 25, 31, 12, 25, 31), ("Minmus", 29, 28, 35, 14, 28, 35),
           ("Moho", 56, 54, 67, 27, 54, 67), ("Eve", 44, 42, 53, 21, 42, 79),
           ("Gilly", 50, 48, 60, 24, 48, 60), ("Duna", 44, 42, 53, 21, 42, 79),
           ("Ike", 44, 42, 53, 21, 42, 53), ("Dres", 50, 48, 60, 24, 48, 60),
           ("Jool", 50, 48, None, None, 48, None), ("Laythe", 62, 60, 74, 30, 60, 112),
           ("Vall", 62, 60, 74, 30, 60, 74), ("Tylo", 62, 60, 74, 30, 60, 74),
           ("Bop", 62, 60, 74, 30, 60, 74), ("Pol", 62, 60, 74, 30, 60, 74),
           ("Eeloo", 74, 71, 89, 36, 71, 89))


# The extra entries: what counts as an anomaly of a world, and what the first one there is worth.
_ANOMALIES = {
    "Kerbin": (5, ("KSC2", "UFO", "Pyramids", "Monolith01", "Monolith02", "Randolith",
                   "Anniversary1", "Anniversary2")),
    "Mun": (17, ("ArmstrongMemorial", "UFO", "RockArch00", "RockArch01", "RockArch02", "Monolith00",
                 "Monolith01", "Monolith02", "Randolith")),
    "Minmus": (19, ("Monolith00", "Randolith")),
    "Moho": (36, ("Randolith",)),
    "Eve": (28, ("Randolith",)),
    "Gilly": (32, ("Randolith",)),
    "Duna": (28, ("Pyramid", "MSL", "Face", "Randolith", "Anniversary4")),
    "Ike": (28, ("Randolith", "Anniversary5")),
    "Dres": (32, ("Randolith", "Anniversary6")),
    "Laythe": (40, ("Randolith", "Anniversary7")),
    "Vall": (40, ("Icehenge", "Randolith")),
    "Tylo": (40, ("Cave", "Randolith")),
    "Bop": (40, ("DeadKraken", "Randolith")),
    "Pol": (40, ("Randolith",)),
    "Eeloo": (47, ("Randolith", "Anniversary3")),
}
_HOME_LANDINGS = ("KSCLanding", "RunwayLanding", "LaunchPadLanding")
_HOME_LANDING_POINTS = 5
_MOONS = {"Kerbin": (35, ("Mun", "Minmus")), "Jool": (74, ("Laythe", "Vall", "Tylo", "Bop", "Pol"))}
_FLAGS = ((5, 21), (10, 30), (14, 36))


@dataclass(frozen=True)
class LadderRow:
    """``name`` or else ``ids[0]`` names the row; any of ``ids`` reaches it. A set has no ``ids``: ``needed`` of
    its ``parts`` complete it, each reached by any of the part's ids."""
    ids: Tuple[str, ...]
    points: int
    name: str = ""
    parts: Tuple[Tuple[str, ...], ...] = ()
    needed: int = 0

    @property
    def row_id(self) -> str:
        return self.name or self.ids[0]


def _extra_entries(world: str) -> List[LadderRow]:
    rows = []
    if world in _ANOMALIES:
        points, names = _ANOMALIES[world]
        rows.append(LadderRow(tuple("POI%s%s" % (world, n) for n in names), points, world + "/Anomaly"))
    if world == "Kerbin":
        rows += [LadderRow((name,), _HOME_LANDING_POINTS, "Kerbin/" + name) for name in _HOME_LANDINGS]
    if world in _MOONS:
        points, moons = _MOONS[world]
        rows.append(LadderRow((), points, world + "/AllMoons",
                              tuple((m + "/Landing", m + "/Splashdown") for m in moons), len(moons)))
    if world == "Kerbin":
        flags = tuple((body + "/FlagPlant",) for body, *points in _BODIES if points[3] is not None)
        rows += [LadderRow((), points, "Kerbin/Flags%d" % n, flags, n) for n, points in _FLAGS]
    return rows


def _build_ladder() -> Tuple[LadderRow, ...]:
    rows = [LadderRow((row_id,), points) for row_id, points in _KERBIN] + _extra_entries("Kerbin")
    for body, *points in _BODIES:
        rows += [LadderRow(tuple("%s/%s" % (body, name) for name in names), worth)
                 for names, worth in zip(_STEPS, points) if worth is not None]
        rows += _extra_entries(body)
    return tuple(rows)


LADDER = _build_ladder()
_ROW_OF: Dict[str, LadderRow] = {i: row for row in LADDER for i in row.ids}
_ROW_NAMED: Dict[str, LadderRow] = {row.row_id: row for row in LADDER}
# Stock completes these without funds, science or reputation, so no award line follows the event.
_WITHOUT_PAY = frozenset(_HOME_LANDINGS) | {i for i in _ROW_OF if i.endswith("Randolith")}


def row_id(milestone: str) -> Optional[str]:
    """The row a stock milestone reaches, None for one that is on no row."""
    row = _ROW_OF.get(milestone)
    return row.row_id if row is not None else None


def row_points(row: str, place: int = 1) -> int:
    """100, 75, 50 or 25 percent of the points of the row with this id, a half up."""
    return (_ROW_NAMED[row].points * (5 - place) + 2) // 4


# ---------------------------------------------------------------------------
# What the log says
# ---------------------------------------------------------------------------

_GATE_RE = re.compile(r"\[Race\] Gate: race save raceId=\S+ playerId=(?P<player>\S+) ")
_NO_RACE_RE = re.compile(r"\[Race\] Gate: (?:not a race save|cleared at main menu)")
_EVENT_RE = re.compile(r"AddEvent: MilestoneAchieved key='(?P<id>[^']+)' tag='[^']*' "
                       r"ut=(?P<ut>-?[0-9]+(?:\.[0-9]+)?)")
_FLYBY_RE = re.compile(r"\[FactCapture\] Fly-by noted: id=(?P<id>\S+) ut=\S+ "
                       r"crossed=(?P<ut>-?[0-9]+(?:\.[0-9]+)?) ")
# Its flight is <none> while nothing shows the fly-by, and then the date does not score.
_SHARED_FLYBY_RE = re.compile(r"\[RaceExport\] Fly-by of a ship nobody was flying: id=(?P<id>\S+) "
                              r"reported=\S+ date=(?P<ut>-?[0-9]+(?:\.[0-9]+)?) flight=(?!<none>)\S+ ")
_MARK_RE = re.compile(r"MISSIONMARK label=(?P<label>.*?) ut=(?P<ut>\S+)")
_BOARD_RE = re.compile(r"listhandles kind=board count=(?P<count>\d+) truncated=\S+ "
                       r"ladder=(?P<ladder>\S+) testGame=\S+ players=(?P<players>\d+) held=\d+")
_PLAYER_RE = re.compile(r"listhandles board player index=\d+ id=(?P<id>\S+) name='(?P<name>.*?)' "
                        r"seq=\d+ points=(?P<points>\S+) held=(?P<held>\d+)")
_ROW_RE = re.compile(r"listhandles board row index=\d+ id=(?P<id>\S+) holders=(?P<holders>\S+) "
                     r"names='.*?' ut=\S+ points=(?P<points>\S+) marks='.*?' later=(?P<later>\S+)")
NOBODY = "none"
_FINAL_RE = re.compile(r"\[RaceBoard\] Final board: winners=(?P<winners>\S+) cutoffs=(?P<cutoffs>\S*) "
                       r"held(?P<held>(?: \S+=\S+@-?[0-9]+)*)\s*$")
_FINAL_HEAD = "[RaceBoard] Final board: "


@dataclass(frozen=True)
class Award:
    """Stock awarded ``milestone`` to ``player`` at ``ut`` (None: the log has no date for it)."""
    player: str
    milestone: str
    ut: Optional[float]

    def to_dict(self) -> Dict[str, Any]:
        return {"player": self.player, "milestone": self.milestone, "ut": self.ut}


@dataclass
class Reading:
    """The board the log shows before the mark ``label``."""
    label: str
    known: Tuple[Award, ...]                  # everything awarded by then
    ladder: str = ""
    count: int = 0
    player_count: int = 0
    players: Dict[str, Tuple[str, str, int]] = field(default_factory=dict)  # id -> name, points, held
    rows: Dict[str, Tuple[Tuple[str, ...], str]] = field(default_factory=dict)  # id -> holders, points
    later: Dict[str, str] = field(default_factory=dict)  # id -> "player:place:points,..." or none
    line: int = 0                             # where the board and each row stand in the log
    row_lines: Dict[str, int] = field(default_factory=dict)
    final: str = ""                           # the last "Final board:" line before it


def awards_from(value: Any) -> Optional[Tuple[Award, ...]]:
    """Handed-over awards as ``Award.to_dict`` wrote them; None for anything else."""
    if not isinstance(value, (list, tuple)):
        return None
    out = []
    for row in value:
        if not isinstance(row, Mapping) or not isinstance(row.get("player"), str) \
                or row.get("milestone") not in _ROW_OF \
                or isinstance(row.get("ut"), bool) or not isinstance(row.get("ut"), (int, float)):
            return None
        out.append(Award(row["player"], row["milestone"], float(row["ut"])))
    return tuple(out)


def read_log(log_text: str, handed: Sequence[Award], labels: Sequence[str]
             ) -> Tuple[Tuple[Award, ...], Dict[str, Reading], List[str]]:
    """``(every award known at the end, the readings by label, what the log leaves unsure)``."""
    awards: List[Award] = list(handed)
    readings: Dict[str, Reading] = {}
    errors: List[str] = []
    player: Optional[str] = None
    dates: Dict[str, float] = {}
    crossings: Dict[str, float] = {}
    board: Optional[Reading] = None
    final = ""

    def award_now(milestone: str, ut: Optional[float]) -> None:
        if ut is None:
            errors.append("%s of %s has no date in the log" % (milestone, player))
        if any(a.player == player and a.milestone == milestone for a in awards):
            errors.append("stock awarded %s to %s twice: the first was taken back"
                          % (milestone, player))
        awards.append(Award(player, milestone, ut))

    for index, line in enumerate((log_text or "").splitlines()):
        m = _GATE_RE.search(line)
        if m or _NO_RACE_RE.search(line):
            if player != (m.group("player") if m else None):
                final = ""
            player = m.group("player") if m else None
            dates, crossings = {}, {}
            continue
        m = _FLYBY_RE.search(line)
        if m:
            crossings[m.group("id")] = float(m.group("ut"))
            continue
        m = _SHARED_FLYBY_RE.search(line)
        if m:
            awards = [Award(a.player, a.milestone, float(m.group("ut")))
                      if (a.player, a.milestone) == (player, m.group("id")) else a for a in awards]
            continue
        m = _EVENT_RE.search(line)
        if m:
            if m.group("id") in _WITHOUT_PAY:
                if player is not None:
                    award_now(m.group("id"), float(m.group("ut")))
                continue
            dates[m.group("id")] = float(m.group("ut"))
            continue
        m = hlib.MILESTONE_AWARD_LINE_RE.search(line)
        if m:
            milestone = m.group("id")
            if player is None or milestone not in _ROW_OF:
                continue
            announced = dates.pop(milestone, None)
            award_now(milestone, crossings.pop(milestone, announced))
            continue
        if _FINAL_HEAD in line:
            final = line
            continue
        m = _BOARD_RE.search(line)
        if m:
            board = Reading("", tuple(awards), m.group("ladder"), int(m.group("count")),
                            int(m.group("players")), line=index, final=final)
            continue
        if board is not None:
            m = _PLAYER_RE.search(line)
            if m:
                board.players[m.group("id")] = (m.group("name"), m.group("points"),
                                                int(m.group("held")))
                continue
            m = _ROW_RE.search(line)
            if m:
                holders = m.group("holders")
                board.row_lines[m.group("id")] = index
                board.later[m.group("id")] = m.group("later")
                board.rows[m.group("id")] = (
                    () if holders == NOBODY else tuple(holders.split(",")), m.group("points"))
                continue
        m = _MARK_RE.search(line)
        if m:
            label = m.group("label")
            if label in labels and label not in readings:
                if board is None:
                    errors.append("no board was read before the mark %s" % label)
                else:
                    board.label = label
                    readings[label] = board
            board = None
            errors += _taken_back(awards, player, label, m.group("ut"))
    errors += ["the log has no mark %s" % label for label in labels
               if label not in readings and "no board was read before the mark %s" % label
               not in errors]
    return tuple(awards), readings, errors


def _taken_back(awards: Sequence[Award], player: Optional[str], label: str, ut: str) -> List[str]:
    try:
        clock = float(ut) + DATE_ROUNDING_SECONDS
    except ValueError:                        # no game loaded: "none"
        return []
    return ["at the mark %s the clock of %s is back before their %s"
            % (label, a.player, a.milestone)
            for a in awards if a.player == player and a.ut is not None and a.ut > clock]


# ---------------------------------------------------------------------------
# The board that should be
# ---------------------------------------------------------------------------


def _order(awards: Sequence[Award]) -> Dict[str, List[Tuple[str, float]]]:
    """By row, everybody who reached it with their earliest date, the earliest first."""
    rows: Dict[str, Dict[str, float]] = {}
    for a in awards:
        if a.ut is None:
            continue
        row = rows.setdefault(_ROW_OF[a.milestone].row_id, {})
        row[a.player] = min(a.ut, row.get(a.player, a.ut))
    for ladder_row in LADDER:
        for player in sorted({a.player for a in awards}) if ladder_row.parts else ():
            done = _set_date(ladder_row, [a for a in awards if a.player == player and a.ut is not None])
            if done is not None:
                rows.setdefault(ladder_row.row_id, {})[player] = done
    return {row_id: sorted(dates.items(), key=lambda kv: (kv[1], kv[0]))
            for row_id, dates in rows.items()}


def _set_date(row: LadderRow, awards: Sequence[Award]) -> Optional[float]:
    """When one player completed a set: the date of the part that made the number; None before that."""
    dates = [min(found) for found in ([a.ut for a in awards if a.milestone in part] for part in row.parts)
             if found]
    return sorted(dates)[row.needed - 1] if len(dates) >= row.needed else None


def expected_holders(awards: Sequence[Award]) -> Dict[str, Tuple[str, ...]]:
    """By row, the player with the earliest date; more than one when others are too close
    to it to say."""
    return {row_id: tuple(p for p, ut in dates if ut - dates[0][1] < TOO_CLOSE_SECONDS)
            for row_id, dates in _order(awards).items()}


def expected_places(awards: Sequence[Award]) -> Dict[str, Optional[Tuple[str, ...]]]:
    """By row, everybody who reached it in the order of their places; None when two of them are
    too close to say."""
    return {row_id: None if any(b[1] - a[1] < TOO_CLOSE_SECONDS for a, b in zip(dates, dates[1:]))
            else tuple(p for p, _ in dates) for row_id, dates in _order(awards).items()}


def expected_sums(awards: Sequence[Award]) -> Optional[Dict[str, int]]:
    """The points of everybody who reached anything; None when two are too close on a row."""
    sums: Dict[str, int] = {}
    for row_id, places in expected_places(awards).items():
        if places is None:
            return None
        for place, player in enumerate(places, 1):
            sums[player] = sums.get(player, 0) + row_points(row_id, place)
    return sums


def _points(value: float) -> str:
    return "%.2f" % value


def check_reading(reading: Reading) -> Tuple[List[str], List[str]]:
    """``(mismatches, errors)`` of one reading of the board."""
    where = "%s: " % reading.label
    if reading.ladder != LADDER_ID:
        return [], [where + "the board has the ladder %r, not %r" % (reading.ladder, LADDER_ID)]
    if (len(reading.rows), len(reading.players)) != (reading.count, reading.player_count):
        return [], [where + "the board says %d rows and %d players, the log has %d and %d"
                    % (reading.count, reading.player_count, len(reading.rows),
                       len(reading.players))]
    out: List[str] = []

    def named(player: str) -> str:
        return "%s (%s)" % (reading.players[player][0], player) if player in reading.players \
            else player

    expected = expected_holders(reading.known)
    places = expected_places(reading.known)
    firsts = dict.fromkeys(reading.players, 0)
    for row_id, able in expected.items():
        points = _ROW_NAMED[row_id].points
        should = " or ".join(map(named, able))
        if row_id not in reading.rows:
            out.append(where + "%s is not on the board, %s reached it" % (row_id, should))
            continue
        holders, share = reading.rows[row_id]
        if not holders or not set(holders) <= set(able):
            out.append(where + "%s is held by %s, should be %s"
                       % (row_id, " and ".join(map(named, holders)) or "nobody", should))
        elif len(able) == 1 and share != _points(points):
            out.append(where + "%s gives %s, the ladder says %s" % (row_id, share, _points(points)))
        if len(able) == 1 and able[0] in firsts:
            firsts[able[0]] += 1
        order = places[row_id]
        if order is not None:
            later = ["%s:%d:%s" % (p, n, _points(row_points(row_id, n)))
                     for n, p in enumerate(order, 1) if n > 1]
            if sorted(later) != sorted(x for x in reading.later[row_id].split(",") if x != NOBODY):
                out.append(where + "%s has the later places %s, should have %s"
                           % (row_id, reading.later[row_id], ",".join(later) or NOBODY))
    for row_id, (holders, _) in reading.rows.items():
        if row_id not in expected:
            out.append(where + "%s is on the board as held by %s, and stock awarded it to nobody"
                       % (row_id, " and ".join(map(named, holders)) or "nobody"))
    sums = expected_sums(reading.known)
    if sums is not None:
        for player, (_, points, held) in reading.players.items():
            if (points, held) != (_points(sums.get(player, 0)), firsts[player]):
                out.append(where + "%s has %s points and %d firsts, should have %s and %d"
                           % (named(player), points, held, _points(sums.get(player, 0)),
                              firsts[player]))
    return out, []


def expected_winners(awards: Sequence[Award]) -> Tuple[str, ...]:
    """Everybody with the highest sum of points, for a board whose places can be told."""
    sums = expected_sums(awards) or {}
    return tuple(sorted(p for p, n in sums.items() if n == max(sums.values())))


def check_final(reading: Reading) -> Tuple[List[str], List[str]]:
    """``(mismatches, errors)`` of the final board the game had before one reading."""
    where = "%s: the final board " % reading.label
    if not reading.final:
        return [where + "was not written: the race has not ended for this save"], []
    m = _FINAL_RE.search(reading.final)
    if not m:
        return [], [where + "does not read: %s" % reading.final]
    expected = expected_holders(reading.known)
    if expected_sums(reading.known) is None:
        return [], [where + "cannot be judged: two players reached one row within %.0f seconds"
                    % TOO_CLOSE_SECONDS]
    dates = {row_id: reached[0][1] for row_id, reached in _order(reading.known).items()}
    out: List[str] = []
    held: Dict[str, str] = {}
    for item in m.group("held").split():
        row_id, _, rest = item.partition("=")
        holder, _, ut = rest.rpartition("@")
        held[row_id] = holder
        should = expected.get(row_id, (NOBODY,))[0]
        if holder != should:
            out.append(where + "has %s for %s, should be %s" % (holder, row_id, should))
        elif not -DATE_ROUNDING_SECONDS <= dates[row_id] - float(ut) <= 1 + DATE_ROUNDING_SECONDS:
            out.append(where + "has %s at UT %s, stock awarded it at %.1f"
                       % (row_id, ut, dates[row_id]))
    out += [where + "has nobody for %s, should be %s" % (row_id, able[0])
            for row_id, able in expected.items() if row_id not in held]
    winners = tuple(sorted(m.group("winners").split(",")))
    should_win = expected_winners(reading.known) or (NOBODY,)
    if winners != should_win:
        out.append(where + "says that %s won, should be %s"
                   % (" and ".join(winners), " and ".join(should_win)))
    counted = {c.split(":")[0] for c in m.group("cutoffs").split(",")}
    out += [where + "counts no share of %s" % player
            for player in sorted({a.player for a in reading.known} - counted)]
    return out, []


# ---------------------------------------------------------------------------
# The spec block and the row
# ---------------------------------------------------------------------------


def board_block(race_block: Any) -> Optional[Mapping]:
    """The ``board`` table of an ``[expectations.race]`` table, None when it has none."""
    block = race_block.get(BOARD_BLOCK) if isinstance(race_block, Mapping) else None
    return block if isinstance(block, Mapping) else None


def armed(race_block: Any) -> bool:
    block = board_block(race_block)
    return block is not None and block.get(GATING_KEY) is True


def validate(block: Any, prefix: str, steps: Sequence[Any]) -> List[str]:
    """Errors of an ``[expectations.race.board]`` table: each reading is the mark of a
    ``MissionMark`` step with a ``ListHandles kind=board`` step since the mark before it."""
    if not isinstance(block, dict):
        return ["%s must be a table" % prefix]
    known = (GATING_KEY, READINGS_KEY, FINAL_KEY, EMPTY_KEY)
    errors = ["%s: unknown key %r (known: %s)" % (prefix, k, ", ".join(known))
              for k in sorted(map(str, block)) if k not in known]
    errors += ["%s.%s must be true or false, got %r" % (prefix, key, block[key])
               for key in (GATING_KEY, FINAL_KEY, EMPTY_KEY) if not isinstance(block.get(key, False), bool)]
    if block.get(FINAL_KEY) is True and block.get(EMPTY_KEY) is True:
        errors.append("%s: a final board has winners, so it is not empty" % prefix)
    labels = block.get(READINGS_KEY)
    if not isinstance(labels, list) or not labels or not all(isinstance(x, str) for x in labels) \
            or len(set(labels)) != len(labels):
        return errors + ["%s.%s names the marks whose board is judged, each once"
                         % (prefix, READINGS_KEY)]
    read, marks = False, {}
    for step in steps:
        if not isinstance(step, Mapping):
            continue
        args = step.get("args") if isinstance(step.get("args"), Mapping) else {}
        if step.get("cmd") == "ListHandles" and args.get("kind") == "board":
            read = True
        elif step.get("cmd") == "MissionMark":
            marks.setdefault(args.get("label"), read)
            read = False
    for label in labels:
        if label not in marks:
            errors.append("%s.%s: no MissionMark step has the label %r"
                          % (prefix, READINGS_KEY, label))
        elif not marks[label]:
            errors.append("%s.%s: no ListHandles kind=board step between the mark %r and the "
                          "one before it" % (prefix, READINGS_KEY, label))
    return errors


@dataclass(frozen=True)
class BoardResult:
    status: str
    gating: bool
    readings: Tuple[str, ...] = ()
    judged: int = 0                           # rows somebody had reached, over all readings
    mismatches: Tuple[str, ...] = ()
    errors: Tuple[str, ...] = ()
    awards: Tuple[Award, ...] = ()            # handed over and this lane's own: the next lane's
    handed: Tuple[Award, ...] = ()

    @property
    def failed(self) -> bool:
        return self.gating and self.status == STATUS_FAIL

    @property
    def unevaluable(self) -> bool:
        return self.gating and self.status in (STATUS_ERROR, STATUS_VACUOUS)

    def to_dict(self) -> Dict[str, Any]:
        return {"status": self.status, "reason": "", "gating": self.gating,
                "readings": list(self.readings), "judged": self.judged,
                "mismatches": list(self.mismatches), "errors": list(self.errors),
                "handed": [a.to_dict() for a in self.handed],
                "awards": [a.to_dict() for a in self.awards if a.ut is not None]}


def board_oracle(race_block: Any, log_text: str, handed: Any) -> BoardResult:
    """The row over one lane's log. ``handed``: the awards of the lanes flown before, ``()``
    for a lane that starts the race, None when they did not come with its shared folder."""
    block = board_block(race_block) or {}
    gating = armed(race_block)
    labels = tuple(block.get(READINGS_KEY) or ())
    before = awards_from(handed)
    if before is None:
        return BoardResult(STATUS_ERROR, gating, errors=(
            "what stock awarded in the lanes before was not handed over",))
    awards, readings, errors = read_log(log_text, before, labels)
    mismatches: List[str] = []
    judged = 0
    empty = block.get(EMPTY_KEY) is True
    for label in labels:
        if label in readings:
            reached = sorted(expected_holders(readings[label].known))
            if empty and reached:
                mismatches.append("%s: %s reached in a game declared to reach nothing"
                                  % (label, ", ".join(reached)))
            wrong, unsure = check_reading(readings[label])
            if block.get(FINAL_KEY) is True:
                more = check_final(readings[label])
                wrong, unsure = wrong + more[0], unsure + more[1]
            mismatches += wrong
            errors += unsure
            judged += len(expected_holders(readings[label].known))
    # What the log leaves unsure is unsure on both sides, so it is not a wrong board.
    status = STATUS_ERROR if errors else STATUS_FAIL if mismatches \
        else STATUS_PASS if judged or empty else STATUS_VACUOUS
    return BoardResult(status, gating, tuple(l for l in labels if l in readings), judged,
                       tuple(mismatches), tuple(errors), awards, before)


def verdict_flags(result: BoardResult) -> Dict[str, bool]:
    return {FLAG_BOARD: result.failed}
