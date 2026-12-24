"""The integration lanes, generated from single-player ones (pure, multiplayer T-55).

A table (``harness/campaigns/integration/<name>.toml``) names single-player lanes that stress
what a race could disturb: rewinds, Re-Flys, loads, a save switch, a supply route. ``generate``
turns each into a lane ``RCI-k`` that flies the same steps with the same pins inside a race, over
an overlay of its own host and with a rival's flights in the shared folder. Nothing of the
single-player lane is written down here: a pin that moves there moves here with the next
``tools/build_race_campaign.py``, and ``test_race_integration.py`` reds until then.

What a lane adds:

- exchanges with the shared folder at the anchors the table names, each with the board and a mark
  (``rci1-load``, ``rci1-f-committed``): the rival whole, the holders, what went out;
- a look at the rival's flight in the air, as a ghost and no vessel;
- the leak scan of the raceParse row, and its structure facets, report-only until it has flown.

Stdlib only. Nothing here reads a file, a clock or an environment variable.
"""

import copy
import re
from dataclasses import dataclass, field
from typing import Any, Dict, List, Mapping, Optional, Sequence, Tuple

import hlib
import racecampaign as rc

TABLE_SCHEMA = 1
TABLES_DIRNAME = "integration"
LANE_PREFIX = "RCI-"

TABLE_KEYS = ("schema", "name", "sharedFolder", "overlay", "player", "rival", "host", "lane")
RIVAL_KEYS = rc.PLAYER_KEYS + ("seq", "flights", "files")
LANE_KEYS = ("id", "from", "status", "exchange", "look", "silent", "dates", "extra")
EXCHANGE_KEYS = ("after", "shares")
LOOK_KEYS = ("after", "rec")

ANCHOR_LOAD = "load"
_LANE_ID_RE = re.compile(r"^RCI-[1-9][0-9]*-[a-z0-9-]+$")
# The blocks of a single-player spec whose windows an unflown lane only reports.
_ARMED_BLOCKS = ("rewind", "routes")


@dataclass(frozen=True)
class Exchange:
    after: str
    index: int                         # the step it follows
    shares: bool
    mark: str


@dataclass(frozen=True)
class Lane:
    lane_id: str
    source: str
    status: str
    exchanges: Tuple[Exchange, ...]
    held: Mapping[str, rc.Player]
    look_index: int = -1
    look_rec: str = ""
    silent: Tuple[Tuple[str, str], ...] = ()
    dates: Mapping[str, Any] = field(default_factory=dict)
    extra: Tuple[str, ...] = ()

    @property
    def short(self) -> str:
        return "-".join(self.lane_id.split("-")[:2])

    @property
    def unflown(self) -> bool:
        return "NEVER FLOWN" in self.status


@dataclass(frozen=True)
class Table:
    name: str
    shared_folder: str
    overlay: str
    player: rc.Player
    rival: rc.Player
    rival_seq: int
    rival_flights: int
    rival_files: int
    lanes: Tuple[Lane, ...]


def anchor_index(steps: Sequence[Mapping], anchor: Any) -> Optional[int]:
    """The step an anchor names, None for one the lane does not have."""
    if anchor == ANCHOR_LOAD:
        lead = next((i for i, s in enumerate(steps) if s.get("cmd") not in rc.LEAD_IN_VERBS),
                    len(steps))
        return lead - 1 if lead else None
    found = [i for i, s in enumerate(steps) if s.get("expect") == "OK" and (
        s.get("cmd") == anchor or
        (s.get("cmd") == "MissionMark" and (s.get("args") or {}).get("label") == anchor))]
    return found[-1] if found else None


def mark_of(lane_id: str, anchor: str) -> str:
    """``rci1-f-committed`` for the mark ``rw15-f-committed``."""
    lane = "".join(lane_id.split("-")[:2]).lower()
    name = re.sub(r"^[a-z]+[0-9]+-", "", anchor) if anchor[:1].islower() else anchor.lower()
    return "%s-%s" % (lane, name)


def parse_table(obj: Any, specs_by_id: Mapping[str, Dict]) -> Table:
    """The table, checked against the lanes it names. Raises ScheduleError naming every
    problem."""
    if not isinstance(obj, dict):
        raise rc.ScheduleError("an integration table is a TOML table")
    problems: List[str] = []

    def keys(row: Mapping, known: Sequence[str], where: str) -> None:
        problems.extend("%s: unknown key %r (known: %s)" % (where, k, ", ".join(known))
                        for k in row if k not in known)

    def table(row: Mapping, key: str) -> Mapping:
        value = row.get(key, {})
        if isinstance(value, dict):
            return value
        problems.append("%s must be a table" % key)
        return {}

    keys(obj, TABLE_KEYS, "table")
    if obj.get("schema") != TABLE_SCHEMA:
        problems.append("schema must be %d" % TABLE_SCHEMA)
    for key in ("name", "sharedFolder", "overlay"):
        if not isinstance(obj.get(key), str) or not obj.get(key):
            problems.append("%s is required" % key)
    people = {}
    for role, known in (("player", rc.PLAYER_KEYS), ("rival", RIVAL_KEYS)):
        row = table(obj, role)
        keys(row, known, role)
        if any(k not in row for k in known):
            problems.append("%s needs %s" % (role, ", ".join(known)))
        people[role] = rc.Player(str(row.get("name")), str(row.get("id")), row.get("slot", -1))
    by_name = {p.name: p for p in people.values()}
    held = {}
    for leaf, host in table(obj, "host").items():
        rows = host.get("held", {})
        held[leaf] = {row: by_name[who] for row, who in rows.items() if who in by_name}
        if not rows or len(held[leaf]) != len(rows):
            problems.append("host %s: held says for each row whether %s has it"
                            % (leaf, " or ".join(by_name)))

    lanes: List[Lane] = []
    for row in obj.get("lane") or []:
        lane_id, source = str(row.get("id") or ""), str(row.get("from") or "")
        where = "lane %s" % (lane_id or "without an id")
        keys(row, LANE_KEYS, where)
        if not _LANE_ID_RE.match(lane_id) or lane_id in [l.lane_id for l in lanes]:
            problems.append("%s: an id is its own and reads %s<number>-<name>"
                            % (where, LANE_PREFIX))
        if not row.get("status"):
            problems.append("%s: status is required" % where)
        spec = specs_by_id.get(source)
        if spec is None:
            problems.append("%s: no committed spec %r" % (where, source))
            continue
        if hlib.spec_race_fixture(spec) is not None:
            problems.append("%s: %s is a race lane itself" % (where, source))
        host = str(spec["fixture"]["saveTemplate"]).rsplit("/", 1)[-1]
        if host not in held:
            problems.append("%s: no host %r in the table" % (where, host))
        steps = rc.spec_steps(spec)

        def index_of(anchor: Any, what: str) -> int:
            index = anchor_index(steps, anchor)
            if index is None:
                problems.append("%s: %s names %r, which %s does not have"
                                % (where, what, anchor, source))
            return -1 if index is None else index

        exchanges = []
        for entry in row.get("exchange") or []:
            keys(entry, EXCHANGE_KEYS, where + " exchange")
            after = str(entry.get("after"))
            exchanges.append(Exchange(after, index_of(after, "exchange"),
                                      bool(entry.get("shares")), mark_of(lane_id, after)))
        order = [e.index for e in exchanges]
        if not exchanges or order != sorted(set(order)):
            problems.append("%s: exchange lists its anchors in the order of the lane" % where)
        look = row.get("look") or {}
        keys(look, LOOK_KEYS, where + " look")
        silent = tuple(tuple(map(str, pair)) for pair in row.get("silent") or [])
        for pair in silent:
            if len(pair) != 2 or not (index_of(pair[0], "silent") < index_of(pair[1], "silent")):
                problems.append("%s: silent is a pair of marks, the earlier first" % where)
        lanes.append(Lane(
            lane_id, source, str(row.get("status") or ""), tuple(exchanges), held.get(host, {}),
            index_of(look.get("after"), "look") if look else -1, str(look.get("rec") or ""),
            silent, dict(row.get("dates") or {}), tuple(row.get("extra") or ())))
    if not lanes:
        problems.append("a table declares at least one [[lane]]")
    if problems:
        raise rc.ScheduleError("; ".join(problems))
    rival = obj["rival"]
    return Table(obj["name"], obj["sharedFolder"], obj["overlay"], people["player"],
                 people["rival"], rival["seq"], rival["flights"], rival["files"], tuple(lanes))


def look_mark(lane: Lane) -> str:
    return mark_of(lane.lane_id, "looked")


def lane_steps(lane: Lane, source: Mapping) -> List[Dict]:
    after = {e.index: e.mark for e in lane.exchanges}
    out: List[Dict] = []
    for i, step in enumerate(rc.spec_steps(source)):
        out.append(copy.deepcopy(step))
        if i in after:
            out += rc.exchange_steps(after[i])
        if i == lane.look_index:
            out += [rc.seam_step("ListHandles", kind="rivals"),
                    rc.seam_step("MissionMark", label=look_mark(lane))]
    return out


def race_patterns(table: Table, lane: Lane) -> List[str]:
    """What the race lines of a lane must say, exchange by exchange."""
    me, rival = table.player, table.rival
    out = ["\\[Race\\] Gate: race save raceId=\\S+ playerId=%s slot=%d " % (me.player_id, me.slot),
           "\\[RaceSites\\] Sites applied: table=kerbin-equator-1 home=%d " % me.slot]
    before = ""
    for e in lane.exchanges:
        until = rc.MARK % e.mark
        board = ("racecommand sync: lastSync=\\S+ [^\\n]*rivals=1 rival1=%s,%d,%d,%d/%d\\s"
                 % (rival.player_id, table.rival_seq, table.rival_flights, table.rival_files,
                    table.rival_files)
                 + rc.ANY + "listhandles kind=board count=%d truncated=false ladder=standard-1 "
                 "testGame=true players=2 held=%d\\s" % (len(lane.held), len(lane.held)))
        for row, who in lane.held.items():
            board += rc.ANY + "listhandles board row index=\\d+ id=%s holders=%s names='%s' " % (
                row, who.player_id, who.name)
        out.append(before + board + rc.ANY + until)
        if e.shares:
            out.append(before + rc.shared_whole(until))
        before = until + rc.ANY
    if lane.look_rec:
        out.append("listhandles kind=rivals [^\\n]*lane=on ghosts=[1-9][0-9]*\\s" + rc.ANY
                   + "listhandles rivalGhost index=\\d+ rec=%s player=%s body=Kerbin "
                   "alt=[0-9]{5,6} verdict=play " % (re.escape(lane.look_rec), rival.short)
                   + rc.ANY + rc.MARK % look_mark(lane))
    return out + list(lane.extra)


def silent_patterns(lane: Lane) -> List[str]:
    """Forbidden: a share between the two marks."""
    return ["%s(?:(?!%s)[\\s\\S])*\\[RaceSync\\] exported seq="
            % (rc.MARK % a, "MISSIONMARK label=%s " % b) for a, b in lane.silent]


def structure_block(table: Table, lane: Lane) -> Dict:
    """T-21's facets, report-only: both whole, and nothing in the player's newest share that a
    Re-Fly replaced."""
    clean = dict.fromkeys(("behind", "brokenLinks", "gaps", "unusable", "missingFiles",
                           "changedFiles"), 0)
    shares = sum(e.shares for e in lane.exchanges)
    own: Dict[str, Any] = {"slot": table.player.slot, "latestSeq": {"min": shares},
                           "latestComplete": {"min": shares}, **clean, "mirrorDiffs": 0}
    if shares == 1:
        # A first share names none before it, and a fault read from nothing is a mismatch.
        del own["brokenLinks"]
        own["links"] = 0
    if lane.dates:
        own["milestoneDates"] = dict(lane.dates)
    if any(a.split("-")[-1] == "merged" for a in (e.after for e in lane.exchanges)):
        own["supersededShared"] = 0
    rival = {"slot": table.rival.slot, "latestSeq": table.rival_seq,
             "latestComplete": table.rival_seq, **clean}
    return {"gating": False, "players": 2, "player": [own, rival]}


def build_lane(table: Table, lane: Lane, source: Mapping) -> Dict:
    """The spec of one lane, as ``tomllib`` would read it."""
    source = copy.deepcopy(dict(source))
    expectations = source["expectations"]
    required = race_patterns(table, lane) + rc.spec_patterns(source, "required")
    if lane.unflown:
        required = [rc.BATCH_SPLIT_RE.sub("passed=[1-9][0-9]* failed=0 skipped=[0-9]+ ", p)
                    for p in required]
        for name in _ARMED_BLOCKS:
            if name in expectations:
                expectations[name]["gating"] = False
    logs = {"required": required,
            "forbidden": rc.spec_patterns(source, "forbidden") + silent_patterns(lane)
            + list(rc.RACE_FORBIDDEN)}
    kept = {k: v for k, v in expectations.items() if k != "logContracts"}
    driver = dict(source["driver"], steps=lane_steps(lane, source))
    own_tags = {"-".join(lane.source.split("-")[:n]) for n in (1, 2)}
    dropped = own_tags | {"flown", "reading-run", "reading-iteration"}
    dimensions = {"D14": source["dimensionsCovered"]["D14"], "D19": ["integration"]}
    return {
        "schema": 1,
        "id": lane.lane_id,
        "tier": "operator",
        "description": "%s flown inside a race: %d exchanges with the shared folder, a rival whose "
                       "flights are in the world, and every pin of the single-player lane."
                       % (lane.source, len(lane.exchanges)),
        "instanceProfile": source["instanceProfile"],
        "tags": ["race", lane.short, "integration"]
        + [t for t in source.get("tags", []) if t not in dropped],
        "fixture": dict(source["fixture"], race={"sharedFolder": table.shared_folder},
                        raceOverlay={"from": table.overlay, "slot": table.player.slot}),
        "driver": driver,
        "dimensionsCovered": dimensions,
        "expectations": dict(kept, race={"gating": True, "structure": structure_block(table, lane)},
                             logContracts=logs),
        "runtime": {"budgetSeconds": source["runtime"]["budgetSeconds"]
                    + rc.SYNC_BUDGET * len(lane.exchanges)},
        "retry": source["retry"],
        "expectedFail": source["expectedFail"],
    }


def generate(table: Table, specs_by_id: Mapping[str, Dict]) -> Dict[str, str]:
    """Every generated file by its path under ``harness/``."""
    out = {}
    for lane in table.lanes:
        head = ["# GENERATED by %s from campaigns/%s/%s.toml and"
                % (rc.TOOL, TABLES_DIRNAME, table.name),
                "# %s. Do not edit: change those and run the tool again." % lane.source,
                "# What the flight and its patterns mean is written in the single-player spec.", "#",
                "# %s. Exchanges after: %s."
                % (lane.status, ", ".join(e.after for e in lane.exchanges)), ""]
        text = head + rc.write_toml(build_lane(table, lane, specs_by_id[lane.source]))
        out["scenarios/%s.toml" % lane.lane_id] = "\n".join(text) + "\n"
    return out
