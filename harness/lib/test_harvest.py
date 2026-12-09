"""Pure tests for the FORGE-save harvest tool (`harness/tools/harvest_bdock_station.py`).

The tool became GENERIC over the produced save's SITUATION when the ORBITAL forge
(FORGE-eva2-lko) landed: the two pad forges leave a PRELAUNCH craft, the orbital
one leaves a CREWED ORBITING stage, and the optional `--expect-situation` gate is
what keeps an orbital harvest honest. These cells cover the pure parsing +
gate decisions; the copy/prune half is filesystem shell work exercised by the
operator harvest itself.

The dangerous silent failure this guards: a forge run that flaked mid-ascent, or
one whose focus landed on the spent core, silently stamping a BROKEN fixture that
every consumer scenario then inherits.

Runnable with the stdlib runner only (NO pytest, NO KSP, NO network)::

    cd harness && python -m unittest discover -s lib -q
"""

import gzip
import os
import sys
import unittest

_HERE = os.path.dirname(os.path.abspath(__file__))
_TOOLS = os.path.join(os.path.dirname(_HERE), "tools")
if _TOOLS not in sys.path:
    sys.path.insert(0, _TOOLS)

import harvest_bdock_station as harvest  # noqa: E402


# A minimal two-VESSEL FLIGHTSTATE in the real sfs shape (tabs, `name` before
# `sit`, a PART child whose own `name` must NOT be mistaken for the vessel's).
SFS = """GAME
\tTitle = forge-run (SANDBOX)
\tSCENARIO
\t{
\t\tname = ParsekScenario
\t}
\tFLIGHTSTATE
\t{
\t\tactiveVessel = 1
\t\tVESSEL
\t\t{
\t\t\tpid = aaaa
\t\t\tname = Spent Core
\t\t\ttype = Debris
\t\t\tsit = ORBITING
\t\t\tPART
\t\t\t{
\t\t\t\tname = fuelTank
\t\t\t}
\t\t}
\t\tVESSEL
\t\t{
\t\t\tpid = bbbb
\t\t\tname = Kerbal X
\t\t\ttype = Ship
\t\t\tsit = ORBITING
\t\t\tPART
\t\t\t{
\t\t\t\tname = mk1-3pod
\t\t\t}
\t\t}
\t}
"""

SFS_PAD = SFS.replace("\t\t\tsit = ORBITING\n\t\t\tPART\n\t\t\t{\n\t\t\t\tname = mk1-3pod",
                      "\t\t\tsit = PRELAUNCH\n\t\t\tPART\n\t\t\t{\n\t\t\t\tname = mk1-3pod")


class VesselRecordTests(unittest.TestCase):
    def test_reads_vessel_name_and_situation_in_flightstate_order(self):
        records = harvest.read_vessel_records(SFS)
        self.assertEqual(records, [("Spent Core", "ORBITING"),
                                   ("Kerbal X", "ORBITING")])

    def test_part_name_is_not_mistaken_for_the_vessel_name(self):
        self.assertNotIn("fuelTank", [n for n, _ in harvest.read_vessel_records(SFS)])

    def test_active_vessel_index_and_count(self):
        self.assertEqual(harvest.read_active_vessel(SFS), 1)
        self.assertEqual(harvest.count_vessels(SFS), 2)

    def test_missing_keys_read_empty_never_guessed(self):
        records = harvest.read_vessel_records("VESSEL\n\tpid = x\n")
        self.assertEqual(records, [("", "")])

    def test_vessel_node_outside_flightstate_does_not_shift_the_index(self):
        # The hazard: activeVessel is an INDEX into FLIGHTSTATE's VESSEL nodes, so a
        # VESSEL node living in a SCENARIO node AHEAD of FLIGHTSTATE would shift every
        # index by one and make records[active] name the wrong craft (here it would
        # resolve activeVessel=1 to "Spent Core" instead of "Kerbal X").
        polluted = SFS.replace(
            "\t\tname = ParsekScenario\n",
            "\t\tname = ParsekScenario\n"
            "\t\tVESSEL\n\t\t{\n\t\t\tname = Scenario Ghost\n\t\t\tsit = ORBITING\n\t\t}\n")
        records = harvest.read_vessel_records(polluted)
        self.assertEqual(records, [("Spent Core", "ORBITING"),
                                   ("Kerbal X", "ORBITING")])
        self.assertEqual(harvest.count_vessels(polluted), 2)
        active = harvest.read_active_vessel(polluted)
        self.assertEqual(records[active][0], "Kerbal X")

    def test_nodes_after_flightstate_are_not_scanned(self):
        trailing = SFS + "\tSCENARIO\n\t{\n\t\tVESSEL\n\t\t{\n\t\t\tname = Trailing\n\t\t}\n\t}\n"
        self.assertEqual(harvest.count_vessels(trailing), 2)
        self.assertNotIn("Trailing", [n for n, _ in harvest.read_vessel_records(trailing)])

    def test_flightstate_span_falls_back_when_absent_or_unbalanced(self):
        # No FLIGHTSTATE header at all -> whole input (a bare VESSEL fragment parses).
        self.assertEqual(harvest.flightstate_span("VESSEL\n"), "VESSEL\n")
        # Truncated save (braces never balance) -> everything from the open brace on,
        # so a half-written save still reports what it has instead of reading empty.
        truncated = "GAME\n{\n\tFLIGHTSTATE\n\t{\n\t\tVESSEL\n\t\t{\n\t\t\tname = Half\n"
        self.assertEqual(harvest.count_vessels(truncated), 1)


class ExpectedSituationParseTests(unittest.TestCase):
    def test_none_and_empty_disable_the_gate(self):
        self.assertEqual(harvest.parse_expected_situations(None), ())
        self.assertEqual(harvest.parse_expected_situations(""), ())
        self.assertEqual(harvest.parse_expected_situations("  ,  "), ())

    def test_comma_list_is_upper_normalized(self):
        self.assertEqual(harvest.parse_expected_situations("orbiting"), ("ORBITING",))
        self.assertEqual(harvest.parse_expected_situations("ORBITING, prelaunch"),
                         ("ORBITING", "PRELAUNCH"))


class SituationGateTests(unittest.TestCase):
    def _records(self, text=SFS):
        return harvest.read_vessel_records(text)

    def test_gate_off_always_passes(self):
        ok, _ = harvest.check_active_situation(self._records(), 1, ())
        self.assertTrue(ok)
        # Even with a nonsense index (the gate is simply not consulted).
        ok, _ = harvest.check_active_situation(self._records(), 99, ())
        self.assertTrue(ok)

    def test_orbital_forge_passes_on_an_orbiting_active_vessel(self):
        ok, detail = harvest.check_active_situation(self._records(), 1, ("ORBITING",))
        self.assertTrue(ok)
        self.assertIn("Kerbal X", detail)

    def test_orbital_gate_rejects_a_pad_save(self):
        ok, detail = harvest.check_active_situation(
            self._records(SFS_PAD), 1, ("ORBITING",))
        self.assertFalse(ok)
        self.assertIn("PRELAUNCH", detail)

    def test_pad_gate_still_works_for_the_pad_forges(self):
        ok, _ = harvest.check_active_situation(
            self._records(SFS_PAD), 1, ("PRELAUNCH",))
        self.assertTrue(ok)

    def test_gate_fails_closed_on_an_unresolvable_active_index(self):
        for idx in (None, -1, 99):
            ok, detail = harvest.check_active_situation(
                self._records(), idx, ("ORBITING",))
            self.assertFalse(ok, idx)
            self.assertIn("does not resolve", detail)

    def test_gate_fails_closed_on_an_unreadable_situation(self):
        records = [("Kerbal X", "")]
        ok, detail = harvest.check_active_situation(records, 0, ("ORBITING",))
        self.assertFalse(ok)
        self.assertIn("<unreadable>", detail)


class TitleNormalizeTests(unittest.TestCase):
    def test_first_title_line_is_rewritten_with_the_sandbox_suffix(self):
        out = harvest.normalize_title(SFS, "eva2-lko-crewed")
        self.assertIn("Title = eva2-lko-crewed (SANDBOX)", out)
        # Only the FIRST Title line, and nothing else in the file moves.
        self.assertEqual(out.count("Title ="), SFS.count("Title ="))
        self.assertEqual(len(out.splitlines()), len(SFS.splitlines()))


class TitleSuffixModeTests(unittest.TestCase):
    """The suffix is DERIVED from the save's own `Mode`, not hardcoded
    (career-ledger task C.3, done 2026-08-19).

    It read `(SANDBOX)` unconditionally before, which was correct only because
    every forge until then produced a sandbox save. The first CAREER harvest
    would have stamped a fixture whose title contradicted its own `Mode = CAREER`
    line - and a fixture that lies about its own mode is exactly the kind of thing
    a later reader trusts. `build_career_pad_craft.py` already writes `(CAREER)`
    by hand for the fixture it builds by construction, so this only brings the
    harvested path into line with the constructed one."""

    def test_a_career_save_gets_the_career_suffix(self):
        career = SFS.replace("\tTitle = forge-run (SANDBOX)",
                             "\tTitle = forge-run (SANDBOX)\n\tMode = CAREER")
        out = harvest.normalize_title(career, "c2-career-postfix")
        self.assertIn("Title = c2-career-postfix (CAREER)", out)

    def test_a_sandbox_save_is_unchanged_from_the_old_behaviour(self):
        sandbox = SFS.replace("\tTitle = forge-run (SANDBOX)",
                              "\tTitle = forge-run (SANDBOX)\n\tMode = SANDBOX")
        self.assertIn("Title = bdock-station-pad (SANDBOX)",
                      harvest.normalize_title(sandbox, "bdock-station-pad"))

    def test_science_sandbox_reads_its_own_name(self):
        sci = SFS.replace("\tTitle = forge-run (SANDBOX)",
                          "\tTitle = forge-run (SANDBOX)\n\tMode = SCIENCE_SANDBOX")
        self.assertIn("Title = x (SCIENCE_SANDBOX)", harvest.normalize_title(sci, "x"))

    def test_an_unreadable_mode_falls_back_to_the_previous_hardcoded_value(self):
        # SFS carries no Mode line at all. Falling back to (SANDBOX) keeps every
        # save this cannot read behaving EXACTLY as it did before the change, so
        # the four committed sandbox fixtures cannot move underneath a re-harvest.
        self.assertEqual("", harvest.read_game_mode(SFS))
        self.assertIn("Title = y (SANDBOX)", harvest.normalize_title(SFS, "y"))

    def test_the_mode_read_is_case_and_whitespace_normalised(self):
        self.assertEqual("CAREER", harvest.read_game_mode("GAME\n\tMode =  career \n"))
        self.assertEqual("(CAREER)", harvest.title_suffix_for_mode("CAREER"))

    def test_a_nested_mode_value_is_not_mistaken_for_the_games(self):
        # `Mode` is a common value name inside nested nodes (part modules, several
        # mods). A greedy-indent match would read whichever came first in the file,
        # so a part's setting could stamp the fixture's title. The GAME node's own
        # values sit at exactly one tab.
        nested_first = ("GAME\n\tFLIGHTSTATE\n\t{\n\t\tVESSEL\n\t\t{\n\t\t\tMODULE\n"
                        "\t\t\t{\n\t\t\t\tMode = Follow\n\t\t\t}\n\t\t}\n\t}\n"
                        "\tMode = CAREER\n")
        self.assertEqual("CAREER", harvest.read_game_mode(nested_first))

    def test_the_real_committed_career_fixture_reads_career(self):
        # The read against real bytes, not a hand-built string: this is the exact
        # save a CAREER harvest would be stamping from.
        path = os.path.join(os.path.dirname(os.path.dirname(_HERE)),
                            "harness", "fixtures", "saves", "career-pad-craft",
                            "persistent.sfs")
        if not os.path.isfile(path):
            self.skipTest("career-pad-craft fixture not present")
        with open(path, "r", encoding="utf-8", errors="replace") as fh:
            self.assertEqual("CAREER", harvest.read_game_mode(fh.read()))


class SpaceCenterStartTests(unittest.TestCase):
    """--allow-no-vessel and --expect-mode: the scripted campaign's fixtures
    (CS-0's genuine New Game, later stages that recovered everything they flew)
    start at the Space Center with no VESSEL node, which the focusable gate
    would otherwise refuse, and a stage must never be promoted from a save of
    the wrong game mode."""

    NEW_GAME = ("GAME\n{\n\tTitle = cs (SCIENCE_SANDBOX)\n\tMode = SCIENCE_SANDBOX\n"
                "\tFLIGHTSTATE\n\t{\n\t\tversion = 1.12.5\n\t\tUT = 0\n"
                "\t\tactiveVessel = 0\n\t}\n}\n")

    def _save(self):
        import tempfile
        save = tempfile.mkdtemp()
        with open(os.path.join(save, "persistent.sfs"), "w") as fh:
            fh.write(self.NEW_GAME)
        return save

    def _harvest(self, save, **kw):
        import tempfile
        out_root = tempfile.mkdtemp()
        orig = harvest._FIXTURES_SAVES
        harvest._FIXTURES_SAVES = out_root
        try:
            return harvest.harvest(save, "cs-new", "cs-new", force=False, **kw), out_root
        finally:
            harvest._FIXTURES_SAVES = orig

    def test_a_vesselless_save_is_refused_without_the_flag(self):
        with self.assertRaises(SystemExit):
            self._harvest(self._save())

    def test_a_vesselless_save_harvests_with_the_flag(self):
        rc, out_root = self._harvest(self._save(), allow_no_vessel=True,
                                     expected_mode="SCIENCE_SANDBOX")
        self.assertEqual(0, rc)
        self.assertTrue(os.path.isfile(os.path.join(out_root, "cs-new", "persistent.sfs")))

    def test_the_mode_gate_refuses_the_wrong_mode_before_writing(self):
        with self.assertRaises(SystemExit):
            self._harvest(self._save(), allow_no_vessel=True, expected_mode="CAREER")

    def test_check_game_mode_is_off_when_nothing_is_expected(self):
        self.assertEqual((True, ""), harvest.check_game_mode("garbage", ""))
        ok, detail = harvest.check_game_mode(self.NEW_GAME, "science_sandbox")
        self.assertTrue(ok, detail)


class KeepParsekModeTests(unittest.TestCase):
    """--keep-parsek: the RECORDED-STATE fixture mode (the B17 duna-direct
    recording fixture). The save's Parsek/ dir (recording sidecars) must
    SURVIVE the harvest while .parsek-backup* staging dirs are still pruned;
    default mode must stay byte-identical Parsek-clean. Filesystem cells over
    tempdirs -- this is exactly the prune decision, not operator shell work."""

    def _make_save(self, root, with_sidecar=True):
        os.makedirs(os.path.join(root, "Parsek", "Recordings"))
        if with_sidecar:
            with open(os.path.join(root, "Parsek", "Recordings", "abc.prec"),
                      "w") as fh:
                fh.write("payload")
        os.makedirs(os.path.join(root, ".parsek-backup-staging-1"))
        os.makedirs(os.path.join(root, "Ships", "VAB"))
        with open(os.path.join(root, "Ships", "VAB", "X.craft"), "w") as fh:
            fh.write("ship = X")
        with open(os.path.join(root, "persistent.sfs"), "w") as fh:
            # the sidecar's id must be REFERENCED by the save or the orphan
            # prune (correctly) removes it - a real recorded save always
            # carries its RECORDING rows
            fh.write(SFS + "RECORDING_STUB { id = abc }" + chr(10))

    def _harvest_into_temp(self, save_dir, target_name, **kw):
        import tempfile
        out_root = tempfile.mkdtemp()
        orig = harvest._FIXTURES_SAVES
        harvest._FIXTURES_SAVES = out_root
        try:
            rc = harvest.harvest(save_dir, target_name, target_name,
                                 force=False, expected_situations=(), **kw)
        finally:
            harvest._FIXTURES_SAVES = orig
        return rc, os.path.join(out_root, target_name)

    def test_keep_parsek_keeps_the_sidecars_and_prunes_the_backups(self):
        import tempfile
        save = tempfile.mkdtemp()
        self._make_save(save)
        rc, target = self._harvest_into_temp(save, "recorded-fx",
                                             keep_parsek=True)
        self.assertEqual(rc, 0)
        self.assertTrue(os.path.isfile(
            os.path.join(target, "Parsek", "Recordings", "abc.prec")),
            "the recording sidecar IS the fixture payload and must survive")
        self.assertFalse(os.path.isdir(
            os.path.join(target, ".parsek-backup-staging-1")),
            "backup staging dirs are never fixture content")

    def test_keep_parsek_refuses_a_save_with_no_sidecars(self):
        import tempfile
        save = tempfile.mkdtemp()
        self._make_save(save, with_sidecar=False)
        with self.assertRaises(SystemExit):
            self._harvest_into_temp(save, "recorded-fx", keep_parsek=True)

    def test_keep_parsek_prunes_the_retained_versions_and_the_quarantine(self):
        # Both are file-collector exhaust no fixture referrer names (persistent.sfs
        # names only the head hashes); the head sidecar beside them is the payload.
        import tempfile
        save = tempfile.mkdtemp()
        self._make_save(save)
        recordings = os.path.join(save, "Parsek", "Recordings")
        for sub in ("_versions", "_quarantine"):
            os.makedirs(os.path.join(recordings, sub))
            with open(os.path.join(recordings, sub, "abc.0123456789abcdef.prec"), "w") as fh:
                fh.write("old")
        rc, target = self._harvest_into_temp(save, "recorded-versions",
                                             keep_parsek=True)
        self.assertEqual(rc, 0)
        kept = os.path.join(target, "Parsek", "Recordings")
        self.assertTrue(os.path.isfile(os.path.join(kept, "abc.prec")))
        self.assertFalse(os.path.isdir(os.path.join(kept, "_versions")))
        self.assertFalse(os.path.isdir(os.path.join(kept, "_quarantine")))

    def test_keep_parsek_keeps_a_retained_version_the_save_names(self):
        # A committed tree plus its resumed in-flight copy: the committed rows name an
        # OLDER prec hash that only `_versions` holds. That one file must survive (the
        # load rejects the committed tree without it); an unnamed one must not.
        import tempfile
        rid = "311d98e32547491e8dd37aec2526d25d"
        save = tempfile.mkdtemp()
        self._make_save(save)
        with open(os.path.join(save, "persistent.sfs"), "a") as fh:
            fh.write("RECORDING" + chr(10) + "{" + chr(10) + "recordingId = %s" % rid + chr(10)
                     + "precHash = 0a796226a7c3ce16" + chr(10) + "}" + chr(10))
        versions = os.path.join(save, "Parsek", "Recordings", "_versions")
        os.makedirs(os.path.join(versions, "_quarantine"))
        for name in (rid + ".0a796226a7c3ce16.prec", rid + ".024e00dd6ca54b1c.prec",
                     os.path.join("_quarantine", rid + ".0a796226a7c3ce16.prec")):
            with open(os.path.join(versions, name), "w") as fh:
                fh.write("old")
        rc, target = self._harvest_into_temp(save, "recorded-named-version",
                                             keep_parsek=True)
        self.assertEqual(rc, 0)
        kept = os.path.join(target, "Parsek", "Recordings", "_versions")
        self.assertEqual([rid + ".0a796226a7c3ce16.prec"], sorted(os.listdir(kept)))

    def test_named_version_files_needs_both_the_id_and_the_hash(self):
        rid = "311d98e32547491e8dd37aec2526d25d"
        other = "cb6acf4e1f4043878db57c89ffc9948f"
        sfs = ("recordingId = %s" % rid + chr(10) + "		precHash = 0a796226a7c3ce16" + chr(13) + chr(10)
               + "vesselHash = 338e43c296772404" + chr(10))
        names = [rid + ".0a796226a7c3ce16.prec", rid + ".338e43c296772404_vessel.craft",
                 other + ".0a796226a7c3ce16.prec", rid + ".ffffffffffffffff.prec",
                 rid + ".0a796226a7c3ce16.prec.txt"]
        self.assertEqual([rid + ".0a796226a7c3ce16.prec",
                          rid + ".338e43c296772404_vessel.craft"],
                         harvest.named_version_files(names, sfs))

    def test_default_mode_still_prunes_parsek_entirely(self):
        import tempfile
        save = tempfile.mkdtemp()
        self._make_save(save)
        rc, target = self._harvest_into_temp(save, "clean-fx")
        self.assertEqual(rc, 0)
        self.assertFalse(os.path.isdir(os.path.join(target, "Parsek")),
                         "a START-state fixture must stay Parsek-clean")
        self.assertTrue(os.path.isfile(
            os.path.join(target, "Ships", "VAB", "X.craft")))


if __name__ == "__main__":
    unittest.main()

class OrphanSidecarTests(unittest.TestCase):
    """The orphan prune added after the 2026-08-24 G3a harvest committed two
    uncommitted single-POINT `.prec` stubs named nowhere in persistent.sfs
    (CommittedFixtureMirrorTests then red on the missing `_vessel.craft`
    mirrors). The membership rule is the WIDEST one - the id occurring
    ANYWHERE in the sfs text keeps the file - so the prune can only ever
    remove sidecars nothing references."""

    SFS = "GAME { RECORDING_TREE { RECORDING { id = aaaa1111 } } }"

    def test_referenced_sidecars_are_kept_whatever_their_suffix(self):
        names = ["aaaa1111.prec", "aaaa1111_vessel.craft",
                 "aaaa1111_ghost.craft", "aaaa1111.pcrf"]
        self.assertEqual([], harvest.orphan_sidecars(names, self.SFS))

    def test_unreferenced_sidecars_are_orphans(self):
        names = ["aaaa1111.prec", "dead0000.prec", "dead0000_vessel.craft"]
        self.assertEqual(["dead0000.prec", "dead0000_vessel.craft"],
                         harvest.orphan_sidecars(names, self.SFS))

    def test_the_membership_test_is_whole_text_not_recording_rows(self):
        """An id referenced by ANY node type (a novel pointer field, a group
        row, a supersede relation) keeps its sidecars - the widest rule, so a
        schema addition can never make the prune destructive."""
        sfs = "GAME { SOME_NOVEL_NODE { anchorRecordingId = bbbb2222 } }"
        self.assertEqual([], harvest.orphan_sidecars(["bbbb2222.prec"], sfs))

    def test_an_empty_or_extensionless_name_is_never_pruned_blindly(self):
        # a defensive shape: a name yielding an empty id token is kept
        self.assertEqual([], harvest.orphan_sidecars([".prec", "_x.craft"],
                                                     self.SFS))


class RewindSaveHintStripTests(unittest.TestCase):
    """The rewind-save clear, over persistent.sfs AND the RewindPoint quicksaves.

    The harvest prunes `Parsek/Saves` (the `parsek_rw_*.sfs` payload), so every
    pointer to it must be cleared or the fixture commits a dangling reference
    (`CommittedFixtureRewindSaveTests`). It used to clear only `rewindSave` in
    persistent.sfs; `bdock-second-dock-recorded`'s quicksave then carried both
    `resumeRewindSave` and `rewindSave` and needed a hand edit (PR #1768)."""

    def test_both_product_keys_are_cleared_and_kept(self):
        text = ("\t\t\tresumeRewindSave = parsek_rw_456043\n"
                "\t\t\t\trewindSave = parsek_rw_456043\n")
        out, cleared, left = harvest.strip_rewind_save_hints(text)
        self.assertEqual("\t\t\tresumeRewindSave = \n\t\t\t\trewindSave = \n", out)
        self.assertEqual(2, cleared)
        self.assertEqual([], left)

    def test_other_values_and_lookalike_keys_are_untouched(self):
        text = ("\t\trewindSaveUT = 123.5\n\t\trewindSave = \n"
                "\t\tname = parsek_rwx\n\t\tid = abc\n")
        out, cleared, left = harvest.strip_rewind_save_hints(text)
        self.assertEqual(text, out)
        self.assertEqual(0, cleared)
        self.assertEqual([], left)

    def test_crlf_line_endings_survive_the_clear(self):
        out, cleared, _ = harvest.strip_rewind_save_hints(
            "a = 1\r\n\trewindSave = parsek_rw_ab12\r\nb = 2\r\n")
        self.assertEqual("a = 1\r\n\trewindSave = \r\nb = 2\r\n", out)
        self.assertEqual(1, cleared)

    def test_a_reference_in_another_shape_is_reported_not_edited(self):
        text = "\tnote = see parsek_rw_ab12 for details\n"
        out, cleared, left = harvest.strip_rewind_save_hints(text)
        self.assertEqual(text, out)
        self.assertEqual(0, cleared)
        self.assertEqual(["1: note = see parsek_rw_ab12 for details"], left)

    def test_the_committed_quicksave_is_what_the_clear_produces(self):
        # Rebuild the source shape of the one quicksave that was hand-edited
        # (restore the pruned name into the two cleared values) and require the
        # clear to reproduce the committed bytes. The run's real source
        # (`2026-09-23_1704` snapshot) is the same text with KSP's CRLF endings;
        # the hand edit wrote it back as LF, so a re-harvest, which keeps line
        # endings, would commit this one file as CRLF. Equal modulo EOL.
        path = os.path.join(os.path.dirname(_HERE), "fixtures", "saves",
                            "bdock-second-dock-recorded", "Parsek", "RewindPoints",
                            "rp_91b25a0c8e904a02a9d40deeb07e1a53.sfs")
        if not os.path.isfile(path):
            self.skipTest("fixture absent: %s" % path)
        with open(path, "rb") as fh:
            committed = fh.read().decode("latin-1")
        source = committed.replace("\t\t\tresumeRewindSave = \n",
                                   "\t\t\tresumeRewindSave = parsek_rw_456043\n", 1)
        source = source.replace("\t\t\t\trewindSave = \n",
                                "\t\t\t\trewindSave = parsek_rw_456043\n", 1)
        self.assertEqual(2, source.count("parsek_rw_456043"))
        out, cleared, left = harvest.strip_rewind_save_hints(source)
        self.assertEqual(2, cleared)
        self.assertEqual([], left)
        self.assertEqual(committed, out)

    # -- the filesystem half, through harvest() itself -----------------------

    def _tempdir(self):
        import shutil
        import tempfile
        path = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, path, True)
        return path

    def _make_recorded_save(self, rp_text, rp_name="rp_1.sfs",
                            sfs_tail="\t\trewindSave = parsek_rw_ab12\n"):
        root = self._tempdir()
        rec = os.path.join(root, "Parsek", "Recordings")
        os.makedirs(rec)
        with open(os.path.join(rec, "abc.prec"), "w") as fh:
            fh.write("payload")
        saves = os.path.join(root, "Parsek", "Saves")
        os.makedirs(saves)
        with open(os.path.join(saves, "parsek_rw_ab12.sfs"), "w") as fh:
            fh.write("payload")
        rps = os.path.join(root, "Parsek", "RewindPoints")
        os.makedirs(rps)
        with open(os.path.join(rps, rp_name), "wb") as fh:
            fh.write(rp_text.encode("latin-1"))
        with open(os.path.join(root, "persistent.sfs"), "w") as fh:
            fh.write(SFS + "RECORDING_STUB { id = abc }\n" + sfs_tail)
        return root

    def _harvest(self, save, force=False, keep_parsek=True, sentinel=False,
                 out_root=None):
        """Harvest into a temp fixtures root. `sentinel=True` pre-creates the
        target holding one file, so a test can see whether a refusal left an
        existing fixture intact."""
        out_root = out_root or self._tempdir()
        target = os.path.join(out_root, "fx")
        if sentinel:
            os.makedirs(target)
            with open(os.path.join(target, "SENTINEL"), "w") as fh:
                fh.write("the existing committed fixture")
        orig = harvest._FIXTURES_SAVES
        harvest._FIXTURES_SAVES = out_root
        try:
            harvest.harvest(save, "fx", "fx", force=force,
                            expected_situations=(), keep_parsek=keep_parsek)
        finally:
            harvest._FIXTURES_SAVES = orig
        return target

    def test_keep_parsek_clears_the_quicksave_and_prunes_the_payload(self):
        rp = ("PARSEK_ACTIVE_TREE\r\n{\r\n\tresumeRewindSave = parsek_rw_ab12\r\n"
              "\tname = caf\xe9\r\n\tRECORDING\r\n\t{\r\n"
              "\t\trewindSave = parsek_rw_ab12\r\n\t}\r\n}\r\n")
        target = self._harvest(self._make_recorded_save(rp))
        with open(os.path.join(target, "Parsek", "RewindPoints", "rp_1.sfs"),
                  "rb") as fh:
            got = fh.read()
        want = rp.replace("parsek_rw_ab12", "").encode("latin-1")
        self.assertEqual(want, got, "only the two values may change, byte for byte")
        self.assertFalse(os.path.isdir(os.path.join(target, "Parsek", "Saves")))
        with open(os.path.join(target, "persistent.sfs")) as fh:
            self.assertNotIn("parsek_rw_", fh.read())

    def test_every_file_in_the_directory_is_cleared_not_only_sfs(self):
        # The corpus cell scans every file under RewindPoints, so the harvest does.
        target = self._harvest(self._make_recorded_save(
            "\trewindSave = parsek_rw_ab12\n", rp_name="rp_1.sfs.tmp"))
        with open(os.path.join(target, "Parsek", "RewindPoints", "rp_1.sfs.tmp")) as fh:
            self.assertEqual("\trewindSave = \n", fh.read())

    def test_an_unclearable_quicksave_reference_refuses_before_writing(self):
        save = self._make_recorded_save("\tnote = see parsek_rw_ab12\n")
        out_root = self._tempdir()
        with self.assertRaises(SystemExit) as ctx:
            self._harvest(save, sentinel=True, out_root=out_root)
        self.assertIn("rp_1.sfs:1: note = see parsek_rw_ab12", str(ctx.exception))
        self.assertEqual(["SENTINEL"], os.listdir(os.path.join(out_root, "fx")),
                         "a refusal must leave the existing fixture untouched")

    def test_an_unclearable_persistent_reference_refuses_in_default_mode(self):
        save = self._make_recorded_save(
            "\trewindSave = \n", sfs_tail="\tnote = see parsek_rw_ab12\n")
        with self.assertRaises(SystemExit) as ctx:
            self._harvest(save, keep_parsek=False)
        self.assertIn("persistent.sfs:", str(ctx.exception))
        self.assertIn("note = see parsek_rw_ab12", str(ctx.exception))

    def test_default_mode_ignores_the_pruned_quicksaves(self):
        # Without --keep-parsek the whole Parsek dir is pruned, so an odd
        # reference inside a quicksave never reaches the fixture and is no reason
        # to refuse.
        target = self._harvest(self._make_recorded_save(
            "\tnote = see parsek_rw_ab12\n"), keep_parsek=False)
        self.assertFalse(os.path.isdir(os.path.join(target, "Parsek")))

    def test_force_writes_through_the_refusal(self):
        target = self._harvest(self._make_recorded_save(
            "\tnote = see parsek_rw_ab12\n\trewindSave = parsek_rw_ab12\n"),
            force=True)
        with open(os.path.join(target, "Parsek", "RewindPoints", "rp_1.sfs")) as fh:
            self.assertEqual("\tnote = see parsek_rw_ab12\n\trewindSave = \n",
                             fh.read())

    def test_the_harvest_resets_the_launch_arguments_in_every_written_save(self):
        leaky = EnvLaunchArgsScrubTests.LEAKY
        save = self._make_recorded_save("\trewindSave = \n" + leaky + "\n",
                                        sfs_tail=leaky + "\n")
        target = self._harvest(save)
        for rel in ("persistent.sfs", os.path.join("Parsek", "RewindPoints", "rp_1.sfs")):
            with open(os.path.join(target, rel)) as fh:
                text = fh.read()
            self.assertNotIn("-logFile", text, rel)
            self.assertIn(EnvLaunchArgsScrubTests.BARE, text, rel)

    def test_a_compressed_point_is_decoded_scrubbed_and_recompressed(self):
        # A Re-Fly point stored as `<rpId>.sfs.gz` (RewindFileContainer) carries the
        # same two leaks as a plain one. Read as text it matches nothing, so without
        # the decode the harvest would commit the operator's install path.
        leaky = EnvLaunchArgsScrubTests.LEAKY
        plain = ("GAME\r\n{\r\n" + leaky + "\r\n\tresumeRewindSave = parsek_rw_ab12"
                 "\r\n\tname = caf\xe9\r\n}\r\n")
        save = self._make_recorded_save("\trewindSave = \n")
        rps = os.path.join(save, "Parsek", "RewindPoints")
        with open(os.path.join(rps, "rp_2.sfs.gz"), "wb") as fh:
            fh.write(harvest.encode_point_gzip(plain.encode("latin-1")))
        plain_before = open(os.path.join(rps, "rp_1.sfs"), "rb").read()
        target = self._harvest(save)
        with open(os.path.join(target, "Parsek", "RewindPoints", "rp_2.sfs.gz"),
                  "rb") as fh:
            stored = fh.read()
        self.assertEqual(bytes((0x1F, 0x8B, 0x08, 0x00, 0, 0, 0, 0, 0x00, 0xFF)),
                         stored[:10], "the header RewindFileContainer writes")
        got = gzip.decompress(stored)
        want = (plain.replace("parsek_rw_ab12", "")
                .replace(leaky, EnvLaunchArgsScrubTests.BARE)).encode("latin-1")
        self.assertEqual(want, got, "only the two values may change, byte for byte")
        self.assertEqual(harvest.encode_point_gzip(want), stored, "deterministic")
        with open(os.path.join(target, "Parsek", "RewindPoints", "rp_1.sfs"),
                  "rb") as fh:
            self.assertEqual(plain_before, fh.read(), "the plain point is unchanged")

    def test_an_undecodable_compressed_point_refuses_before_writing(self):
        save = self._make_recorded_save("\trewindSave = \n")
        with open(os.path.join(save, "Parsek", "RewindPoints", "rp_2.sfs.gz"),
                  "wb") as fh:
            fh.write(b"\x1f\x8b\x08\x00truncated")
        out_root = self._tempdir()
        with self.assertRaises(SystemExit) as ctx:
            self._harvest(save, sentinel=True, out_root=out_root, force=True)
        self.assertIn("cannot decode the compressed RewindPoint rp_2.sfs.gz",
                      str(ctx.exception))
        self.assertEqual(["SENTINEL"], os.listdir(os.path.join(out_root, "fx")),
                         "a refusal must leave the existing fixture untouched")


class EnvLaunchArgsScrubTests(unittest.TestCase):
    """The harness launches KSP with `-logFile <instance>/Player.log`, and KSP
    writes the launch command line into every save's `envInfo`, so an unscrubbed
    harvest commits the operator's install path (their home folder) to a public
    repository. The harvest resets the Args; the corpus cell keeps it that way."""

    LEAKY = ("\tenvInfo =  - Environment Info - Win32NT 7FFFFFFFFFFFFFFF  Args: KSP_x64.exe"
             " -logFile C:\\Users\\someone\\automation\\stock-minimal\\Player.log"
             " -screen-fullscreen 0 - ")
    BARE = "\tenvInfo =  - Environment Info - Win32NT 7FFFFFFFFFFFFFFF  Args: KSP_x64.exe  - "

    def test_the_launch_arguments_are_reset_to_the_bare_form(self):
        text, n = harvest.scrub_env_launch_args("GAME\n" + self.LEAKY + "\r\n\tx = 1\n")
        self.assertEqual(1, n)
        self.assertEqual("GAME\n" + self.BARE + "\r\n\tx = 1\n", text)

    def test_an_already_bare_line_is_left_alone(self):
        text, n = harvest.scrub_env_launch_args(self.BARE + "\n")
        self.assertEqual(0, n)
        self.assertEqual(self.BARE + "\n", text)

    def test_no_committed_fixture_carries_a_launch_path(self):
        saves = os.path.join(os.path.dirname(_HERE), "fixtures", "saves")
        offenders = []
        for dirpath, _, filenames in os.walk(saves):
            for fn in filenames:
                # A compressed Re-Fly point (`.sfs.gz`) is scanned decoded.
                if not (fn.endswith(".sfs") or fn.endswith(".sfs.gz")):
                    continue
                path = os.path.join(dirpath, fn)
                with open(path, "rb") as fh:
                    data = fh.read()
                if fn.endswith(".gz"):
                    data = gzip.decompress(data)
                text = data.decode("latin-1")
                for line in text.split("\n"):
                    if "envInfo" in line and "Args:" in line and \
                            line.split("Args:", 1)[1].strip() != "KSP_x64.exe  -".strip():
                        offenders.append(os.path.relpath(path, saves).replace("\\", "/"))
                        break
        self.assertEqual([], sorted(offenders),
                         "a committed save carries KSP's launch arguments in envInfo "
                         "(the harness's -logFile path names the operator's home "
                         "folder); harvest_bdock_station.scrub_env_launch_args resets them")
