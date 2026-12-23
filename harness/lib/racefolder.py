"""What a lane's shared race folder may hold: the outbound half of the raceParse row.

Multiplayer plan task T-38. ``raceparse.leak_scan_files`` asks whether a RIVAL's data got into
the player's save. This module asks the other question: did anything PRIVATE get into the
shared folder that every player of the race reads? The rule is design 4.3 ("What crosses and
what never does") with 6.1, 6.3 and 7.12.

The scan works from what is ALLOWED, as the exporter does: every file must be one the exchange
has, and every key and node must be on the list below for its kind of file, so a value nobody
thought of is a finding rather than a pass. The lists mirror the C# writers;
``test_racefolder.WriterSourceSyncTests`` reads the C# side, so the pull request that shares a
new key names it here. Allowed values are then held against what the lane's own saves say is
private.

Leak classes (``FolderFinding.leak``):

  - ``file``: not a file of the exchange (a ``local.cfg``, a vessel snapshot, a save file);
  - ``key``: a key, node or comment that no writer of that file shares;
  - ``money``: funds, science or reputation, as such a key or as a value other than zero in a
    point of a trajectory (every point of the save's own file carries the three);
  - ``counter``: a trajectory with the save's own write counter, or in a layout the exporter
    does not write: the save's file, not the copy made for sharing;
  - ``text``: the note of a flight event that no replay reads (a crew transfer's names a kerbal);
  - ``path``: a path of somebody's PC (a drive, a network share, a home folder);
  - ``name``: a kerbal of the player's roster anywhere but on a flag, or the account or computer
    name of the PC that flew the lane. The name a player chose for the race is public;
  - ``save-name``: the name of a save of the lane;
  - ``recording``: a flight that the player's own save says is not committed;
  - ``rival``: another player's id, flight or mission in a player's folder.

What it cannot see, so that nobody reads a PASS as more than it is: whether a flight in an
older standing was withdrawn since (the save shows only its last state), the first name of a
rescued kerbal in a ship's name (stock's own words make the name), and a kerbal's name inside a
name the player typed, which goes out as typed (design 4.3).

Pure over an in-memory file map, stdlib only, ASCII only.
"""

from __future__ import annotations

import re
import struct
import zlib
from dataclasses import dataclass, field
from typing import Dict, FrozenSet, Iterable, List, Mapping, Optional, Sequence, Set, Tuple

import resourceq
import saveparse

STATUS_PASS = "PASS"
STATUS_FAIL = "FAIL"
STATUS_VACUOUS = "VACUOUS"
STATUS_ERROR = "ERROR"

LEAK_FILE = "file"
LEAK_KEY = "key"
LEAK_MONEY = "money"
LEAK_COUNTER = "counter"
LEAK_TEXT = "text"
LEAK_PATH = "path"
LEAK_NAME = "name"
LEAK_SAVE_NAME = "save-name"
LEAK_RECORDING = "recording"
LEAK_RIVAL = "rival"
LEAK_CLASSES = (LEAK_FILE, LEAK_KEY, LEAK_MONEY, LEAK_COUNTER, LEAK_TEXT, LEAK_PATH,
                LEAK_NAME, LEAK_SAVE_NAME, LEAK_RECORDING, LEAK_RIVAL)

# ---------------------------------------------------------------------------
# The files of the exchange (RaceFileNames.cs, RaceIds.cs; design 4.1).
# ---------------------------------------------------------------------------

KIND_RACE = "race"
KIND_PLAYER = "player"
KIND_STANDING = "standing"
KIND_TREE = "tree"
KIND_TRAJECTORY = "trajectory"
KIND_GHOST = "ghost"
KIND_LEFTOVER = "leftover"
KIND_UNKNOWN = "unknown"

PLAYER_ID_RE = re.compile(r"^p_[0-9a-f]{32}$")
_ID = r"(?P<id>[A-Za-z0-9_-]{1,40})"
_HASH = r"[0-9a-f]{16}"
_KIND_BY_PLACE = (
    (("standings",), re.compile(r"^[0-9]{6,9}\.pstd$"), KIND_STANDING),
    (("payload",), re.compile(r"^%s\.%s\.prec$" % (_ID, _HASH)), KIND_TRAJECTORY),
    (("payload",), re.compile(r"^%s\.%s_ghost\.craft$" % (_ID, _HASH)), KIND_GHOST),
    (("payload", "trees"), re.compile(r"^%s\.%s\.cfg$" % (_ID, _HASH)), KIND_TREE),
)


def _is_leftover(name: str) -> bool:
    """A write or a copy that was cut off (RaceFileNames.IgnoredTemporary). No reader takes it,
    but it lies in the folder, so its text is still searched."""
    lower = name.lower()
    return lower.endswith(".tmp") or ".bak." in lower or lower.endswith(".parsek-part")


def classify_file(path: str) -> Tuple[str, Optional[str], Optional[str]]:
    """``(kind, player id or None, recording or tree id or None)`` of a folder file."""
    parts = path.split("/")
    name = parts[-1]
    player = parts[1] if len(parts) > 2 and parts[0] == "players" else None
    if _is_leftover(name):
        return KIND_LEFTOVER, player, None
    if path == "race.cfg":
        return KIND_RACE, None, None
    if player is None or not PLAYER_ID_RE.match(player):
        return KIND_UNKNOWN, None, None
    if parts[2:] == ["player.cfg"]:
        return KIND_PLAYER, player, None
    for place, pattern, kind in _KIND_BY_PLACE:
        m = pattern.match(name)
        if m and tuple(parts[2:-1]) == place:
            return kind, player, m.groupdict().get("id")
    return KIND_UNKNOWN, player, None


# ---------------------------------------------------------------------------
# What each file may say.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class Allowed:
    values: FrozenSet[str] = frozenset()
    nodes: Mapping[str, "Allowed"] = field(default_factory=dict)


def _allowed(values: str = "", **nodes: Allowed) -> Allowed:
    return Allowed(frozenset(values.split()), dict(nodes))


# RaceDifficulty.cs. The starting funds and the gain multipliers in it are rules of the race,
# not what a player has.
DIFFICULTY = _allowed(
    "CanQuickLoad CanRestart CanLeaveToEditor "
    "AutoHireCrews MissingCrewsRespawn RespawnTimer BypassEntryPurchaseAfterResearch "
    "AllowStockVessels IndestructibleFacilities ResourceAbundance ReentryHeatScale "
    "EnableCommNet AllowOtherLaunchSites persistKerbalInventories "
    "StartingFunds StartingScience StartingReputation FundsGainMultiplier "
    "RepGainMultiplier ScienceGainMultiplier FundsLossMultiplier RepLossMultiplier "
    "RepLossDeclined "
    "AllowNegativeCurrency PressurePartLimits GPartLimits GKerbalLimits "
    "KerbalGToleranceMult ResourceTransferObeyCrossfeed ActionGroupsAlways "
    "BuildingImpactDamageMult PartUpgradesInSandbox PartUpgradesInCareer "
    "EnableFullSASInSandbox EnableKerbalExperience ImmediateLevelUp "
    "requireSignalForControl plasmaBlackout rangeModifier DSNModifier "
    "occlusionMultiplierVac occlusionMultiplierAtm enableGroundStations")
MOD_LIST = _allowed(MOD=_allowed("id version"))

# RaceManifestCodec.WriteRace and WritePlayer.
RACE = _allowed(
    "raceFormat raceId name createdRealTime gameMode difficultyDigest ladderId dateUnit "
    "calendar alternateSites endRealTime noRetakes testGame siteTableId contentTableId "
    "allowUnscoredPlay parsekVersion",
    DIFFICULTY=DIFFICULTY, PART_SETS=_allowed("SET"), MOD_LIST=MOD_LIST)
PLAYER = _allowed("raceFormat raceId playerId displayName kind look siteSlot joinedRealTime")

# StandingCodec.Write. MILESTONES and the two lists of DISCLOSURE are the milestone and
# disclosure tasks' (R3E-11, R3E-15), named ahead of them from design 6.1.
_MARK = _allowed("kind detail ut")
_NAMED = _allowed("id name")
STANDING = _allowed(STANDING=_allowed(
    "raceFormat seq playerId exportedRealTime prevSeq prevHash note signature frontierUT",
    LOOK=_allowed("displayName look siteSlot"),
    RECORDINGS=_allowed(REC=_allowed(
        "id tree startUT endUT prec ghost recordingFormatVersion recordingSchemaGeneration",
        TOOL=_MARK, UNCOUNTED=_allowed("why name ut"))),
    TREES=_allowed(TREE=_allowed("id hash proof")),
    MILESTONES=_allowed(M=_allowed("id ut recordingId since")),
    NAMES=_allowed(VESSEL=_NAMED, MISSION=_NAMED),
    DISCLOSURE=_allowed(SAVE_MARK=_MARK, MOD_LIST=MOD_LIST, DIFFICULTY=DIFFICULTY)))

# RaceTreeFile.Shared and RaceExportSource.AddProofs.
_POSITION = _allowed("body lat lon alt rotX rotY rotZ rotW rotationRecorded situation")
TREE = _allowed(
    RECORDING_TREE=_allowed(
        "id treeName rootRecordingId treeFormatVersion recordingSchemaGeneration",
        RECORDING=_allowed(
            "recordingId vesselName treeId explicitStartUT explicitEndUT terminalState "
            "terminalPredicted quietEnd endpointPhase endpointBodyName tOrbInc tOrbEcc tOrbSma "
            "tOrbLan tOrbArgPe tOrbMna tOrbEpoch tOrbBody terrainHeightAtEnd "
            "recordingFormatVersion recordingSchemaGeneration chainId chainIndex chainBranch "
            "isDebris parentAnchorRecordingId splitRuleVersion parentBranchPointId "
            "childBranchPointId vesselPersistentId switchSegmentSessionId",
            TERMINAL_POSITION=_POSITION, SURFACE_POSITION=_POSITION),
        BRANCH_POINT=_allowed("id ut type parentId childId")),
    PROOFS=_allowed(P=_allowed("id prec ghost")))

# PublicGhostProjection.Vessel. The last two lines of the module are the fields of
# ModPartModuleTable's rows, which the exporter keeps for those modules only; here they pass in
# any module, because they are poses and switches and none can name anybody.
_MODULE = _allowed(
    "name moduleID animTime animSwitch animState animStates state stateString StateName "
    "deployState deployPercent deploy aeroDeployAngle deployAngle isDeployed isDamaged "
    "LegExtension persistentState reverseOrientation size originalSize caseId isOn isBlinking "
    "blinkRate lightR lightG lightB movementTransformName rotationAngle pitchAngle "
    "isJettisoned activejettisonName shroudHideOverride fsm nArcs visibilityState spawnState "
    "showMesh parsekStructureShown NodeSetIdx isDecoupled currentVariant selectedVariant "
    "variantName moduleVariantName currentSubtype currentScaleFactor currentScale defaultScale "
    "active available DryCost OriginalCrewCapacity currentflagUrl flagSize flagDisplayed "
    "displayingPortrait isMirrored nominalAmountRecip thrustPercentage independentThrottle "
    "runningPrimary targetExtension targetAngle mirrorRotation reverseThrust inverted "
    "servoTransformPosition servoTransformRotation swap commandedPosition correction_0 "
    "correction_1 currentFactor selectedObject selectedTexture isSideA selectedIndex toggleSoot "
    "numSegments bladeNumber bladeLengthSlider engineLengthSlider invertMotion numModel "
    "transformsVisible seed "
    "currentState prefabBaseURL "
    "Deployed EngineIgnited IsDeployed SavedState deployed deploymentState lightsOn "
    "nextIsReverse reverseAnimation scanning fairingEnabled broken Rotating fullyDeployed "
    "flameout experimentNumber experimentsNumber parsekPanelKept",
    XSECTION=_allowed("h r"),
    PARACHUTE=_allowed(
        "parachuteName baseParachuteName capName preDeploymentAnimation deploymentAnimation "
        "preDeploymentSpeed deploymentSpeed forcedOrientation maxRotation preDeployedDiameter "
        "deployedDiameter referenceDiameter canopyCount depState"),
    CHUTE=_allowed("chuteID modelID"),
    STOREDPARTS=_allowed(STOREDPART=_allowed("partName")))
GHOST = _allowed(SNAPSHOT_SIDECAR=_allowed(VESSEL=_allowed(
    "type lastUT root CoM",
    CTRLSTATE=_allowed("mainThrottle"),
    PART=_allowed(
        "name part persistentId parent attN srfN sym moduleVariantName flag pos position rot "
        "rotation",
        PARTDATA=_allowed("pos rot tpersID"),
        RESOURCE=_allowed("name amount maxAmount"),
        MODULE=_MODULE))))
# PublicGhostProjection.IsDecal.
_DECAL_RE = re.compile(r"^Flag.*(?:Active|TexturePath)$")

ALLOWED_BY_KIND: Mapping[str, Allowed] = {
    KIND_RACE: RACE, KIND_PLAYER: PLAYER, KIND_STANDING: STANDING, KIND_TREE: TREE,
    KIND_GHOST: GHOST}

# StandingCodec.ProofLinePrefix: the one comment any shared file has, as the last line.
_PROOF_LINE_RE = re.compile(r"^// parsek-proof [0-9]+ [0-9a-f]{64}$")
_MONEY_KEY_RE = re.compile(r"funds|science|reputation|^sci$|^rep$|currency", re.I)

# The names a player gives a vessel, a mission, the race or himself. One that IS a kerbal's name
# must have been replaced; one that only holds it was typed and goes out as typed (design 4.3).
_TYPED_NAME_RE = re.compile(r"(?:^name|(?:^|/)displayName|NAMES/VESSEL/name|NAMES/MISSION/name"
                            r"|RECORDING/vesselName|RECORDING_TREE/treeName)$")
_GROUP_NUMBER_RE = re.compile(r"( #[0-9a-f]+)+$")

# ---------------------------------------------------------------------------
# ConfigNode text as the race's writers lay it out: one value, name, brace or comment a line.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class CfgLine:
    number: int
    parents: Tuple[str, ...]
    key: Optional[str]       # None for a node's name and for a comment
    text: str                # the value, the node's name or the comment
    comment: bool = False

    @property
    def where(self) -> str:
        return "/".join(self.parents + ((self.key,) if self.key is not None else (self.text,)))


def read_cfg(text: str) -> Tuple[List[CfgLine], Optional[str]]:
    """``(lines, error)``. Stricter than stock's reader on purpose: a file the race's writers
    did not lay out is an error, never a file read half."""
    out: List[CfgLine] = []
    stack: List[str] = []
    name: Optional[str] = None
    for number, raw in enumerate(text.lstrip("\ufeff").split("\n"), start=1):
        line = raw.strip()
        if not line:
            continue
        if name is not None and line != "{":
            return out, "line %d: no brace after the node name %r" % (number, name)
        if line == "{":
            if name is None:
                return out, "line %d: a brace without a node name" % number
            stack.append(name)
            name = None
        elif line == "}":
            if not stack:
                return out, "line %d: a closing brace too many" % number
            stack.pop()
        elif line.startswith("//"):
            out.append(CfgLine(number, tuple(stack), None, line, comment=True))
        elif "=" in line:
            key, _, value = line.partition("=")
            out.append(CfgLine(number, tuple(stack), key.strip(), value.strip()))
        else:
            out.append(CfgLine(number, tuple(stack), None, line))
            name = line
    if stack or name is not None:
        return out, "it ends inside a node"
    return out, None


# ---------------------------------------------------------------------------
# The shared trajectory (TrajectorySidecarV2.cs, TrajectoryColumnCodec.cs).
# ---------------------------------------------------------------------------

TRAJECTORY_MAGIC = b"PSK0"
SHARED_LAYOUT = 2               # RaceFormat.RecordingLayout
MAX_BODY_BYTES = 32 * 1024 * 1024
_V2_HEADER = struct.Struct("<BBiiI")
_ORBIT_SEGMENT_BYTES = 105
_PART_EVENT_BYTES = 28
_FLAG_EVENT_BYTES = 68
_SECTION_HEADER_BYTES = 53
# The point columns in wire order: name, width, and the bit of the constant mask (0: never
# constant).
_COLUMNS = (("ut", 8, 0), ("lat", 8, 0), ("lon", 8, 0), ("alt", 8, 0), ("rotX", 4, 0),
            ("rotY", 4, 0), ("rotZ", 4, 0), ("rotW", 4, 0), ("velX", 4, 0), ("velY", 4, 0),
            ("velZ", 4, 0), ("body", 4, 1), ("funds", 8, 2), ("science", 4, 4),
            ("reputation", 4, 8), ("clearance", 8, 16), ("flags", 1, 32))
_MONEY_COLUMNS = frozenset(("funds", "science", "reputation"))

# SegmentEventType, by PublicTrajectoryProjection.IsReplayed: TimeJump, FlagPickedUp,
# CrossBodyTeleport, HeldPartPose, HeldPartReleased.
REPLAYED_EVENT_TYPES = frozenset((8, 9, 10, 11, 12))
_FLAG_PICKED_UP = 9


@dataclass(frozen=True)
class Trajectory:
    layout: int
    counter: int                            # the header's sidecar epoch
    recording_id: str
    strings: Tuple[str, ...] = ()
    flag_strings: FrozenSet[str] = frozenset()
    money: Tuple[str, ...] = ()             # "<list>.<column>" that holds more than zeroes
    noted_events: Tuple[Tuple[int, str], ...] = ()


class _Reader:
    def __init__(self, data: bytes, at: int = 0):
        self.data, self.at = data, at

    def take(self, count: int) -> bytes:
        if count < 0 or self.at + count > len(self.data):
            raise ValueError("it ends early")
        self.at += count
        return self.data[self.at - count:self.at]

    def int32(self) -> int:
        return struct.unpack("<i", self.take(4))[0]

    def rows(self, width: int) -> List[bytes]:
        count = self.int32()
        if count < 0 or count * width > len(self.data) - self.at:
            raise ValueError("a list of %d rows does not fit" % count)
        return [self.take(width) for _ in range(count)]

    def string(self) -> str:
        length = shift = 0
        while True:
            byte = self.take(1)[0]
            length |= (byte & 0x7F) << shift
            if not byte & 0x80:
                return self.take(length).decode("utf-8")
            shift += 7
            if shift > 28:
                raise ValueError("a string length that is none")

    def points(self, label: str) -> List[str]:
        """Steps over one point list; the money columns of it that hold more than zeroes.
        Those columns are stored without a predictor, so all bytes zero means all values zero."""
        count = self.int32()
        if count == 0:
            return []
        if count < 0 or count > len(self.data):
            raise ValueError("a list of %d points does not fit" % count)
        constant = self.take(1)[0]
        if constant & ~0x3F:
            raise ValueError("unknown bits in the constant mask")
        held = [name for name, width, bit in _COLUMNS if constant & bit
                and any(self.take(width)) and name in _MONEY_COLUMNS]
        held += [name for name, width, bit in _COLUMNS if not constant & bit
                 and any(self.take(width * count)) and name in _MONEY_COLUMNS]
        return ["%s.%s" % (label, name) for name in held]


def read_trajectory(data: bytes) -> Trajectory:
    """Raises ``ValueError`` for a file that is no whole trajectory. One in another layout than
    the race's is returned with its header alone."""
    try:
        head = _Reader(data)
        if head.take(4) != TRAJECTORY_MAGIC:
            raise ValueError("no trajectory file")
        layout, _generation, counter = head.int32(), head.int32(), head.int32()
        recording_id = head.string()
        if layout != SHARED_LAYOUT:
            return Trajectory(layout, counter, recording_id)
        flags, codec, length, packed, crc = _V2_HEADER.unpack(head.take(_V2_HEADER.size))
        if codec != 1 or packed != len(data) - head.at or not 0 < length <= MAX_BODY_BYTES:
            raise ValueError("a header that does not fit the file")
        inflater = zlib.decompressobj(-15)
        body = inflater.decompress(data[head.at:], length + 1)
        if (len(body) != length or inflater.unused_data
                or zlib.crc32(body, zlib.crc32(bytes([flags]))) != crc):
            raise ValueError("a body that does not match its header")

        r = _Reader(body)
        count = r.int32()
        if count < 0 or count > len(body):
            raise ValueError("a string table that does not fit")
        strings = tuple(r.string() for _ in range(count))

        def text_at(index: int) -> str:
            if not 0 <= index < len(strings):
                raise ValueError("a string index out of range")
            return strings[index]

        money = r.points("points")
        r.rows(_ORBIT_SEGMENT_BYTES)
        r.rows(_PART_EVENT_BYTES)
        flag_strings: Set[str] = set()
        for row in r.rows(_FLAG_EVENT_BYTES):
            flag_strings.update(text_at(i) for i in struct.unpack_from("<iiii", row, 8))
        noted = []
        for row in r.rows(16):
            _ut, kind, details = struct.unpack("<dii", row)
            if details < 0:
                continue
            if kind == _FLAG_PICKED_UP:
                flag_strings.add(text_at(details))
            elif kind not in REPLAYED_EVENT_TYPES:
                noted.append((kind, text_at(details)))
        sections = r.int32()
        if sections < 0 or sections > len(body):
            raise ValueError("a list of sections that does not fit")
        for i in range(sections):
            r.take(_SECTION_HEADER_BYTES)
            money += r.points("section[%d].frames" % i)
            money += r.points("section[%d].bodyFixedFrames" % i)
            r.rows(_ORBIT_SEGMENT_BYTES)
        if r.at != len(body):
            raise ValueError("bytes left over behind the last section")
        return Trajectory(layout, counter, recording_id, strings, frozenset(flag_strings),
                          tuple(money), tuple(noted))
    except (struct.error, zlib.error, UnicodeDecodeError) as exc:
        raise ValueError(str(exc))


# ---------------------------------------------------------------------------
# What the lane's own saves say is private.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class SaveFacts:
    """What the scan needs of one produced save."""

    name: str
    player: Optional[str]                       # its own player, None in no race
    kerbals: FrozenSet[str] = frozenset()
    committed: FrozenSet[str] = frozenset()     # recording and mission ids
    uncommitted: FrozenSet[str] = frozenset()


def _nodes_deep(node: saveparse.SfsNode, name: str) -> Iterable[saveparse.SfsNode]:
    for child in node.nodes:
        if child.name == name:
            yield child
        else:
            yield from _nodes_deep(child, name)


def save_facts(name: str, player: Optional[str], root: saveparse.SfsNode) -> SaveFacts:
    """A flight is uncommitted when its mission is still being flown or waits for its merge
    (``isActive`` / ``isPending``), or when it is itself ``NotCommitted`` (an open Re-Fly), and
    no committed mission of the save has it too."""
    kerbals: Set[str] = set()
    committed: Set[str] = set()
    uncommitted: Set[str] = set()
    for game in root.nodes_named("GAME"):
        for roster in game.nodes_named("ROSTER"):
            kerbals.update(k.value("name") or "" for k in roster.nodes_named("KERBAL"))
        for scenario in game.nodes_named("SCENARIO"):
            if scenario.value("name") != "ParsekScenario":
                continue
            for tree in _nodes_deep(scenario, "RECORDING_TREE"):
                is_open = "True" in (tree.value("isActive"), tree.value("isPending"))
                (uncommitted if is_open else committed).add(tree.value("id") or "")
                for rec in tree.nodes_named("RECORDING"):
                    unsettled = is_open or rec.value("mergeState") in ("NotCommitted", "0")
                    (uncommitted if unsettled else committed).add(rec.value("recordingId") or "")
    return SaveFacts(name, player, frozenset(kerbals - {""}), frozenset(committed - {""}),
                     frozenset(uncommitted - committed - {""}))


# ---------------------------------------------------------------------------
# The scan.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class FolderFinding:
    path: str
    leak: str                    # one of LEAK_CLASSES
    detail: str
    line: Optional[int] = None

    def describe(self) -> str:
        return "%s in %s%s: %s" % (self.leak, self.path,
                                   ":%d" % self.line if self.line is not None else "", self.detail)


@dataclass(frozen=True)
class FolderReport:
    """``status``: FAIL with any finding, else ERROR when a file could not be read whole, else
    VACUOUS when the folder holds no race, else PASS."""

    status: str
    findings: Tuple[FolderFinding, ...] = ()
    errors: Tuple[str, ...] = ()
    files_by_kind: Mapping[str, int] = field(default_factory=dict)
    players: int = 0
    # Players with a save in the lane, whose flights could be held against it.
    players_with_save: int = 0

    @property
    def leaked(self) -> bool:
        return bool(self.findings)

    def to_dict(self, cap: int) -> Dict:
        return {"status": self.status, "findingCount": len(self.findings),
                "leaks": sorted({f.leak for f in self.findings}),
                "findings": [f.describe() for f in self.findings[:cap]],
                "errors": list(self.errors[:cap]), "filesByKind": dict(self.files_by_kind),
                "players": self.players, "playersWithSave": self.players_with_save}


_PC_PATH_RE = re.compile(
    r"(?<![A-Za-z0-9])[A-Za-z]:[\\/]"           # C:\ or C:/
    r"|\\\\[^\\/\s]+[\\/]"                      # \\server\
    r"|(?:^|[\\/\s\"'=])(?:Users|home)[\\/][^\\/\s]", re.I)

# Account names that say nothing about anybody and are words of ordinary text.
GENERIC_MACHINE_NAMES = frozenset(("root", "user", "admin", "administrator", "runner",
                                   "localhost", "default", "public", "guest", "desktop"))
MIN_WORD_LENGTH = 3


def _words_pattern(words: Iterable[str]) -> Optional["re.Pattern[str]"]:
    usable = sorted({w for w in words if len(w) >= MIN_WORD_LENGTH}, key=lambda w: (-len(w), w))
    if not usable:
        return None
    return re.compile(r"(?<!\w)(?:%s)(?!\w)" % "|".join(re.escape(w) for w in usable), re.I)


def _id_pattern(shared_id: str) -> str:
    """An id of the game's own length is found inside any text; a short one of a hand-made
    fixture only as a word, or it would be found inside a hash."""
    exact = re.escape(shared_id)
    return exact if len(shared_id) >= 16 else r"(?<!\w)%s(?!\w)" % exact


class _Scan:
    def __init__(self, files: Mapping[str, bytes], saves: Sequence[SaveFacts],
                 machine_names: Sequence[str]):
        self.files = {p.replace("\\", "/").lstrip("/"): data for p, data in files.items()}
        self.findings: List[FolderFinding] = []
        self.errors: List[str] = []
        self.kinds = {path: classify_file(path) for path in self.files}
        self.cfgs: Dict[str, List[CfgLine]] = {}
        # Files that end or break off in the middle: half a key is not an unknown key.
        self.torn: Set[str] = set()
        self.players = sorted({p for _, p, _ in self.kinds.values()
                               if p and PLAYER_ID_RE.match(p)})
        self.saves_of: Dict[str, List[SaveFacts]] = {}
        for facts in saves:
            if facts.player:
                self.saves_of.setdefault(facts.player, []).append(facts)
        for path, (kind, _, _) in sorted(self.kinds.items()):
            self._read(path, kind)
        # The names somebody chose to be seen by. One that happens to be a kerbal's, the
        # account's or a save's is public by that choice.
        chosen = {line.text.lower() for path, lines in self.cfgs.items() for line in lines
                  if line.key == "displayName" or (path == "race.cfg" and line.where == "name")}

        def private(words: Iterable[str]) -> Set[str]:
            return {w for w in words if w.lower() not in chosen}

        self.kerbals = private(k for s in saves for k in s.kerbals)
        self.kerbal_words = _words_pattern(self.kerbals)
        self.save_words = _words_pattern(private(s.name for s in saves))
        self.machine_words = _words_pattern(
            w for w in private(machine_names) if w.lower() not in GENERIC_MACHINE_NAMES)
        self._own_ids(saves)

    def add(self, path: str, leak: str, detail: str, line: Optional[int] = None) -> None:
        if leak == LEAK_KEY and path in self.torn:
            return
        finding = FolderFinding(path, leak, detail, line)
        if finding not in self.findings:
            self.findings.append(finding)

    # ----- reading -----

    def _read(self, path: str, kind: str) -> None:
        if kind not in ALLOWED_BY_KIND:
            return
        data = self.files[path]
        try:
            text = resourceq.decode_snapshot_sidecar(data) if kind == KIND_GHOST \
                else data.decode("utf-8")
        except (ValueError, zlib.error, struct.error) as exc:
            self.errors.append("%s: not readable (%s)" % (path, exc))
            return
        lines, error = read_cfg(text)
        if error:
            self.errors.append("%s: %s" % (path, error))
            self.torn.add(path)
        self.cfgs[path] = lines

    def _own_ids(self, saves: Sequence[SaveFacts]) -> None:
        """Whose each recording and mission id is: by its files here and by the saves."""
        self.holders: Dict[str, Set[str]] = {}
        self.owners: Dict[str, Set[str]] = {}
        for kind, player, shared_id in self.kinds.values():
            if player and shared_id:
                self.holders.setdefault(shared_id, set()).add(player)
        for facts in saves:
            if facts.player:
                for own in facts.committed | facts.uncommitted | {facts.player}:
                    self.owners.setdefault(own, set()).add(facts.player)
        for player in self.players:
            self.owners.setdefault(player, set()).add(player)
        self.foreign: Dict[str, Optional["re.Pattern[str]"]] = {}
        for player in self.players:
            ids = [i for i in set(self.holders) | set(self.owners)
                   if player not in self.holders.get(i, ()) and player not in self.owners.get(i, ())]
            self.foreign[player] = re.compile("|".join(
                _id_pattern(i) for i in sorted(ids, key=lambda i: (-len(i), i)))) if ids else None

    # ----- rules -----

    def text(self, path: str, player: Optional[str], text: str, line: Optional[int] = None,
             typed_name: bool = False, on_flag: bool = False) -> None:
        """One value, whatever file and key it stood under."""
        if _PC_PATH_RE.search(text):
            self.add(path, LEAK_PATH, "a path of a PC: %r" % text, line)
        for words, leak, what in ((self.save_words, LEAK_SAVE_NAME, "the name of a save"),
                                  (self.machine_words, LEAK_NAME, "an account or computer name")):
            hit = words.search(text) if words else None
            if hit:
                self.add(path, leak, "%s: %r" % (what, hit.group(0)), line)
        if typed_name:
            if _GROUP_NUMBER_RE.sub("", text) in self.kerbals:
                self.add(path, LEAK_NAME, "a kerbal's name: %r" % text, line)
        elif not on_flag:
            hit = self.kerbal_words.search(text) if self.kerbal_words else None
            if hit:
                self.add(path, LEAK_NAME, "a kerbal's name: %r" % hit.group(0), line)
        foreign = self.foreign.get(player or "")
        hit = foreign.search(text) if foreign else None
        if hit:
            self.add(path, LEAK_RIVAL, "another player's id %s" % hit.group(0), line)

    def cfg(self, path: str, player: Optional[str], allowed: Allowed) -> None:
        lines = self.cfgs.get(path, ())
        for line in lines:
            if line.comment:
                if not (path.endswith(".pstd") and line is lines[-1]
                        and _PROOF_LINE_RE.match(line.text)):
                    self.add(path, LEAK_KEY, "a comment: %r" % line.text, line.number)
                self.text(path, player, line.text, line.number)
                continue
            node: Optional[Allowed] = allowed
            for parent in line.parents:
                node = node.nodes.get(parent) if node else None
            # What is inside a node that is not shared went with the node's own finding, but
            # money keeps its own name.
            if line.key is None:
                if node is not None and line.text not in node.nodes:
                    self.add(path, LEAK_MONEY if _MONEY_KEY_RE.search(line.text) else LEAK_KEY,
                             "%s is not shared" % line.where, line.number)
            elif node is None or line.key not in node.values:
                if node is _MODULE and _DECAL_RE.match(line.key):
                    pass
                elif _MONEY_KEY_RE.search(line.key):
                    self.add(path, LEAK_MONEY, "%s = %s" % (line.where, line.text), line.number)
                elif node is not None:
                    self.add(path, LEAK_KEY, "%s is not shared" % line.where, line.number)
            if line.key == "playerId" and line.text != player:
                self.add(path, LEAK_RIVAL, "it says it is %s's" % line.text, line.number)
            self.text(path, player, line.text, line.number,
                      typed_name=bool(_TYPED_NAME_RE.search(line.where)))

    def trajectory(self, path: str, player: Optional[str], shared_id: str) -> None:
        try:
            flight = read_trajectory(self.files[path])
        except ValueError as exc:
            self.errors.append("%s: %s" % (path, exc))
            return
        if flight.recording_id != shared_id:
            self.add(path, LEAK_RECORDING, "it holds the flight %s" % flight.recording_id)
        if flight.layout != SHARED_LAYOUT:
            self.add(path, LEAK_COUNTER, "layout %d is the save's own file, not a shared copy"
                     % flight.layout)
            return
        if flight.counter != 0:
            self.add(path, LEAK_COUNTER, "the save's write counter is %d" % flight.counter)
        for column in flight.money:
            self.add(path, LEAK_MONEY, "%s is not zero" % column)
        for kind, note in flight.noted_events:
            self.add(path, LEAK_TEXT, "the note of a flight event of type %d: %r" % (kind, note))
        for text in flight.strings:
            self.text(path, player, text, on_flag=text in flight.flag_strings)

    def flight(self, path: str, player: str, shared_id: str) -> None:
        """A recording or mission by the id in its file's name."""
        others = (self.holders.get(shared_id, set()) | self.owners.get(shared_id, set())) - {player}
        if others and player not in self.owners.get(shared_id, ()):
            self.add(path, LEAK_RIVAL, "%s is %s's" % (shared_id, ", ".join(sorted(others))))
        saves = self.saves_of.get(player, ())
        if any(shared_id in s.uncommitted for s in saves) \
                and not any(shared_id in s.committed for s in saves):
            self.add(path, LEAK_RECORDING, "%s is not committed in the player's save" % shared_id)

    def run(self) -> FolderReport:
        counts: Dict[str, int] = {}
        for path, (kind, player, shared_id) in sorted(self.kinds.items()):
            counts[kind] = counts.get(kind, 0) + 1
            if kind == KIND_UNKNOWN:
                self.add(path, LEAK_FILE, "not a file of a race")
            if kind in (KIND_UNKNOWN, KIND_LEFTOVER):
                self.text(path, player, self.files[path].decode("utf-8", errors="replace"))
            elif kind == KIND_TRAJECTORY:
                self.trajectory(path, player, shared_id or "")
            else:
                self.cfg(path, player, ALLOWED_BY_KIND[kind])
            if player and shared_id:
                self.flight(path, player, shared_id)
        race = counts.get(KIND_RACE, 0) or self.players
        status = STATUS_VACUOUS if not race else STATUS_FAIL if self.findings \
            else STATUS_ERROR if self.errors else STATUS_PASS
        return FolderReport(status, tuple(self.findings) if race else (), tuple(self.errors),
                            counts, len(self.players),
                            sum(1 for p in self.players if p in self.saves_of))


def scan_folder(files: Mapping[str, bytes], saves: Sequence[SaveFacts],
                machine_names: Sequence[str] = ()) -> FolderReport:
    """The scan over a shared folder held in memory: ``files`` maps each folder-relative path
    to its bytes, ``saves`` is what the lane's produced saves keep private, ``machine_names``
    the account and computer name of the PC that flew the lane."""
    return _Scan(files, saves, machine_names).run()
