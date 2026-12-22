using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A closed terminal orbit spawned after its epoch whose conic can reach a child body's
    /// sphere is carried through patched conics instead of two-body (todo
    /// TERMINAL-ORBIT-SPAWN-IGNORES-MOON): the reach predicate, the carry outcomes (encounter,
    /// impact refusal, incomplete encounter search over a long gap) and the live wiring.
    /// </summary>
    [Collection("Sequential")]
    public class ClosedTerminalOrbitCarryTests : IDisposable
    {
        private const double KerbinMu = 3.5316e12;
        private const double KerbinRadius = 600000.0;
        private const double KerbinAtmosphere = 70000.0;
        private const double KerbinSoi = 84159286.0;
        private const double MunMu = 6.5138398e10;
        private const double MunRadius = 200000.0;
        private const double MunSoi = 2429559.1;
        private const double MunOrbitRadius = 12000000.0;
        private const double SunMu = 1.1723328e18;
        private const double SunRadius = 261600000.0;

        // Recording #288 "Minmus 8 - CL2 Debris" (steam-camera-test4, 2026-12-13).
        private const double DebrisSma = 6407480.3;
        private const double DebrisEcc = 0.8908;
        private const double DebrisMeanAnomalyAtEpoch = 0.018319;
        private const double DebrisEpoch = 3366794.317;
        private const double DebrisEndUT = 3366794.257;
        private const double DebrisSpawnUT = 3399295.9;
        private const double LoggedMunDistance = 391000.0;

        private readonly List<string> logLines = new List<string>();

        public ClosedTerminalOrbitCarryTests()
        {
            EscapeTrajectoryTerminal.ResetCarryPathCacheForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static double Magnitude(Vector3d v)
        {
            return Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
        }

        /// <summary>
        /// Kerbin, the Sun and a Mun on a circular equatorial orbit whose angle (in the
        /// extrapolator's Zup parent frame) is <paramref name="munAngleAtReferenceUT"/> at
        /// <paramref name="referenceUT"/>.
        /// </summary>
        private static Dictionary<string, ExtrapolationBody> KerbinSystem(
            double referenceUT, double munAngleAtReferenceUT)
        {
            double n = Math.Sqrt(KerbinMu / (MunOrbitRadius * MunOrbitRadius * MunOrbitRadius));
            return new Dictionary<string, ExtrapolationBody>
            {
                ["Sun"] = new ExtrapolationBody
                {
                    Name = "Sun",
                    GravitationalParameter = SunMu,
                    Radius = SunRadius,
                },
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin",
                    ParentBodyName = "Sun",
                    GravitationalParameter = KerbinMu,
                    Radius = KerbinRadius,
                    AtmosphereDepth = KerbinAtmosphere,
                    SphereOfInfluence = KerbinSoi,
                    ParentFrameState = (double ut, out Vector3d position, out Vector3d velocity) =>
                    {
                        position = new Vector3d(13599840256.0, 0.0, 0.0);
                        velocity = new Vector3d(0.0, 9284.5, 0.0);
                    },
                },
                ["Mun"] = new ExtrapolationBody
                {
                    Name = "Mun",
                    ParentBodyName = "Kerbin",
                    GravitationalParameter = MunMu,
                    Radius = MunRadius,
                    SphereOfInfluence = MunSoi,
                    ParentFrameState = (double ut, out Vector3d position, out Vector3d velocity) =>
                    {
                        double theta = munAngleAtReferenceUT + n * (ut - referenceUT);
                        position = new Vector3d(
                            MunOrbitRadius * Math.Cos(theta), MunOrbitRadius * Math.Sin(theta), 0.0);
                        velocity = new Vector3d(
                            -MunOrbitRadius * n * Math.Sin(theta), MunOrbitRadius * n * Math.Cos(theta), 0.0);
                    },
                },
            };
        }

        private static Vector3d MunPosition(Dictionary<string, ExtrapolationBody> bodies, double ut)
        {
            bodies["Mun"].ParentFrameState(ut, out Vector3d position, out _);
            return position;
        }

        /// <summary>The debris recording's terminal orbit (equatorial, prograde).</summary>
        private static OrbitSegment DebrisTerminal()
        {
            return new OrbitSegment
            {
                startUT = DebrisEpoch,
                endUT = DebrisEpoch,
                inclination = 0.0,
                eccentricity = DebrisEcc,
                semiMajorAxis = DebrisSma,
                longitudeOfAscendingNode = 0.0,
                argumentOfPeriapsis = 0.0,
                meanAnomalyAtEpoch = DebrisMeanAnomalyAtEpoch,
                epoch = DebrisEpoch,
                bodyName = "Kerbin",
                isPredicted = true,
            };
        }

        /// <summary>
        /// The Kerbin system with the Mun placed where the logged spawn found it: the debris'
        /// two-body Kerbin position at the spawn UT sits 391 km from the Mun's centre.
        /// </summary>
        private static Dictionary<string, ExtrapolationBody> LoggedSpawnSystem(out Vector3d twoBodyAtSpawn)
        {
            Assert.True(BallisticExtrapolator.TryPropagate(
                DebrisTerminal(), KerbinMu, DebrisSpawnUT, out twoBodyAtSpawn, out _));
            double r = Magnitude(twoBodyAtSpawn);
            double cosOffset = (r * r + MunOrbitRadius * MunOrbitRadius - LoggedMunDistance * LoggedMunDistance)
                / (2.0 * r * MunOrbitRadius);
            double munAngle = Math.Atan2(twoBodyAtSpawn.y, twoBodyAtSpawn.x) + Math.Acos(cosOffset);
            return KerbinSystem(DebrisSpawnUT, munAngle);
        }

        /// <summary>The conic of a state at <paramref name="epoch"/> as a recorded terminal orbit.</summary>
        private static OrbitSegment SegmentFromState(
            string body, double gravParameter, Vector3d position, Vector3d velocity, double epoch)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                position, velocity, gravParameter, epoch, out BallisticExtrapolator.TwoBodyOrbit o));
            const double radToDeg = 180.0 / Math.PI;
            var seg = new OrbitSegment
            {
                startUT = epoch,
                endUT = epoch,
                inclination = o.Inclination * radToDeg,
                eccentricity = o.Eccentricity,
                semiMajorAxis = o.SemiMajorAxis,
                longitudeOfAscendingNode = o.LongitudeOfAscendingNode * radToDeg,
                argumentOfPeriapsis = o.ArgumentOfPeriapsis * radToDeg,
                meanAnomalyAtEpoch = o.MeanAnomalyAtEpoch,
                epoch = o.Epoch,
                bodyName = body,
            };
            Assert.True(BallisticExtrapolator.TryPropagate(seg, gravParameter, epoch, out Vector3d p, out _));
            Assert.True(Magnitude(p - position) < 0.05,
                "segment must reproduce the state, off by " + Magnitude(p - position));
            return seg;
        }

        #region the logged debris spawn

        [Fact]
        public void LoggedDebris_TwoBodyPropagation_LandsInsideTheMunSphere()
        {
            // The defect's geometry: the closed Kerbin conic carried two-body to the spawn UT
            // sits inside the Mun's sphere.
            Dictionary<string, ExtrapolationBody> bodies = LoggedSpawnSystem(out Vector3d twoBody);

            double fromMun = Magnitude(twoBody - MunPosition(bodies, DebrisSpawnUT));
            Assert.InRange(fromMun, LoggedMunDistance - 1.0, LoggedMunDistance + 1.0);
            Assert.True(fromMun < MunSoi);
            Assert.InRange(Magnitude(twoBody) - KerbinRadius, 11.0e6, 11.4e6);
        }

        [Fact]
        public void LoggedDebris_IsCarried_AndNeverSpawnsOnAKerbinConicInsideTheMunSphere()
        {
            Dictionary<string, ExtrapolationBody> bodies = LoggedSpawnSystem(out _);

            ClosedTerminalOrbitCarryDecision d = ClosedTerminalOrbitCarry.Decide(
                DebrisTerminal(), bodies, DebrisSpawnUT, DebrisEndUT);

            Assert.True(d.Carry, d.SkipReason);
            Assert.Equal("Mun", d.ReachableChildName);
            EscapeSpawnConicResolution r = d.Resolution;
            if (r.Resolved && r.BodyName == "Kerbin")
            {
                Assert.True(r.SoiTransitions >= 2, "a Kerbin result must come back out of the Mun sphere");
                Assert.True(BallisticExtrapolator.TryPropagate(
                    r.Segment, KerbinMu, DebrisSpawnUT, out Vector3d p, out _));
                Assert.True(Magnitude(p - MunPosition(bodies, DebrisSpawnUT)) > MunSoi,
                    "a Kerbin-frame spawn must not sit inside the Mun sphere");
            }
            else if (r.Resolved)
            {
                Assert.Contains(r.BodyName, new[] { "Mun", "Sun" });
                Assert.True(r.SoiTransitions >= 1);
            }
            else
            {
                Assert.False(string.IsNullOrEmpty(r.RefusalReason));
            }

            Assert.Contains("carried=True child=Mun", ClosedTerminalOrbitCarry.Describe(d, DebrisSpawnUT));
        }

        [Fact]
        public void LoggedDebris_CarryMeetsTheMunAndFallsOntoIt_IsRefused()
        {
            Dictionary<string, ExtrapolationBody> bodies = LoggedSpawnSystem(out _);

            ClosedTerminalOrbitCarryDecision d = ClosedTerminalOrbitCarry.Decide(
                DebrisTerminal(), bodies, DebrisSpawnUT, DebrisEndUT);

            // With the Mun placed where the logged spawn found it, the debris enters the Mun's
            // sphere about 2.1 hours before the spawn UT and falls onto the Mun: the spawn is
            // refused instead of placing it on a Kerbin conic (where stock crashed it).
            Assert.True(d.Carry);
            Assert.False(d.Resolution.Resolved, EscapeTrajectoryTerminal.Describe(d.Resolution, DebrisSpawnUT));
            Assert.Equal(EscapeTrajectoryTerminal.RefusalImpactsBeforeSpawn, d.Resolution.RefusalReason);
            Assert.Equal("Mun", d.Resolution.BodyName);
            Assert.InRange(d.Resolution.RefusalUT, DebrisEndUT, DebrisSpawnUT);
            Assert.Contains(logLines, l => l.Contains("[Extrapolator]")
                && l.Contains("SOI transition: parent=Kerbin child=Mun"));
        }

        #endregion

        #region a conic that cannot reach the Mun keeps the two-body path

        [Fact]
        public void LowOrbit_CannotReachTheMun_IsNotCarried()
        {
            OrbitSegment low = DebrisTerminal();
            low.semiMajorAxis = 800000.0;
            low.eccentricity = 0.1;
            Dictionary<string, ExtrapolationBody> bodies = KerbinSystem(DebrisSpawnUT, 0.0);

            ClosedTerminalOrbitCarryDecision d = ClosedTerminalOrbitCarry.Decide(
                low, bodies, DebrisSpawnUT, DebrisEndUT);

            Assert.False(d.Carry);
            Assert.Equal(ClosedTerminalOrbitCarry.SkipNoChildInReach, d.SkipReason);
            Assert.Null(d.ReachableChildName);
            Assert.False(d.Resolution.Resolved);
            Assert.Null(d.Resolution.BodyName);
            Assert.DoesNotContain(logLines, l => l.Contains("[Extrapolator]"));
        }

        [Fact]
        public void ReachingConic_SpawnAtItsOwnEpoch_IsNotCarried()
        {
            ClosedTerminalOrbitCarryDecision d = ClosedTerminalOrbitCarry.Decide(
                DebrisTerminal(), KerbinSystem(DebrisSpawnUT, 0.0), DebrisEpoch, DebrisEndUT);

            Assert.False(d.Carry);
            Assert.Equal(ClosedTerminalOrbitCarry.SkipNoTimeToCarry, d.SkipReason);
        }

        [Fact]
        public void OpenOrUnusableConic_IsNotCarried()
        {
            OrbitSegment open = DebrisTerminal();
            open.semiMajorAxis = -6407480.3;
            open.eccentricity = 1.2;
            Assert.Equal(ClosedTerminalOrbitCarry.SkipNotClosedConic,
                ClosedTerminalOrbitCarry.Decide(open, KerbinSystem(0.0, 0.0), DebrisSpawnUT, DebrisEndUT).SkipReason);

            OrbitSegment noBody = DebrisTerminal();
            noBody.bodyName = null;
            Assert.Equal(ClosedTerminalOrbitCarry.SkipNotClosedConic,
                ClosedTerminalOrbitCarry.Decide(noBody, KerbinSystem(0.0, 0.0), DebrisSpawnUT, DebrisEndUT).SkipReason);

            OrbitSegment unknownBody = DebrisTerminal();
            unknownBody.bodyName = "Nowhere";
            Assert.Equal(ClosedTerminalOrbitCarry.SkipMissingBody,
                ClosedTerminalOrbitCarry.Decide(unknownBody, KerbinSystem(0.0, 0.0), DebrisSpawnUT, DebrisEndUT).SkipReason);
        }

        [Theory]
        // Debris conic [699.7 km, 12115 km] vs the Mun band [9570 km, 14430 km].
        [InlineData(699700.0, 12115260.0, 12000000.0, 12000000.0, 2429559.1, true)]
        // Low orbit far inside the band.
        [InlineData(720000.0, 880000.0, 12000000.0, 12000000.0, 2429559.1, false)]
        // Apoapsis just short of the band's low edge.
        [InlineData(700000.0, 9500000.0, 12000000.0, 12000000.0, 2429559.1, false)]
        // Apoapsis just inside the band's low edge.
        [InlineData(700000.0, 9600000.0, 12000000.0, 12000000.0, 2429559.1, true)]
        // Periapsis beyond the band's high edge.
        [InlineData(15000000.0, 20000000.0, 12000000.0, 12000000.0, 2429559.1, false)]
        // An eccentric child: its apoapsis widens the band.
        [InlineData(15000000.0, 20000000.0, 10000000.0, 13000000.0, 2429559.1, true)]
        // No sphere.
        [InlineData(699700.0, 12115260.0, 12000000.0, 12000000.0, 0.0, false)]
        // Unknown child orbit: carried (the carry decides).
        [InlineData(699700.0, 12115260.0, double.NaN, double.NaN, 2429559.1, true)]
        public void RadiusRangeReachesChildBand_Cases(
            double peri, double apo, double childPeri, double childApo, double soi, bool expected)
        {
            Assert.Equal(expected,
                ClosedTerminalOrbitCarry.RadiusRangeReachesChildBand(peri, apo, childPeri, childApo, soi));
        }

        [Fact]
        public void HasTimeToCarry_StartsAtTheLaterOfEpochAndRecordingEnd()
        {
            OrbitSegment seg = DebrisTerminal();
            Assert.True(ClosedTerminalOrbitCarry.HasTimeToCarry(seg, DebrisEpoch + 1.0, DebrisEndUT));
            Assert.False(ClosedTerminalOrbitCarry.HasTimeToCarry(seg, DebrisEpoch, DebrisEndUT));
            Assert.False(ClosedTerminalOrbitCarry.HasTimeToCarry(seg, DebrisEpoch + 50.0, DebrisEpoch + 60.0));
            Assert.False(ClosedTerminalOrbitCarry.HasTimeToCarry(seg, double.NaN, DebrisEndUT));
            Assert.Equal(DebrisEpoch + 60.0, ClosedTerminalOrbitCarry.ResolveCarryStartUT(seg, DebrisEpoch + 60.0));
            Assert.Equal(DebrisEpoch, ClosedTerminalOrbitCarry.ResolveCarryStartUT(seg, double.NaN));
        }

        #endregion

        #region refusals

        /// <summary>
        /// A transfer from a 100 km periapsis to an apoapsis on the Mun's orbit, the Mun arriving
        /// at the apoapsis point with the vessel: it falls into the Mun.
        /// </summary>
        private static OrbitSegment MunImpactTransfer(out Dictionary<string, ExtrapolationBody> bodies, out double apoapsisUT)
        {
            const double epoch = 1000.0;
            double periapsisRadius = KerbinRadius + 100000.0;
            double a = (periapsisRadius + MunOrbitRadius) / 2.0;
            double vp = Math.Sqrt(KerbinMu * (2.0 / periapsisRadius - 1.0 / a));
            OrbitSegment seg = SegmentFromState(
                "Kerbin", KerbinMu,
                new Vector3d(periapsisRadius, 0.0, 0.0),
                new Vector3d(0.0, vp, 0.0),
                epoch);
            double period = 2.0 * Math.PI * Math.Sqrt(a * a * a / KerbinMu);
            apoapsisUT = epoch + period / 2.0;
            bodies = KerbinSystem(apoapsisUT, Math.PI);
            return seg;
        }

        [Fact]
        public void TransferThatFallsIntoTheMun_IsRefused()
        {
            OrbitSegment seg = MunImpactTransfer(out Dictionary<string, ExtrapolationBody> bodies, out double apoapsisUT);
            double spawnUT = apoapsisUT + 20000.0;

            ClosedTerminalOrbitCarryDecision d = ClosedTerminalOrbitCarry.Decide(seg, bodies, spawnUT, seg.epoch);

            Assert.True(d.Carry, d.SkipReason);
            Assert.Equal("Mun", d.ReachableChildName);
            Assert.False(d.Resolution.Resolved);
            Assert.Equal(EscapeTrajectoryTerminal.RefusalImpactsBeforeSpawn, d.Resolution.RefusalReason);
            Assert.Equal("Mun", d.Resolution.BodyName);
            Assert.True(d.Resolution.RefusalUT < spawnUT);
            Assert.Contains("reason=" + EscapeTrajectoryTerminal.RefusalImpactsBeforeSpawn,
                ClosedTerminalOrbitCarry.Describe(d, spawnUT));
        }

        [Fact]
        public void TransferBeforeTheEncounter_StaysOnTheRecordedConic()
        {
            OrbitSegment seg = MunImpactTransfer(out Dictionary<string, ExtrapolationBody> bodies, out _);
            double spawnUT = seg.epoch + 600.0;

            ClosedTerminalOrbitCarryDecision d = ClosedTerminalOrbitCarry.Decide(seg, bodies, spawnUT, seg.epoch);

            Assert.True(d.Carry);
            Assert.True(d.Resolution.Resolved, d.Resolution.RefusalReason);
            Assert.Equal("Kerbin", d.Resolution.BodyName);
            Assert.Equal(0, d.Resolution.SoiTransitions);
            Assert.Equal(seg.semiMajorAxis, d.Resolution.Segment.semiMajorAxis);
            Assert.Equal(seg.meanAnomalyAtEpoch, d.Resolution.Segment.meanAnomalyAtEpoch);
            Assert.Equal(seg.epoch, d.Resolution.Segment.epoch);
        }

        [Fact]
        public void LongGapWhoseEncounterSearchRunsOutOfBudget_IsRefused()
        {
            // A polar orbit whose radius range reaches the Mun's band only near its apoapsis
            // over the pole, far from the Mun's equatorial orbit: no encounter ever happens, and
            // over tens of thousands of years of revolutions the encounter search spends its
            // sample budget.
            OrbitSegment polar = DebrisTerminal();
            polar.inclination = 90.0;
            polar.argumentOfPeriapsis = 90.0;
            polar.epoch = 1000.0;
            polar.startUT = 1000.0;
            polar.endUT = 1000.0;
            Dictionary<string, ExtrapolationBody> bodies = KerbinSystem(0.0, 0.0);
            // Far past what the spawn carry's search budget covers (a 5e9 s gap now completes).
            double spawnUT = polar.epoch + 5.0e11;

            ClosedTerminalOrbitCarryDecision d = ClosedTerminalOrbitCarry.Decide(polar, bodies, spawnUT, polar.epoch);

            Assert.True(d.Carry, d.SkipReason);
            Assert.False(d.Resolution.Resolved);
            Assert.Equal(EscapeTrajectoryTerminal.RefusalChildEncounterSearchIncomplete, d.Resolution.RefusalReason);
            Assert.True(d.Resolution.RefusalUT > polar.epoch && d.Resolution.RefusalUT < spawnUT);
            Assert.Contains(logLines, l => l.Contains("[Extrapolator]")
                && l.Contains("Child entry search incomplete: body=Kerbin"));
        }

        [Fact]
        public void ShortGapOnTheSameNoEncounterOrbit_KeepsTheRecordedConic()
        {
            OrbitSegment polar = DebrisTerminal();
            polar.inclination = 90.0;
            polar.argumentOfPeriapsis = 90.0;
            polar.epoch = 1000.0;
            polar.startUT = 1000.0;
            polar.endUT = 1000.0;
            double spawnUT = polar.epoch + 200000.0;

            ClosedTerminalOrbitCarryDecision d = ClosedTerminalOrbitCarry.Decide(
                polar, KerbinSystem(0.0, 0.0), spawnUT, polar.epoch);

            Assert.True(d.Carry);
            Assert.True(d.Resolution.Resolved, d.Resolution.RefusalReason);
            Assert.Equal("Kerbin", d.Resolution.BodyName);
            Assert.Equal(0, d.Resolution.SoiTransitions);
            Assert.Equal(polar.meanAnomalyAtEpoch, d.Resolution.Segment.meanAnomalyAtEpoch);
        }

        #endregion

        #region live wiring

        [Fact]
        public void Wiring_OrbitingBuild_CarriesBeforeTheBodyCheck_AndTheSpawnBodyFollows()
        {
            string src = Source("Controllers", "VesselSpawner.TerminalOrbit.cs");

            string build = Body(src,
                "internal static bool TryBuildRecordedTerminalOrbitForSpawn(\n            Recording rec, CelestialBody body, double ut, out Orbit orbit,\n            out string seedSource)");
            int escape = build.IndexOf("TryBuildEscapeTerminalOrbitForSpawn(", StringComparison.Ordinal);
            int seed = build.IndexOf("TryResolveTerminalOrbitSeed(", StringComparison.Ordinal);
            int carry = build.IndexOf("TryCarryClosedTerminalOrbit(", StringComparison.Ordinal);
            int mismatch = build.IndexOf("string.Equals(body.name, orbitBodyName", StringComparison.Ordinal);
            Assert.True(escape >= 0 && escape < seed && seed < carry && carry < mismatch,
                "the Orbiting build resolves its seed, then the carry, before the two-body body check");

            string bodyResolve = Body(src, "internal static CelestialBody ResolveEscapeSpawnBody(");
            Assert.Contains("return ResolveClosedOrbitCarrySpawnBody(rec, defaultBody, ut);", bodyResolve);

            string gate = Body(src, "private static bool TryCarryClosedTerminalOrbit(");
            int live = gate.IndexOf("LiveBodyHasChildSphereInReach(seed)", StringComparison.Ordinal);
            int table = gate.IndexOf("TryBuildExtrapolationBodies(", StringComparison.Ordinal);
            int decide = gate.IndexOf("ClosedTerminalOrbitCarry.Decide(", StringComparison.Ordinal);
            Assert.True(live >= 0 && live < table && table < decide,
                "a conic with no child in reach never builds the body table");
        }

        private static string Source(string folder, string file)
        {
            string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", folder, file));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path)).Replace("\r", "");
        }

        private static string Body(string source, string signature)
        {
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, signature + " not found");
            int open = source.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}' && --depth == 0)
                    return source.Substring(start, i - start + 1);
            }
            throw new InvalidOperationException(signature + " body is unterminated");
        }

        #endregion
    }
}
