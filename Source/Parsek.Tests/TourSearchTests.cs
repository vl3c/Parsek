using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The launches of a flight past other planets (<see cref="TourSearch"/>) and what the loop clock and the drawing
    /// make of them (<see cref="TourLaunch"/>), on the orbits of the stock bodies.
    /// </summary>
    public class TourSearchTests
    {
        private const double Day = TourForge.Day;
        private readonly StockTourBodies bodies = new StockTourBodies();

        private double Year => bodies.Find("Kerbin").LapSeconds;

        private TourPlan Plan(List<OrbitSegment> flown, params KeyValuePair<string, double>[] grounds)
        {
            TourPlan plan = TourPlan.Read(flown, grounds, bodies, out string reason);
            Assert.True(plan != null, reason);
            return plan;
        }

        private static KeyValuePair<string, double> Ground(string body, double ut) => new KeyValuePair<string, double>(body, ut);

        private List<TourAim> Launches(TourPlan plan, List<OrbitSegment> flown, int count, double stepsPerLap = TourSearch.StepsPerLap)
        {
            var search = new TourSearch(plan, bodies, stepsPerLap);
            var found = new List<TourAim>();
            double from = flown[flown.Count - 1].endUT;
            for (int i = 0; i < count; i++)
            {
                TourAim aim = search.Next(from, search.WaitSeconds(Year));
                Assert.NotNull(aim);
                Assert.True(aim.AnchorUT[0] >= from - 1.0);
                found.Add(aim);
                from = aim.AnchorUT[aim.AnchorUT.Length - 1];
            }
            return found;
        }

        // Flies a launch on the loop's own clock and returns the largest jump of the ship against the root, in metres:
        // where it is a second later at most, less where its speed takes it.
        private double LargestJump(TourLaunch launch, double spanStart, double spanEnd)
        {
            double largest = 0.0, span = spanEnd - spanStart, length = launch.Timing.EffectiveSpanSeconds;
            Vector3d last = Vector3d.zero, lastVel = Vector3d.zero;
            double lastLive = double.NaN;
            int checkedSteps = 0;
            var instants = new List<double>();
            void Around(double t) => instants.AddRange(new[] { t - 1.0, t - 0.01, t - 1e-4, t, t + 1e-4, t + 0.01, t + 1.0 });
            // Round everything the clock or the drawing changes at.
            foreach (OrbitSegment s in launch.Segments)
            {
                double at = GhostPlaybackLogic.AddInsertsToPhase(
                    GhostPlaybackLogic.CompressSpanUT(s.startUT, launch.Timing.Cuts) - spanStart, spanStart, launch.Timing.Inserts, launch.Timing.Cuts);
                foreach (LoopInsert w in launch.Timing.Inserts ?? new LoopInsert[0])
                    Around(at - w.Seconds);
                Around(at);
            }
            foreach (double phase in instants.Where(t => t >= 0.0 && t < length - 1.0).OrderBy(t => t))
            {
                GhostPlaybackLogic.SpanLoopFrame frame = GhostPlaybackLogic.ComputeLaunchTimingFrame(launch.Timing, phase, spanStart, span, 0);
                OrbitSegment? on = null;
                foreach (OrbitSegment s in launch.Segments)
                    if (frame.LoopUT >= s.startUT && frame.LoopUT < s.endUT)
                    {
                        on = s;
                        break;
                    }
                if (!on.HasValue)
                    continue;
                double live = launch.LaunchUT + phase;
                Place(on.Value, frame.LoopUT + frame.CoastLeadSeconds, live, out Vector3d position, out Vector3d velocity);
                if (live - lastLive <= 1.0)
                {
                    checkedSteps++;
                    largest = Math.Max(largest, (position - last - lastVel * (live - lastLive)).magnitude);
                }
                last = position;
                lastVel = velocity;
                lastLive = live;
            }
            Assert.True(checkedSteps >= 5 * launch.Segments.Count, checkedSteps + " steps");
            return largest;
        }

        private void Place(OrbitSegment s, double orbitUT, double liveUT, out Vector3d position, out Vector3d velocity)
        {
            TourBody body = bodies.Find(s.bodyName);
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, body.Mu, out BallisticExtrapolator.TwoBodyOrbit orbit));
            orbit.GetStateAtUT(orbitUT, out position, out velocity);
            for (; body.Parent != null; body = bodies.Find(body.Parent))
            {
                body.StateAt(liveUT, out Vector3d r, out Vector3d v);
                position += r;
                velocity += v;
            }
        }

        [Fact]
        public void TheRecordedTimes_FitExactly()
        {
            List<OrbitSegment> flown = TourForge.EveThenDuna(bodies);
            TourPlan plan = Plan(flown);
            TourAim aim = new TourAimer(plan, bodies).Aim(plan.Pieces.Select(p => p.AnchorUT).ToArray(), new Vector3d[2], true);
            Assert.InRange(aim.SpeedMisfit, 0.0, 1.0);
            Assert.InRange(aim.CornerDeg, 0.0, 0.1);
            Assert.All(aim.TurnDeg.Where(d => !double.IsNaN(d)), d => Assert.InRange(d, -0.1, 0.1));
        }

        [Fact]
        public void EveThenDuna_HasACleanLaunchWithinTwentyYears_ThatIsFlownWithoutAJump()
        {
            List<OrbitSegment> flown = TourForge.EveThenDuna(bodies);
            TourPlan plan = Plan(flown);
            double start = flown[0].startUT, end = flown[flown.Count - 1].endUT, from = end;
            foreach (TourAim aim in Launches(plan, flown, 3))
            {
                Assert.True(TourSearch.Fits(aim));
                Assert.InRange(aim.AnchorUT[0] - from, 0.0, TourSearch.WaitYears * Year);
                from = aim.AnchorUT[2];

                TourLaunch launch = TourLaunch.Build(plan, aim, flown, bodies, start, end);
                Assert.True(launch.Timing.WithinTolerance);
                Assert.InRange(LargestJump(launch, start, end), 0.0, 20.0);
                Assert.Equal(aim.AnchorUT[2] + launch.Timing.Cuts.Where(c => c.StartUT > plan.Pieces[2].EntryUT).Sum(c => -c.LengthSeconds)
                    + end - plan.Pieces[2].EntryUT, launch.LaunchUT + launch.Timing.EffectiveSpanSeconds, 2);
            }
        }

        [Fact]
        public void OnFlatRoundOrbits_EveThenDunaComesBackEverySixYearsOrSo()
        {
            var flat = new StockTourBodies { Flat = true };
            List<OrbitSegment> flown = TourForge.Fly(flat, new[] { "Kerbin", "Eve", "Duna" },
                new[] { 1910.70 * Day, 2036.75 * Day, 2417.80 * Day });
            TourPlan plan = TourPlan.Read(flown, null, flat, out _);
            var search = new TourSearch(plan, flat);
            double from = flown[flown.Count - 1].endUT;
            for (int i = 0; i < 4; i++)
            {
                TourAim aim = search.Next(from, search.WaitSeconds(Year));
                Assert.True(TourSearch.Fits(aim));
                Assert.InRange((aim.AnchorUT[0] - from) / Year, 0.0, 7.0);
                from = aim.AnchorUT[2];
            }
        }

        [Fact]
        public void ADifferentPace_FindsTheSameLaunch_AndSoDoesASearchInSteps()
        {
            List<OrbitSegment> flown = TourForge.EveThenDuna(bodies);
            TourPlan plan = Plan(flown);
            var search = new TourSearch(plan, bodies);
            double from = 33.0 * Year, wait = search.WaitSeconds(Year);
            TourAim whole = search.Next(from, wait);
            search.Start(from, wait);
            int steps = 1;
            for (; !search.Step(); steps++)
                Assert.Null(search.Found);
            Assert.True(steps > 100);
            Assert.Equal(whole.AnchorUT, search.Found.AnchorUT);
            TourAim fine = new TourSearch(plan, bodies, 70.0).Next(from, wait);
            Assert.InRange(fine.AnchorUT[0] - whole.AnchorUT[0], -10.0 * Day, 10.0 * Day);
        }

        [Fact]
        public void ALaunchAndALandingOnTheGround_StandExactlyWhereTheyWereFlown()
        {
            List<OrbitSegment> flown = TourForge.EveThenDuna(bodies);
            double start = flown[0].startUT, end = flown[flown.Count - 1].endUT;
            TourPlan plan = Plan(flown, Ground("Kerbin", start), Ground("Duna", end));
            TourAim aim = Launches(plan, flown, 1)[0];
            TourLaunch launch = TourLaunch.Build(plan, aim, flown, bodies, start, end);
            // The ground has turned by as much as the orbits over it.
            foreach (var at in new[] { (Body: "Kerbin", Piece: 0, Recorded: start, Live: launch.LaunchUT),
                (Body: "Duna", Piece: 2, Recorded: end, Live: launch.LaunchUT + launch.Timing.EffectiveSpanSeconds) })
            {
                TourBody body = bodies.Find(at.Body);
                double ground = (at.Live - at.Recorded) / body.DaySeconds * 360.0;
                Assert.InRange(OrbitArrivalTurn.Wrap180(ground - aim.TurnDeg[at.Piece]), -1e-3, 1e-3);
            }
        }

        [Fact]
        public void AGroundThatTurnsBackwards_IsMetToo()
        {
            SplitRuleV4.Body duna = SplitRuleV4.BodyOf("Duna");
            bodies.Add("Duna", "Sun", duna.GravParameter, duna.SoiRadius, -duna.RotationPeriod,
                duna.Sma, duna.Ecc, duna.Inc, duna.Lan, duna.ArgPe, duna.MeanAnomalyAtEpoch);
            List<OrbitSegment> flown = TourForge.StraightToDuna(bodies);
            double end = flown[flown.Count - 1].endUT;
            TourPlan plan = Plan(flown, Ground("Duna", end));
            foreach (TourAim aim in Launches(plan, flown, 3))
            {
                double live = aim.AnchorUT[1] + plan.Pieces[1].PlayedSinceAnchor(end);
                double ground = (live - end) / -duna.RotationPeriod * 360.0;
                Assert.InRange(OrbitArrivalTurn.Wrap180(ground - aim.TurnDeg[1]), -1e-3, 1e-3);
            }
        }

        [Fact]
        public void AMoonPassedOnTheWayIn_IsNearItsPlaceOrTheLaunchIsNotClean()
        {
            List<OrbitSegment> flown = TourForge.StraightToDuna(bodies);
            OrbitSegment stay = flown[flown.Count - 1];
            OrbitSegment before = stay, after = stay;
            double met = stay.startUT + Day;
            before.endUT = met;
            after.startUT = met + 0.2 * Day;
            flown[flown.Count - 1] = before;
            flown.Add(new OrbitSegment { bodyName = "Ike", semiMajorAxis = -3e5, eccentricity = 2.0, startUT = met, endUT = after.startUT, epoch = met });
            flown.Add(after);
            TourPlan plan = Plan(flown);
            bodies.Find("Ike").StateAt(met, out Vector3d was, out _);
            foreach (TourAim aim in Launches(plan, flown, 2))
            {
                Assert.True(TourSearch.Fits(aim));
                bodies.Find("Ike").StateAt(aim.AnchorUT[1] + plan.Pieces[1].PlayedSinceAnchor(met), out Vector3d stands, out _);
                Assert.InRange(KeptFirstLeg.BendDegrees(aim.Turn[1].Rotate(was), stands), 0.0, TourSearch.FitsCornerDeg);
            }
        }

        [Fact]
        public void TwoPlanetsOnly_FlyEveryWindow()
        {
            List<OrbitSegment> flown = TourForge.StraightToDuna(bodies);
            TourPlan plan = Plan(flown);
            List<TourAim> launches = Launches(plan, flown, 6);
            // Kerbin and Duna meet every 2.14 years.
            for (int i = 1; i < launches.Count; i++)
                Assert.InRange((launches[i].AnchorUT[0] - launches[i - 1].AnchorUT[0]) / Year, 1.7, 2.6);
            Assert.All(launches, a => Assert.InRange(a.SpeedMisfit, 0.0, 400.0));
        }

        [Fact]
        public void ATiltedTarget_IsReachedByASlightBendOnTheWay()
        {
            // Moho, 7 degrees off the plane.
            List<OrbitSegment> flown = TourForge.Fly(bodies, new[] { "Kerbin", "Moho" }, new[] { 2422.30 * Day, 2559.13 * Day });
            TourPlan plan = Plan(flown);
            double start = flown[0].startUT, end = flown[flown.Count - 1].endUT;
            List<TourAim> launches = Launches(plan, flown, 4);
            Assert.Contains(launches, a => a.Bend[0].BendDeg > 1.0);
            foreach (TourAim aim in launches)
            {
                Assert.InRange(aim.CornerDeg, 0.0, 20.0);
                Assert.InRange(LargestJump(TourLaunch.Build(plan, aim, flown, bodies, start, end), start, end), 0.0, 20.0);
            }
        }

        [Fact]
        public void ThereAndBackInOneRecording_ComesHome()
        {
            List<OrbitSegment> flown = TourForge.Fly(bodies, new[] { "Kerbin", "Duna", "Kerbin" }, new[] { 51.85 * Day, 343.99 * Day, 667.88 * Day });
            TourPlan plan = Plan(flown);
            double start = flown[0].startUT, end = flown[flown.Count - 1].endUT;
            foreach (TourAim aim in Launches(plan, flown, 2))
            {
                Assert.True(TourSearch.Fits(aim));
                Assert.InRange(LargestJump(TourLaunch.Build(plan, aim, flown, bodies, start, end), start, end), 0.0, 20.0);
            }
        }

        [Fact]
        public void AFlightThatNeverStops_FliesOnFromItsLastPass()
        {
            List<OrbitSegment> flown = TourForge.EveThenDuna(bodies);
            flown.RemoveRange(flown.Count - 2, 2);
            TourPlan plan = Plan(flown);
            double start = flown[0].startUT, end = flown[flown.Count - 1].endUT;
            TourAim aim = Launches(plan, flown, 1)[0];
            TourLaunch launch = TourLaunch.Build(plan, aim, flown, bodies, start, end);
            Assert.Equal(end, launch.Segments[launch.Segments.Count - 1].endUT);
            Assert.InRange(LargestJump(launch, start, end), 0.0, 20.0);
        }

        [Fact]
        public void PlanetsPastJool_NeedNothingOfTheirOwn()
        {
            bodies.WithOuterPlanet();
            List<OrbitSegment> flown = TourForge.Fly(bodies, new[] { "Kerbin", "Jool", "Sarnus" },
                new[] { 13257.67 * Day, 14395.37 * Day, 17638.34 * Day });
            TourPlan plan = Plan(flown);
            double start = flown[0].startUT, end = flown[flown.Count - 1].endUT;
            TourAim aim = Launches(plan, flown, 1)[0];
            Assert.InRange(LargestJump(TourLaunch.Build(plan, aim, flown, bodies, start, end), start, end), 0.0, 20.0);

            // Its arc to Jool is so near half a lap that a flat one never settles between the turned edges: the same
            // window is flown with a bend.
            var search = new TourSearch(plan, bodies);
            double[] recorded = plan.Pieces.Select(p => p.AnchorUT).ToArray();
            Assert.Null(search.Aimer.Aim(recorded, new Vector3d[2], true));
            TourAim again = search.Next(recorded[0] - 10.0 * Day, 20.0 * Day);
            Assert.NotNull(again);
            Assert.Contains(again.Bend, b => b.BendDeg > 0.0);
        }

        [Fact]
        public void APlanetThatGoesRoundBackwards_IsReached()
        {
            SplitRuleV4.Body duna = SplitRuleV4.BodyOf("Duna");
            bodies.Add("Duna", "Sun", duna.GravParameter, duna.SoiRadius, duna.RotationPeriod,
                duna.Sma, duna.Ecc, 178.0, duna.Lan, duna.ArgPe, duna.MeanAnomalyAtEpoch);
            List<OrbitSegment> flown = TourForge.StraightToDuna(bodies);
            TourPlan plan = Plan(flown);
            double start = flown[0].startUT, end = flown[flown.Count - 1].endUT;
            foreach (TourAim aim in Launches(plan, flown, 3))
            {
                Assert.InRange(aim.CornerDeg, 0.0, 20.0);
                Assert.InRange(LargestJump(TourLaunch.Build(plan, aim, flown, bodies, start, end), start, end), 0.0, 20.0);
            }
        }

        [Fact]
        public void TheYearsToWait_AreTwenty_AndThirtyForAPlanetAsSlowAsEeloo()
        {
            TourPlan duna = Plan(TourForge.StraightToDuna(bodies));
            Assert.Equal(20.0 * Year, new TourSearch(duna, bodies).WaitSeconds(Year));
            TourPlan eeloo = Plan(TourForge.Fly(bodies, new[] { "Kerbin", "Eve", "Eeloo" },
                new[] { 16326.54 * Day, 16431.15 * Day, 17577.38 * Day }));
            Assert.Equal(30.0 * Year, new TourSearch(eeloo, bodies).WaitSeconds(Year));
        }
    }
}
