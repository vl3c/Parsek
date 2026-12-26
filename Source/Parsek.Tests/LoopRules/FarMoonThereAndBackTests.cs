using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Loops from home to a station or a base at a moon of another planet and home again, and from such a base to home and back:
    /// every launch aims both its way to the moon and its way back from it (docs/dev/route-and-loop-rules.md, "A flight that comes
    /// home").
    /// </summary>
    [Collection("Sequential")]
    public class FarMoonThereAndBackTests : IDisposable
    {
        private const double KerbinDay = 21600.0;

        private readonly ITestOutputHelper output;

        public FarMoonThereAndBackTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
        }

        // A station without a tilt asked for stands in the plane the ship comes in on.
        private static Stop There(string body, double altitude, double tilt = double.NaN)
            => altitude > 0.0 ? Stop.Station("There", body, altitude, tilt) : Stop.AtBase("There", body);

        private void MeetsEverything(int launches, double longestDays, params Stop[] stops)
        {
            using LoopWorld world = LoopWorld.Stock();
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            made.Name = "there and back";
            LoopFlight f = ForgedFlights.Play(world, made, false);
            Assert.True(f.Refusal == null, f.Refusal);
            // Another ship leaves at the windows a ship is still away.
            var leaves = new List<double>();
            for (int ship = 0; ship < f.Ships; ship++)
            {
                AuditResult audit = RuleAudit.Run(ship == 0 ? f : f.FurtherShip(ship), launches);
                string said = "ship " + ship.ToString(CultureInfo.InvariantCulture) + "\n" + audit.Table();
                output.WriteLine(said);
                Assert.Equal(launches, audit.Launches.Count);
                Assert.True(audit.Rows.All(r => r.Reason == null), said);
                Assert.True(audit.WorstEdgeFraction < 1e-4 && audit.WorstJump < 100.0, said);
                Assert.True(audit.Rows.All(r => r.Event.Kind != LoopEventKind.Edge || r.CornerDeg < 45.0), said);
                Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0, said);
                leaves.AddRange(audit.Launches.Select(l => l.LaunchUT));
            }
            leaves.Sort();
            double longest = leaves.Zip(leaves.Skip(1), (a, b) => b - a).Max();
            Assert.True(longest < longestDays * KerbinDay, "a launch " + (longest / KerbinDay).ToString("F0", CultureInfo.InvariantCulture) + " days after the one before");
        }

        // catches: the way to the moon and the way back turned with the moon but not aimed: the ship jumped by up to 1.8 Mm where it
        // came in at the moon and docked up to 1,400 km from the station.
        [Theory]
        [InlineData("Ike", 100e3, 2000.0)]
        [InlineData("Gilly", 25e3, 3600.0)]
        [InlineData("Laythe", 200e3, 700.0)]
        [InlineData("Tylo", 200e3, 700.0)]
        [InlineData("Pol", 50e3, 700.0)]
        [InlineData("Ike", 0.0, 2000.0)]
        [InlineData("Tylo", 0.0, 1200.0)]
        [InlineData("Vall", 0.0, 1200.0)]
        public void FromHome_AndHomeAgain(string body, double altitude, double longestDays)
        {
            MeetsEverything(3, longestDays, Stop.Ground("Kerbin"), There(body, altitude), Stop.Ground("Kerbin"));
        }

        // catches: a station whose orbit is tilted more than some half a degree refused, for the moon comes back into place about
        // Duna's pole and the station about its own axis.
        [Theory]
        [InlineData("Ike", 100e3, 3.0, 3000.0)]
        [InlineData("Ike", 100e3, 30.0, 5000.0)]
        [InlineData("Vall", 100e3, 10.0, 3900.0)]
        public void FromHome_ToATiltedStation_AndHomeAgain(string body, double altitude, double tilt, double longestDays)
        {
            MeetsEverything(3, longestDays, Stop.Ground("Kerbin"), There(body, altitude, tilt), Stop.Ground("Kerbin"));
        }

        // catches: only the last stay at the moon turned about the station's axis, so that the ship jumped by up to 190 km as it
        // left the station the first time.
        [Theory]
        [InlineData("Ike", 12.0, "Duna", 800e3, 2)]
        [InlineData("Ike", 0.0, "Duna", 500e3, 2)]
        [InlineData("Vall", 20.0, "Jool", 20e6, 1)]
        public void TwiceToATiltedStation_AndHomeAgain(string body, double tilt, string planet, double between, int launchesEach)
        {
            MeetsEverything(launchesEach, 9000.0, Stop.Ground("Kerbin"), There(body, 100e3, tilt), Stop.Orbit(planet, between, 1.0),
                Stop.Again("There"), Stop.Ground("Kerbin"));
        }

        // catches: a probe the ship left round Duna, or round Ike, swung about the axis of the station at Ike while the ship is
        // there: it jumped by 404 km round Duna as the ship came to Ike and back as it left, and by 31 km round Ike.
        [Theory]
        [InlineData("Duna")]
        [InlineData("Ike")]
        public void AProbeLeftOnTheWay_KeepsItsOrbit_WhileTheShipIsAtTheTiltedStation(string left)
        {
            using LoopWorld world = LoopWorld.Stock();
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Kerbin"), Stop.Orbit("Duna", 500e3, 2.0),
                Stop.Orbit("Ike", 50e3, 2.0), There("Ike", 100e3, 30.0), Stop.Ground("Kerbin"));
            f.Name = "a probe left";
            f.AddStationsTo(world);
            f.PutInStore();
            var orbits = f.Committed.SelectMany(r => r.OrbitSegments).OrderBy(s => s.startUT).ToList();
            OrbitSegment on = orbits.First(s => s.bodyName == left && s.eccentricity < 0.2);
            double partsUT = on.startUT + 0.3 * (on.endUT - on.startUT), toIkeUT = orbits.First(s => s.bodyName == "Ike").startUT;
            double fromIkeUT = orbits.Last(s => s.bodyName == "Ike").endUT, homeUT = orbits.Last(s => s.bodyName == "Duna").endUT;
            ProbeLetGo.Add(world, f, partsUT, 10.0, (p, v, mu) => v * 1.0001, homeUT + 1e5 - partsUT);
            var excluded = f.AsLoopMission().ExcludedIntervalKeys;
            LoopFlight l = LoopFlight.FromStore(world, "a probe left").Loop(m => m.ExcludedIntervalKeys.UnionWith(excluded));
            Assert.True(l.Refusal == null, l.Refusal);
            int member = l.Committed.FindIndex(r => r.RecordingId == "probe");
            Assert.Contains(member, l.Unit.MemberIndices);
            var probe = new ReplayProbe(l);
            var at = new List<ProbeGhost>();
            // The probe as the launch draws it, null while it does not.
            ProbeGhost? Ghost(long cycle, double live, bool placed)
            {
                at.Clear();
                probe.Member(member, live, at, placed ? cycle : (long?)null);
                return at.Where(g => g.Cycle == cycle).Select(g => (ProbeGhost?)g).FirstOrDefault();
            }
            int seen = 0;
            foreach (LaunchTable.Launch launch in LaunchTable.First(l.Unit, 3))
            {
                // Its clock runs on from the parting to its end, so one look at it says when each edge is.
                const double Look = 1e6;
                double shown = launch.UT;
                while (shown < launch.EndUT && Ghost(launch.Cycle, shown, false) == null)
                    shown += Look;
                Assert.True(shown < launch.EndUT, "launch " + launch.Cycle + " shows no probe");
                double replays = Ghost(launch.Cycle, shown, false).Value.ReplayUT;
                foreach (double edgeUT in new[] { toIkeUT, fromIkeUT }.Where(ut => ut > partsUT))
                {
                    double before = shown + edgeUT - replays - 1000.0, after = before + 2000.0;
                    Assert.True(Ghost(launch.Cycle, before, false)?.ReplayUT < edgeUT && Ghost(launch.Cycle, after, false)?.ReplayUT >= edgeUT,
                        "launch " + launch.Cycle + " does not show the probe on both sides of " + edgeUT.ToString("F0", CultureInfo.InvariantCulture));
                    while (after - before > 0.01)
                    {
                        double middle = 0.5 * (before + after);
                        if (Ghost(launch.Cycle, middle, false).Value.ReplayUT < edgeUT)
                            before = middle;
                        else
                            after = middle;
                    }
                    ProbeGhost was = Ghost(launch.Cycle, before, true).Value, then = Ghost(launch.Cycle, after, true).Value;
                    Assert.True(was.Placed && then.Placed, was.Reason + then.Reason);
                    double jump = (then.Pos - was.Pos).magnitude;
                    output.WriteLine("launch " + launch.Cycle + " at " + edgeUT.ToString("F0", CultureInfo.InvariantCulture) + " round " + was.Body + ": " + jump.ToString("F1", CultureInfo.InvariantCulture) + " m");
                    Assert.InRange(jump, 0.0, 100.0);
                    seen++;
                }
            }
            Assert.Equal(left == "Ike" ? 3 : 6, seen);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(100e3)]
        public void FromIke_AndBackToIt(double altitude)
        {
            Stop start = altitude > 0.0 ? There("Ike", altitude) : Stop.Ground("Ike");
            MeetsEverything(3, 5000.0, start, Stop.Ground("Kerbin"), There("Ike", altitude));
        }
    }
}
