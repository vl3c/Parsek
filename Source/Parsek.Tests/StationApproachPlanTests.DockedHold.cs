using System;
using System.Collections.Generic;
using System.Globalization;
using Xunit;
using D = Parsek.Tests.StationMeetingDiagnosticTests;

namespace Parsek.Tests
{
    // The docked hold: how long the docking ship stands on the live station and which recording it is
    // afterwards (StationDockedHoldBuilder), and the engine holding it there (GhostPlaybackEngine.StationDockedHold.cs).
    // The replay over whole flights is LoopRules/DockedHoldTests.cs.
    public partial class StationApproachPlanTests
    {
        // ------------------------------------------------------------------
        // The builder: over which recordings the ship is held
        // ------------------------------------------------------------------

        private const uint ShipPart = 11u, ShipPart2 = 12u, StationPart = 21u, StationPart2 = 22u, TugPart = 31u;

        /// <summary>Recordings by hand: a ship [100,200] docks to the station at 200, then what the test adds.</summary>
        private sealed class DockedFlight
        {
            internal readonly RecordingTree Tree = new RecordingTree { Id = "t", RootRecordingId = "ship" };
            internal readonly List<Recording> Committed = new List<Recording>();
            internal readonly Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> Windows
                = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            internal readonly List<int> Hidden = new List<int>();

            internal DockedFlight()
            {
                Add("ship", 100.0, 200.0, ShipPart, ShipPart2);
                Add("docked", 200.0, 300.0, ShipPart, ShipPart2, StationPart, StationPart2);
                Join("dock", BranchPointType.Dock, 200.0, "ship", "docked");
            }

            internal Recording Add(string id, double start, double end, params uint[] parts)
            {
                bool station = Array.IndexOf(parts, StationPart) >= 0;
                Recording rec = D.Leg(id, station ? D.StationPid : 100u + (uint)Committed.Count, start, end,
                    station ? D.StationGuid : null);
                rec.ChainId = null;
                if (parts.Length > 0)
                {
                    rec.GhostVisualSnapshot = new ConfigNode("VESSEL");
                    foreach (uint pid in parts)
                        rec.GhostVisualSnapshot.AddNode("PART").AddValue("persistentId", pid.ToString(CultureInfo.InvariantCulture));
                }
                Tree.Recordings[id] = rec;
                Windows[Committed.Count] = new GhostPlaybackLogic.LoopUnit.MemberWindow(start, end);
                if (station)
                    Hidden.Add(Committed.Count);
                Committed.Add(rec);
                return rec;
            }

            internal void Join(string id, BranchPointType type, double ut, string parent, params string[] children)
            {
                Tree.BranchPoints.Add(new BranchPoint
                {
                    Id = id, Type = type, UT = ut, ParentRecordingIds = new List<string> { parent },
                    ChildRecordingIds = new List<string>(children),
                });
                Tree.Recordings[parent].ChildBranchPointId = id;
                foreach (string child in children)
                    Tree.Recordings[child].ParentBranchPointId = id;
            }

            internal void Chain(string id, params string[] pieces)
            {
                for (int i = 0; i < pieces.Length; i++)
                {
                    Tree.Recordings[pieces[i]].ChainId = id;
                    Tree.Recordings[pieces[i]].ChainIndex = i;
                }
            }

            internal int Index(string id) => Committed.FindIndex(r => r.RecordingId == id);

            internal LoopStationApproachPlan Hold(bool timingOnly = false)
            {
                var plan = new LoopStationApproachPlan
                {
                    Mode = timingOnly ? StationApproachMode.TimingOnly : StationApproachMode.LiveApproach,
                    StationPid = D.StationPid, StationGuid = D.StationGuid, CarrierIndex = 0, DockUT = 200.0,
                    DockBranchPointId = "dock", HiddenAfterDockMembers = Hidden.ToArray(),
                    ReanchoredFrames = timingOnly ? null
                        : new List<TrajectoryPoint> { Offset(190.0, 50.0, 0.0), Offset(200.0, 2.0, 0.0) },
                };
                StationDockedHoldBuilder.SetHold(plan, Tree, Windows, Committed);
                return plan;
            }

            internal void AssertHold(double end, string next)
            {
                LoopStationApproachPlan plan = Hold();
                Assert.Equal(end, plan.DockedHoldEndUT);
                Assert.Equal(next == null ? -1 : Index(next), plan.DockedHoldNextIndex);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)] // recordings with no parts in their snapshots: the event and the identities decide
        public void Hold_RunsToTheUndock_AndNamesTheShipThatLeaves(bool parts)
        {
            var f = new DockedFlight();
            f.Add("station", 300.0, 500.0, StationPart, StationPart2);
            f.Add("leaves", 300.02, 500.0, ShipPart, ShipPart2);
            f.Join("undock", BranchPointType.Undock, 300.0, "docked", "station", "leaves");
            if (!parts)
                foreach (Recording rec in f.Committed)
                    rec.GhostVisualSnapshot = null;
            // The ship's first own sample is a tick after the undock, and the engine draws nothing before it.
            f.AssertHold(300.02, "leaves");
        }

        // catches: the optimizer's cuts of the docked stretch, a kerbal going out or another ship docking to the pair and leaving
        // it, each ending the hold early.
        [Fact]
        public void Hold_RunsOverEveryPieceTheShipIsDockedIn()
        {
            var f = new DockedFlight();
            f.Add("docked2", 300.0, 400.0, ShipPart, ShipPart2, StationPart, StationPart2);
            f.Chain("c", "docked", "docked2");
            f.Add("tug", 100.0, 400.0, TugPart);
            f.Add("three", 400.0, 500.0, ShipPart, ShipPart2, StationPart, StationPart2, TugPart);
            f.Join("dock2", BranchPointType.Dock, 400.0, "docked2", "three");
            f.Add("tug2", 500.0, 900.0, TugPart);
            f.Add("two", 500.0, 600.0, ShipPart, ShipPart2, StationPart, StationPart2);
            f.Join("undock", BranchPointType.Undock, 500.0, "three", "tug2", "two");
            f.Add("kerbal", 600.0, 900.0, 77u);
            f.Add("two2", 600.0, 700.0, ShipPart, ShipPart2, StationPart, StationPart2);
            f.Join("eva", BranchPointType.EVA, 600.0, "two", "two2", "kerbal");
            f.Add("station", 700.0, 900.0, StationPart, StationPart2);
            f.Add("leaves", 700.0, 900.0, ShipPart, ShipPart2);
            f.Join("undock2", BranchPointType.Undock, 700.0, "two2", "leaves", "station");
            f.AssertHold(700.0, "leaves");
        }

        [Fact]
        public void Hold_ThatNeverUndocks_RunsToTheLastDockedPiecesEnd()
        {
            var f = new DockedFlight();
            f.AssertHold(300.0, null);
            f.Add("docked2", 300.0, 400.0, ShipPart, ShipPart2, StationPart, StationPart2);
            f.Chain("c", "docked", "docked2");
            f.AssertHold(400.0, null);
            // The run is cut inside the docked stretch: what comes after the cut is no part of it.
            f.Windows[1] = new GhostPlaybackLogic.LoopUnit.MemberWindow(200.0, 260.0);
            f.AssertHold(260.0, null);
        }

        [Fact]
        public void Hold_NeedsARecordedPlaceAndAHiddenPiece()
        {
            var f = new DockedFlight();
            Assert.True(double.IsNaN(f.Hold(timingOnly: true).DockedHoldEndUT));
            // A docked piece the approach leaves drawn shows the ship itself.
            f.Hidden.Clear();
            Assert.True(double.IsNaN(f.Hold().DockedHoldEndUT));
        }

        // Two docks at one station: each ship recording is held over its own stay only.
        [Fact]
        public void Hold_TwoDocksAtOneStation_EachOverItsOwnStay()
        {
            RecordingTree tree = Logistics.RouteIntermediateStopRenderTests.BuildTwoDocksAtBThenCTree("t-two-holds");
            var committed = new List<Recording>(tree.Recordings.Values);
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            for (int i = 0; i < committed.Count; i++)
                windows[i] = new GhostPlaybackLogic.LoopUnit.MemberWindow(committed[i].StartUT, committed[i].EndUT);
            void AssertStay(string carrier, string dock, double dockUT, double undockUT, string next)
            {
                var plan = new LoopStationApproachPlan
                {
                    Mode = StationApproachMode.LiveApproach, StationPid = 2, CarrierIndex = committed.FindIndex(r => r.RecordingId == carrier),
                    DockUT = dockUT, DockBranchPointId = dock,
                    ReanchoredFrames = new List<TrajectoryPoint> { Offset(dockUT - 10.0, 50.0, 0.0), Offset(dockUT, 2.0, 0.0) },
                };
                plan.HiddenAfterDockMembers = StationApproachPlanBuilder.CollectAfterDockMembers(
                    tree, dock, windows, committed, plan.CarrierIndex, stationPid: 2);
                StationDockedHoldBuilder.SetHold(plan, tree, windows, committed);
                Assert.Equal(undockUT, plan.DockedHoldEndUT);
                Assert.Equal(next, committed[plan.DockedHoldNextIndex].RecordingId);
            }
            AssertStay("launch", "bp-dock1", 200.0, 300.0, "tug");
            AssertStay("tug", "bp-dock2", 500.0, 600.0, "tug2");
        }

        [Fact]
        public void IsSameApproach_SeesTheHold()
        {
            LoopStationApproachPlan a = HoldPlan(), b = HoldPlan();
            Assert.True(a.IsSameApproach(b));
            b.DockedHoldEndUT = 1250.0;
            Assert.Equal("dockedHoldEnd 1260 -> 1250", a.FirstDifference(b));
            b = HoldPlan();
            b.DockedHoldNextIndex = 9; // an insert below it moves nothing
            Assert.True(a.IsSameApproach(b));
            b.DockedHoldNextIndex = -1;
            Assert.StartsWith("dockedHoldNext ", a.FirstDifference(b));
            Assert.Contains(" dockedHold=1200.00..1260.00 next=#2", a.Describe());
            Assert.Contains(" dockedHold=none", EnginePlan().Describe());
        }

        // ------------------------------------------------------------------
        // The engine
        // ------------------------------------------------------------------

        // #0 the docking ship [1000,1200], #1 the docked pair [1200,1260], #2 the ship again [1260,1300].
        private static LoopStationApproachPlan HoldPlan()
        {
            LoopStationApproachPlan plan = EnginePlan();
            plan.DockedHoldEndUT = 1260.0;
            plan.DockedHoldNextIndex = 2;
            return plan;
        }

        private static GhostPlaybackLogic.LoopUnitSet HoldUnit(LoopStationApproachPlan plan)
        {
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                { 0, new GhostPlaybackLogic.LoopUnit.MemberWindow(1000.0, 1200.0) },
                { 1, new GhostPlaybackLogic.LoopUnit.MemberWindow(1200.0, 1260.0) },
                { 2, new GhostPlaybackLogic.LoopUnit.MemberWindow(1260.0, 1300.0) },
            };
            var unit = new GhostPlaybackLogic.LoopUnit(
                0, new[] { 0, 1, 2 }, 1000.0, 1300.0, 1.0e5, 1000.0, 1.0e5, windows, BiasedSchedule(),
                null, null, stationApproach: plan);
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } },
                new Dictionary<int, int> { { 0, 0 }, { 1, 0 }, { 2, 0 } });
        }

        private static List<IPlaybackTrajectory> HoldTrajs() => new List<IPlaybackTrajectory>
        {
            ApproachCarrier(1200.0), Traj("docked", 1200.0, 1260.0), Traj("leaves", 1260.0, 1300.0),
        };

        private void DriveAll(GhostPlaybackEngine engine, List<IPlaybackTrajectory> trajs, double loopUT)
        {
            for (int i = 0; i < trajs.Count; i++)
                Drive(engine, i, trajs[i], trajs, loopUT);
        }

        private int Lines(string text) => ApproachLines().FindAll(l => l.Contains(text)).Count;

        private static double PlaybackUT(GhostPlaybackEngine engine, double loopUT)
        {
            Assert.True(engine.TryResolveUnitMemberPlaybackUT(0, DockWatch.UT(loopUT), 1000.0, 1200.0, out double ut));
            return ut;
        }

        // catches: a hold logged every frame, one that outlives its undock, and a second live-station read in a frame.
        [UnityEntryFact]
        public void Engine_DockedTime_IsHeldOnceAndLetGoAtTheUndock()
        {
            var positioner = new FakeStationPositioner();
            GhostPlaybackEngine engine = NewEngine(positioner, HoldUnit(HoldPlan()));
            List<IPlaybackTrajectory> trajs = HoldTrajs();
            DriveAll(engine, trajs, 1190.0);
            Assert.Equal(0, Lines("docked hold"));
            foreach (double ut in new[] { 1200.5, 1210.0, 1230.0, 1259.9 })
            {
                int before = positioner.LiveQueries;
                DriveAll(engine, trajs, ut);
                Assert.InRange(positioner.LiveQueries - before, 0, 1);
                Assert.Equal(1200.0, PlaybackUT(engine, ut)); // the watch and the far watch read the dock, not the clock
            }
            string all = string.Join("\n", ApproachLines());
            Assert.True(1 == Lines("docked hold start: member=#0 \"V-carrier\" cycle=0 from=1200.00 to=1260.00 loopUT=1200.50 station pid=3620499050 offset="), all);
            Assert.Equal(1, Lines("dock reached: member=#0"));
            Assert.NotEqual(0, Lines("after-dock hide: member=#1")); // the merged ghost stays hidden
            Assert.Equal(0, Lines("docked hold end"));

            // The next piece has no ghost yet (a build takes some frames): the ship waits for it, two seconds and no more.
            DriveAll(engine, trajs, 1260.5);
            DriveAll(engine, trajs, 1262.4);
            Assert.Equal(0, Lines("docked hold end"));
            DriveAll(engine, trajs, 1262.6);
            DriveAll(engine, trajs, 1280.0);
            Assert.Equal(1, Lines("docked hold end: member=#0"));
            Assert.Equal(1, Lines("docked hold start"));
            Assert.Equal(1280.0, PlaybackUT(engine, 1280.0));
            Assert.Equal(0, Lines("docked hold refused"));
        }

        [UnityEntryFact]
        public void Engine_TheNextCycle_IsHeldAgain()
        {
            GhostPlaybackEngine engine = NewEngine(new FakeStationPositioner(), HoldUnit(HoldPlan()));
            List<IPlaybackTrajectory> trajs = HoldTrajs();
            DriveAll(engine, trajs, 1190.0);
            DriveAll(engine, trajs, 1230.0);
            Assert.True(engine.StationApproachRuntimeForTesting["carrier"].HoldActive);
            // The launch after it, seen from inside its docked time at once (a warp or a scene that opens there).
            Assert.True(HoldUnit(HoldPlan()).TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            double next = unit.Launches.LaunchUT(1);
            for (int i = 0; i < trajs.Count; i++)
                DriveAt(engine, i, trajs[i], trajs, next + 220.0);
            Assert.Equal(1, Lines("docked hold end: member=#0 \"V-carrier\" cycle=0"));
            Assert.Equal(1, Lines("docked hold start: member=#0 \"V-carrier\" cycle=1"));
        }

        // catches: a ship guided along the station's orbit that docks, and is then drawn at its recorded place, up to
        // 10 km off, for as long as it is docked: no section of its recording is the station's.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Engine_AShipGuidedAlongTheOrbit_StandsOnThePortWhileDocked(bool guided)
        {
            var positioner = new FakeStationPositioner
            {
                LiveStationPosition = new Vector3d(9000.0, 0.0, 0.0), OrdinaryPosition = new Vector3d(-800.0, 0.0, 0.0),
            };
            LoopStationApproachPlan plan = ReanchoredEnginePlan();
            plan.DockedHoldEndUT = 1260.0;
            plan.DockedHoldNextIndex = 2;
            plan.IsTurnedRound = !guided;
            if (guided)
            {
                // As StationApproachGuide.TryApply leaves it.
                plan.FramesAlongOrbit = true;
                plan.BesideFrames = plan.ReanchoredFrames;
                plan.ReanchoredFrames = new List<TrajectoryPoint> { Offset(1000.0, 5000.0, 0.0), Offset(1200.0, 5000.0, 0.0) };
                plan.SectionIndex = plan.LastSectionIndex = -1;
            }
            MockTrajectory carrier = InTreeAnchoredCarrier();
            TrackSection own = carrier.TrackSections[0];
            own.referenceFrame = ReferenceFrame.Absolute;
            own.anchorRecordingId = null;
            own.anchorVesselId = 0u;
            carrier.TrackSections[0] = own;
            carrier.Points = own.frames;
            GhostPlaybackLogic.LoopUnitSet units = HoldUnit(plan);
            Assert.True(units.TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            GhostPlaybackEngine engine = NewEngine(positioner, units);

            DrawCarrier(engine, carrier, unit, 1199.9, out LoopStationApproachFrame last);
            Assert.Equal(guided, last.FramesAlongOrbit);
            Assert.Single(positioner.ReanchoredDraws);

            foreach (double docked in new[] { 1200.5, 1259.0 })
            {
                positioner.ReanchoredDraws.Clear();
                DrawCarrier(engine, carrier, unit, docked, out _);
                LoopStationApproachFrame held = Assert.Single(positioner.ReanchoredDraws);
                Assert.False(held.FramesAlongOrbit);
                Assert.Equal(1.0, held.Weight);
                Assert.True((positioner.DrawnPosition - positioner.LiveStationPosition - PortOffset).magnitude < 1e-6, positioner.DrawnPosition.ToString());
            }
        }

        // catches: the ship left standing in space when the station is destroyed or recovered while it is docked.
        [UnityEntryFact]
        public void Engine_StationGoneWhileDocked_EndsTheHold()
        {
            var positioner = new FakeStationPositioner();
            GhostPlaybackEngine engine = NewEngine(positioner, HoldUnit(HoldPlan()));
            List<IPlaybackTrajectory> trajs = HoldTrajs();
            DriveAll(engine, trajs, 1230.0);
            positioner.StationLive = false;
            DriveAll(engine, trajs, 1231.0);
            Assert.Equal(1, Lines("docked hold end"));
            Assert.Equal(1231.0, PlaybackUT(engine, 1231.0));
        }

        [UnityEntryFact]
        public void Engine_NoRecordedPlace_SaysWhyOncePerCycle()
        {
            LoopStationApproachPlan plan = TimingOnlyPlan();
            GhostPlaybackEngine engine = NewEngine(new FakeStationPositioner(), HoldUnit(plan));
            List<IPlaybackTrajectory> trajs = HoldTrajs();
            foreach (double ut in new[] { 1150.0, 1210.0, 1220.0, 1230.0 })
                DriveAll(engine, trajs, ut);
            Assert.Equal(1, Lines("docked hold refused: member=#0 \"V-carrier\" cycle=0 reason=no recorded place on the live station (timing only)"));
            Assert.Equal(0, Lines("docked hold start"));
        }

        // ------------------------------------------------------------------
        // The watch
        // ------------------------------------------------------------------

        // Member #2 of the watch unit is the ship after its undock (a new launch guid).
        private static LoopStationApproachPlan WatchHoldPlan(int next = 2)
        {
            LoopStationApproachPlan plan = EnginePlan();
            plan.DockedHoldEndUT = 1260.0;
            plan.DockedHoldNextIndex = next;
            return plan;
        }

        // catches: a watch on the docking ship ended at its dock, or one that does not go on with the ship's own next piece.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Watch_StaysOnTheDockedShip_AndGoesOnWithItAtTheUndock(bool branchResolver)
        {
            var w = new DockWatch(WatchHoldPlan(), stationLive: true, branchResolver: branchResolver);
            foreach (double ut in new[] { 1150.0, 1201.0, 1259.9 })
            {
                w.HandOff(ut);
                Assert.False(w.Retargeted);
                Assert.Equal(0, w.Watched);
            }
            Assert.False(w.HoldAsked);
            w.HandOff(1260.0);
            Assert.True(w.Retargeted);
            Assert.Equal(2, w.Watched);
            Assert.False(w.HoldAsked);
        }

        [Fact]
        public void Watch_OnAShipThatNeverUndocks_EndsWhereTheHoldEnds()
        {
            var w = new DockWatch(WatchHoldPlan(next: -1), stationLive: true, branchResolver: true);
            w.HandOff(1259.9);
            Assert.False(w.Retargeted);
            w.HandOff(1261.0);
            Assert.False(w.Retargeted);
            w.HideWatched(1261.0, 0L);
            Assert.True(w.HoldAsked);
            Assert.Contains(logLines, l => l.Contains("the watched line ended") && l.Contains("end=station-dock"));
        }
    }
}
