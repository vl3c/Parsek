"""Drift gate and geometry of the fixtures `harness/tools/build_second_station.py` derives.

A drifting station has to meet a recorded ship's port with nobody flying, so these cells read
the geometry back from the committed bytes. The attitude chain (`rot`, the body's angle, the
port's place on the ship) is checked on two saves the game wrote just after an undock, whose
ports must point at each other.

Stdlib only; ASCII only; no em dashes.
"""
import importlib.util
import math
import os
import sys
import tomllib
import unittest

HARNESS_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
# Each derived save and the lane that docks in it.
LANES = {"duna-second-station": "DSS-1-second-duna-station-dock-record.toml",
         "minmus-first-station": "MDK-1-minmus-station-dock-record.toml",
         "ike-first-station": "DSI-2-ike-station-dock-record.toml"}
# What each lane hands over: (resource, amount). The capsule at Ike has no fuel tank left.
CARGO = {"duna-second-station": ("LiquidFuel", 60.0), "minmus-first-station": ("LiquidFuel", 60.0),
         "ike-first-station": ("MonoPropellant", 20.0)}
# A supply route's own station is the ship here, and a bigger one drifts onto it: no cargo moves.
BIG_STATION = "route-station-big-station"
BIG_STATION_LANE = "RDK-10-route-to-a-station-on-a-bigger-station.toml"
# mlib.STOCK_BODY_GRAVITY's name of each body by ORBIT REF, and its highest ground (m).
BODY_NAMES = {"1": ("Kerbin", 40000.0), "3": ("Minmus", 5725.0), "6": ("Duna", 8264.0), "7": ("Ike", 12738.0)}
# Ike has no row there: mu, radius, SOI radius (B23-ike-orbit.toml's header).
IKE = (1.8568369e10, 130000.0, 1049598.93)


def _load_builder():
    path = os.path.join(HARNESS_ROOT, "tools", "build_second_station.py")
    sys.path.insert(0, os.path.dirname(path))
    spec = importlib.util.spec_from_file_location("build_second_station", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class SecondStationTests(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.b = _load_builder()
        cls.specs = {}
        for save, lane in dict(LANES, **{BIG_STATION: BIG_STATION_LANE}).items():
            with open(os.path.join(HARNESS_ROOT, "scenarios", lane), "rb") as fh:
                cls.specs[save] = tomllib.load(fh)
        cls.saves = {name: cls._vessels(name) for name in cls.b.TARGETS}

    @classmethod
    def _vessels(cls, save):
        """A committed save's UT and its VESSEL blocks by persistent id."""
        akf = cls.b.akf
        with open(os.path.join(akf.SAVES, save, "persistent.sfs"), encoding="utf-8") as fh:
            lines = fh.read().split("\n")
        at = lines.index("\tFLIGHTSTATE")
        ut = float(next(l for l in lines[at:] if l.startswith("\t\tUT = ")).split(" = ")[1])
        return ut, {akf._value(lines[s:e], cls.b._VK, "persistentId"): lines[s:e]
                    for s, e, _n in akf.vessel_blocks(lines)}

    def _pair(self, name):
        """(ut, ship block, station block) of a derived save."""
        ut, vessels = self.saves[name]
        target = self.b.TARGETS[name]
        return ut, vessels[target.ship_pid], vessels[str(target.station_pid)]

    def _ships(self, save, ready=None):
        """The vessels of a committed save that own one docking port, by persistent id."""
        ut, vessels = self._vessels(save)
        port = self.b.TARGETS[save].port if save in self.b.TARGETS else self.b.PORT_NAME
        out = {}
        for pid, block in vessels.items():
            # Ship refuses a used port; the undocked pairs of the attitude cell are read anyway.
            if ready:
                block = [l.replace("state = Disengage", "state = Ready") for l in block]
            if sum(l == "\t\t\t\tname = " + port for l in block) == 1:
                out[pid] = self.b.Ship(block, ut, port)
        return out

    def test_the_committed_fixtures_match_a_fresh_derivation(self):
        self.assertEqual([], [p for n in self.b.TARGETS for p in self.b.problems(n)])

    def test_the_attitude_chain_on_two_pairs_that_had_just_undocked(self):
        for save in ("bdock-recorded", "bdock-relative-recorded"):
            ships = list(self._ships(save, ready=True).values())
            self.assertEqual(2, len(ships), save)
            one, two = ships
            apart = [q - p for p, q in zip(one.r, two.r)]
            unit = tuple(c / self.b.norm(apart) for c in apart)
            for axis, sign in ((one.axis, 1.0), (two.axis, -1.0)):
                angle = math.degrees(math.acos(min(1.0, sign * self.b.dot(axis, unit))))
                self.assertLess(angle, 2.0, save)

    def test_the_ports_close_on_one_axis(self):
        for name, target in self.b.TARGETS.items():
            ships = self._ships(name)
            ship, station = ships[target.ship_pid], ships[str(target.station_pid)]
            self.assertLess(self.b.dot(ship.axis, station.axis), -0.999999)
            gap = [q + b - p - a for p, a, q, b in
                   zip(ship.r, ship.face, station.r, station.face)]
            along = self.b.dot(gap, ship.axis)
            self.assertAlmostEqual(target.gap, along, delta=0.01)
            aside = [g - along * a for g, a in zip(gap, ship.axis)]
            self.assertLess(self.b.norm(aside), 0.01)
            speed = [q - p for p, q in zip(ship.v, station.v)]
            self.assertAlmostEqual(-self.b.SPEED, self.b.dot(speed, ship.axis), delta=1e-4)
            self.assertAlmostEqual(self.b.SPEED, self.b.norm(speed), delta=1e-4)

    def test_the_turn_of_the_moon_on_the_ship_that_was_flown_there(self):
        """The saved lat / lon of the ships at Minmus and Ike and their ORBITs agree through `BODIES`."""
        for name in ("minmus-first-station", "ike-first-station"):
            target = self.b.TARGETS[name]
            ut, vessels = self._vessels(target.source)
            block = vessels[target.ship_pid]
            ship = self.b.Ship(block, ut)
            lat, lon = (math.radians(float(self.b.akf._value(block, self.b._VK, k)))
                        for k in ("lat", "lon"))
            up = self.b.body_to_orbit_frame(
                ship.ref, ut, (math.cos(lat) * math.cos(lon), math.sin(lat),
                               math.cos(lat) * math.sin(lon)))
            off = self.b.norm(self.b.cross(up, tuple(c / self.b.norm(ship.r) for c in ship.r)))
            self.assertGreater(self.b.dot(up, ship.r), 0, name)
            self.assertLess(math.degrees(off), 0.01, name)

    def _drift(self, name, spin):
        """Seconds until the faces meet and how far apart they are sideways then, both ships
        falling round the body, their attitude held (`spin` 0) or turning with the world."""
        ut, ship, station = self._pair(name)
        port = self.b.TARGETS[name].port
        one, two = self.b.Ship(ship, ut, port), self.b.Ship(station, ut, port)
        mu, dt, t = self.b.BODIES[one.ref][0], 0.05, 0.0
        ends = [(list(s.r), list(s.v)) for s in (one, two)]

        def kick(half):
            for r, v in ends:
                pull = -mu / self.b.norm(r) ** 3 * half
                for k in range(3):
                    v[k] += pull * r[k]

        def turned(v):
            c, s = math.cos(spin * t), math.sin(spin * t)
            return (v[0] * c - v[1] * s, v[0] * s + v[1] * c, v[2])
        while t < 200.0:
            kick(dt / 2)
            for r, v in ends:
                for k in range(3):
                    r[k] += v[k] * dt
            kick(dt / 2)
            t += dt
            axis, a, b = turned(one.axis), turned(one.face), turned(two.face)
            gap = [ends[1][0][k] + b[k] - ends[0][0][k] - a[k] for k in range(3)]
            along = self.b.dot(gap, axis)
            if along <= 0.0:
                return t, self.b.norm([g - along * c for g, c in zip(gap, axis)])
        self.fail("%s: the ports never meet" % name)

    def test_the_tide_leaves_the_ports_inside_their_pull(self):
        # Stock ModuleDockingNode: acquireRange 0.5 m, captureMaxRvel 0.3 m/s.
        self.assertLess(self.b.SPEED, 0.3)
        for name, spec in self.specs.items():
            ut, ship, _station = self._pair(name)
            period = self.b.BODIES[self.b.Ship(ship, ut, self.b.TARGETS[name].port).ref][2]
            waits = [float(s["args"]["ut"]) for s in spec["driver"]["steps"] if s["cmd"] == "WarpToUT"]
            for spin in (0.0, 2.0 * math.pi / period):
                seconds, aside = self._drift(name, spin)
                self.assertLess(aside, 0.1, name)
                # The transfer is asked for once the ports have been closed for half a minute; a lane
                # that only reads the joined station needs less.
                self.assertGreater(waits[0] - ut - seconds, 15.0 if name == BIG_STATION else 30.0, name)
            self.assertLess((waits[0] if name == BIG_STATION else waits[-1]) - ut, 120.0, name)

    def test_both_vessels_stand_on_one_low_safe_orbit(self):
        sys.path.insert(0, os.path.join(HARNESS_ROOT, "missions", "lib"))
        import mlib
        akf = self.b.akf
        for name in self.b.TARGETS:
            ut, *pair = self._pair(name)
            refs = set()
            for block in pair:
                self.assertEqual("ORBITING", akf._value(block, self.b._VK, "sit"))
                at = block.index(self.b._VK + "ORBIT")
                orbit = block[at:akf._block_end(block, at)]
                refs.add(akf._value(orbit, self.b._P, "REF"))
                body, ground = BODY_NAMES[akf._value(orbit, self.b._P, "REF")]
                mu, radius, soi = dict(mlib.STOCK_BODY_GRAVITY, Ike=IKE)[body]
                self.assertEqual(mu, self.b.BODIES[akf._value(orbit, self.b._P, "REF")][0])
                sma, ecc = (float(akf._value(orbit, self.b._P, k)) for k in ("SMA", "ECC"))
                self.assertEqual(ut, float(akf._value(orbit, self.b._P, "EPH")))
                self.assertGreater(sma * (1 - ecc) - radius, ground + 30000.0, name)
                self.assertLess(sma * (1 + ecc), 0.25 * soi, name)
            self.assertEqual(1, len(refs), name)

    def test_nothing_is_locked_past_the_save_and_the_thrusters_are_off(self):
        """Stock refuses to switch an action group before the UT behind its state."""
        for name in self.b.TARGETS:
            ut, ship, station = self._pair(name)
            for block in (ship, station):
                at = block.index(self.b._VK + "ACTIONGROUPS")
                groups = dict(l.strip().split(" = ") for l in
                              block[at + 2:self.b.akf._block_end(block, at) - 1])
                self.assertEqual(17, len(groups))
                self.assertLessEqual(max(float(g.split(", ")[1]) for g in groups.values()), ut, name)
                self.assertTrue(groups["RCS"].startswith("False, "), name)

    def _tanks(self, block, resource):
        """(amount, room) of a resource in each part of a vessel that holds it."""
        rows = [i for i, l in enumerate(block) if l == self.b._P + "\tname = " + resource]
        held = [[float(block[i + k].split(" = ")[1]) for k in (1, 2)] for i in rows]
        return [(amount, most - amount) for amount, most in held]

    def test_the_ship_has_the_cargo_the_station_has_room_for(self):
        for name, target in self.b.TARGETS.items():
            if name == BIG_STATION:
                continue
            _ut, ship, station = self._pair(name)
            resource, amount = CARGO[name]
            tanks = self._tanks(station, resource)
            self.assertEqual(amount, tanks[0][1], name)
            # The transfer draws on every other tank, so none of the station's may give any.
            self.assertEqual(0.0, sum(held for held, _room in tanks[1:]), name)
            self.assertGreater(sum(held for held, _room in self._tanks(ship, resource)), amount, name)
            steps = self.specs[name]["driver"]["steps"]
            moved = next(s for s in steps if s.get("args", {}).get("button") == "transfer")
            self.assertEqual(resource, moved["args"]["resource"])

    def test_the_bigger_station_keeps_its_id_and_is_the_only_new_vessel(self):
        """Stock keeps the higher type, and of equal types the one more than 10 kg heavier."""
        _ut, small, big = self._pair(BIG_STATION)
        akf, vk = self.b.akf, self.b._VK
        self.assertEqual(["Station", "Station"], [akf._value(v, vk, "type") for v in (small, big)])
        tonnes = [sum(float(akf._value(v[s:e], self.b._P, "mass")) for s, e in akf.part_ranges(v))
                  + sum(held * unit for name, unit in (("Ore", 0.01), ("LiquidFuel", 0.005), ("Oxidizer", 0.005))
                        for held, _room in self._tanks(v, name)) for v in (small, big)]
        self.assertGreater(tonnes[1], tonnes[0] + 5.0)
        self.assertEqual([], self._tanks(big, "Ore"))
        source = self._vessels(self.b.TARGETS[BIG_STATION].source)[1]
        have = self.saves[BIG_STATION][1]
        self.assertEqual({str(self.b.TARGETS[BIG_STATION].station_pid)}, set(have) - set(source))
        self.assertEqual(source, {pid: have[pid] for pid in source})

    def test_the_ship_is_the_one_its_tree_was_recording(self):
        """The live vessel is the tree's last recording, launch for launch, so the tree goes on.
        Minmus and Ike: the save also holds the copy the ship was still recording into."""
        for name, target in self.b.TARGETS.items():
            if name == BIG_STATION:
                continue
            _ut, ship, _station = self._pair(name)
            with open(os.path.join(self.b.akf.SAVES, name, "persistent.sfs"), encoding="utf-8") as fh:
                trees = fh.read().split("\n\t\tRECORDING_TREE\n")[1:]
            copies = [t for t in trees if "\n\t\t\tisActive = True\n" in t]
            self.assertEqual(0 if name == "duna-second-station" else 1, len(copies))
            self.assertEqual(1, len(trees) - len(copies))
            for tree in trees:
                last = tree.split("activeRecordingId = ")[1].split("\n")[0]
                row = tree.split("\t\t\t\trecordingId = %s\n" % last)[1].split("\n\t\t\t}\n")[0]
                self.assertIn("vesselPersistentId = %s\n" % target.ship_pid, row)
                guid = row.split("recordedVesselGuid = ")[1].split("\n")[0]
                self.assertEqual(guid, self.b.akf._value(ship, self.b._VK, "pid"))
                if tree in copies:
                    required = self.specs[name]["expectations"]["logContracts"]["required"]
                    self.assertTrue(any("activeRec='%s'" % last in p for p in required))

    def test_the_lane_names_the_station_and_its_tank(self):
        self.assertEqual(set(self.b.TARGETS), set(LANES) | {BIG_STATION})
        for name, spec in self.specs.items():
            self.assertEqual("fixtures/saves/" + name, spec["fixture"]["saveTemplate"])
            if name == BIG_STATION:
                continue
            target = self.b.TARGETS[name]
            steps = spec["driver"]["steps"]
            moved = next(s for s in steps if s.get("args", {}).get("button") == "transfer")
            self.assertEqual(self.b.akf.part_ids(target.slot, target.tank)[2], moved["args"]["partPid"])
            self.assertTrue(any("targetPid=%d " % target.station_pid in p
                                for p in spec["expectations"]["logContracts"]["required"]))
            # The tree has to be taken up again: nothing may stop or drop it before the dock.
            cmds = [s["cmd"] for s in steps]
            self.assertNotIn("StopRecording", cmds[:cmds.index("PartAction")])
            self.assertNotIn("DiscardTree", cmds[:cmds.index("PartAction")])

    def _one(self, name, start):
        required = self.specs[name]["expectations"]["logContracts"]["required"]
        hits = [p for p in required if start in p]
        self.assertEqual(1, len(hits), start)
        return hits[0]

    def test_the_new_patterns(self):
        """Lines from their C# format strings with each save's names; DSS-1's are the ones its
        green flight wrote."""
        flown = {
            "duna-second-station": dict(
                station="2710531000", ship="1567898946", name="Duna Supply 1", tank="2710031000",
                mark="dss1-undock", dock="72353551.159989327", undock="72353590.1399812",
                parts=31, other="3620499050"),
            "minmus-first-station": dict(
                station="2710532000", ship="3620499050", name="Kerbal X", tank="1710032000",
                mark="mdk1-undock", dock="279540.3084146669", undock="279580.2284146669",
                parts=28, other="2710531000"),
            "ike-first-station": dict(
                station="2710533000", ship="1567898946", name="Duna Supply 1", tank="1710033003",
                mark="dsi2-undock", dock="72365415.7", undock="72365455.6",
                parts=7, other="1413036399")}
        for save, f in flown.items():
            _ut, ship, station = self._pair(save)
            ends = len(list(self.b.akf.part_ranges(station)))
            self.assertEqual(f["parts"], len(list(self.b.akf.part_ranges(ship))))
            # ParsekFlightSplitBrancher.CreateMergeBranch and CreateSplitBranch
            window = ("[Parsek][INFO][Flight] Route proof dock window captured: child=ab12 "
                      "window=dock-%s-target-%s targetPid=%s kind=DockingPort transportParts=%d "
                      "endpointParts=%d endpointRoot=4038031000")
            pattern = self._one(save, "dock window captured")
            self.assertRegex(window % (f["dock"], f["station"], f["station"], f["parts"], ends), pattern)
            self.assertNotRegex(window % (f["dock"], f["other"], f["other"], f["parts"], ends), pattern)
            done = ("MISSIONMARK label=%s ut=1\n[Parsek][INFO][Flight] Route proof "
                    "dock window completed on undock: parent=ab12 ut=%s windowRecording=ab12")
            pattern = self._one(save, "completed on undock")
            self.assertRegex(done % (f["mark"], f["undock"]), pattern)
            self.assertNotRegex(done % (f["mark"], f["dock"]), pattern)
            # ParsekFlightSplitBrancher.CreateSplitBranch, UndockStationHalf.FormatDecision and
            # FlightRecorder.RelativeAnchors; the station has a new pid after the undock
            left = ("MISSIONMARK label=%s ut=1\n[Parsek][INFO][Flight] CreateSplitBranch: undock "
                    "station half bp=ab12 focused=%s stationPid=77 shipPid=%s "
                    "rule=dock-partner-outside-the-flight dockBp=ab12\n[Parsek][INFO][Anchor] RELATIVE "
                    "mode entered: anchorRecordingId=%s source=Live diagnosticPid=%s "
                    "previousAnchorRecordingId=(none) previousDiagnosticPid=0 dist=3.1m ")
            pattern = self._one(save, "undock station half")
            self.assertRegex(left % (f["mark"], "ship", f["ship"], "a" * 32, "77"), pattern)
            self.assertNotRegex(left % (f["mark"], "ship", f["ship"], "a" * 32, "78"), pattern)
            self.assertNotRegex(left % (f["mark"], "station", f["ship"], "a" * 32, "77"), pattern)
            # TestCommandPartAction.FormatAppliedLine and the transfer tail
            resource, amount = CARGO[save]
            held, room = self._tanks(station, resource)[0]
            tank = ("partaction applied button=transfer pid={ship} part='{part}' "
                    "partId={tank} event=TransferResource newPid=0 newName='' vessels=2->2 "
                    "activePid={ship} activeName='{name}' converter='' state='' count=1 packed=0 "
                    "warpIndex=0 warpRate=1 ut=1.5").format(
                        part="Rockomax16.BW" if resource == "LiquidFuel" else "rcsTankRadialLong", **f) + (
                    " resource={0} moved=%.4f sources=1 destBefore={1:.4f} "
                    "destAfter=%.4f destMax={2:.4f}").format(resource, held, held + room)
            pattern = self._one(save, "button=transfer")
            self.assertRegex(tank % (amount, held + amount), pattern)
            self.assertNotRegex(tank % (12.0, held + 12.0), pattern)

    def test_the_patterns_of_the_copy_that_goes_on(self):
        """MDK-1 and DSI-2: the load resumes the saved copy, the commit appends to the kept row."""
        self._copy_goes_on(
            "minmus-first-station", "bd38d22e72a24ab2ab7967b806b986c6", "Kerbal X", 12,
            "2188178f190144c88408815019d31e8e", "6c3d41b952b7493ca960fb5b66e7a94c", 4)
        self._copy_goes_on(
            "ike-first-station", "3daf0cff159d413794c626137cd81002", "Duna Supply 1", 18,
            "e20bd4f72c2743118d5508dbc2061140", "c2cabc12727d4417acb08c24f15733d6", 3)

    def _copy_goes_on(self, save, tree, ship, rows, row, chain, index):
        ut, pid = self._pair(save)[0], self.b.TARGETS[save].ship_pid
        with open(os.path.join(self.b.akf.SAVES, save, "persistent.sfs"), encoding="utf-8") as fh:
            text = fh.read()
        committed = text.split("\n\t\tRECORDING_TREE\n")[1]
        self.assertIn("\t\t\tid = %s\n" % tree, committed)
        self.assertEqual(rows, committed.count("\n\t\t\tRECORDING\n"))
        self.assertIn("attemptTreeId = %s\n" % tree, text)
        self.assertIn("attemptResumedRecordingId = %s\n" % row, text)
        block = committed.split("\t\t\t\trecordingId = %s\n" % row)[1].split("\n\t\t\t}\n")[0]
        for want in ("chainId = " + chain, "chainIndex = %d" % index, "splitRuleVersion = 4"):
            self.assertIn("\t%s\n" % want, block)
        # ParsekScenario.TryRearmSaveAttemptForRestoredTree
        self.assertRegex(
            "OnLoad: re-armed the save's committed-tree restore attempt for tree '%s' id=%s from the save's "
            "committed copy (committedRecordings=%d heldEvents=0 savedArmReason=x)" % (ship, tree, rows),
            self._one(save, "re-armed"))
        # ParsekFlight.RestoreActiveTreeFromPending
        resumed = ("RestoreActiveTreeFromPending: resumed recording tree '{0}' activeRec='%s' "
                   "vessel='{0}' pid=%s at UT={1:.1f}").format(ship, ut + 0.1)
        pattern = self._one(save, "resumed recording tree")
        self.assertRegex(resumed % (row, pid), pattern)
        self.assertNotRegex(resumed % ("0" * 32, pid), pattern)
        # TreeCommitService.AppendLaterFlightsOfVersion4Rows
        line = ("CommitTree: split rules v4 append: later flight of '%s' (tree=%s) appended as '%s' "
                "chain=%s:%d from the commit end 279488.28841466608 [279488.28841466608,279540.3]")
        pattern = self._one(save, "v4 append")
        self.assertRegex(line % (row, tree, "a" * 32, chain, index + 1), pattern)
        self.assertNotRegex(line % (row, tree, "a" * 32, chain, index), pattern)


if __name__ == "__main__":
    unittest.main()
