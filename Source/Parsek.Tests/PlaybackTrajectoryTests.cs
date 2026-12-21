using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class PlaybackTrajectoryTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public PlaybackTrajectoryTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        // ===================================================================
        // IPlaybackTrajectory conformance: Recording implements interface
        // ===================================================================

        #region RecordingConformance

        [Fact]
        public void Recording_PointsProperty_ReturnsSameList()
        {
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint { ut = 100 });
            IPlaybackTrajectory traj = rec;
            Assert.Same(rec.Points, traj.Points);
            Assert.Single(traj.Points);
        }

        [Fact]
        public void Recording_OrbitSegmentsProperty_ReturnsSameList()
        {
            var rec = new Recording();
            IPlaybackTrajectory traj = rec;
            Assert.Same(rec.OrbitSegments, traj.OrbitSegments);
        }

        [Fact]
        public void Recording_TrackSectionsProperty_ReturnsSameList()
        {
            var rec = new Recording();
            IPlaybackTrajectory traj = rec;
            Assert.Same(rec.TrackSections, traj.TrackSections);
        }

        [Fact]
        public void Recording_StartUT_ComputedFromPoints()
        {
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 42.5, latitude = 0, longitude = 0, altitude = 0,
                bodyName = "Kerbin", rotation = Quaternion.identity,
                velocity = Vector3.zero
            });
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 99.9, latitude = 0, longitude = 0, altitude = 0,
                bodyName = "Kerbin", rotation = Quaternion.identity,
                velocity = Vector3.zero
            });
            IPlaybackTrajectory traj = rec;
            Assert.Equal(42.5, traj.StartUT, 6);
        }

        [Fact]
        public void Recording_EndUT_ComputedFromPoints()
        {
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 42.5, latitude = 0, longitude = 0, altitude = 0,
                bodyName = "Kerbin", rotation = Quaternion.identity,
                velocity = Vector3.zero
            });
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 99.9, latitude = 0, longitude = 0, altitude = 0,
                bodyName = "Kerbin", rotation = Quaternion.identity,
                velocity = Vector3.zero
            });
            IPlaybackTrajectory traj = rec;
            Assert.Equal(99.9, traj.EndUT, 6);
        }

        [Fact]
        public void Recording_StartEndUT_NoPoints_ReturnsZero()
        {
            var rec = new Recording();
            IPlaybackTrajectory traj = rec;
            Assert.Equal(0.0, traj.StartUT);
            Assert.Equal(0.0, traj.EndUT);
        }

        [Fact]
        public void Recording_OrbitSegmentsExtendBoundsBeyondPoints()
        {
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 168.5, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
            });
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 6175.7, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
            });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 104.2,
                endUT = 168.5,
                bodyName = "Kerbin"
            });

            IPlaybackTrajectory traj = rec;
            Assert.Equal(104.2, traj.StartUT, 6);
            Assert.Equal(6175.7, traj.EndUT, 6);
        }

        [Fact]
        public void Recording_TrackSectionsExtendBoundsBeyondPoints()
        {
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 168.5, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
            });
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 6175.7, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
            });
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = 104.2,
                endUT = 168.5,
                checkpoints = new List<OrbitSegment>
                {
                    new OrbitSegment { startUT = 104.2, endUT = 168.5, bodyName = "Kerbin" }
                }
            });
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 168.5,
                endUT = 6175.7,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint
                    {
                        ut = 168.5, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    },
                    new TrajectoryPoint
                    {
                        ut = 6175.7, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
                    }
                }
            });

            IPlaybackTrajectory traj = rec;
            Assert.Equal(104.2, traj.StartUT, 6);
            Assert.Equal(6175.7, traj.EndUT, 6);
        }

        [Fact]
        public void Recording_EmptyTrackSectionsDoNotOverridePointBounds()
        {
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 168.5, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
            });
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 6175.7, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
            });
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = 104.2,
                endUT = 168.5,
                checkpoints = new List<OrbitSegment>()
            });

            IPlaybackTrajectory traj = rec;
            Assert.Equal(168.5, traj.StartUT, 6);
            Assert.Equal(6175.7, traj.EndUT, 6);
        }

        [Fact]
        public void Recording_RecordingFormatVersion_Matches()
        {
            var rec = new Recording();
            rec.RecordingFormatVersion = 0;
            IPlaybackTrajectory traj = rec;
            Assert.Equal(0, traj.RecordingFormatVersion);
        }

        [Fact]
        public void Recording_PartEventsProperty_ReturnsSameList()
        {
            var rec = new Recording();
            rec.PartEvents.Add(new PartEvent { ut = 100, eventType = PartEventType.Decoupled, partPersistentId = 1 });
            IPlaybackTrajectory traj = rec;
            Assert.Same(rec.PartEvents, traj.PartEvents);
            Assert.Single(traj.PartEvents);
        }

        [Fact]
        public void Recording_FlagEventsProperty_ReturnsSameList()
        {
            var rec = new Recording();
            rec.FlagEvents.Add(new FlagEvent { ut = 100, flagSiteName = "Flag1" });
            IPlaybackTrajectory traj = rec;
            Assert.Same(rec.FlagEvents, traj.FlagEvents);
            Assert.Single(traj.FlagEvents);
        }

        [Fact]
        public void Recording_GhostVisualSnapshot_Matches()
        {
            var rec = new Recording();
            var node = new ConfigNode("SNAPSHOT");
            rec.GhostVisualSnapshot = node;
            IPlaybackTrajectory traj = rec;
            Assert.Same(node, traj.GhostVisualSnapshot);
        }

        [Fact]
        public void Recording_VesselSnapshot_Matches()
        {
            var rec = new Recording();
            var node = new ConfigNode("VESSEL");
            rec.VesselSnapshot = node;
            IPlaybackTrajectory traj = rec;
            Assert.Same(node, traj.VesselSnapshot);
        }

        [Fact]
        public void Recording_VesselName_Matches()
        {
            var rec = new Recording { VesselName = "My Rocket" };
            IPlaybackTrajectory traj = rec;
            Assert.Equal("My Rocket", traj.VesselName);
        }

        [Fact]
        public void Recording_LoopPlayback_Matches()
        {
            var rec = new Recording { LoopPlayback = true };
            IPlaybackTrajectory traj = rec;
            Assert.True(traj.LoopPlayback);
        }

        // The forwarder is NOT a pass-through: IPlaybackTrajectory.LoopPlayback is
        // "!IsDebris && LoopPlayback", a model-layer mask that stops parent-anchored debris from
        // dispatching its own loop. No cell used to cast a DEBRIS recording to the interface, so
        // dropping the mask left the suite green while debris would start looping on its own
        // instead of riding its parent's chain.
        [Fact]
        public void Recording_LoopPlayback_DebrisIsMaskedOff()
        {
            var rec = new Recording { LoopPlayback = true, IsDebris = true };

            Assert.True(rec.LoopPlayback); // the stored field is untouched
            Assert.False(((IPlaybackTrajectory)rec).LoopPlayback);
        }

        [Fact]
        public void Recording_LoopIntervalSeconds_Matches()
        {
            var rec = new Recording { LoopIntervalSeconds = 42.5 };
            IPlaybackTrajectory traj = rec;
            Assert.Equal(42.5, traj.LoopIntervalSeconds, 6);
        }

        [Fact]
        public void Recording_LoopTimeUnit_Matches()
        {
            var rec = new Recording { LoopTimeUnit = LoopTimeUnit.Hour };
            IPlaybackTrajectory traj = rec;
            Assert.Equal(LoopTimeUnit.Hour, traj.LoopTimeUnit);
        }

        [Fact]
        public void Recording_LoopAnchorVesselId_Matches()
        {
            var rec = new Recording { LoopAnchorVesselId = 54321 };
            IPlaybackTrajectory traj = rec;
            Assert.Equal(54321u, traj.LoopAnchorVesselId);
        }

        [Fact]
        public void Recording_TerminalStateValue_Null_Default()
        {
            var rec = new Recording();
            IPlaybackTrajectory traj = rec;
            Assert.Null(traj.TerminalStateValue);
        }

        [Fact]
        public void Recording_TerminalStateValue_Destroyed()
        {
            var rec = new Recording { TerminalStateValue = TerminalState.Destroyed };
            IPlaybackTrajectory traj = rec;
            Assert.Equal(TerminalState.Destroyed, traj.TerminalStateValue);
        }

        [Fact]
        public void Recording_SurfacePos_Null_Default()
        {
            var rec = new Recording();
            IPlaybackTrajectory traj = rec;
            Assert.Null(traj.SurfacePos);
        }

        [Fact]
        public void Recording_SurfacePos_Populated()
        {
            var rec = new Recording
            {
                SurfacePos = new SurfacePosition
                {
                    body = "Kerbin", latitude = -0.1, longitude = -74.5, altitude = 70
                }
            };
            IPlaybackTrajectory traj = rec;
            Assert.NotNull(traj.SurfacePos);
            Assert.Equal("Kerbin", traj.SurfacePos.Value.body);
        }

        [Fact]
        public void Recording_PlaybackEnabled_DefaultTrue()
        {
            var rec = new Recording();
            IPlaybackTrajectory traj = rec;
            Assert.True(traj.PlaybackEnabled);
        }

        [Fact]
        public void Recording_PlaybackEnabled_Disabled()
        {
            var rec = new Recording { PlaybackEnabled = false };
            IPlaybackTrajectory traj = rec;
            Assert.False(traj.PlaybackEnabled);
        }

        [Fact]
        public void Recording_IsDebris_DefaultFalse()
        {
            var rec = new Recording();
            IPlaybackTrajectory traj = rec;
            Assert.False(traj.IsDebris);
        }

        [Fact]
        public void Recording_IsDebris_True()
        {
            var rec = new Recording { IsDebris = true };
            IPlaybackTrajectory traj = rec;
            Assert.True(traj.IsDebris);
        }

        #endregion

        // ===================================================================
        // MockTrajectory conformance — same interface, no Recording
        // ===================================================================

        #region MockTrajectoryConformance

        [Fact]
        public void MockTrajectory_StartEndUT_FromPoints()
        {
            var mock = new MockTrajectory().WithTimeRange(50, 150);
            IPlaybackTrajectory traj = mock;
            Assert.Equal(50, traj.StartUT, 6);
            Assert.Equal(150, traj.EndUT, 6);
        }

        [Fact]
        public void MockTrajectory_EmptyPoints_ZeroStartEnd()
        {
            var mock = new MockTrajectory();
            IPlaybackTrajectory traj = mock;
            Assert.Equal(0, traj.StartUT);
            Assert.Equal(0, traj.EndUT);
        }

        [Fact]
        public void MockTrajectory_FluentBuilder_Chainable()
        {
            var mock = new MockTrajectory()
                .WithTimeRange(100, 300)
                .WithLoop(5, LoopTimeUnit.Hour);

            Assert.Equal(100, mock.StartUT, 6);
            Assert.Equal(300, mock.EndUT, 6);
            Assert.True(mock.LoopPlayback);
            Assert.Equal(5, mock.LoopIntervalSeconds, 6);
            Assert.Equal(LoopTimeUnit.Hour, mock.LoopTimeUnit);
        }

        #endregion

        // ===================================================================
        // Event types - enum members
        // ===================================================================

        #region EventTypes

        [Fact]
        public void CameraActionType_AllValues_Exist()
        {
            // Verify the enum has expected values
            Assert.Equal(0, (int)CameraActionType.ExplosionHoldStart);
            Assert.Equal(1, (int)CameraActionType.ExplosionHoldEnd);
            Assert.Equal(2, (int)CameraActionType.RetargetToNewGhost);
            Assert.Equal(3, (int)CameraActionType.ExitWatch);
        }

        #endregion

        // ===================================================================
        // Recording StartUT/EndUT with ExplicitStartUT/ExplicitEndUT
        // ===================================================================

        #region ExplicitUT

        [Fact]
        public void Recording_ExplicitStartUT_UsedWhenNoPoints()
        {
            var rec = new Recording
            {
                ExplicitStartUT = 500.0,
                ExplicitEndUT = 600.0,
            };
            IPlaybackTrajectory traj = rec;
            Assert.Equal(500.0, traj.StartUT, 6);
            Assert.Equal(600.0, traj.EndUT, 6);
        }

        [Fact]
        public void Recording_ExplicitUT_ExtendsActualBoundsWithoutShrinking()
        {
            var rec = new Recording
            {
                ExplicitStartUT = 50.0,
                ExplicitEndUT = 600.0,
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 100, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
            });
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 200, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
            });
            IPlaybackTrajectory traj = rec;
            Assert.Equal(50.0, traj.StartUT, 6);
            Assert.Equal(600.0, traj.EndUT, 6);
        }

        [Fact]
        public void Recording_ExplicitUT_InsideActualBounds_DoesNotShrinkThem()
        {
            var rec = new Recording
            {
                ExplicitStartUT = 150.0,
                ExplicitEndUT = 180.0,
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 100, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
            });
            rec.Points.Add(new TrajectoryPoint
            {
                ut = 200, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero
            });

            IPlaybackTrajectory traj = rec;
            Assert.Equal(100.0, traj.StartUT, 6);
            Assert.Equal(200.0, traj.EndUT, 6);
        }

        #endregion
    }
}
