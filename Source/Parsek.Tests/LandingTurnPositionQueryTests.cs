using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The world-position read of a landing-turned re-aim window between its conics (todo
    /// FARWATCH-REAIMED-LANDING-NEVER-FOLLOWS): the far watch's follow, the distance LOD and the
    /// zone read must find the ghost where <c>TryPositionLandingTurnSection</c> draws it, or a far
    /// watch started there never writes its drone and never enters watch mode.
    /// </summary>
    [Collection("Sequential")]
    public class LandingTurnPositionQueryTests : IDisposable
    {
        private const double EveRadius = 700000.0;
        private const double EveMu = 8.1717302e12;

        public LandingTurnPositionQueryTests()
        {
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekFlight.PlaybackBodiesForTesting = null;
            TestBodyRegistry.Reset();
            ParsekLog.ResetTestOverrides();
        }

        private static CelestialBody InstallEve()
        {
            TestBodyRegistry.Install(("Eve", EveRadius, EveMu));
            TestBodyRegistry.ResolveBodyByName("Eve", out CelestialBody eve);
            object frame = new Planetarium.CelestialFrame
            {
                X = new Vector3d(1, 0, 0), Y = new Vector3d(0, 1, 0), Z = new Vector3d(0, 0, 1),
            };
            typeof(CelestialBody).GetField("BodyFrame").SetValue(eve, frame);
            // Unity's null test reads an object with no native half as destroyed.
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(eve, new IntPtr(1));
            ParsekFlight.PlaybackBodiesForTesting = new List<CelestialBody> { eve };
            return eve;
        }

        [Fact]
        public void BetweenTheTurnedConics_TheReadIsOnTheRecordedSection()
        {
            CelestialBody eve = InstallEve();
            Recording rec = ReaimedTrajectoryTests.LandingMember();
            var window = new ReaimedTrajectory(rec, new List<OrbitSegment>(rec.OrbitSegments), null,
                30.0, "Eve", "Eve", 1000.0);
            var positioner = new ParsekFlightGhostPositioner(
                null, new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.Own));

            // Section 4 covers [1346.5, 1685], altitude 1.5e6 to 1.4e6 m over one spot.
            foreach (double f in new[] { 0.0, 0.25, 0.5, 0.99 })
            {
                double ut = 1346.5 + f * (1685.0 - 1346.5);
                Assert.True(positioner.TryResolveLandingTurnSectionWorldPosition(window, ut, null, out Vector3d world), "f=" + f);
                Vector3d spot = eve.GetWorldSurfacePosition(0.0, 0.0, 1.5e6 - f * 1.0e5);
                Assert.InRange((world - spot).magnitude, 0.0, 0.01);
            }
        }

        // The draw places the section with the state's stamped shift (TryPositionLandingTurnSection), so
        // the read has it too: the arrival's phasing knob, or a launch cut's shift of that time.
        [Theory]
        [InlineData(-700.0, false)]
        [InlineData(-700.0, true)]
        [InlineData(0.0, false)]
        public void TheRead_TakesTheStampedShift(double shift, bool fromACut)
        {
            CelestialBody eve = InstallEve();
            eve.rotationPeriod = 80500.0;
            Recording rec = ReaimedTrajectoryTests.LandingMember();
            var window = new ReaimedTrajectory(rec, new List<OrbitSegment>(rec.OrbitSegments), null,
                30.0, "Eve", "Eve", 1000.0);
            var state = new GhostPlaybackState { bodyFixedShiftSeconds = fromACut ? 0.0 : shift };
            if (fromACut)
                state.launchCut = new LaunchCutClock(new[] { 1100.0 }, new[] { -shift }, 5000.0);
            var positioner = new ParsekFlightGhostPositioner(
                null, new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.Own));
            Assert.True(positioner.TryResolvePlaybackWorldPosition(
                0, window, state, 1515.75, out Vector3d world));
            double lon = TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(0.0, shift, eve);
            Assert.InRange((world - eve.GetWorldSurfacePosition(0.0, lon, 1.45e6)).magnitude, 0.0, 0.01);
        }

        [Fact]
        public void WhereNoSectionIsNamed_TheReadStillRefuses()
        {
            InstallEve();
            Recording rec = ReaimedTrajectoryTests.LandingMember();
            var segments = new List<OrbitSegment>(rec.OrbitSegments);
            var positioner = new ParsekFlightGhostPositioner(
                null, new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.Own));
            var landing = new ReaimedTrajectory(rec, segments, null, 30.0, "Eve", "Eve", 1000.0);
            // An orbit is never named, the short hole before one is (SectionEndFramesTests).
            Assert.False(positioner.TryResolveLandingTurnSectionWorldPosition(landing, 1346.0, null, out _));
            Assert.True(positioner.TryResolveLandingTurnSectionWorldPosition(landing, 1345.4, null, out _));
            // Not a landing-turned window.
            var orbitTurn = new ReaimedTrajectory(rec, segments, null, 30.0, "Eve");
            Assert.False(positioner.TryResolveLandingTurnSectionWorldPosition(orbitTurn, 1500.0, null, out _));
        }

        /// <summary>The read asks the assembled conics first, as the draw does, and takes the loop
        /// turn-back every other body-fixed read here takes.</summary>
        [Fact]
        public void TheRead_KeepsTheDrawsOrderAndTurnBack()
        {
            string sourceDir = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            string code = SourceScanText.StripCSharpComments(ParsekFlightGhostPositionerSourceFiles.ReadAll(sourceDir)).Replace("\r\n", "\n");
            int query = code.IndexOf("internal bool TryResolvePlaybackWorldPosition(", StringComparison.Ordinal);
            int conics = code.IndexOf("TryResolveOrbitTailWorldPosition(\n                    traj, playbackUT, index * 10000,", query,
                StringComparison.Ordinal);
            int section = code.IndexOf("TryResolveLandingTurnSectionWorldPosition(traj, playbackUT, state, out worldPos, knobShift)", query,
                StringComparison.Ordinal);
            Assert.True(query >= 0 && conics > query && section > conics, "the section read follows the conics");
            int body = code.IndexOf("internal bool TryResolveLandingTurnSectionWorldPosition(", StringComparison.Ordinal);
            Assert.Contains("TurnLoopWorldPositionBack(state, playbackUT, frames[0].bodyName, worldPos, knobShift)",
                code.Substring(body, 1800));
        }
    }
}
