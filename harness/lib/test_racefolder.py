"""Cells for racefolder (multiplayer plan T-38): what a shared race folder may hold.

Three kinds of proof. The golden folder that the C# writers wrote is clean, and the files of
the save it was shared FROM are not. Each leak class is planted alone into a clean folder and
reds under its own name. The lists of allowed keys are read back out of the C# writers.

Runnable with the stdlib runner only::

    python -m unittest discover -s harness/lib
"""

import glob
import os
import re
import struct
import unittest
import zlib

import racefolder as rf
import raceparse as rp
import saveparse

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
SOURCE = os.path.join(REPO, "Source", "Parsek")
GOLDEN = os.path.join(REPO, "Source", "Parsek.Tests", "Fixtures", "FormatGolden")

ANA = "p_" + "a1" * 16
BOB = "p_" + "b2" * 16
FLIGHT = "c3" * 16
MISSION = "d4" * 16
BOBS_FLIGHT = "e5" * 16
BOBS_MISSION = "f6" * 16
HASH = "0123456789abcdef"


# ----- writers of small whole files, in the layouts of the C# ones -----


def _string(text: str) -> bytes:
    raw = text.encode("utf-8")
    assert len(raw) < 128
    return bytes([len(raw)]) + raw


def points(funds=(0.0, 0.0), science=0.0, reputation=0.0) -> bytes:
    """One point list. ``funds`` that differ make a stored column, one value a constant one."""
    n = len(funds)
    constant_funds = len(set(funds)) == 1
    mask = 0x3F if constant_funds else 0x3F & ~2
    out = struct.pack("<iB", n, mask) + struct.pack("<i", 0)
    if constant_funds:
        out += struct.pack("<d", funds[0])
    out += struct.pack("<ffdB", science, reputation, float("nan"), 0)
    out += b"\x07" * (n * (4 * 8 + 7 * 4))
    if not constant_funds:
        values = [struct.pack("<d", f) for f in funds]
        out += bytes(v[plane] for plane in range(8) for v in values)
    return out


NO_POINTS = struct.pack("<i", 0)


def trajectory(recording_id=FLIGHT, layout=2, counter=0, flat=None, frames=NO_POINTS,
               body_fixed=NO_POINTS, strings=("Kerbin",), flags=(), events=(),
               tail=b"", crc_off=0) -> bytes:
    """A whole layout-2 trajectory; ``flags`` are (site, by, text) and ``events`` (type, note)."""
    table = list(strings) + [s for flag in flags for s in flag] \
        + [note for _, note in events if note is not None]
    body = struct.pack("<i", len(table)) + b"".join(_string(s) for s in table)
    body += points() if flat is None else flat
    body += struct.pack("<i", 1) + b"\0" * 105                    # one orbit segment
    body += struct.pack("<i", 1) + b"\0" * 28                     # one part event
    body += struct.pack("<i", len(flags))
    for site, by, text in flags:
        body += struct.pack("<diiii", 5.0, table.index(site), table.index(by), table.index(text), 0)
        body += b"\0" * 44
    body += struct.pack("<i", len(events))
    for kind, note in events:
        body += struct.pack("<dii", 6.0, kind, -1 if note is None else table.index(note))
    body += struct.pack("<i", 1) + b"\0" * 53 + frames + body_fixed + struct.pack("<i", 0) + tail
    comp = zlib.compressobj(9, zlib.DEFLATED, -15)
    packed = comp.compress(body) + comp.flush()
    crc = zlib.crc32(body, zlib.crc32(b"\0")) ^ crc_off
    return (b"PSK0" + struct.pack("<iii", layout, 4, counter) + _string(recording_id)
            + struct.pack("<BBiiI", 0, 1, len(body), len(packed), crc) + packed)


def ghost(part="", module="", vessel="") -> bytes:
    text = ("SNAPSHOT_SIDECAR\n{\n\tVESSEL\n\t{\n\t\ttype = Ship\n%s\t\tPART\n\t\t{\n"
            "\t\t\tname = mk1pod.v2\n%s\t\t\tMODULE\n\t\t\t{\n\t\t\t\tname = ModuleCommand\n%s"
            "\t\t\t}\n\t\t}\n\t}\n}\n" % (vessel, part, module)).encode("utf-8")
    comp = zlib.compressobj(9, zlib.DEFLATED, -15)
    packed = comp.compress(text) + comp.flush()
    return (rp.SNAPSHOT_MAGIC + struct.pack("<ii", 0, 4) + bytes([1])
            + struct.pack("<iiI", len(text), len(packed), 0) + packed)


def standing(player=ANA, flight=FLIGHT, mission=MISSION, vessel="Kerbal X", extra="") -> bytes:
    text = ("STANDING\n{\n\traceFormat = 1\n\tseq = 1\n\tplayerId = %s\n%s"
            "\tLOOK\n\t{\n\t\tdisplayName = Ana\n\t}\n"
            "\tRECORDINGS\n\t{\n\t\tREC\n\t\t{\n\t\t\tid = %s\n\t\t\ttree = %s\n\t\t}\n\t}\n"
            "\tNAMES\n\t{\n\t\tVESSEL\n\t\t{\n\t\t\tid = %s\n\t\t\tname = %s\n\t\t}\n\t}\n}\n"
            % (player, extra, flight, mission, flight, vessel))
    return ("%s// parsek-proof %d %s\n" % (text, len(text), "0" * 64)).encode("utf-8")


def tree(mission=MISSION, flight=FLIGHT, name="Kerbal X") -> bytes:
    return ("RECORDING_TREE\n{\n\tid = %s\n\ttreeName = %s\n\tRECORDING\n\t{\n"
            "\t\trecordingId = %s\n\t\tvesselName = %s\n\t}\n}\nPROOFS\n{\n\tP\n\t{\n"
            "\t\tid = %s\n\t}\n}\n" % (mission, name, flight, name, flight)).encode("utf-8")


def player_file(player: str, name: str) -> bytes:
    return ("raceFormat = 1\nraceId = race_1\nplayerId = %s\ndisplayName = %s\nkind = HUMAN\n"
            "look = 0\nsiteSlot = 0\njoinedRealTime = 2026-12-22T18:30:05Z\n"
            % (player, name)).encode("utf-8")


RACE_FILE = (b"raceFormat = 1\r\nraceId = race_1\r\nname = Mun or Bust\r\nparsekVersion = 1.0.3\r\n"
             b"DIFFICULTY\r\n{\r\n\tStartingFunds = 25000\r\n\tStartingScience = 0\r\n}\r\n"
             b"MOD_LIST\r\n{\r\n\tMOD\r\n\t{\r\n\t\tid = Parsek\r\n\t\tversion = 1.0.3.0\r\n\t}\r\n}\r\n")

ANA_RECORD = "players/%s/player.cfg" % ANA
ANA_STANDING = "players/%s/standings/000001.pstd" % ANA
ANA_PREC = "players/%s/payload/%s.%s.prec" % (ANA, FLIGHT, HASH)
ANA_GHOST = "players/%s/payload/%s.%s_ghost.craft" % (ANA, FLIGHT, HASH)
ANA_TREE = "players/%s/payload/trees/%s.%s.cfg" % (ANA, MISSION, HASH)


def folder(first=ANA, second=BOB, flight=FLIGHT, mission=MISSION, second_flight=BOBS_FLIGHT,
           second_mission=BOBS_MISSION) -> dict:
    """A clean race of two players who shared one flight each."""
    files = {"race.cfg": RACE_FILE}
    for player, name, rec, trip in ((first, "Ana", flight, mission),
                                    (second, "Bob", second_flight, second_mission)):
        home = "players/%s/" % player
        files[home + "player.cfg"] = player_file(player, name)
        files[home + "standings/000001.pstd"] = standing(player, rec, trip)
        files[home + "payload/%s.%s.prec" % (rec, HASH)] = trajectory(rec)
        files[home + "payload/%s.%s_ghost.craft" % (rec, HASH)] = ghost()
        files[home + "payload/trees/%s.%s.cfg" % (trip, HASH)] = tree(trip, rec)
    return files


def facts(name="fresh-career-a", player=ANA, kerbals=("Jebediah Kerman", "Verhat Kerman"),
          committed=(FLIGHT, MISSION), uncommitted=()) -> rf.SaveFacts:
    return rf.SaveFacts(name, player, frozenset(kerbals), frozenset(committed),
                        frozenset(uncommitted))


def _with_hidden_tail(whole: bytes) -> bytes:
    """A trajectory with bytes behind its Deflate stream that its header counts in."""
    at = whole.index(FLIGHT.encode("ascii")) + len(FLIGHT) + 6
    (packed,) = struct.unpack_from("<i", whole, at)
    return whole[:at] + struct.pack("<i", packed + 6) + whole[at + 4:] + b"secret"


class GoldenFolderTests(unittest.TestCase):
    """The folders the C# writers wrote (R1-12 v4, R3E-04 v5), and the save they came from."""

    def _golden_facts(self):
        files, problems = rp.read_save_tree(os.path.join(GOLDEN, "v5"))
        self.assertEqual((), problems)
        text = files["persistent.sfs"].decode("utf-8")
        own, problem = rp.own_player_id(text)
        self.assertEqual("", problem)
        return rf.save_facts("format-golden-save", own, saveparse.parse_sfs(text).root)

    def test_the_golden_shared_folder_is_clean_against_its_own_save(self):
        files, problems = rp.read_save_tree(os.path.join(GOLDEN, "v5", "shared"), skip_race=False)
        self.assertEqual((), problems)
        report = rf.scan_folder(files, [self._golden_facts()], ("somebody",))
        self.assertEqual((rf.STATUS_PASS, (), ()),
                         (report.status, report.findings, report.errors))
        self.assertEqual({"race": 1, "player": 1, "standing": 2, "tree": 3, "trajectory": 6,
                          "ghost": 6}, dict(report.files_by_kind))
        self.assertEqual((1, 1), (report.players, report.players_with_save))

    def test_the_golden_save_says_what_the_scan_needs(self):
        own = self._golden_facts()
        self.assertIn("Jebediah Kerman", own.kerbals)
        self.assertIn("a10e0000000000000000000000000011", own.committed)
        self.assertEqual(frozenset(), own.uncommitted)

    def test_a_flag_in_the_golden_folder_names_a_kerbal_and_may(self):
        (path,) = glob.glob(os.path.join(GOLDEN, "v5", "shared", "players", "*", "payload",
                                         "a10e0000000000000000000000000011.*.prec"))
        with open(path, "rb") as fh:
            flight = rf.read_trajectory(fh.read())
        self.assertIn("Jebediah Kerman", flight.flag_strings)

    def test_the_saves_own_trajectories_red_in_place_of_the_shared_copies(self):
        # The same flight as the save keeps it, under a well-formed shared name.
        files, _ = rp.read_save_tree(os.path.join(GOLDEN, "v5", "shared"), skip_race=False)
        name = "a10e0000000000000000000000000011"
        with open(os.path.join(GOLDEN, "v5", "Parsek", "Recordings", name + ".prec"), "rb") as fh:
            private = fh.read()
        (path,) = [p for p in files if name in p and p.endswith(".prec")]
        report = rf.scan_folder(dict(files, **{path: private}), [self._golden_facts()])
        self.assertEqual({rf.LEAK_MONEY, rf.LEAK_COUNTER, rf.LEAK_TEXT},
                         {f.leak for f in report.findings})
        columns = " ".join(f.detail for f in report.findings)
        self.assertIn("section[1].frames.funds", columns)
        self.assertIn("section[1].frames.science", columns)

    def test_the_saves_own_snapshot_reds_in_place_of_the_shared_copy(self):
        files, _ = rp.read_save_tree(os.path.join(GOLDEN, "v5", "shared"), skip_race=False)
        name = "a10e0000000000000000000000000013"
        with open(os.path.join(GOLDEN, "v5", "Parsek", "Recordings", name + "_ghost.craft"),
                  "rb") as fh:
            private = fh.read()
        (path,) = [p for p in files if name in p and p.endswith("_ghost.craft")]
        report = rf.scan_folder(dict(files, **{path: private}), [])
        self.assertIn(rf.LEAK_KEY, {f.leak for f in report.findings})

    def test_the_create_and_join_folder_of_r1_12_is_clean(self):
        # v4 keeps the copies in the save; the shared files are the same two.
        race = os.path.join(GOLDEN, "v4", "Parsek", "Race")
        with open(os.path.join(race, "race.cfg"), "rb") as fh:
            manifest = fh.read()
        with open(os.path.join(race, "own", "player.cfg"), "rb") as fh:
            record = fh.read()
        player = re.search(rb"playerId = (\S+)", record).group(1).decode("ascii")
        report = rf.scan_folder({"race.cfg": manifest, "players/%s/player.cfg" % player: record}, [])
        self.assertEqual(rf.STATUS_PASS, report.status, report)


class PlantedLeakTests(unittest.TestCase):
    """One leak at a time in a clean folder; each reds under its own class and no other."""

    def scan(self, planted=None, saves=None, machine=("somebody3", "GAMING-PC")):
        files = folder()
        files.update(planted or {})
        return rf.scan_folder(files, [facts()] if saves is None else saves, machine)

    def assert_only(self, leak, report, path=None, needle=""):
        self.assertEqual(rf.STATUS_FAIL, report.status, report)
        self.assertEqual({leak}, {f.leak for f in report.findings},
                         [f.describe() for f in report.findings])
        if path is not None:
            self.assertEqual({path}, {f.path for f in report.findings})
        self.assertTrue(any(needle in f.describe() for f in report.findings),
                        [f.describe() for f in report.findings])

    def with_line(self, path, line):
        return {path: folder()[path] + ("\n" + line + "\n").encode("utf-8")}

    def with_value(self, value):
        """Under a key the file may have, so that only the value can be the finding."""
        return {ANA_RECORD: folder()[ANA_RECORD].replace(
            b"2026-12-22T18:30:05Z", value.encode("utf-8"))}

    def test_the_clean_folder_passes(self):
        report = self.scan()
        self.assertEqual((rf.STATUS_PASS, (), ()),
                         (report.status, report.findings, report.errors))
        self.assertEqual((2, 1), (report.players, report.players_with_save))

    # ----- money -----

    def test_funds_science_and_reputation_as_keys_red(self):
        for line in ("funds = 25000", "sci = 12", "reputation = 3", "StartingFunds = 1"):
            with self.subTest(line=line):
                self.assert_only(rf.LEAK_MONEY, self.scan(self.with_line(ANA_RECORD, line)),
                                 ANA_RECORD, line)
        self.assert_only(rf.LEAK_MONEY, self.scan(
            {ANA_STANDING: standing(extra="\tscienceEarned = 4\n")}), ANA_STANDING)

    def test_money_inside_a_node_that_is_not_shared_keeps_its_name(self):
        report = self.scan(self.with_line(ANA_RECORD, "CAREER\n{\n\tfunds = 7\n}"))
        self.assertEqual({rf.LEAK_KEY, rf.LEAK_MONEY}, {f.leak for f in report.findings})

    def test_the_races_own_starting_values_are_its_rules(self):
        self.assertIn(b"StartingFunds = 25000", folder()["race.cfg"])
        self.assertEqual(rf.STATUS_PASS, self.scan().status)

    def test_money_in_a_trajectory_point_reds_in_each_list_and_storage(self):
        cases = {
            "points.funds": {"flat": points(funds=(25000.0, 25000.0))},      # a constant column
            "points.science": {"flat": points(science=1.5)},
            "points.reputation": {"flat": points(reputation=-1.0)},
            "section[0].frames.funds": {"frames": points(funds=(0.0, 0.0, 300.0))},   # a stored one
            "section[0].bodyFixedFrames.funds": {"body_fixed": points(funds=(300.0, 0.0))},
        }
        for column, parts in cases.items():
            with self.subTest(column=column):
                self.assert_only(rf.LEAK_MONEY, self.scan({ANA_PREC: trajectory(**parts)}),
                                 ANA_PREC, column + " is not zero")

    # ----- the save's own file instead of the shared copy -----

    def test_the_saves_write_counter_reds(self):
        self.assert_only(rf.LEAK_COUNTER, self.scan({ANA_PREC: trajectory(counter=3)}), ANA_PREC)

    def test_another_layout_reds_and_is_not_read_as_an_error(self):
        self.assert_only(rf.LEAK_COUNTER, self.scan({ANA_PREC: trajectory(layout=1)}), ANA_PREC,
                         "layout 1")

    def test_the_note_of_an_event_no_replay_reads_reds(self):
        self.assert_only(rf.LEAK_TEXT, self.scan(
            {ANA_PREC: trajectory(events=((4, "moved to pod"),))}), ANA_PREC, "moved to pod")
        replayed = trajectory(events=((8, "jump"), (11, "pose"), (4, None)))
        self.assertEqual(rf.STATUS_PASS, self.scan({ANA_PREC: replayed}).status)

    # ----- names -----

    def test_a_kerbals_name_reds_everywhere_but_on_a_flag(self):
        kerbal = "Jebediah Kerman"
        for path, data in ((ANA_STANDING, standing(vessel=kerbal)),
                           (ANA_STANDING, standing(vessel=kerbal + " #2")),
                           (ANA_TREE, tree(name=kerbal)),
                           (ANA_PREC, trajectory(strings=("Kerbin", "of " + kerbal))),
                           (ANA_GHOST, ghost(part="\t\t\tflag = %s\n" % kerbal))):
            with self.subTest(path=path):
                self.assert_only(rf.LEAK_NAME, self.scan({path: data}), path, kerbal)
        self.assert_only(rf.LEAK_NAME, self.scan(self.with_value("for " + kerbal)), ANA_RECORD)
        flag = trajectory(flags=(("Flag", kerbal, kerbal + " was here"),),
                          events=((9, "taken by " + kerbal),))
        self.assertEqual(rf.STATUS_PASS, self.scan({ANA_PREC: flag}).status)

    def test_a_name_the_player_typed_goes_out_as_typed(self):
        for vessel in ("Jebediah Kerman's Folly", "Kerbal on EVA", "Kerbal X"):
            with self.subTest(vessel=vessel):
                self.assertEqual(rf.STATUS_PASS, self.scan({ANA_STANDING: standing(vessel=vessel)}).status)

    def test_the_account_and_computer_name_red(self):
        for value in ("shared by somebody3", "from gaming-pc"):
            with self.subTest(value=value):
                self.assert_only(rf.LEAK_NAME, self.scan(self.with_value(value)), ANA_RECORD,
                                 "account or computer")

    def test_a_chosen_name_is_public_whatever_else_it_is(self):
        # Ana may be the account's name, a kerbal's and a save's.
        report = self.scan(saves=[facts(name="Ana", kerbals=("Ana",))], machine=("ana",))
        self.assertEqual(rf.STATUS_PASS, report.status, report.findings)

    def test_an_account_name_that_is_an_ordinary_word_is_not_searched(self):
        for name in ("root", "user", "xy"):
            with self.subTest(name=name):
                report = self.scan(self.with_value("the root user xy"), machine=(name,))
                self.assertEqual(rf.STATUS_PASS, report.status, report.findings)

    # ----- paths and save names -----

    def test_a_path_of_a_pc_reds_in_every_kind_of_file(self):
        path = "C:\\Users\\someone\\Race"
        for value in (path, "D:/Games/KSP", "\\\\nas\\race", "/home/someone/race",
                      "x\\Users\\someone"):
            with self.subTest(value=value):
                self.assert_only(rf.LEAK_PATH, self.scan(self.with_value(value)), ANA_RECORD)
        for where, data in ((ANA_PREC, trajectory(flags=(("a", "b", path),))),
                            (ANA_STANDING, standing(vessel=path)), (ANA_TREE, tree(name=path)),
                            (ANA_GHOST, ghost(part="\t\t\tflag = %s\n" % path)),
                            ("race.cfg", RACE_FILE.replace(b"1.0.3\r", path.encode() + b"\r", 1))):
            with self.subTest(where=where):
                self.assert_only(rf.LEAK_PATH, self.scan({where: data}), where)
        for value in ("Squad/Flags/default", "https://example.org/a", "12:30/5", "Users"):
            with self.subTest(value=value):
                self.assertEqual(rf.STATUS_PASS, self.scan(self.with_value(value)).status)

    def test_a_save_name_reds(self):
        self.assert_only(rf.LEAK_SAVE_NAME, self.scan(self.with_value("from Fresh-Career-A")),
                         ANA_RECORD)
        self.assertEqual(rf.STATUS_PASS, self.scan(self.with_value("fresh-career-ab")).status)

    # ----- flights -----

    def test_a_flight_that_is_not_committed_reds(self):
        report = self.scan(saves=[facts(committed=(), uncommitted=(FLIGHT, MISSION))])
        self.assert_only(rf.LEAK_RECORDING, report)
        self.assertEqual({ANA_PREC, ANA_GHOST, ANA_TREE}, {f.path for f in report.findings})
        # A second save of the same player (a start over) that has it committed settles it.
        both = self.scan(saves=[facts(committed=(), uncommitted=(FLIGHT, MISSION)), facts()])
        self.assertEqual(rf.STATUS_PASS, both.status, both.findings)

    def test_a_file_that_holds_another_flight_than_it_says_reds(self):
        self.assert_only(rf.LEAK_RECORDING, self.scan({ANA_PREC: trajectory(MISSION)}), ANA_PREC)

    # ----- rivals -----

    def test_a_rivals_flight_written_back_reds(self):
        stolen = "players/%s/payload/%s.%s.prec" % (ANA, BOBS_FLIGHT, HASH)
        report = self.scan({stolen: trajectory(BOBS_FLIGHT)})
        self.assertEqual({rf.LEAK_RIVAL}, {f.leak for f in report.findings})
        self.assertIn(stolen, {f.path for f in report.findings})
        # Bob's save says whose it is, so his own copy is not blamed.
        report = self.scan({stolen: trajectory(BOBS_FLIGHT)},
                           saves=[facts(), facts("b", BOB, committed=(BOBS_FLIGHT, BOBS_MISSION))])
        self.assert_only(rf.LEAK_RIVAL, report, stolen, BOB)

    def test_a_flight_only_the_rivals_save_has_reds(self):
        hidden = "77" * 16
        path = "players/%s/payload/%s.%s_ghost.craft" % (ANA, hidden, HASH)
        report = self.scan({path: ghost()}, saves=[facts(), facts("b", BOB, committed=(hidden,))])
        self.assert_only(rf.LEAK_RIVAL, report, path, BOB)

    def test_a_rivals_id_inside_a_players_file_reds(self):
        for path, data in ((ANA_STANDING, standing(flight=BOBS_FLIGHT)),
                           (ANA_TREE, tree(flight=BOBS_FLIGHT)),
                           (ANA_PREC, trajectory(strings=("Kerbin", BOBS_FLIGHT))),
                           (ANA_GHOST, ghost(vessel="\t\troot = %s\n" % BOB))):
            with self.subTest(path=path):
                self.assert_only(rf.LEAK_RIVAL, self.scan({path: data}), path)

    def test_a_file_that_says_it_is_another_players_reds(self):
        for player in (BOB, "p_" + "0" * 32):
            with self.subTest(player=player):
                self.assert_only(rf.LEAK_RIVAL, self.scan({ANA_STANDING: standing(player)}),
                                 ANA_STANDING, "it says it is")

    def test_a_short_id_is_not_found_inside_a_longer_one(self):
        # The ids of a hand-made folder can be two characters long.
        files = folder(flight="c3", second_flight="a1")
        saves = [facts(committed=("c3", MISSION))]
        self.assertEqual((), rf.scan_folder(files, saves).findings)
        files[ANA_STANDING] = files[ANA_STANDING].replace(b"name = Kerbal X", b"name = after a1")
        self.assertEqual([rf.LEAK_RIVAL], [f.leak for f in rf.scan_folder(files, saves).findings])

    # ----- files and keys -----

    def test_a_file_that_is_none_of_a_race_reds(self):
        home = "players/%s/" % ANA
        for path in (home + "local.cfg", home + "payload/%s.%s_vessel.craft" % (FLIGHT, HASH),
                     home + "payload/%s.prec" % FLIGHT, home + "payload/%s.%s.prec.txt" % (FLIGHT, HASH),
                     home + "standings/1.pstd", home + "payload/%s.%s.cfg" % (FLIGHT, HASH),
                     "persistent.sfs", "players/ana/player.cfg", "local.cfg"):
            with self.subTest(path=path):
                self.assert_only(rf.LEAK_FILE, self.scan({path: b"look = 1\n"}), path)

    def test_a_cut_off_write_is_no_finding_but_its_text_is_searched(self):
        path = ANA_RECORD + ".12345678.tmp"
        self.assertEqual(rf.STATUS_PASS, self.scan({path: b"raceFormat = 1"}).status)
        self.assert_only(rf.LEAK_PATH, self.scan({path: b"x = C:\\Race"}), path)

    def test_an_unlisted_key_node_or_comment_reds(self):
        for path, data, needle in (
                (ANA_RECORD, folder()[ANA_RECORD] + b"playTime = 5\n", "playTime"),
                (ANA_RECORD, folder()[ANA_RECORD] + b"// hello\n", "a comment"),
                (ANA_STANDING, standing(extra="\tROUTES\n\t{\n\t\ta = 1\n\t}\n"), "STANDING/ROUTES"),
                (ANA_STANDING, standing().rsplit(b"// ", 1)[0] + b"// hello\n", "a comment"),
                (ANA_STANDING, standing(extra="\t// parsek-proof 1 %s\n" % ("0" * 64)), "a comment"),
                (ANA_GHOST, ghost(part="\t\t\tcrew = Someone\n"), "PART/crew"),
                (ANA_GHOST, ghost(module="\t\t\t\tFlag1Active = True\n\t\t\t\tnotes = x\n"), "MODULE/notes"),
                (ANA_TREE, tree() + b"CREW\n{\n}\n", "CREW")):
            with self.subTest(needle=needle):
                report = self.scan({path: data})
                self.assert_only(rf.LEAK_KEY, report, path, needle)
                self.assertEqual(1, len(report.findings), report.findings)

    # ----- what proves nothing -----

    def test_a_file_that_does_not_read_is_an_error_not_a_pass(self):
        whole = folder()
        for path, data in ((ANA_PREC, whole[ANA_PREC][:-3]), (ANA_PREC, b"x\n"),
                           (ANA_PREC, whole[ANA_PREC][:-9] + b"\x99" + whole[ANA_PREC][-8:]),
                           (ANA_PREC, _with_hidden_tail(whole[ANA_PREC])),
                           (ANA_PREC, trajectory(tail=b"secret")), (ANA_PREC, trajectory(crc_off=1)),
                           (ANA_GHOST, whole[ANA_GHOST][:30]), (ANA_RECORD, b"\xff\xfe"),
                           (ANA_TREE, whole[ANA_TREE][:60]), (ANA_STANDING, b"STANDING\nseq = 1\n"),
                           (ANA_TREE, b"RECORDING_TREE {\n}\n"), (ANA_TREE, b"}\n"),
                           (ANA_TREE, b"{\n}\n")):
            with self.subTest(path=path, size=len(data)):
                report = self.scan({path: data})
                self.assertEqual((rf.STATUS_ERROR, ()), (report.status, report.findings))
                self.assertIn(path, report.errors[0])

    def test_a_leak_wins_over_a_file_that_does_not_read(self):
        planted = self.with_line(ANA_RECORD, "funds = 1")
        planted[ANA_PREC] = b"x\n"
        self.assertEqual(rf.STATUS_FAIL, self.scan(planted).status)

    def test_a_folder_without_a_race_is_vacuous(self):
        for files in ({}, {"handshake/token.cfg": b"a = 1\n"}):
            report = rf.scan_folder(files, [facts()])
            self.assertEqual((rf.STATUS_VACUOUS, ()), (report.status, report.findings))


class SaveFactsTests(unittest.TestCase):
    def _facts(self, trees):
        text = ("GAME\n{\n\tROSTER\n\t{\n\t\tKERBAL\n\t\t{\n\t\t\tname = Bob Kerman\n\t\t}\n\t}\n"
                "\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n%s\t}\n}\n" % trees)
        parsed = saveparse.parse_sfs(text)
        self.assertTrue(parsed.ok, parsed.error)
        return rf.save_facts("s", ANA, parsed.root)

    def _tree(self, tree_id, rec, mark="", state="Immutable"):
        return ("RECORDING_TREE\n{\nid = %s\n%s\nRECORDING\n{\nrecordingId = %s\nmergeState = %s\n}\n}\n"
                % (tree_id, mark, rec, state))

    def test_open_missions_and_provisional_flights_are_uncommitted(self):
        for mark, state in (("isActive = True", "Immutable"), ("isPending = True", "Immutable"),
                            ("", "NotCommitted")):
            with self.subTest(mark=mark, state=state):
                got = self._facts(self._tree("t1", "r1") + self._tree("t2", "r2", mark, state))
                self.assertIn("r1", got.committed)
                self.assertIn("r2", got.uncommitted)
                self.assertNotIn("r2", got.committed)
        self.assertEqual({"Bob Kerman"}, got.kerbals)

    def test_a_flight_that_is_committed_too_is_committed(self):
        got = self._facts(self._tree("t1", "r1") + self._tree("t1", "r1", "isActive = True"))
        self.assertEqual(frozenset(), got.uncommitted)

    def test_an_open_slot_is_shared_like_any_flight(self):
        got = self._facts(self._tree("t1", "r1", state="CommittedProvisional"))
        self.assertEqual({"t1", "r1"}, got.committed)


class WriterSourceSyncTests(unittest.TestCase):
    """Reads OUTSIDE harness/: every key and node a C# writer of a shared file has must be on
    the list of its file, so the pull request that shares a new one names it in racefolder and
    says by that that it is public."""

    def _source(self, *path):
        full = os.path.join(SOURCE, *path)
        self.assertTrue(os.path.isfile(full), "the writer moved: %s" % full)
        with open(full, encoding="utf-8-sig") as fh:
            text = fh.read()
        return re.sub(r"(?m)^\s*//[^\n]*", "", text)

    def _names(self, allowed):
        out = set(allowed.values) | set(allowed.nodes)
        for child in allowed.nodes.values():
            out |= self._names(child)
        return out

    def _constants(self, text, prefix):
        found = dict(re.findall(r'const string (%s\w+)\s*=\s*"([^"]*)"' % prefix, text))
        self.assertTrue(found)
        return found

    def test_the_standing(self):
        text = self._source("RaceCore", "StandingCodec.cs")
        found = set(self._constants(text, "(?:Key|Node)").values())
        self.assertGreater(len(found), 25)
        self.assertEqual(set(), found - self._names(rf.STANDING))

    def test_the_race_file_and_the_join_record(self):
        keys = self._constants(self._source("RaceCore", "RaceManifest.cs"), "(?:Key|Node)")
        keys.update(self._constants(self._source("RaceCore", "RaceLink.cs"), "Key"))
        text = self._source("RaceCore", "RaceManifest.cs")
        for method, allowed, more in (("WriteRace", rf.RACE, {"contentTableId", "allowUnscoredPlay",
                                                              "MOD", "id", "version"}),
                                      ("WritePlayer", rf.PLAYER, set())):
            with self.subTest(method=method):
                start = text.index("static ConfigNode %s(" % method)
                body = text[start:text.index("internal static", start + 10)]
                used = {keys[k] for k in re.findall(r"\b((?:Key|Node)\w+)\b", body) if k in keys}
                self.assertEqual(self._names(allowed) - self._names(rf.DIFFICULTY), used | more)

    def test_the_difficulty_settings(self):
        text = self._source("RaceCore", "RaceDifficulty.cs")
        arrays = re.findall(r"string\[\] \w+Keys\s*=\s*\{([^}]*)\}", text)
        found = {k for block in arrays for k in re.findall(r'"(\w+)"', block)}
        self.assertEqual(43, len(found))
        self.assertEqual(set(rf.DIFFICULTY.values), found)

    def test_the_mission_file(self):
        text = self._source("RaceCore", "RaceTreeFile.cs")
        block = text[text.index("Shared = new"):text.index("internal static void Cut")]
        found = set(re.findall(r'"(\w+)"', block)) | set(
            re.findall(r'"(\w+)"', text[text.index("HashSet<string> Position"):]))
        found |= set(self._constants(text, "Node").values())
        self.assertEqual(self._names(rf.TREE), found | {"PROOFS", "P", "prec", "ghost"})
        proofs = self._source("RaceExport", "RaceExportSource.cs")
        self.assertIn('NodeProofs = "PROOFS"', proofs)
        self.assertIn('NodeProof = "P"', proofs)

    def test_the_ghost_snapshot(self):
        text = self._source("RaceExport", "PublicGhostProjection.cs")
        lists = text[text.index("private static readonly PublicKeys Module"):
                     text.index("private struct Frame")]
        found = set(re.findall(r'"(\w+)"', lists)) | {"STOREDPARTS"}
        servo = self._source("Recording", "InfernalRoboticsServo.cs") if os.path.isfile(
            os.path.join(SOURCE, "Recording", "InfernalRoboticsServo.cs")) else self._find(
            "InfernalRoboticsServo.cs")
        constants = self._constants(servo, r"\w*")
        found |= {constants[k] for k in re.findall(r"InfernalRoboticsServo\.(\w+)", lists)}
        table = self._source("Recording", "ModPartModuleTable.cs")
        for name in ("stateField", "presentField", "brokenField", "savedSpinField", "spinField",
                     "vetoField", "levelField"):
            found |= set(re.findall(name + r'\s*=\s*"([^"]+)"', table))
        found.add(self._constants(table, "PanelKept")["PanelKeptKey"])
        self.assertEqual(self._names(rf.GHOST) - {"SNAPSHOT_SIDECAR", "VESSEL"}, found)

    def _find(self, name):
        (path,) = glob.glob(os.path.join(SOURCE, "*", name))
        return self._source(*os.path.relpath(path, SOURCE).split(os.sep))

    def test_the_layout_and_the_replayed_events(self):
        self.assertIn("RecordingLayout = %d" % rf.SHARED_LAYOUT,
                      self._source("RaceCore", "RaceFormat.cs"))
        types = dict(re.findall(r"(\w+)\s*=\s*(\d+)", self._find("SegmentEvent.cs")))
        projection = self._source("RaceExport", "PublicTrajectoryProjection.cs")
        block = projection[projection.index("bool IsReplayed"):]
        kept = {int(types[k]) for k in re.findall(r"SegmentEventType\.(\w+)", block[:block.index("}")])}
        self.assertEqual(set(rf.REPLAYED_EVENT_TYPES), kept)
        self.assertEqual("9", types["FlagPickedUp"])

    def test_the_file_names(self):
        text = self._source("RaceCore", "RaceFileNames.cs")
        for suffix in (".pstd", ".prec", "_ghost.craft", ".cfg"):
            self.assertIn('"%s"' % suffix, text)
        self.assertIn("MaxIdLength = 40", text)
        self.assertIn('ProofLinePrefix = "// parsek-proof "',
                      self._source("RaceCore", "StandingCodec.Write.cs"))


if __name__ == "__main__":
    unittest.main()
