using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>What a loop draws of <see cref="RetouchedFlights"/>, and the seconds after a launch at which their lanes look.</summary>
    [Collection("Sequential")]
    public class RetouchedFlightsTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world = LoopWorld.Stock();

        public RetouchedFlightsTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = null;
            ParsekLog.ResetTestOverrides();
        }

        private sealed class InTheSave : IStationApproachLiveQuery
        {
            internal ForgedFlight Flight;
            public bool IsStationLive(LoopStationApproachPlan plan, double frameUT) => Flight.Stations.Any(s => !s.Gone && s.Pid == plan.StationPid);
        }

        // As the player's click does it: the timing rules of 1.0.7 hold from the start.
        private LoopFlight SwitchedOnToday(ForgedFlight f)
        {
            f.AddStationsTo(world);
            f.PutInStore();
            return LoopFlight.FromStore(world, f.Name).Loop(m => m.LoopRules107FromUT = m.LoopAnchorUT);
        }

        // catches: laps counted on the orbit the ship left at once, or the whole wait drawn on it (TrajectoryMath.CoalesceSameOrbitFragments):
        // the ship jumps by 750 m where they are left out, or where it leaves the wait.
        [Fact]
        public void TheLongWait_LeavesOutItsLapsWithoutAJump()
        {
            LoopFlight l = SwitchedOnToday(RetouchedFlights.Make(world, RetouchedFlights.LongWait));
            Assert.True(l.Refusal == null, l.Refusal);
            GhostPlaybackLogic.LoopCut cut = l.Unit.LoiterCuts.OrderByDescending(c => c.LengthSeconds).First();
            Assert.True(cut.LengthSeconds > 100.0 * 1958.0, "only " + cut.LengthSeconds.ToString("R", IC) + " s are left out");
            LaunchTable.Launch first = LaunchTable.First(l.Unit, 1)[0];
            double at = first.UT + GhostPlaybackLogic.CompressSpanUT(cut.StartUT, l.Unit.LoiterCuts) - l.Unit.SpanStartUT;
            output.WriteLine("launch " + first.UT.ToString("R", IC) + ", laps left out after " + (at - first.UT).ToString("R", IC) + " s: " + cut.LengthSeconds.ToString("R", IC) + " s from recorded " + cut.StartUT.ToString("R", IC));

            var probe = new ReplayProbe(l);
            Vector3d Place(double live)
            {
                List<ProbeGhost> shown = probe.Flight(live).Where(g => g.Placed && !g.NextCopy).ToList();
                Assert.True(shown.Count == 1, shown.Count + " ghosts at " + (live - first.UT).ToString("R", IC));
                Assert.Equal("Kerbin", shown[0].Body);
                return shown[0].Pos - world.BodyPos("Kerbin", live);
            }
            // The same second three times: before the cut, over it and after it. Each is 2.2 km of the orbit.
            double before = (Place(at - 1.0) - Place(at - 2.0)).magnitude, over = (Place(at + 0.5) - Place(at - 0.5)).magnitude, after = (Place(at + 2.0) - Place(at + 1.0)).magnitude;
            output.WriteLine("in a second: before " + before.ToString("F2", IC) + " m, over it " + over.ToString("F2", IC) + " m, after " + after.ToString("F2", IC) + " m");
            Assert.InRange(over, before - 20.0, before + 20.0);
            Assert.InRange(after, before - 20.0, before + 20.0);
            // And where the wait ends: from the orbit into the samples of the burn.
            double burnUT = l.Committed.SelectMany(r => r.OrbitSegments).Where(s => s.bodyName == "Kerbin" && s.eccentricity < 1.0).Max(s => s.endUT);
            double leaves = first.UT + GhostPlaybackLogic.CompressSpanUT(burnUT, l.Unit.LoiterCuts) - l.Unit.SpanStartUT;
            double waiting = (Place(leaves - 1.0) - Place(leaves - 2.0)).magnitude, leaving = (Place(leaves + 0.5) - Place(leaves - 0.5)).magnitude;
            output.WriteLine("at the end of the wait, " + (leaves - first.UT).ToString("R", IC) + " s: a second of it " + waiting.ToString("F2", IC) + " m, the one over its end " + leaving.ToString("F2", IC) + " m");
            Assert.InRange(leaving, waiting - 20.0, waiting + 20.0);
        }

        // catches: the flight of lane FFL-151 or FFL-152 losing its predicted orbits on the way through the save. Prints where the
        // lane looks.
        [Theory]
        [InlineData(RetouchedFlights.OutOfMoho, "Moho")]
        [InlineData(RetouchedFlights.OutOfEve, "Eve")]
        public void TheShipOutOfItsLastPlanet_IsRoundTheSunOnTwoLaunches(string flight, string planet)
        {
            string preset = ForgedSave.Prefix + flight;
            using (var m = new ReplayLaneModel("pad-runway-pair", ForgedSave.TreeId(preset), forged: preset))
            {
                Assert.True(m.Built);
                Recording ship = m.Committed.Single(r => r.OrbitSegments.Any(s => s.isPredicted));
                double edge = ship.OrbitSegments.Single(s => s.isPredicted && s.bodyName == "Sun").startUT;
                output.WriteLine(m.Committed.Count + " rows, tree " + m.Tree.Id + ", ship " + ship.RecordingId + ", recorded to " + m.Unit.SpanEndUT.ToString("R", IC) + ", edge " + edge.ToString("R", IC));
                var probe = new ReplayProbe(m.World, m.Units, m.Committed, m.Unit) { FollowsPredictedEndings = true };
                foreach (LaunchTable.Launch launch in LaunchTable.First(m.Unit, 2))
                {
                    Assert.True(GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(m.Unit, launch.Cycle, out double recordedTo));
                    double leaves = recordedTo + edge - m.Unit.SpanEndUT;
                    output.WriteLine("launch " + launch.Cycle + " at " + launch.UT.ToString("R", IC) + ", recorded end +" + (launch.EndUT - launch.UT).ToString("R", IC) + ", edge +" + (leaves - launch.UT).ToString("R", IC));
                    foreach ((double after, string body) in new[] { (-60.0, planet), (60.0, "Sun"), (1e5, "Sun") })
                    {
                        ProbeGhost g = probe.Flight(leaves + after).Single(x => x.Cycle == launch.Cycle && m.Committed[x.Member].RecordingId == ship.RecordingId);
                        Assert.True(g.Placed, g.Reason);
                        Assert.Equal(body, g.Body);
                    }
                }
            }
        }

        // catches: the lane that looks at two launches at once (FFL-151) meeting only one, or the two with no leg of the same number.
        // The probe reads the place at once, so an orbit mixed up later in the frame is for OrbitCacheElementsTests and the lane.
        [Fact]
        public void TheShipOfTheLaunchBefore_IsStillThereAsTheNextLeavesMoho_OnItsOwnOrbit()
        {
            string preset = ForgedSave.Prefix + RetouchedFlights.OutOfMoho;
            using (var m = new ReplayLaneModel("pad-runway-pair", ForgedSave.TreeId(preset), forged: preset))
            {
                Recording ship = m.Committed.Single(r => r.OrbitSegments.Any(s => s.isPredicted));
                double edge = ship.OrbitSegments.Single(s => s.isPredicted && s.bodyName == "Sun").startUT;
                var probe = new ReplayProbe(m.World, m.Units, m.Committed, m.Unit) { FollowsPredictedEndings = true };
                Assert.Equal(1L, LaunchTable.First(m.Unit, 2).Last().Cycle);
                Assert.True(GhostPlaybackLogic.TryComputeCycleSpanEndLiveUT(m.Unit, 1, out double recordedTo));
                double leaves = recordedTo + edge - m.Unit.SpanEndUT;
                List<ProbeGhost> ships = probe.Flight(leaves + 15.0).Where(g => m.Committed[g.Member].RecordingId == ship.RecordingId).OrderBy(g => g.Cycle).ToList();
                foreach (ProbeGhost g in ships)
                    output.WriteLine("launch " + g.Cycle + " " + g.Body + " " + (g.Reason ?? "ok") + " at " + g.Pos);
                Assert.Equal(new[] { 0L, 1L }, ships.Select(g => g.Cycle));
                Assert.All(ships, g => { Assert.True(g.Placed, g.Reason); Assert.Equal("Sun", g.Body); });
                Assert.True((ships[0].Pos - ships[1].Pos).magnitude > 1e9);
            }
        }

        // catches: a depot that is gone from the save drawn for the seconds after the undock and then only where the flight
        // records it again.
        // Also catches: a depot on the ground that the player drove away hiding the ghost at its old place, where no launch is timed
        // by it (lane FFL-163); in its place the real one is seen there, and the ghost only in what was recorded of it.
        [Theory]
        [InlineData(RetouchedFlights.DepotAgain, false, "1 1 1 1 1 1 0")]
        [InlineData(RetouchedFlights.DepotMoved, false, "1 1 1 1 1 1 0")]
        [InlineData(RetouchedFlights.DepotMoved, true, "1 1 0 0 0 1 0")]
        public void TheDepotRecordedAgain_IsDrawnInBetween_WhileTheRealOneIsNotThere(string name, bool putBack, string expected)
        {
            ForgedFlight f = RetouchedFlights.Make(world, name);
            if (putBack) f.Stations.Single().Lon -= RetouchedFlights.MovedByDegrees;
            GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting = new InTheSave { Flight = f };
            LoopFlight l = SwitchedOnToday(f);
            Assert.True(l.Refusal == null, l.Refusal);
            double undock = f.Itinerary.Single(e => e.Kind == ForgedEventKind.Undock).UT;
            uint station = f.Stations.Single().Pid;
            Assert.True(f.EndUT > undock + RetouchedFlights.AgainAfterSeconds + 600.0, "the flight ends too early");
            LaunchTable.Launch first = LaunchTable.First(l.Unit, 1)[0];
            output.WriteLine("tree " + f.Tree.Id + ", launch " + first.UT.ToString("R", IC) + ", undock after " + (undock - f.StartUT).ToString("R", IC) + " s, flight " + (f.EndUT - f.StartUT).ToString("R", IC) + " s, cuts " + (l.Unit.LoiterCuts?.Count ?? 0));

            var probe = new ReplayProbe(l);
            var drawn = new List<string>();
            foreach (double s in new[] { 5.0, 30.0, 600.0, 1200.0, RetouchedFlights.AgainAfterSeconds - 5.0, RetouchedFlights.AgainAfterSeconds + 10.0, RetouchedFlights.AgainAfterSeconds + 60.0 })
            {
                double live = first.UT + undock - f.StartUT + s;
                List<ProbeGhost> shown = probe.Flight(live).Where(g => l.Committed[g.Member].VesselPersistentId == station).ToList();
                drawn.Add(shown.Count.ToString(IC));
                foreach (ProbeGhost g in shown)
                    output.WriteLine(s.ToString("F0", IC) + " s: " + l.Committed[g.Member].RecordingId + " " + (g.Reason ?? "at " + ((g.Pos - world.BodyPos(g.Body, live)).magnitude - world.Bodies.Radius(g.Body)).ToString("F0", IC) + " m"));
            }
            Assert.Equal(expected, string.Join(" ", drawn));
        }

        // catches: the flight of the fuel-made lane read back from the save with no dock of two parents, with a run manifest on
        // one of them, or offered from anywhere but the ground where the fuel is made.
        [Fact]
        public void TheShipBackAtItsStationWithFuelItMade_IsOfferedFromTheGround()
        {
            string preset = ForgedSave.Prefix + RetouchedFlights.FuelMadeForItsStation;
            using (var m = new ReplayLaneModel("pad-runway-pair", ForgedSave.TreeId(preset), forged: preset))
            {
                foreach (Recording r in m.Committed)
                    output.WriteLine(r.RecordingId + " " + r.VesselName + " " + r.StartUT.ToString("R", IC) + ".." + r.EndUT.ToString("R", IC) + (r.RouteHarvestWindows != null ? " makes fuel " + r.RouteHarvestWindows[0].StartUT.ToString("R", IC) : "")
                        + (r.RouteConnectionWindows != null ? " docked" : "") + " parts " + r.GhostVisualSnapshot?.GetNodes("PART").Length);
                BranchPoint back = m.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Dock).OrderBy(b => b.UT).Last();
                m.LoadSnapshots();
                Assert.Equal(2, back.ParentRecordingIds.Count);
                Assert.All(back.ParentRecordingIds, id => Assert.Null(m.Tree.Recordings[id].RouteRunManifest));

                var lines = new List<string>();
                ParsekLog.TestSinkForTesting = lines.Add;
                RouteAnalysisResult whole = RouteAnalysisEngine.AnalyzeTree(m.Tree, RouteAnalysisLogMode.Diagnostic);
                Assert.False(whole.IsEligible);
                var search = RouteTrimService.SearchOffer(m.Tree, whole);
                int choices = 1000, builds = 1000;
                search.Step(ref choices, ref builds);

                Assert.True(search.Offer != null, string.Join("\n", lines.Where(l => l.Contains("[Route]"))));
                output.WriteLine(string.Join("\n", lines.Where(l => l.Contains("[Route]"))));
                Assert.Equal("start=Harvest", RouteTrimChoice.Describe(search.Offer.OfferedTrim));
                Assert.Equal(m.Committed.Single(r => r.RouteHarvestWindows != null).RouteHarvestWindows[0].StartUT, search.Offer.Analysis.HarvestStartUT, 6);
                Assert.Equal(10.0, Assert.Single(search.Offer.Analysis.Stops).ResourceDeliveryManifest["LiquidFuel"], 6);

                LoopFlight l = LoopFlight.FromStore(m.World, preset).AsRoute(search.Offer.OfferedTrim);
                Assert.True(l.Refusal == null, l.Refusal);
                output.WriteLine(string.Join("\n", lines.Where(x => x.Contains("MissionLoopUnit: ") || x.Contains("Launch plan"))));
                foreach (LaunchTable.Launch launch in LaunchTable.First(l.Unit, 3))
                    output.WriteLine("tree " + m.Tree.Id + " now " + l.NowUT.ToString("R", IC) + " launch " + launch.UT.ToString("R", IC) + " to " + launch.EndUT.ToString("R", IC));
            }
        }
    }
}
