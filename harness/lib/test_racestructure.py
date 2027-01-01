"""Cells for racestructure (multiplayer plan T-21): whether what a player shared holds together.

The folders are ones the C# writers made: the golden race of the format tests with the save it
was shared from, and the races of ``fixtures/race`` (``RaceFolderBuilderTests`` holds those to
what today's writers make). A clean one passes every window; then one thing is spoiled at a time
and exactly the facets it is about red. A window over nothing reds too.

Runnable with the stdlib runner only::

    python -m unittest discover -s harness/lib
"""

import os
import re
import unittest

import raceparse as rp
import racestructure as rs

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
CORE = os.path.join(REPO, "Source", "Parsek", "RaceCore")
GOLDEN = os.path.join(REPO, "Source", "Parsek.Tests", "Fixtures", "FormatGolden", "v5")
FIXTURES = os.path.join(REPO, "harness", "fixtures", "race")

VERA = "p_d97b2b29bc9c4d5b8abc438a748281a8"
HOME = "players/%s/" % VERA
FIRST, SECOND = "standings/000001.pstd", "standings/000002.pstd"
# What the golden race holds: two whole standings, the second linked to the first.
WHOLE = {"standings": 2, "latestSeq": 2, "latestComplete": 2, "links": 1, "cutFlights": 0,
         "behind": 0, "brokenLinks": 0, "gaps": 0, "unusable": 0, "missingFiles": 0, "changedFiles": 0,
         "mirrorDiffs": 0}


def read(path):
    files, problems = rp.read_save_tree(path, skip_race=False)
    assert not problems and files, (path, problems)
    return files


def edit(data, old, new):
    """A standing whose text was changed by somebody who proved it again."""
    text = data[:data.rindex(rs.PROOF_LINE_PREFIX)]
    assert old in text, old
    return rs.with_proof(text.replace(old, new, 1))


class _Base(unittest.TestCase):
    def setUp(self):
        self.own = {p[len(HOME):]: d for p, d in read(os.path.join(GOLDEN, "shared")).items()
                    if p.startswith(HOME)}

    def judge(self, row, own=None, mirror=None, gating=True, **more):
        """The golden player's folder against one row. The own copy is the same as the folder
        unless ``mirror`` says otherwise."""
        own = self.own if own is None else own
        mirrors = [rs.MirrorInput("save", VERA, own if mirror is None else mirror)]
        block = {"structure": {"gating": gating, "player": [dict(row, slot=0)]}}
        self.assertEqual([], rs.validate(block["structure"], "x"))
        return rs.evaluate(block, {HOME + p: d for p, d in own.items()}, mirrors=mirrors, **more)

    def red(self, result):
        return {m.split(":")[0].split(" ")[0].rsplit(".", 1)[1] for m in result.mismatches}


class CleanFolderTests(_Base):
    def test_the_golden_race_and_the_save_it_was_shared_from(self):
        mirror = read(os.path.join(GOLDEN, "Parsek", "Race", "own"))
        self.assertIn("index.cfg", mirror)      # only the save has it, and it is no difference
        result = self.judge(WHOLE, mirror=mirror)
        self.assertEqual((rs.STATUS_PASS, ()), (result.status, result.mismatches))
        (vera,) = result.players
        self.assertEqual((VERA, 0, dict(WHOLE, supersededShared=0)),
                         (vera.player, vera.slot, vera.values))
        self.assertEqual({"supersededShared"}, {f for f, n in vera.read.items() if n == 0})

    def test_every_committed_race_is_what_its_readme_says(self):
        # (slot, standings, latestSeq, latestComplete, links, behind, brokenLinks, unusable)
        want = {
            # Two have joined and nobody has shared a flight.
            # Ana has flown once, Bob not yet.
            "campaign-noretakes": [(0, 1, 1, 1, 0, 0, 0, 0), (2, 0, 0, 0, 0, 0, 0, 0)],
            # Bob has flown three times, Ana not yet.
            "campaign-rival": [(0, 0, 0, 0, 0, 0, 0, 0), (2, 3, 3, 3, 2, 0, 0, 0)],
            # Bob has flown once and chose another stage after the end.
            "campaign-rival-goes-on": [(0, 0, 0, 0, 0, 0, 0, 0), (2, 2, 2, 2, 1, 0, 0, 0)],
            "campaign-start": [(0, 0, 0, 0, 0, 0, 0, 0), (2, 0, 0, 0, 0, 0, 0, 0)],
            "enddate-between": [(0, 1, 1, 1, 0, 0, 0, 0), (1, 2, 2, 2, 1, 0, 0, 0)],
            # Flown in a game (RCA-1): Ana shared three times, Bob has joined.
            "flown-orbit": [(0, 3, 3, 3, 2, 0, 0, 0), (2, 0, 0, 0, 0, 0, 0, 0)],
            "friend-duna-loop": [(0, 1, 1, 1, 0, 0, 0, 0)],
            "friend-loops": [(0, 2, 2, 2, 1, 0, 0, 0)],
            "friend-mun-loop": [(0, 1, 1, 1, 0, 0, 0, 0)],
            "friend-mun-station-loop": [(0, 1, 1, 1, 0, 0, 0, 0)],
            "friend-nearby": [(0, 0, 0, 0, 0, 0, 0, 0), (1, 2, 2, 2, 1, 0, 0, 0)],
            "friend-station-loop": [(0, 1, 1, 1, 0, 0, 0, 0)],
            "friend-supply-route": [(0, 3, 3, 3, 2, 0, 0, 0)],
            "friend-supply-route-paused": [(0, 4, 4, 4, 3, 0, 0, 0)],
            "rival-base-route": [(0, 1, 1, 1, 0, 0, 0, 0)],
            "rival-circling-route": [(0, 1, 1, 1, 0, 0, 0, 0)],
            "rival-pushed-station-loop": [(0, 1, 1, 1, 0, 0, 0, 0)],
            "rival-hurrying-loop": [(0, 1, 1, 1, 0, 0, 0, 0)],
            "rival-led-in-route": [(0, 1, 1, 1, 0, 0, 0, 0)],
            "rival-long-stay": [(0, 1, 1, 1, 0, 0, 0, 0)],
            "rival-pauses": [(0, 0, 0, 0, 0, 0, 0, 0), (1, 1, 1, 1, 0, 0, 0, 0)],
            "rival-tour-route": [(0, 1, 1, 1, 0, 0, 0, 0)],
            "holder-gen1": [(0, 1, 1, 1, 0, 0, 0, 0), (1, 1, 1, 1, 0, 0, 0, 0)],
            "holder-gen2": [(0, 1, 1, 1, 0, 0, 0, 0), (1, 2, 2, 2, 1, 0, 0, 0)],
            "holder-gen3": [(0, 1, 1, 1, 0, 0, 0, 0), (1, 3, 3, 3, 2, 0, 0, 0)],
            "noretakes-seen-first": [(0, 1, 1, 1, 0, 0, 0, 0), (1, 2, 2, 2, 1, 0, 0, 0)],
            "pair-handshake": [],
            "rival-station": [(0, 3, 3, 3, 2, 0, 0, 0)],
            "science-start": [(0, 0, 0, 0, 0, 0, 0, 0)],
            # Cora's first share is gone: her one gap.
            "scoring-marks": [(0, 2, 2, 2, 1, 0, 0, 0), (1, 3, 3, 3, 2, 0, 0, 0),
                              (2, 1, 2, 2, 0, 0, 0, 0)],
            "thirty-loops": [(0, 1, 1, 1, 0, 0, 0, 0), (1, 1, 1, 1, 0, 0, 0, 0), (2, 1, 1, 1, 0, 0, 0, 0)],
            "three-fleets": [(0, 1, 1, 1, 0, 0, 0, 0), (1, 1, 1, 1, 0, 0, 0, 0), (2, 1, 1, 1, 0, 0, 0, 0)],
            "three-rivals": [(0, 2, 2, 2, 1, 0, 0, 0), (1, 2, 2, 2, 1, 0, 0, 0),
                             (2, 3, 3, 3, 2, 0, 0, 0)],
            # Ada's conflict copies are no part of the exchange. Bela's newest is half there.
            # Cora's third names a second that was changed since, and has a newer format.
            "three-rivals-faults": [(0, 2, 2, 2, 1, 0, 0, 0), (1, 1, 2, 1, 0, 1, 0, 1),
                                    (2, 2, 3, 2, 1, 1, 1, 1)],
            "weeks-away": [(0, 0, 0, 0, 0, 0, 0, 0), (2, 10, 10, 10, 9, 0, 0, 0),
                           (1, 10, 10, 10, 9, 0, 0, 0), (3, 10, 10, 10, 9, 0, 0, 0)],
        }
        self.assertEqual(sorted(want), sorted(n for n in os.listdir(FIXTURES)
                                              if os.path.isdir(os.path.join(FIXTURES, n))))
        keys = ("standings", "latestSeq", "latestComplete", "links", "behind", "brokenLinks",
                "unusable")
        for name, rows in want.items():
            with self.subTest(race=name):
                players = rs.measure(read(os.path.join(FIXTURES, name)))
                self.assertEqual(rows, [(p.slot,) + tuple(p.values[k] for k in keys)
                                        for p in players])
                for player in players:
                    gap = int((name, player.slot) == ("scoring-marks", 2))
                    self.assertEqual(player.values["standings"] > 0,
                                     player.read["changedFiles"] > 0)
                    self.assertEqual((gap, 0, 0), tuple(player.values[k] for k in (
                        "gaps", "missingFiles", "changedFiles")), player.faults)


class SpoiledFolderTests(_Base):
    """One thing is spoiled, and exactly the facets it is about red."""

    def spoil(self, want, change, mirror=None, row=None):
        own = dict(self.own)
        change(own)
        result = self.judge(row or WHOLE, own, mirror)
        self.assertEqual((rs.STATUS_FAIL, want), (result.status, self.red(result)),
                         result.mismatches)
        # The same finding, unarmed, is only a report.
        report = self.judge(row or WHOLE, own, mirror, gating=False)
        self.assertEqual((rs.STATUS_REPORT, result.mismatches), (report.status, report.mismatches))
        return " | ".join(result.mismatches)

    def set(self, path, old, new):
        return lambda own: own.update({path: edit(own[path], old, new)})

    def test_a_standing_that_is_half_there(self):
        text = self.spoil({"standings", "latestComplete", "links", "behind", "unusable",
                           "brokenLinks"},
                          lambda own: own.update({SECOND: own[SECOND][:-90]}))
        self.assertIn("000002.pstd: still-arriving", text)
        # With one standing left, no link is there to be broken.
        self.assertIn("brokenLinks: nothing to read", text)

    def test_the_newest_standing_is_gone(self):
        self.spoil({"standings", "latestSeq", "latestComplete", "links", "brokenLinks"},
                   lambda own: own.pop(SECOND))

    def test_an_older_standing_was_changed(self):
        text = self.spoil({"links", "brokenLinks"}, self.set(FIRST, b"seq = 1", b"seq = 1 "))
        self.assertIn("000002.pstd names 000001.pstd with other bytes", text)

    def test_a_chain_that_starts_again(self):
        def change(own):
            lines = own[SECOND][:own[SECOND].rindex(rs.PROOF_LINE_PREFIX)].splitlines(True)
            own[SECOND] = rs.with_proof(b"".join(l for l in lines if b"prev" not in l))
        self.assertIn("names none before it", self.spoil({"links", "brokenLinks"}, change))

    def test_a_chain_that_forks(self):
        def change(own):
            own["standings/000003.pstd"] = edit(own[SECOND], b"seq = 2", b"seq = 3")
        text = self.spoil({"brokenLinks"}, change, row=dict(
            WHOLE, standings=3, latestSeq=3, latestComplete=3))
        self.assertIn("000002.pstd is between them", text)

    def test_a_number_that_is_missing(self):
        text = self.spoil({"standings", "links", "gaps", "brokenLinks"},
                          lambda own: own.pop(FIRST))
        self.assertIn("gaps 1 != 0 (1 to 1)", text)

    def test_a_payload_file_that_is_missing(self):
        prec = next(p for p in self.own if p.endswith(".prec"))
        text = self.spoil({"latestComplete", "behind", "missingFiles"},
                          lambda own: own.pop(prec))
        self.assertIn(prec, text)

    def test_a_file_with_other_bytes(self):
        for suffix in (".prec", "_ghost.craft", ".cfg"):
            with self.subTest(suffix=suffix):
                path = next(p for p in self.own if p.startswith("payload/") and p.endswith(suffix))
                text = self.spoil({"changedFiles"},
                                  lambda own: own.update({path: own[path] + b"\n"}))
                self.assertIn("%s: not the bytes its name says" % path, text)

    def test_a_file_whose_name_is_right_and_whose_proof_is_not(self):
        # Two files can share the 64 bits of a name; the 256 of the proof tell them apart.
        tree = next(p for p in self.own if p.startswith("payload/trees/"))
        old = rs.proof_hash(self.own[tree]).encode()
        text = self.spoil({"changedFiles"}, lambda own: [
            own.update({p: edit(own[p], old, b"0" * 64)}) for p in (FIRST, SECOND)
            if old in own[p]] and self._relink(own))
        self.assertIn("%s: not the bytes its proof says" % tree, text)

    def _relink(self, own):
        second = own[SECOND]
        old = re.search(rb"prevHash = ([0-9a-f]{64})", second).group(1)
        own[SECOND] = edit(second, old, rs.proof_hash(own[FIRST]).encode())

    def test_a_recording_whose_tree_file_proves_other_bytes(self):
        """The proof of a trajectory stands in the tree file, not in the standing."""
        tree = next(p for p in self.own if p.startswith("payload/trees/"))
        row = re.search(rb"prec = ([0-9a-f]{64})", self.own[tree])
        for name, spoiled in (("proof", self.own[tree].replace(row.group(1), b"0" * 64)),
                              ("none", self.own[tree].replace(b"PROOFS", b"PROOFZ"))):
            with self.subTest(name=name):
                new = re.sub(r"\.[0-9a-f]{16}\.", ".%s." % rs.name_hash(spoiled), tree)

                def change(own):
                    own[new] = spoiled
                    del own[tree]
                    for path in (FIRST, SECOND):
                        text = own[path]
                        for a, b in ((tree.split(".")[1], rs.name_hash(spoiled)),
                                     (rs.proof_hash(self.own[tree]), rs.proof_hash(spoiled))):
                            if a.encode() in text:
                                text = edit(text, a.encode(), b.encode())
                        own[path] = text
                    self._relink(own)
                text = self.spoil({"changedFiles"}, change)
                self.assertIn("proof", text)

    def test_what_the_game_refuses_is_unusable(self):
        for old, new, reason in (
                (b"raceFormat = 1", b"raceFormat = 2", "format-newer"),
                (b"seq = 2", b"seq = 3", "other-seq"),
                (VERA.encode(), b"p_" + b"0" * 32, "other-player"),
                (b"frontierUT = ", b"frontierUT = NaN", "frontierUT"),
                (b"siteSlot = 0", b"siteSlot = 4", "bad-value:siteSlot"),
                (b"prevSeq = 1", b"prevSeq = 2", "bad-value:prevSeq"),
                (b"prevSeq = 1", b"other = 1", "bad-value:prevHash"),
                (b"startUT = ", b"startAt = ", "missing:startUT")):
            with self.subTest(new=new):
                own = dict(self.own)
                self.set(SECOND, old, new)(own)
                result = self.judge({"unusable": 0}, own)
                self.assertEqual(rs.STATUS_FAIL, result.status)
                self.assertIn(reason, result.mismatches[0])

    def test_a_number_no_game_gave_out_is_unusable_and_leaves_no_gap(self):
        self.spoil({"unusable"}, lambda own: own.update(
            {"standings/999999999.pstd": edit(own[SECOND], b"seq = 2", b"seq = 999999999")}))

    def test_the_own_copy_says_something_else(self):
        prec = next(p for p in self.own if p.endswith(".prec"))
        for name, path, data in (("changed standing", SECOND, self.own[SECOND] + b"\n"),
                                 ("standing not shared", "standings/000003.pstd", b"x"),
                                 ("standing not kept", SECOND, None),
                                 ("join record", "player.cfg", b"x"),
                                 ("payload", prec, b"x")):
            with self.subTest(name=name):
                mirror = dict(self.own)
                if data is None:
                    del mirror[path]
                else:
                    mirror[path] = data
                text = self.spoil({"mirrorDiffs"}, lambda own: None, mirror=mirror)
                self.assertIn(path, text)

    def test_the_own_copy_may_drop_payload_and_hold_an_unsent_leftover(self):
        prec = next(p for p in self.own if p.endswith(".prec"))
        mirror = dict(self.own)
        del mirror[prec]
        mirror["payload/flown.0123456789abcdef.prec"] = b"named by no standing"
        mirror["standings/000003.pstd.tmp"] = b"half"
        self.assertEqual(rs.STATUS_PASS, self.judge(WHOLE, mirror=mirror).status)
        # A file a standing names is owed to the folder.
        shared = dict(self.own)
        del shared[prec]
        result = self.judge({"mirrorDiffs": 0}, shared, mirror=self.own)
        self.assertIn("%s is only in the save's own copy" % prec, result.mismatches[0])


class NothingToReadTests(_Base):
    """A window that found nothing to read is red, whatever number it asks for."""

    def test_every_fault_facet(self):
        nothing = {
            "behind": {"player.cfg"}, "gaps": {"player.cfg"}, "unusable": {"player.cfg"},
            "brokenLinks": {"player.cfg", FIRST},
            "missingFiles": {"player.cfg"},
            "changedFiles": {"player.cfg", FIRST, SECOND},
        }
        self.assertEqual(set(rs.FAULT_FACETS) - {"mirrorDiffs", "supersededShared"},
                         set(nothing))
        for facet, kept in nothing.items():
            with self.subTest(facet=facet):
                self.assertEqual(rs.STATUS_PASS, self.judge({facet: 0}).status)
                for window in (0, {"max": 9}):
                    result = self.judge({facet: window}, {p: self.own[p] for p in kept})
                    self.assertEqual(rs.STATUS_FAIL, result.status)
                    self.assertIn("%s: nothing to read (no " % facet, result.mismatches[0])

    def test_no_save_of_the_player_leaves_no_own_copy_to_compare(self):
        for mirrors in ((), (rs.MirrorInput("save", "p_" + "0" * 32, self.own),),
                        (rs.MirrorInput("save", VERA, {}),)):
            result = rs.evaluate(
                {"structure": {"gating": True, "player": [{"slot": 0, "mirrorDiffs": 0}]}},
                {HOME + p: d for p, d in self.own.items()}, mirrors=mirrors)
            self.assertEqual(rs.STATUS_FAIL, result.status)
            self.assertIn("mirrorDiffs: nothing to read", result.mismatches[0])

    def test_every_count_facet(self):
        joined = {"player.cfg": self.own["player.cfg"]}
        for facet in rs.COUNT_FACETS:
            with self.subTest(facet=facet):
                self.assertEqual(rs.STATUS_FAIL, self.judge({facet: {"max": 9}}, joined).status)
                # A lane whose player has shared nothing yet says so.
                self.assertEqual(rs.STATUS_PASS, self.judge({facet: 0}, joined).status)

    def test_a_slot_nobody_has_and_one_two_players_have(self):
        folder = read(os.path.join(FIXTURES, "holder-gen1"))
        block = {"structure": {"gating": True, "player": [{"slot": 3, "gaps": 0}]}}
        self.assertIn("slot3: nothing to read (no player has it)",
                      rs.evaluate(block, folder).mismatches[0])
        ada = "players/p_" + "1" * 32 + "/"
        twin = {p.replace("1" * 32, "9" * 32): d.replace(b"1" * 32, b"9" * 32)
                for p, d in folder.items() if p.startswith(ada + "player")}
        block["structure"]["player"][0]["slot"] = 0
        self.assertIn("2 players say it is theirs",
                      rs.evaluate(block, dict(folder, **twin)).mismatches[0])
        del folder[ada + "player.cfg"], folder[ada + FIRST]
        self.assertIn("no slot can be read of " + ada[8:-1],
                      rs.evaluate(block, folder).mismatches[0])

    def test_the_player_count(self):
        folder = read(os.path.join(FIXTURES, "three-rivals"))
        for window, files, want in ((3, folder, rs.STATUS_PASS), (2, folder, rs.STATUS_FAIL),
                                    ({"max": 4}, {}, rs.STATUS_FAIL), (0, {}, rs.STATUS_PASS)):
            block = {"structure": {"gating": True, "players": window}}
            self.assertEqual(want, rs.evaluate(block, files).status, (window, len(files)))

    def test_what_could_not_be_read_is_no_verdict_on_the_race(self):
        block = {"structure": {"gating": True, "player": [{"slot": 0, "mirrorDiffs": 0}]}}
        unread = rs.evaluate(block, None, ["cannot read x"])
        self.assertEqual((rs.STATUS_ERROR, ("race folder: cannot read x",)),
                         (unread.status, unread.errors))
        folder = {HOME + p: d for p, d in self.own.items()}
        lost = rs.evaluate(block, folder, unread_saves=["race-b"])
        self.assertEqual((rs.STATUS_ERROR, ()), (lost.status, lost.mismatches))
        self.assertIn("race-b", lost.errors[0])
        # A difference in a save that did read is a finding whatever happened to the other.
        found = rs.evaluate(block, folder, unread_saves=["race-b"],
                            mirrors=[rs.MirrorInput("race-a", VERA, {"player.cfg": b"x"})])
        self.assertEqual(rs.STATUS_FAIL, found.status)
        # Only the own copy is read from a save.
        block["structure"]["player"][0] = {"slot": 0, "links": 1}
        self.assertEqual(rs.STATUS_PASS,
                         rs.evaluate(block, folder, unread_saves=["race-b"]).status)


class SaveAndDatesTests(_Base):
    """What the newest standing says, against the save's Re-Flys and by achievement (T-55)."""

    def _judge(self, row, superseded=(), own=None):
        own = self.own if own is None else own
        return rs.evaluate({"structure": {"gating": True, "player": [dict(row, slot=0)]}},
                           {HOME + p: d for p, d in own.items()},
                           mirrors=[rs.MirrorInput("save", VERA, own, tuple(superseded))])

    def _newest(self):
        return rs.read_standing(self.own[SECOND], VERA, 2)[0]

    def test_a_flight_that_was_replaced_is_not_in_the_newest_share(self):
        shared = self._newest().recordings[0][0]
        self.assertEqual(rs.STATUS_PASS, self._judge({"supersededShared": 0}, ["gone"]).status)
        bad = self._judge({"supersededShared": 0}, ["gone", shared])
        self.assertEqual(rs.STATUS_FAIL, bad.status)
        self.assertIn(shared, bad.mismatches[0])

    def test_a_save_without_a_refly_and_a_player_without_a_share_say_nothing(self):
        joined = {"player.cfg": self.own["player.cfg"]}
        for result in (self._judge({"supersededShared": 0}),
                       self._judge({"supersededShared": 0}, ["gone"], joined)):
            self.assertEqual(rs.STATUS_FAIL, result.status)
            self.assertIn("nothing to read (no recording a Re-Fly replaced", result.mismatches[0])

    def test_a_flight_that_was_cut_ends_earlier_in_the_newest_share(self):
        rec, end = next((r, e) for r, e in self._newest().ends.items()
                        if r in rs.read_standing(self.own[FIRST], VERA, 1)[0].ends)
        text = self.own[SECOND]
        said = re.search(rb"id = %s\b[^}]*?endUT = \S+" % rec.encode("ascii"), text).group(0)
        for moved, cut in ((-1, 1), (0, 0), (1, 0)):
            now = said[:said.rindex(b" ") + 1] + repr(end + moved).encode("ascii")
            own = dict(self.own, **{SECOND: edit(text, said, now)})
            self.assertEqual(rs.STATUS_PASS, self._judge({"cutFlights": cut}, own=own).status)
            self.assertEqual(rs.STATUS_FAIL, self._judge({"cutFlights": 1 - cut}, own=own).status)
        # Whole beside the Re-Fly, or gone with it: nothing was cut, and a lane that says so is red.
        self.assertIn("cutFlights: nothing to read (0", self._judge({"cutFlights": 1}).mismatches[0])

    @staticmethod
    def twice(folder):
        """The newest standing with its first date written twice, as the reader answers for it."""
        path = max(p for p in folder if "/standings/" in p)
        text = folder[path].decode("utf-8")
        row = re.search(r"\t*M\s*\{[^}]*\}\s*?\n", text).group(0)
        lines = text.replace(row, row + row).splitlines(True)
        body = "".join(lines[:-1]).encode("utf-8")
        player, seq = path.split("/")[1], int(path.split("/")[-1].split(".")[0])
        return rs.read_standing(rs.with_proof(body), player, seq)

    def test_the_dates_of_an_achievement(self):
        folder = read(os.path.join(FIXTURES, "rival-station"))

        def judge(dates, files=folder):
            return rs.evaluate({"structure": {"gating": True, "player": [
                {"slot": 0, "milestoneDates": dates}]}}, files)

        flown = {"Kerbin/Orbit": 1, "Mun/FlagPlant": 1, "Mun/Flyby": 1, "Mun/Landing": 1}
        self.assertEqual(flown, rs.measure(folder)[0].dates)
        self.assertEqual(rs.STATUS_PASS, judge(dict(flown, **{"Minmus/Flyby": 0})).status)
        for window in (2, {"min": 2}, 0):
            self.assertEqual(rs.STATUS_FAIL, judge({"Mun/Flyby": window}).status)
        self.assertEqual((None, "duplicate:M"), self.twice(folder))
        joined = {p: d for p, d in folder.items() if "/standings/" not in p}
        for result in (judge({"Minmus/Flyby": {"max": 3}}), judge({"Mun/Flyby": 0}, joined)):
            self.assertEqual(rs.STATUS_FAIL, result.status)
            self.assertIn("nothing to read (0)", result.mismatches[0])


class SpecBlockTests(unittest.TestCase):
    def test_a_whole_block(self):
        self.assertEqual([], rs.validate({"gating": True, "players": 2, "player": [
            dict(WHOLE, slot=0), {"slot": 1, "latestSeq": {"min": 2, "max": 4}}]}, "x"))

    def test_what_is_refused(self):
        row = {"slot": 0, "gaps": 0}
        for block, needle in (
                ("on", "must be a table"),
                ({"gating": True}, "asserts nothing"),
                ({"player": []}, "asserts nothing"),
                ({"gating": "yes", "players": 1}, "must be a bool"),
                ({"players": -1}, "must be >= 0"),
                ({"players": 1, "chain": 0}, "unknown key 'chain'"),
                ({"player": row}, "must be rows"),
                ({"player": [{"gaps": 0}]}, "must be a site slot"),
                ({"player": [{"slot": 4, "gaps": 0}]}, "must be a site slot"),
                ({"player": [{"slot": True, "gaps": 0}]}, "must be a site slot"),
                ({"player": [row, row]}, "a second row for slot 0"),
                ({"player": [{"slot": 0}]}, "asserts nothing"),
                ({"player": [{"slot": 0, "gap": 0}]}, "unknown key 'gap'"),
                ({"player": [{"slot": 0, "gaps": {}}]}, "empty window"),
                ({"player": [{"slot": 0, "milestoneDates": 2}]}, "must be a table of achievements"),
                ({"player": [{"slot": 0, "milestoneDates": {"X": -1}}]}, "must be >= 0"),
                ({"gating": True, "player": [{"slot": 0, "milestoneDates": {"X": {"min": 0}}}]},
                 "can never red"),
                ({"gating": True, "players": {"min": 0}}, "can never red"),
                ({"gating": True, "player": [{"slot": 0, "behind": {"min": 0}}]},
                 "can never red")):
            with self.subTest(block=block):
                errors = rs.validate(block, "x")
                self.assertTrue(any(needle in e for e in errors), errors)
        self.assertEqual([], rs.validate({"players": {"min": 0}}, "x"))


class RaceSourceSyncTests(unittest.TestCase):
    """Reads OUTSIDE harness/: the names and limits of the C# readers this reader follows."""

    def _source(self, name):
        path = os.path.join(CORE, name)
        self.assertTrue(os.path.isfile(path), "the reader moved: %s" % path)
        with open(path, encoding="utf-8-sig") as fh:
            return fh.read()

    def test_the_names_of_a_standing(self):
        text = "".join(map(self._source, ("StandingCodec.cs", "RaceManifest.cs", "RaceLink.cs",
                                          "RaceTreeFile.cs")))
        names = set(re.findall(r'const string (?:Key|Node)\w+\s*=\s*"([^"]*)"', text))
        with open(rs.__file__, encoding="utf-8") as fh:
            reader = fh.read()
        used = set(re.findall(r'(?:_text|_int|_number|_match|_rows)\((?:node|row|look|standing|'
                              r'tree\.root|parsed\.root), "(\w+)"', reader))
        used |= set(re.findall(r'(?:\.first|\.value)\("(\w+)"\)', reader))
        used |= {row for _, row in re.findall(r'_rows\([\w.]+, "(\w+)", "(\w+)"\)', reader)}
        self.assertGreater(len(used), 25, used)
        self.assertEqual(set(), used - names)

    def test_the_limits(self):
        for name, pattern, value in (
                ("RaceFormat.cs", r"const int Current\s*=\s*(\d+)", rs.RACE_FORMAT),
                ("RaceFileNames.cs", r"const int MaxSeq\s*=\s*(\d+)", rs.MAX_SEQ),
                ("RaceLink.cs", r"const int MaxSiteSlot\s*=\s*(\d+)", rs.SLOT_COUNT - 1),
                ("OwnMirror.cs", r"const int MaxSeqStep\s*=\s*(\d+)", rs.MAX_SEQ_STEP),
                ("RaceLookTable.cs", r"const int LookCount\s*=\s*(\d+)", rs.SLOT_COUNT),
                ("StandingCodec.Write.cs", r'ProofLinePrefix\s*=\s*"([^"]+)"',
                 rs.PROOF_LINE_PREFIX.decode())):
            with self.subTest(name=name):
                found = re.findall(pattern, self._source(name))
                self.assertEqual([str(value)], found)


if __name__ == "__main__":
    unittest.main()
