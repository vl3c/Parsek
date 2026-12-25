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
            TourPlan plan = TourPlan.Read(flown, grounds, bodies, flown[0].startUT, flown[flown.Count - 1].endUT, out string reason);
            Assert.True(plan != null, reason);
            return plan;
        }

        private static KeyValuePair<string, double> Ground(string body, double ut) => new KeyValuePair<string, double>(body, ut);

        private List<TourAim> Launches(TourPlan plan, List<OrbitSegment> flown, int count, double stepsPerLap = TourGrid.StepsPerLap)
        {
            var search = new TourSearch(plan, bodies, stepsPerLap);
            var found = new List<TourAim>();
            double from = flown[flown.Count - 1].endUT;
            for (int i = 0; i < count; i++)
            {
                TourAim aim = search.Next(from, search.WaitSeconds(Year));
                Assert.NotNull(aim);
                Assert.True(aim.AnchorUT[0] >= from);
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
            // Just after an edge and not on it: after a wait the orbit before it ends there (TourLaunch.PastTheHoldSeconds), and on
            // the edge the rounding of a double says which of the two is looked up.
            void Around(double t) => instants.AddRange(new[] { t - 1.0, t - 0.01, t - 1e-4, t + 1e-6, t + 1e-4, t + 0.01, t + 1.0 });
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

                TourLaunch launch = TourLaunch.Build(plan, aim, bodies);
                Assert.True(launch.Timing.WithinTolerance);
                Assert.InRange(LargestJump(launch, start, end), 0.0, 20.0);
                Assert.Equal(aim.AnchorUT[2] + launch.Timing.Cuts.Where(c => c.StartUT > plan.Pieces[2].EntryUT).Sum(c => -c.LengthSeconds)
                    + end - plan.Pieces[2].EntryUT, launch.LaunchUT + launch.Timing.EffectiveSpanSeconds, 2);
            }
        }

        // So fast that the ship would leave the Sun for good: aimed anew it is as fast, and leaves with the ground in place at the window after each arrival.
        [Fact]
        public void AnOpenPathRoundTheSun_IsFlownAgainAtEveryWindow()
        {
            string[] way = { "Kerbin", "Jool" };
            const double Trip = 9e6;
            double leaves = Enumerable.Range(0, 300).Select(i => 2e7 + i * 4e4).OrderBy(t => TourForge.Burnt(bodies, way, new[] { t, t + Trip })).First();
            List<OrbitSegment> flown = TourForge.Fly(bodies, way, new[] { leaves, leaves + Trip });
            Assert.Contains(flown, s => s.bodyName == "Sun" && s.eccentricity > 1.0);
            TourPlan plan = Plan(flown, Ground("Kerbin", flown[0].startUT));
            Assert.True(plan.IsDirect && plan.FliesAnOpenArc);
            double window = TourGrid.Synodic(bodies.Find("Kerbin").LapSeconds, bodies.Find("Jool").LapSeconds), last = double.NaN;
            foreach (TourAim aim in Launches(plan, flown, 4))
            {
                Assert.True(TourSearch.Fits(aim), aim.CornerDeg + " degrees, " + aim.SpeedMisfit + " m/s");
                Assert.InRange((aim.AnchorUT[1] - aim.AnchorUT[0]) / plan.Arcs[0].Seconds, 0.8, 1.2);
                Assert.InRange(double.IsNaN(last) ? window : aim.AnchorUT[0] - last, 0.7 * window, 1.3 * window);
                last = aim.AnchorUT[0];
            }
        }

        // So fast a trip can bring the landing place round at no time of one window: the loop then waits for the next.
        [Fact]
        public void AWindowWithNoLaunchAtAll_IsNotTheEndOfTheLoop()
        {
            string[] way = { "Kerbin", "Moho" };
            const double Trip = 5.3e5;
            double window = TourGrid.Synodic(bodies.Find("Kerbin").LapSeconds, bodies.Find("Moho").LapSeconds);
            double leaves = Enumerable.Range(0, 1000).Select(i => 2e7 + i * window / 1000).OrderBy(t => TourForge.Burnt(bodies, way, new[] { t, t + Trip })).First();
            List<OrbitSegment> flown = TourForge.Fly(bodies, way, new[] { leaves, leaves + Trip });
            double end = flown[flown.Count - 1].endUT;
            var search = new TourSearch(Plan(flown, Ground("Moho", end)), bodies);
            foreach (double windows in new[] { 2.31, 2.52, 2.73 })
            {
                double from = end + windows * window;
                TourAim aim = search.Next(from, search.WaitSeconds(Year));
                Assert.InRange(aim?.AnchorUT[0] ?? double.NaN, from, from + 3.0 * window);
            }
        }

        [Fact]
        public void OnFlatRoundOrbits_EveThenDunaComesBackEverySixYearsOrSo()
        {
            var flat = new StockTourBodies { Flat = true };
            List<OrbitSegment> flown = TourForge.Fly(flat, new[] { "Kerbin", "Eve", "Duna" },
                new[] { 1910.70 * Day, 2036.75 * Day, 2417.80 * Day });
            TourPlan plan = TourPlan.Read(flown, null, flat, flown[0].startUT, flown[flown.Count - 1].endUT, out _);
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
            TourLaunch launch = TourLaunch.Build(plan, aim, bodies);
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
                Assert.InRange(LargestJump(TourLaunch.Build(plan, aim, bodies), start, end), 0.0, 20.0);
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
                Assert.InRange(LargestJump(TourLaunch.Build(plan, aim, bodies), start, end), 0.0, 20.0);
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
            TourLaunch launch = TourLaunch.Build(plan, aim, bodies);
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
            Assert.InRange(LargestJump(TourLaunch.Build(plan, aim, bodies), start, end), 0.0, 20.0);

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
                Assert.InRange(LargestJump(TourLaunch.Build(plan, aim, bodies), start, end), 0.0, 20.0);
            }
        }

        [Theory]
        [InlineData(8059.85, 8227.71, 8499.00)]
        [InlineData(5240.90, 5501.88, 5753.81)]
        [InlineData(4503.27, 4717.26, 5058.72)]
        public void ALaunchThatFitsOnlyFromEdgeToEdge_IsNotPassedBy(double leave, double eve, double duna)
        {
            // An arc of nearly half a lap: from middle to middle the best times are days away, where it does not fit.
            TourPlan plan = Plan(TourForge.Fly(bodies, new[] { "Kerbin", "Eve", "Duna" }, new[] { leave * Day, eve * Day, duna * Day }));
            double recorded = plan.Pieces[0].AnchorUT;
            var search = new TourSearch(plan, bodies);
            TourAim aim = search.Next(recorded - 20.0 * Day, search.WaitSeconds(Year));
            Assert.True(TourSearch.Fits(aim));
            Assert.InRange(aim.AnchorUT[0] - recorded, -20.0 * Day, 20.0 * Day);
        }

        [Theory]
        // The bend where the wait would end or begin, to the rounding of a double.
        [InlineData(1194.60, 11234.0, 1)]
        [InlineData(2070.30, 3187.0, 1)]
        // More than twice as long as recorded, and the bend with no room for the whole wait on either side.
        [InlineData(1291.90, 2407.03, 2)]
        public void AWait_KeepsOffTheBendOfItsArc(double leave, double from, int waits)
        {
            List<OrbitSegment> flown = TourForge.Fly(bodies, new[] { "Kerbin", "Eeloo" }, new[] { leave * Day, (leave + 1110.48) * Day });
            TourPlan plan = Plan(flown);
            // The examples are long waits, which the flown time would not allow.
            var search = new TourSearch(plan, bodies, shares: TourSearch.AnyTime);
            TourAim aim = search.Next(from * Day, search.WaitSeconds(Year));
            TourLaunch launch = TourLaunch.Build(plan, aim, bodies);
            Assert.NotEqual(Vector3d.zero, aim.Hinge[0]);
            Assert.Equal(waits, launch.Timing.Inserts.Count);
            double waited = 0.0;
            foreach (LoopInsert wait in launch.Timing.Inserts)
            {
                Assert.InRange(wait.AtUT, plan.Arcs[0].StartUT, plan.Arcs[0].EndUT);
                double begins = wait.AtUT - plan.Arcs[0].StartUT + waited, bend = aim.Bend[0].HingeSeconds;
                waited += wait.Seconds;
                Assert.True(bend < begins - 0.5 || bend > begins + wait.Seconds + 0.5, $"{begins} {wait.Seconds} {bend}");
            }
            Assert.Equal(aim.AnchorUT[1] - aim.AnchorUT[0] - plan.Arcs[0].Seconds, waited, 3);
            Assert.InRange(LargestJump(launch, flown[0].startUT, flown[flown.Count - 1].endUT), 0.0, 20.0);
        }

        [Fact]
        public void ALaunchPadThatIsRightJustTooEarly_WaitsForItsNextDay()
        {
            List<OrbitSegment> flown = TourForge.StraightToDuna(bodies);
            TourPlan plan = Plan(flown, Ground("Kerbin", flown[0].startUT));
            var search = new TourSearch(plan, bodies);
            double best = search.Next(flown[flown.Count - 1].endUT, search.WaitSeconds(Year)).AnchorUT[0];
            // Asked a little after the best time, the best that is left is as soon as may be.
            for (double after = 0.1; after < 3.0; after += 0.35)
            {
                TourAim aim = search.Next(best + after * Day, search.WaitSeconds(Year));
                Assert.InRange(aim.AnchorUT[0] - best, after * Day, (after + 2.0) * Day);
                Assert.InRange(search.Aimer.ExactLagDeg(0, plan.Pieces[0].Ties[0], aim.AnchorUT[0], aim.TurnDeg[0]), -1e-3, 1e-3);
            }
        }

        // Ground touched after the laps holds the time the ship leaves; a day more for it is whole laps more, too.
        [Fact]
        public void LapsBeforeTheGround_AreWhole_AlsoWhenTheGroundComesRightTooEarly()
        {
            List<OrbitSegment> flown = TourForge.EveThenDuna(bodies);
            int enters = flown.FindIndex(x => x.bodyName == "Eve");
            double at = flown[enters + 1].startUT, length = 3.3 * ReaimLoiterCompressor.OrbitalPeriod(4e7, bodies.Find("Eve").Mu);
            for (int i = enters + 1; i < flown.Count; i++)
            {
                OrbitSegment later = flown[i];
                later.startUT += length;
                later.endUT += length;
                later.epoch += length;
                flown[i] = later;
            }
            flown.Insert(enters + 1, new OrbitSegment { bodyName = "Eve", semiMajorAxis = 4e7, eccentricity = 0.05, startUT = at, endUT = at + length, epoch = at });
            TourPlan plan = TourPlan.Read(flown, new[] { Ground("Kerbin", flown[0].startUT), Ground("Eve", at + length + 100.0) }, bodies,
                flown[0].startUT, flown[flown.Count - 1].endUT, out string reason, null, null, (from, until, standing) => true);
            Assert.Null(reason);
            var search = new TourSearch(plan, bodies);
            int least = 0;
            foreach (int n in new[] { 0, 2, 8 })
            {
                TourAim aim = search.Next(2e7 + n * 2.3e8, search.WaitSeconds(Year));
                double laps = (aim.AnchorUT[2] - aim.AnchorUT[1] - plan.RecordedGap(1)) / plan.Arcs[1].Stay.LapSeconds;
                least += laps < 0.0 ? 1 : 0;
                Assert.True(Math.Abs(laps - Math.Round(laps)) < 1e-4, n + ": " + laps + " laps more");
            }
            Assert.Equal(1, least);
        }

        [Fact]
        public void ALaunchLostBySeconds_IsFlownADayLater()
        {
            // The pad is first put right after the time asked for, and the last turn of the orbits moves that to 18 s before it.
            List<OrbitSegment> flown = TourForge.Fly(bodies, new[] { "Kerbin", "Moho" }, new[] { 7545.54 * Day, 7805.10 * Day });
            TourPlan plan = Plan(flown, Ground("Kerbin", flown[0].startUT), Ground("Moho", flown[flown.Count - 1].endUT));
            var search = new TourSearch(plan, bodies);
            for (double asked = 7970.5305; asked < 7970.5335; asked += 10.0 / Day)
            {
                TourAim aim = search.Next(asked * Day, search.WaitSeconds(Year));
                Assert.NotNull(aim);
                Assert.InRange(aim.AnchorUT[0] - asked * Day, 0.0, 1.1 * Day);
            }
        }

        [Fact]
        public void ASpanThatBeginsInTheParkingOrbit_LeavesOutOnlyTheLapsItPlays()
        {
            List<OrbitSegment> flown = TourForge.StraightToDuna(bodies);
            OrbitSegment park = flown[0];
            double lap = ReaimLoiterCompressor.OrbitalPeriod(park.semiMajorAxis, bodies.Find("Kerbin").Mu), end = flown[flown.Count - 1].endUT;
            park.startUT = park.endUT - 8.4 * lap;
            flown[0] = park;
            foreach (double laps in new[] { 0.0, 5.0, 8.0 })
            {
                double start = park.startUT + laps * lap;
                TourPlan plan = TourPlan.Read(flown, null, bodies, start, end, out _);
                Assert.Equal(laps < 7.0, plan.Pieces[0].Cuts.Count > 0);
                TourAim aim = Launches(plan, flown, 1)[0];
                TourLaunch launch = TourLaunch.Build(plan, aim, bodies);
                double phase = GhostPlaybackLogic.CompressSpanUT(plan.Pieces[0].ExitUT, launch.Timing.Cuts) - start;
                Assert.Equal(aim.AnchorUT[0], launch.LaunchUT + phase, 3);
            }
        }

        [Fact]
        public void AFirstPlanetThatGoesRoundBackwards_IsLeftTheWayItWasFlown()
        {
            SplitRuleV4.Body kerbin = SplitRuleV4.BodyOf("Kerbin");
            bodies.Add("Kerbin", "Sun", kerbin.GravParameter, kerbin.SoiRadius, kerbin.RotationPeriod,
                kerbin.Sma, kerbin.Ecc, 176.0, kerbin.Lan, kerbin.ArgPe, kerbin.MeanAnomalyAtEpoch);
            // To Moho, whose orbit is tilted: an arc that bends has to go the way round it was flown, not Kerbin's.
            TourPlan plan = Plan(TourForge.Fly(bodies, new[] { "Kerbin", "Moho" }, new[] { 161.7 * Day, 259.7 * Day }));
            Assert.True(plan.Arcs[0].Prograde);
            var aimer = new TourAimer(plan, bodies);
            double[] times = { 460.0 * Day, 570.0 * Day };
            Vector3d[] hinges = aimer.ChooseHinges(times, everyArcBends: true);
            Assert.NotEqual(Vector3d.zero, hinges[0]);
            TourAim aim = aimer.Aim(times, hinges, false);
            Assert.True(Vector3d.Cross(aim.StartPos[0], aim.StartVel[0]).z > 0.0);
            // Of the 13 km/s it takes to leave Kerbin that way.
            Assert.InRange(aim.SpeedMisfit, 0.0, 2000.0);
        }

        [Fact]
        public void TheYearsToWait_AreTwenty_AndThirtyBetweenPlanetsThatSeldomLineUp()
        {
            TourPlan duna = Plan(TourForge.StraightToDuna(bodies));
            Assert.Equal(20.0 * Year, new TourSearch(duna, bodies).WaitSeconds(Year));
            TourPlan eeloo = Plan(TourForge.Fly(bodies, new[] { "Kerbin", "Eve", "Eeloo" },
                new[] { 16326.54 * Day, 16431.15 * Day, 17577.38 * Day }));
            Assert.Equal(20.0 * Year, new TourSearch(eeloo, bodies).WaitSeconds(Year));
            TourPlan overJool = Plan(TourForge.Fly(bodies, new[] { "Kerbin", "Jool", "Eeloo" }, new[] { 500.0 * Day, 1700.0 * Day, 5200.0 * Day }));
            Assert.Equal(30.0 * Year, new TourSearch(overJool, bodies).WaitSeconds(Year));
        }
    }
}
