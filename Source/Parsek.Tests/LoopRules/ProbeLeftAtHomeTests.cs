using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
    }
}
