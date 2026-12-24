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
LANE = os.path.join(HARNESS_ROOT, "scenarios", "DSS-1-second-duna-station-dock-record.toml")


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
        with open(LANE, "rb") as fh:
            cls.spec = tomllib.load(fh)

    def _ships(self, save, ready=None):
        """The vessels of a committed save that own one docking port, by persistent id."""
        akf = self.b.akf
        with open(os.path.join(akf.SAVES, save, "persistent.sfs"), encoding="utf-8") as fh:
            lines = fh.read().split("\n")
        at = lines.index("\tFLIGHTSTATE")
        ut = float(next(l for l in lines[at:] if l.startswith("\t\tUT = ")).split(" = ")[1])
        out = {}
        for start, end, _name in akf.vessel_blocks(lines):
            # Ship refuses a used port; the undocked pairs of the attitude cell are read anyway.
            block = [l.replace("state = Disengage", "state = Ready") if ready else l
                     for l in lines[start:end]]
            if sum(l == "\t\t\t\tname = " + self.b.PORT_NAME for l in block) != 1:
                continue
            pid = next(l for l in block if l.startswith("\t\t\tpersistentId = ")).split(" = ")[1]
            out[pid] = self.b.Ship(block, ut)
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
            self.assertAlmostEqual(self.b.GAP_M, along, delta=0.01)
            aside = [g - along * a for g, a in zip(gap, ship.axis)]
            self.assertLess(self.b.norm(aside), 0.01)
            speed = [q - p for p, q in zip(ship.v, station.v)]
            self.assertAlmostEqual(-self.b.SPEED, self.b.dot(speed, ship.axis), delta=1e-4)
            self.assertAlmostEqual(self.b.SPEED, self.b.norm(speed), delta=1e-4)

    def test_the_lane_names_the_station_and_its_tank(self):
        name = os.path.basename(self.spec["fixture"]["saveTemplate"])
        target = self.b.TARGETS[name]
        steps = self.spec["driver"]["steps"]
        moved = next(s for s in steps if s.get("args", {}).get("button") == "transfer")
        self.assertEqual(self.b.akf.part_ids(target.slot, 0)[2], moved["args"]["partPid"])
        self.assertTrue(any("targetPid=%d " % target.station_pid in p
                            for p in self.spec["expectations"]["logContracts"]["required"]))
        # The tree has to be taken up again: nothing may stop or drop it before the dock.
        cmds = [s["cmd"] for s in steps]
        self.assertNotIn("StopRecording", cmds[:cmds.index("PartAction")])
        self.assertNotIn("DiscardTree", cmds[:cmds.index("PartAction")])

    def test_the_new_patterns(self):
        required = self.spec["expectations"]["logContracts"]["required"]

        def one(start):
            return next(p for p in required if start in p)
        # ParsekFlightSplitBrancher.CreateMergeBranch and CreateSplitBranch
        window = ("[Parsek][INFO][Flight] Route proof dock window captured: child=ab12 "
                  "window=w-1 targetPid=%s kind=DockingPort transportParts=10 endpointParts=3 "
                  "endpointRoot=4038031000")
        self.assertRegex(window % "2710531000", one("dock window captured"))
        self.assertNotRegex(window % "3620499050", one("dock window captured"))
        done = ("MISSIONMARK label=dss1-undock ut=72353590\n[Parsek][INFO][Flight] Route proof "
                "dock window completed on undock: parent=ab12 ut=72353590.419999987")
        self.assertRegex(done, one("completed on undock"))
        # TestCommandPartAction.FormatAppliedLine and the transfer tail
        tank = ("partaction applied button=transfer pid=1567898946 part='Rockomax16.BW' "
                "partId=2710031000 event=TransferResource newPid=0 newName='' vessels=2->2 "
                "activePid=1567898946 activeName='Duna Supply 1' converter='' state='' count=1 "
                "resource=LiquidFuel moved=%s sources=1 destBefore=660.0000 "
                "destAfter=%s destMax=720.0000")
        self.assertRegex(tank % ("60.0000", "720.0000"), one("button=transfer"))
        self.assertNotRegex(tank % ("12.0000", "672.0000"), one("button=transfer"))


if __name__ == "__main__":
    unittest.main()
