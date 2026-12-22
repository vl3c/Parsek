using System;
using System.Collections.Generic;
using System.Reflection;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo BG-RELATIVE-FRAME-LOST-AT-ENV-CHANGE: a background vessel stored as metres from a
    /// neighbour keeps the Relative frame when its environment changes, as the focused
    /// recorder's UpdateEnvironmentTracking does; one stored as latitude / longitude /
    /// altitude keeps that. Drives the real handler with a stub vessel.
    /// </summary>
    [Collection("Sequential")]
    public class BackgroundEnvironmentFrameTests : IDisposable
    {
        private const uint Pid = 5101u;
        private const string RecId = "bgenv-bg";
        private const string AnchorId = "bgenv-anchor";
        private readonly List<string> logLines = new List<string>();

        public BackgroundEnvironmentFrameTests()
        {
            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        private static TrajectoryPoint Metres(double ut) => new TrajectoryPoint
        {
            // 120 m, -35 m, 260 m along the anchor's axes.
            ut = ut, latitude = 120.0, longitude = -35.0, altitude = 260.0, bodyName = "Kerbin"
        };

        private static TrajectoryPoint BodyFixed(double ut) => new TrajectoryPoint
        {
            ut = ut, latitude = 1.5, longitude = 42.0, altitude = 90000.0, bodyName = "Kerbin"
        };

        private static BackgroundRecorder Build(
            out Recording rec, bool relative = true, string parentAnchorId = null)
        {
            var tree = new RecordingTree { Id = "bgenv-tree", ActiveRecordingId = AnchorId };
            tree.Recordings[AnchorId] = new Recording
            {
                RecordingId = AnchorId, TreeId = tree.Id, VesselPersistentId = 5100u, TreeOrder = 1
            };
            // An undock child: no ParentAnchorRecordingId, so it takes the generic anchor path.
            rec = new Recording
            {
                RecordingId = RecId, TreeId = tree.Id, VesselPersistentId = Pid, TreeOrder = 2,
                ParentAnchorRecordingId = parentAnchorId
            };
            tree.Recordings[RecId] = rec;
            tree.BackgroundMap[Pid] = RecId;
            var bg = new BackgroundRecorder(tree);
            bg.InjectLoadedStateWithEnvironmentForTesting(
                Pid, RecId, SegmentEnvironment.ExoPropulsive, 100.0,
                initialPoint: relative ? Metres(100.0) : BodyFixed(100.0),
                initialReferenceFrame: relative ? ReferenceFrame.Relative : ReferenceFrame.Absolute,
                anchorRecordingId: relative ? AnchorId : null,
                bodyFixedInitialPoint: relative ? BodyFixed(100.0) : (TrajectoryPoint?)null);
            return bg;
        }

        private static object State(BackgroundRecorder bg)
        {
            var dict = (System.Collections.IDictionary)typeof(BackgroundRecorder).GetField("loadedStates",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(bg);
            return dict[Pid];
        }

        // The engine stopped above the atmosphere: ExoPropulsive -> ExoBallistic after 1 s.
        private static void EngineStops(BackgroundRecorder bg)
        {
            MethodInfo handler = typeof(BackgroundRecorder).GetMethod(
                "HandleBackgroundEnvironmentTransition", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(handler);
            Vessel v = Vessel(Pid, alive: true, body: Body("Kerbin", true, 70000.0), altitude: 90000.0);
            foreach (double ut in new[] { 110.0, 111.5 })
                handler.Invoke(bg, new[] { State(bg), v, (object)Pid, (object)ut });
        }

        [UnityEntryFact]
        public void EnvironmentTransition_WhileRelative_KeepsTheRelativeFrame()
        {
            BackgroundRecorder bg = Build(out _);
            EngineStops(bg);

            object state = State(bg);
            bool relativeMode = (bool)state.GetType().GetField("isRelativeMode").GetValue(state);
            TrackSection open = bg.GetCurrentTrackSectionForTesting(Pid).Value;

            Assert.Equal(SegmentEnvironment.ExoBallistic, open.environment);
            // Every later sample is written as anchor metres while isRelativeMode holds, so the
            // open section must say so.
            Assert.True(relativeMode);
            Assert.Equal(ReferenceFrame.Relative, open.referenceFrame);
            Assert.Equal(AnchorId, open.anchorRecordingId);
        }

        [UnityEntryFact]
        public void SamplesAfterTheTransition_AreNotStoredAsLatLonAlt()
        {
            BackgroundRecorder bg = Build(out Recording rec);
            EngineStops(bg);
            // The sampler's own append: the anchor is unchanged, so no new section opens and the
            // point still holds anchor metres (ApplyBackgroundRelativeOffset).
            TrajectoryPoint sample = Metres(112.0);
            sample.latitude = 121.0;
            bg.AppendLoadedSampleForTesting(Pid, sample);
            bg.CloseCurrentTrackSectionForTesting(Pid, 113.0);

            FlatPointFrame frame = FlatPointFrameDispatch.Classify(
                bg.GetTrackSectionsForTesting(Pid), sample, out _);
            Assert.NotEqual(FlatPointFrame.BodyFixed, frame);
        }

        [UnityEntryFact]
        public void EnvironmentTransition_WhileRelative_SeedsBothSurfacesAndForcesASample()
        {
            BackgroundRecorder bg = Build(out _);
            EngineStops(bg);

            TrackSection open = bg.GetCurrentTrackSectionForTesting(Pid).Value;
            // The metres and their body-fixed copy carry the same instant.
            Assert.Equal(120.0, Assert.Single(open.frames).latitude);
            Assert.Equal(42.0, Assert.Single(open.bodyFixedFrames).longitude);
            Assert.Equal(open.frames[0].ut, open.bodyFixedFrames[0].ut);

            object state = State(bg);
            Assert.Equal(-1.0, (double)state.GetType().GetField("lastRecordedUT").GetValue(state));
            Assert.Contains(logLines, l => l.Contains("[BgRecorder]")
                && l.Contains("TrackSection started: env=ExoBallistic ref=Relative source=Background pid=5101"));
        }

        [UnityEntryFact]
        public void EnvironmentTransition_OfAParentAnchoredPiece_KeepsTheRelativeFrame()
        {
            BackgroundRecorder bg = Build(out _, parentAnchorId: AnchorId);
            EngineStops(bg);

            TrackSection open = bg.GetCurrentTrackSectionForTesting(Pid).Value;
            Assert.Equal(ReferenceFrame.Relative, open.referenceFrame);
            Assert.Equal(AnchorId, open.anchorRecordingId);
            Assert.Single(open.bodyFixedFrames);
        }

        [UnityEntryFact]
        public void EnvironmentTransition_WhileAbsolute_StaysAbsolute()
        {
            BackgroundRecorder bg = Build(out _, relative: false);
            EngineStops(bg);

            TrackSection open = bg.GetCurrentTrackSectionForTesting(Pid).Value;
            Assert.Equal(SegmentEnvironment.ExoBallistic, open.environment);
            Assert.Equal(ReferenceFrame.Absolute, open.referenceFrame);
            Assert.Null(open.anchorRecordingId);
            Assert.Null(open.bodyFixedFrames);
            Assert.Equal(1.5, Assert.Single(open.frames).latitude);
        }
    }
}
