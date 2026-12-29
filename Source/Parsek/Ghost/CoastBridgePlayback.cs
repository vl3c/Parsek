using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The playback face of <see cref="UnrecordedCoastBridge"/>: per recording, the bridges over
    /// its unrecorded coast holes, built once per content and held in the recording's
    /// non-serialized <c>Recording.CoastBridgeCache</c> (never in <c>OrbitSegments</c> or a
    /// section, so nothing is ever written). A trajectory that is not a <see cref="Recording"/>
    /// (a re-aimed or synthetic one) gets no bridge, except the ones a launch aimed at a moon on the way
    /// brings along (<c>ReaimedPieceTrajectory.CoastBridges</c>). A rival's flight (<c>RivalFlight</c>)
    /// carries its bridges in its own <c>OrbitSegments</c> already, put there when its payload is attached.
    ///
    /// <para>
    /// The readers: the flight positioner places a ghost in a hole from the bridge conic
    /// (<see cref="TryGetBridgeAtUT"/>), the map lifecycles seed the ghost's map orbit from it,
    /// and the map chain and polyline treat its span as orbit-owned through
    /// <see cref="PlaybackOrbitSegments"/> (the recorded list itself, same reference, when the
    /// recording has no bridge). Spawn, terminal, tail, loop and optimizer decisions keep reading
    /// the recorded list: a bridge lies strictly between two recorded sections and is never
    /// predicted, so it cannot be a tail or an ending.
    /// </para>
    /// </summary>
    internal static class CoastBridgePlayback
    {
        /// <summary>
        /// Flight orbit cache slot offset for bridges inside a recording's <c>index * 10000</c>
        /// block, above any recorded segment index the block holds, so a bridge never reuses
        /// a cached <c>Orbit</c> of a recorded segment.
        /// </summary>
        internal const int FlightOrbitCacheOffset = 9000;

        internal const string SiteLifecycle = "lifecycle";
        internal const string SiteDirector = "director";
        internal const string SitePolyline = "polyline";
        internal const string SiteTrackingStation = "trackstation";

        private const double PlacementLogIntervalSeconds = 5.0;

        /// <summary>The loaded game's bodies; no answer for a name it does not have or with no
        /// game loaded.</summary>
        internal static readonly Func<string, UnrecordedCoastBridge.BridgeBody?> LiveBodies = ResolveLiveBody;

        /// <summary>Unit tests only: the bodies of the readers that ask here before <see cref="LiveBodies"/>.</summary>
        internal static Func<string, UnrecordedCoastBridge.BridgeBody?> BridgeBodiesForTesting;

        /// <summary>
        /// The recorded orbit segments plus the bridges, sorted by start UT; the recorded list
        /// itself (same reference) when there is no bridge.
        /// </summary>
        internal static List<OrbitSegment> PlaybackOrbitSegments(IPlaybackTrajectory traj)
        {
            return PlaybackOrbitSegments(traj, LiveBodies);
        }

        internal static List<OrbitSegment> PlaybackOrbitSegments(
            IPlaybackTrajectory traj, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            if (traj == null)
                return null;
            UnrecordedCoastBridgeCache cache = Resolve(traj as Recording, bodies);
            return cache != null ? cache.Playback : traj.OrbitSegments;
        }

        /// <summary>The bridges alone (null when none), sorted by start UT.</summary>
        internal static List<OrbitSegment> Bridges(IPlaybackTrajectory traj)
        {
            return Bridges(traj, LiveBodies);
        }

        internal static List<OrbitSegment> Bridges(
            IPlaybackTrajectory traj, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            if (traj is Reaim.ReaimedPieceTrajectory piece)
                return piece.CoastBridges;
            UnrecordedCoastBridgeCache cache = Resolve(traj as Recording, bodies);
            return cache != null && cache.Bridges != null && cache.Bridges.Count > 0 ? cache.Bridges : null;
        }

        /// <summary>
        /// The bridge covering <paramref name="ut"/> (start inclusive, end exclusive; the next
        /// section owns its own first instant) and its index in <see cref="Bridges"/>.
        /// </summary>
        internal static bool TryGetBridgeAtUT(
            IPlaybackTrajectory traj, double ut, out OrbitSegment bridge, out int bridgeIndex)
        {
            return TryGetBridgeAtUT(traj, ut, LiveBodies, out bridge, out bridgeIndex);
        }

        internal static bool TryGetBridgeAtUT(
            IPlaybackTrajectory traj, double ut, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies,
            out OrbitSegment bridge, out int bridgeIndex)
        {
            bridge = default(OrbitSegment);
            bridgeIndex = -1;
            if (double.IsNaN(ut) || double.IsInfinity(ut))
                return false;
            List<OrbitSegment> bridges = Bridges(traj, bodies);
            if (bridges == null)
                return false;
            for (int i = 0; i < bridges.Count; i++)
            {
                if (ut >= bridges[i].startUT && ut < bridges[i].endUT)
                {
                    bridge = bridges[i];
                    bridgeIndex = i;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// The ghost was placed on a bridge in flight (rate-limited per recording).
        /// <paramref name="altitudeMeters"/> is the placed ghost's altitude above the surface.
        /// </summary>
        internal static void NoteFlightGhostOnBridge(string recordingId, double ut, double altitudeMeters)
        {
            ParsekLog.VerboseRateLimited(UnrecordedCoastBridge.LogTag,
                $"flight-ghost-on-bridge|{recordingId ?? "(null)"}",
                $"{UnrecordedCoastBridge.FormatFlightGhostLine(recordingId, ut, altitudeMeters)}",
                PlacementLogIntervalSeconds);
        }

        /// <summary>A map surface used a bridge (rate-limited per recording and site).</summary>
        internal static void NoteMapUse(string recordingId, string site)
        {
            ParsekLog.VerboseRateLimited(UnrecordedCoastBridge.LogTag,
                $"map-uses-bridge|{recordingId ?? "(null)"}|{site ?? "(none)"}",
                $"{UnrecordedCoastBridge.FormatMapUseLine(recordingId, site)}",
                PlacementLogIntervalSeconds);
        }

        /// <summary>
        /// Notes a map use when <paramref name="playback"/> is not the recorded list, i.e. the
        /// recording has a bridge. Returns whether it did.
        /// </summary>
        internal static bool NoteMapUseIfBridged(IPlaybackTrajectory traj, List<OrbitSegment> playback, string site)
        {
            if (traj == null || ReferenceEquals(playback, traj.OrbitSegments))
                return false;
            NoteMapUse(traj.RecordingId, site);
            return true;
        }

        private static UnrecordedCoastBridgeCache Resolve(
            Recording rec, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            if (rec == null)
                return null;
            List<TrackSection> sections = rec.TrackSections;
            List<OrbitSegment> recorded = rec.OrbitSegments;
            UnrecordedCoastBridgeCache cache = rec.CoastBridgeCache;

            // No hole: nothing to build, and the common case costs one pass over the sections.
            if (!HasHoleCandidate(sections))
            {
                if (cache != null)
                {
                    cache.Bridges = null;
                    cache.Playback = recorded;
                    cache.SectionsRef = sections;
                    cache.RecordedRef = recorded;
                    cache.Key = 0;
                    cache.Complete = false;
                }
                return null;
            }

            long key = UnrecordedCoastBridge.ComputeKey(sections, recorded);
            if (cache != null && cache.Complete && cache.Key == key
                && ReferenceEquals(cache.SectionsRef, sections) && ReferenceEquals(cache.RecordedRef, recorded))
                return cache;

            if (cache == null)
            {
                cache = new UnrecordedCoastBridgeCache();
                rec.CoastBridgeCache = cache;
            }

            List<UnrecordedCoastBridge.HoleResult> holes = UnrecordedCoastBridge.Scan(sections, recorded, bodies);
            List<OrbitSegment> bridges = null;
            bool complete = true;
            int built = 0;
            int declined = 0;
            for (int i = 0; i < holes.Count; i++)
            {
                UnrecordedCoastBridge.HoleResult hole = holes[i];
                if (hole.Built)
                {
                    if (bridges == null)
                        bridges = new List<OrbitSegment>();
                    bridges.Add(hole.Segment);
                    built++;
                }
                else
                {
                    declined++;
                }

                if (!hole.Built
                    && string.Equals(hole.DeclineReason, UnrecordedCoastBridge.DeclineBodyUnavailable, StringComparison.Ordinal))
                {
                    // The body may resolve later (a scene not loaded yet): retry, quietly.
                    complete = false;
                    ParsekLog.VerboseRateLimited(UnrecordedCoastBridge.LogTag,
                        "body-unavailable|" + (rec.RecordingId ?? "(null)"),
                        UnrecordedCoastBridge.FormatDeclinedLine(rec.RecordingId, hole), 30.0);
                    continue;
                }

                string logKey = string.Format(CultureInfo.InvariantCulture, "{0:R}|{1:R}|{2}",
                    hole.StartUT, hole.EndUT, hole.Built ? "built" : hole.DeclineReason);
                if (cache.LoggedHoles.Add(logKey))
                {
                    ParsekLog.Info(UnrecordedCoastBridge.LogTag, hole.Built
                        ? UnrecordedCoastBridge.FormatBuiltLine(rec.RecordingId, hole)
                        : UnrecordedCoastBridge.FormatDeclinedLine(rec.RecordingId, hole));
                }
            }

            if (bridges != null && bridges.Count > 1)
                bridges.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));

            cache.Key = key;
            cache.SectionsRef = sections;
            cache.RecordedRef = recorded;
            cache.Bridges = bridges;
            cache.Playback = UnrecordedCoastBridge.MergeForPlayback(recorded, bridges);
            cache.Complete = complete;
            ParsekLog.Verbose(UnrecordedCoastBridge.LogTag, string.Format(CultureInfo.InvariantCulture,
                "Bridge scan rec={0} holes={1} built={2} declined={3} complete={4}",
                rec.RecordingId ?? "(null)", holes.Count, built, declined, complete));
            return cache;
        }

        private static bool HasHoleCandidate(List<TrackSection> sections)
        {
            if (sections == null || sections.Count < 2)
                return false;
            for (int i = 0; i + 1 < sections.Count; i++)
            {
                if (UnrecordedCoastBridge.IsHoleCandidate(sections, i))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// <see cref="UnrecordedCoastBridge.TryBuildEndConic"/> over a recording's own sections
        /// and end, with live bodies unless <paramref name="bodies"/> is given. Never stored.
        /// </summary>
        internal static bool TryBuildEndConic(Recording rec, out OrbitSegment segment, out string reason,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies = null)
        {
            segment = default(OrbitSegment);
            if (rec == null)
            {
                reason = "no-recording";
                return false;
            }
            return UnrecordedCoastBridge.TryBuildEndConic(
                rec.TrackSections, rec.EndUT, bodies ?? LiveBodies, out segment, out reason);
        }

        private static UnrecordedCoastBridge.BridgeBody? ResolveLiveBody(string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName))
                return null;
            try
            {
                return ResolveLiveBodyCore(bodyName);
            }
            catch (Exception)
            {
                // No live game (a headless host): no body, so no bridge.
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static UnrecordedCoastBridge.BridgeBody? ResolveLiveBodyCore(string bodyName)
        {
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            if (bodies == null)
                return null;
            for (int i = 0; i < bodies.Count; i++)
            {
                CelestialBody body = bodies[i];
                if (object.ReferenceEquals(body, null))
                    continue;
                if (body.bodyName != bodyName && body.name != bodyName)
                    continue;
                return new UnrecordedCoastBridge.BridgeBody
                {
                    Rotation = new TrajectoryMath.BoundaryFrame.BodyRotation
                    {
                        BodyName = body.bodyName,
                        Radius = body.Radius,
                        GravParameter = body.gravParameter,
                        RotationPeriod = body.rotationPeriod,
                        InitialRotationDeg = body.initialRotation,
                        Rotates = body.rotates,
                        FixedRotationAngleDeg = body.rotationAngle,
                    },
                    InverseRotThresholdAltitude = body.inverseRotThresholdAltitude,
                    SphereOfInfluence = body.sphereOfInfluence,
                    AtmosphereTop = body.atmosphere ? body.atmosphereDepth : 0.0,
                };
            }
            return null;
        }
    }
}
