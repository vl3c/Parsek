using System.Collections.Generic;

namespace Parsek.Tests
{
    /// <summary>
    /// Reusable mock implementing IPlaybackTrajectory without depending on Recording.
    /// If the engine ever casts to Recording, tests using this mock will throw —
    /// verifying interface isolation.
    /// </summary>
    internal class MockTrajectory : IPlaybackTrajectory
    {
        public List<TrajectoryPoint> Points { get; set; } = new List<TrajectoryPoint>();
        public List<OrbitSegment> OrbitSegments { get; set; } = new List<OrbitSegment>();
        public bool HasOrbitSegments => OrbitSegments != null && OrbitSegments.Count > 0;
        public List<TrackSection> TrackSections { get; set; } = new List<TrackSection>();
        public double StartUT => StartUTOverride ?? (Points.Count > 0 ? Points[0].ut : 0);
        public double EndUT => EndUTOverride ?? (Points.Count > 0 ? Points[Points.Count - 1].ut : 0);

        /// <summary>Set to decouple EndUT from Points — useful for orbit-only or
        /// surface-only trajectories whose terminus isn't in the Points list.</summary>
        public double? EndUTOverride { get; set; }
        public double? StartUTOverride { get; set; }
        public int RecordingFormatVersion { get; set; } = 0;
        public List<PartEvent> PartEvents { get; set; } = new List<PartEvent>();
        public List<FlagEvent> FlagEvents { get; set; } = new List<FlagEvent>();
        public ConfigNode GhostVisualSnapshot { get; set; }
        public ConfigNode VesselSnapshot { get; set; }
        public string VesselName { get; set; } = "MockVessel";
        public string RecordedVesselGuid { get; set; }
        public string RecordingId { get; set; }
        public bool LoopPlayback { get; set; }
        public double LoopIntervalSeconds { get; set; } = 10;
        public LoopTimeUnit LoopTimeUnit { get; set; }
        public uint LoopAnchorVesselId { get; set; }
        public double LoopStartUT { get; set; } = double.NaN;
        public double LoopEndUT { get; set; } = double.NaN;
        public TerminalState? TerminalStateValue { get; set; }
        public bool QuietDestroyedEnd { get; set; }
        public SurfacePosition? SurfacePos { get; set; }
        public double TerrainHeightAtEnd { get; set; } = double.NaN;
        public bool PlaybackEnabled { get; set; } = true;
        public bool IsDebris { get; set; }
        public string ParentAnchorRecordingId { get; set; }
        public int LoopSyncParentIdx { get; set; } = -1;

        // Terminal orbit properties (for map presence)
        public string StartSituation { get; set; }
        public string TerminalOrbitBody { get; set; }
        public double TerminalOrbitSemiMajorAxis { get; set; }
        public double TerminalOrbitEccentricity { get; set; }
        public double TerminalOrbitInclination { get; set; }
        public double TerminalOrbitLAN { get; set; }
        public double TerminalOrbitArgumentOfPeriapsis { get; set; }
        public double TerminalOrbitMeanAnomalyAtEpoch { get; set; }
        public double TerminalOrbitEpoch { get; set; }
        public RecordingEndpointPhase EndpointPhase { get; set; } = RecordingEndpointPhase.Unknown;
        public string EndpointBodyName { get; set; }

        /// <summary>
        /// Helper: add two points spanning [startUT, endUT] for a minimal valid trajectory.
        /// </summary>
        public MockTrajectory WithTimeRange(double startUT, double endUT)
        {
            Points.Clear();
            Points.Add(new TrajectoryPoint
            {
                ut = startUT, latitude = 0, longitude = 0, altitude = 0,
                bodyName = "Kerbin", rotation = UnityEngine.Quaternion.identity,
                velocity = UnityEngine.Vector3.zero
            });
            Points.Add(new TrajectoryPoint
            {
                ut = endUT, latitude = 0, longitude = 0, altitude = 0,
                bodyName = "Kerbin", rotation = UnityEngine.Quaternion.identity,
                velocity = UnityEngine.Vector3.zero
            });
            return this;
        }

        /// <summary>
        /// Helper: configure as a looping trajectory.
        /// </summary>
        public MockTrajectory WithLoop(double intervalSeconds = 10, LoopTimeUnit unit = LoopTimeUnit.Sec)
        {
            LoopPlayback = true;
            LoopIntervalSeconds = intervalSeconds;
            LoopTimeUnit = unit;
            return this;
        }
    }
}
