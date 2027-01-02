using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using UnityEngine;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // A station that is docked to a bigger ship is that ship for KSP when the ship kept its own id: loops and routes find it
    // by the part that was its root. Rules: route-and-loop-rules.md, "The station was refuelled, extended or docked to a bigger ship".
    [Collection("Sequential")]
    public class StationOnABiggerShipTests : IDisposable
    {
        private const string Fixture = "depot-route-recorded", Flight = "c9ef80ee", TwoStations = "duna-two-stations-recorded", ToTwoStations = "3daf0cff";
        private const uint Station = 3620499050u, First = 1413036399u, Second = 2180933816u, SecondAsRecorded = 2710531000u, Ship = 999u, ShipRoot = 501u;
        private const string FirstGuid = "46b6065daf2246a293008378e605c0f9";
        private const string ShipGuid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", LaterGuid = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public StationOnABiggerShipTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
        }

        public void Dispose()
        {
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private LoopFlight Load(string fixture = Fixture, string flight = Flight)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture, flight);
            ParsekLog.TestSinkForTesting = log.Add;
            return f;
        }

        private LoopFlight Play(LoopFlight f, bool route)
        {
            f = route ? f.AsRoute() : f.Loop();
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        private static double[] Launches(LoopFlight f) => LaunchTable.First(f.Unit, 4).Select(l => l.UT).ToArray();

        // The ship arrives where the station is, docks to it and keeps its own id.
        private uint DockToAShip(uint station, OrbitSegment? elsewhere = null)
        {
            uint root = world.RootPartOf(station);
            world.AddStation(Ship, ShipGuid, "Big Ship", elsewhere ?? world.StationOrbit(station));
            world.GiveParts(Ship, ShipRoot, ShipRoot + 1);
            world.DockInto(station, Ship);
            return root;
        }

        // catches: the station read as gone while it hangs on a ship that kept its own id. A route held for good, a loop flew on to a ghost.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DockedToABiggerShip_TheStationIsStillDockedWith(bool route)
        {
            LoopFlight f = Play(Load(), route);
            double[] alone = Launches(f);
            DockToAShip(Station);
            f = Play(f, route);
            Assert.Equal(alone, Launches(f));
            AuditResult audit = RuleAudit.Run(f, 4);
            Assert.All(audit.Of(LoopEventKind.Dock), d => Assert.True(d.MissMeters < 100.0, audit.Table()));
            Assert.Contains(log, l => l.Contains("rule=Part") && l.Contains("livePid=999") && l.Contains("dockedRootPart="));
            if (route)
                Assert.False(RouteStationOrbitGate.TryGetHold(f.Route, out string detail, out _, out _), detail);
        }

        // catches: a route that flies to a station a ship has carried off, or that calls it gone.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CarriedOffByTheShip_ARouteHolds(bool landed)
        {
            LoopFlight f = Load();
            OrbitSegment higher = world.StationOrbit(Station);
            higher.semiMajorAxis *= 1.5;
            uint root = DockToAShip(Station, higher);
            if (landed)
            {
                world.RemoveStation(Ship);
                world.AddBase(Ship, ShipGuid, "Big Ship", "Kerbin", 0.0, 10.0, 70.0);
                world.GiveParts(Ship, ShipRoot, root);
            }
            f = Play(f, true);
            Assert.True(RouteStationOrbitGate.TryGetHold(f.Route, out string detail, out _, out _));
            Assert.EndsWith(landed ? ":NotAnOrbit" : ":Moved", detail, StringComparison.OrdinalIgnoreCase);
        }

        // catches: the station lost after it undocks again (it comes back under a new id), or looked for on the ship it left.
        [Fact]
        public void UndockedAgain_TheStationItselfIsFound()
        {
            LoopFlight f = Play(Load(), true);
            double[] alone = Launches(f);
            OrbitSegment there = world.StationOrbit(Station);
            uint root = DockToAShip(Station);
            world.GiveParts(Ship, ShipRoot, ShipRoot + 1);
            world.AddStation(77u, LaterGuid, "Depot", there);
            world.GiveParts(77u, root);
            Assert.True(VesselNameStore.TryLinkUndockReturn(root, LaterGuid, "test"));
            f = Play(f, true);
            Assert.Equal(alone, Launches(f));
            Assert.Contains(log, l => l.Contains("rule=Link") && l.Contains("livePid=77"));
            Assert.DoesNotContain(log, l => l.Contains("rule=Part"));
        }

        // catches: one of two stops lost when its two stations are docked to each other, or both taken for the one that kept its id.
        [Theory]
        [InlineData(First, Second)]
        [InlineData(Second, First)]
        public void TwoStopsDockedToEachOther_EachIsJudgedOnItsOwnOrbit(uint absorbed, uint stays)
        {
            LoopFlight f = Load(TwoStations, ToTwoStations);
            world.DockInto(absorbed, stays);
            f = Play(f, true);
            var source = (IStationGeometrySource)world.Bodies;
            // The second one has another id than in the recording since its undock: its dock is found over that link.
            uint recorded = absorbed == Second ? SecondAsRecorded : absorbed;
            string guid = f.Route.Stops.Select(s => s.Endpoint).Single(e => e.VesselPersistentId == recorded).LaunchGuid
                ?? FirstGuid; // recorded before docks noted the station's launch
            StationLiveOrbit read = source.ReadStationOrbit(recorded, guid);
            Assert.Equal((LiveStationMatch.Part, stays), (read.Match, read.VesselPid));
            // The two fly side by side, so the docked pair is in place for both stops.
            Assert.False(RouteStationOrbitGate.TryGetHold(f.Route, out string detail, out _, out _), detail);
            AuditResult audit = RuleAudit.Run(f, 2);
            Assert.Equal(4, audit.Of(LoopEventKind.Dock).Count());
            Assert.All(audit.Of(LoopEventKind.Dock), d => Assert.True(d.MissMeters < 1.0, audit.Table()));
        }

        // catches: a reading that names the ship's own launch, which every later check reads as another launch of the station's craft.
        [Fact]
        public void TheReadingOfADockedStation_CarriesTheStationsLaunch()
        {
            var ship = new StationLiveOrbit { Found = true, LaunchGuid = ShipGuid };
            ship.NoteFoundBy(LiveStationMatch.Part, LaterGuid);
            Assert.Equal(LaterGuid, ship.LaunchGuid);
            var linked = new StationLiveOrbit { Found = true, LaunchGuid = ShipGuid };
            linked.NoteFoundBy(LiveStationMatch.Link, LaterGuid);
            Assert.Equal(ShipGuid, linked.LaunchGuid);
        }

        // catches: the docking ship drawn at the bigger ship's root, and a port read from that root.
        [Fact]
        public void TheShipIsDrawnAtTheStationsPart_NotAtTheShipsRoot()
        {
            // A ship turned a quarter about y; the station hangs 10 m along its x, turned half round about y.
            var quarter = new Quaternion(0f, Mathf.Sqrt(0.5f), 0f, Mathf.Sqrt(0.5f));
            var half = new Quaternion(0f, 1f, 0f, 0f);
            var at = new Vector3(10f, 0f, 0f);
            var position = new Vector3d(1000.0, 0.0, 0.0);
            Quaternion rotation = quarter;
            LiveStationVessels.MoveToPart(at, half, ref position, ref rotation);
            Near(new Vector3(1000f, 0f, -10f), new Vector3((float)position.x, (float)position.y, (float)position.z));
            Near(TrajectoryMath.PureRotateVector(quarter, TrajectoryMath.PureRotateVector(half, Vector3.right)), TrajectoryMath.PureRotateVector(rotation, Vector3.right));
            // The port 2 m along the station's own z, as the whole ship's root has it.
            var port = new Vector3(10f, 0f, -2f);
            Quaternion portTurn = half;
            LiveStationVessels.OnPart(at, half, ref port, ref portTurn);
            Near(new Vector3(0f, 0f, 2f), port);
            Near(Vector3.right, TrajectoryMath.PureRotateVector(portTurn, Vector3.right));
        }

        private static void Near(Vector3 want, Vector3 got) => Assert.True((want - got).sqrMagnitude < 1e-4f, got.x + " " + got.y + " " + got.z);
    }
}
