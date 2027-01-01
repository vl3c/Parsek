using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A route ship between the two parts of its departure burn (docs/dev/plans/
    /// plan-route-catch-up-hop.md section 4): the loop clock stands at <see cref="HoldUT"/> while
    /// the ship flies whole laps of <see cref="Orbit"/>. Immutable; null for every placement that
    /// does not circle.
    /// </summary>
    internal sealed class LoopCircling
    {
        /// <summary>The orbit flown (<see cref="LoopInsert.Orbit"/>), in the recording's stored
        /// element frame, on a launch of a tour turned to where it is flown (<see cref="InSpace"/>).</summary>
        internal readonly OrbitSegment Orbit;
        /// <summary>True when <see cref="Orbit"/> takes no further turn
        /// (<see cref="LoopTurnBackBodies.DrawnInSpace"/>).</summary>
        internal readonly bool InSpace;
        /// <summary>The recorded instant the clock stands at.</summary>
        internal readonly double HoldUT;
        /// <summary>The seconds flown since the clock stopped.</summary>
        internal readonly double LeadSeconds;
        internal readonly double LapSeconds;
        /// <summary>The orbit whose place at <see cref="HoldUT"/> the ship is drawn at while the clock stands:
        /// <see cref="Orbit"/>, or that of a way down which begins beside the recorded place
        /// (<see cref="IAimedLaunch.OrbitLeftOn"/>). The carry starts there, so the ship is on
        /// <see cref="Orbit"/> all through the wait.</summary>
        internal readonly OrbitSegment DrawnFrom;

        /// <summary>The orbit of the wait as it was planned: another one than <see cref="Orbit"/> where the ship waits beside it
        /// (<see cref="LaunchPathChange.TryCircleAside"/>).</summary>
        internal readonly OrbitSegment PlannedOrbit;

        // Where the ship is when the wait begins, less its place on Orbit, along that orbit's axes there
        // (OrbitPointJoin.ToFrame), and how long the wait is.
        private readonly Vector3d startsAside;
        // The part of that by which the planned orbit begins beside the recorded place (LoopInsert.BeginsAside), and whether that place is
        // told by an orbit of its own.
        private readonly Vector3d orbitAside;
        private readonly bool drawnFromItsPlace;
        private readonly double waitSeconds;

        /// <param name="beside">Not null for a ship that waits beside the planned orbit all through the wait.</param>
        /// <param name="startsAside">Not zero for a ship that is still drawn beside the real station it left when the wait
        /// begins (<see cref="BesideStationPaths.AsideAtWait"/>).</param>
        internal LoopCircling(in LoopInsert insert, double leadSeconds, LaunchSideTurn inSpace = null, OrbitSegment? drawnFrom = null,
            OrbitSegment? beside = null, Vector3d startsAside = default(Vector3d), bool drawnFromItsPlace = false)
        {
            orbitAside = insert.BeginsAside;
            this.drawnFromItsPlace = drawnFromItsPlace;
            // An orbit beside the planned one begins where the ship is.
            this.startsAside = beside.HasValue ? startsAside : startsAside + orbitAside;
            waitSeconds = insert.Seconds;
            InSpace = inSpace != null;
            OrbitSegment Turned(in OrbitSegment orbit) => InSpace ? inSpace.WholeOn(orbit.bodyName).Turn(orbit) : orbit;
            PlannedOrbit = Turned(insert.Orbit);
            Orbit = beside.HasValue ? Turned(beside.Value) : PlannedOrbit;
            DrawnFrom = drawnFrom ?? Orbit;
            HoldUT = insert.AtUT;
            LeadSeconds = leadSeconds;
            LapSeconds = insert.LapSeconds;
        }

        /// <summary>The UT <see cref="Orbit"/> is read at.</summary>
        internal double OrbitUT => HoldUT + LeadSeconds;

        /// <summary>How far beside <see cref="Orbit"/> the ship is at <paramref name="orbitUT"/>, where that has it at
        /// <paramref name="position"/> with <paramref name="velocity"/> (z along the pole): all it starts with, and nothing at the
        /// end of the wait. That takes at least a lap, so the ship moves over by a few metres a second at most. Pure.</summary>
        internal Vector3d AsideAt(double orbitUT, Vector3d position, Vector3d velocity, bool ofTheRecording = false)
        {
            Vector3d starts = ofTheRecording ? orbitAside : startsAside;
            return starts == Vector3d.zero || !(waitSeconds > 0.0) ? Vector3d.zero
                : OrbitPointJoin.ToFrame(starts * (1.0 - LoopStationAnchor.Smoothstep((orbitUT - HoldUT) / waitSeconds)), position, velocity);
        }

        /// <summary>How far beside <see cref="DrawnFrom"/> the ship's own path has it at <see cref="HoldUT"/>. Pure.</summary>
        internal Vector3d PathAside(Vector3d position, Vector3d velocity, bool ofTheRecording = false)
            => (drawnFromItsPlace && !ofTheRecording) || orbitAside == Vector3d.zero ? Vector3d.zero : OrbitPointJoin.ToFrame(orbitAside, position, velocity);

        /// <summary>The same, for whoever is told of it: the wait begins at <paramref name="fromUT"/>. Null for a ship that is on its orbit.</summary>
        internal ShipAside? AsideFrom(double fromUT)
            => startsAside == Vector3d.zero || !(waitSeconds > 0.0) ? (ShipAside?)null
                : new ShipAside { FromUT = fromUT, UntilUT = fromUT + waitSeconds, Offset = startsAside };

        /// <summary>The log line of a ghost drawn while it circles, one form for every scene.
        /// <paramref name="radiusMeters"/> is its distance from the body's centre. Pure.</summary>
        internal static string FormatDrawn(
            string scene, string recordingId, LoopCircling circling, double radiusMeters)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "circling: scene={0} rec={1} holdUT={2:F2} leadS={3:F2} lap={4:F3} radius={5:F0}",
                scene, recordingId, circling.HoldUT, circling.LeadSeconds,
                circling.LapSeconds > 0.0 ? circling.LeadSeconds / circling.LapSeconds : 0.0, radiusMeters);
        }
    }

    /// <summary>The Info lines of one scene when a ghost starts and stops circling, once each.</summary>
    internal sealed class LoopCirclingLog
    {
        private readonly string scene;
        private readonly HashSet<string> circling = new HashSet<string>(StringComparer.Ordinal);

        internal LoopCirclingLog(string scene)
        {
            this.scene = scene;
        }

        /// <summary>Notes what the scene draws recording <paramref name="recordingId"/> with this
        /// frame; <paramref name="now"/> is null when it does not circle.</summary>
        internal void Note(string recordingId, LoopCircling now)
        {
            if (now == null && circling.Count == 0)
                return;
            string id = recordingId ?? "<no-rec>";
            if (now != null)
            {
                if (circling.Add(id))
                    ParsekLog.Info("Playback", string.Format(CultureInfo.InvariantCulture,
                        "circling starts: scene={0} rec={1} holdUT={2:F2} lap={3:F2}s for {4:F2}s",
                        scene, id, now.HoldUT, now.LapSeconds, now.Orbit.endUT - now.Orbit.startUT));
            }
            else if (circling.Remove(id))
            {
                ParsekLog.Info("Playback", "circling ends: scene=" + scene + " rec=" + id);
            }
        }
    }

    /// <summary>
    /// The way from the place a ghost is drawn at when the clock stops to its place on the circling
    /// orbit: a move along the orbit together with a turn about the orbit's normal by as much as the
    /// velocity turned. At lead 0 and after whole laps it is no move at all, so the recorded pose,
    /// with whatever small error its samples have, is met on both sides without a step; the attitude is
    /// held against velocity and radial, and debris keeps its place beside the ship. World axes, body
    /// relative. Pure once built.
    /// </summary>
    internal struct LoopCirclingCarry
    {
        private Vector3d from, to;
        private TrajectoryMath.AxisTurn turn;
        private Quaternion attitudeTurn;

        /// <summary>The velocity on the orbit now.</summary>
        internal Vector3d Velocity { get; private set; }
        /// <summary>The distance from the body's centre on the orbit now.</summary>
        internal double Radius => to.magnitude;

        /// <summary>From the state <paramref name="from"/>, <paramref name="along"/> to the state
        /// <paramref name="to"/>, <paramref name="velocity"/> of one orbit. False for a state that spans
        /// no plane. Pure.</summary>
        internal static bool TryCreate(
            Vector3d from, Vector3d along, Vector3d to, Vector3d velocity, out LoopCirclingCarry carry)
        {
            Vector3d normal = Vector3d.Cross(from, along).normalized;
            double degrees = Math.Atan2(
                Vector3d.Dot(normal, Vector3d.Cross(along, velocity)), Vector3d.Dot(along, velocity)) * (180.0 / Math.PI);
            carry = new LoopCirclingCarry
            {
                from = from,
                to = to,
                turn = TrajectoryMath.AxisTurn.About(normal, degrees),
                attitudeTurn = TrajectoryMath.PureAngleAxis((float)degrees, (Vector3)normal),
                Velocity = velocity,
            };
            return normal.sqrMagnitude > 0.5 && !double.IsNaN(degrees);
        }

        /// <summary>The place now of what is drawn at <paramref name="drawnWorld"/> while the clock
        /// stands. Pure.</summary>
        internal Vector3d Place(Vector3d bodyWorld, Vector3d drawnWorld)
            => bodyWorld + to + turn.Rotate(drawnWorld - bodyWorld - from);

        /// <summary>The place that <see cref="Place"/> carries to this one. Pure.</summary>
        internal Vector3d PlaceBack(Vector3d bodyWorld, Vector3d carriedWorld)
            => bodyWorld + from + turn.Inverse().Rotate(carriedWorld - bodyWorld - to);

        /// <summary>The same for a world attitude. Pure.</summary>
        internal Quaternion Turn(Quaternion drawnWorld)
            => TrajectoryMath.PureMultiply(attitudeTurn, drawnWorld);
    }

    /// <summary>
    /// The part of a positioner that carries a placed ghost round a circling orbit
    /// (<see cref="LoopCircling"/>). Apart from <see cref="IGhostPositioner"/>: a positioner without
    /// it leaves the ghost where it was recorded.
    /// </summary>
    internal interface ICirclingGhostPositioner
    {
        /// <summary>Moves the ghost just placed at <paramref name="ut"/> along
        /// <c>state.circling</c>.</summary>
        void CarryRoundCirclingOrbit(int index, IPlaybackTrajectory traj, GhostPlaybackState state, double ut);
    }
}
