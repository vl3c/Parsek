using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Unloaded ships across a clock jump (todo CLOCK-JUMP-SKIPS-OTHER-SHIPS-SOI): the pure
    /// decisions of <c>TimeJumpManager.OtherShipPaths.cs</c>. A ship whose sphere of influence
    /// changes inside the skipped time is carried through the change; every other ship is left
    /// to stock. The orbits are the ones lane SOI-4 flies against a real rails warp.
    /// </summary>
    [Collection("Sequential")]
    public class TimeJumpOtherShipPathTests : IDisposable
    {
        private const double SunMu = 1.1723328e18;
        private const double KerbinMu = 3.5316e12;
        private const double MunMu = 6.5138398e10;
        private const double MunSoi = 2429559.1;
        private const double T0 = 1000.0;
        private const int FullBudget = TimeJumpManager.OtherShipPathSampleBudget;

        private readonly List<string> logLines = new List<string>();

        public TimeJumpOtherShipPathTests()
        {
            EscapeTrajectoryTerminal.ResetCarryPathCacheForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            EscapeTrajectoryTerminal.ResetCarryPathCacheForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---- the walk ----

        [Fact]
        public void EscapeInsideTheJump_IsConvertedAtItsOwnUT_NotAtTheJumpsEnd()
        {
            OrbitSegment ship = MunEscape(T0, exitAfterSeconds: 900.0);
            double target = T0 + 40000.0;

            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(ship, KerbinSystem(), T0, target, FullBudget);

            Assert.Equal(JumpPathVerdict.SphereChanges, plan.Verdict);
            OrbitSegment after = Assert.Single(plan.Changes);
            Assert.Equal("Kerbin", after.bodyName);
            Assert.InRange(after.startUT, T0 + 899.0, T0 + 901.0);

            // The new conic is the old one at the crossing plus the Mun's own state there.
            Vector3d atCrossing = StateAroundKerbin(ship, after.startUT, out Vector3d velocityAtCrossing);
            Propagate(after, KerbinMu, after.startUT, out Vector3d position, out Vector3d velocity);
            Assert.InRange((position - atCrossing).magnitude, 0.0, 1.0);
            Assert.InRange((velocity - velocityAtCrossing).magnitude, 0.0, 0.01);

            // What the ship got before the fix: the Mun hyperbola run on to the jump's end and
            // converted there. Thousands of kilometres from the real path.
            Vector3d stockAfterJump = StateAroundKerbin(ship, target, out _);
            Propagate(after, KerbinMu, target, out Vector3d real, out _);
            Assert.True((real - stockAfterJump).magnitude > 3.0e6);
        }

        [Fact]
        public void FlyByInsideTheJump_EntersAndLeavesTheMun()
        {
            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(
                MunFlyBy(1.2e6), KerbinSystem(), T0, T0 + 40000.0, FullBudget);

            Assert.Equal(JumpPathVerdict.SphereChanges, plan.Verdict);
            Assert.Equal(new[] { "Mun", "Kerbin" }, new[] { plan.Changes[0].bodyName, plan.Changes[1].bodyName });
            Assert.Equal(2, plan.Changes.Count);
            Assert.InRange(plan.Changes[0].startUT - T0, 7900.0, 8000.0);
            Assert.InRange(plan.Changes[1].startUT - T0, 22200.0, 22330.0);
            // The deflected orbit; the undeflected one is sma 7.24 Mm, ecc 0.824.
            Assert.InRange(plan.Changes[1].semiMajorAxis, 12.0e6, 12.4e6);
            Assert.InRange(plan.Changes[1].eccentricity, 0.55, 0.58);
        }

        [Fact]
        public void OrbitWithItsEpochAheadOfTheClock_IsFollowedFromTheClock()
        {
            // As stock writes an asteroid: the epoch is the closest approach, 14400 s ahead.
            OrbitSegment ship = MunFlyBy(1.2e6);
            Assert.Equal(T0 + 14400.0, ship.epoch);

            OrbitSegment rebased = TimeJumpManager.WithEpochNotAfter(ship, KerbinSystem(), T0);
            Assert.Equal(T0, rebased.epoch);
            Propagate(ship, KerbinMu, T0 + 5000.0, out Vector3d before, out _);
            Propagate(rebased, KerbinMu, T0 + 5000.0, out Vector3d after, out _);
            Assert.InRange((before - after).magnitude, 0.0, 0.01);

            OrbitSegment past = TimeJumpManager.WithEpochNotAfter(ship, KerbinSystem(), T0 + 20000.0);
            Assert.Equal(T0 + 14400.0, past.epoch);
        }

        [Fact]
        public void JumpEndingInsideTheSphere_LeavesTheShipOnAMunConic()
        {
            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(
                MunFlyBy(1.2e6), KerbinSystem(), T0, T0 + 14400.0, FullBudget);

            Assert.Equal(JumpPathVerdict.SphereChanges, plan.Verdict);
            Assert.Equal("Mun", Assert.Single(plan.Changes).bodyName);
        }

        [Fact]
        public void JumpEndingBeforeTheEncounter_ChangesNothing()
        {
            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(
                MunFlyBy(1.2e6), KerbinSystem(), T0, T0 + 7000.0, FullBudget);

            Assert.Equal(JumpPathVerdict.NoSphereChange, plan.Verdict);
            Assert.Null(plan.Changes);
        }

        [Fact]
        public void PathThatHitsTheMunInsideTheJump_IsReportedAndNotMoved()
        {
            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(
                MunFlyBy(1000.0), KerbinSystem(), T0, T0 + 40000.0, FullBudget);

            // Owner question open: the entry before the impact is not applied on its own.
            Assert.Equal(JumpPathVerdict.EndsInAirOrGround, plan.Verdict);
            Assert.Null(plan.Changes);
            Assert.Equal("Mun", plan.EndBody);
            Assert.InRange(plan.EndUT - T0, 10000.0, 16000.0);
            Assert.Empty(TimeJumpManager.OrderSphereChanges(new[] { plan }));
        }

        [Fact]
        public void PathThatHitsTheMunOnlyAfterTheJump_IsCarriedIntoTheSphere()
        {
            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(
                MunFlyBy(1000.0), KerbinSystem(), T0, T0 + 9000.0, FullBudget);

            Assert.Equal(JumpPathVerdict.SphereChanges, plan.Verdict);
            Assert.Equal("Mun", Assert.Single(plan.Changes).bodyName);
        }

        [Fact]
        public void SpentBudget_LeavesTheShip_AndDoesNotPoisonALaterFullWalk()
        {
            OrbitSegment ship = MunFlyBy(1.2e6);

            JumpPathPlan none = TimeJumpManager.PlanShipPathAcrossJump(ship, KerbinSystem(), T0, T0 + 40000.0, 0);
            Assert.Equal(JumpPathVerdict.NotFollowed, none.Verdict);
            Assert.Equal(TimeJumpManager.OtherShipBudgetSpentReason, none.Reason);

            JumpPathPlan tooLittle = TimeJumpManager.PlanShipPathAcrossJump(ship, KerbinSystem(), T0, T0 + 40000.0, 3);
            Assert.Equal(JumpPathVerdict.NotFollowed, tooLittle.Verdict);
            Assert.Equal(EscapeTrajectoryTerminal.RefusalChildEncounterSearchIncomplete, tooLittle.Reason);

            JumpPathPlan full = TimeJumpManager.PlanShipPathAcrossJump(ship, KerbinSystem(), T0, T0 + 40000.0, FullBudget);
            Assert.Equal(JumpPathVerdict.SphereChanges, full.Verdict);
            Assert.True(full.SamplesSpent > 3);
        }

        // ---- which ships, in which order ----

        [Theory]
        [InlineData((int)ForwardJumpPlacementVerdict.Place, false)]
        [InlineData((int)ForwardJumpPlacementVerdict.PlaceAtFirstFixedUpdate, false)]
        [InlineData((int)ForwardJumpPlacementVerdict.NotOrbiting, false)]
        [InlineData((int)ForwardJumpPlacementVerdict.NonFinite, false)]
        [InlineData((int)ForwardJumpPlacementVerdict.NotElliptic, true)]
        [InlineData((int)ForwardJumpPlacementVerdict.LeavesSoi, true)]
        [InlineData((int)ForwardJumpPlacementVerdict.IntoAirOrGround, true)]
        [InlineData((int)ForwardJumpPlacementVerdict.PatchEndsBeforeTarget, true)]
        [InlineData((int)ForwardJumpPlacementVerdict.MayMeetChildBody, true)]
        public void OnlyAnOrbitThatMayNotHoldIsFollowed(int verdict, bool followed)
        {
            Assert.Equal(followed, TimeJumpManager.NeedsPathAcrossJump((ForwardJumpPlacementVerdict)verdict));
        }

        [Fact]
        public void ShipsAreFollowedBeforeDebrisAndAsteroids()
        {
            Assert.Equal(0, TimeJumpManager.JumpPathPriority(VesselType.Ship));
            Assert.Equal(0, TimeJumpManager.JumpPathPriority(VesselType.Probe));
            Assert.Equal(0, TimeJumpManager.JumpPathPriority(VesselType.EVA));
            Assert.Equal(1, TimeJumpManager.JumpPathPriority(VesselType.Debris));
            Assert.Equal(2, TimeJumpManager.JumpPathPriority(VesselType.SpaceObject));
        }

        [Fact]
        public void SphereChangesOfAllShipsRunInTimeOrder()
        {
            var plans = new[]
            {
                Changes(100.0, 400.0),
                new JumpPathPlan { Verdict = JumpPathVerdict.NoSphereChange },
                Changes(50.0, 100.0, 500.0),
            };

            List<JumpSphereChange> ordered = TimeJumpManager.OrderSphereChanges(plans);

            Assert.Equal(new[] { 50.0, 100.0, 100.0, 400.0, 500.0 }, ordered.ConvertAll(c => c.UT));
            Assert.Equal(new[] { 2, 0, 2, 0, 2 }, ordered.ConvertAll(c => c.Ship));
        }

        [Fact]
        public void LogLinesNameTheShipAndTheChange()
        {
            string change = TimeJumpManager.FormatShipSphereChange("forward", 42, "Relay 3", "Mun",
                new OrbitSegment { bodyName = "Kerbin", startUT = 1316.94, semiMajorAxis = 6398896.4, eccentricity = 0.7145222, inclination = 0.084 });
            Assert.Equal("Time jump (forward): ship pid=42 name=Relay 3 changes sphere Mun -> Kerbin at UT=1316.9 " +
                "sma=6398896 ecc=0.71452 inc=0.084", change);

            string left = TimeJumpManager.FormatShipPathLeftToStock("epoch-shift", 7, "Tug", "Kerbin",
                new JumpPathPlan { Verdict = JumpPathVerdict.EndsInAirOrGround, Reason = "hit", EndBody = "Mun", EndUT = 12.34 });
            Assert.Equal("Time jump (epoch-shift): ship pid=7 name=Tug body=Kerbin left on its old orbit " +
                "verdict=EndsInAirOrGround reason=hit endBody=Mun endUT=12.3", left);
        }

        /// <summary>
        /// Every jump that sets the clock carries the unloaded ships first, right before it.
        /// </summary>
        [Fact]
        public void EveryJumpCarriesTheOtherShipsRightBeforeItSetsTheClock()
        {
            string dir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "Parsek", "Controllers"));
            var clockSet = new Regex(@"Planetarium\s*\.\s*SetUniversalTime\s*\(\s*(\w+)\s*\)\s*;");
            var kinds = new List<string>();
            foreach (string path in Directory.GetFiles(dir, "TimeJumpManager*.cs"))
            {
                if (path.EndsWith("TimeJumpManager.OtherShipPaths.cs", StringComparison.Ordinal))
                    continue;
                string text = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
                foreach (Match m in clockSet.Matches(text))
                {
                    Match before = Regex.Match(text.Substring(0, m.Index),
                        "CarryUnloadedShipsAcrossJump\\(\"([a-z-]+)\", t0, " + m.Groups[1].Value + "\\);\\s*$");
                    Assert.True(before.Success, "a clock set with no carry before it in " + Path.GetFileName(path));
                    kinds.Add(before.Groups[1].Value);
                }
            }
            kinds.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "epoch-shift", "forward", "placement" }, kinds);
        }

        // ---- fixtures ----

        private static JumpPathPlan Changes(params double[] uts)
        {
            var list = new List<OrbitSegment>();
            foreach (double ut in uts)
                list.Add(new OrbitSegment { startUT = ut, bodyName = "Mun" });
            return new JumpPathPlan { Verdict = JumpPathVerdict.SphereChanges, Changes = list };
        }

        /// <summary>The fixture ship's hyperbola (periapsis radius 500 km, ecc 1.2), outbound.</summary>
        private static OrbitSegment MunEscape(double epoch, double exitAfterSeconds)
        {
            const double sma = -2500000.0, ecc = 1.2;
            double n = Math.Sqrt(MunMu / Math.Pow(-sma, 3.0));
            double coshH = (1.0 - MunSoi / sma) / ecc;
            double h = Math.Log(coshH + Math.Sqrt(coshH * coshH - 1.0));
            double exitMean = ecc * Math.Sinh(h) - h;
            return Elements("Mun", 0.084, ecc, sma, 142.0, 178.3, exitMean - n * exitAfterSeconds, epoch);
        }

        /// <summary>
        /// A Kerbin ellipse that would stand <paramref name="offset"/> metres outside the Mun's
        /// centre 14400 s after <see cref="T0"/>, at 0.4 of the Mun's velocity, with no Mun gravity.
        /// </summary>
        private static OrbitSegment MunFlyBy(double offset)
        {
            double passUT = T0 + 14400.0;
            Propagate(MunOrbit(), KerbinMu, passUT, out Vector3d munPosition, out Vector3d munVelocity);
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                munPosition * (1.0 + offset / munPosition.magnitude), munVelocity * 0.4, KerbinMu, passUT,
                out BallisticExtrapolator.TwoBodyOrbit orbit));
            return BallisticExtrapolator.CreateSegmentStoredFrame(orbit, "Kerbin", passUT, passUT);
        }

        private static Vector3d StateAroundKerbin(OrbitSegment munOrbit, double ut, out Vector3d velocity)
        {
            Propagate(munOrbit, MunMu, ut, out Vector3d position, out velocity);
            Propagate(MunOrbit(), KerbinMu, ut, out Vector3d munPosition, out Vector3d munVelocity);
            velocity += munVelocity;
            return position + munPosition;
        }

        private static void Propagate(OrbitSegment orbit, double mu, double ut, out Vector3d position, out Vector3d velocity)
        {
            Assert.True(BallisticExtrapolator.TryPropagate(orbit, mu, ut, out position, out velocity));
        }

        private static OrbitSegment MunOrbit() => Elements("Kerbin", 0.0, 0.0, 12000000.0, 0.0, 0.0, 1.7, 0.0);

        private static OrbitSegment Elements(
            string body, double inc, double ecc, double sma, double lan, double argPe, double meanAnomaly, double epoch)
        {
            return new OrbitSegment
            {
                startUT = epoch, endUT = epoch, inclination = inc, eccentricity = ecc, semiMajorAxis = sma,
                longitudeOfAscendingNode = lan, argumentOfPeriapsis = argPe, meanAnomalyAtEpoch = meanAnomaly,
                epoch = epoch, bodyName = body,
            };
        }

        private static ParentFrameStateResolver OnRails(OrbitSegment orbit, double parentMu)
        {
            return (double ut, out Vector3d position, out Vector3d velocity) =>
                Propagate(orbit, parentMu, ut, out position, out velocity);
        }

        private static Dictionary<string, ExtrapolationBody> KerbinSystem()
        {
            return new Dictionary<string, ExtrapolationBody>
            {
                ["Sun"] = new ExtrapolationBody { Name = "Sun", GravitationalParameter = SunMu, Radius = 261600000.0 },
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin", ParentBodyName = "Sun", GravitationalParameter = KerbinMu, Radius = 600000.0,
                    AtmosphereDepth = 70000.0, DeletionAltitude = 25000.0, SphereOfInfluence = 84159286.0,
                    ParentFrameState = OnRails(Elements("Sun", 0.0, 0.0, 13599840256.0, 0.0, 0.0, 3.14, 0.0), SunMu),
                },
                ["Mun"] = new ExtrapolationBody
                {
                    Name = "Mun", ParentBodyName = "Kerbin", GravitationalParameter = MunMu, Radius = 200000.0,
                    SphereOfInfluence = MunSoi, ParentFrameState = OnRails(MunOrbit(), KerbinMu),
                },
            };
        }
    }
}
