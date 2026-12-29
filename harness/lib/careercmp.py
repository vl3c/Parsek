"""Pure career-state comparer behind the ``careerCompare`` verifier row.

What it turns into a verdict: the manual check "rewind the career to the start,
fast-forward back to the same date, compare the saves". A lane saves a
REFERENCE save at some UT (``SaveGame name=<ref>``), rewinds, fast-forwards back
to the same UT and saves one or more CANDIDATE saves. All of them land in the
produced save folder ``<instance>/saves/<runSave>/<name>.sfs``; ``run.py`` reads
the texts and hands them in, this module parses and diffs them.

Facets (each name is stable: it appears in every report line and in a spec's
``known`` list):

  - ``pools.funds`` / ``pools.science`` / ``pools.reputation``: SCENARIO
    ``Funding.funds``, ``ResearchAndDevelopment.sci``, ``Reputation.rep``, with
    small absolute tolerances.
  - ``techs``: ``ResearchAndDevelopment`` ``Tech`` nodes in state Available, id
    -> the set of purchased ``part`` names.
  - ``facilities``: ``ScenarioUpgradeableFacilities`` child name -> ``lvl``.
  - ``contracts``: ``ContractSystem`` CONTRACT / CONTRACT_FINISHED by guid,
    (type, state), compared only where a side is SETTLED (Active, Completed,
    Failed, Cancelled, DeadlineExpired, Declined). Offered / OfferExpired /
    Withdrawn / Generated contracts are stock's random regeneration: counted as
    info, never a mismatch.
  - ``milestones``: the ``ProgressTracking`` ``Progress`` tree flattened to paths
    (``Kerbin``, ``Kerbin/Orbit``, ``RecordsSpeed``). A path on one side only, or
    a reached / complete flag that differs, is a mismatch. A missing CELESTIAL
    BODY node gets its own line naming the body and how many sub-milestones went
    with it (PR #2900: a rewind dropped ``Kerbin`` and ``Mun``). Lowercase child
    nodes (``crew``, ``vessel``) are milestone data, not milestones.
  - ``milestones.ut``: the ``reached`` / ``completed*`` UTs of a path present on
    both sides, tolerance 1 s. Separate so a lane can list it as known on its own.
  - ``milestones.details``: a milestone's own crew and vessel record (``crew {
    crews }``, ``vessel { name flag }``) on a path present on both sides (todo
    REPLAY-MILESTONE-DETAILS-LOST: a replay blanked them).
  - ``kerbals``: ROSTER KERBAL by name: type, state, trait, ``experienceLevel``,
    ``experience``. Applicant and Unowned kerbals are stock's random applicant
    pool and offered-contract kerbals: counted as info, never compared.
  - ``kerbals.careerLog``: per kerbal, the CAREER_LOG entry lines in order and the
    CAREER_LOG / FLIGHT_LOG ``flight`` counters (todo
    REPLAY-CAREER-LOG-FLIGHT-COUNTER-RESET).
  - ``vessels``: FLIGHTSTATE VESSEL nodes, excluding Parsek ghost map vessels and
    type SpaceObject (asteroids and comets are random). A respawned vessel gets a
    fresh pid, so vessels are matched by (name, type) as a multiset; duplicates
    are paired by the best orbit / position match (deterministic). Per pair:
    ``sit``, crew aboard, part count, and position (lat / lon / alt when landed,
    splashed or prelaunch; else orbit REF / SMA / ECC / INC / LAN / LPE, never MNA
    or EPH, whose epoch differs by design).
  - ``ghostVessels``: the count of ghost map vessels saved in FLIGHTSTATE.
  - ``alarms``: ``AlarmClockScenario`` ALARMS / ALARM by id (owner ruling
    2026-12-29, a rewind keeps every alarm): type, title, description, whether it
    rang, its ``ut`` (tolerance 1 s) and the ship it points at, by the ship's NAME
    in that save, since a ship that returns after a rewind has a fresh pid.
    ``<none>`` = no ship, ``<missing>`` = a pid no vessel of the save has.

Three more facets are compared only for a lane that asks for them (``also = [..]``
in the block): a rewind and replay with no supply route in it never touches them,
and what a vessel burned or generated between two saves is no fault.

  - ``vessels.resources``: per vessel pair, the sum of each RESOURCE over the parts.
    ElectricCharge and IntakeAir come and go on their own and are left out, as in
    the route code.
  - ``vessels.storedParts``: per vessel pair, how many of each part (name and
    variant) its ModuleInventoryPart containers hold, whatever the slot.
  - ``routes``: the supply routes of ParsekScenario by id: in use or put aside by a
    rewind (dormant), ``status``, ``completedCycles``, ``skippedCycles``.

Report lines are ASCII and greppable: ``<facet> <key>: ref=<x> cand=<y>``.

Side-effect-free, stdlib only: no KSP, no filesystem.
"""

from __future__ import annotations

import copy
import itertools
import math
from dataclasses import dataclass, field
from typing import Any, Dict, List, Optional, Sequence, Tuple

import saveparse

# ---------------------------------------------------------------------------
# Facet names (stable; used in report lines, compared counts and `known`).
# ---------------------------------------------------------------------------

FACET_FUNDS = "pools.funds"
FACET_SCIENCE = "pools.science"
FACET_REPUTATION = "pools.reputation"
FACET_TECHS = "techs"
FACET_FACILITIES = "facilities"
FACET_CONTRACTS = "contracts"
FACET_MILESTONES = "milestones"
FACET_MILESTONES_UT = "milestones.ut"
FACET_MILESTONES_DETAILS = "milestones.details"
FACET_KERBALS = "kerbals"
FACET_CAREER_LOG = "kerbals.careerLog"
FACET_VESSELS = "vessels"
FACET_GHOST_VESSELS = "ghostVessels"
FACET_ALARMS = "alarms"
FACET_VESSEL_RESOURCES = "vessels.resources"
FACET_VESSEL_STORED_PARTS = "vessels.storedParts"
FACET_ROUTES = "routes"

FACETS: Tuple[str, ...] = (
    FACET_FUNDS, FACET_SCIENCE, FACET_REPUTATION, FACET_TECHS, FACET_FACILITIES,
    FACET_CONTRACTS, FACET_MILESTONES, FACET_MILESTONES_UT, FACET_MILESTONES_DETAILS,
    FACET_KERBALS,
    FACET_CAREER_LOG, FACET_VESSELS, FACET_GHOST_VESSELS, FACET_ALARMS,
)

# Compared only when the block names them in ``also``.
OPT_IN_FACETS: Tuple[str, ...] = (
    FACET_VESSEL_RESOURCES, FACET_VESSEL_STORED_PARTS, FACET_ROUTES,
)
ALL_FACETS: Tuple[str, ...] = FACETS + OPT_IN_FACETS

# Drains and refills on its own (VesselSnapshotOps.ExtractStoredPartResourceManifest).
UNCOMPARED_RESOURCES: Tuple[str, ...] = ("ElectricCharge", "IntakeAir")
INVENTORY_MODULE = "ModuleInventoryPart"
ROUTE_FIELDS: Tuple[str, ...] = ("status", "completedCycles", "skippedCycles")

# Tolerances. Keys are overridable from the spec (`tolerances`); the vessel keys
# are not facets but sub-measures of the `vessels` facet.
TOL_VESSEL_SMA_REL = "vessels.smaRel"
TOL_VESSEL_ECC = "vessels.ecc"
TOL_VESSEL_ANGLE = "vessels.angleDeg"
TOL_VESSEL_LATLON = "vessels.latLonDeg"
TOL_VESSEL_ALT = "vessels.altM"
TOL_KERBAL_EXPERIENCE = "kerbals.experience"
TOL_FACILITY_LEVEL = "facilities"

DEFAULT_TOLERANCES: Dict[str, float] = {
    FACET_FUNDS: 1.0,
    FACET_SCIENCE: 0.01,
    FACET_REPUTATION: 0.01,
    FACET_MILESTONES_UT: 1.0,
    FACET_ALARMS: 1.0,
    TOL_KERBAL_EXPERIENCE: 0.01,
    TOL_FACILITY_LEVEL: 1e-6,
    TOL_VESSEL_SMA_REL: 1e-3,
    TOL_VESSEL_ECC: 1e-3,
    TOL_VESSEL_ANGLE: 0.1,
    TOL_VESSEL_LATLON: 0.01,
    TOL_VESSEL_ALT: 5.0,
    FACET_VESSEL_RESOURCES: 0.1,
}

SCENARIO_FUNDING = "Funding"
SCENARIO_RND = "ResearchAndDevelopment"
SCENARIO_REPUTATION = "Reputation"
SCENARIO_FACILITIES = "ScenarioUpgradeableFacilities"
SCENARIO_CONTRACTS = "ContractSystem"
SCENARIO_PROGRESS = "ProgressTracking"
SCENARIO_ALARMS = "AlarmClockScenario"
SCENARIO_PARSEK = "ParsekScenario"

# Contract states a player or the game SETTLED; every other state is stock's
# random offer churn.
SETTLED_CONTRACT_STATES: Tuple[str, ...] = (
    "Active", "Completed", "Failed", "Cancelled", "DeadlineExpired", "Declined",
)

# ProtoCrewMember.KerbalType values stock regenerates at random (the applicant
# pool, the kerbals of an offered rescue / tourism contract).
RANDOM_KERBAL_TYPES: Tuple[str, ...] = ("Applicant", "Unowned")

KERBAL_FIELDS: Tuple[str, ...] = ("type", "state", "trait", "experienceLevel")
KERBAL_FLOAT_FIELDS: Tuple[str, ...] = ("experience",)

ALARM_FIELDS: Tuple[str, ...] = ("type", "title", "description", "triggered")

MILESTONE_UT_KEYS: Tuple[str, ...] = (
    "reached", "completed", "completedManned", "completedUnmanned",
)

# Stock body names, so a body node that carries only `reached` (no sub-milestone
# yet) still reads as a body. A node with milestone children reads as a body too,
# which covers planet packs.
STOCK_BODIES: Tuple[str, ...] = (
    "Sun", "Kerbin", "Mun", "Minmus", "Moho", "Eve", "Gilly", "Duna", "Ike",
    "Dres", "Jool", "Laythe", "Vall", "Tylo", "Bop", "Pol", "Eeloo",
)

SURFACE_SITUATIONS: Tuple[str, ...] = ("LANDED", "SPLASHED", "PRELAUNCH")
SPACE_OBJECT_TYPE = "SpaceObject"

# Degenerate-orbit thresholds: below these LAN (inc ~0 or ~180) and LPE (ecc ~0)
# are undefined, so comparing them reds on noise.
INC_DEGENERATE_DEG = 0.1
ECC_DEGENERATE = 1e-3

# Exhaustive pairing above this group size would cost P(n, k) permutations.
PAIRING_EXHAUSTIVE_MAX = 7

STATUS_REPORT = saveparse.STATUS_REPORT
STATUS_PASS = saveparse.STATUS_PASS
STATUS_FAIL = saveparse.STATUS_FAIL
STATUS_SKIPPED = saveparse.STATUS_SKIPPED


# ---------------------------------------------------------------------------
# Small helpers.
# ---------------------------------------------------------------------------


def _float(raw: Optional[str]) -> Optional[float]:
    if raw is None:
        return None
    try:
        v = float(raw.strip())
    except ValueError:
        return None
    return v if math.isfinite(v) else None


def _fmt(v: Any) -> str:
    if v is None:
        return "missing"
    if isinstance(v, bool):
        return "yes" if v else "no"
    if isinstance(v, float):
        s = "%.6f" % v
        s = s.rstrip("0").rstrip(".")
        return s if s not in ("", "-0") else "0"
    return str(v)


def _line(facet: str, key: str, ref: Any, cand: Any, note: str = "") -> str:
    head = "%s %s" % (facet, key) if key else facet
    tail = (" (%s)" % note) if note else ""
    return "%s: ref=%s cand=%s%s" % (head, _fmt(ref), _fmt(cand), tail)


def _angle_diff(a: float, b: float) -> float:
    d = abs(a - b) % 360.0
    return min(d, 360.0 - d)


def _game(root: saveparse.SfsNode) -> saveparse.SfsNode:
    game = root.first("GAME")
    return game if game is not None else root


def _scenario(game: saveparse.SfsNode, name: str) -> Optional[saveparse.SfsNode]:
    for node in game.nodes_named("SCENARIO"):
        if node.value("name") == name:
            return node
    return None


# ---------------------------------------------------------------------------
# Extraction.
# ---------------------------------------------------------------------------


@dataclass
class Milestone:
    path: str
    body: bool
    uts: Dict[str, Optional[float]]
    # The milestone's own record of who and what: `crew { crews = ... }` and
    # `vessel { name flag }` (stock ProgressNode save). Empty when absent.
    details: Dict[str, str] = field(default_factory=dict)

    @property
    def reached(self) -> bool:
        return bool(self.uts)

    @property
    def complete(self) -> bool:
        return any(k.startswith("completed") for k in self.uts)


@dataclass
class Kerbal:
    name: str
    fields: Dict[str, Optional[str]]
    floats: Dict[str, Optional[float]]
    career_flight: Optional[str]
    career_entries: Tuple[str, ...]
    has_career_log: bool
    flight_flight: Optional[str]
    flight_entries: Tuple[str, ...]
    has_flight_log: bool


@dataclass
class Vessel:
    index: int
    name: str
    vtype: str
    sit: str
    pid: str
    crew: Tuple[str, ...]
    parts: int
    lat: Optional[float]
    lon: Optional[float]
    alt: Optional[float]
    orbit: Dict[str, Optional[float]]
    resources: Dict[str, float] = field(default_factory=dict)
    stored_parts: Dict[str, int] = field(default_factory=dict)

    @property
    def on_surface(self) -> bool:
        return self.sit in SURFACE_SITUATIONS


@dataclass
class CareerState:
    """Everything the comparer reads from one save. ``None`` on a scenario field
    means the scenario is absent from the save (sandbox, or a stripped save)."""

    ut: Optional[float] = None
    funds: Optional[float] = None
    has_funding: bool = False
    science: Optional[float] = None
    has_rnd: bool = False
    reputation: Optional[float] = None
    has_reputation: bool = False
    techs: Dict[str, Tuple[str, ...]] = field(default_factory=dict)
    has_facilities: bool = False
    facilities: Dict[str, Optional[float]] = field(default_factory=dict)
    has_contracts: bool = False
    contracts: Dict[str, Tuple[str, str]] = field(default_factory=dict)
    unsettled_contracts: Dict[str, int] = field(default_factory=dict)
    has_progress: bool = False
    milestones: Dict[str, Milestone] = field(default_factory=dict)
    has_roster: bool = False
    kerbals: Dict[str, Kerbal] = field(default_factory=dict)
    random_kerbals: Dict[str, int] = field(default_factory=dict)
    has_flightstate: bool = False
    vessels: List[Vessel] = field(default_factory=list)
    ghost_vessels: int = 0
    space_objects: int = 0
    has_alarms: bool = False
    # Alarm id -> (fields, ut).
    alarms: Dict[str, Tuple[Dict[str, str], Optional[float]]] = field(default_factory=dict)
    has_parsek: bool = False
    routes: Dict[str, Dict[str, str]] = field(default_factory=dict)


def _flatten_progress(node: saveparse.SfsNode, prefix: str,
                      out: Dict[str, Milestone]) -> None:
    for child in node.nodes:
        name = child.name
        if not name or not name[0].isupper():
            continue  # `crew`, `vessel`: milestone data, not a milestone
        path = "%s/%s" % (prefix, name) if prefix else name
        uts: Dict[str, Optional[float]] = {}
        for key in MILESTONE_UT_KEYS:
            raw = child.value(key)
            if raw is not None:
                uts[key] = _float(raw)
        has_sub = any(n.name and n.name[0].isupper() for n in child.nodes)
        body = (not prefix) and (name in STOCK_BODIES or has_sub)
        details: Dict[str, str] = {}
        for sub in child.nodes:
            if sub.name == "crew":
                details["crew"] = (sub.value("crews") or "").strip()
            elif sub.name == "vessel":
                details["vessel.name"] = (sub.value("name") or "").strip()
                details["vessel.flag"] = (sub.value("flag") or "").strip()
        out[path] = Milestone(path=path, body=body, uts=uts, details=details)
        _flatten_progress(child, path, out)


def _parse_kerbal(node: saveparse.SfsNode) -> Kerbal:
    career = node.first("CAREER_LOG")
    flight = node.first("FLIGHT_LOG")

    def entries(log: Optional[saveparse.SfsNode]) -> Tuple[str, ...]:
        if log is None:
            return ()
        return tuple("%s = %s" % (k, v) for k, v in log.values if k != "flight")

    return Kerbal(
        name=node.value("name") or "",
        fields={f: node.value(f) for f in KERBAL_FIELDS},
        floats={f: _float(node.value(f)) for f in KERBAL_FLOAT_FIELDS
                if node.value(f) is not None},
        career_flight=career.value("flight") if career is not None else None,
        career_entries=entries(career),
        has_career_log=career is not None,
        flight_flight=flight.value("flight") if flight is not None else None,
        flight_entries=entries(flight),
        has_flight_log=flight is not None,
    )


def _count_stored_parts(part: saveparse.SfsNode, into: Dict[str, int]) -> None:
    for module in part.nodes_named("MODULE"):
        stored = module.first("STOREDPARTS")
        if module.value("name") != INVENTORY_MODULE or stored is None:
            continue
        for item in stored.nodes_named("STOREDPART"):
            name = item.value("partName") or "(blank)"
            if item.value("variantName"):
                name += "/" + item.value("variantName")
            quantity = _float(item.value("quantity"))
            into[name] = into.get(name, 0) + (1 if quantity is None else int(quantity))


def _parse_routes(scenario: saveparse.SfsNode) -> Dict[str, Dict[str, str]]:
    routes: Dict[str, Dict[str, str]] = {}
    for parent, held in (("ROUTES", "in use"), ("DORMANT_ROUTES", "dormant")):
        node = scenario.first(parent)
        for route in node.nodes_named("ROUTE") if node is not None else []:
            entry = {k: route.value(k) or "" for k in ROUTE_FIELDS}
            entry["held"] = held
            routes[route.value("id") or "(blank)"] = entry
    return routes


def _parse_vessel(index: int, node: saveparse.SfsNode) -> Vessel:
    crew: List[str] = []
    resources: Dict[str, float] = {}
    stored_parts: Dict[str, int] = {}
    parts = node.nodes_named("PART")
    for part in parts:
        crew.extend(v for v in part.values_named("crew") if v)
        for res in part.nodes_named("RESOURCE"):
            name, amount = res.value("name") or "", _float(res.value("amount"))
            if name and name not in UNCOMPARED_RESOURCES and amount is not None:
                resources[name] = resources.get(name, 0.0) + amount
        _count_stored_parts(part, stored_parts)
    orbit_node = node.first("ORBIT")
    orbit: Dict[str, Optional[float]] = {}
    if orbit_node is not None:
        for key in ("REF", "SMA", "ECC", "INC", "LAN", "LPE"):
            orbit[key] = _float(orbit_node.value(key))
    return Vessel(
        index=index, name=node.value("name") or "", vtype=node.value("type") or "",
        sit=node.value("sit") or "", pid=node.value("persistentId") or "",
        crew=tuple(sorted(crew)), parts=len(parts),
        lat=_float(node.value("lat")), lon=_float(node.value("lon")),
        alt=_float(node.value("alt")), orbit=orbit,
        resources=resources, stored_parts=stored_parts)


def extract_career(root: saveparse.SfsNode) -> CareerState:
    """Read every compared facet out of a parsed save (``parse_sfs(...).root``)."""
    game = _game(root)
    st = CareerState()

    fs = game.first("FLIGHTSTATE")
    if fs is not None:
        st.has_flightstate = True
        st.ut = _float(fs.value("UT"))
        idx = 0
        for vnode in fs.nodes_named("VESSEL"):
            if saveparse._is_ghost_map_vessel(vnode):
                st.ghost_vessels += 1
                continue
            if (vnode.value("type") or "") == SPACE_OBJECT_TYPE:
                st.space_objects += 1
                continue
            st.vessels.append(_parse_vessel(idx, vnode))
            idx += 1

    funding = _scenario(game, SCENARIO_FUNDING)
    if funding is not None:
        st.has_funding = True
        st.funds = _float(funding.value("funds"))
    rnd = _scenario(game, SCENARIO_RND)
    if rnd is not None:
        st.has_rnd = True
        st.science = _float(rnd.value("sci"))
        for tech in rnd.nodes_named("Tech"):
            if (tech.value("state") or "") != "Available":
                continue
            st.techs[tech.value("id") or ""] = tuple(sorted(tech.values_named("part")))
    rep = _scenario(game, SCENARIO_REPUTATION)
    if rep is not None:
        st.has_reputation = True
        st.reputation = _float(rep.value("rep"))

    fac = _scenario(game, SCENARIO_FACILITIES)
    if fac is not None:
        st.has_facilities = True
        for child in fac.nodes:
            st.facilities[child.name] = _float(child.value("lvl"))

    cs = _scenario(game, SCENARIO_CONTRACTS)
    if cs is not None:
        st.has_contracts = True
        holders = [cs] + cs.nodes_named("CONTRACTS")
        for holder in holders:
            for cnode in holder.nodes:
                if cnode.name not in ("CONTRACT", "CONTRACT_FINISHED"):
                    continue
                state = cnode.value("state") or ""
                if state in SETTLED_CONTRACT_STATES:
                    st.contracts[cnode.value("guid") or ""] = (
                        cnode.value("type") or "", state)
                else:
                    key = state or "(blank)"
                    st.unsettled_contracts[key] = st.unsettled_contracts.get(key, 0) + 1

    prog = _scenario(game, SCENARIO_PROGRESS)
    if prog is not None:
        st.has_progress = True
        tree = prog.first("Progress")
        if tree is not None:
            _flatten_progress(tree, "", st.milestones)

    parsek = _scenario(game, SCENARIO_PARSEK)
    if parsek is not None:
        st.has_parsek = True
        st.routes = _parse_routes(parsek)

    roster = game.first("ROSTER")
    if roster is not None:
        st.has_roster = True
        for knode in roster.nodes_named("KERBAL"):
            ktype = knode.value("type") or ""
            if ktype in RANDOM_KERBAL_TYPES:
                st.random_kerbals[ktype] = st.random_kerbals.get(ktype, 0) + 1
                continue
            k = _parse_kerbal(knode)
            st.kerbals[k.name] = k

    clock = _scenario(game, SCENARIO_ALARMS)
    if clock is not None:
        st.has_alarms = True
        ships = {v.value("persistentId"): v.value("name") or ""
                 for v in (fs.nodes_named("VESSEL") if fs is not None else [])}
        for holder in clock.nodes_named("ALARMS"):
            for anode in holder.nodes_named("ALARM"):
                pid = anode.value("vesselId") or "0"
                fields = {k: anode.value(k) or "" for k in ALARM_FIELDS}
                fields["ship"] = "<none>" if pid == "0" else ships.get(pid, "<missing>")
                st.alarms[anode.value("id") or ""] = (fields, _float(anode.value("ut")))
    return st


# ---------------------------------------------------------------------------
# Comparison.
# ---------------------------------------------------------------------------


@dataclass
class CareerComparison:
    """The diff of one reference / candidate pair. ``mismatches`` maps every facet
    to its lines (empty list = compared and equal); ``compared`` counts the items
    each facet looked at; ``skipped`` names facets whose source was absent on BOTH
    sides; ``parse_errors`` is non-empty when either text was not a well-formed
    ConfigNode file (the facets are then best-effort and must not be trusted)."""

    mismatches: Dict[str, List[str]] = field(default_factory=dict)
    info: List[str] = field(default_factory=list)
    compared: Dict[str, int] = field(default_factory=dict)
    skipped: List[str] = field(default_factory=list)
    parse_errors: List[str] = field(default_factory=list)
    ref_ut: Optional[float] = None
    cand_ut: Optional[float] = None

    def all_mismatches(self) -> List[str]:
        return [m for f in ALL_FACETS for m in self.mismatches.get(f, [])]

    def mismatch_count(self) -> int:
        return sum(len(v) for v in self.mismatches.values())


def _presence(cmp: CareerComparison, facets: Sequence[str], ref_has: bool,
              cand_has: bool, what: str) -> bool:
    """Handle a scenario that may be absent. True when both sides carry it and
    the caller should compare; False when skipped (both absent, recorded) or one
    side only (one mismatch line per facet)."""
    if ref_has and cand_has:
        return True
    if not ref_has and not cand_has:
        for f in facets:
            cmp.skipped.append(f)
            cmp.info.append("%s skipped: %s absent on both sides" % (f, what))
        return False
    for f in facets:
        cmp.mismatches[f].append(_line(f, what, "present" if ref_has else None,
                                       "present" if cand_has else None))
        cmp.compared[f] = cmp.compared.get(f, 0) + 1
    return False


def _cmp_pool(cmp: CareerComparison, facet: str, key: str, ref: Optional[float],
              cand: Optional[float], tol: float) -> None:
    cmp.compared[facet] = 1
    if ref is None or cand is None:
        if ref is not None or cand is not None:
            cmp.mismatches[facet].append(_line(facet, key, ref, cand))
        return
    if abs(ref - cand) > tol:
        cmp.mismatches[facet].append(_line(
            facet, key, ref, cand, "diff=%s tol=%s" % (_fmt(cand - ref), _fmt(tol))))


def _cmp_techs(cmp: CareerComparison, ref: CareerState, cand: CareerState) -> None:
    out = cmp.mismatches[FACET_TECHS]
    ids = sorted(set(ref.techs) | set(cand.techs))
    cmp.compared[FACET_TECHS] = len(ids)
    for tid in ids:
        r, c = ref.techs.get(tid), cand.techs.get(tid)
        if r is None or c is None:
            out.append(_line(FACET_TECHS, tid, "Available" if r is not None else None,
                             "Available" if c is not None else None))
            continue
        if r != c:
            only_r = sorted(set(r) - set(c))
            only_c = sorted(set(c) - set(r))
            out.append("%s %s.parts: ref=+%s cand=+%s" % (FACET_TECHS, tid, only_r, only_c))


def _cmp_facilities(cmp: CareerComparison, ref: CareerState, cand: CareerState,
                    tol: float) -> None:
    out = cmp.mismatches[FACET_FACILITIES]
    names = sorted(set(ref.facilities) | set(cand.facilities))
    cmp.compared[FACET_FACILITIES] = len(names)
    for name in names:
        in_r, in_c = name in ref.facilities, name in cand.facilities
        r, c = ref.facilities.get(name), cand.facilities.get(name)
        if not (in_r and in_c):
            out.append(_line(FACET_FACILITIES, name, r if in_r else None,
                             c if in_c else None))
        elif r is None or c is None or abs(r - c) > tol:
            out.append(_line(FACET_FACILITIES, name + ".lvl", r, c))


def _cmp_contracts(cmp: CareerComparison, ref: CareerState, cand: CareerState) -> None:
    out = cmp.mismatches[FACET_CONTRACTS]
    guids = sorted(set(ref.contracts) | set(cand.contracts))
    cmp.compared[FACET_CONTRACTS] = len(guids)
    for guid in guids:
        r, c = ref.contracts.get(guid), cand.contracts.get(guid)
        if r == c:
            continue
        rs = "%s/%s" % r if r else None
        cs = "%s/%s" % c if c else None
        out.append(_line(FACET_CONTRACTS, guid, rs, cs))
    cmp.info.append("contracts unsettled (random offers, not compared): ref=%s cand=%s"
                    % (dict(sorted(ref.unsettled_contracts.items())),
                       dict(sorted(cand.unsettled_contracts.items()))))


def _cmp_milestones(cmp: CareerComparison, ref: CareerState, cand: CareerState,
                    tol: float) -> None:
    out = cmp.mismatches[FACET_MILESTONES]
    out_ut = cmp.mismatches[FACET_MILESTONES_UT]
    paths = sorted(set(ref.milestones) | set(cand.milestones))
    cmp.compared[FACET_MILESTONES] = len(paths)
    ut_compared = 0
    for path in paths:
        r, c = ref.milestones.get(path), cand.milestones.get(path)
        if r is None or c is None:
            side = ref.milestones if r is None else cand.milestones
            parent = path.rsplit("/", 1)[0] if "/" in path else None
            if parent is not None and parent not in side:
                continue  # counted under the missing ancestor's line
            present = c if r is None else r
            subs = sum(1 for p in paths if p.startswith(path + "/"))
            notes = []
            if present.body:
                notes.append("body node")
            if subs:
                notes.append("%d sub-milestone(s)" % subs)
            out.append(_line(FACET_MILESTONES, path,
                             None if r is None else "present",
                             None if c is None else "present", "; ".join(notes)))
            continue
        flag_diff = False
        if r.reached != c.reached:
            out.append(_line(FACET_MILESTONES, path + ".reached", r.reached, c.reached))
            flag_diff = True
        if r.complete != c.complete:
            out.append(_line(FACET_MILESTONES, path + ".complete", r.complete, c.complete))
            flag_diff = True
        for key in MILESTONE_UT_KEYS:
            in_r, in_c = key in r.uts, key in c.uts
            if in_r and in_c:
                ut_compared += 1
                rv, cv = r.uts[key], c.uts[key]
                if rv is None or cv is None or abs(rv - cv) > tol:
                    out_ut.append(_line(FACET_MILESTONES_UT, "%s.%s" % (path, key), rv, cv))
            elif (in_r or in_c) and not flag_diff:
                out.append(_line(FACET_MILESTONES, "%s.%s" % (path, key),
                                 r.uts.get(key) if in_r else None,
                                 c.uts.get(key) if in_c else None))
    cmp.compared[FACET_MILESTONES_UT] = ut_compared
    out_det = cmp.mismatches[FACET_MILESTONES_DETAILS]
    det_compared = 0
    for path in paths:
        r, c = ref.milestones.get(path), cand.milestones.get(path)
        if r is None or c is None:
            continue
        for key in sorted(set(r.details) | set(c.details)):
            det_compared += 1
            rv, cv = r.details.get(key), c.details.get(key)
            if rv != cv:
                out_det.append(_line(FACET_MILESTONES_DETAILS, "%s.%s" % (path, key), rv, cv))
    cmp.compared[FACET_MILESTONES_DETAILS] = det_compared
    ref_bodies = sorted(m.path for m in ref.milestones.values() if m.body)
    cand_bodies = sorted(m.path for m in cand.milestones.values() if m.body)
    cmp.info.append("milestones body nodes: ref=%s cand=%s" % (ref_bodies, cand_bodies))


def _cmp_log(out: List[str], who: str, log: str, r_has: bool, c_has: bool,
             r_flight: Optional[str], c_flight: Optional[str],
             r_entries: Tuple[str, ...], c_entries: Tuple[str, ...]) -> None:
    if r_has != c_has:
        out.append(_line(FACET_CAREER_LOG, "%s/%s" % (who, log),
                         "present" if r_has else None, "present" if c_has else None))
        return
    if r_flight != c_flight:
        out.append(_line(FACET_CAREER_LOG, "%s/%s.flight" % (who, log), r_flight, c_flight))
    if r_entries != c_entries:
        first = next((i for i in range(max(len(r_entries), len(c_entries)))
                      if i >= len(r_entries) or i >= len(c_entries)
                      or r_entries[i] != c_entries[i]), 0)
        out.append("%s %s/%s.entries: ref=%d cand=%d (first difference at #%d: "
                   "ref=%s cand=%s)"
                   % (FACET_CAREER_LOG, who, log, len(r_entries), len(c_entries), first,
                      r_entries[first] if first < len(r_entries) else "-",
                      c_entries[first] if first < len(c_entries) else "-"))


def _cmp_kerbals(cmp: CareerComparison, ref: CareerState, cand: CareerState,
                 tol: float) -> None:
    out = cmp.mismatches[FACET_KERBALS]
    out_log = cmp.mismatches[FACET_CAREER_LOG]
    names = sorted(set(ref.kerbals) | set(cand.kerbals))
    cmp.compared[FACET_KERBALS] = len(names)
    logs = 0
    for name in names:
        r, c = ref.kerbals.get(name), cand.kerbals.get(name)
        if r is None or c is None:
            out.append(_line(FACET_KERBALS, name, "present" if r else None,
                             "present" if c else None))
            continue
        for f in KERBAL_FIELDS:
            if r.fields.get(f) != c.fields.get(f):
                out.append(_line(FACET_KERBALS, "%s.%s" % (name, f),
                                 r.fields.get(f), c.fields.get(f)))
        for f in KERBAL_FLOAT_FIELDS:
            rv, cv = r.floats.get(f), c.floats.get(f)
            if (f in r.floats) != (f in c.floats) or (
                    rv is not None and cv is not None and abs(rv - cv) > tol):
                out.append(_line(FACET_KERBALS, "%s.%s" % (name, f), rv, cv))
        logs += 1
        _cmp_log(out_log, name, "CAREER_LOG", r.has_career_log, c.has_career_log,
                 r.career_flight, c.career_flight, r.career_entries, c.career_entries)
        _cmp_log(out_log, name, "FLIGHT_LOG", r.has_flight_log, c.has_flight_log,
                 r.flight_flight, c.flight_flight, r.flight_entries, c.flight_entries)
    cmp.compared[FACET_CAREER_LOG] = logs
    cmp.info.append("kerbals random pool (not compared): ref=%s cand=%s"
                    % (dict(sorted(ref.random_kerbals.items())),
                       dict(sorted(cand.random_kerbals.items()))))


def _pair_cost(a: Vessel, b: Vessel) -> float:
    cost = 0.0
    if a.sit != b.sit:
        cost += 1000.0
    if a.on_surface and b.on_surface:
        if None not in (a.lat, b.lat, a.lon, b.lon):
            cost += abs(a.lat - b.lat) + _angle_diff(a.lon, b.lon)
        if a.alt is not None and b.alt is not None:
            cost += abs(a.alt - b.alt) / 1000.0
        return cost
    oa, ob = a.orbit, b.orbit
    if oa.get("REF") != ob.get("REF"):
        cost += 100.0
    sa, sb = oa.get("SMA"), ob.get("SMA")
    if sa and sb and (sa > 0) == (sb > 0):
        cost += 10.0 * abs(math.log(abs(sa) / abs(sb)))
    elif sa != sb:
        cost += 50.0
    for key, scale in (("ECC", 10.0), ("INC", 0.1), ("LAN", 0.01), ("LPE", 0.01)):
        va, vb = oa.get(key), ob.get(key)
        if va is None or vb is None:
            continue
        d = _angle_diff(va, vb) if key in ("LAN", "LPE") else abs(va - vb)
        cost += scale * d
    return cost


def pair_vessels(refs: Sequence[Vessel], cands: Sequence[Vessel]
                 ) -> List[Tuple[Vessel, Vessel]]:
    """Pair two same-(name, type) groups by the lowest total match cost. Exhaustive
    for small groups, greedy above PAIRING_EXHAUSTIVE_MAX; ties break on file
    order, so the result is deterministic."""
    if not refs or not cands:
        return []
    swap = len(refs) > len(cands)
    small, large = (cands, refs) if swap else (refs, cands)
    pairs: List[Tuple[int, int]]
    if len(large) <= PAIRING_EXHAUSTIVE_MAX:
        best = None
        best_cost = None
        for perm in itertools.permutations(range(len(large)), len(small)):
            cost = sum(_pair_cost(small[i], large[j]) for i, j in enumerate(perm))
            if best_cost is None or cost < best_cost - 1e-12:
                best, best_cost = perm, cost
        pairs = list(enumerate(best or ()))
    else:
        cells = sorted((_pair_cost(s, l), i, j) for i, s in enumerate(small)
                       for j, l in enumerate(large))
        used_i, used_j = set(), set()
        pairs = []
        for _, i, j in cells:
            if i in used_i or j in used_j:
                continue
            used_i.add(i)
            used_j.add(j)
            pairs.append((i, j))
        pairs.sort()
    out = []
    for i, j in pairs:
        a, b = small[i], large[j]
        out.append((b, a) if swap else (a, b))
    out.sort(key=lambda p: p[0].index)
    return out


def _cmp_vessel_pair(out: List[str], label: str, r: Vessel, c: Vessel,
                     tol: Dict[str, float]) -> None:
    def add(key, rv, cv, note=""):
        out.append(_line(FACET_VESSELS, "%s.%s" % (label, key), rv, cv, note))

    if r.sit != c.sit:
        add("sit", r.sit, c.sit)
    if r.crew != c.crew:
        add("crew", list(r.crew), list(c.crew))
    if r.parts != c.parts:
        add("parts", r.parts, c.parts)
    if r.sit != c.sit:
        return  # positions in different frames say nothing more
    if r.on_surface:
        for key, rv, cv, t in (("lat", r.lat, c.lat, tol[TOL_VESSEL_LATLON]),
                               ("alt", r.alt, c.alt, tol[TOL_VESSEL_ALT])):
            if rv is None or cv is None or abs(rv - cv) > t:
                add(key, rv, cv)
        if r.lon is None or c.lon is None or _angle_diff(r.lon, c.lon) > tol[TOL_VESSEL_LATLON]:
            add("lon", r.lon, c.lon)
        return
    ro, co = r.orbit, c.orbit
    if not ro or not co:
        if bool(ro) != bool(co):
            add("ORBIT", "present" if ro else None, "present" if co else None)
        return
    if ro.get("REF") != co.get("REF"):
        add("REF", ro.get("REF"), co.get("REF"))
        return
    rs, cs = ro.get("SMA"), co.get("SMA")
    if rs is None or cs is None or abs(rs - cs) > tol[TOL_VESSEL_SMA_REL] * max(abs(rs), 1e-9):
        add("SMA", rs, cs)
    re_, ce = ro.get("ECC"), co.get("ECC")
    if re_ is None or ce is None or abs(re_ - ce) > tol[TOL_VESSEL_ECC]:
        add("ECC", re_, ce)
    ri, ci = ro.get("INC"), co.get("INC")
    if ri is None or ci is None or abs(ri - ci) > tol[TOL_VESSEL_ANGLE]:
        add("INC", ri, ci)
    angle = tol[TOL_VESSEL_ANGLE]

    def degenerate_inc(v):
        return v is None or v < INC_DEGENERATE_DEG or v > 180.0 - INC_DEGENERATE_DEG

    def degenerate_ecc(v):
        return v is None or v < ECC_DEGENERATE

    inc_flat = degenerate_inc(ri) or degenerate_inc(ci)
    ecc_round = degenerate_ecc(re_) or degenerate_ecc(ce)
    if not inc_flat:
        rl, cl = ro.get("LAN"), co.get("LAN")
        if rl is None or cl is None or _angle_diff(rl, cl) > angle:
            add("LAN", rl, cl)
    if not inc_flat and not ecc_round:
        rp, cp = ro.get("LPE"), co.get("LPE")
        if rp is None or cp is None or _angle_diff(rp, cp) > angle:
            add("LPE", rp, cp)


def _cmp_vessel_cargo(cmp: CareerComparison, label: str, r: Vessel, c: Vessel,
                      tol: Dict[str, float]) -> None:
    """The opt-in cargo facets of one vessel pair (only those being compared)."""
    if FACET_VESSEL_RESOURCES in cmp.mismatches:
        for name in sorted(set(r.resources) | set(c.resources)):
            rv, cv = r.resources.get(name), c.resources.get(name)
            cmp.compared[FACET_VESSEL_RESOURCES] += 1
            if abs((rv or 0.0) - (cv or 0.0)) > tol[FACET_VESSEL_RESOURCES]:
                cmp.mismatches[FACET_VESSEL_RESOURCES].append(_line(
                    FACET_VESSEL_RESOURCES, "%s.%s" % (label, name), rv, cv))
    if FACET_VESSEL_STORED_PARTS in cmp.mismatches:
        for name in sorted(set(r.stored_parts) | set(c.stored_parts)):
            rn, cn = r.stored_parts.get(name, 0), c.stored_parts.get(name, 0)
            cmp.compared[FACET_VESSEL_STORED_PARTS] += 1
            if rn != cn:
                cmp.mismatches[FACET_VESSEL_STORED_PARTS].append(_line(
                    FACET_VESSEL_STORED_PARTS, "%s.%s" % (label, name), rn, cn))


def _cmp_routes(cmp: CareerComparison, ref: CareerState, cand: CareerState) -> None:
    for rid in sorted(set(ref.routes) | set(cand.routes)):
        r, c = ref.routes.get(rid), cand.routes.get(rid)
        cmp.compared[FACET_ROUTES] += 1
        if r is None or c is None:
            cmp.mismatches[FACET_ROUTES].append(_line(
                FACET_ROUTES, rid, None if r is None else "present",
                None if c is None else "present"))
            continue
        for key in ("held",) + ROUTE_FIELDS:
            if r[key] != c[key]:
                cmp.mismatches[FACET_ROUTES].append(_line(
                    FACET_ROUTES, "%s.%s" % (rid, key), r[key], c[key]))


def _cmp_vessels(cmp: CareerComparison, ref: CareerState, cand: CareerState,
                 tol: Dict[str, float]) -> None:
    out = cmp.mismatches[FACET_VESSELS]
    groups: Dict[Tuple[str, str], Tuple[List[Vessel], List[Vessel]]] = {}
    for v in ref.vessels:
        groups.setdefault((v.name, v.vtype), ([], []))[0].append(v)
    for v in cand.vessels:
        groups.setdefault((v.name, v.vtype), ([], []))[1].append(v)
    compared = 0
    for (name, vtype) in sorted(groups):
        rs, cs = groups[(name, vtype)]
        base = "%s/%s" % (name, vtype)
        if len(rs) != len(cs):
            out.append(_line(FACET_VESSELS, base, "%d vessel(s)" % len(rs),
                             "%d vessel(s)" % len(cs)))
        pairs = pair_vessels(rs, cs)
        compared += max(len(rs), len(cs))
        many = len(rs) > 1 or len(cs) > 1
        for n, (r, c) in enumerate(pairs, start=1):
            label = "%s#%d" % (base, n) if many else base
            _cmp_vessel_pair(out, label, r, c, tol)
            _cmp_vessel_cargo(cmp, label, r, c, tol)
    cmp.compared[FACET_VESSELS] = compared
    cmp.info.append("vessels excluded (SpaceObject, random): ref=%d cand=%d"
                    % (ref.space_objects, cand.space_objects))


def _cmp_alarms(cmp: CareerComparison, ref: CareerState, cand: CareerState,
                tol: float) -> None:
    out = cmp.mismatches[FACET_ALARMS]
    ids = sorted(set(ref.alarms) | set(cand.alarms))
    cmp.compared[FACET_ALARMS] = len(ids)
    for aid in ids:
        r, c = ref.alarms.get(aid), cand.alarms.get(aid)
        if r is None or c is None:
            out.append(_line(FACET_ALARMS, aid, r[0]["title"] if r else None,
                             c[0]["title"] if c else None))
            continue
        for key in ALARM_FIELDS + ("ship",):
            if r[0][key] != c[0][key]:
                out.append(_line(FACET_ALARMS, "%s.%s" % (aid, key), r[0][key], c[0][key]))
        if (r[1] is None) != (c[1] is None) or (
                r[1] is not None and abs(r[1] - c[1]) > tol):
            out.append(_line(FACET_ALARMS, "%s.ut" % aid, r[1], c[1]))


def compare_careers(ref_text: Optional[str], cand_text: Optional[str],
                    tolerances: Optional[Dict[str, float]] = None,
                    also: Sequence[str] = ()) -> CareerComparison:
    """Diff two .sfs texts facet by facet, with the OPT_IN_FACETS named in
    ``also``. Never raises on malformed input: a
    parse error is recorded in ``parse_errors`` and the facets are best-effort."""
    tol = dict(DEFAULT_TOLERANCES)
    for k, v in (tolerances or {}).items():
        if k in tol and isinstance(v, (int, float)) and not isinstance(v, bool):
            tol[k] = float(v)
    facets = compared_facets(also)
    cmp = CareerComparison(mismatches={f: [] for f in facets},
                           compared={f: 0 for f in facets})
    rp = saveparse.parse_sfs(ref_text)
    cp = saveparse.parse_sfs(cand_text)
    if not rp.ok:
        cmp.parse_errors.append("reference: %s" % rp.error)
    if not cp.ok:
        cmp.parse_errors.append("candidate: %s" % cp.error)
    ref = extract_career(rp.root)
    cand = extract_career(cp.root)
    cmp.ref_ut, cmp.cand_ut = ref.ut, cand.ut
    cmp.info.append("game UT: ref=%s cand=%s" % (_fmt(ref.ut), _fmt(cand.ut)))

    if _presence(cmp, (FACET_FUNDS,), ref.has_funding, cand.has_funding,
                 "scenario " + SCENARIO_FUNDING):
        _cmp_pool(cmp, FACET_FUNDS, "funds", ref.funds, cand.funds, tol[FACET_FUNDS])
    if _presence(cmp, (FACET_SCIENCE, FACET_TECHS), ref.has_rnd, cand.has_rnd,
                 "scenario " + SCENARIO_RND):
        _cmp_pool(cmp, FACET_SCIENCE, "sci", ref.science, cand.science, tol[FACET_SCIENCE])
        _cmp_techs(cmp, ref, cand)
    if _presence(cmp, (FACET_REPUTATION,), ref.has_reputation, cand.has_reputation,
                 "scenario " + SCENARIO_REPUTATION):
        _cmp_pool(cmp, FACET_REPUTATION, "rep", ref.reputation, cand.reputation,
                  tol[FACET_REPUTATION])
    if _presence(cmp, (FACET_FACILITIES,), ref.has_facilities, cand.has_facilities,
                 "scenario " + SCENARIO_FACILITIES):
        _cmp_facilities(cmp, ref, cand, tol[TOL_FACILITY_LEVEL])
    if _presence(cmp, (FACET_CONTRACTS,), ref.has_contracts, cand.has_contracts,
                 "scenario " + SCENARIO_CONTRACTS):
        _cmp_contracts(cmp, ref, cand)
    if _presence(cmp, (FACET_MILESTONES, FACET_MILESTONES_UT), ref.has_progress,
                 cand.has_progress, "scenario " + SCENARIO_PROGRESS):
        _cmp_milestones(cmp, ref, cand, tol[FACET_MILESTONES_UT])
    if _presence(cmp, (FACET_KERBALS, FACET_CAREER_LOG), ref.has_roster,
                 cand.has_roster, "ROSTER"):
        _cmp_kerbals(cmp, ref, cand, tol[TOL_KERBAL_EXPERIENCE])
    cargo = tuple(f for f in (FACET_VESSEL_RESOURCES, FACET_VESSEL_STORED_PARTS) if f in facets)
    if _presence(cmp, (FACET_VESSELS, FACET_GHOST_VESSELS) + cargo, ref.has_flightstate,
                 cand.has_flightstate, "FLIGHTSTATE"):
        _cmp_vessels(cmp, ref, cand, tol)
        cmp.compared[FACET_GHOST_VESSELS] = 1
        if ref.ghost_vessels != cand.ghost_vessels:
            cmp.mismatches[FACET_GHOST_VESSELS].append(_line(
                FACET_GHOST_VESSELS, "count", ref.ghost_vessels, cand.ghost_vessels))
    if _presence(cmp, (FACET_ALARMS,), ref.has_alarms, cand.has_alarms,
                 "scenario " + SCENARIO_ALARMS):
        _cmp_alarms(cmp, ref, cand, tol[FACET_ALARMS])
    if FACET_ROUTES in facets and _presence(
            cmp, (FACET_ROUTES,), ref.has_parsek, cand.has_parsek,
            "scenario " + SCENARIO_PARSEK):
        _cmp_routes(cmp, ref, cand)
    return cmp


def compared_facets(also: Any) -> Tuple[str, ...]:
    """The facets a block compares: every default one and the opt-in ones it names."""
    asked = also if isinstance(also, (list, tuple)) else ()
    return FACETS + tuple(f for f in OPT_IN_FACETS if f in asked)


def format_comparison(cmp: CareerComparison) -> List[str]:
    """A human report: per-facet compared count and mismatch lines, then info."""
    lines: List[str] = []
    for err in cmp.parse_errors:
        lines.append("PARSE ERROR %s" % err)
    for f in [f for f in ALL_FACETS if f in cmp.mismatches]:
        ms = cmp.mismatches.get(f, [])
        state = "skipped" if f in cmp.skipped else ("%d mismatch(es)" % len(ms) if ms else "ok")
        lines.append("[%s] compared=%d %s" % (f, cmp.compared.get(f, 0), state))
        lines.extend("  " + m for m in ms)
    lines.extend("info: " + i for i in cmp.info)
    return lines


# ---------------------------------------------------------------------------
# The [expectations.careerCompare] spec surface.
# ---------------------------------------------------------------------------

CAREER_COMPARE_BLOCK = "careerCompare"
GATING_KEY = saveparse.GATING_KEY
PAIRS_KEY = "pairs"
KNOWN_KEY = "known"
MIN_COMPARED_KEY = "minCompared"
TOLERANCES_KEY = "tolerances"
ALSO_KEY = "also"
PAIR_REFERENCE_KEY = "reference"
PAIR_CANDIDATE_KEY = "candidate"
KNOWN_FACET_KEY = "facet"
KNOWN_TODO_KEY = "todo"
# Optional: narrows a known divergence to the mismatch lines whose key starts
# with this text (e.g. one milestone path), so the rest of the facet still gates.
KNOWN_ITEM_KEY = "key"
# Optional: the entry covers at most this many items per pair, and only items the candidate has
# and the reference lacks (a new stand-in, whose name differs in every run). Not with KNOWN_ITEM_KEY.
KNOWN_ADDED_KEY = "added"

CAREER_COMPARE_BLOCK_KEYS: Tuple[str, ...] = (
    GATING_KEY, PAIRS_KEY, KNOWN_KEY, MIN_COMPARED_KEY, TOLERANCES_KEY, ALSO_KEY,
)

SAVE_FILE_SUFFIX = ".sfs"
SAVE_GAME_VERB = "SaveGame"


def save_file_name(name: str) -> str:
    """The produced-save file a pair entry names (``x`` and ``x.sfs`` both mean
    ``x.sfs``, the SaveGame verb's own spelling)."""
    return name if name.endswith(SAVE_FILE_SUFFIX) else name + SAVE_FILE_SUFFIX


def _bad_leaf(name: str) -> bool:
    return (not name.strip() or "/" in name or "\\" in name or ".." in name
            or ":" in name)


def validate_career_compare_expectations(block: Any) -> List[str]:
    """Validate ``[expectations.careerCompare]`` (pre-launch, pure). None => no
    block => valid. A block always asserts something (it must name at least one
    pair), so an armed block can red."""
    if block is None:
        return []
    prefix = "expectations." + CAREER_COMPARE_BLOCK
    if not isinstance(block, dict):
        return ["%s: must be a table" % prefix]
    errs: List[str] = []
    unknown = sorted(k for k in block if k not in CAREER_COMPARE_BLOCK_KEYS)
    if unknown:
        errs.append("%s: unknown key(s) %s (accepted: %s)"
                    % (prefix, unknown, list(CAREER_COMPARE_BLOCK_KEYS)))
    if GATING_KEY in block and not isinstance(block[GATING_KEY], bool):
        errs.append("%s.%s: %r must be a bool" % (prefix, GATING_KEY, block[GATING_KEY]))
    pairs = block.get(PAIRS_KEY)
    if not isinstance(pairs, list) or not pairs:
        errs.append("%s.%s: must be a non-empty list of {reference, candidate} tables"
                    % (prefix, PAIRS_KEY))
    else:
        for i, pair in enumerate(pairs):
            p = "%s.%s[%d]" % (prefix, PAIRS_KEY, i)
            if not isinstance(pair, dict):
                errs.append("%s: must be a table" % p)
                continue
            extra = sorted(k for k in pair if k not in (PAIR_REFERENCE_KEY, PAIR_CANDIDATE_KEY))
            if extra:
                errs.append("%s: unknown key(s) %s" % (p, extra))
            names = []
            for key in (PAIR_REFERENCE_KEY, PAIR_CANDIDATE_KEY):
                val = pair.get(key)
                if not isinstance(val, str) or _bad_leaf(val):
                    errs.append("%s.%s: %r must be a save name in the produced save "
                                "folder (no path separators)" % (p, key, val))
                else:
                    names.append(save_file_name(val))
            if len(names) == 2 and names[0] == names[1]:
                errs.append("%s: reference and candidate name the same file %s" % (p, names[0]))
    also = block.get(ALSO_KEY)
    if also is not None and (not isinstance(also, list) or not also
                             or any(f not in OPT_IN_FACETS for f in also)
                             or len(set(also)) != len(also)):
        errs.append("%s.%s: %r must list opt-in facets, each once (accepted: %s)"
                    % (prefix, ALSO_KEY, also, list(OPT_IN_FACETS)))
    facets = compared_facets(also)
    known = block.get(KNOWN_KEY)
    if known is not None:
        if not isinstance(known, list):
            errs.append("%s.%s: must be a list of {facet, todo} tables" % (prefix, KNOWN_KEY))
        else:
            seen = set()
            for i, entry in enumerate(known):
                p = "%s.%s[%d]" % (prefix, KNOWN_KEY, i)
                if not isinstance(entry, dict):
                    errs.append("%s: must be a table" % p)
                    continue
                extra = sorted(k for k in entry
                               if k not in (KNOWN_FACET_KEY, KNOWN_TODO_KEY, KNOWN_ITEM_KEY,
                                            KNOWN_ADDED_KEY))
                if extra:
                    errs.append("%s: unknown key(s) %s" % (p, extra))
                facet = entry.get(KNOWN_FACET_KEY)
                if facet not in facets:
                    errs.append("%s.%s: %r is not a facet this block compares (compared: %s)"
                                % (p, KNOWN_FACET_KEY, facet, list(facets)))
                item = entry.get(KNOWN_ITEM_KEY)
                if item is not None and (not isinstance(item, str) or not item.strip()):
                    errs.append("%s.%s: must be a non-empty string" % (p, KNOWN_ITEM_KEY))
                added = entry.get(KNOWN_ADDED_KEY)
                if added is not None:
                    if not isinstance(added, int) or isinstance(added, bool) or added < 1:
                        errs.append("%s.%s: %r must be a positive int" % (p, KNOWN_ADDED_KEY, added))
                    if item is not None:
                        errs.append("%s: %s and %s do not go together"
                                    % (p, KNOWN_ITEM_KEY, KNOWN_ADDED_KEY))
                if facet in facets:
                    ident = (facet, item if isinstance(item, str) else None)
                    if ident in seen:
                        errs.append("%s.%s: %r listed twice" % (p, KNOWN_FACET_KEY, facet))
                    else:
                        seen.add(ident)
                todo = entry.get(KNOWN_TODO_KEY)
                if not isinstance(todo, str) or not todo.strip():
                    errs.append("%s.%s: a known divergence must name its filed todo id"
                                % (p, KNOWN_TODO_KEY))
    minc = block.get(MIN_COMPARED_KEY)
    if minc is not None:
        if not isinstance(minc, dict):
            errs.append("%s.%s: must be a table of facet = N" % (prefix, MIN_COMPARED_KEY))
        else:
            for facet, n in minc.items():
                if facet not in facets:
                    errs.append("%s.%s: %r is not a facet this block compares (compared: %s)"
                                % (prefix, MIN_COMPARED_KEY, facet, list(facets)))
                if not isinstance(n, int) or isinstance(n, bool) or n < 0:
                    errs.append("%s.%s.%s: %r must be a non-negative int"
                                % (prefix, MIN_COMPARED_KEY, facet, n))
    tols = block.get(TOLERANCES_KEY)
    if tols is not None:
        if not isinstance(tols, dict):
            errs.append("%s.%s: must be a table of key = number" % (prefix, TOLERANCES_KEY))
        else:
            for key, val in tols.items():
                if key not in DEFAULT_TOLERANCES:
                    errs.append("%s.%s: %r is not a tolerance key (accepted: %s)"
                                % (prefix, TOLERANCES_KEY, key, sorted(DEFAULT_TOLERANCES)))
                if not isinstance(val, (int, float)) or isinstance(val, bool) or val < 0:
                    errs.append("%s.%s.%s: %r must be a non-negative number"
                                % (prefix, TOLERANCES_KEY, key, val))
    return errs


def career_compare_expectation_warnings(expectations: Optional[Dict],
                                        steps: Optional[Sequence[Dict]] = None
                                        ) -> List[str]:
    """WARN (never refuse) for a pair file no driver ``SaveGame`` step names: a
    mission may write it, but more often the name was misspelt and the run will
    report the file missing."""
    block = (expectations or {}).get(CAREER_COMPARE_BLOCK)
    if not isinstance(block, dict) or not isinstance(block.get(PAIRS_KEY), list):
        return []
    saved = set()
    for step in steps or []:
        step = step or {}
        if step.get("cmd") == SAVE_GAME_VERB:
            name = (step.get("args") or {}).get("name")
            if isinstance(name, str):
                saved.add(save_file_name(name))
    warns = []
    for pair in block[PAIRS_KEY]:
        if not isinstance(pair, dict):
            continue
        for key in (PAIR_REFERENCE_KEY, PAIR_CANDIDATE_KEY):
            val = pair.get(key)
            if isinstance(val, str) and not _bad_leaf(val) \
                    and save_file_name(val) not in saved:
                warns.append("expectations.%s: %s %r is not saved by any `%s name=` "
                             "driver step; the row reports it missing unless a "
                             "mission writes it"
                             % (CAREER_COMPARE_BLOCK, key, val, SAVE_GAME_VERB))
    return warns


def declared_career_compare_block(expectations: Optional[Dict]) -> Optional[Dict]:
    block = (expectations or {}).get(CAREER_COMPARE_BLOCK)
    return copy.deepcopy(block) if isinstance(block, dict) else None


def gating_armed(expectations: Optional[Dict]) -> bool:
    block = (expectations or {}).get(CAREER_COMPARE_BLOCK)
    return isinstance(block, dict) and block.get(GATING_KEY) is True


def declared_pairs(expectations: Optional[Dict]) -> List[Tuple[str, str]]:
    """(reference file, candidate file) per declared pair, in spec order."""
    block = declared_career_compare_block(expectations) or {}
    out = []
    for pair in block.get(PAIRS_KEY) or []:
        if not isinstance(pair, dict):
            continue
        r, c = pair.get(PAIR_REFERENCE_KEY), pair.get(PAIR_CANDIDATE_KEY)
        if isinstance(r, str) and isinstance(c, str):
            out.append((save_file_name(r), save_file_name(c)))
    return out


@dataclass(frozen=True)
class PairInput:
    """One declared pair as run.py read it. A ``None`` text = file missing or
    unreadable."""

    reference: str
    candidate: str
    reference_text: Optional[str]
    candidate_text: Optional[str]


@dataclass
class CareerCompareResult:
    status: str
    gating: bool
    pairs: List[Dict[str, Any]]
    # Every problem that gates when armed (unknown-facet mismatches, missing
    # files, parse errors, minCompared shortfalls), prefixed with the pair label.
    mismatches: List[str]
    known_mismatches: List[str]
    known_but_clean: List[str]
    compared_min: Dict[str, int]
    declared: Optional[Dict]


def _known_match(known: Dict[Tuple[str, Optional[str]], str], facet: str,
                 line: str) -> Optional[Tuple[str, Optional[str]]]:
    """The known entry that covers this mismatch line, a keyed entry first."""
    prefix = facet + " "
    body = line[len(prefix):] if line.startswith(prefix) else line
    for (f, k) in known:
        if f == facet and k is not None and body.startswith(k):
            return (f, k)
    return (facet, None) if (facet, None) in known else None


ADDED_LINE_END = ": ref=missing cand=present"


def evaluate_career_compare(expectations: Optional[Dict],
                            inputs: Sequence[PairInput]) -> CareerCompareResult:
    """Compare every declared pair and fold the results into one row. REPORT
    when unarmed, PASS / FAIL when ``gating = true``."""
    block = declared_career_compare_block(expectations) or {}
    gating = block.get(GATING_KEY) is True
    facets = compared_facets(block.get(ALSO_KEY))
    # (facet, key prefix or None) -> todo id
    known: Dict[Tuple[str, Optional[str]], str] = {}
    added_max: Dict[str, int] = {}
    for entry in block.get(KNOWN_KEY) or []:
        if isinstance(entry, dict) and entry.get(KNOWN_FACET_KEY) in facets:
            item = entry.get(KNOWN_ITEM_KEY)
            item = item if isinstance(item, str) and item.strip() else None
            known[(entry[KNOWN_FACET_KEY], item)] = str(entry.get(KNOWN_TODO_KEY) or "")
            if entry.get(KNOWN_ADDED_KEY) is not None:
                added_max[entry[KNOWN_FACET_KEY]] = entry[KNOWN_ADDED_KEY]
    minc = {k: v for k, v in (block.get(MIN_COMPARED_KEY) or {}).items()
            if k in facets and isinstance(v, int) and not isinstance(v, bool)}
    tols = block.get(TOLERANCES_KEY) or {}

    problems: List[str] = []
    known_lines: List[str] = []
    known_hit = {f: 0 for f in known}
    pairs_out: List[Dict[str, Any]] = []
    compared_min: Dict[str, int] = {}
    for inp in inputs:
        label = "%s->%s" % (inp.reference, inp.candidate)
        rec: Dict[str, Any] = {"reference": inp.reference, "candidate": inp.candidate}
        missing = [n for n, t in ((inp.reference, inp.reference_text),
                                  (inp.candidate, inp.candidate_text)) if t is None]
        if missing:
            for n in missing:
                problems.append("[%s] missing save file %s" % (label, n))
            rec.update({"status": "MISSING", "missing": missing})
            pairs_out.append(rec)
            continue
        cmp = compare_careers(inp.reference_text, inp.candidate_text, tols, facets)
        for err in cmp.parse_errors:
            problems.append("[%s] parse error %s" % (label, err))
        for facet in facets:
            added = 0
            for m in cmp.mismatches.get(facet, []):
                hit = _known_match(known, facet, m)
                if hit == (facet, None) and facet in added_max:
                    added += m.endswith(ADDED_LINE_END)
                    if not m.endswith(ADDED_LINE_END) or added > added_max[facet]:
                        hit = None
                if hit is not None:
                    known_lines.append("[%s] %s" % (label, m))
                    known_hit[hit] += 1
                else:
                    problems.append("[%s] %s" % (label, m))
        for facet, n in sorted(minc.items()):
            got = cmp.compared.get(facet, 0)
            if got < n:
                problems.append("[%s] minCompared %s: compared %d < %d"
                                % (label, facet, got, n))
        for facet in facets:
            got = cmp.compared.get(facet, 0)
            compared_min[facet] = got if facet not in compared_min \
                else min(compared_min[facet], got)
        rec.update({
            "status": "COMPARED",
            "refUT": cmp.ref_ut, "candUT": cmp.cand_ut,
            "compared": dict(cmp.compared),
            "skipped": list(cmp.skipped),
            "mismatches": {f: list(v) for f, v in cmp.mismatches.items() if v},
            "info": list(cmp.info),
            "parseErrors": list(cmp.parse_errors),
        })
        pairs_out.append(rec)
    known_but_clean = ["%s%s (%s)" % (f, "" if k is None else " " + k, known[(f, k)])
                       for (f, k) in sorted(known, key=lambda t: (t[0], t[1] or ""))
                       if known_hit[(f, k)] == 0]
    if not gating:
        status = STATUS_REPORT
    else:
        status = STATUS_FAIL if problems else STATUS_PASS
    return CareerCompareResult(
        status=status, gating=gating, pairs=pairs_out, mismatches=problems,
        known_mismatches=known_lines, known_but_clean=known_but_clean,
        compared_min=compared_min, declared=declared_career_compare_block(expectations))
