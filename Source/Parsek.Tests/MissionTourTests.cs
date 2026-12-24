using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>A tour read out of whole missions, recorded and forged, as the loop builder will read it
    /// (<see cref="MissionTour"/>).</summary>
    [Collection("Sequential")]
    public class MissionTourTests : IDisposable
    {
        private readonly LoopWorld world = LoopWorld.Stock();
        private Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows;

        public MissionTourTests() { LoopFlight.ResetProduct(); }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
            world.Dispose();
        }

        private MissionTour Read(LoopFlight f, out string reason, double floorUT = -1.0)
        {
            MissionStructure structure = MissionStructureBuilder.Build(f.Tree);
            MissionThroughLineView view = MissionThroughLineBuilder.Build(structure);
            windows = MissionMemberWindows.ComputeTrimmedMemberWindows(view, MissionCompositionBuilder.Build(structure), f.Committed,
                new HashSet<string>(), null, out _, out _, floorUT);
            double end = MissionMemberWindows.ComputeTimingSpanEndUT(windows, f.Committed, out _);
            return MissionTour.Read(view, f.Committed, windows, (ITourBodies)world.Bodies, windows.Values.Min(w => w.StartUT), end, out reason);
        }

        private LoopFlight Forged(string name)
        {
            ForgedFlights.Make(world, name).PutInStore();
            return LoopFlight.FromStore(world, name);
        }

        // Kerbin[ground Kerbin] Duna[moon Ike, ground Duna]
        private static string Shape(TourPlan plan) => string.Join(" ", plan.Pieces.Select(p => p.Planet + "["
            + string.Join(", ", p.Ties.Select(t => (t.Ground ? "ground " : "moon ") + t.Body).Distinct()) + "]"))
            + (plan.FreeEnd.Count > 0 ? " and on" : "");

        [Theory]
        [InlineData("duna-direct-recorded", "Kerbin[ground Kerbin] Duna[]")]
        [InlineData("duna-one-recorded", "Kerbin[ground Kerbin] Duna[moon Ike, ground Duna]")]
        [InlineData("moho2-landing-stock", "Kerbin[ground Kerbin] Moho[ground Moho]")]
        [InlineData("jool-tour-recorded", "Kerbin[ground Kerbin] Jool[moon Laythe, moon Vall, moon Tylo]")]
        [InlineData("kerbin-return-recorded", "Jool[] Kerbin[]")]
        [InlineData("minmus-ground-duna-recorded", "Kerbin[ground Minmus, moon Minmus] Duna[]")]
        [InlineData("eve-gilly-recorded", "Kerbin[ground Kerbin, moon Mun] Eve[moon Gilly]")]
        public void ARecordedMission_IsReadAsPiecesAndArcs(string fixture, string shape)
        {
            MissionTour tour = Read(LoopFlight.Fixture(world, fixture), out string reason);
            Assert.Null(reason);
            Assert.Equal(shape, Shape(tour.Plan));
        }

        [Theory]
        [InlineData("kerbin-past-eve-moho", "Kerbin[ground Kerbin] Eve[] Moho[]")]
        [InlineData("kerbin-past-eve-duna-airbrake-ike", "Kerbin[ground Kerbin] Eve[] Duna[moon Ike]")]
        [InlineData("kerbin-past-tylo-laythe", "Kerbin[ground Kerbin] Jool[moon Tylo, moon Laythe]")]
        [InlineData("kerbin-duna-and-back", "Kerbin[ground Kerbin] Duna[ground Duna] Kerbin[ground Kerbin]")]
        public void AFlightPastOtherBodies_IsReadAcrossItsRecordings_AndHasAFittingLaunch(string flight, string shape)
        {
            LoopFlight f = Forged(flight);
            MissionTour tour = Read(f, out string reason);
            Assert.Null(reason);
            Assert.Equal(shape, Shape(tour.Plan));
            Assert.Equal(f.Committed.Count, tour.Line.Count);
            var search = new TourSearch(tour.Plan, tour.Bodies);
            TourAim aim = search.Next(tour.Plan.EndUT, search.WaitSeconds(world.Bodies.OrbitPeriod("Kerbin")));
            Assert.True(TourSearch.Fits(aim), aim.CornerDeg + " degrees, " + aim.SpeedMisfit + " m/s");
        }

        [Theory]
        [InlineData("sun-orbit-duna", TourPlan.ReasonStartsRoundTheSun)]
        [InlineData("kerbin-mun-and-back", MissionTour.ReasonNoShip)]
        public void AFlightWithNoSuchShape_IsRefusedWithTheReason(string flight, string why)
        {
            Assert.Null(Read(Forged(flight), out string reason));
            Assert.Equal(why, reason);
        }

        // One piece, nothing to aim: the orbits round the Sun are kept as flown and turned with the launch.
        [Fact]
        public void AFlightThatEndsRoundTheSun_IsReadWithItsFreeEnd()
        {
            MissionTour tour = Read(Forged("kerbin-sun-orbit"), out string reason);
            Assert.Null(reason);
            Assert.Equal("Kerbin", Assert.Single(tour.Plan.Pieces).Planet);
            Assert.Empty(tour.Plan.Arcs);
            Assert.All(tour.Plan.FreeEnd, s => Assert.Equal("Sun", s.bodyName));
            Assert.NotEmpty(tour.Plan.FreeEnd);
            Assert.False(tour.Plan.IsDirect);
        }

        [Fact]
        public void WhatTheMissionLeavesOut_IsNotRead()
        {
            LoopFlight f = Forged("kerbin-duna-and-back");
            MissionTour whole = Read(f, out _);
            MissionTour rest = Read(f, out string reason, floorUT: whole.Plan.Pieces[1].EntryUT + 3600.0);
            Assert.Null(reason);
            Assert.Equal("Duna[ground Duna] Kerbin[ground Kerbin]", Shape(rest.Plan));
        }

        // A mission of two ships made of one flight: the first has its recordings up to a time, the other those after.
        private MissionTour ReadCutInTwo(LoopFlight f, Func<Recording, bool> isFirst, out string reason, Recording more = null)
        {
            Read(f, out _);
            var committed = new List<Recording>(f.Committed);
            var first = new MissionThroughLine { HeadLegId = "first", StartUT = f.Committed[0].StartUT };
            var second = new MissionThroughLine { HeadLegId = "second" };
            foreach (Recording r in f.Committed)
                (isFirst(r) ? first : second).MemberLegIds.Add(r.RecordingId);
            second.StartUT = f.Committed.Where(r => !isFirst(r)).Min(r => r.StartUT);
            first.OffshootHeadIds.Add("second");
            var view = new MissionThroughLineView();
            view.ByHeadId.Add("first", first);
            view.ByHeadId.Add("second", second);
            if (more != null)
            {
                committed.Add(more);
                windows[committed.Count - 1] = new GhostPlaybackLogic.LoopUnit.MemberWindow(more.StartUT, more.EndUT);
                first.MemberLegIds.Add(more.RecordingId);
            }
            return MissionTour.Read(view, committed, windows, (ITourBodies)world.Bodies, windows.Values.Min(w => w.StartUT),
                windows.Values.Max(w => w.EndUT), out reason);
        }

        [Fact]
        public void AShipThatFliesHomeFromTheOneItCameWith_IsOneFlightWithIt()
        {
            LoopFlight f = Forged("kerbin-duna-and-back");
            MissionTour whole = Read(f, out _);
            double landed = whole.Plan.Pieces[1].EntryUT + 1.0;
            Assert.Contains(f.Committed, r => r.StartUT < landed);
            // It stays at Duna when the other has left.
            var stays = new Recording { RecordingId = "stays" };
            OrbitSegment round = whole.Plan.Recorded.First(s => s.bodyName == "Duna");
            round.startUT = whole.Plan.Pieces[1].ExitUT;
            round.endUT = round.startUT + 1e5;
            stays.OrbitSegments.Add(round);
            MissionTour tour = ReadCutInTwo(f, r => r.StartUT < landed, out string reason, stays);
            Assert.Null(reason);
            Assert.Equal(whole.Line, tour.Line);
            Assert.Equal(Shape(whole.Plan), Shape(tour.Plan));
        }

        // The recording of a carrier goes on when a ship leaves it by a decoupler, here to the end of the mission.
        [Theory]
        [InlineData("Duna", null)]
        [InlineData("Sun", MissionTour.ReasonTwoShips)]
        public void AShipThatGoesOnAfterTheOtherLeft_IsNotPartOfTheWayHome(string where, string why)
        {
            MissionTour whole = Read(Forged("kerbin-duna-and-back"), out _);
            var orbits = whole.Plan.Recorded.ToList();
            OrbitSegment park = orbits.Last(s => s.bodyName == "Duna");
            double split = 0.5 * (park.startUT + park.endUT), end = orbits.Last().endUT;
            var carrier = new Recording { RecordingId = "carrier", VesselName = "Carrier", TreeId = "t" };
            var home = new Recording { RecordingId = "home", VesselName = "Home", TreeId = "t", ParentAnchorRecordingId = "carrier" };
            foreach (OrbitSegment s in orbits)
            {
                OrbitSegment before = s, after = s;
                before.endUT = Math.Min(s.endUT, split);
                after.startUT = Math.Max(s.startUT, split);
                if (before.endUT > before.startUT)
                    carrier.OrbitSegments.Add(before);
                if (after.endUT > after.startUT)
                    home.OrbitSegments.Add(after);
            }
            OrbitSegment stays = where == "Duna" ? park : orbits.Last(s => s.bodyName == "Sun");
            stays.startUT = split;
            stays.endUT = end;
            carrier.OrbitSegments.Add(stays);
            var tree = new RecordingTree { Id = "t", TreeName = "t", RootRecordingId = "carrier" };
            tree.Recordings["carrier"] = carrier;
            tree.Recordings["home"] = home;
            var left = new BranchPoint { Id = "left", UT = split, Type = BranchPointType.JointBreak };
            left.ParentRecordingIds.Add("carrier");
            left.ChildRecordingIds.Add("home");
            tree.BranchPoints.Add(left);
            home.ParentBranchPointId = "left";
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            MissionThroughLineView view = MissionThroughLineBuilder.Build(structure);
            var committed = new List<Recording> { carrier, home };
            windows = MissionMemberWindows.ComputeTrimmedMemberWindows(view, MissionCompositionBuilder.Build(structure), committed,
                new HashSet<string>(), null, out _, out _, -1.0);

            MissionTour tour = MissionTour.Read(view, committed, windows, (ITourBodies)world.Bodies, orbits[0].startUT, end, out string reason);

            Assert.Equal(why, reason);
            if (why != null)
                return;
            Assert.Equal(new[] { "Kerbin", "Duna", "Kerbin" }, tour.Plan.Pieces.Select(p => p.Planet));
            Assert.Equal(split, tour.LineUntilUT(0));
            Assert.Equal(double.PositiveInfinity, tour.LineUntilUT(1));
            Assert.Equal(double.NegativeInfinity, tour.LineUntilUT(2));
        }

        [Fact]
        public void TwoShipsRoundTheSunAtOnce_AreRefused()
        {
            LoopFlight f = Forged("kerbin-duna-and-back");
            MissionTour whole = Read(f, out _);
            var along = new Recording { RecordingId = "along" };
            along.OrbitSegments.Add(whole.Plan.Recorded.Last(s => s.bodyName == "Sun"));
            Assert.Null(ReadCutInTwo(f, r => r.StartUT < whole.Plan.Pieces[1].EntryUT + 1.0, out string reason, along));
            Assert.Equal(MissionTour.ReasonTwoShips, reason);
        }

        [Fact]
        public void TheBodies_AreAskedForOnce()
        {
            var counted = new Counted { From = (ITourBodies)world.Bodies };
            var memo = new TourBodyMemo(counted);
            Assert.Same(memo.Find("Duna"), memo.Find("Duna"));
            Assert.Null(memo.Find("Nowhere"));
            Assert.Null(memo.Find("Nowhere"));
            Assert.Null(memo.Find(null));
            Assert.Equal(2, counted.Asked);
        }

        private sealed class Counted : ITourBodies
        {
            internal ITourBodies From;
            internal int Asked;
            public string HomeName => From.HomeName;
            public TourBody Find(string name) { Asked++; return From.Find(name); }
        }

        [Fact]
        public void ABody_ReadFromTheGame_StandsWhereTheGameHasIt()
        {
            foreach (string name in new[] { "Eve", "Gilly", "Ike", "Eeloo" })
            {
                TourBody body = ((ITourBodies)world.Bodies).Find(name);
                Assert.Equal(world.ParentOf(name), body.Parent);
                body.StateAt(3.3e7, out Vector3d at, out _);
                Assert.True((at - (world.BodyPos(name, 3.3e7) - world.BodyPos(body.Parent, 3.3e7))).magnitude < 1e-6 * at.magnitude, name);
            }
            Assert.Null(((ITourBodies)world.Bodies).Find("Sun").Parent);
        }
    }
}
