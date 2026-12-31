using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A made-up flight a lane flies comes out the same on every machine. The lane's times are worked out on one (mono) and flown
    /// on another (Windows), whose last digits differ; where the search for the flight's times hangs on them, the game flies another
    /// flight than the lane waits for (FFL-101, 2026-12-25: 670 s apart). Here a rounding error is put on every edge place, and on
    /// the place a ship meets a station that already flies. A second or so is left over there (PP-137, 2026-12-29_0353: 1.1 s), so a
    /// lane pins such a dock to a few seconds.
    /// </summary>
    [Collection("Sequential")]
    public class ForgedFlightSteadyTests : IDisposable
    {
        private static readonly Regex Injected = new Regex("^injectedRecordings\\s*=\\s*\"forged-([^\"]+)\"", RegexOptions.Multiline);

        public ForgedFlightSteadyTests() { LoopFlight.ResetProduct(); }

        public void Dispose()
        {
            ForgeTransfer.ShakeForTesting = 0.0;
            LoopFlight.ResetProduct();
            LoopFlight.ForgetSearches();
        }

        /// <summary>The flights the committed lanes fly, with stock planets, 2.5 times larger ones and JNSQ's.</summary>
        public static IEnumerable<object[]> Flown()
        {
            string lanes = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "harness", "scenarios"));
            return Directory.GetFiles(lanes, "*.toml")
                .SelectMany(f => Injected.Matches(File.ReadAllText(f)).Cast<Match>().Select(m => m.Groups[1].Value))
                .Distinct().Where(n => ForgedFlights.Names.Contains(n) || ForgedSave.IsRescaled(ForgedSave.Prefix + n)).OrderBy(n => n, StringComparer.Ordinal).Select(n => new object[] { n });
        }

        [Theory]
        [MemberData(nameof(Flown))]
        public void ARoundingErrorChangesNoFlight(string name)
        {
            using LoopWorld world = ForgedSave.World(ForgedSave.Prefix + name);
            List<double> Flight(double shake)
            {
                ForgeTransfer.ShakeForTesting = shake;
                ForgedFlight f = ForgedSave.Flight(ForgedSave.Prefix + name, world);
                return f.Itinerary.Select(e => e.UT).Concat(new[] { f.EndUT }).ToList();
            }
            List<double> flown = Flight(0.0);
            foreach (double shake in new[] { 1e-14, -1e-14 })
            {
                List<double> shaken = Flight(shake);
                Assert.Equal(flown.Count, shaken.Count);
                for (int i = 0; i < flown.Count; i++)
                    Assert.InRange(shaken[i] - flown[i], -2.0, 2.0);
            }
        }

        // The same for the plan made of the flight: where nothing but the last digits tells two ways to fly a launch apart, the game
        // takes another one than the lane waits for, and may take another after a load (FFL-102, 2026-12-26_0050: the place on the
        // way to the Mun where the coast is aimed, at 2.86e-7 or 2.90e-7 m/s; 3,147 s apart at the Mun's edge).
        [Theory]
        [MemberData(nameof(Planned))]
        public void ARoundingErrorChangesNoLaunch(string name)
        {
            List<double> plan = Plan(name, 0.0);
            foreach (double shake in new[] { 1e-14, -1e-14 })
            {
                List<double> shaken = Plan(name, shake);
                Assert.Equal(plan.Count, shaken.Count);
                for (int i = 0; i < plan.Count; i++)
                    Assert.InRange(shaken[i] - plan[i], -2.0, 2.0);
            }
        }

        // Without two whose plan alone takes 4 to 6 s: three of it are over the time a test may take. Both held on 2026-12-26.
        public static IEnumerable<object[]> Planned()
            => Flown().Where(row => !new[] { "moho-eeloo-landing", "minmus-station-bop-station" }.Contains((string)row[0]));

        // When the first launches leave, and where and by how much each changes its clock.
        private static List<double> Plan(string name, double shake)
        {
            LoopFlight.ResetProduct();
            LoopFlight.ForgetSearches();
            using (LoopWorld world = ForgedSave.World(ForgedSave.Prefix + name))
            {
                ForgeTransfer.ShakeForTesting = shake;
                GhostPlaybackLogic.LoopUnit unit = ForgedFlights.Play(world, ForgedSave.Flight(ForgedSave.Prefix + name, world), false).Unit;
                var plan = new List<double>();
                for (long launch = 0; launch < 2; launch++)
                {
                    double at = unit.LaunchUTForCycle(launch);
                    if (unit.RelaunchSchedule != null && !unit.RelaunchSchedule.TryGetLaunchUT(launch, out at))
                        break;
                    plan.Add(at);
                    if (!unit.Launches.TryGetActiveTiming(at + 1.0, out _, out LaunchTimingEntry timing))
                        continue;
                    foreach (GhostPlaybackLogic.LoopCut cut in timing.Cuts ?? new GhostPlaybackLogic.LoopCut[0])
                        plan.AddRange(new[] { cut.StartUT, cut.LengthSeconds });
                    foreach (LoopInsert wait in timing.Inserts ?? new LoopInsert[0])
                        plan.AddRange(new[] { wait.AtUT, wait.Seconds });
                }
                return plan;
            }
        }

        // Flights that wait for two places and a moon to line up: a line-up just outside what is allowed is taken with the gravity
        // the game has, whose last digits are not those of the table here (FFL-132, 2026-12-26_1518: the station round Ike, then at
        // 25 km, 23.6 s late where 23.5 s are allowed, and both ships left three days later than the lane said).
        // Not held: the second launch of mun-station-kerbin-station-duna-station, which is as near to an edge and which the game
        // takes as the lane says (FFL-131, 2026-12-26_1510).
        [Theory]
        [InlineData("mun-station-ground-duna-station", "Kerbin", "Mun", false)]
        [InlineData("duna-station-ike-station-kerbin-station", "Duna", "Ike", true)]
        [InlineData("minmus-station-kerbin-station-duna-station", "Kerbin", "Minmus", false)]
        [InlineData("eve-station-gilly-station-kerbin-station", "Eve", "Gilly", true)]
        public void TheLastDigitsOfGravityChangeNoLineUp(string name, string planet, string moon, bool route)
        {
            List<double> plan = LineUps(name, planet, moon, route, 0.0);
            foreach (double shake in new[] { 3e-8, -3e-8 })
            {
                List<double> shaken = LineUps(name, planet, moon, route, shake);
                Assert.Equal(plan.Count, shaken.Count);
                for (int i = 0; i < plan.Count; i++)
                    Assert.InRange(shaken[i] - plan[i], -5.0, 5.0);
            }
        }

        // When the first two flights leave, played from the save the lane flies in.
        private static List<double> LineUps(string name, string planet, string moon, bool route, double shake)
        {
            LoopFlight.ResetProduct();
            LoopFlight.ForgetSearches();
            using (var lane = new ReplayLaneModel("pad-runway-pair", forged: "forged-" + name))
            {
                lane.World[planet].gravParameter *= 1.0 + shake;
                lane.World[moon].gravParameter *= 1.0 - shake;
                LoopFlight f = LoopFlight.FromStore(lane.World, name);
                f.NowUT = lane.SwitchOnUT + 55.0;
                f = route ? f.AsRoute() : f.Loop();
                Assert.True(f.Refusal == null && f.Unit.MoonLaunch?.Climb != null, "is not timed to both: " + f.Refusal);
                // Of a route the first launch of each of its ships.
                return Enumerable.Range(0, f.Ships).SelectMany(ship => LaunchTable.First((ship == 0 ? f : f.FurtherShip(ship)).Unit, f.Ships > 1 ? 1 : 2))
                    .Select(l => l.UT).ToList();
            }
        }

        [Fact]
        public void TheLanesAreFound() => Assert.True(Flown().Count() > 40);
    }
}
