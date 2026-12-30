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
    /// A looped flight that stays in orbit at another planet and is not alone there (OrbitArrivalTurn.Companions.cs):
    /// a probe or a stage let go in orbit turns with the ship at every launch, so the ship crosses the planet's edge
    /// without a jump and the two are drawn where the recording has them. The second ship flies the very path of the
    /// first from its release on.
    /// </summary>
    [Collection("Sequential")]
    public class OrbitCompanyTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public OrbitCompanyTests(ITestOutputHelper output)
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

        private ForgedFlight InOrbitOf(string body)
            => Named("orbit of " + body, FlightForge.Forge(world, ForgedFlights.FromUT, new[]
                { Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit(body, body == "Eve" ? 150e3 : 80e3, 5) }));

        private static ForgedFlight Named(string name, ForgedFlight f)
        {
            f.Name = name;
            return f;
        }

        private static FlightForge.Piece Park(ForgedFlight f, string body)
            => f.Pieces.Last(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == body);

        private LoopFlight Looped(ForgedFlight f)
        {
            f.PutInStore();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = log.Add;
            LoopFlight l = LoopFlight.FromStore(world, f.Name).Loop();
            foreach (string s in log.Where(s => s.Contains("arrival turn") || s.Contains("other ships")))
                output.WriteLine(s);
            foreach (Recording r in l.Committed)
                output.WriteLine(string.Format(IC, "{0} {1:F0}..{2:F0} points {3} [{4}] {5}", r.RecordingId, r.StartUT, r.EndUT, r.Points.Count,
                    string.Join(" ", r.TrackSections.Select(s => s.referenceFrame + "/" + s.environment)), r.TerminalStateValue));
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        private void FliesTogether(LoopFlight l, IEnumerable<double> together)
        {
            ReaimMissionPlan plan = l.Unit.ReaimPlan.Value;
            Assert.True(plan.OrbitArrivalTurnEligible, plan.OrbitArrivalTurnDecline);
            Assert.True(plan.LandsWithItsProbes);
            double apart = LandingCompanionTests.Apart(l, LandingCompanionTests.Shown(l, together), 3);
            AuditResult audit = RuleAudit.Run(l, 3);
            output.WriteLine("apart " + apart.ToString("R", IC) + "\n" + audit.Table());
            Assert.True(apart < 1.0, apart.ToString("R", IC));
            Assert.Empty(Situations.Judge(l, audit));
            Assert.True(audit.Worst(LoopEventKind.Edge) < 100.0, audit.Worst(LoopEventKind.Edge).ToString("R", IC));
        }

        // catches: the ship left on its recorded way in for a probe that stays in orbit there, a jump the size of the planet's
        // space; a probe that keeps its recorded orbit while the ship turns; and the samples of either turned twice or not at all.
        [Theory]
        [InlineData("Duna", 0.5, false)]
        [InlineData("Duna", 0.02, false)]
        [InlineData("Duna", -1.0, false)]
        [InlineData("Duna", -1.0, true)]
        [InlineData("Eve", 0.5, false)]
        [InlineData("Dres", -1.0, false)]
        public void AProbeLetGoInOrbit_TurnsWithTheShip(string body, double at, bool recordedAgainstTheShip)
        {
            ForgedFlight f = InOrbitOf(body);
            FlightForge.Piece park = Park(f, body);
            // -1: while the burn into orbit is still on, so both have samples of their own after it.
            double release = at < 0.0 ? park.StartUT - 10.0 : park.StartUT + at * (park.EndUT - park.StartUT);
            Recording probe = LandingCompanionTests.LetGo(f, release)[0];
            Assert.Equal(at < 0.0, probe.Points.Count > 1);
            if (recordedAgainstTheShip)
                AgainstTheShip(probe, LandingCompanionTests.ShipRows(f)[0]);
            FliesTogether(Looped(f), LandingCompanionTests.Over(release, f.EndUT));
        }

        // The samples as the recorder keeps them close to the ship: offsets from it, and the same moments over the ground.
        private static void AgainstTheShip(Recording probe, Recording ship)
        {
            int s = probe.TrackSections.FindIndex(t => t.frames?.Count > 1);
            TrackSection sec = probe.TrackSections[s];
            sec.referenceFrame = ReferenceFrame.Relative;
            sec.anchorRecordingId = ship.RecordingId;
            sec.bodyFixedFrames = sec.frames;
            sec.frames = sec.bodyFixedFrames.Select(p => { p.latitude = p.longitude = p.altitude = 0.0; return p; }).ToList();
            probe.TrackSections[s] = sec;
            for (int i = 0; i < probe.Points.Count; i++)
                if (sec.frames.Any(p => p.ut == probe.Points[i].ut))
                    probe.Points[i] = sec.frames.First(p => p.ut == probe.Points[i].ut);
        }

        // catches: a stage dropped in orbit that keeps the ship from turning, or that is drawn where it was recorded.
        [Fact]
        public void AStageDroppedInOrbit_IsDrawnWhereTheShipLeftIt()
        {
            ForgedFlight f = InOrbitOf("Duna");
            double release = Park(f, "Duna").StartUT - 10.0;
            Recording stage = LandingCompanionTests.LetGo(f, release)[0];
            stage.IsDebris = true;
            LoopFlight l = Looped(f);
            Assert.True(l.Unit.ReaimPlan.Value.OrbitArrivalTurnEligible, l.Unit.ReaimPlan.Value.OrbitArrivalTurnDecline);
            var probe = new ReplayProbe(l);
            int s = l.Committed.FindIndex(r => r.RecordingId == "mate-0");
            foreach (double ut in LandingCompanionTests.Shown(l, LandingCompanionTests.Over(release, f.EndUT)))
                for (long k = 0; k < 3; k++)
                {
                    double live = LandingCompanionTests.LiveAt(l, k, ut);
                    var shown = new List<ProbeGhost>();
                    probe.DroppedStage(s, live, shown);
                    ProbeGhost dropped = Assert.Single(shown), ship = LandingCompanionTests.Drawn(l, probe, live, false);
                    Assert.True(dropped.Placed && ship.Placed, dropped.Reason + ship.Reason);
                    double apart = (dropped.Pos - ship.Pos).magnitude;
                    Assert.True(apart < 1.0, string.Format(IC, "launch {0} at {1:F0}: {2:F1} m", k, ut, apart));
                }
        }

        // catches: one of these turned with the ship though a part of it cannot turn, and a refusal that does not say which.
        [Theory]
        [InlineData("before the edge", OrbitArrivalTurn.CompanionReleasedBeforeArrival)]
        [InlineData("comes down", OrbitArrivalTurn.CompanionOnTheGround)]
        [InlineData("no samples of its own", OrbitArrivalTurn.CompanionRelativeAnchor)]
        public void OneThatCannotTurn_KeepsTheArrivalAsRecorded(string what, string reason)
        {
            ForgedFlight f = InOrbitOf("Duna");
            FlightForge.Piece way = f.Pieces.First(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == "Duna");
            double release = what == "before the edge" ? way.StartUT - 5000.0 : Park(f, "Duna").StartUT - 10.0;
            List<Recording> ship = LandingCompanionTests.ShipRows(f);
            Recording probe = LandingCompanionTests.LetGo(f, release)[0];
            if (what == "comes down")
            {
                probe.TerminalStateValue = TerminalState.Destroyed;
                probe.EndpointBodyName = "Duna";
            }
            else if (what == "no samples of its own")
            {
                AgainstTheShip(probe, ship[0]);
                int s = probe.TrackSections.FindIndex(t => t.referenceFrame == ReferenceFrame.Relative);
                TrackSection sec = probe.TrackSections[s];
                sec.bodyFixedFrames = null;
                probe.TrackSections[s] = sec;
            }
            ReaimMissionPlan plan = Looped(f).Unit.ReaimPlan.Value;
            Assert.False(plan.OrbitArrivalTurnEligible);
            Assert.Equal(OrbitArrivalTurn.ReasonMemberAtTarget + ":" + reason, plan.OrbitArrivalTurnDecline);
            Assert.False(plan.LandsWithItsProbes);
            Assert.Contains(log, s => s.Contains("orbit-arrival turn not eligible") && s.Contains(":" + reason) && s.Contains(" piece=mate-0 "));
        }

        // catches: the ship of a loop or a supply route under way at the update moved to the turned path, or its times lost.
        // tight: a flight from an orbit round Kerbin that fills its launch window but for half a day, so nothing about its clock
        // tells the two loops apart.
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void ALoopUnderWayAtTheUpdate_TurnsFromItsNextLaunchOn(bool route, bool tight)
        {
            ForgedFlight f = !tight ? InOrbitOf("Duna") : Named("tight", FlightForge.Forge(world, ForgedFlights.FromUT, new[]
            {
                Stop.Orbit("Kerbin", 100e3, 3), Stop.Orbit("Duna", 40e6, 0.9), Stop.Orbit("Duna", 39e6, 0.9),
                Stop.Orbit("Duna", 38e6, 0.9), Stop.Orbit("Duna", 37e6, 0.86),
            }));
            LandingCompanionTests.LetGo(f, f.Pieces.First(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == "Duna").StartUT + 300.0);
            LoopFlight l = Looped(f);
            Mission m = l.Mission;
            m.IsRouteOwned = route;
            m.LoopRules107FromUT = m.LoopAnchorUT + 2e9;
            l.Build();
            Assert.True(l.Unit.EarlierRun != null, "the loop of 1.0.6 is taken for the new one");
            GhostPlaybackLogic.LoopUnit old = l.Unit.EarlierRun.Unit;
            double launchUT = GhostPlaybackLogic.NextLoopLaunchUT(old, l.NowUT);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(old, launchUT + 1.0, out _, out double endUT));
            double loadUT = launchUT + 0.6 * (endUT - launchUT);
            m.LoopRules107FromUT = loadUT;
            l.Build();
            Assert.Equal(endUT, l.Unit.EarlierRun.UntilUT, 2);
            Assert.False(l.Unit.At(loadUT).ReaimPlan.Value.OrbitArrivalTurnEligible);
            Assert.Equal(launchUT, GhostPlaybackLogic.LastLoopLaunchUT(l.Unit.At(loadUT), loadUT), 1);
            Assert.True(l.Unit.At(endUT + 1.0).ReaimPlan.Value.OrbitArrivalTurnEligible);
        }
    }
}
