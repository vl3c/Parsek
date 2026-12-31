using System.Collections.Generic;

namespace Parsek
{
    public enum RecordingEndpointPhase
    {
        Unknown = 0,
        TerminalPosition = 1,
        OrbitSegment = 2,
        TrajectoryPoint = 3,
        SurfacePosition = 4
    }

    /// <summary>
    /// Trajectory and visual data for ghost playback.
    /// The ghost playback engine accesses recordings only through this interface,
    /// ensuring it has no knowledge of tree linkage, resource deltas, spawn tracking,
    /// crew data, or any Parsek-specific policy concern.
    ///
    /// Recording implements this interface. Future content pack trajectories will too.
    /// </summary>
    internal interface IPlaybackTrajectory
    {
        // === Trajectory data ===
        List<TrajectoryPoint> Points { get; }
        List<OrbitSegment> OrbitSegments { get; }
        bool HasOrbitSegments { get; }
        List<TrackSection> TrackSections { get; }
        // Outer semantic time bounds for the trajectory.
        // Implementations may widen these beyond the first/last playable payload sample
        // (Recording does this via ExplicitStartUT / ExplicitEndUT), but they must not
        // shrink inside the playable payload window because playable-payload helpers probe
        // payload bounds separately and rely on StartUT / EndUT remaining an outer envelope.
        double StartUT { get; }
        double EndUT { get; }
        int RecordingFormatVersion { get; }

        // === Part/flag events (visual only) ===
        List<PartEvent> PartEvents { get; }
        List<FlagEvent> FlagEvents { get; }

        // === Visual snapshots ===
        ConfigNode GhostVisualSnapshot { get; }
        ConfigNode VesselSnapshot { get; }
        string VesselName { get; }

        // === Identity ===
        // The recorded vessel's launch guid (KSP Vessel.id, launch-unique), null when
        // unknown. Identity for "same vessel" decisions inside the engine (the loop-unit
        // watch camera); the name is only a legacy fallback when this is unknown.
        string RecordedVesselGuid { get; }

        // Stable GUID-style id for dedupe of per-recording diagnostics (e.g. the clamp
        // warning in GhostPlaybackLogic.ResolveLoopInterval). May be null/empty on
        // transient or test fixtures; consumers must fall back to VesselName.
        string RecordingId { get; }

        // === Loop configuration ===
        bool LoopPlayback { get; }
        double LoopIntervalSeconds { get; }
        LoopTimeUnit LoopTimeUnit { get; }
        uint LoopAnchorVesselId { get; }
        double LoopStartUT { get; }
        double LoopEndUT { get; }

        // What stock called the ship's situation when the recording began (null: not known, or a
        // later piece of a cut recording).
        string StartSituation { get; }

        // === Terminal state (for explosion FX) ===
        TerminalState? TerminalStateValue { get; }
        // A Destroyed ending whose replay ends without the explosion: a chuted craft stock
        // deleted out of range comes down under its canopies to the ground and ends quietly, and
        // a piece a mod removed whole just vanishes.
        bool QuietDestroyedEnd { get; }

        // === Surface hold ===
        SurfacePosition? SurfacePos { get; }
        double TerrainHeightAtEnd { get; }

        // === Rendering hints ===
        bool PlaybackEnabled { get; }
        bool IsDebris { get; }

        // Set on parent-anchored recordings to the parent recording's id; null when
        // the recording has no parent anchor.
        string ParentAnchorRecordingId { get; }

        // === Loop sync (debris follows parent's loop clock) ===
        int LoopSyncParentIdx { get; }

        // === Terminal orbit (for ghost map presence) ===
        string TerminalOrbitBody { get; }
        double TerminalOrbitSemiMajorAxis { get; }
        double TerminalOrbitEccentricity { get; }
        double TerminalOrbitInclination { get; }
        double TerminalOrbitLAN { get; }
        double TerminalOrbitArgumentOfPeriapsis { get; }
        double TerminalOrbitMeanAnomalyAtEpoch { get; }
        double TerminalOrbitEpoch { get; }
        RecordingEndpointPhase EndpointPhase { get; }
        string EndpointBodyName { get; }
    }

    /// <summary>
    /// A trajectory whose orbits are the ones its own points were flown on, so an orbit of it may be drawn joined to the
    /// points beside it (<see cref="OrbitPointJoin"/>). A launch that flies other orbits than its points is none.
    /// </summary>
    internal interface IOrbitsJoinPoints : IPlaybackTrajectory
    {
        /// <summary>Where the flight itself ends; what is drawn of the ship after that was not flown.</summary>
        double LastFlownUT { get; }

        /// <summary>Whether <paramref name="segment"/> is what the ship is drawn on after that.</summary>
        bool IsPastItsEnd(in OrbitSegment segment);

        /// <summary>An orbit it begins to go round beside it, where that is told with the flight: a rival's launch. The own loops
        /// carry the ship (<see cref="LoopCircling"/>).</summary>
        ShipAside? BeginsAside { get; }
    }

    /// <summary>
    /// A trajectory whose <see cref="IPlaybackTrajectory.EndUT"/> is later than its flight's end while the ship stands where
    /// the flight left it. Its track sections end with the flight, so they do not say that it is parked.
    /// </summary>
    internal interface IStandsPastItsFlight
    {
        bool StandsOnTheGroundAt(double ut);
    }
}
