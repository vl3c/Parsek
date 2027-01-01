import os
import tempfile
import unittest

import slots


class SlotNameTests(unittest.TestCase):
    def test_copy_one_is_the_profile_dir(self):
        self.assertEqual(slots.slot_name("stock-minimal"), "stock-minimal")
        self.assertEqual(slots.slot_name("stock-minimal", 2), "stock-minimal-2")

    def test_parse_round_trips_every_profile_and_copy(self):
        for profile in slots.PROFILE_PORT_BASE:
            for copy in range(1, slots.MAX_COPIES + 1):
                self.assertEqual(slots.parse_slot_name(slots.slot_name(profile, copy)),
                                 (profile, copy))

    def test_parse_refuses_foreign_and_malformed_names(self):
        for bad in ["", "stock-minimal-1", "stock-minimal-0", "stock-minimal-02",
                    "stock-minimal-x", "results-archive", ".artifact-cache",
                    "stock-minimal-%d" % (slots.MAX_COPIES + 1)]:
            with self.assertRaises(slots.SlotError, msg=bad):
                slots.parse_slot_name(bad)

    def test_bad_copy_and_profile_refused(self):
        for copy in [0, -1, slots.MAX_COPIES + 1, True, 1.0]:
            with self.assertRaises(slots.SlotError):
                slots.slot_name("stock-minimal", copy)
        with self.assertRaises(slots.SlotError):
            slots.slot_name("nope", 1)


class PortTests(unittest.TestCase):
    def test_stock_minimal_copy_one_keeps_the_legacy_ports(self):
        self.assertEqual(slots.krpc_ports("stock-minimal", 1), (50000, 50001))

    def test_the_profile_port_bases_are_pinned(self):
        # A moved base re-stamps every provisioned copy of that profile, so the
        # blocks are pinned value for value (modded-restock: design-part-ghost-parity.md
        # E.6, the next free 20-port block after modded-compat; c1-career the block
        # after that; steam-mirror the next; modded-realchute the one after;
        # then modded-parts, modded-planets, modded-sites, modded-planes, modded-rockets,
        # modded-bluedog and, after a gap, modded-discovery, modded-procedural and
        # modded-nertea; modded-b9aero and modded-stations at the bases their brief of
        # 2026-12-24 gave them, stock-nofixes and
        # modded-minor-planets above them, then modded-sterling, modded-raidernick,
        # modded-realplume,
        # modded-terrain, modded-strategia, modded-starship and the later ones).
        self.assertEqual(slots.PROFILE_PORT_BASE,
                         {"stock-minimal": 50000, "stock-tree": 50020,
                          "modded-compat": 50040, "modded-restock": 50060,
                          "c1-career": 50080, "steam-mirror": 50100,
                          "modded-realchute": 50120, "modded-parts": 50140,
                          "modded-planets": 50160, "modded-sites": 50180,
                          "modded-planes": 50200, "modded-rockets": 50220,
                          "modded-bluedog": 50240, "modded-discovery": 50300,
                          "modded-procedural": 50320, "modded-nertea": 50340,
                          "modded-b9aero": 50360,
                          "modded-stations": 50380, "modded-usi": 50400,
                          "stock-nofixes": 50420,
                          "modded-minor-planets": 50440,
                          "modded-sterling": 50460, "modded-raidernick": 50480,
                          "modded-terrain": 50500, "modded-strategia": 50520,
                          "modded-starship": 50540, "modded-range": 50560, "modded-ferram": 50580,
                          "modded-lights": 50600,
                          "modded-background": 50620, "modded-wildblue": 50800, "modded-realplume": 50640,
                          "modded-funding": 50660, "modded-scrapyard": 50880, "modded-rescale": 50680,
                          "modded-cryo": 50700,
                          "modded-avalanche": 50720, "modded-krash": 50760, "modded-kiu": 50780,
                          "modded-seamless": 50840,
                          "modded-paint": 50740, "modded-buffalo": 50820,
                          "modded-pbr": 50900, "modded-jnsq": 50860,
                          "modded-wheels": 50940, "modded-sunkworks": 50920})
        for profile, base in (("modded-planes", 50200), ("modded-rockets", 50220),
                              ("modded-bluedog", 50240)):
            self.assertEqual(slots.krpc_ports(profile, 1), (base, base + 1))
            self.assertEqual(slots.krpc_ports(profile, 2), (base + 2, base + 3))
            self.assertEqual(slots.parse_slot_name(profile + "-2"), (profile, 2))
        self.assertEqual(slots.krpc_ports("modded-parts", 1), (50140, 50141))
        self.assertEqual(slots.krpc_ports("modded-parts", 2), (50142, 50143))
        self.assertEqual(slots.parse_slot_name("modded-parts-2"), ("modded-parts", 2))
        self.assertEqual(slots.krpc_ports("modded-planets", 1), (50160, 50161))
        self.assertEqual(slots.parse_slot_name("modded-planets-2"), ("modded-planets", 2))
        self.assertEqual(slots.krpc_ports("modded-sites", 1), (50180, 50181))
        self.assertEqual(slots.parse_slot_name("modded-sites-2"), ("modded-sites", 2))
        self.assertEqual(slots.krpc_ports("modded-discovery", 1), (50300, 50301))
        self.assertEqual(slots.parse_slot_name("modded-discovery-2"), ("modded-discovery", 2))
        self.assertEqual(slots.krpc_ports("modded-usi", 1), (50400, 50401))
        self.assertEqual(slots.parse_slot_name("modded-usi-2"), ("modded-usi", 2))
        self.assertEqual(slots.krpc_ports("modded-sterling", 1), (50460, 50461))
        self.assertEqual(slots.parse_slot_name("modded-sterling-2"), ("modded-sterling", 2))
        self.assertEqual(slots.krpc_ports("modded-raidernick", 1), (50480, 50481))
        self.assertEqual(slots.parse_slot_name("modded-raidernick-2"), ("modded-raidernick", 2))
        self.assertEqual(slots.krpc_ports("modded-realplume", 1), (50640, 50641))
        self.assertEqual(slots.parse_slot_name("modded-realplume-2"), ("modded-realplume", 2))
        self.assertEqual(slots.krpc_ports("modded-terrain", 1), (50500, 50501))
        self.assertEqual(slots.parse_slot_name("modded-terrain-2"), ("modded-terrain", 2))
        self.assertEqual(slots.krpc_ports("modded-starship", 1), (50540, 50541))
        self.assertEqual(slots.parse_slot_name("modded-starship-2"), ("modded-starship", 2))
        self.assertEqual(slots.krpc_ports("modded-range", 1), (50560, 50561))
        self.assertEqual(slots.parse_slot_name("modded-range-2"), ("modded-range", 2))
        self.assertEqual(slots.krpc_ports("modded-ferram", 1), (50580, 50581))
        self.assertEqual(slots.parse_slot_name("modded-ferram-2"), ("modded-ferram", 2))
        self.assertEqual(slots.krpc_ports("modded-background", 1), (50620, 50621))
        self.assertEqual(slots.parse_slot_name("modded-background-2"), ("modded-background", 2))
        self.assertEqual(slots.krpc_ports("modded-kiu", 1), (50780, 50781))
        self.assertEqual(slots.parse_slot_name("modded-kiu-2"), ("modded-kiu", 2))
        self.assertEqual(slots.krpc_ports("modded-krash", 1), (50760, 50761))
        self.assertEqual(slots.parse_slot_name("modded-krash-2"), ("modded-krash", 2))
        self.assertEqual(slots.krpc_ports("modded-avalanche", 1), (50720, 50721))
        self.assertEqual(slots.parse_slot_name("modded-avalanche-2"), ("modded-avalanche", 2))
        self.assertEqual(slots.krpc_ports("modded-wildblue", 1), (50800, 50801))
        self.assertEqual(slots.parse_slot_name("modded-wildblue-2"), ("modded-wildblue", 2))
        self.assertEqual(slots.krpc_ports("modded-buffalo", 1), (50820, 50821))
        self.assertEqual(slots.parse_slot_name("modded-buffalo-2"), ("modded-buffalo", 2))
        self.assertEqual(slots.krpc_ports("stock-nofixes", 1), (50420, 50421))
        self.assertEqual(slots.parse_slot_name("stock-nofixes-2"), ("stock-nofixes", 2))
        self.assertEqual(slots.krpc_ports("modded-restock", 1), (50060, 50061))
        self.assertEqual(slots.parse_slot_name("modded-restock-2"), ("modded-restock", 2))
        self.assertEqual(slots.krpc_ports("c1-career", 1), (50080, 50081))
        self.assertEqual(slots.parse_slot_name("c1-career-2"), ("c1-career", 2))
        self.assertEqual(slots.krpc_ports("steam-mirror", 1), (50100, 50101))
        self.assertEqual(slots.krpc_ports("steam-mirror", 2), (50102, 50103))
        self.assertEqual(slots.parse_slot_name("steam-mirror-2"), ("steam-mirror", 2))
        self.assertEqual(slots.krpc_ports("modded-realchute", 1), (50120, 50121))
        self.assertEqual(slots.krpc_ports("modded-realchute", 2), (50122, 50123))
        self.assertEqual(slots.parse_slot_name("modded-realchute-2"), ("modded-realchute", 2))

    def test_every_slot_of_every_profile_has_unique_ports(self):
        seen = {}
        for profile in slots.PROFILE_PORT_BASE:
            for copy in range(1, slots.MAX_COPIES + 1):
                for port in slots.krpc_ports(profile, copy):
                    self.assertNotIn(port, seen, "%s#%d" % (profile, copy))
                    seen[port] = (profile, copy)

    def test_port_blocks_do_not_overlap(self):
        bases = sorted(slots.PROFILE_PORT_BASE.values())
        for a, b in zip(bases, bases[1:]):
            self.assertGreaterEqual(b - a, slots.PORT_BLOCK)


class PathTests(unittest.TestCase):
    def test_instance_dir_and_lock(self):
        root = os.path.abspath("umb")
        self.assertEqual(slots.instance_dir(root, "stock-tree-3"),
                         os.path.join(root, "automation", "stock-tree-3"))
        lock = slots.slot_lock_path(root, "stock-minimal-2")
        self.assertEqual(os.path.basename(lock), ".ksp-slot-stock-minimal-2.lock")
        self.assertEqual(slots.slot_from_lock_name(os.path.basename(lock)), "stock-minimal-2")
        self.assertIsNone(slots.slot_from_lock_name(".ksp-machine.lock"))
        # A profile only a newer checkout knows keeps its name: the lock is real.
        self.assertEqual(slots.slot_from_lock_name(".ksp-slot-future-pack-2.lock"), "future-pack-2")
        self.assertIsNone(slots.slot_from_lock_name(".ksp-slot-.lock"))

    def test_prefix_is_not_the_same_instance(self):
        with tempfile.TemporaryDirectory() as tmp:
            a = os.path.join(tmp, "stock-minimal")
            b = os.path.join(tmp, "stock-minimal-2")
            os.makedirs(a)
            os.makedirs(b)
            self.assertTrue(slots.same_instance_dir(a, a + os.sep))
            self.assertFalse(slots.same_instance_dir(a, b))
            self.assertFalse(slots.exe_belongs_to_instance(os.path.join(b, "KSP_x64.exe"), a))
            self.assertTrue(slots.exe_belongs_to_instance(os.path.join(a, "KSP_x64.exe"), a))
            self.assertTrue(slots.exe_belongs_to_instance(None, a))

    def test_discover_orders_and_filters(self):
        names = ["stock-tree", "stock-minimal-3", "results-archive", "stock-minimal",
                 "stock-minimal-2", ".artifact-cache", "modded-compat"]
        self.assertEqual(slots.discover_slots(names),
                         ["modded-compat", "stock-minimal", "stock-minimal-2",
                          "stock-minimal-3", "stock-tree"])
        self.assertEqual(slots.discover_slots(names, ["stock-minimal"]),
                         ["stock-minimal", "stock-minimal-2", "stock-minimal-3"])


class LaunchSpacingTests(unittest.TestCase):
    def test_wait(self):
        self.assertEqual(slots.launch_wait_seconds(None, 100.0), 0.0)
        self.assertEqual(slots.launch_wait_seconds(100.0, 105.0, 15.0), 10.0)
        self.assertEqual(slots.launch_wait_seconds(100.0, 130.0, 15.0), 0.0)
        self.assertEqual(slots.launch_wait_seconds(200.0, 100.0, 15.0), 0.0)

    def test_only_fresh_whole_launch_records_are_waited_for(self):
        rec = slots.build_launch_record(100.0, "/a/one", 7)
        later = slots.build_launch_record(150.0, "/a/two", 8)
        wait_for = slots.launch_records_to_wait_for
        self.assertEqual([rec], wait_for([rec], 100.0))
        self.assertEqual([rec, later], wait_for([rec, later], 189.0))
        self.assertEqual([later], wait_for([rec, later], 190.0))
        self.assertEqual([], wait_for([rec], 99.0), "a clock jump")
        for bad in (None, [], {}, rec, ["x"], [dict(rec, pid=None)], [dict(rec, instance="")],
                    [dict(rec, epoch="x")]):
            self.assertEqual([], wait_for(bad, 100.0))


if __name__ == "__main__":
    unittest.main()
