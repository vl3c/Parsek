"""Unit tests for saveparse.py, the pure M-C2/R9 save-parse verifier core.

Runnable with the stdlib runner only (NO pytest, NO KSP, NO network)::

    python -m unittest discover -s harness/lib

Two test corpora, deliberately:

1. The COMMITTED fixture saves under harness/fixtures/saves/ - real
   Parsek-shaped .sfs text staged into every live run. Their structural counts
   are PINNED EXACTLY (which fixtures carry the spliced inert ParsekScenario
   node, and that every one of them carries zero trees / staging rows), so a
   fixture edit that changes the parse surface reds HERE, not on the next
   nightly. The rich tree/RP payloads (rewind-b9) are injected at stage time by
   `dotnet test --filter InjectRewindB9` and are NOT committed as saves, which
   is why corpus 2 exists.

2. PRODUCTION-SHAPED synthetic text, authored against the C# writers
   (ParsekScenario.SaveRewindStagingState, RecordingTree.Save,
   RecordingTreeRecordCodec.SaveRecordingInto, RewindPoint.SaveInto,
   RecordingSupersedeRelation.SaveInto, LedgerTombstone.SaveInto,
   ChildSlot.SaveInto) and the RewindB9Fixture / ScenarioWriter injected shape
   (ids b9-stack-root / b9-upper-b / b9-booster-a / rp_b9_root). Every load-
   bearing writer quirk is exercised: numeric BRANCH_POINT.type (so
   VesselSwitchContinuation is `type = 8`), name-string mergeState with the
   Immutable default OMITTED, absent staging parents meaning zero rows, POINT
   (not ENTRY) as the RewindPoints child, duplicate parentId/childId keys as
   data, and the isActive/isPending tree markers.

Plus the adversarial mutations a hand-edited or torn file produces: truncated
text, unbalanced braces, duplicated ids, duplicated ParsekScenario nodes,
missing nodes. The binding property throughout: a file that cannot be parsed
must NEVER read as "zero rows" (parsed=False, and with a block declared the
evaluator raises a named mismatch).
"""

import functools
import gzip
import importlib.util
import os
import re
import unittest

import saveparse
from _fixture_corpus import load_toml

LIB_DIR = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(LIB_DIR)
FIXTURE_SAVES_DIR = os.path.join(HARNESS_ROOT, "fixtures", "saves")
SCENARIOS_DIR = os.path.join(HARNESS_ROOT, "scenarios")
TOOLS_DIR = os.path.join(HARNESS_ROOT, "tools")

# `observed_routes_facets` over a save carrying NO route surface at all. Spelled
# out rather than derived so a facet KEY that silently disappeared (or arrived)
# reds here: a fixture map full of `{}` would agree with any shape.
NO_ROUTES_FACET = {
    "count": 0, "dormant": 0, "stops": 0, "sourceRefs": 0,
    "completedCycles": 0, "skippedCycles": 0, "codecRejects": 0, "unparsed": 0,
    "unknownStatuses": 0, "unknownConnectionKinds": 0,
    "statuses": {}, "connectionKinds": {},
    "originBodies": {}, "destinationBodies": {}, "holdKinds": {},
    "ids": [], "destinationVesselPids": [],
    "dismissedCandidates": 0, "promptedCandidates": 0,
}


def _read(path):
    with open(path, "r", encoding="utf-8", errors="replace") as fh:
        return fh.read()


@functools.lru_cache(maxsize=None)
def _committed_snapshot(path):
    """The parsed snapshot (frozen) of one committed fixture save, parsed once: three
    sweeps read every fixture."""
    return saveparse.parse_parsek_scenario(_read(path))


def load_spec(name):
    """One committed scenario spec, so a cell can assert against the REAL
    declared window rather than a literal of its own (which would stay green
    when the committed spec drifts)."""
    return load_toml(os.path.join(SCENARIOS_DIR, name))


# ---------------------------------------------------------------------------
# Production-shaped synthetic corpus (corpus 2). Shapes pinned against the C#
# writers; ids from RewindB9Fixture / ScenarioWriter so the text models exactly
# what an injected rewind-b9 save carries after an S4.1-style merge.
# ---------------------------------------------------------------------------

B9_MERGED_SFS = """\
GAME
{
	version = 1.12.5
	Title = gloops-airshow
	SCENARIO
	{
		name = DiscoverableObjects
		scene = 7, 8, 5
	}
	SCENARIO
	{
		name = ParsekScenario
		scene = 7, 5, 8, 6
		missionHideArchived = False
		gameStateEventCount = 1
		RECORDING_TREE
		{
			id = tree-b9-stack-root
			treeName = B9 Stack
			rootRecordingId = b9-stack-root
			treeFormatVersion = 0
			recordingSchemaGeneration = 4
			RECORDING
			{
				recordingId = b9-stack-root
				vesselName = B9 Stack
				treeId = tree-b9-stack-root
				vesselPersistentId = 200001
				recordingFormatVersion = 1
				recordingSchemaGeneration = 4
				loopPlayback = False
				loopIntervalSeconds = 0
				lastResIdx = -1
				pointCount = 5
				recordingGroup = Rewind-B9
			}
			RECORDING
			{
				recordingId = b9-upper-b
				vesselName = B9 Upper B
				treeId = tree-b9-stack-root
				vesselPersistentId = 200002
				recordedVesselGuid = 7bfa0000-0000-0000-0000-00000000b9ab
				terminalState = 0
				recordingFormatVersion = 1
				recordingSchemaGeneration = 4
				loopPlayback = False
				loopIntervalSeconds = 0
				lastResIdx = -1
				pointCount = 3
				recordingGroup = Rewind-B9
			}
			RECORDING
			{
				recordingId = b9-booster-a
				vesselName = B9 Booster A
				treeId = tree-b9-stack-root
				vesselPersistentId = 200003
				terminalState = 4
				terrainHeightAtEnd = 75
				recordingFormatVersion = 1
				recordingSchemaGeneration = 4
				loopPlayback = False
				loopIntervalSeconds = 0
				lastResIdx = -1
				pointCount = 4
				recordingGroup = Rewind-B9
			}
			RECORDING
			{
				recordingId = b9-booster-refly
				vesselName = B9 Booster A
				treeId = tree-b9-stack-root
				vesselPersistentId = 200004
				terminalState = 4
				recordingFormatVersion = 1
				recordingSchemaGeneration = 4
				loopPlayback = False
				loopIntervalSeconds = 0
				lastResIdx = -1
				pointCount = 9
				mergeState = CommittedProvisional
			}
			BRANCH_POINT
			{
				id = bp_b9_root
				ut = 81.159999999999638
				type = 0
				parentId = b9-stack-root
				childId = b9-upper-b
				childId = b9-booster-a
				splitCause = DECOUPLE
				rewindPointId = rp_b9_root
			}
			BRANCH_POINT
			{
				id = bp_b9_switch
				ut = 141.15999999999964
				type = 8
				parentId = b9-upper-b
				childId = b9-booster-refly
			}
		}
		REWIND_POINTS
		{
			POINT
			{
				rewindPointId = rp_b9_root
				branchPointId = bp_b9_root
				ut = 81.159999999999638
				quicksaveFilename = rp_b9_root.sfs
				sessionProvisional = True
				focusSlotIndex = 0
				CHILD_SLOT
				{
					slotIndex = 0
					originChildRecordingId = b9-upper-b
					controllable = True
				}
				CHILD_SLOT
				{
					slotIndex = 1
					originChildRecordingId = b9-booster-a
					controllable = True
				}
				PID_SLOT_MAP
				{
					pid = 3049371
					slot = 0
				}
			}
		}
		RECORDING_SUPERSEDES
		{
			ENTRY
			{
				relationId = rsr_0123456789abcdef0123456789abcdef
				oldRecordingId = b9-booster-a
				newRecordingId = b9-booster-refly
				ut = 81.159999999999638
				createdRealTime = 2026-07-30T09:40:00Z
			}
		}
		LEDGER_TOMBSTONES
		{
			ENTRY
			{
				tombstoneId = tomb_0123456789abcdef0123456789abcdef
				actionId = act_0123456789abcdef0123456789abcdef
				retiringRecordingId = b9-booster-a
				ut = 81.159999999999638
			}
		}
		RECORDING_REWIND_RETIREMENTS
		{
			ENTRY
			{
				retirementId = rrt_0123456789abcdef0123456789abcdef
				recordingId = b9-booster-a
				restoredRecordingId =
				sourceSupersedeRelationId = rsr_0123456789abcdef0123456789abcdef
				rewindUT = 81.159999999999638
				createdUT = 141.15999999999964
				reason = rewound-out-supersede-old-side
			}
		}
	}
	FLIGHTSTATE
	{
		version = 1.12.5
		UT = 21.159999999999638
	}
}
"""

# An in-flight save: one committed tree, one ACTIVE tree, one PENDING tree.
THREE_TREE_SFS = """\
GAME
{
	SCENARIO
	{
		name = ParsekScenario
		gameStateEventCount = 0
		RECORDING_TREE
		{
			id = tree-committed
			treeName = Done
			rootRecordingId = rec-committed
			treeFormatVersion = 0
			recordingSchemaGeneration = 4
			RECORDING
			{
				recordingId = rec-committed
				vesselName = Done
				vesselPersistentId = 1
				terminalState = 1
				recordingFormatVersion = 1
				recordingSchemaGeneration = 4
				loopPlayback = False
				loopIntervalSeconds = 0
				lastResIdx = -1
				pointCount = 2
			}
		}
		RECORDING_TREE
		{
			id = tree-live
			treeName = Live
			rootRecordingId = rec-live
			treeFormatVersion = 0
			recordingSchemaGeneration = 4
			isActive = True
			RECORDING
			{
				recordingId = rec-live
				vesselName = Live
				vesselPersistentId = 2
				recordingFormatVersion = 1
				recordingSchemaGeneration = 4
				loopPlayback = False
				loopIntervalSeconds = 0
				lastResIdx = -1
				pointCount = 1
				mergeState = NotCommitted
			}
		}
		RECORDING_TREE
		{
			id = tree-stash
			treeName = Stash
			rootRecordingId = rec-stash
			treeFormatVersion = 0
			recordingSchemaGeneration = 4
			isPending = True
			RECORDING
			{
				recordingId = rec-stash
				vesselName = Stash
				vesselPersistentId = 3
				isDebris = True
				parentAnchorRecordingId = rec-live
				recordingFormatVersion = 1
				recordingSchemaGeneration = 4
				loopPlayback = False
				loopIntervalSeconds = 0
				lastResIdx = -1
				pointCount = 1
				mergeState = NotCommitted
			}
		}
	}
}
"""


class SfsTextParserTests(unittest.TestCase):
    """The generic ConfigNode-text layer: KSP's exact output shape parses, and
    every malformation is a DEFINED fault, never an exception or a silent
    empty tree."""

    def test_values_children_and_duplicate_keys(self):
        res = saveparse.parse_sfs(
            "NODE\n{\n\ta = 1\n\ta = 2\n\tempty = \n\tCHILD\n\t{\n\t\tb = x\n\t}\n}\n")
        self.assertTrue(res.ok)
        node = res.root.first("NODE")
        self.assertEqual("1", node.value("a"))          # first-wins read
        self.assertEqual(["1", "2"], node.values_named("a"))  # duplicates are data
        self.assertEqual("", node.value("empty"))
        self.assertEqual("x", node.first("CHILD").value("b"))

    def test_single_line_open_and_comments_tolerated(self):
        res = saveparse.parse_sfs("// header comment\nNODE {\n\tk = v\n}\n")
        self.assertTrue(res.ok)
        self.assertEqual("v", res.root.first("NODE").value("k"))

    def test_inline_empty_node_form(self):
        # The smoke-test staged fixture writes exactly "GAME { }" - ConfigNode's
        # PreFormatConfig splits braces onto their own tokens, so must we.
        res = saveparse.parse_sfs("GAME { }\n")
        self.assertTrue(res.ok, res.error)
        self.assertEqual(["GAME"], [n.name for n in res.root.nodes])
        self.assertEqual([], res.root.first("GAME").nodes)

    def test_empty_text_parses_to_empty_root(self):
        res = saveparse.parse_sfs("")
        self.assertTrue(res.ok)
        self.assertEqual([], res.root.nodes)

    def test_value_containing_equals_keeps_tail(self):
        res = saveparse.parse_sfs("NODE\n{\n\tk = a = b\n}\n")
        self.assertEqual("a = b", res.root.first("NODE").value("k"))

    def test_truncated_file_is_a_parse_fault(self):
        # Cut B9_MERGED_SFS mid-node: unclosed braces must red the parse, never
        # read as fewer rows.
        truncated = B9_MERGED_SFS[: len(B9_MERGED_SFS) // 2]
        res = saveparse.parse_sfs(truncated)
        self.assertFalse(res.ok)
        self.assertIn("unclosed", res.error)

    def test_unbalanced_close_is_a_parse_fault(self):
        res = saveparse.parse_sfs("NODE\n{\n}\n}\n")
        self.assertFalse(res.ok)
        self.assertIn("unbalanced close", res.error)

    def test_brace_without_name_is_a_parse_fault(self):
        res = saveparse.parse_sfs("{\n\tk = v\n}\n")
        self.assertFalse(res.ok)
        self.assertIn("brace without node name", res.error)

    def test_dangling_name_is_a_parse_fault(self):
        res = saveparse.parse_sfs("NODE\n{\n\tk = v\n}\nORPHAN\n")
        self.assertFalse(res.ok)
        self.assertIn("dangling node name", res.error)


class B9SnapshotTests(unittest.TestCase):
    """The production-shaped merged-B9 text: every surface extracted, exact
    ids/counts pinned."""

    @classmethod
    def setUpClass(cls):
        cls.snap = saveparse.parse_parsek_scenario(B9_MERGED_SFS)

    def test_parsed_and_found(self):
        self.assertTrue(self.snap.parsed)
        self.assertEqual("", self.snap.error)
        self.assertTrue(self.snap.scenario_found)

    def test_tree_topology(self):
        self.assertEqual(1, len(self.snap.trees))
        tree = self.snap.trees[0]
        self.assertEqual("tree-b9-stack-root", tree.tree_id)
        self.assertEqual("b9-stack-root", tree.root_recording_id)
        self.assertTrue(tree.is_committed)
        self.assertEqual(4, tree.schema_generation)
        self.assertEqual(
            ["b9-stack-root", "b9-upper-b", "b9-booster-a", "b9-booster-refly"],
            [r.recording_id for r in tree.recordings])

    def test_terminal_states(self):
        by_id = {r.recording_id: r for r in self.snap.recordings}
        self.assertIsNone(by_id["b9-stack-root"].terminal_state)   # key absent
        self.assertEqual(0, by_id["b9-upper-b"].terminal_state)    # Orbiting
        self.assertEqual(4, by_id["b9-booster-a"].terminal_state)  # Destroyed
        self.assertEqual("Orbiting", saveparse.terminal_state_name(0))
        self.assertEqual("Destroyed", saveparse.terminal_state_name(4))
        # 8 = Disassembled, appended 2026-09-06 as a purely additive enum member
        # (no schema-generation bump). No committed fixture can carry it yet -
        # there is no live driver for the EVA-construction pocket - so the
        # vocabulary is pinned directly rather than through a snapshot.
        self.assertEqual("Disassembled", saveparse.terminal_state_name(8))
        self.assertEqual(9, len(saveparse.TERMINAL_STATE_NAMES))
        # An enum member this parse does not know must still surface as itself.
        self.assertEqual("9", saveparse.terminal_state_name(9))

    def test_merge_state_default_is_immutable_when_omitted(self):
        # The writer OMITS mergeState = Immutable (the default); absence must
        # decode as Immutable, and the written name-string form must survive.
        by_id = {r.recording_id: r for r in self.snap.recordings}
        self.assertEqual("Immutable", by_id["b9-booster-a"].merge_state)
        self.assertEqual("CommittedProvisional", by_id["b9-booster-refly"].merge_state)

    def test_branch_points_numeric_types_and_duplicate_child_ids(self):
        bps = self.snap.branch_points
        self.assertEqual(2, len(bps))
        split = bps[0]
        self.assertEqual("bp_b9_root", split.bp_id)
        self.assertEqual(0, split.bp_type)  # Undock - numeric on disk
        self.assertEqual(("b9-upper-b", "b9-booster-a"), split.child_ids)
        self.assertEqual("rp_b9_root", split.rewind_point_id)
        switch = bps[1]
        self.assertEqual(8, switch.bp_type)
        self.assertEqual("VesselSwitchContinuation",
                         saveparse.branch_type_name(switch.bp_type))

    def test_supersede_rows(self):
        self.assertEqual(1, len(self.snap.supersedes))
        row = self.snap.supersedes[0]
        self.assertEqual("rsr_0123456789abcdef0123456789abcdef", row.relation_id)
        self.assertEqual("b9-booster-a", row.old_recording_id)
        self.assertEqual("b9-booster-refly", row.new_recording_id)
        self.assertAlmostEqual(81.16, row.ut, places=2)

    def test_tombstone_rows(self):
        self.assertEqual(1, len(self.snap.tombstones))
        row = self.snap.tombstones[0]
        self.assertEqual("tomb_0123456789abcdef0123456789abcdef", row.tombstone_id)
        self.assertEqual("act_0123456789abcdef0123456789abcdef", row.action_id)
        self.assertEqual("b9-booster-a", row.retiring_recording_id)

    def test_rewind_retirement_rows(self):
        self.assertEqual(1, len(self.snap.rewind_retirements))
        self.assertEqual("rewound-out-supersede-old-side",
                         self.snap.rewind_retirements[0].reason)

    def test_rewind_points_use_point_children(self):
        self.assertEqual(1, len(self.snap.rewind_points))
        rp = self.snap.rewind_points[0]
        self.assertEqual("rp_b9_root", rp.rewind_point_id)
        self.assertEqual("bp_b9_root", rp.branch_point_id)
        self.assertTrue(rp.session_provisional)
        self.assertFalse(rp.corrupted)
        self.assertEqual(2, rp.slot_count)  # CHILD_SLOTs only, not PID_SLOT_MAP

    def test_observed_facets_shape(self):
        obs = saveparse.observed_structure_facets(self.snap)
        self.assertEqual({"supersedeRows": 1, "tombstones": 1, "rewindPoints": 1,
                          "rewindRetirements": 1},
                         obs["rewind"])
        structure = obs["recordings"]["structure"]
        self.assertEqual(1, structure["trees"])
        self.assertEqual(1, structure["committedTrees"])
        self.assertEqual(4, structure["recordings"])
        self.assertEqual({"Orbiting": 1, "Destroyed": 2}, structure["terminalStates"])
        self.assertEqual({"Undock": 1, "VesselSwitchContinuation": 1},
                         structure["branchPoints"])
        self.assertEqual([], structure["duplicateRecordingIds"])

    def test_no_duplicate_recording_ids(self):
        self.assertEqual((), saveparse.duplicate_recording_ids(self.snap))


class TreeMarkerTests(unittest.TestCase):
    """isActive / isPending markers and the committed-tree default."""

    @classmethod
    def setUpClass(cls):
        cls.snap = saveparse.parse_parsek_scenario(THREE_TREE_SFS)

    def test_marker_classification(self):
        kinds = {t.tree_id: (t.is_active, t.is_pending, t.is_committed)
                 for t in self.snap.trees}
        self.assertEqual((False, False, True), kinds["tree-committed"])
        self.assertEqual((True, False, False), kinds["tree-live"])
        self.assertEqual((False, True, False), kinds["tree-stash"])

    def test_committed_tree_count_facet(self):
        structure = saveparse.observed_structure_facets(self.snap)["recordings"]["structure"]
        self.assertEqual(3, structure["trees"])
        self.assertEqual(1, structure["committedTrees"])

    def test_debris_and_anchor_fields(self):
        by_id = {r.recording_id: r for r in self.snap.recordings}
        stash = by_id["rec-stash"]
        self.assertTrue(stash.is_debris)
        self.assertEqual("rec-live", stash.parent_anchor_recording_id)
        self.assertIsNone(by_id["rec-live"].parent_anchor_recording_id)


class AdversarialMutationTests(unittest.TestCase):
    """Hand-mutated fixture text: missing nodes, duplicated ids, torn files.
    The binding property: a mutation is either an EXACT count change or a
    named parse fault - never a crash, never a silent zero."""

    def test_missing_staging_parents_mean_zero_rows(self):
        # Delete the whole RECORDING_SUPERSEDES / LEDGER_TOMBSTONES /
        # REWIND_POINTS / RECORDING_REWIND_RETIREMENTS blocks: the writer only
        # emits non-empty parents, so absence IS the zero-rows truth.
        text = B9_MERGED_SFS
        for parent in ("RECORDING_SUPERSEDES", "LEDGER_TOMBSTONES",
                       "REWIND_POINTS", "RECORDING_REWIND_RETIREMENTS"):
            self.assertIn(parent, text)
            start = text.index("\t\t%s\n" % parent)
            # Node body: name line + open brace ... matching close at same depth.
            open_idx = text.index("{", start)
            depth, i = 0, open_idx
            while i < len(text):
                if text[i] == "{":
                    depth += 1
                elif text[i] == "}":
                    depth -= 1
                    if depth == 0:
                        break
                i += 1
            text = text[:start] + text[i + 2:]  # drop through '}\n'
        snap = saveparse.parse_parsek_scenario(text)
        self.assertTrue(snap.parsed, snap.error)
        self.assertEqual(0, len(snap.supersedes))
        self.assertEqual(0, len(snap.tombstones))
        self.assertEqual(0, len(snap.rewind_points))
        self.assertEqual(0, len(snap.rewind_retirements))
        # The tree surface is untouched by the staging deletion.
        self.assertEqual(4, len(snap.recordings))

    def test_duplicated_recording_id_is_surfaced(self):
        text = B9_MERGED_SFS.replace("recordingId = b9-upper-b",
                                     "recordingId = b9-booster-a")
        snap = saveparse.parse_parsek_scenario(text)
        self.assertTrue(snap.parsed)
        self.assertEqual(("b9-booster-a",), saveparse.duplicate_recording_ids(snap))
        # ... and it reaches the run JSON via the observed facets, not just the
        # helper (adversarial-review finding 5).
        obs = saveparse.observed_structure_facets(snap)
        self.assertEqual(["b9-booster-a"],
                         obs["recordings"]["structure"]["duplicateRecordingIds"])

    def test_truncated_file_never_reads_as_zero_rows(self):
        truncated = B9_MERGED_SFS[: B9_MERGED_SFS.index("RECORDING_SUPERSEDES")]
        snap = saveparse.parse_parsek_scenario(truncated)
        self.assertFalse(snap.parsed)
        self.assertNotEqual("", snap.error)
        # And the evaluator names it rather than comparing counts:
        result = saveparse.evaluate_save_structure(
            {"rewind": {"supersedeRows": {"min": 1}}}, snap)
        self.assertEqual(1, len(result.mismatches))
        self.assertIn("save unreadable", result.mismatches[0])

    def test_duplicate_parsek_scenario_nodes_are_a_defined_fault(self):
        dup = B9_MERGED_SFS.replace(
            "\tFLIGHTSTATE",
            "\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t}\n\tFLIGHTSTATE", 1)
        snap = saveparse.parse_parsek_scenario(dup)
        self.assertFalse(snap.parsed)
        self.assertIn("2 ParsekScenario", snap.error)

    def test_no_parsek_scenario_node_is_clean_zero(self):
        snap = saveparse.parse_parsek_scenario("GAME\n{\n\tversion = 1.12.5\n}\n")
        self.assertTrue(snap.parsed)
        self.assertFalse(snap.scenario_found)
        self.assertEqual(0, len(snap.trees))

    def test_empty_or_whitespace_text_is_a_parse_fault(self):
        # Adversarial-review finding 1: a zero-byte / whitespace-only file is
        # what an interrupted save write leaves behind, and it is trivially
        # brace-balanced - it must NOT read as a clean all-zero parse (an armed
        # max = 0 window would PASS on a torn save).
        for text in ("", "   \n\t\n", "// only a comment\n", None):
            with self.subTest(text=repr(text)):
                snap = saveparse.parse_parsek_scenario(text)
                self.assertFalse(snap.parsed)
                self.assertIn("no top-level GAME node", snap.error)

    def test_non_save_text_is_a_parse_fault(self):
        snap = saveparse.parse_parsek_scenario("NODE\n{\n\tk = v\n}\n")
        self.assertFalse(snap.parsed)
        self.assertIn("no top-level GAME node", snap.error)

    def test_utf8_bom_is_stripped_not_faulted(self):
        # Round-2 NEW-1: KSP writes UTF-8 without BOM, but fixture .sfs files
        # are tool- and hand-authored (PowerShell 5.1 -Encoding UTF8 emits a
        # BOM by default). A BOM'd save must parse identically, not trip the
        # GAME-node fault with a misleading "empty or non-save text" reason.
        snap = saveparse.parse_parsek_scenario("\ufeff" + B9_MERGED_SFS)
        self.assertTrue(snap.parsed, snap.error)
        self.assertTrue(snap.scenario_found)
        self.assertEqual(4, len(snap.recordings))

    def test_unparseable_type_and_bools_degrade_defined(self):
        text = (B9_MERGED_SFS
                .replace("type = 0", "type = banana")
                .replace("sessionProvisional = True", "sessionProvisional = maybe"))
        snap = saveparse.parse_parsek_scenario(text)
        self.assertTrue(snap.parsed)
        bp = snap.branch_points[0]
        self.assertIsNone(bp.bp_type)
        # Unparseable numeric type buckets as "unparsed", never a crash.
        obs = saveparse.observed_structure_facets(snap)
        self.assertEqual(1, obs["recordings"]["structure"]["branchPoints"].get("unparsed"))
        # bool.TryParse failure keeps the default (True for sessionProvisional).
        self.assertTrue(snap.rewind_points[0].session_provisional)

    def test_unknown_future_terminal_state_surfaces_as_number(self):
        text = B9_MERGED_SFS.replace("terminalState = 4", "terminalState = 42", 1)
        snap = saveparse.parse_parsek_scenario(text)
        obs = saveparse.observed_structure_facets(snap)
        self.assertEqual(1, obs["recordings"]["structure"]["terminalStates"].get("42"))


class CommittedFixtureSweepTests(unittest.TestCase):
    """Corpus 1: every committed fixture save parses, and its structural counts
    are pinned EXACTLY. Twenty-one fixtures carry a ParsekScenario node (a flyable
    template MUST, or the FLIGHT route records nothing - see
    `test_every_node_less_fixture_is_vessel_less`); six carry none - the three
    fresh-* templates, `strategy-career` (which is `fresh-career` plus a reputation
    seed), `preparsek-brandnew-career` (`fresh-career` retitled) and
    `career-observatory` (`fresh-career` plus a mod facility) - and every one of the six
    is VESSEL-LESS, which is what makes the absence safe. ALL committed
    fixtures carry zero trees / staging rows - the rich payloads are injected at
    stage time and deliberately NOT committed. A fixture edit that changes any of
    this reds here instead of on the next nightly."""

    # fixture dir -> ParsekScenario node present in persistent.sfs
    EXPECTED_SCENARIO_PRESENCE = {
        "b1-pad-craft": True,
        "b17-duna-pad": True,
        "b18-dres-pad": True,
        "b2-lko-craft": True,
        "bdock-forge-base": True,
        "bdock-station-craft": True,
        "bdock-station-pad": True,
        "career-pad-craft": True,
        # `career-contract-pad` BELONGS HERE DESPITE CARRYING A `Parsek/` TREE.
        # It ships one `Parsek/GameState/ledger.pgld` (two fixture-carried
        # `type = 5` ContractAccept rows), but this map is about the ParsekScenario
        # node INSIDE `persistent.sfs`, and there that node is as inert as its
        # donor's: zero trees, zero supersedes, zero tombstones, zero rewind
        # points. A ledger SIDECAR is not a `LEDGER` node, which is the same
        # distinction `career-earned-pad` sits on the other side of only because
        # IT also carries recordings.
        "career-contract-pad": True,
        "career-science-pad": True,
        # `career-science-pad` plus one Active PartTest whose FirstLaunch requirement is
        # false and its ledger accept sidecar (harness/tools/
        # build_career_requirements_loss_pad.py, the L13 host). Inherits the inert node.
        "career-requirements-loss-pad": True,
        # THE ONE ENTRY DERIVED FROM A RECORDED FIXTURE RATHER THAN FORGED.
        # `duna-park-probe` is `duna-direct-recorded` with Parsek's own state
        # removed: the `Parsek/` sidecar directory pruned by a harvest WITHOUT
        # --keep-parsek, plus a manual excision of the residual ParsekScenario
        # CHILDREN (RECORDING_TREE / GROUP_HIERARCHY / MILESTONE_STATE). It
        # belongs HERE and not in RECORDED_FIXTURES precisely because the strip
        # puts it back under the zero-trees contract this map asserts.
        #
        # THE NODE IS STILL PRESENT (True) AND THAT IS DELIBERATE: only the
        # children were excised. A flyable template must carry the node or the
        # FLIGHT route records nothing.
        #
        # WHY THE STRIP IS LOAD-BEARING, so a future re-harvest does not undo it:
        # `B23-ike-orbit` starts its recording through the seam on a vessel that
        # `duna-direct-recorded` holds a COMMITTED TREE for, and a seam
        # StartRecording cannot open a standalone tree on a committed tree's own
        # launch - the committed-restore path re-resumes that recording and
        # StartRecording no-ops onto it (measured, B23 flight 1, run
        # 2026-08-18_2242; see done/todo-and-known-bugs-v11.md ->
        # SEAM-STARTRECORDING-JOINS-COMMITTED-TREE). The zero-trees assertions in
        # `test_every_persistent_sfs_parses_with_pinned_counts` are therefore not
        # bookkeeping here: they are the fixture's whole reason to exist.
        "duna-park-probe": True,
        # THE SECOND PARSEK-STRIPPED DERIVED FIXTURE, and the same strip for the
        # same reason. `eve-park-kerbalx` is `eve-orbit-recorded` (B16's
        # --keep-parsek harvest, which carries 8 committed recordings) with
        # Parsek's own state removed: the `Parsek/` sidecar directory pruned by a
        # harvest WITHOUT --keep-parsek, plus a manual brace-balanced excision of
        # the residual ParsekScenario CHILDREN. It belongs HERE and not in
        # RECORDED_FIXTURES precisely because the strip puts it back under the
        # zero-trees contract this map asserts.
        #
        # THE NODE IS STILL PRESENT (True) AND THAT IS DELIBERATE: only the
        # children were excised. A flyable template must carry the node or the
        # FLIGHT route records nothing.
        #
        # FIVE CHILD NODE TYPES WERE REMOVED, not `duna-park-probe`'s three:
        # RECORDING_TREE (1), GROUP_HIERARCHY (1) and MILESTONE_STATE (4) - the
        # B23 recipe - PLUS KERBAL_SLOTS (1) and CREW_REPLACEMENTS (1), which
        # exist here only because the source recording is CREWED. Those two are
        # Parsek's crew-reservation bookkeeping (Jebediah reserved, `Suster
        # Kerman` allocated as the stand-in) and they POINT AT THE RECORDING THAT
        # WAS JUST REMOVED, so leaving them would be residue by any reading. What
        # survives is Suster as an ordinary Available pilot and Jebediah Assigned
        # aboard the pod exactly as before - the WORLD is untouched.
        #
        # WHY THE STRIP IS LOAD-BEARING, so a future re-harvest does not undo it:
        # `B24-gilly-orbit` starts its recording through the seam on a vessel that
        # `eve-orbit-recorded` holds a COMMITTED TREE for, and a seam
        # StartRecording cannot open a standalone tree on a committed tree's own
        # launch (the same defect quoted just above). The zero-trees assertions in
        # `test_every_persistent_sfs_parses_with_pinned_counts` are therefore not
        # bookkeeping here either: they are the fixture's whole reason to exist.
        "eve-park-kerbalx": True,
        # THE THIRD PARSEK-STRIPPED DERIVED FIXTURE, and the strip is now a
        # PATTERN rather than two special cases. `jool-park-nerv` is
        # `jool-orbit-recorded` (B22's --keep-parsek harvest, which carries FIVE
        # committed recordings) with Parsek's own state removed: the `Parsek/`
        # sidecar directory pruned by a harvest WITHOUT --keep-parsek, plus a
        # manual brace-balanced excision of the residual ParsekScenario CHILDREN.
        # It belongs HERE and not in RECORDED_FIXTURES precisely because the strip
        # puts it back under the zero-trees contract this map asserts.
        #
        # THE NODE IS STILL PRESENT (True) AND THAT IS DELIBERATE: only the
        # children were excised. A flyable template must carry the node or the
        # FLIGHT route records nothing.
        #
        # EIGHT CHILD NODES OF FIVE TYPES WERE REMOVED, the same five
        # `eve-park-kerbalx` needed (this subject is CREWED too): RECORDING_TREE
        # (1), GROUP_HIERARCHY (1), MILESTONE_STATE (4), KERBAL_SLOTS (1) and
        # CREW_REPLACEMENTS (1). The last two are Parsek's crew-reservation
        # bookkeeping - here `Valentina Kerman` reserved with `Debmal Kerman`
        # allocated as the stand-in - and they POINT AT THE RECORDINGS THAT WERE
        # JUST REMOVED, so leaving them would be residue by any reading. What
        # survives is Debmal as an ordinary Available pilot and Valentina Assigned
        # aboard the pod exactly as before; the WORLD is untouched, including the
        # inherited oddity that Jebediah reads `Missing` in this save (a B18-B22
        # chain leftover carried through unchanged, NOT a strip artefact).
        #
        # WHY THE STRIP IS LOAD-BEARING, so a future re-harvest does not undo it:
        # `B25-laythe-orbit` starts its recording through the seam on a vessel
        # that `jool-orbit-recorded` holds a COMMITTED TREE for, and a seam
        # StartRecording cannot open a standalone tree on a committed tree's own
        # launch (the same defect quoted twice above). The zero-trees assertions
        # in `test_every_persistent_sfs_parses_with_pinned_counts` are therefore
        # not bookkeeping here either: they are the fixture's whole reason to
        # exist. (5 is the number to watch for in the produced save: it is what
        # `jool-orbit-recorded`, the save this was stripped from, carries.)
        "jool-park-nerv": True,
        # TOF-1's and TOF-2's hosts: its ship alone, round Kerbin half an hour before a computed
        # burn (tools/build_kerbin_park_nerv.py, gated by lib/test_kerbin_park_nerv.py).
        "kerbin-park-nerv-duna": True,
        "kerbin-park-nerv-jool": True,
        # THE FOURTH PARSEK-STRIPPED DERIVED FIXTURE, and the one that shows the
        # strip recipe is "excise every child" rather than "excise these five
        # names". `laythe-park-nerv` is `laythe-orbit-recorded` (B25's
        # --keep-parsek harvest, one committed recording) with Parsek's own state
        # removed: the `Parsek/` sidecar directory pruned by a harvest WITHOUT
        # --keep-parsek, plus a manual brace-balanced excision of the residual
        # ParsekScenario CHILDREN.
        #
        # THE NODE IS STILL PRESENT (True) AND THAT IS DELIBERATE: only the
        # children were excised. A flyable template must carry the node or the
        # FLIGHT route records nothing.
        #
        # FIVE CHILD NODES OF **FOUR** TYPES WERE REMOVED, and the difference from
        # its three predecessors is the point: `RECORDING_TREE` (1),
        # `KERBAL_SLOTS` (1), `CREW_REPLACEMENTS` (1) and `MILESTONE_STATE` (2) -
        # **NO `GROUP_HIERARCHY`**, because B25's tree is a single standalone
        # recording with no debris subgroup to nest, and only TWO milestone rows
        # rather than `jool-park-nerv`'s four. A strip written as a fixed list of
        # five node names would have been fine here by luck; one written as "walk
        # the node and drop every child" is correct by construction, and that is
        # what was done.
        #
        # WHY THE STRIP IS LOAD-BEARING: `B26-laythe-vall-transfer` starts its
        # recording through the seam on a vessel that `laythe-orbit-recorded`
        # holds a COMMITTED TREE for, and a seam StartRecording cannot open a
        # standalone tree on a committed tree's own launch (measured, B23 flight
        # 1). It ALSO decouples B26 from V16M/V16T, whose eight jump UTs are
        # calibrated off `laythe-orbit-recorded`'s exact bytes.
        "laythe-park-nerv": True,
        # THE FIFTH PARSEK-STRIPPED DERIVED FIXTURE, and it is `laythe-park-nerv`'s
        # mirror image: where that one proved the strip recipe must not be a fixed
        # list because a node it expected was ABSENT, this one proves it from the
        # other side, because a node the Laythe recipe never saw is PRESENT.
        # `mun-park-kerbalx` is `mun-orbit-recorded` (B11's produced save, and
        # V6M/V6T's subject) with Parsek's own state removed: the `Parsek/` sidecar
        # directory pruned by a harvest WITHOUT --keep-parsek, plus a manual
        # brace-balanced excision of the residual ParsekScenario CHILDREN.
        #
        # THE NODE IS STILL PRESENT (True) AND THAT IS DELIBERATE: only the children
        # were excised. A flyable template must carry the node or the FLIGHT route
        # records nothing.
        #
        # SEVEN CHILD NODES OF **FIVE** TYPES WERE REMOVED, the largest strip of the
        # five: `RECORDING_TREE` (1), `GROUP_HIERARCHY` (1), `MILESTONE_STATE` (3),
        # `KERBAL_SLOTS` (1) and `CREW_REPLACEMENTS` (1). The source carries EIGHT
        # recordings - B11's Kerbal X sheds six radial boosters plus an upper-stage
        # decoupling, `branchPoints {"JointBreak": 5}` - so unlike B25's single
        # standalone recording there IS a `Kerbal X / Debris` subgroup to nest and
        # the `GROUP_HIERARCHY` node exists. A strip written as `laythe-park-nerv`'s
        # measured four names would have silently left it behind.
        #
        # WHY THE STRIP IS LOAD-BEARING: `B30-mun-minmus-transfer` starts its
        # recording through the seam on a vessel that `mun-orbit-recorded` holds a
        # COMMITTED TREE for, and a seam StartRecording cannot open a standalone tree
        # on a committed tree's own launch (measured, B23 flight 1). It ALSO
        # decouples B30 from V6M/V6T, whose jump UTs are calibrated off
        # `mun-orbit-recorded`'s exact bytes.
        "mun-park-kerbalx": True,
        # THE SIXTH TO EIGHTH PARSEK-STRIPPED DERIVED FIXTURES, the hosts of the
        # moon-to-moon pair forges (todo NEXT-TESTS-TO-BUILD-2026-11-11 item 2), cut
        # with the same "drop every ParsekScenario child, keep the node, retitle"
        # recipe (re-run 2026-11-14 against `mun-orbit-recorded`, it reproduces
        # `mun-park-kerbalx` byte for byte). `persistent.loadmeta` and `AddOns/` are
        # copied unchanged; no `Parsek/` directory.
        #   `vall-park-nerv`      from `vall-transfer-recorded` (B26's product, V17's
        #                         subject): RECORDING_TREE, KERBAL_SLOTS,
        #                         CREW_REPLACEMENTS, MILESTONE_STATE x3. Host of B43.
        #   `tylo-park-nerv`      from `tylo-orbit-recorded` (B33's product, V28's
        #                         subject): the same four types, MILESTONE_STATE x2.
        #                         Host of B45.
        #   `minmus-park-kerbalx` from `minmus-orbit-recorded` (B12's product, V7's
        #                         subject): the four plus GROUP_HIERARCHY,
        #                         MILESTONE_STATE x2. Host of B46.
        # WHY THE STRIP IS LOAD-BEARING: each forge starts its recording through the
        # seam on a vessel the source save holds a COMMITTED TREE for, and a seam
        # StartRecording cannot open a standalone tree on a committed tree's own
        # launch (measured, B23 flight 1). A fresh tree is also what makes the forge's
        # product MOON-ROOTED, the shape the loop lanes V43M-V46M read (rule 4a,
        # `MissionPeriodicity.ResolveMoonRootedFrameParent`): the source trees all
        # start at Kerbin.
        "vall-park-nerv": True,
        "tylo-park-nerv": True,
        "minmus-park-kerbalx": True,
        # THE NINTH PARSEK-STRIPPED DERIVED FIXTURE, the first on the SURFACE and the
        # first BUILT (`harness/tools/build_mallard_splashed.py`, byte-gated by
        # `test_mallard_splashed.py`) rather than cut by hand. `mallard-splashed` is
        # `air-circuit-recorded` (AIR-1's harvest: the stock Mallard afloat east of
        # KSC, jets lit at zero throttle) with the same "drop every ParsekScenario
        # child, keep the node, retitle" recipe, which here removed RECORDING_TREE,
        # KERBAL_SLOTS, CREW_REPLACEMENTS, MILESTONE_STATE, GAME_STATE and
        # STOCK_POOL_REFERENCE plus the `saveStamp` / `parsekSaveFormat` /
        # `parsekWrittenBy` values (the `laythe-park-nerv` node shape). No `Parsek/`
        # and no `Ships/`. WHY THE STRIP IS LOAD-BEARING: `BOAT-1-mallard-water-taxi`
        # starts its recording through the seam on the Mallard, which the source save
        # holds a COMMITTED TREE for (measured, B23 flight 1).
        "mallard-splashed": True,
        # FORGE-psub-pad's harvest (PSUB-1 on the pad, keeps its ParsekScenario) and
        # `psub-splashed`, built from it by `harness/tools/build_psub_splashed.py`
        # (byte-gated by `test_psub_splashed.py`) with the mallard-splashed strip.
        "psub-pad": True,
        "psub-splashed": True,
        # `psub-splashed` with two Sunk Works Maritime parts on the hull (harness/tools/build_psub_sunkworks.py,
        # byte-gated by `test_psub_sunkworks.py`, the PP-193 host). Inherits the node.
        "psub-sunkworks": True,
        "eva2-lko-crewed": True,
        # `eva2-lko-crewed` retitled plus one ledger sidecar (a contract completed on
        # time; harness/tools/build_eva2_lko_contract_done.py, the L15 host). Inherits
        # the node; a ledger sidecar is not a LEDGER node.
        "eva2-lko-contract-done": True,
        # `eva2-lko-crewed`'s Kerbal X and its probe on a 100 x 30 km descent ellipse with
        # engineer Bill aboard (harness/tools/build_eva2_lko_descent.py, the EVA-25 host).
        # Inherits the node.
        "eva2-lko-descent": True,
        # `eva2-lko-crewed` with a Decoupler Shroud module on Kerbal X's TD-25 (harness/tools/
        # build_eva2_lko_shroud.py, the PP-93 / PP-94 host). Inherits the node.
        "eva2-lko-shroud": True,
        # `eva2-lko-crewed`'s pod over a DeepFreeze freezer and a USI cryo tank, four kerbals awake
        # (harness/tools/build_frozen_crew_lko.py, the FRZ-1 host). Inherits the node.
        "frozen-crew-lko": True,
        # `eva2-lko-crewed` with a Station Science Spectrometron on its probe
        # (harness/tools/build_eva2_lko_spectrometer.py, the PP-108 host). Inherits the node.
        "eva2-lko-spectrometer": True,
        "eva3-pad-3crew": True,
        # `eva3-pad-3crew` plus a crewless rover clone parked 153 m off the pad, the
        # vessel list reordered to [Kerbal X, asteroid, rover] (harness/tools/
        # build_eva_construct_pad.py, the EVA-11 host). Inherits the base's node.
        "eva-construct-pad": True,
        # `eva-construct-pad` plus an empty EAS-1 seat on the rover's SAS part
        # (harness/tools/build_seat_rover_pad.py, the SEAT-2 / SEAT-3 host). Inherits the node.
        "seat-rover-pad": True,
        # `fresh-sandbox` plus V's real Mining Rover RC (index 0, active) and an orbiting
        # Observer Probe (harness/tools/build_miner_rover_landed.py). The base has no node,
        # but a focusable save routes to FLIGHT, so the builder splices b1-pad-craft's.
        "miner-rover-landed": True,
        # `miner-rover-landed` with its probe swapped for a crewless rover parked 120 m
        # north (harness/tools/build_miner_rover_watched.py). Inherits the node.
        "miner-rover-watched": True,
        # `miner-rover-watched` with the watcher 80 m north, inside Real Spawn Control's Warp
        # limit (harness/tools/build_miner_rover_near.py). Inherits the node.
        "miner-rover-near": True,
        # `miner-rover-landed` with the miner's ore tanks nearly full and fuel tanks full,
        # and with its RTGs dropped and no charge (harness/tools/build_miner_rover_variants.py,
        # the MINE-11 hosts). Both inherit the node.
        "miner-rover-full": True,
        "miner-rover-starved": True,
        # `miner-rover-landed` with BonVoyage's autopilot part on the miner (same builder, the
        # PP-131 host). Inherits the node.
        "miner-rover-autopilot": True,
        # `miner-rover-landed` with a docking port on the miner's front and an Ore Depot
        # (the miner without drills, ports facing) 1.5 m ahead of it
        # (harness/tools/build_miner_rover_depot.py, the MINE-5b host). Inherits the node.
        "miner-rover-depot": True,
        # `miner-rover-depot` with the miner PRELAUNCH and 20 Ore in each of its tanks
        # (harness/tools/build_miner_rover_pad.py, the MINE-17 host). Inherits the node.
        "miner-rover-pad": True,
        # `miner-rover-depot` with SpaceDust's atmosphere processor in place of the miner's drills
        # and room for two gases in every ore tank (harness/tools/build_scoop_rover_depot.py, the
        # MINE-25 host). Inherits the node.
        "scoop-rover-depot": True,
        # `miner-rover-depot` with the small drills of Stockalike Mining Extension in the place of the
        # stock ones (harness/tools/build_miner_rover_mining_extension.py, the MINE-24 host).
        "miner-rover-mining-extension": True,
        # `rover-crash-watched` without its miner, which comes from a craft file in the save, the
        # depot on the pad and the watcher on the runway
        # (harness/tools/build_miner_pad_neighbour.py, the MINE-20 host). Inherits the node.
        "miner-pad-neighbour": True,
        # `miner-rover-depot` with a second port on the miner's rear, the depot's Ore full,
        # ballast in the miner's fuel tank and an empty Ore Silo 4 m behind it, ports
        # facing (harness/tools/build_miner_rover_relay.py, the MINE-4 host). Inherits the node.
        "miner-rover-relay": True,
        # `miner-rover-depot` with its probe swapped for `miner-rover-watched`'s crewless
        # watcher rover 120 m north (harness/tools/build_rover_crash_watched.py, the RVC-1
        # host). Inherits the node.
        "rover-crash-watched": True,
        "fresh-career": False,
        # `fresh-career` plus the ResearchBodies Observatory at level 0, as a career started with
        # the mod has it (harness/tools/build_career_observatory.py, the RBD-1 host).
        "career-observatory": False,
        "fresh-sandbox": False,
        # `fresh-sandbox` plus KSC Switcher's scenario node naming the moved test space center
        # (harness/tools/build_sandbox_ksc_moved.py, the KSW-1 host).
        "sandbox-ksc-moved": False,
        # `fresh-sandbox` plus the HH1 Hitchhiker Drop craft in the VAB (CX-2).
        "hitchhiker-pad": False,
        # `fresh-sandbox` plus the SEAT1 Seat Pod craft in the VAB (SEAT-1).
        "seat-pad": False,
        # `miner-rover-watched` with the rover renamed `SRV1 Hinge Rover` and a G-11 hinge
        # carrying a Z-200 on its front (harness/tools/build_srv_hinge_rover.py, the SRV-1
        # host). Inherits the node.
        "srv-hinge-rover": True,
        # `miner-rover-watched` with the rover renamed `PBR1 Break Rover` and one RTG swapped
        # for a retracted SP-L 1x6 solar panel (harness/tools/build_pbr_break_rover.py, the
        # PBR-1 host). Inherits the node.
        "pbr-break-rover": True,
        # `b1-pad-craft` restamped `Mode = SCENARIO` with its ParsekScenario node kept verbatim
        # (harness/tools/build_gm_scenario_modes.py, the GM-1 host). Its training.sfs twin
        # (SCENARIO_NON_RESUMABLE, node-less) is not the persistent save this map reads.
        "gm-scenario-modes": True,
        # `miner-rover-watched` with the rover renamed `SRV2 Rotor Rover` and an EM-16 rotor
        # carrying a Z-200 on its front (harness/tools/build_srv_rotor_rover.py, the SRV-2
        # host). Inherits the node.
        "srv-rotor-rover": True,
        # `miner-rover-watched` with the rover renamed `SRV3 Mirror Hinge Rover` and a
        # mirrored G-11 pair plus an Alligator hinge, each carrying a Z-200, on its front
        # (harness/tools/build_srv_mirror_hinge_rover.py, the SRV-3 host). Inherits the node.
        "srv-mirror-hinge-rover": True,
        "fresh-science": False,
        # The scripted campaign's genuine stock new games (CS-0 harvests): stock's
        # CreateNewGame writes every AddToAllGames module, ParsekScenario among them.
        "cs-science-new": True,
        "cs-career-new": True,
        # `cs-career-new` plus a second Offered copy of its 'reach space' exploration
        # offer under another guid and seed (harness/tools/build_career_new_goal_twin.py,
        # the CTW-1 host). Inherits the node.
        "career-new-goal-twin": True,
        # `fresh-career` WITH A REPUTATION SEED and nothing else - two lines of
        # the save differ. It inherits the base's deliberate ABSENCE of a
        # ParsekScenario node (False) along with everything else, which is right
        # for the same reason it is right on the base: `L3-strategy-currency-
        # conversion` enters through the seam's SPACECENTER route, where
        # `LoadGameImpl` writes persistent.sfs after `UpdateScenarioModules` and
        # the node gets created for it. Derived by
        # `harness/tools/build_strategy_career.py`, drift-guarded by
        # `StrategyCareerFixtureDriftTests`.
        "strategy-career": False,
        # THE TWO PRE-PARSEK-BACKUP FIXTURES. `PreParsekBackup.HasParsekGameplayFootprint`
        # reads a POPULATED `SCENARIO{name=ParsekScenario}` node as "this save has
        # already met Parsek" and declines to back it up, so a lane that wants to
        # observe the backup FIRE must stage a save the probe reads as untouched -
        # WITHOUT losing the node itself, which is a different requirement entirely.
        #
        # `preparsek-untouched-career` is `career-earned-pad` with that node REDUCED
        # TO ITS INERT FORM (`name` + `scene` only), the `PARAMETERS > ParsekSettings`
        # node deleted, the `Parsek/` sidecar tree not copied, and the Title restamped.
        # It keeps the career (a PRELAUNCH pad craft, nine contracts, four science
        # subjects, a crewed CAREER_LOG) so it is NOT brand-new-empty - the other half
        # of the gate.
        #
        # TRUE, AND IT IS THE SAME RULE AS THE `*-park-*` FAMILY ABOVE, reached from
        # the opposite direction. Those keep the node and excise its CHILDREN because
        # a flyable template must carry it; this one is flyable too - it is the ONLY
        # fixture in the corpus that is both FOCUSABLE and wanted footprint-free - so
        # it keeps the node for the identical reason: the seam's FLIGHT route calls
        # StartAndFocusVessel with no UpdateScenarioModules, and a save with no NODE
        # boots with no MODULE (CL-1 flight 1). The difference is only how far the
        # emptying goes. The `*-park-*` saves keep 4 values, which IS a footprint by
        # HasParsekGameplayFootprint's `values.Count > 2`; this one keeps 2, the inert
        # form KSP itself writes via AddToAllGames, which is not.
        #
        # `preparsek-brandnew-career` is `fresh-career` with the Title restamped and
        # nothing else - the brand-new-empty CONTROL, on its own leaf rather than
        # sharing `fresh-career` with B10 / R7c / L1 / M2 (the produced-save clobber
        # race: specs that share a saveTemplate leaf share one staged directory). It
        # carries NO node and needs none, for the reason the new
        # `test_every_node_less_fixture_is_vessel_less` cell now GATES: it is
        # vessel-less, so it routes to SPACECENTER, where LoadGameImpl DOES call
        # UpdateScenarioModules + SaveGame and KSP writes the inert node to disk
        # itself before the scene boots.
        #
        # Both are built and drift-guarded by `tools/build_preparsek_fixtures.py` +
        # `lib/test_preparsek_fixtures.py`, which re-runs the derivation over the
        # committed bases and asserts byte-identity.
        "preparsek-untouched-career": True,
        # PPB-3's own copy of the untouched career (same derivation, own leaf).
        "preparsek-hold-career": True,
        "preparsek-brandnew-career": False,
        # THE MID-CAREER INSTALL FIXTURES (tools/build_preparsek_midcareer.py, drift-
        # guarded by lib/test_preparsek_midcareer.py). The three `preparsek-*` ones are
        # `cs-career-mun4` with the node reduced to its inert form (the same strip as
        # above), so they keep a node; `mci-reinstall-gap` and `mci-upgrade-career` are
        # `cs-career-mc1` with its populated node and payload, so they are pinned with
        # the recorded fixtures below.
        "preparsek-midcareer": True,
        "preparsek-midcareer-folder": True,
        "preparsek-backup-folder": True,
        "gloops-airshow": True,
        # gloops-airshow-hard is gloops-airshow byte for byte except the preset label
        # and three PARAMETERS/FLIGHT flags (harness/tools/build_gloops_airshow_hard.py),
        # so it carries the same ParsekScenario node gloops-airshow does.
        "gloops-airshow-hard": True,
        # career-pad-craft-hard is career-pad-craft byte for byte except eleven
        # PARAMETERS values set to KSP's Hard preset
        # (harness/tools/build_career_pad_craft_hard.py), so it carries the same
        # ParsekScenario node career-pad-craft does.
        "career-pad-craft-hard": True,
        # career-science-pad-hard (harness/tools/build_career_science_pad_hard.py) and
        # career-pad-craft-zero-funds (harness/tools/build_career_pad_craft_zero_funds.py)
        # change only PARAMETERS / pool values of their sources, so they carry the same
        # ParsekScenario node career-science-pad and career-pad-craft do.
        "career-science-pad-hard": True,
        "career-pad-craft-zero-funds": True,
        # career-pad-craft-purchase (harness/tools/build_career_pad_craft_purchase.py)
        # changes one DIFFICULTY flag and the reputation pool of career-pad-craft, so it
        # carries the same ParsekScenario node.
        "career-pad-craft-purchase": True,
        # career-pad-craft-funding-mods (harness/tools/build_career_pad_craft_funding_mods.py) adds
        # State Funding's settings and data to career-pad-craft and changes nothing else.
        "career-pad-craft-funding-mods": True,
        "gs1-two-stage-pad": True,
        # coalescer-pad is gs1-two-stage-pad byte for byte except two parts' stage
        # assignments (harness/tools/build_coalescer_pad.py), so it carries the same
        # ParsekScenario node gs1 does.
        "coalescer-pad": True,
        # career-gs1-two-stage-pad is fresh-career with gs1-two-stage-pad's craft, crew
        # row and inert ParsekScenario node spliced in by career-pad-craft's recipe
        # (harness/tools/build_career_gs1_two_stage_pad.py), so it carries gs1's node.
        "career-gs1-two-stage-pad": True,
        # career-gs1-leadership-pad is career-gs1-two-stage-pad with Leadership Initiative
        # active in StrategySystem (harness/tools/build_career_gs1_leadership_pad.py), so it
        # carries the same node.
        "career-gs1-leadership-pad": True,
        "gs2-orbital-stack": True,
        # gs2-orbital-stack-career-station is gs2-orbital-stack converted to CAREER plus one
        # Offered StationContract (harness/tools/build_gs2_orbital_stack_career_station.py), so
        # it carries gs2's inert node.
        "gs2-orbital-stack-career-station": True,
        # mun-escape-probe-stack is gs2-orbital-stack with the Kerbal X stack moved onto a
        # Mun escape hyperbola (harness/tools/build_mun_escape_probe_stack.py), so it
        # carries gs2's inert node.
        "mun-escape-probe-stack": True,
        # graze-high / graze-low-probe-stack are gs2-orbital-stack with the Kerbal X
        # stack moved onto a grazing Kerbin orbit (harness/tools/build_graze_probe_stacks.py),
        # so they carry gs2's inert node.
        "graze-high-probe-stack": True,
        "graze-low-probe-stack": True,
        # minmus-crossing-stack / root-autostrut-stack are gs2-orbital-stack, and
        # mun-fall-target-stack is mun-escape-probe-stack, with one vessel moved
        # (harness/tools/build_left_ship_stacks.py), so they carry gs2's inert node.
        "minmus-crossing-stack": True,
        "mun-fall-target-stack": True,
        "root-autostrut-stack": True,
        # satellite-carrier-lko is gs2-orbital-stack with four probes on radial decouplers
        # (harness/tools/build_satellite_carrier_lko.py), so it carries gs2's inert node.
        "satellite-carrier-lko": True,
        # `satellite-carrier-lko` with Kerbal X painted with Technicolor (harness/tools/
        # build_satellite_carrier_painted.py, the PP-114 host). Inherits the node.
        "satellite-carrier-painted": True,
        # kerbin-escape-probe-stack is gs2-orbital-stack with the Kerbal X stack moved
        # onto a Kerbin escape hyperbola (harness/tools/build_kerbin_escape_probe_stack.py),
        # so it carries gs2's inert node.
        "kerbin-escape-probe-stack": True,
        # docked-pair-one-key-lko is bdock-second-dock-recorded's docked pair without its
        # recordings (harness/tools/build_docked_pair_one_key_lko.py), with gs2's inert node.
        "docked-pair-one-key-lko": True,
        # gs1-armed-chute-drop is gs1-two-stage-pad with the GS1 craft lifted 62 km above
        # the pad (harness/tools/build_gs1_armed_chute_drop.py), so it carries gs1's node.
        "gs1-armed-chute-drop": True,
        # gs1-low-chute-drop: the same craft 1500 m above the pad, on its side
        # (harness/tools/build_gs1_low_chute_drop.py).
        "gs1-low-chute-drop": True,
        # The LABX-1 harvest (`2026-10-17_1957`, situation gate ORBITING): the LABX
        # Orbital Lab parked in LKO, SANDBOX, with the forge base's inert node (two
        # dead MILESTONE_STATE rows, the eva2 / gs2 shape) and zero recording state.
        "lab-lko-sandbox": True,
        # lab-lko-science is fresh-science with lab-lko-sandbox's vessel, crew rows,
        # ProgressTracking and ParsekScenario node (MILESTONE_STATE rows excised)
        # spliced in, plus the craft's tech researched
        # (harness/tools/build_lab_lko_science.py).
        "lab-lko-science": True,
        # lab-pad-seeded / lab-lko-seeded are lab-lko-science with the lab's data and
        # science seeded (pad: the vessel PRELAUNCH on the LaunchPad), by
        # harness/tools/build_lab_seeded_variants.py, so they carry the same node.
        "lab-pad-seeded": True,
        "lab-lko-seeded": True,
        # lab-lko-seeded-transmit is lab-lko-science with 12.5 science in the lab, by
        # harness/tools/build_lab_lko_transmit.py, so it carries the same node.
        "lab-lko-seeded-transmit": True,
        # lab-lko-wildblue is lab-lko-science with a Wild Blue laboratory in the lab, by
        # harness/tools/build_lab_lko_wildblue.py (the WBI-1 host), so it carries the same node.
        "lab-lko-wildblue": True,
        # lab-lko-tender-rcs is lab-lko-seeded-transmit with RCS blocks and monopropellant
        # tanks on the probe tender (harness/tools/build_lab_lko_tender_rcs.py, the LAB-13b
        # host), so it carries the same node.
        "lab-lko-tender-rcs": True,
        # The four Klaw / asteroid hosts are lab-lko-sandbox with every vessel replaced
        # (a Klaw probe beside a rock; harness/tools/build_ast_klaw_fixtures.py), so they
        # carry the base's node.
        "ast-klaw-lko": True,
        "com-klaw-lko": True,
        "ast-miner-lko": True,
        "ast-mothership-lko": True,
        # station-pair-lko is lab-lko-sandbox with every vessel replaced (a tug between
        # two stations; harness/tools/build_station_pair_lko.py, the LSD-5 host), so it
        # carries the base's node.
        "station-pair-lko": True,
        # station-pair-rcs-lko is the same builder's variant with an RCS ring on Station B
        # and Station A's Ore in one tank (the STY-0 / RDK-4 host).
        "station-pair-rcs-lko": True,
        # station-trio-rcs-lko is that one with a third station 8 km behind (the STY-1 host).
        "station-trio-rcs-lko": True,
        # The seven dkn-* hosts are lab-lko-sandbox with every vessel replaced
        # (harness/tools/build_dock_neighbours_fixtures.py, the DKN lanes' hosts), so they
        # carry the base's node.
        "dkn-claw-lko": True,
        "dkn-drift-dock-lko": True,
        "dkn-drift-dock-descent": True,
        "dkn-drift-dock-depot": True,
        "dkn-dead-base-lko": True,
        "dkn-drift-dock-tug-keeps": True,
        "dkn-magnets-blocked-lko": True,
        # collision-pair-lko is the same base with one ship that splits into two
        # (harness/tools/build_collision_pair_lko.py, the COL-1 host); it carries the node.
        "collision-pair-lko": True,
        # lab-lko-relay is lab-lko-seeded's orbit with lab-pad-seeded's lab and CommNet
        # ground stations off (same builder, the LAB-11 host), so it carries the node too.
        "lab-lko-relay": True,
        # lab-pad-career is strategy-career with lab-pad-seeded's FLIGHTSTATE, crew rows,
        # tech and inert node spliced in (harness/tools/build_lab_pad_career.py, the LAB-12
        # host): focusable, so it carries the donor's node.
        "lab-pad-career": True,
        # The FORGE-logi-pad harvest: the purpose-built `Logi Cargo Rig` PRELAUNCH on
        # the pad, the fixture H38-logistics-isolated flies. True like every other
        # forged pad fixture - the forge boots a save that already carries a
        # ParsekScenario node, and the harvest prunes Parsek RECORDING state (trees,
        # supersedes, tombstones, rewind points), not the node itself.
        #
        # ONE SHAPE DIFFERENCE from its sibling pad fixtures, recorded here so it is
        # not rediscovered as a defect: its ParsekScenario node carries a
        # MILESTONE_STATE CHILD node (`id` + `lastReplayedIdx = 0`) where
        # gs1-two-stage-pad / bdock-station-pad / b17-duna-pad carry values only. That
        # node is `MilestoneStore.SaveMutableState`'s per-milestone replay cursor - it
        # is present in career-earned-pad and in every recorded fixture, and the
        # siblings lack it only because their own forge session produced no milestone.
        # It is not recording state, no gate reads it, and the five zero-counts
        # asserted below all hold over it, so it is deliberately NOT stripped.
        "logi-cargo-pad": True,
        # logi-cargo-career: fresh-career with logi-cargo-pad's rig spliced in
        # (harness/tools/build_logi_cargo_career.py, the H73 host). Focusable, so it
        # carries the donor's node, with the MILESTONE_STATE child excised as
        # lab-lko-science does: in a derived fixture it indexes a milestones sidecar
        # no fixture ships.
        "logi-cargo-career": True,
        # gloops-airshow-career: gloops-airshow converted to CAREER by
        # harness/tools/build_route_career.py (the H77 host). Its ParsekScenario node is
        # the source's byte for byte, so True for gloops-airshow's reason.
        "gloops-airshow-career": True,
        # pad-runway-pair: logi-cargo-pad plus a clone of rover-route-recorded's
        # `rover fuel 0` on the runway, derived by build_pad_runway_pair.py (the EX-1
        # host). It inherits logi-cargo-pad's node verbatim, so True for the same reason.
        "pad-runway-pair": True,
    }

    # RECORDED-STATE fixtures (harvest --keep-parsek): produced saves whose
    # COMMITTED RECORDING is the fixture payload, so the zero-trees contract
    # above is exactly what they deliberately break. Pinned per fixture from
    # the harvest-time parse; a drift reds here instead of on the consumer
    # lane's next flight. duna-direct-recorded is the B17 green flight
    # (run 2026-08-06_1527, PASS at the armed spec): the clean direct
    # Kerbin->Sun->Duna recording the "Looped re-aim interplanetary transfer"
    # todo entry's option-3 validation consumes -- 1 committed tree, main
    # recording Orbiting (Duna, gated by the flight's terminalOrbitBody token),
    # booster debris Destroyed, no RP/supersede/tombstone rows.
    RECORDED_FIXTURES = {
        "duna-direct-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 2,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1, "Destroyed": 1},
            "branchPoints": {"JointBreak": 1},
            "minAuthoritativeSidecars": 8,
            # The recorded payload's IDENTITY, not just its shape: a
            # re-harvest that swapped in a different flight with the same
            # topology would otherwise pass every cell in the suite.
            "recordingIds": ["311d98e32547491e8dd37aec2526d25d",
                             "3397c2e5d9f2433caca2e419d7e356b7"],
            # Pinned against the C# loader constant below: a generation bump
            # makes RecordingStore reject these recordings at load
            # (generation-older) while saveparse still parses the sfs fine,
            # so without this pin the fixture would degrade SILENTLY into
            # one that loads zero recordings and tests nothing.
            "schemaGeneration": 4,
        },
        # --- THE SAME-PARENT MOON-TRANSFER LOOP SUBJECT ------------------
        # PROVENANCE: ike-orbit-recorded <- B23-ike-orbit, run 2026-08-18_2308,
        # PASS attempt 1 (mission wall 370.5 s, zero Unity exceptions),
        # --keep-parsek. THE SUITE'S FIRST RECORDING WHOSE LAUNCH BODY IS NOT
        # KERBIN: the DD1 starts already parked in Duna orbit, Hohmann-transfers
        # to IKE and commits in Ike orbit, so the loop lanes can read it as a
        # SAME-PARENT transfer - the class no committed fixture carried before.
        #
        # THE ONE-RECORDING TOPOLOGY IS THE POINT, not an accident of a simple
        # craft. B23 flight 1 produced a green run whose hop was APPENDED to
        # B17's Kerbin-rooted committed recording (seam StartRecording answered
        # `already=true`); flight 2 ran against the Parsek-stripped
        # `duna-park-probe` and answered `already=false`, minting the fresh
        # standalone tree pinned here. So `trees`/`committedTrees`/`recordings`
        # = 1/1/1 IS the fixture's contract, not merely its shape: a 2 or 3 here
        # means that defect is back. See done/todo-and-known-bugs-v11.md ->
        # SEAM-STARTRECORDING-JOINS-COMMITTED-TREE.
        #
        # `branchPoints` is EMPTY and must stay so: one craft, no separation
        # event anywhere in the profile (the booster was shed on the Kerbin
        # ascent two missions upstream, in B17).
        #
        # THE SEAM THE LOOP LANES CONSUME, read off the committed
        # `.prec.txt` ORBIT_SEGMENT chain and quoted here because V14M/V14T
        # anchor their brackets on it: ten segments, Duna 0-5 then Ike 6-9, with
        # the body change at the adjacent `endUT == startUT` pair
        # 9,177,480.8980102781. Against the recording's own
        # `explicitStartUT = 9,160,398.1036915872` that is a seam offset of
        # 17,082.794 s - the number MissionPeriodicity's `Orbital(Ike)
        # same-parent ... off=` should reproduce (the V6M convention: the offset
        # is measured from the recording's EXPLICIT start, NOT from the first
        # orbit segment's startUT, which here is 9,160,400.624).
        "ike-orbit-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["05ceee33806d4079a1d9d125a1359115"],
            "schemaGeneration": 4,
        },
        # --- THE DIRECT DUNA LANDING (W1 STEP E2) -----------------------
        # PROVENANCE: duna-direct-landing-recorded <- B17L-duna-direct-landing,
        # run 2026-12-21_2208, PASS attempt 1 (wall 2601 s, branch
        # claude/b17l-duna-landing-1797864508 head fd9d5bdec0, automation DLL
        # sha256 prefix b185502860d98d4d), --keep-parsek --expect-situation
        # LANDED, from the run's own `_save` snapshot. B17's DD1 direct
        # Kerbin->Duna flight, captured into a ~864 km Duna park held 5700 s
        # under physics warp, deorbited, coasted down to the air on RAILS
        # (descentAirRailsFloorMeters), then landed by MechJeb on Duna (lat
        # 0.814, lon -127.158, 14 parts intact) and committed. Split rule v4 cut
        # the vessel line into ascent / circularization / orbit (Kerbin to the
        # Duna park, the park included) / deorbit / reentry / surface, plus the
        # booster debris (Destroyed). The rails coast leaves the deorbit row two
        # frameless OrbitalCheckpoint sections on a Duna conic (9166065.9-
        # 9169062.2 and 9169064.8-9169311.9), the later piece the landing's
        # re-aim turn needs. The save also carries the tree a SECOND
        # time as `isActive = True` (the live landed probe kept recording after
        # the commit and FlushAndQuit wrote it, as in duna-ike-recorded);
        # saveparse dedupes it, so `trees` stays 1.
        "duna-direct-landing-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 7,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1, "Destroyed": 1},
            "branchPoints": {"JointBreak": 1},
            "minAuthoritativeSidecars": 23,
            "recordingIds": ["0c8368939292431e8dbf43db1e011f29",
                             "2c56b1bc481e49f497172b234ca69bc6",
                             "3d48ea63d91b4ef484fdb9936a438474",
                             "492edadb9e1349518390427d6a8aff3b",
                             "969581eb797845a59f7daca9f32900c4",
                             "b0fe960c660a485e81984b3f6b243b43",
                             "e2dc8fe2a5954d3c80293443e14f137e"],
            "schemaGeneration": 4,
        },
        # --- THE FLIGHTS THAT START AT A MOON (REAIM-MOON-LAUNCH) --------
        # PROVENANCE, all three 2026-12-22, PASS attempt 1, head d308345606,
        # automation DLL sha256 prefix 7ba650a3de9f4147, harvested with the command
        # in B49's header (--keep-parsek --expect-situation ORBITING)
        # from each run's own `_save` snapshot:
        #   minmus-duna-recorded        <- B49-minmus-duna-transfer, _1806
        #   minmus-kpark-duna-recorded  <- B49K-minmus-kerbin-park-duna-transfer, _1828
        #   mun-duna-recorded           <- B50-mun-duna-transfer, _1904
        # A crewed Kerbal X upper stage already in orbit of the moon falls to a low
        # Kerbin periapsis, burns there for Duna and is captured at Duna. No pad, no
        # staging, so `branchPoints` is empty. The first and third are ONE row
        # moon > Kerbin > Sun > Duna, the shape the loop planner refuses; the second
        # brakes into a Kerbin orbit for three revolutions, so split rule 4 cuts it
        # once and its transfer row starts at Kerbin. Each save writes its tree a
        # second time as `isActive = True` (the ship flew on after the commit), which
        # saveparse dedupes.
        "minmus-duna-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["7ae45eb766c840029ca328a7c8e71238"],
            "schemaGeneration": 4,
        },
        "minmus-kpark-duna-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 2,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 7,
            "recordingIds": ["49f4edd3d185452aaf942f60f03e133e",
                             "3d61fdbdb78140ce80763c38041cc229"],
            "schemaGeneration": 4,
        },
        "mun-duna-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["8b69e55795574189baf7b11636cbf412"],
            "schemaGeneration": 4,
        },
        # PROVENANCE: minmus-ground-duna-recorded <- B49G-minmus-ground-duna-transfer,
        # run 2026-12-23_0726, MISSION-OK attempt 2 (2082 s; attempt 1, _0712, tipped
        # over landing), head 27d2ae2e12, automation DLL sha256 prefix b8f0fc407206081e,
        # --keep-parsek --expect-situation ORBITING from attempt 2's own `_save`
        # snapshot. The same ship, recorded from standing on the ground of Minmus: ground,
        # climb, then one row Minmus orbit > Kerbin > Sun > Duna orbit. Its one whole
        # revolution round Minmus on rails before the burn is what the loop repeats
        # until Minmus is back in place.
        "minmus-ground-duna-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 3,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 11,
            "recordingIds": ["79330180febb4ca182aebc1562e2607e",
                             "845b89eec5944c059fa29715edc0e9ef",
                             "ca5992f5b331415b9e306ac49ce7a5a4"],
            "schemaGeneration": 4,
        },
        # --- THE AIR-BRAKED ARRIVAL: A PASS THROUGH DUNA'S AIR, THEN AN ORBIT --
        # PROVENANCE: duna-aerocapture-recorded <- B17A-duna-aerocapture-orbit, run
        # 2026-12-23_1218, PASS attempt 1 (1317 s), head a30cd268fa, automation DLL
        # sha256 prefix 42b2abb639ee, --keep-parsek --expect-situation ORBITING from the
        # run's own `_save` snapshot. B17's DD1 probe, one pass, lowest 20.1 km. The commit cut
        # it at the air into 95dbb062 / 6ec91e0f / a307eab9 (launch to the entry) and
        # bcfd8682 (the pass, the burn after it and the parked orbit); bcb3b583 is the booster.
        "duna-aerocapture-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 5,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1, "Destroyed": 1},
            "branchPoints": {"JointBreak": 1},
            "minAuthoritativeSidecars": 17,
            "recordingIds": ["95dbb062f9864525b2f8ac5d41cb84dc",
                             "bcb3b58306004cfab6d313a46e4aada3",
                             "6ec91e0f117d4aa7b770e957d6cb284f",
                             "a307eab9c2e24e31b0426fae58e5bceb",
                             "bcfd8682d34f48baade1a27e60f068ef"],
            "schemaGeneration": 4,
        },
        # --- THE LANDING AFTER A LONG PARK: ITS LOOP CUTS THE PARKING ORBIT AT THE TARGET --
        # PROVENANCE: duna-long-park-landing-recorded <- B17P-duna-long-park-landing, run
        # 2026-12-23_1240, PASS attempt 1 (1170 s), head a30cd268fa, automation DLL sha256
        # prefix 42b2abb639ee, --keep-parsek --expect-situation LANDED from the run's own
        # `_save` snapshot. B17L's flight with 24 whole turns round Duna (359,980 s) between
        # the capture burn and the deorbit burn; 325a853d is the booster.
        "duna-long-park-landing-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 7,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1, "Destroyed": 1},
            "branchPoints": {"JointBreak": 1},
            "minAuthoritativeSidecars": 17,
            "recordingIds": ["85289d2462444f2491369f97e529deae",
                             "325a853dc5f94a5d8fa170858e4ea905",
                             "818860928da642e3998abc1e0eda6a44",
                             "7aa69f3796c44ac58b1891ca7da8caa9",
                             "74a0cbecbf614cf99cfa3f3ee5e5589c",
                             "8bd8550519744f5180d68bb984ad3e98",
                             "5bb2b984579e4182a78be8c1e318263b"],
            "schemaGeneration": 4,
        },
        # --- THE LONE-MOON ARRIVAL HOLD SUBJECT: DUNA + IKE IN ONE TREE --
        # PROVENANCE: duna-ike-recorded <- B36-duna-ike-continuation, run
        # 2026-12-01_1917, PASS attempt 1 (wall 326 s, main 1dddb9ef2, automation
        # DLL sha256 prefix 04711f0d), --keep-parsek, from the run's own `_save`
        # snapshot. Re-harvested on a build carrying PR #2588: the first harvest
        # (2026-11-07_2214) carried COMMITTED-RESTORE-APPENDS-TO-ROOT's stray Ike tail
        # on the root. B23's Duna->Ike machine flown from the UNSTRIPPED
        # `duna-direct-recorded` with no kill pair, so the hop joined B17's committed
        # tree ccb5e4af: ONE tree that crosses Duna's SOI and Ike's, the shape the
        # lone-moon hold engages on.
        #
        # THREE recordings: the load-time split cut the root into 311d98e3 the pad
        # head [4,653,504..4,653,682] (no terminal) and the tail 0efa81df, moved the
        # tree's active recording to the tail, and the restore resumed there, so the
        # Duna->Ike hop is recorded on 0efa81df after its Kerbin->Duna coast (one
        # row Kerbin->Sun->Duna->Ike, Orbiting Ike; the commit-time optimizer keeps
        # the same-class Exo SOI changes cohesive), plus B17's booster debris
        # 3397c2e5 (Destroyed). The root's sections are all Kerbin.
        #
        # The save also carries the tree a SECOND time as `isActive = True`:
        # after the commit the committed-spawned restore resumed the tree on the
        # live probe and FlushAndQuit wrote it (SaveActiveTreeIfAny). saveparse
        # dedupes it, so `trees` stays 1.
        "duna-ike-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 3,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1, "Destroyed": 1},
            "branchPoints": {"JointBreak": 1},
            "minAuthoritativeSidecars": 12,
            "recordingIds": ["311d98e32547491e8dd37aec2526d25d",
                             "0efa81dfa23641869f760671ee9bf152",
                             "3397c2e5d9f2433caca2e419d7e356b7"],
            "schemaGeneration": 4,
        },
        # --- THE LONE-MOON ARRIVAL HOLD SUBJECT: EVE + GILLY IN ONE TREE --
        # PROVENANCE: eve-gilly-recorded <- B37-eve-gilly-continuation, run
        # 2026-12-01_1923, PASS attempt 1 (wall 665 s, main 1dddb9ef2, automation
        # DLL sha256 prefix 04711f0d), --keep-parsek, from the run's own `_save`
        # snapshot. Re-harvested on a build carrying PR #2588: the first harvest
        # (2026-11-07_2220) carried the stray Gilly tail on the root 75a6ab25.
        # B24's Eve->Gilly machine flown from the UNSTRIPPED `eve-orbit-recorded`
        # with no kill pair, so the hop joined B16's committed tree 16af6b5e
        # (already=true; SOI line Eve to Gilly on the load-split tail).
        #
        # NINE recordings, eve-orbit-recorded's eight plus one: the load-time split
        # cut the root into 75a6ab25 the pad head [34.7..187.0] (no terminal) and
        # the tail d10ac112, which the restore resumed, so the Eve->Gilly hop is
        # recorded on d10ac112 after its Kerbin->Eve coast (one row, Orbiting
        # Gilly). The five JointBreak branches and six Destroyed debris are B16's.
        # Like duna-ike-recorded, the save also carries the `isActive = True`
        # in-flight copy of the tree; saveparse dedupes it.
        "eve-gilly-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 9,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 2, "Destroyed": 6},
            "branchPoints": {"JointBreak": 5},
            "minAuthoritativeSidecars": 36,
            "recordingIds": ["081b06e81737471fb5d85f3e0e92d49b",
                             "0b4193a0540e4fa7af9890fe4ba5c10d",
                             "2f3bf43348534202b226afbb6ae00ce9",
                             "75a6ab25a0f445219a82b7b841e44ba8",
                             "7d373f22d0a04ff2a58d43bbcca47757",
                             "8eda6186afcd46db81551ada10dcef9a",
                             "c5403bf4a1144815bfa0d8691e38a587",
                             "d10ac112aec2465b80ed4386f98d526b",
                             "fbc705e91fcd4b5a8176cf5493807a0b"],
            "schemaGeneration": 4,
        },
        # --- THE LONE-MOON ARRIVAL HOLD SUBJECT: JOOL + LAYTHE IN ONE TREE --
        # PROVENANCE: jool-laythe-recorded <- B38-jool-laythe-continuation, run
        # 2026-12-01_1936, PASS attempt 1 (wall 977 s, main 1dddb9ef2, automation
        # DLL sha256 prefix 04711f0d), --keep-parsek, from the run's own `_save`
        # snapshot. Re-harvested on a build carrying PR #2588: the first harvest
        # (2026-11-07_2230) carried the stray Laythe tail on the root ddcc6d00.
        # B25's Jool->Laythe machine flown from the UNSTRIPPED `jool-orbit-recorded`
        # with no kill pair, so the hop joined B22's committed tree 6ec68e87
        # (already=true; SOI line Jool to Laythe on the load-split tail).
        #
        # SIX recordings, jool-orbit-recorded's five plus one: the load-time split
        # cut the root into ddcc6d00 the pad head [26.3..224.5] (no terminal) and
        # the tail 192d9252, which the restore resumed, so the Jool->Laythe hop is
        # recorded on 192d9252 after its Kerbin->Jool coast (one row, Orbiting
        # Laythe), the shape of the B39-B42 fixtures below. Like the other two
        # Group A fixtures, the save also carries the `isActive = True` in-flight
        # copy of the tree; saveparse dedupes it.
        "jool-laythe-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 6,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 3, "Destroyed": 2},
            "branchPoints": {"JointBreak": 3},
            "minAuthoritativeSidecars": 24,
            "recordingIds": ["192d925225b74e19bd963867fe3939ad",
                             "1d6fa27e66bd47fc85baffe90522bef3",
                             "98c11e0d19804aecb1b7e66a94f8ede7",
                             "ad34ea8948ba4c1fb839bbc691f21deb",
                             "b13418e758764bb8adf061cff8236f1b",
                             "ddcc6d007ff54a9c8246c7958011883a"],
            "schemaGeneration": 4,
        },
        # --- THE JOOL MOON ROUND: JOOL + ONE OTHER MOON IN ONE TREE -------
        # PROVENANCE (all four): B39-B42, flown 2026-11-14 on 8d4e8b01c (PR #2603,
        # the load-split spawn stamp moved to the chain tip), automation DLL
        # sha256 prefix e397cc61, --keep-parsek, each from its run's own `_save`
        # snapshot. B38's machine flown from the UNSTRIPPED `jool-orbit-recorded`
        # with no kill pair, so each hop joined B22's committed tree 6ec68e87
        # (already=true). The facets below are read off the harvested bytes.
        # jool-vall-recorded <- B39-jool-vall-continuation, run 2026-11-14_1857, PASS attempt 1
        # (wall 570 s): the Jool->Vall hop.
        "jool-vall-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 6,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 3, "Destroyed": 2},
            "branchPoints": {"JointBreak": 3},
            "minAuthoritativeSidecars": 24,
            "recordingIds": ["1d6fa27e66bd47fc85baffe90522bef3",
                             "483bc6dc4101404da3f6558d5df2123e",
                             "98c11e0d19804aecb1b7e66a94f8ede7",
                             "ad34ea8948ba4c1fb839bbc691f21deb",
                             "b13418e758764bb8adf061cff8236f1b",
                             "ddcc6d007ff54a9c8246c7958011883a"],
            "schemaGeneration": 4,
        },
        # jool-tylo-recorded <- B40-jool-tylo-continuation, run 2026-11-14_1907, PASS attempt 1
        # (wall 550 s): the Jool->Tylo hop.
        "jool-tylo-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 8,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 3, "Destroyed": 2},
            "branchPoints": {"JointBreak": 3},
            "minAuthoritativeSidecars": 31,
            "recordingIds": ["15a329516ae445fb927743c5cf161ea0",
                             "1d6fa27e66bd47fc85baffe90522bef3",
                             "98c11e0d19804aecb1b7e66a94f8ede7",
                             "a29bc72cff9b47538e49250ab3c8ae62",
                             "ad34ea8948ba4c1fb839bbc691f21deb",
                             "ad6b3d17aa3e4202ba98d3d7dd6c928c",
                             "b13418e758764bb8adf061cff8236f1b",
                             "ddcc6d007ff54a9c8246c7958011883a"],
            "schemaGeneration": 4,
        },
        # jool-bop-recorded <- B41-jool-bop-continuation, run 2026-11-14_1917, PASS attempt 1
        # (wall 485 s): the Jool->Bop hop.
        "jool-bop-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 6,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 3, "Destroyed": 2},
            "branchPoints": {"JointBreak": 3},
            "minAuthoritativeSidecars": 24,
            "recordingIds": ["1d6fa27e66bd47fc85baffe90522bef3",
                             "82cea2970645433d88c73e0f22684ef7",
                             "98c11e0d19804aecb1b7e66a94f8ede7",
                             "ad34ea8948ba4c1fb839bbc691f21deb",
                             "b13418e758764bb8adf061cff8236f1b",
                             "ddcc6d007ff54a9c8246c7958011883a"],
            "schemaGeneration": 4,
        },
        # jool-pol-recorded <- B42-jool-pol-continuation, run 2026-11-14_1926, PASS attempt 1
        # (wall 452 s): the Jool->Pol hop.
        "jool-pol-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 6,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 3, "Destroyed": 2},
            "branchPoints": {"JointBreak": 3},
            "minAuthoritativeSidecars": 24,
            "recordingIds": ["1d6fa27e66bd47fc85baffe90522bef3",
                             "98c11e0d19804aecb1b7e66a94f8ede7",
                             "acab37e64a814dcaa04956c6d57eb129",
                             "ad34ea8948ba4c1fb839bbc691f21deb",
                             "b13418e758764bb8adf061cff8236f1b",
                             "ddcc6d007ff54a9c8246c7958011883a"],
            "schemaGeneration": 4,
        },
        # --- THE JOOL MOON TOUR: THREE MOONS IN ONE TREE (M-MIS-6) --------
        # PROVENANCE: jool-tour-recorded <- B47-jool-moon-tour, run 2026-11-15_1648,
        # PASS attempt 1 (wall 2,889 s), --keep-parsek, from the run's own `_save`
        # snapshot. The composed b47_jool_moon_tour machine flown from the UNSTRIPPED
        # `jool-orbit-recorded` with no kill pair parked at Laythe, Vall and Tylo and
        # committed once, at Tylo, into B22's committed tree 6ec68e87 (already=true):
        # the main chain's tip recording (e8a83295, chainIndex 1, endpointBodyName
        # Tylo) carries the tour, the other five ids are jool-orbit-recorded's. The
        # multi-moon configuration hold's first subject, read by V38M. The facets
        # below are read off the harvested bytes.
        "jool-tour-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 6,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 3, "Destroyed": 2},
            "branchPoints": {"JointBreak": 3},
            "minAuthoritativeSidecars": 24,
            "recordingIds": ["1d6fa27e66bd47fc85baffe90522bef3",
                             "98c11e0d19804aecb1b7e66a94f8ede7",
                             "ad34ea8948ba4c1fb839bbc691f21deb",
                             "b13418e758764bb8adf061cff8236f1b",
                             "ddcc6d007ff54a9c8246c7958011883a",
                             "e8a83295907444c4871b584e0f458f8d"],
            "schemaGeneration": 4,
        },
        # --- THE MULTI-MOON HOLD'S DECLINE SUBJECT: LAYTHE + BOP IN ONE TREE --
        # PROVENANCE: jool-laythe-bop-recorded <- B48-jool-laythe-bop-continuation,
        # run 2026-11-16_1650, PASS attempt 1 (wall 1,340 s, first flight), automation
        # DLL sha256 prefix 5bc76f4a, worktree at origin/main e66bd5e0d, --keep-parsek,
        # from the run's own `_save` snapshot (situation gate ORBITING). B26's parent
        # relay re-pointed at Bop, flown from the UNSTRIPPED `jool-laythe-recorded` with
        # no kill pair, so the Laythe -> Bop hop joined B22's committed tree 6ec68e87
        # as the main chain's tip recording (bf6f3a49, chainIndex 3, startBodyName
        # Laythe, endpointBodyName Bop, Orbiting); the other seven ids are
        # jool-laythe-recorded's. Laythe + Bop is incommensurate, the subject V39M
        # reads for the configuration hold's amber decline. The facets below are read
        # off the harvested bytes.
        "jool-laythe-bop-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 8,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 5, "Destroyed": 2},
            "branchPoints": {"JointBreak": 3},
            "minAuthoritativeSidecars": 33,
            "recordingIds": ["1d6fa27e66bd47fc85baffe90522bef3",
                             "6ec754809cdd40bd99a98ede1ecb8f9b",
                             "96d1d5b93f6e49dabd42473955c90e8e",
                             "98c11e0d19804aecb1b7e66a94f8ede7",
                             "ad34ea8948ba4c1fb839bbc691f21deb",
                             "b13418e758764bb8adf061cff8236f1b",
                             "bf6f3a49d3754e17b4169d6e15dc2d24",
                             "ddcc6d007ff54a9c8246c7958011883a"],
            "schemaGeneration": 4,
        },
        # --- A MOON-ROOTED MOON-TO-MOON SUBJECT (rule 4a) -----------------
        # PROVENANCE: laythe-tylo-recorded <- B44-laythe-tylo-transfer, run
        # 2026-11-15_2243, PASS attempt 1 (wall 888 s), automation DLL sha256 prefix
        # 5bc76f4a built from origin/main c522ea549, --keep-parsek, from the run's
        # own `_save` snapshot. B26's parent relay from the stripped
        # `laythe-park-nerv` with an elliptical Tylo capture: a FRESH Laythe-rooted
        # tree 31e761fd with ONE recording (68b9a408, startBodyName Laythe,
        # terminal Orbiting at Tylo, ecc 0.657), the moon-rooted subject V44M
        # reads. The facets below are read off the harvested bytes.
        "laythe-tylo-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["68b9a4089f5644da94a4f8ddd88a0cda"],
            "schemaGeneration": 4,
        },
        # --- A MOON-ROOTED MOON-TO-MOON SUBJECT IN KERBIN'S SOI (rule 4a) --
        # PROVENANCE: minmus-mun-recorded <- B46-minmus-mun-transfer, run
        # 2026-11-16_0001, PASS attempt 1 (wall 1,569 s), automation DLL sha256
        # prefix 5bc76f4a, spec as merged in 5fae3083, --keep-parsek, from the run's own
        # `_save` snapshot (situation gate ORBITING). B30's machine reversed from
        # the stripped `minmus-park-kerbalx`: a FRESH Minmus-rooted tree fa7c9d0c
        # with ONE recording (cbb8e087, startBodyName Minmus, terminal Orbiting
        # at the Mun), the moon-rooted subject V46M reads. The facets below are
        # read off the harvested bytes.
        "minmus-mun-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["cbb8e08733f746afa9e367af18a5c2cf"],
            "schemaGeneration": 4,
        },
        # --- TWO MORE MOON-ROOTED MOON-TO-MOON SUBJECTS IN JOOL'S SOI (rule 4a) --
        # PROVENANCE (both): flown 2026-11-16 on the parallel runner run
        # `moon-forges-2026-11-16c`, automation DLL sha256 prefix 5bc76f4a, worktree
        # at origin/main e66bd5e0d, --keep-parsek, each from its run's own `_save`
        # snapshot (situation gate ORBITING). The facets below are read off the
        # harvested bytes.
        # tylo-bop-recorded <- B45-tylo-bop-transfer, run 2026-11-16_1638, PASS
        # attempt 1 (wall 687 s, first flight). B26's parent relay from the stripped
        # `tylo-park-nerv` out to Bop: a FRESH Tylo-rooted tree e949decf with ONE
        # recording (357fb51a, startBodyName Tylo, terminal Orbiting at Bop), the
        # moon-rooted subject V45M reads.
        "tylo-bop-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 5,
            "recordingIds": ["357fb51afec64cda803550341fe9375f"],
            "schemaGeneration": 4,
        },
        # vall-tylo-recorded <- B43-vall-tylo-transfer, run 2026-11-16_1638, PASS
        # attempt 1 (wall 1,097 s, the first green flight after fix 3, the
        # course-correction node search, PR #2638). B26's parent relay from the
        # stripped `vall-park-nerv` with an elliptical Tylo capture: a FRESH
        # Vall-rooted tree 91205f57 with THREE recordings, one chain of the one
        # vessel (ef182ffd startBodyName Vall -> Tylo, then 6a000db2 and the tip
        # a0ba73e4 at Tylo, terminal Orbiting; only the tip carries a terminal
        # state), the moon-rooted subject V43M reads.
        "vall-tylo-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 3,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 12,
            "recordingIds": ["6a000db202ee4a1d9b52a378fcf611c0",
                             "a0ba73e497014c88a5af8630ea130388",
                             "ef182ffd723f42b591ed029794f551dd"],
            "schemaGeneration": 4,
        },
        # --- THE FIRST AIRCRAFT SUBJECT: A RUNWAY TAKEOFF TO A SPLASHDOWN ----
        # PROVENANCE: air-circuit-recorded <- AIR-1-runway-circuit-splashdown, run
        # 2026-11-16_2218, PASS attempt 1 (wall 465 s, the fourth flight and the
        # first on raw elevator / aileron loops), automation DLL sha256 prefix
        # 118b45ac built from d15595d4, --keep-parsek, from the run's own `_save`
        # snapshot (situation gate SPLASHED,LANDED; diagnostics on the never-merged
        # branch forge-logs-2026-11-16-air1d). The stock Mallard took off from the
        # Runway on gs1-two-stage-pad, flew the three-waypoint circuit at ~1,030 m,
        # glided east and splashed down at lat 0.0545 lon -73.697. ONE committed
        # tree d07b9a6f ('Mallard') with TWO chain recordings of the one vessel:
        # d563455e (chainIndex 0, launchSiteName Runway, startSituation Prelaunch,
        # explicit UT 30.74 -> 393.14, the takeoff roll kept whole by rule 5b) and
        # the optimizer's split at the splash, aacb1976 (chainIndex 1, UT 393.14 ->
        # 427.18, terminal Splashed, spawnedPid 601857151 = the Mallard at rest in
        # the sea, sit SPLASHED). Save clock (FLIGHTSTATE UT) 427.46. The GS1
        # booster from the host stays on the pad as an unrecorded vessel. No lane
        # consumes it yet: AIR-2 was handed it, but a harvest carries no rewind
        # save (Parsek/Saves pruned), so AIR-2 flies the circuit itself and this
        # fixture waits for a replay lane that needs no rewind. The facets below
        # are read off the harvested bytes.
        "air-circuit-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 2,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Splashed": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 8,
            "recordingIds": ["aacb197643994c00882ccebce95eea07",
                             "d563455e5c8942079f50b6caecffee70"],
            "schemaGeneration": 4,
        },
        # --- THE ECCENTRIC-MOON LOOP SUBJECT -----------------------------
        # PROVENANCE: gilly-orbit-recorded <- B24-gilly-orbit, run
        # 2026-08-19_1655, PASS attempt 1 (mission wall 1,075 s, every assertion
        # met with NO parameter moved), --keep-parsek. The crewed Kerbal X upper
        # stage starts already parked in Eve orbit at ~4,986 km, Hohmann-transfers
        # to GILLY and commits in a 27,024 x 26,321 m Gilly park (ecc 0.009).
        #
        # WHY IT EXISTS ALONGSIDE `ike-orbit-recorded`, since both are
        # orbit-rooted same-parent moon transfers: Ike is near-circular (e 0.03),
        # near-equatorial (i 0.2 deg) and its SOI is 32.80% of its own orbital
        # radius, so the phase-lock TOLERANCE there is ~3,420 s wide and any
        # residual disappears into it. Gilly is e 0.55, i 12 deg and SOI/SMA
        # 0.40%, giving tol = SOI/v_orb = 247.6 s at the circular speed (133-460 s
        # across the eccentricity swing) - the tightest duty cycle in the stock
        # system, tighter than Pol's. This is the payload V15M/V15T read, and the
        # first on which a phase-lock residual would be measurable at all.
        #
        # THE ONE-RECORDING TOPOLOGY IS THE CONTRACT, not an accident. B24 ran
        # against the Parsek-stripped `eve-park-kerbalx` for exactly this reason
        # and the seam answered `startrecording
        # recordingId=77f724bb1d4844c3b132a1ccc00a7df3 already=false` (KSP.log
        # 11910) - `already=FALSE`, minting the fresh standalone Eve-rooted tree
        # 355840bc81bf45f8868b7d2508ca6de4. If a future re-harvest reads 2 or 8
        # recordings here that defect is back (8 is the specific number to watch:
        # it is what `eve-orbit-recorded`, the save `eve-park-kerbalx` was
        # stripped from, carries). See done/todo-and-known-bugs-v11.md ->
        # SEAM-STARTRECORDING-JOINS-COMMITTED-TREE.
        #
        # `branchPoints` is EMPTY and must stay so: one craft, no separation event
        # anywhere in the profile (the boosters and the flameout-staged core were
        # shed on B16's Kerbin ascent, two missions upstream).
        #
        # THE SEAM THE LOOP LANES CONSUME, read off the committed `.prec.txt`
        # ORBIT_SEGMENT chain and quoted here because V15M/V15T anchor their
        # brackets on it: SEVEN segments, Eve 0-3 then Gilly 4-6, with the body
        # change at the adjacent `endUT == startUT` pair 15,879,012.441954412.
        # Against the recording's own `explicitStartUT = 15,764,033.04501527`
        # that is a seam offset of 114,979.397 s - the number
        # MissionPeriodicity's `Orbital(Gilly) same-parent ... off=` should
        # reproduce (the V6M convention: measured from the recording's EXPLICIT
        # start, NOT from segment 0's startUT, which here is 15,764,035.545 and
        # would put every bracket 2.500 s off).
        #
        # AND THE DESTINATION TAIL IS ONLY 381.489 s LONG (explicitEndUT
        # 15,879,393.931458754 minus the seam) against a 115,360.886 s span, i.e.
        # 0.33% of the recording. That is by far the shortest destination phase of
        # any loop subject and it is what bounds where V15M/V15T may place a park
        # epoch; it is a property of Gilly's 126,123 m SOI, not of the flight.
        "gilly-orbit-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["77f724bb1d4844c3b132a1ccc00a7df3"],
            "schemaGeneration": 4,
        },
        # --- A TUG THAT DOCKED TWICE AT ONE STATION (RDK-1's host) --------
        # PROVENANCE: bdock-redock-transfer-recorded <- RDK-0-redock-transfer-record,
        # run 2026-12-18_2039, PASS attempt 1, --keep-parsek. On station-pair-lko the
        # tug docks with Station A and takes 75 Ore, docks with Station B and gives
        # it 75, undocks, docks with B again and takes 30 back (net 45 at B): three
        # docks, three undocks, ten recordings in one committed tree; no route.
        "bdock-redock-transfer-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 10,
            "supersedes": 0, "tombstones": 0, "rewind_points": 3,
            "rewind_retirements": 0,
            "terminalStates": {"Docked": 4, "Orbiting": 3},
            "branchPoints": {"Dock": 3, "Undock": 3},
            "minAuthoritativeSidecars": 30,
            "recordingIds": ["1533a138346e44d7b71a15a7277efb82",
                             "53dcd5577eb14798b7fe43435bb1ffe5",
                             "f97f1ee3bb2e4d80ab7482e42203379a"],
            "schemaGeneration": 4,
        },
        # --- TWO STATIONS ON DIFFERENT ORBITS, A WHOLE-LAP COAST BETWEEN THEM --
        # PROVENANCE: station-phasing-recorded <- PHC-0-station-phasing-coast-record,
        # run 2026-12-20_1335, PASS attempt 1, --keep-parsek. On station-pair-lko the
        # tug docks with Station A and takes 75 Ore, undocks, coasts 4721 s (2.45 laps)
        # on rails in one orbit segment of recording bb1348c6, docks with Station B on
        # its own lower orbit and gives it the 75: two docks, two undocks, seven
        # recordings in one committed, unsealed tree; no route.
        "station-phasing-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 7,
            "supersedes": 0, "tombstones": 0, "rewind_points": 2,
            "rewind_retirements": 0,
            "terminalStates": {"Docked": 2, "Orbiting": 3},
            "branchPoints": {"Dock": 2, "Undock": 2},
            "minAuthoritativeSidecars": 24,
            "recordingIds": ["4c24a4fd985a44aeb2f4094dd05d0981",
                             "bb1348c6f8c54dc48471d47b4fe550af",
                             "db1bb850768542ab8bebe1682b2da667"],
            "schemaGeneration": 4,
        },
        # --- TWO STATIONS ON DIFFERENT ORBITS, A COAST UNDER ONE LAP BETWEEN THEM --
        # PROVENANCE: station-direct-recorded <- PHC-1-station-direct-coast-record,
        # run 2026-12-22_0559, PASS attempt 1, --keep-parsek. station-phasing-recorded's
        # flight with a direct transfer: the tug's coast is one on-rails orbit segment of
        # 870.5 s (0.45 of a lap) in recording 7cf9ba6a, so no whole lap can be repeated.
        # 75 Ore taken at Station A and given to Station B: two docks, two undocks, seven
        # recordings in one committed, unsealed tree; no route.
        "station-direct-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 7,
            "supersedes": 0, "tombstones": 0, "rewind_points": 2,
            "rewind_retirements": 0,
            "terminalStates": {"Docked": 2, "Orbiting": 3},
            "branchPoints": {"Dock": 2, "Undock": 2},
            "minAuthoritativeSidecars": 24,
            "recordingIds": ["e6c11e6cd03545399e7608354c127c08",
                             "7cf9ba6a4a054634b29fddbb67cf2490",
                             "49da8b4d380945949c60747b88390524"],
            "schemaGeneration": 4,
        },
        # --- A TUG THAT DOCKS WITH ITS DEPOT TWICE BEFORE IT LEAVES --
        # PROVENANCE: bdock-origin-redock-recorded <-
        # RDK-3-origin-redock-record, --keep-parsek.
        # Station A twice in a row (50, then 25 Ore), Station B (75 delivered). Three
        # docks, three undocks, ten recordings in one committed, unsealed tree; no
        # route.
        "bdock-origin-redock-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 10,
            "supersedes": 0, "tombstones": 0, "rewind_points": 3,
            "rewind_retirements": 0,
            "terminalStates": {"Docked": 4, "Orbiting": 3},
            "branchPoints": {"Dock": 3, "Undock": 3},
            "minAuthoritativeSidecars": 33,
            "recordingIds": ["19d313a609df495e8f6386ba6ff5ecca",
                             "2461311d642548e9a7f9d5ebf721548c",
                             "d877094c4be3455388fb8e93caf9b878"],
            "schemaGeneration": 4,
        },
        # --- A RE-DOCK FLOWN FROM THE STATION'S SIDE --
        # PROVENANCE: bdock-station-flown-recorded <-
        # RDK-4-station-flown-redock-record, --keep-parsek.
        # 25 Ore given to Station B, then Station B itself is flown back onto the tug
        # and 10 Ore go back. Three docks, three undocks, ten recordings in one
        # committed, unsealed tree; no route.
        "bdock-station-flown-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 10,
            "supersedes": 0, "tombstones": 0, "rewind_points": 3,
            "rewind_retirements": 0,
            "terminalStates": {"Docked": 4, "Orbiting": 3},
            "branchPoints": {"Dock": 3, "Undock": 3},
            "minAuthoritativeSidecars": 33,
            "recordingIds": ["575fabef647347498e9a2972807fd3ec",
                             "fe714e57bf6444cfaf5f917b712e6d31",
                             "ea1bc2eafdc147f2b02507514851b2aa"],
            "schemaGeneration": 4,
        },
        # --- A TO B AND BACK TO A, FIVE LAPS DOCKED AT B --
        # PROVENANCE: station-stay-recorded <-
        # STY-0-station-stay-round-trip-record, --keep-parsek.
        # 20 Ore out of Station A, 15 to Station B, 9,798.5 s docked there on rails, a
        # one-lap return, the last 5 Ore to Station A. Three docks, three undocks, ten
        # recordings in one committed, unsealed tree; no route.
        "station-stay-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 10,
            "supersedes": 0, "tombstones": 0, "rewind_points": 3,
            "rewind_retirements": 0,
            "terminalStates": {"Docked": 4, "Orbiting": 3},
            "branchPoints": {"Dock": 3, "Undock": 3},
            "minAuthoritativeSidecars": 33,
            "recordingIds": ["f1a7e98857b74b38bc53c7bbe45f5dce",
                             "eb1c47701b984d2ead31f48346ed21b5",
                             "9f521a60fc3a425299a7ca57d2fad697"],
            "schemaGeneration": 4,
        },
        # --- A TO B TO C, THREE LAPS DOCKED AT B --
        # PROVENANCE: station-trio-recorded <-
        # STY-1-three-station-stay-record, --keep-parsek.
        # 20 Ore out of Station A, 15 to Station B, 5,877.2 s docked there on rails, a
        # one-lap flight to Station C 8 km behind, the last 5 Ore there. Three docks,
        # three undocks, ten recordings in one committed, unsealed tree; no route.
        "station-trio-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 10,
            "supersedes": 0, "tombstones": 0, "rewind_points": 3,
            "rewind_retirements": 0,
            "terminalStates": {"Docked": 3, "Orbiting": 4},
            "branchPoints": {"Dock": 3, "Undock": 3},
            "minAuthoritativeSidecars": 33,
            "recordingIds": ["677db2f6cbfe41ab9669483e6753bddb",
                             "38fc499d9a0f420ca116908eeb1257c2",
                             "3073c28038ee487686598264f1bd966c"],
            "schemaGeneration": 4,
        },
        # --- A 1.0.5 SAVE WITH A LOST SWITCH LINK (SWL-2's host) ---------
        # PROVENANCE: fw24-switch-link-105 <- FW-24-watch-coasts-to-switch-child,
        # run 2026-12-16_2332 (a 1.0.5-shaped build, `parsekWrittenBy = 1.0.5.0`),
        # --keep-parsek. Kerbal X (Valentina and Bob) flown on from the Tracking
        # Station: recording 0e4b... has NO childBranchPointId, the 1.0.5 defect
        # todo SWITCH-LINK-LOST-AT-COMMIT-OLD-SAVES repairs on load (and leaves here,
        # crew aboard). The same save as the xUnit fixture
        # `Source/Parsek.Tests/Fixtures/SwitchLink105/fw24`, gated by
        # `test_switch_link_105_host.py`.
        "fw24-switch-link-105": {
            "trees": 1, "committedTrees": 1, "recordings": 2,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 2},
            "branchPoints": {"VesselSwitchContinuation": 1},
            "minAuthoritativeSidecars": 8,
            "recordingIds": ["0e4b065b576947f0925ddeb79f447bd7",
                             "5e01fa79-3ba5-46b4-9535-4a47359e479c"],
            "schemaGeneration": 4,
        },
        # --- THE FIRST JOOL-MOON LOOP SUBJECT ----------------------------
        # PROVENANCE: laythe-orbit-recorded <- B25-laythe-orbit, run
        # 2026-08-19_2039, PASS attempt 1 (mission wall 742 s, the full phase
        # chain through ORBIT-COMMITTED), --keep-parsek. THE SUITE'S FIRST
        # RECORDING OF AN INWARD TRANSFER: the crewed Duna Rocket starts already
        # parked in JOOL orbit at ~584,321 km - 3.28x Pol's orbit, i.e. OUTSIDE
        # the whole moon system - and transfers DOWN to Laythe on a retrograde
        # ejection, so the intercept is the transfer's PERIAPSIS and the
        # home-frame apoapsis never moves. Every prior b5 moon transfer went the
        # other way.
        #
        # IT TOOK TWO FLIGHTS, AND FLIGHT 1 IS WHY THE PINS BELOW CAN BE TRUSTED.
        # Flight 1 (`_1948` / `_2001`, both INVALID(driver-flake)) flew the
        # identical profile clean through capture and delivered an
        # 86,843 x 55,089 m Laythe park at ecc 0.028 that the lane's own declared
        # `parkMinPeriapsisMeters = 60000` refused - a healthy park 4,911 m below
        # a floor written before anyone had measured what a 163.5 s capture burn
        # at 5.40 m/s^2 does to a periapsis (it drops it ~15.4 km, systematically:
        # 15,382 m then 15,415 m). The floor was resized to 52,000 off that
        # measurement and flight 2 green'd on the first attempt.
        #
        # THE ONE-RECORDING TOPOLOGY IS THE CONTRACT, not an accident. B25 runs
        # against the Parsek-stripped `jool-park-nerv` for exactly this reason and
        # its seam answered `startrecording
        # recordingId=370d38246d6e42848f140884081428af already=false` -
        # `already=FALSE`, minting the fresh standalone JOOL-rooted tree
        # 0ffee6458331466481f5c7aa0212b515. If a future re-harvest reads 2 or FIVE
        # recordings here that defect is back (5 is the specific number to watch:
        # it is what `jool-orbit-recorded`, the save `jool-park-nerv` was stripped
        # from, carries). See done/todo-and-known-bugs-v11.md ->
        # SEAM-STARTRECORDING-JOINS-COMMITTED-TREE.
        #
        # `branchPoints` is EMPTY and must stay so: one craft, no separation event
        # anywhere in the profile (everything sheddable came off on B18-B22's
        # Kerbin ascent and interplanetary legs, several missions upstream).
        #
        # THE SEAM THE LOOP LANES CONSUME, read off the committed `.prec.txt`
        # ORBIT_SEGMENT chain and quoted here because V16M/V16T anchor their
        # brackets on it: TEN segments, Jool 0-5 then Laythe 6-9, with the body
        # change at the adjacent `endUT == startUT` pair 28,814,456.826437414.
        # Against the recording's own `explicitStartUT = 27,787,320.719510831`
        # that is a seam offset of 1,027,136.107 s - the number
        # MissionPeriodicity's `Orbital(Laythe) same-parent ... off=` should
        # reproduce (the V6M convention: measured from the recording's EXPLICIT
        # start, NOT from segment 0's startUT, which here is 27,787,323.260 and
        # would put every bracket 2.540 s off - the same ~2.5 s trap Gilly's and
        # Ike's fixtures both carry).
        #
        # TWO PROPERTIES THAT MAKE THIS SUBJECT DIFFERENT FROM EVERY PRIOR ONE.
        # (1) THE SPAN IS 1,029,702.298 s = 19.435 LAYTHE PERIODS, so
        # `QuantizeCadenceToMultipleOfP` should take k = 20 and the loop cadence
        # is TWENTY moon periods rather than the one every previous loop subject
        # had - the suite's first k > 1 cadence, and the whole reason the V16 pair
        # exists. (2) ALL FOUR Laythe-framed segments are the APPROACH HYPERBOLA
        # (`sma = -2,107,372.848 ecc = 1.2713`); the captured park itself is the
        # 356.780 s tail after the last closed segment (28,816,666.237 ->
        # explicitEndUT 28,817,023.017), which is where V16M's park epoch has to
        # sit and is NOT where the destination phase's 70.7% point falls.
        "laythe-orbit-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["370d38246d6e42848f140884081428af"],
            "schemaGeneration": 4,
        },
        # --- THE CROSS-PARENT (MOON-TO-MOON) LOOP SUBJECT ----------------
        # PROVENANCE: vall-transfer-recorded <- B26-laythe-vall-transfer, run
        # 2026-08-20_1752, PASS attempt 1 (mission wall 1,408 s), --keep-parsek.
        # **THE FIRST COMPLETED MOON-TO-MOON TRANSFER IN THE SUITE**, and it took
        # THREE FLIGHTS across two mission shapes to produce - which is why the
        # provenance is a story rather than a run id:
        #   FLIGHT 1 (2026-08-19) refused in PLAN-TRANSFER: MechJeb 2.15.1's
        #     OperationInterplanetaryTransfer cannot plan from a MOON-PARKED
        #     origin (`NextTimeOfRadius: given radius of 3723645.81113302 is
        #     never achieved`). Not a Parsek defect and not a spec defect; filed
        #     as MECHJEB-INTERPLANETARY-PLANNER-REJECTS-MOON-ORIGIN.
        #   FLIGHT 2 (2026-08-20) flew the PARENT-RELAY mode built in response.
        #     Its core worked - the whole two-stage phase flow and
        #     `escapedHomeSoi met=True` - but it measured two defects: an escape
        #     sized for a hyperbolic excess AT INFINITY where KSP hands over AT
        #     THE SOI BOUNDARY (3.12x over), and a coast-warp thrash on a
        #     `time_to_soi` that flapped between two candidate encounters.
        #   FLIGHT 3 (2026-08-20) flew both fixes green, end to end through
        #     ORBIT-COMMITTED. THIS FIXTURE IS ITS PRODUCT.
        #
        # WHY IT EXISTS ALONGSIDE the three same-parent moon subjects: Vall is
        # NOT a child of Laythe, so a Laythe-rooted recording targeting Vall is
        # the CROSS-PARENT class `IsSameParentTarget` sends to `ApplyReaim`
        # rather than to the phase-lock solver. Ike/Gilly/Laythe all measured
        # `method=single-orbital`; this is the payload that lets V17M/V17T
        # measure whether the OTHER road exists. **THE ROUTING IS UNMEASURED** -
        # this fixture is the subject, not the answer.
        #
        # THE ONE-RECORDING TOPOLOGY IS THE CONTRACT, not an accident: B26 ran
        # against the Parsek-stripped `laythe-park-nerv` for exactly that reason.
        # `branchPoints` is EMPTY and must stay so - one craft, no separation
        # event anywhere in the profile.
        #
        # THE BYTES V17M/V17T ANCHOR ON, read off this fixture and quoted here
        # because both lanes' jump tables are derived from them:
        #   explicitStartUT  28,817,026.617051531   (UT0 - the V6M convention;
        #                    segment 0's startUT is 28,817,029.317051470, a
        #                    2.700 s gap, and using it would put every bracket
        #                    2.7 s off)
        #   explicitEndUT    28,896,846.042240269
        #   span             **79,819.425188738 s**
        #   THIRTEEN ORBIT_SEGMENTs and **TWO** body-change seams, which no prior
        #   loop subject has had:
        #     ESCAPE  Laythe->Jool at 28,823,386.230090793  (offset 6,359.613)
        #     ARRIVAL Jool->Vall   at 28,892,466.219888370  (offset 75,439.603)
        #   destination phase  4,379.822 s, of which the last ORBIT_SEGMENT ends
        #     at 28,896,012.542259 - so the recording closes with an
        #     **833.500 s SEGMENT-LESS PARKED TAIL** (the B25/V16M shape: the
        #     Vall segments 10-12 are all the APPROACH HYPERBOLA, sma
        #     -2,733,908.68 ecc 1.1715, and the captured park carries no closed
        #     segment of its own). V17M's park epoch is based on that TAIL, not
        #     on the whole destination phase.
        #   save clock (FLIGHTSTATE UT)  28,896,848.582240213
        #   pointCount 746, endpointBodyName Vall, endpointPhase 3
        "vall-transfer-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["625d63e022c449d6a44b5269c8b54a21"],
            "schemaGeneration": 4,
        },
        # --- THE TYLO SUBJECT (coverage wave 11, roadmap G9) --------------
        # PROVENANCE: tylo-orbit-recorded <- B33-tylo-orbit, run
        # 2026-09-25_2246, PASS attempt 1 (mission wall 719 s), --keep-parsek,
        # automation DLL a144d0c8bb3ed514 (origin/main 9b54ab140, no C# change).
        # B25's orbit-start machine re-pointed at Tylo from the Parsek-stripped
        # `jool-park-nerv`: `startrecording ... already=false` minted the
        # standalone Jool-rooted tree f1f73e8a500c442d892872c3d70c9fe5; arrival
        # periapsis 131,971 m against a 1,000 km request (k 0.13 at req/SOI 9.2%);
        # park 147,371 x 129,600 m, ecc 0.012, inc 12.7 deg. Ten ORBIT_SEGMENTs,
        # Jool 0-4 then Tylo 5-9, seam 29,006,875.302; explicitStartUT
        # 27,787,320.500, explicitEndUT 29,017,597.493 (a 340.160 s segment-less
        # parked tail after the last Tylo segment, the B25 shape). V28M's jump
        # table is derived from these bytes.
        "tylo-orbit-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["ec77261b75234232aaf0da61d9dfe2d5"],
            "schemaGeneration": 4,
        },
        # --- THE BOP SUBJECT (coverage wave 11, roadmap G9) ---------------
        # PROVENANCE: bop-orbit-recorded <- B34-bop-orbit, run 2026-09-25_2346, PASS attempt 1
        # (mission wall 600 s), --keep-parsek, automation DLL a144d0c8bb3ed514.
        # B25's orbit-start machine re-pointed at Bop from `jool-park-nerv`:
        # `already=false` minted the standalone Jool-rooted tree de6ef1e8c4644b3b8fe3c3213bf55bd9;
        # arrival periapsis 125,312 m against a 250 km request (k 0.50); park
        # 134,714 x 134,706 m, circular, inc 21.8 deg. 11 ORBIT_SEGMENTs, the last 5 Bop-framed, seam
        # 29,535,228.746; explicitStartUT 27,787,320.680, explicitEndUT 29,537,422.363 (a 288.220 s
        # segment-less parked tail). V29M's jump table is derived from these bytes.
        "bop-orbit-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["59887db1e5e84156b53d06590fc6f380"],
            "schemaGeneration": 4,
        },
        # --- THE POL SUBJECT (coverage wave 11, roadmap G9) ---------------
        # PROVENANCE: pol-orbit-recorded <- B35-pol-orbit, run 2026-09-25_2357, PASS attempt 1
        # (mission wall 567 s), --keep-parsek, automation DLL a144d0c8bb3ed514.
        # B25's orbit-start machine re-pointed at Pol from `jool-park-nerv`:
        # `already=false` minted the standalone Jool-rooted tree 05d66e3b02ff4e16872defbee8da1a54;
        # arrival periapsis 254,354 m against a 200 km request (k 1.27); park
        # 256,242 x 256,120 m, ecc 0.0002, inc 11.2 deg. 11 ORBIT_SEGMENTs, the last 5 Pol-framed, seam
        # 30,101,387.284; explicitStartUT 27,787,320.660, explicitEndUT 30,104,260.340 (a 255.000 s
        # segment-less parked tail). V30M's jump table is derived from these bytes.
        "pol-orbit-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["167849be8ad84b758c9c0e1a2a6d07a3"],
            "schemaGeneration": 4,
        },
        # --- THE SECOND CROSS-PARENT (MOON-TO-MOON) SUBJECT --------------
        # PROVENANCE: mun-minmus-recorded <- B30-mun-minmus-transfer, run
        # 2026-08-24_1536_B30-mun-minmus-transfer (2026-08-24), PASS attempt 1
        # (mission wall 2,320 s / run wall 2,377 s - the full twenty-phase chain
        # through ORBIT-COMMITTED with all eight telemetry assertions met),
        # harvested --keep-parsek. DLL PROVENANCE: flown on the post-PR-#1523
        # DLL with **auto-merge recordings ON**, deployed hash prefix
        # 27f5f31907efce27.
        #
        # WHY IT EXISTS ALONGSIDE vall-transfer-recorded, its sibling directly
        # above: roadmap gap G4 wanted the SECOND moon-to-moon transfer and a
        # REPLICATION of B26's shape at a SECOND parent. Mun and Minmus are
        # sibling moons of Kerbin, so `IsSameParentTarget` classifies this
        # CROSS-PARENT exactly as Laythe/Vall. It was flown via B26's flag-gated
        # PARENT-RELAY mode (`parentRelayTransfer`), inherited verbatim; the only
        # code the lane needed was one cited `mlib.STOCK_BODY_GRAVITY` row for
        # Mun. What DIFFERS from the Jool subject is worth stating, because it is
        # what makes this a replication rather than a duplicate: a DIFFERENT
        # parent (Kerbin, whose SOI is only 7.01x Mun's orbital radius against
        # Jool's 90.35x Laythe's) and an INCLINED target (Minmus ~6 deg, where
        # Laythe/Vall are coplanar). **THE ROUTING IS UNMEASURED** - this fixture
        # is the subject, not the answer; V21M/V21T read it and gate on nothing.
        #
        # THE ONE-RECORDING TOPOLOGY IS THE CONTRACT, not an accident: B30 ran
        # against the Parsek-stripped `mun-park-kerbalx` for exactly that reason.
        # `branchPoints` is EMPTY and must stay so - one craft, no separation
        # event anywhere in the profile. Both body-change seams were SUPPRESSED
        # in tree mode by the recorder (`SOI change boundary suppressed in tree
        # mode: Mun to Kerbin` and `... Kerbin to Minmus`), so the recording
        # stayed cohesive across both.
        #
        # THE BYTES V21M/V21T ANCHOR ON, read off this fixture:
        #   tree id          029afab30803454894b02be12567af81
        #   recordingId      a219b5a47df14988987b1f02a976fc0b
        #   explicitStartUT  21,747.140307940532
        #   explicitEndUT    305,651.766077061360
        #   TRACK_SECTION envelope (THE SPAN, per the span-end trap - NOT the
        #     point list): 21,747.100307940530 -> 305,654.546077063950,
        #     spanDur **283,907.445769123 s**, 36 sections
        #   THIRTEEN ORBIT_SEGMENTs, body roster Mun x3 / Kerbin x7 / Minmus x3,
        #   and TWO body-change seams:
        #     ESCAPE  Mun->Kerbin    at 38,842.400559838  (offset from envelope
        #       start 17,095.300251898)
        #     ARRIVAL Kerbin->Minmus at 288,977.964167143 (offset 267,230.863859202)
        #     both are exact adjacent endUT == startUT pairs
        #   last ORBIT_SEGMENT ends at 304,859.806076324, so the recording closes
        #     with a **794.740000740 s SEGMENT-LESS PARKED TAIL** (the
        #     B25/V16M/V17M shape; the three Minmus segments are the approach
        #     hyperbola and the captured park carries no closed segment of its
        #     own). V21M's park epoch is based on that TAIL.
        #   save clock (FLIGHTSTATE UT)  305,655.666077064990
        #   pointCount 1444, endpointBodyName Minmus, endpointPhase 3,
        #     terminalState 0 (Orbiting)
        #   authoritative sidecars: 4 (.pann, .prec, _ghost.craft, _vessel.craft)
        #     plus the committed .prec.txt mirror
        "mun-minmus-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["a219b5a47df14988987b1f02a976fc0b"],
            "schemaGeneration": 4,
        },
        # --- THE FIRST RETURN-DIRECTION SUBJECT --------------------------
        # PROVENANCE: jool-return-recorded <- B28-laythe-jool-return, run
        # 2026-08-20_2330, PASS attempt 1 (mission wall 474.6 s, the full chain
        # through ORBIT-COMMITTED with all eight assertions met), --keep-parsek.
        # The crewed Duna Rocket departs the Parsek-stripped `laythe-park-nerv`
        # park, fires ONE prograde escape node out of Laythe's SOI and
        # circularizes into a 19,728,666 x 19,728,629 m JOOL park at ecc 7.3e-7 -
        # its own PARENT.
        #
        # WHY IT EXISTS ALONGSIDE the five orbit-rooted subjects above, all of
        # which are OUTBOUND: this is the only recording in the corpus whose
        # target is an ANCESTOR of its launch body. That shape is what makes the
        # V19 pair's routing reading possible at all - `IsSameParentTarget` asks
        # only whether the target is a direct CHILD, so the relation is
        # DIRECTIONAL and no committed subject had ever exercised the inversion.
        #
        # STRUCTURALLY it is the B25/V16M shape: EIGHT ORBIT_SEGMENTs (Laythe
        # 0-3, Jool 4-7) across ONE body-change seam at 28,823,386.197673805,
        # and a SEGMENT-LESS parked tail from 28,828,820.894 to the recording's
        # end at 28,829,017.014 (the capture burn plus the 180 s park dwell). The
        # segment-less tail is load-bearing for V19T, whose TS init walk can skip
        # a loop-armed base recording `noOrbit=1` at an epoch inside it - the
        # measured V17T outcome on the same shape - so a re-harvest that changed
        # the tail would move that lane's posture, not just its numbers.
        "jool-return-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["28f5cc0158c8461eb995ea1e505aa67e"],
            "schemaGeneration": 4,
        },
        # PROVENANCE: kerbin-return-recorded <- B29-jool-kerbin-return FLIGHT 3, run
        # 2026-08-27, PASS attempt 1 (MISSION-OK, wall 2,103 s, all eight assertions
        # met), --keep-parsek. The crewed Duna Rocket departs the Parsek-stripped
        # `jool-park-nerv` park on a TWO-STAGE PARENT RELAY - a 272.36 m/s escape node
        # out of Jool's SOI, then a 1,455.20 m/s Sun-frame Hohmann node, two corrections
        # totalling 22.97, and a -1,350.10 m/s capture into a 99,928 x 6,041,092 m KERBIN
        # ellipse at ecc 0.809 inc 16.44.
        #
        # **IT IS THE FIRST RECORDING IN THE CORPUS THAT ARRIVES AT KERBIN FROM ANOTHER
        # PLANET**, which is why it exists alongside `jool-return-recorded` (the
        # moon-to-parent inversion) rather than duplicating it: that one closed the
        # moon-to-parent half of G2, this one closes the planet-to-Kerbin half, and the
        # V20 pair reads the RENDER of the arrival off these bytes.
        #
        # STRUCTURALLY it is the longest-span subject in the corpus by a wide margin:
        # EIGHTEEN ORBIT_SEGMENTs (Jool 0-4, Sun 5-13, Kerbin 14-17) across **TWO**
        # body-change seams at 36,198,519.425954551 (Jool->Sun) and 60,366,070.331327148
        # (Sun->Kerbin), 42 TRACK_SECTIONs (24 `ref=0`, 18 `ref=2`, zero `ref=1`), a
        # TRACK_SECTION envelope of [27,787,321.139510822, 60,393,896.914155044] =
        # 32,606,575.774644222 s, and a **391.700 s SEGMENT-LESS parked tail** from the
        # last ORBIT_SEGMENT's end at 60,393,505.214090839 - the capture burn fires
        # INSIDE that tail, so the Kerbin conics on disk are the HYPERBOLIC approach
        # (sma -392,274.880 m, ecc 2.7877) and never the delivered park.
        # THE SEGMENT-LESS TAIL AND THE TWO SEAMS ARE BOTH LOAD-BEARING for the V20 pair
        # (jump placement, the TS init-walk reading, and a `recordings` count window that
        # must admit TWO splittable candidates rather than one), so a re-harvest that
        # changed either would move those lanes' posture and not just their numbers.
        "kerbin-return-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["6d171d14ef474fbf95c69ada863bda12"],
            "schemaGeneration": 4,
        },
        # --- THE MOON LOOP-VALIDATION PAIR -------------------------------
        # PROVENANCE: mun-orbit-recorded  <- B11-mun-orbit, run
        # 2026-08-08_1458, PASS attempt 1, wall 1321 s (harvested
        # --keep-parsek from the produced b2-lko-craft save).
        # minmus-orbit-recorded <- B12-minmus-orbit, run 2026-08-08_1441,
        # PASS attempt 1, wall 630 s. Both harvests passed the
        # --expect-situation ORBITING gate on the parked craft.
        #
        # Both are the SAME shape and differ only on the target body: the
        # stock Kerbal X flown by the capture-enabled b5 machine, committed
        # MID-MISSION while parked in the target body's SOI. That is why the
        # topology is 8 recordings rather than the duna lane's 2 - this
        # launcher sheds six radial boosters plus one flameout-staged
        # remnant, where the B17 DD1 probe sheds one booster.
        #
        # WHY THE TWO TERMINAL MAPS DIFFER, and why that is not a defect. The
        # Minmus profile's flameout fires during ASCENT (gate
        # `flameoutStages 0->1` at ut 468.173 on run _1441, matching recording
        # c3b7b530's start 468.17328536978187) and leaves its remnant in
        # KERBIN ORBIT, so Orbiting 2 = Minmus-parked craft + that core. The
        # Mun profile's fires during CORRECTION-BURN (ut 4900.476 on run
        # _1458, matching recording 10da4419's start 4900.475848693869) and
        # drops its remnant on a Kerbin-impacting trajectory, where it reads
        # Destroyed. THE MUN MAP IS THEREFORE {Orbiting 1, Landed 1,
        # Destroyed 6}, NOT "Destroyed 7" - an earlier draft of this comment
        # wrote 7 and contradicted the dict two lines below it. Root-caused
        # 2026-08-08 - see the B11-TERMINAL-TOKEN-NEVER-TRUE entry in
        # todo-and-known-bugs.md and the B11 spec header. Pin what each
        # fixture MEASURED; do not harmonize them.
        "mun-orbit-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 8,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            # Orbiting 1 = the Mun-parked committed craft (SMA 339,568.968 m,
            # ecc 0.000126, ref Mun = ~139.6 km altitude).
            # Landed 1 = ONE OF THE FIRST ASCENT-SHED RADIAL BOOSTERS
            # (998cc41e, recording start 48.48, down beside the pad at
            # lat -0.104 lon -74.545 alt 67.99) - NOT the flameout-staged
            # remnant, which an earlier draft of this comment named here and
            # which is the opposite of what the save says.
            # Destroyed 6 = the other five radial boosters PLUS the
            # flameout-staged remnant (10da4419, recording start
            # 4900.475848693869 = the `flameoutStages 0->1` gate fire). That
            # remnant is Destroyed on all three measured B11 flights; the row
            # that actually flips class between flights is one of the first
            # booster pair (998cc41e / a834e40a, same start UT 48.48).
            "terminalStates": {"Orbiting": 1, "Landed": 1, "Destroyed": 6},
            "branchPoints": {"JointBreak": 5},
            "minAuthoritativeSidecars": 32,
            "recordingIds": ["0fd603e389b94d6488d92f4e3c6b7957",
                             "10da441999fb4ff7a09bf6be0f068d48",
                             "595e99bfbba74b9990daa5f16bf786c6",
                             "5e44719ae936481489e22d72707d9225",
                             "998cc41e5ce64a3681fff8df9efe802e",
                             "a834e40aebfd4b8090b32bd8221e5e92",
                             "c9e18b4c9be848698bcc5fe445b95574",
                             "e8fc9f46072b42a2b8d3c39de23c64d2"],
            "schemaGeneration": 4,
        },
        # --- THE SPLIT-RULE-VERSION-3 REPLAY SUBJECT ---------------------
        # PROVENANCE: mun-orbit-recorded-v3 <- B11-mun-orbit, run
        # 2026-11-21_1612, attempt 1 (mission OK; the run read
        # PARSEK-FAIL(expectation) on recordings.count alone, the window the
        # v3 cuts moved and that dfa5b9975 re-pinned), --keep-parsek through
        # the --expect-situation ORBITING gate, from the run's own `_save`
        # snapshot. The same flight profile as `mun-orbit-recorded`, but
        # committed under split rule version 3, so every row carries
        # `splitRuleVersion = 3` and the main craft is FIVE chain segments
        # (chain c7dfaf33...) instead of one: the commit-time pass cut it at
        # PersistedPhaseChange 213.08 (ascent | space), OrbitInsertionBurnEnd
        # 300.77 (circularization | orbit), DepartureBurnStart 1872.79
        # (orbit | transfer) and CaptureBurnEnd 21593.12 (transfer | orbit,
        # Mun), read off that run's `Split candidate (` / `Split roles:`
        # lines. 12 recordings = 5 chain segments + 7 debris. `trees` is 1
        # although the file holds TWO RECORDING_TREE nodes: the second is the
        # in-flight copy (isActive = True) of the same tree id, which the
        # consumer lane discards after its LoadGame. Consumer:
        # GS-13-mun-v3-chain-loop-replay.
        # Orbiting 1 = the Mun-parked last segment 350424844d47...; Destroyed
        # 7 = the seven debris rows; the four earlier chain segments carry no
        # terminal state.
        "mun-orbit-recorded-v3": {
            "trees": 1, "committedTrees": 1, "recordings": 12,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1, "Destroyed": 7},
            "branchPoints": {"JointBreak": 5},
            "minAuthoritativeSidecars": 46,
            "recordingIds": ["090d5cbad16045868b10a7abae12ba20",
                             "18ded26b320a412e92a110f060ca1de9",
                             "3174f19b2fde4a46a23608cb70f949dd",
                             "350424844d47407da6419864e04e31d3",
                             "690ef7eadb204ad7a5b9cc84bdd4b0e1",
                             "69c67725ff4148d6914cf9a85d922859",
                             "6e843fdeb01d4afabd7f009f3b1b178d",
                             "79e885c790ec4dafad6f047e6632e35a",
                             "920196de84fc48ed9638fd3ef8b1b631",
                             "ae8c238d54a34d96b2c29ea35a42010a",
                             "ddfe3404438e4458b96e1e0c09217b00",
                             "f679dbeae178460ca06b604bda6cb883"],
            "schemaGeneration": 4,
        },
        "minmus-orbit-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 8,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            # Orbiting 2 = the Minmus-parked committed craft (SMA 98,463.595 m,
            # ecc 0.000292, ref Minmus = ~38.5 km altitude) PLUS the
            # flameout-staged remnant this profile leaves in Kerbin orbit
            # (c3b7b530, recording start 468.17328536978187 = run _1441's
            # `flameoutStages 0->1` gate fire at ut 468.173).
            # Destroyed 6 = the six radial boosters.
            "terminalStates": {"Orbiting": 2, "Destroyed": 6},
            "branchPoints": {"JointBreak": 5},
            "minAuthoritativeSidecars": 32,
            "recordingIds": ["6daa39387478442dad20c1f7aeec3ec3",
                             "7304b9a00fc245349640367b051fbeb7",
                             "882cb2239abb49558599c3b1291f851d",
                             "96ecd888bb2f43929b7647ca14e4697e",
                             "9bb8ea185d804b0c81242c1a1a9930a0",
                             "a46c58f4f3e84894ada41e84c8666f1e",
                             "c3b7b530f58a4068b559e5367dcf16a2",
                             "ce180cdd0d794a83ba2bc4430ca29056"],
            "schemaGeneration": 4,
        },
        # --- A SHIP WITH A DOCKING PORT IN MINMUS ORBIT ------------------
        # PROVENANCE: minmus-dock-ship-recorded <- MDK-0-minmus-docking-ship-record, run
        # 2026-12-24_0250, --keep-parsek. B12's flight by the docking Kerbal X, cut by split
        # rule 4: the ship in five pieces (212.4 ascent, 301.2 circularization, 454.4 the stage
        # drop, 279428.6 the capture), six boosters, and the spent stage left round Kerbin
        # (2d72b9e2, whose drop made the rewind point).
        "minmus-dock-ship-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 12,
            "supersedes": 0, "tombstones": 0, "rewind_points": 1,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 2, "Destroyed": 6},
            "branchPoints": {"JointBreak": 5},
            "minAuthoritativeSidecars": 44,
            "recordingIds": ["bc57d9b49c9d4f88b03541459637ec36",
                             "5dd04afb648f46fdb5514de56cbb3787",
                             "5132c0547bff48d8b20e4e661eafebc7",
                             "c7cc3bd6a8474adf85223b14858bae0e",
                             "2188178f190144c88408815019d31e8e",
                             "2d72b9e23ed142a0b10040d6911bd9d2"],
            "schemaGeneration": 4,
        },
        # PROVENANCE: minmus-station-recorded <- MDK-1-minmus-station-dock-record, run
        # 2026-12-24_0816, --keep-parsek. minmus-dock-ship-recorded's twelve rows and, appended to
        # their chain, the hop to the first Minmus station (3b27ef85), the docked pair (c653838f),
        # the ship and the station after the undock.
        "minmus-station-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 16,
            "supersedes": 0, "tombstones": 0, "rewind_points": 2,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 4, "Destroyed": 6, "Docked": 1},
            "branchPoints": {"JointBreak": 5, "Dock": 1, "Undock": 1},
            "minAuthoritativeSidecars": 60,
            "recordingIds": ["bc57d9b49c9d4f88b03541459637ec36",
                             "2188178f190144c88408815019d31e8e",
                             "3b27ef8562af474a91b7ef10189b6020",
                             "c653838fe3d54cc9b869faee8537abca",
                             "9d4b821e14a5466693592755be930c9b",
                             "1fee0e5d85dd4461ad0d2ea1b980f16f"],
            "routes": NO_ROUTES_FACET,
            "schemaGeneration": 4,
        },
        # --- A MINER THAT STARTS AS A LAUNCH WITH ORE ABOARD ---------------
        # PROVENANCE: miner-launch-recorded <- MINE-17-launched-miner-mining-start-clamp, run
        # 2026-12-24_0808, --keep-parsek; the lane's own route is not in it.
        "miner-launch-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 4,
            "supersedes": 0, "tombstones": 0, "rewind_points": 1,
            "rewind_retirements": 0,
            "terminalStates": {"Docked": 1, "Landed": 2},
            "branchPoints": {"Dock": 1, "Undock": 1},
            "minAuthoritativeSidecars": 14,
            "recordingIds": ["30f79907f66749e48e5c3d50505996bf",
                             "7e397ba4aa0a4897b6098aefbea7bec2",
                             "7ed44dc524b34656b3c60fb5cd998a91",
                             "1c5d890385d340dcb44bbb7c51ddc40e"],
            "routes": dict(NO_ROUTES_FACET, promptedCandidates=1),
            "schemaGeneration": 4,
        },
        # --- TWO FLIGHTS OF ONE LANDED ROVER, NOT MARKED -------------------
        # PROVENANCE: rover-two-flights-unmarked <- FW-43-landed-ship-stands-until-its-next-flight,
        # run 2026-12-29_0535, its save after the rewind, minus one line (test_rover_two_flights_unmarked).
        "rover-two-flights-unmarked": {
            "trees": 1, "committedTrees": 1, "recordings": 2,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 2},
            "branchPoints": {"VesselSwitchContinuation": 1},
            "minAuthoritativeSidecars": 6,
            "recordingIds": ["019042c3b8f347fd8c030a274e3372f3",
                             "c0438749-c126-40aa-be93-f0c49b842508"],
            "routes": NO_ROUTES_FACET,
            "schemaGeneration": 4,
        },
        # --- A STATION THAT WAITS FOR ITS DOCKING AFTER A REWIND -----------
        # PROVENANCE: dkn-dock-rewound <- WSH-5-station-drawn-until-the-depot-docks, run
        # 2026-12-30_2325, its save after the rewind, the station's recording edited (test_dkn_dock_rewound).
        "dkn-dock-rewound": {
            "trees": 2, "committedTrees": 2, "recordings": 3,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 2, "Docked": 1},
            "branchPoints": {"Dock": 1},
            "minAuthoritativeSidecars": 8,
            "recordingIds": ["b8f3ad341e6b4215883cdc4fdaa356ae",
                             "bf47eb6bccaf4b4487c39a0c5c330c3b",
                             "e3fd53782ce249c7ae2239ffd3425780"],
            "routes": NO_ROUTES_FACET,
            "schemaGeneration": 4,
        },
        # --- THE EVE (INWARD-TRANSFER) LOOP-VALIDATION FIXTURE ------------
        # PROVENANCE: eve-orbit-recorded <- B16-eve-orbit, run
        # 2026-08-11_0718, PASS attempt 1, wall 1843 s / mission 1769 s
        # (result JSON archived in that worktree's harness/results/).
        # Harvested --keep-parsek through the --expect-situation ORBITING
        # gate from the produced b2-lko-craft save. Same stock Kerbal X /
        # capture-enabled b5 machine as the moon pair, committed MID-MISSION
        # while parked at Eve (pe 4,985,446 / ap 4,986,170 m alt, ecc ~0;
        # capturedInTargetOrbit read 0.000, gate window pe>=500 km /
        # ap<=13,000 km / ecc<=0.25, park below Gilly's 14,175 km shell).
        #
        # Orbiting 2 = the Eve-parked committed craft (75a6ab25,
        # terminalOrbitBody=Eve on the run's own CommitTreeFlight terminal
        # line) PLUS the flameout-staged remnant left in KERBIN orbit
        # (081b06e8, terminalOrbitBody=Kerbin; recording start
        # 11,830,586.218 = the TRANSFER-BURN Mainsail flameout at the
        # ejection). The Minmus-shaped map, not the Mun one - the remnant's
        # class is profile-dependent; pin what each fixture MEASURED.
        # Destroyed 6 = the six radial boosters.
        #
        # SPAN (measured off this fixture's .prec.txt mirrors, min/max over
        # all ut/startUT/endUT keys): spanStart 34.680, spanEnd
        # 15,764,030.825, span 15,763,996.145 s = 1.0733 Kerbin-Eve
        # synodic periods (14,687,035.419 s). This fixture's loop unit
        # therefore sits in the span>synodic regime (cadence != synodic,
        # PadAlignLaunch declines) - the consumer lane must measure the
        # schedule off the MissionConfig echo, never assume the moon/duna
        # lanes' cadence == synodic shape.
        "eve-orbit-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 8,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 2, "Destroyed": 6},
            "branchPoints": {"JointBreak": 5},
            "minAuthoritativeSidecars": 32,
            "recordingIds": ["081b06e81737471fb5d85f3e0e92d49b",
                             "0b4193a0540e4fa7af9890fe4ba5c10d",
                             "2f3bf43348534202b226afbb6ae00ce9",
                             "75a6ab25a0f445219a82b7b841e44ba8",
                             "7d373f22d0a04ff2a58d43bbcca47757",
                             "8eda6186afcd46db81551ada10dcef9a",
                             "c5403bf4a1144815bfa0d8691e38a587",
                             "fbc705e91fcd4b5a8176cf5493807a0b"],
            "schemaGeneration": 4,
        },
        # --- THE DRES PROGRAM'S ORBIT FIXTURE ----------------------------
        # PROVENANCE: dres-orbit-recorded <- B19-dres-orbit, run
        # 2026-08-12_0047, PASS attempt 1, wall 2981 s. Harvested with
        # `harvest_bdock_station.py --keep-parsek --expect-situation
        # ORBITING` from the produced b18-dres-pad save (the gate passed on
        # 'Duna Rocket' ORBITING at Dres). NO fresh driven run was needed and
        # NOTHING was hand-edited: the green run's produced save survived the
        # step-3 re-provision untouched (provisioning rebuilds GameData, not
        # saves), so the committed bytes ARE that flight's own output. Every
        # number below was re-measured off THESE COMMITTED BYTES with
        # saveparse.parse_parsek_scenario + observed_structure_facets and is
        # identical to that run's saveParse verifier facets.
        #
        # WHAT THE FIVE RECORDINGS ARE, by measured span UT -- worth writing
        # down because the count alone cannot distinguish them:
        #   bc4a3a6d  main orbiter, ut 26.2 -> 20,393,407.1 (the 20.393M
        #             game-second loop-unit span), 1,546 points, Orbiting/Dres
        #   a6177cfb  ascent booster, ut 97.1 -> 111.9, Destroyed
        #   902b516c  ascent booster, ut 97.1 -> 111.7, Destroyed
        #   e3c055b7  core Mainsail stack dropped by MechJeb AUTOSTAGE during
        #             ascent, ut 1,697.3 -> 1,703.3, Orbiting/Kerbin
        #   a547f78a  Skipper stack dropped by the JETTISON phase, ut 2,699.5
        #             -> 2,704.2 (exactly the JETTISON window), Orbiting/Kerbin
        # So 3 of the terminals are Orbiting and only 2 are Destroyed, and two
        # of the Orbiting three are parked DEBRIS at Kerbin rather than the
        # Dres orbiter -- a consumer asserting "Orbiting == the payload" would
        # be wrong on this fixture.
        #
        # THE POST-COMMIT FRESH TREE LEFT NOTHING. The flight's log shows
        # Parsek opening a new recording after the commit
        # (`Recording started: ... parts=40, promotion`), which is the hazard
        # B16's spec flags as FIRST-FLIGHT-TO-CONFIRM. Measured here: the
        # harvested save carries exactly ONE RECORDING_TREE, `isActive=False`,
        # no second tree, no provisional, no orphan sixth recording, and zero
        # activeTree/ReFlySession/SwitchSegment residue. Nothing was trimmed to
        # make that true.
        # PROVENANCE: jool-fast-trip-recorded <- TOF-2-fast-jool-trip-record, run
        # 2026-12-24_1117 attempt 1. Kerbin orbit, an open path round the Sun, a long ellipse
        # round Jool, in one recording. The save also holds the tree's in-flight copy.
        "jool-fast-trip-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 3,
            "recordingIds": ["cc584862acbe43828dc002d1dcd68a8c"],
            "schemaGeneration": 4,
        },
        # PROVENANCE: duna-slow-trip-recorded <- TOF-1-slow-duna-trip-record, run
        # 2026-12-24_1051 attempt 1. Kerbin orbit, 1.6 turns round the Sun, Duna orbit, in one
        # recording. The save also holds the tree's in-flight copy.
        "duna-slow-trip-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 3,
            "recordingIds": ["4ccacd529a8b49e5b6f72299e0dec3bb"],
            "schemaGeneration": 4,
        },
        # PROVENANCE: sun-orbit-dres-recorded <- SUN-1-sun-orbit-dres-record, run
        # 2026-12-24_0945 attempt 1. The wait round the Sun, the burn and the coast, the orbit
        # round Dres. The save also holds the tree's in-flight copy.
        "sun-orbit-dres-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 3,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 7,
            "recordingIds": ["d26ffce9d46c43e88d8d721d2e4485af",
                             "4b06ec96ba224613b04c2016850847a1",
                             "6c8bfbfae2f74be8b2c63cf008c895d5"],
            "schemaGeneration": 4,
        },
        "dres-orbit-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 5,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 3, "Destroyed": 2},
            "branchPoints": {"JointBreak": 3},
            "minAuthoritativeSidecars": 20,
            "recordingIds": ["902b516ccc69491f9097d9c3dddd9e5d",
                             "a547f78a99f54d5d873b2f6c71ecc5e6",
                             "a6177cfb4e4c4c2ea43c0a02f20e28d1",
                             "bc4a3a6d361549d2a7cdd9d4eb5574c1",
                             "e3c055b7af8f4d9e8f9e8bf3b8aa0f1a"],
            "schemaGeneration": 4,
        },
        # --- THE EELOO PROGRAM'S ORBIT FIXTURE ---------------------------
        # PROVENANCE: eeloo-orbit-recorded <- B21-eeloo-orbit, run
        # 2026-08-12_2239, PASS attempt 1, wall 3092 s (mission 3020 s).
        # Harvested with `harvest_bdock_station.py --save-dir <snapshot>
        # --target-name eeloo-orbit-recorded --expect-situation ORBITING
        # --keep-parsek`; the gate passed on 'Duna Rocket' ORBITING at Eeloo,
        # vessels=4. Every number below was re-measured off THESE COMMITTED
        # BYTES with saveparse.parse_parsek_scenario +
        # observed_structure_facets and is identical to that run's own
        # saveParse verifier facets.
        #
        # WHY THE HARVEST WENT THROUGH A SNAPSHOT, and why the run id matters
        # more here than on any earlier fixture. B21 flew green TWICE. The
        # FIRST green run (2026-08-12_2003, also PASS, wall 3083 s) had its
        # produced save DESTROYED 53 s after it ended, because sibling
        # scenario B20-moho-orbit declares the same `saveTemplate =
        # "fixtures/saves/b18-dres-pad"` and the produced-save directory is
        # `_leaf_of(saveTemplate)` - so both runs stage into the same
        # `<instance>/saves/b18-dres-pad`, and the machine lock serialises
        # RUNS, not the produced save's lifetime (filed as
        # HARNESS-PRODUCED-SAVE-CLOBBERED-BY-SIBLING-RUN in
        # todo-and-known-bugs.md). THE COMMITTED BYTES ARE _2239's, harvested
        # from a snapshot taken in the same command as the run. Do not
        # re-measure any pin here against _2003.
        #
        # WHAT THE FIVE RECORDINGS ARE, by measured span UT -- the count
        # alone cannot distinguish the Eeloo payload from the Kerbin-parked
        # debris that also read Orbiting:
        #   20d890f9  main orbiter, ut 26.2 -> 47,036,743.9 (the 47.037M
        #             game-second loop-unit span), 1,501 points,
        #             Orbiting/Eeloo, terminal elements sma 11,552,911.723
        #             ecc 0.000713 inc 87.743 at epoch 47,036,746.304 -
        #             which is exactly _2239's ORBIT-COMMIT entry UT, the
        #             tightest available tie between these bytes and that run
        #   c849bbee  ascent booster, ut 97.1 -> 149.0, Destroyed
        #   d8bfbb2c  ascent booster, ut 97.1 -> 148.7, Destroyed
        #   34ba13d3  core stack dropped by MechJeb AUTOSTAGE during ascent,
        #             ut 1,697.3 -> 1,716.4 (MJ-ASCENT ran 26.2 -> 1,715.3),
        #             Orbiting/Kerbin
        #   cf7ff6b8  Skipper stack dropped by the JETTISON phase, ut 2,699.0
        #             -> 2,703.9 (the JETTISON PHASE itself ran 2,698.475 ->
        #             2,703.315, ORBIT -> JETTISON -> PLAN-TRANSFER; 2,703.9
        #             is the RECORDING's end, 0.6 s past the phase exit, not
        #             the phase exit itself), Orbiting/Kerbin
        # So 3 terminals are Orbiting and 2 Destroyed, and two of the
        # Orbiting three are parked DEBRIS at Kerbin, not the Eeloo orbiter.
        #
        # STRUCTURALLY IDENTICAL TO dres-orbit-recorded ON EVERY FACET
        # PINNED HERE - 5 recordings, Orbiting 3 / Destroyed 2, JointBreak 3,
        # 20 authoritative sidecars - because it is the same craft flown on
        # the same B19 profile to a different target. The two fixtures differ
        # only in points and in span. Read that as confirmation the profile
        # is body-independent, NOT as evidence one fixture can stand in for
        # the other: the consumer lanes key off the Eeloo tree id
        # d4ce5c45adae4f3e89c4ac6bbec6b167 and on the terminal body being
        # Eeloo, and a stale Dres GUID answers OK-with-nothing-to-do. TWO
        # DIFFERENT SPELLINGS, do not grep the wrong one: IN THIS FIXTURE the
        # key is `tOrbBody = Eeloo` (persistent.sfs:729, with the two parked
        # Kerbin debris reading `tOrbBody = Kerbin` at :1021 and :1073);
        # `terminalOrbitBody=` is the KSP.log spelling, emitted by
        # ParsekFlight.cs:13446 and GhostMapPresence.Observability.cs:295 and
        # found in a collected log, never in the save.
        #
        # LINE ENDINGS: THIS FIXTURE IS CRLF WHERE THE OLDER RECORDED
        # FIXTURES ARE LF, AND THAT IS DELIBERATE. Census of the committed
        # bytes: 14 of these 33 files contain CRLF and 19 do not. The pure-
        # CRLF ones are the ConfigNode writes - `persistent.loadmeta` (16
        # CRLF / 0 LF), all five `Parsek/GameState/*` files (`ledger.pgld`
        # 210/0, `milestones.pgsm` 157/0, the two `.pgsb` baselines, and
        # `events.pgse`), and all five `.prec.txt` (29,395/0 for the main
        # orbiter). `persistent.sfs` is LF-only (15,562 LF); the sidecars are
        # predominantly LF, and EXACTLY THREE FILES ARE MIXED - all three
        # named so the census is complete rather than illustrative:
        # 20d890f9's `.prec` (3 CRLF / 331 LF), 20d890f9's `_ghost.craft`
        # (1 CRLF / 91 LF) and d8bfbb2c's `.prec` (1 CRLF / 49 LF). The
        # other 11 CRLF-bearing files are pure CRLF. By contrast
        # dres-orbit-recorded commits 1
        # CRLF-bearing file of 33 and bdock-recorded 2 of 106 - in both cases
        # a single CRLF inside one `.prec`.
        # MECHANISM. `harvest_bdock_station.py` writes persistent.sfs
        # EXPLICITLY with an LF-only `newline` argument
        # (harvest_bdock_station.py:314-316) and copies everything else
        # verbatim - `shutil.copy2` for the kept root files at :325 and
        # `shutil.copytree` for the kept directories at :335 - so every
        # non-sfs file lands byte-for-byte as KSP and
        # Parsek wrote it on Windows, which for ConfigNode output is CRLF.
        # `.gitattributes:30` (`harness/fixtures/**    -text`) then keeps
        # those bytes stable on every platform: no index normalisation on
        # add, no smudge on checkout, and no gate anywhere compares these
        # bytes against LF-generated output - the consumers parse structure,
        # not bytes.
        # WHY THE OLDER FIXTURES ARE LF - VERIFIED, not assumed. Both were
        # committed BEFORE the `-text` rule existed: it landed in cc257c44d
        # (2026-08-12 13:03 UTC), which `git merge-base --is-ancestor`
        # reports is NOT an ancestor of either dres-orbit-recorded's add
        # commit fc0a6e8b0 (2026-08-12 01:48 UTC) or bdock-recorded's
        # 60de84ac2 (2026-08-11 17:24 UTC). This checkout has
        # `core.autocrlf = true`, so those adds went through CRLF -> LF index
        # normalisation. The fingerprint proves it rather than merely
        # suggesting it: dres's committed `ledger.pgld` blob is 0 CRLF / 210
        # LF while this fixture's, from the same Parsek writer on the same
        # OS, is 210 CRLF / 0 LF - same 210 lines, opposite endings, a
        # difference no game code produces. And the one thing that DID
        # survive normalisation in the old fixtures is explained by the same
        # rule: `.prec` carries NUL bytes in its first 8 KB, git therefore
        # classified it binary and skipped the filter, which is why dres's
        # `.prec` kept its lone CRLF exactly as this fixture's `.prec` files
        # keep theirs.
        # WHY IT IS NOT BEING NORMALISED. The provenance block above asserts
        # that the committed bytes ARE `_2239`'s output. Rewriting the line
        # endings for tidiness would make that assertion false in exactly the
        # way this branch has just had to correct elsewhere (the Duna Rocket
        # craft's retracted "byte-identical to its download" claim). Truthful
        # bytes beat a tidy convention: these are left as the game wrote them
        # so the claim stays literally true. Do NOT LF-normalise this
        # fixture, and do NOT "fix" the inconsistency with the older two.
        #
        # POINTS ARE NOT STABLE TO THE UNIT - deliberately NOT pinned here,
        # and any consumer window over them must not be tight. Measured
        # across the two green B21 runs: total 1,700 / largest 1,517
        # (_2003) against total 1,684 / largest 1,501 (_2239), a 16-point
        # swing in the main orbiter on two runs of the same spec. smallest
        # (21) and every structural facet were identical across both.
        #
        # RISK 2 DID NOT FIRE, AND THE MARGIN IS THE FINDING: THE
        # 5-RECORDING PIN HERE IS A KNIFE EDGE, NOT A COMFORTABLE
        # MEASUREMENT. The count rests on the four radial LF drop tanks
        # (istg 1, 4 x 360 = 1,440 units) never emptying, because emptying
        # them would let MechJeb autostage pop a SIXTH recording. Measured
        # from `_2239`'s telemetry lf track, all three readings: 2,240.000 at
        # TRANSFER-BURN entry, 1,305.522 at CAPTURE-BURN entry (934.478
        # spent, well inside the radial group) - but 800.452 at ORBIT-COMMIT,
        # i.e. 1,439.548 of the 1,440 spent by the end of the capture burn.
        # THE RADIALS RETAINED 0.452 UNITS, 0.03% OF THE GROUP. _2003 landed
        # at 801.135 (1.135 retained - still under a tenth of a percent). So
        # the 5-recording topology is measured and correct for both green
        # runs, and the flight came within 0.03% of being a 6-recording one.
        # THE CONCRETE CONSEQUENCE for anyone re-harvesting: a marginally
        # different arrival geometry, a slightly larger correction round, or
        # ANY change to the craft or the park altitude spends those 0.452
        # units, autostage sheds istg 1, and the count becomes 6 - which
        # would red the spec's {5, 5} pin AND this fixture's `recordings`/
        # `recordingIds` pins ON AN ENTIRELY CORRECT FLIGHT. That is the
        # drop-tank shed, not a regression.
        # WHAT TO DO WHEN IT HAPPENS: re-pin to the measured value, add the
        # new recording's id and span UT to the list above, and say which
        # recording appeared. DO NOT relax `recordings` to a range - B19's
        # contract is pin the measurement, and a range would re-hide the
        # transition this margin exists to warn about.
        # IT ALSO MOVES THE FLAMEOUT ANALYSIS in the spec's
        # maxCorrectionDvMps block: its two-trip reading assumes istg 1 is
        # still attached, so on a flight that DOES shed, istg 1 is gone and a
        # flameout pop lands on istg 0 - the POD decoupler - on the FIRST
        # trip rather than the second.
        "eeloo-orbit-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 5,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 3, "Destroyed": 2},
            "branchPoints": {"JointBreak": 3},
            "minAuthoritativeSidecars": 20,
            "recordingIds": ["20d890f9f34b466fb8be07d83103a9a7",
                             "34ba13d3aaea4297a3e5bee543de4b9d",
                             "c849bbeea3df44a1bcb85d8f9f2fc06b",
                             "cf7ff6b80f8649df962cfbf1a37907b1",
                             "d8bfbb2c7c654b0fa83f1a6d43394833"],
            "schemaGeneration": 4,
        },
        # --- THE JOOL ORBIT FIXTURE --------------------------------------
        # PROVENANCE: jool-orbit-recorded <- B22-jool-orbit, run
        # 2026-08-17_1959, PASS attempt 1, wall 2441 s, every verifier PASS
        # or SKIPPED (result JSON in harness/results/). Harvested with
        # `harvest_bdock_station.py --keep-parsek --expect-situation
        # ORBITING` from a SNAPSHOT COPY of the produced b18-dres-pad save,
        # taken the instant run.py returned -- that leaf is shared by
        # B18-B21 and the machine lock does not protect a finished run's
        # save (HARNESS-PRODUCED-SAVE-CLOBBERED-BY-SIBLING-RUN).
        #
        # Every number below is READ BACK through this cell's own parser
        # (saveparse.observed_structure_facets), never counted by hand.
        # The topology is SHAPE-IDENTICAL to eeloo-orbit-recorded above --
        # same tree count, same 5 recordings, same {Orbiting 3, Destroyed 2}
        # terminals, same {JointBreak 3} branch points, same 20 authoritative
        # sidecars -- which is what a clean RETARGET of the same profile
        # should produce, and is the cheapest evidence that it was one.
        #
        # THE V-LANE PRECONDITION, VERIFIED ON THE HARVESTED BYTES: the
        # recordings reference Kerbin, Sun and Jool ONLY -- zero Laythe /
        # Vall / Tylo / Bop / Pol occurrences across all five `.prec.txt`
        # sidecars (the five hits in persistent.sfs are KSP's own celestial
        # `BodyName =` roster, not recorded legs). So `moons=0` off the
        # dest-constraints line, and this fixture cannot silently route a
        # consumer onto the never-live-flown M-MIS-6 multi-moon path.
        #
        # The arrival this fixture carries: requested 600,000,000 m ALTITUDE,
        # delivered 584,327,170.912 (k = 0.9739) = 590,327,171 m RADIUS,
        # 2.789x Pol's 211,666,345 m clearance edge, 24.04% of Jool's SOI.
        # Terminal park ap 584,330,474.177 / pe 584,321,095.004, ecc 8e-6.
        "jool-orbit-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 5,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 3, "Destroyed": 2},
            "branchPoints": {"JointBreak": 3},
            "minAuthoritativeSidecars": 20,
            "recordingIds": ["1d6fa27e66bd47fc85baffe90522bef3",
                             "98c11e0d19804aecb1b7e66a94f8ede7",
                             "ad34ea8948ba4c1fb839bbc691f21deb",
                             "b13418e758764bb8adf061cff8236f1b",
                             "ddcc6d007ff54a9c8246c7958011883a"],
            "schemaGeneration": 4,
        },
        # --- THE ROUTE-PROOF (DOCKING) FIXTURE ---------------------------
        # PROVENANCE: bdock-recorded <- BDOCK-1-station-interceptor, run
        # 2026-08-11_1606, PASS attempt 1, wall 2146 s / mission 2093 s
        # (result JSON in harness/results/). Harvested with
        # `harvest_bdock_station.py --keep-parsek --expect-situation
        # ORBITING` from the produced bdock-station-pad save. Every number
        # below was re-measured off THESE COMMITTED BYTES with
        # saveparse.parse_parsek_scenario + observed_structure_facets, and
        # is identical to that run's own saveParse verifier facets.
        #
        # THE REGISTRY'S FIRST TWO-TREE FIXTURE, and its first with any
        # REWIND_POINTS rows. Read the pin accordingly: the consumer cell
        # parses the WHOLE scenario, so `terminalStates` / `branchPoints`
        # are ONE MERGED histogram across both trees, not per-tree maps.
        # The per-tree attribution, for anyone reading a mismatch:
        #   788554a9... (root a32f62f5 "Kerbal X") - 8 recordings: root
        #     Orbiting + 6 debris Destroyed + "Kerbal X Probe" b07cfd6c
        #     Orbiting/CommittedProvisional. 5 JointBreak branch points,
        #     one carrying rp_72ebafb5.
        #   8c677bba... (root 5157d655 "Kerbal X") - 11 recordings: root
        #     DOCKED + 6 debris Destroyed + "Kerbal X Probe" 500c0ba9
        #     Orbiting/CommittedProvisional + the docked-state recording
        #     f049901e + its two post-undock children 37d0dc07 (Orbiting,
        #     Immutable) and 4af6cfd7 (Orbiting, CommittedProvisional).
        #     5 JointBreak + 1 Dock (type 2, child f049901e) + 1 Undock
        #     (type 0, children 37d0dc07 / 4af6cfd7, carrying rp_1df613c7).
        # 19 recordings but terminalStates sums to 18: f049901e, the
        # docked-state recording, writes NO terminalState key at all, and
        # observed_structure_facets counts only resolvable ones. That is
        # measured, not a miscount - do not "fix" it to 19.
        #
        # THE PAYLOAD IS THE PROOF SURFACE, NOT CANDIDACY. f049901e owns
        # the save's single ROUTE_CONNECTION_WINDOWS node (one WINDOW:
        # dockUT 8949.268 -> undockUT 8950.588, transferKind=DockingPort,
        # transferTargetPid 3620499050, 28 transport + endpoint part pid
        # rows), and four recordings carry ROUTE_RUN_MANIFEST nodes
        # (a32f62f5, 5157d655, f049901e, 37d0dc07). What this fixture
        # deliberately is NOT is a route CANDIDATE: three of its 19
        # recordings are MergeState.CommittedProvisional (b07cfd6c,
        # 500c0ba9, 4af6cfd7 - TWO of them in the route-owning tree), and
        # RouteCandidateFinder.IsTreeFullySealed requires EVERY recording
        # Immutable, so neither tree can be picked up as a candidate
        # without the player's Seal action. See the
        # ROUTE-CANDIDACY-GATED-ON-SEAL-NO-SEAM-PATH entry in
        # todo-and-known-bugs.md. A future harvest that arrived with three
        # Immutables here would be a DIFFERENT fixture and must re-pin the
        # finding too, not just these numbers.
        #
        # minAuthoritativeSidecars 75 is the MEASURED authoritative file
        # count, not a family multiple: 19 .prec + 19 .pann + 19
        # _vessel.craft + 18 _ghost.craft. f049901e is the one recording
        # with no _ghost.craft (a 2-point docked-state row). All 19 ids
        # resolve to a non-empty .prec - checked, no orphans either way.
        # The floor was 131 while the tree also carried 56 derived .txt
        # mirrors; those are no longer committed (the two snapshot mirrors
        # are regenerated from the binaries on demand), and the floor now
        # counts ONLY authoritative sidecars so a mirror cannot pad it.
        # --- THE MOHO PROGRAM'S ORBIT FIXTURE ----------------------------
        # PROVENANCE: moho-orbit-recorded <- B20-moho-orbit, run
        # 2026-08-12_2331, PASS attempt 1. Harvested with
        # `harvest_bdock_station.py --keep-parsek --expect-situation ORBITING`
        # (situation gate PASSED on 'Duna Rocket' ORBITING at Moho, no --force)
        # from a SNAPSHOT of the produced save rather than from the instance
        # directly -- see the note below. Every number here was re-measured off
        # THESE COMMITTED BYTES with saveparse.parse_parsek_scenario +
        # observed_structure_facets, never copied from the run.
        #
        # WHY A SNAPSHOT, and it cost a flight to learn: the saveTemplate LEAF
        # IS the runSaveName, and B20 shares `fixtures/saves/b18-dres-pad` with
        # the sibling B21-eeloo-orbit lane, so BOTH stage into
        # `automation/stock-minimal/saves/b18-dres-pad`. The produced save is
        # destroyed by whichever run stages next. A first harvest of THIS lane
        # was overwritten exactly that way, and the situation gate caught it
        # ('is PRELAUNCH, expected ORBITING') -- the gate was then overridden
        # with --force, which turned a correct refusal into silent data loss.
        # DO NOT PASS --force TO A FIXTURE HARVEST. Copy the produced save out
        # first and harvest the copy.
        #
        # WHAT THE FIVE RECORDINGS ARE, by measured span UT -- the SAME five
        # roles as dres-orbit-recorded, because the craft and the ascent profile
        # are identical and only the destination changed:
        #   2d99b581  main orbiter, ut 26.3 -> 2,884,092.9 (the 2.884M
        #             game-second loop-unit span), 1,834 points, Orbiting/Moho
        #   92bfc5b4  ascent booster, ut 97.1 -> 149.0, 68 points, Destroyed
        #   8bee0671  ascent booster, ut 97.1 -> 148.8, 67 points, Destroyed
        #   4fa3a07d  core Mainsail stack dropped by MechJeb AUTOSTAGE during
        #             ascent, ut 1,697.2 -> 1,716.6, 27 points, Orbiting/Kerbin
        #   8218e120  Skipper stack dropped by the JETTISON phase, ut 2,699.1
        #             -> 2,703.9 (exactly the JETTISON window), 21 points,
        #             Orbiting/Kerbin
        # So 3 terminals are Orbiting and only 2 Destroyed, and two of the
        # Orbiting three are parked DEBRIS at Kerbin rather than the Moho
        # orbiter -- the same trap dres-orbit-recorded carries. The four debris
        # point counts (68/67/27/21) reproduced EXACTLY across two flights of
        # this profile, which is what makes the topology a pin rather than a
        # snapshot of one run.
        #
        # THE SPAN IS THE INTERESTING DIFFERENCE, and V11 will care: 2.884M game
        # seconds against the Dres fixture's 20.393M. This flight's
        # Kerbin->Moho ejection window fell ~398,000 s out (B19's Dres wait was
        # ~8.4M), so almost the whole span is transfer rather than LKO loiter.
        # The unit spans ~0.99 of a Kerbin->Moho synodic (2,884,066.6 game s
        # against a physical 2,918,346.4) where the Dres unit was ~1.79 of one.
        # V11 MEASURED what the loop machinery derives from that: the unit
        # schedules on ONE window spacing where Dres took two.
        "moho-orbit-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 5,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 3, "Destroyed": 2},
            "branchPoints": {"JointBreak": 3},
            "minAuthoritativeSidecars": 20,
            "recordingIds": ["2d99b581c9e942acb8519233a9fbd64b",
                             "4fa3a07d06734889bdfceebcde3b1325",
                             "8218e1205711401fa765998c0baea66f",
                             "8bee06711eb34a84be0355523858784b",
                             "92bfc5b4b61a4fd78eac1619409f1389"],
            "schemaGeneration": 4,
        },
        "bdock-recorded": {
            "trees": 2, "committedTrees": 2, "recordings": 19,
            "supersedes": 0, "tombstones": 0, "rewind_points": 3,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 5, "Destroyed": 12, "Docked": 1},
            "branchPoints": {"JointBreak": 10, "Dock": 1, "Undock": 1},
            "minAuthoritativeSidecars": 75,
            "recordingIds": ["0821dac8ecae4eac8522d7e88cd76705",
                             "08d3217670d341de8c94cc0d9defea69",
                             "1cfb0ec7f90e4bdda580b348f142232c",
                             "30e3d912eb3b406ab5f745b267634064",
                             "37d0dc074351408ba0374230793abb1c",
                             "4af6cfd725d646ccbac9ef2f7749667e",
                             "4f7042d450ca44e9936a355864dee3d6",
                             "500c0ba9c18b4e2f96d64dd4d3b40b63",
                             "5157d6555bd3499592c46d8508dbedf4",
                             "8bec4c80a8854508b2f1a406a4ab4669",
                             "9bd1a291bdd64ecab0c207190c8b0a27",
                             "a32f62f52dc84d6a94daf93460ec6548",
                             "ab5fbd335b22413c8b792a3cd394904d",
                             "ae60f691c24a49658391c95d7d46ce9a",
                             "b07cfd6cc27d47e7a6fb497d9836e665",
                             "e48bd55861804c55aa2748d931a43d78",
                             "f049901e1f4641ffae490b2f52b1d55e",
                             "f17e1186e9ed449b93650eb5f011a932",
                             "fd29c89536564f31bccec5c8e3f0fbc9"],
            "schemaGeneration": 4,
        },
        # --- THE SECOND-DOCK HARVEST (D18 PR-D) ---------------------------
        # PROVENANCE: `BDOCK-2-second-dock-harvest` run `2026-09-23_1704` (PASS
        # attempt 1) on a DLL built from #1768 + #1780, harvested from the run's
        # own snapshot with --keep-parsek --expect-situation ORBITING. It is
        # bdock-recorded plus a THIRD Kerbal X in its OWN tree `ac9641d6`, which
        # hard-docked to the orbiting Station (pid 3620499050) at UT 11794.7: two
        # Dock branch points now target that pid from two committed trees, the
        # pooled cross-tree chain CI-4 reads back. 30 recordings, not 19 + 9: the
        # boot's optimizer split two bdock-recorded recordings (d6d80225,
        # fb415430), exactly as it does on every bdock-recorded boot. The new
        # tree's staging RP `rp_91b25a0c...` was promoted, so 4 RPs; its
        # quicksave's two rewind-save VALUES were cleared by hand (keys kept),
        # per CommittedFixtureRewindSaveTests.
        "bdock-second-dock-recorded": {
            "trees": 3, "committedTrees": 3, "recordings": 30,
            "supersedes": 0, "tombstones": 0, "rewind_points": 4,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 7, "Destroyed": 18, "Docked": 2},
            "branchPoints": {"JointBreak": 15, "Dock": 2, "Undock": 1},
            "minAuthoritativeSidecars": 119,
            "recordingIds": ["0821dac8ecae4eac8522d7e88cd76705",
                             "08d3217670d341de8c94cc0d9defea69",
                             "095357fdc5904709b607277cdec25e50",
                             "138f33c0b77946358f89c3968adcafe3",
                             "1cfb0ec7f90e4bdda580b348f142232c",
                             "30b49a24c3214903aa9e1f61a1f3b258",
                             "30e3d912eb3b406ab5f745b267634064",
                             "37d0dc074351408ba0374230793abb1c",
                             "4af6cfd725d646ccbac9ef2f7749667e",
                             "4f7042d450ca44e9936a355864dee3d6",
                             "500c0ba9c18b4e2f96d64dd4d3b40b63",
                             "5157d6555bd3499592c46d8508dbedf4",
                             "6f5e7046bfa248389fe88c9a6fdd729a",
                             "8267c27c348c49e5963636aac8e293c8",
                             "868592d3e46e4c0f91160e3c52f82989",
                             "8bec4c80a8854508b2f1a406a4ab4669",
                             "9bd1a291bdd64ecab0c207190c8b0a27",
                             "a32f62f52dc84d6a94daf93460ec6548",
                             "ab5fbd335b22413c8b792a3cd394904d",
                             "ae60f691c24a49658391c95d7d46ce9a",
                             "b07cfd6cc27d47e7a6fb497d9836e665",
                             "b8819073c1a242f78a9fe6f0a6d6194c",
                             "d6d80225cf4745839cc0f602bd7a49b6",
                             "e48bd55861804c55aa2748d931a43d78",
                             "ecbe844d0c6e4f508833b44ecb415e22",
                             "ef8c7da4cba8402cadb9d9d503d6fbc9",
                             "f049901e1f4641ffae490b2f52b1d55e",
                             "f17e1186e9ed449b93650eb5f011a932",
                             "fb41543026df4847919032b71f35591a",
                             "fd29c89536564f31bccec5c8e3f0fbc9"],
            "schemaGeneration": 4,
        },
        # --- THE RELATIVE-MODE STATION DOCK HARVEST -----------------------
        # PROVENANCE: `BDOCK-1-station-interceptor` run `2026-12-11_0540` (PASS
        # attempt 1, MISSION-OK) on a DLL built from claude/project-thread-9scy1x
        # 480d2ab17, harvested from the run's own snapshot with
        # tools/harvest_bdock_station.py --keep-parsek. The interceptor docks to
        # the orbiting Station (pid 3620499050) and undocks, recorded with the
        # Relative-mode foreign anchor on the Station.
        "bdock-relative-recorded": {
            "trees": 2, "committedTrees": 2, "recordings": 22,
            "supersedes": 0, "tombstones": 0, "rewind_points": 3,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 10, "Orbiting": 5, "Landed": 2,
                               "Docked": 1},
            "branchPoints": {"JointBreak": 10, "Dock": 1, "Undock": 1},
            "minAuthoritativeSidecars": 85,
            "recordingIds": ["0d091ed1c07040aaa3526be49b73a662",
                             "0f8785cf88b243c19926960b837600e3",
                             "12117c8ce1cb4604b2f33ee7a7fa6e49",
                             "3eb7dfd9187f47879a19c973d8601af6",
                             "405243428fee47979f253a0ec4f881e9",
                             "4eab87ab857a48c48b9636e122249f4e",
                             "58843aab1d2840c8be688ad14fa88e58",
                             "61014d52286c4abc86cb25a4cd01e3b9",
                             "695d66fd5d5e4c3688f2182f75863df9",
                             "7f40e4ac52c54d93b332e0fd0db9bc5a",
                             "824f7497dd4e4f20b65de63c211f1fd7",
                             "8ad0b206f6814605a51d3f98cdf12802",
                             "8f68a773d6764c16b423bee10e9410c8",
                             "913d13133c314280bc877d2252335660",
                             "96a48691922340efaff9cd33c9d0463a",
                             "9e845284983e4482b784e16f565cd7a3",
                             "b6889ce382174c64a5561da977379347",
                             "bad23dd253c74990965188498a2bd633",
                             "be48cb1e00854ae99cb77045cd996d56",
                             "de0a6f3aae1f4aefbb14d60fa6be0c1b",
                             "e691c607787d4115964decf6afce4695",
                             "f7250fcdf9c74f1690f83fff0fcf7929"],
            "schemaGeneration": 4,
        },
        # --- THE CAREER-LEDGER STRICT SUBJECT ----------------------------
        # PROVENANCE, and it is a two-step one rather than a harvest: harness run
        # `2026-08-19_2130_L3-career-science-recover` (PASS attempt 1, MISSION-OK
        # across all nine phases, zero `[Parsek][ERROR]` lines) produced the save;
        # it was committed as the xUnit fixture
        # `Source/Parsek.Tests/Fixtures/C2CareerPostFix/`, where
        # `C2CareerPostFixReplayTests` proves its ledger replays to within float
        # noise of KSP's own pools; and `harness/tools/build_career_earned_pad.py`
        # then derives THIS fixture from it BY CONSTRUCTION by splicing in one
        # PRELAUNCH vessel. The derivation (including byte-identity with a fresh
        # rebuild) is gated by `CareerEarnedPadFixtureDriftTests` in
        # `harness/lib/test_career_earned_pad.py`.
        #
        # WHY THE VESSEL HAD TO BE SPLICED, since it is the one thing here that is
        # not a harvest artifact: the flight RECOVERED its craft, so the produced
        # save carries zero VESSEL nodes, and `L4-ledger-groundtruth-strict` drives
        # a `Scene = GameScenes.FLIGHT` in-game category. A vessel-less save routes
        # LoadGame to NoVesselSpaceCenter and the batch would scene-skip its only
        # declaration.
        #
        # THE 1/1/2 TOPOLOGY IS THE CONTRACT: the flown main recording plus the
        # post-recovery continuation, both `Immutable`, in ONE committed tree - the
        # same pair `L3-career-science-recover` measured as `recordings.count = 2` and
        # the same pair the ledger's recovery credit resolves through. A different
        # number means the fixture was re-derived from something else.
        # --- THE SAME-NAME RELAUNCH SUBJECT (THE RECOVERY CORRELATOR) ----
        # PROVENANCE: derived BY CONSTRUCTION by
        # `harness/tools/build_career_same_name_pad.py`, which splices
        # `C2CareerPostFix`'s RECORDING_TREE (the two chained `Jumping Flea`
        # recordings, `recordedVesselGuid = f77e4207...`) into the PRE-FLIGHT
        # career `career-science-pad` - the save that produced them. The two
        # halves are two moments of ONE timeline, which is why the recordings'
        # `preLaunchFunds = 500000` / `preLaunchScience = 100` are the host's own
        # live pools. Byte-identity with a fresh rebuild is gated by
        # `CareerSameNamePadFixtureDriftTests` in
        # `harness/lib/test_career_same_name_pad.py`.
        #
        # WHY IT EXISTS AND WHY IT IS NOT `career-earned-pad`, measured rather
        # than argued: `L6-career-same-name-recover` reading run 1
        # (`2026-09-02_1137`) flew the recover mission over `career-earned-pad`
        # and never reached recovery - that save is L3's PRODUCED one, so the
        # launchpad-biome science is already banked at cap and TRANSMIT credited
        # 0.0, failing the mission's structural transmit -> recover gate. The
        # banked-science conflict is intrinsic to reusing a produced save. THIS
        # fixture carries the same two same-name recordings with NO banked
        # `Science` subject and the seed pools, so a second launch of the same
        # craft can earn, transmit and be recovered.
        #
        # THE 1/1/2 TOPOLOGY IS THE SAME CONTRACT `career-earned-pad` states -
        # the same spliced pair, so a different number means the derivation read
        # a different tree. What differs is the LIVE launch identity: the host
        # vessel's `pid` is re-stamped away from those recordings'
        # `recordedVesselGuid` (so the guid filter has two conclusive mismatches
        # to drop) while its craft-baked `persistentId` is deliberately LEFT
        # colliding, which is the trap the correlator has to survive.
        "career-same-name-pad": {
            "trees": 1, "committedTrees": 1, "recordings": 2,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1},
            "branchPoints": {},
            # 8 = two recordings x (.prec + .pann + _vessel.craft +
            # _ghost.craft); the `.prec.txt` mirrors are committed but excluded
            # from this floor by the `.txt` filter.
            "minAuthoritativeSidecars": 8,
            "recordingIds": ["1d611e7533a64508ae6f3b305a51615e",
                             "5436a7e8840b4c5885afcbaedc9dc037"],
            "schemaGeneration": 4,
        },
        # --- THE ID-LESS SAME-NAME SUBJECT (STAGE-2 XP REFUSAL) ----------
        # PROVENANCE: derived BY CONSTRUCTION by
        # `harness/tools/build_career_idless_same_name_pad.py` from exactly the
        # `career-same-name-pad` build above, plus three edits: both recordings'
        # `recordedVesselGuid` stripped, the top-level `pid` stripped from all
        # four snapshot sidecars (or the OnLoad backfill restores the guid), and
        # the live craft's `persistentId` re-stamped away from the recordings'.
        # The result is a vessel NO recording knows by identity beside two id-less
        # same-name recordings: the only shape that reaches the recovery picker's
        # name fallback and its stage-2 XP refusal since stage 3 (identity first).
        # Drift-gated by `harness/lib/test_career_idless_same_name_pad.py`; flown by
        # `L7-career-idless-same-name-xp-refusal`. Same 1/1/2 topology and the same
        # recording ids as its base, which is the check it spliced the same tree.
        "career-idless-same-name-pad": {
            "trees": 1, "committedTrees": 1, "recordings": 2,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 8,
            "recordingIds": ["1d611e7533a64508ae6f3b305a51615e",
                             "5436a7e8840b4c5885afcbaedc9dc037"],
            "schemaGeneration": 4,
        },
        "career-earned-pad": {
            "trees": 1, "committedTrees": 1, "recordings": 2,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1},
            "branchPoints": {},
            # 8 = two recordings x (.prec + .pann + _vessel.craft + _ghost.craft).
            # The `.prec.txt` mirrors are committed (the harness requires them
            # per-trajectory) but excluded from this floor by the `.txt` filter
            # above, which is the point of that filter.
            "minAuthoritativeSidecars": 8,
            # RE-PINNED 2026-08-20 (branch `kerbal-xp-row`): KSP mints fresh
            # recording ids per run, so the second harvest of `C2CareerPostFix`
            # (run `2026-08-20_1925_L3-career-science-recover_run2`, flown to add
            # the recovery's `KerbalExperience` ledger row) moved both of these.
            # The 1/1/2 topology above did NOT move, which is the check that the
            # re-harvest produced the same SHAPE of subject and not a different
            # one.
            "recordingIds": ["1d611e7533a64508ae6f3b305a51615e",
                             "5436a7e8840b4c5885afcbaedc9dc037"],
            "schemaGeneration": 4,
        },
        # career-earned-pad-oldgen is career-earned-pad with the TREE-level
        # recordingSchemaGeneration stamped 3 (harness/tools/
        # build_career_earned_pad_oldgen.py, the GC-3 host), so the product keeps the
        # whole tree inert. The parsed structure is the base's; the recordings' own
        # stamps stay current, and `otherGenerationTrees` names the one tree whose
        # node carries another generation on purpose.
        "career-earned-pad-oldgen": {
            "trees": 1, "committedTrees": 1, "recordings": 2,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 8,
            "recordingIds": ["1d611e7533a64508ae6f3b305a51615e",
                             "5436a7e8840b4c5885afcbaedc9dc037"],
            "schemaGeneration": 4,
            "otherGenerationTrees": {"5eb172ab29034ccbbac497ce6406c149": 3},
        },
        # k2-held-kerbal-pad is career-earned-pad plus a crewless rover clone on the
        # runway at VESSEL index 0 (harness/tools/build_k2_held_kerbal_pad.py, the KB-5
        # host). No recording changes, so career-earned-pad pins verbatim.
        "k2-held-kerbal-pad": {
            "trees": 1, "committedTrees": 1, "recordings": 2,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 8,
            "recordingIds": ["1d611e7533a64508ae6f3b305a51615e",
                             "5436a7e8840b4c5885afcbaedc9dc037"],
            "schemaGeneration": 4,
        },
        # career-earned-ksc is the SAME career as career-earned-pad minus the spliced
        # pad craft (harness/tools/build_career_earned_ksc.py copies the xUnit base
        # C2CareerPostFix with only the rewindSave / Parsek/Saves hygiene edits), so its
        # recorded shape is the pad sibling's to the byte: same two recordings, same
        # tree, same Landed terminal. Vessel-less, it boots to the Space Center.
        "career-earned-ksc": {
            "trees": 1, "committedTrees": 1, "recordings": 2,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1},
            "branchPoints": {},
            # 8 = two recordings x (.prec + .pann + _vessel.craft + _ghost.craft).
            # The `.prec.txt` mirrors are committed (the harness requires them
            # per-trajectory) but excluded from this floor by the `.txt` filter
            # above, which is the point of that filter.
            "minAuthoritativeSidecars": 8,
            # The pad sibling's ids verbatim (both fixtures derive from the same
            # base); a re-harvest of `C2CareerPostFix` moves them in BOTH entries.
            "recordingIds": ["1d611e7533a64508ae6f3b305a51615e",
                             "5436a7e8840b4c5885afcbaedc9dc037"],
            "schemaGeneration": 4,
        },
        # career-earned-ksc-retired-milestone is career-earned-ksc plus ONE
        # LEDGER_TOMBSTONES entry retiring the Kerbin/Science milestone row (harness/
        # tools/build_career_earned_ksc_retired_milestone.py, the TL-1 host); every other
        # byte is the base's, so the structure pins verbatim except the tombstone count.
        "career-earned-ksc-retired-milestone": {
            "trees": 1, "committedTrees": 1, "recordings": 2,
            "supersedes": 0, "tombstones": 1, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 8,
            "recordingIds": ["1d611e7533a64508ae6f3b305a51615e",
                             "5436a7e8840b4c5885afcbaedc9dc037"],
            "schemaGeneration": 4,
        },
        # career-earned-ksc-jeb-home is career-earned-ksc plus ONE KerbalRecovered ledger row
        # (harness/tools/build_career_earned_ksc_jeb_home.py, the RW-29 host); the save file
        # is the base's.
        "career-earned-ksc-jeb-home": {
            "trees": 1, "committedTrees": 1, "recordings": 2,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 8,
            "recordingIds": ["1d611e7533a64508ae6f3b305a51615e",
                             "5436a7e8840b4c5885afcbaedc9dc037"],
            "schemaGeneration": 4,
        },
        # recording-quarantine-ksc is career-earned-ksc with its Parsek/Recordings
        # rearranged into every file-collector state (harness/tools/
        # build_recording_quarantine_ksc.py, the QR-1 host); the save gains only R1's
        # vesselHash / ghostHash. Same tree and recordings, so the structure pins
        # verbatim. `recordingIds` lists R1 ONLY: R2's `.prec` is deliberately NOT at the
        # head position (all five of its files wait in `_quarantine/2020-01-01/`, and
        # QR-1 asserts the cold load restores them); test_recording_quarantine_ksc.py
        # pins where it is. The floor counts R1's four authoritative heads, which the
        # unnamed O1 set and the two quarantine / version directories only add to.
        "recording-quarantine-ksc": {
            "trees": 1, "committedTrees": 1, "recordings": 2,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 4,
            "recordingIds": ["1d611e7533a64508ae6f3b305a51615e"],
            "schemaGeneration": 4,
        },
        # stock-screen-census is career-earned-ksc plus ONE synthetic committed flight
        # tree ("Census Hopper", a Recovered pad hop in the FUTURE of the save clock that
        # holds Bill Kerman), built by Source/Parsek.Tests/StockScreenCensusFixture.cs.
        # The flight carries no ghost snapshot (ghostSnapshotMode AliasVessel), so it adds
        # two authoritative sidecars (.prec + _vessel.craft) to the base's eight.
        "stock-screen-census": {
            "trees": 2, "committedTrees": 2, "recordings": 3,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1, "Recovered": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 10,
            "recordingIds": ["1d611e7533a64508ae6f3b305a51615e",
                             "5436a7e8840b4c5885afcbaedc9dc037",
                             "5c0c7e3a1b2d4f60a9e8d7c6b5a4f301"],
            "schemaGeneration": 4,
        },
        # stock-screen-census-repair is stock-screen-census plus the Tracking Station
        # dish destroyed in ScenarioDestructibles and two KSC ledger rows (its collapse
        # before the clock, its committed repair after), built by
        # Source/Parsek.Tests/StockScreenRepairFixture.cs for KB-2. No recording changes,
        # so the census pins verbatim.
        "stock-screen-census-repair": {
            "trees": 2, "committedTrees": 2, "recordings": 3,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1, "Recovered": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 10,
            "recordingIds": ["1d611e7533a64508ae6f3b305a51615e",
                             "5436a7e8840b4c5885afcbaedc9dc037",
                             "5c0c7e3a1b2d4f60a9e8d7c6b5a4f301"],
            "schemaGeneration": 4,
        },
        # --- THE FIRST SURFACE-ENDPOINT SUBJECT (ATMOSPHERIC) ------------
        # PROVENANCE: kerbin-splashdown-recorded <- B4-reentry-splashdown, run
        # 2026-08-24_1431, PASS attempt 1 (wall 1,065 s, mission wall 989.2 s,
        # MISSION-OK across PRELAUNCH -> MJ-ASCENT -> CIRCULARIZE -> ORBIT ->
        # DEORBIT -> REENTRY -> SPLASHDOWN, both telemetry assertions met),
        # --keep-parsek. DLL provenance: the post-#1523 auto-merge-ON build,
        # deployed hash prefix 27f5f31907efce27.
        #
        # **THE SUITE'S FIRST COMMITTED RECORDING THAT DOES NOT END AT AN
        # ORBIT.** Fourteen orbit and transfer fixtures preceded it and not one
        # landed or splashed save existed, which is the whole reason every V
        # loop lane before G3a reads its arrival through a conic. V22M / V22T /
        # V22K consume this one.
        #
        # THE TERMINAL IS `Landed`, NOT `Splashed`, AND THAT IS A MEASUREMENT.
        # B4's own `landedSituations = ["LANDED", "SPLASHED"]` accepts either and
        # the phase is NAMED splashdown, so the terminal this harvest carries was
        # genuinely unknown until the bytes existed. The mission asserted
        # `landedSituation value=LANDED met=True` at alt 0.687 m, the tree's
        # `terminalState = 1` decodes to `TerminalState.Landed`, the save's own
        # active Ship VESSEL reads `sit = LANDED splashed = False`, and
        # `TERMINAL_POSITION` sits at lat -0.120 / lon 86.698 / alt 152.476
        # against `terrainHeightAtEnd = 151.923` - dry land on Kerbin's equatorial
        # continent east of KSC, a shoreline touchdown rather than a water one.
        # A legal B4 pass, and V22's `terminalStates` window is declared from it.
        #
        # THE TOPOLOGY IS SEVEN, WHICH IS NOT THE NINE THE COMMIT-BLIND COUNT
        # READS. `run.py count_recordings` observed 9 and B4's own count window
        # is {8,9}; the committed tree carries SEVEN recordings (1 subject + 6
        # booster debris) over THREE JointBreak branch points. The two are not in
        # conflict - the count is commit-blind by design - and the difference was
        # exactly two UNCOMMITTED single-POINT sidecar stubs the harvest brought
        # across (91c0ea09... at UT 650.254 and fc56a5b8... at UT 649.414, both
        # `sectionAuthoritative = False`, neither named anywhere in
        # persistent.sfs, and one of them with no `_vessel.craft` at all).
        #
        # THOSE SEVEN FILES WERE PRUNED BY HAND before this fixture was committed,
        # and the reason is a real invariant rather than tidiness:
        # `CommittedFixtureMirrorTests.test_the_authoritative_snapshot_binaries_
        # are_still_committed` requires every committed `.prec` to keep its
        # authoritative `_vessel.craft`, and an orphan stub cannot. They are
        # harvest exhaust of a class no prior recorded fixture produced, because
        # every prior one carried 1-2 recordings, so
        # `harvest_bdock_station.py` has no "sidecar with no RECORDING row" prune
        # to catch them (it prunes readable mirrors, backup dirs and
        # `Parsek/Saves`). Worth adding there before the next multi-recording
        # harvest; nothing about it is a Parsek finding.
        #
        # `branchPoints` = 3 JointBreak and `terminalStates` = 6 Destroyed + 1
        # Landed ARE the contract: the Kerbal X sheds three booster pairs at UT
        # 48.48 / 64.12 / 83.16 and every one of those six children is destroyed
        # on impact while the pod alone survives to the surface.
        #
        # THE BYTES V22M/V22T/V22K ANCHOR ON:
        #   tree             c05c834cd2754892b4588e7ce9220c3f
        #   main recording   28b6e543d67c4d1c9e4763b451c01df5
        #   explicitStartUT  34.5399999999998      (UT0 - the V6M convention)
        #   explicitEndUT    1,274.6835614006252
        #   span             **1,240.143561401 s** (and here first-POINT to
        #                    last-POINT equals the explicit stamps exactly, which
        #                    is NOT true of every fixture - vall-transfer's differ)
        #   FOUR ORBIT_SEGMENTs, ALL `Kerbin`, and **ZERO body-change seams** -
        #     the launch-body-only shape V22M pre-registers as starving both
        #     routing roads. The last segment ends at 853.723561, so the
        #     recording closes with a **420.960 s SEGMENT-LESS DESCENT TAIL**,
        #     which is the part V22 exists to read.
        #   save clock (FLIGHTSTATE UT)  1,276.6235614006234
        #   pointCount 1285, endpointBodyName Kerbin, endpointPhase 1
        "kerbin-splashdown-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 7,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1, "Destroyed": 6},
            "branchPoints": {"JointBreak": 3},
            # 28 = seven recordings x (.prec + .pann + _vessel.craft +
            # _ghost.craft), which after the orphan prune above is also the exact
            # committed count. Stated against the COMMITTED payload on purpose.
            "minAuthoritativeSidecars": 28,
            "recordingIds": ["095aea3ad69949deb610d178576d15d2",
                             "28b6e543d67c4d1c9e4763b451c01df5",
                             "3bebe6f76d8d4422a4780a472aee25f3",
                             "538e778897a24beba12baf394415d029",
                             "b3cd21d7ca2a45a986f27c368a26dca7",
                             "bc1ee56e2d584fcabe45e25d32ca2ee3",
                             "d2226a5d9a4947b5889ec273aead95a7"],
            "schemaGeneration": 4,
        },
        # --- THE FIRST SURFACE-ENDPOINT SUBJECT (AIRLESS) ----------------
        # PROVENANCE: mun-landing-recorded <- B13-mun-landing, run
        # 2026-08-24_1449, PASS attempt 1 (wall 2,811 s, mission wall 2,764.1 s -
        # the suite's most expensive scenario - MISSION-OK across the full
        # twenty-one-phase chain through SURFACE-COMMITTED, `landedOnTargetBody
        # value=Mun` and `landedStable value=SURFACE-COMMIT` both met),
        # --keep-parsek. DLL provenance: the post-#1523 auto-merge-ON build,
        # deployed hash prefix 27f5f31907efce27.
        #
        # WHY IT EXISTS ALONGSIDE `kerbin-splashdown-recorded`: this is **V6 WITH
        # THE ENDPOINT MOVED FROM ORBIT TO SURFACE** - same launch body, target,
        # parent, road, craft family and fixture ancestry as `mun-orbit-recorded`,
        # with EXACTLY ONE shape dimension moved. That makes it the control that
        # separates the two dimensions V22 moves at once (endpoint type AND a
        # multi-recording debris tree). It is also AIRLESS, so its ghost suppresses
        # under `polyline-owns-phase` / `belowAtmosphere=False` where the Kerbin
        # sibling takes the `below-atmosphere` branch - the two fixtures pin
        # different reason tokens on purpose.
        #
        # THE TOPOLOGY IS EIGHT AND THE COMMIT-BLIND COUNT AGREES (both 8, against
        # B13's own {8,8} window) - no orphan stubs here, unlike the Kerbin
        # sibling. FIVE JointBreak branch points, and note that the FIRST of them
        # (UT 34.52, `debrisCount = 3`) carries NO `childId` rows at all: three
        # launch-clamp children coalesced away without minting recordings. Seven
        # Destroyed + one Landed.
        #
        # THE BYTES V23M/V23T ANCHOR ON:
        #   tree             0da22482a8a648c6835b7bcd6b0f200d
        #   main recording   61f3775361fe4130a66a69b1425b7209
        #   explicitStartUT  34.5199999999998      (UT0 - the V6M convention;
        #                    segment 0's startUT is 230.013733, a **195.494 s**
        #                    gap, by far the widest in the corpus and the one that
        #                    would move every bracket if the wrong one were used)
        #   explicitEndUT    23,256.9452936296
        #   span             **23,222.425293630 s**
        #   ELEVEN ORBIT_SEGMENTs: `Kerbin` 0-7 then `Mun` 8-10, with ONE
        #     body-change seam at the adjacent `endUT == startUT` pair
        #     **16,425.168889** - a seam offset of **16,390.648889 s** off UT0,
        #     the number `Orbital(Mun) same-parent ... off=` should reproduce.
        #   The last segment ends at 20,966.465294, so the recording closes with a
        #     **2,290.480 s SEGMENT-LESS DESCENT-AND-LANDED TAIL** - the part V23
        #     exists to read, and five times longer than the Kerbin sibling's.
        #   save clock (FLIGHTSTATE UT)  23,258.405293629632
        #   pointCount 1442, endpointBodyName Mun, endpointPhase 1
        "mun-landing-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 8,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1, "Destroyed": 7},
            "branchPoints": {"JointBreak": 5},
            # 32 = eight recordings x (.prec + .pann + _vessel.craft +
            # _ghost.craft), which is also the exact committed count here.
            "minAuthoritativeSidecars": 32,
            "recordingIds": ["2927d112f61743be94e431e91dd79830",
                             "5c4faaf2d48345138df2620561d9c38f",
                             "61f3775361fe4130a66a69b1425b7209",
                             "940b1f5a759347bb8b44e9cab7da089c",
                             "9697229f1b644c948dce380c64b133ca",
                             "cee839f75a824bc2b65a8e2350ab1993",
                             "d3a8c31ace604370b474d04a4584bf7f",
                             "d9b5675fc64f439aa5fff170f72d6ad4"],
            "schemaGeneration": 4,
        },
        # --- THE SPLIT-RULE-VERSION-4 MUN LANDING ------------------------
        # PROVENANCE: mun-landing-recorded-v4 <- B13-mun-landing, run
        # 2026-12-07_0054, PASS (mission OK, recordings.count 15 inside the
        # widened 15..16 window), --keep-parsek through the
        # --expect-situation LANDED gate, from the run's own `_save`
        # snapshot. Flown on branch v4-step5 at fdadfceaa, whose C# source is
        # build 496c94ba8 (`SplitRuleVersionCurrent` = 4), copy lease on
        # stock-minimal, deployed DLL sha256 9f18576f86cf... A NEW fixture
        # beside `mun-landing-recorded`, never over it: that one's consumers
        # (V23M, V23T, FW-6, KSS-1, ...) and pins stay.
        #
        # The same flight profile as `mun-landing-recorded`, committed under
        # split rule version 4, so every row carries `splitRuleVersion = 4`,
        # none is left `splitPending`, and the main craft is EIGHT chain
        # segments (chain 37e99f28...): ascent | circularization 213.06,
        # circularization | orbit 300.75 (A1), orbit | transfer 1872.81
        # (L1), transfer | transfer 4897.29 (L2, the course correction),
        # transfer | descent 21556.38 (L4 at the capture's start: this
        # flight held its Mun parking orbit about 60 s, under the 120 s
        # maneuver gap, so the capture and the descent burn are one
        # maneuver and the parking orbit gets no row), descent | approach
        # 22843.03, approach | surface 23009.27. 15 recordings = 8 chain
        # segments + 7 debris. `trees` is 1 although the file holds TWO
        # RECORDING_TREE nodes: the second is the in-flight copy
        # (isActive = True) of the same tree id 397664441cc1..., so every
        # recording id is reported twice (as on every B13 run since
        # 2026-11-01). Landed 1 = the last chain segment cd455703...;
        # Destroyed 7 = the seven debris rows; the other seven chain
        # segments carry no terminal state. Save clock 23,292.373.
        # 54 authoritative sidecars over the 15 recordings.
        "mun-landing-recorded-v4": {
            "trees": 1, "committedTrees": 1, "recordings": 15,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 1, "Destroyed": 7},
            "branchPoints": {"JointBreak": 5},
            "minAuthoritativeSidecars": 54,
            "recordingIds": ["308510df52c543728d7efaa468063968",
                             "393200cba04b42ebbe55861f265cdd3b",
                             "3e9e19817c34471f90f80ce39890588f",
                             "42b4f70236ed4743bc793ec402485a92",
                             "581b33b8273b4245b28cc05548dde594",
                             "5d4a191c20714100af9f6885c424c288",
                             "72c40072d3414c0fae0c3f4fec37cea5",
                             "7f675750ef8a4128a72af5bf6131731f",
                             "82d31ed81b394df2b3ed689267b9706b",
                             "88e8b43e90254c4d83e26a8ee6b3bd08",
                             "9aa2952b2294424bae9a7a8160b747fb",
                             "b0c318450d144f8bade95a51f19ca011",
                             "b852f161963f46bbb1646d797d27e95f",
                             "beecb4a3c9a24d39a30421514fcd9208",
                             "cd45570342c242b6bfd514fb8a7b0434"],
            "schemaGeneration": 4,
        },
        # --- THE FIRST FREE-PLAY SUBJECT (A NEW PROVENANCE CLASS) --------
        # PROVENANCE: duna-one-recorded <- THE OPERATOR'S OWN HAND-PLAYED
        # SESSION, snapshot `logs/2026-08-25_1537_s15-duna-one-manifest-run2`
        # (save `s15`), VISUALLY VALIDATED BY THE OPERATOR 2026-08-25. Harvested
        # `--save-dir <log copy>/saves/s15 --target-name duna-one-recorded
        # --expect-situation PRELAUNCH --keep-parsek` (the gate passed on
        # 'Jumping Flea' PRELAUNCH, vessels=13), then stripped and repaired by
        # `harness/tools/build_duna_one_recorded.py`.
        #
        # WHY THAT PROVENANCE IS DIFFERENT FROM EVERY ENTRY ABOVE, and why it
        # matters more than the usual run id: all fourteen siblings are the
        # product of a DRIVEN harness run - one scenario, one craft, one
        # committed tree, harvested verbatim out of the produced save. This one is
        # a real mission a human flew for its own sake, so it carries shapes a
        # synthesised profile does not reach: a four-segment vessel CHAIN across
        # an interplanetary transfer, a controlled-decoupled probe, an EVA branch
        # point, six pieces of ascent debris, a loop-ARMED MISSION row
        # (`loopPlayback = True`), and a save clock five billion seconds in. That
        # is what the M-A7 RC-WARP lane needs to read.
        #
        # IT IS NOT THE HARVEST'S RAW OUTPUT, and the difference is a recipe, not
        # a hand-edit. A free-play save carries a career, not a subject: this one
        # held FOUR unrelated RECORDING_TREEs, 47 sidecar families, five stand-in
        # kerbal slots, one orphan RECORDING_SUPERSEDES row, 12 MB of orphan-sweep
        # `_quarantine`, and twelve analyzer INV2 FAILs. Everything kept or
        # dropped is spelled out in `build_duna_one_recorded.py`, which also has a
        # `--check` mode wired to `DunaOneRecordedFixtureDriftTests` in
        # `test_build_duna_one_recorded.py`, so a hand-edit of these bytes reds in
        # the harness suite rather than in a live flight. The committed save reads
        # GREEN under `analyze-recordings.ps1 -FailOnRed -FreshSaveGate`
        # (`FAIL=0 WARN=15 RED=0`; the 15 are INV8 phantom-attribution WARNs from
        # the restored `ledger.pgld`, which still records the whole free-play
        # career - see the todo entry).
        #
        # THE INV2 REPAIR, named here because it is the one place the committed
        # bytes differ from what Parsek wrote. The main transfer recording
        # `61e9177193444e329247d0e8288cf91e` carried SIX redundant TrackSections,
        # each a duplicate of coverage a neighbour already owned, and
        # `Inv2NoDoubleCover` FAILs on every one. The builder dropped exactly
        # these six (index, span) and NOTHING ELSE - no trajectory point moved, no
        # other recording was touched, and the top-level 22-entry ORBIT_SEGMENT
        # list is byte-untouched:
        #   34  [64044032.725027621, 65004886.739419721]  Kerbin->Sun seam
        #   43  [70898646.0584081,   70912683.547375381]  Sun->Duna seam
        #   47  [70956143.35894987,  70956471.231831044]  Duna->Ike seam
        #   51  [70958360.7066507,   70958731.38776888]   Ike->Duna seam
        #   60  [70960696.459866241, 70960923.929514691]  contained in 61
        #   62  [70960923.929514691, 70962487.1269182]    contained in 61
        # Sections 34/43/47/51 are the frame-less `ref=0 src=0` shells of an
        # EXACT-span pair whose other half is the `ref=2 src=2` OrbitalCheckpoint
        # carrying that span's ORBIT_SEGMENT; 60 and 62 partition section 61
        # exactly, and 62's nested segment is element-for-element identical to
        # 61's. Coverage is therefore invariant, which the builder asserts rather
        # than assumes. The four seam positions are NOT a coincidence - see
        # todo-and-known-bugs.md -> RECORDER-SUSPECTED-DOUBLE-EMIT-AT-SOI-SEAM.
        #
        # THE BYTES THE RC-WARP LANE ANCHORS ON, all re-measured off THESE
        # COMMITTED BYTES:
        #   tree id          1ccdb19215034ac19f3a8e31697b05ed
        #     root group "Duna One", MISSION 0aad5325bcfb4ea1a147d8691ec26443
        #     name "Duna One", loopPlayback True, loopAnchorUT 5180683162.3895044
        #   main transfer    61e9177193444e329247d0e8288cf91e (chainIndex 1 of the
        #     four-segment chain aff63064eefd4ee0a099f5c57728bb55)
        #   explicitStartUT  52,569,490.911798075   (UT0 - the V6M convention;
        #                    ORBIT_SEGMENT 0's startUT is 52,569,494.685523860,
        #                    a 3.774 s gap that would put every bracket off)
        #   explicitEndUT    70,963,652.639611751   span 18,394,161.727813676 s
        #   TWENTY-TWO top-level ORBIT_SEGMENTs, body roster Kerbin x9 (0-8),
        #     Sun x3 (9-11), Duna x2 (12-13), Ike x2 (14-15), Duna x6 (16-21),
        #     and FOUR body-change seams - more than any other committed subject -
        #     each an exact adjacent `endUT == startUT` pair. Offsets from
        #     explicitStartUT, quoted as the Python repr of the subtraction:
        #       Kerbin->Sun at 64,044,032.725027621  off 11474541.813229546
        #       Sun->Duna   at 70,898,646.0584081    off 18329155.14661002
        #       Duna->Ike   at 70,956,143.35894987   off 18386652.447151795
        #       Ike->Duna   at 70,958,360.7066507    off 18388869.79485263
        #     The Duna->Ike->Duna pair is a 2,217.348 s Ike SOI GRAZE on the way
        #     in, not a moon capture; the destination is Duna.
        #   save clock (FLIGHTSTATE UT)  5,336,112,610.6518345, activeVessel 8
        #     ('Jumping Flea', PRELAUNCH), 13 VESSEL nodes, Mode SANDBOX
        #   pointCount total 1921 over the 13 recordings (largest 681 = the
        #     transfer, smallest 18 = the landing tail)
        #
        # `terminalStates` SUMS TO 9, NOT 13, AND THAT IS CORRECT: the four
        # members of the chain (5d68d429 / 61e91771 / 0b91670c / 7609b87b) carry
        # NO `terminalState` key at all, so `observed_structure_facets` counts
        # none for them. Landed 2 = the landed Kerbal X `cead1f22` plus
        # Valentina's EVA `f9caa140`; Orbiting 1 = the decoupled `Kerbal X Probe`
        # `6561c8eb`; Destroyed 6 = the six ascent debris. `branchPoints` carries
        # the suite's FIRST `EVA` entry alongside 4 `JointBreak`.
        #
        # `minAuthoritativeSidecars` IS 50, NOT 52 (13 x 4), and that is also
        # correct: `61e91771` and `0b91670c` are chain CONTINUATIONS and reuse the
        # chain head's `_vessel.craft` rather than carrying one - which is why
        # `CommittedFixtureMirrorTests` grew its chain-continuation exemption for
        # this fixture. The committed count is exactly 50.
        "duna-one-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 13,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1, "Landed": 2, "Destroyed": 6},
            "branchPoints": {"EVA": 1, "JointBreak": 4},
            "minAuthoritativeSidecars": 50,
            "recordingIds": ["0b91670cf8334780a2b78687e80d6923",
                             "4ed6e4f2767d455685b64b488704a023",
                             "5d68d429060b429987bc8be7bb930bd2",
                             "61e9177193444e329247d0e8288cf91e",
                             "6561c8eb97dd48d6825e9d6c7c04d22a",
                             "6dae41d1b2584f0cbc49afdd587cbdfe",
                             "70e9c28bd20947d0afeaa1deb9215e34",
                             "7609b87bc4fa44788ecd180e177b8475",
                             "7c92064d5d0640a1a18126bc2aab2cc7",
                             "b06a8b5f81274995879f42b67d24eae8",
                             "cead1f22d40443f48d1bd955ad072257",
                             "efe1ab5e2fbd48dd868c724f3ab56344",
                             "f9caa140787248f3b67d48dfcf494c7b"],
            "schemaGeneration": 4,
        },
        # --- THE W1 LANDINGS: STOCK COPIES OF THE OPERATOR'S PL MISSIONS ---
        # PROVENANCE: built by tools/build_stock_landing_copy.py from the
        # operator's own "Eve 3 - PL" / "Duna 3 - PL" trees (his Steam career,
        # staged read-only as local fixtures eve3-pl / duna3-pl) over the
        # fresh-sandbox template: one committed tree each, no vessel, no ledger.
        # Two ReStock+ parts mapped to stock (restock-fuel-tank-0625-3 ->
        # miniFuelTank, restock-reactionwheel-radial-1 -> sasModule); the
        # builder's --check re-verifies the copy. Chain continuations reuse the
        # head's _vessel.craft, so the sidecar floor is the committed count.
        "eve3-landing-stock": {
            "trees": 1, "committedTrees": 1, "recordings": 9,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 2, "Landed": 1, "Orbiting": 1},
            "branchPoints": {"JointBreak": 4},
            "minAuthoritativeSidecars": 22,
            "recordingIds": ["339541bd066047c0955593b9ebf6dca3",
                             "3ebaf8b476d442609e4fd002578a92e9",
                             "4a6e08ca5e2e4bdb94f52761f97d3ab7",
                             "51e1b077c9a64b8f9eabb5edd10bd9fe",
                             "56492f04e4b641cb94b08d480e8ae802",
                             "7d6926bcde53417e82a7a060dff06dac",
                             "8c759132b94146388cd0ac3205e6e638",
                             "bde90954f4634d28aba674f29b608fd3",
                             "e3402a0961264fe5a4c10d39ede81b79"],
            "schemaGeneration": 4,
        },
        "duna3-landing-stock": {
            "trees": 1, "committedTrees": 1, "recordings": 10,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 4, "Landed": 1},
            "branchPoints": {"JointBreak": 4},
            "minAuthoritativeSidecars": 25,
            "recordingIds": ["27c66011e6b944829bd024e3975f9b01",
                             "331ba2934d6a491c847003410e4b1baf",
                             "683c99abe14442dd8269951245f6e66f",
                             "7ff6f1bc408f40ffa45dab036975e038",
                             "94ec405ab82745f391520af7c1b30428",
                             "b413c510ecbd439582a8e54cffc49533",
                             "b4d7ac0cf0da4dbab567f5e399288ad9",
                             "b6c01573d8874b4eb8e123a6693a9542",
                             "c8c907a66120419a9afaa55ab5f507ca",
                             "df77e350f78143209bd507497cd4dce2"],
            "schemaGeneration": 4,
        },
        # PROVENANCE: moho2-landing-stock <- the operator's own "Moho 2 - PL"
        # (12 recordings, tree c173a6905c994264a42b29064bc70996), a direct Moho
        # landing (SOI entry to touchdown about 27 min, no parking at Moho),
        # built by tools/build_stock_landing_copy.py over fresh-sandbox from the
        # local fixture c1-moho2 (staged read-only, --no-quicksaves). Four
        # ReStock+ parts mapped to stock: restock-fuel-tank-0625-5 ->
        # miniFuelTank, restock-reactionwheel-radial-1 -> sasModule,
        # restock-reactionwheel-1875-1 -> advSasModule, restock-antenna-stack-3
        # -> HighGainAntenna; one --keep-string `same-recording` (the
        # spawnSuppressedByRewindReason token). Six continuations reuse the
        # head's _vessel.craft, so the sidecar floor is the committed count.
        "moho2-landing-stock": {
            "trees": 1, "committedTrees": 1, "recordings": 12,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 3, "Landed": 1, "Orbiting": 2},
            "branchPoints": {"JointBreak": 5},
            "minAuthoritativeSidecars": 30,
            "recordingIds": ["073f1920edbb4ebfa0a9da931f7e73ee",
                             "0b9533ac4b8940269e616f39209a1c92",
                             "176a39f697354235b5cfb18869655793",
                             "34f9e78b6b6c4d2793ee3ac738adff24",
                             "4a79b540f84a48ac80daeb48cc125056",
                             "75bf30bd245c4f7fbd348db08e33a646",
                             "b3c89e30dfab4b1793e4cde20398b3c2",
                             "b3f026e652114baf911bf62bd290cbf4",
                             "b42390283a814e478caf5e34765d11f4",
                             "bbdc6f08533a40fe864720396083cfcb",
                             "f8fbe03c0d094328938e13908dbd3e2d",
                             "fc85fc82ad6e47d49698e65bdbd7ee9d"],
            "schemaGeneration": 4,
        },
        # --- THE HELIOCENTRIC-PARKING DEPARTURE ---------------------------
        # PROVENANCE: duna-park-recorded <- THE SAME OPERATOR SAVE as
        # `duna-one-recorded` above (snapshot
        # `logs/2026-08-25_1537_s15-duna-one-manifest-run2`, save `s15`,
        # visually validated 2026-08-25), harvested `--save-dir <log copy>/saves/s15
        # --target-name duna-park-recorded --expect-situation PRELAUNCH
        # --keep-parsek` (the gate passed on 'Jumping Flea' PRELAUNCH,
        # vessels=13), then stripped and repaired by
        # `harness/tools/build_duna_park_recorded.py`. That save carried FOUR
        # unrelated RECORDING_TREEs; this fixture keeps a DIFFERENT one from its
        # sibling, so the two are disjoint payloads out of one harvest.
        #
        # WHY IT IS A SEPARATE SUBJECT AND NOT A DUPLICATE OF `duna-one-recorded`.
        # Both are crewed Duna missions with a multi-segment chain, ascent
        # debris, a decoupled probe and an EVA - the counts below barely separate
        # them. What separates them is HOW THEY GET TO DUNA, which lives in the
        # transfer recording's ORBIT_SEGMENT list and which no saveparse facet
        # reads:
        #
        #   `duna-one-recorded` (tree 1ccdb192) is a DIRECT transfer. It parks in
        #   KERBIN orbit (six consecutive Kerbin segments at sma 731,229.576,
        #   ecc 0.00131), ejects, and its three Sun segments are ONE conic split
        #   by warp (sma 17,604,964,389.77 throughout). The departure burn
        #   happens inside Kerbin's SOI.
        #
        #   THIS ONE (tree ced78481, "Kerbal X #2") is a HELIOCENTRIC PARKING
        #   DEPARTURE - the operator's own description was "orbits the star until
        #   alignment is good". Its transfer `aa48920e...` (856 points, the
        #   largest recording in the source save) ejects from Kerbin almost
        #   immediately (segment 1 = Kerbin sma 55,427,165.82, ecc 0.97577, an
        #   escape ellipse) and then COASTS ON ONE SUN ORBIT across THREE
        #   consecutive segments whose elements agree to ten significant figures:
        #     seg 2  sma 14,072,049,898.090191  ecc 0.0326934153364881
        #            [2,547,568,544.056056  -> 2,560,670,336.8959155]
        #     seg 3  sma 14,072,049,898.089064  ecc 0.032693415336629207
        #            [2,560,670,342.59591   -> 2,560,985,257.3773251]
        #     seg 4  sma 14,072,049,898.090006  ecc 0.03269341533672783
        #            [2,560,985,293.2372909 -> 2,561,070,763.99165]
        #   That is 13,502,219.94 s held (about 156 Kerbin days) at 3.5% outside
        #   Kerbin's own heliocentric sma (13,599,840,256 m) - a PHASING orbit,
        #   not a transfer. THE DEPARTURE BURN IS AN ELEMENT STEP at
        #   2,561,070,900.0315204: seg 5 jumps to sma 17,908,765,008.460636 /
        #   ecc 0.19216439941 (+27% sma, +488% ecc).
        #
        # The third candidate was ruled out MECHANICALLY: tree 7f01f8b9 (also
        # named "Kerbal X") carries NO Sun segment at all - its two chains run
        # Kerbin -> Mun -> Kerbin and never leave the Kerbin system.
        #
        # THE BYTES A LANE ANCHORS ON, all re-measured off THESE COMMITTED BYTES:
        #   tree id          ced7848157674b8ea19311377c0f6fbc
        #     root group "Kerbal X #2", MISSION 6fa271def0a549eb8375ddbf445b1344
        #     name "Kerbal X #2", loopPlayback False,
        #     loopAnchorUT 5080722184.761054
        #   park transfer    aa48920e43fb4bf483940e0d8191a1ce (chainIndex 1 of the
        #     four-segment chain 1d63a7a6cd86466389b748bf8f092f42)
        #   explicitStartUT  2,547,277,637.2482719  explicitEndUT
        #     2,570,542,381.0310211  span 23,264,743.782749 s
        #   FOURTEEN top-level ORBIT_SEGMENTs, body roster Kerbin x2 (0-1),
        #     Sun x4 (2-5), Duna x8 (6-13), and TWO body-change seams:
        #       Kerbin->Sun at 2,547,568,544.056056
        #       Sun->Duna   at 2,570,454,935.6223264
        #     Duna arrival is hyperbolic (ecc 3.6025) and CAPTURES into an
        #     ellipse at 2,570,492,255.33601 (sma 495,883.11, ecc 0.042042).
        #   save clock (FLIGHTSTATE UT)  5,336,112,610.6518345, activeVessel 8
        #     ('Jumping Flea', PRELAUNCH), 13 VESSEL nodes, Mode SANDBOX - all
        #     four shared with `duna-one-recorded`, which is stripped from the
        #     same save and therefore carries the same world.
        #   pointCount total 2706 over the 14 recordings (largest 856 = the park
        #     transfer, smallest 26 = the decoupled probe)
        #
        # THE INV2 REPAIR, named here because it is the one place the committed
        # bytes differ from what Parsek wrote. The analyzer Forbid gate was run
        # FIRST on the freshly stripped bytes and read `FAIL=4 WARN=16 RED=1`;
        # the builder then dropped exactly these four redundant TrackSections
        # from `aa48920e...` (52 -> 48) and NOTHING ELSE - no trajectory point
        # moved, no other recording was touched, and the 14-entry top-level
        # ORBIT_SEGMENT list is byte-untouched:
        #    1  [2547277750.9906116, 2547280707.4508519]  frame-less shell,
        #       a strict prefix of section 2
        #    3  [2547280707.4508519, 2547281403.3664637]  a re-clip of section
        #       2's conic (same elements, same epoch), contained in it
        #   12  [2547568544.056056,  2560670336.8959155]  KERBIN->SUN SOI SEAM:
        #       a `ref=0` shell duplicating section 13, the checkpoint that
        #       carries the PARK segment itself
        #   30  [2570454935.6223264, 2570490859.060472]   SUN->DUNA SOI SEAM:
        #       the same shape beside section 31's arrival checkpoint
        # Two of the four sit exactly on SOI seams, which is not a coincidence -
        # see todo-and-known-bugs.md -> RECORDER-SUSPECTED-DOUBLE-EMIT-AT-SOI-SEAM.
        # After the repair the save reads GREEN under
        # `analyze-recordings.ps1 -FailOnRed -FreshSaveGate`
        # (`FAIL=0 WARN=16 RED=0`; the 16 are INV8 phantom-attribution WARNs from
        # the restored `ledger.pgld`, which still records the whole free-play
        # career - the same class the sibling carries 15 of).
        #
        # `terminalStates` SUMS TO 10, NOT 14, AND THAT IS CORRECT: the four
        # members of the chain (8538d9e1 / aa48920e / acf1435a / c5d0148a) carry
        # NO `terminalState` key at all. Landed 3 = the landed Kerbal X
        # `5466feba`, Merger's EVA `2f724cbd`, and debris `8884af4a`;
        # Destroyed 4 + SubOrbital 1 = the ascent debris; Orbiting 2 = the
        # decoupled probe `ed76396d` and the Duna-shed debris `9f68333f`.
        #
        # `minAuthoritativeSidecars` IS 54, NOT 56 (14 x 4): `aa48920e`
        # (chainIndex 1) and `acf1435a` (chainIndex 2) are chain CONTINUATIONS
        # and reuse the chain head's `_vessel.craft`. NOTE that `c5d0148a`
        # (chainIndex 3) is NOT among them - it carries its own - so the
        # exemption is a MEASURED list, not "every continuation".
        "duna-park-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 14,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 3, "Destroyed": 4, "SubOrbital": 1,
                               "Orbiting": 2},
            "branchPoints": {"EVA": 1, "JointBreak": 6},
            "minAuthoritativeSidecars": 54,
            "recordingIds": ["2f724cbd0030407f884e125e89f0add0",
                             "5466febaeffa4042ba211c0e1fe88b91",
                             "5f7e2b8768a642deb919163c8d2ed8ee",
                             "8538d9e156a34af194083c6068739888",
                             "8884af4a14f84256b73704a97a2e5476",
                             "8eabd16b458f4317a24e2e1adc6cec9c",
                             "9f68333fa762479e81bfe7d1827d4afd",
                             "aa48920e43fb4bf483940e0d8191a1ce",
                             "acf1435a6df24b2aa2abbc6da88d6b36",
                             "c5d0148a530348c9a5effad16021b836",
                             "d154c46d7d884bb582559e18fb55e730",
                             "df7ebece093b4c828f9a41c25e18927c",
                             "ed76396d1c8e42a8b4e9c7a39f868063",
                             "f475897c8f4a4523835b3620197b5af2"],
            "schemaGeneration": 4,
        },
        # --- THE FIRST ROUTE SUBJECT (B27) --------------------------------
        # PROVENANCE: depot-route-recorded <- THE OPERATOR'S OWN FREE-PLAY
        # SANDBOX SAVE `Kerbal Space Program/saves/orbital supply route DELIVERY
        # test` (340,420 B), harvested from a scratch COPY (the live save is
        # read-only) with `--target-name depot-route-recorded
        # --expect-situation ORBITING --keep-parsek`, then finished by
        # `harness/tools/build_depot_route_recorded.py`.
        #
        # WHY IT IS A HARVEST AND NOT A FLIGHT, which is a ratified deviation
        # from B27's register entry rather than a shortcut. That entry called for
        # a route forged "over the BDOCK station fixture", and that path is
        # CLOSED: route candidacy is gated on `IsTreeFullySealed`, and `SealSlot`
        # / `RouteCommand` are RESERVED command-seam verbs (H35
        # ROUTE-CANDIDACY-GATED-ON-SEAL-NO-SEAM-PATH), so no driven run can
        # create a ROUTE at all today. Free-play harvest - the
        # `duna-one-recorded` provenance class - is the only verb-free path.
        # B27 therefore ships as a FORGE-CLASS STAMP (tool + drift test, no
        # flight); the flight variant stays deferred behind those two verbs.
        # The deviation is recorded in `docs/dev/autotest-roadmap.md`'s G1 note.
        #
        # THE FIXTURE IS NAMED `depot-route-recorded` AND NEVER AFTER THE SOURCE
        # SAVE, deliberately: `run.py::stage_fixture` rmtree's the same-named
        # save inside the automation instance, so a fixture called
        # `orbital supply route DELIVERY test` would delete the operator's
        # hand-played save the first time any scenario staged it.
        #
        # THE ROUTE - the one thing this fixture exists for. ITS SHAPE IS PINNED
        # IN THIS MAP as of 2026-09-02 (the `"routes"` key below), read through
        # `saveparse.observed_routes_facets`; the SAME dict is
        # `build_depot_route_recorded.ROUTE_FACET_PINS`, so the sweep and the
        # builder check are two consumers of ONE measurement rather than two
        # hand-kept copies. The float CLOCKS, the four SOURCE rows' nine
        # `RevalidateSources` fields and the STOP endpoint's resolution to a live
        # `Depot` VESSEL node stay builder-side in `verify_route` (wired into the
        # suite by `DepotRouteRecordedFixtureDriftTests`): a facet should not
        # carry a fixture's float identity. The full route, for reference:
        #   id                    5420f805fcbb453b8d5928b71393f14b
        #   name                  "Route: Kerbin -> Kerbin" (the real string
        #                         carries U+2192, not an ASCII arrow)
        #   status                Active, completedCycles 1, skippedCycles 0,
        #                         pauseAfterCurrentCycle True, isKscOrigin True
        #   backingMissionTreeId  c9ef80ee91b34de2b3717a4fb8bd1226
        #   dockMemberRecordingId 70667ab4a1d34ef0bc05ce9911bfcd30
        #   recordedDockUT        17,478.248634212287 (= nextDispatchUT)
        #   dispatchWindowEpochUT 1,420.246738452149
        #   dispatchWindowPeriod  0 (SameBody - both ends are Kerbin, so there is
        #                         no synodic window and the cadence is the
        #                         transit duration alone)
        #   dispatchInterval      16,058.001895760137 (= transitDuration)
        #   RECORDING_IDS         44129e52 / 8b036c83 / 0c8ec58d / 70667ab4
        #                         (treeOrders 0 / 7 / 8 / 9 of the backing tree)
        #   STOP                  DockingPort, endpoint vesselPersistentId
        #                         3620499050 = `Depot`, Kerbin, alt 215,032.70 m,
        #                         DELIVERY_MANIFEST LiquidFuel 80.28 / Oxidizer
        #                         98.12
        #
        # BOTH TREES ARE KEPT WHOLE, and neither half of that is bookkeeping.
        # `c9ef80ee` is the ROUTE's backing tree: `RouteStore.RevalidateSources`
        # compares NINE `SOURCE` fields (recordingId / treeId / treeOrder /
        # startUT / endUT / sidecarEpoch / format / generation / routeProofHash)
        # against a live rebuild, and ANY drift flips the route to
        # `SourceChanged`, which never auto-recovers and would kill the
        # GhostDriving state the lane reads. `af5628b4` ("Kerbal X") was checked
        # for independence and is NOT independent: its chain recordings
        # `56298d83` and `ed43b6fb` carry `vesselPersistentId 3620499050` and
        # `recordedVesselGuid 05d3ea0f...`, the SAME LAUNCH as the `Depot` the
        # STOP endpoint names - it is that vessel's own launch lineage. The
        # drift test asserts that guid link rather than trusting this comment.
        #
        # THE ACTIVE VESSEL WAS RE-POINTED, and this is the one edit to the save
        # body. The source save's `activeVessel = 0` is an ASTEROID
        # (`Ast. YRJ-552`), which the harvest's focusability check happily
        # accepts; the builder re-points it to index 9 = `Depot` (pid 3620499050,
        # ORBITING), re-resolving the index by name + pid rather than trusting
        # the number. `--expect-situation ORBITING` is armed against the
        # situation of the vessel that ends up focused, and is true of both.
        #
        # THE INV2 REPAIR. The analyzer Forbid gate was run FIRST, before any
        # repair, and read `FAIL=2 WARN=0 RED=1`: two INV2-NO-DOUBLE-COVER FAILs
        # on the Transporter's chain segment `a85a7ae0...` (50 TrackSections).
        # The builder dropped exactly two and NOTHING ELSE (50 -> 48):
        #   26  [6163.7967133907259, 6194.1851923946306]  a frame-less 65-byte
        #       shell with NO ORBIT_SEGMENT, a strict prefix of section 27
        #   28  [6194.1851923946306, 6590.41224317588]    a re-clip of section
        #       27's conic - same inc/ecc/sma/lan/argPe/mna/body/ofr* and the
        #       same `epoch = 6163.7967133907259`
        # 26 and 28 partition 27's span exactly, so coverage is invariant.
        # CRITICALLY `a85a7ae0` is NOT one of the four ROUTE source recordings,
        # so no `routeProofHash` and no SOURCE row covers it; the drift test
        # asserts that rather than leaving it to this comment. After the repair
        # the save reads GREEN under `analyze-recordings.ps1 -FailOnRed
        # -FreshSaveGate` (`FAIL=0 WARN=0 INFO=0 STALE=0 RED=0` - the only
        # RECORDED fixture in this map with a zero-WARN reading).
        #
        # OTHER MEASURED BYTES:
        #   save clock (FLIGHTSTATE UT)  36,138.111257421704, 19 VESSEL nodes,
        #     Mode SANDBOX. `Transporter` (pid 788309716, Ship, ORBITING) must
        #     survive alongside the Depot: it flew the delivery leg and
        #     recording `efb9be71` is its trajectory.
        #   `terminalStates` SUMS TO 19, NOT 22: the four chain members
        #     (56298d83 / ed43b6fb / 44129e52 / a85a7ae0) carry no
        #     `terminalState`, and `70667ab4` - the dock member - carries none
        #     either, because the route's cycle is still running.
        #   `branchPoints` carries the suite's first `Dock` and `Undock` entries
        #     alongside 8 JointBreak and 1 Launch.
        #   `minAuthoritativeSidecars` is 86 = 22 x .prec + 22 x .pann +
        #     21 x _vessel.craft + 21 x _ghost.craft; `0c8ec58d` carries no
        #     `_vessel.craft` and `70667ab4` no `_ghost.craft`.
        #   pointCount total 3115 over the 22 recordings (largest 638 = the
        #     Transporter's chain segment, smallest 40 = the dock member).
        #
        # WHAT THE FIXTURE DOES NOT CARRY, all removed by the builder: the
        # source's `Backup/` (four rolling `persistent (...).sfs`, ~1.1 MB), the
        # EMPTY `Parsek/RewindPoints/`, and `Ships/` (the operator's edited
        # `Kerbal X.craft` plus KSP's `Auto-Saved Ship.craft` VAB autosave - this
        # is a RECORDED render subject that launches nothing, exactly like
        # `duna-one-recorded`, which carries no `Ships/` either).
        "depot-route-recorded": {
            "trees": 2, "committedTrees": 2, "recordings": 22,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 14, "Orbiting": 3, "Docked": 2},
            "branchPoints": {"JointBreak": 8, "Launch": 1, "Dock": 1,
                             "Undock": 1},
            "minAuthoritativeSidecars": 86,
            "recordingIds": ["0254e32d38344f81a55aa548e46fc3f8",
                             "0c8ec58d618246e38eafedc116a262c8",
                             "0d81230e06274d40a051ad865fea45f7",
                             "1e447d2a207c4a6faca53929c799b112",
                             "271fcf13cf324aab99dedf022a0b8701",
                             "3a881d7e090d420bb83d86324a1e358d",
                             "44129e52aec64f08b25cdd3ca22ea34d",
                             "56298d8360d14db68d488f6d2aee7f72",
                             "6996cdece5f946558130f27e9fd94f9a",
                             "70667ab4a1d34ef0bc05ce9911bfcd30",
                             "8b036c83624b44e6b531f03990d31b5e",
                             "8b76aa505ea1490282a77127eca60e42",
                             "9290180cd1034abcb977e12c5e16ec4b",
                             "997efb42ed894fbd8e7f92ed628d69f4",
                             "a85a7ae00da043c28e13fe221630ce85",
                             "bc856135add54204b51fe6479fcc3947",
                             "d44fdc4cc1284b839c0cbd52718727d9",
                             "e269b79b5540422898bec716523b16e0",
                             "ed43b6fbd97b438895d9cfbaf3bf1c9b",
                             "ee42e0e523a84732a5a96b25ccedb58d",
                             "ef23bb0df71645f4833607864ea2c627",
                             "efb9be7191284013983a9f3662604bc4"],
            "schemaGeneration": 4,
            # THE CORPUS'S ONLY COMMITTED ROUTE, as the shared facet reads it.
            # Byte-identical to `build_depot_route_recorded.ROUTE_FACET_PINS`
            # (asserted below), and identical to what five produced saves of two
            # scenarios measured off these bytes: V18T runs 2026-08-26_2042 /
            # _2317 / _2318 and H40 runs 2026-08-28_2253 / _2358 all read
            # count 1 / statuses {Active: 1} / codecRejects 0 through this same
            # parser. Neither lane mutates the route, so that agreement is the
            # determinism statement a `[expectations.routes]` window rests on.
            "routes": {
                "count": 1, "dormant": 0, "stops": 1, "sourceRefs": 4,
                "completedCycles": 1, "skippedCycles": 0,
                "codecRejects": 0, "unparsed": 0, "unknownStatuses": 0,
                "unknownConnectionKinds": 0,
                "statuses": {"Active": 1},
                "connectionKinds": {"DockingPort": 1},
                "originBodies": {"Kerbin": 1},
                "destinationBodies": {"Kerbin": 1},
                "holdKinds": {},
                "ids": ["5420f805fcbb453b8d5928b71393f14b"],
                "destinationVesselPids": ["3620499050"],
                "dismissedCandidates": 0, "promptedCandidates": 0,
            },
        },
        # --- THE SUPPLY-ROUTE LANE HOST (RVR-1 / RVR-2 / RVR-3 / H56) -----
        # H56 stages it for a LIVE reason rather than for this payload: its six
        # self-provisioning `RouteDockCapture` cells read none of the corpus and
        # want the active vessel's LANDED situation, which is what drives the
        # origin-proof probe's non-PRELAUNCH branch. The pinned facets below are
        # unaffected by it - the cells' per-test baseline restore is what keeps
        # them so, and the lane's `recordings.count = 5` is the instrument.
        # PROVENANCE: rover-route-recorded <- THE OPERATOR'S OWN HAND-FLOWN
        # SANDBOX SAVE `logistics-rover-A`, collected 2026-08-30 into
        # `.claude/worktrees/logs/2026-08-30_1106_rover-route/saves/
        # logistics-rover-a` (persistent.sfs 364 KB, 33 sidecar files),
        # harvested from a scratch COPY with `--target-name
        # rover-route-recorded --expect-situation PRELAUNCH --keep-parsek`,
        # then finished by `harness/tools/build_rover_route_recorded.py`.
        # The `duna-one-recorded` / `depot-route-recorded` provenance class.
        #
        # THE COLLECTED-LOG RESTORE. `collect-logs.py` moves the save's
        # `Parsek/` to a SIBLING `parsek/` and leaves only `Parsek/Recordings`
        # behind, so the six `Parsek/GameState` files were restored into the
        # scratch copy BEFORE the harvest. The builder asserts all six by name;
        # a missed restore reds there rather than shipping a thinner fixture.
        #
        # WHY IT EXISTS, AND IT IS A DEBT H39 AND H40 BOTH NAME. Every
        # `ROUTE_CONNECTION_WINDOWS` node in the committed corpus before this
        # one is INITIATOR-branch (`transferTargetPid` equals the carrying
        # recording's `vesselPersistentId`), because `bdock-recorded` and
        # `depot-route-recorded` both dock Kerbal X descendants that share ONE
        # BAKED `persistentId`. That is why
        # `RouteProof_ActiveAsTargetDockWindow_HasEndpointProof` and
        # `RouteProof_CrossTreeCommittedPartner_HasEndpointProof` appear in both
        # lanes' MEASURED_SKIPPED rosters as "a HARVEST requirement: a recorded
        # dock between craft with DIFFERENT baked pids". This is that harvest -
        # two rovers, pids 313889796 and 2123618197 - so the window is
        # TARGET-branch and both cells find a subject.
        #
        # THE ROUTE WINDOW - the one thing this fixture exists for, and the one
        # thing THIS MAP DOES NOT PIN, because `saveparse.py` has no
        # route-window facet (nor a `routes` one). It is pinned BUILDER-side in
        # `build_rover_route_recorded.py::verify_route_windows`, wired into the
        # suite by `RoverRouteRecordedFixtureDriftTests`:
        #   carrier              f2fb77ea... (tree 73e50f1e "B", treeOrder 1),
        #                        vesselPersistentId 313889796
        #   windowId             dock-513.539999999823-target-2123618197
        #   dockUT / undockUT    513.539999999823 / 594.27999999974952
        #   transferTargetPid    2123618197 -> carried by 3582d724... in the
        #                        OTHER tree, which is the cross-tree conjunct
        #   transferKind         DockingPort
        #   endpointSituation    1 (LANDED) - THE SUITE'S FIRST SURFACE ROUTE
        #                        ENDPOINT; both other route fixtures are orbital
        #   ENDPOINT_AT_DOCK     Kerbin, lat 0.0055209707591019428,
        #                        lon -74.726196706906393, alt 65.978650289936922,
        #                        isSurface True
        #   measured transfer    LiquidFuel 97.6 (transport 200 -> 102.4,
        #                        endpoint 200 -> 297.6) plus
        #                        DeployedCentralStation x1 / evaChute x1 /
        #                        evaScienceKit x1
        #
        # THERE IS NO `ROUTES` NODE, AND THAT IS THE POINT - the mirror image of
        # `depot-route-recorded`, so the two are not interchangeable. The
        # operator created the route AFTER this save was written, which is
        # exactly what gives RVR-2's `RouteCommand action=create` something to
        # do. What the save DOES carry is `PROMPTED_ROUTE_CANDIDATES { treeId =
        # 73e50f1e... }`, Parsek's own record that it found the transport tree
        # route-eligible. There is no `ROUTE_ORIGIN_PROOF` node either: both
        # trees launch from the Runway and the producer skips proof for a KSC
        # site by design.
        #
        # NOTHING IS SEALED BECAUSE EVERYTHING ALREADY IS. No RECORDING node
        # carries a `mergeState` key, which is how the codec spells the default
        # `MergeState.Immutable`, so `RouteCandidateFinder.IsTreeFullySealed` is
        # already true for BOTH trees and RVR-2's `SealSlot tree=...` is expected
        # to answer `alreadySealed=True remaining=0`. The builder pins that
        # absence; without the pin the no-op guard would be untestable.
        #
        # THE ACTIVE VESSEL WAS RE-POINTED, the first of the two edits to the
        # save body (the second is the endpoint inventory repair below). The
        # source's `activeVessel = 10` is `rover fuel 0`, PRELAUNCH on the
        # Runway; the builder re-points to index 7 = `B` (pid 313889796, Rover,
        # LANDED), the transport rover and route origin, re-resolving the index
        # by name + pid. A PRELAUNCH-focused boot is the fresh-rollout shape
        # `SceneEntryVesselScope.SceneEntryFreshRolloutVesselPid` has a fast path for,
        # which is not a posture a committed-tree lane should open in. Neither
        # RVR-1 cell reads `FlightGlobals.ActiveVessel` (both walk
        # `CommittedTrees`), so the choice is free for them.
        #
        # THE ENDPOINT INVENTORY WAS REPAIRED (2026-09-01, after RVR-2 flight 1),
        # the second edit to the save body and the only one NO NUMBER IN THIS MAP
        # MOVES FOR: it lives inside a FLIGHTSTATE VESSEL node, so trees,
        # recordings, terminal states, branch points, sidecars, schema generation
        # and pointCount are all unchanged, and the pin lives builder-side in
        # `verify_endpoint_inventory` instead. What moved: two `STOREDPART` nodes
        # a ROUTE DELIVERY had placed into `rover fuel 0` were stripped. The
        # operator hand-created route `fd6ee2ff` over these same trees and drove
        # one Send Once at UT 750.06 BEFORE the save was written, and its own log
        # lines name the two slots verbatim (`part7/mod1/slot1` evaChute,
        # `part7/mod1/slot2` evaScienceKit) - so the harvested endpoint was the
        # physical state PLUS one already-run delivery, with no free slot left.
        # RVR-2 flight 1 measured the consequence exactly: the whole driven chain
        # executed and cycle 0 answered `BLOCKED kind=DestinationFull
        # reason=stored-part:evaScienceKit` instead of delivering. The second
        # container (`part8/mod1`) is untouched and is pinned as such. The
        # LiquidFuel is deliberately NOT reverted (297.6 is post-delivery too);
        # keeping it is what makes RVR-2's chain (full, the 4.8 left, held)
        # reachable in THREE driven runs, and the builder header records the
        # asymmetry as a decision rather than an oversight.
        #
        # NO `.prec` IS REPAIRED, and that is a MEASUREMENT. The analyzer Forbid
        # gate was run on the harvested bytes BEFORE anything else and read
        # `FAIL=0 WARN=0 INFO=0 STALE=0 BASELINED=0 RED=0` - clean on the first
        # pass, unlike `depot-route-recorded`, which needed a two-section INV2
        # containment dedupe.
        #
        # OTHER MEASURED BYTES:
        #   save clock (FLIGHTSTATE UT)  979.47999999939918, Mode SANDBOX,
        #     11 VESSEL nodes of which 3 are real (`B` 313889796 Rover LANDED,
        #     `A` 2875537755 Rover LANDED, `rover fuel 0` 2123618197 Probe
        #     PRELAUNCH) and 8 are stock asteroids kept verbatim.
        #   THE PID COLLISION IS REAL AND IS LOAD-BEARING: `rover fuel 0` carries
        #     the SAME baked persistentId 2123618197 as the recorded destination
        #     rover in tree 6a2d7247, with conclusively different `pid` guids
        #     (836ca8fa... live vs 0c322ddb... recorded) - the craft-baked-pid
        #     trap, here as a fixture property. `RouteEndpointResolver` resolves
        #     by `FlightGlobals.FindVessel(pid)` with no guid gate and no loaded
        #     gate, so a driven route's STOP resolves to `rover fuel 0`, ~568 m
        #     from the focus (inside stock's landed LOAD distance, outside its
        #     350 m PACK distance; the earlier `5.4 km` reading was wrong, see
        #     `build_rover_route_recorded.py`) and therefore LOADED but PACKED -
        #     `path=loaded` since 2026-09-27 (live parts; the old proto-snapshot
        #     write for a loaded vessel was discarded by the next BackupVessel).
        #   `terminalStates` SUMS TO 4, NOT 5: the dock member f2fb77ea carries
        #     no `terminalState` (it is a mid-tree merged child).
        #   `branchPoints` is the suite's second `Dock`/`Undock` pair and carries
        #     NO `JointBreak` and no `Launch` - two rovers, one dock, one undock,
        #     nothing shed.
        #   `minAuthoritativeSidecars` is 19 = 5 x .prec + 5 x .pann +
        #     4 x _vessel.craft + 5 x _ghost.craft; `cf8d06fc` carries no
        #     `_vessel.craft`.
        #   pointCount total 426 over the 5 recordings (largest 116, smallest 32).
        #
        # WHAT THE FIXTURE DOES NOT CARRY: `Parsek/Saves` (three `parsek_rw_*`
        # plus a `parsek_career_start`, pruned by the harvest with the one
        # `rewindSave` hint that referenced them cleared), `Ships/` (the
        # collected save carried none, and this is a RECORDED subject that
        # launches nothing), and the two `.craft.txt` snapshot mirrors.
        # THE INTER-BODY SUPPLY-ROUTE HOST, and the only save in the corpus
        # whose route runs between two bodies (roadmap gap G10): V26T, IR-5 and
        # GUI-3 stage it. The same-body host is `depot-route-recorded` (V18T).
        #
        # PROVENANCE. The operator's own hand-played SANDBOX campaign
        # `Kerbal Space Program/saves/orbital supply route`, harvested READ-ONLY
        # from a scratch COPY on 2026-09-02 via
        # `harvest_bdock_station.py --keep-parsek --expect-situation ORBITING`,
        # then finished by `harness/tools/build_interbody_route_recorded.py`
        # (drops the `Ships/` the harvester keeps, restores the 618-byte AddOns
        # donor from `depot-route-recorded`). The harvest pruned `Parsek/Saves`,
        # cleared four dangling `rewindSave` hints and dropped 86 ORPHAN sidecars
        # (306 -> 220 files). The operator's save was never written to. Two
        # siblings were inspected and rejected in the same pass: `orbital supply
        # route CLEAN` carries ZERO ROUTE nodes, and `orbital supply route
        # DELIVERY test` carries one `Route: Kerbin -> Kerbin` at
        # completedCycles = 1 (a SameBody duplicate of V18T's subject).
        #
        # WHY IT IS THE SUBJECT, read off the bytes against the roadmap's own
        # 8-step specification: a Duna-orbit depot placed first (`Depot Station
        # Duna I`, two Duna-start recordings), a KSC-pad transport (`Duna Supply
        # 1`, isKscOrigin = True), a positive DELIVERY_MANIFEST (LiquidFuel
        # 257.83 / Oxidizer 315.13), a dock/undock PAIR at
        # dockUT = 72353218.8197432 / undockUT = 72353267.2397331 with
        # transferKind = DockingPort, a SEALED tree (zero `mergeState` lines in
        # the whole save, and the codec writes that key only when the state is
        # not Immutable), status Active at completedCycles = 0, and nothing
        # deleted afterwards (45 recordings, 23 Destroyed terminals = the ascent
        # debris still present). The route's scope inputs are ORIGIN bodyName
        # Kerbin against STOP ENDPOINT bodyName Duna.
        #
        # TWO ROUTES, DELIBERATELY. The save also carries `Route: KSC -> Mun`,
        # Paused, origin Kerbin / stop Mun - a SECOND inter-body route under the
        # endpoint scope rule. That is why `count` is 2 and `statuses` reads
        # {Active: 1, Paused: 1}: cutting it would have meant hand-editing the
        # operator's ParsekScenario, a worse trade than a richer census. A lane
        # over this host must expect two committed routes.
        #
        # BOTH routes carry `dispatchWindowPeriod = 0`, which is the whole point:
        # under the retired period-as-scope-flag contract both classified
        # MalformedMixedBodies and drew no line at all
        # (todo ROUTE-INTERBODY-SCOPE-NEVER-REACHABLE, fixed 2026-09-02). The
        # line stays on the wire by design - the fix moved the authority, not the
        # schema - and `test_build_interbody_route_recorded` pins that it is
        # still there.
        #
        # REPAIRED AT BUILD TIME, the `duna-one-recorded` / `depot-route-recorded`
        # precedent, and the reading is the argument. The 2026-09-02 B32 / V26M /
        # V26T runs all classified `PARSEK-FAIL(analyzer)` on
        # `INV2-NO-DOUBLE-COVER`; the fixture read `FAIL=3 WARN=1 RED=1` under the
        # Forbid gate. `build_interbody_route_recorded.py` now runs the SHARED
        # containment dedupe (imported from `build_duna_one_recorded`, third
        # consumer, no copy) over FOUR recordings and drops TWELVE sections -
        # seven 65-byte frame-less shells and three 170-byte re-clips of a conic
        # the kept envelope already carries, plus an exact-span duplicate pair.
        # The predicate is CONTAINMENT, so the coverage union cannot move, and
        # `repair_prec` refuses to write if it does or if a PARTIAL overlap would
        # be left. Reading after: `FAIL=0 WARN=1 INFO=0 STALE=0 BASELINED=0
        # RED=0`. NONE of the counts pinned below moved - the drops are sidecar
        # TrackSections, not recordings, files or `.sfs` structure - which is why
        # this block is a provenance note rather than a re-derivation.
        #
        # A BASELINE WAS NOT AN OPTION and the reason is structural: `run.py`
        # hard-codes `-FreshSaveGate` on every produced-save analyzer run, which
        # sets `PARSEK_ANALYZER_BASELINE_MODE=forbid`, and in Forbid the PRESENCE
        # of `analysis/baseline.cfg` is itself a `BASELINE-FORBIDDEN` FAIL. The
        # producer defect behind the residue is filed as
        # INTERBODY-SAVE-CARRIES-INV2-DOUBLE-COVER; it is not repaired away.
        #
        # `recordingIds` is the four [root..undock] MEMBERS of the inter-body
        # route rather than all 45: those are the ones the route resolves and a
        # route-line build walks, so a sidecar loss THERE is the loss that breaks
        # the lane. Their bodies are the scope inputs seen from the member side:
        # Kerbin, <transfer - no startBodyName>, Duna, Duna.
        "interbody-route-recorded": {
            "trees": 4, "committedTrees": 4, "recordings": 45,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 23, "Docked": 4, "Orbiting": 11,
                               "SubOrbital": 2},
            "branchPoints": {"Dock": 2, "JointBreak": 20, "Launch": 2,
                             "Undock": 2, "VesselSwitchContinuation": 1},
            "minAuthoritativeSidecars": 175,
            "recordingIds": ["d23e453bc982482b850ce717ba83bffd",
                             "5ca48c99fa55435e8cf8547a6ef27a39",
                             "3700f40e66c84ff79ce5197b362cf937",
                             "caa6190c37f74e928bfcdc8652ef3910"],
            "schemaGeneration": 4,
            "routes": {
                "count": 2, "dormant": 0, "stops": 2, "sourceRefs": 8,
                "completedCycles": 0, "skippedCycles": 0,
                "codecRejects": 0, "unparsed": 0, "unknownStatuses": 0,
                "unknownConnectionKinds": 0,
                "statuses": {"Active": 1, "Paused": 1},
                "connectionKinds": {"DockingPort": 2},
                "originBodies": {"Kerbin": 2},
                "destinationBodies": {"Duna": 1, "Mun": 1},
                "holdKinds": {},
                "ids": ["8f644e71b1164df3bb735330127d2ee7",
                        "71a983a16dc04d78bc2a2b90f1d184b0"],
                "destinationVesselPids": ["4277041026", "1413036399"],
                "dismissedCandidates": 2, "promptedCandidates": 0,
            },
        },
        # DSL-1's and DSI-1's host: interbody-route-recorded's `Duna Supply 1` tree alone,
        # at the UT of its undock from the Duna station (tools/build_duna_depot_undocked.py,
        # gated by lib/test_duna_depot_undocked.py).
        "duna-depot-undocked": {
            "trees": 1, "committedTrees": 1, "recordings": 13,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 6, "Docked": 2, "Orbiting": 3},
            "branchPoints": {"Dock": 1, "JointBreak": 5, "Launch": 1, "Undock": 1},
            "minAuthoritativeSidecars": 50,
            "recordingIds": ["d23e453bc982482b850ce717ba83bffd",
                             "caa6190c37f74e928bfcdc8652ef3910",
                             "1331a21bddfb49418be6ebec99dabf98"],
            "schemaGeneration": 4,
        },
        # DSS-1's host: duna-depot-undocked with a second station on the ship's free port
        # (tools/build_second_station.py, gated by lib/test_second_station.py).
        "duna-second-station": {
            "trees": 1, "committedTrees": 1, "recordings": 13,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 6, "Docked": 2, "Orbiting": 3},
            "branchPoints": {"Dock": 1, "JointBreak": 5, "Launch": 1, "Undock": 1},
            "minAuthoritativeSidecars": 50,
            "recordingIds": ["d23e453bc982482b850ce717ba83bffd",
                             "caa6190c37f74e928bfcdc8652ef3910",
                             "1331a21bddfb49418be6ebec99dabf98"],
            "schemaGeneration": 4,
        },
        # --- KERBIN'S GROUND TO TWO DUNA STATIONS, ONE TREE --------------
        # PROVENANCE: duna-two-stations-recorded <- DSS-1-second-duna-station-dock-record, run
        # 2026-12-24_0416, --keep-parsek. duna-second-station's 13 recordings plus four: the ship
        # taken up again (93f19261, 188 s after its last recording ended), the pair docked at
        # Duna Station II (acf1f6b7), and the ship and the station after the undock. No route.
        "duna-two-stations-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 17,
            "supersedes": 0, "tombstones": 0, "rewind_points": 1,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 6, "Docked": 3, "Orbiting": 5},
            "branchPoints": {"Dock": 2, "JointBreak": 5, "Launch": 1, "Undock": 2,
                             "VesselSwitchContinuation": 1},
            "minAuthoritativeSidecars": 65,
            "recordingIds": ["d23e453bc982482b850ce717ba83bffd",
                             "caa6190c37f74e928bfcdc8652ef3910",
                             "1331a21bddfb49418be6ebec99dabf98",
                             "93f19261-3488-4752-aad5-40280a29be74",
                             "acf1f6b703574877b9f2789b5f9cdd57",
                             "2e0abdee916b420695edbb1a8671d885",
                             "33986f2b80f941b2927af5d86db3abfe"],
            "schemaGeneration": 4,
        },
        # PROVENANCE: duna-station-landing-recorded <- DSL-1-duna-station-landing-record, run
        # 2026-12-24_0827. The committed tree plus its in-flight copy, as DSI-1's save.
        "duna-station-landing-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 17,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 6, "Docked": 2, "Landed": 1, "Orbiting": 3},
            "branchPoints": {"Dock": 1, "JointBreak": 5, "Launch": 1, "Undock": 1,
                             "VesselSwitchContinuation": 1},
            "minAuthoritativeSidecars": 65,
            "recordingIds": ["d23e453bc982482b850ce717ba83bffd",
                             "caa6190c37f74e928bfcdc8652ef3910",
                             "1331a21bddfb49418be6ebec99dabf98",
                             "6ab6ebb2-4bbc-4bb3-b7bd-920be3e69af3",
                             "68bd8c6386184823966de19ef7e415e7",
                             "b6e30ff8b2b546369dd60ed0c86882ca",
                             "8682f408b90a4f7a872ec7a004049301"],
            "routes": dict(NO_ROUTES_FACET, promptedCandidates=1),
            "schemaGeneration": 4,
        },
        # PROVENANCE: duna-station-ike-recorded <- DSI-1-duna-station-ike-orbit-record, run
        # 2026-12-24_0623 attempt 2. The committed tree plus its in-flight copy (the save was
        # written while the ship was still being recorded), which counts as one tree.
        "duna-station-ike-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 18,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 6, "Docked": 2, "Orbiting": 5},
            "branchPoints": {"Dock": 1, "JointBreak": 6, "Launch": 1, "Undock": 1,
                             "VesselSwitchContinuation": 1},
            "minAuthoritativeSidecars": 69,
            "recordingIds": ["d23e453bc982482b850ce717ba83bffd",
                             "caa6190c37f74e928bfcdc8652ef3910",
                             "1331a21bddfb49418be6ebec99dabf98",
                             "ebc853b1-5892-4f63-b6ae-6591b36af26c",
                             "46761e7ad82148e5a47cd1288e508fd1",
                             "a74a99c908744cc9aaef3b7933cfbc2c",
                             "e20bd4f72c2743118d5508dbc2061140"],
            "routes": dict(NO_ROUTES_FACET, promptedCandidates=1),
            "schemaGeneration": 4,
        },
        # PROVENANCE: ike-station-recorded <- DSI-2-ike-station-dock-record, run 2026-12-24_1129
        # attempt 1: the flight above goes on, docks with a station round Ike and leaves it.
        "ike-station-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 22,
            "supersedes": 0, "tombstones": 0, "rewind_points": 1,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 6, "Docked": 3, "Orbiting": 7},
            "branchPoints": {"Dock": 2, "JointBreak": 6, "Launch": 1, "Undock": 2,
                             "VesselSwitchContinuation": 1},
            "minAuthoritativeSidecars": 60,
            "recordingIds": ["d23e453bc982482b850ce717ba83bffd",
                             "e20bd4f72c2743118d5508dbc2061140",
                             "d2b057503c054cbdaafbff96d0d3dce2",
                             "356bdcceba0b4fabb02298ef6f9326ba",
                             "5122a1f90ee64228896c72b06b7e38ac",
                             "4b0c4fb172294818b6ef79ba71887f38"],
            "routes": dict(NO_ROUTES_FACET, promptedCandidates=1),
            "schemaGeneration": 4,
        },
        # DSI-2's host: the save above with an Ike station on the ship's free port
        # (tools/build_second_station.py, gated by lib/test_second_station.py).
        "ike-first-station": {
            "trees": 1, "committedTrees": 1, "recordings": 18,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 6, "Docked": 2, "Orbiting": 5},
            "branchPoints": {"Dock": 1, "JointBreak": 6, "Launch": 1, "Undock": 1,
                             "VesselSwitchContinuation": 1},
            "minAuthoritativeSidecars": 69,
            "recordingIds": ["d23e453bc982482b850ce717ba83bffd",
                             "caa6190c37f74e928bfcdc8652ef3910",
                             "e20bd4f72c2743118d5508dbc2061140"],
            "routes": dict(NO_ROUTES_FACET, promptedCandidates=1),
            "schemaGeneration": 4,
        },
        # MDK-1's host: MDK-0's harvest with the first Minmus station on the ship's free port
        # (tools/build_second_station.py, gated by lib/test_second_station.py). The second tree
        # node is the copy the ship was still recording into.
        "minmus-first-station": {
            "trees": 1, "committedTrees": 1, "recordings": 12,
            "supersedes": 0, "tombstones": 0, "rewind_points": 1,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 6, "Orbiting": 2},
            "branchPoints": {"JointBreak": 5},
            "minAuthoritativeSidecars": 40,
            "recordingIds": ["bc57d9b49c9d4f88b03541459637ec36",
                             "c7cc3bd6a8474adf85223b14858bae0e",
                             "2188178f190144c88408815019d31e8e"],
            "schemaGeneration": 4,
        },
        "rover-route-recorded": {
            "trees": 2, "committedTrees": 2, "recordings": 5,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 3, "Docked": 1},
            "branchPoints": {"Dock": 1, "Undock": 1},
            "minAuthoritativeSidecars": 19,
            "recordingIds": ["0996f1ba7c7b4d3a8d95cf8be77fbe6d",
                             "3582d724892245c8939f6a354baff278",
                             "4370a799d00644f68d9b4a2ca9f72d0c",
                             "cf8d06fc7bf74e1a82bc70fc79290847",
                             "f2fb77ea5af34870bc08f5a0e9f0d78f"],
            "schemaGeneration": 4,
            # NO ROUTE, and that ABSENCE is the fixture's contract: it is the
            # route CANDIDATE host, so `RouteCommand action=create` has
            # something to do. `promptedCandidates` 1 is Parsek's own record
            # that it found the dock-merged tree route-ELIGIBLE - the closest
            # the bytes come to RVR-2's create precondition, and the surface
            # `build_rover_route_recorded.py::verify_save` now asserts through
            # this same parser.
            "routes": {
                "count": 0, "dormant": 0, "stops": 0, "sourceRefs": 0,
                "completedCycles": 0, "skippedCycles": 0,
                "codecRejects": 0, "unparsed": 0, "unknownStatuses": 0,
                "unknownConnectionKinds": 0,
                "statuses": {}, "connectionKinds": {},
                "originBodies": {}, "destinationBodies": {}, "holdKinds": {},
                "ids": [], "destinationVesselPids": [],
                "dismissedCandidates": 0, "promptedCandidates": 1,
            },
        },
        # --- THE UNTYPED-DEPOT RELAY HOST (RVR-5 / RVR-6) ----------------
        # PROVENANCE: the operator's own hand-flown SANDBOX save
        # `logistics-rover-B`, flown 2026-09-02 and collected into the umbrella
        # `logs/2026-09-02_2041/`. Harvested from a scratch COPY with
        # `--keep-parsek --expect-situation ORBITING` and finished by
        # `harness/tools/build_rover_relay_recorded.py`. The
        # `duna-one-recorded` / `depot-route-recorded` / `rover-route-recorded`
        # provenance class.
        #
        # WHAT IT IS: three identical 16-part rovers A, B and C on the KSC
        # shore, all LANDED, each with ONE ModuleCommand and ONE dockingPort2
        # and no grapple. C drove to B, docked at UT 218.22, loaded +200
        # LiquidFuel (B 200 -> 0), undocked at UT 276.00, drove ~780 m to A,
        # docked at UT 340.12, unloaded 126.8 LiquidFuel (A 200 -> 326.8),
        # undocked at UT 402.50 and drove away. Saved at UT 443.64 with C's
        # recording stopped.
        #
        # WHY IT EXISTS, AND WHY IT IS NOT INTERCHANGEABLE WITH
        # `rover-route-recorded`: it is the first committed save that carries a
        # COMPLETE, BALANCED two-hop relay and STILL produces no route. That is
        # what `routes` reads below - EVERY count zero, including
        # `promptedCandidates`, where the sibling carries 1. Two INDEPENDENT
        # fail-closed reasons, both measured on the source flight's KSP.log:
        #   (1) NO ORIGIN PROOF - `RouteOriginProof skipped: no depot half ...
        #       seams=2 candidates=0 ... (neither docked half is typed Base or
        #       Station ...)`, once per dock (log lines 20911 / 24463). All
        #       three rovers are `vesselType = Rover`. The standing todo entry
        #       ROUTE-ORIGIN-PROOF-REQUIRES-A-PLAYER-TYPED-DEPOT; these are the
        #       first committed bytes that hold its output. NOTE this is a
        #       DIFFERENT zero from the sibling's, whose producer skips because
        #       both trees start at a KSC site.
        #   (2) `RouteAnalysisStatus.MixedPickupDelivery` - an UNWITNESSED
        #       INVENTORY GAIN, measured over the relay tree in exactly this
        #       shape (log line 28049: `mixedPickup=1`), AND AN OPEN PRODUCT
        #       DEFECT rather than a designed refusal. While docked at hop 1 the
        #       player moved the SAME `DeployedCentralStation` from B to C and it
        #       RE-HASHED in transit: stock's `StoreCargoPartAtSlot(Part, int)`
        #       rebuilds a live `ProtoPartSnapshot`, so
        #       `ModuleGroundExpControl.OnSave` adds a runtime-computed `canComm`
        #       value the craft-authored `STOREDPART` never had, and
        #       `ComputeInventoryPayloadIdentityHash` hashes module values by
        #       design. So the arriving item's identityHash (5bcde9ad...) is not
        #       the one the endpoint gave up (5072997a...) and
        #       `HasUnwitnessedInventoryGain` fails the window closed. Filed as
        #       LOGISTICS-INVENTORY-IDENTITY-HASH-BREAKS-ON-A-LIVE-CARGO-MOVE
        #       (OPEN). The `evaChute` and `evaScienceKit` moved in the same
        #       window closed cleanly - their modules write nothing computed.
        #       THESE BYTES ARE THAT DEFECT'S ONLY COMMITTED SUBJECT, so a
        #       re-harvest that moved no inventory would retire it;
        #       `RoverRelayRecordedFixtureDriftTests` pins the gain/loss walk so
        #       that reds in `harness/lib`. CORRECTED 2026-09-03: this used to add
        #       "and RVR-5 is its regression instrument", which is no longer true.
        #       The defect is FIXED (PR #1620, cargo matched BY KIND) and RVR-5 is
        #       now the ADMISSION lane over these bytes - LIVE-PROVEN
        #       `2026-09-02_2244`, PASS attempt 1, one route with `stops=2`. The
        #       two hashes below are kept as the only committed record of the
        #       re-hash, and they are now inert.
        #
        # OTHER MEASURED BYTES:
        #   save clock (FLIGHTSTATE UT) 443.63999999988647, Mode SANDBOX,
        #     6 VESSEL nodes of which 3 are real (`rover C` 1461186781 Rover
        #     LANDED - the active vessel after the builder's re-point - plus
        #     `rover B` 35783242 and `rover A` 1625259141, all LANDED Rovers of
        #     16 parts) and 3 are stock asteroids kept verbatim.
        #   THE ACTIVE VESSEL IS A BUILDER EDIT. The source was saved from the
        #     SPACE CENTER, so KSP left `activeVessel = 0` pointing at
        #     `Ast. UYX-230`; that save BOOTS (IsLoadedGameFocusable accepts it)
        #     straight into solar orbit with every rover unloaded. Step 1 of the
        #     builder re-points to index 1.
        #   THE PID SPLIT ACROSS THE UNDOCKS is the craft-baked-pid trap in the
        #     OTHER direction from the sibling's: the two route windows name
        #     target pids 2123618197 and 831319732 (the ORIGIN recordings'), but
        #     the LIVE rovers B and A carry 35783242 and 1625259141 because
        #     `Part.Undock` re-pids the separated half.
        #     CORRECTED 2026-09-03: this used to conclude that
        #     `RouteEndpointResolver.TryResolveEndpoint` "would find no live
        #     endpoint at all", and named that a third reason the fixture cannot
        #     host a delivery. STRUCK. The resolver walks RootPart -> Pid ->
        #     SurfaceProximity, and the proximity step is bounded by
        #     `SurfaceProximityRadiusMeters = 500` against the window's own
        #     recorded `ENDPOINT_AT_DOCK` - which these landed rovers are within
        #     metres of. Only the PID step misses.
        #   TWO route windows, BOTH TARGET-branch, each with its target pid
        #     carried by a recording in a DIFFERENT committed tree. The sibling
        #     holds that property once; this fixture holds it twice, which is
        #     why RVR-6 pins the two `RouteProof_*` cell tokens.
        #   `terminalStates` SUMS TO 7, NOT 9: the two dock members e175776c and
        #     e6cb44a7 carry no `terminalState` (they are mid-tree merged
        #     children).
        #   `branchPoints` is the suite's first Dock 2 / Undock 2 ALTERNATION -
        #     two hops rather than one supply run - and carries no `JointBreak`
        #     and no `Launch`.
        #   `minAuthoritativeSidecars` is 35 = 9 x .prec + 9 x .pann +
        #     8 x _vessel.craft + 9 x _ghost.craft; `31e843024f` carries no
        #     `_vessel.craft`.
        #   pointCount total 811 over the 9 recordings (largest 153, smallest
        #     26).
        #   The three rovers sit 336 m (A-C), 783 m (A-B) and 983 m (B-C) apart:
        #     far outside the ~200 m dock range, well inside physics range.
        #
        # WHAT THE FIXTURE DOES NOT CARRY: `Parsek/Saves` (FIVE `parsek_rw_*`
        # plus a `parsek_career_start`, pruned by the harvest with BOTH
        # `rewindSave` hints cleared - both payloads existed in the source, so
        # the prune is what would have made the hints dangle), `Ships/` (the
        # collected save carried none, and this is a
        # RECORDED subject that launches nothing), and the two `.craft.txt`
        # snapshot mirrors.
        "rover-relay-recorded": {
            "trees": 3, "committedTrees": 3, "recordings": 9,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 5, "Docked": 2},
            "branchPoints": {"Dock": 2, "Undock": 2},
            "minAuthoritativeSidecars": 35,
            "recordingIds": ["073a1ed6fdbc411da694dfcc59bdbc9f",
                             "0f391265a0b2453ea94fccd5daa1febb",
                             "31e843024f3347dfafc030f8d64796be",
                             "49eaec92876041efa53deb1f5e5c96f4",
                             "5f76d136e3dc4316bff71f4cfb0688a4",
                             "9511fa11878e413d9e4ea1861afae034",
                             "e175776c7c614e0a893a15f5bf84ff2c",
                             "e6cb44a7243d4377a5c6051c91636c0b",
                             "ff014f588ed640aaa8e48fbabc8a1c38"],
            "schemaGeneration": 4,
            # EVERY COUNT ZERO, INCLUDING `promptedCandidates`, AND THAT IS
            # WHAT GIVES RVR-5's CREATE SOMETHING TO DO. These are the STAGED
            # bytes: the sibling carries `promptedCandidates` 1 (Parsek's own
            # record that it found the tree route-ELIGIBLE), where the DLL that
            # wrote these never offered the tree at all - the measured
            # `DeriveCandidates: ... candidates=0` from the other side. A prompted
            # row appearing after a re-harvest would contradict the fixture's own
            # evidence; a `ROUTES` node would make the create answer
            # `candidate-already-promoted`; a dismissed row would make it answer
            # `candidate-dismissed` while every other facet still read correct.
            # Both are asserted by
            # `build_rover_relay_recorded.py::verify_no_route_state` as well.
            # NOT TO BE CONFUSED WITH THE PRODUCED SAVE: RVR-5 flew green
            # (`2026-09-02_2244`) and its produced save reads `routes count=1
            # statuses={Paused:1} stops=2`, which is that lane's
            # `[expectations.routes]` block, not this one.
            "routes": {
                "count": 0, "dormant": 0, "stops": 0, "sourceRefs": 0,
                "completedCycles": 0, "skippedCycles": 0,
                "codecRejects": 0, "unparsed": 0, "unknownStatuses": 0,
                "unknownConnectionKinds": 0,
                "statuses": {}, "connectionKinds": {},
                "originBodies": {}, "destinationBodies": {}, "holdKinds": {},
                "ids": [], "destinationVesselPids": [],
                "dismissedCandidates": 0, "promptedCandidates": 0,
            },
        },
        # --- THE WRONG-PROOF RELAY HOST (RVR-7) --------------------------
        # PROVENANCE: the operator's SECOND hand-flown relay, the SANDBOX save
        # `logistics-rover-c`, flown 2026-09-02 and collected into the umbrella
        # `logs/2026-09-03_0026_rover-c/`. Harvested from a scratch COPY with
        # `--keep-parsek --expect-situation ORBITING` (never `--force`) and
        # finished by `harness/tools/build_rover_relay_c_recorded.py`. Same
        # provenance class as `rover-relay-recorded`.
        #
        # WHAT IT IS: three identical 16-part rovers named A, B and C on the KSC
        # shore, all LANDED, each with one `probeStackSmall`, two
        # `ConformalStorageUnit` containers of three slots and one `dockingPort2`.
        # C drove to B, docked at UT 155.82, loaded +154.4 LiquidFuel
        # (B 200 -> 45.6) plus three stored items, undocked at UT 212.54, drove to
        # A, docked at UT 274.18, unloaded 200 LiquidFuel (A 200 -> 400) plus four
        # items, undocked at UT 335.32 and drove off. Saved at UT 410.40 from the
        # SPACE CENTER.
        #
        # WHY IT EXISTS ALONGSIDE `rover-relay-recorded`, WHICH IT OTHERWISE
        # RESEMBLES: it is the only committed save in the corpus that carries
        # PERSISTED `ROUTE_ORIGIN_PROOF` NODES, and BOTH NAME THE WRONG ORIGIN.
        # Written by the 2026-09-02 undock binder (PR #1618) before the analysis
        # learned to derive the origin from the PICKUP WINDOW, and quoted verbatim
        # in the builder header from the source flight's own KSP.log:
        #   hop 1 (the PICKUP at B) bound `originName='C' originPid=612987736` -
        #     the TRANSPORT ITSELF - and put B's root part in the transport slot,
        #     the two halves exactly inverted;
        #   hop 2 (a pure DELIVERY, with no source at all) bound
        #     `originName='A' originPid=4280917262` - the DESTINATION.
        # Both record `pickup=Carried pickupValidated=0`. Every other route fixture
        # carries ZERO proof nodes, so these bytes are the ONLY subject on which an
        # analysis can be shown to IGNORE a bound proof. `saveparse.py` has no
        # origin-proof facet, so the two nodes are pinned builder-side by
        # `verify_wrong_origin_proofs` and wired in by
        # `RoverRelayCRecordedFixtureDriftTests`.
        #
        # OTHER MEASURED BYTES:
        #   save clock (FLIGHTSTATE UT) 410.3999999999167, Mode SANDBOX, 9 VESSEL
        #     nodes of which 3 are real (`C` 612987736 Probe LANDED - the active
        #     vessel after the builder's re-point - plus `B` 90564594 Rover and `A`
        #     4280917262 Probe, all LANDED, all 16 parts) and 6 are stock asteroids
        #     kept verbatim.
        #   THE ACTIVE VESSEL IS A BUILDER EDIT. The source was saved from the
        #     SPACE CENTER, so KSP left `activeVessel = 0` pointing at
        #     `Ast. RQL-681`; that save BOOTS (IsLoadedGameFocusable accepts it)
        #     straight into solar orbit with every rover unloaded. Step 1 of the
        #     builder re-points to index 5.
        #   THE HOP-1 IDENTITY SWAP. KSP resolved the hop-1 merged vessel to B's
        #     identity, so the dock member `39ac117a` carries B's pid AND B's
        #     `recordedVesselGuid`. Consequences: window 0 is INITIATOR-branch
        #     where BOTH of the sibling's windows are TARGET-branch (only window 1
        #     is TARGET-branch here), the origin binder inverted the halves at hop
        #     1, and the relay tree's ROOT `8604fbc7` carries no `_vessel.craft` -
        #     the same dock-merge-parent shape as the sibling's `31e84302`, but
        #     invisible to the guid correlator in `CommittedFixtureMirrorTests`,
        #     which grew a third exemption for it.
        #   THE PID SPLIT ACROSS THE UNDOCKS. Window 1 names target pid 2123618197
        #     (rover A as its own launch recorded it) while the LIVE A carries
        #     4280917262. Unlike the sibling that does NOT strand the endpoint:
        #     `RouteEndpointResolver` falls back to a great-circle proximity search
        #     bounded by `SurfaceProximityRadiusMeters = 500` and the live A sits
        #     ~9 m from the window's recorded `ENDPOINT_AT_DOCK`.
        #   THE FIXTURE IS STAGED AT START-OF-CYCLE, and this is a BUILDER EDIT to
        #     FLIGHTSTATE, not the harvested state. As harvested the endpoints were
        #     SPENT (B LiquidFuel 45.6 / 400 against its own window's 154.4 pickup
        #     manifest, A 400 / 400 with 6 of 6 inventory slots occupied), so B
        #     could not cover its pickup, nothing fitted at A and every driven cycle
        #     blocked emitting nothing. Builder step 3 restores each PHYSICAL
        #     endpoint to the state ITS OWN window recorded at ITS dock - B from
        #     window 0's `DOCK_ENDPOINT_*`, A from window 1's - so both now read
        #     LiquidFuel 200 / 400 with three of six slots occupied, with the
        #     STOREDPART bytes LIFTED VERBATIM from the window snapshots (inner
        #     `persistentId` included, which is how the placement is audited: rover
        #     A holds a station at slot 1 in BOTH containers and only the pid says
        #     which was the original). The transport C is UNTOUCHED at 154.4 / 400.
        #     Precedent: `build_rover_route_recorded.py` step 3, which strips the
        #     `STOREDPART` nodes a hand-driven Send Once had already delivered into
        #     ITS endpoint. NONE OF THE FACETS BELOW MOVES - the repair edits
        #     FLIGHTSTATE and every facet here reads ParsekScenario.
        #   `terminalStates` SUMS TO 7, NOT 10: the two dock members and the first
        #     segment of rover A's post-undock chain carry no `terminalState`.
        #   `branchPoints` is the same Dock 2 / Undock 2 ALTERNATION as the
        #     sibling's, and carries no `JointBreak` and no `Launch`.
        #   `minAuthoritativeSidecars` is 39 = 10 x .prec + 10 x .pann +
        #     9 x _vessel.craft + 10 x _ghost.craft.
        #   pointCount total 769 over the 10 recordings (largest 153, smallest 1).
        #   The three rovers sit 313 m (A-C), 731 m (A-B) and 1041 m (B-C) apart:
        #     far outside the ~200 m dock range, well inside physics range.
        #
        # WHAT THE FIXTURE DOES NOT CARRY: `Parsek/Saves` (FIVE `parsek_rw_*` plus
        # a `parsek_career_start`, pruned by the harvest with BOTH `rewindSave`
        # hints cleared), `Ships/` (the collected save carried none, and this is a
        # RECORDED subject that launches nothing), and the `.craft.txt` snapshot
        # mirrors.
        "rover-relay-c-recorded": {
            "trees": 3, "committedTrees": 3, "recordings": 10,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Landed": 5, "Docked": 2},
            "branchPoints": {"Dock": 2, "Undock": 2},
            "minAuthoritativeSidecars": 39,
            "recordingIds": ["2ce8804f5f5b4bfdb4e9483cf827c593",
                             "39ac117a8a8b4d61b1296983e7d538a8",
                             "4a31577192894f9ab7390db3f00bfc35",
                             "4a61a530e8784a2c9322f00d18ab422f",
                             "5c8476924adb4a1d8bf0215034b69e78",
                             "8604fbc77d54482eae83424b7e401954",
                             "9fed706a8b85498e9f20a06aa80c3464",
                             "a597f168e5d24e4f94f0803f80246832",
                             "b9df0ee00fd84831a0d9619b4e34fc97",
                             "ec4bf428ea0048adbeaede46aa2f6b49"],
            "schemaGeneration": 4,
            # EVERY ROUTE COUNT ZERO, exactly as the sibling. The DLL that wrote
            # these bytes is the one that bound the two wrong proofs and had not
            # yet learned to derive the origin from the pickup window, so it never
            # offered the relay tree as a candidate. A `promptedCandidates` row
            # appearing after a re-harvest would mean the save came from a
            # different build and the fixture is no longer the override's subject;
            # a `dismissedCandidates` row would make a create answer
            # `candidate-dismissed` while every other facet still read correct.
            # Both are asserted by
            # `build_rover_relay_c_recorded.py::verify_no_route_state` as well.
            # NOTE what this facet CANNOT see and what therefore lives
            # builder-side: the two `ROUTE_ORIGIN_PROOF` nodes themselves.
            "routes": {
                "count": 0, "dormant": 0, "stops": 0, "sourceRefs": 0,
                "completedCycles": 0, "skippedCycles": 0,
                "codecRejects": 0, "unparsed": 0, "unknownStatuses": 0,
                "unknownConnectionKinds": 0,
                "statuses": {}, "connectionKinds": {},
                "originBodies": {}, "destinationBodies": {}, "holdKinds": {},
                "ids": [], "destinationVesselPids": [],
                "dismissedCandidates": 0, "promptedCandidates": 0,
            },
        },
        # --- THE RE-FLY CONTINUATION SUBJECT, AND THE FIRST SUPERSEDE ROW ---
        # PROVENANCE: refly-a-recorded <- THE OPERATOR'S OWN MANUAL RE-FLY
        # SESSION on the DEV instance, 2026-09-08, snapshot
        # `logs/2026-09-08_2317_refly-a-manual` (save `re-fly-a`), DLL commit
        # `2effc9d49` (main at the time). Harvested `--save-dir <log copy>/saves/
        # re-fly-a --target-name refly-a-recorded --expect-situation PRELAUNCH
        # --keep-parsek` (the gate passed on '#autoLOC_501224' PRELAUNCH,
        # vessels=7), then finished by `harness/tools/build_refly_a_recorded.py`,
        # whose ONE build step is the 618-byte AddOns restore. NOTHING WAS
        # STRIPPED: the save already held exactly one tree, one MISSION and ten
        # recordings that all belong to it.
        #
        # WHAT MAKES IT A SUBJECT NOTHING ELSE IN THIS MAP IS. It is the only
        # committed fixture carrying a `RECORDING_SUPERSEDES` row (the probe's own
        # re-fly, `d096297d` -> `rec_d4b696...`), the only one carrying a
        # `SubOrbital` terminal, and the only one whose bytes hold a chain
        # HEAD/TIP pair produced by an OPTIMIZER PHASE-CHANGE SPLIT ACROSS A
        # PROMOTED RE-FLY SLOT. That last pair is a DEFECT frozen in the bytes and
        # is the whole reason the fixture exists:
        #   HEAD 32ca55469ac1400da66fcebb3c791d65  chainIndex 0, 272 points,
        #     terminalState 3 (SubOrbital), mergeState CommittedProvisional,
        #     ZERO top-level ORBIT_SEGMENTs, span [32.93999999999955,
        #     191.04000000002392]
        #   TIP  8da7c2c2a6d84505b4bc121fdb9f528f  chainIndex 1, 129 points,
        #     terminalState 4 (Destroyed), NO `mergeState` KEY AT ALL, all three
        #     ORBIT_SEGMENTs, span [191.04000000002392, 2348.5488254909719]
        # The codec omits `mergeState` exactly when the value is `Immutable` and
        # reads a missing key back as `Immutable`, so the tip is CLOSED - and
        # `UnfinishedFlightClassifier.IsSlotEffectiveTipOpen` reads open/closed
        # from the tip. That is why the pod's Unfinished Flights row never drew
        # and why `ReapOrphanedRPs: reaped=1` then deleted the RewindPoint.
        #
        # `rewind_points` IS 0 AND THAT IS THE SUBJECT, NOT AN OMISSION. The RP
        # was reaped by the defect before the session was collected, so THIS
        # FIXTURE CANNOT RE-FLY: it serves the RF-7M / RF-7T render lanes and any
        # load-time / classification lane. A lane needing a live RewindPoint flies
        # the RF-1 mission variant or injects one of the three xUnit presets.
        #
        # THE SECOND DEFECT, also in the bytes: the TIP's two `isPredicted`
        # segments run 1078.0528338768356 -> 2186.5751775686945 ->
        # 2348.5488254909719 (the extrapolated impact) with sma 865777.71214532177
        # / ecc 0.31755526014312058, i.e. periapsis radius 590,845.4455388983 m
        # against Kerbin's 600,000 - 9,154.55 m INSIDE the planet. All three of
        # the TIP's segments are subsurface, which is what
        # `GhostTrajectoryPolylineRenderer.IsOrbitSegmentBelowSurface` drops from
        # the forward-arc pass; and the HEAD, which map-presence source resolution
        # reads, has none at all. Both halves are asserted cell-by-cell in
        # `test_build_refly_a_recorded.py`, which states what to do if either
        # heals (re-fly the lane, re-harvest the fixture - never re-pin).
        #
        # OTHER MEASURED BYTES:
        #   tree 47cea2fe7d9e4e9eb6a729a7e280cc41, root group "Kerbal X With
        #     Probe", MISSION a6862f3f642f4f219f6edca087eca81b (same name,
        #     loopPlayback False)
        #   save clock (FLIGHTSTATE UT) 700.0 - a BUILDER EDIT, not the harvest, and
        #     the value is MEASURED. As harvested it was 11,336.0878, more than
        #     9,000 s past the predicted impact at 2,348.55, and every render surface
        #     the fixture exists for is a FORWARD one (`TimeJump` is forward-only),
        #     so no lane could reach the tail. The first cut used 1,100.0, inside the
        #     first predicted segment; RF-7M reading run `2026-09-08_2149` proved that
        #     is past the TIP's last RECORDED sample (1078.4528), so NO GHOST IS LIVE
        #     - the run produced zero `map-presence-*` and zero `orbitSource=` lines
        #     and could not reach defect (B) at all. 700.0 sits INSIDE the recorded
        #     span [191.04, 1078.4528], so a ghost resolves a map-presence source
        #     while the whole tail stays ahead for the forward surfaces. The pad
        #     craft's `lct` / `lastUT` move with it so no vessel claims a future
        #     launch; nothing else in FLIGHTSTATE is touched, and
        #     `build_refly_a_recorded._verify_clock` re-derives that RELATIONSHIP
        #     rather than comparing the number. activeVessel 1
        #     ('#autoLOC_501224', PRELAUNCH), 7 VESSEL nodes (five asteroids plus
        #     the pad craft and the re-flown probe), Mode SANDBOX
        #   `terminalStates` SUMS TO 10 - every recording carries one, which no
        #     other recorded fixture manages: SubOrbital 1 = the HEAD,
        #     Destroyed 8 = the TIP plus six ascent debris plus the superseded
        #     probe, Orbiting 1 = the probe's re-fly fork.
        #   `branchPoints` is 5 JointBreak; the last of them, 867b15ae at UT
        #     188.82000000002279, is the decouple the two-slot RewindPoint was
        #     authored on.
        #   `minAuthoritativeSidecars` is 39, NOT 40: the chain TIP is
        #     chainIndex 1 and reuses the chain head's `_vessel.craft`.
        #   pointCount total 1099 over the 10 recordings (largest 300 = the
        #     probe's re-fly fork, smallest 5).
        #   The three KERBAL_SLOTS are all `permanentlyGone = True`: the crew died
        #     in the pod's PREDICTED impact, which is a downstream consequence of
        #     the extrapolated tail rather than incidental save state.
        # --- THE FIXED-BEHAVIOUR TWIN of refly-a-recorded --------------------
        # PROVENANCE: refly-autopilot-recorded <- RF-9-atmosphere-exit-split-stays-open,
        # run 2026-09-08_2258, PASS attempt 1 on the post-#1658 / post-#1659 DLL
        # (deployed hash cd8ddb6b691e3fb8), --keep-parsek, finished by
        # `harness/tools/build_refly_autopilot_recorded.py`.
        #
        # THE PAIR IS THE POINT, and the two fixtures are only fully legible against
        # each other. Same craft (the probe-cored Kerbal X), same staging plan, same
        # optimizer split at the atmosphere exit - and opposite outcomes on disk:
        #
        #   refly-a-recorded   (pre-#1658)  TIP 8da7c2c2  chainIndex 1  NO mergeState
        #   refly-autopilot    (post-#1658) TIP a76c3839  chainIndex 1  mergeState =
        #                                                              CommittedProvisional
        #
        # So this fixture is the REGRESSION FLOOR for the sealing fix, readable with no
        # flight at all, and it carries the pair TWICE: the pod chain
        # (HEAD 4a7739f6 / TIP a76c3839) and the probe chain (HEAD 490f0f52 /
        # TIP 99ae6e58), which is both slots of one RewindPoint rather than one.
        # `harness/lib/test_refly_autopilot_recorded.py` states that cell by cell and
        # reads the SIBLING fixture too, so a re-harvest that healed the defect copy
        # cannot leave this one asserting a fix against nothing.
        #
        # AND IT IS REPRODUCIBLE, which the seed is not: the seed is an evening an
        # operator flew by hand, this is `python run.py --id RF-9-...`.
        #
        # OTHER MEASURED BYTES:
        #   tree c3dfd02c0bdb4f7e9fc53bfc1de00768, 11 recordings, pointCount total
        #     1200 (largest 560 = the pod HEAD, and the two 12-point TIPs are the
        #     post-split tails the atmosphere exit produced). THE POINT TOTAL IS THE
        #     ONE FACET THAT MOVES BETWEEN RF-9 FLIGHTS - run `_2250` measured 1218,
        #     `_2258` (the harvest source) 1200, later runs 1179 and 1211 - because it
        #     counts physics samples over a real ascent. It is pinned here because
        #     THESE bytes are fixed; no lane gates on it.
        #   `terminalStates` SUMS TO 11: Destroyed 10 (the pod and probe TIPs, six
        #     ascent debris, the superseded pod HEAD's own chain and the re-fly fork),
        #     SubOrbital 1 (the probe HEAD). The Destroyed count is downstream of the
        #     scene-exit finalizer extrapolating the coasting stack to a PREDICTED
        #     impact - which is the very branch that makes the slot qualify
        #     `reason=crashed`, so a fixture reading all-SubOrbital would be a
        #     different experiment.
        #   `tombstones` is 8 and is NOT incidental: the crew ride the pod, the
        #     predicted impact kills them, and the re-fly's supersede tombstones those
        #     death actions. RF-9's own `[expectations.rewind]` window was authored as
        #     `{max = 0}` on exactly the wrong reading and re-pinned from this run.
        #   `supersedes` is 2 rows, both retiring into the re-fly fork
        #     `rec_c54a110c` at UT 131.88 - the pod HEAD and the pod TIP, which is what
        #     superseding a SPLIT chain looks like.
        #   `rewind_points` is 1 and its quicksave is on disk: unlike its sibling, this
        #     fixture's point SURVIVED the commit, because the fix kept the slot open.
        #     `Parsek/Saves/` is deliberately absent - see the drift test.
        #   53 sidecar files over 11 recordings.
        "refly-autopilot-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 11,
            "supersedes": 2, "tombstones": 8, "rewind_points": 1,
            "rewind_retirements": 0,
            "terminalStates": {"SubOrbital": 1, "Destroyed": 10},
            "branchPoints": {"JointBreak": 5},
            # 42, NOT 55: the two chain TIPs are chainIndex 1 and reuse their heads'
            # `_vessel.craft`, and the re-fly fork carries no trajectory of its own.
            "minAuthoritativeSidecars": 42,
            "recordingIds": ["26c2df0f06ec4d06ab8ba872e2c09517",
                             "490f0f52563240c7b56e1fd5b44b56dd",
                             "4a7739f6cc074185a82cbd10ccaeb01d",
                             "59a22eed188d4f239e1fcf1f4134ba5b",
                             "84aa298709b8452fa0847f6b521878c0",
                             "97bacc077bc64ad2b329082a691dbe99",
                             "99ae6e587bd74328a8ab70f7bb434ad6",
                             "a76c38394cbd4f7b9053d656fc80d134",
                             "ad7dc90a949a4dd2abdfcfad79146f17",
                             "e1d48f8ca8c944bbb364153f8a99e7c6",
                             "rec_c54a110cecb542e5b848e4e9d7fbd920"],
            "schemaGeneration": 4,
        },
        # --- THE RP-SPLIT RE-FLY HOST -----------------------------------------
        # PROVENANCE: refly-split-crewed-recorded <- RF-13H-crewed-crash-refly-host,
        # run 2026-09-22_2315, PASS attempt 1 (deployed hash 6af1ed6e88155367),
        # --keep-parsek via harness/tools/harvest_bdock_station.py.
        #
        # THE SHAPE RF-13 NEEDS and no other fixture has: ONE crewed recording
        # (pod 816a8822, Bill + Bob, launch UT 29.92 through the RewindPoint at
        # 118.48 to a predicted impact, explicitEndUT 325.91, 425 points) that the
        # optimizer did NOT split (the stack never left the atmosphere), so a
        # re-fly merge of slot 0 splits it at the rewind point. Its CrewEndStates
        # and both ledger KerbalAssignment rows are Dead (29.92..325.91).
        #   terminalStates Destroyed 8: the pod and the probe core (both extrapolated
        #     to impact) and six booster-drop debris.
        #   rewind_points 1 (slots: 0 = pod 816a8822, 1 = probe 6abe5ea7), no
        #     supersedes and no tombstones: the fixture has never been re-flown.
        #   32 authoritative sidecars over 8 recordings.
        "refly-split-crewed-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 8,
            "supersedes": 0, "tombstones": 0, "rewind_points": 1,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 8},
            "branchPoints": {"JointBreak": 5},
            "minAuthoritativeSidecars": 32,
            "recordingIds": ["276787aa79104008bc894ccf6aa893e3",
                             "64b38ddecc1143e38ed19bff96d96317",
                             "6abe5ea7a1f14ec5a2666bd15d3f7352",
                             "6b56fc72d1c14ed4b41d56bc5190cf93",
                             "7b48a2b63a1048068135dadb61d0e460",
                             "816a8822db4648e88b0c3d5b13c7e56d",
                             "81e40b06ca9d4331b343a6b48284902a",
                             "de6ff31af7ad42368632789e5c9051b0"],
            "schemaGeneration": 4,
        },
        # --- A SAVE WRITTEN IN THE MIDDLE OF A LIVE RE-FLY -----------------
        # PROVENANCE: refly-midsession-saved <- FORGE-refly-midsession, run
        # 2026-11-23_2058, PASS attempt 1 (deployed hash 3f64e8b105ca130b),
        # --keep-parsek via harness/tools/harvest_bdock_station.py.
        #
        # THE SHAPE RFP-1 NEEDS: the injected B9 corpus with a Re-Fly of rp_b9_root
        # slot 1 in progress: the marker, the committed tree (three recordings) and
        # its in-flight copy carrying the NotCommitted provisional rec_22f46c1b, so
        # the parse counts 4 unique recordings and no supersede row yet.
        #   rewind_points 1 (rp_b9_root, its quicksave under Parsek/RewindPoints).
        #   12 authoritative sidecars over 4 recordings (no _ghost.craft files).
        "refly-midsession-saved": {
            "trees": 1, "committedTrees": 1, "recordings": 4,
            "supersedes": 0, "tombstones": 0, "rewind_points": 1,
            "rewind_retirements": 0,
            "terminalStates": {"Orbiting": 1, "Destroyed": 1},
            "branchPoints": {"JointBreak": 1},
            "minAuthoritativeSidecars": 12,
            "recordingIds": ["b9-booster-a", "b9-stack-root", "b9-upper-b",
                             "rec_22f46c1b043848e3b358c9791e5c5669"],
            "schemaGeneration": 4,
        },
        # --- THE RP-SPLIT RE-FLY, MERGED -----------------------------------
        # PROVENANCE: refly-split-crewed-merged <- RF-13-refly-split-crew-survives-
        # reload, run 2026-09-23_1503 (deployed hash 1fa18b029522e6d8, the post-#1770
        # DLL), --keep-parsek via harness/tools/harvest_bdock_station.py. The run
        # merged and reloaded in-session; its one red token was the Migrate
        # re-derivation an in-session load never runs, which RF-13R reads instead.
        #
        # THE SHAPE RF-13R NEEDS: refly-split-crewed-recorded after the RP-split
        # re-fly merge. The origin pod 816a8822 is now HEAD (29.92..118.48, no
        # terminal, crew end states cleared), TIP 2e31fb1e (118.40..139.32,
        # Destroyed) is superseded by the re-fly rec_92498045 (Orbiting), and the
        # ledger still carries TIP's two retagged Dead rows with the ORIGIN's
        # ut / startUT 29.92 and endUT 325.9, the two rows the tombstones cover.
        #   terminalStates Destroyed 8 (TIP, the probe core, six debris) +
        #     Orbiting 1 (the re-fly); HEAD carries none.
        #   supersedes 1, tombstones 2, rewind_points 1.
        #   39 authoritative sidecars over 10 recordings.
        "refly-split-crewed-merged": {
            "trees": 1, "committedTrees": 1, "recordings": 10,
            "supersedes": 1, "tombstones": 2, "rewind_points": 1,
            "rewind_retirements": 0,
            "terminalStates": {"Destroyed": 8, "Orbiting": 1},
            "branchPoints": {"JointBreak": 5},
            "minAuthoritativeSidecars": 39,
            "recordingIds": ["276787aa79104008bc894ccf6aa893e3",
                             "2e31fb1e46d34f8b92aacb9cff38507d",
                             "64b38ddecc1143e38ed19bff96d96317",
                             "6abe5ea7a1f14ec5a2666bd15d3f7352",
                             "6b56fc72d1c14ed4b41d56bc5190cf93",
                             "7b48a2b63a1048068135dadb61d0e460",
                             "816a8822db4648e88b0c3d5b13c7e56d",
                             "81e40b06ca9d4331b343a6b48284902a",
                             "de6ff31af7ad42368632789e5c9051b0",
                             "rec_92498045bde0451ebb7a7a1038a0d06c"],
            "schemaGeneration": 4,
        },
        "refly-a-recorded": {
            "trees": 1, "committedTrees": 1, "recordings": 10,
            "supersedes": 1, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"SubOrbital": 1, "Destroyed": 8, "Orbiting": 1},
            "branchPoints": {"JointBreak": 5},
            "minAuthoritativeSidecars": 39,
            "recordingIds": ["06fc4d2c917549379d8a04f4125dae63",
                             "0fc1a8340b7849b7956b82e2541dfb07",
                             "11ac7fa82e4a4d6e9f4b9217fe40af8f",
                             "1e89a803a31b48c5a4521533837db819",
                             "213962a5d9c04a47be88d2c0421231ff",
                             "32ca55469ac1400da66fcebb3c791d65",
                             "8da7c2c2a6d84505b4bc121fdb9f528f",
                             "d096297d815647de988c380fb6931d0a",
                             "fce975a9bb2a492eb013db97f3fec11e",
                             "rec_d4b696b61b544c1e8013073c611c8477"],
            "schemaGeneration": 4,
        },
        # --- THE SCRIPTED CAMPAIGN'S FIRST RECORDED STAGE ----------------
        # PROVENANCE: cs-science-flea <- CS-1-science-first-hop, run
        # 2026-10-25_2152, PASS attempt 1, harvested --keep-parsek
        # --allow-no-vessel --expect-mode SCIENCE_SANDBOX. A genuine stock new
        # Science game after its first flight: one Jumping Flea hop, recovered, so
        # the one recording is a RECOVERED leaf with no `_vessel.craft` (the
        # recovery left nothing to spawn; see CommittedFixtureMirrorTests shape
        # four) and three authoritative sidecars (.prec, .pann, _ghost.craft).
        # CS-2's host.
        "cs-science-flea": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Recovered": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 3,
            "recordingIds": ["08a7d6e71e3e408f915fc0f3098a0e67"],
            "schemaGeneration": 4,
        },
        # PROVENANCE: cs-career-contracts <- CS-3-career-first-contracts, run
        # 2026-10-26_0411 (on the rollout-guid fix; LedgerGroundTruth hardFailures=0), harvested
        # --keep-parsek --allow-no-vessel --expect-mode CAREER, then ONE applicant
        # (`Verhat Kerman`, fresh-career's KERBAL node verbatim) added to the ROSTER:
        # stock generates applicants only when the Astronaut Complex opens, so the
        # produced save had none for `KscAction hire-kerbal` to name. The Career
        # twin of cs-science-flea: one Jumping Flea hop, recovered (a RECOVERED leaf,
        # three authoritative sidecars). CS-3b's host.
        "cs-career-contracts": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Recovered": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 3,
            "recordingIds": ["71288de785d2472ea60da273f42ce1c6"],
            "schemaGeneration": 4,
        },
        # PROVENANCE: cs-career-mc1 <- CS-3b-career-hire-upgrade, run 2026-10-26_0426
        # (PASS attempt 1, LedgerGroundTruth hardFailures=0), harvested from that run's
        # `_save` snapshot with --keep-parsek --allow-no-vessel --expect-mode CAREER, no
        # edit. CS-3's save after the KSC half: REACHSPACE / ORBIT / the RT-10 PartTest
        # Active, Verhat Kerman hired (five crew), Mission Control at level 1 (lvl 0.5),
        # basicRocketry researched, funds 9546.04, science 23.5, rep 19, no vessel. The
        # payload is CS-3's committed Flea hop unchanged (CS-3b recorded nothing). Carries
        # CS-4's craft `CS Orbiter.craft` (harness/tools/build_cs_orbiter_craft.py).
        # CS-4's host.
        "cs-career-mc1": {
            "trees": 1, "committedTrees": 1, "recordings": 1,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Recovered": 1},
            "branchPoints": {},
            "minAuthoritativeSidecars": 3,
            "recordingIds": ["71288de785d2472ea60da273f42ce1c6"],
            "schemaGeneration": 4,
        },
        # FIXTURE EDIT 2026-10-31 (cs-career-orbit through cs-career-mun4, all six): CS-4's
        # pre-#2301 bare `Orbit` milestone (its ledger GAME_ACTION `milestoneId` and its
        # MilestoneAchieved GAME_STATE_EVENT `key`, each in the Parsek sidecar and in
        # persistent.sfs) re-keyed to `Kerbin/Orbit`, the id the capture writes since #2301;
        # no other byte changed (todo CS-FIXTURES-CARRY-BARE-ORBIT-MILESTONE).
        # PROVENANCE: cs-career-orbit <- CS-4-career-orbit-return, run 2026-10-26_0521
        # (PASS attempt 1, LedgerGroundTruth hardFailures=0), harvested from that run's
        # `_save` snapshot with --keep-parsek --allow-no-vessel --expect-mode CAREER, no
        # edit beyond the re-key above (the harvest cleared one dangling rewindSave
        # reference). The career after its first orbit: funds 276994.30, science 47.5,
        # rep 84.0, Mission Control at level 1,
        # start / basicRocketry / engineering101 / survivability researched, the RT-10
        # PartTest still Active, no vessel. Two committed trees: CS-3's Flea hop (one
        # recording, Recovered) and CS-4's CS Orbiter tree (six recordings: the root ascent
        # 692da787, its chain legs e312c6a9 and a7ec24c9 (Recovered, the splashed pod), and
        # three DECOUPLE debris children 8b1aa915 / 146cafb4 / 1b605e0e, each Destroyed),
        # three JointBreak branch points. CS-4b's host.
        "cs-career-orbit": {
            "trees": 2, "committedTrees": 2, "recordings": 7,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Recovered": 2, "Destroyed": 3},
            "branchPoints": {"JointBreak": 3},
            "minAuthoritativeSidecars": 25,
            "recordingIds": ["71288de785d2472ea60da273f42ce1c6",
                             "692da78791dd4026a5bb8b49931987b1",
                             "e312c6a92d184ddc8eeab566190f94d7",
                             "a7ec24c9538443d5b18a22b7607e2b24",
                             "8b1aa915654e43d28f21d4d4342aa153",
                             "146cafb405004973aa10a51e4fb708f6",
                             "1b605e0e87fa47ab91bf1c9fe4c9df9f"],
            "schemaGeneration": 4,
        },
        # PROVENANCE: cs-career-ts1 <- CS-4b-career-tracking-station, run 2026-10-27_1957
        # (PASS attempt 1, LedgerGroundTruth hardFailures=0), harvested from that run's
        # `_save` snapshot (logs/flights/cs-campaign/cs4b-run2-save) with --keep-parsek
        # --allow-no-vessel --expect-mode CAREER, one edit (above). CS-4's career after the KSC
        # half: funds 76994.30, science 9.5, rep 84.0; the Tracking Station, the Launch
        # Pad and Mission Control at level 1 (lvl 0.5), every other facility at level 0;
        # start / basicRocketry / engineering101 / survivability / generalRocketry /
        # stability researched; the RT-10 PartTest the only Active contract; no vessel.
        # CS-4b recorded nothing (its ground-truth Flea was unrecorded), so the payload is
        # cs-career-orbit's unchanged. Carries CS-5's craft `CS Mun Flyby.craft`
        # (harness/tools/build_cs_orbiter_craft.py --variant mun). CS-5's host.
        "cs-career-ts1": {
            "trees": 2, "committedTrees": 2, "recordings": 7,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Recovered": 2, "Destroyed": 3},
            "branchPoints": {"JointBreak": 3},
            "minAuthoritativeSidecars": 25,
            "recordingIds": ["71288de785d2472ea60da273f42ce1c6",
                             "692da78791dd4026a5bb8b49931987b1",
                             "e312c6a92d184ddc8eeab566190f94d7",
                             "a7ec24c9538443d5b18a22b7607e2b24",
                             "8b1aa915654e43d28f21d4d4342aa153",
                             "146cafb405004973aa10a51e4fb708f6",
                             "1b605e0e87fa47ab91bf1c9fe4c9df9f"],
            "schemaGeneration": 4,
        },
        # PROVENANCE: cs-career-mun1 <- CS-5-career-mun-flyby, run 2026-10-27_2101
        # (PASS attempt 1, LedgerGroundTruth hardFailures=0), harvested from that run's
        # `_save` snapshot (logs/flights/cs-campaign/2026-10-27_2101_CS-5-career-mun-flyby_save)
        # with --keep-parsek --allow-no-vessel --expect-mode CAREER, one edit (above). CS-5's career
        # after the Mun flyby and return: funds 177715.98, science 30.5, rep 103.0; the
        # Tracking Station, the Launch Pad and Mission Control at level 1 (lvl 0.5), every
        # other facility at level 0; the same six research nodes; the RT-10 PartTest the
        # only Active contract; Mun/Flyby, Mun/Escape and Mun/ReturnFromFlyBy complete,
        # Mun/Orbit not. One vessel: CS-5's suborbital service section (`CS Mun Flyby
        # Debris`, periapsis 29 km). cs-career-ts1's seven recordings plus CS-5's seven.
        # Carries `CS Mun Flyby.craft` byte-identical to cs-career-ts1's. CS-6's host.
        "cs-career-mun1": {
            "trees": 3, "committedTrees": 3, "recordings": 14,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Recovered": 3, "Destroyed": 7},
            "branchPoints": {"JointBreak": 6},
            "minAuthoritativeSidecars": 51,
            "recordingIds": ["71288de785d2472ea60da273f42ce1c6",
                             "692da78791dd4026a5bb8b49931987b1",
                             "8b1aa915654e43d28f21d4d4342aa153",
                             "146cafb405004973aa10a51e4fb708f6",
                             "1b605e0e87fa47ab91bf1c9fe4c9df9f",
                             "e312c6a92d184ddc8eeab566190f94d7",
                             "a7ec24c9538443d5b18a22b7607e2b24",
                             "3ce9a29163014b6d8c41680e0c04572a",
                             "72f97fedf0a0480583bf0a6e7957528f",
                             "7a000d8672824b1b81c3baf945bde74e",
                             "330e0030342b471db8c675ea164be98d",
                             "1b78459868c14400833863bc332c6250",
                             "9304afa793d0466f8ed29eaba8aef02a",
                             "ce600894986744d3b623c7e3141c7a5d"],
            "schemaGeneration": 4,
        },
        # PROVENANCE: cs-career-mun2 <- CS-6-career-mun-orbit, run 2026-10-27_2202
        # (PASS attempt 1, LedgerGroundTruth hardFailures=0), harvested from that run's
        # `_save` snapshot (logs/flights/cs-campaign/2026-10-27_2202_CS-6-career-mun-orbit_save)
        # with --keep-parsek --allow-no-vessel --expect-mode CAREER, one edit (above). CS-6's career
        # after the Mun orbit and return: funds 216973.01, science 50.5, rep 111.0; the
        # Tracking Station, the Launch Pad and Mission Control at level 1 (lvl 0.5), every
        # other facility (the Astronaut Complex included) at level 0; the same six research
        # nodes; Mun/Orbit and Mun/ReturnFromOrbit complete, Mun/Landing not. Two vessels,
        # both `CS Mun Flyby Debris` on Kerbin suborbits. cs-career-mun1's fourteen
        # recordings plus CS-6's seven. Its Ships/VAB adds `CS Mun Lander.craft` (built by
        # harness/tools/build_cs_orbiter_craft.py --variant lander). CS-6b's and CS-7's host.
        "cs-career-mun2": {
            "trees": 4, "committedTrees": 4, "recordings": 21,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Recovered": 4, "Destroyed": 11},
            "branchPoints": {"JointBreak": 9},
            "minAuthoritativeSidecars": 77,
            "recordingIds": ["71288de785d2472ea60da273f42ce1c6",
                             "692da78791dd4026a5bb8b49931987b1",
                             "8b1aa915654e43d28f21d4d4342aa153",
                             "146cafb405004973aa10a51e4fb708f6",
                             "1b605e0e87fa47ab91bf1c9fe4c9df9f",
                             "e312c6a92d184ddc8eeab566190f94d7",
                             "a7ec24c9538443d5b18a22b7607e2b24",
                             "3ce9a29163014b6d8c41680e0c04572a",
                             "72f97fedf0a0480583bf0a6e7957528f",
                             "7a000d8672824b1b81c3baf945bde74e",
                             "330e0030342b471db8c675ea164be98d",
                             "1b78459868c14400833863bc332c6250",
                             "9304afa793d0466f8ed29eaba8aef02a",
                             "ce600894986744d3b623c7e3141c7a5d",
                             "2b72f070d93343389794c124edcf2732",
                             "75dfc474f7c345f7a005350c1baa6de3",
                             "41f3ad5e08c24103a464a74823809bf8",
                             "dd0a319c3d9345a4be0c5a0fb365db1e",
                             "4f85e796cee24c7aa4a0b4787db824eb",
                             "23e7405759aa4b04bd01ea2a126dbfc3",
                             "b3e3206e3c9946668b8c8ae93d53dc7f"],
            "schemaGeneration": 4,
        },
        # PROVENANCE: cs-career-mun3 <- CS-6b-career-astronaut-complex, run 2026-10-27_2316
        # (PASS attempt 1, LedgerGroundTruth hardFailures=0), harvested from that run's `_save`
        # snapshot with --keep-parsek --allow-no-vessel --expect-mode CAREER, one edit (above). CS-6b
        # recorded nothing, so the payload is cs-career-mun2's; the career gained the
        # Astronaut Complex at level 1 (75000, measured) and advRocketry (45 science): funds
        # 141973.01, science 5.5, rep 111.0. Its Ships/VAB also carries `CS Mun Science.craft`
        # (built by harness/tools/build_cs_orbiter_craft.py --variant munsci). CS-6c's host.
        "cs-career-mun3": {
            "trees": 4, "committedTrees": 4, "recordings": 21,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Recovered": 4, "Destroyed": 11},
            "branchPoints": {"JointBreak": 9},
            "minAuthoritativeSidecars": 77,
            "recordingIds": ["71288de785d2472ea60da273f42ce1c6",
                             "692da78791dd4026a5bb8b49931987b1",
                             "8b1aa915654e43d28f21d4d4342aa153",
                             "146cafb405004973aa10a51e4fb708f6",
                             "1b605e0e87fa47ab91bf1c9fe4c9df9f",
                             "e312c6a92d184ddc8eeab566190f94d7",
                             "a7ec24c9538443d5b18a22b7607e2b24",
                             "3ce9a29163014b6d8c41680e0c04572a",
                             "72f97fedf0a0480583bf0a6e7957528f",
                             "7a000d8672824b1b81c3baf945bde74e",
                             "330e0030342b471db8c675ea164be98d",
                             "1b78459868c14400833863bc332c6250",
                             "9304afa793d0466f8ed29eaba8aef02a",
                             "ce600894986744d3b623c7e3141c7a5d",
                             "2b72f070d93343389794c124edcf2732",
                             "75dfc474f7c345f7a005350c1baa6de3",
                             "41f3ad5e08c24103a464a74823809bf8",
                             "dd0a319c3d9345a4be0c5a0fb365db1e",
                             "4f85e796cee24c7aa4a0b4787db824eb",
                             "23e7405759aa4b04bd01ea2a126dbfc3",
                             "b3e3206e3c9946668b8c8ae93d53dc7f"],
            "schemaGeneration": 4,
        },
        # PROVENANCE: cs-career-mun4 <- CS-6c-career-mun-science, run 2026-10-28_0028
        # (PASS attempt 1, LedgerGroundTruth hardFailures=0), harvested from that run's `_save`
        # snapshot with --keep-parsek --allow-no-vessel --expect-mode CAREER, one edit (above). The
        # payload is cs-career-mun3's 21 recordings plus CS-6c's science flight (13: the CS
        # Mun Science chain, its debris and the two EVA / Board branches); the career gained
        # basicScience and electrics (the Z-100 and the OX-STAT): funds 157546.18 (CS-6c's
        # end 154614.18 plus the ground-truth Flea's recovered 2932), science 20.17, rep
        # 115.0. CS-7's host.
        "cs-career-mun4": {
            "trees": 5, "committedTrees": 5, "recordings": 34,
            "supersedes": 0, "tombstones": 0, "rewind_points": 0,
            "rewind_retirements": 0,
            "terminalStates": {"Recovered": 5, "Destroyed": 15, "Boarded": 4},
            "branchPoints": {"JointBreak": 12, "EVA": 2, "Board": 2},
            "minAuthoritativeSidecars": 127,
            "recordingIds": ["71288de785d2472ea60da273f42ce1c6",
                             "692da78791dd4026a5bb8b49931987b1",
                             "8b1aa915654e43d28f21d4d4342aa153",
                             "146cafb405004973aa10a51e4fb708f6",
                             "1b605e0e87fa47ab91bf1c9fe4c9df9f",
                             "e312c6a92d184ddc8eeab566190f94d7",
                             "a7ec24c9538443d5b18a22b7607e2b24",
                             "3ce9a29163014b6d8c41680e0c04572a",
                             "72f97fedf0a0480583bf0a6e7957528f",
                             "7a000d8672824b1b81c3baf945bde74e",
                             "330e0030342b471db8c675ea164be98d",
                             "1b78459868c14400833863bc332c6250",
                             "9304afa793d0466f8ed29eaba8aef02a",
                             "ce600894986744d3b623c7e3141c7a5d",
                             "2b72f070d93343389794c124edcf2732",
                             "75dfc474f7c345f7a005350c1baa6de3",
                             "41f3ad5e08c24103a464a74823809bf8",
                             "dd0a319c3d9345a4be0c5a0fb365db1e",
                             "4f85e796cee24c7aa4a0b4787db824eb",
                             "23e7405759aa4b04bd01ea2a126dbfc3",
                             "b3e3206e3c9946668b8c8ae93d53dc7f",
                             "1d1f4b52d0cd4843b58ffa814b1a0eb2",
                             "1c8c468e471c4f0c8ddad59fa825a160",
                             "4ee69b144f29443ab0e7d4c9946e5f49",
                             "302e6b5e66de4f2182b1db964cedd649",
                             "1c5e05ea150349b1879a2bf854657db5",
                             "5a5f80762dfb4b038c0f33fb08524d8b",
                             "15c0f49ce938433798fc113015640ff8",
                             "39b3f5d641a24f4da6d65d51dec9b438",
                             "debce1a4cbd34a0e82f42429e922a2ef",
                             "5fa61a1a147c473ebac37eded11f783c",
                             "30dcf6644b67464ba3e9cb3fd4f10422",
                             "335e03990a334c2f82bf01a7dd169415",
                             "e14df3fa19054f8a8b5614f35105fe22"],
            "schemaGeneration": 4,
        },
    }
    # --- THE CAREER ROUTE COPIES (H74-H79) ---------------------------------
    # Built by harness/tools/build_route_career.py from the four recorded route hosts
    # above: the game mode, PARAMETERS, the career scenarios and the ledger move, while
    # the ParsekScenario node and every recording sidecar stay byte-identical (gated by
    # lib/test_route_career.py), so each copy pins exactly its source's payload.
    RECORDED_FIXTURES["rover-relay-c-recorded-career"] = RECORDED_FIXTURES["rover-relay-c-recorded"]
    RECORDED_FIXTURES["depot-route-recorded-career"] = RECORDED_FIXTURES["depot-route-recorded"]
    RECORDED_FIXTURES["bdock-recorded-career"] = RECORDED_FIXTURES["bdock-recorded"]
    RECORDED_FIXTURES["rover-route-recorded-career"] = RECORDED_FIXTURES["rover-route-recorded"]
    # RVR-26's host, built by harness/tools/build_rover_relay_c_trimmed_only.py: one
    # unfinished dock added to the launch recording's cargo windows, everything else the
    # source's (gated by lib/test_build_rover_relay_c_trimmed_only.py).
    RECORDED_FIXTURES["rover-relay-c-trimmed-only"] = RECORDED_FIXTURES["rover-relay-c-recorded"]
    # RVR-33's host, built by harness/tools/build_rover_relay_c_parts_only.py: the two recorded
    # fuel transfers edited out of the tree's LiquidFuel amounts, everything else the source's
    # (gated by lib/test_build_rover_relay_c_parts_only.py).
    RECORDED_FIXTURES["rover-relay-c-parts-only"] = RECORDED_FIXTURES["rover-relay-c-recorded"]
    # MINE-21's host, built by harness/tools/build_depot_route_two_missions.py: the same flight saved
    # as two missions, and no stored route (gated by lib/test_build_depot_route_two_missions.py).
    RECORDED_FIXTURES["depot-route-two-missions"] = {
        key: value for key, value in RECORDED_FIXTURES["depot-route-recorded"].items()
        if key != "routes"}
    # The first mission ends in the orbit where the second begins, so one more recording ends Orbiting.
    RECORDED_FIXTURES["depot-route-two-missions"].update(
        # Two derived `.pann` caches are left out: their recordings' end or start moved.
        trees=3, committedTrees=3, minAuthoritativeSidecars=84,
        terminalStates={"Destroyed": 14, "Orbiting": 4, "Docked": 2})
    # MINE-23's host, built by harness/tools/build_miner_launch_lost_record.py: the same flight without
    # its mining record (gated by lib/test_build_miner_launch_lost_record.py).
    RECORDED_FIXTURES["miner-launch-lost-record"] = RECORDED_FIXTURES["miner-launch-recorded"]
    # LSD-15's host, built by harness/tools/build_depot_route_ground_stop_derived.py: a stop at a
    # depot beside the pad put before the recorded liftoff, and the stored route dropped (the lane
    # creates its own). The recordings, trees and sidecars are the source's (gated by
    # lib/test_build_depot_route_ground_stop_derived.py).
    RECORDED_FIXTURES["depot-route-ground-stop-derived"] = {
        key: value for key, value in RECORDED_FIXTURES["depot-route-recorded"].items()
        if key != "routes"}
    # The far-body timeline lanes' career host (FAR-1, FAR-3): the same builder over
    # duna-ike-recorded, so it pins its source's payload the same way.
    RECORDED_FIXTURES["duna-ike-recorded-career"] = RECORDED_FIXTURES["duna-ike-recorded"]
    # TOUR-1's host, built by harness/tools/build_tourist_splashdown_career.py: the same
    # career conversion plus a seated tourist, her Active contract and its accept row;
    # the ParsekScenario node and every recording sidecar stay byte-identical (gated by
    # lib/test_tourist_splashdown_career.py), so it pins its source's payload.
    RECORDED_FIXTURES["tourist-splashdown-career"] = RECORDED_FIXTURES["kerbin-splashdown-recorded"]
    # RLH-11's host, built by harness/tools/build_put_back_pod_career.py: the same career
    # conversion, the capsule re-keyed as a put-back ship, the recording's spawnedPid line
    # dropped and one LINK row added; the trees and every recording sidecar stay the source's
    # (gated by lib/test_put_back_pod_career.py), so it pins its source's payload.
    RECORDED_FIXTURES["put-back-pod-career"] = RECORDED_FIXTURES["kerbin-splashdown-recorded"]
    # FW-3's / FW-4's hosts, built by harness/tools/build_far_watch_pod_fixtures.py: the B4
    # capsule lifted into the air or onto a falling arc and the clock moved next to the loop
    # anchor; the ParsekScenario node and every recording sidecar stay byte-identical (gated by
    # lib/test_far_watch_pod_fixtures.py), so they pin their source's payload.
    RECORDED_FIXTURES["kerbin-splashdown-pod-in-air"] = RECORDED_FIXTURES["kerbin-splashdown-recorded"]
    RECORDED_FIXTURES["kerbin-splashdown-pod-suborbital"] = RECORDED_FIXTURES["kerbin-splashdown-recorded"]
    # FW-25's host, the same builder: the capsule on FW-4's arc re-timed for the snap-back.
    RECORDED_FIXTURES["kerbin-splashdown-pod-snapback"] = RECORDED_FIXTURES["kerbin-splashdown-recorded"]
    # FW-30's host, built by harness/tools/build_kerbin_splashdown_overlap_loop.py: the source with
    # W1's Kerbal X set to an overlap loop and the capsule put on an 82 km orbit as the active
    # ship; every other byte and every recording sidecar stay the source's (gated by
    # lib/test_kerbin_splashdown_overlap_loop.py), so it pins its source's payload.
    RECORDED_FIXTURES["kerbin-splashdown-overlap-loop"] = RECORDED_FIXTURES["kerbin-splashdown-recorded"]
    # FW-15's host, built by harness/tools/build_refly_a_recorded_replay_scope.py: the source
    # plus one PLAYBACK_REPLAY_SCOPE latch node in the ParsekScenario node; every other byte and
    # every recording sidecar stay the source's (gated by lib/test_refly_a_recorded_replay_scope.py),
    # so it pins its source's payload.
    RECORDED_FIXTURES["refly-a-recorded-replay-scope"] = RECORDED_FIXTURES["refly-a-recorded"]
    # DUP-1's host, built by harness/tools/build_duna_ike_recorded_replay_scope.py the same way
    # (the latch names the DD1 chain head; gated by lib/test_duna_ike_recorded_replay_scope.py).
    RECORDED_FIXTURES["duna-ike-recorded-replay-scope"] = RECORDED_FIXTURES["duna-ike-recorded"]
    # FW-16's host, built by harness/tools/build_refly_a_recorded_end_spawn.py: the source with
    # the probe recording's spawnedPid line and its spawned vessel dropped, plus the replay-scope
    # latch on the probe; every recording sidecar stays the source's (gated by
    # lib/test_refly_a_recorded_end_spawn.py), and a dropped spawnedPid changes no pinned facet,
    # so it pins its source's payload.
    RECORDED_FIXTURES["refly-a-recorded-end-spawn"] = RECORDED_FIXTURES["refly-a-recorded"]
    # CT-3's host, built by harness/tools/build_cs_career_mun4_vessel_repair.py: cs-career-mun4
    # plus one Offered VesselRepairContract and an R&D ExpParts count; the ParsekScenario node and
    # every Parsek/ sidecar stay byte-identical (gated by lib/test_cs_career_mun4_vessel_repair.py),
    # so it pins its source's payload.
    RECORDED_FIXTURES["cs-career-mun4-vessel-repair"] = RECORDED_FIXTURES["cs-career-mun4"]
    # The mid-career install lanes' Parsek careers (tools/build_preparsek_midcareer.py):
    # `cs-career-mc1` with its whole Parsek folder; the gap save adds `savedAtUT` and
    # moves the clock, neither of which touches the recording payload.
    RECORDED_FIXTURES["mci-reinstall-gap"] = RECORDED_FIXTURES["cs-career-mc1"]
    RECORDED_FIXTURES["mci-upgrade-career"] = RECORDED_FIXTURES["cs-career-mc1"]

    def test_fixture_set_is_exactly_the_committed_set(self):
        found = sorted(d for d in os.listdir(FIXTURE_SAVES_DIR)
                       if os.path.isdir(os.path.join(FIXTURE_SAVES_DIR, d)))
        expected = sorted(set(self.EXPECTED_SCENARIO_PRESENCE)
                          | set(self.RECORDED_FIXTURES))
        self.assertEqual(expected, found,
                         "committed fixture set changed - re-pin this sweep")

    def test_every_node_less_fixture_is_vessel_less(self):
        """KNOWN-GATE 6, AS A CELL RATHER THAN AS PROSE.

        A fixture with no `SCENARIO{name=ParsekScenario}` node is only safe if it is
        VESSEL-LESS. `TestCommandLoadGame.DecideLoadRoute` sends a save with a
        focusable vessel down `LoadGameImpl`'s FLIGHT branch, which calls
        `FlightDriver.StartAndFocusVessel` with NO `GamePersistence.
        UpdateScenarioModules` and no `SaveGame` - so the ParsekScenario MODULE is
        never instantiated, `ParsekScenario.OnLoad` never runs, and nothing Parsek
        does is reachable for the whole flight. The vessel-less saves are safe
        because they take the NoVesselSpaceCenter branch instead, where
        `UpdateScenarioModules` + `SaveGame(persistent, OVERWRITE)` run before
        `game.Start()` and KSP writes the node to disk itself.

        THIS COST A FLIGHT ONCE (CL-1 flight 1, 2026-07-28: the whole profile flew
        correctly and produced ZERO recordings), and the lesson has lived only as
        prose in three places since - `build_career_pad_craft.py`'s splice comment,
        the presence map above, and autotest-status known-gate 6. Prose does not
        red. This cell does, locally, before a fixture author spends a flight
        rediscovering it - which is exactly what the pre-Parsek backup lane's first
        cut of `preparsek-untouched-career` would have done, having deleted the node
        from the corpus's only focusable footprint-free save.
        """
        checked = 0
        for name, has_node in sorted(self.EXPECTED_SCENARIO_PRESENCE.items()):
            if has_node:
                continue
            checked += 1
            text = _read(os.path.join(FIXTURE_SAVES_DIR, name, "persistent.sfs"))
            lines = [l.strip() for l in text.splitlines()]
            with self.subTest(fixture=name):
                self.assertEqual(
                    0, lines.count("VESSEL"),
                    "%s carries no ParsekScenario node AND has VESSEL node(s), so it "
                    "routes to FLIGHT, where the module is never instantiated: "
                    "OnLoad never runs and Parsek is inert for the whole run. Either "
                    "splice an inert node (name + scene) or keep the save "
                    "vessel-less." % name)
                active = [l for l in lines if l.startswith("activeVessel = ")]
                for l in active:
                    self.assertEqual(
                        "activeVessel = -1", l,
                        "%s is node-less and names a focusable activeVessel" % name)
        self.assertGreater(checked, 0,
                           "no node-less fixture found - this gate is inert")

    def test_recorded_fixtures_carry_their_pinned_payload(self):
        for name, want in sorted(self.RECORDED_FIXTURES.items()):
            path = os.path.join(FIXTURE_SAVES_DIR, name, "persistent.sfs")
            snap = _committed_snapshot(path)
            obs = saveparse.observed_structure_facets(snap)
            structure = obs["recordings"]["structure"]
            with self.subTest(fixture=name):
                self.assertTrue(snap.parsed, "%s: %s" % (name, snap.error))
                self.assertTrue(snap.scenario_found, name)
                self.assertEqual(want["trees"], structure["trees"], name)
                self.assertEqual(want["committedTrees"],
                                 structure["committedTrees"], name)
                self.assertEqual(want["recordings"],
                                 structure["recordings"], name)
                self.assertEqual(want["terminalStates"],
                                 structure["terminalStates"], name)
                self.assertEqual(want["branchPoints"],
                                 structure["branchPoints"], name)
                self.assertEqual(want["supersedes"], len(snap.supersedes), name)
                self.assertEqual(want["tombstones"], len(snap.tombstones), name)
                self.assertEqual(want["rewind_points"],
                                 len(snap.rewind_points), name)
                self.assertEqual(want["rewind_retirements"],
                                 len(snap.rewind_retirements), name)
                # THE SUPPLY-ROUTE FACET. An entry WITHOUT a `routes` key
                # asserts the all-zero shape rather than skipping: a route
                # leaking into a non-route subject is exactly the drift a
                # per-fixture opt-in would hide, and every recorded fixture
                # bar three genuinely carries none.
                self.assertEqual(want.get("routes", NO_ROUTES_FACET),
                                 obs["routes"], name)
                # The sidecars ARE the payload: metadata pointing at nothing
                # is the failure --keep-parsek exists to prevent.
                #
                # Count only AUTHORITATIVE sidecars. Parsek writes a readable
                # `.txt` mirror beside each one, and this floor used to count
                # those too - which let derived data pad a payload floor, so a
                # fixture could lose real sidecars and still clear it on mirror
                # count alone. Mirrors are excluded here even though the
                # trajectory one (`.prec.txt`) is still committed.
                recordings_dir = os.path.join(FIXTURE_SAVES_DIR, name,
                                              "Parsek", "Recordings")
                self.assertTrue(os.path.isdir(recordings_dir), name)
                authoritative = [f for f in os.listdir(recordings_dir)
                                 if not f.endswith(".txt")]
                self.assertGreaterEqual(len(authoritative),
                                        want["minAuthoritativeSidecars"], name)
                for rid in want["recordingIds"]:
                    prec = os.path.join(recordings_dir, rid + ".prec")
                    self.assertTrue(os.path.isfile(prec),
                                    "%s: %s.prec missing" % (name, rid))
                    self.assertGreater(os.path.getsize(prec), 0,
                                       "%s: %s.prec is empty" % (name, rid))
                text = _read(path)
                gens = set(re.findall(
                    r"recordingSchemaGeneration = (\d+)", text))
                # A fixture may hold a tree stamped with ANOTHER generation on
                # purpose (the inert-tree hosts); it names each such tree, and every
                # other stamp in the file must still be the current generation.
                other = want.get("otherGenerationTrees", {})
                self.assertEqual(
                    {str(want["schemaGeneration"])} | {str(g) for g in other.values()},
                    gens, "%s: schema generations drifted" % name)
                tree_gens = {t.tree_id: t.schema_generation for t in snap.trees}
                for tree_id, gen in sorted(other.items()):
                    self.assertNotEqual(want["schemaGeneration"], gen, name)
                    self.assertEqual(gen, tree_gens.get(tree_id),
                                     "%s: tree %s generation" % (name, tree_id))
                for tree_id, gen in sorted(tree_gens.items()):
                    if tree_id not in other:
                        self.assertEqual(want["schemaGeneration"], gen,
                                         "%s: tree %s generation" % (name, tree_id))
                # The numeric constant is defined on RecordingSchema;
                # RecordingStore only forwards it by name, so the literal
                # lives in exactly one file and this is it.
                schema_cs = os.path.join(
                    os.path.dirname(os.path.abspath(__file__)), "..", "..",
                    "Source", "Parsek", "Recording", "RecordingSchema.cs")
                with open(schema_cs, encoding="utf-8") as fh:
                    src = fh.read()
                m = re.search(
                    r"CurrentRecordingSchemaGeneration\s*=\s*(\d+)", src)
                self.assertIsNotNone(
                    m, "schema-generation constant moved out of RecordingSchema.cs")
                self.assertEqual(
                    want["schemaGeneration"], int(m.group(1)),
                    "%s: RecordingSchema.CurrentRecordingSchemaGeneration "
                    "no longer accepts this fixture's recordings - the "
                    "fixture must be re-harvested at the new generation "
                    "(or the consumer lane silently tests nothing)" % name)

    def test_every_persistent_sfs_parses_with_pinned_counts(self):
        for name, has_scenario in sorted(self.EXPECTED_SCENARIO_PRESENCE.items()):
            path = os.path.join(FIXTURE_SAVES_DIR, name, "persistent.sfs")
            snap = _committed_snapshot(path)
            with self.subTest(fixture=name):
                self.assertTrue(snap.parsed, "%s: %s" % (name, snap.error))
                self.assertEqual(has_scenario, snap.scenario_found, name)
                self.assertEqual(0, len(snap.trees), name)
                self.assertEqual(0, len(snap.supersedes), name)
                self.assertEqual(0, len(snap.tombstones), name)
                self.assertEqual(0, len(snap.rewind_points), name)
                self.assertEqual(0, len(snap.rewind_retirements), name)
                # A PAD / CRAFT fixture must carry NO route surface either. A
                # spliced-in inert ParsekScenario node has nothing to hold one,
                # so a non-zero here means the fixture was derived from a save
                # with route state and the derivation did not strip it.
                self.assertEqual(NO_ROUTES_FACET,
                                 saveparse.observed_routes_facets(snap), name)

    def test_no_fixture_commits_a_quicksave(self):
        # Was `test_quicksave_sidecars_parse_too`, which asserted that the
        # quicksave.sfs committed by b1-pad-craft / b2-lko-craft / gloops-airshow
        # parsed and held zero trees. That test was self-referential: it existed
        # because the files existed, and asserted nothing any scenario needs.
        #
        # The files were pre-convention harvest exhaust - each a near-copy of its
        # own fixture's persistent.sfs (differing by 73 / 467 / 41 lines), 23,931
        # lines over 6 files. Nothing reads them: no spec names one, no seam verb
        # quickloads, and every in-game TriggerQuickload call site quicksaves to a
        # NAMED test slot first, never the default "quicksave" slot.
        # `harvest_bdock_station.py` already prunes "the stale quicksave.*" when
        # normalizing a produced save (design-autotest-bdock-missions.md:186), so
        # every fixture forged after that convention carries none; these three were
        # the holdouts. This cell now pins the convention instead of the exhaust.
        offenders = []
        for name in sorted(os.listdir(FIXTURE_SAVES_DIR)):
            fixture = os.path.join(FIXTURE_SAVES_DIR, name)
            if not os.path.isdir(fixture):
                continue
            offenders.extend("%s/%s" % (name, f) for f in sorted(os.listdir(fixture))
                             if f.startswith("quicksave."))
        self.assertEqual([], offenders,
                         "committed quicksave.* is harvest exhaust nothing reads; "
                         "harvest_bdock_station.py prunes it")

    def test_observed_facets_for_a_fixture_are_all_zero(self):
        snap = saveparse.parse_parsek_scenario(
            _read(os.path.join(FIXTURE_SAVES_DIR, "gloops-airshow", "persistent.sfs")))
        obs = saveparse.observed_structure_facets(snap)
        self.assertEqual({"supersedeRows": 0, "tombstones": 0, "rewindPoints": 0,
                          "rewindRetirements": 0},
                         obs["rewind"])
        self.assertEqual(
            {"trees": 0, "committedTrees": 0, "recordings": 0,
             "terminalStates": {}, "branchPoints": {},
             "treeNodes": 0, "inFlightCopyTrees": 0,
             "duplicateRecordingIds": [], "ghostChainNodes": 0,
             # The vessel census is NOT a Parsek surface: the host save's own craft
             # counts, and no committed recording means no spawned vessel.
             "spawnedVessels": 0, "vesselNames": {"mk1-capsule": 1},
             "recordingNames": {},
             # The host save's own untracked asteroid, parked around the Sun.
             "spaceObjectParts": {"Ast. VPA-167": 1},
             "spaceObjectSeeds": {"1594241639": 1},
             # The capsule's pilot.
             "crewAboard": {"Jebediah Kerman": 1},
             # Recorded long before looped station dock step 4.
             "foreignAnchors": 0},
            obs["recordings"]["structure"])

    def test_no_committed_fixture_persists_ghost_chain_state(self):
        """Ghost chains are re-derived on every flight load, never saved. Every
        committed fixture's persistent.sfs reads zero on the tripwire - including the
        ones carrying the crew-slot CHAIN_ENTRY node, which the name set excludes."""
        readings = {}
        for name in sorted(os.listdir(FIXTURE_SAVES_DIR)):
            path = os.path.join(FIXTURE_SAVES_DIR, name, "persistent.sfs")
            if not os.path.isfile(path):
                continue
            snap = _committed_snapshot(path)
            if snap.parsed and snap.scenario_found:
                readings[name] = snap.ghost_chain_nodes
        self.assertTrue(readings)
        self.assertEqual({}, {k: v for k, v in readings.items() if v})

    def test_ghost_chain_tripwire_counts_named_nodes_at_any_depth(self):
        text = "\n".join([
            "GAME", "{", "\tSCENARIO", "\t{", "\t\tname = ParsekScenario",
            "\t\tGHOST_CHAINS", "\t\t{", "\t\t\tGHOST_CHAIN", "\t\t\t{",
            "\t\t\t\tCHAIN_LINK", "\t\t\t\t{", "\t\t\t\t}", "\t\t\t}",
            "\t\t}", "\t\tKERBALS", "\t\t{", "\t\t\tCHAIN_ENTRY", "\t\t\t{",
            "\t\t\t}", "\t\t}", "\t}", "}", ""])
        snap = saveparse.parse_parsek_scenario(text)
        self.assertTrue(snap.parsed, snap.error)
        self.assertEqual(3, snap.ghost_chain_nodes)
        exp = {"recordings": {"structure": {"gating": True,
                                            "ghostChainNodes": {"max": 0}}}}
        self.assertEqual([], saveparse.validate_structure_expectations(
            exp["recordings"]["structure"]))
        r = saveparse.evaluate_save_structure(exp, snap)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertEqual(("recordings.structure.ghostChainNodes 3 > max 0",),
                         r.mismatches)


class VesselCensusFacetTests(unittest.TestCase):
    """The loop-first-run-is-real census (D18): `spawnedVessels` counts FLIGHTSTATE
    vessels behind COMMITTED recordings' spawnedPid, `vesselNames` counts every
    non-SpaceObject vessel by name."""

    @staticmethod
    def _save(spawned_pid, tree_marker, vessels):
        lines = ["GAME", "{", "\tFLIGHTSTATE", "\t{"]
        for name, vtype, pid in vessels:
            lines += ["\t\tVESSEL", "\t\t{", "\t\t\tname = %s" % name,
                      "\t\t\ttype = %s" % vtype, "\t\t\tpersistentId = %d" % pid,
                      "\t\t}"]
        lines += ["\t}", "\tSCENARIO", "\t{", "\t\tname = ParsekScenario",
                  "\t\tRECORDING_TREE", "\t\t{", "\t\t\tid = t1"]
        if tree_marker:
            lines.append("\t\t\t%s = True" % tree_marker)
        lines += ["\t\t\tRECORDING", "\t\t\t{", "\t\t\t\trecordingId = r1",
                  "\t\t\t\tspawnedPid = %d" % spawned_pid, "\t\t\t}",
                  "\t\t}", "\t}", "}", ""]
        return "\n".join(lines)

    def test_one_real_vessel_behind_the_spawn(self):
        snap = saveparse.parse_parsek_scenario(self._save(
            42, None, [("Ast. ABC-123", "SpaceObject", 7), ("Rig", "Probe", 42)]))
        self.assertTrue(snap.parsed, snap.error)
        obs = saveparse.observed_structure_facets(snap)["recordings"]["structure"]
        self.assertEqual(1, obs["spawnedVessels"])
        self.assertEqual({"Rig": 1}, obs["vesselNames"])

    def test_duplicate_under_a_fresh_pid_reds_only_the_name_window(self):
        # The second copy took a new pid: the recording points at it, the old copy
        # is an orphan. The pid facet still reads 1; the name census reads 2.
        snap = saveparse.parse_parsek_scenario(self._save(
            43, None, [("Rig", "Probe", 42), ("Rig", "Probe", 43)]))
        exp = {"recordings": {"structure": {
            "gating": True, "spawnedVessels": 1, "vesselNames": {"Rig": 1}}}}
        self.assertEqual([], saveparse.validate_structure_expectations(
            exp["recordings"]["structure"]))
        r = saveparse.evaluate_save_structure(exp, snap)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertEqual(("recordings.structure.vesselNames.Rig 2 != 1",), r.mismatches)

    def test_stripped_and_never_respawned_reads_zero(self):
        snap = saveparse.parse_parsek_scenario(self._save(42, None, []))
        obs = saveparse.observed_structure_facets(snap)["recordings"]["structure"]
        self.assertEqual(0, obs["spawnedVessels"])
        r = saveparse.evaluate_save_structure(
            {"recordings": {"structure": {"gating": True, "spawnedVessels": 1,
                                          "vesselNames": {"Rig": 1}}}}, snap)
        self.assertEqual(("recordings.structure.spawnedVessels 0 != 1",
                          "recordings.structure.vesselNames.Rig 0 != 1"), r.mismatches)

    def test_only_committed_trees_and_nonzero_pids_count(self):
        # An ACTIVE (in-flight) tree's recording is not a committed spawn, and a
        # spawnedPid of 0 means "not spawned", never "the vessel with pid 0".
        active = saveparse.parse_parsek_scenario(self._save(
            42, "isActive", [("Rig", "Probe", 42)]))
        self.assertEqual(0, saveparse.spawned_vessel_count(active))
        unspawned = saveparse.parse_parsek_scenario(self._save(
            0, None, [("Rig", "Probe", 0)]))
        self.assertEqual(0, saveparse.spawned_vessel_count(unspawned))

    def test_vessel_names_shape_is_validated(self):
        self.assertTrue(saveparse.validate_structure_expectations(
            {"vesselNames": 1}))
        self.assertTrue(saveparse.validate_structure_expectations(
            {"vesselNames": {"Rig": "one"}}))
        self.assertEqual([], saveparse.validate_structure_expectations(
            {"vesselNames": {"Logi Cargo Rig": {"min": 1, "max": 1}}}))


class RecordingNameCensusFacetTests(unittest.TestCase):
    """The vessel-names census of the committed legs: `recordingNames` counts every
    RECORDING of a COMMITTED tree by its displayed name (the covering VESSEL_NAMES
    decision, else its recorded `vesselName`); an active tree is left out."""

    @staticmethod
    def _save(trees):
        lines = ["GAME", "{", "\tSCENARIO", "\t{", "\t\tname = ParsekScenario"]
        for tree_id, marker, names in trees:
            lines += ["\t\tRECORDING_TREE", "\t\t{", "\t\t\tid = %s" % tree_id]
            if marker:
                lines.append("\t\t\t%s = True" % marker)
            for i, name in enumerate(names):
                lines += ["\t\t\tRECORDING", "\t\t\t{",
                          "\t\t\t\trecordingId = %s-r%d" % (tree_id, i),
                          "\t\t\t\tvesselName = %s" % name, "\t\t\t}"]
            lines.append("\t\t}")
        lines += ["\t}", "}", ""]
        return "\n".join(lines)

    def test_counts_committed_legs_by_name_and_skips_the_active_tree(self):
        snap = saveparse.parse_parsek_scenario(self._save([
            ("t1", None, ["VN1 Charlie", "VN1 Charlie", "VN1 Alpha Probe"]),
            ("t2", "isActive", ["VN1 Charlie", "GS1 Auto-Chute Booster"]),
        ]))
        self.assertTrue(snap.parsed, snap.error)
        obs = saveparse.observed_structure_facets(snap)["recordings"]["structure"]
        self.assertEqual({"VN1 Charlie": 2, "VN1 Alpha Probe": 1}, obs["recordingNames"])
        self.assertEqual(obs["recordingNames"], saveparse.recording_name_counts(snap))

    def test_an_old_name_left_on_a_leg_reds_its_zero_window(self):
        snap = saveparse.parse_parsek_scenario(self._save([
            ("t1", None, ["VN1 Charlie", "GS1 Auto-Chute Booster"]),
        ]))
        exp = {"recordings": {"structure": {
            "gating": True,
            "recordingNames": {"VN1 Charlie": {"min": 2}, "GS1 Auto-Chute Booster": {"max": 0}}}}}
        self.assertEqual([], saveparse.validate_structure_expectations(
            exp["recordings"]["structure"]))
        r = saveparse.evaluate_save_structure(exp, snap)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertEqual(("recordings.structure.recordingNames.VN1 Charlie 1 < min 2",
                          "recordings.structure.recordingNames.GS1 Auto-Chute Booster 1 > max 0"),
                         r.mismatches)

    def test_a_names_only_block_is_not_warned_as_empty(self):
        # A structure block whose only windows are name censuses still asserts something.
        for key in ("vesselNames", "recordingNames"):
            with self.subTest(key=key):
                self.assertEqual([], saveparse.save_structure_expectation_warnings(
                    {"recordings": {"structure": {"gating": False, key: {"VN": {"min": 1}}}}}))

    @staticmethod
    def _with_names(save_text, decisions):
        # Splice a VESSEL_NAMES node (seq, name, covered ids) into the scenario.
        lines = ["\t\tVESSEL_NAMES", "\t\t{"]
        for seq, name, covered in decisions:
            lines += ["\t\t\tDECISION", "\t\t\t{", "\t\t\t\tseq = %d" % seq,
                      "\t\t\t\tname = %s" % name]
            lines += ["\t\t\t\tcovered = %s" % c for c in covered]
            lines.append("\t\t\t}")
        lines.append("\t\t}")
        head, tail = save_text.rsplit("\t}\n}", 1)
        return head + "\n".join(lines) + "\n\t}\n}" + tail

    def test_a_covered_leg_counts_under_its_decision_name_not_its_recorded_name(self):
        # Owner ruling 10: the RECORDING keeps the name it was recorded with; the census
        # counts the name Parsek shows, the covering decision's.
        text = self._with_names(self._save([
            ("t1", None, ["VN1 Alpha", "VN1 Alpha", "VN1 Alpha Probe"]),
        ]), [(1, "VN1 Charlie", ["t1-r0", "t1-r1"])])
        snap = saveparse.parse_parsek_scenario(text)
        self.assertTrue(snap.parsed, snap.error)
        self.assertEqual((("t1-r0", "VN1 Charlie"), ("t1-r1", "VN1 Charlie")),
                         snap.vessel_name_cover)
        self.assertEqual({"VN1 Charlie": 2, "VN1 Alpha Probe": 1},
                         saveparse.recording_name_counts(snap))
        self.assertEqual("VN1 Alpha", snap.trees[0].recordings[0].vessel_name)

    def test_the_latest_decision_wins_and_a_blank_decision_is_ignored(self):
        text = self._with_names(self._save([("t1", None, ["A", "B"])]),
                                [(5, "Late", ["t1-r0"]), (2, "Early", ["t1-r0", "t1-r1"]),
                                 (9, "", ["t1-r1"])])
        snap = saveparse.parse_parsek_scenario(text)
        self.assertEqual({"Late": 1, "Early": 1}, saveparse.recording_name_counts(snap))

    def test_no_vessel_names_node_counts_the_recorded_names(self):
        snap = saveparse.parse_parsek_scenario(self._save([("t1", None, ["A", "A"])]))
        self.assertEqual((), snap.vessel_name_cover)
        self.assertEqual({"A": 2}, saveparse.recording_name_counts(snap))

    def test_recording_names_shape_is_validated(self):
        self.assertTrue(saveparse.validate_structure_expectations({"recordingNames": 1}))
        self.assertTrue(saveparse.validate_structure_expectations(
            {"recordingNames": {"VN": "one"}}))
        self.assertEqual([], saveparse.validate_structure_expectations(
            {"recordingNames": {"VN1 Alpha Probe": {"min": 1}}}))


class CrewAboardCensusFacetTests(unittest.TestCase):
    """The one-kerbal census: `crewAboard` counts FLIGHTSTATE vessels per seated
    kerbal (each PART's `crew` values), a kerbal once per vessel. RSQ-1 / RSQ-2 pin a
    rescued kerbal to one vessel: a stranded pod regenerated twice reads 2."""

    @staticmethod
    def _save(vessels):
        lines = ["GAME", "{", "\tFLIGHTSTATE", "\t{"]
        for name, vtype, parts in vessels:
            lines += ["\t\tVESSEL", "\t\t{", "\t\t\tname = %s" % name,
                      "\t\t\ttype = %s" % vtype, "\t\t\tpersistentId = 1"]
            for part, crew in parts:
                lines += ["\t\t\tPART", "\t\t\t{", "\t\t\t\tname = %s" % part]
                lines += ["\t\t\t\tcrew = %s" % c for c in crew]
                lines.append("\t\t\t}")
            lines.append("\t\t}")
        lines += ["\t}", "\tSCENARIO", "\t{", "\t\tname = ParsekScenario", "\t}",
                  "}", ""]
        return "\n".join(lines)

    def _obs(self, vessels):
        snap = saveparse.parse_parsek_scenario(self._save(vessels))
        self.assertTrue(snap.parsed, snap.error)
        obs = saveparse.observed_structure_facets(snap)["recordings"]["structure"]
        self.assertEqual(obs["crewAboard"], saveparse.crew_aboard_counts(snap))
        return snap, obs["crewAboard"]

    def test_a_kerbal_counts_once_per_vessel_whatever_part_he_sits_in(self):
        _snap, obs = self._obs([
            ("Rayvan's Capsule", "Ship", [("mk1pod.v2", ["Rayvan Kerman"])]),
            ("Station", "Station", [("mk1pod.v2", ["Jebediah Kerman", "Bill Kerman"]),
                                    ("crewCabin", ["Bob Kerman"])]),
            ("Debris", "Debris", [("fuelTank", [])]),
            ("Ast. VPA-167", "SpaceObject", [("PotatoRoid", [])])])
        self.assertEqual({"Rayvan Kerman": 1, "Jebediah Kerman": 1, "Bill Kerman": 1,
                          "Bob Kerman": 1}, obs)

    def test_a_second_pod_for_the_same_kerbal_reds_the_one_vessel_window(self):
        snap, obs = self._obs([
            ("Rayvan's Capsule", "Ship", [("mk1pod.v2", ["Rayvan Kerman"])]),
            ("Rayvan's Capsule", "Ship", [("mk1pod.v2", ["Rayvan Kerman"])])])
        self.assertEqual({"Rayvan Kerman": 2}, obs)
        exp = {"recordings": {"structure": {
            "gating": True, "crewAboard": {"Rayvan Kerman": 1}}}}
        self.assertEqual([], saveparse.validate_structure_expectations(
            exp["recordings"]["structure"]))
        r = saveparse.evaluate_save_structure(exp, snap)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertEqual(("recordings.structure.crewAboard.Rayvan Kerman 2 != 1",),
                         r.mismatches)

    def test_a_kerbal_aboard_no_vessel_reds_the_one_vessel_window(self):
        snap, obs = self._obs([("Debris", "Debris", [("fuelTank", [])])])
        self.assertEqual({}, obs)
        exp = {"recordings": {"structure": {
            "gating": True, "crewAboard": {"Rayvan Kerman": 1}}}}
        r = saveparse.evaluate_save_structure(exp, snap)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)

    def test_one_pod_passes_and_report_only_never_fails(self):
        snap, _obs = self._obs([
            ("Rayvan's Capsule", "Ship", [("mk1pod.v2", ["Rayvan Kerman"])])])
        exp = {"recordings": {"structure": {
            "gating": True, "crewAboard": {"Rayvan Kerman": 1}}}}
        self.assertEqual(saveparse.STATUS_PASS,
                         saveparse.evaluate_save_structure(exp, snap).status)
        twice, _ = self._obs([
            ("A", "Ship", [("mk1pod.v2", ["Rayvan Kerman"])]),
            ("B", "Ship", [("mk1pod.v2", ["Rayvan Kerman"])])])
        report = {"recordings": {"structure": {"crewAboard": {"Rayvan Kerman": 1}}}}
        self.assertEqual(saveparse.STATUS_REPORT,
                         saveparse.evaluate_save_structure(report, twice).status)

    def test_shape_validation(self):
        self.assertTrue(saveparse.validate_structure_expectations({"crewAboard": 1}))
        self.assertTrue(saveparse.validate_structure_expectations(
            {"crewAboard": {"Rayvan Kerman": "one"}}))
        self.assertEqual([], saveparse.validate_structure_expectations(
            {"crewAboard": {"Rayvan Kerman": {"min": 1, "max": 1}}}))


class SpaceObjectPartCensusFacetTests(unittest.TestCase):
    """The one-rock census: `spaceObjectParts` counts asteroid / comet PARTs across
    FLIGHTSTATE per rock name, wherever the part sits (a free rock or a ship that
    grabbed it). The module's name field wins; a module-less rock is named by its
    SpaceObject vessel; a module-less rock inside a ship reads `<unnamed>`."""

    @staticmethod
    def _save(vessels):
        lines = ["GAME", "{", "\tFLIGHTSTATE", "\t{"]
        for name, vtype, parts in vessels:
            lines += ["\t\tVESSEL", "\t\t{", "\t\t\tname = %s" % name,
                      "\t\t\ttype = %s" % vtype, "\t\t\tpersistentId = 1"]
            for part, module in parts:
                lines += ["\t\t\tPART", "\t\t\t{", "\t\t\t\tname = %s" % part]
                if module is not None:
                    lines += ["\t\t\t\tMODULE", "\t\t\t\t{",
                              "\t\t\t\t\tname = %s" % module[0],
                              "\t\t\t\t\t%s = %s" % (module[1], module[2]),
                              "\t\t\t\t}"]
                lines.append("\t\t\t}")
            lines.append("\t\t}")
        lines += ["\t}", "\tSCENARIO", "\t{", "\t\tname = ParsekScenario", "\t}",
                  "}", ""]
        return "\n".join(lines)

    def _obs(self, vessels):
        snap = saveparse.parse_parsek_scenario(self._save(vessels))
        self.assertTrue(snap.parsed, snap.error)
        obs = saveparse.observed_structure_facets(snap)["recordings"]["structure"]
        self.assertEqual(obs["spaceObjectParts"], saveparse.space_object_part_counts(snap))
        return snap, obs["spaceObjectParts"]

    def test_free_module_less_rocks_are_named_by_their_vessel(self):
        _snap, obs = self._obs([
            ("Ast. VPA-167", "SpaceObject", [("PotatoRoid", None)]),
            ("UnknownComet", "SpaceObject", [("PotatoComet", None)]),
            ("AST Klaw", "Probe", [("probeCoreOcto.v2", None), ("GrapplingDevice", None)])])
        self.assertEqual({"Ast. VPA-167": 1, "UnknownComet": 1}, obs)

    def test_a_grabbed_rock_counts_inside_the_ship_by_its_module_name(self):
        _snap, obs = self._obs([
            ("AST Klaw", "Probe", [("probeCoreOcto.v2", None), ("GrapplingDevice", None),
                                   ("PotatoRoid", ("ModuleAsteroid", "AsteroidName",
                                                   "Ast. VPA-167"))]),
            ("UnknownComet", "SpaceObject",
             [("PotatoComet", ("ModuleComet", "CometName", "C-2026 X"))])])
        self.assertEqual({"Ast. VPA-167": 1, "C-2026 X": 1}, obs)

    def test_a_second_copy_reds_the_one_rock_window(self):
        # The rock held by the ship AND left free as its own vessel: two copies.
        snap, obs = self._obs([
            ("AST Klaw", "Probe", [("PotatoRoid", ("ModuleAsteroid", "AsteroidName",
                                                   "Ast. VPA-167"))]),
            ("Ast. VPA-167", "SpaceObject", [("PotatoRoid", None)]),
            ("Ast. NEW-001", "SpaceObject", [("PotatoRoid", None)])])
        self.assertEqual({"Ast. VPA-167": 2, "Ast. NEW-001": 1}, obs)
        exp = {"recordings": {"structure": {
            "gating": True, "spaceObjectParts": {"Ast. VPA-167": 1}}}}
        self.assertEqual([], saveparse.validate_structure_expectations(
            exp["recordings"]["structure"]))
        r = saveparse.evaluate_save_structure(exp, snap)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertEqual(("recordings.structure.spaceObjectParts.Ast. VPA-167 2 != 1",),
                         r.mismatches)

    def test_a_second_comet_of_the_same_name_is_another_seed(self):
        # COM-1's flight 2026-12-25_1809: stock spawned an `UnknownComet` of its own.
        grabbed = ("AST Klaw", "Probe", [("PotatoComet", ("ModuleComet", "seed", "1197974246"))])
        spawned = ("UnknownComet", "SpaceObject", [("PotatoComet", ("ModuleComet", "seed", "183550753"))])
        copy = ("UnknownComet", "SpaceObject", [("PotatoComet", ("ModuleComet", "seed", "1197974246"))])
        exp = {"recordings": {"structure": {"gating": True, "spaceObjectSeeds": {"1197974246": 1}}}}
        self.assertEqual([], saveparse.validate_structure_expectations(exp["recordings"]["structure"]))
        snap, _obs = self._obs([grabbed, spawned])
        self.assertEqual({"1197974246": 1, "183550753": 1}, saveparse.space_object_seed_counts(snap))
        self.assertEqual((), saveparse.evaluate_save_structure(exp, snap).mismatches)
        snap, _obs = self._obs([grabbed, spawned, copy])
        self.assertEqual(("recordings.structure.spaceObjectSeeds.1197974246 2 != 1",),
                         saveparse.evaluate_save_structure(exp, snap).mismatches)

    def test_a_never_loaded_rock_is_seeded_by_its_part_uid(self):
        snap = saveparse.parse_parsek_scenario(
            _read(os.path.join(FIXTURE_SAVES_DIR, "com-klaw-lko", "persistent.sfs")))
        self.assertEqual({"1197974246": 1}, saveparse.space_object_seed_counts(snap))

    def test_a_module_less_rock_inside_a_ship_reads_unnamed(self):
        _snap, obs = self._obs([
            ("AST Klaw", "Probe", [("PotatoRoid", None)]),
            ("AST Klaw 2", "Probe", [("PotatoRoid", ("ModuleAsteroid", "AsteroidName", ""))])])
        self.assertEqual({saveparse.UNNAMED_ROCK_PART: 2}, obs)

    def test_shape_validation_and_names_only_block(self):
        self.assertTrue(saveparse.validate_structure_expectations({"spaceObjectParts": 1}))
        self.assertTrue(saveparse.validate_structure_expectations(
            {"spaceObjectParts": {"Ast. VPA-167": "one"}}))
        self.assertEqual([], saveparse.validate_structure_expectations(
            {"spaceObjectParts": {"Ast. VPA-167": {"min": 1, "max": 1}}}))
        self.assertEqual([], saveparse.save_structure_expectation_warnings(
            {"recordings": {"structure": {"gating": False,
                                          "spaceObjectParts": {"Ast. VPA-167": 1}}}}))

    def test_every_klaw_fixture_reads_one_rock(self):
        for fixture, rock in (("ast-klaw-lko", "Ast. VPA-167"), ("com-klaw-lko", "UnknownComet"),
                              ("ast-miner-lko", "Ast. VPA-167"),
                              ("ast-mothership-lko", "Ast. VPA-167")):
            snap = saveparse.parse_parsek_scenario(
                _read(os.path.join(FIXTURE_SAVES_DIR, fixture, "persistent.sfs")))
            self.assertEqual({rock: 1}, saveparse.space_object_part_counts(snap), fixture)


class SpecSurfaceValidationTests(unittest.TestCase):
    """The [expectations.rewind] / [expectations.recordings.structure] spec
    surfaces: malformed windows are pre-launch rejections, never blocks that
    silently evaluate as no-ops."""

    def test_none_and_good_shapes_validate(self):
        self.assertEqual([], saveparse.validate_rewind_expectations(None))
        self.assertEqual([], saveparse.validate_rewind_expectations(
            {"supersedeRows": {"max": 0}, "tombstones": {"max": 0}}))
        self.assertEqual([], saveparse.validate_rewind_expectations(
            {"gating": True, "supersedeRows": 1, "rewindPoints": {"min": 1, "max": 2}}))
        self.assertEqual([], saveparse.validate_structure_expectations(
            {"trees": {"min": 1, "max": 1},
             "terminalStates": {"Destroyed": {"max": 0}},
             "branchPoints": {"VesselSwitchContinuation": 1}}))

    def test_s41_committed_block_shape_validates(self):
        # The exact block S4.1-rewind-merge declares today - it MUST keep
        # validating (verdict neutrality: the spec is untouched by M-C2).
        self.assertEqual([], saveparse.validate_rewind_expectations(
            {"supersedeRows": {"max": 0}, "tombstones": {"max": 0}}))

    def test_unknown_keys_rejected(self):
        errs = saveparse.validate_rewind_expectations({"supersedes": {"max": 0}})
        self.assertEqual(1, len(errs))
        self.assertIn("unknown key", errs[0])
        errs = saveparse.validate_structure_expectations({"branchpoints": {}})
        self.assertTrue(errs)

    def test_bad_windows_rejected(self):
        for bad in (-1, "x", True, {}, {"min": -1}, {"min": 2, "max": 1},
                    {"min": 1.5}, {"lo": 1}):
            with self.subTest(window=bad):
                self.assertTrue(saveparse.validate_rewind_expectations(
                    {"supersedeRows": bad}), bad)

    def test_bad_enum_names_rejected(self):
        errs = saveparse.validate_structure_expectations(
            {"terminalStates": {"Exploded": 1}})
        self.assertTrue(any("unknown name" in e for e in errs))
        errs = saveparse.validate_structure_expectations(
            {"branchPoints": {"Switch": {"max": 0}}})
        self.assertTrue(any("unknown name" in e for e in errs))

    def test_non_bool_gating_rejected(self):
        errs = saveparse.validate_rewind_expectations({"gating": "true"})
        self.assertTrue(any("gating" in e for e in errs))
        errs = saveparse.validate_structure_expectations({"gating": 1})
        self.assertTrue(any("gating" in e for e in errs))

    def test_armed_empty_block_rejected(self):
        # Adversarial-review finding 4: gating = true with zero assertion keys
        # is a gate the author believes is on and that can never red - the
        # exact failure _validate_window refuses one level down.
        errs = saveparse.validate_rewind_expectations({"gating": True})
        self.assertTrue(any("gates nothing" in e for e in errs))
        errs = saveparse.validate_structure_expectations({"gating": True})
        self.assertTrue(any("gates nothing" in e for e in errs))
        # gating = false with no assertions is NOT an error (warned instead).
        self.assertEqual([], saveparse.validate_rewind_expectations({"gating": False}))

    def test_declared_empty_block_warns(self):
        warns = saveparse.save_structure_expectation_warnings(
            {"rewind": {}, "recordings": {"structure": {"gating": False}}})
        self.assertEqual(2, len(warns))
        self.assertTrue(all("reports nothing and gates nothing" in w for w in warns))
        self.assertEqual([], saveparse.save_structure_expectation_warnings(
            {"rewind": {"supersedeRows": {"max": 0}}}))
        self.assertEqual([], saveparse.save_structure_expectation_warnings(None))

    def test_non_table_blocks_rejected(self):
        self.assertTrue(saveparse.validate_rewind_expectations("nope"))
        self.assertTrue(saveparse.validate_structure_expectations([1]))


class EvaluateSaveStructureTests(unittest.TestCase):
    """The verifier decision: REPORT-only by default (verdict neutrality),
    PASS/FAIL only under the opt-in gating key."""

    @classmethod
    def setUpClass(cls):
        cls.snap = saveparse.parse_parsek_scenario(B9_MERGED_SFS)

    def test_default_is_report_even_on_mismatch(self):
        # S4.1's committed shape (max = 0) against a save that HAS a supersede
        # row: mismatches recorded, status stays REPORT, verdict untouched.
        exp = {"rewind": {"supersedeRows": {"max": 0}, "tombstones": {"max": 0}}}
        r = saveparse.evaluate_save_structure(exp, self.snap)
        self.assertEqual(saveparse.STATUS_REPORT, r.status)
        self.assertFalse(r.gating)
        self.assertEqual(2, len(r.mismatches))
        self.assertIn("rewind.supersedeRows 1 > max 0", r.mismatches)
        self.assertIn("rewind.tombstones 1 > max 0", r.mismatches)
        self.assertEqual(("rewind",), r.blocks)

    def test_gating_pass_and_fail(self):
        good = {"rewind": {"gating": True, "supersedeRows": 1, "tombstones": {"min": 1},
                           "rewindPoints": {"min": 1, "max": 1}}}
        r = saveparse.evaluate_save_structure(good, self.snap)
        self.assertEqual(saveparse.STATUS_PASS, r.status)
        self.assertTrue(r.gating)
        self.assertEqual((), r.mismatches)

        bad = {"rewind": {"gating": True, "supersedeRows": 2}}
        r = saveparse.evaluate_save_structure(bad, self.snap)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertEqual(("rewind.supersedeRows 1 != 2",), r.mismatches)

    def test_structure_block_windows_and_buckets(self):
        exp = {"recordings": {
            "count": {"min": 1},  # verifier-7 key, ignored here
            "structure": {
                "trees": 1, "committedTrees": {"min": 1}, "recordings": {"min": 4, "max": 4},
                "terminalStates": {"Destroyed": 2, "Recovered": {"max": 0}},
                "branchPoints": {"Undock": 1, "VesselSwitchContinuation": {"min": 1}},
            }}}
        r = saveparse.evaluate_save_structure(exp, self.snap)
        self.assertEqual((), r.mismatches)
        self.assertEqual(("recordings.structure",), r.blocks)

        exp["recordings"]["structure"]["branchPoints"]["Breakup"] = {"min": 1}
        r = saveparse.evaluate_save_structure(exp, self.snap)
        self.assertEqual(
            ("recordings.structure.branchPoints.Breakup 0 < min 1",), r.mismatches)

    def test_gating_in_either_block_arms(self):
        exp = {"recordings": {"structure": {"gating": True, "trees": 1}}}
        r = saveparse.evaluate_save_structure(exp, self.snap)
        self.assertTrue(r.gating)
        self.assertEqual(saveparse.STATUS_PASS, r.status)
        self.assertTrue(saveparse.gating_armed(exp))
        self.assertFalse(saveparse.gating_armed(
            {"rewind": {"supersedeRows": {"max": 0}}}))
        self.assertFalse(saveparse.gating_armed(None))

    def test_missing_save_with_block_is_a_named_mismatch(self):
        exp = {"rewind": {"gating": True, "supersedeRows": {"max": 0}}}
        r = saveparse.evaluate_save_structure(exp, None)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertIn("save unreadable: missing persistent.sfs", r.mismatches[0])
        self.assertEqual({}, r.observed)

    def test_missing_save_without_block_is_empty_report(self):
        r = saveparse.evaluate_save_structure({}, None)
        self.assertEqual(saveparse.STATUS_REPORT, r.status)
        self.assertEqual((), r.mismatches)
        self.assertEqual((), r.blocks)
        self.assertEqual({}, r.observed)

    def test_observed_facets_ride_every_result(self):
        r = saveparse.evaluate_save_structure({}, self.snap)
        self.assertEqual(1, r.observed["rewind"]["supersedeRows"])
        self.assertEqual(saveparse.STATUS_REPORT, r.status)

    def test_scenarioless_save_with_a_block_is_a_named_mismatch(self):
        # Adversarial-review finding 2: ParsekScenario is AddToAllGames, so a
        # PRODUCED save without the node means Parsek never loaded (wrong DLL,
        # MM failure, load exception) - structurally indistinguishable from
        # "Parsek wrote zero rows" without this check. A declared block must
        # therefore raise a named mismatch, never a green all-zero read.
        snap = saveparse.parse_parsek_scenario("GAME\n{\n\tversion = 1\n}\n")
        r = saveparse.evaluate_save_structure(
            {"rewind": {"gating": True, "supersedeRows": {"max": 0}}}, snap)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertIn("no ParsekScenario node", r.mismatches[0])
        self.assertIs(False, r.scenario_found)
        # No block declared: same save degrades to an empty REPORT row (the
        # fresh-* templates legitimately lack the node).
        r = saveparse.evaluate_save_structure({}, snap)
        self.assertEqual(saveparse.STATUS_REPORT, r.status)
        self.assertEqual((), r.mismatches)

    def test_gating_is_per_block(self):
        # Adversarial-review finding 3: the key lives INSIDE each block, so it
        # must arm only that block. Arming the proven rewind block while the
        # exploratory structure block still mismatches -> PASS, with the
        # structure mismatch recorded report-only.
        exp = {
            "rewind": {"gating": True, "supersedeRows": 1, "tombstones": 1},
            "recordings": {"structure": {"trees": 99}},
        }
        r = saveparse.evaluate_save_structure(exp, self.snap)
        self.assertEqual(saveparse.STATUS_PASS, r.status)
        self.assertTrue(r.gating)
        self.assertEqual(("rewind",), r.armed_blocks)
        self.assertEqual(("recordings.structure.trees 1 != 99",), r.mismatches)
        self.assertEqual((), r.armed_mismatches)
        # Mirror image: structure armed, rewind mismatching report-only.
        exp = {
            "rewind": {"supersedeRows": 99},
            "recordings": {"structure": {"gating": True, "trees": 1}},
        }
        r = saveparse.evaluate_save_structure(exp, self.snap)
        self.assertEqual(saveparse.STATUS_PASS, r.status)
        self.assertEqual(("recordings.structure",), r.armed_blocks)
        self.assertEqual(("rewind.supersedeRows 1 != 99",), r.mismatches)
        # An armed block's own mismatch still FAILs.
        exp["recordings"]["structure"]["trees"] = 2
        r = saveparse.evaluate_save_structure(exp, self.snap)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertEqual(("recordings.structure.trees 1 != 2",), r.armed_mismatches)

    def test_structural_faults_gate_any_armed_block(self):
        # An unreadable save undermines EVERY declared assertion, so it must
        # gate whichever block is armed (attribution to all declared blocks).
        exp = {"rewind": {"supersedeRows": {"max": 0}},
               "recordings": {"structure": {"gating": True, "trees": 1}}}
        r = saveparse.evaluate_save_structure(exp, None)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertTrue(all("save unreadable" in m for m in r.armed_mismatches))
        # Round-2 NEW-2: attributed to both blocks internally, but the flat
        # report lists carry the string ONCE, not once per declared block.
        self.assertEqual(1, len(r.mismatches))
        self.assertEqual(1, len(r.armed_mismatches))


class RewindPointFileFacetTests(unittest.TestCase):
    """The rewind block's two FILE facets: the `Parsek/RewindPoints/*.sfs`
    listing the I/O shell reads beside the save, and the files of it no
    REWIND_POINTS POINT lists (STR-3: a reverted flight's point and its
    quicksave must both be gone)."""

    @classmethod
    def setUpClass(cls):
        cls.snap = saveparse.parse_parsek_scenario(B9_MERGED_SFS)  # lists rp_b9_root

    def test_unmeasured_listing_leaves_the_facets_absent(self):
        obs = saveparse.observed_structure_facets(self.snap)
        self.assertNotIn("rewindPointFiles", obs["rewind"])
        self.assertNotIn("unlistedRewindPointFiles", obs["rewind"])
        self.assertEqual((), saveparse.unlisted_rewind_point_files(self.snap))

    def test_listed_and_unlisted_files_are_counted(self):
        snap = saveparse.with_rewind_point_files(
            self.snap, ["rp_b9_root.sfs", "rp_gone.sfs", "notes.txt", "Parsek_TempRP_x.loadmeta"])
        self.assertEqual(("rp_b9_root.sfs", "rp_gone.sfs"), snap.rewind_point_files)
        self.assertEqual(("rp_gone.sfs",), saveparse.unlisted_rewind_point_files(snap))
        obs = saveparse.observed_structure_facets(snap)
        self.assertEqual(2, obs["rewind"]["rewindPointFiles"])
        self.assertEqual(1, obs["rewind"]["unlistedRewindPointFiles"])

    def test_compressed_point_files_are_counted_and_matched_by_either_suffix(self):
        # design-recorder-format-step.md 8.6.3: a point is stored <rpId>.sfs.gz or
        # <rpId>.sfs. A listing blind to .gz would pass rewindPointFiles = 0 (STR-3)
        # vacuously after a revert stopped deleting the compressed file.
        snap = saveparse.with_rewind_point_files(
            self.snap, ["rp_b9_root.sfs.gz", "rp_gone.sfs.gz", "rp_old.sfs",
                        "rp_crash.sfs.gz.tmp", "rp_x.gz"])
        self.assertEqual(("rp_b9_root.sfs.gz", "rp_gone.sfs.gz", "rp_old.sfs"),
                         snap.rewind_point_files)
        self.assertEqual(("rp_gone.sfs.gz", "rp_old.sfs"),
                         saveparse.unlisted_rewind_point_files(snap))
        obs = saveparse.observed_structure_facets(snap)
        self.assertEqual(3, obs["rewind"]["rewindPointFiles"])
        self.assertEqual(2, obs["rewind"]["unlistedRewindPointFiles"])

    def test_logical_name_of_a_stored_point_file(self):
        self.assertEqual("rp_a.sfs", saveparse.rewind_point_file_logical_name("rp_a.sfs"))
        self.assertEqual("rp_a.sfs", saveparse.rewind_point_file_logical_name("rp_a.sfs.gz"))
        self.assertEqual("rp_a.SFS", saveparse.rewind_point_file_logical_name("rp_a.SFS.GZ"))
        self.assertIsNone(saveparse.rewind_point_file_logical_name("rp_a.sfs.gz.tmp"))
        self.assertIsNone(saveparse.rewind_point_file_logical_name("notes.txt"))

    def test_empty_listing_is_a_measured_zero(self):
        snap = saveparse.with_rewind_point_files(self.snap, [])
        obs = saveparse.observed_structure_facets(snap)
        self.assertEqual(0, obs["rewind"]["rewindPointFiles"])
        self.assertEqual(0, obs["rewind"]["unlistedRewindPointFiles"])

    def test_quicksave_filename_base_name_also_lists_a_file(self):
        old_id = "rewindPointId = rp_b9_root\n\t\t\t\tbranchPointId"
        text = B9_MERGED_SFS.replace(
            old_id, old_id.replace("rp_b9_root", "rp_renamed"), 1)
        self.assertNotEqual(text, B9_MERGED_SFS)
        snap = saveparse.with_rewind_point_files(
            saveparse.parse_parsek_scenario(text), ["rp_b9_root.sfs"])
        # The POINT now carries id rp_renamed but still quicksaveFilename =
        # rp_b9_root.sfs, so the file is listed through its file name alone.
        self.assertEqual("rp_renamed", snap.rewind_points[0].rewind_point_id)
        self.assertEqual((), saveparse.unlisted_rewind_point_files(snap))
        snap = saveparse.with_rewind_point_files(
            saveparse.parse_parsek_scenario(text.replace(
                "quicksaveFilename = rp_b9_root.sfs",
                "quicksaveFilename = Parsek/RewindPoints/rp_other.sfs", 1)),
            ["rp_b9_root.sfs", "rp_other.sfs"])
        self.assertEqual(("rp_b9_root.sfs",), saveparse.unlisted_rewind_point_files(snap))

    def test_a_non_parsek_save_takes_no_listing(self):
        snap = saveparse.parse_parsek_scenario("GAME { }")
        self.assertIs(snap, saveparse.with_rewind_point_files(snap, ["rp_x.sfs"]))
        self.assertIsNone(saveparse.with_rewind_point_files(None, ["rp_x.sfs"]))

    def test_windows_evaluate_and_an_unmeasured_window_is_a_mismatch(self):
        exp = {"rewind": {"rewindPointFiles": 0, "unlistedRewindPointFiles": {"max": 0}}}
        snap = saveparse.with_rewind_point_files(self.snap, ["rp_b9_root.sfs", "rp_gone.sfs"])
        r = saveparse.evaluate_save_structure(exp, snap)
        self.assertEqual(saveparse.STATUS_REPORT, r.status)
        self.assertIn("rewind.rewindPointFiles 2 != 0", r.mismatches)
        self.assertIn("rewind.unlistedRewindPointFiles 1 > max 0", r.mismatches)
        r = saveparse.evaluate_save_structure(exp, self.snap)
        self.assertEqual(2, len(r.mismatches))
        self.assertTrue(all("not measured" in m for m in r.mismatches), r.mismatches)
        clean = saveparse.with_rewind_point_files(self.snap, ["rp_b9_root.sfs"])
        r = saveparse.evaluate_save_structure(
            {"rewind": {"gating": True, "rewindPointFiles": 1, "unlistedRewindPointFiles": 0}}, clean)
        self.assertEqual(saveparse.STATUS_PASS, r.status)

    def test_the_spec_surface_accepts_the_file_keys(self):
        self.assertEqual([], saveparse.validate_rewind_expectations(
            {"rewindPointFiles": {"max": 0}, "unlistedRewindPointFiles": 0}))
        errs = saveparse.validate_rewind_expectations(
            {"gating": True, "unlistedRewindPointFiles": {"min": 0}})
        self.assertEqual(1, len(errs))
        self.assertIn("can never red", errs[0])


class PointsFacetTests(unittest.TestCase):
    """Gate 12: the recorded-POINTS distribution parsed off `pointCount`.

    `RecordingTreeRecordCodec` (`SaveRecordingInto` ->
    `SaveRecordingResourceAndState` -> `SaveMutablePlaybackState`, the write at
    `RecordingTreeRecordCodec.cs:344`) writes `pointCount` on EVERY
    RECORDING node as `rec.Points.Count`, so the save itself carries the number
    the `FinalizeTreeRecordings: ... points=N` Verbose line reports. Reading it
    here (not from the log) is what makes the assertion independent of a
    scenario's `verboseLogging` pin.
    """

    @classmethod
    def setUpClass(cls):
        cls.snap = saveparse.parse_parsek_scenario(B9_MERGED_SFS)

    def test_point_count_parses_off_every_recording(self):
        counts = {r.recording_id: r.point_count for r in self.snap.recordings}
        self.assertEqual({"b9-stack-root": 5, "b9-upper-b": 3,
                          "b9-booster-a": 4, "b9-booster-refly": 9}, counts)

    def test_observed_order_statistics(self):
        f = saveparse.observed_points_facets(self.snap)
        self.assertEqual({"total": 21, "largest": 9, "smallest": 3,
                          "trivialRecordings": 0, "recordings": 4,
                          "unparsed": 0}, f)
        # ...and it rides the structure facets under recordings.points, so a
        # run JSON records it whether or not the spec declares a block.
        self.assertEqual(
            f, saveparse.observed_structure_facets(self.snap)["recordings"]["points"])

    def test_absent_point_count_is_unparsed_never_zero(self):
        # A RECORDING with no pointCount key must NOT contribute a real 0 to
        # the order statistics - that is the "never read a torn file as zero
        # rows" rule applied one level down. `smallest` stays 3 (the smallest
        # MEASURED count), and the gap is surfaced as `unparsed`.
        text = B9_MERGED_SFS.replace("\t\t\t\tpointCount = 3\n", "")
        snap = saveparse.parse_parsek_scenario(text)
        f = saveparse.observed_points_facets(snap)
        self.assertEqual({"total": 18, "largest": 9, "smallest": 4,
                          "trivialRecordings": 0, "recordings": 3,
                          "unparsed": 1}, f)
        self.assertIsNone(
            next(r for r in snap.recordings if r.recording_id == "b9-upper-b").point_count)

    def test_unparsed_is_a_defined_mismatch_for_a_declared_block(self):
        # The windows would otherwise be asserting over a distribution the save
        # did not fully supply. Report-only by default, gating when armed.
        text = B9_MERGED_SFS.replace("\t\t\t\tpointCount = 3\n", "")
        snap = saveparse.parse_parsek_scenario(text)
        exp = {"recordings": {"points": {"largest": {"min": 2}}}}
        r = saveparse.evaluate_save_structure(exp, snap)
        self.assertEqual(saveparse.STATUS_REPORT, r.status)
        self.assertEqual(1, len(r.mismatches))
        self.assertIn("no readable pointCount", r.mismatches[0])
        exp["recordings"]["points"]["gating"] = True
        self.assertEqual(saveparse.STATUS_FAIL,
                         saveparse.evaluate_save_structure(exp, snap).status)

    def test_a_negative_point_count_is_unparsed_not_a_real_count(self):
        # Same rule as an absent key: a value that is not a real count must not
        # deflate total/smallest (the fail-open direction for a `max` window).
        text = B9_MERGED_SFS.replace("pointCount = 3", "pointCount = -3")
        f = saveparse.observed_points_facets(saveparse.parse_parsek_scenario(text))
        self.assertEqual(1, f["unparsed"])
        self.assertEqual(18, f["total"])      # -3 excluded, not summed
        self.assertEqual(4, f["smallest"])    # -3 excluded, not the minimum

    def test_the_double_written_active_tree_is_deduped(self):
        # Production writes one tree TWICE: OnSave serializes the committed
        # trees, then SaveActiveTreeIfAny writes the still-active tree again as
        # `isActive = True`. Measured across the 149 real produced saves under
        # logs/: 5 carry duplicate recording ids, and 2026-07-28_1818_S4.1
        # reads total 24 where the truth is 12 - while 2026-07-28_1939, the SAME
        # spec, reads 12. Summed facets would be a run-to-run coin-flip 2x, and
        # a doubled TRIVIAL recording would false-red the load-bearing budget.
        one = saveparse.parse_parsek_scenario(B9_MERGED_SFS)
        base = saveparse.observed_points_facets(one)
        # Re-serialize the same tree a second time, marked active, exactly as
        # SaveActiveTreeIfAny does.
        tree_start = B9_MERGED_SFS.index("\t\tRECORDING_TREE")
        tree_end = B9_MERGED_SFS.index("\t\tREWIND_POINTS")
        dup = (B9_MERGED_SFS[:tree_end]
               + B9_MERGED_SFS[tree_start:tree_end].replace(
                   "treeFormatVersion = 0", "treeFormatVersion = 0\n\t\t\tisActive = True", 1)
               + B9_MERGED_SFS[tree_end:])
        snap = saveparse.parse_parsek_scenario(dup)
        self.assertEqual(2, len(snap.trees), "fixture did not actually duplicate the tree")
        self.assertEqual(8, len(snap.recordings), "raw rows should be doubled")
        self.assertEqual(base, saveparse.observed_points_facets(snap),
                         "the double-written active tree changed the measured "
                         "distribution - facets must dedupe by recording id")

    def test_zero_recordings_reads_zero_not_absent(self):
        # A save that recorded NOTHING is the stronger form of the gate-12
        # defect, so it must red the same window rather than vanish into an
        # absent facet. All three statistics degrade to 0 over an empty set.
        snap = saveparse.parse_parsek_scenario(
            "GAME\n{\n\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t}\n}\n")
        self.assertEqual({"total": 0, "largest": 0, "smallest": 0,
                          "trivialRecordings": 0, "recordings": 0,
                          "unparsed": 0},
                         saveparse.observed_points_facets(snap))
        r = saveparse.evaluate_save_structure(
            {"recordings": {"points": {"gating": True, "largest": {"min": 2}}}}, snap)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertEqual(("recordings.points.largest 0 < min 2",), r.armed_mismatches)


def _census_tree(tree_id, recs, bps=(), marker=""):
    """One RECORDING_TREE node: recs = [(recordingId, terminalStateIndex|None,
    pointCount)], bps = [(bpId, typeIndex)], marker = "" | "isActive" | "isPending"."""
    lines = ["\t\tRECORDING_TREE", "\t\t{", "\t\t\tid = %s" % tree_id,
             "\t\t\ttreeName = %s" % tree_id, "\t\t\ttreeFormatVersion = 0",
             "\t\t\trecordingSchemaGeneration = 4"]
    if marker:
        lines.append("\t\t\t%s = True" % marker)
    for rid, terminal, points in recs:
        lines += ["\t\t\tRECORDING", "\t\t\t{", "\t\t\t\trecordingId = %s" % rid,
                  "\t\t\t\tvesselName = %s" % rid, "\t\t\t\tpointCount = %d" % points]
        if terminal is not None:
            lines.append("\t\t\t\tterminalState = %d" % terminal)
        lines.append("\t\t\t}")
    for bp_id, bp_type in bps:
        lines += ["\t\t\tBRANCH_POINT", "\t\t\t{", "\t\t\t\tid = %s" % bp_id,
                  "\t\t\t\ttype = %d" % bp_type, "\t\t\t}"]
    lines.append("\t\t}")
    return "\n".join(lines)


def _census_save(*trees):
    return ("GAME\n{\n\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n"
            + "\n".join(trees) + "\n\t}\n}\n")


ORBITING = saveparse.TERMINAL_STATE_NAMES.index("Orbiting")
DESTROYED = saveparse.TERMINAL_STATE_NAMES.index("Destroyed")
JOINT_BREAK = saveparse.BRANCH_TYPE_NAMES.index("JointBreak")

# The V3C produced-save shape (`2026-10-25_1046`, main ef863bd54): the injected
# looped tree, the committed DD1 tree (two chain segments from the in-flight
# commit's optimizer split, plus its JointBreak debris), and the DD1 tree a second
# time as the copy-on-write restore attempt the flight kept recording into after
# the commit, repeating the committed tree's three recording ids and its branch point.
V3C_INJECTED = _census_tree("tree-loopedinterp", [("rec-injected", ORBITING, 400)])
V3C_DD1 = [("rec-dd1-seg0", None, 146), ("rec-dd1-seg1", ORBITING, 369),
           ("rec-dd1-debris", DESTROYED, 40)]
V3C_DD1_BPS = [("bp-dd1-jointbreak", JOINT_BREAK)]
V3C_COMMITTED = _census_tree("tree-dd1", V3C_DD1, V3C_DD1_BPS)
V3C_ATTEMPT = _census_tree(
    "tree-dd1", [V3C_DD1[0], ("rec-dd1-seg1", ORBITING, 420), V3C_DD1[2]],
    V3C_DD1_BPS, marker="isActive")

# The same flight as committed under split rule version 3 (the lane's 2026-11-22 run): the
# version 3 orbit-insertion cut adds one chain piece before the orbiting tip. The V3C spec's
# structure windows are pinned to this shape; the census cells above keep the three-piece
# tree, which is all their copy-dedupe logic needs.
V3C_DD1_V3 = [V3C_DD1[0], ("rec-dd1-seg0b", None, 60), V3C_DD1[1], V3C_DD1[2]]
V3C_COMMITTED_V3 = _census_tree("tree-dd1", V3C_DD1_V3, V3C_DD1_BPS)
V3C_ATTEMPT_V3 = _census_tree(
    "tree-dd1", [V3C_DD1_V3[0], V3C_DD1_V3[1], ("rec-dd1-seg1", ORBITING, 420), V3C_DD1_V3[3]],
    V3C_DD1_BPS, marker="isActive")


class InFlightCopyCensusTests(unittest.TestCase):
    """The structure census reads a committed tree once when the save also holds its
    in-flight copy (saveparse.in_flight_copy_trees)."""

    def _structure(self, text):
        snap = saveparse.parse_parsek_scenario(text)
        self.assertTrue(snap.parsed, snap.error)
        return saveparse.observed_structure_facets(snap)["recordings"]["structure"]

    def test_the_v3c_shape_reads_the_committed_topology(self):
        doubled = self._structure(_census_save(V3C_INJECTED, V3C_COMMITTED, V3C_ATTEMPT))
        single = self._structure(_census_save(V3C_INJECTED, V3C_COMMITTED))
        for key in ("trees", "committedTrees", "recordings", "terminalStates",
                    "branchPoints"):
            self.assertEqual(single[key], doubled[key], key)
        self.assertEqual(2, doubled["trees"])
        self.assertEqual(4, doubled["recordings"])
        self.assertEqual({"Orbiting": 2, "Destroyed": 1}, doubled["terminalStates"])
        self.assertEqual({"JointBreak": 1}, doubled["branchPoints"])
        # The copy stays visible to triage.
        self.assertEqual(3, doubled["treeNodes"])
        self.assertEqual(1, doubled["inFlightCopyTrees"])
        self.assertEqual(["rec-dd1-seg0", "rec-dd1-seg1", "rec-dd1-debris"],
                         doubled["duplicateRecordingIds"])
        self.assertEqual(0, single["inFlightCopyTrees"])

    def test_the_v3c_spec_windows_pass_on_the_doubled_save(self):
        # The flight's red: trees 3 > 2, recordings 7 > 4, Orbiting 3 > 2,
        # Destroyed 2 > 1, JointBreak 2 > 1 - every one of them the attempt's copy.
        spec = load_toml(os.path.join(SCENARIOS_DIR, "V3C-flight-arrival-companion.toml"))
        exp = spec["expectations"]
        snap = saveparse.parse_parsek_scenario(
            _census_save(V3C_INJECTED, V3C_COMMITTED_V3, V3C_ATTEMPT_V3))
        self.assertEqual(9, len(snap.recordings), "raw rows should carry the copy")
        r = saveparse.evaluate_save_structure(exp, snap)
        self.assertEqual(saveparse.STATUS_PASS, r.status, r.mismatches)

    def test_what_the_copy_adds_still_counts(self):
        # A recording and a branch point the attempt made after the resume carry
        # fresh ids: they are new structure, not a repeat.
        attempt = _census_tree(
            "tree-dd1", V3C_DD1 + [("rec-dd1-new-debris", DESTROYED, 12)],
            V3C_DD1_BPS + [("bp-dd1-new", JOINT_BREAK)], marker="isActive")
        s = self._structure(_census_save(V3C_INJECTED, V3C_COMMITTED, attempt))
        self.assertEqual(5, s["recordings"])
        self.assertEqual({"Orbiting": 2, "Destroyed": 2}, s["terminalStates"])
        self.assertEqual({"JointBreak": 2}, s["branchPoints"])
        self.assertEqual(2, s["trees"])

    def test_the_committed_row_is_read_whatever_the_document_order(self):
        # The copy's resumed member may carry a different terminal state; the census
        # reads the committed row, also when a hand-ordered save puts the copy first.
        attempt = _census_tree(
            "tree-dd1", [V3C_DD1[0], ("rec-dd1-seg1", DESTROYED, 500), V3C_DD1[2]],
            V3C_DD1_BPS, marker="isActive")
        for text in (_census_save(V3C_COMMITTED, attempt),
                     _census_save(attempt, V3C_COMMITTED)):
            s = self._structure(text)
            self.assertEqual({"Orbiting": 1, "Destroyed": 1}, s["terminalStates"])
            self.assertEqual(3, s["recordings"])
            self.assertEqual(1, s["trees"])

    def test_a_pending_copy_of_a_committed_tree_is_collapsed_too(self):
        attempt = _census_tree("tree-dd1", V3C_DD1, V3C_DD1_BPS, marker="isPending")
        s = self._structure(_census_save(V3C_COMMITTED, attempt))
        self.assertEqual((1, 3, 1), (s["trees"], s["recordings"], s["inFlightCopyTrees"]))

    def test_a_fresh_active_tree_is_counted(self):
        live = _census_tree("tree-live", [("rec-live", None, 3)], marker="isActive")
        s = self._structure(_census_save(V3C_COMMITTED, live))
        self.assertEqual((2, 1, 4, 0), (s["trees"], s["committedTrees"], s["recordings"],
                                        s["inFlightCopyTrees"]))

    def test_shapes_the_writer_does_not_produce_stay_doubled(self):
        # Two COMMITTED nodes sharing an id: both counted, so the windows red.
        s = self._structure(_census_save(V3C_COMMITTED, V3C_COMMITTED))
        self.assertEqual((2, 2, 6), (s["trees"], s["committedTrees"], s["recordings"]))
        self.assertEqual({"JointBreak": 2}, s["branchPoints"])
        # Two non-committed trees sharing an id with no committed copy: both counted.
        a = _census_tree("tree-x", [("rec-x", None, 3)], marker="isActive")
        p = _census_tree("tree-x", [("rec-x", None, 3)], marker="isPending")
        s = self._structure(_census_save(a, p))
        self.assertEqual((2, 2, 0), (s["trees"], s["recordings"], s["inFlightCopyTrees"]))
        # A repeated id inside one committed tree: both counted.
        dup = _census_tree("tree-y", [("rec-y", ORBITING, 3), ("rec-y", ORBITING, 3)])
        s = self._structure(_census_save(dup))
        self.assertEqual((2, {"Orbiting": 2}), (s["recordings"], s["terminalStates"]))

    def test_a_copy_row_with_an_empty_id_is_counted(self):
        attempt = _census_tree("tree-dd1", V3C_DD1 + [("", None, 2)], V3C_DD1_BPS,
                               marker="isActive")
        s = self._structure(_census_save(V3C_COMMITTED, attempt))
        self.assertEqual(4, s["recordings"])


class Gate12CalibrationTests(unittest.TestCase):
    """The statement gate 12 needs, encoded against the MEASURED runs.

    Calibration measured 2026-08-01 on `stock-minimal` during the PR #1408
    verification:

    - HEALTHY `2026-08-01_1626_EVA-2-orbital-board`: the EVA kerbal recorded 5
      points over its ~10.068 s `settleSeconds` dwell (maxDist 1888 m); the pod
      recorded 1, because it lives only 0.167 s (EvaBoard -> StopRecording)
      against a 0.200 s minimum sample interval.
    - BROKEN `2026-07-30_1532_S0.7-exit-auto-commit`: BOTH recordings finalized
      at `points=1 maxDist=0m`.

    So the discriminator MUST be `largest`, and no window may require every
    recording to exceed one point - that would red the healthy run too. This
    cell exists so a future "tighten the window" edit that reintroduces the
    per-recording form fails here instead of on a nightly.
    """

    HEALTHY = (5, 1)   # EVA kerbal, pod
    BROKEN = (1, 1)    # both empty

    @staticmethod
    def _sfs(point_counts):
        recs = "".join(
            "\t\t\tRECORDING\n\t\t\t{\n\t\t\t\trecordingId = r%d\n"
            "\t\t\t\tvesselName = V%d\n\t\t\t\tpointCount = %d\n\t\t\t}\n"
            % (i, i, n) for i, n in enumerate(point_counts))
        return ("GAME\n{\n\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n"
                "\t\tRECORDING_TREE\n\t\t{\n\t\t\tid = t\n%s\t\t}\n\t}\n}\n" % recs)

    def _evaluate(self, point_counts, block):
        snap = saveparse.parse_parsek_scenario(self._sfs(point_counts))
        return saveparse.evaluate_save_structure(
            {"recordings": {"points": block}}, snap)

    def test_largest_window_separates_healthy_from_broken(self):
        block = {"gating": True, "largest": {"min": 2}}
        self.assertEqual(saveparse.STATUS_PASS,
                         self._evaluate(self.HEALTHY, block).status)
        broken = self._evaluate(self.BROKEN, block)
        self.assertEqual(saveparse.STATUS_FAIL, broken.status)
        self.assertEqual(("recordings.points.largest 1 < min 2",),
                         broken.armed_mismatches)

    def test_recordings_count_alone_cannot_separate_them(self):
        # The whole reason gate 12 existed: `recordings.count = {min=2,max=2}`
        # counts .prec FILES, and both the healthy and the broken tree hold
        # exactly two recordings, so no count window can tell them apart.
        #
        # SCOPE, stated because the cell is weaker than it looks: this is a
        # PROXY. The real `recordings.count` is a .prec FILE listing
        # (run.py::count_recordings), which this cell does not call - it asserts
        # the equivalent structural fact on the parsed save (same node count
        # either way). That is enough to show the new facet is not redundant
        # surface; it is not a test of verifier 7.
        for counts in (self.HEALTHY, self.BROKEN):
            snap = saveparse.parse_parsek_scenario(self._sfs(counts))
            self.assertEqual(2, len(snap.recordings))

    def test_a_per_recording_floor_would_red_the_healthy_run(self):
        # `smallest` is a LEGAL key, but pinning it >= 2 on an EVA-2-shaped
        # tree reds the GOOD run (the pod's single point is expected). Kept as
        # an executable warning against "just require every recording to have
        # points" - the obvious tightening that does not hold here.
        block = {"gating": True, "smallest": {"min": 2}}
        self.assertEqual(saveparse.STATUS_FAIL,
                         self._evaluate(self.HEALTHY, block).status)

    def test_the_committed_eva2_window_actually_separates_the_two(self):
        """THE GUARD ON THE WINDOW ITSELF, not on the code.

        Every other cell here builds its OWN literal block, so all of them stay
        green if the COMMITTED window is loosened. Rewriting EVA-2's block to
        `largest = { min = 1 }` left the entire suite green - and `min = 1` is
        exactly the broken baseline's reading, i.e. the one edit that silently
        reproduces the defect gate 12 exists to close. "This window is flaky,
        loosen it" is the most likely future edit, and a PASS is silent.

        So this cell reads the REAL committed spec and asserts the PROPERTY
        rather than the literal: evaluated against the calibrated distributions,
        EVA-2's own block must PASS the healthy shape and FAIL the broken one.
        A window that stops discriminating reds here no matter which key or
        bound was weakened, and legitimate re-pinning (a tighter bound, an added
        key, a new facet) stays green as long as it still separates them.
        """
        block = dict(load_spec("EVA-2-orbital-board.toml")
                     ["expectations"]["recordings"]["points"])
        # Evaluate as if ARMED so the verdict is PASS/FAIL, not REPORT. This
        # cell asserts the window's DISCRIMINATING POWER; whether it is armed is
        # a separate operator decision (taken 2026-09-10) pinned by
        # test_eva2_declares_the_points_block_armed in test_hlib.py.
        block["gating"] = True
        healthy = self._evaluate(self.HEALTHY, block)
        self.assertEqual(saveparse.STATUS_PASS, healthy.status,
                         "EVA-2's committed points window reds the HEALTHY calibrated "
                         "run (kerbal 5 points, pod 1): %s" % (healthy.armed_mismatches,))
        broken = self._evaluate(self.BROKEN, block)
        self.assertEqual(saveparse.STATUS_FAIL, broken.status,
                         "EVA-2's committed points window PASSES the BROKEN calibrated "
                         "run (both recordings 1 point) - it no longer discriminates, "
                         "which is the defect gate 12 exists to close")
        # ...and it must also catch a PARTIAL recurrence: one healthy recording
        # with empty siblings is the shape an aggregate-only window waves through.
        partial = self._evaluate((5, 1, 1, 1), block)
        self.assertEqual(saveparse.STATUS_FAIL, partial.status,
                         "EVA-2's committed window passes a tree where one recording is "
                         "healthy and three recorded nothing - an aggregate-only window")

    def test_a_legitimate_zero_is_absorbed_by_the_budget_not_by_luck(self):
        # `pointCount` is the FLAT rec.Points list, and there are THREE known
        # paths to a low/zero count on a tree nobody would call broken: the
        # parent-anchored debris trim, time warp (OnPhysicsFrame early-returns
        # on isOnRails, so a warped coast samples no flat points), and an
        # unbound Re-Fly provisional observed in the field on S4.1. This is what
        # makes `trivialRecordings` a BUDGET rather than a floor of zero, and
        # `smallest` unsafe to pin.
        healthy_with_debris = (300, 0)
        # The budget absorbs the known-legit zero...
        self.assertEqual(saveparse.STATUS_PASS,
                         self._evaluate(healthy_with_debris,
                                        {"gating": True, "largest": {"min": 2},
                                         "trivialRecordings": {"max": 1}}).status)
        # ...but it is a BUDGET, not a blanket pass: a SECOND empty recording
        # still reds. This is the property that separates "absorbed a known
        # legitimate zero" from "stopped asserting".
        self.assertEqual(saveparse.STATUS_FAIL,
                         self._evaluate((300, 0, 0),
                                        {"gating": True, "largest": {"min": 2},
                                         "trivialRecordings": {"max": 1}}).status)
        # A per-recording FLOOR, by contrast, reds the healthy shape outright -
        # which is why `smallest` is documented as the least safe key to pin.
        self.assertEqual(saveparse.STATUS_FAIL,
                         self._evaluate(healthy_with_debris,
                                        {"gating": True, "smallest": {"min": 1}}).status)

    def test_total_is_a_coarser_second_signal(self):
        # total 6 vs 2 also separates them, and is the facet to pin when a
        # scenario's per-recording split is not stable enough to bound.
        self.assertEqual(saveparse.STATUS_PASS,
                         self._evaluate(self.HEALTHY,
                                        {"gating": True, "total": {"min": 4}}).status)
        self.assertEqual(saveparse.STATUS_FAIL,
                         self._evaluate(self.BROKEN,
                                        {"gating": True, "total": {"min": 4}}).status)


class PointsBlockSpecSurfaceTests(unittest.TestCase):
    """`[expectations.recordings.points]` validation + per-block independence."""

    def test_good_shapes_validate(self):
        self.assertEqual([], saveparse.validate_points_expectations(None))
        self.assertEqual([], saveparse.validate_points_expectations(
            {"largest": {"min": 2}}))
        self.assertEqual([], saveparse.validate_points_expectations(
            {"gating": True, "total": 21, "largest": {"min": 1, "max": 9},
             "smallest": {"min": 1}}))

    def test_unknown_keys_and_bad_windows_rejected(self):
        errs = saveparse.validate_points_expectations({"biggest": {"min": 2}})
        self.assertTrue(any("unknown key" in e for e in errs))
        for bad in (-1, "x", True, {}, {"min": -1}, {"min": 2, "max": 1},
                    {"min": 1.5}, {"lo": 1}):
            with self.subTest(window=bad):
                self.assertTrue(
                    saveparse.validate_points_expectations({"largest": bad}), bad)
        self.assertTrue(saveparse.validate_points_expectations("nope"))

    def test_non_bool_gating_and_armed_empty_rejected(self):
        self.assertTrue(any("gating" in e for e in
                            saveparse.validate_points_expectations({"gating": "true"})))
        self.assertTrue(any("gates nothing" in e for e in
                            saveparse.validate_points_expectations({"gating": True})))
        self.assertEqual([], saveparse.validate_points_expectations({"gating": False}))

    def test_armed_window_that_cannot_red_is_rejected(self):
        # Third notch of the same rule _validate_window and _validate_armed_empty
        # enforce: an ARMED window whose only bound is `min = 0` can never fail
        # (counts are never negative), so it is a gate the author believes is on.
        # This is the shape a "loosen the flaky gate" edit converges on, and it
        # fails SILENTLY - a gate that cannot red looks exactly like one passing.
        for block in ({"gating": True, "largest": {"min": 0}},
                      {"gating": True, "trivialRecordings": {"min": 0}}):
            with self.subTest(block=block):
                errs = saveparse.validate_points_expectations(block)
                self.assertTrue(any("can never red" in e for e in errs), block)
        # A max beside it CAN red, so it is accepted...
        self.assertEqual([], saveparse.validate_points_expectations(
            {"gating": True, "largest": {"min": 0, "max": 9}}))
        # ...and UNARMED `min = 0` is merely uninformative, not a lie.
        self.assertEqual([], saveparse.validate_points_expectations(
            {"largest": {"min": 0}}))
        # Applies to the two older blocks too (zero committed specs use one).
        self.assertTrue(any("can never red" in e for e in
                            saveparse.validate_rewind_expectations(
                                {"gating": True, "supersedeRows": {"min": 0}})))
        self.assertTrue(any("can never red" in e for e in
                            saveparse.validate_structure_expectations(
                                {"gating": True, "trees": {"min": 0}})))

    def test_declared_empty_block_warns(self):
        warns = saveparse.save_structure_expectation_warnings(
            {"recordings": {"points": {"gating": False}}})
        self.assertEqual(1, len(warns))
        self.assertIn("expectations.recordings.points", warns[0])
        self.assertEqual([], saveparse.save_structure_expectation_warnings(
            {"recordings": {"points": {"largest": {"min": 2}}}}))

    def test_block_is_declared_and_armed_independently(self):
        # The reason points is a SIBLING of structure rather than a key inside
        # it: a spec that armed `structure` must not auto-arm a points window
        # added later (gating is per-block, adversarial-review finding 3).
        exp = {"recordings": {"structure": {"gating": True, "trees": 1},
                              "points": {"largest": {"min": 2}}}}
        self.assertEqual(("recordings.structure", "recordings.points"),
                         saveparse.declared_structure_blocks(exp))
        self.assertEqual(("recordings.structure",),
                         saveparse.armed_structure_blocks(exp))

        snap = saveparse.parse_parsek_scenario(B9_MERGED_SFS)
        exp["recordings"]["points"]["largest"] = {"min": 99}
        r = saveparse.evaluate_save_structure(exp, snap)
        self.assertEqual(saveparse.STATUS_PASS, r.status)  # structure passes
        self.assertEqual(("recordings.points.largest 9 < min 99",), r.mismatches)
        self.assertEqual((), r.armed_mismatches)  # points is report-only
        # Arming points alone gates points alone.
        exp["recordings"]["structure"].pop("gating")
        exp["recordings"]["points"]["gating"] = True
        r = saveparse.evaluate_save_structure(exp, snap)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertEqual(("recordings.points",), r.armed_blocks)

    def test_all_three_blocks_coexist(self):
        exp = {"rewind": {"supersedeRows": {"max": 9}},
               "recordings": {"structure": {"trees": 1},
                              "points": {"largest": {"min": 1}}}}
        r = saveparse.evaluate_save_structure(
            exp, saveparse.parse_parsek_scenario(B9_MERGED_SFS))
        self.assertEqual(("rewind", "recordings.structure", "recordings.points"),
                         r.blocks)
        self.assertEqual((), r.mismatches)
        self.assertFalse(saveparse.gating_armed(exp))


# ---------------------------------------------------------------------------
# The SUPPLY-ROUTE facet ([expectations.routes]).
# ---------------------------------------------------------------------------

def _routes_sfs(routes_body=""):
    """A minimal well-formed save whose ParsekScenario carries `routes_body`.

    Written as TEXT rather than assembled from SfsNode objects on purpose: the
    thing under test is a reading of BYTES the C# writer produces, so a cell that
    hand-built the node tree would skip the half that has ever been wrong.
    """
    return ("GAME\n{\n\tversion = 1.12.5\n\tSCENARIO\n\t{\n"
            "\t\tname = ParsekScenario\n\t\tscene = 7, 5, 8, 6\n"
            + routes_body + "\t}\n}\n")


# One ROUTE node in the shape `RouteCodec.SerializeInto` writes, trimmed to the
# keys this facet reads. Structurally copied from the `depot-route-recorded`
# bytes (ids renamed so a cell cannot accidentally assert about the fixture).
_ROUTE_NODE = (
    "\t\t\tROUTE\n"
    "\t\t\t{\n"
    "\t\t\t\tid = route-1\n"
    "\t\t\t\tname = Route: Kerbin -> Mun\n"
    "\t\t\t\tisKscOrigin = True\n"
    "\t\t\t\tstatus = Active\n"
    "\t\t\t\tcompletedCycles = 3\n"
    "\t\t\t\tskippedCycles = 1\n"
    "\t\t\t\tbackingMissionTreeId = tree-a\n"
    "\t\t\t\tdockMemberRecordingId = rec-dock\n"
    "\t\t\t\tEXCLUDED_INTERVALS\n"
    "\t\t\t\t{\n"
    "\t\t\t\t\texcludedInterval = rec-a/seg3\n"
    "\t\t\t\t}\n"
    "\t\t\t\tRECORDING_IDS\n"
    "\t\t\t\t{\n"
    "\t\t\t\t\tid = rec-a\n"
    "\t\t\t\t\tid = rec-dock\n"
    "\t\t\t\t}\n"
    "\t\t\t\tSOURCE_REFS\n"
    "\t\t\t\t{\n"
    "\t\t\t\t\tSOURCE\n"
    "\t\t\t\t\t{\n"
    "\t\t\t\t\t\trecordingId = rec-a\n"
    "\t\t\t\t\t\ttreeId = tree-a\n"
    "\t\t\t\t\t}\n"
    "\t\t\t\t\tSOURCE\n"
    "\t\t\t\t\t{\n"
    "\t\t\t\t\t\trecordingId = rec-dock\n"
    "\t\t\t\t\t\ttreeId = tree-a\n"
    "\t\t\t\t\t}\n"
    "\t\t\t\t}\n"
    "\t\t\t\tORIGIN\n"
    "\t\t\t\t{\n"
    "\t\t\t\t\tbodyName = Kerbin\n"
    "\t\t\t\t\tlatitude = 0\n"
    "\t\t\t\t\tlongitude = 0\n"
    "\t\t\t\t\taltitude = 0\n"
    "\t\t\t\t\tisSurface = True\n"
    "\t\t\t\t}\n"
    "\t\t\t\tSTOP\n"
    "\t\t\t\t{\n"
    "\t\t\t\t\tconnectionKind = DockingPort\n"
    "\t\t\t\t\tsegmentIndexBefore = 0\n"
    "\t\t\t\t\tENDPOINT\n"
    "\t\t\t\t\t{\n"
    "\t\t\t\t\t\tvesselPersistentId = 4277041026\n"
    "\t\t\t\t\t\tbodyName = Mun\n"
    "\t\t\t\t\t\tisSurface = False\n"
    "\t\t\t\t\t}\n"
    "\t\t\t\t}\n"
    "\t\t\t}\n")

_STOP_HEAD = "\t\t\t\tSTOP\n"


def _committed(node):
    return _routes_sfs("\t\tROUTES\n\t\t{\n" + node + "\t\t}\n")


ONE_ROUTE_SFS = _committed(_ROUTE_NODE)


class RouteParseTests(unittest.TestCase):
    """The ROUTES-node parse, pinned against RouteStore.SaveRoutesTo +
    RouteCodec.SerializeInto."""

    def test_a_committed_route_reads_every_modelled_field(self):
        snap = saveparse.parse_parsek_scenario(ONE_ROUTE_SFS)
        self.assertTrue(snap.parsed, snap.error)
        self.assertEqual(1, len(snap.routes))
        r = snap.routes[0]
        self.assertEqual("route-1", r.route_id)
        self.assertEqual("Route: Kerbin -> Mun", r.name)
        self.assertEqual("Active", r.status)
        self.assertTrue(r.is_ksc_origin)
        self.assertEqual(3, r.completed_cycles)
        self.assertEqual(1, r.skipped_cycles)
        self.assertEqual("tree-a", r.backing_mission_tree_id)
        self.assertEqual("rec-dock", r.dock_member_recording_id)
        self.assertEqual(("rec-a", "rec-dock"), r.recording_ids)
        self.assertEqual(("rec-a", "rec-dock"), r.source_recording_ids)
        self.assertEqual(("rec-a/seg3",), r.excluded_intervals)
        self.assertFalse(r.dormant)
        self.assertEqual("", r.codec_reject)
        self.assertEqual("Kerbin", r.origin.body_name)
        self.assertTrue(r.origin.is_surface)
        self.assertEqual(1, len(r.stops))
        self.assertEqual("DockingPort", r.stops[0].connection_kind)
        self.assertEqual("4277041026", r.stops[0].endpoint.vessel_persistent_id)
        self.assertEqual("Mun", r.stops[0].endpoint.body_name)

    def test_no_routes_node_is_the_ordinary_no_route_save(self):
        """RouteStore.SaveRoutesTo writes NOTHING on an empty store, so an absent
        node is the common path and must not read as a fault."""
        snap = saveparse.parse_parsek_scenario(_routes_sfs())
        self.assertTrue(snap.parsed, snap.error)
        self.assertEqual((), snap.routes)
        self.assertEqual(NO_ROUTES_FACET, saveparse.observed_routes_facets(snap))

    def test_dormant_routes_are_counted_apart_from_committed_ones(self):
        """DORMANT_ROUTES is a sparse SIBLING carrying the same ROUTE children.
        A dormant route cannot dispatch, bind a tree or render (RouteStore hands
        only CommittedRoutes to every consumer), so folding it into `count` would
        make every window mean the weaker claim."""
        text = _routes_sfs("\t\tDORMANT_ROUTES\n\t\t{\n" + _ROUTE_NODE + "\t\t}\n")
        snap = saveparse.parse_parsek_scenario(text)
        self.assertEqual((), snap.routes)
        self.assertEqual(1, len(snap.dormant_routes))
        self.assertTrue(snap.dormant_routes[0].dormant)
        facet = saveparse.observed_routes_facets(snap)
        self.assertEqual(0, facet["count"])
        self.assertEqual(1, facet["dormant"])
        # Every other aggregate is committed-only, so the dormant route
        # contributes nothing to stops / statuses / cycles.
        self.assertEqual(0, facet["stops"])
        self.assertEqual({}, facet["statuses"])
        self.assertEqual(0, facet["completedCycles"])

    def test_an_absent_or_unknown_status_reads_active(self):
        """RouteCodec.ParseStatusOrWarn maps BOTH to Active. Reading them any
        other way would invent a state the game never has - `statuses` must say
        what the GAME will hold, not what the bytes spell."""
        for spelling in ("", "\t\t\t\tstatus = FutureState\n"):
            node = _ROUTE_NODE.replace("\t\t\t\tstatus = Active\n", spelling)
            snap = saveparse.parse_parsek_scenario(_committed(node))
            with self.subTest(spelling=spelling or "<absent>"):
                self.assertEqual("Active", snap.routes[0].status)
                self.assertEqual(
                    {"Active": 1},
                    saveparse.observed_routes_facets(snap)["statuses"])

    def test_an_unknown_status_spelling_stays_visible_in_triage(self):
        """That mapping is game-faithful but LOSSY, so the raw spelling is kept
        on the row and counted. `RouteStatus` is APPEND-ONLY, so a non-zero
        `unknownStatuses` means the save was written by a NEWER Parsek than this
        parser - a version signal, which is why it is NOT a mismatch: redding
        would fail closed on an additive change that broke nothing."""
        node = _ROUTE_NODE.replace("status = Active", "status = FutureState")
        snap = saveparse.parse_parsek_scenario(_committed(node))
        self.assertEqual("FutureState", snap.routes[0].status_raw)
        self.assertEqual(
            1, saveparse.observed_routes_facets(snap)["unknownStatuses"])
        r = saveparse.evaluate_save_structure({"routes": {"count": 1}}, snap)
        self.assertEqual((), r.mismatches)
        # An ABSENT key is not "unknown" - it is the writer's own default path.
        absent = saveparse.parse_parsek_scenario(_committed(
            _ROUTE_NODE.replace("\t\t\t\tstatus = Active\n", "")))
        self.assertIsNone(absent.routes[0].status_raw)
        self.assertEqual(
            0, saveparse.observed_routes_facets(absent)["unknownStatuses"])

    def test_a_sparse_endpoint_pid_and_body_bucket_nowhere(self):
        """Both endpoint keys are sparse on the writer side (pid omitted at 0 -
        the KSC-origin shape, bodyName omitted when empty), so neither absence is
        a fault and neither may become an empty-string bucket."""
        node = (_ROUTE_NODE
                .replace("\t\t\t\t\t\tvesselPersistentId = 4277041026\n", "")
                .replace("\t\t\t\t\t\tbodyName = Mun\n", ""))
        snap = saveparse.parse_parsek_scenario(_committed(node))
        facet = saveparse.observed_routes_facets(snap)
        self.assertEqual([], facet["destinationVesselPids"])
        self.assertEqual({}, facet["destinationBodies"])
        # ...while the STOP itself still counts, so `stops` stays honest.
        self.assertEqual(1, facet["stops"])
        self.assertIsNone(snap.routes[0].stops[0].endpoint.vessel_persistent_id)

    def test_two_routes_aggregate_across_statuses_and_bodies(self):
        second = (_ROUTE_NODE
                  .replace("id = route-1", "id = route-2")
                  .replace("status = Active", "status = SourceChanged")
                  .replace("bodyName = Mun", "bodyName = Duna")
                  .replace("vesselPersistentId = 4277041026",
                           "vesselPersistentId = 1413036399"))
        snap = saveparse.parse_parsek_scenario(_committed(_ROUTE_NODE + second))
        facet = saveparse.observed_routes_facets(snap)
        self.assertEqual(2, facet["count"])
        self.assertEqual({"Active": 1, "SourceChanged": 1}, facet["statuses"])
        self.assertEqual({"Kerbin": 2}, facet["originBodies"])
        self.assertEqual({"Mun": 1, "Duna": 1}, facet["destinationBodies"])
        self.assertEqual({"DockingPort": 2}, facet["connectionKinds"])
        self.assertEqual(6, facet["completedCycles"])
        self.assertEqual(2, facet["skippedCycles"])
        self.assertEqual(4, facet["sourceRefs"])
        self.assertEqual(["route-1", "route-2"], facet["ids"])
        self.assertEqual(["4277041026", "1413036399"],
                         facet["destinationVesselPids"])

    def test_the_two_sparse_candidate_intent_siblings_are_read(self):
        text = _routes_sfs(
            "\t\tDISMISSED_ROUTE_CANDIDATES\n\t\t{\n"
            "\t\t\ttreeId = tree-x\n\t\t\ttreeId = tree-y\n\t\t}\n"
            "\t\tPROMPTED_ROUTE_CANDIDATES\n\t\t{\n\t\t\ttreeId = tree-z\n\t\t}\n")
        snap = saveparse.parse_parsek_scenario(text)
        self.assertEqual(("tree-x", "tree-y"), snap.dismissed_candidate_tree_ids)
        self.assertEqual(("tree-z",), snap.prompted_candidate_tree_ids)
        facet = saveparse.observed_routes_facets(snap)
        self.assertEqual(2, facet["dismissedCandidates"])
        self.assertEqual(1, facet["promptedCandidates"])

    def test_an_unreadable_snapshot_yields_no_facets_at_all(self):
        """ABSENT means "not measured", never zero - the observed_points_facets
        contract, so a torn save cannot satisfy a `max` window."""
        self.assertEqual({}, saveparse.observed_routes_facets(None))
        self.assertEqual(
            {}, saveparse.observed_routes_facets(
                saveparse.parse_parsek_scenario("GAME\n{\n")))

    def test_a_connection_kind_is_normalised_the_way_the_loader_reads_it(self):
        """`RouteNodeCodec.ParseConnectionKind` tries a NUMERIC spelling FIRST and
        maps anything unrecognised to the `Unknown` member, so the facet must
        bucket what the loader HOLDS, not what the bytes spell. Bucketing the raw
        value would put a `"1"` key in `connectionKinds` on a save the game reads
        as `DockingPort`, and no whitelisted window could ever name it."""
        cases = [
            # (raw spelling, bucket, counts as an unknown collapse)
            ("DockingPort", "DockingPort", False),   # the ordinary written form
            ("1", "DockingPort", False),             # the numeric spelling C# accepts
            ("0", "None", False),
            ("4", "Unknown", False),                 # Unknown's own ordinal - defined
            ("Unknown", "Unknown", False),           # ...and its own name
            ("Klaw", "Unknown", True),               # collapsed: not a member
            ("99", "Unknown", True),                 # collapsed: out of range
        ]
        for raw, bucket, collapsed in cases:
            node = _ROUTE_NODE.replace("connectionKind = DockingPort",
                                       "connectionKind = " + raw)
            snap = saveparse.parse_parsek_scenario(_committed(node))
            facet = saveparse.observed_routes_facets(snap)
            with self.subTest(raw=raw):
                self.assertEqual(raw, snap.routes[0].stops[0].connection_kind_raw)
                self.assertEqual(bucket, snap.routes[0].stops[0].connection_kind)
                self.assertEqual({bucket: 1}, facet["connectionKinds"])
                self.assertEqual(1 if collapsed else 0,
                                 facet["unknownConnectionKinds"])
                # Every bucket is a name the whitelist accepts, which is the
                # property that makes the normalisation worth doing.
                self.assertEqual([], saveparse.validate_routes_expectations(
                    {"connectionKinds": {bucket: 1}}))

    def test_an_absent_connection_kind_is_the_none_default_not_a_collapse(self):
        """The writer never omits the key, so an absent one is a hand-mutated
        save - it reads as the `None` member (C#'s first branch) and is NOT an
        unknown spelling."""
        node = _ROUTE_NODE.replace(
            "\t\t\t\t\tconnectionKind = DockingPort\n", "")
        snap = saveparse.parse_parsek_scenario(_committed(node))
        self.assertIsNone(snap.routes[0].stops[0].connection_kind_raw)
        self.assertEqual("None", snap.routes[0].stops[0].connection_kind)
        facet = saveparse.observed_routes_facets(snap)
        self.assertEqual({"None": 1}, facet["connectionKinds"])
        self.assertEqual(0, facet["unknownConnectionKinds"])

    def test_the_sparse_hold_kind_is_measured_not_discarded(self):
        """MEASURED-ONLY, no spec window - but RECORDED, because the row parses
        the key and a parsed-then-discarded surface is a doc claim nothing backs
        (the `rewindRetirements` precedent). Real shape: RVR-4's produced save
        carries `lastHoldKind = FundsShort` on its one Paused route."""
        node = _ROUTE_NODE.replace(
            "\t\t\t\tstatus = Active\n",
            "\t\t\t\tstatus = Paused\n\t\t\t\tlastHoldKind = FundsShort\n")
        snap = saveparse.parse_parsek_scenario(_committed(node))
        self.assertEqual("FundsShort", snap.routes[0].last_hold_kind)
        self.assertEqual({"FundsShort": 1},
                         saveparse.observed_routes_facets(snap)["holdKinds"])
        # A never-held route writes no key at all, so it buckets nowhere.
        self.assertEqual(
            {}, saveparse.observed_routes_facets(
                saveparse.parse_parsek_scenario(ONE_ROUTE_SFS))["holdKinds"])

    def test_the_facet_rides_the_structure_facets_dict(self):
        """`observed_structure_facets` is what run.py records, so a facet nobody
        can read off a run JSON would be a doc claim nothing backs."""
        obs = saveparse.observed_structure_facets(
            saveparse.parse_parsek_scenario(ONE_ROUTE_SFS))
        self.assertEqual(1, obs["routes"]["count"])


class RouteCodecRejectTests(unittest.TestCase):
    """`codec_reject` mirrors the two rejects in RouteCodec.DeserializeFrom. A
    route the LOADER drops is a route the save has already lost, and it is
    indistinguishable from "no route was ever created" once the game reads the
    file back."""

    def test_zero_stop_children_is_a_reject(self):
        node = _ROUTE_NODE[:_ROUTE_NODE.index(_STOP_HEAD)] + "\t\t\t}\n"
        snap = saveparse.parse_parsek_scenario(_committed(node))
        self.assertEqual("zero STOP children", snap.routes[0].codec_reject)
        self.assertEqual(1, saveparse.observed_routes_facets(snap)["codecRejects"])

    def test_a_source_missing_treeid_is_a_reject(self):
        node = _ROUTE_NODE.replace("\t\t\t\t\t\ttreeId = tree-a\n", "", 1)
        snap = saveparse.parse_parsek_scenario(_committed(node))
        self.assertEqual("SOURCE child #0 is missing recordingId or treeId",
                         snap.routes[0].codec_reject)

    def test_the_source_reject_wins_over_the_stop_reject(self):
        """C# walks SOURCE_REFS BEFORE the STOP check, so a node failing both
        reports the SOURCE reason - the same one the game's own Warn prints."""
        node = _ROUTE_NODE.replace("\t\t\t\t\t\ttreeId = tree-a\n", "", 1)
        node = node[:node.index(_STOP_HEAD)] + "\t\t\t}\n"
        snap = saveparse.parse_parsek_scenario(_committed(node))
        self.assertEqual("SOURCE child #0 is missing recordingId or treeId",
                         snap.routes[0].codec_reject)

    def test_an_unreadable_cycle_counter_never_reads_as_a_real_zero(self):
        node = _ROUTE_NODE.replace("completedCycles = 3", "completedCycles = ?")
        snap = saveparse.parse_parsek_scenario(_committed(node))
        self.assertIsNone(snap.routes[0].completed_cycles)
        facet = saveparse.observed_routes_facets(snap)
        self.assertEqual(1, facet["unparsed"])
        # The route contributes NOTHING to either sum rather than a false 0.
        self.assertEqual(0, facet["completedCycles"])
        self.assertEqual(0, facet["skippedCycles"])


class RoutesBlockValidationTests(unittest.TestCase):
    """The `[expectations.routes]` spec surface, refused PRE-LAUNCH."""

    def test_no_block_is_valid(self):
        self.assertEqual([], saveparse.validate_routes_expectations(None))

    def test_a_full_block_is_accepted(self):
        self.assertEqual([], saveparse.validate_routes_expectations({
            "gating": True,
            "count": {"min": 1, "max": 1},
            "dormant": {"max": 0},
            "stops": 1,
            "sourceRefs": {"min": 4, "max": 4},
            "completedCycles": {"min": 1},
            "skippedCycles": {"max": 0},
            "statuses": {"Active": {"min": 1, "max": 1}},
            "connectionKinds": {"DockingPort": 1},
            "originBodies": {"Kerbin": 1},
            "destinationBodies": {"Kerbin": 1},
            "ids": ["5420f805fcbb453b8d5928b71393f14b"],
            "destinationVesselPids": ["3620499050"],
        }))

    def test_an_unknown_key_is_refused(self):
        errs = saveparse.validate_routes_expectations({"escrow": 1})
        self.assertEqual(1, len(errs))
        self.assertIn("unknown key(s) ['escrow']", errs[0])

    def test_a_non_bool_gating_is_refused(self):
        errs = saveparse.validate_routes_expectations(
            {"gating": "true", "count": 1})
        self.assertTrue(any("must be a bool" in e for e in errs), errs)

    def test_an_armed_block_with_no_assertion_key_is_refused(self):
        errs = saveparse.validate_routes_expectations({"gating": True})
        self.assertTrue(any("gates nothing" in e for e in errs), errs)

    def test_an_armed_min_zero_window_is_refused(self):
        errs = saveparse.validate_routes_expectations(
            {"gating": True, "count": {"min": 0}})
        self.assertTrue(any("can never red" in e for e in errs), errs)
        # ...and is merely uninformative when the block is a READING.
        self.assertEqual([], saveparse.validate_routes_expectations(
            {"count": {"min": 0}}))

    def test_an_unknown_status_or_connection_kind_name_is_refused(self):
        errs = saveparse.validate_routes_expectations({"statuses": {"Retired": 1}})
        self.assertTrue(any("unknown name(s) ['Retired']" in e for e in errs), errs)
        errs = saveparse.validate_routes_expectations(
            {"connectionKinds": {"Klaw": 1}})
        self.assertTrue(any("unknown name(s) ['Klaw']" in e for e in errs), errs)

    def test_a_body_group_takes_free_form_names(self):
        """A body name is not an enum - there is no committed list of every body
        a modded install can present - so only the WINDOW is checked."""
        self.assertEqual([], saveparse.validate_routes_expectations(
            {"originBodies": {"SomeModdedPlanet": {"min": 1}}}))
        errs = saveparse.validate_routes_expectations(
            {"originBodies": {"Kerbin": -1}})
        self.assertTrue(any("must be >= 0" in e for e in errs), errs)

    def test_a_set_key_must_be_a_list_of_non_empty_strings(self):
        errs = saveparse.validate_routes_expectations({"ids": "route-1"})
        self.assertTrue(any("must be a list of strings" in e for e in errs), errs)
        errs = saveparse.validate_routes_expectations({"ids": ["", 3]})
        self.assertEqual(2, len(errs), errs)
        # An EMPTY list is a real claim ("the save carries none"), not an empty
        # window, so it is accepted.
        self.assertEqual([], saveparse.validate_routes_expectations({"ids": []}))


class RoutesBlockEvaluationTests(unittest.TestCase):
    """The verifier decision over `[expectations.routes]`."""

    def setUp(self):
        self.snap = saveparse.parse_parsek_scenario(ONE_ROUTE_SFS)

    def test_the_block_is_report_only_until_armed(self):
        exp = {"routes": {"count": {"min": 9}}}
        r = saveparse.evaluate_save_structure(exp, self.snap)
        self.assertEqual(saveparse.STATUS_REPORT, r.status)
        self.assertFalse(r.gating)
        self.assertEqual(("routes",), r.blocks)
        self.assertEqual((), r.armed_blocks)
        self.assertEqual(("routes.count 1 < min 9",), r.mismatches)
        self.assertEqual((), r.armed_mismatches)

    def test_arming_makes_it_pass_or_fail(self):
        exp = {"routes": {"gating": True, "count": {"min": 1, "max": 1},
                          "statuses": {"Active": 1}}}
        r = saveparse.evaluate_save_structure(exp, self.snap)
        self.assertEqual(saveparse.STATUS_PASS, r.status)
        self.assertEqual(("routes",), r.armed_blocks)
        exp["routes"]["statuses"] = {"SourceChanged": {"min": 1}}
        r = saveparse.evaluate_save_structure(exp, self.snap)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertEqual(("routes.statuses.SourceChanged 0 < min 1",),
                         r.armed_mismatches)

    def test_gating_stays_per_block(self):
        """Arming routes must not promote a declared-but-unarmed rewind block -
        the adversarial-review finding 3 property, re-asserted for the fourth
        block rather than assumed to carry over."""
        exp = {"routes": {"gating": True, "count": 1},
               "rewind": {"supersedeRows": {"min": 1}}}
        r = saveparse.evaluate_save_structure(exp, self.snap)
        self.assertEqual(saveparse.STATUS_PASS, r.status)
        self.assertEqual(("rewind", "routes"), r.blocks)
        self.assertEqual(("routes",), r.armed_blocks)
        self.assertEqual(("rewind.supersedeRows 0 < min 1",), r.mismatches)
        self.assertEqual((), r.armed_mismatches)

    def test_a_codec_reject_is_a_defined_mismatch_with_no_window_declared(self):
        node = _ROUTE_NODE[:_ROUTE_NODE.index(_STOP_HEAD)] + "\t\t\t}\n"
        snap = saveparse.parse_parsek_scenario(_committed(node))
        r = saveparse.evaluate_save_structure({"routes": {"count": 1}}, snap)
        self.assertTrue(any("would be DROPPED by RouteCodec" in m
                            for m in r.mismatches), r.mismatches)

    def test_an_unreadable_cycle_counter_is_a_defined_mismatch(self):
        node = _ROUTE_NODE.replace("skippedCycles = 1", "skippedCycles = x")
        snap = saveparse.parse_parsek_scenario(_committed(node))
        r = saveparse.evaluate_save_structure({"routes": {"count": 1}}, snap)
        self.assertTrue(any("no readable completedCycles/skippedCycles" in m
                            for m in r.mismatches), r.mismatches)

    def test_a_set_assertion_compares_membership_not_order(self):
        second = _ROUTE_NODE.replace("id = route-1", "id = route-2")
        snap = saveparse.parse_parsek_scenario(_committed(_ROUTE_NODE + second))
        exp = {"routes": {"gating": True, "ids": ["route-2", "route-1"]}}
        self.assertEqual(saveparse.STATUS_PASS,
                         saveparse.evaluate_save_structure(exp, snap).status)
        exp["routes"]["ids"] = ["route-1", "route-3"]
        r = saveparse.evaluate_save_structure(exp, snap)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertEqual(
            ("routes.ids ['route-1', 'route-2'] != ['route-1', 'route-3']",),
            r.armed_mismatches)

    def test_an_unreadable_save_gates_the_routes_block(self):
        r = saveparse.evaluate_save_structure(
            {"routes": {"gating": True, "count": 1}}, None)
        self.assertEqual(saveparse.STATUS_FAIL, r.status)
        self.assertEqual(("save unreadable: missing persistent.sfs",),
                         r.armed_mismatches)

    def test_a_declared_assertion_less_block_warns(self):
        warns = saveparse.save_structure_expectation_warnings({"routes": {}})
        self.assertEqual(1, len(warns))
        self.assertIn("expectations.routes", warns[0])

    def test_the_singular_reserved_near_miss_warns(self):
        """`route` (singular) is still in hlib.RESERVED_EXPECTATION_BLOCKS, so it
        is recorded SKIPPED and gates nothing. A one-character slip must not look
        like an armed gate."""
        self.assertEqual([], saveparse.reserved_route_block_warnings(
            {"routes": {"count": 1}}))
        warns = saveparse.reserved_route_block_warnings({"route": {"count": 1}})
        self.assertEqual(1, len(warns))
        self.assertIn("[expectations.routes], plural", warns[0])


class RouteFacetFixtureAgreementTests(unittest.TestCase):
    """ONE MEASUREMENT, TWO CONSUMERS. The builder's `ROUTE_FACET_PINS` and this
    file's `RECORDED_FIXTURES[...]["routes"]` are two spellings of one dict;
    without this cell they are two things to drift, which is the exact failure
    moving the pins off builder-side was meant to end."""

    def test_the_builder_and_the_sweep_pin_the_same_route_facet(self):
        path = os.path.join(TOOLS_DIR, "build_depot_route_recorded.py")
        spec = importlib.util.spec_from_file_location(
            "build_depot_route_recorded_facet_check", path)
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        self.assertEqual(
            CommittedFixtureSweepTests
            .RECORDED_FIXTURES["depot-route-recorded"]["routes"],
            module.ROUTE_FACET_PINS,
            "the fixture sweep and build_depot_route_recorded.py disagree about "
            "the committed route - re-derive both from "
            "saveparse.observed_routes_facets over the fixture bytes")

    def test_the_pinned_facet_is_what_the_parser_reads_off_the_bytes(self):
        path = os.path.join(FIXTURE_SAVES_DIR, "depot-route-recorded",
                            "persistent.sfs")
        snap = saveparse.parse_parsek_scenario(_read(path))
        self.assertEqual(
            CommittedFixtureSweepTests
            .RECORDED_FIXTURES["depot-route-recorded"]["routes"],
            saveparse.observed_routes_facets(snap))

    def test_the_interbody_builder_and_the_sweep_pin_the_same_route_facet(self):
        path = os.path.join(TOOLS_DIR, "build_interbody_route_recorded.py")
        spec = importlib.util.spec_from_file_location(
            "build_interbody_route_recorded_facet_check", path)
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        self.assertEqual(
            CommittedFixtureSweepTests
            .RECORDED_FIXTURES["interbody-route-recorded"]["routes"],
            module.ROUTE_FACET_PINS,
            "the fixture sweep and build_interbody_route_recorded.py disagree "
            "about the committed routes - re-derive both from "
            "saveparse.observed_routes_facets over the fixture bytes")

    def test_the_interbody_pinned_facet_is_what_the_parser_reads(self):
        path = os.path.join(FIXTURE_SAVES_DIR, "interbody-route-recorded",
                            "persistent.sfs")
        snap = saveparse.parse_parsek_scenario(_read(path))
        self.assertEqual(
            CommittedFixtureSweepTests
            .RECORDED_FIXTURES["interbody-route-recorded"]["routes"],
            saveparse.observed_routes_facets(snap))

    def test_the_interbody_fixture_is_the_corpus_only_cross_body_route(self):
        """THE claim the fixture exists to make, stated as a sweep.

        A route is inter-body when the origin body differs from a stop body, so
        a fixture is an inter-body subject exactly when its
        `originBodies` and `destinationBodies` censuses do not name the same
        single body. Before this harvest NO committed fixture was one, which is
        why the G10 lanes could not be authored even after the product fix.
        """
        cross = []
        for name, want in sorted(
                CommittedFixtureSweepTests.RECORDED_FIXTURES.items()):
            routes = want.get("routes") or {}
            origins = set(routes.get("originBodies") or {})
            dests = set(routes.get("destinationBodies") or {})
            if not origins or not dests:
                continue
            if origins != dests or len(origins) > 1 or len(dests) > 1:
                cross.append(name)
        self.assertEqual(["interbody-route-recorded"], cross)


def _stock_load_save(flightstate_body="", game_extra="", scenario_body=""):
    """A minimal GAME text with a FLIGHTSTATE, the two by-design Parsek traces
    stock writes (LoaderInfo, PARAMETERS > ParsekSettings) and a ParsekScenario
    node carrying Parsek's own surfaces."""
    return (
        "GAME\n{\n"
        "\tversion = 1.12.5\n"
        "\tPARAMETERS\n\t{\n\t\tParsekSettings\n\t\t{\n"
        "\t\t\tSamplingDensityLevel = Medium\n\t\t}\n\t}\n"
        "\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t\tscene = 5, 7, 8\n"
        "\t\tparsekSaveFormat = 1\n"
        "\t\tRECORDING_TREE\n\t\t{\n\t\t\tid = t1\n\t\t}\n"
        "\t\tPARSEK_TEST_BATCH_MARKER\n\t\t{\n\t\t}\n"
        + scenario_body +
        "\t}\n"
        "\tFLIGHTSTATE\n\t{\n\t\tversion = 1.12.5\n"
        + flightstate_body +
        "\t}\n"
        + game_extra +
        "\tLoaderInfo\n\t{\n\t\tParsek v1.0.0.0 = True\n\t\tParsek = True\n\t}\n"
        "}\n")


def _vessel(name, part_names, extra_part="", vessel_modules=""):
    parts = "".join(
        "\t\t\tPART\n\t\t\t{\n\t\t\t\tname = %s\n%s\t\t\t}\n" % (pn, extra_part)
        for pn in part_names)
    return ("\t\tVESSEL\n\t\t{\n\t\t\tname = %s\n\t\t\tpersistentId = 4242\n"
            "\t\t\tprst = True\n\t\t\tcln = False\n%s"
            "\t\t\tVESSELMODULES\n\t\t\t{\n%s\t\t\t}\n\t\t}\n"
            % (name, parts, vessel_modules))


class StockLoadabilityTests(unittest.TestCase):
    """The remove-Parsek-safely promise: nothing outside the ParsekScenario
    SCENARIO node that only Parsek can read (saveparse.stock_load_findings)."""

    def _findings(self, text):
        res = saveparse.parse_sfs(text)
        self.assertTrue(res.ok, res.error)
        return saveparse.stock_load_findings(res.root)

    def _kinds(self, text):
        return [f.kind for f in self._findings(text)]

    def test_clean_save_with_by_design_traces_has_no_findings(self):
        text = _stock_load_save(_vessel("Kerbal X", ["mk1pod.v2", "fuelTank"]))
        self.assertEqual((), self._findings(text))
        snap = saveparse.parse_parsek_scenario(text)
        self.assertTrue(snap.parsed, snap.error)
        self.assertEqual({"findings": 0, "kinds": {}, "first": []},
                         saveparse.observed_structure_facets(snap)["stockLoad"])

    def test_ghost_map_vessel_is_found(self):
        text = _stock_load_save(_vessel("Ghost: Kerbal X", ["sensorBarometer"]))
        found = self._findings(text)
        self.assertEqual([saveparse.STOCK_LOAD_GHOST_VESSEL], [f.kind for f in found])
        self.assertIn("Ghost: Kerbal X", found[0].detail)
        self.assertIn("4242", found[0].detail)
        self.assertTrue(found[0].path.startswith("GAME/FLIGHTSTATE[2]/VESSEL[0]"),
                        found[0].path)
        facet = saveparse.observed_structure_facets(
            saveparse.parse_parsek_scenario(text))["stockLoad"]
        self.assertEqual(1, facet["findings"])
        self.assertEqual({saveparse.STOCK_LOAD_GHOST_VESSEL: 1}, facet["kinds"])
        self.assertEqual(1, len(facet["first"]))

    def test_a_rivals_ghost_map_vessel_is_found(self):
        # Named after its player in place of "Ghost" (multiplayer).
        self.assertEqual([saveparse.STOCK_LOAD_GHOST_VESSEL], self._kinds(
            _stock_load_save(_vessel("Ana: Kerbal X", ["sensorBarometer"]))))
        self.assertEqual([], self._kinds(_stock_load_save(
            _vessel("Ana: Kerbal X", ["probeCoreSphere"]))))

    def test_player_craft_named_ghost_is_not_a_ghost(self):
        # The prefix alone is a player's choice; the ghost is the prefix AND the
        # lone barometer part.
        self.assertEqual([], self._kinds(_stock_load_save(
            _vessel("Ghost: Rocket", ["sensorBarometer", "fuelTank"]))))
        self.assertEqual([], self._kinds(_stock_load_save(
            _vessel("Ghost: Probe", ["probeCoreSphere"]))))
        self.assertEqual([], self._kinds(_stock_load_save(
            _vessel("Barometer Sat", ["sensorBarometer"]))))

    def test_parsek_part_module_is_found(self):
        module = "\t\t\t\tMODULE\n\t\t\t\t{\n\t\t\t\t\tname = ModuleParsekGhost\n\t\t\t\t}\n"
        found = self._findings(_stock_load_save(_vessel("Kerbal X", ["mk1pod.v2"], module)))
        self.assertEqual([saveparse.STOCK_LOAD_PARSEK_MODULE], [f.kind for f in found])
        self.assertIn("ModuleParsekGhost", found[0].detail)

    def test_stock_part_module_is_not_a_finding(self):
        module = "\t\t\t\tMODULE\n\t\t\t\t{\n\t\t\t\t\tname = ModuleCommand\n\t\t\t\t}\n"
        self.assertEqual([], self._kinds(_stock_load_save(
            _vessel("Kerbal X", ["mk1pod.v2"], module))))

    def test_parsek_vessel_module_is_found(self):
        vm = "\t\t\t\tParsekVesselModule\n\t\t\t\t{\n\t\t\t\t}\n"
        self.assertEqual([saveparse.STOCK_LOAD_PARSEK_MODULE], self._kinds(
            _stock_load_save(_vessel("Kerbal X", ["mk1pod.v2"], vessel_modules=vm))))

    def test_parsek_state_outside_the_scenario_is_found(self):
        leaked = ("\tRECORDING_TREE\n\t{\n\t\tid = leaked\n\t}\n"
                  "\tPARSEK_TEST_BATCH_MARKER\n\t{\n\t}\n"
                  "\tSCENARIO\n\t{\n\t\tname = ParsekOtherScenario\n\t}\n")
        found = self._findings(_stock_load_save(game_extra=leaked))
        self.assertEqual([saveparse.STOCK_LOAD_PARSEK_NODE] * 3, [f.kind for f in found])
        self.assertEqual(["node 'RECORDING_TREE'", "node 'PARSEK_TEST_BATCH_MARKER'",
                          "scenario 'ParsekOtherScenario'"],
                         [f.detail for f in found])

    def test_parsek_key_outside_the_scenario_is_found(self):
        found = self._findings(_stock_load_save("\t\tparsekSaveFormat = 1\n"))
        self.assertEqual([saveparse.STOCK_LOAD_PARSEK_KEY], [f.kind for f in found])
        self.assertEqual("GAME/FLIGHTSTATE[2]", found[0].path)

    def test_by_design_exclusions_are_location_bound(self):
        # ParsekSettings is by design ONLY under PARAMETERS, LoaderInfo only
        # under GAME.
        stray = ("\tFLIGHTSTATE_EXTRA\n\t{\n"
                 "\t\tParsekSettings\n\t\t{\n\t\t}\n"
                 "\t\tLoaderInfo\n\t\t{\n\t\t\tParsek = True\n\t\t}\n\t}\n")
        found = self._findings(_stock_load_save(game_extra=stray))
        self.assertEqual([saveparse.STOCK_LOAD_PARSEK_NODE, saveparse.STOCK_LOAD_PARSEK_KEY],
                         [f.kind for f in found])

    def test_facet_lists_at_most_the_first_limit(self):
        many = "".join(_vessel("Ghost: G%d" % i, ["sensorBarometer"]) for i in range(8))
        facet = saveparse.observed_structure_facets(
            saveparse.parse_parsek_scenario(_stock_load_save(many)))["stockLoad"]
        self.assertEqual(8, facet["findings"])
        self.assertEqual(saveparse.STOCK_LOAD_FIRST_LIMIT, len(facet["first"]))

    def test_every_committed_fixture_save_is_stock_loadable(self):
        """Every committed .sfs (persistent saves, rewind-point quicksaves,
        donor originals) is a real save a flight produced: none may carry
        anything only Parsek can read outside its SCENARIO node."""
        fixtures_root = os.path.join(HARNESS_ROOT, "fixtures")
        scanned = 0
        rp_quicksaves = 0
        dirty = {}
        for dirpath, _, files in os.walk(fixtures_root):
            for fn in sorted(files):
                # A compressed Re-Fly point (`<rpId>.sfs.gz`) is parsed decoded.
                if not (fn.endswith(".sfs") or fn.endswith(".sfs.gz")):
                    continue
                path = os.path.join(dirpath, fn)
                if fn.endswith(".gz"):
                    with open(path, "rb") as fh:
                        text = gzip.decompress(fh.read()).decode("utf-8", errors="replace")
                else:
                    text = _read(path)
                res = saveparse.parse_sfs(text)
                rel = os.path.relpath(path, HARNESS_ROOT)
                self.assertTrue(res.ok, "%s: %s" % (rel, res.error))
                scanned += 1
                if os.path.basename(dirpath) == "RewindPoints":
                    rp_quicksaves += 1
                found = saveparse.stock_load_findings(res.root)
                if found:
                    dirty[rel] = [f.describe() for f in found]
        # Anti-vacuity: the sweep must actually read the committed corpus.
        self.assertGreaterEqual(scanned, 100)
        self.assertGreater(rp_quicksaves, 0)
        self.assertEqual({}, dirty)

    def test_ghost_signature_tracks_the_csharp_writer(self):
        src_dir = os.path.join(HARNESS_ROOT, "..", "Source", "Parsek")
        presence = _read(os.path.join(src_dir, "Ghost", "GhostMapPresence.cs"))
        self.assertIn('GhostVesselNamePrefix = "%s";'
                      % saveparse.GHOST_MAP_VESSEL_NAME_PREFIX, presence)
        # The node build lives in the GhostMapVessels service; the name prefix stays in
        # GhostMapPresence, which composes the name the service is handed.
        service = _read(os.path.join(src_dir, "Ghost", "GhostMapVessels.cs"))
        self.assertIn('ProtoVessel.CreatePartNode("%s", 0)'
                      % saveparse.GHOST_MAP_VESSEL_PART_NAME, service)

    def test_parsek_ships_no_part_or_vessel_module(self):
        """The module check keys on "parsek" in a module name. That covers every
        module Parsek could write only while Parsek declares none: a new
        PartModule / VesselModule subclass reds here so the check is extended
        to its name."""
        src_dir = os.path.join(HARNESS_ROOT, "..", "Source", "Parsek")
        base = re.compile(r":\s*(PartModule|VesselModule)\b")
        hits = []
        for dirpath, _, files in os.walk(src_dir):
            for fn in files:
                if not fn.endswith(".cs"):
                    continue
                text = _read(os.path.join(dirpath, fn))
                # Strip line comments so prose never counts.
                text = "\n".join(l.split("//", 1)[0] for l in text.splitlines())
                for m in base.finditer(text):
                    hits.append("%s: %s" % (fn, m.group(0)))
        self.assertEqual([], hits)



class ForeignAnchorFacetTests(unittest.TestCase):
    """Looped station dock step 4: a recording's FOREIGN_ANCHOR children (the live
    vessels outside the tree its active recorder anchored to) become the
    ``foreignAnchors`` structure facet, counted the way the C# reader keeps them."""

    _NODES = (
        "\t\t\t\tFOREIGN_ANCHOR\n\t\t\t\t{\n"
        "\t\t\t\t\tpid = 2450432355\n"
        "\t\t\t\t\tguid = 6f1c2d3e4a5b46c7a8b9c0d1e2f30415\n"
        "\t\t\t\t\tname = Station\n"
        "\t\t\t\t\tfirstUT = 8900.5\n"
        "\t\t\t\t}\n"
        "\t\t\t\tFOREIGN_ANCHOR\n\t\t\t\t{\n"
        "\t\t\t\t\tname = No Pid\n"
        "\t\t\t\t}\n")

    def _with_anchor(self):
        marker = "\t\t\t\trecordingGroup = Rewind-B9\n\t\t\t}\n"
        self.assertIn(marker, B9_MERGED_SFS)
        return B9_MERGED_SFS.replace(
            marker, "\t\t\t\trecordingGroup = Rewind-B9\n" + self._NODES + "\t\t\t}\n", 1)

    def test_the_pid_is_read_and_a_pidless_node_is_skipped(self):
        snap = saveparse.parse_parsek_scenario(self._with_anchor())
        rows = [r for t in snap.trees for r in t.recordings if r.foreign_anchor_pids]
        self.assertEqual(1, len(rows))
        self.assertEqual("b9-stack-root", rows[0].recording_id)
        self.assertEqual((2450432355,), rows[0].foreign_anchor_pids)
        obs = saveparse.observed_structure_facets(snap)
        self.assertEqual(1, obs["recordings"]["structure"]["foreignAnchors"])

    def test_a_save_without_the_node_reads_zero(self):
        obs = saveparse.observed_structure_facets(saveparse.parse_parsek_scenario(B9_MERGED_SFS))
        self.assertEqual(0, obs["recordings"]["structure"]["foreignAnchors"])

    def test_the_window_reports_and_gates_like_every_scalar_facet(self):
        exp = {"recordings": {"structure": {"foreignAnchors": {"min": 1}}}}
        self.assertEqual([], saveparse.validate_structure_expectations(
            exp["recordings"]["structure"]))
        miss = saveparse.evaluate_save_structure(
            exp, saveparse.parse_parsek_scenario(B9_MERGED_SFS))
        self.assertEqual(saveparse.STATUS_REPORT, miss.status)
        self.assertTrue(any("foreignAnchors" in m for m in miss.mismatches), miss.mismatches)
        hit = saveparse.evaluate_save_structure(
            exp, saveparse.parse_parsek_scenario(self._with_anchor()))
        self.assertEqual((), hit.mismatches)
        armed = {"recordings": {"structure": {"gating": True, "foreignAnchors": {"min": 1}}}}
        self.assertEqual(saveparse.STATUS_FAIL, saveparse.evaluate_save_structure(
            armed, saveparse.parse_parsek_scenario(B9_MERGED_SFS)).status)

    def test_the_node_name_is_the_csharp_writer_literal(self):
        path = os.path.join(_REPO_ROOT_FOR_FOREIGN_ANCHOR, "Source", "Parsek", "Recording",
                            "ForeignAnchorList.cs")
        with open(path, encoding="utf-8") as f:
            text = f.read()
        self.assertIn('NodeName = "%s"' % saveparse.FOREIGN_ANCHOR_NODE, text)
        self.assertIn('"pid"', text)


_REPO_ROOT_FOR_FOREIGN_ANCHOR = os.path.abspath(
    os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))


if __name__ == "__main__":  # pragma: no cover
    unittest.main()
