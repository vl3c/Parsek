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
        return rf.save_facts("format-golden-save", own, saveparse.parse_sfs(text).root,
                             rp.own_mirror(files))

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
        report = rf.scan_folder(dict(files, **{path: private}), [self._golden_facts()])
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


class _FolderCase(unittest.TestCase):
    """A clean folder with something put into it."""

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


class PlantedLeakTests(_FolderCase):
    """One leak at a time in a clean folder; each reds under its own class and no other."""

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
                                 ANA_RECORD, line.split(" ")[0])
        self.assert_only(rf.LEAK_MONEY, self.scan(
            {ANA_STANDING: standing(extra="\tscienceEarned = 4\n")}), ANA_STANDING)

    def test_what_a_flight_left_standing_is_shared(self):
        """The rows as Ana's second share has them in RACE-6, with a flag beside the ship."""
        rows = ("\tLEFTOVERS\n\t{\n\t\tL\n\t\t{\n\t\t\trecordingId = %s\n\t\t\tfromUT = 15.039999999999768\n"
                "\t\t\tuntilUT = \n\t\t\tvtype = Ship\n\t\t\tlost = 300 7 8\n\t\t\tlost = 400 9\n\t\t}\n\t}\n"
                "\tFLAGS\n\t{\n\t\tF\n\t\t{\n\t\t\trecordingId = %s\n\t\t\tsite = Jebediah Kerman was here\n"
                "\t\t\tplacedBy = Jebediah Kerman\n\t\t\tplaque = First\n\t\t\tflagUrl = Squad/Flags/default\n"
                "\t\t\tbody = Kerbin\n\t\t\tlat = 1\n\t\t\tlon = 2\n\t\t\talt = 3\n\t\t\trot = 0,0,0,1\n"
                "\t\t\tut = 16\n\t\t\tpickupUT = \n\t\t}\n\t}\n" % (FLIGHT, FLIGHT))
        report = self.scan({ANA_STANDING: standing(extra=rows)})
        self.assertEqual((rf.STATUS_PASS, ()), (report.status, report.findings))
        self.assert_only(rf.LEAK_KEY, self.scan(
            {ANA_STANDING: standing(extra=rows.replace("vtype", "crew"))}), ANA_STANDING, "crew")
        self.assert_only(rf.LEAK_NAME, self.scan({ANA_STANDING: standing(
            extra=rows.replace("body = Kerbin", "body = Jebediah Kerman"))}), ANA_STANDING, "body")

    def test_the_numbers_of_the_tabs_are_shared(self):
        """A total has neither a date nor a flight, a record both."""
        rows = ("\tSTATS\n\t{\n\t\tS\n\t\t{\n\t\t\tid = launches\n\t\t\tr = 1\n\t\t\tv = 12\n\t\t}\n"
                "\t\tS\n\t\t{\n\t\t\tid = peak/Mun\n\t\t\tr = 2\n\t\t\tv = 6620\n\t\t\tut = 33123456.2\n"
                "\t\t\trecordingId = %s\n\t\t}\n\t}\n" % FLIGHT)
        report = self.scan({ANA_STANDING: standing(extra=rows)})
        self.assertEqual((rf.STATUS_PASS, ()), (report.status, report.findings))
        self.assert_only(rf.LEAK_KEY, self.scan(
            {ANA_STANDING: standing(extra=rows.replace("\t\t\tv = 12", "\t\t\tcargo = 12"))}), ANA_STANDING, "cargo")
        self.assert_only(rf.LEAK_RIVAL, self.scan(
            {ANA_STANDING: standing(extra=rows.replace(FLIGHT, BOBS_FLIGHT)), BOB_STANDING: standing(BOB, BOBS_FLIGHT, BOBS_MISSION)}),
            ANA_STANDING)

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
            {ANA_PREC: trajectory(events=((4, "moved to pod"),))}), ANA_PREC, "event of type 4")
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
                self.assert_only(rf.LEAK_NAME, self.scan({path: data}), path, "a kerbal's name")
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

    def test_what_a_standing_saw_of_the_others_is_shared(self):
        seen = "\tSEEN\n\t{\n\t\tRIVAL\n\t\t{\n\t\t\tplayerId = %s\n\t\t\tseq = 1\n\t\t\thash = %s\n\t\t}\n\t}\n"
        self.assertEqual((), tuple(self.scan({ANA_STANDING: standing(extra=seen % (BOB, "0" * 64))}).findings))

    def test_a_standing_names_who_set_an_end_and_whose_share_counts(self):
        def stages(by=BOB, counted=BOB, proof="0" * 64, more=""):
            return standing(extra="\tSTAGES\n\t{\n%s\t\tSTAGE\n\t\t{\n\t\t\tfrom = 2026-12-01T00:00:00Z\n\t\t\tto = 2026-12-20T00:00:00Z\n"
                                  "\t\t\tby = %s\n\t\t\tmadeAt = 2026-12-02T00:00:00Z\n\t\t\tCOUNTED\n\t\t\t{\n\t\t\t\tplayerId = %s\n"
                                  "\t\t\t\tseq = 1\n\t\t\t\tproof = %s\n\t\t\t}\n\t\t}\n\t}\n" % (more, by, counted, proof))
        self.assertEqual((), tuple(self.scan({ANA_STANDING: stages()}).findings))
        # Nowhere else in them, and no flight of his.
        for data in (stages(proof=BOB), stages(by=BOBS_FLIGHT), stages(counted=BOBS_FLIGHT)):
            self.assertIn(rf.LEAK_RIVAL, {f.leak for f in self.scan({ANA_STANDING: data}).findings})
        self.assertIn(rf.LEAK_KEY, {f.leak for f in self.scan({ANA_STANDING: stages(more="\t\tplayerId = %s\n" % BOB)}).findings})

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
        self.assert_only(rf.LEAK_PATH, self.scan({path: b"raceFormat = 1\nkind = C:\\Race"}), path)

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
                           (ANA_TREE, whole[ANA_TREE][:60]),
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


BOB_FACTS = facts("other-career", BOB, kerbals=("Bill Kerman",), committed=(BOBS_FLIGHT, BOBS_MISSION))
BOB_RECORD = ANA_RECORD.replace(ANA, BOB)
BOB_STANDING = ANA_STANDING.replace(ANA, BOB)
BOB_TREE = "players/%s/payload/trees/%s.%s.cfg" % (BOB, BOBS_MISSION, HASH)
BOB_PREC = "players/%s/payload/%s.%s.prec" % (BOB, BOBS_FLIGHT, HASH)
BOB_GHOST = "players/%s/payload/%s.%s_ghost.craft" % (BOB, BOBS_FLIGHT, HASH)
GUID = "7a0b1c2d-1111-2222-3333-444455556666"


class FilesOfOthersTests(_FolderCase):
    """What a sync program, a cut-off write, the harness and a newer rival leave in a folder."""

    def assert_clean(self, report):
        self.assertEqual((rf.STATUS_PASS, (), ()), (report.status, report.findings, report.errors))

    # ----- a sync program's own files and copies -----

    def test_a_sync_programs_own_files_do_not_red(self):
        ini = b"\xff\xfe" + ("[.ShellClassInfo]\r\nIconResource=C:\\Program Files\\Google\\"
                             "Drive File Stream\\GoogleDriveFS.exe,26\r\n").encode("utf-16-le")
        home = "players/%s/" % ANA
        for path, data in (
                ("desktop.ini", ini), (home + "desktop.ini", ini), (home + "desktop (1).ini", ini),
                ("players/desktop.ini", ini), ("Thumbs.db", bytes(range(256)) * 8),
                (".DS_Store", b"\0\0\0\1Bud1"), (home + "._player.cfg", b"\0\5\x16\7"),
                (".dropbox", b'{"tag": "dropbox", "ns": 1234567}'), (".dropbox.attr", b"\n"),
                (".dropbox.cache/2026-12-22/player (deleted 0a1b).cfg", whole_record()),
                (".stfolder/syncthing-folder-a1b2c3.txt", b"# This directory is a Syncthing marker\n"),
                (".stfolder", b""), (".stignore", b"*.bak\n"),
                (".stversions/players/%s/player~20261222-183005.cfg" % ANA, whole_record()),
                (home + "~syncthing~player.cfg.tmp", whole_record()[:60]),
                (home + "standings/.syncthing.000001.pstd.tmp", standing()[:90]),
                (home + "." + GUID, b"\0" * 40), (".tmp.drivedownload/1234", b""),
                (".sync/ID", b"\1\2\3")):
            with self.subTest(path=path):
                report = self.scan({path: data}, machine=("somebody3", "googledrivefs-pc"))
                self.assert_clean(report)
                self.assertEqual(1, report.files_by_kind[rf.KIND_SYNC])

    def test_a_sync_programs_own_files_are_searched(self):
        for path, data, leak in (
                ("desktop.ini", "\ufeffInfoTip=C:\\Users\\someone\\Race".encode("utf-16"), rf.LEAK_PATH),
                (".dropbox", b'{"path": "/home/someone/Dropbox"}', rf.LEAK_PATH),
                (".dropbox", b'{"host": "Gaming_PC"}', rf.LEAK_NAME),
                ("Thumbs.db", b"\0\1\2\3" * 40 + b"of Jebediah Kerman" + b"\0\1\2" * 40, rf.LEAK_NAME),
                (".stversions/notes.txt", b"funds = 25000\n", rf.LEAK_MONEY),
                (".stversions/players/%s/local.cfg" % ANA, b"look = 1\n", rf.LEAK_FILE),
                (".stversions/players/%s/player~20261222-183005.cfg" % ANA,
                 whole_record() + b"playTime = 4\n", rf.LEAK_KEY),
                (".dropbox.cache/x.bin", trajectory(counter=3), rf.LEAK_COUNTER)):
            with self.subTest(path=path, leak=leak):
                self.assert_only(leak, self.scan({path: data}), path)

    CONFLICT_NAMES = (
        "%s (1)%s", "%s (Ana's conflicted copy 2026-12-22)%s", "%s (Case Conflict)%s",
        "%s (conflicted copy 2026-12-22 200000)%s", "%s-conflict-20261222-200000%s",
        "%s.sync-conflict-20261222-200000-ABCDEF1%s", "%s-DESKTOP-4F2A%s", "%s - Copy%s",
        "%s_conflict-20261222-200000%s")

    def test_a_conflict_copy_is_judged_as_the_file_it_is_a_copy_of(self):
        whole = folder()
        for original in (ANA_RECORD, ANA_STANDING, ANA_PREC, ANA_GHOST, ANA_TREE, "race.cfg"):
            at = original.rindex(".")
            for pattern in self.CONFLICT_NAMES:
                path = pattern % (original[:at], original[at:])
                with self.subTest(path=path):
                    report = self.scan({path: whole[original]})
                    self.assert_clean(report)
                    self.assertEqual(1, report.files_by_kind[rf.KIND_CONFLICT])
                    self.assertEqual((rf.KIND_CONFLICT, None), rf.classify_file(path)[::2])
        path = "players/%s (1)/player.cfg" % ANA
        self.assert_clean(self.scan({path: whole[ANA_RECORD]}))

    def test_a_conflict_copy_with_private_data_reds(self):
        at = "players/%s/payload/%s.%s (1)" % (ANA, FLIGHT, HASH)
        for path, data, leak in (
                (at + ".prec", trajectory(flat=points(funds=(5.0, 5.0))), rf.LEAK_MONEY),
                (at + ".prec", trajectory(layout=1), rf.LEAK_COUNTER),
                (at + "_ghost.craft", ghost(part="\t\t\tcrew = Someone\n"), rf.LEAK_KEY),
                (ANA_RECORD.replace(".cfg", " (1).cfg"), whole_record() + b"funds = 4\n", rf.LEAK_MONEY)):
            with self.subTest(path=path, leak=leak):
                self.assert_only(leak, self.scan({path: data}))

    def test_a_copy_of_a_file_that_is_none_of_a_race_reds(self):
        for name in ("local (1).cfg", "persistent (Ana's conflicted copy).sfs", "notes (1).txt"):
            path = "players/%s/%s" % (ANA, name)
            with self.subTest(path=path):
                self.assert_only(rf.LEAK_FILE, self.scan({path: b"look = 1\n"}))

    def test_a_conflict_copy_that_does_not_read_is_unread(self):
        path = ANA_PREC.replace(".prec", " (1).prec")
        report = self.scan({path: folder()[ANA_PREC][:-3]})
        self.assert_clean(report)
        self.assertEqual(1, len(report.unread))

    def test_the_fixture_with_every_fault_has_no_leak(self):
        # The conflict copies, the torn standing and the newer format that T-21 plants.
        files, problems = rp.read_save_tree(os.path.join(REPO, "harness", "fixtures", "race",
                                                         "three-rivals-faults"), skip_race=False)
        self.assertEqual((), problems)
        report = rf.scan_folder(files, [facts()], ("somebody3",))
        self.assert_clean(report)
        self.assertEqual(6, report.files_by_kind[rf.KIND_CONFLICT])
        self.assertEqual(["000002.pstd", "000003.pstd"],
                         sorted(u.split("/")[-1].split(":")[0] for u in report.unread))

    # ----- a standing that is half there -----

    def test_a_torn_standing_is_unread_and_still_searched(self):
        whole = standing()
        for data in (whole[:len(whole) // 2], whole[:40], b"STANDING\nseq = 1\n", b"", whole[:-20]):
            with self.subTest(size=len(data)):
                report = self.scan({ANA_STANDING: data})
                self.assert_clean(report)
        self.assertIn(ANA_STANDING, self.scan({ANA_STANDING: whole[:40]}).unread[0])
        torn = standing(extra="\tscienceEarned = 4\n")
        self.assert_only(rf.LEAK_MONEY, self.scan({ANA_STANDING: torn[:len(torn) // 2]}), ANA_STANDING)
        self.assert_only(rf.LEAK_KEY, self.scan(
            {ANA_STANDING: b"STANDING\n{\n\tplayTime = 5\n\tseq = 1\n"}), ANA_STANDING)
        self.assert_only(rf.LEAK_PATH, self.scan(
            {ANA_STANDING: b"STANDING\nx\nat = C:\\Race\n"}), ANA_STANDING)

    # ----- the harness's own edit -----

    def test_exactly_what_the_harness_appends_is_accepted(self):
        import hlib
        self.assertEqual(hlib.RACE_FOLDER_EDIT_BYTES, rf.HARNESS_EDIT_BYTES)
        for path, data in folder().items():
            with self.subTest(path=path):
                self.assert_clean(self.scan({path: data + rf.HARNESS_EDIT_BYTES}))
                self.assert_clean(self.scan({path: data + 2 * rf.HARNESS_EDIT_BYTES}))
        for data in (whole_record() + rf.HARNESS_EDIT_BYTES.replace(b"edit", b"edit 25000"),
                     whole_record() + rf.HARNESS_EDIT_BYTES + b"look = 0\n",
                     whole_record() + rf.HARNESS_EDIT_BYTES.strip()[:-2] + b"\n"):
            self.assert_only(rf.LEAK_KEY, self.scan({ANA_RECORD: data}), ANA_RECORD, "a comment")

    # ----- leftovers -----

    LEFTOVERS = ("%s.parsek-part", "%s.tmp", "%s.0a1b2c3d.tmp", "%s.bak." + "0a" * 16,
                 "%s.interrupted-tmp." + "0a" * 16)

    def test_a_leftover_is_judged_as_the_file_it_would_have_become(self):
        whole = folder()
        for pattern in self.LEFTOVERS:
            for original, private, leak in (
                    (ANA_PREC, trajectory(layout=1), rf.LEAK_COUNTER),
                    (ANA_PREC, trajectory(counter=7), rf.LEAK_COUNTER),
                    (ANA_PREC, trajectory(flat=points(funds=(9.0, 9.0))), rf.LEAK_MONEY),
                    (ANA_PREC, trajectory(events=((4, "moved"),)), rf.LEAK_TEXT),
                    (ANA_GHOST, ghost(part="\t\t\tcrew = Someone\n"), rf.LEAK_KEY),
                    (ANA_TREE, tree() + b"CREW\n{\n}\n", rf.LEAK_KEY),
                    (ANA_RECORD, whole_record() + b"funds = 4\n", rf.LEAK_MONEY)):
                path = pattern % original
                with self.subTest(path=path, leak=leak):
                    self.assert_clean(self.scan({path: whole[original]}))
                    self.assertEqual(rf.KIND_LEFTOVER, rf.classify_file(path)[0])
                    self.assert_only(leak, self.scan({path: private}), path)

    def test_a_leftover_that_was_cut_off_is_unread_and_what_is_there_is_judged(self):
        for original, data in ((ANA_PREC, trajectory()[:-9]), (ANA_GHOST, ghost()[:-9]),
                               (ANA_RECORD, whole_record()[:55]), (ANA_TREE, tree()[:70]),
                               (ANA_PREC, b""), (ANA_GHOST, b"PSN0")):
            with self.subTest(path=original):
                self.assert_clean(self.scan({original + ".parsek-part": data}))
        self.assert_only(rf.LEAK_COUNTER, self.scan(
            {ANA_PREC + ".parsek-part": trajectory(counter=3)[:-9]}), ANA_PREC + ".parsek-part")
        crew = ghost(part="".join("\t\t\tcrew = Someone\n\t\t\tx%d = %s\n" % (i, "%x" % (i * 7919))
                                  for i in range(200)))
        report = self.scan({ANA_GHOST + ".parsek-part": crew[:len(crew) // 2]})
        self.assertEqual({rf.LEAK_KEY}, {f.leak for f in report.findings})

    def test_a_leftover_of_a_private_file_reds_with_its_content(self):
        home = "players/%s/" % ANA
        for name, data, leaks in (
                ("local.cfg.tmp", b"funds = 25000\n", {rf.LEAK_FILE, rf.LEAK_MONEY}),
                ("local.cfg.tmp", b"look = 1\n", {rf.LEAK_FILE}),
                ("persistent.sfs.parsek-part", b"GAME\n{\n\tfunds = 4", {rf.LEAK_FILE, rf.LEAK_MONEY}),
                ("payload/%s.prec.parsek-part" % FLIGHT, trajectory(counter=3),
                 {rf.LEAK_FILE, rf.LEAK_COUNTER}),
                ("payload/x.tmp", trajectory(flat=points(funds=(9.0, 9.0))), {rf.LEAK_FILE, rf.LEAK_MONEY})):
            with self.subTest(name=name, size=len(data)):
                report = self.scan({home + name: data})
                self.assertEqual(leaks, {f.leak for f in report.findings}, report.findings)

    def test_an_uncommitted_flight_under_any_name_reds(self):
        saves = [facts(uncommitted=("99" * 16,))]
        for path in ("players/%s/payload/%s.%s.prec.parsek-part" % (ANA, "99" * 16, HASH),
                     "players/%s/payload/%s.%s (1).prec" % (ANA, "99" * 16, HASH)):
            with self.subTest(path=path):
                self.assert_only(rf.LEAK_RECORDING, self.scan({path: trajectory("99" * 16)}, saves=saves))
        report = self.scan({"players/%s/payload/x.tmp" % ANA: trajectory("99" * 16)}, saves=saves)
        self.assertEqual({rf.LEAK_FILE, rf.LEAK_RECORDING}, {f.leak for f in report.findings})

    # ----- a rival with a newer Parsek -----

    def test_a_rivals_newer_keys_and_files_are_noted_and_do_not_red(self):
        rival = {BOB_RECORD: player_file(BOB, "Bob") + b"badge = 4\n// made by 1.2\n",
                 BOB_STANDING: standing(BOB, BOBS_FLIGHT, BOBS_MISSION, extra="\tROUTES\n\t{\n\t}\n"),
                 BOB_TREE: tree(BOBS_MISSION, BOBS_FLIGHT) + b"CREW\n{\n}\n",
                 BOB_PREC: trajectory(BOBS_FLIGHT, events=((15, "new"),)),
                 BOB_GHOST: ghost(part="\t\t\ttint = 4\n"),
                 "players/%s/payload/routes/r1.cfg" % BOB: b"a = 1\n"}
        for path, data in rival.items():
            with self.subTest(path=path):
                report = self.scan({path: data})
                self.assert_clean(report)
                self.assertTrue(report.unjudged and report.unjudged[0].startswith(path), report.unjudged)
                # The same from the build under test is not on its own list.
                self.assertEqual(rf.STATUS_FAIL, self.scan({path: data}, saves=[facts(), BOB_FACTS]).status)

    def test_a_rivals_private_values_red_all_the_same(self):
        for path, data, leak in (
                (BOB_RECORD, player_file(BOB, "Bob") + b"funds = 5\n", rf.LEAK_MONEY),
                (BOB_RECORD, player_file(BOB, "Bob") + b"badge = C:\\Race\n", rf.LEAK_PATH),
                (BOB_PREC, trajectory(BOBS_FLIGHT, counter=2), rf.LEAK_COUNTER),
                (BOB_PREC, trajectory(BOBS_FLIGHT, layout=1), rf.LEAK_COUNTER),
                (BOB_PREC, trajectory(BOBS_FLIGHT, events=((4, "x"),)), rf.LEAK_TEXT),
                ("players/%s/local.cfg" % BOB, b"look = 1\n", rf.LEAK_FILE),
                ("players/%s/payload/%s_vessel.craft" % (BOB, BOBS_FLIGHT), b"x = 1\n", rf.LEAK_FILE)):
            with self.subTest(path=path, leak=leak):
                self.assert_only(leak, self.scan({path: data}), path)

    def newer(self, player, flight, mission):
        generation = tree(mission, flight).replace(b"\tid =", b"\trecordingSchemaGeneration = 5\n\tid =", 1)
        return {
            "players/%s/player.cfg" % player:
                player_file(player, "Bob").replace(b"raceFormat = 1", b"raceFormat = 2") + b"funds = 1\n",
            "players/%s/standings/000001.pstd" % player:
                standing(player, flight, mission).replace(b"raceFormat = 1", b"raceFormat = 2"),
            "players/%s/payload/trees/%s.%s.cfg" % (player, mission, HASH): generation + b"CREW\n{\n}\n",
            "players/%s/payload/%s.%s.prec" % (player, flight, HASH): trajectory(flight, layout=3),
            "players/%s/payload/%s.%s_ghost.craft" % (player, flight, HASH):
                ghost()[:4] + struct.pack("<i", 1) + ghost()[8:]}

    def test_a_rivals_file_of_a_newer_format_is_unread_and_not_a_leak(self):
        for path, data in self.newer(BOB, BOBS_FLIGHT, BOBS_MISSION).items():
            with self.subTest(path=path):
                report = self.scan({path: data})
                self.assert_clean(report)
                self.assertIn("%s: a newer format than this scan reads" % path, report.unread)
        path = BOB_RECORD
        data = self.newer(BOB, BOBS_FLIGHT, BOBS_MISSION)[path] + b"at = C:\\Race\n"
        self.assert_only(rf.LEAK_PATH, self.scan({path: data}), path)

    def test_a_newer_format_of_this_build_proves_nothing(self):
        for path, data in self.newer(ANA, FLIGHT, MISSION).items():
            with self.subTest(path=path):
                report = self.scan({path: data})
                self.assertIn(report.status, (rf.STATUS_ERROR, rf.STATUS_FAIL))
        race = RACE_FILE.replace(b"raceFormat = 1", b"raceFormat = 2")
        self.assertEqual(rf.STATUS_ERROR, self.scan({"race.cfg": race}).status)

    def test_the_race_file_is_judged_when_its_creator_has_a_save(self):
        whole = folder()
        whole[BOB_RECORD] = whole[BOB_RECORD].replace(b"siteSlot = 0", b"siteSlot = 1")
        whole["race.cfg"] = RACE_FILE + b"badge = 1\n"
        self.assertEqual(rf.STATUS_FAIL, rf.scan_folder(whole, [facts()]).status)
        report = rf.scan_folder(whole, [BOB_FACTS])
        self.assert_clean(report)
        self.assertIn("race.cfg", report.unjudged[0])

    # ----- account names -----

    def test_an_account_name_is_found_however_it_is_written(self):
        for text, name in (("VLAD3_pc", "vlad3"), ("VLAD3_pc", "Vlad"), ("VLAD3_pc", "vlad3-pc"),
                           ("VLAD3_pc", "VLAD3PC"), ("vlad3pc", "VLAD3_PC"), ("by vlad 3", "vlad3"),
                           ("a/vlad.smith/b", "VladSmith"), ("vlad smith", "vlad.smith"), ("nova", "NOVA")):
            with self.subTest(text=text, name=name):
                self.assert_only(rf.LEAK_NAME, self.scan(self.with_value(text), machine=(name,)), ANA_RECORD)

    def test_an_account_name_is_not_found_in_other_words(self):
        for text, name in (("vlad30", "vlad3"), ("Vladivostok", "vlad"), ("Kerbal X", "kerbalx"),
                           ("a nova", "anov"), ("rocket engine", "engine"), ("Mun", "mun"),
                           ("ann", "ann"), ("1234", "1234"), ("beef0123456789abcdef", "beef"),
                           ("a-b-c", "abcd"), ("The Kerbals", "kerbal")):
            with self.subTest(text=text, name=name):
                self.assert_clean(self.scan(self.with_value(text), machine=(name,)))

    def test_an_account_name_inside_a_chosen_one_is_public(self):
        record = whole_record().replace(b"displayName = Ana", b"displayName = VLAD3_pc") + b"kind = VLAD3\n"
        self.assert_clean(self.scan({ANA_RECORD: record}, machine=("vlad3", "vlad")))

    # ----- a mission that is flown on -----

    def test_a_shared_flight_of_a_mission_flown_on_is_noted(self):
        flown_on = rf.SaveFacts("s", ANA, flown_on=frozenset((FLIGHT, MISSION)))
        report = self.scan(saves=[flown_on])
        self.assert_clean(report)
        self.assertEqual(3, len(report.unjudged), report.unjudged)

    # ----- players who start from one campaign fixture -----

    def test_a_flight_of_the_host_fixture_is_every_players_own(self):
        shared = folder(second_flight=FLIGHT, second_mission=MISSION)
        bobs = rf.SaveFacts("s", BOB, committed=frozenset((FLIGHT, MISSION)))
        self.assertEqual({rf.LEAK_RIVAL}, {f.leak for f in rf.scan_folder(shared, [bobs]).findings})
        host = rf.SaveFacts("s", BOB, committed=frozenset((FLIGHT, MISSION)),
                            host=frozenset((FLIGHT, MISSION)))
        self.assert_clean(rf.scan_folder(shared, [host]))

    # ----- what a finding prints -----

    def test_no_finding_prints_the_private_value(self):
        secrets = ("Jebediah", "Verhat", "Kerman", "somebody3", "GAMING", "fresh-career", "25000",
                   "C:\\Hidden", "moved to pod", "SecretKey", "Ana's", "DESKTOP-4F2A")
        path = "C:\\Hidden\\somebody3"
        value = "Jebediah Kerman of GAMING-PC in fresh-career-a at " + path
        planted = {
            ANA_RECORD: whole_record() + ("funds = 25000\nkind = %s\nJebediah Kerman = 1\n"
                                          "somebody3 = 2\n// %s\n" % (value, value)).encode(),
            ANA_STANDING: standing(vessel=value), ANA_TREE: tree(name=value),
            ANA_PREC: trajectory(strings=(value,), counter=3, events=((4, "moved to pod"),)),
            ANA_GHOST: ghost(part="\t\t\tcrew = Verhat Kerman\n"),
            "players/%s/player (Ana's conflicted copy).cfg" % ANA: b"Jebediah Kerman\nSecretKey",
            "players/%s/player-DESKTOP-4F2A.cfg" % ANA: whole_record() + b"funds = 25000\n",
            "players/%s-DESKTOP-4F2A/player.cfg" % ANA: whole_record() + b"funds = 25000\n",
            "players/%s/notes of Jebediah Kerman.txt" % ANA: value.encode(),
            "saves/fresh-career-a/somebody3.cfg": b"funds = 25000\n",
            "local.cfg.tmp": ("Verhat Kerman = 25000\nfunds = 25000\n%s" % value).encode(),
            BOB_TREE: b"RECORDING_TREE\nJebediah Kerman\n",
            BOB_STANDING: standing(BOB, BOBS_FLIGHT, BOBS_MISSION, vessel="Verhat Kerman"),
            "desktop-DESKTOP-4F2A.ini": b"funds = 25000\n"}
        files = dict(folder(), **planted)
        report = rf.scan_folder(files, [facts()], ("somebody3", "GAMING-PC"))
        self.assertEqual(rf.STATUS_FAIL, report.status)
        self.assertGreater(len(report.findings), 25)
        printed = repr(report.to_dict(10 ** 6)) + repr([f.describe() for f in report.findings])
        for secret in secrets:
            with self.subTest(secret=secret):
                self.assertNotIn(secret, printed)
        # Still, each names a file of the folder, or what is shown for one.
        self.assertLessEqual({f.path for f in report.findings}, set(files) | set(report.shown.values()))
        self.assertEqual(len(report.shown), len(set(report.shown.values())))

    # ----- a folder with less in it than a save says -----

    def test_a_folder_without_the_flights_a_save_shared_is_no_pass(self):
        shared = rf.SaveFacts("s", ANA, shared=2)
        bare = {"race.cfg": RACE_FILE}
        for files in (bare, dict(bare, **{ANA_RECORD: whole_record()}),
                      dict(bare, **{BOB_STANDING: standing(BOB)}),
                      dict(bare, **{ANA_STANDING.replace(".pstd", " (1).pstd"): standing()})):
            with self.subTest(files=sorted(files)):
                report = rf.scan_folder(files, [shared])
                self.assertEqual((rf.STATUS_ERROR, ()), (report.status, report.findings))
                self.assertIn(ANA, report.errors[0])
        self.assert_clean(rf.scan_folder(dict(bare, **{ANA_STANDING: standing()}), [shared]))
        self.assert_clean(rf.scan_folder(bare, [rf.SaveFacts("s", ANA)]))


def whole_record() -> bytes:
    return player_file(ANA, "Ana")


class SaveFactsTests(unittest.TestCase):
    def test_the_shared_standings_are_the_notes_of_the_index(self):
        rows = b"indexVersion = 1\ncopiedOut = 000001.pstd\ncopiedOut = 000002.pstd\n" \
               b"copiedOut = %s.%s.prec\ncopiedOut = 000002.pstd\n" % (FLIGHT.encode(), HASH.encode())
        mirror = {"standings/000001.pstd": b"", "standings/000001.pstd.tmp": b"", "player.cfg": b""}
        self.assertEqual(2, rf.shared_standings(dict(mirror, **{"index.cfg": rows})))
        self.assertEqual(0, rf.shared_standings(dict(mirror, **{"index.cfg": b"indexVersion = 1\n"})))
        # Without an index that reads, whatever the save keeps counts.
        self.assertEqual(1, rf.shared_standings(mirror))
        self.assertEqual(1, rf.shared_standings(dict(mirror, **{"index.cfg": b"FILE\n{\n"})))
        self.assertEqual(0, rf.shared_standings({}))

    def test_a_mission_that_was_committed_and_is_flown_on(self):
        row = "MISSIONS\n{\nMISSION\n{\nid = m\ntreeId = t2\n}\n}\n"
        for mark in ("isActive = True", "isPending = True"):
            with self.subTest(mark=mark):
                got = self._facts(self._tree("t2", "r2", mark) + row)
                self.assertEqual({"t2", "r2"}, got.flown_on)
                self.assertEqual((frozenset(), frozenset()), (got.committed, got.uncommitted))
                # An open Re-Fly inside it was never shared, and no row means no commit.
                got = self._facts(self._tree("t2", "r2", mark, "NotCommitted") + row)
                self.assertEqual({"r2"}, got.uncommitted)
                got = self._facts(self._tree("t3", "r3", mark) + row)
                self.assertEqual({"t3", "r3"}, got.uncommitted)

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
        parts = [self._source(*os.path.relpath(path, SOURCE).split(os.sep)) for path in
                 sorted(glob.glob(os.path.join(SOURCE, "RaceCore", "StandingCodec*.cs")))]
        self.assertGreater(len(parts), 2)
        text = "\n".join(parts)
        consts = self._constants(text, "(?:Key|Node)")
        found = set(consts.values())
        self.assertGreater(len(found), 40)
        self.assertEqual(set(), found - self._names(rf.STANDING))

        # And where each is written: the rows are followed from node to node through the writers.
        for name in ("RaceLink.cs", "RaceManifest.cs"):
            consts.update(self._constants(self._source("RaceCore", name), "(?:Key|Node)"))
        at = {"node": ("STANDING",)}
        written = set()
        for line in text.splitlines():
            if re.match(r"\s+(?:internal|private) static ", line):
                at["node"] = ("STANDING",)
            made = re.search(r"ConfigNode (\w+) = (?:(\w+)\.AddNode|new ConfigNode)\((?:\w+\.)?(Node\w+)\)", line)
            if made and made.group(3) != "NodeStanding":
                at[made.group(1)] = at[made.group(2) or "node"] + (consts[made.group(3)],)
                written.add(at[made.group(1)])
            value = re.search(r"\b(\w+)\.AddValue\((?:\w+\.)?(Key\w+),", line) \
                or re.search(r"\bAddIfSet\((\w+), (Key\w+),", line)
            # A row that came in as a parameter is written for several nodes; the names above cover it.
            if re.search(r"static void (?:WriteOrbit|AddNames|AddMarks|AddShare)\(", line):
                at.pop("row", None)
            if "static void AddLaunches(" in line:
                at["row"] = ("STANDING", "LOOPS", "LOOP")
            if "static void AddBesides(" in line:
                at["ship"] = ("STANDING", "LOOPS", "LOOP", "WAY", "SHIP")
            if "static void WriteMilestone(" in line:
                at["row"] = ("STANDING", "MILESTONES", "M")
            if value and value.group(1) in at:
                written.add(at[value.group(1)] + (consts[value.group(2)],))
        self.assertGreater(len(written), 50)
        self.assertLessEqual({("STANDING", "LEFTOVERS", "L", "vtype"), ("STANDING", "FLAGS", "F", "pickupUT"),
                              ("STANDING", "SEEN", "RIVAL", "seq"), ("STANDING", "STATS", "S", "recordingId"),
                              ("STANDING", "MILESTONES", "M", "COAST", "REACHED", "sphereRadius")}, written)
        for path in sorted(written):
            with self.subTest(path="/".join(path)):
                node = rf.STANDING
                for name in path[:-1]:
                    node = node.nodes[name]
                self.assertIn(path[-1], node.values | set(node.nodes))

    def test_the_table_of_a_game_with_mods(self):
        text = self._source("RaceCore", "RaceGameTable.cs")
        keys = set(re.findall(r'\bAdd(?:All)?\(body, "(\w+)"', text))
        self.assertIn('GetBytes("id = "', text)
        self.assertEqual(rf.CONTENT.values, keys | {"id"})

    def test_the_race_file_and_the_join_record(self):
        keys = self._constants(self._source("RaceCore", "RaceManifest.cs"), "(?:Key|Node)")
        keys.update(self._constants(self._source("RaceCore", "RaceLink.cs"), "Key"))
        text = self._source("RaceCore", "RaceManifest.cs")
        for method, allowed, more in (("WriteRace", rf.RACE, {"contentTableId", "allowUnscoredPlay",
                                                              "MOD", "id", "version"}),
                                      ("WritePlayer", rf.PLAYER, {"suit"})):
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
        nodes = set(self._constants(text, "Node").values())
        self.assertLessEqual({"PROOFS", "P"}, nodes)
        self.assertEqual(self._names(rf.TREE), found | nodes | {"prec", "ghost"})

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
        named = self._constants(table, "")
        fields = ("stateField", "presentField", "brokenField", "savedSpinField", "spinField",
                  "vetoField", "levelField", "targetField", "leftFlag", "leftKnownFlag",
                  "savedStateKey", "limitField", "savedKey", "standField", "onlyWhileFlag",
                  "savedStateField", "rateField", "reachField", "otherReachFlag", "steerField",
                  "steerRangeField", "steerPitchField", "steerYawField", "steerRollField")
        for name in fields:
            found |= set(re.findall(r"\b" + name + r'\s*=\s*"([^"]+)"', table))
            found |= {named[k] for k in re.findall(r"\b" + name + r"\s*=\s*(\w+)[,;\s]", table)
                      if k in named}
        # A row made by a helper names its field in the call.
        for helper, takes, body in re.findall(
                r"private static Mod(?:Clip|Pose|PartModule)Row (\w+)\(([^)]*)\)(.*?);\n", table, re.S):
            order = [p.split("=")[0].split()[-1] for p in takes.split(",") if p.strip()]
            for name, given in re.findall(r"\b(%s)\s*=\s*(\w+)\b" % "|".join(fields), body):
                if given not in order:
                    continue
                for call in re.findall(r"(?<!Row )\b" + helper + r"\(([^()]*)\)", table):
                    value = call.split(",")[order.index(given)].strip() if call.count(",") >= order.index(given) else ""
                    found |= {value.strip('"')} if value.startswith('"') else {named[value]} if value in named else set()
        # The speed of a part that turns for good is its config's (ModPartSpinRow), read of no craft.
        found.discard("rotationsPerMinute")
        balloon = self._source("Recording", "KerBalloonModule.cs")
        found |= {named.get(v, v) for v in re.findall(
            r'const string (?:Inflat|HasInflat|Deflat|Burst)\w*Field = (?:ModPartModuleTable\.)?"?(\w+)"?;',
            balloon)}
        for names in re.findall(r"Saved\w+Fields = \{([^}]*)\}", self._source("Recording", "SupercavityModule.cs")):
            found |= set(re.findall(r'"(\w+)"', names))
        paint = self._source("Recording", "PartPaint.cs")
        for keys in re.findall(r"Keys = new\[\] \{([^}]*)\}", paint):
            found |= set(re.findall(r'"(\w+)"', keys))
        found.add(self._constants(table, "PanelKept")["PanelKeptKey"])
        self.assertEqual(self._names(rf.GHOST) - {"SNAPSHOT_SIDECAR", "VESSEL"}, found)

    def test_the_marks_of_a_mission_that_is_flown_on(self):
        text = self._find("ParsekScenario.TreeRestore.cs")
        self.assertIn("RecordingStore.RemoveCommittedTreeById(", text)
        self.assertRegex(self._find("TreeCommitService.cs"),
                         r"MissionStore\.EnsureDefaultForCommittedTree\(")
        missions = self._find("MissionStore.cs") + self._find("Mission.cs")
        self.assertIn('"MISSION"', missions)
        self.assertIn('"treeId"', missions)
        index = self._find("OwnMirrorIndex.cs")
        self.assertIn('"copiedOut"', index)

    def test_the_format_numbers(self):
        for name, pattern, value in (
                ("RaceFormat.cs", r"const int Current\s*=\s*(\d+)", rf.RACE_FORMAT),
                ("RecordingSchema.cs", r"CurrentRecordingSchemaGeneration\s*=\s*(\d+)",
                 rf.SCHEMA_GENERATION),
                ("SnapshotSidecarCodec.cs", r"CurrentFormatVersion\s*=\s*(\d+)", rf.SNAPSHOT_FORMAT),
                ("RaceSlots.cs", r"const int CreatorSlot\s*=\s*(\d+)", int(rf.CREATOR_SLOT)),
                ("RecordingTree.cs", r"CurrentTreeFormatVersion\s*=\s*(\d+)", 0)):
            with self.subTest(name=name):
                self.assertEqual([str(value)], re.findall(pattern, self._find(name)))

    def _find(self, name):
        (path,) = glob.glob(os.path.join(SOURCE, "*", name))
        return self._source(*os.path.relpath(path, SOURCE).split(os.sep))

    def test_the_layout_and_the_replayed_events(self):
        self.assertIn("RecordingLayout = %d" % rf.SHARED_LAYOUT,
                      self._source("RaceCore", "RaceFormat.cs"))
        types = dict(re.findall(r"(\w+)\s*=\s*(\d+)", self._find("SegmentEvent.cs")))
        self.assertEqual(rf.LAST_EVENT_TYPE, max(map(int, types.values())))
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
