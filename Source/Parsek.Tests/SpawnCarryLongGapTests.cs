using System;
using System.Collections.Generic;
using System.Diagnostics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A surviving vessel's terminal orbit carried to a spawn UT far past its recording's end
    /// (a Rewind-to-Launch respawn, years later) follows every sphere change and searches the
    /// whole gap for encounters, as stock keeps a vessel on rails (todo
    /// SPAWN-CARRY-LONG-GAP-REFUSED). The two cases are the two debris pieces a 2026-12-17
    /// Steam playtest lost at a rewind: their terminal orbits as recorded, the stock bodies'
    /// own orbits, and the logged spawn UTs.
    /// </summary>
    [Collection("Sequential")]
    public class SpawnCarryLongGapTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SpawnCarryLongGapTests()
        {
            EscapeTrajectoryTerminal.ResetCarryPathCacheForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static OrbitSegment Elements(
            string body, double inc, double ecc, double sma, double lan, double argPe,
            double meanAnomalyAtEpoch, double epoch)
        {
            return new OrbitSegment
            {
                startUT = epoch,
                endUT = epoch,
                inclination = inc,
                eccentricity = ecc,
                semiMajorAxis = sma,
                longitudeOfAscendingNode = lan,
                argumentOfPeriapsis = argPe,
                meanAnomalyAtEpoch = meanAnomalyAtEpoch,
                epoch = epoch,
                bodyName = body,
                isPredicted = true,
            };
        }

        private static ParentFrameStateResolver OnRails(OrbitSegment orbit, double parentMu)
        {
            return (double ut, out Vector3d position, out Vector3d velocity) =>
            {
                Assert.True(BallisticExtrapolator.TryPropagate(orbit, parentMu, ut, out position, out velocity));
            };
        }

        private const double SunMu = 1.1723328e18;
        private const double KerbinMu = 3.5316e12;

        private static ExtrapolationBody Sun() => new ExtrapolationBody
        {
            Name = "Sun",
            GravitationalParameter = SunMu,
            Radius = 261600000.0,
        };

        private static ExtrapolationBody Kerbin() => new ExtrapolationBody
        {
            Name = "Kerbin",
            ParentBodyName = "Sun",
            GravitationalParameter = KerbinMu,
            Radius = 600000.0,
            AtmosphereDepth = 70000.0,
            SphereOfInfluence = 84159286.0,
            ParentFrameState = OnRails(Elements("Sun", 0.0, 0.0, 13599840256.0, 0.0, 0.0, 3.14, 0.0), SunMu),
        };

        /// <summary>Sun, Kerbin, the Mun and Minmus with their stock orbits.</summary>
        private static Dictionary<string, ExtrapolationBody> KerbinSystem(double munMeanAnomalyAtEpoch = 1.7)
        {
            return new Dictionary<string, ExtrapolationBody>
            {
                ["Sun"] = Sun(),
                ["Kerbin"] = Kerbin(),
                ["Mun"] = new ExtrapolationBody
                {
                    Name = "Mun",
                    ParentBodyName = "Kerbin",
                    GravitationalParameter = 6.5138398e10,
                    Radius = 200000.0,
                    SphereOfInfluence = 2429559.1,
                    ParentFrameState = OnRails(Elements("Kerbin", 0.0, 0.0, 12000000.0, 0.0, 0.0, munMeanAnomalyAtEpoch, 0.0), KerbinMu),
                },
                ["Minmus"] = new ExtrapolationBody
                {
                    Name = "Minmus",
                    ParentBodyName = "Kerbin",
                    GravitationalParameter = 1.7658e9,
                    Radius = 60000.0,
                    SphereOfInfluence = 2247428.4,
                    ParentFrameState = OnRails(Elements("Kerbin", 6.0, 0.0, 47000000.0, 78.0, 38.0, 0.9, 0.0), KerbinMu),
                },
            };
        }

        /// <summary>The Sun, Kerbin and Moho with their stock orbits.</summary>
        private static Dictionary<string, ExtrapolationBody> InnerSystem()
        {
            return new Dictionary<string, ExtrapolationBody>
            {
                ["Sun"] = Sun(),
                ["Kerbin"] = Kerbin(),
                ["Moho"] = new ExtrapolationBody
                {
                    Name = "Moho",
                    ParentBodyName = "Sun",
                    GravitationalParameter = 1.6860938e11,
                    Radius = 250000.0,
                    SphereOfInfluence = 9646663.0,
                    ParentFrameState = OnRails(Elements("Sun", 7.0, 0.2, 5263138304.0, 70.0, 15.0, 3.14, 0.0), SunMu),
                },
            };
        }

        // "Minmus 9 - CL Debris": a Kerbin orbit reaching past the Mun's whose path meets the
        // Mun again and again; the old carry stopped after 8 sphere changes, years short of
        // the rewind's respawn UT.
        private static OrbitSegment Minmus9Debris() => Elements(
            "Kerbin", 6.0900773200168121, 0.9549269005046962, 15122353.443402406,
            85.645144177778093, 258.08449656280158, 0.0028952078626144281, 27758137.076629866);
        private const double Minmus9DebrisEndUT = 27758100.436630685;
        private const double Minmus9RewindSpawnUT = 43723404.40;
        private const double Minmus9LateSpawnUT = 66372708.47;

        // "Moho 1 - Fly-by Debris": a Sun orbit crossing Moho's band; over 13 million seconds
        // the old encounter search spent its 16384 samples about 3 million seconds short.
        private static OrbitSegment Moho1Debris() => Elements(
            "Sun", 2.8164918867551796, 0.28787513355307964, 6408097097.1053772,
            37.738916893292867, 331.16016445455415, 5.5849129913472115, 53388913.258111477);
        private const double Moho1DebrisEndUT = 53388909.7181109;
        private const double Moho1SpawnUT = 66372708.47;

        private static void AssertCarryFollowedThePath(EscapeSpawnConicResolution r)
        {
            Assert.NotEqual(EscapeTrajectoryTerminal.RefusalSoiTransitionCap, r.RefusalReason);
            Assert.NotEqual(EscapeTrajectoryTerminal.RefusalChildEncounterSearchIncomplete, r.RefusalReason);
            Assert.True(r.RefusalReason == null
                || r.RefusalReason == EscapeTrajectoryTerminal.RefusalImpactsBeforeSpawn,
                "unexpected refusal: " + r.RefusalReason);
        }

        [Theory]
        [InlineData(Minmus9RewindSpawnUT)]
        [InlineData(Minmus9LateSpawnUT)]
        public void Minmus9Debris_FollowsThePathToTheSpawnUT(double spawnUT)
        {
            EscapeSpawnConicResolution r = EscapeTrajectoryTerminal.ResolveAtUT(
                Minmus9Debris(), KerbinSystem(), spawnUT, Minmus9DebrisEndUT);

            AssertCarryFollowedThePath(r);
            Assert.DoesNotContain(logLines, l => l.Contains("reason=soi-transition-cap"));
        }

        [Fact]
        public void Minmus9Debris_AcrossMunPhases_FollowsEveryEncounter()
        {
            // Where the debris goes is chaotic in the Mun's phase (it can be thrown into the
            // atmosphere, out of Kerbin's sphere or stay); none of the paths is cut short by a
            // bound, and many meet the Mun far more often than the old 8 sphere changes.
            var watch = Stopwatch.StartNew();
            int resolvedPastOldBound = 0;
            for (int i = 0; i < 24; i++)
            {
                EscapeTrajectoryTerminal.ResetCarryPathCacheForTesting();
                double munPhase = 2.0 * Math.PI * i / 24.0;
                EscapeSpawnConicResolution r = EscapeTrajectoryTerminal.ResolveAtUT(
                    Minmus9Debris(), KerbinSystem(munPhase), Minmus9LateSpawnUT, Minmus9DebrisEndUT);
                AssertCarryFollowedThePath(r);
                if (r.Resolved && r.SoiTransitions > 8)
                    resolvedPastOldBound++;
            }
            watch.Stop();

            Assert.True(resolvedPastOldBound >= 5, "resolved past 8 transitions: " + resolvedPastOldBound);
            Assert.DoesNotContain(logLines, l => l.Contains("reason=soi-transition-cap"));
            Assert.True(watch.Elapsed.TotalSeconds < 10.0, "24 carries took " + watch.Elapsed);
        }

        [Fact]
        public void Moho1Debris_SearchesTheWholeGapForAMohoEncounter()
        {
            var watch = Stopwatch.StartNew();
            EscapeSpawnConicResolution r = EscapeTrajectoryTerminal.ResolveAtUT(
                Moho1Debris(), InnerSystem(), Moho1SpawnUT, Moho1DebrisEndUT);
            watch.Stop();

            AssertCarryFollowedThePath(r);
            Assert.True(r.Resolved, r.RefusalReason);
            Assert.DoesNotContain(logLines, l => l.Contains("Child entry search incomplete"));
            Assert.True(watch.Elapsed.TotalSeconds < 10.0, "carry took " + watch.Elapsed);
        }

        [Fact]
        public void ARetryReadsTheComputedPath_NotANewCarry()
        {
            EscapeSpawnConicResolution first = EscapeTrajectoryTerminal.ResolveAtUT(
                Moho1Debris(), InnerSystem(), Moho1SpawnUT, Moho1DebrisEndUT);
            EscapeSpawnConicResolution retry = EscapeTrajectoryTerminal.ResolveAtUT(
                Moho1Debris(), InnerSystem(), Moho1SpawnUT + 60.0, Moho1DebrisEndUT);

            Assert.Equal(1, logLines.FindAll(l => l.Contains("Spawn carry path computed")).Count);
            Assert.Equal(1, EscapeTrajectoryTerminal.CarryPathCacheCountForTesting);
            Assert.Equal(first.Resolved, retry.Resolved);
            Assert.Equal(first.BodyName, retry.BodyName);
            Assert.Equal(first.Segment.semiMajorAxis, retry.Segment.semiMajorAxis);
        }

        [Fact]
        public void ASpawnPastThePath_CarriesAgain_AndOtherBodiesAreAnotherPath()
        {
            EscapeTrajectoryTerminal.ResolveAtUT(Moho1Debris(), InnerSystem(), Moho1SpawnUT, Moho1DebrisEndUT);
            // Far past the computed path's horizon (10 % of the gap past the spawn UT).
            EscapeTrajectoryTerminal.ResolveAtUT(Moho1Debris(), InnerSystem(), Moho1SpawnUT + 5.0e6, Moho1DebrisEndUT);
            Assert.Equal(2, logLines.FindAll(l => l.Contains("Spawn carry path computed")).Count);

            Dictionary<string, ExtrapolationBody> moved = InnerSystem();
            moved["Moho"].ParentFrameState = OnRails(
                Elements("Sun", 7.0, 0.2, 5263138304.0, 70.0, 15.0, 0.5, 0.0), SunMu);
            Assert.NotEqual(
                EscapeTrajectoryTerminal.BuildCarryPathKey(Moho1Debris(), Moho1DebrisEndUT, InnerSystem(), null, null),
                EscapeTrajectoryTerminal.BuildCarryPathKey(Moho1Debris(), Moho1DebrisEndUT, moved, null, null));
            Assert.Equal(
                EscapeTrajectoryTerminal.BuildCarryPathKey(Moho1Debris(), Moho1DebrisEndUT, InnerSystem(), null, null),
                EscapeTrajectoryTerminal.BuildCarryPathKey(Moho1Debris(), Moho1DebrisEndUT, InnerSystem(), null, null));
        }

        [Fact]
        public void CarryPathAnswers_PastItsHorizon_OnlyForAPathThatEndedEarly()
        {
            var reachedHorizon = new ExtrapolationResult { terminalUT = 1000.0 };
            Assert.True(EscapeTrajectoryTerminal.CarryPathAnswers(reachedHorizon, 1000.0, 999.0));
            Assert.True(EscapeTrajectoryTerminal.CarryPathAnswers(reachedHorizon, 1000.0, 1000.0));
            Assert.False(EscapeTrajectoryTerminal.CarryPathAnswers(reachedHorizon, 1000.0, 1001.0));

            var crashed = new ExtrapolationResult { terminalUT = 500.0, terminalState = TerminalState.Destroyed };
            Assert.True(EscapeTrajectoryTerminal.CarryPathAnswers(crashed, 1000.0, 5000.0));

            var searchStopped = new ExtrapolationResult
            {
                terminalUT = 1000.0,
                childEntrySearchIncomplete = true,
                childEntrySearchStoppedUT = 400.0,
            };
            Assert.True(EscapeTrajectoryTerminal.CarryPathAnswers(searchStopped, 1000.0, 5000.0));

            var failed = new ExtrapolationResult
            {
                terminalUT = 1000.0,
                failureReason = ExtrapolationFailureReason.DegenerateStateVector,
            };
            Assert.True(EscapeTrajectoryTerminal.CarryPathAnswers(failed, 1000.0, 5000.0));

            var softFallback = new ExtrapolationResult
            {
                terminalUT = 1000.0,
                failureReason = ExtrapolationFailureReason.PqsUnavailable,
            };
            Assert.False(EscapeTrajectoryTerminal.CarryPathAnswers(softFallback, 1000.0, 5000.0));
        }

        private static BallisticStateVector StartState(OrbitSegment seed, double mu, double ut)
        {
            Assert.True(BallisticExtrapolator.TryPropagate(seed, mu, ut, out Vector3d p, out Vector3d v));
            return new BallisticStateVector { ut = ut, bodyName = seed.bodyName, position = p, velocity = v };
        }

        [Fact]
        public void TotalSampleBudget_IsSharedByEveryConicOfOneRun()
        {
            // The Minmus debris' carry meets the Mun several times. The path is chaotic (the
            // runtime's floating point picks the Mun phase whose path it is), so the bound is
            // taken from the run itself: one sample short of what the whole carry spent stops
            // it, although the per-conic budget is far above what any conic spent.
            BallisticStateVector start = StartState(Minmus9Debris(), KerbinMu, Minmus9DebrisEndUT);
            ExtrapolationLimits limits = ExtrapolationLimits.Default;
            limits.maxHorizonYears = (Minmus9LateSpawnUT - Minmus9DebrisEndUT) / BallisticExtrapolator.SecondsPerYear;
            limits.maxSoiTransitions = EscapeTrajectoryTerminal.SpawnCarryMaxSoiTransitions;
            limits.maxChildEntrySamples = EscapeTrajectoryTerminal.SpawnCarryMaxChildEntrySamples;

            Dictionary<string, ExtrapolationBody> bodies = null;
            ExtrapolationResult unbounded = default(ExtrapolationResult);
            for (int i = 0; i < 24 && bodies == null; i++)
            {
                Dictionary<string, ExtrapolationBody> candidate = KerbinSystem(2.0 * Math.PI * i / 24.0);
                ExtrapolationResult r = BallisticExtrapolator.Extrapolate(
                    start, candidate, limits, warnOnSubSurfaceStart: false, stopOnFinalConic: false);
                if (!r.childEntrySearchIncomplete && r.segments.Count >= 4 && r.childEntrySamplesSpent > 1)
                {
                    bodies = candidate;
                    unbounded = r;
                }
            }
            Assert.NotNull(bodies);
            Assert.True(unbounded.childEntrySamplesSpent < limits.maxChildEntrySamples);

            limits.maxTotalChildEntrySamples = unbounded.childEntrySamplesSpent - 1;
            ExtrapolationResult bounded = BallisticExtrapolator.Extrapolate(
                start, bodies, limits, warnOnSubSurfaceStart: false, stopOnFinalConic: false);
            Assert.True(bounded.childEntrySearchIncomplete);
            Assert.True(bounded.childEntrySamplesSpent <= limits.maxTotalChildEntrySamples);
            Assert.True(bounded.childEntrySearchStoppedUT > Minmus9DebrisEndUT
                && bounded.childEntrySearchStoppedUT < Minmus9LateSpawnUT,
                "stoppedUT=" + bounded.childEntrySearchStoppedUT);
        }

        [Fact]
        public void BudgetSpentInsideTheBand_ReportsTheUTTheSearchReached()
        {
            // A polar circular orbit wholly inside the band of an eccentric moon: the search
            // runs as one window from the start, and a spent budget reports how far it got,
            // not the start (a spawn before that UT is not refused).
            var bodies = new Dictionary<string, ExtrapolationBody>
            {
                ["Sun"] = Sun(),
                ["Kerbin"] = Kerbin(),
                ["Mun"] = new ExtrapolationBody
                {
                    Name = "Mun",
                    ParentBodyName = "Kerbin",
                    GravitationalParameter = 6.5138398e10,
                    Radius = 200000.0,
                    SphereOfInfluence = 2429559.1,
                    ParentFrameState = OnRails(Elements("Kerbin", 0.0, 0.5, 12000000.0, 0.0, 0.0, 0.0, 0.0), KerbinMu),
                },
            };
            OrbitSegment craft = Elements("Kerbin", 90.0, 0.0, 10000000.0, 90.0, 0.0, 0.0, 1000.0);
            ExtrapolationLimits limits = ExtrapolationLimits.Default;
            limits.maxHorizonYears = 2.0e6 / BallisticExtrapolator.SecondsPerYear;
            limits.maxChildEntrySamples = 64;

            ExtrapolationResult r = BallisticExtrapolator.Extrapolate(
                StartState(craft, KerbinMu, 1000.0), bodies, limits, warnOnSubSurfaceStart: false,
                stopOnFinalConic: false);

            Assert.True(r.childEntrySearchIncomplete);
            Assert.True(r.childEntrySearchStoppedUT > 1000.0 + 10000.0, "stoppedUT=" + r.childEntrySearchStoppedUT);
            Assert.Contains(logLines, l => l.Contains("Child entry search (conic inside band): child=Mun found=False"));
        }

        [Fact]
        public void CarryPathCache_EvictsTheOldestPathWhenFull()
        {
            var sunOnly = new Dictionary<string, ExtrapolationBody> { ["Sun"] = Sun() };
            int n = EscapeTrajectoryTerminal.CarryPathCacheCapacity;
            for (int i = 0; i <= n; i++)
            {
                OrbitSegment seed = Elements("Sun", 0.0, 0.1, 1.0e10, 0.0, 0.0, 0.0, 1000.0 + i);
                EscapeTrajectoryTerminal.ResolveAtUT(seed, sunOnly, 1.0e6, double.NaN);
            }
            Assert.Equal(n, EscapeTrajectoryTerminal.CarryPathCacheCountForTesting);

            logLines.Clear();
            // The newest path is still there; the first one was evicted and is carried again.
            EscapeTrajectoryTerminal.ResolveAtUT(
                Elements("Sun", 0.0, 0.1, 1.0e10, 0.0, 0.0, 0.0, 1000.0 + n), sunOnly, 1.0e6, double.NaN);
            Assert.DoesNotContain(logLines, l => l.Contains("Spawn carry path computed"));
            EscapeTrajectoryTerminal.ResolveAtUT(
                Elements("Sun", 0.0, 0.1, 1.0e10, 0.0, 0.0, 0.0, 1000.0), sunOnly, 1.0e6, double.NaN);
            Assert.Contains(logLines, l => l.Contains("Spawn carry path computed"));
        }

        [Fact]
        public void DefaultLimits_KeepTheFinalizerBudget()
        {
            Assert.Equal(8, ExtrapolationLimits.Default.maxSoiTransitions);
            Assert.Equal(BallisticExtrapolator.MaxChildEntrySamples,
                BallisticExtrapolator.ResolveChildEntrySampleBudget(ExtrapolationLimits.Default));
            Assert.Equal(BallisticExtrapolator.MaxChildEntrySamples,
                BallisticExtrapolator.ResolveChildEntrySampleBudget(ExtrapolationLimits.Default, 1 << 30));
            ExtrapolationLimits carry = ExtrapolationLimits.Default;
            carry.maxChildEntrySamples = EscapeTrajectoryTerminal.SpawnCarryMaxChildEntrySamples;
            Assert.Equal(EscapeTrajectoryTerminal.SpawnCarryMaxChildEntrySamples,
                BallisticExtrapolator.ResolveChildEntrySampleBudget(carry));
            carry.maxTotalChildEntrySamples = 1000;
            Assert.Equal(1000, BallisticExtrapolator.ResolveChildEntrySampleBudget(carry, 0));
            Assert.Equal(400, BallisticExtrapolator.ResolveChildEntrySampleBudget(carry, 600));
            Assert.Equal(0, BallisticExtrapolator.ResolveChildEntrySampleBudget(carry, 5000));
        }
    }
}
