"""Pure core of `harness/tools/build_stock_landing_copy.py` (W1 landings plan, step F1).

WHAT IT MAKES. A committed STOCK copy of ONE mission tree out of an operator-local save
(`fixtures/local-saves/<leaf>`, staged on the operator's PC by `stage_local_fixture.py`):
a committed stock template's `persistent.sfs` (the GAME header, roster, scenarios) with
a ParsekScenario node that holds only that tree, its MISSION row and what those two need,
plus the tree's own sidecars. Nothing else of the operator's save is carried: no other
tree, no vessel, no ledger or game-state history (`Parsek/GameState/` is not read), no
rewind point, no crew reservation, no vessel-name decision, no log.

WHAT IT REFUSES (``CopyRefused``, every reason listed at once, nothing written):

  - a selector that names no committed tree, or more than one;
  - a tree with no MISSION row (a looped mission needs one), with more than one, or
    whose MISSION carries a ``foreignDockLink`` (it would name another tree);
  - a tree value naming a recording of ANOTHER tree of the save (a dangling link);
  - a body name that is not one of the 17 stock bodies;
  - a part name that is not stock and has no ``part_map`` entry. Stock means a name
    in the stock part list (``parse_stock_part_doc``: the generated
    `docs/dev/research/stock-tech-tree-part-unlocks.md`, read from the Squad and
    SquadExpansion part configs by `list_tech_unlocks.py`), never "ReStock keeps the
    stock names" (review F5: each name is checked against the configs);
  - a crew name the template's ROSTER does not carry and no ``crew_map`` entry maps
    onto one (a stand-in, a hired kerbal: crew names come only from the template);
  - a sidecar the save names by hash whose bytes are neither the head file nor a
    retained `_versions/` copy, a missing `.prec`, a sidecar in a layout this module
    does not read, or a `.prec` whose embedded recording id is another one;
  - a `.prec` string-table entry it cannot classify (see ``classify_prec_string``):
    the table is the only place a binary sidecar holds names (part events, flag
    events, segment details, anchors), so an entry is either a stock body, a stock
    part (bare or as ``part=<name> pid=<n>``), a recording id of the tree, a roster
    crew name, the ``unknown`` placeholder or a stock flag URL, or it is one of the
    operator's ``keep_strings``, or the copy is refused naming it;
  - a template that already carries a vessel;
  - a `.prec` with no readable `.prec.txt` mirror beside it (for a `.prec` the save
    names from `_versions/`, the retained `_versions/<id>.<hash>.prec.txt`), a mirror
    whose `recordingId` or `sidecarEpoch` is not the recording's, or a mirror value
    that is neither a number, a bool, a recording id of the tree nor a string the `.prec`
    rule above accepts (``classify_mirror_value``).

WHAT IT CHANGES, and nothing else:

  - non-stock ``MODULE`` nodes of every PART (at any depth: stored inventory parts
    too) and non-stock children of ``VESSELMODULES`` are deleted from each snapshot.
    Stock means a PartModule / VesselModule subclass in KSP 1.12.5's
    Assembly-CSharp.dll (``STOCK_PART_MODULES`` / ``STOCK_VESSEL_MODULES``, derived by
    ``derive_stock_modules_from_ikdasm``; the opt-in cell in
    `test_stocklandingcopy.py` re-derives them with ``PARSEK_SLC_DERIVE_MODULES=1``
    when ikdasm and the ksp-refs clone are present, about 30 s, and
    `build_stock_landing_copy.py --print-stock-modules <Assembly-CSharp.dll>` prints
    the derivation and its difference from these lists);
  - every value equal to a ``part_map`` / ``crew_map`` key is rewritten to its value,
    in the tree, the snapshots, the `.prec` string table (``part=<name> pid=<n>``
    segment details too) and the `.prec.txt` readable mirror (``map_mirror``: the
    value of each `key = value` line, every other byte the source's);
  - `rewindSave = parsek_rw_*` values and BRANCH_POINT `rewindPointId` values are
    cleared (the save files they name are not carried, the harvester's rule);
  - a re-encoded sidecar's `precHash` / `vesselHash` / `ghostHash` is set to its new
    content hash (`SidecarContentHash`: first 8 bytes of SHA-1, lower hex), because a
    cold load resolves a sidecar by that hash and refuses one that matches nothing;
  - the GAME `Title` / `Description`, FLIGHTSTATE `UT` and the loadmeta `UT` /
    `vesselCount` (the UT is the source save's, so the mission sits in the past).

A sidecar that needs no edit is copied byte for byte with its hash untouched. One that
does is decoded and re-encoded: PSN0 snapshots (`SnapshotSidecarCodec`: magic, int32
format, int32 generation, byte codec 1, int32 lengths, CRC-32 of the payload, raw
deflate) and PSK0 trajectories (`TrajectorySidecarBinary` layout 1: the string table
right after the header flags byte, uncompressed; `TrajectorySidecarV2` layout 2: the
same table at the start of a raw-deflate body, CRC-32 over the flags byte and the body).
Only the string table of a `.prec` is rewritten; every later byte is the source's, so
indexes into the table keep their meaning. The `.prec.txt` mirror (the readable copy of
the trajectory Parsek writes beside it, which the committed-fixture mirror gate and the
C# fixture sweeps read) is carried for every `.prec`, line endings and all.

BYTE STABILITY. Pure over its inputs; sidecars are emitted in sorted order and every
re-encode uses zlib level 9 raw deflate, so the same inputs on the same zlib give the
same bytes.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import hashlib
import re
import struct
import zlib
from dataclasses import dataclass, field
from typing import Callable, Dict, Iterable, List, Optional, Sequence, Set, Tuple


# ---------------------------------------------------------------------------
# Stock reference data.
# ---------------------------------------------------------------------------

STOCK_BODIES = frozenset((
    "Sun", "Moho", "Eve", "Gilly", "Kerbin", "Mun", "Minmus", "Duna", "Ike", "Dres",
    "Jool", "Laythe", "Vall", "Tylo", "Bop", "Pol", "Eeloo",
))

# The generated stock part listing (Squad + SquadExpansion part configs, runtime dot
# names). Repo-relative; the CLI reads it, or reads a GameData directly with --gamedata.
STOCK_PART_DOC_REL = "docs/dev/research/stock-tech-tree-part-unlocks.md"

# Every PartModule subclass in KSP 1.12.5's Assembly-CSharp.dll, transitively (the
# expansions' modules live in the same assembly; Assembly-CSharp-firstpass declares
# none). Derived with `ikdasm Assembly-CSharp.dll` over the ksp-refs clone and
# ``derive_stock_modules_from_ikdasm``; never hand-edited.
STOCK_PART_MODULES = frozenset((
    "AxisTestModule", "BaseConverter", "BaseDrill", "BaseServo", "CModuleFuelLine",
    "CModuleLinkedMesh", "CModuleStrut", "CompoundPartModule", "EVAResourceContainer",
    "FXModuleAnimateRCS", "FXModuleAnimateThrottle", "FXModuleConstrainPosition",
    "FXModuleLookAtConstraint", "FXModuleThrottleEffects", "FlagDecal",
    "FlagDecalBackground", "FlagSite", "KerbalEVA", "KerbalSeat", "LaunchClamp",
    "ModuleAblator", "ModuleActiveRadiator", "ModuleAeroSurface", "ModuleAlternator",
    "ModuleAnalysisResource", "ModuleAnchoredDecoupler", "ModuleAnimateGeneric",
    "ModuleAnimateHeat", "ModuleAnimationGroup", "ModuleAnimationSetter",
    "ModuleAnimatorLandingGear", "ModuleAsteroid", "ModuleAsteroidAnalysis",
    "ModuleAsteroidDrill", "ModuleAsteroidInfo", "ModuleAsteroidResource",
    "ModuleBiomeScanner", "ModuleCargoBay", "ModuleCargoPart", "ModuleColorChanger",
    "ModuleComet", "ModuleCometAnalysis", "ModuleCometDrill", "ModuleCometInfo",
    "ModuleCometResource", "ModuleCommand", "ModuleConductionMultiplier",
    "ModuleControlSurface", "ModuleCoreHeat", "ModuleDataTransmitter", "ModuleDecouple",
    "ModuleDecouplerBase", "ModuleDeployableAntenna", "ModuleDeployablePart",
    "ModuleDeployableRadiator", "ModuleDeployableSolarPanel", "ModuleDisplaceTweak",
    "ModuleDockingNode", "ModuleDragAreaModifier", "ModuleDragModifier",
    "ModuleDynamicNodes", "ModuleEffectTest", "ModuleEngines", "ModuleEnginesFX",
    "ModuleEnviroSensor", "ModuleEvaChute", "ModuleExperienceManagement",
    "ModuleFlightDisplay", "ModuleFuelJettison", "ModuleGPS", "ModuleGenerator",
    "ModuleGimbal", "ModuleGrappleNode", "ModuleGroundCommsPart",
    "ModuleGroundExpControl", "ModuleGroundExperiment", "ModuleGroundPart",
    "ModuleGroundSciencePart", "ModuleHeatEffects", "ModuleInventoryPart",
    "ModuleJettison", "ModuleJointMotor", "ModuleJointMotorTest", "ModuleJointPivot",
    "ModuleKerbNetAccess", "ModuleLiftingSurface", "ModuleLight",
    "ModuleMirrorPlacement", "ModuleOrbitalScanner", "ModuleOrbitalSurveyor",
    "ModuleOverheatDisplay", "ModuleParachute", "ModulePartFirework",
    "ModulePartVariants", "ModulePhysicMaterial", "ModuleProbeControlPoint",
    "ModuleProceduralFairing", "ModuleRCS", "ModuleRCSFX", "ModuleReactionWheel",
    "ModuleRelayEnabler", "ModuleRemoteController", "ModuleResourceAutoShiftState",
    "ModuleResourceConverter", "ModuleResourceDrain", "ModuleResourceHarvester",
    "ModuleResourceIntake", "ModuleResourceScanner", "ModuleRobotArmScanner",
    "ModuleRoboticController", "ModuleRoboticRotationServo", "ModuleRoboticServoHinge",
    "ModuleRoboticServoPiston", "ModuleRoboticServoRotor", "ModuleRotatingJoint",
    "ModuleSAS", "ModuleSampleCollector", "ModuleSampleContainer",
    "ModuleScienceContainer", "ModuleScienceConverter", "ModuleScienceExperiment",
    "ModuleScienceLab", "ModuleSeeThroughObject", "ModuleServiceModule",
    "ModuleSpaceObjectAnalysis", "ModuleSpaceObjectInfo", "ModuleSpaceObjectResource",
    "ModuleStatusLight", "ModuleStructuralNode", "ModuleStructuralNodeToggle",
    "ModuleSurfaceFX", "ModuleTestSubject", "ModuleToggleCrossfeed", "ModuleTripLogger",
    "ModuleWheelBase", "ModuleWheelBogey", "ModuleWheelBrakes", "ModuleWheelDamage",
    "ModuleWheelDeployment", "ModuleWheelLock", "ModuleWheelMotor",
    "ModuleWheelMotorSteering", "ModuleWheelSteering", "ModuleWheelSubmodule",
    "ModuleWheelSuspension", "MultiModeEngine", "PartModuleFXSetter",
    "PartStatsUpgradeModule", "RetractableLadder", "SentinelModule",
))

# Every VesselModule subclass in the same assembly, derived the same way.
STOCK_VESSEL_MODULES = frozenset((
    "AxisGroupsModule", "CometVessel", "CommNetVessel", "FlightIntegrator",
    "SuspensionLoadBalancer",
))

# The placeholder Parsek writes for an unknown part / body name in a part event.
PREC_PLACEHOLDER_STRINGS = frozenset(("unknown", ""))
STOCK_FLAG_PREFIX = "Squad/Flags/"

_RECORDING_ID_RE = re.compile(
    r"^(?:[0-9a-f]{32}|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})$")
_PART_DETAIL_RE = re.compile(r"^part=(\S+) pid=(\d+)$")
_DOC_ROW_RE = re.compile(r"^\|\s*`([^`]+)`\s*\|")
_REWIND_SAVE_PREFIX = "parsek_rw_"

# Tree value keys that hold a body name.
_BODY_KEYS = frozenset((
    "startBodyName", "endpointBodyName", "segmentBodyName", "tOrbBody",
    "loopAnchorBodyName",
))

# ParsekScenario top-level values the copy keeps; every other one is dropped.
_KEPT_SCENARIO_VALUES = ("name", "scene", "gameStateEventCount", "parsekSaveFormat",
                         "parsekWrittenBy")

SIDECAR_KINDS = (("prec", ".prec", "precHash"),
                 ("vessel", "_vessel.craft", "vesselHash"),
                 ("ghost", "_ghost.craft", "ghostHash"))


def parse_stock_part_doc(text: str) -> frozenset:
    """The part names of the generated stock listing: the first backticked cell of
    every table row (the per-node tables and 'Parts no node unlocks')."""
    names = set()
    for line in (text or "").splitlines():
        m = _DOC_ROW_RE.match(line.strip())
        if m:
            names.add(m.group(1))
    return frozenset(names)


def derive_stock_modules_from_ikdasm(text: str) -> Tuple[frozenset, frozenset]:
    """(PartModule subclasses, VesselModule subclasses) from `ikdasm` output of
    Assembly-CSharp.dll: each `.class` line paired with its `extends` line, matched
    by simple type name, closed transitively."""
    bases: Dict[str, Set[str]] = {}
    current = None

    def simple(name: str) -> str:
        return name.split("]")[-1].split(".")[-1].split("/")[-1]

    for raw in (text or "").splitlines():
        s = raw.strip()
        if s.startswith(".class "):
            current = simple(s.split()[-1])
        elif s.startswith("extends ") and current is not None:
            bases.setdefault(current, set()).add(simple(s.split(None, 1)[1]))
            current = None

    def subclasses(root: str) -> frozenset:
        out: Set[str] = set()
        changed = True
        while changed:
            changed = False
            for name, parents in bases.items():
                if name not in out and parents & (out | {root}):
                    out.add(name)
                    changed = True
        return frozenset(out)

    return subclasses("PartModule"), subclasses("VesselModule")


def sidecar_content_hash(data: bytes) -> str:
    """`SidecarContentHash.Compute`: the first 8 bytes of SHA-1, lower-case hex."""
    return hashlib.sha1(data).hexdigest()[:16]


# ---------------------------------------------------------------------------
# Refusals.
# ---------------------------------------------------------------------------


class CopyRefused(Exception):
    """The copy cannot be made; ``reasons`` lists every reason found."""

    def __init__(self, reasons: Sequence[str]):
        self.reasons = list(reasons)
        super().__init__("; ".join(self.reasons))


# ---------------------------------------------------------------------------
# ConfigNode text by LINE, so every line the copy does not edit keeps its bytes.
# ---------------------------------------------------------------------------


@dataclass
class LNode:
    """One ConfigNode with the line indexes of its parts. ``head`` is the name line,
    ``close`` the closing brace; ``values`` are (key, value, line index)."""

    name: str
    head: int
    open: int = -1
    close: int = -1
    values: List[Tuple[str, str, int]] = field(default_factory=list)
    nodes: List["LNode"] = field(default_factory=list)

    def value(self, key: str) -> Optional[str]:
        for k, v, _ in self.values:
            if k == key:
                return v
        return None

    def nodes_named(self, name: str) -> List["LNode"]:
        return [n for n in self.nodes if n.name == name]

    def first(self, name: str) -> Optional["LNode"]:
        for n in self.nodes:
            if n.name == name:
                return n
        return None

    def walk(self) -> Iterable["LNode"]:
        yield self
        for c in self.nodes:
            for n in c.walk():
                yield n


def split_text(text: str) -> Tuple[List[str], str]:
    """(lines, newline). The newline is CRLF when the text holds any, else LF."""
    newline = "\r\n" if "\r\n" in text else "\n"
    return text.replace("\r\n", "\n").split("\n"), newline


def parse_lines(lines: Sequence[str], what: str) -> LNode:
    """The node tree of KSP's own writer layout: a NAME line, `{` alone on the next
    content line, `key = value` lines, `}` alone. Any other layout (a brace sharing a
    line with a name) is refused rather than guessed at, because the copy edits by
    line index."""
    root = LNode(name="", head=-1, close=len(lines))
    stack = [root]
    pending: Optional[Tuple[str, int]] = None
    for i, raw in enumerate(lines):
        s = raw.strip()
        if not s or s.startswith("//"):
            continue
        if "=" in s:
            if pending is not None:
                raise CopyRefused(["%s: node name %r at line %d has no brace"
                                   % (what, pending[0], pending[1] + 1)])
            key, _, value = s.partition("=")
            stack[-1].values.append((key.strip(), value.strip(), i))
            continue
        if s == "{":
            if pending is None:
                raise CopyRefused(["%s: brace without a node name at line %d" % (what, i + 1)])
            node = LNode(name=pending[0], head=pending[1], open=i)
            stack[-1].nodes.append(node)
            stack.append(node)
            pending = None
            continue
        if s == "}":
            if pending is not None or len(stack) == 1:
                raise CopyRefused(["%s: unbalanced close at line %d" % (what, i + 1)])
            stack.pop().close = i
            continue
        if "{" in s or "}" in s or pending is not None:
            raise CopyRefused(["%s: unsupported ConfigNode layout at line %d" % (what, i + 1)])
        pending = (s, i)
    if pending is not None or len(stack) != 1:
        raise CopyRefused(["%s: truncated ConfigNode text" % what])
    return root


def with_value(line: str, value: str) -> str:
    """``line`` (a `key = value` line) carrying ``value``, indentation and key kept."""
    eq = line.index("=")
    return line[:eq].rstrip() + " = " + value


class Edits(object):
    """Line replacements and deletions over one line list, applied at once."""

    def __init__(self) -> None:
        self.replace: Dict[int, str] = {}
        self.delete: Set[int] = set()

    def set(self, index: int, line: str) -> None:
        self.replace[index] = line

    def drop(self, node: LNode) -> None:
        self.delete.update(range(node.head, node.close + 1))

    def apply(self, lines: Sequence[str], start: int = 0, end: Optional[int] = None) -> List[str]:
        end = len(lines) if end is None else end
        out = []
        for i in range(start, end):
            if i in self.delete:
                continue
            out.append(self.replace.get(i, lines[i]))
        return out

    def __bool__(self) -> bool:
        return bool(self.replace or self.delete)


# ---------------------------------------------------------------------------
# PSN0 snapshot sidecars.
# ---------------------------------------------------------------------------

PSN0_MAGIC = b"PSN0"
_PSN0_HEADER = struct.Struct("<iiBiiI")
PSN0_HEADER_LEN = len(PSN0_MAGIC) + _PSN0_HEADER.size
_CODEC_DEFLATE = 1


def _deflate(payload: bytes) -> bytes:
    comp = zlib.compressobj(9, zlib.DEFLATED, -15)
    return comp.compress(payload) + comp.flush()


def decode_snapshot(data: bytes, what: str) -> Tuple[Optional[Tuple[int, int]], str]:
    """((format, generation), text) of a PSN0 sidecar, or (None, text) of a text one."""
    if data[:4] != PSN0_MAGIC:
        if data[:4] in (b"PSK0",) or b"\x00" in data[:64]:
            raise CopyRefused(["%s: not a PSN0 or text snapshot sidecar" % what])
        return None, data.decode("utf-8")
    if len(data) < PSN0_HEADER_LEN:
        raise CopyRefused(["%s: PSN0 header truncated" % what])
    fv, gen, codec, ulen, clen, crc = _PSN0_HEADER.unpack_from(data, 4)
    body = data[PSN0_HEADER_LEN:]
    if codec != _CODEC_DEFLATE or len(body) != clen:
        raise CopyRefused(["%s: unsupported PSN0 codec %d or length mismatch" % (what, codec)])
    payload = zlib.decompress(body, -15)
    if len(payload) != ulen or (zlib.crc32(payload) & 0xFFFFFFFF) != crc:
        raise CopyRefused(["%s: PSN0 payload fails its length or CRC check" % what])
    return (fv, gen), payload.decode("utf-8")


def encode_snapshot(header: Optional[Tuple[int, int]], text: str) -> bytes:
    payload = text.encode("utf-8")
    if header is None:
        return payload
    body = _deflate(payload)
    return (PSN0_MAGIC
            + _PSN0_HEADER.pack(header[0], header[1], _CODEC_DEFLATE, len(payload), len(body),
                                zlib.crc32(payload) & 0xFFFFFFFF)
            + body)


# ---------------------------------------------------------------------------
# PSK0 trajectory sidecars: only the string table is read and rewritten.
# ---------------------------------------------------------------------------

PSK0_MAGIC = b"PSK0"
_V2_HEADER = struct.Struct("<BBiiI")


def _read_7bit(data: bytes, i: int) -> Tuple[int, int]:
    n, shift = 0, 0
    while True:
        if i >= len(data) or shift > 28:
            raise ValueError("bad 7-bit length")
        b = data[i]
        i += 1
        n |= (b & 0x7F) << shift
        if not b & 0x80:
            return n, i
        shift += 7


def _read_string(data: bytes, i: int) -> Tuple[str, int]:
    n, i = _read_7bit(data, i)
    if i + n > len(data):
        raise ValueError("string past the end")
    return data[i:i + n].decode("utf-8"), i + n


def _write_string(s: str) -> bytes:
    raw = s.encode("utf-8")
    n = len(raw)
    out = bytearray()
    while n >= 0x80:
        out.append((n & 0x7F) | 0x80)
        n >>= 7
    out.append(n)
    return bytes(out) + raw


@dataclass
class PrecFile:
    layout: int
    recording_id: str
    prefix: bytes          # layout 1: up to and with the flags byte; layout 2: up to the flags byte
    flags: int
    strings: List[str]
    tail: bytes            # everything after the string table (layout 2: in the inflated body)
    source: bytes


def decode_prec(data: bytes, what: str) -> PrecFile:
    try:
        if data[:4] != PSK0_MAGIC:
            raise ValueError("magic %r" % data[:4])
        layout = struct.unpack_from("<i", data, 4)[0]
        rid, i = _read_string(data, 16)
        if layout == 1:
            flags = data[i]
            i += 1
            prefix, body, j = data[:i], data, i
        elif layout == 2:
            flags, codec, ulen, clen, crc = _V2_HEADER.unpack_from(data, i)
            prefix = data[:i]
            i += _V2_HEADER.size
            if codec != _CODEC_DEFLATE or len(data) - i != clen:
                raise ValueError("codec %d or compressed length mismatch" % codec)
            body = zlib.decompress(data[i:], -15)
            if len(body) != ulen:
                raise ValueError("inflated length mismatch")
            if (zlib.crc32(body, zlib.crc32(bytes([flags]))) & 0xFFFFFFFF) != crc:
                raise ValueError("crc mismatch")
            j = 0
        else:
            raise ValueError("layout %d" % layout)
        count = struct.unpack_from("<i", body, j)[0]
        j += 4
        if count < 0 or count > len(body):
            raise ValueError("string count %d" % count)
        strings = []
        for _ in range(count):
            s, j = _read_string(body, j)
            strings.append(s)
        return PrecFile(layout, rid, prefix, flags, strings, body[j:], data)
    except (ValueError, struct.error, zlib.error, IndexError, UnicodeDecodeError) as ex:
        raise CopyRefused(["%s: unreadable PSK0 trajectory sidecar (%s)" % (what, ex)])


def encode_prec(prec: PrecFile, strings: Sequence[str]) -> bytes:
    """The file with its string table replaced; the source bytes when it is unchanged."""
    if list(strings) == prec.strings:
        return prec.source
    table = struct.pack("<i", len(strings)) + b"".join(_write_string(s) for s in strings)
    if prec.layout == 1:
        return prec.prefix + table + prec.tail
    body = table + prec.tail
    comp = _deflate(body)
    crc = zlib.crc32(body, zlib.crc32(bytes([prec.flags]))) & 0xFFFFFFFF
    return (prec.prefix + _V2_HEADER.pack(prec.flags, _CODEC_DEFLATE, len(body), len(comp), crc)
            + comp)


# ---------------------------------------------------------------------------
# The copy.
# ---------------------------------------------------------------------------


@dataclass
class CopyOptions:
    stock_parts: frozenset
    part_map: Dict[str, str] = field(default_factory=dict)
    crew_map: Dict[str, str] = field(default_factory=dict)
    value_map: Dict[str, str] = field(default_factory=dict)
    keep_strings: frozenset = frozenset()
    target_name: str = ""
    description: str = ("Parsek autotest fixture: a stock copy of one mission tree "
                        "(harness/tools/build_stock_landing_copy.py).")


@dataclass
class CopyResult:
    files: Dict[str, bytes]
    report: List[str]
    tree_id: str
    recording_ids: List[str]


def _parsek_scenario(game: LNode) -> List[LNode]:
    return [s for s in game.nodes_named("SCENARIO") if s.value("name") == "ParsekScenario"]


def _game(root: LNode, what: str) -> LNode:
    games = root.nodes_named("GAME")
    if len(games) != 1:
        raise CopyRefused(["%s: expected one GAME node, found %d" % (what, len(games))])
    return games[0]


def _roster_names(game: LNode) -> Set[str]:
    roster = game.first("ROSTER")
    if roster is None:
        return set()
    return {k.value("name") for k in roster.nodes_named("KERBAL") if k.value("name")}


def classify_prec_string(s: str, stock_parts: frozenset, tree_ids: Set[str],
                         roster: Set[str], keep_strings: frozenset) -> Optional[str]:
    """The class of one `.prec` string-table entry, or None when it is unclassified."""
    if s in PREC_PLACEHOLDER_STRINGS:
        return "placeholder"
    if s in STOCK_BODIES:
        return "body"
    if s in stock_parts:
        return "part"
    m = _PART_DETAIL_RE.match(s)
    if m:
        return "part-detail" if m.group(1) in stock_parts else None
    if _RECORDING_ID_RE.match(s):
        return "recording" if s in tree_ids else None
    if s in roster:
        return "crew"
    if s.startswith(STOCK_FLAG_PREFIX):
        return "flag"
    if s in keep_strings:
        return "kept"
    return None


_MIRROR_SUFFIX = ".prec.txt"
_MIRROR_BOOLS = frozenset(("True", "False"))
_NUMBER_RE = re.compile(r"^[-+]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[Ee][-+]?[0-9]+)?$")
_MIRROR_RECORDING_KEYS = frozenset(("recordingId", "anchorRecordingId"))


def _mirror_lines(text: str) -> List[Tuple[str, Optional[Tuple[str, str, str, str]]]]:
    """(raw line with its ending, (indent, key, value, ending) or None) per line."""
    out = []
    for raw in text.splitlines(True):
        body = raw.rstrip("\r\n")
        ending = raw[len(body):]
        stripped = body.lstrip()
        if " = " in stripped:
            key, value = stripped.split(" = ", 1)
            out.append((raw, (body[:len(body) - len(stripped)], key, value, ending)))
        else:
            out.append((raw, None))
    return out


def mirror_values(text: str) -> List[Tuple[str, str]]:
    """Every `key = value` pair of a `.prec.txt` mirror, in file order."""
    return [(kv[1], kv[2]) for _raw, kv in _mirror_lines(text) if kv is not None]


def classify_mirror_value(key: str, value: str, stock_parts: frozenset, tree_ids: Set[str],
                          roster: Set[str], keep_strings: frozenset) -> Optional[str]:
    """The class of one `.prec.txt` mirror value, or None when it is unclassified."""
    if _NUMBER_RE.match(value) or value in ("NaN", "Infinity", "-Infinity"):
        return "number"
    if value in _MIRROR_BOOLS:
        return "bool"
    if key in _MIRROR_RECORDING_KEYS:
        return "recording" if value in tree_ids else None
    return classify_prec_string(value, stock_parts, tree_ids, roster, keep_strings)


def map_mirror(text: str, value_map: Dict[str, str], part_map: Dict[str, str]) -> str:
    """The mirror with every mapped value rewritten; every other byte kept."""
    out = []
    for raw, kv in _mirror_lines(text):
        if kv is None:
            out.append(raw)
            continue
        indent, key, value, ending = kv
        new = _map_prec_string(value, value_map, part_map)
        out.append(raw if new == value else "%s%s = %s%s" % (indent, key, new, ending))
    return "".join(out)


def check_mirror(text: str, what: str, rid: str, epoch: Optional[str],
                 stock_parts: frozenset, tree_ids: Set[str], roster: Set[str],
                 keep_strings: frozenset, mapped_away: Iterable[str] = ()) -> List[str]:
    """Problems of one (mapped) mirror: its id and epoch, and every value classified."""
    problems: List[str] = []
    pairs = mirror_values(text)
    ids = [v for k, v in pairs if k == "recordingId"]
    if ids != [rid]:
        problems.append("%s: recordingId %s is not %s" % (what, ids or "missing", rid))
    epochs = [v for k, v in pairs if k == "sidecarEpoch"]
    if epoch is not None and epochs and epochs[0] != epoch:
        problems.append("%s: sidecarEpoch %s, the save names %s" % (what, epochs[0], epoch))
    gone = set(mapped_away)
    bad: Set[str] = set()
    for k, v in pairs:
        m = _PART_DETAIL_RE.match(v)
        if v in gone or (m and m.group(1) in gone):
            problems.append("%s: mapped name %r is still there (%s)" % (what, v, k))
        elif classify_mirror_value(k, v, stock_parts, tree_ids, roster, keep_strings) is None:
            bad.add("%s = %s" % (k, v))
    if bad:
        problems.append("%s: unclassified value(s): %s" % (what, ", ".join(sorted(bad))))
    return problems


def _map_value(v: str, value_map: Dict[str, str]) -> str:
    return value_map.get(v, v)


def _map_prec_string(s: str, value_map: Dict[str, str], part_map: Dict[str, str]) -> str:
    if s in value_map:
        return value_map[s]
    m = _PART_DETAIL_RE.match(s)
    if m and m.group(1) in part_map:
        return "part=%s pid=%s" % (part_map[m.group(1)], m.group(2))
    return s


@dataclass
class _Findings:
    nonstock_parts: Set[str] = field(default_factory=set)
    seen_parts: Set[str] = field(default_factory=set)
    crew_missing: Set[str] = field(default_factory=set)
    bodies: Set[str] = field(default_factory=set)
    prec_strings: Set[Tuple[str, str]] = field(default_factory=set)
    other: List[str] = field(default_factory=list)
    modules_dropped: Dict[str, int] = field(default_factory=dict)
    vessel_modules_dropped: Dict[str, int] = field(default_factory=dict)

    def reasons(self) -> List[str]:
        out = list(self.other)
        if self.nonstock_parts:
            out.append("non-stock part(s) with no --map-part entry: "
                       + ", ".join(sorted(self.nonstock_parts)))
        if self.crew_missing:
            out.append("crew the template roster does not carry (map with --map-crew): "
                       + ", ".join(sorted(self.crew_missing)))
        if self.bodies:
            out.append("non-stock body name(s): " + ", ".join(sorted(self.bodies)))
        if self.prec_strings:
            out.append("unclassified .prec string(s) (keep with --keep-string, or map): "
                       + ", ".join("%r in %s" % (s, rid) for rid, s in sorted(self.prec_strings)))
        return out


def _edit_snapshot(text: str, what: str, value_map: Dict[str, str], opts: CopyOptions,
                   roster: Set[str], f: _Findings) -> str:
    lines, newline = split_text(text)
    root = parse_lines(lines, what)
    edits = Edits()
    for node in root.walk():
        for k, v, i in node.values:
            if v in value_map:
                edits.set(i, with_value(lines[i], value_map[v]))
        if node.name == "PART":
            pname = node.value("name") or ""
            f.seen_parts.add(pname)
            if pname not in opts.stock_parts and pname not in opts.part_map:
                f.nonstock_parts.add(pname)
            for crew in (v for k, v, _ in node.values if k == "crew"):
                if _map_value(crew, value_map) not in roster:
                    f.crew_missing.add(crew)
            for m in node.nodes_named("MODULE"):
                mname = m.value("name") or ""
                if mname not in STOCK_PART_MODULES:
                    edits.drop(m)
                    f.modules_dropped[mname] = f.modules_dropped.get(mname, 0) + 1
        if node.name == "VESSELMODULES":
            for m in node.nodes:
                if m.name not in STOCK_VESSEL_MODULES:
                    edits.drop(m)
                    f.vessel_modules_dropped[m.name] = f.vessel_modules_dropped.get(m.name, 0) + 1
        if node.name in ("VESSEL", "PART"):
            for k, v, _ in node.values:
                if k == "flag" and v and not _map_value(v, value_map).startswith(STOCK_FLAG_PREFIX):
                    f.other.append("%s: non-stock flag %r (map with --map-value)" % (what, v))
    if not edits:
        return text
    return newline.join(edits.apply(lines))


def _resolve_sidecar(rid: str, suffix: str, named_hash: Optional[str],
                     read: Callable[[str], Optional[bytes]]) -> Tuple[Optional[bytes], Optional[str]]:
    """(bytes, problem). With a named hash the bytes are the head when it matches,
    else the retained `_versions/<id>.<hash><suffix>` copy."""
    head = read(rid + suffix)
    if not named_hash:
        return head, None
    if head is not None and sidecar_content_hash(head) == named_hash:
        return head, None
    version = read("_versions/%s.%s%s" % (rid, named_hash, suffix))
    if version is not None and sidecar_content_hash(version) == named_hash:
        return version, None
    return None, ("%s%s: neither the head nor a _versions copy holds the bytes the save "
                  "names (hash %s)" % (rid, suffix, named_hash))


def _select_tree(scn: LNode, tree_id: Optional[str], mission_name: Optional[str]) -> Tuple[LNode, LNode]:
    trees = scn.nodes_named("RECORDING_TREE")
    committed = [t for t in trees if (t.value("isActive") or "").lower() != "true"]
    missions = scn.nodes_named("MISSION")
    if bool(tree_id) == bool(mission_name):
        raise CopyRefused(["name exactly one of a tree id or a mission name"])
    if mission_name:
        named = [m for m in missions if m.value("name") == mission_name]
        if len(named) != 1:
            raise CopyRefused(["mission %r: %d MISSION rows carry that name (names: %s)"
                               % (mission_name, len(named),
                                  ", ".join(sorted(repr(m.value("name")) for m in missions)))])
        tree_id = named[0].value("treeId")
    picked = [t for t in committed if t.value("id") == tree_id]
    if len(picked) != 1:
        raise CopyRefused(["tree %r: %d committed RECORDING_TREE nodes carry that id"
                           % (tree_id, len(picked))])
    own = [m for m in missions if m.value("treeId") == tree_id]
    if len(own) != 1:
        raise CopyRefused(["tree %r: %d MISSION rows name it (a looped mission needs one)"
                           % (tree_id, len(own))])
    if own[0].value("foreignDockLink") is not None:
        raise CopyRefused(["mission %r carries a foreignDockLink, which names another tree"
                           % own[0].value("name")])
    return picked[0], own[0]


def build_copy(source_sfs: str, read_sidecar: Callable[[str], Optional[bytes]],
               template_sfs: str, template_loadmeta: str,
               template_extra: Dict[str, bytes], opts: CopyOptions,
               tree_id: Optional[str] = None, mission_name: Optional[str] = None) -> CopyResult:
    """The stock copy of one tree. ``read_sidecar(name)`` returns the bytes of
    `Parsek/Recordings/<name>` of the source save (or None); ``template_extra`` are the
    template's other files (relative path -> bytes), copied verbatim."""
    findings = _Findings()
    report: List[str] = []

    s_lines, _s_nl = split_text(source_sfs)
    s_root = parse_lines(s_lines, "source persistent.sfs")
    s_game = _game(s_root, "source persistent.sfs")
    scns = _parsek_scenario(s_game)
    if len(scns) != 1:
        raise CopyRefused(["source save: expected one ParsekScenario node, found %d" % len(scns)])
    scn = scns[0]
    tree, mission = _select_tree(scn, tree_id, mission_name)
    tid = tree.value("id")
    rec_nodes = tree.nodes_named("RECORDING")
    rids = [r.value("recordingId") for r in rec_nodes]
    tree_ids = set(rids)
    if not rids or None in tree_ids:
        raise CopyRefused(["tree %r has no recordings, or one without a recordingId" % tid])
    other_ids = set()
    for t in scn.nodes_named("RECORDING_TREE"):
        if t.value("id") != tid:
            other_ids.update(r.value("recordingId") for r in t.nodes_named("RECORDING"))
    other_ids -= tree_ids
    s_flight = s_game.first("FLIGHTSTATE")
    source_ut = s_flight.value("UT") if s_flight is not None else None
    if not source_ut:
        raise CopyRefused(["source save has no FLIGHTSTATE UT"])

    t_lines, t_nl = split_text(template_sfs)
    t_root = parse_lines(t_lines, "template persistent.sfs")
    t_game = _game(t_root, "template persistent.sfs")
    t_flight = t_game.first("FLIGHTSTATE")
    if t_flight is None:
        raise CopyRefused(["template has no FLIGHTSTATE"])
    if t_flight.nodes_named("VESSEL"):
        raise CopyRefused(["template carries %d vessel(s); the copy carries none"
                           % len(t_flight.nodes_named("VESSEL"))])
    roster = _roster_names(t_game)

    # Maps: a crew map must name roster kerbals and be one-to-one; part targets stock.
    for old, new in sorted(opts.crew_map.items()):
        if new not in roster:
            findings.other.append("--map-crew target %r is not in the template roster" % new)
    targets = list(opts.crew_map.values())
    if len(set(targets)) != len(targets):
        findings.other.append("--map-crew maps two kerbals onto one")
    for old, new in sorted(opts.part_map.items()):
        if new not in opts.stock_parts:
            findings.other.append("--map-part target %r is not a stock part" % new)
    value_map: Dict[str, str] = dict(opts.value_map)
    value_map.update(opts.part_map)
    value_map.update(opts.crew_map)

    # --- the tree and its mission, edited by line ------------------------------
    edits = Edits()
    cleared_rewind, cleared_rp = 0, 0
    for node in list(tree.walk()) + list(mission.walk()):
        for k, v, i in node.values:
            if k == "rewindSave" and v.startswith(_REWIND_SAVE_PREFIX):
                edits.set(i, with_value(s_lines[i], ""))
                cleared_rewind += 1
                continue
            if node.name == "BRANCH_POINT" and k == "rewindPointId" and v:
                edits.set(i, with_value(s_lines[i], ""))
                cleared_rp += 1
                continue
            if v in other_ids:
                findings.other.append("tree value %s = %s names a recording of another tree"
                                      % (k, v))
            if k in _BODY_KEYS or (node.name == "TERMINAL_POSITION" and k == "body"):
                if v and v not in STOCK_BODIES:
                    findings.bodies.add(v)
            if node.name == "CONTROLLER" and k == "part":
                findings.seen_parts.add(v)
                if v not in opts.stock_parts and v not in opts.part_map:
                    findings.nonstock_parts.add(v)
            if (k == "evaCrewName" or (node.name == "ENTRY" and k == "name")) and v:
                if _map_value(v, value_map) not in roster:
                    findings.crew_missing.add(v)
            if v in value_map:
                edits.set(i, with_value(s_lines[i], value_map[v]))

    # --- the sidecars ------------------------------------------------------------
    # Snapshots first (they name the parts the vessel carried), then trajectories, so
    # a part-event string naming a non-stock part reads as a part, never as free text.
    files: Dict[str, bytes] = {}
    order = [k for k in SIDECAR_KINDS if k[0] != "prec"] + [k for k in SIDECAR_KINDS if k[0] == "prec"]
    for kind, suffix, hash_key in order:
        for rec in rec_nodes:
            rid = rec.value("recordingId")
            named = rec.value(hash_key)
            data, problem = _resolve_sidecar(rid, suffix, named, read_sidecar)
            if problem:
                findings.other.append(problem)
                continue
            if data is None:
                if kind == "prec":
                    findings.other.append("%s.prec is missing" % rid)
                continue
            what = rid + suffix
            if kind == "prec":
                prec = decode_prec(data, what)
                if prec.recording_id and prec.recording_id != rid:
                    findings.other.append("%s embeds recording id %r" % (what, prec.recording_id))
                strings = [_map_prec_string(s, value_map, opts.part_map) for s in prec.strings]
                for orig, s in zip(prec.strings, strings):
                    m = _PART_DETAIL_RE.match(orig)
                    if orig in opts.part_map or (m and m.group(1) in opts.part_map):
                        continue
                    if orig in findings.nonstock_parts or (
                            orig in findings.seen_parts and orig not in opts.stock_parts):
                        findings.nonstock_parts.add(orig)
                        continue
                    if m and m.group(1) not in opts.stock_parts:
                        findings.nonstock_parts.add(m.group(1))
                        continue
                    if classify_prec_string(s, opts.stock_parts, tree_ids, roster,
                                            opts.keep_strings) is None:
                        findings.prec_strings.add((rid, orig))
                out = encode_prec(prec, strings)
                # The mirror of the bytes the save names: the head's, or the retained
                # `_versions/<id>.<hash>.prec.txt` when the `.prec` came from there (the
                # head mirror describes another epoch of the trajectory).
                mname = rid + _MIRROR_SUFFIX
                source_mname = mname
                if read_sidecar(rid + suffix) != data:
                    source_mname = "_versions/%s.%s%s" % (rid, named, _MIRROR_SUFFIX)
                mirror = read_sidecar(source_mname)
                if mirror is None:
                    findings.other.append("%s is missing (the readable mirror of %s)"
                                          % (source_mname, what))
                else:
                    try:
                        mtext = mirror.decode("utf-8")
                    except UnicodeDecodeError:
                        findings.other.append("%s is not UTF-8" % mname)
                    else:
                        mapped = map_mirror(mtext, value_map, opts.part_map)
                        findings.other.extend(check_mirror(
                            mapped, source_mname, rid, rec.value("sidecarEpoch"), opts.stock_parts,
                            tree_ids, roster, opts.keep_strings, value_map.keys()))
                        files["Parsek/Recordings/" + mname] = (
                            mirror if mapped == mtext else mapped.encode("utf-8"))
            else:
                header, text = decode_snapshot(data, what)
                new_text = _edit_snapshot(text, what, value_map, opts, roster, findings)
                out = data if new_text == text else encode_snapshot(header, new_text)
            files["Parsek/Recordings/" + what] = out
            if named and out is not data:
                idx = [i for k, _v, i in rec.values if k == hash_key][0]
                edits.set(idx, with_value(s_lines[idx], sidecar_content_hash(out)))
    for kept in sorted(opts.keep_strings):
        m = _PART_DETAIL_RE.match(kept)
        if kept in findings.seen_parts or kept in opts.part_map or m:
            findings.other.append("--keep-string %r names a part; map it with --map-part" % kept)

    reasons = findings.reasons()
    if reasons:
        raise CopyRefused(reasons)

    # --- the ParsekScenario node -------------------------------------------------
    indent = s_lines[scn.head][:len(s_lines[scn.head]) - len(s_lines[scn.head].lstrip())]
    inner = indent + "\t"
    block = [indent + "SCENARIO", indent + "{"]
    dropped_values = []
    for k, v, i in scn.values:
        if k == "gameStateEventCount":
            block.append(with_value(s_lines[i], "0"))
        elif k in _KEPT_SCENARIO_VALUES:
            block.append(s_lines[i])
        else:
            dropped_values.append(k)
    block += edits.apply(s_lines, tree.head, tree.close + 1)
    block += edits.apply(s_lines, mission.head, mission.close + 1)
    supersedes = _filtered_supersedes(scn, s_lines, tree_ids, inner)
    block += supersedes
    block += _filtered_folders(scn, s_lines, tree_ids, inner)
    block.append(indent + "}")
    kept_nodes = {"RECORDING_TREE", "MISSION", "RECORDING_SUPERSEDES", "FOLDERS"}
    dropped_nodes = sorted({n.name for n in scn.nodes if n.name not in kept_nodes})
    dropped_trees = len([t for t in scn.nodes_named("RECORDING_TREE") if t is not tree])

    # --- the template, with the node in it --------------------------------------
    t_edits = Edits()
    for k, v, i in t_game.values:
        if k == "Title":
            mode = t_game.value("Mode") or "SANDBOX"
            t_edits.set(i, with_value(t_lines[i], "%s (%s)" % (opts.target_name, mode)))
        elif k == "Description":
            t_edits.set(i, with_value(t_lines[i], opts.description))
    for k, v, i in t_flight.values:
        if k == "UT":
            t_edits.set(i, with_value(t_lines[i], source_ut))
    existing = _parsek_scenario(t_game)
    if existing:
        insert_at = existing[0].head
        for n in existing:
            t_edits.drop(n)
    else:
        scen = t_game.nodes_named("SCENARIO")
        insert_at = (scen[-1].close + 1) if scen else t_flight.head
    out_lines = t_edits.apply(t_lines, 0, insert_at) + block + t_edits.apply(t_lines, insert_at)
    files["persistent.sfs"] = t_nl.join(out_lines).encode("utf-8")

    m_lines, m_nl = split_text(template_loadmeta)
    m_out = []
    for line in m_lines:
        key = line.split("=", 1)[0].strip() if "=" in line else None
        if key == "UT":
            line = with_value(line, source_ut)
        elif key == "vesselCount":
            line = with_value(line, "0")
        m_out.append(line)
    files["persistent.loadmeta"] = m_nl.join(m_out).encode("utf-8")
    for rel, data in template_extra.items():
        files[rel] = data

    report.append("tree %s %r: %d recordings, mission %r (loopPlayback=%s)"
                  % (tid, tree.value("treeName"), len(rids), mission.value("name"),
                     mission.value("loopPlayback")))
    report.append("dropped: %d other tree node(s), scenario nodes %s, scenario values %s"
                  % (dropped_trees, dropped_nodes or "none", sorted(dropped_values) or "none"))
    report.append("cleared: %d rewindSave value(s), %d branch point rewindPointId value(s)"
                  % (cleared_rewind, cleared_rp))
    report.append("non-stock MODULE nodes dropped: %s"
                  % (", ".join("%s x%d" % kv for kv in sorted(findings.modules_dropped.items()))
                     or "none"))
    report.append("non-stock vessel modules dropped: %s"
                  % (", ".join("%s x%d" % kv for kv in sorted(findings.vessel_modules_dropped.items()))
                     or "none"))
    spawned = [r.value("recordingId") for r in rec_nodes if r.value("spawnedPid")]
    if spawned:
        report.append("note: %d recording(s) carry spawnedPid; the copy has no vessels"
                      % len(spawned))
    report.append("UT = %s; %d sidecar file(s)" % (source_ut, len([f for f in files if f.startswith("Parsek/")])))
    return CopyResult(files=dict(sorted(files.items())), report=report, tree_id=tid,
                      recording_ids=rids)


def _filtered_supersedes(scn: LNode, lines: Sequence[str], tree_ids: Set[str],
                         inner: str) -> List[str]:
    """RECORDING_SUPERSEDES with only the rows whose both ids are in the tree: a row
    between two kept recordings decides which of them plays, so it is kept."""
    out: List[str] = []
    for node in scn.nodes_named("RECORDING_SUPERSEDES"):
        rows = [e for e in node.nodes_named("ENTRY")
                if e.value("oldRecordingId") in tree_ids and e.value("newRecordingId") in tree_ids]
        if not rows:
            continue
        out += [lines[node.head], lines[node.open]]
        out += [lines[i] for _k, _v, i in node.values]
        for e in rows:
            out += list(lines[e.head:e.close + 1])
        out.append(lines[node.close])
    return out


def _filtered_folders(scn: LNode, lines: Sequence[str], tree_ids: Set[str],
                      inner: str) -> List[str]:
    """FOLDERS (save format 2: folders by id) with the folders that hold a tree
    recording, their parent chain, and only the tree's `rec` lines."""
    out: List[str] = []
    for node in scn.nodes_named("FOLDERS"):
        folders = node.nodes_named("FOLDER")
        by_id = {f.value("id"): f for f in folders}
        keep: Set[str] = set()
        for f in folders:
            if any(k == "rec" and v in tree_ids for k, v, _ in f.values):
                fid = f.value("id")
                seen: Set[str] = set()
                while fid and fid in by_id and fid not in seen:
                    seen.add(fid)
                    keep.add(fid)
                    fid = by_id[fid].value("parent")
        if not keep:
            continue
        out += [lines[node.head], lines[node.open]]
        out += [lines[i] for _k, _v, i in node.values]
        for f in folders:
            if f.value("id") not in keep:
                continue
            body = list(range(f.head, f.close + 1))
            drop = {i for k, v, i in f.values if k == "rec" and v not in tree_ids}
            out += [lines[i] for i in body if i not in drop]
        out.append(lines[node.close])
    return out


# ---------------------------------------------------------------------------
# Verification of a written copy (the CLI's --check and the cells).
# ---------------------------------------------------------------------------


def verify_copy(files: Dict[str, bytes], stock_parts: frozenset,
                keep_strings: frozenset = frozenset()) -> List[str]:
    """Every invariant a copy must hold, as a list of problems (empty = holds)."""
    problems: List[str] = []
    try:
        lines, _nl = split_text(files["persistent.sfs"].decode("utf-8"))
        root = parse_lines(lines, "persistent.sfs")
        game = _game(root, "persistent.sfs")
    except (KeyError, CopyRefused) as ex:
        return ["persistent.sfs unreadable: %s" % ex]
    if _REWIND_SAVE_PREFIX.encode() in files["persistent.sfs"]:
        problems.append("persistent.sfs names a parsek_rw_ save")
    flight = game.first("FLIGHTSTATE")
    if flight is None or flight.nodes_named("VESSEL"):
        problems.append("FLIGHTSTATE missing or carries a vessel")
    scns = _parsek_scenario(game)
    if len(scns) != 1:
        return problems + ["expected one ParsekScenario node, found %d" % len(scns)]
    trees = scns[0].nodes_named("RECORDING_TREE")
    if len(trees) != 1:
        return problems + ["expected one RECORDING_TREE, found %d" % len(trees)]
    if len(scns[0].nodes_named("MISSION")) != 1:
        problems.append("expected one MISSION row")
    roster = _roster_names(game)
    recs = trees[0].nodes_named("RECORDING")
    tree_ids = {r.value("recordingId") for r in recs}
    expected = set(["persistent.sfs", "persistent.loadmeta"])
    for rec in recs:
        rid = rec.value("recordingId")
        for kind, suffix, hash_key in SIDECAR_KINDS:
            name = "Parsek/Recordings/" + rid + suffix
            data = files.get(name)
            if data is None:
                if kind == "prec":
                    problems.append(name + " missing")
                continue
            expected.add(name)
            named = rec.value(hash_key)
            if named and sidecar_content_hash(data) != named:
                problems.append("%s: content hash differs from %s" % (name, hash_key))
            if kind == "prec":
                try:
                    prec = decode_prec(data, name)
                except CopyRefused as ex:
                    problems.append(str(ex))
                    continue
                for s in prec.strings:
                    if classify_prec_string(s, stock_parts, tree_ids, roster, keep_strings) is None:
                        problems.append("%s: unclassified string %r" % (name, s))
                mname = name[:-len(suffix)] + _MIRROR_SUFFIX
                mirror = files.get(mname)
                if mirror is None:
                    problems.append(mname + " missing")
                    continue
                expected.add(mname)
                try:
                    mtext = mirror.decode("utf-8")
                except UnicodeDecodeError:
                    problems.append(mname + " is not UTF-8")
                    continue
                problems.extend(check_mirror(mtext, mname, rid, rec.value("sidecarEpoch"),
                                             stock_parts, tree_ids, roster, keep_strings))
                continue
            try:
                _header, text = decode_snapshot(data, name)
                snap = parse_lines(split_text(text)[0], name)
            except CopyRefused as ex:
                problems.append(str(ex))
                continue
            for node in snap.walk():
                if node.name == "PART":
                    if (node.value("name") or "") not in stock_parts:
                        problems.append("%s: non-stock part %r" % (name, node.value("name")))
                    for m in node.nodes_named("MODULE"):
                        if (m.value("name") or "") not in STOCK_PART_MODULES:
                            problems.append("%s: non-stock module %r" % (name, m.value("name")))
                    for k, v, _ in node.values:
                        if k == "crew" and v not in roster:
                            problems.append("%s: crew %r not in the roster" % (name, v))
                if node.name == "VESSELMODULES":
                    for m in node.nodes:
                        if m.name not in STOCK_VESSEL_MODULES:
                            problems.append("%s: non-stock vessel module %r" % (name, m.name))
    stray = sorted(f for f in files if f.startswith("Parsek/") and f not in expected)
    if stray:
        problems.append("files no recording names: " + ", ".join(stray))
    return problems
