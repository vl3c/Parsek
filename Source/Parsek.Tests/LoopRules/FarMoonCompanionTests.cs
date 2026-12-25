using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;
using static Parsek.Tests.LoopRules.LandingCompanionTests;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A looped flight to a moon of its target with another ship, or a dropped stage, beside it: made-up flights where
    /// the second one flies the very path of the first from its release on. Wherever the two are recorded at one place
    /// they must be drawn at one place at every launch, whichever body they go round, and a landing must come down on its
    /// recorded ground.
    /// </summary>
    [Collection("Sequential")]
    public class FarMoonCompanionTests : IDisposable
    {
        private const int Launches = 4;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly Stop Pad = Stop.Ground("Kerbin", -0.0972, -74.5577);

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public FarMoonCompanionTests(ITestOutputHelper output)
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

        // Pad, 0.4 of a lap round Jool, three laps round the moon, and down.
        private ForgedFlight Down(string moon, double height, params Stop[] then)
        {
            var stops = new List<Stop> { Pad, Stop.Orbit("Jool", 200e6, 0.4), Stop.Orbit(moon, height, 3), Stop.Ground(moon, waitSeconds: 3600.0) };
            stops.AddRange(then);
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops.ToArray());
            f.Name = "down on " + moon;
            return f;
        }

        // The coast on the parking orbit round a body, the one after the way in.
        private static FlightForge.Piece Park(ForgedFlight f, string body)
            => f.Pieces.Where(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == body).Skip(1).First();

        private LoopFlight Looped(ForgedFlight f)
        {
            f.PutInStore();
            var log = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            LoopFlight l = LoopFlight.FromStore(world, f.Name).Loop();
            foreach (string s in log.Where(s => s.Contains("landing turn") || s.Contains("other ships") || s.Contains("parking orbit")))
                output.WriteLine(s);
            foreach (Recording r in l.Committed)
                output.WriteLine(string.Format(IC, "{0} {1:F0}..{2:F0} [{3}] [{4}] {5} parent={6}", r.RecordingId, r.StartUT, r.EndUT,
                    string.Join(" ", r.OrbitSegments.Select(s => s.bodyName)), string.Join(" ", r.TrackSections.Select(s => s.environment)),
                    r.TerminalStateValue, r.LoopSyncParentIdx));
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.True(l.Unit.ReaimPlan.Value.LandingTurnEligible, l.Unit.ReaimPlan.Value.LandingTurnDecline);
            return l;
        }

        private void KeepsTheRules(LoopFlight l, int landings, string moon)
        {
            AuditResult audit = RuleAudit.Run(l, Launches);
            List<RuleBreak> broken = Situations.Judge(l, audit);
            // One launch in some comes in to Jool from the far side of what these two can be reached on, and laps recorded
            // round Jool are all flown (FarMoonArrivalTests). What is asked here is that every ship keeps to the flight then too.
            if (moon == "Bop" || moon == "Pol")
                broken.RemoveAll(b => b.Rule == LoopRule.EdgeWait || b.Rule == LoopRule.Wait || b.Rule == LoopRule.EdgeJump && b.What.StartsWith("into Jool"));
            Assert.True(broken.Count == 0, string.Join("\n", broken) + "\n" + audit.Table());
            double ground = OffTheGround(l, Launches, out int landed);
            Assert.Equal(landings, landed);
            Assert.True(ground < 1.0, ground.ToString("R", IC));
        }

        /// <summary>A probe let go round the planet or round the moon stays there; the ship lands on the moon.</summary>
        [Theory]
        [InlineData("Laythe", 60e3, "Jool")]
        [InlineData("Laythe", 60e3, "Laythe")]
        [InlineData("Vall", 40e3, "Jool")]
        [InlineData("Tylo", 40e3, "Tylo")]
        [InlineData("Bop", 40e3, "Jool")]
        [InlineData("Bop", 40e3, "Bop")]
        public void AProbeLetGoInOrbit_FliesWithTheShip_AndTheShipLands(string moon, double height, string at)
        {
            ForgedFlight f = Down(moon, height);
            FlightForge.Piece park = Park(f, at);
            double release = park.StartUT + 0.3 * (park.EndUT - park.StartUT);
            StayInOrbit(f, LetGo(f, release), park.EndUT - 60.0);
            LoopFlight l = Looped(f);
            double apart = Apart(l, Shown(l, Over(release, park.EndUT - 60.0)), Launches);
            Assert.True(apart < 1.0, apart.ToString("R", IC));
            KeepsTheRules(l, 1, moon);
        }

        /// <summary>The ship stays round the moon, the lander goes down.</summary>
        [Theory]
        [InlineData("Laythe", 60e3)]
        [InlineData("Tylo", 40e3)]
        [InlineData("Bop", 40e3)]
        public void ALanderThatLeavesTheShipInOrbit_Lands(string moon, double height)
        {
            ForgedFlight f = Down(moon, height);
            FlightForge.Piece park = Park(f, moon);
            double release = park.StartUT + 0.9 * (park.EndUT - park.StartUT);
            List<Recording> ship = ShipRows(f);
            LetGo(f, release);
            StayInOrbit(f, ship, park.EndUT - 60.0);
            LoopFlight l = Looped(f);
            double apart = Apart(l, Shown(l, Over(release, park.EndUT - 60.0)), Launches);
            Assert.True(apart < 1.0, apart.ToString("R", IC));
            KeepsTheRules(l, 1, moon);
        }

        /// <summary>The player takes the lander out of a running loop and puts it back in. The ship that stays in orbit turns
        /// with the path, one that lands with the moon's ground, so nothing worked out for the one may be shown for
        /// the other.</summary>
        [Theory]
        [InlineData("Bop", 40e3)]
        [InlineData("Pol", 20e3)]
        public void ALanderPutBackIntoTheLoop_IsDrawnBesideItsShip(string moon, double height)
        {
            ForgedFlight f = Down(moon, height);
            FlightForge.Piece park = Park(f, moon);
            double release = park.StartUT + 0.9 * (park.EndUT - park.StartUT);
            List<Recording> ship = ShipRows(f);
            LetGo(f, release);
            StayInOrbit(f, ship, park.EndUT - 60.0);
            f.PutInStore();
            LoopFlight without = LoopFlight.FromStore(world, f.Name).Loop(m => m.ExcludedIntervalKeys.Add("mate-0")),
                with = LoopFlight.FromStore(world, f.Name).Loop();
            Assert.Equal(0.0, ((MoonArrivalAim)without.Unit.ReaimPlan.Value.MoonAim).MoonExtraDegrees(30.0));
            Assert.NotEqual(0.0, ((MoonArrivalAim)with.Unit.ReaimPlan.Value.MoonAim).MoonExtraDegrees(30.0));
            // What a window is remembered by, for the same recording under the two.
            var arrives = with.Committed.First(r => r.OrbitSegments.Any(s => s.bodyName == "Sun")).OrbitSegments;
            Assert.NotEqual(
                ReaimWindowDigest.Compute(arrives, without.Unit.ReaimPlan.Value, with.Unit.ReaimSchedule.Value),
                ReaimWindowDigest.Compute(arrives, with.Unit.ReaimPlan.Value, with.Unit.ReaimSchedule.Value));

            IEnumerable<double> at = Shown(with, Over(release, park.EndUT - 60.0));
            var probe = new ReplayProbe(without);
            for (long k = 0; k < Launches; k++)
                Drawn(without, probe, LiveAt(without, k, at.First()), false);
            double apart = Apart(with, at, Launches);
            Assert.True(apart < 1.0, apart.ToString("R", IC));
        }

        /// <summary>The lander comes back up and docks with its ship.</summary>
        [Theory]
        [InlineData("Laythe", 60e3)]
        [InlineData("Vall", 40e3)]
        [InlineData("Pol", 20e3)]
        public void ALanderThatComesBackUpAndDocks_KeepsTheRules(string moon, double height)
        {
            ForgedFlight f = Down(moon, height, Stop.Orbit(moon, height, 3));
            FlightForge.Piece park = Park(f, moon);
            double release = park.StartUT + 0.9 * (park.EndUT - park.StartUT);
            List<Recording> ship = ShipRows(f), lander = LetGo(f, release);
            StayInOrbit(f, ship, park.EndUT - 60.0);
            Dock(f, ship.Last(r => f.Tree.Recordings.ContainsKey(r.RecordingId)), lander, f.EndUT - 1200.0);
            LoopFlight l = Looped(f);
            double apart = Apart(l, Shown(l, Over(release, park.EndUT - 60.0)), Launches);
            Assert.True(apart < 1.0, apart.ToString("R", IC));
            KeepsTheRules(l, 0, moon);
        }

        /// <summary>A stage dropped round the planet or round the moon goes on where the ship left it.</summary>
        [Theory]
        [InlineData("Laythe", 60e3, "Jool")]
        [InlineData("Laythe", 60e3, "Laythe")]
        [InlineData("Tylo", 40e3, "Jool")]
        [InlineData("Vall", 40e3, "Vall")]
        [InlineData("Bop", 40e3, "Jool")]
        [InlineData("Pol", 20e3, "Pol")]
        public void AStageDroppedInOrbit_IsDrawnWhereTheShipLeftIt(string moon, double height, string at)
        {
            ForgedFlight f = Down(moon, height);
            FlightForge.Piece park = Park(f, at);
            double release = park.StartUT + 0.3 * (park.EndUT - park.StartUT);
            List<Recording> stage = LetGo(f, release);
            StayInOrbit(f, stage, park.EndUT - 60.0);
            foreach (Recording r in stage)
                r.IsDebris = true;
            LoopFlight l = Looped(f);
            var probe = new ReplayProbe(l);
            int s = l.Committed.FindIndex(r => r.RecordingId == "mate-0");
            foreach (double ut in Shown(l, Over(release, park.EndUT - 60.0)))
                for (long k = 0; k < Launches; k++)
                {
                    double live = LiveAt(l, k, ut);
                    var shown = new List<ProbeGhost>();
                    probe.DroppedStage(s, live, shown);
                    ProbeGhost dropped = Assert.Single(shown), ship = Drawn(l, probe, live, false);
                    Assert.True(dropped.Placed && ship.Placed, dropped.Reason + ship.Reason);
                    double apart = (dropped.Pos - ship.Pos).magnitude;
                    Assert.True(apart < 1.0, string.Format(IC, "launch {0} at {1:F0}: {2:F1} m", k, ut, apart));
                }
            KeepsTheRules(l, 1, moon);
        }
    }
}
