using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek;
using Parsek.Rendering;
using UnityEngine;
using Xunit;

namespace Parsek.Tests.Rendering
{
    /// <summary>
    /// Phase 7 (design doc §13.1, §18 Phase 7) tests for the render-time
    /// effective-altitude helper <c>ParsekFlight.ResolvePhase7EffectiveAltitude</c>.
    /// The recorder-side population happens inside KSP's vessel sampling loop
    /// and is exercised by the in-game test
    /// <c>Pipeline_Terrain_RoverClearance_StaysConstant</c>; the xUnit tests
    /// here pin the pure render-time math.
    /// </summary>
    [Collection("Sequential")]
    public class FlightRecorderTerrainTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly CelestialBody fakeKerbin;

        public FlightRecorderTerrainTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekFlight.InvalidateTailLiftPlanCache();
            TerrainCacheBuckets.ResetForTesting();
            fakeKerbin = TestBodyRegistry.CreateBody("Kerbin", radius: 600000.0, gravParameter: 3.5316e12);
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekFlight.InvalidateTailLiftPlanCache();
            TerrainCacheBuckets.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
        }

        // ----- NaN clearance ⇒ legacy fall-through -----

        [Fact]
        public void ResolvePhase7EffectiveAltitude_NaNClearance_ReturnsRecordedAltitude()
        {
            // Resolver should never be called when clearance is NaN.
            int resolverCalls = 0;
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) =>
            {
                resolverCalls++;
                return 50.0;
            };

            double effective = ParsekFlight.ResolvePhase7EffectiveAltitude(
                fakeKerbin, 0.0, 0.0,
                recordedAltitude: 100.0,
                recordedGroundClearance: double.NaN,
                referenceFrame: ReferenceFrame.Absolute);

            Assert.Equal(100.0, effective);
            Assert.Equal(0, resolverCalls);
        }

        // ----- finite clearance ⇒ effective = current_terrain + clearance -----

        [Fact]
        public void ResolvePhase7EffectiveAltitude_FiniteClearance_AppliesTerrainPlusClearance()
        {
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => 75.0;

            double effective = ParsekFlight.ResolvePhase7EffectiveAltitude(
                fakeKerbin, 0.0, 0.0,
                recordedAltitude: 80.0,         // would have been used in legacy path
                recordedGroundClearance: 1.5,   // 1.5 m above current terrain
                referenceFrame: ReferenceFrame.Absolute);

            // current_terrain (75.0) + clearance (1.5) = 76.5
            Assert.Equal(76.5, effective);
        }

        [Fact]
        public void ResolvePhase7EffectiveAltitude_TerrainShifted_KeepsConstantClearance()
        {
            // Recording-time terrain was 75 m at this lat/lon; rover sat 1.5 m
            // above. Playback session terrain regenerates 4 m higher (79 m),
            // but the rover should still appear 1.5 m above terrain.
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => 79.0;

            double effective = ParsekFlight.ResolvePhase7EffectiveAltitude(
                fakeKerbin, 0.0, 0.0,
                recordedAltitude: 76.5,         // recording-time root altitude
                recordedGroundClearance: 1.5,   // recording-time clearance
                referenceFrame: ReferenceFrame.Absolute);

            // Effective altitude = 79 + 1.5 = 80.5 — rover lifted 4 m so it
            // sits on the new terrain at the same clearance.
            Assert.Equal(80.5, effective);
            // Visual contract: clearance is preserved despite terrain shift.
            double effectiveClearance = effective - 79.0;
            Assert.Equal(1.5, effectiveClearance);
        }

        // ----- resolver returns NaN ⇒ fall back to recorded altitude -----

        [Fact]
        public void ResolvePhase7EffectiveAltitude_ResolverNaN_FallsBackToRecordedAltitude()
        {
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => double.NaN;

            double effective = ParsekFlight.ResolvePhase7EffectiveAltitude(
                fakeKerbin, 0.0, 0.0,
                recordedAltitude: 100.0,
                recordedGroundClearance: 2.0,
                referenceFrame: ReferenceFrame.Absolute);

            Assert.Equal(100.0, effective);
            Assert.Contains(logLines, l =>
                l.Contains("[Pipeline-Terrain]")
                && l.Contains("ResolvePhase7EffectiveAltitude")
                && l.Contains("falling back to recorded altitude"));
        }

        // ----- null body short-circuit -----

        [Fact]
        public void ResolvePhase7EffectiveAltitude_NullBody_ReturnsRecordedAltitude()
        {
            double effective = ParsekFlight.ResolvePhase7EffectiveAltitude(
                null, 0.0, 0.0,
                recordedAltitude: 50.0,
                recordedGroundClearance: 1.0,
                referenceFrame: ReferenceFrame.Absolute);
            Assert.Equal(50.0, effective);
        }

        // ----- P2-1 safety gate: non-Absolute frames must skip terrain correction -----

        [Fact]
        public void ResolvePhase7EffectiveAltitude_RelativeFrame_FiniteClearance_ReturnsRecordedAltitude()
        {
            // Recorder never writes finite clearance on a Relative-frame
            // point today, but if a future codec / merge / optimizer ever
            // does, the renderer must NOT interpret the metre-scale
            // anchor-local "latitude" / "longitude" / "altitude" fields as
            // degrees + altitude — that would project a point deep inside
            // the planet (CLAUDE.md "Rotation / world frame" notes). The
            // helper short-circuits to the recorded altitude regardless.
            // Resolver must not be called on this path.
            int resolverCalls = 0;
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) =>
            {
                resolverCalls++;
                return 999.0;
            };

            // Synthetic "Relative-frame" point: lat=120 m anchor-local x,
            // lon=-50 m anchor-local y, alt=2 m anchor-local z. If the helper
            // mistakenly applied terrain correction it would treat lat=120 as
            // 120° latitude and try to look up terrain at an invalid lat.
            double effective = ParsekFlight.ResolvePhase7EffectiveAltitude(
                fakeKerbin,
                latitude: 120.0,
                longitude: -50.0,
                recordedAltitude: 2.0,
                recordedGroundClearance: 1.5,
                referenceFrame: ReferenceFrame.Relative);

            Assert.Equal(2.0, effective);
            Assert.Equal(0, resolverCalls);
            Assert.Contains(logLines, l =>
                l.Contains("[Pipeline-Terrain]")
                && l.Contains("non-Absolute frame=Relative"));
        }

        [Fact]
        public void ResolvePhase7EffectiveAltitude_OrbitalCheckpointFrame_FiniteClearance_ReturnsRecordedAltitude()
        {
            // OrbitalCheckpoint sections have no per-point lat/lon/alt
            // payload at all (they're driven by Keplerian orbit segments).
            // Any TrajectoryPoint flagged with this frame should never
            // reach terrain correction.
            int resolverCalls = 0;
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) =>
            {
                resolverCalls++;
                return 50.0;
            };

            double effective = ParsekFlight.ResolvePhase7EffectiveAltitude(
                fakeKerbin, 0.0, 0.0,
                recordedAltitude: 78000.0,
                recordedGroundClearance: 5.0,
                referenceFrame: ReferenceFrame.OrbitalCheckpoint);

            Assert.Equal(78000.0, effective);
            Assert.Equal(0, resolverCalls);
        }

        // ----- clearance computation contract (pure math, mirrors recorder side) -----

        [Theory]
        [InlineData(100.0, 50.0, 50.0)]    // 100 m alt over 50 m terrain → 50 m clearance
        [InlineData(76.0, 75.0, 1.0)]      // rover slightly above terrain
        [InlineData(75.0, 75.0, 0.0)]      // sitting flat on terrain (valid 0 clearance)
        [InlineData(70.0, 75.0, -5.0)]     // recorded below terrain (mesh embedded)
        public void RecordedClearance_EqualsAltitudeMinusTerrain(
            double altitude, double terrainHeight, double expectedClearance)
        {
            // The recorder computes clearance as (altitude - terrainHeight).
            // Verify the symmetry: terrain_at_play + clearance reproduces
            // altitude when the play-time terrain matches the recording-time
            // terrain.
            double clearance = altitude - terrainHeight;
            Assert.Equal(expectedClearance, clearance);

            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => terrainHeight;
            double effective = ParsekFlight.ResolvePhase7EffectiveAltitude(
                fakeKerbin, 0.0, 0.0,
                recordedAltitude: altitude,
                recordedGroundClearance: clearance,
                referenceFrame: ReferenceFrame.Absolute);

            Assert.Equal(altitude, effective);
        }

        // ----- equator vs pole resolution still works (just the lat doesn't matter for the math) -----

        [Theory]
        [InlineData(0.0, 0.0)]       // equator
        [InlineData(89.999, 0.0)]    // near north pole
        [InlineData(-89.999, 180.0)] // near south pole, antimeridian
        public void ResolvePhase7EffectiveAltitude_AnyLatLon_AppliesFormula(double lat, double lon)
        {
            TerrainCacheBuckets.TerrainResolverForTesting = (name, plat, plon) => 200.0;

            double effective = ParsekFlight.ResolvePhase7EffectiveAltitude(
                fakeKerbin, lat, lon,
                recordedAltitude: 250.0,
                recordedGroundClearance: 3.0,
                referenceFrame: ReferenceFrame.Absolute);

            Assert.Equal(203.0, effective);
        }

        [Fact]
        public void ResolveEffectiveAltitudeWithTailLift_NaNClearance_AddsRampLift()
        {
            Recording rec = CreateTailLiftRecording("tail_lift_active");
            RecordingStore.AddCommittedInternal(rec);
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => 112.0;

            double effective = ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                fakeKerbin, 1.0, 2.0,
                recordedAltitude: 100.0,
                recordedGroundClearance: double.NaN,
                referenceFrame: ReferenceFrame.Absolute,
                pointUT: 85.0,
                recordingId: rec.RecordingId);

            Assert.Equal(106.0, effective);
            Assert.Contains(logLines, l =>
                l.Contains("[Pipeline-Terrain]")
                && l.Contains("TailLift active")
                && l.Contains(rec.RecordingId));
        }

        /// <summary>
        /// Dropped boosters recorded before 1.0.6 store their height above ground as the terrain
        /// height at their end. Fed with the committed fixtures, the drawn altitude of every
        /// point is the recorded one: before the fix the last 30 s rose by the whole height of
        /// the ground above sea level (todo TERRAIN-HEIGHT-AT-END-HOLDS-HEIGHT-ABOVE-GROUND).
        /// The ground is the 64.5 m measured beside the pad (terminal altitude minus the
        /// recorded clearance of the nearest rover points); 8884af4a came down off the flat area.
        /// </summary>
        [Theory]
        [InlineData("duna-park-recorded", "8884af4a14f84256b73704a97a2e5476", 61.26)]
        [InlineData("mun-orbit-recorded", "998cc41e5ce64a3681fff8df9efe802e", 64.5)]
        [InlineData("bdock-relative-recorded", "f7250fcdf9c74f1690f83fff0fcf7929", 64.5)]
        [InlineData("bdock-relative-recorded", "405243428fee47979f253a0ec4f881e9", 64.5)]
        public void TailLift_FixtureBoosterWithStoredHeightAboveGround_IsDrawnWhereItFell(
            string fixture, string recordingId, double ground)
        {
            Recording rec = LoadFixtureBooster(fixture, recordingId);
            Assert.InRange(rec.TerrainHeightAtEnd, 0.0, 1.0);
            RecordingStore.AddCommittedInternal(rec);
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => ground;

            TrackSection fall = rec.TrackSections[rec.TrackSections.Count - 1];
            Assert.Equal(ReferenceFrame.Absolute, fall.referenceFrame);
            double worst = 0.0;
            double endLift = 0.0;
            foreach (TrajectoryPoint p in fall.frames)
            {
                endLift = ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                    fakeKerbin, p.latitude, p.longitude, p.altitude, p.recordedGroundClearance,
                    ReferenceFrame.Absolute, p.ut, rec.RecordingId) - p.altitude;
                worst = Math.Max(worst, Math.Abs(endLift));
            }

            Assert.True(worst == 0.0, "largest lift " + worst.ToString("F2",
                System.Globalization.CultureInfo.InvariantCulture) + " m, at the end "
                + endLift.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " m");
            Assert.Contains(logLines, l =>
                l.Contains("[Pipeline-Terrain]")
                && l.Contains("TailLift inactive: rec=" + rec.RecordingId)
                && l.Contains("reason=stored-height-above-ground"));
        }

        // ----- a landing on the built grounds of the Space Center (todo END-HEIGHT-COUNTS-THE-SPACE-CENTER-GROUNDS) -----

        private const string FleaFixture = "cs-science-flea";
        private const string FleaRecording = "08a7d6e71e3e408f915fc0f3098a0e67";
        private const double BareGroundAtKsc = 64.78;
        private static double sceneryAltitude;
        private static int sceneryRays;

        public static bool SceneryPrefix(ref double __result)
        {
            sceneryRays++;
            __result = sceneryAltitude;
            return false;
        }

        // The ray's own body is Physics calls the test host cannot run, or compile.
        public static System.Collections.Generic.IEnumerable<HarmonyLib.CodeInstruction> DefaultBody(
            System.Collections.Generic.IEnumerable<HarmonyLib.CodeInstruction> _)
        {
            yield return new HarmonyLib.CodeInstruction(System.Reflection.Emit.OpCodes.Ldc_R8, double.NaN);
            yield return new HarmonyLib.CodeInstruction(System.Reflection.Emit.OpCodes.Ret);
        }

        /// <summary>The lift every point of the recording's last airborne section is drawn with,
        /// the ray finding <paramref name="scenery"/> (NaN: nothing loaded there).</summary>
        private double[] LiftsOfTheFall(Recording rec, double bareGround, double scenery)
        {
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => bareGround;
            sceneryAltitude = scenery;
            var harmony = new HarmonyLib.Harmony("parsek.tests.tail-lift-scenery");
            try
            {
                harmony.Patch(HarmonyLib.AccessTools.Method(typeof(VesselSpawner), "CastDownOntoScenery"),
                    prefix: new HarmonyLib.HarmonyMethod(typeof(FlightRecorderTerrainTests), nameof(SceneryPrefix)),
                    transpiler: new HarmonyLib.HarmonyMethod(typeof(FlightRecorderTerrainTests), nameof(DefaultBody)));
                var lifts = new System.Collections.Generic.List<double>();
                foreach (TrajectoryPoint p in rec.Points)
                    if (double.IsNaN(p.recordedGroundClearance))
                        lifts.Add(ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                            fakeKerbin, p.latitude, p.longitude, p.altitude, p.recordedGroundClearance,
                            ReferenceFrame.Absolute, p.ut, rec.RecordingId) - p.altitude);
                return lifts.ToArray();
            }
            finally
            {
                harmony.UnpatchAll("parsek.tests.tail-lift-scenery");
            }
        }

        [Theory]
        [InlineData(FleaFixture, FleaRecording)]
        [InlineData("cs-career-ts1", "71288de785d2472ea60da273f42ce1c6")]
        public void TailLift_ALandingOnTheSpaceCenterGrounds_IsDrawnWhereItLanded(string fixture, string recordingId)
        {
            Recording rec = LoadFixtureBooster(fixture, recordingId);
            // The stored surface is the built grounds, metres above the bare terrain.
            Assert.InRange(rec.TerrainHeightAtEnd - BareGroundAtKsc, 2.0, 4.0);
            RecordingStore.AddCommittedInternal(rec);

            double[] lifts = LiftsOfTheFall(rec, BareGroundAtKsc, rec.TerrainHeightAtEnd + 0.1);

            Assert.All(lifts, l => Assert.Equal(0.0, l));
            Assert.Contains(logLines, l => l.Contains("TailLift ground read: rec=" + recordingId)
                && l.Contains("built=True"));
        }

        [Fact]
        public void TailLift_ALandingOnTheGrounds_ReadsTheGroundOnlyInTheLastSeconds_AndOnce()
        {
            Recording rec = LoadFixtureBooster(FleaFixture, FleaRecording);
            RecordingStore.AddCommittedInternal(rec);
            sceneryRays = 0;
            LiftsOfTheFall(rec, BareGroundAtKsc, rec.TerrainHeightAtEnd);
            Assert.Equal(1, sceneryRays);
        }

        /// <summary>Nothing loaded there yet: the bare terrain is all there is, as before, and the
        /// ground is read again on the next draw.</summary>
        [Fact]
        public void TailLift_WithNoSceneryLoaded_IsKept_AndReadAgain()
        {
            Recording rec = LoadFixtureBooster(FleaFixture, FleaRecording);
            RecordingStore.AddCommittedInternal(rec);
            double sunk = BareGroundAtKsc - rec.TerrainHeightAtEnd;

            Assert.Equal(sunk, LiftsOfTheFall(rec, BareGroundAtKsc, double.NaN)[rec.Points.Count(
                p => double.IsNaN(p.recordedGroundClearance)) - 1], 6);
            Assert.All(LiftsOfTheFall(rec, BareGroundAtKsc, rec.TerrainHeightAtEnd), l => Assert.Equal(0.0, l));
        }

        /// <summary>The mirror: ground that really sank is bare where the ray stops, and the lift
        /// stays; grounds that moved with the terrain lift by what THEY moved.</summary>
        [Theory]
        [InlineData(60.0, 60.02, -8.498437386)]
        [InlineData(60.0, 63.5, -4.998437386)]
        [InlineData(BareGroundAtKsc, 90.0, BareGroundAtKsc - 68.498437386)] // a roof over it, farther off than the ground
        public void TailLift_GroundThatReallySank_StillLowersTheGhost(double bare, double scenery, double lift)
        {
            Recording rec = LoadFixtureBooster(FleaFixture, FleaRecording);
            RecordingStore.AddCommittedInternal(rec);
            double[] lifts = LiftsOfTheFall(rec, bare, scenery);
            Assert.Equal(lift, lifts[lifts.Length - 1], 6);
        }

        private static Recording LoadFixtureBooster(string fixture, string recordingId)
        {
            Recording rec = OptimizerTransferCohesionTests.LoadFixtureRecording(fixture, recordingId);
            ConfigNode recNode = null;
            foreach (ConfigNode tree in FixtureCorpus.HarnessScenarioNode(fixture).GetNodes("RECORDING_TREE"))
                foreach (ConfigNode n in tree.GetNodes("RECORDING"))
                    if (n.GetValue("recordingId") == recordingId)
                        recNode = n;
            Assert.NotNull(recNode);
            var meta = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(recNode, meta);
            rec.VesselName = meta.VesselName;
            rec.TerminalStateValue = meta.TerminalStateValue;
            rec.TerminalPosition = meta.TerminalPosition;
            rec.TerrainHeightAtEnd = meta.TerrainHeightAtEnd;
            rec.EndpointPhase = meta.EndpointPhase;
            rec.EndpointBodyName = meta.EndpointBodyName;
            return rec;
        }

        /// <summary>
        /// A surface end with a real terrain height keeps its lift on high ground. One that holds
        /// its height above ground gets none; for a splashed end that number is the height above
        /// the sea floor, or the altitude itself when stock's ray found no floor.
        /// </summary>
        [Theory]
        [InlineData(TerminalState.Landed, 4192.0, 4196.8, 4197.0, 5.0)]
        [InlineData(TerminalState.Landed, 4.8, 4196.8, 4192.0, 0.0)]
        [InlineData(TerminalState.Splashed, 900.3, 0.3, -900.0, 0.0)]
        [InlineData(TerminalState.Splashed, 0.3, 0.3, -900.0, 0.0)]
        public void ResolveEffectiveAltitudeWithTailLift_LiftAtTheEnd(
            TerminalState terminal, double storedTerrain, double endAltitude, double currentTerrain,
            double expectedLift)
        {
            Recording rec = CreateTailLiftRecording("tail_lift_end");
            rec.TerminalStateValue = terminal;
            rec.TerrainHeightAtEnd = storedTerrain;
            TrajectoryPoint end = rec.Points[0];
            end.altitude = endAltitude;
            rec.Points[0] = end;
            RecordingStore.AddCommittedInternal(rec);
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => currentTerrain;

            double effective = ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                fakeKerbin, end.latitude, end.longitude, end.altitude, double.NaN,
                ReferenceFrame.Absolute, end.ut, rec.RecordingId);

            Assert.Equal(expectedLift, effective - endAltitude, 6);
        }

        [Fact]
        public void ResolveEffectiveAltitudeWithTailLift_FiniteClearance_DoesNotAddRampLift()
        {
            Recording rec = CreateTailLiftRecording("tail_lift_finite_clearance");
            RecordingStore.AddCommittedInternal(rec);
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => 112.0;

            double effective = ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                fakeKerbin, 1.0, 2.0,
                recordedAltitude: 100.0,
                recordedGroundClearance: 1.5,
                referenceFrame: ReferenceFrame.Absolute,
                pointUT: 85.0,
                recordingId: rec.RecordingId);

            Assert.Equal(113.5, effective);
            Assert.DoesNotContain(logLines, l => l.Contains("TailLift active"));
        }

        [Fact]
        public void ResolveEffectiveAltitudeWithTailLift_CurrentBodyNotTerminal_DoesNotCacheWrongPlan()
        {
            CelestialBody fakeMun = TestBodyRegistry.CreateBody(
                "Mun", radius: 200000.0, gravParameter: 6.5e10);
            Recording rec = CreateTailLiftRecording("tail_lift_terminal_mun", "Mun");
            RecordingStore.AddCommittedInternal(rec);
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) =>
                string.Equals(name, "Mun", StringComparison.Ordinal) ? 112.0 : 300.0;

            double wrongBodyEffective = ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                fakeKerbin, 1.0, 2.0,
                recordedAltitude: 100.0,
                recordedGroundClearance: double.NaN,
                referenceFrame: ReferenceFrame.Absolute,
                pointUT: 85.0,
                recordingId: rec.RecordingId);

            double terminalBodyEffective = ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                fakeMun, 1.0, 2.0,
                recordedAltitude: 100.0,
                recordedGroundClearance: double.NaN,
                referenceFrame: ReferenceFrame.Absolute,
                pointUT: 85.0,
                recordingId: rec.RecordingId);

            Assert.Equal(100.0, wrongBodyEffective);
            Assert.Equal(106.0, terminalBodyEffective);
            Assert.Contains(logLines, l =>
                l.Contains("[Pipeline-Terrain]")
                && l.Contains("reason=current-body-not-terminal")
                && l.Contains(rec.RecordingId));
            Assert.Contains(logLines, l =>
                l.Contains("[Pipeline-Terrain]")
                && l.Contains("TailLift active")
                && l.Contains(rec.RecordingId));
        }

        [Fact]
        public void ResolveEffectiveAltitudeWithTailLift_RelativeTerminalFrame_DoesNotApplyLift()
        {
            Recording rec = CreateTailLiftRecording("tail_lift_relative_terminal");
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceMobile,
                referenceFrame = ReferenceFrame.Relative,
                startUT = 70.0,
                endUT = 100.0
            });
            RecordingStore.AddCommittedInternal(rec);
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => 112.0;

            double effective = ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                fakeKerbin, 120.0, -50.0,
                recordedAltitude: 100.0,
                recordedGroundClearance: double.NaN,
                referenceFrame: ReferenceFrame.Absolute,
                pointUT: 85.0,
                recordingId: rec.RecordingId);

            Assert.Equal(100.0, effective);
            Assert.Contains(logLines, l =>
                l.Contains("[Pipeline-Terrain]")
                && l.Contains("reason=terminal-non-absolute-frame")
                && l.Contains(rec.RecordingId));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("TailLift active") && l.Contains(rec.RecordingId));
        }

        [Fact]
        public void ResolveEffectiveAltitudeWithTailLift_TerrainNaN_RetriesLaterFiniteTerrain()
        {
            Recording rec = CreateTailLiftRecording("tail_lift_retry_after_nan");
            RecordingStore.AddCommittedInternal(rec);
            int resolverCalls = 0;
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) =>
            {
                resolverCalls++;
                return resolverCalls == 1 ? double.NaN : 112.0;
            };

            double firstEffective = ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                fakeKerbin, 1.0, 2.0,
                recordedAltitude: 100.0,
                recordedGroundClearance: double.NaN,
                referenceFrame: ReferenceFrame.Absolute,
                pointUT: 85.0,
                recordingId: rec.RecordingId);

            double secondEffective = ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                fakeKerbin, 1.0, 2.0,
                recordedAltitude: 100.0,
                recordedGroundClearance: double.NaN,
                referenceFrame: ReferenceFrame.Absolute,
                pointUT: 85.0,
                recordingId: rec.RecordingId);

            Assert.Equal(100.0, firstEffective);
            Assert.Equal(106.0, secondEffective);
            Assert.Equal(2, resolverCalls);
            Assert.Contains(logLines, l =>
                l.Contains("[Pipeline-Terrain]")
                && l.Contains("reason=current-terrain-nan")
                && l.Contains(rec.RecordingId));
            Assert.Contains(logLines, l =>
                l.Contains("[Pipeline-Terrain]")
                && l.Contains("TailLift active")
                && l.Contains(rec.RecordingId));
        }

        [Fact]
        public void TailLift_ManualPreviewInterpolationPassesRecordingId()
        {
            string source = SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadAll(Path.GetDirectoryName(LocateParsekFlightSource())));
            string methodBody = ExtractMethodBody(source, "void UpdatePlayback()");

            int surfaceSkipIndex = methodBody.IndexOf(
                "TrajectoryMath.IsSurfaceAtUT(previewRecording.TrackSections, recordingTime)",
                StringComparison.Ordinal);
            Assert.True(surfaceSkipIndex >= 0,
                "UpdatePlayback preview surface-skip block was not found.");

            int callIndex = methodBody.IndexOf(
                "InterpolateAndPosition(host.ghostObject, host.recording, host.orbitSegments",
                surfaceSkipIndex,
                StringComparison.Ordinal);
            Assert.True(callIndex >= 0,
                "UpdatePlayback preview InterpolateAndPosition call was not found.");

            int nextPreviewStateIndex = methodBody.IndexOf(
                "if (previewGhostState != null && previewRecording != null)",
                callIndex,
                StringComparison.Ordinal);
            Assert.True(nextPreviewStateIndex > callIndex,
                "UpdatePlayback preview interpolation block end was not found.");

            string callBlock = methodBody.Substring(callIndex, nextPreviewStateIndex - callIndex);
            Assert.Contains("recordingId: previewRecording?.RecordingId", callBlock);
        }

        [Fact]
        public void TailLift_PreviewRecordingFallback_AppliesLiftWithoutCommit()
        {
            Recording rec = CreateTailLiftRecording("tail_lift_preview_only");
            // Intentionally do NOT add to RecordingStore — preview captures
            // never get committed before UpdatePlayback runs.
            ParsekFlight.RegisterPreviewRecordingForTailLift(rec);
            try
            {
                TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => 112.0;

                double effective = ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                    fakeKerbin, 1.0, 2.0,
                    recordedAltitude: 100.0,
                    recordedGroundClearance: double.NaN,
                    referenceFrame: ReferenceFrame.Absolute,
                    pointUT: 85.0,
                    recordingId: rec.RecordingId);

                Assert.Equal(106.0, effective);
                Assert.Contains(logLines, l =>
                    l.Contains("[Pipeline-Terrain]")
                    && l.Contains("TailLift active")
                    && l.Contains(rec.RecordingId));
                Assert.DoesNotContain(logLines, l =>
                    l.Contains("reason=recording-missing")
                    && l.Contains(rec.RecordingId));
            }
            finally
            {
                ParsekFlight.ClearPreviewRecordingForTailLift();
            }
        }

        [Fact]
        public void TailLift_PreviewRecordingClear_RestoresRecordingMissing()
        {
            Recording rec = CreateTailLiftRecording("tail_lift_preview_clear");
            ParsekFlight.RegisterPreviewRecordingForTailLift(rec);
            ParsekFlight.ClearPreviewRecordingForTailLift();
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => 112.0;

            double effective = ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                fakeKerbin, 1.0, 2.0,
                recordedAltitude: 100.0,
                recordedGroundClearance: double.NaN,
                referenceFrame: ReferenceFrame.Absolute,
                pointUT: 85.0,
                recordingId: rec.RecordingId);

            Assert.Equal(100.0, effective);
            Assert.Contains(logLines, l =>
                l.Contains("reason=recording-missing")
                && l.Contains(rec.RecordingId));
        }

        [Fact]
        public void PositionGhostAt_AltitudeAuthoritative_DoesNotDoubleApplyLift()
        {
            // Simulates the PositionAtPoint flow: ApplyLandedGhostClearance has
            // already produced the final altitude (currentTerrain + clearance),
            // so the tail-lift wrapper must not add Δ on top. Verified by
            // exercising the source-of-truth branch via PositionGhostAt's
            // effective-altitude logic. The unit test covers the contract by
            // calling the inner compositor for the Phase 7 path and the
            // structural check verifies the call site itself.
            string source = SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadAll(Path.GetDirectoryName(LocateParsekFlightSource())));

            // 1. PositionAtPoint records the authoritative bool when
            //    ApplyLandedGhostClearance ran.
            string positionAtPoint = ExtractMethodBody(source,
                "void IGhostPositioner.PositionAtPoint");
            Assert.Contains("altitudeAuthoritative = true;", positionAtPoint);
            Assert.Contains(
                "PositionGhostAt(state.ghost, positioned, traj?.RecordingId, altitudeAuthoritative);",
                positionAtPoint);

            // 2. PositionGhostAt skips the wrapper when altitudeAuthoritative is true.
            string positionGhostAt = ExtractMethodBody(source,
                "void PositionGhostAt(GameObject ghost, TrajectoryPoint point, string recordingId = null,");
            Assert.Contains("altitudeAuthoritative", positionGhostAt);
            Assert.Contains("? point.altitude", positionGhostAt);
            // The positioner reaches the host's static wrapper qualified (ParsekFlight. prefix).
            Assert.Matches(@":\s*(ParsekFlight\.)?ResolveEffectiveAltitudeWithTailLift\(", positionGhostAt);
        }

        // ----- The tail-lift lookup goes through the playback catalog (P2a-04) -----

        [Fact]
        public void TailLift_FakeCatalogRecording_DrivesThePlan()
        {
            // Only the fake catalog holds the recording; the store is empty.
            Recording rec = CreateTailLiftRecording("tail_lift_catalog_only");
            var fake = new FakeListCatalog(rec);
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => 112.0;

            double viaOwn = ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                fakeKerbin, 1.0, 2.0,
                recordedAltitude: 100.0,
                recordedGroundClearance: double.NaN,
                referenceFrame: ReferenceFrame.Absolute,
                pointUT: 85.0,
                recordingId: rec.RecordingId);
            double viaFake = ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                fakeKerbin, 1.0, 2.0,
                recordedAltitude: 100.0,
                recordedGroundClearance: double.NaN,
                referenceFrame: ReferenceFrame.Absolute,
                pointUT: 85.0,
                recordingId: rec.RecordingId,
                catalog: fake);

            Assert.Equal(100.0, viaOwn);
            Assert.Equal(106.0, viaFake);
            Assert.Equal(1, fake.Calls);
            Assert.Equal(CatalogRecordingScope.CommittedListOnly, fake.LastScope);
            Assert.Contains(logLines, l =>
                l.Contains("[Pipeline-Terrain]")
                && l.Contains("reason=recording-missing")
                && l.Contains(rec.RecordingId));
            Assert.Contains(logLines, l =>
                l.Contains("[Pipeline-Terrain]")
                && l.Contains("TailLift active")
                && l.Contains(rec.RecordingId));
        }

        [Fact]
        public void TailLift_FakeCatalog_DoesNotReadTheStore()
        {
            Recording stored = CreateTailLiftRecording("tail_lift_store_only");
            RecordingStore.AddCommittedInternal(stored);
            var fake = new FakeListCatalog(null);
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => 112.0;

            Assert.Null(ParsekFlightGhostPositioner.ResolveRecordingById(stored.RecordingId, fake));
            TerrainCorrector.TailLiftPlan viaFake =
                ParsekFlightGhostPositioner.ResolveTailLiftPlan(stored.RecordingId, fakeKerbin, fake);
            Assert.False(viaFake.Active);

            // A miss is transient, so it is not cached: the own catalog still finds the plan.
            Assert.Same(stored, ParsekFlightGhostPositioner.ResolveRecordingById(stored.RecordingId));
            TerrainCorrector.TailLiftPlan viaOwn =
                ParsekFlightGhostPositioner.ResolveTailLiftPlan(stored.RecordingId, fakeKerbin);
            Assert.True(viaOwn.Active);
            Assert.Equal(2, fake.Calls);
        }

        [Fact]
        public void TailLift_ThrowingCatalog_ReadsAsMissingAndFallsBackToThePreview()
        {
            Recording preview = CreateTailLiftRecording("tail_lift_preview_only");
            var fake = new FakeListCatalog(null) { Throw = true };
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => 112.0;
            ParsekFlight.RegisterPreviewRecordingForTailLift(preview);
            try
            {
                Assert.Null(ParsekFlightGhostPositioner.ResolveRecordingById(preview.RecordingId, fake));
                TerrainCorrector.TailLiftPlan plan =
                    ParsekFlightGhostPositioner.ResolveTailLiftPlan(preview.RecordingId, fakeKerbin, fake);
                Assert.True(plan.Active);
                Assert.Equal(2, fake.Calls);
            }
            finally
            {
                ParsekFlight.ClearPreviewRecordingForTailLift();
            }
        }

        [Fact]
        public void TailLift_PositionerPassesItsLanesCatalogToEveryTailLiftCall()
        {
            string source = ParsekFlightSourceFiles.ReadAll(Path.GetDirectoryName(LocateParsekFlightSource()));
            System.Text.RegularExpressions.MatchCollection calls =
                System.Text.RegularExpressions.Regex.Matches(
                    source, @"ParsekFlight\.ResolveEffectiveAltitudeWithTailLift\(([^;]*)\);");
            Assert.Matches(@"recordingId,\s*lane\.Catalog$",
                Assert.Single(calls.Cast<System.Text.RegularExpressions.Match>()).Groups[1].Value);
            // Every sample is drawn through the one that asks the lane.
            Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(source,
                @"(?<![\w.])ResolveEffectiveAltitudeWithTailLift\((bodyBefore, before|bodyAfter, after|body, point), recordingId\)").Count);
        }

        /// <summary>
        /// A catalog whose flat committed list holds one recording (or none);
        /// counts its recording lookups and can throw like a mid-load mutation.
        /// </summary>
        private sealed class FakeListCatalog : IPlaybackCatalog
        {
            private readonly Recording held;

            internal FakeListCatalog(Recording held)
            {
                this.held = held;
            }

            internal bool Throw;
            internal int Calls;
            internal CatalogRecordingScope LastScope;

            public RecordingTree PendingTree => null;

            public bool TryFindFocusTree(string recordingId, string treeId, out RecordingTree tree)
            {
                tree = null;
                return false;
            }

            public bool TryFindTreeHolding(string id, CatalogTreeOrder order, out RecordingTree tree)
            {
                tree = null;
                return false;
            }

            public bool TryFindRecording(string id, CatalogRecordingScope scope, out Recording rec)
            {
                Calls++;
                LastScope = scope;
                if (Throw)
                    throw new InvalidOperationException("collection was modified");
                rec = held != null && string.Equals(held.RecordingId, id, StringComparison.Ordinal)
                    ? held
                    : null;
                return rec != null;
            }
        }

        private static Recording CreateTailLiftRecording(
            string recordingId,
            string terminalBodyName = "Kerbin")
        {
            var rec = new Recording
            {
                RecordingId = recordingId,
                VesselName = "TailLift Test",
                TerminalStateValue = TerminalState.Landed,
                TerrainHeightAtEnd = 100.0
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 100.0,
                bodyName = terminalBodyName,
                latitude = 1.0,
                longitude = 2.0,
                altitude = 100.0,
                recordedGroundClearance = double.NaN
            });
            return rec;
        }

        private static string LocateParsekFlightSource()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                string candidate = Path.Combine(dir, "Source", "Parsek", "Controllers", "ParsekFlight.cs");
                if (File.Exists(candidate))
                    return candidate;
                dir = Path.GetDirectoryName(dir);
            }

            return Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "Parsek", "Controllers", "ParsekFlight.cs"));
        }

        private static string ExtractMethodBody(string source, string methodSignature)
        {
            int methodStart = source.IndexOf(methodSignature, StringComparison.Ordinal);
            Assert.True(methodStart >= 0,
                $"{methodSignature} not found in ParsekFlight.cs.");

            int openBrace = source.IndexOf('{', methodStart);
            Assert.True(openBrace >= 0,
                $"{methodSignature} has no opening brace in ParsekFlight.cs.");

            int depth = 0;
            for (int i = openBrace; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return source.Substring(methodStart, i - methodStart + 1);
                }
            }

            Assert.True(false,
                $"{methodSignature} has unbalanced braces in ParsekFlight.cs.");
            return string.Empty;
        }
    }
}
