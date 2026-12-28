using System.Collections.Generic;

namespace Parsek.Reaim
{
    // Per-window IPlaybackTrajectory adapter for a LATER PIECE of a turned arrival's vessel line (W1
    // step D, todo REAIM-LATER-PIECE-TURN; OrbitArrivalTurn.TurnPieceSurface) or a LAUNCH PIECE of a
    // turned departure (OrbitDepartureTurn.Pieces.cs), whose turned body is the launch planet. Unlike the transfer
    // member's ReaimedTrajectory, a piece keeps its own shape: Points and TrackSections are DELEGATED
    // (the piece's recorded body-fixed data is still the path it flies) unless the window's body-fixed
    // turn is non-zero, in which case the turned copies are handed out; only the inertial data is
    // replaced (orbit segments, section checkpoints) and the terminal orbit LAN is turned by the
    // transfer's psi. Everything else (identity, visuals, events, loop config, endpoint) is the
    // wrapped recording's. Eager: the caller builds the turned lists once per (piece, window) and
    // the getters are field returns.
    internal sealed class ReaimedPieceTrajectory : IPlaybackTrajectory
    {
        private readonly IPlaybackTrajectory inner;
        private readonly List<OrbitSegment> segments;
        private readonly List<TrackSection> sectionsOverride; // null => delegated
        private readonly List<TrajectoryPoint> pointsOverride;  // null => delegated
        private readonly double turnDeg;
        private readonly double terminalTurnDeg;
        private readonly TrajectoryMath.AxisTurn? terminalTurn;
        private readonly TurnedBodies turnedBodies;
        private readonly LaunchTurnAxis axis; // null => about the pole

        internal ReaimedPieceTrajectory(IPlaybackTrajectory inner, OrbitArrivalTurn.TurnedPieceSurface surface,
            double turnDeg, TurnedBodies turnedBodies)
        {
            this.inner = inner;
            segments = surface.Segments ?? (inner != null ? inner.OrbitSegments : new List<OrbitSegment>());
            sectionsOverride = surface.Sections;
            pointsOverride = surface.Points;
            this.turnDeg = turnDeg;
            terminalTurnDeg = turnDeg + surface.TerminalExtraDegrees;
            terminalTurn = surface.TerminalTurn;
            this.turnedBodies = turnedBodies;
            axis = surface.Axis;
        }

        /// <summary>The recorded piece this window wraps.</summary>
        internal IPlaybackTrajectory Inner => inner;

        /// <summary>The conics over the piece's unrecorded holes, when the window has its own
        /// (<see cref="CoastBridgePlayback"/>); null when the piece has none.</summary>
        internal List<OrbitSegment> CoastBridges { get; set; }

        /// <summary>The orbits the ship begins its ways down on, beside its recorded ones
        /// (<see cref="OrbitAcrossShortHole.LeftOnOf"/>); null when it has none.</summary>
        internal List<OrbitSegment> LeftOn { get; set; }

        /// <summary>The same piece without the coast from a real station (<see cref="StationLeaveCoast"/>); null when it
        /// has none.</summary>
        internal IPlaybackTrajectory WithoutLeave { get; set; }

        /// <summary>The transfer window's angle this window turned the piece's inertial data by.</summary>
        internal double TurnDeg => turnDeg;

        /// <summary>The bodies whose conics <paramref name="traj"/> hands out already turned with the
        /// arrival or the departure (orbit segments and section checkpoints alike); none for every other
        /// trajectory. A drawer that would turn a conic with the planet leaves these as they are.</summary>
        internal static TurnedBodies TurnedConicBodiesOf(IPlaybackTrajectory traj)
            => traj is ReaimedPieceTrajectory piece ? piece.turnedBodies : default(TurnedBodies);

        // === Turned surface ===
        public List<OrbitSegment> OrbitSegments => segments;
        public bool HasOrbitSegments => segments != null && segments.Count > 0;
        public List<TrajectoryPoint> Points => pointsOverride ?? inner.Points;
        public List<TrackSection> TrackSections => sectionsOverride ?? inner.TrackSections;
        public double TerminalOrbitInclination { get { TerminalOrbit(out double i, out _, out _); return i; } }
        public double TerminalOrbitLAN { get { TerminalOrbit(out _, out double lan, out _); return lan; } }
        public double TerminalOrbitArgumentOfPeriapsis { get { TerminalOrbit(out _, out _, out double a); return a; } }

        private void TerminalOrbit(out double inclination, out double lan, out double argPe)
        {
            inclination = inner.TerminalOrbitInclination;
            lan = inner.TerminalOrbitLAN;
            argPe = inner.TerminalOrbitArgumentOfPeriapsis;
            if (terminalTurn.HasValue)
            {
                terminalTurn.Value.TurnElements(ref inclination, ref lan, ref argPe);
                return;
            }
            if (turnedBodies.Tilts != null && inner.TerminalOrbitBody != null
                && turnedBodies.Tilts.TryGetValue(inner.TerminalOrbitBody, out ITiltedTurn tilt))
                tilt.Whole.TurnElements(ref inclination, ref lan, ref argPe);
            if (terminalTurnDeg == 0.0)
                return;
            if (axis == null)
                lan = OrbitArrivalTurn.TurnTerminalLan(lan, inner.TerminalOrbitBody, turnedBodies, terminalTurnDeg);
            else if (turnedBodies.Covers(inner.TerminalOrbitBody))
                axis.Turn(terminalTurnDeg, inner.TerminalOrbitBody).TurnElements(ref inclination, ref lan, ref argPe);
        }

        // === Delegated (the piece replays at its recorded UTs on the unit's clock) ===
        public List<PartEvent> PartEvents => inner.PartEvents;
        public List<FlagEvent> FlagEvents => inner.FlagEvents;
        public double StartUT => inner.StartUT;
        public double EndUT => inner.EndUT;
        public int RecordingFormatVersion => inner.RecordingFormatVersion;
        public ConfigNode GhostVisualSnapshot => inner.GhostVisualSnapshot;
        public ConfigNode VesselSnapshot => inner.VesselSnapshot;
        public string VesselName => inner.VesselName;
        public string RecordedVesselGuid => inner.RecordedVesselGuid;
        public string RecordingId => inner.RecordingId;
        public bool LoopPlayback => inner.LoopPlayback;
        public double LoopIntervalSeconds => inner.LoopIntervalSeconds;
        public LoopTimeUnit LoopTimeUnit => inner.LoopTimeUnit;
        public uint LoopAnchorVesselId => inner.LoopAnchorVesselId;
        public double LoopStartUT => inner.LoopStartUT;
        public double LoopEndUT => inner.LoopEndUT;
        public TerminalState? TerminalStateValue => inner.TerminalStateValue;
        public bool QuietDestroyedEnd => inner.QuietDestroyedEnd;
        public SurfacePosition? SurfacePos => inner.SurfacePos;
        public double TerrainHeightAtEnd => inner.TerrainHeightAtEnd;
        public bool PlaybackEnabled => inner.PlaybackEnabled;
        public bool IsDebris => inner.IsDebris;
        public string ParentAnchorRecordingId => inner.ParentAnchorRecordingId;
        public int LoopSyncParentIdx { get => inner.LoopSyncParentIdx; set => inner.LoopSyncParentIdx = value; }
        public string StartSituation => inner.StartSituation;
        public string TerminalOrbitBody => inner.TerminalOrbitBody;
        public double TerminalOrbitSemiMajorAxis => inner.TerminalOrbitSemiMajorAxis;
        public double TerminalOrbitEccentricity => inner.TerminalOrbitEccentricity;
        public double TerminalOrbitMeanAnomalyAtEpoch => inner.TerminalOrbitMeanAnomalyAtEpoch;
        public double TerminalOrbitEpoch => inner.TerminalOrbitEpoch;
        public RecordingEndpointPhase EndpointPhase => inner.EndpointPhase;
        public string EndpointBodyName => inner.EndpointBodyName;
    }
}
