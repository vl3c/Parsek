"""Tests for `savepatch.py`, the pure FLIGHTSTATE patcher behind
`[[fixture.liveState]]`.

THE TESTS RUN ON TWO SUBJECTS ON PURPOSE, and the pair is the point:

  * A SYNTHETIC save (`_SYNTHETIC`, built here) exercises the mechanism's own
    branches - set / clamp / clear / insert-the-CSV / preserve-CRLF - in bytes
    small enough that "nothing else changed" is checkable by eye as well as by
    assertion.
  * THE COMMITTED FIXTURE `rover-relay-c-recorded` exercises it against the
    bytes the matrix lanes actually stage. That half carries the strongest cell
    in this file: applying `restore-dock-endpoint:<N>` to a fixture the BUILDER
    already restored from the same window must be a BYTE-IDENTICAL no-op, and
    clearing an endpoint and then restoring it must return the file to its
    committed bytes exactly. That is the "one implementation" claim proved
    mechanically rather than asserted in a comment.

Runnable with the stdlib runner only::

    cd harness && python -m unittest discover -s lib -q
"""

import os
import shutil
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
HARNESS_ROOT = os.path.dirname(HERE)
TOOLS_DIR = os.path.join(HARNESS_ROOT, "tools")
for _p in (HARNESS_ROOT, HERE, TOOLS_DIR):
    if _p not in sys.path:
        sys.path.insert(0, _p)

import hlib  # noqa: E402
import savepatch  # noqa: E402
import build_career_pad_craft as nodebase  # noqa: E402
import build_rover_relay_c_recorded as relayc  # noqa: E402
from _fixture_corpus import load_toml, scenario_names  # noqa: E402

FIXTURE_NAME = "rover-relay-c-recorded"
FIXTURE_SFS = os.path.join(HARNESS_ROOT, "fixtures", "saves", FIXTURE_NAME,
                           "persistent.sfs")

# The three rovers, by the pids every matrix lane addresses them with.
PID_A = 4280917262   # the DELIVERY destination
PID_B = 90564594     # the PICKUP source
PID_C = 612987736    # the transport (never patched by any lane)


def _read_fixture() -> str:
    with open(FIXTURE_SFS, "rb") as fh:
        return fh.read().decode("utf-8")


def _lines(text: str):
    return text.replace("\r\n", "\n").split("\n")


def _diff_lines(before: str, after: str):
    """[(index, beforeLine, afterLine)] for every line that changed, plus a
    marker row when the line COUNT changed (an insert/delete)."""
    a, b = _lines(before), _lines(after)
    out = []
    if len(a) != len(b):
        out.append(("count", len(a), len(b)))
    for i, (x, y) in enumerate(zip(a, b)):
        if x != y:
            out.append((i, x, y))
    return out


# A minimal, KSP-shaped save: GAME > FLIGHTSTATE > VESSEL > PART > {RESOURCE,
# MODULE}. Depths match a real save exactly (module keys at five tabs), which is
# what makes the CSV-insert branch below a real test of the depth-exact anchor
# rather than of a toy.
_SYNTHETIC = "\n".join([
    "GAME",
    "{",
    "\tFLIGHTSTATE",
    "\t{",
    "\t\tactiveVessel = 0",
    "\t\tVESSEL",
    "\t\t{",
    "\t\t\tname = Alpha",
    "\t\t\tpersistentId = 111",
    "\t\t\tPART",
    "\t\t\t{",
    "\t\t\t\tname = tank",
    "\t\t\t\tRESOURCE",
    "\t\t\t\t{",
    "\t\t\t\t\tname = LiquidFuel",
    "\t\t\t\t\tamount = 50",
    "\t\t\t\t\tmaxAmount = 100",
    "\t\t\t\t}",
    "\t\t\t\tMODULE",
    "\t\t\t\t{",
    "\t\t\t\t\tname = ModuleInventoryPart",
    "\t\t\t\t\tstagingEnabled = True",
    "\t\t\t\t\tinventory = evaChute",
    "\t\t\t\t\tSTOREDPARTS",
    "\t\t\t\t\t{",
    "\t\t\t\t\t\tSTOREDPART",
    "\t\t\t\t\t\t{",
    "\t\t\t\t\t\t\tpartName = evaChute",
    "\t\t\t\t\t\t\tslotIndex = 0",
    "\t\t\t\t\t\t}",
    "\t\t\t\t\t}",
    "\t\t\t\t}",
    "\t\t\t}",
    "\t\t}",
    "\t\tVESSEL",
    "\t\t{",
    "\t\t\tname = Beta",
    "\t\t\tpersistentId = 222",
    "\t\t\tPART",
    "\t\t\t{",
    "\t\t\t\tname = tank",
    "\t\t\t\tRESOURCE",
    "\t\t\t\t{",
    "\t\t\t\t\tname = LiquidFuel",
    "\t\t\t\t\tamount = 10",
    "\t\t\t\t\tmaxAmount = 100",
    "\t\t\t\t}",
    "\t\t\t}",
    "\t\t}",
    "\t}",
    "}",
    "",
])


class SharedImplementationTests(unittest.TestCase):
    """THE DRIFT GUARD. The whole justification for a lib-side module doing a
    builder's job is that there is exactly ONE implementation; identity (`is`,
    not equality) is the only form of that claim a refactor cannot quietly
    break."""

    def test_the_node_helpers_are_the_builders_own(self):
        self.assertIs(nodebase.find_node, savepatch.find_node)
        self.assertIs(nodebase.child_nodes, savepatch.child_nodes)
        self.assertIs(nodebase.get_value, savepatch.get_value)
        self.assertIs(nodebase.set_value, savepatch.set_value)

    def test_the_relay_builder_calls_this_module_rather_than_a_copy(self):
        self.assertIs(savepatch.inventory_modules, relayc._inventory_modules)
        self.assertIs(savepatch.dock_endpoint_stored_parts,
                      relayc._window_dock_endpoint_stored_parts)
        self.assertIs(savepatch.rewrite_container, relayc._rewrite_container)
        self.assertIs(savepatch.SNAPSHOT_INDENT_STRIP, relayc.SNAPSHOT_INDENT_STRIP)
        self.assertIs(savepatch.MODULE_KEY_INDENT, relayc.MODULE_KEY_INDENT)

    def test_the_tools_path_edit_cannot_shadow_anything(self):
        """`hlib` imports `savepatch`, so `savepatch`'s `sys.path` edit runs in
        every harness process. It APPENDS rather than inserting at 0, and this
        cell closes the other half: `tools/` must share no module name with
        `lib/`, with `harness/` itself, or with the stdlib, so no ordering
        question can arise in the first place."""
        tools = {f[:-3] for f in os.listdir(TOOLS_DIR) if f.endswith(".py")}
        lib = {f[:-3] for f in os.listdir(HERE) if f.endswith(".py")}
        root = {f[:-3] for f in os.listdir(HARNESS_ROOT) if f.endswith(".py")}
        self.assertEqual(set(), tools & lib)
        self.assertEqual(set(), tools & root)
        self.assertEqual(set(), tools & set(sys.stdlib_module_names))

    def test_the_layout_table_is_one_object(self):
        # The derivation comment lives in the builder; the VALUES live here. If a
        # future edit re-typed the tuple into the builder, this reds.
        self.assertIs(savepatch.INVENTORY_LAYOUTS[FIXTURE_NAME],
                      relayc.CRAFT_AUTHORED_INVENTORY_LAYOUT)
        self.assertEqual(((0, "0", "evaChute"),
                          (1, "0", "evaScienceKit"),
                          (1, "1", "DeployedCentralStation")),
                         savepatch.INVENTORY_LAYOUTS[FIXTURE_NAME])

    def test_window_indexing_agrees_with_the_builders_own_walk(self):
        # `windowIndex` in a spec must mean what `REPAIR_TARGETS` means. The
        # builder's walk carries extra tuple fields, so identity is impossible
        # here; span equality over the committed bytes is the next best thing.
        lines = _lines(_read_fixture())
        scn = relayc.parsek_scenario(lines)
        builder_windows = [w for _t, _r, _p, w in relayc._window_records(lines, scn)[0]]
        self.assertEqual(builder_windows, savepatch.route_windows(lines))
        self.assertEqual(2, len(builder_windows),
                         "the fixture's two route windows are what every "
                         "restore-dock-endpoint index addresses")


class SyntheticResourceTests(unittest.TestCase):
    def test_setting_one_resource_changes_exactly_one_line(self):
        after, notes = savepatch.apply_live_state(
            _SYNTHETIC, [{"pid": 111, "resources": {"LiquidFuel": 0}}])
        diff = _diff_lines(_SYNTHETIC, after)
        self.assertEqual(1, len(diff), diff)
        idx, was, now = diff[0]
        self.assertEqual("\t\t\t\t\tamount = 50", was)
        self.assertEqual("\t\t\t\t\tamount = 0", now)
        self.assertEqual(["pid=111 name=Alpha resources=[LiquidFuel 50->0] "
                          "inventory=keep"], notes)

    def test_the_other_vessel_is_untouched(self):
        after, _ = savepatch.apply_live_state(
            _SYNTHETIC, [{"pid": 111, "resources": {"LiquidFuel": 0}}])
        self.assertIn("\t\t\t\t\tamount = 10", after,
                      "Beta's tank must not move when Alpha is patched")

    def test_two_entries_apply_independently(self):
        after, notes = savepatch.apply_live_state(
            _SYNTHETIC, [{"pid": 111, "resources": {"LiquidFuel": 100}},
                         {"pid": 222, "resources": {"LiquidFuel": 0}}])
        self.assertEqual(2, len(_diff_lines(_SYNTHETIC, after)))
        self.assertEqual(2, len(notes))

    def test_full_and_empty_write_every_tank_of_a_multi_tank_vessel(self):
        path = os.path.join(HARNESS_ROOT, "fixtures", "saves",
                            "bdock-redock-transfer-recorded", "persistent.sfs")
        with open(path, encoding="utf-8", newline="") as f:
            text = f.read()
        after, notes = savepatch.apply_live_state(
            text, [{"pid": 2710512000, "resources": {"Ore": "full"}},
                   {"pid": 2710513000, "resources": {"Ore": "empty"}}])
        lines = _lines(after)
        ore = {pid: [savepatch.get_value(lines, n, "amount")
                     for n in savepatch._resource_nodes(lines, span, "Ore")]
               for _name, pid, span in savepatch.flightstate_vessels(lines)}
        self.assertEqual(["75"] * 3, ore["2710512000"])
        self.assertEqual(["0"] * 3, ore["2710513000"])
        self.assertEqual("pid=2710512000 name=Station A resources=[Ore 0->75 Ore 75->75 "
                         "Ore 75->75] inventory=keep", notes[0])

    def test_a_tank_word_needs_a_tank_and_a_number_still_needs_one_tank(self):
        for value in savepatch.TANK_WORDS:
            with self.assertRaises(savepatch.LiveStatePatchError):
                savepatch.apply_live_state(
                    _SYNTHETIC, [{"pid": 111, "resources": {"Ore": value}}])
            self.assertEqual([], savepatch.validate_live_state(
                {"liveState": [{"pid": 1, "resources": {"Ore": value}}]}))
            # One named tank takes a number only.
            self.assertTrue(savepatch.validate_live_state({"liveState": [
                {"pid": 1, "partResources": [
                    {"part": "tank", "resources": {"Ore": value}}]}]}))
        self.assertTrue(savepatch.validate_live_state(
            {"liveState": [{"pid": 1, "resources": {"Ore": "half"}}]}))

    def test_above_max_is_a_hard_error_not_a_clamp(self):
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(
                _SYNTHETIC, [{"pid": 111, "resources": {"LiquidFuel": 101}}])
        self.assertIn("exceeds maxAmount", str(ctx.exception))
        self.assertIn("101", str(ctx.exception))

    def test_a_negative_amount_is_refused_by_the_applier_too(self):
        # The validator already rejects `< 0` at spec time; the applier is also
        # reachable WITHOUT the validator in front of it (the builder, a direct
        # caller), and a negative `amount =` is a save KSP never writes.
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(
                _SYNTHETIC, [{"pid": 111, "resources": {"LiquidFuel": -1}}])
        self.assertIn("negative", str(ctx.exception))
        self.assertIn("-1", str(ctx.exception))

    def test_a_multi_tank_vessel_is_refused_not_split(self):
        # Two LiquidFuel RESOURCE nodes on one vessel: "LiquidFuel = 20" has two
        # defensible readings (per tank / across the vessel), so the applier
        # refuses and names the count rather than picking one.
        # Anchored on Alpha's own `amount = 50` (Beta's tank reads 10), so the
        # splice lands on the vessel the entry names.
        first_tank_end = ("\t\t\t\t\tamount = 50\n"
                          "\t\t\t\t\tmaxAmount = 100\n\t\t\t\t}\n")
        second_tank = "\n".join([
            "\t\t\t\tRESOURCE",
            "\t\t\t\t{",
            "\t\t\t\t\tname = LiquidFuel",
            "\t\t\t\t\tamount = 5",
            "\t\t\t\t\tmaxAmount = 100",
            "\t\t\t\t}",
            "",
        ])
        self.assertEqual(1, _SYNTHETIC.count(first_tank_end))
        two_tanks = _SYNTHETIC.replace(first_tank_end, first_tank_end + second_tank, 1)
        self.assertNotEqual(_SYNTHETIC, two_tanks, "the second tank was spliced")
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(
                two_tanks, [{"pid": 111, "resources": {"LiquidFuel": 20}}])
        self.assertIn("2 LiquidFuel RESOURCE node(s)", str(ctx.exception))
        self.assertIn("Alpha", str(ctx.exception))

    def test_exactly_at_max_is_accepted(self):
        after, _ = savepatch.apply_live_state(
            _SYNTHETIC, [{"pid": 111, "resources": {"LiquidFuel": 100}}])
        self.assertIn("\t\t\t\t\tamount = 100", after)

    def test_an_absent_resource_names_the_vessel(self):
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(
                _SYNTHETIC, [{"pid": 111, "resources": {"Oxidizer": 1}}])
        self.assertIn("Alpha", str(ctx.exception))
        self.assertIn("Oxidizer", str(ctx.exception))

    def test_an_unknown_pid_is_a_hard_error(self):
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(
                _SYNTHETIC, [{"pid": 999, "resources": {"LiquidFuel": 1}}])
        self.assertIn("999", str(ctx.exception))

    def test_no_entries_returns_the_text_unchanged(self):
        after, notes = savepatch.apply_live_state(_SYNTHETIC, [])
        self.assertEqual(_SYNTHETIC, after)
        self.assertEqual([], notes)

    def test_amount_formatting_matches_the_saves_own_style(self):
        self.assertEqual("0", savepatch.format_amount(0))
        self.assertEqual("400", savepatch.format_amount(400))
        self.assertEqual("400", savepatch.format_amount(400.0))
        self.assertEqual("45.6", savepatch.format_amount(45.6))


class SyntheticInventoryTests(unittest.TestCase):
    def test_clear_empties_the_container_and_drops_the_csv_key(self):
        after, notes = savepatch.apply_live_state(
            _SYNTHETIC, [{"pid": 111, "inventory": "clear"}])
        self.assertNotIn("STOREDPART\n", after.replace("STOREDPARTS", "X"))
        self.assertNotIn("inventory = ", after,
                         "KSP omits the key entirely for an empty container; a "
                         "blank `inventory = ` is a shape it never writes")
        self.assertIn("\t\t\t\t\tSTOREDPARTS\n\t\t\t\t\t{\n\t\t\t\t\t}", after)
        self.assertEqual(["pid=111 name=Alpha resources=[-] "
                          "inventory=clear (1 container(s))"], notes)

    def test_clear_then_a_manual_restore_round_trips_the_csv_insert(self):
        # The insert branch (`inventory` key ABSENT, anchored on stagingEnabled)
        # is the one that spliced a CSV into the middle of a stored part while it
        # was being written. Clearing then re-placing the same block must return
        # the file to its own bytes.
        lines = _lines(_SYNTHETIC)
        vessel = [s for _n, pid, s in savepatch.flightstate_vessels(lines)
                  if pid == "111"][0]
        module = savepatch.inventory_modules(lines, vessel)[0]
        block = lines[module[0]:module[1]]
        stored_start = next(i for i, l in enumerate(block)
                            if l.strip() == "STOREDPART")
        stored_end = next(i for i in range(stored_start, len(block))
                          if block[i].strip() == "}") + 1
        entry = (0, "evaChute", block[stored_start:stored_end])

        cleared = savepatch.rewrite_container(lines, module, [])
        vessel2 = [s for _n, pid, s in savepatch.flightstate_vessels(cleared)
                   if pid == "111"][0]
        module2 = savepatch.inventory_modules(cleared, vessel2)[0]
        restored = savepatch.rewrite_container(cleared, module2, [entry])
        self.assertEqual(lines, restored)

    def test_a_vessel_with_no_container_is_a_hard_error(self):
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(
                _SYNTHETIC, [{"pid": 222, "inventory": "clear"}])
        self.assertIn("Beta", str(ctx.exception))

    def test_keep_is_the_default_and_changes_nothing(self):
        after, notes = savepatch.apply_live_state(
            _SYNTHETIC, [{"pid": 111, "resources": {"LiquidFuel": 50}}])
        self.assertEqual(_SYNTHETIC, after, "50 -> 50 plus inventory=keep is a no-op")
        self.assertIn("inventory=keep", notes[0])

    def test_restore_without_a_layout_row_names_the_save(self):
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(
                _SYNTHETIC, [{"pid": 111, "inventory": "restore-dock-endpoint:0"}],
                save_name="not-a-known-fixture")
        self.assertIn("not-a-known-fixture", str(ctx.exception))


class LineEndingTests(unittest.TestCase):
    """A whole-file re-ending would turn a one-line patch into a multi-megabyte
    diff, and `rover-relay-c-recorded` is LF where every builder-authored fixture
    is CRLF, so both directions matter."""

    def test_lf_stays_lf(self):
        after, _ = savepatch.apply_live_state(
            _SYNTHETIC, [{"pid": 111, "resources": {"LiquidFuel": 1}}])
        self.assertNotIn("\r\n", after)

    def test_crlf_stays_crlf(self):
        crlf = _SYNTHETIC.replace("\n", "\r\n")
        after, _ = savepatch.apply_live_state(
            crlf, [{"pid": 111, "resources": {"LiquidFuel": 1}}])
        self.assertNotIn("\n\n", after.replace("\r\n", "\n\n").replace("\n\n", "\r\n"))
        self.assertEqual(after.count("\r\n"), crlf.count("\r\n"))
        self.assertNotIn("\r\r", after)


class CommittedFixtureTests(unittest.TestCase):
    """The bytes the matrix lanes actually stage."""

    @classmethod
    def setUpClass(cls):
        cls.text = _read_fixture()

    def test_the_fixture_is_lf(self):
        self.assertNotIn("\r\n", self.text,
                         "the harvest wrote this save LF-only; the patcher must "
                         "preserve that")

    def test_draining_the_pickup_source_changes_exactly_one_line(self):
        after, notes = savepatch.apply_live_state(
            self.text, [{"pid": PID_B, "resources": {"LiquidFuel": 0}}],
            save_name=FIXTURE_NAME)
        diff = _diff_lines(self.text, after)
        self.assertEqual(1, len(diff), diff)
        _idx, was, now = diff[0]
        self.assertEqual("amount = 200", was.strip())
        self.assertEqual("amount = 0", now.strip())
        self.assertIn("name=B", notes[0])
        self.assertIn("LiquidFuel 200->0", notes[0])

    def test_the_partial_origin_amount_lands_verbatim(self):
        after, _ = savepatch.apply_live_state(
            self.text, [{"pid": PID_B, "resources": {"LiquidFuel": 100}}],
            save_name=FIXTURE_NAME)
        diff = _diff_lines(self.text, after)
        self.assertEqual(1, len(diff), diff)
        self.assertEqual("amount = 100", diff[0][2].strip())

    def test_filling_the_destination_changes_exactly_one_line(self):
        after, _ = savepatch.apply_live_state(
            self.text, [{"pid": PID_A, "resources": {"LiquidFuel": 400}}],
            save_name=FIXTURE_NAME)
        diff = _diff_lines(self.text, after)
        self.assertEqual(1, len(diff), diff)
        self.assertEqual("amount = 400", diff[0][2].strip())

    def test_over_capacity_on_the_destination_is_refused(self):
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(
                self.text, [{"pid": PID_A, "resources": {"LiquidFuel": 401}}],
                save_name=FIXTURE_NAME)
        self.assertIn("maxAmount 400", str(ctx.exception))

    def test_the_parsek_payload_is_never_touched(self):
        # The route windows are the patcher's INPUT, so editing one would make a
        # restore unfalsifiable. Assert the ParsekScenario span is byte-identical
        # after the most invasive combination any lane declares.
        after, _ = savepatch.apply_live_state(
            self.text,
            [{"pid": PID_B, "resources": {"LiquidFuel": 0}, "inventory": "clear"},
             {"pid": PID_A, "resources": {"LiquidFuel": 0}, "inventory": "clear"}],
            save_name=FIXTURE_NAME)
        before_lines, after_lines = _lines(self.text), _lines(after)
        b_scn = savepatch.parsek_scenario_node(before_lines)
        a_scn = savepatch.parsek_scenario_node(after_lines)
        self.assertEqual(before_lines[b_scn[0]:b_scn[1]],
                         after_lines[a_scn[0]:a_scn[1]],
                         "no recording, window, branch point, origin proof or "
                         "ledger row may move")

    def test_restoring_an_already_restored_endpoint_is_a_byte_identical_noop(self):
        # THE ONE-IMPLEMENTATION PROOF. `build_rover_relay_c_recorded.py` step 3
        # restored B from window 0 and A from window 1 at BUILD time; running the
        # stage-side mode over the same windows must reproduce those bytes
        # exactly, because it is the same code.
        for pid, window in ((PID_B, 0), (PID_A, 1)):
            after, _ = savepatch.apply_live_state(
                self.text,
                [{"pid": pid, "inventory": "restore-dock-endpoint:%d" % window}],
                save_name=FIXTURE_NAME)
            self.assertEqual(self.text, after,
                             "restore-dock-endpoint:%d on pid %d moved bytes the "
                             "builder had already placed" % (window, pid))

    def test_clear_then_restore_returns_the_committed_bytes(self):
        for pid, window in ((PID_B, 0), (PID_A, 1)):
            cleared, _ = savepatch.apply_live_state(
                self.text, [{"pid": pid, "inventory": "clear"}],
                save_name=FIXTURE_NAME)
            self.assertNotEqual(self.text, cleared)
            restored, _ = savepatch.apply_live_state(
                cleared,
                [{"pid": pid, "inventory": "restore-dock-endpoint:%d" % window}],
                save_name=FIXTURE_NAME)
            self.assertEqual(self.text, restored)

    def test_clearing_the_destination_frees_every_slot(self):
        after, notes = savepatch.apply_live_state(
            self.text, [{"pid": PID_A, "inventory": "clear"}],
            save_name=FIXTURE_NAME)
        lines = _lines(after)
        vessel = [s for _n, pid, s in savepatch.flightstate_vessels(lines)
                  if pid == str(PID_A)][0]
        modules = savepatch.inventory_modules(lines, vessel)
        self.assertEqual(2, len(modules), "rover A carries two containers")
        for module in modules:
            holder = savepatch.child_nodes(lines, module, "STOREDPARTS")[0]
            self.assertEqual([], savepatch.child_nodes(lines, holder, "STOREDPART"))
            self.assertIsNone(savepatch.get_value(lines, module, "inventory"))
        self.assertIn("clear (2 container(s))", notes[0])

    def test_a_window_index_past_the_end_is_refused(self):
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(
                self.text, [{"pid": PID_B, "inventory": "restore-dock-endpoint:9"}],
                save_name=FIXTURE_NAME)
        self.assertIn("window 9", str(ctx.exception))

    def test_the_transport_is_addressable_but_no_lane_patches_it(self):
        # C is left exactly as saved by every lane in the matrix (the pickup
        # writer removes from the SOURCE and the delivery writer stores into the
        # DESTINATION, so nothing a dispatch reads touches the transport's hold).
        # The mechanism does not FORBID it; this cell records that it works, so a
        # future lane that needs it does not have to rediscover the pid.
        after, notes = savepatch.apply_live_state(
            self.text, [{"pid": PID_C, "resources": {"LiquidFuel": 0}}],
            save_name=FIXTURE_NAME)
        self.assertIn("name=C", notes[0])
        self.assertEqual(1, len(_diff_lines(self.text, after)))


class ValidateLiveStateTests(unittest.TestCase):
    """The spec surface, checked pre-launch by `hlib.validate_spec`."""

    def test_absent_is_valid(self):
        self.assertEqual([], savepatch.validate_live_state(
            {"saveTemplate": "fixtures/saves/x", "injectedRecordings": "none"}))

    def test_the_matrix_shapes_are_accepted(self):
        for entries in ([{"pid": PID_B, "resources": {"LiquidFuel": 0}}],
                        [{"pid": PID_B, "resources": {"LiquidFuel": 100}}],
                        [{"pid": PID_B, "inventory": "clear"}],
                        [{"pid": PID_B, "resources": {"LiquidFuel": 200},
                          "inventory": "clear"}],
                        [{"pid": PID_A, "resources": {"LiquidFuel": 400}}],
                        [{"pid": PID_A, "inventory": "restore-dock-endpoint:1"}],
                        [{"pid": PID_A, "inventory": "keep",
                          "resources": {"LiquidFuel": 300}}],
                        [{"pid": PID_A, "resources": {"LiquidFuel": 0}},
                         {"pid": PID_B, "resources": {"LiquidFuel": 0}}]):
            self.assertEqual([], savepatch.validate_live_state(
                {"liveState": entries}), entries)

    def test_rejected_shapes(self):
        cases = {
            "not-a-list": {"liveState": {"pid": 1}},
            "empty": {"liveState": []},
            "not-a-table": {"liveState": ["x"]},
            "unknown-key": {"liveState": [{"pid": 1, "fuel": 2}]},
            "no-pid": {"liveState": [{"resources": {"LiquidFuel": 0}}]},
            "zero-pid": {"liveState": [{"pid": 0, "resources": {"LiquidFuel": 0}}]},
            "bool-pid": {"liveState": [{"pid": True, "resources": {"LiquidFuel": 0}}]},
            "string-pid": {"liveState": [{"pid": "90564594",
                                          "resources": {"LiquidFuel": 0}}]},
            "dup-pid": {"liveState": [{"pid": 5, "resources": {"LiquidFuel": 0}},
                                      {"pid": 5, "inventory": "clear"}]},
            "resources-not-table": {"liveState": [{"pid": 5, "resources": 1}]},
            "resources-empty": {"liveState": [{"pid": 5, "resources": {}}]},
            "amount-not-number": {"liveState": [{"pid": 5,
                                                 "resources": {"LiquidFuel": "0"}}]},
            "amount-bool": {"liveState": [{"pid": 5,
                                           "resources": {"LiquidFuel": True}}]},
            "amount-negative": {"liveState": [{"pid": 5,
                                               "resources": {"LiquidFuel": -1}}]},
            "inventory-not-string": {"liveState": [{"pid": 5, "inventory": 1}]},
            "inventory-unknown": {"liveState": [{"pid": 5, "inventory": "wipe"}]},
            "inventory-undock-mode": {"liveState": [
                {"pid": 5, "inventory": "restore-undock-endpoint:1"}]},
            "inventory-no-index": {"liveState": [
                {"pid": 5, "inventory": "restore-dock-endpoint:"}]},
            "inventory-bad-index": {"liveState": [
                {"pid": 5, "inventory": "restore-dock-endpoint:+1"}]},
            "patches-nothing": {"liveState": [{"pid": 5}]},
        }
        for name, fixture in cases.items():
            self.assertNotEqual([], savepatch.validate_live_state(fixture),
                                "%s must be rejected" % name)

    def test_a_float_amount_is_accepted(self):
        # `45.6` is a legitimate declaration (it is the endpoint value the source
        # flight itself left behind), so the validator must not require an int.
        self.assertEqual([], savepatch.validate_live_state(
            {"liveState": [{"pid": 5, "resources": {"LiquidFuel": 45.6}}]}))

    def test_parse_inventory_mode(self):
        self.assertEqual(("keep", None), savepatch.parse_inventory_mode("keep"))
        self.assertEqual(("clear", None), savepatch.parse_inventory_mode("clear"))
        self.assertEqual(("restore-dock-endpoint", 1),
                         savepatch.parse_inventory_mode("restore-dock-endpoint:1"))
        with self.assertRaises(ValueError):
            savepatch.parse_inventory_mode("restore-dock-endpoint:x")


class ValidateSpecWiringTests(unittest.TestCase):
    """The block is validated by `hlib.validate_spec`, where every other fixture
    key is - so a malformed declaration is INVALID-SPEC with KSP never launched
    rather than a staging abort after the instance was prepared."""

    def _spec(self, live_state):
        fixture = {"saveTemplate": "fixtures/saves/%s" % FIXTURE_NAME,
                   "injectedRecordings": "none", "craft": []}
        if live_state is not None:
            fixture["liveState"] = live_state
        return {
            "schema": hlib.SCHEMA_VERSION,
            "id": "LIVESTATE-probe",
            "tier": "nightly",
            "instanceProfile": "stock-minimal",
            "fixture": fixture,
            "driver": {"kind": "seam", "steps": [
                {"cmd": "LoadGame", "args": {"save": "${runSave}"}, "expect": "OK"},
                {"cmd": "FlushAndQuit", "expect": "OK"},
            ]},
            "expectations": {"allowedAnomalies": []},
            "runtime": {"budgetSeconds": 600},
            "retry": {"policy": "once"},
        }

    def test_a_good_block_adds_no_error(self):
        base = hlib.validate_spec(self._spec(None), {}, bug_ids=[])
        good = hlib.validate_spec(
            self._spec([{"pid": PID_B, "resources": {"LiquidFuel": 0}}]), {},
            bug_ids=[])
        self.assertEqual(base.errors, good.errors)

    def test_a_bad_block_reaches_validate_spec(self):
        bad = hlib.validate_spec(
            self._spec([{"pid": -1, "resources": {"LiquidFuel": 0}}]), {}, bug_ids=[])
        self.assertTrue(any("liveState" in e for e in bad.errors), bad.errors)

    def test_a_retired_career_block_is_refused(self):
        """`[fixture.career]` staged a funds pool for the supply-route funds gate,
        which is gone (todo LOGISTICS-WITHOUT-MONEY): a spec still declaring it
        is INVALID-SPEC rather than staged with the key silently ignored."""
        spec = self._spec(None)
        spec["fixture"]["career"] = {"funds": 7409}
        bad = hlib.validate_spec(spec, {}, bug_ids=[])
        self.assertTrue(any("fixture.career: retired" in e for e in bad.errors),
                        bad.errors)

    def test_a_bad_fill_reaches_validate_spec(self):
        """The `fill` half of the same wiring. A `slots` that is not a positive
        integer must never reach a prepared instance."""
        bad = hlib.validate_spec(
            self._spec([{"pid": PID_A, "fill": {"part": "evaChute",
                                                "slots": 0}}]), {}, bug_ids=[])
        self.assertTrue(any("fill.slots" in e for e in bad.errors), bad.errors)

    def test_a_good_fill_adds_no_error(self):
        base = hlib.validate_spec(self._spec(None), {}, bug_ids=[])
        good = hlib.validate_spec(
            self._spec([{"pid": PID_A, "fill": {"part": "evaChute",
                                                "slots": 3}}]), {}, bug_ids=[])
        self.assertEqual(base.errors, good.errors)




class SyntheticRemovalTests(unittest.TestCase):
    """`remove = true` - whole-VESSEL deletion, and the focus rule that makes it
    safe to ship.

    `activeVessel` is a POSITIONAL index into the FLIGHTSTATE vessel list, so a
    removal must keep it naming the same craft: a later removal leaves it alone,
    an earlier one decrements it, and removing the focused vessel itself is
    refused. Getting it wrong re-points the focus at a different craft and every
    token the lane derives becomes a statement about a different scene -
    silently, on a run that boots and looks healthy."""

    def test_a_later_vessel_is_removed_whole(self):
        out, notes = savepatch.apply_live_state(
            _SYNTHETIC, [{"pid": 222, "remove": True}])
        self.assertEqual(["pid=222 name=Beta removed=1"], notes)
        lines = _lines(out)
        self.assertEqual([("Alpha", "111")],
                         [(n, p) for n, p, _s in savepatch.flightstate_vessels(lines)])
        # The node went whole: no orphan brace, no orphan key.
        self.assertNotIn("persistentId = 222", out)
        self.assertNotIn("name = Beta", out)
        # And nothing else moved: the remaining vessel is byte-identical.
        self.assertIn("\t\t\t\t\tamount = 50", out)

    def test_removing_the_active_vessel_is_refused(self):
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(_SYNTHETIC, [{"pid": 111, "remove": True}])
        self.assertIn("focused vessel (activeVessel = 0)", str(ctx.exception))

    def test_removing_a_vessel_before_the_active_one_keeps_the_same_focus(self):
        # Same save with the focus on Beta: removing Alpha moves Beta to index 0,
        # so activeVessel must follow it there.
        text = _SYNTHETIC.replace("activeVessel = 0", "activeVessel = 1")
        out, notes = savepatch.apply_live_state(text, [{"pid": 111, "remove": True}])
        self.assertEqual(["pid=111 name=Alpha activeVessel=1->0 removed=1"], notes)
        lines = _lines(out)
        vessels = savepatch.flightstate_vessels(lines)
        self.assertEqual([("Beta", "222")], [(n, p) for n, p, _s in vessels])
        focused = vessels[savepatch._active_vessel_index(lines)]
        self.assertEqual("Beta", focused[0])
        self.assertNotIn("name = Alpha", out)

    def test_removing_the_focused_vessel_after_a_repoint_is_still_refused(self):
        # Two entries: the first re-points the focus onto Beta at index 0, and the
        # second, naming Beta, must then be refused as the focused vessel.
        text = _SYNTHETIC.replace("activeVessel = 0", "activeVessel = 1")
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(
                text, [{"pid": 111, "remove": True}, {"pid": 222, "remove": True}])
        self.assertIn("'Beta'", str(ctx.exception))

    def test_a_save_without_an_active_vessel_index_is_refused(self):
        text = _SYNTHETIC.replace("\t\tactiveVessel = 0\n", "")
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(text, [{"pid": 222, "remove": True}])
        self.assertIn("activeVessel", str(ctx.exception))

    def test_an_unknown_pid_is_refused(self):
        with self.assertRaises(savepatch.LiveStatePatchError):
            savepatch.apply_live_state(_SYNTHETIC, [{"pid": 999, "remove": True}])

    def test_a_removal_and_a_later_patch_compose(self):
        """Entries are applied in order and each re-resolves its own span, so a
        deletion cannot corrupt the addressing of the entry after it - the
        RVR-18 shape (remove one vessel, clear another's containers)."""
        out, notes = savepatch.apply_live_state(
            _SYNTHETIC, [{"pid": 222, "remove": True},
                         {"pid": 111, "resources": {"LiquidFuel": 0}}])
        self.assertEqual(2, len(notes))
        self.assertIn("removed=1", notes[0])
        self.assertIn("LiquidFuel 50->0", notes[1])
        self.assertIn("\t\t\t\t\tamount = 0", out)

    def test_line_endings_survive_a_removal(self):
        out, _ = savepatch.apply_live_state(
            _SYNTHETIC.replace("\n", "\r\n"), [{"pid": 222, "remove": True}])
        self.assertIn("\r\n", out)
        self.assertNotIn("\n\n", out.replace("\r\n", "\n\n").replace("\n\n", "\r\n"))


class ValidateNewModeTests(unittest.TestCase):
    """The spec-shape half of the two modes, checked where `hlib.validate_spec`
    checks it: an INVALID-SPEC with KSP never launched beats an abort after the
    instance was prepared."""

    def test_remove_must_be_true(self):
        for bad in (False, "yes", 1):
            errs = savepatch.validate_live_state(
                {"liveState": [{"pid": 1, "remove": bad}]})
            self.assertTrue(errs, "remove=%r was accepted" % (bad,))

    def test_remove_cannot_be_combined_with_a_patch(self):
        errs = savepatch.validate_live_state(
            {"liveState": [{"pid": 1, "remove": True, "inventory": "clear"}]})
        self.assertTrue(any("cannot be combined" in e for e in errs), errs)

    def test_remove_alone_is_a_complete_entry(self):
        self.assertEqual([], savepatch.validate_live_state(
            {"liveState": [{"pid": 1, "remove": True}]}))

    def test_an_entry_that_patches_nothing_still_reds(self):
        errs = savepatch.validate_live_state({"liveState": [{"pid": 1}]})
        self.assertTrue(any("patches nothing" in e for e in errs), errs)

    def test_the_fill_table_shape(self):
        good = {"part": "evaChute", "slots": 3}
        self.assertEqual([], savepatch.validate_live_state(
            {"liveState": [{"pid": 1, "fill": good}]}))
        for bad, needle in (
                ("evaChute", "must be a table"),
                ({"slots": 3}, "must be a non-empty STOREDPART partName"),
                ({"part": "  ", "slots": 3}, "non-empty"),
                ({"part": "evaChute"}, "must be a positive integer"),
                ({"part": "evaChute", "slots": 0}, "must be a positive integer"),
                ({"part": "evaChute", "slots": True}, "must be a positive integer"),
                ({"part": "evaChute", "slots": 3.0}, "must be a positive integer"),
                ({"part": "evaChute", "slots": 3, "containers": 2}, "unknown key")):
            errs = savepatch.validate_live_state(
                {"liveState": [{"pid": 1, "fill": bad}]})
            self.assertTrue(any(needle in e for e in errs), (bad, errs))

    def test_fill_alone_is_a_complete_entry_but_not_with_remove(self):
        good = {"part": "evaChute", "slots": 3}
        self.assertEqual([], savepatch.validate_live_state(
            {"liveState": [{"pid": 1, "fill": good}]}))
        errs = savepatch.validate_live_state(
            {"liveState": [{"pid": 1, "remove": True, "fill": good}]})
        self.assertTrue(any("cannot be combined" in e for e in errs), errs)

    def test_fill_composes_with_the_inventory_modes(self):
        good = {"part": "evaChute", "slots": 3}
        for mode in ("keep", "clear", "restore-dock-endpoint:1"):
            self.assertEqual([], savepatch.validate_live_state(
                {"liveState": [{"pid": 1, "inventory": mode, "fill": good}]}),
                "inventory=%r alongside fill must be accepted - the inventory "
                "mode decides what is occupied and the fill decides what fills "
                "what is left" % (mode,))


class CommittedRoverRouteFixtureTests(unittest.TestCase):
    """The two new modes against the bytes the lanes that use them will stage.

    Same reason the relay-c half of this file exists: a mechanism proved only on
    a synthetic save is a mechanism proved on the case that cannot surprise it."""

    FIXTURE = os.path.join(HARNESS_ROOT, "fixtures", "saves", "rover-route-recorded",
                           "persistent.sfs")
    ENDPOINT_PID = "2123618197"     # `rover fuel 0`, the window's transferTargetPid
    SUBSTITUTE_PID = "2875537755"   # `A`, the rover the proximity fallback finds

    @classmethod
    def setUpClass(cls):
        with open(cls.FIXTURE, "rb") as fh:
            cls.text = fh.read().decode("utf-8")

    def test_removing_the_endpoint_keeps_the_focus_on_the_transport(self):
        """RVR-18's staging. The endpoint is the ELEVENTH vessel and
        `activeVessel = 7`, so the delete leaves index 7 naming the same rover -
        which the applier's own guard requires and this cell measures."""
        before = savepatch.flightstate_vessels(_lines(self.text))
        active = savepatch._active_vessel_index(_lines(self.text))
        focused = before[active]
        out, notes = savepatch.apply_live_state(
            self.text, [{"pid": int(self.ENDPOINT_PID), "remove": True}],
            "rover-route-recorded")
        self.assertEqual(["pid=%s name=rover fuel 0 removed=1" % self.ENDPOINT_PID],
                         notes)
        after = savepatch.flightstate_vessels(_lines(out))
        self.assertEqual(len(before) - 1, len(after))
        self.assertEqual(focused[:2], after[active][:2])
        self.assertNotIn(self.ENDPOINT_PID,
                         [vpid for _n, vpid, _s in after])

    def test_rvr19s_two_removals_leave_only_the_transport_and_keep_the_focus(self):
        """RVR-19's staging, END TO END on the real bytes: the suite's first
        TWO-REMOVAL declaration.

        THREE CLAIMS, and each is one the applier could break silently. (1) BOTH
        deletes are accepted - they sit at indices 9 and 10, strictly after
        `activeVessel = 7`, and the second entry re-resolves its span from the
        already-shortened text rather than from a stale one. (2) The FOCUS DOES
        NOT MOVE: index 7 still names the transport afterwards, which is what
        makes every token the lane derives a statement about the scene that
        boots. (3) The transport is then the ONLY surface-classified vessel left
        - `RouteEndpointResolver.IsSurfaceSituation` admits LANDED / SPLASHED /
        PRELAUNCH and every survivor but `B` is an ORBITING asteroid - which is
        the configuration in which the 2026-09-04 transport exclusion is the only
        thing that can decide the proximity step."""
        surface = ("LANDED", "SPLASHED", "PRELAUNCH")
        before = savepatch.flightstate_vessels(_lines(self.text))
        active = savepatch._active_vessel_index(_lines(self.text))
        focused = before[active]
        out, notes = savepatch.apply_live_state(
            self.text,
            [{"pid": int(self.ENDPOINT_PID), "remove": True},
             {"pid": int(self.SUBSTITUTE_PID), "remove": True}],
            "rover-route-recorded")
        self.assertEqual(
            ["pid=%s name=rover fuel 0 removed=1" % self.ENDPOINT_PID,
             "pid=%s name=A removed=1" % self.SUBSTITUTE_PID],
            notes)
        after_lines = _lines(out)
        after = savepatch.flightstate_vessels(after_lines)
        self.assertEqual(len(before) - 2, len(after))
        self.assertEqual(focused[:2], after[active][:2])
        self.assertEqual(active, savepatch._active_vessel_index(after_lines),
                         "the activeVessel key itself must be untouched")
        survivors = [(vpid, name) for name, vpid, span in after
                     if savepatch.get_value(after_lines, span, "sit") in surface]
        self.assertEqual([(focused[1], focused[0])], survivors,
                         "only the transport may survive as a surface candidate; "
                         "got %r" % (survivors,))

    def test_the_two_removals_apply_in_either_declared_order(self):
        """Order-independence, stated as an assertion rather than as a comment.
        Both vessels sit after `activeVessel`, so neither delete can move the
        other below the guard - and the produced bytes are identical either way,
        which is what lets a lane declare them in whichever order reads best."""
        entries = [{"pid": int(self.ENDPOINT_PID), "remove": True},
                   {"pid": int(self.SUBSTITUTE_PID), "remove": True}]
        forward, _ = savepatch.apply_live_state(self.text, entries,
                                                "rover-route-recorded")
        reverse, _ = savepatch.apply_live_state(self.text, list(reversed(entries)),
                                                "rover-route-recorded")
        self.assertEqual(forward, reverse)

    def test_removing_a_vessel_does_not_touch_the_parsek_payload(self):
        """The module's whole boundary claim, measured on the one mode that
        deletes rather than rewrites. The recorded window still names the pid it
        always named - the recording is HISTORY and does not need a live vessel -
        so a lane that removes an endpoint still stages the same route."""
        out, _ = savepatch.apply_live_state(
            self.text, [{"pid": int(self.ENDPOINT_PID), "remove": True}],
            "rover-route-recorded")
        lines_before, lines_after = _lines(self.text), _lines(out)
        scn_before = savepatch.parsek_scenario_node(lines_before)
        scn_after = savepatch.parsek_scenario_node(lines_after)
        self.assertEqual(lines_before[scn_before[0]:scn_before[1]],
                         lines_after[scn_after[0]:scn_after[1]])
        self.assertIn("transferTargetPid = %s" % self.ENDPOINT_PID, out)

    def test_the_substitutes_containers_clear_to_six_free_slots(self):
        """RVR-18's second entry. `A` ships five stored parts across two
        containers; the lane needs both empty so the delivery it attributes has
        somewhere to land."""
        out, notes = savepatch.apply_live_state(
            self.text, [{"pid": int(self.SUBSTITUTE_PID), "inventory": "clear"}],
            "rover-route-recorded")
        self.assertIn("inventory=clear (2 container(s))", notes[0])
        lines = _lines(out)
        span = [s for _n, vpid, s in savepatch.flightstate_vessels(lines)
                if vpid == self.SUBSTITUTE_PID][0]
        for module in savepatch.inventory_modules(lines, span):
            holders = savepatch.child_nodes(lines, module, "STOREDPARTS")
            self.assertEqual(1, len(holders))
            self.assertEqual([], savepatch.child_nodes(lines, holders[0], "STOREDPART"))
        # KSP omits the CSV key entirely on an empty container.
        self.assertNotIn("inventory = evaChute,evaChute,DeployedCentralStation", out)

    def test_the_endpoint_tank_stages_to_the_exact_literal_rvr16_pins(self):
        """RVR-16 rests on a tank with NO room (`LiquidFuel 0/97.6`), which holds
        only if the applier writes the capacity's own literal."""
        out, notes = savepatch.apply_live_state(
            self.text, [{"pid": int(self.ENDPOINT_PID),
                         "resources": {"LiquidFuel": 400}}],
            "rover-route-recorded")
        self.assertIn("LiquidFuel 297.59999999999843->400", notes[0])
        self.assertIn("\t\t\t\t\tamount = 400", out)


def _stored_part(depth, slot, part_name, persistent_id):
    """A minimal but structurally real STOREDPART block at ``depth`` tabs.

    Real enough for every branch the fill applier walks: the five STOREDPART
    scalars in the committed order, a nested PART carrying the one id that gets
    re-stamped, and a nested MODULE so the clone is not a two-line toy."""
    t = "\t" * depth
    return [
        t + "STOREDPART",
        t + "{",
        t + "\tslotIndex = %d" % slot,
        t + "\tpartName = %s" % part_name,
        t + "\tquantity = 1",
        t + "\tstackCapacity = 1",
        t + "\tvariantName = ",
        t + "\tPART",
        t + "\t{",
        t + "\t\tname = %s" % part_name,
        t + "\t\tcid = 4294400076",
        t + "\t\tuid = 0",
        t + "\t\tmid = 0",
        t + "\t\tpersistentId = %s" % persistent_id,
        t + "\t\tMODULE",
        t + "\t\t{",
        t + "\t\t\tname = ModuleCargoPart",
        t + "\t\t\tstagingEnabled = True",
        t + "\t\t}",
        t + "\t}",
        t + "}",
    ]


def _container(stored):
    """One `MODULE { name = ModuleInventoryPart }` at FLIGHTSTATE depth."""
    out = [
        "\t\t\t\tMODULE",
        "\t\t\t\t{",
        "\t\t\t\t\tname = ModuleInventoryPart",
        "\t\t\t\t\tstagingEnabled = True",
    ]
    if stored:
        out.append("\t\t\t\t\tinventory = %s"
                   % ",".join(n for _s, n, _p in sorted(stored)))
    out.append("\t\t\t\t\tSTOREDPARTS")
    out.append("\t\t\t\t\t{")
    for slot, name, pid in sorted(stored):
        out.extend(_stored_part(6, slot, name, pid))
    out.append("\t\t\t\t\t}")
    out.append("\t\t\t\t}")
    return out


def _fill_save(alpha_stored, beta_stored, window_part=None):
    """A save with two vessels carrying one container each, plus (optionally) a
    route window whose `DOCK_ENDPOINT_INVENTORY` holds one snapshot part.

    Node depths are the real ones - the window's STOREDPART sits exactly three
    tabs deeper than FLIGHTSTATE's, which is what `SNAPSHOT_INDENT_STRIP` lifts
    - so the third template tier is exercised rather than approximated."""
    lines = ["GAME", "{"]
    if window_part is not None:
        lines += [
            "\tSCENARIO", "\t{", "\t\tname = ParsekScenario",
            "\t\tRECORDING_TREE", "\t\t{",
            "\t\t\tRECORDING", "\t\t\t{",
            "\t\t\t\tROUTE_CONNECTION_WINDOWS", "\t\t\t\t{",
            "\t\t\t\t\tWINDOW", "\t\t\t\t\t{",
            "\t\t\t\t\t\tDOCK_ENDPOINT_INVENTORY", "\t\t\t\t\t\t{",
            "\t\t\t\t\t\t\tITEM", "\t\t\t\t\t\t\t{",
            "\t\t\t\t\t\t\t\tSTOREDPART_SNAPSHOT", "\t\t\t\t\t\t\t\t{",
        ]
        lines += _stored_part(9, 0, window_part, "555000555")
        lines += ["\t\t\t\t\t\t\t\t}", "\t\t\t\t\t\t\t}",
                  "\t\t\t\t\t\t}", "\t\t\t\t\t}", "\t\t\t\t}",
                  "\t\t\t}", "\t\t}", "\t}"]
    lines += ["\tFLIGHTSTATE", "\t{", "\t\tactiveVessel = 0"]
    for name, pid, stored in (("Alpha", 111, alpha_stored),
                              ("Beta", 222, beta_stored)):
        lines += ["\t\tVESSEL", "\t\t{",
                  "\t\t\tname = %s" % name,
                  "\t\t\tpersistentId = %d" % pid,
                  "\t\t\tPART", "\t\t\t{", "\t\t\t\tname = box"]
        if stored is not None:
            lines += _container(stored)
        lines += ["\t\t\t}", "\t\t}"]
    lines += ["\t}", "}", ""]
    return "\n".join(lines)


class SyntheticFillTests(unittest.TestCase):
    """The `fill` mode's own branches, on bytes small enough to read.

    The committed-fixture half is `CommittedFillTests` below; this half is where
    the TEMPLATE LOOKUP ORDER and the refusals live, because those need saves
    that deliberately lack things the real fixture has."""

    def _fill(self, text, entry):
        return savepatch.apply_live_state(text, [entry])

    def _slots(self, text, pid):
        lines = _lines(text)
        vessel = [s for _n, p, s in savepatch.flightstate_vessels(lines)
                  if p == str(pid)][0]
        out = []
        for module in savepatch.inventory_modules(lines, vessel):
            out.append(([(slot, name) for slot, name, _b
                         in savepatch.container_entries(lines, module)],
                        savepatch.get_value(lines, module, "inventory")))
        return out

    # -- the placement rule ------------------------------------------------

    def test_every_free_slot_is_filled_in_container_then_slot_order(self):
        text = _fill_save([(1, "evaChute", "900")], [(0, "evaChute", "901")])
        after, notes = self._fill(
            text, {"pid": 111, "fill": {"part": "evaChute", "slots": 3}})
        (entries, csv), = self._slots(after, 111)
        self.assertEqual([(0, "evaChute"), (1, "evaChute"), (2, "evaChute")],
                         entries)
        self.assertEqual("evaChute,evaChute,evaChute", csv)
        self.assertIn("fill=evaChute x2 slots=3 [c0s0,c0s2]", notes[0])

    def test_several_parts_are_dealt_in_turn_over_the_free_slots(self):
        text = _fill_save([(1, "evaChute", "900")], [(0, "evaScienceKit", "901")])
        after, notes = self._fill(
            text, {"pid": 111,
                   "fill": {"part": "evaScienceKit,evaChute", "slots": 4}})
        (entries, csv), = self._slots(after, 111)
        self.assertEqual([(0, "evaScienceKit"), (1, "evaChute"), (2, "evaChute"),
                          (3, "evaScienceKit")], entries)
        self.assertEqual("evaScienceKit,evaChute,evaChute,evaScienceKit", csv)
        self.assertIn("fill=evaScienceKit,evaChute x3 slots=4 [c0s0,c0s2,c0s3]", notes[0])
        self.assertTrue(savepatch.validate_live_state({"liveState": [
            {"pid": 1, "fill": {"part": "evaChute, evaScienceKit", "slots": 3}}]}))

    def test_the_note_only_appears_when_the_key_is_declared(self):
        text = _fill_save([(0, "evaChute", "900")], None)
        _after, notes = self._fill(text, {"pid": 111, "inventory": "keep",
                                          "resources": {}})
        self.assertNotIn("fill=", notes[0])

    def test_a_clone_is_the_template_verbatim_apart_from_slot_and_pid(self):
        text = _fill_save([(0, "evaChute", "900")], None)
        after, _ = self._fill(
            text, {"pid": 111, "fill": {"part": "evaChute", "slots": 2}})
        lines = _lines(after)
        vessel = [s for _n, p, s in savepatch.flightstate_vessels(lines)
                  if p == "111"][0]
        module = savepatch.inventory_modules(lines, vessel)[0]
        blocks = {slot: block for slot, _n, block
                  in savepatch.container_entries(lines, module)}
        original, clone = blocks[0], blocks[1]
        self.assertEqual(len(original), len(clone))
        differing = [(a, b) for a, b in zip(original, clone) if a != b]
        self.assertEqual(2, len(differing),
                         "a clone must differ from its template in exactly two "
                         "lines (slotIndex, persistentId), got %r" % (differing,))
        self.assertIn("slotIndex", differing[0][0])
        self.assertIn("persistentId", differing[1][0])
        self.assertIn("cid = 4294400076", "\n".join(clone),
                      "cid is shared across instances of a part kind and must "
                      "NOT be re-stamped")

    def test_clone_ids_avoid_every_value_the_save_already_carries(self):
        # The base id is deliberately present in the template, so a writer that
        # allocated from the base without checking would collide immediately.
        base = str(savepatch.FILL_CLONE_PERSISTENT_ID_BASE)
        text = _fill_save([(0, "evaChute", base)], None)
        after, _ = self._fill(
            text, {"pid": 111, "fill": {"part": "evaChute", "slots": 3}})
        ids = [line.strip().split(" = ")[1] for line in _lines(after)
               if line.strip().startswith("persistentId = ")]
        self.assertEqual(len(ids), len(set(ids)),
                         "a fill produced duplicate persistentIds: %r" % (ids,))
        self.assertNotIn(base, [i for i in ids if i != base][0:0] or [None])
        self.assertEqual(1, ids.count(base))

    # -- composition with the inventory modes ------------------------------

    def test_clear_then_fill_fills_every_slot(self):
        text = _fill_save([(0, "evaChute", "900"), (1, "evaChute", "901")], None)
        after, notes = self._fill(text, {"pid": 111, "inventory": "clear",
                                         "fill": {"part": "evaChute",
                                                  "slots": 3}})
        (entries, _csv), = self._slots(after, 111)
        self.assertEqual([0, 1, 2], [s for s, _n in entries])
        self.assertIn("inventory=clear (1 container(s))", notes[0])
        self.assertIn("fill=evaChute x3", notes[0],
                      "the inventory mode runs FIRST, so clear+fill fills all")

    def test_the_template_is_resolved_before_the_clear_deletes_it(self):
        """The ordering decision, stated as its own cell because it is the one
        place the two halves of an entry are resolved against DIFFERENT texts.
        Alpha's only `evaChute` is the one `clear` is about to delete, and there
        is no other in the save - so a fill resolving its template after the
        clear would refuse a declaration that plainly means something."""
        text = _fill_save([(0, "evaChute", "900")], None)
        after, notes = self._fill(text, {"pid": 111, "inventory": "clear",
                                         "fill": {"part": "evaChute",
                                                  "slots": 2}})
        self.assertIn("from this vessel's own container (slot 0)", notes[0])
        (entries, _csv), = self._slots(after, 111)
        self.assertEqual([0, 1], [s for s, _n in entries])

    # -- the template lookup order -----------------------------------------

    def test_the_vessels_own_container_wins(self):
        text = _fill_save([(0, "evaChute", "900")], [(0, "evaChute", "901")],
                          window_part="evaChute")
        _after, notes = self._fill(
            text, {"pid": 111, "fill": {"part": "evaChute", "slots": 2}})
        self.assertIn("from this vessel's own container (slot 0)", notes[0])

    def test_another_flightstate_vessel_is_the_second_choice(self):
        text = _fill_save([(0, "evaScienceKit", "900")],
                          [(0, "evaChute", "901")], window_part="evaChute")
        _after, notes = self._fill(
            text, {"pid": 111, "fill": {"part": "evaChute", "slots": 2}})
        self.assertIn("from FLIGHTSTATE vessel 'Beta' (slot 0)", notes[0])

    def test_a_route_window_snapshot_is_the_last_resort(self):
        text = _fill_save([(0, "evaScienceKit", "900")], None,
                          window_part="evaChute")
        after, notes = self._fill(
            text, {"pid": 111, "fill": {"part": "evaChute", "slots": 2}})
        self.assertIn("from window 0's DOCK_ENDPOINT_INVENTORY", notes[0])
        # And the lifted bytes land at FLIGHTSTATE depth, not the snapshot's.
        lines = _lines(after)
        vessel = [s for _n, p, s in savepatch.flightstate_vessels(lines)
                  if p == "111"][0]
        module = savepatch.inventory_modules(lines, vessel)[0]
        for _slot, _name, block in savepatch.container_entries(lines, module):
            self.assertTrue(block[0].startswith("\t" * 6),
                            "a lifted snapshot must be re-indented to "
                            "FLIGHTSTATE depth, got %r" % (block[0],))
            self.assertFalse(block[0].startswith("\t" * 7))

    # -- the refusals ------------------------------------------------------

    def test_no_template_anywhere_is_refused(self):
        text = _fill_save([(0, "evaChute", "900")], None)
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            self._fill(text, {"pid": 111,
                              "fill": {"part": "evaScienceKit", "slots": 3}})
        self.assertIn("has no template in this save", str(ctx.exception))

    def test_a_vessel_without_a_container_is_refused(self):
        text = _fill_save([(0, "evaChute", "900")], None)
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            self._fill(text, {"pid": 222,
                              "fill": {"part": "evaChute", "slots": 3}})
        self.assertIn("carries no ModuleInventoryPart", str(ctx.exception))

    def test_a_declared_capacity_below_an_occupied_slot_is_refused(self):
        text = _fill_save([(0, "evaChute", "900"), (2, "evaChute", "901")], None)
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            self._fill(text, {"pid": 111,
                              "fill": {"part": "evaChute", "slots": 2}})
        self.assertIn("the declared capacity is wrong", str(ctx.exception))

    def test_a_full_vessel_is_refused_rather_than_no_opped(self):
        text = _fill_save([(0, "evaChute", "900"), (1, "evaChute", "901")], None)
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            self._fill(text, {"pid": 111,
                              "fill": {"part": "evaChute", "slots": 2}})
        self.assertIn("would place nothing", str(ctx.exception))

    def test_a_duplicated_slot_index_is_refused(self):
        text = _fill_save([(0, "evaChute", "900")], None)
        # Author the duplicate by hand: two STOREDPARTs at slot 0.
        lines = _lines(text)
        vessel = [s for _n, p, s in savepatch.flightstate_vessels(lines)
                  if p == "111"][0]
        module = savepatch.inventory_modules(lines, vessel)[0]
        holder = savepatch.child_nodes(lines, module, "STOREDPARTS")[0]
        stored = savepatch.child_nodes(lines, holder, "STOREDPART")[0]
        lines[stored[1]:stored[1]] = _stored_part(6, 0, "evaChute", "902")
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            self._fill("\n".join(lines),
                       {"pid": 111, "fill": {"part": "evaChute", "slots": 3}})
        self.assertIn("two stored parts at slotIndex 0", str(ctx.exception))

    def test_a_template_with_two_ids_is_refused_rather_than_half_stamped(self):
        text = _fill_save([(0, "evaChute", "900")], None)
        lines = _lines(text)
        for i, line in enumerate(lines):
            if line.strip() == "name = ModuleCargoPart":
                lines.insert(i + 1, line.replace("name = ModuleCargoPart",
                                                 "persistentId = 4242"))
                break
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            self._fill("\n".join(lines),
                       {"pid": 111, "fill": {"part": "evaChute", "slots": 3}})
        self.assertIn("persistentId lines", str(ctx.exception))

    # -- line endings ------------------------------------------------------

    def test_crlf_survives_a_fill(self):
        text = _fill_save([(0, "evaChute", "900")], None).replace("\n", "\r\n")
        after, _ = self._fill(
            text, {"pid": 111, "fill": {"part": "evaChute", "slots": 2}})
        self.assertNotIn("\n\n", after.replace("\r\n", "\n\n").replace("\n\n", "\r\n"))
        self.assertIn("\r\n", after)
        self.assertEqual(len(after.split("\r\n")), len(after.split("\n")))


class CommittedFillTests(unittest.TestCase):
    """`fill` against `rover-relay-c-recorded`, the bytes RVR-20 stages.

    THE LANE THIS MODE EXISTS FOR: rover A carries two `ConformalStorageUnit`
    containers of three slots and ships three stored parts, so exactly three
    slots are free - c0s1, c0s2 and c1s2 - and one delivery cycle consumes at
    most two of them. The slot shortfall is unreachable by playing this fixture,
    which is why the mode was built and why these cells pin the ADDRESSES rather
    than only the count."""

    FILL = {"part": "evaChute", "slots": 3}

    def setUp(self):
        self.text = _read_fixture()

    def _after(self, entry):
        return savepatch.apply_live_state(self.text, [entry],
                                          save_name=FIXTURE_NAME)

    def _containers(self, text, pid):
        lines = _lines(text)
        vessel = [s for _n, p, s in savepatch.flightstate_vessels(lines)
                  if p == str(pid)][0]
        return [(savepatch.container_entries(lines, module),
                 savepatch.get_value(lines, module, "inventory"))
                for module in savepatch.inventory_modules(lines, vessel)]

    def test_the_destinations_three_free_slots_are_filled(self):
        after, notes = self._after({"pid": PID_A, "resources": {"LiquidFuel": 0},
                                    "fill": self.FILL})
        self.assertIn("resources=[LiquidFuel 200->0]", notes[0])
        self.assertIn("fill=evaChute x3 slots=3 [c0s1,c0s2,c1s2]", notes[0])
        containers = self._containers(after, PID_A)
        self.assertEqual(2, len(containers))
        self.assertEqual([0, 1, 2], [s for s, _n, _b in containers[0][0]])
        self.assertEqual([0, 1, 2], [s for s, _n, _b in containers[1][0]])
        self.assertEqual("evaChute,evaChute,evaChute", containers[0][1])
        self.assertEqual("evaScienceKit,DeployedCentralStation,evaChute",
                         containers[1][1])

    def test_the_csv_stays_slot_ascending_and_matches_the_bodies(self):
        after, _ = self._after({"pid": PID_A, "fill": self.FILL})
        for entries, csv in self._containers(after, PID_A):
            self.assertEqual(",".join(n for _s, n, _b in entries), csv)
            self.assertEqual(sorted(s for s, _n, _b in entries),
                             [s for s, _n, _b in entries])

    def test_the_existing_stored_parts_are_untouched(self):
        before = self._containers(self.text, PID_A)
        after, _ = self._after({"pid": PID_A, "fill": self.FILL})
        kept = {(s, n): b for entries, _c in before for s, n, b in entries}
        found = {(s, n): b for entries, _c in self._containers(after, PID_A)
                 for s, n, b in entries}
        for key, block in kept.items():
            self.assertEqual(block, found[key],
                             "fill rewrote the committed stored part %r" % (key,))

    def test_every_persistent_id_in_the_staged_save_stays_unique_in_flightstate(self):
        after, _ = self._after({"pid": PID_A, "fill": self.FILL})
        lines = _lines(after)
        fs = savepatch.flightstate_node(lines)
        ids = [line.strip().split(" = ")[1]
               for line in lines[fs[0]:fs[1]]
               if line.strip().startswith("persistentId = ")]
        self.assertEqual(len(ids), len(set(ids)),
                         "a fill duplicated a FLIGHTSTATE persistentId")
        before = savepatch.save_persistent_ids(_lines(self.text))
        self.assertEqual(3, len(set(ids) - before),
                         "exactly three ids must be new (one per clone)")

    def test_the_other_two_rovers_are_untouched(self):
        after, _ = self._after({"pid": PID_A, "fill": self.FILL})
        for pid in (PID_B, PID_C):
            self.assertEqual(self._containers(self.text, pid),
                             self._containers(after, pid))

    def test_the_parsek_payload_is_never_touched(self):
        after, _ = self._after({"pid": PID_A, "resources": {"LiquidFuel": 0},
                                "fill": self.FILL})
        before_lines, after_lines = _lines(self.text), _lines(after)
        scn = savepatch.parsek_scenario_node(before_lines)
        self.assertIsNotNone(scn)
        self.assertEqual(before_lines[scn[0]:scn[1]], after_lines[scn[0]:scn[1]],
                         "a fill rewrote bytes inside the ParsekScenario node")

    def test_the_fixture_line_endings_survive(self):
        after, _ = self._after({"pid": PID_A, "fill": self.FILL})
        self.assertNotIn("\r\n", after, "the fixture is LF and must stay LF")

    def test_slot_renumbering_is_stable_and_a_second_fill_refuses(self):
        """The idempotence claim, in the only form it can take: the addresses a
        fill assigns are a FUNCTION of the container's occupancy, so re-running
        the same declaration over the SAME input reproduces the same bytes, and
        re-running it over the OUTPUT refuses because nothing is free. A mode
        that quietly appended a fourth `evaChute` at slot 0 would pass the first
        half and fail the second."""
        first, _ = self._after({"pid": PID_A, "fill": self.FILL})
        again, _ = self._after({"pid": PID_A, "fill": self.FILL})
        self.assertEqual(first, again)
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(first, [{"pid": PID_A, "fill": self.FILL}],
                                       save_name=FIXTURE_NAME)
        self.assertIn("would place nothing", str(ctx.exception))

    def test_clearing_first_fills_all_six(self):
        after, notes = self._after({"pid": PID_A, "inventory": "clear",
                                    "fill": self.FILL})
        self.assertIn("fill=evaChute x6 slots=3 "
                      "[c0s0,c0s1,c0s2,c1s0,c1s1,c1s2]", notes[0])
        for entries, csv in self._containers(after, PID_A):
            self.assertEqual([0, 1, 2], [s for s, _n, _b in entries])
            self.assertEqual("evaChute,evaChute,evaChute", csv)


class SituationKeyTests(unittest.TestCase):
    """`situation = "LANDED"`: ends a rollout's PRELAUNCH, so the rover counts as
    landed from the start. Run on the committed
    `pad-runway-pair` bytes TSS-1 stages, where `rover fuel 0` is PRELAUNCH on
    the runway with `landed = True`."""

    SAVE = "pad-runway-pair"
    ROVER = 95298807

    def _text(self):
        path = os.path.join(HARNESS_ROOT, "fixtures", "saves", self.SAVE,
                            "persistent.sfs")
        with open(path, "rb") as fh:
            return fh.read().decode("utf-8")

    def test_it_rewrites_exactly_the_vessels_own_sit_line(self):
        before = self._text()
        after, notes = savepatch.apply_live_state(
            before, [{"pid": self.ROVER, "situation": "LANDED"}],
            save_name=self.SAVE)
        diff = _diff_lines(before, after)
        self.assertEqual(1, len(diff), diff)
        _i, old, new = diff[0]
        self.assertEqual("\t\t\tsit = PRELAUNCH", old)
        self.assertEqual("\t\t\tsit = LANDED", new)
        self.assertEqual(["pid=95298807 name=rover fuel 0 resources=[-] "
                          "inventory=keep situation=PRELAUNCH->LANDED"], notes)

    def test_a_vessel_that_is_not_prelaunch_is_refused(self):
        once, _ = savepatch.apply_live_state(
            self._text(), [{"pid": self.ROVER, "situation": "LANDED"}],
            save_name=self.SAVE)
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(
                once, [{"pid": self.ROVER, "situation": "LANDED"}],
                save_name=self.SAVE)
        self.assertIn("needs sit = PRELAUNCH", str(ctx.exception))

    def test_a_prelaunch_vessel_not_on_the_ground_is_refused(self):
        text = self._text().replace(
            "\t\t\tlanded = True", "\t\t\tlanded = False", 1)
        with self.assertRaises(savepatch.LiveStatePatchError):
            savepatch.apply_live_state(
                text, [{"pid": self.ROVER, "situation": "LANDED"}],
                save_name=self.SAVE)

    def test_only_landed_is_accepted(self):
        for bad in ("FLYING", "ORBITING", "landed", True, 1):
            errs = savepatch.validate_live_state(
                {"liveState": [{"pid": 1, "situation": bad}]})
            self.assertTrue(errs, "situation=%r was accepted" % (bad,))
        self.assertEqual([], savepatch.validate_live_state(
            {"liveState": [{"pid": 1, "situation": "LANDED"}]}))

    def test_it_cannot_be_combined_with_remove(self):
        errs = savepatch.validate_live_state(
            {"liveState": [{"pid": 1, "remove": True, "situation": "LANDED"}]})
        self.assertTrue(any("cannot be combined" in e for e in errs), errs)


class VesselTypeKeyTests(unittest.TestCase):
    """`vesselType = "Debris"`: makes a multi-part vessel loose for stock's EVA
    construction `PickupPart`, which picks up only off a Debris / DroppedPart
    vessel (lane EVA-20). Run on the committed `eva-construct-pad` bytes, where
    the crewless 16-part `rover fuel 0` is `type = Probe`."""

    SAVE = "eva-construct-pad"
    ROVER = 1871615455

    def _text(self):
        path = os.path.join(HARNESS_ROOT, "fixtures", "saves", self.SAVE,
                            "persistent.sfs")
        with open(path, "rb") as fh:
            return fh.read().decode("utf-8")

    def test_it_rewrites_exactly_the_vessels_own_type_line(self):
        before = self._text()
        after, notes = savepatch.apply_live_state(
            before, [{"pid": self.ROVER, "vesselType": "Debris"}],
            save_name=self.SAVE)
        diff = _diff_lines(before, after)
        self.assertEqual(1, len(diff), diff)
        _i, old, new = diff[0]
        self.assertEqual("\t\t\ttype = Probe", old)
        self.assertEqual("\t\t\ttype = Debris", new)
        self.assertEqual(["pid=1871615455 name=rover fuel 0 resources=[-] "
                          "inventory=keep vesselType=Probe->Debris"], notes)

    def test_a_vessel_that_already_is_debris_is_refused(self):
        once, _ = savepatch.apply_live_state(
            self._text(), [{"pid": self.ROVER, "vesselType": "Debris"}],
            save_name=self.SAVE)
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            savepatch.apply_live_state(
                once, [{"pid": self.ROVER, "vesselType": "Debris"}],
                save_name=self.SAVE)
        self.assertIn("patches nothing", str(ctx.exception))

    def test_only_debris_is_accepted(self):
        for bad in ("DroppedPart", "Probe", "debris", True, 1):
            errs = savepatch.validate_live_state(
                {"liveState": [{"pid": 1, "vesselType": bad}]})
            self.assertTrue(errs, "vesselType=%r was accepted" % (bad,))
        self.assertEqual([], savepatch.validate_live_state(
            {"liveState": [{"pid": 1, "vesselType": "Debris"}]}))

    def test_it_alone_is_a_patch(self):
        errs = savepatch.validate_live_state(
            {"liveState": [{"pid": 1, "vesselType": "Debris"}]})
        self.assertFalse(any("patches nothing" in e for e in errs), errs)

    def test_it_cannot_be_combined_with_remove(self):
        errs = savepatch.validate_live_state(
            {"liveState": [{"pid": 1, "remove": True, "vesselType": "Debris"}]})
        self.assertTrue(any("cannot be combined" in e for e in errs), errs)


class CommittedSpecUsageTests(unittest.TestCase):
    """Every committed spec that declares liveState must declare it against a
    fixture whose vessel vocabulary someone has actually derived, and every pid
    it names must be in that fixture's vocabulary.

    A lane pointing this mechanism at some other save would either fail closed at
    staging (best case) or patch a vessel nobody derived tokens from. The table
    below is therefore a deliberate edit per fixture: adding a save here is a
    statement that its pids were read out of its bytes and written down
    somewhere a reader can check."""

    # saveTemplate leaf -> the pids any lane may patch on it. The relay-c row is
    # the three rovers of the RVR-8..RVR-15 matrix; the rover-route row is the
    # two vessels RVR-16 / RVR-18 address, both pinned in
    # `build_rover_route_recorded.REQUIRED_VESSELS`.
    LIVE_STATE_FIXTURE_PIDS = {
        FIXTURE_NAME: (PID_A, PID_B, PID_C),
        # The CAREER copy (`build_route_career.py`: vessels byte-identical to the
        # sandbox source). H75 empties rover A's tank, as RVR-8 does.
        FIXTURE_NAME + "-career": (PID_A,),
        # RVR-26 empties rover A's containers, as RVR-24 does on the relay save.
        "rover-relay-c-trimmed-only": (PID_A,),
        # SAT-1 removes the asteroid.
        "satellite-carrier-lko": (1490391000,),
        # PP-114 removes it on the painted copy.
        "satellite-carrier-painted": (1490391000,),
        # IR-5 lowers the Mun station's two LF/Ox tanks with `partResources`.
        "interbody-route-recorded": (
            4277041026,   # `Depot`, the Mun station
        ),
        # DSL-1 fills the ship's tank so it can land after its docked delivery.
        "duna-depot-undocked": (
            1567898946,   # the undocked ship, the active vessel
        ),
        # IR-17 empties the station far enough for both of its deliveries.
        "minmus-station-recorded": (
            3421361342,   # `Minmus Station`, as the recorded undock cut it loose
        ),
        # MINE-18 empties the miner's fuel tank for its own ISRU and fills its two
        # monopropellant tanks as ballast.
        "miner-rover-relay": (
            110406740,    # `Mining Rover RC`, the active vessel
        ),
        # LSD-19 empties the Depot far enough for the route's whole cargo.
        "depot-route-recorded": (
            3620499050,   # `Depot`, the station round Kerbin
        ),
        "rover-route-recorded": (
            2123618197,   # `rover fuel 0`, the window's transferTargetPid
            2875537755,   # `A`, the rover that physically docked
        ),
        # EVA-9 removes the index-0 asteroid `Ast. MII-526` so the landed Kerbal X
        # capsule (2708531065) is vessel 0, what a Space Center save focuses.
        "kerbin-splashdown-recorded": (
            2815888106,   # `Ast. MII-526`, FLIGHTSTATE index 0
        ),
        # EVA-10 removes the same index-0 asteroid so the landed Kerbal X lander
        # (2708531065) is what the Space Center save it reloads into FLIGHT focuses. FW-38
        # removes the recorded launch's three pad clamps so a fresh rocket can stand there.
        "mun-landing-recorded": (
            2815888106,   # `Ast. MII-526`, FLIGHTSTATE index 0
            520468236,    # `Kerbal X Debris`, pad clamp
            3202757057,   # `Kerbal X Debris`, pad clamp
            3762405460,   # `Kerbal X Debris`, pad clamp
        ),
        # EVA-15 removes the index-0 asteroid so a Space Center save written after the
        # rewind strips Kerbal X focuses the first pad `Kerbal X Debris` (1365670035).
        # SPW-4/6/7/9 remove only the asteroid (EVA-15's recipe); SPW-5 also removes the
        # four pad debris so the save after the strip focuses `Kerbal X Probe`. FW-37 removes
        # the Probe, beside which the mission is locked to a live station and never overlaps.
        "eva2-lko-crewed": (
            1490391000,   # `Ast. VPA-167`, FLIGHTSTATE index 0
            2614652043,   # `Kerbal X Probe`, 16 m from the crewed Kerbal X (FW-37)
            1365670035,   # `Kerbal X Debris`, pad
            3734310169,   # `Kerbal X Debris`, pad
            1277750907,   # `Kerbal X Debris`, pad
            2325190904,   # `Kerbal X Debris`, pad
        ),
        # L15 removes the same index-0 asteroid on the retitled copy with its ledger sidecar.
        "eva2-lko-contract-done": (
            1490391000,   # `Ast. VPA-167`, FLIGHTSTATE index 0
        ),
        # PP-94 removes the same asteroid on the copy with the shroud.
        "eva2-lko-shroud": (
            1490391000,   # `Ast. VPA-167`, FLIGHTSTATE index 0
        ),
        # SPW-1 / SPW-3 remove the index-0 asteroid so the Space Center save after the
        # strip focuses the first `Duna Rocket Debris` (1165394793, Kerbin orbit).
        "laythe-park-nerv": (
            1490391000,   # `Ast. VPA-167`, FLIGHTSTATE index 0
        ),
        # SPW-13 removes the same asteroid (build_left_ship_stacks.ROCK), as SAT-1 does.
        "minmus-crossing-stack": (
            1490391000,   # `Ast. VPA-167`, FLIGHTSTATE index 0
        ),
        "tylo-park-nerv": (
            1490391000,   # `Ast. VPA-167`, FLIGHTSTATE index 0
        ),
        # SPW-10 removes the index-0 asteroid so that save focuses the first pad debris.
        "mun-park-kerbalx": (
            2815888106,   # `Ast. MII-526`, FLIGHTSTATE index 0
        ),
        # TSS-1 ends the runway rover's rollout PRELAUNCH (`situation = "LANDED"`) so
        # DriveVessel can drive it.
        "pad-runway-pair": (
            95298807,     # `rover fuel 0`, PRELAUNCH on the runway
        ),
        # FXC-1 removes the index-0 asteroid (the X0 reentry rig's recipe, PPS-20c) so the
        # pad craft (2905720181, activeVessel = 1) is the only vessel the rig's legs see.
        "b1-pad-craft": (
            2774188063,   # `Ast. OTI-107`, FLIGHTSTATE index 0
        ),
        # IR-6b fills the origin station's tanks and empties the destination's, so four
        # runs fit and a fifth exactly.
        "bdock-redock-transfer-recorded": (
            2710512000,   # `Station A`, 3 RadialOreTanks, the route's origin
            2710513000,   # `Station B`, 3 RadialOreTanks, the destination
        ),
        # DKN-10 removes the index-0 asteroid.
        "docked-pair-one-key-lko": (
            1490391000,   # `Ast. VPA-167`, FLIGHTSTATE index 0
        ),
        # EVA-20 retypes the crewless rover Debris (`vesselType = "Debris"`) so stock's
        # EVA construction PickupPart will take a leaf off it.
        "eva-construct-pad": (
            1871615455,   # `rover fuel 0`, 16 parts, LANDED ~153 m from the pad
        ),
        # A `forged-*` preset stands its stations in the save before the patch runs, so
        # its row is under the preset's name. FFL-51 leaves room for two loads.
        "forged-kerbin-ground-jool-station": (
            2710512000,   # `Forged Station J`
        ),
    }

    @staticmethod
    def _patched_save(fixture):
        """What the patch finds: the forged preset's save, or the committed one."""
        preset = fixture.get("injectedRecordings") or ""
        if preset.startswith("forged-"):
            return preset
        return (fixture.get("saveTemplate") or "").rsplit("/", 1)[-1]

    def _specs(self):
        scenarios = os.path.join(HARNESS_ROOT, "scenarios")
        for name in scenario_names():
            yield name, load_toml(os.path.join(scenarios, name))

    def test_live_state_only_names_derived_fixtures_and_pids(self):
        for name, spec in self._specs():
            fixture = spec.get("fixture") or {}
            if not savepatch.declared_live_state(fixture):
                continue
            template = self._patched_save(fixture)
            self.assertIn(
                template, self.LIVE_STATE_FIXTURE_PIDS,
                "%s declares [[fixture.liveState]] against a save whose vessel "
                "vocabulary nothing has derived; add it to "
                "LIVE_STATE_FIXTURE_PIDS with the pids read out of its bytes"
                % name)
            allowed = self.LIVE_STATE_FIXTURE_PIDS[template]
            for entry in savepatch.declared_live_state(fixture):
                self.assertIn(entry.get("pid"), allowed,
                              "%s patches an unknown pid %r on %s"
                              % (name, entry.get("pid"), template))

    def test_every_declared_pid_exists_in_the_fixture_it_names(self):
        """The vocabulary table is a list of literals; this cell is what ties it
        to the BYTES. A pid that no longer exists in the save it is declared
        against would abort at staging on a real instance - after the machine
        lock was taken and the instance prepared - so it is caught here."""
        saves = os.path.join(HARNESS_ROOT, "fixtures", "saves")
        cache = {}
        for name, spec in self._specs():
            fixture = spec.get("fixture") or {}
            entries = savepatch.declared_live_state(fixture)
            if not entries:
                continue
            template = self._patched_save(fixture)
            if template.startswith("forged-"):
                continue  # no committed bytes; `RouteTimelineLaneTests` reads the written save
            if template not in cache:
                with open(os.path.join(saves, template, "persistent.sfs"),
                          "rb") as fh:
                    cache[template] = savepatch.flightstate_vessels(
                        _lines(fh.read().decode("utf-8")))
            live = {vpid for _n, vpid, _s in cache[template]}
            for entry in entries:
                self.assertIn(str(entry.get("pid")), live,
                              "%s declares pid %r, which %s does not carry"
                              % (name, entry.get("pid"), template))
        self.assertTrue(cache, "no committed spec declares [[fixture.liveState]]")

    def test_a_declared_fill_capacity_matches_the_builders_measured_constant(self):
        """`fill.slots` is the ONE number in this mechanism that no committed
        byte carries (`InventorySlots` is a part-config property; the string does
        not appear in the save at all), so a spec declares it. That makes it the
        classic drift shape - a literal in one file describing bytes in another -
        and this is the tie: every fill declared against `rover-relay-c-recorded`
        must agree with `build_rover_relay_c_recorded.INVENTORY_CONTAINER_SLOTS`,
        the builder's own measured 3, which its `verify_*` steps assert the
        committed `slotIndex` values against."""
        known = {FIXTURE_NAME: relayc.INVENTORY_CONTAINER_SLOTS}
        declared = 0
        for name, spec in self._specs():
            fixture = spec.get("fixture") or {}
            template = (fixture.get("saveTemplate") or "").rsplit("/", 1)[-1]
            for entry in savepatch.declared_live_state(fixture):
                fill = entry.get(savepatch.FILL_KEY)
                if not fill:
                    continue
                declared += 1
                self.assertIn(
                    template, known,
                    "%s declares a fill against %s, whose per-container slot "
                    "capacity nothing has measured; add its row here off the "
                    "builder's own constant" % (name, template))
                self.assertEqual(
                    known[template], fill.get("slots"),
                    "%s declares fill.slots=%r on %s but the builder measured %d "
                    "per container" % (name, fill.get("slots"), template,
                                       known[template]))
        self.assertGreater(declared, 0,
                           "no committed spec declares a fill, so this cell "
                           "guards nothing - remove it or the mode")


def _synthetic_part(name, resources):
    """One FLIGHTSTATE-depth PART block; ``resources`` is [(name, amount, max)]."""
    out = ["\t\t\tPART", "\t\t\t{", "\t\t\t\tname = %s" % name]
    for res, amount, max_amount in resources:
        out += ["\t\t\t\tRESOURCE", "\t\t\t\t{",
                "\t\t\t\t\tname = %s" % res,
                "\t\t\t\t\tamount = %s" % amount,
                "\t\t\t\t\tmaxAmount = %s" % max_amount,
                "\t\t\t\t}"]
    return out + ["\t\t\t}"]


# A two-tank vessel (each tank LF + Ox, the IR-5 Depot's shape), plus a part
# name two PARTs share and a part carrying two LiquidFuel nodes, so every
# per-part refusal has bytes to refuse. A second vessel carries the same tank
# name so a write that escaped its vessel would show up in the diff.
_PART_SYNTHETIC = "\n".join(
    ["GAME", "{", "\tFLIGHTSTATE", "\t{", "\t\tactiveVessel = 0",
     "\t\tVESSEL", "\t\t{", "\t\t\tname = Depot", "\t\t\tpersistentId = 333"]
    + _synthetic_part("Rockomax16.BW", [("LiquidFuel", 720, 720),
                                        ("Oxidizer", 880, 880)])
    + _synthetic_part("ladder1", [])
    + _synthetic_part("ladder1", [])
    + _synthetic_part("Rockomax8BW", [("LiquidFuel", "219.02045691312301", 360),
                                      ("Oxidizer", "267.69166126107962", 440)])
    + _synthetic_part("dualTank", [("LiquidFuel", 1, 10), ("LiquidFuel", 2, 10)])
    + ["\t\t}", "\t\tVESSEL", "\t\t{", "\t\t\tname = Other",
       "\t\t\tpersistentId = 444"]
    + _synthetic_part("Rockomax16.BW", [("LiquidFuel", 5, 720)])
    + ["\t\t}", "\t}", "}", ""])

_IR5_PART_RESOURCES = [
    {"part": "Rockomax16.BW", "resources": {"LiquidFuel": 300, "Oxidizer": 366}},
    {"part": "Rockomax8BW", "resources": {"LiquidFuel": 0, "Oxidizer": 0}},
]


class SyntheticPartResourceTests(unittest.TestCase):
    """`partResources`: the per-tank form for a vessel `resources` refuses."""

    def _apply(self, entry, text=_PART_SYNTHETIC):
        return savepatch.apply_live_state(text, [entry])

    def _refusal(self, entry, text=_PART_SYNTHETIC):
        with self.assertRaises(savepatch.LiveStatePatchError) as ctx:
            self._apply(entry, text)
        return str(ctx.exception)

    def test_the_two_tanks_get_exactly_the_declared_amounts(self):
        after, notes = self._apply({"pid": 333,
                                    "partResources": _IR5_PART_RESOURCES})
        diff = _diff_lines(_PART_SYNTHETIC, after)
        self.assertEqual([
            "\t\t\t\t\tamount = 300", "\t\t\t\t\tamount = 366",
            "\t\t\t\t\tamount = 0", "\t\t\t\t\tamount = 0",
        ], [now for _i, _was, now in diff], diff)
        self.assertEqual([
            "\t\t\t\t\tamount = 720", "\t\t\t\t\tamount = 880",
            "\t\t\t\t\tamount = 219.02045691312301",
            "\t\t\t\t\tamount = 267.69166126107962",
        ], [was for _i, was, _now in diff])
        self.assertEqual([
            "pid=333 name=Depot resources=[Rockomax16.BW/LiquidFuel 720->300,"
            "Rockomax16.BW/Oxidizer 880->366,"
            "Rockomax8BW/LiquidFuel 219.02045691312301->0,"
            "Rockomax8BW/Oxidizer 267.69166126107962->0] inventory=keep"], notes)
        self.assertIn("\t\t\t\t\tamount = 5", after,
                      "the other vessel's same-named tank must not move")

    def test_per_vessel_and_per_part_compose_on_disjoint_resources(self):
        text = _PART_SYNTHETIC.replace(
            "\t\t\t\tname = ladder1\n\t\t\t}\n\t\t\tPART\n\t\t\t{\n"
            "\t\t\t\tname = ladder1\n",
            "\t\t\t\tname = ladder1\n\t\t\t}\n\t\t\tPART\n\t\t\t{\n"
            "\t\t\t\tname = ladder1\n\t\t\t\tRESOURCE\n\t\t\t\t{\n"
            "\t\t\t\t\tname = ElectricCharge\n\t\t\t\t\tamount = 10\n"
            "\t\t\t\t\tmaxAmount = 50\n\t\t\t\t}\n", 1)
        self.assertNotEqual(_PART_SYNTHETIC, text)
        _after, notes = self._apply(
            {"pid": 333, "resources": {"ElectricCharge": 40},
             "partResources": [{"part": "Rockomax8BW",
                                "resources": {"LiquidFuel": 100}}]}, text)
        self.assertEqual(["pid=333 name=Depot resources=[ElectricCharge 10->40,"
                          "Rockomax8BW/LiquidFuel 219.02045691312301->100] "
                          "inventory=keep"], notes)

    def test_a_part_the_vessel_does_not_carry_is_refused(self):
        msg = self._refusal({"pid": 333, "partResources": [
            {"part": "Rockomax32.BW", "resources": {"LiquidFuel": 1}}]})
        self.assertIn("vessel 'Depot' carries 0 PART node(s) named "
                      "'Rockomax32.BW'", msg)

    def test_a_part_name_two_parts_share_is_refused(self):
        msg = self._refusal({"pid": 333, "partResources": [
            {"part": "ladder1", "resources": {"LiquidFuel": 1}}]})
        self.assertIn("vessel 'Depot' carries 2 PART node(s) named 'ladder1'", msg)

    def test_a_resource_the_part_does_not_carry_is_refused(self):
        msg = self._refusal({"pid": 333, "partResources": [
            {"part": "Rockomax8BW", "resources": {"MonoPropellant": 1}}]})
        self.assertIn("vessel 'Depot' part 'Rockomax8BW' carries 0 MonoPropellant "
                      "RESOURCE node(s)", msg)

    def test_two_resource_nodes_in_one_part_are_refused(self):
        msg = self._refusal({"pid": 333, "partResources": [
            {"part": "dualTank", "resources": {"LiquidFuel": 3}}]})
        self.assertIn("vessel 'Depot' part 'dualTank' carries 2 LiquidFuel "
                      "RESOURCE node(s)", msg)

    def test_above_max_is_refused_with_the_part_named(self):
        msg = self._refusal({"pid": 333, "partResources": [
            {"part": "Rockomax8BW", "resources": {"LiquidFuel": 361}}]})
        self.assertIn("vessel 'Depot' part 'Rockomax8BW''s LiquidFuel = 361 "
                      "exceeds maxAmount 360", msg)

    def test_negative_is_refused_with_the_part_named(self):
        msg = self._refusal({"pid": 333, "partResources": [
            {"part": "Rockomax8BW", "resources": {"Oxidizer": -1}}]})
        self.assertIn("vessel 'Depot' part 'Rockomax8BW''s Oxidizer = -1 is "
                      "negative", msg)

    def test_a_resource_in_both_forms_is_refused(self):
        msg = self._refusal({"pid": 333, "resources": {"LiquidFuel": 1},
                             "partResources": [{"part": "Rockomax8BW",
                                                "resources": {"LiquidFuel": 1}}]})
        self.assertIn("LiquidFuel in both `resources` and `partResources`", msg)

    def test_the_same_part_twice_is_refused(self):
        msg = self._refusal({"pid": 333, "partResources": [
            {"part": "Rockomax8BW", "resources": {"LiquidFuel": 1}},
            {"part": "Rockomax8BW", "resources": {"Oxidizer": 1}}]})
        self.assertIn("names part 'Rockomax8BW' twice", msg)

    def test_remove_with_part_resources_is_refused(self):
        msg = self._refusal({"pid": 444, "remove": True, "partResources": [
            {"part": "Rockomax16.BW", "resources": {"LiquidFuel": 1}}]})
        self.assertIn("`partResources` together with `remove = true`", msg)

    def test_the_per_vessel_form_still_refuses_this_vessel(self):
        # The refactor shares the node writer; the per-vessel count refusal and
        # its wording are unchanged.
        msg = self._refusal({"pid": 333, "resources": {"Oxidizer": 1}})
        self.assertIn("liveState: vessel 'Depot' carries 2 Oxidizer RESOURCE "
                      "node(s), expected exactly 1 - the patch would have to "
                      "decide how to split 1 across them", msg)


class AddTanksTests(unittest.TestCase):
    """`addTanks`: a RESOURCE node on a part whose recorded craft has no tank for it."""

    ITEM = {"part": "probeCoreOcto.v2", "resource": "MonoPropellant",
            "amount": 50, "maxAmount": 100}
    STATION_A = 2710512000

    def setUp(self):
        path = os.path.join(HARNESS_ROOT, "fixtures", "saves",
                            "bdock-redock-transfer-recorded", "persistent.sfs")
        with open(path, "r", encoding="utf-8", newline="") as f:
            self.text = f.read()

    def _apply(self, *items):
        return savepatch.apply_live_state(
            self.text, [{"pid": self.STATION_A, "addTanks": list(items)}])

    def _errs(self, items, **more):
        return savepatch.validate_live_state(
            {"liveState": [dict(more, pid=5, addTanks=items)]})

    def test_the_part_gains_one_tank_and_nothing_else_moves(self):
        patched, notes = self._apply(self.ITEM)
        self.assertIn("resources=[probeCoreOcto.v2/MonoPropellant none->50]", notes[0])
        old, new = self.text.splitlines(True), patched.splitlines(True)
        self.assertEqual(len(old) + 11, len(new))
        at = next(i for i, (a, b) in enumerate(zip(old, new)) if a != b)
        # The new node closes with the same brace the next old line has, so the first
        # differing line may sit one brace into it; the lines around it are untouched.
        self.assertEqual(sorted(old), sorted(new[:at] + new[at + 11:]))
        lines = patched.replace("\r\n", "\n").split("\n")
        span = [s for _, pid, s in savepatch.flightstate_vessels(lines)
                if pid == str(self.STATION_A)][0]
        part = [p for p in savepatch.child_nodes(lines, span, "PART")
                if savepatch.get_value(lines, p, "name") == self.ITEM["part"]][0]
        tanks = savepatch.child_nodes(lines, part, "RESOURCE")
        self.assertEqual(["ElectricCharge", "MonoPropellant"],
                         [savepatch.get_value(lines, r, "name") for r in tanks])
        # The same keys at the same depth as the tank KSP wrote beside it.
        keys = [[ln.split(" = ")[0] for ln in lines[a:b]] for a, b in tanks]
        self.assertEqual(keys[0], keys[1])

    def test_a_tank_that_is_there_or_cannot_be_placed_is_refused(self):
        for item in (dict(self.ITEM, resource="ElectricCharge"),
                     dict(self.ITEM, part="RadialOreTank"),
                     dict(self.ITEM, part="noSuchPart"),
                     dict(self.ITEM, amount=101)):
            with self.assertRaises(savepatch.LiveStatePatchError):
                self._apply(item)
        with self.assertRaises(savepatch.LiveStatePatchError):
            self._apply(self.ITEM, self.ITEM)

    def test_the_spec_shape(self):
        self.assertEqual([], self._errs([self.ITEM]))
        self.assertEqual([], self._errs([self.ITEM, dict(self.ITEM, part="t")]))
        for bad in ([], self.ITEM, ["t"], [dict(self.ITEM, slots=1)], [{"part": "t"}],
                    [dict(self.ITEM, part=" ")], [dict(self.ITEM, resource=3)],
                    [dict(self.ITEM, amount=-1)], [dict(self.ITEM, amount="1")],
                    [dict(self.ITEM, amount=101)], [dict(self.ITEM, amount=0, maxAmount=0)],
                    [self.ITEM, self.ITEM]):
            self.assertNotEqual([], self._errs(bad), bad)
        errs = self._errs([self.ITEM], remove=True)
        self.assertEqual(1, len(errs), errs)
        self.assertIn("cannot be combined", errs[0])


class ValidatePartResourcesTests(unittest.TestCase):
    def _errs(self, entry):
        return savepatch.validate_live_state({"liveState": [entry]})

    def test_the_ir5_shape_is_accepted(self):
        self.assertEqual([], self._errs({"pid": 4277041026,
                                         "partResources": _IR5_PART_RESOURCES}))
        self.assertIn("partResources", savepatch.ENTRY_KEYS)

    def test_composed_with_disjoint_resources_and_inventory_is_accepted(self):
        self.assertEqual([], self._errs({
            "pid": 5, "resources": {"ElectricCharge": 1}, "inventory": "clear",
            "partResources": [{"part": "t", "resources": {"LiquidFuel": 4.5}}]}))

    def test_rejected_shapes(self):
        ok = {"part": "t", "resources": {"LiquidFuel": 1}}
        cases = {
            "not-a-list": {"part": "t", "resources": {"LiquidFuel": 1}},
            "empty": [],
            "item-not-table": ["t"],
            "unknown-item-key": [dict(ok, slots=1)],
            "missing-part": [{"resources": {"LiquidFuel": 1}}],
            "blank-part": [{"part": " ", "resources": {"LiquidFuel": 1}}],
            "int-part": [{"part": 3, "resources": {"LiquidFuel": 1}}],
            "missing-resources": [{"part": "t"}],
            "resources-not-table": [{"part": "t", "resources": 1}],
            "resources-empty": [{"part": "t", "resources": {}}],
            "amount-string": [{"part": "t", "resources": {"LiquidFuel": "1"}}],
            "amount-bool": [{"part": "t", "resources": {"LiquidFuel": True}}],
            "amount-negative": [{"part": "t", "resources": {"LiquidFuel": -1}}],
            "dup-part": [ok, {"part": "t", "resources": {"Oxidizer": 1}}],
        }
        for name, items in cases.items():
            self.assertNotEqual([], self._errs({"pid": 5, "partResources": items}),
                                "%s must be rejected" % name)

    def test_a_resource_in_both_forms_is_rejected(self):
        errs = self._errs({"pid": 5, "resources": {"LiquidFuel": 1},
                           "partResources": [{"part": "t",
                                              "resources": {"LiquidFuel": 1}}]})
        self.assertEqual(1, len(errs), errs)
        self.assertIn("partResources[0].resources.LiquidFuel: also declared", errs[0])

    def test_remove_with_part_resources_is_rejected(self):
        errs = self._errs({"pid": 5, "remove": True, "partResources": [
            {"part": "t", "resources": {"LiquidFuel": 1}}]})
        self.assertEqual(1, len(errs), errs)
        self.assertIn("cannot be combined", errs[0])

    def test_part_resources_alone_patches_something(self):
        errs = self._errs({"pid": 5})
        self.assertIn("partResources", errs[0])
        self.assertEqual([], self._errs({"pid": 5, "partResources": [
            {"part": "t", "resources": {"LiquidFuel": 0}}]}))

    def test_the_per_vessel_messages_are_unchanged(self):
        self.assertEqual(
            ["fixture.liveState[0].resources.LiquidFuel: -1 must be >= 0"],
            self._errs({"pid": 5, "resources": {"LiquidFuel": -1}}))
        self.assertEqual(
            ["fixture.liveState[0].resources: declared but empty; omit the key "
             "instead"], self._errs({"pid": 5, "resources": {}}))


class CommittedInterbodyPartResourceTests(unittest.TestCase):
    """The IR-5 declaration against the committed `interbody-route-recorded`
    bytes: both Depot tanks read the patched values and nothing else moves."""

    SFS = os.path.join(HARNESS_ROOT, "fixtures", "saves",
                       "interbody-route-recorded", "persistent.sfs")
    DEPOT_PID = 4277041026

    def test_the_ir5_patch_moves_exactly_the_four_amount_lines(self):
        with open(self.SFS, "rb") as fh:
            before = fh.read().decode("utf-8")
        after, notes = savepatch.apply_live_state(
            before, [{"pid": self.DEPOT_PID,
                      "partResources": _IR5_PART_RESOURCES}],
            save_name="interbody-route-recorded")
        diff = _diff_lines(before, after)
        self.assertEqual(4, len(diff), diff)
        for _i, was, now in diff:
            self.assertTrue(was.strip().startswith("amount = "), was)
            self.assertTrue(now.strip().startswith("amount = "), now)
        self.assertEqual(before.count("\r\n"), after.count("\r\n"))
        self.assertEqual(1, len(notes))
        self.assertIn("name=Depot resources=[Rockomax16.BW/LiquidFuel 720->300,"
                      "Rockomax16.BW/Oxidizer 880->366,Rockomax8BW/LiquidFuel ",
                      notes[0])

        lines = _lines(after)
        depot = [span for _n, vpid, span in savepatch.flightstate_vessels(lines)
                 if vpid == str(self.DEPOT_PID)]
        self.assertEqual(1, len(depot))
        read = {}
        for part in savepatch.child_nodes(lines, depot[0], "PART"):
            name = savepatch.get_value(lines, part, "name")
            if name not in ("Rockomax16.BW", "Rockomax8BW"):
                continue
            for res in savepatch.child_nodes(lines, part, "RESOURCE"):
                read[(name, savepatch.get_value(lines, res, "name"))] = \
                    savepatch.get_value(lines, res, "amount")
        self.assertEqual({("Rockomax16.BW", "LiquidFuel"): "300",
                          ("Rockomax16.BW", "Oxidizer"): "366",
                          ("Rockomax8BW", "LiquidFuel"): "0",
                          ("Rockomax8BW", "Oxidizer"): "0"}, read)


if __name__ == "__main__":
    unittest.main()
