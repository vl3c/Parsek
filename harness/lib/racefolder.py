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

The lists are those of the build under test, so they judge only what that build wrote: the files
of a player who has a save in the lane, and ``race.cfg`` and ``content.cfg`` when their creator
has one. A rival whose files a fixture brought may have flown with a newer Parsek. His files are
searched for private values all the same, but a key the lists lack is noted
(``FolderReport.unjudged``), and a file of a newer format is noted as unread.

The game is not the only one that writes into the folder. A sync program leaves its own files and
copies of the game's under other names: neither reds by its name, both are searched. What a write
or a copy of the game's was cut off at (``.tmp``, ``.parsek-part``) is read as the file it would
have become. ``raceFolder op=edit`` of the harness appends one comment, which is taken off first.
A standing that is only half there is the structure facets' (``racestructure``), not an error here.

Findings go into result files and logs, so they name the file, the key and the kind of leak and
never repeat the value.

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
older standing was withdrawn since (the save shows only its last state), which flights of a
mission that was committed once and is flown on were part of that commit (``save_facts``), the
first name of a rescued kerbal in a ship's name (stock's own words make the name), a kerbal's name
inside a name the player typed, which goes out as typed (design 4.3), and an account name that is
an everyday word or shorter than four characters.

Pure over an in-memory file map, stdlib only, ASCII only.
"""

from __future__ import annotations

import re
import struct
import zlib
from dataclasses import dataclass, field, replace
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
KIND_CONTENT = "content"        # what the mods of the game are and what its parts may be
KIND_PLAYER = "player"
KIND_STANDING = "standing"
KIND_TREE = "tree"
KIND_TRAJECTORY = "trajectory"
KIND_GHOST = "ghost"
KIND_LEFTOVER = "leftover"
KIND_CONFLICT = "conflict"
KIND_SYNC = "sync"
KIND_UNKNOWN = "unknown"
# The files the game reads. The others lie beside them.
EXCHANGE_KINDS = frozenset((KIND_RACE, KIND_CONTENT, KIND_PLAYER, KIND_STANDING, KIND_TREE,
                            KIND_TRAJECTORY, KIND_GHOST))

PLAYER_ID_RE = re.compile(r"^p_[0-9a-f]{32}$")
CREATOR_SLOT = "0"              # RaceSlots.CreatorSlot
_ID = r"(?P<id>[A-Za-z0-9_-]{1,40})"
_HASH = r"[0-9a-f]{16}"
_KIND_BY_PLACE = (
    (("standings",), re.compile(r"^[0-9]{6,9}\.pstd$"), KIND_STANDING),
    (("payload",), re.compile(r"^%s\.%s\.prec$" % (_ID, _HASH)), KIND_TRAJECTORY),
    (("payload",), re.compile(r"^%s\.%s_ghost\.craft$" % (_ID, _HASH)), KIND_GHOST),
    (("payload", "trees"), re.compile(r"^%s\.%s\.cfg$" % (_ID, _HASH)), KIND_TREE),
)


@dataclass(frozen=True)
class Place:
    """What a file is by its path. ``rules`` is the kind whose rules its content goes by: of a
    copy, a leftover or a sync program's own version of a file, the kind of that file."""

    kind: str
    player: Optional[str] = None
    shared_id: Optional[str] = None     # of the recording or mission
    rules: str = KIND_UNKNOWN


# What a write or a copy of the game's leaves behind when it is cut off (RaceFolder.cs,
# FileIOUtils.cs, RaceFileNames.PartSuffix), around the name of the file it was to become.
_LEFTOVER_RES = (re.compile(r"^(.+)\.parsek-part$", re.I),
                 re.compile(r"^(.+?)(?:\.[0-9a-f]{8})?\.tmp$", re.I),
                 re.compile(r"^(.+?)\.(?:bak|interrupted-tmp)\.[^/]*$", re.I))

# What a sync program puts into the name of the second version of a file: Google Drive, Dropbox,
# Syncthing and Nextcloud, Syncthing's archive, OneDrive (the name of the other computer).
_CONFLICT_MARKS = (r" ?\([^/]*\)", r"[-._ ]*(?:sync-)?conflict[^/.]*", r"~[0-9]{8}-[0-9]{6}",
                   r" ?-[^/.]{1,63}")
_CONFLICT_RES = tuple(re.compile(mark + r"(?=(?:_ghost)?(?:\.[A-Za-z][A-Za-z-]*)*$)", re.I)
                      for mark in _CONFLICT_MARKS)
_FOLDER_COPY_RE = re.compile(r"^(players|standings|payload|trees|p_[0-9a-f]{32})(?:%s)$"
                             % "|".join(_CONFLICT_MARKS), re.I)

# A sync program's (or a file manager's) own folders and files.
_SYNC_FOLDER_RE = re.compile(r"^\.(?:stfolder.*|stversions|sync|dropbox\.cache"
                             r"|tmp\.drive(?:down|up)load)$", re.I)
_SYNC_FILE_RE = re.compile(
    r"^(?:desktop(?: ?\([^/]*\)|-[^/.]*)?\.ini|thumbs\.db|\.ds_store|icon\r?|\.dropbox(?:\.attr)?"
    r"|\.stfolder|\.stignore|\._?sync_[0-9a-z]+\.db(?:-wal|-shm)?|\.owncloudsync\.log.*|\._.+"
    r"|\.[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12})$", re.I)
# What only a save has, whoever's: such a name in the folder is never a newer build's idea.
_SAVE_FILE_RE = re.compile(r"(?:^|/|syncthing[~.])(?:local\.cfg|index\.cfg|[^/]*\.sfs"
                           r"|[^/]*\.loadmeta|[^/]*_vessel\.craft|[^/]*\.pcrf"
                           r"|[A-Za-z0-9_-]+(?:_ghost\.craft|\.prec))(?:$|\.)", re.I)
# Around the name of a file that is still coming in.
_SYNC_PART_RES = (re.compile(r"^(?:~|\.)syncthing[~.](.+)\.tmp$", re.I),
                  re.compile(r"^(.+)\.!sync$", re.I))


def _exchange_place(parts: Sequence[str]) -> Optional[Place]:
    """The place of a path the game itself writes and reads."""
    if list(parts) == ["race.cfg"]:
        return Place(KIND_RACE, rules=KIND_RACE)
    if list(parts) == ["content.cfg"]:
        return Place(KIND_CONTENT, rules=KIND_CONTENT)
    if len(parts) < 3 or parts[0] != "players" or not PLAYER_ID_RE.match(parts[1]):
        return None
    if list(parts[2:]) == ["player.cfg"]:
        return Place(KIND_PLAYER, parts[1], rules=KIND_PLAYER)
    for place, pattern, kind in _KIND_BY_PLACE:
        m = pattern.match(parts[-1])
        if m and tuple(parts[2:-1]) == place:
            return Place(kind, parts[1], m.groupdict().get("id"), kind)
    return None


def _as(kind: str, target: Place) -> Place:
    return Place(kind, target.player, target.shared_id, target.rules)


def place_of(path: str) -> Place:
    parts = path.split("/")
    exact = _exchange_place(parts)
    if exact is not None:
        return exact
    folders, name = parts[:-1], parts[-1]

    kept = [p for p in folders if not _SYNC_FOLDER_RE.match(p)]
    part = next(filter(None, (r.match(name) for r in _SYNC_PART_RES)), None)
    if len(kept) < len(folders) or part:
        return _as(KIND_SYNC, place_of("/".join(kept + [part.group(1) if part else name])))
    player = parts[1] if len(parts) > 2 and parts[0] == "players" else None
    if _SYNC_FILE_RE.match(name):
        return Place(KIND_SYNC, player)

    plain = [m.group(1) if m else p for p, m in ((p, _FOLDER_COPY_RE.match(p)) for p in folders)]
    if plain != folders:
        target = place_of("/".join(plain + [name]))
        return target if target.kind == KIND_UNKNOWN else _as(KIND_CONFLICT, target)
    for mark in _CONFLICT_RES:
        for m in mark.finditer(name):
            target = place_of("/".join(folders + [name[:m.start()] + name[m.end():]])) \
                if m.start() else Place(KIND_UNKNOWN)
            if target.kind in EXCHANGE_KINDS:
                return _as(KIND_CONFLICT, target)
    for leftover in _LEFTOVER_RES:
        m = leftover.match(name)
        if m:
            target = place_of("/".join(folders + [m.group(1)]))
            return Place(KIND_LEFTOVER, target.player or player, target.shared_id, target.rules)
    return Place(KIND_UNKNOWN, player)


def classify_file(path: str) -> Tuple[str, Optional[str], Optional[str]]:
    """``(kind, player id or None, recording or tree id or None)`` of a folder file; the id only
    of a file the game reads."""
    place = place_of(path)
    return place.kind, place.player, place.shared_id if place.kind in EXCHANGE_KINDS else None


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
# RaceGameTable.Build, one flat list of lines.
CONTENT = _allowed("id mod node upgrade experiment resource physics world body place part values variant")
PLAYER = _allowed("raceFormat raceId playerId displayName kind look suit siteSlot joinedRealTime")

# StandingCodec.Write and AddStands. MILESTONES and the two lists of DISCLOSURE are the milestone and
# disclosure tasks' (R3E-11, R3E-15), named ahead of them from design 6.1.
_MARK = _allowed("kind detail ut")
_NAMED = _allowed("id name")
STANDING = _allowed(STANDING=_allowed(
    "raceFormat seq playerId exportedRealTime lastByClock prevSeq prevHash note signature frontierUT stopped",
    # The ends of the game: when, who set one, and which share of whom counts there.
    COUNTS=_allowed("at seq proof"), NEXT=_allowed("from to"),
    STAGES=_allowed(STAGE=_allowed("from to by madeAt", COUNTED=_allowed("playerId seq proof"))),
    LOOK=_allowed("displayName look suit siteSlot"),
    RECORDINGS=_allowed(REC=_allowed(
        "id tree startUT endUT prec ghost recordingFormatVersion recordingSchemaGeneration launchSite",
        TOOL=_MARK, UNCOUNTED=_allowed("why name ut"))),
    TREES=_allowed(TREE=_allowed("id hash proof")),
    MILESTONES=_allowed(M=_allowed(
        "id ut recordingId since inOrbit",
        COAST=_allowed("gravParameter body sma ecc inc lan argPe mna epoch",
                       REACHED=_allowed("sphereRadius body sma ecc inc lan argPe mna epoch")))),
    LEFTOVERS=_allowed(L=_allowed("recordingId fromUT untilUT vtype lost")),
    FLAGS=_allowed(F=_allowed(
        "recordingId site placedBy plaque flagUrl body lat lon alt rot ut pickupUT")),
    # When and how often a looped mission leaves; never what it carries or why it waits.
    LOOPS=_allowed(LOOP=_allowed("kind tree firstUT everyS startUT fromUT untilUT number",
                                 SHIP=_allowed("recordingId startUT endUT drawnUntilUT"),
                                 # Told launch by launch: which part of a shared flight when, and its turn.
                                 WAY=_allowed("", SHIP=_allowed(
                                     "recordingId part", BESIDE=_allowed("recordingId orbit clock from comes leaves then slides slidesBack circlesAside wayIn ahead at along"))),
                                 # The numbers of a station's parts that a docked ship's recording has too.
                                 HIDES=_allowed("recordingId parts"),
                                 LAUNCH=_allowed("ut turn way orbit tilt hurry aside"))),
    # The player's own numbers for the Statistics and Records tabs: results, never what they were made of.
    STATS=_allowed(S=_allowed("id r v ut recordingId")),
    NAMES=_allowed(VESSEL=_NAMED, MISSION=_NAMED),
    DISCLOSURE=_allowed("testTooling contentDiffers", SAVE_MARK=_MARK, DEBUG_COMPLETION=_allowed("id ut"),
                        MOD_LIST=MOD_LIST, DIFFICULTY=DIFFICULTY),
    SEEN=_allowed(RIVAL=_allowed("playerId seq hash"))))

# Where a standing names other players: what its writer had seen of each, who set an end of the game (every player's
# standing repeats it) and whose share counts there.
NAMES_OTHERS = frozenset({
    (("STANDING", "SEEN", "RIVAL"), "playerId"),
    (("STANDING", "STAGES", "STAGE"), "by"),
    (("STANDING", "STAGES", "STAGE", "COUNTED"), "playerId")})

# RaceTreeFile.Shared and RaceExportSource.AddProofs.
_POSITION = _allowed("body lat lon alt rotX rotY rotZ rotW rotationRecorded situation")
TREE = _allowed(
    RECORDING_TREE=_allowed(
        "id treeName rootRecordingId treeFormatVersion recordingSchemaGeneration",
        RECORDING=_allowed(
            "recordingId vesselName treeId explicitStartUT explicitEndUT terminalState "
            "terminalPredicted quietEnd mergedAwayUT endpointPhase endpointBodyName tOrbInc tOrbEcc tOrbSma "
            "tOrbLan tOrbArgPe tOrbMna tOrbEpoch tOrbBody terrainHeightAtEnd "
            "recordingFormatVersion recordingSchemaGeneration chainId chainIndex chainBranch "
            "isDebris parentAnchorRecordingId splitRuleVersion parentBranchPointId "
            "childBranchPointId vesselPersistentId switchSegmentSessionId recordedVesselGuid",
            TERMINAL_POSITION=_POSITION, SURFACE_POSITION=_POSITION),
        BRANCH_POINT=_allowed("id ut type parentId childId")),
    PROOFS=_allowed(P=_allowed("id prec ghost")))

# PublicGhostProjection.Vessel. The last two lines of the module are the fields of
# ModPartModuleTable's rows, which the exporter keeps for those modules only; here they pass in
# any module, because they are poses and switches and none can name anybody.
_ENGINE_SET = _allowed()     # its keys are names of the model's objects (PublicGhostProjection.EngineSet)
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
    "currentState prefabBaseURL CurrentSelection IsActive greeblesActive animationState "
    "savedRotation currentModeIndex CurrentCharge status color slot blinkEnabled onMillis "
    "offMillis springRating invertTrackTexture steeringLocked steeringLimit isFlipped "
    "strutRotation wheelRotation strutExtension ControlValue isClone "
    "rcsIsOn Deployed EngineIgnited IsDeployed SavedState deployed deploymentState lightsOn "
    "nextIsReverse reverseAnimation scanning fairingEnabled broken Rotating fullyDeployed "
    "flameout experimentNumber experimentsNumber parsekPanelKept primaryDeployed turbineSpeed "
    "Enabled flapTarget leadingEdgeExtended positionOnVesselSet wingIsPointingLeft "
    "depState currentArea lampOn lightRangeOverride spotAngleOverride Color Intensity Range "
    "spotLight FlashOn FlashOff Interval activeEngineType baseDiameter height minAtmoPressure "
    "maxAtmoPressure minScale maxScale ignorePitch ignoreYaw ignoreRoll dockPosition "
    "ExtensionLimit navLightSwitch AoAdesiredFlap selectedSetupID jettisoned ExtensionSpeed "
    "hasPlayed "
    # Konstruction and Wild Blue.
    "transformDeltas variantApplied variantIndex isVisible decalURL isReversed nameTagURL "
    "currentOptionIndex showBracing showClosedMesh red green blue level "
    # Sunk Works Maritime.
    "CavityScale ventState isReverseThrust maximumCavityRadius showFoamAnimation cavityOpacity "
    # KIU Pack.
    "segments heightSegments railPositions hookRopePairs animatedExtraHookIds "
    # The mod modules' own (ModPartModuleTable, KerBalloonModule).
    "actuatorSpeed AnimationSpeed animSpeed controlAuthority currentPosition "
    "currentRotationAngle decalsVisible experimentLimit experimentsLimit flapSpeed hasBurst "
    "hasInflated isCooling isDeflating isInflated isInflating IsOn isSpoiler "
    "leadingEdgeSpeed maxdeflect maxdeflectFlap maxElevatorSpeed Mep_State MEPlabState "
    "meshesVisible PartialDeployPercentage pitchaxis primaryDeployLimit primaryPanelIndex "
    "rollaxis rotationDegPerSec rotationState targetPosition travelDistance turbineMinRPS "
    "turbineStateID velocityMetersPerSec yawaxis "
    "targetXTransFrame targetYTransFrame targetXRotFrame targetYRotFrame animationComplete "
    "targetElevation targetRotation minElevationAngle minRotationAngle "
    "animPosition bottomProgress topProgress prepareProgress releaseProgress bufferElapsed "
    # The two values of a Textures Unlimited paint (PartPaint.Rows).
    "currentTextureSet persistentData",
    COLORZONE_DATA=_allowed("Name PrimarySwatch SecondarySwatch"),
    XSECTION=_allowed("h r"),
    PARACHUTE=_allowed(
        "parachuteName baseParachuteName capName preDeploymentAnimation deploymentAnimation "
        "preDeploymentSpeed deploymentSpeed forcedOrientation maxRotation preDeployedDiameter "
        "deployedDiameter referenceDiameter canopyCount depState time"),
    CHUTE=_allowed("chuteID modelID"),
    STOREDPARTS=_allowed(STOREDPART=_allowed("partName")),
    State=_allowed(Keys=_allowed("key"), Values=_allowed(ValueType=_ENGINE_SET)))
GHOST = _allowed(SNAPSHOT_SIDECAR=_allowed(VESSEL=_allowed(
    "type lastUT lct root CoM",
    CTRLSTATE=_allowed("mainThrottle"),
    PART=_allowed(
        "name part persistentId parent attN srfN sym attm moduleVariantName flag pos position rot "
        "rotation",
        PARTDATA=_allowed("pos rot tpersID"),
        RESOURCE=_allowed("name amount maxAmount"),
        MODULE=_MODULE))))
# PublicGhostProjection.IsDecal.
_DECAL_RE = re.compile(r"^Flag.*(?:Active|TexturePath)$")

ALLOWED_BY_KIND: Mapping[str, Allowed] = {
    KIND_RACE: RACE, KIND_CONTENT: CONTENT, KIND_PLAYER: PLAYER, KIND_STANDING: STANDING,
    KIND_TREE: TREE, KIND_GHOST: GHOST}

# The newest format numbers this scan reads: RaceFormat.Current, RecordingTree
# .CurrentTreeFormatVersion, RecordingSchema.CurrentRecordingSchemaGeneration and
# RaceFormat.RecordingLayout.
RACE_FORMAT = 1
SCHEMA_GENERATION = 4
SNAPSHOT_FORMAT = 0             # SnapshotSidecarCodec.CurrentFormatVersion
_FORMAT_LIMITS: Mapping[str, Mapping[str, int]] = {
    KIND_RACE: {"raceFormat": RACE_FORMAT},
    KIND_PLAYER: {"raceFormat": RACE_FORMAT},
    KIND_STANDING: {"STANDING/raceFormat": RACE_FORMAT},
    KIND_TREE: {"RECORDING_TREE/treeFormatVersion": 0,
                "RECORDING_TREE/recordingSchemaGeneration": SCHEMA_GENERATION,
                "RECORDING_TREE/RECORDING/recordingSchemaGeneration": SCHEMA_GENERATION,
                "RECORDING_TREE/RECORDING/recordingFormatVersion": 2}}

# All that `raceFolder op=edit` of the harness appends to a file (hlib.RACE_FOLDER_EDIT_BYTES).
HARNESS_EDIT_BYTES = b"\n// parsek harness raceFolder edit\n"

# StandingCodec.ProofLinePrefix: the one comment any shared file has, as the last line.
_PROOF_LINE_RE = re.compile(r"^// parsek-proof [0-9]+ [0-9a-f]{64}$")
_MONEY_KEY_RE = re.compile(r"funds|science|reputation|^sci$|^rep$|currency", re.I)

# The names a player gives a vessel, a mission, the race or himself. One that IS a kerbal's name
# must have been replaced; one that only holds it was typed and goes out as typed (design 4.3).
_TYPED_NAME_RE = re.compile(r"(?:^name|(?:^|/)displayName|NAMES/VESSEL/name|NAMES/MISSION/name"
                            r"|RECORDING/vesselName|RECORDING_TREE/treeName)$")
_NAME_KEYS = frozenset(("name", "displayName", "vesselName", "treeName"))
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


def read_cfg(text: str) -> Tuple[List[CfgLine], Optional[str], str]:
    """``(lines, error, the text behind the error)``. Stricter than stock's reader on purpose: a
    file the race's writers did not lay out is an error, never a file read half."""
    out: List[CfgLine] = []
    stack: List[str] = []
    name: Optional[str] = None
    rows = text.lstrip("\ufeff").split("\n")

    def stop(number: int, why: str) -> Tuple[List[CfgLine], str, str]:
        return out, "line %d: %s" % (number, why), "\n".join(rows[number - 1:])

    for number, raw in enumerate(rows, start=1):
        line = raw.strip()
        if not line:
            continue
        if name is not None and line != "{":
            return stop(number, "no brace after a node's name")
        if line == "{":
            if name is None:
                return stop(number, "a brace without a node name")
            stack.append(name)
            name = None
        elif line == "}":
            if not stack:
                return stop(number, "a closing brace too many")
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
        return out, "it ends inside a node", ""
    return out, None, ""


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
LAST_EVENT_TYPE = 14
_FLAG_PICKED_UP = 9


@dataclass(frozen=True)
class Trajectory:
    layout: int
    generation: int
    counter: int                            # the header's sidecar epoch
    recording_id: str
    strings: Tuple[str, ...] = ()
    flag_strings: FrozenSet[str] = frozenset()
    money: Tuple[str, ...] = ()             # "<list>.<column>" that holds more than zeroes
    noted_events: Tuple[Tuple[int, str], ...] = ()


class Reader:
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


def open_trajectory(data: bytes, header_only: bool = False) -> Tuple[Trajectory, Optional[bytes]]:
    """The header of a trajectory file and its unpacked body, which is checked against it; no body
    for a file in another layout than the race's, or with ``header_only``. Raises ``ValueError``."""
    try:
        head = Reader(data)
        if head.take(4) != TRAJECTORY_MAGIC:
            raise ValueError("no trajectory file")
        layout, generation, counter = head.int32(), head.int32(), head.int32()
        header = Trajectory(layout, generation, counter, head.string())
        if header_only or layout != SHARED_LAYOUT:
            return header, None
        flags, codec, length, packed, crc = _V2_HEADER.unpack(head.take(_V2_HEADER.size))
        if codec != 1 or packed != len(data) - head.at or not 0 < length <= MAX_BODY_BYTES:
            raise ValueError("a header that does not fit the file")
        inflater = zlib.decompressobj(-15)
        body = inflater.decompress(data[head.at:], length + 1)
        if (len(body) != length or inflater.unused_data
                or zlib.crc32(body, zlib.crc32(bytes([flags]))) != crc):
            raise ValueError("a body that does not match its header")
        return header, body
    except UnicodeDecodeError:
        raise ValueError("a string that is not text")
    except (struct.error, zlib.error) as exc:
        raise ValueError(str(exc))


def read_trajectory(data: bytes, header_only: bool = False) -> Trajectory:
    """What the scan reads of a trajectory. Raises ``ValueError`` for a file that is no whole one."""
    header, body = open_trajectory(data, header_only)
    if body is None:
        return header
    try:
        r = Reader(body)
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
        return replace(header, strings=strings, flag_strings=frozenset(flag_strings),
                       money=tuple(money), noted_events=tuple(noted))
    except UnicodeDecodeError:
        raise ValueError("a string that is not text")
    except struct.error as exc:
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
    # Of missions that were committed once and are in the save only as flown on.
    flown_on: FrozenSet[str] = frozenset()
    shared: int = 0                             # standings the save says are in the folder
    # Flights of the campaign fixture the race was laid over, which every player starts with.
    host: FrozenSet[str] = frozenset()


def _nodes_deep(node: saveparse.SfsNode, name: str) -> Iterable[saveparse.SfsNode]:
    for child in node.nodes:
        if child.name == name:
            yield child
        else:
            yield from _nodes_deep(child, name)


def shared_standings(own: Mapping[str, bytes]) -> int:
    """How many standings a save says it has put into the shared folder, by the files of its
    ``Parsek/Race/own/``: the ``copiedOut`` notes of ``index.cfg`` (OwnMirrorIndex.cs), or every
    standing it keeps when the index does not read."""
    def is_standing(name: str) -> bool:
        return bool(_KIND_BY_PLACE[0][1].match(name))

    lines, error, _ = read_cfg(own.get("index.cfg", b"}").decode("utf-8", errors="replace"))
    if error:
        return sum(1 for p in own if p.startswith("standings/") and is_standing(p.split("/")[-1]))
    return len({line.text for line in lines if line.where == "copiedOut" and is_standing(line.text)})


def save_facts(name: str, player: Optional[str], root: saveparse.SfsNode,
               own: Mapping[str, bytes] = {}) -> SaveFacts:
    """A flight is uncommitted when its mission is still being flown or waits for its merge
    (``isActive`` / ``isPending``), or when it is itself ``NotCommitted`` (an open Re-Fly), and
    no committed mission of the save has it too.

    One kind of open mission WAS committed. A quickload into a mission that is flown on takes the
    committed copy out of memory (``ParsekScenario.TryRestoreActiveTreeNode``,
    ``RemoveCommittedTreeById``), and the next save writes the mission as ``isActive`` alone. Its
    ``MISSION`` row tells it apart: only the commit of a mission makes one
    (``TreeCommitService.FinalizeTreeCommit``). Which of its flights that commit had, the save no
    longer says."""
    kerbals: Set[str] = set()
    committed: Set[str] = set()
    uncommitted: Set[str] = set()
    flown_on: Set[str] = set()
    for game in root.nodes_named("GAME"):
        for roster in game.nodes_named("ROSTER"):
            kerbals.update(k.value("name") or "" for k in roster.nodes_named("KERBAL"))
        for scenario in game.nodes_named("SCENARIO"):
            if scenario.value("name") != "ParsekScenario":
                continue
            missions = {m.value("treeId") for m in _nodes_deep(scenario, "MISSION")}
            for tree in _nodes_deep(scenario, "RECORDING_TREE"):
                mission = tree.value("id") or ""
                is_open = "True" in (tree.value("isActive"), tree.value("isPending"))
                into = committed if not is_open else flown_on if mission in missions else uncommitted
                into.add(mission)
                for rec in tree.nodes_named("RECORDING"):
                    provisional = rec.value("mergeState") in ("NotCommitted", "0")
                    (uncommitted if provisional else into).add(rec.value("recordingId") or "")
    return SaveFacts(name, player, frozenset(kerbals - {""}), frozenset(committed - {""}),
                     frozenset(uncommitted - committed - {""}),
                     frozenset(flown_on - committed - uncommitted - {""}), shared_standings(own))


# ---------------------------------------------------------------------------
# The scan.
# ---------------------------------------------------------------------------


@dataclass(frozen=True)
class FolderFinding:
    path: str                    # as it may be shown (_Scan.shown)
    leak: str                    # one of LEAK_CLASSES
    detail: str                  # the key and the kind, never the value
    line: Optional[int] = None

    def describe(self) -> str:
        return "%s in %s%s: %s" % (self.leak, self.path,
                                   ":%d" % self.line if self.line is not None else "", self.detail)


@dataclass(frozen=True)
class FolderReport:
    """``status``: FAIL with any finding, else ERROR when a file could not be read whole or a save
    says it shared what the folder does not have, else VACUOUS when the folder holds no race,
    else PASS. ``unread`` and ``unjudged`` move no status: they say what a PASS leaves open."""

    status: str
    findings: Tuple[FolderFinding, ...] = ()
    errors: Tuple[str, ...] = ()
    files_by_kind: Mapping[str, int] = field(default_factory=dict)
    players: int = 0
    # Players with a save in the lane, whose flights could be held against it.
    players_with_save: int = 0
    # Files that were not read whole and need not be: a rival's of a newer format, a standing or
    # a leftover that is half there.
    unread: Tuple[str, ...] = ()
    # What nothing here says is private or public: a rival's keys and files that the lists lack,
    # flights of a mission that is flown on.
    unjudged: Tuple[str, ...] = ()
    # Of every path that may not be printed as it is: what to print.
    shown: Mapping[str, str] = field(default_factory=dict)

    @property
    def leaked(self) -> bool:
        return bool(self.findings)

    def to_dict(self, cap: int) -> Dict:
        return {"status": self.status, "findingCount": len(self.findings),
                "leaks": sorted({f.leak for f in self.findings}),
                "findings": [f.describe() for f in self.findings[:cap]],
                "errors": list(self.errors[:cap]),
                "unreadCount": len(self.unread), "unread": list(self.unread[:cap]),
                "unjudgedCount": len(self.unjudged), "unjudged": list(self.unjudged[:cap]),
                "filesByKind": dict(self.files_by_kind),
                "players": self.players, "playersWithSave": self.players_with_save}


# The home folder of somebody, or a computer on his network.
_HOME_PATH = r"\\\\[^\\/\s]+[\\/]|(?:^|[\\/\s\"'=])(?:Users|home)[\\/][^\\/\s]"
_HOME_PATH_RE = re.compile(_HOME_PATH, re.I)
# Those, or any drive (C:\ or C:/).
_PC_PATH_RE = re.compile(r"(?<![A-Za-z0-9])[A-Za-z]:[\\/]|" + _HOME_PATH, re.I)

# Account names that say nothing about anybody or are words of ordinary text and of the game.
GENERIC_MACHINE_NAMES = frozenset((
    "root user users admin administrator runner localhost default public guest desktop laptop "
    "owner home test tester testing play player players game games gamer gaming race racer races "
    "local shared share server system windows linux computer parsek kerbal kerbals kerbin mun "
    "minmus duna eeloo jool moho dres laythe tylo vall gilly pilot engineer scientist ship ships "
    "vessel rocket station probe lander rover plane base orbit landed flying space moon science "
    "mission missions flight flights launch crew flag flags mark human name none true false "
    "white black orange yellow blue green silver gold small medium large light heavy long short "
    "first second third last north south east west squad stock engine wing tank fuel solid liquid "
    "decoupler parachute module part parts pod cockpit hatch ladder antenna solar panel battery "
    "wheel gear docking port fairing nose cone booster").split())
MIN_MACHINE_NAME_LENGTH = 4
MIN_WORD_LENGTH = 3


def _words_pattern(words: Iterable[str]) -> Optional["re.Pattern[str]"]:
    usable = sorted({w for w in words if len(w) >= MIN_WORD_LENGTH}, key=lambda w: (-len(w), w))
    if not usable:
        return None
    return re.compile(r"(?<!\w)(?:%s)(?!\w)" % "|".join(re.escape(w) for w in usable), re.I)


_RUN_RE = re.compile(r"[^\W_]+")
_NUMBER_BEHIND_RE = re.compile(r"(?<=[^\W\d_])[0-9]{1,4}$")


class MachineNames:
    """Finds an account or computer name however it is written: any case, with or without a dash,
    a dot or an underscore inside, and with a number behind it: ``anna`` and ``anna3-pc`` are both
    in ``ANNA3_pc``. Only whole words, so ``anna3`` is not in ``anna30``. A name that has neither a
    digit nor a separator is not looked for across a blank: two words of a ship's name are not the
    account ``kerbalx``."""

    def __init__(self, names: Iterable[str]):
        self.names: Dict[str, bool] = {}
        for name in names:
            squashed = "".join(_RUN_RE.findall(name)).casefold()
            if len(squashed) >= MIN_MACHINE_NAME_LENGTH and squashed not in GENERIC_MACHINE_NAMES \
                    and not squashed.isdigit():
                across = squashed != name.casefold() or any(c.isdigit() for c in squashed)
                self.names[squashed] = self.names.get(squashed, False) or across
        self.longest = max(map(len, self.names), default=0)

    def spans(self, text: str) -> Iterable[Tuple[int, int]]:
        if not self.names:
            return
        runs = [(m.start(), m.end(), m.group(0).casefold()) for m in _RUN_RE.finditer(text)]
        for i, (start, end, word) in enumerate(runs):
            if _NUMBER_BEHIND_RE.sub("", word) in self.names:
                yield start, end
                continue
            blank = False
            j = i
            while len(word) <= self.longest:
                if word in self.names and (self.names[word] or not blank):
                    yield start, end
                    break
                j += 1
                gap = text[end:runs[j][0]] if j < len(runs) else ""
                if len(gap) != 1 or gap not in "-_. ":
                    break
                blank = blank or gap == " "
                end, word = runs[j][1], word + runs[j][2]

    def without(self, chosen: Iterable[str]) -> "MachineNames":
        """Less every name that is in one somebody chose to be seen by."""
        found = {"".join(_RUN_RE.findall(text[a:b])).casefold()
                 for text in chosen for a, b in self.spans(text)}
        public = found | {_NUMBER_BEHIND_RE.sub("", n) for n in found}
        left = MachineNames(())
        left.names = {n: across for n, across in self.names.items() if n not in public}
        left.longest = max(map(len, left.names), default=0)
        return left


def _id_pattern(shared_id: str) -> str:
    """An id of the game's own length is found inside any text; a short one of a hand-made
    fixture only as a word, or it would be found inside a hash."""
    exact = re.escape(shared_id)
    return exact if len(shared_id) >= 16 else r"(?<!\w)%s(?!\w)" % exact


# One line of a text of unknown make: a ConfigNode, an INI file or JSON.
_LOOSE_KEY_RE = re.compile(r"^[\s\"'{,]*([A-Za-z_]\w*)[\"']?\s*[=:](.*)$")
_PRINTABLE_RE = re.compile(r"[ -~]{12,}")
_PLAIN_KEY_RE = re.compile(r"^[A-Za-z_][\w.]{0,59}$")


def _loose_text(data: bytes) -> str:
    """The text of a file that no reader here reads: all of it, or of bytes the runs that are
    long enough to be text."""
    if data[:2] in (b"\xff\xfe", b"\xfe\xff"):
        return data.decode("utf-16", errors="replace")
    text = data.decode("utf-8", errors="replace")
    odd = sum(1 for c in text if c == "\ufffd" or (c < " " and c not in "\t\r\n"))
    if odd * 20 <= len(text):
        return text
    return "\n".join(_PRINTABLE_RE.findall(data.decode("latin-1")))


class _Scan:
    def __init__(self, files: Mapping[str, bytes], saves: Sequence[SaveFacts],
                 machine_names: Sequence[str]):
        self.files: Dict[str, bytes] = {}
        for path, data in files.items():
            while data.endswith(HARNESS_EDIT_BYTES):
                data = data[:-len(HARNESS_EDIT_BYTES)]
            self.files[path.replace("\\", "/").lstrip("/")] = data
        self.findings: List[FolderFinding] = []
        self.errors: List[str] = []
        self.unread: List[str] = []
        self.unjudged: List[str] = []
        self.places = {path: self._with_content(path) for path in self.files}
        self.cfgs: Dict[str, List[CfgLine]] = {}
        self.torn: Dict[str, str] = {}      # what is behind the place where a file breaks off
        self.players = sorted({p.player for p in self.places.values() if p.kind != KIND_SYNC
                               and p.player and PLAYER_ID_RE.match(p.player)})
        self.saves = saves
        self.saves_of: Dict[str, List[SaveFacts]] = {}
        for facts in saves:
            if facts.player:
                self.saves_of.setdefault(facts.player, []).append(facts)
        self.shown: Dict[str, str] = {}
        failed = {path: why for path, place in sorted(self.places.items())
                  for why in [self._read(path, place)] if why}
        # The names somebody chose to be seen by. One that happens to be a kerbal's, the
        # account's or a save's is public by that choice.
        chosen = {line.text for path, lines in self.cfgs.items() for line in lines
                  if self.places[path].kind in EXCHANGE_KINDS | {KIND_CONFLICT}
                  and (line.key == "displayName"
                       or (self.places[path].rules == KIND_RACE and line.where == "name"))}
        lowered = {c.lower() for c in chosen}

        def private(words: Iterable[str]) -> Set[str]:
            return {w for w in words if w.lower() not in lowered}

        self.kerbals = private(k for s in saves for k in s.kerbals)
        self.kerbal_words = _words_pattern(self.kerbals)
        self.save_words = _words_pattern(private(s.name for s in saves))
        self.machine = MachineNames(machine_names).without(chosen)
        self._own_ids(saves)
        creators = {place.player for path, place in self.places.items()
                    if place.kind == KIND_PLAYER and any(
                        line.where == "siteSlot" and line.text == CREATOR_SLOT
                        for line in self.cfgs.get(path, ()))}
        self.race_is_ours = not creators or bool(creators & set(self.saves_of))
        for path in sorted(self.files):
            shown = self._show(path)
            if shown != path:
                same = sum(1 for other in self.shown.values() if other.split(" [")[0] == shown)
                self.shown[path] = "%s [%s %d]" % (shown, self.places[path].kind, same + 1)
        for path, why in failed.items():
            self.problem(path, why)

    # ----- what may be printed -----

    def _show(self, path: str) -> str:
        """A name the game gives holds ids and hashes. Any other is somebody else's words: a sync
        program writes the names of people and computers into the ones it makes."""
        if self.places[path].kind in EXCHANGE_KINDS:
            return path
        out = re.sub(r"\([^)/]*\)", "(...)", path)
        for m in reversed([m for m in re.finditer(r"[^/]+", out)]):
            name = m.group(0)
            if self.places[path].kind == KIND_CONFLICT:
                name = re.sub(r"^((?:[0-9]{6,9}|player|race|content|[\w-]{1,40}\.[0-9a-f]{16}(?:_ghost)?))"
                              r" ?-[^/.]+(?=\.)", r"\1-(...)", name)
                folder = _FOLDER_COPY_RE.match(name)
                name = folder.group(1) + " (...)" if folder else name
            elif self.places[path].kind == KIND_SYNC:
                name = re.sub(r"^desktop-[^/.]*", "desktop-(...)", name, flags=re.I)
            for a, b in reversed(list(self.machine.spans(name))):
                name = name[:a] + "(...)" + name[b:]
            for words in (self.kerbal_words, self.save_words):
                name = words.sub("(...)", name) if words else name
            out = out[:m.start()] + name + out[m.end():]
        return out

    def _key(self, parts: Iterable[str]) -> str:
        """A key by its nodes. One that is no plain word may be a value in the wrong place."""
        return "/".join(p if _PLAIN_KEY_RE.match(p) and not self._private_words(p)
                        else "(no plain key)" for p in parts)

    def _private_words(self, text: str) -> bool:
        return bool(any(True for _ in self.machine.spans(text)) or any(
            words.search(text) for words in (self.kerbal_words, self.save_words) if words))

    def add(self, path: str, leak: str, detail: str, line: Optional[int] = None) -> None:
        finding = FolderFinding(self.shown.get(path, path), leak, detail, line)
        if finding not in self.findings:
            self.findings.append(finding)

    def note(self, into: List[str], path: str, what: str) -> None:
        text = "%s: %s" % (self.shown.get(path, path), what)
        if text not in into:
            into.append(text)

    def problem(self, path: str, why: str) -> None:
        """A file that does not read whole. Only one that the game reads is an error, and of those
        no standing: whether it is all there is a facet of the structure."""
        kind = self.places[path].kind
        self.note(self.errors if kind in EXCHANGE_KINDS and kind != KIND_STANDING else self.unread,
                  path, why)

    # ----- reading -----

    def _with_content(self, path: str) -> Place:
        """A name can hide what a file is; its first bytes tell."""
        place = place_of(path)
        rules = {TRAJECTORY_MAGIC: KIND_TRAJECTORY,
                 resourceq.SNAPSHOT_MAGIC: KIND_GHOST}.get(self.files[path][:4])
        if place.kind in EXCHANGE_KINDS or rules is None or rules == place.rules:
            return place
        return Place(place.kind, place.player, None, rules)

    def _read(self, path: str, place: Place) -> Optional[str]:
        """Lays out a ConfigNode file; why it is not whole, or None."""
        if place.rules not in ALLOWED_BY_KIND:
            return None
        data, error = self.files[path], None
        strict = place.kind in EXCHANGE_KINDS and place.kind != KIND_STANDING
        try:
            text = resourceq.decode_snapshot_sidecar(data) if place.rules == KIND_GHOST \
                else data.decode("utf-8")
        except (ValueError, zlib.error, struct.error) as exc:
            error = "not readable (%s)" % (
                "not text" if isinstance(exc, UnicodeDecodeError) else exc)
            if strict:
                return error
            text = self._part_of(data) if place.rules == KIND_GHOST \
                else data.decode("utf-8", errors="replace")
        lines, broken, rest = read_cfg(text)
        if error or broken or (not strict and not text.endswith("\n")):
            self.torn[path] = rest
        self.cfgs[path] = lines
        return error or broken

    @staticmethod
    def _part_of(data: bytes) -> str:
        """As much of a packed snapshot as is there."""
        if data[:4] != resourceq.SNAPSHOT_MAGIC:
            return ""
        try:
            part = zlib.decompressobj(-15).decompress(data[resourceq.SNAPSHOT_HEADER_BYTES:],
                                                      MAX_BODY_BYTES)
        except zlib.error:
            return ""
        return part.decode("utf-8", errors="replace")

    def _own_ids(self, saves: Sequence[SaveFacts]) -> None:
        """Whose each recording and mission id is: by its files here and by the saves."""
        self.holders: Dict[str, Set[str]] = {}
        self.owners: Dict[str, Set[str]] = {}
        for place in self.places.values():
            if place.player and place.shared_id:
                self.holders.setdefault(place.shared_id, set()).add(place.player)
        for facts in saves:
            if facts.player:
                for own in facts.committed | facts.uncommitted | facts.flown_on | {facts.player}:
                    self.owners.setdefault(own, set()).add(facts.player)
        for own in frozenset().union(*(facts.host for facts in saves)):
            self.owners.setdefault(own, set()).update(self.players)
        for player in self.players:
            self.owners.setdefault(player, set()).add(player)
        self.foreign: Dict[str, Optional["re.Pattern[str]"]] = {}
        for player in self.players:
            ids = [i for i in set(self.holders) | set(self.owners)
                   if player not in self.holders.get(i, ()) and player not in self.owners.get(i, ())]
            self.foreign[player] = re.compile("|".join(
                _id_pattern(i) for i in sorted(ids, key=lambda i: (-len(i), i)))) if ids else None

    def is_ours(self, player: Optional[str]) -> bool:
        """Whether the build under test wrote the files of this player (None: ``race.cfg`` and
        ``content.cfg``)."""
        return player in self.saves_of if player and PLAYER_ID_RE.match(player) \
            else self.race_is_ours

    # ----- rules -----

    def text(self, path: str, text: str, key: str, line: Optional[int] = None,
             typed_name: bool = False, on_flag: bool = False) -> None:
        """One value, whatever file and key it stood under."""
        place = self.places[path]
        # A sync program's own file names its icon or its program, which every PC has alike.
        paths = _HOME_PATH_RE if place.kind == KIND_SYNC and place.rules == KIND_UNKNOWN \
            else _PC_PATH_RE
        if paths.search(text):
            self.add(path, LEAK_PATH, "%s: a path of a PC" % key, line)
        if self.save_words and self.save_words.search(text):
            self.add(path, LEAK_SAVE_NAME, "%s: the name of a save" % key, line)
        if any(True for _ in self.machine.spans(text)):
            self.add(path, LEAK_NAME, "%s: an account or computer name" % key, line)
        if typed_name:
            if _GROUP_NUMBER_RE.sub("", text) in self.kerbals:
                self.add(path, LEAK_NAME, "%s: a kerbal's name" % key, line)
        elif not on_flag and self.kerbal_words and self.kerbal_words.search(text):
            self.add(path, LEAK_NAME, "%s: a kerbal's name" % key, line)
        foreign = self.foreign.get(place.player or "")
        if foreign and foreign.search(text):
            self.add(path, LEAK_RIVAL, "%s: the id of another player or of a flight of his" % key,
                     line)

    def loose(self, path: str, text: str) -> None:
        """A text of unknown make: its values, and money by its name."""
        for number, line in enumerate(text.splitlines(), start=1):
            m = _LOOSE_KEY_RE.match(line)
            key = m.group(1) if m else None
            if key and _MONEY_KEY_RE.search(key) and key not in DIFFICULTY.values:
                self.add(path, LEAK_MONEY, "%s is not shared" % self._key([key]), number)
            self.text(path, m.group(2).strip() if m else line, self._key([key]) if key else "text",
                      number, typed_name=key in _NAME_KEYS)

    def is_newer(self, path: str) -> bool:
        limits = _FORMAT_LIMITS.get(self.places[path].rules, {})
        return any(line.key is not None and line.where in limits and re.match(r"^\d{1,9}$", line.text)
                   and int(line.text) > limits[line.where] for line in self.cfgs.get(path, ()))

    def newer(self, path: str, player: Optional[str]) -> None:
        """A rival's file of a newer format is as it should be. One of the build under test means
        that this scan is behind it, and proves nothing."""
        ours = self.places[path].kind in EXCHANGE_KINDS and self.is_ours(player)
        self.note(self.errors if ours else self.unread, path, "a newer format than this scan reads")

    def cfg(self, path: str) -> None:
        place = self.places[path]
        player, allowed = place.player, ALLOWED_BY_KIND[place.rules]
        lines = self.cfgs.get(path, ())
        ours = self.is_ours(player)
        newer = self.is_newer(path)
        if place.rules == KIND_GHOST and not newer:
            newer = self.is_newer_binary(path, SNAPSHOT_FORMAT)
        if newer:
            self.newer(path, player)

        def unlisted(key: str, line: CfgLine) -> None:
            if newer:
                return
            if ours:
                self.add(path, LEAK_KEY, "%s is not shared" % key, line.number)
            else:
                self.note(self.unjudged, path, "%s is not known here" % key)

        for line in lines:
            # Where a file breaks off, half a name is not an unknown one.
            is_half = path in self.torn and line is lines[-1]
            last = "a comment" if line.comment else self._key(
                [line.key if line.key is not None else line.text])
            where = "/".join(filter(None, (self._key(line.parents), last)))
            if line.comment:
                if not (place.rules == KIND_STANDING and line is lines[-1]
                        and _PROOF_LINE_RE.match(line.text)) and not is_half:
                    unlisted(where, line)
                self.text(path, line.text, where, line.number)
                continue
            node: Optional[Allowed] = allowed
            for parent in line.parents:
                node = node.nodes.get(parent) if node else None
            # What is inside a node that is not shared went with the node's own finding, but
            # money keeps its own name.
            if line.key is None:
                if node is not None and line.text not in node.nodes and not is_half:
                    if _MONEY_KEY_RE.search(line.text) and not newer:
                        self.add(path, LEAK_MONEY, "%s is not shared" % where, line.number)
                    else:
                        unlisted(where, line)
            elif node is None or line.key not in node.values:
                if node is _MODULE and _DECAL_RE.match(line.key) \
                        or node is _ENGINE_SET and line.text in ("True", "False"):
                    pass
                elif _MONEY_KEY_RE.search(line.key):
                    if not newer:
                        self.add(path, LEAK_MONEY, "%s is not shared" % where, line.number)
                elif node is not None:
                    unlisted(where, line)
            if (line.parents, line.key) in NAMES_OTHERS and place.rules == KIND_STANDING and PLAYER_ID_RE.match(line.text):
                continue
            if line.key == "playerId" and line.text != player and not newer \
                    and not (is_half and (player or "").startswith(line.text)):
                self.add(path, LEAK_RIVAL, "%s: it says it is another player's" % where, line.number)
            self.text(path, line.text, where, line.number,
                      typed_name=bool(_TYPED_NAME_RE.search(line.where)),
                      # The text on a flag is public, and names the kerbal who planted it.
                      on_flag=line.parents[-2:] == ("FLAGS", "F")
                      and line.key in ("site", "placedBy", "plaque"))
        self.loose(path, self.torn.get(path, ""))

    def is_newer_binary(self, path: str, known: int) -> bool:
        data = self.files[path]
        if len(data) < 12 or data[:4] != resourceq.SNAPSHOT_MAGIC:
            return False
        version, generation = struct.unpack_from("<ii", data, 4)
        return version > known or generation > SCHEMA_GENERATION

    def trajectory(self, path: str) -> None:
        place = self.places[path]
        shared_id, ours = place.shared_id, self.is_ours(place.player)
        try:
            flight = read_trajectory(self.files[path])
        except ValueError as exc:
            self.problem(path, str(exc))
            try:
                flight = read_trajectory(self.files[path], header_only=True)
            except ValueError:
                self.loose(path, _loose_text(self.files[path]))
                return
        if not ours and (flight.layout > SHARED_LAYOUT or flight.generation > SCHEMA_GENERATION):
            self.newer(path, place.player)
            return
        if shared_id is None:
            self.flight(path, flight.recording_id)
        elif flight.recording_id != shared_id:
            self.add(path, LEAK_RECORDING, "it holds another flight than its name says")
        if flight.layout != SHARED_LAYOUT:
            self.add(path, LEAK_COUNTER, "layout %d is the save's own file, not a shared copy"
                     % flight.layout)
            return
        if flight.counter != 0:
            self.add(path, LEAK_COUNTER, "the save's write counter is not zero")
        for column in flight.money:
            self.add(path, LEAK_MONEY, "%s is not zero" % column)
        for kind, _note in flight.noted_events:
            what = "the note of a flight event of type %d" % kind
            if ours or kind <= LAST_EVENT_TYPE:
                self.add(path, LEAK_TEXT, what)
            else:
                self.note(self.unjudged, path, "%s is not known here" % what)
        for text in flight.strings:
            on_flag = text in flight.flag_strings
            self.text(path, text, "the text of a flag" if on_flag else "a text", on_flag=on_flag)

    def flight(self, path: str, shared_id: str) -> None:
        """A recording or mission by the id in its file's name."""
        player = self.places[path].player
        if not player or not shared_id:
            return
        others = (self.holders.get(shared_id, set()) | self.owners.get(shared_id, set())) - {player}
        if others and player not in self.owners.get(shared_id, ()):
            self.add(path, LEAK_RIVAL, "it is of %s" % ", ".join(sorted(others)))
        saves = self.saves_of.get(player, ())
        if any(shared_id in s.committed for s in saves):
            return
        if any(shared_id in s.flown_on for s in saves):
            self.note(self.unjudged, path, "of a mission that was committed and is flown on")
        elif any(shared_id in s.uncommitted for s in saves):
            self.add(path, LEAK_RECORDING, "it is not committed in the player's save")

    def _unknown(self, path: str) -> None:
        """A file that is none of a race, or what is left of one."""
        place = self.places[path]
        what = "what is left of a file that is none of a race" if place.kind == KIND_LEFTOVER \
            else "not a file of a race"
        if self.is_ours(place.player) or not (place.player and PLAYER_ID_RE.match(place.player)) \
                or _SAVE_FILE_RE.search(path):
            self.add(path, LEAK_FILE, what)
        else:
            self.note(self.unjudged, path, what)

    def run(self) -> FolderReport:
        counts: Dict[str, int] = {}
        for path, place in sorted(self.places.items()):
            counts[place.kind] = counts.get(place.kind, 0) + 1
            if place.kind == KIND_UNKNOWN or (
                    place.kind == KIND_LEFTOVER and place_of(path).rules == KIND_UNKNOWN):
                self._unknown(path)
            elif place.kind == KIND_SYNC and _SAVE_FILE_RE.search(path):
                self.add(path, LEAK_FILE, "a sync program's version of a file of the save")
            if place.rules == KIND_TRAJECTORY:
                self.trajectory(path)
            elif place.rules in ALLOWED_BY_KIND:
                self.cfg(path)
            else:
                self.loose(path, _loose_text(self.files[path]))
            if place.shared_id:
                self.flight(path, place.shared_id)
        has_standing = {p.player for p in self.places.values() if p.kind == KIND_STANDING}
        for player, saves in sorted(self.saves_of.items()):
            shared = max(s.shared for s in saves)
            if shared and player not in has_standing:
                self.errors.append("players/%s: a save says that %d standing(s) of it are shared, "
                                   "and the folder has none" % (player, shared))
        race = counts.get(KIND_RACE, 0) or self.players
        status = STATUS_VACUOUS if not race else STATUS_FAIL if self.findings \
            else STATUS_ERROR if self.errors else STATUS_PASS
        return FolderReport(status, tuple(self.findings) if race else (), tuple(self.errors),
                            counts, len(self.players),
                            sum(1 for p in self.players if p in self.saves_of),
                            tuple(self.unread), tuple(self.unjudged), dict(self.shown))


def scan_folder(files: Mapping[str, bytes], saves: Sequence[SaveFacts],
                machine_names: Sequence[str] = ()) -> FolderReport:
    """The scan over a shared folder held in memory: ``files`` maps each folder-relative path
    to its bytes, ``saves`` is what the lane's produced saves keep private, ``machine_names``
    the account and computer name of the PC that flew the lane."""
    return _Scan(files, saves, machine_names).run()
