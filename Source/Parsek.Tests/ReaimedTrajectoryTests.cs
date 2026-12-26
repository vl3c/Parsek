using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Parsek;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    // Phase 3b of re-aim: the per-window IPlaybackTrajectory adapter. Guards that it presents the
    // assembled segments + an empty (timeline-coherent) Points/events surface, derives the span from
    // the assembled list, and delegates identity to the wrapped recording.
    public class ReaimedTrajectoryTests
    {
        private static OrbitSegment Seg(string body, double start, double end)
        {
            return new OrbitSegment { bodyName = body, startUT = start, endUT = end, semiMajorAxis = 1e7 };
        }

        private static Recording WrappedRecording()
        {
            var rec = new Recording { RecordingId = "rec-reaim", VesselName = "Duna Lander" };
            // The recorded trajectory differs from the assembled one (to prove the override).
            rec.OrbitSegments.Add(Seg("Kerbin", 0, 100));
            rec.Points.Add(new TrajectoryPoint { ut = 5, bodyName = "Kerbin" });
            // A recorded engine event so PartEvents delegation is observable.
            rec.PartEvents.Add(new PartEvent { ut = 10, partPersistentId = 42, moduleIndex = 0 });
            return rec;
        }

        [Fact]
        public void Adapter_PresentsAssembledSegments_AndDerivesSpan()
        {
            var rec = WrappedRecording();
            var assembled = new List<OrbitSegment>
            {
                Seg("Kerbin", 1_000_000, 1_000_500),
                Seg("Sun", 1_000_500, 1_500_000),
                Seg("Duna", 1_500_000, 1_503_000),
            };
            IPlaybackTrajectory adapter = new ReaimedTrajectory(rec, assembled);

            Assert.Same(assembled, adapter.OrbitSegments);
            Assert.True(adapter.HasOrbitSegments);
            // Span derived from the assembled list (NOT the recording's 0..100).
            Assert.Equal(1_000_000.0, adapter.StartUT, 3);
            Assert.Equal(1_503_000.0, adapter.EndUT, 3);
        }

        [Fact]
        public void Adapter_EmptiesPositionDependentSurfaces()
        {
            var rec = WrappedRecording();
            var assembled = new List<OrbitSegment> { Seg("Sun", 100, 200) };
            IPlaybackTrajectory adapter = new ReaimedTrajectory(rec, assembled);

            // Points/TrackSections trace the PRE-re-aim heliocentric path -> presented empty (the
            // synthesized OrbitSegment replaces that phase). FlagEvents stay empty (surface flags are
            // not part of the transfer replay).
            Assert.Empty(adapter.Points);
            Assert.Empty(adapter.TrackSections);
            Assert.Empty(adapter.FlagEvents);
        }

        [Fact]
        public void Adapter_DelegatesPartEventsToRecording()
        {
            // PartEvents ARE delegated: the assembled segments sit on the recorded-span clock, so a
            // recorded-UT engine/staging event resolves coherently, and the ghost MUST see the real engine
            // events or the orphan-engine audio auto-start (zero events => assume debris booster) misfires
            // on the main ship and loops every engine through the coast.
            var rec = WrappedRecording();
            var assembled = new List<OrbitSegment> { Seg("Sun", 100, 200) };
            IPlaybackTrajectory adapter = new ReaimedTrajectory(rec, assembled);

            Assert.Same(rec.PartEvents, adapter.PartEvents);
            Assert.Single(adapter.PartEvents);
            Assert.Equal(42u, adapter.PartEvents[0].partPersistentId);
        }

        [Fact]
        public void Adapter_DelegatesIdentityToRecording()
        {
            var rec = WrappedRecording();
            IPlaybackTrajectory adapter = new ReaimedTrajectory(rec, new List<OrbitSegment> { Seg("Sun", 0, 1) });
            Assert.Equal("rec-reaim", adapter.RecordingId);
            Assert.Equal("Duna Lander", adapter.VesselName);
        }

        [Fact]
        public void Adapter_NullOrEmptyAssembled_FallsBackToInnerSpan()
        {
            // The named behaviour is the SPAN fallback, so the span is what has to be read: with no
            // assembled segments the adapter must present the wrapped recording's own span. The
            // recording is given a non-zero, non-degenerate span so a stubbed 0.0 / 0.0 fallback cannot
            // pass. Both halves of the `assembledSegments ?? new List<>()` coalesce are covered: the
            // null list and the empty list.
            var rec = new Recording { RecordingId = "rec-reaim", VesselName = "Duna Lander" };
            rec.OrbitSegments.Add(Seg("Kerbin", 20, 80));
            rec.Points.Add(new TrajectoryPoint { ut = 20, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 80, bodyName = "Kerbin" });
            Assert.True(rec.StartUT > 0.0);
            Assert.True(rec.EndUT > rec.StartUT);

            IPlaybackTrajectory nullAssembled = new ReaimedTrajectory(rec, null);
            Assert.False(nullAssembled.HasOrbitSegments);
            Assert.Empty(nullAssembled.OrbitSegments);
            Assert.Equal(rec.StartUT, nullAssembled.StartUT, 3);
            Assert.Equal(rec.EndUT, nullAssembled.EndUT, 3);

            IPlaybackTrajectory emptyAssembled = new ReaimedTrajectory(rec, new List<OrbitSegment>());
            Assert.False(emptyAssembled.HasOrbitSegments);
            Assert.Empty(emptyAssembled.OrbitSegments);
            Assert.Equal(rec.StartUT, emptyAssembled.StartUT, 3);
            Assert.Equal(rec.EndUT, emptyAssembled.EndUT, 3);
        }
    
        // ===== Landing-turned windows: the recorded post-arrival sections (todo
        // REAIM-SUBSTITUTED-MEMBER-FLIGHT-GHOST-STALLS) =====

        private const double ArrivalUT = 1000.0;

        private static TrackSection Absolute(string body, double start, double end)
        {
            return new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                environment = SegmentEnvironment.ExoBallistic,
                startUT = start,
                endUT = end,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = start, bodyName = body, altitude = 1.5e6 },
                    new TrajectoryPoint { ut = end, bodyName = body, altitude = 1.4e6 },
                },
            };
        }

        private static TrackSection Checkpoint(string body, double start, double end)
        {
            return new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                environment = SegmentEnvironment.ExoBallistic,
                startUT = start,
                endUT = end,
                checkpoints = new List<OrbitSegment> { Seg(body, start, end) },
            };
        }

        // The V3L member's shape in small: a Kerbin stretch before the transfer, the arrival
        // hyperbola checkpoint from the recorded SOI arrival, then Absolute / short checkpoint /
        // Absolute / checkpoint / Absolute on the target.
        internal static Recording LandingMember()
        {
            var rec = new Recording { RecordingId = "rec-landing", VesselName = "Eve Lander" };
            rec.TrackSections.Add(Absolute("Kerbin", 0.0, 50.0));           // 0: before the arrival
            rec.TrackSections.Add(Checkpoint("Eve", ArrivalUT, 1224.0));    // 1: arrival hyperbola
            rec.TrackSections.Add(Absolute("Eve", 1224.0, 1345.0));         // 2
            rec.TrackSections.Add(Checkpoint("Eve", 1345.8, 1346.5));       // 3: 0.66 s on rails
            rec.TrackSections.Add(Absolute("Eve", 1346.5, 1685.0));         // 4
            rec.TrackSections.Add(Checkpoint("Eve", 1685.0, 1764.0));       // 5
            rec.TrackSections.Add(Absolute("Eve", 1764.0, 1768.0));         // 6
            rec.OrbitSegments.Add(Seg("Kerbin", 50.0, 100.0));
            rec.OrbitSegments.Add(Seg("Sun", 100.0, ArrivalUT));
            rec.OrbitSegments.Add(Seg("Eve", ArrivalUT, 1224.0));
            rec.OrbitSegments.Add(Seg("Eve", 1345.8, 1346.5));
            rec.OrbitSegments.Add(Seg("Eve", 1685.0, 1764.0));
            return rec;
        }

        [Fact]
        public void LandingTurnedWindow_NamesOnlyTheRecordedPostArrivalAbsoluteSectionsOnTheTarget()
        {
            Recording rec = LandingMember();
            var window = new ReaimedTrajectory(rec, new List<OrbitSegment>(rec.OrbitSegments), null,
                30.0, "Eve", "Eve", ArrivalUT);

            Assert.Equal("Eve", window.LandingTurnBodies.Planet);
            // Each recorded Absolute section on Eve after the arrival is named, by its own index.
            Assert.True(window.TryFindLandingTurnSection(1300.0, out int a));
            Assert.Equal(2, a);
            Assert.True(window.TryFindLandingTurnSection(1500.0, out int b));
            Assert.Equal(4, b);
            Assert.True(window.TryFindLandingTurnSection(1768.0, out int c));
            Assert.Equal(6, c);
            // The short hole before a checkpoint belongs to the section before it (SectionEndFramesTests).
            Assert.True(window.TryFindLandingTurnSection(1345.5, out int hole));
            Assert.Equal(2, hole);
            // Never a checkpoint (the turned conics carry it) or the pre-arrival stretch.
            Assert.False(window.TryFindLandingTurnSection(1100.0, out _));
            Assert.False(window.TryFindLandingTurnSection(1346.0, out _));
            Assert.False(window.TryFindLandingTurnSection(1700.0, out _));
            Assert.False(window.TryFindLandingTurnSection(25.0, out _));
            // The engine-facing surfaces stay empty (the turn-back unwrap and the chain read that).
            IPlaybackTrajectory traj = window;
            Assert.Empty(traj.Points);
            Assert.Empty(traj.TrackSections);
        }

        [Fact]
        public void OtherWindows_NameNoSection()
        {
            Recording rec = LandingMember();
            var segs = new List<OrbitSegment>(rec.OrbitSegments);
            // A window handed no body names nothing.
            Assert.False(new ReaimedTrajectory(rec, segs).TryFindLandingTurnSection(1300.0, out _));
            var orbitTurn = new ReaimedTrajectory(rec, segs, null, 30.0, "Eve");
            Assert.True(orbitTurn.LandingTurnBodies.IsNone);
            Assert.False(orbitTurn.TryFindLandingTurnSection(1300.0, out _));
            // Another body's sections are never named.
            Assert.False(new ReaimedTrajectory(rec, segs, null, 30.0, "Duna", "Duna", ArrivalUT)
                .TryFindLandingTurnSection(1300.0, out _));
            // A section that starts before the arrival is not named (the 1 s slack aside).
            Assert.False(ReaimedTrajectory.IsLandingTurnSection(Absolute("Eve", 990.0, 1010.0), "Eve", ArrivalUT));
            Assert.True(ReaimedTrajectory.IsLandingTurnSection(Absolute("Eve", 999.5, 1010.0), "Eve", ArrivalUT));
            Assert.False(ReaimedTrajectory.IsLandingTurnSection(Absolute("Eve", 1100.0, 1110.0), "Eve", double.NaN));
            var noFrames = Absolute("Eve", 1100.0, 1110.0);
            noFrames.frames = null;
            Assert.False(ReaimedTrajectory.IsLandingTurnSection(noFrames, "Eve", ArrivalUT));
            var relative = Absolute("Eve", 1100.0, 1110.0);
            relative.referenceFrame = ReferenceFrame.Relative;
            Assert.False(ReaimedTrajectory.IsLandingTurnSection(relative, "Eve", ArrivalUT));
            var checkpointWithFrames = Absolute("Eve", 1100.0, 1110.0);
            checkpointWithFrames.referenceFrame = ReferenceFrame.OrbitalCheckpoint;
            Assert.False(ReaimedTrajectory.IsLandingTurnSection(checkpointWithFrames, "Eve", ArrivalUT));
        }

        [Fact]
        public void LandingTurnSectionsBodies_OnlyAnEngagedArrivalTurnOnTheRecordedClock()
        {
            var landing = new ReaimMissionPlan { TargetBody = "Eve", LandingTurnEligible = true };
            Assert.Equal("Eve", ReaimPlaybackResolver.LandingTurnSectionsBodies(landing, 0, 30.0, 0.0).Planet);
            Assert.Equal("Eve", ReaimPlaybackResolver.LandingTurnSectionsBodies(landing, 0, -85.0, 0.0).Planet);
            // A declined window (psi 0), a re-timed capture, no turn at all.
            Assert.Null(ReaimPlaybackResolver.LandingTurnSectionsBodies(landing, 0, 0.0, 0.0).Planet);
            Assert.Null(ReaimPlaybackResolver.LandingTurnSectionsBodies(landing, 0, double.NaN, 0.0).Planet);
            Assert.Null(ReaimPlaybackResolver.LandingTurnSectionsBodies(landing, 0, 30.0, -100.0).Planet);
            var orbit = landing;
            orbit.OrbitArrivalTurnEligible = true;
            orbit.LandingTurnEligible = false;
            // An arrival that stays in orbit is drawn on its recorded sections too.
            Assert.Equal("Eve", ReaimPlaybackResolver.LandingTurnSectionsBodies(orbit, 0, 30.0, 0.0).Planet);
            Assert.Null(ReaimPlaybackResolver.LandingTurnSectionsBodies(orbit, 0, 0.0, 0.0).Planet);
            var none = landing;
            none.LandingTurnEligible = false;
            Assert.Null(ReaimPlaybackResolver.LandingTurnSectionsBodies(none, 0, 30.0, 0.0).Planet);
        }

        /// <summary>
        /// The flight positioner's orbit-only path places a landing-turned window's ghost on its
        /// named recorded section where no segment covers the UT (it returned without moving the
        /// model before), through the section-frames point path with the state's knob shift.
        /// </summary>
        [Fact]
        public void PositionFromOrbit_NotFoundExit_PlacesTheLandingTurnSection()
        {
            string sourceDir = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "Source", "Parsek"));
            string code = Regex.Replace(Regex.Replace(
                ParsekFlightGhostPositionerSourceFiles.ReadAll(sourceDir),
                @"/\*.*?\*/", string.Empty, RegexOptions.Singleline), @"//[^\n]*", string.Empty);

            int core = code.IndexOf("private void PositionFromOrbitCore(", StringComparison.Ordinal);
            Assert.True(core >= 0, "PositionFromOrbitCore not found");
            int found = code.IndexOf("if (foundSegment)", core, StringComparison.Ordinal);
            Assert.True(found > core, "the found-segment branch not found");
            string beforeFound = code.Substring(core, found - core);
            Assert.Matches(new Regex(
                @"if \(!foundSegment\)\s*\{\s*if \(!TryPositionRecordedLaunch\(index, traj, state, ut\)\)"
                + @"\s*TryPositionLandingTurnSection\(index, traj, state, ut\);\s*return;\s*\}\s*$"),
                beforeFound);

            int fallback = code.IndexOf("private bool TryPositionLandingTurnSection(", StringComparison.Ordinal);
            Assert.True(fallback >= 0, "TryPositionLandingTurnSection not found");
            int end = code.IndexOf("return true;", fallback, StringComparison.Ordinal);
            string body = code.Substring(fallback, end - fallback);
            Assert.Contains("TryFindLandingTurnSection(ut, out int sectionIdx)", body);
            Assert.Contains("TryGetAbsoluteSectionPlaybackFramesForPlayback(", body);
            Assert.Contains("activeBodyFixedShiftSeconds = state.bodyFixedShiftSeconds;", body);
            Assert.Contains("skipOrbitSegments: true", body);
            Assert.Contains("state.SetInterpolated(interpResult);", body);
            Assert.Contains("ParsekLog.VerboseRateLimited(", body);
        }
}
}
