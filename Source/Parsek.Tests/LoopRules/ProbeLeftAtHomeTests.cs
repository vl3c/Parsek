using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A flight to another planet that undocks a probe of its own in its parking orbit and leaves it there (todo
    /// LOOP-PROBE-LEFT-AT-KERBIN-STOPS-THE-TURNS): the way out is turned to each launch's window as it is without the probe,
    /// and the probe turns with it, so the two part where they were one ship.
    /// </summary>
    [Collection("Sequential")]
    public class ProbeLeftAtHomeTests : IDisposable
    {
        private const string Orbit = "kerbin-probe-duna-orbit", Station = "kerbin-probe-duna-station";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public ProbeLeftAtHomeTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private LoopFlight Played(ForgedFlight f, bool route)
        {
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = log.Add;
            LoopFlight l = ForgedFlights.Play(world, f, route);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        private static bool IsProbe(Recording r) => r.VesselPersistentId == ForgeWriter.ProbePid;

        // catches: the undock of the flight's own probe read as one from a station (the recorded way out, on whole days), and a
        // probe that stays on its recorded orbit while the ship beside it is turned.
        [Theory]
        [InlineData(Orbit, false)]
        [InlineData(Station, false)]
        [InlineData(Station, true)]
        public void TheWayOut_IsTurned_AndTheProbePartsBesideTheShip(string name, bool route)
        {
            ForgedFlight f = ForgedFlights.Make(world, name);
            BranchPoint undock = f.Tree.BranchPoints.First(b => b.Type == BranchPointType.Undock);
            Recording probe = f.Committed.Single(r => r.VesselPersistentId == ForgeWriter.ProbePid);
            // The commit pass ends a row that only goes round soon after its last sample.
            Assert.InRange(probe.EndUT - probe.StartUT, 10.0, 60.0);
            LoopFlight l = Played(f, route);
            LeavesClean(l);
            double worst = 0.0;
            for (long k = 0; k < Launches; k++)
                foreach (double after in new[] { 0.5, 3.0, 6.0, 9.0 })
                {
                    double live = LandingCompanionTests.LiveAt(l, k, undock.UT + after);
                    worst = Math.Max(worst, (Shown(l, live, r => r.VesselPersistentId == ForgeWriter.ShipPid) - Shown(l, live, r => r.VesselPersistentId == ForgeWriter.ProbePid)).magnitude);
                }
            output.WriteLine("apart " + worst.ToString("F3", IC));
            Assert.InRange(worst, 0.0, 1.0);
        }

        // catches: the same for a probe on record until the ship is at Duna, or for part of the ship's own stay only.
        [Theory]
        [InlineData(double.NaN)]
        [InlineData(1000.0)]
        public void AProbeOnRecordForLonger_FliesBesideTheShipUntilItLeaves(double onRecordSeconds)
        {
            ForgedFlight f = ForgedFlights.Make(world, "kerbin-duna-orbit");
            FlightForge.Piece park = f.Pieces.First(p => p.Kind == FlightForge.PieceKind.Coast && p.EndUT - p.StartUT > p.Conic.Period);
            double ut = park.EndUT - 1500.0;
            List<Recording> probe = LandingCompanionTests.LetGo(f, ut);
            LandingCompanionTests.StayInOrbit(f, probe, ut + 10.0);
            if (!double.IsNaN(onRecordSeconds)) LandingCompanionTests.Until(probe[0], ut + onRecordSeconds);
            double until = double.IsNaN(onRecordSeconds) ? park.EndUT - 30.0 : ut + onRecordSeconds;
            LoopFlight l = Played(f, false);
            LeavesClean(l);
            double apart = LandingCompanionTests.Apart(l, LandingCompanionTests.Shown(l, LandingCompanionTests.Over(ut, until)), Launches);
            output.WriteLine("apart " + apart.ToString("F3", IC));
            Assert.InRange(apart, 0.0, 1.0);
        }

        private const int Launches = 4;

        private void LeavesClean(LoopFlight l)
        {
            Assert.Contains(log, s => s.Contains("ground launch turn ELIGIBLE (Kerbin)"));
            Assert.DoesNotContain(log, s => s.Contains("reason=launch-station"));
            AuditResult audit = RuleAudit.Run(l, Launches);
            output.WriteLine(audit.Table());
            Assert.Equal(Launches, audit.Of(LoopEventKind.Edge).Count(r => r.Event.Body == "Kerbin"));
            Assert.InRange(audit.WorstEdgeFraction, 0.0, 0.001);
        }

        private static Vector3d Shown(LoopFlight l, double live, Func<Recording, bool> which)
        {
            var shown = new List<ProbeGhost>();
            var probe = new ReplayProbe(l);
            foreach (int i in l.Unit.MemberIndices.Where(i => which(l.Committed[i])))
                probe.Member(i, live, shown);
            ProbeGhost g = Assert.Single(shown);
            Assert.True(g.Placed, g.Reason);
            return g.Pos;
        }

        // catches: a dock with the ship's own part in the parking orbit read as one with a station there.
        [Fact]
        public void AnOwnPartTakenBack_LeavesTheWayOutTurned()
        {
            ForgedFlight f = ForgedFlights.Make(world, Orbit);
            Recording probe = f.Committed.First(r => r.VesselPersistentId == ForgeWriter.ProbePid);
            BranchPoint undock = f.Tree.BranchPoints.First(b => b.Type == BranchPointType.Undock);
            double ut = probe.EndUT - 1.0;
            Recording ship = f.Committed.First(r => undock.ChildRecordingIds.Contains(r.RecordingId) && r != probe);
            Recording both = LandingCompanionTests.From(ship, ut, ForgeIds.Id(f.Tree.Id, 7300));
            both.ChainId = null;
            LandingCompanionTests.Until(ship, ut);
            LandingCompanionTests.Until(probe, ut);
            ship.TerminalStateValue = probe.TerminalStateValue = TerminalState.Docked;
            ship.TerminalOrbitBody = probe.TerminalOrbitBody = null;
            var dock = new BranchPoint { Id = "bp-dock", UT = ut, Type = BranchPointType.Dock, MergeCause = "DOCK", TargetVesselPersistentId = probe.VesselPersistentId, TargetVesselGuid = probe.RecordedVesselGuid };
            dock.ParentRecordingIds.AddRange(new[] { ship.RecordingId, probe.RecordingId });
            dock.ChildRecordingIds.Add(both.RecordingId);
            foreach (BranchPoint b in f.Tree.BranchPoints.Where(b => b.Id == ship.ChildBranchPointId))
                b.ParentRecordingIds[b.ParentRecordingIds.IndexOf(ship.RecordingId)] = both.RecordingId;
            both.ParentBranchPointId = ship.ChildBranchPointId = probe.ChildBranchPointId = dock.Id;
            f.Tree.BranchPoints.Add(dock);
            f.Tree.AddOrReplaceRecording(both);
            f.Committed.Add(both);

            LoopFlight l = Played(f, false);
            LeavesClean(l);
        }

        // ------------------------------------------------ the probe once the ship has left (GhostPlaybackLogic.LeftAtHome.cs)

        // How far the probe is from the place a whole number of its laps earlier, from the ship's exit to its end.
        private double OffItsOwnLaps(LoopFlight l, int member, long launch)
        {
            Recording probe = l.Committed[member];
            double exitUT = l.Unit.ReaimPlan.Value.RecordedSoiExitUT;
            new ReplayProbe(l); // has the rows drawn past their ends
            Recording drawn = PlaybackRows.All[member];
            OrbitSegment on = drawn.OrbitSegments.First(o => o.startUT <= exitUT && o.endUT > exitUT);
            double lap = 2.0 * Math.PI * Math.Sqrt(Math.Pow(on.semiMajorAxis, 3.0) / world.Bodies.GravParameter(on.bodyName));
            double from = LandingCompanionTests.LiveAt(l, launch, exitUT) + 10.0;
            double until = LandingCompanionTests.LiveAt(l, launch, Math.Min(drawn.Tail?.UntilUT ?? probe.EndUT, l.Unit.SpanEndUT) - 10.0);
            Vector3d first = At(l, member, from);
            double worst = 0.0;
            long laps = (long)((until - from) / lap);
            Assert.True(laps > 100);
            for (int i = 1; i <= 200; i++)
                worst = Math.Max(worst, (At(l, member, from + laps * i / 200 * lap) - first).magnitude);
            output.WriteLine("launch " + launch.ToString(IC) + " off its own laps " + worst.ToString("F1", IC));
            return worst;
        }

        // How it came there does not matter once the ship has left.
        private static void PutAtTheMun(Recording probe)
        {
            OrbitSegment On(OrbitSegment o)
            {
                o.bodyName = "Mun";
                o.semiMajorAxis = 300e3;
                return o;
            }
            probe.OrbitSegments[probe.OrbitSegments.Count - 1] = On(probe.OrbitSegments[probe.OrbitSegments.Count - 1]);
            List<OrbitSegment> last = probe.TrackSections[probe.TrackSections.Count - 1].checkpoints;
            last[last.Count - 1] = On(last[last.Count - 1]);
            probe.EndpointBodyName = probe.TerminalOrbitBody = "Mun";
        }

        // From the middle of the planet.
        private Vector3d At(LoopFlight l, int member, double live)
        {
            var shown = new List<ProbeGhost>();
            new ReplayProbe(l).Member(member, live, shown);
            ProbeGhost g = Assert.Single(shown);
            Assert.True(g.Placed, g.Reason);
            return g.Pos - world.BodyPos(g.Body, live);
        }

        // catches: the probe standing with the clock while the ship waits at Duna's edge, and moved along with it where
        // time round the Sun is left out (todo LOOP-SHIP-LEFT-AT-HOME-JUMPS-AT-THE-ARRIVAL).
        [Theory]
        [InlineData(Orbit, false, false)]
        [InlineData(Orbit, false, true)]
        [InlineData(Station, true, false)]
        public void OnceTheShipHasLeft_TheProbeGoesOnRoundItsOwnOrbit(string name, bool route, bool atTheMun)
        {
            ForgedFlight f = ForgedFlights.Make(world, name);
            double ut = f.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Undock).Min(b => b.UT) + 100.0;
            List<Recording> line = LandingCompanionTests.LetGo(f, ut);
            LandingCompanionTests.StayInOrbit(f, line, ut + 10.0);
            if (atTheMun)
                PutAtTheMun(line[0]);
            LoopFlight l = Played(f, route);
            int probe = l.Committed.FindIndex(r => r.RecordingId == line[0].RecordingId);
            Assert.Contains(log, s => s.Contains("left in orbit at Kerbin, goes on by itself: 1 [" + line[0].RecordingId + "]"));
            for (long k = 0; k < Launches; k++)
                Assert.InRange(OffItsOwnLaps(l, probe, k), 0.0, 10.0);
        }

        // catches: the same for a probe whose recording ends soon after it was let go, as the commit pass leaves one that nobody
        // flew: from there on its ghost is drawn past the end of its recording (LoopTails).
        [Theory]
        [InlineData(Orbit, false)]
        [InlineData(Station, true)]
        public void SoDoesOneDrawnPastTheEndOfItsRecording(string name, bool route)
        {
            ForgedFlight f = ForgedFlights.Make(world, name);
            LoopFlight l = Played(f, route);
            int probe = l.Committed.FindIndex(r => r.VesselPersistentId == ForgeWriter.ProbePid);
            Assert.True(l.Committed[probe].EndUT < l.Unit.ReaimPlan.Value.RecordedSoiExitUT);
            for (long k = 0; k < Launches; k++)
                Assert.InRange(OffItsOwnLaps(l, probe, k), 0.0, 10.0);
        }

        // catches: what a launch waits or leaves out before the exit taken for time the probe has flown since (an early launch
        // that waits just before the exit): it steps along its orbit as the ship leaves. And one let go before a wait docked at
        // a station at home, which goes on by the live time since the launch, taken back to the loop clock at the arrival, or,
        // when its own recording is short, at that wait.
        [Theory]
        [InlineData("kerbin-duna-orbit", false, true, false, false)]
        [InlineData("kerbin-dres-orbit", false, true, false, false)]
        [InlineData("kerbin-eeloo-orbit", false, true, true, false)]
        [InlineData("kerbin-ground-station-duna-station", false, false, false, false)]
        [InlineData("kerbin-ground-station-duna-station", false, false, false, true)]
        [InlineData("kerbin-ground-station-duna-station", true, false, false, false)]
        [InlineData("kerbin-ground-station-duna-station", true, false, false, true)]
        [InlineData("kerbin-ground-station-duna-station-base", true, false, false, false)]
        public void TheProbeTakesNoStepOnTheWholeWay(string name, bool beforeTheDock, bool atTheMun, bool launchesEarly, bool shortRecording)
        {
            ForgedFlight f = ForgedFlights.Make(world, name);
            List<FlightForge.Piece> parks = f.Pieces.Where(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == "Kerbin" && p.Conic.Ecc < 0.5 && p.EndUT - p.StartUT > 100.0).ToList();
            FlightForge.Piece park = beforeTheDock ? parks.First(p => p.EndUT - p.StartUT > 200.0) : parks.Last();
            double ut = 0.5 * (park.StartUT + park.EndUT);
            List<Recording> line = LandingCompanionTests.LetGo(f, ut);
            LandingCompanionTests.StayInOrbit(f, line, ut + 10.0);
            if (atTheMun)
                PutAtTheMun(line[0]);
            if (shortRecording)
                LandingCompanionTests.Until(line[0], ut + 40.0);
            LoopFlight l = Played(f, false);
            GhostPlaybackLogic.LoopUnit unit = l.Unit;
            Assert.Equal(beforeTheDock, unit.MoonLaunch?.Climb != null);
            Assert.NotNull(unit.ReaimPlan.Value.GoOnAtHome);
            double exitUT = unit.ReaimPlan.Value.RecordedSoiExitUT, fromUT = beforeTheDock ? ut + 60.0 : exitUT - 3.0;
            new ReplayProbe(l);
            Recording probe = PlaybackRows.All[l.Committed.FindIndex(r => r.RecordingId == line[0].RecordingId)];
            bool early = false;
            for (long k = 0; k < Launches; k++)
            {
                early |= unit.PathClock != null && unit.LaunchHoldEngaged && unit.LaunchUTForCycle(k) < unit.PhaseAnchorUT + k * unit.CadenceSeconds - 1.0;
                double leaves = LandingCompanionTests.LiveAt(l, k, exitUT);
                NoStep(unit, probe, k, leaves - 3.0, leaves + 60.0, 1.0);
                NoStep(unit, probe, k, LandingCompanionTests.LiveAt(l, k, fromUT), LandingCompanionTests.LiveAt(l, k, unit.SpanEndUT - 10.0), 600.0);
            }
            Assert.Equal(launchesEarly, early);
        }

        private static void NoStep(GhostPlaybackLogic.LoopUnit unit, Recording probe, long launch, double from, double until, double step)
        {
            double last = double.NaN;
            for (double live = from; live < until; live += step)
            {
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, live, out double loopUT, out _));
                double reads = loopUT + GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(unit, live, loopUT, probe);
                Assert.False(Math.Abs(reads - last - step) > 0.02, FormattableString.Invariant($"launch {launch} at {live - from:F0} s, loop {loopUT:F0}: {reads - last:F2} s in {step:F0} s"));
                last = reads;
            }
        }

        // catches: the exit of a launch that leaves early, while the one before is still under way, taken for that one's end:
        // the probe is a whole way out ahead on its orbit.
        [Fact]
        public void ALaunchThatLeavesBeforeTheLastOneIsThere_FindsItsOwnExit()
        {
            const double day = 21549.425, start = 1000.0, cadence = 19653074.0, span = cadence - 100.0, exitUT = start + 28000.0;
            var plan = new ReaimMissionPlan
            {
                RecordedSoiExitUT = exitUT, RecordedArrivalUT = start + 0.8 * span, LaunchBody = "Kerbin", TargetBody = "Duna",
                GoOnAtHome = new LeftAtHome(new HashSet<string> { "probe" }),
            };
            var unit = new GhostPlaybackLogic.LoopUnit(0, new[] { 0 }, start, start + span, cadence, start + cadence, cadence, null,
                relaunchSchedule: null, reaimPlan: plan, reaimSchedule: null, loiterCuts: null, arrivalHoldSeconds: 0.0,
                arrivalHoldAtUT: double.NaN, arrivalAlignPeriodSeconds: double.NaN, arrivalAmberReason: null,
                launchBodyRotationPeriodSeconds: day, launchHoldEngaged: true, recordedSoiExitUT: exitUT);
            for (long k = 1; k < 5; k++)
            {
                double live = unit.Launches.LaunchUT(k) + 28000.5;
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, live, out double loopUT, out long cycle));
                Assert.Equal(k, cycle);
                Assert.InRange(GhostPlaybackLogic.LeftAtHomeLeadSeconds(unit, live, loopUT, "probe"), -1.0, 1.0);
            }
        }

        // catches: one that burns, comes down or meets something after the ship has left taken off the loop clock, its own
        // recorded times with it; and a map line that goes before its window is over.
        [Fact]
        public void OneThatBurnsLater_KeepsTheLoopClock_AndTheMapKeepsTheOther()
        {
            ForgedFlight f = ForgedFlights.Make(world, "kerbin-duna-orbit");
            FlightForge.Piece park = f.Pieces.First(p => p.Kind == FlightForge.PieceKind.Coast && p.EndUT - p.StartUT > p.Conic.Period);
            double ut = park.EndUT - 1500.0;
            List<Recording> line = LandingCompanionTests.LetGo(f, ut);
            LandingCompanionTests.StayInOrbit(f, line, ut + 10.0);
            LoopFlight l = Played(f, false);
            GhostPlaybackLogic.LoopUnit unit = l.Unit;
            string id = line[0].RecordingId;
            double exitUT = unit.ReaimPlan.Value.RecordedSoiExitUT, arrivalUT = unit.ReaimPlan.Value.RecordedArrivalUT;
            Assert.False(GhostPlaybackLogic.GoesOnAtHome(unit, id, exitUT - 1.0));
            Assert.True(GhostPlaybackLogic.GoesOnAtHome(unit, id, exitUT));
            int probe = l.Committed.FindIndex(r => r.RecordingId == id);
            OrbitSegment on = l.Committed[probe].OrbitSegments.First(o => o.startUT <= arrivalUT && o.endUT > arrivalUT);
            for (long k = 0; k < Launches; k++)
            {
                // No lead yet as the ship leaves, whatever was left out before.
                double leaves = LandingCompanionTests.LiveAt(l, k, exitUT);
                Assert.InRange(Math.Abs(GhostPlaybackLogic.LeftAtHomeLeadSeconds(unit, leaves + 1.0, exitUT + 1.0, id)), 0.0, 0.01);
                double live = LandingCompanionTests.LiveAt(l, k, arrivalUT) - 1.0;
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, live, out double loopUT, out _));
                double lead = GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(probe, live, loopUT, l.Units, l.Committed[probe]);
                double start = on.startUT + (live - loopUT - lead), end = on.endUT + (live - loopUT - lead);
                Assert.Equal(lead != 0.0, GhostPlaybackLogic.TryWidenCoastHoldBounds(probe, on, live, loopUT, l.Units, ref start, ref end, id));
                Assert.True(start <= on.startUT + (live - loopUT) + 0.01 && end >= on.endUT + (live - loopUT) - 0.01);
            }

            // The same probe with an undock of its own after the exit.
            f.Tree.BranchPoints.Add(new BranchPoint { Id = "bp-later", UT = arrivalUT - 100.0, Type = BranchPointType.Undock, ParentRecordingIds = { id } });
            log.Clear();
            l.Build();
            Assert.Null(l.Unit.ReaimPlan.Value.GoOnAtHome);
            Assert.DoesNotContain(log, s => s.Contains("goes on by itself"));
        }
    }
}
