"""The race campaign's specs, generated from the scripted career's (pure, multiplayer T-50).

A schedule table (``harness/campaigns/schedules/<name>.toml``) says which player flies
which CS stages on which day of one race of two to four players. ``generate`` turns it and
the CS specs into the text of one spec per lane (``RCA-k`` for the first player, ``RCB-k``
for the second; ``<prefix>a<k>``, ``<prefix>b<k>`` in a schedule with a ``prefix``) and of
the ladder ``tools/campaign_runner.py`` flies them by. Nothing of a CS spec is written
down here: its steps, mission parameters, counts and log patterns are read as they are, so
a pin that moves there moves here with the next ``tools/build_race_campaign.py``, and
``test_race_campaign.py`` reds until then.

What a lane adds to its CS stage:

- the race: its shared folder (the start folder, the one an earlier lane left, or those of
  several put together) and the player's overlay;
- two exchanges with the folder, one after the load and one after the flight's commit, each
  with the board read back and a mark (``<lane>-synced``, ``<lane>-shared``); and a last
  exchange before the save, so that no copy is cut off by the quit;
- the launch day: a warp in the Space Center to an exact time, before the first editor visit;
- the holders those boards must show, which follow from the days: the earliest has the row;
- in a schedule with an end date (``ends``), that date: far off for the lanes that fly, and
  reached for the ones after them that look, which must show the final board.

Stdlib only. Nothing here reads a file, a clock or an environment variable.
"""

import re
from collections import Counter
from dataclasses import dataclass, field
from typing import Any, Dict, List, Mapping, Optional, Sequence, Tuple

import campaign
import hlib
import raceboard

SCHEDULE_SCHEMA = 1
SCHEDULES_DIRNAME = "schedules"
TOOL = "tools/build_race_campaign.py"

SCHEDULE_KEYS = ("schema", "name", "description", "startFolder", "overlay", "harvest", "player",
                 "lane", "prefix", "ends")
PLAYER_KEYS = ("name", "id", "slot")
JOIN_LOOK_KEY = "joinLook"
LANE_KEYS = ("id", "player", "from", "flies", "day", "second", "folder", "takes", "gate", "status",
             "look", "countSlack", "armStructure", "scienceLeft", "recoverScience")
LOOK_KEYS = ("lane", "after")

FOLDER_START = "start"
END_FAR_OFF = "2099-12-31T00:00:00Z"
GATE_SYNCED = "synced"
GATE_SHARED = "shared"
GATES = (GATE_SYNCED, GATE_SHARED)
RECOVER_FLOOR = "recoverMinScienceGain"
# What a lane covers, by the mode its harvest must find.
MODE_COVERS = {"CAREER": (["career"], ["campaign"]),
               "SCIENCE_SANDBOX": (["science-mode"], ["campaign", "science-game"])}

KERBIN_DAY_SECONDS = 21600
SHORT_ID_LENGTH = 8          # RaceIds.ShortLength
# The rows of the ladder standard-1 a campaign flight can reach (LadderStandard1.cs); a CS
# flight's other achievements (Mun/ReturnFromFlyBy, Mun/Spacewalk) are no rows.
_ROW_RE = re.compile(r"^(?:ReachedSpace|Kerbin/(?:Orbit|Spacewalk|ReturnFromOrbit)|"
                     r"(?:Mun|Minmus)/(?:Flyby|Orbit|Landing|SurfaceEVA|ReturnFromOrbit|"
                     r"ReturnFromSurface))$")
_PREFIX_RE = re.compile(r"^RACE-[0-9]+$")
_AWARD_RE = re.compile(r"Milestone enriched: '([A-Za-z/]+)'")
_PLAYER_ID_RE = re.compile(r"^p_[0-9a-f]{32}$")

# A batch line of a lane that has not flown pins its total alone (harness/README.md).
BATCH_SPLIT_RE = re.compile(r"passed=\d+ failed=0 skipped=\d+ (?=category=)")
# Nor what is left of the science after a node: a flight on another day, from another site, earns
# a little more or less.
SCIENCE_LEFT_RE = re.compile(r"(?<=observedAfter=science=)\d+\\\.\d+")
# Where a capsule comes down hangs on the day of the flight, so a player whose flyby ended on land
# reaches this one with a later flight.
SPLASHDOWN_FORBIDDEN = "|Kerbin/Splashdown"
# The other way round: a CS flight that is the first to reach water, or lands dry. Away from the stock
# site an earlier flight may have been the first, and then a wet landing writes no milestone either.
DRY_LANDING, ANY_LANDING = " situation=LANDED ", " situation=(?:LANDED|SPLASHED) "

SYNC_BUDGET = 120
WARP_BUDGET = 180
LOOK_BUDGET = 900            # a turn without a flight: the load, one exchange, the save, the quit
LEAD_IN_VERBS = ("LoadGame", "SetSetting")


class ScheduleError(ValueError):
    """A schedule that cannot be generated from (every problem named)."""


@dataclass(frozen=True)
class Player:
    name: str
    player_id: str
    slot: int
    # The look of a player who is not in the start folder: they join with their first lane.
    join_look: Optional[int] = None

    @property
    def short(self) -> str:
        return self.player_id[:SHORT_ID_LENGTH]


@dataclass(frozen=True)
class Lane:
    lane_id: str
    player: Player
    sources: Tuple[str, ...]
    day: int
    second: int
    folders: Tuple[str, ...]     # the earlier lanes whose shared folders it starts from; (): the start folder
    takes: Tuple[str, ...]
    gate: str
    status: str
    look_lane: str = ""
    look_after: int = 0
    count_slack: int = 0
    flies: bool = True           # False: the turn only exchanges and looks at the board
    arm_structure: bool = False  # the structure facets gate, not only report
    science_left: float = None   # after the node, where the flights before earn other than the stage's own save holds
    recover_science: float = None   # the least the recovery must pay, where the stage's own floor would take a repeat for a first

    @property
    def short(self) -> str:
        """``RCA-1`` of ``RCA-1-first-orbit``, ``RACE-34a1`` of ``RACE-34a1-first-orbit``."""
        return "-".join(self.lane_id.split("-")[:2])

    @property
    def mark(self) -> str:
        return self.short.replace("-", "").lower()

    @property
    def unflown(self) -> bool:
        return "NEVER FLOWN" in self.status

    @property
    def launch_ut(self) -> int:
        return (self.day - 1) * KERBIN_DAY_SECONDS + self.second


@dataclass(frozen=True)
class Schedule:
    name: str
    description: str
    start_folder: str
    overlay: str
    harvest: Dict[str, Any]
    players: Tuple[Player, ...]
    lanes: Tuple[Lane, ...]
    ends: bool = False           # the race has an end date, reached when all have flown

    def lane(self, lane_id: str) -> Optional[Lane]:
        return next((l for l in self.lanes if l.lane_id == lane_id), None)

    def before(self, lane: Lane) -> Tuple[Lane, ...]:
        """The lanes whose flights are in the folder ``lane`` starts from, in the order of the
        table."""
        return lanes_before(self.lanes, lane)

    def players_with(self, lane: Lane) -> Tuple[Player, ...]:
        """Who is in the race once ``lane`` has begun: the start folder's players and those who
        joined by then."""
        came = {l.player.name for l in self.before(lane)} | {lane.player.name}
        return tuple(p for p in self.players if p.join_look is None or p.name in came)


def lanes_before(lanes: Sequence[Lane], lane: Lane) -> Tuple[Lane, ...]:
    ids, by_id = list(lane.folders), {l.lane_id: l for l in lanes}
    for lane_id in ids:                  # grows as it goes
        ids += [f for f in by_id[lane_id].folders if f not in ids]
    return tuple(l for l in lanes if l.lane_id in ids)


@dataclass(frozen=True)
class BoardView:
    """What one lane's boards must show, and which rows change hands before each."""
    synced: Dict[str, Player] = field(default_factory=dict)
    synced_changes: Tuple[Tuple[str, Optional[Player], Player], ...] = ()
    shared: Dict[str, Player] = field(default_factory=dict)
    shared_changes: Tuple[Tuple[str, Optional[Player], Player], ...] = ()
    synced_places: Dict[str, Tuple[Player, ...]] = field(default_factory=dict)  # row -> 1st, 2nd, ...
    shared_places: Dict[str, Tuple[Player, ...]] = field(default_factory=dict)


# ---------------------------------------------------------------------------
# The schedule
# ---------------------------------------------------------------------------


def parse_schedule(obj: Any, specs_by_id: Mapping[str, Dict]) -> Schedule:
    """The schedule of a ``campaigns/schedules/<name>.toml`` table, checked against the CS
    specs. Raises ScheduleError naming every problem."""
    if not isinstance(obj, dict):
        raise ScheduleError("a schedule is a TOML table")
    problems: List[str] = []

    def keys(table: Dict, known: Sequence[str], where: str) -> None:
        problems.extend("%s: unknown key %r (known: %s)" % (where, k, ", ".join(known))
                        for k in table if k not in known)

    def rows(name: str) -> List[Dict]:
        value = obj.get(name)
        if not isinstance(value, list) or not value or not all(isinstance(r, dict) for r in value):
            problems.append("a schedule declares at least one [[%s]]" % name)
            return []
        return value

    keys(obj, SCHEDULE_KEYS, "schedule")
    if obj.get("schema") != SCHEDULE_SCHEMA:
        problems.append("schema must be %d" % SCHEDULE_SCHEMA)
    if (obj.get("harvest") or {}).get("expectMode", "CAREER") not in MODE_COVERS:
        problems.append("harvest.expectMode is one of %s" % ", ".join(MODE_COVERS))
    for key in ("name", "description", "startFolder", "overlay"):
        if not isinstance(obj.get(key), str) or not obj.get(key):
            problems.append("%s is required" % key)
    letters = ["RC%s-" % c for c in "ABCD"]
    if "prefix" in obj:
        letters = ["%s%s" % (obj["prefix"], c) for c in "abcd"]
        if not isinstance(obj["prefix"], str) or not _PREFIX_RE.match(obj["prefix"]):
            problems.append("prefix is RACE-<number>")
    if not isinstance(obj.get("ends", False), bool):
        problems.append("ends is true or false")

    players: Dict[str, Player] = {}
    for row in rows("player"):
        keys(row, PLAYER_KEYS + (JOIN_LOOK_KEY,), "player %s" % row.get("name"))
        p = Player(str(row.get("name") or ""), str(row.get("id") or ""), row.get("slot", -1),
                   row.get(JOIN_LOOK_KEY))
        if not p.name or not _PLAYER_ID_RE.match(p.player_id) or p.slot not in range(4) \
                or p.name in players or p.slot in [q.slot for q in players.values()]:
            problems.append("player %r needs a name, an id p_<32 hex digits> and a seat 0 to 3 "
                            "of their own" % p.name)
        if p.join_look is not None and (type(p.join_look) is not int or p.join_look not in range(4)):
            problems.append("player %r: joinLook is 0 to 3" % p.name)
        players[p.name] = p

    lanes: List[Lane] = []
    for row in rows("lane"):
        lid = str(row.get("id") or "")
        where = "lane %s" % (lid or "without an id")
        keys(row, LANE_KEYS, where)
        player = players.get(row.get("player"))
        prefix = letters[list(players).index(player.name)] if player else "?"
        if player is None:
            problems.append("%s: no player %r" % (where, row.get("player")))
        elif not re.match(re.escape(prefix) + r"[1-9]-[a-z]", lid) or lid in [l.lane_id for l in lanes]:
            problems.append("%s: the id of a lane of %s is its own and begins %s<turn>-"
                            % (where, player.name, prefix))
        sources = row.get("from")
        if not isinstance(sources, list) or not sources:
            problems.append("%s: from names its CS stages" % where)
            sources = []
        problems.extend("%s: %s" % (where, p) for p in _source_problems(sources, specs_by_id))
        flies = row.get("flies", True)
        if not isinstance(flies, bool):
            problems.append("%s: flies is true or false" % where)
            flies = True
        day, second = row.get("day"), row.get("second")
        if not flies:
            if {"day", "second", "look", "countSlack"} & set(row) or row.get("takes") \
                    or row.get("gate") != GATE_SYNCED or len(sources) != 1:
                problems.append("%s: a turn without a flight has one stage to load as, the gate "
                                "%r, and no day, look, countSlack or rows" % (where, GATE_SYNCED))
            day, second = 1, 0
        elif not _is_int(day, 1) or not _is_int(second, 0) or second >= KERBIN_DAY_SECONDS:
            problems.append("%s: day counts from 1 and second is a time of that day" % where)
            day, second = 1, 0
        folder = row.get("folder")
        folders = folder if isinstance(folder, list) else [folder]
        if folders == [FOLDER_START]:
            folders = []
        elif not folders or [f for f in folders if f not in [l.lane_id for l in lanes]]:
            problems.append("%s: folder is %r, an earlier lane or a list of them, not %r"
                            % (where, FOLDER_START, folder))
            folders = []
        takes = row.get("takes", _rows_taken(sources, specs_by_id) if flies else [])
        if not isinstance(takes, list) or not all(isinstance(t, str) and _ROW_RE.match(t)
                                                  for t in takes):
            problems.append("%s: takes lists rows of the ladder %r" % (where, takes))
            takes = []
        if row.get("gate") not in GATES:
            problems.append("%s: gate is one of %s" % (where, ", ".join(GATES)))
        look = row.get("look") or {}
        keys(look, LOOK_KEYS, where + " look")
        if look and (look.get("lane") not in [l.lane_id for l in lanes]
                     or not _is_int(look.get("after"), 1)):
            problems.append("%s: look names an earlier lane and the seconds after its launch"
                            % where)
            look = {}
        lane = Lane(lid, player or Player("?", "p_" + "0" * 32, 0), tuple(map(str, sources)), day,
                    second, tuple(folders), tuple(takes), str(row.get("gate")),
                    str(row.get("status") or ""), str(look.get("lane", "")), look.get("after", 0),
                    row.get("countSlack", 0), flies, row.get("armStructure", False), row.get("scienceLeft"),
                    row.get("recoverScience"))
        if not _is_int(lane.count_slack, 0) or (lane.count_slack and not lane.unflown):
            problems.append("%s: countSlack is a number of recordings, and goes with the first "
                            "flight" % where)
        if lane.arm_structure not in (True, False) or (lane.arm_structure and lane.unflown):
            problems.append("%s: armStructure is true or false, and needs two flights read "
                            "without a mismatch" % where)
        if lane.science_left is not None and (lane.unflown or not isinstance(lane.science_left, float)
                                              or sum(1 for sid in lane.sources
                                                     for p in spec_patterns(specs_by_id.get(sid) or {}, "required")
                                                     if SCIENCE_LEFT_RE.search(p)) != 1):
            problems.append("%s: scienceLeft is a number with a point, read in the lane's first flight, and "
                            "needs a stage that pins the science left once" % where)
        floor = ((specs_by_id.get(lane.sources[-1]) or {}).get("driver", {}).get("missionParams", {}).get(RECOVER_FLOOR)
                 if lane.sources else None)
        if lane.recover_science is not None and (not isinstance(lane.recover_science, float) or floor is None
                                                 or lane.recover_science <= floor):
            problems.append("%s: recoverScience is a number with a point above the stage's own %s" % (where, RECOVER_FLOOR))
        if not lane.status:
            problems.append("%s: status is required" % where)
        had = lanes_before(lanes, lane)
        own = [l for l in lanes if l.player == lane.player]
        if own and own[-1] not in had:
            problems.append("%s: starts from a folder without %s, the flight before of %s"
                            % (where, own[-1].lane_id, lane.player.name))
        if obj.get("ends") is True:
            if flies and not all(l.flies for l in had):
                problems.append("%s: flies after a lane that looks at the final board" % where)
            left = [l.lane_id for l in lanes if l.flies and l not in had]
            if not flies and left:
                problems.append("%s: looks at the final board without %s" % (where, ", ".join(left)))
        for other in lanes:
            shared = sorted(set(other.takes) & set(lane.takes))
            if other.player == lane.player and shared:
                problems.append("%s: %s has %s already" % (where, other.lane_id, ", ".join(shared)))
            elif other.player == lane.player and other.flies and lane.flies \
                    and other.launch_ut >= lane.launch_ut:
                problems.append("%s: launches before %s, whose save it stages"
                                % (where, other.lane_id))
            elif shared and abs(other.launch_ut - lane.launch_ut) < KERBIN_DAY_SECONDS:
                problems.append("%s: reaches %s less than a day from %s, so who holds it depends "
                                "on the flight" % (where, ", ".join(shared), other.lane_id))
        if look:
            seen = next(l for l in lanes if l.lane_id == lane.look_lane)
            if seen not in had:
                problems.append("%s: look names a lane its folder does not have" % where)
            elif seen.player == lane.player or not seen.flies \
                    or seen.launch_ut + lane.look_after <= lane.launch_ut:
                problems.append("%s: look needs a rival's launch after its own" % where)
        lanes.append(lane)
    if problems:
        raise ScheduleError("; ".join(problems))
    return Schedule(obj["name"], obj["description"], obj["startFolder"], obj["overlay"],
                    dict(obj.get("harvest") or {}), tuple(players.values()), tuple(lanes),
                    obj.get("ends", False))


def _rows_taken(sources: Sequence[str], specs_by_id: Mapping[str, Dict]) -> List[str]:
    """The rows of the ladder a CS flight reaches: the milestones its spec requires that the
    board oracle's table has a row for."""
    out: List[str] = []
    for sid in sources:
        for pattern in spec_patterns(specs_by_id.get(sid) or {}, "required"):
            for milestone in _AWARD_RE.findall(pattern):
                row = raceboard.row_id(milestone)
                if row is not None and row not in out:
                    out.append(row)
    return out


def _is_int(value: Any, least: int) -> bool:
    return isinstance(value, int) and not isinstance(value, bool) and value >= least


def spec_steps(spec: Dict) -> List[Dict]:
    return list((spec.get("driver") or {}).get("steps") or [])


def _source_problems(sources: Sequence[str], specs_by_id: Mapping[str, Dict]) -> List[str]:
    out: List[str] = []
    for i, sid in enumerate(sources):
        spec = specs_by_id.get(sid)
        if spec is None:
            out.append("no committed spec %r" % sid)
            continue
        steps = spec_steps(spec)
        verbs = [s.get("cmd") for s in steps]
        flies = any(s.get("phase") == "mission" for s in steps)
        if hlib.spec_race_fixture(spec) is not None:
            out.append("%s is a race lane itself" % sid)
        if flies != (i == len(sources) - 1):
            out.append("%s %s; the last stage flies, and only that one"
                       % (sid, "flies" if flies else "does not fly"))
        for verb in ("LoadGame", "GoToEditor", "SaveGame"):
            if verb not in verbs:
                out.append("%s has no %s step" % (sid, verb))
        if flies and _commit_index(steps) is None:
            out.append("%s has no RecordingState step after its mission" % sid)
    return out


def _commit_index(steps: Sequence[Dict]) -> Optional[int]:
    """The RecordingState read that closes a stage's flight: committed, in the Space Center."""
    mission = next((i for i, s in enumerate(steps) if s.get("phase") == "mission"), None)
    if mission is None:
        return None
    return next((i for i in range(mission, len(steps))
                 if steps[i].get("cmd") == "RecordingState"), None)


# ---------------------------------------------------------------------------
# Who holds what
# ---------------------------------------------------------------------------


def _by_day(lanes: Sequence[Lane]) -> Tuple[Lane, ...]:
    """Each lane once, however many folders brought it, the earliest launch first."""
    return tuple(sorted({l.lane_id: l for l in lanes}.values(), key=lambda l: l.launch_ut))


def board_views(schedule: Schedule) -> Dict[str, BoardView]:
    """Per lane, by the days alone. A change is worth a ``Holder changed:`` line only
    against what the player was last told in this save, so a player's first board has none."""
    launched: Dict[str, Dict[str, Tuple[Lane, ...]]] = {}      # lane id -> row -> by launch day
    told: Dict[str, Dict[str, Player]] = {}
    out: Dict[str, BoardView] = {}

    def changes(player: Player, now: Dict[str, Player]) -> Tuple:
        before = told.get(player.name)
        told[player.name] = now
        return () if before is None else tuple(
            (row, before.get(row), holder) for row, holder in now.items()
            if before.get(row) != holder)

    for lane in schedule.lanes:
        rows: Dict[str, Tuple[Lane, ...]] = {}
        for folder in lane.folders:
            for row, by in launched[folder].items():
                rows[row] = _by_day(rows.get(row, ()) + by)
        synced_places = {row: tuple(l.player for l in by) for row, by in rows.items()}
        synced = {row: by[0] for row, by in synced_places.items()}
        synced_changes = changes(lane.player, synced)
        for row in lane.takes:
            rows[row] = _by_day(rows.get(row, ()) + (lane,))
        shared_places = {row: tuple(l.player for l in by) for row, by in rows.items()}
        shared = {row: by[0] for row, by in shared_places.items()}
        launched[lane.lane_id] = rows
        out[lane.lane_id] = BoardView(synced, synced_changes, shared, changes(lane.player, shared),
                                      synced_places, shared_places)
    return out


# ---------------------------------------------------------------------------
# One lane
# ---------------------------------------------------------------------------

ANY = "[\\s\\S]*?"
MARK = "MISSIONMARK label=%s ut="

# Nothing either of them shared is damaged, forked, refused or taken back, and no rival's
# ghost is anything the game counts.
RACE_FORBIDDEN = (
    "\\[RaceSync\\] own mirror: [^\\n]*(?:chain=(?!ok )|gaps=[1-9]|refused=[1-9])",
    "\\[RaceSync\\] rival: player=\\S+ outcome=(?:NewerFormat|Refused) ",
    "\\[RaceSync\\] rival's standing withdrawn: ",
    "\\[RaceSync\\] (?:not copied out|standing passed over): ",
    "\\[RaceSync\\] Message posted: [^\\n]*left the game",
    "listhandles kind=rivals [^\\n]*lane=(?:no-race|stopped)",
    "listhandles rivalGhost [^\\n]*(?:vessel=true|colliders=[1-9]|commNet=true)",
)


def seam_step(cmd: str, budget: int = 0, **args: str) -> Dict:
    step: Dict[str, Any] = {"cmd": cmd}
    if args:
        step["args"] = args
    step["expect"] = "OK"
    if budget:
        step["budget"] = budget
    return step


def exchange_steps(mark: str) -> List[Dict]:
    return [seam_step("RaceCommand", SYNC_BUDGET, action="sync"),
            seam_step("ListHandles", kind="rivals"),
            seam_step("ListHandles", kind="board"),
            seam_step("MissionMark", label=mark)]


def _first(steps: Sequence[Dict], verb: str) -> int:
    return next(i for i, s in enumerate(steps) if s.get("cmd") == verb)


def _space_center_part(spec: Dict) -> Tuple[List[Dict], List[Dict]]:
    """(the load and the settings, what the stage does in the Space Center before its first
    editor visit)."""
    head = spec_steps(spec)[:_first(spec_steps(spec), "GoToEditor")]
    n = next((i for i, s in enumerate(head) if s.get("cmd") not in LEAD_IN_VERBS), len(head))
    return head[:n], head[n:]


def lane_steps(schedule: Schedule, lane: Lane, specs_by_id: Mapping[str, Dict]) -> List[Dict]:
    *folded, flight = [specs_by_id[s] for s in lane.sources]
    lead_in, actions = _space_center_part(flight)
    if not lane.flies:
        # A lane that sets autoRecordOnLaunch owes the log validator a recording.
        lead_in = [s for s in lead_in if s.get("args", {}).get("name") != "autoRecordOnLaunch"]
    out = list(lead_in) + exchange_steps(lane.mark + "-synced")
    if not lane.flies:
        steps = spec_steps(flight)
        return out + [seam_step("RaceCommand", SYNC_BUDGET, action="sync")] \
            + steps[_first(steps, "SaveGame"):]
    for spec in folded:
        out += _space_center_part(spec)[1]
    out += actions + [seam_step("WarpToUT", WARP_BUDGET, ut=str(lane.launch_ut))]

    steps = spec_steps(flight)
    commit = _commit_index(steps)
    truth = max((i for i, s in enumerate(steps) if s.get("cmd") == "MissionMark"), default=-1)
    for i in range(_first(steps, "GoToEditor"), len(steps)):
        if steps[i].get("cmd") == "SaveGame":
            out.append(seam_step("RaceCommand", SYNC_BUDGET, action="sync"))
        out.append(steps[i])
        if i == commit:
            out += exchange_steps(lane.mark + "-shared")
        if i == truth and lane.look_lane:
            ut = schedule.lane(lane.look_lane).launch_ut + lane.look_after
            out += [seam_step("WarpToUT", WARP_BUDGET, ut=str(ut)),
                    seam_step("ListHandles", kind="rivals"),
                    seam_step("MissionMark", label=lane.mark + "-looked")]
    return out


def folded_patterns(spec: Dict) -> List[str]:
    """The required patterns of a stage's Space Center part: the CS specs list theirs in the
    order of the walk, so those before the first launch."""
    out: List[str] = []
    for pattern in spec_patterns(spec, "required"):
        if pattern.startswith("launchfromeditor complete "):
            return out
        out.append(pattern)
    raise ScheduleError("%s: no launchfromeditor pattern to end its Space Center part at"
                        % spec.get("id"))


def spec_patterns(spec: Dict, key: str) -> List[str]:
    return list(((spec.get("expectations") or {}).get("logContracts") or {}).get(key) or [])


def shared_whole(until: str) -> str:
    """A flight was shared and all of it is in the folder at the mark ``until``."""
    # `of` counts every file the standing names, `files` those copied now, so only a player's first
    # share has them equal. That none stays behind is the state the folder is in at the mark.
    return ("\\[RaceSync\\] exported seq=(\\d+) flights=[1-9]\\d* [^\\n]*"
            + ANY + "copied out seq=\\1 files=[1-9]\\d* of=[1-9]\\d*\\s" + ANY
            + "shared folder: state=UpToDate left=0\\s(?:(?!shared folder: state=)[\\s\\S])*?"
            + until)


def race_patterns(schedule: Schedule, lane: Lane, view: BoardView) -> Dict[str, List[str]]:
    """By gate, what the race lines of a lane must say."""
    rivals = [p for p in schedule.players if p != lane.player]
    seen = {l.player.name for l in schedule.before(lane)}
    players = len(schedule.players_with(lane))
    synced, shared = MARK % (lane.mark + "-synced"), MARK % (lane.mark + "-shared")
    race = "\\[Race\\] Gate: race save raceId=\\S+ playerId=%s slot=%d " % (
        lane.player.player_id, lane.player.slot)
    sites = "\\[RaceSites\\] Sites applied: table=kerbin-equator-1 home=%d " % lane.player.slot

    def board(rows: Dict[str, Player], before: str, until: str) -> List[str]:
        out = [before + "listhandles kind=board count=%d truncated=false ladder=standard-1 "
               "testGame=true players=%d held=%d\\s" % (len(rows), players, len(rows)) + ANY + until]
        out += [before + "listhandles board row index=\\d+ id=%s holders=%s names='%s' "
                % (row, by.player_id, by.name) + ANY + until for row, by in rows.items()]
        return out

    def changed(changes, before: str, until: str) -> List[str]:
        return [before + "\\[RaceBoard\\] Holder changed: milestone=%s from=%s to=%s ut=[0-9.]+\\s"
                % (row, had.player_id if had else "none", has.player_id) + ANY + until
                for row, had, has in changes]

    at_load = [race, sites]
    for rival in rivals:
        if rival.name in seen:
            at_load.append("racecommand sync: lastSync=\\S+ [^\\n]*=%s,[1-9]\\d*,[1-9]\\d*,"
                           "([1-9]\\d*)/\\1\\s" % rival.player_id + ANY + synced)
    at_load += board(view.synced, "", synced) + changed(view.synced_changes, "", synced)
    if schedule.ends and not lane.flies:
        winners = final_winners(view)
        at_load.append("\\[RaceBoard\\] Final board: winners=%s cutoffs=" % ",".join(
            sorted((p.player_id for p in winners))) + ANY + synced)
        at_load.append("\\[RaceSync\\] Message (?:posted|left to the dialog): The game has ended: %s\\s"
                       % end_text(winners, lane.player))
    after = [synced + ANY + shared_whole(shared)]
    after += board(view.shared, synced + ANY, shared)
    after += changed(view.shared_changes, synced + ANY, shared)
    if lane.look_lane:
        rival = schedule.lane(lane.look_lane).player
        after.append(shared + ANY + "listhandles kind=rivals [^\\n]*lane=on ghosts=[1-9][0-9]*\\s"
                     + ANY + "listhandles rivalGhost index=\\d+ rec=\\S+ player=%s body=Kerbin "
                     "alt=[0-9]{5,6} " % re.escape(rival.short) + ANY
                     + MARK % (lane.mark + "-looked"))
    return {GATE_SYNCED: at_load, GATE_SHARED: after}


def final_winners(view: BoardView) -> List[Player]:
    """Everybody with the most points on the board a lane finds, by the oracle's table."""
    sums: Counter = Counter()
    for row, places in view.synced_places.items():
        for place, player in enumerate(places, 1):
            sums[player] += raceboard.row_points(row, place)
    return [p for p, n in sums.items() if n == max(sums.values())]


def end_text(winners: Sequence[Player], me: Player) -> str:
    """What the game says to ``me`` at the end (RaceMessages.AtTheEnd), for one winner: a winner only once every
    rival has synced since, which depends on the lanes flown before."""
    if len(winners) != 1:
        raise ScheduleError("the race ends level between %s: choose flights with one winner"
                            % " and ".join(p.name for p in winners))
    return "(?:so far you lead|you win)" if winners[0] == me else "(?:so far {0} leads|{0} wins)".format(winners[0].name)


def structure_block(schedule: Schedule, lane: Lane) -> Dict:
    """T-21's facets: everyone who has flown by now shared whole, one standing when they came
    into the race and one after each flight. They report until the lane's ``armStructure``."""
    upto = schedule.before(lane) + (lane,)
    flown = Counter(l.player.name for l in upto if l.flies)
    clean = dict.fromkeys(("behind", "brokenLinks", "gaps", "unusable", "missingFiles",
                           "changedFiles", "mirrorDiffs"), 0)
    players = []
    for p in schedule.players:
        if p.name in flown:
            seq = {"min": flown[p.name] + 1}
            row = {"slot": p.slot, "latestSeq": seq, "latestComplete": dict(seq)}
            row.update((k, v) for k, v in clean.items()
                       if k != "mirrorDiffs" or p == lane.player)
            players.append(row)
    return {"gating": lane.arm_structure, "players": len(schedule.players_with(lane)),
            "player": players}


def recording_counts(schedule: Schedule, specs_by_id: Mapping[str, Dict],
                     hosts: Mapping[str, int]) -> Dict[str, Dict[str, int]]:
    """Per lane, the window of its recording count: what each stage adds to the ``hosts``
    recordings of its own committed save, on top of the player's lane before. ``countSlack``
    widens it for a lane whose site may change how the flight ends."""
    had: Dict[str, Tuple[int, int]] = {}
    out: Dict[str, Dict[str, int]] = {}
    for lane in schedule.lanes:
        low, high = had.get(lane.player.name) or (hosts[lane.sources[0]],) * 2
        for sid in lane.sources if lane.flies else ():
            count = specs_by_id[sid]["expectations"]["recordings"]["count"]
            low += count["min"] - hosts[sid]
            high += count["max"] - hosts[sid]
        low, high = had[lane.player.name] = (low - lane.count_slack, high + lane.count_slack)
        out[lane.lane_id] = {"min": low, "max": high}
    return out


def build_lane(schedule: Schedule, lane: Lane, view: BoardView,
               specs_by_id: Mapping[str, Dict], count: Mapping[str, int]) -> Dict:
    """The spec of one lane, as ``tomllib`` would read it; ``count`` is its window of
    ``recording_counts``."""
    *folded, flight = [specs_by_id[s] for s in lane.sources]
    race = race_patterns(schedule, lane, view)
    required = race[GATE_SYNCED] + (race[GATE_SHARED] if lane.gate == GATE_SHARED else [])
    if lane.flies:
        for spec in folded:
            required += folded_patterns(spec)
        required += spec_patterns(flight, "required")
    if lane.unflown:
        required = [SCIENCE_LEFT_RE.sub("[0-9.]+", BATCH_SPLIT_RE.sub(
            "passed=[1-9][0-9]* failed=0 skipped=[0-9]+ ", p)) for p in required]
    elif lane.science_left is not None:
        required = [SCIENCE_LEFT_RE.sub(lambda _: re.escape(repr(lane.science_left)) + "(?![0-9])", p) for p in required]
    if lane.player.slot:
        required = [p.replace(DRY_LANDING, ANY_LANDING) for p in required]
    forbidden = [p.replace(SPLASHDOWN_FORBIDDEN, "") for p in spec_patterns(flight, "forbidden")]
    forbidden += RACE_FORBIDDEN
    if schedule.ends and lane.flies:
        forbidden.append("\\[RaceBoard\\] Final board: ")
    changes = view.synced_changes + view.shared_changes
    for row in sorted({c[0] for c in changes}):
        times = max(sum(1 for c in part if c[0] == row)
                    for part in (view.synced_changes, view.shared_changes, changes))
        if times == 1:
            told = "\\[RaceBoard\\] Holder changed: milestone=%s " % row
            forbidden.append(told + "[\\s\\S]*" + told)

    fixture = flight["fixture"]
    driver = {k: flight["driver"][k] for k in ("kind", "mission")} if lane.flies \
        else {"kind": "seam"}
    driver["steps"] = lane_steps(schedule, lane, specs_by_id)
    if lane.flies:
        driver["missionParams"] = dict(flight["driver"]["missionParams"])
        if lane.recover_science is not None:
            driver["missionParams"][RECOVER_FLOOR] = lane.recover_science
    budget = (flight["runtime"]["budgetSeconds"] if lane.flies else LOOK_BUDGET) + sum(
        s.get("budget", 0) for s in driver["steps"] if s not in spec_steps(flight))
    tags = ["race", lane.short, "campaign"] + [
        t for t in flight.get("tags", []) if t not in ("campaign", "flown", "pending-flight")
        and t[:3] != "CS-" and lane.flies]
    what = ("%s flown in a race on day %d, between two exchanges with the shared folder that show "
            "%s" % (" and ".join(lane.sources), lane.day,
                    "who holds which first" if view.synced or view.shared
                    else "that nobody has a first")) if lane.flies \
        else "one last exchange with the shared folder, without a flight, that shows who holds " \
             "which first" + (", after the end date" if schedule.ends else "")
    scenes = ["scene-ksc"] + (["scene-editor", "scene-flight"] if lane.flies else [])
    modes, covers = MODE_COVERS[schedule.harvest.get("expectMode", "CAREER")]
    race_fixture: Dict[str, Any] = {
        "sharedFolder": hlib.RACE_SHARED_HANDOVER if lane.folders else schedule.start_folder}
    overlay: Dict[str, Any] = {"from": schedule.overlay, "slot": lane.player.slot}
    if schedule.ends:
        race_fixture["endDate"] = END_FAR_OFF if lane.flies else hlib.RACE_END_NOW
    if lane.player.join_look is not None:
        overlay["player"] = {"id": lane.player.player_id, "name": lane.player.name,
                             "look": lane.player.join_look}
    readings = [lane.mark + "-synced"] + ([lane.mark + "-shared"] if lane.flies else [])
    return {
        "schema": 1,
        "id": lane.lane_id,
        "tier": "operator",
        "description": "Race campaign, the turn of %s at site %d: %s."
                       % (lane.player.name, lane.player.slot, what),
        "instanceProfile": flight["instanceProfile"],
        "tags": tags,
        "fixture": {
            "saveTemplate": fixture["saveTemplate"],
            "injectedRecordings": fixture["injectedRecordings"],
            "craft": fixture["craft"],
            "race": race_fixture,
            "raceOverlay": overlay,
        },
        "driver": driver,
        "dimensionsCovered": {"D14": modes + scenes, "D19": covers},
        "expectations": {
            "allowedAnomalies": flight["expectations"]["allowedAnomalies"],
            "recordings": {**flight["expectations"]["recordings"], "count": dict(count)},
            # Alone in the race there is no rival's id to look for in the save, and a scan that looks
            # for nothing reads INVALID when it is armed.
            "race": {"gating": len(schedule.players_with(lane)) > 1,
                     "structure": structure_block(schedule, lane),
                     # The board oracle (raceboard.py, T-51): both boards, whatever the gate.
                     # Armed since it read RCA-1, RCB-1 and RCA-2 right (2026-12-24).
                     "board": {"gating": True, "readings": readings,
                               **({"final": True} if schedule.ends and not lane.flies else {}),
                               **({} if view.synced or view.shared else {"empty": True})}},
            "logContracts": {"required": required, "forbidden": forbidden},
        },
        "runtime": {"budgetSeconds": budget},
        "retry": flight["retry"],
        "expectedFail": flight["expectedFail"],
    }


# ---------------------------------------------------------------------------
# The ladder
# ---------------------------------------------------------------------------


def build_ladder(schedule: Schedule, specs: Mapping[str, Dict],
                 shared_ships: Mapping[str, Sequence[str]]) -> Dict:
    """The table ``campaign.parse_ladder`` reads: one chain per player. A chained lane carries
    the craft its flight needs and the library does not give its template."""
    chains = []
    for player in schedule.players:
        stages = []
        for lane in (l for l in schedule.lanes if l.player == player):
            stage: Dict[str, Any] = {"id": lane.lane_id, "label": lane.short}
            spec = specs[lane.lane_id]
            if stages:
                library = shared_ships.get(campaign.template_leaf(spec), ())
                stage["carryCraft"] = sorted(campaign.spec_craft_names(spec) - set(library))
            if lane.folders:
                stage["raceFrom"] = lane.folders[0] if len(lane.folders) == 1 \
                    else list(lane.folders)
            stages.append(stage)
        if stages:
            chains.append({"name": player.name.lower(), "stage": stages})
    return {"schema": campaign.LADDER_SCHEMA, "name": schedule.name,
            "description": schedule.description, "harvest": schedule.harvest, "chain": chains}


# ---------------------------------------------------------------------------
# Text
# ---------------------------------------------------------------------------


_BARE_KEY_RE = re.compile(r"^[A-Za-z0-9_-]+$")


def _inline(value: Any) -> str:
    if isinstance(value, bool):
        return "true" if value else "false"
    if isinstance(value, (int, float)):
        return repr(value)
    if isinstance(value, str):
        if not value.isascii() or not value.isprintable():
            raise ScheduleError("not plain text: %r" % value)
        return '"%s"' % value.replace("\\", "\\\\").replace('"', '\\"')
    if isinstance(value, dict):
        return "{ %s }" % ", ".join(
            "%s = %s" % (k if _BARE_KEY_RE.match(k) else _inline(k), _inline(v))
            for k, v in value.items())
    if isinstance(value, list):
        return "[%s]" % ", ".join(_inline(v) for v in value)
    raise ScheduleError("no TOML for %r" % (value,))


def _is_table(value: Any) -> bool:
    return isinstance(value, dict)


def _is_tables(key: str, value: Any) -> bool:
    return key in ("player", "chain", "stage") and isinstance(value, list) and value != []


def write_toml(table: Mapping[str, Any], path: str = "") -> List[str]:
    """``table`` as TOML lines: values, then its tables. Lists of steps and patterns have a
    line per entry; a table of ``count`` or ``args`` stays on one."""
    lines: List[str] = []
    later = [(k, v) for k, v in table.items()
             if _is_tables(k, v) or (_is_table(v) and k not in INLINE_TABLES)]
    for k, v in table.items():
        if any(k == name for name, _ in later):
            continue
        if isinstance(v, list) and k in ("steps", "required", "forbidden"):
            lines += ["%s = [" % k] + ["  %s," % _inline(item) for item in v] + ["]"]
        else:
            lines.append("%s = %s" % (k, _inline(v)))
    for k, v in later:
        name = "%s.%s" % (path, k) if path else k
        for item in v if isinstance(v, list) else [v]:
            lines += ["", ("[[%s]]" if isinstance(v, list) else "[%s]") % name]
            body = write_toml(item, name)
            lines += body[1:] if body[:1] == [""] else body
    return lines


INLINE_TABLES = ("count", "args", "player", "latestSeq", "latestComplete", "milestoneDates")


def _header(schedule: Schedule, lane: Lane, view: BoardView) -> List[str]:
    def rows(held: Dict[str, Player]) -> str:
        return ", ".join("%s %s" % (r, p.name) for r, p in held.items()) or "nobody anything"

    folder = "the start folder" if not lane.folders else "the folder %s left" % lane.folders[0] \
        if len(lane.folders) == 1 else "the folders %s left, put together," % " and ".join(lane.folders)
    out = [
        "# GENERATED by %s from campaigns/schedules/%s.toml and" % (TOOL, schedule.name),
        "# %s. Do not edit: change those and run the tool again." % ", ".join(lane.sources),
        "# What the flight and its patterns mean is written in the CS spec.",
        "#",
        "# %s. %s starts from %s and %s." % (
            lane.status, lane.player.name, folder,
            "launches at UT %d" % lane.launch_ut if lane.flies else "does not fly"),
        "# Holds after the load: %s." % rows(view.synced)]
    if lane.flies:
        out.append("# Holds after the flight: %s." % rows(view.shared))
    if lane.flies and lane.gate != GATE_SHARED:
        out.append("# The race patterns stop at the first board (`gate` in the schedule).")
    if schedule.ends:
        out.append("# The game's end date is %s." % (
            "far off" if lane.flies else "reached: this is the final board"))
    if lane.folders:
        out.append("# Flies only through tools/campaign_runner.py --ladder %s, which has that folder."
                   % schedule.name)
    return out


def generate(schedule: Schedule, specs_by_id: Mapping[str, Dict],
             shared_ships: Mapping[str, Sequence[str]], hosts: Mapping[str, int]) -> Dict[str, str]:
    """Every generated file by its path under ``harness/``. ``hosts``: per CS stage, the
    recordings of its committed save."""
    views = board_views(schedule)
    counts = recording_counts(schedule, specs_by_id, hosts)
    specs = {l.lane_id: build_lane(schedule, l, views[l.lane_id], specs_by_id, counts[l.lane_id])
             for l in schedule.lanes}
    out = {}
    for lane in schedule.lanes:
        text = _header(schedule, lane, views[lane.lane_id]) + [""] + write_toml(specs[lane.lane_id])
        out["scenarios/%s.toml" % lane.lane_id] = "\n".join(text) + "\n"
    ladder = [
        "# GENERATED by %s from campaigns/schedules/%s.toml." % (TOOL, schedule.name),
        "# Do not edit: change the schedule and run the tool again.", "#",
        "#   cd harness && python tools/campaign_runner.py run --lease --ladder %s --name <run>"
        % schedule.name, ""] + write_toml(build_ladder(schedule, specs, shared_ships))
    out["%s/%s.toml" % (campaign.LADDERS_DIRNAME, schedule.name)] = "\n".join(ladder) + "\n"
    return out
