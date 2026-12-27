"""Fixture gates for `rover-route-recorded`, the SUPPLY-ROUTE lane host.

WHAT THIS FILE GUARDS, AND WHY IT CANNOT BE LEFT TO `test_saveparse.py`.
`RECORDED_FIXTURES` pins the shape every recorded fixture shares - trees,
recordings, terminal states, sidecar floor, schema generation. It pins NOTHING
about a `ROUTE_CONNECTION_WINDOWS` node, because `harness/lib/saveparse.py` has
no route-window facet (nor a `routes` one; a todo improvement is filed). The one
surface this fixture exists for would therefore be unguarded everywhere. These
cells wire `harness/tools/build_rover_route_recorded.py --check` into the suite
so a hand-edit of the committed bytes - or a future re-harvest that quietly
produces a different window - reds here rather than on RVR-1's next flight.

IT CANNOT RE-RUN THE BUILD, for the same reason `DepotRouteRecordedFixture-
DriftTests` and `DunaOneRecordedFixtureDriftTests` cannot: the input is a
COLLECTED operator save outside the repo that will never be committed. The claims
are made against the RESULT instead, and three of them are the ones no other cell
in the suite makes:

  * THE WINDOW IS TARGET-BRANCH. Every route window in the committed corpus
    before this one is initiator-branch, which is exactly why
    `RouteProof_ActiveAsTargetDockWindow_HasEndpointProof` and
    `RouteProof_CrossTreeCommittedPartner_HasEndpointProof` sit in H39's and
    H40's MEASURED_SKIPPED rosters as a HARVEST requirement. A re-harvest that
    lost the branch would put both cells back to Skip while every structural
    count still read correct.
  * THE CROSS-TREE LINK SURVIVES. The second cell needs the window's target pid
    to be carried by a recording in the OTHER tree; dropping that tree would look
    like tidying and would silently un-pay half the debt.
  * NOTHING CARRIES A `mergeState` KEY. That absence IS
    `RouteCandidateFinder.IsTreeFullySealed`, and RVR-2's
    `SealSlot ... alreadySealed=True` pin is a lie without it.
  * THE ENDPOINT INVENTORY IS REPAIRED (added 2026-09-01, after RVR-2 flight 1).
    The harvested endpoint carried two `STOREDPART` nodes a ROUTE DELIVERY had
    placed - the operator hand-drove a Send Once over these trees before the
    save was written - and with them the destination had no free slot, so RVR-2
    flight 1 answered `BLOCKED kind=DestinationFull
    reason=stored-part:evaScienceKit` at cycle 0 instead of delivering. The
    builder strips exactly the two the delivery's own `Inventory store:` lines
    name (`part7/mod1/slot1` evaChute, `part7/mod1/slot2` evaScienceKit) and
    leaves the second container verbatim. Without a pin here the repair is one
    re-harvest away from silently reverting, and the symptom would present as a
    route defect on a flight rather than as a fixture defect in this suite.

Stdlib only; ASCII only; no em dashes.
"""

from __future__ import annotations

import importlib.util
import math
import os
import re
import sys
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_HARNESS = os.path.dirname(_HERE)

if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

# The endpoint-matrix cells read the same fixture bytes the STAGE STEP will patch,
# through the same pure module, so a declaration this suite accepts is one the
# staged run can apply.
import savepatch  # noqa: E402
import _fixture_corpus as corpus  # noqa: E402
from _fixture_corpus import load_toml  # noqa: E402

FIXTURE_DIR = os.path.join(_HARNESS, "fixtures", "saves", "rover-route-recorded")
FIXTURE_SFS = os.path.join(FIXTURE_DIR, "persistent.sfs")
SCENARIOS_DIR = os.path.join(_HARNESS, "scenarios")


def _load_builder():
    path = os.path.join(_HARNESS, "tools", "build_rover_route_recorded.py")
    spec = importlib.util.spec_from_file_location(
        "build_rover_route_recorded", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class RoverRouteRecordedFixtureDriftTests(unittest.TestCase):
    """WIRES `build_rover_route_recorded.py --check` INTO THE SUITE."""

    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()
        cls.lines = cls.builder.read_lines(FIXTURE_SFS)

    def test_the_committed_save_satisfies_every_post_condition(self):
        problems = self.builder.verify_save(self.lines)
        self.assertEqual([], problems, "\n".join(problems))

    def test_the_committed_file_tree_satisfies_every_post_condition(self):
        problems = self.builder.verify_tree(FIXTURE_DIR)
        self.assertEqual([], problems, "\n".join(problems))

    def test_the_route_window_pin_holds(self):
        """Run on its own as well as inside verify_save, so a window regression
        names the WINDOW rather than arriving inside a fifty-line save diff."""
        scn = self.builder.parsek_scenario(self.lines)
        self.assertIsNotNone(scn, "no ParsekScenario node")
        problems = self.builder.verify_route_windows(self.lines, scn)
        self.assertEqual([], problems, "\n".join(problems))

    def test_the_seal_state_pin_holds(self):
        """Likewise for the seal absence, which RVR-2's no-op guard rests on."""
        scn = self.builder.parsek_scenario(self.lines)
        self.assertIsNotNone(scn, "no ParsekScenario node")
        problems = self.builder.verify_seal_state(self.lines, scn)
        self.assertEqual([], problems, "\n".join(problems))

    def test_the_window_is_target_branch_and_that_is_the_whole_point(self):
        """THE DEBT H39 AND H40 NAME, asserted as the predicate the in-game cell
        evaluates rather than as two constants that happen to differ.

        `RouteProof_ActiveAsTargetDockWindow_HasEndpointProof` searches for
        `window.TransferTargetVesselPid != recording.VesselPersistentId` with
        both nonzero. Both other recorded route hosts fail it because their two
        docking craft are Kerbal X descendants sharing one BAKED persistentId."""
        b = self.builder
        self.assertNotEqual(b.ROUTE_WINDOW_TARGET_PID, b.DOCK_MEMBER_VESSEL_PID,
                            "the window would be initiator-branch")
        self.assertNotEqual("0", b.ROUTE_WINDOW_TARGET_PID)
        self.assertNotEqual("0", b.DOCK_MEMBER_VESSEL_PID)
        # And from the bytes, not from the constants.
        scn = b.parsek_scenario(self.lines)
        target = None
        carrier = None
        for tree in b.child_nodes(self.lines, scn, "RECORDING_TREE"):
            for rec in b.child_nodes(self.lines, tree, "RECORDING"):
                for holder in b.child_nodes(self.lines, rec,
                                            "ROUTE_CONNECTION_WINDOWS"):
                    for w in b.child_nodes(self.lines, holder, "WINDOW"):
                        target = b.get_value(self.lines, w, "transferTargetPid")
                        carrier = b.get_value(self.lines, rec,
                                              "vesselPersistentId")
        self.assertIsNotNone(target, "the fixture carries no route window")
        self.assertNotEqual(target, carrier)

    def test_the_cross_tree_partner_recording_is_kept(self):
        """THE SECOND DEBT. `RouteProof_CrossTreeCommittedPartner_HasEndpointProof`
        adds one conjunct to the cell above: the target pid must ALSO be carried
        by a recording in `RecordingStore.CommittedRecordings`. Here that is the
        OTHER tree's single recording, so keeping tree A whole is load-bearing
        and not tidiness."""
        b = self.builder
        scn = b.parsek_scenario(self.lines)
        carriers = {}
        for tree in b.child_nodes(self.lines, scn, "RECORDING_TREE"):
            tree_id = b.get_value(self.lines, tree, "id")
            for rec in b.child_nodes(self.lines, tree, "RECORDING"):
                carriers.setdefault(
                    b.get_value(self.lines, rec, "vesselPersistentId"), []
                ).append((tree_id, b.get_value(self.lines, rec, "recordingId")))
        hits = carriers.get(b.ROUTE_WINDOW_TARGET_PID, [])
        self.assertEqual(
            [(b.ENDPOINT_TREE_ID, b.ENDPOINT_TREE_RECORDING_IDS[0])], hits,
            "the window's target pid must be carried by exactly the endpoint "
            "tree's own recording")

    def test_the_endpoint_headroom_makes_rvr2s_three_run_chain_derivable(self):
        """RVR-2's causal chain is ARITHMETIC over these bytes, not a guess.

        The window measures a 97.6 LiquidFuel transfer (transport 200 -> 102.4,
        endpoint 200 -> 297.6), and the live endpoint vessel holds 297.6 / 400.
        So run 1 delivers in full, run 2 finds 4.8 of room and tops the tank up,
        and run 3 finds none and is held (`BLOCKED kind=DestinationFull`; a run
        is held only when nothing fits, owner ruling 2026-12-23). If a re-harvest
        moved either number the spec's expectation moves with it, so the two are
        checked against each other HERE rather than in prose."""
        b = self.builder
        dock_amount = float(b.ROUTE_WINDOW_RESOURCE_ROWS["DOCK_ENDPOINT_RESOURCES"][1])
        undock_amount = float(
            b.ROUTE_WINDOW_RESOURCE_ROWS["UNDOCK_ENDPOINT_RESOURCES"][1])
        delivered = undock_amount - dock_amount
        self.assertAlmostEqual(97.6, delivered, places=6)

        stored, capacity = b.ENDPOINT_VESSEL_LIQUIDFUEL
        headroom = capacity - stored
        self.assertGreater(headroom, delivered,
                           "run 1 would not fit: the fixture cannot deliver in full")
        self.assertAlmostEqual(4.8, headroom - delivered, places=6,
                               msg="run 2's top-up amount moved")
        self.assertLess(headroom - delivered, delivered,
                        "run 2 would ALSO fit in full: the partial delivery the "
                        "spec pins, and the hold after it, would never happen")

    def test_the_endpoint_inventory_repair_holds(self):
        """THE REPAIR PIN, run on its own so a revert names the INVENTORY rather
        than arriving inside a fifty-line save diff.

        RVR-2 flight 1 is the worked example this guards against: every driven
        step succeeded, the chain reached a confirmed dock crossing, and cycle 0
        still answered `BLOCKED kind=DestinationFull
        reason=stored-part:evaScienceKit` - because the harvested endpoint was
        already holding the output of a delivery the operator had hand-driven
        over the same trees before the save was written."""
        problems = self.builder.verify_endpoint_inventory(self.lines)
        self.assertEqual([], problems, "\n".join(problems))

    def test_neither_route_delivered_stored_part_survives(self):
        """The absence stated over the WHOLE endpoint vessel and from the BYTES,
        not from the builder's own constants.

        The two nodes are identified POSITIVELY rather than by shape: the
        collected flight log names them as `part7/mod1/slot1` (evaChute) and
        `part7/mod1/slot2` (evaScienceKit), and
        `IDeliveryCapacityProbe.ProbeFirstEmptyInventorySlot` fixes what those
        indices mean ("vessel part order, then module order within the part,
        then ascending slot index"). Slot 0 is proven PRE-EXISTING by the same
        rule: the writer takes the first EMPTY slot, and no part before 7 carries
        an inventory module at all, so slot 1 can only have been chosen over slot
        0 if slot 0 was already occupied."""
        b = self.builder
        vessel = b.endpoint_vessel_node(self.lines)
        self.assertIsNotNone(vessel, "the endpoint vessel is missing")
        rows = {}
        for part_index, module_index, module, _pid in b._inventory_modules(
                self.lines, vessel):
            rows[(part_index, module_index)] = tuple(
                (slot, name, qty)
                for slot, name, qty, _span in b._stored_part_rows(self.lines, module))
        self.assertEqual(b.ENDPOINT_INVENTORY_AFTER, rows)
        target = b.ROUTE_DELIVERED_MODULE[:2]
        for slot, name in b.ROUTE_DELIVERED_SLOTS:
            self.assertNotIn(
                (slot, name), [(s, n) for s, n, _q in rows[target]],
                "part%d/mod%d/slot%s still holds the route-delivered %s"
                % (target[0], target[1], slot, name))

    def test_the_repaired_slot_headroom_takes_two_runs_parts_less_one(self):
        """The INVENTORY half of RVR-2's three-run chain, checked the way the
        LiquidFuel half is: the numbers and the conclusion against each other, so
        neither can move alone. The kit goes on the stack that is there (owner ruling
        2026-12-27: stacks first), so run 1 takes two of the three free slots, run 2
        the last one with one part left over, and run 3 has nothing at all that fits.
        `RouteCargoLaneFixtureTests` plans the same runs with the production planner.

        Slot capacity is 3 per `ConformalStorageUnit`, MEASURED off the collected
        log's `ProbeLoadedFirstEmpty: ... modulesScanned=2 slotsOccupied=5
        slotsConsumed=1` (5 + 1 = 6 across the two modules) rather than read from
        the save, since `InventorySlots` is a part-config property."""
        b = self.builder
        vessel = b.endpoint_vessel_node(self.lines)
        modules = b._inventory_modules(self.lines, vessel)
        occupied = sum(len(b._stored_part_rows(self.lines, m))
                       for _p, _m, m, _pid in modules)
        capacity = len(modules) * b.ENDPOINT_INVENTORY_SLOTS_PER_MODULE
        free = capacity - occupied
        items = b.ROUTE_MANIFEST_INVENTORY_ITEMS
        self.assertEqual(3, items)
        self.assertEqual(
            3, free, "two parts a run: run 1 fits, run 2 takes the last slot and "
            "leaves one part behind, run 3 finds none")
        kits = [(int(savepatch.get_value(self.lines, sp, "quantity")),
                 int(savepatch.get_value(self.lines, sp, "stackCapacity")))
                for _p, _m, module, _pid in modules
                for holder in savepatch.child_nodes(self.lines, module, "STOREDPARTS")
                for sp in savepatch.child_nodes(self.lines, holder, "STOREDPART")
                if savepatch.get_value(self.lines, sp, "partName") == "evaScienceKit"]
        self.assertEqual([(2, 4)], kits,
                         "the stack must take exactly the kits of runs 1 and 2")

    def test_the_fixture_carries_no_route_and_that_is_what_rvr2_needs(self):
        """The mirror image of `depot-route-recorded`, stated so the two are not
        swapped by accident. This fixture is the route CANDIDATE host - the
        operator created the route AFTER the save was written - which is what
        gives `RouteCommand action=create` something to do. A `ROUTES` node here
        would make the create answer `candidate-already-promoted`."""
        b = self.builder
        scn = b.parsek_scenario(self.lines)
        self.assertEqual([], b.child_nodes(self.lines, scn, "ROUTES"))
        prompted = b.child_nodes(self.lines, scn, "PROMPTED_ROUTE_CANDIDATES")
        self.assertEqual(1, len(prompted))
        self.assertEqual(b.PROMPTED_CANDIDATE_TREE_ID,
                         b.get_value(self.lines, prompted[0], "treeId"))


class RoverRouteSpecFixtureSyncTests(unittest.TestCase):
    """The spec-to-fixture pairing, which nothing else checks and which costs a
    live flight to get wrong (the `CL-1-pod-impact` lesson).

    Two instruments, deliberately. The forward cells are a TEXT check over the
    committed spec files rather than a TOML parse: the ids the specs must carry
    are the fixture's own constants, and a substring scan cannot be fooled by a
    spec that parses but names a different tree. The reverse cell (which specs
    on disk stage this fixture) PARSES `fixture.saveTemplate` instead: spec
    headers quote key lines verbatim, so a text scan would count a header that
    merely discusses the staging line as a consumer, and the wrong fix (adding
    that spec to SPECS) would then be green in both directions."""

    # Every committed spec that stages this fixture. `H56` is the odd one out and is
    # listed anyway: it reads NONE of the recorded corpus (its six `RouteDockCapture`
    # cells self-provision everything they touch) and boots these bytes purely for the
    # LIVE properties of the active vessel - a LANDED 17-part rover rather than a
    # PRELAUNCH pad rig, which is what drives the origin-proof probe's non-PRELAUNCH
    # branch. A spec that stages the fixture for a live reason still breaks if the
    # fixture is renamed, which is exactly what this class exists to catch. `H57`
    # boots it for the same live reason; `H58` and `H59` read the committed corpus
    # itself. All three are held to the same pairing.
    # RVR-16, RVR-18 and RVR-19 are the ENDPOINT MATRIX over this fixture: same
    # payload, same driver, a different LIVE FLIGHTSTATE declared per lane through
    # `[[fixture.liveState]]`. Their numbers are re-derived from these bytes by
    # `RoverRouteEndpointMatrixTests` below. RVR-16 flew on 2026-09-03; RVR-18 was
    # re-authored 2026-09-04 for the endpoint-transfer ruling and RVR-19 authored for
    # it in the same commit, and both flew green against the merged ruling (runs
    # `2026-09-03_2153` / `_2154` on DLL `2414aa3a3d32d7b7`).
    SPECS = (# IR-1 / IR-2 (2026-10-24, roadmap Phase B) boot these bytes for RVR-2's
             # route and endpoint arithmetic and read the route back across an F9 and a
             # stock revert.
             "IR-1-route-f9-across-a-dispatch.toml",
             "IR-2-route-stock-revert-mid-cycle.toml",
             # IR-3 / IR-6 (2026-10-31, test-gap audit item 5): the same route under a
             # Re-Fly of another tree (discard, then merge) and under real warp across
             # several cycles in three scenes, reading the endpoint tank at every step.
             "IR-3-route-refly-discard-merge.toml",
             "IR-6-route-warp-across-cycles.toml",
             # IR-13 (2026-11-06) boots H58's route rows and Rewind-to-Launch, then IR-2's
             # Kerbal X launch and stock revert, inside the go-back's 15 s window.
             "IR-13-route-window-revert-retires-window-row.toml",
             # IR-14 (2026-12-22) boots IR-2's launch and revert with the route switched on
             # only after the launch, then H58's rewind with it paused only after the save.
             "IR-14-route-on-off-back-to-save.toml",
             # IR-6T (2026-11-23, test-gap batch 4) is IR-6's Tracking Station half: the
             # same route warped across cycles with the Tracking Station open.
             "IR-6T-route-warp-in-tracking-station.toml",
             # LX-1 (2026-11-16, test-gap audit B7) boots these bytes for IR-3's Flea
             # Re-Fly chain and loops tree A (the fixture's rover A recording) under it;
             # it reads no route.
             "LX-1-loop-armed-refly-discard-merge.toml",
             "RVR-1-rover-route-proof.toml",
             "RVR-2-rover-route-create.toml",
             "RVR-3-route-lifecycle.toml",
             "RVR-16-rover-route-destination-slots-full.toml",
             "RVR-18-rover-route-endpoint-removed.toml",
             "RVR-19-rover-route-endpoint-transport-only.toml",
             "H56-route-dock-capture-landed.toml",
             "H57-route-start-docked-origin-landed.toml",
             "H58-route-rewind-to-launch.toml",
             "H59-surface-route-map-lines.toml",
             # V27M (2026-09-07) boots these bytes on RVR-18's liveState patch (recorded
             # destination removed, `A` inventory cleared) and H59's drive shape, so the
             # endpoint REBIND happens before the map opens; it reads the corpus through the
             # route line, the ghost polyline and the KSC surface resolution (roadmap G3b).
             "V27M-rover-route-endpoint-substituted-map-lines.toml",
             # H69 is the SECOND spec on H56's footing, and the difference from H56 is
             # worth separating: H56 boots these bytes for a live property its cells then
             # USE (a LANDED rover to couple a spawned partner against); H69 boots them
             # for a live property its cells are GATED ON - `sit = LANDED` is the
             # situation two `AutoRecord` post-switch canaries demand by name, and H61's
             # census measured both skipping against a PRELAUNCH host. It reads NONE of
             # the recorded corpus either; the corpus's only roles in that lane are the
             # exact-5 `recordings.count` pin (anti-data-loss floor plus
             # campaign-isolation ceiling) and the kill triple its presence justifies as
             # an idempotent guard in the driver (both H69 flights measured nothing live
             # to stop). Same pairing obligation as the other live-reason consumers.
             "H69-autorecord-landed.toml",
             # GUI-13 (2026-09-21) is the first consumer that reads neither the recorded
             # corpus's behaviour nor a live property of the active vessel. It boots these
             # bytes for the one STRUCTURAL fact the fixture README's `--check` asserts -
             # two fully sealed trees and NO `ROUTES` node - because that is precisely what
             # makes the Logistics window's Candidates section draw ROWS, which no census
             # capture had on any host. Its product is a screenshot plus a control-tree
             # dump rather than a verdict; the pairing obligation is every other consumer's,
             # which is the whole reason it is listed here.
             "GUI-13-census-logistics-candidates.toml",
             # GUI-26 (2026-09-22, wave 6) boots these bytes for the SAME structural fact
             # GUI-13 does - two sealed trees and no `ROUTES` node, hence live route
             # CANDIDATES - because a candidate carrying both `Tree` and `Analysis` is the
             # one precondition of the `Create Supply Route?` confirm's spawn guard, and no
             # other committed host has one (the route-carrying `interbody-route-recorded`
             # answers `dialog-target-unavailable`, which GUI-25 declares). Its second
             # subject, the test runner photographed mid-batch, needs no fixture property
             # at all. Same pairing obligation as every other consumer.
             "GUI-26-census-createroute-and-running-batch.toml",
             # RVR-21 (2026-10-15) boots these bytes for a LIVE property of the active
             # vessel, H69's footing: `B` is a LANDED rover with four powered wheel
             # motors, so `DriveVessel` can move it on the surface for the D4
             # `hysteresis` token. It reads none of the recorded corpus; the corpus's
             # only role is the `recordings.count` window and the kill triple.
             "RVR-21-rover-drive-surface-hysteresis.toml",
             # The cargo settings (2026-12-27), on an endpoint with its containers cleared.
             "RVR-35-route-cargo-settings.toml",
             # SSC-1 (2026-11-23, test-gap batch 4, SEAL-SPLIT-CHAIN-LANE-OWED) boots these
             # bytes only as a career-free stock-minimal host with the kill triple: it flies
             # a fresh Flea from the pad and reads none of the recorded corpus; the corpus's
             # only role is the `recordings.count` window.
             "SSC-1-sealed-split-chain-route-gate.toml",
             # MRW-28 and IR-19 (2026-12-27) create a route on the transport tree and run it:
             # through a Mission Rewatch, and over a Timeline warp back and forward again.
             "MRW-28-rewatch-while-a-route-runs.toml",
             "IR-19-timeline-warp-back-with-a-route-on.toml")

    FIXTURE_PATH = "fixtures/saves/rover-route-recorded"
    FIXTURE_LITERAL = '"%s"' % FIXTURE_PATH

    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()
        cls.text = {}
        for name in cls.SPECS:
            path = os.path.join(SCENARIOS_DIR, name)
            with open(path, "r", encoding="utf-8") as fh:
                cls.text[name] = fh.read()
        # The reverse direction: every committed spec whose PARSED staging key
        # names this fixture, whether SPECS lists it or not.
        cls.on_disk = []
        for name in corpus.scenario_names():
            spec = load_toml(os.path.join(SCENARIOS_DIR, name))
            staged = (spec.get("fixture", {}) or {}).get("saveTemplate")
            if staged == cls.FIXTURE_PATH:
                cls.on_disk.append(name)

    def test_every_consumer_spec_stages_this_fixture(self):
        for name in self.SPECS:
            self.assertIn(self.FIXTURE_LITERAL, self.text[name], name)

    def test_specs_is_exactly_the_consumers_on_disk(self):
        # SET EQUALITY against what is on disk, not the one-way check above: this
        # fires both when a listed member is removed/renamed AND when a new spec
        # stages the fixture without being added here.
        self.assertEqual(sorted(self.on_disk), sorted(self.SPECS),
                         "the committed specs staging rover-route-recorded differ "
                         "from SPECS in this test. A spec here but not on disk was "
                         "removed or renamed; a spec on disk but not here is new and "
                         "must be added to SPECS in the same commit")

    def test_rvr2_names_the_transport_tree_id_verbatim(self):
        """The SealSlot and create steps address the tree by id. A spec naming
        the ENDPOINT tree would seal and promote the wrong one - and the endpoint
        tree carries no route window, so the create would answer
        `candidate-ineligible` rather than failing loudly."""
        text = self.text["RVR-2-rover-route-create.toml"]
        self.assertIn(self.builder.TRANSPORT_TREE_ID, text)
        self.assertNotIn('tree = "%s"' % self.builder.ENDPOINT_TREE_ID, text)

    def test_rvr3_does_not_arm_render_composition_capture(self):
        """THE CATEGORY AUTHOR'S CONSTRAINT, as a gate.

        `RouteLifecycleRuntimeTests.RequireRenderCompositionUnarmed` self-skips
        three of the six cells whenever M-A7 capture is armed, and the arming
        surface is the DECLARATION of `[expectations.renderComposition]`
        (`run.py` sets `PARSEK_RENDER_MANIFEST=1` for any spec that declares one).
        A spec that pins `skipped=0` while declaring the block is internally
        inconsistent, and the inconsistency would only surface on a flight."""
        text = self.text["RVR-3-route-lifecycle.toml"]
        self.assertNotIn("[expectations.renderComposition]", text)
        self.assertNotIn("ExportRenderManifest", text)


class RoverRouteEndpointMatrixTests(unittest.TestCase):
    """THE RVR-16 / RVR-18 / RVR-19 ENDPOINT MATRIX, checked against the FIXTURE'S
    OWN BYTES.

    Three lanes over one committed save, each staging a different LIVE FLIGHTSTATE
    through `[[fixture.liveState]]` and pinning tokens DERIVED from that state.
    The derivations are arithmetic and geometry over numbers this fixture
    carries, so they are re-derivable here - and that is the point: a pin that
    was hand-copied rots the first time the fixture is re-harvested, and it rots
    SILENTLY, because a wrong token reds as a product finding on a live flight
    rather than as a fixture finding in CI.

    THE THREE STRONGEST CELLS ARE
    `test_rvr16s_staged_tank_leaves_the_slots_as_the_only_room` (the whole
    reason RVR-16's runs are parts-only deliveries and its third is held),
    `test_rvr18s_proximity_pick_is_the_nearest_surface_vessel` (which recomputes
    the fallback's own search over the committed coordinates) and
    `test_rvr19_leaves_only_the_transport_as_a_candidate` (which recomputes the
    same search after BOTH of RVR-19's removals and asserts the sole survivor is
    the route's own transport - the configuration in which the 2026-09-04
    transport exclusion is the only thing that can decide). Nothing else in the
    tree connects those literals to the bytes.

    THE RULING THIS MATRIX NOW STRADDLES (operator, 2026-09-04): when a route's
    destination vessel is gone but another stands within 500 m, the route
    TRANSFERS its persisted stop onto that vessel - never onto its own transport,
    and with no other candidate the `EndpointLost` hold stays. RVR-18 is the
    transfer, RVR-19 the refusal; both flew green against the merged ruling on
    2026-09-03 (`_2153` / `_2154`), and the cells below are the mechanical check
    that keeps their pins tied to the bytes between flights."""

    RVR16 = "RVR-16-rover-route-destination-slots-full.toml"
    RVR18 = "RVR-18-rover-route-endpoint-removed.toml"
    RVR19 = "RVR-19-rover-route-endpoint-transport-only.toml"
    # Every lane that stages this fixture through `[[fixture.liveState]]` and is
    # held to RVR-2's driver (`test_every_matrix_lane_drives_rvr2s_steps`). A new matrix lane joins here and inherits the
    # whole-matrix cells at the bottom of the class.
    MATRIX = (RVR16, RVR18, RVR19)

    ENDPOINT_PID = "2123618197"     # `rover fuel 0`, the window's transferTargetPid
    SUBSTITUTE_PID = "2875537755"   # `A`, the rover that physically docked
    # `B`, the TRANSPORT: the source recording's own vessel, the save's
    # `activeVessel`, and the one craft the 2026-09-04 ruling forbids a route from
    # transferring onto (a route may not pay itself). Cross-checked against the
    # builder's own `ACTIVE_VESSEL_PID` / `DOCK_MEMBER_VESSEL_PID` below rather
    # than spelled independently.
    TRANSPORT_PID = "313889796"

    # `RouteOrchestrator.SurfaceProximityRadiusMeters`. Spelled here rather than
    # read from C#: this suite is stdlib-only Python, and a change to the constant
    # that this file did not follow shows up as a geometry cell whose margins stop
    # matching the lane's claim.
    PROXIMITY_RADIUS_M = 500.0
    # Kerbin's radius, for degrees -> metres. Stock, and the only body in play.
    KERBIN_RADIUS_M = 600000.0
    # `RouteEndpointResolver.IsSurfaceSituation`.
    SURFACE_SITUATIONS = ("LANDED", "SPLASHED", "PRELAUNCH")

    @classmethod
    def setUpClass(cls):
        cls.builder = _load_builder()
        cls.spec = {}
        cls.text = {}
        for name in cls.MATRIX:
            path = os.path.join(SCENARIOS_DIR, name)
            cls.spec[name] = load_toml(path)
            with open(path, "r", encoding="utf-8") as fh:
                cls.text[name] = fh.read()
        with open(FIXTURE_SFS, "r", encoding="utf-8", newline="") as fh:
            cls.lines = fh.read().replace("\r\n", "\n").split("\n")

    # -- helpers ---------------------------------------------------------

    def _required(self, name):
        return "\n".join(
            self.spec[name]["expectations"]["logContracts"]["required"])

    def _forbidden(self, name):
        return "\n".join(
            self.spec[name]["expectations"]["logContracts"]["forbidden"])

    def _live_state(self, name):
        return {e["pid"]: e for e in savepatch.declared_live_state(
            self.spec[name].get("fixture") or {})}

    def _manifest(self):
        """The delivery manifest's RESOURCE half: the window's own subtraction."""
        b = self.builder
        return (float(b.ROUTE_WINDOW_RESOURCE_ROWS["UNDOCK_ENDPOINT_RESOURCES"][1])
                - float(b.ROUTE_WINDOW_RESOURCE_ROWS["DOCK_ENDPOINT_RESOURCES"][1]))

    def _vessel(self, pid):
        matches = [(n, s) for n, vpid, s in savepatch.flightstate_vessels(self.lines)
                   if vpid == pid]
        self.assertEqual(1, len(matches), "pid %s is not unique in FLIGHTSTATE" % pid)
        return matches[0]

    def _free_slots(self, pid):
        _name, span = self._vessel(pid)
        modules = savepatch.inventory_modules(self.lines, span)
        occupied = 0
        for module in modules:
            for holder in savepatch.child_nodes(self.lines, module, "STOREDPARTS"):
                occupied += len(savepatch.child_nodes(self.lines, holder, "STOREDPART"))
        return (len(modules) * self.builder.ENDPOINT_INVENTORY_SLOTS_PER_MODULE
                - occupied)

    def _liquid_fuel(self, pid):
        _name, span = self._vessel(pid)
        rows = [r for part in savepatch.child_nodes(self.lines, span, "PART")
                for r in savepatch.child_nodes(self.lines, part, "RESOURCE")
                if savepatch.get_value(self.lines, r, "name") == "LiquidFuel"]
        self.assertEqual(1, len(rows),
                         "pid %s must carry exactly one LiquidFuel node for a "
                         "liveState `resources` declaration to be unambiguous" % pid)
        return (float(savepatch.get_value(self.lines, rows[0], "amount")),
                float(savepatch.get_value(self.lines, rows[0], "maxAmount")))

    def _endpoint_at_dock_node(self):
        windows = savepatch.route_windows(self.lines)
        self.assertEqual(1, len(windows), "the fixture must carry ONE route window")
        holders = savepatch.child_nodes(self.lines, windows[0], "ENDPOINT_AT_DOCK")
        self.assertEqual(1, len(holders))
        return holders[0]

    def _endpoint_at_dock(self):
        node = self._endpoint_at_dock_node()
        return {k: savepatch.get_value(self.lines, node, k)
                for k in ("vesselPersistentId", "bodyName", "latitude", "longitude",
                          "altitude", "isSurface")}

    def _surface_distance_m(self, lat_a, lon_a, alt_a, lat_b, lon_b, alt_b):
        """The separation the resolver's own comparison sees, to within the
        margins these cells rely on.

        `TrySurfaceFallbackPure` compares WORLD positions, so this is a stand-in
        rather than the identical arithmetic - which is why no cell below pins a
        distance to the metre and every one of them asserts an ORDERING or a
        margin instead (16x on the pick, 485 m against the radius)."""
        per_deg = self.KERBIN_RADIUS_M * math.pi / 180.0
        dlat = (lat_a - lat_b) * per_deg
        dlon = ((lon_a - lon_b) * per_deg
                * math.cos(math.radians((lat_a + lat_b) / 2.0)))
        dalt = alt_a - alt_b
        return math.sqrt(dlat * dlat + dlon * dlon + dalt * dalt)

    # -- RVR-16: the inventory half of the capacity gate ------------------

    def test_rvr16_declares_exactly_one_staged_tank(self):
        entries = self._live_state(self.RVR16)
        self.assertEqual([int(self.ENDPOINT_PID)], list(entries))
        entry = entries[int(self.ENDPOINT_PID)]
        self.assertEqual({"LiquidFuel"}, set(entry["resources"]))
        # `inventory` is deliberately absent (the `keep` default): the lane's slot
        # arithmetic is the COMMITTED fixture's own occupancy.
        self.assertNotIn("inventory", entry)

    def test_rvr16s_staged_tank_leaves_the_slots_as_the_only_room(self):
        """The lane's whole premise, re-derived: with the tank staged FULL no run
        has fuel room, so runs 1 and 2 fly on their stored parts alone and run 3,
        the slots spent, has nothing that fits. With any fuel room run 3 would fly
        (a run is held only when nothing fits at any stop)."""
        staged = float(self._live_state(self.RVR16)[int(self.ENDPOINT_PID)]
                       ["resources"]["LiquidFuel"])
        _stored, capacity = self._liquid_fuel(self.ENDPOINT_PID)
        self.assertEqual(capacity, staged,
                         "above it the applier refuses, below it run 3 flies")

    def test_rvr16_and_rvr2_raise_the_two_numbers_that_would_stop_the_parts(self):
        """The endpoint already holds one space of every part of the route, so at the
        default of one space per part type nothing but the kits would land. Two
        `action=cargo` steps raise the other two; the kits go on their stack."""
        rvr2 = load_toml(os.path.join(SCENARIOS_DIR, "RVR-2-rover-route-create.toml"))
        for spec in (rvr2, self.spec[self.RVR16]):
            raised = {s["args"]["item"]: s["args"]["spaces"]
                      for s in spec["driver"]["steps"]
                      if s.get("args", {}).get("action") == "cargo"}
            self.assertEqual({"evaChute": "9", "DeployedCentralStation": "9"}, raised)
        # Two parts a run into three free slots: run 1 fits, run 2 leaves one behind.
        self.assertEqual(3, self._free_slots(self.ENDPOINT_PID))

    def _inventory_census(self, holder_name):
        """{(partName, identityHash): quantity} for one window inventory census."""
        window = savepatch.route_windows(self.lines)[0]
        out = {}
        for holder in savepatch.child_nodes(self.lines, window, holder_name):
            for item in savepatch.child_nodes(self.lines, holder, "ITEM"):
                key = (savepatch.get_value(self.lines, item, "partName"),
                       savepatch.get_value(self.lines, item, "identityHash"))
                out[key] = int(savepatch.get_value(self.lines, item, "quantity"))
        return out

    def _delivery_manifest_items(self):
        """The inventory manifest, DERIVED: the window's endpoint gains across the
        dock, keyed by (partName, identityHash)."""
        dock = self._inventory_census("DOCK_ENDPOINT_INVENTORY")
        undock = self._inventory_census("UNDOCK_ENDPOINT_INVENTORY")
        return {k: undock.get(k, 0) - dock.get(k, 0)
                for k in set(dock) | set(undock)
                if undock.get(k, 0) - dock.get(k, 0) > 0}

    def test_the_delivery_manifest_is_the_windows_own_delta(self):
        """THREE ITEMS, ONE UNIT EACH, and the station is one of them.

        This is the cell RVR-16's first census bought. The lane was authored
        against a TWO-item manifest, on the strength of RVR-2's create ACK
        (`stop-inventory=2`) and of the operator's own hand-flown cycle emitting
        two `Inventory store:` lines - and both readings were wrong about the
        manifest (the ACK field does not count what the census counts, and that
        cycle was SLOT-LIMITED against an already-delivered-to endpoint). The
        window said three all along. The station arrives under a NEW identity
        hash because stock rebuilds the snapshot on store, which is why it reads
        as a gain rather than as a no-op."""
        items = self._delivery_manifest_items()
        self.assertEqual(3, len(items),
                         "the window's endpoint delta is %r" % (items,))
        self.assertEqual({1}, set(items.values()), "every item must be one unit")
        self.assertEqual({"DeployedCentralStation", "evaChute", "evaScienceKit"},
                         {name for name, _hash in items})
        self.assertEqual(self.builder.ROUTE_MANIFEST_INVENTORY_ITEMS, len(items),
                         "the builder's item count and the window disagree")

    def test_rvr16_pins_a_store_token_for_every_manifest_item(self):
        """Cycle 0 must be shown to store every part, or cycle 2's refusal is not a
        state the lane created."""
        required = self._required(self.RVR16)
        for name, _hash in self._delivery_manifest_items():
            self.assertIn("part=%s" % name, required,
                          "no `Inventory store:` token for manifest item %s" % name)

    def test_rvr16s_hold_names_the_resource_and_never_a_stored_part(self):
        """The held run names the first cargo of the first delivering stop,
        resources before stored parts, so a route that records fuel names the fuel
        even where the slots are what ran out last. `stored-part:<name>` is
        reachable only on a stop that records no resource, which this window is
        not. All three producers (the check, the stored hold, the BLOCKED line)
        must carry the same name.

        THE STORE ORDER IS MEASURED, NOT DERIVED, and that is stated here so nobody
        re-derives it: `PrepareDelivery`'s own comment says the manifest arrives
        "already sorted by IdentityHash", and hash-ascending over the delta above
        is DeployedCentralStation (`5bcde9ad`) -> evaChute (`67867f65`) ->
        evaScienceKit (`796e8060`). Two independent flights put the station LAST
        (RVR-16's census `2026-09-03_2007` and RVR-18's green run
        `2026-09-03_2011`, the latter into a different vessel), so the window's
        hashes do not predict the manifest's order."""
        required = self.spec[self.RVR16]["expectations"]["logContracts"]["required"]
        stores = [t for t in required if "Inventory store:" in t]
        self.assertEqual(3, len(stores), stores)
        body = "\n".join(required)
        self.assertGreater(self._manifest(), 0.0)
        for token in ("short=LiquidFuel", "detail=LiquidFuel", "reason=LiquidFuel"):
            self.assertIn(token, body)
        self.assertNotIn("stored-part:", body)

    def test_rvr16_forbids_the_reading_an_unpatched_run_would_print(self):
        """The staging's falsification. On the UNPATCHED fixture run 1 writes 97.6
        LiquidFuel and run 2 the 4.8 left (as RVR-2 does), so a patch that silently did
        nothing prints a fuel write; the staged-full tank takes none."""
        self.assertIn("Delivery write:", self._forbidden(self.RVR16))

    def test_rvr16_pins_the_fuel_that_did_not_fit(self):
        """No fuel is written, so no line carries `tankBefore=`; the partial line's
        `LiquidFuel 0/<recorded>` is the token that proves the declared number
        reached the game."""
        want = "LiquidFuel 0/%s" % re.escape("%.1f" % self._manifest())
        self.assertIn(want, self._required(self.RVR16))

    # -- RVR-18: the surface-proximity fallback ---------------------------

    def test_rvr18_removes_the_endpoint_and_clears_the_substitute(self):
        entries = self._live_state(self.RVR18)
        self.assertEqual(sorted([int(self.ENDPOINT_PID), int(self.SUBSTITUTE_PID)]),
                         sorted(entries))
        self.assertTrue(entries[int(self.ENDPOINT_PID)].get("remove"))
        self.assertEqual("clear", entries[int(self.SUBSTITUTE_PID)].get("inventory"))

    def test_rvr18s_removal_is_after_the_active_vessel(self):
        """The applier re-points `activeVessel` after an EARLIER removal and
        refuses the focused one; RVR-18's endpoint must sit AFTER the focus, so the
        removal moves no index at all and the lane measures the scene it names."""
        vessels = savepatch.flightstate_vessels(self.lines)
        index = [i for i, (_n, vpid, _s) in enumerate(vessels)
                 if vpid == self.ENDPOINT_PID][0]
        self.assertGreater(index, savepatch._active_vessel_index(self.lines))

    def test_the_delivery_endpoint_carries_no_root_part_id(self):
        """Why the resolver's FIRST step cannot run here, from the bytes: the stop
        endpoint is `window.EndpointAtDock` verbatim, and only an ORIGIN endpoint
        built from a `RouteOriginProof` ever gets a `RootPartUId`. So the walk is
        pid -> proximity, which is what makes the removal reach the fallback."""
        keys = self._endpoint_at_dock()
        self.assertEqual(self.ENDPOINT_PID, keys["vesselPersistentId"])
        self.assertEqual("Kerbin", keys["bodyName"])
        self.assertEqual("True", keys["isSurface"])
        self.assertIsNone(savepatch.get_value(
            self.lines, self._endpoint_at_dock_node(), "rootPartUId"))

    def test_rvr18s_proximity_pick_is_the_nearest_surface_vessel(self):
        """The fallback's own search, recomputed. Every LANDED / SPLASHED /
        PRELAUNCH vessel is a candidate; the nearest one inside 500 m wins; the
        removed endpoint is not in the list because the lane deleted it."""
        keys = self._endpoint_at_dock()
        lat, lon, alt = (float(keys["latitude"]), float(keys["longitude"]),
                         float(keys["altitude"]))
        ranked = []
        for name, vpid, span in savepatch.flightstate_vessels(self.lines):
            if vpid == self.ENDPOINT_PID:
                continue  # removed by the lane
            if savepatch.get_value(self.lines, span, "sit") not in self.SURFACE_SITUATIONS:
                continue
            ranked.append((self._surface_distance_m(
                lat, lon, alt,
                float(savepatch.get_value(self.lines, span, "lat")),
                float(savepatch.get_value(self.lines, span, "lon")),
                float(savepatch.get_value(self.lines, span, "alt"))), vpid, name))
        ranked.sort()
        self.assertTrue(ranked, "no surface candidate at all")
        best, best_pid, _best_name = ranked[0]
        self.assertEqual(self.SUBSTITUTE_PID, best_pid,
                         "the nearest surface vessel to the recorded endpoint is "
                         "%r, not the pid RVR-18 pins" % (ranked[0],))
        self.assertLess(best, self.PROXIMITY_RADIUS_M,
                        "the fallback would MISS and the lane would measure "
                        "EndpointLost instead")
        self.assertIn("pid=%s" % self.SUBSTITUTE_PID, self._required(self.RVR18))
        # And the margin is what makes the pick robust rather than lucky.
        self.assertGreater(ranked[1][0], best * 4.0,
                           "the runner-up is close enough that terrain settling "
                           "could flip the pick; re-derive before flying")

    def test_the_removed_endpoint_was_itself_outside_the_radius(self):
        """A detail worth pinning because it inverts the intuition: the vessel the
        route NAMES sits further from the recorded dock coordinates than the radius
        allows, so proximity could never have re-found it. It resolves only because
        the pid step wins first."""
        keys = self._endpoint_at_dock()
        _name, span = self._vessel(self.ENDPOINT_PID)
        distance = self._surface_distance_m(
            float(keys["latitude"]), float(keys["longitude"]), float(keys["altitude"]),
            float(savepatch.get_value(self.lines, span, "lat")),
            float(savepatch.get_value(self.lines, span, "lon")),
            float(savepatch.get_value(self.lines, span, "alt")))
        self.assertGreater(distance, self.PROXIMITY_RADIUS_M)

    def test_rvr18s_substitute_takes_one_full_run_and_a_top_up(self):
        """The substitute's own arithmetic, which decides RVR-18's second delivery:
        its tank takes one full load and part of a second, and its CLEARED
        containers hold the first run's items, one space each; the second run puts its
        kit on that stack, is short of fuel alone and is not held."""
        stored, capacity = self._liquid_fuel(self.SUBSTITUTE_PID)
        manifest = self._manifest()
        self.assertGreaterEqual(capacity - stored, manifest)
        left = capacity - (stored + manifest)
        self.assertLess(left, manifest)
        self.assertGreater(left, 0.01, "no fuel room left for the second run")
        _name, span = self._vessel(self.SUBSTITUTE_PID)
        slots = (len(savepatch.inventory_modules(self.lines, span))
                 * self.builder.ENDPOINT_INVENTORY_SLOTS_PER_MODULE)
        self.assertGreaterEqual(
            slots, self.builder.ROUTE_MANIFEST_INVENTORY_ITEMS,
            "a cleared substitute must have room for the first run's parts")
        pins = self.spec[self.RVR18]["expectations"]["logContracts"]["required"]
        line = ("Delivery write: route=r1 dest=A pid=%s resource=LiquidFuel "
                "requested=%r written=%r tankBefore=%r tankAfter=400 capacity=400 "
                "path=loaded" % (self.SUBSTITUTE_PID, left, left, stored + manifest))
        self.assertTrue(any(p.startswith("Delivery write:") and re.search(p, line)
                            for p in pins), line)
        self.assertIn("BLOCKED kind=", self._forbidden(self.RVR18))

    def test_rvr18_forbids_the_reading_an_unpatched_run_would_print(self):
        self.assertIn("dest=rover fuel 0", self._forbidden(self.RVR18))

    # -- RVR-18 under the 2026-09-04 transfer ruling ----------------------

    def test_rvr18_pins_the_transfer_from_and_to_pids(self):
        """THE RE-AUTHORING'S LOAD-BEARING TOKEN. The ruling's own line is the
        only thing that distinguishes the post-ruling lane from the pre-ruling
        one, and its two pids ARE the finding: `from=` the vessel the recording
        named, `to=` the vessel standing on the spot. The header declares the rest
        of the line a SOFT pin (field order and name rendering are predicted, and
        `RouteEndpoint` carries no vessel name at all), so this cell asserts
        exactly the part that may never be loosened."""
        required = self._required(self.RVR18)
        self.assertIn("Route endpoint transferred:", required,
                      "RVR-18 no longer pins the ruling's own line; without it "
                      "the lane is its own pre-ruling characterization")
        self.assertIn("from=%s" % self.ENDPOINT_PID, required)
        self.assertIn("to=%s" % self.SUBSTITUTE_PID, required)
        self.assertIn("step=proximity", required,
                      "the transfer must be attributed to the PROXIMITY step; a "
                      "pid-step transfer is a different branch of the ruling")

    def test_rvr18_pins_the_rebind_surviving_into_the_next_cycle(self):
        """The durability half. The rebind writes BOTH `vesselPersistentId` and
        `rootPartUId`, so cycle 1 resolves at the ROOT-PART step and never walks
        to proximity again; the `step=pid` spelling stays in the alternation
        because it is what fires if the resolved vessel exposes no root flightID,
        and the claim is identical either way. That token is also the
        constructive argument for "the transfer fires once" - the log-contract
        evaluator is regex-only and cannot count occurrences, so the single-shot
        claim has to rest on a positive token rather than on a forbid."""
        required = self._required(self.RVR18)
        self.assertIn("Endpoint resolved: step=", required)
        self.assertIn("root-part", required,
                      "the rebind stamps rootPartUId, so the root-part step is "
                      "the one that fires; pinning only step=pid would red on a "
                      "correct build")
        self.assertIn("pid=%s" % self.SUBSTITUTE_PID, required)

    def test_rvr18s_root_part_pin_is_the_transfer_targets_own_root_part_uid(self):
        """THE LITERAL THE RE-FLIGHT PINNED, tied back to the bytes. Cycle 1's
        `Endpoint resolved: step=root-part rootPartUId=<uid>` names the root part
        flightID the rebind stamped from the RESOLVED vessel, so the number in the
        token must be `A`'s own root part `uid` in the committed FLIGHTSTATE: the
        VESSEL node's `root` index into its PART list, and that PART's `uid`. A
        re-harvest that rebuilt `A` reds here rather than on a night flight, and a
        token naming some other vessel's root would be pinning a transfer onto the
        wrong craft - so the transport's root is asserted DIFFERENT as well."""
        required = self.spec[self.RVR18]["expectations"]["logContracts"]["required"]
        carriers = [t for t in required if "rootPartUId=" in t]
        self.assertEqual(1, len(carriers), carriers)
        match = re.search(r"rootPartUId=([0-9]+)", carriers[0])
        self.assertIsNotNone(match, carriers[0])
        pinned = match.group(1)

        def root_uid(pid):
            _name, span = self._vessel(pid)
            root = int(savepatch.get_value(self.lines, span, "root"))
            parts = savepatch.child_nodes(self.lines, span, "PART")
            self.assertLess(root, len(parts), pid)
            return savepatch.get_value(self.lines, parts[root], "uid")

        self.assertEqual(root_uid(self.SUBSTITUTE_PID), pinned,
                         "RVR-18 pins rootPartUId=%s but A's root part uid in the "
                         "fixture is %s" % (pinned, root_uid(self.SUBSTITUTE_PID)))
        self.assertNotEqual(root_uid(self.TRANSPORT_PID), pinned,
                            "the pinned root is the TRANSPORT's - the token would "
                            "be green on a transfer onto the route's own carrier")

    def test_rvr18s_routes_facet_reads_the_transfer_target(self):
        """The BYTES-side witness, and the one reading that flips with the ruling.
        The 2026-09-03 census measured `destinationVesselPids: ['2123618197']` -
        the deleted vessel - which is exactly the "recorded in the log and nowhere
        else" finding the ruling answered. A rebind that logged but did not
        persist would still read the old pid, and no `logContract` can catch that
        (they read KSP.log, never the produced save)."""
        pids = self.spec[self.RVR18]["expectations"]["routes"].get(
            "destinationVesselPids")
        self.assertEqual([self.SUBSTITUTE_PID], pids)

    def test_rvr18_forbids_transferring_onto_its_own_transport(self):
        """The transport is a LIVE candidate on RVR-18 too (16.42 m, well inside
        the radius); it merely loses on distance. So the exclusion has to hold
        here as well, and the lane says so."""
        forbidden = self._forbidden(self.RVR18)
        self.assertIn("to=%s" % self.TRANSPORT_PID, forbidden)
        self.assertIn("dest=B pid=%s" % self.TRANSPORT_PID, forbidden)

    # -- RVR-19: the transport is the only candidate ----------------------

    def test_the_transport_pid_is_the_builders_active_vessel(self):
        """`TRANSPORT_PID` is not an independent spelling: it must be the save's
        `activeVessel` AND the dock window's transport member, or every RVR-19
        claim about "the route's own transport" is about some other craft."""
        self.assertEqual(self.TRANSPORT_PID, self.builder.ACTIVE_VESSEL_PID)
        self.assertEqual(self.TRANSPORT_PID, self.builder.DOCK_MEMBER_VESSEL_PID)
        vessels = savepatch.flightstate_vessels(self.lines)
        active = savepatch._active_vessel_index(self.lines)
        self.assertEqual(self.TRANSPORT_PID, vessels[active][1])
        self.assertEqual(self.builder.ACTIVE_VESSEL_NAME, vessels[active][0])

    def test_rvr19_declares_exactly_the_two_removals(self):
        entries = self._live_state(self.RVR19)
        self.assertEqual(sorted([int(self.ENDPOINT_PID), int(self.SUBSTITUTE_PID)]),
                         sorted(entries))
        for pid in (self.ENDPOINT_PID, self.SUBSTITUTE_PID):
            entry = entries[int(pid)]
            self.assertTrue(entry.get("remove"), pid)
            # `remove = true` is exclusive with both other keys (the validator
            # refuses the combination); asserting it here says the lane MEANT a
            # bare deletion rather than relying on that refusal.
            self.assertNotIn("resources", entry)
            self.assertNotIn("inventory", entry)
        # And the transport is NOT among them: deleting it would delete the
        # focused vessel and there would be no scene to measure.
        self.assertNotIn(int(self.TRANSPORT_PID), entries)

    def test_rvr19s_removals_are_both_after_the_active_vessel(self):
        """Both RVR-19 removals sit AFTER `activeVessel`, so neither re-points
        the focus (`savepatch._remove_vessel` decrements it after an earlier
        removal and refuses the focused vessel). With TWO removals this has to hold
        for both, in either application order - and it does trivially, because
        neither deletion moves an index at or below the active one."""
        vessels = savepatch.flightstate_vessels(self.lines)
        active = savepatch._active_vessel_index(self.lines)
        for pid in (self.ENDPOINT_PID, self.SUBSTITUTE_PID):
            index = [i for i, (_n, vpid, _s) in enumerate(vessels)
                     if vpid == pid][0]
            self.assertGreater(index, active,
                               "removing pid %s at index %d would re-point "
                               "activeVessel %d" % (pid, index, active))

    def test_rvr19_leaves_only_the_transport_as_a_candidate(self):
        """THE LANE'S WHOLE INSTRUMENT, recomputed. After both removals every
        remaining FLIGHTSTATE vessel except the transport is ORBITING, and
        `RouteEndpointResolver.IsSurfaceSituation` admits only LANDED / SPLASHED /
        PRELAUNCH - so the proximity search has EXACTLY ONE candidate and it is
        the route's own transport. If a re-harvest parks a fourth craft anywhere
        on Kerbin's surface this cell reds, and it must: the lane would then be
        measuring a transfer onto that craft rather than a refusal."""
        removed = {self.ENDPOINT_PID, self.SUBSTITUTE_PID}
        candidates = []
        for name, vpid, span in savepatch.flightstate_vessels(self.lines):
            if vpid in removed:
                continue
            if savepatch.get_value(self.lines, span, "sit") in self.SURFACE_SITUATIONS:
                candidates.append((vpid, name))
        self.assertEqual([(self.TRANSPORT_PID, self.builder.ACTIVE_VESSEL_NAME)],
                         candidates,
                         "RVR-19 needs the transport to be the SOLE surface "
                         "candidate; the save offers %r" % (candidates,))

    def test_rvr19s_sole_candidate_is_well_inside_the_radius(self):
        """And it is not refused for being too far away. The transport sits
        ~16 m from the recorded dock point, hundreds of metres inside
        `SurfaceProximityRadiusMeters`, so `no-vessel-within-radius` cannot be
        what produces the refusal - only the transport exclusion can. Without
        this margin the lane would pass for the wrong reason."""
        keys = self._endpoint_at_dock()
        _name, span = self._vessel(self.TRANSPORT_PID)
        distance = self._surface_distance_m(
            float(keys["latitude"]), float(keys["longitude"]), float(keys["altitude"]),
            float(savepatch.get_value(self.lines, span, "lat")),
            float(savepatch.get_value(self.lines, span, "lon")),
            float(savepatch.get_value(self.lines, span, "alt")))
        self.assertLess(distance, self.PROXIMITY_RADIUS_M / 4.0,
                        "the transport is %.2f m from the recorded endpoint; "
                        "RVR-19's refusal would be ambiguous with a "
                        "no-vessel-within-radius miss" % distance)

    def test_rvr19_requires_the_refusal_and_the_endpoint_lost_hold(self):
        required = self._required(self.RVR19)
        self.assertIn("Endpoint proximity step: resolved=0", required,
                      "without `resolved=0` the lane does not assert the search "
                      "refused; it is the only token nothing but the exclusion "
                      "can produce on these bytes")
        self.assertIn("transport excluded: skipped=1 reason=route-own-transport",
                      required,
                      "`resolved=0` alone is also what an EMPTY candidate list "
                      "prints; the exclusion's own line is what attributes the "
                      "miss to the transport rule")
        self.assertIn("BLOCKED kind=EndpointLost", required)
        self.assertIn("hold recorded kind=EndpointLost", required)
        self.assertIn("hold kind=EndpointLost", required,
                      "the armed pause must be shown to have been CONSUMED by "
                      "this kind; a postponement hold would keep the arm")

    def test_rvr19s_hold_reason_is_the_exclusion_token_not_the_generic_miss(self):
        """`CheckEligibility` builds `stop-{i}-{epReason}`, so the hold carries
        the resolver's own reason verbatim. `no-surface-candidate` is the
        PRE-EXISTING token for a search that had nothing to look at and still
        fires unchanged when nothing was excluded, so a hold naming it here would
        mean the exclusion is not what refused - the lane would be green for the
        wrong reason. Both emitters of the reason are checked, because they are
        two different files (`RouteOrchestrator`'s BLOCKED line and
        `Route.RecordHold`'s) and a partial re-pin would leave one stale."""
        required = self.spec[self.RVR19]["expectations"]["logContracts"]["required"]
        token = "stop-0-no-candidate-after-transport-exclusion"
        carriers = [t for t in required if token in t]
        self.assertEqual(2, len(carriers),
                         "expected the BLOCKED line and the hold line to name %r; "
                         "got %r" % (token, carriers))
        self.assertTrue(any("BLOCKED kind=EndpointLost reason=" + token in t
                            for t in carriers), carriers)
        self.assertTrue(any("hold recorded kind=EndpointLost detail=" + token in t
                            for t in carriers), carriers)
        self.assertNotIn("no-surface-candidate", "\n".join(required))

    def test_rvr19_forbids_the_transfer_and_the_pre_ruling_reading(self):
        """Both directions of the guard. The bare event name is forbidden because
        there is no legal target at all on this lane; the specific
        `resolved=1 pid=<transport>` forbid is what makes an un-upgraded
        automation DLL fail LOUDLY instead of quietly re-measuring the old
        behaviour."""
        forbidden = self._forbidden(self.RVR19)
        self.assertIn("Route endpoint transferred", forbidden)
        self.assertIn("Endpoint proximity step: resolved=1 pid=%s"
                      % self.TRANSPORT_PID, forbidden)
        for token in ("Delivery write:", "Inventory store:",
                      "BLOCKED kind=DestinationFull"):
            self.assertIn(token, forbidden,
                          "RVR-19 must FORBID %r - gate 5 fails first, so nothing "
                          "downstream may run" % token)

    def test_rvr19s_routes_facet_keeps_the_recorded_pid(self):
        """A REFUSED transfer must leave the persisted stop exactly as the
        recording wrote it. This is the mirror of RVR-18's facet and the pair is
        the whole ruling in the BYTES: one flips, one does not."""
        pids = self.spec[self.RVR19]["expectations"]["routes"].get(
            "destinationVesselPids")
        self.assertEqual([self.ENDPOINT_PID], pids)
        self.assertEqual(
            0, self.spec[self.RVR19]["expectations"]["routes"]["completedCycles"]["max"],
            "a lane that blocks at gate 5 cannot complete a cycle")

    # -- the identity the transport exclusion matches on ------------------

    def _transport_tree_recordings(self):
        """(treeOrder, recordingId, vesselPersistentId, recordedVesselGuid) for
        the TRANSPORT tree's recordings, tree-order ascending."""
        scn = savepatch.parsek_scenario_node(self.lines)
        self.assertIsNotNone(scn, "the fixture carries no ParsekScenario node")
        rows = []
        for tree in savepatch.child_nodes(self.lines, scn, "RECORDING_TREE"):
            # Identified by its ROOT RECORDING id rather than by a tree-id key:
            # the builder pins the root, and the root is the transport's launch.
            if (savepatch.get_value(self.lines, tree, "rootRecordingId")
                    != self.builder.TRANSPORT_TREE_RECORDING_IDS[0]):
                continue
            recs = savepatch.child_nodes(self.lines, tree, "RECORDING")
            ids = [savepatch.get_value(self.lines, r, "recordingId") for r in recs]
            for rec, rid in zip(recs, ids):
                rows.append((
                    int(savepatch.get_value(self.lines, rec, "treeOrder")),
                    rid,
                    savepatch.get_value(self.lines, rec, "vesselPersistentId"),
                    savepatch.get_value(self.lines, rec, "recordedVesselGuid")))
        self.assertTrue(rows, "the transport tree was not found by its root id")
        rows.sort()
        return rows

    def test_the_route_sources_are_the_transports_own_same_launch_recordings(self):
        """THE IDENTITY THE EXCLUSION MATCHES ON, from the bytes. The transport
        exclusion is `VesselLaunchIdentity`-style - guid first, craft-baked pid
        only as a fallback - against the route's `SourceRefs`, and
        `BuildRouteSourceRefs` takes the `[root..dock]` member prefix (which is
        why every lane in this family measures `sourceRefs = 2`). So the first
        `sourceRefs` recordings in tree order must all be the TRANSPORT's, and
        their `recordedVesselGuid` must be live `B`'s FLIGHTSTATE `pid` guid, or
        RVR-19's refusal is a pid-fallback guess rather than the strong form."""
        want = self.spec[self.RVR19]["expectations"]["routes"]["sourceRefs"]["max"]
        rows = self._transport_tree_recordings()
        self.assertGreaterEqual(len(rows), want)
        _name, span = self._vessel(self.TRANSPORT_PID)
        live_guid = savepatch.get_value(self.lines, span, "pid")
        self.assertTrue(live_guid, "vessel B carries no FLIGHTSTATE pid guid")
        for order, rid, vpid, guid in rows[:want]:
            self.assertEqual(self.TRANSPORT_PID, vpid,
                             "source-set member %s (treeOrder %d) is not the "
                             "transport's recording" % (rid, order))
            self.assertEqual(live_guid, guid,
                             "source-set member %s records launch guid %r but "
                             "live B is %r - the exclusion would fall back to "
                             "the craft-baked pid, which is a different (weaker) "
                             "claim than this lane's header makes"
                             % (rid, guid, live_guid))

    def test_the_transfer_target_is_a_different_launch_from_the_transport(self):
        """The mirror direction, and the reason RVR-18 can transfer at all. If
        `A` shared the transport's launch identity the exclusion would capture it
        and RVR-18 would red on its own `BLOCKED kind=EndpointLost` forbid."""
        _bname, bspan = self._vessel(self.TRANSPORT_PID)
        _aname, aspan = self._vessel(self.SUBSTITUTE_PID)
        self.assertNotEqual(savepatch.get_value(self.lines, bspan, "pid"),
                            savepatch.get_value(self.lines, aspan, "pid"))
        self.assertNotEqual(self.TRANSPORT_PID, self.SUBSTITUTE_PID)

    def test_the_child_recording_that_would_widen_the_source_set_is_last(self):
        """THE NEAR MISS, recorded because it is one source-set change away from
        flipping RVR-18. The transport tree's LAST recording in tree order is
        `A`'s undock CHILD and it carries NO `recordedVesselGuid` at all, so a
        change that widened the source set past the dock would fall to a pid-only
        match and start excluding `A` - RVR-18 would then red on
        `BLOCKED kind=EndpointLost`. This cell pins that it is currently OUTSIDE
        the `[root..dock]` prefix, so the red would be a real finding rather than
        a stale pin."""
        want = self.spec[self.RVR18]["expectations"]["routes"]["sourceRefs"]["max"]
        rows = self._transport_tree_recordings()
        tail = [r for r in rows[want:] if r[2] == self.SUBSTITUTE_PID]
        self.assertEqual(1, len(tail),
                         "expected exactly one non-source recording carrying the "
                         "transfer target's pid; got %r" % (rows,))
        self.assertEqual(rows[-1], tail[0],
                         "the transfer target's recording is no longer the last "
                         "member of the transport tree")
        self.assertIsNone(tail[0][3],
                          "that recording now carries a launch guid; re-read the "
                          "source-set derivation in RVR-18's and RVR-19's headers")

    def test_the_two_ruling_lanes_disagree_on_exactly_the_facet_that_moves(self):
        """The pair, stated as one assertion. RVR-18 and RVR-19 stage the SAME
        first removal and pin the SAME structure; the transfer is the only thing
        between them, so their `destinationVesselPids` must differ and must be
        each other's alternative."""
        got = {name: self.spec[name]["expectations"]["routes"]
               ["destinationVesselPids"]
               for name in (self.RVR18, self.RVR19)}
        self.assertNotEqual(got[self.RVR18], got[self.RVR19])
        self.assertEqual({tuple([self.SUBSTITUTE_PID]), tuple([self.ENDPOINT_PID])},
                         {tuple(v) for v in got.values()})

    # -- every matrix lane -----------------------------------------------

    def test_every_matrix_lane_drives_rvr2s_steps(self):
        """The matrix design: the driver is the CONTROL and the liveState block is
        the variable. A lane that quietly changed a step would be measuring
        something RVR-2's green run does not underwrite. RVR-16 drives RVR-2's steps;
        RVR-18 and RVR-19 stop after two runs and keep the cargo settings as created,
        so for them the comparison drops the third `send-once` + `TimeJump` pair and
        the two `cargo` steps."""
        base = load_toml(os.path.join(SCENARIOS_DIR, "RVR-2-rover-route-create.toml"))["driver"]["steps"]
        third = len(base) - 4
        self.assertEqual(["RouteCommand", "TimeJump", "SaveGame", "FlushAndQuit"],
                         [s["cmd"] for s in base[third:]])
        self.assertEqual("send-once", base[third]["args"]["action"])
        self.assertEqual("2800", base[third + 1]["args"]["ut"])
        whole = base
        short = [s for s in base[:third] + base[third + 2:]
                 if s.get("args", {}).get("action") != "cargo"]
        self.assertEqual(len(whole) - 4, len(short))
        for name in self.MATRIX:
            base = whole if name == self.RVR16 else short
            steps = self.spec[name]["driver"]["steps"]
            self.assertEqual(len(base), len(steps), name)
            for want, got in zip(base, steps):
                self.assertEqual(want["cmd"], got["cmd"], name)
                if want["cmd"] == "RouteCommand":
                    self.assertEqual(want["args"]["action"], got["args"]["action"],
                                     name)
                if want["cmd"] == "TimeJump":
                    self.assertEqual(want["args"]["ut"], got["args"]["ut"], name)

    def test_every_matrix_lane_arms_routes_and_structure(self):
        """Each declares `[expectations.routes]` and
        `[expectations.recordings.structure]`. `routes` was ARMED 2026-09-10
        (wave package A2) on all three, each off its own reading run on the wave
        DLL whose facets matched every declared window, with its own
        `ARMED_ALLOWLIST` entry - `test_hlib` reds if one is armed without it.
        `recordings.structure` was ARMED 2026-09-27 on all three, each off its
        own reading on current code (every window met), with the inversion run
        offline against each produced save.

        PARSED, not text-scanned: the headers use the word "gating" in prose,
        and a substring scan would read prose as a key."""
        for name in self.MATRIX:
            expectations = self.spec[name]["expectations"]
            routes = expectations.get("routes") or {}
            structure = (expectations.get("recordings") or {}).get("structure") or {}
            self.assertTrue(routes, "%s declares no routes block at all" % name)
            self.assertTrue(structure,
                            "%s declares no recordings.structure block at all" % name)
            self.assertIs(True, routes.get("gating"),
                          "%s: routes must stay ARMED" % name)
            self.assertIs(True, structure.get("gating"),
                          "%s: recordings.structure must stay ARMED" % name)

    def test_no_matrix_lane_arms_render_composition_capture(self):
        for name in self.MATRIX:
            self.assertNotIn("[expectations.renderComposition]", self.text[name])
            self.assertNotIn("ExportRenderManifest", self.text[name])

    def test_every_matrix_lane_declares_the_same_structure_reading(self):
        """One committed payload, three FLIGHTSTATE stagings: `savepatch` may not
        touch the Parsek payload, so the structure facet is the SAME reading on
        all three and a lane that quietly moved one would be claiming its live
        edit reached the recordings."""
        base = self.spec[self.RVR16]["expectations"]["recordings"]["structure"]
        for name in self.MATRIX:
            self.assertEqual(
                base, self.spec[name]["expectations"]["recordings"]["structure"],
                "%s declares a different structure reading than RVR-16 over the "
                "same committed payload" % name)


if __name__ == "__main__":
    unittest.main()
