using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class GhostPlaybackEngineTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostPlaybackEngineTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ClockOverrideForTesting = () => 1000.0;
            RecordingStore.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        private static EngineGhostInfo BuildEngineGhostInfo(int particleSystemCount)
        {
            var info = new EngineGhostInfo();
            SetParticleSystemCount(info, "particleSystems", particleSystemCount);
            return info;
        }

        private static RcsGhostInfo BuildRcsGhostInfo(int particleSystemCount)
        {
            var info = new RcsGhostInfo();
            SetParticleSystemCount(info, "particleSystems", particleSystemCount);
            return info;
        }

        private static void SetParticleSystemCount(object target, string fieldName, int count)
        {
            var field = target.GetType().GetField(fieldName);
            Assert.NotNull(field);

            var list = Activator.CreateInstance(field.FieldType) as IList;
            Assert.NotNull(list);

            for (int i = 0; i < count; i++)
                list.Add(null);

            field.SetValue(target, list);
        }

        private static MockTrajectory MakeAutoTrajectory(
            string recordingId, double startUT, double endUT)
        {
            return new MockTrajectory
            {
                RecordingId = recordingId,
                VesselName = recordingId,
                PlaybackEnabled = true,
            }.WithTimeRange(startUT, endUT).WithLoop(999.0, LoopTimeUnit.Auto);
        }

        private static GhostPlaybackState InvokeCreatePendingSpawnState(
            GhostPlaybackEngine engine,
            IPlaybackTrajectory traj,
            double playbackUT,
            PendingSpawnLifecycle lifecycle,
            TrajectoryPlaybackFlags flags)
        {
            MethodInfo method = typeof(GhostPlaybackEngine).GetMethod(
                "CreatePendingSpawnState",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);

            object state = method.Invoke(engine, new object[] { traj, playbackUT, lifecycle, flags });
            return Assert.IsType<GhostPlaybackState>(state);
        }

        private static bool InvokeTryPositionRelativeSectionAtPlaybackUT(
            GhostPlaybackEngine engine,
            int index,
            IPlaybackTrajectory traj,
            GhostPlaybackState state,
            double playbackUT,
            bool suppressFx)
        {
            MethodInfo method = typeof(GhostPlaybackEngine).GetMethod(
                "TryPositionRelativeSectionAtPlaybackUT",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);

            object result = method.Invoke(
                engine,
                new object[] { index, traj, state, playbackUT, suppressFx, false });
            return Assert.IsType<bool>(result);
        }

        private static bool InvokePositionLoopAtPlaybackUT(
            GhostPlaybackEngine engine,
            int index,
            IPlaybackTrajectory traj,
            GhostPlaybackState state,
            double loopUT,
            bool suppressFx,
            string callsite)
        {
            MethodInfo method = typeof(GhostPlaybackEngine).GetMethod(
                "PositionLoopAtPlaybackUT",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);

            object result = method.Invoke(
                engine,
                new object[]
                {
                    index,
                    traj,
                    state,
                    loopUT,
                    suppressFx,
                    callsite
                });
            return Assert.IsType<bool>(result);
        }

        private static void InvokePositionLoadedGhostAtPlaybackUT(
            GhostPlaybackEngine engine,
            int index,
            IPlaybackTrajectory traj,
            GhostPlaybackState state,
            double playbackUT)
        {
            MethodInfo method = typeof(GhostPlaybackEngine).GetMethod(
                "PositionLoadedGhostAtPlaybackUT",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);

            method.Invoke(
                engine,
                new object[] { index, traj, state, playbackUT });
        }

        private static bool InvokeTryHandleParentAnchoredDebrisCoverageRetired(
            GhostPlaybackEngine engine,
            int index,
            IPlaybackTrajectory traj,
            GhostPlaybackState state,
            double playbackUT,
            double currentUT,
            float warpRate,
            string callsite,
            bool emitExitWatch,
            out bool ghostActive)
        {
            MethodInfo method = typeof(GhostPlaybackEngine).GetMethod(
                "TryHandleParentAnchoredDebrisCoverageRetired",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);

            object[] args =
            {
                index,
                traj,
                state,
                playbackUT,
                currentUT,
                warpRate,
                callsite,
                emitExitWatch,
                false
            };
            object result = method.Invoke(engine, args);
            ghostActive = Assert.IsType<bool>(args[8]);
            return Assert.IsType<bool>(result);
        }

        private static GameObject MakeLoadedGhostForRoutingTest()
        {
            var ghost = (GameObject)FormatterServices.GetUninitializedObject(typeof(GameObject));
            FieldInfo cachedPtr = typeof(UnityEngine.Object).GetField(
                "m_CachedPtr",
                BindingFlags.Instance | BindingFlags.NonPublic);
            cachedPtr?.SetValue(ghost, new IntPtr(1));
            return ghost;
        }

        private sealed class SpawnPrimingPositioner : IGhostPositioner
        {
            internal int InterpolateCalls;
            internal int PositionAtPointCalls;
            internal int PositionFromOrbitCalls;
            internal int PositionLoopCalls;
            internal int ZoneCalls;
            internal int ShadowPositionCalls;
            internal double LastUT;
            internal double LastPointUT;
            internal double LastOrbitUT;
            internal double LastLoopUT;
            internal double LastRelativeUT;
            internal double LastShadowUT;
            internal Vector3 PrimedPosition = new Vector3(12f, 34f, 56f);
            // Test-controlled return value for the body-fixed positioner. When
            // false (default) the engine routes through the legacy hide path
            // exactly as it did pre-route. When true, set
            // PrimedShadowBracketBeforeUT / PrimedShadowBracketAfterUT.
            internal bool ShadowPositionShouldSucceed = false;
            internal double PrimedShadowBracketBeforeUT = double.NaN;
            internal double PrimedShadowBracketAfterUT = double.NaN;
            // When true, PositionLoop marks the frame as anchor-retired (simulating a Relative
            // section whose anchor could not resolve), so the engine's post-position body-fixed
            // fallback path is exercised.
            internal bool PositionLoopShouldRetire = false;

            public void InterpolateAndPosition(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, double ut, bool suppressFx)
            {
                InterpolateCalls++;
                LastUT = ut;
                state?.SetInterpolated(new InterpolationResult(default(Vector3), "Kerbin", 123.0));
            }

            public void InterpolateAndPositionRelative(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, double ut, bool suppressFx,
                RelativeSectionPlaybackTarget target)
            {
                LastRelativeUT = ut;
                InterpolateAndPosition(index, traj, state, ut, suppressFx);
            }

            public bool TryPositionFromBodyFixedPrimary(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, double playbackUT, RelativeSectionPlaybackTarget target,
                out double bracketBeforeUT, out double bracketAfterUT)
            {
                ShadowPositionCalls++;
                LastShadowUT = playbackUT;
                bracketBeforeUT = PrimedShadowBracketBeforeUT;
                bracketAfterUT = PrimedShadowBracketAfterUT;
                if (!ShadowPositionShouldSucceed)
                    return false;
                return true;
            }

            public void PositionAtPoint(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, TrajectoryPoint point)
            {
                PositionAtPointCalls++;
                LastPointUT = point.ut;
            }

            public void PositionAtSurface(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state)
            {
            }

            public void PositionFromOrbit(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, double ut)
            {
                PositionFromOrbitCalls++;
                LastOrbitUT = ut;
            }

            public void PositionLoop(int index, IPlaybackTrajectory traj,
                GhostPlaybackState state, double ut, bool suppressFx)
            {
                PositionLoopCalls++;
                LastLoopUT = ut;
                InterpolateAndPosition(index, traj, state, ut, suppressFx);
                if (PositionLoopShouldRetire && state != null)
                    state.anchorRetiredThisFrame = true;
            }

            public bool TryResolveExplosionAnchorPosition(int index,
                IPlaybackTrajectory traj, GhostPlaybackState state, out Vector3 worldPosition)
            {
                worldPosition = PrimedPosition;
                return true;
            }

            public ZoneRenderingResult ApplyZoneRendering(int index, GhostPlaybackState state,
                IPlaybackTrajectory traj, double distance, double playbackUT, int protectedIndex)
            {
                ZoneCalls++;
                return new ZoneRenderingResult();
            }
        }
        // ===================================================================
        // ShouldLoopPlayback — static, pure predicate
        // ===================================================================

        #region ShouldLoopPlayback

        [Fact]
        public void ShouldLoopPlayback_NullTrajectory_ReturnsFalse()
        {
            Assert.False(GhostPlaybackEngine.ShouldLoopPlayback(null));
        }

        [Fact]
        public void ShouldLoopPlayback_LoopDisabled_ReturnsFalse()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.LoopPlayback = false;
            Assert.False(GhostPlaybackEngine.ShouldLoopPlayback(traj));
        }

        [Fact]
        public void ShouldLoopPlayback_NullPoints_ReturnsFalse()
        {
            var traj = new MockTrajectory();
            traj.LoopPlayback = true;
            traj.Points = null;
            Assert.False(GhostPlaybackEngine.ShouldLoopPlayback(traj));
        }

        [Fact]
        public void ShouldLoopPlayback_EmptyPoints_ReturnsFalse()
        {
            var traj = new MockTrajectory();
            traj.LoopPlayback = true;
            // Points is empty by default
            Assert.False(GhostPlaybackEngine.ShouldLoopPlayback(traj));
        }

        [Fact]
        public void ShouldLoopPlayback_SinglePoint_ReturnsFalse()
        {
            var traj = new MockTrajectory();
            traj.LoopPlayback = true;
            traj.Points.Add(new TrajectoryPoint
            {
                ut = 100, latitude = 0, longitude = 0, altitude = 0,
                bodyName = "Kerbin", rotation = Quaternion.identity,
                velocity = Vector3.zero
            });
            Assert.False(GhostPlaybackEngine.ShouldLoopPlayback(traj));
        }

        [Fact]
        public void ShouldLoopPlayback_TooShortDuration_ReturnsFalse()
        {
            // Duration = 0.5s, which is <= MinLoopDurationSeconds (1.0)
            var traj = new MockTrajectory().WithTimeRange(100, 100.5);
            traj.LoopPlayback = true;
            Assert.False(GhostPlaybackEngine.ShouldLoopPlayback(traj));
        }

        [Fact]
        public void ShouldLoopPlayback_ExactlyMinDuration_ReturnsFalse()
        {
            // Duration == MinLoopDurationSeconds (1.0) — boundary: not strictly greater
            var traj = new MockTrajectory().WithTimeRange(100, 101);
            traj.LoopPlayback = true;
            Assert.False(GhostPlaybackEngine.ShouldLoopPlayback(traj));
        }

        [Fact]
        public void ShouldLoopPlayback_ValidLooping_ReturnsTrue()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop();
            Assert.True(GhostPlaybackEngine.ShouldLoopPlayback(traj));
        }

        [Fact]
        public void ShouldLoopPlayback_JustOverMinDuration_ReturnsTrue()
        {
            // Duration = 1.01s, which is > MinLoopDurationSeconds (1.0)
            var traj = new MockTrajectory().WithTimeRange(100, 101.01).WithLoop();
            Assert.True(GhostPlaybackEngine.ShouldLoopPlayback(traj));
        }

        [Fact]
        public void ShouldLoopPlayback_NoLogOutput()
        {
            // ShouldLoopPlayback is a pure predicate — should not produce any log output
            GhostPlaybackEngine.ShouldLoopPlayback(null);
            GhostPlaybackEngine.ShouldLoopPlayback(new MockTrajectory().WithTimeRange(100, 200).WithLoop());
            Assert.Empty(logLines);
        }

        #endregion

        #region Relative endpoint helpers

        [Fact]
        public void ResolveRecordingEndpointPlaybackUT_UsesLastPointUT()
        {
            var traj = new MockTrajectory
            {
                EndUTOverride = 200.0,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0 },
                    new TrajectoryPoint { ut = 150.0 },
                },
            };

            Assert.Equal(150.0, GhostPlaybackEngine.ResolveRecordingEndpointPlaybackUT(traj));
        }

        [Fact]
        public void ResolveRecordingEndpointPlaybackUT_NoPointsUsesOrbitEndUT()
        {
            var traj = new MockTrajectory
            {
                EndUTOverride = 300.0,
                Points = new List<TrajectoryPoint>(),
                OrbitSegments = new List<OrbitSegment>
                {
                    new OrbitSegment { startUT = 100.0, endUT = 250.0 },
                },
            };

            Assert.Equal(250.0, GhostPlaybackEngine.ResolveRecordingEndpointPlaybackUT(traj));
        }

        [Fact]
        public void TryGetCheckpointBackedOrbitEndpointUT_CheckpointSectionWithOrbitSegment_ReturnsTrue()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 200.0);
            traj.RecordingId = "checkpoint-orbit";
            traj.OrbitSegments.Add(new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = 100.0,
                endUT = 200.0,
            });
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = 100.0,
                endUT = 200.0,
                frames = traj.Points,
                checkpoints = new List<OrbitSegment>(traj.OrbitSegments),
            });

            bool result = GhostPlaybackEngine.TryGetCheckpointBackedOrbitEndpointUT(
                traj,
                GhostPlaybackEngine.ResolveRecordingEndpointPlaybackUT(traj),
                out double endpointUT,
                out int sectionIndex);

            Assert.True(result);
            Assert.Equal(200.0, endpointUT);
            Assert.Equal(0, sectionIndex);
        }

        [Fact]
        public void TryGetCheckpointBackedOrbitEndpointUT_StaleLastPointUsesCheckpointSectionEnd()
        {
            var traj = new MockTrajectory
            {
                RecordingId = "checkpoint-orbit-tail",
                EndUTOverride = 340.0,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0 },
                    new TrajectoryPoint { ut = 321.776 },
                },
            };
            traj.OrbitSegments.Add(new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = 321.776,
                endUT = 340.0,
            });
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0,
                endUT = 321.776,
                frames = traj.Points,
            });
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = 321.776,
                endUT = 340.0,
                checkpoints = new List<OrbitSegment>(traj.OrbitSegments),
            });

            double staleEndpointUT = GhostPlaybackEngine.ResolveRecordingEndpointPlaybackUT(traj);
            bool result = GhostPlaybackEngine.TryGetCheckpointBackedOrbitEndpointUT(
                traj,
                staleEndpointUT,
                out double endpointUT,
                out int sectionIndex);

            Assert.True(result);
            Assert.Equal(321.776, staleEndpointUT);
            Assert.Equal(340.0, endpointUT);
            Assert.Equal(1, sectionIndex);
        }

        [Fact]
        public void TryGetCheckpointBackedOrbitEndpointUT_PartialCheckpointTailUsesNearestOrbitEndpoint()
        {
            var traj = new MockTrajectory
            {
                RecordingId = "checkpoint-partial-tail",
                EndUTOverride = 340.0,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0 },
                    new TrajectoryPoint { ut = 321.776 },
                },
            };
            traj.OrbitSegments.Add(new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = 321.776,
                endUT = 339.75,
            });
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0,
                endUT = 321.776,
                frames = traj.Points,
            });
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = 321.776,
                endUT = 340.0,
                checkpoints = new List<OrbitSegment>(traj.OrbitSegments),
            });

            bool result = GhostPlaybackEngine.TryGetCheckpointBackedOrbitEndpointUT(
                traj,
                GhostPlaybackEngine.ResolveRecordingEndpointPlaybackUT(traj),
                out double endpointUT,
                out int sectionIndex);

            Assert.True(result);
            Assert.Equal(339.75, endpointUT);
            Assert.Equal(1, sectionIndex);
        }

        [Fact]
        public void TryGetCheckpointBackedOrbitEndpointUT_AbsoluteSectionReturnsFalse()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 200.0);
            traj.OrbitSegments.Add(new OrbitSegment
            {
                bodyName = "Kerbin",
                startUT = 100.0,
                endUT = 200.0,
            });
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0,
                endUT = 200.0,
                frames = traj.Points,
            });

            bool result = GhostPlaybackEngine.TryGetCheckpointBackedOrbitEndpointUT(
                traj,
                200.0,
                out _,
                out _);

            Assert.False(result);
        }

        [Fact]
        public void TryGetCheckpointBackedOrbitEndpointUT_NoOrbitSegmentReturnsFalse()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 200.0);
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = 100.0,
                endUT = 200.0,
                frames = traj.Points,
            });

            bool result = GhostPlaybackEngine.TryGetCheckpointBackedOrbitEndpointUT(
                traj,
                200.0,
                out _,
                out _);

            Assert.False(result);
        }

        [Fact]
        public void ShouldUseOrbitTailPlayback_AfterLastFlatPointInOrbitSegment_ReturnsTrue()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 158.971);
            traj.EndUTOverride = 1971.0;
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 158.971,
                endUT = 1971.0,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                isPredicted = true,
            });

            Assert.True(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(traj, 161.482));
        }

        [Fact]
        public void ShouldUseOrbitTailPlayback_AtLastFlatPoint_ReturnsFalse()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 158.971);
            traj.EndUTOverride = 1971.0;
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 158.971,
                endUT = 1971.0,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                isPredicted = true,
            });

            Assert.False(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(traj, 158.971));
        }

        [Fact]
        public void ShouldUseOrbitTailPlayback_AfterLastFlatPointOutsideOrbitSegment_SlidesNotBridges()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 158.971);
            traj.EndUTOverride = 1971.0;
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 200.0,
                endUT = 1971.0,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                isPredicted = true,
            });

            // A 41 s gap is past the bridge cap: no back-propagated bridge, a slide instead
            // (owner ruling L5), which the orbit-tail dispatch carries.
            Assert.False(GhostPlaybackEngine.TryFindOrbitTailPlaybackSegment(traj, 161.482, out _, out _));
            Assert.True(GhostPlaybackEngine.TryFindPredictedOrbitTailSlide(traj, 161.482, out _, out _, out _));
            Assert.True(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(traj, 161.482));
        }

        [Fact]
        public void ShouldUseOrbitTailPlayback_DegenerateInRangeSegment_ReturnsFalse()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 158.971);
            traj.EndUTOverride = 1971.0;
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 158.971,
                endUT = 1971.0,
                bodyName = "Kerbin",
                semiMajorAxis = 0.0,
                isPredicted = true,
            });

            Assert.False(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(traj, 161.482));
        }

        [Fact]
        public void ShouldUseOrbitTailPlayback_BeforeNearPredictedSegmentStart_BridgesGap()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 497.79);
            traj.EndUTOverride = 1971.0;
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 498.168,
                endUT = 1971.0,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                isPredicted = true,
            });

            Assert.True(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(traj, 497.98));
        }

        [Fact]
        public void ShouldUseOrbitTailPlayback_DegeneratePredictedBridgeSegment_ReturnsFalse()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 497.79);
            traj.EndUTOverride = 1971.0;
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 498.168,
                endUT = 1971.0,
                bodyName = "Kerbin",
                semiMajorAxis = double.NaN,
                isPredicted = true,
            });

            Assert.False(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(traj, 497.98));
        }

        [Fact]
        public void ShouldUseOrbitTailPlayback_BeforeDistantPredictedSegmentStart_DoesNotBridgeGap()
        {
            // A predicted tail whose startUT is more than
            // PredictedOrbitTailBridgeMaxGapSeconds (30s) past the last authored point
            // is not a coast-continuation gap we can safely back-propagate across
            // (e.g. the v0.9.2 ~1226s merge-artifact gap), so it is not bridged.
            var traj = new MockTrajectory().WithTimeRange(100.0, 497.79);
            traj.EndUTOverride = 1971.0;
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 540.0,   // gap 42.21s, beyond the 30s bridge cap
                endUT = 1971.0,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                isPredicted = true,
            });

            Assert.False(GhostPlaybackEngine.TryFindOrbitTailPlaybackSegment(traj, 500.0, out _, out _));
            // Owner ruling L5: the gap is not bridged, the ghost slides across it to the tail.
            Assert.True(GhostPlaybackEngine.TryFindPredictedOrbitTailSlide(traj, 500.0, out _, out _, out _));
            Assert.True(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(traj, 500.0));
        }

        [Fact]
        public void ShouldUseOrbitTailPlayback_DestroyedTailBridgesFinalizerGap()
        {
            // The destroyed-specific bridge tier was unified into the single 30s
            // PredictedOrbitTailBridgeMaxGapSeconds cap; a destroyed terminal still
            // bridges its (small) finalizer gap, now via that shared cap.
            var traj = new MockTrajectory().WithTimeRange(100.0, 687.58);
            traj.EndUTOverride = 1683.91;
            traj.TerminalStateValue = TerminalState.Destroyed;
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 690.40,
                endUT = 1683.91,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                isPredicted = true,
            });

            Assert.True(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(traj, 689.74));
        }

        [Fact]
        public void TryFindOrbitTailPlaybackSegment_ReturnsSegmentIndexForBridge()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 497.79);
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 450.0,
                endUT = 470.0,
                bodyName = "Kerbin",
                semiMajorAxis = 690000.0,
                isPredicted = false,
            });
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 498.168,
                endUT = 1971.0,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                isPredicted = true,
            });

            bool found = GhostPlaybackEngine.TryFindOrbitTailPlaybackSegment(
                traj, 497.98, out OrbitSegment segment, out int segmentIndex);

            Assert.True(found);
            Assert.Equal(1, segmentIndex);
            Assert.Equal(498.168, segment.startUT, 3);
        }

        [Fact]
        public void ShouldUseOrbitTailPlayback_BeforeOnRailsTransitionGap_BridgesGap()
        {
            // Regression: payload-to-orbit teleport (v0.9.3). The predicted coast
            // tail's startUT sits ~21s past the last authored point (the unsampled
            // window between the vessel going on-rails and the on-rails / scene-exit
            // orbit snapshot). Before the fix this 21s gap exceeded the 0.5s bridge
            // cap, so the ghost held the last-point pose through the gap and then
            // teleported ~34km to the orbit when it activated. The 30s cap now bridges
            // it: the orbit is played (back-propagated) through the gap.
            var traj = new MockTrajectory().WithTimeRange(292.57, 338.72);
            traj.EndUTOverride = 1364.71;
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 359.64,
                endUT = 1364.71,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                isPredicted = true,
            });

            // A frame inside the [lastPoint, startUT] gap now routes to orbit-tail
            // playback instead of clamping to the last point.
            Assert.True(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(traj, 345.0));
            // The very first frame past the last point bridges too.
            Assert.True(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(traj, 338.75));
        }

        [Fact]
        public void TryFindOrbitTailPlaybackSegment_BridgesOnRailsTransitionGap()
        {
            var traj = new MockTrajectory().WithTimeRange(292.57, 338.72);
            traj.EndUTOverride = 1364.71;
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 359.64,
                endUT = 1364.71,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                isPredicted = true,
            });

            bool found = GhostPlaybackEngine.TryFindOrbitTailPlaybackSegment(
                traj, 345.0, out OrbitSegment segment, out int segmentIndex);

            Assert.True(found);
            Assert.Equal(0, segmentIndex);
            Assert.Equal(359.64, segment.startUT, 3);
        }

        [Fact]
        public void PredictedOrbitTailContinuity_EngagesOnFirstOrbitFrameAcrossOnRailsGap()
        {
            // The continuity offset must pin the orbit-tail handoff on the first
            // bridged frame so there is no teleport. For the payload-to-orbit gap
            // (last point 338.72 -> orbit start 359.64) the blend window is the 10s
            // cap, the offset weight is ~1 at the first frame past the last point, and
            // it eases to 0 by lastPoint + blend (still inside the gap, where the ghost
            // is already riding the pure back-propagated orbit).
            const double lastPointUT = 338.72;
            const double segmentStartUT = 359.64;

            double blend = GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityBlendSeconds(
                lastPointUT, segmentStartUT);
            Assert.Equal(10.0, blend, 3);

            double firstFrameWeight = GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityWeight(
                lastPointUT, lastPointUT + 0.02, blend);
            Assert.True(firstFrameWeight > 0.99,
                $"first-frame weight {firstFrameWeight} should pin the handoff");

            double endOfBlendWeight = GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityWeight(
                lastPointUT, lastPointUT + blend, blend);
            Assert.Equal(0.0, endOfBlendWeight, 3);
        }

        [Fact]
        public void ShouldUseOrbitTailPlayback_GapExactlyAtBridgeCap_BridgesButNotJustBeyond()
        {
            // Pin the cap boundary: a gap equal to PredictedOrbitTailBridgeMaxGapSeconds
            // bridges (the loop check is gap > cap + 1e-6), a gap just beyond does not.
            const double lastPointUT = 100.0;
            double cap = GhostPlaybackEngine.PredictedOrbitTailBridgeMaxGapSeconds;
            double playbackUT = lastPointUT + cap - 1.0; // inside the gap, before startUT

            var atCap = new MockTrajectory().WithTimeRange(70.0, lastPointUT);
            atCap.EndUTOverride = 1100.0;
            atCap.OrbitSegments.Add(new OrbitSegment
            {
                startUT = lastPointUT + cap,   // gap == cap
                endUT = 1100.0,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                isPredicted = true,
            });
            Assert.True(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(atCap, playbackUT));

            var beyondCap = new MockTrajectory().WithTimeRange(70.0, lastPointUT);
            beyondCap.EndUTOverride = 1100.0;
            beyondCap.OrbitSegments.Add(new OrbitSegment
            {
                startUT = lastPointUT + cap + 0.5,   // gap just beyond cap
                endUT = 1100.0,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                isPredicted = true,
            });
            Assert.False(GhostPlaybackEngine.TryFindOrbitTailPlaybackSegment(beyondCap, playbackUT, out _, out _));
            Assert.False(GhostPlaybackEngine.TryFindPredictedOrbitTailSlide(atCap, playbackUT, out _, out _, out _));
            Assert.True(GhostPlaybackEngine.TryFindPredictedOrbitTailSlide(beyondCap, playbackUT, out _, out _, out _));
        }

        [Fact]
        public void ShouldPrimeSinglePointGhostFromOrbit_UsesOrbitTailGate()
        {
            var traj = new MockTrajectory
            {
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 158.971, bodyName = "Kerbin" },
                },
                EndUTOverride = 1971.0,
            };
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 158.971,
                endUT = 1971.0,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                isPredicted = true,
            });

            Assert.False(GhostPlaybackEngine.ShouldPrimeSinglePointGhostFromOrbit(traj, 158.971));
            Assert.True(GhostPlaybackEngine.ShouldPrimeSinglePointGhostFromOrbit(traj, 161.482));
        }

        [Fact]
        public void TryGetRelativeSectionAtUT_RelativeEndpointReturnsSectionTarget()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.RecordingId = "focus-rec";
            traj.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 110.0,
                anchorRecordingId = "anchor-rec",
                frames = traj.Points,
            });

            bool result = GhostPlaybackEngine.TryGetRelativeSectionAtUT(
                traj,
                GhostPlaybackEngine.ResolveRecordingEndpointPlaybackUT(traj),
                out RelativeSectionPlaybackTarget target);

            Assert.True(result);
            Assert.Equal("focus-rec", target.RecordingId);
            Assert.Equal(0, target.SectionIndex);
            Assert.Equal("anchor-rec", target.AnchorRecordingId);
            Assert.True(target.HasAnchorRecordingId);
            Assert.Equal(ReferenceFrame.Relative, target.Section.referenceFrame);
        }

        [Fact]
        public void TryGetRelativeSectionAtUT_SinglePointRelativeEndpointStillRoutesRelative()
        {
            var traj = new MockTrajectory
            {
                RecordingId = "focus-single",
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 110.0 },
                },
            };
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 110.0,
                anchorRecordingId = "anchor-single",
                frames = traj.Points,
            });

            bool result = GhostPlaybackEngine.TryGetRelativeSectionAtUT(
                traj,
                GhostPlaybackEngine.ResolveRecordingEndpointPlaybackUT(traj),
                out RelativeSectionPlaybackTarget target);

            Assert.True(result);
            Assert.Equal("anchor-single", target.AnchorRecordingId);
            Assert.Equal(0, target.SectionIndex);
        }

        [Fact]
        public void TryGetRelativeSectionAtUT_LegacyMissingAnchorStillRoutesButDoesNotInventPid()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.RecordingId = "legacy-focus";
            traj.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 110.0,
                anchorVesselId = 0u,
                frames = traj.Points,
            });

            bool result = GhostPlaybackEngine.TryGetRelativeSectionAtUT(
                traj, 110.0, out RelativeSectionPlaybackTarget target);

            Assert.True(result);
            Assert.False(target.HasAnchorRecordingId);
            Assert.Equal(0u, target.Section.anchorVesselId);
        }

        [Fact]
        public void TryGetRelativeSectionAtUT_AbsoluteEndpointReturnsFalse()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0,
                endUT = 110.0,
                frames = traj.Points,
            });

            bool result = GhostPlaybackEngine.TryGetRelativeSectionAtUT(
                traj, 110.0, out RelativeSectionPlaybackTarget target);

            Assert.False(result);
            Assert.Equal(default(RelativeSectionPlaybackTarget), target);
        }

        [Fact]
        public void ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage_AfterRelativeSection_ReturnsTrue()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();

            Assert.True(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj, 111.0));
        }

        [Fact]
        public void ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage_InsideRelativeSectionWithoutBodyFixed_ReturnsTrue()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();

            Assert.True(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj,
                105.0,
                out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic));
            Assert.Equal("relative-only-without-body-fixed-primary", diagnostic.Reason);
            Assert.True(diagnostic.RelativeFramesCoverUT);
            Assert.False(diagnostic.BodyFixedFramesCoverUT);
        }

        [Fact]
        public void ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage_BodyFixedPrimaryCover_ReturnsFalse()
        {
            var traj = MakeParentAnchoredDebrisWithShadowFrames();

            Assert.False(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj,
                105.0,
                out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic));
            Assert.Equal("covered-by-body-fixed-primary", diagnostic.Reason);
            Assert.True(diagnostic.RelativeFramesCoverUT);
            Assert.True(diagnostic.BodyFixedFramesCoverUT);
        }

        [Fact]
        public void ShouldSkipRecordedRelativeResolverForAuthoredFrameGap_BodyFixedPrimaryCover_ReturnsTrue()
        {
            var traj = MakeParentAnchoredDebrisWithShadowFrames();

            Assert.True(GhostPlaybackEngine.ShouldSkipRecordedRelativeResolverForAuthoredFrameGap(
                traj,
                105.0,
                out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic));
            Assert.Equal("covered-by-body-fixed-primary", diagnostic.Reason);
            Assert.True(diagnostic.RelativeFramesCoverUT);
            Assert.True(diagnostic.BodyFixedFramesCoverUT);
        }

        [Fact]
        public void ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage_InsideSectionAfterAuthoredFrames_ReturnsTrue()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            TrackSection section = traj.TrackSections[0];
            section.endUT = 140.0;
            section.bodyFixedFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 100.0 },
                new TrajectoryPoint { ut = 110.0 },
            };
            traj.TrackSections[0] = section;

            Assert.True(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj,
                120.0,
                out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic));
            Assert.Equal("relative-and-body-fixed-frames-out-of-range", diagnostic.Reason);
            Assert.Equal(0, diagnostic.SectionIndex);
            Assert.Equal(100.0, diagnostic.FirstRelativeFrameUT);
            Assert.Equal(110.0, diagnostic.LastRelativeFrameUT);
            Assert.Equal(100.0, diagnostic.FirstBodyFixedFrameUT);
            Assert.Equal(110.0, diagnostic.LastBodyFixedFrameUT);
        }

        [Fact]
        public void ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage_ShadowFramesCover_ReturnsFalse()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            TrackSection section = traj.TrackSections[0];
            section.endUT = 140.0;
            section.bodyFixedFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 100.0 },
                new TrajectoryPoint { ut = 130.0 },
            };
            traj.TrackSections[0] = section;

            Assert.False(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj,
                120.0,
                out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic));
            Assert.Equal("covered-by-body-fixed-primary", diagnostic.Reason);
            Assert.False(diagnostic.RelativeFramesCoverUT);
            Assert.True(diagnostic.BodyFixedFramesCoverUT);
        }

        [Fact]
        public void AuthoredFrameGapHasShadowCoverage_ShadowCoveredGapWithOrbitTail_ReturnsTrue()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            TrackSection section = traj.TrackSections[0];
            section.endUT = 140.0;
            section.bodyFixedFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 100.0 },
                new TrajectoryPoint { ut = 130.0 },
            };
            traj.TrackSections[0] = section;
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 111.0,
                endUT = 140.0,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
            });

            Assert.True(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(traj, 120.0));
            Assert.True(GhostPlaybackEngine.AuthoredFrameGapHasShadowCoverage(
                traj, 120.0));
        }

        [Fact]
        public void ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage_SingleBodyFixedPrimaryFrame_ReturnsTrue()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            TrackSection section = traj.TrackSections[0];
            section.endUT = 140.0;
            section.bodyFixedFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 120.0 },
            };
            traj.TrackSections[0] = section;

            Assert.True(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj,
                120.0,
                out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic));
            Assert.Equal("relative-and-body-fixed-frames-out-of-range", diagnostic.Reason);
            Assert.False(diagnostic.RelativeFramesCoverUT);
            Assert.False(diagnostic.BodyFixedFramesCoverUT);
            Assert.Equal(120.0, diagnostic.FirstBodyFixedFrameUT);
            Assert.Equal(120.0, diagnostic.LastBodyFixedFrameUT);
        }

        [Fact]
        public void ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage_LiveAnchorLoopDebris_ReturnsFalse()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            traj.LoopAnchorVesselId = 77u;
            TrackSection section = traj.TrackSections[0];
            section.endUT = 140.0;
            traj.TrackSections[0] = section;

            Assert.False(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj, 120.0));
        }

        [Fact]
        public void ShouldUseLoopAnchoredDebrisChain_ParentLoopAnchorWithRelativeSection_ReturnsTrue()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            RecordingStore.AddCommittedTreeForTesting(
                MakeDebrisChainTree(ReferenceFrame.Relative, parentLoopAnchorVesselId: 77u));

            Assert.True(GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain(traj, 105.0));
        }

        [Theory]
        [InlineData(77u, true)]  // the far end of a chain as long as the tree is still reached
        [InlineData(0u, false)]  // no loop anchor, and the parents point at each other: it must end
        public void ShouldUseLoopAnchoredDebrisChain_WalksTheWholeTreeAndEndsOnACycle(
            uint farLoopAnchor, bool expected)
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            RecordingTree tree = MakeDebrisChainTree(
                ReferenceFrame.Relative, parentLoopAnchorVesselId: 0u);
            // The walk follows each section's anchor: parent-rec -> loop-root-rec -> parent-rec.
            TrackSection back = tree.Recordings["parent-rec"].TrackSections[0];
            back.anchorRecordingId = "parent-rec";
            tree.Recordings["loop-root-rec"] = new Recording
            {
                RecordingId = "loop-root-rec",
                LoopAnchorVesselId = farLoopAnchor,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                TrackSections = new List<TrackSection> { back },
            };
            RecordingStore.AddCommittedTreeForTesting(tree);

            Assert.Equal(expected, GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain(traj, 105.0));
        }

        [Fact]
        public void ShouldUseLoopAnchoredDebrisChain_NonLoopParentWithLivePidRelativeSection_ReturnsFalse()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            RecordingTree tree = MakeDebrisChainTree(
                ReferenceFrame.Relative,
                parentLoopAnchorVesselId: 0u);
            TrackSection parentSection = tree.Recordings["parent-rec"].TrackSections[0];
            parentSection.anchorVesselId = 77u;
            tree.Recordings["parent-rec"].TrackSections[0] = parentSection;
            RecordingStore.AddCommittedTreeForTesting(tree);

            Assert.False(GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain(traj, 105.0));
        }

        [Fact]
        public void ShouldUseLoopAnchoredDebrisChain_LoopParentWithMismatchedSectionAnchorPid_ReturnsFalse()
        {
            // Mid-loop anchor flip: recording declares LoopAnchorVesselId=77 but
            // the Relative section points at pid=99. Engine must reject this so
            // playback falls to body-fixed primary instead of chasing a non-loop
            // live PID across iterations.
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            RecordingTree tree = MakeDebrisChainTree(
                ReferenceFrame.Relative,
                parentLoopAnchorVesselId: 77u);
            TrackSection parentSection = tree.Recordings["parent-rec"].TrackSections[0];
            parentSection.anchorVesselId = 99u;
            tree.Recordings["parent-rec"].TrackSections[0] = parentSection;
            RecordingStore.AddCommittedTreeForTesting(tree);

            Assert.False(GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain(traj, 105.0));
        }

        [Fact]
        public void ParentAnchoredCoveragePolicy_InheritedLoopAnchoredDebrisChain_DoesNotApplyOrdinaryRetirement()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            RecordingStore.AddCommittedTreeForTesting(
                MakeDebrisChainTree(ReferenceFrame.Relative, parentLoopAnchorVesselId: 77u));

            Assert.True(GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain(traj, 105.0));
            Assert.False(GhostPlaybackEngine.ShouldApplyOrdinaryParentAnchoredDebrisCoveragePolicy(
                traj, 105.0));
            Assert.False(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj,
                105.0,
                out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic retireDiagnostic));
            Assert.False(GhostPlaybackEngine.ShouldSkipRecordedRelativeResolverForAuthoredFrameGap(
                traj,
                105.0,
                out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic gapDiagnostic));
            Assert.Equal(
                default(DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic),
                retireDiagnostic);
            Assert.Equal(
                default(DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic),
                gapDiagnostic);
        }

        [Fact]
        public void ShouldUseLoopAnchoredDebrisChain_ParentLoopAnchorWithAbsoluteSection_ReturnsFalse()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            RecordingStore.AddCommittedTreeForTesting(
                MakeDebrisChainTree(ReferenceFrame.Absolute, parentLoopAnchorVesselId: 77u));

            Assert.False(GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain(traj, 105.0));
        }

        [Fact]
        public void ShouldUseLoopAnchoredDebrisChain_ParentLoopAnchorWithoutCoveringSection_ReturnsFalse()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            RecordingStore.AddCommittedTreeForTesting(
                MakeDebrisChainTree(ReferenceFrame.Relative, parentLoopAnchorVesselId: 77u));

            Assert.False(GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain(traj, 120.0));
        }

        [Fact]
        public void ShouldUseLoopAnchoredDebrisChain_ParentLoopAnchorSectionOutlivesFrames_ReturnsFalse()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            RecordingTree tree = MakeDebrisChainTree(ReferenceFrame.Relative, parentLoopAnchorVesselId: 77u);
            TrackSection parentSection = tree.Recordings["parent-rec"].TrackSections[0];
            parentSection.endUT = 140.0;
            parentSection.frames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 100.0 },
                new TrajectoryPoint { ut = 110.0 },
            };
            tree.Recordings["parent-rec"].TrackSections[0] = parentSection;
            RecordingStore.AddCommittedTreeForTesting(tree);

            Assert.False(GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain(traj, 120.0));
        }

        [Fact]
        public void ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage_SingleRelativeFrameWithoutBodyFixed_ReturnsTrue()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            TrackSection section = traj.TrackSections[0];
            section.endUT = 140.0;
            section.frames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 100.0 },
            };
            traj.TrackSections[0] = section;

            Assert.True(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj,
                120.0,
                out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic));
            Assert.Equal("relative-only-without-body-fixed-primary", diagnostic.Reason);
        }

        [Fact]
        public void ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage_ProjectedFlatPointsWithoutBodyFixed_ReturnsTrue()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            TrackSection section = traj.TrackSections[0];
            section.frames = null;
            traj.TrackSections[0] = section;

            Assert.True(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj,
                105.0,
                out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic));
            Assert.Equal("relative-only-without-body-fixed-primary", diagnostic.Reason);
            Assert.Equal(100.0, diagnostic.FirstRelativeFrameUT);
            Assert.Equal(110.0, diagnostic.LastRelativeFrameUT);
        }

        [Fact]
        public void ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage_EmptyFramesAndNoProjectedPoints_ReturnsTrue()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            traj.Points.Clear();
            TrackSection section = traj.TrackSections[0];
            section.frames = new List<TrajectoryPoint>();
            section.bodyFixedFrames = new List<TrajectoryPoint>();
            traj.TrackSections[0] = section;

            Assert.True(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj,
                105.0,
                out DebrisRelativePlaybackPolicy.ParentAnchoredDebrisCoverageDiagnostic diagnostic));
            Assert.Equal("relative-and-body-fixed-frames-out-of-range", diagnostic.Reason);
        }

        [Fact]
        public void ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage_AbsoluteSection_ReturnsFalse()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            TrackSection section = traj.TrackSections[0];
            section.referenceFrame = ReferenceFrame.Absolute;
            traj.TrackSections[0] = section;

            Assert.False(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj, 105.0));
        }

        [Fact]
        public void ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage_LegacyDebris_ReturnsFalse()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            traj.ParentAnchorRecordingId = null;

            Assert.False(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj, 111.0));
        }

        [Fact]
        public void ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage_EmptyParentId_ReturnsTrue()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            traj.ParentAnchorRecordingId = "";

            Assert.True(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj, 111.0));
        }

        [Fact]
        public void IsParentAnchoredBodyFixedPrimaryCandidate_ControlledChild_True()
        {
            // The reported bug: a controlled-decoupled child (IsDebris=false) that carries a
            // ParentAnchorRecordingId (a continuing upper stage transiently recorded Relative to a
            // sibling) MUST be a body-fixed-primary candidate so the loop path renders it from its
            // own bodyFixedFrames. WHAT MAKES IT FAIL: gating on IsDebris (the old loop-path gate)
            // returns false here, dropping the child to the plain relative resolver, which retires
            // it to a garbage position once its sibling anchor ends early.
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            traj.IsDebris = false;
            Assert.True(GhostPlaybackEngine.IsParentAnchoredBodyFixedPrimaryCandidate(traj));
        }

        [Fact]
        public void IsParentAnchoredBodyFixedPrimaryCandidate_GenuineDebris_True()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            traj.IsDebris = true;
            Assert.True(GhostPlaybackEngine.IsParentAnchoredBodyFixedPrimaryCandidate(traj));
        }

        [Fact]
        public void IsParentAnchoredBodyFixedPrimaryCandidate_NoParentAnchor_False()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            traj.ParentAnchorRecordingId = null;
            Assert.False(GhostPlaybackEngine.IsParentAnchoredBodyFixedPrimaryCandidate(traj));

            traj.ParentAnchorRecordingId = "";
            Assert.False(GhostPlaybackEngine.IsParentAnchoredBodyFixedPrimaryCandidate(traj));
        }

        [Fact]
        public void ResolveRecordingEndpointCoverageUT_OrbitEndpointPastRelativeCoverage_UsesOrbitEndpoint()
        {
            var traj = MakeParentAnchoredDebrisWithShadowFrames();
            traj.EndpointPhase = RecordingEndpointPhase.OrbitSegment;
            traj.EndpointBodyName = "Kerbin";
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 110.0,
                endUT = 130.0,
                bodyName = "Kerbin",
            });

            double pointEndpointUT = GhostPlaybackEngine.ResolveRecordingEndpointPlaybackUT(traj);
            double coverageUT = GhostPlaybackEngine.ResolveRecordingEndpointCoverageUT(traj);

            Assert.Equal(110.0, pointEndpointUT);
            Assert.Equal(130.0, coverageUT);
            Assert.False(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj, pointEndpointUT));
            Assert.True(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(
                traj, coverageUT));
        }

        [Fact]
        public void ShouldCompleteParentAnchoredDebrisEndpointCoverageMiss_OrbitEndpointPastRelativeCoverage_ReturnsTrue()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            traj.EndpointPhase = RecordingEndpointPhase.OrbitSegment;
            traj.EndpointBodyName = "Kerbin";
            traj.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 110.0,
                endUT = 130.0,
                bodyName = "Kerbin",
            });

            Assert.True(GhostPlaybackEngine.ShouldCompleteParentAnchoredDebrisEndpointCoverageMiss(traj));
        }

        [Fact]
        public void ShouldCompleteParentAnchoredDebrisEndpointCoverageMiss_EndpointInsideRelativeCoverage_ReturnsFalse()
        {
            var traj = MakeParentAnchoredDebrisWithShadowFrames();

            Assert.False(GhostPlaybackEngine.ShouldCompleteParentAnchoredDebrisEndpointCoverageMiss(traj));
        }

        /// <summary>A friend's looped ship in the lane of their flights: a slot that forgot nothing shows no second launch after a fast clock.</summary>
        [Fact]
        public void ARestartedSlot_HasNotCompletedYet()
        {
            var engine = new GhostPlaybackEngine(null);
            var marks = new[] { "completedEventFired", "earlyDestroyedDebrisCompleted" }.Select(name => (HashSet<int>)typeof(GhostPlaybackEngine)
                .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(engine)).ToList();
            marks.ForEach(m => m.UnionWith(new[] { 3, 4 }));

            // Without a ghost: the launch before had ended.
            engine.RestartSlot(3, null, default(TrajectoryPlaybackFlags), "next launch");

            Assert.All(marks, m => Assert.Equal(new[] { 4 }, m));
        }

        [Fact]
        public void TryPositionRelativeSectionAtPlaybackUT_ParentAnchoredDebrisWithoutBodyFixed_RetiresInsteadOfRelativeFallback()
        {
            var positioner = new SpawnPrimingPositioner();
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X Debris",
                ghost = null,
            };

            bool handled = InvokeTryPositionRelativeSectionAtPlaybackUT(
                engine,
                index: 3,
                traj: traj,
                state: state,
                playbackUT: 105.0,
                suppressFx: true);

            Assert.True(handled);
            Assert.True(state.anchorRetiredThisFrame);
            Assert.Equal(0, positioner.InterpolateCalls);
            Assert.Equal(0, positioner.ShadowPositionCalls);
            Assert.Contains(logLines, l =>
                l.Contains("[Anchor]")
                && l.Contains("recorded-relative-retired")
                && l.Contains("coverageReason=relative-only-without-body-fixed-primary")
                && l.Contains("recordingId=debris-rec"));
        }

        [Fact]
        public void TryPositionRelativeSectionAtPlaybackUT_ParentAnchoredDebrisOutsideCoverage_Retires()
        {
            var positioner = new SpawnPrimingPositioner();
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X Debris",
                ghost = null,
            };

            bool handled = InvokeTryPositionRelativeSectionAtPlaybackUT(
                engine,
                index: 3,
                traj: traj,
                state: state,
                playbackUT: 111.0,
                suppressFx: true);

            Assert.True(handled);
            Assert.True(state.anchorRetiredThisFrame);
            Assert.Equal(0, positioner.InterpolateCalls);
            Assert.Equal(0, positioner.PositionAtPointCalls);
            Assert.Contains(logLines, l =>
                l.Contains("[Anchor]")
                && l.Contains("recorded-relative-retired")
                && l.Contains("reason=parent-anchored-debris-outside-relative-coverage")
                && l.Contains("coverageReason=no-covering-section")
                && l.Contains("recordingId=debris-rec"));
        }

        [Fact]
        public void TryPositionRelativeSectionAtPlaybackUT_ParentAnchoredDebrisAfterAuthoredFrames_Retires()
        {
            var positioner = new SpawnPrimingPositioner();
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            TrackSection section = traj.TrackSections[0];
            section.endUT = 140.0;
            section.bodyFixedFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 100.0 },
                new TrajectoryPoint { ut = 110.0 },
            };
            traj.TrackSections[0] = section;
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X Debris",
                ghost = null,
            };

            bool handled = InvokeTryPositionRelativeSectionAtPlaybackUT(
                engine,
                index: 3,
                traj: traj,
                state: state,
                playbackUT: 120.0,
                suppressFx: true);

            Assert.True(handled);
            Assert.True(state.anchorRetiredThisFrame);
            Assert.Equal(0, positioner.InterpolateCalls);
            Assert.Contains(logLines, l =>
                l.Contains("[Anchor]")
                && l.Contains("recorded-relative-retired")
                && l.Contains("reason=parent-anchored-debris-outside-relative-coverage")
                && l.Contains("coverageReason=relative-and-body-fixed-frames-out-of-range")
                && l.Contains("recordingId=debris-rec"));
        }

        [Fact]
        public void TryPositionRelativeSectionAtPlaybackUT_BodyFixedCoveredButVisualMissing_RetiresInsteadOfRelativeFallback()
        {
            var positioner = new SpawnPrimingPositioner
            {
                ShadowPositionShouldSucceed = true,
                PrimedShadowBracketBeforeUT = 100.0,
                PrimedShadowBracketAfterUT = 130.0,
            };
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            TrackSection section = traj.TrackSections[0];
            section.endUT = 140.0;
            section.bodyFixedFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 100.0 },
                new TrajectoryPoint { ut = 130.0 },
            };
            traj.TrackSections[0] = section;
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X Debris",
                ghost = null,
            };

            bool handled = InvokeTryPositionRelativeSectionAtPlaybackUT(
                engine,
                index: 3,
                traj: traj,
                state: state,
                playbackUT: 120.0,
                suppressFx: true);

            Assert.True(handled);
            Assert.True(state.anchorRetiredThisFrame);
            Assert.Equal(0, positioner.ShadowPositionCalls);
            Assert.Equal(0, positioner.InterpolateCalls);
            Assert.Contains(logLines, l =>
                l.Contains("[Anchor]")
                && l.Contains("recorded-relative-retired")
                && l.Contains("coverageReason=body-fixed-primary-position-failed")
                && l.Contains("recordingId=debris-rec"));
        }

        [Fact]
        public void PositionLoadedGhostAtPlaybackUT_ParentAnchoredDebrisBodyFixedCovered_UsesBodyFixedPrimary()
        {
            var positioner = new SpawnPrimingPositioner
            {
                ShadowPositionShouldSucceed = true,
                PrimedShadowBracketBeforeUT = 100.0,
                PrimedShadowBracketAfterUT = 130.0,
            };
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            TrackSection section = traj.TrackSections[0];
            section.endUT = 140.0;
            section.bodyFixedFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 100.0 },
                new TrajectoryPoint { ut = 130.0 },
            };
            traj.TrackSections[0] = section;
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X Debris",
                ghost = MakeLoadedGhostForRoutingTest(),
            };

            InvokePositionLoadedGhostAtPlaybackUT(
                engine,
                index: 3,
                traj: traj,
                state: state,
                playbackUT: 120.0);

            Assert.Equal(1, positioner.ShadowPositionCalls);
            Assert.Equal(0, positioner.InterpolateCalls);
            Assert.Equal(0, positioner.PositionFromOrbitCalls);
            Assert.False(state.anchorRetiredThisFrame);
            Assert.Contains(logLines, l =>
                l.Contains("[Anchor]")
                && l.Contains("body-fixed-primary-route")
                && l.Contains("phase=loaded-direct-authored-frame-gap")
                && l.Contains("bodyFixedFrames=2"));
        }

        [Fact]
        public void ShouldUseLoopAnchoredDebrisChain_AnswersFromTheCatalogItIsGiven_NotTheStore()
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            RecordingTree loopChain = MakeDebrisChainTree(ReferenceFrame.Relative, parentLoopAnchorVesselId: 77u);
            var knows = new FakeEngineCatalog(loopChain);

            Assert.True(GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain(traj, 105.0, knows));
            Assert.Equal(1, knows.TreeHoldingCalls);
            Assert.Equal(CatalogTreeOrder.PendingFirstNonNull, knows.LastOrder);
            Assert.False(GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain(traj, 105.0));

            RecordingStore.AddCommittedTreeForTesting(loopChain);
            Assert.True(GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain(traj, 105.0));
            Assert.False(GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain(
                traj, 105.0, new FakeEngineCatalog(null)));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void ShouldUseLoopAnchoredDebrisChain_BlankRecordingId_NeverAsksTheCatalog(string recordingId)
        {
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            traj.RecordingId = recordingId;
            var catalog = new FakeEngineCatalog(null);

            Assert.False(GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain(traj, 105.0, catalog));
            Assert.Equal(0, catalog.TreeHoldingCalls);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void EngineInstance_ReadsTheCatalogItWasBuiltWith_NotTheStore(bool catalogKnowsTheTree)
        {
            // The loop-anchored tree is held on one side only: the engine takes the
            // loop-relative path when its own catalog holds it and retires the debris
            // when only the player's store does.
            RecordingTree loopChain = MakeDebrisChainTree(ReferenceFrame.Relative, parentLoopAnchorVesselId: 77u);
            if (!catalogKnowsTheTree)
                RecordingStore.AddCommittedTreeForTesting(loopChain);
            var catalog = new FakeEngineCatalog(catalogKnowsTheTree ? loopChain : null);
            var positioner = new SpawnPrimingPositioner();
            var engine = new GhostPlaybackEngine(
                positioner, new GlobalGhostPlaybackDiagnosticsSink(), null, catalog);
            var state = new GhostPlaybackState { vesselName = "Kerbal X Debris", ghost = null };

            Assert.True(InvokeTryPositionRelativeSectionAtPlaybackUT(
                engine, index: 3, traj: MakeParentAnchoredDebrisWithRelativeSection(),
                state: state, playbackUT: 105.0, suppressFx: true));

            Assert.True(catalog.TreeHoldingCalls > 0);
            Assert.Equal(!catalogKnowsTheTree, state.anchorRetiredThisFrame);
            Assert.Equal(catalogKnowsTheTree ? 1 : 0, positioner.InterpolateCalls);
        }

        [Fact]
        public void Constructor_NullCatalog_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new GhostPlaybackEngine(
                null, new GlobalGhostPlaybackDiagnosticsSink(), null, null));
        }

        /// <summary>A catalog that knows one tree (or none) and counts the tree lookups.</summary>
        private sealed class FakeEngineCatalog : IPlaybackCatalog
        {
            private readonly RecordingTree tree;
            internal int TreeHoldingCalls;
            internal CatalogTreeOrder LastOrder;

            internal FakeEngineCatalog(RecordingTree tree)
            {
                this.tree = tree;
            }

            public RecordingTree PendingTree => null;

            public bool TryFindFocusTree(string recordingId, string treeId, out RecordingTree found)
            {
                found = null;
                return false;
            }

            public bool TryFindTreeHolding(string id, CatalogTreeOrder order, out RecordingTree found)
            {
                TreeHoldingCalls++;
                LastOrder = order;
                found = tree != null && tree.Recordings.ContainsKey(id) ? tree : null;
                return found != null;
            }

            public bool TryFindRecording(string id, CatalogRecordingScope scope, out Recording rec)
            {
                rec = null;
                return false;
            }
        }

        [Fact]
        public void TryPositionRelativeSectionAtPlaybackUT_LoopAnchoredDebrisChainWithoutBodyFixed_UsesRelativePositioner()
        {
            var positioner = new SpawnPrimingPositioner();
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            RecordingStore.AddCommittedTreeForTesting(
                MakeDebrisChainTree(ReferenceFrame.Relative, parentLoopAnchorVesselId: 77u));
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X Debris",
                ghost = null,
            };

            bool handled = InvokeTryPositionRelativeSectionAtPlaybackUT(
                engine,
                index: 3,
                traj: traj,
                state: state,
                playbackUT: 105.0,
                suppressFx: true);

            Assert.True(handled);
            Assert.False(state.anchorRetiredThisFrame);
            Assert.Equal(1, positioner.InterpolateCalls);
            Assert.Equal(0, positioner.ShadowPositionCalls);
        }

        [Fact]
        public void TryHandleCoverageRetired_LoopAnchoredDebrisChainWithoutBodyFixed_DoesNotRetireBeforePositioning()
        {
            var engine = new GhostPlaybackEngine(new SpawnPrimingPositioner());
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            RecordingStore.AddCommittedTreeForTesting(
                MakeDebrisChainTree(ReferenceFrame.Relative, parentLoopAnchorVesselId: 77u));
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X Debris",
                ghost = null,
            };

            bool handled = InvokeTryHandleParentAnchoredDebrisCoverageRetired(
                engine,
                index: 3,
                traj: traj,
                state: state,
                playbackUT: 105.0,
                currentUT: 105.0,
                warpRate: 1f,
                callsite: "test-pre-spawn",
                emitExitWatch: false,
                out bool ghostActive);

            Assert.False(handled);
            Assert.False(ghostActive);
            Assert.False(state.anchorRetiredThisFrame);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[Anchor]")
                && l.Contains("recorded-relative-retired")
                && l.Contains("callsite=test-pre-spawn"));
        }

        [Fact]
        public void PositionLoopAtPlaybackUT_ParentAnchoredDebrisOutsideCoverage_RetiresBeforeLoopPositioner()
        {
            var positioner = new SpawnPrimingPositioner();
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X Debris",
                ghost = null,
            };

            InvokePositionLoopAtPlaybackUT(
                engine,
                index: 4,
                traj: traj,
                state: state,
                loopUT: 111.0,
                suppressFx: true,
                callsite: "test-loop");

            Assert.True(state.anchorRetiredThisFrame);
            Assert.Equal(0, positioner.PositionLoopCalls);
            Assert.Contains(logLines, l =>
                l.Contains("[Anchor]")
                && l.Contains("recorded-relative-retired")
                && l.Contains("reason=parent-anchored-debris-outside-relative-coverage")
                && l.Contains("coverageReason=no-covering-section")
                && l.Contains("recordingId=debris-rec")
                && l.Contains("callsite=test-loop"));
        }

        [Fact]
        public void PositionLoopAtPlaybackUT_ParentAnchoredDebrisInsideCoverage_BodyFixedVisualMissing_Retires()
        {
            var positioner = new SpawnPrimingPositioner();
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeParentAnchoredDebrisWithShadowFrames();
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X Debris",
                ghost = null,
            };

            InvokePositionLoopAtPlaybackUT(
                engine,
                index: 4,
                traj: traj,
                state: state,
                loopUT: 105.0,
                suppressFx: true,
                callsite: "test-loop");

            Assert.True(state.anchorRetiredThisFrame);
            Assert.Equal(0, positioner.PositionLoopCalls);
            Assert.Contains(logLines, l =>
                l.Contains("[Anchor]")
                && l.Contains("recorded-relative-retired")
                && l.Contains("coverageReason=body-fixed-primary-position-failed")
                && l.Contains("callsite=test-loop"));
        }

        [Fact]
        public void PositionLoopAtPlaybackUT_LoopAnchoredDebrisChainWithoutBodyFixed_UsesRecordedRelativePositioner()
        {
            var positioner = new SpawnPrimingPositioner();
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            RecordingStore.AddCommittedTreeForTesting(
                MakeDebrisChainTree(ReferenceFrame.Relative, parentLoopAnchorVesselId: 77u));
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X Debris",
                ghost = null,
            };

            InvokePositionLoopAtPlaybackUT(
                engine,
                index: 4,
                traj: traj,
                state: state,
                loopUT: 105.0,
                suppressFx: true,
                callsite: "test-loop");

            Assert.False(state.anchorRetiredThisFrame);
            Assert.Equal(0, positioner.PositionLoopCalls);
            Assert.Equal(1, positioner.InterpolateCalls);
            Assert.Equal(105.0, positioner.LastRelativeUT);
        }

        [Fact]
        public void PositionLoopAtPlaybackUT_LoopAnchoredDebrisChainChildRelativeGap_UsesBodyFixedPrimary()
        {
            var positioner = new SpawnPrimingPositioner
            {
                ShadowPositionShouldSucceed = true,
                PrimedShadowBracketBeforeUT = 100.0,
                PrimedShadowBracketAfterUT = 110.0,
            };
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeParentAnchoredDebrisWithShadowFrames();
            TrackSection section = traj.TrackSections[0];
            section.frames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 100.0 },
                new TrajectoryPoint { ut = 101.0 },
            };
            traj.TrackSections[0] = section;
            RecordingStore.AddCommittedTreeForTesting(
                MakeDebrisChainTree(ReferenceFrame.Relative, parentLoopAnchorVesselId: 77u));
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X Debris",
                ghost = MakeLoadedGhostForRoutingTest(),
            };

            bool usedBodyFixed = InvokePositionLoopAtPlaybackUT(
                engine,
                index: 4,
                traj: traj,
                state: state,
                loopUT: 105.0,
                suppressFx: true,
                callsite: "test-loop");

            Assert.True(usedBodyFixed);
            Assert.False(state.anchorRetiredThisFrame);
            Assert.Equal(0, positioner.PositionLoopCalls);
            Assert.Equal(0, positioner.InterpolateCalls);
            Assert.Equal(1, positioner.ShadowPositionCalls);
            Assert.Equal(105.0, positioner.LastShadowUT);
        }

        [Fact]
        public void PositionLoopAtPlaybackUT_LoopAnchoredDebrisChainChildRelativeGapWithoutBodyFixed_Retires()
        {
            var positioner = new SpawnPrimingPositioner();
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            TrackSection section = traj.TrackSections[0];
            section.frames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 100.0 },
                new TrajectoryPoint { ut = 101.0 },
            };
            traj.TrackSections[0] = section;
            RecordingStore.AddCommittedTreeForTesting(
                MakeDebrisChainTree(ReferenceFrame.Relative, parentLoopAnchorVesselId: 77u));
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X Debris",
                ghost = null,
            };

            bool usedBodyFixed = InvokePositionLoopAtPlaybackUT(
                engine,
                index: 4,
                traj: traj,
                state: state,
                loopUT: 105.0,
                suppressFx: true,
                callsite: "test-loop");

            Assert.False(usedBodyFixed);
            Assert.True(state.anchorRetiredThisFrame);
            Assert.Equal(0, positioner.PositionLoopCalls);
            Assert.Equal(0, positioner.InterpolateCalls);
            Assert.Equal(0, positioner.ShadowPositionCalls);
            Assert.Contains(logLines, l =>
                l.Contains("[Anchor]")
                && l.Contains("recorded-relative-retired")
                && l.Contains("coverageReason=loop-chain-relative-frames-unavailable")
                && l.Contains("callsite=test-loop"));
        }

        [Fact]
        public void PositionLoopAtPlaybackUT_TopLevelRelativeAnchorRetired_FallsBackToBodyFixed()
        {
            // The reported gap: a TOP-LEVEL vessel (not parent-anchored) whose active Relative
            // section is anchored to a sibling that ended early. PositionLoop retires the frame
            // (the recorded sibling anchor ran out), and the engine must fall back to the recording's
            // own bodyFixedFrames instead of leaving the ghost retired (which froze it at a garbage
            // position, hid the anchored EVA kerbal, and threw the watch camera ~798 km away).
            // WHAT MAKES IT FAIL: the old fallback condition (parentAnchored && loopAnchoredDebrisChain)
            // skipped this top-level vessel, so the ghost stayed retired through its window.
            var positioner = new SpawnPrimingPositioner
            {
                PositionLoopShouldRetire = true,
                ShadowPositionShouldSucceed = true,
                PrimedShadowBracketBeforeUT = 100.0,
                PrimedShadowBracketAfterUT = 110.0,
            };
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeTopLevelVesselWithRelativeSectionToSibling();
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X",
                ghost = MakeLoadedGhostForRoutingTest(),
            };

            bool usedBodyFixed = InvokePositionLoopAtPlaybackUT(
                engine,
                index: 10,
                traj: traj,
                state: state,
                loopUT: 105.0,
                suppressFx: true,
                callsite: "test-loop");

            Assert.True(usedBodyFixed);
            Assert.False(state.anchorRetiredThisFrame); // body-fixed positioning cleared the retire
            Assert.Equal(1, positioner.PositionLoopCalls); // took the else (non-parent-anchored) branch
            Assert.Equal(1, positioner.ShadowPositionCalls); // then fell back to body-fixed
            Assert.Equal(105.0, positioner.LastShadowUT);
        }

        [Fact]
        public void PositionLoopAtPlaybackUT_ParentAnchoredChildAbsoluteSection_UsesAbsoluteLoopNotBodyFixed()
        {
            // The reported "Kerbal X Probe was not watchable": a parent-anchored controlled-decoupled
            // child (ParentAnchorRecordingId set) whose ACTIVE section is ABSOLUTE must play through
            // the normal absolute loop path, NOT be forced into the body-fixed-primary route (which
            // only handles Relative sections). WHAT MAKES IT FAIL: without the activeSectionIsRelative
            // gate, the loop path calls TryPositionFromBodyFixedPrimary (fails for an Absolute section
            // with no body-fixed frames) and retires the ghost every frame, so it never renders.
            var positioner = new SpawnPrimingPositioner();
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeParentAnchoredChildWithAbsoluteSection();
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X Probe",
                ghost = MakeLoadedGhostForRoutingTest(),
            };

            bool usedBodyFixed = InvokePositionLoopAtPlaybackUT(
                engine,
                index: 8,
                traj: traj,
                state: state,
                loopUT: 105.0,
                suppressFx: true,
                callsite: "test-loop");

            Assert.False(usedBodyFixed);
            Assert.False(state.anchorRetiredThisFrame); // NOT retired - it rendered absolutely
            Assert.Equal(1, positioner.PositionLoopCalls); // took the normal absolute loop path
            Assert.Equal(0, positioner.ShadowPositionCalls); // body-fixed route skipped for Absolute
        }

        [Fact]
        public void PositionLoopAtPlaybackUT_TopLevelRelativeAnchorRetired_NoBodyFixed_StaysRetired()
        {
            // Negative: the same top-level vessel WITHOUT a body-fixed surface on its section stays
            // retired (no data to fall back to) - the fallback is self-gating, never inventing a pose.
            var positioner = new SpawnPrimingPositioner
            {
                PositionLoopShouldRetire = true,
                ShadowPositionShouldSucceed = true,
            };
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeTopLevelVesselWithRelativeSectionToSibling();
            TrackSection section = traj.TrackSections[0];
            section.bodyFixedFrames = null;
            traj.TrackSections[0] = section;
            var state = new GhostPlaybackState
            {
                vesselName = "Kerbal X",
                ghost = MakeLoadedGhostForRoutingTest(),
            };

            bool usedBodyFixed = InvokePositionLoopAtPlaybackUT(
                engine,
                index: 10,
                traj: traj,
                state: state,
                loopUT: 105.0,
                suppressFx: true,
                callsite: "test-loop");

            Assert.False(usedBodyFixed);
            Assert.True(state.anchorRetiredThisFrame);
            Assert.Equal(1, positioner.PositionLoopCalls);
            Assert.Equal(0, positioner.ShadowPositionCalls); // BodyFixedPrimaryCoversPlaybackUT short-circuits
        }

        [Fact]
        public void IsInterpolationResultValid_BodyNameNull_TreatsAsFailure()
        {
            // Regression guard for the fail-closed contract on the body-fixed
            // route. Reviewer P2: TryPositionFromBodyFixedPrimary used
            // to return true after InterpolateAndPosition even when the
            // helper had hit body-lookup-miss / empty-points failure paths,
            // which write InterpolationResult.Zero (bodyName=null) and call
            // ghost.SetActive(false). The engine then treated the route as
            // ShadowPositioned and the post-position pipeline could
            // re-activate the ghost at a stale transform. The new helper
            // detects this; the positioner falls back to Hidden when it
            // returns false.
            Assert.False(GhostPlaybackEngine.IsInterpolationResultValid(InterpolationResult.Zero));

            var nullName = new InterpolationResult { velocity = Vector3.zero, bodyName = null, altitude = 0 };
            Assert.False(GhostPlaybackEngine.IsInterpolationResultValid(nullName));

            var emptyName = new InterpolationResult { velocity = Vector3.zero, bodyName = "", altitude = 0 };
            Assert.False(GhostPlaybackEngine.IsInterpolationResultValid(emptyName));
        }

        [Fact]
        public void IsInterpolationResultValid_BodyNamePopulated_TreatsAsSuccess()
        {
            var success = new InterpolationResult(Vector3.zero, "Kerbin", 100.0);
            Assert.True(GhostPlaybackEngine.IsInterpolationResultValid(success));

            var minimal = new InterpolationResult { velocity = Vector3.zero, bodyName = "Mun", altitude = 0 };
            Assert.True(GhostPlaybackEngine.IsInterpolationResultValid(minimal));
        }

                                                [Fact]
        public void CoverageRetiredHelper_StateNull_DoesNotReserveSpawnOrLoadVisuals()
        {
            var positioner = new SpawnPrimingPositioner();
            var engine = new GhostPlaybackEngine(positioner);
            var traj = MakeParentAnchoredDebrisWithRelativeSection();

            bool handled = engine.TryHandleParentAnchoredDebrisCoverageRetiredForTesting(
                index: 3,
                traj: traj,
                state: null,
                playbackUT: 111.0,
                currentUT: 111.0,
                warpRate: 1f,
                emitExitWatch: false,
                out bool ghostActive);

            Assert.True(handled);
            Assert.False(ghostActive);
            Assert.Equal(0, engine.SpawnReserveAttemptCountForTesting);
            Assert.Equal(0, engine.VisualLoadAttemptCountForTesting);
            Assert.Equal(0, positioner.ZoneCalls);
            Assert.Equal(0, positioner.InterpolateCalls);
            Assert.Contains(logLines, l =>
                l.Contains("[Anchor]")
                && l.Contains("recorded-relative-retired")
                && l.Contains("recordingId=debris-rec")
                && l.Contains("callsite=test"));
        }

                [Fact]
        public void CoverageRetiredHelper_DirectWatch_EmitsExitWatch()
        {
            var engine = new GhostPlaybackEngine(positioner: null);
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            var cameraEvents = new List<CameraActionEvent>();
            engine.OnLoopCameraAction += evt => cameraEvents.Add(evt);

            bool handled = engine.TryHandleParentAnchoredDebrisCoverageRetiredForTesting(
                index: 3,
                traj: traj,
                state: null,
                playbackUT: 111.0,
                currentUT: 111.0,
                warpRate: 1f,
                emitExitWatch: true,
                out _);

            Assert.True(handled);
            var evt = Assert.Single(cameraEvents);
            Assert.Equal(CameraActionType.ExitWatch, evt.Action);
            Assert.Equal(3, evt.Index);
            Assert.Same(traj, evt.Trajectory);
        }

        [Fact]
        public void CoverageRetiredHelper_LineageProtectedSibling_DoesNotEmitExitWatch()
        {
            var engine = new GhostPlaybackEngine(positioner: null);
            var traj = MakeParentAnchoredDebrisWithRelativeSection();
            var cameraEvents = new List<CameraActionEvent>();
            engine.OnLoopCameraAction += evt => cameraEvents.Add(evt);
            var ctx = new FrameContext
            {
                protectedIndex = 7,
                protectedLoopCycleIndex = -1,
            };
            bool emitExitWatch = GhostPlaybackEngine.ShouldExitWatchForCoverageRetiredStateForTesting(
                index: 3,
                state: null,
                ctx: ctx);

            bool handled = engine.TryHandleParentAnchoredDebrisCoverageRetiredForTesting(
                index: 3,
                traj: traj,
                state: null,
                playbackUT: 111.0,
                currentUT: 111.0,
                warpRate: 1f,
                emitExitWatch: emitExitWatch,
                out _);

            Assert.True(handled);
            Assert.False(emitExitWatch);
            Assert.Empty(cameraEvents);
        }

        [Fact]
        public void CoverageRetiredCycle_WatchingDifferentOverlapCycle_DoesNotExitWatch()
        {
            var ctx = new FrameContext
            {
                protectedIndex = 3,
                protectedLoopCycleIndex = 1,
            };

            bool exitWatch = GhostPlaybackEngine.ShouldExitWatchForCoverageRetiredCycleForTesting(
                index: 3,
                loopCycleIndex: 2,
                ctx: ctx);

            Assert.False(exitWatch);
        }

        [Fact]
        public void CoverageRetiredCycle_WatchingSameOverlapCycle_ExitsWatch()
        {
            var ctx = new FrameContext
            {
                protectedIndex = 3,
                protectedLoopCycleIndex = 2,
            };

            bool exitWatch = GhostPlaybackEngine.ShouldExitWatchForCoverageRetiredCycleForTesting(
                index: 3,
                loopCycleIndex: 2,
                ctx: ctx);

            Assert.True(exitWatch);
        }

        [Fact]
        public void CoverageRetiredCycle_NonLoopWatch_ExitsWatch()
        {
            var ctx = new FrameContext
            {
                protectedIndex = 3,
                protectedLoopCycleIndex = -1,
            };

            bool exitWatch = GhostPlaybackEngine.ShouldExitWatchForCoverageRetiredCycleForTesting(
                index: 3,
                loopCycleIndex: 2,
                ctx: ctx);

            Assert.True(exitWatch);
        }

        [Fact]
        public void CoverageRetiredCycle_ExplosionHoldSentinel_DoesNotExitWatch()
        {
            var ctx = new FrameContext
            {
                protectedIndex = 3,
                protectedLoopCycleIndex = -2,
            };

            bool exitWatch = GhostPlaybackEngine.ShouldExitWatchForCoverageRetiredCycleForTesting(
                index: 3,
                loopCycleIndex: 2,
                ctx: ctx);

            Assert.False(exitWatch);
        }

                        [Fact]
        public void InterpolateAndPositionRelativeContract_UsesRelativeSectionPlaybackTarget()
        {
            MethodInfo method = typeof(IGhostPositioner).GetMethod(
                nameof(IGhostPositioner.InterpolateAndPositionRelative));

            Assert.NotNull(method);
            ParameterInfo[] parameters = method.GetParameters();
            Assert.Equal(typeof(RelativeSectionPlaybackTarget), parameters.Last().ParameterType);
            Assert.DoesNotContain(parameters, p => p.ParameterType == typeof(uint));
        }

        private static MockTrajectory MakeParentAnchoredDebrisWithRelativeSection()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.RecordingId = "debris-rec";
            traj.VesselName = "Kerbal X Debris";
            traj.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 110.0,
                anchorRecordingId = "parent-rec",
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0 },
                    new TrajectoryPoint { ut = 110.0 },
                },
            });
            return traj;
        }

        /// <summary>
        /// Variant with a populated `bodyFixedFrames` primary surface on the
        /// Relative section.
        /// </summary>
        private static MockTrajectory MakeParentAnchoredDebrisWithShadowFrames()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.RecordingId = "debris-rec";
            traj.VesselName = "Kerbal X Debris";
            traj.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 110.0,
                anchorRecordingId = "parent-rec",
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0 },
                    new TrajectoryPoint { ut = 110.0 },
                },
                bodyFixedFrames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100.0, latitude = 0.0, longitude = 0.0, altitude = 0.0,
                        rotation = Quaternion.identity,
                    },
                    new TrajectoryPoint
                    {
                        ut = 110.0, latitude = 0.001, longitude = 0.001, altitude = 1.0,
                        rotation = Quaternion.identity,
                    },
                },
            });
            return traj;
        }

        /// <summary>
        /// A TOP-LEVEL vessel (NOT parent-anchored: ParentAnchorRecordingId == null) whose active
        /// section is Relative against a sibling recording, with a populated bodyFixedFrames surface
        /// covering the window. Models the Kerbal X upper stage that recorded a stretch relative to a
        /// probe which decoupled and crashed: the recorded section anchor runs out, PositionLoop
        /// retires the frame, and the engine must fall back to the recording's own bodyFixedFrames.
        /// </summary>
        private static MockTrajectory MakeTopLevelVesselWithRelativeSectionToSibling()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.RecordingId = "upper-stage-rec";
            traj.VesselName = "Kerbal X";
            traj.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            traj.IsDebris = false;
            traj.ParentAnchorRecordingId = null; // top-level vessel, not parent-anchored
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 110.0,
                anchorRecordingId = "sibling-rec", // a sibling, not a tree parent
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0 },
                    new TrajectoryPoint { ut = 110.0 },
                },
                bodyFixedFrames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100.0, latitude = 0.0, longitude = 0.0, altitude = 0.0,
                        rotation = Quaternion.identity,
                    },
                    new TrajectoryPoint
                    {
                        ut = 110.0, latitude = 0.001, longitude = 0.001, altitude = 1.0,
                        rotation = Quaternion.identity,
                    },
                },
            });
            return traj;
        }

        /// <summary>
        /// A parent-anchored controlled-decoupled child (ParentAnchorRecordingId set) whose ACTIVE
        /// section is ABSOLUTE (the post-decouple tail it records after leaving its parent's bubble).
        /// Models the Kerbal X Probe: it decoupled, flew off on its own, and recorded a plain Absolute
        /// track with no body-fixed frames. The loop path must NOT force it through the
        /// body-fixed-primary route (which only handles Relative sections); it must play through the
        /// normal absolute loop path.
        /// </summary>
        private static MockTrajectory MakeParentAnchoredChildWithAbsoluteSection()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.RecordingId = "probe-rec";
            traj.VesselName = "Kerbal X Probe";
            traj.RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion;
            traj.IsDebris = false; // controlled-decoupled child
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0,
                endUT = 110.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0 },
                    new TrajectoryPoint { ut = 110.0 },
                },
            });
            traj.Points.Add(new TrajectoryPoint { ut = 100.0 });
            traj.Points.Add(new TrajectoryPoint { ut = 110.0 });
            return traj;
        }

        private static RecordingTree MakeDebrisChainTree(
            ReferenceFrame parentReferenceFrame,
            uint parentLoopAnchorVesselId)
        {
            var tree = new RecordingTree
            {
                Id = "loop-chain-tree",
                TreeName = "Loop Chain Tree",
                RootRecordingId = "parent-rec",
                ActiveRecordingId = "debris-rec"
            };
            tree.Recordings["debris-rec"] = new Recording
            {
                RecordingId = "debris-rec",
                VesselName = "Kerbal X Debris",
                IsDebris = true,
                ParentAnchorRecordingId = "parent-rec",
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
            };
            tree.Recordings["parent-rec"] = new Recording
            {
                RecordingId = "parent-rec",
                VesselName = "Kerbal X",
                LoopAnchorVesselId = parentLoopAnchorVesselId,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        referenceFrame = parentReferenceFrame,
                        startUT = 100.0,
                        endUT = 110.0,
                        anchorRecordingId = parentReferenceFrame == ReferenceFrame.Relative
                            ? "loop-root-rec"
                            : null,
                        frames = new List<TrajectoryPoint>
                        {
                            new TrajectoryPoint { ut = 100.0 },
                            new TrajectoryPoint { ut = 110.0 },
                        },
                    },
                },
            };
            return tree;
        }

        #endregion

        // ===================================================================
        // EffectiveLoopStartUT / EffectiveLoopEndUT — static helpers
        // ===================================================================

        #region EffectiveLoopStartUT

        [Fact]
        public void EffectiveLoopStartUT_NaN_ReturnsStartUT()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.LoopStartUT = double.NaN;
            Assert.Equal(100, GhostPlaybackEngine.EffectiveLoopStartUT(traj));
        }

        [Fact]
        public void EffectiveLoopStartUT_ValidValue_ReturnsLoopStartUT()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.LoopStartUT = 130;
            Assert.Equal(130, GhostPlaybackEngine.EffectiveLoopStartUT(traj));
        }

        [Fact]
        public void EffectiveLoopStartUT_BelowStartUT_ReturnsStartUT()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.LoopStartUT = 50;
            Assert.Equal(100, GhostPlaybackEngine.EffectiveLoopStartUT(traj));
        }

        [Fact]
        public void EffectiveLoopStartUT_AtEndUT_ReturnsStartUT()
        {
            // LoopStartUT must be < EndUT
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.LoopStartUT = 200;
            Assert.Equal(100, GhostPlaybackEngine.EffectiveLoopStartUT(traj));
        }

        [Fact]
        public void EffectiveLoopStartUT_InvertedRange_FallsBackToFullRange()
        {
            // start=180, end=130 → start >= end → fall back
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.LoopStartUT = 180;
            traj.LoopEndUT = 130;
            Assert.Equal(100, GhostPlaybackEngine.EffectiveLoopStartUT(traj));
        }

        #endregion

        #region EffectiveLoopEndUT

        [Fact]
        public void EffectiveLoopEndUT_NaN_ReturnsEndUT()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.LoopEndUT = double.NaN;
            Assert.Equal(200, GhostPlaybackEngine.EffectiveLoopEndUT(traj));
        }

        [Fact]
        public void EffectiveLoopEndUT_ValidValue_ReturnsLoopEndUT()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.LoopEndUT = 170;
            Assert.Equal(170, GhostPlaybackEngine.EffectiveLoopEndUT(traj));
        }

        [Fact]
        public void EffectiveLoopEndUT_AboveEndUT_ReturnsEndUT()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.LoopEndUT = 250;
            Assert.Equal(200, GhostPlaybackEngine.EffectiveLoopEndUT(traj));
        }

        [Fact]
        public void EffectiveLoopEndUT_AtStartUT_ReturnsEndUT()
        {
            // LoopEndUT must be > StartUT
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.LoopEndUT = 100;
            Assert.Equal(200, GhostPlaybackEngine.EffectiveLoopEndUT(traj));
        }

        [Fact]
        public void EffectiveLoopEndUT_InvertedRange_FallsBackToFullRange()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.LoopStartUT = 180;
            traj.LoopEndUT = 130;
            Assert.Equal(200, GhostPlaybackEngine.EffectiveLoopEndUT(traj));
        }

        #endregion

        #region EffectiveLoopDuration — #409

        [Fact]
        public void EffectiveLoopDuration_NoSubrange_EqualsFullRange()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            // LoopStartUT/LoopEndUT default to NaN → effective range = full range.
            Assert.Equal(100.0, GhostPlaybackEngine.EffectiveLoopDuration(traj));
        }

        [Fact]
        public void EffectiveLoopDuration_WithSubrange_EqualsSubrange()
        {
            // #409: a recording with a loop subrange [125, 175] inside [100, 200] must
            // report duration=50, not 100. Previously WatchModeController had two sites
            // computing "duration" two different ways — this test is the shared source of
            // truth that both sites now use.
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.LoopStartUT = 125;
            traj.LoopEndUT = 175;
            Assert.Equal(50.0, GhostPlaybackEngine.EffectiveLoopDuration(traj));
        }

        [Fact]
        public void ResolveLoopPlaybackEndpointUT_WithSubrange_UsesEffectiveLoopEnd()
        {
            var traj = new MockTrajectory().WithTimeRange(0, 300);
            traj.LoopStartUT = 100;
            traj.LoopEndUT = 200;

            Assert.Equal(200.0, GhostPlaybackEngine.ResolveLoopPlaybackEndpointUT(traj));
        }

        [Fact]
        public void EffectiveLoopDuration_SubrangeAndFullRange_OverlapDecisionDiffers()
        {
            // #409 regression guard: for a recording with a 50s loop subrange and a 80s
            // period, raw-range dispatch (100s) would say OVERLAP (80 < 100) while
            // subrange dispatch (50s) says SINGLE (80 >= 50). Before the fix, the two
            // watch-mode sites could disagree on which path to take.
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.LoopStartUT = 125;
            traj.LoopEndUT = 175;
            double effectiveDuration = GhostPlaybackEngine.EffectiveLoopDuration(traj);
            double rawDuration = traj.EndUT - traj.StartUT;

            const double period = 80.0;
            Assert.True(GhostPlaybackLogic.IsOverlapLoop(period, rawDuration));
            Assert.False(GhostPlaybackLogic.IsOverlapLoop(period, effectiveDuration));
        }

        [Fact]
        public void EffectiveLoopDuration_SubrangeAndHybridRange_OverlapDecisionDiffers()
        {
            // #411 regression guard: UpdateLoopingPlayback used `traj.EndUT - effStart`,
            // which turns a [100, 200] loop subrange inside [0, 300] into a fake 200s
            // duration. A 150s period should therefore be SINGLE under the effective
            // subrange, not OVERLAP under the hybrid parent range.
            var traj = new MockTrajectory().WithTimeRange(0, 300);
            traj.LoopStartUT = 100;
            traj.LoopEndUT = 200;

            double effectiveDuration = GhostPlaybackEngine.EffectiveLoopDuration(traj);
            double hybridDuration = traj.EndUT - GhostPlaybackEngine.EffectiveLoopStartUT(traj);

            const double period = 150.0;
            Assert.True(GhostPlaybackLogic.IsOverlapLoop(period, hybridDuration));
            Assert.False(GhostPlaybackLogic.IsOverlapLoop(period, effectiveDuration));
        }

        [Fact]
        public void EffectiveLoopDuration_SubrangeChangesOverlapCycleBoundsComparedToHybridRange()
        {
            // #411 regression guard: overlap cycle selection must stop at EffectiveLoopEndUT,
            // not raw EndUT, otherwise an expired older cycle lingers one extra period.
            var traj = new MockTrajectory().WithTimeRange(0, 300).WithLoop(80);
            traj.LoopStartUT = 100;
            traj.LoopEndUT = 200;

            long effectiveFirstCycle;
            long effectiveLastCycle;
            long hybridFirstCycle;
            long hybridLastCycle;

            double loopStartUT = GhostPlaybackEngine.EffectiveLoopStartUT(traj);
            GhostPlaybackLogic.GetActiveCycles(260, loopStartUT, GhostPlaybackEngine.EffectiveLoopEndUT(traj),
                traj.LoopIntervalSeconds, 10, out effectiveFirstCycle, out effectiveLastCycle);
            GhostPlaybackLogic.GetActiveCycles(260, loopStartUT, traj.EndUT,
                traj.LoopIntervalSeconds, 10, out hybridFirstCycle, out hybridLastCycle);

            Assert.Equal(1, effectiveFirstCycle);
            Assert.Equal(2, effectiveLastCycle);
            Assert.Equal(0, hybridFirstCycle);
            Assert.Equal(2, hybridLastCycle);
        }

        #endregion

        #region ShouldLoopPlayback with loop range

        [Fact]
        public void ShouldLoopPlayback_LoopRangeTooShort_ReturnsFalse()
        {
            // Full range is 100s but loop range is only 0.5s
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop();
            traj.LoopStartUT = 150;
            traj.LoopEndUT = 150.5;
            Assert.False(GhostPlaybackEngine.ShouldLoopPlayback(traj));
        }

        [Fact]
        public void ShouldLoopPlayback_ValidLoopRange_ReturnsTrue()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop();
            traj.LoopStartUT = 120;
            traj.LoopEndUT = 180;
            Assert.True(GhostPlaybackEngine.ShouldLoopPlayback(traj));
        }

        #endregion

        // ===================================================================
        // TryComputeLoopPlaybackUT — instance, pure math
        // ===================================================================

        #region TryComputeLoopPlaybackUT

        [Fact]
        public void TryComputeLoopPlaybackUT_NullTrajectory_ReturnsFalse()
        {
            var engine = new GhostPlaybackEngine(null);
            double loopUT;
            long cycleIndex;
            bool inPause;
            Assert.False(engine.TryComputeLoopPlaybackUT(null, 150, 10,
                out loopUT, out cycleIndex, out inPause));
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_BeforeStartUT_ReturnsFalse()
        {
            var engine = new GhostPlaybackEngine(null);
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop();
            double loopUT;
            long cycleIndex;
            bool inPause;
            Assert.False(engine.TryComputeLoopPlaybackUT(traj, 50, 10,
                out loopUT, out cycleIndex, out inPause));
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_TooShortDuration_ReturnsFalse()
        {
            var engine = new GhostPlaybackEngine(null);
            // 0.5s duration — at or below MinLoopDurationSeconds
            var traj = new MockTrajectory().WithTimeRange(100, 100.5).WithLoop();
            double loopUT;
            long cycleIndex;
            bool inPause;
            Assert.False(engine.TryComputeLoopPlaybackUT(traj, 101, 10,
                out loopUT, out cycleIndex, out inPause));
        }

        // #381: duration=100, period=110 → cycleDuration=110, pause tail 10s.
        // This is the classic "period > duration" shape used in single-ghost loop tests.

        [Fact]
        public void TryComputeLoopPlaybackUT_PeriodLongerThanDuration_HasPauseWindow()
        {
            var engine = new GhostPlaybackEngine(null);
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(110);

            double loopUT;
            long cycleIndex;
            bool inPause;
            // currentUT = 205 => elapsed = 105, cycle 0, cycleTime = 105 > duration(100) → pause.
            Assert.True(engine.TryComputeLoopPlaybackUT(traj, 205, 110,
                out loopUT, out cycleIndex, out inPause));
            Assert.Equal(0, cycleIndex);
            Assert.True(inPause);
            Assert.Equal(200, loopUT, 6);
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_JustPastBoundaryWithinEpsilon_StaysInPlayback()
        {
            var engine = new GhostPlaybackEngine(null);
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(110);

            double loopUT;
            long cycleIndex;
            bool inPause;
            Assert.True(engine.TryComputeLoopPlaybackUT(traj, 200.0000005, 110,
                out loopUT, out cycleIndex, out inPause));
            Assert.Equal(0, cycleIndex);
            Assert.False(inPause);
            Assert.Equal(200, loopUT, 6);
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_PeriodEqualsDuration_NoPauseWindow()
        {
            var engine = new GhostPlaybackEngine(null);
            // Duration=100, period=100, cycleDuration=100, back-to-back cycles.
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(100);

            double loopUT;
            long cycleIndex;
            bool inPause;
            // currentUT = 250, elapsed = 150, cycle = 1, cycleTime = 50.
            // period > duration is false → never in pause window.
            Assert.True(engine.TryComputeLoopPlaybackUT(traj, 250, 100,
                out loopUT, out cycleIndex, out inPause));
            Assert.Equal(1, cycleIndex);
            Assert.False(inPause);
            Assert.Equal(150, loopUT, 6);
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_PeriodShorterThanDuration_OverlapCycles()
        {
            var engine = new GhostPlaybackEngine(null);
            // Duration=100, period=30 → cycleDuration=30 (overlap via single-ghost math).
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(30);

            double loopUT;
            long cycleIndex;
            bool inPause;
            // currentUT = 160, elapsed = 60 → cycle=2, cycleTime=0. No pause.
            Assert.True(engine.TryComputeLoopPlaybackUT(traj, 160, 30,
                out loopUT, out cycleIndex, out inPause));
            Assert.Equal(2, cycleIndex);
            Assert.False(inPause);
            Assert.Equal(100, loopUT, 6);
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_NegativeInterval_DefensivelyClamped_NoThrow()
        {
            var engine = new GhostPlaybackEngine(null);
            // #443: negative interval clamps to MinCycleDuration=5 via ResolveLoopInterval.
            // Engine must not throw.
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(-30);

            double loopUT;
            long cycleIndex;
            bool inPause;
            // The caller passes autoLoopIntervalSeconds=10 but traj.LoopTimeUnit=Sec so the
            // recording's own (negative) value is used, then clamped to MinCycleDuration=5.
            // At currentUT=205, resolved interval=5, cycleDuration=5, elapsed=105,
            // cycle=floor(105/5)=21, phase=0.
            Assert.True(engine.TryComputeLoopPlaybackUT(traj, 205, 10,
                out loopUT, out cycleIndex, out inPause));
            Assert.False(inPause);
            Assert.Equal(100, loopUT, 6);
            Assert.Equal(21, cycleIndex);
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_FirstCycle_MidTrajectory()
        {
            var engine = new GhostPlaybackEngine(null);
            // #381: period=110 > duration=100 (single-ghost loop with 10s pause tail).
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(110);

            double loopUT;
            long cycleIndex;
            bool inPause;
            // currentUT = 150 => elapsed = 50, cycle 0, cycleTime = 50.
            Assert.True(engine.TryComputeLoopPlaybackUT(traj, 150, 110,
                out loopUT, out cycleIndex, out inPause));
            Assert.Equal(0, cycleIndex);
            Assert.False(inPause);
            Assert.Equal(150, loopUT, 6);
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_SecondCycle_Start()
        {
            var engine = new GhostPlaybackEngine(null);
            // #381: period=110, cycleDuration=110.
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(110);

            double loopUT;
            long cycleIndex;
            bool inPause;
            // currentUT = 210 => elapsed = 110 => cycle 1, cycleTime = 0.
            Assert.True(engine.TryComputeLoopPlaybackUT(traj, 210, 110,
                out loopUT, out cycleIndex, out inPause));
            Assert.Equal(1, cycleIndex);
            Assert.False(inPause);
            Assert.Equal(100, loopUT, 6); // starts at StartUT
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_PhaseOffset_ShiftsElapsed()
        {
            var engine = new GhostPlaybackEngine(null);
            // #381: period=110, cycleDuration=110.
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(110);

            // Add a phase offset of 55s for recording index 0
            engine.loopPhaseOffsets[0] = 55;

            double loopUT;
            long cycleIndex;
            bool inPause;
            // currentUT = 150, elapsed = 50 + offset 55 = 105. cycle 0, cycleTime = 105 > 100 → pause.
            Assert.True(engine.TryComputeLoopPlaybackUT(traj, 150, 110,
                out loopUT, out cycleIndex, out inPause, 0));
            Assert.Equal(0, cycleIndex);
            Assert.True(inPause);

            // Verify phase offset was logged
            Assert.Contains(logLines, l => l.Contains("[Engine]") && l.Contains("phase offset"));
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_NoPhaseOffset_NoLogOutput()
        {
            var engine = new GhostPlaybackEngine(null);
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(110);

            logLines.Clear(); // clear engine creation log

            double loopUT;
            long cycleIndex;
            bool inPause;
            engine.TryComputeLoopPlaybackUT(traj, 150, 110,
                out loopUT, out cycleIndex, out inPause, 0);

            // No phase offset => no phase offset log line (only verbose rate-limited may appear)
            Assert.DoesNotContain(logLines, l => l.Contains("phase offset"));
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_NegativePhaseOffset_DefersScheduleAndYieldsNoCycle()
        {
            var engine = new GhostPlaybackEngine(null);
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(110);

            // A negative phase offset is SUBTRACTED from the schedule start, so it
            // pushes the schedule into the future (100 - (-1000) = 1100). At UT 150
            // the schedule has not opened: no playback, no cycle. (The old body only
            // asserted cycleIndex >= 0, which the `cycleIndex = 0` initialisation
            // satisfies on the early-out, so no production change could red it.)
            engine.loopPhaseOffsets[0] = -1000;

            double loopUT;
            long cycleIndex;
            bool inPause;
            bool ok = engine.TryComputeLoopPlaybackUT(traj, 150, 110,
                out loopUT, out cycleIndex, out inPause, 0);

            Assert.False(ok);
            Assert.Equal(0, cycleIndex);
            Assert.False(inPause);
            Assert.Equal(0.0, loopUT);
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_RecIdxMinus1_SkipsPhaseOffset()
        {
            var engine = new GhostPlaybackEngine(null);
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(110);

            // Even if phase offset exists for index 0, passing recIdx=-1 skips it
            engine.loopPhaseOffsets[0] = 1000;

            logLines.Clear();

            double loopUT;
            long cycleIndex;
            bool inPause;
            // Default recIdx = -1
            Assert.True(engine.TryComputeLoopPlaybackUT(traj, 150, 110,
                out loopUT, out cycleIndex, out inPause));
            Assert.Equal(0, cycleIndex);
            Assert.False(inPause);
            // No phase offset log
            Assert.DoesNotContain(logLines, l => l.Contains("phase offset"));
        }

        #endregion

        #region TryComputeLoopPlaybackUT with loop range

        [Fact]
        public void TryComputeLoopPlaybackUT_WithLoopRange_StaysWithinRange()
        {
            var engine = new GhostPlaybackEngine(null);
            // Full range 100-200, loop range 130-170 (40s duration). #381: period=50 > duration.
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(50);
            traj.LoopStartUT = 130;
            traj.LoopEndUT = 170;

            double loopUT;
            long cycleIndex;
            bool inPause;
            // currentUT = 150 => elapsed from loopStart(130) = 20 => cycle 0, loopUT = 150
            Assert.True(engine.TryComputeLoopPlaybackUT(traj, 150, 50,
                out loopUT, out cycleIndex, out inPause));
            Assert.Equal(0, cycleIndex);
            Assert.False(inPause);
            Assert.Equal(150, loopUT, 6);
            Assert.True(loopUT >= 130 && loopUT <= 170);
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_WithLoopRange_SecondCycle()
        {
            var engine = new GhostPlaybackEngine(null);
            // Loop range 130-170 (40s), #381 period=50 → cycleDuration=50.
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(50);
            traj.LoopStartUT = 130;
            traj.LoopEndUT = 170;

            double loopUT;
            long cycleIndex;
            bool inPause;
            // currentUT = 180 => elapsed from 130 = 50 => cycle 1, cycleTime = 0.
            Assert.True(engine.TryComputeLoopPlaybackUT(traj, 180, 50,
                out loopUT, out cycleIndex, out inPause));
            Assert.Equal(1, cycleIndex);
            Assert.False(inPause);
            Assert.Equal(130, loopUT, 6); // Back to loopStart
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_WithLoopRange_PauseWindow()
        {
            var engine = new GhostPlaybackEngine(null);
            // Loop range 130-170 (40s duration), #381 period=50 > duration, pause tail 10s.
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(50);
            traj.LoopStartUT = 130;
            traj.LoopEndUT = 170;

            double loopUT;
            long cycleIndex;
            bool inPause;
            // currentUT = 175 => elapsed from 130 = 45 => cycle 0, cycleTime = 45.
            // cycleTime (45) > duration (40) AND period (50) > duration → pause window.
            Assert.True(engine.TryComputeLoopPlaybackUT(traj, 175, 50,
                out loopUT, out cycleIndex, out inPause));
            Assert.Equal(0, cycleIndex);
            Assert.True(inPause);
            Assert.Equal(170, loopUT, 6); // Pause at loopEnd, NOT traj.EndUT (200)
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_WithLoopRange_BeforeLoopStart_ReturnsFalse()
        {
            var engine = new GhostPlaybackEngine(null);
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(50);
            traj.LoopStartUT = 130;
            traj.LoopEndUT = 170;

            double loopUT;
            long cycleIndex;
            bool inPause;
            // currentUT = 120 is before loopStart (130)
            Assert.False(engine.TryComputeLoopPlaybackUT(traj, 120, 50,
                out loopUT, out cycleIndex, out inPause));
        }

        [Fact]
        public void TryComputeLoopPlaybackUT_AutoQueueUsesCachedLaunchSchedule()
        {
            var engine = new GhostPlaybackEngine(null);
            var first = MakeAutoTrajectory("first", 100.0, 150.0);
            var second = MakeAutoTrajectory("second", 110.0, 160.0);
            var third = MakeAutoTrajectory("third", 120.0, 170.0);
            var trajectories = new List<IPlaybackTrajectory> { first, second, third };
            var rebuildScheduleCache = typeof(GhostPlaybackEngine).GetMethod(
                "RebuildAutoLoopLaunchScheduleCache",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(rebuildScheduleCache);
            rebuildScheduleCache.Invoke(engine, new object[] { trajectories, 30.0 });

            bool result = engine.TryComputeLoopPlaybackUT(
                second, 145.0, 30.0,
                out double loopUT,
                out long cycleIndex,
                out bool inPause,
                recIdx: 1);

            Assert.True(result);
            Assert.Equal(125.0, loopUT, 6);
            Assert.Equal(0, cycleIndex);
            Assert.False(inPause);
        }

        #endregion

        // ===================================================================
        // GetLoopIntervalSeconds — delegates to GhostPlaybackLogic
        // ===================================================================

        #region GetLoopIntervalSeconds

        [Fact]
        public void GetLoopIntervalSeconds_AutoMode_ReturnsGlobalValue()
        {
            var engine = new GhostPlaybackEngine(null);
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(999, LoopTimeUnit.Auto);
            double result = engine.GetLoopIntervalSeconds(traj, 42.0);
            Assert.Equal(42.0, result);
        }

        [Fact]
        public void GetLoopIntervalSeconds_ManualMode_ReturnsRecordingValue()
        {
            var engine = new GhostPlaybackEngine(null);
            var traj = new MockTrajectory().WithTimeRange(100, 200).WithLoop(25.0);
            double result = engine.GetLoopIntervalSeconds(traj, 42.0);
            Assert.Equal(25.0, result);
        }

        [Fact]
        public void GetLoopIntervalSeconds_AutoQueueUsesCachedCadence()
        {
            var engine = new GhostPlaybackEngine(null);
            var first = MakeAutoTrajectory("first", 100.0, 150.0);
            var second = MakeAutoTrajectory("second", 110.0, 160.0);
            var third = MakeAutoTrajectory("third", 120.0, 170.0);
            var trajectories = new List<IPlaybackTrajectory> { first, second, third };
            var rebuildScheduleCache = typeof(GhostPlaybackEngine).GetMethod(
                "RebuildAutoLoopLaunchScheduleCache",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(rebuildScheduleCache);
            rebuildScheduleCache.Invoke(engine, new object[] { trajectories, 30.0 });

            double result = engine.GetLoopIntervalSeconds(second, 30.0, recIdx: 1);

            Assert.Equal(90.0, result, 6);
        }

        [Fact]
        public void GetLoopIntervalSeconds_NullTrajectory_ReturnsDefault()
        {
            var engine = new GhostPlaybackEngine(null);
            double result = engine.GetLoopIntervalSeconds(null, 42.0);
            Assert.Equal(LoopTiming.DefaultLoopIntervalSeconds, result);
        }

        #endregion

        // ===================================================================
        // ReindexAfterDelete — verifies dictionary/set key shifting
        // ===================================================================

        #region ReindexAfterDelete

        [Fact]
        public void ReindexAfterDelete_ShiftsGhostStatesDown()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.ghostStates[0] = new GhostPlaybackState();
            engine.ghostStates[2] = new GhostPlaybackState();
            engine.ghostStates[3] = new GhostPlaybackState();

            engine.ReindexAfterDelete(1);

            Assert.True(engine.ghostStates.ContainsKey(0));
            Assert.True(engine.ghostStates.ContainsKey(1));  // was 2, shifted
            Assert.True(engine.ghostStates.ContainsKey(2));  // was 3, shifted
            Assert.False(engine.ghostStates.ContainsKey(3)); // gone
        }

        [Fact]
        public void ReindexAfterDelete_ShiftsOverlapGhostsDown()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.overlapGhosts[1] = new List<GhostPlaybackState>();
            engine.overlapGhosts[3] = new List<GhostPlaybackState>();

            engine.ReindexAfterDelete(0);

            Assert.True(engine.overlapGhosts.ContainsKey(0));  // was 1
            Assert.True(engine.overlapGhosts.ContainsKey(2));  // was 3
            Assert.False(engine.overlapGhosts.ContainsKey(1)); // shifted
            Assert.False(engine.overlapGhosts.ContainsKey(3)); // shifted
        }

        [Fact]
        public void ReindexAfterDelete_ShiftsLoopPhaseOffsetsDown()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.loopPhaseOffsets[0] = 10.0;
            engine.loopPhaseOffsets[2] = 20.0;
            engine.loopPhaseOffsets[4] = 40.0;

            engine.ReindexAfterDelete(1);

            Assert.True(engine.loopPhaseOffsets.ContainsKey(0));
            Assert.Equal(10.0, engine.loopPhaseOffsets[0]);
            Assert.True(engine.loopPhaseOffsets.ContainsKey(1));  // was 2
            Assert.Equal(20.0, engine.loopPhaseOffsets[1]);
            Assert.True(engine.loopPhaseOffsets.ContainsKey(3));  // was 4
            Assert.Equal(40.0, engine.loopPhaseOffsets[3]);
        }

        [Fact]
        public void ReindexAfterDelete_ShiftsSetsDown()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.loggedGhostEnter.Add(0);
            engine.loggedGhostEnter.Add(2);
            engine.loggedGhostEnter.Add(3);

            engine.ReindexAfterDelete(1);

            Assert.Contains(0, engine.loggedGhostEnter);
            Assert.Contains(1, engine.loggedGhostEnter);  // was 2
            Assert.Contains(2, engine.loggedGhostEnter);  // was 3
            Assert.DoesNotContain(3, engine.loggedGhostEnter);
        }

        [Fact]
        public void ReindexAfterDelete_DropsRemovedIndexFromSets()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.loggedGhostEnter.Add(1);
            engine.loggedGhostEnter.Add(2);
            engine.loggedReshow.Add(1);

            engine.ReindexAfterDelete(1);

            // Index 1 was the removed index — should be dropped
            // Index 2 shifts to 1
            Assert.Contains(1, engine.loggedGhostEnter);  // was 2
            Assert.Single(engine.loggedGhostEnter);
            Assert.Empty(engine.loggedReshow); // only had 1, which was removed
        }

        [Fact]
        public void ReindexAfterDelete_AllSetsShifted()
        {
            var engine = new GhostPlaybackEngine(null);
            // Populate all sets that get reindexed
            engine.loggedGhostEnter.Add(5);
            engine.loggedReshow.Add(5);

            engine.ReindexAfterDelete(2);

            Assert.Contains(4, engine.loggedGhostEnter);
            Assert.Contains(4, engine.loggedReshow);
            Assert.DoesNotContain(5, engine.loggedGhostEnter);
            Assert.DoesNotContain(5, engine.loggedReshow);
        }

        [Fact]
        public void ReindexAfterDelete_LowerKeysUnaffected()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.ghostStates[0] = new GhostPlaybackState();
            engine.ghostStates[1] = new GhostPlaybackState();
            engine.loggedGhostEnter.Add(0);
            engine.loggedGhostEnter.Add(1);

            engine.ReindexAfterDelete(5); // remove an index above all existing

            // Nothing should change
            Assert.True(engine.ghostStates.ContainsKey(0));
            Assert.True(engine.ghostStates.ContainsKey(1));
            Assert.Contains(0, engine.loggedGhostEnter);
            Assert.Contains(1, engine.loggedGhostEnter);
        }

        [Fact]
        public void ReindexAfterDelete_EmptyCollections_NoError()
        {
            var engine = new GhostPlaybackEngine(null);
            // All collections are empty — should not throw
            engine.ReindexAfterDelete(0);
            Assert.Empty(engine.ghostStates);
            Assert.Empty(engine.overlapGhosts);
            Assert.Empty(engine.loggedGhostEnter);
        }

        [Fact]
        public void ReindexAfterDelete_PreservesGhostStateIdentity()
        {
            var engine = new GhostPlaybackEngine(null);
            var state2 = new GhostPlaybackState { loopCycleIndex = 42 };
            var state3 = new GhostPlaybackState { loopCycleIndex = 99 };
            engine.ghostStates[2] = state2;
            engine.ghostStates[3] = state3;

            engine.ReindexAfterDelete(1);

            // Same object references, just moved
            Assert.Same(state2, engine.ghostStates[1]);
            Assert.Same(state3, engine.ghostStates[2]);
        }

        #endregion

        // ===================================================================
        // CaptureGhostObservability — pure aggregation over engine state
        // ===================================================================

        #region CaptureGhostObservability

        // What this cell actually proves is the VISUALS GATE, not counting:
        // CountPrimaryGhostForObservability / CountOverlapGhostForObservability early-return
        // on HasLoadedGhostVisuals, which requires state.ghost (a Unity GameObject) and can
        // never be satisfied in headless xUnit, so every populated state below is gated out
        // and every field is 0. The name used to promise counts; the counting arithmetic is
        // exercised directly by CountFxForObservability_SumsModulesAndParticleSystems below,
        // and the positive end-to-end case belongs to the in-game GhostPlayback category.
        [Fact]
        public void CaptureGhostObservability_StatesWithoutLoadedVisuals_CountNothing()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.ghostStates[0] = new GhostPlaybackState
            {
                currentZone = RenderingZone.Physics,
                fidelityReduced = true,
                engineInfos = new Dictionary<ulong, EngineGhostInfo>
                {
                    [1] = BuildEngineGhostInfo(2),
                    [2] = BuildEngineGhostInfo(1)
                },
                rcsInfos = new Dictionary<ulong, RcsGhostInfo>
                {
                    [3] = BuildRcsGhostInfo(3)
                }
            };
            engine.ghostStates[1] = new GhostPlaybackState
            {
                currentZone = RenderingZone.Visual,
                simplified = true,
                rcsInfos = new Dictionary<ulong, RcsGhostInfo>
                {
                    [4] = BuildRcsGhostInfo(0),
                    [5] = BuildRcsGhostInfo(1)
                }
            };
            engine.overlapGhosts[0] = new List<GhostPlaybackState>
            {
                new GhostPlaybackState
                {
                    engineInfos = new Dictionary<ulong, EngineGhostInfo>
                    {
                        [6] = BuildEngineGhostInfo(4)
                    }
                }
            };

            GhostObservability result = engine.CaptureGhostObservability();

            Assert.Equal(0, result.activePrimaryGhostCount);
            Assert.Equal(0, result.activeOverlapGhostCount);
            Assert.Equal(0, result.zone1GhostCount);
            Assert.Equal(0, result.zone2GhostCount);
            Assert.Equal(0, result.softCapReducedCount);
            Assert.Equal(0, result.softCapSimplifiedCount);
            Assert.Equal(0, result.ghostsWithEngineFx);
            Assert.Equal(0, result.engineModuleCount);
            Assert.Equal(0, result.engineParticleSystemCount);
            Assert.Equal(0, result.ghostsWithRcsFx);
            Assert.Equal(0, result.rcsModuleCount);
            Assert.Equal(0, result.rcsParticleSystemCount);
        }

        [Fact]
        public void CaptureGhostObservability_IgnoresNullStatesAndEmptyFxMaps()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.ghostStates[0] = null;
            engine.ghostStates[1] = new GhostPlaybackState
            {
                currentZone = RenderingZone.Beyond,
                engineInfos = new Dictionary<ulong, EngineGhostInfo>(),
                rcsInfos = null
            };
            engine.overlapGhosts[2] = new List<GhostPlaybackState> { null };

            GhostObservability result = engine.CaptureGhostObservability();

            Assert.Equal(0, result.activePrimaryGhostCount);
            Assert.Equal(0, result.activeOverlapGhostCount);
            Assert.Equal(0, result.zone1GhostCount);
            Assert.Equal(0, result.zone2GhostCount);
            Assert.Equal(0, result.ghostsWithEngineFx);
            Assert.Equal(0, result.engineModuleCount);
            Assert.Equal(0, result.engineParticleSystemCount);
            Assert.Equal(0, result.ghostsWithRcsFx);
            Assert.Equal(0, result.rcsModuleCount);
            Assert.Equal(0, result.rcsParticleSystemCount);
        }

        // The counting arithmetic the two cells above cannot reach (their states are gated
        // out by HasLoadedGhostVisuals). CountFxForObservability is the shared body both
        // per-ghost counters call once the gate passes, so driving it directly pins the
        // per-ghost flags, the module tallies and the particle-system sums, including the
        // "a module with zero particle systems still counts as a module" case.
        [Fact]
        public void CountFxForObservability_SumsModulesAndParticleSystems()
        {
            var state = new GhostPlaybackState
            {
                engineInfos = new Dictionary<ulong, EngineGhostInfo>
                {
                    [1] = BuildEngineGhostInfo(2),
                    [2] = BuildEngineGhostInfo(1),
                },
                rcsInfos = new Dictionary<ulong, RcsGhostInfo>
                {
                    [3] = BuildRcsGhostInfo(3),
                    [4] = BuildRcsGhostInfo(0),
                },
            };

            GhostObservability result = default(GhostObservability);
            GhostPlaybackEngine.CountFxForObservability(state, ref result);

            Assert.Equal(1, result.ghostsWithEngineFx);
            Assert.Equal(2, result.engineModuleCount);
            Assert.Equal(3, result.engineParticleSystemCount);
            Assert.Equal(1, result.ghostsWithRcsFx);
            Assert.Equal(2, result.rcsModuleCount);
            Assert.Equal(3, result.rcsParticleSystemCount);

            // A SECOND ghost accumulates into the same result (the per-ghost flags count
            // ghosts, the module/particle tallies accumulate across them).
            var second = new GhostPlaybackState
            {
                engineInfos = new Dictionary<ulong, EngineGhostInfo>
                {
                    [5] = BuildEngineGhostInfo(4),
                },
            };
            GhostPlaybackEngine.CountFxForObservability(second, ref result);

            Assert.Equal(2, result.ghostsWithEngineFx);
            Assert.Equal(3, result.engineModuleCount);
            Assert.Equal(7, result.engineParticleSystemCount);
            Assert.Equal(1, result.ghostsWithRcsFx); // unchanged: no RCS on the second ghost
            Assert.Equal(2, result.rcsModuleCount);
            Assert.Equal(3, result.rcsParticleSystemCount);
        }

        // Null / empty FX maps contribute nothing and do not raise the per-ghost flags.
        [Fact]
        public void CountFxForObservability_NullAndEmptyMaps_ContributeNothing()
        {
            var state = new GhostPlaybackState
            {
                engineInfos = new Dictionary<ulong, EngineGhostInfo>(),
                rcsInfos = null,
            };

            GhostObservability result = default(GhostObservability);
            GhostPlaybackEngine.CountFxForObservability(state, ref result);

            Assert.Equal(0, result.ghostsWithEngineFx);
            Assert.Equal(0, result.engineModuleCount);
            Assert.Equal(0, result.engineParticleSystemCount);
            Assert.Equal(0, result.ghostsWithRcsFx);
            Assert.Equal(0, result.rcsModuleCount);
            Assert.Equal(0, result.rcsParticleSystemCount);
        }

        #endregion

        // ===================================================================
        // Ghost shell lifecycle helpers
        // ===================================================================

        #region GhostShellLifecycle

        [Fact]
        public void HasLoopCycleChanged_UnloadedShellSameCycle_ReturnsFalse()
        {
            var state = new GhostPlaybackState
            {
                loopCycleIndex = 12,
                ghost = null
            };

            Assert.False(GhostPlaybackEngine.HasLoopCycleChanged(state, 12));
        }

        [Fact]
        public void ClearLoadedVisualReferences_PreservesLogicalPlaybackState()
        {
            var state = new GhostPlaybackState
            {
                vesselName = "Test",
                playbackIndex = 17,
                partEventIndex = 9,
                loopCycleIndex = 4,
                flagEventIndex = 3,
                currentZone = RenderingZone.Beyond,
                lastDistance = 67890,
                lastRenderDistance = 2345,
                explosionFired = true,
                pauseHidden = true,
                fidelityReduced = true,
                distanceLodReduced = true,
                simplified = true,
                partTree = new Dictionary<uint, List<uint>> { [1] = new List<uint> { 2, 3 } },
                logicalPartIds = new HashSet<uint> { 1, 2, 3 },
                engineInfos = new Dictionary<ulong, EngineGhostInfo> { [1] = new EngineGhostInfo() },
                rcsInfos = new Dictionary<ulong, RcsGhostInfo> { [2] = new RcsGhostInfo() },
                audioInfos = new Dictionary<ulong, AudioGhostInfo> { [3] = new AudioGhostInfo() },
                compoundPartInfos = new List<CompoundPartGhostInfo> { new CompoundPartGhostInfo() },
                fakeCanopies = new Dictionary<uint, GameObject>(),
                reentryFxInfo = new ReentryFxInfo()
            };

            state.ClearLoadedVisualReferences();

            Assert.Equal("Test", state.vesselName);
            Assert.Equal(17, state.playbackIndex);
            Assert.Equal(9, state.partEventIndex);
            Assert.Equal(4, state.loopCycleIndex);
            Assert.Equal(3, state.flagEventIndex);
            Assert.Equal(RenderingZone.Beyond, state.currentZone);
            Assert.Equal(67890, state.lastDistance);
            Assert.Equal(2345, state.lastRenderDistance);
            Assert.True(state.explosionFired);
            Assert.NotNull(state.partTree);
            Assert.NotNull(state.logicalPartIds);
            Assert.Contains(2u, state.logicalPartIds);
            Assert.Null(state.engineInfos);
            Assert.Null(state.rcsInfos);
            Assert.Null(state.audioInfos);
            Assert.Null(state.compoundPartInfos);
            Assert.Null(state.fakeCanopies);
            Assert.Null(state.reentryFxInfo);
            Assert.False(state.pauseHidden);
            Assert.False(state.fidelityReduced);
            Assert.False(state.distanceLodReduced);
            Assert.False(state.simplified);
        }

        [Fact]
        public void ClearLoadedVisualReferences_ResetsPendingSplitBuildState()
        {
            // Bug #450 B2: unloading / rebuild paths must clear any partial snapshot-build
            // state and deferred lifecycle payload. Otherwise a later rehydrate can inherit
            // a stale pending root or emit the wrong OnGhostCreated / camera-retarget event.
            var state = new GhostPlaybackState
            {
                pendingVisualBuild = new PendingGhostVisualBuild
                {
                    rootName = "Parsek_Timeline_7",
                    nextPartIndex = 3,
                    buildType = HeaviestSpawnBuildType.VesselSnapshot,
                    hasLoggedSplitYield = true,
                },
                pendingSpawnLifecycle = PendingSpawnLifecycle.OverlapPrimaryEnter,
                pendingSpawnFlags = new TrajectoryPlaybackFlags
                {
                    needsSpawn = true,
                    chainEndUT = 123.45,
                    recordingId = "rec-7",
                },
            };

            state.ClearLoadedVisualReferences();

            Assert.Null(state.pendingVisualBuild);
            Assert.Equal(PendingSpawnLifecycle.None, state.pendingSpawnLifecycle);
            Assert.False(state.pendingSpawnFlags.needsSpawn);
            Assert.Equal(0.0, state.pendingSpawnFlags.chainEndUT);
            Assert.Null(state.pendingSpawnFlags.recordingId);
        }

        [Fact]
        public void ReusePrimaryGhostAcrossCycle_NullGhost_AdvancesCycleWithoutEvents()
        {
            // Bug #450 B2 (pure-logic counterpart to the Unity-gated pending
            // loop-cycle boundary regression): when the
            // reuse path is entered on a state whose ghost has never materialised
            // (pending split-build), it must advance loopCycleIndex and emit
            // zero restart / camera events for a ghost that never spawned.
            var engine = new GhostPlaybackEngine(positioner: null);
            var traj = new MockTrajectory
            {
                IsDebris = true,
                VesselName = "PendingLoop",
                RecordingId = "rec-loop",
            }.WithTimeRange(100, 200).WithLoop(150);
            var state = new GhostPlaybackState
            {
                vesselName = "PendingLoop",
                ghost = null,
                loopCycleIndex = 0,
                pendingSpawnLifecycle = PendingSpawnLifecycle.LoopEnter,
                pendingSpawnFlags = new TrajectoryPlaybackFlags { recordingId = "rec-loop" },
            };

            var cameraEvents = new List<CameraActionEvent>();
            var restartedEvents = new List<LoopRestartedEvent>();
            engine.OnLoopCameraAction += evt => cameraEvents.Add(evt);
            engine.OnLoopRestarted += evt => restartedEvents.Add(evt);

            engine.ReusePrimaryGhostAcrossCycle(
                index: 4, traj, flags: default, state,
                playbackUT: 160, newCycleIndex: 1);

            Assert.Empty(cameraEvents);
            Assert.Empty(restartedEvents);
            Assert.Equal(1L, state.loopCycleIndex);
            Assert.Equal(PendingSpawnLifecycle.LoopEnter, state.pendingSpawnLifecycle);
        }

        [Fact]
        public void UpdateOverlapPlayback_PendingPrimaryDemotion_ClearsLifecycleBeforeOverlapList()
        {
            // Bug #450 B2: when an overlap primary is demoted before its split build
            // completes, it must move into the overlap list as a quiet shell rather than
            // later finalizing as a fresh OverlapPrimaryEnter.
            var engine = new GhostPlaybackEngine(positioner: null);
            var traj = new MockTrajectory
            {
                IsDebris = true, // keep the replacement primary on the early-fail path in xUnit
                VesselName = "PendingOverlap",
                RecordingId = "rec-overlap",
            }.WithTimeRange(100, 200).WithLoop(30);
            var primaryState = new GhostPlaybackState
            {
                vesselName = "PendingOverlap",
                loopCycleIndex = 1,
                pendingSpawnLifecycle = PendingSpawnLifecycle.OverlapPrimaryEnter,
                pendingSpawnFlags = new TrajectoryPlaybackFlags
                {
                    needsSpawn = true,
                    chainEndUT = 321.0,
                    recordingId = "rec-overlap",
                },
            };
            engine.ghostStates[5] = primaryState;

            var overlapCameraEvents = new List<CameraActionEvent>();
            engine.OnOverlapCameraAction += evt => overlapCameraEvents.Add(evt);

            engine.UpdateOverlapPlaybackForTesting(
                index: 5,
                traj,
                flags: default,
                ctx: new FrameContext
                {
                    currentUT = 160,
                    warpRate = 1f,
                    activeVesselPos = new Vector3d(0, 0, 0),
                    protectedIndex = -1,
                    protectedLoopCycleIndex = -1,
                    autoLoopIntervalSeconds = 30,
                },
                primaryState,
                suppressVisualFx: false);

            Assert.Empty(overlapCameraEvents);
            Assert.False(engine.ghostStates.ContainsKey(5));
            Assert.True(engine.TryGetOverlapGhosts(5, out var overlaps));
            Assert.Single(overlaps);
            Assert.Same(primaryState, overlaps[0]);
            Assert.Equal(PendingSpawnLifecycle.None, primaryState.pendingSpawnLifecycle);
            Assert.False(primaryState.pendingSpawnFlags.needsSpawn);
            Assert.Equal(0.0, primaryState.pendingSpawnFlags.chainEndUT);
            Assert.Null(primaryState.pendingSpawnFlags.recordingId);
        }

        [Fact]
        public void UpdateOverlapPlayback_HighWarpStationaryOverlap_KeepsPrimaryAndClearsOverlaps()
        {
            var positioner = new SpawnPrimingPositioner();
            var engine = new GhostPlaybackEngine(positioner);
            var traj = new MockTrajectory
            {
                IsDebris = true, // keep xUnit on the no-Unity-GameObject path
                VesselName = "StationaryOverlap",
                RecordingId = "rec-stationary-overlap",
            }.WithTimeRange(100, 200).WithLoop(30);
            traj.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100,
                endUT = 200,
                frames = traj.Points,
                source = TrackSectionSource.Active,
            });

            var primaryState = new GhostPlaybackState
            {
                vesselName = "StationaryOverlap",
                loopCycleIndex = 2,
            };
            engine.ghostStates[5] = primaryState;
            engine.overlapGhosts[5] = new List<GhostPlaybackState>
            {
                null
            };

            engine.UpdateOverlapPlaybackForTesting(
                index: 5,
                traj,
                flags: default,
                ctx: new FrameContext
                {
                    currentUT = 160,
                    warpRate = 100f,
                    activeVesselPos = new Vector3d(0, 0, 0),
                    protectedIndex = -1,
                    protectedLoopCycleIndex = -1,
                    autoLoopIntervalSeconds = 30,
                },
                primaryState,
                suppressVisualFx: true,
                suppressOverlapGhosts: true,
                stopAfterSuppressOverlapGhosts: true);

            Assert.True(engine.TryGetGhostState(5, out var keptPrimary));
            Assert.Same(primaryState, keptPrimary);
            Assert.True(engine.TryGetOverlapGhosts(5, out var overlaps));
            Assert.Empty(overlaps);
            Assert.Equal(0, engine.FrameOverlapGhostIterationCountForTesting);
        }

        [Fact]
        public void ShouldPrewarmHiddenGhost_NearVisibleTierBoundary_ReturnsTrue()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            var state = new GhostPlaybackState { partEventIndex = 0 };

            bool result = GhostPlaybackEngine.ShouldPrewarmHiddenGhost(
                traj, state,
                DistanceThresholds.GhostFlight.LoopSimplifiedMeters + 1000,
                currentUT: 120);

            Assert.True(result);
        }

        [Fact]
        public void ShouldPrewarmHiddenGhost_UpcomingDecoupleEvent_ReturnsTrue()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.PartEvents.Add(new PartEvent
            {
                ut = 121.5,
                eventType = PartEventType.Decoupled
            });
            var state = new GhostPlaybackState { partEventIndex = 0 };

            bool result = GhostPlaybackEngine.ShouldPrewarmHiddenGhost(
                traj, state,
                DistanceThresholds.GhostFlight.LoopSimplifiedMeters + 20000,
                currentUT: 120);

            Assert.True(result);
        }

        [Fact]
        public void ShouldPrewarmHiddenGhost_UpcomingThrottleOnlyEvent_ReturnsFalse()
        {
            var traj = new MockTrajectory().WithTimeRange(100, 200);
            traj.PartEvents.Add(new PartEvent
            {
                ut = 121.5,
                eventType = PartEventType.EngineThrottle
            });
            var state = new GhostPlaybackState { partEventIndex = 0 };

            bool result = GhostPlaybackEngine.ShouldPrewarmHiddenGhost(
                traj, state,
                DistanceThresholds.GhostFlight.LoopSimplifiedMeters + 20000,
                currentUT: 120);

            Assert.False(result);
        }

        #endregion

        // ===================================================================
        // Query API — HasGhost, HasActiveGhost, IsGhostOnBody, etc.
        // ===================================================================

        #region PendingPlaybackMetadata

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_PointInterpolation_UsesInterpolatedState()
        {
            logLines.Clear();

            var traj = new MockTrajectory
            {
                VesselName = "CrossBodyGhost",
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100,
                        bodyName = "Kerbin",
                        altitude = 1000,
                        velocity = new Vector3(10f, 0f, 0f),
                        rotation = Quaternion.identity
                    },
                    new TrajectoryPoint
                    {
                        ut = 110,
                        bodyName = "Mun",
                        altitude = 3000,
                        velocity = new Vector3(30f, 0f, 0f),
                        rotation = Quaternion.identity
                    }
                }
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 105.0, out InterpolationResult result);

            Assert.True(resolved);
            Assert.Equal("Mun", result.bodyName);
            Assert.Equal(2000.0, result.altitude);
            Assert.Equal(new Vector3(20f, 0f, 0f), result.velocity);
            Assert.Contains(logLines, l =>
                l.Contains("[Engine]")
                && l.Contains("CrossBodyGhost")
                && l.Contains("cross-body point transition Kerbin->Mun")
                && l.Contains("body='Mun'"));
        }

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_BeforeStart_UsesFirstPointState()
        {
            var traj = new MockTrajectory
            {
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100,
                        bodyName = "Kerbin",
                        altitude = 1500,
                        velocity = new Vector3(7f, 0f, 0f),
                        rotation = Quaternion.identity
                    },
                    new TrajectoryPoint
                    {
                        ut = 110,
                        bodyName = "Kerbin",
                        altitude = 1700,
                        velocity = new Vector3(9f, 0f, 0f),
                        rotation = Quaternion.identity
                    }
                }
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 90.0, out InterpolationResult result);

            Assert.True(resolved);
            Assert.Equal("Kerbin", result.bodyName);
            Assert.Equal(1500.0, result.altitude);
            Assert.Equal(new Vector3(7f, 0f, 0f), result.velocity);
        }

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_AfterEnd_UsesLastPointStateAndLogsClamp()
        {
            logLines.Clear();

            var traj = new MockTrajectory
            {
                VesselName = "AfterEndGhost",
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100,
                        bodyName = "Kerbin",
                        altitude = 1500,
                        velocity = new Vector3(7f, 0f, 0f),
                        rotation = Quaternion.identity
                    },
                    new TrajectoryPoint
                    {
                        ut = 110,
                        bodyName = "Mun",
                        altitude = 1700,
                        velocity = new Vector3(9f, 0f, 0f),
                        rotation = Quaternion.identity
                    }
                }
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 120.0, out InterpolationResult result);

            Assert.True(resolved);
            Assert.Equal("Mun", result.bodyName);
            Assert.Equal(1700.0, result.altitude);
            Assert.Equal(new Vector3(9f, 0f, 0f), result.velocity);
            Assert.Contains(logLines, l =>
                l.Contains("[Engine]")
                && l.Contains("AfterEndGhost")
                && l.Contains("resolved from point after-end clamp")
                && l.Contains("body='Mun'"));
        }

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_OrbitOnlyTrajectory_UsesSegmentBody()
        {
            var traj = new MockTrajectory
            {
                OrbitSegments = new List<OrbitSegment>
                {
                    new OrbitSegment
                    {
                        bodyName = "Minmus",
                        semiMajorAxis = 800000,
                        startUT = 100,
                        endUT = 200
                    }
                },
                EndUTOverride = 200
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 150.0, out InterpolationResult result);

            Assert.True(resolved);
            Assert.Equal("Minmus", result.bodyName);
            Assert.Equal(0.0, result.altitude);
            Assert.Equal(Vector3.zero, result.velocity);
        }

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_MixedPointAndOrbitData_PrefersActiveOrbitSegment()
        {
            var traj = new MockTrajectory
            {
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100,
                        bodyName = "Kerbin",
                        altitude = 1000,
                        velocity = new Vector3(5f, 0f, 0f),
                        rotation = Quaternion.identity
                    },
                    new TrajectoryPoint
                    {
                        ut = 110,
                        bodyName = "Kerbin",
                        altitude = 2000,
                        velocity = new Vector3(15f, 0f, 0f),
                        rotation = Quaternion.identity
                    }
                },
                OrbitSegments = new List<OrbitSegment>
                {
                    new OrbitSegment
                    {
                        bodyName = "Mun",
                        semiMajorAxis = 800000,
                        startUT = 100,
                        endUT = 200
                    }
                }
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 105.0, out InterpolationResult result);

            Assert.True(resolved);
            Assert.Equal("Mun", result.bodyName);
            Assert.Equal(0.0, result.altitude);
            Assert.Equal(Vector3.zero, result.velocity);
        }

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_SuborbitalMixedOrbitSegment_PrefersActiveOrbitSegment()
        {
            var traj = new MockTrajectory
            {
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100,
                        bodyName = "Kerbin",
                        altitude = 1000,
                        velocity = new Vector3(5f, 0f, 0f),
                        rotation = Quaternion.identity
                    },
                    new TrajectoryPoint
                    {
                        ut = 110,
                        bodyName = "Kerbin",
                        altitude = 2000,
                        velocity = new Vector3(15f, 0f, 0f),
                        rotation = Quaternion.identity
                    }
                },
                OrbitSegments = new List<OrbitSegment>
                {
                    new OrbitSegment
                    {
                        bodyName = "Mun",
                        semiMajorAxis = 100000,
                        startUT = 100,
                        endUT = 200
                    }
                }
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 105.0, out InterpolationResult result);

            Assert.True(resolved);
            Assert.Equal("Mun", result.bodyName);
            Assert.Equal(0.0, result.altitude);
            Assert.Equal(Vector3.zero, result.velocity);
        }

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_DegenerateMixedOrbitSegment_FallsBackToPoints()
        {
            var traj = new MockTrajectory
            {
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100,
                        bodyName = "Kerbin",
                        altitude = 1000,
                        velocity = new Vector3(5f, 0f, 0f),
                        rotation = Quaternion.identity
                    },
                    new TrajectoryPoint
                    {
                        ut = 110,
                        bodyName = "Kerbin",
                        altitude = 2000,
                        velocity = new Vector3(15f, 0f, 0f),
                        rotation = Quaternion.identity
                    }
                },
                OrbitSegments = new List<OrbitSegment>
                {
                    new OrbitSegment
                    {
                        bodyName = "Mun",
                        semiMajorAxis = 0.0,
                        startUT = 100,
                        endUT = 200
                    }
                }
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 105.0, out InterpolationResult result);

            Assert.True(resolved);
            Assert.Equal("Kerbin", result.bodyName);
            Assert.Equal(1500.0, result.altitude);
            Assert.Equal(new Vector3(10f, 0f, 0f), result.velocity);
        }

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_RelativeSection_UsesBodyFixedPrimaryMetadata()
        {
            logLines.Clear();

            var relativeFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint
                {
                    ut = 100,
                    bodyName = "Kerbin",
                    latitude = 12,
                    longitude = -4,
                    altitude = -0.5,
                    velocity = new Vector3(1f, 0f, 0f),
                    rotation = Quaternion.identity
                },
                new TrajectoryPoint
                {
                    ut = 110,
                    bodyName = "Kerbin",
                    latitude = 18,
                    longitude = -7,
                    altitude = 0.5,
                    velocity = new Vector3(3f, 0f, 0f),
                    rotation = Quaternion.identity
                }
            };
            var bodyFixedPrimaryFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint
                {
                    ut = 100,
                    bodyName = "Kerbin",
                    altitude = 62000,
                    velocity = new Vector3(20f, 0f, 0f),
                    rotation = Quaternion.identity
                },
                new TrajectoryPoint
                {
                    ut = 110,
                    bodyName = "Kerbin",
                    altitude = 64000,
                    velocity = new Vector3(40f, 0f, 0f),
                    rotation = Quaternion.identity
                }
            };
            var traj = new MockTrajectory
            {
                VesselName = "RelativeSpawnGhost",
                Points = relativeFrames,
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.Relative,
                        startUT = 100,
                        endUT = 110,
                        frames = relativeFrames,
                        bodyFixedFrames = bodyFixedPrimaryFrames
                    }
                }
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 105.0, out InterpolationResult result);

            Assert.True(resolved);
            Assert.Equal("Kerbin", result.bodyName);
            Assert.Equal(63000.0, result.altitude);
            Assert.Equal(new Vector3(30f, 0f, 0f), result.velocity);
            Assert.Contains(logLines, l =>
                l.Contains("[Engine]")
                && l.Contains("RelativeSpawnGhost")
                && l.Contains("relative body-fixed primary point interpolation")
                && l.Contains("altitude=63000.0"));
        }

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_RelativeBodyFixedSingleFrame_DoesNotClamp()
        {
            logLines.Clear();

            var relativeFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint
                {
                    ut = 100,
                    bodyName = "Kerbin",
                    latitude = 12,
                    longitude = -4,
                    altitude = -0.5,
                    velocity = new Vector3(1f, 0f, 0f),
                    rotation = Quaternion.identity
                },
                new TrajectoryPoint
                {
                    ut = 110,
                    bodyName = "Kerbin",
                    latitude = 18,
                    longitude = -7,
                    altitude = 0.5,
                    velocity = new Vector3(3f, 0f, 0f),
                    rotation = Quaternion.identity
                }
            };
            var traj = new MockTrajectory
            {
                VesselName = "RelativeSingleBodyFixedGhost",
                Points = relativeFrames,
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.Relative,
                        startUT = 100,
                        endUT = 120,
                        frames = relativeFrames,
                        bodyFixedFrames = new List<TrajectoryPoint>
                        {
                            new TrajectoryPoint
                            {
                                ut = 100,
                                bodyName = "Kerbin",
                                altitude = 62000,
                                velocity = new Vector3(20f, 0f, 0f),
                                rotation = Quaternion.identity
                            }
                        }
                    }
                }
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 105.0, out InterpolationResult result);

            Assert.False(resolved);
            Assert.Equal(InterpolationResult.Zero, result);
            Assert.Contains(logLines, l =>
                l.Contains("[Engine]")
                && l.Contains("RelativeSingleBodyFixedGhost")
                && l.Contains("relative section active with no body-fixed primary"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("relative body-fixed primary"));
        }

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_RelativeBodyFixedOutOfRange_DoesNotClamp()
        {
            logLines.Clear();

            var relativeFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint
                {
                    ut = 100,
                    bodyName = "Kerbin",
                    latitude = 12,
                    longitude = -4,
                    altitude = -0.5,
                    velocity = new Vector3(1f, 0f, 0f),
                    rotation = Quaternion.identity
                },
                new TrajectoryPoint
                {
                    ut = 110,
                    bodyName = "Kerbin",
                    latitude = 18,
                    longitude = -7,
                    altitude = 0.5,
                    velocity = new Vector3(3f, 0f, 0f),
                    rotation = Quaternion.identity
                }
            };
            var traj = new MockTrajectory
            {
                VesselName = "RelativeSparseBodyFixedGhost",
                Points = relativeFrames,
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.Relative,
                        startUT = 100,
                        endUT = 130,
                        frames = relativeFrames,
                        bodyFixedFrames = new List<TrajectoryPoint>
                        {
                            new TrajectoryPoint
                            {
                                ut = 100,
                                bodyName = "Kerbin",
                                altitude = 62000,
                                velocity = new Vector3(20f, 0f, 0f),
                                rotation = Quaternion.identity
                            },
                            new TrajectoryPoint
                            {
                                ut = 110,
                                bodyName = "Kerbin",
                                altitude = 64000,
                                velocity = new Vector3(40f, 0f, 0f),
                                rotation = Quaternion.identity
                            }
                        }
                    }
                }
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 120.0, out InterpolationResult result);

            Assert.False(resolved);
            Assert.Equal(InterpolationResult.Zero, result);
            Assert.Contains(logLines, l =>
                l.Contains("[Engine]")
                && l.Contains("RelativeSparseBodyFixedGhost")
                && l.Contains("relative section active with no body-fixed primary"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("relative body-fixed primary"));
        }

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_AuthoredFrameGapWithShadow_SkipsOrbitPrecedence()
        {
            logLines.Clear();

            var relativeFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint
                {
                    ut = 100,
                    bodyName = "Kerbin",
                    latitude = 12,
                    longitude = -4,
                    altitude = -0.5,
                    velocity = new Vector3(1f, 0f, 0f),
                    rotation = Quaternion.identity
                },
                new TrajectoryPoint
                {
                    ut = 110,
                    bodyName = "Kerbin",
                    latitude = 18,
                    longitude = -7,
                    altitude = 0.5,
                    velocity = new Vector3(3f, 0f, 0f),
                    rotation = Quaternion.identity
                }
            };
            var bodyFixedPrimaryFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint
                {
                    ut = 100,
                    bodyName = "Kerbin",
                    altitude = 62000,
                    velocity = new Vector3(20f, 0f, 0f),
                    rotation = Quaternion.identity
                },
                new TrajectoryPoint
                {
                    ut = 130,
                    bodyName = "Kerbin",
                    altitude = 68000,
                    velocity = new Vector3(50f, 0f, 0f),
                    rotation = Quaternion.identity
                }
            };
            var traj = new MockTrajectory
            {
                RecordingId = "debris-gap-body-fixed",
                VesselName = "RelativeDebrisSpawnGhost",
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                IsDebris = true,
                ParentAnchorRecordingId = "parent-rec",
                Points = relativeFrames,
                OrbitSegments = new List<OrbitSegment>
                {
                    new OrbitSegment
                    {
                        bodyName = "Mun",
                        semiMajorAxis = 800000,
                        startUT = 111,
                        endUT = 140
                    }
                },
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        referenceFrame = ReferenceFrame.Relative,
                        startUT = 100,
                        endUT = 140,
                        anchorRecordingId = "parent-rec",
                        frames = relativeFrames,
                        bodyFixedFrames = bodyFixedPrimaryFrames
                    }
                }
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 120.0, out InterpolationResult result);

            Assert.True(resolved);
            Assert.Equal("Kerbin", result.bodyName);
            Assert.Equal(66000.0, result.altitude, 3);
            Assert.Equal(new Vector3(40f, 0f, 0f), result.velocity);
            Assert.Contains(logLines, l =>
                l.Contains("[Engine]")
                && l.Contains("RelativeDebrisSpawnGhost")
                && l.Contains("skipping orbit precedence: authored-frame gap body-fixed primary available"));
            Assert.Contains(logLines, l =>
                l.Contains("[Engine]")
                && l.Contains("RelativeDebrisSpawnGhost")
                && l.Contains("relative body-fixed primary point interpolation")
                && l.Contains("altitude=66000.0"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("active orbit segment")
                || l.Contains("body='Mun'"));
        }

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_SurfaceTrackSection_SkipsOrbitSegmentPrecedence()
        {
            logLines.Clear();

            var traj = new MockTrajectory
            {
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100,
                        bodyName = "Kerbin",
                        altitude = 1000,
                        velocity = new Vector3(5f, 0f, 0f),
                        rotation = Quaternion.identity
                    },
                    new TrajectoryPoint
                    {
                        ut = 110,
                        bodyName = "Kerbin",
                        altitude = 2000,
                        velocity = new Vector3(15f, 0f, 0f),
                        rotation = Quaternion.identity
                    }
                },
                OrbitSegments = new List<OrbitSegment>
                {
                    new OrbitSegment
                    {
                        bodyName = "Mun",
                        semiMajorAxis = 800000,
                        startUT = 100,
                        endUT = 200
                    }
                },
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        environment = SegmentEnvironment.SurfaceMobile,
                        startUT = 100,
                        endUT = 110
                    }
                }
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 105.0, out InterpolationResult result);

            Assert.True(resolved);
            Assert.Equal("Kerbin", result.bodyName);
            Assert.Equal(1500.0, result.altitude);
            Assert.Equal(new Vector3(10f, 0f, 0f), result.velocity);
            Assert.Contains(logLines, l =>
                l.Contains("[Engine]")
                && l.Contains("surface track section active, skipping orbit precedence"));
        }

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_SurfaceTrackSection_OffUtOrbitSegment_DoesNotLogSkippedOrbitPrecedence()
        {
            logLines.Clear();

            var traj = new MockTrajectory
            {
                VesselName = "SurfaceOnlyGhost",
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100,
                        bodyName = "Kerbin",
                        altitude = 1000,
                        velocity = new Vector3(5f, 0f, 0f),
                        rotation = Quaternion.identity
                    },
                    new TrajectoryPoint
                    {
                        ut = 110,
                        bodyName = "Kerbin",
                        altitude = 2000,
                        velocity = new Vector3(15f, 0f, 0f),
                        rotation = Quaternion.identity
                    }
                },
                OrbitSegments = new List<OrbitSegment>
                {
                    new OrbitSegment
                    {
                        bodyName = "Mun",
                        semiMajorAxis = 800000,
                        startUT = 200,
                        endUT = 300
                    }
                },
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        environment = SegmentEnvironment.SurfaceMobile,
                        startUT = 100,
                        endUT = 110
                    }
                }
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 105.0, out InterpolationResult result);

            Assert.True(resolved);
            Assert.Equal("Kerbin", result.bodyName);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("SurfaceOnlyGhost")
                && l.Contains("surface track section active, skipping orbit precedence"));
        }

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_SurfaceTrackSection_SuborbitalOrbitSegment_LogsSkippedOrbitPrecedence()
        {
            logLines.Clear();

            var traj = new MockTrajectory
            {
                VesselName = "SuborbitalSurfaceGhost",
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100,
                        bodyName = "Kerbin",
                        altitude = 1000,
                        velocity = new Vector3(5f, 0f, 0f),
                        rotation = Quaternion.identity
                    },
                    new TrajectoryPoint
                    {
                        ut = 110,
                        bodyName = "Kerbin",
                        altitude = 2000,
                        velocity = new Vector3(15f, 0f, 0f),
                        rotation = Quaternion.identity
                    }
                },
                OrbitSegments = new List<OrbitSegment>
                {
                    new OrbitSegment
                    {
                        bodyName = "Mun",
                        semiMajorAxis = 100000,
                        startUT = 100,
                        endUT = 200
                    }
                },
                TrackSections = new List<TrackSection>
                {
                    new TrackSection
                    {
                        environment = SegmentEnvironment.SurfaceMobile,
                        startUT = 100,
                        endUT = 110
                    }
                }
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 105.0, out InterpolationResult result);

            Assert.True(resolved);
            Assert.Equal("Kerbin", result.bodyName);
            Assert.Contains(logLines, l =>
                l.Contains("SuborbitalSurfaceGhost")
                && l.Contains("surface track section active, skipping orbit precedence"));
        }

        [Fact]
        public void TryResolvePendingPlaybackInterpolation_SurfaceOnlyTrajectory_UsesSurfaceBody()
        {
            var traj = new MockTrajectory
            {
                SurfacePos = new SurfacePosition
                {
                    body = "Duna",
                    altitude = 42
                },
                EndUTOverride = 100
            };

            bool resolved = GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation(
                traj, playbackUT: 100.0, out InterpolationResult result);

            Assert.True(resolved);
            Assert.Equal("Duna", result.bodyName);
            Assert.Equal(42.0, result.altitude);
            Assert.Equal(Vector3.zero, result.velocity);
        }

        [Fact]
        public void CreatePendingSpawnState_ResolvedInterpolation_SeedsStateAndLogs()
        {
            logLines.Clear();

            var engine = new GhostPlaybackEngine(null);
            var traj = new MockTrajectory
            {
                VesselName = "SeededGhost",
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100,
                        bodyName = "Kerbin",
                        altitude = 1000,
                        velocity = new Vector3(5f, 0f, 0f),
                        rotation = Quaternion.identity
                    },
                    new TrajectoryPoint
                    {
                        ut = 110,
                        bodyName = "Kerbin",
                        altitude = 2000,
                        velocity = new Vector3(15f, 0f, 0f),
                        rotation = Quaternion.identity
                    }
                }
            };

            GhostPlaybackState state = InvokeCreatePendingSpawnState(
                engine,
                traj,
                playbackUT: 105.0,
                PendingSpawnLifecycle.StandardEnter,
                default(TrajectoryPlaybackFlags));

            Assert.Equal("Kerbin", state.lastInterpolatedBodyName);
            Assert.Equal(1500.0, state.lastInterpolatedAltitude);
            Assert.Equal(new Vector3(10f, 0f, 0f), state.lastInterpolatedVelocity);
            Assert.Contains(logLines, l =>
                l.Contains("[Engine]")
                && l.Contains("SeededGhost")
                && l.Contains("resolved from point interpolation")
                && l.Contains("body='Kerbin'"));
            Assert.Contains(logLines, l =>
                l.Contains("[Engine]")
                && l.Contains("Pending spawn interpolation seed")
                && l.Contains("SeededGhost")
                && l.Contains("lifecycle=StandardEnter")
                && l.Contains("body='Kerbin'"));
        }

        #endregion

        #region QueryAPI

        [Fact]
        public void HasGhost_NoState_ReturnsFalse()
        {
            var engine = new GhostPlaybackEngine(null);
            Assert.False(engine.HasGhost(0));
        }

        [Fact]
        public void HasGhost_WithState_ReturnsTrue()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.ghostStates[0] = new GhostPlaybackState();
            Assert.True(engine.HasGhost(0));
        }

        [Fact]
        public void HasActiveGhost_NullGhostGameObject_ReturnsFalse()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.ghostStates[0] = new GhostPlaybackState { ghost = null };
            Assert.False(engine.HasActiveGhost(0));
        }

        [Fact]
        public void TryGetGhostState_ExistingIndex_ReturnsState()
        {
            var engine = new GhostPlaybackEngine(null);
            var state = new GhostPlaybackState { loopCycleIndex = 7 };
            engine.ghostStates[3] = state;

            GhostPlaybackState result;
            Assert.True(engine.TryGetGhostState(3, out result));
            Assert.Same(state, result);
        }

        [Fact]
        public void TryGetGhostState_MissingIndex_ReturnsFalse()
        {
            var engine = new GhostPlaybackEngine(null);
            GhostPlaybackState result;
            Assert.False(engine.TryGetGhostState(99, out result));
        }

        [Fact]
        public void GetActiveAnchorCandidates_FiltersMissingRecordingIdsAndCarriesPositionedFlag()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.ghostStates[0] = new GhostPlaybackState { positionedThisFrame = true };
            engine.ghostStates[1] = new GhostPlaybackState { positionedThisFrame = true };
            engine.ghostStates[2] = new GhostPlaybackState { positionedThisFrame = false };
            engine.ghostStates[3] = null;
            engine.ghostStates[4] = new GhostPlaybackState { positionedThisFrame = true };
            engine.ghostStates[5] = new GhostPlaybackState { positionedThisFrame = true };

            var trajectories = new List<IPlaybackTrajectory>
            {
                new MockTrajectory { RecordingId = "rec-0" },
                new MockTrajectory { RecordingId = null },
                new MockTrajectory { RecordingId = "rec-2" },
                new MockTrajectory { RecordingId = "rec-3" },
                new MockTrajectory { RecordingId = string.Empty },
            };

            var candidates = engine.GetActiveAnchorCandidates(trajectories)
                .OrderBy(c => c.Index)
                .ToList();

            Assert.Equal(2, candidates.Count);
            Assert.Equal(0, candidates[0].Index);
            Assert.Equal("rec-0", candidates[0].RecordingId);
            Assert.True(candidates[0].PositionedThisFrame);
            Assert.Equal(2, candidates[1].Index);
            Assert.Equal("rec-2", candidates[1].RecordingId);
            Assert.False(candidates[1].PositionedThisFrame);
            Assert.Empty(engine.GetActiveAnchorCandidates(null));
        }

        [Fact]
        public void PositionedThisFrame_ClearsAtFrameStartAndMarksAfterPositionSeam()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.ghostStates[1] = new GhostPlaybackState { positionedThisFrame = true };
            var trajectories = new List<IPlaybackTrajectory>
            {
                new MockTrajectory { RecordingId = "unused" },
                new MockTrajectory { RecordingId = "rec-1" },
            };

            Assert.True(engine.GetActiveAnchorCandidates(trajectories).Single().PositionedThisFrame);

            engine.ResetPerFrameCountersForTesting();
            Assert.False(engine.GetActiveAnchorCandidates(trajectories).Single().PositionedThisFrame);

            Assert.True(engine.MarkGhostPositionedThisFrameForTesting(1));
            Assert.True(engine.GetActiveAnchorCandidates(trajectories).Single().PositionedThisFrame);
            Assert.False(engine.MarkGhostPositionedThisFrameForTesting(99));
        }

        [Fact]
        public void IsGhostOnBody_MatchingBody_ReturnsTrue()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.ghostStates[0] = new GhostPlaybackState
            {
                lastInterpolatedBodyName = "Kerbin"
            };
            Assert.True(engine.IsGhostOnBody(0, "Kerbin"));
        }

        [Fact]
        public void IsGhostOnBody_DifferentBody_ReturnsFalse()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.ghostStates[0] = new GhostPlaybackState
            {
                lastInterpolatedBodyName = "Mun"
            };
            Assert.False(engine.IsGhostOnBody(0, "Kerbin"));
        }

        [Fact]
        public void IsGhostOnBody_NullBodyName_ReturnsFalse()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.ghostStates[0] = new GhostPlaybackState();
            Assert.False(engine.IsGhostOnBody(0, null));
        }

        [Fact]
        public void IsGhostOnBody_NoState_ReturnsFalse()
        {
            var engine = new GhostPlaybackEngine(null);
            Assert.False(engine.IsGhostOnBody(0, "Kerbin"));
        }

        [Fact]
        public void GetGhostBodyName_ExistingState_ReturnsBody()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.ghostStates[0] = new GhostPlaybackState
            {
                lastInterpolatedBodyName = "Duna"
            };
            Assert.Equal("Duna", engine.GetGhostBodyName(0));
        }

        [Fact]
        public void GetGhostBodyName_NoState_ReturnsNull()
        {
            var engine = new GhostPlaybackEngine(null);
            Assert.Null(engine.GetGhostBodyName(0));
        }

        [Fact]
        public void GhostCount_ReflectsLoadedGhostVisualCount()
        {
            var engine = new GhostPlaybackEngine(null);
            Assert.Equal(0, engine.GhostCount);
            engine.ghostStates[0] = new GhostPlaybackState();
            engine.ghostStates[3] = new GhostPlaybackState();
            Assert.Equal(0, engine.GhostCount);
        }

        [Fact]
        public void CollectDeferredEnginePowerRestores_ReturnsOnlyActiveEngineModules()
        {
            ulong activeKey = FlightRecorder.EncodeEngineKey(42u, 0);
            ulong inactiveKey = FlightRecorder.EncodeEngineKey(99u, 1);
            var state = new GhostPlaybackState
            {
                engineInfos = new Dictionary<ulong, EngineGhostInfo>
                {
                    [activeKey] = new EngineGhostInfo
                    {
                        partPersistentId = 42u,
                        moduleIndex = 0,
                        currentPower = 0.75f
                    },
                    [inactiveKey] = new EngineGhostInfo
                    {
                        partPersistentId = 99u,
                        moduleIndex = 1,
                        currentPower = 0f
                    }
                }
            };

            var restores = GhostPlaybackLogic.CollectDeferredEnginePowerRestores(state);

            Assert.Single(restores);
            Assert.Equal(activeKey, restores[0].key);
            Assert.Equal(0.75f, restores[0].power);
        }

        [Fact]
        public void CollectDeferredRuntimePowerRestores_SeparatesEngineRcsAndAudioTrackedPower()
        {
            ulong engineKey = FlightRecorder.EncodeEngineKey(42u, 0);
            ulong rcsKey = FlightRecorder.EncodeEngineKey(77u, 1);
            var engineInfo = new EngineGhostInfo
            {
                partPersistentId = 42u,
                moduleIndex = 0,
                currentPower = 0.75f
            };
            var rcsInfo = new RcsGhostInfo
            {
                partPersistentId = 77u,
                moduleIndex = 1,
                currentPower = 0.35f
            };
            var audioInfo = new AudioGhostInfo
            {
                partPersistentId = 42u,
                moduleIndex = 0,
                currentPower = 0.75f
            };
            var state = new GhostPlaybackState
            {
                atmosphereFactor = 1f,
                engineInfos = new Dictionary<ulong, EngineGhostInfo> { [engineKey] = engineInfo },
                rcsInfos = new Dictionary<ulong, RcsGhostInfo> { [rcsKey] = rcsInfo },
                audioInfos = new Dictionary<ulong, AudioGhostInfo> { [engineKey] = audioInfo }
            };

            var engineRestores = GhostPlaybackLogic.CollectDeferredEnginePowerRestores(state);
            var rcsRestores = GhostPlaybackLogic.CollectDeferredRcsPowerRestores(state);
            var audioRestores = GhostPlaybackLogic.CollectDeferredAudioPowerRestores(state);

            Assert.Single(engineRestores);
            Assert.Equal((engineKey, 0.75f), engineRestores[0]);
            Assert.Single(rcsRestores);
            Assert.Equal((rcsKey, 0.35f), rcsRestores[0]);
            Assert.Single(audioRestores);
            Assert.Equal((engineKey, 0.75f), audioRestores[0]);
        }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, true, false)]
        [InlineData(true, false, true)]
        public void ShouldRestoreDeferredRuntimeFxState_RequiresFirstActivationAndUnsuppressedFx(
            bool activatedDeferredState, bool suppressVisualFx, bool expected)
        {
            bool shouldRestore = GhostPlaybackEngine.ShouldRestoreDeferredRuntimeFxState(
                activatedDeferredState, suppressVisualFx);

            Assert.Equal(expected, shouldRestore);
        }

        [Fact]
        public void HiddenPrimeVisualPolicy_SuppressesFxAndTransientEvents()
        {
            var policy = GhostPlaybackEngine.HiddenPrimeVisualPolicy();

            Assert.False(policy.skipPartEvents);
            Assert.True(policy.suppressVisualFx);
            Assert.False(policy.allowTransientEffects);
        }

        [Fact]
        public void ShouldSuppressLazyReentryUntilPlaybackSync_BlocksPendingBuildBeforeFirstSyncedFrame()
        {
            var state = new GhostPlaybackState
            {
                reentryFxPendingBuild = true,
                reentryFxInfo = null,
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.True(GhostPlaybackEngine.ShouldSuppressLazyReentryUntilPlaybackSync(state));
        }

        [Theory]
        [InlineData(false, true, 0, false)]
        [InlineData(true, false, 0, false)]
        [InlineData(true, true, 1, false)]
        public void ShouldSuppressLazyReentryUntilPlaybackSync_AllowsAfterSyncOrWhenNotPending(
            bool pendingBuild,
            bool deferredVisibility,
            int appearanceCount,
            bool expected)
        {
            var state = new GhostPlaybackState
            {
                reentryFxPendingBuild = pendingBuild,
                reentryFxInfo = null,
                deferVisibilityUntilPlaybackSync = deferredVisibility,
                appearanceCount = appearanceCount
            };

            Assert.Equal(expected,
                GhostPlaybackEngine.ShouldSuppressLazyReentryUntilPlaybackSync(state));
        }

        [Theory]
        [InlineData(842.4, "842m")]
        [InlineData(double.MaxValue, "unresolved")]
        [InlineData(double.NaN, "unresolved")]
        [InlineData(double.PositiveInfinity, "unresolved")]
        [InlineData(-1.0, "unresolved")]
        public void FormatPlaybackDistanceForLog_FormatsFiniteAndUnresolved(
            double distanceMeters, string expected)
        {
            Assert.Equal(expected,
                GhostPlaybackEngine.FormatPlaybackDistanceForLog(distanceMeters));
        }

        [Fact]
        public void ClearTrackedEnginePowerForPart_ClearsTrackedCurrentPower()
        {
            var info = new EngineGhostInfo
            {
                partPersistentId = 42u,
                moduleIndex = 0,
                currentPower = 0.75f
            };
            var state = new GhostPlaybackState
            {
                engineInfos = new Dictionary<ulong, EngineGhostInfo>
                {
                    [FlightRecorder.EncodeEngineKey(42u, 0)] = info
                }
            };

            GhostPlaybackLogic.ClearTrackedEnginePowerForPart(state, 42u);

            Assert.Equal(0f, info.currentPower);
        }

        [Fact]
        public void ClearTrackedRcsPowerForPart_ClearsTrackedCurrentPower()
        {
            var info = new RcsGhostInfo
            {
                partPersistentId = 77u,
                moduleIndex = 1,
                currentPower = 0.35f
            };
            var state = new GhostPlaybackState
            {
                rcsInfos = new Dictionary<ulong, RcsGhostInfo>
                {
                    [FlightRecorder.EncodeEngineKey(77u, 1)] = info
                }
            };

            GhostPlaybackLogic.ClearTrackedRcsPowerForPart(state, 77u);

            Assert.Equal(0f, info.currentPower);
        }

        [Fact]
        public void ClearTrackedAudioPowerForPart_ClearsTrackedCurrentPower()
        {
            var info = new AudioGhostInfo
            {
                partPersistentId = 42u,
                moduleIndex = 0,
                currentPower = 0.75f
            };
            var state = new GhostPlaybackState
            {
                audioInfos = new Dictionary<ulong, AudioGhostInfo>
                {
                    [FlightRecorder.EncodeEngineKey(42u, 0)] = info
                }
            };

            GhostPlaybackLogic.ClearTrackedAudioPowerForPart(state, 42u);

            Assert.Equal(0f, info.currentPower);
        }

        [Fact]
        public void ResolveVisiblePlaybackUT_ClampsFreshFirstFrameBackToActivationStart()
        {
            var traj = new MockTrajectory().WithTimeRange(217.97, 261.41);
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            double visibleUT = GhostPlaybackEngine.ResolveVisiblePlaybackUT(traj, state, 217.98);

            Assert.Equal(217.97, visibleUT, 2);
        }

        /// <summary>A piece that takes over from the one before it is drawn at the present (todo
        /// SEAM-FIRST-FRAME-HELD-BACK); a new ghost, and a later round of a loop, start at their first sample.</summary>
        [Theory]
        [InlineData(true, -1L, 2001.35059)]
        [InlineData(false, -1L, 2001.34)]
        [InlineData(true, 0L, 2001.34)]
        [InlineData(true, 3L, 2001.34)]
        public void ResolveVisiblePlaybackUT_AtAChainSeam_GoesOnAtThePresent(bool takesOver, long loopCycle, double expected)
        {
            var traj = new MockTrajectory().WithTimeRange(2001.34, 9000.0);
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                spawnedAtChainSeam = takesOver,
                loopCycleIndex = loopCycle
            };

            Assert.Equal(expected, GhostPlaybackEngine.ResolveVisiblePlaybackUT(traj, state, 2001.35059), 6);
        }

        /// <summary>Debris that takes over inside its seed bridge was hidden there, so its first drawn frame keeps the
        /// first ordinary sample.</summary>
        [Fact]
        public void ResolveVisiblePlaybackUT_AtAChainSeam_KeepsTheDebrisSeedBridgeRule()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100.0,
                        bodyName = "Kerbin",
                        flags = (byte)TrajectoryPointFlags.StructuralEventSnapshot
                    },
                    new TrajectoryPoint { ut = 100.52, bodyName = "Kerbin", longitude = 48.0 }
                },
            });
            var state = new GhostPlaybackState { deferVisibilityUntilPlaybackSync = true, spawnedAtChainSeam = true };

            Assert.Equal(100.52, GhostPlaybackEngine.ResolveVisiblePlaybackUT(traj, state, 100.538), 3);
        }

        [Fact]
        public void ResolveVisiblePlaybackUT_V13ParentAnchoredDebrisWithBodyFixedPrimary_DoesNotClamp()
        {
            // v13 carve-out: parent-anchored debris with body-fixed primary
            // coverage at the activation UT must NOT have its first visible
            // frame clamped back to activationStartUT. Without this carve-out,
            // the clamp renders the first visible frame at seed UT, then the
            // next frame unclamps and jumps to natural playbackUT --
            // producing the user-visible "ghost slides ~6 m downrange on the
            // first one or two frames" symptom for atmospheric debris.
            // With the carve-out, every visible frame uses natural playbackUT
            // (first frame lands sub-metre past seed, subsequent frames
            // advance smoothly).
            var traj = new MockTrajectory().WithTimeRange(109.74, 121.94);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 109.74,
                endUT = 121.94,
                bodyFixedFrames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 109.74 },
                    new TrajectoryPoint { ut = 110.28 },
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            // playbackUT 109.757 is 0.017s past activationStartUT 109.74 --
            // within the existing clamp window. Pre-carve-out behavior would
            // return 109.74 (clamped); the carve-out returns natural
            // playbackUT 109.757 so the first visible frame matches the
            // ghost's natural-UT pose.
            double visibleUT = GhostPlaybackEngine.ResolveVisiblePlaybackUT(traj, state, 109.757);
            Assert.Equal(109.757, visibleUT, 4);
        }

        [Fact]
        public void ResolveVisiblePlaybackUT_V13ParentAnchoredDebrisWithoutBodyFixedPrimary_StillClamps()
        {
            // Carve-out requires body-fixed primary coverage at the activation
            // UT. Debris without body-fixed primary still gets the default
            // first-frame clamp -- its first frame may need a deterministic
            // seed pose because anchor-local playback depends on live anchor
            // resolution.
            var traj = new MockTrajectory().WithTimeRange(109.74, 121.94);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 109.74,
                endUT = 121.94,
                // No bodyFixedFrames.
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            double visibleUT = GhostPlaybackEngine.ResolveVisiblePlaybackUT(traj, state, 109.757);
            Assert.Equal(109.74, visibleUT, 4);
        }

        [Fact]
        public void ResolveVisiblePlaybackUT_DoesNotRewindLargeLateFirstAppearance()
        {
            var traj = new MockTrajectory().WithTimeRange(217.97, 261.41);
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            double visibleUT = GhostPlaybackEngine.ResolveVisiblePlaybackUT(traj, state, 218.30);

            Assert.Equal(218.30, visibleUT, 2);
        }

        [Fact]
        public void ResolveVisiblePlaybackUT_DoesNotRewindOrdinaryFrameAfterActivation()
        {
            var traj = new MockTrajectory().WithTimeRange(217.97, 261.41);
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            double visibleUT = GhostPlaybackEngine.ResolveVisiblePlaybackUT(traj, state, 218.01);

            Assert.Equal(218.01, visibleUT, 2);
        }

        [Fact]
        public void ResolveVisiblePlaybackUT_DoesNotRewindReshownGhost()
        {
            var traj = new MockTrajectory().WithTimeRange(217.97, 261.41);
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 1
            };

            double visibleUT = GhostPlaybackEngine.ResolveVisiblePlaybackUT(traj, state, 217.98);

            Assert.Equal(217.98, visibleUT, 2);
        }

        [Fact]
        public void ResolveVisiblePlaybackUT_ClampsFreshDebrisSeedBridgeFirstFrameToFirstOrdinarySample()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100.0,
                        bodyName = "Kerbin",
                        flags = (byte)TrajectoryPointFlags.StructuralEventSnapshot
                    },
                    new TrajectoryPoint { ut = 100.52, bodyName = "Kerbin", longitude = 48.0 }
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            double visibleUT = GhostPlaybackEngine.ResolveVisiblePlaybackUT(traj, state, 100.538);

            Assert.Equal(100.52, visibleUT, 3);
        }

        [Fact]
        public void ResolveVisiblePlaybackUT_DoesNotClampSmallDebrisSeedBridge()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100.0,
                        bodyName = "Kerbin",
                        flags = (byte)TrajectoryPointFlags.StructuralEventSnapshot
                    },
                    new TrajectoryPoint { ut = 100.52, bodyName = "Kerbin", longitude = 4.0 }
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            double visibleUT = GhostPlaybackEngine.ResolveVisiblePlaybackUT(traj, state, 100.538);

            Assert.Equal(100.538, visibleUT, 3);
        }

        [Fact]
        public void ResolveVisiblePlaybackUT_DoesNotClampDebrisSeedBridgeAfterClampWindow()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100.0,
                        bodyName = "Kerbin",
                        flags = (byte)TrajectoryPointFlags.StructuralEventSnapshot
                    },
                    new TrajectoryPoint { ut = 100.52, bodyName = "Kerbin", longitude = 48.0 }
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            double visibleUT = GhostPlaybackEngine.ResolveVisiblePlaybackUT(traj, state, 100.56);

            Assert.Equal(100.56, visibleUT, 3);
        }

        [Fact]
        public void ShouldHoldInitialRelativeActivationHidden_FreshRelativeStartWithinWindow_ReturnsTrue()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.True(GhostPlaybackEngine.ShouldHoldInitialRelativeActivationHidden(
                traj, state, 100.04));
        }

        [Fact]
        public void ShouldHoldInitialRelativeActivationHidden_AfterWindowOrAbsolute_ReturnsFalse()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.False(GhostPlaybackEngine.ShouldHoldInitialRelativeActivationHidden(
                traj, state, 100.20));

            TrackSection section = traj.TrackSections[0];
            section.referenceFrame = ReferenceFrame.Absolute;
            traj.TrackSections[0] = section;
            Assert.False(GhostPlaybackEngine.ShouldHoldInitialRelativeActivationHidden(
                traj, state, 100.04));
        }

        [Fact]
        public void ShouldHoldInitialRelativeActivationHidden_V13ParentAnchoredDebrisWithBodyFixedPrimary_ReturnsFalse()
        {
            // v13 carve-out: parent-anchored debris with a body-fixed primary
            // surface covering the activation UT does not need the generic
            // relative-start hide. Without this carve-out, the 0.08 s hide
            // produces ~19 m of velocity-integrated downrange offset at
            // typical debris atmospheric speeds (~190 m/s).
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                bodyFixedFrames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0 },
                    new TrajectoryPoint { ut = 102.5 },
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.False(GhostPlaybackEngine.ShouldHoldInitialRelativeActivationHidden(
                traj, state, 100.04));
        }

        // A probe that came off its ship is drawn from its own samples as debris is, so it shows from
        // the split on; one that loops beside a live vessel still waits for that vessel.
        [Theory]
        [InlineData(2, 0u, false)]
        [InlineData(1, 0u, false)]
        [InlineData(2, 77u, true)]
        public void InitialActivationHide_ControlledChildOnItsOwnSamples(int samples, uint loopAnchor, bool hidden)
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = false;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.LoopAnchorVesselId = loopAnchor;
            var bodyFixed = new List<TrajectoryPoint> { new TrajectoryPoint { ut = 100.0 } };
            if (samples > 1) bodyFixed.Add(new TrajectoryPoint { ut = 100.5 });
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative, startUT = 100.0, endUT = 100.5, bodyFixedFrames = bodyFixed,
            });
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, startUT = 100.5, endUT = 110.0,
                frames = new List<TrajectoryPoint> { new TrajectoryPoint { ut = 100.5 }, new TrajectoryPoint { ut = 110.0 } },
            });
            var state = new GhostPlaybackState { deferVisibilityUntilPlaybackSync = true, appearanceCount = 0 };

            Assert.Equal(hidden, GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.02, out _));
        }

        [Fact]
        public void ShouldHoldInitialRelativeActivationHidden_V13ParentAnchoredDebrisWithoutBodyFixedPrimary_ReturnsTrue()
        {
            // Carve-out requires body-fixed primary coverage at the activation
            // UT. A parent-anchored debris recording whose first section has
            // anchor-local frames only (no body-fixed shadow) still gets the
            // generic relative-start hide because its first frame depends on
            // live anchor resolution.
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.True(GhostPlaybackEngine.ShouldHoldInitialRelativeActivationHidden(
                traj, state, 100.04));
        }

        [Fact]
        public void ShouldHoldInitialRelativeActivationHidden_NonDebrisRelativeStartWithBodyFixed_ReturnsTrue()
        {
            // Carve-out is parent-anchored-debris-only. Non-debris Relative
            // recordings (e.g. loop-anchored tankers, recorded-anchor chains)
            // still need the generic hide -- their first frame may depend on
            // resolving the live anchor pose.
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = false;
            traj.ParentAnchorRecordingId = null;
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                bodyFixedFrames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0 },
                    new TrajectoryPoint { ut = 102.5 },
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.True(GhostPlaybackEngine.ShouldHoldInitialRelativeActivationHidden(
                traj, state, 100.04));
        }

        [Fact]
        public void ShouldHoldInitialDebrisSeedBridgeActivationHidden_LargeParentAnchoredStructuralSeedGap_ReturnsTrueUntilFirstOrdinarySample()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100.0,
                        bodyName = "Kerbin",
                        flags = (byte)TrajectoryPointFlags.StructuralEventSnapshot
                    },
                    new TrajectoryPoint { ut = 100.52, bodyName = "Kerbin", longitude = 48.0 }
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.True(GhostPlaybackEngine.ShouldHoldInitialDebrisSeedBridgeActivationHidden(
                traj, state, 100.25));
            Assert.False(GhostPlaybackEngine.ShouldHoldInitialDebrisSeedBridgeActivationHidden(
                traj, state, 100.52));
            Assert.False(GhostPlaybackEngine.ShouldHoldInitialDebrisSeedBridgeActivationHidden(
                traj, state, 100.53));
        }

        [Fact]
        public void ShouldHoldInitialDebrisSeedBridgeActivationHidden_SmallParentAnchoredStructuralSeedGap_ReturnsFalse()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100.0,
                        bodyName = "Kerbin",
                        flags = (byte)TrajectoryPointFlags.StructuralEventSnapshot
                    },
                    new TrajectoryPoint { ut = 100.52, bodyName = "Kerbin", longitude = 4.0 }
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.False(GhostPlaybackEngine.ShouldHoldInitialDebrisSeedBridgeActivationHidden(
                traj, state, 100.25));
        }

        [Fact]
        public void IsSyntheticSeedBridgeDistance_UsesRelativeLocalDistance()
        {
            var seed = new TrajectoryPoint { latitude = -6.0, longitude = -48.0, altitude = -0.5 };
            var ordinary = new TrajectoryPoint { latitude = 1.0, longitude = -4.0, altitude = -0.8 };

            Assert.True(DebrisRelativePlaybackPolicy.IsSyntheticSeedBridgeDistance(
                seed,
                ordinary,
                20.0));
            Assert.False(DebrisRelativePlaybackPolicy.IsSyntheticSeedBridgeDistance(
                seed,
                ordinary,
                50.0));
        }

        [Fact]
        public void ShouldHoldInitialDebrisSeedBridgeActivationHidden_RequiresParentAnchoredStructuralRelativeSeed()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = null;
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100.0,
                        bodyName = "Kerbin",
                        flags = (byte)TrajectoryPointFlags.StructuralEventSnapshot
                    },
                    new TrajectoryPoint { ut = 100.52, bodyName = "Kerbin", longitude = 48.0 }
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.False(GhostPlaybackEngine.ShouldHoldInitialDebrisSeedBridgeActivationHidden(
                traj, state, 100.25));

            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections[0].frames[0] = new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin" };
            Assert.False(GhostPlaybackEngine.ShouldHoldInitialDebrisSeedBridgeActivationHidden(
                traj, state, 100.25));

            TrackSection section = traj.TrackSections[0];
            section.referenceFrame = ReferenceFrame.Absolute;
            section.frames[0] = new TrajectoryPoint
            {
                ut = 100.0,
                bodyName = "Kerbin",
                flags = (byte)TrajectoryPointFlags.StructuralEventSnapshot
            };
            traj.TrackSections[0] = section;
            Assert.False(GhostPlaybackEngine.ShouldHoldInitialDebrisSeedBridgeActivationHidden(
                traj, state, 100.25));
        }

        [Fact]
        public void ShouldHoldInitialDebrisSeedBridgeActivationHidden_LongSeedBridge_ReturnsFalse()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100.0,
                        bodyName = "Kerbin",
                        flags = (byte)TrajectoryPointFlags.StructuralEventSnapshot
                    },
                    new TrajectoryPoint { ut = 101.50, bodyName = "Kerbin", longitude = 48.0 }
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.False(GhostPlaybackEngine.ShouldHoldInitialDebrisSeedBridgeActivationHidden(
                traj, state, 100.25));
        }

        [Fact]
        public void ShouldHoldInitialActivationHiddenThisFrame_ParentAnchoredDebrisSeedBridge_ReportsDebrisReason()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100.0,
                        bodyName = "Kerbin",
                        flags = (byte)TrajectoryPointFlags.StructuralEventSnapshot
                    },
                    new TrajectoryPoint { ut = 100.52, bodyName = "Kerbin", longitude = 48.0 }
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.True(GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.25, out string reason));
            Assert.Equal("debris-seed-bridge", reason);
        }

        [Fact]
        public void ShouldHoldInitialActivationHiddenThisFrame_DebrisSeedBridgeEnd_AllowsFirstOrdinarySample()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 100.0,
                        bodyName = "Kerbin",
                        flags = (byte)TrajectoryPointFlags.StructuralEventSnapshot
                    },
                    new TrajectoryPoint { ut = 100.52, bodyName = "Kerbin", longitude = 48.0 }
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.False(GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.52, out string reason));
            Assert.Null(reason);
        }

        [Fact]
        public void ShouldHoldInitialAbsoluteBridgeActivationHidden_FreshSeedBridge_ReturnsTrueUntilBridgeEnd()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0,
                endUT = 100.52,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin" }
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.True(GhostPlaybackEngine.ShouldHoldInitialAbsoluteBridgeActivationHidden(
                traj, state, 100.25));
            Assert.False(GhostPlaybackEngine.ShouldHoldInitialAbsoluteBridgeActivationHidden(
                traj, state, 100.53));
        }

        [Fact]
        public void ShouldHoldInitialAbsoluteBridgeActivationHidden_OrdinaryAbsoluteSection_ReturnsFalse()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0,
                endUT = 100.52,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 100.52, bodyName = "Kerbin" }
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.False(GhostPlaybackEngine.ShouldHoldInitialAbsoluteBridgeActivationHidden(
                traj, state, 100.25));
        }

        [Fact]
        public void ShouldHoldInitialAbsoluteToRelativePrimerActivationHidden_HoldsUntilRelativeStart()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0,
                endUT = 100.30,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 100.18, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 100.30, bodyName = "Kerbin" }
                },
            });
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.30,
                endUT = 100.32,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.30, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 100.32, bodyName = "Kerbin" }
                },
            });
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.32,
                endUT = 105.0,
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.True(GhostPlaybackEngine.ShouldHoldInitialAbsoluteToRelativePrimerActivationHidden(
                traj, state, 100.25));
            Assert.True(GhostPlaybackEngine.ShouldHoldInitialAbsoluteToRelativePrimerActivationHidden(
                traj, state, 100.32));
            Assert.False(GhostPlaybackEngine.ShouldHoldInitialAbsoluteToRelativePrimerActivationHidden(
                traj, state, 100.33));

            state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };
            Assert.True(GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.25, out string reason));
            Assert.Equal("absolute-primer-to-relative", reason);
        }

        [Fact]
        public void ShouldHoldInitialAbsoluteToRelativePrimerActivationHidden_LongAbsoluteRun_ReturnsFalse()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0,
                endUT = 101.50,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 101.50, bodyName = "Kerbin" }
                },
            });
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 101.50,
                endUT = 105.0,
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.False(GhostPlaybackEngine.ShouldHoldInitialAbsoluteToRelativePrimerActivationHidden(
                traj, state, 100.25));
        }

        [Fact]
        public void ShouldHoldInitialActivationHiddenThisFrame_HoldsFreshAbsoluteForMinimumFrames()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0,
                endUT = 105.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 100.52, bodyName = "Kerbin" }
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.True(GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.25, out string firstReason));
            Assert.Equal("activation-settle", firstReason);

            Assert.True(GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.26, out string secondReason));
            Assert.Equal("minimum-frames", secondReason);

            Assert.False(GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.27, out string finalReason));
            Assert.Null(finalReason);
        }

        [Fact]
        public void ShouldHoldInitialRelativeActivationHiddenThisFrame_HoldsMinimumFramesAfterUtWindow()
        {
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            Assert.True(GhostPlaybackEngine.ShouldHoldInitialRelativeActivationHiddenThisFrame(
                traj, state, 100.04));
            Assert.True(GhostPlaybackEngine.ShouldHoldInitialRelativeActivationHiddenThisFrame(
                traj, state, 100.20));
            Assert.False(GhostPlaybackEngine.ShouldHoldInitialRelativeActivationHiddenThisFrame(
                traj, state, 100.21));
        }

        // Parametrized by lifecycle ordinal because xUnit InlineData on an internal enum
        // would force this test method to be internal (less-accessible-parameter rule), and
        // xUnit only discovers public methods.
        [Theory]
        [InlineData(true, (int)PendingSpawnLifecycle.StandardEnter, true)]
        [InlineData(true, (int)PendingSpawnLifecycle.LoopEnter, false)]
        [InlineData(true, (int)PendingSpawnLifecycle.OverlapPrimaryEnter, false)]
        [InlineData(true, (int)PendingSpawnLifecycle.None, false)]
        [InlineData(false, (int)PendingSpawnLifecycle.StandardEnter, false)]
        [InlineData(false, (int)PendingSpawnLifecycle.LoopEnter, false)]
        public void ShouldMarkSpawnedAtChainSeam_OnlyStandardEnterWithSeamFlagQualifies(
            bool isChainSeamSuccessor,
            int lifecycleOrdinal,
            bool expected)
        {
            // Pins that the chain-seam fast-path applies ONLY to StandardEnter spawns. Loop
            // reentries (LoopEnter) and overlap-primary spawns (OverlapPrimaryEnter) come from
            // the same recording as the just-completed cycle and have a real fresh first-
            // appearance race the activation-settle hold exists to mask — they must not take
            // the carve-out even if the per-frame flag is still set on the recording.
            var lifecycle = (PendingSpawnLifecycle)lifecycleOrdinal;
            Assert.Equal(expected,
                GhostPlaybackEngine.ShouldMarkSpawnedAtChainSeam(isChainSeamSuccessor, lifecycle));
        }

        [Fact]
        public void ClearLoadedVisualReferences_ResetsSpawnedAtChainSeam()
        {
            // The seam fast-path applies to "this spawn was a seam", not "this state ever
            // started at a seam". A long-lived state that distance-LOD unloads and re-hydrates
            // later must NOT silently skip activation-settle on the rehydration — that rebuild
            // has no predecessor terminal-pose continuity claim. ClearLoadedVisualReferences
            // (invoked from UnloadGhostVisuals) must reset the flag alongside the other
            // initial-hide state machine fields.
            var state = new GhostPlaybackState
            {
                spawnedAtChainSeam = true,
                initialRelativeActivationHiddenPrimed = true,
                initialRelativeActivationHiddenFramesRemaining = 2
            };

            state.ClearLoadedVisualReferences();

            Assert.False(state.spawnedAtChainSeam);
            Assert.False(state.initialRelativeActivationHiddenPrimed);
            Assert.Equal(0, state.initialRelativeActivationHiddenFramesRemaining);
        }

        [Fact]
        public void ShouldHoldInitialActivationHiddenThisFrame_ChainSeamSuccessor_SkipsActivationSettle()
        {
            // A StandardEnter spawn that replaces a same-chain predecessor whose ghost just
            // delivered its terminal pose does not need the activation-settle window. The
            // settle window exists to mask the fresh first-appearance pose pop (visual
            // construction + anchor resolution racing the engine's first positioning call);
            // at a chain seam the predecessor's last pose is by construction continuous with
            // the successor's first pose, so there is no race to suppress. The carve-out
            // must skip BOTH the initial activation-settle prime AND the minimum-frames
            // counter that primes off it, mirroring the v13 carve-out structure.
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0,
                endUT = 105.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 100.52, bodyName = "Kerbin" }
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0,
                spawnedAtChainSeam = true
            };

            // First frame past the absolute-bridge UT window: would normally hit
            // activation-settle, but the chain-seam exempt suppresses it.
            Assert.False(GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.25, out string firstReason));
            Assert.Null(firstReason);

            // Subsequent frames stay visible — without the seam exempt this would emit
            // "minimum-frames" for at least one tick after the prime.
            Assert.False(GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.26, out string secondReason));
            Assert.Null(secondReason);
        }

        [Fact]
        public void ClearLoadedVisualReferences_ResetsSpawnedAtSeatDismount()
        {
            var state = new GhostPlaybackState { spawnedAtSeatDismount = true, heldDismountKerbalPartPid = 7u, heldDismountEvaRecordingId = "jeb" };
            Assert.True(state.SpawnedAtContinuousSeam);
            state.ClearLoadedVisualReferences();
            Assert.False(state.spawnedAtSeatDismount);
            Assert.False(state.SpawnedAtContinuousSeam);
            Assert.Equal(0u, state.heldDismountKerbalPartPid);
            Assert.Null(state.heldDismountEvaRecordingId);
        }

        [Theory]
        [InlineData(false, false, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        public void ShouldHoldInitialActivationHiddenThisFrame_SeatDismountSuccessor_SkipsActivationSettle(
            bool chainSeam, bool seatDismount, bool expectSettle)
        {
            // A seat dismount's EVA ghost continues the kerbal the parent ghost drew in his seat
            // until its end (todo SEAT-DISMOUNT-KERBAL-BLINK-2026-11-24): the same carve-out as a
            // chain seam. Without either the first frame hides for activation-settle.
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 100.0,
                endUT = 105.0,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 100.52, bodyName = "Kerbin" }
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0,
                spawnedAtChainSeam = chainSeam,
                spawnedAtSeatDismount = seatDismount,
            };
            bool hidden = GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.25, out string reason);
            Assert.Equal(expectSettle, hidden);
            Assert.Equal(expectSettle ? "activation-settle" : null, reason);
        }

        [Fact]
        public void ShouldHoldInitialActivationHiddenThisFrame_ChainSeamSuccessorWithinUtWindow_StillHidesForPhysicalReason()
        {
            // Regression guard: the chain-seam exempt must skip ONLY the activation-settle
            // fall-through, not the four UT-window clauses. A successor whose first sample
            // lands inside the relative-start UT window (e.g. a parent-anchored debris
            // segment that opens with a Relative section) still needs the UT hide for its
            // own physical reason — recorded anchor pose vs live parent pose. The seam
            // exemption is about the FRESH-SPAWN race, not the section-frame race.
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                // No bodyFixedFrames -- the v13 carve-out coverage gate fails so the
                // relative-start UT window is the active hide for this trajectory.
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0,
                spawnedAtChainSeam = true
            };

            // Frame at activationStart + 0.04 s is inside the 0.080 s relative-start window.
            Assert.True(GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.04, out string reason));
            Assert.Equal("relative-start", reason);
        }

        [Fact]
        public void ShouldHoldInitialActivationHiddenThisFrame_V13ParentAnchoredDebrisWithBodyFixedPrimary_ReturnsFalse()
        {
            // The v13 carve-out must skip BOTH initial-hide layers for parent-
            // anchored debris with body-fixed primary coverage at the
            // activation UT: the relative-start UT-window hide AND the
            // activation-settle / minimum-frames time-warp fallback. Without
            // covering both, the fallback layer primes a minimum-frames
            // counter that holds the ghost hidden for additional frames
            // during which playback advances and the transform slides
            // forward by one physics-tick of velocity-integrated motion
            // (the "ghost slides 2-3 m in front before settling" symptom
            // that prompted this regression test).
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                bodyFixedFrames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100.0 },
                    new TrajectoryPoint { ut = 102.5 },
                },
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            // No frame is hidden -- including the first frame at the seed UT,
            // the next physics-tick frame, and any subsequent frame. The
            // minimum-frames counter must NOT be primed because there is no
            // anchor-resolution race to mask -- body-fixed primary playback
            // is deterministic at any playback UT.
            Assert.False(GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.00, out string seedReason));
            Assert.Null(seedReason);
            Assert.False(GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.04, out string nextTickReason));
            Assert.Null(nextTickReason);
            Assert.False(GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.20, out string laterReason));
            Assert.Null(laterReason);
        }

        [Fact]
        public void ShouldHoldInitialActivationHiddenThisFrame_V13ParentAnchoredDebrisWithoutBodyFixedPrimary_StillUsesFallback()
        {
            // Debris recording missing body-fixed primary coverage at the
            // activation UT does NOT qualify for the v13 carve-out. The
            // activation-settle / minimum-frames fallback still fires --
            // because without body-fixed primary, the first frame may need
            // to resolve through the anchor-local path which depends on the
            // live parent pose.
            var traj = new MockTrajectory().WithTimeRange(100.0, 110.0);
            traj.IsDebris = true;
            traj.ParentAnchorRecordingId = "parent-rec";
            traj.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100.0,
                endUT = 105.0,
                // No bodyFixedFrames -- the carve-out's coverage gate fails.
            });
            var state = new GhostPlaybackState
            {
                deferVisibilityUntilPlaybackSync = true,
                appearanceCount = 0
            };

            // The relative-start hide is the primary gate while activationLead
            // is within the UT window.
            Assert.True(GhostPlaybackEngine.ShouldHoldInitialActivationHiddenThisFrame(
                traj, state, 100.04, out string reason));
            Assert.Equal("relative-start", reason);
        }

        [Fact]
        public void ResolvePredictedOrbitTailContinuityBlendSeconds_CoversFinalizerGap()
        {
            Assert.Equal(5.0, GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityBlendSeconds(
                lastPointUT: 687.58, segmentStartUT: 690.40), precision: 3);
            Assert.Equal(7.0, GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityBlendSeconds(
                lastPointUT: 100.0, segmentStartUT: 105.0), precision: 3);
            Assert.Equal(10.0, GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityBlendSeconds(
                lastPointUT: 100.0, segmentStartUT: 120.0), precision: 3);
        }

        [Fact]
        public void ResolvePredictedOrbitTailContinuityWeight_EasesFromLastPointToOrbit()
        {
            Assert.Equal(1.0, GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityWeight(
                lastPointUT: 100.0, playbackUT: 100.0, blendSeconds: 10.0), precision: 3);
            Assert.Equal(0.5, GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityWeight(
                lastPointUT: 100.0, playbackUT: 105.0, blendSeconds: 10.0), precision: 3);
            Assert.Equal(0.0, GhostPlaybackEngine.ResolvePredictedOrbitTailContinuityWeight(
                lastPointUT: 100.0, playbackUT: 110.0, blendSeconds: 10.0), precision: 3);
        }

        [Fact]
        public void HasRenderableGhostData_SinglePoint_ReturnsTrue()
        {
            var traj = new MockTrajectory();
            traj.Points.Add(new TrajectoryPoint
            {
                ut = 100,
                latitude = 0,
                longitude = 0,
                altitude = 0,
                bodyName = "Kerbin",
                rotation = Quaternion.identity,
                velocity = Vector3.zero
            });

            Assert.True(GhostPlaybackEngine.HasRenderableGhostData(traj));
        }

        [Fact]
        public void ShouldRenderSuppressedCompanionDebris_OriginOwnedDebris_ReturnsTrue()
        {
            var traj = new MockTrajectory
            {
                RecordingId = "rec_debris",
                IsDebris = true,
                ParentAnchorRecordingId = "rec_origin",
                StartUTOverride = 50.0,
            };
            var marker = new ReFlySessionMarker
            {
                SessionId = "sess_1",
                OriginChildRecordingId = "rec_origin",
                ActiveReFlyRecordingId = "rec_active",
                RewindPointUT = 100.0,
            };

            Assert.True(GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                traj, marker, new TrajectoryPlaybackFlags
                {
                    sessionSuppressedRenderCarveOutEligible = true,
                    recordingId = "rec_debris"
                }));
        }

        [Fact]
        public void ShouldRenderSuppressedCompanionDebris_DebrisStartsAfterRewindPointUT_ReturnsFalse()
        {
            // Repro: re-flying the upper stage (origin = Kerbal X). One of the
            // origin-parented debris recordings was authored AFTER the rewind
            // point (e.g. Kerbal X's own post-probe-separation break-up). That
            // row belongs to the now-replaced timeline, not the kept companion
            // set — it must not enter the render carve-out even though it
            // matches the parent==origin clause.
            var traj = new MockTrajectory
            {
                RecordingId = "rec_postrp_debris",
                IsDebris = true,
                ParentAnchorRecordingId = "rec_origin",
                StartUTOverride = 150.0,
            };
            var marker = new ReFlySessionMarker
            {
                SessionId = "sess_1",
                OriginChildRecordingId = "rec_origin",
                ActiveReFlyRecordingId = "rec_active",
                RewindPointUT = 100.0,
            };

            Assert.False(GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                traj, marker, new TrajectoryPlaybackFlags
                {
                    sessionSuppressedRenderCarveOutEligible = true,
                    recordingId = "rec_postrp_debris"
                }));
        }

        [Fact]
        public void ShouldRenderSuppressedCompanionDebris_DebrisStartsAtRewindPointUT_ReturnsFalse()
        {
            // Strict less-than against marker.RewindPointUT. The marker
            // captures rp.UT directly in RewindInvoker.AtomicMarkerWrite,
            // so the boundary is exact — no post-load Δ drift. Debris with
            // StartUT == RP.UT is hidden: if a Breakup BP itself sits at
            // the rewind point, the new flight is the canonical author of
            // any events at that moment.
            var traj = new MockTrajectory
            {
                RecordingId = "rec_at_rp_debris",
                IsDebris = true,
                ParentAnchorRecordingId = "rec_origin",
                StartUTOverride = 100.0,
            };
            var marker = new ReFlySessionMarker
            {
                SessionId = "sess_1",
                OriginChildRecordingId = "rec_origin",
                ActiveReFlyRecordingId = "rec_active",
                RewindPointUT = 100.0,
            };

            Assert.False(GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                traj, marker, new TrajectoryPlaybackFlags
                {
                    sessionSuppressedRenderCarveOutEligible = true,
                    recordingId = "rec_at_rp_debris"
                }));
        }

        [Fact]
        public void ShouldRenderSuppressedCompanionDebris_RealisticMarkerShape_HidesDebrisInDriftWindow()
        {
            // Realistic production shape: marker carries BOTH RewindPointUT
            // (= rp.UT, exact) and InvokedUT (= post-load SafeNow(), drifted
            // above RP.UT by a sub-second-to-multi-second Δ). A debris row
            // authored in the original timeline between RP.UT and the
            // drifted InvokedUT must be hidden by the gate. This pins the
            // exact bug the PR fixes — a future refactor that accidentally
            // restored the InvokedUT predicate would still satisfy the
            // single-field tests above (StartUT 150 sits above both UTs),
            // but would fail here.
            var traj = new MockTrajectory
            {
                RecordingId = "rec_in_drift_window",
                IsDebris = true,
                ParentAnchorRecordingId = "rec_origin",
                StartUTOverride = 100.5,
            };
            var marker = new ReFlySessionMarker
            {
                SessionId = "sess_1",
                OriginChildRecordingId = "rec_origin",
                ActiveReFlyRecordingId = "rec_active",
                RewindPointUT = 100.0,
                InvokedUT = 101.5,
            };

            Assert.False(GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                traj, marker, new TrajectoryPlaybackFlags
                {
                    sessionSuppressedRenderCarveOutEligible = true,
                    recordingId = "rec_in_drift_window"
                }));
        }

        [Fact]
        public void ShouldRenderSuppressedCompanionDebris_IsUnaffectedByDriftedInvokedUT()
        {
            // Regression guard: the gate is now sourced from RewindPointUT,
            // not InvokedUT. A post-load InvokedUT that drifted above RP.UT
            // (the pre-fix shape) must NOT cause an at-RP debris row to leak
            // through the carve-out. Setting only the (drifted) InvokedUT
            // leaves RewindPointUT at its NaN default; the strict `> 0.0`
            // sentinel check rejects NaN and the row is hidden.
            var traj = new MockTrajectory
            {
                RecordingId = "rec_at_rp_debris",
                IsDebris = true,
                ParentAnchorRecordingId = "rec_origin",
                StartUTOverride = 37.20,
            };
            var marker = new ReFlySessionMarker
            {
                SessionId = "sess_1",
                OriginChildRecordingId = "rec_origin",
                ActiveReFlyRecordingId = "rec_active",
                InvokedUT = 37.95,
                // RewindPointUT intentionally left at NaN default.
            };

            Assert.False(GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                traj, marker, new TrajectoryPlaybackFlags
                {
                    sessionSuppressedRenderCarveOutEligible = true,
                    recordingId = "rec_at_rp_debris"
                }));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(-1.0)]
        [InlineData(double.NaN)]
        public void ShouldRenderSuppressedCompanionDebris_UnsetOrNonPositiveRewindPointUT_ReturnsFalse(
            double rewindPointUT)
        {
            // Defensive: a non-positive (or NaN) marker.RewindPointUT
            // (legacy marker without the persisted field, or any other
            // unset sentinel) collapses to the pre-PR-858 default of
            // "hide the suppressed debris", since we have no trustworthy
            // rewind-point UT to separate kept history from replaced
            // future. NaN > 0.0 is false in C#, so the gate's single
            // `> 0.0` check handles both 0.0/negative and NaN.
            var traj = new MockTrajectory
            {
                RecordingId = "rec_debris",
                IsDebris = true,
                ParentAnchorRecordingId = "rec_origin",
                StartUTOverride = 50.0,
            };
            var marker = new ReFlySessionMarker
            {
                SessionId = "sess_1",
                OriginChildRecordingId = "rec_origin",
                ActiveReFlyRecordingId = "rec_active",
                RewindPointUT = rewindPointUT,
            };

            Assert.False(GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                traj, marker, new TrajectoryPlaybackFlags
                {
                    sessionSuppressedRenderCarveOutEligible = true,
                    recordingId = "rec_debris"
                }));
        }

        [Fact]
        public void ShouldRenderSuppressedCompanionDebris_FlagNotAllowed_ReturnsFalse()
        {
            var traj = new MockTrajectory
            {
                RecordingId = "rec_debris",
                IsDebris = true,
                ParentAnchorRecordingId = "rec_origin"
            };
            var marker = new ReFlySessionMarker
            {
                SessionId = "sess_1",
                OriginChildRecordingId = "rec_origin",
                ActiveReFlyRecordingId = "rec_active"
            };

            Assert.False(GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                traj, marker, new TrajectoryPlaybackFlags
                {
                    sessionSuppressedRenderCarveOutEligible = false,
                    recordingId = "rec_debris"
                }));
        }

        [Fact]
        public void ShouldRenderSuppressedCompanionDebris_NonDebris_ReturnsFalse()
        {
            var traj = new MockTrajectory
            {
                RecordingId = "rec_origin",
                IsDebris = false,
                ParentAnchorRecordingId = "rec_origin"
            };
            var marker = new ReFlySessionMarker
            {
                OriginChildRecordingId = "rec_origin",
                ActiveReFlyRecordingId = "rec_active"
            };

            Assert.False(GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                traj, marker, new TrajectoryPlaybackFlags
                {
                    sessionSuppressedRenderCarveOutEligible = true,
                    recordingId = "rec_origin"
                }));
        }

        [Theory]
        [InlineData("rec_other", "rec_debris")]
        [InlineData("rec_origin", "rec_origin")]
        [InlineData("rec_origin", "rec_active")]
        [InlineData("rec_origin", null)]
        public void ShouldRenderSuppressedCompanionDebris_RejectsNonCompanionCases(
            string parentRecordingId,
            string recordingId)
        {
            var traj = new MockTrajectory
            {
                RecordingId = recordingId,
                IsDebris = true,
                ParentAnchorRecordingId = parentRecordingId
            };
            var marker = new ReFlySessionMarker
            {
                OriginChildRecordingId = "rec_origin",
                ActiveReFlyRecordingId = "rec_active"
            };

            Assert.False(GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                traj, marker, new TrajectoryPlaybackFlags
                {
                    sessionSuppressedRenderCarveOutEligible = true,
                    recordingId = recordingId
                }));
        }

        [Fact]
        public void ShouldRenderSuppressedCompanionDebris_FlagRecordingIdMismatch_ReturnsFalse()
        {
            var traj = new MockTrajectory
            {
                RecordingId = "rec_debris",
                IsDebris = true,
                ParentAnchorRecordingId = "rec_origin"
            };
            var marker = new ReFlySessionMarker
            {
                OriginChildRecordingId = "rec_origin",
                ActiveReFlyRecordingId = "rec_active"
            };

            Assert.False(GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                traj, marker, new TrajectoryPlaybackFlags
                {
                    sessionSuppressedRenderCarveOutEligible = true,
                    recordingId = "rec_other"
                }));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void ShouldRenderSuppressedCompanionDebris_MissingTrajectoryId_ReturnsFalse(
            string trajectoryRecordingId)
        {
            var traj = new MockTrajectory
            {
                RecordingId = trajectoryRecordingId,
                IsDebris = true,
                ParentAnchorRecordingId = "rec_origin"
            };
            var marker = new ReFlySessionMarker
            {
                OriginChildRecordingId = "rec_origin",
                ActiveReFlyRecordingId = "rec_active"
            };

            Assert.False(GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                traj, marker, new TrajectoryPlaybackFlags
                {
                    sessionSuppressedRenderCarveOutEligible = true,
                    recordingId = "rec_debris"
                }));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void ShouldRenderSuppressedCompanionDebris_MissingOriginId_ReturnsFalse(
            string originRecordingId)
        {
            var traj = new MockTrajectory
            {
                RecordingId = "rec_debris",
                IsDebris = true,
                ParentAnchorRecordingId = "rec_origin"
            };
            var marker = new ReFlySessionMarker
            {
                OriginChildRecordingId = originRecordingId,
                ActiveReFlyRecordingId = "rec_active"
            };

            Assert.False(GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                traj, marker, new TrajectoryPlaybackFlags
                {
                    sessionSuppressedRenderCarveOutEligible = true,
                    recordingId = "rec_debris"
                }));
        }

        [Fact]
        public void ShouldRenderSuppressedCompanionDebris_NullTrajectory_ReturnsFalse()
        {
            Assert.False(GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                null, new ReFlySessionMarker
                {
                    OriginChildRecordingId = "rec_origin",
                    ActiveReFlyRecordingId = "rec_active"
                }, new TrajectoryPlaybackFlags
                {
                    sessionSuppressedRenderCarveOutEligible = true,
                    recordingId = "rec_debris"
                }));
        }

        [Fact]
        public void ShouldRenderSuppressedCompanionDebris_NullMarker_ReturnsFalse()
        {
            var traj = new MockTrajectory
            {
                RecordingId = "rec_debris",
                IsDebris = true,
                ParentAnchorRecordingId = "rec_origin"
            };

            Assert.False(GhostPlaybackEngine.ShouldRenderSuppressedCompanionDebris(
                traj, null, new TrajectoryPlaybackFlags
                {
                    sessionSuppressedRenderCarveOutEligible = true,
                    recordingId = "rec_debris"
                }));
        }

        [Fact]
        public void LogSessionSuppressedCompanionDebrisRenderAllowed_EmitsDecisionFields()
        {
            // StartUT / RewindPointUT use exact-representable doubles so
            // the "R" round-trip format on the log line produces stable
            // string output across .NET versions and CPU architectures.
            // 25.5 and 37.25 have power-of-two denominators and round-trip
            // bit-for-bit; values like 25.86 / 37.20 would surface their
            // IEEE 754 noise and make the assertion flaky.
            var traj = new MockTrajectory
            {
                RecordingId = "debris",
                IsDebris = true,
                ParentAnchorRecordingId = "origin",
                StartUTOverride = 25.5,
            };
            var marker = new ReFlySessionMarker
            {
                SessionId = "sess_1",
                OriginChildRecordingId = "origin",
                ActiveReFlyRecordingId = "active",
                RewindPointUT = 37.25,
            };

            logLines.Clear();
            GhostPlaybackEngine.LogSessionSuppressedCompanionDebrisRenderAllowed(
                3, traj, marker);

            Assert.Contains(logLines, l =>
                l.Contains("[Engine]")
                && l.Contains("session-suppressed-companion-debris: render allowed")
                && l.Contains("recording=#3")
                && l.Contains("recId=debris")
                && l.Contains("parentRecId=origin")
                && l.Contains("originRecId=origin")
                && l.Contains("activeReFlyRecId=active")
                && l.Contains("startUT=25.5")
                && l.Contains("rewindPointUT=37.25")
                && l.Contains("sess=sess_1"));
        }

        [Fact]
        public void LogSessionSuppressedCompanionDebrisRenderAllowed_NaNRewindPointUT_RendersSentinel()
        {
            // Legacy markers without the persisted rewindPointUT load as NaN.
            // The log line surfaces the sentinel rather than formatting NaN
            // as a numeric so future repros can see a missing RP cutoff
            // unambiguously.
            var traj = new MockTrajectory
            {
                RecordingId = "debris",
                IsDebris = true,
                ParentAnchorRecordingId = "origin",
                StartUTOverride = 25.86,
            };
            var marker = new ReFlySessionMarker
            {
                SessionId = "sess_1",
                OriginChildRecordingId = "origin",
                ActiveReFlyRecordingId = "active",
                // RewindPointUT left at NaN default.
            };

            logLines.Clear();
            GhostPlaybackEngine.LogSessionSuppressedCompanionDebrisRenderAllowed(
                3, traj, marker);

            Assert.Contains(logLines, l =>
                l.Contains("session-suppressed-companion-debris: render allowed")
                && l.Contains("rewindPointUT=<nan>"));
        }

        [Theory]
        [InlineData(MergeState.Immutable, true)]
        [InlineData(MergeState.CommittedProvisional, true)]
        [InlineData(MergeState.NotCommitted, false)]
        public void RecordingEligibleForSessionSuppressedRenderCarveOut_HonorsMergeState(
            MergeState mergeState,
            bool expected)
        {
            var rec = new Recording
            {
                RecordingId = "rec_debris",
                MergeState = mergeState
            };

            Assert.Equal(expected,
                ParsekFlight.RecordingEligibleForSessionSuppressedRenderCarveOut(rec));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void RecordingEligibleForSessionSuppressedRenderCarveOut_MissingRecordingId_ReturnsFalse(
            string recordingId)
        {
            var rec = new Recording
            {
                RecordingId = recordingId,
                MergeState = MergeState.Immutable
            };

            Assert.False(ParsekFlight.RecordingEligibleForSessionSuppressedRenderCarveOut(rec));
        }

        [Fact]
        public void CachePlaybackDistances_CachesSeparateActiveVesselAndRenderDistances()
        {
            var state = new GhostPlaybackState
            {
                lastDistance = 1.0,
                lastRenderDistance = 2.0
            };

            GhostPlaybackEngine.CachePlaybackDistances(state, 18600.0, 50.0);

            Assert.Equal(18600.0, state.lastDistance);
            Assert.Equal(50.0, state.lastRenderDistance);
        }

        #endregion

        // ===================================================================
        // DestroyAllGhosts — cannot be tested outside Unity
        // (DestroyGhostResources calls UnityEngine.Object.Destroy which
        // is an ECall and unavailable in the test runner). Tested via
        // in-game KSP.log validation instead.
        // ===================================================================

        #region DestroyAllGhosts_StateOnly

        // These tests verify pre-conditions of DestroyAllGhosts without
        // actually calling it (which would trigger Unity ECall).

        #endregion

        // ===================================================================
        // Engine creation logging
        // ===================================================================

        #region EngineCreation

        [Fact]
        public void Constructor_LogsCreation()
        {
            logLines.Clear();
            var engine = new GhostPlaybackEngine(null);
            Assert.Contains(logLines, l => l.Contains("[Engine]") && l.Contains("GhostPlaybackEngine created"));
        }

        #endregion

        // ===================================================================
        // Interface isolation — engine methods accept MockTrajectory
        // ===================================================================

        #region InterfaceIsolation

        #endregion

        // ===================================================================
        // UpdatePlayback early-exit guards
        // NOTE: UpdatePlayback internally references GhostPlaybackLogic methods
        // that use FrameContext with Vector3d (KSP struct). The FrameContext
        // default constructor triggers ECall in the test runner, so we cannot
        // call UpdatePlayback directly. The guard logic is tested via the
        // pure static methods it delegates to (ShouldLoopPlayback, etc.).
        // ===================================================================

        #region UpdatePlaybackGuards

        // Guard behavior that requires UpdatePlayback is covered by the in-game
        // ReFlyPostLoadSettle_GhostMeshHiddenDuringWindow test. Headless xUnit
        // cannot call UpdatePlayback because GhostRenderTrace reads Unity Time.

        #endregion

        // ===================================================================
        // Constants sanity checks
        // ===================================================================

        #region Constants

        [Fact]
        public void MaxOverlapGhostsPerRecording_IsReasonable()
        {
            Assert.True(GhostPlayback.MaxOverlapGhostsPerRecording > 0);
            Assert.True(GhostPlayback.MaxOverlapGhostsPerRecording <= 20);
        }

        [Fact]
        public void OverlapExplosionHoldSeconds_IsPositive()
        {
            Assert.True(GhostPlayback.OverlapExplosionHoldSeconds > 0);
        }

        #endregion

        // ===================================================================
        // TryGetOverlapGhosts
        // ===================================================================

        #region TryGetOverlapGhosts

        [Fact]
        public void TryGetOverlapGhosts_NoOverlaps_ReturnsFalse()
        {
            var engine = new GhostPlaybackEngine(null);
            List<GhostPlaybackState> overlaps;
            Assert.False(engine.TryGetOverlapGhosts(0, out overlaps));
        }

        [Fact]
        public void TryGetOverlapGhosts_WithOverlaps_ReturnsList()
        {
            var engine = new GhostPlaybackEngine(null);
            var list = new List<GhostPlaybackState> { new GhostPlaybackState() };
            engine.overlapGhosts[0] = list;

            List<GhostPlaybackState> overlaps;
            Assert.True(engine.TryGetOverlapGhosts(0, out overlaps));
            Assert.Same(list, overlaps);
        }

        #endregion

        // ===================================================================
        // Dispose — calls DestroyAllGhosts which uses Unity ECall.
        // Cannot be tested outside Unity. Tested via in-game validation.
        // ===================================================================

        #region Dispose

        [Fact]
        public void Dispose_EmptyEngine_NoError()
        {
            // Dispose on an engine with no ghosts should work even outside Unity
            // because DestroyGhostResources is never called when ghostStates is empty
            var engine = new GhostPlaybackEngine(null);
            logLines.Clear();
            engine.Dispose();
            Assert.Contains(logLines, l => l.Contains("GhostPlaybackEngine disposed"));
        }

        #endregion

        // ===================================================================
        // TryResolveUnitMemberPlaybackUT — Mission loop-unit watch-sync resolver.
        // Watch entry must sync a watched member's ghost visuals at the unit's
        // shared span loopUT, NOT the raw Planetarium UT, or ApplyPartEvents
        // (monotonic) replays staging/decouple events past the member's window
        // end and leaves only the never-jettisoned parts visible.
        // ===================================================================

        #region TryResolveUnitMemberPlaybackUT

        private static GhostPlaybackLogic.LoopUnitSet BuildSingleMemberUnit(
            int memberIndex, double spanStartUT, double spanEndUT, double cadenceSeconds,
            double phaseAnchorUT)
        {
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: memberIndex,
                memberIndices: new[] { memberIndex },
                spanStartUT: spanStartUT,
                spanEndUT: spanEndUT,
                cadenceSeconds: cadenceSeconds,
                phaseAnchorUT: phaseAnchorUT);
            var unitsByOwner = new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { memberIndex, unit } };
            var ownerByIndex = new Dictionary<int, int> { { memberIndex, memberIndex } };
            return new GhostPlaybackLogic.LoopUnitSet(unitsByOwner, ownerByIndex);
        }

        [Fact]
        public void TryResolveUnitMemberPlaybackUT_Member_ReturnsSpanLoopUT_NotRawUT()
        {
            // Mission span [1000, 1100], cadence == span (100s). The raw UT is well past spanEnd
            // (after several loop cycles): the resolver must fold it back onto the span clock so
            // watch sync replays only the events up to the in-span loopUT, matching the live ghost.
            var engine = new GhostPlaybackEngine(null);
            engine.SetLoopUnits(BuildSingleMemberUnit(
                memberIndex: 0, spanStartUT: 1000.0, spanEndUT: 1100.0,
                cadenceSeconds: 100.0, phaseAnchorUT: 1000.0));

            // rawUT 3520: elapsed 2520 over cadence 100 => cycle 25, phaseInCycle 20 => loopUT 1020.
            // Member window == span (cadence == span -> no self-overlap, single span-clock instance).
            bool resolved = engine.TryResolveUnitMemberPlaybackUT(
                0, currentUT: 3520.0, memberStartUT: 1000.0, memberEndUT: 1100.0, out double loopUT);

            Assert.True(resolved);
            Assert.Equal(1020.0, loopUT, 6);
            Assert.True(loopUT >= 1000.0 && loopUT <= 1100.0);
            Assert.NotEqual(3520.0, loopUT);
        }

        [Fact]
        public void TryResolveUnitMemberPlaybackUT_NonMember_ReturnsFalse_AndRawUT()
        {
            // A different index is not a unit member: behavior is identical to today (false + raw UT).
            var engine = new GhostPlaybackEngine(null);
            engine.SetLoopUnits(BuildSingleMemberUnit(
                memberIndex: 0, spanStartUT: 1000.0, spanEndUT: 1100.0,
                cadenceSeconds: 100.0, phaseAnchorUT: 1000.0));

            bool resolved = engine.TryResolveUnitMemberPlaybackUT(
                7, currentUT: 3520.0, memberStartUT: 1000.0, memberEndUT: 1100.0, out double loopUT);

            Assert.False(resolved);
            Assert.Equal(3520.0, loopUT, 6);
        }

        [Fact]
        public void TryResolveUnitMemberPlaybackUT_NoUnits_ReturnsFalse_AndRawUT()
        {
            // No looping mission => LoopUnitSet.Empty => resolver is inert (false + raw UT).
            var engine = new GhostPlaybackEngine(null);

            bool resolved = engine.TryResolveUnitMemberPlaybackUT(
                0, currentUT: 3520.0, memberStartUT: 1000.0, memberEndUT: 1100.0, out double loopUT);

            Assert.False(resolved);
            Assert.Equal(3520.0, loopUT, 6);
        }

        [Fact]
        public void TryResolveUnitMemberPlaybackUT_BeforeSpanStart_ReturnsFalse_AndRawUT()
        {
            // Span clock unresolved (currentUT before phase anchor): fall back to raw UT so the
            // caller keeps its existing fallback path.
            var engine = new GhostPlaybackEngine(null);
            engine.SetLoopUnits(BuildSingleMemberUnit(
                memberIndex: 0, spanStartUT: 1000.0, spanEndUT: 1100.0,
                cadenceSeconds: 100.0, phaseAnchorUT: 1000.0));

            bool resolved = engine.TryResolveUnitMemberPlaybackUT(
                0, currentUT: 500.0, memberStartUT: 1000.0, memberEndUT: 1100.0, out double loopUT);

            Assert.False(resolved);
            Assert.Equal(500.0, loopUT, 6);
        }

        // catches: FW-31 (todo FAR-WATCH-MISSION-COPY-WATCH-EXITS), the far watch reading a mission
        // that waits for its next launch as a flying copy: between launches the span clock is
        // pinned at the span end, the last member's own end UT, so only the tail flag tells the
        // wait apart from a copy at its last instant.
        [Fact]
        public void TryResolveUnitMemberPlaybackUT_InterCycleWait_ReportsBetweenLaunches()
        {
            // FW-31's shape: a 9 s mission looped every 490 s.
            var engine = new GhostPlaybackEngine(null);
            engine.SetLoopUnits(BuildSingleMemberUnit(
                memberIndex: 0, spanStartUT: 1000.0, spanEndUT: 1009.0,
                cadenceSeconds: 490.0, phaseAnchorUT: 1000.0));

            bool resolved = engine.TryResolveUnitMemberPlaybackUT(
                0, currentUT: 1100.0, memberStartUT: 1000.0, memberEndUT: 1009.0,
                out double loopUT, out bool betweenLaunches);

            Assert.True(resolved);
            Assert.True(betweenLaunches);
            Assert.Equal(1009.0, loopUT, 6);
            Assert.False(FarWatchGapDecisions.IsCopyFlying(loopUT, 1000.0, 1009.0, betweenLaunches));
        }

        [Fact]
        public void TryResolveUnitMemberPlaybackUT_InsideTheSpan_IsNotBetweenLaunches()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.SetLoopUnits(BuildSingleMemberUnit(
                memberIndex: 0, spanStartUT: 1000.0, spanEndUT: 1009.0,
                cadenceSeconds: 490.0, phaseAnchorUT: 1000.0));

            // Second cycle, 4 s after its launch at 1490.
            bool resolved = engine.TryResolveUnitMemberPlaybackUT(
                0, currentUT: 1494.0, memberStartUT: 1000.0, memberEndUT: 1009.0,
                out double loopUT, out bool betweenLaunches);

            Assert.True(resolved);
            Assert.False(betweenLaunches);
            Assert.Equal(1004.0, loopUT, 6);
            Assert.True(FarWatchGapDecisions.IsCopyFlying(loopUT, 1000.0, 1009.0, betweenLaunches));
        }

        [Fact]
        public void TryResolveUnitMemberPlaybackUT_NonMember_IsNotBetweenLaunches()
        {
            var engine = new GhostPlaybackEngine(null);
            engine.SetLoopUnits(BuildSingleMemberUnit(
                memberIndex: 0, spanStartUT: 1000.0, spanEndUT: 1009.0,
                cadenceSeconds: 490.0, phaseAnchorUT: 1000.0));

            bool resolved = engine.TryResolveUnitMemberPlaybackUT(
                3, currentUT: 1100.0, memberStartUT: 1000.0, memberEndUT: 1009.0,
                out double loopUT, out bool betweenLaunches);

            Assert.False(resolved);
            Assert.False(betweenLaunches);
            Assert.Equal(1100.0, loopUT, 6);
        }

        [Fact]
        public void TryResolveUnitMemberPlaybackUT_SelfOverlap_ReturnsNewestInstanceMemberUT()
        {
            // Mission span [1000, 1300] (span 300). Overlap cadence 60 < span => self-overlap.
            // Member window == the full span here. Newest-instance member UT: with anchor 1000,
            // scheduleStart = 1000 + (1000 - 1000) = 1000, duration 300, cadence 60. At rawUT 1250:
            // GetActiveCycles -> lastCycle = floor((1250-1000)/60) = 4; cycleStart = 1000 + 4*60 = 1240;
            // phase = 1250 - 1240 = 10 => playbackUT = memberStart 1000 + 10 = 1010.
            var engine = new GhostPlaybackEngine(null);
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0,
                memberIndices: new[] { 0 },
                spanStartUT: 1000.0,
                spanEndUT: 1300.0,
                cadenceSeconds: 300.0,        // span-clock cadence (raised to span)
                phaseAnchorUT: 1000.0,
                overlapCadenceSeconds: 60.0); // true period < span -> overlap
            engine.SetLoopUnits(new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } },
                new Dictionary<int, int> { { 0, 0 } }));

            bool resolved = engine.TryResolveUnitMemberPlaybackUT(
                0, currentUT: 1250.0, memberStartUT: 1000.0, memberEndUT: 1300.0, out double loopUT);

            Assert.True(resolved);
            Assert.Equal(1010.0, loopUT, 6); // newest instance, NOT the span-clock single-instance UT
        }

        // Launches at 1000 + 60 k, each 300 s long. A copy in flight keeps its own clock across the
        // next launch (the far watch reads it on the physics tick the launch is due on, before the
        // engine has moved the slot on); without one the newest copy answers, as before.
        [Theory]
        [InlineData(1239.9, 3, 1059.9)]
        [InlineData(1240.0, 3, 1060.0)] // copy 4 launches: copy 3 does not jump back to the start
        [InlineData(1241.0, 3, 1061.0)]
        [InlineData(1241.0, 0, 1241.0)]
        [InlineData(1241.0, -1, 1001.0)]
        [InlineData(1239.9, 4, 1059.9)] // not launched yet
        [InlineData(1301.0, 0, 1001.0)] // ended
        [InlineData(1300.0, 0, 1300.0)] // its last instant
        public void TryResolveUnitMemberPlaybackUT_SelfOverlap_ACopyInFlightReadsItsOwnClock(
            double ut, long cycle, double expected)
        {
            var engine = new GhostPlaybackEngine(null);
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: 300.0, phaseAnchorUT: 1000.0, overlapCadenceSeconds: 60.0);
            engine.SetLoopUnits(new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { 0, unit } },
                new Dictionary<int, int> { { 0, 0 } }));

            Assert.True(engine.TryResolveUnitMemberPlaybackUT(
                0, ut, 1000.0, 1300.0, cycle, out double loopUT, out bool betweenLaunches));
            Assert.Equal(expected, loopUT, 6);
            Assert.False(betweenLaunches);
        }

        // --- Per-loop LAUNCH ALIGNMENT watch<->render clock parity (borrow-at-launch / repay-at-SOI-exit) -
        // The watch-camera UT resolver (TryResolveUnitMemberPlaybackUT) feeds
        // WatchModeController.ResolveWatchPlaybackUT -> EnsureGhostVisualsLoadedForWatch and MUST
        // resolve the SAME loopUT the engine renders the member at (DecideUnitMemberRender) and the TS
        // sampler reads (ResolveTrackingStationSampleUT). It forwards the launch-alignment args (T_sid +
        // engaged flag + SOI-exit UT) so its borrow-at-launch / repay-at-SOI-exit clock is byte-identical to
        // the render/TS surface (the early launch, the SOI-exit dwell, and the post-SOI baseline timeline).

        // Launch-alignment fixture matching LaunchHoldClockTests: span [0,1000], cadence 2000 (slack 1000),
        // phaseAnchor 300, T_sid 700, SOI exit 600 => delta_N steps 300, 200, 100, ...
        private const double LhS0 = 0.0, LhS1 = 1000.0, LhCad = 2000.0, LhAnchor = 300.0, LhTsid = 700.0, LhSoi = 600.0;

        private static GhostPlaybackLogic.LoopUnitSet BuildLaunchHoldUnit(int memberIndex)
        {
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: memberIndex,
                memberIndices: new[] { memberIndex },
                spanStartUT: LhS0,
                spanEndUT: LhS1,
                cadenceSeconds: LhCad,
                phaseAnchorUT: LhAnchor,
                overlapCadenceSeconds: LhCad, // == span-clock cadence (no self-overlap)
                memberWindows: null,
                relaunchSchedule: null,
                reaimPlan: null,
                reaimSchedule: null,
                loiterCuts: null,
                arrivalHoldSeconds: 0.0,
                arrivalHoldAtUT: double.NaN,
                arrivalAlignPeriodSeconds: double.NaN,
                arrivalAmberReason: null,
                launchBodyRotationPeriodSeconds: LhTsid,
                launchHoldEngaged: true,
                recordedSoiExitUT: LhSoi);
            return new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { { memberIndex, unit } },
                new Dictionary<int, int> { { memberIndex, memberIndex } });
        }

        [Fact]
        public void TryResolveUnitMemberPlaybackUT_LaunchAlignment_EarlyLaunch_MatchesTsAtSpanStart()
        {
            // currentUT 2100: instance 1's early launch (region B, L_1 - delta_1 = 2300 - 200). The watch
            // resolver must return loopUT == spanStart (just launched, ON the pad - no pad absence), matching
            // the render/TS surface.
            var engine = new GhostPlaybackEngine(null);
            engine.SetLoopUnits(BuildLaunchHoldUnit(0));

            bool resolved = engine.TryResolveUnitMemberPlaybackUT(
                0, currentUT: 2100.0, memberStartUT: LhS0, memberEndUT: LhS1, out double watchUT);

            Assert.True(resolved);
            Assert.Equal(LhS0, watchUT, 3);

            // Parity with the TS sampler surface (same currentUT, same unit): rendered, not hidden.
            double tsUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                0, LhS0, LhS1, 2100.0, BuildLaunchHoldUnit(0), out bool tsHidden);
            Assert.False(tsHidden);
            Assert.Equal(tsUT, watchUT, 3);
        }

        [Fact]
        public void TryResolveUnitMemberPlaybackUT_LaunchAlignment_PostSoi_MatchesTsAndBaseline()
        {
            // currentUT 3000: region A of cycle 1, past the SOI-exit repay hold. The watch resolver returns
            // the post-SOI loopUT, which equals the baseline (the repay nets to zero), matching the TS surface.
            var engine = new GhostPlaybackEngine(null);
            engine.SetLoopUnits(BuildLaunchHoldUnit(0));

            bool resolved = engine.TryResolveUnitMemberPlaybackUT(
                0, currentUT: 3000.0, memberStartUT: LhS0, memberEndUT: LhS1, out double watchUT);

            Assert.True(resolved);

            double tsUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                0, LhS0, LhS1, 3000.0, BuildLaunchHoldUnit(0), out bool tsHidden);
            Assert.False(tsHidden);
            Assert.Equal(tsUT, watchUT, 3);

            // Post-SOI == baseline (not-engaged) at the same currentUT.
            GhostPlaybackLogic.TryComputeSpanLoopUT(
                3000.0, LhAnchor, LhS0, LhS1, LhCad, out double baselineUT, out long _, out bool _);
            Assert.Equal(baselineUT, watchUT, 3);
        }

        [Fact]
        public void TryResolveUnitMemberPlaybackUT_LaunchAlignment_NeverAbsentBelowSpan()
        {
            // There is NO pad absence under borrow-repay: sweep across cycles and assert the watch resolver
            // always resolves an in-span loopUT (>= spanStart), never below the span.
            //
            // The resolved COUNT is asserted too. The in-span bound sits inside if (resolved), so a
            // resolver that stopped resolving at every swept UT - the same inert-resolver state the
            // NoUnits / BeforeSpanStart siblings model as real - would run the loop body zero times
            // and leave this cell green: "never absent" and "never resolved" were indistinguishable.
            var engine = new GhostPlaybackEngine(null);
            engine.SetLoopUnits(BuildLaunchHoldUnit(0));
            int swept = 0, resolvedCount = 0;
            for (double t = LhAnchor; t <= LhAnchor + 4.0 * LhCad; t += 23.0)
            {
                swept++;
                bool resolved = engine.TryResolveUnitMemberPlaybackUT(
                    0, currentUT: t, memberStartUT: LhS0, memberEndUT: LhS1, out double watchUT);
                if (resolved)
                {
                    resolvedCount++;
                    Assert.True(watchUT >= LhS0 - 1e-6, $"t={t} watchUT {watchUT} below spanStart (pad absence)");
                }
            }
            Assert.True(swept > 0, "the sweep must visit at least one currentUT");
            Assert.Equal(swept, resolvedCount);
        }

        #endregion
    }
}
