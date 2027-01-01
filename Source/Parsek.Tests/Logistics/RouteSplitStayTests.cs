using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// A docked stay that another event splits (an EVA, a boarding, another ship's undock): the
    /// recording at the undock is a later leg than the one that carries the dock's connection
    /// window (todo ROUTE-SPLIT-STAY-WINDOW-NEVER-CLOSED). The trees are built with the same pure
    /// builders and the same capture calls <c>CreateMergeBranch</c> and <c>CreateSplitBranch</c>
    /// make, on VESSEL snapshots.
    /// </summary>
    [Collection("Sequential")]
    public class RouteSplitStayTests : IDisposable
    {
        internal const uint Ship = 100u, DepotA = 201u, DepotB = 202u;
        internal const uint ShipPid = 5000u, KerbalPid = 5001u;

        private readonly List<string> log = new List<string>();

        public RouteSplitStayTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = l => log.Add(l);
        }

        public void Dispose()
        {
            ParsekScenario.SetInstanceForTesting(null);
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // A part's flightID, told apart from its persistentId so that no test reads one for the other.
        private const uint FlightIdOffset = 50000u;

        internal static ConfigNode Vessel(params (uint pid, double ore)[] parts)
        {
            var vessel = new ConfigNode("VESSEL");
            foreach ((uint pid, double ore) in parts)
            {
                ConfigNode part = vessel.AddNode("PART");
                part.AddValue("name", "tank");
                part.AddValue("persistentId", pid.ToString(CultureInfo.InvariantCulture));
                part.AddValue("uid", (pid + FlightIdOffset).ToString(CultureInfo.InvariantCulture));
                ConfigNode res = part.AddNode("RESOURCE");
                res.AddValue("name", "Ore");
                res.AddValue("amount", ore.ToString("R", CultureInfo.InvariantCulture));
                res.AddValue("maxAmount", "1000");
            }
            return vessel;
        }

        /// <summary>One flown mission, leg by leg, the way the flight scene records it.</summary>
        internal sealed class Flown
        {
            public readonly RecordingTree Tree = new RecordingTree { Id = "tree-split-stay" };
            public Recording Leg;

            public Flown()
            {
                Leg = new Recording
                {
                    RecordingId = "root", TreeId = Tree.Id, VesselName = "Tanker",
                    VesselPersistentId = ShipPid, StartBodyName = "Kerbin",
                    LaunchSiteName = "LaunchPad", ExplicitStartUT = 0.0,
                };
                Tree.AddOrReplaceRecording(Leg);
                Tree.RootRecordingId = "root";
                Tree.ActiveRecordingId = "root";
            }

            private void End(Recording rec, BranchPoint bp)
            {
                rec.ExplicitEndUT = bp.UT;
                rec.ChildBranchPointId = bp.Id;
            }

            public RouteConnectionWindow Dock(double ut, uint[] ship, uint[] station, ConfigNode merged)
            {
                uint target = station[0] + 9000u;
                var (bp, child) = ParsekFlight.BuildMergeBranchData(
                    new List<string> { Leg.RecordingId }, Tree.Id, ut, BranchPointType.Dock, ShipPid,
                    "Tanker", target, RouteConnectionKind.DockingPort);
                End(Leg, bp);
                RouteConnectionWindow window = RouteProofCapture.BuildDockRouteConnectionWindow(
                    ut, target, RouteConnectionKind.DockingPort, merged, ship, station,
                    new RouteEndpoint
                    {
                        VesselPersistentId = target, BodyName = "Kerbin",
                        Latitude = 1.0, Longitude = station[0], Altitude = 3.0, IsSurface = true,
                    }, 1);
                window.EndpointRootPartUId = station[0] + FlightIdOffset;
                child.RouteConnectionWindows = new List<RouteConnectionWindow> { window };
                child.GhostVisualSnapshot = merged;
                Add(bp, child);
                Leg = child;
                return window;
            }

            private void Add(BranchPoint bp, params Recording[] children)
            {
                Tree.BranchPoints.Add(bp);
                foreach (Recording child in children)
                {
                    child.ExplicitEndUT = bp.UT + 10.0; // until its next event
                    Tree.AddOrReplaceRecording(child);
                }
            }

            // KSP hands focus to the kerbal, so the ship goes on as the background child.
            public Recording Eva(double ut, ConfigNode shipNow)
            {
                var (bp, kerbal, ship) = ParsekFlight.BuildSplitBranchData(
                    Leg.RecordingId, Tree.Id, ut, BranchPointType.EVA, KerbalPid, "Bill Kerman",
                    ShipPid, "Tanker", "Bill Kerman", KerbalPid);
                End(Leg, bp);
                ship.GhostVisualSnapshot = shipNow;
                Add(bp, kerbal, ship);
                Leg = ship;
                return kerbal;
            }

            public void Board(double ut, Recording kerbal, ConfigNode shipNow)
            {
                var (bp, child) = ParsekFlight.BuildMergeBranchData(
                    new List<string> { kerbal.RecordingId, Leg.RecordingId }, Tree.Id, ut,
                    BranchPointType.Board, ShipPid, "Tanker");
                End(kerbal, bp);
                End(Leg, bp);
                child.GhostVisualSnapshot = shipNow;
                Add(bp, child);
                Leg = child;
            }

            /// <summary>
            /// The player leaves the docked pair (Space Center, quit, another ship), which saves the
            /// flight, and comes back later: the visit records in a new leg behind a switch branch
            /// point, on a copy of the saved flight.
            /// </summary>
            public void LeaveAndComeBack(double leaveUT, double backUT, ConfigNode now)
            {
                Leg.ExplicitEndUT = leaveUT;
                foreach (string id in Tree.Recordings.Keys)
                    Committed.Add(id);
                Recording before = Leg;
                string segment = "visit-" + backUT.ToString("R", CultureInfo.InvariantCulture);
                var made = SwitchSegmentBuilder.CreateSwitchContinuationSegment(
                    Tree, before.RecordingId, ShipPid, "Tanker", backUT,
                    SwitchSegmentEntryReason.TrackingStationFly, Guid.NewGuid(), Guid.NewGuid(),
                    segment, "bp-" + segment, ut => new TrajectoryPoint { ut = ut, bodyName = "Kerbin" });
                Assert.True(made.Created, made.FailureReason);
                Leg = Tree.Recordings[segment];
                Leg.GhostVisualSnapshot = now;
                before.FilesDirty = false;
            }

            /// <summary>The leg flown on is the ship's half; returns the other half.</summary>
            public Recording Undock(double ut, ConfigNode ship, ConfigNode other)
            {
                Closed = RouteSplitStay.TryCompleteWindowAtUndock(
                    Tree, Leg, ut, id => Committed.Contains(id), ship, other);
                var (bp, active, background) = ParsekFlight.BuildSplitBranchData(
                    Leg.RecordingId, Tree.Id, ut, BranchPointType.Undock, ShipPid, "Tanker", 7777u, "Depot");
                End(Leg, bp);
                active.GhostVisualSnapshot = ship;
                background.GhostVisualSnapshot = other;
                Add(bp, active, background);
                Leg = active;
                Tree.ActiveRecordingId = active.RecordingId;
                return background;
            }

            /// <summary>
            /// The undock of the pair while the player flies someone else (a kerbal beside it): the
            /// background recorder's own branch, through the units its split runs. The vessel that
            /// keeps the recording goes on as the continuation. Returns the station's half.
            /// </summary>
            public Recording UndockUnflown(double ut, ConfigNode ship, ConfigNode other, bool shipKeepsVessel)
            {
                Closed = RouteSplitStay.TryCompleteWindowAtUndock(
                    Tree, Leg, ut, id => Committed.Contains(id), shipKeepsVessel ? ship : other,
                    shipKeepsVessel ? other : ship);
                uint newPid = shipKeepsVessel ? 7777u : 7778u;
                var (bp, children) = BackgroundRecorder.BuildBackgroundSplitBranchData(
                    Leg.RecordingId, Tree.Id, ut, BackgroundRecorder.BackgroundUndockBranchType(DepotA, false),
                    ShipPid, new List<(uint, string, bool)> { (newPid, "Undocked", true) }, 0, "UNDOCK");
                End(Leg, bp);
                Recording goesOn = BackgroundRecorder.TryBuildAndAttachParentContinuation(
                    Tree, bp, Leg, ShipPid, ut, true, "goes-on", null, null);
                Recording left = Assert.Single(children);
                Add(bp, goesOn, left);
                Leg = shipKeepsVessel ? goesOn : left;
                Recording station = shipKeepsVessel ? left : goesOn;
                Leg.GhostVisualSnapshot = ship;
                station.GhostVisualSnapshot = other;
                Tree.ActiveRecordingId = Leg.RecordingId;
                return station;
            }

            /// <summary>A piece that drops off; the ship goes on as the other child. Returns the piece.</summary>
            public Recording Drop(double ut, uint pid, string name)
            {
                var (bp, ship, piece) = ParsekFlight.BuildSplitBranchData(
                    Leg.RecordingId, Tree.Id, ut, BranchPointType.JointBreak, ShipPid, "Tanker", pid, name);
                End(Leg, bp);
                Add(bp, ship, piece);
                Leg = ship;
                Tree.ActiveRecordingId = ship.RecordingId;
                return piece;
            }

            /// <summary>A Re-Fly of <paramref name="replaced"/> from its own separation, merged: the
            /// new recording is the piece flown last.</summary>
            public Recording ReFly(Recording replaced, string id, double endUT)
            {
                var fork = new Recording
                {
                    RecordingId = id, TreeId = Tree.Id, ParentBranchPointId = replaced.ParentBranchPointId,
                    ExplicitStartUT = replaced.StartUT, ExplicitEndUT = endUT,
                };
                Tree.AddOrReplaceRecording(fork);
                Tree.BranchPoints.Find(b => b.Id == replaced.ParentBranchPointId).ChildRecordingIds.Add(id);
                Replace(replaced.RecordingId, id);
                Tree.ActiveRecordingId = id;
                return fork;
            }

            /// <summary>The row a merged Re-Fly writes: <paramref name="oldId"/> no longer counts.</summary>
            public void Replace(string oldId, string newId)
            {
                ParsekScenario.SetInstanceForTesting(new ParsekScenario
                {
                    RecordingSupersedes = new List<RecordingSupersedeRelation>
                    {
                        new RecordingSupersedeRelation { OldRecordingId = oldId, NewRecordingId = newId },
                    },
                });
            }

            /// <summary>The recording whose window the last undock completed.</summary>
            public Recording Closed;

            public readonly HashSet<string> Committed = new HashSet<string>();

            /// <summary>A save between two events and the load after it (F5 / F9).</summary>
            public void SaveAndLoadLeg(string recordingId)
            {
                var node = new ConfigNode("RECORDING");
                RecordingTree.SaveRecordingInto(node, Tree.Recordings[recordingId]);
                var loaded = new Recording();
                RecordingTree.LoadRecordingFrom(node, loaded);
                loaded.GhostVisualSnapshot = Tree.Recordings[recordingId].GhostVisualSnapshot;
                Tree.Recordings[recordingId] = loaded;
            }
        }

        // catches: a ship that takes a module off a station and lets it go elsewhere read as a
        // delivery to the station, which got nothing. The station's root part tells them apart; an
        // unread one (0) leaves the window open too.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ModuleTakenOffTheStation_IsNoDeliveryToTheStation(bool rootRead)
        {
            const uint module = 401u;
            var f = new Flown();
            RouteConnectionWindow a = f.Dock(100.0, new[] { Ship }, new[] { DepotA, module },
                Vessel((Ship, 500), (DepotA, 700), (module, 0)));
            if (!rootRead)
                a.EndpointRootPartUId = 0u;
            f.Undock(150.0, Vessel((Ship, 500), (module, 0)), Vessel((DepotA, 700)));
            f.Undock(90000.0, Vessel((Ship, 100)), Vessel((module, 400)));

            Assert.Null(f.Closed);
            Assert.False(a.IsComplete);
            Assert.Equal(RouteAnalysisStatus.MissingRouteProof, RouteAnalysisEngine.AnalyzeTree(f.Tree).Status);
            Assert.Contains(log, l => l.Contains("root part is in neither half"));
        }

        // The todo entry's flight: dock at depot A, a kerbal goes out and back in, load 500 Ore,
        // undock, dock at depot B, deliver them, undock.
        [Fact]
        public void EvaDuringTheStay_BothStopsAreOnTheRoute()
        {
            var f = new Flown();
            RouteConnectionWindow a = f.Dock(100.0, new[] { Ship }, new[] { DepotA }, Vessel((Ship, 0), (DepotA, 500)));
            Recording kerbal = f.Eva(120.0, Vessel((Ship, 0), (DepotA, 500)));
            f.Board(140.0, kerbal, Vessel((Ship, 0), (DepotA, 500)));
            f.Undock(200.0, Vessel((Ship, 500)), Vessel((DepotA, 0)));

            Assert.True(a.IsComplete, "the undock at 200 left the window of depot A open");
            Assert.Equal(200.0, a.UndockUT);

            f.Dock(300.0, new[] { Ship }, new[] { DepotB }, Vessel((Ship, 500), (DepotB, 0)));
            f.Undock(400.0, Vessel((Ship, 0)), Vessel((DepotB, 500)));

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.True(r.IsEligible, "analysis " + r.Status + " " + r.RejectDetail);
            Assert.Equal(new[] { DepotA + 9000u, DepotB + 9000u },
                r.Stops.Select(s => s.EndpointAtDock.VesselPersistentId));
        }

        // catches: the todo ROUTE-BACKGROUND-UNDOCK-NOT-READ. The kerbal outside clicks Undock on the
        // tanker, boards it and flies on: the undock is written by the recorder of ships nobody
        // flies, and every reader of the stay has to see it.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void UndockOfAShipNobodyFlies_BothStopsAreOnTheRoute(bool shipKeepsVessel)
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 0), (DepotA, 500));
            RouteConnectionWindow a = f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            string docked = f.Leg.RecordingId;
            Recording kerbal = f.Eva(120.0, pair);
            string alone = f.Leg.RecordingId;
            Recording station = f.UndockUnflown(200.0, Vessel((Ship, 500)), Vessel((DepotA, 0)), shipKeepsVessel);
            Assert.Equal(200.0, a.UndockUT);
            Assert.Equal(500.0, Moved(a, ship: true));
            f.Board(220.0, kerbal, Vessel((Ship, 500)));
            f.Tree.ActiveRecordingId = f.Leg.RecordingId;
            DeliverAtB(f);

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.True(r.IsEligible, "analysis " + r.Status + " " + r.RejectDetail);
            Assert.Equal(new[] { DepotA + 9000u, DepotB + 9000u },
                r.Stops.Select(x => x.EndpointAtDock.VesselPersistentId));

            RouteIntermediateStopRender render = RouteBackingMission.ComputeIntermediateStopRender(f.Tree,
                new List<RouteStop> { new RouteStop { RecordedDockUT = 100.0 }, new RouteStop { RecordedDockUT = 300.0 } },
                "r-unflown");
            Assert.Equal(new[] { docked, alone }.OrderBy(x => x),
                render.HiddenPartPidsByRecordingId.Keys.OrderBy(x => x));
            Assert.Equal(new[] { station.RecordingId }, render.StationLegRecordingIds);
        }

        // Dock at A with C, a third ship of the tank part Third, already docked there (or not).
        private const uint Third = 301u, Payload = 101u;

        private static double Moved(RouteConnectionWindow w, bool ship)
        {
            Dictionary<string, ResourceAmount> at = ship ? w.DockTransportResources : w.DockEndpointResources;
            Dictionary<string, ResourceAmount> after = ship ? w.UndockTransportResources : w.UndockEndpointResources;
            return after["Ore"].amount - at["Ore"].amount;
        }

        private static void DeliverAtB(Flown f)
        {
            f.Dock(300.0, new[] { Ship }, new[] { DepotB }, Vessel((Ship, 500), (DepotB, 0)));
            f.Undock(400.0, Vessel((Ship, 0)), Vessel((DepotB, 500)));
        }

        // catches: a kerbal who stays outside past the undock, two trips outside.
        [Theory]
        [InlineData(1, true)]
        [InlineData(1, false)]
        [InlineData(2, true)]
        public void AnyNumberOfTripsOutside_TheWindowIsClosedOnce(int trips, bool lastBoards)
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 0), (DepotA, 500));
            RouteConnectionWindow a = f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            Recording carrier = f.Leg;
            for (int i = 0; i < trips; i++)
            {
                Recording kerbal = f.Eva(110.0 + 20.0 * i, pair);
                if (lastBoards || i < trips - 1)
                    f.Board(120.0 + 20.0 * i, kerbal, pair);
            }
            carrier.FilesDirty = false;

            f.Undock(200.0, Vessel((Ship, 500)), Vessel((DepotA, 0)));

            Assert.Same(carrier, f.Closed);
            Assert.True(carrier.FilesDirty);
            Assert.Equal(200.0, a.UndockUT);
            Assert.Equal(500.0, Moved(a, ship: true));
            Assert.Equal(-500.0, Moved(a, ship: false));
            Assert.Contains(log, l => l.Contains("Route window of a split stay completed:") && l.Contains("ut=200"));

            // The ship's next undock (a probe it carried) finds no open window.
            f.Undock(250.0, Vessel((Ship, 500)), Vessel((999u, 0)));
            Assert.Null(f.Closed);
            Assert.Equal(200.0, a.UndockUT);
        }

        // catches: a plain stay read any other way than before.
        [Fact]
        public void WholeStay_ClosesOnItsOwnRecording()
        {
            var f = new Flown();
            RouteConnectionWindow a = f.Dock(100.0, new[] { Ship }, new[] { DepotA }, Vessel((Ship, 0), (DepotA, 500)));
            Recording carrier = f.Leg;
            f.Committed.Add(carrier.RecordingId); // a flight resumed on a committed docked pair
            f.Undock(200.0, Vessel((Ship, 500)), Vessel((DepotA, 0)));
            Assert.Same(carrier, f.Closed);
            Assert.True(a.IsComplete);
        }

        // catches: a payload dropped from the docked pair, or the third ship's own undock, closing
        // the dock of the ship that stays.
        [Fact]
        public void UndockThatDoesNotPartThePair_LeavesTheWindowOpen()
        {
            var f = new Flown();
            RouteConnectionWindow a = f.Dock(100.0, new[] { Ship, Payload }, new[] { DepotA, Third },
                Vessel((Ship, 0), (Payload, 10), (DepotA, 500), (Third, 70)));
            Recording kerbal = f.Eva(110.0, Vessel((Ship, 0), (Payload, 10), (DepotA, 500), (Third, 70)));
            f.Board(120.0, kerbal, Vessel((Ship, 0), (Payload, 10), (DepotA, 500), (Third, 70)));

            f.Undock(130.0, Vessel((Ship, 0), (Payload, 10), (DepotA, 480)), Vessel((Third, 90)));
            Assert.Null(f.Closed);
            f.Undock(140.0, Vessel((Ship, 0), (DepotA, 480)), Vessel((Payload, 10)));
            Assert.Null(f.Closed);

            Assert.False(a.IsComplete);
            Assert.Null(a.UndockTransportResources);
            Assert.Contains(log, l => l.Contains("undock does not part its two sides") && l.Contains("ut=130"));

            // The ship took 480, the third ship left with 20 of the station's Ore and the payload
            // with its own 10: the ship gained 480 and the station's side lost the same.
            f.Undock(200.0, Vessel((Ship, 480)), Vessel((DepotA, 0)));
            Assert.Equal(200.0, a.UndockUT);
            Assert.Equal(480.0, Moved(a, ship: true));
            Assert.Equal(-480.0, Moved(a, ship: false));
            Assert.Contains(log, l => l.Contains("partsLeftDuringStay=2 departures=2"));
            Assert.DoesNotContain(log, l => l.Contains("part-set drift"));
        }

        // The other order: the tanker leaves first, the third ship after it.
        [Fact]
        public void ShipThatWasThereLeavesAfterTheTanker_TheWindowKeepsTheTankersUndock()
        {
            var f = new Flown();
            RouteConnectionWindow a = f.Dock(100.0, new[] { Ship }, new[] { DepotA, Third },
                Vessel((Ship, 0), (DepotA, 500), (Third, 70)));
            Recording station = f.Undock(200.0, Vessel((Ship, 500)), Vessel((DepotA, 0), (Third, 70)));
            Assert.NotNull(f.Closed);
            f.Leg = station; // the player flies the station's half
            f.Undock(250.0, Vessel((DepotA, 0)), Vessel((Third, 70)));
            Assert.Null(f.Closed);
            Assert.Equal(200.0, a.UndockUT);
        }

        // catches: cargo aboard a ship that left unrecorded read as taken by the tanker. A part that
        // could hold nothing is no reason to give the stay up.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void PartGoneWithoutARecording_StaysOpenOnlyWhenItCouldHoldCargo(bool couldHoldCargo)
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 0), (DepotA, 500), (Third, 70));
            if (!couldHoldCargo)
                pair.GetNodes("PART")[2].RemoveNodes("RESOURCE");
            RouteConnectionWindow a = f.Dock(100.0, new[] { Ship }, new[] { DepotA, Third }, pair);
            f.Board(120.0, f.Eva(110.0, pair), pair);
            f.Undock(200.0, Vessel((Ship, 500)), Vessel((DepotA, 0)));

            Assert.Equal(!couldHoldCargo, a.IsComplete);
            if (couldHoldCargo)
                Assert.Contains(log, l => l.Contains("a part that could hold cargo left unrecorded") && l.Contains("part=301"));
        }

        private static string RowText(Recording rec)
        {
            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(node, rec);
            return node.ToString();
        }

        // catches: ROUTE-DOCK-SAVED-WHILE-DOCKED. The tanker docks, the player looks at the Space
        // Center (the flight is saved), comes back, moves the fuel and undocks: the flight is a
        // route, alone and with a later dock, and the saved row is as it was.
        [Theory]
        [InlineData(1, true)]
        [InlineData(2, true)]
        [InlineData(1, false)]
        [InlineData(2, false)]
        public void SavedWhileDockedAndUndockedLater_IsARoute(int visits, bool flown)
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 500), (DepotA, 0));
            RouteConnectionWindow a = f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            Recording carrier = f.Leg;
            for (int i = 0; i < visits; i++)
                f.LeaveAndComeBack(120.0 + 1000.0 * i, 1000.0 + 1000.0 * i, pair);
            Recording last = f.Leg;
            string saved = RowText(carrier);
            if (flown)
                f.Undock(5000.0, Vessel((Ship, 100)), Vessel((DepotA, 400)));
            else
                f.UndockUnflown(5000.0, Vessel((Ship, 100)), Vessel((DepotA, 400)), shipKeepsVessel: false);

            Assert.Same(last, f.Closed);
            Assert.True(last.FilesDirty);
            Assert.Equal(saved, RowText(carrier));
            Assert.False(carrier.FilesDirty);
            Assert.False(a.IsComplete);
            RouteConnectionWindow copy = Assert.Single(last.RouteConnectionWindows);
            Assert.Equal(a.WindowId, copy.WindowId);
            Assert.Equal(100.0, copy.DockUT);
            Assert.Equal(5000.0, copy.UndockUT);
            Assert.Equal(-400.0, Moved(copy, ship: true));
            Assert.Equal(400.0, Moved(copy, ship: false));
            Assert.Contains(log, l => l.Contains("Route window of a split stay completed:")
                && l.Contains("carrier=" + carrier.RecordingId) && l.Contains("writtenOn=" + last.RecordingId));

            f.SaveAndLoadLeg(last.RecordingId);
            f.SaveAndLoadLeg(carrier.RecordingId);
            RouteAnalysisResult one = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.True(one.IsEligible, "analysis " + one.Status + " " + one.RejectDetail);
            Assert.Equal(carrier.RecordingId, one.SourceRecording.RecordingId);
            Assert.Equal(400.0, Assert.Single(one.Stops).ResourceDeliveryManifest["Ore"]);

            f.Dock(6000.0, new[] { Ship }, new[] { DepotB }, Vessel((Ship, 100), (DepotB, 0)));
            f.Undock(6100.0, Vessel((Ship, 0)), Vessel((DepotB, 100)));
            RouteAnalysisResult two = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.True(two.IsEligible, "analysis " + two.Status + " " + two.RejectDetail);
            Assert.Equal(new[] { DepotA + 9000u, DepotB + 9000u },
                two.Stops.Select(x => x.EndpointAtDock.VesselPersistentId));

            // The ship's next undock (a probe it carried) closes nothing a second time.
            f.Undock(6200.0, Vessel((Ship, 0)), Vessel((999u, 0)));
            Assert.Null(f.Closed);
        }

        // catches: the walk back from a leg after the undock reading the saved row's open window as a
        // dock that still stands: a second close, or an origin bound from it.
        [Fact]
        public void SavedWhileDocked_ALaterUndockDoesNotCloseTheDockAgain()
        {
            const uint module = 401u;
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 500), (DepotA, 0), (module, 0));
            f.Dock(100.0, new[] { Ship }, new[] { DepotA, module }, pair);
            f.LeaveAndComeBack(120.0, 1000.0, pair);
            f.Undock(1100.0, Vessel((Ship, 100)), Vessel((DepotA, 400), (module, 0)));
            Assert.NotNull(f.Closed);
            f.Undock(1200.0, Vessel((Ship, 100)), Vessel((DepotA, 400)));
            Assert.Null(f.Closed);
            Assert.Null(RouteSplitStay.WindowsOfStay(f.Tree, f.Leg, 1200.0, out _));
        }

        // Mirrors of the story that stay open: nothing is written and a later dock is refused.
        [Theory]
        [InlineData("still-docked")]
        [InlineData("part-gone")]
        [InlineData("other-ship-leaves")]
        [InlineData("second-dock")]
        [InlineData("new-part-ids")]
        public void SavedWhileDocked_WhatCannotBeToldStaysOpen(string what)
        {
            var f = new Flown();
            uint[] far = what == "part-gone" || what == "other-ship-leaves" ? new[] { DepotA, Third } : new[] { DepotA };
            ConfigNode pair = far.Length == 2
                ? Vessel((Ship, 500), (DepotA, 0), (Third, 70)) : Vessel((Ship, 500), (DepotA, 0));
            RouteConnectionWindow a = f.Dock(100.0, new[] { Ship }, far, pair);
            f.LeaveAndComeBack(120.0, 1000.0, pair);
            switch (what)
            {
                case "part-gone": // undocked by nobody's recording while the player was away
                    f.Undock(1100.0, Vessel((Ship, 100)), Vessel((DepotA, 400)));
                    break;
                case "other-ship-leaves":
                    f.Undock(1100.0, Vessel((Ship, 500), (DepotA, 0)), Vessel((Third, 70)));
                    break;
                case "second-dock":
                    f.Dock(1050.0, new[] { Third }, new[] { Ship, DepotA }, Vessel((Ship, 500), (DepotA, 0), (Third, 0)));
                    f.Undock(1100.0, Vessel((Ship, 100)), Vessel((DepotA, 400), (Third, 0)));
                    break;
                case "new-part-ids": // a ship Parsek put back has other part ids than its dock recorded
                    f.Undock(1100.0, Vessel((901u, 100)), Vessel((902u, 400)));
                    break;
            }

            Assert.Null(f.Closed);
            Assert.False(a.IsComplete);
            Assert.DoesNotContain(f.Tree.Recordings.Values, r => r.RouteConnectionWindows != null
                && r.RouteConnectionWindows.Any(w => w.WindowId == a.WindowId && w.IsComplete));
            Assert.False(RouteAnalysisEngine.AnalyzeTree(f.Tree).IsEligible);
        }

        // catches: the undock of a replaced leg closing the dock of the flight that replaced it, and
        // the pair counted twice when both attempts undocked.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SavedWhileDocked_OnlyTheUndockOnTheFlightsOwnPathCounts(bool againUndocks)
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 500), (DepotA, 0), (Third, 70));
            f.Dock(100.0, new[] { Ship }, new[] { DepotA, Third }, pair);
            Recording carrier = f.Leg;
            f.LeaveAndComeBack(120.0, 1000.0, pair);
            f.Undock(1100.0, Vessel((Ship, 500), (DepotA, 0)), Vessel((Third, 70)));
            Recording stay = f.Leg;
            f.Undock(1200.0, Vessel((Ship, 100)), Vessel((DepotA, 400)));
            Assert.Same(stay, f.Closed);

            var again = new Recording
            {
                RecordingId = "again", TreeId = f.Tree.Id, ParentBranchPointId = stay.ParentBranchPointId,
                ExplicitStartUT = 1100.0, ExplicitEndUT = 1300.0, GhostVisualSnapshot = Vessel((Ship, 500), (DepotA, 0)),
            };
            f.Tree.AddOrReplaceRecording(again);
            f.Replace(stay.RecordingId, "again");
            f.Leg = again;
            f.Tree.ActiveRecordingId = "again";
            if (againUndocks)
                f.Undock(1300.0, Vessel((Ship, 300)), Vessel((DepotA, 200)));

            HashSet<string> path = RouteAnalysisEngine.CollectSourcePathRecordingIds(f.Tree);
            RouteConnectionWindow read = Assert.Single(
                RouteWindowPairs.WindowsOf(f.Tree.Recordings, carrier, path));
            Assert.Equal(againUndocks, RouteSplitStay.IsClosedOnPath(f.Tree, path, carrier, read));
            if (againUndocks)
            {
                Assert.Equal(1300.0, read.UndockUT);
                RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree);
                Assert.True(r.IsEligible, "analysis " + r.Status);
                Assert.Equal(200.0, Assert.Single(r.Stops).ResourceDeliveryManifest["Ore"]);
            }
        }

        // catches: ROUTE-DOCK-RESUMED-IN-PLACE. A return within seconds records on into the docked
        // recording itself; the commit keeps the saved row and appends the rest as its next piece,
        // which takes the closed window. The saved row's own copy stays open for good.
        [Fact]
        public void ResumedInPlace_TheOpenCopyOnTheSavedRowIsRead()
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 0), (DepotA, 500));
            RouteConnectionWindow open = f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            Recording row = f.Leg;
            f.Undock(200.0, Vessel((Ship, 500)), Vessel((DepotA, 0)));
            RouteConnectionWindow closed = open;
            var piece = new Recording
            {
                RecordingId = "piece", TreeId = f.Tree.Id, ExplicitStartUT = 150.0, ExplicitEndUT = 200.0,
                ChainId = "c", ChainIndex = 1, ChildBranchPointId = row.ChildBranchPointId,
                RouteConnectionWindows = new List<RouteConnectionWindow> { closed },
            };
            row.ChainId = "c";
            row.ChainIndex = 0;
            row.ExplicitEndUT = 150.0;
            row.ChildBranchPointId = null;
            RouteConnectionWindow stillOpen = closed.DeepClone();
            stillOpen.UndockUT = double.NaN;
            stillOpen.UndockTransportResources = stillOpen.UndockEndpointResources = null;
            row.RouteConnectionWindows = new List<RouteConnectionWindow> { stillOpen };
            f.Tree.BranchPoints.Single(b => b.Type == BranchPointType.Undock).ParentRecordingIds =
                new List<string> { "piece" };
            f.Tree.AddOrReplaceRecording(piece);
            DeliverAtB(f);

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.True(r.IsEligible, "analysis " + r.Status + " " + r.RejectDetail);
            Assert.Equal(new[] { DepotA + 9000u, DepotB + 9000u },
                r.Stops.Select(x => x.EndpointAtDock.VesselPersistentId));
        }

        // catches: the station drawn twice at a middle stop saved while docked, and its stay left
        // out of the docked stays or read as one without an end.
        [Fact]
        public void SavedWhileDocked_AtAMiddleStop_IsDrawnAndTimedLikeAnySplitStay()
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 0), (DepotA, 500));
            f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            string docked = f.Leg.RecordingId;
            f.LeaveAndComeBack(120.0, 180.0, pair);
            string visit = f.Leg.RecordingId;
            Recording station = f.Undock(200.0, Vessel((Ship, 500)), Vessel((DepotA, 0)));
            DeliverAtB(f);

            RouteIntermediateStopRender render = RouteBackingMission.ComputeIntermediateStopRender(f.Tree,
                new List<RouteStop> { new RouteStop { RecordedDockUT = 100.0 }, new RouteStop { RecordedDockUT = 300.0 } },
                "r-saved");
            Assert.Equal(new[] { docked, visit }.OrderBy(x => x),
                render.HiddenPartPidsByRecordingId.Keys.OrderBy(x => x));
            Assert.Equal(new[] { station.RecordingId }, render.StationLegRecordingIds);

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            RouteDockedStay stay = Assert.Single(RouteBuilder.ReadDockedStays(
                r, f.Tree, 0.0, 300.0, b => 3.5316e12, b => 21549.425, b => 600000.0));
            Assert.Equal(100.0, stay.StaySeconds);
            Assert.True(stay.Split);
        }

        // catches: the completed copy lost when the visit's recording is cut, or kept by the half a
        // Re-Fly keeps although the undock went away with the other.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void SavedWhileDocked_TheVisitCutInTwo_TheCopyGoesWithTheUndock(bool secondHalfReplaced)
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 500), (DepotA, 0));
            f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            f.LeaveAndComeBack(120.0, 1000.0, pair);
            Recording first = f.Leg;
            f.Undock(1100.0, Vessel((Ship, 100)), Vessel((DepotA, 400)));
            var second = new Recording { RecordingId = "second", TreeId = f.Tree.Id, ExplicitStartUT = 1050.0, ExplicitEndUT = 1100.0 };
            first.MoveEndOfFlightFieldsTo(second, 1050.0, out _, out _);
            first.ExplicitEndUT = 1050.0;
            first.ChainId = second.ChainId = "c";
            first.ChainIndex = 0;
            second.ChainIndex = 1;
            second.ChildBranchPointId = first.ChildBranchPointId;
            first.ChildBranchPointId = null;
            f.Tree.BranchPoints.Single(b => b.Type == BranchPointType.Undock).ParentRecordingIds =
                new List<string> { "second" };
            f.Tree.AddOrReplaceRecording(second);
            Assert.Single(second.RouteConnectionWindows);
            Assert.Null(first.RouteConnectionWindows);
            if (secondHalfReplaced)
                f.Tree.ActiveRecordingId = first.RecordingId;

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            if (secondHalfReplaced)
            {
                HashSet<string> kept = new HashSet<string> { "root" };
                foreach (Recording leg in RouteSplitStay.CollectLegsBack(f.Tree, first, out _))
                    kept.Add(leg.RecordingId);
                Recording carrier = f.Tree.Recordings.Values.Single(
                    x => x.RouteConnectionWindows != null && x.RouteConnectionWindows.Any(w => !w.IsComplete));
                Assert.False(Assert.Single(RouteWindowPairs.WindowsOf(f.Tree.Recordings, carrier, kept)).IsComplete);
                return;
            }
            Assert.True(r.IsEligible, "analysis " + r.Status);
            Assert.Single(r.Stops);
        }

        // catches: an open window lost, or no longer found, over a save and a load in the stay.
        [Fact]
        public void SaveAndLoadDuringTheStay_TheWindowIsStillClosed()
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 0), (DepotA, 500));
            f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            string carrier = f.Leg.RecordingId;
            f.Board(140.0, f.Eva(120.0, pair), pair);
            foreach (string id in f.Tree.Recordings.Keys.ToList())
                f.SaveAndLoadLeg(id);
            f.Leg = f.Tree.Recordings[f.Leg.RecordingId];
            f.Undock(200.0, Vessel((Ship, 500)), Vessel((DepotA, 0)));

            Assert.Equal(carrier, f.Closed?.RecordingId);
            f.SaveAndLoadLeg(carrier);
            RouteConnectionWindow a = Assert.Single(f.Tree.Recordings[carrier].RouteConnectionWindows);
            Assert.Equal(200.0, a.UndockUT);
            Assert.Equal(500.0, Moved(a, ship: true));
            DeliverAtB(f);
            Assert.True(RouteAnalysisEngine.AnalyzeTree(f.Tree).IsEligible);
        }

        // catches: a ship docked during the stay counted as if it had always been there. Its dock
        // is newer, so neither its undock nor the tanker's closes the tanker's window.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ShipThatDocksDuringTheStay_TheOlderWindowStaysOpenAndIsRefused(bool visitorLeavesFirst)
        {
            var f = new Flown();
            RouteConnectionWindow a = f.Dock(100.0, new[] { Ship }, new[] { DepotA }, Vessel((Ship, 0), (DepotA, 500)));
            RouteConnectionWindow c = f.Dock(120.0, new[] { Third }, new[] { Ship, DepotA },
                Vessel((Ship, 0), (DepotA, 500), (Third, 0)));
            if (visitorLeavesFirst)
            {
                f.Undock(150.0, Vessel((Ship, 0), (DepotA, 500)), Vessel((Third, 0)));
                Assert.Equal(150.0, c.UndockUT);
            }
            f.Undock(200.0, Vessel((Ship, 500)),
                visitorLeavesFirst ? Vessel((DepotA, 0)) : Vessel((DepotA, 0), (Third, 0)));

            Assert.Null(f.Closed);
            Assert.False(a.IsComplete);
            DeliverAtB(f);
            Assert.False(RouteAnalysisEngine.AnalyzeTree(f.Tree).IsEligible);
        }

        // catches: a delivery after a kerbal's trip outside read by the start-docked origin bind as a
        // dock nobody saw (the leg at the undock opens already docked), or by a later leg's.
        [Fact]
        public void WindowsOfStay_AreTheDocksOwnUntilItsUndock()
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 0), (DepotA, 500));
            RouteConnectionWindow a = f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            Assert.Same(f.Leg.RouteConnectionWindows, RouteSplitStay.WindowsOfStay(f.Tree, f.Leg, 200.0, out _));
            f.Board(140.0, f.Eva(120.0, pair), pair);
            Recording last = f.Leg;
            Assert.Same(a, Assert.Single(RouteSplitStay.WindowsOfStay(f.Tree, last, 200.0, out _)));
            f.Undock(200.0, Vessel((Ship, 500)), Vessel((DepotA, 0)));
            Assert.Same(a, Assert.Single(RouteSplitStay.WindowsOfStay(f.Tree, last, 200.0, out _)));
            Assert.Null(RouteSplitStay.WindowsOfStay(f.Tree, f.Leg, 250.0, out _));
        }

        // catches: an origin loaded before the stay was split (another session, a kerbal's trip
        // outside) read as a delivery, because the leg at the undock saw nothing come aboard; and,
        // the other way round, a delivery or a load given back before the undock taken for a load.
        // A stay that gave more than it took is a delivery although its last leg took some back.
        // The window is closed by the undock itself, or stays open when its recording is committed.
        [Theory]
        [InlineData(0, 500, 500, true)]
        [InlineData(0, 200, 200, true)]
        [InlineData(500, 100, 100, false)]
        [InlineData(500, 500, 0, false)]
        [InlineData(0, 500, 0, false)]
        [InlineData(300, 300, 300, false)]
        [InlineData(500, 100, 200, false)]
        [InlineData(500, 0, 500, false)]
        [InlineData(0, 200, 500, true)]
        [InlineData(300, 200, 500, true)]
        public void OriginOfASplitStay_IsReadOverTheWholeStay(
            double atDock, double atSplit, double atUndock, bool isOrigin)
        {
            foreach (bool committed in new[] { false, true })
            {
                log.Clear();
                var f = new Flown();
                RouteConnectionWindow a = f.Dock(100.0, new[] { Ship }, new[] { DepotA },
                    Vessel((Ship, atDock), (DepotA, 600.0 - atDock)));
                string carrier = f.Leg.RecordingId;
                ConfigNode split = Vessel((Ship, atSplit), (DepotA, 600.0 - atSplit));
                f.Board(140.0, f.Eva(120.0, split), split);
                Recording last = f.Leg;
                last.VesselSnapshot = split;
                last.RouteOriginProof = new RouteOriginProof
                {
                    StartDockedOriginBindState = StartDockedOriginBindState.PairPendingBinding,
                    StartDockedPair = new StartDockedSeamPair
                    {
                        HalfA = Half(Ship, split, "Tanker"),
                        HalfB = Half(DepotA, split, "Depot"),
                    },
                };
                if (committed)
                    f.Committed.Add(carrier);
                ConfigNode ship = Vessel((Ship, atUndock));
                ConfigNode depot = Vessel((DepotA, 600.0 - atUndock));
                f.Undock(200.0, ship, depot);
                Assert.Equal(!committed, a.IsComplete);

                bool bound = RouteSplitStay.TryBindStartDockedOrigin(
                    f.Tree, last, 200.0, ShipPid, null, ship, 7777u, null, depot, "Flight");

                Assert.Equal(isOrigin, bound);
                Assert.Equal(isOrigin, RouteAnalysisEngine.HasDockedOriginProof(last));
                Assert.Contains(log, l => l.Contains(isOrigin
                        ? "RouteOriginProof bound at undock:" : "RouteOriginProof bind skipped:")
                    && l.Contains(isOrigin ? (atUndock > atSplit ? "pickup=Gain " : "pickup=GainFromPredecessorWindow")
                        : "reason=SkipDeliveryWindow")
                    && l.Contains("transportSignal=WitnessedDockWindow dockWitnessed=0")
                    && l.Contains("predecessor=" + carrier + " predecessorPickup="
                        + (isOrigin ? "GainFromPredecessorWindow" : "NoRise")));
                if (isOrigin)
                    Assert.Equal(DepotA + FlightIdOffset, last.RouteOriginProof.StartDockedOriginRootPartUId);
            }
        }

        private static StartDockedSeamHalf Half(uint pid, ConfigNode pair, string name)
        {
            var pids = new List<uint> { pid };
            return new StartDockedSeamHalf
            {
                RootPartUId = pid + FlightIdOffset, VesselName = name, PartPersistentIds = pids,
                StartResources = VesselSnapshotOps.ExtractResourceManifest(pair, pids),
                StartInventory = new List<InventoryPayloadItem>(),
            };
        }

        // catches: the way back taken through the kerbal, or through one of two ships.
        [Fact]
        public void CollectLegsBack_FollowsTheShipAndStopsAtTheDock()
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 0), (DepotA, 500));
            f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            string docked = f.Leg.RecordingId;
            Recording kerbal = f.Eva(120.0, pair);
            string alone = f.Leg.RecordingId;
            f.Board(140.0, kerbal, pair);

            List<Recording> legs = RouteSplitStay.CollectLegsBack(f.Tree, f.Leg, out string end);

            Assert.Equal(new[] { f.Leg.RecordingId, alone, docked }, legs.Select(l => l.RecordingId));
            Assert.Equal("dock", end);
            kerbal.EvaCrewName = null;
            Assert.Single(RouteSplitStay.CollectLegsBack(f.Tree, f.Leg, out end));
            Assert.Equal("parent-unknown", end);
        }

        // catches: the first leg cut in two by the optimizer: the window goes to the later piece
        // with its undock past that piece's end, and the piece before it stays part of the stay.
        [Fact]
        public void FirstLegCutInTwo_TheStayIsStillReadWhole()
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 0), (DepotA, 500));
            RouteConnectionWindow a = f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            Recording first = f.Leg;
            f.Board(140.0, f.Eva(120.0, pair), pair);
            f.Undock(200.0, Vessel((Ship, 500)), Vessel((DepotA, 0)));
            DeliverAtB(f);

            var second = new Recording { RecordingId = "second", TreeId = f.Tree.Id, ExplicitStartUT = 110.0, ExplicitEndUT = 120.0 };
            first.MoveEndOfFlightFieldsTo(second, 110.0, out _, out _);
            first.ExplicitEndUT = 110.0;
            first.ChainId = second.ChainId = "c";
            first.ChainIndex = 0;
            second.ChainIndex = 1;
            second.ChildBranchPointId = first.ChildBranchPointId;
            first.ChildBranchPointId = null;
            BranchPoint eva = f.Tree.BranchPoints.Single(b => b.Type == BranchPointType.EVA);
            eva.ParentRecordingIds = new List<string> { "second" };
            f.Tree.AddOrReplaceRecording(second);

            Assert.Same(a, Assert.Single(second.RouteConnectionWindows));
            Assert.True((first.RouteConnectionWindows?.Count ?? 0) == 0);
            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.True(r.IsEligible, "analysis " + r.Status);
            Assert.Equal(2, r.Stops.Count);
            List<Recording> legs = RouteSplitStay.FindSplitStayLegs(
                f.Tree, new List<Recording> { first, second }, 100.0, out BranchPoint undock);
            Assert.Equal(4, legs.Count);
            Assert.Same(first, legs[0]);
            Assert.Equal(200.0, undock.UT);
        }

        // catches: the undock of a replaced attempt closing the stay of the flight that replaced it
        // (a Re-Fly from another ship's undock in the middle of the stay).
        [Fact]
        public void UndockOfAReplacedLeg_ReadsAsOpen()
        {
            var f = new Flown();
            ConfigNode trio = Vessel((Ship, 0), (DepotA, 500), (Third, 70));
            RouteConnectionWindow a = f.Dock(100.0, new[] { Ship }, new[] { DepotA, Third }, trio);
            Recording carrier = f.Leg;
            f.Undock(150.0, Vessel((Ship, 0), (DepotA, 500)), Vessel((Third, 70)));
            Recording stay = f.Leg;
            f.Undock(200.0, Vessel((Ship, 500)), Vessel((DepotA, 0)));
            Assert.Same(carrier, f.Closed);

            // The new attempt starts at the same undock and leaves at 260 with nothing.
            var again = new Recording
            {
                RecordingId = "again", TreeId = f.Tree.Id, ParentBranchPointId = stay.ParentBranchPointId,
                ExplicitStartUT = 150.0, ExplicitEndUT = 260.0,
            };
            f.Tree.AddOrReplaceRecording(again);
            f.Replace(stay.RecordingId, "again");
            f.Committed.Add(carrier.RecordingId);
            f.Leg = again;
            f.Undock(260.0, Vessel((Ship, 0)), Vessel((DepotA, 500)));
            Assert.Null(f.Closed);
            f.Dock(300.0, new[] { Ship }, new[] { DepotB }, Vessel((Ship, 0), (DepotB, 0)));

            HashSet<string> path = RouteAnalysisEngine.CollectSourcePathRecordingIds(f.Tree);
            path.Add(f.Leg.RecordingId);
            Assert.False(RouteSplitStay.IsClosedOnPath(f.Tree, path, carrier, a));
            path.Add(stay.RecordingId);
            Assert.True(RouteSplitStay.IsClosedOnPath(f.Tree, path, carrier, a));

            f.Undock(400.0, Vessel((Ship, 0)), Vessel((DepotB, 0)));
            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.False(r.IsEligible);
        }

        // catches: the station's parts drawn on the ghost, and the station's ghost left behind, from
        // the first event of the stay on.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MiddleStop_HidesTheStationOnEveryLegOfTheStay(bool thirdShipLeaves)
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 0), (DepotA, 500), (Third, 70));
            f.Dock(100.0, new[] { Ship }, new[] { DepotA, Third }, pair);
            var legs = new List<string> { f.Leg.RecordingId };
            Recording leaving = null;
            Recording kerbal = f.Eva(110.0, pair);
            legs.Add(f.Leg.RecordingId);
            f.Board(120.0, kerbal, pair);
            legs.Add(f.Leg.RecordingId);
            if (thirdShipLeaves)
            {
                leaving = f.Undock(150.0, Vessel((Ship, 0), (DepotA, 500)), Vessel((Third, 70)));
                legs.Add(f.Leg.RecordingId);
            }
            Recording station = f.Undock(200.0, Vessel((Ship, 500)),
                thirdShipLeaves ? Vessel((DepotA, 0)) : Vessel((DepotA, 0), (Third, 70)));
            string hop = f.Leg.RecordingId;
            DeliverAtB(f);

            RouteIntermediateStopRender render = RouteBackingMission.ComputeIntermediateStopRender(f.Tree,
                new List<RouteStop> { new RouteStop { RecordedDockUT = 100.0 }, new RouteStop { RecordedDockUT = 300.0 } },
                "r-split");

            Assert.Equal(legs.OrderBy(x => x), render.HiddenPartPidsByRecordingId.Keys.OrderBy(x => x));
            foreach (string leg in legs)
                Assert.Equal(new HashSet<uint> { DepotA, Third }, render.HiddenPartPidsByRecordingId[leg]);
            Assert.Contains(station.RecordingId, render.StationLegRecordingIds);
            Assert.DoesNotContain(hop, render.StationLegRecordingIds);
            Assert.DoesNotContain(kerbal.RecordingId, render.StationLegRecordingIds);
            Assert.Equal(thirdShipLeaves ? 2 : 1, render.StationLegRecordingIds.Count);
            if (thirdShipLeaves)
                Assert.Contains(leaving.RecordingId, render.StationLegRecordingIds);
        }

        // catches: a split stay on the ground cut to the 10 s pause: the kerbal's time outside, or
        // the other ship's departure, would jump. A loop plays it as recorded too.
        [Fact]
        public void LandedStay_IsPlayedAsRecorded()
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 0), (DepotA, 500));
            f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            f.Board(198.0, f.Eva(197.0, pair), pair); // so near the undock that the places reach it
            f.Undock(200.0, Vessel((Ship, 500)), Vessel((DepotA, 0)));
            DeliverAtB(f);
            foreach (Recording rec in f.Tree.Recordings.Values)
                rec.TrackSections.Add(new TrackSection
                {
                    environment = SegmentEnvironment.SurfaceStationary, referenceFrame = ReferenceFrame.Absolute,
                    startUT = rec.StartUT, endUT = rec.EndUT,
                    frames = new List<TrajectoryPoint>
                    {
                        new TrajectoryPoint { ut = rec.StartUT, bodyName = "Kerbin", rotation = UnityEngine.Quaternion.identity },
                        new TrajectoryPoint { ut = rec.EndUT, bodyName = "Kerbin", rotation = UnityEngine.Quaternion.identity },
                    },
                });

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            RouteDockedStay stay = Assert.Single(RouteBuilder.ReadDockedStays(
                r, f.Tree, 0.0, 300.0, b => 3.5316e12, b => 21549.425, b => 600000.0));

            Assert.True(stay.Split);
            Assert.Equal(100.0, stay.StaySeconds);
            RouteStayCutPlan plan = RouteStayCuts.Plan(new[] { stay }, 0.0, 300.0);
            Assert.Empty(plan.Cuts);
            Assert.Equal(RouteStayCuts.KeptSplit, Assert.Single(plan.Kept).Reason);
        }
    }
}
