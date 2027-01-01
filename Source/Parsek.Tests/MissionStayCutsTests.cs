using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Parsek.Tests.Logistics;
using Xunit;
using LoopCut = Parsek.GhostPlaybackLogic.LoopCut;
using LoopUnit = Parsek.GhostPlaybackLogic.LoopUnit;

namespace Parsek.Tests
{
    /// <summary>
    /// A looped mission that is no supply route leaves its docked time on the ground out
    /// (<see cref="MissionStayCuts"/>, plan-route-instant-docks.md step 5, owner ruling O11), on the
    /// committed ground relay <c>rover-relay-c-recorded</c>: rover C docks with rover B (155.82 to
    /// 212.54) and then with rover A (274.18 to 335.32), recorded run 264.20 s, played run 166.34 s.
    /// </summary>
    [Collection("Sequential")]
    public class MissionStayCutsTests : IDisposable
    {
        private const double Recorded = 264.2;
        private const double Played = 166.34;
        private const double Enabled = 5000.0;
        private const string RoverB = "9fed706a8b85498e9f20a06aa80c3464";       // B after C left it, 212.54 to 227.76
        private const string RoverBKey = "8604fbc77d54482eae83424b7e401954/seg1";
        private const string FirstLeg = "8604fbc77d54482eae83424b7e401954";
        private const string LastLeg = "ec4bf428ea0048adbeaede46aa2f6b49";      // C after its last dock
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly List<string> logLines = new List<string>();

        public MissionStayCutsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            MissionStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
        }

        public void Dispose()
        {
            MissionLoopUnitBuilder.SuppressLogging = false;
            GhostPlaybackLogic.ResetForTesting();
            MissionStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class Relay
        {
            public RecordingTree Tree;
            public List<Recording> Committed;
            public RouteStaySwitchTests.Bodies Bodies = new RouteStaySwitchTests.Bodies();

            public Recording Rec(string id) => Tree.Recordings[id];

            public Mission NewMission(double interval = 200.0, LoopTimeUnit unit = LoopTimeUnit.Sec) =>
                new Mission("relay", Tree.Id, "Relay")
                {
                    LoopPlayback = true, LoopIntervalSeconds = interval, LoopTimeUnit = unit, LoopAnchorUT = Enabled
                };

            public LoopUnit Build(Mission mission, double autoInterval = 30.0) =>
                Assert.Single(MissionLoopUnitBuilder.Build(
                    new[] { mission }, new[] { Tree }, Committed, autoInterval, Bodies).UnitsByOwner).Value;
        }

        private static Relay LoadRelay()
        {
            RecordingTree tree = StructureListBdockFixtureTests.LoadFixtureTrees("rover-relay-c-recorded", -1)
                .Single(t => t.Id == RoverRelayCOracleTests.TreeId);
            return new Relay { Tree = tree, Committed = tree.Recordings.Values.ToList() };
        }

        private static string Describe(LoopUnit u) =>
            string.Join("|", new[]
            {
                u.SpanStartUT, u.SpanEndUT, u.CadenceSeconds, u.OverlapCadenceSeconds, u.PhaseAnchorUT, u.RenderSpanEndUT
            }.Select(v => v.ToString("R", IC)))
            + "|members=" + string.Join(",", u.MemberIndices)
            + "|cuts=" + string.Join(",", (u.LoiterCuts ?? new List<LoopCut>()).Select(
                c => c.StartUT.ToString("F2", IC) + "+" + c.LengthSeconds.ToString("F2", IC)))
            + "|sched=" + (u.RelaunchSchedule == null ? "-" : u.RelaunchSchedule.FirstLaunchUT.ToString("R", IC)
                + "/" + u.RelaunchSchedule.CarriesStayCuts)
            + "|reaim=" + u.ReaimPlan.HasValue;

        // A stretch of sections where a vessel stands at, or drives metresNorth from, a place.
        private static TrackSection Ground(TrajectoryPoint from, double startUT, double endUT, double metresNorth)
        {
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i <= 10; i++)
            {
                TrajectoryPoint p = from;
                p.ut = startUT + (endUT - startUT) * i / 10.0;
                p.latitude += metresNorth * i / 10.0 / (600000.0 * Math.PI / 180.0);
                frames.Add(p);
            }
            return new TrackSection
            {
                environment = SegmentEnvironment.SurfaceMobile, referenceFrame = ReferenceFrame.Absolute,
                startUT = startUT, endUT = endUT, frames = frames
            };
        }

        private static OrbitSegment Orbit(double startUT, double endUT) => new OrbitSegment
        {
            bodyName = "Kerbin", semiMajorAxis = 700000.0, eccentricity = 0.01, startUT = startUT, endUT = endUT
        };

        private static List<MissionStayCutPlan.DrawnRecording> DrawnOf(Relay relay)
        {
            LoopUnit unit = relay.Build(relay.NewMission(100000.0));
            return unit.MemberIndices.Select(i => new MissionStayCutPlan.DrawnRecording
            {
                Recording = relay.Committed[i],
                StartUT = unit.MemberStartUT(i, relay.Committed[i].StartUT),
                EndUT = unit.MemberEndUT(i, relay.Committed[i].EndUT)
            }).ToList();
        }

        private static MissionStayCutPlan PlanOf(Relay relay, params MissionStayCutPlan.DrawnRecording[] others)
        {
            List<MissionStayCutPlan.DrawnRecording> drawn = DrawnOf(relay);
            drawn.AddRange(others);
            return MissionStayCuts.Plan(relay.Tree.Recordings, relay.Tree.BranchPoints, drawn, 111.44, 375.64, relay.Bodies.Radius);
        }

        // ------------------------------------------------------------------
        // One ship
        // ------------------------------------------------------------------

        // catches: a mission's stay cut differently from the route's on the same flight (the route
        // leaves out 160.82 to 207.54, plan 9.2), the last dock's wait kept, or the ghost standing
        // somewhere else after the cut.
        [Fact]
        public void GroundRelay_LeavesBothDockedWaitsOut_AndTheClockSkipsThem()
        {
            Relay relay = LoadRelay();
            LoopUnit unit = relay.Build(relay.NewMission());

            Assert.Equal("160.82+46.72,279.18+51.14", Describe(unit).Split('|').Single(s => s.StartsWith("cuts=")).Substring(5));
            Assert.Equal(Recorded, unit.SpanEndUT - unit.SpanStartUT, 2);
            Assert.Equal(Played, GhostPlaybackLogic.PlayedSpanSeconds(unit), 2);
            Assert.Equal(Enabled, unit.PhaseAnchorUT);
            Assert.False(GhostPlaybackLogic.UnitMemberOverlaps(unit));
            double launch = unit.PhaseAnchorUT + 3 * unit.CadenceSeconds;
            // Dock with B 44.38 s after the launch, undock 10 s later, dock with A 116.02 s after it,
            // undock 126.02 s after it, end of the run at 166.34 s.
            foreach ((double after, double plays) in new[]
                { (44.38, 155.82), (49.37, 160.81), (49.39, 207.55), (54.38, 212.54), (116.02, 274.18), (121.03, 330.33), (126.02, 335.32) })
            {
                Assert.True(RouteLoopClock.TryGetRouteLoopState(unit, launch + after, out double loopUT, out _, out _));
                Assert.Equal(plays, loopUT, 2);
            }
            Assert.Contains(logLines, l => l.Contains("[Mission]") && l.Contains(
                "Docked stays of the loop: mission='Relay' run=264.2 cuts=2 cut=97.86 shortRun=166.34 lead=0 [160.82..207.54] [279.18..330.32] kept=0"));
        }

        // catches: the pause taken at every dock of one stop, the 20 s flight between the two docks left
        // out, or the re-dock not told because the partner's own recording is missing (the dock then
        // names it by pid).
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void StopWithTwoDocks_PausesOnce_AsTheRouteDoes(bool bothSidesRecorded)
        {
            Relay relay = LoadRelay();
            RelayWithRedock.Apply(relay.Tree, bothSidesRecorded);
            relay.Committed = relay.Tree.Recordings.Values.ToList();
            LoopUnit unit = relay.Build(relay.NewMission());

            Assert.Equal("160.82+4.18,190.25+22.04,279.18+51.14",
                Describe(unit).Split('|').Single(s => s.StartsWith("cuts=")).Substring(5));
        }

        // The docks of one stop end where another ship, another place or mining comes between them, and
        // the pause goes to the stop's docks in their order until 10 s are used up.
        [Theory]
        [InlineData("another-place", 12.54)]
        [InlineData("near-by", 22.04)]
        [InlineData("mined", 12.54)]
        [InlineData("mined-nothing", 22.04)]
        [InlineData("another-ship", 12.54)]
        [InlineData("first-dock-4s", 16.54)]
        [InlineData("first-dock-drove", 22.04)]
        public void WhatTheSecondDockLeavesOut(string what, double seconds)
        {
            Relay relay = LoadRelay();
            RelayWithRedock.Apply(relay.Tree);
            Recording first = relay.Rec(RoverRelayCOracleTests.PickupRecordingId);
            Recording waiting = relay.Rec(RelayWithRedock.BetweenC);
            Recording second = relay.Rec(RelayWithRedock.Redocked);
            BranchPoint dock = relay.Tree.BranchPoints.Single(b => b.UT < 156.0);
            BranchPoint letGo = relay.Tree.BranchPoints.Single(b => b.Id == "let-go");
            switch (what)
            {
                case "another-place": MoveNorth(second, 130.0); break;
                case "near-by": MoveNorth(second, 70.0); break;
                case "mined": waiting.RouteHarvestWindows = Drilled("Ore"); break;
                case "mined-nothing": waiting.RouteHarvestWindows = Drilled("ElectricCharge"); break;
                case "another-ship":
                    relay.Tree.BranchPoints.Add(new BranchPoint
                    {
                        Id = "d", UT = 175.0, Type = BranchPointType.Dock, TargetVesselPersistentId = 4242,
                        ParentRecordingIds = { waiting.RecordingId }, ChildRecordingIds = { "with-d" }
                    });
                    relay.Tree.BranchPoints.Add(new BranchPoint
                    {
                        Id = "d-off", UT = 180.0, Type = BranchPointType.Undock,
                        ParentRecordingIds = { "with-d" }, ChildRecordingIds = { "c-again" }
                    });
                    relay.Tree.Recordings["with-d"] = new Recording { RecordingId = "with-d" };
                    relay.Tree.Recordings["c-again"] = new Recording
                    {
                        RecordingId = "c-again", VesselPersistentId = waiting.VesselPersistentId,
                        RecordedVesselGuid = waiting.RecordedVesselGuid
                    };
                    break;
                case "first-dock-4s": dock.UT = 166.0; break;
                case "first-dock-drove":
                    first.TrackSections = new List<TrackSection> { Ground(first.Points[0], 155.82, 170.0, 30.0) };
                    break;
            }
            List<MissionStayCutPlan.DrawnRecording> drawn = relay.Tree.Recordings.Values
                .Where(r => r.TrackSections.Count > 0 && r.VesselName != "A" && r.RecordingId != waiting.RecordingId
                    && r.RecordingId != RelayWithRedock.BetweenB)
                .Select(r => new MissionStayCutPlan.DrawnRecording { Recording = r, StartUT = r.StartUT, EndUT = r.EndUT }).ToList();
            MissionStayCutPlan plan = MissionStayCuts.Plan(
                relay.Tree.Recordings, relay.Tree.BranchPoints, drawn, 111.44, 375.64, relay.Bodies.Radius);

            MissionStayCutPlan.Cut cut = plan.Cuts.Single(c => c.StartUT > 189.0 && c.EndUT < 213.0);
            Assert.Equal(seconds, cut.LengthSeconds, 2);
            Assert.Equal(letGo.UT, 170.0);
        }

        private static void MoveNorth(Recording rec, double metres)
        {
            foreach (TrackSection s in rec.TrackSections)
                for (int i = 0; s.frames != null && i < s.frames.Count; i++)
                {
                    TrajectoryPoint p = s.frames[i];
                    p.latitude += metres / (600000.0 * Math.PI / 180.0);
                    s.frames[i] = p;
                }
        }

        private static List<RouteHarvestWindow> Drilled(string resource) => new List<RouteHarvestWindow>
        {
            new RouteHarvestWindow
            {
                StartUT = 172.0, EndUT = 188.0,
                StartTransportResources = new Dictionary<string, ResourceAmount> { { resource, new ResourceAmount { amount = 1.0 } } },
                EndTransportResources = new Dictionary<string, ResourceAmount> { { resource, new ResourceAmount { amount = 5.0 } } }
            }
        };

        // catches: a number the player chose changed, an automatic interval left at the recorded
        // run, copies that overlap drawn over a cut (they are placed without it), or a loop whose interval
        // nobody set that keeps its stays: it flies one ship at a time, so no copy stands in the way of a cut.
        [Theory]
        [InlineData(200.0, false, 200.0, true)]
        [InlineData(170.0, false, 170.0, true)]
        [InlineData(1000.0, false, 1000.0, true)]
        [InlineData(30.0, false, 264.2, false)]
        [InlineData(300.0, true, Played, true)]     // Auto that does not overlap: end to end
        [InlineData(160.0, false, 264.2, false)]
        [InlineData(10.0, false, Played, true)]     // the default period of a new mission
        [InlineData(30.0, true, Played, true)]      // the default automatic period
        public void TheInterval(double interval, bool auto, double cadence, bool cut)
        {
            Relay relay = LoadRelay();
            LoopUnit unit = relay.Build(
                relay.NewMission(auto ? 77.0 : interval, auto ? LoopTimeUnit.Auto : LoopTimeUnit.Sec), interval);

            Assert.Equal(cadence, unit.CadenceSeconds, 2);
            Assert.Equal(cut, GhostPlaybackLogic.LeavesOutDockedTime(unit));
            Assert.Equal(!cut, GhostPlaybackLogic.UnitMemberOverlaps(unit));
            Assert.Equal(!cut, logLines.Any(l => l.Contains("stay cuts refused: overlapping-copies")));
            if (!cut)
                Assert.Equal(Math.Max(interval, Recorded / GhostPlayback.MaxOverlapMissionInstances), unit.OverlapCadenceSeconds, 2);
        }

        // ------------------------------------------------------------------
        // Several ships at once
        // ------------------------------------------------------------------

        // catches: a cut that makes another ship of the mission jump. The other ship is drawn from
        // 111.44 to 375.64 unless the case says otherwise; only the stay it disturbs is kept.
        [Theory]
        [InlineData("parked", null)]
        [InlineData("parked-place-only", null)]
        [InlineData("drives", MissionStayCuts.KeptOtherMoves)]
        [InlineData("orbits", MissionStayCuts.KeptOtherInFlight)]
        [InlineData("starts-in-it", MissionStayCuts.KeptOtherComesOrGoes)]
        [InlineData("ends-in-it", MissionStayCuts.KeptOtherComesOrGoes)]
        [InlineData("no-places", MissionStayCuts.KeptOtherUnread)]
        public void AnotherShipDuringTheFirstStay(string what, string reason)
        {
            Relay relay = LoadRelay();
            TrajectoryPoint place = relay.Rec(FirstLeg).Points[0];
            var other = new Recording { RecordingId = "other", VesselName = "Other" };
            double from = 111.44, to = 375.64;
            switch (what)
            {
                case "parked": other.TrackSections.Add(Ground(place, from, to, 0.5)); break;
                case "parked-place-only": other.SurfacePos = new SurfacePosition { body = "Kerbin" }; break;
                case "drives":
                    other.TrackSections.Add(Ground(place, from, 230.0, 100.0));
                    other.TrackSections.Add(Ground(other.TrackSections[0].frames.Last(), 230.0, to, 0.0));
                    break;
                case "orbits": other.OrbitSegments.Add(Orbit(from, 230.0)); to = 230.0; break;
                case "starts-in-it": from = 180.0; other.TrackSections.Add(Ground(place, from, to, 0.0)); break;
                case "ends-in-it": to = 180.0; other.TrackSections.Add(Ground(place, from, to, 0.0)); break;
                case "no-places":
                    other.TrackSections.Add(new TrackSection
                    {
                        environment = SegmentEnvironment.SurfaceMobile, referenceFrame = ReferenceFrame.Relative,
                        startUT = from, endUT = 230.0, frames = new List<TrajectoryPoint> { place }
                    });
                    to = 230.0;
                    break;
            }
            MissionStayCutPlan plan = PlanOf(relay, new MissionStayCutPlan.DrawnRecording { Recording = other, StartUT = from, EndUT = to });

            if (reason == null)
            {
                Assert.Equal(2, plan.Cuts.Count);
                Assert.Empty(plan.Kept);
                return;
            }
            MissionStayCutPlan.KeptStay kept = plan.Kept.First();
            Assert.Equal(155.82, kept.DockUT, 2);
            Assert.Equal(reason, kept.Reason);
            Assert.Equal("other", kept.RecordingId);
            // The second stay is cut again once the other ship stands still or is gone; after an
            // orbit it is a stay before nothing but ground.
            Assert.Equal(279.18, Assert.Single(plan.Cuts).StartUT, 2);
            Assert.Contains("[155.82..212.54 " + reason + " rec=other]", MissionStayCuts.FormatLogLine("m", 0.0, 1.0, plan));
        }

        // catches: a ship the player left out of the mission still holding its docked time, or a
        // ship that is drawn not holding it. Rover B, left behind after the first stay, drives
        // through the second one.
        [Fact]
        public void ASecondShip_CountsOnlyWhileTheLoopDrawsIt()
        {
            Relay relay = LoadRelay();
            Recording b = relay.Rec(RoverB);
            b.TrackSections.Add(Ground(b.Points.Last(), b.EndUT, 375.0, 300.0));
            b.ExplicitEndUT = 375.0;

            Mission mission = relay.NewMission(230.0);
            LoopUnit both = relay.Build(mission);
            Assert.Equal(160.82, Assert.Single(both.LoiterCuts).StartUT, 2);
            Assert.Contains(logLines, l => l.Contains("kept=1 [274.18..335.32 another-ship-moves rec=" + RoverB + "]"));

            Assert.True(mission.ExcludedIntervalKeys.Add(RoverBKey));
            LoopUnit alone = relay.Build(mission); // the plan kept on the mission follows the selection
            Assert.DoesNotContain(relay.Committed.IndexOf(b), alone.MemberIndices);
            Assert.Equal(2, alone.LoiterCuts.Count);
        }

        // catches: a dropped stage still falling (no member, it rides on its parent's clock) that
        // would jump ahead in its fall, or one that belongs to a ship the loop leaves out.
        [Fact]
        public void FallingDebris_HoldsTheStay_OnlyWhenItsParentIsDrawn()
        {
            Relay relay = LoadRelay();
            var stage = new Recording
            {
                RecordingId = "stage", TreeId = relay.Tree.Id, IsDebris = true, ExplicitStartUT = 150.0, ExplicitEndUT = 190.0,
                LoopSyncParentIdx = relay.Committed.IndexOf(relay.Rec(FirstLeg))
            };
            stage.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric, referenceFrame = ReferenceFrame.Absolute,
                startUT = 150.0, endUT = 190.0, frames = Ground(relay.Rec(FirstLeg).Points[0], 150.0, 190.0, 500.0).frames
            });
            relay.Committed.Add(stage);
            Assert.Single(relay.Build(relay.NewMission(230.0)).LoiterCuts);
            Assert.Contains(logLines, l => l.Contains("another-ship-comes-or-goes rec=stage"));

            relay.Committed.Add(new Recording { RecordingId = "unrelated" });
            stage.LoopSyncParentIdx = relay.Committed.Count - 1;
            Assert.Equal(2, relay.Build(relay.NewMission(230.0)).LoiterCuts.Count);
        }

        // ------------------------------------------------------------------
        // Flight before or after the stay, and stays that are never cut
        // ------------------------------------------------------------------

        [Theory]
        [InlineData(false, true, 2, 2)]  // drives, then flies: the start moves
        [InlineData(true, false, 2, 0)]  // flies, then drives: only the end moves
        [InlineData(true, true, 0, 0)]   // between two flights: kept
        public void FlightAroundTheStays(bool before, bool after, int cuts, int lead)
        {
            Relay relay = LoadRelay();
            if (before)
                relay.Rec(FirstLeg).OrbitSegments.Add(Orbit(120.0, 130.0));
            if (after)
                relay.Rec(LastLeg).OrbitSegments.Add(Orbit(350.0, 360.0));
            MissionStayCutPlan plan = PlanOf(relay);
            Assert.Equal(cuts, plan.Cuts.Count);
            Assert.Equal(lead, plan.LeadCuts);
            Assert.All(plan.Kept, k => Assert.Equal(MissionStayCuts.KeptFlightAround, k.Reason));
        }

        // catches: a mission that drives, docks and then flies to orbit launched off its window: the
        // whole run starts later by the time left out, so the flight stands where it did.
        [Fact]
        public void AMissionThatFliesAfterItsStays_StartsLater_AndFliesAtTheSameTimes()
        {
            // A vessel beside the way that no recording names: the loop cannot tell a base from a station, so it has no
            // launch window to move.
            Relay unnamed = LoadRelay();
            unnamed.Rec(LastLeg).OrbitSegments.Add(Orbit(350.0, 360.0));
            foreach (Recording rec in unnamed.Tree.Recordings.Values)
                for (int i = 0; i < rec.TrackSections.Count; i++)
                    if (rec.TrackSections[i].referenceFrame == ReferenceFrame.Relative)
                    {
                        TrackSection s = rec.TrackSections[i];
                        s.anchorVesselId = 0u;
                        s.anchorRecordingId = "gone";
                        rec.TrackSections[i] = s;
                    }
            Assert.Null(unnamed.Build(unnamed.NewMission(300.0)).LoiterCuts);
            Assert.Contains(logLines, l => l.Contains("stay cuts refused: no-launch-window"));

            // As recorded, the way off rover A is placed beside A, which stands: the flight waits for the pad alone.
            Relay relay = LoadRelay();
            relay.Rec(LastLeg).OrbitSegments.Add(Orbit(350.0, 360.0));
            Mission recorded = relay.NewMission(300.0);
            recorded.IsRouteOwned = true; // plans nothing: the unit as it was
            LoopUnit today = relay.Build(recorded);
            LoopUnit unit = relay.Build(relay.NewMission(300.0));

            Assert.True(unit.LoiterCuts != null, string.Join("\n", logLines.Skip(Math.Max(0, logLines.Count - 25))));
            Assert.Null(today.LoiterCuts);
            Assert.Null(unit.RelaunchSchedule);
            Assert.Equal(2, unit.LoiterCuts.Count);
            double day = 21549.425;
            Assert.Equal(day, today.CadenceSeconds, 3);
            Assert.Equal(day, unit.CadenceSeconds, 3);
            double later = (unit.PhaseAnchorUT - today.PhaseAnchorUT) % day;
            Assert.Equal(97.86, later, 2);
            Assert.True(RouteLoopClock.TryGetRouteLoopState(today, today.PhaseAnchorUT + 5 * day + 250.0, out double flew, out _, out _));
            Assert.True(RouteLoopClock.TryGetRouteLoopState(
                unit, today.PhaseAnchorUT + 5 * day + 250.0, out double flies, out _, out _));
            Assert.Equal(361.44, flew, 2);
            Assert.Equal(flew, flies, 3);
        }

        [Fact]
        public void StaysThatAreNeverCut()
        {
            // The docked pair drives on: its ghost would jump.
            Relay relay = LoadRelay();
            Recording pair = relay.Tree.Recordings[relay.Tree.BranchPoints.First(b => b.Type == BranchPointType.Dock).ChildRecordingIds[0]];
            pair.TrackSections = new List<TrackSection> { Ground(pair.Points[0], pair.StartUT, pair.EndUT, 40.0) };
            Assert.Equal(MissionStayCuts.KeptMoved, Assert.Single(PlanOf(relay).Kept).Reason);

            // The recording ends docked.
            relay = LoadRelay();
            relay.Tree.BranchPoints.Remove(relay.Tree.BranchPoints.Last(b => b.Type == BranchPointType.Undock));
            List<MissionStayCutPlan.DrawnRecording> drawn = DrawnOf(LoadRelay());
            Assert.Equal(MissionStayCuts.KeptNoUndock,
                Assert.Single(MissionStayCuts.Plan(relay.Tree.Recordings, relay.Tree.BranchPoints, drawn, 111.44, 375.64, b => 600000.0).Kept).Reason);

            // Nothing of the docked pair is drawn.
            relay = LoadRelay();
            string docked = relay.Tree.BranchPoints.First(b => b.Type == BranchPointType.Dock).ChildRecordingIds[0];
            drawn = DrawnOf(relay).Where(d => d.Recording.RecordingId != docked).ToList();
            Assert.Equal(MissionStayCuts.KeptNotDrawn,
                Assert.Single(MissionStayCuts.Plan(relay.Tree.Recordings, relay.Tree.BranchPoints, drawn, 111.44, 375.64, b => 600000.0).Kept).Reason);
        }

        // catches: a wait cut short because the player left the docked pair and came back to it (the
        // line goes on in a new recording).
        [Fact]
        public void APairLeftAndComeBackTo_IsOneStay()
        {
            Relay relay = LoadRelay();
            BranchPoint undock = relay.Tree.BranchPoints.First(b => b.Type == BranchPointType.Undock);
            Recording pair = relay.Rec(undock.ParentRecordingIds[0]);
            var back = new Recording { RecordingId = "back" };
            back.TrackSections.Add(Ground(pair.Points.Last(), 200.0, undock.UT, 0.0));
            relay.Tree.Recordings.Add("back", back);
            relay.Tree.BranchPoints.Add(new BranchPoint
            {
                Id = "switch", UT = 200.0, Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = { pair.RecordingId }, ChildRecordingIds = { "back" }
            });
            undock.ParentRecordingIds[0] = "back";
            List<MissionStayCutPlan.DrawnRecording> drawn = DrawnOf(LoadRelay()).Select(d => d.Recording.RecordingId != pair.RecordingId
                ? d : new MissionStayCutPlan.DrawnRecording { Recording = pair, StartUT = d.StartUT, EndUT = 190.0 }).ToList();
            drawn.Add(new MissionStayCutPlan.DrawnRecording { Recording = back, StartUT = 200.0, EndUT = undock.UT });
            MissionStayCutPlan plan = MissionStayCuts.Plan(relay.Tree.Recordings, relay.Tree.BranchPoints, drawn, 111.44, 375.64, b => 600000.0);
            Assert.Empty(plan.Kept);
            Assert.Equal(46.72, plan.Cuts[0].LengthSeconds, 2);
        }

        // ------------------------------------------------------------------
        // Every scene, every other mission, routes
        // ------------------------------------------------------------------

        // catches: one scene's unit differing from another's (flight, KSC and the Tracking Station
        // call Build, the Missions window calls it muted each frame), the plan worked out again each
        // frame, or a signature token that would split the scenes' caches.
        [Fact]
        public void EveryBuildPath_GivesTheSameUnit_FromOnePlan()
        {
            Relay relay = LoadRelay();
            Mission mission = relay.NewMission();
            string before = MissionLoopUnitBuilder.BuildSignature(new[] { mission }, new[] { relay.Tree }, relay.Committed, 30.0, relay.Bodies);
            MissionLoopUnitBuilder.SuppressLogging = true;
            string window = Describe(relay.Build(mission));
            MissionStayCutPlan plan = mission.StayCutPlan;
            MissionLoopUnitBuilder.SuppressLogging = false;
            string scene = Describe(relay.Build(mission));
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, new[] { relay.Tree }, relay.Committed, 30.0,
                relay.Bodies, TransitedBodyRotationMode.Tight, false, out LoopUnit single));

            Assert.Equal(window, scene);
            Assert.Equal(window, Describe(single));
            Assert.Equal(window, Describe(relay.Build(relay.NewMission()))); // after a load: nothing kept
            Assert.Same(plan, mission.StayCutPlan);
            Assert.Equal(before, MissionLoopUnitBuilder.BuildSignature(new[] { mission }, new[] { relay.Tree }, relay.Committed, 30.0, relay.Bodies));
            Assert.DoesNotContain("SC:", before);
            // The muted build did not use up the one line of a plan.
            Assert.Equal(2, logLines.Count(l => l.Contains("Docked stays of the loop:")));
        }

        // catches: a mission with a merged Re-Fly, built each time from a new view of its tree, working
        // the same plan out again (and writing its line again) at every build.
        [Fact]
        public void ANewListOfTheSameBranchPoints_KeepsThePlan_AChangedOneDoesNot()
        {
            Relay relay = LoadRelay();
            Mission mission = relay.NewMission();
            relay.Build(mission);
            MissionStayCutPlan plan = mission.StayCutPlan;
            BranchPoint CopyOf(BranchPoint bp) => new BranchPoint
            {
                Id = bp.Id, UT = bp.UT, Type = bp.Type,
                ParentRecordingIds = new List<string>(bp.ParentRecordingIds),
                ChildRecordingIds = new List<string>(bp.ChildRecordingIds)
            };
            List<BranchPoint> view = relay.Tree.BranchPoints.Select(CopyOf).ToList();
            Assert.True(plan.Matches(view, plan.Drawn));

            view[0].UT += 1.0;
            Assert.False(plan.Matches(view, plan.Drawn));
            view[0] = CopyOf(relay.Tree.BranchPoints[0]);
            view[0].ChildRecordingIds.Add("another");
            Assert.False(plan.Matches(view, plan.Drawn));
        }

        // catches: a plan kept from before the bodies were loaded.
        [Fact]
        public void BodiesNotLoadedYet_KeepTheStay_AndAreAskedAgain()
        {
            Relay relay = LoadRelay();
            Mission mission = relay.NewMission();
            relay.Bodies.RadiusThrows = true;
            Assert.Null(relay.Build(mission).LoiterCuts);
            Assert.Contains(logLines, l => l.Contains("movement-unread] (body not known yet: Kerbin)")
                || l.Contains("movement-unread]") && l.Contains("body not known yet: Kerbin"));
            relay.Bodies.RadiusThrows = false;
            Assert.Equal(2, relay.Build(mission).LoiterCuts.Count);
        }

        // catches: the mission rule reaching a supply route's own loop, which plans its stays itself
        // and plays the recorded run until it switches.
        [Fact]
        public void ARoutesBackingMission_IsLeftAlone()
        {
            Relay relay = LoadRelay();
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(relay.Tree, RouteAnalysisLogMode.Quiet);
            Route route = RouteBuilder.BuildRoute(analysis, relay.Tree, RouteTrimTests.Inputs(1000.0), Game.Modes.SANDBOX,
                idFactory: () => "relay-c", initialStatus: RouteStatus.Paused, allowIntervalBelowTransit: true).Route;
            route.LoopAnchorUT = Enabled;
            Mission mission = RouteBackingMission.BuildMission(route, Enabled);
            Assert.True(mission.IsRouteOwned);
            Assert.Null(relay.Build(mission).LoiterCuts);
            Assert.Null(mission.StayCutPlan);
            Assert.DoesNotContain(logLines, l => l.Contains("Docked stays of the loop:"));
        }

        // catches: any other committed mission changing, or one of these whose docked time is left out only for an interval the
        // player set. Each one is built with the default interval and a long one, as a mission and as it was before
        // (route-owned plans nothing): only the ground relays and the rover route differ, by their cuts and, with the default
        // interval, by leaving when the shorter run has ended.
        [Fact]
        public void CommittedFixtures_OnlyTheGroundDocksChange()
        {
            var changed = new List<string>();
            foreach (string fixture in FixtureCorpus.FixturesWithTrees())
            {
                List<RecordingTree> trees = StructureListBdockFixtureTests.LoadFixtureTrees(fixture, -1)
                    .Where(t => t.BranchPoints.Any(b => b.Type == BranchPointType.Dock)).ToList();
                foreach (RecordingTree tree in trees)
                {
                    List<Recording> committed = tree.Recordings.Values.ToList();
                    foreach (double interval in new[] { 10.0, 1e5 })
                    {
                        string[] built = new[] { true, false }.Select(old =>
                        {
                            var mission = new Mission(tree.Id + old, tree.Id, "m")
                                { LoopPlayback = true, LoopIntervalSeconds = interval, IsRouteOwned = old };
                            return string.Join(";", MissionLoopUnitBuilder.Build(new[] { mission }, new[] { tree }, committed, 30.0,
                                new RouteStaySwitchTests.Bodies()).UnitsByOwner.Values.Select(Describe));
                        }).ToArray();
                        if (built[0] == built[1])
                            continue;
                        changed.Add(fixture + " " + interval.ToString(IC));
                        // The two cadences are the third and the fourth number.
                        string Same(string unit) => System.Text.RegularExpressions.Regex.Replace(unit, interval == 10.0
                            ? @"^([^|]*\|[^|]*\|)[^|]*\|[^|]*|\|cuts=[^|]+" : @"\|cuts=[^|]+", m => m.Groups[1].Value);
                        Assert.Equal(Same(built[0] + ";").Replace("|cuts=", ""), Same(built[1] + ";").Replace("|cuts=", ""));
                    }
                }
            }
            Assert.Equal(new[]
            {
                "miner-launch-lost-record", "miner-launch-recorded", "rover-relay-c-parts-only", "rover-relay-c-recorded", "rover-relay-c-recorded-career", "rover-relay-c-trimmed-only",
                "rover-relay-recorded", "rover-route-recorded", "rover-route-recorded-career"
            }.SelectMany(f => new[] { f + " 10", f + " 100000" }), changed);
        }
    }
}
