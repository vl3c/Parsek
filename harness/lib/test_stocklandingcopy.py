"""Cells for `stocklandingcopy` / `tools/build_stock_landing_copy.py` (W1 plan step F1).

The "local save" is synthetic: the committed `mun-landing-recorded-v4` save (one Kerbal X
tree in layout-1 sidecars, committed and in-flight copies of it, three vessels, a ledger)
with the `fw24-switch-link-105` tree (layout-2 sidecars) and its MISSION row spliced into
its ParsekScenario, so a foreign tree, foreign sidecars and foreign vessels are present
and must not reach the copy. `duna-one-recorded` (a harvested free-play save) supplies
the flag-event strings.

Stdlib only; ASCII only.
"""

from __future__ import annotations

import os
import re
import shutil
import subprocess
import sys
import contextlib
import functools
import io
import tempfile
import unittest
import zlib
from unittest import mock

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS = os.path.dirname(HERE)
REPO = os.path.dirname(HARNESS)
TOOLS = os.path.join(HARNESS, "tools")
SAVES = os.path.join(HARNESS, "fixtures", "saves")
for _p in (HERE, TOOLS):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import saveparse  # noqa: E402
import stocklandingcopy as slc  # noqa: E402
import build_stock_landing_copy as tool  # noqa: E402

MUN = "mun-landing-recorded-v4"
MUN_TREE = "397664441cc14229b3f324f41fe060fc"
FW = "fw24-switch-link-105"
FW_TREE = "8770c3dd980446fb9a8774a1ecde58cd"
DUNA = "duna-one-recorded"
TEMPLATE = "fresh-sandbox"


def setUpModule():
    """Split each distinct mirror into lines once: every build re-reads the same mirrors,
    `_mirror_lines` is pure and both its callers only iterate the list."""
    patcher = mock.patch.object(slc, "_mirror_lines",
                                functools.lru_cache(maxsize=256)(slc._mirror_lines))
    patcher.start()
    unittest.addModuleCleanup(patcher.stop)


def _quiet(fn, *args):
    with contextlib.redirect_stdout(io.StringIO()):
        return fn(*args)


def _read(path):
    with open(path, "rb") as fh:
        return fh.read()


def _recordings(name):
    root = os.path.join(SAVES, name, "Parsek", "Recordings")
    out = {}
    for dirpath, _d, files in os.walk(root):
        for f in files:
            if (f.endswith(".txt") and not f.endswith(".prec.txt")) or f.endswith(".pann"):
                continue
            full = os.path.join(dirpath, f)
            out[os.path.relpath(full, root).replace(os.sep, "/")] = _read(full)
    return out


def _span(lines, start):
    depth = 0
    for i in range(start, len(lines)):
        s = lines[i].strip()
        if s == "{":
            depth += 1
        elif s == "}":
            depth -= 1
            if depth == 0:
                return i
    raise AssertionError("unclosed")


def _node_block(text, name, key, value):
    """The lines of the first `name` node (depth 2, under ParsekScenario) whose `key`
    is `value`."""
    lines = text.split("\n")
    for i, line in enumerate(lines):
        if line == "\t\t" + name:
            end = _span(lines, i)
            body = lines[i:end + 1]
            if "\t\t\t%s = %s" % (key, value) in body:
                return body
    raise AssertionError("no %s %s=%s" % (name, key, value))


def synthetic_source():
    """(sfs text, sidecars) of the synthetic local save; the sidecar map is the caller's."""
    sfs, side = _synthetic_source()
    return sfs, dict(side)


@functools.lru_cache(maxsize=1)
def _synthetic_source():
    mun = _read(os.path.join(SAVES, MUN, "persistent.sfs")).decode("utf-8")
    fw = _read(os.path.join(SAVES, FW, "persistent.sfs")).decode("utf-8")
    graft = (_node_block(fw, "RECORDING_TREE", "id", FW_TREE)
             + _node_block(fw, "MISSION", "treeId", FW_TREE))
    for block in graft:
        assert "\r" not in block
    lines = mun.split("\n")
    at = lines.index("\t\tname = ParsekScenario") + 1
    lines[at:at] = graft
    side = _recordings(MUN)
    side.update(_recordings(FW))
    _add_versioned_mirrors(side)
    return "\n".join(lines), side


def _add_versioned_mirrors(side):
    """The committed mun fixture keeps a retained `_versions/<id>.<hash>.prec` that its
    committed tree names, but only the head `.prec.txt` mirror. A real save keeps the
    mirror the named bytes had; the synthetic source stands one in: the head mirror
    with that version's `sidecarEpoch` (read from the version's own header)."""
    for name in sorted(side):
        m = re.match(r"_versions/([0-9a-f]{32})\.([0-9a-f]{16})\.prec$", name)
        head_mirror = m and side.get(m.group(1) + ".prec.txt")
        if not head_mirror:
            continue
        epoch = re.search(rb"sidecarEpoch = (\d+)", head_mirror)
        version_epoch = _prec_epoch(side[name])
        text = head_mirror
        if epoch and version_epoch is not None:
            text = (head_mirror[:epoch.start(1)] + str(version_epoch).encode()
                    + head_mirror[epoch.end(1):])
        side[name + ".txt"] = text


def _prec_epoch(data):
    """The sidecarEpoch a PSK0 `.prec` header carries, or None (header: magic, int32
    layout, int32 schema generation, int32 epoch, in both layouts)."""
    import struct
    if len(data) < 16 or data[:4] != b"PSK0":
        return None
    return struct.unpack_from("<i", data, 12)[0]


def _template():
    d = os.path.join(SAVES, TEMPLATE)
    return (_read(os.path.join(d, "persistent.sfs")).decode("utf-8"),
            _read(os.path.join(d, "persistent.loadmeta")).decode("utf-8"),
            tool.template_extra(d))


STOCK_PARTS = tool.stock_parts(None)


def build(sfs, side, **kw):
    t_sfs, t_meta, t_extra = _template()
    tree_id = kw.pop("tree_id", MUN_TREE)
    mission = kw.pop("mission_name", None)
    opts = slc.CopyOptions(stock_parts=STOCK_PARTS, target_name="test-copy", **kw)
    return slc.build_copy(sfs, side.get, t_sfs, t_meta, t_extra, opts,
                          tree_id=None if mission else tree_id, mission_name=mission)


def _snapshot_text(data):
    return slc.decode_snapshot(data, "x")[1]


def _committed_hash_line(sfs, rid, key):
    """(lines, index) of `key` in recording `rid` of the COMMITTED mun tree. The mun
    fixture also carries an in-flight copy of the tree with the same recording ids,
    whose hashes can name another file, so a rewrite must follow the committed one."""
    lines = sfs.split("\n")
    for i, line in enumerate(lines):
        if line != "\t\tRECORDING_TREE":
            continue
        end = _span(lines, i)
        body = lines[i:end + 1]
        if "\t\t\tid = " + MUN_TREE not in body or "\t\t\tisActive = True" in body:
            continue
        for j in range(i, end):
            if lines[j].strip() == "recordingId = " + rid:
                rec_end = _span(lines, j - 2)
                for k in range(j, rec_end):
                    if lines[k].strip().startswith(key + " = "):
                        return lines, k
    raise AssertionError("no committed %s for %s" % (key, rid))


def _named_source(side, sfs, rid, key, suffix):
    """(lines, line index, file key) of the sidecar the committed tree names."""
    lines, k = _committed_hash_line(sfs, rid, key)
    named = lines[k].strip().split(" = ", 1)[1]
    head = rid + suffix
    if slc.sidecar_content_hash(side[head]) == named:
        return lines, k, head
    return lines, k, "_versions/%s.%s%s" % (rid, named, suffix)


def _repoint(side, lines, k, name, data):
    if name.startswith("_versions/"):
        rid, _old_hash, suffix = re.match(r"_versions/([^.]+)\.([0-9a-f]{16})(\S+)$",
                                          name).groups()
        del side[name]
        mirror = side.pop(name + ".txt", None) if suffix == ".prec" else None
        name = "_versions/%s.%s%s" % (rid, slc.sidecar_content_hash(data), suffix)
        if mirror is not None:
            side[name + ".txt"] = mirror
    side[name] = data
    lines[k] = lines[k].split(" = ", 1)[0] + " = " + slc.sidecar_content_hash(data)
    return "\n".join(lines)


def _rewrite_snapshot(side, sfs, rid, kind, old, new):
    """Replace a line in the snapshot sidecar the committed tree names and re-point
    its hash."""
    key = {"vessel": "vesselHash", "ghost": "ghostHash"}[kind]
    lines, k, name = _named_source(side, sfs, rid, key, "_%s.craft" % kind)
    header, text = slc.decode_snapshot(side[name], name)
    assert old in text, (old, name)
    return _repoint(side, lines, k, name, slc.encode_snapshot(header, text.replace(old, new)))


def _rewrite_prec(side, sfs, rid, old, new):
    """Replace one string of the trajectory the committed tree names and re-point
    its hash."""
    lines, k, name = _named_source(side, sfs, rid, "precHash", ".prec")
    prec = slc.decode_prec(side[name], name)
    assert old in prec.strings, (old, name)
    return _repoint(side, lines, k, name,
                    slc.encode_prec(prec, [new if s == old else s for s in prec.strings]))


class TreeExtractionTests(unittest.TestCase):
    def setUp(self):
        self.sfs, self.side = synthetic_source()

    def test_one_tree_its_mission_and_only_its_sidecars(self):
        res = build(self.sfs, self.side)
        text = res.files["persistent.sfs"].decode("utf-8")
        snap = saveparse.parse_parsek_scenario(text)
        self.assertTrue(snap.parsed, snap.error)
        self.assertEqual([MUN_TREE], [t.tree_id for t in snap.trees])
        mun_ids = set(re.findall(r"recordingId = (\S+)",
                                 "\n".join(_node_block(self.sfs, "RECORDING_TREE", "id",
                                                       MUN_TREE))))
        self.assertEqual(mun_ids, set(res.recording_ids))
        self.assertEqual(1, text.count("\t\tMISSION\n"))
        fw_ids = set(re.findall(r"recordingId = (\S+)",
                                "\n".join(_node_block(self.sfs, "RECORDING_TREE", "id",
                                                      FW_TREE))))
        for fid in fw_ids | {FW_TREE}:
            self.assertNotIn(fid, text)
            self.assertFalse(any(fid in f for f in res.files))
        for rel in res.files:
            if rel.startswith("Parsek/"):
                self.assertIn(rel.split("/")[-1].split(".")[0].split("_")[0], mun_ids)
        self.assertEqual([], slc.verify_copy(res.files, STOCK_PARTS))

    def test_no_vessel_ledger_or_crew_reservation_survives(self):
        res = build(self.sfs, self.side)
        text = res.files["persistent.sfs"].decode("utf-8")
        root = saveparse.parse_sfs(text).root
        game = root.first("GAME")
        self.assertEqual([], game.first("FLIGHTSTATE").nodes_named("VESSEL"))
        self.assertEqual("23292.373262805639", game.first("FLIGHTSTATE").value("UT"))
        for gone in ("GAME_STATE", "LEDGER", "KERBAL_SLOTS", "CREW_REPLACEMENTS",
                     "MILESTONE_STATE", "STOCK_POOL_REFERENCE", "isActive = True",
                     "saveStamp"):
            self.assertNotIn(gone, text)
        self.assertFalse(any(f.startswith("Parsek/GameState") for f in res.files))
        meta = res.files["persistent.loadmeta"].decode("utf-8")
        self.assertIn("UT = 23292.373262805639", meta)
        self.assertIn("vesselCount = 0", meta)
        # The template's roster is the copy's roster, verbatim.
        tmpl = _read(os.path.join(SAVES, TEMPLATE, "persistent.sfs")).decode("utf-8")
        self.assertEqual(tmpl[tmpl.index("\tROSTER"):], text[text.index("\tROSTER"):])

    def test_layout_two_tree_is_copied_and_checks(self):
        res = build(self.sfs, self.side, tree_id=FW_TREE)
        self.assertEqual(FW_TREE, res.tree_id)
        self.assertEqual([], slc.verify_copy(res.files, STOCK_PARTS))
        for rel, data in res.files.items():
            if rel.endswith(".prec"):
                self.assertEqual(2, slc.decode_prec(data, rel).layout)

    def test_an_ambiguous_mission_name_is_refused(self):
        with self.assertRaises(slc.CopyRefused) as cm:
            build(self.sfs, self.side, mission_name="Kerbal X")
        self.assertIn("2 MISSION rows", str(cm.exception))

    def test_an_in_flight_only_tree_is_not_selectable(self):
        # The second copy of the tree is the in-flight one (isActive = True).
        marker = "\t\t\tid = %s\n" % MUN_TREE
        first = self.sfs.index(marker)
        second = self.sfs.index(marker, first + 1)
        sfs = (self.sfs[:second] + "\t\t\tid = deadbeef\n"
               + self.sfs[second + len(marker):])
        self.assertIn("isActive = True", sfs[second:second + 2000])
        with self.assertRaises(slc.CopyRefused) as cm:
            build(sfs, self.side, tree_id="deadbeef")
        self.assertIn("committed RECORDING_TREE", str(cm.exception))

    def test_a_template_with_a_vessel_is_refused(self):
        t = os.path.join(SAVES, MUN)
        opts = slc.CopyOptions(stock_parts=STOCK_PARTS, target_name="x")
        with self.assertRaises(slc.CopyRefused) as cm:
            slc.build_copy(self.sfs, self.side.get,
                           _read(os.path.join(t, "persistent.sfs")).decode("utf-8"),
                           _read(os.path.join(t, "persistent.loadmeta")).decode("utf-8"),
                           {}, opts, tree_id=MUN_TREE)
        self.assertIn("vessel", str(cm.exception))

    def test_a_value_naming_another_trees_recording_is_refused(self):
        fw_block = "\n".join(_node_block(self.sfs, "RECORDING_TREE", "id", FW_TREE))
        fw_id = sorted(re.findall(r"recordingId = (\S+)", fw_block))[0]
        mun_id = sorted(re.findall(r"recordingId = ([0-9a-f]{32})", "\n".join(
            _node_block(self.sfs, "RECORDING_TREE", "id", MUN_TREE))))[0]
        lines, k = _committed_hash_line(self.sfs, mun_id, "precHash")
        indent = lines[k][:len(lines[k]) - len(lines[k].lstrip())]
        lines.insert(k + 1, indent + "parentRecordingId = " + fw_id)
        with self.assertRaises(slc.CopyRefused) as cm:
            build("\n".join(lines), self.side)
        self.assertIn("parentRecordingId = %s names a recording of another tree" % fw_id,
                      str(cm.exception))

    def test_rewind_saves_and_rewind_point_ids_are_cleared(self):
        mun_at = self.sfs.index("\t\t\tid = " + MUN_TREE)
        sfs = self.sfs[:mun_at] + self.sfs[mun_at:].replace(
            "\t\t\t\trewindSave = \n", "\t\t\t\trewindSave = parsek_rw_feedface\n", 1)
        bp = "\t\t\tBRANCH_POINT\n\t\t\t{\n"
        at = sfs.index(bp, mun_at) + len(bp)
        sfs = sfs[:at] + "\t\t\t\trewindPointId = rp_feedface\n" + sfs[at:]
        self.assertIn("parsek_rw_feedface", sfs)
        res = build(sfs, self.side)
        text = res.files["persistent.sfs"].decode("utf-8")
        self.assertNotIn("parsek_rw_", text)
        self.assertNotIn("rp_feedface", text)
        self.assertIn("\t\t\t\trewindPointId = \n", text)
        self.assertIn("cleared: 1 rewindSave value(s), 1 branch point rewindPointId value(s)",
                      res.report)

    def test_a_sidecar_whose_named_hash_matches_nothing_is_refused(self):
        mun = "\n".join(_node_block(self.sfs, "RECORDING_TREE", "id", MUN_TREE))
        named = set(re.findall(r"precHash = (\S+)", mun))
        name = sorted(k for k in self.side if k.endswith(".prec") and "/" not in k
                      and k[:-len(".prec")] in mun
                      and slc.sidecar_content_hash(self.side[k]) in named)[0]
        h = slc.sidecar_content_hash(self.side[name])
        self.side.pop("_versions/%s.%s.prec" % (name[:-len(".prec")], h), None)
        self.side[name] = self.side[name] + b"\x00"
        with self.assertRaises(slc.CopyRefused) as cm:
            build(self.sfs, self.side)
        self.assertIn("neither the head nor a _versions copy", str(cm.exception))


class PartMappingTests(unittest.TestCase):
    """A non-stock part name in a snapshot and in a part event, refused and then mapped."""

    def setUp(self):
        self.sfs, self.side = synthetic_source()
        rid = None
        for cand in sorted(set(re.findall(r"recordingId = ([0-9a-f]{32})", self.sfs))):
            try:
                _l, _k, vname = _named_source(self.side, self.sfs, cand, "vesselHash",
                                              "_vessel.craft")
                _l, _k, pname = _named_source(self.side, self.sfs, cand, "precHash", ".prec")
            except (AssertionError, KeyError):
                continue
            if (vname in self.side and pname in self.side
                    and "name = mk1-3pod" in _snapshot_text(self.side[vname])
                    and "mk1-3pod" in slc.decode_prec(self.side[pname], pname).strings):
                rid = cand
                break
        self.assertIsNotNone(rid, "no mun recording names mk1-3pod in both sidecars")
        self.rid = rid
        self.sfs = _rewrite_snapshot(self.side, self.sfs, rid, "vessel",
                                     "name = mk1-3pod", "name = restockplus-pod-x")
        self.sfs = _rewrite_prec(self.side, self.sfs, rid, "mk1-3pod", "restockplus-pod-x")

    def test_an_unmapped_non_stock_part_is_refused_by_name(self):
        with self.assertRaises(slc.CopyRefused) as cm:
            build(self.sfs, self.side)
        self.assertIn("non-stock part(s) with no --map-part entry: restockplus-pod-x",
                      str(cm.exception))

    def test_a_non_stock_part_in_a_snapshot_alone_is_refused(self):
        sfs, side = synthetic_source()
        sfs = _rewrite_snapshot(side, sfs, self.rid, "vessel",
                                "name = mk1-3pod", "name = restockplus-pod-x")
        with self.assertRaises(slc.CopyRefused) as cm:
            build(sfs, side)
        self.assertIn("non-stock part(s) with no --map-part entry: restockplus-pod-x",
                      str(cm.exception))

    def test_a_keep_string_cannot_wave_a_part_through(self):
        with self.assertRaises(slc.CopyRefused) as cm:
            build(self.sfs, self.side, keep_strings=frozenset(["restockplus-pod-x"]))
        self.assertIn("restockplus-pod-x", str(cm.exception))

    def test_a_mapped_part_leaves_no_trace_and_the_hashes_follow(self):
        res = build(self.sfs, self.side, part_map={"restockplus-pod-x": "mk1-3pod"})
        self.assertEqual([], slc.verify_copy(res.files, STOCK_PARTS))
        for rel, data in res.files.items():
            if rel.endswith(".prec"):
                self.assertNotIn("restockplus-pod-x", slc.decode_prec(data, rel).strings)
            elif rel.endswith(".craft"):
                self.assertNotIn("restockplus-pod-x", _snapshot_text(data))
        prec = slc.decode_prec(res.files["Parsek/Recordings/%s.prec" % self.rid], "p")
        self.assertIn("mk1-3pod", prec.strings)
        text = res.files["persistent.sfs"].decode("utf-8")
        self.assertIn("precHash = " + slc.sidecar_content_hash(
            res.files["Parsek/Recordings/%s.prec" % self.rid]), text)

    def test_a_map_target_must_be_stock(self):
        with self.assertRaises(slc.CopyRefused) as cm:
            build(self.sfs, self.side, part_map={"restockplus-pod-x": "other-mod-pod"})
        self.assertIn("is not a stock part", str(cm.exception))


class ModuleDropTests(unittest.TestCase):
    def test_non_stock_modules_go_and_stock_ones_stay(self):
        sfs, side = synthetic_source()
        res = build(sfs, side)
        before_stock = after_stock = before_other = 0
        for rel, data in res.files.items():
            if not rel.endswith(".craft"):
                continue
            src = side[rel.split("/")[-1]]
            for text, is_before in ((_snapshot_text(src), True), (_snapshot_text(data), False)):
                names = re.findall(r"\n\t+MODULE\n\t+\{\n\t+name = (\S+)", text)
                stock = sum(1 for n in names if n in slc.STOCK_PART_MODULES)
                other = len(names) - stock
                if is_before:
                    before_stock += stock
                    before_other += other
                else:
                    after_stock += stock
                    self.assertEqual(0, other, rel)
        self.assertGreater(before_other, 0, "the source carries no non-stock module")
        self.assertEqual(before_stock, after_stock)
        self.assertTrue(any("KOSNameTag" in line for line in res.report))

    def test_non_stock_vessel_modules_go(self):
        side = _recordings(DUNA)
        sfs = _read(os.path.join(SAVES, DUNA, "persistent.sfs")).decode("utf-8")
        res = build(sfs, side, tree_id="1ccdb19215034ac19f3a8e31697b05ed",
                    keep_strings=frozenset(["Duna One", "Got red stuff on my shoes... - "
                                            "Year 8, Day 304 - 2h, 17m"]))
        self.assertTrue(any("ModularFlightIntegrator" in r for r in res.report))
        for rel, data in res.files.items():
            if rel.endswith(".craft"):
                self.assertNotIn("ModularFlightIntegrator", _snapshot_text(data))
        self.assertEqual([], slc.verify_copy(res.files, STOCK_PARTS, frozenset(
            ["Duna One", "Got red stuff on my shoes... - Year 8, Day 304 - 2h, 17m"])))


class StringAndCrewTests(unittest.TestCase):
    def test_unclassified_prec_strings_are_refused_until_kept(self):
        side = _recordings(DUNA)
        sfs = _read(os.path.join(SAVES, DUNA, "persistent.sfs")).decode("utf-8")
        with self.assertRaises(slc.CopyRefused) as cm:
            build(sfs, side, mission_name="Duna One")
        msg = str(cm.exception)
        self.assertIn("'Duna One'", msg)
        self.assertIn("Got red stuff on my shoes", msg)
        self.assertNotIn("Valentina Kerman", msg)   # the roster supplies her

    def test_a_crew_map_rewrites_every_copy_of_the_name(self):
        sfs, side = synthetic_source()
        res = build(sfs, side, crew_map={"Jebediah Kerman": "Bill Kerman"})
        self.assertEqual([], slc.verify_copy(res.files, STOCK_PARTS))
        text = res.files["persistent.sfs"].decode("utf-8")
        scn = text[text.index("name = ParsekScenario"):text.index("\tFLIGHTSTATE")]
        self.assertNotIn("Jebediah Kerman", scn)
        crafts = [_snapshot_text(d) for r, d in res.files.items() if r.endswith(".craft")]
        self.assertFalse(any("Jebediah Kerman" in c for c in crafts))
        self.assertTrue(any("crew = Bill Kerman" in c for c in crafts))

    def test_a_crew_map_target_must_be_in_the_roster(self):
        sfs, side = synthetic_source()
        with self.assertRaises(slc.CopyRefused) as cm:
            build(sfs, side, crew_map={"Jebediah Kerman": "Someone Kerman"})
        self.assertIn("not in the template roster", str(cm.exception))

    def test_crew_the_roster_lacks_is_refused(self):
        sfs, side = synthetic_source()
        t_sfs, t_meta, t_extra = _template()
        t_sfs = t_sfs.replace("name = Jebediah Kerman", "name = Jebidiah Kerman")
        opts = slc.CopyOptions(stock_parts=STOCK_PARTS, target_name="x")
        with self.assertRaises(slc.CopyRefused) as cm:
            slc.build_copy(sfs, side.get, t_sfs, t_meta, t_extra, opts, tree_id=MUN_TREE)
        self.assertIn("crew the template roster does not carry", str(cm.exception))
        self.assertIn("Jebediah Kerman", str(cm.exception))

    def test_the_classifier(self):
        ids = {"0e4b065b576947f0925ddeb79f447bd7"}
        c = lambda s: slc.classify_prec_string(s, STOCK_PARTS, ids, {"Bob Kerman"},
                                               frozenset(["plaque"]))
        self.assertEqual("body", c("Eve"))
        self.assertEqual("part", c("mk1-3pod"))
        self.assertEqual("part-detail", c("part=launchClamp1 pid=12"))
        self.assertIsNone(c("part=modPart pid=12"))
        self.assertEqual("recording", c("0e4b065b576947f0925ddeb79f447bd7"))
        self.assertIsNone(c("1e4b065b576947f0925ddeb79f447bd7"))
        self.assertEqual("crew", c("Bob Kerman"))
        self.assertEqual("flag", c("Squad/Flags/default"))
        self.assertEqual("kept", c("plaque"))
        self.assertEqual("placeholder", c("unknown"))
        self.assertIsNone(c("Kopernicus Planet"))


class MirrorTests(unittest.TestCase):
    """The `.prec.txt` readable mirror travels with every `.prec`, mapped like it."""

    @classmethod
    def setUpClass(cls):
        # One unmodified build for the whole class; no test changes these three.
        cls.sfs, cls.side = synthetic_source()
        cls.res = build(cls.sfs, cls.side)

    def setUp(self):
        res = self.res
        # A recording whose committed `.prec` is the head file, so its mirror is the
        # head mirror (a `_versions/` one is covered by its own cell).
        self.rid = next(r for r in res.recording_ids
                        if _named_source(self.side, self.sfs, r, "precHash", ".prec")[2]
                        == r + ".prec")
        self.mirror = self.rid + ".prec.txt"

    def _with_mirror(self, data):
        side = dict(self.side)
        side[self.mirror] = data
        return side

    def test_every_prec_carries_its_mirror_byte_for_byte(self):
        res = self.res
        precs = [f for f in res.files if f.endswith(".prec")]
        self.assertTrue(precs)
        for f in precs:
            self.assertIn(f + ".txt", res.files, f)
        self.assertEqual(self.side[self.mirror],
                         res.files["Parsek/Recordings/" + self.mirror])
        self.assertEqual([], slc.verify_copy(res.files, STOCK_PARTS))

    def test_a_versions_prec_carries_the_versions_mirror(self):
        res = self.res
        versioned = sorted(k for k in self.side
                           if k.startswith("_versions/") and k.endswith(".prec.txt"))
        self.assertTrue(versioned, "the synthetic source names no _versions .prec")
        for k in versioned:
            rid = k.split("/", 1)[1].split(".", 1)[0]
            if rid in res.recording_ids and _named_source(
                    self.side, self.sfs, rid, "precHash", ".prec")[2] == k[:-len(".txt")]:
                self.assertEqual(self.side[k], res.files["Parsek/Recordings/%s.prec.txt" % rid])
                break
        else:
            self.fail("no committed recording names a _versions .prec")
        side = dict(self.side)
        for k in versioned:
            del side[k]
        with self.assertRaises(slc.CopyRefused) as cm:
            build(self.sfs, side)
        self.assertIn("is missing (the readable mirror of", str(cm.exception))

    def test_the_mapping_reaches_the_mirror_and_keeps_its_line_endings(self):
        crlf = self.side[self.mirror].replace(b"\r\n", b"\n").replace(b"\n", b"\r\n")
        part = re.search(rb"\tpart = (\S+)\r\n", crlf)
        self.assertIsNotNone(part, "the chosen mirror has no part event")
        stock = part.group(1).decode()
        modded = crlf.replace(b"part = " + part.group(1) + b"\r\n",
                              b"part = restock-test-part\r\n")
        with self.assertRaises(slc.CopyRefused) as cm:
            build(self.sfs, self._with_mirror(modded))
        self.assertIn("part = restock-test-part", str(cm.exception))
        res = build(self.sfs, self._with_mirror(modded),
                    part_map={"restock-test-part": stock})
        out = res.files["Parsek/Recordings/" + self.mirror]
        self.assertEqual(crlf, out)
        self.assertNotIn(b"restock-test-part", out)
        again = build(self.sfs, self._with_mirror(modded),
                      part_map={"restock-test-part": stock})
        self.assertEqual(res.files, again.files)

    def test_a_mirror_of_another_recording_is_refused(self):
        other = b"recordingId = " + b"0" * 32
        bad = re.sub(rb"recordingId = [0-9a-f]{32}", other, self.side[self.mirror], 1)
        with self.assertRaises(slc.CopyRefused) as cm:
            build(self.sfs, self._with_mirror(bad))
        self.assertIn("%s: recordingId" % self.mirror, str(cm.exception))

    def test_a_mirror_of_another_epoch_is_refused(self):
        bad = re.sub(rb"sidecarEpoch = \d+", b"sidecarEpoch = 999", self.side[self.mirror], 1)
        with self.assertRaises(slc.CopyRefused) as cm:
            build(self.sfs, self._with_mirror(bad))
        self.assertIn("sidecarEpoch 999", str(cm.exception))

    def test_a_missing_mirror_is_refused(self):
        side = dict(self.side)
        del side[self.mirror]
        with self.assertRaises(slc.CopyRefused) as cm:
            build(self.sfs, side)
        self.assertIn("%s is missing" % self.mirror, str(cm.exception))

    def test_check_reds_on_a_missing_or_foreign_mirror(self):
        res = self.res
        key = "Parsek/Recordings/" + self.mirror
        files = dict(res.files)
        del files[key]
        self.assertIn(key + " missing", slc.verify_copy(files, STOCK_PARTS))
        files[key] = re.sub(rb"recordingId = [0-9a-f]{32}", b"recordingId = " + b"0" * 32,
                            res.files[key], 1)
        self.assertTrue(any("recordingId" in p for p in slc.verify_copy(files, STOCK_PARTS)))
        files[key] = res.files[key] + b"part = restock-test-part\r\n"
        self.assertTrue(any("unclassified value" in p
                            for p in slc.verify_copy(files, STOCK_PARTS)))


class ByteStabilityTests(unittest.TestCase):
    def test_the_same_inputs_give_the_same_bytes(self):
        sfs, side = synthetic_source()
        a = build(sfs, side, crew_map={"Jebediah Kerman": "Bill Kerman"})
        b = build(sfs, dict(reversed(list(side.items()))),
                  crew_map={"Jebediah Kerman": "Bill Kerman"})
        self.assertEqual(list(a.files), sorted(a.files))
        self.assertEqual(a.files, b.files)

    def test_the_cli_writes_identical_trees_twice(self):
        sfs, side = synthetic_source()
        tmp = tempfile.mkdtemp(prefix="slc-")
        try:
            src = os.path.join(tmp, "src")
            rec = os.path.join(src, "Parsek", "Recordings")
            os.makedirs(rec)
            with open(os.path.join(src, "persistent.sfs"), "wb") as fh:
                fh.write(sfs.encode("utf-8"))
            for name, data in side.items():
                path = os.path.join(rec, *name.split("/"))
                os.makedirs(os.path.dirname(path), exist_ok=True)
                with open(path, "wb") as fh:
                    fh.write(data)
            outs = []
            for n in ("a", "b"):
                out = os.path.join(tmp, n)
                rc = _quiet(tool.main, ["--from", src, "--tree-id", MUN_TREE, "--as", "copy",
                                "--out-dir", out])
                self.assertEqual(0, rc)
                outs.append(tool.read_dir(os.path.join(out, "copy")))
            self.assertEqual(outs[0], outs[1])
            self.assertIn("AddOns/DistantObject/Settings.cfg", outs[0])
            self.assertEqual(0, _quiet(tool.main, ["--as", "copy", "--check", "--out-dir",
                                           os.path.join(tmp, "a")]))
            # A hand edit reds the check.
            target = os.path.join(tmp, "a", "copy", "persistent.sfs")
            with open(target, "ab") as fh:
                fh.write(b"")
            prec = [f for f in outs[0] if f.endswith(".prec")][0]
            with open(os.path.join(tmp, "a", "copy", *prec.split("/")), "ab") as fh:
                fh.write(b"\x00")
            self.assertEqual(1, _quiet(tool.main, ["--as", "copy", "--check", "--out-dir",
                                           os.path.join(tmp, "a")]))
        finally:
            shutil.rmtree(tmp, ignore_errors=True)


class CodecTests(unittest.TestCase):
    def test_prec_round_trip_keeps_every_byte_after_the_table(self):
        for name in (MUN, FW):
            for rel, data in sorted(_recordings(name).items()):
                if not rel.endswith(".prec"):
                    continue
                prec = slc.decode_prec(data, rel)
                self.assertIs(data, slc.encode_prec(prec, list(prec.strings)))
                again = slc.decode_prec(slc.encode_prec(prec, prec.strings + ["x" * 200]), rel)
                self.assertEqual(prec.strings + ["x" * 200], again.strings)
                self.assertEqual(prec.tail, again.tail)
                self.assertEqual(prec.layout, again.layout)

    def test_snapshot_round_trip(self):
        for rel, data in sorted(_recordings(MUN).items()):
            if rel.endswith(".craft"):
                header, text = slc.decode_snapshot(data, rel)
                self.assertEqual((header, text), slc.decode_snapshot(
                    slc.encode_snapshot(header, text), rel))


def _inject_tree_values(text, tree_id):
    """``text`` with the reviewer's injection in the first committed RECORDING of
    ``tree_id`` that carries a startBiome: a mod biome, and a SCIENCE_DATA MOVE naming a
    mod experiment subject and two mod parts."""
    lines = text.split("\n")
    for i, line in enumerate(lines):
        if line.strip() != "RECORDING_TREE":
            continue
        end = _span(lines, i)
        body = [l.strip() for l in lines[i:end + 1]]
        if "id = " + tree_id not in body or "isActive = True" in body:
            continue
        for k in range(i, end):
            if lines[k].strip().startswith("startBiome = "):
                ind = lines[k][:len(lines[k]) - len(lines[k].lstrip())]
                lines[k] = ind + "startBiome = KopernicusSecretBiome"
                move = ["ut = 1", "side = Left", "cause = Moved", "pid = 1",
                        "part = restockplus-secret-part", "midx = 0",
                        "subject = dmagicSecretExp@MyPrivateBiome", "otherPart = OtherModPart"]
                lines[k + 1:k + 1] = ([ind + "SCIENCE_DATA", ind + "{", ind + "\tMOVE", ind + "\t{"]
                                      + [ind + "\t\t" + m for m in move] + [ind + "\t}", ind + "}"])
                return "\n".join(lines)
    raise AssertionError("no committed startBiome in tree %s" % tree_id)


INJECTED = ("startBiome = KopernicusSecretBiome", "dmagicSecretExp@MyPrivateBiome",
            "restockplus-secret-part", "OtherModPart")


class TreeValueTests(unittest.TestCase):
    """Every value of the copied tree and mission classifies, or the copy is refused and
    `--check` reds (the review's injection: a mod science subject, two mod part names in a
    MOVE and a mod biome passed both)."""

    def setUp(self):
        self.sfs, self.side = synthetic_source()

    def test_the_reviewers_injection_is_refused_with_every_reason_at_once(self):
        with self.assertRaises(slc.CopyRefused) as cm:
            build(_inject_tree_values(self.sfs, MUN_TREE), self.side)
        text = " | ".join(cm.exception.reasons)
        for needle in INJECTED:
            self.assertIn(needle, text)
        parts = [r for r in cm.exception.reasons if r.startswith("non-stock part")]
        self.assertEqual(1, len(parts))
        self.assertIn("OtherModPart, restockplus-secret-part", parts[0])
        values = [r for r in cm.exception.reasons if r.startswith("unclassified tree")]
        self.assertEqual(1, len(values))
        self.assertIn("MOVE subject = dmagicSecretExp@MyPrivateBiome", values[0])
        self.assertIn("RECORDING startBiome = KopernicusSecretBiome", values[0])

    def test_a_keep_string_waves_free_text_but_never_a_part(self):
        sfs = _inject_tree_values(self.sfs, MUN_TREE)
        keep = frozenset(("KopernicusSecretBiome", "dmagicSecretExp@MyPrivateBiome",
                          "restockplus-secret-part", "OtherModPart"))
        with self.assertRaises(slc.CopyRefused) as cm:
            build(sfs, self.side, keep_strings=keep)
        text = " | ".join(cm.exception.reasons)
        self.assertIn("non-stock part", text)
        self.assertNotIn("KopernicusSecretBiome", text)
        self.assertNotIn("dmagicSecretExp", text)
        keep = frozenset(("KopernicusSecretBiome", "dmagicSecretExp@MyPrivateBiome"))
        res = build(sfs, self.side, keep_strings=keep,
                    part_map={"restockplus-secret-part": "sensorBarometer",
                              "OtherModPart": "ScienceBox"})
        out = res.files["persistent.sfs"].decode("utf-8")
        self.assertNotIn("restockplus-secret-part", out)
        self.assertNotIn("OtherModPart", out)
        self.assertEqual([], slc.verify_copy(res.files, STOCK_PARTS, keep))
        self.assertTrue(slc.verify_copy(res.files, STOCK_PARTS))

    def test_check_reads_every_tree_value(self):
        res = build(self.sfs, self.side)
        files = dict(res.files)
        files["persistent.sfs"] = _inject_tree_values(
            files["persistent.sfs"].decode("utf-8"), MUN_TREE).encode("utf-8")
        problems = slc.verify_copy(files, STOCK_PARTS)
        text = " | ".join(problems)
        for needle in INJECTED:
            self.assertIn(needle, text)
        tmp = tempfile.mkdtemp(prefix="slc-")
        try:
            tool.write_files(os.path.join(tmp, "copy"), files)
            self.assertEqual(1, _quiet(tool.main, ["--as", "copy", "--check", "--out-dir", tmp]))
        finally:
            shutil.rmtree(tmp, ignore_errors=True)

    def test_the_committed_stock_copies_classify_as_they_are(self):
        for name in ("eve3-landing-stock", "duna3-landing-stock", "moho2-landing-stock"):
            files = tool.read_dir(os.path.join(SAVES, name))
            self.assertEqual([], slc.verify_copy(files, STOCK_PARTS), name)
            self.assertEqual(0, _quiet(tool.main, ["--as", name, "--check"]), name)


def _ctx(**kw):
    base = dict(stock_parts=STOCK_PARTS, tree_ids={"a" * 32}, roster={"Jebediah Kerman"},
                keep_strings=frozenset(("plaque text",)),
                names=slc.mission_names("Eve 3 - PL", "Kerbal X"))
    base.update(kw)
    return slc.TreeValueContext(**base)


class TreeValueClassifierTests(unittest.TestCase):
    """One cell per class of ``classify_tree_value``: what it accepts and a near miss."""

    def assertClass(self, cls, node, key, value, ctx=None):
        self.assertEqual(cls, slc.classify_tree_value(node, key, value, ctx or _ctx()),
                         (node, key, value))

    def test_numbers_bools_and_empties(self):
        for v in ("12", "-3.5E-07", "NaN", "-Infinity", "7, 5, 8, 6", "1.0.5.0"):
            self.assertClass("number", "RECORDING", "explicitStartUT", v)
        self.assertClass("bool", "RECORDING", "hidden", "False")
        self.assertClass("empty", "RECORDING", "rewindSave", "")
        self.assertIsNone(slc.classify_tree_value("RECORDING", "x", "1.2.3.4.5.6", _ctx()))

    def test_ids_and_hashes(self):
        self.assertClass("id", "BRANCH_POINT", "id", "0123456789abcdef0123456789abcdef")
        self.assertClass("id", "RECORDING", "creatingSessionId", "sess_" + "0" * 32)
        self.assertClass("hash", "RECORDING", "precHash", "0123456789abcdef")
        self.assertClass("hash", "ITEM", "identityHash", "f" * 64)
        self.assertClass(None, "RECORDING", "precHash", "0123456789abcdeg")
        self.assertClass(None, "RECORDING", "chainId", "modtag_" + "0" * 32)

    def test_enum_tokens_by_key(self):
        self.assertClass("enum", "RECORDING", "segmentRole", "reentry")
        self.assertClass("enum", "RECORDING", "segmentPhase", "atmo")
        self.assertClass("enum", "RECORDING", "startSituation", "Prelaunch")
        self.assertClass("enum", "RECORDING", "ghostSnapshotMode", "Separate")
        self.assertClass("enum", "MISSION", "loopTimeUnit", "Sec")
        self.assertClass("enum", "RECORDING", "mergeState", "Immutable")
        self.assertClass("enum", "BRANCH_POINT", "splitCause", "DECOUPLE")
        self.assertClass("enum", "MOVE", "side", "Arrived")
        self.assertClass("enum", "MOVE", "cause", "RunIntoHolder")
        self.assertClass("enum", "CONTROLLER", "type", "ProbeCore")
        self.assertClass("enum", "TRAIT", "name", "Pilot")
        self.assertClass("enum", "RESOURCE", "name", "LiquidFuel")
        # A token of another key, a body, or a mod resource is not the key's token.
        self.assertClass(None, "RECORDING", "segmentRole", "Kerbin")
        self.assertClass(None, "MOVE", "cause", "Left")
        self.assertClass(None, "RESOURCE", "name", "LqdHydrogen")
        self.assertClass("kept", "RECORDING", "segmentRole", "plaque text")

    def test_part_keys_take_only_stock_parts(self):
        for node, key in (("CONTROLLER", "part"), ("MOVE", "part"), ("MOVE", "otherPart"),
                          ("ITEM", "name")):
            self.assertClass("part", node, key, "probeCoreHex.v2")
            self.assertClass(None, node, key, "restockplus-secret-part")
            self.assertClass(None, node, key, "plaque text", _ctx(
                keep_strings=frozenset(("plaque text",))))

    def test_crew_keys_take_roster_kerbals(self):
        for node, key in (("RECORDING", "evaCrewName"), ("ENTRY", "name"),
                          ("RECOVERED_CREW", "kerbal"), ("MOVE", "otherKerbal")):
            self.assertClass("crew", node, key, "Jebediah Kerman")
            self.assertClass(None, node, key, "Valentina Kerman")

    def test_names_grow_only_from_the_mission(self):
        for v in ("Eve 3 - PL", "Eve 3 - PL Debris", "Eve 3 - PL / Debris", "Kerbal X #2 / Crew",
                  "Kerbal X Probe", "Kerbal X Probe Debris", "Jebediah Kerman"):
            self.assertClass("name", "RECORDING", "vesselName", v)
        self.assertClass("name", "FOLDER", "name", "Eve 3 - PL / Debris")
        self.assertClass("name", "FOREIGN_ANCHOR", "name", "Kerbal X Lander")
        for v in ("Station A", "Kerbal X Probe Secret", "Kerbal X #two", "Eve 3"):
            self.assertClass(None, "RECORDING", "vesselName", v)
        self.assertClass("kept", "MISSION", "name", "plaque text")

    def test_bodies_biomes_and_sites(self):
        self.assertClass("body", "RECORDING", "startBodyName", "Eve")
        self.assertClass("body", "TERMINAL_POSITION", "body", "Duna")
        self.assertClass(None, "RECORDING", "tOrbBody", "Rald")
        self.assertClass(None, "RECORDING", "tOrbBody", "plaque text")
        for v in ("Midland Sea", "Shallows", "Water", "LaunchPad"):
            self.assertClass("biome", "RECORDING", "endBiome", v)
        self.assertClass(None, "RECORDING", "startBiome", "KopernicusSecretBiome")
        self.assertClass("site", "RECORDING", "launchSiteName", "Launch Pad")
        self.assertClass(None, "RECORDING", "launchSiteName", "KSC2 Pad")

    def test_science_subjects(self):
        for v in ("barometerScan@EveSrfLandedShallows", "barometerScan@SunInSpaceHigh",
                  "barometerScan@DunaSrfLandedMidlandSea", "crewReport@KerbinSrfLandedLaunchPad",
                  "gravityScan@MunInSpaceLowEastFarsideCrater", "recovery@KerbinFlew"):
            self.assertClass("subject", "MOVE", "subject", v)
        for v in ("dmagicSecretExp@MyPrivateBiome", "barometerScan@EveSrfLandedMidlandSea",
                  "barometerScan@RaldSrfLandedShallows", "barometerScan@EveSrfFloating",
                  "recovery@KerbinSrfLanded", "barometerScan"):
            self.assertClass(None, "MOVE", "subject", v)

    def test_structured_texts(self):
        self.assertClass("deltav", "DELTAV", "SNAPSHOT",
                         "39872050.08,BurnStart,Ok,5085.5,3930.1,3944.8,4:4258.7:183.1;3:826.7:124.0")
        self.assertClass("deltav", "DELTAV", "SNAPSHOT", "100,End,Unknown")
        self.assertClass(None, "DELTAV", "SNAPSHOT", "100,Warp,Ok,1,2,3,")
        self.assertClass(None, "DELTAV", "SNAPSHOT", "100,End,Ok,1,2,3,4:x:5")
        self.assertClass("situation", "RECORDING", "vesselSituation", "Landed Duna")
        self.assertClass("situation", "RECORDING", "vesselSituation", "Destroyed (snapshot kept)")
        self.assertClass(None, "RECORDING", "vesselSituation", "Landed Rald")

    def test_anything_else_is_unclassified(self):
        self.assertClass("body", "RECORDING", "someNewKey", "Eve")
        self.assertClass("crew", "RECORDING", "someNewKey", "Jebediah Kerman")
        self.assertClass("kept", "RECORDING", "someNewKey", "plaque text")
        self.assertClass(None, "RECORDING", "someNewKey", "KopernicusSecretBiome")
        self.assertClass(None, "RECORDING", "someNewKey", "Squad/Flags/default")
        self.assertClass("flag", "RECORDING", "flag", "Squad/Flags/default")

    def test_the_scenario_level_values(self):
        lines = ["SCENARIO", "{", "\tname = ParsekScenario", "\tscene = 7, 5, 8, 6",
                 "\tparsekWrittenBy = 1.0.5.0", "\tgameStateEventCount = 0", "}"]
        scn = slc.parse_lines(lines, "t").nodes[0]
        self.assertEqual([], slc.unclassified_scenario_values(scn, _ctx()))
        lines[3] = "\tscene = Eve"
        scn = slc.parse_lines(lines, "t").nodes[0]
        self.assertEqual(["SCENARIO scene = Eve"], slc.unclassified_scenario_values(scn, _ctx()))


def _strip_cs_comments(text):
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    return re.sub(r"//[^\n]*", "", text)


def _cs(rel):
    with open(os.path.join(REPO, "Source", "Parsek", *rel.split("/")), "r", encoding="utf-8") as fh:
        return _strip_cs_comments(fh.read())


def _cs_enum(rel, name):
    m = re.search(r"\benum\s+%s\b[^{]*\{(.*?)\}" % name, _cs(rel), re.S)
    assert m, (rel, name)
    return frozenset(re.match(r"\s*(\w+)", part).group(1)
                     for part in m.group(1).split(",") if part.strip())


class EnumSourceSyncTests(unittest.TestCase):
    """The enum token sets are the C# members the writer emits by name."""

    def test_the_enum_sets_are_the_csharp_members(self):
        self.assertEqual(slc.GHOST_SNAPSHOT_MODES, _cs_enum("Recording/Recording.cs", "GhostSnapshotMode"))
        self.assertEqual(slc.LOOP_TIME_UNITS, _cs_enum("Recording/Recording.cs", "LoopTimeUnit"))
        self.assertEqual(slc.MERGE_STATES, _cs_enum("Rewind/MergeState.cs", "MergeState"))
        self.assertEqual(slc.MOVE_SIDES, _cs_enum("Recording/ScienceDataMove.cs", "ScienceDataMoveSide"))
        self.assertEqual(slc.MOVE_CAUSES, _cs_enum("Recording/ScienceDataMove.cs", "ScienceDataMoveCause"))
        self.assertEqual(slc.DELTAV_TRIGGERS, _cs_enum("Recording/DeltaVSnapshot.cs", "DeltaVTrigger"))
        self.assertEqual(slc.DELTAV_STATUSES, _cs_enum("Recording/DeltaVSnapshot.cs", "DeltaVSnapshotStatus"))

    def test_the_string_sets_are_the_csharp_literals(self):
        roles = re.search(r"class SegmentRoles\s*\{(.*?)\}",
                          _cs("Recording/RecordingOptimizer.SplitRules.cs"), re.S).group(1)
        self.assertEqual(slc.SEGMENT_ROLES,
                         frozenset(re.findall(r'const string \w+ = "([^"]+)"', roles)))
        human = re.search(r"string HumanizeSituation\(.*?\n        \}",
                          _cs("Recording/LiveVesselSnapshot.cs"), re.S).group(0)
        self.assertEqual(slc.SITUATION_WORDS - {"EVA"},
                         frozenset(re.findall(r'return "([^"]+)"', human)))
        self.assertEqual(slc.REWIND_SUPPRESSION_REASONS, frozenset(re.findall(
            r'const string RewindSpawnSuppressionReason\w+ = "([^"]+)"',
            _cs("Controllers/ParsekScenario.cs"))))
        returns = re.findall(r"return ([^;]*);", _cs("Recording/ControllerInfo.cs"))
        self.assertEqual(slc.CONTROLLER_TYPES,
                         frozenset(t for r in returns for t in re.findall(r'"(\w+)"', r)))
        sites = re.search(r"string HumanizeLaunchSiteName\(.*?\n        \}",
                          _cs("Recording/FlightRecorder.StartRecording.cs"), re.S).group(0)
        for site in re.findall(r'return "([^"]+)"', sites):
            self.assertIn(site, slc.STOCK_LAUNCH_SITES)


class StockDataTests(unittest.TestCase):
    def test_the_stock_part_list_is_the_generated_listing(self):
        self.assertGreater(len(STOCK_PARTS), 400)
        for name in ("mk1-3pod", "kerbalEVA", "kerbalEVAfemaleFuture", "flag",
                     "ksp.r.largeBatteryPack", "HeatShield2", "PotatoRoid"):
            self.assertIn(name, STOCK_PARTS)

    def test_a_stock_install_flight_uses_only_listed_parts(self):
        # mun-landing-recorded-v4 was flown on stock-minimal (stock parts plus kOS /
        # MechJeb modules, no part packs): every part it carries must be listed.
        for rel, data in _recordings(MUN).items():
            if rel.endswith(".craft"):
                for name in re.findall(r"\n\t+PART\n\t+\{\n\t+name = (\S+)",
                                       _snapshot_text(data)):
                    self.assertIn(name, STOCK_PARTS, rel)

    def test_the_module_lists_match_the_assembly_when_it_is_here(self):
        dll = None
        for root in (os.environ.get("KSPDIR"), "/home/user/ksp-refs", "/workspace/ksp-refs",
                     os.path.join(os.path.dirname(REPO), "Kerbal Space Program")):
            if root and os.path.isfile(os.path.join(root, "KSP_x64_Data", "Managed",
                                                    "Assembly-CSharp.dll")):
                dll = os.path.join(root, "KSP_x64_Data", "Managed", "Assembly-CSharp.dll")
                break
        ikdasm = shutil.which("ikdasm")
        if os.environ.get("PARSEK_SLC_DERIVE_MODULES") != "1":
            self.skipTest("opt-in (about 30 s of ikdasm): PARSEK_SLC_DERIVE_MODULES=1")
        if not dll or not ikdasm:
            self.skipTest("needs ikdasm and an Assembly-CSharp.dll (ksp-refs or KSPDIR)")
        out = subprocess.run([ikdasm, dll], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                             check=False).stdout.decode("utf-8", "replace")
        parts, vessels = slc.derive_stock_modules_from_ikdasm(out)
        self.assertEqual(slc.STOCK_PART_MODULES, parts)
        self.assertEqual(slc.STOCK_VESSEL_MODULES, vessels)

    def test_the_derivation_is_transitive(self):
        il = "\n".join([".class public A", "  extends PartModule",
                        ".class public B", "  extends [Assembly-CSharp]A",
                        ".class public V", "  extends VesselModule",
                        ".class public Z", "  extends [mscorlib]System.Object"])
        self.assertEqual((frozenset(["A", "B"]), frozenset(["V"])),
                         slc.derive_stock_modules_from_ikdasm(il))


if __name__ == "__main__":
    unittest.main()
