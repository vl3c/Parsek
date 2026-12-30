"""Unit tests for the part ghost parity verifier (``harness/lib/partparity.py``) and its
hlib decisions (the harvest plan, retention, the archive file set, the verdict classes).

Design: docs/dev/design-part-ghost-parity.md sections 5, 6 and 10.

Fixtures. ``testdata/partparity/pp1/`` is COPIED from the real green P2 flight
(``automation/stock-minimal/parsek-partparity/pp1/``, run ``2026-11-21_1739``, automation
DLL sha256 prefix a46e8133): the manifest and ten of its sidecars verbatim, and five atlases
(``ctl-empty``, ``ctl-ghost-missing-mesh``, ``ctl-ghost-scale90``, ``ctl-ghost-rot90``,
``decoupler.2--basic--6fabf1e2``) whose alpha channel is kept byte for byte with zero RGB.
No image file is committed (test_gui_mirror_fidelity.NoCommittedImagesTests), so each atlas
is stored as ``<caseId>.alpha.gz`` (its alpha plane, ``_partparity_fixture.read_alpha_fixture``)
and ``setUpModule`` rebuilds the label dir in a temp dir with real RGBA PNGs written by
gui_mirror.write_png; PP1 names that temp dir and PP1_COMMITTED the committed one. The shape
measures read alpha only, so the recompute must still match the C# numbers exactly.
Synthetic sweeps come from ``_partparity_fixture.py``, whose measures are a
pixel-by-pixel transcription of ``PartParityMetrics.Measure``.

Run: ``cd harness && python -m unittest discover -s lib -q``.
"""

import copy
import contextlib
import gzip
import json
import math
import os
import random
import re
import shutil
import sys
import tempfile
import unittest
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.join(HERE, "..", "tools"))

import _partparity_fixture as fx  # noqa: E402
import gui_mirror  # noqa: E402
import hlib  # noqa: E402
import partparity as pp  # noqa: E402
from _fixture_corpus import load_toml  # noqa: E402

PP1_COMMITTED = os.path.join(HERE, "testdata", "partparity", "pp1")
# The materialized label dir (setUpModule): the committed files plus a PNG per atlas.
PP1 = None
_PP1_TMP = None
REPO_ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
CS_DIR = os.path.join(REPO_ROOT, "Source", "Parsek", "TestCommands")
RUN_ID = "2026-11-21_1739_PP-1-part-parity-stock"


def setUpModule():
    global PP1, _PP1_TMP
    _PP1_TMP = tempfile.mkdtemp(prefix="parsek-partparity-pp1-")
    PP1 = os.path.join(_PP1_TMP, "pp1")
    fx.materialize_alpha_fixtures(PP1_COMMITTED, PP1)
    for name in ("fx_measure_tile", "burst_measure_bin", "recompute_view"):
        patcher = mock.patch.object(pp, name, fx.memo_pure(getattr(pp, name)))
        patcher.start()
        unittest.addModuleCleanup(patcher.stop)


def tearDownModule():
    global PP1, _PP1_TMP
    if _PP1_TMP:
        shutil.rmtree(_PP1_TMP, ignore_errors=True)
    PP1 = _PP1_TMP = None


def _load(name):
    with open(os.path.join(PP1, name), encoding="utf-8") as fh:
        return json.load(fh)


def _fixture_sweep():
    names = sorted(os.listdir(PP1))
    sidecars = {n[:-len(pp.SIDECAR_SUFFIX)]: _load(n) for n in names
                if n.endswith(pp.SIDECAR_SUFFIX)}
    atlases = tuple(n for n in names if n.endswith(pp.ATLAS_SUFFIX)
                    and not n.endswith(pp.THUMB_SUFFIX))
    return pp.SweepInput("pp1", True, _load("manifest.json"), None, sidecars, atlases)


def _read_dir(label_dir, label="pp1"):
    names = sorted(os.listdir(label_dir))
    sidecars = {}
    for n in names:
        if n.endswith(pp.SIDECAR_SUFFIX):
            with open(os.path.join(label_dir, n), encoding="utf-8") as fh:
                sidecars[n[:-len(pp.SIDECAR_SUFFIX)]] = json.load(fh)
    with open(os.path.join(label_dir, pp.MANIFEST_FILE), encoding="utf-8") as fh:
        manifest = json.load(fh)
    atlases = tuple(n for n in names if n.endswith(pp.ATLAS_SUFFIX)
                    and not n.endswith(pp.THUMB_SUFFIX))
    return pp.SweepInput(label, True, manifest, None, sidecars, atlases)


class AlphaFixtureRoundTripTests(unittest.TestCase):
    """The committed alpha fixtures rebuild to PNGs that read back to the same alpha
    plane through gui_mirror.read_png, with zero RGB, so the recompute below reads what
    the C# capture wrote."""

    def test_the_committed_atlases_are_exactly_the_alpha_fixtures(self):
        names = sorted(os.listdir(PP1_COMMITTED))
        alpha = sorted(n[:-len(fx.ALPHA_FIXTURE_SUFFIX)] for n in names
                       if n.endswith(fx.ALPHA_FIXTURE_SUFFIX))
        self.assertEqual(sorted(RecomputeMatchesTheCSharpSidecarsTests.ATLASES), alpha)
        rebuilt = sorted(n[:-len(pp.ATLAS_SUFFIX)] for n in os.listdir(PP1)
                         if n.endswith(pp.ATLAS_SUFFIX) and not n.endswith(pp.THUMB_SUFFIX))
        self.assertEqual(alpha, rebuilt)

    def test_every_rebuilt_png_round_trips_to_its_alpha_bytes(self):
        for cid in RecomputeMatchesTheCSharpSidecarsTests.ATLASES:
            with self.subTest(case=cid):
                w, h, alpha = fx.read_alpha_fixture(
                    os.path.join(PP1_COMMITTED, cid + fx.ALPHA_FIXTURE_SUFFIX))
                rw, rh, bpp, px = gui_mirror.read_png(os.path.join(PP1, cid + pp.ATLAS_SUFFIX))
                self.assertEqual((w, h, 4), (rw, rh, bpp))
                self.assertEqual(alpha, px[3::4])
                self.assertEqual(px, fx.alpha_to_rgba(w, h, alpha))
                side = _load(cid + pp.SIDECAR_SUFFIX)
                self.assertEqual(w, len(side["atlas"]["cols"]) * side["atlas"]["tile"])

    def test_a_corrupt_alpha_fixture_is_refused(self):
        tmp = tempfile.mkdtemp(prefix="parsek-partparity-alpha-")
        try:
            bad = os.path.join(tmp, "x" + fx.ALPHA_FIXTURE_SUFFIX)
            with open(bad, "wb") as fh:
                fh.write(gzip.compress(fx.ALPHA_FIXTURE_MAGIC + bytes([0, 0, 0, 2, 0, 0, 0, 2, 0])))
            with self.assertRaises(ValueError):
                fx.read_alpha_fixture(bad)
            with open(bad, "wb") as fh:
                fh.write(gzip.compress(b"XXXX" + bytes(12)))
            with self.assertRaises(ValueError):
                fx.read_alpha_fixture(bad)
        finally:
            shutil.rmtree(tmp, ignore_errors=True)


class RecomputeMatchesTheCSharpSidecarsTests(unittest.TestCase):
    """The instrument check against the C# instrument itself: the Python recompute of
    the real flight's atlases reproduces every shape number the C# sidecar wrote."""

    ATLASES = ("ctl-empty", "ctl-ghost-missing-mesh", "ctl-ghost-scale90",
               "ctl-ghost-rot90", "decoupler.2--basic--6fabf1e2")

    def test_every_committed_atlas_recomputes_to_its_sidecar(self):
        for cid in self.ATLASES:
            with self.subTest(case=cid):
                atlas = gui_mirror.read_png(os.path.join(PP1, cid + ".png"))
                self.assertEqual([], pp.recompute_case(_load(cid + pp.SIDECAR_SUFFIX), atlas))

    def test_the_fixture_is_not_vacuous(self):
        # The missing-mesh control's side-a real-only blob is the 306 px cube; scale90
        # has thousands of mismatch pixels; rot90 has both sides; the C# empty control
        # has zero coverage. A recompute that read nothing would not match these.
        mm = _load("ctl-ghost-missing-mesh.part.json")["views"][0]
        self.assertEqual(306, mm["realOnlyBlobPx"])
        self.assertGreater(_load("ctl-ghost-scale90.part.json")["views"][0]["realOnlyTolPx"], 10000)
        rot = _load("ctl-ghost-rot90.part.json")["views"][0]
        self.assertGreater(rot["ghostOnlyBlobPx"], 0)
        self.assertGreater(rot["realOnlyBlobPx"], 0)
        self.assertEqual(0, _load("ctl-empty.part.json")["views"][0]["orPx"])

    def test_one_flipped_alpha_byte_is_a_mismatch(self):
        # Negative control: turn one covered real pixel of the cube's side-a tile off.
        w, h, bpp, px = gui_mirror.read_png(os.path.join(PP1, "ctl-ghost-missing-mesh.png"))
        side = _load("ctl-ghost-missing-mesh.part.json")
        bbox = side["views"][0]["bbox"]["real"]
        x = bbox[0] + bbox[2] - 2          # inside the cube, at the +X edge of the box
        y = bbox[1] + bbox[3] // 2
        buf = bytearray(px)
        buf[(y * w + x) * 4 + 3] = 0
        diffs = pp.recompute_case(side, (w, h, bpp, bytes(buf)))
        self.assertTrue(any(d.startswith("side-a.realPx:") for d in diffs), diffs)

    def test_a_tampered_sidecar_number_is_a_mismatch(self):
        side = _load("ctl-ghost-scale90.part.json")
        atlas = gui_mirror.read_png(os.path.join(PP1, "ctl-ghost-scale90.png"))
        for key, delta in (("realOnlyBlobPx", 1), ("ghostOnlyTolPx", 1), ("andPx", -1)):
            with self.subTest(key=key):
                bad = fx.clone(side)
                bad["views"][2][key] += delta
                diffs = pp.recompute_case(bad, atlas)
                self.assertEqual(1, len(diffs), diffs)
                self.assertTrue(diffs[0].startswith("top.%s:" % key), diffs)
        bad = fx.clone(side)
        bad["views"][1]["centroid"]["real"][0] += 0.01
        self.assertTrue(any("centroid.real" in d for d in pp.recompute_case(bad, atlas)))
        bad = fx.clone(side)
        bad["views"][0]["bbox"]["ghost"][2] += 1
        self.assertTrue(any("bbox.ghost" in d for d in pp.recompute_case(bad, atlas)))

    def test_an_atlas_whose_layout_disagrees_is_a_mismatch(self):
        side = _load("ctl-empty.part.json")
        atlas = gui_mirror.read_png(os.path.join(PP1, "ctl-empty.png"))
        bad = fx.clone(side)
        bad["atlas"]["cols"] = bad["atlas"]["cols"][:3]
        self.assertTrue(pp.recompute_case(bad, atlas))
        bad = fx.clone(side)
        bad["atlas"]["tile"] = 256
        self.assertTrue(pp.recompute_case(bad, atlas))


class RecomputeMatchesTheReferenceTranscriptionTests(unittest.TestCase):
    """The fast whole-row recompute against a pixel-by-pixel transcription of the C#
    definitions, over random masks (blobs, edges, borders, thin lines, empty sides)."""

    def test_random_masks(self):
        rnd = random.Random(20261121)
        for trial in range(60):
            tile = rnd.choice((5, 8, 13, 16))
            real = [[rnd.random() < 0.45 for _ in range(tile)] for _ in range(tile)]
            ghost = [[(c if rnd.random() < 0.8 else not c) for c in row] for row in real]
            if trial % 7 == 0:
                ghost = fx.empty_mask(tile)
            if trial % 11 == 0:
                real = fx.empty_mask(tile)
            ref = fx.reference_measure(real, ghost, tile * tile * 0.5)
            rows = lambda m: [int("".join("1" if b else "0" for b in r), 2) for r in m]  # noqa: E731
            got = pp.recompute_view(rows(real), rows(ghost), tile)
            for key in pp.RECOMPUTED_INT_KEYS + ("bbox", "touchesBorder"):
                self.assertEqual(ref[key], got[key], (trial, key))
            for side in ("real", "ghost"):
                if ref["centroid"][side] is None:
                    self.assertIsNone(got["centroid"][side])
                else:
                    self.assertAlmostEqual(ref["centroid"][side][0], got["centroid"][side][0], 12)
                    self.assertAlmostEqual(ref["centroid"][side][1], got["centroid"][side][1], 12)
            self.assertAlmostEqual(ref["iou"], got["iou"], 12)

    def test_blob_connectivity_is_four(self):
        # Two diagonal pixels are two blobs of 1, not one blob of 2.
        rows = [0b10, 0b01]
        self.assertEqual(1, pp.largest_blob(rows, 2))
        self.assertEqual(3, pp.largest_blob([0b110, 0b010], 3))
        # A U shape joins through its base.
        self.assertEqual(7, pp.largest_blob([0b101, 0b101, 0b111], 3))

    def test_the_tolerance_is_the_eight_neighbourhood(self):
        # A real-only pixel diagonally adjacent to a ghost pixel is not counted.
        real = [0b100, 0b000, 0b000]
        ghost = [0b000, 0b010, 0b000]
        got = pp.recompute_view(real, ghost, 3)
        self.assertEqual(1, got["realOnlyPx"])
        self.assertEqual(0, got["realOnlyTolPx"])
        far = pp.recompute_view([0b100, 0, 0], [0, 0, 0b001], 3)
        self.assertEqual(1, far["realOnlyTolPx"])

    def test_the_coverage_threshold_is_alpha_byte_128(self):
        # A 2 x 2 tile with alphas 127 | 128 over 255 | 0: bit (1 - x) is pixel x.
        px = bytes([0, 0, 0, 127, 0, 0, 0, 128, 0, 0, 0, 255, 0, 0, 0, 0])
        self.assertEqual([0b01, 0b10], pp.tile_alpha_rows(px, 2, 4, 0, 0, 2))
        with self.assertRaises(ValueError):
            pp.tile_alpha_rows(px[:12], 2, 3, 0, 0, 2)

    def test_a_synthetic_sweep_recomputes_clean_end_to_end(self):
        tmp = tempfile.mkdtemp(prefix="pp-synth-")
        try:
            fx.build_sweep(tmp, parts=4)
            sweep = _read_dir(tmp)
            for cid, side in sweep.sidecars.items():
                with self.subTest(case=cid):
                    atlas = gui_mirror.read_png(os.path.join(tmp, side["atlas"]["file"]))
                    self.assertEqual([], pp.recompute_case(side, atlas))
        finally:
            shutil.rmtree(tmp, ignore_errors=True)


class ViewAndCaseVerdictTests(unittest.TestCase):

    @staticmethod
    def _view(**kw):
        v = {"view": "side-a", "realOnlyBlobPx": 0, "ghostOnlyBlobPx": 0,
             "realOnlyBlobPct": 0.0, "ghostOnlyBlobPct": 0.0, "colorBlobPx": 0}
        v.update(kw)
        return v

    def test_the_fail_lines(self):
        j = pp.judge_view
        self.assertEqual(pp.VERDICT_PASS, j(self._view()).verdict)
        # "exceeds": the line itself is not over it.
        self.assertEqual(pp.VERDICT_WARN, j(self._view(realOnlyBlobPx=64)).verdict)
        self.assertEqual(pp.VERDICT_FAIL, j(self._view(realOnlyBlobPx=65)).verdict)
        self.assertEqual(pp.VERDICT_FAIL, j(self._view(ghostOnlyBlobPx=65)).verdict)
        self.assertEqual(pp.VERDICT_FAIL, j(self._view(ghostOnlyBlobPct=0.21)).verdict)
        self.assertEqual(pp.VERDICT_FAIL, j(self._view(colorBlobPx=257)).verdict)
        self.assertEqual(pp.VERDICT_WARN, j(self._view(colorBlobPx=256)).verdict)

    def test_the_warn_lines_are_a_quarter(self):
        j = pp.judge_view
        self.assertEqual(pp.VERDICT_PASS, j(self._view(realOnlyBlobPx=16)).verdict)
        self.assertEqual(pp.VERDICT_WARN, j(self._view(realOnlyBlobPx=17)).verdict)
        self.assertEqual(pp.VERDICT_PASS, j(self._view(realOnlyBlobPct=0.05)).verdict)
        self.assertEqual(pp.VERDICT_WARN, j(self._view(realOnlyBlobPct=0.051)).verdict)
        self.assertEqual(pp.VERDICT_PASS, j(self._view(colorBlobPx=64)).verdict)
        self.assertEqual(pp.VERDICT_WARN, j(self._view(colorBlobPx=65)).verdict)

    def test_an_unmeasured_percentage_is_not_judged(self):
        self.assertEqual(pp.VERDICT_PASS,
                         pp.judge_view(self._view(realOnlyBlobPct=None, ghostOnlyBlobPct=None)).verdict)

    def test_the_real_flight_part_cases_read_as_measured(self):
        # decoupler.2: colour blobs 40 / 18 px, under the 64 px warn line -> pass;
        # clydesdale still animating -> judged, not an error.
        dec = pp.judge_case(_load("decoupler.2--basic--6fabf1e2.part.json"))
        self.assertEqual(pp.VERDICT_PASS, dec.verdict)
        self.assertEqual(40, dec.max_color_blob_px)
        cly = pp.judge_case(_load("clydesdale--default--89327fba.part.json"))
        self.assertEqual(pp.SETUP_STILL_ANIMATING, cly.setup_status)
        self.assertEqual(pp.VERDICT_PASS, cly.verdict)
        # The missing-mesh control, judged as a part, fails on shape and structure.
        mm = pp.judge_case(_load("ctl-ghost-missing-mesh.part.json"))
        self.assertEqual(pp.VERDICT_FAIL, mm.verdict)
        self.assertIn("missing-rendered:PartParityPlantedCube", mm.reasons)
        self.assertEqual(318, mm.max_shape_blob_px)

    def test_structure_fails_only_on_rendered_entries(self):
        side = fx.clone(_load("clydesdale--default--89327fba.part.json"))
        side["structure"]["missingOnGhost"] = [{"key": "a/b", "mesh": "m", "rendered": False}]
        self.assertEqual(pp.VERDICT_PASS, pp.judge_case(side).verdict)
        side["structure"]["extraOnGhost"] = [{"key": "plume", "mesh": "p", "rendered": True}]
        c = pp.judge_case(side)
        self.assertEqual(pp.VERDICT_FAIL, c.verdict)
        self.assertIn("extra-rendered:plume", c.reasons)

    def test_a_context_dependent_part_caps_picture_fails_at_warn(self):
        side = fx.clone(_load("clydesdale--default--89327fba.part.json"))
        side["views"][0]["colorBlobPx"] = 5000
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(side).verdict)
        side["tags"] = ["context-dependent"]
        c = pp.judge_case(side)
        self.assertEqual(pp.VERDICT_WARN, c.verdict)
        self.assertIn(pp.REASON_CONTEXT_POSE, c.reasons)
        side["structure"]["extraOnGhost"] = [{"key": "plume", "mesh": "p", "rendered": True}]
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(side).verdict,
                         "a structural defect still fails on a context-dependent part")

    def test_a_part_with_a_skipped_depth_mask_is_judged_on_its_pictures(self):
        # The capture repairs the real mask (design 4.2 step 0), so a depth-mask part has no
        # cap: its skipped mask is not a missing mesh, and a picture fail stays a fail.
        side = fx.clone(_load("clydesdale--default--89327fba.part.json"))
        side["structure"]["missingOnGhost"] = [
            {"key": "a/RCSMask", "mesh": "", "rendered": True, "nonVisual": "depth-mask"}]
        self.assertEqual(pp.VERDICT_PASS, pp.judge_case(side).verdict)
        side["views"][0]["colorBlobPx"] = 5000
        c = pp.judge_case(side)
        self.assertEqual(pp.VERDICT_FAIL, c.verdict)
        self.assertFalse(any(r.startswith("depth-mask") for r in c.reasons), c.reasons)
        side["structure"]["missingOnGhost"] = [{"key": "a/b/RCSMask", "mesh": "", "rendered": True}]
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(side).verdict, "pre-key sidecar: no cap either")

    def test_an_unrepaired_depth_mask_is_a_setup_fault_not_a_ghost_fail(self):
        # The repair could not fix a real mask: the real picture is not the player's part, so
        # the case is an error (setup fault), never a ghost fail, and it is a complete record.
        side = fx.clone(_load("clydesdale--default--89327fba.part.json"))
        side["views"][0]["colorBlobPx"] = 5000
        side["flags"] = list(side.get("flags") or []) + ["depth-mask-repaired:1", "depth-mask-unrepaired:1"]
        side["setup"] = {"status": pp.SETUP_DEPTH_MASK_UNREPAIRED,
                         "detail": "depth-mask m3=ModuleDepthMask:unsupported:members-missing"}
        self.assertTrue(pp.is_setup_fault(pp.SETUP_DEPTH_MASK_UNREPAIRED))
        c = pp.judge_case(side)
        self.assertEqual(pp.VERDICT_ERROR, c.verdict)
        self.assertEqual("setup:depth-mask-unrepaired", c.reasons[0])
        self.assertIsNone(pp._sidecar_complete(side, side["caseId"]))

    def test_a_non_visual_renderer_missing_on_the_ghost_is_not_a_missing_mesh(self):
        side = fx.clone(_load("clydesdale--default--89327fba.part.json"))
        for entry in ({"key": "a/RCSMask", "mesh": "", "rendered": True, "nonVisual": "depth-mask"},
                      {"key": "a/fx", "mesh": "", "rendered": True, "nonVisual": "fx"},
                      {"key": "a/Ladder", "mesh": None, "rendered": True, "nonVisual": "no-mesh"},
                      # a sidecar from before the nonVisual key: the path decides
                      {"key": "a/RCSjet/Waterfall/FX/fx-cylinder/CylinderMesh", "mesh": "",
                       "rendered": True},
                      {"key": "a/b/solarshroud_mask", "mesh": "", "rendered": True}):
            side["structure"]["missingOnGhost"] = [entry]
            self.assertEqual(pp.VERDICT_PASS, pp.judge_case(side).verdict, entry["key"])
        side["structure"]["missingOnGhost"] = [
            {"key": "a/Mask", "mesh": "m", "rendered": True, "nonVisual": None}]
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(side).verdict,
                         "a nonVisual key that is null is a visible renderer, whatever its name")
        side["structure"]["missingOnGhost"] = [{"key": "model/Tank", "mesh": "m", "rendered": True}]
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(side).verdict)

    def test_the_skin_proof(self):
        side = fx.clone(_load("clydesdale--default--89327fba.part.json"))
        side["skin"] = {"module": "ModulePartVariants", "moduleId": None, "requested": "Dark",
                        "real": "Dark", "snapshot": "Dark", "ghost": "Light"}
        c = pp.judge_case(side)
        self.assertEqual(pp.VERDICT_FAIL, c.verdict)
        self.assertIn("skin-mismatch:real=Dark ghost=Light", c.reasons)
        side["skin"]["real"] = "Light"
        c = pp.judge_case(side)
        self.assertEqual(pp.VERDICT_ERROR, c.verdict)
        self.assertTrue(any(r.startswith("skin-not-applied:") for r in c.reasons))
        # PartParitySkinRules.GhostFlags: a variant part whose ghost applied no variant
        # differs (null on one side only); names match case-insensitively; no module, no
        # comparison; a B9 part's unread ghost is the known gap, a warn.
        side["skin"] = {"module": "ModulePartVariants", "requested": "Basic", "real": "Basic",
                        "snapshot": "Basic", "ghost": None}
        c = pp.judge_case(side)
        self.assertEqual(pp.VERDICT_FAIL, c.verdict)
        self.assertIn("skin-mismatch:real=Basic ghost=None", c.reasons)
        side["skin"]["ghost"] = "basic"
        self.assertEqual(pp.VERDICT_PASS, pp.judge_case(side).verdict)
        side["skin"] = {"module": None, "requested": None, "real": None, "snapshot": None,
                        "ghost": "Dark"}
        self.assertEqual(pp.VERDICT_PASS, pp.judge_case(side).verdict)
        side["skin"] = {"module": "ModuleB9PartSwitch", "moduleId": "meshSwitch",
                        "requested": "Short", "real": "Short", "snapshot": "Short", "ghost": None}
        c = pp.judge_case(side)
        self.assertEqual(pp.VERDICT_WARN, c.verdict)
        self.assertIn("skin-not-modelled:b9", c.reasons)

    def test_the_skin_flags_cross_check_the_csharp_flags(self):
        side = fx.clone(_load("clydesdale--default--89327fba.part.json"))
        self.assertIsNone(pp.skin_flag_disagreement(side))
        side["skin"] = {"module": "ModulePartVariants", "requested": "Dark", "real": "Dark",
                        "snapshot": "Dark", "ghost": "Light"}
        self.assertEqual("skin flags: sidecar=- derived=skin-mismatch",
                         pp.skin_flag_disagreement(side))
        side["flags"] = list(side["flags"]) + ["skin-mismatch"]
        self.assertIsNone(pp.skin_flag_disagreement(side))
        side["views"] = []
        side["flags"] = []
        self.assertIsNone(pp.skin_flag_disagreement(side), "no views: no ghost was built")
        # a failed ghost build still captures views; the C# writes no skin flags for it
        side = fx.clone(_load("clydesdale--default--89327fba.part.json"))
        side["skin"] = {"module": "ModulePartVariants", "requested": None, "real": "Dark",
                        "snapshot": "Dark", "ghost": None}
        side["flags"] = ["ghost-not-built"]
        self.assertIsNone(pp.skin_flag_disagreement(side))
        self.assertNotIn("skin-mismatch:real=Dark ghost=None", pp.judge_case(side).reasons)

    def test_a_setup_fault_is_an_error_and_no_views_is_an_error(self):
        side = fx.clone(_load("clydesdale--default--89327fba.part.json"))
        for status in (pp.SETUP_CRASHED, pp.SETUP_SPAWN_TIMEOUT, pp.SETUP_DIED_SETTLING,
                       pp.SETUP_SKIN_NOT_APPLIED):
            side["setup"]["status"] = status
            self.assertEqual(pp.VERDICT_ERROR, pp.judge_case(side).verdict, status)
        side["setup"]["status"] = pp.SETUP_OK
        side["views"] = []
        c = pp.judge_case(side)
        self.assertEqual(pp.VERDICT_ERROR, c.verdict)
        self.assertEqual("no-views", c.reasons[0])


class ControlsAndCompletenessTests(unittest.TestCase):

    def test_the_real_manifest_controls_are_ok(self):
        c = pp.check_controls(_load("manifest.json"))
        self.assertTrue(c.ok, c.problems)
        self.assertEqual(len(pp.CONTROL_IDS), len(c.outcomes))

    def test_a_bad_absent_or_pending_control_fails(self):
        m = _load("manifest.json")
        bad = fx.clone(m)
        bad["controls"][3]["outcome"] = "bad"
        self.assertIn("ctl-ghost-scale90:bad", pp.check_controls(bad).problems)
        absent = fx.clone(m)
        del absent["controls"][7]
        self.assertIn("ctl-wrong-skin:absent", pp.check_controls(absent).problems)
        pending = fx.clone(m)
        pending["progress"]["controls"] = "pending"
        self.assertFalse(pp.check_controls(pending).ok)
        off = fx.clone(m)
        off["controls"] = []
        off["progress"]["controls"] = "off"
        self.assertFalse(pp.check_controls(off).ok)

    def test_the_trimmed_fixture_is_incomplete_by_its_missing_sidecars(self):
        sweep = _fixture_sweep()
        k = pp.check_completeness(sweep.manifest, sweep.sidecars)
        self.assertFalse(k.ok)
        # 20 planned parts + 8 controls; the fixture keeps 2 part sidecars + 8 controls.
        self.assertEqual(28, k.planned)
        self.assertEqual(10, k.complete)
        self.assertIn("18 case(s) without a complete sidecar", k.problems[0])

    def test_a_complete_synthetic_sweep_and_each_way_it_can_be_incomplete(self):
        tmp = tempfile.mkdtemp(prefix="pp-complete-")
        try:
            fx.build_sweep(tmp, parts=3)
            sweep = _read_dir(tmp)
            self.assertTrue(pp.check_completeness(sweep.manifest, sweep.sidecars).ok)
            # progress.complete false
            m = fx.clone(sweep.manifest)
            m["progress"]["complete"] = False
            self.assertIn("progress.complete=False",
                          pp.check_completeness(m, sweep.sidecars).problems)
            # a crashed case is a recorded setup fault: complete
            side = fx.clone(sweep.sidecars)
            side["part1--default--00000001"]["setup"]["status"] = pp.SETUP_CRASHED
            side["part1--default--00000001"]["views"] = []
            k = pp.check_completeness(sweep.manifest, side)
            self.assertTrue(k.ok)
            self.assertEqual(1, k.setup_faults)
            # an unreadable sidecar, a wrong schema, an ok case with no views
            for mutate, needle in (
                    (lambda s: s.__setitem__("part0--default--00000000", None), "no-sidecar"),
                    (lambda s: s["part0--default--00000000"].__setitem__("schema", "x"), "schema=x"),
                    (lambda s: s["part0--default--00000000"].__setitem__("views", []), "no-views"),
                    (lambda s: s.pop("ctl-empty"), "ctl-empty:no-sidecar"),
                    (lambda s: s["part0--default--00000000"].__setitem__("atlas", None),
                     "part0--default--00000000:no-atlas")):
                side = fx.clone(sweep.sidecars)
                mutate(side)
                k = pp.check_completeness(sweep.manifest, side, atlases=sweep.atlases)
                self.assertFalse(k.ok)
                self.assertIn(needle, " ".join(k.problems))
            # a case with views whose atlas file was not harvested
            self.assertTrue(pp.check_completeness(sweep.manifest, sweep.sidecars,
                                                  atlases=sweep.atlases).ok)
            gone = tuple(a for a in sweep.atlases if not a.startswith("part1--"))
            k = pp.check_completeness(sweep.manifest, sweep.sidecars, atlases=gone)
            self.assertFalse(k.ok)
            self.assertIn("part1--default--00000001:atlas-missing:part1--default--00000001",
                          " ".join(k.problems))
            # a case still owed a solo run, a stale inflight
            k = pp.check_completeness(sweep.manifest, sweep.sidecars,
                                      isolate_lines=["part2--default--00000002"])
            self.assertIn("isolate.txt owes 1", k.problems[0])
            k = pp.check_completeness(sweep.manifest, sweep.sidecars,
                                      inflight_lines=["part2--default--00000002", "#solo"])
            self.assertIn("inflight.txt left behind: part2--default--00000002", k.problems[0])
        finally:
            shutil.rmtree(tmp, ignore_errors=True)


class SampleTests(unittest.TestCase):

    def test_the_sample_is_seeded_by_the_run_id_and_sized_two_percent(self):
        ids = ["c%04d" % i for i in range(950)]
        a = pp.select_recompute_sample(ids, RUN_ID)
        self.assertEqual(19, len(a))  # ceil(0.02 * 950)
        self.assertEqual(a, pp.select_recompute_sample(list(reversed(ids)), RUN_ID))
        self.assertNotEqual(a, pp.select_recompute_sample(ids, RUN_ID + "_a2"))
        self.assertEqual(sorted(a), a)
        self.assertEqual(1, len(pp.select_recompute_sample(ids[:3], RUN_ID)))
        self.assertEqual([], pp.select_recompute_sample([], RUN_ID))


class EvaluateSweepTests(unittest.TestCase):

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="pp-eval-")

    def tearDown(self):
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _eval(self, gating=False, read_png=gui_mirror.read_png, **kw):
        fx.build_sweep(self.tmp, **kw)
        sweep = _read_dir(self.tmp)
        return pp.evaluate_sweep(sweep, RUN_ID, gating, read_png,
                                 lambda n: os.path.join(self.tmp, n)), sweep

    def test_a_clean_sweep_reports_and_recomputes_every_control(self):
        res, _ = self._eval(parts=5)
        self.assertEqual(pp.STATUS_REPORT, res.status)
        self.assertIsNone(res.invalid_subkind)
        self.assertEqual(5, res.counts["cases"])
        self.assertEqual(5, res.counts[pp.VERDICT_PASS])
        self.assertEqual(list(pp.CONTROL_IDS) + pp.select_recompute_sample(
            ["part%d--default--0000000%d" % (i, i) for i in range(5)], RUN_ID), res.recompute_ids)
        self.assertEqual([], res.recompute_mismatches)
        doc = pp.verdicts_document(res, RUN_ID)
        self.assertEqual(pp.VERDICTS_SCHEMA, doc["schema"])
        self.assertEqual(5, len(doc["cases"]))
        json.dumps(doc)

    def test_gating_turns_the_part_verdicts_into_pass_or_fail(self):
        res, _ = self._eval(gating=True, parts=2)
        self.assertEqual(pp.STATUS_PASS, res.status)
        shutil.rmtree(self.tmp)
        # The ghost shifted 3 px on a 6 px square: an 18 px blob in a 72 px box area
        # (25 %), far over 0.2 %.
        res, _ = self._eval(gating=True, parts=2, part_ghost_shift=3)
        self.assertEqual(pp.STATUS_FAIL, res.status)
        self.assertEqual(2, res.counts[pp.VERDICT_FAIL])
        shutil.rmtree(self.tmp)
        res, _ = self._eval(gating=False, parts=2, part_ghost_shift=3)
        self.assertEqual(pp.STATUS_REPORT, res.status, "report-only never fails")

    def test_a_bad_control_is_invalid_controls_ahead_of_everything(self):
        res, _ = self._eval(control_outcome="bad", complete=False)
        self.assertEqual(pp.STATUS_INVALID, res.status)
        self.assertEqual(pp.INVALID_CONTROLS_SUBKIND, res.invalid_subkind)

    def _damage_host(self, reason="parts", detail="pid=7 parts 13->9 at before wave 3"):
        path = os.path.join(self.tmp, pp.MANIFEST_FILE)
        with open(path, encoding="utf-8") as fh:
            doc = json.load(fh)
        doc["progress"].update({"complete": False, "hostDamaged": True,
                                "hostDamage": reason, "hostDamageDetail": detail})
        with open(path, "w", encoding="utf-8") as fh:
            fh.write(json.dumps(doc))

    def test_a_damaged_host_is_invalid_host_damaged_ahead_of_everything(self):
        # A stopped sweep also shows a pending control and an incomplete sweep: the
        # host damage is their cause, so it names the row; the symptoms stay listed.
        fx.build_sweep(self.tmp, control_outcome="pending", complete=False)
        self._damage_host()
        res = pp.evaluate_sweep(_read_dir(self.tmp), RUN_ID, False, gui_mirror.read_png,
                                lambda n: os.path.join(self.tmp, n))
        self.assertEqual((pp.STATUS_INVALID, pp.INVALID_HOST_DAMAGED_SUBKIND),
                         (res.status, res.invalid_subkind))
        self.assertEqual("host damaged: reason=parts detail=pid=7 parts 13->9 at before wave 3",
                         res.problems[0])
        self.assertTrue(any(p.startswith("controls: ") for p in res.problems))
        self.assertTrue(any(p.startswith("completeness: ") for p in res.problems))
        # Armed or not: a damaged host never reads as part findings.
        res = pp.evaluate_sweep(_read_dir(self.tmp), RUN_ID, True, gui_mirror.read_png,
                                lambda n: os.path.join(self.tmp, n))
        self.assertEqual(pp.INVALID_HOST_DAMAGED_SUBKIND, res.invalid_subkind)
        self.assertEqual(pp.INVALID_HOST_DAMAGED_SUBKIND,
                         pp.verdicts_document(res, RUN_ID)["invalidSubkind"])

    def test_host_damage_reads_only_a_true_flag(self):
        self.assertIsNone(pp.host_damage({}))
        self.assertIsNone(pp.host_damage({"progress": None}))
        self.assertIsNone(pp.host_damage({"progress": {"hostDamaged": False, "hostDamage": "parts"}}))
        self.assertIsNone(pp.host_damage({"progress": {"hostDamaged": "true"}}))
        self.assertEqual("host damaged: reason=gone detail=None",
                         pp.host_damage({"progress": {"hostDamaged": True, "hostDamage": "gone"}}))
        # A clean sweep (the fixture writes no host keys, like a pre-guard manifest) reports.
        res, _ = self._eval(parts=2)
        self.assertEqual(pp.STATUS_REPORT, res.status)

    def test_an_incomplete_sweep_is_invalid_incomplete(self):
        res, _ = self._eval(complete=False)
        self.assertEqual(pp.INVALID_INCOMPLETE_SUBKIND, res.invalid_subkind)

    def test_a_recompute_mismatch_is_invalid_instrument(self):
        fx.build_sweep(self.tmp)
        path = os.path.join(self.tmp, "ctl-ghost-rot90" + pp.SIDECAR_SUFFIX)
        with open(path, encoding="utf-8") as fh:
            doc = json.load(fh)
        doc["views"][0]["ghostOnlyTolPx"] += 1
        with open(path, "w", encoding="utf-8") as fh:
            fh.write(json.dumps(doc))
        res = pp.evaluate_sweep(_read_dir(self.tmp), RUN_ID, False, gui_mirror.read_png,
                                lambda n: os.path.join(self.tmp, n))
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)
        self.assertTrue(res.recompute_mismatches[0].startswith("ctl-ghost-rot90 side-a.ghostOnlyTolPx"))

    def test_a_missing_atlas_is_invalid_incomplete(self):
        fx.build_sweep(self.tmp, parts=3)
        victim = [n for n in os.listdir(self.tmp) if n.startswith("part2--")
                  and n.endswith(pp.ATLAS_SUFFIX) and not n.endswith(pp.THUMB_SUFFIX)]
        self.assertEqual(1, len(victim))
        os.remove(os.path.join(self.tmp, victim[0]))
        res = pp.evaluate_sweep(_read_dir(self.tmp), RUN_ID, False, gui_mirror.read_png,
                                lambda n: os.path.join(self.tmp, n))
        self.assertEqual(pp.INVALID_INCOMPLETE_SUBKIND, res.invalid_subkind)
        self.assertIn("atlas-missing", " ".join(res.problems))

    def test_a_skin_flag_disagreement_is_invalid_instrument(self):
        fx.build_sweep(self.tmp, parts=2)
        path = os.path.join(self.tmp, "part1--default--00000001" + pp.SIDECAR_SUFFIX)
        with open(path, encoding="utf-8") as fh:
            doc = json.load(fh)
        doc["skin"] = {"module": "ModulePartVariants", "moduleId": None, "requested": "Dark",
                       "real": "Dark", "snapshot": "Dark", "ghost": "Light"}
        with open(path, "w", encoding="utf-8") as fh:
            fh.write(json.dumps(doc))
        res = pp.evaluate_sweep(_read_dir(self.tmp), RUN_ID, False, gui_mirror.read_png,
                                lambda n: os.path.join(self.tmp, n))
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)
        self.assertIn("part1--default--00000001 skin flags: sidecar=- derived=skin-mismatch",
                      res.recompute_mismatches)

    def test_an_unreadable_atlas_and_no_reader_are_instrument_faults(self):
        fx.build_sweep(self.tmp)
        with open(os.path.join(self.tmp, "ctl-empty.png"), "wb") as fh:
            fh.write(b"not a png")
        res = pp.evaluate_sweep(_read_dir(self.tmp), RUN_ID, False, gui_mirror.read_png,
                                lambda n: os.path.join(self.tmp, n))
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)
        self.assertIn("atlas unreadable", res.recompute_mismatches[0])
        res = pp.evaluate_sweep(_read_dir(self.tmp), RUN_ID, False, None, lambda n: n)
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)

    def test_an_absent_dir_or_manifest_is_incomplete(self):
        res = pp.evaluate_sweep(pp.SweepInput("pp1", False), RUN_ID, False, None, lambda n: n)
        self.assertEqual(pp.INVALID_INCOMPLETE_SUBKIND, res.invalid_subkind)
        res = pp.evaluate_sweep(pp.SweepInput("pp1", True, None, "missing manifest.json"),
                                RUN_ID, False, None, lambda n: n)
        self.assertEqual(pp.INVALID_INCOMPLETE_SUBKIND, res.invalid_subkind)
        self.assertIn("missing manifest.json", res.problems[0])

    def test_the_real_trimmed_fixture(self):
        # Controls ok, the recompute over the five committed atlases clean (the
        # control sidecars without an atlas here are not sampled), and incomplete
        # because 18 of the 20 part sidecars were not committed.
        res = pp.evaluate_sweep(_fixture_sweep(), RUN_ID, False, gui_mirror.read_png,
                                lambda n: os.path.join(PP1, n))
        self.assertTrue(res.controls.ok)
        self.assertEqual([], res.recompute_mismatches)
        self.assertEqual(["ctl-empty", "ctl-ghost-scale90", "ctl-ghost-rot90",
                          "ctl-ghost-missing-mesh", "decoupler.2--basic--6fabf1e2"],
                         res.recompute_ids)
        self.assertEqual(pp.INVALID_INCOMPLETE_SUBKIND, res.invalid_subkind)

    def test_combine_orders_the_invalid_subkinds(self):
        mk = lambda st, sub: pp.SweepResult("x", st, sub, False, [], None, None, [], [], [],  # noqa: E731
                                            pp._count([]))
        row = pp.combine([mk(pp.STATUS_INVALID, pp.INVALID_INCOMPLETE_SUBKIND),
                          mk(pp.STATUS_INVALID, pp.INVALID_CONTROLS_SUBKIND)], False)
        self.assertEqual(pp.INVALID_CONTROLS_SUBKIND, row.invalid_subkind)
        row = pp.combine([mk(pp.STATUS_INVALID, pp.INVALID_CONTROLS_SUBKIND),
                          mk(pp.STATUS_INVALID, pp.INVALID_HOST_DAMAGED_SUBKIND)], False)
        self.assertEqual(pp.INVALID_HOST_DAMAGED_SUBKIND, row.invalid_subkind)
        row = pp.combine([mk(pp.STATUS_REPORT, None)], False)
        self.assertEqual(pp.STATUS_REPORT, row.status)
        row = pp.combine([mk(pp.STATUS_PASS, None), mk(pp.STATUS_FAIL, None)], True)
        self.assertEqual(pp.STATUS_FAIL, row.status)

    def test_the_summary_line_names_the_counts_and_the_worst_cases(self):
        res, _ = self._eval(parts=3, part_ghost_shift=3)
        line = pp.format_summary(pp.combine([res], False))
        self.assertIn("status=REPORT gating=False subkind=-", line)
        self.assertIn("label=pp1 status=REPORT cases=3 pass=0 warn=0 fail=3 error=0", line)
        self.assertIn("controls=ok complete=true", line)
        self.assertIn("worst=[part0--default--00000000(fail:", line)
        rec = pp.detail_record(pp.combine([res], False))
        self.assertEqual(3, rec["sweeps"][0]["counts"]["fail"])


class SpecSurfaceTests(unittest.TestCase):

    def test_sweep_labels(self):
        spec = {"driver": {"steps": [
            {"cmd": "PartParitySweep", "args": {"label": "pp1", "op": "reset"}},
            {"cmd": "PartParitySweep", "args": {"label": "pp1", "op": "run"}},
            {"cmd": "PartParitySweep", "args": {"label": "b"}},
            {"cmd": "PartParitySweep", "args": {"label": "${x.y}"}},
            {"cmd": "PartParitySweep", "args": {"label": ".."}},
            {"cmd": "PartParitySweep", "args": {"label": "a/b"}},
            {"cmd": "CaptureScreenshot", "args": {"label": "c"}},
        ]}}
        self.assertEqual(["pp1", "b"], pp.sweep_labels(spec))
        self.assertEqual([], pp.sweep_labels({}))

    def test_the_block_validator(self):
        steps = [{"cmd": "PartParitySweep", "args": {"label": "pp1"}}]
        v = pp.validate_part_parity_expectations
        self.assertEqual([], v(None, steps))
        self.assertEqual([], v({"gating": False}, steps))
        self.assertEqual([], v({}, steps))
        self.assertTrue(any("must be a bool" in e for e in v({"gating": "yes"}, steps)))
        self.assertTrue(any("not a known key" in e for e in v({"thresholds": 1}, steps)))
        self.assertTrue(any("no PartParitySweep step" in e for e in v({"gating": False}, [])))
        self.assertTrue(any("must be a table" in e for e in v(1, steps)))
        self.assertTrue(pp.gating_armed({"partParity": {"gating": True}}))
        self.assertFalse(pp.gating_armed({"partParity": {"gating": False}}))
        self.assertFalse(pp.gating_armed({}))

    def test_validate_spec_runs_the_block_validator(self):
        reg = load_toml(os.path.join(HERE, "..", "coverage", "registry.toml"))
        spec = load_toml(os.path.join(HERE, "..", "scenarios", "PP-1-part-parity-stock.toml"))
        self.assertEqual((), tuple(hlib.validate_spec(spec, reg).errors))
        spec["expectations"]["partParity"]["gating"] = "true"
        self.assertTrue(any("partParity.gating must be a bool" in e
                            for e in hlib.validate_spec(spec, reg).errors))
        del spec["expectations"]["partParity"]["gating"]
        spec["driver"]["steps"] = [s for s in spec["driver"]["steps"]
                                   if s["cmd"] != "PartParitySweep"]
        self.assertTrue(any("no PartParitySweep step" in e
                            for e in hlib.validate_spec(spec, reg).errors))


class OldSweepPictureTests(unittest.TestCase):
    @staticmethod
    def _case(cid, part, verdict="pass", reasons=()):
        return {"caseId": cid, "part": part, "verdict": verdict, "reasons": list(reasons)}

    def test_only_pictures_of_plainly_green_parts_go(self):
        c = self._case
        sweep = pp.read_sweep_pictures({
            "cases": [c("green.0--a--1", "Green.0"), c("red--a--2", "Red"),
                      c("red--b--3", "Red", "fail"), c("warn--a--4", "Warn", "warn"),
                      c("noted--a--5", "Noted", "pass", ["x"]), c("paged--a--6", "Paged"),
                      c("owner--a--7", "Owner"), c("recomp--a--8", "Recomp"),
                      c("other--a--9", "Other"), c("drift--a--10", "Drift")],
            "gate": {"reds": [{"kind": "drift", "caseId": "drift--a--10"},
                              {"kind": "label", "caseId": None}], "unmeasured": []},
            "pageStates": {"paged--a--6": {}}, "ownerFlagged": {"owner--a--7": ["y"]},
            "recompute": {"cases": ["green.0--a--1"], "mismatches": ["recomp--a--8 maxShapeBlobPx"]}})
        names = ["green.0--a--1.png", "green.0--a--1.fx.PNG", "green.0--a--1.part.json",
                 "unknown--a--0.png", "manifest.json"] + [
                     n + ".png" for n in ("red--a--2", "red--b--3", "warn--a--4", "noted--a--5",
                                          "paged--a--6", "owner--a--7", "recomp--a--8",
                                          "other--a--9", "drift--a--10")]
        control = pp.CONTROL_IDS[0] + ".png"
        self.assertEqual([control], pp.select_green_pictures([control], sweep))
        self.assertEqual(["green.0--a--1.fx.PNG", "green.0--a--1.png"],
                         pp.select_green_pictures(names, sweep, {"Other"}))

    def test_an_invalid_sweep_keeps_its_pictures_but_its_flags_count(self):
        sweep = pp.read_sweep_pictures({"invalidSubkind": "parity-controls", "cases": [
            self._case("a--1", "A"), self._case("b--1", "B", "fail")]})
        self.assertEqual({"B"}, set(sweep.flagged_parts))
        self.assertEqual([], pp.select_green_pictures(["a--1.png"], sweep))

    def test_an_unreadable_document_is_none(self):
        for doc in (None, [], {}, {"cases": [{"caseId": "x"}]}):
            self.assertIsNone(pp.read_sweep_pictures(doc), doc)


class HarvestRetentionArchiveDecisionTests(unittest.TestCase):
    """The pure hlib halves of the harvest leg (design 5.1)."""

    def test_the_harvest_plan(self):
        plan = hlib.plan_part_parity_harvest(["pp1", "pp2"], ["pp2", "other"])
        self.assertEqual([("pp1", "absent"), ("pp2", "move")],
                         [(e.label, e.action) for e in plan])
        self.assertEqual("R_partparity", hlib.partparity_results_dir_name("R"))
        self.assertEqual(pp.SWEEP_ROOT_DIR, hlib.PARTPARITY_INSTANCE_ROOT)

    def test_only_a_cross_volume_rename_falls_back_to_copy(self):
        self.assertTrue(hlib.partparity_move_needs_copy(18))
        self.assertTrue(hlib.partparity_move_needs_copy(None, 17))
        self.assertFalse(hlib.partparity_move_needs_copy(13))     # EACCES
        self.assertFalse(hlib.partparity_move_needs_copy(None, 5))  # ERROR_ACCESS_DENIED
        self.assertFalse(hlib.partparity_move_needs_copy(None, None))

    def test_retention_keeps_the_newest_and_the_current_run(self):
        gib = 1024 ** 3
        entries = [("r%d_partparity" % i, float(i), gib) for i in range(10)]
        entries.append(("r3_shots", 99.0, 1))  # never this pass's to prune
        prune = hlib.select_partparity_dirs_to_prune(entries, protect_name="r0_partparity")
        # Byte budget 8 GiB with the protected 1 GiB: newest 7 kept... but the count
        # budget (6) trips first: r9..r4 kept, r3..r1 pruned, r0 protected.
        self.assertEqual(["r1_partparity", "r2_partparity", "r3_partparity"], prune)
        self.assertNotIn("r3_shots", prune)
        big = [("a_partparity", 2.0, 9 * gib), ("b_partparity", 1.0, 1)]
        # Over the byte budget from the newest on: both go, oldest first.
        self.assertEqual(["b_partparity", "a_partparity"],
                         hlib.select_partparity_dirs_to_prune(big))

    def test_the_archive_takes_the_manifest_and_the_sidecars_only(self):
        rows = hlib.select_partparity_archive_files({
            "pp1": ["manifest.json", "a.part.json", "a.png", "a.thumb.png", "inflight.txt",
                    pp.VERDICTS_FILE, "b.part.json"],
            "../x": ["manifest.json"]})
        self.assertEqual([("pp1", "a.part.json"), ("pp1", "b.part.json"),
                          ("pp1", "manifest.json")], rows)
        plan = hlib.plan_results_archive("RID", ["RID.json"], False, None, rows)
        pp_entries = [e for e in plan.entries if e.dest_name.startswith("partparity/")]
        self.assertEqual(["partparity/pp1/a.part.json", "partparity/pp1/b.part.json",
                          "partparity/pp1/manifest.json"], [e.dest_name for e in pp_entries])
        self.assertEqual(("RID_partparity", "pp1", "manifest.json"), pp_entries[-1].source_rel)
        # The archive's own manifest.json stays the run's; the sweep's goes below.
        self.assertNotIn("manifest.json", [e.dest_name for e in plan.entries])
        # No sweep: the plan is the pre-P3 plan exactly.
        self.assertEqual(hlib.plan_results_archive("RID", ["RID.json"], False, None),
                         hlib.plan_results_archive("RID", ["RID.json"], False, None, ()))


class PartParityVerdictWiringTests(unittest.TestCase):
    """The row's verdict classes through hlib.classify_verdict."""

    def _classify(self, **verifiers):
        return hlib.classify_verdict({}, verifiers, {}, 1, "once")

    def test_the_constants_agree(self):
        self.assertEqual(hlib.PARTPARITY_INVALID_SUBKINDS, pp.INVALID_SUBKINDS)
        self.assertEqual(hlib.PARTPARITY_PARSEK_FAIL_SUBKIND, pp.PARSEK_FAIL_SUBKIND)
        self.assertIn(pp.PARSEK_FAIL_SUBKIND, hlib.PARSEK_FAIL_SUBKINDS)
        self.assertEqual(hlib.PARTPARITY_VERB, pp.SWEEP_VERB)

    def test_each_invalid_subkind_is_terminal_and_not_flake_exempt(self):
        for sub in pp.INVALID_SUBKINDS:
            with self.subTest(subkind=sub):
                v = self._classify(part_parity_invalid=True, part_parity_subkind=sub,
                                   part_parity_reason="x")
                self.assertEqual((hlib.VERDICT_INVALID, sub), (v.verdict, v.subkind))
                self.assertFalse(hlib.should_retry(v, 1, "once"))
                self.assertNotIn(sub, hlib.RETRYABLE_INVALID_SUBKINDS)
                self.assertNotIn(sub, hlib.FLAKE_EXEMPT_INVALID_SUBKINDS)

    def test_the_invalid_outranks_the_contract_verifiers_but_not_the_driver(self):
        v = self._classify(part_parity_invalid=True, part_parity_subkind="parity-controls",
                           log_validate_failed=True, expectation_mismatch=True)
        self.assertEqual("parity-controls", v.subkind)
        v = hlib.classify_verdict({"valid": False, "stage_subkind": "seam-timeout"},
                                  {"part_parity_invalid": True,
                                   "part_parity_subkind": "parity-controls"}, {}, 1, "none")
        self.assertEqual("seam-timeout", v.subkind)

    def test_an_armed_failing_part_is_parsek_fail_part_parity(self):
        v = self._classify(part_parity_mismatch=True)
        self.assertEqual((hlib.VERDICT_PARSEK_FAIL, "part-parity"), (v.verdict, v.subkind))
        v = self._classify(part_parity_mismatch=True, ghost_lifecycle_mismatch=True)
        self.assertEqual("ghost-lifecycle", v.subkind)
        self.assertEqual(hlib.VERDICT_PASS, self._classify(part_parity_mismatch=False).verdict)


def _strip_cs_comments(text):
    return "\n".join(re.sub(r"//.*$", "", line) for line in text.splitlines())


class PartParitySourceSyncTests(unittest.TestCase):
    """Reads OUTSIDE harness/: the C# key tables, schema ids, statuses, control ids,
    file names and the measuring constants the reader and the recompute depend on
    (Source/Parsek/TestCommands/PartParityJson.cs, TestCommandPartParitySweep.cs,
    PartParityMetrics.cs, PartParityHostIntegrity.cs, PartParityStateRules.cs, and
    PartParityCaseCapture.cs only to see that it reads its atlas rows from
    PartParityJson.AtlasRowsFor; comment-stripped), so a renamed C# key or a changed
    definition reds here rather than as a flight's INVALID(parity-instrument)."""

    @staticmethod
    def _source(name):
        path = os.path.join(CS_DIR, name)
        if not os.path.isfile(path):
            raise AssertionError("the C# part parity source moved; this mirror is vacuous: %s" % path)
        with open(path, encoding="utf-8-sig") as fh:
            return _strip_cs_comments(fh.read())

    @staticmethod
    def _string_array(text, name):
        m = re.search(r"\b%s\s*=\s*\{(.*?)\};" % re.escape(name), text, flags=re.S)
        if m is None:
            raise AssertionError("array %s not found" % name)
        return re.findall(r'"([^"]*)"', m.group(1))

    @staticmethod
    def _const(text, name):
        m = re.search(r"internal const \w+ %s = ([^;]+);" % re.escape(name), text)
        if m is None:
            raise AssertionError("const %s not found" % name)
        return m.group(1).strip().strip('"')

    def test_the_json_key_tables(self):
        text = self._source("PartParityJson.cs")
        for cs, mirror in (("CaseKeys", pp.CASE_KEYS), ("SkinKeys", pp.SKIN_KEYS),
                           ("AtlasKeys", pp.ATLAS_KEYS), ("ViewKeys", pp.VIEW_KEYS),
                           ("StructureKeys", pp.STRUCTURE_KEYS),
                           ("RendererRefKeys", pp.RENDERER_REF_KEYS),
                           ("RenderedDiffKeys", pp.RENDERED_DIFF_KEYS),
                           ("TransformDiffKeys", pp.TRANSFORM_DIFF_KEYS),
                           ("SetupKeys", pp.SETUP_KEYS), ("ManifestKeys", pp.MANIFEST_KEYS),
                           ("ControlKeys", pp.CONTROL_KEYS),
                           ("CaseSummaryKeys", pp.CASE_SUMMARY_KEYS),
                           ("ProgressKeys", pp.PROGRESS_KEYS),
                           ("StartKeys", pp.START_KEYS), ("StowedRefKeys", pp.STOWED_REF_KEYS),
                           ("StateProofKeys", pp.STATE_PROOF_KEYS),
                           ("EndpointKeys", pp.ENDPOINT_KEYS),
                           ("StateEventKeys", pp.STATE_EVENT_KEYS),
                           ("StartFirstFrameKeys", pp.START_FIRST_FRAME_KEYS),
                           ("SunTrackerKeys", pp.SUN_TRACKER_KEYS),
                           ("CanopyKeys", pp.CANOPY_KEYS),
                           ("ContextNodeKeys", pp.CONTEXT_NODE_KEYS)):
            with self.subTest(table=cs):
                self.assertEqual(list(mirror), self._string_array(text, cs))
        self.assertEqual(pp.MANIFEST_SCHEMA, self._const(text, "ManifestSchemaId"))
        self.assertEqual(pp.CASE_SCHEMA, self._const(text, "CaseSchemaId"))

    def test_the_sweep_contract(self):
        text = self._source("TestCommandPartParitySweep.cs")
        self.assertEqual(pp.SWEEP_VERB, self._const(text, "VerbName"))
        self.assertEqual(pp.SWEEP_ROOT_DIR, self._const(text, "RootDirName"))
        self.assertEqual(pp.MANIFEST_FILE, self._const(text, "ManifestFileName"))
        self.assertEqual(pp.INFLIGHT_FILE, self._const(text, "InflightFileName"))
        self.assertEqual(pp.ISOLATE_FILE, self._const(text, "IsolateFileName"))
        self.assertEqual(pp.SIDECAR_SUFFIX, self._const(text, "SidecarSuffix"))
        self.assertEqual(pp.ATLAS_SUFFIX, self._const(text, "AtlasSuffix"))
        self.assertEqual(pp.THUMB_SUFFIX, self._const(text, "ThumbSuffix"))
        consts = self._string_consts(text)
        self.assertEqual(list(pp.SETUP_STATUSES), self._ident_array(text, "SetupStatuses", consts))
        self.assertEqual((pp.SETUP_ACTION_FAILED, pp.SETUP_STATE_TIMEOUT),
                         (consts["SetupActionFailed"], consts["SetupStateTimeout"]))
        controls = [self._const(text, n) for n in (
            "ControlEmpty", "ControlGhostAbsent", "ControlRealVsReal", "ControlGhostScale90",
            "ControlGhostRot90", "ControlGhostFlip", "ControlGhostMissingMesh",
            "ControlWrongSkin")]
        self.assertEqual(list(pp.CONTROL_IDS), controls)
        m = re.search(r"ControlIds\s*=\s*\{(.*?)\};", text, flags=re.S)
        self.assertEqual(["ControlEmpty", "ControlGhostAbsent", "ControlRealVsReal",
                          "ControlGhostScale90", "ControlGhostRot90", "ControlGhostFlip",
                          "ControlGhostMissingMesh", "ControlWrongSkin"],
                         re.findall(r"\b(Control\w+)\b", m.group(1)))
        self.assertEqual((pp.CONTROLS_OK, pp.CONTROLS_BAD, pp.CONTROLS_PENDING, pp.CONTROLS_OFF),
                         tuple(self._const(text, n) for n in (
                             "ControlsOk", "ControlsBad", "ControlsPending", "ControlsOff")))
        # IsSetupFault: anything but ok and still-animating.
        body = text[text.index("internal static bool IsSetupFault("):]
        body = body[:body.index(";") + 1]
        self.assertIn("SetupOk", body)
        self.assertIn("SetupStillAnimating", body)

    def test_the_host_integrity_contract(self):
        text = self._source("PartParityHostIntegrity.cs")
        self.assertEqual(pp.HOST_BASELINE_FILE, self._const(text, "BaselineFileName"))
        self.assertEqual(pp.HOST_DAMAGE_FILE, self._const(text, "DamageFileName"))
        reasons = {n: self._const(text, n) for n in ("DamageGone", "DamageParts", "DamageSituation")}
        m = re.search(r"DamageReasons\s*=\s*\{(.*?)\};", text, flags=re.S)
        self.assertEqual(list(pp.HOST_DAMAGE_REASONS),
                         [reasons[n] for n in re.findall(r"\b(Damage\w+)\b", m.group(1))])
        # The payload's two host keys, last and in this order.
        sweep = self._source("TestCommandPartParitySweep.cs")
        keys = re.findall(r'new KeyValuePair<string, string>\("(\w+)"', sweep)
        self.assertEqual(["hostDamaged", "hostDamage"], keys[-2:])

    def test_the_measuring_definitions(self):
        text = self._source("PartParityMetrics.cs")
        self.assertEqual(str(pp.COVERAGE_ALPHA_BYTE), self._const(text, "CoverageAlphaByte"))
        self.assertEqual("1", self._const(text, "TolerancePx"))
        self.assertEqual("4", self._const(text, "BlobConnectivity"))
        # The definitions the recompute transcribes, by their code shape.
        self.assertIn("mask[p] = rgba[p * 4 + 3] >= CoverageAlphaByte;", text)
        self.assertIn("if (!AnyInNeighbourhood(ghost, width, height, p))", text)
        self.assertIn("if (!AnyInNeighbourhood(real, width, height, p))", text)
        self.assertIn("m.Iou = m.OrPx > 0 ? (double)m.AndPx / m.OrPx : 1.0;", text)
        self.assertIn("sx += p % width + 0.5;", text)
        flood = text[text.index("internal static int LargestBlob("):text.index("internal static int LargestThickBlob(")]
        self.assertEqual(4, flood.count("Push(mask, seen, stack, ref top,"))
        # The colour blob leaves out lines up to 2 px thick (todo PARTPARITY-EDGE-LINE-COLOUR).
        self.assertIn("m.ColorBlobPx = LargestThickBlob(over, width, height);", text)

    @staticmethod
    def _string_consts(text):
        return dict(re.findall(r'internal const string (\w+) = "([^"\\]*)";', text))

    @staticmethod
    def _ident_array(text, name, consts):
        """The members of one C# array initializer of const identifiers, resolved."""
        m = re.search(r"\b%s\s*=\s*\{(.*?)\};" % re.escape(name), text, flags=re.S)
        if m is None:
            raise AssertionError("array %s not found" % name)
        return [consts[n] for n in re.findall(r"\b([A-Za-z_]\w*)\b", m.group(1))
                if n != "TestCommandPartParitySweep"]

    def test_the_atlas_rows_live_in_the_pure_writer(self):
        # The row tables are PartParityJson's (AtlasRowsFor); the live capture reads its rows
        # there, so it holds no literal of its own (design D.2).
        text = self._source("PartParityJson.cs")
        self.assertEqual(list(pp.ATLAS_ROWS), self._string_array(text, "StowedAtlasRows"))
        self.assertEqual(list(pp.ATLAS_ROWS_STATE), self._string_array(text, "StateAtlasRows"))
        self.assertIn("isStateCase ? StateAtlasRows : StowedAtlasRows", text)
        self.assertEqual(list(pp.ATLAS_ROWS_STATE_RELOADED),
                         self._string_array(text, "ReloadedStateAtlasRows"))
        self.assertIn("isStateCase && startReloaded ? (string[])ReloadedStateAtlasRows", text)
        self.assertEqual(pp.FLAG_START_RELOADED_PREFIX, self._string_consts(
            self._source("PartParityRampHold.cs"))["FlagReloadedPrefix"])
        capture = self._source("PartParityCaseCapture.cs")
        self.assertIn("PartParityJson.AtlasRowsFor(", capture)
        self.assertNotIn('"ghost-start"', capture)

    def test_the_control_sets_and_the_state_settings(self):
        text = self._source("TestCommandPartParitySweep.cs")
        consts = self._string_consts(text)
        self.assertEqual(list(pp.CONTROL_IDS), self._ident_array(text, "ControlIds", consts))
        self.assertEqual(list(pp.CONTROL_IDS_ORBIT_STATE),
                         self._ident_array(text, "OrbitStateControlIds", consts))
        self.assertEqual(list(pp.CONTROL_IDS_AIR), self._ident_array(text, "AirControlIds", consts))
        self.assertEqual(list(pp.ALL_CONTROL_IDS), self._ident_array(text, "AllControlIds", consts))
        self.assertEqual((pp.CONTROL_STATE_EVENTS_DROPPED, pp.CONTROL_STATE_EVENTS_DROPPED_AIR),
                         (consts["ControlStateEventsDropped"], consts["ControlStateEventsDroppedAir"]))
        self.assertEqual((pp.ARG_NONE, pp.STATES_ALL),
                         (consts["ArgNoneToken"], consts["StatesAllToken"]))
        self.assertEqual((pp.SETTING_STATES, pp.SETTING_CONTEXTS, pp.SETTING_CONTROL_SET),
                         (consts["SettingStates"], consts["SettingContexts"],
                          consts["SettingControlSet"]))
        # ControlSetFor's three branches, by their code shape: no state run -> ControlIds,
        # an air run -> AirControlIds, else OrbitStateControlIds. control_set mirrors them.
        body = text[text.index("internal static string[] ControlSetFor("):]
        body = body[:body.index("private static bool IsIdChar(")]
        self.assertIn("if (!IsStateRun(args)) return (string[])ControlIds.Clone();", body)
        self.assertIn("IsAirRun(args) ? AirControlIds : OrbitStateControlIds", body)
        self.assertIn("args != null && (args.States != null || args.Contexts != null)", text)
        self.assertEqual(pp.CONTROL_IDS, pp.control_set({}))
        self.assertEqual(pp.CONTROL_IDS_AIR, pp.control_set({"contexts": "air"}))
        self.assertEqual(pp.CONTROL_IDS_ORBIT_STATE, pp.control_set({"states": "all"}))

    def test_the_state_rules_contract(self):
        text = self._source("PartParityStateRules.cs")
        consts = self._string_consts(text)
        self.assertEqual(list(pp.FAMILIES), self._ident_array(text, "Families", consts))
        self.assertEqual(list(pp.KNOWN_STATES), self._ident_array(text, "KnownStates", consts))
        self.assertEqual(list(pp.KNOWN_CONTEXTS), self._ident_array(text, "KnownContexts", consts))
        self.assertEqual(list(pp.ORBIT_CONTEXTS), self._ident_array(text, "OrbitContexts", consts))
        self.assertEqual(list(pp.FAIRING_CONTEXTS), self._ident_array(text, "FairingContexts", consts))
        self.assertEqual((pp.CONTEXT_FGV, pp.CONTEXT_FGV_PREFIX),
                         (consts["ContextFgv"], consts["ContextFgvPrefix"]))
        self.assertTrue(all(pp.context_class(c) == pp.CONTEXT_FGV for c in pp.FAIRING_CONTEXTS))
        self.assertEqual(list(pp.STATE_EXCLUSION_REASONS),
                         self._ident_array(text, "ExclusionReasons", consts))
        self.assertEqual(list(pp.ACTION_RESULTS), self._ident_array(text, "ActionResults", consts))
        self.assertEqual(list(pp.GHOST_OUTCOMES), self._ident_array(text, "GhostOutcomes", consts))
        sweep = self._string_consts(self._source("TestCommandPartParitySweep.cs"))
        self.assertEqual(list(pp.PRESS_GATE_STATUSES),
                         self._ident_array(text, "PressGateStatuses", sweep))
        self.assertEqual(pp.STATE_TIEBREAK_PREFIX, consts["ModuleTiebreakPrefix"])
        self.assertEqual(pp.STATE_STOWED, consts["StateStowed"])
        self.assertEqual(pp.CONTEXT_AIR, consts["ContextAir"])
        self.assertEqual((pp.ROUTE_EVENT, pp.ROUTE_START), (consts["RouteEvent"], consts["RouteStart"]))
        for name, mirror in (
                ("FlagStateNotModelledPrefix", pp.FLAG_STATE_NOT_MODELLED_PREFIX),
                ("FlagStateNotRecorded", pp.FLAG_STATE_NOT_RECORDED),
                ("FlagStartPoseNotFirstFrame", pp.FLAG_START_POSE_NOT_FIRST_FRAME),
                ("FlagStateInvisible", pp.FLAG_STATE_INVISIBLE),
                ("FlagSunTrackerFirstFramePrefix", pp.FLAG_SUN_TRACKER_FIRST_FRAME_PREFIX),
                ("TagStillTracking", pp.TAG_STILL_TRACKING),
                ("TagCanopyWobblePrefix", pp.TAG_CANOPY_WOBBLE_PREFIX),
                ("TagContextHiddenPrefix", pp.TAG_CONTEXT_HIDDEN_PREFIX),
                ("TagJettisonDebrisHiddenPrefix", pp.TAG_JETTISON_DEBRIS_HIDDEN_PREFIX)):
            with self.subTest(const=name):
                self.assertEqual(mirror, consts[name])
        host = self._string_consts(self._source("PartParityHostIntegrity.cs"))
        self.assertEqual(pp.HOST_MODE_AIR, host["ModeAir"])

    # ----- P8 F1: the FX contract (design Appendix E) -----

    def _fx_consts(self):
        """The string consts of PartParityFxRules.cs, a ``= PartParityStateRules.X`` alias
        resolved through that file, plus the sweep's and the state rules' own (by name)."""
        fx_text = self._source("PartParityFxRules.cs")
        rules = self._string_consts(self._source("PartParityStateRules.cs"))
        sweep = self._string_consts(self._source("TestCommandPartParitySweep.cs"))
        consts = self._string_consts(fx_text)
        # The partial PartParityFxRules.Burst.cs (P9) holds the burst and dust words FamilyForArg maps.
        consts.update(self._string_consts(self._source("PartParityFxRules.Burst.cs")))
        for name, ref in re.findall(
                r"internal const string (\w+) = PartParityStateRules\.(\w+);", fx_text):
            consts[name] = rules[ref]
        return fx_text, consts, rules, sweep

    @staticmethod
    def _qualified_array(text, name, own, others):
        """The members of one array initializer of const identifiers, each either the file's
        own (``X``) or another type's (``Type.X``, looked up in ``others[Type]``)."""
        m = re.search(r"\b%s\s*=\s*\{(.*?)\};" % re.escape(name), text, flags=re.S)
        if m is None:
            raise AssertionError("array %s not found" % name)
        out = []
        for owner, ident in re.findall(r"(?:\b(\w+)\.)?\b([A-Za-z_]\w*)\b", m.group(1)):
            if owner:
                out.append(others[owner][ident])
            elif ident not in others:
                out.append(own[ident])
        return out

    @staticmethod
    def _num_const(text, name):
        m = re.search(r"internal const (?:int|double) %s = ([0-9.]+);" % re.escape(name), text)
        if m is None:
            raise AssertionError("numeric const %s not found" % name)
        return float(m.group(1))

    # ----- the P7 motion contract (Appendix H, M1) -----

    @staticmethod
    def _motion_num(text, name):
        m = re.search(r"internal const (?:int|double) %s = ([0-9.eE+-]+);" % re.escape(name), text)
        if m is None:
            raise AssertionError("numeric const %s not found" % name)
        return float(m.group(1))

    def _motion_consts(self):
        text = self._source("PartParityMotionRules.cs")
        rules = self._string_consts(self._source("PartParityStateRules.cs"))
        sweep = self._string_consts(self._source("TestCommandPartParitySweep.cs"))
        plan = self._string_consts(self._source("PartParitySweepPlan.cs"))
        consts = self._string_consts(text)
        for owner, table in (("PartParityStateRules", rules), ("TestCommandPartParitySweep", sweep),
                             ("PartParitySweepPlan", plan)):
            for name, ref in re.findall(r"internal const string (\w+) = %s\.(\w+);" % owner, text):
                consts[name] = table[ref]
        return text, consts, {"PartParityStateRules": rules, "TestCommandPartParitySweep": sweep}

    def test_the_motion_rules_tables(self):
        text, consts, others = self._motion_consts()
        for cs, mirror in (("Families", pp.MOTION_FAMILIES), ("ArgWords", pp.MOTION_ARG_WORDS),
                           ("ArgKnownWords", pp.MOTION_ARG_KNOWN_WORDS), ("Kinds", pp.MOTION_KINDS),
                           ("States", pp.MOTION_STATES), ("OrbitContexts", pp.MOTION_ORBIT_CONTEXTS),
                           ("ServoModules", pp.MOTION_SERVO_MODULES),
                           ("ExclusionReasons", pp.MOTION_EXCLUSION_REASONS),
                           ("Channels", pp.MOTION_CHANNELS), ("DefaultViews", pp.MOTION_DEFAULT_VIEWS)):
            with self.subTest(table=cs):
                self.assertEqual(list(mirror), self._qualified_array(text, cs, consts, others))
        self.assertEqual(list(pp.MOTION_CROSSING_KEYS), self._string_array(text, "CrossingKeys"))
        m = re.search(r"CrossingLevels\s*=\s*\{(.*?)\};", text, flags=re.S)
        self.assertEqual(list(pp.MOTION_CROSSING_LEVELS), [float(x) for x in re.findall(r"[0-9.]+", m.group(1))])
        for name, mirror in (("ArgLight", pp.MOTION_ARG_LIGHT), ("ArgAllToken", pp.MOTION_ARG_ALL),
                             ("KindServo", pp.MOTION_KIND_SERVO), ("StatePrefix", pp.MOTION_STATE_PREFIX),
                             ("ContextRadial", pp.CONTEXT_RADIAL),
                             ("RadialFillerPart", pp.MOTION_RADIAL_FILLER_PART),
                             ("ModuleServoRotor", pp.MOTION_ROTOR_MODULE),
                             ("FlagMotionSnap", pp.FLAG_MOTION_SNAP), ("FlagMotionStepped", pp.FLAG_MOTION_STEPPED),
                             ("FlagMotionNotModelled", pp.FLAG_MOTION_NOT_MODELLED),
                             ("FlagWindowCapped", pp.FLAG_MOTION_WINDOW_CAPPED),
                             ("FlagClippedAtBorder", pp.FLAG_MOTION_CLIPPED_AT_BORDER),
                             ("FlagFrameJitterPrefix", pp.FLAG_FRAME_JITTER_PREFIX),
                             ("FlagNoMatch", pp.FLAG_MOTION_NO_MATCH),
                             ("FlagScoutRenderDisagree", pp.FLAG_SCOUT_RENDER_DISAGREE),
                             ("FlagTravelDiffers", pp.FLAG_TRAVEL_DIFFERS),
                             ("FlagProgressDisagree", pp.FLAG_PROGRESS_DISAGREE),
                             ("ControlPart", pp.MOTION_CONTROL_PART), ("ControlSlowPart", pp.MOTION_CONTROL_SLOW_PART),
                             ("ControlAirPart", pp.MOTION_CONTROL_AIR_PART),
                             ("MotionCountsLiteral", pp.MOTION_COUNTS_LITERAL)):
            with self.subTest(const=name):
                self.assertEqual(mirror, consts[name])

    def test_the_motion_constants(self):
        text = self._source("PartParityMotionRules.cs")
        for name, mirror in (
                ("MinPredictedSeconds", pp.MOTION_MIN_PREDICTED_S), ("MaxPredictedSeconds", pp.MOTION_MAX_PREDICTED_S),
                ("DefaultFramesPerMotion", pp.MOTION_DEFAULT_FRAMES),
                ("MinFramesPerMotion", pp.MOTION_MIN_FRAMES_PER_MOTION),
                ("MaxFramesPerMotion", pp.MOTION_MAX_FRAMES_PER_MOTION),
                ("DoublingBlockMotions", pp.MOTION_DOUBLING_BLOCK_MOTIONS),
                ("WindowPadSeconds", pp.MOTION_WINDOW_PAD_S), ("WindowCapSeconds", pp.MOTION_WINDOW_CAP_S),
                ("ServoStopHoldSeconds", pp.MOTION_SERVO_STOP_HOLD_S), ("ScoutStepSeconds", pp.MOTION_SCOUT_STEP_S),
                ("ScoutMergeEpsilonSeconds", pp.MOTION_SCOUT_MERGE_EPSILON_S),
                ("FramingGrowFraction", pp.MOTION_FRAMING_GROW_FRACTION), ("MotionTilePx", pp.MOTION_TILE_PX),
                ("ServoSweepDeg", pp.MOTION_SERVO_SWEEP_DEG), ("PistonSweepFraction", pp.MOTION_PISTON_SWEEP_FRACTION),
                ("TransformStillDeg", pp.MOTION_TRANSFORM_STILL_DEG), ("TransformStillM", pp.MOTION_TRANSFORM_STILL_M),
                ("TransformStillScale", pp.MOTION_TRANSFORM_STILL_SCALE),
                ("ShapeBandLow", pp.MOTION_SHAPE_BAND_LOW), ("ShapeBandHigh", pp.MOTION_SHAPE_BAND_HIGH),
                ("MatchJumpMax", pp.MOTION_MATCH_JUMP_MAX), ("ScoutRenderTolerance", pp.MOTION_SCOUT_RENDER_TOLERANCE),
                ("SnapLow", pp.MOTION_SNAP_LOW), ("SnapHigh", pp.MOTION_SNAP_HIGH),
                ("SnapRealMinFrames", pp.MOTION_SNAP_REAL_MIN_FRAMES), ("StepRealRise", pp.MOTION_STEP_REAL_RISE),
                ("StepStillEpsilon", pp.MOTION_STEP_STILL_EPSILON), ("StepMinHolds", pp.MOTION_STEP_MIN_HOLDS),
                ("StepHoldLow", pp.MOTION_STEP_HOLD_LOW), ("StepHoldHigh", pp.MOTION_STEP_HOLD_HIGH),
                ("NotModelledReal", pp.MOTION_NOT_MODELLED_REAL), ("NotModelledGhost", pp.MOTION_NOT_MODELLED_GHOST),
                ("LagFailMinSeconds", pp.MOTION_LAG_FAIL_MIN_S), ("LagFailRealFraction", pp.MOTION_LAG_FAIL_REAL_FRACTION),
                ("DurationRatioFailMin", pp.MOTION_DURATION_RATIO_FAIL_MIN),
                ("DurationRatioFailMax", pp.MOTION_DURATION_RATIO_FAIL_MAX),
                ("CurveShapeFail", pp.MOTION_CURVE_SHAPE_FAIL),
                ("ServoAngleFailMinDeg", pp.MOTION_SERVO_ANGLE_FAIL_MIN_DEG),
                ("ServoAngleFailSweepFraction", pp.MOTION_SERVO_ANGLE_FAIL_SWEEP_FRACTION),
                ("DurationRatioWarnMin", pp.MOTION_DURATION_RATIO_WARN_MIN),
                ("DurationRatioWarnMax", pp.MOTION_DURATION_RATIO_WARN_MAX),
                ("WarnFraction", pp.MOTION_WARN_FRACTION), ("MinFrames", pp.MOTION_MIN_FRAMES),
                ("RealReachedProgress", pp.MOTION_REAL_REACHED_PROGRESS),
                ("TravelDiffersMin", pp.MOTION_TRAVEL_DIFFERS_MIN), ("TravelDiffersMax", pp.MOTION_TRAVEL_DIFFERS_MAX),
                ("ProgressDisagreeFrames", pp.MOTION_PROGRESS_DISAGREE_FRAMES),
                ("LateShiftSeconds", pp.MOTION_LATE_SHIFT_S), ("SlowClipFactor", pp.MOTION_SLOW_CLIP_FACTOR),
                ("RealVsRealLagMotionFraction", pp.MOTION_REAL_VS_REAL_LAG_MOTION_FRACTION),
                ("RealVsRealDurationTolerance", pp.MOTION_REAL_VS_REAL_DURATION_TOLERANCE),
                ("RealVsRealCurveShapeMax", pp.MOTION_REAL_VS_REAL_CURVE_SHAPE_MAX),
                ("SlowRatioMin", pp.MOTION_SLOW_RATIO_MIN), ("SlowRatioMax", pp.MOTION_SLOW_RATIO_MAX),
                ("LateLagMin", pp.MOTION_LATE_LAG_MIN), ("LateLagMax", pp.MOTION_LATE_LAG_MAX),
                ("LateDurationTolerance", pp.MOTION_LATE_DURATION_TOLERANCE)):
            with self.subTest(const=name):
                self.assertEqual(float(mirror), self._motion_num(text, name))
        # The two surface constants are the airbrake rule (D.3), by reference.
        self.assertIn("internal const double SurfaceStillDeg = PartParityStateRules.AirbrakeStillDeg;", text)
        self.assertIn("internal const double SurfaceStillWindowSeconds = PartParityStateRules.AirbrakeWindowSeconds;", text)

    def test_the_motion_math_is_the_csharp_shape(self):
        # The definitions motion_timing transcribes, by their code shape.
        text = self._source("PartParityMotionRules.cs")
        self.assertIn("int m = k <= block ? 0 : (k - 1) / block;", text)
        self.assertIn("return blockStart + (k - m * block) * s * Math.Pow(2.0, m);", text)
        self.assertIn("return s[k - 1] + (level - p[k - 1]) * (s[k] - s[k - 1]) / (p[k] - p[k - 1]);", text)
        self.assertIn("if (!(realP[k] > ShapeBandLow && realP[k] < ShapeBandHigh)) continue;", text)
        self.assertIn("t.LagS = Diff(t.GhostCrossings[2], t.RealCrossings[2]);", text)
        self.assertIn("t.DurationRatio = Ratio(Diff(t.GhostCrossings[3], t.GhostCrossings[1]), "
                      "Diff(t.RealCrossings[3], t.RealCrossings[1]));", text)
        timing = text[text.index("internal static PartParityMotionTiming Timing("):]
        timing = timing[:timing.index("private static double Max(")]
        # The flags in their order: travel-differs, then not-modelled, snap, stepped.
        order = [timing.index(f) for f in ("FlagTravelDiffers", "FlagMotionNotModelled", "FlagMotionSnap",
                                           "FlagMotionStepped")]
        self.assertEqual(sorted(order), order)
        self.assertIn("Snapped(s.RealProgress, s.GhostSameProgress)", timing)
        self.assertIn("NotModelled(s.RealProgress, s.ScoutProgress)", timing)

    def test_the_motion_key_tables(self):
        text = self._source("PartParityJson.cs")
        for cs, mirror in (("MotionKeys", pp.MOTION_KEYS), ("MotionWindowKeys", pp.MOTION_WINDOW_KEYS),
                           ("MotionScoutKeys", pp.MOTION_SCOUT_KEYS), ("MotionFrameKeys", pp.MOTION_FRAME_KEYS),
                           ("MotionFrameViewKeys", pp.MOTION_FRAME_VIEW_KEYS),
                           ("MotionTransformKeys", pp.MOTION_TRANSFORM_KEYS),
                           ("MotionTimingKeys", pp.MOTION_TIMING_KEYS),
                           ("MotionCrossingKeys", pp.MOTION_CROSSING_KEYS),
                           ("MotionAtlasKeys", pp.MOTION_ATLAS_KEYS)):
            with self.subTest(table=cs):
                self.assertEqual(list(mirror), self._string_array(text, cs))
        consts = self._string_consts(text)
        self.assertEqual((pp.MOTION_ROW_REAL, pp.MOTION_ROW_GHOST, pp.MOTION_ROW_GHOST_MATCHED),
                         (consts["MotionRowReal"], consts["MotionRowGhost"], consts["MotionRowGhostMatched"]))
        rows = text[text.index("internal static string[] MotionAtlasRows("):]
        rows = rows[:rows.index("return rows.ToArray();")]
        self.assertLess(rows.index("MotionRowReal + "), rows.index("MotionRowGhost + "))
        self.assertIn("if (matched) rows.Add(MotionRowGhostMatched + \":\" + v);", rows)

    def test_the_motion_sweep_contract(self):
        text = self._source("TestCommandPartParitySweep.cs")
        consts = self._string_consts(text)
        self.assertEqual(list(pp.CONTROL_IDS_MOTION_ORBIT), self._ident_array(text, "MotionOrbitControlIds", consts))
        self.assertEqual(list(pp.CONTROL_IDS_MOTION_AIR), self._ident_array(text, "MotionAirControlIds", consts))
        self.assertEqual((pp.SETTING_MOTION, pp.SETTING_FRAMES), (consts["SettingMotion"], consts["SettingFrames"]))
        self.assertEqual(pp.MOTION_ATLAS_SUFFIX, consts["MotionAtlasSuffix"])
        # ControlSetFor reads the motion run FIRST, and IsMotionRun is `motion` not none.
        body = text[text.index("internal static string[] ControlSetFor("):]
        body = body[:body.index("private static bool IsIdChar(")]
        self.assertLess(body.index("IsMotionRun(args)"), body.index("IsFxRun(args)"))
        self.assertIn("IsAirRun(args) ? MotionAirControlIds : MotionOrbitControlIds", body)
        self.assertIn("internal static bool IsMotionRun(PartParitySweepArgs args) => args?.Motion != null;", text)
        settings = text[text.index("internal static List<KeyValuePair<string, string>> StateSettings("):]
        settings = settings[:settings.index("internal static string[] ControlSetFor(")]
        self.assertLess(settings.index("SettingFx"), settings.index("SettingMotion"))
        self.assertLess(settings.index("SettingMotion"), settings.index("SettingFrames"))
        self.assertIn("if (IsMotionRun(args))", settings)
        plan = text[text.index("internal static List<PartParityPlannedCase> PlanCases("):]
        plan = plan[:plan.index("private static bool SourceSelected(")]
        self.assertLess(plan.index("IsMotionRun(args)"), plan.index("IsFxRun(args)"))
        self.assertEqual(pp.CONTROL_IDS_MOTION_ORBIT, pp.control_set({"motion": "all"}))
        self.assertEqual(pp.CONTROL_IDS_MOTION_AIR, pp.control_set({"motion": "all", "contexts": "air"}))

    def test_the_fx_rules_tables(self):
        text, consts, rules, sweep = self._fx_consts()
        others = {"PartParityStateRules": rules, "TestCommandPartParitySweep": sweep}
        for cs, mirror in (("Families", pp.FX_FAMILIES),
                           ("StochasticFamilies", pp.FX_STOCHASTIC_FAMILIES),
                           ("ArgWords", pp.FX_ARG_WORDS),
                           ("ArgKnownWords", pp.FX_ARG_KNOWN_WORDS), ("States", pp.FX_STATES),
                           ("OrbitContexts", pp.FX_ORBIT_CONTEXTS),
                           ("ExclusionReasons", pp.FX_EXCLUSION_REASONS),
                           ("Views", pp.FX_VIEWS), ("RendererLayers", pp.FX_RENDERER_LAYERS),
                           ("FxLayers", pp.FX_LAYERS), ("Sides", pp.FX_SIDES),
                           ("Measures", pp.FX_MEASURES),
                           ("RcsReportOnlyMeasures", pp.FX_RCS_REPORT_ONLY_MEASURES)):
            with self.subTest(table=cs):
                self.assertEqual(list(mirror), self._qualified_array(text, cs, consts, others))
        for name, mirror in (("ArgAllToken", pp.FX_ARG_ALL), ("ContextPlate", pp.CONTEXT_PLATE),
                             ("ReferenceWaterfall", pp.REFERENCE_WATERFALL),
                             ("PlateauSignalParticles", pp.PLATEAU_SIGNAL_PARTICLES),
                             ("PlateauSignalCoverage", pp.PLATEAU_SIGNAL_COVERAGE),
                             ("ReasonFxMissing", pp.FX_REASON_FX_MISSING),
                             ("ReasonFxExtra", pp.FX_REASON_FX_EXTRA),
                             ("ReasonSmokeMissing", pp.FX_REASON_SMOKE_MISSING),
                             ("ReasonSmokeExtra", pp.FX_REASON_SMOKE_EXTRA),
                             ("TagFxNotPlateauedPrefix", pp.TAG_FX_NOT_PLATEAUED_PREFIX),
                             ("CapFxUnsettled", pp.CAP_FX_UNSETTLED),
                             ("FlagFxFramingClamped", pp.FLAG_FX_FRAMING_CLAMPED),
                             ("FlagRcsKnownDifferencePrefix", pp.FLAG_RCS_KNOWN_DIFFERENCE_PREFIX)):
            with self.subTest(const=name):
                self.assertEqual(mirror, consts[name])
        # The one view a plate case photographs (the gate owes it and no other).
        plate = self._source("PartParityFxDriver.Plate.cs")
        self.assertIn('internal const string ViewPlate = "%s";' % pp.PLATE_VIEW, plate)
        # FamilyForArg's switch, case by case: plate selects the lamps.
        body = text[text.index("internal static string FamilyForArg("):]
        body = body[:body.index("default: return null;")]
        pairs = re.findall(r"case (\w+): return (\w+);", body)
        # Every word an fx= csv may name maps (the P8 words with plume-main, then the P9 words, design G.7).
        self.assertEqual(len(pp.FX_KNOWN_ARG_WORDS), len(pairs))
        self.assertEqual(pp.FX_MAIN_STATES, (consts["StateMainFull"], consts["StateMainLow"]))
        self.assertEqual({"main-full": self._num_const(text, "BurnFullThrottle"),
                          "main-low": self._num_const(text, "BurnLowThrottle")}, pp.FX_MAIN_THROTTLES)
        self.assertIn("PlumeOption(m, StateMainFull, BurnFullThrottle, ", text)
        self.assertIn("PlumeOption(m, StateMainLow, BurnLowThrottle, ", text)
        for arg, family in pairs:
            with self.subTest(arg=arg):
                self.assertEqual(consts[family], pp.fx_family_for_arg(consts[arg]))
        self.assertIsNone(pp.fx_family_for_arg("light"))

    def test_the_fx_measure_constants(self):
        text = self._source("PartParityFxRules.cs")
        for name, mirror in (("Samples", pp.FX_SAMPLES), ("MaxSamples", pp.FX_MAX_SAMPLES),
                             ("CoreFraction", pp.FX_CORE_FRACTION),
                             ("AlphaCovered", pp.FX_ALPHA_COVERED),
                             ("DustAlphaCovered", pp.FX_DUST_ALPHA_COVERED),
                             ("FlameValueMin", pp.FX_FLAME_VALUE_MIN),
                             ("SaturatedValue", pp.FX_SATURATED_VALUE),
                             ("HueBins", pp.FX_HUE_BINS),
                             ("PresenceMinPx", pp.FX_PRESENCE_MIN_PX),
                             ("SmokeMinPx", pp.FX_SMOKE_MIN_PX),
                             ("SplitHalfPct", pp.FX_SPLIT_HALF_PCT),
                             ("PlateLitMinPct", pp.PLATE_LIT_MIN_PCT),
                             ("ThrottleDoneTolerance", pp.FX_THROTTLE_DONE_TOLERANCE),
                             ("PlateLitMinLum", pp.PLATE_LIT_MIN_LUM),
                             ("StripFrames", pp.FX_STRIP_FRAMES)):
            with self.subTest(const=name):
                self.assertEqual(float(mirror), self._num_const(text, name))
        self.assertEqual(pp.FX_LUMINANCE_WEIGHTS,
                         tuple(self._num_const(text, n) for n in ("LuminanceR", "LuminanceG", "LuminanceB")))
        for key, value in pp.FX_THRESHOLDS.items():
            with self.subTest(threshold=key):
                self.assertEqual(value, self._num_const(text, key[0].upper() + key[1:]))
        # Every threshold const of the rules has its mirror (none added on one side only).
        cs_thresholds = re.findall(
            r"internal const double ((?:Origin|Lateral|Offset|Length|Width|Direction|CrossSection|"
            r"Chroma|HueL1|Colour|Brightness|CoreIou)\w*) =", text)
        self.assertEqual(sorted(k[0].upper() + k[1:] for k in pp.FX_THRESHOLDS), sorted(cs_thresholds))
        # The 8-bit tile rule the recompute transcribes, by its code shape.
        self.assertIn("n <= 0 || k <= 0 ? 0 : (510 * k + n) / (2 * n);", text)
        self.assertIn("n <= 0 || alpha <= 0 ? 0 : (2 * alpha * n + 255) / 510;", text)
        self.assertIn("k <= 0 ? 0 : (int)((2 * sum + k) / (2L * k));", text)
        self.assertIn("internal static bool IsCore(int k, int n) => n > 0 && k > 0 && 2 * k >= n;", text)
        self.assertIn("? Math.Max(r, Math.Max(g, b)) >= FlameValueMin", text)
        self.assertIn(": a >= AlphaCovered;", text)
        self.assertIn("r >= SaturatedValue || g >= SaturatedValue || b >= SaturatedValue;", text)
        self.assertIn("LuminanceR * r + LuminanceG * g + LuminanceB * b;", text)
        for n in (1, 3, 16, 255):
            for k in range(n + 1):
                self.assertEqual(k, pp.fx_covered_samples(pp.fx_tile_alpha(k, n), n))

    def test_the_fx_weak_core_rule_is_the_csharp_one(self):
        text = self._source("PartParityFxMetrics.cs")
        self.assertIn("=> realCorePx < PartParityFxRules.PresenceMinPx && "
                      "ghostCorePx < PartParityFxRules.PresenceMinPx;", text)
        # It returns before any other measure is read, after presence was added.
        body = text[text.index("internal static List<string> FailingMeasures(string layer"):]
        body = body[:body.index("internal static string PresenceReason(")]
        self.assertLess(body.index("PresenceReason(layer, real.CorePx, ghost.CorePx)"),
                        body.index("if (BothCoresWeak(real.CorePx, ghost.CorePx)) return"))
        self.assertLess(body.index("if (BothCoresWeak("), body.index("c.OriginDeltaPx"))
        # The entry's convergence follows it, on the whole-set cores.
        body = text[text.index("internal string SplitHalfDisagreement()"):]
        body = body[:body.index("internal List<string> FailingMeasures(bool rcsCase)")]
        self.assertLess(body.index("PartParityFxMetrics.BothCoresWeak(Real.CorePx, Ghost.CorePx)) return null;"),
                        body.index("RealEven, RealOdd"))

    def test_the_fx_sweep_contract(self):
        text = self._source("TestCommandPartParitySweep.cs")
        consts = self._string_consts(text)
        self.assertEqual(list(pp.CONTROL_IDS_FX_ORBIT), self._ident_array(text, "FxOrbitControlIds", consts))
        self.assertEqual(list(pp.CONTROL_IDS_FX_AIR), self._ident_array(text, "FxAirControlIds", consts))
        self.assertEqual(list(pp.OPTIONAL_CONTROL_IDS), self._ident_array(text, "OptionalControlIds", consts))
        self.assertEqual((pp.SETUP_PLATE_NOT_LIT, pp.SETUP_RCS_INPUT_MISMATCH),
                         (consts["SetupPlateNotLit"], consts["SetupRcsInputMismatch"]))
        self.assertEqual(pp.CONTROLS_NOT_APPLICABLE, consts["ControlsNotApplicable"])
        self.assertEqual(pp.SETTING_FX, consts["SettingFx"])
        self.assertEqual(pp.FX_ATLAS_SUFFIX, consts["FxAtlasSuffix"])
        self.assertEqual(pp.STRIP_SUFFIX, consts["StripSuffix"])
        # ControlSetFor reads fx= first; IsFxRun is fx= present; StateSettings adds fx only
        # for an FX run (so a P6 run's settings are what they were). control_set mirrors it.
        body = text[text.index("internal static string[] ControlSetFor("):]
        body = body[:body.index("private static bool IsIdChar(")]
        fx_line = "if (IsFxRun(args)) return (string[])(IsAirRun(args) ? FxAirControlIds : FxOrbitControlIds).Clone();"
        self.assertIn(fx_line, body)
        self.assertLess(body.index(fx_line), body.index("if (!IsStateRun(args))"))
        self.assertIn("internal static bool IsFxRun(PartParitySweepArgs args) => args?.Fx != null;", text)
        self.assertIn("if (IsFxRun(args)) settings.Add(new KeyValuePair<string, string>(SettingFx, FormatFx(args)));",
                      text)
        self.assertIn("if (o == ControlsOk || o == ControlsNotApplicable) ok++;", text)
        self.assertEqual(pp.CONTROL_IDS_FX_ORBIT, pp.control_set({"fx": "all"}))
        self.assertEqual(pp.CONTROL_IDS_FX_AIR, pp.control_set({"fx": "plume", "contexts": "air"}))

    def test_the_fx_json_tables(self):
        text = self._source("PartParityJson.cs")
        for cs, mirror in (("FxKeys", pp.FX_KEYS), ("FxDriveKeys", pp.FX_DRIVE_KEYS),
                           ("FxSideKeys", pp.FX_SIDE_KEYS), ("FxPlateauKeys", pp.FX_PLATEAU_KEYS),
                           ("FxHoldKeys", pp.FX_HOLD_KEYS), ("FxRcsKeys", pp.FX_RCS_KEYS),
                           ("FxFramingKeys", pp.FX_FRAMING_KEYS), ("FxLayerKeys", pp.FX_LAYER_KEYS),
                           ("FxViewKeys", pp.FX_VIEW_KEYS), ("FxAxisKeys", pp.FX_AXIS_KEYS),
                           ("FxSideMeasureKeys", pp.FX_SIDE_MEASURE_KEYS),
                           ("FxCompareKeys", pp.FX_COMPARE_KEYS),
                           ("FxSplitHalfKeys", pp.FX_SPLIT_HALF_KEYS),
                           ("FxHalfKeys", pp.FX_HALF_KEYS), ("FxParticleKeys", pp.FX_PARTICLE_KEYS),
                           ("FxEmissionKeys", pp.FX_EMISSION_KEYS),
                           ("FxStructureKeys", pp.FX_STRUCTURE_KEYS),
                           ("FxPlateKeys", pp.FX_PLATE_KEYS), ("FxAtlasKeys", pp.FX_ATLAS_KEYS),
                           ("FxStripKeys", pp.FX_STRIP_KEYS),
                           ("FxAtlasRows", pp.FX_ATLAS_ROWS), ("RcsFxAtlasRows", pp.FX_ATLAS_ROWS_RCS),
                           ("StripRows", pp.STRIP_ROWS)):
            with self.subTest(table=cs):
                self.assertEqual(list(mirror), self._string_array(text, cs))
        self.assertIn("isRcsCase ? RcsFxAtlasRows : FxAtlasRows", text)
        self.assertEqual(pp.FX_ATLAS_ROWS_RCS, pp.fx_atlas_rows_for(True))
        # The writer emits the three FX blocks through their own key tables.
        for key, table in (("fx", "FxKeys"), ("fxAtlas", "FxAtlasKeys"), ("strip", "FxStripKeys")):
            self.assertRegex(text, r'M\("%s", KeyedBlock\(%s, c\.\w+\)\)' % (key, table))

    def test_the_fx_words_live_only_in_the_fx_rules(self):
        # P6 does not change (design E.1): no FX family, word, context or reason in the state
        # rules, and P6's tables are what PP-3 to PP-6 plan today.
        rules = self._source("PartParityStateRules.cs")
        for word in ("plume", "plate", "rcs-fire", "burn-full", "burn-low", "heat-medium",
                     "heat-hot") + pp.FX_MAIN_STATES + pp.FX_EXCLUSION_REASONS:
            with self.subTest(word=word):
                self.assertNotIn('"%s"' % word, rules)
        self.assertEqual(("alone", "stacked", "fgv"), pp.ORBIT_CONTEXTS)
        self.assertEqual(("alone", "stacked", "air", "fgv"), pp.KNOWN_CONTEXTS)
        self.assertEqual(14, len(pp.FAMILIES))
        self.assertIn("p8-heat", pp.STATE_EXCLUSION_REASONS)
        self.assertIn("p8-fx", pp.STATE_EXCLUSION_REASONS)
        self.assertTrue(set(pp.FX_FAMILIES) - {"light"} <= set(pp.FX_FAMILIES) - set(pp.FAMILIES))

    def test_with_fx_none_the_p6_lanes_keep_their_control_sets(self):
        # The run-step settings PP-1 to PP-6 write (harness/scenarios/PP-*.toml), with no fx
        # key (a P6 build) and with fx=none: the same control set either way.
        lanes = ((("none", "none"), pp.CONTROL_IDS), (("all", "none"), pp.CONTROL_IDS_ORBIT_STATE),
                 (("all", "air"), pp.CONTROL_IDS_AIR))
        for (states, contexts), want in lanes:
            for extra in ({}, {"fx": "none"}):
                settings = dict({"states": states, "contexts": contexts}, **extra)
                with self.subTest(settings=settings):
                    self.assertEqual(want, pp.control_set(settings))
                    self.assertFalse(pp.is_fx_run(settings))
        self.assertEqual(8, len(pp.CONTROL_IDS))
        self.assertEqual(pp.CONTROL_IDS + ("ctl-state-events-dropped",), pp.CONTROL_IDS_ORBIT_STATE)

    # ----- P9 X1: the burst and dust contract (design Appendix G) -----

    def _burst_consts(self):
        """The string consts of PartParityFxRules.Burst.cs, with the main FX rules' and the
        state rules' (a ``= PartParityStateRules.X`` alias resolved), and the sweep's."""
        fx_text, fx, rules, sweep = self._fx_consts()
        text = self._source("PartParityFxRules.Burst.cs")
        consts = dict(fx)
        consts.update(self._string_consts(text))
        for name, ref in re.findall(r"internal const string (\w+) = PartParityStateRules\.(\w+);", text):
            consts[name] = rules[ref]
        return text, consts, rules, sweep

    @staticmethod
    def _double_array(text, name):
        m = re.search(r"\b%s\s*=\s*\{(.*?)\};" % re.escape(name), text, flags=re.S)
        if m is None:
            raise AssertionError("array %s not found" % name)
        return [float(v) for v in re.findall(r"-?[0-9]+(?:\.[0-9]+)?", m.group(1))]

    def test_the_burst_rules_tables(self):
        text, consts, rules, sweep = self._burst_consts()
        others = {"PartParityStateRules": rules, "TestCommandPartParitySweep": sweep}
        for cs, mirror in (("BuiltFamilies", pp.BUILT_FAMILIES), ("BurstFamilies", pp.BURST_FAMILIES),
                           ("DustFamilies", pp.DUST_FAMILIES), ("BurstArgWords", pp.FX_BURST_ARG_WORDS),
                           ("DustArgWords", pp.FX_DUST_ARG_WORDS), ("KnownArgWords", pp.FX_KNOWN_ARG_WORDS),
                           ("BuiltStates", pp.BUILT_STATES), ("DustSlotStates", pp.DUST_SLOT_STATES),
                           ("DustSlotSurfaces", pp.DUST_SLOT_SURFACES), ("DustSurfaces", pp.DUST_SURFACES),
                           ("BurstViews", pp.BURST_VIEWS), ("DustViews", pp.DUST_VIEWS),
                           ("BurstLayers", pp.BURST_LAYERS), ("BurstMeasures", pp.BURST_MEASURES),
                           ("DustMeasures", pp.DUST_MEASURES),
                           ("BuiltExclusionReasons", pp.BUILT_EXCLUSION_REASONS)):
            with self.subTest(table=cs):
                self.assertEqual(list(mirror), self._qualified_array(text, cs, consts, others))
        for cs, mirror in (("VesselExplodeStackParts", pp.VESSEL_EXPLODE_STACK_PARTS),
                           ("JointBreakParts", pp.JOINT_BREAK_PARTS),
                           ("BurstControlParts", pp.BURST_CONTROL_PARTS),
                           ("DustControlParts", pp.DUST_CONTROL_PARTS)):
            with self.subTest(table=cs):
                self.assertEqual(list(mirror), self._string_array(text, cs))
        self.assertEqual(list(pp.DUST_SLOT_FRACTIONS),
                         [self._num_const(text, n) for n in
                          re.findall(r"\b(\w+Fraction)\b",
                                     re.search(r"DustSlotFractions\s*=\s*\{(.*?)\};", text, re.S).group(1))])
        self.assertEqual([float(v) for v in pp.VESSEL_EXPLODE_STACK_SIZES],
                         self._double_array(text, "VesselExplodeStackSizes"))
        self.assertEqual(list(pp.CUSTOM_EXPLOSION_LENGTHS_M), self._double_array(text, "CustomExplosionLengthsM"))
        for name, mirror in (("StateVesselExplodePrefix", pp.STATE_VESSEL_EXPLODE_PREFIX),
                             ("StateCustomExplosionPrefix", pp.STATE_CUSTOM_EXPLOSION_PREFIX),
                             ("ContextGround", pp.CONTEXT_GROUND), ("ContextBurst", pp.CONTEXT_BURST),
                             ("SurfaceSlotTerrain", pp.SURFACE_SLOT_TERRAIN),
                             ("SurfaceSlotWater", pp.SURFACE_SLOT_WATER),
                             ("LaunchpadFxTag", pp.LAUNCHPAD_FX_TAG),
                             ("DustSurfaceNone", pp.DUST_SURFACE_NONE),
                             ("DefaultDecoupleFxGroup", pp.DEFAULT_DECOUPLE_FX_GROUP),
                             ("BurstCustomPart", pp.BURST_CUSTOM_PART),
                             ("StandInCustom", pp.STAND_IN_CUSTOM),
                             ("ViewDustTop", pp.DUST_AXIS_VIEW), ("LayerDust", pp.LAYER_DUST),
                             ("ReasonBurstMissing", pp.BURST_REASON_MISSING),
                             ("ReasonBurstExtra", pp.BURST_REASON_EXTRA),
                             ("ReasonDustMissing", pp.DUST_REASON_MISSING),
                             ("ReasonDustExtraPrefix", pp.DUST_REASON_EXTRA_PREFIX),
                             ("LevelOk", pp.LEVEL_OK), ("LevelWarn", pp.LEVEL_WARN),
                             ("LevelFail", pp.LEVEL_FAIL)):
            with self.subTest(const=name):
                self.assertEqual(mirror, consts[name])
        self.assertIn("internal const string DustAxisView = ViewDustTop;", text)
        self.assertIn("internal const string ContextBurst = PartParityStateRules.ContextAir;", text)
        # The P9 states and the ground context stay out of P6's tables.
        state_rules = self._source("PartParityStateRules.cs")
        for word in pp.BUILT_STATES + (pp.CONTEXT_GROUND,) + pp.BUILT_FAMILIES:
            with self.subTest(word=word):
                self.assertNotIn('"%s"' % word, state_rules)

    def test_the_burst_constants(self):
        text = self._source("PartParityFxRules.Burst.cs")
        for name, mirror in (("DustAboveReachFraction", pp.DUST_ABOVE_REACH_FRACTION),
                             ("SurfaceFxDefaultFxMax", pp.SURFACE_FX_DEFAULT_FX_MAX),
                             ("SurfaceFxDefaultMaxDistanceM", pp.SURFACE_FX_DEFAULT_MAX_DISTANCE_M),
                             ("SurfaceFxDefaultFalloff", pp.SURFACE_FX_DEFAULT_FALLOFF),
                             ("DefaultExplosionPotential", pp.DEFAULT_EXPLOSION_POTENTIAL),
                             ("TerminalExplosionLengthDivisorM", pp.TERMINAL_EXPLOSION_LENGTH_DIVISOR_M),
                             ("BurstWindowSeconds", pp.BURST_WINDOW_S),
                             ("DecoupleBurstWindowSeconds", pp.DECOUPLE_BURST_WINDOW_S),
                             ("BurstBinSeconds", pp.BURST_BIN_S), ("BurstTrials", pp.BURST_TRIALS),
                             ("BurstTrialSpacingM", pp.BURST_TRIAL_SPACING_M),
                             ("BurstGhostSeparationM", pp.BURST_GHOST_SEPARATION_M),
                             ("FxMongerMergeDistanceM", pp.FXMONGER_MERGE_DISTANCE_M),
                             ("BurstTagRadiusM", pp.BURST_TAG_RADIUS_M),
                             ("BurstLateControlSeconds", pp.BURST_LATE_CONTROL_S),
                             ("BurstShiftControlM", pp.BURST_SHIFT_CONTROL_M),
                             ("BurstPowerControlIndexStep", pp.BURST_POWER_CONTROL_INDEX_STEP),
                             ("BurstPeakPlateauFraction", pp.BURST_PEAK_PLATEAU_FRACTION)):
            with self.subTest(const=name):
                self.assertEqual(float(mirror), self._num_const(text, name))
        m = re.search(r"internal const int SurfaceFxDefaultThrustProviderModuleIndex = (-?[0-9]+);", text)
        self.assertEqual(pp.SURFACE_FX_DEFAULT_THRUST_PROVIDER_MODULE_INDEX, int(m.group(1)))
        self.assertIsNotNone(re.search(r"internal const int BurstRealVsRealTrials = 2 \* BurstTrials;", text))
        self.assertEqual(2 * pp.BURST_TRIALS, pp.BURST_REAL_VS_REAL_TRIALS)
        m = re.search(r"internal const bool DustAboveReachGhostJudged = (true|false);", text)
        self.assertEqual(pp.DUST_ABOVE_REACH_GHOST_JUDGED, m.group(1) == "true")
        # Every G.3 line has its mirror, none added on one side only.
        cs = re.findall(r"internal const (?:int|double) (Burst(?:Onset|PeakTime|Duration|PeakArea|Radius|"
                        r"CentroidOffset|Schedule)\w*) =", text)
        self.assertEqual(sorted(k[0].upper() + k[1:] for k in pp.BURST_THRESHOLDS), sorted(cs))
        for key, value in pp.BURST_THRESHOLDS.items():
            with self.subTest(threshold=key):
                self.assertEqual(float(value), self._num_const(text, key[0].upper() + key[1:]))
        # The lines' code shapes the Python transcribes.
        self.assertIn("case MeasureOnset: return a > BurstOnsetFailBins ? LevelFail : LevelOk;", text)
        self.assertIn("(a >= BurstPeakTimeWarnBins ? LevelWarn : LevelOk)", text)
        self.assertIn("return (int)(p * (prefabCount - 1));", text)
        self.assertIn("return thrustFraction * fxMax * Math.Pow(1.0 - distanceM / maxDistanceM, falloff);", text)
        self.assertIn("int b = (int)Math.Floor(t / BurstBinSeconds);", text)

    def test_the_burst_lines_agree_with_the_xunit_table(self):
        # The xUnit TheG3Lines rows, run through the Python transcription.
        path = os.path.join(REPO_ROOT, "Source", "Parsek.Tests", "PartParityBurstContractTests.cs")
        with open(path, encoding="utf-8-sig") as fh:
            tests = fh.read()
        body = tests[tests.index("// measure, value, level (the G.3 lines)"):tests.index("public void TheG3Lines(")]
        rows = re.findall(r'\[InlineData\("([a-z-]+)", (-?[0-9.]+), "(ok|warn|fail)"\)\]', body)
        self.assertGreaterEqual(len(rows), 20)
        for measure, value, level in rows:
            with self.subTest(measure=measure, value=value):
                self.assertEqual(level, pp.burst_measure_level(measure, float(value)))
        self.assertIsNone(pp.burst_measure_level("radius", float("nan")))
        self.assertIsNone(pp.burst_measure_level("schedule", 1.0))
        self.assertEqual("warn", pp.burst_colour_level(0.04, 0.0))
        self.assertEqual("fail", pp.burst_colour_level(None, 0.6))
        self.assertIsNone(pp.burst_colour_level(None, None))
        # The helpers, by the xUnit cell's values.
        self.assertEqual((16, 8), (pp.burst_bin_count(pp.burst_window_for("explode")),
                                   pp.burst_bin_count(pp.burst_window_for("decouple"))))
        self.assertEqual([0, 0, 1, 15, -1, -1], [pp.burst_bin_index(t, 4.0) for t in (0.0, 0.2499, 0.25, 3.99, 4.0, -0.01)])
        self.assertEqual([0, 1, 3, -1], [pp.fxmonger_prefab_index(0.0, 4), pp.fxmonger_prefab_index(0.5, 4),
                                         pp.fxmonger_prefab_index(1.5, 4), pp.fxmonger_prefab_index(0.5, 0)])
        self.assertAlmostEqual(0.5 * 0.8 ** 1.7, pp.stock_surface_fx_scale(1.0, 0.5, 6.0, 30.0, 1.7), places=12)
        self.assertEqual(0.0, pp.stock_surface_fx_scale(1.0, 0.5, 30.0, 30.0, 1.7))
        self.assertEqual(0.25, pp.terminal_explosion_power(5.0))
        self.assertEqual("dust-extra:none", pp.dust_extra_reason(None))
        self.assertEqual("vessel-explode-x6", pp.vessel_explode_state(6))
        self.assertEqual([True, False, True, False], [pp.is_even_trial(i) for i in range(4)])

    def test_the_burst_sweep_contract(self):
        text = self._source("TestCommandPartParitySweep.cs")
        consts = self._string_consts(text)
        self.assertEqual(list(pp.CONTROL_IDS_BURST), self._ident_array(text, "BurstControlIds", consts))
        self.assertEqual(list(pp.CONTROL_IDS_DUST), self._ident_array(text, "DustControlIds", consts))
        self.assertEqual(list(pp.KNOWN_DIFFERENCE_CONTROL_IDS),
                         self._ident_array(text, "KnownDifferenceControlIds", consts))
        self.assertEqual((pp.SETUP_BURST_NOT_TRIGGERED, pp.SETUP_DUST_NO_STOCK_HIT),
                         (consts["SetupBurstNotTriggered"], consts["SetupDustNoStockHit"]))
        self.assertEqual((pp.BURST_ATLAS_SUFFIX, pp.DUST_ATLAS_SUFFIX),
                         (consts["BurstAtlasSuffix"], consts["DustAtlasSuffix"]))
        fx_text, fx, rules, _ = self._fx_consts()
        burst = self._string_consts(self._source("PartParityFxRules.Burst.cs"))
        self.assertEqual(list(pp.KNOWN_RUN_CONTEXTS),
                         self._qualified_array(text, "KnownRunContexts", {},
                                               {"PartParityStateRules": rules, "PartParityFxRules": burst}))
        # ControlSetFor reads the burst and dust runs before the FX one; control_set mirrors it.
        body = text[text.index("internal static string[] ControlSetFor("):]
        body = body[:body.index("private static bool IsIdChar(")]
        self.assertLess(body.index("if (IsBurstRun(args)) return (string[])BurstControlIds.Clone();"),
                        body.index("if (IsFxRun(args))"))
        self.assertLess(body.index("if (IsDustRun(args)) return (string[])DustControlIds.Clone();"),
                        body.index("if (IsFxRun(args))"))
        self.assertEqual(pp.CONTROL_IDS_BURST, pp.control_set(
            {"fx": "explode,vessel-explode,burst-custom,decouple", "contexts": "air"}))
        self.assertEqual(pp.CONTROL_IDS_DUST, pp.control_set({"fx": "dust", "contexts": "ground"}))
        self.assertTrue(pp.is_burst_run({"fx": "decouple", "contexts": "air"}))
        self.assertTrue(pp.is_dust_run({"fx": "dust"}) and pp.is_ground_run({"contexts": "ground"}))
        self.assertTrue(set(pp.CONTROL_IDS_BURST) | set(pp.CONTROL_IDS_DUST) <= set(pp.ALL_CONTROL_IDS))
        self.assertEqual(len(pp.ALL_CONTROL_IDS), len(set(pp.ALL_CONTROL_IDS)))
        for status in (pp.SETUP_BURST_NOT_TRIGGERED, pp.SETUP_DUST_NO_STOCK_HIT):
            self.assertIn(status, pp.SETUP_STATUSES)
            self.assertTrue(pp.is_setup_fault(status))

    def test_the_burst_json_tables(self):
        text = self._source("PartParityJson.cs")
        for cs, mirror in (("BurstKeys", pp.BURST_KEYS), ("BurstSideKeys", pp.BURST_SIDE_KEYS),
                           ("BurstTriggerKeys", pp.BURST_TRIGGER_KEYS),
                           ("BurstScheduleEntryKeys", pp.BURST_SCHEDULE_ENTRY_KEYS),
                           ("BurstScheduleCompareKeys", pp.BURST_SCHEDULE_COMPARE_KEYS),
                           ("BurstAtlasKeys", pp.BURST_ATLAS_KEYS), ("BurstViewKeys", pp.BURST_VIEW_KEYS),
                           ("BurstSourceKeys", pp.BURST_SOURCE_KEYS),
                           ("BurstSideMeasureKeys", pp.BURST_SIDE_MEASURE_KEYS),
                           ("BurstBinMeasureKeys", pp.BURST_BIN_MEASURE_KEYS),
                           ("BurstCompareKeys", pp.BURST_COMPARE_KEYS), ("BurstHalfKeys", pp.BURST_HALF_KEYS),
                           ("BurstAtlasRows", pp.BURST_ATLAS_ROWS), ("DustKeys", pp.DUST_KEYS),
                           ("DustRaycastKeys", pp.DUST_RAYCAST_KEYS),
                           ("DustRaycastSampleKeys", pp.DUST_RAYCAST_SAMPLE_KEYS),
                           ("DustAtlasRows", pp.DUST_ATLAS_ROWS)):
            with self.subTest(table=cs):
                self.assertEqual(list(mirror), self._string_array(text, cs))
        for key, table in (("burst", "BurstKeys"), ("dust", "DustKeys")):
            self.assertRegex(text, r'M\("%s", KeyedBlock\(%s, c\.\w+\)\)' % (key, table))
        burst = pp.CASE_KEYS.index("burst")
        self.assertEqual(("strip", "burst", "dust"), pp.CASE_KEYS[burst - 1:burst + 2])

    def test_with_every_p8_fx_value_the_control_set_is_unchanged(self):
        # The no-change cell of design G.7 on the Python side: the settings every P8 run could
        # write recompute F1 / F7's control sets, never a burst or dust one.
        for fx in ("all", "plume", "rcs", "heat", "plate", "plume,rcs,heat,plate"):
            for contexts, want in ((None, pp.CONTROL_IDS_FX_ORBIT), ("air", pp.CONTROL_IDS_FX_AIR)):
                settings = {"states": "none", "contexts": contexts or "none", "fx": fx}
                with self.subTest(settings=settings):
                    self.assertEqual(want, pp.control_set(settings))
                    self.assertFalse(pp.is_burst_run(settings) or pp.is_dust_run(settings))
                    self.assertIsNone(pp.control_set_disagreement(
                        {"settings": dict(settings, controlSet=",".join(want))}))
        self.assertEqual(pp.FX_ARG_WORDS, pp.FX_KNOWN_ARG_WORDS[:4])


class PartParityMotionMathTests(unittest.TestCase):
    """The P7 motion contract's Python half (Appendix H, piece M1): the committed timing
    golden is exactly what harness/tools/build_motion_timing_golden.py writes (the C#
    PartParityMotionRulesTests recompute it within 1e-9), each synthetic curve moves only its
    own measure, the frame schedule agrees with the C# cells' numbers, the sidecar reader
    builds the series the timing reads, and with motion=none every P6 / P8 manifest's control
    set is what it was."""

    GOLDEN = os.path.join(REPO_ROOT, "Source", "Parsek.Tests", "Fixtures", "PartParity", "motion",
                          "timing-golden.json")

    @staticmethod
    def _builder():
        import importlib.util
        path = os.path.join(REPO_ROOT, "harness", "tools", "build_motion_timing_golden.py")
        spec = importlib.util.spec_from_file_location("build_motion_timing_golden", path)
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        return module

    def _golden(self):
        with open(self.GOLDEN, encoding="utf-8") as fh:
            return json.load(fh)

    def test_the_committed_golden_is_the_builders(self):
        b = self._builder()
        with open(self.GOLDEN, encoding="utf-8") as fh:
            committed = fh.read()
        self.assertEqual(b.render(b.build()), committed,
                         "re-run python harness/tools/build_motion_timing_golden.py --write")

    def test_each_curve_moves_exactly_its_own_measure(self):
        cases = self._golden()["cases"]
        same = pp.motion_timing(cases[0]["series"])
        self.assertEqual("same", cases[0]["name"])
        self.assertEqual([], same["flags"])
        for c in cases:
            with self.subTest(case=c["name"]):
                t = pp.motion_timing(c["series"])
                self.assertEqual([], pp.motion_timing_diffs(c["timing"], t))
                moves = set(c["moves"])
                for key in pp.MOTION_TIMING_NUMBER_KEYS:
                    a, b = t[key], same[key]
                    unchanged = (a is None and b is None) or (
                        a is not None and b is not None and abs(a - b) <= pp.RECOMPUTE_FLOAT_TOLERANCE)
                    self.assertEqual(key in moves, not unchanged, key)
                self.assertEqual(sorted(m[5:] for m in moves if m.startswith("flag:")), sorted(t["flags"]))
        by = {c["name"]: pp.motion_timing(c["series"]) for c in cases}
        self.assertAlmostEqual(1.0, by["late"]["lagS"], places=9)
        self.assertAlmostEqual(2.0, by["slow"]["durationRatio"], places=9)
        self.assertTrue(pp.motion_lag_fails(by["late"]["lagS"], pp.motion_real_duration(by["late"])))
        self.assertTrue(pp.motion_duration_fails(by["slow"]["durationRatio"]))
        self.assertFalse(pp.motion_duration_fails(by["same"]["durationRatio"]))

    def test_a_recorded_timing_block_that_differs_is_named(self):
        c = self._golden()["cases"][1]
        t = pp.motion_timing(c["series"])
        rec = json.loads(json.dumps(c["timing"]))
        rec["lagS"] += 1e-6
        rec["real"]["t50"] = None
        rec["flags"] = ["motion-snap"]
        self.assertEqual(["timing:real.t50", "timing:lagS", "timing:flags"], pp.motion_timing_diffs(rec, t))
        self.assertEqual(["timing:missing"], pp.motion_timing_diffs(None, t))
        self.assertEqual([], pp.motion_timing_diffs(None, None))

    def test_the_sidecar_reader_builds_the_series(self):
        c = self._golden()["cases"][-1]
        s = c["series"]
        block = {k: None for k in pp.MOTION_KEYS}
        block.update({
            "kind": "servo",
            "scout": {"stepS": 0.05, "s": s["scoutS"], "progress": s["scoutProgress"]},
            "frames": [dict({k: None for k in pp.MOTION_FRAME_KEYS}, k=i, realS=t, realProgress=p,
                            ghostProgress=g, realClock=rc, ghostClock=gc)
                       for i, (t, p, g, rc, gc) in enumerate(zip(s["realS"], s["realProgress"],
                                                                 s["ghostSameProgress"], s["realClock"],
                                                                 s["ghostClock"]))],
            "transforms": s["transforms"],
        })
        sidecar = {"motion": block}
        self.assertIs(block, pp.motion_block(sidecar))
        self.assertIsNone(pp.motion_block({"motion": None}))
        series = pp.motion_series(pp.motion_block(sidecar))
        self.assertEqual([], pp.motion_timing_diffs(c["timing"], pp.motion_timing(series)))
        # A clip case carries no servo clock: angleMaxDevDeg is not measured.
        block["kind"] = "clip"
        self.assertIsNone(pp.motion_timing(pp.motion_series(block))["angleMaxDevDeg"])

    def test_the_frame_schedule_matches_the_csharp_cells(self):
        w = pp.plan_motion_frame_targets(2.0, 2.1, 2.0, 0.0, 8)
        self.assertAlmostEqual(4.6, w["endS"], places=12)
        self.assertEqual(19, len(w["targetsS"]))
        self.assertFalse(w["capped"])
        self.assertEqual(23, len(pp.plan_motion_frame_targets(2.0, 2.1, 2.0, 1.0, 8)["targetsS"]))
        capped = pp.plan_motion_frame_targets(30.0, 30.0, 30.0)
        self.assertTrue(capped["capped"])
        self.assertEqual(40.0, capped["endS"])
        self.assertAlmostEqual(8.5, pp.motion_frame_target_seconds(33, 2.0, 8), places=12)
        self.assertAlmostEqual(25.0, pp.motion_frame_target_seconds(65, 2.0, 8), places=12)
        self.assertEqual(0.25, pp.clamp_predicted_seconds(0.1))
        self.assertEqual(30.0, pp.clamp_predicted_seconds(float("nan")))
        self.assertIsNone(pp.motion_frame_jitter_tag(1.0, 1.125, 2.0))
        self.assertEqual("frame-jitter:126", pp.motion_frame_jitter_tag(1.0, 1.126, 2.0))
        self.assertAlmostEqual(0.15, pp.motion_matched_offset([0, 0.1, 0.2, 0.3], [0, 0.2, 0.4, 0.6], 0.3))
        self.assertIsNone(pp.motion_matched_offset([0, 0.1, 0.2, 0.3], [0, 0, 1, 1], 0.5))
        self.assertEqual(0.25, pp.motion_picture_progress(10, 30))
        self.assertTrue(pp.motion_progress_disagrees(1.0, 1.6, 0.25))

    def test_the_atlas_rows_and_the_motion_words(self):
        self.assertEqual(("real:side-a", "ghost:side-a", "ghost-matched:side-a",
                          "real:side-b", "ghost:side-b", "ghost-matched:side-b"),
                         pp.motion_atlas_rows(pp.MOTION_DEFAULT_VIEWS))
        self.assertEqual(("real:side-a", "ghost:side-a"), pp.motion_atlas_rows(("side-a",), matched=False))
        self.assertTrue(pp.is_motion_state("motion-swept-m2"))
        self.assertFalse(pp.is_motion_state("deployed"))
        self.assertEqual(tuple(hlib.PARTPARITY_MOTION_VALUES), pp.MOTION_ARG_WORDS)
        self.assertEqual(tuple(hlib.PARTPARITY_MOTION_KNOWN_VALUES), pp.MOTION_ARG_KNOWN_WORDS)

    def test_with_motion_none_every_p6_and_p8_manifest_reads_its_old_control_set(self):
        for settings, expected in (
                ({}, pp.CONTROL_IDS),
                ({"states": "all"}, pp.CONTROL_IDS_ORBIT_STATE),
                ({"states": "all", "contexts": "air"}, pp.CONTROL_IDS_AIR),
                ({"contexts": "air"}, pp.CONTROL_IDS_AIR),
                ({"fx": "all"}, pp.CONTROL_IDS_FX_ORBIT),
                ({"fx": "all", "contexts": "air"}, pp.CONTROL_IDS_FX_AIR)):
            for motion in (None, "none", ""):
                s = dict(settings)
                if motion is not None:
                    s["motion"] = motion
                with self.subTest(settings=s):
                    self.assertFalse(pp.is_motion_run(s))
                    self.assertEqual(expected, pp.control_set(s))


class PartParityFxReaderTests(unittest.TestCase):
    """The P8 F1 readers (design E.5): an FX manifest's control set, the FX atlas rows, the
    new setup statuses, the 8-bit tile helpers."""

    def test_control_set_reads_fx(self):
        self.assertEqual(pp.CONTROL_IDS_FX_ORBIT, pp.control_set({"fx": "plume,rcs"}))
        self.assertEqual(pp.CONTROL_IDS_FX_AIR, pp.control_set({"fx": "all", "contexts": "air"}))
        self.assertEqual(pp.CONTROL_IDS, pp.control_set({"fx": "none"}))
        self.assertEqual(11, len(pp.CONTROL_IDS_FX_ORBIT))
        self.assertTrue(set(pp.CONTROL_IDS_FX_ORBIT) | set(pp.CONTROL_IDS_FX_AIR) <= set(pp.ALL_CONTROL_IDS))
        self.assertTrue(set(pp.OPTIONAL_CONTROL_IDS) <= set(pp.CONTROL_IDS_FX_ORBIT))

    def test_a_written_fx_control_set_is_cross_checked(self):
        ok = {"settings": {"fx": "all", "controlSet": ",".join(pp.CONTROL_IDS_FX_ORBIT)}}
        self.assertIsNone(pp.control_set_disagreement(ok))
        stale = {"settings": {"fx": "all", "controlSet": ",".join(pp.CONTROL_IDS)}}
        self.assertIn("recomputed=ctl-empty,ctl-ghost-absent,ctl-fx-real-vs-real", pp.control_set_disagreement(stale))

    def test_the_new_setup_statuses_are_faults(self):
        for status in (pp.SETUP_PLATE_NOT_LIT, pp.SETUP_RCS_INPUT_MISMATCH):
            self.assertIn(status, pp.SETUP_STATUSES)
            self.assertTrue(pp.is_setup_fault(status))

    def test_the_tile_helpers(self):
        self.assertEqual(16, pp.fx_tile_alpha(1, 16))
        self.assertEqual(255, pp.fx_tile_alpha(16, 16))
        self.assertEqual(4, pp.fx_tile_channel(7, 2))
        self.assertEqual(3, pp.fx_tile_channel(5, 2))
        self.assertTrue(pp.fx_is_core(8, 16))
        self.assertFalse(pp.fx_is_core(7, 16))
        self.assertTrue(pp.fx_sample_covered("flame", 0, 16, 0, 0))
        self.assertFalse(pp.fx_sample_covered("smoke", 255, 255, 255, 127))
        self.assertTrue(pp.fx_is_saturated(0, 255, 0))
        self.assertAlmostEqual(255.0, pp.fx_luminance(255, 255, 255), places=9)
        self.assertEqual("event:fx-far:smoke:smoke-missing",
                         pp.fx_reason("event", "fx-far", "smoke", "smoke-missing"))
        self.assertEqual(("real-flame", "ghost-flame", "ghost-start-flame", "real-smoke",
                          "ghost-smoke", "ghost-start-smoke"), pp.fx_atlas_rows_for(False))


class PartParityStateReaderTests(unittest.TestCase):
    """The P6 readers (design D.2): the control set a manifest's settings recompute to, the
    atlas rows of a case, the state-case test."""

    def test_control_set_reads_the_settings(self):
        self.assertEqual(pp.CONTROL_IDS, pp.control_set(None))
        self.assertEqual(pp.CONTROL_IDS, pp.control_set({"states": "none", "contexts": "none"}))
        self.assertEqual(pp.CONTROL_IDS_ORBIT_STATE, pp.control_set({"states": "deployed,lit"}))
        self.assertEqual(pp.CONTROL_IDS_ORBIT_STATE, pp.control_set({"contexts": "stacked"}))
        self.assertEqual(pp.CONTROL_IDS_AIR, pp.control_set({"states": "all", "contexts": "air"}))
        self.assertEqual(9, len(pp.CONTROL_IDS_ORBIT_STATE))
        self.assertEqual(len(pp.ALL_CONTROL_IDS), len(set(pp.ALL_CONTROL_IDS)))

    def test_atlas_rows_and_state_cases(self):
        self.assertEqual(("real", "ghost"), pp.atlas_rows_for(False))
        self.assertEqual(("real", "ghost", "ghost-start", "ghost-stowed"), pp.atlas_rows_for(True))
        self.assertEqual(pp.atlas_rows_for(True) + ("real-start",), pp.atlas_rows_for(True, True))
        self.assertEqual(("real", "ghost"), pp.atlas_rows_for(False, True))
        self.assertFalse(pp.is_state_case("stowed"))
        self.assertFalse(pp.is_state_case(None))
        self.assertTrue(pp.is_state_case("deployed-m3"))

    def test_the_new_setup_statuses_are_faults_and_known(self):
        for status in pp.PRESS_GATE_STATUSES:
            self.assertIn(status, pp.SETUP_STATUSES)
            self.assertTrue(pp.is_setup_fault(status))

    def test_the_view_blocks_are_subsets_of_the_view_keys(self):
        self.assertEqual(pp.VIEW_KEYS[1:-2], pp.START_KEYS)
        self.assertTrue(set(pp.STOWED_REF_KEYS) <= set(pp.START_KEYS))


# ---------------------------------------------------------------------------
# P6 S4: state-case verdicts (design D.6) on synthetic state sweeps. A state case's
# atlas has four rows (real, ghost, ghost-start, ghost-stowed); each view carries the
# event-route measures, a `start` block (real vs ghost-start, START_KEYS) and a
# `stowedRef` block (real vs ghost-stowed, STOWED_REF_KEYS), every one computed by the
# fixture's pixel-by-pixel transcription of PartParityMetrics.Measure.
# ---------------------------------------------------------------------------

STILE = 12
SAREA = STILE * STILE * 0.5  # the box area fx.view_record uses


def _rect(x, y, w, h):
    return fx.rect_mask(STILE, x, y, w, h)


def _deployed():
    return _rect(2, 2, 8, 8)


def _stowed():
    return _rect(4, 4, 4, 4)


def _state_view(view, real, ghost, start, stowed):
    rec = fx.view_record(view, real, ghost, STILE)
    srec = fx.view_record(view, real, start, STILE)
    rec["start"] = {k: srec[k] for k in pp.START_KEYS}
    ref = fx.reference_measure(real, stowed, SAREA)
    rec["stowedRef"] = {k: ref[k] for k in pp.STOWED_REF_KEYS}
    return rec


def _atlas_rows(rows_of_tiles):
    cols = len(rows_of_tiles[0])
    width = cols * STILE
    out = bytearray(width * len(rows_of_tiles) * STILE * 4)
    for row, tiles in enumerate(rows_of_tiles):
        for c, mask in enumerate(tiles):
            for y in range(STILE):
                for x in range(STILE):
                    if mask[y][x]:
                        i = ((row * STILE + y) * width + c * STILE + x) * 4
                        out[i:i + 4] = b"\x80\x80\x80\xff"
    return bytes(out)


@fx.memo_case
def _state_case(case_id, part="longAntenna", family="deployable", state="deployed",
                context="alone", real=None, ghost=None, start=None, stowed=None,
                status="ok", detail=None, proof=None, flags=(), tags=(),
                structure=None, structure_start=None, with_views=True):
    """(sidecar, masks) of one state case; the masks feed _write_state_case's atlas."""
    real = real or _deployed()
    ghost = ghost or _deployed()
    start = start or _deployed()
    stowed = stowed or _stowed()
    views = [_state_view(v, real, ghost, start, stowed) for v in fx.VIEWS] if with_views else []
    doc = fx.sidecar(case_id, part, views, STILE, status)
    doc["state"], doc["context"] = state, context
    doc["setup"]["detail"] = detail
    if views:
        doc["atlas"]["rows"] = list(pp.ATLAS_ROWS_STATE)
    doc["flags"], doc["tags"] = list(flags), list(tags)
    if structure is not None:
        doc["structure"] = structure
    base = {"family": family, "module": "ModuleDeployableAntenna", "moduleIndex": 0,
            "state": state, "action": "Extend", "eventVisible": True,
            "actionResult": "invoked", "reached": True, "waitS": 1.5,
            "endpoint": {"field": "deployState", "value": "EXTENDED"},
            "events": [{"type": "DeployableExtended", "ut": 10.0, "pid": 100000, "midx": 0}],
            "ghostEvent": "applied", "ghostStart": "applied",
            "startFirstFrame": {"atTarget": True, "trackerDeg": None},
            "sunTracker": {"targetDeg": None, "eventDeg": None, "startFirstFrameDeg": None},
            "canopy": {"tiltDeg": None, "wobbleDeg": None}, "nodes": None}
    base.update(proof or {})
    doc["stateProof"] = base
    doc["structureStart"] = structure_start if structure_start is not None \
        else fx.clone(doc["structure"])
    doc["stowedCaseId"] = part.lower() + "--default--deadbeef"
    return doc, (real, ghost, start, stowed)


def _write_state_case(label_dir, doc, masks):
    if doc["views"]:
        n = len(doc["views"])
        rows = [[m] * n for m in masks]
        with open(os.path.join(label_dir, doc["atlas"]["file"]), "wb") as fh:
            fh.write(gui_mirror.write_png(n * STILE, len(rows) * STILE, 4, _atlas_rows(rows)))
    with open(os.path.join(label_dir, doc["caseId"] + pp.SIDECAR_SUFFIX), "w",
              encoding="utf-8") as fh:
        fh.write(json.dumps(doc))


def _stacked_stowed_case(case_id, part="liquidEngine2"):
    """(sidecar, masks) of the stacked stowed shroud case S3 writes: state ``stowed``,
    context ``stacked``, the stowed two-row shape, a stateProof that pressed nothing
    (action and actionResult null, reached true, endpoint context / stowed)."""
    body = fx.rect_mask(STILE, 3, 3, 6, 6)
    views = [fx.view_record(v, body, body, STILE) for v in fx.VIEWS]
    doc = fx.sidecar(case_id, part, views, STILE)
    doc["state"], doc["context"] = "stowed", "stacked"
    doc["stateProof"] = {"family": "jettison", "module": "ModuleJettison", "moduleIndex": 1,
                         "state": "stowed", "action": None, "eventVisible": None,
                         "actionResult": None, "reached": True, "waitS": None,
                         "endpoint": {"field": "context", "value": "stowed"}, "events": None,
                         "ghostEvent": None, "ghostStart": None,
                         "startFirstFrame": {"atTarget": None, "trackerDeg": None},
                         "sunTracker": {"targetDeg": None, "eventDeg": None,
                                        "startFirstFrameDeg": None},
                         "canopy": {"tiltDeg": None, "wobbleDeg": None},
                         "nodes": [{"node": "bottom", "part": "fuelTankSmallFlat"}]}
    doc["structureStart"] = None
    doc["stowedCaseId"] = part.lower() + "--default--deadbeef"
    return doc, (body, body)


def _events_dropped_control():
    # The event-route ghost built without the polled events: it stays stowed.
    return _state_case(pp.CONTROL_STATE_EVENTS_DROPPED, ghost=_stowed())


def _build_state_sweep(label_dir, cases, settings=None, control_outcomes=None,
                       state_control=None, write_control_set=True):
    """A COMPLETE state-run sweep: the run's control set (stowed controls as in
    fx.build_sweep, the state control from ``state_control``) and ``cases``, a list of
    (sidecar, masks). Returns the manifest."""
    os.makedirs(label_dir, exist_ok=True)
    settings = dict(settings or {"states": "all", "contexts": "none"})
    ids = pp.control_set(settings)
    if write_control_set:
        settings.setdefault("controlSet", ",".join(ids))
    four = lambda m: [m] * len(fx.VIEWS)  # noqa: E731
    body = fx.rect_mask(STILE, 3, 3, 6, 6)
    empty = fx.empty_mask(STILE)
    for cid in ids:
        if cid in pp.STATE_CONTROL_IDS:
            def write(d, cid=cid):
                doc, masks = state_control or _events_dropped_control()
                if cid != doc["caseId"]:
                    doc = dict(doc, caseId=cid, atlas=dict(doc["atlas"], file=cid + ".png"))
                _write_state_case(d, doc, masks)
            if state_control:
                write(label_dir)
            else:
                fx.replay_files(("state", cid), write, label_dir)
        elif cid == "ctl-empty":
            fx.write_case(label_dir, cid, "fuelTankSmallFlat", four(empty), four(empty), STILE)
        elif cid == "ctl-ghost-absent":
            fx.write_case(label_dir, cid, "fuelTankSmallFlat", four(body), four(empty), STILE)
        else:
            fx.write_case(label_dir, cid, "mk1pod.v2", four(body),
                          four(fx.rect_mask(STILE, 2, 3, 6, 6)), STILE)
    rows = []
    for i, (doc, masks) in enumerate(cases):
        _write_state_case(label_dir, doc, masks)
        proof = doc.get("stateProof") or {}
        rows.append({"index": i, "caseId": doc["caseId"], "part": doc["part"],
                     "title": doc["part"], "source": "Squad", "skin": "default",
                     "state": doc["state"], "context": doc["context"],
                     "sidecar": doc["caseId"] + pp.SIDECAR_SUFFIX,
                     "setupStatus": doc["setup"]["status"], "maxShapeBlobPx": 0,
                     "maxColorBlobPx": 0, "minIou": 1, "missingRendered": 0,
                     "extraRendered": 0, "family": proof.get("family"),
                     "actionResult": proof.get("actionResult"), "reached": proof.get("reached")})
    outcomes = dict(control_outcomes or {})
    all_ok = all(outcomes.get(c, "ok") == "ok" for c in ids)
    manifest = {
        "schema": pp.MANIFEST_SCHEMA, "label": "pp3", "profile": "stock-minimal",
        "gameDataMods": ["Parsek", "Squad"], "dllHash": "0" * 64, "tile": STILE,
        "views": list(fx.VIEWS), "measure": {}, "settings": settings,
        "controls": [{"id": c, "subject": "s", "required": "r",
                      "outcome": outcomes.get(c, "ok"), "detail": ""} for c in ids],
        "cases": rows, "exclusions": [],
        "progress": {"complete": True, "cases": len(rows), "completeCases": len(rows),
                     "setupFaults": 0, "controls": "ok" if all_ok else "bad", "crashed": []},
    }
    with open(os.path.join(label_dir, pp.MANIFEST_FILE), "w", encoding="utf-8") as fh:
        fh.write(json.dumps(manifest))
    return manifest


def _shifted():
    # The deployed shape 3 px to the right: a shape fail in every view.
    return _rect(5, 2, 7, 8)


class StateCaseJudgeTests(unittest.TestCase):
    """judge_case on a state case: two routes, the flags, the caps (design D.6)."""

    def test_a_matching_state_case_passes_on_both_routes(self):
        doc, _ = _state_case("ant--default--deployed--1")
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_PASS, cv.verdict)
        self.assertEqual(("event", "start"), tuple(r.route for r in cv.routes))
        self.assertEqual("deployed", cv.state)
        self.assertEqual("deployable", cv.family)
        self.assertEqual((), cv.state_flags)
        d = cv.to_dict()
        self.assertEqual({"event", "start"}, set(d["routes"]))
        self.assertEqual([], d["stateFlags"])
        json.dumps(d)

    def test_the_worse_route_wins_and_names_itself(self):
        doc, _ = _state_case("ant--default--deployed--1", start=_shifted())
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_FAIL, cv.verdict)
        self.assertEqual(pp.VERDICT_PASS, cv.routes[0].verdict)
        self.assertEqual(pp.VERDICT_FAIL, cv.routes[1].verdict)
        self.assertTrue(cv.worst_view.startswith("start:"))
        self.assertTrue(cv.reasons and all(r.startswith("start:") for r in cv.reasons))
        doc, _ = _state_case("ant--default--deployed--1", ghost=_shifted())
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_FAIL, cv.verdict)
        self.assertTrue(cv.worst_view.startswith("event:"))
        self.assertTrue(all(r.startswith("event:") for r in cv.reasons))
        # Both fail: the event route names the worst view (a tie keeps the event route).
        doc, _ = _state_case("ant--default--deployed--1", ghost=_shifted(), start=_shifted())
        cv = pp.judge_case(doc)
        self.assertTrue(cv.worst_view.startswith("event:"))
        self.assertTrue(any(r.startswith("start:") for r in cv.reasons))

    def test_the_stowed_reference_row_is_not_judged(self):
        # stowedRef differs hugely (the state is visible) and the case still passes.
        doc, _ = _state_case("ant--default--deployed--1")
        self.assertGreater(doc["views"][0]["stowedRef"]["realOnlyBlobPct"], pp.SHAPE_BLOB_FAIL_PCT)
        self.assertEqual(pp.VERDICT_PASS, pp.judge_case(doc).verdict)

    def test_a_missing_rendered_mesh_on_the_start_ghost_fails_the_start_route(self):
        missing = [{"key": "a/b/dish", "mesh": "dish", "rendered": True, "nonVisual": None}]
        doc, _ = _state_case("ant--default--deployed--1",
                             structure_start={"missingOnGhost": missing, "extraOnGhost": []})
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_FAIL, cv.verdict)
        self.assertIn("start:missing-rendered:a/b/dish", cv.reasons)
        self.assertEqual(pp.VERDICT_PASS, cv.routes[0].verdict)

    def test_each_flag(self):
        cases = (
            ({"ghostEvent": "no-info"}, (), pp.VERDICT_WARN, "state-not-modelled:event:no-info"),
            ({"ghostStart": "pose-not-sampled"}, (), pp.VERDICT_WARN,
             "state-not-modelled:start:pose-not-sampled"),
            ({}, ("state-not-modelled:start:not-reached",), pp.VERDICT_WARN,
             "state-not-modelled:start:not-reached"),
            ({"events": []}, (), pp.VERDICT_WARN, "state-not-recorded"),
            ({}, ("state-not-recorded",), pp.VERDICT_WARN, "state-not-recorded"),
            ({"startFirstFrame": {"atTarget": False, "trackerDeg": None}}, (),
             pp.VERDICT_FAIL, "start-pose-not-first-frame"),
            ({}, ("start-pose-not-first-frame",), pp.VERDICT_FAIL, "start-pose-not-first-frame"),
        )
        for proof, written, verdict, flag in cases:
            with self.subTest(flag=flag, written=written):
                doc, _ = _state_case("ant--default--deployed--1", proof=proof, flags=written)
                cv = pp.judge_case(doc)
                self.assertEqual(verdict, cv.verdict)
                self.assertIn(flag, cv.state_flags)
                self.assertIn("flag:" + flag, cv.reasons)
        # A written flag and its derived twin are one flag.
        doc, _ = _state_case("ant--default--deployed--1", proof={"ghostEvent": "no-info"},
                             flags=("state-not-modelled:event:no-info",))
        self.assertEqual(1, pp.judge_case(doc).state_flags.count("state-not-modelled:event:no-info"))
        # A null (unmeasured) outcome derives nothing.
        doc, _ = _state_case("ant--default--deployed--1",
                             proof={"ghostEvent": None, "events": None,
                                    "startFirstFrame": {"atTarget": None, "trackerDeg": None}})
        self.assertEqual((), pp.judge_case(doc).state_flags)

    def test_a_flag_never_lowers_a_picture_fail(self):
        doc, _ = _state_case("ant--default--deployed--1", ghost=_shifted(),
                             proof={"ghostEvent": "no-info"})
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)

    def test_state_invisible_and_the_tags_are_report_only(self):
        doc, _ = _state_case("ant--default--deployed--1", stowed=_deployed(),
                             flags=("sun-tracker-first-frame:42.0",),
                             tags=("still-tracking", "context-hidden:1",
                                   "jettison-debris-hidden:2", "canopy-wobble:4.5"))
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_PASS, cv.verdict)
        self.assertEqual(("sun-tracker-first-frame:42.0", "state-invisible"), cv.state_flags)
        self.assertFalse(any(r.startswith("flag:") for r in cv.reasons))
        # A visible state is not state-invisible.
        doc, _ = _state_case("ant--default--deployed--1")
        self.assertNotIn("state-invisible", pp.judge_case(doc).state_flags)

    def test_the_context_cap_applies_per_route_and_a_depth_mask_caps_nothing(self):
        doc, _ = _state_case("gear--default--deployed--1", family="gear", ghost=_shifted(),
                             start=_shifted(), tags=(pp.TAG_CONTEXT_DEPENDENT,))
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_WARN, cv.verdict)
        self.assertIn("event:" + pp.REASON_CONTEXT_POSE, cv.reasons)
        self.assertIn("start:" + pp.REASON_CONTEXT_POSE, cv.reasons)
        # The depth-mask picture cap is gone (design 4.2 step 0: the capture repairs the real
        # mask), so a start-route picture fail beside a skipped mask stays a fail; the mask entry
        # itself is non-visual and adds no missing-rendered reason.
        mask = [{"key": "a/mask", "mesh": "m", "rendered": True, "nonVisual": "depth-mask"}]
        doc, _ = _state_case("bay--default--open--1", start=_shifted(),
                             structure_start={"missingOnGhost": mask, "extraOnGhost": []})
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_FAIL, cv.verdict)
        self.assertFalse(any("depth-mask" in r or "missing-rendered" in r for r in cv.reasons))

    def _air(self, rot=2.5, pos=0.0, scl=0.0, context="air", tilt=1.0, wobble=1.0,
             transform="canopy", tags=(), key="chute/canopy", arm=None, **extra):
        entry = {"key": key, "positionDeltaM": pos, "rotationDeltaDeg": rot, "scaleDeltaPct": scl}
        if arm != "absent":
            entry["canopyPivotDistanceM"] = arm
        structure = {"missingOnGhost": [], "extraOnGhost": [], "meshDiffers": [],
                     "renderedDiffers": [], "materialDiffers": [],
                     "transformDiffers": [entry]}
        structure.update(extra)
        doc, _ = _state_case("chute--default--semi--air--1", part="parachuteSingle",
                             family="parachute", state="semi", context=context,
                             ghost=_shifted(), structure=structure, tags=tags,
                             structure_start=fx.clone(structure),
                             proof={"canopy": {"tiltDeg": tilt, "wobbleDeg": wobble,
                                               "transform": transform}})
        return pp.judge_case(doc)

    def test_the_canopy_cap_on_an_air_case(self):
        cv = self._air()  # 2.5 <= 1.0 + 1.0 + 1.0
        self.assertEqual(pp.VERDICT_WARN, cv.verdict)
        self.assertIn("event:" + pp.REASON_CANOPY_AIRFLOW, cv.reasons)
        for label, kw in (("rotation over the bound", {"rot": 3.5}),
                          ("not an air case", {"context": "alone"}),
                          ("a position delta", {"pos": 0.01}),
                          ("a scale delta", {"scl": 5.0}),
                          ("no canopy angles", {"tilt": None}),
                          ("a mesh difference", {"meshDiffers": [{"key": "chute/canopy"}]}),
                          ("no transform difference and no measured turn",
                           {"transformDiffers": [], "tilt": 0.03, "wobble": 0.05})):
            with self.subTest(label):
                self.assertEqual(pp.VERDICT_FAIL, self._air(**kw).verdict)

    def test_the_canopy_cap_allows_the_arc_of_its_rotation_at_the_lever_arm(self):
        # PARTPARITY-CANOPY-CAP-LEVER-ARM shape 1 (ReStock): a renderer metres from the canopy
        # pivot moves with the turn. The entry turned 2.5 deg (+ the 0.5 deg tolerance = 3,
        # inside the bound 1 + 1 + 1 = 3); at d = 5 m the chord is 2 * 5 * sin(1.5 deg) =
        # 0.2617 m, plus the 1 mm tolerance.
        allowance = pp.canopy_position_allowance_m(
            {"canopyPivotDistanceM": 5.0, "rotationDeltaDeg": 2.5}, 3.0)
        self.assertAlmostEqual(0.001 + 10.0 * math.sin(math.radians(1.5)), allowance, places=9)
        # The turn never exceeds the cap's bound, and a canopy that did not turn gets the
        # tolerance's arc only.
        self.assertAlmostEqual(allowance, pp.canopy_position_allowance_m(
            {"canopyPivotDistanceM": 5.0, "rotationDeltaDeg": 40.0}, 3.0), places=12)
        self.assertAlmostEqual(0.001 + 10.0 * math.sin(math.radians(0.25)), pp.canopy_position_allowance_m(
            {"canopyPivotDistanceM": 5.0, "rotationDeltaDeg": 0.0}, 3.0), places=12)
        self.assertEqual(pp.VERDICT_WARN, self._air(pos=0.25, arm=5.0).verdict)
        self.assertEqual(pp.VERDICT_WARN, self._air(pos=allowance - 1e-6, arm=5.0).verdict)
        for label, kw in (
                ("just past the arc", {"pos": allowance + 1e-6, "arm": 5.0}),
                ("the arc of a short arm", {"pos": 0.25, "arm": 0.5}),
                ("no lever arm: the tolerance alone", {"pos": 0.25, "arm": None}),
                ("an old sidecar without the key", {"pos": 0.25, "arm": "absent"}),
                ("a negative arm", {"pos": 0.25, "arm": -5.0}),
                ("the arm does not lift the rotation bound", {"pos": 0.0, "rot": 3.5, "arm": 5.0}),
                ("the arm does not excuse a scale delta", {"pos": 0.1, "scl": 5.0, "arm": 5.0}),
                ("the arm does not excuse a mesh difference",
                 {"pos": 0.1, "arm": 5.0, "meshDiffers": [{"key": "chute/canopy"}]}),
                ("an arm on a non-canopy renderer", {"pos": 0.1, "arm": 5.0, "key": "chute/housing"}),
                ("a canopy moved without turning", {"pos": 0.25, "rot": 0.0, "arm": 5.0}),
                ("moved further than its own small turn sweeps", {"pos": 0.25, "rot": 0.6, "arm": 5.0})):
            with self.subTest(label):
                self.assertEqual(pp.VERDICT_FAIL, self._air(**kw).verdict)

    def test_a_clean_structure_is_a_sub_tolerance_canopy_turn(self):
        # PARTPARITY-CANOPY-CAP-LEVER-ARM shape 2 (stock): the turn stayed under the
        # structure's 0.5 deg rotation tolerance, so no entry exists; a measured turn of at
        # least CANOPY_MIN_TURN_DEG explains the picture, a canopy that did not turn does not,
        # and the cap's other conditions still hold.
        self.assertEqual(pp.VERDICT_WARN,
                         self._air(transformDiffers=[], tilt=0.08, wobble=0.49).verdict)
        self.assertEqual(pp.VERDICT_WARN,
                         self._air(transformDiffers=[], tilt=0.0, wobble=pp.CANOPY_MIN_TURN_DEG).verdict)
        for label, kw in (
                ("under the floor", {"tilt": 0.0, "wobble": 0.099}),
                ("a material difference", {"materialDiffers": [
                    {"key": "chute/canopy", "field": "mainTextures", "real": "a", "ghost": "b"}]}),
                ("a rendered difference", {"renderedDiffers": [
                    {"key": "chute/canopy", "field": "rendered", "real": "true", "ghost": "false"}]}),
                ("a missing rendered mesh", {"missingOnGhost": [
                    {"key": "chute/canopy", "mesh": "m", "rendered": True, "nonVisual": None}]}),
                ("a timeout capture", {"tags": ("canopy-wobble:3.1",)}),
                ("not an air case", {"context": "alone"})):
            with self.subTest(label):
                kw = dict(kw)
                kw.setdefault("tilt", 0.1)
                kw.setdefault("wobble", 0.4)
                self.assertEqual(pp.VERDICT_FAIL, self._air(transformDiffers=[], **kw).verdict)
        # No structure measured at all (a start ghost that was not built writes
        # structureStart null) is not a clean structure: never capped.
        cap = pp.CanopyCap(3.0, "canopy", 2.0)
        self.assertFalse(pp._canopy_cap_applies({}, cap))
        self.assertFalse(pp._canopy_cap_applies({"transformDiffers": None}, cap))
        self.assertTrue(pp._canopy_cap_applies({"transformDiffers": []}, cap))
        doc, _ = _state_case("chute--default--full--air--1", part="parachuteSingle",
                             family="parachute", state="full", context="air",
                             ghost=_shifted(), start=_shifted(), structure=None,
                             structure_start=None, flags=("ghost-not-built:start",),
                             proof={"canopy": {"tiltDeg": 1.0, "wobbleDeg": 1.0,
                                               "transform": "canopy"}})
        doc["structure"] = None
        doc["structureStart"] = None
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_FAIL, cv.verdict)
        self.assertFalse(any(pp.REASON_CANOPY_AIRFLOW in r for r in cv.reasons))

    def test_the_structure_tolerances_are_the_csharp_ones(self):
        path = os.path.join(CS_DIR, "PartParityStructure.cs")
        with open(path, encoding="utf-8") as fh:
            text = _strip_cs_comments(fh.read())
        for name, mirror in (("PositionToleranceM", pp.STRUCTURE_POSITION_TOLERANCE_M),
                             ("RotationToleranceDeg", pp.STRUCTURE_ROTATION_TOLERANCE_DEG),
                             ("ScaleTolerancePct", pp.STRUCTURE_SCALE_TOLERANCE_PCT)):
            with self.subTest(name):
                m = re.search(r"const double %s\s*=\s*([0-9.]+)\s*;" % name, text)
                self.assertIsNotNone(m, "%s not found in %s" % (name, path))
                self.assertEqual(float(m.group(1)), mirror)
        # The floor sits under the tolerance: a clean structure means every canopy renderer
        # turned less than the tolerance, so a floor over it could never be met.
        self.assertLess(pp.CANOPY_MIN_TURN_DEG, pp.STRUCTURE_ROTATION_TOLERANCE_DEG)
        # The C# key test splits the same way: a path segment equal to the canopy name, the
        # #k suffix dropped (PartParityStructure.IsCanopyRendererKey).
        self.assertIn("IndexOf('#')", text)
        self.assertIn("Split('/')", text)
        self.assertIn('M("canopyPivotDistanceM", Num(t.CanopyPivotDistanceM))',
                      self._json_source())

    def _json_source(self):
        with open(os.path.join(CS_DIR, "PartParityJson.cs"), encoding="utf-8") as fh:
            return fh.read()

    def test_the_canopy_cap_is_limited_to_the_canopy_and_a_settled_capture(self):
        # Fix 3 of the PR #2766 review: the cap was too wide against D.4.
        self.assertEqual(pp.VERDICT_WARN, self._air(key="model/canopy/mesh#1").verdict)
        housing = [{"key": "chute/canopy", "positionDeltaM": 0.0, "rotationDeltaDeg": 2.5,
                    "scaleDeltaPct": 0.0},
                   {"key": "chute/housing", "positionDeltaM": 0.0, "rotationDeltaDeg": 2.5,
                    "scaleDeltaPct": 0.0}]
        for label, kw in (
                ("a non-canopy renderer rotated too", {"transformDiffers": housing}),
                ("only a non-canopy renderer", {"key": "chute/housing"}),
                ("a canopy-like name is not the canopy", {"key": "chute/canopyCover"}),
                ("a canopy material differs", {"materialDiffers": [
                    {"key": "chute/canopy", "field": "mainTextures", "real": "red",
                     "ghost": "white"}]}),
                ("no canopy transform named", {"transform": None}),
                ("tilt + wobble at the window: a timeout capture", {"tilt": 1.5, "wobble": 1.5,
                                                                   "rot": 1.0}),
                ("a timeout capture tagged canopy-wobble", {"tags": ("canopy-wobble:2.0",)}),
                ("a huge tilt", {"tilt": 85.0, "wobble": 5.0, "rot": 40.0})):
            with self.subTest(label):
                self.assertEqual(pp.VERDICT_FAIL, self._air(**kw).verdict)
        # The bound stays under the ceiling: 1.4 + 1.5 + 1 = 3.9 <= 4.0.
        self.assertEqual(pp.VERDICT_WARN, self._air(tilt=1.4, wobble=1.5, rot=3.85).verdict)
        self.assertEqual(pp.VERDICT_FAIL, self._air(tilt=1.4, wobble=1.5, rot=3.95).verdict)
        self.assertEqual(4.0, pp.CANOPY_ROTATION_CEILING_DEG)
        self.assertTrue(pp.is_canopy_renderer_key("a/canopy", "canopy"))
        self.assertTrue(pp.is_canopy_renderer_key("a/canopy/b#2", "canopy"))
        self.assertFalse(pp.is_canopy_renderer_key("a/canopy2/b", "canopy"))
        self.assertFalse(pp.is_canopy_renderer_key("a/b", ""))

    def test_the_canopy_window_is_the_csharp_one(self):
        path = os.path.join(CS_DIR, "PartParityStateRules.cs")
        with open(path, encoding="utf-8") as fh:
            text = _strip_cs_comments(fh.read())
        m = re.search(r"const double CanopyWindowDeg\s*=\s*([0-9.]+)\s*;", text)
        self.assertIsNotNone(m, "CanopyWindowDeg not found in %s" % path)
        self.assertEqual(float(m.group(1)), pp.CANOPY_WINDOW_DEG)

    def test_an_ok_case_whose_press_proof_says_not_reached_is_an_error(self):
        # Fix 2 of the PR #2766 review: setup ok but the proof contradicts it.
        same = dict(real=_stowed(), ghost=_stowed(), start=_stowed())
        for label, kw, needle in (
                ("reached false", {"proof": {"reached": False, "events": []}}, "reached=False"),
                ("reached null", {"proof": {"reached": None}}, "reached=None"),
                ("threw", {"proof": {"actionResult": "threw"}}, "actionResult=threw"),
                ("refused", {"proof": {"actionResult": "refused", "reached": False}},
                 "actionResult=refused"),
                ("action null on a state case", {"proof": {"action": None}},
                 "stateProof.action=null"),
                ("still-animating, not reached", {"status": pp.SETUP_STILL_ANIMATING,
                                                  "proof": {"reached": False}}, "reached=False")):
            with self.subTest(label):
                doc, _ = _state_case("ant--default--deployed--1", **dict(same, **kw))
                cv = pp.judge_case(doc)
                self.assertEqual(pp.VERDICT_ERROR, cv.verdict)
                self.assertIn(needle, cv.reasons[0])
                self.assertTrue(cv.reasons[0].startswith("press-proof:"))
        doc, _ = _state_case("ant--default--deployed--1")
        doc["stateProof"] = None
        self.assertIn("no stateProof", pp.press_proof_problem(doc))
        # A recorded press fault is not a contradiction; nor is a stowed case.
        doc, _ = _state_case("ant--default--deployed--1", status=pp.SETUP_ACTION_FAILED,
                             with_views=False, proof={"actionResult": "missing", "reached": False})
        self.assertIsNone(pp.press_proof_problem(doc))
        self.assertIsNone(pp.press_proof_problem(_load("decoupler.2--basic--6fabf1e2.part.json")))

    def test_only_a_reached_stacked_stowed_proof_may_skip_the_press(self):
        # Re-review note 1: the no-press exception is the stowed context shape only (the
        # stacked shroud, and since S8 FGV's intact cases, design D.1).
        for label, mutate in (
                ("context alone", lambda d: d.__setitem__("context", "alone")),
                ("context air", lambda d: d.__setitem__("context", "air")),
                ("context fgv word", lambda d: d.__setitem__("context", "fgvx-1")),
                ("not reached", lambda d: d["stateProof"].__setitem__("reached", False)),
                ("reached null", lambda d: d["stateProof"].__setitem__("reached", None))):
            with self.subTest(label):
                doc, _ = _stacked_stowed_case("liquidengine2--default--stowed--stacked--1")
                mutate(doc)
                self.assertIn("only a reached stowed context case", pp.press_proof_problem(doc))
                self.assertEqual(pp.VERDICT_ERROR, pp.judge_case(doc).verdict)

    def test_a_reached_fgv_intact_case_may_skip_the_press(self):
        for context in pp.FAIRING_CONTEXTS:
            with self.subTest(context):
                doc, _ = _stacked_stowed_case("fairingsize1--default--stowed--x--1")
                doc["context"] = context
                self.assertIsNone(pp.press_proof_problem(doc))

    def test_a_canopy_rotation_is_judged_by_its_size(self):
        # Re-review note 3: a negative delta is a rotation of that size, NaN is refused.
        self.assertEqual(pp.VERDICT_WARN, self._air(rot=-2.5).verdict)
        self.assertEqual(pp.VERDICT_FAIL, self._air(rot=-40.0).verdict)
        self.assertEqual(pp.VERDICT_FAIL, self._air(rot=float("nan")).verdict)

    def test_a_canopy_wobble_flag_refuses_the_cap_too(self):
        # Re-review note 4: the timeout marker may come in flags as well as tags.
        doc_cap = self._air()
        self.assertEqual(pp.VERDICT_WARN, doc_cap.verdict)
        structure = {"missingOnGhost": [], "extraOnGhost": [], "meshDiffers": [],
                     "renderedDiffers": [], "materialDiffers": [],
                     "transformDiffers": [{"key": "chute/canopy", "positionDeltaM": 0.0,
                                           "rotationDeltaDeg": 2.5, "scaleDeltaPct": 0.0}]}
        doc, _ = _state_case("chute--default--semi--air--1", part="parachuteSingle",
                             family="parachute", state="semi", context="air",
                             ghost=_shifted(), structure=structure,
                             structure_start=fx.clone(structure),
                             flags=("canopy-wobble:2.0",),
                             proof={"canopy": {"tiltDeg": 1.0, "wobbleDeg": 1.0,
                                               "transform": "canopy"}})
        self.assertIsNone(pp.canopy_cap_for(doc))
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)

    def test_the_stacked_stowed_context_case_needs_no_press(self):
        doc, _ = _stacked_stowed_case("liquidengine2--default--stowed--stacked--1")
        self.assertIsNone(pp.press_proof_problem(doc))
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_PASS, cv.verdict)
        self.assertEqual((), cv.routes)
        self.assertIsNone(cv.state)

    def test_a_state_case_without_start_blocks_is_an_error(self):
        doc, _ = _state_case("ant--default--deployed--1")
        for v in doc["views"]:
            v["start"] = None
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_ERROR, cv.verdict)
        self.assertIn("start:no-views", cv.reasons)

    def test_a_press_fault_is_an_error_case(self):
        doc, _ = _state_case("ant--default--deployed--1", status=pp.SETUP_ACTION_FAILED,
                             detail="missing", with_views=False,
                             proof={"actionResult": "missing", "reached": False})
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_ERROR, cv.verdict)
        self.assertEqual("setup:action-failed", cv.reasons[0])

    def test_a_stowed_case_keeps_its_pre_p6_verdict_document(self):
        doc = _load("decoupler.2--basic--6fabf1e2.part.json")
        cv = pp.judge_case(doc)
        self.assertEqual((), cv.routes)
        self.assertIsNone(cv.state)
        self.assertEqual({"caseId", "part", "skin", "source", "verdict", "reasons",
                          "worstView", "maxShapeBlobPx", "maxShapeBlobPct",
                          "maxColorBlobPx", "setupStatus"}, set(cv.to_dict()))


class NoiseCapTests(unittest.TestCase):
    """The instrument-noise rules of design D.6 (owner decision 2026-12-11): the sun tracker
    cap, the spin cap and the light stock does not show. Each one quiets only the noise it
    names; the negative cells keep a ghost defect beside it red."""

    # -- sun trackers (PARTPARITY-SUN-TRACKER-RESIDUAL) --

    def _sun(self, target=60.0, event=60.8, rots=(0.8, 0.8), pos=0.0, scl=0.0, tags=(),
             keys=None, ghost=None, **extra):
        keys = keys or ["panel/pivot/panel%d" % i for i in range(len(rots))]
        entries = [{"key": k, "positionDeltaM": pos, "rotationDeltaDeg": r, "scaleDeltaPct": scl}
                   for k, r in zip(keys, rots)]
        structure = {"missingOnGhost": [], "extraOnGhost": [], "meshDiffers": [],
                     "renderedDiffers": [], "materialDiffers": [], "transformDiffers": entries}
        structure.update(extra)
        doc, _ = _state_case("solarpanels3--default--deployed--1", part="solarPanels3",
                             ghost=ghost or _shifted(), start=_shifted(), structure=structure,
                             structure_start=fx.clone(structure), tags=tags,
                             proof={"sunTracker": {"targetDeg": target, "eventDeg": event,
                                                   "startFirstFrameDeg": None}})
        return doc

    def test_a_residual_tracker_turn_is_not_judged(self):
        doc = self._sun()
        cap = pp.sun_tracker_cap_for(doc)
        self.assertAlmostEqual(0.8, cap.residual_deg, places=9)
        self.assertAlmostEqual(0.8 + pp.STRUCTURE_ROTATION_TOLERANCE_DEG, cap.bound_deg, places=9)
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_PASS, cv.verdict)
        self.assertIn("event:" + pp.REASON_SUN_TRACKER_RESIDUAL, cv.reasons)
        self.assertIn("start:" + pp.REASON_SUN_TRACKER_RESIDUAL, cv.reasons)
        self.assertEqual([], pp.fail_reasons(cv))
        # A panel far from the pivot moves by the chord of its turn; a clean structure with a
        # measured residual explains the picture alone.
        allowance = pp.sun_tracker_position_allowance_m(0.8, cap.bound_deg)
        self.assertAlmostEqual(0.001 + 20.0 * math.sin(math.radians(1.3) / 2.0), allowance, places=9)
        self.assertEqual(pp.VERDICT_PASS, pp.judge_case(self._sun(pos=allowance - 1e-6)).verdict)
        self.assertEqual(pp.VERDICT_PASS, pp.judge_case(self._sun(rots=())).verdict)

    def test_the_sun_tracker_cap_refuses_everything_but_the_residual(self):
        allowance = pp.sun_tracker_position_allowance_m(0.8, 1.3)
        for label, kw in (
                ("still slewing at the cap", {"tags": (pp.TAG_STILL_TRACKING,)}),
                ("a residual over the still rule", {"event": 61.0, "rots": (1.0, 1.0)}),
                ("no measured angles", {"event": None}),
                ("a rotation over the bound", {"rots": (1.4, 1.4)}),
                ("not one rigid turn", {"rots": (0.1, 0.8)}),
                ("a scale delta", {"scl": 5.0}),
                ("a move past the arc", {"pos": allowance + 1e-3}),
                ("a mesh difference", {"meshDiffers": [{"key": "panel/pivot/panel0"}]}),
                ("a material difference", {"materialDiffers": [{"key": "panel/base"}]}),
                ("clean structure, a residual too small to explain it",
                 {"event": 60.05, "rots": ()})):
            with self.subTest(label):
                cv = pp.judge_case(self._sun(**kw))
                self.assertEqual(pp.VERDICT_FAIL, cv.verdict)
                self.assertNotIn("event:" + pp.REASON_SUN_TRACKER_RESIDUAL, cv.reasons)
        # A missing rendered mesh still raises the route after the cap.
        missing = [{"key": "panel/pivot/panel0", "mesh": "p", "rendered": True, "nonVisual": None}]
        cv = pp.judge_case(self._sun(missingOnGhost=missing))
        self.assertEqual(pp.VERDICT_FAIL, cv.verdict)
        self.assertIn("event:missing-rendered:panel/pivot/panel0", cv.reasons)
        # A stowed case and a case with no tracker have no cap.
        self.assertIsNone(pp.sun_tracker_cap_for(_load("decoupler.2--basic--6fabf1e2.part.json")))
        self.assertIsNone(pp.sun_tracker_cap_for(_state_case("ant--default--deployed--1")[0]))

    def test_the_sun_tracker_window_is_the_csharp_still_rule(self):
        path = os.path.join(CS_DIR, "PartParityStateRules.cs")
        with open(path, encoding="utf-8") as fh:
            text = _strip_cs_comments(fh.read())
        m = re.search(r"const double SunTrackerRemainingDeg\s*=\s*([0-9.]+)\s*;", text)
        self.assertIsNotNone(m, "SunTrackerRemainingDeg not found in %s" % path)
        self.assertEqual(float(m.group(1)), pp.SUN_TRACKER_REMAINING_DEG)

    # -- spinning loops (PARTPARITY-SPIN-PHASE) --

    def _scanner(self, part="OrbitalScanner", entries=None, proof=None, **extra):
        if entries is None:
            entries = [{"key": "model/Scanner_Body", "positionDeltaM": 0.0,
                        "rotationDeltaDeg": 125.0, "scaleDeltaPct": 0.0},
                       {"key": "model/Scanner_Body/dish#2", "positionDeltaM": 0.12,
                        "rotationDeltaDeg": 125.0, "scaleDeltaPct": 0.0}]
        structure = {"missingOnGhost": [], "extraOnGhost": [], "meshDiffers": [],
                     "renderedDiffers": [], "materialDiffers": [], "transformDiffers": entries}
        structure.update(extra)
        doc, _ = _state_case("orbitalscanner--size0--deployed--1", part=part,
                             family="animation-group", ghost=_shifted(), start=_shifted(),
                             structure=structure, structure_start=fx.clone(structure),
                             proof=proof)
        return doc

    def test_a_spinning_subtree_is_not_judged_on_a_still(self):
        cv = pp.judge_case(self._scanner())
        self.assertEqual(pp.VERDICT_PASS, cv.verdict)
        self.assertIn("event:" + pp.REASON_SPIN_PHASE, cv.reasons)
        self.assertIn("start:" + pp.REASON_SPIN_PHASE, cv.reasons)
        self.assertEqual([], pp.fail_reasons(cv))
        # The Goliath's fan, on an FX case's body routes.
        fan = [{"key": "turbofan/FanBlades/blade#3", "positionDeltaM": 0.4,
                "rotationDeltaDeg": 70.0, "scaleDeltaPct": 0.0},
               {"key": "turbofan/FanCone", "positionDeltaM": 0.0, "rotationDeltaDeg": 70.0,
                "scaleDeltaPct": 0.0}]
        structure = {"missingOnGhost": [], "extraOnGhost": [], "meshDiffers": [],
                     "renderedDiffers": [], "materialDiffers": [], "transformDiffers": fan}
        doc, _, _ = _fx_case("turbofansize2--default--burn-full--air--1", part="turboFanSize2",
                             context="air", ghost=_shifted(),
                             structure_start=fx.clone(structure))
        doc["structure"] = structure
        cv = pp.judge_case(doc)
        self.assertIn("event:" + pp.REASON_SPIN_PHASE, cv.reasons)
        self.assertEqual(pp.VERDICT_PASS, cv.routes[0].verdict)

    def test_the_stock_scanner_spins_under_its_own_name(self):
        # PP-3 2026-12-11: the stock M4435 turns `model/scanner/scanner`; its still parent
        # carries the same name, so only the inner one may excuse a picture.
        spin = {"key": "model/scanner/scanner", "positionDeltaM": 0.0,
                "rotationDeltaDeg": 40.8, "scaleDeltaPct": 0.0}
        cv = pp.judge_case(self._scanner(entries=[spin]))
        self.assertEqual(pp.VERDICT_PASS, cv.verdict)
        self.assertIn("event:" + pp.REASON_SPIN_PHASE, cv.reasons)
        for key in ("model/scanner", "model/scanner/base"):
            with self.subTest(key=key):
                cv = pp.judge_case(self._scanner(entries=[spin, dict(spin, key=key)]))
                self.assertEqual(pp.VERDICT_FAIL, cv.verdict)

    def test_the_rest_of_a_spinning_part_is_still_judged(self):
        spin = {"key": "model/Scanner_Body", "positionDeltaM": 0.0, "rotationDeltaDeg": 90.0,
                "scaleDeltaPct": 0.0}
        for label, kw in (
                ("not a spinning part", {"part": "longAntenna"}),
                ("a renderer outside the spin moved",
                 {"entries": [spin, {"key": "model/base", "positionDeltaM": 0.05,
                                     "rotationDeltaDeg": 0.0, "scaleDeltaPct": 0.0}]}),
                ("a name that only starts like the spin transform",
                 {"entries": [{"key": "model/Scanner_Body2", "positionDeltaM": 0.0,
                               "rotationDeltaDeg": 90.0, "scaleDeltaPct": 0.0}]}),
                ("a spin renderer moved without turning",
                 {"entries": [{"key": "model/Scanner_Body/dish", "positionDeltaM": 0.3,
                               "rotationDeltaDeg": 0.0, "scaleDeltaPct": 0.0}]}),
                ("a scale delta", {"entries": [dict(spin, scaleDeltaPct=5.0)]}),
                ("no transform difference to explain the picture", {"entries": []}),
                ("a mesh difference", {"meshDiffers": [{"key": "model/Scanner_Body"}]}),
                ("the ghost runs no loop",
                 {"proof": {"ghostEvent": "no-info", "ghostStart": "no-info"}})):
            with self.subTest(label):
                cv = pp.judge_case(self._scanner(**kw))
                self.assertEqual(pp.VERDICT_FAIL, cv.verdict)
                self.assertNotIn("event:" + pp.REASON_SPIN_PHASE, cv.reasons)
        missing = [{"key": "model/Scanner_Body/dish", "mesh": "d", "rendered": True,
                    "nonVisual": None}]
        cv = pp.judge_case(self._scanner(missingOnGhost=missing))
        self.assertEqual(pp.VERDICT_FAIL, cv.verdict)
        self.assertIn("event:missing-rendered:model/Scanner_Body/dish", cv.reasons)
        # Only the route whose ghost runs the loop is capped.
        cv = pp.judge_case(self._scanner(proof={"ghostStart": "not-reached"}))
        self.assertEqual((pp.VERDICT_PASS, pp.VERDICT_FAIL),
                         (cv.routes[0].verdict, cv.routes[1].verdict))

    def test_the_usi_fans_and_propellers_spin_too(self):
        # PP-77 2026-12-25: the picture differed by the blades' angle alone.
        for part, key in (("FTT.DuctedFan.Jumbo", "model/VTOLRCS/RotoTop/PropBody/TopBlades"),
                          ("LFKA.Jet.PropFan.02", "model/tailMount/tailMountProps2/tailMountDisc2"),
                          ("KA.Jet.Radial.01", "model/Ka-RadialAir/exhaustBlades2"),
                          ("MiniSub.Engine", "model/SubEngine/Pivot/Cowling/Blades")):
            with self.subTest(part):
                spin = {"key": key, "positionDeltaM": 0.0, "rotationDeltaDeg": 60.0,
                        "scaleDeltaPct": 0.0}
                cv = pp.judge_case(self._scanner(part=part, entries=[spin]))
                self.assertEqual(pp.VERDICT_PASS, cv.verdict)
                self.assertIn("event:" + pp.REASON_SPIN_PHASE, cv.reasons)
                # Blades on one side and the disc on the other is a difference of its own.
                cv = pp.judge_case(self._scanner(part=part, entries=[spin],
                                                 renderedDiffers=[{"key": key}]))
                self.assertEqual(pp.VERDICT_FAIL, cv.verdict)

    def test_the_usi_scanner_and_habitat_ring_turn_while_they_are_out(self):
        # PP-67 2026-12-29: every renderer of the ring turned by one angle about its hub, 68.4 deg
        # at the event and 119.1 at the start; the scanner's head turned on its boom.
        ring = "model/UmbraSpaceIndustries/MKS/Assets/HabRing/HabRing"
        boom = "model/UmbraSpaceIndustries/KarbonitePlus/Assets/KA_Scanner_01/portScan/scannerBoom05"
        for part, keys, still in (
                ("Tundra.HabRing", (ring, ring + "/Empty/Tube1_003", ring + "/Ring"),
                 "model/UmbraSpaceIndustries/MKS/Assets/HabRing/base"),
                ("KA.Scanner.01", (boom + "/scannerBoom06", boom + "/scannerBoom06/scannerSensor01"), boom)):
            with self.subTest(part):
                turned = [{"key": k, "positionDeltaM": 0.0, "rotationDeltaDeg": 68.4,
                           "scaleDeltaPct": 0.0} for k in keys]
                cv = pp.judge_case(self._scanner(part=part, entries=turned))
                self.assertEqual(pp.VERDICT_PASS, cv.verdict)
                self.assertIn("event:" + pp.REASON_SPIN_PHASE, cv.reasons)
                self.assertIn("start:" + pp.REASON_SPIN_PHASE, cv.reasons)
                # Another size (a ring half folded) or a still piece that turned stays a fail.
                for bad in (dict(turned[-1], scaleDeltaPct=20.0), dict(turned[0], key=still)):
                    cv = pp.judge_case(self._scanner(part=part, entries=turned + [bad]))
                    self.assertEqual(pp.VERDICT_FAIL, cv.verdict)

    def test_the_aircraft_expansion_propellers_spin_too(self):
        # PP-127 2026-12-28. Every propeller and rotor of the mod, by a renderer that spins.
        parts = sorted(p for p in pp.SPIN_TRANSFORMS if p.startswith("kax"))
        self.assertEqual(11, len(parts))
        self.assertNotIn("kaxjumpjet", parts)
        for part, key, still in (
                ("KAXkueyEngine", "model/KH1Kuey/Collective/geo_rotorBlur", "model/KH1Kuey/geo_engineBase"),
                ("KAXkueyTailRotor", "model/kueyTailRotor/geo_rotorBlur",
                 "model/kueyTailRotor/tailRotor_grp/geo_rotorHead"),
                ("KAXradialprop", "model/D25Radial/geo_propBlur", "model/D25Radial/geo_body"),
                ("KAXsportprop", "model/A7AeroSport/Prop/blade1", "model/A7AeroSport/geo_sportCowling"),
                ("KAXVintagePropelatorS", "model/crankcase/Disk", "model/crankcase/BarrelCylH")):
            with self.subTest(part):
                spin = {"key": key, "positionDeltaM": 0.0, "rotationDeltaDeg": 60.0,
                        "scaleDeltaPct": 0.0}
                cv = pp.judge_case(self._scanner(part=part, entries=[spin]))
                self.assertEqual(pp.VERDICT_PASS, cv.verdict)
                self.assertIn("event:" + pp.REASON_SPIN_PHASE, cv.reasons)
                # A still piece that turned, or a blade one side does not draw, stays a fail.
                for kw in ({"entries": [spin, dict(spin, key=still)]},
                           {"entries": [spin], "renderedDiffers": [{"key": key}]}):
                    self.assertEqual(pp.VERDICT_FAIL,
                                     pp.judge_case(self._scanner(part=part, **kw)).verdict)

    # -- lights stock does not show (PARTPARITY-STOCK-INVISIBLE-LIGHT-READBACK) --

    def _lit(self, family="cabin-light", event="no-info", start="no-info", ghost=None,
             stowed=None, fx_block=False):
        doc, _ = _state_case("kv1pod--default--lit--1", part="kv1Pod", family=family,
                             state="lit", ghost=ghost, stowed=stowed or _deployed(),
                             proof={"ghostEvent": event, "ghostStart": start,
                                    "startFirstFrame": {"atTarget": start == "applied",
                                                        "trackerDeg": None}})
        if fx_block:
            doc["fx"] = {"family": "light"}
        return doc

    def test_a_light_stock_does_not_show_is_not_applicable(self):
        doc = self._lit()
        self.assertEqual(("event", "start"), pp.light_not_shown_routes(doc))
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_PASS, cv.verdict)
        self.assertEqual(("light-not-shown:event", "light-not-shown:start", "state-invisible"),
                         cv.state_flags)
        self.assertFalse(any(r.startswith("flag:") for r in cv.reasons))
        self.assertEqual([], pp.qualitative_differences(doc))
        self.assertEqual([], pp.fail_reasons(cv))
        self.assertIsNone(pp.state_flag_floor("light-not-shown:event"))
        # The family "light" too, and one route alone.
        self.assertEqual(("event", "start"), pp.light_not_shown_routes(self._lit(family="light")))
        cv = pp.judge_case(self._lit(start="applied"))
        self.assertEqual(("light-not-shown:event", "state-invisible"), cv.state_flags)

    def test_a_light_flag_stands_wherever_the_light_could_show(self):
        # The lit real part differs from the event ghost: that route's flag stands.
        doc = self._lit(ghost=_shifted())
        self.assertEqual(("start",), pp.light_not_shown_routes(doc))
        self.assertIn("state-not-modelled:event:no-info", pp.state_flags(doc))
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)
        for label, kw in (
                ("the light shows on the real part", {"stowed": _stowed()}),
                ("not a light family", {"family": "deployable"}),
                ("an FX light case", {"fx_block": True})):
            with self.subTest(label):
                doc = self._lit(**kw)
                self.assertEqual((), pp.light_not_shown_routes(doc))
                self.assertIn("state-not-modelled:event:no-info", pp.state_flags(doc))
                self.assertTrue(any(f.group.startswith(pp.GROUP_FLAG_PREFIX + "state-not-modelled")
                                    for f in pp.qualitative_differences(doc)))
        # Another outcome than no-info is never this rule's.
        doc = self._lit(event="not-reached", start="not-reached")
        self.assertEqual((), pp.light_not_shown_routes(doc))
        self.assertIn("start-pose-not-first-frame", pp.state_flags(doc))

    # -- engines without exhaust (SXT's propellers) --

    def _propeller(self, event="no-info", start="no-info", real=None, count=0.0, missing=(),
                   ignited=True, **kw):
        doc, _, _ = _fx_case("sxtprop--default--burn-full--1", part="SXTTinyprop",
                             real=real or NO_FX,
                             proof={"ghostEvent": event, "ghostStart": start,
                                    "startFirstFrame": {"atTarget": start == "applied",
                                                        "trackerDeg": None}}, **kw)
        settled = {"signal": "coverage", "settled": True, "waitS": 1.0}
        side = {"count": count}
        doc["fx"].update({"drive": {"ignited": ignited},
                          "plateau": {"real": settled, "ghost": settled, "ghostStart": settled},
                          "particles": {"real": side, "ghost": side, "ghostStart": side}})
        doc["fx"]["structure"]["fxMissingOnGhost"] = list(missing)
        return doc

    def test_an_engine_without_exhaust_is_not_applicable(self):
        doc = self._propeller()
        self.assertEqual(("event", "start"), pp.no_exhaust_routes(doc))
        flags = pp.state_flags(doc)
        self.assertIn("no-exhaust:event", flags)
        self.assertIn("no-exhaust:start", flags)
        self.assertNotIn("start-pose-not-first-frame", flags)
        self.assertFalse(any(f.startswith("state-not-modelled") for f in flags))
        self.assertEqual([], pp.qualitative_differences(doc))
        self.assertIsNone(pp.state_flag_floor("no-exhaust:event"))
        self.assertEqual(pp.VERDICT_PASS, pp.judge_case(doc).verdict)
        # Its blades are still judged by the body pictures.
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(self._propeller(ghost=_shifted())).verdict)
        # Stock's flameout sparks are held by a running engine and shown by a dead one.
        sparks = [{"key": "fx_exhaustSparks_flameout<FTT.DuctedFan.Jumbo (x)", "rendered": False},
                  {"key": "SparksBurst<fx_exhaustSparks_flameout", "rendered": False}]
        self.assertEqual(("event", "start"),
                         pp.no_exhaust_routes(self._propeller(missing=sparks)))

    def test_assets_no_running_engine_plays_do_not_count(self):
        root = "KCLV.X (PartParity kclv.x--default--burn-full--1)"
        puff = {"key": "fx_gasBurst_white<" + root, "rendered": False}
        flame = {"key": "fx_exhaustFlame_yellow_tiny<" + root, "rendered": False}
        doc = self._propeller(missing=[puff])
        self.assertEqual(("event", "start"), pp.no_exhaust_routes(doc))
        self.assertEqual(pp.VERDICT_PASS, pp.judge_case(doc).verdict)
        # A part-level flame: ModuleEnginesFX never plays it, the plain ModuleEngines does.
        for module, routes in (("ModuleEnginesFX", ("event", "start")), ("ModuleEngines", ())):
            doc = self._propeller(missing=[flame])
            doc["fx"]["module"] = module
            self.assertEqual(routes, pp.no_exhaust_routes(doc), module)
        # Under a nozzle it is an EFFECTS entry, and a puff that shows is one the ghost lacks.
        for entry in ({"key": "fx_exhaustFlame_yellow_tiny<thrustTransform", "rendered": False},
                      dict(puff, rendered=True)):
            doc = self._propeller(missing=[entry])
            doc["fx"]["module"] = "ModuleEnginesFX"
            self.assertEqual((), pp.no_exhaust_routes(doc))

    def test_a_propeller_without_exhaust_keeps_its_spin_cap(self):
        def structure():
            return {"missingOnGhost": [], "extraOnGhost": [], "meshDiffers": [],
                    "renderedDiffers": [], "materialDiffers": [], "transformDiffers": [
                        {"key": "model/TU95ENGINE/%s" % k, "positionDeltaM": 0.0,
                         "rotationDeltaDeg": 123.5, "scaleDeltaPct": 0.0}
                        for k in ("propHub/prop/bladeB", "propHub1/prop1")]}
        doc = self._propeller(ghost=_shifted(), structure_start=structure())
        doc["structure"] = structure()
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)
        doc["part"] = "SXTNK12M"
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_PASS, cv.verdict)
        self.assertIn("event:" + pp.REASON_SPIN_PHASE, cv.reasons)
        # A ghost whose blades stand still draws no disc: the renderers differ, no cap.
        doc["structure"]["renderedDiffers"] = [
            {"key": "model/TU95ENGINE/propHub/propBlur", "real": True, "ghost": False}]
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)

    def test_an_engine_flag_stands_wherever_an_exhaust_could_show(self):
        asset = {"key": "shockExhaust_blue<thrustTransform", "rendered": False}
        for label, kw in (
                ("the real engine draws a flame", {"real": REAL_FX, "event": "no-info"}),
                ("the real engine emits", {"count": 3.0}),
                ("the real part holds an effect the ghost lacks", {"missing": [asset]}),
                ("flameout sparks that show", {"missing": [
                    {"key": "SparksBurst<fx_exhaustSparks_flameout", "rendered": True}]}),
                ("the engine did not light", {"ignited": False}),
                ("another outcome", {"event": "not-reached", "start": "not-reached"})):
            with self.subTest(label):
                doc = self._propeller(**kw)
                self.assertEqual((), pp.no_exhaust_routes(doc))
                self.assertIn("start-pose-not-first-frame", pp.state_flags(doc))
                self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)


class StateRecomputeTests(unittest.TestCase):
    """The four-row recompute and the stowedRef key subset (design D.6)."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="pp-state-recompute-")

    def tearDown(self):
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _written(self, **kw):
        doc, masks = _state_case("ant--default--deployed--1", **kw)
        _write_state_case(self.tmp, doc, masks)
        atlas = gui_mirror.read_png(os.path.join(self.tmp, doc["atlas"]["file"]))
        return doc, atlas

    def test_a_state_atlas_recomputes_clean_on_every_row(self):
        for kw in ({}, {"ghost": _shifted()}, {"start": _shifted()},
                   {"stowed": _deployed()}, {"stowed": fx.empty_mask(STILE)}):
            with self.subTest(kw=sorted(kw)):
                doc, atlas = self._written(**kw)
                self.assertEqual([], pp.recompute_case(doc, atlas))

    def test_a_mutated_number_on_each_row_is_a_mismatch(self):
        doc, atlas = self._written()
        for label, mutate, needle in (
                ("row 1", lambda d: d["views"][0].__setitem__("realPx", 1), "side-a.realPx"),
                ("row 2", lambda d: d["views"][1]["start"].__setitem__("ghostPx", 3),
                 "side-b/start.ghostPx"),
                ("row 2 iou", lambda d: d["views"][1]["start"].__setitem__("iou", 0.5),
                 "side-b/start.iou"),
                ("row 3", lambda d: d["views"][2]["stowedRef"].__setitem__("ghostOnlyBlobPx", 9),
                 "top/stowedRef.ghostOnlyBlobPx")):
            with self.subTest(label):
                d = fx.clone(doc)
                mutate(d)
                diffs = pp.recompute_case(d, atlas)
                self.assertTrue(any(needle in x for x in diffs), diffs)
        # A stowedRef percentage is checked against the box area the view's other
        # non-zero blobs imply (here the event route's, its ghost shifted).
        doc, atlas = self._written(ghost=_shifted())
        self.assertEqual([], pp.recompute_case(doc, atlas))
        d = fx.clone(doc)
        d["views"][3]["stowedRef"]["realOnlyBlobPct"] = 1.0
        self.assertTrue(any("bottom.stowedRef" in x for x in pp.recompute_case(d, atlas)))

    def test_a_flipped_pixel_on_each_row_is_a_mismatch(self):
        doc, (w, h, bpp, px) = self._written()
        for row, needle in ((1, "side-a.ghostPx"), (2, "side-a/start.ghostPx"),
                            (3, "side-a/stowedRef.ghostPx")):
            with self.subTest(row=row):
                buf = bytearray(px)
                buf[((row * STILE) * w + 0) * 4 + 3] = 255  # top-left pixel of the row
                diffs = pp.recompute_case(doc, (w, h, bpp, bytes(buf)))
                self.assertTrue(any(needle in x for x in diffs), diffs)

    def test_a_missing_block_or_key_is_a_mismatch(self):
        doc, atlas = self._written()
        d = fx.clone(doc)
        del d["views"][0]["stowedRef"]["ghostOnlyTolPx"]
        self.assertIn("side-a.stowedRef: missing key(s) ghostOnlyTolPx", pp.recompute_case(d, atlas))
        d = fx.clone(doc)
        d["views"][2]["start"] = None
        self.assertIn("top.start: block missing", pp.recompute_case(d, atlas))
        # Exactly the stowedRef keys: an extra measure there is not checked.
        d = fx.clone(doc)
        d["views"][0]["stowedRef"]["iou"] = 0.123
        self.assertEqual([], pp.recompute_case(d, atlas))

    def test_the_row_layout_is_checked(self):
        doc, atlas = self._written()
        d = fx.clone(doc)
        d["atlas"]["rows"] = ["real", "ghost"]
        self.assertIn("expected", pp.recompute_case(d, atlas)[0])
        w, h, bpp, px = atlas
        self.assertIn("atlas size", pp.recompute_case(doc, (w, h // 2, bpp, px[:len(px) // 2]))[0])

    def test_null_percentages_follow_the_view(self):
        doc, atlas = self._written()
        d = fx.clone(doc)
        for blk in (d["views"][0], d["views"][0]["start"], d["views"][0]["stowedRef"]):
            blk["realOnlyBlobPct"] = blk["ghostOnlyBlobPct"] = None
        self.assertEqual([], pp.recompute_case(d, atlas))
        d["views"][0]["stowedRef"]["realOnlyBlobPct"] = 2.0
        self.assertTrue(any("side-a.stowedRef.realOnlyBlobPct" in x
                            for x in pp.recompute_case(d, atlas)))


def _reloaded_case(case_id="engine--default--burn-full--0000aaaa", start=None, real_start=None, **kw):
    """A state case whose start route was compared with the loaded real part: the fifth atlas
    row, the flag, and every ``start`` block measured against that row."""
    start = start or _stowed()
    real_start = real_start or start
    doc, masks = _state_case(case_id, start=start, **kw)
    for v in doc["views"]:
        rec = fx.view_record(v["view"], real_start, start, STILE)
        v["start"] = {k: rec[k] for k in pp.START_KEYS}
    doc["atlas"]["rows"] = list(pp.ATLAS_ROWS_STATE_RELOADED)
    doc["flags"] = list(doc["flags"]) + [pp.FLAG_START_RELOADED_PREFIX + "1"]
    return doc, masks + (real_start,)


class StartReloadTests(unittest.TestCase):
    """E.4 "Start-route reload": the start route against the real part as a load leaves it."""

    def _recompute(self, doc, masks):
        n = len(doc["views"])
        rows = [[m] * n for m in masks]
        return pp.recompute_case(doc, (n * STILE, len(rows) * STILE, 4, _atlas_rows(rows)))

    def test_the_start_route_is_judged_and_recomputed_against_the_loaded_row(self):
        # The ghost's start pose differs from the burning part and equals the loaded one.
        doc, masks = _reloaded_case()
        self.assertEqual([], self._recompute(doc, masks))
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_PASS, cv.verdict, cv.reasons)
        # The same start ghost against the burning part (no reload) fails: the row decides.
        plain, plain_masks = _state_case("engine--default--burn-full--0000aaaa", start=_stowed())
        self.assertEqual([], self._recompute(plain, plain_masks))
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(plain).verdict)

    def test_a_ghost_wrong_after_a_load_still_fails(self):
        doc, masks = _reloaded_case(start=_stowed(), real_start=_deployed())
        self.assertEqual([], self._recompute(doc, masks))
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)

    def test_a_start_block_measured_from_the_burning_row_is_a_mismatch(self):
        doc, masks = _reloaded_case()
        for v in doc["views"]:
            rec = fx.view_record(v["view"], _deployed(), _stowed(), STILE)
            v["start"] = {k: rec[k] for k in pp.START_KEYS}
        self.assertTrue(any("/start" in d for d in self._recompute(doc, masks)))

    def test_the_event_route_is_untouched_by_the_loaded_row(self):
        doc, masks = _reloaded_case(ghost=_stowed())
        self.assertEqual([], self._recompute(doc, masks))
        self.assertTrue(any(r.startswith("event:shape-blob")
                            for r in pp.judge_case(doc).reasons))

    def test_the_flag_and_the_row_go_together(self):
        doc, _masks = _reloaded_case()
        self.assertIsNone(pp.start_reload_problem(doc))
        bare = fx.clone(doc)
        bare["flags"] = []
        self.assertIn("flag=false", pp.start_reload_problem(bare))
        four = fx.clone(doc)
        four["atlas"]["rows"] = list(pp.ATLAS_ROWS_STATE)
        self.assertIn("flag=true", pp.start_reload_problem(four))
        stowed = fx.clone(doc)
        stowed["state"], stowed["context"] = "stowed", "alone"
        self.assertIsNotNone(pp.start_reload_problem(stowed))
        # It is checked on every case of a sweep, sampled or not, through the view-block walk.
        self.assertIn(pp.start_reload_problem(bare), pp.state_view_block_problems(bare))
        self.assertIn(pp.start_reload_problem(stowed), pp.state_view_block_problems(stowed))
        self.assertEqual([], pp.state_view_block_problems(doc))

    def test_a_sweep_with_a_rowless_flag_is_invalid(self):
        cases = [_state_case("engine%d--default--deployed--0000aaa%d" % (i, i)) for i in range(3)]
        for doc, _masks in cases:
            doc["flags"] = [pp.FLAG_START_RELOADED_PREFIX + "2"]
        root = tempfile.mkdtemp(prefix="pp-reload-")
        self.addCleanup(shutil.rmtree, root, True)
        d = os.path.join(root, "s")
        _build_state_sweep(d, cases)
        res = _judge_fx_dir(d)
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)
        # The sampled case's recompute names its rows, the two unsampled ones the walk names.
        self.assertEqual(2, sum("start reload" in m for m in res.recompute_mismatches))
        self.assertEqual(1, sum("atlas rows=" in m and "expected" in m for m in res.recompute_mismatches))


class StateSweepTests(unittest.TestCase):
    """evaluate_sweep over a state run: the press gate, the control set and the state
    controls, the instrument checks, the verdicts document (design D.2, D.6)."""

    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix="pp-state-sweep-")

    def tearDown(self):
        shutil.rmtree(self.tmp, ignore_errors=True)

    def _eval(self, cases, **kw):
        _build_state_sweep(self.tmp, cases, **kw)
        sweep = _read_dir(self.tmp, "pp3")
        return pp.evaluate_sweep(sweep, RUN_ID, False, gui_mirror.read_png,
                                 lambda n: os.path.join(self.tmp, n)), sweep

    @staticmethod
    def _cases(family="deployable", n=4, failed=0, status=pp.SETUP_ACTION_FAILED, start=0):
        out = []
        for i in range(n):
            cid = "%s%d--default--deployed--%08d" % (family, i, start + i)
            if i < failed:
                out.append(_state_case(cid, part="%s%d" % (family, i), family=family,
                                       status=status, detail="detail-%d" % i,
                                       with_views=False, proof={"reached": False}))
            else:
                out.append(_state_case(cid, part="%s%d" % (family, i), family=family))
        return out

    def test_a_clean_state_run_reports_and_recomputes_the_state_control(self):
        res, _ = self._eval(self._cases() + self._cases("light", 2, start=10))
        self.assertEqual(pp.STATUS_REPORT, res.status, res.problems)
        self.assertEqual(6, res.counts["cases"])
        self.assertEqual(6, res.counts[pp.VERDICT_PASS])
        self.assertIn(pp.CONTROL_STATE_EVENTS_DROPPED, res.recompute_ids)
        self.assertEqual(list(pp.CONTROL_IDS_ORBIT_STATE), res.recompute_ids[:9])
        self.assertEqual([], res.recompute_mismatches)
        self.assertTrue(res.press.ok)
        self.assertEqual((("deployable", 4, 0), ("light", 2, 0)), res.press.families)
        doc = pp.verdicts_document(res, RUN_ID)
        self.assertEqual({"ok": True, "families": {"deployable": {"cases": 4, "pressFailed": 0},
                                                   "light": {"cases": 2, "pressFailed": 0}},
                          "problems": []}, doc["statePress"])
        self.assertIn("stateFlags", doc)
        self.assertEqual({"event", "start"}, set(doc["cases"][0]["routes"]))
        json.dumps(doc)
        self.assertIn("press=ok", pp.format_summary(pp.combine([res], False)))

    def test_a_family_of_all_action_failed_is_invalid_state_press(self):
        res, _ = self._eval(self._cases(failed=4) + self._cases("light", 2, start=10))
        self.assertEqual((pp.STATUS_INVALID, pp.INVALID_STATE_PRESS_SUBKIND),
                         (res.status, res.invalid_subkind))
        self.assertIn("family=deployable 4/4 case(s) action-failed|state-timeout: first "
                      "deployable0--default--deployed--00000000 action-failed: detail-0",
                      res.problems[0])
        self.assertNotIn("family=light", " ".join(res.problems))
        self.assertEqual(4, res.counts[pp.VERDICT_ERROR])
        self.assertEqual(pp.INVALID_STATE_PRESS_SUBKIND,
                         pp.combine([res], False).invalid_subkind)

    def test_the_press_line_is_more_than_half(self):
        res, _ = self._eval(self._cases(failed=2))  # 2 of 4: not over half
        self.assertEqual(pp.STATUS_REPORT, res.status, res.problems)
        shutil.rmtree(self.tmp)
        res, _ = self._eval(self._cases(failed=3, status=pp.SETUP_STATE_TIMEOUT))
        self.assertEqual(pp.INVALID_STATE_PRESS_SUBKIND, res.invalid_subkind)
        shutil.rmtree(self.tmp)
        # A one-case family whose case failed.
        res, _ = self._eval(self._cases() + self._cases("airbrake", 1, failed=1, start=20))
        self.assertEqual(pp.INVALID_STATE_PRESS_SUBKIND, res.invalid_subkind)
        self.assertIn("family=airbrake 1/1", res.problems[0])
        shutil.rmtree(self.tmp)
        # Other setup faults are not press faults.
        res, _ = self._eval(self._cases(failed=4, status=pp.SETUP_SPAWN_TIMEOUT))
        self.assertEqual(pp.STATUS_REPORT, res.status, res.problems)

    def test_the_press_gate_reads_the_sidecar_family_when_the_row_has_none(self):
        cases = self._cases(failed=1, n=1)
        _build_state_sweep(self.tmp, cases)
        sweep = _read_dir(self.tmp, "pp3")
        for row in sweep.manifest["cases"]:
            row["family"] = None
        check = pp.check_state_press(sweep.manifest, sweep.sidecars)
        self.assertFalse(check.ok)
        self.assertIn("family=deployable", check.problems[0])

    def test_the_press_gate_ranks_after_the_controls_and_before_the_recompute(self):
        res, _ = self._eval(self._cases(failed=4),
                            control_outcomes={"ctl-ghost-flip": pp.CONTROLS_BAD})
        self.assertEqual(pp.INVALID_CONTROLS_SUBKIND, res.invalid_subkind)
        self.assertTrue(any(p.startswith("state press:") for p in res.problems))
        shutil.rmtree(self.tmp)
        bad = _events_dropped_control()
        bad[0]["views"][0]["stowedRef"]["realPx"] += 1
        res, _ = self._eval(self._cases(failed=4), state_control=bad)
        self.assertEqual(pp.INVALID_STATE_PRESS_SUBKIND, res.invalid_subkind)
        self.assertTrue(res.recompute_mismatches)
        self.assertTrue(res.problems[0].startswith("state press:"))
        ranked = [pp.combine([pp.SweepResult("x", pp.STATUS_INVALID, sub, False, [], None, None,
                                             [], [], [], pp._count([]))], False).invalid_subkind
                  for sub in pp.INVALID_SUBKINDS]
        self.assertEqual(list(pp.INVALID_SUBKINDS), ranked)
        mixed = [pp.SweepResult(s, pp.STATUS_INVALID, s, False, [], None, None, [], [], [],
                                pp._count([])) for s in pp.INVALID_SUBKINDS]
        order = []
        while mixed:
            sub = pp.combine(mixed, False).invalid_subkind
            order.append(sub)
            mixed = [m for m in mixed if m.invalid_subkind != sub]
        self.assertEqual(list(hlib.PARTPARITY_INVALID_SUBKIND_ORDER), order)

    def test_a_mutated_row_reds_invalid_instrument(self):
        # The state control is always recomputed: a mutated stowedRef count on it.
        bad = _events_dropped_control()
        bad[0]["views"][2]["stowedRef"]["ghostOnlyPx"] += 1
        res, _ = self._eval(self._cases(), state_control=bad)
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)
        self.assertIn("top/stowedRef.ghostOnlyPx", " ".join(res.recompute_mismatches))
        shutil.rmtree(self.tmp)
        # A flipped pixel of row 2 (ghost-start) on it.
        _build_state_sweep(self.tmp, self._cases())
        path = os.path.join(self.tmp, pp.CONTROL_STATE_EVENTS_DROPPED + pp.ATLAS_SUFFIX)
        w, h, bpp, px = gui_mirror.read_png(path)
        buf = bytearray(px)
        buf[((2 * STILE) * w) * 4 + 3] = 255
        with open(path, "wb") as fh:
            fh.write(gui_mirror.write_png(w, h, bpp, bytes(buf)))
        sweep = _read_dir(self.tmp, "pp3")
        res = pp.evaluate_sweep(sweep, RUN_ID, False, gui_mirror.read_png,
                                lambda n: os.path.join(self.tmp, n))
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)
        self.assertIn("side-a/start.ghostPx", " ".join(res.recompute_mismatches))

    def test_a_missing_stowed_ref_key_on_any_state_case_is_invalid_instrument(self):
        cases = self._cases(n=8)
        sample = pp.select_recompute_sample([d["caseId"] for d, _ in cases], RUN_ID)
        unsampled = next(d for d, _ in cases if d["caseId"] not in sample)
        del unsampled["views"][1]["stowedRef"]["realOnlyBlobPct"]
        res, _ = self._eval(cases)
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)
        self.assertIn("%s side-b.stowedRef: missing key(s) realOnlyBlobPct" % unsampled["caseId"],
                      res.recompute_mismatches)

    def test_the_control_set_follows_the_states_setting(self):
        for settings, want in (
                ({"states": "deployed,lit", "contexts": "none"}, pp.CONTROL_IDS_ORBIT_STATE),
                ({"states": "none", "contexts": "stacked"}, pp.CONTROL_IDS_ORBIT_STATE),
                ({"states": "all", "contexts": "air"}, pp.CONTROL_IDS_AIR)):
            with self.subTest(settings=settings):
                shutil.rmtree(self.tmp, ignore_errors=True)
                ctl = (_state_case(pp.CONTROL_STATE_EVENTS_DROPPED_AIR, part="parachuteSingle",
                                   family="parachute", state="semi", context="air",
                                   ghost=_stowed())
                       if want == pp.CONTROL_IDS_AIR else None)
                res, sweep = self._eval(self._cases(), settings=settings, state_control=ctl)
                self.assertEqual(pp.STATUS_REPORT, res.status, res.problems)
                self.assertEqual(want, tuple(cid for cid, _ in res.controls.outcomes))
                self.assertEqual(len(want) + 4, res.completeness.planned)
                # The set's own state control absent from the manifest: a controls fault.
                m = fx.clone(sweep.manifest)
                m["controls"] = [c for c in m["controls"] if c["id"] not in pp.STATE_CONTROL_IDS]
                problems = pp.check_controls(m).problems
                self.assertTrue(any(p.endswith(":absent") and p.split(":")[0]
                                    in pp.STATE_CONTROL_IDS for p in problems), problems)
                # Its sidecar absent: incomplete.
                side = dict(sweep.sidecars)
                side.pop(want[-1])
                self.assertFalse(pp.check_completeness(sweep.manifest, side).ok)
        # A stowed run still requires exactly the eight.
        self.assertEqual(pp.CONTROL_IDS, pp.manifest_control_set({"settings": {"skins": "all"}}))

    def test_a_written_control_set_that_disagrees_is_invalid_instrument(self):
        _build_state_sweep(self.tmp, self._cases())
        sweep = _read_dir(self.tmp, "pp3")
        self.assertIsNone(pp.control_set_disagreement(sweep.manifest))
        sweep.manifest["settings"]["controlSet"] = ",".join(pp.CONTROL_IDS)
        self.assertIn("settings.controlSet=", pp.control_set_disagreement(sweep.manifest))
        res = pp.evaluate_sweep(sweep, RUN_ID, False, gui_mirror.read_png,
                                lambda n: os.path.join(self.tmp, n))
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)
        # A manifest written before P6 carries no controlSet: nothing to compare.
        self.assertIsNone(pp.control_set_disagreement({"settings": {"skins": "all"}}))

    def test_the_state_control_outcome_is_re_judged(self):
        good, _ = _events_dropped_control()
        self.assertEqual((pp.CONTROLS_OK, ""), pp.judge_state_control(good))
        for label, mutate, detail in (
                ("setup", lambda d: d["setup"].__setitem__("status", pp.SETUP_STATE_TIMEOUT),
                 "setup state-timeout"),
                ("reached", lambda d: d["stateProof"].__setitem__("reached", False),
                 "the press never reached the state"),
                ("events", lambda d: d["stateProof"].__setitem__("events", []),
                 "no event recorded"),
                ("views", lambda d: d.__setitem__("views", []), "no views"),
                ("event route", lambda d: [v.update({"realOnlyBlobPx": 0, "ghostOnlyBlobPx": 0,
                                                     "realOnlyBlobPct": 0.0,
                                                     "ghostOnlyBlobPct": 0.0})
                                           for v in d["views"]],
                 "the event-route views pass on shape"),
                ("stowedRef", lambda d: [v["stowedRef"].update(
                    {"realOnlyBlobPx": 0, "ghostOnlyBlobPx": 0, "realOnlyBlobPct": 0.0,
                     "ghostOnlyBlobPct": 0.0}) for v in d["views"]],
                 "stowedRef passes on shape in every view")):
            with self.subTest(label):
                d = fx.clone(good)
                mutate(d)
                self.assertEqual((pp.CONTROLS_BAD, detail), pp.judge_state_control(d))
        # The manifest says ok, the sidecar says the press never arrived: INVALID(controls).
        bad = _state_case(pp.CONTROL_STATE_EVENTS_DROPPED, ghost=_stowed(),
                          proof={"reached": False})
        res, _ = self._eval(self._cases(), state_control=bad)
        self.assertEqual(pp.INVALID_CONTROLS_SUBKIND, res.invalid_subkind)
        self.assertIn("ctl-state-events-dropped:recorded-ok-judged-bad", res.problems[0])

    def test_family_less_press_faults_still_trip_the_press_gate(self):
        # Fix 1 of the PR #2766 review: a crashed / failed case whose sidecar carries no
        # stateProof has no family on either side, and must still be counted.
        cases = self._cases(n=4, failed=4)
        for doc, _ in cases:
            doc["stateProof"] = None
        _build_state_sweep(self.tmp, cases)
        sweep = _read_dir(self.tmp, "pp3")
        for row in sweep.manifest["cases"]:
            self.assertIsNone(row["family"])
        res = pp.evaluate_sweep(sweep, RUN_ID, True, gui_mirror.read_png,
                                lambda n: os.path.join(self.tmp, n))
        self.assertEqual(pp.INVALID_STATE_PRESS_SUBKIND, res.invalid_subkind)
        self.assertIn("family=%s 4/4" % pp.PRESS_UNKNOWN_FAMILY, res.problems[0])
        # Gating armed, the same sweep must never read PASS.
        self.assertNotEqual(pp.STATUS_PASS, res.status)

    def test_a_stacked_stowed_context_case_in_a_state_run(self):
        # The stowed-shaped case S3 writes in a state / context run: judged as a stowed
        # case, not counted by the press gate, accepted by every writer cross-check.
        res, _ = self._eval(self._cases(n=2) + [_stacked_stowed_case(
            "liquidengine2--default--stowed--stacked--00000099")],
            settings={"states": "none", "contexts": "stacked"})
        self.assertEqual(pp.STATUS_REPORT, res.status, res.problems)
        self.assertEqual([], res.recompute_mismatches)
        self.assertEqual((("deployable", 2, 0),), res.press.families)
        stacked = [c for c in res.cases if c.case_id.endswith("00000099")][0]
        self.assertEqual(pp.VERDICT_PASS, stacked.verdict)
        self.assertNotIn("state", stacked.to_dict())

    def test_an_ok_case_with_a_contradicting_press_proof_is_invalid_instrument(self):
        cases = self._cases(n=3)
        doc, masks = _state_case("bad--default--deployed--00000050", part="bad",
                                 real=_stowed(), ghost=_stowed(), start=_stowed(),
                                 proof={"reached": False, "events": [], "ghostEvent": None,
                                        "ghostStart": None})
        res, _ = self._eval(cases + [(doc, masks)])
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)
        self.assertIn("bad--default--deployed--00000050 press-proof: setup=ok action=Extend "
                      "actionResult=invoked reached=False", res.recompute_mismatches)
        self.assertEqual(1, res.counts[pp.VERDICT_ERROR])

    def test_the_writer_cross_checks_are_invalid_instrument(self):
        # Fix 4 of the PR #2766 review.
        cases = self._cases(n=60)
        bad = cases[5][0]["caseId"]
        _build_state_sweep(self.tmp, cases)
        base = _read_dir(self.tmp, "pp3")

        def run(mutate):
            sweep = fx.clone(base)
            mutate(sweep)
            return pp.evaluate_sweep(sweep, RUN_ID, False, gui_mirror.read_png,
                                     lambda n: os.path.join(self.tmp, n))
        self.assertEqual(pp.STATUS_REPORT, run(lambda s: None).status)
        for label, mutate, needle in (
                ("sidecar state dropped",
                 lambda s: s.sidecars[bad].__setitem__("state", None),
                 "%s row state/context=deployed/alone sidecar=None/alone" % bad),
                ("row state dropped",
                 lambda s: s.manifest["cases"][5].__setitem__("state", None),
                 "%s row state/context=None/alone sidecar=deployed/alone" % bad),
                ("context differs",
                 lambda s: s.sidecars[bad].__setitem__("context", "stacked"),
                 "%s row state/context=deployed/alone sidecar=deployed/stacked" % bad),
                ("both states stowed, a press recorded",
                 lambda s: (s.sidecars[bad].__setitem__("state", "stowed"),
                            s.manifest["cases"][5].__setitem__("state", "stowed")),
                 "%s stateProof.action=Extend on a case whose state is stowed" % bad),
                ("proof state differs (re-review note 2)",
                 lambda s: s.sidecars[bad]["stateProof"].__setitem__("state", "open"),
                 "%s stateProof.state=open sidecar state=deployed" % bad),
                ("settings dropped", lambda s: s.manifest.__setitem__("settings", {}),
                 "recompute the stowed control set"),
                ("settings say a stowed run",
                 lambda s: s.manifest.__setitem__("settings", {"states": "none",
                                                               "contexts": "none"}),
                 "states=none contexts=none recompute the stowed control set")):
            with self.subTest(label):
                res = run(mutate)
                self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind,
                                 (res.invalid_subkind, res.problems))
                self.assertTrue(any(needle in m for m in res.recompute_mismatches),
                                res.recompute_mismatches)

    def test_state_flag_counts(self):
        a = pp.judge_case(_state_case("a--d--deployed--1", proof={"ghostEvent": "no-info",
                                                                  "ghostStart": "no-info"})[0])
        b = pp.judge_case(_state_case("b--d--deployed--2", stowed=_deployed())[0])
        self.assertEqual({"state-invisible": 1, "state-not-modelled": 1},
                         pp.state_flag_counts([a, b]))


class StatePressWiringTests(unittest.TestCase):
    """The new INVALID class through hlib.classify_verdict."""

    def test_state_press_is_a_terminal_invalid(self):
        self.assertIn(pp.INVALID_STATE_PRESS_SUBKIND, hlib.PARTPARITY_INVALID_SUBKINDS)
        self.assertEqual(set(hlib.PARTPARITY_INVALID_SUBKINDS),
                         set(hlib.PARTPARITY_INVALID_SUBKIND_ORDER))
        self.assertEqual(list(hlib.PARTPARITY_INVALID_SUBKIND_ORDER),
                         sorted(pp._SUBKIND_ORDER, key=pp._SUBKIND_ORDER.get))
        v = hlib.classify_verdict({}, {"part_parity_invalid": True,
                                       "part_parity_subkind": "parity-state-press",
                                       "part_parity_reason": "family=light"}, {}, 1, "once")
        self.assertEqual((hlib.VERDICT_INVALID, "parity-state-press"), (v.verdict, v.subkind))
        self.assertFalse(hlib.should_retry(v, 1, "once"))


# ---------------------------------------------------------------------------
# P8 F4: the FX judge (design Appendix E.4 to E.6). The measures are anchored on the
# committed C# fixture (F1b's builder wrote its numbers and its atlas); the judge runs on
# synthetic plumes drawn straight as 8-bit tiles.
# ---------------------------------------------------------------------------

FX_FIXTURE = os.path.join(REPO_ROOT, "Source", "Parsek.Tests", "Fixtures", "PartParity", "fx",
                          "fxfixtureplume--default--burn-full--aae6c591")
FTILE, FN = 48, 16
FX_AXIS = {"originPx": [4, 24], "dirPx": [1, 0], "nozzleDiameterPx": 10}
ORANGE, GREEN, GREY = (200, 100, 50), (50, 200, 100), (90, 90, 96)


def _fx_fixture():
    with open(FX_FIXTURE + pp.SIDECAR_SUFFIX, encoding="utf-8") as fh:
        return json.load(fh), gui_mirror.read_png(FX_FIXTURE + pp.FX_ATLAS_SUFFIX)


def _fx_tile(pixels):
    """RGBA bytes of a tile from {(x, y): (k, (r, g, b))}."""
    out = bytearray(FTILE * FTILE * 4)
    for (x, y), (k, rgb) in pixels.items():
        i = (y * FTILE + x) * 4
        out[i:i + 4] = bytes(rgb) + bytes([pp.fx_tile_alpha(k, FN)])
    return bytes(out)


def _plume(x0=4, y0=19, length=34, width=10, rgb=ORANGE, skew=0.0):
    """A side-on plume: a box of one-sample envelope whose middle 70 % is core. ``skew``
    turns the core inside the same envelope."""
    px = {}
    for x in range(x0, x0 + length):
        for y in range(y0, y0 + width):
            u, v = (x - x0) / (length - 1) - 0.5, (y - y0) / (width - 1) - 0.5
            px[(x, y)] = (FN if abs(v - skew * u) <= 0.35 else 1, rgb)
    return _fx_tile(px)


def _disc(radius=10, cx=24, cy=24, rgb=ORANGE):
    return _fx_tile({(x, y): (FN, rgb) for x in range(FTILE) for y in range(FTILE)
                     if (x + 0.5 - cx) ** 2 + (y + 0.5 - cy) ** 2 <= radius * radius})


FX_BLANK = _fx_tile({})
FX_DARK = (FX_BLANK, FX_BLANK)
# One side's tiles: {layer: (the side and far views, the bottom view)}.
REAL_FX = {"flame": (_plume(), _disc()),
           "smoke": (_plume(y0=14, width=20, rgb=GREY), _disc(14, rgb=GREY))}
NO_FX = {"flame": FX_DARK, "smoke": FX_DARK}


def _fx_side(table, layer, view):
    side, bottom = table[layer]
    return bottom if view == pp.FX_VIEW_AXIS else side


_FX_MEASURED = {}


def _fx_measured(tile, view):
    key = (tile, view)
    if key not in _FX_MEASURED:
        _FX_MEASURED[key] = pp.fx_measure_tile(tile, FTILE, 0, 0, FTILE, FN, view, FX_AXIS)
    return _FX_MEASURED[key]


def _fx_entry(route, view, layer, real, ghost):
    r, g = _fx_measured(real, view), _fx_measured(ghost, view)
    half = {"samples": FN // 2, "real": r.measures, "ghost": g.measures,
            "compare": pp.fx_compare(view, FX_AXIS, r, g)}
    doc = {"view": view, "route": route, "layer": layer, "width": FTILE, "height": FTILE,
           "axis": FX_AXIS, "real": r.measures, "ghost": g.measures, "compare": half["compare"],
           "splitHalf": {"even": half, "odd": fx.clone(half)}}
    return json.loads(json.dumps(doc))  # no object shared between two entries


@fx.memo_case
def _fx_case(case_id="engine--default--burn-full--0000aaaa", event=None, start=None, all_=None,
             family="plume", state="burn-full", control=False, reference=None, real=REAL_FX,
             rcs=None, structure=None, **kw):
    """(sidecar, body masks, FX tiles by atlas row and view) of one stochastic FX case. Each
    side is a {layer: tiles} table; a ghost side is the real one with its table's layers
    replaced."""
    sides = {"real": real, "ghost": dict(real, **(event or {})),
             "ghost-start": dict(real, **(start or {})), "ghost-all": dict(real, **(all_ or {}))}
    if control:
        sides["ghost-start"] = NO_FX
    doc, masks = _state_case(case_id, part=kw.pop("part", "liquidEngine2.v2"), family=family,
                             state=state, **kw)
    doc["stateProof"]["events"] = [{"type": "EngineIgnited", "ut": 10.0, "pid": 100000, "midx": 0}]
    block = {k: None for k in pp.FX_KEYS}
    block.update({"family": family, "samples": FN, "reference": reference, "rcs": rcs,
                  "structure": structure if structure is not None else {
                      "fxMissingOnGhost": [], "fxExtraOnGhost": [], "fxDiffers": [],
                      "lightsDiffer": []},
                  "views": [_fx_entry(r, v, layer, _fx_side(real, layer, v),
                                      _fx_side(sides[pp.FX_ROUTE_ROW[r]], layer, v))
                            for r, v, layer in pp.fx_expected_entries(family, control)]})
    doc["fx"] = block
    rows = pp.fx_atlas_rows_for(family == "rcs")
    doc["fxAtlas"] = {"file": case_id + pp.FX_ATLAS_SUFFIX, "rows": list(rows),
                      "cols": list(pp.FX_VIEWS), "tile": FTILE}
    tiles = {(row, v): _fx_side(sides[row.rsplit("-", 1)[0]], row.rsplit("-", 1)[1], v)
             for row in rows for v in pp.FX_VIEWS}
    return doc, masks, tiles


def _fx_atlas(doc, tiles):
    """(w, h, 4, pixels) of a case's FX atlas."""
    rows, cols = doc["fxAtlas"]["rows"], doc["fxAtlas"]["cols"]
    out = bytearray()
    for row in rows:
        for y in range(FTILE):
            for v in cols:
                out += tiles[(row, v)][y * FTILE * 4:(y + 1) * FTILE * 4]
    return len(cols) * FTILE, len(rows) * FTILE, 4, bytes(out)


def _fx_fails(doc):
    """{(route, view, layer): failing measures}, the passing entries left out."""
    rcs = doc["fx"]["family"] == "rcs"
    fails = {(e["route"], e["view"], e["layer"]): pp.fx_failing_measures(e, rcs)
             for e in doc["fx"]["views"]}
    return {k: v for k, v in fails.items() if v}


# The broken plumes: the event ghost's broken layer, and the only measures it fails.
BROKEN_PLUMES = {
    "off": ({"flame": FX_DARK}, {"presence"}),
    "smoke-dropped": ({"smoke": FX_DARK}, {"smoke"}),
    "short": ({"flame": (_plume(length=20), _disc())}, {"length"}),
    "wide": ({"flame": (_plume(y0=16, width=16), _disc())}, {"width"}),
    "shifted-along": ({"flame": (_plume(x0=10), _disc())}, {"origin"}),
    "shifted-across": ({"flame": (_plume(y0=25), _disc())}, {"lateral"}),
    "shifted": ({"flame": (_plume(x0=10, y0=25), _disc())}, {"origin", "lateral"}),
    "turned": ({"flame": (_plume(skew=0.8), _disc())}, {"direction"}),
    "hue": ({"flame": (_plume(rgb=GREEN), _disc(rgb=GREEN))}, {"colour"}),
    "thin-section": ({"flame": (_plume(), _disc(7))}, {"cross-section"}),
    "offset-section": ({"flame": (_plume(), _disc(cx=27))}, {"cross-section"}),
}


def _broken(name):
    return BROKEN_PLUMES[name][0]


class FxSparseEmitterPhaseTests(unittest.TestCase):
    """The sparse emitter phase rule (GHOST-RAPIER-AIR-LOW-PARTICLE-PHASE): where the capture
    measured every lit stock emitter of both sides under one particle a frame, a flame does not
    fail on the origin offset and the colour of one frame of particle age; every other
    difference, and a flame whose emitters emit every frame, still fails."""

    # The RAPIER in air mode at 30 %: four lit emitters, maxEmission 32 at the 0.03 s frame cap.
    SPARSE = {"real": (4, 0.96), "ghost": (4, 0.96), "ghostStart": (4, 0.96)}
    # The Swivel at full thrust: about 43 live particles a sample (short-lived), emitted every
    # frame. Few particles, not a sparse emitter.
    DENSE = {"real": (1, 3.6), "ghost": (1, 3.6), "ghostStart": (1, 3.6)}
    FEW_PARTICLES = {"real": 43.0, "ghost": 43.0, "ghostStart": 43.0}

    def _judge(self, emission, flame, start=None, particles=None):
        doc, _masks, _tiles = _fx_case(event={"flame": flame}, start=start)
        if emission is None:
            doc["fx"].pop("emission", None)
        else:
            doc["fx"]["emission"] = {
                side: None if v is None else {"emitters": v[0], "minPerFrame": v[1], "maxPerFrame": v[1]}
                for side, v in emission.items()}
        doc["fx"]["particles"] = {side: {"count": n} for side, n in (particles or self.FEW_PARTICLES).items()}
        return pp.judge_fx(doc)

    def _held(self, j):
        return sorted({f.measure for entry in j.entries for f in entry.findings
                       if f.held_by == pp.FLAG_FX_SPARSE_EMITTER_PHASE})

    def test_a_measured_sparse_flame_one_frame_further_out_warns_and_names_the_rule(self):
        j = self._judge(self.SPARSE, (_plume(x0=9), _disc()))
        self.assertEqual(pp.VERDICT_WARN, j.verdict)
        self.assertEqual(["origin"], self._held(j))
        self.assertIn(pp.FLAG_FX_SPARSE_EMITTER_PHASE, j.flags)
        self.assertIn("flag:sparse-emitter-phase", j.reasons)
        self.assertIn("event:fx-side-a:flame:origin=5.00px", j.reasons)
        self.assertFalse(j.capped)  # a settled difference, not an unsettled one

    def test_a_dense_flame_of_few_particles_with_the_same_offset_still_fails(self):
        # The Swivel shape: 43 live particles, every emitter over one particle a frame.
        j = self._judge(self.DENSE, (_plume(x0=9), _disc()))
        self.assertEqual(pp.VERDICT_FAIL, j.verdict)
        self.assertEqual([], self._held(j))
        self.assertNotIn(pp.FLAG_FX_SPARSE_EMITTER_PHASE, j.flags)

    def test_the_committed_shifted_along_plume_fails_dense_and_sparse(self):
        for emission in (self.DENSE, self.SPARSE, None):
            with self.subTest(emission=emission):
                j = self._judge(emission, _broken("shifted-along")["flame"])
                self.assertEqual(pp.VERDICT_FAIL, j.verdict)
                self.assertEqual([], self._held(j))

    def test_a_sidecar_with_no_emission_block_still_fails(self):
        self.assertEqual(pp.VERDICT_FAIL, self._judge(None, (_plume(x0=9), _disc())).verdict)
        self.assertEqual(pp.VERDICT_FAIL, self._judge(
            {"real": (4, 0.96), "ghost": None, "ghostStart": None}, (_plume(x0=9), _disc())).verdict)

    def test_a_ghost_that_emits_a_different_amount_still_fails(self):
        for ghost in ((4, 0.6), (2, 0.96)):
            with self.subTest(ghost=ghost):
                emission = dict(self.SPARSE, ghost=ghost)
                self.assertEqual(pp.VERDICT_FAIL, self._judge(emission, (_plume(x0=9), _disc())).verdict)

    def test_an_offset_further_than_the_bound_still_fails(self):
        j = self._judge(self.SPARSE, (_plume(x0=14), _disc()))
        self.assertEqual(pp.VERDICT_FAIL, j.verdict)
        self.assertEqual([], self._held(j))

    def test_any_other_failing_measure_keeps_every_fail_standing(self):
        for name in ("shifted", "shifted-along", "shifted-across", "short", "wide", "turned", "hue"):
            with self.subTest(name=name):
                j = self._judge(self.SPARSE, _broken(name)["flame"])
                self.assertEqual(pp.VERDICT_FAIL, j.verdict)
                self.assertEqual([], self._held(j))

    def test_each_route_reads_its_own_ghost(self):
        flame = {"flame": (_plume(x0=9), _disc())}
        emission = dict(self.SPARSE, ghostStart=(4, 2.4))
        j = self._judge(emission, flame["flame"], start=flame)
        self.assertEqual(pp.VERDICT_FAIL, j.verdict)
        self.assertEqual({"event": pp.VERDICT_WARN, "start": pp.VERDICT_FAIL}, dict(j.routes))

    def test_the_bounds_of_the_measured_rule(self):
        def sparse(real, ghost, family="plume"):
            doc = {"fx": {"family": family, "emission": {
                side: {"emitters": v[0], "minPerFrame": v[1], "maxPerFrame": v[1]}
                for side, v in (("real", real), ("ghost", ghost))}}}
            return pp.fx_sparse_emitter_route(doc, pp.ROUTE_EVENT)
        self.assertTrue(sparse((4, 0.96), (4, 0.96)))
        self.assertTrue(sparse((4, 0.96), (4, 0.90)))
        self.assertFalse(sparse((4, 1.0), (4, 1.0)))
        self.assertFalse(sparse((4, 0.96), (4, 0.80)))
        self.assertFalse(sparse((0, 0.0), (0, 0.0)))
        self.assertFalse(sparse((4, 0.96), (3, 0.96)))
        self.assertFalse(sparse((4, 0.96), (4, 0.96), family="rcs"))
        self.assertFalse(pp.fx_sparse_emitter_route({"fx": {"family": "plume"}}, pp.ROUTE_EVENT))
        # A particle count never stands for the rate: few live particles alone is not sparse.
        self.assertFalse(pp.fx_sparse_emitter_route(
            {"fx": {"family": "plume", "particles": {"real": {"count": 43.0}, "ghost": {"count": 43.0}}}},
            pp.ROUTE_EVENT))

    def test_an_old_sidecar_without_the_optional_key_has_no_shape_problem(self):
        doc, _masks, _tiles = _fx_case()
        doc["fx"].pop("emission", None)
        self.assertNotIn("emission", " ".join(pp.fx_block_problems(doc)))
        self.assertEqual(("emission",), pp.FX_OPTIONAL_KEYS)


class FxMeasureTests(unittest.TestCase):
    """The Python transcription of PartParityFxMetrics against the committed C# fixture."""

    def test_the_c_sharp_fixture_recomputes(self):
        side, atlas = _fx_fixture()
        self.assertEqual([], pp.fx_block_problems(side))
        self.assertEqual([], pp.recompute_fx_case(side, atlas))
        self.assertEqual(16, len(side["fx"]["views"]))
        e = side["fx"]["views"][0]
        self.assertEqual((386, 400, 179), tuple(e["real"][k] for k in pp.FX_EXACT_KEYS))

    def test_every_value_of_the_fixture_is_bit_identical(self):
        side, (w, _h, _bpp, px) = _fx_fixture()
        rows, tile, n = side["fxAtlas"]["rows"], side["fxAtlas"]["tile"], side["fx"]["samples"]
        checked = 0
        for e in side["fx"]["views"]:
            col = pp.FX_VIEWS.index(e["view"])
            got = {}
            for name, row in (("real", "real"), ("ghost", pp.FX_ROUTE_ROW[e["route"]])):
                y = rows.index("%s-%s" % (row, e["layer"])) * tile
                got[name] = pp.fx_measure_tile(px, w, col * tile, y, tile, n, e["view"], e["axis"])
                for key in pp.FX_SIDE_MEASURE_KEYS:
                    self.assertEqual(e[name][key], got[name].measures[key], (e["view"], name, key))
                    checked += 1
            for key, value in pp.fx_compare(e["view"], e["axis"], got["real"], got["ghost"]).items():
                self.assertEqual(e["compare"][key], value, (e["view"], e["route"], key))
                checked += 1
        self.assertEqual(528, checked)

    def test_every_tampered_fixture_number_is_a_mismatch(self):
        side, atlas = _fx_fixture()
        targets = [("real", k) for k in pp.FX_SIDE_MEASURE_KEYS] \
            + [("ghost", k) for k in pp.FX_SIDE_MEASURE_KEYS] \
            + [("compare", k) for k in pp.FX_COMPARE_KEYS]
        for block, key in targets:
            with self.subTest(block=block, key=key):
                bad = fx.clone(side)
                hit = next(e for e in bad["fx"]["views"] if e[block][key] is not None)
                value = hit[block][key]
                if isinstance(value, list):
                    value[-1] += 0.001
                else:
                    hit[block][key] = value + (1 if key in pp.FX_EXACT_KEYS else 1e-6)
                diffs = pp.recompute_fx_case(bad, atlas)
                self.assertEqual(1, len(diffs), diffs)
                self.assertIn("%s.%s" % (block, key), diffs[0])
                hit[block][key] = None
                self.assertEqual(1, len(pp.recompute_fx_case(bad, atlas)))

    def test_the_float_tolerance_is_a_billionth(self):
        side, atlas = _fx_fixture()
        compare = side["fx"]["views"][0]["compare"]
        compare["chromaDistance"] += 5e-10
        self.assertEqual([], pp.recompute_fx_case(side, atlas))
        compare["chromaDistance"] += 5e-9
        self.assertEqual(1, len(pp.recompute_fx_case(side, atlas)))

    def test_a_count_must_be_an_integer(self):
        side, atlas = _fx_fixture()
        side["fx"]["views"][0]["real"]["corePx"] = 386.0
        self.assertEqual(1, len(pp.recompute_fx_case(side, atlas)))

    def test_a_mutated_atlas_pixel_is_a_mismatch(self):
        side, (w, h, bpp, px) = _fx_fixture()
        tile = side["fxAtlas"]["tile"]
        # A fully covered, unsaturated core pixel of the real flame in fx-side-a.
        i = next(p * 4 for p in range(tile * w) if p % w < tile and px[p * 4 + 3] == 255
                 and not pp.fx_is_saturated(*px[p * 4:p * 4 + 3]))
        for what, channel, value in (("colour", 0, px[i] ^ 1), ("uncovered", 3, 0),
                                     ("no sample count", 3, 250)):
            with self.subTest(what):
                buf = bytearray(px)
                buf[i + channel] = value
                self.assertTrue(pp.recompute_fx_case(side, (w, h, bpp, bytes(buf))))
        # A colour on an uncovered pixel of a row that holds a plume.
        row = (i // 4 // w) * w * 4
        blank = next(j for j in range(row, row + tile * 4, 4) if px[j + 3] == 0)
        buf = bytearray(px)
        buf[blank] = 9
        diffs = pp.recompute_fx_case(side, (w, h, bpp, bytes(buf)))
        self.assertTrue(any("colour on an uncovered pixel" in d for d in diffs), diffs)

    def test_a_layout_disagreement_is_a_mismatch(self):
        side, atlas = _fx_fixture()
        for key, value in (("tile", 32), ("rows", list(pp.FX_ATLAS_ROWS_RCS)),
                           ("cols", list(pp.FX_VIEWS[:3])), ("tile", None)):
            with self.subTest(key=key, value=value):
                bad = fx.clone(side)
                bad["fxAtlas"][key] = value
                self.assertEqual(1, len(pp.recompute_fx_case(bad, atlas)))
        for samples in (0, None, 256, 16.0):
            bad = fx.clone(side)
            bad["fx"]["samples"] = samples
            self.assertEqual(1, len(pp.recompute_fx_case(bad, atlas)))
        bad = fx.clone(side)
        bad["fx"]["views"][3]["route"] = "all"  # a plume atlas has no ghost-all row
        self.assertTrue(any("not in the fx atlas" in d for d in pp.recompute_fx_case(bad, atlas)))
        bad = fx.clone(side)
        bad["fx"]["views"][3]["width"] = 63
        self.assertEqual(1, len(pp.recompute_fx_case(bad, atlas)))
        self.assertEqual(["fx atlas is not RGBA (bytes per pixel 3)"],
                         pp.recompute_fx_case(side, (atlas[0], atlas[1], 3, atlas[3])))

    def test_hue_bins_and_wraps(self):
        self.assertEqual(-1, pp.fx_hue_bin(9, 9, 9))
        self.assertEqual([0, 4, 8, 2, 6, 10], [pp.fx_hue_bin(*c) for c in (
            (255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 0), (0, 255, 255), (255, 0, 255))])
        self.assertEqual(11, pp.fx_hue_bin(255, 0, 1))
        self.assertEqual([180.0, -170.0, 180.0], [pp.fx_wrap_deg(d) for d in (-180.0, 190.0, 540.0)])

    def test_no_axis_on_the_axis_view_or_a_zero_direction(self):
        self.assertIsNone(pp.fx_axis("fx-bottom", FX_AXIS))
        self.assertIsNone(pp.fx_axis("fx-far", dict(FX_AXIS, dirPx=[0, 0])))
        self.assertIsNone(pp.fx_axis("fx-far", dict(FX_AXIS, originPx=None)))
        self.assertIsNone(pp.fx_axis("fx-far", None))
        self.assertEqual((4, 24, 0.6, 0.8), pp.fx_axis("fx-far", dict(FX_AXIS, dirPx=[3, 4])))


class FxJudgeTests(unittest.TestCase):
    """judge_case on FX cases: the measures per route, the caps and the classes."""

    def test_a_matching_case_passes(self):
        doc, _m, tiles = _fx_case()
        self.assertEqual([], pp.fx_block_problems(doc))
        self.assertEqual([], pp.recompute_fx_case(doc, _fx_atlas(doc, tiles)))
        c = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_PASS, c.verdict, c.reasons)
        self.assertEqual((("event", "pass"), ("start", "pass")), c.fx.routes)
        self.assertEqual(16, len(c.fx.entries))
        self.assertEqual((), c.fx.flags)

    def test_each_broken_plume_fails_only_its_own_measure(self):
        for name, (broken, want) in BROKEN_PLUMES.items():
            with self.subTest(name):
                doc, _m, tiles = _fx_case(event=broken)
                self.assertEqual([], pp.recompute_fx_case(doc, _fx_atlas(doc, tiles)))
                fails = _fx_fails(doc)
                self.assertEqual(want, {m for ms in fails.values() for m in ms}, fails)
                self.assertEqual({"event"}, {k[0] for k in fails})
                c = pp.judge_case(doc)
                self.assertEqual(pp.VERDICT_FAIL, c.verdict)
                self.assertEqual((("event", "fail"), ("start", "pass")), c.fx.routes)

    def test_the_broken_fixture_fails_its_own_measures(self):
        # The committed C# atlas: a short event ghost; a hue-rotated, shifted, smoke-less start one.
        fails = _fx_fails(_fx_fixture()[0])
        by_route = {r: {m for k, ms in fails.items() if k[0] == r for m in ms} for r in ("event", "start")}
        self.assertEqual({"length"}, by_route["event"])
        self.assertEqual({"origin", "lateral", "colour", "cross-section", "smoke"}, by_route["start"])

    def test_the_start_route_is_judged_on_its_own(self):
        c = pp.judge_case(_fx_case(start=_broken("short"))[0])
        self.assertEqual((("event", "pass"), ("start", "fail")), c.fx.routes)
        self.assertEqual(pp.VERDICT_FAIL, c.verdict)
        self.assertEqual({"start:%s:flame:length=0.576" % v for v in pp.FX_VIEWS if v != "fx-bottom"},
                         set(c.reasons))

    def test_reasons_name_route_view_and_layer(self):
        c = pp.judge_case(_fx_case(event=_broken("smoke-dropped"))[0])
        self.assertEqual({"event:%s:smoke:smoke-missing" % v for v in pp.FX_VIEWS}, set(c.reasons))
        c = pp.judge_case(_fx_case(real=dict(REAL_FX, flame=FX_DARK), event={"flame": REAL_FX["flame"]})[0])
        self.assertEqual({"event:%s:flame:fx-extra" % v for v in pp.FX_VIEWS}, set(c.reasons))

    def test_the_lines(self):
        def levels(compare, length=100.0):
            e = {"layer": "flame", "real": {"corePx": 100, "lengthPx": length},
                 "ghost": {"corePx": 100}, "compare": compare}
            return [(f.measure, f.level) for f in pp.fx_entry_findings(e, False)]
        for compare, want in (
                ({"originDeltaPx": 10.0}, [("origin", "warn")]),
                ({"originDeltaPx": -10.1}, [("origin", "fail")]),
                ({"originDeltaPx": 7.5}, []),
                ({"lateralOffsetPx": 5.0}, [("lateral", "warn")]),
                ({"lateralOffsetPx": -5.1}, [("lateral", "fail")]),
                ({"lengthRatio": 0.75}, [("length", "warn")]),
                ({"lengthRatio": 1.26}, [("length", "fail")]),
                ({"lengthRatio": 1.1875}, []),
                ({"widthRatio": 0.69}, [("width", "fail")]),
                ({"widthRatio": 1.23}, [("width", "warn")]),
                ({"widthRatio": 1.2}, []),
                ({"directionDeg": -10.1}, [("direction", "fail")]),
                ({"directionDeg": 7.6}, [("direction", "warn")]),
                ({"directionDeg": 7.5}, []),
                ({"directionDeg": 5.0}, []),
                ({"crossSectionAreaRatio": 0.59}, [("cross-section", "fail")]),
                ({"crossSectionAreaRatio": 1.61}, [("cross-section", "fail")]),
                ({"crossSectionAreaRatio": 1.41}, [("cross-section", "warn")]),
                ({"crossSectionAreaRatio": 0.69}, [("cross-section", "warn")]),
                ({"crossSectionAreaRatio": 1.3}, []),
                ({"crossSectionOffset": 0.11}, [("cross-section", "fail")]),
                ({"crossSectionOffset": 0.1}, []),
                ({"chromaDistance": 0.061}, [("colour", "fail")]),
                ({"chromaDistance": 0.031}, [("colour", "warn")]),
                ({"chromaDistance": 0.03}, []),
                ({"hueL1": 0.51}, [("colour", "fail")]),
                ({"hueL1": 0.251}, [("colour", "warn")]),
                ({"hueL1": 0.25}, []),
                ({"brightnessRatio": 0.1}, [("brightness", "warn")]),
                ({"coreIou": 0.1}, [("core-iou", "warn")]),
                ({"coreIou": 0.4}, []),
                ({"lengthRatio": None, "directionDeg": None}, [])):
            with self.subTest(compare):
                self.assertEqual(want, levels(compare))
        # The pixel floors hold on a short plume.
        self.assertEqual([("origin", "fail"), ("lateral", "warn")],
                         levels({"lateralOffsetPx": 4.0, "originDeltaPx": 4.1}, length=10.0))

    def test_presence_floors(self):
        self.assertEqual("fx-missing", pp.fx_presence_reason("flame", 64, 0))
        self.assertIsNone(pp.fx_presence_reason("flame", 63, 0))
        self.assertEqual("smoke-extra", pp.fx_presence_reason("smoke", 0, 256))
        self.assertIsNone(pp.fx_presence_reason("smoke", 255, 0))
        self.assertIsNone(pp.fx_presence_reason("flame", 64, 1))

    def _weak_entry(self, real, ghost, layer="flame", real_env=None, ghost_env=None, compare=None):
        side = lambda core, env: {"corePx": core, "envelopePx": core if env is None else env,
                                  "lengthPx": 100.0}
        return {"route": "event", "view": "fx-far", "layer": layer, "real": side(real, real_env),
                "ghost": side(ghost, ghost_env), "compare": compare or {}}

    WILD = {"originDeltaPx": -29.0, "lateralOffsetPx": 40.0, "lengthRatio": 1.373, "widthRatio": 3.0,
            "directionDeg": 50.0, "crossSectionAreaRatio": 9.0, "crossSectionOffset": 2.0,
            "chromaDistance": 0.5, "hueL1": 1.5, "brightnessRatio": 9.0, "coreIou": 0.0}

    def test_two_weak_cores_are_judged_on_presence_only(self):
        # The ReStock Flea's smoke against itself (PP-8 `2026-11-23_1112`): cores 0, envelopes
        # 1570 and 3680 px, length 1.37, origin -29 px, all of it stray particles.
        for real, ghost in ((0, 0), (63, 63), (63, 0), (0, 63)):
            for layer in pp.FX_LAYERS:
                with self.subTest(real=real, ghost=ghost, layer=layer):
                    e = self._weak_entry(real, ghost, layer, 1570, 3680, self.WILD)
                    self.assertEqual([], pp.fx_entry_findings(e, False))
                    self.assertEqual("fx-weak-core:event:fx-far:%s:real=%d,ghost=%d" % (layer, real, ghost),
                                     pp.fx_weak_core_flag(e))
        # One core at the minimum is enough for every measure to be judged, either way round.
        for real, ghost in ((64, 63), (63, 64), (64, 64)):
            for layer in pp.FX_LAYERS:
                e = self._weak_entry(real, ghost, layer, None, None, self.WILD)
                self.assertEqual(["origin", "lateral", "length", "width", "direction", "cross-section",
                                  "colour"], pp.fx_failing_measures(e), (real, ghost, layer))

    def test_one_weak_core_never_passes_silently(self):
        """Every (weak, strong) pair, both ways round and on both layers, with every other
        measure matching: presence fails it or the flag names it."""
        for layer in pp.FX_LAYERS:
            for strong in range(64, 300):
                for weak in range(64):
                    for real, ghost in ((weak, strong), (strong, weak)):
                        e = self._weak_entry(real, ghost, layer)
                        failed = [f.measure for f in pp.fx_entry_findings(e, False)
                                  if f.level == pp.VERDICT_FAIL]
                        flag = pp.fx_weak_core_flag(e)
                        self.assertTrue(failed or flag, (layer, real, ghost))
                        if weak == 0 and strong >= (256 if layer == "smoke" else 64):
                            self.assertEqual(["smoke" if layer == "smoke" else "presence"], failed)
                            self.assertIsNone(flag)  # presence says it

    def test_nothing_drawn_and_strong_cores_raise_no_weak_flag(self):
        self.assertIsNone(pp.fx_weak_core_flag(self._weak_entry(0, 0)))
        self.assertIsNone(pp.fx_weak_core_flag(self._weak_entry(64, 64)))
        self.assertIsNone(pp.fx_weak_core_flag({}))

    def test_a_missing_plume_still_fails(self):
        # Real core over the minimum, ghost core 0.
        c = pp.judge_case(_fx_case(event={"flame": FX_DARK})[0])
        self.assertEqual(pp.VERDICT_FAIL, c.verdict)
        self.assertEqual({"event:%s:flame:fx-missing" % v for v in pp.FX_VIEWS}, set(c.reasons))
        # A Waterfall plume the ghost keeps switched off: the mesh difference is no finding of its
        # own (an engine that is off has it too), the dark picture of a burning engine is.
        doc = _fx_case(event={"flame": FX_DARK})[0]
        doc["structure"] = dict(doc["structure"], renderedDiffers=[
            {"key": "model/plume", "field": "rendered", "real": "true", "ghost": "false", "nonVisual": "fx"}])
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)

    def _faint(self, real_px, ghost_px, context="air"):
        """A case whose smoke is a one-sample smear on each side: an envelope, no core."""
        tile = lambda n: _fx_tile({(x, y): (1, GREY) for x in range(FTILE) for y in range(FTILE)
                                   if y * FTILE + x < n})
        real = dict(REAL_FX, smoke=(tile(real_px), tile(real_px)))
        ghost = {"smoke": (tile(ghost_px), tile(ghost_px))}
        return _fx_case(real=real, event=ghost, start=ghost, context=context)

    def test_two_empty_cores_with_different_envelopes_warn_and_never_pass(self):
        # In the air: a smear on one side only, or more than twice the other's, is named.
        for real_px, ghost_px in ((300, 2000), (2000, 0), (0, 2000), (500, 1100)):
            with self.subTest(real=real_px, ghost=ghost_px):
                doc, _m, tiles = self._faint(real_px, ghost_px)
                self.assertEqual([], pp.fx_block_problems(doc))
                self.assertEqual([], pp.recompute_fx_case(doc, _fx_atlas(doc, tiles)))
                c = pp.judge_case(doc)
                self.assertEqual(pp.VERDICT_WARN, c.verdict)
                want = {"fx-weak-core:%s:%s:smoke:real=0,ghost=0" % (r, v)
                        for r in ("event", "start") for v in pp.FX_VIEWS}
                self.assertEqual(want, set(c.fx.flags))
                self.assertEqual({"flag:" + f for f in want}, set(c.reasons))
                self.assertEqual(want, set(c.to_dict()["fx"]["flags"]))

    def test_two_weak_cores_that_agree_raise_no_flag(self):
        # Equal smears in the air (two envelopes within 2x, no core on either side) agree.
        c = pp.judge_case(self._faint(500, 900)[0])
        self.assertEqual((pp.VERDICT_PASS, ()), (c.verdict, c.fx.flags))
        # Orbit smoke with no core on either side is the vacuum trail's stray pixels, whatever
        # the envelopes (PARTPARITY-ORBIT-SMOKE-PUFF-NOISE).
        c = pp.judge_case(self._faint(300, 2000, context="alone")[0])
        self.assertEqual((pp.VERDICT_PASS, ()), (c.verdict, c.fx.flags))
        agree = lambda r, g, re_, ge, layer="flame", orbit=False: pp.fx_weak_cores_agree(  # noqa: E731
            layer, (r, g), (re_, ge), orbit)
        self.assertTrue(agree(31, 31, 120, 130))
        self.assertTrue(agree(63, 51, 200, 150))      # 12 px apart, within 20 % of 63
        self.assertFalse(agree(8, 20, 100, 100))      # 12 px apart, over max(4, 4)
        self.assertFalse(agree(31, 31, 100, 201))     # envelopes over 2x
        self.assertFalse(agree(0, 0, 0, 5))           # a smear on one side only
        self.assertFalse(agree(0, 0, 10, 300, "smoke"))
        self.assertTrue(agree(0, 0, 10, 300, "smoke", orbit=True))
        self.assertFalse(agree(0, 3, 10, 300, "smoke", orbit=True))

    def test_a_weak_core_never_hides_a_fail_elsewhere(self):
        smear = _fx_tile({(x, 0): (1, GREY) for x in range(FTILE)})
        wide = _fx_tile({(x, y): (1, GREY) for x in range(FTILE) for y in range(3)})
        doc = _fx_case(real=dict(REAL_FX, smoke=(smear, smear)), event={"flame": FX_DARK,
                                                                         "smoke": (wide, wide)},
                       start={"smoke": (wide, wide)}, context="air")[0]
        c = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_FAIL, c.verdict)
        self.assertTrue(any(f.startswith("fx-weak-core:") for f in c.fx.flags))
        # Nor do its unsettled halves cap the fail (PP-9 `2026-11-23_1050`,
        # liquidengine--size1--burn-low: smoke halves 21 and 12 px over an 18 px core).
        for e in doc["fx"]["views"]:
            if e["layer"] == "smoke":
                e["splitHalf"]["odd"]["real"]["lengthPx"] = 1.0
        c = pp.judge_case(doc)
        self.assertEqual((pp.VERDICT_FAIL, ()), (c.verdict, c.fx.unsettled))
        # A judged layer that did not settle still caps (E.4).
        for e in doc["fx"]["views"]:
            if e["layer"] == "flame" and e["route"] == "event":
                e["splitHalf"]["odd"]["real"]["corePx"] = 0
        self.assertEqual(pp.VERDICT_WARN, pp.judge_case(doc).verdict)

    def test_a_skipped_entry_says_so(self):
        c = pp.judge_case(self._faint(300, 2000)[0])
        smoke = [e for e in c.fx.entries if e.layer == "smoke"]
        self.assertEqual({pp.VERDICT_SKIPPED}, {e.verdict for e in smoke})
        self.assertEqual({pp.VERDICT_PASS}, {e.verdict for e in c.fx.entries if e.layer == "flame"})
        self.assertEqual({"skipped"}, {e["verdict"] for e in c.to_dict()["fx"]["entries"]
                                       if e["layer"] == "smoke"})
        # It counts as a pass: the flag raises the case, the routes read pass.
        self.assertEqual((("event", "pass"), ("start", "pass")), c.fx.routes)
        self.assertNotIn(pp.VERDICT_SKIPPED, pp.VERDICTS)
        # Two empty pictures agree: nothing to compare, and the entry says so.
        smear = _fx_tile({(x, 0): (1, GREY) for x in range(FTILE)})
        for real, ghost, skipped in ((FX_DARK, FX_DARK, False), ((smear, smear), FX_DARK, True),
                                     (FX_DARK, (smear, smear), True)):
            e = pp.judge_case(_fx_case(real=dict(REAL_FX, smoke=real), event={"smoke": ghost})[0])
            got = {x.verdict for x in e.fx.entries if x.layer == "smoke" and x.route == "event"}
            self.assertEqual({pp.VERDICT_SKIPPED if skipped else pp.VERDICT_EMPTY}, got)
            self.assertEqual((("event", "pass"), ("start", "pass")), e.fx.routes)
        self.assertNotIn(pp.VERDICT_EMPTY, pp.VERDICTS)
        gone = pp.judge_case(_fx_case(event=_broken("off"))[0])
        self.assertIn(pp.VERDICT_FAIL, {x.verdict for x in gone.fx.entries if x.layer == "flame"})

    def test_the_real_vs_real_control_skips_two_weak_cores_and_no_more(self):
        doc = _fx_case(case_id="ctl-fx-real-vs-real", control=True)[0]
        smoke = [e for e in doc["fx"]["views"] if e["layer"] == "smoke"]
        self.assertEqual(4, len(smoke))
        for e in smoke:
            e["real"]["corePx"] = e["ghost"]["corePx"] = 0
            e["compare"].update(originDeltaPx=-29.0, lengthRatio=1.373)
        self.assertEqual((pp.CONTROLS_OK, ""), pp.judge_fx_control("ctl-fx-real-vs-real", doc))
        smoke[0]["ghost"]["corePx"] = 64
        self.assertEqual((pp.CONTROLS_BAD, "fails origin,length"), pp.judge_fx_control("ctl-fx-real-vs-real", doc))

    def test_a_dim_plume_only_warns(self):
        dim = (60, 30, 15)
        c = pp.judge_case(_fx_case(event={"flame": (_plume(rgb=dim), _disc(rgb=dim))})[0])
        self.assertEqual(pp.VERDICT_WARN, c.verdict)
        self.assertTrue(all(":brightness=" in r for r in c.reasons), c.reasons)

    RCS = {"input": [1, 0, 0], "predicted": [0, 1], "fired": [0, 1], "nozzles": 4,
           "ghostHidden": 2, "powerRatio": 0.5}

    def test_an_rcs_case_never_fails_on_length_width_or_brightness(self):
        small = {"flame": (_plume(length=12, y0=22, width=4, rgb=(40, 20, 10)), _disc(rgb=(40, 20, 10)))}
        doc, _m, tiles = _fx_case(family="rcs", state="rcs-fire", event=small, rcs=self.RCS,
                                  all_={"flame": (_plume(y0=2, width=40, rgb=GREEN), _disc(20))})
        self.assertEqual([], pp.fx_block_problems(doc))
        self.assertEqual([], pp.recompute_fx_case(doc, _fx_atlas(doc, tiles)))
        c = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_WARN, c.verdict, c.reasons)
        # The ghost's 24 px core on the 34 px tile is the weak one of a pair: named, still judged.
        self.assertTrue(all(":core-iou=" in r or r.startswith("flag:fx-weak-core:event:")
                            for r in c.reasons), c.reasons)
        self.assertEqual("rcs-known-difference:nozzles=2/4,power=0.500", c.fx.flags[0])
        d = c.to_dict()["fx"]["rcs"]
        self.assertEqual(0.5, d["powerRatio"])
        row = next(r for r in d["reportedOnly"]
                   if (r["route"], r["view"], r["layer"]) == ("event", "fx-far", "flame"))
        self.assertAlmostEqual(11.0 / 33.0, row["length"])
        self.assertAlmostEqual(3.0 / 9.0, row["width"])
        self.assertAlmostEqual(0.2, row["brightness"])
        # The ghost-all rows are written and recomputed, never judged.
        self.assertEqual(8, sum(1 for e in doc["fx"]["views"] if e["route"] == "all"))
        self.assertEqual({"event", "start"}, {e.route for e in c.fx.entries})
        # The same gap on a plume fails length and width.
        self.assertEqual({"length", "width"}, {m for ms in _fx_fails(_fx_case(event=small)[0]).values()
                                               for m in ms})

    RCS_ONE = dict(RCS, predicted=[0], fired=[0])

    def test_an_rcs_case_still_fails_on_the_judged_measures(self):
        for name in ("off", "shifted-along", "shifted-across", "turned", "hue", "offset-section"):
            with self.subTest(name):
                doc = _fx_case(family="rcs", state="rcs-fire", rcs=self.RCS_ONE, event=_broken(name))[0]
                self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)

    def test_a_fan_of_puffs_is_not_judged_on_one_line(self):
        # A block firing 2 nozzles: one direction and one centroid fitted to the fan turn with
        # their brightness, so direction, lateral and the cross-section offset are left out ...
        for name in ("shifted-across", "turned", "offset-section"):
            with self.subTest(name):
                doc = _fx_case(family="rcs", state="rcs-fire", rcs=self.RCS, event=_broken(name))[0]
                c = pp.judge_case(doc)
                self.assertNotEqual(pp.VERDICT_FAIL, c.verdict, c.reasons)
                self.assertFalse([r for r in c.reasons if any(
                    k in r for k in (":direction=", ":lateral=", "cross-section=offset"))], c.reasons)
        # ... and a fan that is missing, shifted along its axis or another colour still fails.
        for name in ("off", "shifted-along", "hue", "thin-section"):
            with self.subTest(name):
                doc = _fx_case(family="rcs", state="rcs-fire", rcs=self.RCS, event=_broken(name))[0]
                self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict, name)
        self.assertTrue(pp.fx_rcs_multi_puff(_fx_case(family="rcs", state="rcs-fire", rcs=self.RCS)[0]))
        self.assertFalse(pp.fx_rcs_multi_puff(_fx_case(family="rcs", state="rcs-fire", rcs=self.RCS_ONE)[0]))
        self.assertFalse(pp.fx_rcs_multi_puff(_fx_case()[0]))

    def test_the_known_difference_flag(self):
        kd = lambda **rcs: pp.fx_rcs_known_difference({"fx": {"family": "rcs", "rcs": rcs}})  # noqa: E731
        self.assertEqual("rcs-known-difference:nozzles=1/4,power=null",
                         kd(fired=[2], nozzles=[0, 1, 2, 3], powerRatio=None))
        self.assertEqual("rcs-known-difference:nozzles=4/4,power=0.900",
                         kd(fired=4, nozzles=4, powerRatio=0.9))
        self.assertIsNone(kd(fired=4, nozzles=4, powerRatio=1.0))
        self.assertIsNone(kd(fired=None, nozzles=4, powerRatio=1.0))
        # A written flag stands; no second one is derived beside it.
        doc = _fx_case(family="rcs", state="rcs-fire", rcs=self.RCS)[0]
        doc["flags"] = ["rcs-known-difference:nozzles=1/4,power=0.250"]
        c = pp.judge_case(doc)
        self.assertEqual(("rcs-known-difference:nozzles=1/4,power=0.250",), c.fx.flags)
        self.assertEqual(pp.VERDICT_PASS, c.verdict)

    def test_a_reference_case_never_fails(self):
        for name in BROKEN_PLUMES:
            with self.subTest(name):
                c = pp.judge_case(_fx_case(event=_broken(name), reference="waterfall")[0])
                self.assertEqual((pp.VERDICT_REFERENCE, pp.VERDICT_FAIL), (c.verdict, c.fx.would_be))
                self.assertEqual(pp.VERDICT_FAIL, c.to_dict()["fx"]["wouldBe"])
        # Nor on its body routes.
        doc = _fx_case(reference="waterfall", ghost=_shifted())[0]
        c = pp.judge_case(doc)
        self.assertEqual((pp.VERDICT_REFERENCE, pp.VERDICT_FAIL), (c.verdict, c.fx.would_be))
        # A setup fault is still an error.
        doc["setup"] = {"status": "state-timeout", "detail": None}
        c = pp.judge_case(doc)
        self.assertEqual((pp.VERDICT_ERROR, None), (c.verdict, c.fx.would_be))
        self.assertEqual(pp.VERDICT_PASS, pp.judge_case(_fx_case(reference="waterfall")[0]).fx.would_be)

    def test_a_reference_marker_on_a_judged_family_is_an_instrument_problem(self):
        doc = _fx_case()[0]
        self._as_family(doc, "heat", "heat-hot", reference="waterfall", views=None)
        self.assertIn("fx.reference=waterfall on a heat case", pp.fx_block_problems(doc))
        doc["views"][0]["colorBlobPx"] = 5000
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)
        doc = _fx_case(event=_broken("off"), reference="other")[0]
        self.assertIn("fx.reference=other on a plume case", pp.fx_block_problems(doc))
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)

    @staticmethod
    def _as_family(doc, family, state, **fx_values):
        doc["state"] = doc["stateProof"]["state"] = state
        doc["fx"]["family"] = doc["stateProof"]["family"] = family
        doc["fx"].update(fx_values)

    def test_the_family_must_agree_with_the_case(self):
        # The family is what decides whether the FX is judged at all.
        for family in ("light", "heat"):
            doc = _fx_case(event=_broken("off"))[0]
            doc["fx"].update({"family": family, "plate": {"litPct": 0.4}})
            self.assertIn("fx.family=%s on a burn-full case" % family, pp.fx_block_problems(doc))
            self.assertEqual(pp.VERDICT_ERROR, pp.judge_case(doc).verdict)
            doc["stateProof"]["family"] = family  # the state word alone still tells
            self.assertEqual(pp.VERDICT_ERROR, pp.judge_case(doc).verdict)
        doc = _fx_case(state="burn-low-m2")[0]
        self.assertEqual([], pp.fx_block_problems(doc))
        for family in ("rcs", None):
            doc["stateProof"]["family"] = family
            self.assertEqual(["fx.family=plume stateProof.family=%s" % family], pp.fx_block_problems(doc))
            self.assertEqual(pp.VERDICT_ERROR, pp.judge_case(doc).verdict)

    def test_a_plume_case_says_which_throttle_drove_it(self):
        drive = {"ignited": True, "currentThrottle": 1.0, "recordedPower": 1.0}
        for state, throttle, main, independent, ok in (
                ("main-full", 1.0, 1.0, False, True), ("main-low-m2", 0.3, 0.3, False, True),
                ("main-low", 0.3, 0.295, False, True),
                ("main-full", 1.0, 0.0, False, False), ("main-full", 1.0, 1.0, True, False),
                ("main-full", 1.0, 1.0, None, False), ("main-full", 1.0, None, False, False),
                ("main-low", 0.3, 1.0, False, False), ("main-low", 1.0, 1.0, False, False),
                ("main-low", None, 0.3, False, False),
                ("burn-full", 1.0, 0.0, True, True), ("burn-low-m1", 0.3, 0.0, True, True),
                ("burn-full", 1.0, None, None, True),  # a sidecar from before the keys
                ("burn-full", 1.0, 1.0, True, False), ("burn-low", 0.3, 0.0, False, False)):
            with self.subTest(state=state, main=main, independent=independent):
                doc = _fx_case(state=state)[0]
                doc["fx"]["throttle"] = throttle
                doc["fx"]["drive"] = dict(drive, mainThrottle=main, independentThrottle=independent)
                problems = pp.fx_block_problems(doc)
                self.assertEqual(ok, not problems, problems)
                self.assertEqual(not ok, pp.judge_case(doc).verdict == pp.VERDICT_ERROR)
        # No drive block at all: an older burn case is not asked, a main case is.
        doc = _fx_case(state="burn-full")[0]
        self.assertEqual([], pp.fx_block_problems(doc))
        doc = _fx_case(state="main-full")[0]
        self.assertIn("on a main-full case", pp.fx_block_problems(doc)[0])
        # A case that never reached its throttle is a setup fault, not a contradiction.
        doc["setup"] = {"status": "state-timeout", "detail": None}
        self.assertEqual([], pp.fx_block_problems(doc))

    def test_a_dark_plate_is_an_error_never_a_pass(self):
        doc = _fx_case()[0]
        for plate in (None, {"litPct": None}, {"litPct": 0.0}, {"litPct": 0.0199}):
            for status in ("ok", "still-animating"):
                with self.subTest(plate=plate, status=status):
                    self._as_family(doc, "light", "lit", plate=plate, views=None)
                    doc["setup"] = {"status": status, "detail": None}
                    self.assertEqual(pp.VERDICT_ERROR, pp.judge_case(doc).verdict)
                    self.assertTrue(any("on an ok case" in p for p in pp.fx_block_problems(doc)))
        doc["setup"] = {"status": "plate-not-lit", "detail": None}
        self.assertEqual([], pp.fx_block_problems(doc))
        self._as_family(doc, "light", "lit", plate={"litPct": 0.02})
        doc["setup"] = {"status": "ok", "detail": None}
        self.assertEqual(pp.VERDICT_PASS, pp.judge_case(doc).verdict)

    def test_an_ok_rcs_case_fired_the_predicted_nozzles(self):
        for rcs in (None, dict(self.RCS, fired=[]), dict(self.RCS, fired=[2, 3]),
                    dict(self.RCS, fired=None), dict(self.RCS, nozzles=1),
                    dict(self.RCS, predicted=None)):
            with self.subTest(rcs):
                doc = _fx_case(family="rcs", state="rcs-fire", rcs=rcs)[0]
                self.assertEqual(pp.VERDICT_ERROR, pp.judge_case(doc).verdict)
                self.assertTrue(any("on an ok case" in p for p in pp.fx_block_problems(doc)))
        doc = _fx_case(family="rcs", state="rcs-fire", rcs=dict(self.RCS, fired=[1, 0]))[0]
        self.assertEqual([], pp.fx_block_problems(doc))

    def test_an_entry_without_an_axis_is_an_instrument_problem(self):
        for axis in (None, dict(FX_AXIS, dirPx=None), dict(FX_AXIS, originPx=None),
                     dict(FX_AXIS, dirPx=[0, 0]), dict(FX_AXIS, dirPx=["a", 1])):
            with self.subTest(axis):
                doc = _fx_case()[0]
                doc["fx"]["views"][0]["axis"] = axis
                self.assertTrue(any("axis" in p for p in pp.fx_block_problems(doc)))
        # Consistently measured without one, the atlas recompute agrees; the shape does not.
        doc, _m, tiles = _fx_case(event=_broken("short"))
        for e in doc["fx"]["views"]:
            rows = ("real-" + e["layer"], "%s-%s" % (pp.FX_ROUTE_ROW[e["route"]], e["layer"]))
            r, g = [pp.fx_measure_tile(tiles[(row, e["view"])], FTILE, 0, 0, FTILE, FN, e["view"], None)
                    for row in rows]
            e.update(axis=None, real=r.measures, ghost=g.measures,
                     compare=pp.fx_compare(e["view"], None, r, g))
        self.assertEqual([], pp.recompute_fx_case(doc, _fx_atlas(doc, tiles)))
        self.assertIn("fx:event:fx-far:flame: no exhaust axis", pp.fx_block_problems(doc))

    def test_a_bottom_view_without_its_nozzle_diameter_warns(self):
        doc = _fx_case()[0]
        for e in doc["fx"]["views"]:
            if e["view"] == "fx-bottom":
                e["axis"] = dict(FX_AXIS, dirPx=None, nozzleDiameterPx=None)
                for block in (e, e["splitHalf"]["even"], e["splitHalf"]["odd"]):
                    block["compare"]["crossSectionOffset"] = None
        self.assertEqual([], pp.fx_block_problems(doc))
        c = pp.judge_case(doc)
        self.assertEqual((pp.VERDICT_WARN, (pp.FLAG_FX_NOZZLE_NOT_MEASURED,)), (c.verdict, c.fx.flags))

    def test_a_lost_or_bent_measure_is_an_instrument_problem_sampled_or_not(self):
        doc = _fx_case(event=_broken("short"))[0]
        for key in pp.FX_COMPARE_KEYS:
            for value in (None, "0.5", float("nan"), True):
                bad = fx.clone(doc)
                for e in bad["fx"]["views"]:
                    if e["compare"][key] is not None:
                        e["compare"][key] = value
                with self.subTest(key=key, value=value):
                    self.assertTrue(pp.fx_block_problems(bad))
        for key in pp.FX_SIDE_MEASURE_KEYS:
            for value in (None, "x", [], 10 ** 400):
                bad = fx.clone(doc)
                bad["fx"]["views"][0]["real"][key] = value
                with self.subTest(key=key, value=str(value)[:8]):
                    self.assertTrue(pp.fx_block_problems(bad))
                    pp.judge_case(bad)  # a verdict, never a raise
        bad = fx.clone(doc)
        bad["fx"]["views"][0]["compare"]["lengthRatio"] = 1.0
        self.assertTrue(any("lengthRatio" in p for p in pp.fx_block_problems(bad)))
        bad = fx.clone(doc)
        bad["fx"]["views"][0]["splitHalf"]["odd"]["real"]["lengthPx"] = None
        self.assertTrue(pp.fx_block_problems(bad))
        bad = fx.clone(doc)
        bad["fx"]["views"][0]["real"]["corePx"] = 10 ** 6  # more core than envelope
        self.assertTrue(pp.fx_block_problems(bad))

    def test_a_case_with_no_real_effect_warns(self):
        c = pp.judge_case(_fx_case(real=NO_FX)[0])
        self.assertEqual((pp.VERDICT_WARN, (pp.FLAG_FX_NO_REAL_EFFECT,)), (c.verdict, c.fx.flags))
        # Smoke alone is an effect (a stock jet draws no flame).
        self.assertEqual(pp.VERDICT_PASS, pp.judge_case(_fx_case(real=dict(REAL_FX, flame=FX_DARK))[0]).verdict)

    def test_unmeasured_structure_lists_warn_and_malformed_ones_are_a_problem(self):
        lists = {"fxMissingOnGhost": [], "fxExtraOnGhost": [], "fxDiffers": [], "lightsDiffer": []}
        for key in ("fxMissingOnGhost", "fxExtraOnGhost"):
            doc = _fx_case(structure=dict(lists, **{key: None}))[0]
            c = pp.judge_case(doc)
            self.assertEqual((pp.VERDICT_WARN, (pp.FLAG_FX_STRUCTURE_NOT_MEASURED,)), (c.verdict, c.fx.flags))
            self.assertEqual([], pp.fx_block_problems(doc))
            for bad in ({"key": "a"}, 3):
                self.assertTrue(pp.fx_block_problems(_fx_case(structure=dict(lists, **{key: bad}))[0]))
        doc = _fx_case()[0]
        doc["fx"]["structure"].pop("fxExtraOnGhost")
        self.assertTrue(pp.fx_block_problems(doc))

    @staticmethod
    def _loosen(doc, route="event", layer="flame", views=pp.FX_VIEWS, side="real"):
        """Unsettles the entries named: their odd half's length is 0.89 of the even one's (the
        axis view has none: its core goes to 0)."""
        for e in doc["fx"]["views"]:
            if (e["route"], e["layer"]) == (route, layer) and e["view"] in views:
                m = e["splitHalf"]["odd"][side]
                if m["lengthPx"] is None:
                    m["corePx"] = 0
                else:
                    m["lengthPx"] *= 0.89

    def test_the_cap_never_holds_a_missing_effect(self):
        # size1p5.tank.05 draws smoke alone, and its real halves' width (79 / 88 px) unsettle all
        # of it: the whole ghost smoke could go without a fail.
        for layer, reason in (("flame", "fx-missing"), ("smoke", "smoke-missing")):
            for side in ("real", "ghost"):
                doc = _fx_case(event={layer: FX_DARK})[0]
                self._loosen(doc, layer=layer, side=side)
                c = pp.judge_case(doc)
                self.assertEqual(pp.VERDICT_FAIL, c.verdict)
                standing = {f.reason for e in c.fx.entries for f in e.findings if not f.capped}
                self.assertEqual({reason}, standing)
        # Shown by one half of the real side alone, it is that half's noise.
        doc = _fx_case(event={"flame": FX_DARK})[0]
        for e in doc["fx"]["views"]:
            if (e["route"], e["layer"]) == ("event", "flame"):
                e["splitHalf"]["odd"]["real"]["corePx"] = 0
        c = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_WARN, c.verdict)
        self.assertIn("capped:event:fx-far:flame:fx-missing", pp.fx_unmeasured(c))

    def test_an_unsettled_entry_caps_its_own_fails_at_warn(self):
        doc = _fx_case(event=_broken("turned"))[0]
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)
        self._loosen(doc)
        c = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_WARN, c.verdict)
        self.assertEqual(pp.REASON_FX_UNSETTLED, c.reasons[-1])
        self.assertIn(pp.CAP_FX_UNSETTLED, c.fx.flags)
        self.assertTrue(c.fx.unsettled[0].startswith("event:fx-side-a:flame:real length even="))
        capped = [f for e in c.fx.entries if e.layer == "flame" and e.route == "event" for f in e.findings]
        self.assertEqual({("direction", pp.VERDICT_WARN, True)}, {(f.measure, f.level, f.capped) for f in capped})
        self.assertEqual({True}, {r["capped"] for e in c.to_dict()["fx"]["entries"] for r in e["reasons"]})
        # One unsettled entry says nothing about the others: the plume is turned in two more views.
        doc = _fx_case(event=_broken("turned"))[0]
        self._loosen(doc, views=("fx-side-a",))
        c = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_FAIL, c.verdict)
        self.assertNotIn(pp.REASON_FX_UNSETTLED, c.reasons)
        self.assertIn(pp.CAP_FX_UNSETTLED, c.fx.flags)
        self.assertEqual({"fx-side-a": pp.VERDICT_WARN, "fx-side-b": pp.VERDICT_FAIL,
                          "fx-bottom": pp.VERDICT_PASS, "fx-far": pp.VERDICT_FAIL},
                         {e.view: e.verdict for e in c.fx.entries if (e.route, e.layer) == ("event", "flame")})
        # The other route's fails are not this one's.
        doc = _fx_case(event=_broken("turned"), start=_broken("turned"))[0]
        self._loosen(doc)
        self.assertEqual((("event", pp.VERDICT_WARN), ("start", pp.VERDICT_FAIL)), pp.judge_case(doc).fx.routes)

    def test_the_cap_never_holds_what_no_sample_decides(self):
        lists = {"fxMissingOnGhost": ["fx_a<b"], "fxExtraOnGhost": [], "fxDiffers": [], "lightsDiffer": []}
        doc = _fx_case(structure=lists)[0]
        self._loosen(doc)
        c = pp.judge_case(doc)  # a rendered asset the ghost lacks
        self.assertEqual((pp.VERDICT_FAIL, pp.VERDICT_FAIL), (c.verdict, c.fx.verdict))
        doc = _fx_case(event=_broken("turned"))[0]
        self._loosen(doc)
        doc["views"][0]["colorBlobPx"] = 10 ** 6  # the body route (PP-9's nozzle glow)
        c = pp.judge_case(doc)
        self.assertEqual((pp.VERDICT_FAIL, pp.VERDICT_WARN), (c.verdict, c.fx.verdict))
        self.assertNotIn(pp.REASON_FX_UNSETTLED, c.reasons)

    def test_smoke_unsettled_in_one_view_is_unsettled_in_all(self):
        # The shape of PP-9 `2026-11-23_1050`, solidbooster1-1 (real smoke core 0 in every view,
        # stray puffs, one view's halves 18 and 12 px long), in the air, where smoke is judged.
        # In orbit the orbit smoke rule leaves it unjudged (FxNoiseRuleTests).
        smear = _fx_tile({(x, 0): (1, GREY) for x in range(FTILE)})
        doc = _fx_case(real=dict(REAL_FX, smoke=(smear, smear)), context="air",
                       event={"smoke": REAL_FX["smoke"]}, start={"smoke": REAL_FX["smoke"]})[0]
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)
        for route in ("event", "start"):
            self._loosen(doc, route, "smoke", ("fx-side-b",))
        c = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_WARN, c.verdict)
        self.assertEqual({"smoke-extra"}, {f.reason for e in c.fx.entries for f in e.findings if f.capped})
        # Held, but said: the gate asks whether the baseline runs show it too.
        self.assertEqual({"capped:%s:%s:smoke:smoke-extra" % (r, v) for r in ("event", "start") for v in pp.FX_VIEWS},
                         set(pp.fx_unmeasured(c)))
        # A flame's views are judged apart (above), and smoke never caps a flame.
        doc = _fx_case(event=_broken("off"))[0]
        self._loosen(doc, layer="smoke")
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)

    def test_a_fail_stands_only_when_both_halves_show_it(self):
        # In every case, settled or not: whether the halves of another entry agree says nothing
        # about this one.
        def judged(name, spoil, loose):
            # An air case: its smoke is judged (orbit smoke is not, FxNoiseRuleTests), so a
            # loosened smoke entry is the case's unsettled entry.
            doc = _fx_case(event=_broken(name), context="air")[0]
            if loose:
                self._loosen(doc, layer="smoke")  # the case has an unsettled entry
            for e in doc["fx"]["views"]:
                if (e["route"], e["layer"]) == ("event", "flame"):
                    spoil(e)
            return pp.judge_case(doc)

        for name, key, agree, other in (
                ("wide", "widthRatio", 1.0, 0.5), ("shifted-along", "originDeltaPx", 0.0, -30.0),
                ("shifted-across", "lateralOffsetPx", 0.0, -30.0), ("turned", "directionDeg", 0.0, -60.0)):
            with self.subTest(name):
                for loose in (True, False):
                    self.assertEqual(pp.VERDICT_FAIL, judged(name, lambda e: None, loose).verdict)
                    for value in (agree, other):  # one half passes, or fails the other way
                        for half in pp.FX_SPLIT_HALF_KEYS:
                            c = judged(name, lambda e: e["splitHalf"][half]["compare"].update({key: value}),
                                       loose)
                            self.assertEqual(pp.VERDICT_WARN, c.verdict, (name, value, half, loose))
                            self.assertIn(pp.REASON_FX_UNSETTLED, c.reasons)
                            self.assertEqual(loose, pp.CAP_FX_UNSETTLED in c.fx.flags)
        # Presence too: an effect one half of the samples alone drew is not an extra one.
        doc = _fx_case(real=dict(REAL_FX, flame=FX_DARK), event={"flame": REAL_FX["flame"]})[0]
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)
        for e in doc["fx"]["views"]:
            if (e["route"], e["layer"]) == ("event", "flame"):
                e["splitHalf"]["odd"]["ghost"]["corePx"] = 0
        self.assertEqual(pp.VERDICT_WARN, pp.judge_case(doc).verdict)

    def test_the_half_rule_needs_the_halves(self):
        # A fail whose halves were not written does not stand, and fx_block_problems
        # (INVALID parity-instrument, every captured case) is what that sweep reads.
        doc = _fx_case(event=_broken("wide"))[0]
        for e in doc["fx"]["views"]:
            e["splitHalf"] = None
        self.assertEqual(pp.VERDICT_WARN, pp.judge_case(doc).verdict)
        self.assertTrue(pp.fx_block_problems(doc))

    def test_a_measure_noisy_against_itself_is_capped(self):
        def doc_of(side, dx):
            doc = _fx_case(event=_broken("offset-section"))[0]
            for e in doc["fx"]["views"]:
                if e["view"] == "fx-bottom" and e["layer"] == "flame":
                    e["splitHalf"]["odd"][side]["coreCentroid"][0] += dx
            return doc

        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc_of("real", 0.0)).verdict)
        for side in ("real", "ghost"):
            c = pp.judge_case(doc_of(side, 20.0))
            self.assertEqual(pp.VERDICT_WARN, c.verdict)
            e = next(e for e in doc_of(side, 20.0)["fx"]["views"]
                     if (e["route"], e["view"], e["layer"]) == ("event", "fx-bottom", "flame"))
            self.assertEqual({"crossSectionOffset"}, set(pp.fx_self_failing(e, False)))
            # A centre that jitters against itself says nothing about the area, nor a hue that
            # does about the chromaticity.
            doc = _fx_case(event=_broken("thin-section"))[0]
            for e in doc["fx"]["views"]:
                if e["view"] == "fx-bottom" and e["layer"] == "flame":
                    e["splitHalf"]["odd"][side]["coreCentroid"][0] += 20.0
            self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)
        doc = _fx_case(event=_broken("hue"))[0]
        for e in doc["fx"]["views"]:
            for h in pp.FX_SPLIT_HALF_KEYS:
                if e["layer"] == "flame":
                    e["splitHalf"][h]["real"]["hueHistogram"] = [1.0 if i == (h == "odd") else 0.0 for i in range(12)]
        c = pp.judge_case(doc)
        standing = {f.key for e in c.fx.entries for f in e.findings if f.level == pp.VERDICT_FAIL}
        self.assertEqual({"chromaDistance"}, standing)
        for e in doc["fx"]["views"]:
            if (e["route"], e["view"], e["layer"]) == ("event", "fx-bottom", "flame"):
                self.assertEqual({"hueL1"}, set(pp.fx_self_failing(e, False)))
        e = next(e for e in doc_of("ghost", 20.0)["fx"]["views"]
                 if (e["route"], e["view"], e["layer"]) == ("event", "fx-bottom", "flame"))
        # A malformed half proves no noise (fx_block_problems is the finding).
        e["splitHalf"]["odd"]["ghost"]["hueHistogram"] = "x"
        self.assertEqual(frozenset(), pp.fx_self_failing(e, False))
        e["axis"] = {"originPx": [0, 0], "dirPx": None, "nozzleDiameterPx": "x"}
        self.assertEqual(frozenset(), pp.fx_self_failing(e, False))
        # Nor does an integer whose square no double holds, and the judge does not raise on it.
        big = 10 ** 200
        for spoil in (lambda x: x["axis"].update(dirPx=[big, 0]),
                      lambda x: x["splitHalf"]["odd"]["real"].update(coreCentroid=[big, 0]),
                      lambda x: x["splitHalf"]["odd"]["ghost"].update(chromaticity=[big, 0])):
            doc = doc_of("real", 0.0)
            for x in doc["fx"]["views"]:
                if x["axis"] is not None:
                    x["axis"] = dict(x["axis"])
                spoil(x)
            self.assertEqual("engine--default--burn-full--0000aaaa", pp.judge_case(doc).case_id)

    def test_an_unsettled_case_lowers_nothing_else(self):
        doc = _fx_case()[0]
        doc["fx"]["views"][0]["splitHalf"]["odd"]["real"]["lengthPx"] *= 0.89
        c = pp.judge_case(doc)
        self.assertEqual((pp.VERDICT_PASS, (pp.CAP_FX_UNSETTLED,)), (c.verdict, c.fx.flags))
        # The unjudged ghost-all rows cap nothing.
        doc = _fx_case(family="rcs", state="rcs-fire", rcs=self.RCS, event=_broken("off"))[0]
        e = next(e for e in doc["fx"]["views"] if e["route"] == "all")
        e["splitHalf"]["odd"]["ghost"]["lengthPx"] = 1.0
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)

    def test_the_split_half_rule(self):
        def halves(even, odd, layer="flame"):
            blank = {"corePx": 0, "lengthPx": None, "widthPx": None}
            return pp.fx_split_half_disagreement({"layer": layer, "real": {"corePx": 64}, "splitHalf": {
                "even": {"real": blank, "ghost": dict(blank, **even)},
                "odd": {"real": blank, "ghost": dict(blank, **odd)}}})
        self.assertIsNone(halves({"lengthPx": 100.0}, {"lengthPx": 90.0}))
        self.assertEqual("ghost length even=100.000 odd=89.900",
                         halves({"lengthPx": 100.0}, {"lengthPx": 89.9}))
        self.assertIsNone(halves({"lengthPx": 100.0}, {"lengthPx": None}))
        self.assertEqual("ghost width even=10.000 odd=12.000", halves({"widthPx": 10.0}, {"widthPx": 12.0}))
        self.assertEqual("ghost presence even=64 odd=0", halves({"corePx": 64}, {}))
        self.assertIsNone(halves({"corePx": 255}, {}, "smoke"))
        # Both whole-set cores weak: stray particles, no convergence to read. One is not enough.
        for real, ghost, settled in ((63, 63, True), (0, 0, True), (64, 0, False), (0, 64, False)):
            e = {"layer": "smoke", "real": {"corePx": real}, "ghost": {"corePx": ghost}, "splitHalf": {
                "even": {"ghost": {"corePx": 441, "lengthPx": 21.0}}, "odd": {"ghost": {"corePx": 0, "lengthPx": 12.0}}}}
            self.assertEqual(settled, pp.fx_split_half_disagreement(e) is None, (real, ghost))
        side, _atlas = _fx_fixture()
        self.assertEqual([None] * 16, [pp.fx_split_half_disagreement(e) for e in side["fx"]["views"]])

    def test_a_body_difference_still_fails_the_case(self):
        c = pp.judge_case(_fx_case(ghost=_shifted())[0])
        self.assertEqual((pp.VERDICT_FAIL, pp.VERDICT_PASS), (c.verdict, c.fx.verdict))

    def test_the_fx_structure_raise(self):
        s = {"fxMissingOnGhost": [{"key": "fx-smoke", "rendered": False}], "fxExtraOnGhost": [],
             "fxDiffers": ["a", "b"], "lightsDiffer": []}
        c = pp.judge_case(_fx_case(structure=s)[0])
        self.assertEqual((pp.VERDICT_PASS, 2), (c.verdict, c.fx.structure["fxDiffers"]))
        for entry in ({"key": "fx-flame", "rendered": True}, {"key": "fx-flame"}, "fx-flame"):
            with self.subTest(entry=entry):
                c = pp.judge_case(_fx_case(structure=dict(s, fxMissingOnGhost=[entry]))[0])
                self.assertEqual(pp.VERDICT_FAIL, c.verdict)
                self.assertIn("missing-fx:fx-flame", c.reasons)
        c = pp.judge_case(_fx_case(structure=dict(s, fxExtraOnGhost=["x"]))[0])
        self.assertIn("extra-fx:x", c.reasons)
        doc = _fx_case()[0]
        doc["fx"]["structure"] = None
        c = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_WARN, c.verdict)
        self.assertIn("flag:" + pp.FLAG_FX_STRUCTURE_NOT_MEASURED, c.reasons)

    def test_a_case_without_its_entries_is_an_error(self):
        doc = _fx_case()[0]
        doc["fx"]["views"].pop()
        c = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_ERROR, c.verdict)
        self.assertIn("fx-no-entries:1 lost, first start:fx-far:smoke", c.reasons)
        self.assertTrue(any("lacks 1 entr" in p for p in pp.fx_block_problems(doc)))
        doc["fx"]["views"] = None
        self.assertEqual(pp.VERDICT_ERROR, pp.judge_case(doc).verdict)

    def test_the_tags_are_judged_not_caps(self):
        doc = _fx_case(event=_broken("short"))[0]
        doc["tags"] = ["fx-not-plateaued:ghost"]
        doc["fx"]["plateau"] = {"real": {"signal": "coverage", "settled": False, "waitS": 8.0}}
        doc["fx"]["framing"] = {"near": 1.0, "far": 80.0, "clamped": True}
        c = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_FAIL, c.verdict)
        self.assertEqual(("fx-not-plateaued:ghost", "fx-not-plateaued:real", "fx-framing-clamped"),
                         c.fx.flags)

    def test_a_lamps_flame_layer_is_reference(self):
        doc = _fx_case(event=_broken("off"))[0]
        self._as_family(doc, "light", "lit", plate={"litPct": 0.4})
        c = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_PASS, c.verdict, c.reasons)
        self.assertTrue(all(e.reference for e in c.fx.entries))
        self.assertIn(pp.VERDICT_FAIL, {e.verdict for e in c.fx.entries})
        # The plate pictures (the body routes) stay judged.
        doc["views"][0]["colorBlobPx"] = 5000
        self.assertEqual(pp.VERDICT_FAIL, pp.judge_case(doc).verdict)

    def test_a_non_fx_case_has_no_fx_half(self):
        c = pp.judge_case(_state_case("a--default--deployed--00000000")[0])
        self.assertIsNone(c.fx)
        self.assertNotIn("fx", c.to_dict())

    def test_the_block_shape(self):
        doc = _fx_case()[0]
        for what, mutate in (
                ("family", lambda f: f.update(family="warp")),
                ("samples", lambda f: f.update(samples=None)),
                ("a compare key", lambda f: f["views"][0]["compare"].pop("hueL1")),
                ("a side key", lambda f: f["views"][0]["ghost"].pop("corePx")),
                ("a float count", lambda f: f["views"][0]["ghost"].update(corePx=1.5)),
                ("hue bins", lambda f: f["views"][0]["real"].update(hueHistogram=[0.0] * 11)),
                ("an axis key", lambda f: f["views"][0]["axis"].pop("nozzleDiameterPx")),
                ("the size", lambda f: f["views"][0].update(width=10 ** 6)),
                ("no half", lambda f: f["views"][0]["splitHalf"].update(odd=None)),
                ("half samples", lambda f: f["views"][0]["splitHalf"]["odd"].update(samples=16)),
                ("half side key", lambda f: f["views"][0]["splitHalf"]["even"]["ghost"].pop("widthPx")),
                ("half compare", lambda f: f["views"][0]["splitHalf"]["even"].update(compare=None)),
                ("a repeated entry", lambda f: f["views"].append(fx.clone(f["views"][0]))),
                ("an unknown route", lambda f: f["views"][0].update(route="rcs")),
                ("the fx keys", lambda f: f.pop("drive"))):
            with self.subTest(what):
                bad = fx.clone(doc)
                mutate(bad["fx"])
                self.assertTrue(pp.fx_block_problems(bad))
        bad = fx.clone(doc)
        bad["fx"]["views"] = None
        bad["setup"] = {"status": "state-timeout", "detail": None}
        self.assertEqual([], pp.fx_block_problems(bad))


def _flame_of(rgb):
    return {"flame": (_plume(rgb=rgb), _disc(rgb=rgb))}


@contextlib.contextmanager
def owner_flagged(reason="smoke-extra", todo="PARTPARITY-ORBIT-SMOKE-PUFF-NOISE"):
    """An owner's mark on ``reason`` while the block runs (the committed set may be empty)."""
    saved, pp.OWNER_FLAGGED_REASONS = pp.OWNER_FLAGGED_REASONS, {reason: todo}
    try:
        yield
    finally:
        pp.OWNER_FLAGGED_REASONS = saved


class OwnerFlagTests(unittest.TestCase):
    """A flagged reason stays in sight whatever the case's verdict, and moves none."""

    def setUp(self):
        flag = owner_flagged()
        flag.__enter__()
        self.addCleanup(flag.__exit__, None, None, None)

    def _case(self, **kw):
        real = dict(REAL_FX, smoke=FX_DARK)
        return _fx_case(real=real, event={"smoke": REAL_FX["smoke"]}, start={"smoke": REAL_FX["smoke"]}, **kw)[0]

    def test_a_flagged_finding_marks_the_case(self):
        doc = self._case()
        cv = pp.judge_case(doc)
        self.assertIn("event:fx-side-a:smoke:smoke-extra", cv.reasons)
        self.assertEqual(("smoke-extra",), pp.owner_flags(cv))
        self.assertIn("owner-flagged:smoke-extra", cv.fx.flags)
        self.assertEqual(1, pp.fx_case_counts([cv])["flags"]["owner-flagged"])

    def test_a_capped_one_still_marks_it(self):
        doc = self._case()
        for e in pp.fx_entries(doc):
            if e["layer"] == "smoke":
                e["splitHalf"]["odd"]["ghost"] = dict(e["splitHalf"]["odd"]["ghost"], corePx=0)
        cv = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_WARN, cv.verdict, cv.reasons)
        self.assertEqual(("smoke-extra",), pp.owner_flags(cv))

    def test_the_mark_moves_nothing_and_a_clean_or_reference_case_has_none(self):
        self.assertEqual((), pp.owner_flags(pp.judge_case(_fx_case()[0])))
        self.assertEqual(pp.VERDICT_PASS, pp.judge_case(_fx_case()[0]).verdict)
        ref = pp.judge_case(self._case(reference=pp.REFERENCE_WATERFALL))
        self.assertEqual((pp.VERDICT_REFERENCE, ()), (ref.verdict, pp.owner_flags(ref)))
        flagged = pp.judge_case(self._case())
        saved, pp.OWNER_FLAGGED_REASONS = pp.OWNER_FLAGGED_REASONS, {}
        try:
            plain = pp.judge_case(self._case())
        finally:
            pp.OWNER_FLAGGED_REASONS = saved
        self.assertEqual((plain.verdict, plain.reasons), (flagged.verdict, flagged.reasons))

    def test_the_todo_that_owns_a_committed_flag_is_open(self):
        path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "docs", "dev",
                            "todo-and-known-bugs.md")
        with open(path, encoding="utf-8") as fh:
            text = fh.read()
        committed = self._committed
        for todo in committed.values():
            self.assertIn("\n## %s:" % todo, text, "flag a reason only while its todo is open")
        # The booster smoke is the ghost's fixed defect, its rest noise: no mark on it.
        self.assertNotIn("smoke-extra", committed)

    _committed = dict(pp.OWNER_FLAGGED_REASONS)


def _fx_control(cid):
    """(sidecar, masks, tiles or None) of one FX control whose evidence meets its requirement."""
    empty = fx.empty_mask(STILE)
    if cid == "ctl-heat-events-dropped" or cid.startswith("ctl-plate"):
        heat = cid == "ctl-heat-events-dropped"
        doc, masks = _state_case(cid, family="heat" if heat else "light",
                                 state="heat-hot" if heat else "lit",
                                 context="alone" if heat else "plate")
        doc["views"][1]["colorBlobPx"] = pp.COLOR_BLOB_FAIL_PX + 1
        doc["fx"] = {k: None for k in pp.FX_KEYS}
        doc["fx"]["family"] = "heat" if heat else "light"
        if not heat:
            doc["fx"]["plate"] = {"litPct": 0.4, "lightType": "Spot", "range": 60,
                                  "spotAngle": 30, "cullingMask": 1}
        return doc, masks, None
    broken = {"ctl-fx-plume-off": "off", "ctl-fx-plume-off-air": "off", "ctl-fx-plume-short": "short",
              "ctl-fx-plume-hue": "hue", "ctl-fx-plume-shift": "shifted",
              "ctl-fx-smoke-dropped": "smoke-dropped"}.get(cid)
    event = _broken(broken) if broken else (NO_FX if cid == "ctl-ghost-absent" else None)
    doc, masks, tiles = _fx_case(cid, event=event, control=True,
                                 real=NO_FX if cid == "ctl-empty" else REAL_FX)
    if cid in ("ctl-empty", "ctl-ghost-absent"):
        masks = (empty if cid == "ctl-empty" else _deployed(), empty, empty, empty)
        doc["views"] = [_state_view(v, *masks) for v in fx.VIEWS]
    return doc, masks, tiles


def _write_fx_case(label_dir, doc, masks, tiles):
    _write_state_case(label_dir, doc, masks)
    if tiles is not None:
        with open(os.path.join(label_dir, doc["fxAtlas"]["file"]), "wb") as fh:
            fh.write(gui_mirror.write_png(*_fx_atlas(doc, tiles)))


def _build_fx_sweep(label_dir, cases, settings=None, outcomes=None, controls=None):
    """A COMPLETE FX sweep: every control of the run's set (the point-light one ``n/a`` by
    default; an ``n/a`` control writes no sidecar) and ``cases``, a list of (sidecar, masks,
    tiles or None). Returns the manifest."""
    settings = dict(settings or {"fx": "all"})
    outcomes = dict({"ctl-plate-light-off-point": pp.CONTROLS_NOT_APPLICABLE}, **(outcomes or {}))
    manifest = _build_state_sweep(label_dir, [c[:2] for c in cases], settings=settings,
                                  control_outcomes=outcomes)
    for cid in pp.control_set(settings):
        for name in os.listdir(label_dir):
            if name.startswith(cid + "."):
                os.remove(os.path.join(label_dir, name))
        if outcomes.get(cid) != pp.CONTROLS_NOT_APPLICABLE:
            if (controls or {}).get(cid):
                _write_fx_case(label_dir, *controls[cid])
            else:
                fx.replay_files(("fx", cid), lambda d, cid=cid: _write_fx_case(d, *_fx_control(cid)),
                                label_dir)
    for case in cases:
        _write_fx_case(label_dir, *case)
    manifest["progress"]["controls"] = "ok"
    with open(os.path.join(label_dir, pp.MANIFEST_FILE), "w", encoding="utf-8") as fh:
        fh.write(json.dumps(manifest))
    return manifest


def _judge_fx_dir(label_dir, gating=False, read_png=gui_mirror.read_png):
    return pp.evaluate_sweep(_read_dir(label_dir, "pp7"), RUN_ID, gating, read_png,
                             lambda n: os.path.join(label_dir, n))


def _fx_cases(n=3, **kw):
    return [_fx_case("engine%d--default--burn-full--0000aaa%d" % (i, i), **kw) for i in range(n)]


class FxFewParticleStartTests(unittest.TestCase):
    """The few particle start rule (PARTPARITY-FLAME-START-OF-SIX-PARTICLES): a flame of about six
    live particles does not fail on a start offset the real part's own sample halves show in
    another side view; a steadier or denser flame, or any other difference, still fails."""

    SIX = {"real": 5.8, "ghost": 6.0, "ghostStart": 6.0}

    def _judge(self, scatter, particles, flame=None, view="fx-side-b"):
        doc, _masks, _tiles = _fx_case(event={"flame": flame or (_plume(x0=9), _disc())})
        doc["fx"]["particles"] = {side: {"count": n} for side, n in particles.items()}
        for e in doc["fx"]["views"]:
            if e["view"] == view and e["layer"] == "flame":
                odd = e["splitHalf"]["odd"]
                odd["real"] = dict(odd["real"], originPx=odd["real"]["originPx"] + scatter)
        return pp.judge_fx(doc)

    def test_an_offset_within_the_real_parts_own_scatter_warns_and_names_the_rule(self):
        j = self._judge(5.0, self.SIX)
        side_a = [f for e in j.entries if (e.route, e.view, e.layer) == ("event", "fx-side-a", "flame")
                  for f in e.findings]
        self.assertEqual([("origin", pp.VERDICT_WARN, pp.FLAG_FX_FEW_PARTICLE_START)],
                         [(f.measure, f.level, f.held_by) for f in side_a])
        self.assertIn("flag:few-particle-start", j.reasons)
        self.assertEqual(pp.VERDICT_WARN, j.verdict)

    def test_a_real_flame_that_starts_in_one_place_still_fails_the_ghost(self):
        for scatter, view in ((0.0, "fx-side-b"), (3.0, "fx-side-b"), (5.0, "fx-far")):
            with self.subTest(scatter=scatter, view=view):
                self.assertEqual(pp.VERDICT_FAIL, self._judge(scatter, self.SIX, view=view).verdict)

    def test_a_dense_flame_and_an_uncounted_one_still_fail(self):
        for counts in ({"real": 43.0, "ghost": 43.0}, {"real": 5.8, "ghost": 9.0},
                       {"real": 5.8}, {"real": 0.0, "ghost": 0.0}):
            with self.subTest(counts=counts):
                self.assertEqual(pp.VERDICT_FAIL, self._judge(5.0, counts).verdict)

    def test_any_other_failing_measure_keeps_every_fail_standing(self):
        for name in ("shifted", "shifted-across", "short", "wide", "turned", "hue"):
            with self.subTest(name=name):
                j = self._judge(6.0, self.SIX, _broken(name)["flame"])
                self.assertEqual(pp.VERDICT_FAIL, j.verdict)


class FxNoiseRuleTests(unittest.TestCase):
    """The judge's noise rules (design E.4, "What the judge leaves to the picture's own noise"):
    each leaves a recorded difference unjudged only where the picture's own noise explains it,
    and each has a cell where a real difference of the same kind still reds."""

    @staticmethod
    def _entry(real=None, ghost=None, compare=None, view="fx-side-a", layer="flame", **extra):
        base = dict({k: None for k in pp.FX_SIDE_MEASURE_KEYS}, corePx=5000, envelopePx=6000,
                    saturatedPx=0, originPx=10.0, lengthPx=300.0, widthPx=80.0,
                    coreCentroid=[150.0, 40.0], meanColor=[200.0, 100.0, 50.0],
                    chromaticity=[0.57, 0.29], luminance=120.0, hueHistogram=[0.0] * 12)
        side = lambda d: dict(base, **(d or {}))  # noqa: E731
        e = {"route": "event", "view": view, "layer": layer, "width": 512, "height": 512,
             "real": side(real), "ghost": side(ghost), "compare": compare or {}}
        e.update(extra)
        return e

    def _levels(self, e, rcs=False):
        return [(f.measure, f.level) for f in pp.fx_entry_findings(e, rcs)]

    # --- F6: hue on grey, dim or bin-edge flames ---

    def test_hue_is_not_judged_on_two_grey_flames(self):
        grey = {"meanColor": [26.0, 26.0, 25.0], "hueHistogram": [18, 29, 41, 0, 8, 0, 0, 0, 0, 0, 5, 0]}
        ghost = {"meanColor": [26.0, 25.0, 25.0], "hueHistogram": [9, 58, 18, 0, 9, 0, 0, 0, 0, 0, 6, 0]}
        e = self._entry(grey, ghost, {"hueL1": 0.7863})  # PP-9 OMS at 30 %
        self.assertEqual([], self._levels(e))
        # One coloured side keeps the hue judged: a ghost flame where stock draws grey smoke.
        e = self._entry(grey, dict(ghost, meanColor=[200.0, 100.0, 50.0],
                                   hueHistogram=[0, 0, 0, 0, 0, 0, 0, 90, 10, 0, 0, 0]), {"hueL1": 1.9})
        self.assertEqual([("colour", "fail")], self._levels(e))

    def test_hue_reads_smoothed_histograms(self):
        bins = lambda *pairs: [dict(pairs).get(i, 0.0) for i in range(12)]  # noqa: E731
        # A hue split across a bin edge (PP-7 RK-7: bins 10 / 11 at 0.29 / 0.70 against
        # 0.55 / 0.44) is under the fail line once each bin is spread over its neighbours.
        real, ghost = bins((10, 0.29), (11, 0.70)), bins((10, 0.55), (11, 0.44))
        raw = sum(abs(x / sum(real) - y / sum(ghost)) for x, y in zip(real, ghost))
        self.assertGreater(raw, pp.FX_THRESHOLDS["hueL1Fail"])
        smoothed = pp.fx_hue_l1_smoothed(real, ghost, raw)
        self.assertLess(smoothed, pp.FX_THRESHOLDS["hueL1Fail"])
        # Histograms that do not reproduce the recorded value are not read.
        self.assertEqual(0.9, pp.fx_hue_l1_smoothed(real, ghost, 0.9))
        # A whole bin of shift (30 degrees) still reads 1.0, a fail; the hue control's opposite
        # side of the circle still reads 2.0.
        self.assertAlmostEqual(1.0, pp.fx_hue_l1_smoothed(bins((1, 1.0)), bins((2, 1.0)), 2.0))
        self.assertAlmostEqual(2.0, pp.fx_hue_l1_smoothed(bins((1, 1.0)), bins((7, 1.0)), 2.0))
        e = self._entry({"hueHistogram": bins((1, 1.0))}, {"hueHistogram": bins((2, 1.0))}, {"hueL1": 2.0})
        self.assertEqual([("colour", "fail")], self._levels(e))
        # An unusable histogram keeps the recorded value.
        self.assertEqual(0.6, pp.fx_hue_l1_smoothed(None, bins((1, 1.0)), 0.6))
        self.assertEqual(0.6, pp.fx_hue_l1_smoothed([0] * 12, bins((1, 1.0)), 0.6))

    # --- F7: direction on a short, wide core ---

    def test_direction_is_not_judged_on_a_short_or_wide_real_plume(self):
        turned = {"directionDeg": 31.3}
        # PP-9 LV-T91 smoke: 35 px long, 119 px wide.
        self.assertEqual([], self._levels(self._entry({"lengthPx": 35.0, "widthPx": 119.0}, None, turned)))
        # Long and narrow but under 40 px of a 512 px tile.
        self.assertEqual([], self._levels(self._entry({"lengthPx": 39.0, "widthPx": 10.0}, None, turned)))
        # A real plume that is long enough: a turned ghost fails, even a ghost turned so far that
        # its own shape is short and wide (the rule reads the REAL side only).
        self.assertEqual([("direction", "fail")], self._levels(self._entry(
            {"lengthPx": 300.0, "widthPx": 80.0}, {"lengthPx": 40.0, "widthPx": 300.0}, turned)))

    # --- F5: the cross-section offset of a long plume seen end-on ---

    def test_the_cross_section_offset_line_grows_with_the_plume(self):
        self.assertEqual(0.1, pp.fx_cross_section_offset_line(None))
        self.assertAlmostEqual(0.1 + 0.02 * 2.4, pp.fx_cross_section_offset_line(2.4))
        axis = lambda off, diam: self._entry(None, None, {"crossSectionOffset": off},  # noqa: E731
                                             view="fx-bottom", **{pp.FX_ENTRY_PLUME_DIAMETERS: diam})
        # PP-9 Shrimp: 0.146 at 2.4 nozzle diameters of plume.
        self.assertEqual([], self._levels(axis(0.146, 2.4)))
        # Without a plume length, the 0.10 line.
        self.assertEqual([("cross-section", "fail")], self._levels(axis(0.146, None)))
        # A nozzle really off centre still fails on a long plume (the shift control reads 0.93).
        self.assertEqual([("cross-section", "fail")], self._levels(axis(0.3, 3.0)))
        self.assertEqual([("cross-section", "fail")], self._levels(axis(0.93, 2.9)))

    def test_the_plume_length_is_the_routes_longest_real_side_view(self):
        sc = {"context": "alone", "fx": {"family": "plume", "views": []}}
        entries = [self._entry({"lengthPx": 200.0}), self._entry({"lengthPx": 283.0}, view="fx-side-b"),
                   self._entry({"lengthPx": 900.0}, view="fx-far"),
                   self._entry(None, None, {}, view="fx-bottom", axis={"nozzleDiameterPx": 118.5})]
        got = pp.fx_annotate_entries(sc, entries)
        self.assertAlmostEqual(283.0 / 118.5, got[3][pp.FX_ENTRY_PLUME_DIAMETERS])
        self.assertNotIn(pp.FX_ENTRY_PLUME_DIAMETERS, got[0])
        self.assertTrue(all(e[pp.FX_ENTRY_ORBIT] for e in got))
        self.assertNotIn(pp.FX_ENTRY_ORBIT, entries[0])  # copies: the sidecar is untouched

    # --- F4: orbit smoke puffs ---

    def test_a_core_that_jumps_between_halves_is_unsettled(self):
        u = pp.fx_split_half_core_unsettled
        self.assertEqual("core even=5521 odd=566", u(1256, (5521, 566), 256))      # PP-8 Shrimp
        self.assertEqual("core whole=383 even=1096 odd=2535", u(383, (1096, 2535), 256))
        self.assertIsNone(u(175719, (175788, 175975), 256))   # a steady trail (the smoke control)
        self.assertIsNone(u(200, (240, 30), 256))              # under the layer's minimum
        self.assertEqual("core even=240 odd=30", u(200, (240, 30), 64))

    def _smoke(self, real_core, ghost_core, orbit=True, both=True):
        e = self._entry({"corePx": real_core, "envelopePx": real_core or 10},
                        {"corePx": ghost_core, "envelopePx": ghost_core or 10}, layer="smoke")
        half = {"real": dict(e["real"]), "ghost": dict(e["ghost"]), "compare": {}}
        e["splitHalf"] = {"even": half, "odd": half}
        e[pp.FX_ENTRY_ORBIT], e[pp.FX_ENTRY_SMOKE_BOTH_SIDES] = orbit, both
        return pp.judge_fx_entry(e, False)

    def test_orbit_smoke_both_sides_draw_is_reported_and_never_judged(self):
        # Both sides draw smoke in some view of the route: in vacuum the puffs land in whichever
        # view the samples catch (PP-9 Thumper bottom 2279 px real, 0 ghost), so the entry keeps
        # its would-be verdict and findings, uncapped, and moves nothing.
        for real, ghost in ((388, 0), (0, 337), (2279, 0)):
            j = self._smoke(real, ghost)
            self.assertTrue(j.unjudged)
            self.assertEqual(pp.VERDICT_FAIL, j.verdict)
            self.assertFalse(any(f.capped for f in j.findings))
            self.assertTrue(j.to_dict()["unjudged"])
        # A side with smoke in no view of the route is judged: missing / extra, in orbit too (the
        # smoke-dropped control), and so is any air case.
        for kw in ({"both": False}, {"orbit": False}):
            j = self._smoke(388, 0, **kw)
            self.assertFalse(j.unjudged)
            self.assertNotIn("unjudged", j.to_dict())
            self.assertEqual(pp.VERDICT_FAIL, j.verdict)
        # A flame is never left unjudged by the rule.
        e = self._entry({"corePx": 388}, {"corePx": 0})
        e[pp.FX_ENTRY_ORBIT] = e[pp.FX_ENTRY_SMOKE_BOTH_SIDES] = True
        self.assertFalse(pp.fx_orbit_smoke_unjudged(e))

    def test_a_side_draws_smoke_when_any_smoke_pixel_is_covered_in_some_view(self):
        sc = {"context": "alone", "fx": {"family": "plume", "views": []}}
        def entries(ghost_envelopes):
            return [self._entry({"corePx": 2279, "envelopePx": 3000},
                                {"corePx": 0, "envelopePx": env}, view=v, layer="smoke")
                    for v, env in zip(pp.FX_VIEWS, ghost_envelopes)]
        # Stray ghost puffs in one view only: both sides draw smoke on the route.
        got = pp.fx_annotate_entries(sc, entries((0, 0, 0, 12)))
        self.assertTrue(all(e[pp.FX_ENTRY_SMOKE_BOTH_SIDES] for e in got))
        # A ghost that draws no smoke pixel anywhere (smoke dropped): judged.
        got = pp.fx_annotate_entries(sc, entries((0, 0, 0, 0)))
        self.assertFalse(any(e[pp.FX_ENTRY_SMOKE_BOTH_SIDES] for e in got))
        self.assertFalse(any(pp.fx_orbit_smoke_unjudged(e) for e in got))

    def test_the_orbit_smoke_rule_on_whole_cases(self):
        smear = _fx_tile({(x, 0): (1, GREY) for x in range(FTILE)})
        stray = dict(REAL_FX, smoke=(smear, smear))
        # PP-9 solidBooster.sm.v2 / Thumper shape: real smoke strays, the ghost's trail, or the
        # other way round, in orbit: smoke measured, never judged; the case passes.
        for real, ghost in ((stray, REAL_FX["smoke"]), (REAL_FX, (smear, smear))):
            doc = _fx_case(real=real, event={"smoke": ghost}, start={"smoke": ghost})[0]
            c = pp.judge_case(doc)
            self.assertEqual(pp.VERDICT_PASS, c.verdict, c.reasons)
            smoke = [e for e in c.fx.entries if e.layer == "smoke"]
            self.assertTrue(smoke and all(e.unjudged for e in smoke))
            self.assertFalse(any(":smoke:" in r for r in c.reasons))
            self.assertEqual((), pp.fx_unmeasured(c))
            # The same pictures in the air are judged and fail.
            doc["context"] = "air"
            c = pp.judge_case(doc)
            self.assertEqual(pp.VERDICT_FAIL, c.verdict)
            self.assertTrue(any(":smoke:smoke-" in r for r in c.reasons))
        # Negative controls in orbit. A ghost that draws no smoke at all where the real part
        # draws a trail (the smoke-dropped control's shape), and a ghost that draws a trail
        # where the real part draws none, still fail.
        for real, ghost, reason in ((REAL_FX, FX_DARK, "smoke-missing"),
                                    (dict(REAL_FX, smoke=FX_DARK), REAL_FX["smoke"], "smoke-extra")):
            c = pp.judge_case(_fx_case(real=real, event={"smoke": ghost}, start={"smoke": ghost})[0])
            self.assertEqual(pp.VERDICT_FAIL, c.verdict)
            self.assertTrue(any(r.endswith(":smoke:" + reason) for r in c.reasons))
            self.assertFalse(any(e.unjudged for e in c.fx.entries))
            self.assertTrue(any(fr.group == pp.GROUP_FX_PREFIX + "smoke" for fr in pp.fail_reasons(c)))
        # The rule never touches the flame: a broken flame beside unjudged smoke still fails.
        c = pp.judge_case(_fx_case(real=stray, event=dict(_broken("off"), smoke=REAL_FX["smoke"]))[0])
        self.assertEqual(pp.VERDICT_FAIL, c.verdict)
        self.assertTrue(any(":flame:fx-missing" in r for r in c.reasons))

    def test_the_shape_of_orbit_puffs_is_not_judged_and_air_smoke_is(self):
        def judged(real_core, ghost_core, orbit=True):
            e = self._entry({"corePx": real_core}, {"corePx": ghost_core}, {"directionDeg": 34.6},
                            layer="smoke")
            half = {"real": dict(e["real"]), "ghost": dict(e["ghost"]), "compare": dict(e["compare"])}
            e["splitHalf"] = {"even": half, "odd": fx.clone(half)}
            e[pp.FX_ENTRY_ORBIT], e[pp.FX_ENTRY_SMOKE_BOTH_SIDES] = orbit, True
            return pp.judge_fx_entry(e, False)
        # PP-9 LV-909 at 30 %: a 42 px puff against a 411 px one, turned 34.6 deg; and two full
        # orbit trails: reported, not judged.
        for cores in ((42, 411), (4000, 4100)):
            self.assertTrue(judged(*cores).unjudged)
        # Two full trails in the air are judged on every measure.
        j = judged(4000, 4100, orbit=False)
        self.assertEqual((False, pp.VERDICT_FAIL), (j.unjudged, j.verdict))

    def test_the_smoke_dropped_control_still_fails_in_orbit(self):
        doc = _fx_case(case_id="ctl-fx-smoke-dropped", event={"smoke": FX_DARK}, context="alone")[0]
        c = pp.judge_case(doc)
        self.assertEqual(pp.VERDICT_FAIL, c.verdict)
        self.assertTrue(any(r.endswith(":smoke:smoke-missing") for r in c.reasons))

    # --- F10: an extent warn the plume gives against itself ---

    def test_an_extent_warn_the_side_repeats_against_itself_is_dropped(self):
        def entry(odd_origin):
            e = self._entry(None, None, {"originDeltaPx": -24.0}, view="fx-far")
            e["axis"] = {"originPx": [0.0, 0.0], "dirPx": [1.0, 0.0], "nozzleDiameterPx": 20.0}
            even = {"real": dict(e["real"], originPx=10.0), "ghost": dict(e["ghost"], originPx=10.0)}
            odd = {"real": dict(e["real"], originPx=10.0 + odd_origin), "ghost": dict(e["ghost"], originPx=10.0)}
            for h in (even, odd):
                h["compare"] = {"originDeltaPx": -24.0}
            e["splitHalf"] = {"even": even, "odd": odd}
            return e
        # The real side's own halves differ by 25 px (one stray particle): the warn is its noise.
        self.assertEqual(pp.VERDICT_PASS, pp.judge_fx_entry(entry(25.0), False).verdict)
        # Settled halves keep it.
        self.assertEqual(pp.VERDICT_WARN, pp.judge_fx_entry(entry(0.0), False).verdict)

    # --- F9: nothing drawn at a reached state ---

    def test_no_real_effect_stands_down_when_both_sides_draw_nothing(self):
        def doc(ghost=NO_FX, ignited=True):
            d = _fx_case(real=NO_FX, event=ghost, start=ghost, context="air")[0]
            d["fx"]["drive"] = {"ignited": ignited}
            d["fx"]["plateau"] = {"real": {"settled": True}, "ghost": {"settled": True}}
            return d
        self.assertNotIn(pp.FLAG_FX_NO_REAL_EFFECT, pp.judge_case(doc()).fx.flags)
        # The flag stays when the engine never ignited, or when the ghost draws a plume.
        self.assertIn(pp.FLAG_FX_NO_REAL_EFFECT, pp.judge_case(doc(ignited=False)).fx.flags)
        c = pp.judge_case(doc(ghost={"flame": REAL_FX["flame"]}))
        self.assertIn(pp.FLAG_FX_NO_REAL_EFFECT, c.fx.flags)
        self.assertEqual(pp.VERDICT_FAIL, c.verdict)


class FxSweepTests(unittest.TestCase):
    """evaluate_sweep over a synthetic FX sweep."""

    def setUp(self):
        self.root = tempfile.mkdtemp(prefix="pp-fx-")
        self.addCleanup(shutil.rmtree, self.root, True)
        self.n = 0

    def _dir(self):
        self.n += 1
        return os.path.join(self.root, "s%d" % self.n)

    def _eval(self, cases, gating=False, read_png=gui_mirror.read_png, **kw):
        d = self._dir()
        _build_fx_sweep(d, cases, **kw)
        return _judge_fx_dir(d, gating, read_png)

    def test_a_clean_sweep_reports(self):
        res = self._eval(_fx_cases())
        self.assertEqual((pp.STATUS_REPORT, []), (res.status, res.problems))
        self.assertEqual(3, res.counts["pass"])
        # Every stochastic control and one sampled case are recomputed from their FX atlas.
        fx_ids = [c for c in res.recompute_ids if c.endswith(".fx")]
        self.assertEqual(8 + 1, len(fx_ids), fx_ids)
        self.assertIn("ctl-fx-plume-hue.fx", fx_ids)

    def test_an_air_run(self):
        case = _fx_case("solid--default--burn-full--air--0000aaaa", context="air")
        res = self._eval([case], settings={"fx": "plume", "contexts": "air"})
        self.assertEqual((pp.STATUS_REPORT, []), (res.status, res.problems))
        self.assertEqual(4, len(res.controls.outcomes))

    def test_a_mutated_fx_atlas_is_invalid_instrument(self):
        cases = _fx_cases(1)
        for name in (cases[0][0]["caseId"], "ctl-fx-real-vs-real"):
            with self.subTest(name):
                d = self._dir()
                _build_fx_sweep(d, cases)
                path = os.path.join(d, name + pp.FX_ATLAS_SUFFIX)
                w, h, bpp, px = gui_mirror.read_png(path)
                buf = bytearray(px)
                i = (24 * w + 20) * 4  # a core pixel of real-flame, fx-side-a
                self.assertEqual(255, buf[i + 3])
                buf[i:i + 4] = b"\0\0\0\0"
                with open(path, "wb") as fh:
                    fh.write(gui_mirror.write_png(w, h, bpp, bytes(buf)))
                res = _judge_fx_dir(d)
                self.assertEqual((pp.STATUS_INVALID, pp.INVALID_INSTRUMENT_SUBKIND),
                                 (res.status, res.invalid_subkind))
                self.assertTrue(all(m.startswith(name + " ") for m in res.recompute_mismatches))
                self.assertTrue(any("real.corePx" in m for m in res.recompute_mismatches))

    def test_a_tampered_sidecar_number_is_invalid_instrument(self):
        cases = _fx_cases(1)
        cases[0][0]["fx"]["views"][0]["compare"]["lengthRatio"] += 0.01
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, self._eval(cases).invalid_subkind)

    def test_a_broken_block_is_invalid_instrument_sampled_or_not(self):
        cases = _fx_cases(3)
        for doc, _m, _t in cases:
            doc["fx"]["views"][0]["splitHalf"]["odd"] = None
        res = self._eval(cases)
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)
        self.assertEqual(3, sum("splitHalf.odd: block missing" in m for m in res.recompute_mismatches))

    def test_an_unreadable_or_missing_fx_atlas(self):
        cases = _fx_cases(1)
        d = self._dir()
        _build_fx_sweep(d, cases)
        path = os.path.join(d, cases[0][0]["fxAtlas"]["file"])
        with open(path, "wb") as fh:
            fh.write(b"not a png")
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, _judge_fx_dir(d).invalid_subkind)
        os.remove(path)
        res = _judge_fx_dir(d)
        self.assertEqual(pp.INVALID_INCOMPLETE_SUBKIND, res.invalid_subkind)
        self.assertIn("fxAtlas-missing", res.problems[0])
        doc = cases[0][0]
        doc["fxAtlas"] = None
        self.assertEqual("no-fx-atlas", pp.fx_atlas_problem(doc, ()))
        doc["fxAtlas"], doc["strip"] = {"file": "a"}, {"file": "b", "frames": 12}
        self.assertEqual("strip-missing:b", pp.fx_atlas_problem(doc, ("a",)))
        self.assertIsNone(pp.fx_atlas_problem(doc, ("a", "b")))

    def test_a_row_family_that_is_not_the_sidecars(self):
        d = self._dir()
        _build_fx_sweep(d, _fx_cases(1))
        path = os.path.join(d, pp.MANIFEST_FILE)
        with open(path, encoding="utf-8") as fh:
            manifest = json.load(fh)
        manifest["cases"][0]["family"] = "rcs"
        with open(path, "w", encoding="utf-8") as fh:
            fh.write(json.dumps(manifest))
        res = _judge_fx_dir(d)
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)
        self.assertTrue(any("row family=rcs fx.family=plume" in m for m in res.recompute_mismatches))

    def test_a_capture_that_sees_no_puff_is_invalid_instrument(self):
        kw = dict(family="rcs", state="rcs-fire", rcs=FxJudgeTests.RCS)
        dark = [_fx_case("rcs%d--default--rcs-fire--0000ccc%d" % (i, i), real=NO_FX, **kw) for i in range(2)]
        res = self._eval(dark)
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)
        self.assertEqual(["rcs: the real side of all 2 captured case(s) drew nothing"], res.recompute_mismatches)
        res = self._eval(dark + [_fx_case("rcs9--default--rcs-fire--0000ccc9", **kw)])
        self.assertEqual((pp.STATUS_REPORT, []), (res.status, res.problems))
        self.assertEqual(2, res.counts["warn"])

    def test_a_malformed_control_gives_a_verdict(self):
        for key in ("route", "view", "layer"):
            for value in ([], {}, None, 3):
                with self.subTest(key=key, value=value):
                    doc = _fx_control("ctl-fx-plume-short")[0]
                    doc["fx"]["views"][2][key] = value
                    self.assertEqual(pp.CONTROLS_BAD, pp.judge_fx_control("ctl-fx-plume-short", doc)[0])
        manifest = {"controls": [{"id": ["ctl-empty"], "outcome": "ok"}], "settings": {"fx": "all"}}
        self.assertFalse(pp.check_completeness(manifest, {}).ok)

    def test_no_png_reader_is_an_instrument_problem(self):
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND,
                         self._eval(_fx_cases(1), read_png=None).invalid_subkind)

    def test_reference_cases_are_counted_apart_and_never_gate(self):
        ref = _fx_case("ref--default--burn-full--0000bbbb", reference="waterfall", event=_broken("off"))
        res = self._eval(_fx_cases(1) + [ref], gating=True)
        self.assertEqual((pp.STATUS_PASS, []), (res.status, res.problems))
        self.assertEqual((2, 1, 0, 1), tuple(res.counts[k] for k in ("cases", "pass", "fail", "reference")))
        row = pp.combine([res], True)
        self.assertFalse(row.part_fail)
        self.assertIn(" reference=1", pp.format_summary(row))
        doc = pp.verdicts_document(res, RUN_ID)
        self.assertEqual({"fail": 1}, doc["fx"]["referenceWouldBe"])
        self.assertEqual({"plume": 2}, doc["fx"]["families"])
        self.assertEqual(pp.FX_THRESHOLDS, doc["fx"]["thresholds"])
        self.assertEqual("reference", doc["cases"][1]["verdict"])
        self.assertEqual([], doc["worst"])
        json.dumps(doc)
        # The same plume without the marker gates.
        self.assertEqual(pp.STATUS_FAIL, self._eval(_fx_cases(1, event=_broken("off")), gating=True).status)

    def test_the_document_of_a_non_fx_sweep_is_unchanged(self):
        d = self._dir()
        _build_state_sweep(d, [_state_case("a--default--deployed--00000000")])
        res = _judge_fx_dir(d)
        self.assertEqual((pp.STATUS_REPORT, []), (res.status, res.problems))
        self.assertNotIn("fx", pp.verdicts_document(res, RUN_ID))
        self.assertNotIn("reference", pp.format_summary(pp.combine([res], False)))
        self.assertNotIn("reference", res.counts)

    def test_the_run_shape(self):
        d = self._dir()
        _build_state_sweep(d, [_fx_cases(1)[0][:2]])
        res = _judge_fx_dir(d)
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)
        self.assertTrue(any("carries an fx block" in m for m in res.recompute_mismatches))
        res = self._eval([_state_case("a--default--deployed--00000000") + (None,)])
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)
        self.assertTrue(any("has no fx block in an fx=all run" in m for m in res.recompute_mismatches))


class FxControlTests(unittest.TestCase):
    """The FX control judges and ``n/a`` (design E.5)."""

    ALL_FX = tuple(dict.fromkeys(pp.CONTROL_IDS_FX_ORBIT + pp.CONTROL_IDS_FX_AIR))

    def test_every_control_meets_its_requirement(self):
        for cid in self.ALL_FX:
            with self.subTest(cid):
                self.assertEqual((pp.CONTROLS_OK, ""), pp.judge_fx_control(cid, _fx_control(cid)[0]))

    def test_every_control_is_bad_on_an_intact_pair(self):
        for cid in self.ALL_FX:
            if cid.startswith("ctl-fx-real-vs-real"):
                continue
            with self.subTest(cid):
                intact = _fx_case(cid, control=True)[0]
                intact["fx"]["plate"] = {"litPct": 0.4}
                self.assertEqual(pp.CONTROLS_BAD, pp.judge_fx_control(cid, intact)[0])

    def test_every_control_is_bad_on_a_setup_fault_or_no_sidecar(self):
        for cid in self.ALL_FX:
            with self.subTest(cid):
                doc = _fx_control(cid)[0]
                doc["setup"] = {"status": "state-timeout", "detail": None}
                self.assertEqual((pp.CONTROLS_BAD, "setup state-timeout"), pp.judge_fx_control(cid, doc))
                self.assertEqual((pp.CONTROLS_BAD, "no sidecar"), pp.judge_fx_control(cid, None))

    def test_the_noise_floor_is_not_vacuous_and_reads_every_measure(self):
        self.assertEqual((pp.CONTROLS_BAD, "no real core"),
                         pp.judge_fx_control("ctl-fx-real-vs-real", _fx_control("ctl-empty")[0]))
        for name, (broken, want) in BROKEN_PLUMES.items():
            with self.subTest(name):
                doc = _fx_case("ctl-fx-real-vs-real", event=broken, control=True)[0]
                self.assertEqual((pp.CONTROLS_BAD, "fails " + ",".join(
                    m for m in pp.FX_MEASURES if m in want)), pp.judge_fx_control("ctl-fx-real-vs-real", doc))

    def test_a_control_that_breaks_a_measure_it_must_pass_is_bad(self):
        doc = _fx_case("ctl-fx-plume-short", event={"flame": (_plume(length=20, rgb=GREEN), _disc())},
                       control=True)[0]
        self.assertEqual((pp.CONTROLS_BAD, "colour fails"), pp.judge_fx_control("ctl-fx-plume-short", doc))
        doc = _fx_control("ctl-fx-plume-hue")[0]
        doc["fx"]["views"][0]["compare"]["lengthRatio"] = 0.5
        self.assertEqual((pp.CONTROLS_BAD, "length fails"), pp.judge_fx_control("ctl-fx-plume-hue", doc))
        doc = _fx_control("ctl-fx-plume-shift")[0]
        for e in doc["fx"]["views"]:
            e["compare"]["lateralOffsetPx"] = 0.0
        self.assertEqual((pp.CONTROLS_BAD, "lateral passes"), pp.judge_fx_control("ctl-fx-plume-shift", doc))

    def test_plume_off_needs_a_recorded_ignition(self):
        doc = _fx_control("ctl-fx-plume-off")[0]
        for events in ([], None, [{"type": "EngineThrottle"}]):
            doc["stateProof"]["events"] = events
            self.assertEqual((pp.CONTROLS_BAD, "no EngineIgnited recorded"),
                             pp.judge_fx_control("ctl-fx-plume-off", doc))

    def test_the_plate_floor_and_the_heat_press(self):
        doc = _fx_control("ctl-plate-light-off")[0]
        for lit in (None, 0.019):
            doc["fx"]["plate"]["litPct"] = lit
            self.assertEqual("the real side is under the plate floor",
                             pp.judge_fx_control("ctl-plate-light-off", doc)[1])
        heat = _fx_control("ctl-heat-events-dropped")[0]
        heat["stateProof"]["reached"] = False
        self.assertEqual(pp.CONTROLS_BAD, pp.judge_fx_control("ctl-heat-events-dropped", heat)[0])

    def test_a_missing_entry_is_bad(self):
        doc = _fx_control("ctl-fx-plume-short")[0]
        doc["fx"]["views"].pop()
        self.assertEqual("the event-route entries are incomplete",
                         pp.judge_fx_control("ctl-fx-plume-short", doc)[1])

    def _sweep(self, **kw):
        with tempfile.TemporaryDirectory(prefix="pp-fxc-") as tmp:
            _build_fx_sweep(os.path.join(tmp, "pp7"), _fx_cases(1), **kw)
            return _judge_fx_dir(os.path.join(tmp, "pp7"))

    def test_n_a_is_met_only_for_an_optional_control(self):
        res = self._sweep()
        self.assertEqual((True, pp.STATUS_REPORT), (res.controls.ok, res.status), res.problems)
        self.assertIn(("ctl-plate-light-off-point", "n/a"), res.controls.outcomes)
        res = self._sweep(outcomes={"ctl-plate-light-off-point": "ok"})
        self.assertEqual((True, pp.STATUS_REPORT), (res.controls.ok, res.status), res.problems)
        for cid in ("ctl-plate-light-off", "ctl-fx-plume-off"):
            with self.subTest(cid):
                res = self._sweep(outcomes={cid: "n/a"})
                self.assertEqual(pp.INVALID_CONTROLS_SUBKIND, res.invalid_subkind)
                self.assertIn("%s:n/a" % cid, res.controls.problems)
        self.assertFalse(pp.control_not_applicable("ctl-plate-light-off-point", "bad"))

    def test_a_recorded_ok_is_re_judged(self):
        res = self._sweep(controls={"ctl-fx-plume-shift": _fx_case("ctl-fx-plume-shift", control=True)})
        self.assertEqual(pp.INVALID_CONTROLS_SUBKIND, res.invalid_subkind)
        self.assertEqual(("ctl-fx-plume-shift:recorded-ok-judged-bad(origin passes)",), res.controls.problems)


class FxPressGateTests(unittest.TestCase):
    """The press gate counts the four FX families (design E.5)."""

    @staticmethod
    def _run(family, state, statuses, context="alone", row_family=True, detail=None):
        cases, sidecars = [], {}
        for i, status in enumerate(statuses):
            cid = "p%d--default--%s--0000000%d" % (i, state, i)
            cases.append({"caseId": cid, "state": state, "context": context,
                          "family": family if row_family else None})
            sidecars[cid] = {"state": state, "stateProof": None, "fx": {"family": family},
                             "setup": {"status": status, "detail": detail}}
        return pp.check_state_press({"cases": cases}, sidecars)

    def test_more_than_half_of_each_family(self):
        for family, state, context in (("plume", "burn-full", "alone"), ("rcs", "rcs-fire", "alone"),
                                       ("heat", "heat-hot", "alone"), ("light", "lit", "plate")):
            for status in pp.PRESS_GATE_STATUSES:
                with self.subTest(family=family, status=status):
                    bad = self._run(family, state, [status, status, "ok"], context)
                    self.assertFalse(bad.ok)
                    self.assertEqual(((family, 3, 2),), bad.families)
                    self.assertTrue(self._run(family, state, [status, "ok"], context).ok)

    def test_the_family_falls_back_to_the_fx_block(self):
        self.assertEqual((("rcs", 1, 1),),
                         self._run("rcs", "rcs-fire", ["state-timeout"], row_family=False).families)

    def test_an_rcs_that_never_fires_is_a_dead_press(self):
        s = pp.SETUP_RCS_INPUT_MISMATCH
        self.assertFalse(self._run("rcs", "rcs-fire", [s], detail="predicted=[0,1] fired=[]").ok)
        # Fired the wrong nozzles: a wrong prediction (an error), not a dead press path.
        self.assertTrue(self._run("rcs", "rcs-fire", [s], detail="predicted=[0,1] fired=[2]").ok)
        self.assertTrue(pp.fx_press_failed(s, None, {"fx": {"rcs": {"fired": []}}}))
        self.assertFalse(pp.fx_press_failed(s, "fired=[]", {"fx": {"rcs": {"fired": [1]}}}))
        self.assertFalse(pp.fx_press_failed("ok", "fired=[]", None))

    def test_a_lamp_that_never_lights_is_a_dead_press(self):
        s = pp.SETUP_PLATE_NOT_LIT
        self.assertFalse(self._run("light", "lit", [s, s, "ok"], "plate").ok)
        self.assertTrue(self._run("light", "lit", [s, "ok"], "plate").ok)

    def test_the_sweep_reads_state_press(self):
        cases = _fx_cases(2)
        for doc, _m, _t in cases:
            doc["setup"] = {"status": "state-timeout", "detail": "no EngineIgnited"}
        with tempfile.TemporaryDirectory(prefix="pp-fxp-") as tmp:
            _build_fx_sweep(os.path.join(tmp, "pp7"), cases)
            res = _judge_fx_dir(os.path.join(tmp, "pp7"))
        self.assertEqual(pp.INVALID_STATE_PRESS_SUBKIND, res.invalid_subkind)
        self.assertEqual(2, res.counts["error"])



# ---------------------------------------------------------------------------
# P7 M4: the motion judge. The legacy sweeps first: every stowed / state / FX / burst
# fixture judged through the entry point the motion judge extends (evaluate_sweep, judge_case,
# verdicts_document, format_summary, detail_record) must produce byte for byte the document
# it produced before the motion judge existed. The digests were taken from the tree BEFORE
# the motion judge was added (commit e01045a0f).
# ---------------------------------------------------------------------------

def _legacy_burst_sweep(label_dir):
    """A burst run's sweep in the state-case shape: the burst control set, each control and
    two cases, none with a burst block. Before P9 X5 this pinned that a burst run's judging did
    not move; since X5 it pins that such a run reads INVALID (no burst block anywhere)."""
    settings = {"fx": "explode", "states": "none", "contexts": "air"}
    cases = [_state_case("fueltank%d--default--vessel-explode-x1--air--0000bbb%d" % (i, i),
                         part="fuelTank%d" % i, family="jettison", state="vessel-explode-x1",
                         context="air") for i in range(2)]
    _build_state_sweep(label_dir, cases, settings=settings)
    for cid in pp.control_set(settings):
        doc, masks = _state_case(cid, state="vessel-explode-x1", context="air")
        _write_state_case(label_dir, doc, masks)


def _legacy_sweep_documents(root):
    """(name, text) per legacy fixture: the verdicts document (sorted keys), the summary line
    and the detail record of each sweep, judged with the committed reader."""
    out = []

    def judge(name, sweep, label_dir, gating=False):
        res = pp.evaluate_sweep(sweep, RUN_ID, gating, gui_mirror.read_png,
                                lambda n: os.path.join(label_dir, n))
        row = pp.combine([res], gating)
        text = (json.dumps(pp.verdicts_document(res, RUN_ID), sort_keys=True) + "\n"
                + pp.format_summary(row) + "\n"
                + json.dumps(pp.detail_record(row), sort_keys=True) + "\n")
        out.append((name, text))

    judge("pp1-committed", _fixture_sweep(), PP1)
    d = os.path.join(root, "stowed")
    fx.build_sweep(d, parts=4, tile=STILE, part_ghost_shift=2)
    judge("stowed-synthetic", _read_dir(d), d)
    judge("stowed-synthetic-armed", _read_dir(d), d, gating=True)
    d = os.path.join(root, "stowed-tampered")
    fx.build_sweep(d, parts=2, tile=STILE)
    path = os.path.join(d, "ctl-ghost-scale90" + pp.SIDECAR_SUFFIX)
    with open(path, encoding="utf-8") as fh:
        doc = json.load(fh)
    doc["views"][0]["realOnlyPx"] += 1
    with open(path, "w", encoding="utf-8") as fh:
        fh.write(json.dumps(doc))
    judge("stowed-tampered", _read_dir(d), d)
    d = os.path.join(root, "state")
    _build_state_sweep(d, StateSweepTests._cases() + StateSweepTests._cases("light", 2, start=10)
                       + [_state_case("ant9--default--deployed--00000099", ghost=_shifted())])
    judge("state-clean", _read_dir(d, "pp3"), d)
    d = os.path.join(root, "state-press")
    _build_state_sweep(d, StateSweepTests._cases(failed=3) + StateSweepTests._cases("light", 2, start=10))
    judge("state-press", _read_dir(d, "pp3"), d)
    d = os.path.join(root, "state-air")
    _build_state_sweep(d, [_state_case("chute--default--semi--air--00000001", part="parachuteSingle",
                                       family="parachute", state="semi", context="air")],
                       settings={"states": "all", "contexts": "air"})
    judge("state-air", _read_dir(d, "pp3"), d)
    d = os.path.join(root, "fx")
    _build_fx_sweep(d, _fx_cases())
    judge("fx-clean", _read_dir(d, "pp7"), d)
    d = os.path.join(root, "fx-air")
    _build_fx_sweep(d, [_fx_case("solid--default--burn-full--air--0000aaaa", context="air")],
                    settings={"fx": "plume", "contexts": "air"})
    judge("fx-air", _read_dir(d, "pp7"), d)
    d = os.path.join(root, "burst")
    _legacy_burst_sweep(d)
    judge("burst", _read_dir(d, "pp9"), d)
    return out


class LegacySweepByteIdentityTests(unittest.TestCase):
    """With the motion judge in place, every stowed / state / FX / burst sweep judges byte for
    byte as before it: the verdicts document, the summary line and the detail record of each
    legacy fixture hash to the digests taken from the tree before the motion judge."""

    DIGESTS = (
        ("pp1-committed", "c2da00880c58f7ea8156228bfe37ec108625dc30059793d2c780e3759d4871a8"),
        ("stowed-synthetic", "e35f4e67e79107e70d5a07d27ebf0c00f7c3ec8bce0406cc81db61a60f34ce6b"),
        ("stowed-synthetic-armed", "99a72a70a335c578613e000907b2fd408eb59fac92ed2bd6f080b80a1e5a97be"),
        ("stowed-tampered", "72d4e25a002b488dc7109d481ebc28f90af30b1ffb6c1c0c6115c0401f28b3a3"),
        ("state-clean", "99aefe61b6b51ee7a0a9d16ad13185c82d8e5adb09931b22905b372b898f940b"),
        ("state-press", "2f7e385e74aac0c8850b8efd4d74ba0b4c533875715493e9d2a10a7cc3889c94"),
        ("state-air", "2a8c78631d7b87561cbcbdd32b9830d7a6fec94d7b0248e9f7de417b83fa4387"),
        # fx-clean / fx-air re-pinned by the 2026-11-28 warn-line change: the verdicts document
        # echoes the FX warn lines; no verdict, summary or detail line moved. fx-clean re-pinned
        # again by the orbit smoke rule: its orbit smoke entries carry "unjudged": true; no
        # verdict, reason, summary or detail line moved.
        ("fx-clean", "5bbba9f21e2e2c4fd26a1ce302660d35f42e61d74ce5eff885b153ae3313b8fe"),
        ("fx-air", "f95e79753c8822876ca905c1550529787cab1dfc46109bb4c21564641b49bafd"),
        # Re-pinned by P9 X5 on purpose: the burst judge now judges a burst run, so these
        # legacy burst cases (state-case shape, no burst block) read INVALID(parity-controls)
        # with "no burst block" on every control and every case.
        ("burst", "385fe91299e8ef5f522ee2403ef381f8af03af723b6efd7f0fb2ea822008c9c6"),
    )

    def test_every_legacy_sweep_judges_byte_identically(self):
        import hashlib
        with tempfile.TemporaryDirectory(prefix="pp-legacy-") as root:
            docs = _legacy_sweep_documents(root)
        self.assertEqual([n for n, _ in self.DIGESTS], [n for n, _ in docs])
        for (name, digest), (_n, text) in zip(self.DIGESTS, docs):
            with self.subTest(sweep=name):
                self.assertEqual(digest, hashlib.sha256(text.encode("utf-8")).hexdigest())
                self.assertNotIn('"motion"', text)

    def test_a_legacy_case_never_reaches_the_motion_judge(self):
        doc, _ = _state_case("ant--default--deployed--1")
        self.assertFalse(pp.is_motion_case(doc))
        self.assertIsNone(pp.judge_case(doc).motion)
        self.assertEqual(([], []), pp.motion_recompute({"a": doc}, (), ["a"], [], RUN_ID,
                                                       gui_mirror.read_png, lambda n: n))


# ----- the synthetic motion sidecar and atlas -----

MOTION_VIEWS = ("side-a", "side-b")
MOTION_STEP_S = 0.25
MOTION_SCOUT_S = 0.05


def _ramp(start, dur):
    """A linear motion from ``start`` over ``dur`` seconds (a snap when ``dur`` is 0)."""
    def f(t):
        if dur <= 0:
            return 1.0 if t >= start else 0.0
        return min(1.0, max(0.0, (t - start) / dur))
    return f


def _stairs(start, dur, steps=4):
    """A staircase over the same span: holds of 1 / steps (servo samples)."""
    ramp = _ramp(start, dur)
    return lambda t: 1.0 if ramp(t) >= 1.0 else int(ramp(t) * steps + 1e-9) / steps


def _motion_mask(p):
    """The synthetic part's picture at progress ``p``: a bar that grows by 6 px over the motion."""
    return fx.rect_mask(STILE, 2, 3, 2 + int(round(6 * p)), 6)


def _tol(a, b):
    m = fx.reference_measure(a, b, SAREA)
    return m["realOnlyTolPx"] + m["ghostOnlyTolPx"]


@fx.memo_case
def _motion_case(case_id, part="longAntenna", family="deployable", kind="clip", real=None, ghost=None,
                 frames=17, matched=True, state="motion-deployed", context="alone", status="ok",
                 structure=None, travel_ghost=90.0, ghost_mask=None, frame_flags=None, case_flags=(),
                 module="ModuleDeployableAntenna"):
    """(sidecar, rows of tiles) of one synthetic motion case: real frames every 0.25 s (T = 2 s,
    8 frames per motion), the scout on a 50 ms grid merged with the real offsets, the pose
    progress of both sides from ``real`` / ``ghost`` (functions of the seconds since the press),
    each atlas tile a bar whose length follows its progress (``ghost_mask(k, p)`` overrides the
    same-time ghost tile), the measures and picture progress by the pixel transcription of
    ``_partparity_fixture``, and the timing block motion_timing gives."""
    real = real or _ramp(0.5, 2.0)
    ghost = ghost or real
    rs = [round(k * MOTION_STEP_S, 10) for k in range(frames)]
    grid = [round(i * MOTION_SCOUT_S, 10) for i in range(int(round(rs[-1] / MOTION_SCOUT_S)) + 1)]
    ss = sorted(set(grid + rs))
    sp = [ghost(t) for t in ss]
    rp = [real(t) for t in rs]
    gp = [ghost(t) for t in rs]
    rows = list(pp.motion_atlas_rows(MOTION_VIEWS, matched))
    tiles = {r: [] for r in rows}
    entries = []
    for k, t in enumerate(rs):
        ms = pp.motion_matched_offset(ss, sp, rp[k]) if matched else None
        mp = None if ms is None else ghost(ms)
        real_tile = _motion_mask(rp[k])
        ghost_tile = ghost_mask(k, gp[k]) if ghost_mask else _motion_mask(gp[k])
        matched_tile = fx.empty_mask(STILE) if mp is None else _motion_mask(mp)
        views = []
        for v in MOTION_VIEWS:
            tiles["real:" + v].append(real_tile)
            tiles["ghost:" + v].append(ghost_tile)
            same = fx.view_record(v, real_tile, ghost_tile, STILE)
            rec = {"view": v, "same": {key: same[key] for key in pp.START_KEYS}, "matched": None}
            if matched:
                tiles["ghost-matched:" + v].append(matched_tile)
                if mp is not None:
                    m = fx.view_record(v, real_tile, matched_tile, STILE)
                    rec["matched"] = {key: m[key] for key in pp.START_KEYS}
            views.append(rec)
        flags = list((frame_flags or {}).get(k, ()))
        if matched and ms is None:
            flags.append(pp.FLAG_MOTION_NO_MATCH)
        entries.append({"k": k, "targetS": t, "realS": t, "ut": 100.0 + t,
                        "realClock": 45.0 * rp[k] if kind == pp.MOTION_KIND_SERVO else None,
                        "ghostClock": 45.0 * gp[k] if kind == pp.MOTION_KIND_SERVO else None,
                        "realProgress": rp[k], "ghostProgress": gp[k], "matchedS": ms,
                        "matchedProgress": mp, "imgProgress": {}, "views": views, "flags": flags})
    last = len(rs) - 1
    for k, e in enumerate(entries):
        for r in rows:
            if r.startswith("ghost-matched:") and e["views"][0]["matched"] is None:
                e["imgProgress"][r] = None
                continue
            seq = tiles[r]
            e["imgProgress"][r] = pp.motion_picture_progress(_tol(seq[0], seq[k]), _tol(seq[k], seq[last]))
    block = {
        "family": family, "kind": kind, "module": module, "moduleIndex": 0, "pressUT": 100.0,
        "predictedS": 2.0, "ghostClipS": 2.0, "eventDelayS": 0.02, "ghostStartDelayS": 0.0,
        "framesPerMotion": 8,
        "window": {"endS": rs[-1], "spacingS": MOTION_STEP_S, "capped": False},
        "scout": {"stepS": MOTION_SCOUT_S, "s": ss, "progress": sp},
        "frames": entries,
        "transforms": [{"path": "model/arm", "channel": "rotation", "travelReal": 90.0,
                        "travelGhost": travel_ghost, "real": list(rp), "ghost": list(sp)}],
        "timing": None,
    }
    block["timing"] = pp.motion_timing(pp.motion_series(block))
    doc = fx.sidecar(case_id, part, [], STILE, status)
    doc["state"], doc["context"] = state, context
    doc["flags"] = list(case_flags)
    if structure is not None:
        doc["structure"] = structure
    doc["stateProof"] = {
        "family": family, "module": module, "moduleIndex": 0, "state": state,
        "action": None if kind == pp.MOTION_KIND_SERVO else "Extend", "eventVisible": True,
        "actionResult": None if kind == pp.MOTION_KIND_SERVO else "invoked", "reached": True,
        "waitS": 2.1, "endpoint": {"field": "deployState", "value": "EXTENDED"},
        "events": [{"type": "DeployableExtended", "ut": 100.02, "pid": 100000, "midx": 0}],
        "ghostEvent": "applied", "ghostStart": None,
        "startFirstFrame": {"atTarget": None, "trackerDeg": None},
        "sunTracker": {"targetDeg": None, "eventDeg": None, "startFirstFrameDeg": None},
        "canopy": {"tiltDeg": None, "wobbleDeg": None}, "nodes": None}
    doc["motion"] = block
    doc["motionAtlas"] = {"file": case_id + pp.MOTION_ATLAS_SUFFIX, "tile": STILE, "rows": rows,
                          "cols": [e["k"] for e in entries]}
    return doc, [tiles[r] for r in rows]


def _motion_fault(case_id, family="deployable", status=pp.SETUP_ACTION_FAILED):
    """A motion case whose press failed: no motion block, no atlas."""
    doc = fx.sidecar(case_id, "p", [], STILE, status)
    doc["state"], doc["context"] = "motion-deployed", "alone"
    doc["setup"]["detail"] = "the press threw"
    doc["stateProof"] = {"family": family, "state": "motion-deployed", "action": "Extend",
                         "actionResult": "threw", "reached": False}
    doc["motion"] = None
    doc["motionAtlas"] = None
    return doc, None


def _write_motion_case(label_dir, doc, tiles):
    if tiles is not None:
        with open(os.path.join(label_dir, doc["motionAtlas"]["file"]), "wb") as fh:
            fh.write(gui_mirror.write_png(len(tiles[0]) * STILE, len(tiles) * STILE, 4, _atlas_rows(tiles)))
    with open(os.path.join(label_dir, doc["caseId"] + pp.SIDECAR_SUFFIX), "w", encoding="utf-8") as fh:
        fh.write(json.dumps(doc))


def _motion_controls(cid, perturbed=True):
    """The sidecars one motion control writes, each (sidecar, tiles): the real-vs-real ones a
    single case whose ghost rows are copy B's live frames (no matched row); the slow and late
    ones the altered route under the control's id and the normal route under
    ``<id>--normal``. ``perturbed`` False writes the altered route unaltered."""
    if cid == pp.CONTROL_MOTION_REAL_VS_REAL:
        return [_motion_case(cid, matched=False)]
    if cid == pp.CONTROL_MOTION_REAL_VS_REAL_AIR:
        return [_motion_case(cid, part="parachuteSingle", family="parachute", kind="canopy",
                             state="motion-semi", context="air", matched=False, module="ModuleParachute")]
    if cid == pp.CONTROL_MOTION_GHOST_SLOW:
        kw = dict(part="airbrake1", family="airbrake", kind="surface", frames=21, module="ModuleAeroSurface")
        return [_motion_case(cid, ghost=_ramp(0.5, 4.0) if perturbed else None, **kw),
                _motion_case(pp.motion_normal_id(cid), **kw)]
    if cid == pp.CONTROL_MOTION_GHOST_LATE:
        return [_motion_case(cid, ghost=_ramp(1.5, 2.0) if perturbed else None),
                _motion_case(pp.motion_normal_id(cid))]
    raise ValueError(cid)


def _build_motion_sweep(label_dir, cases, settings=None, outcomes=None, controls=None):
    """A COMPLETE motion-run sweep: the run's control set (the capture primitive's controls in
    the stowed shape, the motion controls from ``controls`` or ``_motion_controls``) and
    ``cases``, a list of (sidecar, tiles or None). Returns the manifest."""
    os.makedirs(label_dir, exist_ok=True)
    settings = dict(settings or {"motion": "all", "frames": "8"})
    ids = pp.control_set(settings)
    settings.setdefault("controlSet", ",".join(ids))
    four = lambda m: [m] * len(fx.VIEWS)  # noqa: E731
    body = fx.rect_mask(STILE, 3, 3, 6, 6)
    empty = fx.empty_mask(STILE)
    for cid in ids:
        if cid in pp.MOTION_CONTROL_IDS:
            def write(d, cid=cid):
                for doc, tiles in (controls or {}).get(cid) or _motion_controls(cid):
                    _write_motion_case(d, doc, tiles)
            if (controls or {}).get(cid):
                write(label_dir)
            else:
                fx.replay_files(("motion", cid), write, label_dir)
        elif cid == "ctl-empty":
            fx.write_case(label_dir, cid, "fuelTankSmallFlat", four(empty), four(empty), STILE)
        elif cid == "ctl-ghost-absent":
            fx.write_case(label_dir, cid, "fuelTankSmallFlat", four(body), four(empty), STILE)
        else:
            fx.write_case(label_dir, cid, "fuelTankSmallFlat", four(body), four(body), STILE)
    rows = []
    for i, (doc, tiles) in enumerate(cases):
        _write_motion_case(label_dir, doc, tiles)
        rows.append({"index": i, "caseId": doc["caseId"], "part": doc["part"], "title": doc["part"],
                     "source": "Squad", "skin": "default", "state": doc["state"],
                     "context": doc["context"], "sidecar": doc["caseId"] + pp.SIDECAR_SUFFIX,
                     "setupStatus": doc["setup"]["status"],
                     "family": (doc.get("stateProof") or {}).get("family")})
    outcomes = dict(outcomes or {})
    manifest = {
        "schema": pp.MANIFEST_SCHEMA, "label": "pp14", "profile": "stock-minimal",
        "gameDataMods": ["Parsek", "Squad"], "dllHash": "0" * 64, "tile": STILE,
        "views": list(MOTION_VIEWS), "measure": {}, "settings": settings,
        "controls": [{"id": c, "subject": "s", "required": "r", "outcome": outcomes.get(c, "ok"),
                      "detail": ""} for c in ids],
        "cases": rows, "exclusions": [],
        "progress": {"complete": True, "cases": len(rows), "completeCases": len(rows),
                     "setupFaults": 0, "controls": "ok", "crashed": []},
    }
    with open(os.path.join(label_dir, pp.MANIFEST_FILE), "w", encoding="utf-8") as fh:
        fh.write(json.dumps(manifest))
    return manifest


def _motion_cases():
    return [_motion_case("longantenna--default--motion-deployed--0000aaa1"),
            _motion_case("gearsmall--default--motion-deployed--0000aaa2", part="GearSmall", family="gear",
                         module="ModuleWheelDeployment"),
            _motion_case("hinge.01--default--motion-swept--0000aaa3", part="hinge.01", family="robotics",
                         kind="servo", state="motion-swept", module="ModuleRoboticServoHinge")]


class MotionSweepFixture(unittest.TestCase):
    """A temp root per test and the evaluate_sweep call over a motion sweep."""

    def setUp(self):
        self.root = tempfile.mkdtemp(prefix="pp-motion-")
        self.addCleanup(shutil.rmtree, self.root, True)
        self.n = 0

    def _dir(self):
        self.n += 1
        return os.path.join(self.root, "s%d" % self.n)

    def _eval(self, cases, gating=False, read_png=gui_mirror.read_png, mutate=None, **kw):
        d = self._dir()
        _build_motion_sweep(d, cases, **kw)
        if mutate is not None:
            mutate(d)
        return pp.evaluate_sweep(_read_dir(d, "pp14"), RUN_ID, gating, read_png,
                                 lambda n: os.path.join(d, n))


def _rewrite(label_dir, case_id, change):
    path = os.path.join(label_dir, case_id + pp.SIDECAR_SUFFIX)
    with open(path, encoding="utf-8") as fh:
        doc = json.load(fh)
    change(doc)
    with open(path, "w", encoding="utf-8") as fh:
        fh.write(json.dumps(doc))


def _flip_atlas_pixel(label_dir, case_id, row, col, x=10, y=10):
    path = os.path.join(label_dir, case_id + pp.MOTION_ATLAS_SUFFIX)
    w, h, bpp, px = gui_mirror.read_png(path)
    px = bytearray(px)
    i = ((row * STILE + y) * w + col * STILE + x) * 4 + 3
    px[i] = 0xff if px[i] < 128 else 0x00
    with open(path, "wb") as fh:
        fh.write(gui_mirror.write_png(w, h, 4, bytes(px)))


class MotionJudgeTests(unittest.TestCase):
    """judge_motion's levels of H.3 over synthetic motion sidecars."""

    def _judge(self, doc):
        return pp.judge_case(doc)

    def test_a_ghost_that_moves_like_the_real_passes(self):
        doc, _ = _motion_case("a--default--motion-deployed--1")
        cv = self._judge(doc)
        self.assertEqual((pp.VERDICT_PASS, ()), (cv.verdict, cv.reasons))
        self.assertEqual("deployable", cv.family)
        self.assertEqual("motion-deployed", cv.state)
        self.assertEqual(0.0, cv.motion.measures["lagS"])
        self.assertEqual(17, cv.motion.measures["frames"])
        d = cv.to_dict()
        self.assertEqual(pp.VERDICT_PASS, d["motion"]["verdict"])
        json.dumps(d)

    def test_each_fail_line(self):
        for name, kw, reason in (
                ("late", dict(ghost=_ramp(1.5, 2.0)), "motion:lagS=1.000>0.500"),
                ("early", dict(ghost=_ramp(0.0, 1.0), real=_ramp(0.5, 1.0)), "motion:lagS=-0.500"),
                ("slow", dict(ghost=_ramp(0.5, 3.5), frames=21), "motion:durationRatio=1.750"),
                ("fast", dict(ghost=_ramp(0.5, 1.0)), "motion:durationRatio=0.500"),
                ("snapped", dict(ghost=_ramp(1.5, 0.0)), "motion:flag:motion-snap"),
                ("not-modelled", dict(ghost=lambda t: 0.0), "motion:flag:motion-not-modelled")):
            with self.subTest(curve=name):
                cv = self._judge(_motion_case("c--default--motion-deployed--1", **kw)[0])
                if name == "early":
                    # -0.5 s against a 1 s motion: at the 0.5 s line, not over it: a warn.
                    self.assertEqual(pp.VERDICT_WARN, cv.verdict, cv.reasons)
                    self.assertTrue(any(r.startswith(reason) for r in cv.reasons), cv.reasons)
                    continue
                self.assertEqual(pp.VERDICT_FAIL, cv.verdict, cv.reasons)
                self.assertTrue(any(r.startswith(reason) for r in cv.reasons), cv.reasons)

    def test_a_duration_the_frames_cannot_tell_is_left_out(self):
        # A panel that opens in 0.2 s, photographed every 0.25 s: the ghost's 0.09 s reads as half.
        timing = {"real": {"t10": 0.028, "t90": 0.254}, "ghost": {"t10": 0.007, "t90": 0.108}}
        coarse = [{"realS": 0.25 * k} for k in range(9)]
        self.assertFalse(pp.motion_ratio_resolved(timing, coarse))
        self.assertTrue(pp.motion_ratio_resolved(timing, [{"realS": 0.05 * k} for k in range(9)]))
        # A hitch after the motion ended says nothing about it.
        self.assertTrue(pp.motion_ratio_resolved(timing, [{"realS": 0.05 * k} for k in range(9)] + [{"realS": 2.0}]))
        # The judge, the gate and the bands all leave it out, and keep the lag.
        doc, _ = _motion_case("u--default--motion-deployed--1")
        doc["motion"]["timing"].update(timing, durationRatio=0.447)
        self.assertEqual(pp.VERDICT_PASS, self._judge(doc).verdict)
        doc["motion"]["timing"]["lagS"] = 1.0
        cv = self._judge(doc)
        self.assertEqual(["motion:lagS"], [r.group for r in pp.motion_fail_reasons(cv)])
        self.assertNotIn("durationRatio", pp.motion_case_measures(doc))
        doc["motion"]["timing"]["ghost"]["t90"] = 0.9
        doc["motion"]["timing"]["durationRatio"] = 3.95
        self.assertIn("motion:durationRatio=3.950", self._judge(doc).reasons)
        # Nothing to go by: judged as before.
        self.assertTrue(pp.motion_ratio_resolved(None, coarse))
        self.assertTrue(pp.motion_ratio_resolved(timing, [{"realS": 0.0}, {"realS": None}]))

    def test_the_lag_line_scales_with_the_real_motion(self):
        # A 1 s lag on a 6 s motion (T_real = t98 - t02 = 5.76 s) is under its line,
        # max(0.5, 0.25 x 5.76 = 1.44) s, and over half of it.
        cv = self._judge(_motion_case("c--default--motion-deployed--1", real=_ramp(0.5, 6.0),
                                      ghost=_ramp(1.5, 6.0), frames=33)[0])
        self.assertEqual(pp.VERDICT_WARN, cv.verdict, cv.reasons)
        self.assertEqual(["motion:lagS=1.000>0.720"], [r for r in cv.reasons if "lagS" in r])

    def test_the_warn_lines_are_half_way(self):
        for kw, reason in ((dict(ghost=_ramp(0.8, 2.0)), "motion:lagS=0.300>0.250"),
                           (dict(ghost=_ramp(0.5, 1.5)), "motion:durationRatio=0.750"),
                           (dict(ghost=_stairs(0.5, 2.0)), "motion:flag:motion-stepped")):
            with self.subTest(reason=reason):
                cv = self._judge(_motion_case("w--default--motion-deployed--1", **kw)[0])
                self.assertEqual(pp.VERDICT_WARN, cv.verdict, cv.reasons)
                self.assertIn(reason, cv.reasons)
        cv = self._judge(_motion_case("w--default--motion-deployed--1", ghost=_ramp(0.6, 2.0))[0])
        self.assertEqual(pp.VERDICT_PASS, cv.verdict, cv.reasons)

    def test_the_curve_shape_line(self):
        # A staged real clip (fast, a hold, fast) against a straight-line ghost on time: the
        # lag stays 0 and the rate inside its warn band, only the curve's shape moves.
        for bow, level in ((0.2, pp.VERDICT_WARN), (0.35, pp.VERDICT_FAIL)):
            with self.subTest(bow=bow):
                real = lambda t, b=bow: _bowed(_ramp(0.5, 2.0)(t), b)  # noqa: E731
                cv = self._judge(_motion_case("e--default--motion-deployed--1", real=real,
                                              ghost=_ramp(0.5, 2.0))[0])
                m = cv.motion.measures
                self.assertEqual(0.0, m["lagS"])
                self.assertTrue(pp.MOTION_DURATION_RATIO_WARN_MIN < m["durationRatio"] < 1.0)
                self.assertEqual(level, cv.verdict, cv.reasons)
                self.assertEqual(["curveShapeDev"], [r.split(":")[1].split("=")[0] for r in cv.reasons])
        # The golden's eased clip (bowed 0.15 at most between knots) stays under the warn line.
        eased = lambda t: _eased(_ramp(0.5, 2.0)(t))  # noqa: E731
        cv = self._judge(_motion_case("e--default--motion-deployed--1", real=eased, ghost=_ramp(0.5, 2.0))[0])
        self.assertLess(cv.motion.measures["curveShapeDev"], pp.MOTION_CURVE_SHAPE_FAIL * pp.MOTION_WARN_FRACTION)
        self.assertEqual(pp.VERDICT_PASS, cv.verdict)

    def test_a_servo_is_judged_on_its_angle_too(self):
        doc, _ = _motion_case("h--default--motion-swept--1", part="hinge.01", family="robotics",
                              kind="servo", state="motion-swept", ghost=_ramp(0.75, 2.0))
        cv = self._judge(doc)
        # 0.25 s late on a 45 deg sweep: about 5.6 deg apart mid-motion, over max(5, 6.75) / 2.
        self.assertEqual(45.0, cv.motion.measures["servoSweep"])
        self.assertEqual(6.75, cv.motion.measures["angleLineDeg"])
        self.assertTrue(any(r.startswith("motion:angleMaxDevDeg=") for r in cv.reasons), cv.reasons)
        self.assertEqual(pp.VERDICT_WARN, cv.verdict)
        doc, _ = _motion_case("h--default--motion-swept--1", family="robotics", kind="servo",
                              state="motion-swept", ghost=_ramp(1.0, 2.0))
        self.assertEqual(pp.VERDICT_FAIL, self._judge(doc).verdict)
        # A clip case's angle is not measured and judges nothing.
        doc, _ = _motion_case("c--default--motion-deployed--1", ghost=_ramp(0.75, 2.0))
        self.assertIsNone(self._judge(doc).motion.measures["angleMaxDevDeg"])

    def test_the_last_frame_is_judged_on_the_two_new_families_only(self):
        wrong_end = lambda k, p: fx.rect_mask(STILE, 2, 3, 8, 8) if p >= 1.0 else _motion_mask(p)  # noqa: E731
        for family, judged in (("robotics", True), ("control-surface", True), ("deployable", False),
                               ("parachute", False)):
            with self.subTest(family=family):
                cv = self._judge(_motion_case("l--default--motion-deployed--1", family=family,
                                              ghost_mask=wrong_end)[0])
                if judged:
                    self.assertEqual(pp.VERDICT_FAIL, cv.verdict, cv.reasons)
                    self.assertTrue(any(r.startswith("motion:last-frame:shape-blob") for r in cv.reasons))
                    self.assertEqual("last-frame:side-a", cv.worst_view)
                    self.assertIsNone(cv.motion.report["lastFrame"])
                else:
                    self.assertEqual(pp.VERDICT_PASS, cv.verdict, cv.reasons)
                    self.assertEqual(pp.VERDICT_FAIL, cv.motion.report["lastFrame"]["verdict"])
        # A rendered mesh missing at the end fails a new family by the structure rule.
        structure = fx.sidecar("x", "x", [], STILE)["structure"]
        structure["missingOnGhost"] = [{"key": "model/arm", "mesh": "m", "rendered": True, "nonVisual": False}]
        cv = self._judge(_motion_case("l--default--motion-swept--1", family="robotics", kind="servo",
                                      state="motion-swept", structure=structure)[0])
        self.assertIn("motion:last-frame:missing-rendered:model/arm", cv.reasons)

    def test_the_error_level(self):
        doc, _ = _motion_case("e--default--motion-deployed--1", frames=4)
        self.assertIn("motion:frames=4<5", self._judge(doc).reasons)
        self.assertEqual(pp.VERDICT_ERROR, self._judge(doc).verdict)
        doc, _ = _motion_case("e--default--motion-deployed--1", real=_ramp(0.5, 20.0))
        cv = self._judge(doc)
        self.assertEqual(pp.VERDICT_ERROR, cv.verdict)
        self.assertTrue(any(r.startswith("motion:real-not-reached=") for r in cv.reasons))
        cv = self._judge(_motion_fault("f--default--motion-deployed--1")[0])
        self.assertEqual(pp.VERDICT_ERROR, cv.verdict)
        self.assertEqual("setup:action-failed", cv.reasons[0])
        doc, _ = _motion_case("e--default--motion-deployed--1")
        doc["motion"]["timing"] = None
        self.assertIn("motion:no-timing", self._judge(doc).reasons)

    def test_an_unmeasured_judged_measure_fails(self):
        # The ghost moves (past 0.1) but never reaches half: no t50, no lag, not not-modelled.
        doc, _ = _motion_case("u--default--motion-deployed--1", ghost=lambda t: min(0.3, _ramp(0.5, 2.0)(t)))
        cv = self._judge(doc)
        self.assertEqual(pp.VERDICT_FAIL, cv.verdict)
        self.assertIn("motion:lagS=unmeasured", cv.reasons)
        self.assertIn("motion:durationRatio=unmeasured", cv.reasons)

    def test_the_report_only_measures_never_move_the_verdict(self):
        doc, _ = _motion_case("r--default--motion-deployed--1", travel_ghost=270.0,
                              frame_flags={3: ["frame-jitter:140", pp.FLAG_MOTION_CLIPPED_AT_BORDER]},
                              case_flags=[pp.FLAG_MOTION_WINDOW_CAPPED])
        doc["motion"]["transforms"].append(dict(doc["motion"]["transforms"][0], path="model/b",
                                                real=[min(1.0, 2 * p) for p in doc["motion"]["transforms"][0]["real"]]))
        doc["motion"]["timing"] = pp.motion_timing(pp.motion_series(doc["motion"]))
        cv = self._judge(doc)
        self.assertEqual((pp.VERDICT_PASS, ()), (cv.verdict, cv.reasons))
        self.assertEqual(("travel-differs", "motion-window-capped", "motion-clipped-at-border",
                          "frame-jitter:140"), cv.motion.flags)
        self.assertEqual(3.0, cv.motion.report["travelRatio"])
        self.assertGreater(cv.motion.report["staggerDev"], 0.3)
        self.assertEqual([3], cv.motion.report["clippedFrames"])
        self.assertEqual([3], cv.motion.report["jitterFrames"])
        # A late ghost fails every in-between frame's picture, reported, never judged.
        cv = self._judge(_motion_case("r--default--motion-deployed--1", ghost=_ramp(1.5, 2.0))[0])
        self.assertIn(pp.VERDICT_FAIL, cv.motion.report["frameVerdicts"]["same"])
        self.assertEqual(1, sum(r.startswith("motion:") for r in cv.reasons))

    def test_progress_disagree_is_report_only(self):
        doc, _ = _motion_case("p--default--motion-deployed--1")
        for f in doc["motion"]["frames"]:
            f["imgProgress"]["real:side-a"] = 1.0 if f["realS"] >= 3.75 else 0.0
        cv = self._judge(doc)
        self.assertEqual(pp.VERDICT_PASS, cv.verdict)
        self.assertIn(pp.FLAG_PROGRESS_DISAGREE, cv.motion.flags)
        self.assertEqual(["real:side-a"], cv.motion.report["progressDisagree"])

    def test_a_servo_proof_may_carry_no_action(self):
        doc, _ = _motion_case("h--default--motion-swept--1", family="robotics", kind="servo",
                              state="motion-swept")
        self.assertIsNone(pp.motion_press_proof_problem(doc))
        doc["stateProof"]["reached"] = False
        self.assertIn("servo", pp.motion_press_proof_problem(doc))
        self.assertEqual(pp.VERDICT_ERROR, pp.judge_case(doc).verdict)
        clip, _ = _motion_case("c--default--motion-deployed--1")
        clip["stateProof"]["action"] = None
        self.assertIsNotNone(pp.motion_press_proof_problem(clip))


def _bowed(u, b):
    """A staged clip over u in [0, 1]: through (0.1, 0.1), (0.5, 0.5) and (0.9, 0.9) like a
    straight line, ``b`` above it just after 0.1 and ``b`` below it just before 0.9."""
    knots = [(0.0, 0.0), (0.1, 0.1), (0.12, 0.1 + b), (0.5, 0.5), (0.88, 0.9 - b), (0.9, 0.9), (1.0, 1.0)]
    for (u0, p0), (u1, p1) in zip(knots, knots[1:]):
        if u <= u1:
            return p0 + (u - u0) * (p1 - p0) / (u1 - u0)
    return 1.0


def _eased(u):
    """The golden's eased curve over u in [0, 1] (build_motion_timing_golden.EASED)."""
    knots = [(0.0, 0.0), (0.1, 0.1), (0.3, 0.15), (0.5, 0.5), (0.7, 0.85), (0.9, 0.9), (1.0, 1.0)]
    for (u0, p0), (u1, p1) in zip(knots, knots[1:]):
        if u <= u1:
            return p0 + (u - u0) * (p1 - p0) / (u1 - u0)
    return 1.0


class MotionControlJudgeTests(unittest.TestCase):
    """The motion controls' judges, mirrored from PartParityMotionRules.Judge*: each control's
    perturbation is caught, and an unperturbed control is bad."""

    def _sidecars(self, cid, perturbed=True):
        return {d["caseId"]: d for d, _ in _motion_controls(cid, perturbed)}

    def test_every_control_meets_its_requirement(self):
        for cid in pp.MOTION_CONTROL_IDS:
            with self.subTest(control=cid):
                self.assertEqual((pp.CONTROLS_OK, ""), pp.judge_motion_control(cid, self._sidecars(cid)))

    def test_the_altered_routes_fail_the_motion_judge(self):
        slow = self._sidecars(pp.CONTROL_MOTION_GHOST_SLOW)[pp.CONTROL_MOTION_GHOST_SLOW]
        self.assertIn("motion:durationRatio=2.000", pp.judge_motion(slow).reasons)
        late = self._sidecars(pp.CONTROL_MOTION_GHOST_LATE)[pp.CONTROL_MOTION_GHOST_LATE]
        self.assertIn("motion:lagS=1.000>0.500", pp.judge_motion(late).reasons)

    def test_an_unperturbed_slow_or_late_control_is_bad(self):
        out = pp.judge_motion_control(pp.CONTROL_MOTION_GHOST_SLOW,
                                      self._sidecars(pp.CONTROL_MOTION_GHOST_SLOW, perturbed=False))
        self.assertEqual((pp.CONTROLS_BAD, "ratio=1; slow route does not fail on duration"), out)
        out = pp.judge_motion_control(pp.CONTROL_MOTION_GHOST_LATE,
                                      self._sidecars(pp.CONTROL_MOTION_GHOST_LATE, perturbed=False))
        self.assertEqual((pp.CONTROLS_BAD, "lag shift=0; late route does not fail on lag"), out)

    def test_a_real_vs_real_pair_that_differs_is_bad(self):
        cid = pp.CONTROL_MOTION_REAL_VS_REAL
        lagging = {cid: _motion_case(cid, ghost=_ramp(1.0, 2.0), matched=False)[0]}
        outcome, detail = pp.judge_motion_control(cid, lagging)
        self.assertEqual(pp.CONTROLS_BAD, outcome)
        self.assertIn("lagS=0.5", detail)
        # Copy B already fully out at frame 0: six columns outside the edge tolerance.
        self.assertIn("end frames differ", pp.judge_motion_control(cid, {cid: _motion_case(
            cid, ghost_mask=lambda k, p: _motion_mask(p) if k else _motion_mask(1.0),
            matched=False)[0]})[1])
        # A one-pixel edge shift between the copies (the 2026-11-27 re-fly's 1 to 2 px) is
        # inside the edge tolerance, so it is noise, not a difference.
        shifted = {cid: _motion_case(
            cid, ghost_mask=lambda k, p: _motion_mask(p) if k else fx.rect_mask(STILE, 1, 3, 2, 6),
            matched=False)[0]}
        self.assertTrue(pp.motion_end_frames_within_allowance(pp.motion_block(shifted[cid])))
        self.assertEqual(pp.CONTROLS_OK, pp.judge_motion_control(cid, shifted)[0])
        # Colour noise: single pixels pass, a patch or too many of them do not.
        for over, blob, ok in ((18, 8, True), (18, 9, False), (65, 1, False)):
            block = copy.deepcopy(pp.motion_block(shifted[cid]))
            block["frames"][-1]["views"][0]["same"].update(colorOverPx=over, colorBlobPx=blob)
            self.assertEqual(ok, pp.motion_end_frames_within_allowance(block), (over, blob))
        rate = {cid: _motion_case(cid, ghost=_ramp(0.5, 2.2), matched=False)[0]}
        self.assertIn("durationRatio=1.1", pp.judge_motion_control(cid, rate)[1])

    def test_the_air_real_vs_real_judges_the_canopy_curves_only(self):
        # H.3: the air control reads the canopy-scale curves only; stock aims each open canopy
        # along its own airflow, so its end frames are never compared (C# passes true too).
        mask = lambda k, p: _motion_mask(p) if k else _motion_mask(1.0)
        air = pp.CONTROL_MOTION_REAL_VS_REAL_AIR
        side = _motion_case(air, part="parachuteSingle", family="parachute", kind="canopy",
                            state="motion-semi", context="air", matched=False,
                            module="ModuleParachute", ghost_mask=mask)[0]
        self.assertFalse(pp.motion_end_frames_within_allowance(pp.motion_block(side)))
        self.assertEqual(pp.CONTROLS_OK, pp.judge_motion_control(air, {air: side})[0])
        orbit = pp.CONTROL_MOTION_REAL_VS_REAL
        self.assertIn("end frames differ", pp.judge_motion_control(orbit, {orbit: _motion_case(
            orbit, ghost_mask=mask, matched=False)[0]})[1])

    def test_the_slow_judge_reads_the_onset_and_the_last_frame(self):
        cid = pp.CONTROL_MOTION_GHOST_SLOW
        kw = dict(part="airbrake1", family="airbrake", kind="surface", frames=21)
        late_onset = {cid: _motion_case(cid, ghost=_ramp(1.0, 4.0), **kw)[0],
                      pp.motion_normal_id(cid): _motion_case(pp.motion_normal_id(cid), **kw)[0]}
        self.assertIn("onset=0.5", pp.judge_motion_control(cid, late_onset)[1])
        wrong_end = {cid: _motion_case(cid, ghost=_ramp(0.5, 4.0),
                                       ghost_mask=lambda k, p: fx.rect_mask(STILE, 1, 1, 10, 10) if p >= 1 else _motion_mask(p),
                                       **kw)[0],
                     pp.motion_normal_id(cid): _motion_case(pp.motion_normal_id(cid), **kw)[0]}
        self.assertEqual((pp.CONTROLS_BAD, "slow last frame fails the end-state rules"),
                         pp.judge_motion_control(cid, wrong_end))

    def test_the_controls_are_judged_relative_to_their_normal_route(self):
        # A normal route already 0.3 s late moves the late route with it: the shift stays 1 s.
        cid = pp.CONTROL_MOTION_GHOST_LATE
        sides = {cid: _motion_case(cid, ghost=_ramp(1.8, 2.0))[0],
                 pp.motion_normal_id(cid): _motion_case(pp.motion_normal_id(cid), ghost=_ramp(0.8, 2.0))[0]}
        self.assertEqual((pp.CONTROLS_OK, ""), pp.judge_motion_control(cid, sides))
        cid = pp.CONTROL_MOTION_GHOST_SLOW
        kw = dict(part="airbrake1", family="airbrake", kind="surface", frames=25)
        sides = {cid: _motion_case(cid, ghost=_ramp(0.5, 4.4), **kw)[0],
                 pp.motion_normal_id(cid): _motion_case(pp.motion_normal_id(cid), ghost=_ramp(0.5, 2.2), **kw)[0]}
        self.assertEqual((pp.CONTROLS_OK, ""), pp.judge_motion_control(cid, sides))

    def test_the_late_route_need_not_fail_on_lag_on_a_long_motion(self):
        # A 6 s real motion: the lag line is 1.5 s, the 1 s shift is inside it, so the late
        # control is judged by its relative requirement alone (H.3).
        cid = pp.CONTROL_MOTION_GHOST_LATE
        kw = dict(real=_ramp(0.5, 6.0), frames=33)
        sides = {cid: _motion_case(cid, ghost=_ramp(1.5, 6.0), **kw)[0],
                 pp.motion_normal_id(cid): _motion_case(pp.motion_normal_id(cid), **kw)[0]}
        late = sides[cid]["motion"]["timing"]
        self.assertFalse(pp.motion_lag_fails(late["lagS"], pp.motion_real_duration(late)))
        self.assertFalse(pp.motion_late_must_fail_on_lag(pp.motion_real_duration(late)))
        self.assertEqual((pp.CONTROLS_OK, ""), pp.judge_motion_control(cid, sides))
        # On a 2 s motion the shift is past the line and the late route must fail on lag.
        self.assertTrue(pp.motion_late_must_fail_on_lag(2.0))
        self.assertTrue(pp.motion_late_must_fail_on_lag(3.9))
        self.assertFalse(pp.motion_late_must_fail_on_lag(4.0))

    def test_the_mirrored_judges_on_the_xunit_inputs(self):
        # PartParityMotionRulesTests' T(lag, ratio, shape, onset, t02, t98) inputs, same outcomes.
        def t(lag, ratio, shape, onset=0.0, t02=0.5, t98=3.0):
            return {"lagS": lag, "durationRatio": ratio, "curveShapeDev": shape, "onsetLagS": onset,
                    "real": {"t02": t02, "t10": 1.0, "t50": 1.75, "t90": 2.5, "t98": t98}}
        rvr = pp.judge_motion_real_vs_real
        self.assertEqual(("ok", ""), rvr(t(0.02, 1.01, 0.01), 0.25, 2.0, True, "ok"))
        self.assertEqual("bad", rvr(t(0.3, 1.0, 0.0), 0.25, 2.0, True, "ok")[0])
        self.assertIn("lagS", rvr(t(0.3, 1.0, 0.0), 0.25, 2.0, True, "ok")[1])
        self.assertEqual("bad", rvr(t(0.0, 1.06, 0.0), 0.25, 2.0, True, "ok")[0])
        self.assertEqual("bad", rvr(t(0.0, 1.0, 0.06), 0.25, 2.0, True, "ok")[0])
        self.assertEqual("bad", rvr(t(0.0, 1.0, 0.0), 0.25, 2.0, False, "ok")[0])
        self.assertEqual(("bad", "setup action-failed"), rvr(t(0.0, 1.0, 0.0), 0.25, 2.0, True, "action-failed"))
        slow = pp.judge_motion_ghost_slow
        normal = t(0.0, 1.0, 0.0)
        self.assertEqual("ok", slow(normal, t(1.25, 2.0, 0.2, 0.05), 0.25, True, "ok")[0])
        self.assertIn("ratio", slow(normal, t(1.25, 1.5, 0.2, 0.05), 0.25, True, "ok")[1])
        self.assertIn("onset", slow(normal, t(1.25, 2.0, 0.2, 0.5), 0.25, True, "ok")[1])
        self.assertEqual("bad", slow(normal, t(1.25, 2.0, 0.2, 0.05), 0.25, False, "ok")[0])
        self.assertEqual("ok", slow(t(0.0, 0.9, 0.0), t(1.0, 1.8, 0.2), 0.25, True, "ok")[0])
        late = pp.judge_motion_ghost_late
        normal = t(0.1, 1.0, 0.0)
        self.assertEqual("ok", late(normal, t(1.1, 1.0, 0.0), "ok")[0])
        self.assertIn("lag shift", late(normal, t(0.9, 1.0, 0.0), "ok")[1])
        self.assertIn("durationRatio", late(normal, t(1.1, 1.05, 0.0), "ok")[1])
        # H.3 (M4): a 10 s real motion holds the 1 s shift inside its 2.5 s lag line, so the
        # late route need not fail on lag. The xUnit cell still expects "bad" here: the C#
        # JudgeGhostLate must take the same rule (reported to the C# side, not edited by M4).
        self.assertEqual(("ok", ""), late(t(0.1, 1.0, 0.0, 0.0, 0.0, 10.0), t(1.1, 1.0, 0.0, 0.0, 0.0, 10.0), "ok"))
        self.assertEqual("bad", late(t(0.1, 1.0, 0.0, 0.0, 0.0, 3.0), t(0.4, 1.0, 0.0, 0.0, 0.0, 3.0), "ok")[0])

    def test_a_missing_or_faulted_route_is_bad(self):
        cid = pp.CONTROL_MOTION_GHOST_LATE
        sides = self._sidecars(cid)
        del sides[pp.motion_normal_id(cid)]
        self.assertEqual((pp.CONTROLS_BAD, "no normal route sidecar ctl-motion-ghost-late--normal"),
                         pp.judge_motion_control(cid, sides))
        sides = self._sidecars(cid)
        sides[pp.motion_normal_id(cid)]["setup"]["status"] = pp.SETUP_STATE_TIMEOUT
        self.assertEqual("normal route setup state-timeout", pp.judge_motion_control(cid, sides)[1])
        sides = self._sidecars(cid)
        sides[cid]["setup"]["status"] = pp.SETUP_ACTION_FAILED
        self.assertEqual((pp.CONTROLS_BAD, "setup action-failed"), pp.judge_motion_control(cid, sides))
        self.assertEqual((pp.CONTROLS_BAD, "no sidecar"), pp.judge_motion_control(cid, {}))
        sides = self._sidecars(cid)
        sides[cid]["motion"]["timing"] = None
        self.assertEqual((pp.CONTROLS_BAD, "no timing"), pp.judge_motion_control(cid, sides))

    def test_the_csharp_number_format(self):
        self.assertEqual(("nan", "0", "1", "1.5", "-0.3", "0.123", "2"),
                         tuple(pp._cs_num(v) for v in (None, 0.0, 1.0, 1.5, -0.3, 0.12345, 1.9999)))


class MotionSweepTests(MotionSweepFixture):
    """evaluate_sweep over a synthetic motion run: the controls, the press gate, the
    instrument recompute of the atlas and of the timing arrays, the verdicts document."""

    def test_a_clean_motion_run_reports(self):
        res = self._eval(_motion_cases())
        self.assertEqual((pp.STATUS_REPORT, []), (res.status, res.problems))
        self.assertEqual(3, res.counts[pp.VERDICT_PASS])
        motion_ids = [c for c in res.recompute_ids if c.endswith(pp.MOTION_RECOMPUTE_ID_SUFFIX)]
        # Every motion control (the slow and late ones with their normal routes) and one case.
        self.assertEqual(5 + 1, len(motion_ids), motion_ids)
        self.assertIn("ctl-motion-ghost-late--normal.motion", motion_ids)
        self.assertEqual(["ctl-empty", "ctl-ghost-absent", "ctl-real-vs-real"], res.recompute_ids[:3])
        self.assertTrue(res.press.ok)
        self.assertEqual((("deployable", 1, 0), ("gear", 1, 0), ("robotics", 1, 0)), res.press.families)
        doc = pp.verdicts_document(res, RUN_ID)
        self.assertEqual(3, doc["motion"]["cases"])
        self.assertEqual({"pass": 1, "warn": 0, "fail": 0, "error": 0}, doc["motion"]["families"]["robotics"])
        self.assertEqual(pp.MOTION_LAG_FAIL_MIN_S, doc["motion"]["thresholds"]["lagFailMinS"])
        self.assertEqual(pp.VERDICT_PASS, doc["cases"][0]["motion"]["verdict"])
        json.dumps(doc, allow_nan=False)
        summary = pp.format_summary(pp.combine([res], False))
        self.assertIn(" motion=3 notModelled=0 snap=0 stepped=0", summary)

    def test_an_air_run(self):
        case = _motion_case("parachutesingle--default--motion-semi--air--0000aaa1", part="parachuteSingle",
                            family="parachute", kind="canopy", state="motion-semi", context="air")
        res = self._eval([case], settings={"motion": "parachute", "contexts": "air", "frames": "8"})
        self.assertEqual((pp.STATUS_REPORT, []), (res.status, res.problems))
        self.assertEqual([pp.CONTROL_MOTION_REAL_VS_REAL_AIR], [c for c, _ in res.controls.outcomes][2:])

    def test_the_findings_are_report_only_until_armed(self):
        cases = _motion_cases() + [_motion_case("late--default--motion-deployed--0000aaa9",
                                                ghost=_ramp(1.5, 2.0))]
        res = self._eval(cases)
        self.assertEqual((pp.STATUS_REPORT, 1), (res.status, res.counts[pp.VERDICT_FAIL]))
        self.assertEqual("late--default--motion-deployed--0000aaa9", res.worst()[0].case_id)
        self.assertEqual(pp.STATUS_FAIL, self._eval(cases, gating=True).status)

    def test_each_control_perturbation_left_out_is_invalid_controls(self):
        cases = _motion_cases()
        for cid in pp.MOTION_CONTROL_IDS[:3]:
            with self.subTest(control=cid):
                if cid == pp.CONTROL_MOTION_REAL_VS_REAL:
                    broken = [_motion_case(cid, ghost=_ramp(1.0, 2.0), matched=False)]
                else:
                    broken = _motion_controls(cid, perturbed=False)
                res = self._eval(cases, controls={cid: broken})
                self.assertEqual((pp.STATUS_INVALID, pp.INVALID_CONTROLS_SUBKIND),
                                 (res.status, res.invalid_subkind), res.problems)
                self.assertTrue(any("%s:recorded-ok-judged-bad" % cid in p for p in res.problems), res.problems)

    def test_a_missing_normal_route_is_invalid_controls(self):
        res = self._eval(_motion_cases(), mutate=lambda d: os.remove(os.path.join(
            d, pp.motion_normal_id(pp.CONTROL_MOTION_GHOST_SLOW) + pp.SIDECAR_SUFFIX)))
        self.assertEqual(pp.INVALID_CONTROLS_SUBKIND, res.invalid_subkind)

    def test_a_mutated_atlas_frame_is_invalid_instrument(self):
        # One motion case: it is the sample. A pixel of a mid-motion ghost tile, a matched tile,
        # a real tile, a control's tile: each is a mismatch naming its frame.
        case = _motion_case("longantenna--default--motion-deployed--0000aaa1")
        for cid, row, col, want in ((case[0]["caseId"], 1, 8, "frame 8 side-a.same"),
                                    (case[0]["caseId"], 2, 8, "frame 8 side-a.matched"),
                                    (case[0]["caseId"], 3, 4, "frame 4 side-b.same"),
                                    (case[0]["caseId"], 0, 0, "imgProgress[real:side-a]"),
                                    (pp.CONTROL_MOTION_GHOST_LATE, 1, 10, "frame 10 side-a.same")):
            with self.subTest(case=cid, row=row, col=col):
                res = self._eval([case], mutate=lambda d: _flip_atlas_pixel(d, cid, row, col))
                self.assertEqual((pp.STATUS_INVALID, pp.INVALID_INSTRUMENT_SUBKIND),
                                 (res.status, res.invalid_subkind), res.problems)
                self.assertTrue(any(m.startswith(cid + " ") and want in m for m in res.recompute_mismatches),
                                res.recompute_mismatches)

    def test_a_tampered_timing_or_array_is_invalid_instrument_sampled_or_not(self):
        cases = _motion_cases()
        sampled = self._eval(cases).recompute_ids
        unsampled = [c[0]["caseId"] for c in cases
                     if c[0]["caseId"] + pp.MOTION_RECOMPUTE_ID_SUFFIX not in sampled]
        self.assertEqual(2, len(unsampled))
        for change, want in (
                (lambda doc: doc["motion"]["timing"].__setitem__("lagS", 1e-6), "timing:lagS"),
                (lambda doc: doc["motion"]["timing"]["real"].__setitem__("t50", 1.6), "timing:real.t50"),
                (lambda doc: doc["motion"]["timing"].__setitem__("flags", ["motion-snap"]), "timing:flags"),
                (lambda doc: doc["motion"]["frames"][5].__setitem__("realProgress", 0.9), "timing:"),
                (lambda doc: doc["motion"]["frames"][6].__setitem__("ghostProgress", 0.31), "frame 6: ghostProgress"),
                (lambda doc: doc["motion"]["frames"][2]["flags"].append(pp.FLAG_SCOUT_RENDER_DISAGREE),
                 "frame 2: scout-render-disagree"),
                (lambda doc: doc["flags"].append(pp.FLAG_SCOUT_RENDER_DISAGREE), "case flag scout-render-disagree"),
                (lambda doc: doc["motion"].pop("ghostClipS"), "motion: missing key(s) ghostClipS"),
                (lambda doc: doc["motion"]["scout"]["progress"].pop(), "motion.scout: s and progress"),
                (lambda doc: doc["motion"]["frames"][0]["views"][0].pop("matched"), "views[0]: missing key(s) matched")):
            with self.subTest(want=want):
                cid = unsampled[0]
                res = self._eval(cases, mutate=lambda d: _rewrite(d, cid, change))
                self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind, res.problems)
                self.assertTrue(any(m.startswith(cid + " ") and want in m for m in res.recompute_mismatches),
                                res.recompute_mismatches)

    def test_scout_render_disagree_on_a_control_is_an_instrument_mismatch(self):
        cid = pp.motion_normal_id(pp.CONTROL_MOTION_GHOST_SLOW)
        res = self._eval(_motion_cases(), mutate=lambda d: _rewrite(
            d, cid, lambda doc: doc["motion"]["frames"][3]["flags"].append(pp.FLAG_SCOUT_RENDER_DISAGREE)))
        self.assertEqual(pp.INVALID_INSTRUMENT_SUBKIND, res.invalid_subkind)

    def test_the_atlas_layout_is_checked(self):
        cid = _motion_cases()[0][0]["caseId"]
        for change, want in ((lambda doc: doc["motionAtlas"].__setitem__("rows", ["real:side-a"]), "motion atlas rows"),
                             (lambda doc: doc["motionAtlas"].__setitem__("cols", [0, 1]), "motion atlas cols"),
                             (lambda doc: doc["motionAtlas"].__setitem__("tile", 0), "unusable")):
            with self.subTest(want=want):
                res = self._eval(_motion_cases()[:1], mutate=lambda d: _rewrite(d, cid, change))
                self.assertTrue(any(want in m for m in res.recompute_mismatches), res.recompute_mismatches)
        res = self._eval(_motion_cases()[:1], read_png=None)
        self.assertIn("no PNG reader: the recompute did not run", res.recompute_mismatches)

    def test_a_missing_motion_atlas_or_block_is_incomplete(self):
        cid = _motion_cases()[0][0]["caseId"]
        res = self._eval(_motion_cases()[:1], mutate=lambda d: os.remove(
            os.path.join(d, cid + pp.MOTION_ATLAS_SUFFIX)))
        self.assertEqual(pp.INVALID_INCOMPLETE_SUBKIND, res.invalid_subkind)
        self.assertIn("motion-atlas-missing", " ".join(res.completeness.problems))
        res = self._eval(_motion_cases()[:1], mutate=lambda d: _rewrite(
            d, cid, lambda doc: doc["motion"].__setitem__("frames", [])))
        self.assertIn("no-motion-frames", " ".join(res.completeness.problems))

    def test_the_press_gate_reads_the_motion_families(self):
        cases = [_motion_fault("hinge%d--default--motion-swept--0000bbb%d" % (i, i), family="robotics")
                 for i in range(2)] + [_motion_case("hinge9--default--motion-swept--0000bbb9", family="robotics",
                                                    kind="servo", state="motion-swept")] + _motion_cases()[:1]
        res = self._eval(cases)
        self.assertEqual((pp.STATUS_INVALID, pp.INVALID_STATE_PRESS_SUBKIND), (res.status, res.invalid_subkind))
        self.assertEqual((("deployable", 1, 0), ("robotics", 3, 2)), res.press.families)
        # The family falls back to the motion block when neither the row nor the proof names it.
        doc, tiles = _motion_case("x--default--motion-open--0000ccc1", family="cargo-bay", state="motion-open")
        doc["stateProof"]["family"] = None
        self.assertEqual((("cargo-bay", 1, 0),), self._eval([(doc, tiles)]).press.families)

    def test_the_run_shape(self):
        # A motion run plans only motion cases; a non-motion run plans none.
        state_doc, state_masks = _state_case("ant--default--deployed--1")
        d = self._dir()
        _build_motion_sweep(d, _motion_cases()[:1])
        _write_state_case(d, state_doc, state_masks)
        with open(os.path.join(d, pp.MANIFEST_FILE), encoding="utf-8") as fh:
            manifest = json.load(fh)
        manifest["cases"].append({"caseId": state_doc["caseId"], "state": "deployed", "context": "alone",
                                  "family": "deployable"})
        problems = pp.motion_run_problems(manifest, _read_dir(d, "pp14").sidecars)
        self.assertEqual(["ant--default--deployed--1 state=deployed is not a motion case in a motion=all run"],
                         problems)
        manifest["settings"]["motion"] = "none"
        self.assertTrue(any("plan no motion" in p for p in pp.motion_run_problems(
            manifest, _read_dir(d, "pp14").sidecars)))
        res = self._eval(_motion_cases()[:1], mutate=lambda dd: _rewrite(
            dd, _motion_cases()[0][0]["caseId"], lambda doc: doc["motion"].__setitem__("family", "gear")))
        self.assertTrue(any("row family=deployable motion.family=gear" in m for m in res.recompute_mismatches))

    def test_the_regression_gate_runs_over_a_motion_sweep(self):
        # The shell always passes a GateInput; with no baseline section the report-only row
        # stays REPORT and the gate's no-baseline red is recorded, not raised.
        d = self._dir()
        cases = _motion_cases() + [_motion_case("late--default--motion-deployed--0000aaa9", ghost=_ramp(1.5, 2.0))]
        _build_motion_sweep(d, cases)
        res = pp.evaluate_sweep(_read_dir(d, "pp14"), RUN_ID, False, gui_mirror.read_png,
                                lambda n: os.path.join(d, n), pp.GateInput("stock-minimal", None))
        self.assertEqual(pp.STATUS_REPORT, res.status, res.problems)
        self.assertIsNotNone(res.gate)
        json.dumps(pp.verdicts_document(res, RUN_ID), allow_nan=False)
        pp.format_summary(pp.combine([res], False))
        pp.detail_record(pp.combine([res], False))

    def test_the_recompute_sample_is_seeded_and_two_percent(self):
        cases = [_motion_case("p%02d--default--motion-deployed--0000%04d" % (i, i), frames=9,
                              real=_ramp(0.25, 1.0)) for i in range(60)]
        res = self._eval(cases)
        sampled = sorted(c[:-len(pp.MOTION_RECOMPUTE_ID_SUFFIX)] for c in res.recompute_ids
                         if c.endswith(pp.MOTION_RECOMPUTE_ID_SUFFIX) and not c.startswith("ctl-"))
        self.assertEqual(pp.select_recompute_sample([c[0]["caseId"] for c in cases], RUN_ID), sampled)
        self.assertEqual(2, len(sampled))


class MotionWindowCompletenessTests(MotionSweepFixture):
    """A motion case that fails the window rule (too few frames, a real part that never got
    there, no same-time picture at its end) is not a record a verdict can stand on: the armed
    sweep reads INVALID(incomplete), never PASS over an ``error`` case."""

    def _hinge_without_pictures(self, keep_views):
        cases = _motion_cases()
        hinge = cases[2][0]
        for f in hinge["motion"]["frames"]:
            if keep_views:
                for v in f["views"]:
                    v["same"] = None
                    v["matched"] = None
            else:
                f["views"] = []
        return cases, hinge["caseId"]

    def test_a_case_with_no_last_frame_pictures_is_incomplete(self):
        for keep_views in (True, False):
            cases, hinge_id = self._hinge_without_pictures(keep_views)
            res = self._eval(cases, gating=True)
            self.assertEqual((pp.STATUS_INVALID, pp.INVALID_INCOMPLETE_SUBKIND),
                             (res.status, res.invalid_subkind), keep_views)
            self.assertIn(hinge_id + ":motion-last-frame-no-pictures", " ".join(res.problems))
            verdict = {c.case_id: c for c in res.cases}[hinge_id]
            self.assertEqual(pp.VERDICT_ERROR, verdict.verdict)
            self.assertIn("motion:last-frame-no-pictures", verdict.reasons)

    def test_too_few_frames_or_an_unreached_real_part_is_incomplete(self):
        cases = [_motion_case("longantenna--default--motion-deployed--0000aaa1", frames=3),
                 _motion_case("gearsmall--default--motion-deployed--0000aaa2", part="GearSmall",
                              family="gear", module="ModuleWheelDeployment", real=_ramp(10.0, 2.0))]
        res = self._eval(cases, gating=True)
        self.assertEqual((pp.STATUS_INVALID, pp.INVALID_INCOMPLETE_SUBKIND), (res.status, res.invalid_subkind))
        text = " ".join(res.problems)
        self.assertIn("longantenna--default--motion-deployed--0000aaa1:motion-frames=3<5", text)
        self.assertIn("gearsmall--default--motion-deployed--0000aaa2:motion-real-not-reached=", text)


def _with_end_views(doc, real=None, ghost=None):
    """A motion sidecar in the shape the C# capture writes it (PartParityStateRun.FourRows
    false): its views carry the end frame's measures with ``start`` and ``stowedRef`` null, and
    its ``atlas`` is null (the frames live in ``motionAtlas``)."""
    real, ghost = real or _deployed(), ghost or _deployed()
    views = []
    for v in MOTION_VIEWS:
        rec = fx.view_record(v, real, ghost, STILE)
        rec["start"] = rec["stowedRef"] = None
        views.append(rec)
    doc["views"], doc["atlas"] = views, None
    return doc


class MotionCaseIsNotAFourRowStateCaseTests(MotionSweepFixture):
    """A motion state is a state case for the press gate and the row cross-checks, but the
    capture writes it with FourRows false (PartParityMotionDriver.Attach): no four-row state
    atlas and no ``start`` / ``stowedRef`` view blocks. The P6 view-block and state-atlas
    checks therefore skip it; its evidence is the motion block, which completeness owes."""

    def test_a_motion_run_in_the_captured_shape_reports_clean(self):
        cases = [(_with_end_views(d), t) for d, t in _motion_cases()]
        controls = {cid: [(_with_end_views(d), t) for d, t in _motion_controls(cid)]
                    for cid in pp.MOTION_CONTROL_IDS}
        res = self._eval(cases, controls=controls)
        self.assertEqual([], [m for m in res.recompute_mismatches if "block missing" in m or "atlas rows" in m])
        self.assertEqual((pp.STATUS_REPORT, []), (res.status, res.problems))
        for doc, _ in cases:
            self.assertFalse(pp.is_four_row_case(doc))
            self.assertEqual([], pp.state_view_block_problems(doc))

    def test_a_motion_cases_two_row_p6_atlas_recomputes_as_two_rows(self):
        doc = _with_end_views(_motion_cases()[0][0])
        doc["atlas"] = {"file": doc["caseId"] + pp.ATLAS_SUFFIX, "thumb": None, "tile": STILE,
                        "rows": list(pp.ATLAS_ROWS), "cols": list(MOTION_VIEWS)}
        rows = [[_deployed()] * len(MOTION_VIEWS), [_deployed()] * len(MOTION_VIEWS)]
        atlas = (len(MOTION_VIEWS) * STILE, 2 * STILE, 4, _atlas_rows(rows))
        self.assertEqual([], pp.recompute_case(doc, atlas))

    def test_a_p6_state_case_still_owes_its_four_rows_and_view_blocks(self):
        doc, _ = _state_case("ant--default--deployed--1")
        for v in doc["views"]:
            v["start"] = v["stowedRef"] = None
        self.assertTrue(pp.is_four_row_case(doc))
        problems = pp.state_view_block_problems(doc)
        for v in fx.VIEWS:
            self.assertIn("%s.start: block missing" % v, problems)
            self.assertIn("%s.stowedRef: block missing" % v, problems)
        doc["atlas"]["rows"] = list(pp.ATLAS_ROWS)
        rows = [[_deployed()] * len(fx.VIEWS)] * 2
        diffs = pp.recompute_case(doc, (len(fx.VIEWS) * STILE, 2 * STILE, 4, _atlas_rows(rows)))
        self.assertIn("atlas rows=%s (expected %s)" % (list(pp.ATLAS_ROWS), list(pp.ATLAS_ROWS_STATE)),
                      diffs)
        # The same views under a motion state: a motion case, so neither check applies.
        doc["state"] = doc["stateProof"]["state"] = "motion-deployed"
        self.assertFalse(pp.is_four_row_case(doc))
        self.assertEqual([], pp.state_view_block_problems(doc))
        self.assertTrue(pp.is_state_case(doc["state"]))

    def test_a_motion_control_without_its_motion_block_is_still_flagged(self):
        # The control shape a capture that skipped the motion run writes: a two-row P6 atlas,
        # a motion state, null start / stowedRef blocks, no motion block, no motion atlas. The
        # C# outcome is left ``ok`` so the judge's own reading is what flags it.
        cid = pp.CONTROL_MOTION_REAL_VS_REAL
        body = fx.rect_mask(STILE, 3, 3, 6, 6)

        def broken(d):
            for name in os.listdir(d):
                if name.startswith(cid + "."):
                    os.remove(os.path.join(d, name))
            fx.write_case(d, cid, "longAntenna", [body] * len(fx.VIEWS), [body] * len(fx.VIEWS), STILE)

            def change(doc):
                doc["state"] = "motion-deployed"
                doc["motion"] = doc["motionAtlas"] = None
                for v in doc["views"]:
                    v["start"] = v["stowedRef"] = None
            _rewrite(d, cid, change)

        res = self._eval([(_with_end_views(d), t) for d, t in _motion_cases()], mutate=broken)
        self.assertEqual(pp.STATUS_INVALID, res.status)
        text = " ".join(res.problems)
        self.assertIn("%s:no-motion-block" % cid, text)
        self.assertIn(cid + ":recorded-ok-judged-", text)
        # Flagged as a missing motion block, not as a P6 state case it never was.
        self.assertEqual([], [m for m in res.recompute_mismatches if m.startswith(cid + " ")])


class MotionNoneToleranceTests(unittest.TestCase):
    """A null progress value (the C# NaN a sidecar writes as null) is read as C# reads a NaN:
    every comparison with it is false and arithmetic through it is not measured, so the flag
    and shape helpers never raise on it (the M1 review: they raised TypeError while
    motion_crossing tolerated it)."""

    def test_snap_and_step_compare_a_null_false(self):
        real = [0.0, 0.0, 0.3, 0.6, 0.95, 1.0]
        self.assertTrue(pp.motion_snapped(real, [0.0, 0.0, 0.0, 0.05, 0.95, 1.0]))
        # A null on either side of the jump is no jump; a null real frame is neither low nor high.
        self.assertFalse(pp.motion_snapped(real, [0.0, 0.0, 0.0, None, 0.95, 1.0]))
        # The real's last frame under 0.1 is found past the nulls (C#: NaN < 0.1 is false).
        self.assertTrue(pp.motion_snapped([0.0, None, None, None, 0.95, 1.0], [0.0, 0.0, 0.0, 0.05, 0.95, 1.0]))
        self.assertFalse(pp.motion_snapped([None, None, None, 0.05, 0.95, 1.0], [0.0, 0.0, 0.0, 0.05, 0.95, 1.0]))
        self.assertFalse(pp.motion_snapped([None] * 6, [None] * 6))
        steps = [0.0, 0.0, 0.3, 0.3, 0.6, 0.6, 1.0, 1.0]
        real = [0.0, 0.1, 0.25, 0.4, 0.55, 0.7, 0.85, 1.0]
        self.assertTrue(pp.motion_stepped(real, steps))
        self.assertFalse(pp.motion_stepped(real, [0.0, 0.0, 0.3, None, 0.6, 0.6, 1.0, 1.0]))
        self.assertFalse(pp.motion_stepped([0.0, 0.1, 0.25, None, 0.55, 0.7, 0.85, 1.0], steps))
        self.assertFalse(pp.motion_stepped([None] * 8, [None] * 8))

    def test_the_shape_deviation_skips_a_null(self):
        s = [0.0, 1.0, 2.0, 3.0]
        self.assertAlmostEqual(0.25, pp.motion_shape_deviation(s, [0.0, 0.5, 0.75, 1.0], s, [0.0, 0.5, 1.0, 1.0], 0.0))
        self.assertEqual(0.0, pp.motion_shape_deviation(s, [0.0, 0.5, None, 1.0], s, [0.0, 0.5, 1.0, 1.0], 0.0))
        self.assertEqual(0.0, pp.motion_shape_deviation(s, [0.0, 0.5, 0.75, 1.0], s, [0.0, 0.5, None, 1.0], 0.0))
        self.assertIsNone(pp.motion_shape_deviation(s, [0.0, 0.5, 0.75, 1.0], s, [None] * 4, 0.0))
        self.assertIsNone(pp.motion_interpolate(s, [0.0, None, 1.0, 1.0], 0.5))
        self.assertEqual(1.0, pp.motion_interpolate(s, [0.0, None, 1.0, 1.0], 2.5))
        self.assertIsNone(pp.motion_interpolate(s, [0.0, 0.5, 1.0, 1.0], None))
        # A null offset stops the scan with a span that is not positive: C# returns p[k].
        self.assertEqual(0.5, pp.motion_interpolate([0.0, None, 2.0, 3.0], [0.0, 0.5, 1.0, 1.0], 0.5))

    def test_the_timing_of_a_series_with_nulls_never_raises(self):
        s = [round(0.25 * k, 10) for k in range(17)]
        p = [_ramp(0.5, 2.0)(t) for t in s]
        holed = list(p)
        holed[5] = holed[9] = None
        t = pp.motion_timing({"realS": s, "realProgress": holed, "scoutS": s, "scoutProgress": holed,
                              "ghostSameProgress": holed, "realClock": None, "ghostClock": None,
                              "transforms": [{"real": holed, "ghost": holed, "travelReal": 1.0,
                                              "travelGhost": 1.0}]})
        self.assertEqual([], t["flags"])
        # The crossing whose bracket holds the null is not measured on either side, and the
        # measures that read it are not measured either.
        self.assertIsNone(t["real"]["t50"])
        self.assertEqual((None, None, None), (t["lagS"], t["curveShapeDev"], t["staggerDev"]))
        self.assertIsNone(t["durationRatio"])
        self.assertEqual(0.0, pp.motion_shape_deviation(s, holed, s, holed, 0.0))


class MotionSourceSyncTests(unittest.TestCase):
    """The M4 literals mirrored from the C# side, and the control judges' code shape."""

    @staticmethod
    def _source(name):
        with open(os.path.join(CS_DIR, name), encoding="utf-8") as fh:
            return fh.read()

    def test_the_real_vs_real_colour_allowance(self):
        text = self._source("PartParitySweepPlan.cs")
        self.assertIn("internal const int RealVsRealColorNoisePx = %d;" % pp.REAL_VS_REAL_COLOR_NOISE_PX, text)
        self.assertIn("internal const int RealVsRealColorTotalPx = %d;" % pp.REAL_VS_REAL_COLOR_TOTAL_PX, text)
        self.assertIn("m.ColorBlobPx <= RealVsRealColorNoisePx && m.ColorOverPx <= RealVsRealColorTotalPx", text)
        self.assertIn("m.RealOnlyPx == 0 && m.GhostOnlyPx == 0 && RealVsRealColorOk(m)", text)

    def test_the_control_judges_are_the_csharp_ones(self):
        text = self._source("PartParityMotionRules.cs")
        for line in (
                "double lagAllowed = Math.Max(frameIntervalS, RealVsRealLagMotionFraction * predictedS);",
                "if (double.IsNaN(t.LagS) || Math.Abs(t.LagS) > lagAllowed) why.Add(\"lagS=\" + Num(t.LagS));",
                "if (double.IsNaN(t.DurationRatio) || Math.Abs(t.DurationRatio - 1.0) > RealVsRealDurationTolerance)",
                "if (!double.IsNaN(t.CurveShapeDev) && t.CurveShapeDev > RealVsRealCurveShapeMax)",
                "if (!endFramesWithinAllowance) why.Add(\"end frames differ\");",
                "double ratio = Ratio(slow.DurationRatio, normal.DurationRatio);",
                "if (double.IsNaN(ratio) || ratio < SlowRatioMin || ratio > SlowRatioMax) why.Add(\"ratio=\" + Num(ratio));",
                "double onset = Diff(slow.OnsetLagS, normal.OnsetLagS);",
                "if (double.IsNaN(onset) || Math.Abs(onset) > frameIntervalS) why.Add(\"onset=\" + Num(onset));",
                "if (!DurationFails(slow.DurationRatio)) why.Add(\"slow route does not fail on duration\");",
                "if (!slowLastFramePasses) why.Add(\"slow last frame fails the end-state rules\");",
                "double shift = Diff(late.LagS, normal.LagS);",
                "if (double.IsNaN(shift) || shift < LateLagMin || shift > LateLagMax) why.Add(\"lag shift=\" + Num(shift));",
                "double dr = Diff(late.DurationRatio, normal.DurationRatio);",
                "if (double.IsNaN(dr) || Math.Abs(dr) > LateDurationTolerance) why.Add(\"durationRatio change=\" + Num(dr));",
                "private static string Num(double v) => double.IsNaN(v) ? \"nan\" : v.ToString(\"0.###\", Ic);",
                "detail = \"setup \" + (setupStatus ?? \"<none>\");",
                "detail = why.Count == 0 ? null : string.Join(\"; \", why.ToArray());"):
            with self.subTest(line=line):
                self.assertIn(line, text)

    def test_the_nan_comparisons_the_none_tolerance_mirrors(self):
        text = self._source("PartParityMotionRules.cs")
        self.assertIn("if (!(realP[k] > ShapeBandLow && realP[k] < ShapeBandHigh)) continue;", text)
        self.assertIn("for (int k = 0; k < realP.Count; k++) if (realP[k] > SnapHigh) { high = k; break; }", text)
        self.assertIn("for (int k = high - 1; k >= 0; k--) if (realP[k] < SnapLow) { low = k; break; }", text)
        self.assertIn("if (ghostP[k] < SnapLow && ghostP[k + 1] > SnapHigh) return true;", text)
        self.assertIn("bool still = Math.Abs(ghostP[k + 1] - ghostP[k]) <= StepStillEpsilon", text)
        self.assertIn("if (double.IsNaN(worst) || d > worst) worst = d;", text)
        self.assertIn("if (at > s[k]) continue;", text)
        self.assertIn("return span > 0.0 ? p[k - 1] + (at - s[k - 1]) * (p[k] - p[k - 1]) / span : p[k];", text)


# ---------------------------------------------------------------------------
# P9 X3: the burst measures' Python transcription against the committed C# fixture
# (Source/Parsek.Tests/Fixtures/PartParity/burst/, PartParityBurstFixture).
# ---------------------------------------------------------------------------

BURST_FIXTURE = os.path.join(REPO_ROOT, "Source", "Parsek.Tests", "Fixtures", "PartParity", "burst",
                             "burstfixturepart--default--explode--air--ddae84c8")


def _burst_fixture():
    with open(BURST_FIXTURE + pp.SIDECAR_SUFFIX, encoding="utf-8") as fh:
        return json.load(fh), gui_mirror.read_png(BURST_FIXTURE + pp.BURST_ATLAS_SUFFIX)


class BurstMeasureTests(unittest.TestCase):
    """The Python transcription of PartParityBurstMetrics (design G.3) against the committed
    C# fixture: every bin measure, side summary, comparison, split-half comparison and the
    schedule diff recomputes; every tampered number and a mutated pixel are mismatches."""

    def test_the_c_sharp_fixture_recomputes(self):
        side, atlas = _burst_fixture()
        self.assertEqual([], pp.recompute_burst_case(side, atlas))
        burst = side["burst"]
        self.assertEqual(6, len(burst["views"]))
        self.assertEqual([8] * 16, burst["samples"]["real"])
        self.assertEqual(pp.BURST_KEYS, tuple(burst))
        self.assertIsNone(side["fx"])

    def test_every_value_of_the_fixture_is_bit_identical(self):
        side, (w, _h, _bpp, px) = _burst_fixture()
        burst = side["burst"]
        meta, n_of = burst["atlas"], burst["samples"]["real"]
        tile, bins, rows, views = meta["tile"], meta["bins"], meta["rows"], meta["views"]
        checked = 0
        for e in burst["views"]:
            sides = {}
            for name in pp.BURST_SIDE_KEYS:
                y = rows.index("%s-%s" % (name, e["layer"])) * tile
                measured = []
                for b in range(bins):
                    m, problems = pp.burst_measure_bin(px, w, (views.index(e["view"]) * bins + b) * tile, y,
                                                       tile, n_of[b], e["source"]["%sPx" % name])
                    self.assertEqual([], problems)
                    for key in pp.BURST_BIN_MEASURE_KEYS:
                        self.assertEqual(e[name]["bins"][b][key], m[key], (e["view"], e["layer"], name, b, key))
                        checked += 1
                    measured.append(m)
                sides[name] = pp.burst_measure_side(measured)
                for key in ("onsetBin", "peakBin", "lastCoreBin", "peakCorePx"):
                    self.assertEqual(e[name][key], sides[name][key])
                    checked += 1
            got = pp.burst_compare(sides["real"], sides["ghost"], e["source"], e["layer"])
            for key in pp.BURST_COMPARE_KEYS:
                self.assertEqual(e["compare"][key], got[key], (e["view"], e["layer"], key))
                checked += 1
        self.assertEqual(6 * 2 * 16 * 9 + 6 * 2 * 4 + 6 * 12, checked)

    def test_the_failing_measures_are_the_c_sharp_ones(self):
        # PartParityBurstMetricsTests.Fixture_ExercisesEveryMeasureItClaims, from the sidecar.
        side, _ = _burst_fixture()
        want = {("burst-side", "flame"): ["onset"], ("burst-side", "smoke"): [],
                ("burst-top", "flame"): ["centroid-offset"], ("burst-top", "smoke"): ["smoke"],
                ("burst-far", "flame"): ["colour"], ("burst-far", "smoke"): ["smoke"]}
        for e in side["burst"]["views"]:
            got = pp.burst_failing_measures(e["layer"], e["real"], e["ghost"], e["compare"])
            self.assertEqual(want[(e["view"], e["layer"])], got, (e["view"], e["layer"]))
        sc = pp.burst_schedule_compare(side["burst"]["schedule"]["real"], side["burst"]["schedule"]["ghost"])
        self.assertEqual("warn", sc["level"])
        self.assertTrue(sc["powerDiffers"])
        self.assertEqual("smoke-missing", next(e for e in side["burst"]["views"]
                                               if (e["view"], e["layer"]) == ("burst-top", "smoke"))["compare"]["presence"])

    def test_every_tampered_fixture_number_is_a_mismatch(self):
        side, atlas = _burst_fixture()
        targets = [("bins", k) for k in pp.BURST_BIN_MEASURE_KEYS] \
            + [("side", k) for k in ("onsetBin", "peakBin", "lastCoreBin", "peakCorePx")] \
            + [("compare", k) for k in pp.BURST_COMPARE_KEYS if k != "presence"]
        for block, key in targets:
            with self.subTest(block=block, key=key):
                bad = fx.clone(side)
                if block == "bins":
                    holder = next(b for e in bad["burst"]["views"] for b in e["real"]["bins"]
                                  if b[key] is not None)
                elif block == "side":
                    holder = next(e["real"] for e in bad["burst"]["views"] if e["real"][key] is not None)
                else:
                    holder = next(e["compare"] for e in bad["burst"]["views"] if e["compare"][key] is not None)
                value = holder[key]
                if isinstance(value, list):
                    value[-1] += 0.001
                else:
                    holder[key] = value + (1 if key in pp.BURST_EXACT_KEYS or block == "side" else 1e-6)
                diffs = pp.recompute_burst_case(bad, atlas)
                self.assertGreaterEqual(len(diffs), 1, diffs)
                self.assertTrue(any(key in d for d in diffs), diffs)
        # A presence reason and a schedule fact.
        bad = fx.clone(side)
        bad["burst"]["views"][3]["compare"]["presence"] = None
        self.assertTrue(any("compare.presence" in d for d in pp.recompute_burst_case(bad, atlas)))
        bad = fx.clone(side)
        bad["burst"]["scheduleCompare"]["powerDiffers"] = False
        self.assertEqual(["scheduleCompare.powerDiffers:False!=True"], pp.recompute_burst_case(bad, atlas))

    def test_a_split_half_number_is_rechecked(self):
        side, atlas = _burst_fixture()
        side["burst"]["views"][0]["splitHalf"]["even"]["compare"]["peakAreaRatio"] += 1e-6
        diffs = pp.recompute_burst_case(side, atlas)
        self.assertEqual(1, len(diffs), diffs)
        self.assertIn("splitHalf.even.compare.peakAreaRatio", diffs[0])

    def test_a_mutated_atlas_pixel_is_a_mismatch(self):
        side, (w, h, bpp, px) = _burst_fixture()
        tile, bins = side["burst"]["atlas"]["tile"], side["burst"]["atlas"]["bins"]
        mutated = bytearray(px)
        # The real flame of burst-side, bin 6, its centre pixel: drop it from the envelope.
        x, y = 6 * tile + tile // 2, tile // 2
        i = (y * w + x) * 4
        self.assertGreater(mutated[i + 3], 0)
        mutated[i:i + 4] = b"\0\0\0\0"
        diffs = pp.recompute_burst_case(side, (w, h, bpp, bytes(mutated)))
        self.assertTrue(any("burst-side:flame.real.bins[6].envelopePx" in d for d in diffs), diffs[:5])
        # An alpha no sample count writes.
        mutated = bytearray(px)
        mutated[i + 3] = 1
        self.assertTrue(any("is no count of 8 samples" in d for d in pp.recompute_burst_case(side, (w, h, bpp, bytes(mutated)))))

    def test_the_layout_is_checked(self):
        side, (w, h, bpp, px) = _burst_fixture()
        self.assertIn("burst atlas is", pp.recompute_burst_case(side, (w - 48, h, bpp, px))[0])
        bad = fx.clone(side)
        bad["burst"]["atlas"]["rows"] = ["real-flame"]
        self.assertIn("rows=", pp.recompute_burst_case(bad, (w, h, bpp, px))[0])

    def test_the_c_sharp_measures_hold_no_constant_of_their_own(self):
        # Every constant is PartParityFxRules' (design G.7 X3), so the transcription reads
        # BURST_THRESHOLDS / FX_* and no number of its own.
        path = os.path.join(CS_DIR, "PartParityBurstMetrics.cs")
        with open(path, encoding="utf-8-sig") as fh:
            text = _strip_cs_comments(fh.read())
        self.assertNotIn("const ", text)
        self.assertNotIn("static readonly", text)
        for literal in ("0.95", "0.6", "1.6", "0.3", "64", "256", "0.0001"):
            self.assertNotRegex(text, r"(?<![\w.])%s(?![\w.])" % re.escape(literal), literal)
        self.assertIn("PartParityMetrics.NearestRankPercentile(distances, PartParityFxRules.BurstRadiusPercentile)", text)
        self.assertIn("if (real.PeakCorePx >= min && ghost.PeakCorePx == 0)", text)
        self.assertIn("(double)(ghost.LastCoreBin.Value - real.LastCoreBin.Value) / (real.LastCoreBin.Value + 1)", text)

    def test_the_schedule_and_presence_rules_on_their_own(self):
        blast = {"index": 1, "power": 0.5, "offsetM": [0.0, 0.0, 0.0]}
        self.assertEqual("ok", pp.burst_schedule_compare([blast], [dict(blast, offsetM=[0.9, 0, 0])])["level"])
        self.assertEqual("fail", pp.burst_schedule_compare([blast], [])["level"])
        self.assertEqual("fail", pp.burst_schedule_compare([blast], [dict(blast, index=0)])["level"])
        self.assertEqual("fail", pp.burst_schedule_compare([blast], [dict(blast, offsetM=[3.0, 0, 0])])["level"])
        self.assertEqual("warn", pp.burst_schedule_compare([blast], [dict(blast, power=0.6)])["level"])
        side = lambda core: {"peakCorePx": core}
        self.assertEqual("burst-missing", pp.burst_presence_reason("flame", side(64), side(0)))
        self.assertEqual("burst-extra", pp.burst_presence_reason("flame", side(0), side(64)))
        self.assertIsNone(pp.burst_presence_reason("flame", side(63), side(0)))
        self.assertIsNone(pp.burst_presence_reason("smoke", side(255), side(0)))
        self.assertEqual("smoke-missing", pp.burst_presence_reason("smoke", side(256), side(0)))


def _hand_side(cores, chroma=None):
    """Per-bin cores (envelope = core) and chromaticities (None: undefined), as
    PartParityBurstMetricsTests.HandSide builds them."""
    return pp.burst_measure_side([{"corePx": c, "envelopePx": c,
                                   "chromaticity": None if chroma is None else chroma[b]}
                                  for b, c in enumerate(cores)])


def _hand_failing(layer, real, ghost, real_chroma=None, ghost_chroma=None):
    r, g = _hand_side(real, real_chroma), _hand_side(ghost, ghost_chroma)
    return pp.burst_failing_measures(layer, r, g, pp.burst_compare(r, g, None, layer))


def _side_with(cores, centroids=None, chroma=None):
    bins = []
    for b, core in enumerate(cores):
        bins.append({"corePx": core, "envelopePx": core,
                     "coreCentroid": centroids[b] if centroids and core > 0 else None,
                     "chromaticity": chroma[b] if chroma and core > 0 else None})
    return pp.burst_measure_side(bins)


_SOURCE8 = {"realPx": [64.0, 64.0], "ghostPx": [64.0, 64.0], "diameterPx": 8.0}


class BurstControlMeasureTests(unittest.TestCase):
    """The twin of PartParityRigCaptureTests' burst control cells (flight 2026-11-28_1839): the
    centroid is read at each side's first core bin, colour at each side's own peak bin and over
    the onset-paired bins, so the real-vs-real noise floor and a late ghost pass where they
    should while a shifted or hue-rotated ghost still fails."""

    CORES = [0, 400, 1600, 2800, 2000, 500, 0, 0]
    LATE = [0, 0, 0, 400, 1600, 2800, 2000, 500]
    REAL_AT = [None, [60.0, 57.0], [60.0, 56.0], [60.0, 58.0], [60.0, 58.0], [60.0, 59.0], None, None]

    def _compare(self, real, ghost, source=None):
        return pp.burst_compare(real, ghost, source, "flame")

    def test_the_centroid_is_read_where_the_blast_was_placed(self):
        drift = [None, [60.5, 57.5], [59.0, 52.0], [57.0, 50.0], [57.0, 49.0], [56.0, 50.0], None, None]
        real, ghost = _side_with(self.CORES, self.REAL_AT), _side_with(self.CORES, drift)
        c = self._compare(real, ghost, _SOURCE8)
        self.assertLess(c["centroidOffset"], pp.BURST_THRESHOLDS["burstCentroidOffsetWarn"])
        self.assertEqual([], pp.burst_failing_measures("flame", real, ghost, c))
        shifted = [None, [60.0, 45.0], [60.0, 44.0], [60.0, 46.0], [60.0, 46.0], [60.0, 47.0], None, None]
        ghost = _side_with(self.CORES, shifted)
        c = self._compare(real, ghost, _SOURCE8)
        self.assertAlmostEqual(1.5, c["centroidOffset"], places=9)
        self.assertIn("centroid-offset", pp.burst_failing_measures("flame", real, ghost, c))
        late_at = [None, None, None, [60.0, 57.0], [59.0, 52.0], [57.0, 50.0], [57.0, 49.0], [56.0, 50.0]]
        c = self._compare(real, _side_with(self.LATE, late_at), _SOURCE8)
        self.assertAlmostEqual(0.0, c["centroidOffset"], places=9)
        self.assertEqual(1, pp.burst_first_core_bin(real))
        self.assertIsNone(pp.burst_first_core_bin(_side_with([0, 0])))

    def test_colour_is_judged_apart_from_timing(self):
        white, yellow, orange, red = [0.34, 0.33], [0.45, 0.40], [0.55, 0.35], [0.62, 0.30]
        real = _side_with(self.CORES, None, [None, white, yellow, orange, red, red, None, None])
        ghost = _side_with(self.LATE, None, [None, None, None, white, yellow, orange, red, red])
        c = self._compare(real, ghost)
        self.assertEqual(2.0, c["onsetDeltaBins"])
        self.assertEqual(0.0, c["chromaDistance"])
        self.assertEqual(0.0, c["chromaDistanceMean"])
        failing = pp.burst_failing_measures("flame", real, ghost, c)
        self.assertIn("onset", failing)
        self.assertNotIn("colour", failing)
        wrong = _side_with(self.CORES, None, [None, red, red, red, white, white, None, None])
        self.assertIn("colour", pp.burst_failing_measures("flame", real, wrong, self._compare(real, wrong)))

    def test_a_ghost_fire_out_at_the_real_peak_is_radius_zero(self):
        # ctl-burst-power in flight 2026-11-28_1922: the lowered prefab's fire is out when the
        # real one is at its largest, so the ghost bin there has no envelope. That is a radius
        # of 0 (a fail), not an unmeasured one.
        real = pp.burst_measure_side([{"corePx": c, "envelopePx": e, "radiusPx": r} for c, e, r in
                                      ((467, 1696, 32.0), (1685, 4086, 52.5), (2964, 5552, 60.0),
                                       (2528, 5933, 59.0), (329, 3396, 64.0), (0, 1364, 69.0))])
        ghost = pp.burst_measure_side([{"corePx": c, "envelopePx": e, "radiusPx": r} for c, e, r in
                                       ((743, 2452, 32.0), (2905, 5036, 42.0), (0, 3361, 36.0),
                                        (0, 0, None), (0, 0, None), (0, 0, None))])
        self.assertEqual(3, real["peakBin"])
        c = self._compare(real, ghost, _SOURCE8)
        self.assertEqual(0.0, c["radiusRatio"])
        self.assertIn("radius", pp.burst_failing_measures("flame", real, ghost, c))
        self.assertIsNone(pp.burst_radius_ratio({"radiusPx": None, "envelopePx": 10}, {"radiusPx": 5.0, "envelopePx": 3}))
        self.assertIsNone(pp.burst_radius_ratio({"radiusPx": 40.0, "envelopePx": 10}, {"radiusPx": None, "envelopePx": 3}))
        self.assertEqual(0.5, pp.burst_radius_ratio({"radiusPx": 40.0, "envelopePx": 10}, {"radiusPx": 20.0, "envelopePx": 3}))

    def test_the_real_vs_real_control_flies_four_trials_a_side(self):
        self.assertEqual(pp.BURST_REAL_VS_REAL_TRIALS, pp.burst_trial_count("ctl-burst-real-vs-real"))
        for cid in ("ctl-burst-power", "ctl-dust-real-vs-real", "fueltank--basic--vessel-explode-x1--air--c6746fce", None):
            with self.subTest(case=cid):
                self.assertEqual(pp.BURST_TRIALS, pp.burst_trial_count(cid))

    def test_a_faint_dust_haze_covers_where_the_smoke_line_would_not(self):
        self.assertTrue(pp.fx_sample_covered("dust", 120, 110, 90, 26))
        self.assertFalse(pp.fx_sample_covered("smoke", 120, 110, 90, 26))
        self.assertTrue(pp.fx_sample_covered("dust", 0, 0, 0, pp.FX_DUST_ALPHA_COVERED))
        self.assertFalse(pp.fx_sample_covered("dust", 255, 255, 255, pp.FX_DUST_ALPHA_COVERED - 1))


class BurstFailLineTests(unittest.TestCase):
    """The fail lines no fixture entry reaches, on the hand-built measures of
    PartParityBurstMetricsTests.TheFailLines_OnHandBuiltMeasures_AreTheOnesThePythonTwinPins
    (same inputs, same failing lists), and the schedule's boundary cases of
    TheSchedule_PositionLineIsStrict_AndPowerIsReadInsideOneIndexOnly."""

    def test_duration_fails_past_its_line_and_warns_inside_it(self):
        real = [0, 100, 200, 300, 200, 150, 100, 50]
        self.assertEqual(["duration"], _hand_failing("flame", real, [0, 100, 200, 300, 0, 0, 0, 0]))
        self.assertEqual([], _hand_failing("flame", real, [0, 100, 200, 300, 200, 0, 0, 0]))

    def test_peak_time_fails_past_its_line_and_warns_on_it(self):
        real = [0, 100, 300, 200, 200, 200, 100, 50]
        self.assertEqual(["peak-time"], _hand_failing("flame", real, [0, 100, 200, 200, 200, 300, 100, 50]))
        self.assertEqual([], _hand_failing("flame", real, [0, 100, 200, 200, 300, 200, 100, 50]))

    def test_a_peak_tie_is_the_plateau_centre(self):
        # Two equal tops (bins 2 and 5) centre on bin 4 (3.5, half up): 2 bins from the
        # ghost's bin 2, a warn (PartParityBurstMetrics.PlateauCentre).
        real = [0, 100, 300, 200, 200, 300, 100, 50]
        self.assertEqual([2, 5], pp.burst_peak_plateau([{"envelopePx": e} for e in real]))
        self.assertEqual(4, _hand_side(real)["peakBin"])
        self.assertEqual([], _hand_failing("flame", real, [0, 100, 300, 200, 200, 200, 100, 50]))

    def test_a_flat_top_reads_its_centre_and_pools_its_colour(self):
        # P9-burst-dust 2026-11-28_2044, custom-l20 far flame (the C# twin:
        # PartParityBurstMetricsTests.AFlatTop_ReadsNoPeakTimeAndPoolsItsColour).
        re_ = [610, 1212, 1641, 2073, 2049, 1845, 1423, 577]
        ge = [608, 1336, 1765, 2065, 2168, 2193, 1621, 315]
        chroma = [[0.38, 0.36], [0.48, 0.36], [0.49, 0.33], [0.49, 0.30], [0.51, 0.29], [0.57, 0.23],
                  [0.63, 0.19], [0.44, 0.34]]
        real = [{"envelopePx": e, "corePx": e // 2, "chromaticity": chroma[b], "luminance": 100.0 - 10 * b}
                for b, e in enumerate(re_)]
        ghost = [{"envelopePx": e, "corePx": e // 2, "chromaticity": chroma[b], "luminance": 100.0 - 10 * b}
                 for b, e in enumerate(ge)]
        self.assertEqual([3, 4], pp.burst_peak_plateau(real))
        self.assertEqual([3, 4, 5], pp.burst_peak_plateau(ghost))
        rs, gs = pp.burst_measure_side(real), pp.burst_measure_side(ghost)
        self.assertEqual((3, 4), (rs["peakBin"], gs["peakBin"]))
        c = pp.burst_compare(rs, gs, None, "flame")
        self.assertEqual(1.0, c["peakTimeDeltaBins"])
        self.assertLess(c["chromaDistance"], pp.FX_THRESHOLDS["chromaFail"])
        p = pp.burst_pooled_plateau(real, [3, 4])
        self.assertAlmostEqual((2073 * 0.49 + 2049 * 0.51) / (2073 + 2049), p["chromaticity"][0], places=12)
        self.assertAlmostEqual((2073 * 70.0 + 2049 * 60.0) / (2073 + 2049), p["luminance"], places=12)
        self.assertIsNone(pp.burst_pooled_plateau(real, []))
        self.assertIsNone(pp.burst_plateau_centre(real, []))
        self.assertEqual([], pp.burst_peak_plateau([{}]))

    def test_the_weak_core_boundary(self):
        low = pp.FX_PRESENCE_MIN_PX
        self.assertEqual([], _hand_failing("flame", [0, 0, low - 1, 0, 0, 0, 0, 0], [0, 0, 0, 0, low - 1, 0, 0, 0]))
        self.assertEqual(["onset", "duration"],
                         _hand_failing("flame", [0, 0, low, 0, 0, 0, 0, 0], [0, 0, 0, 0, low - 1, 0, 0, 0]))
        self.assertEqual(["onset", "duration"],
                         _hand_failing("flame", [0, 0, low - 1, 0, 0, 0, 0, 0], [0, 0, 0, 0, low, 0, 0, 0]))

    def test_the_smoke_peak_area_under_the_weak_core_rule(self):
        low = pp.FX_PRESENCE_MIN_PX
        ghost = [0, 0, 15, 18, 15, 0, 0, 0]
        self.assertEqual([], _hand_failing("smoke", [0, 0, 50, low - 1, 50, 0, 0, 0], ghost))
        self.assertEqual(["smoke"], _hand_failing("smoke", [0, 0, 50, low, 50, 0, 0, 0], ghost))

    def test_a_colour_wrong_off_the_peak_bin_fails_on_the_mean(self):
        same, other = [0.5, 0.3], [0.3, 0.5]
        real_chroma = [None, same, same, same, same, same, None, None]
        ghost_chroma = [None, other, other, same, other, other, None, None]
        cores = [0, 100, 200, 300, 200, 100, 0, 0]
        self.assertEqual(["colour"], _hand_failing("flame", cores, cores, real_chroma, ghost_chroma))
        r, g = _hand_side(cores, real_chroma), _hand_side(cores, ghost_chroma)
        c = pp.burst_compare(r, g, None, "flame")
        self.assertEqual(0.0, c["chromaDistance"])
        self.assertGreater(c["chromaDistanceMean"], pp.FX_THRESHOLDS["chromaFail"])

    def test_the_schedule_position_line_is_strict(self):
        tol = pp.BURST_THRESHOLDS["burstSchedulePositionToleranceM"]
        blast = {"index": 1, "power": 0.5, "offsetM": [0.0, 0.0, 0.0]}
        s = pp.burst_schedule_compare([blast], [dict(blast, offsetM=[tol, 0.0, 0.0])])
        self.assertEqual(tol, s["maxOffsetDeltaM"])
        self.assertEqual("ok", s["level"])
        self.assertEqual("fail", pp.burst_schedule_compare(
            [blast], [dict(blast, offsetM=[tol + 0.001, 0.0, 0.0])])["level"])

    def test_power_is_read_inside_one_index_only(self):
        blast = {"index": 1, "power": 0.5, "offsetM": [0.0, 0.0, 0.0]}
        s = pp.burst_schedule_compare([blast], [dict(blast, index=2, power=0.6)])
        self.assertEqual("fail", s["level"])
        self.assertTrue(s["indexDiffers"])
        self.assertFalse(s["powerDiffers"])
        s = pp.burst_schedule_compare([blast], [dict(blast, power=0.6, offsetM=[3.0, 0.0, 0.0])])
        self.assertEqual("fail", s["level"])
        self.assertFalse(s["indexDiffers"])
        self.assertTrue(s["powerDiffers"])


# ---------------------------------------------------------------------------
# P9 X5: the burst and dust judge over synthetic sweeps. A burst case is built in the row
# shape X1 / X3 fixed (the C# fixture's top level, a burst block whose every bin is measured
# from its own atlas tile by the X3 transcription); a dust case in E.4's entry shape over the
# dust views (design G.7 "X5 as built").
# ---------------------------------------------------------------------------

BTILE, BN, BBINS = 32, 8, 16
# The part box is small against its own blast, as on the rig (a 3 m shift reads 1.60 of it):
# 4 px against a 10 px flame, so the 4 px shifted ghost reads 1.0, twice the 0.5 fail line,
# while a larger shift of these discs would cross the radius fail line first.
BURST_SRC = {"realPx": [16.0, 16.0], "ghostPx": [16.0, 16.0], "diameterPx": 4.0}
FLAME_R = (0, 5, 7, 9, 10, 10, 9, 8, 7, 6, 5, 0, 0, 0, 0, 0)
SMOKE_R = (0, 0, 8, 10, 12, 13, 13, 12, 11, 10, 9, 8, 0, 0, 0, 0)
HUE = (60, 90, 200)


def _bspec(layer, radii=None, dx=0, rgb=None, scale=1.0, late=0, cut=None):
    """One side's per-bin discs of a layer: radii (``late`` bins later, ``cut`` blank from
    that bin on, each radius times ``scale``), the centre ``dx`` px right of the source."""
    radii = list(radii or (FLAME_R if layer == "flame" else SMOKE_R))
    radii = ([0] * late + radii)[:BBINS]
    if cut is not None:
        radii = radii[:cut] + [0] * (BBINS - cut)
    return {"r": tuple(int(round(r * scale)) for r in radii), "dx": dx,
            "rgb": rgb or (ORANGE if layer == "flame" else GREY)}


BLANK_SPEC = {"r": (0,) * BBINS, "dx": 0, "rgb": ORANGE}
_BURST_TILES = {}
_BURST_BINS = {}


def _burst_disc(radius, dx, rgb):
    key = (radius, dx, rgb)
    if key not in _BURST_TILES:
        out = bytearray(BTILE * BTILE * 4)
        cx, cy = 16 + dx, 16
        for y in range(BTILE):
            for x in range(BTILE):
                if radius and (x + 0.5 - cx) ** 2 + (y + 0.5 - cy) ** 2 <= radius * radius:
                    i = (y * BTILE + x) * 4
                    out[i:i + 4] = bytes(rgb) + bytes([pp.fx_tile_alpha(BN, BN)])
        _BURST_TILES[key] = bytes(out)
    return _BURST_TILES[key]


def _burst_tiles(spec):
    return [_burst_disc(r, spec["dx"], spec["rgb"]) for r in spec["r"]]


def _burst_side(tiles, source):
    out = []
    for t in tiles:
        key = (t, tuple(source))
        if key not in _BURST_BINS:
            m, problems = pp.burst_measure_bin(t, BTILE, 0, 0, BTILE, BN, source)
            assert not problems, problems
            _BURST_BINS[key] = m
        out.append(fx.clone(_BURST_BINS[key]))
    return pp.burst_measure_side(out)


def _burst_half(trials, real_tiles, ghost_tiles, layer):
    r = _burst_side(real_tiles, BURST_SRC["realPx"])
    g = _burst_side(ghost_tiles, BURST_SRC["ghostPx"])
    return {"trials": trials, "samples": [BN // 2] * len(real_tiles), "real": r, "ghost": g,
            "compare": pp.burst_compare(r, g, BURST_SRC, layer)}


def _burst_entry(view, layer, real, ghost, odd_ghost=None):
    rt, gt = _burst_tiles(real), _burst_tiles(ghost)
    whole = _burst_half(None, rt, gt, layer)
    even = _burst_half([1, 3], rt, gt, layer)
    odd = _burst_half([2, 4], rt, _burst_tiles(odd_ghost) if odd_ghost else gt, layer)
    doc = {"view": view, "layer": layer, "width": BTILE, "height": BTILE, "source": BURST_SRC,
           "real": whole["real"], "ghost": whole["ghost"], "compare": whole["compare"],
           "splitHalf": {"even": even, "odd": odd}}
    return json.loads(json.dumps(doc))


def _blast(index=1, power=0.5, offset=(0.0, 0.0, 0.0)):
    return {"frame": 12, "t": 0.0, "offsetM": list(offset), "power": power,
            "prefab": "fx-explosion-%d" % index, "index": index}


@fx.memo_case
def _burst_case(case_id="fueltank--default--explode--air--0000c0de", ghost=None, real=None,
                family="explode", state="explode", context="air", part="fuelTank",
                schedule=None, structure=True, trigger=True, status="ok", views=None, odd=None):
    """(sidecar, {(row, view): [tile per bin]}) of one burst case. ``real`` / ``ghost`` are
    {layer: spec} (default: the real burst, the ghost the real one with its layers replaced);
    ``views`` {(view, layer): ghost spec} overrides one entry; ``odd`` {(view, layer): spec}
    the odd trial half's ghost."""
    with open(BURST_FIXTURE + pp.SIDECAR_SUFFIX, encoding="utf-8") as fh:
        doc = json.load(fh)
    real = dict({layer: _bspec(layer) for layer in pp.BURST_LAYERS}, **(real or {}))
    ghost = dict(real, **(ghost or {}))
    views = views or {}
    odd = odd or {}
    doc.update({"caseId": case_id, "part": part, "title": part, "source": "Squad",
                "state": state, "context": context, "setup": {"status": status, "detail": None}})
    window = pp.burst_window_for(family)
    bins = pp.burst_bin_count(window)
    cut = lambda spec: dict(spec, r=tuple(spec["r"][:bins]))  # noqa: E731
    real, ghost = {k: cut(v) for k, v in real.items()}, {k: cut(v) for k, v in ghost.items()}
    views, odd = {k: cut(v) for k, v in views.items()}, {k: cut(v) for k, v in odd.items()}
    blocks = schedule if schedule is not None else ([_blast()], [_blast()])
    sc = pp.burst_schedule_compare(*blocks)
    entries, tiles = [], {}
    for view in pp.BURST_VIEWS:
        for layer in pp.BURST_LAYERS:
            g = views.get((view, layer), ghost[layer])
            entries.append(_burst_entry(view, layer, real[layer], g, odd.get((view, layer))))
            tiles[("real-" + layer, view)] = _burst_tiles(real[layer])
            tiles[("ghost-" + layer, view)] = _burst_tiles(g)
    doc["burst"] = {
        "family": family, "module": None, "moduleIndex": None, "potential": 0.5, "stackSize": None,
        "standIn": "custom" if family == "burst-custom" else None, "lengthM": None, "fxGroup": None,
        "windowS": window, "binS": pp.BURST_BIN_S, "bins": bins, "trials": pp.burst_trial_count(case_id),
        "samples": {"real": [BN] * bins, "ghost": [BN] * bins},
        "trigger": {"frame": 12, "ut": 100.5, "realTagged": 3, "ghostTagged": 3,
                    "ghostEvent": "Destroyed"} if trigger else None,
        "schedule": {"real": blocks[0], "ghost": blocks[1]},
        "scheduleCompare": {k: sc[k] for k in pp.BURST_SCHEDULE_COMPARE_KEYS},
        "atlas": {"file": case_id + pp.BURST_ATLAS_SUFFIX, "rows": list(pp.BURST_ATLAS_ROWS),
                  "views": list(pp.BURST_VIEWS), "bins": bins, "tile": BTILE},
        "views": entries,
        "structure": {"fxMissingOnGhost": [], "fxExtraOnGhost": [], "fxDiffers": [],
                      "lightsDiffer": []} if structure is True else structure,
    }
    return json.loads(json.dumps(doc)), tiles


def _burst_atlas(doc, tiles):
    meta = doc["burst"]["atlas"]
    views, bins = meta["views"], meta["bins"]
    width = len(views) * bins * BTILE
    out = bytearray()
    for row in meta["rows"]:
        for y in range(BTILE):
            for v in views:
                for t in tiles[(row, v)]:
                    out += t[y * BTILE * 4:(y + 1) * BTILE * 4]
    return width, len(meta["rows"]) * BTILE, 4, bytes(out)


BROKEN_BURSTS = {
    # name: (ghost {layer: spec}, the measures the flame entries fail, the smoke entries fail)
    "intact": ({}, [], []),
    "late": ({"flame": _bspec("flame", late=2), "smoke": _bspec("smoke", late=2)}, ["onset"], []),
    # The real top is bins 4 and 5 (centre 5); this ghost's is bin 8, 3 bins late.
    "peak-late": ({"flame": _bspec("flame", radii=(0, 5, 6, 7, 8, 9, 9, 9, 10, 8, 6, 5, 0, 0, 0, 0))},
                  ["peak-time"], []),
    "cut": ({"flame": _bspec("flame", cut=6)}, ["duration"], []),
    "small": ({"flame": _bspec("flame", scale=0.7), "smoke": _bspec("smoke", scale=0.7)},
              ["peak-area"], ["smoke"]),
    "big": ({"flame": _bspec("flame", scale=1.3)}, ["peak-area"], []),
    "shifted": ({"flame": _bspec("flame", dx=4)}, ["centroid-offset"], []),
    "hue": ({"flame": _bspec("flame", rgb=HUE)}, ["colour"], []),
    "missing": ({"flame": BLANK_SPEC, "smoke": BLANK_SPEC}, ["presence"], ["smoke"]),
}


def _burst_control(cid):
    """(sidecar, tiles) of one burst control whose evidence meets its requirement."""
    flame = lambda **kw: {"flame": _bspec("flame", **kw)}  # noqa: E731
    if cid == "ctl-burst-empty":
        return _burst_case(cid, real={"flame": BLANK_SPEC, "smoke": BLANK_SPEC},
                           schedule=([], []))
    if cid == "ctl-burst-off":
        return _burst_case(cid, ghost={"flame": BLANK_SPEC, "smoke": BLANK_SPEC},
                           schedule=([_blast()], []))
    if cid == "ctl-burst-power":
        return _burst_case(cid, ghost=flame(scale=1.4), schedule=([_blast()], [_blast(2, 1.0)]))
    ghost = {"ctl-burst-late": flame(late=2), "ctl-burst-shift": flame(dx=4),
             "ctl-burst-hue": flame(rgb=HUE)}.get(cid, {})
    return _burst_case(cid, ghost=ghost)


def _write_p9_case(label_dir, doc, tiles):
    if doc.get("burst") is not None:
        atlas, name = _burst_atlas(doc, tiles), doc["burst"]["atlas"]["file"]
    else:
        atlas, name = _dust_atlas(doc, tiles), doc["dust"]["atlas"]["file"]
    with open(os.path.join(label_dir, name), "wb") as fh:
        fh.write(gui_mirror.write_png(*atlas))
    with open(os.path.join(label_dir, doc["caseId"] + pp.SIDECAR_SUFFIX), "w", encoding="utf-8") as fh:
        fh.write(json.dumps(doc))


def _build_p9_sweep(label_dir, cases, settings, controls=None, outcomes=None, label="pp9"):
    """A COMPLETE burst or dust sweep: every control of the run's set (``controls`` overrides
    one; an ``n/a`` control writes no sidecar) and ``cases``, a list of (sidecar, tiles)."""
    os.makedirs(label_dir, exist_ok=True)
    settings = dict(settings)
    ids = pp.control_set(settings)
    settings.setdefault("controlSet", ",".join(ids))
    outcomes = dict(outcomes or {})
    make = _dust_control if pp.is_dust_run(settings) else _burst_control
    for cid in ids:
        if outcomes.get(cid) != pp.CONTROLS_NOT_APPLICABLE:
            if (controls or {}).get(cid):
                _write_p9_case(label_dir, *controls[cid])
            else:
                fx.replay_files((make.__name__, cid), lambda d, cid=cid: _write_p9_case(d, *make(cid)),
                                label_dir)
    rows = []
    for i, (doc, tiles) in enumerate(cases):
        _write_p9_case(label_dir, doc, tiles)
        block = doc.get("burst") or doc.get("dust") or {}
        rows.append({"index": i, "caseId": doc["caseId"], "part": doc["part"], "title": doc["part"],
                     "source": "Squad", "skin": "default", "state": doc["state"],
                     "context": doc["context"], "sidecar": doc["caseId"] + pp.SIDECAR_SUFFIX,
                     "setupStatus": doc["setup"]["status"], "maxShapeBlobPx": 0,
                     "maxColorBlobPx": 0, "minIou": 1, "missingRendered": 0, "extraRendered": 0,
                     "family": block.get("family"), "actionResult": None, "reached": None})
    manifest = {
        "schema": pp.MANIFEST_SCHEMA, "label": label, "profile": "stock-minimal",
        "gameDataMods": ["Parsek", "Squad"], "dllHash": "0" * 64, "tile": STILE,
        "views": list(fx.VIEWS), "measure": {}, "settings": settings,
        "controls": [{"id": c, "subject": "s", "required": "r", "outcome": outcomes.get(c, "ok"),
                      "detail": ""} for c in ids],
        "cases": rows, "exclusions": [],
        "progress": {"complete": True, "cases": len(rows), "completeCases": len(rows),
                     "setupFaults": 0, "controls": "ok", "crashed": []},
    }
    with open(os.path.join(label_dir, pp.MANIFEST_FILE), "w", encoding="utf-8") as fh:
        fh.write(json.dumps(manifest))
    return manifest


BURST_SETTINGS = {"fx": "explode", "states": "none", "contexts": "air"}
DUST_SETTINGS = {"fx": "dust", "states": "none", "contexts": "ground"}


def _judge_p9_dir(label_dir, gating=False, read_png=gui_mirror.read_png, label="pp9"):
    return pp.evaluate_sweep(_read_dir(label_dir, label), RUN_ID, gating, read_png,
                             lambda n: os.path.join(label_dir, n))


def _burst_cases(n=3, **kw):
    return [_burst_case("fueltank%d--default--explode--air--0000c0d%d" % (i, i), **kw) for i in range(n)]


# ----- the synthetic dust case -----

DUST_REAL = {"dust": (_plume(y0=14, width=20, rgb=GREY), _disc(14, rgb=GREY)),
             "flame": (_plume(), _disc())}
NO_DUST = {"dust": FX_DARK, "flame": DUST_REAL["flame"]}


def _dust_tile_of(table, layer, view):
    side, top = table[layer]
    return top if view == pp.DUST_AXIS_VIEW else side


def _dust_raycast(hits=4, surface="terrain"):
    sample = {"hit": hits > 0, "surface": surface, "distanceM": 10.0 if hits else None,
              "scaledFx": 0.64 if hits else 0.0}
    return {"surface": surface, "hits": hits, "misses": 0 if hits else 4,
            "distanceM": 10.0 if hits else None, "scaledFx": 0.64 if hits else 0.0,
            "pointM": [0.0, -10.0, 0.0] if hits else None, "normal": [0.0, 1.0, 0.0] if hits else None,
            "samples": [dict(sample) for _ in range(4)]}


@fx.memo_case
def _dust_case(case_id="liquidengine2.v2--default--dust-low--ground--0000d057", ghost=None, real=None,
               raycast=None, status="ok", state="dust-low", structure=True):
    """(sidecar, {(row, view): tile}) of one dust case: E.4's entries over the dust views (the
    dust and the flame layer, the event route), ``ghost`` the real tables with layers replaced."""
    with open(BURST_FIXTURE + pp.SIDECAR_SUFFIX, encoding="utf-8") as fh:
        doc = json.load(fh)
    real = dict(DUST_REAL, **(real or {}))
    ghost = dict(real, **(ghost or {}))
    doc.update({"caseId": case_id, "part": "liquidEngine2.v2", "title": "LV-T45", "source": "Squad",
                "state": state, "context": pp.CONTEXT_GROUND, "setup": {"status": status, "detail": None},
                "burst": None})
    entries = [_fx_entry(pp.P9_ROUTE, v, layer, _dust_tile_of(real, layer, v), _dust_tile_of(ghost, layer, v))
               for _r, v, layer in pp.dust_expected_entries()]
    tiles = {(side + "-" + layer, v): _dust_tile_of(real if side == "real" else ghost, layer, v)
             for side in ("real", "ghost") for layer in pp.DUST_LAYERS for v in pp.DUST_VIEWS}
    doc["dust"] = {
        "family": "dust", "module": "ModuleSurfaceFX", "moduleIndex": 1,
        "engineModule": "ModuleEnginesFX", "engineModuleIndex": 0, "surface": "terrain",
        "slotFraction": 0.2, "heightM": 10.0, "maxDistanceM": 50.0, "falloff": 2.0, "fxMax": 1.0,
        "throttle": 1.0, "drive": "throttle", "warmupS": 2.0,
        "plateau": {"real": {"settled": True}, "ghost": {"settled": True}}, "hold": 1.0,
        "samples": FN, "raycast": raycast or _dust_raycast(), "framing": {"clamped": False},
        "layers": list(pp.DUST_LAYERS),
        "atlas": {"file": case_id + pp.DUST_ATLAS_SUFFIX, "rows": list(pp.DUST_ATLAS_ROWS),
                  "cols": list(pp.DUST_VIEWS), "tile": FTILE},
        "views": entries,
        "structure": {"fxMissingOnGhost": [], "fxExtraOnGhost": [], "fxDiffers": [],
                      "lightsDiffer": []} if structure is True else structure,
    }
    return json.loads(json.dumps(doc)), tiles


def _dust_atlas(doc, tiles):
    meta = doc["dust"]["atlas"]
    rows, cols = meta["rows"], meta["cols"]
    out = bytearray()
    for row in rows:
        for y in range(FTILE):
            for v in cols:
                out += tiles[(row, v)][y * FTILE * 4:(y + 1) * FTILE * 4]
    return len(cols) * FTILE, len(rows) * FTILE, 4, bytes(out)


def _dust_control(cid):
    if cid == "ctl-dust-off":
        return _dust_case(cid, ghost={"dust": FX_DARK})
    if cid == "ctl-dust-above-reach":
        return _dust_case(cid, real={"dust": FX_DARK}, raycast=_dust_raycast(0, "none"),
                          state="dust-high")
    return _dust_case(cid)


def _dust_cases(n=3, **kw):
    return [_dust_case("engine%d--default--dust-low--ground--0000d05%d" % (i, i), **kw) for i in range(n)]


def _burst_fails(doc):
    """{(view, layer): failing measures} of a burst case, from the judge's own findings."""
    return {(e["view"], e["layer"]): pp.burst_entry_failing(e) for e in doc["burst"]["views"]}


class BurstJudgeTests(unittest.TestCase):
    """judge_burst (design G.3, G.4): the findings' fails are exactly the C# FailingMeasures,
    each broken ghost fails its own measure, the per-entry split-half cap, the schedule judged
    or reported, the structural raise, the flags and the contradictions."""

    def test_the_fails_are_the_c_sharp_failing_measures(self):
        side, _ = _burst_fixture()
        docs = [side] + [_burst_case(ghost=g)[0] for g, _f, _s in BROKEN_BURSTS.values()]
        checked = 0
        for doc in docs:
            for e in doc["burst"]["views"]:
                self.assertEqual(pp.burst_failing_measures(e["layer"], e["real"], e["ghost"], e["compare"]),
                                 pp.burst_entry_failing(e), (doc["caseId"], e["view"], e["layer"]))
                checked += 1
        self.assertEqual(6 * len(docs), checked)

    def test_each_broken_ghost_fails_its_own_measure(self):
        for name, (ghost, flame, smoke) in BROKEN_BURSTS.items():
            with self.subTest(ghost=name):
                doc, _ = _burst_case(ghost=ghost)
                self.assertEqual([], pp.burst_block_problems(doc))
                for (view, layer), got in _burst_fails(doc).items():
                    self.assertEqual(flame if layer == "flame" else smoke, got, (view, layer))
                v = pp.judge_case(doc)
                self.assertEqual("pass" if name == "intact" else "fail", v.verdict, v.reasons)
                for measure in flame:
                    for view in pp.BURST_VIEWS:
                        self.assertTrue(any(r.startswith("event:%s:flame:%s" % (view, measure)) or
                                            r == "event:%s:flame:burst-missing" % view for r in v.reasons),
                                        (measure, view, v.reasons))

    def test_the_c_sharp_fixture_judges_to_its_own_reasons(self):
        side, _ = _burst_fixture()
        v = pp.judge_case(side)
        self.assertEqual("fail", v.verdict)
        self.assertEqual((
            "event:burst-side:flame:onset=+2bins", "event:burst-side:flame:peak-time=+2bins",
            "event:burst-top:flame:centroid-offset=0.733", "event:burst-top:smoke:smoke-missing",
            "event:burst-far:flame:colour=peak chroma 0.4680 hueL1 2.0000",
            "event:burst-far:flame:colour=mean chroma 0.4680 hueL1 2.0000",
            "event:burst-far:smoke:smoke=peak-area 0.359",
            "schedule=power blast 0 0.5000/0.5500", "flag:burst-structure-not-measured"), v.reasons)
        self.assertEqual("burst-side:flame", v.worst_view)
        self.assertEqual("burst", v.burst.kind)
        doc = v.to_dict()["burst"]
        self.assertEqual({"judged": True, "level": "warn", "realCount": 1, "ghostCount": 1,
                          "indexDiffers": False, "powerDiffers": True},
                         {k: doc["schedule"][k] for k in ("judged", "level", "realCount", "ghostCount",
                                                          "indexDiffers", "powerDiffers")})
        groups = sorted({r.group for r in pp.p9_fail_reasons(v)})
        self.assertEqual(["burst:centroid-offset", "burst:onset", "burst:smoke", "burst:colour"],
                         sorted(groups, key=["burst:centroid-offset", "burst:onset", "burst:smoke",
                                             "burst:colour"].index))

    def test_a_split_half_disagreement_caps_that_entry_only(self):
        late = {("burst-side", "flame"): _bspec("flame", late=2)}
        doc, _ = _burst_case(views=late, odd={("burst-side", "flame"): BLANK_SPEC})
        self.assertEqual([], pp.burst_block_problems(doc))
        self.assertEqual("ghost presence burst-missing",
                         pp.burst_split_half_disagreement(doc["burst"]["views"][0]))
        j = pp.judge_burst(doc)
        self.assertEqual("warn", j.verdict, j.reasons)
        self.assertTrue(j.capped)
        self.assertEqual(("event:burst-side:flame:ghost presence burst-missing",), j.unsettled)
        self.assertIn(pp.CAP_BURST_UNSETTLED, j.flags)
        self.assertEqual(pp.REASON_BURST_UNSETTLED, j.reasons[-1])
        # The same break on a settled entry fails; a cap never reaches another entry.
        both = {**late, ("burst-top", "flame"): _bspec("flame", late=2)}
        doc, _ = _burst_case(views=both, odd={("burst-side", "flame"): BLANK_SPEC})
        j = pp.judge_burst(doc)
        self.assertEqual("fail", j.verdict)
        self.assertEqual(["warn", "fail"], [e.verdict for e in j.entries if e.layer == "flame"][:2])
        self.assertNotIn(pp.REASON_BURST_UNSETTLED, j.reasons)
        # Halves within the 10 % line agree.
        doc, _ = _burst_case(odd={("burst-side", "flame"): _bspec("flame", scale=0.98)})
        self.assertIsNone(pp.burst_split_half_disagreement(doc["burst"]["views"][0]))

    def test_the_schedule_is_judged_for_every_family_but_the_stand_ins(self):
        cases = {
            "count": (([_blast()], []), "fail", "schedule=count 1/0"),
            "index": (([_blast()], [_blast(2, 1.0)]), "fail", "schedule=index blast 0 1/2"),
            "offset": (([_blast()], [_blast(offset=(3.0, 0.0, 0.0))]), "fail", "schedule=offset blast 0 3.000m"),
            "power": (([_blast()], [_blast(power=0.55)]), "warn", "schedule=power blast 0 0.5000/0.5500"),
            "near": (([_blast()], [_blast(offset=(1.0, 0.0, 0.0))]), "pass", None),
        }
        for name, (schedule, verdict, reason) in cases.items():
            with self.subTest(schedule=name):
                doc, _ = _burst_case(schedule=schedule)
                self.assertEqual([], pp.burst_block_problems(doc))
                v = pp.judge_case(doc)
                self.assertEqual(verdict, v.verdict, v.reasons)
                self.assertEqual([reason] if reason else [], list(v.reasons))
                if verdict == "fail":
                    self.assertEqual(["burst:schedule"], [r.group for r in pp.p9_fail_reasons(v)])
        # A stand-in's schedule is reported, never judged.
        doc, _ = _burst_case("parsek.customexplosion--default--custom-l5--air--00000c05",
                             family="burst-custom", state="custom-l5", part=pp.BURST_CUSTOM_PART,
                             schedule=([_blast()], []))
        v = pp.judge_case(doc)
        self.assertEqual("pass", v.verdict, v.reasons)
        sched = v.burst.schedule
        self.assertFalse(sched["judged"])
        self.assertEqual([{"level": "fail", "reason": "schedule=count 1/0"}], sched["findings"])

    def test_a_rendered_effect_missing_or_extra_fails_and_an_unmeasured_structure_warns(self):
        doc, _ = _burst_case(structure={"fxMissingOnGhost": ["fx_explosion_med"], "fxExtraOnGhost": [
            {"key": "puff", "rendered": False}, "spark"], "fxDiffers": [], "lightsDiffer": []})
        v = pp.judge_case(doc)
        self.assertEqual("fail", v.verdict)
        self.assertEqual(("missing-burst:fx_explosion_med", "extra-burst:spark"), v.reasons)
        self.assertEqual(["burst:structure", "burst:structure"], [r.group for r in pp.p9_fail_reasons(v)])
        doc, _ = _burst_case(structure=None)
        v = pp.judge_case(doc)
        self.assertEqual(("warn", ("flag:burst-structure-not-measured",)), (v.verdict, v.reasons))

    def test_a_weak_core_skips_the_measures_and_warns(self):
        tiny = (0, 2, 3, 4, 3, 2, 0) + (0,) * 9
        doc, _ = _burst_case(real={"flame": _bspec("flame", radii=tiny)},
                             ghost={"flame": _bspec("flame", radii=tiny, late=3)})
        j = pp.judge_burst(doc)
        flame = [e for e in j.entries if e.layer == "flame"]
        self.assertEqual(["skipped"] * 3, [e.verdict for e in flame])
        self.assertEqual("warn", j.verdict, j.reasons)
        weak = [f for f in j.flags if f.startswith(pp.FLAG_BURST_WEAK_CORE)]
        self.assertEqual(3, len(weak), j.flags)
        self.assertTrue(weak[0].startswith("burst-weak-core:event:burst-side:flame:real="), weak[0])

    def test_what_a_case_says_against_itself_is_an_error(self):
        bad = {
            "family": dict(family="decouple", state="explode"),
            "context": dict(context="orbit"),
            "nothing-drawn": dict(real={"flame": BLANK_SPEC, "smoke": BLANK_SPEC}, schedule=([], [])),
            "no-blast": dict(schedule=([], [])),
        }
        want = {"family": "burst.family=decouple on a explode case",
                "context": "burst case context=orbit (the burst context is air)",
                "nothing-drawn": "the real side drew nothing on an ok explode case (envelope=false "
                                 "realTagged=3 realBlasts=0; the writer records burst-not-triggered)",
                "no-blast": "the real side drew nothing on an ok explode case (envelope=true "
                            "realTagged=3 realBlasts=0; the writer records burst-not-triggered)"}
        for name, kw in bad.items():
            with self.subTest(case=name):
                doc, _ = _burst_case(**kw)
                v = pp.judge_case(doc)
                self.assertEqual("error", v.verdict, v.reasons)
                self.assertEqual(want[name], v.reasons[0])
                self.assertIn(want[name], pp.burst_block_problems(doc))
                self.assertEqual([], pp.burst_block_problems(doc, control=True)
                                 if name in ("nothing-drawn", "no-blast", "context") else [])
        # A plain joint break is meant to draw nothing on stock's side; a decouple puff draws.
        doc, _ = _burst_case("fueltank--default--joint-break--air--00000b0b", family="decouple",
                             state="joint-break", real={"flame": BLANK_SPEC, "smoke": BLANK_SPEC},
                             schedule=([], []))
        self.assertEqual(8, doc["burst"]["bins"])
        self.assertEqual([], pp.burst_contradictions(doc))
        self.assertEqual("pass", pp.judge_case(doc).verdict)
        doc, _ = _burst_case("fueltank--default--decouple--air--00000b0c", family="decouple", state="decouple",
                             real={"flame": BLANK_SPEC, "smoke": BLANK_SPEC}, schedule=([], []))
        self.assertEqual("error", pp.judge_case(doc).verdict)
        # A setup fault is error with no contradiction on top.
        doc, _ = _burst_case(status=pp.SETUP_BURST_NOT_TRIGGERED, real={"flame": BLANK_SPEC})
        v = pp.judge_case(doc)
        self.assertEqual(("error", "setup:burst-not-triggered"), (v.verdict, v.reasons[0]))
        self.assertEqual([], pp.burst_block_problems(doc))

    def test_a_lost_entry_is_an_error(self):
        doc, _ = _burst_case()
        del doc["burst"]["views"][3]
        v = pp.judge_case(doc)
        self.assertEqual("error", v.verdict)
        self.assertEqual("burst-no-entries:1 lost, first event:burst-top:smoke", v.reasons[0])
        self.assertIn("burst.views lacks 1 entr(ies): burst-top:smoke", pp.burst_block_problems(doc))

    def test_the_block_shape_is_checked(self):
        doc, _ = _burst_case()
        self.assertEqual([], pp.burst_block_problems(doc))
        cases = {
            "window": (lambda b: b.update(windowS=2.0), "burst windowS=2.0"),
            "samples": (lambda b: b["samples"]["real"].pop(), "burst.samples.real="),
            "atlas": (lambda b: b["atlas"].update(views=["burst-side"]), "burst.atlas rows="),
            "trigger": (lambda b: b["trigger"].update(realTagged=-1), "burst.trigger="),
            "blast": (lambda b: b["schedule"]["ghost"][0].pop("index"), "burst.schedule.ghost[0]: missing key(s) index"),
            "scheduleCompare": (lambda b: b["scheduleCompare"].update(countDiffers=True),
                                "burst.scheduleCompare.countDiffers:True!=False"),
            "compare": (lambda b: b["views"][2]["compare"].update(peakAreaRatio=0.5),
                        "burst:burst-top:flame.compare.peakAreaRatio"),
            "summary": (lambda b: b["views"][0]["real"].update(peakBin=9), "burst:burst-side:flame.real.peakBin"),
            "half": (lambda b: b["views"][0]["splitHalf"]["odd"]["ghost"].update(onsetBin=0),
                     "burst:burst-side:flame.splitHalf.odd.ghost.onsetBin"),
            "bin": (lambda b: b["views"][0]["ghost"]["bins"][4].update(saturatedPx=10 ** 6),
                    "burst:burst-side:flame.ghost.bins[4]: corePx="),
            "twice": (lambda b: b["views"].append(fx.clone(b["views"][0])), "burst.views repeats burst-side:flame"),
            "structure": (lambda b: b["structure"].update(fxDiffers="x"), "burst.structure.fxDiffers=x"),
            "keys": (lambda b: b.pop("lengthM"), "burst: missing key(s) lengthM"),
        }
        for name, (change, text) in cases.items():
            with self.subTest(change=name):
                bad = fx.clone(doc)
                change(bad["burst"])
                problems = pp.burst_block_problems(bad)
                self.assertTrue(any(text in p for p in problems), problems)


class BurstControlJudgeTests(unittest.TestCase):
    """judge_burst_control transcribes PartParityFxRules.JudgeBurstControl: every control is met
    by the ghost built for it and refuses every other control's ghost, worded as the C# words it."""

    def test_every_control_is_met_by_its_own_ghost(self):
        for cid in pp.CONTROL_IDS_BURST:
            with self.subTest(control=cid):
                doc, _ = _burst_control(cid)
                self.assertEqual([], pp.burst_block_problems(doc, control=True))
                self.assertEqual((pp.CONTROLS_OK, ""), pp.judge_burst_control(cid, doc))

    def test_every_control_refuses_every_other_controls_ghost(self):
        docs = {cid: _burst_control(cid)[0] for cid in pp.CONTROL_IDS_BURST}
        for cid in pp.CONTROL_IDS_BURST:
            for other, doc in docs.items():
                if other != cid:
                    with self.subTest(control=cid, ghost=other):
                        self.assertEqual(pp.CONTROLS_BAD, pp.judge_burst_control(cid, doc)[0])

    def test_the_details_are_the_c_sharp_wording(self):
        intact = _burst_case("x")[0]
        late_hue = _burst_case("x", ghost={"flame": _bspec("flame", late=2, rgb=HUE)})[0]
        want = {
            ("ctl-burst-empty", "intact"): "a bin is covered",
            ("ctl-burst-real-vs-real", "late-hue"): "fails onset,colour",
            ("ctl-burst-off", "intact"): "presence passes",
            ("ctl-burst-late", "intact"): "onset passes",
            ("ctl-burst-late", "late-hue"): "colour fails",
            ("ctl-burst-power", "intact"): "the schedule index matches",
            ("ctl-burst-shift", "intact"): "centroid-offset passes",
            ("ctl-burst-hue", "intact"): "colour passes",
            ("ctl-burst-hue", "late-hue"): "fails onset,colour",
        }
        docs = {"intact": intact, "late-hue": late_hue}
        for (cid, ghost), detail in want.items():
            with self.subTest(control=cid, ghost=ghost):
                self.assertEqual((pp.CONTROLS_BAD, detail), pp.judge_burst_control(cid, docs[ghost]))
        off = _burst_case("x", ghost={"flame": BLANK_SPEC, "smoke": BLANK_SPEC})[0]
        self.assertEqual((pp.CONTROLS_BAD, "the schedule reads 1 against 1"),
                         pp.judge_burst_control("ctl-burst-off", off))
        power = _burst_case("x", schedule=([_blast()], [_blast(2, 1.0)]))[0]
        self.assertEqual((pp.CONTROLS_BAD, "peak area and radius pass"),
                         pp.judge_burst_control("ctl-burst-power", power))
        empty = _burst_control("ctl-burst-empty")[0]
        self.assertEqual((pp.CONTROLS_BAD, "no real core"), pp.judge_burst_control("ctl-burst-late", empty))
        fault = _burst_case("x", status=pp.SETUP_BURST_NOT_TRIGGERED)[0]
        self.assertEqual((pp.CONTROLS_BAD, "setup burst-not-triggered"),
                         pp.judge_burst_control("ctl-burst-late", fault))
        self.assertEqual((pp.CONTROLS_BAD, "no burst block"),
                         pp.judge_burst_control("ctl-burst-late", _dust_case("x")[0]))
        self.assertEqual((pp.CONTROLS_BAD, "not a burst control: ctl-empty"),
                         pp.judge_burst_control("ctl-empty", intact))

    def test_the_detail_literals_are_the_c_sharp_ones(self):
        import inspect
        with open(os.path.join(CS_DIR, "PartParityFxRules.Burst.cs"), encoding="utf-8-sig") as fh:
            text = _strip_cs_comments(fh.read())
        burst = inspect.getsource(pp.judge_burst_control) + inspect.getsource(pp._require_measures)
        dust = inspect.getsource(pp.judge_dust_control)
        pairs = [(burst, lit) for lit in (
            "a bin is covered", "fails ", "presence passes", "the schedule reads ", " against ",
            "the schedule index matches", "peak area and radius pass", "colour passes",
            "not a burst control: ", "setup ", " passes", " fails")] + [(dust, lit) for lit in (
                "dust presence passes", "the flame layer fails ", "stock drew dust past its reach",
                "the ghost draws dust past stock's reach (G.8 item 3)",
                "the ghost draws dust past stock's reach", "not a dust control: ")]
        for source, literal in pairs:
            with self.subTest(literal=literal):
                self.assertIn('"%s' % literal if not literal.startswith(" ") else literal, text)
                self.assertIn(literal.strip() if literal.strip() else literal, source)
        # The order each judge reads its requirements in (must-fail, then must-pass).
        self.assertIn("new[] { MeasureOnset }, new[] { MeasurePeakArea, MeasureColour }", text)
        self.assertIn("new[] { MeasureCentroidOffset }, new[] { MeasurePeakArea, MeasureColour }", text)
        self.assertIn('_require_measures(f, ("onset",), ("peak-area", "colour"))', burst)
        self.assertIn('_require_measures(f, ("centroid-offset",), ("peak-area", "colour"))', burst)
        self.assertIn("e.RealBlasts == 1 && e.GhostBlasts == 0", text)
        self.assertIn('ev["realBlasts"] == 1 and ev["ghostBlasts"] == 0', burst)


class DustJudgeTests(unittest.TestCase):
    """judge_dust: E.4's measures over the dust layer in the dust words, stock's raycast record,
    the flame layer left to P8, the axis view and the contradictions."""

    def test_an_intact_dust_case_passes_and_recomputes(self):
        doc, tiles = _dust_case()
        self.assertEqual([], pp.dust_block_problems(doc))
        self.assertEqual([], pp.recompute_dust_case(doc, _dust_atlas(doc, tiles)))
        v = pp.judge_case(doc)
        self.assertEqual(("pass", ()), (v.verdict, v.reasons))
        self.assertEqual("dust", v.burst.kind)
        self.assertEqual({"surface": "terrain", "hits": 4, "misses": 0, "scaledFx": 0.64},
                         v.to_dict()["dust"]["raycast"])

    def test_the_top_view_is_the_axis_view(self):
        # dust-top is measured as P8 measures fx-bottom: the cross-section, no exhaust axis.
        doc, _ = _dust_case()
        top = next(e for e in doc["dust"]["views"] if e["view"] == "dust-top" and e["layer"] == "dust")
        side = next(e for e in doc["dust"]["views"] if e["view"] == "dust-side" and e["layer"] == "dust")
        self.assertIsNotNone(top["compare"]["crossSectionOffset"])
        self.assertIsNone(side["compare"]["crossSectionOffset"])
        self.assertIn(pp.DUST_AXIS_VIEW, pp.FX_AXIS_VIEWS)

    def test_a_ghost_without_dust_reads_dust_missing(self):
        doc, _ = _dust_case(ghost={"dust": FX_DARK})
        v = pp.judge_case(doc)
        self.assertEqual("fail", v.verdict)
        self.assertEqual(tuple("event:%s:dust:dust-missing" % w for w in pp.DUST_VIEWS), v.reasons)
        self.assertEqual(["dust:presence"] * 3, [r.group for r in pp.p9_fail_reasons(v)])

    def test_dust_where_stock_draws_none_reads_dust_extra_with_the_surface(self):
        doc, _ = _dust_case(real={"dust": FX_DARK}, ghost={"dust": DUST_REAL["dust"]})
        v = pp.judge_case(doc)
        self.assertEqual("fail", v.verdict)
        self.assertEqual(tuple("event:%s:dust:dust-extra:terrain" % w for w in pp.DUST_VIEWS), v.reasons)
        # On the pad stock draws none, so dust on both sides still fails the ghost, once.
        doc, _ = _dust_case(raycast=_dust_raycast(4, "launchpad"))
        v = pp.judge_case(doc)
        self.assertEqual(("fail", ("dust-extra:launchpad",)), (v.verdict, v.reasons))
        self.assertEqual(["dust:raycast"], [r.group for r in pp.p9_fail_reasons(v)])
        doc, _ = _dust_case(real={"dust": FX_DARK}, ghost={"dust": DUST_REAL["dust"]},
                            raycast=_dust_raycast(4, "launchpad"))
        v = pp.judge_case(doc)
        self.assertEqual(tuple("event:%s:dust:dust-extra:launchpad" % w for w in pp.DUST_VIEWS), v.reasons)

    def test_the_flame_layer_is_not_judged_here(self):
        doc, _ = _dust_case(ghost={"flame": FX_DARK})
        v = pp.judge_case(doc)
        self.assertEqual(("pass", ()), (v.verdict, v.reasons))
        self.assertEqual({"dust"}, {e.layer for e in v.burst.entries})

    def test_a_broken_dust_plume_fails_its_measure(self):
        doc, _ = _dust_case(ghost={"dust": (_plume(y0=14, width=20, rgb=GREEN), _disc(14, rgb=GREEN))})
        v = pp.judge_case(doc)
        self.assertEqual("fail", v.verdict)
        self.assertTrue(all(":colour=" in r or ":dust:colour" in r for r in v.reasons), v.reasons)
        self.assertEqual(3, len([e for e in doc["dust"]["views"] if e["layer"] == "dust"
                                 and pp.dust_failing(e) == ["colour"]]))

    def test_the_raycast_record_is_checked(self):
        doc, _ = _dust_case()
        cases = {
            "surface": (lambda r: r.update(surface="none"), "dust.raycast hits=4 surface=none"),
            "count": (lambda r: r["samples"].pop(), "dust.raycast hits=4 misses=0 over 3 sample(s)"),
            "word": (lambda r: r.update(surface="lava"), "dust.raycast.surface=lava"),
            "keys": (lambda r: r.pop("normal"), "dust.raycast: missing key(s) normal"),
        }
        for name, (change, text) in cases.items():
            with self.subTest(change=name):
                bad = fx.clone(doc)
                change(bad["dust"]["raycast"])
                problems = pp.dust_block_problems(bad)
                self.assertTrue(any(text in p for p in problems), problems)
        bad = fx.clone(doc)
        bad["dust"]["atlas"]["cols"] = list(pp.FX_VIEWS)
        self.assertTrue(any("dust.atlas rows=" in p for p in pp.dust_block_problems(bad)))

    def test_what_a_dust_case_says_against_itself_is_an_error(self):
        doc, _ = _dust_case(raycast=_dust_raycast(0, "none"))
        v = pp.judge_case(doc)
        self.assertEqual("error", v.verdict)
        self.assertEqual("stock's raycast hits=0 on an ok dust-low case (the writer records dust-no-stock-hit)",
                         v.reasons[0])
        doc, _ = _dust_case()
        doc["context"] = "air"
        self.assertEqual("dust case context=air (the dust context is ground)", pp.judge_case(doc).reasons[0])
        doc, _ = _dust_case(state="explode")
        self.assertEqual("dust.family=dust on a explode case", pp.judge_case(doc).reasons[0])
        doc, _ = _dust_case(status=pp.SETUP_DUST_NO_STOCK_HIT, raycast=_dust_raycast(0, "none"))
        v = pp.judge_case(doc)
        self.assertEqual(("error", "setup:dust-no-stock-hit"), (v.verdict, v.reasons[0]))
        doc, _ = _dust_case()
        doc["dust"]["views"].pop()
        self.assertEqual("dust-no-entries:1 lost, first event:dust-far:flame", pp.judge_case(doc).reasons[0])

    def test_the_dust_controls(self):
        for cid in pp.CONTROL_IDS_DUST:
            with self.subTest(control=cid):
                doc, _ = _dust_control(cid)
                self.assertEqual([], pp.dust_block_problems(doc, control=True))
                self.assertEqual((pp.CONTROLS_OK, ""), pp.judge_dust_control(cid, doc))
        intact, off = _dust_case("x")[0], _dust_control("ctl-dust-off")[0]
        self.assertEqual((pp.CONTROLS_BAD, "fails presence"), pp.judge_dust_control("ctl-dust-real-vs-real", off))
        self.assertEqual((pp.CONTROLS_BAD, "dust presence passes"), pp.judge_dust_control("ctl-dust-off", intact))
        flame_too = _dust_case("x", ghost={"dust": FX_DARK, "flame": FX_DARK})[0]
        self.assertEqual((pp.CONTROLS_BAD, "the flame layer fails presence"),
                         pp.judge_dust_control("ctl-dust-off", flame_too))
        self.assertEqual((pp.CONTROLS_BAD, "stock drew dust past its reach"),
                         pp.judge_dust_control("ctl-dust-above-reach", intact))
        above = _dust_case("x", real={"dust": FX_DARK}, ghost={"dust": DUST_REAL["dust"]},
                           raycast=_dust_raycast(0, "none"))[0]
        above["setup"]["status"] = pp.SETUP_DUST_NO_STOCK_HIT
        # Since fix Y3 the ghost's dust past stock's reach is judged, no longer n/a.
        self.assertTrue(pp.DUST_ABOVE_REACH_GHOST_JUDGED)
        self.assertEqual((pp.CONTROLS_BAD, "the ghost draws dust past stock's reach"),
                         pp.judge_dust_control("ctl-dust-above-reach", above))
        self.assertEqual((pp.CONTROLS_BAD, "setup dust-no-stock-hit"),
                         pp.judge_dust_control("ctl-dust-off", above))
        above["setup"]["status"] = pp.SETUP_OK
        self.assertEqual((pp.CONTROLS_BAD, "no real dust core"),
                         pp.judge_dust_control("ctl-dust-real-vs-real", above))
        self.assertEqual((pp.CONTROLS_BAD, "not a dust control: ctl-burst-off"),
                         pp.judge_dust_control("ctl-burst-off", intact))


class P9SweepTests(unittest.TestCase):
    """evaluate_sweep over synthetic burst and dust sweeps: the clean run, the instrument
    check over the burst and the dust atlas, completeness, the controls re-judged, the
    known-difference n/a and the press gate."""

    def setUp(self):
        self.root = tempfile.mkdtemp(prefix="pp-p9-")

    def tearDown(self):
        shutil.rmtree(self.root, ignore_errors=True)

    def _dir(self, name):
        return os.path.join(self.root, name)

    def test_a_clean_burst_sweep_reports(self):
        d = self._dir("b")
        _build_p9_sweep(d, _burst_cases() + [_burst_case("fueltank9--default--explode--air--0000c0d9",
                                                         ghost=BROKEN_BURSTS["late"][0])], BURST_SETTINGS)
        res = _judge_p9_dir(d)
        self.assertEqual((pp.STATUS_REPORT, []), (res.status, res.problems))
        self.assertEqual({"cases": 4, "pass": 3, "warn": 0, "fail": 1, "error": 0}, res.counts)
        self.assertEqual(len(pp.CONTROL_IDS_BURST) + 1, len(res.recompute_ids))
        self.assertTrue(all(i.endswith(pp.BURST_RECOMPUTE_ID_SUFFIX) for i in res.recompute_ids))
        doc = pp.verdicts_document(res, RUN_ID)
        self.assertEqual({"burst": 4, "dust": 0}, doc["burst"]["kinds"])
        self.assertEqual(1, doc["burst"]["families"]["explode"]["fail"])
        self.assertIn(" burst=4 dust=0", pp.format_summary(pp.combine([res], False)))
        armed = _judge_p9_dir(d, gating=True)
        self.assertEqual(pp.STATUS_FAIL, armed.status)

    def test_a_clean_dust_sweep_reports(self):
        d = self._dir("d")
        _build_p9_sweep(d, _dust_cases(), DUST_SETTINGS)
        res = _judge_p9_dir(d)
        self.assertEqual((pp.STATUS_REPORT, []), (res.status, res.problems))
        self.assertTrue(all(i.endswith(pp.DUST_RECOMPUTE_ID_SUFFIX) for i in res.recompute_ids))
        self.assertEqual({"burst": 0, "dust": 3}, pp.verdicts_document(res, RUN_ID)["burst"]["kinds"])

    def _flip(self, d, name, x, y):
        path = os.path.join(d, name)
        w, h, bpp, px = gui_mirror.read_png(path)
        px = bytearray(px)
        i = (y * w + x) * 4
        px[i:i + 4] = b"\0\0\0\0" if px[i + 3] else bytes(ORANGE) + b"\xff"
        with open(path, "wb") as fh:
            fh.write(gui_mirror.write_png(w, h, bpp, bytes(px)))

    def test_a_mutated_burst_atlas_is_invalid_instrument(self):
        d = self._dir("b")
        _build_p9_sweep(d, _burst_cases(), BURST_SETTINGS)
        # The real flame of burst-side, bin 4, its centre pixel.
        self._flip(d, "ctl-burst-real-vs-real" + pp.BURST_ATLAS_SUFFIX, 4 * BTILE + 16, 16)
        res = _judge_p9_dir(d)
        self.assertEqual((pp.STATUS_INVALID, pp.INVALID_INSTRUMENT_SUBKIND), (res.status, res.invalid_subkind))
        self.assertTrue(any("ctl-burst-real-vs-real burst-side:flame.real.bins[4].corePx" in p
                            for p in res.problems), res.problems)

    def test_a_mutated_dust_atlas_is_invalid_instrument(self):
        d = self._dir("d")
        _build_p9_sweep(d, _dust_cases(), DUST_SETTINGS)
        # The real dust of dust-top (the disc), its centre pixel.
        self._flip(d, "ctl-dust-real-vs-real" + pp.DUST_ATLAS_SUFFIX, FTILE + 24, 24)
        res = _judge_p9_dir(d)
        self.assertEqual((pp.STATUS_INVALID, pp.INVALID_INSTRUMENT_SUBKIND), (res.status, res.invalid_subkind))
        self.assertTrue(any(p.startswith("recompute:") and "ctl-dust-real-vs-real event:dust-top:dust:real."
                            in p for p in res.problems), res.problems)

    def test_a_tampered_part_case_is_invalid_instrument_sampled_or_not(self):
        d = self._dir("b")
        cases = _burst_cases(6)
        cases[5][0]["burst"]["views"][4]["compare"]["radiusRatio"] = 9.0
        _build_p9_sweep(d, cases, BURST_SETTINGS)
        res = _judge_p9_dir(d)
        self.assertEqual((pp.STATUS_INVALID, pp.INVALID_INSTRUMENT_SUBKIND), (res.status, res.invalid_subkind))
        self.assertTrue(any("burst:burst-far:flame.compare.radiusRatio" in p for p in res.problems), res.problems)
        # No reader: the block shapes are still checked, and the missing recompute is named.
        res = _judge_p9_dir(d, read_png=None)
        self.assertEqual(pp.STATUS_INVALID, res.status)

    def test_a_missing_atlas_is_incomplete(self):
        d = self._dir("b")
        _build_p9_sweep(d, _burst_cases(), BURST_SETTINGS)
        os.remove(os.path.join(d, "fueltank1--default--explode--air--0000c0d1" + pp.BURST_ATLAS_SUFFIX))
        res = _judge_p9_dir(d)
        self.assertEqual((pp.STATUS_INVALID, pp.INVALID_INCOMPLETE_SUBKIND), (res.status, res.invalid_subkind))
        self.assertTrue(any("p9-atlas-missing:fueltank1" in p for p in res.problems), res.problems)

    def test_a_control_recorded_ok_is_rejudged(self):
        d = self._dir("b")
        _build_p9_sweep(d, _burst_cases(), BURST_SETTINGS,
                        controls={"ctl-burst-late": _burst_case("ctl-burst-late")})
        res = _judge_p9_dir(d)
        self.assertEqual((pp.STATUS_INVALID, pp.INVALID_CONTROLS_SUBKIND), (res.status, res.invalid_subkind))
        self.assertIn("controls: ctl-burst-late:recorded-ok-judged-bad(onset passes)", res.problems)

    def test_the_above_reach_control_is_judged_since_y3(self):
        above = _dust_case("ctl-dust-above-reach", real={"dust": FX_DARK},
                           ghost={"dust": DUST_REAL["dust"]}, raycast=_dust_raycast(0, "none"))
        self.assertEqual((), pp.KNOWN_DIFFERENCE_CONTROL_IDS)
        # n/a recorded where the ghost drew dust past stock's reach: no longer a known difference.
        d = self._dir("na")
        _build_p9_sweep(d, _dust_cases(), DUST_SETTINGS, controls={"ctl-dust-above-reach": above},
                        outcomes={"ctl-dust-above-reach": "n/a"})
        _write_p9_case(d, *above)
        res = _judge_p9_dir(d)
        self.assertEqual(pp.STATUS_INVALID, res.status)
        self.assertIn("controls: ctl-dust-above-reach:n/a", res.problems)
        # ok recorded while the evidence reads the ghost's dust past the reach.
        d = self._dir("ok-bad")
        _build_p9_sweep(d, _dust_cases(), DUST_SETTINGS, controls={"ctl-dust-above-reach": above})
        res = _judge_p9_dir(d)
        self.assertTrue(any("ctl-dust-above-reach:recorded-ok-judged-bad" in p for p in res.problems), res.problems)
        # ok recorded, the ghost drew nothing past the reach: met.
        d = self._dir("ok-ok")
        _build_p9_sweep(d, _dust_cases(), DUST_SETTINGS)
        _write_p9_case(d, *_dust_control("ctl-dust-above-reach"))
        res = _judge_p9_dir(d)
        self.assertFalse(any("ctl-dust-above-reach" in p for p in res.problems), res.problems)
        # Any other control recorded n/a is not met.
        d = self._dir("other")
        _build_p9_sweep(d, _dust_cases(), DUST_SETTINGS, outcomes={"ctl-dust-off": "n/a"})
        self.assertIn("controls: ctl-dust-off:n/a", _judge_p9_dir(d).problems)

    def test_dead_presses_red_the_press_gate(self):
        d = self._dir("b")
        cases = _burst_cases(3)
        for doc, _ in cases[:2]:
            doc["setup"]["status"] = pp.SETUP_BURST_NOT_TRIGGERED
        _build_p9_sweep(d, cases, BURST_SETTINGS)
        res = _judge_p9_dir(d)
        self.assertEqual((pp.STATUS_INVALID, pp.INVALID_STATE_PRESS_SUBKIND), (res.status, res.invalid_subkind))
        self.assertTrue(any("family=explode 2/3" in p for p in res.problems), res.problems)
        d = self._dir("d")
        cases = _dust_cases(3)
        cases[0][0]["setup"]["status"] = pp.SETUP_DUST_NO_STOCK_HIT
        _build_p9_sweep(d, cases, DUST_SETTINGS)
        res = _judge_p9_dir(d)
        self.assertNotEqual(pp.INVALID_STATE_PRESS_SUBKIND, res.invalid_subkind)

    def test_a_block_outside_its_run_is_an_instrument_problem(self):
        d = self._dir("b")
        cases = _burst_cases(2) + [_dust_case("engine9--default--dust-low--ground--0000d059")]
        _build_p9_sweep(d, cases, BURST_SETTINGS)
        res = _judge_p9_dir(d)
        self.assertEqual(pp.STATUS_INVALID, res.status)
        self.assertTrue(any("engine9--default--dust-low--ground--0000d059 carries a dust block" in p
                            for p in res.problems), res.problems)


if __name__ == "__main__":
    unittest.main()
