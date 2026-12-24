"""Whether a race's shared folder is well formed: the structure facets of the raceParse row.

Multiplayer plan task T-21. ``raceparse`` asks whether a rival's data got into a save and
``racefolder`` whether private data got into the shared folder. This module asks whether what a
player shared holds together (design 6.3, 7.15): the standings form a chain, none is missing,
the newest one is whole, every file it names is there with the bytes it should have, and the
player's own copy of what he shared says the same as the folder.

``measure`` reads every player of a folder snapshot into numbers, the FACETS below.
``evaluate`` holds them against the windows a lane declares in ``[expectations.race.structure]``
for the player of each site slot (slots are given out in joining order, so a lane knows them;
player ids are new in every run).

A window over nothing is red, never green. A fault facet (``brokenLinks``, ``gaps``, ...) is 0
in a folder in which nothing was shared too, so each one also counts what it looked at and
reds when that is nothing. A count facet (``standings``, ``latestSeq``, ...) reds at 0 unless
the window says 0.

The reader follows ``StandingCodec.TryRead`` for the proof line, the header, the look and the rows
that name files, and ``OwnMirror.Scan`` for the chain. ``test_racestructure`` holds the key names
and limits against the C# source and the reader against files the C# writers made. Pure over in-memory file maps, stdlib only, ASCII only.
"""

from __future__ import annotations

import hashlib
import math
import re
from dataclasses import dataclass, field
from typing import Any, Dict, List, Mapping, Optional, Sequence, Tuple

import racefolder
import saveparse

STRUCTURE_BLOCK = "structure"          # nested under [expectations.race]
GATING_KEY = saveparse.GATING_KEY
PLAYERS_KEY = "players"
PLAYER_ROWS_KEY = "player"
SLOT_KEY = "slot"
SLOT_COUNT = 4                         # RaceSlots.SeatCount

# Counts of what is there. 0 is "nothing there" and reds unless the window is 0.
COUNT_FACETS: Tuple[str, ...] = (
    "standings",        # standings the game can use
    "latestSeq",        # the highest share number of any standing file, 0 with none
    "latestComplete",   # the highest usable standing with every file it names, 0 with none
    "links",            # standings that name the one before them with the bytes it has
    "cutFlights",       # flights the newest one ends earlier than one before it did (a merged Re-Fly)
)
# Counts of what is wrong. Each needs something it was read from.
FAULT_FACETS: Tuple[str, ...] = (
    "behind",           # standing files newer than latestComplete
    "brokenLinks",      # standings that do not follow the one before them
    "gaps",             # share numbers missing between 1 and the highest
    "unusable",         # standing files the game refuses
    "missingFiles",     # files a usable standing names that are not there
    "changedFiles",     # files it names that are there with other bytes
    "mirrorDiffs",      # differences between the save's own copy and the shared folder
    "supersededShared", # recordings the save has replaced (Re-Fly) that the newest one still has
)
# Per achievement: on how many dates the newest usable standing has it. 0 is as for a count.
DATES_KEY = "milestoneDates"
FACETS: Tuple[str, ...] = COUNT_FACETS + FAULT_FACETS

STATUS_REPORT = saveparse.STATUS_REPORT
STATUS_PASS = saveparse.STATUS_PASS
STATUS_FAIL = saveparse.STATUS_FAIL
STATUS_ERROR = "ERROR"

RACE_FORMAT = racefolder.RACE_FORMAT
MAX_SEQ = 999999999                    # RaceFileNames.MaxSeq
MAX_SEQ_STEP = 1000000                 # OwnMirror.MaxSeqStep: no game gave out a number beyond it
PROOF_LINE_PREFIX = b"// parsek-proof "  # StandingCodec.ProofLinePrefix
MIRROR_DIR = "own/"                    # under Parsek/Race/ (RacePaths.OwnStandings, OwnPayload)

ROW_CAP = 20


# ---------------------------------------------------------------------------
# One standing.
# ---------------------------------------------------------------------------


def name_hash(data: bytes) -> str:
    """RaceHash.Name64: the hash in a payload file's name."""
    return hashlib.sha1(data).hexdigest()[:16]


def proof_hash(data: bytes) -> str:
    """RaceHash.Proof256: what the chain and the proofs compare."""
    return hashlib.sha256(data).hexdigest()


def standing_name(seq: int) -> str:
    return "%06d.pstd" % seq


def with_proof(text: bytes) -> bytes:
    """StandingCodec.WithProof: the text and the line that proves it."""
    return text + PROOF_LINE_PREFIX + b"%d %s\n" % (len(text), proof_hash(text).encode("ascii"))


def proves_itself(data: bytes) -> bool:
    start = data.rfind(b"\n", 0, max(len(data) - 1, 0)) + 1
    return start > 0 and with_proof(data[:start]) == data


@dataclass(frozen=True)
class Standing:
    seq: int
    prev_seq: int                      # 0 for a player's first
    prev_hash: str
    slot: int
    newer: bool                        # a newer race format: linked like any other, never applied
    files: Tuple[str, ...] = ()        # every file it names, by its path in the player's folder
    tree_proofs: Mapping[str, str] = field(default_factory=dict)   # tree file -> SHA-256
    recordings: Tuple[Tuple[str, str, str, str], ...] = ()         # id, tree id, prec, ghost
    milestones: Tuple[Tuple[str, float], ...] = ()                 # id, date
    ends: Mapping[str, float] = field(default_factory=dict)        # recording id -> its end


class _Refused(Exception):
    pass


_SAFE_ID_RE = re.compile(r"^[A-Za-z0-9_-]{1,40}$")
_NAME64_RE = re.compile(r"^[0-9a-f]{16}$")
_PROOF256_RE = re.compile(r"^[0-9a-f]{64}$")
_STAMP_RE = re.compile(r"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z$")
_INT_RE = re.compile(r"^[+-]?[0-9]{1,10}$")


def _text(node: saveparse.SfsNode, key: str) -> str:
    value = node.value(key)
    if not value:
        raise _Refused("missing:%s" % key)
    return value


def _int(node: saveparse.SfsNode, key: str, low: int, high: int) -> int:
    text = _text(node, key)
    if not _INT_RE.match(text) or not low <= int(text) <= high:
        raise _Refused("bad-value:%s" % key)
    return int(text)


def _number(node: saveparse.SfsNode, key: str) -> float:
    text = _text(node, key)
    try:
        value = float(text)
    except ValueError:
        raise _Refused("bad-value:%s" % key)
    if not math.isfinite(value):
        raise _Refused("bad-number:%s" % key)
    return value


def _match(node: saveparse.SfsNode, key: str, pattern: "re.Pattern[str]", reason: str) -> str:
    text = _text(node, key)
    if not pattern.match(text):
        raise _Refused("%s:%s" % (reason, key))
    return text


def _rows(standing: saveparse.SfsNode, block: str, row: str) -> List[saveparse.SfsNode]:
    node = standing.first(block)
    return node.nodes_named(row) if node is not None else []


def read_standing(data: bytes, player: str, seq: int) -> Tuple[Optional[Standing], str]:
    """``(standing, "")``, or ``(None, why the game refuses the file)``."""
    if not proves_itself(data):
        return None, "still-arriving"
    try:
        parsed = saveparse.parse_sfs(data.decode("utf-8"))
    except UnicodeDecodeError:
        return None, "not-text"
    node = parsed.root.first("STANDING") if parsed.ok else None
    if node is None:
        return None, parsed.error or "missing:STANDING"
    try:
        newer = _int(node, "raceFormat", 1, MAX_SEQ) > RACE_FORMAT
        if _text(node, "playerId") != player:
            raise _Refused("other-player")
        if _int(node, "seq", 1, MAX_SEQ) != seq:
            raise _Refused("other-seq")
        _match(node, "exportedRealTime", _STAMP_RE, "bad-value")
        _number(node, "frontierUT")
        prev_hash = node.value("prevHash") or ""
        prev_seq = _int(node, "prevSeq", 1, seq - 1) if node.value("prevSeq") else 0
        # Both or neither: a player's first standing names none before it.
        if bool(prev_hash) != bool(prev_seq) or (prev_hash and not _PROOF256_RE.match(prev_hash)):
            raise _Refused("bad-value:prevHash")
        look = node.first("LOOK")
        if look is None:
            raise _Refused("missing:LOOK")
        _text(look, "displayName")
        _int(look, "look", 0, SLOT_COUNT - 1)   # RaceSlots.LookCount, the same number
        slot = _int(look, "siteSlot", 0, SLOT_COUNT - 1)

        files: List[str] = []
        proofs: Dict[str, str] = {}
        ids = set()
        for row in _rows(node, "TREES", "TREE"):
            tree = _match(row, "id", _SAFE_ID_RE, "unsafe-id")
            path = "payload/trees/%s.%s.cfg" % (tree, _match(row, "hash", _NAME64_RE, "bad-value"))
            proofs[path] = _match(row, "proof", _PROOF256_RE, "bad-value")
            files.append(path)
            if tree in ids:
                raise _Refused("duplicate:TREE")
            ids.add(tree)
        recordings: List[Tuple[str, str, str, str]] = []
        ends: Dict[str, float] = {}
        ids = set()
        for row in _rows(node, "RECORDINGS", "REC"):
            rec = _match(row, "id", _SAFE_ID_RE, "unsafe-id")
            tree = _match(row, "tree", _SAFE_ID_RE, "unsafe-id")
            _number(row, "startUT")
            ends[rec] = _number(row, "endUT")
            _int(row, "recordingFormatVersion", 0, MAX_SEQ)
            _int(row, "recordingSchemaGeneration", 0, MAX_SEQ)
            prec = "payload/%s.%s.prec" % (rec, _match(row, "prec", _NAME64_RE, "bad-value"))
            ghost = ""
            if row.value("ghost"):
                ghost = "payload/%s.%s_ghost.craft" % (
                    rec, _match(row, "ghost", _NAME64_RE, "bad-value"))
            files += [prec] + ([ghost] if ghost else [])
            recordings.append((rec, tree, prec, ghost))
            if rec in ids:
                raise _Refused("duplicate:REC")
            ids.add(rec)
        milestones: List[Tuple[str, float]] = []
        for row in _rows(node, "MILESTONES", "M"):
            date = (_text(row, "id"), _number(row, "ut"))
            if date in milestones:
                raise _Refused("duplicate:M")
            milestones.append(date)
            _int(row, "since", 1, seq)
    except _Refused as refused:
        return None, str(refused)
    return Standing(seq, prev_seq, prev_hash, slot, newer, tuple(files), proofs,
                    tuple(recordings), tuple(milestones), ends), ""


# ---------------------------------------------------------------------------
# One player's folder, as numbers.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class MirrorInput:
    """The own copy in one produced save: ``files`` by their path under ``Parsek/Race/own/``.
    ``superseded``: the recordings that save's Re-Flys replaced (RECORDING_SUPERSEDES)."""

    save: str
    player: str
    files: Mapping[str, bytes]
    superseded: Tuple[str, ...] = ()


@dataclass
class PlayerFacts:
    player: str
    slot: Optional[int] = None         # None: neither a standing nor the join record says
    values: Dict[str, int] = field(default_factory=lambda: {f: 0 for f in FACETS})
    # Of each fault facet: how many things it was read from, and in words what they are.
    read: Dict[str, int] = field(default_factory=lambda: {f: 0 for f in FAULT_FACETS})
    faults: Dict[str, List[str]] = field(default_factory=lambda: {f: [] for f in FAULT_FACETS})
    # Standings whose predecessor is gone: pruned, or never copied out. Seen in `gaps`.
    unlinked: int = 0
    # Of the newest usable standing: achievement -> on how many dates.
    dates: Dict[str, int] = field(default_factory=dict)

    def fault(self, facet: str, what: str) -> None:
        self.values[facet] += 1
        self.faults[facet].append(what)

    def to_dict(self) -> Dict:
        return {"player": self.player, "slot": self.slot, "facets": dict(self.values),
                "read": dict(self.read), "unlinked": self.unlinked,
                DATES_KEY: dict(sorted(self.dates.items())),
                "faults": {f: v[:ROW_CAP] for f, v in self.faults.items() if v}}


READ_FROM: Mapping[str, str] = {
    "behind": "standing file", "brokenLinks": "standing that names the one before it",
    "gaps": "standing file", "unusable": "standing file",
    "missingFiles": "file named by a usable standing",
    "changedFiles": "file named by a usable standing that is there",
    "mirrorDiffs": "file in the own copy of a save of this player",
    "supersededShared": "recording a Re-Fly replaced in a save of this player",
}


def _seq_of(path: str) -> int:
    """The share number of ``standings/<name>``, 0 for any other file. One number has one name."""
    if not path.startswith("standings/") or not re.match(r"^standings/[0-9]{6,9}\.pstd$", path):
        return 0
    seq = int(path[len("standings/"):-len(".pstd")])
    return seq if path == "standings/" + standing_name(seq) else 0


def _slot_of_record(data: Optional[bytes]) -> Optional[int]:
    parsed = saveparse.parse_sfs((data or b"").decode("utf-8", errors="replace"))
    try:
        return _int(parsed.root, "siteSlot", 0, SLOT_COUNT - 1) if parsed.ok else None
    except _Refused:
        return None


def _measure_chain(facts: PlayerFacts, files: Mapping[str, bytes],
                   seqs: Sequence[int]) -> List[Standing]:
    """The usable standings, oldest first."""
    usable: List[Standing] = []
    before = 0                         # the last one that reads, of a newer format too
    for seq in seqs:
        name = standing_name(seq)
        standing, reason = read_standing(files["standings/" + name], facts.player, seq)
        if standing is None:
            facts.fault("unusable", "%s: %s" % (name, reason))
            continue
        if standing.prev_seq == 0:
            if before:
                facts.read["brokenLinks"] += 1
                facts.fault("brokenLinks", "%s names none before it, and %s is there"
                            % (name, standing_name(before)))
        elif standing.prev_seq not in seqs:
            facts.unlinked += 1
        else:
            facts.read["brokenLinks"] += 1
            # A file that does not read is still what the next one says it should have been.
            there = proof_hash(files["standings/" + standing_name(standing.prev_seq)])
            if there != standing.prev_hash:
                facts.fault("brokenLinks", "%s names %s with other bytes than it has"
                            % (name, standing_name(standing.prev_seq)))
            elif before > standing.prev_seq:
                facts.fault("brokenLinks", "%s names %s, and %s is between them"
                            % (name, standing_name(standing.prev_seq), standing_name(before)))
            else:
                facts.values["links"] += 1
        before = seq
        if standing.newer:
            facts.fault("unusable", "%s: format-newer" % name)
        else:
            usable.append(standing)
    return usable


def _measure_payload(facts: PlayerFacts, files: Mapping[str, bytes],
                     usable: Sequence[Standing]) -> None:
    named: Dict[str, None] = {}
    proofs: Dict[str, str] = {}
    for standing in usable:
        named.update(dict.fromkeys(standing.files))
        proofs.update(standing.tree_proofs)
        for tree_path in standing.tree_proofs:
            tree = saveparse.parse_sfs(files.get(tree_path, b"").decode("utf-8", errors="replace"))
            rows = {row.value("id"): row for row in _rows(tree.root, "PROOFS", "P")}
            for rec, tree_id, prec, ghost in standing.recordings:
                if rec not in rows or not tree_path.startswith("payload/trees/%s." % tree_id):
                    continue
                proofs[prec] = rows[rec].value("prec") or ""
                if ghost:
                    proofs[ghost] = rows[rec].value("ghost") or ""
    facts.read["missingFiles"] = len(named)
    for path in named:
        data = files.get(path)
        if data is None:
            facts.fault("missingFiles", path)
            continue
        facts.read["changedFiles"] += 1
        expected = re.search(r"\.([0-9a-f]{16})(?:\.prec|_ghost\.craft|\.cfg)$", path)
        if expected is None or name_hash(data) != expected.group(1):
            facts.fault("changedFiles", "%s: not the bytes its name says" % path)
        elif path not in proofs:
            facts.fault("changedFiles", "%s: its tree file has no proof of it" % path)
        elif proof_hash(data) != proofs[path]:
            facts.fault("changedFiles", "%s: not the bytes its proof says" % path)


def _exchange_files(player: str, files: Mapping[str, bytes]) -> Dict[str, bytes]:
    """The files of one player that are part of the exchange: no conflict copy, no cut-off write."""
    return {path: data for path, data in files.items()
            if racefolder.classify_file("players/%s/%s" % (player, path))[0]
            in racefolder.EXCHANGE_KINDS}


def _named_files(player: str, files: Mapping[str, bytes]) -> set:
    named = set()
    for path, data in files.items():
        seq = _seq_of(path)
        standing = read_standing(data, player, seq)[0] if seq else None
        if standing is not None:
            named.update(standing.files)
    return named


def _measure_mirror(facts: PlayerFacts, shared: Mapping[str, bytes], mirror: MirrorInput) -> None:
    """The join record and the standings must be the same on both sides. The own copy keeps a
    payload file only until it is in the shared folder (design 6.3), so one that is only there
    is no difference, and one that is only here is one when a standing names it."""
    own = _exchange_files(facts.player, mirror.files)
    named = _named_files(facts.player, own)
    facts.read["mirrorDiffs"] += len(own)
    for path in sorted(set(own) | set(shared)):
        payload = path.startswith("payload/")
        if path not in own:
            if not payload:
                facts.fault("mirrorDiffs", "%s: %s is only in the shared folder"
                            % (mirror.save, path))
        elif path not in shared:
            if not payload or path in named:
                facts.fault("mirrorDiffs", "%s: %s is only in the save's own copy"
                            % (mirror.save, path))
        elif own[path] != shared[path]:
            facts.fault("mirrorDiffs", "%s: %s differs" % (mirror.save, path))


def measure(folder_files: Mapping[str, bytes],
            mirrors: Sequence[MirrorInput] = ()) -> Tuple[PlayerFacts, ...]:
    """Every player folder of a shared folder held in memory, by player id."""
    by_player: Dict[str, Dict[str, bytes]] = {}
    for raw, data in folder_files.items():
        parts = raw.replace("\\", "/").lstrip("/").split("/", 2)
        if len(parts) == 3 and parts[0] == "players" and racefolder.PLAYER_ID_RE.match(parts[1]):
            by_player.setdefault(parts[1], {})[parts[2]] = data
    out: List[PlayerFacts] = []
    for player in sorted(by_player):
        files = _exchange_files(player, by_player[player])
        facts = PlayerFacts(player)
        there = sorted(filter(None, map(_seq_of, files)))
        seqs: List[int] = []
        for seq in there:
            if seq - (seqs[-1] if seqs else 0) > MAX_SEQ_STEP:
                facts.fault("unusable", "%s: seq-too-high" % standing_name(seq))
            else:
                seqs.append(seq)
        usable = _measure_chain(facts, files, seqs)
        complete = [s.seq for s in usable if all(path in files for path in s.files)]
        # A later look or site travels in the standings and wins over the join record.
        facts.slot = usable[-1].slot if usable else _slot_of_record(files.get("player.cfg"))
        facts.read.update(behind=len(seqs), gaps=len(seqs), unusable=len(there))
        facts.values["standings"] = len(usable)
        facts.values["latestSeq"] = seqs[-1] if seqs else 0
        facts.values["latestComplete"] = complete[-1] if complete else 0
        for seq in seqs:
            if seq > facts.values["latestComplete"]:
                facts.fault("behind", standing_name(seq))
        facts.values["gaps"] = facts.values["latestSeq"] - len(seqs)
        previous = 0
        for seq in seqs:
            if seq > previous + 1:
                facts.faults["gaps"].append("%d to %d" % (previous + 1, seq - 1))
            previous = seq
        _measure_payload(facts, files, usable)
        newest = usable[-1] if usable else None
        facts.values["cutFlights"] = sum(
            any(end < older.ends.get(rec, end) for older in usable[:-1])
            for rec, end in (newest.ends.items() if newest else ()))
        for milestone, _ in newest.milestones if newest else ():
            facts.dates[milestone] = facts.dates.get(milestone, 0) + 1
        shared = {rec for rec, _, _, _ in newest.recordings} if newest else set()
        for mirror in mirrors:
            if mirror.player == player:
                _measure_mirror(facts, files, mirror)
                facts.read["supersededShared"] += len(mirror.superseded) if newest else 0
                for rec in sorted(shared.intersection(mirror.superseded)):
                    facts.fault("supersededShared", "%s: %s" % (mirror.save, rec))
        out.append(facts)
    return tuple(out)


# ---------------------------------------------------------------------------
# The spec block and the evaluation.
# ---------------------------------------------------------------------------


def structure_block(race_block: Any) -> Optional[Mapping]:
    """The ``structure`` table of an ``[expectations.race]`` table, None when it has none."""
    block = race_block.get(STRUCTURE_BLOCK) if isinstance(race_block, Mapping) else None
    return block if isinstance(block, Mapping) else None


def armed(race_block: Any) -> bool:
    block = structure_block(race_block)
    return block is not None and block.get(GATING_KEY) is True


def validate(block: Any, prefix: str) -> List[str]:
    """Errors of an ``[expectations.race.structure]`` table (spec validation, pre-launch)."""
    if not isinstance(block, dict):
        return ["%s must be a table" % prefix]
    known = (GATING_KEY, PLAYERS_KEY, PLAYER_ROWS_KEY)
    errors = ["%s: unknown key %r (known: %s)" % (prefix, k, ", ".join(known))
              for k in sorted(map(str, block)) if k not in known]
    errors += saveparse._validate_gating(prefix, block)
    # Without one the block looks declared and asserts nothing.
    if PLAYERS_KEY not in block and not block.get(PLAYER_ROWS_KEY):
        errors.append("%s: asserts nothing - declare %s or a [[%s.%s]] row"
                      % (prefix, PLAYERS_KEY, prefix, PLAYER_ROWS_KEY))
    is_armed = block.get(GATING_KEY) is True
    if PLAYERS_KEY in block:
        errors += saveparse._validate_window("%s.%s" % (prefix, PLAYERS_KEY), block[PLAYERS_KEY])
        errors += saveparse._validate_armed_unreddable(prefix, block, (PLAYERS_KEY,))
    rows = block.get(PLAYER_ROWS_KEY, [])
    if not isinstance(rows, list) or not all(isinstance(row, dict) for row in rows):
        return errors + ["%s.%s must be rows ([[%s.%s]])"
                         % (prefix, PLAYER_ROWS_KEY, prefix, PLAYER_ROWS_KEY)]
    seen = set()
    for index, row in enumerate(rows):
        where = "%s.%s[%d]" % (prefix, PLAYER_ROWS_KEY, index)
        slot = row.get(SLOT_KEY)
        if isinstance(slot, bool) or not isinstance(slot, int) or not 0 <= slot < SLOT_COUNT:
            errors.append("%s.%s must be a site slot from 0 to %d, got %r"
                          % (where, SLOT_KEY, SLOT_COUNT - 1, slot))
        elif slot in seen:
            errors.append("%s: a second row for slot %d" % (where, slot))
        else:
            seen.add(slot)
        known_keys = (SLOT_KEY,) + FACETS + (DATES_KEY,)
        errors += ["%s: unknown key %r (known: %s)" % (where, k, ", ".join(known_keys))
                   for k in sorted(map(str, row)) if k not in known_keys]
        declared = [f for f in FACETS if f in row]
        dates = row.get(DATES_KEY, {})
        if DATES_KEY in row and not (isinstance(dates, dict) and dates):
            errors.append("%s.%s must be a table of achievements and how many dates each has"
                          % (where, DATES_KEY))
            continue
        for milestone, window in dates.items():
            errors += saveparse._validate_window("%s.%s.%s" % (where, DATES_KEY, milestone), window)
        errors += saveparse._validate_armed_unreddable(
            "%s.%s" % (where, DATES_KEY), dict(dates, **{GATING_KEY: is_armed}), tuple(dates))
        if not declared and not dates:
            errors.append("%s: asserts nothing - declare at least one of %s"
                          % (where, ", ".join(FACETS)))
        for facet in declared:
            errors += saveparse._validate_window("%s.%s" % (where, facet), row[facet])
        errors += saveparse._validate_armed_unreddable(
            where, dict(row, **{GATING_KEY: is_armed}), FACETS)
    return errors


@dataclass(frozen=True)
class StructureResult:
    """``status``: FAIL when armed and a window does not hold, else ERROR when armed and the
    snapshot or a save a window needs could not be read, else PASS when armed; REPORT unarmed,
    with the same mismatches and errors listed."""

    status: str
    gating: bool = False
    declared: bool = False
    players: Tuple[PlayerFacts, ...] = ()
    mismatches: Tuple[str, ...] = ()
    errors: Tuple[str, ...] = ()

    @property
    def failed(self) -> bool:
        return self.status == STATUS_FAIL

    @property
    def unevaluable(self) -> bool:
        return self.status == STATUS_ERROR

    def to_dict(self) -> Dict:
        return {"status": self.status, "gating": self.gating, "declared": self.declared,
                "players": [p.to_dict() for p in self.players],
                "mismatches": list(self.mismatches[:ROW_CAP]),
                "errors": list(self.errors[:ROW_CAP])}


def _says_zero(window: Any) -> bool:
    return (window.get("max") if isinstance(window, Mapping) else window) == 0


def _check(label: str, facet: str, window: Any, facts: PlayerFacts, out: List[str]) -> None:
    if facet in FAULT_FACETS and facts.read[facet] == 0:
        out.append("%s: nothing to read (no %s)" % (label, READ_FROM[facet]))
        return
    value = facts.values[facet]
    found: List[str] = []
    if facet in COUNT_FACETS and value == 0 and not _says_zero(window):
        found.append("%s: nothing to read (0)" % label)
    else:
        saveparse._check_window(label, window, value, found)
    detail = facts.faults.get(facet) or []
    if found and detail:
        found[0] += " (%s%s)" % ("; ".join(detail[:3]), "; ..." if len(detail) > 3 else "")
    out.extend(found)


def evaluate(race_block: Any, folder_files: Optional[Mapping[str, bytes]],
             folder_errors: Sequence[str] = (), mirrors: Sequence[MirrorInput] = (),
             unread_saves: Sequence[str] = ()) -> StructureResult:
    """``folder_files`` is the shared folder's snapshot, None when it did not read whole
    (``folder_errors`` says why); ``unread_saves`` names every produced save whose own copy
    could not be looked at."""
    block = structure_block(race_block)
    gating = armed(race_block)
    if folder_files is None:
        errors = tuple("race folder: %s" % e for e in folder_errors) or ("race folder not read",)
        return StructureResult(STATUS_ERROR if gating else STATUS_REPORT, gating,
                               block is not None, errors=errors)
    players = measure(folder_files, mirrors)
    mismatches: List[str] = []
    errors: List[str] = []
    prefix = "race.%s" % STRUCTURE_BLOCK
    if block is not None and PLAYERS_KEY in block:
        label = "%s.%s" % (prefix, PLAYERS_KEY)
        if not players and not _says_zero(block[PLAYERS_KEY]):
            mismatches.append("%s: nothing to read (no player folder)" % label)
        else:
            saveparse._check_window(label, block[PLAYERS_KEY], len(players), mismatches)
    for row in (block or {}).get(PLAYER_ROWS_KEY, []):
        slot = row.get(SLOT_KEY)
        where = "%s.slot%s" % (prefix, slot)
        found = [p for p in players if p.slot == slot]
        if len(found) != 1:
            lost = [p.player for p in players if p.slot is None]
            mismatches.append("%s: %s%s" % (
                where, "%d players say it is theirs: %s" % (
                    len(found), ", ".join(p.player for p in found)) if found
                else "nothing to read (no player has it)",
                "; no slot can be read of %s" % ", ".join(lost) if lost else ""))
            continue
        for facet in FACETS:
            if facet not in row:
                continue
            label = "%s.%s" % (where, facet)
            if facet in ("mirrorDiffs", "supersededShared") and unread_saves:
                errors += ["%s: save not read: %s" % (label, s) for s in unread_saves]
                if found[0].read[facet] == 0:
                    continue
            _check(label, facet, row[facet], found[0], mismatches)
        for milestone, window in row.get(DATES_KEY, {}).items():
            label, value = "%s.%s.%s" % (where, DATES_KEY, milestone), found[0].dates.get(milestone, 0)
            if not found[0].values["standings"] or (value == 0 and not _says_zero(window)):
                mismatches.append("%s: nothing to read (0)" % label)
            else:
                saveparse._check_window(label, window, value, mismatches)
    status = (STATUS_REPORT if not gating else STATUS_FAIL if mismatches
              else STATUS_ERROR if errors else STATUS_PASS)
    return StructureResult(status, gating, block is not None, players,
                           tuple(mismatches), tuple(errors))


def folder_problems(folder_files: Mapping[str, bytes]) -> Tuple[List[str], str]:
    """``(problems, summary)`` for a folder with no declared windows (the race harvest): what is
    wrong in any folder, whoever's it is. A gap or a half-arrived newest standing is no fault of
    a folder (design 6.3); both are in the summary."""
    players = measure(folder_files)
    names = {p.split("/")[1] for p in folder_files if p.startswith("players/") and p.count("/") > 1}
    problems = ["players/%s: not a player id, so nothing of it was read" % name
                for name in sorted(names - {p.player for p in players})]
    problems += ["%s: %s: %s" % (p.player, facet, fault) for p in players
                for facet in ("brokenLinks", "unusable", "missingFiles", "changedFiles")
                for fault in p.faults[facet]]
    summary = " ".join("%s:%s" % (p.player, ",".join(
        "%s=%d" % (f, p.values[f]) for f in FACETS if f not in ("mirrorDiffs", "supersededShared")))
        for p in players)
    return problems, summary or "no player folder"
