"""Unit tests for mutsave (the save-perturbation mutation checker, phase 2 PR 1).

Synthetic saves only (the test_saveparse samples plus a FLIGHTSTATE grafted on),
so nothing here depends on an archive being present on the machine. The
vacuity cells break one saveparse path by monkeypatching it and assert the
checker names the window VACUOUS; each restores the patched attribute.
"""

import os
import sys
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import mutlib  # noqa: E402
import mutsave  # noqa: E402
import saveparse  # noqa: E402
from test_saveparse import B9_MERGED_SFS, ONE_ROUTE_SFS, THREE_TREE_SFS  # noqa: E402
from _fixture_corpus import load_toml  # noqa: E402

_VESSELS = (
    "\t\tVESSEL\n\t\t{\n\t\t\tname = Spawned One\n\t\t\ttype = Ship\n"
    "\t\t\tpersistentId = 4242\n"
    "\t\t\tPART\n\t\t\t{\n\t\t\t\tname = mk1pod.v2\n\t\t\t}\n\t\t}\n"
    "\t\tVESSEL\n\t\t{\n\t\t\tname = Ast. ABC-123\n\t\t\ttype = SpaceObject\n"
    "\t\t\tpersistentId = 77\n\t\t}\n")
_FS_UT = "\t\tUT = 21.159999999999638\n"
_FS_TAIL = _FS_UT + "\t}\n}\n"


def _with_flightstate(text):
    """B9 plus two FLIGHTSTATE vessels (one spawned, one asteroid) and a
    spawnedPid on its first recording, so the vessel facets have something to
    count."""
    assert text.endswith(_FS_TAIL)
    text = text.replace("recordingId = ", "spawnedPid = 4242\n\t\t\t\trecordingId = ", 1)
    return text[:-len(_FS_TAIL)] + _FS_UT + _VESSELS + "\t}\n}\n"


SAVE = _with_flightstate(B9_MERGED_SFS)


def _facets(text):
    return saveparse.observed_structure_facets(saveparse.parse_parsek_scenario(text))


def _pinned_expectations(text):
    """Every count window pinned EXACTLY at the measured value, all four blocks
    armed: the strictest spec a save can carry."""
    f = _facets(text)
    st = f["recordings"]["structure"]
    pts = f["recordings"]["points"]
    rt = f["routes"]
    exp = {
        "rewind": dict({"gating": True}, **{k: f["rewind"][k] for k in
                                             ("supersedeRows", "tombstones", "rewindPoints")}),
        "recordings": {
            "structure": dict({"gating": True},
                              **{k: st[k] for k in saveparse.STRUCTURE_SCALAR_KEYS},
                              terminalStates=dict(st["terminalStates"]),
                              branchPoints=dict(st["branchPoints"]),
                              vesselNames=dict(st["vesselNames"])),
            "points": dict({"gating": True},
                           **{k: pts[k] for k in saveparse.POINTS_ASSERTION_KEYS}),
        },
    }
    if rt["count"]:
        exp["routes"] = dict({"gating": True}, **{k: rt[k] for k in saveparse.ROUTES_COUNT_KEYS},
                             statuses=dict(rt["statuses"]),
                             connectionKinds=dict(rt["connectionKinds"]),
                             originBodies=dict(rt["originBodies"]),
                             destinationBodies=dict(rt["destinationBodies"]),
                             ids=list(rt["ids"]),
                             destinationVesselPids=list(rt["destinationVesselPids"]))
    return exp


def _run(exp, text=SAVE):
    lane = mutlib.check_save_lane({"id": "T", "expectations": exp}, "test", text)
    return lane, {g.label: g for g in lane.save_gates}


class Patched:
    """Swap one module attribute for the duration of a with-block."""

    def __init__(self, module, name, value):
        self.module, self.name, self.value = module, name, value

    def __enter__(self):
        self.saved = getattr(self.module, self.name)
        setattr(self.module, self.name, self.value)

    def __exit__(self, *exc):
        setattr(self.module, self.name, self.saved)


class WriterTests(unittest.TestCase):

    def test_write_sfs_round_trips_every_sample(self):
        for text in (SAVE, B9_MERGED_SFS, THREE_TREE_SFS, ONE_ROUTE_SFS):
            root = saveparse.parse_sfs(text).root
            again = mutsave.write_sfs(root)
            self.assertTrue(saveparse.parse_sfs(again).ok)
            self.assertEqual(_facets(text), _facets(again))

    def test_reduction_drops_parts_and_keeps_the_facets(self):
        root = saveparse.parse_sfs(SAVE).root
        reduced = mutsave.reduce_save(root)
        text = mutsave.write_sfs(reduced)
        self.assertNotIn("mk1pod", text)
        self.assertEqual(_facets(SAVE), _facets(text))
        base = mutsave.prepare_baseline(_pinned_expectations(SAVE), SAVE)
        self.assertTrue(base.reduced)
        self.assertEqual("", base.note)

    def test_edits_never_touch_the_baseline_tree(self):
        exp = _pinned_expectations(SAVE)
        base = mutsave.prepare_baseline(exp, SAVE)
        before = mutsave.write_sfs(base.root)
        mutsave.mutate_save_structure(exp, base.root)
        self.assertEqual(before, mutsave.write_sfs(base.root))


class CrossingTargetTests(unittest.TestCase):

    def test_targets_sit_just_past_each_bound(self):
        self.assertEqual([("down", 3, "min 4"), ("up", 5, "max 4")],
                         mutsave.crossing_targets(4, 4))
        self.assertEqual([("down", 1, "min 2")], mutsave.crossing_targets({"min": 2}, 9))
        self.assertEqual([("up", 1, "max 0")], mutsave.crossing_targets({"max": 0}, 0))

    def test_untestable_bounds_carry_no_target(self):
        down = mutsave.crossing_targets({"min": 0}, 3)
        self.assertEqual([("down", None, "min 0 cannot be undercut")], down)
        far = mutsave.crossing_targets({"max": 10000}, 2)
        self.assertIsNone(far[0][1])
        self.assertIn("more than", far[0][2])


class PerturbationKillTests(unittest.TestCase):
    """Positive cells: on a healthy parser every armed window of every family is
    PROVEN, through BOTH directions of an exact pin."""

    def _assert_all_proven(self, text):
        exp = _pinned_expectations(text)
        lane, gates = _run(exp, text)
        self.assertEqual(mutlib.BASELINE_GREEN, lane.baseline, lane.baseline_reasons)
        self.assertTrue(gates)
        for label, g in gates.items():
            with self.subTest(label=label):
                self.assertEqual(mutsave.PROVEN, g.verdict, g.reason)
        for m in lane.mutations:
            with self.subTest(target=m.target, kind=m.kind):
                self.assertEqual(mutlib.KILLED, m.outcome, m.note)
        return lane, gates

    def test_rewind_structure_and_points_windows_are_proven(self):
        lane, gates = self._assert_all_proven(SAVE)
        for label in ("rewind.supersedeRows", "rewind.tombstones", "rewind.rewindPoints",
                      "recordings.structure.trees", "recordings.structure.committedTrees",
                      "recordings.structure.recordings", "recordings.structure.ghostChainNodes",
                      "recordings.structure.spawnedVessels",
                      "recordings.structure.foreignAnchors",
                      "recordings.structure.terminalStates.Destroyed",
                      "recordings.structure.branchPoints.Undock",
                      "recordings.structure.vesselNames.Spawned One",
                      "recordings.points.total", "recordings.points.largest",
                      "recordings.points.smallest", "recordings.points.trivialRecordings"):
            self.assertIn(label, gates)
        kinds = {m.kind for m in lane.mutations}
        self.assertEqual({mutsave.KIND_DOWN, mutsave.KIND_UP, mutsave.KIND_FAULT}, kinds)

    def test_route_windows_sets_and_faults_are_proven(self):
        _lane, gates = self._assert_all_proven(ONE_ROUTE_SFS)
        for label in ("routes.count", "routes.dormant", "routes.stops", "routes.sourceRefs",
                      "routes.completedCycles", "routes.skippedCycles",
                      "routes.statuses.Active", "routes.connectionKinds.DockingPort",
                      "routes.originBodies.Kerbin", "routes.destinationBodies.Mun",
                      "routes.ids", "routes.destinationVesselPids",
                      "routes:strip-stops", "routes:drop-completedCycles", "routes:tear",
                      "routes:drop-scenario"):
            self.assertIn(label, gates)

    def test_an_absent_bucket_upper_bound_is_proven_by_synthesis(self):
        exp = {"recordings": {"structure": {
            "gating": True, "terminalStates": {"Landed": {"max": 0}},
            "branchPoints": {"Dock": {"max": 0}}, "vesselNames": {"Nobody": {"max": 0}}}},
            "rewind": {"gating": True, "tombstones": {"max": 1}}}
        _lane, gates = _run(exp)
        for label in ("recordings.structure.terminalStates.Landed",
                      "recordings.structure.branchPoints.Dock",
                      "recordings.structure.vesselNames.Nobody", "rewind.tombstones"):
            self.assertEqual(mutsave.PROVEN, gates[label].verdict, label)

    def test_every_window_is_proven_on_a_save_holding_an_in_flight_copy(self):
        # The copy-on-write restore attempt written beside its committed tree (the
        # V3C `2026-10-25_1046` shape): the census skips the copy's repeats, so a
        # down-crossing must reach the committed row and take the repeat with it,
        # or the window reads VACUOUS on a parser that is fine.
        tree_start = SAVE.index("\t\tRECORDING_TREE")
        tree_end = SAVE.index("\t\tREWIND_POINTS")
        doubled = (SAVE[:tree_end]
                   + SAVE[tree_start:tree_end].replace(
                       "treeFormatVersion = 0", "treeFormatVersion = 0\n\t\t\tisActive = True", 1)
                   + SAVE[tree_end:])
        self.assertEqual(1, _facets(doubled)["recordings"]["structure"]["inFlightCopyTrees"])
        self._assert_all_proven(doubled)

    def test_the_v3c_windows_are_proven_on_its_doubled_save(self):
        from test_saveparse import (SCENARIOS_DIR, V3C_ATTEMPT_V3, V3C_COMMITTED_V3,
                                    V3C_INJECTED, _census_save)
        exp = load_toml(os.path.join(SCENARIOS_DIR, "V3C-flight-arrival-companion.toml"))["expectations"]
        exp = {"recordings": {"structure": exp["recordings"]["structure"]}}
        _lane, gates = _run(exp, _census_save(V3C_INJECTED, V3C_COMMITTED_V3, V3C_ATTEMPT_V3))
        self.assertTrue(gates)
        for label, g in gates.items():
            with self.subTest(label=label):
                self.assertEqual(mutsave.PROVEN, g.verdict, g.reason)

    def test_a_wide_window_is_still_proven_at_its_bound(self):
        exp = {"recordings": {"structure": {"gating": True, "recordings": {"min": 1, "max": 9}}}}
        lane, gates = _run(exp)
        self.assertEqual(mutsave.PROVEN, gates["recordings.structure.recordings"].verdict)
        details = [m.detail for m in lane.mutations if m.kind != mutsave.KIND_FAULT]
        self.assertTrue(any(d.startswith("4 -> 0 (min 1)") for d in details), details)
        self.assertTrue(any(d.startswith("4 -> 10 (max 9)") for d in details), details)

    def test_the_spaceobject_vessel_is_not_a_name_bucket(self):
        f = _facets(SAVE)["recordings"]["structure"]
        self.assertEqual({"Spawned One": 1}, f["vesselNames"])
        self.assertEqual(1, f["spawnedVessels"])


class VacuityTests(unittest.TestCase):
    """Negative cells: break one parser / evaluator path and the checker must
    name the window VACUOUS (and list the survivor for triage)."""

    def test_a_dead_ghost_chain_count_is_vacuous_on_its_max_zero_tripwire(self):
        exp = {"recordings": {"structure": {"gating": True, "ghostChainNodes": 0}}}
        with Patched(saveparse, "_count_ghost_chain_nodes", lambda _sc: 0):
            lane, gates = _run(exp)
        g = gates["recordings.structure.ghostChainNodes"]
        self.assertEqual(mutsave.VACUOUS, g.verdict)
        self.assertEqual("recordings.structure", g.block)
        self.assertIn("dead path", g.reason)
        survivors = [m for m in lane.mutations if m.outcome == mutlib.SURVIVED]
        self.assertEqual([mutlib.TRIAGE], [m.triage for m in survivors])
        report = mutlib.render_report([lane], [])
        self.assertIn("## Vacuous save-parse gates", report)
        self.assertIn("T (test): block `recordings.structure` "
                      "`recordings.structure.ghostChainNodes =0`", report)

    def test_a_terminal_state_the_parser_stopped_reading_is_vacuous(self):
        real = saveparse._parse_recording

        def no_terminal(node):
            row = real(node)
            return row.__class__(**dict(row.__dict__, terminal_state=None))

        exp = {"recordings": {"structure": {"gating": True,
                                            "terminalStates": {"Landed": {"max": 0}}}}}
        with Patched(saveparse, "_parse_recording", no_terminal):
            _lane, gates = _run(exp)
        g = gates["recordings.structure.terminalStates.Landed"]
        self.assertEqual(mutsave.VACUOUS, g.verdict)
        self.assertIn("dead path", g.reason)

    def test_a_window_the_evaluator_no_longer_checks_is_vacuous(self):
        real = saveparse._check_window

        def skip_trees(label, spec_val, measured, mismatches):
            if label != "recordings.structure.trees":
                real(label, spec_val, measured, mismatches)

        exp = {"recordings": {"structure": {"gating": True, "trees": 1, "recordings": 4}}}
        with Patched(saveparse, "_check_window", skip_trees):
            _lane, gates = _run(exp)
        self.assertEqual(mutsave.VACUOUS, gates["recordings.structure.trees"].verdict)
        self.assertIn("evaluator stayed green", gates["recordings.structure.trees"].reason)
        self.assertEqual(mutsave.PROVEN, gates["recordings.structure.recordings"].verdict)

    def test_a_points_unparsed_rule_that_never_fires_fails_its_fault(self):
        real = saveparse.observed_points_facets

        def never_unparsed(snapshot):
            out = real(snapshot)
            if out:
                out["unparsed"] = 0
            return out

        exp = {"recordings": {"points": {"gating": True, "largest": {"min": 2}}}}
        with Patched(saveparse, "observed_points_facets", never_unparsed):
            _lane, gates = _run(exp)
        self.assertEqual(mutsave.VACUOUS, gates["recordings.points:drop-pointCount"].verdict)
        self.assertEqual(mutsave.PROVEN, gates["recordings.points:tear"].verdict)

    def test_a_set_key_the_evaluator_dropped_is_vacuous(self):
        exp = {"routes": {"gating": True, "count": 1, "ids": ["route-1"]}}
        with Patched(saveparse, "ROUTES_SET_KEYS", ()):
            _lane, gates = _run(exp, ONE_ROUTE_SFS)
        self.assertEqual(mutsave.VACUOUS, gates["routes.ids"].verdict)
        self.assertEqual(mutsave.PROVEN, gates["routes.count"].verdict)


class UncheckedAndScopeTests(unittest.TestCase):

    def test_a_far_upper_bound_and_a_bare_min_zero_are_unchecked(self):
        exp = {"recordings": {"structure": {"gating": True, "recordings": {"max": 100000},
                                            "trees": {"min": 0}}}}
        _lane, gates = _run(exp)
        self.assertEqual(mutsave.UNCHECKED, gates["recordings.structure.recordings"].verdict)
        self.assertEqual(mutsave.UNCHECKED, gates["recordings.structure.trees"].verdict)

    def test_an_unarmed_block_gets_no_gates(self):
        exp = {"rewind": {"supersedeRows": 1},
               "recordings": {"structure": {"gating": True, "trees": 1}}}
        _lane, gates = _run(exp)
        self.assertFalse(any(label.startswith("rewind") for label in gates))
        self.assertIn("recordings.structure.trees", gates)

    def test_a_save_the_armed_blocks_fail_is_not_green(self):
        exp = {"recordings": {"structure": {"gating": True, "trees": 3}}}
        lane, gates = _run(exp)
        self.assertEqual(mutlib.BASELINE_NOT_GREEN, lane.baseline)
        self.assertEqual({}, gates)
        self.assertTrue(any("trees 1 != 3" in r for r in lane.baseline_reasons))
        lane, _ = _run(exp, None)
        self.assertEqual(["no archived save"], lane.baseline_reasons)

    def test_check_lane_runs_save_edits_only_when_it_has_the_save_text(self):
        exp = {"recordings": {"structure": {"gating": True, "trees": 1}}}
        spec = {"id": "T", "expectations": exp}
        snap = saveparse.parse_parsek_scenario(SAVE)
        with_text = mutlib.check_lane(spec, mutlib.ArchiveInputs("a", "", None, snap, SAVE))
        self.assertEqual(mutlib.BASELINE_GREEN, with_text.baseline)
        self.assertTrue(with_text.save_gates)
        without = mutlib.check_lane(spec, mutlib.ArchiveInputs("a", "", None, snap))
        self.assertEqual([], without.save_gates)
        self.assertIn("saveGates(proven=", mutlib.summary_line(with_text))


class RaceLeakMutatorTests(unittest.TestCase):
    """Multiplayer T-38: the `race-leak` mutator. A rival id planted in a sidecar of
    an archived race run's save must turn the real verdict into
    PARSEK-FAIL(race-isolation); a scan whose evaluator stopped reading names the gate
    VACUOUS; the shell reads a results archive end to end."""

    ARMED = {"race": {"gating": True}}
    FOLDER_LABELS = tuple("race-leak:folder:" + leak for leak in
                          ("file", "key", "money", "path", "save-name", "name", "rival"))
    LABELS = ("race-leak:career-a", "race-leak:career-b", "race-leak:no-persistent-sfs") + FOLDER_LABELS

    def _saves(self):
        import raceparse
        import test_raceparse as trp
        roster = "\tROSTER\n\t{\n\t\tKERBAL\n\t\t{\n\t\t\tname = Verhat Kerman\n\t\t}\n\t}\n"
        save = trp._marked(trp._base_save(), trp.OWN)
        save["persistent.sfs"] = save["persistent.sfs"].replace(
            b"\tFLIGHTSTATE\n", roster.encode("utf-8") + b"\tFLIGHTSTATE\n", 1)
        return [raceparse.RaceSaveInput("career-a", save),
                raceparse.RaceSaveInput("career-b", trp._marked(
                    {"persistent.sfs": trp.BASE_SFS.replace(trp.OWN_REC, "x").encode("utf-8")},
                    trp.RIVAL))]

    def _folder(self):
        import test_raceparse as trp
        return dict(trp.SHARED_FILES)

    def test_a_planted_rival_id_reds_every_save_and_the_fault_is_invalid(self):
        check = mutsave.mutate_race_leak(self.ARMED, self._folder(), self._saves())
        self.assertEqual([], check.notes)
        labels = {g.label: g.verdict for g in check.gates}
        self.assertEqual({label: mutsave.PROVEN for label in self.LABELS}, labels)
        self.assertTrue(all(m.outcome == mutlib.KILLED for m in check.mutations))
        # Save a has a binary sidecar there (PSK0), save b none: a fresh text one.
        details = [m.detail for m in check.mutations]
        self.assertTrue(any("Parsek/Recordings/" in d and ".prec" in d for d in details), details)
        self.assertTrue(any(mutsave.RACE_PLANT_FILE in d for d in details), details)

    def test_a_scan_that_never_reds_is_named_vacuous(self):
        import raceparse
        real = raceparse.leak_scan_files

        def blind(files, rival_ids, read_errors=()):
            res = real(files, rival_ids, read_errors)
            return raceparse.LeakScanResult(raceparse.STATUS_PASS if not res.errors
                                            else res.status, (), res.files_scanned,
                                            res.files_skipped_race, res.ids_scanned,
                                            res.errors)

        with Patched(raceparse, "leak_scan_files", blind):
            check = mutsave.mutate_race_leak(self.ARMED, self._folder(), self._saves())
        verdicts = {g.label: g.verdict for g in check.gates}
        self.assertEqual(mutsave.VACUOUS, verdicts["race-leak:career-a"])
        self.assertEqual(mutsave.VACUOUS, verdicts["race-leak:career-b"])
        self.assertTrue(any(m.outcome == mutlib.SURVIVED for m in check.mutations))

    def test_a_folder_scan_that_never_reds_is_named_vacuous(self):
        import racefolder
        blind = racefolder.FolderReport(racefolder.STATUS_PASS)
        with Patched(racefolder, "scan_folder", lambda *a: blind):
            check = mutsave.mutate_race_leak(self.ARMED, self._folder(), self._saves())
        verdicts = {g.label: g.verdict for g in check.gates}
        for label in self.FOLDER_LABELS:
            self.assertEqual(mutsave.VACUOUS, verdicts[label], label)
        self.assertEqual(mutsave.PROVEN, verdicts["race-leak:career-a"])

    def test_an_unarmed_or_red_baseline_runs_no_edit(self):
        unarmed = mutsave.mutate_race_leak({"race": {}}, self._folder(), self._saves())
        self.assertEqual(([], []), (unarmed.gates, unarmed.mutations))
        self.assertIn("not armed", unarmed.notes[0])
        saves = self._saves()
        saves[0].files["Parsek/x.txt"] = b"5e5e5e5e5e5e4e5e9e5e5e5e5e5e5e5e"
        red = mutsave.mutate_race_leak(self.ARMED, self._folder(), saves)
        self.assertEqual([], red.gates)
        self.assertIn("does not read PASS", red.notes[0])
        lane = mutlib.check_race_lane({"id": "RACE-x", "expectations": self.ARMED}, "t",
                                      self._folder(), saves)
        self.assertEqual(mutlib.BASELINE_NOT_GREEN, lane.baseline)

    def test_the_shell_reads_a_race_run_from_a_results_archive(self):
        import json
        import shutil
        import tempfile
        tools = os.path.join(os.path.dirname(_HERE), "tools")
        if tools not in sys.path:
            sys.path.insert(0, tools)
        import mutation_check  # noqa: E402
        tmp = tempfile.mkdtemp(prefix="race leak ")
        try:
            rid = "2026-11-16_1200_RACE-x"
            for rel, data in self._folder().items():
                path = os.path.join(tmp, rid + "_race", *rel.split("/"))
                os.makedirs(os.path.dirname(path), exist_ok=True)
                with open(path, "wb") as fh:
                    fh.write(data)
            for suffix, save in (("_save", self._saves()[0]), ("_save-b", self._saves()[1])):
                for rel, data in save.files.items():
                    path = os.path.join(tmp, rid + suffix, *rel.split("/"))
                    os.makedirs(os.path.dirname(path), exist_ok=True)
                    with open(path, "wb") as fh:
                        fh.write(data)
            os.makedirs(os.path.join(tmp, rid + "_shots"))
            with open(os.path.join(tmp, rid + "_shots", "KSP.log"), "w") as fh:
                fh.write("log\n")
            with open(os.path.join(tmp, rid + ".json"), "w") as fh:
                json.dump({"runId": rid, "scenarioId": "RACE-x", "verdict": "PASS",
                           "raceSnapshot": {"ran": True, "path": rid + "_race"},
                           "snapshotSaves": [{"ran": True, "path": rid + "_save-b"}]}, fh)
            spec = {"id": "RACE-x", "expectations": self.ARMED}
            out = os.path.join(tmp, "report.md")
            with Patched(mutation_check, "load_specs", lambda: {"RACE-x": spec}):
                code = mutation_check.main(["--race-only", "--archive", tmp, "--out", out])
            self.assertEqual(0, code)
            with open(out, encoding="utf-8") as fh:
                report = fh.read()
            self.assertIn("RACE-x", report)
            ref = mutation_check.discover([tmp])[0]
            folder, saves = mutation_check.read_race_inputs(ref, spec)
            self.assertEqual([rid + "_save", rid + "_save-b"], [s.label for s in saves])
            lane = mutlib.check_race_lane(spec, "t", folder, saves)
            self.assertEqual(mutlib.BASELINE_GREEN, lane.baseline, lane.baseline_reasons)
            self.assertEqual(len(self.LABELS), sum(1 for g in lane.save_gates
                                                   if g.verdict == mutsave.PROVEN))
        finally:
            shutil.rmtree(tmp, ignore_errors=True)


class RewindPointFileTests(unittest.TestCase):
    """The rewind block's two FILE facets read the Parsek/RewindPoints listing
    beside the save, not the .sfs text; the checker edits a copy of that listing
    (drop a listed file, add an unlisted one, leave the folder unread)."""

    # B9's one POINT is rp_b9_root; stale.sfs is a file no POINT lists, and a
    # non-.sfs name never counts.
    LISTING = ("rp_b9_root.sfs", "stale.sfs", "notes.txt")

    @staticmethod
    def _exp(files, unlisted, **extra):
        return {"rewind": dict({"gating": True, "rewindPointFiles": files,
                                "unlistedRewindPointFiles": unlisted}, **extra)}

    def _run(self, exp, files):
        lane = mutlib.check_save_lane({"id": "T", "expectations": exp}, "test", SAVE, files)
        return lane, {g.label: g for g in lane.save_gates}

    def _muts(self, lane, label):
        return [m for m in lane.mutations if m.target.startswith(label + " ")]

    def test_pinned_file_windows_are_proven_both_ways_and_by_the_unread_fault(self):
        lane, gates = self._run(self._exp(2, 1), self.LISTING)
        self.assertEqual(mutlib.BASELINE_GREEN, lane.baseline, lane.baseline_reasons)
        for label in ("rewind.rewindPointFiles", "rewind.unlistedRewindPointFiles",
                      "rewind:unread-listing"):
            self.assertEqual(mutsave.PROVEN, gates[label].verdict, (label, gates[label]))
        files = self._muts(lane, "rewind.rewindPointFiles")
        self.assertEqual({mutsave.KIND_DOWN, mutsave.KIND_UP}, {m.kind for m in files})
        self.assertTrue(all(m.outcome == mutlib.KILLED for m in files))
        down = [m for m in files if m.kind == mutsave.KIND_DOWN][0]
        # The listed file goes first, so the unlisted count is left alone.
        self.assertIn("rp_b9_root.sfs", down.detail)
        self.assertIn("re-measured 1", down.detail)
        unlisted = [m for m in self._muts(lane, "rewind.unlistedRewindPointFiles")
                    if m.kind == mutsave.KIND_DOWN][0]
        self.assertIn("stale.sfs", unlisted.detail)
        self.assertEqual(mutlib.KILLED, unlisted.outcome)

    def test_an_empty_folder_pinned_at_zero_is_proven_by_adding_a_file(self):
        # STR-3's shape: the revert deleted the quicksave, both facets pin 0.
        lane, gates = self._run(self._exp(0, 0), ())
        self.assertEqual(mutlib.BASELINE_GREEN, lane.baseline, lane.baseline_reasons)
        for label in ("rewind.rewindPointFiles", "rewind.unlistedRewindPointFiles"):
            self.assertEqual(mutsave.PROVEN, gates[label].verdict)
            (up,) = [m for m in self._muts(lane, label) if m.kind == mutsave.KIND_UP]
            self.assertIn("added 1 unlisted", up.detail)
            self.assertEqual(mutlib.KILLED, up.outcome)
        self.assertEqual(mutsave.PROVEN, gates["rewind:unread-listing"].verdict)

    def test_an_unmeasured_listing_is_a_red_baseline_never_zero(self):
        lane, gates = self._run(self._exp(0, 0), None)
        self.assertEqual(mutlib.BASELINE_NOT_GREEN, lane.baseline)
        self.assertEqual({}, gates)
        self.assertTrue(any("rewind.rewindPointFiles: not measured" in r
                            for r in lane.baseline_reasons), lane.baseline_reasons)

    def test_no_file_window_means_no_unread_fault(self):
        lane, gates = self._run({"rewind": {"gating": True, "rewindPoints": 1}}, self.LISTING)
        self.assertEqual(mutlib.BASELINE_GREEN, lane.baseline)
        self.assertNotIn("rewind:unread-listing", gates)
        self.assertEqual(mutsave.PROVEN, gates["rewind.rewindPoints"].verdict)

    def test_an_unlisted_count_that_stopped_reading_the_listing_is_vacuous(self):
        # Only the listed file is on disk, so unlisted reads 0 either way; a
        # count that ignores the listing never moves when a stray file appears.
        with Patched(saveparse, "unlisted_rewind_point_files", lambda _s: ()):
            lane, gates = self._run(self._exp(1, {"max": 0}), ("rp_b9_root.sfs",))
        self.assertEqual(mutlib.BASELINE_GREEN, lane.baseline, lane.baseline_reasons)
        gate = gates["rewind.unlistedRewindPointFiles"]
        self.assertEqual(mutsave.VACUOUS, gate.verdict)
        self.assertIn("dead path", gate.reason)

    def test_the_baseline_listing_is_never_edited(self):
        listing = list(self.LISTING)
        self._run(self._exp(2, 1), listing)
        self.assertEqual(list(self.LISTING), listing)

    def test_check_lane_carries_the_listing_into_the_save_edits(self):
        exp = self._exp(2, 1)
        spec = {"id": "T", "expectations": exp}
        snap = saveparse.with_rewind_point_files(saveparse.parse_parsek_scenario(SAVE),
                                                 self.LISTING)
        lane = mutlib.check_lane(spec, mutlib.ArchiveInputs(
            "a", "", None, snap, SAVE, rewind_point_files=self.LISTING))
        self.assertEqual(mutlib.BASELINE_GREEN, lane.baseline, lane.baseline_reasons)
        gates = {g.label: g.verdict for g in lane.save_gates}
        self.assertEqual(mutsave.PROVEN, gates["rewind.unlistedRewindPointFiles"])
        self.assertEqual(mutsave.PROVEN, gates["rewind:unread-listing"])


class RewindPointListingShellTests(unittest.TestCase):
    """mutation_check reads the listing through run.read_rewind_point_listing, the
    reader run.read_save_structure (the live saveParse verifier) uses."""

    @classmethod
    def setUpClass(cls):
        tools = os.path.join(os.path.dirname(_HERE), "tools")
        if tools not in sys.path:
            sys.path.insert(0, tools)
        import mutation_check  # noqa: E402
        import run  # noqa: E402
        cls.mc, cls.runmod = mutation_check, run

    def test_missing_present_and_unreadable_folders(self):
        import tempfile
        with tempfile.TemporaryDirectory() as save:
            self.assertEqual((), self.mc.read_rewind_point_files(save))
            rp = os.path.join(save, "Parsek", "RewindPoints")
            os.makedirs(rp)
            open(os.path.join(rp, "rp_a.sfs"), "w").close()
            self.assertEqual(("rp_a.sfs",), self.mc.read_rewind_point_files(save))
            with Patched(self.runmod, "read_rewind_point_listing", lambda _d: None):
                self.assertIsNone(self.mc.read_rewind_point_files(save))
        self.assertIsNone(self.mc.read_rewind_point_files(None))

    def test_both_readers_share_one_listing_function(self):
        import tempfile
        seen = []

        def spy(save_dir):
            seen.append(save_dir)
            return ["spy.sfs"]

        with tempfile.TemporaryDirectory() as save:
            with open(os.path.join(save, "persistent.sfs"), "w") as fh:
                fh.write(SAVE)
            with Patched(self.runmod, "read_rewind_point_listing", spy):
                snap = self.runmod.read_save_structure(save)
                files = self.mc.read_rewind_point_files(save)
        self.assertEqual([save, save], seen)
        self.assertEqual(("spy.sfs",), snap.rewind_point_files)
        self.assertEqual(("spy.sfs",), files)


if __name__ == "__main__":
    unittest.main()
