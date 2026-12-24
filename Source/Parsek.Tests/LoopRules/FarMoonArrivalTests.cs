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
    /// A looped flight round the Sun that ends at a moon of its target (OrbitArrivalTurn.MoonArrival.cs), recorded
    /// and made up: at every launch the moon stands where the ship comes to it, nothing waits at the planet's edge,
    /// and a landing comes down on its recorded ground.
    /// </summary>
    [Collection("Sequential")]
    public class FarMoonArrivalTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public FarMoonArrivalTests(ITestOutputHelper output)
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

        private T Said<T>(Func<T> build)
        {
            var log = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            T made = build();
            foreach (string s in log.Where(s => s.Contains("landing turn") || s.Contains("ARRIVAL HOLD") || s.Contains("landing place") || s.Contains("RESERVED") || s.Contains("aimed")))
                output.WriteLine(s);
            return made;
        }

        private LoopFlight Looped(string name, params Stop[] stops)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.Name = name;
            f.PutInStore();
            LoopFlight l = Said(() => LoopFlight.FromStore(world, f.Name).Loop());
            foreach (Recording r in l.Committed)
                output.WriteLine(string.Format(IC, "{0} {1:F0}..{2:F0} [{3}] [{4}] {5}", r.RecordingId, r.StartUT, r.EndUT,
                    string.Join(" ", r.OrbitSegments.Select(s => s.bodyName)), string.Join(" ", r.TrackSections.Select(s => s.environment)), r.TerminalStateValue));
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        // edgeWaits: the launches that cannot arrive as much later as the moon is short of its place, which wait for it
        // at the planet's edge.
        private AuditResult Meets(LoopFlight l, string moon, int edgeWaits = 0, string passes = null, bool longPark = false)
        {
            Assert.True(l.Unit.IsReaim);
            ReaimMissionPlan plan = l.Unit.ReaimPlan.Value;
            AuditResult audit = Said(() => RuleAudit.Run(l));
            output.WriteLine(audit.Table());
            Assert.True(plan.LandingTurnEligible, plan.LandingTurnDecline);
            Assert.Equal(moon, plan.ArrivalMoon);
            Assert.Equal(edgeWaits, audit.Launches.Count(a => a.Waits.Any(w => w.Where == WaitWhere.Edge && !w.Leaving && w.Seconds > 10.0)));
            List<RuleBreak> broken = Situations.Judge(l, audit);
            broken.RemoveAll(b => edgeWaits > 0 && b.Rule == LoopRule.EdgeWait
                || b.Rule == LoopRule.EdgeJump && passes != null && b.What.StartsWith("out of " + passes)
                || b.Rule == LoopRule.Wait && longPark);
            Assert.True(broken.Count == 0, string.Join("\n", broken));
            EdgesMeet(audit, plan.TargetBody, moon);
            return audit;
        }

        // Read straight off the edges: Situations.Judge forgives a jump where the path turns a sharp corner.
        private static void EdgesMeet(AuditResult audit, params string[] bodies)
        {
            foreach (AuditRow r in audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Edge && bodies.Contains(r.Event.Body)))
                Assert.True(r.SphereFraction < 0.01, r.Event.Name + " misses by " + r.MissMeters.ToString("F0", IC) + " m");
        }

        // Some launches come in to the planet from a side their ships cannot reach the moon on. Those take another turn
        // whose path leads to it, not the turn of their landing ground with a jump to it at the planet's edge.
        [Theory]
        [InlineData("duna-ike-recorded", "Duna", "Ike")]
        [InlineData("jool-bop-recorded", "Jool", "Bop")]
        [InlineData("jool-pol-recorded", "Jool", "Pol")]
        public void TwelveLaunches_MeetThePlanetAndTheMoon(string fixture, string planet, string moon)
        {
            AuditResult audit = Said(() => RuleAudit.Run(LoopFlight.Fixture(world, fixture).Loop(), 12));
            output.WriteLine(audit.Table());
            EdgesMeet(audit, planet, moon);
        }

        [Theory]
        [InlineData("jool-laythe-recorded", "Laythe")]
        [InlineData("jool-vall-recorded", "Vall")]
        [InlineData("jool-tylo-recorded", "Tylo")]
        public void ARecordedFlight_MeetsItsMoonAtEveryLaunch(string fixture, string moon)
            => Meets(Said(() => LoopFlight.Fixture(world, fixture).Loop()), moon);

        [Theory]
        [InlineData("duna-ike-recorded", "Ike", null)]
        [InlineData("jool-bop-recorded", "Bop", null)]
        [InlineData("jool-pol-recorded", "Pol", null)]
        [InlineData("eve-gilly-recorded", "Gilly", "Mun")] // it also passes the Mun on its way out
        public void ARecordedFlight_ToAMoonOnAnUnevenOrbit_IsAimedAtItAtEveryLaunch(string fixture, string moon, string passes)
        {
            LoopFlight l = Said(() => LoopFlight.Fixture(world, fixture).Loop());
            Meets(l, moon, 0, passes);
            Assert.NotNull(l.Unit.ReaimPlan.Value.MoonAim);
        }

        // The two flights are as long as each other, some days shorter than three windows. A lap of Laythe fits into what is
        // left before the next launch, a lap of Pol does not.
        [Theory]
        [InlineData("Laythe", 3.0)]
        [InlineData("Pol", 4.0)]
        public void AFlightWithNoRoomToWaitForItsMoon_LeavesAtFewerWindows(string moon, double windows)
        {
            LoopFlight l = Looped("room " + moon, Pad, Stop.Orbit(moon, 60e3, 2));
            Assert.Equal(windows, l.Unit.CadenceSeconds / l.Unit.ReaimSchedule.Value.SynodicPeriodSeconds, 6);
        }

        private static readonly Stop Pad = Stop.Ground("Kerbin", -0.0972, -74.5577);

        [Theory]
        [InlineData("Jool", 200e6, 0.4, "Laythe", 60e3, false)]
        [InlineData("Jool", 200e6, 2.0, "Tylo", 40e3, false)]
        [InlineData("Jool", 200e6, 0.4, "Laythe", 60e3, true)]
        [InlineData("Jool", 200e6, 0.4, "Vall", 40e3, true)]
        [InlineData("Jool", 200e6, 0.4, "Tylo", 40e3, true)]
        [InlineData("Jool", 0.0, 0.0, "Tylo", 40e3, false)]
        [InlineData("Jool", 0.0, 0.0, "Tylo", 40e3, true)]
        [InlineData("Jool", 0.0, 0.0, "Laythe", 60e3, true)]
        [InlineData("Duna", 0.0, 0.0, "Ike", 30e3, false)]
        [InlineData("Duna", 0.0, 0.0, "Ike", 30e3, true)]
        [InlineData("Duna", 500e3, 1.0, "Ike", 30e3, true)]
        [InlineData("Eve", 0.0, 0.0, "Gilly", 20e3, false, 2)]
        [InlineData("Eve", 200e3, 1.0, "Gilly", 20e3, false, 2)]
        [InlineData("Jool", 0.0, 0.0, "Bop", 40e3, false)]
        [InlineData("Jool", 0.0, 0.0, "Bop", 40e3, true)]
        [InlineData("Jool", 200e6, 0.4, "Pol", 20e3, false, 1, true)] // the laps at Jool are all flown
        [InlineData("Jool", 0.0, 0.0, "Pol", 20e3, true)]
        public void AMadeUpFlight_MeetsItsMoonAtEveryLaunch(string planet, double park, double laps, string moon, double height, bool lands, int edgeWaits = 0, bool longPark = false)
        {
            var stops = new List<Stop> { Pad };
            if (laps > 0.0) stops.Add(Stop.Orbit(planet, park, laps));
            stops.Add(Stop.Orbit(moon, height, 2));
            if (lands) stops.Add(Stop.Ground(moon));
            LoopFlight l = Looped("to " + moon, stops.ToArray());
            AuditResult audit = Meets(l, moon, edgeWaits, longPark: longPark);
            if (lands)
                Assert.True(audit.Of(LoopEventKind.Landing).Count() == 5 && audit.Worst(LoopEventKind.Landing) < 1.0);
        }

        // Gilly turns under its ships by itself: once every 7.8 hours, and goes round Eve once in 108.
        [Theory]
        [InlineData(0.0, 20e3, 2.0, 2)]
        [InlineData(0.0, 20e3, 0.4, 2)]
        [InlineData(0.0, 0.0, 0.0, 2)] // no orbit there: straight down under power
        [InlineData(200e3, 20e3, 1.0, 2)]
        public void ALandingOnAMoonThatTurnsByItself_FindsItsPlaceUnderIt(double park, double height, double laps, int edgeWaits)
        {
            var stops = new List<Stop> { Pad };
            if (park > 0.0) stops.Add(Stop.Orbit("Eve", park, 1.0));
            if (height > 0.0) stops.Add(Stop.Orbit("Gilly", height, laps));
            stops.Add(Stop.Ground("Gilly"));
            AuditResult audit = Meets(Looped("down to Gilly", stops.ToArray()), "Gilly", edgeWaits);
            Assert.True(audit.Of(LoopEventKind.Landing).Count() == 5 && audit.Worst(LoopEventKind.Landing) < 1.0);
        }

        // These arrive up to a lap of the moon later than recorded, and the path of some bends out of its plane that late.
        // catches: a bend after the recorded arrival, which cannot be drawn there: the launch lost its whole new path and
        // jumped up to 24 million km at the planet's edge. edgeWaits: the launches that come in from the far side.
        [Theory]
        [InlineData("Gilly", 20e3, 15, 1)]
        [InlineData("Minmus", 30e3, 10, 0)]
        public void ALaunchThatArrivesLater_BendsBeforeTheRecordedArrival(string moon, double height, int launches, int edgeWaits)
        {
            LoopFlight l = Looped("from Duna", Stop.Orbit("Duna", 200e3), Stop.Orbit(moon, height, 2.0), Stop.Ground(moon));
            AuditResult audit = Launched(l, launches, out List<string> log);
            Assert.DoesNotContain(log, s => s.Contains("why=no-path") || s.Contains("replace returned empty"));
            string planet = l.Unit.ReaimPlan.Value.TargetBody;
            List<AuditRow> apart = audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Edge
                && (r.Event.Body == planet || r.Event.Body == moon) && r.SphereFraction > 0.01).ToList();
            Assert.Equal(edgeWaits, apart.Count);
            Assert.All(apart, r => Assert.InRange(r.SphereFraction, 0.0, 10.0));
        }

        // catches: a launch that gets no new path round the Sun and comes down beside its landing place, up to 134 degrees
        // round the moon: its clock waits for the moon only, and the jump is where the way down starts.
        [Theory]
        [InlineData("Gilly", 20e3)]
        [InlineData("Minmus", 30e3)]
        public void ALaunchWithNoNewPath_ComesDownOnItsPlaceToo(string moon, double height)
        {
            LoopFlight l = Looped("from Duna", Stop.Orbit("Duna", 200e3), Stop.Orbit(moon, height, 2.0), Stop.Ground(moon));
            ITransferSolver solver = ReaimTransferSynthesizer.TransferSolver;
            try
            {
                ReaimTransferSynthesizer.TransferSolver = new NoPath();
                Launched(l, 5, out List<string> log);
                Assert.Contains(log, s => s.Contains("why=no-path"));
            }
            finally
            {
                ReaimTransferSynthesizer.TransferSolver = solver;
            }
        }

        private AuditResult Launched(LoopFlight l, int launches, out List<string> log)
        {
            ParsekLog.TestSinkForTesting = (log = new List<string>()).Add;
            AuditResult audit = RuleAudit.Run(l, launches);
            output.WriteLine(audit.Table());
            Assert.All(audit.Launches, a => Assert.InRange(a.WorstJumpMeters, 0.0, 100.0));
            return audit;
        }

        private sealed class NoPath : ITransferSolver
        {
            public bool Solve(double mu, Vector3d r1, Vector3d r2, double tofSeconds, bool prograde, Vector3d planeNormal,
                out Vector3d v1, out Vector3d v2)
            {
                v1 = v2 = Vector3d.zero;
                return false;
            }
        }

        // Minmus turns 27 times on its way round Kerbin.
        [Theory]
        [InlineData("Duna", 1)]
        [InlineData("Eve", 2)]
        public void ALandingOnMinmus_FromAnotherPlanet_FindsItsPlaceUnderIt(string from, int edgeWaits)
        {
            AuditResult audit = Meets(
                Looped("home to Minmus", Stop.Orbit(from, 200e3), Stop.Orbit("Minmus", 30e3, 2.0), Stop.Ground("Minmus")), "Minmus", edgeWaits);
            Assert.True(audit.Of(LoopEventKind.Landing).Count() == 5 && audit.Worst(LoopEventKind.Landing) < 1.0);
        }
    }
}
