using System;
using System.Globalization;

namespace Parsek
{
    // ---- Owner ruling R4b on the map: a looped ground-ending predicted conic turns too ----
    //
    // The flight ghost and the Space Center ghost turn a loop replay of a predicted path that
    // ends on the ground with the planet (GhostPlaybackLogic.TailPosition.cs). The map draws the
    // same path as a conic built from the stored OrbitSegment: the map vessel's orbit (its stock
    // line and icon), the polyline's forward arcs, bridges and conic anchors. A rigid turn about
    // the spin axis is a shift of the node longitude (every stock body spins about the element
    // frame's pole, and LAN grows in the sense of the spin), so the conic's R4b turn is a copy
    // of the segment whose longitudeOfAscendingNode is shifted like a body-fixed longitude:
    // TrajectoryMath.FrameTransform.ShiftLongitudeDegrees by the turn seconds (drawn UT minus
    // live UT, so eastward with the planet), the same shift TryResolveTailPlanetTurn reads off
    // the body's surface frame. Phase, shape and the segment's UT bounds are untouched.
    //
    // The turn carries the map's body-fixed shift on the segment's body
    // (MapBodyFixedShiftSeconds, the polyline leg longitude's and the flight mesh's), so the
    // conic, the polyline fill, the plain markers and the mesh agree. On the fall's own body
    // that shift is the phasing knob's alone: every replay set holding the recording counts its
    // ground ending's body as surface-coupled. A moon passed on the way down is orbit-only for the
    // set, so its leg takes the fall body's shift, never the moon's own (it would undo the turn).
    //
    // A loop whose launches turn with the planet (LoopTurnBackBodies.TurnsWithGround: a flight from
    // the ground, launched whenever its station passes) turns every conic the same way, recorded
    // coasts and orbits included.
    //
    // Only an Orbit built for display takes the turn. Stored segments, cache identities and
    // the comparisons against recorded segments keep reading the raw segment.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// The turn (its shift is seconds of spin, the
        /// <see cref="TrajectoryMath.FrameTransform.ShiftLongitudeDegrees"/> argument) the map
        /// draws a recorded body-fixed point on <paramref name="bodyName"/> at: the flight
        /// positioner's (<see cref="LoopTurnBack.BodyFixedShiftFor"/>), the whole replay offset on
        /// an orbit-only body and the phasing knob's shift on any other. The polyline leg
        /// longitude and the map's conic turn both read it. Pure.
        /// </summary>
        internal static BodyFixedTurn MapBodyFixedShiftSeconds(LoopTurnBack turnBack, string bodyName)
            => turnBack.BodyFixedShiftFor(bodyName);

        /// <summary>
        /// The R4b turn seconds (drawn UT minus live UT plus <see cref="MapBodyFixedShiftSeconds"/>)
        /// for a map conic drawn <paramref name="replayOffsetSeconds"/> (live UT minus drawn UT,
        /// the loop epoch shift) behind the live clock: non-zero only for a loop replay (an offset
        /// of at least <see cref="LoopTurnBack.MinSeconds"/>) of a segment that is part of a
        /// predicted path ending on the ground of its own body, or passing a moon that stands over
        /// that ground (<see cref="ResolveTailTurnBody"/>, whose body also gives the shift), or
        /// of a segment that turns with the ground (<see cref="LoopTurnBack.ConicTurn"/>). 0 on a tour
        /// (<see cref="LoopTurnBack.ConicsTurned"/>).
        /// </summary>
        internal static double ResolveMapTailPlanetTurnSeconds(
            IPlaybackTrajectory traj, OrbitSegment segment, double replayOffsetSeconds,
            LoopTurnBack turnBack = default(LoopTurnBack))
        {
            LoopTurnBack line = turnBack.For(segment.startUT);
            replayOffsetSeconds += line.ReplayOffsetSeconds - turnBack.ReplayOffsetSeconds;
            turnBack = line;
            if (!LoopTurnBack.IsUsableOffset(replayOffsetSeconds) || turnBack.ConicsTurned)
                return 0.0;
            // Only the difference playbackUT - currentUT is read: the drawn UT minus the live UT.
            return ResolveTailPlanetTurnSeconds(
                traj, segment, isReplay: true, playbackUT: -replayOffsetSeconds, currentUT: 0.0,
                bodyFixedShiftSeconds: turnBack.TurnsWithGround ? turnBack.KnobShiftSeconds : MapBodyFixedShiftSeconds(
                    // The body it ends on the ground of never takes a launch turn: the shift is all of it.
                    turnBack, ResolveTailTurnBody(traj, segment) ?? segment.bodyName).Seconds,
                pathTurn: turnBack.ConicTurn(segment));
        }

        /// <summary>
        /// A copy of <paramref name="segment"/> turned about <paramref name="body"/>'s spin axis by
        /// the longitude shift of <paramref name="turnSeconds"/>: the node longitude shifted with
        /// <see cref="TrajectoryMath.FrameTransform.ShiftLongitudeDegrees"/> and put in [0, 360).
        /// The segment itself, bit for bit, for a zero or non-finite turn or a body whose rotation
        /// period gives no angle. Never changes the caller's segment. Pure.
        /// </summary>
        internal static OrbitSegment TurnOrbitSegmentWithPlanet(
            OrbitSegment segment, double turnSeconds, CelestialBody body)
        {
            if (turnSeconds == 0.0 || double.IsNaN(turnSeconds) || double.IsInfinity(turnSeconds))
                return segment;
            double angle = TrajectoryMath.FrameTransform.RotationAngleAtUT(body, turnSeconds);
            if (angle == 0.0 || double.IsNaN(angle) || double.IsInfinity(angle))
                return segment;
            double lan = TrajectoryMath.FrameTransform.ShiftLongitudeDegrees(
                segment.longitudeOfAscendingNode, turnSeconds, body);
            if (double.IsNaN(lan) || double.IsInfinity(lan))
                return segment;
            if (lan < 0.0)
                lan += 360.0;
            OrbitSegment turned = segment;
            turned.longitudeOfAscendingNode = lan;
            return turned;
        }

        /// <summary>
        /// The segment the map seeds a display <c>Orbit</c> with: the R4b-turned copy for a loop
        /// replay of a ground-ending predicted segment
        /// (<see cref="ResolveMapTailPlanetTurnSeconds"/>, <see cref="TurnOrbitSegmentWithPlanet"/>),
        /// the segment itself otherwise. <paramref name="site"/> names the seed site in the
        /// <c>Map conic turned with the planet</c> line (Verbose, rate-limited per site,
        /// recording and segment), printed only when the copy is turned.
        /// </summary>
        internal static OrbitSegment TurnMapTailSegment(
            IPlaybackTrajectory traj, OrbitSegment segment, double replayOffsetSeconds,
            CelestialBody body, string site, LoopTurnBack turnBack = default(LoopTurnBack))
        {
            return TurnMapTailSegment(
                traj, segment, replayOffsetSeconds, body, site, out _, turnBack);
        }

        /// <summary><see cref="TurnMapTailSegment(IPlaybackTrajectory, OrbitSegment, double,
        /// CelestialBody, string, LoopTurnBack)"/> that also hands back the turn seconds.</summary>
        internal static OrbitSegment TurnMapTailSegment(
            IPlaybackTrajectory traj, OrbitSegment segment, double replayOffsetSeconds,
            CelestialBody body, string site, out double turnSeconds,
            LoopTurnBack turnBack = default(LoopTurnBack))
        {
            turnSeconds = ResolveMapTailPlanetTurnSeconds(traj, segment, replayOffsetSeconds, turnBack);
            if (turnSeconds == 0.0)
                return segment;
            OrbitSegment turned = TurnOrbitSegmentWithPlanet(segment, turnSeconds, body);
            if (ParsekLog.IsVerboseEnabled)
                LogMapTailTurn(site, traj?.RecordingId, segment, turned, turnSeconds);
            return turned;
        }

        private struct MapTailTurnLog
        {
            public string Site;
            public string RecordingId;
            public string BodyName;
            public double TurnSeconds;
            public double RawLan;
            public double TurnedLan;
            public double StartUT;
            public double EndUT;
        }

        private static readonly LogKeyCache<ValueTuple<string, string, double>> MapTailTurnLogKeys =
            new LogKeyCache<ValueTuple<string, string, double>>("GhostMap",
                k => "map-tail-turn|" + (k.Item1 ?? "?") + "|" + (k.Item2 ?? "(none)") + "|"
                    + k.Item3.ToString("F1", CultureInfo.InvariantCulture));

        private static readonly Func<MapTailTurnLog, string> MapTailTurnFormatter = FormatMapTailTurnLine;

        private static string FormatMapTailTurnLine(MapTailTurnLog s)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Map conic turned with the planet (R4b loop tail): site={0} rec={1} body={2} " +
                "seg=[{3:F1},{4:F1}] turnSeconds={5:F2} lan={6:F4}->{7:F4}",
                s.Site ?? "?", s.RecordingId ?? "(none)", s.BodyName ?? "(none)",
                s.StartUT, s.EndUT, s.TurnSeconds, s.RawLan, s.TurnedLan);
        }

        private static void LogMapTailTurn(
            string site, string recordingId, OrbitSegment raw, OrbitSegment turned, double turnSeconds)
        {
            ParsekLog.VerboseRateLimitedComposed("GhostMap",
                MapTailTurnLogKeys.Get(new ValueTuple<string, string, double>(site, recordingId, raw.startUT)),
                new MapTailTurnLog
                {
                    Site = site,
                    RecordingId = recordingId,
                    BodyName = raw.bodyName,
                    TurnSeconds = turnSeconds,
                    RawLan = raw.longitudeOfAscendingNode,
                    TurnedLan = turned.longitudeOfAscendingNode,
                    StartUT = raw.startUT,
                    EndUT = raw.endUT,
                },
                MapTailTurnFormatter, 5.0);
        }
    }
}
