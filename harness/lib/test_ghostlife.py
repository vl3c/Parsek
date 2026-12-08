"""Unit tests for ghostlife.py, the pure ghost-mesh lifecycle verifier core.

Runnable with the stdlib runner only (NO pytest, NO KSP, NO network)::

    python -m unittest discover -s harness/lib

Three corpora, deliberately:

1. PRODUCTION-SHAPED synthetic log text, authored against the C# emitters
   (``GhostRenderTrace.BuildPrefix`` + ``GhostPlaybackEngine.
   EmitMeshLifecycleTrace``) rather than pasted out of a KSP.log. Every
   load-bearing quirk is exercised: spaces in the vessel name, spaces in the
   destroy reason, ``NaN`` / ``Infinity`` UTs, negative ghost indices, the
   ``<none>`` sentinels ``Token`` / ``ShortId`` emit for an empty id, and a
   ``recId`` whose spaces the producer has already underscored.

2. ADVERSARIAL text: a line that merely NAMES ``phase=MeshSpawned`` without the
   subsystem tag (the ``_anomaly_reasons`` lesson - S1.7's first flight red on a
   TestRunner line whose diagnostic label happened to contain the token), a
   tagged line whose fields are torn, a tagged line whose tail lost its
   ``reason=``, an empty log, and a ``None`` log.

3. A SOURCE-DERIVED GUARD over the two C# emitters (``EmitterSourceGuardTests``).
   Read that class's docstring before touching it: this repo has been bitten
   three times by regexes over C# source reading COMMENTS as code, so the parse
   there is deliberately narrow (one extracted expression, one brace-matched
   body, comment text stripped first) and never a whole-file scan.

The binding property throughout: a declared block over a log with ZERO
``MeshSpawned`` lines is a MISMATCH, never a vacuous pass. That is the whole
point of the row - it exists to catch ghosts that never rendered, and "nothing
rendered" is exactly what a bare count-based clause would green off.
"""

import os
import re
import unittest

import ghostlife
import saveparse

LIB_DIR = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(LIB_DIR)
REPO_ROOT = os.path.dirname(HARNESS_ROOT)
PARSEK_SOURCE_DIR = os.path.join(REPO_ROOT, "Source", "Parsek")

TAG = ghostlife.TRACE_SUBSYSTEM_TAG


def line(phase, rec_id="rec00001aaaabbbbccccddddeeeeffff", ghost_index=0,
         frame=1234, current_ut="1000.000", playback_ut="1000.000",
         vessel="Test Craft", reason=None, level="INFO", tag=TAG):
    """One production-shaped lifecycle line.

    Built field by field in BuildPrefix's emit order rather than as one literal,
    so a cell that needs to vary ONE field cannot accidentally vary the shape
    too. ``rec=`` is derived the way ``ShortId`` derives it (first 8 chars).
    """
    if reason is None:
        reason = (ghostlife.SPAWN_REASON if phase == ghostlife.PHASE_SPAWNED
                  else "playback completed")
    short = rec_id[:8] if len(rec_id) > 8 else rec_id
    return ("[Parsek][%s]%s phase=%s rec=%s recId=%s ghostIndex=%d frame=%d "
            "currentUT=%s playbackUT=%s vessel=%s reason=%s"
            % (level, tag, phase, short, rec_id, ghost_index, frame,
               current_ut, playback_ut, vessel, reason))


def log(*lines):
    """A log body with realistic NOISE around the lifecycle lines: the scanner
    has to survive a file that is overwhelmingly not its own subsystem."""
    body = ["[LOG 00:00:00.000] some stock KSP chatter",
            "[Parsek][INFO][Engine] Ghost #0 \"Test Craft\" created"]
    body.extend(lines)
    body.append("[Parsek][VERBOSE][Recorder] sampled 42 points")
    return "\n".join(body) + "\n"


class ParserTests(unittest.TestCase):
    def test_a_spawn_and_a_destroy_parse_every_field(self):
        snap = ghostlife.parse_ghost_lifecycle(log(
            line(ghostlife.PHASE_SPAWNED, rec_id="abcdef0123456789", ghost_index=3,
                 frame=99, current_ut="12.500", playback_ut="7.250",
                 vessel="Kerbal X"),
            line(ghostlife.PHASE_DESTROYED, rec_id="abcdef0123456789", ghost_index=3,
                 frame=180, current_ut="20.000", playback_ut="14.750",
                 vessel="Kerbal X", reason="playback completed")))
        self.assertTrue(snap.parsed)
        self.assertEqual(0, snap.malformed)
        self.assertEqual(2, len(snap.lines))
        spawn = snap.spawns[0]
        self.assertEqual(ghostlife.PHASE_SPAWNED, spawn.phase)
        self.assertEqual("abcdef01", spawn.rec)
        self.assertEqual("abcdef0123456789", spawn.rec_id)
        self.assertEqual(3, spawn.ghost_index)
        self.assertEqual(99, spawn.frame)
        self.assertEqual("12.500", spawn.current_ut)
        self.assertEqual("7.250", spawn.playback_ut)
        self.assertEqual("Kerbal X", spawn.vessel)
        self.assertEqual("ghost-created", spawn.reason)
        self.assertEqual("playback completed", snap.destroys[0].reason)

    def test_spaces_survive_in_both_tail_fields(self):
        # The whole reason the tail is cut by string search instead of tokenised.
        # A whitespace split would truncate BOTH of these.
        snap = ghostlife.parse_ghost_lifecycle(log(
            line(ghostlife.PHASE_DESTROYED, vessel="Jebediah Kerman's Big Rocket Mk2",
                 reason="auto-followed to next stage")))
        self.assertEqual(1, len(snap.destroys))
        self.assertEqual("Jebediah Kerman's Big Rocket Mk2", snap.destroys[0].vessel)
        self.assertEqual("auto-followed to next stage", snap.destroys[0].reason)

    def test_the_documented_destroy_reasons_all_round_trip(self):
        reasons = ["playback completed", "watch hold expired",
                   "auto-followed to next stage", "lifecycle"]
        snap = ghostlife.parse_ghost_lifecycle(log(*[
            line(ghostlife.PHASE_DESTROYED, rec_id="r%d" % i, reason=r)
            for i, r in enumerate(reasons)]))
        self.assertEqual(reasons, [d.reason for d in snap.destroys])

    def test_a_vessel_name_containing_the_word_reason_still_cuts_at_the_field(self):
        # `reason` as a WORD in a vessel name must not fool the cut - only the
        # ` reason=` FIELD separator does. (A vessel literally named
        # "... reason=..." would still fool it; that is documented in the module
        # and is not a shape KSP can produce from the VAB.)
        snap = ghostlife.parse_ghost_lifecycle(log(
            line(ghostlife.PHASE_DESTROYED, vessel="The Reason Probe",
                 reason="playback completed")))
        self.assertEqual("The Reason Probe", snap.destroys[0].vessel)
        self.assertEqual("playback completed", snap.destroys[0].reason)

    def test_non_finite_uts_parse_as_the_producer_writes_them(self):
        # GhostRenderTrace.FormatDouble emits these three verbatim; a float()
        # over them would raise or invent a value, so they stay strings.
        for raw in ("NaN", "Infinity", "-Infinity"):
            with self.subTest(ut=raw):
                snap = ghostlife.parse_ghost_lifecycle(log(
                    line(ghostlife.PHASE_SPAWNED, current_ut=raw, playback_ut=raw)))
                self.assertEqual(1, len(snap.spawns))
                self.assertEqual(raw, snap.spawns[0].current_ut)
                self.assertEqual(raw, snap.spawns[0].playback_ut)

    def test_the_none_sentinels_and_a_negative_index_parse(self):
        # ShortId / Token both emit "<none>" for an empty id, and a ghost index
        # is an int the engine can hand out below zero on a degenerate state.
        snap = ghostlife.parse_ghost_lifecycle(log(
            line(ghostlife.PHASE_SPAWNED, rec_id="<none>", ghost_index=-1,
                 vessel="Unknown")))
        self.assertEqual(1, len(snap.spawns))
        self.assertEqual("<none>", snap.spawns[0].rec_id)
        self.assertEqual(-1, snap.spawns[0].ghost_index)

    def test_an_underscored_recid_parses_as_one_token(self):
        # Token() replaces spaces with underscores, so recId is single-token BY
        # CONSTRUCTION - the parser relies on that and this pins it.
        snap = ghostlife.parse_ghost_lifecycle(log(
            line(ghostlife.PHASE_SPAWNED, rec_id="my_recording_id_with_spaces")))
        self.assertEqual("my_recording_id_with_spaces", snap.spawns[0].rec_id)

    def test_a_line_without_the_subsystem_tag_is_not_a_hit(self):
        # THE ANCHORING PROPERTY. A log line that merely NAMES the phase token -
        # a TestRunner diagnostic, a quoted comment, a report pasted into the log
        # - must not count as a ghost mesh. This is hlib's `_anomaly_reasons`
        # lesson, which cost S1.7 a flight.
        noise = ("[Parsek][INFO][TestRunner] checking for phase=MeshSpawned "
                 "rec=deadbeef recId=deadbeefcafe ghostIndex=0 frame=1 "
                 "currentUT=0.000 playbackUT=0.000 vessel=X reason=probe")
        snap = ghostlife.parse_ghost_lifecycle(log(noise))
        self.assertEqual((), snap.lines)
        self.assertEqual(0, snap.malformed)

    def test_an_unrelated_tracer_phase_is_ignored(self):
        # GhostRenderTrace emits many other phases; only the two lifecycle ones
        # are this row's business, and a FrameStart line must not be malformed.
        snap = ghostlife.parse_ghost_lifecycle(log(
            "[Parsek][VERBOSE]%s phase=FrameStart rec=abcdef01 recId=abcdef012345 "
            "ghostIndex=0 frame=5 currentUT=1.000 playbackUT=1.000 "
            "reason=first-seen" % TAG))
        self.assertEqual((), snap.lines)
        self.assertEqual(0, snap.malformed)

    def test_a_torn_line_counts_malformed_and_never_silently_drops(self):
        # A producer-shape change must show up as a nonzero malformed count
        # beside a collapsed spawn count, not as a bare zero.
        snap = ghostlife.parse_ghost_lifecycle(log(
            "[Parsek][INFO]%s phase=MeshSpawned rec=abcdef01 ghostIndex=notanint" % TAG))
        self.assertEqual((), snap.lines)
        self.assertEqual(1, snap.malformed)

    def test_a_tail_with_no_reason_field_counts_malformed(self):
        snap = ghostlife.parse_ghost_lifecycle(log(
            "[Parsek][INFO]%s phase=MeshDestroyed rec=abcdef01 recId=abcdef012345 "
            "ghostIndex=0 frame=7 currentUT=1.000 playbackUT=1.000 "
            "vessel=Test Craft" % TAG))
        self.assertEqual((), snap.lines)
        self.assertEqual(1, snap.malformed)

    def test_an_empty_log_parses_clean_and_a_none_log_does_not(self):
        # "We looked and saw none" and "we never looked" are different
        # statements, and the evaluator says each of them differently.
        empty = ghostlife.parse_ghost_lifecycle("")
        self.assertTrue(empty.parsed)
        self.assertEqual((), empty.lines)
        self.assertEqual("", empty.error)
        absent = ghostlife.parse_ghost_lifecycle(None)
        self.assertFalse(absent.parsed)
        self.assertEqual((), absent.lines)
        self.assertTrue(absent.error)

    def test_crlf_text_parses(self):
        # collect-logs snapshots a Windows KSP.log; splitlines() handles it, and
        # a trailing \r must not ride into the reason.
        body = log(line(ghostlife.PHASE_DESTROYED, reason="watch hold expired"))
        snap = ghostlife.parse_ghost_lifecycle(body.replace("\n", "\r\n"))
        self.assertEqual(1, len(snap.destroys))
        self.assertEqual("watch hold expired", snap.destroys[0].reason)


class FacetTests(unittest.TestCase):
    def test_distinct_recordings_versus_lines(self):
        # `spawned` counts DISTINCT recordings; spawnLines counts LINES. One
        # ghost respawning five times (loop playback / overlap retarget) is one
        # spawned recording, and collapsing the two would let a single looping
        # ghost satisfy a `{ min = 3 }` fleet floor.
        snap = ghostlife.parse_ghost_lifecycle(log(
            line(ghostlife.PHASE_SPAWNED, rec_id="aaa"),
            line(ghostlife.PHASE_SPAWNED, rec_id="aaa"),
            line(ghostlife.PHASE_SPAWNED, rec_id="bbb"),
            line(ghostlife.PHASE_DESTROYED, rec_id="aaa"),
            line(ghostlife.PHASE_DESTROYED, rec_id="aaa"),
            line(ghostlife.PHASE_DESTROYED, rec_id="bbb")))
        f = ghostlife.observed_ghost_lifecycle_facets(snap)[ghostlife.GHOST_LIFECYCLE_BLOCK]
        self.assertEqual(2, f["spawned"])
        self.assertEqual(3, f["spawnLines"])
        self.assertEqual(3, f["destroyLines"])
        self.assertEqual(2, f["destroyedRecordings"])
        self.assertEqual(["aaa", "bbb"], f["spawnedRecordingIds"])
        self.assertEqual([], f["unbalanced"])

    def test_the_reason_census_is_sorted_and_counts_every_raise(self):
        snap = ghostlife.parse_ghost_lifecycle(log(
            line(ghostlife.PHASE_DESTROYED, rec_id="a", reason="watch hold expired"),
            line(ghostlife.PHASE_DESTROYED, rec_id="b", reason="playback completed"),
            line(ghostlife.PHASE_DESTROYED, rec_id="c", reason="playback completed")))
        f = ghostlife.observed_ghost_lifecycle_facets(snap)[ghostlife.GHOST_LIFECYCLE_BLOCK]
        self.assertEqual({"playback completed": 2, "watch hold expired": 1},
                         f["destroyedReasons"])
        self.assertEqual(["playback completed", "watch hold expired"],
                         list(f["destroyedReasons"]))

    def test_a_blank_reason_rides_as_blank_rather_than_being_dropped(self):
        # A reason the writer could not name is still a destroy.
        snap = ghostlife.parse_ghost_lifecycle(log(
            line(ghostlife.PHASE_DESTROYED, reason="")))
        f = ghostlife.observed_ghost_lifecycle_facets(snap)[ghostlife.GHOST_LIFECYCLE_BLOCK]
        self.assertEqual({"(blank)": 1}, f["destroyedReasons"])

    def test_unbalanced_carries_the_vessel_name(self):
        # An 8-char prefix and a 32-hex id name nothing an operator can act on.
        snap = ghostlife.parse_ghost_lifecycle(log(
            line(ghostlife.PHASE_SPAWNED, rec_id="leaky01", vessel="Munar Lander"),
            line(ghostlife.PHASE_SPAWNED, rec_id="clean01", vessel="Kerbal X"),
            line(ghostlife.PHASE_DESTROYED, rec_id="clean01", vessel="Kerbal X")))
        rows = ghostlife.unbalanced_recordings(snap)
        self.assertEqual(1, len(rows))
        self.assertEqual("leaky01", rows[0]["recId"])
        self.assertEqual("Munar Lander", rows[0]["vessel"])

    def test_balance_is_per_recording_not_per_ghost_index(self):
        # The deliberate weakening documented on `unbalanced_recordings`:
        # ghostIndex is REUSED across spawns, so a per-index ledger would call a
        # legitimate respawn cycle unbalanced.
        snap = ghostlife.parse_ghost_lifecycle(log(
            line(ghostlife.PHASE_SPAWNED, rec_id="aaa", ghost_index=0),
            line(ghostlife.PHASE_DESTROYED, rec_id="aaa", ghost_index=0),
            line(ghostlife.PHASE_SPAWNED, rec_id="aaa", ghost_index=0)))
        self.assertEqual((), ghostlife.unbalanced_recordings(snap))

    def test_an_unreadable_log_measures_nothing_rather_than_zero(self):
        # ABSENT means "not measured", never zero - the facet convention.
        self.assertEqual({}, ghostlife.observed_ghost_lifecycle_facets(None))
        self.assertEqual({}, ghostlife.observed_ghost_lifecycle_facets(
            ghostlife.parse_ghost_lifecycle(None)))

    def test_every_window_key_is_an_unconditional_facet_key(self):
        # The anti-default pin: a window over a facet the module does not always
        # measure could only ever be answered by a default, and a defaulted zero
        # passes a `{max = 0}` clause off a surface that never ran.
        f = ghostlife.observed_ghost_lifecycle_facets(
            ghostlife.parse_ghost_lifecycle(""))[ghostlife.GHOST_LIFECYCLE_BLOCK]
        for key in ghostlife.GHOST_LIFECYCLE_WINDOW_KEYS:
            self.assertIn(key, f, key)


class SpecSurfaceTests(unittest.TestCase):
    def _errs(self, block):
        return ghostlife.validate_ghost_lifecycle_expectations(block)

    def test_no_block_is_valid(self):
        self.assertEqual([], self._errs(None))

    def test_a_non_table_block_is_refused(self):
        self.assertTrue(self._errs(["spawned"]))

    def test_unknown_key_is_a_spec_error(self):
        errs = self._errs({"spawnd": {"min": 1}})
        self.assertEqual(1, len(errs), errs)
        self.assertIn("unknown key(s)", errs[0])
        self.assertIn("spawnd", errs[0])

    def test_the_accepted_key_set_is_exactly_the_ten(self):
        # Four keys until 2026-09-10, when the two LINE-count windows joined for
        # the repeat-rewind lane (GS-9): the distinct `spawned` count and the
        # set-based balance ledger cannot see a second replay of the SAME
        # recordings leak a ghost. See SPAWN_LINES_KEY in ghostlife.py.
        # Six until 2026-09-24, when ghostlife v2 added the `cycleLines` window
        # (LoopCycle census) and the per-vessel-name `vessels` table.
        # Eight until 2026-09-26, when v3 added the `attitude` sub-table (D6
        # attitude-preservation, the AfterUpdate dRotDeg residual).
        # Nine until 2026-09-27, when v4 added the `peakLive` window (the
        # per-recording overlap cap lane OC-1).
        self.assertEqual(
            ("gating", "spawned", "spawnLines", "destroyLines", "cycleLines",
             "peakLive", "requireBalanced", "destroyedReasons", "vessels",
             "attitude"),
            ghostlife.GHOST_LIFECYCLE_BLOCK_KEYS)
        self.assertEqual(("spawned", "spawnLines", "destroyLines", "cycleLines",
                          "peakLive"),
                         ghostlife.GHOST_LIFECYCLE_WINDOW_KEYS)
        self.assertEqual(("forbidden", "required"),
                         ghostlife.DESTROYED_REASONS_BLOCK_KEYS)

    def test_gating_must_be_a_bool(self):
        self.assertTrue(any("must be a bool" in e
                            for e in self._errs({"gating": "true"})))

    def test_require_balanced_must_be_a_bool(self):
        self.assertTrue(any("requireBalanced" in e and "must be a bool" in e
                            for e in self._errs({"requireBalanced": "yes"})))

    def test_window_shapes(self):
        # EVERY window key runs the SAME grammar. Before the line windows joined,
        # `_validate_window` was called for `spawned` alone; a key added to the
        # window tuple without that loop would accept `spawnLines = "many"` and
        # then no-op at evaluation (the drifted-spec rule) - a window that states
        # an assertion and asserts nothing.
        for key in ghostlife.GHOST_LIFECYCLE_WINDOW_KEYS:
            with self.subTest(key=key):
                self.assertEqual([], self._errs({key: 3}))
                self.assertEqual([], self._errs({key: {"min": 1}}))
                self.assertEqual([], self._errs({key: {"min": 1, "max": 8}}))
                self.assertTrue(self._errs({key: {}}))
                self.assertTrue(self._errs({key: {"min": 5, "max": 2}}))
                self.assertTrue(self._errs({key: {"min": -1}}))
                self.assertTrue(self._errs({key: {"mn": 1}}))
                self.assertTrue(self._errs({key: True}))
                self.assertTrue(self._errs({key: "many"}))
                # The error names the key it is about, so a spec author can find
                # which of three windows is malformed.
                self.assertTrue(any(key in e for e in self._errs({key: "many"})))

    def test_an_armed_min_zero_window_is_refused(self):
        for key in ghostlife.GHOST_LIFECYCLE_WINDOW_KEYS:
            with self.subTest(key=key):
                errs = self._errs({"gating": True, key: {"min": 0}})
                self.assertTrue(any("can never red" in e and key in e
                                    for e in errs), errs)
                # ...but with a max it CAN red, so it is legal.
                self.assertEqual([], self._errs({"gating": True,
                                                 key: {"min": 0, "max": 4}}))
        # REPORT-ONLY, the same shape is legal: it gates nothing either way.
        self.assertEqual([], self._errs({"destroyLines": {"min": 0}}))

    def test_an_armed_bare_block_is_LEGAL_and_that_is_deliberate(self):
        # The one notch saveparse / rendercompose carry and this module does NOT.
        # An armed bare block still asserts "at least one ghost mesh spawned, and
        # every one that spawned was destroyed" - the vacuity floor plus the
        # requireBalanced default - so refusing it would refuse the block's most
        # useful minimal form. Asserted here so a future copy-paste of the
        # sibling notch has to argue with a test.
        self.assertEqual([], self._errs({"gating": True}))

    def test_destroyed_reasons_shapes(self):
        self.assertEqual([], self._errs(
            {"destroyedReasons": {"forbidden": ["exploded", "^kraken"]}}))
        self.assertTrue(self._errs({"destroyedReasons": ["exploded"]}))
        self.assertTrue(self._errs({"destroyedReasons": {}}))
        self.assertTrue(self._errs({"destroyedReasons": {"forbiden": ["x"]}}))
        self.assertTrue(self._errs({"destroyedReasons": {"forbidden": []}}))
        self.assertTrue(self._errs({"destroyedReasons": {"forbidden": "exploded"}}))
        self.assertTrue(self._errs({"destroyedReasons": {"forbidden": [7]}}))

    def test_a_bad_regex_is_a_pre_launch_error(self):
        # The logContracts precedent: a broken pattern found post-flight costs a
        # whole KSP boot, and an evaluator that swallowed the compile error would
        # report "nothing matched" for a clause that never ran.
        errs = self._errs({"destroyedReasons": {"forbidden": ["(unclosed"]}})
        self.assertTrue(any("not a valid regex" in e for e in errs), errs)

    def test_declared_and_armed_and_the_declared_copy(self):
        exp = {"ghostLifecycle": {"spawned": {"min": 1}}}
        self.assertEqual(("ghostLifecycle",),
                         ghostlife.declared_ghost_lifecycle_blocks(exp))
        self.assertEqual((), ghostlife.armed_ghost_lifecycle_blocks(exp))
        self.assertFalse(ghostlife.gating_armed(exp))
        exp["ghostLifecycle"]["gating"] = True
        self.assertEqual(("ghostLifecycle",),
                         ghostlife.armed_ghost_lifecycle_blocks(exp))
        self.assertTrue(ghostlife.gating_armed(exp))
        # `declared` is a COPY: a later mutation of the spec dict must not
        # rewrite the record of what ran (the 2026-08-25_1811 audit lesson).
        snapshot = ghostlife.declared_ghost_lifecycle_block(exp)
        exp["ghostLifecycle"]["spawned"] = {"min": 99}
        self.assertEqual({"min": 1}, snapshot["spawned"])
        self.assertIsNone(ghostlife.declared_ghost_lifecycle_block({}))

    def test_gating_key_is_imported_not_copied(self):
        # A copy would be a second literal to keep in step, and a drift would
        # make an armed block read as unarmed - silently.
        self.assertIs(saveparse.GATING_KEY, ghostlife.GATING_KEY)

    def test_the_window_validator_agrees_with_saveparse(self):
        # The copied-not-imported helpers must not drift from the originals.
        # Run BOTH over the same inputs (saveparse's copy is reached through its
        # public structure validator, which wraps the same private helper).
        cases = [3, {"min": 1}, {"min": 1, "max": 8}, {}, {"min": 5, "max": 2},
                 {"min": -1}, {"mn": 1}, True, "many"]
        for case in cases:
            with self.subTest(case=case):
                mine = bool(ghostlife.validate_ghost_lifecycle_expectations(
                    {"spawned": case}))
                theirs = bool(saveparse.validate_structure_expectations(
                    {"trees": case}))
                self.assertEqual(theirs, mine,
                                 "window grammar drifted from saveparse on %r" % (case,))


class TracerCouplingWarningTests(unittest.TestCase):
    """The ONE pre-launch warning: a declared block with no
    `SetSetting ghostRenderTracing = true` step measures nothing."""

    BLOCK = {"ghostLifecycle": {"spawned": {"min": 1}}}
    ON = {"cmd": "SetSetting",
          "args": {"name": "ghostRenderTracing", "value": "true"}}

    def test_no_block_no_warning(self):
        self.assertEqual([], ghostlife.ghost_lifecycle_expectation_warnings({}, []))

    def test_block_without_the_setting_warns(self):
        w = ghostlife.ghost_lifecycle_expectation_warnings(self.BLOCK, [
            {"cmd": "StartRecording"}, {"cmd": "FlushAndQuit"}])
        self.assertEqual(1, len(w), w)
        self.assertIn("ghostRenderTracing", w[0])
        self.assertIn("ZERO MeshSpawned", w[0])

    def test_block_with_the_setting_is_quiet(self):
        self.assertEqual([], ghostlife.ghost_lifecycle_expectation_warnings(
            self.BLOCK, [{"cmd": "StartRecording"}, self.ON]))

    def test_the_setting_turned_OFF_still_warns(self):
        off = {"cmd": "SetSetting",
               "args": {"name": "ghostRenderTracing", "value": "false"}}
        self.assertEqual(1, len(ghostlife.ghost_lifecycle_expectation_warnings(
            self.BLOCK, [off])))

    def test_a_different_tracer_does_not_satisfy_it(self):
        other = {"cmd": "SetSetting",
                 "args": {"name": "mapRenderTracing", "value": "true"}}
        self.assertEqual(1, len(ghostlife.ghost_lifecycle_expectation_warnings(
            self.BLOCK, [other])))

    def test_it_is_a_warning_and_never_an_error(self):
        # The deliberate break with the ExportRenderManifest coupling rule: the
        # vacuity floor already reds the tracer-off run, and an ERROR would
        # refuse that floor's own negative control.
        self.assertEqual([], ghostlife.validate_ghost_lifecycle_expectations(
            self.BLOCK["ghostLifecycle"]))


class EvaluatorTests(unittest.TestCase):
    HEALTHY = log(
        line(ghostlife.PHASE_SPAWNED, rec_id="aaa", vessel="Kerbal X"),
        line(ghostlife.PHASE_SPAWNED, rec_id="bbb", vessel="Munar Lander"),
        line(ghostlife.PHASE_DESTROYED, rec_id="aaa", vessel="Kerbal X",
             reason="playback completed"),
        line(ghostlife.PHASE_DESTROYED, rec_id="bbb", vessel="Munar Lander",
             reason="watch hold expired"))

    def _eval(self, block, text=None):
        exp = {} if block is None else {"ghostLifecycle": block}
        snap = ghostlife.parse_ghost_lifecycle(
            self.HEALTHY if text is None else text)
        return ghostlife.evaluate_ghost_lifecycle(exp, snap)

    def test_no_block_reports_facets_and_no_mismatches(self):
        r = self._eval(None)
        self.assertEqual(ghostlife.STATUS_REPORT, r.status)
        self.assertFalse(r.gating)
        self.assertEqual((), r.blocks)
        self.assertEqual((), r.mismatches)
        self.assertIsNone(r.declared)
        # Facets are recorded UNCONDITIONALLY - that is how a lane earns its
        # first honest window off a green report-only run.
        self.assertEqual(2, r.observed[ghostlife.GHOST_LIFECYCLE_BLOCK]["spawned"])

    def test_a_healthy_run_under_an_armed_block_passes(self):
        r = self._eval({"gating": True, "spawned": {"min": 1, "max": 8}})
        self.assertEqual(ghostlife.STATUS_PASS, r.status)
        self.assertTrue(r.gating)
        self.assertEqual((), r.mismatches)
        self.assertEqual(("ghostLifecycle",), r.armed_blocks)

    def test_zero_spawn_is_a_mismatch_and_that_is_the_whole_point(self):
        # THE VACUITY FLOOR. A declared block over a log with no MeshSpawned
        # lines must never read as a pass - this row exists to catch ghosts that
        # never rendered.
        r = self._eval({"spawned": {"min": 0, "max": 4}}, text=log())
        self.assertEqual(ghostlife.STATUS_REPORT, r.status)
        self.assertTrue(any("no MeshSpawned lines" in m for m in r.mismatches),
                        r.mismatches)
        # ...and the `{min = 0, max = 4}` window it would otherwise SATISFY does
        # not rescue it: the floor is independent of the window.
        self.assertFalse(any("spawned 0" in m for m in r.mismatches), r.mismatches)

    def test_zero_spawn_gates_when_armed(self):
        r = self._eval({"gating": True}, text=log())
        self.assertEqual(ghostlife.STATUS_FAIL, r.status)
        self.assertEqual(r.mismatches, r.armed_mismatches)

    def test_zero_spawn_with_no_block_is_silent(self):
        r = self._eval(None, text=log())
        self.assertEqual((), r.mismatches)

    def test_the_spawned_window_min_and_max_and_exact_pin(self):
        self.assertTrue(any("spawned 2 < min 5" in m
                            for m in self._eval({"spawned": {"min": 5}}).mismatches))
        self.assertTrue(any("spawned 2 > max 1" in m
                            for m in self._eval({"spawned": {"max": 1}}).mismatches))
        self.assertTrue(any("spawned 2 != 3" in m
                            for m in self._eval({"spawned": 3}).mismatches))
        self.assertEqual((), self._eval({"spawned": 2}).mismatches)

    def test_require_balanced_defaults_on(self):
        text = log(line(ghostlife.PHASE_SPAWNED, rec_id="leaky01",
                        vessel="Orbital Probe"))
        r = self._eval({}, text=text)
        hits = [m for m in r.mismatches if "requireBalanced" in m]
        self.assertEqual(1, len(hits), r.mismatches)
        self.assertIn("Orbital Probe", hits[0])
        self.assertIn("leaky01", hits[0])

    def test_require_balanced_can_be_opted_out(self):
        text = log(line(ghostlife.PHASE_SPAWNED, rec_id="leaky01"))
        r = self._eval({"requireBalanced": False}, text=text)
        self.assertEqual([], [m for m in r.mismatches if "requireBalanced" in m])
        # The vacuity floor is NOT what opted out - a spawn did happen.
        self.assertEqual((), r.mismatches)

    def test_require_balanced_reports_every_leaked_recording(self):
        text = log(line(ghostlife.PHASE_SPAWNED, rec_id="l1", vessel="A"),
                   line(ghostlife.PHASE_SPAWNED, rec_id="l2", vessel="B"),
                   line(ghostlife.PHASE_SPAWNED, rec_id="ok", vessel="C"),
                   line(ghostlife.PHASE_DESTROYED, rec_id="ok", vessel="C"))
        r = self._eval({}, text=text)
        hits = [m for m in r.mismatches if "requireBalanced" in m]
        self.assertEqual(2, len(hits), r.mismatches)

    def test_forbidden_reason_regex_matches_by_search(self):
        # `re.search`, the logContracts contract: a spec can forbid a SUBSTRING
        # without knowing the whole English phrase.
        text = log(line(ghostlife.PHASE_SPAWNED, rec_id="a", vessel="Doomed"),
                   line(ghostlife.PHASE_DESTROYED, rec_id="a", vessel="Doomed",
                        reason="vessel exploded on reentry"))
        r = self._eval({"destroyedReasons": {"forbidden": ["explod"]}}, text=text)
        hits = [m for m in r.mismatches if "forbidden destroy reason" in m]
        self.assertEqual(1, len(hits), r.mismatches)
        self.assertIn("Doomed", hits[0])
        self.assertIn("vessel exploded on reentry", hits[0])

    def test_forbidden_reason_that_never_fires_is_silent(self):
        r = self._eval({"destroyedReasons": {"forbidden": ["^kraken"]}})
        self.assertEqual((), r.mismatches)

    def test_forbidden_reason_counts_every_hit_and_names_the_first(self):
        text = log(line(ghostlife.PHASE_SPAWNED, rec_id="a"),
                   line(ghostlife.PHASE_DESTROYED, rec_id="a", vessel="First",
                        reason="destroyed by kraken"),
                   line(ghostlife.PHASE_SPAWNED, rec_id="b"),
                   line(ghostlife.PHASE_DESTROYED, rec_id="b", vessel="Second",
                        reason="destroyed by kraken"))
        r = self._eval({"destroyedReasons": {"forbidden": ["kraken"]}}, text=text)
        hits = [m for m in r.mismatches if "forbidden destroy reason" in m]
        self.assertEqual(1, len(hits))
        self.assertIn("2 MeshDestroyed line(s)", hits[0])
        self.assertIn("First", hits[0])

    def test_a_drifted_spec_shape_is_a_no_op_never_a_crash(self):
        # The saveparse rule: shapes rejected at spec validation are tolerated
        # here, because crashing the verifier chain would lose every other row's
        # evidence.
        for block in ({"spawned": "many"}, {"spawned": True},
                      {"destroyedReasons": ["exploded"]},
                      {"destroyedReasons": {"forbidden": "exploded"}},
                      {"destroyedReasons": {"forbidden": ["(unclosed"]}},
                      {"requireBalanced": "yes"}):
            with self.subTest(block=block):
                r = self._eval(block)
                self.assertIn(r.status, (ghostlife.STATUS_REPORT,))
                self.assertEqual((), tuple(
                    m for m in r.mismatches if "forbidden" in m))

    def test_a_non_bool_require_balanced_falls_back_to_the_default(self):
        text = log(line(ghostlife.PHASE_SPAWNED, rec_id="leaky01"))
        r = self._eval({"requireBalanced": "yes"}, text=text)
        self.assertTrue(any("requireBalanced" in m for m in r.mismatches))

    def test_an_absent_log_is_a_named_mismatch_under_a_declared_block(self):
        r = ghostlife.evaluate_ghost_lifecycle(
            {"ghostLifecycle": {"gating": True}}, None)
        self.assertEqual(ghostlife.STATUS_FAIL, r.status)
        self.assertTrue(any("log absent" in m for m in r.mismatches), r.mismatches)
        self.assertIsNone(r.parsed)
        # ...and the declared block is STILL recorded: a control flight that lost
        # its log has to say what it was carrying.
        self.assertEqual({"gating": True}, r.declared)

    def test_an_unreadable_log_is_a_named_mismatch_under_a_declared_block(self):
        r = ghostlife.evaluate_ghost_lifecycle(
            {"ghostLifecycle": {}}, ghostlife.parse_ghost_lifecycle(None))
        self.assertEqual(ghostlife.STATUS_REPORT, r.status)
        self.assertTrue(any("log unreadable" in m for m in r.mismatches), r.mismatches)
        self.assertEqual({}, r.observed)

    def test_an_unreadable_log_with_no_block_is_silent(self):
        r = ghostlife.evaluate_ghost_lifecycle({}, None)
        self.assertEqual((), r.mismatches)
        self.assertEqual(ghostlife.STATUS_REPORT, r.status)

    def test_mismatches_are_deduplicated_in_first_seen_order(self):
        text = log(line(ghostlife.PHASE_SPAWNED, rec_id="l1", vessel="A"),
                   line(ghostlife.PHASE_SPAWNED, rec_id="l1", vessel="A"))
        r = self._eval({"spawned": {"min": 4}}, text=text)
        self.assertEqual(len(set(r.mismatches)), len(r.mismatches))
        self.assertIn("min 4", r.mismatches[0])

    def test_report_only_mismatches_never_reach_armed_mismatches(self):
        r = self._eval({"spawned": {"min": 5}})
        self.assertTrue(r.mismatches)
        self.assertEqual((), r.armed_mismatches)
        self.assertEqual(ghostlife.STATUS_REPORT, r.status)

    def test_the_line_windows_min_and_max_and_exact_pin(self):
        # HEALTHY carries 2 spawn lines and 2 destroy lines.
        for key in ("spawnLines", "destroyLines"):
            with self.subTest(key=key):
                self.assertTrue(any("%s 2 < min 5" % key in m for m in
                                    self._eval({key: {"min": 5}}).mismatches))
                self.assertTrue(any("%s 2 > max 1" % key in m for m in
                                    self._eval({key: {"max": 1}}).mismatches))
                self.assertTrue(any("%s 2 != 3" % key in m for m in
                                    self._eval({key: 3}).mismatches))
                self.assertEqual((), self._eval({key: 2}).mismatches)

    def test_a_line_window_gates_when_armed(self):
        r = self._eval({"gating": True, "destroyLines": {"min": 3}})
        self.assertEqual(ghostlife.STATUS_FAIL, r.status)
        self.assertEqual(("ghostLifecycle.destroyLines 2 < min 3",),
                         r.armed_mismatches)
        r = self._eval({"gating": True, "spawnLines": 2, "destroyLines": 2})
        self.assertEqual(ghostlife.STATUS_PASS, r.status)

    def test_a_second_replay_leak_is_invisible_to_the_ledger_and_red_on_the_lines(self):
        # THE MOTIVATING SHAPE (GS-9, repeat rewind). The SAME two recordings
        # replay twice; in replay 2 the "Kerbal X Probe" ghost spawns and never
        # derenders. `spawned` counts distinct recIds (2 either way) and the
        # balance ledger is set-based ("destroyed at least once" - it was, in
        # replay 1), so both stay green. Only the line windows see it.
        replay = [line(ghostlife.PHASE_SPAWNED, rec_id="parent", vessel="Kerbal X"),
                  line(ghostlife.PHASE_SPAWNED, rec_id="probe", vessel="Kerbal X Probe"),
                  line(ghostlife.PHASE_DESTROYED, rec_id="parent", vessel="Kerbal X",
                       reason="watch hold expired"),
                  line(ghostlife.PHASE_DESTROYED, rec_id="probe",
                       vessel="Kerbal X Probe")]
        leaky_second = replay[:3]                      # probe never derenders
        text = log(*(replay + leaky_second))
        r = self._eval({"gating": True, "spawned": 2, "requireBalanced": True},
                       text=text)
        self.assertEqual(ghostlife.STATUS_PASS, r.status, r.mismatches)
        facets = r.observed[ghostlife.GHOST_LIFECYCLE_BLOCK]
        self.assertEqual((2, 4, 3, []),
                         (facets["spawned"], facets["spawnLines"],
                          facets["destroyLines"], facets["unbalanced"]))
        r = self._eval({"gating": True, "spawned": 2, "spawnLines": 4,
                        "destroyLines": 4}, text=text)
        self.assertEqual(ghostlife.STATUS_FAIL, r.status)
        self.assertEqual(("ghostLifecycle.destroyLines 3 != 4",), r.armed_mismatches)
        # ...and the healthy double replay passes the same armed block.
        r = self._eval({"gating": True, "spawned": 2, "spawnLines": 4,
                        "destroyLines": 4}, text=log(*(replay + replay)))
        self.assertEqual(ghostlife.STATUS_PASS, r.status, r.mismatches)


class EmitterSourceGuardTests(unittest.TestCase):
    """The parser's field order, pinned against the C# emitters it transcribes.

    HOW THIS PARSE IS DELIBERATELY NARROW, and why the narrowness is the point.
    A regex swept over a whole C# file reads COMMENTS AS CODE - this repo has
    been bitten by exactly that three times, and the failure mode is the bad one:
    the guard goes GREEN off a comment that quotes the shape while the real code
    has moved. So neither cell below scans a file. Each one:

      1. locates ONE anchor (a method signature) by exact string,
      2. extracts ONE region from it - the `return` EXPRESSION for BuildPrefix,
         the brace-matched BODY for EmitMeshLifecycleTrace,
      3. STRIPS `//` comment text from every line of that region BEFORE looking
         at it,
      4. and only then reads the ordered field literals out.

    Known and accepted limitation of step 3: a `//` inside a string literal
    would truncate that line. Neither region contains one (checked at authoring),
    and the alternative - a real C# lexer - is not worth carrying for two
    methods. If a future edit puts a URL in one of these strings, this guard
    goes conservative (it drops text) rather than permissive.

    These cells are SKIPPED, not failed, when Source/Parsek is absent: the
    harness suite must stay runnable from a checkout that has only harness/.
    """

    @classmethod
    def setUpClass(cls):
        if not os.path.isdir(PARSEK_SOURCE_DIR):
            raise unittest.SkipTest("Source/Parsek absent (harness-only checkout)")

    @staticmethod
    def _read(rel):
        with open(os.path.join(PARSEK_SOURCE_DIR, rel), "r",
                  encoding="utf-8", errors="replace") as fh:
            return fh.read()

    @staticmethod
    def _read_engine():
        """GhostPlaybackEngine is one partial class over GhostPlaybackEngine.cs and
        its GhostPlaybackEngine.<Area>.cs files: read them as one text, the main
        file first, then the rest in ordinal file-name order, each file whole."""
        parts = sorted(n for n in os.listdir(os.path.join(PARSEK_SOURCE_DIR, "Ghost"))
                       if n.startswith("GhostPlaybackEngine.") and n.endswith(".cs")
                       and n != "GhostPlaybackEngine.cs")
        if not parts:
            # A floor: a listing of the wrong folder would read the main file alone.
            raise AssertionError("no GhostPlaybackEngine.<Area>.cs beside Ghost/GhostPlaybackEngine.cs")
        return "\n".join(EmitterSourceGuardTests._read("Ghost/" + n)
                         for n in ["GhostPlaybackEngine.cs"] + parts)

    @staticmethod
    def _strip_comments(text):
        """Drop `//`-to-end-of-line from every line. See the class docstring for
        the accepted limitation."""
        out = []
        for ln in text.splitlines():
            cut = ln.find("//")
            out.append(ln if cut < 0 else ln[:cut])
        return "\n".join(out)

    @classmethod
    def _return_expression(cls, text, signature):
        """The single `return ...;` expression inside the method whose signature
        line is `signature`. Comments are stripped BEFORE the anchor search, so
        a comment that merely quotes the signature (the "regex read a comment
        as code" trap this class exists to avoid) cannot seat the anchor."""
        stripped = cls._strip_comments(text)
        at = stripped.index(signature)
        body = stripped[at:]
        start = body.index("return ")
        # A C# statement ends at the first `;` at depth 0 of any string; these
        # two expressions contain no `;` inside a literal, so a plain find is
        # exact here.
        end = body.index(";", start)
        return body[start:end + 1]

    @classmethod
    def _method_body(cls, text, signature):
        """The brace-matched body of the method whose signature line is
        `signature`. Comments stripped BEFORE the anchor search (see
        _return_expression) and before brace matching, so neither a quoted
        signature nor a `{` inside a comment can mislead the extraction."""
        stripped = cls._strip_comments(text)
        at = stripped.index(signature)
        body = stripped[at:]
        open_at = body.index("{")
        depth = 0
        for i in range(open_at, len(body)):
            if body[i] == "{":
                depth += 1
            elif body[i] == "}":
                depth -= 1
                if depth == 0:
                    return body[open_at:i + 1]
        raise AssertionError("unbalanced braces after %r" % (signature,))

    def test_build_prefix_emits_the_fields_in_the_parsed_order(self):
        src = self._read("Ghost/GhostRenderTrace.cs")
        expr = self._return_expression(src, "private static string BuildPrefix(")
        fields = re.findall(r'"\s*(\w+)=', expr)
        self.assertEqual(list(ghostlife.PREFIX_FIELDS), fields,
                         "GhostRenderTrace.BuildPrefix's field order moved; "
                         "ghostlife._LINE_RE parses the OLD order and would "
                         "report every lifecycle line as malformed")

    def test_build_prefix_joins_the_fields_with_single_spaces(self):
        # The NAME sweep above tolerates any joiner (`"\s*(\w+)=` matches a
        # zero-width gap), so a `", rec="` rewrite would pass it while
        # `_LINE_RE`'s `\s+rec=` reports every line malformed. Pin the joiner:
        # the first field opens its literal bare, every later field's literal
        # opens with exactly one space.
        src = self._read("Ghost/GhostRenderTrace.cs")
        expr = self._return_expression(src, "private static string BuildPrefix(")
        first = ghostlife.PREFIX_FIELDS[0]
        self.assertIn('"%s=' % first, expr,
                      "BuildPrefix no longer opens with %s=" % first)
        for name in ghostlife.PREFIX_FIELDS[1:]:
            self.assertIn('" %s=' % name, expr,
                          "BuildPrefix's separator before %s= is no longer a "
                          "single space; _LINE_RE's \\s+ anchors would report "
                          "every lifecycle line as malformed" % name)

    def test_the_tail_puts_vessel_before_reason(self):
        src = self._read_engine()
        body = self._method_body(src, "private static bool EmitMeshLifecycleTrace(")
        v, r = body.find("vessel="), body.find(" reason=")
        self.assertGreaterEqual(v, 0, "EmitMeshLifecycleTrace no longer emits vessel=")
        self.assertGreaterEqual(r, 0, "EmitMeshLifecycleTrace no longer emits ' reason='")
        self.assertLess(v, r, "vessel= and reason= swapped; ghostlife cuts the "
                              "tail at the LAST ' reason=' (rfind), which is "
                              "only correct while reason is the final field")

    def test_both_phase_tokens_are_live_call_sites(self):
        # The two phases are string ARGUMENTS at the call sites, not constants in
        # the emitter, so they are pinned where they are passed. Comments
        # stripped first - GhostPlaybackEngine.Diagnostics.cs discusses both tokens in prose
        # right above the emitter, which is exactly the trap this class exists
        # to avoid.
        src = self._strip_comments(self._read_engine())
        for phase in ghostlife.LIFECYCLE_PHASES:
            with self.subTest(phase=phase):
                self.assertIn('EmitMeshLifecycleTrace("%s"' % phase, src,
                              "no live EmitMeshLifecycleTrace call site passes "
                              "%r; ghostlife scans for a phase nothing emits"
                              % (phase,))

    def test_the_spawn_reason_token_is_the_one_the_call_site_passes(self):
        src = self._strip_comments(self._read_engine())
        self.assertIn('"%s"' % ghostlife.SPAWN_REASON, src)

    def test_the_subsystem_tag_matches_the_emitters_subsystem(self):
        # ParsekLog.Write renders "[Parsek][{level}][{subsystem}] {message}", and
        # the tracer routes through ParsekLog.Info("GhostRenderTrace", ...). The
        # ANCHOR depends on that spelling, so pin it at the emit site.
        src = self._strip_comments(self._read("Ghost/GhostRenderTrace.cs"))
        self.assertIn('ParsekLog.Info("GhostRenderTrace"', src)
        self.assertEqual("[GhostRenderTrace]", ghostlife.TRACE_SUBSYSTEM_TAG)


def cycle_line(cycle, prev, mode="reuse", rec_id="rec00001aaaabbbbccccddddeeeeffff",
               ghost_index=0, vessel="Test Craft", tag=TAG):
    """One production-shaped LoopCycle line (GhostPlaybackEngine.EmitLoopCycleTrace:
    the BuildPrefix fields, then cycle= prev= mode= and the vessel LAST)."""
    short = rec_id[:8] if len(rec_id) > 8 else rec_id
    return ("[Parsek][INFO]%s phase=LoopCycle rec=%s recId=%s ghostIndex=%d "
            "frame=77 currentUT=500.000 playbackUT=500.000 cycle=%d prev=%d "
            "mode=%s vessel=%s" % (tag, short, rec_id, ghost_index, cycle, prev,
                                   mode, vessel))


class GhostlifeV2Tests(unittest.TestCase):
    """v2 (ghost-replay Tier C): destroyedReasons.required, per-vessel windows and
    the LoopCycle census. The binding property: none of it moves a v1 facet."""

    DEBRIS = "Kerbal X Debris"

    def _debris_log(self, n_debris, destroy_reason="playback completed"):
        lines = [line(ghostlife.PHASE_SPAWNED, rec_id="parent0000000000", vessel="Kerbal X"),
                 line(ghostlife.PHASE_DESTROYED, rec_id="parent0000000000", vessel="Kerbal X")]
        for i in range(n_debris):
            rid = "debris%010d" % i
            lines.append(line(ghostlife.PHASE_SPAWNED, rec_id=rid, vessel=self.DEBRIS))
            lines.append(line(ghostlife.PHASE_DESTROYED, rec_id=rid, vessel=self.DEBRIS,
                              reason=destroy_reason))
        return log(*lines)

    def _eval(self, block, text):
        return ghostlife.evaluate_ghost_lifecycle(
            {"ghostLifecycle": block}, ghostlife.parse_ghost_lifecycle(text))

    def _errs(self, block):
        return ghostlife.validate_ghost_lifecycle_expectations(block)

    # ---- parser ----
    def test_a_loop_cycle_line_parses_every_field_and_keeps_the_vessel_spaces(self):
        snap = ghostlife.parse_ghost_lifecycle(log(
            cycle_line(5, 4, mode="overlap-demote", ghost_index=3,
                       vessel="Kerbal X Mk2 mode=odd")))
        self.assertEqual(0, snap.malformed)
        self.assertEqual((), snap.lines)
        self.assertEqual(1, len(snap.cycles))
        c = snap.cycles[0]
        self.assertEqual((5, 4, "overlap-demote", 3, "Kerbal X Mk2 mode=odd"),
                         (c.cycle, c.prev, c.mode, c.ghost_index, c.vessel))
        self.assertEqual("rec00001", c.rec)

    def test_a_torn_loop_cycle_line_counts_malformed(self):
        snap = ghostlife.parse_ghost_lifecycle(log(
            "[Parsek][INFO]%s phase=LoopCycle rec=x recId=x cycle=nope" % TAG))
        self.assertEqual(1, snap.malformed)
        self.assertEqual((), snap.cycles)

    def test_an_untagged_loop_cycle_line_is_not_a_hit(self):
        snap = ghostlife.parse_ghost_lifecycle(log(cycle_line(1, 0, tag="[Engine]")))
        self.assertEqual((), snap.cycles)
        self.assertEqual(0, snap.malformed)

    # ---- facets ----
    def test_loop_cycle_lines_move_no_v1_facet(self):
        base = self._debris_log(2)
        with_cycles = base + cycle_line(1, 0) + "\n" + cycle_line(2, 1) + "\n"
        f0 = ghostlife.observed_ghost_lifecycle_facets(
            ghostlife.parse_ghost_lifecycle(base))["ghostLifecycle"]
        f1 = ghostlife.observed_ghost_lifecycle_facets(
            ghostlife.parse_ghost_lifecycle(with_cycles))["ghostLifecycle"]
        for key in ("spawned", "spawnLines", "destroyLines", "destroyedRecordings",
                    "unbalanced", "spawnedRecordingIds", "destroyedReasons",
                    "spawnReasons", "vessels", "malformed"):
            with self.subTest(key=key):
                self.assertEqual(f0[key], f1[key])
        self.assertEqual(0, f0["cycleLines"])
        self.assertEqual(2, f1["cycleLines"])

    def test_the_cycle_census_is_in_numeric_order_with_modes(self):
        text = log(cycle_line(10, 9, "unit"), cycle_line(2, 1, "reuse"),
                   cycle_line(2, 1, "reuse", rec_id="other00000000000"))
        f = ghostlife.observed_ghost_lifecycle_facets(
            ghostlife.parse_ghost_lifecycle(text))["ghostLifecycle"]
        self.assertEqual(["2", "10"], list(f["cycleCensus"]))
        self.assertEqual({"2": 2, "10": 1}, f["cycleCensus"])
        self.assertEqual({"reuse": 2, "unit": 1}, f["cycleModes"])
        self.assertEqual(2, f["cycleRecordings"])

    def test_per_vessel_rows_count_distinct_ids_and_lines(self):
        f = ghostlife.observed_ghost_lifecycle_facets(
            ghostlife.parse_ghost_lifecycle(self._debris_log(3)))["ghostLifecycle"]
        self.assertEqual({"spawned": 3, "spawnLines": 3, "destroyLines": 3},
                         f["perVessel"][self.DEBRIS])
        self.assertEqual({"spawned": 1, "spawnLines": 1, "destroyLines": 1},
                         f["perVessel"]["Kerbal X"])

    def test_every_vessel_window_key_is_on_every_row(self):
        f = ghostlife.observed_ghost_lifecycle_facets(
            ghostlife.parse_ghost_lifecycle(self._debris_log(1)))["ghostLifecycle"]
        for row in f["perVessel"].values():
            for key in ghostlife.VESSEL_WINDOW_KEYS:
                self.assertIn(key, row)

    # ---- spec surface ----
    def test_required_reason_shapes(self):
        self.assertEqual([], self._errs({"destroyedReasons": {"required": ["overlap expired"]}}))
        self.assertEqual([], self._errs({"destroyedReasons": {
            "required": ["^overlap expired$"], "forbidden": ["explod"]}}))
        self.assertTrue(self._errs({"destroyedReasons": {"required": []}}))
        self.assertTrue(self._errs({"destroyedReasons": {"required": "x"}}))
        self.assertTrue(self._errs({"destroyedReasons": {"required": [3]}}))
        errs = self._errs({"destroyedReasons": {"required": ["(unclosed"]}})
        self.assertTrue(any("not a valid regex" in e and "required" in e for e in errs), errs)

    def test_vessel_window_shapes(self):
        self.assertEqual([], self._errs({"vessels": {self.DEBRIS: {"spawned": {"min": 6}}}}))
        self.assertEqual([], self._errs({"vessels": {self.DEBRIS: {
            "spawned": 6, "spawnLines": {"min": 6}, "destroyLines": {"min": 1, "max": 9}}}}))
        self.assertTrue(self._errs({"vessels": {}}))
        self.assertTrue(self._errs({"vessels": ["Kerbal X"]}))
        self.assertTrue(self._errs({"vessels": {self.DEBRIS: {}}}))
        self.assertTrue(self._errs({"vessels": {self.DEBRIS: 6}}))
        self.assertTrue(self._errs({"vessels": {self.DEBRIS: {"cycleLines": 2}}}))
        self.assertTrue(self._errs({"vessels": {self.DEBRIS: {"spawned": {"min": 5, "max": 2}}}}))
        self.assertTrue(self._errs({"vessels": {" ": {"spawned": 1}}}))
        errs = self._errs({"vessels": {self.DEBRIS: {"spawned": "many"}}})
        self.assertTrue(any(self.DEBRIS in e for e in errs), errs)

    def test_an_armed_min_zero_vessel_window_is_refused(self):
        errs = self._errs({"gating": True, "vessels": {self.DEBRIS: {"spawned": {"min": 0}}}})
        self.assertTrue(any("can never red" in e for e in errs), errs)
        self.assertEqual([], self._errs({"vessels": {self.DEBRIS: {"spawned": {"min": 0}}}}))

    def test_the_cycle_lines_window_runs_the_shared_grammar(self):
        self.assertEqual([], self._errs({"cycleLines": {"min": 2}}))
        self.assertTrue(self._errs({"cycleLines": "two"}))

    # ---- evaluation ----
    def test_a_required_reason_that_fired_passes_and_one_that_did_not_reds(self):
        text = self._debris_log(2, destroy_reason=ghostlife.OVERLAP_EXPIRED_REASON)
        ok = self._eval({"gating": True, "destroyedReasons": {
            "required": ["^overlap expired$"]}}, text)
        self.assertEqual("PASS", ok.status, ok.mismatches)
        bad = self._eval({"gating": True, "destroyedReasons": {
            "required": ["^overlap cleared$"]}}, text)
        self.assertEqual("FAIL", bad.status)
        self.assertEqual(1, len(bad.mismatches), bad.mismatches)
        self.assertIn("required destroy reason", bad.mismatches[0])
        self.assertIn("overlap expired", bad.mismatches[0])

    def test_required_reasons_report_only_when_unarmed(self):
        r = self._eval({"destroyedReasons": {"required": ["never"]}}, self._debris_log(1))
        self.assertEqual("REPORT", r.status)
        self.assertEqual(1, len(r.mismatches))
        self.assertEqual((), r.armed_mismatches)

    def test_the_debris_floor_reds_below_six_and_passes_at_six(self):
        block = {"gating": True, "vessels": {self.DEBRIS: {"spawned": {"min": 6}}}}
        self.assertEqual("PASS", self._eval(block, self._debris_log(6)).status)
        r = self._eval(block, self._debris_log(5))
        self.assertEqual("FAIL", r.status)
        self.assertEqual(1, len(r.mismatches), r.mismatches)
        self.assertIn("Kerbal X Debris", r.mismatches[0])
        self.assertIn("5 < min 6", r.mismatches[0])

    def test_a_vessel_never_seen_measures_zero(self):
        r = self._eval({"vessels": {"Ghost Of Nothing": {"spawned": {"min": 1}}}},
                       self._debris_log(1))
        self.assertEqual(1, len(r.mismatches), r.mismatches)
        self.assertIn("0 < min 1", r.mismatches[0])

    def test_the_vessel_name_is_matched_exactly(self):
        r = self._eval({"vessels": {"Kerbal X": {"spawned": 1}}}, self._debris_log(4))
        self.assertEqual((), r.mismatches)

    def test_the_cycle_lines_window_reads_the_loop_cycle_count(self):
        text = self._debris_log(1) + cycle_line(1, 0) + "\n"
        self.assertEqual((), self._eval({"cycleLines": {"min": 1}}, text).mismatches)
        r = self._eval({"cycleLines": {"min": 2}}, text)
        self.assertEqual(1, len(r.mismatches), r.mismatches)
        self.assertIn("cycleLines 1 < min 2", r.mismatches[0])

    def test_an_overlap_expired_destroy_closes_the_line_counts(self):
        # A demoted overlap copy under the v2 producer: the second primary's
        # MeshSpawned pairs with the first copy's `overlap expired` destroy.
        rid = "loop000000000000"
        text = log(line(ghostlife.PHASE_SPAWNED, rec_id=rid),
                   cycle_line(1, 0, "overlap-demote", rec_id=rid),
                   line(ghostlife.PHASE_SPAWNED, rec_id=rid),
                   line(ghostlife.PHASE_DESTROYED, rec_id=rid,
                        reason=ghostlife.OVERLAP_EXPIRED_REASON),
                   line(ghostlife.PHASE_DESTROYED, rec_id=rid, reason="engine teardown"))
        r = self._eval({"gating": True, "spawnLines": 2, "destroyLines": 2,
                        "cycleLines": 1,
                        "destroyedReasons": {"required": ["^overlap expired$"]}}, text)
        self.assertEqual("PASS", r.status, r.mismatches)


class GhostlifeV2EmitterSourceGuardTests(unittest.TestCase):
    """The v2 producer vocabulary, pinned at the C# emit sites (comments
    stripped first, one brace-matched body - EmitterSourceGuardTests' rules)."""

    _CALL_MODE_RE = re.compile(r'"([\w-]+)"\)')

    def _engine(self):
        return EmitterSourceGuardTests._read_engine()

    def test_the_loop_cycle_tail_is_cycle_prev_mode_then_vessel_last(self):
        body = EmitterSourceGuardTests._method_body(
            self._engine(), "internal static void EmitLoopCycleTrace(")
        self.assertIn('"%s"' % ghostlife.PHASE_LOOP_CYCLE, body)
        at = [body.find(tok) for tok in ("cycle=", " prev=", " mode=", " vessel=")]
        self.assertTrue(all(a >= 0 for a in at), at)
        self.assertEqual(sorted(at), at, "LoopCycle tail order moved; _CYCLE_RE "
                                         "parses cycle= prev= mode= vessel=")

    def test_every_loop_cycle_mode_is_a_live_call_site(self):
        src = EmitterSourceGuardTests._strip_comments(self._engine())
        passed = set()
        for call in src.split("EmitLoopCycleTrace(")[1:]:
            m = self._CALL_MODE_RE.search(call.split(";")[0])
            if m:
                passed.add(m.group(1))
        self.assertEqual(set(ghostlife.LOOP_CYCLE_MODES), passed)

    def test_the_spawn_funnel_marks_the_state_it_traced(self):
        # xUnit cannot finalize a real spawn (Unity GameObject), so the flag set
        # that gates every overlap-copy destroy line is pinned in the funnel body.
        body = EmitterSourceGuardTests._method_body(
            self._engine(), "private void QueueOrEmitGhostCreated(")
        self.assertIsNotNone(re.search(
            r'if\s*\(\s*EmitMeshLifecycleTrace\("MeshSpawned"[^;]*\)\s*&&\s*state\s*!=\s*null\s*\)'
            r'\s*state\.meshSpawnTraced\s*=\s*true\s*;', body),
            "QueueOrEmitGhostCreated no longer sets meshSpawnTraced from the "
            "MeshSpawned emit; overlap copies would never write their destroy line")

    def test_the_reuse_path_emits_a_reuse_loop_cycle_line(self):
        # The loaded-ghost reuse needs a live GameObject, so its emit is pinned in
        # the method body rather than driven from xUnit.
        body = EmitterSourceGuardTests._method_body(
            self._engine(), "internal void ReusePrimaryGhostAcrossCycle(")
        self.assertIsNotNone(re.search(
            r'EmitLoopCycleTrace\(\s*index,\s*traj,\s*state,\s*previousCycle,\s*'
            r'newCycleIndex,\s*"reuse"\s*\)\s*;', body),
            "ReusePrimaryGhostAcrossCycle no longer emits the reuse LoopCycle line")

    def test_the_overlap_expired_reason_is_passed_at_a_live_call_site(self):
        src = EmitterSourceGuardTests._strip_comments(self._engine())
        self.assertIn('"%s");' % ghostlife.OVERLAP_EXPIRED_REASON, src)
        self.assertIn('EmitMeshLifecycleTrace("MeshDestroyed", index, traj, state, reason)',
                      src)
        # The reason the ghost-ending tokens exclude (test_ghost_ending_tokens).
        self.assertIn('EmitMeshLifecycleTrace("MeshDestroyed", key, null, state, "engine teardown")',
                      src)


def after_update(rec_id="rec00001aaaabbbbccccddddeeeeffff", playback_ut="100.000",
                 path="non-loop", rot="(0.0000,0.0000,0.0000,1.0000)",
                 residual="0.012", ref="checkpoint-orbit-ofr", legacy=False,
                 tag=TAG):
    """One production-shaped AfterUpdate line (GhostRenderTrace.EmitPostUpdate),
    field order transcribed from the emitter; the residual pair is LAST."""
    short = rec_id[:8] if len(rec_id) > 8 else rec_id
    text = ("[Parsek][VERBOSE]%s phase=AfterUpdate rec=%s recId=%s ghostIndex=1 "
            "frame=77 currentUT=%s playbackUT=%s path=%s reason=refly-window "
            "retired=false active=true surface=legacy pos=(1.00,2.00,3.00) rot=%s "
            "dM=0.10 expectedDM=0.12 velocity=(0.00,0.00,0.00) body=Minmus "
            "alt=12000.00 rawPlaybackUT=%s visibleLead=NaN clampFired=false"
            % (tag, short, rec_id, playback_ut, playback_ut, path, rot, playback_ut))
    if not legacy:
        text += " dRotDeg=%s rotRef=%s" % (residual, ref)
    return text


def yaw_rot(degrees):
    """A rendered quaternion about +y, formatted the way FormatQuaternion does."""
    import math
    h = math.radians(degrees) / 2.0
    return "(%.4f,%.4f,%.4f,%.4f)" % (0.0, math.sin(h), 0.0, math.cos(h))


class GhostlifeV3AttitudeTests(unittest.TestCase):
    """v3: the AfterUpdate attitude residual (D6 attitude-preservation)."""

    def _errs(self, attitude, gating=False):
        block = {"attitude": attitude}
        if gating:
            block["gating"] = True
        return ghostlife.validate_ghost_lifecycle_expectations(block)

    def _spawned(self):
        return line(ghostlife.PHASE_SPAWNED) + "\n" + line(ghostlife.PHASE_DESTROYED)

    def _eval(self, attitude, *au_lines):
        text = log(self._spawned(), *au_lines)
        return ghostlife.evaluate_ghost_lifecycle(
            {"ghostLifecycle": {"gating": True, "attitude": attitude}},
            ghostlife.parse_ghost_lifecycle(text))

    # ---- parser ----
    def test_parses_the_residual_pair_and_the_rendered_rotation(self):
        snap = ghostlife.parse_ghost_lifecycle(log(after_update(
            residual="0.250", ref="surface", rot=yaw_rot(30.0))))
        self.assertEqual(1, len(snap.attitude))
        s = snap.attitude[0]
        self.assertAlmostEqual(0.25, s.residual)
        self.assertEqual("surface", s.ref)
        self.assertEqual("non-loop", s.path)
        self.assertFalse(s.legacy)
        self.assertIsNotNone(s.rot)
        self.assertEqual(0, snap.malformed)
        self.assertEqual((), snap.lines)

    def test_nan_residual_is_unresolved_with_its_reason(self):
        snap = ghostlife.parse_ghost_lifecycle(log(after_update(
            residual="NaN", ref="relative-live-anchor")))
        self.assertIsNone(snap.attitude[0].residual)
        f = ghostlife.attitude_facets(snap.attitude)
        self.assertEqual(0, f["resolvedLines"])
        self.assertEqual(1, f["unresolvedLines"])
        self.assertEqual({"relative-live-anchor": 1}, f["unresolvedRefs"])
        self.assertIsNone(f["maxRotDeg"])

    def test_a_pre_residual_line_is_legacy_not_malformed(self):
        snap = ghostlife.parse_ghost_lifecycle(log(after_update(legacy=True)))
        self.assertTrue(snap.attitude[0].legacy)
        self.assertEqual(0, snap.malformed)
        f = ghostlife.attitude_facets(snap.attitude)
        self.assertEqual((1, 0, 0), (f["legacyLines"], f["resolvedLines"],
                                     f["unresolvedLines"]))

    def test_a_torn_prefix_is_malformed(self):
        snap = ghostlife.parse_ghost_lifecycle(
            log("[Parsek][VERBOSE]%s phase=AfterUpdate rec=abc dRotDeg=1.0 rotRef=x" % TAG))
        self.assertEqual((), snap.attitude)
        self.assertEqual(1, snap.malformed)

    def test_an_untagged_line_is_not_a_hit(self):
        snap = ghostlife.parse_ghost_lifecycle(log(after_update(tag="[Engine]")))
        self.assertEqual((), snap.attitude)

    def test_attitude_lines_move_no_v1_facet(self):
        base = log(self._spawned())
        with_au = log(self._spawned(), after_update(), after_update(residual="3.0"))
        f0 = ghostlife.observed_ghost_lifecycle_facets(
            ghostlife.parse_ghost_lifecycle(base))["ghostLifecycle"]
        f1 = ghostlife.observed_ghost_lifecycle_facets(
            ghostlife.parse_ghost_lifecycle(with_au))["ghostLifecycle"]
        for key in ("spawned", "spawnLines", "destroyLines", "unbalanced",
                    "malformed", "cycleLines"):
            with self.subTest(key=key):
                self.assertEqual(f0[key], f1[key])
        self.assertEqual(0, f0["attitude"]["afterUpdateLines"])
        self.assertEqual(2, f1["attitude"]["resolvedLines"])

    # ---- facets ----
    def test_max_residual_names_the_worst_line(self):
        snap = ghostlife.parse_ghost_lifecycle(log(
            after_update(residual="0.010", playback_ut="10.000"),
            after_update(residual="0.900", playback_ut="20.000", ref="surface"),
            after_update(residual="0.300", playback_ut="30.000")))
        f = ghostlife.attitude_facets(snap.attitude)
        self.assertAlmostEqual(0.9, f["maxRotDeg"])
        self.assertEqual("20.000", f["maxRotDegAt"]["playbackUT"])
        self.assertEqual("surface", f["maxRotDegAt"]["rotRef"])
        self.assertAlmostEqual(0.3, f["perRef"]["checkpoint-orbit-ofr"]["maxRotDeg"])
        self.assertEqual(2, f["perRef"]["checkpoint-orbit-ofr"]["resolvedLines"])

    def test_sweep_is_per_recording_from_its_first_line(self):
        other = "rec00002aaaabbbbccccddddeeeeffff"
        snap = ghostlife.parse_ghost_lifecycle(log(
            after_update(rot=yaw_rot(10.0)),
            after_update(rot=yaw_rot(50.0)),
            # A second recording at a very different attitude must NOT be
            # measured against the first recording's baseline.
            after_update(rec_id=other, rot=yaw_rot(170.0)),
            after_update(rec_id=other, rot=yaw_rot(175.0))))
        f = ghostlife.attitude_facets(snap.attitude)
        self.assertAlmostEqual(40.0, f["sweepDeg"], places=1)
        self.assertEqual("rec00001", f["sweepRec"])

    def test_quaternion_angle_matches_the_csharp_helper_contract(self):
        import math
        q = (0.0, math.sin(math.radians(60)), 0.0, math.cos(math.radians(60)))
        neg = tuple(-c for c in q)
        self.assertAlmostEqual(0.0, ghostlife.quaternion_angle_degrees(q, neg))
        ident = (0.0, 0.0, 0.0, 1.0)
        self.assertAlmostEqual(120.0, ghostlife.quaternion_angle_degrees(ident, q))
        scaled = tuple(3 * c for c in q)
        self.assertAlmostEqual(120.0, ghostlife.quaternion_angle_degrees(ident, scaled))
        self.assertIsNone(ghostlife.quaternion_angle_degrees((0, 0, 0, 0), q))

    # ---- spec surface ----
    def test_valid_shapes(self):
        self.assertEqual([], self._errs({"maxRotDeg": 0.5}))
        self.assertEqual([], self._errs({"maxRotDeg": 1, "resolvedLines": {"min": 10},
                                         "minSweepDeg": 20.0}, gating=True))
        self.assertEqual([], self._errs({"refs": {"checkpoint-orbit-ofr": {
            "maxRotDeg": 0.5, "minSweepDeg": 5}}}, gating=True))

    def test_invalid_shapes(self):
        cases = [
            "x", {}, {"maxRotDeg": 0}, {"maxRotDeg": -1}, {"maxRotDeg": True},
            {"maxRotDeg": "0.5"}, {"maxRotDeg": float("nan")}, {"maxRotDeg": 181},
            {"minSweepDeg": -2}, {"resolvedLines": {"min": -1}}, {"maxRotdeg": 1},
            {"refs": {}}, {"refs": {"bad ref": {"maxRotDeg": 1}}},
            {"refs": {"surface": {}}}, {"refs": {"surface": {"sweep": 1}}},
            {"refs": {"surface": 5}},
        ]
        for c in cases:
            with self.subTest(case=c):
                self.assertTrue(self._errs(c), c)

    def test_armed_unreddable_forms_are_refused(self):
        self.assertTrue(self._errs({"resolvedLines": {"min": 0}}, gating=True))
        self.assertTrue(self._errs({"minSweepDeg": 0}, gating=True))
        self.assertEqual([], self._errs({"minSweepDeg": 0}, gating=False))

    # ---- evaluation ----
    def test_bounded_residual_on_a_rotating_ghost_passes(self):
        r = self._eval({"maxRotDeg": 0.5, "minSweepDeg": 20.0,
                        "resolvedLines": {"min": 2}},
                       after_update(residual="0.010", rot=yaw_rot(0.0)),
                       after_update(residual="0.020", rot=yaw_rot(45.0)))
        self.assertEqual("PASS", r.status, r.mismatches)

    def test_a_perturbed_line_reds_the_ceiling_and_names_it(self):
        r = self._eval({"maxRotDeg": 0.5},
                       after_update(residual="0.010"),
                       after_update(residual="12.500", playback_ut="555.000"))
        self.assertEqual("FAIL", r.status)
        self.assertTrue(any("maxRotDeg" in m and "12.500" in m and "555.000" in m
                            for m in r.mismatches), r.mismatches)

    def test_a_ghost_that_never_rotates_reds_the_sweep_floor(self):
        r = self._eval({"maxRotDeg": 0.5, "minSweepDeg": 20.0},
                       after_update(rot=yaw_rot(5.0)), after_update(rot=yaw_rot(6.0)))
        self.assertEqual("FAIL", r.status)
        self.assertTrue(any("minSweepDeg" in m for m in r.mismatches), r.mismatches)

    def test_zero_resolved_lines_is_a_mismatch_not_a_pass(self):
        r = self._eval({"maxRotDeg": 0.5}, after_update(legacy=True))
        self.assertEqual("FAIL", r.status)
        self.assertTrue(any("no AfterUpdate line carried a resolved dRotDeg" in m
                            for m in r.mismatches), r.mismatches)

    def test_a_ref_never_seen_reds_its_floor(self):
        r = self._eval({"refs": {"checkpoint-orbit-ofr": {"resolvedLines": {"min": 1}}}},
                       after_update(ref="surface"))
        self.assertEqual("FAIL", r.status)
        self.assertTrue(any("checkpoint-orbit-ofr" in m and "resolvedLines 0 < min 1" in m
                            for m in r.mismatches), r.mismatches)

    def test_report_only_when_unarmed(self):
        text = log(self._spawned(), after_update(residual="90.0"))
        r = ghostlife.evaluate_ghost_lifecycle(
            {"ghostLifecycle": {"attitude": {"maxRotDeg": 0.5}}},
            ghostlife.parse_ghost_lifecycle(text))
        self.assertEqual("REPORT", r.status)
        self.assertTrue(r.mismatches)


class GhostlifeV3EmitterSourceGuardTests(unittest.TestCase):
    """The residual pair's spelling and position, pinned at the C# emitter
    (comments stripped first, one brace-matched body)."""

    @classmethod
    def setUpClass(cls):
        if not os.path.isdir(PARSEK_SOURCE_DIR):
            raise unittest.SkipTest("Source/Parsek absent (harness-only checkout)")

    def _trace(self):
        return EmitterSourceGuardTests._read("Ghost/GhostRenderTrace.cs")

    def test_the_formatter_writes_drotdeg_then_rotref(self):
        body = EmitterSourceGuardTests._method_body(
            self._trace(), "internal static string FormatAttitudeResidualFields(")
        a, b = body.find('" dRotDeg="'), body.find('" rotRef="')
        self.assertTrue(0 <= a < b, (a, b))

    def test_the_pair_is_appended_after_clampfired_in_the_after_update_emit(self):
        body = EmitterSourceGuardTests._method_body(
            self._trace(), "internal static void EmitPostUpdate(")
        self.assertIn('"%s"' % ghostlife.PHASE_AFTER_UPDATE, body)
        clamp = body.find('" clampFired="')
        fmt = body.find("FormatAttitudeResidualFields(")
        self.assertTrue(0 <= clamp < fmt, (clamp, fmt))
        # Nothing may be concatenated after the residual pair: the parser's tail
        # regex is anchored at end of line.
        tail = body[fmt:]
        self.assertIsNone(re.search(r'\)\s*\+\s*"', tail.split(";")[0]),
                          "a field was appended after dRotDeg/rotRef")


class HeldAtQuitTests(unittest.TestCase):
    """The balance across the quit (todo GHOST-BALANCE-CUT-BY-THE-QUIT): a ghost the
    engine still held at the quit line is not a leak, whether or not its teardown
    line reached KSP.log; a mesh the engine lost track of during the run is one."""

    LIVE = "bcbb2778d4574d9db45f6d5019d9ab82"
    OTHER = "21d6d9e2d4574d9db45f6d5019d9ab82"
    QUIT = "[LOG 19:03:54.515] [Parsek][INFO][TestCommands] flushandquit: Application.Quit"
    SCHEDULED = ("[LOG 19:03:54.508] [Parsek][INFO][TestCommands] flushandquit: scheduling "
                 "Application.Quit (deferred one frame) id=0007")
    TEARDOWN = ("[LOG 19:03:%s] [Parsek][INFO][Engine] DestroyAllGhosts: clearing "
                "1 primary + 0 overlap entries")

    @staticmethod
    def census(at, *held, dropped=()):
        # Field for field off FormatEngineIterEntry + FormatEngineIterOutcome.
        entries = []
        for hs, recs in (("T", held), ("F", dropped)):
            for rec in recs:
                entries.append(
                    "[i=%d rec=%s skip=None aru=F hd=T hs=%s endUT=335.6]%s"
                    % (len(entries), rec[:8], hs,
                       "[out:vis=F retired=F zone=Visual rdist=73592m]"
                       if hs == "T" else "[out:none]"))
        return ("[LOG 19:03:%s] [Parsek][VERBOSE][Engine] engine-frame-iter %s | suppressed=57"
                % (at, ",".join(entries)))

    def spawn(self, rec=None):
        return line(ghostlife.PHASE_SPAWNED, rec_id=rec or self.LIVE,
                    vessel="Kerbal X Sweep Probe")

    def destroy(self, rec=None, reason="playback completed"):
        return line(ghostlife.PHASE_DESTROYED, rec_id=rec or self.LIVE,
                    vessel="Kerbal X Sweep Probe", reason=reason)

    def balance(self, *lines):
        snap = ghostlife.parse_ghost_lifecycle(log(*lines))
        r = ghostlife.evaluate_ghost_lifecycle(
            {"ghostLifecycle": {"gating": True, "requireBalanced": True}}, snap)
        f = r.observed["ghostLifecycle"]
        self.assertEqual(r.status == ghostlife.STATUS_PASS, not f["unbalanced"], r.mismatches)
        return ([u["recId"] for u in f["unbalanced"]],
                [u["recId"] for u in f["aliveAtQuit"]])

    def test_a_ghost_held_at_a_quit_that_cut_the_log_is_not_a_leak(self):
        # GS-6 `2026-11-24_1654`: KSP.log ended before ParsekFlight.OnDestroy.
        self.assertEqual(([], [self.LIVE]), self.balance(
            self.spawn(), self.census("54.017", self.LIVE), self.SCHEDULED, self.QUIT))

    def test_a_teardown_that_logged_its_count_but_not_its_lines_is_not_a_leak(self):
        # The other half of the same quit: HighLogic gone first, so the tracer is off.
        self.assertEqual(([], [self.LIVE]), self.balance(
            self.spawn(), self.census("54.017", self.LIVE), self.QUIT,
            self.TEARDOWN % "55.300"))

    def test_a_written_teardown_line_stays_a_balance(self):
        self.assertEqual(([], []), self.balance(
            self.spawn(), self.census("54.017", self.LIVE), self.QUIT,
            self.TEARDOWN % "55.300", self.destroy(reason="engine teardown")))

    def test_a_written_teardown_closes_every_ghost_it_held_or_reds(self):
        self.assertEqual(([self.LIVE], []), self.balance(
            self.spawn(), self.spawn(self.OTHER),
            self.census("54.017", self.LIVE, self.OTHER), self.QUIT,
            self.TEARDOWN % "55.300", self.destroy(self.OTHER, reason="engine teardown")))
        # An ordinary ending after the quit line is not the teardown.
        self.assertEqual(([], [self.LIVE]), self.balance(
            self.spawn(), self.spawn(self.OTHER),
            self.census("54.017", self.LIVE, self.OTHER), self.QUIT,
            self.destroy(self.OTHER)))
        # A teardown before the quit (a rewind) is not the quit's.
        self.assertEqual(([], [self.LIVE]), self.balance(
            self.spawn(self.OTHER), self.destroy(self.OTHER, reason="engine teardown"),
            self.spawn(), self.census("54.017", self.LIVE), self.QUIT))

    def test_a_mesh_the_engine_lost_during_the_run_is_a_leak(self):
        self.assertEqual(([self.LIVE], [self.OTHER]), self.balance(
            self.spawn(), self.spawn(self.OTHER),
            self.census("40.000", self.LIVE, self.OTHER),
            self.census("54.017", self.OTHER, dropped=(self.LIVE,)), self.QUIT))

    def test_a_ghost_whose_row_left_the_census_is_a_leak(self):
        self.assertEqual(([self.LIVE], []), self.balance(
            self.spawn(), self.census("54.017", self.OTHER), self.QUIT))

    def test_a_ghost_spawned_after_the_last_census_is_held(self):
        # The census is 1 Hz; AT-1 quits inside that second.
        self.assertEqual(([], [self.LIVE]), self.balance(
            self.census("54.017", dropped=(self.LIVE,)), self.spawn(), self.QUIT))

    def test_a_teardown_during_the_run_empties_the_census(self):
        self.assertEqual(([self.LIVE], []), self.balance(
            self.spawn(), self.census("53.017", self.LIVE), self.TEARDOWN % "54.000",
            self.QUIT))

    def test_a_stale_census_proves_nothing(self):
        # A flight scene left without its teardown, the quit reached elsewhere.
        self.assertEqual(([self.LIVE], []), self.balance(
            self.spawn(), self.census("40.000", self.LIVE), self.QUIT))

    def test_no_census_proves_nothing(self):
        self.assertEqual(([self.LIVE], []), self.balance(self.spawn(), self.QUIT))

    def test_a_killed_run_proves_nothing(self):
        self.assertEqual(([self.LIVE], []), self.balance(
            self.spawn(), self.census("54.017", self.LIVE)))

    def test_the_scheduling_line_and_a_quoted_marker_are_not_the_quit(self):
        self.assertEqual(([self.LIVE], []), self.balance(
            self.spawn(), self.census("54.017", self.LIVE), self.SCHEDULED,
            "[LOG 19:03:54.100] echo: flushandquit: Application.Quit"))

    def test_the_clock_wraps_at_midnight(self):
        held = self.census("59.900", self.LIVE).replace("19:03:59", "23:59:59")
        quit_line = self.QUIT.replace("19:03:54.515", "00:00:00.400")
        self.assertEqual(([], [self.LIVE]), self.balance(self.spawn(), held, quit_line))
        stale = held.replace("23:59:59", "23:59:30")
        self.assertEqual(([self.LIVE], []), self.balance(self.spawn(), stale, quit_line))

    def test_a_spawn_after_the_quit_is_not_held(self):
        self.assertEqual(([self.LIVE], []), self.balance(
            self.census("54.017", dropped=(self.LIVE,)), self.QUIT, self.spawn()))

    def test_the_c_sharp_writers_still_emit_the_census(self):
        guard = EmitterSourceGuardTests

        def read(name):
            with open(os.path.join(PARSEK_SOURCE_DIR, "Ghost", name),
                      encoding="utf-8-sig") as fh:
                return fh.read()

        diag = read("GhostPlaybackEngine.Diagnostics.cs")
        entry = guard._method_body(diag, "internal static string FormatEngineIterEntry(")
        # The order `_ENGINE_CENSUS_ENTRY_RE` reads: the id, then `hs`, one bracket pair.
        at = [entry.find(t) for t in ('"[i="', '" rec="', '" hs="', '"]"')]
        self.assertEqual(sorted(at), at)
        self.assertGreaterEqual(at[0], 0, at)
        self.assertIn('" hs=" + (inGhostStates ? "T" : "F")', entry)
        entries = guard._method_body(diag, "private string BuildEngineIterEntries(")
        self.assertIn("inGhostStates: ghostStates.ContainsKey(i)", entries)
        # The per-frame writer builds its entries only on the frame it emits; both it and the
        # older string-taking writer must stay a 1 s line on the Engine tag.
        frame = guard._method_body(diag, "private void EmitEngineIterTraceForFrame(")
        self.assertIn("BuildEngineIterEntries(", frame)
        for emit in (frame,
                     guard._method_body(diag, "internal static void EmitEngineIterTrace(")):
            self.assertIn('"%s"' % ghostlife.ENGINE_SUBSYSTEM_TAG.strip("[]"), emit)
            self.assertRegex(emit, r"\b1\.0\)", "the census is no longer a 1 s line; "
                             "ENGINE_CENSUS_MAX_AGE_SECONDS and the docs assume it is")
        engine = read("GhostPlaybackEngine.cs")
        self.assertIn('EngineFrameIterMessagePrefix = "%s"' % ghostlife.ENGINE_CENSUS_TOKEN,
                      engine)
        # The census is written whenever the tracer is on.
        self.assertIn("ParsekSettings.Current?.ghostRenderTracing == true", engine)
        teardown = guard._method_body(
            read("GhostPlaybackEngine.SpawnDestroy.cs"), "internal void DestroyAllGhosts(")
        self.assertIn(ghostlife.ENGINE_TEARDOWN_TOKEN, teardown)
        self.assertIn('"%s"' % ghostlife.ENGINE_TEARDOWN_REASON, teardown)


if __name__ == "__main__":  # pragma: no cover
    unittest.main()


class PeakLiveTests(unittest.TestCase):
    """v4: the peakLive window - the most copies of one recording alive at a
    frame boundary, the count the per-recording overlap cap bounds."""

    RID = "overcap000000000000000000000000a"
    OTHER = "other0000000000000000000000000bb"

    def _facets(self, *lines):
        return ghostlife.observed_ghost_lifecycle_facets(
            ghostlife.parse_ghost_lifecycle(log(*lines)))["ghostLifecycle"]

    def _spawn(self, frame, rec_id=None):
        return line(ghostlife.PHASE_SPAWNED, rec_id=rec_id or self.RID, frame=frame)

    def _destroy(self, frame, rec_id=None, reason=None):
        return line(ghostlife.PHASE_DESTROYED, rec_id=rec_id or self.RID, frame=frame,
                    reason=reason or ghostlife.OVERLAP_EXPIRED_REASON)

    def test_an_empty_log_measures_zero(self):
        f = self._facets()
        self.assertEqual(0, f["peakLive"])
        self.assertEqual("", f["peakLiveRecording"])
        self.assertEqual(-1, f["peakLiveFrame"])

    def test_copies_accumulate_across_frames(self):
        f = self._facets(self._spawn(1), self._spawn(2), self._spawn(3))
        self.assertEqual(3, f["peakLive"])
        self.assertEqual(self.RID, f["peakLiveRecording"])
        self.assertEqual(3, f["peakLiveFrame"])

    def test_a_same_frame_spawn_and_expiry_is_not_an_extra_copy(self):
        # Two copies live; in frame 10 a new primary spawns AND the oldest copy
        # expires. Sampling per line would read 3; the frame-boundary sample is 2.
        f = self._facets(self._spawn(1), self._spawn(2),
                         self._spawn(10), self._destroy(10))
        self.assertEqual(2, f["peakLive"])

    def test_the_mutation_that_samples_per_line_would_read_higher(self):
        # The same shape with the expiry one frame LATER is a real third copy.
        f = self._facets(self._spawn(1), self._spawn(2),
                         self._spawn(10), self._destroy(11))
        self.assertEqual(3, f["peakLive"])

    def test_counts_are_per_recording(self):
        f = self._facets(self._spawn(1), self._spawn(1, self.OTHER),
                         self._spawn(2), self._spawn(2, self.OTHER),
                         self._spawn(3, self.OTHER))
        self.assertEqual(3, f["peakLive"])
        self.assertEqual(self.OTHER, f["peakLiveRecording"])

    def test_an_unpaired_destroy_clamps_at_zero_and_never_over_counts(self):
        # A copy spawned before the tracer was on writes only its destroy.
        f = self._facets(self._destroy(1), self._destroy(2), self._spawn(3))
        self.assertEqual(1, f["peakLive"])

    def test_the_window_evaluates(self):
        text = log(self._spawn(1), self._spawn(2), self._spawn(3),
                   self._destroy(4), self._destroy(5, reason="engine teardown"),
                   self._destroy(5, reason="engine teardown"))
        r = ghostlife.evaluate_ghost_lifecycle(
            {"ghostLifecycle": {"gating": True, "peakLive": {"min": 3, "max": 3}}},
            ghostlife.parse_ghost_lifecycle(text))
        self.assertEqual("PASS", r.status, r.mismatches)
        r = ghostlife.evaluate_ghost_lifecycle(
            {"ghostLifecycle": {"gating": True, "peakLive": {"max": 2}}},
            ghostlife.parse_ghost_lifecycle(text))
        self.assertEqual("FAIL", r.status)
        self.assertIn("peakLive 3 > max 2", r.mismatches[0])
