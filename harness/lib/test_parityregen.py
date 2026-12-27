"""Cells for lib/parityregen.py, the pure half of tools/parity_regen.py (the part ghost
parity module's regenerate / view / media command; harness/partparity/README.md)."""

from __future__ import annotations

import os
import re
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
if HERE not in sys.path:
    sys.path.insert(0, HERE)

import hlib  # noqa: E402
import parityregen as pr  # noqa: E402
import _fixture_corpus as corpus  # noqa: E402
from _fixture_corpus import load_toml  # noqa: E402

SCENARIOS_DIR = os.path.join(HARNESS_ROOT, "scenarios")
TOOLS_DIR = os.path.join(HARNESS_ROOT, "tools")


def committed_specs():
    out = []
    for name in corpus.scenario_names():
        if name.endswith(".toml"):
            out.append((name, load_toml(os.path.join(SCENARIOS_DIR, name))))
    return out


def sweep_spec(lane_id, profile="stock-minimal", labels=(("pp1", {}),), armed=False,
               budget=1800, tags=("part-parity",)):
    steps = [{"cmd": "LoadGame", "args": {}}]
    for label, args in labels:
        steps.append({"cmd": "PartParitySweep", "args": dict(label=label, op="reset")})
        steps.append({"cmd": "PartParitySweep", "args": dict(args, label=label, op="run")})
    return {"id": lane_id, "tier": "operator", "instanceProfile": profile,
            "tags": list(tags), "driver": {"kind": "seam", "steps": steps},
            "expectations": {"partParity": {"gating": armed}},
            "runtime": {"budgetSeconds": budget}}


def lane(lane_id, labels=("pp1",), profile="stock-minimal", armed=False):
    spec = sweep_spec(lane_id, profile, tuple((l, {}) for l in labels), armed)
    return pr.parity_lanes([(lane_id + ".toml", spec)])[0]


class CommittedLaneTests(unittest.TestCase):
    """The plan reads the committed specs: every PP lane and the picture lanes, nothing else."""

    @classmethod
    def setUpClass(cls):
        cls.specs = committed_specs()
        cls.lanes = pr.parity_lanes(cls.specs)

    def test_every_pp_sweep_lane_is_planned(self):
        sweeping = sorted(spec["id"] for _n, spec in self.specs
                          if any(s.get("cmd") == "PartParitySweep"
                                 for s in (spec.get("driver") or {}).get("steps") or [])
                          and "local" not in (spec.get("tags") or []))
        planned = sorted(l.lane_id for l in self.lanes if l.kind == pr.KIND_SWEEP)
        self.assertEqual(sweeping, planned,
                         "a spec that sweeps PartParitySweep labels must carry the "
                         "part-parity tag, or parity_regen never regenerates it")

    def test_the_picture_lanes_include_fxc1(self):
        pictures = {l.lane_id for l in self.lanes if l.kind == pr.KIND_PICTURES}
        self.assertIn("FXC-1-reentry-splash-stock", pictures)

    def test_the_armed_flag_is_the_specs_gating_key(self):
        import partparity
        for name, spec in self.specs:
            for l in self.lanes:
                if l.file == name:
                    self.assertEqual(partparity.gating_armed(spec.get("expectations") or {}),
                                     l.armed, name)

    def test_pp12_plans_its_burst_label(self):
        pp12 = next(l for l in self.lanes if l.lane_id.startswith("PP-12-"))
        self.assertEqual(("pp12burst",), pp12.label_names)
        self.assertEqual("stock-minimal", pp12.profile)
        self.assertFalse(pp12.armed)
        self.assertIn("burst effects", pp12.labels[0].regenerates)
        self.assertEqual((2,), tuple(lp.steps for lp in pp12.labels))

    def test_every_label_has_one_owner(self):
        seen = {}
        for l in self.lanes:
            for label in l.label_names:
                self.assertNotIn(label, seen, "label %s swept by %s and %s"
                                 % (label, seen.get(label), l.lane_id))
                seen[label] = l.lane_id

    def test_profiles_come_in_the_fixed_order(self):
        profiles = pr.profiles_of(self.lanes)
        known = [p for p in pr.PROFILE_ORDER if p in profiles]
        self.assertEqual(known, profiles[:len(known)])

    def test_every_p9_folder_lane_is_committed(self):
        ids = {spec["id"] for _n, spec in self.specs}
        for folder, (_rig, lane_id, _why) in pr.P9_FOLDERS.items():
            if lane_id:
                self.assertTrue(any(i == lane_id or i.startswith(lane_id + "-") for i in ids),
                                "%s names lane %s, which is not committed" % (folder, lane_id))

    def test_plan_lines_name_every_lane_and_label(self):
        text = "\n".join(pr.plan_lines(self.lanes))
        for l in self.lanes:
            self.assertIn(l.lane_id, text)
            for label in l.label_names:
                self.assertIn(label, text)
        self.assertIn("NEVER FLOWN", text)


class SpecReadingTests(unittest.TestCase):

    def test_a_local_tagged_spec_is_never_planned(self):
        spec = sweep_spec("ZZ-1", tags=("part-parity", "local"))
        self.assertEqual([], pr.parity_lanes([("ZZ-1.toml", spec)]))

    def test_an_untagged_spec_is_never_planned(self):
        self.assertEqual([], pr.parity_lanes([("ZZ-1.toml", sweep_spec("ZZ-1", tags=()))]))

    def test_describe_each_run_kind(self):
        d = pr.describe_sweep_args
        self.assertIn("stowed, skins=all, in orbit", d({"skins": "all"}))
        self.assertIn("deployed states", d({"states": "all", "contexts": "air"}))
        self.assertIn("in the air", d({"states": "all", "contexts": "air"}))
        self.assertIn("motion", d({"motion": "all"}))
        self.assertIn("burst effects", d({"fx": "decouple", "contexts": "air"}))
        self.assertIn("launch dust on the ground", d({"fx": "dust", "contexts": "ground"}))
        self.assertIn("fx=all", d({"fx": "all"}))
        self.assertIn("source=UtilityWeight", d({"source": "UtilityWeight"}))

    def test_the_burst_words_are_hlibs(self):
        self.assertEqual(tuple(hlib.PARTPARITY_FX_BURST_VALUES), pr.partparity_burst_words())

    def test_labels_count_only_run_steps(self):
        spec = sweep_spec("ZZ-1", labels=(("a", {}), ("b", {"fx": "dust", "contexts": "ground"})))
        spec["driver"]["steps"].append({"cmd": "PartParitySweep", "args": {"label": "b"}})
        plans = pr.label_plans(spec)
        self.assertEqual([("a", 1), ("b", 2)], [(p.label, p.steps) for p in plans])

    def test_estimate_prefers_last_then_p50_then_budget(self):
        dur = {"scenarios": {"A": {"last": 400.0, "p50": 90.0}, "B": {"p50": 90.0},
                             "C": {"last": 0}}}
        self.assertEqual((400.0, pr.EST_SOURCE_LAST), pr.estimate_seconds("A", 1800, dur))
        self.assertEqual((90.0, pr.EST_SOURCE_P50), pr.estimate_seconds("B", 1800, dur))
        self.assertEqual((1800.0, pr.EST_SOURCE_BUDGET), pr.estimate_seconds("C", 1800, dur))
        self.assertEqual((1800.0, pr.EST_SOURCE_BUDGET), pr.estimate_seconds("D", 1800, None))


class SelectionTests(unittest.TestCase):

    def setUp(self):
        self.lanes = [lane("PP-1-a", ("pp1",), armed=True), lane("PP-10-b", ("pp10",)),
                      lane("PP-2-c", ("pp2",), profile="modded-compat", armed=True)]

    def test_a_short_id_names_one_lane_never_its_longer_neighbour(self):
        got, errs = pr.select_lanes(self.lanes, ids=["PP-1"])
        self.assertEqual([], errs)
        self.assertEqual(["PP-1-a"], [l.lane_id for l in got])

    def test_unknown_ids_and_profiles_are_errors(self):
        _got, errs = pr.select_lanes(self.lanes, profiles=["steam"], ids=["PP-9"])
        self.assertEqual(2, len(errs))
        self.assertIn("steam", errs[0])
        self.assertIn("PP-9", errs[1])

    def test_profile_and_armed_filters(self):
        got, _ = pr.select_lanes(self.lanes, profiles=["stock-minimal"], armed_only=True)
        self.assertEqual(["PP-1-a"], [l.lane_id for l in got])

    def test_lanes_sort_by_profile_then_number(self):
        got, _ = pr.select_lanes(self.lanes)
        self.assertEqual(["PP-1-a", "PP-10-b", "PP-2-c"], [l.lane_id for l in got])


class CommandLineTests(unittest.TestCase):
    """The argv lists name only flags the existing tools read (source-synced)."""

    def _source(self, *parts):
        with open(os.path.join(HARNESS_ROOT, *parts), encoding="utf-8") as fh:
            return fh.read()

    def test_runner_argv(self):
        lanes = [lane("PP-1-a"), lane("PP-3-b", ("pp3",))]
        argv = pr.runner_argv("py", lanes, "parity-x", 2, "minimize", True)
        self.assertEqual(["py", "tools/parallel_runner.py", "run", "--name", "parity-x",
                          "--ids", "PP-1-a,PP-3-b", "--slots", "2", "--window", "minimize",
                          "--dry-run"], argv)
        src = self._source("tools", "parallel_runner.py")
        for flag in ("--name", "--ids", "--slots", "--window", "--dry-run"):
            self.assertIn('"%s"' % flag, src)

    def test_run_name_is_a_valid_runner_name(self):
        import parallel
        name = pr.run_name("stock-minimal", "20261211-1030")
        self.assertEqual("parity-stock-minimal-20261211-1030", name)
        self.assertTrue(parallel.valid_run_name(name))
        self.assertTrue(parallel.valid_run_name(pr.run_name("x" * 80, "s")))

    def test_provision_argv(self):
        self.assertEqual(["py", "provision/provision.py", "--profile", "p"],
                         pr.provision_argv("py", "p"))
        self.assertEqual(["py", "provision/provision.py", "--profile", "p", "--copy", "3"],
                         pr.provision_argv("py", "p", 3))
        src = self._source("provision", "provision.py")
        for flag in ("--profile", "--copy"):
            self.assertIn('"%s"' % flag, src)

    def test_viewer_and_check_argv(self):
        run = pr.parse_run_id("2026-12-11_1030_PP-1-a")
        c = pr.SweepCandidate(run, "pp1", "/r/x_partparity/pp1", True)
        argv = pr.viewer_argv("py", "stock-minimal", [c], "/u/logs/partparity/current/s", True)
        self.assertEqual(["py", "tools/part_parity_view.py", "stock-minimal=/r/x_partparity/pp1",
                          "--out", "/u/logs/partparity/current/s", "--images", "copy", "--gif",
                          "--pinned"], argv)
        src = self._source("tools", "part_parity_view.py")
        for flag in ("--out", "--images", "--gif", "--pinned"):
            self.assertIn('"%s"' % flag, src)
        self.assertRegex("stock-minimal", r"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$")
        self.assertEqual(["py", "tools/part_parity_baseline.py", "check", "--label", "pp1",
                          "/r/x_partparity/pp1"], pr.baseline_check_argv("py", c))
        self.assertIn('"--label"', self._source("tools", "part_parity_baseline.py"))

    def test_the_site_lives_under_the_umbrella_logs(self):
        self.assertEqual(("logs", "partparity", "current", "modded-compat"),
                         pr.site_dir_parts("modded-compat"))


class ConstantSyncTests(unittest.TestCase):

    def test_the_names_are_hlibs(self):
        self.assertEqual(hlib.PARTPARITY_RESULTS_DIR_SUFFIX, pr.RESULTS_PARTPARITY_SUFFIX)
        self.assertEqual(hlib.PARTPARITY_ARCHIVE_SUBDIR, pr.ARCHIVE_PARTPARITY_SUBDIR)
        self.assertEqual(hlib.PARTPARITY_INSTANCE_ROOT, pr.INSTANCE_PARTPARITY_DIR)
        self.assertEqual(hlib.PARTPARITY_ARCHIVE_MANIFEST, pr.MANIFEST_FILE)
        self.assertEqual(hlib.PARTPARITY_ARCHIVE_SIDECAR_SUFFIX, pr.SIDECAR_SUFFIX)

    def test_run_ids_round_trip_hlibs_format(self):
        for ordinal, attempt in ((1, 1), (2, 1), (1, 3), (2, 2)):
            rid = hlib.format_run_id("2026-12-11_1030", "PP-12-part-parity-burst-dust-stock",
                                     attempt, ordinal)
            got = pr.parse_run_id(rid)
            self.assertEqual(("2026-12-11_1030", "PP-12-part-parity-burst-dust-stock",
                              ordinal, attempt),
                             (got.stamp, got.lane_id, got.ordinal, got.attempt), rid)

    def test_non_run_names_are_refused(self):
        self.assertIsNone(pr.parse_partparity_dir("index.html"))
        self.assertIsNone(pr.parse_partparity_dir("2026-12-11_1030_PP-1_shots"))
        self.assertIsNone(pr.parse_run_id("2026-12-11_1030_"))
        self.assertIsNotNone(pr.parse_shots_dir("2026-12-11_1030_FXC-1-x_shots"))


class NewestSweepTests(unittest.TestCase):

    def cand(self, rid, label, complete=True):
        return pr.SweepCandidate(pr.parse_run_id(rid), label, "/r/%s/%s" % (rid, label), complete)

    def test_newest_complete_run_of_the_owning_lane(self):
        lanes = [lane("PP-1-a", ("pp1",)), lane("PP-3-b", ("pp3",))]
        cands = [self.cand("2026-12-01_1000_PP-1-a", "pp1"),
                 self.cand("2026-12-05_1000_PP-1-a", "pp1"),
                 self.cand("2026-12-06_1000_PP-1-a", "pp1", complete=False),
                 self.cand("2026-12-09_1000_P9-local", "pp1"),
                 self.cand("2026-12-05_1000_PP-1-a_run2", "pp1")]
        picked = pr.pick_newest_sweeps(lanes, cands)
        self.assertEqual("2026-12-05_1000_PP-1-a_run2", picked["pp1"].run.run_id)
        self.assertIsNone(picked["pp3"])

    def test_an_incomplete_sweep_is_used_when_nothing_else_exists(self):
        lanes = [lane("PP-1-a", ("pp1",))]
        picked = pr.pick_newest_sweeps(
            lanes, [self.cand("2026-12-06_1000_PP-1-a", "pp1", complete=False)])
        self.assertFalse(picked["pp1"].complete)

    def test_a_rebuild_that_would_drop_a_pruned_label_is_named(self):
        lanes = [lane("PP-1-a", ("pp1",)), lane("PP-3-b", ("pp3",))]
        picked = pr.pick_newest_sweeps(lanes, [self.cand("2026-12-05_1000_PP-1-a", "pp1")])
        self.assertEqual({"pp1": "2026-12-05_1000_PP-1-a"}, pr.site_labels_record(picked))
        previous = {"pp1": "2026-12-01_1000_PP-1-a", "pp3": "2026-12-01_1100_PP-3-b"}
        self.assertEqual(["pp3"], pr.labels_a_rebuild_drops(previous, picked))
        self.assertEqual([], pr.labels_a_rebuild_drops({"pp1": "x"}, picked))
        self.assertEqual([], pr.labels_a_rebuild_drops(None, picked))
        self.assertEqual([], pr.labels_a_rebuild_drops(["pp3"], picked))

    def test_a_sweep_whose_green_pictures_are_gone_is_no_candidate(self):
        tools = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "tools")
        if tools not in sys.path:
            sys.path.insert(0, tools)
        import parity_regen
        import partparity
        with tempfile.TemporaryDirectory() as root:
            label = os.path.join(root, "2026-12-05_1000_PP-1-a_partparity", "pp1")
            os.makedirs(label)
            with open(os.path.join(label, pr.MANIFEST_FILE), "w") as fh:
                fh.write("{}")
            self.assertEqual(1, len(parity_regen.sweep_candidates([root])))
            with open(os.path.join(label, partparity.THINNED_MARKER), "w"):
                pass
            self.assertEqual([], parity_regen.sweep_candidates([root]))

    def test_slots_are_capped_at_the_profiles_lane_count(self):
        self.assertEqual(2, pr.profile_slots(3, 2))
        self.assertEqual(1, pr.profile_slots(3, 1))
        self.assertEqual(3, pr.profile_slots(3, 4))
        self.assertEqual(1, pr.profile_slots(0, 4))

    def test_manifest_complete(self):
        self.assertTrue(pr.manifest_complete({"progress": {"complete": True}}))
        self.assertFalse(pr.manifest_complete({"progress": {"complete": False}}))
        self.assertIsNone(pr.manifest_complete({"progress": {}}))
        self.assertIsNone(pr.manifest_complete(None))

    def test_summary_names_gate_and_report_only(self):
        lanes = [lane("PP-1-a", ("pp1",), armed=True), lane("PP-5-b", ("pp5",))]
        picked = {"pp1": self.cand("2026-12-05_1000_PP-1-a", "pp1"),
                  "pp5": self.cand("2026-12-05_1000_PP-5-b", "pp5", complete=False)}
        lines = pr.view_summary_lines("stock-minimal", lanes, picked, "/site", 0,
                                      {"pp1": (1, "label=pp1 gate=red")})
        text = "\n".join(lines)
        self.assertIn("site /site", text)
        self.assertIn("gate RED (exit 1): label=pp1 gate=red", text)
        self.assertIn("INCOMPLETE", text)
        self.assertIn("report-only", text)
        self.assertEqual(["pp1"], pr.armed_labels(lanes))


class MediaTests(unittest.TestCase):

    def setUp(self):
        self.lanes = pr.parity_lanes([
            ("PP-1-a.toml", sweep_spec("PP-1-a", armed=True)),
            ("FXC-1-x.toml", {"id": "FXC-1-x", "instanceProfile": "stock-minimal",
                              "tags": ["part-parity"], "driver": {"steps": [
                                  {"cmd": "MissionMark", "args": {"label": "fxc1-real"}}]},
                              "runtime": {"budgetSeconds": 1500}})])
        self.files = [("a.png", 1000), ("a.thumb.png", 100), ("a.part.json", 10),
                      ("manifest.json", 5)]

    def test_split_bytes(self):
        self.assertEqual((1100, 15), pr.split_bytes(self.files))

    def test_a_harvested_sweep_is_safe_only_once_archived(self):
        run = pr.parse_run_id("2026-12-05_1000_PP-1-a")
        safe = pr.results_row(self.lanes, "/r", run, self.files, archived=True)
        self.assertTrue(safe.safe_to_delete)
        self.assertEqual("PP-1-a", safe.regenerable_by)
        unsafe = pr.results_row(self.lanes, "/r", run, self.files, archived=False)
        self.assertFalse(unsafe.safe_to_delete)
        self.assertIn("archive_results.py", unsafe.note)

    def test_a_throwaway_lanes_sweep_is_never_safe(self):
        run = pr.parse_run_id("2026-11-28_1119_P9-burst-dust")
        row = pr.results_row(self.lanes, "/r", run, self.files, archived=True)
        self.assertFalse(row.safe_to_delete)
        self.assertEqual("", row.regenerable_by)

    def test_only_picture_lane_shots_count(self):
        fxc = pr.shots_row(self.lanes, "/s", pr.parse_run_id("2026-12-05_1000_FXC-1-x"),
                           self.files)
        self.assertIsNotNone(fxc)
        self.assertTrue(fxc.safe_to_delete)
        self.assertIsNone(pr.shots_row(self.lanes, "/s",
                                       pr.parse_run_id("2026-12-05_1000_PP-1-a"), self.files))
        self.assertIsNone(pr.shots_row(self.lanes, "/s",
                                       pr.parse_run_id("2026-12-05_1000_B1-x"), self.files))

    def test_the_archive_is_never_safe(self):
        self.assertFalse(pr.archive_row("/a", self.files).safe_to_delete)

    def test_the_p9_store_groups_by_folder_and_is_never_safe(self):
        entries = [(pr.P9_PATH + "/RECIPE.md", 2000),
                   (pr.P9_PATH + "/after/pb/x.burst.png", 5000),
                   (pr.P9_PATH + "/after/pb/x.part.json", 50),
                   (pr.P9_PATH + "/seacrash/a.png", 700),
                   ("docs/other/b.png", 9)]
        rows = pr.p9_rows(entries, "origin/p9-y-flights")
        self.assertEqual(["(top)", "after", "seacrash"], [r.path.rsplit("/", 1)[-1] for r in rows])
        self.assertTrue(all(not r.safe_to_delete for r in rows))
        after = rows[1]
        self.assertEqual((5000, 50), (after.image_bytes, after.other_bytes))
        self.assertIn("PP-12", after.regenerable_by)
        self.assertEqual("", rows[2].regenerable_by)

    def test_media_lines_total_and_safe(self):
        run = pr.parse_run_id("2026-12-05_1000_PP-1-a")
        rows = [pr.results_row(self.lanes, "/r", run, self.files, archived=True),
                pr.archive_row("/a", self.files)]
        lines = pr.media_lines(rows)
        self.assertTrue(lines[-1].startswith("total: 2.2 KB, of which safe to delete 1.1 KB"),
                        lines[-1])
        self.assertTrue(any("none found" in l for l in lines))
        self.assertFalse(any(l.startswith("  SAFE") for l in lines))
        self.assertTrue(any(l.startswith("  SAFE") for l in pr.media_lines(rows, verbose=True)))

    def test_format_bytes(self):
        self.assertEqual("512 B", pr.format_bytes(512))
        self.assertEqual("1.5 KB", pr.format_bytes(1536))
        self.assertEqual("2.0 GB", pr.format_bytes(2 << 30))


class ToolShellTests(unittest.TestCase):
    """The shell imports, parses its commands and has no delete path."""

    def test_the_tool_has_no_delete_command(self):
        with open(os.path.join(TOOLS_DIR, "parity_regen.py"), encoding="utf-8") as fh:
            src = fh.read()
        for call in ("os.remove", "os.unlink", "shutil.rmtree", "os.rmdir", "rmtree("):
            self.assertNotIn(call, src)
        self.assertEqual({"plan", "run", "view", "media"},
                         set(re.findall(r'sub\.add_parser\("(\w+)"', src)))


if __name__ == "__main__":
    unittest.main()
